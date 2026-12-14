using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/equip_swap.tscn) of EquipApplier.Reapply, the per-slot path a remote player's put-on /
/// put-off takes:
/// <list type="bullet">
/// <item>after a swap, a put-off and a put-on the character shows what a fresh Apply of the same look shows (the same
/// model nodes with the same visibility, body meshes included);</item>
/// <item>20 swaps of one slot leave the skeleton's node count, the engine's node count and the hung-node count where they were.</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class EquipSwapCheck : Node
{
    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"equip swap: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>The first <paramref name="n"/> item model ids of a prefix, from where the applier reads them (FindModel):
    /// itemmodel/{prefix}.xml, or the data set's per-item presets when it has no such file (GMS2: itempreset/). Empty when
    /// the data set has neither.</summary>
    static List<int> IdsOf(PackSet packs, int prefix, int n)
    {
        string entry = $"itemmodel/{prefix}.xml";
        var x = packs.Exists("Xml", entry) ? PackXml.Parse(packs.Read("Xml", entry)) : Ms2.Formats.World.PerFileTable.ItemModels(packs, prefix);
        if (x == null) return new List<int>();
        return x.Descendants("ItemModel").Select(e => (int)e.Attribute("id")).Take(n).ToList();
    }

    static readonly Rgba Skin1 = new(40, 90, 200, 255), Skin2 = new(20, 60, 150, 255);   // a skin colour pair that is no material default

    static EquipItem It(int id, long uid, EquipSlot slot) => new() { Id = id, Uid = uid, Slot = slot };

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var md = mb.LoadModel("male/m_body.nif");
        var applier = new EquipApplier(packs, mb);
        var fresh = new EquipApplier(packs, mb);
        var cl = IdsOf(packs, 114, 400).Where(i => i / 100000 == 114).ToList();
        var cap = IdsOf(packs, 113, 400).Where(i => i / 100000 == 113).ToList();
        if (cl.Count < 3 || cap.Count < 1) { fails.Add("no item models to swap"); return; }
        EquipItem A() => It(cl[0], 1, EquipSlot.CL);
        EquipItem B() => It(cl[1], 2, EquipSlot.CL);
        EquipItem C() => It(cl[2], 3, EquipSlot.CL);
        var hat = It(cap[0], 9, EquipSlot.CP);

        var v = mb.Build(md, "Male"); AddChild(v);
        var body = BodyMeshes(v);
        applier.Apply(v, md, 0, new[] { A(), hat }, Skin1, Skin2);
        await Settle();
        if (!SkinReached(v, body)) fails.Add("no skin-material mesh of the body has the skin colour after Apply");
        int hung0 = applier.HungNodes(v);
        if (hung0 == 0) fails.Add("the first look hung no nodes (item data missing?)");

        void SameAsFresh(string what, params EquipItem[] look)
        {
            var f = mb.Build(md, "Male"); AddChild(f);
            fresh.Apply(f, md, 0, look, Skin1, Skin2);
            string want = Describe(f), got = Describe(v);
            if (want != got) fails.Add($"{what}: differs from a fresh Apply\n    fresh: {want}\n    got:   {got}");
            f.Free();
        }

        applier.Reapply(v, new[] { B(), hat }); await Settle();
        SameAsFresh("swap CL", B(), hat);
        applier.Reapply(v, new[] { hat }); await Settle();
        SameAsFresh("put off CL", hat);
        applier.Reapply(v, new[] { hat, C() }); await Settle();
        SameAsFresh("put on CL", hat, C());
        applier.Reapply(v, new[] { C() }, EquipSlot.CL); await Settle();
        SameAsFresh("item update + hat off", C());

        applier.Reapply(v, new[] { A(), hat }); await Settle();
        var skel = v.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);
        GC.Collect(); GC.WaitForPendingFinalizers(); await Settle();
        int skel0 = Count(skel), nodes0 = (int)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        int hungStart = applier.HungNodes(v);
        long objs0 = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
        for (int i = 0; i < 20; i++)
        {
            applier.Reapply(v, new[] { i % 2 == 0 ? B() : A(), hat });
            await Settle();
        }
        GC.Collect(); GC.WaitForPendingFinalizers(); await Settle();
        int skel1 = Count(skel), nodes1 = (int)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        long objs1 = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
        GD.Print($"equip swap: 20 swaps, skeleton nodes {skel0} -> {skel1}, engine nodes {nodes0} -> {nodes1}, objects {objs0} -> {objs1}, hung {hungStart} -> {applier.HungNodes(v)}");
        if (skel1 != skel0) fails.Add($"skeleton node count {skel0} -> {skel1} after 20 swaps");
        if (nodes1 != nodes0) fails.Add($"engine node count {nodes0} -> {nodes1} after 20 swaps");
        if (applier.HungNodes(v) != hungStart) fails.Add($"hung nodes {hungStart} -> {applier.HungNodes(v)} after 20 swaps");
        v.Free();
    }

    async System.Threading.Tasks.Task Settle()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    static int Count(Node n) { int c = 1; foreach (var ch in n.GetChildren()) c += Count(ch); return c; }

    /// <summary>The shader parameters a mesh's colouring sets: whether it is a skin material and its three colours.</summary>
    static string Material(MeshInstance3D m)
    {
        if (m.GetActiveMaterial(0) is not ShaderMaterial sm) return "";
        return $"[skin={sm.GetShaderParameter(ShaderParam.Skin).AsBool()} {sm.GetShaderParameter(ShaderParam.Color0)} {sm.GetShaderParameter(ShaderParam.Color1)} {sm.GetShaderParameter(ShaderParam.Color2)}]";
    }

    /// <summary>The meshes of the built body, before any item is applied (the item meshes come later).</summary>
    static HashSet<string> BodyMeshes(Node3D v) =>
        v.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName).FindChildren("*", "MeshInstance3D", true, false)
            .Select(m => System.Text.RegularExpressions.Regex.Replace(m.Name.ToString(), "@.*", "")).ToHashSet();

    /// <summary>A body mesh drawn with the skin material shows Skin1 (the colour Apply was given). Only the body's own
    /// meshes count: the skin-material meshes of the clothes get the colour through another path.</summary>
    static bool SkinReached(Node3D v, HashSet<string> body)
    {
        var want = new Vector3(Skin1.R / 255f, Skin1.G / 255f, Skin1.B / 255f);
        var skel = v.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);
        return skel.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>()
            .Where(m => body.Contains(System.Text.RegularExpressions.Regex.Replace(m.Name.ToString(), "@.*", "")))
            .Any(m => m.GetActiveMaterial(0) is ShaderMaterial sm && sm.GetShaderParameter(ShaderParam.Skin).AsBool()
                      && sm.GetShaderParameter(ShaderParam.Color0).AsVector3().IsEqualApprox(want));
    }

    /// <summary>The model nodes under the skeleton (without the unique-name suffix Godot adds) and their visibility, sorted.</summary>
    static string Describe(Node3D v)
    {
        var skel = v.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);
        var l = skel.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>()
            .Where(m => !m.IsQueuedForDeletion())
            .Select(m => $"{System.Text.RegularExpressions.Regex.Replace(m.Name.ToString(), "@.*", "")}:{(m.Visible ? 1 : 0)}{Material(m)}").OrderBy(s => s, StringComparer.Ordinal);
        return string.Join(",", l);
    }
}
