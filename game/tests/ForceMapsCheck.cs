using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Movement;
using Vector3N = System.Numerics.Vector3;
using ZoneMotion = Ms2.Formats.World.SkillMotion;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check of a force zone on a real field with walls, ladders or ropes inside it: an npc of the field stands at its spawn
/// point and casts the skill whose motion pushes (PCBase::vfunc_68, pcbase.cpp:1763-1823). Two scenes:
/// - res://tests/force_map_push.tscn: field 2000029, npc 23000039's cast 50100855 pushes out at 300/s; its ropes and walls.
/// - res://tests/force_map_pull.tscn: field 2000041, the region skill 99999994 of npc 22000003 pulls in and down at 280/s; its
///   ladders and walls.
/// Every wall face the climb takes inside the zone is climbed upward with the zone and without it. The zone's part of the way is
/// the field's: along the face and down as <see cref="ForceZone"/> gives it for the places passed, nothing through the face, and
/// a push off the face ends the climb in a fall. A cube beside the face may stop the way along it, but at least
/// <see cref="Least"/> faces must take the whole. On every ladder and rope inside the zone the body goes the same way with and
/// without it (vfunc_19 places it, stateladder.cpp:559, statemanager.cpp:1278-1340).
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class ForceMapsCheck : Node3D
{
    [Export] public int FieldId;
    [Export] public int NpcId;
    [Export] public int SkillId;
    [Export] public int Motion;
    /// <summary>The zone is a region skill object the cast drops at the npc, not the cast's own motion.</summary>
    [Export] public bool Region;
    [Export] public int Least = 1;
    /// <summary>The least faces the zone pushes the pc off.</summary>
    [Export] public int LeastOff;

    const BindingFlags Own = BindingFlags.Instance | BindingFlags.NonPublic;
    const float Dt = 1f / 60, Room = 4;
    const int Frames = 12, OffFrames = 60;

    readonly List<string> fails = new();
    Player pc;
    Action<double> step;
    Func<bool> wallInFront;
    ForceZone.Source zone;
    HashSet<(int X, int Y, int Z)> cells;
    int frames;

    public override void _Ready()
    {
        ColliderGroups.Clear();
        var packs = PackSet.Shared(Settings.DataDir);
        MoveConfig.LoadConstants(packs);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var fd = FieldData.FindById(packs, FieldId);
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var (visual, anim, md, bodyDir) = Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, new NxController.FaceGrids());
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        pc.Cubes = CubeGrid.From(map);
        pc.Climbs = Climbables.From(map);
        foreach (var c in pc.Climbs.All) c.Usable = true;   // a field's trigger lets the ropes down
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = pc.Live = true;
        pc.CheckClimb = fd.CheckClimb;
        pc.BoundsMin = Vector3.One * -20000;
        pc.BoundsMax = Vector3.One * 20000;
        step = typeof(Player).GetMethod("Step", Own).CreateDelegate<Action<double>>(pc);
        wallInFront = typeof(Player).GetMethod("IsWallInFront", Own).CreateDelegate<Func<bool>>(pc);

        var skills = SkillTable.For(packs);
        ZoneMotion motion = Region ? skills.RegionMotion(SkillId, 1) : skills.Motion(SkillId, 1, Motion);
        var spawn = map.Entities.First(e => e.HasMixin("SpawnPointNPC")
            && (e.ModelName.StartsWith(NpcId + "_") || e.Raw.Sets.TryGetValue("NpcList", out var list) && list.Any(s => s.Item1 == NpcId.ToString())));
        zone = new ForceZone.Source(N(spawn.Position), motion.PushCylinder);
        cells = map.Entities.Where(e => e.HasMixin("MS2CubeProp")).Select(e => Cell(e.Position)).ToHashSet();
        GD.Print($"force map {FieldId}: npc {NpcId} at {zone.Centre}, {zone.Cylinder}");
    }

    static Vector3N N(Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);
    static (int, int, int) Cell(Vec3 v) => ((int)Math.Round(v.X / 150), (int)Math.Round(v.Y / 150), (int)Math.Round(v.Z / 150));
    static Vector3 ToGodot(Vector3N f) => new(f.X, f.Z, -f.Y);
    Vector3N Feet => new(pc.GlobalPosition.X, -pc.GlobalPosition.Z, pc.GlobalPosition.Y);

    Vector3N Push(Vector3N at) => ForceZone.Step(at, false, Dt, null, new[] { zone }, out var v, out _) ? v : Vector3N.Zero;

    void Steps(int n)
    {
        for (int i = 0; i < n; i++) { step(Dt); pc.Anim.Advance(Dt); }
    }

    void Put(Vector3N at, float yaw)
    {
        pc.ForceNpcs.Clear();
        pc.Input2 = Vector2.Zero;
        typeof(Player).GetMethod("Enter", Own, new[] { typeof(Player.MoveState) }).Invoke(pc, new object[] { Player.MoveState.Idle });
        pc.GlobalPosition = ToGodot(at);
        pc.ResetMotion();
        pc.SetRotZ(yaw);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (++frames != 5) return;
        SetPhysicsProcess(false);
        try { Walls(); Stacks(); }
        catch (Exception e) { fails.Add((e.InnerException ?? e).ToString()); }
        GD.Print($"force map {FieldId}: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails.Take(12)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>The way of the frames with the up key held, and the places passed; it ends with the state and, on a wall without a
    /// push off it (<paramref name="away"/>), where no wall is in front of the hands any more (MoveUp makes no move there, state.cpp:1505-1513).</summary>
    (List<Vector3N> At, Player.MoveState End) Go(bool withZone, Player.MoveState state, bool away = false)
    {
        pc.Input2 = new Vector2(0, 1);
        if (withZone) pc.ForceNpcs.Add(zone);
        var at = new List<Vector3N> { Feet };
        for (int i = 0; i < (away ? OffFrames : Frames) && pc.State == state && (away || state != Player.MoveState.Climb || wallInFront()); i++) { Steps(1); at.Add(Feet); }
        pc.ForceNpcs.Clear();
        pc.Input2 = Vector2.Zero;
        return (at, pc.State);
    }

    void Walls()
    {
        int whole = 0, stopped = 0, off = 0, refused = 0, short_ = 0, outside = 0;
        foreach (var (x, y, z) in cells.OrderBy(c => c))
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                if (!cells.Contains((x, y, z + 1)) || cells.Contains((x + dx, y + dy, z)) || cells.Contains((x + dx, y + dy, z + 1))) continue;
                var face = new Vector3N(dx, dy, 0);
                var feet = new Vector3N(x, y, z) * 150 + face * (75 + 28) + new Vector3N(0, 0, 10);
                if (Push(feet) == Vector3N.Zero) continue;
                bool Hang()
                {
                    Put(feet, Mathf.RadToDeg(Mathf.Atan2(-dx, dy)));
                    typeof(Player).GetField("wallHit", Own).SetValue(pc, true);
                    if (!(bool)typeof(Player).GetMethod("TryClimb", Own).Invoke(pc, null)) return false;
                    for (int i = 0; i < 120 && pc.MoveSubStateId != 0x56 && pc.State == Player.MoveState.Climb; i++) Steps(1);
                    return pc.State == Player.MoveState.Climb && pc.MoveSubStateId == 0x56;
                }
                if (!Hang()) { refused++; continue; }
                var plain = Go(false, Player.MoveState.Climb);
                // under something, or over the top within the frames: not a face to measure on
                if (plain.End != Player.MoveState.Climb || plain.At[^1].Z - plain.At[0].Z < 300 * Dt * (Frames - 1)) { short_++; continue; }
                if (!Hang()) { refused++; continue; }
                bool away = Vector3N.Dot(Push(Feet), face) > 0.1f;
                var with = Go(true, Player.MoveState.Climb, away);
                string where = $"the face {face} of the cube at {new Vector3N(x, y, z) * 150}";
                // the zone's push at the places passed, one a frame
                var push = Vector3N.Zero;
                foreach (var p in with.At.SkipLast(1)) push += Push(p);
                float outward = Vector3N.Dot(push, face);
                if (away)
                {
                    // a fall once the pc, 28 off the face, is past the 50 of the climb's ray; before that the wall may end beside it
                    bool past = outward > 50 - 28 - 1;
                    if (with.End == Player.MoveState.Fall && past) off++;
                    else if (with.End == Player.MoveState.Climb && outward < 30) outside++;
                    else fails.Add($"{where}: pushed {outward:0.#} off it the pc is in {with.End}");
                    continue;
                }
                if (with.End != Player.MoveState.Climb) { fails.Add($"{where}: the climb ended in {with.End}"); continue; }
                int last = with.At.Count - 1;   // at the end of the wall the frames are fewer
                if (last < 4) { outside++; continue; }
                var part = with.At[last] - with.At[0] - (plain.At[last] - plain.At[0]);
                var want = push - outward * face;
                float through = Vector3N.Dot(part, face);
                if (Math.Abs(through) > Room) fails.Add($"{where}: the zone moved the pc {through:0.#} through it");
                if ((part - want).Length() <= Room) { whole++; continue; }
                // stopped by something beside or under the face: less of the same way, and only where something stands
                var side = new Vector3N(-dy, dx, 0);
                float sideWant = Vector3N.Dot(want, side), sidePart = Vector3N.Dot(part, side);
                int s = Math.Sign(sideWant);
                bool beside = Enumerable.Range(0, 3).Any(k => cells.Contains((x + dx - dy * s, y + dy + dx * s, z + k)));
                if (beside && sidePart * s >= -Room && sidePart * s <= sideWant * s + Room) stopped++;
                else fails.Add($"{where}: the zone moved the pc {part:0.#}, not {want:0.#}");
            }
        GD.Print($"force map {FieldId}: walls: {whole} took the whole push, {stopped} stopped by a cube beside, {off} pushed off, {outside} left at the wall's end; {refused} not to climb, {short_} with no room above");
        if (off < LeastOff) fails.Add($"{off} faces lost the pc to the zone, not {LeastOff} or more");
        if (whole < Least) fails.Add($"{whole} faces took the zone's push, not {Least} or more");
    }

    /// <summary>The ladders and ropes: up with the zone and without it.</summary>
    void Stacks()
    {
        int same = 0, inZone = 0;
        foreach (var c in pc.Climbs.All)
        {
            var at = new Vector3N(c.Position.X, -c.Position.Z, c.Position.Y);
            if (Push(at) == Vector3N.Zero) continue;
            inZone++;
            var state = c.IsRope ? Player.MoveState.Rope : Player.MoveState.Ladder;
            bool Take()
            {
                for (int yaw = 0; yaw < 360; yaw += 90)
                {
                    var way = new Vector3N(Mathf.Sin(Mathf.DegToRad(yaw)), -Mathf.Cos(Mathf.DegToRad(yaw)), 0);
                    Put(at - way * 40 + new Vector3N(0, 0, 1), yaw);
                    if (!(bool)typeof(Player).GetMethod(c.IsRope ? "TryRope" : "TryLadder", Own).Invoke(pc, new object[] { 1 })) continue;
                    Steps(40);
                    if (pc.State == state) return true;
                }
                return false;
            }
            if (!Take()) continue;
            var plain = Go(false, state);
            if (Push(plain.At[0]) == Vector3N.Zero) continue;
            Take();
            var with = Go(true, state);
            var part = with.At[^1] - with.At[0] - (plain.At[^1] - plain.At[0]);
            if (with.End == plain.End && part.Length() < 0.1f) same++;
            else fails.Add($"{c.Name} at {at}: the zone moved the pc {part:0.#}, {plain.End} / {with.End}");
        }
        GD.Print($"force map {FieldId}: {inZone} ladders and ropes in the zone, {same} climbed the same with it");
        if (same == 0) fails.Add("no ladder or rope was climbed inside the zone");
    }
}
