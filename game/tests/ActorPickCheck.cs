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
        // the checks compare full picks: no budget, no shared picks (SharedSame, BudgetBox and FrameBench set them)
        ActorPick.FrameBudgetMs = double.PositiveInfinity;
        ActorPick.Share = false;
        ActorPick.Plans = true;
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
        DamageHitEffects.Records(d, attack, false, 3, 0f, find, throttle, nowMs, () => 16383, into, default, null, trace: traced ? trace : null);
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
            // the record's pick is the rider's node alone (same frame, same clip time), and a ray through the mount's body
            // under the rider, which the mount's own pick hits, gives the rider no record
            var own = ActorPick.Trace(node, aim, p0, 2000f);
            Check(own == p1 && ActorPick.LastRecords == records, $"{kind}: the record's point {p1} ({records}) is not the rider's own pick {own} ({ActorPick.LastRecords})");
            string under = null;
            for (int h = 0; h <= 200 && under == null; h += 5)
                for (int x = -60; x <= 60 && under == null; x += 10)
                {
                    var at = t.Position + new V3(0, 0, h) + V3.Normalize(new V3(-aim.Y, aim.X, 0)) * x;
                    var onMount = ActorPick.Trace(notOn, aim, at, 2000f);
                    if (ActorPick.LastRecords == 0) continue;
                    var onRider = ActorPick.Trace(node, aim, at, 2000f);
                    if (ActorPick.LastRecords == 0 && onRider == at) under = $"height {h} across {x}: mount {onMount}, rider none";
                }
            Check(under != null, $"{kind}: no ray hits the mount and misses the rider");
            lines.Add($"{kind}: a ray through the mount under the rider: {under ?? "none"}");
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
        await PlanSame();
        await BudgetBox();
        await SharedSame();
        await Bench();
        await FrameBench();
        await CarryRemoval();
        await OwnModel(rideId);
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

    /// <summary>The plan (a root's mesh nodes kept from pick to pick) changes no pick: over 20 frames of the actors' clips, rays
    /// at heights 0..600 and across -150..150 from 8 sides give the same point and record count with the plan and with a
    /// walk of the nodes; repeat picks make no plan; a node added under an actor, a mesh hidden and shown and the node removed
    /// each make the plan again once, and the picks after each still match.</summary>
    async System.Threading.Tasks.Task PlanSame()
    {
        var ids = new List<int> { BlackBean, Self, Remote, Rider };
        if (NodeOf(BlueRook) != null) ids.Add(BlueRook);
        if (NodeOf(Pet) != null) ids.Add(Pet);
        for (int i = 0; i < Crowd; i += 7) if (NodeOf(CrowdBase + i) != null) ids.Add(CrowdBase + i);
        long picks = 0, hits = 0, differ = 0;
        string first = null;
        void Compare(int id, int f)
        {
            var node = NodeOf(id);
            if (node == null || !find(id, out var t)) return;
            for (int side = 0; side < 8; side++)
            {
                float a = side * MathF.PI / 4 + f * 0.1f;
                var dir = new V3(MathF.Cos(a), MathF.Sin(a), (side % 3 - 1) * 0.2f);
                var across = V3.Normalize(new V3(-dir.Y, dir.X, 0));
                for (int h = 0; h <= 600; h += 100)
                    for (int x = -150; x <= 150; x += 75)
                    {
                        var at = t.Position + new V3(0, 0, h) + across * x;
                        ActorPick.Plans = false;
                        var off = ActorPick.Trace(node, dir, at, 2000f);
                        int rOff = ActorPick.LastRecords;
                        ActorPick.Plans = true;
                        var on = ActorPick.Trace(node, dir, at, 2000f);
                        picks++;
                        if (rOff > 0) hits++;
                        if (on != off || ActorPick.LastRecords != rOff)
                        {
                            differ++;
                            first ??= $"actor {id} frame {f} dir {dir} at {at}: {off} ({rOff}) walked, {on} ({ActorPick.LastRecords}) planned";
                        }
                    }
            }
        }
        // a fine grid (every 10 units, heights 0..300, across -100..100, 8 sides): the picks that differ with the plan
        long Fine(int id)
        {
            var node = NodeOf(id);
            if (node == null || !find(id, out var t)) return -1;
            long n = 0;
            for (int side = 0; side < 8; side++)
            {
                float a = side * MathF.PI / 4;
                var dir = new V3(MathF.Cos(a), MathF.Sin(a), 0);
                var across = V3.Normalize(new V3(-dir.Y, dir.X, 0));
                for (int h = 0; h <= 300; h += 10)
                    for (int x = -100; x <= 100; x += 10)
                    {
                        var at = t.Position + new V3(0, 0, h) + across * x;
                        ActorPick.Plans = false;
                        var off = ActorPick.Trace(node, dir, at, 2000f);
                        int rOff = ActorPick.LastRecords;
                        ActorPick.Plans = true;
                        var on = ActorPick.Trace(node, dir, at, 2000f);
                        if (on != off || ActorPick.LastRecords != rOff)
                        {
                            n++;
                            first ??= $"actor {id} fine dir {dir} at {at}: {off} ({rOff}) walked, {on} ({ActorPick.LastRecords}) planned";
                        }
                    }
            }
            differ += n;
            return n;
        }
        for (int f = 0; f < 20; f++)
        {
            foreach (int id in ids) Compare(id, f);
            await Frame();
        }
        // repeat picks reuse the plans
        long made0 = ActorPick.PlansMade;
        for (int f = 20; f < 23; f++) { foreach (int id in ids) Compare(id, f); await Frame(); }
        long repeatMade = ActorPick.PlansMade - made0;

        // changes under one actor (another player: body parts, equipment on bones)
        var root = NodeOf(Remote);
        var steps = new List<string>();
        MeshInstance3D shown = null;
        if (root != null)
        {
            foreach (var n in root.FindChildren("*", "MeshInstance3D", true, false))
                if (n is MeshInstance3D m && m.Visible && m.Mesh != null) { shown = m; break; }
            long Step(string what, Action change)
            {
                long m0 = ActorPick.PlansMade;
                change();
                Compare(Remote, 30);
                long m1 = ActorPick.PlansMade;
                Compare(Remote, 31);
                steps.Add($"{what} {m1 - m0}/{ActorPick.PlansMade - m1}");
                return (m1 - m0) * 10 + (ActorPick.PlansMade - m1);
            }
            var added = new Node3D { Name = "pick_check_added" };
            var ok = new List<bool>
            {
                Step("added", () => root.AddChild(added)) == 10,
                shown == null || Step("hidden", () => shown.Visible = false) == 10,
                shown == null || Step("shown", () => shown.Visible = true) == 10,
                Step("removed", () => root.RemoveChild(added)) == 10,
            };
            added.Free();
            Check(ok.All(x => x), $"plan: changes under the other player each make the plan once (made on the first pick / the next): {string.Join(", ", steps)}");

            // a weapon drawn or put away (EquipApplier.WeaponRig.Apply): its attachment's bone changes, no node is added or
            // shown; the plan is made again once and a fine grid of picks matches the walk
            string Bones() => string.Join(",", root.FindChildren("*", "BoneAttachment3D", true, false).Select(n => ((BoneAttachment3D)n).BoneName));
            var rig = layer.WeaponsOf(Remote);
            Check(rig != null, "plan: the other player has no weapon rig");
            if (rig != null)
            {
                bool battle = rig.InBattle;
                string bones0 = Bones();
                void Toggle(bool on) { rig.SetState(on, true, force: true); layer.PcOf(Remote)?.Baked?.Rescan(); }
                long weapon = Step("weapon drawn", () => Toggle(!battle));
                string bones1 = Bones();
                long fineDiffer = Fine(Remote);
                long back = Step("weapon put away", () => Toggle(battle));
                fineDiffer += Fine(Remote);
                steps.Add($"bones {bones0} -> {bones1}, fine grid {fineDiffer} differ");
                Check(bones0 != bones1 && weapon == 10 && back == 10 && fineDiffer == 0,
                    $"plan: a weapon drawn and put away (bones {bones0} -> {bones1}): made {weapon / 10}/{weapon % 10}, {back / 10}/{back % 10}, fine grid {fineDiffer} differ");
            }

            // the bake undone and made again (RemoteBakes swaps the nodes' meshes): the plan reads each node's mesh again
            var slot = layer.PcOf(Remote)?.Baked;
            Check(slot != null && slot.Baked, "plan: the other player is not baked");
            if (slot != null && slot.Baked)
            {
                Compare(Remote, 32);
                slot.Unbake();
                Compare(Remote, 33);
                int unbakedStale = StaleDrawn(root, out int unbakedItems);
                long fineUnbaked = Fine(Remote);
                int waited = 0;
                while (!slot.Baked && waited < 600) { await Frame(); waited++; }
                Compare(Remote, 34);
                int rebakedStale = StaleDrawn(root, out int rebakedItems);
                long fineRebaked = slot.Baked ? Fine(Remote) : 0;
                steps.Add($"unbaked: {unbakedStale} of {unbakedItems} stale, fine grid {fineUnbaked} differ; baked again after {waited} frames {slot.Baked}: "
                    + $"{rebakedStale} of {rebakedItems} stale, fine grid {fineRebaked} differ");
                Check(unbakedItems > 0 && unbakedStale == 0 && fineUnbaked == 0, $"plan: after the unbake {unbakedStale} of {unbakedItems} items keep the baked mesh, fine grid {fineUnbaked} differ");
                Check(slot.Baked && rebakedItems > 0 && rebakedStale == 0 && fineRebaked == 0,
                    $"plan: baked again {slot.Baked} after {waited} frames: {rebakedStale} of {rebakedItems} items keep the unbaked mesh, fine grid {fineRebaked} differ");
            }
        }
        ActorPick.Plans = true;
        GD.Print($"actor pick: plan: {picks} picks on {ids.Count} actors over 20 frames and the changes, {hits} with records, {differ} differ; "
            + $"{repeatMade} plans made by repeat picks; changes (made on the first pick / the next): {string.Join(", ", steps)}"
            + (first != null ? $"; first: {first}" : ""));
        Check(differ == 0 && hits > picks / 50 && repeatMade == 0 && shown != null,
            $"plan: {differ} of {picks} picks differ ({hits} hit), {repeatMade} plans made by repeat picks, mesh to hide {shown != null}; {first}");
    }

    /// <summary>A cast's record carried past the pick budget (<see cref="PickCarry{T}"/>, budget 0) and a death or removal
    /// read after it in the same drain: the record runs first, its hit effect plays and its numbers show on the npc still
    /// placed, and nothing stays carried (an npc's death, an npc's removal, another player's removal).</summary>
    async System.Threading.Tasks.Task CarryRemoval()
    {
        const int Dying = 150, Leaving = 151, Gone = 160;
        int numbered = 0, onPlaced = 0;
        layer.Numbered = (_, placed, _) => { numbered++; if (placed != null) onPlaced++; };
        // the check's actors come as events, not through the tracker's object list the numbers ask
        var isObjectField = typeof(RemoteLayer).GetField("isObject", Private);
        var isObject0 = isObjectField?.GetValue(layer);
        isObjectField?.SetValue(layer, (Func<int, bool>)(id => NodeOf(id) != null));
        var carryField = typeof(RemoteLayer).GetField("damageCarry", Private);
        int Carried() => carryField?.GetValue(layer) is { } c ? (int)c.GetType().GetProperty("Count").GetValue(c) : -1;
        AddNpc(Dying, 23000101, new V3(-900, 600, 0));
        AddNpc(Leaving, 23000101, new V3(900, 600, 0));
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, User(Gone, new V3(0, 900, 0)), false));
        for (int i = 0; i < 10 && (NodeOf(Dying) == null || NodeOf(Leaving) == null || NodeOf(Gone) == null); i++) await Frame();
        var results = new List<string>();
        async System.Threading.Tasks.Task One(string what, int target, ReplayEvent removal, bool npc)
        {
            if (NodeOf(target) == null) { fails.Add($"carry removal: {what}: target {target} has no node"); return; }
            await Frame();
            var d = new SkillDamage { Mode = 1, OwnerId = Self, SkillId = skill, Level = 1, Motion = 0, AttackPoint = 0 };
            d.Targets.Add(new HitTarget(target, new[] { new Hit(0, 10) }, default, default));
            int fx0 = layer.DamageHitEffectsPlayed;
            numbered = 0; onPlaced = 0;
            ActorPick.FrameBudgetMs = 0;
            layer.Tracker.Events.Enqueue(new SkillDamageEvent(0, d));
            layer.Tracker.Events.Enqueue(removal);
            for (int i = 0; i < 10 && !layer.Tracker.Events.IsEmpty; i++) await Frame();
            // read as soon as the drain ran (at most a frame later; a carried record waits three)
            int fx = layer.DamageHitEffectsPlayed - fx0, left = Carried();
            ActorPick.FrameBudgetMs = double.PositiveInfinity;
            results.Add($"{what}: {fx} hit effect(s), {numbered} number(s) ({onPlaced} with the npc placed), {left} carried");
            Check(fx > 0 && left == 0 && numbered > 0 && (!npc || onPlaced == numbered),
                $"carry removal: {what}: {fx} hit effect(s), {numbered} number(s) ({onPlaced} with the npc placed), {left} still carried");
        }
        await One("an npc's death", Dying, new NpcRemovedEvent(0, Dying, true), true);
        await One("an npc's removal", Leaving, new NpcRemovedEvent(0, Leaving, false), true);
        await One("another player's removal", Gone, new UserRemovedEvent(0, Gone), false);
        layer.Numbered = (_, _, _) => { };
        isObjectField?.SetValue(layer, isObject0);
        GD.Print("actor pick: carry removal: " + string.Join("; ", results));
    }

    /// <summary>The own player's pick (RemoteLayer's trace for the own object id) is its body model's alone: on a mount every
    /// ray gives what a pick of the body gives, and a ray through the mount only gives none; a hidden body gives none; a mesh
    /// on the outline layer (an outline copy, not drawn as the model) adds no record; a freed node gives the point.</summary>
    async System.Threading.Tasks.Task OwnModel(int rideId)
    {
        var freed = new Node3D();
        freed.Free();
        var fp = new V3(1, 2, 3);
        V3 got = default;
        try { got = ActorPick.Trace(freed, V3.UnitX, fp, 2000f); } catch (Exception ex) { fails.Add($"own model: a pick on a freed node threw {ex.GetType().Name}"); got = fp; }
        Check(got == fp, $"own model: a pick on a freed node gave {got}");
        fill();
        await Frame();
        var g = pc.GlobalPosition;
        var at0 = new V3(g.X, -g.Z, g.Y);

        // an outline copy (FieldInteractDraws' shape: the same mesh and skin on OutlinePass.Bit) beside each body mesh
        var copies = new List<MeshInstance3D>();
        foreach (var n in pc.Visual.FindChildren("*", "MeshInstance3D", true, false))
            if (n is MeshInstance3D m && m.Visible && m.Mesh != null && m.GetParent() is Node p)
            {
                var copy = new MeshInstance3D { Name = m.Name + "_outline", Mesh = m.Mesh, Skin = m.Skin, Transform = m.Transform, Layers = OutlinePass.Bit };
                p.AddChild(copy);
                copy.Skeleton = m.Skeleton;   // a sibling: the same path
                copies.Add(copy);
            }
        int outlineDiffer = 0, outlineHits = 0;
        var without = new List<(V3, int)>();
        void Grid(Node3D node, Action<V3, V3, V3, int> each)
        {
            for (int side = 0; side < 8; side++)
            {
                float a = side * MathF.PI / 4;
                var dir = new V3(MathF.Cos(a), MathF.Sin(a), 0);
                var across = V3.Normalize(new V3(-dir.Y, dir.X, 0));
                for (int h = 0; h <= 300; h += 10)
                    for (int x = -100; x <= 100; x += 20)
                    {
                        var at = at0 + new V3(0, 0, h) + across * x;
                        var hit = ActorPick.Trace(node, dir, at, 2000f);
                        each(dir, at, hit, ActorPick.LastRecords);
                    }
            }
        }
        Grid(pc.Visual, (_, _, hit, r) => { if (r > 0) outlineHits++; });
        foreach (var c in copies) c.Visible = false;
        Grid(pc.Visual, (_, _, hit, r) => without.Add((hit, r)));
        foreach (var c in copies) c.Visible = true;
        int k = 0;
        Grid(pc.Visual, (_, _, hit, r) => { if (without[k++] != (hit, r)) outlineDiffer++; });
        foreach (var c in copies) { c.GetParent().RemoveChild(c); c.Free(); }
        Check(copies.Count > 0 && outlineHits > 0 && outlineDiffer == 0, $"own model: {copies.Count} outline copies changed {outlineDiffer} picks ({outlineHits} hit)");
        GD.Print($"actor pick: own model: {copies.Count} outline copies, {outlineHits} picks hit, {outlineDiffer} differ with them");

        if (rideId == 0) return;
        var mount = Mount.Load(packs, builder, rideId);
        pc.RideOn(mount);
        await Frame();
        fill();
        g = pc.GlobalPosition;
        at0 = new V3(g.X, -g.Z, g.Y);
        int rays = 0, bodyHits = 0, mountOnly = 0, wrong = 0;
        string firstWrong = null;
        Grid(mount.Visual, (dir, at, onMount, r) =>
        {
            var body = ActorPick.Trace(pc.Visual, dir, at, 2000f);
            int rb = ActorPick.LastRecords;
            var own = trace(Self, dir, at, 2000f);
            int ro = ActorPick.LastRecords;
            rays++;
            if (rb > 0) bodyHits++;
            if (r > 0 && rb == 0) mountOnly++;
            if (own != body || ro != rb)
            {
                wrong++;
                firstWrong ??= $"dir {dir} at {at}: own {own} ({ro}), body {body} ({rb}), mount {onMount} ({r})";
            }
        });
        // a hidden body: no pick
        pc.Visual.Visible = false;
        int hiddenHits = 0;
        Grid(pc.Visual, (dir, at, _, _) => { if (trace(Self, dir, at, 2000f) != at) hiddenHits++; });
        pc.Visual.Visible = true;
        pc.RideOff();
        await Frame();
        GD.Print($"actor pick: own model on ride {rideId}: {rays} rays, {bodyHits} hit the body, {mountOnly} hit the mount only, {wrong} differ from the body's pick; "
            + $"hidden body {hiddenHits} hit" + (firstWrong != null ? $"; first: {firstWrong}" : ""));
        Check(wrong == 0 && bodyHits > 0 && mountOnly > 0 && hiddenHits == 0,
            $"own model on a mount: {wrong} of {rays} rays differ from the body's pick ({bodyHits} body, {mountOnly} mount only), hidden body {hiddenHits} hit; {firstWrong}");
    }

    /// <summary>The plan's items of <paramref name="root"/> (ActorPick's private plans, read by reflection) whose mesh read
    /// is not the node's mesh now; -1 without a plan.</summary>
    static int StaleDrawn(Node3D root, out int items)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        items = 0;
        var table = typeof(ActorPick).GetField("plans", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
        if (table == null) return -1;
        var args = new object[] { root, null };
        if (!(bool)table.GetType().GetMethod("TryGetValue").Invoke(table, args)) return -1;
        var plan = args[1];
        var arr = (Array)plan.GetType().GetField("Items", all).GetValue(plan);
        items = (int)plan.GetType().GetField("Count", all).GetValue(plan);
        int stale = 0;
        for (int i = 0; i < items; i++)
        {
            var it = arr.GetValue(i);
            var mi = (MeshInstance3D)it.GetType().GetField("Mesh", all).GetValue(it);
            var drawn = (Mesh)it.GetType().GetField("Drawn", all).GetValue(it);
            if (GodotObject.IsInstanceValid(mi) && drawn != mi.Mesh) stale++;
        }
        return stale;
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
                        var full = ActorPick.Trace(node, dir, at, 2000f);
                        int rec = ActorPick.LastRecords;
                        ActorPick.BoxOnly = true;
                        long n0 = ActorPick.NodesVisited;
                        var box = ActorPick.Trace(node, dir, at, 2000f);
                        ActorPick.BoxOnly = false;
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
        ActorPick.BoxOnly = true;
        long bb = CheckAlloc.Least(() => { for (int i = 0; i < 200; i++) ActorPick.Trace(bn, V3.UnitX, bt.Position + new V3(0, 0, 50), 2000f); });
        ActorPick.BoxOnly = false;
        Check(bb == 0, $"budget: 200 box points allocated {bb} B");
        GD.Print($"actor pick: budget: {picks} picks on {ids.Count} actors, {hits} full records, {behind} on or behind the box point, {boxed} box points"
            + (first != null ? $"; first: {first}" : ""));
        Check(hits > 0 && behind == hits, $"budget: {hits - behind} of {hits} full records before the box point or without one; {first}");
    }

    /// <summary>Shared picks: in one frame a pick on the same actor from the same point and range (here exactly, then 0.7
    /// units and 0.7 degrees off) along the same direction takes the first one's result, which is the full pick's; 2 units or
    /// 2 degrees off, or another frame, picks again; shared picks allocate nothing. The carry: a record past the budget runs
    /// the next frame, one that waited three frames takes the box point.</summary>
    async System.Threading.Tasks.Task SharedSame()
    {
        await Frame();
        var ids = new List<int> { BlackBean, Self, Remote };
        if (NodeOf(BlueRook) != null) ids.Add(BlueRook);
        long pairs = 0, same = 0, near = 0, apart = 0;
        string first = null;
        foreach (int id in ids)
        {
            var node = NodeOf(id);
            if (node == null || !find(id, out var t)) continue;
            for (int side = 0; side < 8; side++)
                for (int h = 25; h <= 300; h += 25)
                {
                    float a = side * MathF.PI / 4;
                    var dir = new V3(MathF.Cos(a), MathF.Sin(a), 0);
                    var at = t.Position + new V3(0, 0, h);
                    await Frame();
                    ActorPick.Share = false;
                    var full = ActorPick.Trace(node, dir, at, 2000f);
                    int rec = ActorPick.LastRecords;
                    ActorPick.Share = true;
                    ActorPick.Trace(node, dir, at, 2000f);   // the frame's first shared-on pick: made
                    bool made = !ActorPick.LastShared;
                    var again = ActorPick.Trace(node, dir, at, 2000f);
                    pairs++;
                    if (made && ActorPick.LastShared && again == full && ActorPick.LastRecords == rec) same++;
                    else first ??= $"actor {id} dir {dir} at {at}: full {full} ({rec}), shared {again} ({ActorPick.LastRecords}, shared {ActorPick.LastShared}, first made {made})";
                    float off = 0.7f * MathF.PI / 180f;
                    var dn = new V3(MathF.Cos(a + off), MathF.Sin(a + off), 0);
                    ActorPick.Trace(node, dn, at + new V3(0, 0, 0.7f), 2000f);
                    if (ActorPick.LastShared) near++;
                    else first ??= $"actor {id}: 0.7 off not shared";
                    ActorPick.Trace(node, dir, at + new V3(0, 0, 2f), 2000f);
                    bool farUnits = !ActorPick.LastShared;
                    var dfar = new V3(MathF.Cos(a + 2 * off / 0.7f), MathF.Sin(a + 2 * off / 0.7f), 0);
                    ActorPick.Trace(node, dfar, at, 2000f);
                    if (farUnits && !ActorPick.LastShared) apart++;
                    else first ??= $"actor {id}: 2 units or 2 degrees off shared";
                }
        }
        var bn = NodeOf(BlackBean);
        find(BlackBean, out var bt);
        await Frame();
        ActorPick.Trace(bn, V3.UnitX, bt.Position + new V3(0, 0, 50), 2000f);
        long sb = CheckAlloc.Least(() => { for (int i = 0; i < 200; i++) ActorPick.Trace(bn, V3.UnitX, bt.Position + new V3(0, 0, 50), 2000f); });
        bool sharedLast = ActorPick.LastShared;
        await Frame();
        ActorPick.Trace(bn, V3.UnitX, bt.Position + new V3(0, 0, 50), 2000f);
        Check(!ActorPick.LastShared, "shared: a pick of the frame before was shared");
        Check(sharedLast && sb == 0, $"shared: 200 shared picks allocated {sb} B (last shared {sharedLast})");
        GD.Print($"actor pick: shared: {pairs} pairs on {ids.Count} actors, {same} the full pick's result, {near} shared 0.7 units/degrees off, {apart} picked again 2 off"
            + (first != null ? $"; first: {first}" : ""));
        Check(pairs > 0 && same == pairs && near == pairs && apart == pairs, $"shared: {pairs - same} / {pairs - near} / {pairs - apart} wrong; {first}");

        // the carry: budget 0 -> every record waits; a record runs the next frame once the budget is free, the box point
        // only after three frames waited
        var ran = new List<(int Id, int Late, bool Boxed)>();
        var carry = new PickCarry<int>((id, late) =>
        {
            ActorPick.Trace(NodeOf(id), V3.UnitX, bt.Position + new V3(0, 0, 50 + id % 7), 2000f);
            ran.Add((id, late, ActorPick.LastBoxed));
        });
        await Frame();
        ActorPick.FrameBudgetMs = 0;
        carry.Add(BlackBean);
        Check(ran.Count == 0 && carry.Count == 1, $"carry: a record past the budget ran ({ran.Count})");
        await Frame(); carry.Pump();
        await Frame(); carry.Pump();
        Check(ran.Count == 0, "carry: a record ran before three frames with the budget spent");
        await Frame(); carry.Pump();
        Check(ran.Count == 1 && ran[0].Late == 3 && ran[0].Boxed, $"carry: after three frames: {string.Join(", ", ran)}");
        ActorPick.FrameBudgetMs = double.PositiveInfinity;
        ran.Clear();
        carry.Add(BlackBean);
        Check(ran.Count == 1 && ran[0].Late == 0 && !ran[0].Boxed, $"carry: under the budget: {string.Join(", ", ran)}");
        // queued records allocate nothing once the queue has grown
        int runs = 0;
        var counted = new PickCarry<int>((id, late) => runs++);
        ActorPick.FrameBudgetMs = 0;
        void Queue64() { for (int i = 0; i < 64; i++) counted.Add(i); counted.Pump(); counted.Clear(); }
        Queue64();
        long qb = CheckAlloc.Least(Queue64);
        ActorPick.FrameBudgetMs = double.PositiveInfinity;
        Check(qb == 0, $"carry: 64 queued records allocated {qb} B");
        ActorPick.Share = false;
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
        await CrowdCold(false);
        await CrowdCold(true);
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
                DamageHitEffects.Records(d, attack, false, 3, 0f, find, throttle, nowMs, () => 16383, into, default, null, trace: traced ? trace : null);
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

    /// <summary>The crowd's case (an area skill's hits on many actors in one frame): each crowd actor picked once a frame for
    /// 60 frames, every pick the first on its actor that frame; the µs per pick (median, p95), its nodes visited and bone
    /// poses made, and its bytes.</summary>
    async System.Threading.Tasks.Task CrowdCold(bool planned)
    {
        ActorPick.Plans = planned;
        var picks = new List<(Node3D Node, V3 Dir, V3 Pos)>();
        for (int i = 0; i < Crowd; i++)
        {
            var node = NodeOf(CrowdBase + i);
            if (node == null || !find(CrowdBase + i, out var t)) continue;
            var dir = new V3(1, 0.3f, 0);
            picks.Add((node, V3.Normalize(dir), t.Position + new V3(0, 0, t.Extent.Z * 0.6f)));
        }
        if (picks.Count == 0) return;
        var us = new List<double>(60 * picks.Count);
        long bytes = 0, records = 0;
        ActorPick.ResetCounts();
        long made0 = ActorPick.PlansMade;
        for (int f = 0; f < 60; f++)
        {
            await Frame();
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            foreach (var (node, dir, pos) in picks)
            {
                long t0 = Stopwatch.GetTimestamp();
                ActorPick.Trace(node, dir, pos, 2000f);
                us.Add((Stopwatch.GetTimestamp() - t0) * 1e6 / Stopwatch.Frequency);
                records += ActorPick.LastRecords;
            }
            bytes += GC.GetAllocatedBytesForCurrentThread() - b0;
        }
        us.Sort();
        int n = us.Count;
        long made = ActorPick.PlansMade - made0;
        ActorPick.Plans = true;
        Check(bytes == 0, $"crowd cold ({(planned ? "plan" : "walk")}): {n} picks allocated {bytes} B");
        Check(!planned || made == 0, $"crowd cold: {made} plans made by picks after the first");
        GD.Print($"actor pick bench: crowd ({(planned ? "plan" : "node walk")}, {made} plans made), each of {picks.Count} actors once a frame: {us[n / 2]:F1} µs a pick (median), p95 {us[n * 95 / 100]:F1} µs, "
            + $"{ActorPick.NodesVisited / (double)n:F1} nodes visited, {ActorPick.Decodes / (double)n:F1} bone poses made, {ActorPick.BoundsTested / (double)n:F1} bounds tested, "
            + $"{ActorPick.BoundsCulled / (double)n:F1} culled ({ActorPick.RowCulled / (double)n:F1} at the rows drawn, {ActorPick.RigidCulled / (double)n:F1} rigid meshes past their box), {records / (double)n:F2} records a pick, {bytes} B");
    }

    /// <summary>Frames between the bursts of <see cref="FrameBench"/>.</summary>
    const int BurstEvery = 15;

    /// <summary>600 frames with 20 records a frame (and 2, 5, 10 with the carry) on Black Bean alone, on Blue Rook alone and over the bosses and the crowd
    /// in turn (each record a different actor): without the trace, with full picks, and with the budget's carry and shared
    /// picks (the records' random height fixed, as one skill's hits, then drawn per record): the frame times' median and p95,
    /// the picks that took the box point or another pick's result, and the frames the records waited. Over the crowd also
    /// the node walk, and an area skill's case: 20 records in one frame every <see cref="BurstEvery"/> frames (the medians
    /// of the burst frame and the frames its records may wait).</summary>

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
        uint seed = 1;
        Func<int> fixedRand = () => 16383, drawnRand = () => (int)((seed = seed * 1103515245 + 12345) >> 16 & 0x7fff);
        Func<int> rand = fixedRand;
        bool traced = false;
        void Record(int id)
        {
            d.Targets.Clear();
            d.Targets.Add(new HitTarget(id, hit, default, default));
            into.Clear();
            nowMs += 200;
            DamageHitEffects.Records(d, attack, false, 3, 0f, find, throttle, nowMs, rand, into, default, null, trace: traced ? trace : null);
        }
        var carry = new PickCarry<int>((id, late) => Record(id));
        foreach (var (setName, ids) in sets)
            foreach (var (mode, rate) in new[] { (0, 20), (2, 20), (3, 20), (4, 20), (0, 20), (2, 20), (3, 20), (4, 20), (4, 2), (4, 5), (4, 10), (5, 20), (5, 10), (6, 20) })
            {
                if ((mode == 5 || mode == 6) && ids.Count < 3) continue;
                // a burst: one area skill's records on 20 actors in one frame, every BurstEvery frames
                bool burst = mode == 6;
                traced = mode > 0;
                bool carried = mode >= 3;
                rand = mode >= 4 ? drawnRand : fixedRand;
                ActorPick.Plans = mode != 5;
                ActorPick.FrameBudgetMs = carried ? ActorPick.DefaultBudgetMs : double.PositiveInfinity;
                ActorPick.Share = carried;
                carry.Clear();
                carry.ResetDelays();
                var ms = new List<double>(600);
                var burstMs = new List<double>(160);
                ActorPick.ResetCounts();
                long bytes0 = GC.GetAllocatedBytesForCurrentThread();
                int k = 0;
                for (int f = 0; f < 600; f++)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    fill();
                    if (carried)
                    {
                        carry.Pump();
                        if (!burst || f % BurstEvery == 0)
                            for (int h = 0; h < rate; h++) carry.Add(ids[k++ % ids.Count]);
                    }
                    else
                        for (int h = 0; h < rate; h++) Record(ids[k++ % ids.Count]);
                    ms.Add((Stopwatch.GetTimestamp() - t0) * 1e3 / Stopwatch.Frequency);
                    if (burst && f % BurstEvery <= PickCarry<int>.MaxFrames) burstMs.Add(ms[^1]);
                    await Frame();
                }
                ms.Sort();
                burstMs.Sort();
                long bytes = GC.GetAllocatedBytesForCurrentThread() - bytes0;
                long picks = Math.Max(1, ActorPick.Full + ActorPick.Boxed + ActorPick.Shared);
                long runs = Math.Max(1, carry.Delays.Sum());
                string how = mode == 0 ? "off" : mode == 2 ? "on, cull, every pick made"
                    : $"on, cull, budget {ActorPick.FrameBudgetMs} ms with the carry and shared picks, height {(mode == 3 ? "fixed" : "drawn")}{(mode == 5 ? ", node walk (no plan)" : "")}";
                string load = burst
                    ? $"{rate} records in one frame every {BurstEvery} frames: the burst frame and the {PickCarry<int>.MaxFrames} after it: median {burstMs[burstMs.Count / 2]:F3} ms, max {burstMs[^1]:F3} ms of the records' work"
                    : $"{rate} records a frame: median {ms[300]:F3} ms, p95 {ms[570]:F3} ms of the records' work";
                GD.Print($"actor pick frames: {setName}: trace {how}: {load}; "
                    + $"{bytes / 600.0:F0} B a frame (the records' list adds and the frame awaits included); "
                    + $"a record: {ActorPick.Decodes / (double)picks:F1} bone poses made, {ActorPick.BoundsTested / (double)picks:F1} bounds tested, {ActorPick.BoundsCulled / (double)picks:F1} culled, {ActorPick.NodesVisited / (double)picks:F1} nodes"
                    + (traced ? $"; picks {ActorPick.Full + ActorPick.Boxed + ActorPick.Shared}: {100.0 * ActorPick.Full / picks:F1}% made, {100.0 * ActorPick.Shared / picks:F1}% shared, {100.0 * ActorPick.Boxed / picks:F1}% box point" : "")
                    + (carried ? $"; records run after 0/1/2/3 frames: {string.Join(" / ", carry.Delays.Select(x => $"{100.0 * x / runs:F1}%"))}, {carry.Count} still waiting at the end" : ""));
            }
        carry.Clear();
        ActorPick.FrameBudgetMs = double.PositiveInfinity;
        ActorPick.Share = false;
        ActorPick.Cull = true;
        ActorPick.Plans = true;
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
