using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The server extension BalanceTables in the client: when it asks, its cache, and the tables of Ms2.Ui with the numbers.</summary>
[DataFixture]
public class BalanceTablesTests
{
    static readonly ExtensionSet Agreed = ExtensionSet.Of(ServerExtension.BalanceTables);
    string folder;

    [SetUp] public void MakeFolder() => folder = Path.Combine(Path.GetTempPath(), "ms2-balance-" + Guid.NewGuid().ToString("N"));
    [TearDown] public void DropFolder() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    static byte[] Raw(long exp) => new BalanceBytes().Row(BalanceSection.NextExp, 1, exp).Raw();
    static BalanceTablesMessage Hash(byte[] raw) => new(BalanceBytes.Hash(raw), 0, null);
    static BalanceTablesMessage Answer(byte[] raw) => new(null, raw.Length, BalanceBytes.Deflate(raw));
    static long Exp(BalanceOverlay overlay) => overlay.Current.Row(BalanceSection.NextExp, 1, 1)?[0] ?? -1;

    [Test]
    public async Task ASetIsAskedForOnceAndThenComesFromTheCache()
    {
        var raw = Raw(300);
        var overlay = new BalanceOverlay();
        var client = new BalanceTablesClient(overlay, folder);
        Assert.That(client.Connected(Agreed), Is.False);
        var (send, changed) = client.Take(Hash(raw));
        Assert.That(send, Is.InstanceOf<BalanceTablesAsk>());
        Assert.That((changed, overlay.Current.IsEmpty), Is.EqualTo((false, true)));
        Assert.That(client.Take(Answer(raw)), Is.EqualTo(((IOutPacket)null, true)));
        Assert.That(Exp(overlay), Is.EqualTo(300));
        await client.Stored;

        // another channel of the server: the numbers stay and nothing is sent
        var held = overlay.Current;
        Assert.That(client.Connected(Agreed), Is.False);
        Assert.That(client.Take(Hash(raw)), Is.EqualTo(((IOutPacket)null, false)));
        Assert.That(overlay.Current, Is.SameAs(held));

        // the next start of the game
        var later = new BalanceOverlay();
        Assert.That(new BalanceTablesClient(later, folder).Take(Hash(raw)), Is.EqualTo(((IOutPacket)null, true)));
        Assert.That(Exp(later), Is.EqualTo(300));
    }

    [Test]
    public void AnotherServerNeverShowsTheLastOnesNumbers()
    {
        var overlay = new BalanceOverlay();
        var client = new BalanceTablesClient(overlay, null);
        client.Take(Hash(Raw(300)));
        client.Take(Answer(Raw(300)));
        Assert.That(client.Take(Hash(Raw(400))).Changed, Is.True, "a changed set: the data files' numbers until it is here");
        Assert.That(overlay.Current.IsEmpty);
        client.Take(Answer(Raw(400)));
        Assert.That(Exp(overlay), Is.EqualTo(400));
        Assert.That(client.Connected(ExtensionSet.Empty), Is.True, "a server without the extension");
        Assert.That(overlay.Current.IsEmpty);
        Assert.That(client.Connected(ExtensionSet.Empty), Is.False);

        client.Take(Hash(Raw(400)));
        client.Take(Answer(Raw(400)));
        Assert.That(client.Reset(), Is.True, "a login starts");
        Assert.That(overlay.Current.IsEmpty);
        Assert.That(client.Take(Hash(Raw(400))).Send, Is.InstanceOf<BalanceTablesAsk>(), "nothing kept without a cache");
    }

    [Test]
    public void AResumedConnectionStillTakesTheAnswer()
    {
        var overlay = new BalanceOverlay();
        var client = new BalanceTablesClient(overlay, null);
        client.Take(Hash(Raw(300)));
        client.Connected(Agreed);
        Assert.That(client.Take(Answer(Raw(300))).Changed, Is.True);
        Assert.That(Exp(overlay), Is.EqualTo(300));
    }

    [Test]
    public void AWrongOrUnaskedAnswerIsNotTaken()
    {
        var overlay = new BalanceOverlay();
        var client = new BalanceTablesClient(overlay, folder);
        Assert.That(client.Take(Answer(Raw(300))), Is.EqualTo(((IOutPacket)null, false)), "nothing asked");
        client.Take(Hash(Raw(300)));
        Assert.That(() => client.Take(Answer(Raw(301))), Throws.InstanceOf<InvalidDataException>());
        Assert.That(client.Take(Answer(Raw(300))).Changed, Is.False, "one answer per ask");
        Assert.That(overlay.Current.IsEmpty);
        Assert.That(Directory.Exists(folder), Is.False, "a wrong set is not kept");
    }

    [Test]
    public async Task ABrokenFileInTheCacheIsAskedForAgainAndTheCacheStaysSmall()
    {
        var client = new BalanceTablesClient(new BalanceOverlay(), folder);
        for (int exp = 0; exp < BalanceTablesClient.Kept + 3; exp++)
        {
            client.Take(Hash(Raw(exp)));
            client.Take(Answer(Raw(exp)));
            await client.Stored;
        }
        var files = Directory.GetFiles(folder);
        Assert.That(files, Has.Length.EqualTo(BalanceTablesClient.Kept));
        foreach (var file in files) File.WriteAllBytes(file, Raw(-1));
        Assert.That(new BalanceTablesClient(new BalanceOverlay(), folder).Take(Hash(Raw(BalanceTablesClient.Kept + 2))).Send, Is.InstanceOf<BalanceTablesAsk>());
    }

    [Test]
    public void AGemAndALapenshardTakeTheirCountsByPlaceAndTag()
    {
        var gem = new GemstoneUpgradeTable.Row(5, new[] { 10, 11 }) { IngredientCounts = new[] { 1, 2 } };
        Assert.That(GemstoneUpgradeTable.WithNumbers(gem, new long[] { 5, 1, 2 }), Is.SameAs(gem));
        Assert.That(GemstoneUpgradeTable.WithNumbers(gem, new long[] { 5, 7, 2 }).IngredientCounts, Is.EqualTo(new[] { 7, 2 }));
        var other = GemstoneUpgradeTable.WithNumbers(gem, new long[] { 6, 7 });
        Assert.That((other.NextItemId, other.IngredientCounts), Is.EqualTo((6, gem.IngredientCounts)), "the server has other ingredients");

        var shard = new LapenshardTable.Row(1, 1, 2, 7, 3, 500, new MasteryRecipeTable.Ingredient[] { new(0, 4, 93), new(77, 5) });
        Assert.That(LapenshardTable.WithNumbers(shard, new long[] { 3, 500, 93, 4 }), Is.SameAs(shard));
        var dear = LapenshardTable.WithNumbers(shard, new long[] { 4, 90000, 12, 1, 93, 25 });
        Assert.That((dear.MinCount, dear.Meso, dear.Ingredients[0].Count, dear.Ingredients[1].Count), Is.EqualTo((4, 90000L, 25, 5)));

        int red = ItemTags.ByName("RedCrystal"), onyx = ItemTags.ByName("Onix");
        Assert.That((red, onyx), Is.EqualTo((93, 97)), "the numbers the server sends");
        var three = shard with { Ingredients = new MasteryRecipeTable.Ingredient[] { new(1, 78, red), new(2, 8333, onyx), new(77, 5) } };
        MasteryRecipeTable.Ingredient[] Taken(params long[] n) => LapenshardTable.WithNumbers(three, n).Ingredients.ToArray();
        Assert.That(Taken(3, 500, red, 80), Is.EqualTo(new MasteryRecipeTable.Ingredient[] { new(1, 80, red), new(77, 5) }), "the server takes no onyx");
        Assert.That(Taken(3, 500), Is.EqualTo(new MasteryRecipeTable.Ingredient[] { new(77, 5) }), "the server takes neither");
        Assert.That(Taken(3, 500, red, 80, 0, 4), Is.EqualTo(new MasteryRecipeTable.Ingredient[] { new(1, 80, red), new(2, 8333, onyx), new(77, 5) }),
            "the server takes something this client has no tag for");
    }

    [Test]
    public void ARecipeAndTheListByIngredientHaveTheServersAmounts()
    {
        var overlay = new BalanceBytes().Row(BalanceSection.Recipe, 70000001, 15, 4, 1200, 6, 8, 9, 1, 11, 1, 13).Overlay();
        var t = new MasteryRecipeTable(XDocument.Parse("<ms2receipe>" +
            "<receipe id='70000001' masteryType='7' requireMeso='5' requireItem1='20000004:0,0,3' rewardItem1='20000005,1,1'/>" +
            "<receipe id='70000002' masteryType='7' requireMeso='6' requireItem1='20000004:0,0,2' rewardItem1='20000005,1,1'/></ms2receipe>"), balance: overlay);
        int item = t.Find(70000001).Ingredients[0].ItemId;
        int[] Counts() => t.IngredientRecipes(item).OrderBy(u => u.RecipeId).Select(u => u.Count).ToArray();
        var r = t.Find(70000001);
        Assert.That(((int)r.Level, r.RequireMastery, r.RequireMeso, r.RewardMastery, r.HighPropLimit, r.NormalPropLimit), Is.EqualTo((15, 4u, 1200L, 6u, 8u, 9u)));
        Assert.That((r.Ingredients[0].Count, r.Rewards[0].Count), Is.EqualTo((11, 13)));
        Assert.That(t.Find(70000002).RequireMeso, Is.EqualTo(6));
        Assert.That(Counts(), Is.EqualTo(new[] { 11, 2 }));
        overlay.Clear();
        Assert.That((t.Find(70000001).RequireMeso, t.Find(70000001).Ingredients[0].Count), Is.EqualTo((5L, 3)));
        Assert.That(Counts(), Is.EqualTo(new[] { 3, 2 }));
    }

    [Test]
    public void AnAutoActionHasTheServersPrice()
    {
        var overlay = new BalanceBytes().Text("autoaction/AutoFishing/1", "90,45,70000").Overlay();
        var t = new SmartPushTable(XDocument.Parse("<ms2/>"), _ => true, XDocument.Parse("<ms2>" +
            "<package content='AutoFishing' id='0' duration='30' merat='100' meso='0'/>" +
            "<package content='AutoFishing' id='1' duration='60' merat='0' meso='50000'/></ms2>"), overlay);
        var p = t.GetPackage("AutoFishing", 1);
        Assert.That((p.DurationMinutes, p.Merat, p.Meso), Is.EqualTo((90u, 45L, 70000L)));
        Assert.That(t.GetPackageMerat("AutoFishing", 0), Is.EqualTo(100));
        overlay.Clear();
        Assert.That(t.GetPackage("AutoFishing", 1).Meso, Is.EqualTo(50000));
    }

    [Test]
    public void PetExperienceIsPerRarityFromOne()
    {
        var own = Enumerable.Range(0, 7).Select(_ => Enumerable.Repeat(5L, 100).ToArray()).ToArray();
        Assert.That(PetExpTable.WithNumbers(own, BalanceSet.Empty), Is.SameAs(own));
        var t = PetExpTable.WithNumbers(own, new BalanceBytes().Row(BalanceSection.PetExp, 3, 10, 20, 30, 40, 50, 60).Row(BalanceSection.PetExp, 200, 1).Set());
        Assert.That(t.Select(r => r[3]).Skip(1), Is.EqualTo(new long[] { 10, 20, 30, 40, 50, 60 }));
        Assert.That((t[1][4], own[1][3]), Is.EqualTo((5L, 5L)), "another level, and the table's own rows");
    }

    // The other numbers of the tables a window reads from GameTables itself. One that keeps its own copy goes on with the old number
    // after the server's came, so the hud gives it a function.
    [Test]
    public void TheHudCopiesNoNumberAServerCanChange()
    {
        string read = HudSource.Body("../../src/Ms2.Ui/GameTables.cs", "void ReadServerConstants(");
        var names = Regex.Matches(read, @"^        (\w+) = ", RegexOptions.Multiline).Select(m => m.Groups[1].Value).Append("BlackMarketSellMinPrice").Append("BlackMarketSellMaxPrice").ToHashSet();
        Assert.That(names, Has.Count.GreaterThan(40).And.Contains("StoreDepositMax"));
        var copies = new List<string>();
        foreach (var file in Directory.GetFiles(HudSource.Folder(), "*.cs"))
            foreach (Match m in Regex.Matches(System.IO.File.ReadAllText(file), @"^\s*(?:\w+\.)*\w+ = (?:\([a-z]+\))?(?:\w+\.)*(?:[tT]ables|t)\.(\w+)[;,]", RegexOptions.Multiline))
                if (names.Contains(m.Groups[1].Value)) copies.Add(Path.GetFileName(file) + ": " + m.Value.Trim());
        Assert.That(copies, Is.Empty);
    }

    // what is on the screen before the server's numbers come
    [Test]
    public void TheHudDrawsTheBarsAndChatPricesAgain()
    {
        Assert.That(HudSource.File("HudScene.cs"), Does.Contain("BalanceNumbersChanged += BalanceNumbersChanged").And.Contain("BalanceNumbersChanged -= BalanceNumbersChanged"));
        string body = HudSource.Body("HudScene.cs", "void BalanceNumbersChanged(");
        Assert.That(body, Does.Contain("bar.UpdateExp(3)").And.Contain("RefreshPoint()").And.Contain("RefreshPrices()"));
    }

    // the log line that tells an owner what differs: the client's own number is in its code when the tables have no row
    [Test]
    [GameData]
    public void AZeroForAConstantWithoutARowIsAChange()
    {
        using var packs = new PackSet(DataSets.Dir());
        BalanceOverlay.Of(packs).Set(new BalanceBytes().Text("MentorTokenMax", "0").Set());
        var constants = new ClientConstants(packs, _ => Array.Empty<System.Xml.Linq.XElement>());
        Assert.That(constants.Int("MentorTokenMax", 10000), Is.Zero);
        Assert.That(constants.ServerChanges(), Is.EqualTo(new[] { ("MentorTokenMax", (string)null, "0") }));
    }

    // the real tables: every one follows the overlay of its pack set, and the count of rows sees it
    [Test]
    [GameData]
    public void TheGameTablesFollowTheServerAndComeBack()
    {
        var packs = new PackSet(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        long exp = tables.NextExp(1);
        int gem = tables.GemstoneUpgrades.ItemIds.First();
        var goods = tables.Vip.Goods.FirstOrDefault();
        int fee = tables.MaidNameLengthMax;
        var units = tables.MesoMarketProductUnit;
        var bytes = new BalanceBytes().Text("MaidNameLengthMax", (fee + 1).ToString()).Row(BalanceSection.NextExp, 1, exp + 1).Row(BalanceSection.NextExp, 2, tables.NextExp(2))
            .Row(BalanceSection.Gemstone, gem, 1);
        if (goods != null) bytes.Row(BalanceSection.VipGoods, goods.Id, 48, 990, 890, 1, -1);
        BalanceOverlay.Of(packs).Set(bytes.Set());
        GameTables.RefreshBalance(packs);
        Assert.That((tables.NextExp(1), tables.GemstoneUpgrades.Find(gem).NextItemId, tables.MaidNameLengthMax), Is.EqualTo((exp + 1, 1, fee + 1)));
        if (goods != null)
        {
            var now = tables.Vip.Goods.First(g => g.Id == goods.Id);
            Assert.That((now.VipPeriodSeconds, now.Price, now.SalePrice, now.PayType, now.BuyLimit), Is.EqualTo((48 * 3600L, 990L, 890L, 9, goods.BuyLimit)));
        }
        var compared = tables.CompareBalance();
        Assert.That(compared["NextExp"], Is.EqualTo((2, 1)));
        Assert.That(compared["Gemstone"], Is.EqualTo((1, 1)));

        // what equipment sells for: the rank's constant and factor
        var (most, rate) = (tables.SellPriceMax(4), tables.EquipmentSellRate(4));
        BalanceOverlay.Of(packs).Set(new BalanceBytes().Text("SellPriceExcellentMax", (most + 7).ToString())
            .Row(BalanceSection.Factor, 3004, BitConverter.SingleToInt32Bits(rate + 1)).Set());
        GameTables.RefreshBalance(packs);
        Assert.That((tables.SellPriceMax(4), tables.EquipmentSellRate(4)), Is.EqualTo((most + 7, rate + 1)));
        Assert.That(tables.CompareBalance()["SellFactor"], Is.EqualTo((1, 1)));

        // the meso amounts: another first one, and none after it
        BalanceOverlay.Of(packs).Set(new BalanceBytes().Text("MesoMarketProductUnit0", "7000000").Text("count/MesoMarketProductUnit", "1").Set());
        GameTables.RefreshBalance(packs);
        Assert.That(tables.MesoMarketProductUnit, Is.EqualTo(new[] { 7000000L }));
        BalanceOverlay.Of(packs).Set(new BalanceBytes().Text("count/MesoMarketProductUnit", "0").Set());
        GameTables.RefreshBalance(packs);
        Assert.That(tables.MesoMarketProductUnit, Is.Empty);

        BalanceOverlay.Of(packs).Clear();
        GameTables.RefreshBalance(packs);
        Assert.That((tables.NextExp(1), tables.MaidNameLengthMax), Is.EqualTo((exp, fee)));
        Assert.That(tables.MesoMarketProductUnit, Is.EqualTo(units));
        Assert.That((tables.SellPriceMax(4), tables.EquipmentSellRate(4)), Is.EqualTo((most, rate)));
    }
}
