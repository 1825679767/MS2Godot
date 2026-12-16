using System.Numerics;
using Ms2.Formats.World;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CBossTargetCamera (bosstargetcamera.cpp) against values worked out by hand from the client code: the look
/// point (FUN_140a38570), the start (vfunc_6), the frame and its move input (vfunc_8) and the ease (vfunc_39).</summary>
public class BossTargetCameraTests
{
    /// <summary>Field 2000207's camera/map file as the client reads it (zoomOut stays 2000: the file spells it "zoomout").</summary>
    static BossTargetCameraData Field2000207() => new()
    {
        Distance = 1100, HAngleDeg = 180, VAngleDeg = 90,
        DistanceOffset = 1500, DetachDistance = 3000, ZoomOut = 2000, ViewOffsetZ = 375,
        LerpSpeedMin = 0.01f, LerpSpeedMax = 0.01f, LerpDelayDistanceMin = 500, LerpDelayDistanceMax = 3000,
    };

    /// <summary>99999906's values: the two speeds differ, so the delay range mixes them.</summary>
    static BossTargetCameraData Field99999906() => new()
    {
        Distance = 1100, HAngleDeg = 180, VAngleDeg = 90,
        DistanceOffset = 1500, DetachDistance = 3000, ZoomOut = 2000, ViewOffsetZ = 300,
        LerpSpeedMin = 0.0005f, LerpSpeedMax = 0.005f, LerpDelayDistanceMin = 500, LerpDelayDistanceMax = 3000,
    };

    static readonly LocalCameraSetting Follow = new(40, 250, 18000, new Vector3(1, 2, 3), new Vector3(90, 45, -40));

    static BossTargetCamera Camera(BossTargetCameraData data)
    {
        var c = new BossTargetCamera(Follow);
        c.Preset(data);
        return c;
    }

    static void Near(Vector3 got, Vector3 want, float within = 1e-3f) =>
        Assert.That(Vector3.Distance(got, want), Is.LessThan(within), $"got {got}, want {want}");

    /// <summary>The constructor (:138-139) gives m_6c 1.3089969 and m_68 pi; SetMode hands over the follow mode's fov and depth
    /// of field; a preset without the boss data (dynamic_cast fails) changes nothing; the boss data's angles go to radians
    /// (:330-331).</summary>
    [Test]
    public void ConstructorAndPreset()
    {
        var c = new BossTargetCamera(Follow);
        Assert.That(c.Pitch, Is.EqualTo(1.3089969f));
        Assert.That(c.Yaw, Is.EqualTo(3.1415927f));
        Assert.That((c.Setting.Fov, c.Setting.DofNear, c.Setting.DofFar), Is.EqualTo((40f, 250f, 18000f)));
        c.Preset(null);
        Assert.That((c.Pitch, c.Yaw, c.ViewOffsetZ), Is.EqualTo((1.3089969f, 3.1415927f, 200f)));
        c.Preset(Field2000207());
        Assert.That(c.Pitch, Is.EqualTo(90f * 3.1415927f / 180f));
        Assert.That(c.Yaw, Is.EqualTo(180f * 3.1415927f / 180f));
        Assert.That(c.ViewOffsetZ, Is.EqualTo(375f));
    }

    /// <summary>The start with no boss on 2000207: the look point is the player raised 375, the eye zoomOut (2000) away at
    /// yaw 180 and 90 from the up axis, so straight behind on -y at the look point's height: (100, -1800, 425) looking +y,
    /// the rotation (90, 90, 0) (the pole case of ToEulerAnglesXYZ: atan2(1, 0)). The shown camera is the placed one at once,
    /// with the follow mode's fov.</summary>
    [Test]
    public void StartWithoutABossLooksAtThePlayer()
    {
        var c = Camera(Field2000207());
        c.Start(new Vector3(100, 200, 50), null);
        Assert.That(c.Distance, Is.EqualTo(2000f));
        Near(c.Placed.Position, new Vector3(100, -1800, 425));
        Near(c.Placed.Rotation, new Vector3(90, 90, 0), 1e-2f);
        Assert.That(c.Shown, Is.EqualTo(c.Placed));
        Assert.That(c.Setting.Position, Is.EqualTo(c.Shown.Position));
        Assert.That(c.Setting.Fov, Is.EqualTo(40f));
    }

    /// <summary>A boss within reach: player (0, 0, 0), boss (600, 800, 100), both raised 375; the gap is
    /// sqrt(600^2 + 800^2 + 100^2) = 1004.988 plus distanceOffset 1500 = 2504.988, not over 3000, so the look point is the
    /// boss's x and y at the height halfway, 375 + 50 = 425, and the eye 2504.988 away. The start still uses zoomOut
    /// (m_50 is set after the look point, :154-155); the next frame uses the gap.</summary>
    [Test]
    public void ABossWithinReachIsFramedWithThePlayer()
    {
        var c = Camera(Field2000207());
        c.BossId = 7;
        var player = new Vector3(0, 0, 0);
        var boss = new Vector3(600, 800, 100);
        Near(c.LookAt(player, boss), new Vector3(600, 800, 425));
        Assert.That(c.Distance, Is.EqualTo(2504.988f).Within(1e-2f));
        c.Start(player, boss);
        Assert.That(c.Distance, Is.EqualTo(2000f));
        Near(c.Placed.Position, new Vector3(600, -1200, 425));
        c.Frame(1 / 60f, Vector3.Zero, player, boss);
        Assert.That(c.Distance, Is.EqualTo(2504.988f).Within(1e-2f));
        Near(c.Placed.Position, new Vector3(600, 800 - 2504.988f, 425), 1e-2f);
    }

    /// <summary>A boss too far: player (0, 0, 0), boss (2000, 0, 0): the gap 2000 + 1500 = 3500 is over detachDistance 3000,
    /// so the player's raised point stays and the eye is zoomOut away. No boss id (0) or no boss place gives the same.</summary>
    [Test]
    public void ABossOutOfReachLeavesThePlayerFramed()
    {
        var c = Camera(Field2000207());
        c.BossId = 7;
        Near(c.LookAt(Vector3.Zero, new Vector3(2000, 0, 0)), new Vector3(0, 0, 375));
        Assert.That(c.Distance, Is.EqualTo(2000f));
        Near(c.LookAt(Vector3.Zero, null), new Vector3(0, 0, 375));
        c.BossId = 0;
        Near(c.LookAt(Vector3.Zero, new Vector3(600, 800, 100)), new Vector3(0, 0, 375));
        Assert.That(c.Distance, Is.EqualTo(2000f));
    }

    /// <summary>Without a camera target the look point starts at 0 (ptRet zero, m_50 untouched) and a boss in reach of the
    /// origin still moves it (FUN_140a38570 :352-358).</summary>
    [Test]
    public void NoTargetStartsFromTheOrigin()
    {
        var c = Camera(Field2000207());
        c.BossId = 3;
        Near(c.LookAt(null, null), Vector3.Zero);
        // the origin is not raised; the boss is: (0, 1000, 750), gap 1250 + 1500 = 2750, look point (0, 1000, 375)
        Near(c.LookAt(null, new Vector3(0, 1000, 375)), new Vector3(0, 1000, 375));
        Assert.That(c.Distance, Is.EqualTo(2750f).Within(1e-3f));
    }

    /// <summary>The move input (vfunc_8 :180-191): m_50 grows by move.y times min(dt, 1/15) times the largest |component| on
    /// top of the look point's distance, and over detachDistance it goes back to zoomOut.</summary>
    [Test]
    public void MoveInputChangesTheDistanceForTheFrame()
    {
        var c = Camera(Field2000207());
        var player = new Vector3(0, 0, 0);
        c.Start(player, null);
        c.Frame(0.5f, new Vector3(0, 1, 0), player, null);        // step 1/15, max 1: 2000 + 1/15
        Assert.That(c.Distance, Is.EqualTo(2000f + 1f / 15f).Within(1e-3f));
        c.Frame(0.01f, new Vector3(0, -1, 0.5f), player, null);   // step 0.01, max 1: 2000 - 0.01
        Assert.That(c.Distance, Is.EqualTo(1999.99f).Within(1e-3f));
        c.Frame(0.1f, new Vector3(0, 300, 0), player, null);      // 2000 + 300 * (1/15 * 300) = 8000 > 3000: zoomOut
        Assert.That(c.Distance, Is.EqualTo(2000f));
        c.Frame(0.1f, Vector3.Zero, player, null);
        Assert.That(c.Distance, Is.EqualTo(2000f));
    }

    /// <summary>The ease (vfunc_39 :261-288) with 99999906's speeds 0.0005 / 0.005 over 500..3000: the first frame after the
    /// start takes the placed camera; then at 60 fps the shown one moves t60 = d * speed / 60 of the way (identical to the
    /// client's dt * d * speed at dt = 1/60): d 1000 gives r 0.2 and speed 0.0041 (t60 = 4.1 / 60); d 4000 gives 0.0005
    /// (t60 = 2 / 60); d 100 gives 0.005 (t60 = 0.5 / 60); d 130000 gives t60 = 65 / 60 &gt; 1, which lands.</summary>
    [TestCase(1000f, 4.1f / 60f)]
    [TestCase(4000f, 2f / 60f)]
    [TestCase(100f, 0.5f / 60f)]
    [TestCase(130000f, 1f)]
    public void TheShownCameraEasesBySpeedOverDistance(float d, float t)
    {
        var c = Camera(Field99999906());
        c.Start(Vector3.Zero, null);
        c.Frame(1f / 60f, Vector3.Zero, Vector3.Zero, null);
        var from = c.Shown.Position;
        c.Frame(1f / 60f, Vector3.Zero, new Vector3(d, 0, 0), null);
        Near(c.Placed.Position - from, new Vector3(d, 0, 0), 1e-2f);
        Near(c.Shown.Position, from + new Vector3(d * t, 0, 0), 1e-2f);
        Assert.That(c.Shown.Rotation, Is.EqualTo(c.Placed.Rotation));
        Assert.That(c.Setting.Position, Is.EqualTo(c.Shown.Position));
    }

    /// <summary>The near blend (:211-239): a gap of 10 or less that is not nearly 0 starts it with blend 0 that frame; the next
    /// frames within 10 add dt to the time and add Ease(time / 3, 3) = (e^(5 time / 3) - 1) / 147.41316 to t60, scaled to dt
    /// as 1 - (1 - t60)^(dt * 60); a gap of 10 or more ends it.</summary>
    [Test]
    public void ANearGapBlendsIn()
    {
        var c = Camera(Field2000207());     // speed 0.01 at any gap
        c.Start(Vector3.Zero, null);
        c.Frame(1f / 60f, Vector3.Zero, Vector3.Zero, null);
        float x0 = c.Shown.Position.X;
        // gap 8: the blend starts at 0, t60 = 8 * 0.01 / 60, at dt = 0.1 (6 frames) t = 1 - (1 - t60)^6
        c.Frame(0.1f, Vector3.Zero, new Vector3(8, 0, 0), null);
        float x1 = c.Shown.Position.X;
        float t1 = 1f - MathF.Pow(1f - 8f * 0.01f / 60f, 0.1f * 60f);
        Assert.That(x1 - x0, Is.EqualTo(8f * t1).Within(1e-3f));
        // next frame dt = 0.3: time 0.3, blend (e^0.5 - 1) / 147.41316, t60 = gap * 0.01 / 60 + blend
        c.Frame(0.3f, Vector3.Zero, new Vector3(8, 0, 0), null);
        float gap = 8f - (x1 - x0);
        float t60 = gap * 0.01f / 60f + (MathF.Exp(0.5f) - 1f) / 147.41316f;
        float want = 1f - MathF.Pow(1f - t60, 0.3f * 60f);
        Assert.That(c.Shown.Position.X - x1, Is.EqualTo(gap * want).Within(1e-3f));
    }

    /// <summary>The eye sits at a fixed yaw and angle from the look point (:192-194), so the placed rotation follows from
    /// m_68 and m_6c alone and stays while the boss comes into reach and the distance changes: the shown camera keeps it,
    /// the ease moving only the position (the RotationLerp branch :286-287 sees no difference). With yaw 135 and 60 from
    /// the up axis the eye is (d sin 135, d cos 135, d cos 60) from the look point.</summary>
    [Test]
    public void TheRotationFollowsTheAnglesAlone()
    {
        var data = Field99999906();
        data.HAngleDeg = 135; data.VAngleDeg = 60;
        var c = Camera(data);
        c.Start(Vector3.Zero, null);
        var rot = c.Placed.Rotation;
        var (x, y, z) = Ms2.Net.CameraMath.Euler(2000 * MathF.Sin(135 * MathF.PI / 180), 2000 * MathF.Cos(135 * MathF.PI / 180), 1000, 0, 0, 0);
        Near(rot, new Vector3(x, y, z), 1e-2f);
        c.BossId = 9;
        for (int i = 0; i < 120; i++)
        {
            c.Frame(1 / 60f, Vector3.Zero, Vector3.Zero, new Vector3(800 - 5 * i, 0, 0));
            Near(c.Placed.Rotation, rot, 1e-2f);
            Near(c.Shown.Rotation, rot, 1e-2f);
        }
        Assert.That(c.Distance, Is.EqualTo(205f + 1500f).Within(1e-2f));   // raised gap |(205, 0, 0)| + 1500
    }

    /// <summary>The frame runs every frame: 600 frames of a moving player and boss with input allocate nothing.</summary>
    [Test]
    public void FramesAllocateNothing()
    {
        var c = Camera(Field2000207());
        c.BossId = 4;
        c.Start(Vector3.Zero, new Vector3(500, 500, 0));
        float sink = 0;
        long least = Ms2Godot.Tests.Alloc.Least(() =>
        {
            for (int i = 0; i < 600; i++)
            {
                c.Frame(1 / 60f, i % 7 == 0 ? new Vector3(0, 1, 0) : Vector3.Zero, new Vector3(i, 0, 0), new Vector3(500, 500 + i, i % 50));
                sink += c.Shown.Position.X;
            }
        });
        Assert.That(least, Is.EqualTo(0), "bytes over 600 frames " + sink);
    }

    /// <summary>The mode over a previous one (CCameraMode::FUN_140afdaa0, cameramode.cpp:277-292): the distance, zoom range
    /// and heights come across; the preset's vfunc_16 / vfunc_18 replace the farthest distance and the heights with the map
    /// data's; a local mode built over it reads type 0x12, the angles, m_setting, the cameras and a look point (m_78) the
    /// mode never sets.</summary>
    [Test]
    public void HandsItsValuesToALocalModeBuiltOverIt()
    {
        var prev = new LocalCameraPrev { Type = 2, Distance = 800, Nearest = 150, Farthest = 1200, ZoomOutHeight = 10, ZoomInHeight = 20, Center = new Vector3(5, 6, 7) };
        var c = new BossTargetCamera(Follow, prev);
        var a = c.AsPrev();
        Assert.That((a.Type, a.Distance, a.Nearest, a.Farthest, a.ZoomOutHeight, a.ZoomInHeight), Is.EqualTo((0x12, 800f, 150f, 1200f, 10f, 20f)));
        Assert.That(a.Center, Is.EqualTo(Vector3.Zero));
        var data = Field2000207();
        data.ZoomOutHeightOffset = 30;
        data.ZoomInHeightOffset = 40;
        c.Preset(data);
        c.Start(new Vector3(100, 200, 50), null);
        a = c.AsPrev();
        Assert.That((a.Distance, a.Nearest, a.Farthest, a.ZoomOutHeight, a.ZoomInHeight), Is.EqualTo((2000f, 150f, 1100f, 30f, 40f)));
        Assert.That((a.Yaw, a.Pitch), Is.EqualTo((c.Yaw, c.Pitch)));
        Assert.That((a.Shown, a.Placed, a.Setting), Is.EqualTo((c.Shown, c.Placed, c.Setting)));
        Assert.That(LocalCameraModes.BuildsOverTargetMode(BossTargetCamera.ModeId), Is.True);
    }

    /// <summary>The loose (vfunc_6 :167-169, vfunc_39 :246-258): the start sets the three constants unscaled; each eased
    /// frame with a gap moves m_a0 toward m_9c by |m_a4| dt, landing on it when closer. 0.002 + 0.03 * 0.5 = 0.017, then a
    /// 10 s frame lands on 0.08. The camera's ease does not change with it.</summary>
    [Test]
    public void TheLooseStepsTowardItsFinalValue()
    {
        var c = new BossTargetCamera(Follow, default, (0.08f, 0.002f, 0.03f));
        c.Preset(Field2000207());
        c.Start(Vector3.Zero, null);
        Assert.That((c.AsPrev().LooseFinal, c.AsPrev().LooseNow, c.AsPrev().LooseUpdate), Is.EqualTo((0.08f, 0.002f, 0.03f)));
        c.Frame(0.5f, Vector3.Zero, Vector3.Zero, null);    // the first pass takes the placed camera
        Assert.That(c.AsPrev().LooseNow, Is.EqualTo(0.002f));
        c.Frame(0.5f, Vector3.Zero, new Vector3(100, 0, 0), null);
        Assert.That(c.AsPrev().LooseNow, Is.EqualTo(0.017f).Within(1e-6f));
        var other = new BossTargetCamera(Follow);
        other.Preset(Field2000207());
        other.Start(Vector3.Zero, null);
        other.Frame(0.5f, Vector3.Zero, Vector3.Zero, null);
        other.Frame(0.5f, Vector3.Zero, new Vector3(100, 0, 0), null);
        Assert.That(other.Shown, Is.EqualTo(c.Shown));
        c.Frame(10f, Vector3.Zero, new Vector3(300, 0, 0), null);
        Assert.That(c.AsPrev().LooseNow, Is.EqualTo(0.08f));
    }

    /// <summary>The look point and eye on 2000207's values for a player off the origin (FUN_140a38570, vfunc_8 :192-194):
    /// raised 375, zoomOut away straight behind on -y and level.</summary>
    [Test]
    public void WithoutABossTheCameraLooksAtThePlayerFromZoomOut()
    {
        var c = Camera(Field2000207());
        var at = c.LookAt(new Vector3(100, 200, 50), null);
        Assert.That(at, Is.EqualTo(new Vector3(100, 200, 425)));
        Assert.That(c.Distance, Is.EqualTo(2000f));
        c.Start(new Vector3(100, 200, 50), null);
        Near(c.Placed.Position, new Vector3(100, -1800, 425), 0.5f);
    }

    /// <summary>A mode SetMode(0x12) makes after a local mode, with no file data (the constructor's m_68 = pi, m_6c =
    /// 1.3089969, the default m_data, no boss): the eye zoomOut behind on -y and cos(75 degrees) of it up.</summary>
    [Test]
    public void ANewBossModeWithoutFileDataStartsAtItsConstructorState()
    {
        var c = new BossTargetCamera(Follow);
        Assert.That(c.BossId, Is.EqualTo(0));
        Assert.That(c.ViewOffsetZ, Is.EqualTo(200f));
        c.Start(Vector3.Zero, null);
        Near(c.Placed.Position, new Vector3(0, -2000, 200f + 2000f * 0.25881904f), 0.5f);
    }

    /// <summary>A boss 1000 across and 200 up on 2000207: the distance is their gap plus 1500, the look point the boss's x and
    /// y with the height half way between the raised points.</summary>
    [Test]
    public void ABossInRangeMovesTheTargetToItHalfWayUp()
    {
        var c = Camera(Field2000207());
        c.BossId = 7;
        var at = c.LookAt(Vector3.Zero, new Vector3(1000, 0, 200));
        Assert.That(c.Distance, Is.EqualTo(MathF.Sqrt(1000f * 1000f + 200f * 200f) + 1500f).Within(0.01f));
        Assert.That(at, Is.EqualTo(new Vector3(1000, 0, 475)));
    }

    /// <summary>1600 + 1500 is past the 3000 detach distance: the player stays framed from zoomOut.</summary>
    [Test]
    public void ABossPastDetachDistanceIsLeftOut()
    {
        var c = Camera(Field2000207());
        c.BossId = 7;
        var at = c.LookAt(Vector3.Zero, new Vector3(1600, 0, 0));
        Assert.That(at, Is.EqualTo(new Vector3(0, 0, 375)));
        Assert.That(c.Distance, Is.EqualTo(2000f));
    }

    /// <summary>vfunc_39's speed on the default m_data (0.001 / 0.005 over 1000-2000).</summary>
    [TestCase(500f, 0.005f)]
    [TestCase(999f, 0.005f)]
    [TestCase(1000f, 0.005f)]
    [TestCase(1500f, 0.003f)]
    [TestCase(2000f, 0.001f)]
    [TestCase(2500f, 0.001f)]
    public void TheLooseBlendsFromMaxToMinOverTheDelayRange(float gap, float want)
    {
        var c = new BossTargetCamera(Follow);
        Assert.That(c.LerpSpeed(gap), Is.EqualTo(want).Within(1e-6f));
    }

    /// <summary>
    /// Frame-rate-independent easing (CBossTargetCamera::vfunc_39 @0x140a37dd0, bosstargetcamera.cpp:278-288):
    /// matches the original client formula exactly at 60 fps (t = dist * speed / 60 + blend), keeps the same
    /// t60 > 1 snap threshold at 60 / 144 / 240 fps, and tracks the same curve across 60 / 144 / 240 fps for both
    /// large-gap ease and near-gap (<= 10) blend.
    /// </summary>
    [Test]
    public void EasingMatchesOriginalAt60FpsAndStaysConsistentAt144And240Fps()
    {
        // Exact 60 fps check: d = 1000 on 99999906 has speed 0.0041, t60 = 1000 * 0.0041 / 60
        var c60Exact = Camera(Field99999906());
        c60Exact.Start(Vector3.Zero, null);
        c60Exact.Frame(1f / 60f, Vector3.Zero, Vector3.Zero, null);
        var from = c60Exact.Shown.Position;
        c60Exact.Frame(1f / 60f, Vector3.Zero, new Vector3(1000, 0, 0), null);
        float wantT60 = 1000f * 0.0041f / 60f;
        Near(c60Exact.Shown.Position, from + new Vector3(1000f * wantT60, 0, 0), 1e-3f);

        // Snap threshold invariance (t60 > 1): on Field2000207 (speed 0.01), d = 6500 gives t60 = 1.0833 > 1 -> snap at 60, 144, 240 fps
        foreach (int fps in new[] { 60, 144, 240 })
        {
            var snap = Camera(Field2000207());
            snap.Start(Vector3.Zero, null);
            snap.Frame(1f / fps, Vector3.Zero, Vector3.Zero, null);
            snap.Frame(1f / fps, Vector3.Zero, new Vector3(6500, 0, 0), null);
            Near(snap.Shown.Position, snap.Placed.Position, 1e-3f);
        }

        // Trajectory parity across 60 / 144 / 240 fps over 1.0 s (both large gap and near-gap blend)
        static (float Mid, float End) RunGap(BossTargetCameraData data, float gap, int fps, float seconds)
        {
            var c = Camera(data);
            c.Start(Vector3.Zero, null);
            c.Frame(1f / fps, Vector3.Zero, Vector3.Zero, null);
            float startX = c.Shown.Position.X;
            int steps = (int)MathF.Round(seconds * fps);
            float mid = 0;
            for (int i = 1; i <= steps; i++)
            {
                c.Frame(1f / fps, Vector3.Zero, new Vector3(gap, 0, 0), null);
                if (i == steps / 2) mid = c.Shown.Position.X - startX;
            }
            return (mid, c.Shown.Position.X - startX);
        }

        // Near-gap (gap = 8, triggers 3 s blend): raw per-frame blend ran 2.4x/4x faster at 144/240 fps
        var b60 = RunGap(Field2000207(), 8f, 60, 1.0f);
        var b144 = RunGap(Field2000207(), 8f, 144, 1.0f);
        var b240 = RunGap(Field2000207(), 8f, 240, 1.0f);
        Assert.That(MathF.Abs(b144.Mid - b60.Mid), Is.LessThan(0.15f), $"near mid 144 {b144.Mid:F4} vs 60 {b60.Mid:F4}");
        Assert.That(MathF.Abs(b240.Mid - b60.Mid), Is.LessThan(0.15f), $"near mid 240 {b240.Mid:F4} vs 60 {b60.Mid:F4}");
        Assert.That(MathF.Abs(b144.End - b60.End), Is.LessThan(0.15f), $"near end 144 {b144.End:F4} vs 60 {b60.End:F4}");
        Assert.That(MathF.Abs(b240.End - b60.End), Is.LessThan(0.15f), $"near end 240 {b240.End:F4} vs 60 {b60.End:F4}");

        // Large-gap (gap = 4000, speed 0.01 -> t60 = 0.667 initially): raw dt diverged heavily at 144/240 fps
        var f60 = RunGap(Field2000207(), 4000f, 60, 0.25f);
        var f144 = RunGap(Field2000207(), 4000f, 144, 0.25f);
        var f240 = RunGap(Field2000207(), 4000f, 240, 0.25f);
        Assert.That(MathF.Abs(f144.End - f60.End) / 4000f, Is.LessThan(0.05f), $"far end 144 {f144.End:F2} vs 60 {f60.End:F2}");
        Assert.That(MathF.Abs(f240.End - f60.End) / 4000f, Is.LessThan(0.05f), $"far end 240 {f240.End:F2} vs 60 {f60.End:F2}");
    }
}
