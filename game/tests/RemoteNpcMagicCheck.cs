using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/remote_npc_magic.tscn) of an npc's magics (SkillDamage mode 0 of an npc owner) through
/// RemoteLayer, the way a field feeds them (CSceneStateGame::FUN_14171c1d0, scenestategame.cpp:5511-5591, takes every
/// PCBase owner alike; CMagic::FUN_14145de80 ticks them): the red mask npc's ball (an arrow record with a bounce and an effectRemain)
/// cast with SkillUsedEvent, then:
/// - a server packet (bServer, as the server sends at the attack point) with one root on a first npc and one bounce link on
///   a second: the root starts at once at the packet's Position (plus the path row's fire offset) and flies along
///   MagicDirection to its target, its scene effect shows, it ends there with its end effect, and the link starts from that
///   end point (CMagic::FUN_14145ddd0) and flies to the second target, its end effect too. The targets are near enough for
///   the bounce to start inside the cast's skill state (a link still waiting at the state's exit is cancelled with it);
/// - a packet without bServer waits on the cast record until the motion's attack point key ("p0", the kfm's companion xml)
///   fires it (StateSkill::TextKeyEvent), not at the state's exit;
/// - the local player's own echo makes no magic;
/// - the cost of many npc magics at once (<see cref="Stress"/>), printed.
/// The skill, npcs and keys are the data set's own. Quits with 0 when all hold, else 1.
/// </summary>
public partial class RemoteNpcMagicCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const BindingFlags Any = Private | BindingFlags.Public;
    const int Skill = 40057001, OwnerNpc = 21000065, TargetNpc = 21000003;
    const byte Motion = 1;
    const int Owner = 1, A = 2, B = 3;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    RemoteLayer layer;
    NpcLayer npcs;
    object npcMagics;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        field.AddChild(new RegionSkills(packs, builder));
        layer = new RemoteLayer(field, builder, 1);
        npcs = (NpcLayer)typeof(RemoteLayer).GetField("npcs", Private).GetValue(layer);
        // by name, so the check builds and fails without the layer's npc magics
        npcMagics = typeof(RemoteLayer).GetField("npcMagics", Private)?.GetValue(layer);
        _ = Run();
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    async System.Threading.Tasks.Task<bool> Until(System.Func<bool> done, float seconds)
    {
        ulong t0 = Time.GetTicksMsec();
        while (!done() && Time.GetTicksMsec() - t0 < seconds * 1000) await Frame();
        return done();
    }

    int Counter(string name) => typeof(RemoteLayer).GetField(name) is { } f ? (int)f.GetValue(layer) : -1;

    /// <summary>The owner's magics (OwnTagMagics' live list), each as its fields by name; empty without them.</summary>
    List<object> Magics()
    {
        var list = new List<object>();
        if (npcMagics == null) return list;
        var own = npcMagics.GetType().GetMethod("MagicsOf", Private)?.Invoke(npcMagics, new object[] { Owner });
        if (own?.GetType().GetField("live", Private)?.GetValue(own) is IEnumerable live)
            foreach (var m in live) list.Add(m);
        return list;
    }

    /// <summary>The non-player owners' magics' scene effects shown now (RemoteLayer.NpcMagicEffectsShown), 0 without it.</summary>
    int ScenesShown() => typeof(RemoteLayer).GetProperty("NpcMagicEffectsShown")?.GetValue(layer) is (int scene, int) ? scene : 0;

    static T F<T>(object m, string name) => (T)m.GetType().GetField(name, Any).GetValue(m);

    // the attack speed stat 100: a cast plays at its attack speed rate (GetMotionSpeedScale, 60bf2b17c), and a body added with none
    // plays it at the least rate, a tenth of its speed
    void Add(int obj, int npcId, System.Numerics.Vector3 at)
    {
        var n = new FieldAddNpc { ObjectId = obj, NpcId = npcId, Position = at };
        n.Stats[2].Spirit = 100;
        layer.Tracker.Events.Enqueue(new NpcAddedEvent(0, n));
    }

    void Cast(long uid) => layer.Tracker.Events.Enqueue(new SkillUsedEvent(0,
        new SkillUse(uid, 0, Owner, Skill, 1, Motion, default, new System.Numerics.Vector3(0, -1, 0), default, 1f, false, false, 0, null)));

    void Damage(long uid, bool server, System.Numerics.Vector3 from) => layer.Tracker.Events.Enqueue(new SkillDamageEvent(0, new SkillDamage
    {
        Mode = 0, OwnerId = Owner, SkillId = Skill, Level = 1, CastUid = uid, Motion = Motion, AttackPoint = 0,
        Position = new Vector3S((short)from.X, (short)from.Y, (short)from.Z), MagicDirection = new System.Numerics.Vector3(0, -1, 0),
        FromServer = server,
        Projectiles = new List<SkillDamageTarget> { new(uid * 10 + 1, A, 0, new[] { new SkillDamageLink(uid * 10 + 2, B, 1, 1) }) },
    }));

    async System.Threading.Tasks.Task Run()
    {
        Check(npcMagics != null, "the layer keeps no magics for owners other than players (RemoteLayer.npcMagics)");
        var at0 = new System.Numerics.Vector3(0, 0, 0);
        var atA = new System.Numerics.Vector3(0, -200, 0);
        var atB = new System.Numerics.Vector3(250, -200, 0);
        Add(Owner, OwnerNpc, at0);
        Add(A, TargetNpc, atA);
        Add(B, TargetNpc, atB);
        await Frame();
        await Frame();
        if (npcs.PoseOf(Owner) is not { } op || npcs.PoseOf(A) is not { } pa || npcs.PoseOf(B) is not { } pb)
        {
            Done("the npcs were not added");
            return;
        }

        // the server packet: started at once, from Position along MagicDirection
        Cast(701);
        await Frame();
        Check(npcs.StateOf(Owner) == 0x10, $"the cast left the owner in {npcs.StateOf(Owner)}, not 0x10");
        var from = op.Pos + new System.Numerics.Vector3(0, 0, 80);
        int made0 = Counter("NpcMagicsMade"), end0 = Counter("NpcMagicEndEffects");
        Damage(701, true, from);
        await Frame();
        var ms = Magics();
        int made = Counter("NpcMagicsMade") - made0;
        Check(made == 2 && ms.Count == 2, $"the server packet made {made} magics, {ms.Count} kept, not the root and its link");
        object root = ms.Count > 0 ? ms[0] : null, link = ms.Count > 1 ? ms[1] : null;
        if (root == null || link == null) { Done("no npc magics"); return; }
        var start = F<System.Numerics.Vector3>(root, "StartPoint");
        var tables = Ms2.Ui.GameTables.Shared(PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage);
        var attack = tables.Skills.GetSkillData(Skill).GetLevelData(1).Motions[Motion].Attacks[0];
        var row = tables.MagicPaths.Get(attack.MagicPathId, 0);
        var want = Ms2.Ui.Hud.OwnTagMagics.StartPoint(row, new System.Numerics.Vector3(0, -1, 0), new System.Numerics.Vector3((short)from.X, (short)from.Y, (short)from.Z));
        Check(System.Numerics.Vector3.Distance(start, want) < 1f, $"the root starts at {start}, not the packet's Position {from} with the row's fire offset {want}");
        Check(!F<bool>(root, "Waiting") && F<bool>(link, "Waiting") && F<int>(link, "TargetId") == B,
            $"the root waits {F<bool>(root, "Waiting")}, the link waits {F<bool>(link, "Waiting")} on {F<int>(link, "TargetId")}");
        await Until(() => F<System.Numerics.Vector3>(root, "Current") != start || !Magics().Contains(root), 2f);
        var p1 = F<System.Numerics.Vector3>(root, "Current");
        await Frame();
        await Frame();
        var p2 = F<System.Numerics.Vector3>(root, "Current");
        var step = p2 - start;
        Check(step.Y < -1f && System.MathF.Abs(step.X) < 0.2f * -step.Y,
            $"the root flew {start} -> {p1} -> {p2}, not along MagicDirection (0, -1, 0) toward its target");
        bool sceneShown = false;
        await Until(() =>
        {
            sceneShown |= ScenesShown() > 0;
            return !Magics().Contains(root);
        }, 10f);
        Check(sceneShown, "the root's scene effect (its arrow effect) never showed");
        Check(!Magics().Contains(root), "the root never ended");
        var rootEnd = F<System.Numerics.Vector3>(root, "Current");
        Check(System.Numerics.Vector2.Distance(new(rootEnd.X, rootEnd.Y), new(pa.Pos.X, pa.Pos.Y)) < 150f,
            $"the root ended at {rootEnd}, not at its target {pa.Pos}");
        int ends = Counter("NpcMagicEndEffects") - end0;
        Check(ends == 1, $"the root's end played {ends} end effects, not its effectRemain");
        // the bounce: the link starts from the root's end point toward the second target
        Check(!F<bool>(link, "Waiting") && Magics().Contains(link), $"the link did not start at the root's end (waits {F<bool>(link, "Waiting")})");
        var linkStart = F<System.Numerics.Vector3>(link, "StartPoint");
        Check(System.Numerics.Vector3.Distance(linkStart, rootEnd) < 1f, $"the link starts at {linkStart}, not the root's end {rootEnd}");
        await Until(() => !Magics().Contains(link), 10f);
        var linkEnd = F<System.Numerics.Vector3>(link, "Current");
        Check(!Magics().Contains(link) && System.Numerics.Vector2.Distance(new(linkEnd.X, linkEnd.Y), new(pb.Pos.X, pb.Pos.Y)) < 150f,
            $"the link ended at {linkEnd}, not at the second target {pb.Pos}");
        int allEnds = Counter("NpcMagicEndEffects") - end0;
        Check(allEnds == 2, $"the root and link played {allEnds} end effects, not one each");
        await Until(() => npcs.StateOf(Owner) != 0x10, 10f);
        // a second, idle, before the next cast: the body back on its idle sequence (a cast of the same sequence on the frame
        // after the state left is not what this checks)
        { ulong idle = Time.GetTicksMsec(); await Until(() => Time.GetTicksMsec() - idle > 1000, 2f); }

        // a packet without bServer: the record keeps the root until the motion's attack point key
        bool keyed = false; double keyAt = -1;
        Cast(702);
        await Frame();
        ulong cast = Time.GetTicksMsec();
        // the cast sequence's keys and duration as the cast loop reads them (the model's Keys and Ends of the cast's sequence)
        List<(double time, string text)> keys = null;
        double duration = 0;
        if (typeof(NpcLayer).GetField("inst", Private)?.GetValue(npcs) is System.Collections.IDictionary insts && insts.Contains(Owner))
        {
            var i = insts[Owner];
            int seq = F<int>(i, "CastSeq");
            var model = F<object>(i, "Model");
            if (seq >= 0 && model != null && F<System.Collections.IDictionary>(model, "Keys") is { } all && all.Contains(seq))
            {
                keys = (List<(double time, string text)>)all[seq];
                var seqEnds = F<System.Collections.IDictionary>(model, "Ends");
                duration = seqEnds.Contains(seq) ? (((double EndKey, double Duration, bool Loops))seqEnds[seq]).Duration : double.PositiveInfinity;
            }
        }
        if (keys != null)
            foreach (var (t, text) in keys) if (text == "p0") { keyAt = t; keyed = true; break; }
        Check(keyed && keyAt < duration, $"the owner's cast sequence has no p0 key before its end {duration:0.00} s ({keys?.Count ?? 0} keys)");
        Damage(702, false, from);
        await Frame();
        var waiting = Magics();
        Check(waiting.Count == 2 && F<bool>(waiting[0], "Waiting"), $"a packet without bServer made {waiting.Count} magics, the root waiting {(waiting.Count > 0 && F<bool>(waiting[0], "Waiting"))}");
        double fired = -1;
        if (waiting.Count > 0)
        {
            var r2 = waiting[0];
            await Until(() => !F<bool>(r2, "Waiting") || !Magics().Contains(r2), 10f);
            fired = (Time.GetTicksMsec() - cast) / 1000.0;
            bool inState = npcs.StateOf(Owner) == 0x10;
            Check(!F<bool>(r2, "Waiting") && inState && System.Math.Abs(fired - keyAt) < 0.25,
                $"the waiting root started {fired:0.00} s into the cast (state {npcs.StateOf(Owner)}), not at its p0 key {keyAt:0.00} s");
        }
        // the local player's own packets: a bServer mode 0 of the own object id is handed to its own magics
        // (LiveSession.OwnServerMagics) and makes none on the players' path or this one; the echo of its own attack (bServer 0)
        // is dropped
        const int Self = 77;
        layer.Tracker.Entered(Self);
        int selfNpc = Counter("NpcMagicsMade"), selfPc = Counter("MagicsMade");
        foreach (bool fromServer in new[] { true, false })
            layer.Tracker.Events.Enqueue(new SkillDamageEvent(0, new SkillDamage
            {
                Mode = 0, OwnerId = Self, SkillId = Skill, Level = 1, CastUid = 703, Motion = Motion, AttackPoint = 0,
                Position = new Vector3S((short)from.X, (short)from.Y, (short)from.Z), MagicDirection = new System.Numerics.Vector3(0, -1, 0),
                FromServer = fromServer, Projectiles = new List<SkillDamageTarget> { new(7031, A, 0, System.Array.Empty<SkillDamageLink>()) },
            }));
        await Frame();
        Check(Counter("NpcMagicsMade") == selfNpc && Counter("MagicsMade") == selfPc,
            $"the own echo made {Counter("NpcMagicsMade") - selfNpc} npc-path and {Counter("MagicsMade") - selfPc} player-path magics");
        Check(layer.OwnServerPackets == 1, $"{layer.OwnServerPackets} own packets handed on, not the bServer one only");
        string perf = await Stress(from);
        Done($"{perf}; npc {OwnerNpc} skill {Skill} motion {Motion}: made {made}, end effects {allEnds}, root {start} -> {rootEnd}, link -> {linkEnd}, p0 at {keyAt:0.00} s of {duration:0.00}, fired {fired:0.00} s");
    }

    /// <summary>
    /// The cost of many npc magics at once (a boss room's worst case): <see cref="StressOwners"/> casting npcs, each with a
    /// server packet of <see cref="StressRoots"/> roots of two bounce links on far targets, so every magic flies for
    /// seconds. With the layer's own frame stopped (nothing else runs), its magic tick (TickRemoteMagics: the npc magics'
    /// flights, their scene effects' poses) is timed and its managed allocation counted per call over
    /// <see cref="StressFrames"/> frames after a warm-up, against the same with no magic.
    /// </summary>
    const int StressOwners = 16, StressRoots = 6, StressFrames = 120;

    async System.Threading.Tasks.Task<string> Stress(System.Numerics.Vector3 from)
    {
        var tick = typeof(RemoteLayer).GetMethod("TickRemoteMagics", Private);
        if (tick == null) return "no tick";
        var call = (System.Action<uint>)System.Delegate.CreateDelegate(typeof(System.Action<uint>), layer, tick);
        async System.Threading.Tasks.Task<(double Bytes, long MaxBytes, double Ms, double MaxMs, int Magics, double FrameMs, int Allocating)> Measure()
        {
            layer.SetProcess(false);
            for (int i = 0; i < 30; i++) { call((uint)Time.GetTicksMsec()); await Frame(); }
            long bytes = 0, maxBytes = 0; double ms = 0, maxMs = 0; int magics = 0, allocating = 0;
            long f0 = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < StressFrames; i++)
            {
                uint now = (uint)Time.GetTicksMsec();
                long b0 = System.GC.GetAllocatedBytesForCurrentThread();
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                call(now);
                double t = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                long b = System.GC.GetAllocatedBytesForCurrentThread() - b0;
                if (b > 0) allocating++;
                bytes += b; maxBytes = System.Math.Max(maxBytes, b); ms += t; maxMs = System.Math.Max(maxMs, t);
                await Frame();
            }
            double frameMs = System.Diagnostics.Stopwatch.GetElapsedTime(f0).TotalMilliseconds / StressFrames;
            var count = typeof(RemoteLayer).GetMethod("NpcMagicCount");
            for (int o = 0; o < StressOwners && count != null; o++) magics += (int)count.Invoke(layer, new object[] { 100 + o });
            layer.SetProcess(true);
            return ((double)bytes / StressFrames, maxBytes, ms / StressFrames, maxMs, magics, frameMs, allocating);
        }
        var idle = await Measure();
        // The flights run on the wall clock (Measure passes Time.GetTicksMsec(); the magic tick steps by its difference, no cap):
        // the targets give a flight of twice the window at 0.1 s a frame, so the flights outlast it while the runner averages
        // under 0.2 s a frame; the count assertion prints the seconds flown. A flight also ends by its row's LifeTime whatever
        // the distance: a row with a LifeTime under the window ends them early, which the count assertion below names.
        var tables = Ms2.Ui.GameTables.Shared(PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage);
        var row = tables.MagicPaths.Get(tables.Skills.GetSkillData(Skill).GetLevelData(1).Motions[Motion].Attacks[0].MagicPathId, 0);
        float windowSeconds = (StressFrames + 30 + 4) * 0.1f, reach = row.Velocity * windowSeconds * 2f;
        var far = new System.Numerics.Vector3(0, -System.MathF.Max(reach, 1000f), 0);
        GD.Print($"remote npc magic perf: row speed {row.Velocity:0} /s, life time {row.LifeTime:0.0} s; targets {-far.Y:0} away, a flight of {-far.Y / System.MathF.Max(row.Velocity, 1f):0.0} s against a window of {windowSeconds:0.0} s at 0.1 s a frame (wall clock)");
        Add(A, TargetNpc, far);
        Add(B, TargetNpc, far + new System.Numerics.Vector3(400, 0, 0));
        ulong flownFrom = Time.GetTicksMsec();
        for (int o = 0; o < StressOwners; o++)
            Add(100 + o, OwnerNpc, new System.Numerics.Vector3(-750 + 100 * o, 0, 0));
        await Frame();
        await Frame();
        for (int o = 0; o < StressOwners; o++)
        {
            int owner = 100 + o;
            long uid = 900 + o;
            layer.Tracker.Events.Enqueue(new SkillUsedEvent(0, new SkillUse(uid, 0, owner, Skill, 1, Motion, default,
                new System.Numerics.Vector3(0, -1, 0), default, 1f, false, false, 0, null)));
            var roots = new List<SkillDamageTarget>();
            for (int r = 0; r < StressRoots; r++)
                roots.Add(new(uid * 100 + r * 3, A, 0, new[] { new SkillDamageLink(uid * 100 + r * 3 + 1, B, 1, 1), new SkillDamageLink(uid * 100 + r * 3 + 2, A, 2, 2) }));
            var p = new System.Numerics.Vector3(-750 + 100 * o, 0, 80);
            layer.Tracker.Events.Enqueue(new SkillDamageEvent(0, new SkillDamage
            {
                Mode = 0, OwnerId = owner, SkillId = Skill, Level = 1, CastUid = uid, Motion = Motion, AttackPoint = 0,
                Position = new Vector3S((short)p.X, (short)p.Y, (short)p.Z), MagicDirection = new System.Numerics.Vector3(0, -1, 0),
                FromServer = true, Projectiles = roots,
            }));
        }
        await Frame();
        await Frame();
        var busy = await Measure();
        GD.Print($"remote npc magic perf: idle {idle.Bytes:0} B/call (max {idle.MaxBytes}, {idle.Allocating} of {StressFrames} calls allocate), "
            + $"{idle.Ms:0.000} ms (max {idle.MaxMs:0.000}), frame {idle.FrameMs:0.00} ms; {busy.Magics} npc magics of {StressOwners} owners: "
            + $"{busy.Bytes:0} B/call (max {busy.MaxBytes}, {busy.Allocating} of {StressFrames} calls allocate), {busy.Ms:0.000} ms "
            + $"(max {busy.MaxMs:0.000}), frame {busy.FrameMs:0.00} ms, scene effects shown {ScenesShown()}");
        Check(busy.Magics >= StressOwners * StressRoots, $"the stress kept {busy.Magics} npc magics in flight (row speed {row.Velocity:0} /s, life time {row.LifeTime:0.0} s, targets {-far.Y:0} away: "
            + $"{(Time.GetTicksMsec() - flownFrom) / 1000.0:0.0} s flown of a {-far.Y / System.MathF.Max(row.Velocity, 1f):0.0} s flight)");
        return $"{busy.Magics} magics: {busy.Bytes:0} B/call, {busy.Ms:0.000} ms/call";
    }

    void Done(string head)
    {
        GD.Print($"remote npc magic: {head}");
        GD.Print(fails.Count == 0 ? "remote npc magic: ok" : "remote npc magic: FAIL");
        foreach (var f in fails) GD.Print("  " + f);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
