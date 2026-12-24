using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/own_redress.tscn) of PlayerLook.Redress, the own body's path for a put-on / put-off
/// (MyPC::vfunc_127 / vfunc_128 then PC::FUN_141656710, pc.cpp:1400-1459), on the body the field builds (PlayerLook.Build,
/// the offline starter look):
/// <list type="bullet">
/// <item>a cap put on hangs its model under the skeleton, and the body shows what a fresh Apply of the same look shows;</item>
/// <item>the cap taken off leaves no node of it, and the body is the starting look again;</item>
/// <item>the player takes the rebuilt weapon rig (the one EquipApplier keeps for the body), and in the battle stance the
/// weapons stay in the hands across the change;</item>
/// <item>an object weapon held (HeldItem.WornEquip, PC::vfunc_127 from FUN_14165f1f0 on layer 5) hangs its model in the
/// right hand in place of the worn weapon, keeps the worn left hand item, and gives the ObjectWeapon_Type?_ prefix in the
/// battle stance (UpdateWeaponAction with the item in both hands); let go, the body is the starting look again;</item>
/// <item>an enchant refresh (RefreshWorn) of a body whose cap a Customize tag hides keeps the ear fold of that cap, as the put-on
/// of the same look does (FUN_1411eacf0 asks no tag, FUN_1411e1860(6, 6, 0) only CanUseItem);</item>
/// <item>a body PlayerLook did not build is not touched (false).</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class OwnRedressCheck : Node3D
{
    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"own redress: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    // the crown of the client capture (map 2000110), else the first cap model the data has
    const int Crown = 11300000;

    /// <summary>The ear under a cap that folds it and a Customize tag hides: a put-on and a refresh of the same look both keep the
    /// folded ear model.</summary>
    static async System.Threading.Tasks.Task HiddenCapRefresh(List<string> fails, Player pc, PackSet packs, ModelBuilder builder,
        List<int> caps, List<EquipItem> start)
    {
        const int Ear = 10500001;
        var probe = new EquipApplier(packs, builder);
        bool ForGender(System.Xml.Linq.XElement a) => AssetGender.Matches((string)a.Attribute("gender"), pc.Gender);
        int fold = caps.FirstOrDefault(c => probe.WornModel(c) is { } m && Ms2.Ui.Items.CapModelVariant.EarsFold(null, m, true, ForGender));
        var withEar = start.Append(new EquipItem { Id = Ear, Uid = 9003, Slot = EquipSlot.ER }).ToList();
        if (fold == 0 || !Look.PlayerLook.Redress(pc, withEar)) { fails.Add("hidden cap refresh: no folding cap or no ear to dress"); return; }
        await pc.ToSignal(pc.GetTree(), SceneTree.SignalName.ProcessFrame);
        string own = Look.PlayerLook.BuiltModelName(pc, EquipSlot.ER);
        string folded = Ms2.Ui.Items.CapModelVariant.Folded(own ?? "", true);
        var tagged = new[] { new EquipItem { Id = fold, Uid = 9001, Slot = EquipSlot.CP } };
        Look.PlayerLook.Redress(pc, withEar, tagged: tagged);
        await pc.ToSignal(pc.GetTree(), SceneTree.SignalName.ProcessFrame);
        string put = Look.PlayerLook.BuiltModelName(pc, EquipSlot.ER);
        if (put != folded || folded == own) fails.Add($"hidden cap {fold} put on: the ear wears {put}, the client {folded} (own {own})");
        Look.PlayerLook.RefreshWorn(pc, withEar, tagged: tagged);
        await pc.ToSignal(pc.GetTree(), SceneTree.SignalName.ProcessFrame);
        string refreshed = Look.PlayerLook.BuiltModelName(pc, EquipSlot.ER);
        if (refreshed != folded) fails.Add($"hidden cap {fold} refreshed (enchant): the ear wears {refreshed}, the client {folded}");
        Look.PlayerLook.Redress(pc, start);
        await pc.ToSignal(pc.GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        // the item models as EquipApplier.FindModel reads them (GMS2: one file per preset)
        var models = packs.Exists("Xml", "itemmodel/113.xml") ? PackXml.Parse(packs.Read("Xml", "itemmodel/113.xml"))
            : Ms2.Formats.World.PerFileTable.ItemModels(packs, 113);
        var caps = (models?.Descendants("ItemModel") ?? Enumerable.Empty<System.Xml.Linq.XElement>())
            .Select(e => (int)e.Attribute("id")).Where(i => i / 100000 == 113).ToList();
        if (caps.Count == 0) { fails.Add("no cap models"); return; }
        int capId = caps.Contains(Crown) ? Crown : caps[0];

        var (visual, anim, md, bodyDir) = Look.PlayerLook.Build(builder, packs);   // Field.SpawnPlayer's body
        var pc = Player.Create(visual, anim, new Movement.NxController.FaceGrids());
        pc.Gender = bodyDir == "male" ? 0 : 1;
        pc.Weapons = EquipApplier.RigOf(visual);
        AddChild(pc);
        pc.SetProcess(false); pc.SetPhysicsProcess(false);
        var start = Look.PlayerLook.OfflineWorn.Where(i => i.Slot != EquipSlot.CP).ToList();
        if (!Look.PlayerLook.Redress(pc, start)) fails.Add("Redress refused the body PlayerLook built");
        await Settle();
        string startLook = Describe(visual);
        pc.SetBattleStance(true);
        if (!pc.WeaponsHeld) fails.Add($"the starter look holds no weapon in the battle stance (items {string.Join(" ", start.Select(i => i.Id))})");

        // PC::FUN_141659000 (pc.cpp:2494): the cube mode puts the weapons away in the battle stance, also on a rebuilt look
        pc.Craft = new Player.CraftStance { InCubeMode = true };
        pc.SetBattleStance(true);
        if (pc.WeaponsHeld) fails.Add("cube mode: the weapons stay in the hands in the battle stance");
        pc.SetWeapons(pc.Weapons);
        if (pc.WeaponsHeld) fails.Add("cube mode: a rebuilt look takes the weapons into the hands");
        pc.Craft = default;
        pc.SetBattleStance(true);
        if (!pc.WeaponsHeld) fails.Add("cube mode over: the weapons are not in the hands again");

        var cap = new EquipItem { Id = capId, Uid = 9001, Slot = EquipSlot.CP };
        var worn = start.Append(cap).ToList();
        var rigBefore = pc.Weapons;
        if (!Look.PlayerLook.Redress(pc, worn)) fails.Add("put on: Redress returned false");
        await Settle();
        if (!Nodes(visual).Any(n => n.StartsWith($"eq{capId}_"))) fails.Add($"put on: no eq{capId} node under the skeleton");
        if (pc.Weapons != EquipApplier.RigOf(visual)) fails.Add("put on: the player keeps the old weapon rig");
        if (pc.Weapons == rigBefore) fails.Add("put on: the rig was not rebuilt (nothing to check the stance on)");
        if (!pc.WeaponsHeld) fails.Add("put on: the weapons left the hands in the battle stance");
        SameAsFresh(fails, builder, packs, md, pc.Gender, visual, "put on", worn);

        // Customize::HideSlot / ShowSlot (CP = 6): cap stays worn in MyCharacter.Equips while hidden from the 3D look
        var hiddenMe = new MyCharacter { Equips = worn, Outfit2 = Array.Empty<EquipItem>() };
        hiddenMe.SetSlotHidden(EquipSlot.CP, true);
        if (!Look.PlayerLook.Redress(pc, WornEquips.Look(hiddenMe.Equips, hiddenMe.Outfit2, true, hiddenMe.HiddenSlots)))
            fails.Add("hide cap: Redress returned false");
        await Settle();
        if (Nodes(visual).Any(n => n.StartsWith($"eq{capId}_"))) fails.Add($"hide cap: eq{capId} still under skeleton while CP hidden");
        if (!hiddenMe.Equips.Any(e => e.Slot == EquipSlot.CP)) fails.Add("hide cap: cap left MyCharacter.Equips");
        hiddenMe.SetSlotHidden(EquipSlot.CP, false);
        if (!Look.PlayerLook.Redress(pc, WornEquips.Look(hiddenMe.Equips, hiddenMe.Outfit2, true, hiddenMe.HiddenSlots)))
            fails.Add("show cap: Redress returned false");
        await Settle();
        if (!Nodes(visual).Any(n => n.StartsWith($"eq{capId}_"))) fails.Add($"show cap: eq{capId} missing after showing CP");

        if (!Look.PlayerLook.Redress(pc, start)) fails.Add("put off: Redress returned false");
        await Settle();
        if (Nodes(visual).Any(n => n.StartsWith($"eq{capId}_"))) fails.Add($"put off: an eq{capId} node is still under the skeleton");
        if (Describe(visual) != startLook) fails.Add($"put off: not the starting look\n    want: {startLook}\n    got:  {Describe(visual)}");
        if (!pc.WeaponsHeld) fails.Add("put off: the weapons left the hands in the battle stance");
        SetNamePrefix(fails, pc);
        await HiddenCapRefresh(fails, pc, packs, builder, caps, start);

        await Held(fails, pc, visual, start, startLook, HeldIds.FirstOrDefault(i => LiveSession.WornLayer(i) != null));
        await Held(fails, pc, visual, start, startLook, Flamethrower);

        var other = builder.Build(md, "Other");     // Player.Create parents it
        var stranger = Player.Create(other, other.GetNode<AnimationPlayer>("Model/AnimationPlayer"), new Movement.NxController.FaceGrids());
        if (Look.PlayerLook.Redress(stranger, worn)) fails.Add("a body PlayerLook did not dress was redressed");
        stranger.Free();
    }

    // the KMS and GMS2 181 group's first lift item (a weapon cube's train, model ca_liftup_train_A01); the flamethrower,
    // whose only nif is in its model's LH group
    /// <summary>PC::vfunc_60 (pc.cpp:1737-1749): the weapon action's prefix while the weapons are held, else the set name.</summary>
    static void SetNamePrefix(List<string> fails, Player pc)
    {
        const string set = "Check_";
        pc.SetName = set;
        string held = pc.Weapons is { HasAction: true } w ? w.Prefix : set;
        if (pc.WeaponPrefix != held) fails.Add($"set name: held prefix '{pc.WeaponPrefix}', want '{held}'");
        pc.SetBattleStance(false);
        if (pc.WeaponsHeld) fails.Add("set name: the weapons stay in the hands out of the battle stance");
        else if (pc.WeaponPrefix != set) fails.Add($"set name: prefix '{pc.WeaponPrefix}' out of the battle stance, want the set name");
        pc.SetName = "";
        if (!pc.WeaponsHeld && pc.WeaponPrefix != "") fails.Add($"set name: prefix '{pc.WeaponPrefix}' with no set name, want \"\"");
        pc.SetBattleStance(true);
    }

    static readonly int[] HeldIds = { 18100005, 18100004, 18000002 };
    const int Flamethrower = 18300001;

    async System.Threading.Tasks.Task Held(List<string> fails, Player pc, Node3D visual, List<EquipItem> start, string startLook, int id)
    {
        var held = new Ms2.Ui.HeldItem();
        if (id == 0 || !held.Hold(id, true) || held.WornEquip(LiveSession.WornLayer) is not { } worn) { fails.Add($"hold {id}: no object weapon with a model"); return; }
        var rh = start.LastOrDefault(i => i.Slot == EquipSlot.RH);
        var lh = start.LastOrDefault(i => i.Slot == EquipSlot.LH);
        if (!Look.PlayerLook.Redress(pc, start, held: worn)) fails.Add("hold: Redress returned false");
        await Settle();
        if (!Nodes(visual).Any(n => n.StartsWith($"eq{id}_"))) fails.Add($"hold: no eq{id} node under the skeleton ({Describe(visual)})");
        if (rh != null && Nodes(visual).Any(n => n.StartsWith($"eq{rh.Id}_"))) fails.Add($"hold: the worn right hand {rh.Id} still hangs");
        // an object weapon's model (itemmodel/180-183) has RH and LH groups: held, it is stored in every group's slot over the
        // worn items (FUN_1411ec190, equipment.cpp:2182-2193), which are tagged Lower (FUN_1411e46b0, :1309-1323), so the worn
        // left hand item draws nothing until it is let go
        if (lh != null && Nodes(visual).Any(n => n.StartsWith($"eq{lh.Id}_"))) fails.Add($"hold: the worn left hand {lh.Id} still hangs under the held object");
        string want = $"ObjectWeapon_Type{(char)('A' + id / 100000 - 180)}_";
        if (pc.Weapons != EquipApplier.RigOf(visual)) fails.Add("hold: the player keeps the old weapon rig");
        if (pc.Weapons?.Prefix != want) fails.Add($"hold: prefix '{pc.Weapons?.Prefix}', want {want}");
        if (!pc.WeaponsHeld || pc.Weapons?.ActivePrefix != want) fails.Add($"hold: battle stance active prefix '{pc.Weapons?.ActivePrefix}'");
        held.Release();
        if (!Look.PlayerLook.Redress(pc, start, held: held.WornEquip(LiveSession.WornLayer))) fails.Add("let go: Redress returned false");
        await Settle();
        if (Nodes(visual).Any(n => n.StartsWith($"eq{id}_"))) fails.Add($"let go: an eq{id} node is still under the skeleton");
        if (Describe(visual) != startLook) fails.Add($"let go: not the starting look\n    want: {startLook}\n    got:  {Describe(visual)}");
        if (pc.Weapons?.Prefix == want) fails.Add("let go: the ObjectWeapon prefix stays");
    }

    static void SameAsFresh(List<string> fails, ModelBuilder builder, PackSet packs, Ms2.Formats.Model.ModelData md, int gender,
        Node3D v, string what, IEnumerable<EquipItem> look)
    {
        var f = builder.Build(md, "Fresh");
        new EquipApplier(packs, builder) { Palettes = new Look.ColorPalettes(packs) }.Apply(f, md, gender, look);
        string want = Describe(f), got = Describe(v);
        if (want != got) fails.Add($"{what}: differs from a fresh Apply\n    fresh: {want}\n    got:   {got}");
        f.Free();
    }

    async System.Threading.Tasks.Task Settle()
    {
        for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    static IEnumerable<string> Nodes(Node3D v) =>
        v.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName).FindChildren("*", "", true, false)
            .Where(n => !n.IsQueuedForDeletion()).Select(n => n.Name.ToString());

    /// <summary>The mesh nodes under the skeleton (without the unique-name suffix Godot adds) and their visibility, sorted
    /// (no materials: the fresh Apply has no skin colour).</summary>
    static string Describe(Node3D v) =>
        string.Join(",", v.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName).FindChildren("*", "MeshInstance3D", true, false)
            .Cast<MeshInstance3D>().Where(m => !m.IsQueuedForDeletion())
            .Select(m => $"{System.Text.RegularExpressions.Regex.Replace(m.Name.ToString(), "@.*", "")}:{(m.Visible ? 1 : 0)}")
            .OrderBy(s => s, StringComparer.Ordinal));
}
