using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The exchange scroll row (CItemExchangeScrollTable::Load, itemexchangescrolltable.cpp), its price (GetMeso,
/// GetTotalMeso, ApplyDiscount), CheckExchangeRequirements and GetMaxMakeCount (uiitemexchangescrolldialog.cpp:392, :755),
/// the result notices (FUN_140f55670 :815) and the sale rates (CGameEventValueExchangeScrollSale, gameeventvalue.cpp:1578).</summary>
[DataFixture]
public class ItemExchangeScrollCheckTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        if (tables != null) return tables;
        packs = TestData.Packs(DataSets.Dir());
        return tables = GameTables.Shared(packs, "en");
    }

    /// <summary>The count the window opens with: an exchange that costs nothing opens with the most in the KMS client (@0x140f53bb0);
    /// the GMS2 client (@0x14085a9b0) always opens with 1.</summary>
    [Test]
    public void OnlyTheKmsWindowOpensWithTheMost()
    {
        int Count(bool gms2, bool exchange, long meso) => ItemExchangeScrollDialogController.DefaultCount(gms2, exchange, meso, 9);
        Assert.That((Count(false, true, 0), Count(false, true, 5), Count(false, false, 0)), Is.EqualTo((9, 1, 1)));
        Assert.That((Count(true, true, 0), Count(true, true, 5), Count(true, false, 0)), Is.EqualTo((1, 1, 1)));
    }

    static ItemExchangeScrollData Row(long meso = 1000, int receipeCount = 1, params MasteryRecipeTable.Ingredient[] require) =>
        new(30000576, ItemExchangeScroll.TypeExchange, 0, 0, new ExchangeItemRef(30000576, 5, receipeCount),
            new ExchangeItemRef(13100195, 5, 2), default, meso, require);

    static Func<int, int> Counts(params (int Id, int N)[] held) => id => held.Where(h => h.Id == id).Sum(h => h.N);

    [Test]
    public void EveryCodeHasItsNotice()
    {
        Assert.That(Enumerable.Range(0, 10).Select(ItemExchangeScroll.NoticeKey), Is.EqualTo(new[]
        {
            "s_itemslot_exchange_ok", "s_itemslot_exchange_scroll_invalid", "s_itemslot_exchange_upgrade_invalid",
            "s_itemslot_exchange_money_invalid", "s_itemslot_exchange_count_invalid", "s_itemslot_exchange_grade_invalid",
            "s_itemslot_exchange_lockstate_item", "s_itemslot_exchange_count_check", "s_itemslot_exchange_unknown",
            "s_itemslot_exchange_unknown",
        }));
        Assert.That(new[] { "exchange", "upgrade", "trading", "x" }.Select(ItemExchangeScroll.ParseType), Is.EqualTo(new[] { 1, 2, 3, 0 }));
    }

    [Test]
    public void PriceTakesTheSaleOff()
    {
        var row = Row(meso: 1000000);
        Assert.That(ItemExchangeScroll.Meso(row, 0), Is.EqualTo(1000000));
        Assert.That(ItemExchangeScroll.Meso(row, 2500), Is.EqualTo(750000));
        Assert.That(ItemExchangeScroll.ApplyDiscount(333, 3333), Is.EqualTo(222), "the 1e-6 rounds 222.0111 down, not up");
        Assert.That(ItemExchangeScroll.TotalMeso(row, 2500, 3), Is.EqualTo(2250000));
        Assert.That(ItemExchangeScroll.TotalMeso(row, 0, 0), Is.EqualTo(0));
        Assert.That(ItemExchangeScroll.TotalMeso(row, 0, -2), Is.EqualTo(0));
    }

    [Test]
    public void CheckInTheClientsOrder()
    {
        var ing = new MasteryRecipeTable.Ingredient(30000575, 99, 0);
        var tagged = new MasteryRecipeTable.Ingredient(40100003, 5, 7);
        var row = Row(1000, 1, ing, tagged);
        Func<int, int> tags = t => t == 7 ? 10 : 0;
        var all = Counts((30000576, 2), (30000575, 198));
        Assert.That(ItemExchangeScroll.Check(null, 0, 0, all, tags, 1), Is.EqualTo(ItemExchangeScroll.ScrollInvalid));
        Assert.That(ItemExchangeScroll.Check(row, 0, 1999, Counts(), _ => 0, 2), Is.EqualTo(ItemExchangeScroll.MoneyInvalid), "money first");
        Assert.That(ItemExchangeScroll.Check(row, 0, 2000, Counts((30000576, 1)), tags, 2), Is.EqualTo(ItemExchangeScroll.ScrollInvalid), "then receipes");
        Assert.That(ItemExchangeScroll.Check(row, 0, 2000, Counts((30000576, 2), (30000575, 197)), tags, 2), Is.EqualTo(ItemExchangeScroll.CountInvalid));
        Assert.That(ItemExchangeScroll.Check(row, 0, 2000, all, _ => 9, 2), Is.EqualTo(ItemExchangeScroll.CountInvalid), "a tagged one counts by tag");
        Assert.That(ItemExchangeScroll.Check(row, 0, 2000, all, tags, 2), Is.EqualTo(ItemExchangeScroll.Ok));
        Assert.That(ItemExchangeScroll.Check(row, 5000, 1000, all, tags, 2), Is.EqualTo(ItemExchangeScroll.Ok), "the sale price counts");
        Assert.That(ItemExchangeScroll.Check(Row(0), 0, 0, Counts((30000576, 1)), tags, 1), Is.EqualTo(ItemExchangeScroll.Ok), "a free row needs no money");
    }

    [Test]
    public void MaxMakeCountIsTheLeastOfEveryLimit()
    {
        var ing = new MasteryRecipeTable.Ingredient(30000575, 10, 0);
        var row = Row(100, 2, ing);
        ItemData Stack(int id) => id == 13100195 ? new ItemData { Id = id, SlotMax = 9 } : null;
        Assert.That(ItemExchangeScroll.MaxMakeCount(row, 0, 10000, Counts((30000576, 20), (30000575, 70)), _ => 0, Stack), Is.EqualTo(4),
            "the exchange count 2 over a stack of 9");
        Assert.That(ItemExchangeScroll.MaxMakeCount(row, 0, 10000, Counts((30000576, 6), (30000575, 70)), _ => 0, Stack), Is.EqualTo(3), "receipes");
        Assert.That(ItemExchangeScroll.MaxMakeCount(row, 0, 10000, Counts((30000576, 20), (30000575, 25)), _ => 0, Stack), Is.EqualTo(2), "ingredients");
        Assert.That(ItemExchangeScroll.MaxMakeCount(row, 0, 150, Counts((30000576, 20), (30000575, 70)), _ => 0, Stack), Is.EqualTo(1), "money");
        Assert.That(ItemExchangeScroll.MaxMakeCount(row, 5000, 150, Counts((30000576, 20), (30000575, 70)), _ => 0, Stack), Is.EqualTo(3), "sale money");
        Assert.That(ItemExchangeScroll.MaxMakeCount(row, 0, 10000, Counts((30000576, 20), (30000575, 70)), _ => 0, _ => null), Is.EqualTo(0), "no item data");
        Assert.That(ItemExchangeScroll.MaxMakeCount(null, 0, 0, Counts(), _ => 0, Stack), Is.EqualTo(0));
    }

    [Test]
    public void SaleRuleFollowsTheEvents()
    {
        var rule = new ExchangeScrollSaleRule();
        GameEventMessage Msg(byte kind, ExchangeScrollSaleEvent[] e = null, int[] removed = null) => new(kind, Array.Empty<ShutdownInteractObjectEvent>(),
            removed ?? Array.Empty<int>(), false) { ExchangeScrollSaleEvents = e ?? Array.Empty<ExchangeScrollSaleEvent>() };
        rule.Apply(Msg(1, new[] { new ExchangeScrollSaleEvent(1, 2500, new[] { 10, 11 }) }));
        Assert.That((rule.Rate(10), rule.Rate(11), rule.Rate(12)), Is.EqualTo((2500, 2500, 0)));
        rule.Apply(Msg(1, new[] { new ExchangeScrollSaleEvent(1, 9000, new[] { 12 }) }));
        Assert.That(rule.Rate(12), Is.EqualTo(0), "an id already held is not added again");
        rule.Apply(Msg(3, new[] { new ExchangeScrollSaleEvent(1, 1000, new[] { 11 }) }));
        Assert.That((rule.Rate(10), rule.Rate(11)), Is.EqualTo((0, 1000)), "an update stops the old ids first");
        rule.Apply(Msg(2, removed: new[] { 1 }));
        Assert.That(rule.Rate(11), Is.EqualTo(0));
        rule.Apply(Msg(0, new[] { new ExchangeScrollSaleEvent(2, 500, new[] { 10 }) }));
        rule.Clear();
        Assert.That(rule.Rate(10), Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void TheTableReadsEveryRow()
    {
        var t = Tables();
        var path = TablePath.Resolve(packs, "itemexchangescrolltable.xml");
        Assert.That(path, Is.Not.Null, "itemexchangescrolltable.xml");
        var root = GameStrings.Parse(packs.Read("Xml", path)).Root!;
        var kept = root.Elements("exchange").Where(e => FeatureElements.IsAvailable(packs, e)).ToList();
        Assert.That(kept, Is.Not.Empty);
        static int Num(System.Xml.Linq.XElement x, string a) => x == null ? 0 : ItemData.Atoi((string)x.Attribute(a) ?? "");
        int upgrades = 0, sized = 0;
        foreach (var id in kept.Select(e => Num(e, "id")).Distinct())
        {
            var last = kept.Last(x => Num(x, "id") == id);
            var r = t.ExchangeScroll(id);
            Assert.That(r, Is.Not.Null, "row " + id);
            Assert.That(r.Type, Is.EqualTo(ItemExchangeScroll.ParseType((string)last.Attribute("type"))), "type " + id);
            Assert.That(r.Receipe, Is.EqualTo(new ExchangeItemRef(Num(last.Element("receipe"), "id"), Num(last.Element("receipe"), "rank"), Num(last.Element("receipe"), "count"))), "receipe " + id);
            Assert.That(r.Exchange.Id, Is.EqualTo(Num(last.Element("exchange"), "id")), "exchange " + id);
            Assert.That(r.RequireEquip.Id, Is.EqualTo(Num(last.Element("requireEquip"), "id")), "requireEquip " + id);
            var req = last.Element("require");
            Assert.That(r.Meso, Is.EqualTo(long.TryParse((string)req?.Attribute("meso"), out long m) ? m : 0), "meso " + id);
            Assert.That(r.Require.Count, Is.EqualTo(req?.Elements("item").Count(i => MasteryRecipeTable.ParseIngredient((string)i.Attribute("id")) != null) ?? 0), "require " + id);
            Assert.That(r.Require.All(i => i.ItemId != 0 && i.Count > 0), Is.True, "ingredients " + id);
            if (r.Type == ItemExchangeScroll.TypeUpgrade) upgrades++;
            if (r.Require.Count > 0) sized++;
        }
        Assert.That(sized, Is.GreaterThan(0));
        TestContext.Out.WriteLine($"rows {kept.Count}, upgrade rows {upgrades}");
        Assert.That(t.ExchangeScroll(0), Is.Null);
        Assert.That(t.ExchangeScroll(-5), Is.Null);
    }

    /// <summary>FUN_140f53c00 (uiitemexchangescrolldialog.cpp:282-292): the made exchange item shown for the target takes its
    /// enchant level and its merge options (CItemStatus::CopyGroup4From, itemsocketsystemutil.cpp:2060: ids below 0x23 and
    /// 0xcf, the merge id when the made one has none); the other groups stay the made item's own.</summary>
    [Test]
    [GameData]
    public void TheMadeItemTakesTheTargetsMergeOptions()
    {
        var t = Tables();
        var made = Item.Create(t.Items, 13100195, 5);
        var target = Item.Create(t.Items, 13100195, 4);
        Assert.That(made, Is.Not.Null);
        target.EnchantLevel = 7;
        target.Record = new EquipItem { Id = 13100195, Rarity = 4 };
        target.Record.Options.MergeId = 30000900;
        target.Record.Options.Stat[4][3] = 120;
        target.Record.Options.Stat[4][0x23] = 5;
        target.Record.Options.Special[4][0x11] = 40;
        target.Record.Options.Stat[2][1] = 99;
        var own = new EquipItem { Id = 13100195, Rarity = 5 };
        own.Options.Stat[2][2] = 10;
        ItemExchangeScroll.TakeTargetStatus(made, target, _ => own);
        Assert.That(made.EnchantLevel, Is.EqualTo(7));
        Assert.That(made.Record, Is.SameAs(own));
        Assert.That(made.Record.Options.Stat[4], Is.EquivalentTo(new Dictionary<int, int> { [3] = 120 }), "id 0x23 is past the stat ids");
        Assert.That(made.Record.Options.Special[4], Is.EquivalentTo(new Dictionary<int, int> { [0x11] = 40 }));
        Assert.That(made.Record.Options.MergeId, Is.EqualTo(30000900));
        Assert.That(made.Record.Options.Stat[2], Is.EquivalentTo(new Dictionary<int, int> { [2] = 10 }), "group 2 stays the made item's");
        Assert.That(new ItemTooltip(new UiModel(t), 0).MergeOptionDescription(made), Is.Not.Empty, "the tooltip's merge rows show");

        var plain = Item.Create(t.Items, 13100195, 5);
        var bare = Item.Create(t.Items, 13100195, 4);
        bare.EnchantLevel = 3; bare.Record = new EquipItem { Id = 13100195, Rarity = 4 };
        ItemExchangeScroll.TakeTargetStatus(plain, bare, _ => throw new AssertionException("no status built without a merge option"));
        Assert.That((plain.EnchantLevel, plain.Record), Is.EqualTo((3, (EquipItem)null)));
        ItemExchangeScroll.TakeTargetStatus(plain, bare, _ => new EquipItem { Options = ItemOptions.ForGms2() }, damaged: true);
        Assert.That(ItemOptionReader.IsDamaged(plain.Record, new UiModel(t)), Is.True, "a damaged target's made item looks damaged too");
        var kept = new ItemOptions { MergeId = 1 };
        Assert.That(kept.CopyGroup4From(target.Record.Options), Is.True);
        Assert.That(kept.MergeId, Is.EqualTo(1), "a set merge id is kept");
        Assert.That(new ItemOptions().CopyGroup4From(null), Is.False);
    }

    /// <summary>The set is TrySetStatOption / TrySetSpecialOption (itemoptiondata_1.cpp:65-75), which refuse an option without a
    /// value (HasValue, itemoptiondata_2.cpp:271): a zero entry is not copied. A GMS2 target's rates come along to a made
    /// record that was built without rate sets (ItemTooltip's made record is a plain EquipItem).</summary>
    [Test]
    public void TheCopyTakesGms2RatesAndSkipsOptionsWithoutAValue()
    {
        var gms2 = ItemOptions.ForGms2();
        gms2.MergeId = 30000900;
        gms2.Stat[4][3] = 120; gms2.StatRate[4][3] = 0.05f;
        gms2.Stat[4][4] = 0; gms2.StatRate[4][4] = 0.02f;
        gms2.Special[4][0x11] = 0; gms2.SpecialRate[4][0x11] = 0.1f;
        gms2.Stat[4][5] = 0;
        var made = new EquipItem().Options;
        Assert.That(made.CopyGroup4From(gms2), Is.True);
        Assert.That(made.Stat[4], Is.EquivalentTo(new Dictionary<int, int> { [3] = 120, [4] = 0 }), "a rate-only option has a value; a bare zero does not");
        Assert.That(made.StatRate, Has.Length.EqualTo(made.Stat.Length));
        Assert.That(made.StatRate[4], Is.EquivalentTo(new Dictionary<int, float> { [3] = 0.05f, [4] = 0.02f }));
        Assert.That(made.SpecialRate[4], Is.EquivalentTo(new Dictionary<int, float> { [0x11] = 0.1f }));
        Assert.That(made.Special[4], Is.EquivalentTo(new Dictionary<int, int> { [0x11] = 0 }));

        var kms = new ItemOptions { MergeId = 0 };
        var from = new ItemOptions { MergeId = 7 };
        from.Stat[4][3] = 0; from.Special[4][0x11] = 0;
        Assert.That(kms.CopyGroup4From(from), Is.False, "zero-value options are refused");
        Assert.That((kms.Stat[4].Count, kms.Special[4].Count, kms.MergeId), Is.EqualTo((0, 0, 0)));
        Assert.That(kms.StatRate, Is.Empty, "no rate sets made for a KMS copy");
    }
}
