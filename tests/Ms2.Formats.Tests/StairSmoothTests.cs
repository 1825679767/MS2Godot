using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The visual-only stair smoothing (<see cref="StairSmooth"/>): a step's height spread over time, no offset on a
/// steady ramp, the same curve at 30, 60, 144 and 400 fps, nothing in the air but the decay, no allocation.</summary>
public class StairSmoothTests
{
    static readonly int[] Rates = { 30, 60, 144, 400 };

    /// <summary>The body's height at time t: flat, then down a 15 step at 0.5 s, then a ramp down at 150/s from 1.5 s to 2 s.</summary>
    static float Body(double t) => (t < 0.5 - 1e-9 ? 0 : -15) + (t <= 1.5 ? 0 : -150 * (float)(Math.Min(t, 2) - 1.5));

    /// <summary>Runs the course at a rate; the shown height (body + offset) at every frame end.</summary>
    static (double T, float Body, float Shown)[] Run(int rate)
    {
        var s = new StairSmooth();
        int n = (int)(2.5 * rate);
        var r = new (double, float, float)[n];
        float dt = 1f / rate, y = Body(0);
        for (int i = 0; i < n; i++)
        {
            double t = (i + 1) / (double)rate;
            float ny = Body(t);
            s.Step(ny - y, dt, true);
            y = ny;
            r[i] = (t, y, y + s.Offset);
        }
        return r;
    }

    static float ShownAt((double T, float Body, float Shown)[] r, double t) => r.First(f => f.T >= t - 1e-9).Shown;

    [Test]
    public void AStepIsSpreadOverTimeTheSameAtEveryFrameRate()
    {
        foreach (int rate in Rates)
        {
            var r = Run(rate);
            // the frame that crosses the step shows at most a third of it at 144 and 400 fps, under two thirds at 30
            float jump = 0;
            for (int i = 1; i < r.Length && r[i].T <= 1.0; i++) jump = Math.Max(jump, r[i - 1].Shown - r[i].Shown);
            Assert.That(jump, Is.LessThan(rate >= 144 ? 5f : 10f), $"{rate} fps: shown drop in one frame");
            // 0.1 s and 0.2 s after the step: the continuous curve 15 (1 - w t) exp(-w t) above the body (the filter tracks a
            // slope with no lag, so it passes a single step by about an eighth), within a frame's worth
            foreach (double after in new[] { 0.1, 0.2 })
            {
                double w = 1 / StairSmooth.Tau, want = -15 + 15 * (1 - w * after) * Math.Exp(-w * after);
                Assert.That(ShownAt(r, 0.5 + after), Is.EqualTo((float)want).Within(0.3f), $"{rate} fps, {after} s after the step");
            }
            // settled before the ramp
            Assert.That(ShownAt(r, 1.5), Is.EqualTo(-15f).Within(0.05f), $"{rate} fps: settled");
            // it never shows the body more than 2.1 below or anywhere above the walk's start
            foreach (var f in r.Where(f => f.T < 1.5)) Assert.That(f.Shown, Is.InRange(-17.1f, 0f), $"{rate} fps at {f.T:F3} s");
        }
    }

    [Test]
    public void ASteadyRampLeavesNoOffsetAndTheRatesAgreeOnIt()
    {
        // the ramp runs 1.5 s to 2 s, frame ends at every rate; the body is straight inside every frame there, so the exact
        // stepping gives the same offset at a time whatever the rate (144 fps lands up to 2.4 ms after the others)
        var r400 = Run(400);
        foreach (int rate in Rates)
        {
            var r = Run(rate);
            foreach (double t in new[] { 1.6, 1.7, 1.8, 2.0, 2.1, 2.2 })
                Assert.That(Offset(r, t), Is.EqualTo(Offset(r400, t)).Within(0.15f), $"{rate} fps at {t} s");
            // 0.3 s into the ramp it tracks the body with no lag; the bend in and out passes by about 2
            Assert.That(Offset(r, 1.8), Is.EqualTo(0f).Within(0.2f), $"{rate} fps: ramp lag");
            Assert.That(r.Where(f => f.T > 1.5).Max(f => Math.Abs(f.Shown - f.Body)), Is.LessThan(3f), $"{rate} fps: bend");
        }
    }

    static float Offset((double T, float Body, float Shown)[] r, double t)
    {
        var f = r.First(f => f.T >= t - 1e-9);
        return f.Shown - f.Body;
    }

    [Test]
    public void InTheAirTheOffsetOnlyDiesAway()
    {
        var s = new StairSmooth();
        s.Step(-15, 1 / 60f, true);
        Assert.That(s.Offset, Is.GreaterThan(10f));
        s.Step(0, 1 / 60f, true);
        float e = s.Offset;
        Assert.That(e, Is.GreaterThan(3f));
        // a fall of 20 a frame does not feed the offset; it only shrinks
        for (int i = 0; i < 30; i++)
        {
            s.Step(-20, 1 / 60f, false);
            Assert.That(Math.Abs(s.Offset), Is.LessThanOrEqualTo(Math.Abs(e) + 1e-4f));
            e = s.Offset;
        }
        Assert.That(Math.Abs(e), Is.LessThan(0.1f));
        // a step down on the first frame back on the ground is smoothed like any other: shown above the body, never under it
        // by more than the usual eighth
        s.Step(-15, 1 / 60f, true);
        Assert.That(s.Offset, Is.GreaterThan(10f));
        for (int i = 0; i < 60; i++)
        {
            s.Step(0, 1 / 60f, true);
            Assert.That(s.Offset, Is.InRange(-2.1f, 15f), $"frame {i}");
        }
    }

    [Test]
    public void ATeleportClearsItAndItNeverPassesAStep()
    {
        var s = new StairSmooth();
        s.Step(-15, 1 / 60f, true);
        s.Step(-500, 1 / 60f, true);
        Assert.That(s.Offset, Is.EqualTo(0f));
        // a stair of 30 steps every frame at 400 fps (far past any walk): the offset stays within one step's height
        for (int i = 0; i < 400; i++)
        {
            s.Step(-30, 1 / 400f, true);
            Assert.That(Math.Abs(s.Offset), Is.LessThanOrEqualTo(StairSmooth.MaxStep));
        }
    }

    [Test]
    public void NoAllocationPerFrame()
    {
        var s = new StairSmooth();
        s.Step(-15, 1 / 60f, true);
        Steps(ref s, 200);
        // The JIT can tier Step up (call counting, backpatching) inside a measured window and charge its own bytes to this
        // thread (24 B in a Release run). A real allocation in Step shows on every pass, so the least of five passes must be 0.
        long least = long.MaxValue;
        for (int pass = 0; pass < 5 && least != 0; pass++) least = Math.Min(least, Steps(ref s, 10000));
        Assert.That(least, Is.EqualTo(0));
    }

    // fully optimized from the start: a Release build's tiered loop (on-stack replacement) allocates on its own
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    static long Steps(ref StairSmooth s, int count)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < count; i++) s.Step(i % 7 == 0 ? -15 : 0, 1 / 144f, i % 50 != 0);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
