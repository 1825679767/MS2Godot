using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/trigger_camera.tscn) of the camera trigger objects (TriggerObjectCamera, triggeractioncli.cpp:
/// 848-998) driving the camera manager (<see cref="TriggerCamera"/>) through <see cref="FieldTriggers"/>, with a fixed
/// follow camera:
/// - 63000041: object 8001 (no interpolation times, rotation z 315) locks the camera on its setting at once (the z as -45) and its end goes back to the
///   follow mode at once; an off event of a type 2 packet is skipped while one of type 3 ends the step. Object 8014
///   (StartInterpolationTime 0.1, EndInterpolationTime 0.5) flies linearly into the lock mode, which starts on the next
///   frame from the fly-by's previous frame (FUN_14121f9f0 keeps the mode's last applied setting), and its end flies back
///   to the follow mode's fov and stored position (camera.cpp:2068). A type 5 packet queues the steps: they wait while a fly-by runs and the next
///   one runs when its pending mode is set; the single id 0 goes back to the follow mode.
///   A path without its end stays in the lock mode until the camera reset (FUN_141863460), which drops the queue and goes
///   back at once or by a fly-by.
/// - 84000006: the camera objects with an XmlFilePath (mode 5, a file the data does not hold): the start asks for the depth of
///   field, turns the effect flag by EnableCameraEffect and sets the action mode; its first frame ends it (a scene without
///   duration), the follow mode becoming the pending mode, through a fly-by of EndInterpolationTime when that is not 0; the
///   end brings the flag back, drops the remembered setting and hands the depth of field back.
/// - 52000067: objects 8010 (StartInterpolator 2) and 8006 (StartInterpolator 3) ease by the log and exp curves
///   (FUN_141b6fdb0), while the rotation goes by the linear ratio (FUN_140afdec0).
/// Also the setting's Godot transform for rotation (90, 0, 0) (looking along MS2 +x with +z up) and the rotation
/// blend's ends. Needs MS2_DATA. Quits with 0 when it holds, else 1.
/// </summary>
public partial class TriggerCameraCheck : Node
{
    const int FieldA = 63000041, FieldB = 52000067, FieldC = 84000006;

    sealed class Follow : ITargetCamera
    {
        public CameraSetting Setting => new()
        {
            Fov = 40, DofNear = 250, DofFar = 18000, Position = new Vector3(0, 0, 1000), Rotation = new Vector3(90, 45, 0),
        };
    }

    PackSet packs;
    readonly Follow follow = new();
    readonly List<string> fails = new();
    readonly List<string> notes = new();
    bool done;

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    public override void _Process(double delta) => Done();

    (FieldTriggers Triggers, TriggerCamera Camera, Dictionary<int, FieldEntity> Objects) Field(int field)
    {
        var fd = FieldData.FindById(packs, field) ?? throw new InvalidOperationException($"no field {field}");
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        var t = new FieldTriggers(map.Entities, new Dictionary<FieldEntity, List<(MultiMesh, int)>>());
        var c = new TriggerCamera(follow);
        t.Bind(c);
        var objects = new Dictionary<int, FieldEntity>();
        foreach (var e in map.Entities)
            if (TriggerObjects.KindOf(e.HasMixin) == TriggerObjectKind.Camera) objects[(int)e.Number("TriggerObjectID")] = e;
        return (t, c, objects);
    }

    /// <summary>A Trigger packet of type 2 or 3 with one camera event (id, on byte).</summary>
    static Maple2.PacketLib.Tools.ByteReader Event(byte type, int id, bool on)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(type);
        if (type == TriggerObjects.Load) w.Write(1);
        w.Write(id);
        w.Write((byte)(on ? 1 : 0));
        return new Maple2.PacketLib.Tools.ByteReader(ms.ToArray());
    }

    /// <summary>A Trigger packet of type 5: u8 count, the ids, u8 end.</summary>
    static Maple2.PacketLib.Tools.ByteReader Steps(bool end, params int[] ids)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(TriggerObjects.CameraObjects);
        w.Write((byte)ids.Length);
        foreach (int id in ids) w.Write(id);
        w.Write((byte)(end ? 1 : 0));
        return new Maple2.PacketLib.Tools.ByteReader(ms.ToArray());
    }

    void Near(string what, float got, float want, float eps = 1e-3f)
    {
        if (!(Mathf.Abs(got - want) <= eps)) fails.Add($"{what}: {got} (want {want})");
    }

    void Near(string what, Vector3 got, Vector3 want, float eps = 1e-2f)
    {
        if (!(got.DistanceTo(want) <= eps)) fails.Add($"{what}: {got} (want {want})");
    }

    void Mode(string what, TriggerCamera c, int want)
    {
        if (c.ModeType != want) fails.Add($"{what}: mode {c.ModeType} (want {want})");
    }

    void Run()
    {
        packs = PackSet.Shared(Settings.DataDir);
        Transforms();
        var (t, c, objs) = Field(FieldA);
        foreach (int id in new[] { 8001, 8014 })
            if (!objs.ContainsKey(id)) { fails.Add($"no camera object {id} on {FieldA}"); return; }
        var a = FieldTriggers.CameraSettingOf(objs[8001]);
        var b = FieldTriggers.CameraSettingOf(objs[8014]);
        notes.Add($"8001 fov {a.Fov} pos {a.Position} rot {a.Rotation}; 8014 fov {b.Fov}");

        // 8001: no interpolation times
        t.Apply(Event(TriggerObjects.Update, 8001, true));
        Mode("8001 on", c, TriggerCamera.Lock);
        if (c.Shown is { } s1) { Near("8001 on: position", s1.Position, a.Position); Near("8001 on: fov", s1.Fov, a.Fov);
            Near("8001 on: rotation, each axis above 180 less 360", s1.Rotation, new Vector3(a.Rotation.X, a.Rotation.Y, a.Rotation.Z - 360)); }
        else fails.Add("8001 on: nothing shown");
        t.Apply(Event(TriggerObjects.Load, 8001, false));
        Mode("8001 off at load", c, TriggerCamera.Lock);
        t.Apply(Event(TriggerObjects.Update, 8001, false));
        Mode("8001 off", c, TriggerCamera.Target);
        if (c.Shown != null) fails.Add("8001 off: still shown");

        // 8014: a 0.1 s linear fly-by into the lock mode, then a 0.5 s one back
        t.Apply(Event(TriggerObjects.Update, 8014, true));
        Mode("8014 on", c, TriggerCamera.FlyBy);
        if (c.FlyByMode != TriggerCamera.Lock) fails.Add($"8014 on: flies to mode {c.FlyByMode}");
        c.Update(0.05f);
        float half = (follow.Setting.Fov + b.Fov) / 2;
        Near("8014 fly at 0.05 s: fov", c.Shown?.Fov ?? -1, half);
        Near("8014 fly at 0.05 s: position", c.Shown?.Position ?? default, (follow.Setting.Position + b.Position) / 2, 0.1f);
        c.Update(0.06f);
        if (c.PendingMode != TriggerCamera.Lock) fails.Add($"8014 fly past its end: pending {c.PendingMode}");
        Near("8014 fly past its end: fov", c.Shown?.Fov ?? -1, b.Fov);
        c.Update(0.01f);
        Mode("8014 landed", c, TriggerCamera.Lock);
        Near("8014 landed: fov (the previous frame's)", c.Shown?.Fov ?? -1, half);
        var landed = c.Shown ?? default;
        t.Apply(Event(TriggerObjects.Update, 8014, false));
        Mode("8014 off", c, TriggerCamera.FlyBy);
        c.Update(0.25f);
        Near("8014 back at 0.25 s: fov", c.Shown?.Fov ?? -1, (landed.Fov + follow.Setting.Fov) / 2);
        Near("8014 back at 0.25 s: position", c.Shown?.Position ?? default, (landed.Position + follow.Setting.Position) / 2, 0.1f);
        c.Update(0.3f);
        c.Update(0.01f);
        Mode("8014 back", c, TriggerCamera.Target);

        // type 5: 8014 flies, 8001's start and end wait for it
        t.Apply(Steps(true, 8014, 8001));
        Mode("steps: first", c, TriggerCamera.FlyBy);
        var queued = string.Join(",", t.CameraSteps.Select(x => $"{x.Id}{(x.Start ? "+" : "-")}"));
        if (queued != "8001+,8001-") fails.Add($"steps: queued {queued} (want 8001+,8001-)");
        c.Update(0.2f);
        if (t.CameraSteps.Count != 2) fails.Add($"steps: {t.CameraSteps.Count} queued before the pending mode (want 2)");
        c.Update(0.01f);
        Mode("steps: after the fly-by", c, TriggerCamera.Target);
        if (t.CameraSteps.Count != 0) fails.Add($"steps: {t.CameraSteps.Count} left after the fly-by (want 0)");
        t.Apply(Event(TriggerObjects.Update, 8001, true));
        Mode("8001 on again", c, TriggerCamera.Lock);
        t.Apply(Steps(false, 0));
        Mode("steps: id 0", c, TriggerCamera.Target);

        // the camera reset (FUN_141863460): a path sent without its end stays locked until it comes; 0 s goes back at once,
        // else a kind 1 fly-by to the follow mode; the queued steps are dropped
        t.Apply(Steps(false, 8001));
        Mode("path without its end", c, TriggerCamera.Lock);
        t.ResetCamera(0f);
        Mode("reset 0 s", c, TriggerCamera.Target);
        t.Apply(Steps(false, 8001));
        t.ResetCamera(0.5f);
        Mode("reset 0.5 s", c, TriggerCamera.FlyBy);
        if (c.FlyByMode != TriggerCamera.Target) fails.Add($"reset 0.5 s: flies to mode {c.FlyByMode}");
        c.Update(0.25f);
        var lockedRot = new Vector3(a.Rotation.X, a.Rotation.Y, a.Rotation.Z - 360);
        Near("reset at 0.25 s: rotation, half way to the follow mode's", c.Shown?.Rotation ?? default, (lockedRot + follow.Setting.Rotation) / 2);
        c.Update(0.3f);
        c.Update(0.01f);
        Mode("reset 0.5 s done", c, TriggerCamera.Target);
        t.Apply(Steps(true, 8014, 8001));
        t.ResetCamera(0f);
        if (t.CameraSteps.Count != 0) fails.Add($"reset: {t.CameraSteps.Count} step(s) left queued (want 0)");
        c.Update(0.2f);
        c.Update(0.01f);
        Mode("reset during a fly-by, after it", c, TriggerCamera.Target);

        // Item 276: ResetCamera calls CameraMgr::FUN_140aed1c0 (ForgetSetting) to drop any remembered camera setting
        c.Effects.Remember();
        if (!c.Effects.Remembered) fails.Add("reset 276: setup did not mark remembered setting");
        t.ResetCamera(0f);
        if (c.Effects.Remembered) fails.Add("reset 276: ResetCamera left remembered setting set (ForgetSetting missing)");

        notes.Add($"8014 half fov {half}, landed {landed.Fov}");

        Eased();
        ModeFive();
        MinimapActors();
    }

    /// <summary>The minimap's trigger mark calls (triggeractioncli.cpp:702-704, :724-726): an actor event of a Load packet (the
    /// field's entry state, before the minimap is made) calls the minimap with the entity following, and the object keeps its
    /// IsVisible for the mark's later build (AddTrigger reads it); an Update event changes it again; a mesh event of a Load
    /// packet skips its fade, so the minimap is not called for it.</summary>
    void MinimapActors()
    {
        foreach (int field in new[] { FieldC, FieldA, FieldB })
        {
            var fd = FieldData.FindById(packs, field);
            if (fd == null) continue;
            var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
            var actor = map.Entities.FirstOrDefault(e => TriggerObjects.KindOf(e.HasMixin) == TriggerObjectKind.Actor);
            var mesh = map.Entities.FirstOrDefault(e => TriggerObjects.KindOf(e.HasMixin) == TriggerObjectKind.Mesh);
            if (actor == null) continue;
            var t = new FieldTriggers(map.Entities, new Dictionary<FieldEntity, List<(MultiMesh, int)>>());
            var calls = new List<(int, bool, bool)>();
            t.MinimapVisible += (id, on, follows) => calls.Add((id, on, follows));
            int a = (int)actor.Number("TriggerObjectID");
            if (t.ActorShown(a) != null) fails.Add($"actor {a}: an event before any came");

            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(TriggerObjects.Load);
                w.Write(mesh != null ? 2 : 1);
                w.Write(a); w.Write((byte)0); w.Write((short)0);               // actor: bool show, empty animation
                if (mesh != null)
                {
                    w.Write((int)mesh.Number("TriggerObjectID"));
                    w.Write((byte)0); w.Write((byte)1); w.Write(0); w.Write((short)0); w.Write(1f);   // mesh: show, flag, fade, model, scale
                }
                t.Apply(new Maple2.PacketLib.Tools.ByteReader(ms.ToArray()));
            }
            if (!calls.SequenceEqual(new[] { (a, false, true) })) fails.Add($"load packet minimap calls [{string.Join(" ", calls)}] (want only ({a}, False, True))");
            if (t.ActorShown(a) != false) fails.Add($"actor {a}: shown {t.ActorShown(a)} after the load packet hid it (want False)");

            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(TriggerObjects.Update);
                w.Write(a); w.Write((byte)1); w.Write((short)0);
                t.Apply(new Maple2.PacketLib.Tools.ByteReader(ms.ToArray()));
            }
            if (calls.Count != 2 || calls[1] != (a, true, true)) fails.Add($"update packet minimap calls [{string.Join(" ", calls)}]");
            if (t.ActorShown(a) != true) fails.Add($"actor {a}: shown {t.ActorShown(a)} after the update showed it (want True)");
            notes.Add($"minimap actor {a} on {field}{(mesh != null ? $", mesh {(int)mesh.Number("TriggerObjectID")}" : "")}");
            return;
        }
        fails.Add("no trigger actor on the checked fields");
    }

    /// <summary>Mode 5: TriggerObjectCamera::vfunc_3 and vfunc_4 (triggeractioncli.cpp:858-998) for the objects naming a file.
    /// Each object runs twice: its end queued with its start (it runs when the action mode is set, the camera is not in the
    /// follow mode, so the depth of field is handed back and the follow mode's next SetMode ends it), and its end after the action frame already went back to the
    /// follow mode (vfunc_4 does nothing but the flag and the remembered setting then, the depth of field stays on).</summary>
    void ModeFive()
    {
        var (t, c, objs) = Field(FieldC);
        c.Shakes = new CameraEffects();
        var withFile = objs.Where(o => !string.IsNullOrEmpty(o.Value.Get("XmlFilePath"))).OrderBy(o => o.Key).ToList();
        if (withFile.Count == 0) { fails.Add($"no mode 5 camera object on {FieldC}"); return; }
        foreach (var (id, e) in withFile)
        {
            var set = FieldTriggers.CameraSettingOf(e);
            float speed = (float)e.Number("StartInterpolationTime", 0), end = (float)e.Number("EndInterpolationTime", 0);
            bool flag = e.Bool("EnableCameraEffect", true), fixedAfter = e.Bool("FixedLocationAfterEffect");
            string w = $"mode 5 object {id}";
            if (speed == 0f) { fails.Add($"{w}: no start fly-by (the check expects one)"); continue; }
            for (int run = 0; run < 2; run++)
            {
                bool early = run == 0;
                string r = $"{w} {(early ? "ended during the fly-by" : "ended after its frame")}";
                t.Apply(Steps(false, 0));
                c.Update(0.01f);
                c.Update(0.01f);
                bool wasOn = c.Effects.DofOn;
                if (early) t.Apply(Steps(true, id));
                else t.Apply(Event(TriggerObjects.Update, id, true));
                if (!c.Effects.DofOn) fails.Add($"{r}: no depth of field asked");
                if (!wasOn)
                {
                    Near($"{r}: dof near", c.Effects.DofNear, set.DofNear);
                    Near($"{r}: dof far", c.Effects.DofFar, set.DofFar);
                }
                if (c.Shakes.EnableCameraEffect != flag) fails.Add($"{r}: effects flag {c.Shakes.EnableCameraEffect} (want {flag})");
                if (c.Effects.Remembered != fixedAfter) fails.Add($"{r}: remembered {c.Effects.Remembered} (want {fixedAfter})");
                Mode($"{r}: start", c, TriggerCamera.FlyBy);
                if (c.FlyByMode != TriggerCamera.Action) fails.Add($"{r}: flies to mode {c.FlyByMode}");
                Near($"{r}: end interpolation kept for the end", c.Effects.EndInterpolation, end);
                if (early)
                {
                    // the queued end waits for the fly-by; it runs when the action mode is set, before that mode's first frame
                    c.Update(speed + 0.1f);
                    c.Update(0.01f);
                    if (!c.Shakes.EnableCameraEffect) fails.Add($"{r}: effects flag still off");
                    if (c.Effects.Remembered) fails.Add($"{r}: setting still remembered");
                    if (!c.Effects.DofFadeOut) fails.Add($"{r}: depth of field not handed back");
                    if (end == 0f)
                    {
                        Mode($"{r}: back at once", c, TriggerCamera.Target);
                        if (!c.Effects.DofOn) fails.Add($"{r}: the fade resolved before it was asked for (the client sets the mode first)");
                    }
                    else
                    {
                        Mode($"{r}: flying back", c, TriggerCamera.FlyBy);
                        c.Update(end + 0.1f);
                        c.Update(0.01f);
                        Mode($"{r}: back", c, TriggerCamera.Target);
                        if (c.Effects.DofOn) fails.Add($"{r}: depth of field on after the follow mode");
                    }
                    continue;
                }
                c.Update(speed + 0.1f);
                if (c.PendingMode != TriggerCamera.Action) fails.Add($"{r}: fly-by over, pending {c.PendingMode} (want the action mode)");
                c.Update(0.01f);
                Near($"{r}: end interpolation stopped by the first frame", c.Effects.EndInterpolation, 0f);
                if (c.PendingMode != TriggerCamera.Target) fails.Add($"{r}: first frame leaves pending {c.PendingMode} (want the follow mode)");
                c.Update(0.01f);
                if (end == 0f) Mode($"{r}: after its frame", c, TriggerCamera.Target);
                else
                {
                    Mode($"{r}: after its frame, end {end} s", c, TriggerCamera.FlyBy);
                    if (c.FlyByMode != TriggerCamera.Target) fails.Add($"{r}: flies to mode {c.FlyByMode}");
                    c.Update(end + 0.1f);
                    c.Update(0.01f);
                }
                Mode($"{r}: back", c, TriggerCamera.Target);
                t.Apply(Event(TriggerObjects.Load, id, false));
                if (!c.Shakes.EnableCameraEffect) fails.Add($"{r}: effects flag still off");
                if (c.Effects.Remembered) fails.Add($"{r}: setting still remembered");
                Mode($"{r}: still the follow mode", c, TriggerCamera.Target);
                if (!c.Effects.DofOn) fails.Add($"{r}: depth of field handed back though the camera was already in the follow mode");
            }
            notes.Add($"{id}: start {speed} s end {end} s flag {flag} remembered {fixedAfter}");
        }
    }

    void Eased()
    {
        var (t, c, objs) = Field(FieldB);
        foreach (int id in new[] { 8010, 8006 })
            if (!objs.ContainsKey(id)) { fails.Add($"no camera object {id} on {FieldB}"); return; }
        var from = follow.Setting;
        // 8010: log, 0.5 s
        var s = FieldTriggers.CameraSettingOf(objs[8010]);
        if ((int)objs[8010].Number("StartInterpolator") != 2) fails.Add("8010 is not log");
        t.Apply(Event(TriggerObjects.Update, 8010, true));
        c.Update(0.1f);
        float k = MathF.Log(0.2f * 10f + 1f) / 2.397895f;
        Near("8010 log at 0.1 s: fov", c.Shown?.Fov ?? -1, from.Fov + (s.Fov - from.Fov) * k);
        var rot = Ms2.Net.CameraMath.RotationLerp(0.2f, (from.Rotation.X, from.Rotation.Y, from.Rotation.Z), (s.Rotation.X, s.Rotation.Y, s.Rotation.Z));
        Near("8010 log at 0.1 s: rotation (linear)", c.Shown?.Rotation ?? default, new Vector3(rot.X, rot.Y, rot.Z));
        t.Apply(Steps(false, 0));
        // 8006: exp, 3 s
        s = FieldTriggers.CameraSettingOf(objs[8006]);
        if ((int)objs[8006].Number("StartInterpolator") != 3) fails.Add("8006 is not exp");
        t.Apply(Event(TriggerObjects.Update, 8006, true));
        c.Update(1f);
        k = (MathF.Exp(5f / 3f) - 1f) / 147.41316f;
        Near("8006 exp at 1 s: position", c.Shown?.Position ?? default, from.Position + (s.Position - from.Position) * k, 0.1f);
        notes.Add($"exp k {k:F4}");
    }

    void Transforms()
    {
        var x = new CameraSetting { Rotation = new Vector3(90, 0, 0), Position = new Vector3(1, 2, 3) }.Transform();
        Near("rotation (90,0,0): view", -x.Basis.Z, new Vector3(1, 0, 0), 1e-4f);
        Near("rotation (90,0,0): up", x.Basis.Y, new Vector3(0, 1, 0), 1e-4f);
        Near("position (1,2,3)", x.Origin, new Vector3(1, 3, -2), 1e-4f);
        (float, float, float) a = (90, 45, 315), b = (270, 45, 180);
        foreach (var (r, want) in new[] { (0f, a), (1f, b) })
        {
            var got = Ms2.Net.CameraMath.RotationLerp(r, a, b);
            var m = Ms2.Net.CameraMath.FromEuler(got.Item1, got.Item2, got.Item3);
            var w = Ms2.Net.CameraMath.FromEuler(want.Item1, want.Item2, want.Item3);
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++)
                if (Math.Abs(m[i, j] - w[i, j]) > 1e-3) { fails.Add($"rotation blend at {r}: [{i},{j}] {m[i, j]} (want {w[i, j]})"); i = 3; break; }
        }
    }

    void Done()
    {
        if (done) return;
        done = true;
        GD.Print($"trigger camera check: {string.Join("; ", notes)}");
        GD.Print($"trigger camera check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
