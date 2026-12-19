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
/// Headless check (res://tests/enchant_glow.tscn) of the enchant glow (CEquipItem::FUN_1411dd280, equipitem.cpp:499-518;
/// CEquipModel::FUN_141200230 / FUN_141203830, equipmodel.cpp:546-559, 1284-1320) and the option toggle over the field's
/// characters (worldservice_1.cpp:7271-7292):
/// <list type="bullet">
/// <item>a weapon enchanted to 13 hangs its glow on the weapon's Point01 node; one at 3 hangs none;</item>
/// <item>the option off takes every glow off, on puts it back; an applier that does not show the glow (a dialog's avatar)
/// hangs none; the character select preview's (CharacterListScene.PreviewEquip) and a fitting doll's
/// (FittingDollLayer.DollEquip through BuildBody) hang it;</item>
/// <item>an enchant result read in place (no slot forced) keeps the weapon's meshes; the same grade keeps the glow node,
/// another grade swaps only the glow; a weapon taken off from under a weapon skin takes the skin's glow off;</item>
/// <item>a dialog avatar's body (PlayerLook.Build's default) hangs no glow, the field's does; the player's enchant result
/// (PlayerLook.RefreshWorn) rebuilds no mesh and keeps the rig;</item>
/// <item>20 toggles leave the engine's node count where it was;</item>
/// <item>12 characters with glowing weapons: no managed bytes per frame more with the glow than without.</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class EnchantGlowCheck : Node
{
    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"enchant glow: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static EquipItem Weapon(int id, int enchant) => new() { Id = id, Uid = id, Slot = EquipSlot.RH, Enchant = new ItemEnchant { Level = enchant } };

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var md = mb.LoadModel("male/m_body.nif");
        var applier = new EquipApplier(packs, mb) { EnchantGlow = true };
        EquipApplier.EnchantEffectShown = () => true;

        // the first weapons of each one-handed and two-handed prefix that hang a glow at 13
        var weapons = new List<int>();
        var tried = 0;
        foreach (int prefix in Enumerable.Range(130, 30))
        {
            string entry = $"itemmodel/{prefix}.xml";
            IEnumerable<int> ids = packs.Exists("Xml", entry)
                ? PackXml.Parse(packs.Read("Xml", entry)).Descendants("ItemModel").Select(e => (int)e.Attribute("id"))
                : Ms2.Formats.World.PerFileTable.ItemModels(packs, prefix)?.Descendants("ItemModel").Select(e => (int)e.Attribute("id")) ?? Enumerable.Empty<int>();
            foreach (int id in ids.Where(i => i / 100000 == prefix).Take(4))
            {
                tried++;
                var probe = mb.Build(md, "Male"); AddChild(probe);
                applier.Apply(probe, md, 0, new[] { Weapon(id, 13) });
                if (applier.GlowNodes(probe) > 0) { weapons.Add(id); probe.Free(); break; }
                probe.Free();
            }
            if (weapons.Count >= 6) break;
        }
        GD.Print($"enchant glow: {weapons.Count} glowing weapons of {tried} tried: {string.Join(" ", weapons)}; glows hung {applier.EnchantGlows}, left out {applier.EnchantGlowsOpen}");
        if (weapons.Count == 0) { fails.Add($"no weapon of {tried} hangs an enchant glow at level 13"); return; }

        int w = weapons[0];
        var v = mb.Build(md, "Male"); AddChild(v);
        applier.Apply(v, md, 0, new[] { Weapon(w, 13) });
        await Settle();
        var glows = v.FindChildren("itemenchant_RH", "", true, false);
        if (glows.Count == 0) fails.Add($"weapon {w} at 13: no itemenchant_RH node");
        foreach (var g in glows)
        {
            if (g.GetParent() is not MeshInstance3D and not Skeleton3D) fails.Add($"glow node under {g.GetParent()?.GetType().Name}, not the weapon");
            if (g.GetChildCount() == 0) fails.Add("glow node holds no effect");
        }

        // an enchant result read in place (no slot forced): the same grade keeps the weapon's meshes and its glow node, the
        // next grade swaps only the glow (CEquipModel::FUN_141203660, equipmodel.cpp:1241-1280)
        var meshes13 = MeshIds(v, w); var glow13 = GlowIds(v);
        applier.Reapply(v, new[] { Weapon(w, 14) }); await Settle();
        if (applier.SlotsRebuilt != 0) fails.Add($"weapon {w} 13 -> 14: {applier.SlotsRebuilt} slots rebuilt, want 0");
        if (!MeshIds(v, w).SequenceEqual(meshes13)) fails.Add($"weapon {w} 13 -> 14 (same grade): the weapon meshes were rebuilt");
        if (glow13.Length == 0 || !GlowIds(v).SequenceEqual(glow13)) fails.Add($"weapon {w} 13 -> 14 (same grade): the glow node was replaced");
        applier.Reapply(v, new[] { Weapon(w, 15) }); await Settle();
        if (!MeshIds(v, w).SequenceEqual(meshes13)) fails.Add($"weapon {w} 14 -> 15: the weapon meshes were rebuilt");
        if (GlowIds(v) is var glow15 && (glow15.Length == 0 || glow15.Intersect(glow13).Any())) fails.Add($"weapon {w} 14 -> 15 (next grade): the glow node was not swapped");
        applier.Reapply(v, new[] { Weapon(w, 3) }); await Settle();
        if (applier.GlowNodes(v) != 0) fails.Add($"weapon {w} at 3 (no slot forced): {applier.GlowNodes(v)} glow nodes, want none (no grade below 5)");
        if (!MeshIds(v, w).SequenceEqual(meshes13)) fails.Add($"weapon {w} 15 -> 3: the weapon meshes were rebuilt");
        applier.Reapply(v, new[] { Weapon(w, 15) }); await Settle();
        if (applier.GlowNodes(v) == 0) fails.Add($"weapon {w} back at 15 (no slot forced): no glow");
        applier.Reapply(v, new[] { Weapon(w, 3) }, EquipSlot.RH); await Settle();
        if (applier.GlowNodes(v) != 0) fails.Add($"weapon {w} put on again at 3: {applier.GlowNodes(v)} glow nodes, want none");
        applier.Reapply(v, new[] { Weapon(w, 15) }, EquipSlot.RH); await Settle();
        if (applier.GlowNodes(v) == 0) fails.Add($"weapon {w} put on again at 15: no glow");

        applier.RefreshEnchantGlow(v, false); await Settle();
        if (applier.GlowNodes(v) != 0 || v.FindChildren("itemenchant_*", "", true, false).Count != 0) fails.Add("option off: a glow stays");
        applier.RefreshEnchantGlow(v, true); await Settle();
        if (applier.GlowNodes(v) == 0) fails.Add("option on again: no glow");

        var avatar = new EquipApplier(packs, mb);
        var a = mb.Build(md, "Male"); AddChild(a);
        avatar.Apply(a, md, 0, new[] { Weapon(w, 13) }); await Settle();
        if (avatar.GlowNodes(a) != 0) fails.Add("an applier without EnchantGlow hung a glow");
        a.Free();

        // the character select preview is a full MyPC (unit_14107ac30_tcreatecharinfo.cpp:364-439): its weapon glows as on the field
        var select = Ms2Godot.Ui.CharacterListScene.PreviewEquip(packs, mb);
        var sp = mb.Build(md, "Male"); AddChild(sp);
        select.Apply(sp, md, 0, new[] { Weapon(w, 13) }); await Settle();
        if (select.GlowNodes(sp) == 0) fails.Add($"the character select preview: weapon {w} at 13 hangs no glow");
        sp.Free();

        // a fitting doll dresses through the same equip path (FittingDollPC::InitFromItem, fittingdollslot_1.cpp:258-286)
        var doll = new Ms2.Ui.Hud.FittingDollEntity { Gender = 0 };
        doll.Worn[(byte)EquipSlot.RH] = Weapon(w, 13);
        var dollEquip = FittingDollLayer.DollEquip(packs, mb);
        var dv = FittingDollLayer.BuildBody(mb, packs, dollEquip, new Dictionary<int, Ms2.Formats.Model.ModelData>(), doll);
        AddChild(dv); await Settle();
        if (dollEquip.GlowNodes(dv) == 0) fails.Add($"a fitting doll: weapon {w} at 13 hangs no glow");
        dv.Free();

        await SkinOverWeapon(fails, packs, mb, md, applier, w);
        await PlayerBodies(fails, mb, packs, w);

        GC.Collect(); GC.WaitForPendingFinalizers(); await Settle();
        int nodes0 = (int)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        for (int i = 0; i < 20; i++) { applier.RefreshEnchantGlow(v, i % 2 == 1); await Settle(); }
        GC.Collect(); GC.WaitForPendingFinalizers(); await Settle();
        int nodes1 = (int)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        if (nodes1 != nodes0) fails.Add($"engine node count {nodes0} -> {nodes1} after 20 toggles");
        v.Free();

        // 12 characters, each with a glowing weapon
        var crowd = new List<Node3D>();
        for (int i = 0; i < 12; i++)
        {
            var c = mb.Build(md, "Male"); AddChild(c);
            c.Position = new Vector3(i * 2f, 0, 0);
            applier.Apply(c, md, 0, new[] { Weapon(weapons[i % weapons.Count], 5 + i % 11) });
            crowd.Add(c);
        }
        await Settle();
        int crowdGlows = crowd.Sum(applier.GlowNodes);
        int glowSubtree = crowd.Sum(c => c.FindChildren("itemenchant_*", "", true, false).Sum(g => Count(g)));
        await Measure(240);     // the crowd's first frames are not the glow's
        double bytesOn = await Measure(240);
        foreach (var c in crowd) applier.RefreshEnchantGlow(c, false);
        await Settle();
        double bytesOff = await Measure(240);
        GD.Print($"enchant glow: 12 characters, {crowdGlows} glow nodes ({glowSubtree} nodes under them); " +
                 $"managed {bytesOn:F1} B/frame with the glow, {bytesOff:F1} B/frame without (the check's own awaits)");
        if (bytesOn > bytesOff + 1) fails.Add($"the glow allocates per frame: {bytesOn:F1} B/frame against {bytesOff:F1}");
        if (crowdGlows < 12) fails.Add($"12 characters hung {crowdGlows} glows");
        foreach (var c in crowd) c.Free();
    }

    /// <summary>
    /// A weapon skin over a +13 weapon shows the weapon's glow; the weapon taken off from under it (the skin stays the slot's
    /// shown model, nothing is rebuilt) takes the glow off, a +15 put on under it puts it back (FUN_141203830 reads the
    /// item worn under the skin). Skipped with a line when the data has no weapon skin that glows over this weapon.
    /// </summary>
    async System.Threading.Tasks.Task SkinOverWeapon(List<string> fails, PackSet packs, ModelBuilder mb, Ms2.Formats.Model.ModelData md, EquipApplier applier, int w)
    {
        EquipItem skin = null;
        int looked = 0, skins = 0;
        foreach (int prefix in Enumerable.Range(130, 30))
        {
            string entry = $"itemmodel/{prefix}.xml";
            IEnumerable<int> ids = packs.Exists("Xml", entry)
                ? PackXml.Parse(packs.Read("Xml", entry)).Descendants("ItemModel").Select(e => (int)e.Attribute("id"))
                : Ms2.Formats.World.PerFileTable.ItemModels(packs, prefix)?.Descendants("ItemModel").Select(e => (int)e.Attribute("id")) ?? Enumerable.Empty<int>();
            foreach (int id in ids.Where(i => i / 100000 == prefix))
            {
                if (++looked > 6000 || skins >= 12) break;
                if (!applier.IsSkin(id)) continue;
                skins++;
                var candidate = new EquipItem { Id = id, Uid = 7001, Slot = EquipSlot.RH };
                var probe = mb.Build(md, "Male"); AddChild(probe);
                applier.Apply(probe, md, 0, new[] { Weapon(w, 13), candidate });
                bool glows = applier.GlowNodes(probe) > 0;
                probe.Free();
                if (glows) { skin = candidate; break; }
            }
            if (skin != null || looked > 6000 || skins >= 12) break;
        }
        if (skin == null) { GD.Print($"enchant glow: skin over weapon skipped, no glowing weapon skin in {looked} items ({skins} skins)"); return; }
        GD.Print($"enchant glow: skin {skin.Id} over weapon {w}");
        var s = mb.Build(md, "Male"); AddChild(s);
        applier.Apply(s, md, 0, new[] { Weapon(w, 13), skin }); await Settle();
        if (applier.GlowNodes(s) == 0) fails.Add($"skin {skin.Id} over weapon {w} at 13: no glow");
        applier.Reapply(s, new[] { skin }); await Settle();
        if (applier.GlowNodes(s) != 0) fails.Add($"weapon {w} taken off from under skin {skin.Id}: {applier.GlowNodes(s)} glow nodes stay");
        applier.Reapply(s, new[] { Weapon(w, 15), skin }); await Settle();
        if (applier.GlowNodes(s) == 0) fails.Add($"weapon {w} at 15 put on under skin {skin.Id}: no glow");
        s.Free();
    }

    /// <summary>
    /// The bodies PlayerLook builds: a field body (enchantGlow) hangs its +13 weapon's glow, a dialog avatar's or portrait's
    /// (the default) hangs none (CEquipModel::FUN_141203cf0, equipmodel.cpp:1321-1335); and an enchant result read on the
    /// field body (PlayerLook.RefreshWorn, the enchant dialog's store) rebuilds no weapon mesh and keeps the player's rig.
    /// </summary>
    async System.Threading.Tasks.Task PlayerBodies(List<string> fails, ModelBuilder mb, PackSet packs, int w)
    {
        List<EquipItem> Dress(IReadOnlyList<EquipItem> items, int level) =>
            items.Where(i => i.Slot is not EquipSlot.RH and not EquipSlot.LH).Append(Weapon(w, level)).ToList();
        var (dialog, _, _, _) = Look.PlayerLook.Build(mb, packs, items => Dress(items, 13));
        AddChild(dialog); await Settle();
        int dialogGlows = dialog.FindChildren("itemenchant_*", "", true, false).Count;
        if (dialogGlows != 0) fails.Add($"a dialog avatar body (PlayerLook.Build default) hung {dialogGlows} enchant glow nodes");
        dialog.Free();

        var (visual, anim, _, bodyDir) = Look.PlayerLook.Build(mb, packs, items => Dress(items, 13), enchantGlow: true);
        var pc = Player.Create(visual, anim, new Movement.NxController.FaceGrids());
        pc.Gender = bodyDir == "male" ? 0 : 1;
        pc.Weapons = EquipApplier.RigOf(visual);
        AddChild(pc);
        pc.SetProcess(false); pc.SetPhysicsProcess(false);
        await Settle();
        if (visual.FindChildren("itemenchant_*", "", true, false).Count == 0) fails.Add("a field body (enchantGlow) hung no glow on its +13 weapon");
        var worn = Dress(Look.PlayerLook.OfflineWorn, 13);
        var meshes = MeshIds(visual, w); var glow = GlowIds(visual); var rig = pc.Weapons;
        int r14 = Look.PlayerLook.RefreshWorn(pc, Dress(worn, 14)); await Settle();
        if (r14 != 0) fails.Add($"enchant result 13 -> 14 on the player: RefreshWorn rebuilt {r14} slots, want 0");
        if (!MeshIds(visual, w).SequenceEqual(meshes) || meshes.Length == 0) fails.Add("enchant result 13 -> 14 on the player: the weapon meshes were rebuilt");
        if (!GlowIds(visual).SequenceEqual(glow)) fails.Add("enchant result 13 -> 14 on the player: the glow node was replaced");
        int r15 = Look.PlayerLook.RefreshWorn(pc, Dress(worn, 15)); await Settle();
        if (r15 != 0 || !MeshIds(visual, w).SequenceEqual(meshes)) fails.Add($"enchant result 14 -> 15 on the player: {r15} slots rebuilt, weapon meshes kept {MeshIds(visual, w).SequenceEqual(meshes)}");
        if (GlowIds(visual) is var g15 && (g15.Length == 0 || g15.Intersect(glow).Any())) fails.Add("enchant result 14 -> 15 on the player: the glow was not swapped");
        if (pc.Weapons != rig) fails.Add("an enchant result gave the player a new weapon rig");
        pc.Free();
    }

    /// <summary>The live mesh nodes of item <paramref name="id"/>'s model.</summary>
    static ulong[] MeshIds(Node3D v, int id) =>
        v.FindChildren($"eq{id}_*", "MeshInstance3D", true, false).Where(n => !n.IsQueuedForDeletion())
            .Select(n => n.GetInstanceId()).OrderBy(x => x).ToArray();

    /// <summary>The live glow nodes of the right hand.</summary>
    static ulong[] GlowIds(Node3D v) =>
        v.FindChildren("itemenchant_RH", "", true, false).Where(n => !n.IsQueuedForDeletion())
            .Select(n => n.GetInstanceId()).OrderBy(x => x).ToArray();

    /// <summary>The main thread's managed bytes per frame over <paramref name="frames"/> frames (the frame time is the live
    /// frame probe's: a headless frame waits for its cap).</summary>
    async System.Threading.Tasks.Task<double> Measure(int frames)
    {
        for (int i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        long b1 = GC.GetAllocatedBytesForCurrentThread();
        return (b1 - b0) / (double)frames;
    }

    static int Count(Node n) { int c = 1; foreach (var ch in n.GetChildren()) c += Count(ch); return c; }

    async System.Threading.Tasks.Task Settle()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
