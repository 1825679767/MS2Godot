using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Unit and allocation-guard tests for <see cref="StartupCubePose"/>: exact isometric projection scale,
/// KeepAspectCovered screen-box alignment across aspect ratios, smooth idle motion returning through rest,
/// and zero per-frame allocation.
/// </summary>
public class StartupCubePoseTests
{
    [Test]
    public void OrthographicCameraScaleMatchesPaintedCubeEdgeHeight()
    {
        double projectedEdgeFractionOfCover = (StartupCubePose.IsoEdgeProjected / StartupCubePose.OrthoSize) * StartupCubePose.BoxOverHeight;
        Assert.That(projectedEdgeFractionOfCover, Is.EqualTo(167.70 / 576.0).Within(1e-9));
        Assert.That(StartupCubePose.IsoYawRadians * 180.0 / Math.PI, Is.EqualTo(45.0).Within(1e-9));
        Assert.That(StartupCubePose.IsoPitchRadians * 180.0 / Math.PI, Is.EqualTo(-35.264389682754654).Within(1e-9));
    }

    [Test]
    public void ComputeBoxAlignsCenterToCoverAt16By9And4By3()
    {
        // 16:9 (1280x720)
        var b720 = StartupCubePose.ComputeBox(1280, 720);
        Assert.That(b720.X + b720.Size * 0.5, Is.EqualTo(1280.0 * StartupCubePose.CenterU).Within(0.01));
        Assert.That(b720.Y + b720.Size * 0.5, Is.EqualTo(720.0 * StartupCubePose.CenterV).Within(0.01));
        Assert.That(b720.Size, Is.EqualTo(720.0 * StartupCubePose.BoxOverHeight).Within(0.01));

        // 16:9 (2560x1440) scales linearly by 2x
        var b1440 = StartupCubePose.ComputeBox(2560, 1440);
        Assert.That(b1440.X, Is.EqualTo(b720.X * 2f).Within(0.02));
        Assert.That(b1440.Y, Is.EqualTo(b720.Y * 2f).Within(0.02));
        Assert.That(b1440.Size, Is.EqualTo(b720.Size * 2f).Within(0.02));

        // 4:3 (1024x768): cover scales to height 768 -> displayed width = 768 * 16/9 = 1365.333, originX = (1024 - 1365.333)/2
        var b768 = StartupCubePose.ComputeBox(1024, 768);
        double dispW = 768.0 * 16.0 / 9.0;
        double originX = (1024.0 - dispW) * 0.5;
        Assert.That(b768.X + b768.Size * 0.5, Is.EqualTo(originX + dispW * StartupCubePose.CenterU).Within(0.01));
        Assert.That(b768.Y + b768.Size * 0.5, Is.EqualTo(768.0 * StartupCubePose.CenterV).Within(0.01));
        Assert.That(b768.Size, Is.EqualTo(768.0 * StartupCubePose.BoxOverHeight).Within(0.01));
    }

    [Test]
    public void CubeSilhouetteStaysInside4By3ViewportAt1024x768()
    {
        var box = StartupCubePose.ComputeBox(1024, 768);
        double cx = box.X + box.Size * 0.5;
        double cy = box.Y + box.Size * 0.5;
        // Max horizontal half-extent of a unit cube under isometric camera + +-14 deg yaw sway is <= 1/sqrt(2) ortho units
        double halfWidthPx = (0.7072 / StartupCubePose.OrthoSize) * box.Size;
        double halfHeightPx = ((StartupCubePose.IsoEdgeProjected + StartupCubePose.MaxBobUnits) / StartupCubePose.OrthoSize) * box.Size;
        Assert.That(cx - halfWidthPx, Is.GreaterThanOrEqualTo(30.0), "cube left clears 4:3 left edge");
        Assert.That(cx + halfWidthPx, Is.LessThanOrEqualTo(1024.0 - 30.0), "cube right clears 4:3 right edge");
        Assert.That(cy - halfHeightPx, Is.GreaterThanOrEqualTo(80.0), "cube top clears top edge");
        Assert.That(cy + halfHeightPx, Is.LessThanOrEqualTo(768.0 * 0.78), "cube bottom clears bottom scrim");
    }

    [Test]
    public void IdleMotionStartsAtRestSwaysGentlyAndReturnsToRest()
    {
        var rest = StartupCubePose.SampleMotion(0.0);
        Assert.That(rest, Is.EqualTo(new StartupCubePose.MotionSample(0f, 0f, 0f)));
        Assert.That(StartupCubePose.SampleMotion(-1.0), Is.EqualTo(rest));

        // Quarter sway period (1.75 s): peak positive yaw within +-15 deg
        var q1 = StartupCubePose.SampleMotion(StartupCubePose.SwayPeriodSeconds * 0.25);
        Assert.That(q1.YawDeltaRadians, Is.GreaterThan(0.15f).And.LessThanOrEqualTo((float)(15.0 * Math.PI / 180.0)));

        // Three-quarter sway period (5.25 s): opposite sway peak
        var q3 = StartupCubePose.SampleMotion(StartupCubePose.SwayPeriodSeconds * 0.75);
        Assert.That(q3.YawDeltaRadians, Is.LessThan(-0.15f).And.GreaterThanOrEqualTo(-(float)(15.0 * Math.PI / 180.0)));

        // Full sway period (7.0 s = 2 bob periods): returns smoothly through rest pose
        var full = StartupCubePose.SampleMotion(StartupCubePose.SwayPeriodSeconds);
        Assert.That(Math.Abs(full.YawDeltaRadians), Is.LessThan(1e-5f));
        Assert.That(Math.Abs(full.PitchDeltaRadians), Is.LessThan(1e-5f));
        Assert.That(Math.Abs(full.BobY), Is.LessThan(1e-5f));
    }

    [Test]
    public void MotionAndLayoutSamplingAllocateZeroBytesPerFrame()
    {
        // Warm up JIT
        for (int i = 0; i < 10; i++)
        {
            _ = StartupCubePose.SampleMotion(i * 0.016);
            _ = StartupCubePose.ComputeBox(1280, 720);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        float sink = 0f;
        for (int i = 0; i < 600; i++)
        {
            var m = StartupCubePose.SampleMotion(i * (1.0 / 60.0));
            var b = StartupCubePose.ComputeBox(1280, 720);
            sink += m.YawDeltaRadians + m.PitchDeltaRadians + m.BobY + b.X + b.Y + b.Size;
        }
        long alloc = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.That(float.IsFinite(sink), Is.True);
        Assert.That(alloc, Is.EqualTo(0), $"expected 0 bytes allocated across 600 frames, got {alloc}");
    }
}
