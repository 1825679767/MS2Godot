using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Net;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The local camera mode (0x10, CLocalTargetCameraMode, localtargetcameramode.cpp) over a field's local camera setups
/// (WorldService::FUN_141bbd640, worldservice_1.cpp:10223-10253): the trigger's SetLocalCamera finds the first Operate 2
/// setup of its id (CameraMgr::FUN_140aecbb0, camera.cpp:1143-1194), the auto check the first Operate 1 or 3 setup the
/// player stands in (FUN_140aece50, :1197-1238), and the mode moves to the setup's view, holds it and moves back on an abort.
/// </summary>
[DataFixture]
public class LocalCameraTests
{
    sealed class Target : ILocalCameraTarget
    {
        public Vector3? Position { get; set; } = new Vector3(1000, 2000, 300);
        public bool IsPc { get; set; } = true;
        public Vector3 Rotation { get; set; } = new Vector3(0, 0, 90);
        public bool LocalCamerasOn { get; set; } = true;
        public Func<int, Vector3, bool> Box = (_, _) => false;
        public bool BoxContains(int boxId, Vector3 p) => Box(boxId, p);
    }

    const float Yaw = 0.6f, Pitch = 1.0f, Dist = 800f;

    /// <summary>A follow camera around the target with no look height (zoom heights 0).</summary>
    static LocalCameraPrev Prev(Vector3 center)
    {
        var eye = center + new Vector3(Dist * MathF.Sin(Yaw), Dist * MathF.Cos(Yaw), Dist * MathF.Cos(Pitch));
        var (rx, ry, rz) = CameraMath.Euler(eye.X, eye.Y, eye.Z, center.X, center.Y, center.Z);
        var rot = new Vector3(rx, ry, rz);
        return new LocalCameraPrev
        {
            Type = 2, Yaw = Yaw, Pitch = Pitch, Distance = Dist,
            Setting = new LocalCameraSetting(34, 250, 18000, eye, rot),
            Center = center, Shown = new CameraPose(eye, rot), Placed = new CameraPose(eye, rot),
            LooseFinal = 2, LooseNow = 2, LooseUpdate = 1, Nearest = 150, Farthest = 1000,
        };
    }

    static LocalCameraSetup Setup(int operate = 2, int id = 8002) => new()
    {
        Setting = new LocalCameraSetting(45, 100, 9000, new Vector3(1000, 2000, 300), new Vector3(0, 20, 135)),
        Operate = operate, LocalCameraId = id, Scope = 500, BoxId = 7,
        TargetDistance = 600, InterpolationTime = 1f, OffsetPosition = new Vector3(0, 0, 50),
        CharacterAngle = new Vector3(0, 0, 200), ChangeCharacterAngle = true, CharacterMovable = false,
        StartInterpolator = 1, EndInterpolator = 1, ZoomMin = -2, ZoomMax = 3, ZoomValue = 100,
    };

    static Vector3 Dir(Vector3 rot)
    {
        Span<double> m = stackalloc double[9];
        CameraMath.FromEuler(rot.X, rot.Y, rot.Z, m);
        return new Vector3((float)m[0], (float)m[3], (float)m[6]);
    }

    static void Near(Vector3 a, Vector3 b, string what, float tol = 0.05f) =>
        Assert.That((a - b).Length(), Is.LessThan(tol), $"{what}: {a} vs {b}");

    static void Run(LocalTargetCamera cam, Target t, float seconds, float dt = 1 / 60f, int zoom = 0)
    {
        for (float s = 0; s < seconds && cam.PendingMode == 0; s += dt) cam.Frame(dt, zoom, t);
    }

    /// <summary>CLocalTargetCameraMode::vfunc_34 (localtargetcameramode.h:54), asked by CameraMgr::FUN_140aed3e0 in the own
    /// pc's move gate (Unk_PCMove::FUN_141683ef0, unit_141682f80.cpp:515): a running setup with CharacterMovable off shuts
    /// the own keys (move, jump, casts, a clicked quick slot) until the mode is gone.</summary>
    [Test, NonParallelizable]   // sets the process-wide camera hook the key gate reads
    public void ASetupWithoutCharacterMovableShutsTheOwnKeys()
    {
        var keep = InputBlock.OwnCameraAllowsMove;
        try
        {
            LocalTargetCamera running = null;
            InputBlock.OwnCameraAllowsMove = () => running?.AllowsMove ?? true;
            Assert.That(InputBlock.OwnKeysBlocked, Is.False, "no local mode");
            foreach (bool movable in new[] { false, true })
            {
                var t = new Target();
                var s = Setup() with { CharacterMovable = movable };
                running = new LocalTargetCamera(Prev(t.Position.Value));
                running.Start(s, t);
                Run(running, t, s.InterpolationTime + 0.05f);
                Assert.That(running.AllowsMove, Is.EqualTo(movable), $"movable {movable}");
                Assert.That(InputBlock.OwnKeysBlocked, Is.EqualTo(!movable), $"own keys, movable {movable}");
                Assert.That(InputBlock.ClickedKeyBlocked, Is.EqualTo(!movable), $"clicked key, movable {movable}");
                Assert.That(InputBlock.RideeKeysBlocked, Is.EqualTo(!movable), $"own mount's keys, movable {movable}");
                Assert.That(MoveGate.Passes(false, false, 0, false, 0, InputBlock.OwnCameraAllowsMove()), Is.EqualTo(movable), $"gate, movable {movable}");
            }
            running = null;   // the mode left: every other mode passes (cameramode.h:173)
            Assert.That(InputBlock.OwnKeysBlocked, Is.False, "after the local mode");
        }
        finally { InputBlock.OwnCameraAllowsMove = keep; }
    }

    [Test]
    public void NormalizeDegreesAndEase()
    {
        Assert.That(new[] { LocalCameraSetup.NormalizeDegrees(-90), LocalCameraSetup.NormalizeDegrees(725.7f), LocalCameraSetup.NormalizeDegrees(360) },
            Is.EqualTo(new[] { 270f, 5f, 0f }));
        Assert.That(LocalTargetCamera.Ease(0.25f, 1), Is.EqualTo(0.25f));
        Assert.That(LocalTargetCamera.Ease(0.5f, 2), Is.EqualTo(MathF.Log(6f) / 2.397895f).Within(1e-6));
        Assert.That(LocalTargetCamera.Ease(0.5f, 3), Is.EqualTo((MathF.Exp(2.5f) - 1f) / 147.41316f).Within(1e-6));
        Assert.That(new[] { LocalTargetCamera.Ease(1, 2), LocalTargetCamera.Ease(1, 3), LocalTargetCamera.Ease(2, 0) }, Has.All.EqualTo(1f).Within(1e-5));
    }

    [Test]
    public void BoxContainsTurnsTheBoxAboutZ()
    {
        var c = new Vector3(100, 100, 0); var size = new Vector3(400, 100, 200);
        Assert.That(LocalCameraSetup.BoxContains(c, size, 0, c + new Vector3(190, 0, 0)), Is.True);
        Assert.That(LocalCameraSetup.BoxContains(c, size, 0, c + new Vector3(0, 60, 0)), Is.False);
        Assert.That(LocalCameraSetup.BoxContains(c, size, 90, c + new Vector3(190, 0, 0)), Is.False);
        Assert.That(LocalCameraSetup.BoxContains(c, size, 90, c + new Vector3(0, 190, 0)), Is.True);
        Assert.That(LocalCameraSetup.BoxContains(c, size, 0, c + new Vector3(0, 0, 101)), Is.False);
    }

    [Test]
    public void TheTriggerFindsTheFirstOperateTwoSetupOfItsId()
    {
        var a = Setup(1, 5); var b = Setup(2, 5); b.TargetDistance = 1; var b2 = Setup(2, 5); b2.TargetDistance = 2;
        var list = new List<LocalCameraSetup> { a, b, b2, Setup(2, 0) };
        Assert.That(LocalCameraSetup.FindTrigger(list, 5)?.TargetDistance, Is.EqualTo(1f));
        Assert.That(LocalCameraSetup.FindTrigger(list, 0), Is.Null);
        Assert.That(LocalCameraSetup.FindTrigger(list, 6), Is.Null);
        Assert.That(LocalCameraSetup.FindTrigger(new List<LocalCameraSetup> { a }, 5), Is.Null);
    }

    [Test]
    public void TheAutoCheckFindsTheFirstSetupTheTargetStandsIn()
    {
        var near = Setup(1); var box = Setup(3); box.BoxId = 9; var trig = Setup(2);
        var list = new List<LocalCameraSetup> { trig, box, near };
        var at = near.Setting.Position;
        Assert.That(LocalCameraSetup.FindAuto(list, at + new Vector3(500, 0, 0), (_, _) => false)?.Operate, Is.EqualTo(1));
        Assert.That(LocalCameraSetup.FindAuto(list, at + new Vector3(501, 0, 0), (_, _) => false), Is.Null);
        Assert.That(LocalCameraSetup.FindAuto(list, at, (id, _) => id == 9)?.Operate, Is.EqualTo(3));
        Assert.That(LocalCameraSetup.FindAuto(new List<LocalCameraSetup> { trig }, trig.Setting.Position, (_, _) => true), Is.Null);
    }

    /// <summary>vfunc_8's move in (:265-320): the camera eases from the follow camera to -dir * TargetDistance + the look
    /// point + OffsetPosition, the player turns to CharacterAngle (x, y kept), then the steady view takes the zoom steps.</summary>
    [Test]
    public void TheMoveInEndsAtTheSetupsViewAndTheZoomStepsClamp()
    {
        var t = new Target();
        var cam = new LocalTargetCamera(Prev(t.Position!.Value));
        var s = Setup();
        cam.Start(s, t);
        cam.Frame(1 / 60f, 0, t);
        Assert.That(cam.Steady, Is.False);
        Assert.That((cam.Placed.Position - Prev(t.Position.Value).Setting.Position).Length(), Is.LessThan(60f), "the first frame starts at the follow camera");
        Run(cam, t, 1.02f);
        var c = t.Position.Value + s.OffsetPosition;
        Assert.That(cam.Steady, Is.True);
        Near(cam.Placed.Position, c - Dir(s.Setting.Rotation) * 600, "steady");
        Assert.That(cam.Placed.Rotation, Is.EqualTo(s.Setting.Rotation));
        Assert.That(cam.Fov, Is.EqualTo(45f));
        Assert.That(t.Rotation, Is.EqualTo(new Vector3(0, 0, 200)));
        Run(cam, t, 5f);
        Near(cam.Shown.Position, cam.Placed.Position, "the shown camera catches up", 1f);
        Run(cam, t, 0.2f, zoom: -1);
        Assert.That(cam.ZoomStep, Is.EqualTo(3));
        Near(cam.Placed.Position, c - Dir(s.Setting.Rotation) * 900, "zoomed out to the max");
        Run(cam, t, 0.2f, zoom: 1);
        Assert.That(cam.ZoomStep, Is.EqualTo(-2));
        Near(cam.Placed.Position, c - Dir(s.Setting.Rotation) * 400, "zoomed in to the min");
        Assert.That(cam.PendingMode, Is.Zero);
    }

    /// <summary>A camera shake moves the local mode's eye through the inherited CTargetCameraMode::vfunc_3 (@0x14183bcd0), which
    /// clears m_f0: the next vfunc_39 takes the placed camera at once.</summary>
    [Test]
    public void AShakeMakesTheNextFrameTakeThePlacedCamera()
    {
        var t = new Target();
        var cam = new LocalTargetCamera(Prev(t.Position!.Value));
        cam.Start(Setup(), t);
        Run(cam, t, 0.3f);
        Assert.That((cam.Shown.Position - cam.Placed.Position).Length(), Is.GreaterThan(0.01f), "moving in, the shown camera trails the placed one");
        cam.PlaceNext();
        cam.Frame(1 / 60f, 0, t);
        Assert.That(cam.Shown, Is.EqualTo(cam.Placed), "the frame after the shake takes the placed camera");
    }

    /// <summary>The camera option page's save while this mode runs (CGameOptionCamera::vfunc_10, gameoption.cpp:512-528):
    /// vfunc_11 sets m_setting.m_0, vfunc_29 the loose, FUN_140d4fa10 (localtargetcameramode.cpp:401-407) the setup's fov,
    /// the previous mode's (m_1c4.m_0) and the start fov, so the steady view keeps the new fov and the move back hands it on.</summary>
    [Test]
    public void TheOptionSaveSetsTheFovEverywhereAndTheLoose()
    {
        var t = new Target();
        var cam = new LocalTargetCamera(Prev(t.Position!.Value));
        cam.Start(Setup(), t);
        Run(cam, t, 3f);
        Assert.That(cam.Steady, Is.True);
        cam.ApplyOption(52f, 0.1f, 0.2f, 0.3f);
        Assert.That((cam.Fov, cam.Setup.Setting.Fov, cam.PreviousSetting.Fov), Is.EqualTo((52f, 52f, 52f)));
        var p = cam.AsPrev();
        Assert.That((p.LooseFinal, p.LooseNow, p.LooseUpdate), Is.EqualTo((0.1f, 0.2f, 0.3f)));
        Run(cam, t, 0.5f);
        Assert.That(cam.Fov, Is.EqualTo(52f), "the steady view keeps the saved fov");
        cam.SetFov(30f);
        Assert.That(cam.Fov, Is.EqualTo(30f), "vfunc_11 alone (the mouse mode switch)");
    }

    /// <summary>Start (:352-372): the shorter way round goes through 360.</summary>
    [Test]
    public void ThePlayerTurnsTheShortWayRound()
    {
        var t = new Target { Rotation = new Vector3(3, 4, 350) };
        var s = Setup(); s.CharacterAngle = new Vector3(0, 0, 10);
        var cam = new LocalTargetCamera(Prev(t.Position!.Value));
        cam.Start(s, t);
        cam.Frame(0.5f, 0, t);
        Assert.That(t.Rotation.Z, Is.EqualTo(360f).Within(0.01f));
        Assert.That((t.Rotation.X, t.Rotation.Y), Is.EqualTo((3f, 4f)));
        Run(cam, t, 0.6f);
        Assert.That(t.Rotation, Is.EqualTo(new Vector3(3, 4, 370)));
        var u = new Target { Rotation = new Vector3(0, 0, 10) };
        s.CharacterAngle = new Vector3(0, 0, 350);
        cam = new LocalTargetCamera(Prev(u.Position!.Value));
        cam.Start(s, u);
        cam.Frame(0.5f, 0, u);
        Assert.That(u.Rotation.Z, Is.EqualTo(360f).Within(0.01f));
    }

    /// <summary>The abort (FUN_140d4f830, :376-397) and the move back (:189-262): it takes at most the move in's time, ends
    /// at the follow camera's yaw, pitch and distance about the look point, and sets the previous mode (2) pending with
    /// its setting.</summary>
    [Test]
    public void TurningTheLocalCamerasOffMovesBackAndSetsTheFollowModePending()
    {
        var t = new Target();
        var cam = new LocalTargetCamera(Prev(t.Position!.Value));
        cam.Start(Setup(), t);
        Run(cam, t, 0.5f);
        t.LocalCamerasOn = false;
        cam.Frame(1 / 60f, 0, t);
        Assert.That(cam.Returning, Is.True);
        t.LocalCamerasOn = true;
        Run(cam, t, 0.45f);
        Assert.That(cam.PendingMode, Is.Zero, "the move back takes the half second the move in had");
        Run(cam, t, 0.1f);
        Assert.That(cam.PendingMode, Is.EqualTo(2));
        var c = t.Position.Value;
        var eye = c + new Vector3(Dist * MathF.Sin(Yaw), Dist * MathF.Cos(Yaw), Dist * MathF.Cos(Pitch));
        Near(cam.Placed.Position, eye, "back at the follow camera");
        Assert.That(cam.ManagerSetting?.Position, Is.EqualTo(cam.Placed.Position));
        Assert.That(cam.ManagerSetting?.Fov, Is.EqualTo(34f));
        Assert.That(cam.Fov, Is.EqualTo(34f));
    }

    /// <summary>The auto check's modes: FUN_140aed4b0 (camera.cpp:1390-1407) is false for modes 1 and 3-10 and true for every
    /// other, and FUN_140aece50 (:1203-1206) skips the local mode itself; the enter builds over the follow or a local mode
    /// (the constructor's dynamic_cast branch, localtargetcameramode.cpp:122-128).</summary>
    [Test]
    public void TheAutoCheckRunsFromEveryModeButOneThreeToTenAndTheLocalOne()
    {
        foreach (int m in new[] { 0, 2, 11, 12, 15, 0x11, 0x20 })
            Assert.That(LocalCameraModes.AutoCheckRuns(m), Is.True, $"mode {m}");
        foreach (int m in new[] { 1, 3, 4, 5, 6, 7, 8, 9, 10, 0x10 })
            Assert.That(LocalCameraModes.AutoCheckRuns(m), Is.False, $"mode {m}");
        Assert.That(LocalCameraModes.AutoCheckMode(0x10), Is.True, "FUN_140aed4b0 itself holds for 0x10; the caller skips it");
        Assert.That(LocalCameraModes.BuildsOverTargetMode(2), Is.True);
        Assert.That(LocalCameraModes.BuildsOverTargetMode(0x10), Is.True);
        Assert.That(LocalCameraModes.BuildsOverTargetMode(4), Is.False, "the lock mode: STILL-OPEN");
        Assert.That(LocalCameraModes.BuildsOverTargetMode(3), Is.False, "the fly-by mode: STILL-OPEN");
    }

    /// <summary>The packet's enter while an auto local mode runs (camera.cpp:1172-1176: SetMode(0x10, 1) builds a new local
    /// mode over the running one): the new mode starts from the running one's shown and placed cameras and its setting, its
    /// m_1ec is 0x10 (localtargetcameramode.h:45), and it moves in to the trigger setup's view; its move back sets 0x10
    /// pending (vfunc_8's return, :~245).</summary>
    [Test]
    public void AnEnterOverARunningLocalModeBuildsOverIt()
    {
        var t = new Target();
        var auto = new LocalTargetCamera(Prev(t.Position!.Value));
        var a = Setup(1, 8001);
        a.Setting = a.Setting with { Fov = 50, Rotation = new Vector3(0, 30, 60) };
        auto.Start(a, t);
        Run(auto, t, 1.1f);
        auto.Frame(1 / 60f, 0, t);
        Assert.That(auto.Steady, Is.True);
        var prev = auto.AsPrev();
        Assert.That(prev.Type, Is.EqualTo(LocalCameraModes.LocalTarget));
        Assert.That(prev.Shown, Is.EqualTo(auto.Shown));
        Assert.That(prev.Placed, Is.EqualTo(auto.Placed));
        Assert.That(prev.Setting.Fov, Is.EqualTo(50f));

        var cam = new LocalTargetCamera(prev);
        Assert.That(cam.PreviousType, Is.EqualTo(0x10));
        Assert.That(cam.Shown, Is.EqualTo(auto.Shown), "starts from the running local mode's camera");
        Assert.That(cam.Placed, Is.EqualTo(auto.Placed));
        Assert.That(cam.Fov, Is.EqualTo(50f));
        var s = Setup();
        cam.Start(s, t);
        Run(cam, t, s.InterpolationTime + 0.05f);
        cam.Frame(1 / 60f, 0, t);
        Assert.That(cam.Steady, Is.True);
        var c = t.Position.Value + s.OffsetPosition;
        Near(cam.Placed.Position, c - Dir(s.Setting.Rotation) * s.TargetDistance, "at the trigger setup's view", 0.5f);
        Assert.That(cam.Fov, Is.EqualTo(45f));
        t.LocalCamerasOn = false;
        Run(cam, t, s.InterpolationTime + 0.1f);
        Assert.That(cam.PendingMode, Is.EqualTo(0x10), "the client's move back sets the local mode again (STILL-OPEN, class summary)");
    }

    [Test]
    public void AnAutoSetupAbortsOnceTheTargetLeavesItsScopeOrBox()
    {
        var t = new Target();
        var cam = new LocalTargetCamera(Prev(t.Position!.Value));
        cam.Start(Setup(1), t);
        Run(cam, t, 1.1f);
        t.Position = t.Position.Value + new Vector3(499, 0, 0);
        cam.Frame(1 / 60f, 0, t);
        Assert.That(cam.Returning, Is.False);
        t.Position = t.Position.Value + new Vector3(2, 0, 0);
        cam.Frame(1 / 60f, 0, t);
        Assert.That(cam.Returning, Is.True);

        var b = new Target { Box = (id, _) => id == 7 };
        cam = new LocalTargetCamera(Prev(b.Position!.Value));
        cam.Start(Setup(3), b);
        Run(cam, b, 1.1f);
        Assert.That(cam.Returning, Is.False);
        b.Box = (_, _) => false;
        cam.Frame(1 / 60f, 0, b);
        Assert.That(cam.Returning, Is.True);

        var trig = new Target();
        cam = new LocalTargetCamera(Prev(trig.Position!.Value));
        cam.Start(Setup(2), trig);
        Run(cam, trig, 1.1f);
        trig.Position = trig.Position.Value + new Vector3(5000, 0, 0);
        cam.Frame(1 / 60f, 0, trig);
        Assert.That(cam.Returning, Is.False, "a trigger setup stays until its leave");
    }

    /// <summary>FUN_140d4fa60 (localtargetcameramode.cpp:410-431), the concert camera button's jump: refused during the move
    /// in; once the setup's view holds, the placed camera takes the variant's position and rotation, the shown camera the
    /// target's position with the variant's rotation, the zoom step is 0 and the next frames hold the variant's view.</summary>
    [Test]
    public void TheVariantJumpWaitsForTheSteadyViewAndThenHoldsTheVariant()
    {
        var t = new Target();
        var cam = new LocalTargetCamera(Prev(t.Position!.Value));
        var s = Setup();
        cam.Start(s, t);
        cam.Frame(1 / 60f, 0, t);
        var v = s;
        v.Setting = v.Setting with { Fov = 50, Position = new Vector3(1200, 2100, 400), Rotation = new Vector3(0, 30, 90) };
        v.TargetDistance = 900;
        Assert.That(cam.Jump(v, t), Is.False, "moving in");
        Run(cam, t, 1.02f);
        Run(cam, t, 0.1f, zoom: 1);
        Assert.That(cam.ZoomStep, Is.Not.Zero);
        Assert.That(cam.Jump(v, t), Is.True);
        Assert.That(cam.Placed, Is.EqualTo(new CameraPose(v.Setting.Position, v.Setting.Rotation)));
        Assert.That(cam.Shown, Is.EqualTo(new CameraPose(t.Position.Value, v.Setting.Rotation)));
        Assert.That(cam.ZoomStep, Is.Zero);
        Assert.That(cam.Setup.TargetDistance, Is.EqualTo(900f));
        Run(cam, t, 1f);
        Near(cam.Placed.Position, t.Position.Value + v.OffsetPosition - Dir(v.Setting.Rotation) * 900, "the variant's view");
        Assert.That(cam.Fov, Is.EqualTo(50f));
    }

    static string Attr(XElement e, string name) =>
        (string)e.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? "";

    /// <summary>
    /// Every local camera of every field and every SetLocalCamera of the trigger xmls. Each setup reads; each Operate 1
    /// setup is found by the auto check at its own position and each Operate 3 one inside its trigger box; each use whose
    /// id names an Operate 2 setup of its field runs the move in to the setup's view and the move back, and each other use
    /// finds no setup (the client's walk ends with nothing to do).
    /// </summary>
    static void EveryUse(string variable)
    {
        using var packs = new PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var xblocks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var withCameras = new List<string>();
        foreach (var x in packs.List(XBlock.Archive))
        {
            if (!x.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) || !x.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)) continue;
            string name = Path.GetFileNameWithoutExtension(x);
            xblocks[name] = name;
            if (packs.Read(XBlock.Archive, x).AsSpan().IndexOf("MS2LocalTargetCamera"u8) >= 0) withCameras.Add(name);
        }
        var maps = new Dictionary<string, FieldMap>(StringComparer.OrdinalIgnoreCase);
        FieldMap Map(string field) => maps.TryGetValue(field, out var m) ? m
            : maps[field] = xblocks.TryGetValue(field, out var n) ? FieldMap.Load(packs, flats, n) : null;

        static Func<int, Vector3, bool> Boxes(FieldMap map)
        {
            var boxes = new Dictionary<int, FieldEntity>();
            foreach (var e in map.Entities)
                if (e.HasMixin("MS2TriggerBox")) boxes[(int)e.Number("TriggerObjectID")] = e;
            static Vector3 V(Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);
            return (id, p) => boxes.TryGetValue(id, out var e)
                && LocalCameraSetup.BoxContains(V(e.Position), V(e.Vector("ShapeDimensions")), (float)e.RotationDeg.Z, p);
        }

        int setups = 0, autoFound = 0, boxless = 0;
        var operates = new SortedDictionary<int, int>();
        var unmovable = new List<string>();   // setups whose mode shuts the own pc's keys (vfunc_34, m_59 off)
        foreach (var field in withCameras)
        {
            var map = Map(field);
            var list = LocalCameraSetup.All(map.Entities);
            var box = Boxes(map);
            foreach (var s in list)
            {
                setups++;
                operates[s.Operate] = operates.GetValueOrDefault(s.Operate) + 1;
                if (!s.CharacterMovable) unmovable.Add($"{field} {s.LocalCameraId} (Operate {s.Operate})");
                Assert.That(s.Operate, Is.InRange(0, 3), field);
                Assert.That(s.InterpolationTime, Is.GreaterThanOrEqualTo(0f), field);
                Assert.That(s.CharacterAngle.Z, Is.InRange(0f, 359f), field);
                if (s.Operate == 1)
                {
                    Assert.That(LocalCameraSetup.FindAuto(list, s.Setting.Position, box), Is.Not.Null, $"{field} {s.LocalCameraId}");
                    autoFound++;
                }
                else if (s.Operate == 3)
                {
                    var b = map.Entities.FirstOrDefault(e => e.HasMixin("MS2TriggerBox") && (int)e.Number("TriggerObjectID") == s.BoxId);
                    if (b == null) { boxless++; continue; }
                    var p = new Vector3((float)b.Position.X, (float)b.Position.Y, (float)b.Position.Z);
                    Assert.That(LocalCameraSetup.FindAuto(list, p, box), Is.Not.Null, $"{field} box {s.BoxId}");
                    autoFound++;
                }
            }
        }

        int uses = 0, hits = 0, misses = 0, enters = 0, leaves = 0, noField = 0, overAuto = 0;
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("trigger/", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e, StringComparer.Ordinal))
        {
            var bytes = packs.Read("Xml", entry);
            if (bytes.AsSpan().IndexOf("SetLocalCamera"u8) < 0) continue;
            XDocument doc;
            try { doc = PackXml.Parse(bytes); } catch (System.Xml.XmlException) { continue; }
            string field = entry.Split('/')[1];
            foreach (var a in doc.Descendants("action").Where(a => Attr(a, "name").Equals("SetLocalCamera", StringComparison.OrdinalIgnoreCase)))
            {
                uses++;
                Assert.That(int.TryParse(Attr(a, "cameraId"), out int id), Is.True, $"{entry}: cameraId '{Attr(a, "cameraId")}'");
                string en = Attr(a, "enable").Trim();
                bool enter = en == "1" || en.Equals("true", StringComparison.OrdinalIgnoreCase);
                if (enter) enters++; else leaves++;
                var map = Map(field);
                if (map == null) { noField++; continue; }
                var list = LocalCameraSetup.All(map.Entities);
                if (LocalCameraSetup.FindTrigger(list, id) is not { } s)
                {
                    misses++;
                    Assert.That(list.Any(x => x.Operate == 2 && x.LocalCameraId == id && id != 0), Is.False, entry);
                    continue;
                }
                hits++;
                // the player somewhere in the field: the setup's own position
                var t = new Target { Position = s.Setting.Position, Rotation = new Vector3(0, 0, 45) };
                var cam = new LocalTargetCamera(Prev(t.Position.Value));
                cam.Start(s, t);
                Run(cam, t, s.InterpolationTime + 0.05f);
                cam.Frame(1 / 60f, 0, t);
                Assert.That(cam.Steady, Is.True, $"{entry} {id}");
                var c = t.Position.Value + s.OffsetPosition;
                Near(cam.Placed.Position, c - Dir(s.Setting.Rotation) * s.TargetDistance, $"{entry} {id}", 0.5f);
                Assert.That(cam.Fov, Is.EqualTo(s.Setting.Fov), $"{entry} {id}");
                Assert.That(cam.AllowsMove, Is.EqualTo(s.CharacterMovable), $"{entry} {id}");
                if (s.ChangeCharacterAngle) Assert.That(t.Rotation.Z % 360f, Is.EqualTo(s.CharacterAngle.Z % 360f).Within(0.01f), $"{entry} {id}");
                else Assert.That(t.Rotation, Is.EqualTo(new Vector3(0, 0, 45)), $"{entry} {id}");
                t.LocalCamerasOn = false;
                Run(cam, t, s.InterpolationTime + 0.1f);
                Assert.That(cam.PendingMode, Is.EqualTo(2), $"{entry} {id}");
                // the same enter while each auto setup of the field runs: built over that local mode
                if (!enter) continue;
                foreach (var au in list.Where(x => x.Operate is 1 or 3))
                {
                    overAuto++;
                    var ta = new Target { Position = s.Setting.Position, Rotation = new Vector3(0, 0, 45) };
                    var running = new LocalTargetCamera(Prev(ta.Position.Value));
                    running.Start(au, ta);
                    Run(running, ta, au.InterpolationTime + 0.05f);
                    var over = new LocalTargetCamera(running.AsPrev());
                    Assert.That(over.PreviousType, Is.EqualTo(0x10), $"{entry} {id} over {au.LocalCameraId}");
                    Assert.That(over.Shown, Is.EqualTo(running.Shown), $"{entry} {id} over {au.LocalCameraId}");
                    ta.Rotation = new Vector3(0, 0, 45);
                    over.Start(s, ta);
                    Run(over, ta, s.InterpolationTime + 0.05f);
                    over.Frame(1 / 60f, 0, ta);
                    Assert.That(over.Steady, Is.True, $"{entry} {id} over {au.LocalCameraId}");
                    Near(over.Placed.Position, c - Dir(s.Setting.Rotation) * s.TargetDistance, $"{entry} {id} over {au.LocalCameraId}", 0.5f);
                    Assert.That(over.Fov, Is.EqualTo(s.Setting.Fov), $"{entry} {id} over {au.LocalCameraId}");
                }
            }
        }
        TestContext.Progress.WriteLine($"{variable}: {withCameras.Count} fields with {setups} local cameras (Operate {string.Join(", ", operates.Select(kv => $"{kv.Key}: {kv.Value}"))}), "
            + $"{autoFound} found by the auto check, {boxless} Operate 3 without their box, CharacterMovable off: {string.Join(", ", unmovable)}; {uses} SetLocalCamera uses ({enters} enter, {leaves} leave): "
            + $"{hits} name an Operate 2 setup, {misses} none, {noField} in a field without an xblock; {overAuto} enters over an auto setup of the same field");
        Assert.That(setups, Is.GreaterThan(100));
        Assert.That(hits, Is.GreaterThan(50));
        Assert.That(operates.GetValueOrDefault(1), Is.GreaterThan(0));
        Assert.That(operates.GetValueOrDefault(3), Is.GreaterThan(0));
    }

    [Test] [GameData("kms")] public void EveryKmsUse() => EveryUse("MS2_DATA");
    [Test] [GameData("gms2")] public void EveryGms2Use() => EveryUse("MS2_GMS2_DATA");
}
