using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/worn_glow_share.tscn, game data) of what a worn item's glow pass twin costs and shares:
/// - two wearers of one item, and a second put-on, draw their child twins (EquipApplier.Attach) with one glow material per mesh;
/// - a chaos light layer on one wearer turns the chaos glow on for that wearer's twin alone, also when the layer goes on or
///   off under a fade, and the shared material is back once the layer and the fade are gone;
/// - ModelBuilder.GlowTwinOf finds the glow layer's twin of a mesh, not a colour mesh that is named as one;
/// - after the put-off no twin is left.
/// Prints the put-on's median ms and bytes of the set with the glow pass and without it, taken in turns in the same run.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class WornGlowShareCheck : Node3D
{
    static readonly (EquipSlot Slot, int Id)[] Set =
    {
        (EquipSlot.CP, 11300327), (EquipSlot.CL, 11400369), (EquipSlot.GL, 11600116), (EquipSlot.SH, 11700140),
        (EquipSlot.MT, 11800066), (EquipSlot.BE, 12100070), (EquipSlot.RH, 19000063), (EquipSlot.OH, 13100131),
    };
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"worn glow share: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>The worn meshes with a child twin, by slot and mesh name.</summary>
    static SortedDictionary<string, (MeshInstance3D Mesh, MeshInstance3D Twin)> Children(EquipApplier equip, Node3D v)
    {
        var d = new SortedDictionary<string, (MeshInstance3D, MeshInstance3D)>(StringComparer.Ordinal);
        foreach (var (slot, _) in Set)
        {
            int k = 0;
            foreach (var (mi, _) in equip.MeshesOf(v, slot))
            {
                k++;
                for (int i = 0; i < mi.GetChildCount(); i++)
                    if (mi.GetChild(i) is MeshInstance3D t && t.Layers == GlowPass.Bit && !t.IsQueuedForDeletion()) d[$"{slot} {k}"] = (mi, t);
            }
        }
        return d;
    }

    static bool Chaos(MeshInstance3D twin) => twin.MaterialOverride is ShaderMaterial m && m.GetShaderParameter(ShaderParam.ChaosGlow).AsBool();

    async System.Threading.Tasks.Task Run()
    {
        GlowPass.Wanted = true;     // as a field with the glow pass sets it (Field)
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var md = builder.LoadModel("male/m_body.nif");
        var equip = new EquipApplier(packs, builder);
        var (look, _) = Look.StarterLook.Build(packs, 0, 10, new Dictionary<string, int>(), 0);
        for (int i = 0; i < look.Count; i++) if (look[i].Uid == 0) look[i].Uid = 2001 + i;
        var set = Set.Select((s, i) => new EquipItem { Id = s.Id, Uid = 9100 + i, Slot = s.Slot }).ToList();
        var dressed = look.Where(i => set.All(s => s.Slot != i.Slot)).Concat(set).ToList();
        Node3D Wearer(string name)
        {
            var v = builder.Build(md, name);
            AddChild(v);
            equip.Apply(v, md, 0, look);
            equip.Reapply(v, dressed);
            return v;
        }
        var a = Wearer("A");
        var b = Wearer("B");
        await Frame();

        // one material per mesh, over wearers and put-ons
        var ta = Children(equip, a);
        var tb = Children(equip, b);
        GD.Print($"worn glow share: {ta.Count} child twins on each of two wearers ({string.Join(", ", ta.Keys)})");
        Check(ta.Count > 0 && ta.Count == tb.Count, $"{ta.Count} and {tb.Count} child twins");
        int own = ta.Count(kv => tb.TryGetValue(kv.Key, out var o) && !ReferenceEquals(o.Twin.MaterialOverride, kv.Value.Twin.MaterialOverride));
        Check(own == 0, $"{own} of {ta.Count} twins have another material than the other wearer's");
        var first = ta.ToDictionary(kv => kv.Key, kv => kv.Value.Twin.MaterialOverride);
        var old = ta.Values.Select(x => x.Twin).ToList();
        equip.Reapply(a, look);
        await Frame();
        Check(Children(equip, a).Count == 0 && old.All(t => !IsInstanceValid(t) || t.IsQueuedForDeletion()), "a twin is left after the put-off");
        equip.Reapply(a, dressed);
        await Frame();
        ta = Children(equip, a);
        int remade = ta.Count(kv => !first.TryGetValue(kv.Key, out var m) || !ReferenceEquals(m, kv.Value.Twin.MaterialOverride));
        Check(ta.Count > 0 && remade == 0, $"{remade} of {ta.Count} twins have a new material after a second put-on");

        // a chaos light layer on A alone
        var (key, pair) = ta.FirstOrDefault(kv => kv.Value.Mesh.HasMeta(ChaosLayers.Meta) && NodeFade.TwinOf(kv.Value.Mesh) == kv.Value.Twin);
        Check(key != null, "no worn mesh takes a layer and fades with its twin");
        if (key != null)
        {
            var other = tb[key].Twin;
            var mine = pair.Twin;
            var before = mine.MaterialOverride;
            var fade = new List<MeshInstance3D> { pair.Mesh };
            var v = new ChaosLightValues { Boost = 1, Exponent = 2, Dimmer = 0.5f, R = 1, G = 0.5f, B = 0.25f };
            void Restored(string when)
            {
                Check(ReferenceEquals(mine.MaterialOverride, before) && !Chaos(mine) && !Chaos(other), $"{when}: own material back {ReferenceEquals(mine.MaterialOverride, before)}, chaos glow {Chaos(mine)}, the other wearer's {Chaos(other)}");
            }
            var layer = ChaosLayers.Add(pair.Mesh, 1, v);
            Check(Chaos(mine) && !Chaos(other), $"a layer: chaos glow {Chaos(mine)}, the other wearer's {Chaos(other)}");
            ChaosLayers.Remove(layer);
            Restored("the layer off");

            NodeFade.Set(fade, 0.5f);
            Check(!ReferenceEquals(mine.MaterialOverride, before), "a fade: the twin has no fade copy");
            layer = ChaosLayers.Add(pair.Mesh, 1, v);
            Check(Chaos(mine) && !Chaos(other), $"a layer under a fade: chaos glow {Chaos(mine)}, the other wearer's {Chaos(other)}");
            NodeFade.Set(fade, 1f);
            Check(Chaos(mine) && !Chaos(other), $"the fade off under a layer: chaos glow {Chaos(mine)}, the other wearer's {Chaos(other)}");
            ChaosLayers.Remove(layer);
            Restored("the fade, then the layer off");

            layer = ChaosLayers.Add(pair.Mesh, 1, v);
            NodeFade.Set(fade, 0.5f);
            Check(Chaos(mine) && !Chaos(other), $"a fade under a layer: chaos glow {Chaos(mine)}, the other wearer's {Chaos(other)}");
            ChaosLayers.Remove(layer);
            Check(!Chaos(mine) && !Chaos(other), $"the layer off under a fade: chaos glow {Chaos(mine)}, the other wearer's {Chaos(other)}");
            NodeFade.Set(fade, 1f);
            Restored("the layer, then the fade off");
        }

        // a colour mesh named as a twin is none
        {
            var root = new Node3D();
            AddChild(root);
            var mesh = new MeshInstance3D { Name = "Part" };
            var named = new MeshInstance3D { Name = "Part_glow" };
            root.AddChild(mesh);
            root.AddChild(named);
            Check(ModelBuilder.GlowTwinOf(mesh) == null, "a colour mesh named as the twin is taken for it");
            var twin = new MeshInstance3D { Name = "Part_glow", Layers = GlowPass.Bit };
            mesh.AddChild(twin);
            Check(ModelBuilder.GlowTwinOf(mesh) == twin, "the child twin beside a colour mesh of its name is not found");
            root.QueueFree();
        }

        // the put-on with and without the glow pass, in turns
        equip.Reapply(a, look);
        await Frame();
        var ms = new[] { new List<double>(), new List<double>() };
        var bytes = new[] { new List<long>(), new List<long>() };
        const int Rounds = 40;
        for (int r = -2; r < 2 * Rounds; r++)
        {
            int on = ((r + 2) / 2 + r + 2) & 1;     // on off, off on, ...
            GlowPass.Wanted = on == 1;
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            equip.Reapply(a, dressed);
            double took = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            long made = GC.GetAllocatedBytesForCurrentThread() - b0;
            if (r >= 0) { ms[on].Add(took); bytes[on].Add(made); }
            await Frame();
            equip.Reapply(a, look);
            await Frame();
        }
        GlowPass.Wanted = true;
        foreach (var l in ms) l.Sort();
        foreach (var l in bytes) l.Sort();
        string Row(int k) => $"median {ms[k][ms[k].Count / 2]:F2} ms, min {ms[k][0]:F2}, {bytes[k][bytes[k].Count / 2] / 1024.0:F1} KB";
        GD.Print($"worn glow share: put-on with the glow pass {Row(1)}; without {Row(0)}");

        a.QueueFree();
        b.QueueFree();
        await Frame();
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
}
