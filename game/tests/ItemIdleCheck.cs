using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/item_idle.tscn) of the worn items' idle effects across the battle stance (FUN_141202bd0 /
/// FUN_141202d20, equipmodel.cpp:1113-1131; ItemEffect::Load, itemdatastruct.cpp:1609-1625):
/// <list type="bullet">
/// <item>a hat whose characterBattleIdle is another file (11300875) swaps its effect in the stance and back out of it;</item>
/// <item>a cape with only a characterBattleIdle (11850148) shows it in the stance only;</item>
/// <item>a cape whose two names are the same keeps the running effect nodes across the stance;</item>
/// <item>the stance set before the look is built, and a look built again in the stance, start the battle effect;</item>
/// <item>20 stance toggles leave the engine's node count where it was.</item>
/// <item>slot 0 (idle / battleIdle) hangs on the model's attach node, its parentNode looked up in the item's self nodes only
/// (FUN_141203570 / FUN_141203660, equipmodel.cpp:1241-1280; AttachToModelNode, nifeffectparam.cpp:1079-1112), and slot 1 finds
/// a node of an item's own skeleton (<see cref="Anchors"/>).</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class ItemIdleCheck : Node
{
    // items of both data sets: the hat's idle and battle effects differ (both on the head bone); the cape has a battle one
    // only; the other capes keep one effect
    const int Swaps = 11300875, BattleOnly = 11850148;
    static readonly int[] Keeps = { 11820009, 11820033, 11820045, 11820061, 11820069 };

    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"item idle: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static EquipItem Cape(int id) => new() { Id = id, Uid = id, Slot = EquipSlot.MT };
    static EquipItem Hat(int id) => new() { Id = id, Uid = id, Slot = EquipSlot.CP };

    /// <summary>The item's running slot 1 effect nodes (freed ones are renamed old_ first).</summary>
    static List<Node> Running(Node3D v, int id) => v.FindChildren($"itemfx_{id}_c_*", "", true, false).ToList();
    static string Names(List<Node> nodes) => string.Join(",", nodes.Select(n => (string)n.Name).OrderBy(n => n, StringComparer.Ordinal));

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var md = mb.LoadModel("male/m_body.nif");
        var applier = new EquipApplier(packs, mb);

        var v = mb.Build(md, "Male"); AddChild(v);
        applier.Apply(v, md, 0, new[] { Hat(Swaps) });
        await Settle();
        var idle = Running(v, Swaps);
        string idleNames = Names(idle);
        if (idle.Count == 0) { fails.Add($"hat {Swaps}: no idle effect node out of the stance"); return; }
        EquipApplier.SetBattleStance(v, true);
        await Settle();
        var battle = Running(v, Swaps);
        string battleNames = Names(battle);
        if (battle.Count == 0) fails.Add($"hat {Swaps}: no effect node in the stance");
        if (battleNames == idleNames) fails.Add($"hat {Swaps}: the stance kept the idle effect ({idleNames})");
        if (idle.Any(GodotObject.IsInstanceValid)) fails.Add($"hat {Swaps}: the idle effect nodes outlive the stance change");
        EquipApplier.SetBattleStance(v, false);
        await Settle();
        if (Names(Running(v, Swaps)) != idleNames) fails.Add($"hat {Swaps}: out of the stance {Names(Running(v, Swaps))}, not {idleNames}");

        // the stance before the look, and a look built again in the stance
        var early = mb.Build(md, "Male"); AddChild(early);
        EquipApplier.SetBattleStance(early, true);
        applier.Apply(early, md, 0, new[] { Hat(Swaps) });
        await Settle();
        if (Names(Running(early, Swaps)) != battleNames) fails.Add($"stance set before the look: {Names(Running(early, Swaps))}, not {battleNames}");
        EquipApplier.SetBattleStance(v, true);
        new EquipApplier(packs, mb).Apply(v, md, 0, new[] { Hat(Swaps) });
        await Settle();
        if (Names(Running(v, Swaps)) != battleNames) fails.Add($"look built again in the stance: {Names(Running(v, Swaps))}, not {battleNames}");
        EquipApplier.SetBattleStance(v, false);
        await Settle();
        if (Names(Running(v, Swaps)) != idleNames) fails.Add($"the rebuilt look out of the stance: {Names(Running(v, Swaps))}, not {idleNames}");

        // an item with a battle effect only
        var b = mb.Build(md, "Male"); AddChild(b);
        applier.Apply(b, md, 0, new[] { Cape(BattleOnly) });
        await Settle();
        int bOut = Running(b, BattleOnly).Count;
        EquipApplier.SetBattleStance(b, true);
        await Settle();
        int bIn = Running(b, BattleOnly).Count;
        EquipApplier.SetBattleStance(b, false);
        await Settle();
        int bBack = Running(b, BattleOnly).Count;
        if (bOut != 0 || bIn == 0 || bBack != 0) fails.Add($"cape {BattleOnly}: effect nodes out {bOut}, in the stance {bIn}, out again {bBack}");
        b.Free();

        // an item whose two effects are the same keeps its nodes
        int kept = 0;
        foreach (int id in Keeps)
        {
            var k = mb.Build(md, "Male"); AddChild(k);
            applier.Apply(k, md, 0, new[] { Cape(id) });
            await Settle();
            var before = Running(k, id);
            if (before.Count == 0) { k.Free(); continue; }
            EquipApplier.SetBattleStance(k, true);
            await Settle();
            var after = Running(k, id);
            if (!before.All(GodotObject.IsInstanceValid) || after.Count != before.Count || after.Except(before).Any())
                fails.Add($"cape {id}: the same effect in the stance was started again");
            kept++;
            k.Free();
        }
        if (kept == 0) fails.Add($"none of the kept capes {string.Join(" ", Keeps)} hangs an idle effect");

        // toggles leave no nodes behind
        await Settle();
        double nodes0 = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        for (int i = 0; i < 20; i++) { EquipApplier.SetBattleStance(v, i % 2 == 0); await Settle(); }
        await Settle();
        double nodes1 = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        if (nodes1 != nodes0) fails.Add($"20 stance toggles: node count {nodes0} -> {nodes1}");
        GD.Print($"item idle: idle [{idleNames}] battle [{battleNames}], kept capes {kept}, nodes {nodes0} -> {nodes1}");
        v.Free(); early.Free();
        await Anchors(packs, mb, md, fails);
        await EffectTextureSources(packs, mb, md, fails);
        WorkerLookupKeepsOutOfEffectBuilds(packs, mb, fails);
        await Strips(packs, mb, md, fails);
        await Crowd(packs, mb, md, fails);
        await SelfNodeParts(packs, mb, md, fails);
    }

    /// <summary>
    /// A nif asset draws only what the client collects for its self node (ModelData.SelfCollected; FUN_141422110,
    /// itemugcmesh.cpp:293-318, attached by CNifModel::vfunc_12/13, nifmodel.cpp:232-290). A dress whose CL and PA assets name
    /// the same nif (12200368, 12200024) draws each of its meshes once, the CL asset the CL meshes and the PA asset the PA mesh;
    /// before, each asset drew the whole file, so every mesh was drawn twice. Also times the equip of the two dresses on four
    /// players (the equip cost of the self node walk).
    /// </summary>
    async System.Threading.Tasks.Task SelfNodeParts(PackSet packs, ModelBuilder mb, Ms2.Formats.Model.ModelData md, List<string> fails)
    {
        var report = new List<string>();
        foreach (int id in new[] { 12200368, 12200024 })
        {
            var v = mb.Build(md, "Male"); AddChild(v);
            new EquipApplier(packs, mb).Apply(v, md, 0, new[] { new EquipItem { Id = id, Uid = id, Slot = EquipSlot.CL } });
            await Settle();
            var names = v.FindChildren($"eq{id}*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()
                .Select(m => m.HasMeta("mesh") ? (string)m.GetMeta("mesh") : m.Name.ToString()).ToList();
            var twice = names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            if (names.Count == 0) fails.Add($"dress {id}: draws no mesh");
            if (twice.Count > 0) fails.Add($"dress {id}: meshes drawn more than once: {string.Join(" ", twice)} (of {names.Count})");
            report.Add($"{id}:{names.Count}[{string.Join(",", names)}]");
            v.Free();
        }
        var wear = new[] { new EquipItem { Id = 12200368, Uid = 12200368, Slot = EquipSlot.CL } };
        var warm = mb.Build(md, "Male"); AddChild(warm);
        new EquipApplier(packs, mb).Apply(warm, md, 0, wear);
        warm.Free();
        var crowd = new Node3D { Name = "crowd_self" }; AddChild(crowd);
        var models = new List<Node3D>();
        for (int i = 0; i < 4; i++) { var m = mb.Build(md, "Male"); crowd.AddChild(m); models.Add(m); }
        var applier = new EquipApplier(packs, mb);
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var m in models) applier.Apply(m, md, 0, wear);
        sw.Stop();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - b0;
        crowd.Free();
        GD.Print($"item idle: self node parts {string.Join(" ", report)}; dress crowd 4 equips {sw.Elapsed.TotalMilliseconds / 4:0.00} ms, {bytes / 4 / 1024.0:0.0} KB each");
    }

    /// <summary>Four players wearing the swoosh hat, cape and dagger: the equip cost of each (after one warm-up equip loads the
    /// scenes) and the main thread's bytes per frame while their swooshes run (no allocation per frame).</summary>
    async System.Threading.Tasks.Task Crowd(PackSet packs, ModelBuilder mb, Ms2.Formats.Model.ModelData md, List<string> fails)
    {
        var wear = new[]
        {
            new EquipItem { Id = 11304807, Uid = 11304807, Slot = EquipSlot.CP }, new EquipItem { Id = 11850165, Uid = 11850165, Slot = EquipSlot.MT },
            new EquipItem { Id = 13100013, Uid = 13100013, Slot = EquipSlot.RH },
        };
        var warm = mb.Build(md, "Male"); AddChild(warm);
        new EquipApplier(packs, mb).Apply(warm, md, 0, wear);
        await Settle();
        warm.Free();
        var crowd = new Node3D { Name = "crowd" }; AddChild(crowd);
        var models = new List<Node3D>();
        for (int i = 0; i < 4; i++) { var m = mb.Build(md, "Male"); crowd.AddChild(m); models.Add(m); }
        var applier = new EquipApplier(packs, mb);
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var m in models) applier.Apply(m, md, 0, wear);
        sw.Stop();
        long equipBytes = GC.GetAllocatedBytesForCurrentThread() - b0;
        await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
        int swooshes = crowd.FindChildren("itemfx_*", "", true, false).OfType<SwooshEffect>().Count();
        ulong f0 = Engine.GetProcessFrames();
        long a0 = GC.GetAllocatedBytesForCurrentThread();
        int laid0 = SwooshEffect.Laid;
        await ToSignal(GetTree().CreateTimer(2.0), SceneTreeTimer.SignalName.Timeout);
        long frameBytes = GC.GetAllocatedBytesForCurrentThread() - a0;
        ulong frames = Engine.GetProcessFrames() - f0;
        int laid = SwooshEffect.Laid - laid0;
        crowd.Free();
        GD.Print($"item idle crowd: 4 equips {sw.Elapsed.TotalMilliseconds / 4:0.00} ms, {equipBytes / 4 / 1024.0:0.0} KB each; {swooshes} swooshes, " +
            $"{laid} strips laid over {frames} frames, {(frames == 0 ? 0 : frameBytes / (double)frames):0.0} B/frame");
        if (swooshes == 0 || laid == 0) fails.Add($"crowd: {swooshes} swooshes, {laid} strips laid");
    }

    /// <summary>
    /// The swoosh and chaoslight parts of item idle effects are made as for any target (EquipApplier.StripOrLight), items of
    /// both data sets: a hat's slot 1 swoosh whose trail nodes are an effect nif's (rudolph hat), a cape's slot 1 swoosh
    /// (moon rabbit cape), a cape's slot 0 swoosh on its own kfm bones (valentine cape) and a dagger's slot 0 swoosh on the
    /// nif hung on its Point01 (khanjar): each swoosh finds both trail nodes and lays a strip. A guide weapon's battle stance
    /// chaoslight puts its layers on the owner's meshes in the stance only. Before, no such node was made.
    /// </summary>
    async System.Threading.Tasks.Task Strips(PackSet packs, ModelBuilder mb, Ms2.Formats.Model.ModelData md, List<string> fails)
    {
        var rows = new (int Id, EquipSlot Slot, string Prefix, bool Stance)[]
        {
            (11304807, EquipSlot.CP, "c", false), (11850165, EquipSlot.MT, "c", false),
            (11820023, EquipSlot.MT, "i", false), (13100013, EquipSlot.RH, "i", true),
        };
        int laid0 = SwooshEffect.Laid;
        var report = new List<string>();
        foreach (var (id, slot, prefix, stance) in rows)
        {
            var owner = new Node3D { Name = $"owner_{id}" }; AddChild(owner);
            var m = mb.Build(md, "Male"); owner.AddChild(m);
            var applier = new EquipApplier(packs, mb);
            if (stance) EquipApplier.SetBattleStance(m, true);
            applier.Apply(m, md, 0, new[] { new EquipItem { Id = id, Uid = id, Slot = slot } });
            await Settle();
            await ToSignal(GetTree().CreateTimer(0.4), SceneTreeTimer.SignalName.Timeout);
            var made = m.FindChildren($"itemfx_{id}_{prefix}_*", "", true, false).OfType<SwooshEffect>().ToList();
            if (made.Count == 0) fails.Add($"item {id}: no swoosh made (applier made {applier.IdleSwooshes}, open {applier.IdleEffectsOpen})");
            else if (made.Any(s => !s.Tracking)) fails.Add($"item {id}: {made.Count(s => !s.Tracking)} of {made.Count} swooshes found no trail nodes");
            report.Add($"{id}:{made.Count}");
            owner.Free();
        }
        if (SwooshEffect.Laid == laid0) fails.Add("no item swoosh laid a strip");

        const int Guide = 18100030;
        var o = new Node3D { Name = $"owner_{Guide}" }; AddChild(o);
        var w = mb.Build(md, "Male"); o.AddChild(w);
        var ap = new EquipApplier(packs, mb);
        ap.Apply(w, md, 0, new[] { new EquipItem { Id = Guide, Uid = Guide, Slot = EquipSlot.RH } });
        await Settle();
        int outOf = w.FindChildren($"itemfx_{Guide}_c_*", "", true, false).OfType<ChaosLightEffect>().Count();
        EquipApplier.SetBattleStance(w, true);
        // its start delay is 0.05 s and its life 0.41 s: the layers are read on every frame until a light holds some (it has
        // started) or 3 s pass, not after a wall timer that a slow frame overruns
        int lightCount = 0, layers = 0;
        ulong until = Time.GetTicksMsec() + 3000;
        while (layers == 0 && Time.GetTicksMsec() < until)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var lights = w.FindChildren($"itemfx_{Guide}_c_*", "", true, false).OfType<ChaosLightEffect>().ToList();
            lightCount = Math.Max(lightCount, lights.Count);
            layers = lights.Sum(l => l.LayerCount);
        }
        if (outOf != 0 || lightCount == 0 || layers == 0) fails.Add($"guide weapon {Guide}: chaoslights out of the stance {outOf}, in it {lightCount} with {layers} layers");
        o.Free();
        GD.Print($"item idle: swooshes {string.Join(" ", report)}, laid {SwooshEffect.Laid - laid0}; guide chaoslights {lightCount}, layers {layers}");
    }

    /// <summary>
    /// Where an item's effect hangs, items of both data sets: its slot (0: idle / battleIdle, prefix itemfx_{id}_i_; 1:
    /// characterIdle, itemfx_{id}_c_), the node it hangs on (null: the model's attach node, {prefix}host; else the
    /// {prefix}node_{name} made for the item's node of that name), whether that node is a bone of the item's own skeleton (a
    /// kfm), a mesh of the weapon it must hang under (the effect follows the weapon to the hand), the body bone it must be near
    /// (within <see cref="NearDistance"/>; null: not checked), and whether it plays out of the stance and in it. Before slot 0 was hung, no row of
    /// slot 0 had a node; the slot 1 wing row and the attach type 2 row were counted open (IdleEffectsOpen) and hung nothing.
    /// </summary>
    static readonly (int Id, EquipSlot Slot, int Fx, string Node, bool OwnBone, bool UnderWeapon, string Near, bool Out, bool In)[] Rows =
    {
        // the frozen hat: parentNode "Bip01 Head" is a body bone, not under the attach node, so the attach node at the head
        (11301534, EquipSlot.CP, 0, null, false, false, "Bip01 Head", true, true),
        // the flame sword: battleIdle only; parentNode its kfm's name, outside its self node Move_Point01: the attach node
        (15000013, EquipSlot.RH, 0, null, false, false, "Weapon_Back_R_Point", false, true),
        // the khanjar (kfm): its self node Point01, a bone of its own skeleton
        (13100013, EquipSlot.RH, 0, "Point01", true, false, null, true, true),
        // the dark lama staff (rigid, self node the nif's root): Effect_Dummy01 under it, on the weapon's mesh
        (15200010, EquipSlot.RH, 0, "Effect_Dummy01", false, true, null, true, true),
        // the balrog shield (rigid): its self node Point01, on the shield's mesh
        (14100134, EquipSlot.LH, 0, "Point01", false, true, null, true, true),
        // the dark fantasy mantle (kfm): the wings' end bones of its own skeleton
        (11850257, EquipSlot.MT, 0, "MT_Wing_R06", true, false, null, true, true),
        (11850257, EquipSlot.MT, 0, "MT_Wing_L06", true, false, null, true, true),
        // slot 1 on the owner's graph: the floria fairy mantle's wing bones, its own skeleton's
        (11850083, EquipSlot.MT, 1, "Wing_Bone01", true, false, null, true, true),
        // attach type 2 (attachType "Mesh"): the pumpkin hat's slot 1 effect at its mesh CP, on the mesh's parent at the
        // mesh's own transform, the part's own transform dropped (<see cref="MeshAnchor"/>). No body bone check: CP is a rigid
        // mesh on the head's attach node at its own local transform, which puts its node 80.5 from the head bone, so the
        // check is the mesh's place, not a distance
        (11300942, EquipSlot.CP, 1, MeshPrefix + "CP", false, false, null, true, true),
        // a replace="1" item has no attach node (CNifModel::vfunc_13): slot 0 on the owner's graph, the valentine gloves'
        // parentNode a body bone. Before, its slot 0 was counted open and hung nothing
        (11620023, EquipSlot.GL, 0, BodyPrefix + "Weapon_Hand_L_Point", false, false, "Weapon_Hand_L_Point", true, true),
        // Empty.nif (no mesh): the attach node is still made on the target node (CNifModel::vfunc_12). Before, nothing hung
        (11120351, EquipSlot.EY, 0, null, false, false, "Bip01 Head", true, true),
    };
    /// <summary>A row node of a part on the owner's graph at a body bone (the anchor {prefix}attach on that bone).</summary>
    const string BodyPrefix = "body:";
    /// <summary>A row node of an attach type 2 part: the mesh it sits at (the anchor {prefix}mesh_{name}).</summary>
    const string MeshPrefix = "mesh:";
    const float NearDistance = 45;
    /// <summary>The frozen hat: its idle and battleIdle are the same file, so the stance keeps the running effect (bKeep, m_bFlagA).</summary>
    const int SameIdleNames = 11301534;

    async System.Threading.Tasks.Task Anchors(PackSet packs, ModelBuilder mb, Ms2.Formats.Model.ModelData md, List<string> fails)
    {
        foreach (var row in Rows)
        {
            var v = mb.Build(md, "Male"); AddChild(v);
            var applier = new EquipApplier(packs, mb);
            applier.Apply(v, md, 0, new[] { new EquipItem { Id = row.Id, Uid = row.Id, Slot = row.Slot } });
            await Settle();
            string what = $"{row.Id} slot {row.Fx} {row.Node ?? "attach node"}";
            string outcome = Anchor(v, row, out var outNodes);
            if (row.Out && outcome != null) fails.Add($"{what} out of the stance: {outcome}");
            if (!row.Out && outNodes.Count > 0) fails.Add($"{what}: {outNodes.Count} effect nodes out of the stance, it has a battle effect only");
            EquipApplier.SetBattleStance(v, true);
            await Settle();
            string inStance = Anchor(v, row, out var inNodes);
            if (row.In && inStance != null) fails.Add($"{what} in the stance: {inStance}");
            if (!row.In && inNodes.Count > 0) fails.Add($"{what}: {inNodes.Count} effect nodes in the stance, it has no battle effect");
            if (row.Id == SameIdleNames && !outNodes.All(n => GodotObject.IsInstanceValid(n) && !n.IsQueuedForDeletion()))
                fails.Add($"{what}: the stance started the same effect again");
            // out of the stance again: the battle effect is released (FUN_141203660) unless the two names are the same
            EquipApplier.SetBattleStance(v, false);
            await Settle();
            string back = Anchor(v, row, out var backNodes);
            if (row.Out && back != null) fails.Add($"{what} out of the stance again: {back}");
            if (!row.Out && backNodes.Count > 0) fails.Add($"{what}: {backNodes.Count} effect nodes out of the stance again, the battle effect stays");
            if (row.Id == SameIdleNames && !inNodes.All(n => GodotObject.IsInstanceValid(n) && !n.IsQueuedForDeletion()))
                fails.Add($"{what}: leaving the stance started the same effect again");
            GD.Print($"{what}: out {outcome ?? "ok"} ({outNodes.Count} nodes), in {inStance ?? "ok"} ({inNodes.Count} nodes), out again {back ?? "ok"} ({backNodes.Count} nodes), open {applier.IdleEffectsOpen}");
            v.Free();
        }
    }

    /// <summary>Null when the row's effect hangs where it must, else what is wrong; <paramref name="nodes"/> the slot's nodes.</summary>
    static string Anchor(Node3D v, (int Id, EquipSlot Slot, int Fx, string Node, bool OwnBone, bool UnderWeapon, string Near, bool Out, bool In) row, out List<Node> nodes)
    {
        string prefix = $"itemfx_{row.Id}_{(row.Fx == 0 ? "i" : "c")}_";
        nodes = v.FindChildren(prefix + "*", "", true, false).ToList();
        string mesh = row.Node != null && row.Node.StartsWith(MeshPrefix, StringComparison.Ordinal) ? row.Node[MeshPrefix.Length..] : null;
        string bodyBone = row.Node != null && row.Node.StartsWith(BodyPrefix, StringComparison.Ordinal) ? row.Node[BodyPrefix.Length..] : null;
        var body = v.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);
        string anchorName = row.Node == null ? prefix + "host"
            : mesh != null ? (prefix + "mesh_" + mesh).ValidateNodeName()
            : bodyBone != null ? prefix + "attach" : (prefix + "node_" + row.Node).ValidateNodeName();
        var anchor = nodes.OfType<Node3D>().FirstOrDefault(n => n.Name == anchorName);
        if (anchor == null) return $"no {anchorName} ({nodes.Count} nodes: {Names(nodes)})";
        if (bodyBone != null && !(anchor is BoneAttachment3D bb && bb.GetParent() == body && bb.BoneName == bodyBone))
            return $"{anchorName} is not on the body bone {bodyBone} ({anchor.GetType().Name} under {anchor.GetParent()?.Name})";
        // the effect: a child of the anchor that is not another anchor (a separate node holds one)
        if (!anchor.GetChildren().Any(c => !((string)c.Name).StartsWith(prefix + "node_", StringComparison.Ordinal)))
            return $"{anchorName} holds no effect";
        if (mesh != null && MeshAnchor(v, row.Id, mesh, anchor) is { } wrong) return wrong;
        if (row.OwnBone && !(anchor is BoneAttachment3D ba && ba.GetParent() is Skeleton3D own && own != body && ba.BoneName == row.Node))
            return $"{anchorName} is not on the item's own bone {row.Node} ({anchor.GetType().Name} under {anchor.GetParent()?.Name})";
        if (row.UnderWeapon)
        {
            Node up = anchor.GetParent();
            while (up != null && !(up is MeshInstance3D && ((string)up.Name).StartsWith($"eq{row.Id}_", StringComparison.Ordinal))) up = up.GetParent();
            if (up == null) return $"{anchorName} is not under the weapon's mesh";
        }
        if (row.Near != null)
        {
            int nb = ModelBuilder.FindBone(body, row.Near);
            if (nb < 0) return $"the body has no {row.Near}";
            var at = (body.GlobalTransform * body.GetBoneGlobalPose(nb)).Origin;
            float d = anchor.GlobalPosition.DistanceTo(at);
            if (d > NearDistance) return $"{anchorName} is {d:0.#} from {row.Near} (more than {NearDistance})";
        }
        return null;
    }

    /// <summary>Null when an attach type 2 anchor sits where the item's mesh <paramref name="mesh"/> is (same parent, same
    /// local transform) and its effect has no transform of its own (only the Z-up turn every effect nif root carries).</summary>
    static string MeshAnchor(Node3D v, int id, string mesh, Node3D anchor)
    {
        var mi = v.FindChildren($"eq{id}_*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()
            .FirstOrDefault(m => m.HasMeta("mesh") && (string)m.GetMeta("mesh") == mesh);
        if (mi == null) return $"the item has no mesh {mesh}";
        if (anchor.GetParent() != mi.GetParent()) return $"{anchor.Name} is under {anchor.GetParent()?.Name}, the mesh {mesh} under {mi.GetParent()?.Name}";
        if (!anchor.Transform.IsEqualApprox(mi.Transform)) return $"{anchor.Name} is at {anchor.Transform}, the mesh {mesh} at {mi.Transform}";
        var fx = anchor.GetChildren().OfType<Node3D>().FirstOrDefault();
        var own = Ms2Godot.Ui.EffectNif.ZUp.AffineInverse();
        if (fx == null || !fx.Transform.IsEqualApprox(own)) return $"{anchor.Name}'s effect keeps a transform of its own ({fx?.Transform})";
        return null;
    }

    /// <summary>
    /// An effect nif's texture names resolve as the client resolves them (CFileSystem::FindTexturePath, filesystem.cpp:708-747:
    /// the nif's folder, then the effect folder's textures/, FUN_14039ee50, filesystem.cpp:1351-1378): the floria fairy
    /// mantle's slot 1 wing effect draws its additive planes with 11850083_c_mtfloriafairy_s.dds from the effect textures
    /// (DXT5, with alpha), not the item's own file of that name (item_mantle, DXT1 without alpha), which drew a white quad.
    /// Before, the builder's archive order (the item archive first, the effect archive last) took the item's file.
    /// The textures table holds the files at any depth under textures/ (FUN_14039ee50): the seagull fishing rod's effect
    /// draws textures/bg/19000069_fishingrod069_s.dds, not the model textures' bg_map file of that name (other bytes). Before,
    /// only textures/ itself was looked in, so the name fell back to the archive order and took the bg_map file.
    /// A row with an item id hangs that item's effect; a row with id 0 builds the effect nif <c>Nif</c> itself (as EffectNif
    /// does) and looks at every mesh of it (<c>Mesh</c> null).
    /// </summary>
    static readonly (int Id, EquipSlot Slot, string Nif, string Mesh, string Entry, string NotEntry)[] EffectTextures =
    {
        (11850083, EquipSlot.MT, null, "Plane02", "textures/11850083_c_mtfloriafairy_s.dds", "item_mantle/11850083_c_mtfloriafairy_s.dds"),
        (0, default, "item/fishingrod/eff_fishingrod_seagull_rod.nif", null, "textures/bg/19000069_fishingrod069_s.dds", "bg_map/19000069_fishingrod069_s.dds"),
    };
    const string EffectArchive = "Resource/Model/Effect", ItemTextures = "Resource/Model/Textures";

    async System.Threading.Tasks.Task EffectTextureSources(PackSet packs, ModelBuilder mb, Ms2.Formats.Model.ModelData md, List<string> fails)
    {
        if (!mb.TextureArchives.Contains(EffectArchive)) mb.TextureArchives = mb.TextureArchives.Append(EffectArchive).ToArray();
        foreach (var (id, slot, nif, meshName, entry, notEntry) in EffectTextures)
        {
            string what = id != 0 ? $"effect texture {id}" : $"effect texture {nif}";
            if (!packs.Exists(EffectArchive, entry) || nif != null && !packs.Exists(EffectArchive, nif)) { GD.Print($"{what}: no {entry} in this data, skipped"); continue; }
            Node3D v;
            List<MeshInstance3D> meshes;
            if (id != 0)
            {
                v = mb.Build(md, "Male"); AddChild(v);
                new EquipApplier(packs, mb).Apply(v, md, 0, new[] { new EquipItem { Id = id, Uid = id, Slot = slot } });
                await Settle();
                meshes = v.FindChildren($"itemfx_{id}_*", "", true, false).SelectMany(n => n.FindChildren(meshName, "MeshInstance3D", true, false))
                    .Concat(v.FindChildren($"itemfx_{id}_*", "MeshInstance3D", true, false).Where(n => n.Name == meshName))
                    .OfType<MeshInstance3D>().Distinct().ToList();
            }
            else
            {
                var fmd = ModelBuilder.Read(Ms2.Formats.Nif.NifFile.Load(mb.Spec, packs.Read(EffectArchive, nif)), EffectArchive + "/" + nif);
                v = mb.BuildEffect(fmd, System.IO.Path.GetFileNameWithoutExtension(nif), nif); AddChild(v);
                await Settle();
                meshes = v.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().ToList();
            }
            var want = mb.TextureEntry(EffectArchive, entry);
            var notWant = mb.TextureEntry(ItemTextures, notEntry);
            if (meshes.Count == 0) fails.Add($"{what}: no effect mesh {meshName}");
            int drawn = 0;
            foreach (var mi in meshes)
            {
                var used = Textures(mi);
                bool has = want != null && used.Contains(want);
                if (has) drawn++;
                GD.Print($"{what} {mi.Name}: {used.Count} textures, the effect file {(has ? "used" : "not used")}, the other file {(notWant != null && used.Contains(notWant) ? "used" : "not used")}");
                if (meshName != null && !has) fails.Add($"{what} {mi.Name}: does not draw {EffectArchive}/{entry}");
                if (notWant != null && used.Contains(notWant)) fails.Add($"{what} {mi.Name}: draws {ItemTextures}/{notEntry}");
            }
            if (meshName == null && meshes.Count > 0 && drawn == 0) fails.Add($"{what}: no mesh draws {EffectArchive}/{entry}");
            v.Free();
        }
    }

    /// <summary>
    /// A worker's texture lookup (<see cref="ModelBuilder.FindQuiet"/>, the field and npc preps on the shared builder) never
    /// takes an effect nif's folder while the main thread builds that effect: the floria fairy texture name resolves to the
    /// effect folder's file inside the effect's build and to another file outside it, and a worker asks for it the whole
    /// time. Before, the effect folder was builder state FindQuiet read, so a worker's lookup during a build took it.
    /// </summary>
    static void WorkerLookupKeepsOutOfEffectBuilds(PackSet packs, ModelBuilder mb, List<string> fails)
    {
        const string Nif = "item/specialskin/floriafairy/eff_floriafairy_mantle_idle_01.nif", Name = "11850083_c_mtfloriafairy_s.dds";
        if (!packs.Exists(EffectArchive, Nif)) { GD.Print("worker lookup: no floria fairy effect in this data, skipped"); return; }
        if (!mb.TextureArchives.Contains(EffectArchive)) mb.TextureArchives = mb.TextureArchives.Append(EffectArchive).ToArray();
        var plain = mb.FindQuiet(Name);
        if (mb.FindTexture(Name, false, "item/specialskin/floriafairy/") == plain) { GD.Print("worker lookup: the name resolves the same in the effect, skipped"); return; }
        var fmd = ModelBuilder.Read(Ms2.Formats.Nif.NifFile.Load(mb.Spec, packs.Read(EffectArchive, Nif)), EffectArchive + "/" + Nif);
        var state = new int[3];     // started, done, wrong
        var worker = System.Threading.Tasks.Task.Run(() =>
        {
            System.Threading.Volatile.Write(ref state[0], 1);
            while (System.Threading.Volatile.Read(ref state[1]) == 0)
                if (mb.FindQuiet(Name) != plain) System.Threading.Interlocked.Increment(ref state[2]);
        });
        while (System.Threading.Volatile.Read(ref state[0]) == 0) System.Threading.Thread.Yield();
        for (int i = 0; i < 40; i++) mb.BuildEffect(fmd, "race", Nif).Free();
        System.Threading.Volatile.Write(ref state[1], 1);
        worker.Wait();
        GD.Print($"worker lookup: {state[2]} lookups took the effect's folder during 40 effect builds");
        if (state[2] > 0) fails.Add($"worker lookup: {state[2]} FindQuiet calls during effect builds took the effect nif's folder");
    }

    /// <summary>The textures a mesh's materials hold (every texture parameter of a shader material, a standard one's maps).</summary>
    static HashSet<Texture2D> Textures(MeshInstance3D mi)
    {
        var set = new HashSet<Texture2D>();
        var mats = new List<Material> { mi.MaterialOverride };
        for (int i = 0; i < mi.GetSurfaceOverrideMaterialCount(); i++) mats.Add(mi.GetSurfaceOverrideMaterial(i));
        if (mi.Mesh != null) for (int i = 0; i < mi.Mesh.GetSurfaceCount(); i++) mats.Add(mi.Mesh.SurfaceGetMaterial(i));
        foreach (var m in mats)
        {
            if (m is ShaderMaterial sm && sm.Shader != null)
                foreach (var u in sm.Shader.GetShaderUniformList())
                    if (sm.GetShaderParameter((string)u.AsGodotDictionary()["name"]).Obj is Texture2D t) set.Add(t);
            if (m is BaseMaterial3D bm && bm.AlbedoTexture is { } a) set.Add(a);
        }
        return set;
    }

    async System.Threading.Tasks.Task Settle()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
