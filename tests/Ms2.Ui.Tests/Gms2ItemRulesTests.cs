using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The GMS2 client's own trade rule and main stat of an item (<see cref="Gms2ItemRules"/>), and that the KMS data keeps the
/// KMS client's.</summary>
[NonParallelizable]
[DataFixture]
public class Gms2ItemRulesTests
{
    static readonly PerDataSet<(PackSet Packs, GameTables Tables)?> sets = new();

    static (PackSet Packs, GameTables Tables) Set()
    {
        if (sets.Value is { } kept) return kept;
        var packs = TestData.Packs(DataSets.Dir());
        var made = (packs, GameTables.Shared(packs, "en"));
        sets.Value = made;
        return made;
    }

    static UiModel Model(PackSet packs, GameTables t) => new(t) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f) };

    /// <summary>An item as the per-item reader makes it, from the text of its environment.</summary>
    static ItemData Gms2Item(string env, bool global = true, bool na = true)
    {
        var e = XElement.Parse("<environment>" + env + "</environment>");
        var d = ItemData.Load(1, e, global);
        d.LoadGms2Rules(e, global, na);
        d.FillGms2File();
        return d;
    }

    // The rule bits of ComputeRule (@0x1403afb20) by transfer type 0..8: no trade count from the limit rank up, no count below it,
    // a count from the limit rank up, a count below it.
    static readonly int[][] RuleTable =
    {
        new[] { 0x00, 0x06, 0x10, 0x06 },
        new[] { 0x00, 0x00, 0x10, 0x10 },
        new[] { 0x08, 0x0e, 0x18, 0x18 },
        new[] { 0x08, 0x0e, 0x18, 0x18 },
        new[] { 0x08, 0x0e, 0x18, 0x18 },
        new[] { 0x08, 0x0e, 0x18, 0x18 },
        new[] { 0x04, 0x06, 0x10, 0x06 },
        new[] { 0x08, 0x0e, 0x18, 0x18 },
        new[] { 0x00, 0x00, 0x00, 0x00 },
    };

    static int TableRule(int type, int count, int rarity, int limitRank) =>
        RuleTable[type is >= 0 and <= 7 ? type : 8][(count > 0 ? 2 : 0) + (rarity < limitRank ? 1 : 0)];

    [Test]
    public void TheRuleTakesTheTypeTheCountAndTheRarity()
    {
        for (int type = 0; type <= 8; type++)
            for (int count = 0; count <= 1; count++)
                for (int rarity = 1; rarity <= 6; rarity++)
                {
                    var d = Gms2Item($"<limit transferType=\"{type}\"/><property tradableCount=\"{count}\"/>");
                    Assert.That(ItemTradeRules.RuleOf(d, rarity), Is.EqualTo(TableRule(type, count, rarity, 4)), $"type {type} count {count} rarity {rarity}");
                }
        var ranked = Gms2Item("<limit transferType=\"0\" tradeLimitRank=\"1\"/><property/>");
        Assert.That(ItemTradeRules.RuleOf(ranked, 1), Is.Zero, "a limit rank of 1 leaves no rarity free");
    }

    [Test]
    public void TheGlobalAndTheNaFormsReplaceTheFilesOwn()
    {
        const string env = "<limit transferType=\"3\" globalTransferType=\"2\" globalTransferTypeNA=\"1\"/>"
            + "<property tradableCount=\"3\" globalTradableCount=\"2\" globalTradableCountNA=\"0\" tradableCountDeduction=\"1\" globalTradableCountDeduction=\"0\" representOption=\"-1\"/>";
        (int, int, int) Read(bool global, bool na) { var d = Gms2Item(env, global, na); return (d.TransferType, d.Gms2.TradableCount, d.Gms2.TradableCountDeduction); }
        Assert.That(Read(false, false), Is.EqualTo((3, 3, 1)));
        Assert.That(Read(true, false), Is.EqualTo((2, 2, 0)));
        Assert.That(Read(true, true), Is.EqualTo((1, 0, 0)));
        // the count's NA form is read beside the first feature, the type's inside it
        Assert.That(Read(false, true), Is.EqualTo((3, 0, 1)));

        var plain = Gms2Item("<limit/><property/>").Gms2;
        Assert.That((plain.TradeLimitRank, plain.TradableCount, plain.RepresentOption, plain.SocketTransfer), Is.EqualTo((4, 0, 0x23, true)));
        Assert.That(Gms2Item(env).Gms2.RepresentOption, Is.EqualTo(0x23), "-1 is no stat");
    }

    [Test]
    public void TypesFiveAndSevenBindInTheGms2ClientOnly()
    {
        for (int type = 0; type <= 8; type++)
        {
            Assert.That(ItemTradeRules.Binds(Gms2Item($"<limit transferType=\"{type}\"/>")), Is.EqualTo(type is 2 or 3 or 4 or 5 or 7), $"GMS2 type {type}");
            Assert.That(ItemTradeRules.Binds(new ItemData { TransferType = type }), Is.EqualTo(type is 2 or 3 or 4), $"KMS type {type}");
        }
    }

    [Test]
    public void ARepackScrollAsksForATradeCount()
    {
        var row = new ItemRepackingScrollData(5, 50, 60, new uint[] { 4 }, new uint[] { 0xc }, false);
        int Check(int type, int count)
        {
            var d = Gms2Item($"<limit transferType=\"{type}\" levelLimit=\"50\"/><property type=\"1\" subtype=\"12\" tradableCount=\"{count}\" rePackingLimitCount=\"3\"/>");
            var it = Item.Create(d, 4);
            it.Record = new EquipItem { Id = d.Id, Rarity = 4, Transfer = new ItemTransfer { Max = 1 } };
            return ItemRepackingScroll.Check(it, row, _ => true, 1000);
        }
        Assert.That(Check(3, 0), Is.EqualTo(ItemRepackingScroll.NotLimitTradable), "type 3 without a count");
        Assert.That(Check(3, 1), Is.EqualTo(ItemRepackingScroll.Ok));
        Assert.That(Check(1, 1), Is.EqualTo(ItemRepackingScroll.Ok), "type 1 with a count");
    }

    [Test]
    public void DroppingAsksForRuleBitTwo()
    {
        bool Drops(ItemData d, int rule)
        {
            var it = Item.Create(d, 1);
            it.Record = new EquipItem { Id = 1, Transfer = new ItemTransfer { Rule = rule } };
            return ItemTradeRules.CanDrop(it, _ => null, 0);
        }
        var gms2 = Gms2Item("<limit transferType=\"6\"/>");
        Assert.That((Drops(gms2, 4), Drops(gms2, 6), Drops(gms2, 2)), Is.EqualTo((false, true, true)));
        var kms = new ItemData { Id = 1 };
        Assert.That((Drops(kms, 4), Drops(kms, 6), Drops(kms, 2)), Is.EqualTo((true, true, false)));
    }

    static string NotExchange(UiModel m, ItemData d, int rarity)
    {
        var tip = new ItemTooltip(m, 0);
        var it = Item.Create(d, rarity);
        it.Rarity = rarity;                     // also below the rank of the item's own option table
        tip.SetNotExchange(it);
        return (string) tip.Data["notExchange"];
    }

    /// <summary>The trade lines of an item without a server record: the first line by shop sale and trade, then the bind line.</summary>
    [Test]
    [GameData("gms2")]
    public void ANewItemsTradeLinesFollowItsFile()
    {
        var (packs, t) = Set();
        var m = Model(packs, t);
        string Line(ItemData d, bool trades, int count, string bind)
        {
            string text = trades && count > 0
                ? Ms2.Quest.ClientFormat.Format(t.Common(d.ShopSell ? "s_word_item_limit_trade_count" : "s_word_item_limit_trade_count_without_sell"), count)
                : t.Common(d.ShopSell ? trades ? "" : "s_word_item_limit_trade" : trades ? "s_word_item_limit_sell" : "s_word_item_limit_sell_trade") ?? "";
            if (bind != null) text = text.Length == 0 ? t.Common(bind) : text + "\n" + t.Common(bind);
            return text;
        }
        void Is(int id, int rarity, bool trades, int count, string bind)
        {
            var d = t.Items.Get(id);
            Assert.That(d, NUnit.Framework.Is.Not.Null, $"item {id}");
            string text = NotExchange(m, d, rarity);
            TestContext.Out.WriteLine($"{id} rarity {rarity}: {text.Replace("\n", " / ")}");
            Assert.That(text, Does.StartWith(Line(d, trades, count, bind)), $"item {id} rarity {rarity}");
            if (bind == null) Assert.That(text, Does.Not.Contain(t.Common("s_word_item_limit_bind_get")).And.Not.Contain(t.Common("s_word_item_limit_bind_equip")), $"item {id}");
        }
        Is(11860113, 4, false, 0, "s_word_item_limit_bind_equip");                    // type 3 without a count: no trade is left
        Is(11860113, 3, true, 0, "s_word_item_limit_bind_equip");
        Is(11850117, 3, true, 0, "s_word_item_limit_bind_get");                       // type 2 trades below the limit rank
        Is(11850117, 4, false, 0, "s_word_item_limit_bind_get");
        Is(11800075, 4, true, 1, null);                                               // type 1 with a count
        Is(12100061, 4, true, 1, null);                                               // type 0 with a count
        Is(11850155, 4, false, 0, null);                                              // its NA form is type 1
    }

    /// <summary>The bind line of types 5 and 7, which the KMS client does not have, and of type 3 on an item that is not worn.</summary>
    [Test]
    [GameData("gms2")]
    public void TheBindLineGoesByTheTransferType()
    {
        var (packs, t) = Set();
        var m = Model(packs, t);
        string Bind(int type, int rarity = 4) =>
            NotExchange(m, Gms2Item($"<limit transferType=\"{type}\" shopSell=\"1\"/><property type=\"4\"/>"), rarity).Split('\n')[^1];
        Assert.That(Bind(2), Is.EqualTo(t.Common("s_word_item_limit_bind_get")));
        Assert.That(Bind(3), Is.EqualTo(t.Common("s_word_item_limit_bind_equip")));
        Assert.That(Bind(4), Is.EqualTo(t.Common("s_word_item_limit_bind_use")));
        Assert.That(Bind(5), Is.EqualTo(t.Common("s_word_item_limit_bind_trade")).And.Not.Empty);
        Assert.That(Bind(7), Is.EqualTo(t.Common("s_word_item_limit_bind_pet")).And.Not.Empty);
        m.FeatureEnabledByName = f => f == "PetTradeKR01";
        Assert.That((Bind(7, 2), Bind(7, 3), Bind(7, 4)), Is.EqualTo((t.Common("s_word_item_limit_bind"), t.Common("s_word_item_limit_bind_pet"), t.Common("s_word_item_limit_bind"))));
    }

    /// <summary>A locked item's trades-left line goes away while the item is worn, when wearing it takes a trade.</summary>
    [Test]
    [GameData("gms2")]
    public void AWornItemThatLosesATradeHasNoTradesLeftLine()
    {
        var (packs, t) = Set();
        var m = Model(packs, t);
        string Text(int deduction, bool worn)
        {
            var it = Item.Create(Gms2Item($"<limit transferType=\"3\"/><property type=\"1\" tradableCount=\"1\" tradableCountDeduction=\"{deduction}\"/>"), 4);
            it.LockState = 1;
            it.IsEquipped = worn;
            var tip = new ItemTooltip(m, 0);
            tip.SetNotExchange(it);
            return (string) tip.Data["notExchange"];
        }
        string left = Ms2.Quest.ClientFormat.Format(t.Common("s_word_item_limit_trade_count_without_sell_for_itemlock"), 1);
        Assert.That(left, Is.Not.Empty);
        Assert.That(Text(1, false), Does.StartWith(left));
        Assert.That(Text(0, true), Does.StartWith(left));
        Assert.That(Text(1, true), Does.Not.Contain(left));
    }
}
