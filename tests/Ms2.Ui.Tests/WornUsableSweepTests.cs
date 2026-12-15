using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The whole list of the worn items a PC may not always use (the data's PCBang, "vip" and "wedding" limits, item.cpp:1004-1022), on
/// both data sets. CEquipment::FUN_1411e46b0 (equipment.cpp:1283-1325) tags an item with a PCBang or VIP limit the wearer lacks, and
/// such an item does not draw: the plain layer 0 item worn under it in the same slot draws instead of the layer 1 (outfit) one.
/// The wedding limit and a bind to another character give no tag: such an item draws, PC::CanUseItem (pc.cpp:4683) refusing it
/// only keeps it from covering the items under it. A PC with a PC bang grade and premium time draws the flagged item.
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

    static List<EquipItem> Drawn(ItemData flagged, EquipSlot slot, PcItemUse.Pc pc, long boundTo = 0)
    {
        var top = new EquipItem { Id = flagged.Id, Slot = slot, Variant = 1 };
        if (boundTo != 0) top.Transfer = new ItemTransfer { HasBinding = true, BindingId = boundTo };
        var look = new List<EquipItem> { new() { Id = PlainId, Slot = slot }, top };
        var rule = PcItemUse.WornRule.Of(id => id == PlainId ? Plain : flagged, () => pc);
        return WornEquips.Drawn(look, _ => Array.Empty<EquipSlot>(), rule.Covers, it => WornEquips.Layer(it, null), rule.Shown);
    }

    [Test, GameData]
    public void ATaggedItemDrawsOnlyForAWearerWhoMayUseIt()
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
            int want = d.PCBang || d.Vip ? PlainId : id;   // the wedding limit alone gives no tag
            if (denied.Count != 1 || denied[0].Id != want) wrong.Add($"{id} {slot}: a wearer without the limit draws {string.Join(",", denied.Select(x => x.Id))}, not {want}");
            if (allowed.Count != 1 || allowed[0].Id != id) wrong.Add($"{id} {slot}: a wearer with the limit draws {string.Join(",", allowed.Select(x => x.Id))}");
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: worn items with a limit: PCBang {pcBang}, vip {vip}, wedding {wedding}, no worn slot {noSlot}; {wrong.Count} wrong");
        Assert.That(pcBang + vip + wedding, Is.GreaterThan(0), "the data has worn items with a PC bang, VIP or wedding limit");
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong.Take(40)));
    }

    [Test]
    public void APcBangOrVipLimitAloneWithholdsTheItem()
    {
        var both = new[] { (new ItemData { Id = 11_300_001, Type = 1, PCBang = true }, Pc(0, Now + 1, 3)),
                           (new ItemData { Id = 11_300_002, Type = 1, Vip = true }, Pc(1, Now, 3)) };
        foreach (var (d, pc) in both)
            Assert.That(Drawn(d, EquipSlot.CP, pc).Select(x => x.Id), Is.EqualTo(new[] { PlainId }), $"item {d.Id}");
    }

    // No tag for the wedding limit or a bind (equipment.cpp:1290-1307): the item draws though CanUseItem refuses it.
    [Test]
    public void AWeddingLimitOrABindToAnotherCharacterStillDraws()
    {
        var wedding = new ItemData { Id = 11_300_003, Type = 1, Wedding = true };
        Assert.That(PcItemUse.CanUseItem(new EquipItem { Id = wedding.Id }, wedding, Pc(1, Now + 1, 1)), Is.False, "the limit refuses");
        Assert.That(Drawn(wedding, EquipSlot.CP, Pc(1, Now + 1, 1)).Select(x => x.Id), Is.EqualTo(new[] { wedding.Id }), "wedding");
        var plain = new ItemData { Id = 11_300_004, Type = 1 };
        Assert.That(Drawn(plain, EquipSlot.CL, Pc(0, 0, 0), boundTo: 16).Select(x => x.Id), Is.EqualTo(new[] { plain.Id }), "bound to another character");
        Assert.That(Drawn(plain, EquipSlot.CL, Pc(0, 0, 0), boundTo: 7).Select(x => x.Id), Is.EqualTo(new[] { plain.Id }), "bound to the wearer");
    }

    /// <summary>
    /// A fitting doll (FittingDollPC::InitFromItem sets the PC bang grade 1 and m_n1198, fittingdollslot_1.cpp:263-264; its wedding
    /// state stays 0): every PC bang or VIP limited worn item draws and passes CanUseItem on it, a wedding limited one is refused
    /// by CanUseItem (vfunc_146 false) but still draws; a bind to another character is refused unless feature 0xd4 skips the bind
    /// for the doll (pc.cpp:4696).
    /// </summary>
    [Test, GameData]
    public void ADollIsAPcBangAndVipWearerWithNoWedding()
    {
        var items = Items();
        var models = Models();
        var doll = PcItemUse.FittingDoll(false, () => Now);
        var dollNoBind = PcItemUse.FittingDoll(true, () => Now);
        int checkedItems = 0;
        var wrong = new List<string>();
        for (int id = 11_000_000; id < 16_000_000; id++)
        {
            if (items.Get(id) is not { Type: 1 } d || !(d.PCBang || d.Vip || d.Wedding)) continue;
            if (SlotOf(d, models) is not { } slot) continue;
            checkedItems++;
            var drawn = Drawn(d, slot, doll);
            if (drawn.Count != 1 || drawn[0].Id != id) wrong.Add($"{id} {slot}: the doll draws {string.Join(",", drawn.Select(x => x.Id))}");
            var item = new EquipItem { Id = id, Slot = slot };
            if (PcItemUse.CanUseItem(item, d, doll) == d.Wedding) wrong.Add($"{id}: CanUseItem {!d.Wedding} on a doll (wedding limit {d.Wedding})");
            if (!d.Wedding && !PcItemUse.CanUseItem(item, d, dollNoBind)) wrong.Add($"{id}: refused with the bind skipped");
        }
        var plain = new EquipItem { Id = PlainId, Transfer = new ItemTransfer { HasBinding = true, BindingId = 16 } };
        Assert.That(PcItemUse.CanUseItem(plain, Plain, doll), Is.False, "a bound item is checked against the doll's character id");
        Assert.That(PcItemUse.CanUseItem(plain, Plain, dollNoBind), Is.True, "feature 0xd4: the bind is skipped for the doll");
        Assert.That(PcItemUse.CanUseItem(plain, Plain, Pc(1, Now + 1, 3)), Is.False, "another PC still checks the bind");
        TestContext.Progress.WriteLine($"{DataSets.Var}: doll worn items with a limit: {checkedItems}; {wrong.Count} wrong");
        Assert.That(checkedItems, Is.GreaterThan(0));
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong.Take(40)));
    }
}
