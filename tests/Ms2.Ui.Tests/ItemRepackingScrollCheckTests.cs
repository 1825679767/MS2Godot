using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The repacking scroll row (CItemRePackingScrollTable::Load, itemrepackingscroll.xml) and its item check
/// (CItemRePackingScrollTable::Check), one case per code in the client's order, with CItem::GetRemainingRePackingCount
/// (item.cpp:1216).</summary>
[DataFixture]
public class ItemRepackingScrollCheckTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        if (tables != null) return tables;
        packs = TestData.Packs(DataSets.Dir());
        return tables = new GameTables(packs, "en");
    }

    static readonly Func<int, bool> On = _ => true, Off = _ => false;
    const long Now = 1000;

    /// <summary>A level 50 earring (equip subtype 0xc) of rarity 4, limit tradable (transfer type 3), never traded, with 2
    /// repacks left.</summary>
    static Item Earring(int level = 50, int rarity = 4, int subtype = 0xc, int type = 1, int transferType = 3, int limit = 3, int max = 1)
    {
        var d = new ItemData { Id = 11200001, Type = type, Subtype = subtype, LevelLimit = level, TransferType = transferType, RePackingLimitCount = limit };
        var it = Item.Create(d, rarity);
        it.Rarity = rarity;
        it.Record = new EquipItem { Id = d.Id, Transfer = new ItemTransfer { Max = max } };
        return it;
    }

    static ItemRepackingScrollData Row(bool pet = false, int id = 5) => new(id, 50, 60, new uint[] { 4 }, new uint[] { 0xc }, pet);

    [Test]
    public void EveryCodeInTheClientsOrder()
    {
        Assert.That(ItemRepackingScroll.Check(null, Row(), On, Now), Is.EqualTo(ItemRepackingScroll.InvalidTarget));
        Assert.That(ItemRepackingScroll.Check(Earring(), null, On, Now), Is.EqualTo(ItemRepackingScroll.InvalidScroll));
        var expired = Earring(); expired.ExpiryTime = Now;
        Assert.That(ItemRepackingScroll.Check(expired, Row(), On, Now), Is.EqualTo(ItemRepackingScroll.InvalidTargetData));
        var damaged = Earring(); damaged.Record.Options = ItemOptions.ForGms2(); damaged.Record.Enchant.HistoryItemId = 11;
        Assert.That(ItemRepackingScroll.Check(damaged, Row(), Off, Now), Is.EqualTo(ItemRepackingScroll.InvalidTargetData), "damaged by its enchant");
        Assert.That(ItemRepackingScroll.Check(damaged, Row(), On, Now), Is.EqualTo(ItemRepackingScroll.Ok), "the feature that ended the damage");
        var noHistory = Earring(level: 1); noHistory.Record.Enchant.HistoryEnabled = false;
        Assert.That(ItemRepackingScroll.Check(noHistory, Row(), On, Now), Is.EqualTo(ItemRepackingScroll.RemainCount));
        var listed = Earring(level: 1); listed.Data.RePackingScrollIds = new[] { 6, 7 };
        Assert.That(ItemRepackingScroll.Check(listed, Row(), On, Now), Is.EqualTo(ItemRepackingScroll.InvalidTarget), "not in the item's list");
        listed.Data.LevelLimit = 50;
        Assert.That(ItemRepackingScroll.Check(listed, Row(id: 7), On, Now), Is.EqualTo(ItemRepackingScroll.Ok), "in the item's list");
        Assert.That(ItemRepackingScroll.Check(Earring(subtype: 0xd, rarity: 1), Row(), On, Now), Is.EqualTo(ItemRepackingScroll.ImpossibleSlot));
        Assert.That(ItemRepackingScroll.Check(Earring(type: 0xb, subtype: 0xc), Row(pet: true), Off, Now), Is.EqualTo(ItemRepackingScroll.InvalidScroll), "pet feature off");
        Assert.That(ItemRepackingScroll.Check(Earring(), Row(pet: true), On, Now), Is.EqualTo(ItemRepackingScroll.ImpossibleSlot), "pet row, not a pet");
        Assert.That(ItemRepackingScroll.Check(Earring(type: 0xb, subtype: 0), Row(pet: true), On, Now), Is.EqualTo(ItemRepackingScroll.Ok), "pet row, a pet");
        Assert.That(ItemRepackingScroll.Check(Earring(rarity: 5, level: 1), Row(), On, Now), Is.EqualTo(ItemRepackingScroll.ImpossibleRank));
        Assert.That(ItemRepackingScroll.Check(Earring(level: 49, transferType: 0), Row(), On, Now), Is.EqualTo(ItemRepackingScroll.ImpossibleLevel));
        Assert.That(ItemRepackingScroll.Check(Earring(level: 61), Row(), On, Now), Is.EqualTo(ItemRepackingScroll.ImpossibleLevel));
        Assert.That(ItemRepackingScroll.Check(Earring(transferType: 2), Row(), On, Now), Is.EqualTo(ItemRepackingScroll.NotLimitTradable));
        Assert.That(ItemRepackingScroll.Check(Earring(transferType: 5), Row(), On, Now), Is.EqualTo(ItemRepackingScroll.Ok), "transfer type 5");
        var made = Earring(); made.Record = null;
        Assert.That(ItemRepackingScroll.Check(made, Row(), On, Now), Is.EqualTo(ItemRepackingScroll.InvalidTargetData));
        var traded = Earring(); traded.Record.Transfer.Count = 1;
        Assert.That(ItemRepackingScroll.Check(traded, Row(), On, Now), Is.EqualTo(ItemRepackingScroll.Tradable));
        var bound = Earring(limit: 0); bound.Record.Transfer.HasBinding = true;
        Assert.That(ItemRepackingScroll.Check(bound, Row(), On, Now), Is.EqualTo(ItemRepackingScroll.InvalidTarget));
        Assert.That(ItemRepackingScroll.Check(Earring(limit: 1, max: 1), Row(), On, Now), Is.EqualTo(ItemRepackingScroll.RemainCount));
        var locked = Earring(); locked.LockState = 1;
        Assert.That(ItemRepackingScroll.Check(locked, Row(), On, Now), Is.EqualTo(ItemRepackingScroll.NotUnlockItem));
        var unlocking = Earring(); unlocking.UnlockTime = Now + 1;
        Assert.That(ItemRepackingScroll.Check(unlocking, Row(), On, Now), Is.EqualTo(ItemRepackingScroll.NotUnlockItem));
        Assert.That(ItemRepackingScroll.Check(Earring(), Row(), On, Now), Is.EqualTo(ItemRepackingScroll.Ok));
    }

    [Test]
    public void RemainingCountNeverGoesBelowZero()
    {
        Assert.That((ItemRepackingScroll.RemainingCount(Earring(limit: 3, max: 1)), ItemRepackingScroll.RemainingCount(Earring(limit: 1, max: 4))),
            Is.EqualTo((2, 0)));
    }

    [Test]
    [GameData]
    public void TheTableReadsEveryRow()
    {
        var t = Tables();
        var path = TablePath.Resolve(packs, "itemrepackingscroll.xml");
        Assert.That(path, Is.Not.Null, "itemrepackingscroll.xml");
        var root = GameStrings.Parse(packs.Read("Xml", path)).Root!;
        var kept = root.Elements("rePackingScroll").Where(e => FeatureElements.IsAvailable(packs, e)
            && ItemData.Atoi((string)e.Attribute("id") ?? "") != 0).ToList();
        Assert.That(kept, Is.Not.Empty);
        foreach (var e in kept)
        {
            int id = ItemData.Atoi((string)e.Attribute("id"));
            var last = kept.Last(x => ItemData.Atoi((string)x.Attribute("id")) == id);
            var r = t.RepackingScroll(id);
            Assert.That(r, Is.Not.Null, "row " + id);
            Assert.That((r.Id, r.LevelMin, r.LevelMax), Is.EqualTo((id, (int)(ushort)ItemData.Atoi((string)last.Attribute("minLv") ?? ""),
                (int)(ushort)ItemData.Atoi((string)last.Attribute("maxLv") ?? ""))), "row " + id);
            Assert.That(string.Join(",", r.Ranks), Is.EqualTo(((string)last.Attribute("rank") ?? "").Replace(" ", "")), "ranks " + id);
            Assert.That(string.Join(",", r.Slots), Is.EqualTo(((string)last.Attribute("slot") ?? "").Replace(" ", "")), "slots " + id);
            string pet = ((string)last.Attribute("petType") ?? "").ToLowerInvariant();
            Assert.That(r.Pet, Is.EqualTo(pet.StartsWith("true") || pet.StartsWith("yes") || pet.StartsWith('1')), "pet " + id);
        }
        Assert.That(t.RepackingScroll(0), Is.Null);
    }
}
