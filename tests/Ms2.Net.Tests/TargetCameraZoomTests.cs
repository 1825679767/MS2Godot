using System.Numerics;
using Ms2.Formats.World;
using NUnit.Framework;
namespace Ms2.Net.Tests;

/// <summary>
/// The follow camera's distance passes (CTargetCameraMode::vfunc_8 @0x14183a560): at the farthest zoom plus the player's
/// height, a wheel-out notch while the player walks. The client adds a pass only while the target moved farther than the
/// pass's eye step before FUN_14183bfd0 clamps and places it (targetcameramode.cpp:224-233), so at the clamp the coast does
/// not run a pass per step in one frame (and the shown camera does not ease a whole coast's worth of passes at once).
/// </summary>
public class TargetCameraZoomTests
{
    /// <summary>The shown camera: it takes the placed eye, and its near plane is blocked while the eye is within
    /// <see cref="Radius"/> of <see cref="Obstacle"/> (a bush the eye passes through).</summary>
    sealed class View : ITargetCameraView
    {
        public Vector3? Obstacle;
        public float Radius = 80f;
        public int Shows;
        public bool Show(Vector3 eye, Vector3 look, Vector3 offset, float dt)
        {
            Shows++;
            return Obstacle is { } o && Vector3.Distance(eye, o) < Radius;
        }
    }

    const float Dt = 1f / 60f, Speed = 350f;   // a 60 fps frame, the player's run speed in units a second
    static readonly float Yaw = (45f + 180f) * MathF.PI / 180f;   // hangle 45 (the default field camera)

    static TargetCameraZoom AtFarthest(Vector3 start, View view)
    {
        var z = new TargetCameraZoom { Setting = new FieldCamera() };
        z.Reset();
        z.Update(start, Yaw, Dt, 0, view);
        for (int i = 0; i < 4; i++)                       // out to the farthest + the player's height
            for (int f = 0; f < 30; f++) z.Update(start, Yaw, Dt, f == 0 ? -1 : 0, view);
        Assert.That(z.Distance, Is.EqualTo(z.Setting.Distance + z.ExtraDistance).Within(0.01f));
        return z;
    }

    /// <summary>The ground direction from the target toward the camera (Godot x, z).</summary>
    static Vector3 TowardCamera => Vector3.Normalize(new Vector3(MathF.Sin(Yaw), 0, -MathF.Cos(Yaw)));

    [TestCase(0f)]     // toward the camera
    [TestCase(90f)]    // across the view
    [TestCase(270f)]
    public void WheelOutAtFarthestWhileWalkingTakesOnePassAFrame(float turnDeg)
    {
        var view = new View();
        var at = new Vector3(-4715.5f, 719.9f, 212.7f);
        var z = AtFarthest(at, view);
        var dir = Vector3.Transform(TowardCamera, Matrix4x4.CreateRotationY(turnDeg * MathF.PI / 180f));
        int most = 0;
        for (int f = 0; f < 240; f++)
        {
            at += dir * Speed * Dt;
            int passes = z.Update(at, Yaw, Dt, f % 15 == 0 ? -1 : 0, view);
            most = Math.Max(most, passes);
            Assert.That(z.Distance, Is.EqualTo(z.Setting.Distance + z.ExtraDistance).Within(0.01f), $"frame {f}");
        }
        Assert.That(most, Is.LessThanOrEqualTo(2), "passes in one frame");
    }

    [Test]
    public void BlockedAtFarthestWhileWalkingKeepsTheDistance()
    {
        // walking toward the camera at the farthest zoom with wheel-out notches, the placed eye passes through a bush: the
        // blocked view pushes the eye out (vfunc_39: m_84 = -10, :869-871), never in, and the clamp holds it at the farthest
        var view = new View();
        var at = new Vector3(-4715.5f, 719.9f, 212.7f);
        var z = AtFarthest(at, view);
        var eye0 = z.PlacedEye!.Value;
        view.Obstacle = eye0 + TowardCamera * (Speed * 1.0f);    // the eye reaches it after about a second
        float least = float.MaxValue;
        int blocked = 0;
        for (int f = 0; f < 150; f++)
        {
            at += TowardCamera * Speed * Dt;
            int passes = z.Update(at, Yaw, Dt, f % 6 == 0 ? -1 : 0, view);
            Assert.That(passes, Is.LessThanOrEqualTo(TargetCameraZoom.MaxPasses + 1));
            if (z.Blocked) blocked++;
            least = MathF.Min(least, z.Distance);
        }
        Assert.That(blocked, Is.GreaterThan(0), "the eye went through the obstacle");
        Assert.That(least, Is.EqualTo(z.Setting.Distance + z.ExtraDistance).Within(0.01f), "distance");
    }

    [Test]
    public void TheHeldZoomKeysPushScalesWithTheFramesTimeUpTo1Over15()
    {
        // targetcameramode.cpp:257-271: the push is x * |x| * clamp(fTime, 0, 1/15) * 2000, so a held key zooms as far a second at 144 Hz as at 60
        foreach (var (dt, expect) in new[] { (1f / 60, 2000f / 60), (1f / 144, 2000f / 144), (1f / 30, 2000f / 30), (0.5f, 2000f / 15) })
        {
            var z = new TargetCameraZoom { Setting = new FieldCamera() };
            z.Reset();
            z.Update(new Vector3(0, 0, 0), Yaw, dt, 1, new View());
            Assert.That(z.Velocity, Is.EqualTo(expect).Within(0.01f), $"a held key in a {dt} s frame");
        }
    }

    /// <summary>Runs <paramref name="seconds"/> at <paramref name="fps"/> after a wheel turn of <paramref name="notches"/> in
    /// the first frame, from <paramref name="from"/>; the settled distance.</summary>
    static float AfterWheel(float fps, int notches, float from, float seconds = 2f, bool passFarthest = false)
    {
        var z = new TargetCameraZoom { Setting = new FieldCamera(), PassFarthest = passFarthest };
        z.Reset();
        z.SetView(from, null);
        var view = new View();
        float dt = 1f / fps;
        int frames = (int)MathF.Ceiling(seconds * fps);
        for (int f = 0; f < frames; f++) z.Update(Vector3.Zero, Yaw, dt, 0, view, f == 0 ? notches : 0);
        Assert.That(z.Velocity, Is.EqualTo(0f), "the coast has ended");
        return z.Distance;
    }

    [TestCase(30f)]
    [TestCase(60f)]
    [TestCase(144f)]
    [TestCase(240f)]
    [TestCase(400f)]
    public void AWheelNotchZoomsAsFarAtAnyFrameRate(float fps)
    {
        // a notch pushes as a 60 fps frame does (2000 / 60), and the coast runs on its 60 fps grid, so it settles where it
        // does at 60 fps; the client's push scaled by the frame's time zoomed 2.4 times less far at 144 fps
        float at60 = AfterWheel(60f, 1, 700f);
        Assert.That(at60, Is.LessThan(700f - 100f), "one notch in moves the camera in");
        Assert.That(AfterWheel(fps, 1, 700f), Is.EqualTo(at60).Within(0.5f), "one notch in");
        Assert.That(AfterWheel(fps, -1, 500f), Is.EqualTo(AfterWheel(60f, -1, 500f)).Within(0.5f), "one notch out");
    }

    [Test]
    public void TheCameraSpeedOptionsScaleTheWheelAndTheHeldPush()
    {
        // the camera speed options (CameraSensitivity): the mouse's scales a wheel notch, the pad's a held zoom; 1 is the plain push
        var plain = new TargetCameraZoom { Setting = new FieldCamera() };
        plain.Reset();
        plain.Update(Vector3.Zero, Yaw, Dt, 0, new View(), 1);
        Assert.That(plain.Velocity, Is.EqualTo(2000f / 60).Within(0.01f), "the default is the push as before");
        var wheel = new TargetCameraZoom { Setting = new FieldCamera(), WheelScale = 2f };
        wheel.Reset();
        wheel.Update(Vector3.Zero, Yaw, Dt, 0, new View(), 1);
        Assert.That(wheel.Velocity, Is.EqualTo(2 * 2000f / 60).Within(0.01f), "a notch at 200 %");
        var held = new TargetCameraZoom { Setting = new FieldCamera(), HeldScale = 0.5f, WheelScale = 3f };
        held.Reset();
        held.Update(Vector3.Zero, Yaw, Dt, -1, new View());
        Assert.That(held.Velocity, Is.EqualTo(-0.5f * 2000f / 60).Within(0.01f), "a held zoom at 50 %; the wheel scale stays off it");
    }

    [Test]
    public void NotchesInOneFrameEachPush()
    {
        // at a low frame rate a fast turn lands several notches in one frame: each pushes, as over several 60 fps frames
        var z = new TargetCameraZoom { Setting = new FieldCamera() };
        z.Reset();
        z.Update(Vector3.Zero, Yaw, 1f / 30, 0, new View(), 3);
        Assert.That(z.Velocity, Is.EqualTo(3 * 2000f / 60).Within(0.01f));
        z.Update(Vector3.Zero, Yaw, 1f / 30, 0, new View(), 9);
        Assert.That(z.Velocity, Is.EqualTo(150f), "still within 150");
    }

    [TestCase(30f)]
    [TestCase(60f)]
    [TestCase(144f)]
    public void AWheelOutStopsOnTheFarthestZoomByDefault(float fps)
    {
        // the client stops any coast that crosses the farthest zoom (1100, FUN_14183bfd0); another notch reaches the last 200
        Assert.That(AfterWheel(fps, -2, 1000f), Is.EqualTo(1100f).Within(0.01f), "out");
        Assert.That(AfterWheel(fps, 2, 1250f), Is.EqualTo(1100f).Within(0.01f), "in from the last 200");
        Assert.That(AfterWheel(fps, -2, 1100f), Is.EqualTo(1100f + 200f).Within(0.01f), "a notch out from the farthest zoom");
    }

    [TestCase(30f)]
    [TestCase(60f)]
    [TestCase(144f)]
    public void WithThePassOptionAWheelOutGlidesPastTheFarthestZoomToTheLast200(float fps)
    {
        // the option: the player's own zoom glides on to 1100 + 200 in one go (the same reach)
        Assert.That(AfterWheel(fps, -2, 1000f, passFarthest: true), Is.EqualTo(1100f + 200f).Within(0.01f));
        float back = AfterWheel(fps, 2, 1250f, passFarthest: true);
        Assert.That(back, Is.LessThan(1100f - 1f), "zooming in from the last 200 passes the farthest zoom too");
    }

    [Test]
    public void AGuidePushStillStopsOnTheFarthestZoom()
    {
        // the construction guide camera sets m_54 and pushes the zoom (SetZoomVelocity); that coast stops on m_54 as the client's
        var z = new TargetCameraZoom { Setting = new FieldCamera() };
        z.Reset();
        z.SetView(700f, null);
        z.SetMaxZoom(900f);
        z.Push(-80f);
        var view = new View();
        for (int f = 0; f < 120; f++) z.Update(Vector3.Zero, Yaw, Dt, 0, view);
        Assert.That(z.Distance, Is.EqualTo(900f).Within(0.01f));
    }

    [Test]
    public void AFrameWithWheelNotchesAllocatesNothing()
    {
        var z = new TargetCameraZoom { Setting = new FieldCamera() };
        z.Reset();
        var view = new View();
        long Run()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) z.Update(Vector3.Zero, Yaw, 1f / 144, 0, view, i % 50 == 0 ? 2 : i % 77 == 0 ? -3 : 0);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Run();
        Assert.That(Alloc.Least(Run), Is.EqualTo(0), "the least of up to 5 windows");
    }

    /// <summary>The farthest zoom is the field's distance + m_b4, and m_b4 is WorldService::GetPlayerHeight (@0x141bd4120,
    /// worldservice_1.cpp:7258-7267): the constants' CameraExtraDistance, 200, outside cube mode (it was 150 here).</summary>
    [Test]
    public void TheFarthestZoomIsTheDistancePlus200()
    {
        var z = new TargetCameraZoom { Setting = new FieldCamera() };
        z.Reset();
        var view = new View();
        for (int i = 0; i < 6; i++)
            for (int f = 0; f < 30; f++) z.Update(Vector3.Zero, Yaw, Dt, f == 0 ? -1 : 0, view);
        Assert.That(z.Distance, Is.EqualTo(1100f + 200f).Within(0.01f));
    }

    /// <summary>GetPlayerHeight adds the field's &lt;ui cameraExtraDistance&gt; only while the own pc is in cube mode.</summary>
    [TestCase(false, 200f)]
    [TestCase(true, 1200f)]
    public void TheFieldsExtraDistanceCountsOnlyInCubeMode(bool cube, float want)
    {
        var field = new FieldData { CameraExtraDistance = 1000f };
        Assert.That(TargetCameraZoom.ExtraDistanceOf(TargetCameraZoom.DefaultExtraDistance, field, cube), Is.EqualTo(want));
        Assert.That(TargetCameraZoom.ExtraDistanceOf(200f, null, true), Is.EqualTo(200f));
        var z = new TargetCameraZoom { Setting = new FieldCamera(), ExtraDistance = want };
        z.Reset();
        var view = new View();
        for (int i = 0; i < 12; i++)
            for (int f = 0; f < 30; f++) z.Update(Vector3.Zero, Yaw, Dt, f == 0 ? -1 : 0, view);
        Assert.That(z.Distance, Is.EqualTo(1100f + want).Within(0.01f));
    }

    /// <summary>The player wheels in from the farthest; the last notch's coast still runs when another mode takes over.</summary>
    static TargetCameraZoom WheeledIn(View view)
    {
        var z = new TargetCameraZoom { Setting = new FieldCamera() };
        z.Reset();
        for (int i = 0; i < 3; i++)
            for (int f = 0; f < 30; f++) z.Update(Vector3.Zero, Yaw, Dt, f == 0 ? 1 : 0, view);
        z.Update(Vector3.Zero, Yaw, Dt, 1, view);
        Assert.That(z.Distance, Is.LessThan(z.MaxZoom - 100f));
        Assert.That(z.Velocity, Is.Not.EqualTo(0f));
        return z;
    }

    /// <summary>The look point's height above the target the zoom places for its distance <paramref name="d"/>.</summary>
    static float HeightAt(TargetCameraZoom z, float d)
    {
        z.Place(Vector3.Zero, d, Yaw, out _, out var look, out _);
        return look.Y;
    }

    /// <summary>CTargetCameraMode::vfunc_6(1) (@0x14183a260, targetcameramode.cpp:136-171), run by every SetMode(2): a trigger
    /// camera's end, a fly-by's end and the camera reset set m_50 to the farthest (m_54) but keep the eye's offset m_8c (no
    /// vfunc_37), so the shown distance and angle stay and only the target height (vfunc_27) moves to the farthest's, until
    /// the next zoom coast measures m_50 from the eye again. The running retail client showed m_50 400 -> 1300 at a
    /// CameraReset with the view still zoomed in.</summary>
    [Test]
    public void TheFollowEntryKeepsTheShownZoomAndMovesOnlyTheHeight()
    {
        var view = new View();
        var z = WheeledIn(view);
        for (int f = 0; f < 120; f++) z.Update(Vector3.Zero, Yaw, Dt, 0, view);   // the coast settles
        float d = z.Distance;
        var offset = z.PlacedEye.Value - z.Look.Value;
        Assert.That(z.Look.Value.Y, Is.EqualTo(HeightAt(z, d)).Within(0.01f));
        Assert.That(HeightAt(z, d) - HeightAt(z, z.MaxZoom), Is.GreaterThan(10f));

        Assert.That(z.Enter(), Is.True);
        Assert.That(z.HeightDistance, Is.EqualTo(z.MaxZoom));
        for (int f = 0; f < 60; f++)
        {
            z.Update(Vector3.Zero, Yaw, Dt, 0, view);
            Assert.That(z.Distance, Is.EqualTo(d));
            Assert.That(Vector3.Distance(z.PlacedEye.Value - z.Look.Value, offset), Is.LessThan(0.01f));
            Assert.That(z.Look.Value.Y, Is.EqualTo(HeightAt(z, z.MaxZoom)).Within(0.01f));
        }

        // a wheel notch: the coast measures the distance from the eye, and the height follows it again
        for (int f = 0; f < 60; f++) z.Update(Vector3.Zero, Yaw, Dt, f == 0 ? -1 : 0, view);
        Assert.That(z.HeightDistance, Is.Null);
        Assert.That(z.Look.Value.Y, Is.EqualTo(HeightAt(z, z.Distance)).Within(0.01f));
    }

    /// <summary>vfunc_6 leaves m_84: a coast the other mode cut off goes on after the entry and drops the farthest's height;
    /// a rotation (targetcameramode.cpp:262-292) and an angle change measure m_50 again as well.</summary>
    [Test]
    public void TheFollowEntryKeepsTheCoastAndARotationEndsTheHeight()
    {
        var view = new View();
        var z = WheeledIn(view);
        float d = z.Distance, v = z.Velocity;
        Assert.That(z.Enter(), Is.True);
        Assert.That((z.Distance, z.Velocity), Is.EqualTo((d, v)));
        z.Update(Vector3.Zero, Yaw, Dt, 0, view);
        Assert.That(z.HeightDistance, Is.Null);
        Assert.That(z.Distance, Is.LessThan(d));

        for (int f = 0; f < 120; f++) z.Update(Vector3.Zero, Yaw, Dt, 0, view);
        z.Enter();
        z.Update(Vector3.Zero, Yaw, Dt, 0, view);
        Assert.That(z.HeightDistance, Is.EqualTo(z.MaxZoom));
        z.Update(Vector3.Zero, Yaw + 0.1f, Dt, 0, view);
        Assert.That(z.HeightDistance, Is.Null);

        z.Enter();
        z.Update(Vector3.Zero, Yaw + 0.1f, Dt, 0, view);
        Assert.That(z.HeightDistance, Is.EqualTo(z.MaxZoom));
        z.Pitch = 1f;
        z.Update(Vector3.Zero, Yaw + 0.1f, Dt, 0, view);
        Assert.That(z.HeightDistance, Is.Null);

        // a yaw changed while another mode ran is the entry's baseline, not a rotation
        z.Enter();
        z.Update(Vector3.Zero, Yaw - 0.2f, Dt, 0, view);
        Assert.That(z.HeightDistance, Is.EqualTo(z.MaxZoom));
        z.Update(Vector3.Zero, Yaw - 0.2f, Dt, 0, view);
        Assert.That(z.HeightDistance, Is.EqualTo(z.MaxZoom));
    }

    /// <summary>The local camera mode entered from the follow mode hands its cameras over on its leave (FUN_14183dfe0,
    /// m_f8 = 1, localtargetcameramode.cpp:147-155): that entry leaves m_50 as it is; m_f8 is cleared, so the next entry
    /// sets m_50 to the farthest, and the map leave (FUN_14183e040, camera.cpp:956-960) clears it as well.</summary>
    [Test]
    public void TheLocalModesHandOverKeepsTheZoomOnce()
    {
        var view = new View();
        var z = WheeledIn(view);
        float d = z.Distance, v = z.Velocity;
        z.HandOver();
        Assert.That(z.Enter(), Is.False);
        Assert.That(z.Distance, Is.EqualTo(d));
        Assert.That(z.Velocity, Is.EqualTo(v));
        Assert.That(z.HeightDistance, Is.Null);
        Assert.That(z.HandedOver, Is.False);
        Assert.That(z.Enter(), Is.True);
        Assert.That(z.Distance, Is.EqualTo(d));
        Assert.That(z.HeightDistance, Is.EqualTo(z.MaxZoom));

        z = WheeledIn(view);
        z.HandOver();
        z.Reset();
        Assert.That(z.HandedOver, Is.False);
        Assert.That(z.HeightDistance, Is.Null);
    }
}
