using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;
using V3 = System.Numerics.Vector3;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/remote_gear_prep.tscn) of the gear prep of another player entering the field
/// (RemoteLayer.GearPrep, EquipApplier.Prepare): the player's worn models are read and their textures decoded by workers
/// while the event queue waits at the add, so that the dress reads no model and decodes no texture on the main thread.
/// - with the prep a geared player is dressed with no gear model read and no texture decoded on the main thread (the
///   workers read and decoded them), and no worker's pixels are left staged;
/// - it draws what a dress without the prep draws: the same meshes (path, visibility, surfaces, vertices, textures);
/// - without the prep (the shape before it) the dress reads its gear models on the main thread;
/// - a packet that catches up to the add (CatchUp) dresses the player at once, still with no main-thread read;
/// - an add and the remove after it run in their order;
/// - a layer freed with a prep running lets it go.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class RemoteGearPrepCheck : Node3D
{
    const int Self = 1;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    PackSet packs;
    ModelBuilder mb, plainMb;
    FieldStub field, plainField;
    RemoteLayer layer, plain;

    public override void _Ready()
    {
        try { SetUp(); }
        catch (Exception ex) { fails.Add($"set up: {ex.GetType().Name}: {ex.Message}"); Done(); return; }
        _ = Guarded();
    }

    async System.Threading.Tasks.Task Guarded()
    {
        try { await Run(); }
        catch (Exception ex) { fails.Add($"run: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); }
        Done();
    }

    RemoteLayer Layer(out FieldStub f, out ModelBuilder b)
    {
        b = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        f = new FieldStub(packs);
        AddChild(f);
        var l = new RemoteLayer(f, b, Self) { ItemExists = _ => true };
        l.Tracker.Entered(Self);
        l.Numbered = (_, _, _) => { };
        l.OwnPosition = () => V3.Zero;
        return l;
    }

    void SetUp()
    {
        Settings.BakedRemoteAnimation = false;
        RemoteLayer.GearPrepOff = false;
        packs = PackSet.Shared(Settings.DataDir);
        layer = Layer(out field, out mb);
        plain = Layer(out plainField, out plainMb);
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    FieldAddUser User(int id, int gender, int job, bool geared = true)
    {
        var u = new FieldAddUser { ObjectId = id, Position = new V3(id * 300, 0, 0), User = new UserBlock { Name = "r" + id, CharacterId = 1000 + id, Gender = (byte)gender, Job = job } };
        u.Stats[0].Health = 100; u.Stats[2].Health = 100;
        if (!geared) return u;
        var (items, _) = Look.StarterLook.Build(packs, gender, job, new Dictionary<string, int>(), 0);
        for (int i = 0; i < items.Count; i++) if (items[i].Uid == 0) items[i].Uid = id * 100 + i;
        u.Equips.AddRange(items);
        return u;
    }

    /// <summary>Frames until the layer's queue is empty (at most <paramref name="max"/>); the frames it took.</summary>
    async System.Threading.Tasks.Task<int> Settle(RemoteLayer l, int max = 600)
    {
        int n = 0;
        while (!l.Tracker.Events.IsEmpty && n < max) { await Frame(); n++; }
        await Frame();
        return n;
    }

    async System.Threading.Tasks.Task Run()
    {
        await Frame();
        // the bodies first (a body's own textures are not gear)
        layer.Tracker.AddUser(new UserAddedEvent(0, User(10, 1, 10, false), false));
        layer.Tracker.AddUser(new UserAddedEvent(0, User(11, 0, 10, false), false));
        plain.Tracker.AddUser(new UserAddedEvent(0, User(10, 1, 10, false), false));
        await Settle(layer); await Settle(plain);
        Check(layer.HasUser(10) && layer.HasUser(11) && plain.HasUser(10), "the bare bodies were not shown");

        // with the prep: the dress reads and decodes nothing on the main thread
        int reads0 = EquipApplier.GearMainReads, off0 = EquipApplier.GearReadOff, decOff0 = EquipApplier.GearDecodedOff;
        mb.DecodedKeys = new();
        layer.Tracker.AddUser(new UserAddedEvent(0, User(20, 1, 10), false));
        int frames = await Settle(layer);
        int reads = EquipApplier.GearMainReads - reads0, decodes = GearDecodes(mb);
        int readOff = EquipApplier.GearReadOff - off0, decOff = EquipApplier.GearDecodedOff - decOff0;
        GD.Print($"remote gear prep: with the prep player 20 shown after {frames} frames, workers read {readOff} models and decoded {decOff} textures; main thread {reads} gear reads, {decodes} decodes");
        Check(layer.HasUser(20), "player 20 (with the prep) was not shown");
        Check(reads == 0 && decodes == 0, $"with the prep: {reads} gear model reads and {decodes} texture decodes on the main thread (0 expected)");
        Check(readOff > 0 && decOff > 0, $"with the prep: workers read {readOff} models and decoded {decOff} textures (some expected)");
        Check(mb.StagedCount == 0, $"{mb.StagedCount} worker pixels left staged after the dress");

        // the same look without the prep (its own applier reads every model) draws the same meshes
        RemoteLayer.GearPrepOff = true;
        plain.Tracker.AddUser(new UserAddedEvent(0, User(20, 1, 10), false));
        await Settle(plain);
        RemoteLayer.GearPrepOff = false;
        Check(plain.HasUser(20), "player 20 (without the prep) was not shown");
        var a = Drawn(layer.NodeOf(20)); var b = Drawn(plain.NodeOf(20));
        Check(a.Count > 0, "player 20 draws no mesh");
        Check(a.SequenceEqual(b), $"with and without the prep player 20 draws differently: {a.Count} vs {b.Count} meshes, first difference {a.Zip(b).FirstOrDefault(p => p.First != p.Second)}");

        // without the prep (the shape before): the dress reads its gear models on the main thread
        RemoteLayer.GearPrepOff = true;
        reads0 = EquipApplier.GearMainReads;
        mb.DecodedKeys = new();
        layer.Tracker.AddUser(new UserAddedEvent(0, User(40, 0, 10), false));
        await Settle(layer);
        RemoteLayer.GearPrepOff = false;
        reads = EquipApplier.GearMainReads - reads0; decodes = GearDecodes(mb);
        GD.Print($"remote gear prep: without the prep player 40 read {reads} gear models and decoded {decodes} textures on the main thread");
        Check(layer.HasUser(40), "player 40 (without the prep) was not shown");
        Check(reads > 0, $"without the prep: {reads} gear model reads on the main thread (some expected)");

        // a packet naming the player catches up to its add: the dress runs at once, taking the prep's reads
        reads0 = EquipApplier.GearMainReads; off0 = EquipApplier.GearReadOff;
        layer.Tracker.AddUser(new UserAddedEvent(0, User(50, 1, 20), false));
        layer.SetTitle(50, 0);
        reads = EquipApplier.GearMainReads - reads0;
        Check(layer.HasUser(50), "player 50 was not shown by the catch up");
        Check(reads == 0 && EquipApplier.GearReadOff > off0, $"catch up: {reads} gear reads on the main thread, workers read {EquipApplier.GearReadOff - off0}");

        // an add and the remove after it keep their order
        int spawned = layer.UsersSpawned;
        layer.Tracker.AddUser(new UserAddedEvent(0, User(60, 0, 30), false));
        layer.Tracker.Events.Enqueue(new UserRemovedEvent(0, 60));
        await Settle(layer);
        Check(layer.UsersSpawned == spawned + 1 && !layer.HasUser(60), $"add then remove: spawned {layer.UsersSpawned - spawned}, shown {layer.HasUser(60)}");
        Check(mb.StagedCount == 0, $"{mb.StagedCount} worker pixels left staged after the later dresses");

        // a layer freed while its prep runs lets the prep go
        plain.Tracker.AddUser(new UserAddedEvent(0, User(70, 0, 40), false));
        plainField.QueueFree();
        for (int i = 0; i < 30; i++) await Frame();
    }

    /// <summary>The main-thread decodes since <see cref="ModelBuilder.DecodedKeys"/> was set, less the face texture animation's
    /// frames (a face's flipbook, named by path under its item folder: item_face/00300003/01_idle.dds), which every shown face
    /// loads on its own clock, not the dress.</summary>
    static int GearDecodes(ModelBuilder b)
    {
        int n = 0;
        foreach (var k in b.DecodedKeys)
            if (k.IndexOf("/item_face/", StringComparison.Ordinal) is int i && (i < 0 || k.IndexOf('/', i + 11) < 0)) n++;
        b.DecodedKeys = null;
        return n;
    }

    /// <summary>A body's drawn meshes: path, visibility, and per surface its vertex count and textures.</summary>
    static List<string> Drawn(Node3D root)
    {
        var list = new List<string>();
        if (root == null) return list;
        foreach (var n in root.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>())
        {
            var sb = new System.Text.StringBuilder(root.GetPathTo(n).ToString()).Append(n.Visible ? " shown" : " hidden");
            var mesh = n.Mesh;
            for (int s = 0; s < (mesh?.GetSurfaceCount() ?? 0); s++)
            {
                sb.Append(" | ").Append(mesh is ArrayMesh am ? am.SurfaceGetArrayLen(s) : -1);
                var mat = n.GetActiveMaterial(s);
                if (mat is BaseMaterial3D bm && bm.AlbedoTexture is { } t) sb.Append(' ').Append(t.GetInstanceId());
                else if (mat is ShaderMaterial { Shader: { } sh } sm)
                    foreach (Godot.Collections.Dictionary p in sh.GetShaderUniformList())
                        if (sm.GetShaderParameter((string)p["name"]).AsGodotObject() is Texture2D tx) sb.Append(' ').Append((string)p["name"]).Append('=').Append(tx.GetInstanceId());
            }
            list.Add(sb.ToString());
        }
        list.Sort(StringComparer.Ordinal);
        return list;
    }

    void Done()
    {
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "remote gear prep: ALL OK" : $"remote gear prep: {fails.Count} failed");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
