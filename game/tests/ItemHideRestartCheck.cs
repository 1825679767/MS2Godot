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
/// <item>20 hide/show rounds leave the engine's node count where it was;</item>
/// <item>the own pc (PlayerLook's body; MyPC takes PC::vfunc_23 as it is): the ride hide, the taxi hide, a death that hides
/// the body and the revival, and a death that keeps it shown, each stop and restart the effects the same way.</item>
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
        pc.Body.Free();

        await OwnPc(fails, mb, packs);
    }

    /// <summary>The own pc's body hides (Player.SetBodyShown, PC::vfunc_23 pc.cpp:4632-4639): each stops the hat's effects
    /// and its show starts new ones.</summary>
    async System.Threading.Tasks.Task OwnPc(List<string> fails, ModelBuilder mb, PackSet packs)
    {
        static List<EquipItem> WithHat(IReadOnlyList<EquipItem> items) =>
            items.Where(i => i.Slot != EquipSlot.CP).Append(new EquipItem { Id = Hat, Uid = Hat, Slot = EquipSlot.CP }).ToList();
        var (v, anim, _, bodyDir) = Look.PlayerLook.Build(mb, packs, WithHat, enchantGlow: true);
        var pc = Player.Create(v, anim, new NxController.FaceGrids());
        pc.Gender = bodyDir == "male" ? 0 : 1;
        pc.Weapons = EquipApplier.RigOf(v);
        AddChild(pc);
        pc.SetProcess(false); pc.SetPhysicsProcess(false);
        await Settle();
        var first = Running(v);
        if (first.Count == 0) { fails.Add($"own pc: hat {Hat}: no effect node when dressed"); pc.Free(); return; }

        async System.Threading.Tasks.Task Round(string what, Action hide, Action show)
        {
            var before = Running(v);
            hide();
            await Settle();
            if (v.Visible) fails.Add($"own pc, {what}: the hide left the body shown");
            if (Running(v).Count != 0) fails.Add($"own pc, {what}: the hide left {Running(v).Count} effect nodes running");
            show();
            await Settle();
            var again = Running(v);
            if (!v.Visible) fails.Add($"own pc, {what}: the show left the body hidden");
            if (again.Count != first.Count) fails.Add($"own pc, {what}: the show started {again.Count} effect nodes, not {first.Count}");
            if (again.Any(n => before.Contains(n))) fails.Add($"own pc, {what}: the show kept the old effect nodes, not new ones from their start");
        }

        await Round("ride", () => pc.SetHideReason(Player.HideReasonRide, true), () => pc.SetHideReason(Player.HideReasonRide, false));
        await Round("field HideMyPC", () => pc.SetHideReason(Player.HideReasonField, true), () => pc.SetHideReason(Player.HideReasonField, false));
        await Round("taxi", () => pc.ShowBody(false), () => pc.ShowBody(true));
        await Round("death and revival", () => pc.EnterDead(false, 0), pc.EnterRevival);
        await Round("death and leaving it", () => pc.EnterDead(false, 0), pc.LeaveDeath);

        // two reasons: the effects come back only with the last one gone
        pc.SetHideReason(Player.HideReasonRide, true);
        pc.SetHideReason(Player.HideReasonField, true);
        pc.SetHideReason(Player.HideReasonRide, false);
        await Settle();
        if (v.Visible || Running(v).Count != 0) fails.Add("own pc: one of two hide reasons gone started the effects");
        pc.SetHideReason(Player.HideReasonField, false);
        await Settle();
        if (Running(v).Count != first.Count) fails.Add($"own pc: both reasons gone started {Running(v).Count} effect nodes, not {first.Count}");

        // a death in place keeps the body shown: the effects keep running
        var kept = Ids(Running(v));
        pc.EnterDead(true, 0);
        await Settle();
        if (!v.Visible || Ids(Running(v)) != kept) fails.Add("own pc: a death that keeps the body shown changed the effects");
        pc.LeaveDeath();
        await Settle();
        if (Ids(Running(v)) != kept) fails.Add("own pc: leaving a shown death changed the effects");

        await Settle();
        double nodes = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        for (int i = 0; i < 20; i++)
        {
            pc.ShowBody(false);
            await Settle();
            pc.ShowBody(true);
            await Settle();
        }
        await Settle();
        double after = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        if (after != nodes) fails.Add($"own pc: 20 hide/show rounds: nodes {nodes} -> {after}");
        pc.Free();
    }

    async System.Threading.Tasks.Task Settle()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
