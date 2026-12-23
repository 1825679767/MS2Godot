using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/local_camera.tscn) of the local camera mode (0x10) through <see cref="TriggerCamera"/> over
/// a field's local camera setups and its trigger boxes (<see cref="FieldTriggers.Contains"/>):
/// - 52000066: the LocalCamera packet of id 700 enters its Operate 2 setup from the follow mode and ends at the setup's
///   view; an unknown id or id 0 does nothing; re-entering LocalTarget without StartLocal runs SetMode;
///   the leave goes back to the follow mode, which takes the local mode's shown camera (vfunc_7) and is placed again at
///   its own kept distance (FUN_14183cc80(1) then SetTarget(player, 1)). Turning the local cameras off moves the camera
///   back and sets the follow mode pending, which the next Update sets.
/// - 02100004: the auto check enters the Operate 3 setup of trigger box 101 while the player stands in it, not with the
///   local cameras off, and the camera moves back once the player walks out.
/// - 02000064: the auto check enters the Operate 1 setup 101 within its Scope 450 of (-3600, 7200, 2100).
/// - Each field whose trigger uses EnableLocalCamera: field property 10 off, handed to the camera as the live session does,
///   keeps the auto check out of the field's first auto setup; on, the auto check enters it; off again, it moves back.
/// - The follow mode's entry (vfunc_6(1) on each SetMode(2)): a trigger end, a reset fly-by's end, a reset in the follow
///   mode and the photo studio's free camera off keep the shown zoom and its coast and move the target height to the
///   farthest zoom's (m_50 = m_54); the leave of a local mode entered from the follow mode leaves m_50, once.
/// Needs MS2_DATA. Quits with 0 when it holds, else 1.
/// </summary>
public partial class LocalCameraCheck : Node
{
    sealed class Follow : ITargetCamera, ILocalCameraFollow
    {
        public CameraSetting Setting => new()
        {
            Fov = 34, DofNear = 250, DofFar = 18000, Position = new Vector3(0, 0, 1000), Rotation = new Vector3(90, 45, 0),
        };
        public System.Numerics.Vector3 Center;
        public Ms2.Ui.CameraPose? Taken;
        public float? RetargetDistance = -1;
        public int Retargets;
        public Ms2.Ui.LocalCameraPrev LocalPrev
        {
            get
            {
                const float yaw = 0.6f, pitch = 1.0f, d = 800f;
                var eye = Center + new System.Numerics.Vector3(d * MathF.Sin(yaw), d * MathF.Cos(yaw), d * MathF.Cos(pitch));
                var (rx, ry, rz) = Ms2.Net.CameraMath.Euler(eye.X, eye.Y, eye.Z, Center.X, Center.Y, Center.Z);
                var rot = new System.Numerics.Vector3(rx, ry, rz);
                return new Ms2.Ui.LocalCameraPrev
                {
                    Type = TriggerCamera.Target, Yaw = yaw, Pitch = pitch, Distance = d,
                    Setting = new Ms2.Ui.LocalCameraSetting(34, 250, 18000, eye, rot), Center = Center,
                    Shown = new Ms2.Ui.CameraPose(eye, rot), Placed = new Ms2.Ui.CameraPose(eye, rot),
                    LooseFinal = 2, LooseNow = 2, LooseUpdate = 1, Nearest = 150, Farthest = 1000,
                };
            }
        }
        public float FollowDistance => 800f;
        public (float Yaw, float PlayerHeight) FieldView => (0.6f, 200f);
        /// <summary>The follow mode's zoom as Field keeps it: the hand-over and the entry.</summary>
        public readonly TargetCameraZoom Zoom = new() { Setting = new FieldCamera() };
        public int Entries, Snaps;
        public Follow() => Zoom.Reset();
        public void TakeShown(Ms2.Ui.CameraPose shown) { Taken = shown; Zoom.HandOver(); }
        public void Retarget(float? distance) { RetargetDistance = distance; Retargets++; }
        public void EnterFollow() { Entries++; if (Zoom.Enter()) Snaps++; }
        /// <summary>The player zoomed in, a wheel-in coast still running.</summary>
        public void ZoomIn() { Zoom.SetView(ZoomedIn, null); Zoom.Push(40f); Entries = Snaps = 0; }
        public const float ZoomedIn = 500f;
    }

    sealed class Player : Ms2.Ui.ILocalCameraTarget
    {
        public System.Numerics.Vector3? Position { get; set; }
        public bool IsPc => true;
        public System.Numerics.Vector3 Rotation { get; set; }
        public TriggerCamera Camera;
        public FieldTriggers Triggers;
        public bool LocalCamerasOn => Camera.LocalCamerasOn;
        public bool BoxContains(int boxId, System.Numerics.Vector3 p) => Triggers.Contains(boxId, p);
        public bool BoxContains(int boxId, System.Numerics.Vector3 p, float margin) => Triggers.Contains(boxId, p, margin);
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

    (TriggerCamera Camera, Follow Follow, Player Player) Field(int field, System.Numerics.Vector3 at)
    {
        var fd = FieldData.FindById(packs, field) ?? throw new InvalidOperationException($"no field {field}");
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        var t = new FieldTriggers(map.Entities, new Dictionary<FieldEntity, List<(MultiMesh, int)>>());
        var f = new Follow { Center = at };
        var c = new TriggerCamera(f);
        t.Bind(c);
        c.Setups.AddRange(Ms2.Ui.LocalCameraSetup.All(map.Entities));
        var p = new Player { Position = at, Rotation = new System.Numerics.Vector3(0, 0, 45), Camera = c, Triggers = t };
        c.Bind(f, p);
        notes.Add($"{field}: {c.Setups.Count} local cameras");
        return (c, f, p);
    }

    void Mode(string what, TriggerCamera c, int want)
    {
        if (c.ModeType != want) fails.Add($"{what}: mode {c.ModeType} (want {want})");
    }

    static void Frames(TriggerCamera c, float seconds)
    {
        for (float s = 0; s < seconds; s += 1 / 60f) c.Update(1 / 60f);
    }

    void Run()
    {
        packs = PackSet.Shared(Settings.DataDir);
        Trigger();
        Box();
        Scope();
        EdgeSteps(false);
        EdgeSteps(true);
        BoxMargin();
        EnableLocalCamera();
        Boss();
        PhotoStudioFreeCamera();
        FollowEntry();
        AutoAfterCutScene();
        MovieVideoBus();
        LookCenterFieldMode();
    }

    void Trigger()
    {
        var (c, f, p) = Field(52000066, new System.Numerics.Vector3(0, 0, 1500));
        if (Ms2.Ui.LocalCameraSetup.FindTrigger(c.Setups, 700) is not { } s) { fails.Add("52000066: no Operate 2 setup 700"); return; }
        p.Position = s.Setting.Position;
        f.Center = s.Setting.Position;
        if (c.EnterLocal(999999, 0, true) || c.EnterLocal(0, 0, true)) fails.Add("an unknown id or id 0 found a setup");
        Mode("unknown id", c, TriggerCamera.Target);
        c.Update(1 / 60f);
        Mode("the trigger setup does not start by itself", c, TriggerCamera.Target);

        if (!c.EnterLocal(700, 0, true)) fails.Add("700: no setup");
        Mode("700 enter", c, TriggerCamera.LocalTarget);
        Frames(c, s.InterpolationTime + 0.1f);
        var l = c.Local;
        if (l == null) { fails.Add("700: no local mode"); return; }
        if (!l.Steady) fails.Add("700: not at the setup's view after its InterpolationTime");
        var view = l.Placed.Position - (s.Setting.Position + s.OffsetPosition);
        if (MathF.Abs(view.Length() - s.TargetDistance) > 0.5f) fails.Add($"700: the eye is {view.Length()} from the look point (want {s.TargetDistance})");
        if (c.Current.Fov != s.Setting.Fov) fails.Add($"700: fov {c.Current.Fov} (want {s.Setting.Fov})");
        notes.Add($"700: distance {s.TargetDistance}, time {s.InterpolationTime}, eye {l.Placed.Position}");

        c.EnterLocal(700, 0, false);
        Mode("700 leave", c, TriggerCamera.Target);
        if (f.Taken is not { } taken || taken.Position != l.Shown.Position) fails.Add("700 leave: the follow mode did not take the shown camera");
        if (f.RetargetDistance != 800f) fails.Add($"700 leave: placed again at {f.RetargetDistance} (want the kept 800)");
        if (c.Local != null) fails.Add("700 leave: the local mode is still current");

        f.Retargets = 0;
        c.EnterLocal(700, 0, false);
        // g_143aef240 keeps the distance of the last enter: a leave in the follow mode places it there again
        if (f.Retargets != 1 || f.RetargetDistance != 800f) fails.Add($"a leave in the follow mode: {f.Retargets} retargets at {f.RetargetDistance} (want 1 at the kept 800)");

        c.SetSetting(new CameraSetting { Fov = 40, Position = new Vector3(1, 2, 3) });
        c.SetMode(TriggerCamera.Lock, false);
        c.EnterLocal(700, 0, true);
        Mode("700 enter from the lock mode", c, TriggerCamera.LocalTarget);
        c.EnterLocal(700, 0, false);
        Mode("700 leave back to lock mode", c, TriggerCamera.Lock);
        c.SetMode(TriggerCamera.Target, false);

        // NPC target (objectId != 0): targets the NPC's position, sets HasNpcTarget, fades others, and restores on leave
        var npcPos = new System.Numerics.Vector3(200, 300, 1500);
        var fades = new List<(bool Enter, int SkipId)>();
        var camOff = new List<bool>();
        c.ObjectPose = id => id == 42 ? (npcPos, 90f) : null;
        c.FadeOthers = (enter, _, skip) => fades.Add((enter, skip));
        c.SetCameraOffOwnPlayer = on => camOff.Add(on);
        c.EnterLocal(700, 42, true);
        Mode("700 npc target enter", c, TriggerCamera.LocalTarget);
        if (!c.HasNpcTarget || c.NpcTargetId != 42) fails.Add("700 npc target: HasNpcTarget/NpcTargetId not set");
        Frames(c, s.InterpolationTime + 0.1f);
        if (c.Local is { } npcLocal && MathF.Abs((npcLocal.Placed.Position - (npcPos + s.OffsetPosition)).Length() - s.TargetDistance) > 0.5f)
            fails.Add("700 npc target: camera did not frame the NPC position");
        c.EnterLocal(700, 42, false);
        Mode("700 npc target leave", c, TriggerCamera.Target);
        if (c.HasNpcTarget || c.NpcTargetId != 0) fails.Add("700 npc target leave: target not cleared");
        if (fades.Count != 2 || !fades[0].Enter || fades[0].SkipId != 42 || fades[1].Enter || fades[1].SkipId != 42)
            fails.Add($"700 npc target fades: expected enter/leave skip 42, got {fades.Count}");

        // Cut via SetMode(Target, false) must clear HasNpcTarget, NpcTargetId, SetCameraOffOwnPlayer and restore fades
        fades.Clear(); camOff.Clear();
        c.EnterLocal(700, 42, true);
        c.SetMode(TriggerCamera.Target, false);
        Mode("700 npc cut SetMode", c, TriggerCamera.Target);
        if (c.HasNpcTarget || c.NpcTargetId != 0) fails.Add("700 npc cut SetMode: HasNpcTarget/NpcTargetId leaked");
        if (fades.Count != 2 || fades[1].Enter || fades[1].SkipId != 42)
            fails.Add($"700 npc cut SetMode: FadeOthers not restored (count={fades.Count})");
        if (camOff.Count < 2 || camOff[^1]) fails.Add("700 npc cut SetMode: SetCameraOffOwnPlayer(false) not called");

        // Cut via timed FieldTriggers.ResetCamera(0.5f) flies back to Target (triggerservice.cpp:861-880, camera.cpp:2005-2095)
        // and immediately restores NPC target/fades before landing in Target after 0.5s
        fades.Clear(); camOff.Clear();
        c.EnterLocal(700, 42, true);
        p.Triggers.ResetCamera(0.5f);
        Mode("700 npc cut timed ResetCamera fly-by", c, TriggerCamera.FlyBy);
        if (c.HasNpcTarget || c.NpcTargetId != 0) fails.Add("700 npc cut timed ResetCamera: HasNpcTarget/NpcTargetId leaked");
        if (fades.Count != 2 || fades[1].Enter || fades[1].SkipId != 42)
            fails.Add($"700 npc cut timed ResetCamera: FadeOthers not restored (count={fades.Count})");
        Frames(c, 0.55f);
        Mode("700 npc cut timed ResetCamera landed", c, TriggerCamera.Target);

        // Re-entry with objectId 0 must clear prior NPC target and restore fades
        fades.Clear(); camOff.Clear();
        c.EnterLocal(700, 42, true);
        c.EnterLocal(700, 0, true);
        Mode("700 npc re-enter 0", c, TriggerCamera.LocalTarget);
        if (c.HasNpcTarget || c.NpcTargetId != 0) fails.Add("700 npc re-enter 0: prior NPC target leaked");
        if (fades.Count != 2 || fades[1].Enter || fades[1].SkipId != 42)
            fails.Add($"700 npc re-enter 0: prior FadeOthers not restored (count={fades.Count})");
        c.SetMode(TriggerCamera.Target, false);

        // Item 300: SetMode(LocalTarget, true) while already in LocalTarget (without StartLocal) must not early-return
        c.EnterLocal(700, 0, true);
        f.Taken = null;
        c.SetMode(TriggerCamera.LocalTarget, true);
        Mode("300 re-enter LocalTarget direct", c, TriggerCamera.LocalTarget);
        if (f.Taken == null) fails.Add("300 re-enter LocalTarget direct: SetMode early-returned without handing shown camera to follow");
        c.SetFlyBy(c.MakeFlyBy(0.2f, c.Current), 1, 0.2f);
        c.SetMode(TriggerCamera.LocalTarget, true);
        Mode("300 re-enter LocalTarget fly-by", c, TriggerCamera.FlyBy);
        Frames(c, 0.25f);
        Mode("300 re-enter LocalTarget fly-by landed", c, TriggerCamera.LocalTarget);
        c.SetMode(TriggerCamera.Target, false);

        // Self-abort (LocalCamerasOn = false) must clear NPC target and restore fades when returning to Target
        fades.Clear(); camOff.Clear();
        c.EnterLocal(700, 42, true);
        Frames(c, 0.5f);
        c.LocalCamerasOn = false;
        c.Update(1 / 60f);
        for (int i = 0; i < 600 && c.ModeType == TriggerCamera.LocalTarget; i++) c.Update(1 / 60f);
        Mode("700 npc self-abort", c, TriggerCamera.Target);
        if (c.HasNpcTarget || c.NpcTargetId != 0) fails.Add("700 npc self-abort: HasNpcTarget/NpcTargetId leaked");
        if (fades.Count != 2 || fades[1].Enter || fades[1].SkipId != 42)
            fails.Add($"700 npc self-abort: FadeOthers not restored (count={fades.Count})");
        c.LocalCamerasOn = true;

        // Missing objectId (99999): NpcTargetId stays 0, SetCameraOffOwnPlayer not raised true, fade restored on cut
        fades.Clear(); camOff.Clear();
        c.EnterLocal(700, 99999, true);
        if (!c.HasNpcTarget || c.NpcTargetId != 0) fails.Add("700 missing npc: expected HasNpcTarget=true and NpcTargetId=0");
        if (camOff.Contains(true)) fails.Add("700 missing npc: SetCameraOffOwnPlayer(true) wrongly called");
        c.SetMode(TriggerCamera.Target, false);
        if (c.HasNpcTarget || c.NpcTargetId != 0) fails.Add("700 missing npc cut: HasNpcTarget leaked");
        if (fades.Count != 2 || fades[1].Enter || fades[1].SkipId != 99999)
            fails.Add($"700 missing npc cut: FadeOthers not restored with skipId 99999 (count={fades.Count})");

        c.FadeOthers = null;
        c.SetCameraOffOwnPlayer = null;

        f.Taken = null;
        c.EnterLocal(700, 0, true);
        Frames(c, 0.5f);
        c.LocalCamerasOn = false;
        c.Update(1 / 60f);
        if (c.Local?.Returning != true) fails.Add("cameras off: not moving back");
        for (int i = 0; i < 600 && c.ModeType == TriggerCamera.LocalTarget; i++) c.Update(1 / 60f);
        Mode("cameras off: back", c, TriggerCamera.Target);
        if (f.Taken == null) fails.Add("cameras off: the follow mode did not take the shown camera");
        c.LocalCamerasOn = true;
    }

    void Box()
    {
        var box = new System.Numerics.Vector3(-2400, -2100, 2400);
        var (c, _, p) = Field(2100004, box);
        c.LocalCamerasOn = false;
        c.Update(1 / 60f);
        Mode("02100004 box 101 with the cameras off", c, TriggerCamera.Target);
        c.LocalCamerasOn = true;
        c.Update(1 / 60f);
        Mode("02100004 box 101", c, TriggerCamera.LocalTarget);
        if (c.Local is { } l && (l.Setup.Operate, l.Setup.BoxId) != (3, 101)) fails.Add($"02100004: setup {l.Setup.Operate}/{l.Setup.BoxId} (want 3/101)");
        Frames(c, 1.1f);
        p.Position = box + new System.Numerics.Vector3(300, 0, 0);
        c.Update(1 / 60f);
        if (c.Local?.Returning != true) fails.Add("02100004: walking out of box 101 does not move back");
        for (int i = 0; i < 600 && c.ModeType == TriggerCamera.LocalTarget; i++) c.Update(1 / 60f);
        Mode("02100004 out of the box", c, TriggerCamera.Target);
    }

    void Scope()
    {
        var at = new System.Numerics.Vector3(-3600, 7200 - 440, 2100);
        var (c, _, p) = Field(2000064, at);
        c.Update(1 / 60f);
        Mode("02000064 within 450 of setup 101", c, TriggerCamera.LocalTarget);
        if (c.Local is { } l && (l.Setup.Operate, l.Setup.LocalCameraId) != (1, 101)) fails.Add($"02000064: setup {l.Setup.Operate}/{l.Setup.LocalCameraId} (want 1/101)");
        var (c2, _, _) = Field(2000064, at - new System.Numerics.Vector3(0, 20, 0));
        c2.Update(1 / 60f);
        Mode("02000064 460 from setup 101", c2, TriggerCamera.Target);
    }

    /// <summary>The smooth_camera_switch option (TriggerCamera.SoftSwitches, not in the original): a player stepping 5 units
    /// out of and back into 02000064's Operate 1 setup 101 each frame. The original starts the move back at the first step
    /// out (the same Scope both ways); with the option the steps hold the local camera, and a step 45 units out leaves.</summary>
    void EdgeSteps(bool soft)
    {
        var at = new System.Numerics.Vector3(-3600, 7200 - 440, 2100);
        var (c, _, p) = Field(2000064, at);
        if (soft) c.SoftSwitches = static () => true;
        c.Update(1 / 60f);
        if (c.Local is not { } l) { fails.Add($"edge {soft}: no local mode"); return; }
        var setupAt = l.Setup.Setting.Position;
        var dir = System.Numerics.Vector3.Normalize(at - setupAt);
        float scope = l.Setup.Scope;
        Frames(c, l.Setup.InterpolationTime + 0.1f);
        int leaves = 0;
        bool was = false;
        for (int i = 0; i < 120; i++)
        {
            p.Position = setupAt + dir * (scope + (i % 2 == 0 ? 5f : -5f));
            c.Update(1 / 60f);
            bool back = c.ModeType != TriggerCamera.LocalTarget || c.Local?.Returning == true;
            if (back && !was) leaves++;
            was = back;
        }
        string what = soft ? "smooth switch" : "original";
        notes.Add($"edge steps ({what}): {leaves} leaves in 120 frames");
        if (soft && leaves != 0) fails.Add($"edge steps (smooth switch): {leaves} leaves (want 0)");
        if (!soft && leaves == 0) fails.Add("edge steps (original): the steps out never left (want the original's leave at the Scope)");
        if (!soft) return;
        p.Position = setupAt + dir * (scope + Ms2.Ui.CameraSwitchBlend.LocalExitMargin + 5f);
        c.Update(1 / 60f);
        if (c.Local?.Returning != true) fails.Add("edge steps (smooth switch): 45 past the Scope does not leave");
    }

    /// <summary>The field's trigger box with the option's margin (FieldTriggers.Contains): 02100004's box 101 holds a point
    /// up to 40 units past its side, not 41.</summary>
    void BoxMargin()
    {
        var box = new System.Numerics.Vector3(-2400, -2100, 2400);
        var (_, _, p) = Field(2100004, box);
        var t = p.Triggers;
        if (!t.Contains(101, box)) { fails.Add("box margin: box 101 does not hold its centre"); return; }
        float x = 0;
        while (x < 20000 && t.Contains(101, box + new System.Numerics.Vector3(x + 1, 0, 0))) x += 1;
        var edge = box + new System.Numerics.Vector3(x, 0, 0);
        if (!t.Contains(101, edge + new System.Numerics.Vector3(39, 0, 0), Ms2.Ui.CameraSwitchBlend.LocalExitMargin)) fails.Add("box margin: 39 past the side is out");
        if (t.Contains(101, edge + new System.Numerics.Vector3(42, 0, 0), Ms2.Ui.CameraSwitchBlend.LocalExitMargin)) fails.Add("box margin: 42 past the side is in");
        if (t.Contains(101, edge + new System.Numerics.Vector3(2, 0, 0))) fails.Add("box margin: the original box holds 2 past its side");
        notes.Add($"box 101 side at +{x}");
    }

    /// <summary>A local mode started from the boss target mode (0x12) ends into a new boss target mode, not the follow one
    /// (localtargetcameramode.cpp:228-231, FUN_140aed260 then SetMode(0x12, 1)): no shown camera is handed to the follow
    /// mode (vfunc_7 does that only for 2) and the follow mode is not placed again; the new mode starts with no boss (its
    /// constructor sets m_108 = 0, bosstargetcamera.cpp:136) until the next boss notice; a SetMode(2) after it puts the
    /// follow mode back.</summary>
    void Boss()
    {
        var (c, f, p) = Field(52000066, new System.Numerics.Vector3(0, 0, 1500));
        if (Ms2.Ui.LocalCameraSetup.FindTrigger(c.Setups, 700) is not { } s) { fails.Add("boss: no Operate 2 setup 700"); return; }
        p.Position = s.Setting.Position;
        f.Center = s.Setting.Position;
        var bossAt = s.Setting.Position + new System.Numerics.Vector3(600, 0, 0);
        c.ObjectPosition = id => id == 77 ? bossAt : null;
        c.SetMode(TriggerCamera.BossTarget, true);
        c.SetBoss(77);
        Mode("boss: the boss mode", c, TriggerCamera.BossTarget);
        c.Update(1 / 60f);
        c.EnterLocal(700, 0, true);
        Mode("boss: 700 enter", c, TriggerCamera.LocalTarget);
        if (c.Local?.PreviousType != TriggerCamera.BossTarget) fails.Add($"boss: the local mode's previous type {c.Local?.PreviousType} (want 0x12)");
        Frames(c, s.InterpolationTime + 0.1f);
        c.EnterLocal(700, 0, false);
        Mode("boss: 700 leave", c, TriggerCamera.BossTarget);
        if (c.Boss is { } b && b.BossId != 0) fails.Add($"boss leave: boss {b.BossId} (want 0, a new mode)");
        if (f.Taken != null) fails.Add("boss leave: the follow mode took the shown camera");
        if (f.Retargets != 0) fails.Add($"boss leave: the follow mode was placed again {f.Retargets} times");

        // the move back (cameras off) sets the boss mode pending; the next Update sets it
        c.EnterLocal(700, 0, true);
        Frames(c, 0.5f);
        c.LocalCamerasOn = false;
        c.Update(1 / 60f);
        for (int i = 0; i < 600 && c.ModeType == TriggerCamera.LocalTarget; i++) c.Update(1 / 60f);
        Mode("boss: cameras off, back", c, TriggerCamera.BossTarget);
        if (f.Taken != null) fails.Add("boss cameras off: the follow mode took the shown camera");
        c.LocalCamerasOn = true;

        c.SetMode(TriggerCamera.Target, false);
        Mode("boss: SetMode(2)", c, TriggerCamera.Target);
        if (c.Boss != null) fails.Add("boss: SetMode(2) kept a boss mode");
    }

    void PhotoStudioFreeCamera()
    {
        const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var field = new Ms2Godot.Field();
        var session = new Ms2Godot.Net.LiveSession();
        try
        {
            var t = new FieldTriggers(new List<FieldEntity>(), new Dictionary<FieldEntity, List<(MultiMesh, int)>>());
            var c = new TriggerCamera(new Follow());
            t.Bind(c);
            typeof(Ms2Godot.Field).GetProperty(nameof(Ms2Godot.Field.Triggers), Any).SetValue(field, t);
            typeof(Ms2Godot.Field).GetProperty(nameof(Ms2Godot.Field.TriggerCamera), Any).SetValue(field, c);
            typeof(Ms2Godot.Net.LiveSession).GetField("triggerField", Any).SetValue(session, field);
            session.HomeOptions = () => new UgcHomeOptionData(packs, _ => "");

            var ctrl = new Ms2.Ui.Hud.PhotoStudioMenuDialogController
            {
                FreeCameraChanged = on => session.SetPhotoStudioFreeCamera(on),
            };
            ctrl.SetFreeCamera(true);
            if (!field.FreeCameraOn) fails.Add("photo studio free cam on: FreeCameraOn was false");
            ctrl.SetFreeCamera(false);
            if (field.FreeCameraOn) fails.Add("photo studio free cam off: FreeCameraOn still true");
            if (field.CameraModeType != TriggerCamera.Target)
                fails.Add($"photo studio free cam off: CameraModeType {field.CameraModeType} (want {TriggerCamera.Target})");
            var homePending = typeof(Ms2Godot.Field).GetField("homeCameraPending", Any).GetValue(field);
            bool homeOn = (bool)typeof(Ms2Godot.Field).GetField("homeCameraOn", Any).GetValue(field);
            if (homePending != null || homeOn)
                fails.Add($"photo studio free cam off: entered HomeCamera (pending={homePending != null}, on={homeOn}) instead of follow mode 2");
        }
        finally { session.Free(); field.Free(); }
    }

    /// <summary>CTargetCameraMode::vfunc_6(1) on each SetMode(2) (camera.cpp:2186, targetcameramode.cpp:136-171): a trigger
    /// camera's end, a fly-by's end and the camera reset set m_50 to the farthest but keep the eye's offset (m_8c), so the
    /// shown zoom and its coast stay and only the target height moves; the leave of a local mode entered from the follow
    /// mode (m_f8, localtargetcameramode.cpp:147-155) leaves m_50 as it is.</summary>
    void FollowEntry()
    {
        var (c, f, p) = Field(52000066, new System.Numerics.Vector3(0, 0, 1500));
        void Snapped(string what)
        {
            if (f.Entries != 1 || f.Snaps != 1) fails.Add($"{what}: {f.Entries} follow entries, {f.Snaps} snaps (want 1, 1)");
            if (f.Zoom.Distance != Follow.ZoomedIn || f.Zoom.Velocity != 40f || f.Zoom.HeightDistance != f.Zoom.MaxZoom)
                fails.Add($"{what}: distance {f.Zoom.Distance}, velocity {f.Zoom.Velocity}, height distance {f.Zoom.HeightDistance} (want the kept {Follow.ZoomedIn}, 40, the farthest {f.Zoom.MaxZoom})");
        }

        // a trigger camera (the lock mode) whose end goes back at once (SetMode(2, 0), triggeractioncli.cpp:993)
        f.ZoomIn();
        c.SetSetting(new CameraSetting { Fov = 40, Position = new Vector3(1, 2, 3) });
        c.SetMode(TriggerCamera.Lock, false);
        if (f.Entries != 0) fails.Add($"follow entry: the lock mode entered the follow mode {f.Entries} times");
        c.SetMode(TriggerCamera.Target, false);
        Mode("trigger end", c, TriggerCamera.Target);
        Snapped("trigger end");

        // the camera reset with a fly-by (FUN_141863460): the snap comes with the fly-by's end (flybycameramode.cpp:173)
        f.ZoomIn();
        c.SetMode(TriggerCamera.Lock, false);
        p.Triggers.ResetCamera(0.3f);
        Mode("reset fly-by", c, TriggerCamera.FlyBy);
        if (f.Entries != 0 || f.Zoom.HeightDistance != null) fails.Add($"reset fly-by: the follow mode was entered before the fly-by ended ({f.Zoom.HeightDistance})");
        Frames(c, 0.5f);
        Mode("reset fly-by end", c, TriggerCamera.Target);
        Snapped("reset fly-by end");

        // the camera reset while the follow mode already runs enters it again (SetMode(2) runs vfunc_6 again)
        f.ZoomIn();
        p.Triggers.ResetCamera(0f);
        Snapped("reset in the follow mode");

        // a local mode entered from the follow mode hands its cameras over: its leave keeps the zoom
        if (Ms2.Ui.LocalCameraSetup.FindTrigger(c.Setups, 700) is not { } s) { fails.Add("52000066: no Operate 2 setup 700"); return; }
        p.Position = s.Setting.Position;
        f.Center = s.Setting.Position;
        f.ZoomIn();
        c.EnterLocal(700, 0, true);
        Frames(c, s.InterpolationTime + 0.1f);
        c.EnterLocal(700, 0, false);
        Mode("local leave", c, TriggerCamera.Target);
        if (f.Entries != 1 || f.Snaps != 0) fails.Add($"local leave: {f.Entries} follow entries, {f.Snaps} snaps (want 1, 0)");
        if (f.Zoom.Distance != Follow.ZoomedIn || f.Zoom.HeightDistance != null) fails.Add($"local leave: distance {f.Zoom.Distance}, height distance {f.Zoom.HeightDistance} (want the kept {Follow.ZoomedIn}, none)");
        if (f.Zoom.HandedOver) fails.Add("local leave: the hand-over was not cleared by the entry");

        // the hand-over is used once: the next trigger end sets m_50 again
        f.ZoomIn();
        c.SetMode(TriggerCamera.Lock, false);
        c.SetMode(TriggerCamera.Target, false);
        Snapped("trigger end after a local leave");

        // a local mode entered from another mode (here the lock mode) goes back there; the follow mode is not entered
        f.ZoomIn();
        c.SetMode(TriggerCamera.Lock, false);
        c.EnterLocal(700, 0, true);
        Frames(c, s.InterpolationTime + 0.1f);
        c.EnterLocal(700, 0, false);
        Mode("local leave to the lock mode", c, TriggerCamera.Lock);
        if (f.Entries != 0 || f.Zoom.HandedOver) fails.Add($"local leave to the lock mode: {f.Entries} follow entries, hand-over {f.Zoom.HandedOver}");
        c.SetMode(TriggerCamera.Target, false);
        Snapped("lock end after a local mode from it");

        // the field's own follow mode: the photo studio's free camera off (SetPendingMode(2), uiphotostudiomenudialog.cpp:124)
        const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var field = new Ms2Godot.Field();
        var session = new Ms2Godot.Net.LiveSession();
        try
        {
            var t = new FieldTriggers(new List<FieldEntity>(), new Dictionary<FieldEntity, List<(MultiMesh, int)>>());
            var fc = new TriggerCamera(field);
            t.Bind(fc);
            fc.Bind(field, null);
            typeof(Ms2Godot.Field).GetProperty(nameof(Ms2Godot.Field.Triggers), Any).SetValue(field, t);
            typeof(Ms2Godot.Field).GetProperty(nameof(Ms2Godot.Field.TriggerCamera), Any).SetValue(field, fc);
            typeof(Ms2Godot.Net.LiveSession).GetField("triggerField", Any).SetValue(session, field);
            var zoom = (TargetCameraZoom)typeof(Ms2Godot.Field).GetField("zoom", Any).GetValue(field);
            zoom.Reset();
            zoom.SetView(Follow.ZoomedIn, null);
            zoom.Push(40f);
            session.SetPhotoStudioFreeCamera(true);
            session.SetPhotoStudioFreeCamera(false);
            if (zoom.Distance != Follow.ZoomedIn || zoom.Velocity != 40f || zoom.HeightDistance != zoom.MaxZoom)
                fails.Add($"photo studio free cam off: distance {zoom.Distance}, velocity {zoom.Velocity}, height distance {zoom.HeightDistance} (want the kept {Follow.ZoomedIn}, 40, the farthest {zoom.MaxZoom})");
            // the local mode's hand-over keeps the field's zoom on its entry
            zoom.SetView(Follow.ZoomedIn, null);
            int pullResets = field.PullInResets;
            ((ILocalCameraFollow)field).TakeShown(new Ms2.Ui.CameraPose(default, default));
            // not in the original: the smooth collision's arm from before the local mode does not carry over
            if (field.PullInResets != pullResets + 1) fails.Add($"field hand-over: the smooth collision's arm started again {field.PullInResets - pullResets} times, want 1");
            ((ILocalCameraFollow)field).EnterFollow();
            if (zoom.Distance != Follow.ZoomedIn || zoom.HeightDistance != null) fails.Add($"field hand-over: distance {zoom.Distance}, height distance {zoom.HeightDistance} (want the kept {Follow.ZoomedIn}, none)");
        }
        finally { session.Free(); field.Free(); }
    }

    /// <summary>Field 52100012's ending: its trigger camera 8007 (it looks along -y), given back at once (a reset with no
    /// duration), then the auto local camera 8100 (it looks along +y). The local mode starts from the follow mode's own last
    /// setting (CTargetCameraMode::vfunc_6, targetcameramode.cpp:136-171), not from the trigger camera still on screen.</summary>
    void AutoAfterCutScene()
    {
        const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var at = new System.Numerics.Vector3(164.5f, -173.6f, 1550);
        var fd = FieldData.FindById(packs, 52100012) ?? throw new InvalidOperationException("no field 52100012");
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        var field = new Ms2Godot.Field();
        var screen = new Camera3D();
        AddChild(screen);
        try
        {
            typeof(Ms2Godot.Field).GetField("camera", Any).SetValue(field, screen);
            var zoom = (TargetCameraZoom)typeof(Ms2Godot.Field).GetField("zoom", Any).GetValue(field);
            zoom.Reset();
            // the follow camera's last frame before the cut scene, in Godot axes, and its euler
            var eye = at + new System.Numerics.Vector3(-560, -560, 790);
            var (ex, ey, ez) = Ms2.Net.CameraMath.Euler(eye.X, eye.Y, eye.Z, at.X, at.Y, at.Z);
            zoom.PlacedEye = new System.Numerics.Vector3(eye.X, eye.Z, -eye.Y);
            typeof(Ms2Godot.Field).GetField("followCameraEuler", Any).SetValue(field, new Vector3(ex, ey, ez));

            var t = new FieldTriggers(map.Entities, new Dictionary<FieldEntity, List<(MultiMesh, int)>>());
            var c = new TriggerCamera(field);
            t.Bind(c);
            c.Setups.AddRange(Ms2.Ui.LocalCameraSetup.All(map.Entities));
            c.Bind(field, new Player { Position = at, Camera = c, Triggers = t });
            c.SetSetting(new CameraSetting { Fov = 60, DofNear = 250, DofFar = 18000, Position = new Vector3(975, -300, 1650), Rotation = new Vector3(135.000183f, 270, 0) });
            c.SetMode(TriggerCamera.Lock, false);
            screen.GlobalTransform = c.Current.Transform();
            c.SetMode(TriggerCamera.Target, false);
            var from = ((ILocalCameraFollow)field).LocalPrev.Shown;
            if ((from.Position - eye).Length() > 1f || (from.Rotation - new System.Numerics.Vector3(ex, ey, ez)).Length() > 0.1f)
                fails.Add($"cut scene end: the next local camera starts from {from.Position} {from.Rotation} (want the follow camera's {eye} {ex}, {ey}, {ez})");
            int under = 0;
            for (int i = 0; i < 600; i++)
            {
                c.Update(1 / 60f);
                if (c.Current.Transform().Basis.Y.Y < 0) under++;
            }
            Mode("cut scene end", c, TriggerCamera.LocalTarget);
            if (under != 0) fails.Add($"cut scene end: the local camera was upside down for {under} of 600 frames");
            notes.Add($"cut scene end: starts from {from.Rotation}, {under} frames upside down");
        }
        finally { field.Free(); screen.QueueFree(); }
    }

    void MovieVideoBus()
    {
        var def = new Ms2Godot.Ui.MovieVideo(null, null, () => null);
        var movie = new Ms2Godot.Ui.MovieVideo(null, null, () => null, SoundBuses.Movie);
        try
        {
            if (def.Player.SoundBus != null)
                fails.Add($"MovieVideo default SoundBus: got {def.Player.SoundBus} (want null/Master for non-0x3ee dialog videos)");
            if (movie.Player.SoundBus != SoundBuses.Movie)
                fails.Add($"MovieVideo explicit SoundBus: got {movie.Player.SoundBus} (want {SoundBuses.Movie})");
        }
        finally { def.Free(); movie.Free(); }
    }

    void LookCenterFieldMode()
    {
        const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var field = new Ms2Godot.Field();
        try
        {
            var f = new Follow();
            var c = new TriggerCamera(f);
            typeof(Ms2Godot.Field).GetProperty(nameof(Ms2Godot.Field.TriggerCamera), Any).SetValue(field, c);
            if (Ms2Godot.Field.UsesTriggerCameraYaw(c))
                fails.Add("look-center before enter: UsesTriggerCameraYaw should be false");
            c.ApplyLookCenter(new Ms2.Net.Packets.TriggerLookCenterCamera(0, new System.Numerics.Vector3(100, 200, 0), 500f, 100f), 1000);
            if (field.CameraModeType != TriggerCamera.LookCenter)
                fails.Add($"look-center CameraModeType: got {field.CameraModeType} (want {TriggerCamera.LookCenter})");
            if (field.CameraModeId != TriggerCamera.LookCenter)
                fails.Add($"look-center CameraModeId: got {field.CameraModeId} (want {TriggerCamera.LookCenter})");
            if (!Ms2Godot.Field.UsesTriggerCameraYaw(c))
                fails.Add("look-center active: UsesTriggerCameraYaw should be true");
            c.SetMode(TriggerCamera.Target, false);
            if (field.CameraModeId != TriggerCamera.Target || Ms2Godot.Field.UsesTriggerCameraYaw(c))
                fails.Add("look-center after exit: did not return to follow mode 2");

            // GitHub #188: Lock (mode 4), FlyBy (mode 3) and Action (mode 5) must also drive player.CameraYaw
            // (MyPC::vfunc_67 @0x141522CE0 -> CameraMgr::FUN_140af8290 -> CCameraMode::m_setting.m_18).
            c.SetSetting(new CameraSetting { Fov = 45, Position = new Vector3(-1350, 75, 2500), Rotation = new Vector3(90, 0, 320) });
            c.SetMode(TriggerCamera.Lock, false);
            if (!Ms2Godot.Field.UsesTriggerCameraYaw(c))
                fails.Add("lock mode active: UsesTriggerCameraYaw should be true");
            c.SetFlyBy(c.MakeFlyBy(1f, new CameraSetting { Fov = 45, Position = new Vector3(-1350, 75, 1800), Rotation = new Vector3(90, 0, 348) }), 1, 1f);
            c.SetMode(TriggerCamera.Lock, false);
            if (c.ModeType != TriggerCamera.FlyBy || !Ms2Godot.Field.UsesTriggerCameraYaw(c))
                fails.Add($"fly-by mode active: mode {c.ModeType}, UsesTriggerCameraYaw {Ms2Godot.Field.UsesTriggerCameraYaw(c)} (want FlyBy, true)");
            c.SetMode(TriggerCamera.Action, false);
            if (c.ModeType != TriggerCamera.Action || !Ms2Godot.Field.UsesTriggerCameraYaw(c))
                fails.Add($"action mode active: mode {c.ModeType}, UsesTriggerCameraYaw {Ms2Godot.Field.UsesTriggerCameraYaw(c)} (want Action, true)");
            c.SetMode(TriggerCamera.Target, false);
            if (Ms2Godot.Field.UsesTriggerCameraYaw(c))
                fails.Add("target mode after lock/fly-by/action: UsesTriggerCameraYaw should be false");
        }
        finally { field.Free(); }
    }

    /// <summary>The fields of the trigger xmls' EnableLocalCamera uses (both data sets).</summary>
    static readonly int[] EnableLocalCameraFields = { 2020003, 2020006, 2020009, 2020013, 2020030, 2020031, 2020066, 2020071, 99999870 };

    void EnableLocalCamera()
    {
        int fields = 0;
        foreach (int id in EnableLocalCameraFields)
        {
            if (FieldData.FindById(packs, id) is not { } fd) { notes.Add($"{id}: no field"); continue; }
            var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
            var setups = Ms2.Ui.LocalCameraSetup.All(map.Entities);
            System.Numerics.Vector3? at = null;
            foreach (var s in setups)
            {
                if (s.Operate == 1) { at = s.Setting.Position; break; }
                if (s.Operate == 3)
                    foreach (var e in map.Entities)
                        if (e.HasMixin("MS2TriggerBox") && (int)e.Number("TriggerObjectID") == s.BoxId)
                        { at = new System.Numerics.Vector3((float)e.Position.X, (float)e.Position.Y, (float)e.Position.Z); break; }
                if (at != null) break;
            }
            if (at is not { } p) { notes.Add($"{id}: no auto setup"); continue; }
            fields++;
            var (c, _, _) = Field(id, p);
            var props = new Ms2.Ui.Hud.FieldProperties();
            void Recv(string hex) => props.Apply(Ms2.Net.Packets.FieldPropertyMessage.Read(
                new Maple2.PacketLib.Tools.ByteReader(Convert.FromHexString(hex)), Ms2.Net.ProtocolProfile.Kms2525));
            // the live session: the camera takes the flag when the field is built and on each change
            props.LocalCamerasChanged += on => c.LocalCamerasOn = on;
            Recv("010A00");
            c.LocalCamerasOn = props.LocalCamerasOn;
            c.Update(1 / 60f);
            Mode($"{id} with property 10 off", c, TriggerCamera.Target);
            Recv("010A01");
            c.Update(1 / 60f);
            Mode($"{id} with property 10 on", c, TriggerCamera.LocalTarget);
            Frames(c, 0.5f);
            Recv("010A00");
            c.Update(1 / 60f);
            if (c.Local?.Returning != true) fails.Add($"{id}: property 10 off does not move back");
            for (int i = 0; i < 600 && c.ModeType == TriggerCamera.LocalTarget; i++) c.Update(1 / 60f);
            Mode($"{id} off: back", c, TriggerCamera.Target);
            props.Clear();
            if (!c.LocalCamerasOn) fails.Add($"{id}: the field leave leaves the cameras off");
        }
        if (fields < 5) fails.Add($"EnableLocalCamera: {fields} fields with an auto setup");
        notes.Add($"EnableLocalCamera: {fields} fields");
    }

    void Done()
    {
        if (done) return;
        done = true;
        GD.Print($"local camera check: {string.Join("; ", notes)}");
        GD.Print($"local camera check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
