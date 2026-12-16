using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/ladder_jump_off.tscn) of the jump off a ladder on real fields (GitHub issue #158: walking into a
/// ladder and mashing the keys left the pc on the spot, unable to jump). On each field every ladder segment is taken from its
/// base (the low rung, FUN_1417d9880: 51 above the base) and, with the up key held, the jump key is pressed. StateLadder::vfunc_8
/// (stateladder.cpp:253-262) clears the jump's direction when only up is down: the jump goes straight up from the rung, with the
/// capsule 5 into its own ladder's NIF mesh and its top 4 under the next segment's bottom face. The jump must rise at least
/// JumpParam (half its height) before the held up key takes the ladder again (StateJump::FUN_1417d6620); the field's other
/// colliders still stop it, so a segment with a ceiling within that rise is counted apart ("roofed") and not failed.
/// Fields: MS2_LADDER_FIELDS (comma separated field ids) or the default list. Needs MS2_DATA and MS2_NIFXML (or local.cfg).
/// Quits with 0 when every jump rises, else 1.
/// </summary>
public partial class LadderJumpOffCheck : Node3D
{
    // Ellinia (the issue's field), Tria, two minigame courses with ladder stacks, and the fishing ground
    static readonly int[] DefaultFields = { 2000023, 2000001, 61000004, 61000006, 81000001 };
    const float Dt = 1f / 167;   // the issue's frame rate

    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    readonly RayQuery ray = RayQuery.CastRay(0x201);
    PackSet packs;
    ModelBuilder builder;
    Player pc;
    MethodInfo step, take, takeRope;
    int[] fields;
    int fieldIndex, wait, total;
    Node3D world;
    FieldMap map;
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
                map = FieldMap.Load(packs, new FlatLibrary(packs), FieldData.XBlockOf(packs, fields[fieldIndex]));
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
        GD.Print($"ladder jump off: {fields.Length} fields, {total} segments");
        GD.Print($"ladder jump off: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Steps(int n)
    {
        for (int i = 0; i < n; i++) { step.Invoke(pc, new object[] { (double)Dt }); pc.Anim.Advance(Dt); }
    }

    /// <summary>A collider other than a ladder's within <paramref name="rise"/> above the capsule's top at the feet.</summary>
    bool Roofed(Vector3 feet, float rise, Rid climbBody)
    {
        float top = feet.Y + MoveConfig.Height + 1;
        const float r = MoveConfig.Radius;
        foreach (var (dx, dz) in new[] { (0f, 0f), (-r, 0f), (r, 0f), (0f, -r), (0f, r) })
        {
            var from = new Vector3(feet.X + dx, top, feet.Z + dz);
            using var hit = GetWorld3D().DirectSpaceState.IntersectRay(ray.Set(from, from + new Vector3(0, rise, 0), pc.GetRid()));
            if (hit.Count > 0 && (Rid)hit[PhysicsKeys.Rid] != climbBody) return true;
        }
        return false;
    }

    void Jumps(int field)
    {
        var climbs = Climbables.From(map, fb.ClimbBodies);
        // trigger ladders start off until a trigger script turns them on (TriggerObjectRope): taken here as if on
        foreach (var c in climbs.All) c.Usable = true;
        pc.Climbs = climbs;
        int n = 0, roofed = 0, rose = 0, ropes = 0;
        foreach (var l in climbs.All)
        {
            n++;
            if (l.IsRope) ropes++;
            pc.Input2 = Vector2.Zero;
            pc.JumpHeld = false;
            pc.EnterIdleOrFall(true);
            pc.GlobalPosition = l.Base;
            pc.ResetMotion();
            if (!(bool)(l.IsRope ? takeRope : take).Invoke(pc, new object[] { 1 })) { fails.Add($"{field} {l.Name}: no hold from its base {l.Base}"); continue; }
            Steps(40);
            if (pc.State != (l.IsRope ? Player.MoveState.Rope : Player.MoveState.Ladder)) { fails.Add($"{field} {l.Name}: let go before the jump ({pc.State})"); continue; }
            var rung = pc.GlobalPosition;
            pc.Input2 = new Vector2(0, 1);
            pc.JumpHeld = true;
            Steps(1);
            pc.JumpHeld = false;
            if (pc.State != Player.MoveState.Jump) { fails.Add($"{field} {l.Name}: no jump off from {rung} ({pc.State})"); continue; }
            float peak = rung.Y;
            for (int i = 0; i < 400 && pc.State == Player.MoveState.Jump; i++)
            {
                Steps(1);
                peak = Mathf.Max(peak, pc.GlobalPosition.Y);
            }
            pc.Input2 = Vector2.Zero;
            if (peak - rung.Y >= MoveConfig.JumpParam) { rose++; continue; }
            if (Roofed(rung, MoveConfig.JumpParam, l.Body)) { roofed++; continue; }
            fails.Add($"{field} {l.Name}: the jump off the rung at {World.FieldPortals.ToMs2(rung)} rose {peak - rung.Y:0.##}, want at least {MoveConfig.JumpParam}");
        }
        total += n;
        GD.Print($"ladder jump off: {field}: {n} segments ({ropes} rope), {rose} rose, {roofed} roofed, {n - rose - roofed} held");
        if (n == 0) fails.Add($"{field}: no ladder");
    }
}
