using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.World;
using V3 = System.Numerics.Vector3;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/boss_camera.tscn) of the boss target mode (0x12) through <see cref="TriggerCamera"/>, with
/// the map camera data of the field as the field load reads it (<see cref="BossTargetCameraData.Load"/>):
/// - 02000207 (camera/map/02000207.xml, bosstarget): the map camera enters mode 0x12; the first frame takes the placed
///   camera with the file's values (viewOffsetZ 375, zoomOut 2000, hAngle 180, vAngle 90), worked out from
///   CBossTargetCamera vfunc_8 / FUN_140a38570 (bosstargetcamera.cpp:174-200, :350-390): the eye 2000 behind the player's
///   raised point along -y.
/// - A boss (FUN_140a38550) within detachDistance moves the look point the whole gap across and half of it up and sets the
///   distance to the gap plus distanceOffset; the shown camera eases there. One past detachDistance keeps the player's.
/// - The move input (m_138) changes the distance for its frame only (the look point resets it), and is cleared after.
/// - The boss id is set only in mode 0x12; SetTarget(player, 1) (vfunc_24) places the camera at once; SetMode(2) leaves.
/// - A field with a non-boss file (02000064) or a boss file with the setting off (99999906) stays in the follow mode.
/// - 02000207's Operate 1 local camera (scope 9000) takes over: the auto check runs in mode 0x12 (FUN_140aece50,
///   camera.cpp:1197-1238) and builds the local mode over the boss one, which is a CTargetCameraMode
///   (localtargetcameramode.cpp:114); leaving its scope returns to mode 0x12 as SetMode builds it (camera.cpp:2160-2190):
///   a new CBossTargetCamera without the map data's preset or a boss.
/// - <see cref="CameraSetting.Transform"/> and the mode's frames allocate nothing.
/// Needs MS2_DATA. Quits with 0 when it holds, else 1.
/// </summary>
public partial class BossCameraCheck : Node
{
    sealed class Follow : ITargetCamera, ILocalCameraFollow
    {
        public CameraSetting Setting => new()
        {
            Fov = 34, DofNear = 250, DofFar = 18000, Position = new Vector3(0, 0, 1000), Rotation = new Vector3(90, 45, 0),
        };
        public Ms2.Ui.LocalCameraPrev LocalPrev => default;
        public float FollowDistance => 800f;
        public (float Yaw, float PlayerHeight) FieldView => (0f, 200f);
        public void TakeShown(Ms2.Ui.CameraPose shown) { }
        public void Retarget(float? distance) { }
        public void EnterFollow() { }
    }

    sealed class Player : Ms2.Ui.ILocalCameraTarget
    {
        public V3? Position { get; set; }
        public bool IsPc => true;
        public V3 Rotation { get; set; }
        public bool LocalCamerasOn => true;
        public bool BoxContains(int boxId, V3 p) => false;
    }

    PackSet packs;
    readonly List<string> fails = new();
    readonly List<string> notes = new();
    bool done;

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    public override void _Process(double delta) => Done();

    BossTargetCameraData Data(int field)
    {
        var fd = FieldData.FindById(packs, field) ?? throw new InvalidOperationException($"no field {field}");
        return BossTargetCameraData.Load(packs, fd);
    }

    static (TriggerCamera, Player) Camera(V3 at)
    {
        var f = new Follow();
        var c = new TriggerCamera(f);
        var p = new Player { Position = at };
        c.Bind(f, p);
        return (c, p);
    }

    void Near(string what, V3 got, V3 want, float eps = 0.05f)
    {
        if ((got - want).Length() > eps) fails.Add($"{what}: {got} (want {want})");
    }

    void Near(string what, Vector3 got, V3 want, float eps = 0.05f) => Near(what, new V3(got.X, got.Y, got.Z), want, eps);

    // the placed eye and rotation (bosstargetcamera.cpp:192-197) for a look point, distance and the file's angles
    static (V3 Eye, V3 Rot) Placed(V3 at, float d, float yawDeg, float pitchDeg)
    {
        float yaw = yawDeg * 3.1415927f / 180f, pitch = pitchDeg * 3.1415927f / 180f;
        var eye = at + new V3(d * MathF.Sin(yaw), d * MathF.Cos(yaw), d * MathF.Cos(pitch));
        var (x, y, z) = Ms2.Net.CameraMath.Euler(eye.X, eye.Y, eye.Z, at.X, at.Y, at.Z);
        return (eye, new V3(x, y, z));
    }

    static void Frames(TriggerCamera c, float seconds)
    {
        for (float s = 0; s < seconds; s += 1 / 60f) c.Update(1 / 60f);
    }

    void Run()
    {
        packs = PackSet.Shared(Settings.DataDir);
        Entry();
        Boss();
        MoveAndRetarget();
        TriggerFlyBy();
        NotBoss();
        DetachSteps(false);
        DetachSteps(true);
        Takeover();
        Allocation();
    }

    /// <summary>The smooth_camera_switch option (TriggerCamera.SoftSwitches, not in the original): 02000207's boss walking
    /// away from the player 2 units a frame through detachDistance (gap = distance + distanceOffset 1500 against 3000). The
    /// original's placed eye jumps over a thousand units in the frame the gap passes it; with the option no frame moves it more
    /// than a few tens, and past the band the player is framed from zoomOut as in the original.</summary>
    void DetachSteps(bool soft)
    {
        var data = Data(2000207);
        var player = new V3(0, 0, 0);
        var bossAt = new V3(1000, 0, 0);
        var (c, _) = Camera(player);
        if (soft) c.SoftSwitches = static () => true;
        c.ObjectPosition = id => id == 77 ? bossAt : null;
        c.ApplyMapCamera(data);
        c.Update(1 / 60f);
        c.SetBoss(77);
        if (c.Boss is not { } b) { fails.Add("detach: no mode"); return; }
        c.Update(1 / 60f);
        var last = b.Placed.Position;
        float worst = 0;
        for (float x = 1000; x <= 2000; x += 2)
        {
            bossAt = new V3(x, 0, 0);
            c.Update(1 / 60f);
            worst = MathF.Max(worst, (b.Placed.Position - last).Length());
            last = b.Placed.Position;
        }
        string what = soft ? "smooth switch" : "original";
        notes.Add($"detach steps ({what}): worst placed eye step {worst:0.0} units a frame");
        if (soft && worst > 40f) fails.Add($"detach steps (smooth switch): the eye jumps {worst:0.0} in a frame");
        if (!soft && worst < 1000f) fails.Add($"detach steps (original): the eye's worst step {worst:0.0} (want the original's jump)");
        var (far, _) = Placed(player + new V3(0, 0, data.ViewOffsetZ), data.ZoomOut, data.HAngleDeg, data.VAngleDeg);
        Near($"detach steps ({what}) past the band", b.Placed.Position, far);
    }

    void Entry()
    {
        var data = Data(2000207);
        if (data == null) { fails.Add("2000207: no boss target camera data"); return; }
        var player = new V3(1200, -800, 300);
        var (c, _) = Camera(player);
        c.ApplyMapCamera(data);
        if (c.ModeType != TriggerCamera.BossTarget || c.Boss == null) { fails.Add($"2000207: mode {c.ModeType} (want 0x12)"); return; }
        c.Update(1 / 60f);
        var at = player + new V3(0, 0, data.ViewOffsetZ);
        var (eye, rot) = Placed(at, data.ZoomOut, data.HAngleDeg, data.VAngleDeg);
        // hAngle 180, vAngle 90: straight behind along -y, level with the raised point
        Near("2000207 eye by hand", eye, new V3(1200, -800 - 2000, 300 + 375), 0.5f);
        Near("2000207 first frame", c.Boss.Shown.Position, eye);
        Near("2000207 first frame rotation", c.Boss.Shown.Rotation, rot, 0.01f);
        if (c.Shown is not { } s) { fails.Add("2000207: no shown setting"); return; }
        Near("2000207 shown setting", s.Position, eye);
        if (s.Fov != 34 || s.DofNear != 250 || s.DofFar != 18000) fails.Add($"2000207: fov/dof {s.Fov} {s.DofNear} {s.DofFar} (the follow camera's)");
        if (c.Boss.Distance != data.ZoomOut) fails.Add($"2000207: distance {c.Boss.Distance}");
        notes.Add($"2000207 eye {c.Boss.Shown.Position}");
    }

    void Boss()
    {
        var data = Data(2000207);
        var player = new V3(0, 0, 0);
        var bossAt = new V3(1000, 0, 200);
        var (c, _) = Camera(player);
        c.ObjectPosition = id => id == 77 ? bossAt : null;
        c.SetBoss(77);   // before the mode: nothing
        c.ApplyMapCamera(data);
        if (c.Boss is not { } b) { fails.Add("boss: no mode"); return; }
        if (b.BossId != 0) fails.Add($"boss: id {b.BossId} set outside the mode");
        c.Update(1 / 60f);
        c.SetBoss(77);
        if (b.BossId != 77) fails.Add($"boss: id {b.BossId} (want 77)");
        Frames(c, 20f);
        var lift = new V3(0, 0, data.ViewOffsetZ);
        float gap = (bossAt - player).Length() + data.DistanceOffset;   // 1019.8 + 1500, under detachDistance 3000
        var at = player + lift + new V3(1000, 0, 100);                  // the whole gap across, half of it up
        var (eye, rot) = Placed(at, gap, data.HAngleDeg, data.VAngleDeg);
        if (MathF.Abs(b.Distance - gap) > 0.01f) fails.Add($"boss: distance {b.Distance} (want {gap})");
        Near("boss placed", b.Placed.Position, eye);
        Near("boss placed rotation", b.Placed.Rotation, rot, 0.01f);
        Near("boss shown eased", b.Shown.Position, eye, 1f);

        // over detachDistance: the player's point and the zoomOut distance
        bossAt = new V3(5000, 0, 0);
        c.Update(1 / 60f);
        var (far, _) = Placed(player + lift, data.ZoomOut, data.HAngleDeg, data.VAngleDeg);
        if (b.Distance != data.ZoomOut) fails.Add($"boss far: distance {b.Distance}");
        Near("boss far placed", b.Placed.Position, far);

        // no boss object found: the player's point
        bossAt = new V3(1000, 0, 200);
        c.ObjectPosition = _ => null;
        c.Update(1 / 60f);
        Near("boss gone placed", b.Placed.Position, far);
        notes.Add($"boss distance {gap:0.0}");
    }

    void MoveAndRetarget()
    {
        var data = Data(2000207);
        var (c, p) = Camera(V3.Zero);
        c.ApplyMapCamera(data);
        var b = c.Boss;
        if (b == null) { fails.Add("move: no mode"); return; }
        c.Update(1 / 60f);
        // m_50 += move.y * min(dt, 1/15) * max|move| after the look point set it to zoomOut (bosstargetcamera.cpp:178-187)
        c.SetMove(new V3(0, 1, 0));
        c.Update(0.5f);
        if (MathF.Abs(b.Distance - (data.ZoomOut + 1f / 15f)) > 1e-3f) fails.Add($"move: distance {b.Distance} (want {data.ZoomOut + 1f / 15f})");
        c.Update(1 / 60f);
        if (b.Distance != data.ZoomOut) fails.Add($"move: distance {b.Distance} the next frame (the move is cleared)");

        // SetTarget(player, 1): the camera is placed at the new target at once
        p.Position = new V3(4000, 4000, 0);
        c.RetargetMode();
        var (eye, _) = Placed(p.Position.Value + new V3(0, 0, data.ViewOffsetZ), data.ZoomOut, data.HAngleDeg, data.VAngleDeg);
        Near("retarget shown", b.Shown.Position, eye);

        // the exit: the follow mode
        c.SetMode(TriggerCamera.Target, true);
        if (c.ModeType != TriggerCamera.Target || c.Boss != null || c.Shown != null) fails.Add($"exit: mode {c.ModeType}");
        c.SetBoss(5);
        c.RetargetMode();
        c.Update(1 / 60f);
    }

    void TriggerFlyBy()
    {
        // a trigger camera with a start interpolation on the boss field: SetFlyBy then SetMode(4) fly from the boss mode's
        // shown camera to the lock mode, whose end runs the next camera step; its end flies back to the follow mode
        var data = Data(2000207);
        var (c, _) = Camera(V3.Zero);
        int steps = 0;
        c.RunNextCameraStep = () => steps++;
        c.ApplyMapCamera(data);
        c.Update(1 / 60f);
        if (c.Boss is not { } b) { fails.Add("fly-by: no mode"); return; }
        var from = b.Shown.Position;
        var to = new CameraSetting { Fov = 40, Position = new Vector3(100, 200, 300), Rotation = new Vector3(60, 0, 90) };
        c.SetFlyBy(c.MakeFlyBy(1f, to), 1, 1f);
        c.SetMode(TriggerCamera.Lock, false);
        if (c.ModeType != TriggerCamera.FlyBy) { fails.Add($"fly-by: mode {c.ModeType} after the trigger camera (want 3)"); return; }
        if (c.Boss != null) fails.Add("fly-by: the boss mode still shown");
        if (c.Shown is { } s0) Near("fly-by start", s0.Position, from, 1f);
        Frames(c, 1.2f);
        if (c.ModeType != TriggerCamera.Lock || steps != 1) fails.Add($"fly-by: mode {c.ModeType}, {steps} next steps at the end (want 4, 1)");
        if (c.Shown is { } s1) Near("fly-by end", s1.Position, new V3(100, 200, 300));
        c.SetFlyBy(c.MakeFlyBy(0.5f, c.TargetSetting), 1, 1f);
        c.SetMode(TriggerCamera.Target, true);
        Frames(c, 0.7f);
        if (c.ModeType != TriggerCamera.Target) fails.Add($"fly-by: mode {c.ModeType} after the end (want 2)");

        // Item 299: fly-by transition INTO BossTarget (camera.cpp:2063-2095) must enter FlyBy and land in BossTarget
        c.SetFlyBy(c.MakeFlyBy(0.5f, to), 1, 0.5f);
        c.SetMode(TriggerCamera.BossTarget, true);
        if (c.ModeType != TriggerCamera.FlyBy) fails.Add($"fly-by into BossTarget (299): mode {c.ModeType} (want 3)");
        Frames(c, 0.6f);
        if (c.ModeType != TriggerCamera.BossTarget || c.Boss == null)
            fails.Add($"fly-by into BossTarget (299): landed mode {c.ModeType}, boss={(c.Boss != null)} (want 0x12, True)");
    }

    void NotBoss()
    {
        // 2000064 turns the setting on but its file is no bosstarget; 99999906 has a bosstarget file with the setting off
        foreach (int field in new[] { 2000064, 99999906 })
        {
            if (FieldData.FindById(packs, field) == null) { notes.Add($"not boss: no field {field}"); continue; }
            var data = Data(field);
            if (data != null) fails.Add($"not boss {field}: boss target data read");
            var (c, _) = Camera(V3.Zero);
            c.ApplyMapCamera(data);
            if (c.ModeType != TriggerCamera.Target || c.Boss != null) fails.Add($"not boss {field}: mode {c.ModeType}");
        }
    }

    void Takeover()
    {
        var data = Data(2000207);
        var fd = FieldData.FindById(packs, 2000207);
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        var setups = Ms2.Ui.LocalCameraSetup.All(map.Entities);
        if (setups.Count != 1 || setups[0].Operate != 1 || setups[0].Scope != 9000) { fails.Add($"takeover: {setups.Count} local cameras"); return; }
        var cam = setups[0].Setting.Position;
        var (c, p) = Camera(cam + new V3(0, 0, -2000));   // within the scope
        c.Setups.AddRange(setups);
        c.ObjectPosition = _ => new V3(0, 0, 0);
        c.ApplyMapCamera(data);
        if (c.ModeType != TriggerCamera.BossTarget) { fails.Add($"takeover: mode {c.ModeType} after the map camera"); return; }
        c.SetBoss(3);
        var before = c.Boss.AsPrev();
        c.Update(1 / 60f);
        if (c.ModeType != TriggerCamera.LocalTarget || c.Local is not { } l) { fails.Add($"takeover: mode {c.ModeType} in the scope (want 0x10)"); return; }
        if (l.PreviousType != TriggerCamera.BossTarget) fails.Add($"takeover: previous mode {l.PreviousType}");
        if (l.PreviousSetting.Position != before.Setting.Position) fails.Add($"takeover: previous setting {l.PreviousSetting.Position} (want {before.Setting.Position})");
        if (l.Setup.Scope != 9000 || l.Setup.Setting.Position != cam) fails.Add($"takeover: setup {l.Setup.Scope} {l.Setup.Setting.Position}");

        // out of the scope: the local mode leaves (no interpolation time) and sets 0x12 pending
        p.Position = cam + new V3(0, 9500, 0);
        for (int i = 0; i < 5 && c.ModeType != TriggerCamera.BossTarget; i++) c.Update(1 / 60f);
        if (c.ModeType != TriggerCamera.BossTarget || c.Boss is not { } b) { fails.Add($"takeover: mode {c.ModeType} out of the scope (want 0x12)"); return; }
        // a new mode: no boss, the constructor's angles and the CBossTargetCameraData defaults (viewOffsetZ 200, zoomOut 2000)
        if (b.BossId != 0 || b.ViewOffsetZ != 200f || b.Yaw != 3.1415927f || b.Pitch != 1.3089969f || b.Distance != 2000f)
            fails.Add($"takeover: back in 0x12 boss {b.BossId} offset {b.ViewOffsetZ} angles {b.Yaw} {b.Pitch} distance {b.Distance}");
        // back into the scope: the local mode again
        p.Position = cam;
        c.Update(1 / 60f);
        if (c.ModeType != TriggerCamera.LocalTarget) fails.Add($"takeover: mode {c.ModeType} back in the scope");
        notes.Add($"takeover scope {setups[0].Scope} at {cam}");
    }

    void Allocation()
    {
        var data = Data(2000207);
        var (c, p) = Camera(V3.Zero);
        var bossAt = new V3(800, 300, 0);
        c.ObjectPosition = id => id == 9 ? bossAt : null;
        c.ApplyMapCamera(data);
        c.SetBoss(9);
        var s = new CameraSetting { Fov = 34, Position = new Vector3(1, 2, 3), Rotation = new Vector3(30, 0, 120) };
        Transform3D t = default;
        void Pass(int n)
        {
            for (int i = 0; i < n; i++)
            {
                p.Position = new V3(i % 50, 0, 0);
                c.SetMove(i % 3 == 0 ? new V3(0, -1, 0) : V3.Zero);
                c.Update(1 / 60f);
                if (c.Shown is { } shown) t = shown.Transform();
                t = s.Transform();
            }
        }
        Pass(200);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Pass(2000);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        if (bytes != 0) fails.Add($"allocation: {bytes} B over 2000 frames and 4000 transforms");
        notes.Add($"allocation {bytes} B ({t.Origin.X:0})");
    }

    void Done()
    {
        if (done) return;
        done = true;
        GD.Print($"boss camera check: {string.Join("; ", notes)}");
        GD.Print($"boss camera check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
