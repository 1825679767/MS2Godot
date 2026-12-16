using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/ladder_jump_off.tscn) of the jump off a ladder or a rope on real fields (GitHub issue #158:
/// walking into a ladder and mashing the keys left the pc on the spot, unable to jump). On each field every ladder and rope
/// segment is taken from its base (a ladder's low rung, FUN_1417d9880: 51 above the base) and, with the up key held, the
/// jump key is pressed. StateLadder::vfunc_8 (stateladder.cpp:253-262) clears the jump's direction when only up is down: the
/// jump goes straight up from the rung, with the capsule 5 into its own ladder's NIF mesh and its top 4 under the next
/// segment's bottom face. The jump must rise its full height (2 JumpParam) before the held up key takes the ladder again
/// (StateJump::FUN_1417d6620): a jump that glances off a segment of the stack above comes up short. The field's other
/// colliders still stop it, so a jump whose up pass met one (a ceiling, a ledge it drifts under) is counted apart
/// ("roofed") and not failed.
/// Trigger ladders (their colliders off until a trigger script turns them on) are taken as on, colliders too.
/// From each ladder's low rung the jump also leaves back (down key), aside (a side key), and toward the ladder (up and a side
/// key): the jump's up pass alone skips the bodies of the ladder's stack (NxController.IgnoreClimb), so the back and side
/// jumps must not go into the ladder, and a jump toward it takes the same path as with no pass skipping the ladder, or,
/// where that one stalls on the rung, keeps the feet in front of the ladder's plane.
/// Fields: MS2_LADDER_FIELDS (comma separated field ids, or "all": every field of the data with a ladder or a rope) or the
/// default list. Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when every check passes, else 1.
/// </summary>
public partial class LadderJumpOffCheck : Node3D
{
    // Ellinia (the issue's field), Tria, two minigame courses with ladder stacks, the fishing ground, and stacks whose
    // segments have bodies of their own: trigger ladders on at load (2000292) and turned on by a trigger (2000290), vibrate
    // ladders (2000332), and a stack across two collision groups (2000268)
    static readonly int[] DefaultFields = { 2000023, 2000001, 61000004, 61000006, 81000001, 2000292, 2000290, 2000332, 2000268 };
    const float Dt = 1f / 167;   // the issue's frame rate

    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    readonly SortedDictionary<string, int> models = new(StringComparer.Ordinal);   // the climbables' models (rope / ladder)
    // the capsule 2 narrower and 4 shorter than the pc's (MoveConfig.Radius / Height), for Roofed
    readonly PhysicsShapeQueryParameters3D roofQuery = new()
    {
        Shape = new CapsuleShape3D { Radius = MoveConfig.Radius - 2, Height = MoveConfig.Height - 4 },
        CollisionMask = 0x201,
    };
    readonly Godot.Collections.Array<Rid> roofEx = new();
    const float RoofLift = 8f;
    FieldInfo nxHit;
    PackSet packs;
    ModelBuilder builder;
    Player pc;
    MethodInfo step, take, takeRope;
    string[] fields;   // xblocks
    bool all;
    int fieldIndex, wait, total, offTotal, built;
    Node3D world;
    FieldMap map;
    FlatLibrary flats;
    FieldBuilder fb;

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
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
        take = typeof(Player).GetMethod("TryLadder", BindingFlags.Instance | BindingFlags.NonPublic);
        nxHit = typeof(Player).GetField("nxHit", BindingFlags.Instance | BindingFlags.NonPublic);
        takeRope = typeof(Player).GetMethod("TryRope", BindingFlags.Instance | BindingFlags.NonPublic);
        var env = System.Environment.GetEnvironmentVariable("MS2_LADDER_FIELDS");
        all = env == "all";
        fields = all ? AllXBlocks()
            : Array.ConvertAll(string.IsNullOrEmpty(env) ? DefaultFields
                : Array.ConvertAll(env.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), int.Parse),
                id => FieldData.XBlockOf(packs, id) ?? throw new InvalidOperationException($"field {id}: no xblock"));
    }

    public override void _Process(double delta)
    {
        try
        {
            if (world == null)
            {
                if (fieldIndex == fields.Length) { Finish(); return; }
                map = FieldMap.Load(packs, flats ??= new FlatLibrary(packs), fields[fieldIndex]);
                if (all && !map.Entities.Exists(Climbables.IsClimbable)) { fieldIndex++; return; }
                built++;
                fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
                foreach (var _ in fb.BuildSteps(map)) { }
                world = fb.World;
                AddChild(world);
                wait = 3;   // the colliders are in the physics space from the next frames on
                return;
            }
            if (--wait > 0) return;
            Jumps(fields[fieldIndex]);
        }
        catch (Exception e) { fails.Add($"{fields[Math.Min(fieldIndex, fields.Length - 1)]}: {e.InnerException ?? e}"); }
        if (world != null) { RemoveChild(world); world.QueueFree(); world = null; }
        fieldIndex++;
    }

    void Finish()
    {
        SetProcess(false);
        foreach (var (m, c) in models) GD.Print($"ladder jump off: model {m}: {c} segments");
        GD.Print($"ladder jump off: {built} fields, {total} segments, {offTotal} jumps back / aside");
        GD.Print($"ladder jump off: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>Every field's xblock in the data (FieldData's index, by reflection), once each.</summary>
    string[] AllXBlocks()
    {
        var index = typeof(FieldData).GetMethod("IndexOf", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { packs });
        var byXBlock = (System.Collections.IDictionary)index.GetType().GetField("ByXBlock").GetValue(index);
        var list = new List<string>();
        foreach (var k in byXBlock.Keys) list.Add((string)k);
        list.Sort(StringComparer.Ordinal);
        return list.ToArray();
    }

    void Steps(int n)
    {
        for (int i = 0; i < n; i++) { step.Invoke(pc, new object[] { (double)Dt }); pc.Anim.Advance(Dt); }
    }

    /// <summary>
    /// A collider other than a ladder's or a rope's just above the capsule at <paramref name="feet"/>, where the jump's up
    /// pass met something: the capsule a little narrower (no wall it leans on counts) and <see cref="RoofLift"/> higher
    /// overlaps it. Every climbable's mesh is left out (the field's own list, not the stack the jump skips: a jump that
    /// skips too little of its stack is not excused by it).
    /// </summary>
    bool Roofed(Vector3 feet)
    {
        roofQuery.Transform = new Transform3D(Basis.Identity, feet + new Vector3(0, MoveConfig.Height / 2 + RoofLift, 0));
        return GetWorld3D().DirectSpaceState.IntersectShape(roofQuery, 1).Count > 0;
    }

    // the jump keys besides the held up key: back (down), the side keys, and up with a side key (into the ladder, diagonal)
    static readonly Vector2[] OffKeys = { new(0, -1), new(-1, 0), new(1, 0), new(-1, 1), new(1, 1) };
    // how far past the rung (along the facing, into the ladder) a jump may carry the feet: the capsule starts 5 into the mesh
    const float IntoLimit = 1f;
    // the straight jump's apex: StartJump's v0 = sqrt(2 * (2 h) * -g) rises 2 h (MoveConfig.JumpParam = h)
    const float FullRise = 2 * MoveConfig.JumpParam;

    /// <summary>Takes <paramref name="l"/> from its base and holds 40 frames: the rung, or null (a failure is listed).</summary>
    Vector3? Hold(string field, Climbables.Climb l)
    {
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        pc.EnterIdleOrFall(true);
        pc.GlobalPosition = l.Base;
        pc.ResetMotion();
        if (!(bool)(l.IsRope ? takeRope : take).Invoke(pc, new object[] { 1 })) { fails.Add($"{field} {l.Name}: no hold from its base {l.Base}"); return null; }
        Steps(40);
        if (pc.State != (l.IsRope ? Player.MoveState.Rope : Player.MoveState.Ladder)) { fails.Add($"{field} {l.Name}: let go before the jump ({pc.State})"); return null; }
        return pc.GlobalPosition;
    }

    /// <summary>Jumps with <paramref name="keys"/> held from the hold; false (listed) when no jump started.</summary>
    bool Jump(string field, Climbables.Climb l, Vector3 rung, Vector2 keys)
    {
        pc.Input2 = keys;
        pc.JumpHeld = true;
        Steps(1);
        pc.JumpHeld = false;
        if (pc.State == Player.MoveState.Jump) return true;
        fails.Add($"{field} {l.Name}: no jump off with keys {keys} from {rung} ({pc.State})");
        return false;
    }

    /// <summary>How far past the rung, along the facing <paramref name="face"/>, a jump off the low rung with <paramref name="keys"/>
    /// carries the feet; NaN (listed) when no jump started.</summary>
    float Into(string field, Climbables.Climb l, Vector2 keys, Vector3 face)
    {
        if (Hold(field, l) is not Vector3 rung || !Jump(field, l, rung, keys)) return float.NaN;
        float into = 0;
        for (int i = 0; i < 400 && pc.State == Player.MoveState.Jump; i++)
        {
            Steps(1);
            var d = pc.GlobalPosition - rung;
            into = Mathf.Max(into, d.X * face.X + d.Z * face.Z);
        }
        pc.Input2 = Vector2.Zero;
        return into;
    }

    void Jumps(string field)
    {
        var climbs = Climbables.From(map, fb.ClimbBodies);
        // trigger ladders start off until a trigger script turns them on (TriggerObjectRope, which shows the mesh and its
        // colliders too): taken here as if on
        foreach (var c in climbs.All)
        {
            c.Usable = true;
            if (fb.TriggerColliders.TryGetValue(c.Entity, out var tc)) tc.SetOn(true);
        }
        pc.Climbs = climbs;
        roofEx.Clear();
        roofEx.Add(pc.GetRid());
        foreach (var c in climbs.All)
            if (c.Body.IsValid && !roofEx.Contains(c.Body)) roofEx.Add(c.Body);
        roofQuery.Exclude = roofEx;
        int n = 0, roofed = 0, rose = 0, ropes = 0, off = 0;
        float minRise = float.MaxValue, maxInto = float.MinValue;
        foreach (var l in climbs.All)
        {
            n++;
            if (l.IsRope) ropes++;
            var model = $"{(l.IsRope ? "rope" : "ladder")} {l.Entity.ModelName}";
            models[model] = models.GetValueOrDefault(model) + 1;
            if (Hold(field, l) is not Vector3 rung) continue;
            if (!Jump(field, l, rung, new Vector2(0, 1))) continue;
            // the jump's first move whose up pass met something starts at upAt (the held up key steers the jump: it may
            // drift under a ledge that a check above the rung would not see)
            float peak = rung.Y;
            Vector3? upAt = null;
            for (int i = 0; i < 400 && pc.State == Player.MoveState.Jump; i++)
            {
                var from = pc.GlobalPosition;
                Steps(1);
                peak = Mathf.Max(peak, pc.GlobalPosition.Y);
                if (upAt == null && pc.State == Player.MoveState.Jump && ((NxController.Hit)nxHit.GetValue(pc) & NxController.Hit.Up) != 0)
                    upAt = from;
            }
            pc.Input2 = Vector2.Zero;
            minRise = Mathf.Min(minRise, peak - rung.Y);
            if (peak - rung.Y >= FullRise - 0.5f) rose++;
            else if (upAt is Vector3 at && Roofed(at)) roofed++;
            else fails.Add($"{field} {l.Name}: the jump off the rung at {World.FieldPortals.ToMs2(rung)} rose {peak - rung.Y:0.##}, want {FullRise}"
                + (upAt is Vector3 u ? $" (its up pass met something at {World.FieldPortals.ToMs2(u)}, nothing there but climbables' meshes)" : " (no up pass met anything)"));
            if (l.IsRope) continue;
            // the other jumps meet the ladders' meshes as before: only the jump's up pass skips the ladder's body, so a jump back
            // or aside does not go into the ladder, and one with up and a side key (toward the ladder) takes the path it takes
            // with no pass skipping it. The camera looks along the facing: the up key goes toward the ladder
            var face = Climbables.Direction(l.YawDeg + 180f);
            pc.CameraYaw = Mathf.Atan2(-face.X, -face.Z);
            foreach (var keys in OffKeys)
            {
                // with the stack's bodies known (the jump's up pass skips them), then without (no pass skips them)
                float with = Into(field, l, keys, face), bare = with;
                if (float.IsNaN(with)) continue;
                if (l.StackBodies != null)
                {
                    var b = l.StackBodies;
                    l.StackBodies = null;
                    bare = Into(field, l, keys, face);
                    l.StackBodies = b;
                }
                off++;
                maxInto = Mathf.Max(maxInto, with);
                if (keys.Y <= 0 && with > IntoLimit)
                    fails.Add($"{field} {l.Name}: the jump off its low rung with keys {keys} went {with:0.##} into the ladder");
                // a jump that stalls with no pass skipping the ladder (the issue) stays put; it may now go on, but its feet stay in
                // front of the ladder's own plane (the rung is Extrude out of it): no pass carries them through the ladder
                if (!float.IsNaN(bare) && Mathf.Abs(with - bare) > 0.5f && with >= Mathf.Abs(l.Extrude))
                    fails.Add($"{field} {l.Name}: the jump off its low rung with keys {keys} went {with:0.##} into the ladder (its plane {Mathf.Abs(l.Extrude):0.#} in), {bare:0.##} when no pass skips the ladder");
            }
        }
        total += n;
        offTotal += off;
        GD.Print($"ladder jump off: {field}: {n} segments ({ropes} rope), {rose} rose, {roofed} roofed, {n - rose - roofed} held"
            + $" (lowest rise {(n == 0 ? 0 : minRise):0.#}); {off} jumps back / aside, deepest {(off == 0 ? 0 : maxInto):0.##} into the ladder");
        if (n == 0 && !all) fails.Add($"{field}: no ladder");
    }
}
