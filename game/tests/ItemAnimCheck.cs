using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Worn item animations: an item nif's own transform controllers play on the worn model (the client updates them with the
/// scene graph, NiNode::UpdateDownwardPass, NiNode.cpp:194-203). Each item is worn on a male body; its meshes' box corners in
/// the world are read twice, 0.3 s apart. An animated item's moving node (the propeller's blade under CP01, saturn's ring under
/// CP_Titan, the rain cloud under CP) must move; a still item (a book) must not. Before the item clip, no worn item mesh
/// moved, so the moving rows failed. An item whose asset leaves ani unset and whose skin is weighted to its own bones keeps
/// them (the bunny ears, the dancing snake, the halloween spellbook): its meshes must sit near their target node and move;
/// before, they were bound to the body's bone 0. An item whose self node is not in its nif (cphalloween04) hangs nothing.
/// </summary>
public partial class ItemAnimCheck : Node
{
    /// <summary>An item, its slot, the mesh that must move (its node name past "eq{id}_", or its file name for a model that
    /// keeps its own skeleton; "*" any mesh; null when nothing of it may move; "-" when nothing of it is drawn), and the body
    /// node its meshes' middle must be near (null: not checked), or, for headwear that reaches up (Up), above: within
    /// <see cref="NearDistance"/> of it sideways and up to <see cref="UpDistance"/> over it.</summary>
    static readonly (int Id, EquipSlot Slot, string Moves, string Near, bool Up)[] Items =
    {
        (11300229, EquipSlot.CP, "Editable Mesh", null, false),       // cp propeller: the blade under CP01 spins (0.5 s loop)
        (11300208, EquipSlot.CP, "Editable Mesh", null, false),       // cp saturn: the ring under CP_Titan turns (3.17 s loop)
        (11300350, EquipSlot.CP, "Cloud", null, false),               // cp rain cloud: CP itself bobs (3.33 s loop)
        (14000001, EquipSlot.LH, null, null, false),                  // a book with no controller
        // ani unset, skins on their own bones, self node the nif's root: the ears flap, the snake sways, the book's pages turn
        (11300326, EquipSlot.CP, "CP", "Bip01 Head", true),           // black bunny ears (1.33 s loop): CP is 42.6 up the head bone, the ears 28.6 more
        (11300506, EquipSlot.CP, "*", "Bip01 Head", false),           // dancing snake (1.33 s loop)
        (14000107, EquipSlot.LH, "*", "Weapon_Back_B_Point", false),  // halloween spellbook (2 s loop), on its sheathed node
        (11304810, EquipSlot.CP, "-", null, false),                   // cphalloween04: no node named like its self node CP, nothing hung
    };
    const float NearDistance = 45, UpDistance = 100;

    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"item anim: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var md = mb.LoadModel("male/m_body.nif");
        foreach (var (id, slot, moves, near, up) in Items)
        {
            var v = mb.Build(md, "Male"); AddChild(v);
            new EquipApplier(packs, mb).Apply(v, md, 0, new[] { new EquipItem { Id = id, Uid = id, Slot = slot } });
            await Frames(2);
            var meshes = Worn(v, id);
            GD.Print($"{id}: {meshes.Count} meshes worn: {string.Join(", ", meshes.Select(Id))}");
            if (moves == "-") { if (meshes.Count > 0) fails.Add($"{id}: {meshes.Count} meshes worn, the client hangs none"); v.Free(); continue; }
            if (meshes.Count == 0) { fails.Add($"{id}: no mesh worn"); v.Free(); continue; }
            if (near != null)
            {
                var sk = v.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);
                int nb = ModelBuilder.FindBone(sk, near);
                var at = (sk.GlobalTransform * sk.GetBoneGlobalPose(nb)).Origin;
                var mid = meshes.SelectMany(Corners).Aggregate(Vector3.Zero, (x, y) => x + y) / (meshes.Count * 8);
                float dist = mid.DistanceTo(at), side = new Vector2(mid.X - at.X, mid.Z - at.Z).Length(), over = mid.Y - at.Y;
                GD.Print($"{id}: the meshes' middle {mid} is {dist:0.#} from {near} {at} ({side:0.#} sideways, {over:0.#} over it)");
                if (nb < 0) fails.Add($"{id}: the body has no {near}");
                else if (!up && dist > NearDistance) fails.Add($"{id}: the meshes' middle is {dist:0.#} from {near} (more than {NearDistance})");
                else if (up && (side > NearDistance || over <= 0 || over > UpDistance))
                    fails.Add($"{id}: the meshes' middle is {side:0.#} sideways of {near} and {over:0.#} over it (want at most {NearDistance} sideways, 0 to {UpDistance} over)");
            }
            var a = meshes.Select(Corners).ToList();
            await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
            var b = meshes.Select(Corners).ToList();
            bool anyMoved = false;
            for (int i = 0; i < meshes.Count; i++)
            {
                string name = Id(meshes[i]);
                float d = Moved(a[i], b[i]);
                GD.Print($"{id} {name}: corner 0 {a[i][0]} -> {b[i][0]}, the farthest corner moved {d:0.###}");
                if (moves == name && d < 0.5f) fails.Add($"{id}: {name} did not move ({d:0.###})");
                if (moves == "*") anyMoved |= d >= 0.5f;
                if (moves == null && d > 0.01f) fails.Add($"{id}: {name} moved {d:0.###} with no controller");
            }
            if (moves == "*" && !anyMoved) fails.Add($"{id}: no mesh moved");
            if (moves is not (null or "*") && !meshes.Any(m => Id(m) == moves)) fails.Add($"{id}: no mesh {moves}");
            v.Free();
        }
        await Stance(packs, mb, md, fails);
        await BlendHold(packs, mb, md, fails);
        await Cost(packs, mb, md, fails);
    }

    /// <summary>
    /// Weapons that are a model of their own move with the stance: the client re-parents the whole attach node onto the hand
    /// node (FUN_141201d50, equipmodel.cpp:931-965), whatever model hangs under it. The halloween spellbook (LH, keeps its own
    /// skeleton) is worn with a right hand weapon its pair is allowed with; a two-handed sword (kfm, on Weapon_Back_R_Point) and
    /// a bow (kfm, its left hand model on Weapon_Back_B_Point) alone. Each one's attach node must follow its sheathed node out of battle
    /// and its hand node in battle stance, its meshes moving with it, then come back. Before, only rigid meshes were bound into the rig: these
    /// stayed on the back (the spellbook and bow) or hung on no rig at all.
    /// </summary>
    async System.Threading.Tasks.Task Stance(PackSet packs, ModelBuilder mb, ModelData md, List<string> fails)
    {
        var table = Ms2.Ui.Skills.WeaponActionTable.Load(packs);
        var probe = new EquipApplier(packs, mb);
        int book = 14000107, bookType = probe.WeaponSubtype(book);
        int rh = new[] { 13200220, 13000029, 13100001, 13300001, 13400001 }
            .FirstOrDefault(r => probe.WeaponSubtype(r) is int t && t != 0 && table.IsAllowed(t, bookType));
        if (rh == 0) { fails.Add($"stance: no right hand weapon here takes the spellbook (type {bookType}) in its left hand"); return; }
        var cases = new (string Name, EquipItem[] Wear, int Id, string Sheathed, string Held)[]
        {
            ("spellbook", new[] { new EquipItem { Id = rh, Uid = rh, Slot = EquipSlot.RH }, new EquipItem { Id = book, Uid = book, Slot = EquipSlot.LH } },
                book, "Weapon_Back_B_Point", "Weapon_Hand_L_Point"),
            ("two-handed sword", new[] { new EquipItem { Id = 15000013, Uid = 15000013, Slot = EquipSlot.RH } }, 15000013, "Weapon_Back_R_Point", "Weapon_Hand_R_Point"),
            ("bow", new[] { new EquipItem { Id = 15300001, Uid = 15300001, Slot = EquipSlot.RH } }, 15300001, "Weapon_Back_B_Point", "Weapon_Hand_L_Point"),
        };
        foreach (var (name, wear, id, sheathed, held) in cases)
        {
            var v = mb.Build(md, "Male"); AddChild(v);
            new EquipApplier(packs, mb).Apply(v, md, 0, wear);
            await Frames(2);
            var sk = v.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);
            var meshes = v.FindChildren($"eq{id}_*attach", "", true, false)
                .SelectMany(n => n.FindChildren("*", "MeshInstance3D", true, false)).Cast<MeshInstance3D>()
                .Where(m => !m.Name.ToString().EndsWith("_shadow")).Distinct().ToList();
            var rig = EquipApplier.RigOf(v);
            if (meshes.Count == 0 || rig == null) { fails.Add($"stance {name} {id}: {meshes.Count} meshes, rig {(rig == null ? "none" : "set")}"); v.Free(); continue; }
            // the bone the meshes' attach node follows, and the meshes' middle in the world
            var att = meshes[0].FindParent($"eq{id}_*attach") as BoneAttachment3D;
            string On() => att?.BoneName ?? "";
            Vector3 Mid() => meshes.SelectMany(Corners).Aggregate(Vector3.Zero, (x, y) => x + y) / (meshes.Count * 8);
            string Bone(string node) => ModelBuilder.FindBone(sk, node) is int nb and >= 0 ? sk.GetBoneName(nb) : node;
            string on0 = On(); var mid0 = Mid();
            rig.SetState(true, true, force: true);
            await Frames(2);
            string on1 = On(); var mid1 = Mid();
            rig.SetState(false, true);
            await Frames(2);
            string on2 = On(); var mid2 = Mid();
            float moved = mid0.DistanceTo(mid1), back = mid0.DistanceTo(mid2);
            GD.Print($"stance {name} {id} ({meshes.Count} meshes): on {on0} -> battle on {on1}, the middle moved {moved:0.#} -> back on {on2}, {back:0.#} from where it was");
            if (on0 != Bone(sheathed)) fails.Add($"stance {name} {id}: out of battle on {on0}, not {sheathed}");
            if (on1 != Bone(held)) fails.Add($"stance {name} {id}: in battle stance on {on1}, not {held}");
            if (moved < 10) fails.Add($"stance {name} {id}: the meshes moved {moved:0.#} into battle stance");
            if (on2 != on0 || back > 0.5f) fails.Add($"stance {name} {id}: out of battle again on {on2}, {back:0.#} from where it was");
            v.Free();
        }
        // the equip cost on a 4-player crowd wearing the three cases, and the stance toggles' managed bytes
        var crowd = new List<Node3D>();
        for (int i = 0; i < 4; i++) { var v = mb.Build(md, $"Stance{i}"); AddChild(v); v.Position = new Vector3(i * 80, 0, 0); crowd.Add(v); }
        var applier = new EquipApplier(packs, mb);
        for (int w = 0; w < 3; w++) foreach (var v in crowd) applier.Apply(v, md, 0, cases[w % cases.Length].Wear);
        long eb0 = GC.GetAllocatedBytesForCurrentThread(), et0 = System.Diagnostics.Stopwatch.GetTimestamp();
        const int rounds = 5;
        for (int r = 0; r < rounds; r++)
            for (int i = 0; i < crowd.Count; i++) applier.Apply(crowd[i], md, 0, cases[(i + r) % cases.Length].Wear);
        var etook = System.Diagnostics.Stopwatch.GetElapsedTime(et0);
        long ebytes = GC.GetAllocatedBytesForCurrentThread() - eb0;
        GD.Print($"stance cost: equip {etook.TotalMilliseconds / (rounds * crowd.Count):0.00} ms and {ebytes / 1024.0 / (rounds * crowd.Count):0.0} KB per player");
        await Frames(2);
        var rigs = crowd.Select(EquipApplier.RigOf).Where(r => r != null).ToList();
        for (int k = 0; k < 4; k++) foreach (var r in rigs) r.SetState(k % 2 == 0, true);
        long sb0 = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < 100; k++) foreach (var r in rigs) r.SetState(k % 2 == 0, true);
        long sbytes = GC.GetAllocatedBytesForCurrentThread() - sb0;
        GD.Print($"stance cost: {rigs.Count} rigs toggled 100 times, {sbytes} managed bytes");
        if (sbytes > 0) fails.Add($"stance: toggling the stance allocates {sbytes} managed bytes");
        foreach (var v in crowd) v.Free();
    }

    /// <summary>
    /// A worn kfm model follows the body's sequences with its own kfm's transitions (CKfmModel's actor manager,
    /// NiActorManager.cpp:624). A BLEND holds the destination on its first frame while the source eases out
    /// (NiControllerSequence::StartBlend, NiControllerSequence.cpp:1096-1117) and plays it from that frame when the blend
    /// ends (:389-406). The pilot meow helmet (11300136, a kfm cap whose Idle_A and Attack_Idle_A change by a BLEND of 0.1 s;
    /// ItemKfmBlendSweepTests counts them all) follows a list of sequences; at each change whose transition is a BLEND the
    /// destination must stand at 0 with play speed 0 half way through the blend, and play on from 0 after it. Before, the
    /// destination played at once (crossfaded), so it stood past 0 half way through.
    /// </summary>
    async System.Threading.Tasks.Task BlendHold(PackSet packs, ModelBuilder mb, ModelData md, List<string> fails)
    {
        var v = mb.Build(md, "Holder"); AddChild(v);
        new EquipApplier(packs, mb).Apply(v, md, 0, new[] { new EquipItem { Id = 11300136, Uid = 11300136, Slot = EquipSlot.CP } });
        await Frames(2);
        var body = v.GetNode("Model");
        int blends = 0, others = 0;
        long bytes = 0; int follows = 0;
        foreach (string seq in new[] { "Idle_A", "Attack_Idle_A", "Idle_A", "Attack_Idle_A", "Idle_A" })
        {
            var before = EquipApplier.KfmStates(body).ToList();
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            EquipApplier.FollowKfms(body, "", "", seq, 1f);
            bytes += GC.GetAllocatedBytesForCurrentThread() - b0; follows++;
            var after = EquipApplier.KfmStates(body).ToList();
            float hold = 0;
            for (int i = 0; i < after.Count && i < before.Count; i++)
            {
                if (before[i].PlayingId < 0 || after[i].PlayingId == before[i].PlayingId) continue;
                var tr = after[i].Kfm.GetTransition(before[i].PlayingId, after[i].PlayingId);
                if (tr?.Type == Ms2.Formats.Model.KfmFile.TransitionType.Blend && tr.Duration > 0) hold = Math.Max(hold, tr.Duration);
                else others++;
            }
            if (hold <= 0) { await Frames(3); continue; }
            blends++;
            await ToSignal(GetTree().CreateTimer(hold * 0.5), SceneTreeTimer.SignalName.Timeout);
            foreach (var (p, _, _) in after)
            {
                double pos = p.CurrentAnimationPosition; float sp = p.GetPlayingSpeed();
                if (pos > 0.0001 || sp != 0) fails.Add($"blend hold {seq}: half way through the {hold:0.###} s blend the destination is at {pos:0.###} playing at {sp}");
            }
            await ToSignal(GetTree().CreateTimer(hold * 0.5 + 0.2), SceneTreeTimer.SignalName.Timeout);
            foreach (var (p, _, _) in after)
            {
                double pos = p.CurrentAnimationPosition; float sp = p.GetPlayingSpeed();
                GD.Print($"blend hold {seq}: {hold:0.###} s blend, 0.2 s after it {p.CurrentAnimation} at {pos:0.###} playing at {sp}");
                if (pos <= 0.0001 || sp != 1) fails.Add($"blend hold {seq}: after the blend the destination is at {pos:0.###} playing at {sp}");
            }
        }
        GD.Print($"blend hold: {blends} BLEND changes held, {others} other changes; {bytes / Math.Max(1, follows)} managed bytes per follow");
        if (blends == 0) fails.Add("blend hold: the helmet's sequence changes had no BLEND transition");
        await BlendOverlap(body, fails);
        v.Free();
    }

    /// <summary>
    /// A BLEND cut short by another one: each ends at its own start plus its own duration (StartBlend activates the destination
    /// with its fDuration, NiControllerSequence.cpp:1096-1117; the first update sets the end time, :366-370). The helmet's
    /// pairs all use the kfm's default transition, so the default is made a 0.6 s BLEND for the first change and a 0.1 s BLEND
    /// for the second, 0.05 s later. 0.3 s after the second, its destination must play from 0 at speed 1; past the end of the
    /// first blend nothing may play it again. Before, the second waited for the first's timer (speed 0 at 0.3 s) and that
    /// timer then played it again from 0.
    /// </summary>
    async System.Threading.Tasks.Task BlendOverlap(Node body, List<string> fails)
    {
        var states = EquipApplier.KfmStates(body).ToList();
        var kfms = states.Select(s => s.Kfm).Distinct().ToList();
        var saved = kfms.Select(k => k.DefaultNonSync).ToList();
        try
        {
            EquipApplier.FollowKfms(body, "", "", "Idle_A", 1f);
            await Frames(3);
            foreach (var k in kfms) k.DefaultNonSync = new KfmFile.Transition(KfmFile.TransitionType.Blend, 0.6f);
            EquipApplier.FollowKfms(body, "", "", "Attack_Idle_A", 1f);
            await ToSignal(GetTree().CreateTimer(0.05), SceneTreeTimer.SignalName.Timeout);
            foreach (var k in kfms) k.DefaultNonSync = new KfmFile.Transition(KfmFile.TransitionType.Blend, 0.1f);
            EquipApplier.FollowKfms(body, "", "", "Equip_Change_Idle_A", 1f);
            await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
            foreach (var (p, _, _) in states)
            {
                double pos = p.CurrentAnimationPosition; float sp = p.GetPlayingSpeed();
                GD.Print($"blend overlap: 0.3 s after the 0.1 s blend {p.CurrentAnimation} ({p.CurrentAnimationLength:0.###} s, loop {p.GetAnimation(p.CurrentAnimation).LoopMode}) at {pos:0.###} playing at {sp}");
                if (p.CurrentAnimation != "Equip_Change_Idle_A" || pos <= 0.0001 || sp != 1)
                    fails.Add($"blend overlap: 0.3 s after a 0.1 s blend cut into a 0.6 s one, {p.CurrentAnimation} is at {pos:0.###} playing at {sp}");
            }
            // the cut blend's own end (0.05 + 0.6 s after it began, 0.55 s after the second play) must do nothing: the
            // destination is paused by hand 0.35 s after the second play and must still be paused past that end (its clip
            // loops every 0.133 s, so a position alone cannot show a seek back to 0; the old hold end played and sought it)
            foreach (var (p, _, _) in states) p.Pause();
            await ToSignal(GetTree().CreateTimer(0.4), SceneTreeTimer.SignalName.Timeout);
            foreach (var (p, _, _) in states)
            {
                GD.Print($"blend overlap: past the cut 0.6 s blend's end the paused destination is {(p.IsPlaying() ? "playing again" : "still paused")} at {p.CurrentAnimationPosition:0.###}");
                if (p.IsPlaying()) fails.Add("blend overlap: the cut blend's end played the destination again");
                p.Play();
            }
        }
        finally
        {
            for (int i = 0; i < kfms.Count; i++) kfms[i].DefaultNonSync = saved[i];
        }
    }

    /// <summary>
    /// The per-frame cost of the item clips: 12 bodies wearing the propeller, saturn and rain cloud caps (12 item clips). The clips
    /// run in the engine's AnimationPlayer and no C# runs per frame for them; stepping them by hand times what they cost and
    /// shows they allocate no managed memory.
    /// </summary>
    async System.Threading.Tasks.Task Cost(PackSet packs, ModelBuilder mb, ModelData md, List<string> fails)
    {
        var bodies = new List<Node3D>();
        for (int i = 0; i < 12; i++)
        {
            var v = mb.Build(md, $"Wearer{i}"); AddChild(v);
            v.Position = new Vector3(i * 60, 0, 0);
            int id = new[] { 11300229, 11300208, 11300350 }[i % 3];
            new EquipApplier(packs, mb).Apply(v, md, 0, new[] { new EquipItem { Id = id, Uid = id, Slot = EquipSlot.CP } });
            bodies.Add(v);
        }
        var players = bodies.SelectMany(b => b.FindChildren("motion", "AnimationPlayer", true, false)).Cast<AnimationPlayer>().ToList();
        if (players.Count < 12) fails.Add($"cost: {players.Count} item players on 12 wearers");
        await Frames(30);
        // the clips' cost: each player stepped by hand, 600 frames of 1/60 s for all of them, timed; their managed bytes
        foreach (var p in players) p.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual;
        for (int f = 0; f < 60; f++) foreach (var p in players) p.Advance(1.0 / 60);
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int f = 0; f < 600; f++) foreach (var p in players) p.Advance(1.0 / 60);
        var took = System.Diagnostics.Stopwatch.GetElapsedTime(t0);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - b0;
        GD.Print($"cost: {players.Count} item players: {took.TotalMilliseconds * 1000 / 600:0.0} us per frame for all of them, {bytes} managed bytes over 600 frames");
        if (bytes > 0) fails.Add($"cost: stepping the item clips allocates {bytes} managed bytes");
        foreach (var v in bodies) v.Free();
    }

    /// <summary>A mesh's box corners in the world: a rigid mesh's by its node, a skinned one's by its binds' poses (their mean).</summary>
    static Vector3[] Corners(MeshInstance3D mi)
    {
        var box = mi.GetAabb();
        var c = new Vector3[8];
        for (int i = 0; i < 8; i++) c[i] = box.GetEndpoint(i);
        if (mi.Skin == null) return c.Select(p => mi.GlobalTransform * p).ToArray();
        var sk = mi.GetNode<Skeleton3D>(mi.Skeleton);
        int n = mi.Skin.GetBindCount();
        if (n == 0) return c.Select(p => mi.GlobalTransform * p).ToArray();
        return c.Select(p =>
        {
            var sum = Vector3.Zero;
            for (int k = 0; k < n; k++) sum += sk.GlobalTransform * sk.GetBoneGlobalPose(mi.Skin.GetBindBone(k)) * mi.Skin.GetBindPose(k) * p;
            return sum / n;
        }).ToArray();
    }

    /// <summary>The meshes worn for item <paramref name="id"/>: those named eq{id}_..., and those under a node so named (a
    /// model that keeps its own skeleton), shadows left out.</summary>
    static List<MeshInstance3D> Worn(Node v, int id)
    {
        var list = new List<MeshInstance3D>();
        foreach (var n in v.FindChildren($"eq{id}_*", "", true, false))
        {
            if (n is MeshInstance3D mi) list.Add(mi);
            else if (n.Name.ToString().EndsWith("_own")) list.AddRange(n.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>());
        }
        return list.Where(m => !m.Name.ToString().EndsWith("_shadow")).Distinct().ToList();
    }

    /// <summary>A worn mesh's name for the table: its node name past "eq{id}_", or its file name under an own-skeleton model.</summary>
    static string Id(MeshInstance3D mi)
    {
        string n = mi.Name.ToString();
        int at = n.StartsWith("eq", StringComparison.Ordinal) ? n.IndexOf('_') : -1;
        return at > 0 ? n[(at + 1)..] : mi.HasMeta("mesh") ? (string)mi.GetMeta("mesh") : n;
    }

    /// <summary>How far the farthest corner moved.</summary>
    static float Moved(Vector3[] a, Vector3[] b) => a.Zip(b, (x, y) => x.DistanceTo(y)).Max();

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
