using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Movement;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/item_hide_restart.tscn) of another pc's worn item effects across a hide: PC::vfunc_23
/// (pc.cpp:4632-4639) and the optimizer's PC::vfunc_24 (pc.cpp:2734-2752) tag the equipment (CEquipment::FUN_1411e8eb0,
/// equipment.cpp:1865-1878), a tagged model stops its effects (CEquipModel::vfunc_17 -> FUN_1412034e0, equipmodel.cpp:434-441,
/// :1232-1239), and the last untag starts them again from their start (FUN_1411e9020 -> FUN_141202bd0, :1113-1131):
/// <list type="bullet">
/// <item>the optimizer's model hide stops the effects, its show starts new ones;</item>
/// <item>the optimizer mode that keeps the model (<c>model</c> false) leaves them running;</item>
/// <item>with the body hidden too, the optimizer's show starts nothing until the body shows (both tags gone);</item>
/// <item>20 hide/show rounds leave the engine's node count where it was.</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class ItemHideRestartCheck : Node
{
    // a hat of both data sets with a characterIdle effect
    const int Hat = 11300875;

    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"item hide restart: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>The live effect nodes of the hat (freed ones are renamed old_ first).</summary>
    static List<Node> Running(Node3D v) =>
        v.FindChildren($"itemfx_{Hat}_*", "", true, false).Where(n => GodotObject.IsInstanceValid(n) && !n.IsQueuedForDeletion()).ToList();

    static string Ids(List<Node> nodes) => string.Join(",", nodes.Select(n => n.GetInstanceId()).OrderBy(i => i));

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var md = mb.LoadModel("male/m_body.nif");
        var equip = new EquipApplier(packs, mb);
        var v = mb.Build(md, "Male");
        equip.Apply(v, md, 0, new[] { new EquipItem { Id = Hat, Uid = Hat, Slot = EquipSlot.CP } });
        var pc = RemotePc.Create("Remote0", v, v.GetNode<AnimationPlayer>("Model/AnimationPlayer"), null, MoveConfig.SceneGravity,
            Vector3.Zero, 0f, new NxController.FaceGrids());
        pc.ItemEffectsShown = on => equip.SetItemEffectsShown(pc.Visual, on);   // as RemoteLayer wires it
        AddChild(pc.Body);
        await Settle();

        var first = Running(v);
        if (first.Count == 0) { fails.Add($"hat {Hat}: no effect node when dressed"); return; }

        pc.ApplyOptimal(true, false);
        await Settle();
        if (Ids(Running(v)) != Ids(first)) fails.Add("the optimizer mode that keeps the model changed the effects");

        pc.ApplyOptimal(true, true);
        await Settle();
        if (v.Visible) fails.Add("the optimizer's hide left the model shown");
        if (Running(v).Count != 0) fails.Add($"the optimizer's hide left {Running(v).Count} effect nodes running");
        pc.ApplyOptimal(false, true);
        await Settle();
        var again = Running(v);
        if (again.Count != first.Count) fails.Add($"the optimizer's show started {again.Count} effect nodes, not {first.Count}");
        if (again.Any(n => first.Contains(n))) fails.Add("the optimizer's show kept the old effect nodes, not new ones from their start");

        // both reasons: the body hide and the optimizer's
        pc.SetBodyShown(false);
        pc.ApplyOptimal(true, true);
        await Settle();
        if (Running(v).Count != 0) fails.Add("the body hide left effect nodes running");
        pc.ApplyOptimal(false, true);
        await Settle();
        if (v.Visible || Running(v).Count != 0) fails.Add("the optimizer's show started the effects of a pc whose body is hidden");
        pc.SetBodyShown(true);
        await Settle();
        if (!v.Visible || Running(v).Count != first.Count) fails.Add($"the body show started {Running(v).Count} effect nodes, not {first.Count}");

        // rounds leave no nodes behind
        await Settle();
        double before = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        for (int i = 0; i < 20; i++)
        {
            pc.ApplyOptimal(true, true);
            await Settle();
            pc.ApplyOptimal(false, true);
            await Settle();
        }
        await Settle();
        double after = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        if (after != before) fails.Add($"20 hide/show rounds: nodes {before} -> {after}");
        if (Running(v).Count != first.Count) fails.Add($"after the rounds {Running(v).Count} effect nodes, not {first.Count}");
    }

    async System.Threading.Tasks.Task Settle()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
