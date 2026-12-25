using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// The rules of other players coming into view (res://tests/remote_entry.tscn, both data sets):
/// <list type="bullet">
/// <item>the first entry of players in new gear, on mounts, reads no item table, gear model or mount model on the main thread;</item>
/// <item>what the workers read draws the same as what the main thread reads (every mesh, its vertices, textures, colours);</item>
/// <item>players ready together are dressed over the frames in the order they came, one a frame when the time is spent,
/// with their own packets after them; all at once behind a loading cover;</item>
/// <item>one who leaves, or is named by a packet, while put off is not shown, or shown at once;</item>
/// <item>the forward read of the item rows keeps what their document gives.</item>
/// </list>
/// </summary>
public partial class RemoteEntryCostCheck
{
    async System.Threading.Tasks.Task Rules()
    {
        layer.PetAdded = _ => { };
        for (int i = 0; i < 5; i++) await Frame();
        int kept = 0;
        foreach (int prefix in Enumerable.Range(100, 100))
        {
            var (same, n) = EquipApplier.RowsAsDocument(packs, prefix);
            kept += n;
            Check(same, $"itemdata/{prefix}: the forward read keeps other rows than the document");
        }
        Check(packs.Exists("Xml", "itemdata/113.xml") == kept > 0, $"{kept} item row values kept");
        Check(rides.Count > 0, "no riding row for the riders");

        // the bodies stay on their skeletons: when a player takes the baked route is not what this compares
        Settings.BakedRemoteAnimation = false;
        // new gear, new mounts, nothing kept: the workers read it all
        NifCache.Clear();
        var g = Group(10);
        int tables0 = EquipApplier.TableMainReads, gear0 = EquipApplier.GearMainReads, mounts0 = Mount.ModelsRead, forced0 = RemoteLayer.GearForcedTakes;
        int data0 = EquipApplier.ItemDataMainReads, mountsOff0 = Mount.ModelsReadOff, late0 = RemoteLayer.GearHoldTimeouts;
        g.ForEach(Send);
        await Shown(g);
        int tables = EquipApplier.TableMainReads - tables0, gear = EquipApplier.GearMainReads - gear0, mounts = Mount.ModelsRead - mounts0, data = EquipApplier.ItemDataMainReads - data0;
        GD.Print($"remote entry: {g.Count} players, main thread reads: {tables} item tables, {data} item data, {gear} gear models, {mounts} mounts; workers {EquipApplier.TableReadsOff} tables, " +
            $"{Mount.ModelsReadOff - mountsOff0} mounts, {EquipApplier.GearFxReadOff} item effects; {RemoteLayer.GearHoldTimeouts - late0} preps past their time");
        Check(tables == 0 && data == 0 && gear == 0 && mounts == 0, $"main thread reads: {tables} item tables, {data} item data, {gear} gear models, {mounts} mounts (0 expected)");
        Check(Mount.ModelsReadOff > mountsOff0, "no mount was read by a worker");
        var off = Signature();
        await Gone(g);

        // the same players with every file read on the main thread
        NifCache.Clear();
        RemoteLayer.GearPrepOff = true;
        mounts0 = Mount.ModelsRead;
        g.ForEach(Send);
        await Shown(g);
        RemoteLayer.GearPrepOff = false;
        Check(Mount.ModelsRead > mounts0, "without the prep no mount was read on the main thread");
        var on = Signature();
        Check(off.Count > 0 && off.SequenceEqual(on), $"the players draw differently: {off.Count} and {on.Count} meshes, first {off.Except(on).FirstOrDefault()} / {on.Except(off).FirstOrDefault()}");
        await Gone(g);

        // a frame with no time left dresses one, in the order they came; their packets follow them
        double was = RemoteLayer.DressMs;
        RemoteLayer.DressMs = 0;
        g.ForEach(Send);
        layer.Tracker.Events.Enqueue(new UserBattleEvent(0, g[^1].User.ObjectId, 1));
        var order = new List<int>();
        int most = 0;
        for (var w = new Wait(600); order.Count < g.Count && w.On; w.Frames++)
        {
            await Frame();
            int before = order.Count;
            foreach (var p in g) if (layer.HasUser(p.User.ObjectId) && !order.Contains(p.User.ObjectId)) order.Add(p.User.ObjectId);
            most = Math.Max(most, order.Count - before);
        }
        Check(most == 1, $"{most} players dressed in one frame with no time left (1 expected)");
        Check(order.SequenceEqual(g.Select(p => p.User.ObjectId)), $"dressed in the order {string.Join(' ', order)}");
        Check(layer.InBattle(g[^1].User.ObjectId), "the last player's stance, sent while it waited, was lost");
        await Gone(g);

        // while put off: one leaves, one is named by a packet, one is sent again in other gear
        int spawned = layer.UsersSpawned;
        g.ForEach(Send);
        await Frame();
        int left = g[^1].User.ObjectId, named = g[^2].User.ObjectId, again = g[^3].User.ObjectId;
        Check(!layer.HasUser(left) && !layer.HasUser(named) && !layer.HasUser(again) && layer.HeldUsers > 3, $"{layer.HeldUsers} players put off after a frame");
        layer.Tracker.Events.Enqueue(new UserRemovedEvent(0, left));
        layer.SetTitle(named, 0);
        Check(layer.HasUser(named), "a packet that names a player put off did not dress it");
        var other = g[^3].User;
        var bare = new FieldAddUser { ObjectId = other.ObjectId, Position = other.Position, Skin = other.Skin, User = other.User };
        layer.Tracker.AddUser(new UserAddedEvent(0, bare, false));
        for (var w = new Wait(600); (!layer.Tracker.Events.IsEmpty || layer.HeldUsers > 0) && w.On; w.Frames++) await Frame();
        Check(!layer.HasUser(left), "a player who left while put off was shown");
        Check(layer.UsersSpawned - spawned == g.Count - 1, $"{layer.UsersSpawned - spawned} players dressed, {g.Count - 1} expected");
        var hung = (EquipApplier)typeof(RemoteLayer).GetField("equip", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(layer);
        Check(hung.HungNodes((Node3D)layer.NodeOf(again)) == 0, "a player sent again without gear, while put off, wears the old gear");
        await Gone(g);

        // behind a loading cover nobody sees the frame: all at once
        Ms2.Ui.FieldMoveCover.Raise();
        try
        {
            RemoteLayer.DressedAtOnce = 0;
            int putOff = RemoteLayer.DressesPutOff;
            g.ForEach(Send);
            await Shown(g);
            Check(RemoteLayer.DressesPutOff == putOff && RemoteLayer.DressedAtOnce > 1,
                $"behind the cover {RemoteLayer.DressesPutOff - putOff} players were put off, {RemoteLayer.DressedAtOnce} at most dressed in a frame");
        }
        finally { Ms2.Ui.FieldMoveCover.Lower(); RemoteLayer.DressMs = was; }
        await Gone(g);
        Check(layer.UserCount == 0 && layer.HeldUsers == 0, $"{layer.UserCount} players and {layer.HeldUsers} holds left");
    }

    /// <summary>A wait of some frames, and longer than a held add waits on the clock: without a window 1500 frames pass in less
    /// time than the workers need for a cold read.</summary>
    struct Wait(int frames)
    {
        readonly ulong until = Time.GetTicksMsec() + 10000;
        public int Frames;
        public readonly bool On => Frames < frames || Time.GetTicksMsec() < until;
    }

    async System.Threading.Tasks.Task Shown(List<Pc> g)
    {
        for (var w = new Wait(1500); !g.TrueForAll(p => layer.HasUser(p.User.ObjectId)) && w.On; w.Frames++) await Frame();
        Check(g.TrueForAll(p => layer.HasUser(p.User.ObjectId)), "not all players were shown");
        await Frame();
    }

    async System.Threading.Tasks.Task Gone(List<Pc> g)
    {
        foreach (var p in g)
        {
            layer.Tracker.Events.Enqueue(new UserRemovedEvent(0, p.User.ObjectId));
            if (p.Pet != null) layer.Tracker.Events.Enqueue(new NpcRemovedEvent(0, p.Pet.ObjectId, false) { Pet = true });
        }
        for (int f = 0; f < 60 && layer.UserCount > 0; f++) await Frame();
        for (int f = 0; f < 3; f++) await Frame();
    }

    /// <summary>What the shown players and their mounts draw: per mesh node its path, the vertices, and the materials'
    /// textures (size) and values. The effects' nodes are left out (they start with a random phase), and the pets (the npc layer's).</summary>
    List<string> Signature()
    {
        var list = new List<string>();
        foreach (var n in layer.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>())
        {
            string path = layer.GetPathTo(n).ToString();
            if (path.Contains("Npc") || path.Contains("itemfx_") || path.Contains("Fx") || n.IsQueuedForDeletion()) continue;
            var sb = new StringBuilder(System.Text.RegularExpressions.Regex.Replace(path, "@[0-9]+", "@"));
            for (int s = 0; s < (n.Mesh?.GetSurfaceCount() ?? 0); s++)
            {
                if (n.Mesh is ArrayMesh am)
                {
                    using var arrays = am.SurfaceGetArrays(s);
                    var hash = new HashCode();
                    foreach (var v in arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array()) hash.Add(v);
                    foreach (var v in arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array()) hash.Add(v);
                    sb.Append(" | ").Append(am.SurfaceGetArrayLen(s)).Append(' ').Append(hash.ToHashCode());
                }
                if (n.GetActiveMaterial(s) is not ShaderMaterial { Shader: { } shader } mat) continue;
                foreach (Godot.Collections.Dictionary p in shader.GetShaderUniformList())
                {
                    string name = (string)p["name"];
                    var v = mat.GetShaderParameter(name);
                    if (v.VariantType == Variant.Type.Nil) continue;
                    sb.Append(' ').Append(name).Append('=');
                    if (v.AsGodotObject() is Texture2D t) sb.Append(t.GetWidth()).Append('x').Append(t.GetHeight()); else sb.Append(v.ToString());
                }
            }
            list.Add(sb.ToString());
        }
        list.Sort(StringComparer.Ordinal);
        return list;
    }
}
