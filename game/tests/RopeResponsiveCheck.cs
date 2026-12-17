using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/rope_responsive.tscn) of the responsive rope option (Settings.ResponsiveRope) on real fields'
/// ropes, at 30, 60, 144 and 400 fps, with the option off (the client) and on:
/// - turn: a side key pressed on the rope turns after 500 ms off (StateRope::vfunc_8 m_timerD8, statemanager.cpp:1360),
///   on the press frame on; the turn rate (MoveConfig.RopeTurnRate) and so the angle 1 s after the press stay the client's.
/// - held Up at the rope's base (the key down since before, no press): off no rope (FUN_141659b80 kind 1 wants the press);
///   on the rope. The same held key 60 from the rope (out of its 50 reach) takes none: the reach is unchanged.
/// - Up pressed in the jump's first 50 ms and held: off no rope (the press is gone before StateJump reads it,
///   statejump.cpp:225); on the rope once the jump is past its apex (the held branch, as for a ladder).
/// - jump off the rope with Up held for 1.5 s: never the rope again, on or off (the held key does not take it back).
/// - Up and Jump held together at a grounded base: a jump, on or off (the held Up never takes the jump key's frame).
/// - a side key held from the take's first frame: the body follows the same path onto the rope as with no key, on or off
///   (the turn waits for the 0.2 s take; a turn in it would snap the body onto the rope).
/// - the per-frame cost on the rope (Step, mean us) and the bytes allocated over 600 rope frames, off and on.
/// Fields: MS2_ROPE_FIELDS (comma separated field ids) or the default list; up to 4 ropes a field. Needs MS2_DATA and
/// MS2_NIFXML (or local.cfg). Quits with 0 when every check passes, else 1.
/// </summary>
public partial class RopeResponsiveCheck : Node3D
{
    static readonly int[] DefaultFields = { 2000023, 2000001, 61000004, 61000006, 81000001, 2000292, 2000290, 2000332, 2000268 };
    static readonly int[] Rates = { 30, 60, 144, 400 };
    const int RopesPerField = 4;

    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    PackSet packs;
    ModelBuilder builder;
    Player pc;
    MethodInfo takeRope;
    Action<double> step;
    FieldInfo prevInput, ropeAngle, ropeSub;
    int[] fields;
    int fieldIndex, wait, ropes, built, jumped, hung, bothJumped;
    Node3D world;
    FieldMap map;
    FlatLibrary flats;
    FieldBuilder fb;
    float dt;
    readonly double[] costUs = new double[2];
    readonly long[] allocBytes = new long[2];
    readonly int[] costFrames = new int[2];

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.BoundsMin = new Vector3(-1e6f, -1e6f, -1e6f);
        pc.BoundsMax = new Vector3(1e6f, 1e6f, 1e6f);
        const BindingFlags inst = BindingFlags.Instance | BindingFlags.NonPublic;
        step = (Action<double>)typeof(Player).GetMethod("Step", inst).CreateDelegate(typeof(Action<double>), pc);
        takeRope = typeof(Player).GetMethod("TryRope", inst);
        prevInput = typeof(Player).GetField("prevInput", inst);
        ropeAngle = typeof(Player).GetField("ropeAngle", inst);
        ropeSub = typeof(Player).GetField("rsub", inst);
        var env = System.Environment.GetEnvironmentVariable("MS2_ROPE_FIELDS");
        fields = string.IsNullOrEmpty(env) ? DefaultFields
            : Array.ConvertAll(env.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), int.Parse);
    }

    public override void _Process(double delta)
    {
        try
        {
            if (world == null)
            {
                if (fieldIndex == fields.Length) { Finish(); return; }
                var xblock = FieldData.XBlockOf(packs, fields[fieldIndex]) ?? throw new InvalidOperationException("no xblock");
                map = FieldMap.Load(packs, flats ??= new FlatLibrary(packs), xblock);
                if (!map.Entities.Exists(Climbables.IsClimbable)) { fieldIndex++; return; }
                built++;
                fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
                foreach (var _ in fb.BuildSteps(map)) { }
                world = fb.World;
                AddChild(world);
                wait = 3;
                return;
            }
            if (--wait > 0) return;
            Field(fields[fieldIndex]);
        }
        catch (Exception e) { fails.Add($"{fields[Math.Min(fieldIndex, fields.Length - 1)]}: {e.InnerException ?? e}"); }
        if (world != null) { RemoveChild(world); world.QueueFree(); world = null; }
        fieldIndex++;
    }

    void Finish()
    {
        SetProcess(false);
        Settings.ResponsiveRope = false;
        for (int on = 0; on < 2; on++)
            GD.Print($"rope responsive: cost {(on == 1 ? "on " : "off")}: {costUs[on] / Math.Max(1, costFrames[on]):0.00} us a rope frame"
                + $" over {costFrames[on]} frames, {allocBytes[on]} bytes allocated");
        GD.Print($"rope responsive: {built} fields, {ropes} ropes ({jumped} jumped at from the ground, {hung} hung above another)");
        if (ropes == 0) fails.Add("no rope in the fields");
        if (jumped == 0) fails.Add("no rope with ground at its base");
        if (bothJumped == 0) fails.Add("no Up and Jump check jumped from a rope's base");
        GD.Print($"rope responsive: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Steps(float seconds)
    {
        int n = Mathf.CeilToInt(seconds / dt - 1e-3f);
        for (int i = 0; i < n; i++) { step(dt); pc.Anim.Advance(dt); }
    }

    /// <summary>Puts the pc idle at <paramref name="at"/> with <paramref name="held"/> down since the frame before, after a frame
    /// with no key down (the Up latch of a rope before is let go).</summary>
    void Place(Vector3 at, Vector2 held)
    {
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        pc.EnterIdleOrFall(false);
        pc.GlobalPosition = at;
        pc.ResetMotion();
        step(dt);
        pc.Input2 = held;
        pc.JumpHeld = false;
        pc.EnterIdleOrFall(false);
        pc.GlobalPosition = at;
        pc.ResetMotion();
        prevInput.SetValue(pc, held);
    }

    bool TakeRope(string what, Climbables.Climb l)
    {
        Place(l.Base, Vector2.Zero);
        if (!(bool)takeRope.Invoke(pc, new object[] { 1 })) { fails.Add($"{what}: no hold from its base {l.Base}"); return false; }
        Steps(0.4f);   // past the 0.2 s take
        if (pc.State == Player.MoveState.Rope) return true;
        fails.Add($"{what}: let go after the take ({pc.State})");
        return false;
    }

    /// <summary>The time from a side key's press to the first turn, and the angle turned 1 s after the press.</summary>
    (float first, float angle) Turn(string what, Climbables.Climb l)
    {
        if (!TakeRope(what, l)) return (float.NaN, float.NaN);
        float a0 = (float)ropeAngle.GetValue(pc), first = float.NaN, t = 0;
        pc.Input2 = new Vector2(1, 0);
        int n = Mathf.CeilToInt(1f / dt - 1e-3f);
        for (int i = 0; i < n; i++)
        {
            step(dt); pc.Anim.Advance(dt);
            t += dt;
            if (float.IsNaN(first) && Mathf.Abs((float)ropeAngle.GetValue(pc) - a0) > 1e-6f) first = t;
            if (pc.State != Player.MoveState.Rope) { fails.Add($"{what}: left the rope turning ({pc.State})"); break; }
        }
        float angle = Mathf.Abs((float)ropeAngle.GetValue(pc) - a0);
        pc.Input2 = Vector2.Zero;
        return (first, angle);
    }

    /// <summary>Whether the pc is on the rope within <paramref name="seconds"/>, Up held since before the start.</summary>
    bool HeldUpTakes(Vector3 at, float seconds)
    {
        Place(at, new Vector2(0, 1));
        int n = Mathf.CeilToInt(seconds / dt - 1e-3f);
        for (int i = 0; i < n; i++)
        {
            step(dt); pc.Anim.Advance(dt);
            if (pc.State == Player.MoveState.Rope) return true;
        }
        return false;
    }

    /// <summary>A straight jump from the base with Up pressed on its second frame and held: the time it takes the rope, NaN
    /// when it takes none, infinity when the base has no ground to jump from.</summary>
    float LateUpJump(string what, Climbables.Climb l)
    {
        Place(l.Base, Vector2.Zero);
        Steps(0.1f);   // settle on the ground
        pc.JumpHeld = true;
        step(dt); pc.Anim.Advance(dt);
        pc.JumpHeld = false;
        if (pc.State != Player.MoveState.Jump) return float.PositiveInfinity;   // a segment hung above another: no ground at its base
        pc.Input2 = new Vector2(0, 1);
        float t = dt;
        for (int i = 0; i < Mathf.CeilToInt(1.5f / dt); i++)
        {
            step(dt); pc.Anim.Advance(dt);
            t += dt;
            if (pc.State == Player.MoveState.Rope) { pc.Input2 = Vector2.Zero; return t; }
            if (pc.State != Player.MoveState.Jump) break;
        }
        pc.Input2 = Vector2.Zero;
        return float.NaN;
    }

    /// <summary>Up and Jump both held since before, standing at the base: the state after one frame (Jump or Rope); null
    /// when the base has no ground to jump from.</summary>
    Player.MoveState? HeldUpAndJump(Climbables.Climb l)
    {
        Place(l.Base, Vector2.Zero);
        Steps(0.1f);   // settle on the ground
        if (!pc.Grounded || pc.State != Player.MoveState.Idle) return null;
        pc.Input2 = new Vector2(0, 1);
        prevInput.SetValue(pc, pc.Input2);   // held since before: no press
        pc.JumpHeld = true;
        step(dt); pc.Anim.Advance(dt);
        pc.JumpHeld = false;
        var s = pc.State;
        pc.Input2 = Vector2.Zero;
        return s;
    }

    /// <summary>The body's path through the 0.2 s take with a side key held from its first frame, against the path with no key:
    /// the largest gap between them while the take runs.</summary>
    float TakeGap(Climbables.Climb l)
    {
        var path = new List<Vector3>();
        float gap = 0;
        for (int side = 0; side < 2; side++)
        {
            Place(l.Base, Vector2.Zero);
            if (!(bool)takeRope.Invoke(pc, new object[] { 1 })) return float.NaN;
            pc.Input2 = new Vector2(side, 0);
            for (int i = 0; ropeSub.GetValue(pc).ToString() == "Take" && pc.State == Player.MoveState.Rope && i < 200; i++)
            {
                step(dt); pc.Anim.Advance(dt);
                if (side == 0) path.Add(pc.GlobalPosition);
                else if (i < path.Count) gap = Mathf.Max(gap, pc.GlobalPosition.DistanceTo(path[i]));
            }
            pc.Input2 = Vector2.Zero;
        }
        return gap;
    }

    /// <summary>Jumps off the rope with Up held and keeps it held 1.5 s: true when the rope took the pc again.</summary>
    bool RegrabAfterJumpOff(string what, Climbables.Climb l)
    {
        if (!TakeRope(what, l)) return false;
        pc.Input2 = new Vector2(0, 1);
        Steps(0.2f);
        pc.JumpHeld = true;
        step(dt); pc.Anim.Advance(dt);
        pc.JumpHeld = false;
        if (pc.State == Player.MoveState.Rope) { fails.Add($"{what}: no jump off the rope"); return false; }
        int n = Mathf.CeilToInt(1.5f / dt);
        for (int i = 0; i < n; i++)
        {
            step(dt); pc.Anim.Advance(dt);
            if (pc.State == Player.MoveState.Rope) { pc.Input2 = Vector2.Zero; return true; }
        }
        pc.Input2 = Vector2.Zero;
        return false;
    }

    void Cost(Climbables.Climb l, int on)
    {
        if (!TakeRope("cost", l)) return;
        pc.Input2 = new Vector2(1, 0);
        for (int i = 0; i < 30; i++) step(dt);   // warm
        const int n = 600;
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        long t0 = Stopwatch.GetTimestamp();
        for (int i = 0; i < n; i++) step(dt);
        long t1 = Stopwatch.GetTimestamp();
        allocBytes[on] += GC.GetAllocatedBytesForCurrentThread() - b0;
        costUs[on] += (t1 - t0) * 1e6 / Stopwatch.Frequency;
        costFrames[on] += n;
        pc.Input2 = Vector2.Zero;
    }

    void Field(int field)
    {
        var climbs = Climbables.From(map, fb.ClimbBodies);
        foreach (var c in climbs.All)
        {
            c.Usable = true;
            if (fb.TriggerColliders.TryGetValue(c.Entity, out var tc)) tc.SetOn(true);
        }
        pc.Climbs = climbs;
        int n = 0;
        foreach (var l in climbs.All)
        {
            if (!l.IsRope || n == RopesPerField) continue;
            n++;
            ropes++;
            foreach (int fps in Rates)
            {
                dt = 1f / fps;
                for (int on = 0; on < 2; on++)
                {
                    Settings.ResponsiveRope = on == 1;
                    string what = $"{field} {l.Name} {fps} fps {(on == 1 ? "on" : "off")}";
                    // turn
                    var (first, angle) = Turn(what, l);
                    float delay = on == 1 ? 0f : MoveConfig.RopeTurnDelay;
                    if (!(first >= delay - 1e-4f && first <= delay + dt + 1e-4f))
                        fails.Add($"{what}: first turn {first:0.####} s after the press, want {delay} s (+1 frame)");
                    float want = MoveConfig.RopeTurnRate * (1f - delay);
                    if (!(Mathf.Abs(angle - want) <= 2 * MoveConfig.RopeTurnRate * dt + 1e-3f))
                        fails.Add($"{what}: turned {angle:0.###} rad in 1 s, want {want:0.###}");
                    // held Up at the base, and 60 from it
                    bool atBase = HeldUpTakes(l.Base, 0.3f);
                    if (atBase != (on == 1)) fails.Add($"{what}: held Up at the base {(atBase ? "took" : "did not take")} the rope");
                    var far = l.Base + new Vector3(MoveConfig.LadderReach + 10f, 0, 0);
                    pc.CameraYaw = Mathf.Pi / 2;   // forward = -X: Up walks away from the rope
                    if (HeldUpTakes(far, dt)) fails.Add($"{what}: held Up 60 from the rope took it");
                    pc.CameraYaw = 0;
                    // Up pressed early in a jump, held
                    float late = LateUpJump(what, l);
                    if (float.IsPositiveInfinity(late)) { if (on == 0 && fps == 60) hung++; }
                    else if (on == 0 && fps == 60) jumped++;
                    if (float.IsPositiveInfinity(late)) { }
                    else if (on == 0 && !float.IsNaN(late)) fails.Add($"{what}: Up pressed in the jump's first 50 ms took the rope at {late:0.###} s");
                    else if (on == 1 && float.IsNaN(late)) fails.Add($"{what}: Up held through a jump at the rope did not take it");
                    // jump off with Up held
                    if (RegrabAfterJumpOff(what, l)) fails.Add($"{what}: the rope took the pc again after a jump off it with Up held");
                    // Up and Jump held at a grounded base: the jump
                    var both = HeldUpAndJump(l);
                    if (both == Player.MoveState.Jump) bothJumped++;
                    if (both == Player.MoveState.Rope) fails.Add($"{what}: Up and Jump held at the base took the rope, not the jump");
                    // a side key held through the take
                    float gap = TakeGap(l);
                    if (!(gap <= 1e-3f)) fails.Add($"{what}: a side key held through the take moved the body {gap:0.###} off the take's path");
                    if (fps == 60) Cost(l, on);
                    if (fps == 60) GD.Print($"rope responsive: {what}: first turn {first:0.###} s, {angle:0.###} rad in 1 s; held Up at base {atBase}; Up+Jump held {both}; take gap {gap:0.###}; late Up in a jump {(float.IsPositiveInfinity(late) ? "no ground" : float.IsNaN(late) ? "no rope" : $"rope at {late:0.###} s")}");
                }
            }
        }
        Settings.ResponsiveRope = false;
        GD.Print($"rope responsive: {field}: {n} ropes");
    }
}
