using Ms2.Net;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The sale period's text of a VIP goods row (commonfiles/vipgoods.cpp:102): the table's dates in the language's own date
/// text, the same in every zone; alone, as the zone is the process's.</summary>
[NonParallelizable]
[DataFixture]
public class VipGoodsPeriodTests
{
    /// <summary>The language's own date text, which is not month/day everywhere.</summary>
    [TestCase("en"), TestCase("kr"), TestCase("de"), GameData]
    public void TheSalePeriodIsTheLanguagesDateText(string language)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var c = new VipGoodsShopDialogController(new VipState());
        var (_, p) = src.Open(c.Movie, r => r.Budget = 40_000_000);
        var h = new UiHost(p, c, new UiModel(GameTables.Shared(packs, language)));
        Assert.That(h.Load(), Is.True);
        long start = new DateTimeOffset(2026, 1, 31, 20, 5, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var none = Array.Empty<int>();
        var row = new VipGoods(1, start, start + 86400, 0, 0, 0, 0, 0, 0, 0, 0, none, none, none, Array.Empty<long>());
        string Date(params object[] parts) => Ms2.Quest.ClientFormat.Format(c.Model.Tables.Common("s_common_month_date_hour_min"), parts);
        Assert.That(Date(2, 1, 5, 5), Does.Contain("05"));
        var was = MsTime.Save();
        try
        {
            foreach (int zone in new[] { -9 * 3600, 0 })
            {
                MsTime.SetTimeZone(zone, 0);
                Assert.That(c.SalesPeriodText(row), Does.Contain(Date(1, 31, 20, 5)).And.Contain(Date(2, 1, 20, 5)));
            }
        }
        finally { MsTime.Restore(was); h.Unload(); }
    }
}
