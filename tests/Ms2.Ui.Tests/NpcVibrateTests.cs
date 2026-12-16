using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The hit npc's shake: CNpcVibrate (Start, Update) and its arming in CNpc::vfunc_33.</summary>
public class NpcVibrateTests
{
    static SkillAttackDamage Attack(float ratio) => new() { DamagedVibrateRatio = ratio };

    [Test]
    public void AnOwnHitWithDamageArmsTheRowAmpTimesTheAttackRatio()
    {
        var v = new NpcVibrate();
        Assert.That(v.OnHit(10f, -120, true, 0.3f, 4f, Attack(0.5f)), Is.True);
        Assert.That((v.Active, v.Start, v.End, v.Amp), Is.EqualTo((true, 10f, 10.3f, 2f)));
        // no attack on the record: the row's amp alone
        var w = new NpcVibrate();
        Assert.That(w.OnHit(1f, -1, true, 0.2f, 4f, null), Is.True);
        Assert.That(w.Amp, Is.EqualTo(4f));
    }

    [TestCase(-120L, false, 0.3f, 4f, 1f, TestName = "another owner's hit")]
    [TestCase(0L, true, 0.3f, 4f, 1f, TestName = "a total of 0 (a miss)")]
    [TestCase(50L, true, 0.3f, 4f, 1f, TestName = "a heal total")]
    [TestCase(-120L, true, 0f, 4f, 1f, TestName = "no duration")]
    [TestCase(-120L, true, 0.3f, 0f, 1f, TestName = "no amp")]
    [TestCase(-120L, true, 0.3f, 4f, 0f, TestName = "an attack ratio of 0")]
    public void NothingElseArms(long total, bool own, float duration, float amp, float ratio)
    {
        var v = new NpcVibrate();
        Assert.That(v.OnHit(10f, total, own, duration, amp, Attack(ratio)), Is.False);
        Assert.That(v.Active, Is.False);
    }

    [Test]
    public void TheTotalIsTheSumOfTheHits()
    {
        Assert.That(NpcVibrate.TotalDamage(new[] { new Hit(0, -100), new Hit(2, 0), new Hit(1, -25) }), Is.EqualTo(-125L));
        Assert.That(NpcVibrate.TotalDamage(System.Array.Empty<Hit>()), Is.EqualTo(0L));
    }

    [Test]
    public void OriginalModeMovesTheAmpInXYEachFrameUntilTheEnd()
    {
        var v = new NpcVibrate();
        v.Arm(0f, 1f, 3f);
        var rnd = new System.Random(5);
        int moved = 0;
        var signs = new HashSet<(int, int)>();
        for (int f = 0; f < 200; f++)
        {
            var p = new Vector3(100f, 200f, 50f);
            Assert.That(v.Update(f * 0.004f, ref p, rnd, originalMode: true), Is.True);
            var off = p - new Vector3(100f, 200f, 50f);
            Assert.That(off.Z, Is.EqualTo(0f));
            if (off == Vector3.Zero) continue;
            Assert.That(off.Length(), Is.EqualTo(3f).Within(1e-4f), "a unit direction times the amp");
            signs.Add((Math.Sign(off.X), Math.Sign(off.Y)));
            moved++;
        }
        Assert.That(moved, Is.GreaterThan(190));
        Assert.That(signs, Has.Count.EqualTo(4), "each axis takes either sign");
        // at the end time it turns off and leaves the point
        var q = new Vector3(1f, 2f, 3f);
        Assert.That(v.Update(1f, ref q, rnd, originalMode: true), Is.False);
        Assert.That((v.Active, q), Is.EqualTo((false, new Vector3(1f, 2f, 3f))));
        Assert.That(v.Update(0.5f, ref q, rnd, originalMode: true), Is.False, "off stays off");
    }

    [Test]
    public void DampedModeMatchesAmpAtImpactAndDecaysMonotonicallyToZero()
    {
        const float dur = 0.25f, amp = 4f;
        var v = new NpcVibrate();
        v.Arm(10f, 10f + dur, amp);
        var rnd = new System.Random(7);
        var origin = new Vector3(100f, 200f, 50f);

        // Impact frame (t = Start): displacement equals full retail Amp in XY
        var p0 = origin;
        Assert.That(v.Update(10f, ref p0, rnd), Is.True);
        var off0 = p0 - origin;
        Assert.That(off0.Z, Is.EqualTo(0f));
        Assert.That(off0.Length(), Is.EqualTo(amp).Within(1e-4f), "initial impact displacement matches retail Amp");

        // Envelope decays quadratically (1 - u)^2 to 0 across the duration, never exceeding Amp * (1 - u)^2
        float prevQuarterMax = float.MaxValue;
        for (int q = 0; q < 4; q++)
        {
            float qMax = 0f;
            for (int i = 0; i < 15; i++)
            {
                float t = (q * 15 + i) / 240f;
                if (t >= dur) break;
                var p = origin;
                Assert.That(v.Update(10f + t, ref p, rnd), Is.True);
                var off = p - origin;
                Assert.That(off.Z, Is.EqualTo(0f));
                float u = t / dur;
                float env = amp * (1f - u) * (1f - u);
                float mag = off.Length();
                Assert.That(mag, Is.LessThanOrEqualTo(env + 1e-4f), $"t={t}: within quadratic decay envelope");
                Assert.That(mag, Is.GreaterThanOrEqualTo(0.5f * env - 1e-4f), $"t={t}: never aliases to zero");
                if (mag > qMax) qMax = mag;
            }
            Assert.That(qMax, Is.LessThan(prevQuarterMax), $"quarter {q} peak decays monotonically");
            prevQuarterMax = qMax;
        }
        // Near End: decayed close to zero before snapping off at End
        var pLate = origin;
        Assert.That(v.Update(10f + dur - 0.005f, ref pLate, rnd), Is.True);
        Assert.That((pLate - origin).Length(), Is.LessThan(amp * 0.01f), "decayed near zero before End");
        var pEnd = origin;
        Assert.That(v.Update(10f + dur, ref pEnd, rnd), Is.False);
        Assert.That((v.Active, pEnd), Is.EqualTo((false, origin)));
    }

    [Test]
    public void DampedModeIsFramerateIndependentAcross60_144_240Fps()
    {
        const float dur = 0.25f, amp = 4f;
        int[] rates = { 60, 144, 240 };
        var sharedSamples = new Dictionary<int, Vector3[]>();
        var reversalCounts = new Dictionary<int, int>();
        var peakAtStart = new Dictionary<int, float>();
        var lateMax = new Dictionary<int, float>();

        foreach (int fps in rates)
        {
            var v = new NpcVibrate();
            v.Arm(0f, dur, amp);
            var rnd = new System.Random(42);
            Vector3 axis = Vector3.Zero;
            int reversals = 0, prevSign = 0;
            float maxLate = 0f;
            var atTwelfths = new Vector3[3]; // t = 0, 1/12, 2/12 are exact frames at 60, 144 and 240 fps
            int steps = (int)MathF.Ceiling(dur * fps);
            for (int f = 0; f < steps; f++)
            {
                float t = f / (float)fps;
                if (t >= dur) break;
                var p = Vector3.Zero;
                Assert.That(v.Update(t, ref p, rnd), Is.True);
                if (f == 0)
                {
                    peakAtStart[fps] = p.Length();
                    axis = Vector3.Normalize(p);
                }
                if (f == 0) atTwelfths[0] = p;
                else if (f * 12 == fps) atTwelfths[1] = p;
                else if (f * 6 == fps) atTwelfths[2] = p;
                float proj = Vector3.Dot(p, axis);
                int sign = proj > 1e-5f ? 1 : proj < -1e-5f ? -1 : 0;
                if (sign != 0 && prevSign != 0 && sign != prevSign) reversals++;
                if (sign != 0) prevSign = sign;
                if (t >= dur * 0.75f && p.Length() > maxLate) maxLate = p.Length();
            }
            sharedSamples[fps] = atTwelfths;
            reversalCounts[fps] = reversals;
            lateMax[fps] = maxLate;
        }

        // Exact same impact amplitude at t = 0 and identical displacement at every shared timestamp across 60/144/240 fps
        foreach (int fps in rates)
        {
            Assert.That(peakAtStart[fps], Is.EqualTo(amp).Within(1e-4f), $"{fps} fps initial impact matches retail Amp");
            Assert.That(lateMax[fps], Is.LessThan(amp * 0.1f), $"{fps} fps damped near zero in final quarter");
            for (int k = 0; k < 3; k++)
                Assert.That(Vector3.Distance(sharedSamples[fps][k], sharedSamples[60][k]), Is.LessThan(1e-4f),
                    $"{fps} fps matches 60 fps at t={k}/12 s");
        }
        // Same oscillation frequency across 60, 144 and 240 fps (within 1 boundary sample; no 2.4x/4x high-fps strobing, no 60 fps aliasing)
        Assert.That(reversalCounts[144], Is.EqualTo(reversalCounts[60]).Within(1), "144 fps reversal count matches 60 fps");
        Assert.That(reversalCounts[240], Is.EqualTo(reversalCounts[144]), "240 fps reversal count matches 144 fps");
        Assert.That(reversalCounts[60], Is.GreaterThanOrEqualTo(12), "60 fps preserves crisp back-and-forth hit shudder");

        // Shifted 60 fps phase (half-frame offset) never aliases to zero
        var shifted = new NpcVibrate();
        shifted.Arm(0f, dur, amp);
        var shiftedRnd = new System.Random(42);
        float shiftedPeak = 0f;
        for (int f = 0; f < 15; f++)
        {
            var p = Vector3.Zero;
            if (shifted.Update((f + 0.5f) / 60f, ref p, shiftedRnd) && p.Length() > shiftedPeak) shiftedPeak = p.Length();
        }
        Assert.That(shiftedPeak, Is.GreaterThan(amp * 0.45f), "shifted 60 fps phase must not alias to zero");
    }

    [Test]
    public void RearmingMidShakeRestartsAtFullAmpWithFreshDuration()
    {
        var v = new NpcVibrate();
        var rnd = new System.Random(11);
        v.Arm(10f, 10.25f, 4f);
        var p = Vector3.Zero;
        Assert.That(v.Update(10.20f, ref p, rnd), Is.True);
        Assert.That(p.Length(), Is.LessThan(0.25f), "decayed near end of first shake");
        v.Arm(10.20f, 10.45f, 6f);
        var p2 = Vector3.Zero;
        Assert.That(v.Update(10.20f, ref p2, rnd), Is.True);
        Assert.That(p2.Length(), Is.EqualTo(6f).Within(1e-4f), "restarted at new full Amp");
        Assert.That(v.Update(10.45f, ref p2, rnd), Is.False);
        Assert.That(v.Active, Is.False);
    }

    [Test]
    public void AFrameAllocatesNothing()
    {
        var v = new NpcVibrate();
        var rnd = new System.Random(1);
        var p = Vector3.Zero;
        v.Arm(0f, 100f, 2f);
        v.Update(0f, ref p, rnd);
        v.Update(0f, ref p, rnd, originalMode: true);
        int f = 0;
        long bytes = Alloc.Least(() =>
        {
            for (int end = f + 1000; f < end; f++)
            {
                v.Update(f * 0.01f, ref p, rnd);
                v.Update(f * 0.01f, ref p, rnd, originalMode: true);
                v.OnHit(f, -1, true, 1f, 1f, null);
            }
        });
        Assert.That(bytes, Is.EqualTo(0L));
    }
}
