using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// A placed cube's rotate answer turns its entity over 200 ms (FUN_1410c2840 cubemapinformationservice_3.cpp:1586-1600,
/// CCubeMotionManager::AddRotate and Update cubemotionmanager.cpp:241-327): the eased blend of the degrees, the turn
/// dropped when its time ran out or its cube is gone, and a second answer mid-turn starting where the first one is.
/// </summary>
public class CubeTurnsTests
{
    [Test]
    public void TurnEasesOutOver200Ms()
    {
        var turns = new CubeTurns();
        turns.Add(7, 0f, 90f, CubeCellMap.RotateMilliseconds);
        float seen = float.NaN;
        turns.Update(100f, (k, d) => { Assert.That(k, Is.EqualTo(7)); seen = d; return true; });
        // Unk_EaseOut(0.5) = sqrt(1 - 0.25)
        Assert.That(seen, Is.EqualTo(90f * System.MathF.Sqrt(0.75f)).Within(1e-3f));
        Assert.That(seen, Is.GreaterThan(45f).And.LessThan(90f));
        Assert.That(turns.Count, Is.EqualTo(1));
        turns.Update(100f, (k, d) => { seen = d; return true; });
        Assert.That(seen, Is.EqualTo(90f));
        Assert.That(turns.Count, Is.EqualTo(0));
    }

    [Test]
    public void DegreesBlendStraight()
    {
        // from 270 to 0 the blend runs back through 135, it does not wrap forward
        var turns = new CubeTurns();
        turns.Add(1, 270f, 0f, 200);
        float seen = float.NaN;
        turns.Update(40f, (_, d) => { seen = d; return true; });
        Assert.That(seen, Is.LessThan(270f).And.GreaterThan(0f));
        Assert.That(turns.TryAt(1, out float now), Is.True);
        Assert.That(now, Is.EqualTo(seen));
    }

    [Test]
    public void GoneCubeDropsItsTurn()
    {
        var turns = new CubeTurns();
        turns.Add(3, 0f, 90f, 200);
        turns.Update(16f, (_, _) => false);
        Assert.That(turns.Count, Is.EqualTo(0));
        Assert.That(turns.TryAt(3, out _), Is.False);
    }

    [Test]
    public void SecondTurnStartsWhereTheFirstIs()
    {
        var turns = new CubeTurns();
        turns.Add(5, 0f, 90f, 200);
        turns.Update(100f, (_, _) => true);
        Assert.That(turns.TryAt(5, out float mid), Is.True);
        turns.Add(5, mid, 180f, 200);
        float seen = float.NaN;
        turns.Update(0f, (_, d) => { seen = d; return true; });
        Assert.That(seen, Is.EqualTo(mid));
        turns.Update(200f, (_, d) => { seen = d; return true; });
        Assert.That(seen, Is.EqualTo(180f));
        Assert.That(turns.Count, Is.EqualTo(0));
    }

    [Test]
    public void ZeroTo270TurnsClockwiseFrom360()
    {
        // Unk_CmRotate::Unk_CmRotate (@0x14115e2c0, cubemotionmanager.cpp:105-106):
        // from ~0 to >180 wraps m_fFrom to 360 so 0 -> 270 turns clockwise (-90) instead of counterclockwise (+270).
        var turns = new CubeTurns();
        turns.Add(1, 0f, 270f, CubeCellMap.RotateMilliseconds);
        Assert.That(turns.TryAt(1, out float start), Is.True);
        Assert.That(start, Is.EqualTo(360f));

        float prev = start;
        for (int i = 0; i < 10; i++)
        {
            float seen = float.NaN;
            turns.Update(20f, (_, d) => { seen = d; return true; });
            Assert.That(seen, Is.LessThan(prev), $"step {i}: clockwise turn must decrease degrees");
            Assert.That(seen, Is.GreaterThanOrEqualTo(270f).And.LessThanOrEqualTo(360f), $"step {i}: must stay in [270, 360]");
            prev = seen;
        }
        Assert.That(prev, Is.EqualTo(270f));
        Assert.That(turns.Count, Is.EqualTo(0));
    }

    [Test]
    public void EightConsecutiveClockwiseRotatesAlwaysDecreaseYaw()
    {
        // Server clockwise steps: 0 -> 270 -> 180 -> 90 -> 0 -> 270 -> 180 -> 90 -> 0
        var turns = new CubeTurns();
        float cur = 0f;
        float[] targets = { 270f, 180f, 90f, 0f, 270f, 180f, 90f, 0f };
        for (int p = 0; p < targets.Length; p++)
        {
            float to = targets[p];
            turns.Add(1, cur, to, CubeCellMap.RotateMilliseconds);
            Assert.That(turns.TryAt(1, out float prev), Is.True);
            Assert.That(prev - to, Is.EqualTo(90f).Within(1e-4f), $"press {p + 1} ({cur}->{to}): delta must be -90 deg");
            for (int f = 0; f < 5; f++)
            {
                float seen = float.NaN;
                turns.Update(40f, (_, d) => { seen = d; return true; });
                Assert.That(seen, Is.LessThan(prev), $"press {p + 1} frame {f}: yaw must decrease (clockwise)");
                prev = seen;
            }
            Assert.That(prev, Is.EqualTo(to));
            Assert.That(turns.Count, Is.EqualTo(0));
            cur = to;
        }
    }

    [Test]
    public void NearlyZeroAndHalfTurnBoundaryMatchClientRule()
    {
        // IsNearlyEqual (@0x14028d470): |from - 0| < 1e-6f; strict 180f < to - from
        var turns = new CubeTurns();

        // 0 -> 180 is NOT > 180: stays 0
        turns.Add(1, 0f, 180f, 200);
        Assert.That(turns.TryAt(1, out float a), Is.True);
        Assert.That(a, Is.EqualTo(0f));

        // 0 -> 180.1 IS > 180: wraps to 360
        turns.Add(2, 0f, 180.1f, 200);
        Assert.That(turns.TryAt(2, out float b), Is.True);
        Assert.That(b, Is.EqualTo(360f));

        // within 1e-6 of 0: wraps to 360
        turns.Add(3, 5e-7f, 270f, 200);
        Assert.That(turns.TryAt(3, out float c), Is.True);
        Assert.That(c, Is.EqualTo(360f));

        // outside 1e-6 of 0: does NOT wrap
        turns.Add(4, 1e-5f, 270f, 200);
        Assert.That(turns.TryAt(4, out float d), Is.True);
        Assert.That(d, Is.EqualTo(1e-5f));
    }

    [Test]
    public void ClearDropsAllTurnsInFlight()
    {
        var turns = new CubeTurns();
        turns.Add(1, 0f, 270f, CubeCellMap.RotateMilliseconds);
        turns.Add(2, 90f, 0f, CubeCellMap.RotateMilliseconds);
        Assert.That(turns.Count, Is.EqualTo(2));
        turns.Clear();
        Assert.That(turns.Count, Is.EqualTo(0));
        Assert.That(turns.TryAt(1, out _), Is.False);
        Assert.That(turns.TryAt(2, out _), Is.False);
    }
}
