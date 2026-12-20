using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CMeratMarketMan::GetPurchaseErrorText (@0x140d5a330, meratmarketman.cpp:1630-1715) and the field-scene test of
/// FinishPendingPurchases (:1420): the level-limit text of a premium product (0xb4, GetLevelLimitText), the property
/// protection time (0xb6), the UGC buy limits (0xbd-0xbf), the remaining keyed errors and the code fallback (0x9f2).
/// </summary>
[DataFixture]
public class MeratPurchaseErrorTests
{
    /// <summary>A queue whose texts show what was asked: a common id as "#id", a key as itself with the numbers it formats.</summary>
    static MeratPurchaseQueue Queue() => new()
    {
        Text = id => id switch
        {
            0x688 => "{0} days, {1}", 0x5a7 => "protected", 0x9f2 => "error {0}", 0x9f4 => "{0}: {1}", 0x9f7 => "{0} {1} {2}",
            _ => $"#{id:x}",
        },
        TextKey = key => key.EndsWith("_range") ? key + " {0}-{1}"
            : key.EndsWith("_only") || key.EndsWith("_min") || key.EndsWith("_max") || key.Contains("_ugc_buy_limit_") ? key + " {0}"
            : key,
    };

    [Test]
    public void APremiumProductsLevelErrorNamesItsOwnLevels()
    {
        var q = Queue();
        string Level(short min, short max) => q.ErrorText(0xb4, new MeratPurchaseQueue.Pending { LevelLimit = (min, max) });
        Assert.That(Level(10, 20), Is.EqualTo("s_meratmarket_error_buy_limit_level_range 10-20"));
        Assert.That(Level(15, 15), Is.EqualTo("s_meratmarket_error_buy_limit_level_only 15"));
        Assert.That(Level(30, 0), Is.EqualTo("s_meratmarket_error_buy_limit_level_min 30"));
        Assert.That(Level(0, 40), Is.EqualTo("s_meratmarket_error_buy_limit_level_max 40"));
        Assert.That(Level(-1, 0), Is.EqualTo("s_meratmarket_error_buy_limit_level_min 65535"), "the limits are read unsigned");
        // a premium (kind 0) product without the row's limits gives its own; a UGC product and no buy keep the plain key
        var premium = new MeratProduct { Kind = 0, Premium = new MeratPremiumProduct { MinLevel = 50, MaxLevel = 60 } };
        Assert.That(q.ErrorText(0xb4, new MeratPurchaseQueue.Pending { Product = premium }), Is.EqualTo("s_meratmarket_error_buy_limit_level_range 50-60"));
        var ugc = new MeratProduct { Kind = 1, Premium = new MeratPremiumProduct { MinLevel = 50, MaxLevel = 60 } };
        Assert.That(q.ErrorText(0xb4, new MeratPurchaseQueue.Pending { Product = ugc }), Is.EqualTo("s_meratmarket_error_buy_limit_level"));
        Assert.That(q.ErrorText(0xb4), Is.EqualTo("s_meratmarket_error_buy_limit_level"));
        // a bill row of the shop (PremiumProduct) or the market (MeratProduct) carries the limits into the queue
        Assert.That(MeratPurchaseQueue.LevelLimitOf(new MarketBillRow { MarketProduct = premium }), Is.EqualTo(((short)50, (short)60)));
        Assert.That(MeratPurchaseQueue.LevelLimitOf(new MarketBillRow { MarketProduct = ugc }), Is.Null);
        Assert.That(MeratPurchaseQueue.LevelLimitOf(new MarketBillRow { Premium = new PremiumProduct { MinLevel = 7, MaxLevel = 0 } }), Is.EqualTo(((short)7, (short)0)));
    }

    [Test]
    public void TheProtectionUgcLimitAndKeyedErrorsHaveTheirTextsAndAnUnknownCodeIsNamed()
    {
        var q = Queue();
        q.ProtectionTime = () => 7;
        q.UgcLimits = () => new[] { 3, 0, 5, 14 };
        q.AchieveGoal = (id, grade) => id == MeratPurchaseQueue.UgcCharLevelAchieve && grade == 3 ? 40 : -1;
        Assert.That(q.ErrorText(0xb6), Is.EqualTo("7 days, protected"));
        Assert.That(q.ErrorText(0xbd), Is.EqualTo("s_meratmarket_error_ugc_buy_limit_achieve_account_char_level 40"));
        Assert.That(q.ErrorText(0xbe), Is.EqualTo("s_meratmarket_error_ugc_buy_limit_achieve_account_ad_level 0"), "no grade set: goal 0");
        Assert.That(q.ErrorText(0xbf), Is.EqualTo("s_meratmarket_error_ugc_buy_limit_product_buy_count 5"));
        Assert.That(q.ErrorText(0xc3), Is.EqualTo("s_meratmarket_error_country_limit"));
        Assert.That(q.ErrorText(0xa2), Is.EqualTo("s_meratmarket_error_random_payback_not_exist"));
        Assert.That(q.ErrorText(0xa3), Is.EqualTo("s_meratmarket_error_random_coupon_not_exist"));
        Assert.That(q.ErrorText(0xad), Is.EqualTo("s_ban_check_err_all_word"));
        Assert.That(q.ErrorText(0x1234), Is.EqualTo("error 4660"));
        q.UgcLimits = () => Array.Empty<int>();   // no settle settings yet
        Assert.That((q.ErrorText(0xbd), q.ErrorText(0xbf)), Is.EqualTo((
            "s_meratmarket_error_ugc_buy_limit_achieve_account_char_level 0", "s_meratmarket_error_ugc_buy_limit_product_buy_count 0")));
    }

    static MeretMarketPacket Failed(MeretMarketBuy buy, int error) =>
        MeretMarketPacket.Read(new Maple2.PacketLib.Tools.ByteReader(MeretMarketPacket.WriteFailed(buy, error)));

    [Test]
    public void TheFinishBoxShowsOnlyInTheFieldSceneAndTheQueueClearsEither()
    {
        foreach (bool field in new[] { true, false })
        {
            var q = Queue();
            var boxes = new List<string>();
            int cleared = 0;
            q.Send = _ => true;
            q.PriceText = (_, amount) => amount.ToString();
            q.ShowResult = (_, message, _) => boxes.Add(message);
            q.ClearBoughtBasketLines = () => cleared++;
            q.SceneId = () => field ? Ms2.Ui.Hud.QuitFlow.GameSceneId : Ms2.Ui.Hud.QuitFlow.LoadingSceneId;
            var buy = new MeretMarketBuy { Kind = 4, PremiumId = 1, Quantity = 1, Price = 100 };
            q.Queue(new MeratPurchaseQueue.Pending { Buy = buy, Name = "Hat", PayType = 1, LevelLimit = (10, 20) }, 4);
            q.Start(4);
            q.OnAnswer(Failed(buy, 0xb4));
            Assert.That(q.Running, Is.False);
            Assert.That((q.Count, cleared), Is.EqualTo((0, 1)), field ? "field" : "loading");
            if (field) Assert.That(boxes, Has.Count.EqualTo(1).And.Some.Contains("s_meratmarket_error_buy_limit_level_range 10-20"));
            else Assert.That(boxes, Is.Empty, "outside the field scene no box");
        }
    }

    /// <summary>Every key GetPurchaseErrorText and GetLevelLimitText read and every common id it formats has a text, and the
    /// two UGC buy-limit trophies have grades with a condition goal, on each data set. The GMS2 string table lacks three of
    /// the keys (a data gap of that version: the text then shows the key); they are named, the rest must be there.</summary>
    [Test]
    [GameData]
    public void EveryPurchaseErrorTextAndTheUgcLimitTrophiesExist()
    {
        var d = DataSets.Dir();
        var packs = TestData.Packs(d);
        var tables = GameTables.Shared(packs, "en");
        bool kr = TablePath.Region(e => packs.Exists("Xml", e)) == "kr";
        string[] keys =
        {
            "s_meratmarket_error_result_buy_change_star_point", "s_meratmarket_error_result_gift_own_product",
            "s_meratmarket_error_result_buy_sold_out_limitedbundle", "s_meratmarket_error_result_buy_sold_out_changeable",
            "s_meratmarket_error_result_buy_ing", "s_meratmarket_error_result_buy_achieve_complete", "s_meratmarket_error_result_gift_cannot",
            "s_meratmarket_error_buy_limit_level", "s_meratmarket_error_buy_limit_level_only", "s_meratmarket_error_buy_limit_level_range",
            "s_meratmarket_error_buy_limit_level_min", "s_meratmarket_error_buy_limit_level_max", "s_meratmarket_error_buy_limit_job",
            "s_meratmarket_error_buy_not_pcbang", "s_meratmarket_error_buy_low_pcbang_level", "s_meratmarket_error_buy_shutdown",
            "s_meratmarket_error_buy_invalid_price_type", "s_meratmarket_error_ugc_buy_limit_achieve_account_char_level",
            "s_meratmarket_error_ugc_buy_limit_achieve_account_ad_level", "s_meratmarket_error_ugc_buy_limit_product_buy_count",
            "s_meratmarket_error_country_limit", "s_meratmarket_error_random_payback_not_exist", "s_meratmarket_error_random_coupon_not_exist",
            "s_ban_check_err_all_word",
        };
        int[] ids = { 0x9e8, 0x9e9, 0x9ea, 0x9eb, 0x9ec, 0x9ee, 0x9ef, 0x9f0, 0x9ed, 0xa0f, 0xa6e, 0xa47, 0xa48, 0x688, 0x5a7, 0x9f2 };
        var missing = keys.Where(k => string.IsNullOrEmpty(tables.Common(k))).ToList();
        missing.AddRange(ids.Where(i => string.IsNullOrEmpty(tables.Common(i))).Select(i => $"0x{i:x}"));
        var trophies = AchieveData.LoadAll(packs);
        var goals = new List<string>();
        foreach (int id in new[] { MeratPurchaseQueue.UgcCharLevelAchieve, MeratPurchaseQueue.UgcAdLevelAchieve })
        {
            if (!trophies.TryGetValue(id, out var a)) { missing.Add($"trophy {id}"); continue; }
            var grades = a.Grades.Values.OrderBy(g => g.Grade).ToList();
            if (grades.Count == 0 || grades.Any(g => g.Condition == null)) missing.Add($"trophy {id}: a grade without a condition");
            goals.Add($"{id}: {string.Join(",", grades.Select(g => $"{g.Grade}={g.Condition?.Goal}"))}");
        }
        TestContext.Progress.WriteLine($"{d}: purchase error keys {keys.Length}, ids {ids.Length}, trophies {string.Join("; ", goals)}, missing {missing.Count}: {string.Join("; ", missing)}");
        string[] gms2Gaps =
        {
            "s_meratmarket_error_result_buy_sold_out_changeable", "s_meratmarket_error_random_payback_not_exist",
            "s_meratmarket_error_random_coupon_not_exist",
        };
        Assert.That(kr ? missing : missing.Except(gms2Gaps), Is.Empty);
    }
}
