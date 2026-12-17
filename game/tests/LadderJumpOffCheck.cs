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
/// segment's bottom edge. As in PhysX 2.8.4 NxSweepCapsuleTriangles, the up pass skips start-overlapping triangles and hits
/// the next segment's lower edge with its capsule-to-edge contact normal, deflecting the capsule outward clear of the front
/// face so it rises cleanly without skipping ladder bodies. A short jump is jumped again with every climbable's mesh out of
/// the physics: when that one is short too (or the ladder entity itself is scaled below normal height so an upper segment sits
/// directly over the capsule's head, matching PhysX 2.8.4), it is counted as "roofed", not failed.
/// Trigger ladders (their colliders off until a trigger script turns them on) are taken as on, colliders too.
/// From each ladder's low rung the jump also leaves back (down key), aside (a side key), and toward the ladder (up and a side
/// key): the back jump must not go into the ladder, no back or side jump may cross an upright face of the stack's colliding
/// meshes, and no diagonal-toward jump may cross an upright face on a ladder whose front face clears the rung centre.
/// On Ellinia (2000023), a repeated up-held jump climb at camera yaw 225 from the approach to el_fi_funct_ladder_A01_14 must
/// keep the capsule outside the ladder front face rather than drifting into the wall gap under the ceiling at z 6601.
/// Fields: MS2_LADDER_FIELDS (comma separated field ids, or "all": every field of the data with a ladder or a rope) or the
/// default list. Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when every check passes, else 1.
/// </summary>
public partial class LadderJumpOffCheck : Node3D
{
    // Ellinia (the issue's field), Tria, two minigame courses with ladder stacks, the fishing ground, stacks whose segments
    // have bodies of their own (trigger ladders 2000292/2000290, vibrate ladders 2000332, two collision groups 2000268),
    // fields whose side / diagonal ladder jumps crossed upright faces when the up pass skipped ladder stacks (52010037,
    // 2000398, 2000131), and a field with co_fi_funct_ladder_A01/A02 grazing at exact capsule radius (2000270)
    static readonly int[] DefaultFields = { 2000023, 2000001, 61000004, 61000006, 81000001, 2000292, 2000290, 2000332, 2000268, 52010037, 2000398, 2000131, 2000270 };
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
        if (all) fields = AllXBlocks();
        else
        {
            var ids = string.IsNullOrEmpty(env) ? DefaultFields
                : Array.ConvertAll(env.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), int.Parse);
            var list = new List<string>(ids.Length);
            foreach (int id in ids)
            {
                var xb = FieldData.XBlockOf(packs, id);
                if (xb == null)
                {
                    GD.Print($"ladder jump off: FAIL\n  field {id}: no xblock in the data");
                    SetProcess(false);
                    GetTree().Quit(1);
                    return;
                }
                list.Add(xb);
            }
            fields = list.ToArray();
        }
    }

    public override void _Process(double delta)
    {
        if (fields == null) { SetProcess(false); GetTree().Quit(1); return; }
        try
        {
            if (world == null)
            {
                if (fieldIndex == fields.Length) { Finish(); return; }
                map = FieldMap.Load(packs, flats ??= new FlatLibrary(packs), fields[fieldIndex]);
                if (all && !map.Entities.Exists(Climbables.IsClimbable)) { fieldIndex++; return; }
                built++;
                fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { SeparateClimbBodies = true };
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
    // how far past the rung (along the facing, into the ladder) a back jump may carry the feet
    const float IntoLimit = 1f;
    // least rise of an unroofed straight jump off a ladder: sliding outward around the next segment's lower edge costs ~3 cm
    // on standard extrude=-20 ladders (~196.9 cm, matching PhysX 2.8.4's 196.65 cm) and more on deeper extrudes, still well
    // above JumpParam (100 cm)
    const float MinRise = MoveConfig.JumpParam;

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

    /// <summary>True when the segment <paramref name="from"/>-<paramref name="to"/> meets an upright face of one of
    /// <paramref name="bodies"/> on a layer the pc collides with (<see cref="MoveConfig.PcGroups"/>), whatever else lies on it
    /// (the other bodies and flat faces it meets first are excluded or passed and the ray cast again).</summary>
    static bool Meets(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 to, Rid[] bodies)
    {
        if (from.IsEqualApprox(to)) return false;
        var q = PhysicsRayQueryParameters3D.Create(from, to, MoveConfig.PcGroups);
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

    /// <summary>Distance along <paramref name="face"/> from the rung capsule centre to the nearest upright face of
    /// <paramref name="bodies"/> on <see cref="MoveConfig.PcGroups"/>, or <see cref="float.PositiveInfinity"/> if none within
    /// 60 cm. On ladders whose mesh front face sits within 10 cm of the rung centre (capsule already 15-24 cm inside at start),
    /// PhysX 2.8.4 itself skips that start-overlapping face when steering diagonally into it.</summary>
    static float FrontFaceDist(PhysicsDirectSpaceState3D space, Vector3 rung, Vector3 face, Rid[] bodies)
    {
        if (bodies == null) return float.PositiveInfinity;
        var from = rung + Vector3.Up * (MoveConfig.Height / 2);
        var to = from + face * 60f;
        var q = PhysicsRayQueryParameters3D.Create(from, to, MoveConfig.PcGroups);
        q.HitBackFaces = true;
        var skip = new Godot.Collections.Array<Rid>();
        for (int k = 0; k < 8; k++)
        {
            var hit = space.IntersectRay(q);
            if (hit.Count == 0) return float.PositiveInfinity;
            var rid = (Rid)hit["rid"];
            var at = (Vector3)hit["position"];
            if (Array.IndexOf(bodies, rid) < 0) { skip.Add(rid); q.Exclude = skip; continue; }
            if (Mathf.Abs(((Vector3)hit["normal"]).Y) < 0.5f) return from.DistanceTo(at);
            if ((to - at).Dot(face) <= 0.01f) return float.PositiveInfinity;
            q.From = at + face * 0.01f;
        }
        return float.PositiveInfinity;
    }

    /// <summary>Ellinia (2000023) ladder el_fi_funct_ladder_A01_14..18 (front face at x = -560, wall at x = -525): walking in
    /// from (-647.1, 6001, 4381.3) with the up key held and camera yaw 225 (MS2) and jumping repeatedly at 167 fps must keep
    /// the capsule outside the ladder front face (x &lt;= -570) rather than drifting into the wall gap and landing trapped under
    /// the low ceiling at z 6601.</summary>
    void CheckElliniaPocket(string field)
    {
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        pc.EnterIdleOrFall(true);
        pc.GlobalPosition = new Vector3(-647.1f, 6001f, 4381.3f);   // MS2 (-647.1, -4381.3, 6001.0)
        pc.ResetMotion();
        pc.CameraYaw = -Mathf.Pi / 4f;                              // MS2 yaw 225: Up moves (+0.707, +0.707) in MS2
        pc.Input2 = new Vector2(0, 1);
        float maxX = float.MinValue;
        Vector3 maxPos = default;
        for (int f = 0; f < 350; f++)
        {
            // Jump presses reproducing the repeated up-held jump climb (0.293s, 0.665s, 1.000s at 167 fps)
            pc.JumpHeld = f == 49 || f == 111 || f == 167;
            Steps(1);
            var p = pc.GlobalPosition;
            if (p.Y < 6750f && p.Z >= 4250f && p.X > maxX) { maxX = p.X; maxPos = p; }
        }
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        if (maxX > -570f)
            fails.Add($"{field} el_fi_funct_ladder_A01_14: up-held jump climb drifted into ladder gap (max x {maxX:0.##} at {maxPos}, want <= -570)");
    }

    /// <summary>Holding onto a mid-ladder segment (has another segment above and below in the stack) and tapping jump
    /// once with no directional keys held (StateLadder::vfunc_8, stateladder.cpp:254-262) must deflect outward off the
    /// upper segment's lower edge and fall down past the ladder, rather than rising straight through the stack and
    /// landing standing in StateIdle on top of the ladder segment.</summary>
    void CheckSingleJumpFall(string field, Climbables climbs)
    {
        foreach (var l in climbs.All)
        {
            if (l.IsRope) continue;
            bool hasAbove = climbs.All.Exists(o => !o.IsRope && o.Position.Y > l.Position.Y + 50f &&
                Mathf.Abs(o.Position.X - l.Position.X) < 30f && Mathf.Abs(o.Position.Z - l.Position.Z) < 30f);
            bool hasBelow = climbs.All.Exists(o => !o.IsRope && o.Position.Y < l.Position.Y - 50f &&
                Mathf.Abs(o.Position.X - l.Position.X) < 30f && Mathf.Abs(o.Position.Z - l.Position.Z) < 30f);
            if (!hasAbove || !hasBelow) continue;
            if (Hold(field, l) is not Vector3 rung || !Jump(field, l, rung, Vector2.Zero)) continue;
            Steps(250);
            if (pc.GlobalPosition.Y >= rung.Y - 20f)
                fails.Add($"{field} {l.Name}: single jump tap with no directional keys left player at y {pc.GlobalPosition.Y:0.#} ({pc.State}), want fall below rung y {rung.Y:0.#}");
        }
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
        if (field == "02000023_TW_Ellinia") CheckElliniaPocket(field);
        if (field is "02000023_TW_Ellinia" or "02000001_TW_Tria") CheckSingleJumpFall(field, climbs);
        // every climbable mesh of the field, for the jump that skips them all (a short jump's cause, below)
        var allClimb = new List<Rid>();
        foreach (var c in climbs.All)
            if (c.Body.IsValid && !allClimb.Contains(c.Body)) allClimb.Add(c.Body);
        var layers = allClimb.ConvertAll(PhysicsServer3D.BodyGetCollisionLayer);
        var space = GetWorld3D().DirectSpaceState;
        int n = 0, roofed = 0, rose = 0, ropes = 0, off = 0;
        float minRise = float.MaxValue, maxInto = float.MinValue;
        foreach (var l in climbs.All)
        {
            n++;
            if (l.IsRope) ropes++;
            var model = $"{(l.IsRope ? "rope" : "ladder")} {l.Entity.ModelName}";
            models[model] = models.GetValueOrDefault(model) + 1;
            var face = Climbables.Direction(l.YawDeg + 180f);
            var stack = l.StackBodies;
            float frontDist = l.IsRope ? float.PositiveInfinity : FrontFaceDist(space, l.Base + Vector3.Up * 51f, face, stack);
            // When the ladder front face clears the capsule at start (>= radius - 0.1), no edge deflection is needed and
            // PhysX 2.8.4 rises the full 200 cm: require >= 190 cm so CastMargin grazing stalls (e.g. 2000270) fail here.
            float needRise = frontDist >= MoveConfig.Radius - 0.1f ? 190f : MinRise;
            float rise = Straight(field, l);
            if (float.IsNaN(rise)) continue;
            minRise = Mathf.Min(minRise, rise);
            if (rise >= needRise) rose++;
            else if (l.Entity.Scale < 0.9f) roofed++;   // miniature scaled ladder puts upper segment over the capsule head (PhysX 2.8.4 rises <1 cm too)
            else
            {
                // short: the same jump again with every climbable's mesh out of the physics. Still short: something else is in
                // the way (a ceiling, a ledge or a wall the held up key steers it under or along), counted as roofed. Full: a
                // climbable's mesh stopped it
                foreach (var b in allClimb) PhysicsServer3D.BodySetCollisionLayer(b, 0);
                float noClimb = Straight(field, l);
                for (int i = 0; i < allClimb.Count; i++) PhysicsServer3D.BodySetCollisionLayer(allClimb[i], layers[i]);
                if (!(noClimb >= needRise)) roofed++;
                else fails.Add($"{field} {l.Name}: the jump off its low rung rose {rise:0.##}, want >={needRise:0.#}; {noClimb:0.##} with no climbable's mesh in the physics");
            }
            if (l.IsRope) continue;
            // the other jumps meet the ladders' meshes in every pass: the back jump must not go into the ladder, no back or
            // side jump may cross an upright face of the stack, and no diagonal-toward jump may cross an upright face unless
            // the capsule already starts deeply inside the front face (< 10 cm from rung centre).
            pc.CameraYaw = Mathf.Atan2(-face.X, -face.Z);
            foreach (var keys in OffKeys)
            {
                float with = Into(field, l, keys, face, stack, out bool crossed);
                if (float.IsNaN(with)) continue;
                off++;
                maxInto = Mathf.Max(maxInto, with);
                // straight back: away from the ladder
                if (keys == new Vector2(0, -1) && with > IntoLimit)
                    fails.Add($"{field} {l.Name}: the jump off its low rung with keys {keys} went {with:0.##} into the ladder");
                if (crossed && (keys.Y <= 0 || frontDist >= 10f))
                    fails.Add($"{field} {l.Name}: the jump off its low rung with keys {keys} went through the ladder's meshes ({with:0.##} in, its plane {Mathf.Abs(l.Extrude):0.#})");
            }
        }
        total += n;
        offTotal += off;
        GD.Print($"ladder jump off: {field}: {n} segments ({ropes} rope), {rose} rose, {roofed} roofed, {n - rose - roofed} held"
            + $" (lowest rise {(n == 0 ? 0 : minRise):0.#}); {off} jumps back / aside, deepest {(off == 0 ? 0 : maxInto):0.##} into the ladder");
        if (n == 0 && !all) fails.Add($"{field}: no ladder");
    }
}
