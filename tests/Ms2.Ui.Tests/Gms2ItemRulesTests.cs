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
        var it = Item.CreatePlain(d, rarity);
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

    /// <summary>The trade line of an item that loses a trade when worn (CanTradeItem @0x1403ae220): the preview of an item id
    /// (<see cref="Item.Create(ItemData, int)"/>) says it cannot be traded, the server's item and a plain one say how many trades are left,
    /// worn or not. The same split holds for a pet type that is not traded, and for the line of a locked item.</summary>
    [Test]
    [GameData("gms2")]
    public void OnlyAPreviewThatLosesATradeCannotBeTraded()
    {
        var (packs, t) = Set();
        var m = Model(packs, t);
        string Line(Item it, int lockState, bool worn)
        {
            it.LockState = lockState;
            var tip = new ItemTooltip(m, 0) { OwnerWearsUid = _ => worn };
            tip.SetNotExchange(it);
            return ((string) tip.Data["notExchange"]).Split('\n')[0];
        }
        Item Server(ItemData d)
        {
            var it = Item.Create(d, 4);
            it.Record = new ItemTooltip(m, 0).MadeRecord(it);
            it.Uid = it.Record.Uid = 7;
            return it;
        }
        string left = Ms2.Quest.ClientFormat.Format(t.Common("s_word_item_limit_trade_count_without_sell"), 1), none = t.Common("s_word_item_limit_sell_trade");
        string lockedLeft = Ms2.Quest.ClientFormat.Format(t.Common("s_word_item_limit_trade_count_without_sell_for_itemlock"), 1);
        Assert.That(left, Is.Not.Empty.And.Not.EqualTo(none));
        void Case(string limit, string property, bool previewLoses)
        {
            var d = Gms2Item($"<limit {limit}/><property type=\"1\" {property}/>");
            string what = limit + " " + property;
            Assert.That(Line(Item.Create(d, 4), 0, false), Is.EqualTo(previewLoses ? none : left), what);
            if (previewLoses) Assert.That(Line(Item.Create(d, 4), 1, false), Does.Not.StartWith(lockedLeft), what);
            else Assert.That(Line(Item.Create(d, 4), 1, false), Does.StartWith(lockedLeft), what);
            foreach (bool worn in new[] { false, true })
            {
                Assert.That(Line(Item.CreatePlain(d, 4), 0, worn), Is.EqualTo(left), what);
                Assert.That(Line(Server(d), 0, worn), Is.EqualTo(left), what);
                Assert.That(Line(Server(d), 1, worn), Does.StartWith(lockedLeft), what);
            }
        }
        const string loses = "tradableCount=\"1\" tradableCountDeduction=\"1\"", keeps = "tradableCount=\"1\"";
        Case("transferType=\"3\"", loses, true);
        Case("transferType=\"3\"", keeps, false);
        m.FeatureEnabledByName = f => f == "PetTradeKR01";
        Case("transferType=\"7\"", keeps, true);
    }

    /// <summary>Every item of the global data that loses a trade when worn: the tooltip of the player's own one, worn, names the trades it
    /// has left, as it does in the bag.</summary>
    [Test]
    [GameData("gms2")]
    public void EveryWornItemWithCountedTradesShowsThem()
    {
        var (packs, t) = Set();
        var m = Model(packs, t);
        int items = 0;
        var wrong = new List<int>();
        foreach (var (id, _) in ItemDataTable.PerItemIndex(packs.List("Xml")))
        {
            var d = t.Items.Get(id);
            if (d is not { IsEquipItem: true, Gms2: { TradableCount: > 0, TradableCountDeduction: > 0 } }) continue;
            items++;
            string Text(bool worn)
            {
                var it = Item.Create(d, 4);
                it.Record = new ItemTooltip(m, 0).MadeRecord(it);
                it.Uid = it.Record.Uid = 7;
                var tip = new ItemTooltip(m, 0) { OwnerWearsUid = _ => worn };
                tip.SetNotExchange(it);
                return tip.Data.TryGetValue("notExchange", out var v) ? (string) v : null;
            }
            if (Text(true) != Text(false)) wrong.Add(id);
        }
        TestContext.Out.WriteLine($"{items} items lose a trade when worn, {wrong.Count} change their line");
        Assert.That(items, Is.GreaterThan(1000));
        Assert.That(wrong, Is.Empty);
    }

    static Dictionary<string, object> MainStat(UiModel m, Item item, int flags)
    {
        var tip = new ItemTooltip(m, flags);
        tip.SetStatDescription(item);
        return tip.Data.TryGetValue("statDescription", out var row) ? (Dictionary<string, object>) row : null;
    }

    /// <summary>The main stat of a server record: the full layout adds the static group, the attack and stat 0x14 grow by the enchant's
    /// and the limit break's rates, another stat has them added to its own rate, and the option rows leave the stat out.</summary>
    [Test]
    [GameData("gms2")]
    public void TheMainStatCountsTheStaticGroupAndTheRates()
    {
        var (packs, t) = Set();
        var m = Model(packs, t);
        Item With(int stat, Action<EquipItem> fill)
        {
            var it = Item.Create(Gms2Item($"<property type=\"1\" representOption=\"{stat}\"/>"), 4);
            it.Record = new EquipItem { Id = 1, Rarity = 4, Options = ItemOptions.ForGms2() };
            fill(it.Record);
            return it;
        }
        (object, object, object) Shown(Item it, int flags) => MainStat(m, it, flags) is { } r ? (r["title"], r["min"], r["max"]) : default;

        foreach (int named in new[] { 0x1b, 0x1c })
        {
            var weapon = With(named, r =>
            {
                r.Options.Stat[0][0x1b] = 100; r.Options.Stat[0][0x1c] = 200; r.Options.Stat[1][0x1b] = 11; r.Options.Stat[1][0x1c] = 22;
                r.Options.Stat[0][4] = 7;
                r.Enchant.Options[0x1b] = 5; r.Enchant.OptionRates[0x1b] = 0.25f; r.Enchant.OptionRates[0x1c] = 0.25f;
                r.LimitBreak.StatRate[0x1c] = 0.25f;
            });
            Assert.That(Shown(weapon, 0), Is.EqualTo(((object) t.StatName(named), (object) "138", (object) "333")));
            Assert.That(Shown(weapon, 0x800), Is.EqualTo(((object) t.StatName(named), (object) "125", (object) "300")));
            Assert.That((weapon.Data.HasStat(0x1b), weapon.Data.HasStat(0x1c), weapon.Data.HasStat(4)), Is.EqualTo((true, true, false)));
        }
        var armor = With(0x14, r => { r.Options.Stat[0][0x14] = 100; r.Options.Stat[1][0x14] = 10; r.Enchant.OptionRates[0x14] = 0.5f; });
        Assert.That(Shown(armor, 0), Is.EqualTo(((object) t.StatName(0x14), (object) "165", (object) "165")));
        Assert.That(Shown(armor, 0x800), Is.EqualTo(((object) t.StatName(0x14), (object) "150", (object) "150")));
        var health = With(4, r => { r.Options.Stat[0][4] = 300; r.Enchant.Options[4] = 50; });
        Assert.That(Shown(health, 0), Is.EqualTo(((object) t.StatName(4), (object) "300", (object) "300")), "the enchant's flat value is not added");
        var rated = With(4, r => { r.Options.Stat[0][4] = 300; r.Options.StatRate[0][4] = 0.125f; r.LimitBreak.StatRate[4] = 0.125f; });
        Assert.That(Shown(rated, 0), Is.EqualTo(((object) t.StatName(4), (object) "25.0%", (object) "25.0%")));
        Assert.That(MainStat(m, With(4, _ => { }), 0), Is.Null, "a stat without a value has no row");
        Assert.That(MainStat(m, With(-1, r => r.Options.Stat[0][0x14] = 9), 0), Is.Null, "no stat named");
        var pet = Item.Create(Gms2Item("<property type=\"11\" representOption=\"4\"/>"), 3);
        Assert.That(pet.Data.IsPetItem);
        pet.Record = new EquipItem { Id = 1, Rarity = 3, Options = ItemOptions.ForGms2() };
        pet.Record.Options.Stat[0][4] = 300;
        Assert.That((MainStat(m, pet, 0), MainStat(m, pet, 0x800)), Is.EqualTo(((object) null, (object) null)), "a pet has no main stat");
    }

    /// <summary>The KMS client's stat by equip subtype (FUN_14053f7c0 and FUN_14053d760, itemdata.cpp), 0x1b for a weapon.</summary>
    static int KmsMainStat(ItemData d)
    {
        int s = d.EquipSubtype;
        if (d.Type == 1 && s is >= 0x1e and <= 0x22 or >= 0x32 and <= 0x38) return 0x1b;
        return s switch
        {
            0xc or 0x14 => 0x1a, 0x12 or 0x13 => 0x19, 0x28 => 0x18,
            0xd or 0xe or 0xf or 0x10 or 0x11 or 0x15 or 0x16 or 0x29 => 0x14, _ => -1,
        };
    }

    static int KmsRule(int type) => type switch { 0 => 4, 5 => 0x10, 2 => 8, 4 => 8, 3 => 0x18, _ => 0 };

    /// <summary>
    /// Every GMS2 item file, against its own attributes: the transfer type, the trade count and the rule bits of rarities 1 to 6 (the
    /// original's table above), what a new item starts with, and for the equipment (item/1/) the stat the main row names and its value
    /// from the constant options.
    /// </summary>
    [Test]
    [GameData("gms2")]
    public void EveryGms2ItemFollowsItsFile()
    {
        var (packs, t) = Set();
        var m = Model(packs, t);
        Assert.That(LobbyFeatures.IsEnabled(packs, "GlobalTransferType") && LobbyFeatures.IsEnabled(packs, "GlobalTransferTypeNA"), Is.True);
        int files = 0, equip = 0, naType = 0, naCount = 0, typeThreeNone = 0, typeTwo = 0, counted = 0, ruleDiffers = 0, countDiffers = 0, rows = 0, statDiffers = 0, noRow = 0;
        var bad = new List<string>();
        foreach (var (id, entry) in ItemDataTable.PerItemIndex(packs.List("Xml")).OrderBy(p => p.Key))
        {
            if (GameStrings.Parse(packs.Read("Xml", entry))?.Root is not { } root || FeatureElements.SelectEnvironment(packs, root) is not { } env) continue;
            var d = t.Items.Get(id);
            files++;
            int? At(string element, string name) => (string) env.Element(element)?.Attribute(name) is { Length: > 0 } s ? int.Parse(s) : null;
            int type = At("limit", "globalTransferTypeNA") ?? At("limit", "globalTransferType") ?? At("limit", "transferType") ?? 0;
            int count = At("property", "globalTradableCountNA") ?? At("property", "globalTradableCount") ?? At("property", "tradableCount") ?? 0;
            int limitRank = At("limit", "tradeLimitRank") ?? 4;
            int stat = At("property", "representOption") ?? -1;
            if (d.Gms2 == null || (d.TransferType, d.Gms2.TradableCount) != (type, count)) bad.Add($"{id}: read type {d.TransferType} count {d.Gms2?.TradableCount}, file {type} {count}");
            else
                for (int rarity = 1; rarity <= 6; rarity++)
                    if (ItemTradeRules.RuleOf(d, rarity) != TableRule(type, count, rarity, limitRank))
                        bad.Add($"{id}: rarity {rarity} rule {ItemTradeRules.RuleOf(d, rarity):x}, table {TableRule(type, count, rarity, limitRank):x}");
            for (int s = 0; s < 0x23; s++)
                if (d.HasStat(s) != (s == stat || (s is 0x1b or 0x1c && stat is 0x1b or 0x1c && s is 0x1b or 0x1c))) bad.Add($"{id}: stat {s} hidden {d.HasStat(s)}, file {stat}");
            if (!entry.StartsWith("item/1/")) continue;

            equip++;
            if (At("limit", "globalTransferTypeNA") == 1) naType++;
            if (At("property", "globalTradableCountNA") != null) naCount++;
            if (type == 3 && count == 0) typeThreeNone++;
            if (type == 2) typeTwo++;
            if (type is 0 or 1 && count == 1) counted++;
            if (Enumerable.Range(1, 6).Any(r => TableRule(type, count, r, limitRank) != KmsRule(type))) ruleDiffers++;
            if (count != (type is 3 or 5 ? 1 : 0)) countDiffers++;

            int rank = d.Rank != 0 ? d.Rank : 1;
            var item = Item.Create(d, rank);
            var made = new ItemTooltip(m, 0).MadeRecord(item);
            if ((made.Transfer.Rule, made.Transfer.Count) != (TableRule(type, count, rank, limitRank), count)) bad.Add($"{id}: new item rule {made.Transfer.Rule:x} count {made.Transfer.Count}");
            if (t.ItemDescription(id, "mainDescription").Length != 0 || d.IsPetItem || d.IsScoreItem || d.FunctionName == "ChatEmoticonAdd") continue;
            var row = MainStat(m, item, 0);
            // the full layout counts the constant and the static group; both keep a rate beside the value
            int Made(int s) => Units(made.Options, 0, s) + Units(made.Options, 1, s);
            static int Units(ItemOptions o, int group, int s) => ItemOptionReader.Stat(o, group, s)?.Units ?? 0;
            int min = 0, max = 0;
            if (stat is 0x1b or 0x1c) (min, max) = (Made(0x1b), Made(0x1c));
            else if (stat != -1) min = max = Made(stat);
            string Text(int v) => t.ItemOptions.IsStatRate(stat) ? Ms2.Quest.ClientFormat.Format("{0:0.1f}", v / 1000.0f * 100.0f) + "%" : v.ToString();
            string want = min == 0 && max == 0 ? "" : $"{t.StatName(stat)} {Text(min)} {Text(max)}";
            string got = row == null ? "" : $"{row["title"]} {row["min"]} {row["max"]}";
            if (got != want) bad.Add($"{id}: main stat \"{got}\", file \"{want}\"");
            int kms = KmsMainStat(d);
            if (want.Length == 0)
            {
                if (Made(kms) != 0) noRow++;
                continue;
            }
            rows++;
            if (kms != stat && !(kms is 0x1b && stat is 0x1b or 0x1c)) statDiffers++;
        }
        TestContext.Out.WriteLine($"{files} files, {equip} equipment: {naType} NA type 1, {naCount} NA count, {typeThreeNone} type 3 without a count, {typeTwo} type 2, {counted} type 0 or 1 with a count");
        TestContext.Out.WriteLine($"equipment whose rule is not the KMS one {ruleDiffers}, whose count is not {countDiffers}; main stat rows {rows}, another stat than the KMS rule's {statDiffers}, no row for a stat of the KMS rule {noRow}");
        TestContext.Out.WriteLine($"{bad.Count} differences");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
        Assert.That(equip, Is.GreaterThan(19000));
        Assert.That(new[] { naType, typeThreeNone, typeTwo, counted, statDiffers }, Has.All.GreaterThan(50));
    }

    /// <summary>Every KMS item keeps the KMS client's rules: no GMS2 block, the rule and the count by the transfer type alone, and the
    /// main stat by the equip subtype.</summary>
    [Test]
    [GameData("kms")]
    public void EveryKmsItemKeepsTheKmsRules()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS itemdata files");
        var (packs, t) = Set();
        var m = Model(packs, t);
        int items = 0, equip = 0, rows = 0;
        var bad = new List<string>();
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
        {
            if (t.Items.Get(id) is not { } d) continue;
            items++;
            if (d.Gms2 != null) bad.Add($"{id}: has GMS2 rules");
            int count = d.TransferType is 3 or 5 ? 1 : 0;
            for (int rarity = 1; rarity <= 6; rarity++)
                if (ItemTradeRules.RuleOf(d, rarity) != KmsRule(d.TransferType)) bad.Add($"{id}: rule at rarity {rarity}");
            if (ItemTradeRules.NewTradeCount(d) != count) bad.Add($"{id}: count {ItemTradeRules.NewTradeCount(d)}");
            if (ItemTradeRules.Binds(d) != d.TransferType is 2 or 3 or 4) bad.Add($"{id}: binds");
            int stat = KmsMainStat(d);
            for (int s = 0; s < 0x23; s++)
                if (d.HasStat(s) != (s == stat || (s == 0x1c && stat == 0x1b))) bad.Add($"{id}: stat {s} hidden {d.HasStat(s)}");
            if (!d.IsEquip) continue;
            equip++;
            var item = Item.Create(d, d.Rank != 0 ? d.Rank : 1);
            var made = new ItemTooltip(m, 0).MadeRecord(item);
            if ((made.Transfer.Rule, made.Transfer.Count) != (KmsRule(d.TransferType), count)) bad.Add($"{id}: new item rule {made.Transfer.Rule:x} count {made.Transfer.Count}");
            if (stat == -1 || d.ConstantId == 0 || t.ItemDescription(id, "mainDescription").Length != 0) continue;
            var row = MainStat(m, item, 0);
            if (stat != 0x1b && made.Options.Stat[0].GetValueOrDefault(stat) == 0) { if (row != null) bad.Add($"{id}: a row without a value"); continue; }
            if (row == null || (string) row["title"] != t.StatName(stat)) bad.Add($"{id}: main stat {row?["title"]}, subtype {t.StatName(stat)}");
            else rows++;
        }
        TestContext.Out.WriteLine($"{items} items, {equip} equipment, {rows} main stat rows, {bad.Count} differences");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
        Assert.That(rows, Is.GreaterThan(1000));
    }
}
