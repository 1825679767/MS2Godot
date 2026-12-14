using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The whole list of the worn items a PC may not always use (the data's PCBang, "vip" and "wedding" limits, item.cpp:1004-1022), on
/// both data sets: CEquipment::FUN_1411e46b0 (equipment.cpp:1283-1325) tags an item the wearer's PC::CanUseItem (pc.cpp:4683)
/// refuses, and the plain layer 0 item worn under it in the same slot draws instead of the layer 1 (outfit) one. A PC with no PC bang grade, no premium time and no
/// wedding in progress draws the plain item; a PC with all three draws the flagged one.
/// </summary>
[DataFixture]
public class WornUsableSweepTests
{
    static readonly PerDataSet<ItemDataTable> itemsBySet = new();
    static readonly PerDataSet<ItemModelTable> modelsBySet = new();
    static readonly PerDataSet<PackSet> packsBySet = new();
    static PackSet Packs() => packsBySet.Value ??= new PackSet(DataSets.Dir());
    static ItemDataTable Items() => itemsBySet.Value ??= new ItemDataTable(Packs());
    static ItemModelTable Models() => modelsBySet.Value ??= new ItemModelTable(Packs());

    /// <summary>The item's first worn slot: the GMS2 item file names it (&lt;slots&gt;&lt;slot name&gt;); the KMS item data keeps
    /// it on the item's model (itemmodel, the first slot of its itemPreset).</summary>
    static EquipSlot? SlotOf(ItemData d, ItemModelTable models)
    {
        string name = d.FirstSlot != "" ? d.FirstSlot : models.Get(d.ItemPreset) is { } m ? ItemModelTable.SlotName(m.FirstSlotType) : "";
        return Enum.TryParse<EquipSlot>(name, out var s) && s != EquipSlot.Unknown ? s : null;
    }

    const long Now = 1_000_000;
    const int PlainId = 1;
    static readonly ItemData Plain = new() { Id = PlainId, Type = 1 };

    static PcItemUse.Pc Pc(byte grade, long premium, short wedding) =>
        new() { CharacterId = 7, PcBangGrade = grade, PremiumTime = premium, WeddingState = wedding, ServerTime = () => Now };

    static List<EquipItem> Drawn(ItemData flagged, EquipSlot slot, PcItemUse.Pc pc)
    {
        var look = new List<EquipItem> { new() { Id = PlainId, Slot = slot }, new() { Id = flagged.Id, Slot = slot, Variant = 1 } };
        return WornEquips.Drawn(look, _ => Array.Empty<EquipSlot>(),
            it => PcItemUse.CanUseItem(it, it.Id == PlainId ? Plain : flagged, pc), it => WornEquips.Layer(it, null));
    }

    [Test, GameData]
    public void AFlaggedItemDrawsOnlyForAWearerWhoMayUseIt()
    {
        var items = Items();
        var models = Models();
        var deny = Pc(0, 0, 0);
        var allow = Pc(1, Now + 1, 3);
        int pcBang = 0, vip = 0, wedding = 0, noSlot = 0;
        var wrong = new List<string>();
        for (int id = 11_000_000; id < 16_000_000; id++)
        {
            if (items.Get(id) is not { Type: 1 } d || !(d.PCBang || d.Vip || d.Wedding)) continue;
            if (SlotOf(d, models) is not { } slot) { noSlot++; continue; }
            if (d.PCBang) pcBang++;
            if (d.Vip) vip++;
            if (d.Wedding) wedding++;
            var denied = Drawn(d, slot, deny);
            var allowed = Drawn(d, slot, allow);
            if (denied.Count != 1 || denied[0].Id != PlainId) wrong.Add($"{id} {slot}: a wearer without the limit draws {string.Join(",", denied.Select(x => x.Id))}");
            if (allowed.Count != 1 || allowed[0].Id != id) wrong.Add($"{id} {slot}: a wearer with the limit draws {string.Join(",", allowed.Select(x => x.Id))}");
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: worn items with a limit: PCBang {pcBang}, vip {vip}, wedding {wedding}, no worn slot {noSlot}; {wrong.Count} wrong");
        Assert.That(pcBang + vip + wedding, Is.GreaterThan(0), "the data has worn items with a PC bang, VIP or wedding limit");
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong.Take(40)));
    }

    [Test]
    public void EachLimitAloneWithholdsTheItem()
    {
        var both = new[] { (new ItemData { Id = 11_300_001, Type = 1, PCBang = true }, Pc(0, Now + 1, 3)),
                           (new ItemData { Id = 11_300_002, Type = 1, Vip = true }, Pc(1, Now, 3)),
                           (new ItemData { Id = 11_300_003, Type = 1, Wedding = true }, Pc(1, Now + 1, 1)) };
        foreach (var (d, pc) in both)
            Assert.That(Drawn(d, EquipSlot.CP, pc).Select(x => x.Id), Is.EqualTo(new[] { PlainId }), $"item {d.Id}");
    }
}
