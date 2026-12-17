using System.Numerics;
using Ms2.Formats.World;
using Ms2.Net;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The softened camera switches (CameraSwitchBlend, the [camera] smooth_camera_switch and smooth_camera_cuts options):
/// an auto local camera left past a margin, so steps on its edge do not flip it; the boss camera blended across its
/// detachDistance, so a boss crossing it does not jump the camera; the cut blend's weight by the clock at any frame rate.
/// With the options off each camera is the original's.</summary>
public class CameraSwitchBlendTests
{
    static readonly int[] Rates = { 30, 60, 144, 400 };

    sealed class Target : ILocalCameraTarget
    {
        public Vector3? Position { get; set; } = new Vector3(1000, 2000, 300);
        public bool IsPc { get; set; } = true;
        public Vector3 Rotation { get; set; } = new Vector3(0, 0, 90);
        public bool LocalCamerasOn { get; set; } = true;
        // box 7: 400 x 400 x 400 around (1000, 2000, 300), turned 30 degrees
        public bool BoxContains(int boxId, Vector3 p) => BoxContains(boxId, p, 0f);
        public bool BoxContains(int boxId, Vector3 p, float margin) =>
            boxId == 7 && LocalCameraSetup.BoxContains(new Vector3(1000, 2000, 300), new Vector3(400), 30f, p, margin);
    }

    static LocalCameraPrev Prev(Vector3 center)
    {
        var eye = center + new Vector3(500, 500, 600);
        var (rx, ry, rz) = CameraMath.Euler(eye.X, eye.Y, eye.Z, center.X, center.Y, center.Z);
        var rot = new Vector3(rx, ry, rz);
        return new LocalCameraPrev
        {
            Type = 2, Yaw = 0.6f, Pitch = 1f, Distance = 800,
            Setting = new LocalCameraSetting(34, 250, 18000, eye, rot),
            Center = center, Shown = new CameraPose(eye, rot), Placed = new CameraPose(eye, rot),
            LooseFinal = 2, LooseNow = 2, LooseUpdate = 1, Nearest = 150, Farthest = 1000,
        };
    }

    static LocalCameraSetup Setup(int operate) => new()
    {
        Setting = new LocalCameraSetting(45, 100, 9000, new Vector3(1000, 2000, 300), new Vector3(0, 20, 135)),
        Operate = operate, LocalCameraId = 8001, Scope = 500, BoxId = 7,
        TargetDistance = 600, InterpolationTime = 1f, OffsetPosition = new Vector3(0, 0, 50),
        CharacterAngle = new Vector3(0, 0, 200), ChangeCharacterAngle = false, CharacterMovable = true,
        StartInterpolator = 1, EndInterpolator = 1, ZoomMin = -2, ZoomMax = 3, ZoomValue = 100,
    };

    /// <summary>A player standing on the auto camera's edge and stepping 5 units out and back each frame: how many frames
    /// until the camera starts its move back (the leave), or -1 when it holds.</summary>
    static int FramesUntilLeave(int operate, float margin, Vector3 edgeDir, float edge)
    {
        var t = new Target();
        var center = t.Position!.Value;
        var cam = new LocalTargetCamera(Prev(center)) { ExitMargin = margin };
        cam.Start(Setup(operate), t);
        for (int i = 0; i < 70; i++) cam.Frame(1 / 60f, 0, t);   // the move in ends
        Assert.That(cam.Returning, Is.False);
        for (int i = 0; i < 60; i++)
        {
            t.Position = center + edgeDir * (edge + (i % 2 == 0 ? 5f : -5f));
            cam.Frame(1 / 60f, 0, t);
            if (cam.Returning) return i;
        }
        return -1;
    }

    /// <summary>Operate 1 (Scope 500): the original leaves at the first step 5 units past the edge (the edge flickers: the
    /// auto check starts it again a step later); with the margin the steps on the edge hold, and a step 41 units past leaves.</summary>
    [Test]
    public void ScopeEdgeStepsHoldWithTheMarginAndLeaveWithout()
    {
        Assert.That(FramesUntilLeave(1, 0f, Vector3.UnitX, 500), Is.EqualTo(0), "original: out at once");
        Assert.That(FramesUntilLeave(1, CameraSwitchBlend.LocalExitMargin, Vector3.UnitX, 500), Is.EqualTo(-1), "margin: holds on the edge");
        Assert.That(FramesUntilLeave(1, CameraSwitchBlend.LocalExitMargin, Vector3.UnitX, 536), Is.EqualTo(0), "margin: 41 past leaves");
    }

    /// <summary>Operate 3 (the turned box): the same on the box's side.</summary>
    [Test]
    public void BoxEdgeStepsHoldWithTheMarginAndLeaveWithout()
    {
        float a = 30f * MathF.PI / 180f;
        var side = new Vector3(MathF.Cos(a), MathF.Sin(a), 0);   // the box's local x, turned 30 degrees
        Assert.That(FramesUntilLeave(3, 0f, side, 200), Is.EqualTo(0), "original: out at once");
        Assert.That(FramesUntilLeave(3, CameraSwitchBlend.LocalExitMargin, side, 200), Is.EqualTo(-1), "margin: holds on the edge");
        Assert.That(FramesUntilLeave(3, CameraSwitchBlend.LocalExitMargin, side, 236), Is.EqualTo(0), "margin: 41 past leaves");
    }

    [Test]
    public void TheBoxMarginGrowsEachHalfSide()
    {
        var pos = new Vector3(0, 0, 0); var size = new Vector3(200, 100, 50);
        Assert.That(LocalCameraSetup.BoxContains(pos, size, 0, new Vector3(120, 0, 0)), Is.False);
        Assert.That(LocalCameraSetup.BoxContains(pos, size, 0, new Vector3(120, 0, 0), 40), Is.True);
        Assert.That(LocalCameraSetup.BoxContains(pos, size, 0, new Vector3(0, 0, 64), 40), Is.True);
        Assert.That(LocalCameraSetup.BoxContains(pos, size, 0, new Vector3(141, 0, 0), 40), Is.False);
    }

    static BossTargetCamera Boss(bool soft)
    {
        var c = new BossTargetCamera(new LocalCameraSetting(40, 250, 18000, Vector3.Zero, Vector3.Zero)) { SoftDetach = soft };
        c.Preset(new BossTargetCameraData
        {
            Distance = 1100, HAngleDeg = 180, VAngleDeg = 90,
            DistanceOffset = 1500, DetachDistance = 3000, ZoomOut = 2000, ViewOffsetZ = 375,
            LerpSpeedMin = 0.01f, LerpSpeedMax = 0.01f, LerpDelayDistanceMin = 500, LerpDelayDistanceMax = 3000,
        });
        c.BossId = 7;
        return c;
    }

    /// <summary>A boss walking away 1 unit a step through the detach distance (gap = distance + 1500, detach 3000): the
    /// original's look point jumps by the whole gap (1500 units) and its distance by 1000 in one step; the blend's move at
    /// most a few units a step, and matches the original away from the band.</summary>
    [Test]
    public void TheBossBlendHasNoJumpAcrossTheDetachDistance()
    {
        foreach (bool soft in new[] { false, true })
        {
            var c = Boss(soft);
            float worstLook = 0, worstDist = 0;
            Vector3 lastAt = default; float lastD = 0;
            for (float x = 1200; x <= 1800; x += 1)
            {
                var at = c.LookAt(Vector3.Zero, new Vector3(x, 0, 0));
                if (x > 1200) { worstLook = MathF.Max(worstLook, Vector3.Distance(at, lastAt)); worstDist = MathF.Max(worstDist, MathF.Abs(c.Distance - lastD)); }
                lastAt = at; lastD = c.Distance;
            }
            if (soft)
            {
                Assert.That(worstLook, Is.LessThan(12f), "blend: look point step");
                Assert.That(worstDist, Is.LessThan(12f), "blend: distance step");
            }
            else
            {
                Assert.That(worstLook, Is.GreaterThan(1400f), "original: the look point jumps to the player");
                Assert.That(worstDist, Is.GreaterThan(900f), "original: the distance jumps to zoomOut");
            }
        }
        // away from the band the blend is the original
        var o = Boss(false); var s = Boss(true);
        foreach (float x in new[] { 500f, 1300f, 1700f, 4000f })
        {
            Assert.That(s.LookAt(Vector3.Zero, new Vector3(x, 0, 0)), Is.EqualTo(o.LookAt(Vector3.Zero, new Vector3(x, 0, 0))), $"{x}");
            Assert.That(s.Distance, Is.EqualTo(o.Distance), $"{x}");
        }
    }

    [Test]
    public void BossWeightRunsLinearAcrossTheBand()
    {
        Assert.That(CameraSwitchBlend.BossWeight(2850, 3000), Is.EqualTo(1f));
        Assert.That(CameraSwitchBlend.BossWeight(3000, 3000), Is.EqualTo(0.5f));
        Assert.That(CameraSwitchBlend.BossWeight(3150, 3000), Is.EqualTo(0f));
        Assert.That(CameraSwitchBlend.BossWeight(100, 3000), Is.EqualTo(1f));
        Assert.That(CameraSwitchBlend.BossWeight(9000, 3000), Is.EqualTo(0f));
    }

    /// <summary>The cut blend summed frame by frame at 30, 60, 144 and 400 fps: the weight at a time is the clock's, half way
    /// at 0.15 s within one frame's share, and done within one frame after 0.3 s.</summary>
    [Test]
    public void CutWeightFollowsTheClockAtEveryFrameRate()
    {
        foreach (int fps in Rates)
        {
            float dt = 1f / fps, elapsed = 0, last = 0;
            int frames = 0;
            while (CameraSwitchBlend.CutWeight(elapsed) < 1f)
            {
                elapsed += dt; frames++;
                float w = CameraSwitchBlend.CutWeight(elapsed);
                Assert.That(w, Is.GreaterThanOrEqualTo(last), $"{fps} fps: never goes back");
                last = w;
                Assert.That(frames, Is.LessThan(10000));
            }
            Assert.That(elapsed, Is.LessThanOrEqualTo(CameraSwitchBlend.CutSeconds + dt + 1e-5f), $"{fps} fps: done");
            Assert.That(elapsed, Is.GreaterThanOrEqualTo(CameraSwitchBlend.CutSeconds - 1e-5f), $"{fps} fps: not before 0.3 s");
            float half = 0; for (float t = 0; t + dt <= 0.15f + 1e-6f; t += dt) half = CameraSwitchBlend.CutWeight(t + dt);
            Assert.That(half, Is.EqualTo(0.5f).Within(1.5f * dt / CameraSwitchBlend.CutSeconds + 1e-4f), $"{fps} fps: half way");
        }
        Assert.That(CameraSwitchBlend.CutWeight(0), Is.EqualTo(0f));
        Assert.That(CameraSwitchBlend.CutWeight(0.15f), Is.EqualTo(0.5f).Within(1e-6f));
    }

    [Test]
    public void AFrameOfTheSwitchesAllocatesNothing()
    {
        var t = new Target();
        var cam = new LocalTargetCamera(Prev(t.Position!.Value)) { ExitMargin = CameraSwitchBlend.LocalExitMargin };
        cam.Start(Setup(3), t);
        var boss = Boss(true);
        float sink = 0;
        for (int i = 0; i < 100; i++) sink += Step(i);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) sink += Step(i);
        long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(alloc, Is.Zero);
        Assert.That(sink, Is.Not.NaN);

        float Step(int i)
        {
            cam.Frame(1 / 144f, 0, t);
            boss.Frame(1 / 144f, Vector3.Zero, Vector3.Zero, new Vector3(1300 + i % 400, 0, 0));
            return CameraSwitchBlend.CutWeight(i * 0.001f) + boss.Distance;
        }
    }
}
