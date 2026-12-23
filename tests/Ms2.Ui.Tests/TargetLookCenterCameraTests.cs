using System.Numerics;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Trigger type 6 look-center camera (<see cref="TriggerObjects.ReadLookCenterCamera"/>, triggerservice.cpp:451-492;
/// <see cref="TargetLookCenterCamera"/>, targetlookcentercameramode.cpp:1-480).
/// </summary>
public class TargetLookCenterCameraTests
{
    [Test]
    public void TriggerType6DecodesAllThreeSubsAndIsNoLongerNotPorted()
    {
        Assert.That(TriggerObjects.NotPorted(TriggerObjects.TargetLookCenterCamera), Is.False);

        // Sub 0: center (1, 2, 3), outer 7, inner 7
        var r0 = new ByteReader(Convert.FromHexString("000000803F00000040000040400700000007000000"));
        var c0 = TriggerObjects.ReadLookCenterCamera(r0);
        Assert.That(c0.Sub, Is.EqualTo(0));
        Assert.That(c0.Center, Is.EqualTo(new Vector3(1f, 2f, 3f)));
        Assert.That(c0.OuterRadius, Is.EqualTo(7f));
        Assert.That(c0.InnerRadius, Is.EqualTo(7f));
        Assert.That(r0.Available, Is.EqualTo(0));

        // Sub 1: inner check bool
        var r1 = new ByteReader(Convert.FromHexString("0101"));
        var c1 = TriggerObjects.ReadLookCenterCamera(r1);
        Assert.That(c1.Sub, Is.EqualTo(1));
        Assert.That(c1.Flag, Is.True);
        Assert.That(r1.Available, Is.EqualTo(0));

        // Sub 2: fixed yaw bool + radian float 1.5
        var r2 = new ByteReader(Convert.FromHexString("02010000C03F"));
        var c2 = TriggerObjects.ReadLookCenterCamera(r2);
        Assert.That(c2.Sub, Is.EqualTo(2));
        Assert.That(c2.Flag, Is.True);
        Assert.That(c2.Radian, Is.EqualTo(1.5f).Within(1e-5f));
        Assert.That(r2.Available, Is.EqualTo(0));
    }

    [Test]
    public void RingCheckFixedYawAndTransitionWindowMatchClient()
    {
        var start = new LocalCameraSetting(34f, 250f, 18000f, new Vector3(0, 0, 800), Vector3.Zero);
        var prev = new LocalCameraPrev { Type = 2, Distance = 800f, Yaw = 0f, Pitch = 0.7853982f, Nearest = 150f, Farthest = 1000f };
        var cam = new TargetLookCenterCamera(start, prev, (2f, 2f, 1f));

        cam.ApplyCommand(new TriggerLookCenterCamera(0, new Vector3(100, 0, 0), OuterRadius: 500f, InnerRadius: 200f), 1000);
        Assert.That(cam.HasCenter, Is.True);
        // InnerCheck is false: inside outer radius is allowed, outside outer radius is not
        Assert.That(cam.IsInsideAllowedRing(new Vector3(400, 0, 0)), Is.True);
        Assert.That(cam.IsInsideAllowedRing(new Vector3(700, 0, 0)), Is.False);

        // InnerCheck true: only inside innerRadius is allowed; ring between inner and outer updates yaw toward center
        cam.ApplyCommand(new TriggerLookCenterCamera(1, Flag: true), 2000);
        Assert.That(cam.IsInsideAllowedRing(new Vector3(250, 0, 0)), Is.True);
        Assert.That(cam.IsInsideAllowedRing(new Vector3(400, 0, 0)), Is.False);
        Assert.That(cam.IsYawTransitionActive(2500), Is.True);
        Assert.That(cam.IsYawTransitionActive(3600), Is.False);

        // Fixed yaw transitions smoothly at 3 rad/s during the 1500 ms window, then snaps after window
        cam.ApplyCommand(new TriggerLookCenterCamera(2, Flag: true, Radian: 1.5f), 4000);
        cam.Frame(0.1f, new Vector3(400, 0, 0), 4100);
        Assert.That(cam.Yaw, Is.EqualTo(0.3f).Within(1e-3f));

        cam.Frame(0.1f, new Vector3(400, 0, 0), 6000);
        Assert.That(cam.Yaw, Is.EqualTo(1.5f).Within(1e-3f));
    }

    /// <summary>
    /// Frame-rate-independent easing (CTargetLookCenterCameraMode::vfunc_39 @0x140a4da10, targetlookcentercameramode.cpp:343-352):
    /// matches the original formula at 60 fps, keeps the t60 > 0.5 snap threshold identical at 60 / 144 / 240 fps,
    /// keeps near-gap blend consistent across 60 / 144 / 240 fps, and allocates 0 bytes per frame.
    /// </summary>
    [Test]
    public void EasingMatchesOriginalAt60FpsAndStaysConsistentAt144And240Fps()
    {
        static TargetLookCenterCamera Make(float loose = 0.08f)
        {
            var start = new LocalCameraSetting(34f, 250f, 18000f, Vector3.Zero, Vector3.Zero);
            var prev = new LocalCameraPrev { Type = 0, Distance = 800f, Yaw = 0f, Pitch = 0.7853982f, Nearest = 150f, Farthest = 1000f };
            var c = new TargetLookCenterCamera(start, prev, (loose, loose, 0.03f));
            c.Frame(1f / 60f, Vector3.Zero, 5000);   // first frame snaps shown = placed
            return c;
        }

        // Exact 60 fps check: gap = 200, loose = 0.08 -> t60 = 200 * 0.08 / 60 = 0.26667 (<= 0.5, no snap)
        var exact = Make(0.08f);
        var from = exact.Shown.Position;
        exact.Frame(1f / 60f, new Vector3(200, 0, 0), 5017);
        float wantT60 = 200f * 0.08f / 60f;
        Assert.That(Vector3.Distance(exact.Shown.Position, from + new Vector3(200f * wantT60, 0, 0)), Is.LessThan(1e-3f));

        // Snap threshold invariance (t60 > 0.5 when yaw lock expired): gap = 400, loose = 0.08 -> t60 = 0.5333 > 0.5
        foreach (int fps in new[] { 60, 144, 240 })
        {
            var snap = Make(0.08f);
            snap.Frame(1f / fps, new Vector3(400, 0, 0), 5000);
            Assert.That(Vector3.Distance(snap.Shown.Position, snap.Placed.Position), Is.LessThan(1e-3f), $"snap at {fps} fps");
        }

        // Near-gap blend parity across 60 / 144 / 240 fps over 1.0 s
        static (float Mid, float End) RunNear(int fps)
        {
            var c = Make(0.08f);
            float startX = c.Shown.Position.X;
            int steps = fps;
            float mid = 0;
            for (int i = 1; i <= steps; i++)
            {
                c.Frame(1f / fps, new Vector3(8, 0, 0), 5000 + (uint)(i * 1000 / fps));
                if (i == steps / 2) mid = c.Shown.Position.X - startX;
            }
            return (mid, c.Shown.Position.X - startX);
        }

        var r60 = RunNear(60);
        var r144 = RunNear(144);
        var r240 = RunNear(240);
        Assert.That(MathF.Abs(r144.Mid - r60.Mid), Is.LessThan(0.15f), $"near mid 144 {r144.Mid:F4} vs 60 {r60.Mid:F4}");
        Assert.That(MathF.Abs(r240.Mid - r60.Mid), Is.LessThan(0.15f), $"near mid 240 {r240.Mid:F4} vs 60 {r60.Mid:F4}");
        Assert.That(MathF.Abs(r144.End - r60.End), Is.LessThan(0.15f), $"near end 144 {r144.End:F4} vs 60 {r60.End:F4}");
        Assert.That(MathF.Abs(r240.End - r60.End), Is.LessThan(0.15f), $"near end 240 {r240.End:F4} vs 60 {r60.End:F4}");

        // Zero allocation per frame
        var allocCam = Make(0.08f);
        float sink = 0;
        long bytes = Ms2Godot.Tests.Alloc.Least(() =>
        {
            for (int i = 0; i < 600; i++)
            {
                allocCam.Frame(1f / 144f, new Vector3(i * 0.5f, 0, 0), 5000 + (uint)(i * 7));
                sink += allocCam.Shown.Position.X;
            }
        });
        Assert.That(bytes, Is.EqualTo(0), "bytes over 600 frames " + sink);
    }

    /// <summary>
    /// FUN_140a4d5f0 (@0x140a4d5f0, targetlookcentercameramode.cpp:240-289): out of the allowed ring the yaw is
    /// atan2(dir.x, dir.y) of the direction center to player, and the eye is player + (d sin yaw, d cos yaw, d cos pitch): the
    /// camera, the player and the center stand on one line, in that order, wherever the player is.
    /// </summary>
    [Test]
    public void TheCameraLooksOverThePlayerAtTheCenterFromEverySide([Values(0, 30, 90, 135, 200, 290)] int degrees)
    {
        var center = new Vector3(100, -200, 0);
        float a = degrees * MathF.PI / 180f;
        var player = center + 900f * new Vector3(MathF.Cos(a), MathF.Sin(a), 0);
        var start = new LocalCameraSetting(34f, 250f, 18000f, new Vector3(0, 0, 800), Vector3.Zero);
        var cam = new TargetLookCenterCamera(start, new LocalCameraPrev { Type = 2, Distance = 1000f, Yaw = 1f, Pitch = 0.5f, Nearest = 400f, Farthest = 1000f }, (2f, 2f, 1f));
        cam.ApplyCommand(new TriggerLookCenterCamera(0, center, OuterRadius: 500f, InnerRadius: 200f), 1000);
        cam.Frame(1f / 60f, player, 9000);
        var eye = cam.Placed.Position;
        var want = player + 1000f * new Vector3(MathF.Cos(a), MathF.Sin(a), MathF.Cos(0.5f));
        Assert.That(Vector3.Distance(eye, want), Is.LessThan(0.5f), $"eye {eye} want {want}");
    }

    static readonly LocalCameraPrev Follow = new()
    {
        Type = 2, Distance = 600f, Yaw = 1f, Pitch = 0.9f, Nearest = 400f, Farthest = 1200f, VAngleDeg = 30f, ExtraDistance = 200f,
        LooseFinal = 5f, LooseNow = 5f, LooseUpdate = 5f,
        Shown = new CameraPose(new Vector3(9000, 9000, 9000), Vector3.Zero), Placed = new CameraPose(new Vector3(9000, 9000, 9000), Vector3.Zero),
    };

    static TargetLookCenterCamera Entered() => new(new LocalCameraSetting(34f, 250f, 18000f, new Vector3(0, 0, 800), Vector3.Zero), Follow, (2f, 2f, 1f));

    static float Ground(CameraPose eye, Vector3 at) => new Vector2(eye.Position.X - at.X, eye.Position.Y - at.Y).Length();

    /// <summary>CameraMgr::SetMode ends in the mode's vfunc_6(1) (camera.cpp:2186), CTargetCameraMode's (targetcameramode.cpp:137-171)
    /// with m_f8 0: the distance becomes the farthest zoom and the first frame shows the placed camera at once.</summary>
    [Test]
    public void TheModeStartsAtTheFarthestZoomAndCutsToItsPlace()
    {
        var cam = Entered();
        cam.Frame(1f / 60f, Vector3.Zero, 9000);
        Assert.That(Ground(cam.Placed, Vector3.Zero), Is.EqualTo(1200f).Within(0.5f), "the farthest zoom, not the distance before");
        Assert.That(Vector3.Distance(cam.Shown.Position, cam.Placed.Position), Is.LessThan(1e-3f), "no ease from the camera before");
    }

    /// <summary>The mode's vfunc_9 is CTargetCameraMode's (targetcameramode.cpp:310-331) and its vfunc_8 takes the zoom as the follow
    /// mode does (targetlookcentercameramode.cpp:97-157, :172-176): the wheel and the held zoom actions move the distance.</summary>
    [Test]
    public void TheWheelAndTheZoomActionsMoveTheDistance()
    {
        var cam = Entered();
        cam.Frame(1f / 60f, Vector3.Zero, 9000);
        cam.Frame(1f / 60f, Vector3.Zero, 9016, new TargetLookCenterCamera.Input(Zoom: 1, Wheel: 3));
        for (int i = 0; i < 240; i++) cam.Frame(1f / 60f, Vector3.Zero, 9032);
        float near = Ground(cam.Placed, Vector3.Zero);
        Assert.That(near, Is.LessThan(1100f), "three notches in");
        for (int i = 0; i < 240; i++) cam.Frame(1f / 60f, Vector3.Zero, 9032, new TargetLookCenterCamera.Input(Zoom: 1));
        Assert.That(Ground(cam.Placed, Vector3.Zero), Is.EqualTo(400f).Within(1f), "held to the nearest");
        for (int i = 0; i < 600; i++) cam.Frame(1f / 60f, Vector3.Zero, 9032, new TargetLookCenterCamera.Input(Zoom: -1));
        Assert.That(Ground(cam.Placed, Vector3.Zero), Is.EqualTo(1400f).Within(1f), "out to the farthest and the player height");
    }

    /// <summary>vfunc_39 sets m_f4 from the near plane test of the shown camera (vfunc_38), and the next pass pushes the eye out by 10
    /// until the view is free (targetlookcentercameramode.cpp:117-157, :201-204).</summary>
    [Test]
    public void ABlockedViewPushesTheEyeOutUntilItIsFree()
    {
        var cam = Entered();
        cam.Frame(1f / 60f, Vector3.Zero, 9000);
        for (int i = 0; i < 240; i++) cam.Frame(1f / 60f, Vector3.Zero, 9032, new TargetLookCenterCamera.Input(Zoom: 1));
        cam.Blocked = (shown, look) => Ground(shown, look) < 700f;
        for (int i = 0; i < 240; i++) cam.Frame(1f / 60f, Vector3.Zero, 9032);
        Assert.That(Ground(cam.Shown, Vector3.Zero), Is.InRange(699f, 760f));
    }

    /// <summary>FUN_140a4d5f0 runs in every pass of vfunc_8 (targetlookcentercameramode.cpp:162, inside the loop of :103): in the 1500 ms
    /// window the yaw turns 3 radians a second in each, so a frame that pushes a blocked eye out in many passes turns as many steps.</summary>
    [Test]
    public void EveryPassOfAFrameTurnsTheYaw()
    {
        var cam = Entered();
        cam.Frame(1f / 60f, Vector3.Zero, 9000);
        cam.ApplyCommand(new TriggerLookCenterCamera(0, new Vector3(0, 100, 0), OuterRadius: 5000f, InnerRadius: 200f), 9000);
        cam.ApplyCommand(new TriggerLookCenterCamera(2, Flag: true, Radian: 3f), 10000);
        cam.Frame(1f / 60f, Vector3.Zero, 10010);
        Assert.That(cam.Yaw, Is.EqualTo(1f + 0.05f).Within(1e-3f), "one pass, one step");
        int shows = 0;
        cam.Blocked = (_, _) => ++shows <= 4;
        cam.Frame(1f / 60f, Vector3.Zero, 10020);
        Assert.That(shows, Is.EqualTo(5), "passes");
        Assert.That(cam.Yaw, Is.EqualTo(1f + 6 * 0.05f).Within(1e-3f), "a step a pass");
        var flat = new Vector2(cam.Placed.Position.X, cam.Placed.Position.Y);
        Assert.That(MathF.Atan2(flat.X, flat.Y), Is.EqualTo(cam.Yaw).Within(1e-3f), "the eye stands at the last pass's yaw");
    }

    /// <summary>The player's own zoom options reach the mode as the follow camera has them: the wider range, a coast that does not stop
    /// at the farthest zoom, and a view farther than the range left when the option falls comes back in.</summary>
    [Test]
    public void ThePlayersZoomOptionsReachTheMode()
    {
        var cam = Entered();
        var wide = new TargetLookCenterCamera.Input(Zoom: -1, ZoomOutScale: 2f);
        for (int i = 0; i < 900; i++) cam.Frame(1f / 60f, Vector3.Zero, 9000, wide);
        Assert.That(cam.Distance, Is.EqualTo(2 * 1200f + 200f).Within(1f), "twice the farthest and the player height");
        cam.Frame(1f / 60f, Vector3.Zero, 9000, new TargetLookCenterCamera.Input());
        Assert.That(cam.Distance, Is.EqualTo(1400f).Within(1f), "back in the field's own range");

        static float OneSwing(bool pass)
        {
            var c = Entered();
            c.Frame(1f / 60f, Vector3.Zero, 9000);
            for (int i = 0; i < 30; i++) c.Frame(1f / 60f, Vector3.Zero, 9000, new TargetLookCenterCamera.Input(Zoom: 1, PassFarthest: pass));
            for (int i = 0; i < 240; i++) c.Frame(1f / 60f, Vector3.Zero, 9000, new TargetLookCenterCamera.Input(PassFarthest: pass));
            c.Frame(1f / 60f, Vector3.Zero, 9000, new TargetLookCenterCamera.Input(Wheel: -40, PassFarthest: pass));
            for (int i = 0; i < 240; i++) c.Frame(1f / 60f, Vector3.Zero, 9000, new TargetLookCenterCamera.Input(PassFarthest: pass));
            return c.Distance;
        }
        Assert.That(OneSwing(false), Is.EqualTo(1200f).Within(1f), "the client's stop on the farthest zoom");
        Assert.That(OneSwing(true), Is.GreaterThan(1210f), "through it");
    }

    /// <summary>The inherited vfunc_11 and vfunc_29 (targetcameramode.cpp:402-408, :676-681): an option save during the mode.</summary>
    [Test]
    public void AnOptionSaveReachesTheMode()
    {
        var cam = Entered();
        cam.Frame(1f / 60f, Vector3.Zero, 9000);
        cam.ApplyOption(50f, 4f, 3f, 5f);
        cam.Frame(0f, Vector3.Zero, 9000);
        var p = cam.AsPrev();
        Assert.That((p.Setting.Fov, p.LooseFinal, p.LooseNow, p.LooseUpdate), Is.EqualTo((50f, 4f, 3f, 5f)));
        cam.SetFov(40f);
        Assert.That(cam.Setting.Fov, Is.EqualTo(40f));

        var boss = new BossTargetCamera(cam.Setting, cam.AsPrev(), (2f, 2f, 1f));
        boss.Start(Vector3.Zero, null);
        boss.ApplyOption(50f, 4f, 3f, 5f);
        p = boss.AsPrev();
        Assert.That((p.Setting.Fov, p.LooseFinal, p.LooseNow, p.LooseUpdate), Is.EqualTo((50f, 4f, 3f, 5f)), "the boss target mode");
    }

    /// <summary>vfunc_24 (targetlookcentercameramode.cpp:216-238): a new target starts the mode's view again at the farthest zoom, the
    /// field's yaw and the player height of now, at once.</summary>
    [Test]
    public void ANewTargetStartsTheViewAgain()
    {
        var cam = Entered();
        cam.Frame(1f / 60f, Vector3.Zero, 9000);
        for (int i = 0; i < 240; i++) cam.Frame(1f / 60f, Vector3.Zero, 9000, new TargetLookCenterCamera.Input(Zoom: 1, Pitch: 1f));
        Assert.That(cam.Distance, Is.EqualTo(400f).Within(1f));
        var far = new Vector3(5000, 3000, 0);
        cam.Retarget(far, 2.5f, 1200f, 9000);
        Assert.That(cam.Yaw, Is.EqualTo(2.5f).Within(1e-4f), "no center: the field's yaw");
        Assert.That(cam.Distance, Is.EqualTo(1200f).Within(1e-3f));
        Assert.That(Ground(new CameraPose(cam.Setting.Position, default), far), Is.EqualTo(1200f).Within(0.5f), "the setting is at the new target");
        cam.Frame(1f / 60f, far, 9000);
        Assert.That(Vector3.Distance(cam.Shown.Position, cam.Placed.Position), Is.LessThan(1e-3f), "a cut");
        for (int i = 0; i < 600; i++) cam.Frame(1f / 60f, far, 9000, new TargetLookCenterCamera.Input(Zoom: -1));
        Assert.That(cam.Distance, Is.EqualTo(2400f).Within(1f), "the new player height");

        // with a center and a yaw transition under way: the yaw step has no time, so it does not ease
        cam.ApplyCommand(new TriggerLookCenterCamera(0, new Vector3(5000, 0, 0), OuterRadius: 100f, InnerRadius: 0f), 9000);
        cam.ApplyCommand(new TriggerLookCenterCamera(1, Flag: true), 9000);
        cam.Retarget(far, 2.5f, 200f, 9010);
        Assert.That(cam.Yaw, Is.EqualTo(0f).Within(1e-4f), "away from the center at once");
        cam.Retarget(null, 1f, 200f, 9010);
        Assert.That(cam.Yaw, Is.EqualTo(0f).Within(1e-4f), "no target: nothing");
    }

    /// <summary>The turn keys (vfunc_9, vfunc_8 :164-190): the yaw and the angle go by the input times the frame's time.</summary>
    [Test]
    public void TheTurnKeysTurnTheCamera()
    {
        var cam = Entered();
        cam.Frame(1f / 60f, Vector3.Zero, 9000);
        float yaw = cam.Yaw, pitch = cam.Pitch;
        for (int i = 0; i < 30; i++) cam.Frame(1f / 60f, Vector3.Zero, 9032, new TargetLookCenterCamera.Input(Yaw: 1f, Pitch: 1f));
        Assert.That(cam.Yaw - yaw, Is.EqualTo(0.5f).Within(0.02f));
        Assert.That(pitch - cam.Pitch, Is.EqualTo(0.5f).Within(0.03f));
    }

    /// <summary>The look-center mode is a CTargetCameraMode: an extra distance glides its eye out and back as the follow
    /// camera's (worldservice_1.cpp:9845: mode 2 or 0x13), and a view zoomed in by hand stays.</summary>
    [Test]
    public void AnExtraDistanceGlidesOutAndBackInTheLookCenterMode()
    {
        static float Run(TargetLookCenterCamera c, float best, float scale)
        {
            float most = 0;
            for (int i = 0; i < 200; i++)
            {
                float d = c.Distance;
                c.Frame(1f / 60f, Vector3.Zero, 9000);
                most = MathF.Max(most, MathF.Abs(c.Distance - d));
                c.SetExtra(best, 200f, scale);
            }
            return most;
        }
        var cam = Entered();
        Assert.That(Run(cam, 200f, 2f), Is.Zero, "no source: nothing moves");
        float step = Run(cam, 600f, 3f);
        Assert.That(cam.Distance, Is.EqualTo(1800f));
        Assert.That(cam.ExtraDistance, Is.EqualTo(600f));
        Assert.That(step, Is.InRange(1f, 27f));
        Run(cam, 200f, 2f);
        Assert.That(cam.Distance, Is.EqualTo(1200f), "the distance it had");

        var near = Entered();
        near.Frame(1f / 60f, Vector3.Zero, 9000, new TargetLookCenterCamera.Input(Zoom: 1, Wheel: 6));
        Run(near, 200f, 2f);
        float by = near.Distance;
        Assert.That(by, Is.LessThan(1100f));
        Assert.That(Run(near, 600f, 3f), Is.Zero, "zoomed in: only the limit moves");
        Assert.That(near.Distance, Is.EqualTo(by));
    }
}
