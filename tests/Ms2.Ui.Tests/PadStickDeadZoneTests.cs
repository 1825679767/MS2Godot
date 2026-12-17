using System;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The left stick's move read as MoveInput.ReadPad runs it (PadPoll's per-axis values, then <see cref="PadInput.SetLeftStickRound"/>):
/// the round dead zone (the default) against the per-axis one with the sign flip drop (the "original stick dead zone" option),
/// swept round the stick at several frame rates.
/// </summary>
public class PadStickDeadZoneTests
{
    /// <summary>One frame of ReadPad's stick part; false when the move is dropped (no direction, or not kept).</summary>
    static bool Frame(PadInput p, float h, float v, bool round, out float x, out float y)
    {
        p.Update(true, 0, PadInput.AxisValue(h), PadInput.AxisValue(v), 0, 0);
        p.SetLeftStickRound(h, v);
        bool kept = p.StickKept(round);
        bool dir = p.LeftStickMoveDir(round, out x, out y);
        return kept && dir;
    }

    readonly record struct Sweep(int Drops, double MaxErrorDeg, int Frames);

    /// <summary>Turns the stick at <paramref name="radius"/> round the centre <paramref name="turns"/> times at
    /// <paramref name="revPerSecond"/>, one read per frame at <paramref name="fps"/>: the frames the move was dropped and the
    /// largest angle between the move and the stick's own direction (movement axes: x right, y forward = stick up).</summary>
    static Sweep Run(bool round, int fps, double revPerSecond, float radius, double turns = 2)
    {
        var p = new PadInput();
        double dt = 1.0 / fps;
        int frames = (int)Math.Ceiling(turns / revPerSecond * fps);
        int drops = 0;
        double maxErr = 0;
        for (int f = 0; f <= frames; f++)
        {
            double a = 2 * Math.PI * revPerSecond * f * dt + 0.3;   // off an axis at the start
            float h = (float)(radius * Math.Cos(a)), v = (float)(radius * Math.Sin(a));
            if (!Frame(p, h, v, round, out float x, out float y)) { drops++; continue; }
            double want = Math.Atan2(-v, h), got = Math.Atan2(y, x);
            double err = Math.Abs(Math.IEEERemainder(got - want, 2 * Math.PI)) * 180 / Math.PI;
            maxErr = Math.Max(maxErr, err);
        }
        return new Sweep(drops, maxErr, frames + 1);
    }

    [TestCase(30), TestCase(60), TestCase(144), TestCase(400)]
    public void RoundDeadZoneTurnsWithoutDropsOrSnapsAtAnyFrameRate(int fps)
    {
        foreach (double rate in new[] { 0.5, 2.0 })
        foreach (float r in new[] { 1f, 0.3f })
        {
            var round = Run(true, fps, rate, r);
            var axis = Run(false, fps, rate, r);
            TestContext.WriteLine($"{fps} fps, {rate} rev/s, radius {r}: round drops {round.Drops}/{round.Frames} "
                + $"max error {round.MaxErrorDeg:F1} deg; per-axis drops {axis.Drops} max error {axis.MaxErrorDeg:F1} deg");
            Assert.That(round.Drops, Is.Zero, $"round, {fps} fps {rate} rev/s radius {r}");
            // the 127 steps of the stick value: under 1 deg at full deflection, under 2 deg at 0.3
            Assert.That(round.MaxErrorDeg, Is.LessThan(r >= 1 ? 1.0 : 2.0), $"round, {fps} fps {rate} rev/s radius {r}");
            // the per-axis dead zone snaps the move onto an axis by up to asin(0.2 / r) (11.5 deg at full, 41.8 deg at 0.3); the
            // frames see it less up to one frame's turn
            double snap = Math.Asin(PadInput.DeadZone / r) * 180 / Math.PI, step = 360 * rate / fps;
            Assert.That(axis.MaxErrorDeg, Is.GreaterThan(snap - step - 0.5), $"per-axis, {fps} fps {rate} rev/s radius {r}");
        }
    }

    [Test]
    public void PerAxisDeadZoneDropsAFrameWhenAFastTurnJumpsItsSnapBand()
    {
        // a smooth turn of under the 23 deg band round each axis per frame reads the axis 0 inside it and keeps the move; 3 rev/s
        // at 30 fps turns 36 deg a frame, so x or y goes from +25 or more to -25 or less in one frame
        var axis = Run(false, 30, 3.0, 1f);
        var round = Run(true, 30, 3.0, 1f);
        TestContext.WriteLine($"per-axis drops {axis.Drops}, round {round.Drops} of {axis.Frames} frames");
        Assert.That(axis.Drops, Is.GreaterThan(0));
        Assert.That(round.Drops, Is.Zero);
    }

    [Test]
    public void NearAnAxisTheRoundValuesKeepTheSmallAxis()
    {
        var p = new PadInput();
        // stick mostly up, a little right: the per-axis read drops the 0.15 and moves straight forward
        Assert.That(Frame(p, 0.15f, -0.9f, false, out float x, out float y), Is.True);
        Assert.That((x, y), Is.EqualTo((0f, 1f)));
        Assert.That(Frame(p, 0.15f, -0.9f, true, out x, out y), Is.True);
        Assert.That(x, Is.EqualTo(0.164f).Within(0.01f));
        Assert.That(y, Is.EqualTo(0.986f).Within(0.01f));
        // inside the round dead zone: no move; a corner just past it moves diagonally where each axis alone is under it
        Assert.That(Frame(p, 0.12f, 0.15f, true, out _, out _), Is.False);
        Assert.That(Frame(p, 0.16f, 0.16f, true, out x, out y), Is.True);
        Assert.That(x, Is.EqualTo(0.7071f).Within(1e-3f));
        Assert.That(y, Is.EqualTo(-0.7071f).Within(1e-3f));
        Assert.That(Frame(p, 0.16f, 0.16f, false, out _, out _), Is.False);
    }

    [Test]
    public void AFlickToTheOtherSideIsStillDroppedForAFrame()
    {
        var p = new PadInput();
        Assert.That(Frame(p, 1f, 0f, true, out _, out _), Is.True);
        Assert.That(Frame(p, -1f, 0f, true, out _, out _), Is.False, "turned back more than a right angle in one frame");
        Assert.That(Frame(p, -1f, 0f, true, out float x, out _), Is.True);
        Assert.That(x, Is.EqualTo(-1f));
        // a right angle in one frame (and anything less) is kept
        Assert.That(Frame(p, 0f, -1f, true, out _, out _), Is.True);
    }

    [TestCase(false), TestCase(true)]
    public void RepeatedReadsInSameFrameAgreeOnBothPaths(bool round)
    {
        var p = new PadInput();
        p.Update(true, 0, PadInput.AxisValue(1f), PadInput.AxisValue(0f), 0, 0);
        p.SetLeftStickRound(1f, 0f);
        Assert.That(p.StickKept(round), Is.True);
        Assert.That(p.StickKept(round), Is.True, "second read on steady frame agrees");

        // flick to the opposite side: two reads in the same frame (e.g. MouseMove and Player) must both see dropped
        p.Update(true, 0, PadInput.AxisValue(-1f), PadInput.AxisValue(0f), 0, 0);
        p.SetLeftStickRound(-1f, 0f);
        Assert.That(p.StickKept(round), Is.False, "first read on flick frame drops");
        Assert.That(p.StickKept(round), Is.False, "second read in same frame still drops");
        if (!round) Assert.That(p.StickKeptSign(), Is.False, "direct StickKeptSign read in same frame still drops");

        // next frame steady at -1: both reads agree it is kept
        p.Update(true, 0, PadInput.AxisValue(-1f), PadInput.AxisValue(0f), 0, 0);
        p.SetLeftStickRound(-1f, 0f);
        Assert.That(p.StickKept(round), Is.True);
        Assert.That(p.StickKept(round), Is.True);
    }

    [Test]
    public void NoisyRestAndNaNStayCentred()
    {
        var p = new PadInput();
        (float h, float v)[] restSamples =
        {
            (0f, 0f), (0.04f, -0.06f), (-0.08f, 0.05f), (0.14f, 0.14f), (-0.14f, -0.14f),
            (0.199f, 0f), (0f, -0.199f), (-0.12f, 0.15f), (0.15f, -0.12f),
            (float.NaN, 0f), (0f, float.NaN), (float.NaN, 0.8f), (0.8f, float.NaN), (float.NaN, float.NaN),
        };
        foreach (var (h, v) in restSamples)
        {
            p.Update(true, 0, PadInput.AxisValue(h), PadInput.AxisValue(v), 0, 0);
            p.SetLeftStickRound(h, v);
            Assert.That(p.LeftStickMoveDir(true, out _, out _), Is.False, $"round ({h}, {v}) must stay centred");
            Assert.That(p.LeftStickPercent(true), Is.Zero, $"round pct ({h}, {v}) must be 0");
            if (!float.IsNaN(h) && !float.IsNaN(v))
            {
                Assert.That(p.LeftStickMoveDir(false, out _, out _), Is.False, $"per-axis ({h}, {v}) must stay centred");
                Assert.That(p.LeftStickPercent(false), Is.Zero, $"per-axis pct ({h}, {v}) must be 0");
            }
        }
    }

    [TestCase(0.5f, 0f), TestCase(0.15f, -0.5f), TestCase(0.4f, 0.4f), TestCase(0.9f, 0.05f), TestCase(0.25f, -0.1f)]
    public void WalkPercentIsTheSameStickDeflectionInBoth(float h, float v)
    {
        // max(|x%|, |y%|) of the stick values, not rescaled: the walk band starts and ends at the same deflection; the round
        // values add only the small axis the per-axis dead zone zeroed, which is the smaller of the two
        var p = new PadInput();
        p.Update(true, 0, PadInput.AxisValue(h), PadInput.AxisValue(v), 0, 0);
        p.SetLeftStickRound(h, v);
        Assert.That(p.LeftStickPercent(true), Is.EqualTo(p.LeftStickPercent(false)));
        Assert.That(p.LeftStickPercent(false), Is.EqualTo(Math.Max(Math.Abs(p.LeftStickXPercent), Math.Abs(p.LeftStickYPercent))));
    }

    [Test]
    public void WithoutRoundValuesTheMoveIsThePerAxisOneAndClearOrNoPadZeroesThem()
    {
        var p = new PadInput();
        p.Update(true, 0, 60, -90, 0, 0);
        Assert.That(p.LeftStickMoveDir(true, out float rx, out float ry), Is.True);
        p.LeftStickMoveDir(false, out float ax, out float ay);
        Assert.That((rx, ry), Is.EqualTo((ax, ay)));
        p.SetLeftStickRound(0.5f, -0.7f);
        p.Clear();
        Assert.That(p.LeftStickMoveDir(true, out _, out _), Is.False);
        p.Update(false, 0, 0, 0, 0, 0);
        p.SetLeftStickRound(0.5f, -0.7f);
        Assert.That(p.LeftStickMoveDir(true, out _, out _), Is.False);
        Assert.That(p.StickKept(true), Is.False);
    }

    [Test]
    public void AStickFrameAllocatesNothing()
    {
        var p = new PadInput();
        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int f = 0; f < 1000; f++)
            {
                float a = f * 0.05f;
                Frame(p, MathF.Cos(a), MathF.Sin(a), (f & 1) == 0, out _, out _);
                p.LeftStickPercent(true);
            }
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        TestContext.WriteLine($"1000 stick frames: {least} bytes");
        Assert.That(least, Is.Zero);
    }
}
