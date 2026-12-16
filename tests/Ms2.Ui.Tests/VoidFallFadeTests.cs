using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The void fall fade option's dip (VoidFallFade): dark over the last 0.3 s before the world box's floor, black
/// until the return warp, clear 0.25 s after it; the same at 30, 60, 144 and 400 fps; no allocation.</summary>
public class VoidFallFadeTests
{
    const float Gravity = 4000f, Floor = -1000f, Start = 2000f;

    // the crossing time of a fall from rest at Start to Floor
    static readonly float Crossing = System.MathF.Sqrt(2f * (Start - Floor) / Gravity);

    /// <summary>Falls from rest at <see cref="Start"/>; the body is over the void while <paramref name="overVoid"/> says so.
    /// The warp comes <paramref name="warpAfter"/> seconds after the crossing (never when negative) and puts the body on
    /// the ground at 0. Returns the first time the dip shows, the time it is black, and the time it clears again.</summary>
    static (float Shows, float Black, float Clears, bool Monotonic) Run(int fps, float warpAfter, System.Func<float, bool> overVoid,
        float endAt = 5f)
    {
        var fade = new VoidFallFade();
        float dt = 1f / fps, t = 0f, z = Start, v = 0f, crossedAt = float.NaN, last = 0f;
        float shows = float.NaN, black = float.NaN, clears = float.NaN;
        bool monotonic = true, landed = false;
        int warps = 0;
        while (t < endAt)
        {
            t += dt;
            if (!landed) { z -= v * dt + 0.5f * Gravity * dt * dt; v += Gravity * dt; }
            if (float.IsNaN(crossedAt) && z < Floor) crossedAt = t;
            if (!landed && warpAfter >= 0f && !float.IsNaN(crossedAt) && t - crossedAt >= warpAfter - 1e-5f)
            {
                landed = true; z = 0f; v = 0f; warps++;
            }
            bool over = !landed && overVoid(t);
            float a = fade.Update(dt, z, Floor, over, Gravity, warps);
            if (a > 0f && float.IsNaN(shows)) shows = t;
            if (a >= 1f && float.IsNaN(black)) black = t;
            if (!float.IsNaN(black) && a == 0f && float.IsNaN(clears)) clears = t;
            if (float.IsNaN(black) && a < last) monotonic = false;
            last = a;
        }
        return (shows, black, clears, monotonic);
    }

    [TestCase(30), TestCase(60), TestCase(144), TestCase(400)]
    public void DarkensOverTheLastTimeBeforeTheFloor(int fps)
    {
        float dt = 1f / fps;
        var r = Run(fps, warpAfter: dt, _ => true);
        // the dip starts OutSeconds before the crossing (the speed is a frame's mean, so a frame of slack)
        Assert.That(r.Shows, Is.EqualTo(Crossing - VoidFallFade.OutSeconds).Within(2 * dt));
        Assert.That(r.Black, Is.EqualTo(Crossing).Within(2 * dt));
        Assert.That(r.Monotonic, Is.True, "the dip lightened before the crossing");
    }

    [TestCase(30), TestCase(60), TestCase(144), TestCase(400)]
    public void StaysBlackUntilTheWarpThenClears(int fps)
    {
        float dt = 1f / fps;
        foreach (float wait in new[] { dt, 0.2f, 1f })
        {
            var r = Run(fps, wait, _ => true);
            Assert.That(r.Clears, Is.EqualTo(r.Black + wait + VoidFallFade.InSeconds).Within(2 * dt), $"warp {wait} s after the crossing");
        }
    }

    [TestCase(30), TestCase(60), TestCase(144), TestCase(400)]
    public void NoWarpClearsAfterTheHold(int fps)
    {
        float dt = 1f / fps;
        var r = Run(fps, warpAfter: -1f, _ => true);
        Assert.That(r.Clears, Is.EqualTo(r.Black + VoidFallFade.HoldSeconds + VoidFallFade.InSeconds).Within(2 * dt));
    }

    [TestCase(30), TestCase(60), TestCase(144), TestCase(400)]
    public void GroundBelowNeverDips(int fps)
    {
        var r = Run(fps, warpAfter: -1f, _ => false, endAt: Crossing - 0.05f);
        Assert.That(r.Shows, Is.NaN);
    }

    [TestCase(30), TestCase(60), TestCase(144), TestCase(400)]
    public void FallStoppedAboveTheFloorClears(int fps)
    {
        float dt = 1f / fps, stop = Crossing - 0.1f;
        // a ground (or glide) found 0.1 s before the crossing: the dip, part way, clears at the fade-in pace
        var fade = new VoidFallFade();
        float t = 0f, z = Start, v = 0f, peak = 0f, clearedAt = float.NaN;
        while (t < Crossing + 1f)
        {
            t += dt;
            bool over = t < stop;
            if (over) { z -= v * dt + 0.5f * Gravity * dt * dt; v += Gravity * dt; }
            float a = fade.Update(dt, z, Floor, over, Gravity, 0);
            if (over) peak = a;
            else if (a == 0f && float.IsNaN(clearedAt)) clearedAt = t;
        }
        Assert.That(peak, Is.GreaterThan(0.4f).And.LessThan(1f));
        Assert.That(clearedAt - stop, Is.LessThanOrEqualTo(VoidFallFade.InSeconds * peak + 2 * dt));
    }

    [Test]
    public void TimeToFloorIsTheFallsRoot()
    {
        Assert.That(VoidFallFade.TimeToFloor(2000f, 0f, Gravity), Is.EqualTo(1f).Within(1e-5f));
        Assert.That(VoidFallFade.TimeToFloor(0f, 500f, Gravity), Is.EqualTo(0f));
        Assert.That(VoidFallFade.TimeToFloor(500f, 1000f, 0f), Is.EqualTo(0.5f).Within(1e-6f));
        // rising first: up and back down takes longer than from rest
        Assert.That(VoidFallFade.TimeToFloor(2000f, -1000f, Gravity), Is.GreaterThan(1f));
    }

    [Test]
    public void NoAllocation()
    {
        var fade = new VoidFallFade();
        fade.Update(1f / 60f, 0f, Floor, true, Gravity, 0);
        long before = System.GC.GetAllocatedBytesForCurrentThread();
        float z = 0f;
        for (int i = 0; i < 100000; i++)
        {
            z -= 30f;
            if (z < Floor - 500f) z = 0f;
            fade.Update(1f / 60f, z, Floor, true, Gravity, i / 1000);
        }
        Assert.That(System.GC.GetAllocatedBytesForCurrentThread() - before, Is.EqualTo(0));
    }
}
