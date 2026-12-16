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
/// colliders still stop it: a short jump is jumped again with every climbable's mesh out of the physics (the field's own
/// list, not the stack the jump skips), and when that one is short too, something else is in the way (a ceiling, a ledge or a wall
/// the held up key steers it under or along) and it is counted apart ("roofed"), not failed.
/// Trigger ladders (their colliders off until a trigger script turns them on) are taken as on, colliders too.
/// From each ladder's low rung the jump also leaves back (down key), aside (a side key), and toward the ladder (up and a side
/// key): every jump off a ladder skips the bodies of the ladder's stack in its up pass alone (NxController.IgnoreClimb), its
/// side and down passes meet them, so the back jump must not go into the ladder, and a jump aside or toward it (which rises now
/// where it stalled on the rung) does not go through the stack's meshes where the same jump with no pass skipping them did not.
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
    PackSet packs;
    ModelBuilder builder;
    Player pc;
    MethodInfo step, take, takeRope;
    string[] fields;   // xblocks
    bool all;
    int fieldIndex, wait, total, offTotal, built, missing;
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
        // "all": a field the index lists whose xblock the data does not have (some GMS2 ones) is counted, not failed
        catch (System.IO.FileNotFoundException e) when (all && world == null && e.Message.Contains(".xblock not in")) { missing++; }
        catch (Exception e) { fails.Add($"{fields[Math.Min(fieldIndex, fields.Length - 1)]}: {e.InnerException ?? e}"); }
        if (world != null) { RemoveChild(world); world.QueueFree(); world = null; }
        fieldIndex++;
    }

    void Finish()
    {
        SetProcess(false);
        foreach (var (m, c) in models) GD.Print($"ladder jump off: model {m}: {c} segments");
        GD.Print($"ladder jump off: {built} fields, {total} segments, {offTotal} jumps back / aside{(missing > 0 ? $"; {missing} listed fields with no xblock in the data" : "")}");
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
    /// The rise of the straight jump (the up key held) off <paramref name="l"/>'s low rung; NaN (listed) when it takes no
    /// hold or no jump starts.
    /// </summary>
    float Straight(string field, Climbables.Climb l)
    {
        if (Hold(field, l) is not Vector3 rung || !Jump(field, l, rung, new Vector2(0, 1))) return float.NaN;
        float peak = rung.Y;
        for (int i = 0; i < 400 && pc.State == Player.MoveState.Jump; i++)
        {
            Steps(1);
            peak = Mathf.Max(peak, pc.GlobalPosition.Y);
        }
        pc.Input2 = Vector2.Zero;
        return peak - rung.Y;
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
    /// carries the feet; NaN (listed) when no jump started. <paramref name="crossed"/>: the capsule's centre went through a
    /// face of the ladder stack's meshes (its path from frame to frame met one of <paramref name="stack"/>).</summary>
    float Into(string field, Climbables.Climb l, Vector2 keys, Vector3 face, Rid[] stack, out bool crossed)
    {
        crossed = false;
        if (Hold(field, l) is not Vector3 rung || !Jump(field, l, rung, keys)) return float.NaN;
        float into = 0;
        var mid = Vector3.Up * (MoveConfig.Height / 2);
        var space = GetWorld3D().DirectSpaceState;
        for (int i = 0; i < 400 && pc.State == Player.MoveState.Jump; i++)
        {
            var from = pc.GlobalPosition + mid;
            Steps(1);
            var d = pc.GlobalPosition - rung;
            into = Mathf.Max(into, d.X * face.X + d.Z * face.Z);
            if (!crossed && stack != null) crossed = Meets(space, from, pc.GlobalPosition + mid, stack);
        }
        pc.Input2 = Vector2.Zero;
        return into;
    }

    /// <summary>True when the segment <paramref name="from"/>-<paramref name="to"/> meets an upright face (a side of the ladder, not
    /// a segment's bottom or top, which the up pass rises through) of one of <paramref name="bodies"/>, whatever else lies on it
    /// (the other bodies and faces it meets first are excluded or passed and the ray cast again).</summary>
    static bool Meets(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 to, Rid[] bodies)
    {
        if (from.IsEqualApprox(to)) return false;
        var q = PhysicsRayQueryParameters3D.Create(from, to);
        q.HitBackFaces = true;
        var skip = new Godot.Collections.Array<Rid>();
        for (int k = 0; k < 8; k++)
        {
            var hit = space.IntersectRay(q);
            if (hit.Count == 0) return false;
            var rid = (Rid)hit["rid"];
            var at = (Vector3)hit["position"];
            if (Array.IndexOf(bodies, rid) < 0) { skip.Add(rid); q.Exclude = skip; continue; }
            if (Mathf.Abs(((Vector3)hit["normal"]).Y) < 0.5f) return true;
            // a flat face of the stack: on past it
            var dir = (to - from).Normalized();
            if ((to - at).Dot(dir) <= 0.01f) return false;
            q.From = at + dir * 0.01f;
        }
        return false;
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
        // every climbable mesh of the field, for the jump that skips them all (a short jump's cause, below)
        var allClimb = new List<Rid>();
        foreach (var c in climbs.All)
            if (c.Body.IsValid && !allClimb.Contains(c.Body)) allClimb.Add(c.Body);
        var layers = allClimb.ConvertAll(PhysicsServer3D.BodyGetCollisionLayer);
        int n = 0, roofed = 0, rose = 0, ropes = 0, off = 0;
        float minRise = float.MaxValue, maxInto = float.MinValue;
        foreach (var l in climbs.All)
        {
            n++;
            if (l.IsRope) ropes++;
            var model = $"{(l.IsRope ? "rope" : "ladder")} {l.Entity.ModelName}";
            models[model] = models.GetValueOrDefault(model) + 1;
            float rise = Straight(field, l);
            if (float.IsNaN(rise)) continue;
            minRise = Mathf.Min(minRise, rise);
            if (rise >= FullRise - 0.5f) rose++;
            else
            {
                // short: the same jump again with every climbable's mesh out of the physics (their bodies on no layer: the
                // field's own list, not the stack the jump skips, nor the player's skip). Still short: something else is in
                // the way (a ceiling, a ledge or a wall the held up key steers it under or along), counted as roofed. Full: a
                // climbable's mesh stopped it, which the jump off a ladder's stack does not meet
                foreach (var b in allClimb) PhysicsServer3D.BodySetCollisionLayer(b, 0);
                float noClimb = Straight(field, l);
                for (int i = 0; i < allClimb.Count; i++) PhysicsServer3D.BodySetCollisionLayer(allClimb[i], layers[i]);
                if (!(noClimb >= FullRise - 0.5f)) roofed++;
                else fails.Add($"{field} {l.Name}: the jump off its low rung rose {rise:0.##}, want {FullRise}; {noClimb:0.##} with no climbable's mesh in the physics");
            }
            if (l.IsRope) continue;
            // the other jumps' side and down passes meet the ladders' meshes as before: only the up pass skips the stack's
            // bodies, so a jump back does not go into the ladder and one aside or toward it does not go through it. The camera
            // looks along the facing: the up key goes toward the ladder
            var face = Climbables.Direction(l.YawDeg + 180f);
            pc.CameraYaw = Mathf.Atan2(-face.X, -face.Z);
            foreach (var keys in OffKeys)
            {
                // with the stack's bodies known (the jump's up pass skips them), then without (no pass skips them)
                var stack = l.StackBodies;
                float with = Into(field, l, keys, face, stack, out bool crossed), bare = with;
                if (float.IsNaN(with)) continue;
                bool crossedBare = crossed;
                if (stack != null)
                {
                    l.StackBodies = null;
                    bare = Into(field, l, keys, face, stack, out crossedBare);
                    l.StackBodies = stack;
                }
                off++;
                maxInto = Mathf.Max(maxInto, with);
                // straight back: away from the ladder
                if (keys == new Vector2(0, -1) && with > IntoLimit)
                    fails.Add($"{field} {l.Name}: the jump off its low rung with keys {keys} went {with:0.##} into the ladder");
                // aside or up and aside: the jump now rises where it stalled on the rung, so it may go further (around the
                // ladder, onto it again), but not through the stack's meshes where the jump with no pass skipping them did not
                if (crossed && !crossedBare)
                    fails.Add($"{field} {l.Name}: the jump off its low rung with keys {keys} went through the ladder's meshes ({with:0.##} in, its plane {Mathf.Abs(l.Extrude):0.#}), {bare:0.##} with no pass skipping them and not through");
            }
        }
        total += n;
        offTotal += off;
        GD.Print($"ladder jump off: {field}: {n} segments ({ropes} rope), {rose} rose, {roofed} roofed, {n - rose - roofed} held"
            + $" (lowest rise {(n == 0 ? 0 : minRise):0.#}); {off} jumps back / aside, deepest {(off == 0 ? 0 : maxInto):0.##} into the ladder");
        if (n == 0 && !all) fails.Add($"{field}: no ladder");
    }
}
