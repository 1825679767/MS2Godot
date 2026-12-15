using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/worn_usable.tscn) that a built body draws what its wearer's tags allow: CEquipment::FUN_1411e46b0
/// (equipment.cpp:1283-1325) tags a worn item Expired / PCBang / VIP from its own tests, and the items under the first one the
/// wearer's PC::CanUseItem (pc.cpp:4683) passes Lower; a tagged item draws nothing and the item under it in the same slot draws.
/// For each limit the data has (PCBang, "vip", "wedding", item.cpp:1004-1022) and each body, the first such item in a
/// slot the starter look fills is worn on the other layer (EquipItem.Variant) than the starter item under it (a same-layer item would take the slot,
/// FUN_1411ec190): a wearer without the limit (EquipApplier.Apply's rule) draws the starter item (the wedding limit gives no tag:
/// the item), a wearer with it draws the flagged one, and a body without PC state (no rule) draws it by expiry alone. The same
/// item bound to another character draws too: CanUseItem refuses it, but the bind gives no tag. A
/// put-on (Reapply) keeps the wearer's rule. A fitting doll (PC bang grade 1, VIP flag, no wedding; fittingdollslot_1.cpp:263-264)
/// gets its own rule: an expired item hides, a wedding or bound item does not cover. Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when every look holds.
/// </summary>
public partial class WornUsableCheck : Node3D
{
    public override void _Ready()
    {
        var fails = new List<string>();
        try { Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"worn usable: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        var items = tables.Items;
        var models = tables.ItemModels;
        const long Now = 1_000_000;
        PcItemUse.Pc Pc(byte grade, long premium, short wedding) =>
            new() { CharacterId = 7, PcBangGrade = grade, PremiumTime = premium, WeddingState = wedding, ServerTime = () => Now };
        PcItemUse.WornRule Rule(PcItemUse.Pc pc) => PcItemUse.WornRule.Of(items.Get, () => pc);
        var deny = Rule(Pc(0, 0, 0));
        var allow = Rule(Pc(1, Now + 1, 3));
        int looks = 0;

        foreach (int gender in new[] { 0, 1 })
        {
            string dir = gender == 0 ? "male" : "female";
            var md = builder.LoadModel($"{dir}/{(gender == 0 ? "m_body.nif" : "f_body.nif")}");
            var (start, _) = Look.StarterLook.Build(packs, gender, 10, new Dictionary<string, int>(), 0);
            for (int i = 0; i < start.Count; i++) if (start[i].Uid == 0) start[i].Uid = 2001 + i;
            var filled = start.Where(i => i.Id != 0).ToDictionary(i => i.Slot, i => i.Id);
            var found = new Dictionary<string, (int Id, EquipSlot Slot)>();
            for (int id = 11_000_000; id < 16_000_000 && found.Count < 3; id++)
            {
                if (items.Get(id) is not { Type: 1 } d || !(d.PCBang || d.Vip || d.Wedding)) continue;
                if (d.GenderLimit != 2 && d.GenderLimit != gender) continue;
                string name = d.FirstSlot != "" ? d.FirstSlot : models.Get(d.ItemPreset) is { } m ? Ms2.Ui.Items.ItemModelTable.SlotName(m.FirstSlotType) : "";
                if (!Enum.TryParse<EquipSlot>(name, out var slot) || !filled.ContainsKey(slot)) continue;
                string kind = d.PCBang ? "PCBang" : d.Vip ? "vip" : "wedding";
                found.TryAdd(kind, (id, slot));
            }
            if (found.Count == 0) { fails.Add($"{dir}: no worn item with a limit in a starter slot"); continue; }
            foreach (var (kind, (id, slot)) in found)
            {
                var worn = start.Append(new EquipItem { Id = id, Uid = 3001, Slot = slot, Variant = 1 - (items.WornLayer(filled[slot]) ?? 0) }).ToList();
                var bound = worn.Select(i => i.Uid != 3001 ? i : new EquipItem { Id = i.Id, Uid = i.Uid, Slot = i.Slot, Variant = i.Variant,
                    Transfer = new ItemTransfer { HasBinding = true, BindingId = 7 + 9 } }).ToList();
                void Expect(string what, PcItemUse.WornRule rule, int want, bool reapply = false, List<EquipItem> look = null)
                {
                    look ??= worn;
                    var v = builder.Build(md, dir);
                    AddChild(v);
                    var equip = new EquipApplier(packs, builder);
                    if (reapply) { equip.Apply(v, md, gender, start, rule: rule); equip.Reapply(v, look); }
                    else equip.Apply(v, md, gender, look, rule: rule);
                    int got = equip.BuiltItem(v, slot);
                    looks++;
                    if (got != want) fails.Add($"{dir} {kind} {id} {slot} {what}: drew {got}, want {want}");
                    v.QueueFree();
                }
                // the wedding limit gives no tag of its own: the item draws, it only does not cover the one under it
                int untagged = kind == "wedding" ? id : filled[slot];
                Expect("wearer without the limit", deny, untagged);
                Expect("wearer without the limit, put on", deny, untagged, reapply: true);
                Expect("wearer with the limit", allow, id);
                Expect("no PC state", null, id);
                // bound to another character: CanUseItem refuses it (the Lower cover), but the bind gives no tag, so it draws
                Expect("bound to another character", allow, id, look: bound);
                Expect("bound to another character, put on", allow, id, reapply: true, look: bound);
                GD.Print($"worn usable: {dir} {kind} item {id} slot {slot} over {filled[slot]}");
            }
            DollChecks(fails, packs, builder, items, gender, start, found, Now, ref looks);
        }
        GD.Print($"worn usable: {looks} looks");
    }

    /// <summary>
    /// A FittingDollPC's worn tests (PcItemUse.FittingDoll, FittingDollPC::InitFromItem fittingdollslot_1.cpp:263-264, pc.cpp:4683-4700):
    /// the doll is a PC bang and VIP wearer, so a flagged item draws on it; its wedding state is 0, so a wedding limit item does not
    /// pass CanUseItem; the bind is skipped only with feature 0xd4; an expired item is tagged and draws nothing.
    /// </summary>
    void DollChecks(List<string> fails, PackSet packs, ModelBuilder builder, Ms2.Ui.Items.ItemDataTable items, int gender, List<EquipItem> start,
        Dictionary<string, (int Id, EquipSlot Slot)> found, long now, ref int looks)
    {
        string dir = gender == 0 ? "male" : "female";
        var equip = new EquipApplier(packs, builder) { ServerNow = () => now };
        var doll = new FittingDollEntity { Gender = gender };
        foreach (var (kind, (id, slot)) in found) doll.Worn[(byte)slot] = new EquipItem { Id = id, Uid = 4000 + id % 1000, Slot = slot };
        var visual = FittingDollLayer.BuildBody(builder, packs, equip, new Dictionary<int, Ms2.Formats.Model.ModelData>(), doll);
        AddChild(visual);
        looks++;
        var rule = equip.RuleOf(visual);
        if (rule == null) { fails.Add($"{dir} doll: no worn rule"); visual.QueueFree(); return; }
        foreach (var (kind, (id, slot)) in found)
        {
            var it = doll.Worn[(byte)slot];
            if (!rule.Shown(it)) fails.Add($"{dir} doll {kind} item {id}: tagged (the doll has the PC bang grade and VIP)");
            bool covers = rule.Covers(it);
            if (covers == (kind == "wedding")) fails.Add($"{dir} doll {kind} item {id}: covers {covers} (the doll's wedding state is 0)");
            if (kind != "wedding" && equip.BuiltItem(visual, slot) != id) fails.Add($"{dir} doll {kind} item {id}: not drawn");
        }
        var plain = start.First(i => i.Id != 0);
        var bound = new EquipItem { Id = plain.Id, Slot = plain.Slot, Transfer = new ItemTransfer { HasBinding = true, BindingId = 16 } };
        bool skipped = GameOptions.FeatureEnabled(0xd4);
        if (rule.Covers(bound) != skipped) fails.Add($"{dir} doll bound item: covers {rule.Covers(bound)}, want {skipped} (feature 0xd4 skips the bind)");
        var expired = new EquipItem { Id = plain.Id, Slot = plain.Slot, ExpiryTime = now - 1 };
        if (rule.Shown(expired)) fails.Add($"{dir} doll expired item: shown");
        GD.Print($"worn usable: {dir} doll ok (feature 0xd4 {skipped})");
        visual.QueueFree();
    }
}
