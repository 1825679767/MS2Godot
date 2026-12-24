using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui.Shop;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CNpcShopProductCli::CheckBuyPeriod (@0x140db70a0, npcshopproductbase.cpp:307-406): what the shop says about an item outside
/// its sale period, one test case per form of the text. Most cases take each string as its key and arguments. The zone is
/// process-wide, so these tests are not parallel.
/// </summary>
[DataFixture]
[NonParallelizable]
public class ShopPeriodTextTests
{
    static long At(int y, int m, int d, int h = 0, int min = 0, int s = 0) => new DateTimeOffset(y, m, d, h, min, s, TimeSpan.Zero).ToUnixTimeSeconds();

    /// <summary>A Monday, 14:04:05 in the zone the tests set (UTC).</summary>
    static readonly long Now = At(2026, 12, 7, 14, 4, 5);
    const int Sunday = 1, Monday = 2, Tuesday = 3, Saturday = 7;

    MsTime.State zone;
    [SetUp] public void Zone() { zone = MsTime.Save(); MsTime.SetTimeZone(0, 0); }
    [TearDown] public void ZoneBack() => MsTime.Restore(zone);

    static ShopBuyPeriod Period(long start = 0, long end = 0, int[] days = null, params (int, int)[] hours) => new()
    {
        HasTime = start > 0 || end > 0, Start = start, End = end, HasPart = days != null || hours.Length > 0,
        Days = new List<int>(days ?? Array.Empty<int>()), PartTimes = new List<(int, int)>(hours),
    };

    static string Text(ShopBuyPeriod p, int language = 0) =>
        ShopPeriodText.Refusal(p, Now, (key, args) => $"{key["s_err_".Length..]}({string.Join("; ", args)})", d => "day" + d, language);

    static IEnumerable<TestCaseData> Forms()
    {
        long from = At(2026, 12, 9, 8), to = At(2026, 12, 20, 23, 30);
        int[] days = { Saturday, Tuesday, Saturday };
        (int, int) morning = (9 * 3600, 11 * 3600 + 30 * 60), night = (22 * 3600, 24 * 3600);
        TestCaseData c(string name, ShopBuyPeriod p, string text) => new TestCaseData(p, text).SetArgDisplayNames(name);
        yield return c("over", Period(At(2026, 12, 1), At(2026, 12, 7)), "invalid_item_cannot_buy_by_period()");
        yield return c("not begun", Period(from, to), "cannot_buy_period(2026/12/09 08:00:00; 2026/12/20 23:30:00)");
        yield return c("not begun, no end", Period(from), "cannot_buy_period_from_start(2026/12/09 08:00:00)");
        yield return c("days", Period(days: days), "cannot_buy_period_day(day3, day7)");
        yield return c("days, dates", Period(from, to, days),
            "cannot_buy_period_day_and_date(day3, day7; cannot_buy_period_fmt_date(2026/12/09; 2026/12/20))");
        yield return c("days, from", Period(from, 0, days),
            "cannot_buy_period_day_and_date(day3, day7; cannot_buy_period_fmt_date_from_start(2026/12/09))");
        yield return c("days, until", Period(0, to, days),
            "cannot_buy_period_day_and_date(day3, day7; cannot_buy_period_fmt_date_to_end(2026/12/20))");
        yield return c("days, hours", Period(0, 0, days, morning, night),
            "cannot_buy_period_day_and_parttime(day3, day7; cannot_buy_period_fmt_part_time(9; 0; 11; 30), cannot_buy_period_fmt_part_time(22; 0; 24; 0))");
        yield return c("days, hours, dates", Period(from, to, days, morning),
            "cannot_buy_period_day_and_parttime_and_date(day3, day7; cannot_buy_period_fmt_part_time(9; 0; 11; 30); cannot_buy_period_fmt_date(2026/12/09; 2026/12/20))");
    }

    [TestCaseSource(nameof(Forms))]
    public void EachPeriodHasItsText(ShopBuyPeriod p, string text)
    {
        Assert.That(ShopPeriodText.Allows(p, Now), Is.False);
        Assert.That(Text(p), Is.EqualTo(text));
    }

    [Test]
    public void TheDatesAreInTheLanguagesOrder()
    {
        long from = At(2026, 12, 9, 8);
        Assert.That(Text(Period(from), 2), Is.EqualTo("cannot_buy_period_from_start(12/09/2026 08:00:00 )"));
        Assert.That(Text(Period(from, 0, new[] { Sunday }), 5), Does.Contain("from_start(09.12.2026)"));
    }

    [Test]
    public void DatesAndHoursAreHalfOpenAndDaysCountFromSunday()
    {
        int second = 14 * 3600 + 4 * 60 + 5;
        Assert.Multiple(() =>
        {
            Assert.That(ShopPeriodText.Allows(Period(Now), Now), Is.True, "its first second");
            Assert.That(ShopPeriodText.Allows(Period(Now + 1), Now), Is.False);
            Assert.That(ShopPeriodText.Allows(Period(0, Now + 1), Now), Is.True);
            Assert.That(ShopPeriodText.Allows(Period(0, Now), Now), Is.False, "the end is outside");
            Assert.That(ShopPeriodText.Allows(Period(0, 0, null, (second, second + 1)), Now), Is.True);
            Assert.That(ShopPeriodText.Allows(Period(0, 0, null, (second - 9, second)), Now), Is.False, "the end is outside");
            Assert.That(ShopPeriodText.Allows(Period(0, 0, null, (0, 1), (second, second + 1)), Now), Is.True, "the second window");
            for (int day = 1; day <= 7; day++)
                Assert.That(ShopPeriodText.Allows(Period(days: new[] { day }), Now), Is.EqualTo(day == Monday), "day " + day);
            Assert.That(ShopPeriodText.Allows(Period(), Now), Is.True, "nothing set");
        });
    }

    static (ShopController, GameTables) Shop()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var shop = new ShopController { ServerTime = () => Now };
        _ = new UiHost(TestData.Movies(packs).Open(shop.Movie).Player, shop, new UiModel(tables));   // the shop's Model
        return (shop, tables);
    }

    /// <summary>The shop's own strings: every form is there in each data set, and names its days, hours and dates.</summary>
    [Test, GameData]
    public void TheShopNamesThePeriodWithItsOwnStrings()
    {
        var (shop, tables) = Shop();
        string error(ShopBuyPeriod p)
        {
            Assert.That(shop.CheckBuyPeriod(new ShopController.Product { Record = new ShopProduct { Period = p } }, out var e), Is.False);
            return e;
        }
        string tuesday = tables.Common(0x55c + Tuesday - 1), over = tables.Common("s_err_invalid_item_cannot_buy_by_period");
        Assert.That(tuesday, Is.Not.Empty);
        Assert.That(over, Is.Not.Empty);
        foreach (TestCaseData c in Forms())
        {
            var p = (ShopBuyPeriod)c.Arguments[0];
            string e = error(p);
            TestContext.WriteLine(e);
            Assert.That(e, Is.Not.Empty);
            Assert.That(e, Does.Not.Contain("{").And.Not.Contain("s_err_"));
            if (p.End == At(2026, 12, 7)) { Assert.That(e, Is.EqualTo(over)); continue; }
            if (p.Days.Count > 0) Assert.That(e, Does.Contain(tuesday));
            if (p.PartTimes.Count > 0) Assert.That(e, Does.Contain("11").And.Contain("30"));
            if (p.Start > 0) Assert.That(e, Does.Contain("09"));
            if (p.End > 0) Assert.That(e, Does.Contain("20"));
        }
    }

    [Test, GameData]
    public void AnItemWithALifeSellsUpToAndWithItsLastSecond()
    {
        var (shop, tables) = Shop();
        ShopController.Product until(long time) => new() { Record = new ShopProduct { Life = new ShopItemLife(2, 0, time) } };
        Assert.That(shop.CheckBuyPeriod(until(Now), out _), Is.True);
        Assert.That(shop.CheckBuyPeriod(until(Now - 1), out var error), Is.False);
        Assert.That(error, Is.EqualTo(tables.Common("s_blackmarket_error_buy_expired")).And.Not.Empty);
    }
}
