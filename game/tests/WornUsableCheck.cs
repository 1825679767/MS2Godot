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
/// Headless check (res://tests/worn_usable.tscn) that a built body draws what its wearer's PC::CanUseItem (pc.cpp:4683) allows:
/// CEquipment::FUN_1411e46b0 (equipment.cpp:1283-1325) tags a worn item the PC may not use and the item under it in the same
/// slot draws. For each limit the data has (PCBang, "vip", "wedding", item.cpp:1004-1022) and each body, the first such item in a
/// slot the starter look fills is worn on the other layer (EquipItem.Variant) than the starter item under it (a same-layer item would take the slot,
/// FUN_1411ec190): a wearer without the limit (EquipApplier.Apply's canUse) draws the
/// starter item, a wearer with it draws the flagged one, and a body without PC state (no canUse) draws it by expiry alone. A
/// put-on (Reapply) keeps the wearer's rule. Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when every look holds.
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
        Func<EquipItem, bool> Rule(PcItemUse.Pc pc) => it => PcItemUse.CanUseItem(it, items.Get(it.Id), pc);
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
                void Expect(string what, Func<EquipItem, bool> canUse, int want, bool reapply = false)
                {
                    var v = builder.Build(md, dir);
                    AddChild(v);
                    var equip = new EquipApplier(packs, builder);
                    if (reapply) { equip.Apply(v, md, gender, start, canUse: canUse); equip.Reapply(v, worn); }
                    else equip.Apply(v, md, gender, worn, canUse: canUse);
                    int got = equip.BuiltItem(v, slot);
                    looks++;
                    if (got != want) fails.Add($"{dir} {kind} {id} {slot} {what}: drew {got}, want {want}");
                    v.QueueFree();
                }
                Expect("wearer without the limit", deny, filled[slot]);
                Expect("wearer without the limit, put on", deny, filled[slot], reapply: true);
                Expect("wearer with the limit", allow, id);
                Expect("no PC state", null, id);
                GD.Print($"worn usable: {dir} {kind} item {id} slot {slot} over {filled[slot]}");
            }
        }
        GD.Print($"worn usable: {looks} looks");
    }
}
