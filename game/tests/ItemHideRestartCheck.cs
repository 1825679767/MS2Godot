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
/// <item>while hidden nothing starts the effects or the enchant glow again (FUN_141203660, equipmodel.cpp:1267-1270, makes
/// none while a hide tag is on; CEquipment::FUN_1411e6e70, equipment.cpp:1768-1772, tags a model rebuilt meanwhile): a
/// battle stance change, a slot rebuilt, an enchant result and the glow option leave the pc bare, and the show plays the
/// effects of the stance it then has, with the glow;</item>
/// <item>the own pc (PlayerLook's body; MyPC takes PC::vfunc_23 as it is): the ride hide, the taxi hide, a death that hides
/// the body and the revival, and a death that keeps it shown, each stop and restart the effects the same way; while hidden
/// it stays bare the same way.</item>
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

    /// <summary>The hat's running effect nodes by name, the trailing child index left out (it counts the freed nodes too).</summary>
    static string Names(Node3D v) =>
        string.Join(",", Running(v).Select(n => System.Text.RegularExpressions.Regex.Replace(n.Name.ToString(), @"\d+$", "")).OrderBy(n => n, StringComparer.Ordinal));

    /// <summary>The live enchant glow nodes on the body.</summary>
    static int Glows(Node3D v) =>
        v.FindChildren("itemenchant_*", "", true, false).Count(n => GodotObject.IsInstanceValid(n) && !n.IsQueuedForDeletion());

    static EquipItem Weapon(int id, int enchant) => new() { Id = id, Uid = id, Slot = EquipSlot.RH, Enchant = new ItemEnchant { Level = enchant } };

    /// <summary>The first one-handed weapon (prefix 130 on) that hangs an enchant glow at 13, else 0.</summary>
    int GlowingWeapon(ModelBuilder mb, PackSet packs, Ms2.Formats.Model.ModelData md)
    {
        var probe = new EquipApplier(packs, mb) { EnchantGlow = true };
        foreach (int prefix in Enumerable.Range(130, 30))
        {
            string entry = $"itemmodel/{prefix}.xml";
            IEnumerable<int> ids = packs.Exists("Xml", entry)
                ? Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", entry)).Descendants("ItemModel").Select(e => (int)e.Attribute("id"))
                : Ms2.Formats.World.PerFileTable.ItemModels(packs, prefix)?.Descendants("ItemModel").Select(e => (int)e.Attribute("id")) ?? Enumerable.Empty<int>();
            foreach (int id in ids.Where(i => i / 100000 == prefix).Take(4))
            {
                var v = mb.Build(md, "Male"); AddChild(v);
                probe.Apply(v, md, 0, new[] { Weapon(id, 13) });
                bool glows = probe.GlowNodes(v) > 0;
                v.Free();
                if (glows) return id;
            }
        }
        return 0;
    }

    /// <summary>
    /// A hidden pc stays bare (no hat effect, no glow) through a battle stance change, a slot rebuilt (<paramref name="rebuild"/>),
    /// an enchant result read in place (<paramref name="enchant"/>) and the glow option turned on (<paramref name="glowOn"/>);
    /// the stance is left in battle.
    /// </summary>
    async System.Threading.Tasks.Task HiddenStaysBare(List<string> fails, string who, Node3D v, Action rebuild, Action enchant, Action glowOn)
    {
        void Bare(string what)
        {
            if (Running(v).Count != 0) fails.Add($"{who}: {what} while hidden started {Running(v).Count} effect nodes");
            if (Glows(v) != 0) fails.Add($"{who}: {what} while hidden hung {Glows(v)} enchant glows");
        }
        EquipApplier.SetBattleStance(v, true);
        await Settle();
        Bare("the battle stance");
        rebuild();
        await Settle();
        Bare("a slot rebuilt");
        enchant();
        await Settle();
        Bare("an enchant result");
        glowOn();
        await Settle();
        Bare("the glow option on");
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var md = mb.LoadModel("male/m_body.nif");
        EquipApplier.EnchantEffectShown = () => true;
        int w = GlowingWeapon(mb, packs, md);
        if (w == 0) { fails.Add("no weapon hangs an enchant glow at 13"); return; }
        EquipItem[] Dress(int enchant) => new[] { new EquipItem { Id = Hat, Uid = Hat, Slot = EquipSlot.CP }, Weapon(w, enchant) };
        var equip = new EquipApplier(packs, mb) { EnchantGlow = true };
        var v = mb.Build(md, "Male");
        equip.Apply(v, md, 0, Dress(13));
        var pc = RemotePc.Create("Remote0", v, v.GetNode<AnimationPlayer>("Model/AnimationPlayer"), null, MoveConfig.SceneGravity,
            Vector3.Zero, 0f, new NxController.FaceGrids());
        pc.ItemEffectsShown = on => equip.SetItemEffectsShown(pc.Visual, on);   // as RemoteLayer wires it
        AddChild(pc.Body);
        await Settle();

        if (Running(v).Count == 0) { fails.Add($"hat {Hat}: no effect node when dressed"); return; }
        if (Glows(v) == 0) fails.Add($"weapon {w} at 13: no enchant glow when dressed");
        // the hat's effects in each stance, shown
        EquipApplier.SetBattleStance(v, true);
        await Settle();
        string battle = Names(v);
        EquipApplier.SetBattleStance(v, false);
        await Settle();
        string idle = Names(v);
        GD.Print($"item hide restart: weapon {w}; hat effects idle [{idle}] battle [{battle}]");
        var first = Running(v);

        pc.ApplyOptimal(true, false);
        await Settle();
        if (Ids(Running(v)) != Ids(first)) fails.Add("the optimizer mode that keeps the model changed the effects");

        pc.ApplyOptimal(true, true);
        await Settle();
        if (v.Visible) fails.Add("the optimizer's hide left the model shown");
        if (Running(v).Count != 0) fails.Add($"the optimizer's hide left {Running(v).Count} effect nodes running");
        if (Glows(v) != 0) fails.Add($"the optimizer's hide left {Glows(v)} enchant glows");
        await HiddenStaysBare(fails, "remote pc", v, () => equip.Reapply(v, Dress(13), EquipSlot.CP), () => equip.Reapply(v, Dress(15)),
            () => equip.RefreshEnchantGlow(v, true));
        pc.ApplyOptimal(false, true);
        await Settle();
        if (Names(v) != battle) fails.Add($"the optimizer's show played [{Names(v)}], not the battle stance's [{battle}]");
        if (Glows(v) == 0) fails.Add("the optimizer's show hung no enchant glow");
        var shownBattle = Running(v);
        EquipApplier.SetBattleStance(v, false);
        await Settle();
        if (Names(v) != idle) fails.Add($"back out of the battle stance: [{Names(v)}], not [{idle}]");
        var again = Running(v);
        if (again.Count != first.Count) fails.Add($"the optimizer's show started {again.Count} effect nodes, not {first.Count}");
        if (again.Any(n => first.Contains(n)) || shownBattle.Any(n => first.Contains(n)))
            fails.Add("the optimizer's show kept the old effect nodes, not new ones from their start");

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

        await OwnPc(fails, mb, packs, w, battle, idle);
    }

    /// <summary>The own pc's body hides (Player.SetBodyShown, PC::vfunc_23 pc.cpp:4632-4639): each stops the hat's effects
    /// and its show starts new ones.</summary>
    async System.Threading.Tasks.Task OwnPc(List<string> fails, ModelBuilder mb, PackSet packs, int w, string battle, string idle)
    {
        var slots = new[] { EquipSlot.CP, EquipSlot.RH, EquipSlot.LH };
        List<EquipItem> worn = null;
        List<EquipItem> Worn(int enchant) => worn.Where(i => !slots.Contains(i.Slot))
            .Append(new EquipItem { Id = Hat, Uid = Hat, Slot = EquipSlot.CP }).Append(Weapon(w, enchant)).ToList();
        List<EquipItem> WithHat(IReadOnlyList<EquipItem> items) { worn = items.ToList(); return Worn(13); }
        var (v, anim, _, bodyDir) = Look.PlayerLook.Build(mb, packs, WithHat, enchantGlow: true);
        var pc = Player.Create(v, anim, new NxController.FaceGrids());
        pc.Gender = bodyDir == "male" ? 0 : 1;
        pc.Weapons = EquipApplier.RigOf(v);
        AddChild(pc);
        pc.SetProcess(false); pc.SetPhysicsProcess(false);
        await Settle();
        var first = Running(v);
        if (first.Count == 0) { fails.Add($"own pc: hat {Hat}: no effect node when dressed"); pc.Free(); return; }
        if (Glows(v) == 0) fails.Add($"own pc: weapon {w} at 13: no enchant glow when dressed");

        // while hidden (the taxi hide) it stays bare; the show plays the battle stance's effects and the glow
        pc.ShowBody(false);
        await Settle();
        if (Glows(v) != 0) fails.Add($"own pc: the hide left {Glows(v)} enchant glows");
        await HiddenStaysBare(fails, "own pc", v, () => Look.PlayerLook.Redress(pc, Worn(13), EquipSlot.CP),
            () => Look.PlayerLook.RefreshWorn(pc, Worn(15)), () => Look.PlayerLook.RefreshEnchantGlows(true));
        pc.ShowBody(true);
        await Settle();
        if (Names(v) != battle) fails.Add($"own pc: the show played [{Names(v)}], not the battle stance's [{battle}]");
        if (Glows(v) == 0) fails.Add("own pc: the show hung no enchant glow");
        EquipApplier.SetBattleStance(v, false);
        await Settle();
        if (Names(v) != idle) fails.Add($"own pc: back out of the battle stance: [{Names(v)}], not [{idle}]");
        first = Running(v);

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
