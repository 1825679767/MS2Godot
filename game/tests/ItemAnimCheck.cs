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
        await Cost(packs, mb, md, fails);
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
