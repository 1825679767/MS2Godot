using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2Godot.Movement;
using Ms2Godot.Net;
using Ms2Godot.World;
using V3 = System.Numerics.Vector3;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/actor_pick.tscn, game data) of the hit effect's point on the hit actor's drawn model
/// (GameObject::vfunc_38 through FUN_14145e1a0, <see cref="ActorPick"/>), through RemoteLayer's own object find and trace as
/// a damage record (mode 1) runs them, one case per kind:
/// - the own player's skill on an npc: Black Bean (23000101) and Blue Rook (23000400), baked;
/// - an npc's skill on the own player;
/// - the own player's skill on another player (worn starter items, baked body), and on a pet (61000001);
/// - the own player's skill on a mounted player: the rider's model is picked, never its mount's (a separate object).
/// Each case runs the record twice: without the trace (the code before it: the point stays at the target's position plus
/// the extent height, inside the body) and with it. The point must move back along the record's direction onto the
/// model (records taken, moved more than 1 toward the attacker, within 1000 of the target across). A direction that misses
/// leaves the point. Then the bench: 0 B per pick and per record with the trace, the pick data made once (no new data on
/// repeat hits), the ns per pick per kind, and the frame ms of 600 frames with 20 records a frame on the bosses and a crowd
/// of 20 other players, without and with the trace. Quits with 0 when all hold, else 1.
/// </summary>
public partial class ActorPickCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const int Self = 1, BlackBean = 101, BlueRook = 102, Pet = 103, Remote = 104, Rider = 105, CrowdBase = 200, Crowd = 20;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    readonly NxController.FaceGrids faceGrids = new();
    RemoteLayer layer;
    PackSet packs;
    ModelBuilder builder;
    Player pc;
    string dir;
    DamageHitFind find;
    DamageHitTrace trace;
    Action fill;
    SkillAttackDamage attack;
    int skill;
    readonly List<DamageHitEffect> into = new();
    readonly HitEffectThrottle throttle = new();
    uint nowMs = 1000;

    public override void _Ready()
    {
        try { SetUp(); }
        catch (Exception ex) { fails.Add($"set up: {ex.GetType().Name}: {ex.Message}"); Done("no run"); return; }
        _ = Guarded();
    }

    async System.Threading.Tasks.Task Guarded()
    {
        try { await Run(); }
        catch (Exception ex) { fails.Add($"run: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); Done("run threw"); }
    }

    void SetUp()
    {
        dir = Path.Combine(OS.GetUserDataDir(), "checks", $"actor-pick-{System.Environment.ProcessId}");
        Directory.CreateDirectory(dir);
        NpcBakes.StoreDir = dir;
        NpcBakes.Blocking = true;
        // the checks compare full picks: no budget (FrameBench and BudgetBox set it)
        ActorPick.FrameBudgetMs = double.PositiveInfinity;
        Settings.BakedNpcAnimation = true;
        Settings.BakedRemoteAnimation = true;
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        var floor = new StaticBody3D { CollisionLayer = 1, Position = new Vector3(0, -50, 0) };
        floor.SetMeta(FieldBuilder.GroupMeta, 0);
        var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(8000, 100, 8000) } };
        FieldBuilder.TagGround(cs, "stone");
        floor.AddChild(cs);
        field.AddChild(floor);
        layer = new RemoteLayer(field, builder, 1) { ItemExists = _ => true };
        layer.Tracker.Entered(Self);
        layer.Numbered = (_, _, _) => { };
        var (visual, anim, _, _) = Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        layer.OwnPosition = () => V3.Zero;
        find = (DamageHitFind)Delegate.CreateDelegate(typeof(DamageHitFind), layer, typeof(RemoteLayer).GetMethod("FindHitObject", Private));
        var traceMethod = typeof(RemoteLayer).GetMethod("TraceHitObject", Private);
        Check(traceMethod != null, "the layer has no model trace (RemoteLayer.TraceHitObject)");
        if (traceMethod != null) trace = (DamageHitTrace)Delegate.CreateDelegate(typeof(DamageHitTrace), layer, traceMethod);
        var fillMethod = typeof(RemoteLayer).GetMethod("FillMagicObjects", Private);
        fill = () => fillMethod.Invoke(layer, null);
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    FieldAddUser User(int id, V3 at)
    {
        var (items, _) = Look.StarterLook.Build(packs, 1, 10, new Dictionary<string, int>(), 0);
        for (int i = 0; i < items.Count; i++) if (items[i].Uid == 0) items[i].Uid = id * 100 + i;
        var u = new FieldAddUser { ObjectId = id, Position = at, User = new UserBlock { Name = "r" + id, CharacterId = 1000 + id, Gender = 1, Job = 10 } };
        u.Stats[0].Health = 100; u.Stats[2].Health = 100;
        u.Equips.AddRange(items);
        return u;
    }

    void AddNpc(int obj, int npcId, V3 at)
    {
        var n = new FieldAddNpc { ObjectId = obj, NpcId = npcId, Position = at };
        n.Stats[0] = (1000, 0); n.Stats[1] = (1000, 0); n.Stats[2] = (1000, 0);
        layer.Tracker.Events.Enqueue(new NpcAddedEvent(0, n));
    }

    static Skeleton3D SkeletonUnder(Node n)
    {
        for (int i = 0; i < n.GetChildCount(); i++)
        {
            var c = n.GetChild(i);
            if (c is Skeleton3D sk) return sk;
            if (SkeletonUnder(c) is { } s) return s;
        }
        return null;
    }

    Node3D NodeOf(int id) => id == Self ? pc : layer.NodeOf(id);
    bool Baked(int id) => BakedPlayer.Of(SkeletonUnder(NodeOf(id) ?? this)) != null;

    /// <summary>One mode 1 record from <paramref name="owner"/> on <paramref name="target"/>: the effectHit's point, or null.</summary>
    V3? Record(int owner, int target, bool traced)
    {
        var d = new SkillDamage { Mode = 1, OwnerId = owner, SkillId = skill, Level = 1, Motion = 0, AttackPoint = 0 };
        d.Targets.Add(new HitTarget(target, new[] { new Hit(0, 10) }, default, default));
        fill();
        into.Clear();
        nowMs += 1000;
        DamageHitEffects.Records(d, attack, false, 3, 0f, find, throttle, nowMs, () => 16383, into, default, null, traced ? trace : null);
        foreach (var fx in into) if (fx.ActorId == 0) return fx.At;
        return null;
    }

    readonly List<string> lines = new();

    void Case(string kind, int owner, int target, Node3D notOn = null)
    {
        var node = NodeOf(target);
        if (node == null) { fails.Add($"{kind}: target {target} has no node"); return; }
        var before = Record(owner, target, false);
        var after = Record(owner, target, true);
        int records = ActorPick.LastRecords, meshes = ActorPick.LastMeshes;
        if (before is not V3 p0 || after is not V3 p1) { fails.Add($"{kind}: no effect point (skill {skill})"); return; }
        find(owner, out var o);
        find(target, out var t);
        var aim = DamageHitEffects.AimDirection(t, true, o, 3, 0f, V3.Zero);
        aim = V3.Normalize(aim);
        // a fixed big monster's point is the packet's (here the attacker's) raised, picked from there forward (range 0), else 100
        // ahead; any other's is the body's center height, picked from 2000 back: the record nearest it, on the near side
        float s, off;
        if (t.FixedBig)
        {
            var from = p0 - aim * 100f;
            var ahead = p1 - from;
            s = V3.Dot(ahead, aim);
            off = (ahead - aim * s).Length();
        }
        else
        {
            var moved = p0 - p1;
            s = V3.Dot(moved, aim);
            off = (moved - aim * s).Length();
        }
        var across = new V3(p1.X - t.Position.X, p1.Y - t.Position.Y, 0).Length();
        bool onModel = records > 0 && s > 0.01f && off < 0.5f && across < 1000f;
        lines.Add($"{kind}: target {target}{(t.FixedBig ? " (fixed big)" : "")} baked {Baked(target)}, {meshes} mesh(es) {records} record(s); "
            + $"before {p0} after {p1}, {s:F1} {(t.FixedBig ? "ahead of the packet point" : "back along the aim")}, {across:F0} across");
        Check(onModel, $"{kind}: the point did not land on the model: records {records}, along {s:F2}, off the line {off:F2}, across {across:F0} ({p0} -> {p1})");
        // without the trace (the code before) the record's point stays the aimed one, off the model
        Check(V3.Distance(p0, p1) > 0.01f, $"{kind}: before and after agree ({p0}): the record did not use the pick");
        if (notOn != null)
        {
            var onOther = ActorPick.Trace(notOn, aim, p0, 2000f);
            Check(ActorPick.LastRecords == 0 || V3.Distance(onOther, p1) > 1f, $"{kind}: the point {p1} is on the mount's model");
            lines.Add($"{kind}: the mount's own pick {(ActorPick.LastRecords == 0 ? "none" : onOther.ToString())}");
        }
        // a direction past the model leaves the point
        var side = V3.Normalize(new V3(-aim.Y, aim.X, 0)) * 3000f;
        var miss = ActorPick.Trace(node, aim, p0 + side, 2000f);
        Check(miss == p0 + side, $"{kind}: a pick 3000 aside gave {miss}, not its point");
    }

    /// <summary>A target whose body is mostly not at the client's aim height (min of the two extents' heights over its
    /// position): where the client's pick misses the point stays the aimed one, as without the trace (a limb swinging through
    /// the aim at that clip time is a hit back along the aim); a pick at <paramref name="bodyHeight"/> over its position,
    /// along the same aim, lands on the model.</summary>
    void CaseUnder(string kind, int owner, int target, float bodyHeight)
    {
        var node = NodeOf(target);
        if (node == null) { fails.Add($"{kind}: target {target} has no node"); return; }
        var before = Record(owner, target, false);
        var after = Record(owner, target, true);
        int records = ActorPick.LastRecords;
        if (before is not V3 p0 || after is not V3 p1) { fails.Add($"{kind}: no effect point (skill {skill})"); return; }
        find(owner, out var o);
        find(target, out var t);
        var aim = V3.Normalize(DamageHitEffects.AimDirection(t, true, o, 3, 0f, V3.Zero));
        float moved = V3.Dot(p0 - p1, aim);
        Check(records == 0 ? p1 == p0 : moved > 0.01f && (p0 - p1 - aim * moved).Length() < 0.5f,
            $"{kind}: the aim at height {p0.Z - t.Position.Z:F0}: {records} record(s), {p0} -> {p1}");
        var at = new V3(p0.X, p0.Y, t.Position.Z + bodyHeight);
        var hit = ActorPick.Trace(node, aim, at, 2000f);
        int bodyRecords = ActorPick.LastRecords;
        float back = V3.Dot(at - hit, aim);
        Check(bodyRecords > 0 && back > 0.01f, $"{kind}: a pick at height {bodyHeight} gave {bodyRecords} record(s), {back:F2} back");
        lines.Add($"{kind}: target {target}, the client's aim at height {p0.Z - t.Position.Z:F0}: "
            + (records == 0 ? $"misses the model, point kept {p1}; " : $"{records} record(s) (a limb at this clip time), {moved:F1} back; ")
            + $"at height {bodyHeight} {bodyRecords} record(s), {back:F1} back along the aim");
    }

    async System.Threading.Tasks.Task Run()
    {
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        foreach (uint id in tables.SkillDamage.SkillIds)
        {
            var a = tables.SkillDamage.Get((int)id, 1, 0, 0);
            if (a?.HasDamage == true && a.EffectHit.Length != 0) { skill = (int)id; attack = a; break; }
        }
        if (attack == null) { Done("no skill with an effectHit"); return; }
        var npcTable = new Ms2.Formats.World.NpcTable(packs);
        Check(npcTable.Find(23000101) != null, "no Black Bean row (23000101)");
        bool rook = npcTable.Find(23000400) != null;   // GMS2 has no Blue Rook row
        // the own player faces -y: Black Bean (a fixed big monster, picked forward from the attacker) stands in front of it
        AddNpc(BlackBean, 23000101, new V3(0, -900, 0));
        if (rook) AddNpc(BlueRook, 23000400, new V3(900, 0, 0));
        petId = npcTable.Rows.Select(r => r.Id).Where(i => i >= 61000000 && i < 62000000).DefaultIfEmpty(0).Min();
        if (petId != 0)
        {
            var pet = new FieldAddPet(Pet, petId, petId, new V3(-400, 0, 0), V3.Zero, 1f, Remote);
            layer.Tracker.Events.Enqueue(new NpcAddedEvent(0, pet.AsNpc()) { Pet = pet });
        }
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, User(Remote, new V3(400, 0, 0)), false));
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, User(Rider, new V3(-400, -400, 0)), false));
        for (int i = 0; i < Crowd; i++)
            layer.Tracker.Events.Enqueue(new UserAddedEvent(0, User(CrowdBase + i, new V3(-1500 + 150 * (i % 10), -1200 - 150 * (i / 10), 0)), false));
        await Frame();

        int rideId = 0;
        foreach (var e in packs.List("Xml").Where(e => e.StartsWith("riding/", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(e), out int id)) continue;
            try { var m = Mount.Load(packs, builder, id); m.Visual.Free(); rideId = id; break; }
            catch (Exception) { }
        }
        Check(rideId != 0, "no riding row loads");

        // the bodies' bakes (other players' on workers) and a played clip
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < 240 && !(Baked(BlackBean) && Baked(Remote) && Baked(CrowdBase))) await Frame();
        if (rideId != 0)
            layer.OnRide(new ResponseRide(0, Rider, new RideOnAction(0, rideId, 5105, false, 0, 0, 0, 0), null, 0, 0, 0, 0, false));
        for (int i = 0; i < 30; i++) await Frame();
        GD.Print($"actor pick: skill {skill} ({attack.EffectHit}), ride {rideId}, bakes after {watch.Elapsed.TotalSeconds:F1} s: "
            + $"Black Bean {Baked(BlackBean)}, other player {Baked(Remote)}, crowd {Baked(CrowdBase)}");

        Case("own skill on Black Bean", Self, BlackBean);
        if (rook)
        {
            // Blue Rook hovers: its lowest bone sphere ends ~110 over its position, a player's aim is 75 up
            CaseUnder("own skill on Blue Rook", Self, BlueRook, 250f);
            Case("Black Bean's skill on Blue Rook", BlackBean, BlueRook);
        }
        Case("npc skill on the own player", BlackBean, Self);
        Case("own skill on another player", Self, Remote);
        Case("another player's skill on the own player", Remote, Self);
        // a pet's body is under ~55, the aim is 75 up (both extents 75)
        if (NodeOf(Pet) != null) CaseUnder("own skill on a pet", Self, Pet, 25f);
        else fails.Add($"no pet node (npc {petId})");
        if (rideId != 0)
        {
            var ridee = layer.PcOf(Rider)?.Ridee ?? layer.RideeOf(Rider);
            Check(ridee != null, $"no ridee on ride {rideId}");
            Case("own skill on a mounted player", Self, Rider, ridee?.Body);
        }
        foreach (var l in lines) GD.Print("actor pick: " + l);
        Probe("Blue Rook", BlueRook);
        Probe("Black Bean", BlackBean);
        Probe("pet", Pet);

        await CullSame();
        await BudgetBox();
        await Bench();
        await FrameBench();
        Done($"skill {skill}");
    }

    int petId;

    /// <summary>Records at heights 0..800 across the target from four sides (diagnostics).</summary>
    void Probe(string name, int id)
    {
        var node = NodeOf(id);
        if (node == null || !find(id, out var t)) return;
        var sb = new System.Text.StringBuilder($"actor pick probe: {name} at {t.Position} extent {t.Extent}:");
        foreach (var d in new[] { V3.UnitX, -V3.UnitX, V3.UnitY, -V3.UnitY })
        {
            sb.Append($" dir {d}:");
            for (int h = 0; h <= 800; h += 50)
            {
                ActorPick.Trace(node, d, t.Position + new V3(0, 0, h), 2000f);
                sb.Append($" {ActorPick.LastRecords}");
            }
        }
        GD.Print(sb.ToString());
    }

    /// <summary>The cull (a baked skeleton's bounds the ray cannot reach over the clip are not posed) changes no pick: over 40
    /// frames of the actors' clips, rays at heights 0..600 and across -150..150 from 8 sides give the same point and record
    /// count with the cull and without.</summary>
    async System.Threading.Tasks.Task CullSame()
    {
        var ids = new List<int> { BlackBean, Self, Remote, Rider };
        if (NodeOf(BlueRook) != null) ids.Add(BlueRook);
        if (NodeOf(Pet) != null) ids.Add(Pet);
        for (int i = 0; i < Crowd; i++) if (NodeOf(CrowdBase + i) != null) ids.Add(CrowdBase + i);
        long picks = 0, hits = 0, differ = 0, culled = 0;
        string first = null;
        for (int f = 0; f < 40; f++)
        {
            foreach (int id in ids)
            {
                var node = NodeOf(id);
                if (node == null || !find(id, out var t)) continue;
                for (int side = 0; side < 8; side++)
                {
                    float a = side * MathF.PI / 4 + f * 0.1f;
                    var dir = new V3(MathF.Cos(a), MathF.Sin(a), (side % 3 - 1) * 0.2f);
                    var across = V3.Normalize(new V3(-dir.Y, dir.X, 0));
                    for (int h = 0; h <= 600; h += 50)
                        for (int x = -150; x <= 150; x += 50)
                        {
                            var at = t.Position + new V3(0, 0, h) + across * x;
                            ActorPick.Cull = false;
                            var off = ActorPick.Trace(node, dir, at, 2000f);
                            int rOff = ActorPick.LastRecords;
                            ActorPick.Cull = true;
                            long c0 = ActorPick.BoundsCulled;
                            var on = ActorPick.Trace(node, dir, at, 2000f);
                            culled += ActorPick.BoundsCulled - c0;
                            picks++;
                            if (rOff > 0) hits++;
                            if (on != off || ActorPick.LastRecords != rOff)
                            {
                                differ++;
                                first ??= $"actor {id} frame {f} dir {dir} at {at}: {off} ({rOff}) without, {on} ({ActorPick.LastRecords}) with";
                            }
                        }
                }
            }
            await Frame();
        }
        ActorPick.Cull = true;
        GD.Print($"actor pick: cull: {picks} picks on {ids.Count} actors over 40 frames, {hits} with records, {differ} differ, {culled} bounds culled"
            + (first != null ? $"; first: {first}" : ""));
        Check(differ == 0 && hits > picks / 50 && culled > 0, $"cull: {differ} of {picks} picks differ ({hits} hit, {culled} culled); {first}");
    }

    /// <summary>Past the budget a pick reads no node and gives where the ray enters the actor's box from its last full pick:
    /// over the CullSame rays (one frame), every full record's point lies on or behind the box point along the ray; box
    /// points allocate nothing.</summary>
    async System.Threading.Tasks.Task BudgetBox()
    {
        await Frame();
        var ids = new List<int> { BlackBean, Self, Remote, Rider };
        if (NodeOf(BlueRook) != null) ids.Add(BlueRook);
        if (NodeOf(Pet) != null) ids.Add(Pet);
        for (int i = 0; i < Crowd; i++) if (NodeOf(CrowdBase + i) != null) ids.Add(CrowdBase + i);
        long picks = 0, hits = 0, boxed = 0, behind = 0;
        string first = null;
        foreach (int id in ids)
        {
            var node = NodeOf(id);
            if (node == null || !find(id, out var t)) continue;
            for (int side = 0; side < 8; side++)
            {
                float a = side * MathF.PI / 4;
                var dir = new V3(MathF.Cos(a), MathF.Sin(a), (side % 3 - 1) * 0.2f);
                var across = V3.Normalize(new V3(-dir.Y, dir.X, 0));
                for (int h = 0; h <= 600; h += 50)
                    for (int x = -150; x <= 150; x += 50)
                    {
                        var at = t.Position + new V3(0, 0, h) + across * x;
                        var start = at - dir * 2000f;
                        ActorPick.FrameBudgetMs = double.PositiveInfinity;
                        var full = ActorPick.Trace(node, dir, at, 2000f);
                        int rec = ActorPick.LastRecords;
                        ActorPick.FrameBudgetMs = 0;
                        long n0 = ActorPick.NodesVisited;
                        var box = ActorPick.Trace(node, dir, at, 2000f);
                        picks++;
                        Check(ActorPick.LastBoxed && ActorPick.NodesVisited == n0, $"budget: actor {id} pick past the budget read nodes");
                        if (ActorPick.LastRecords > 0) boxed++;
                        if (rec == 0) continue;
                        hits++;
                        // the full record is the one nearest the point among those in range: it lies on or past the box entry
                        float tf = V3.Dot(full - start, dir) / dir.LengthSquared(), tb = V3.Dot(box - start, dir) / dir.LengthSquared();
                        if (ActorPick.LastRecords > 0 && tb <= tf + 1e-2f) behind++;
                        else first ??= $"actor {id} dir {dir} at {at}: full {full}, box {box} ({ActorPick.LastRecords})";
                    }
            }
        }
        var bn = NodeOf(BlackBean);
        find(BlackBean, out var bt);
        ActorPick.FrameBudgetMs = 0;
        long bb = CheckAlloc.Least(() => { for (int i = 0; i < 200; i++) ActorPick.Trace(bn, V3.UnitX, bt.Position + new V3(0, 0, 50), 2000f); });
        Check(bb == 0, $"budget: 200 box points allocated {bb} B");
        ActorPick.FrameBudgetMs = double.PositiveInfinity;
        GD.Print($"actor pick: budget: {picks} picks on {ids.Count} actors, {hits} full records, {behind} on or behind the box point, {boxed} box points"
            + (first != null ? $"; first: {first}" : ""));
        Check(hits > 0 && behind == hits, $"budget: {hits - behind} of {hits} full records before the box point or without one; {first}");
    }

    /// <summary>Per target: a pick's ns when the actor's bone poses are made (the first pick on it in a frame, median over 60
    /// frames) and when they are reused (repeat picks in one frame), its bytes, and that repeat picks make no pick data.</summary>
    async System.Threading.Tasks.Task Bench()
    {
        var targets = new List<(string Name, int Id)> { ("Black Bean", BlackBean), ("own player", Self), ("other player", Remote) };
        if (NodeOf(BlueRook) != null) targets.Insert(1, ("Blue Rook", BlueRook));
        if (NodeOf(Pet) != null) targets.Add(("pet", Pet));
        targets.Add(("rider", Rider));
        foreach (var (name, id) in targets)
        {
            var node = NodeOf(id);
            if (node == null) continue;
            find(id, out var t);
            var pos = t.Position + new V3(0, 0, t.Extent.Z);
            var dir = V3.Normalize(-t.Position == V3.Zero ? V3.UnitX : -t.Position);
            dir = new V3(dir.X, dir.Y, 0);
            if (dir == V3.Zero) dir = V3.UnitX;
            ActorPick.Trace(node, dir, pos, 2000f);
            long made = ActorPick.PartsMade;
            void Picks() { for (int i = 0; i < 200; i++) ActorPick.Trace(node, dir, pos, 2000f); }
            long bytes = CheckAlloc.Least(Picks);
            double best = double.MaxValue;
            for (int r = 0; r < 5; r++) { var sw = Stopwatch.StartNew(); Picks(); best = Math.Min(best, sw.Elapsed.TotalMilliseconds * 1e6 / 200); }
            Check(bytes == 0, $"bench {name}: 200 picks allocated {bytes} B");
            var cold = new List<double>(60);
            long coldBytes = 0;
            for (int f = 0; f < 60; f++)
            {
                await Frame();
                long b0 = GC.GetAllocatedBytesForCurrentThread();
                long t0 = Stopwatch.GetTimestamp();
                ActorPick.Trace(node, dir, pos, 2000f);
                cold.Add((Stopwatch.GetTimestamp() - t0) * 1e9 / Stopwatch.Frequency);
                coldBytes += GC.GetAllocatedBytesForCurrentThread() - b0;
            }
            cold.Sort();
            Check(coldBytes == 0, $"bench {name}: 60 first picks in a frame allocated {coldBytes} B");
            Check(ActorPick.PartsMade == made, $"bench {name}: repeat picks made pick data ({ActorPick.PartsMade - made})");
            GD.Print($"actor pick bench: {name}: {cold[30]:F0} ns first pick in a frame (median of 60), {best:F0} ns a repeat pick, {ActorPick.LastMeshes} mesh(es), {ActorPick.LastRecords} record(s), {bytes} B per 200");
        }
        // a whole record with the trace, as the layer runs it
        var d = new SkillDamage { Mode = 1, OwnerId = Self, SkillId = skill, Level = 1, Motion = 0, AttackPoint = 0 };
        d.Targets.Add(new HitTarget(BlackBean, new[] { new Hit(0, 10) }, default, default));
        fill();
        void Records(bool traced)
        {
            for (int i = 0; i < 200; i++)
            {
                into.Clear();
                nowMs += 1000;
                DamageHitEffects.Records(d, attack, false, 3, 0f, find, throttle, nowMs, () => 16383, into, default, null, traced ? trace : null);
            }
        }
        Records(true);
        long off = CheckAlloc.Least(() => Records(false)), on = CheckAlloc.Least(() => Records(true));
        Check(on <= off, $"200 records allocated {on} B with the trace, {off} B without");
        double Us(bool traced)
        {
            double best = double.MaxValue;
            for (int r = 0; r < 5; r++) { var sw = Stopwatch.StartNew(); Records(traced); best = Math.Min(best, sw.Elapsed.TotalMilliseconds * 1e6 / 200); }
            return best;
        }
        GD.Print($"actor pick bench: a record on Black Bean: {Us(false):F0} ns without the trace, {Us(true):F0} ns with; bytes per 200 {off} / {on}");
    }

    /// <summary>600 frames with 20 records a frame, without then with the trace, on Black Bean alone, on Blue Rook alone and
    /// over the bosses and the crowd in turn (each record a different actor): the frame times' median and p95.</summary>
    async System.Threading.Tasks.Task FrameBench()
    {
        var crowd = new List<int> { BlackBean };
        if (NodeOf(BlueRook) != null) crowd.Add(BlueRook);
        for (int i = 0; i < Crowd; i++) if (NodeOf(CrowdBase + i) != null) crowd.Add(CrowdBase + i);
        var sets = new List<(string Name, List<int> Ids)> { ("Black Bean", new List<int> { BlackBean }) };
        if (NodeOf(BlueRook) != null) sets.Add(("Blue Rook", new List<int> { BlueRook }));
        sets.Add(($"{crowd.Count} actors in turn", crowd));
        var d = new SkillDamage { Mode = 1, OwnerId = Self, SkillId = skill, Level = 1, Motion = 0, AttackPoint = 0 };
        var hit = new[] { new Hit(0, 10) };
        foreach (var (setName, ids) in sets)
            foreach (int mode in new[] { 0, 1, 2, 3, 0, 1, 2, 3 })
            {
                bool traced = mode > 0;
                ActorPick.Cull = mode != 1;
                ActorPick.FrameBudgetMs = mode == 3 ? ActorPick.DefaultBudgetMs : double.PositiveInfinity;
                var ms = new List<double>(600);
                ActorPick.ResetCounts();
                long bytes0 = GC.GetAllocatedBytesForCurrentThread();
                int k = 0;
                for (int f = 0; f < 600; f++)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    fill();
                    for (int h = 0; h < 20; h++)
                    {
                        d.Targets.Clear();
                        d.Targets.Add(new HitTarget(ids[k++ % ids.Count], hit, default, default));
                        into.Clear();
                        nowMs += 200;
                        DamageHitEffects.Records(d, attack, false, 3, 0f, find, throttle, nowMs, () => 16383, into, default, null, traced ? trace : null);
                    }
                    ms.Add((Stopwatch.GetTimestamp() - t0) * 1e3 / Stopwatch.Frequency);
                    await Frame();
                }
                ms.Sort();
                long bytes = GC.GetAllocatedBytesForCurrentThread() - bytes0;
                GD.Print($"actor pick frames: {setName}: trace {(mode == 0 ? "off" : mode == 1 ? "on, no cull" : mode == 2 ? "on, cull" : $"on, cull, budget {ActorPick.DefaultBudgetMs} ms")}: 20 records a frame: median {ms[300]:F3} ms, p95 {ms[570]:F3} ms of the records' work; "
                    + $"{bytes / 600.0:F0} B a frame (the records' list adds and the frame awaits included); "
                    + $"a record: {ActorPick.Decodes / 12000.0:F1} bone poses made, {ActorPick.BoundsTested / 12000.0:F1} bounds tested, {ActorPick.BoundsCulled / 12000.0:F1} culled, {ActorPick.NodesVisited / 12000.0:F1} nodes, {ActorPick.Boxed / 12000.0:F2} box points");
            }
        ActorPick.FrameBudgetMs = double.PositiveInfinity;
        ActorPick.Cull = true;
    }

    void Done(string head)
    {
        GD.Print($"actor pick: {head}");
        GD.Print(fails.Count == 0 ? "actor pick: ok" : $"actor pick: {fails.Count} FAILED");
        foreach (var f in fails) GD.Print("  " + f);
        NpcBakes.StoreDir = null;
        NpcBakes.Blocking = false;
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
