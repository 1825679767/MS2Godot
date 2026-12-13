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
    }

    async System.Threading.Tasks.Task Settle()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
