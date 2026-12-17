using System;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The smooth follow camera option's share (CameraFollow): the same path at any frame rate, no jump below a teleport,
/// a short settle.</summary>
public class CameraFollowTests
{
    /// <summary>The gap left after <paramref name="seconds"/> at <paramref name="fps"/> from <paramref name="gap"/>.</summary>
    static float After(float gap, int fps, float seconds, float scale = 1f)
    {
        int frames = (int)MathF.Round(seconds * fps);
        for (int i = 0; i < frames; i++) gap = CameraFollow.Left(gap, scale, 1f / fps);
        return gap;
    }

    /// <summary>Seconds until the gap is closed (settled), at <paramref name="fps"/>.</summary>
    static float SettleTime(float gap, int fps, float scale = 1f)
    {
        int frames = 0;
        while (gap != 0 && frames < 100000) { gap = CameraFollow.Left(gap, scale, 1f / fps); frames++; }
        return frames / (float)fps;
    }

    [TestCase(30), TestCase(60), TestCase(144), TestCase(400)]
    public void TheGapLeftIsTheSameAtAnyFrameRate(int fps)
    {
        // the curve of the frames' own time (0.1 s rounded to whole frames)
        float want = 400f * MathF.Exp(-CameraFollow.Rate * MathF.Round(0.1f * fps) / fps);
        Assert.That(After(400f, fps, 0.1f), Is.EqualTo(want).Within(want * 1e-3f));
    }

    [TestCase(30), TestCase(60), TestCase(144), TestCase(400)]
    public void A400UnitGapSettlesInUnderFourTenths(int fps)
    {
        // the curve's own settle time, ended on the first frame past it
        float curve = MathF.Log(400f / CameraFollow.SettleUnits) / CameraFollow.Rate;
        Assert.That(SettleTime(400f, fps), Is.LessThanOrEqualTo(curve + 1f / fps).And.LessThanOrEqualTo(0.4f));
        Assert.That(SettleTime(10f, fps), Is.LessThan(0.25f), "a small gap settles too: no 3 s tail");
    }

    [TestCase(30), TestCase(60), TestCase(144), TestCase(400)]
    public void A900UnitMoveIsFollowedNotJumped(int fps)
    {
        float left = CameraFollow.Left(900f, 1f, 1f / fps);
        Assert.That(left, Is.GreaterThan(900f * 0.5f), "one frame closes well under half of it");
        Assert.That(SettleTime(900f, fps), Is.LessThan(0.5f));
    }

    [Test]
    public void ATeleportIsTakenAtOnce()
    {
        Assert.That(CameraFollow.Left(CameraFollow.SnapUnits + 1f, 1f, 1f / 60), Is.EqualTo(0f));
    }

    [Test]
    public void TheSpeedStepScalesTheRate()
    {
        Assert.That(After(400f, 60, 0.2f, 0.5f), Is.EqualTo(After(400f, 60, 0.1f, 1f)).Within(0.01f));
        Assert.That(CameraFollow.Share(0f, 1f / 60), Is.GreaterThan(0f), "a speed step of 0 still follows");
    }

    [TestCase(30), TestCase(60), TestCase(144), TestCase(400)]
    public void ARunIsTrailedByTheSameGapAtAnyFrameRate(int fps)
    {
        // a player running 250 units a second: the gap the camera trails by once steady, about 250 / Rate
        float gap = 0, dt = 1f / fps;
        for (int i = 0; i < fps * 2; i++) gap = CameraFollow.Left(gap + 250f * dt, 1f, dt);
        Assert.That(gap, Is.EqualTo(250f / CameraFollow.Rate).Within(4f));
    }

    [Test]
    public void AStepAllocatesNothing()
    {
        long Run()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            float g = 0;
            for (int i = 0; i < 1000; i++) g = CameraFollow.Left(g + (i % 100 == 0 ? 400f : 4f), 1f, 1f / 60);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Run();
        Assert.That(Alloc.Least(Run), Is.EqualTo(0), "the least of up to 5 windows");
    }
}
