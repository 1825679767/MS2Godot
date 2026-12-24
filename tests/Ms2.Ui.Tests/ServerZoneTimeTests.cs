using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Times the client shows or checks through CMsTime (commonfiles/mstime.cpp, GetLocalTm): the zone the server gave, never the
/// PC's own zone. Each case is run in two server zones (KST and CST), so a reading in the PC's zone fails one of them
/// whatever zone the test process runs in. The zone is process-wide, so these tests are not parallel.
/// </summary>
[NonParallelizable]
public class ServerZoneTimeTests
{
    const int Kst = -32400, Cst = 21600;   // CMsTime zone seconds: west of UTC

    /// <summary>2026-12-07 20:04:05 UTC = 12-08 05:04:05 KST = 12-07 14:04:05 CST.</summary>
    static readonly long T = new DateTimeOffset(2026, 12, 7, 20, 4, 5, TimeSpan.Zero).ToUnixTimeSeconds();

    static void InZones(Action<bool> run)
    {
        var zone = Ms2.Net.MsTime.Save();
        try
        {
            Ms2.Net.MsTime.SetTimeZone(Kst, 0);
            run(true);
            Ms2.Net.MsTime.SetTimeZone(Cst, 0);
            run(false);
        }
        finally { Ms2.Net.MsTime.Restore(zone); }
    }

    /// <summary>The own rows' expiry and the meso row's end time: CMsTime tEnd(m_nExpire) (uiblackmarketpage.cpp:1720-1722,
    /// mesomarketproductcli.cpp:93).</summary>
    [Test]
    public void BlackMarketPeriodIsInTheServerZone()
    {
        var c = new BlackMarketDialogController(new BlackMarketBook());
        InZones(kst => Assert.That(c.LocalTime(T),
            Is.EqualTo(kst ? new DateTime(2026, 12, 8, 5, 4, 5) : new DateTime(2026, 12, 7, 14, 4, 5)), kst ? "KST" : "CST"));
    }

    /// <summary>The report history's "[%2d:%2d:%2d]" line times: CMsTime of the line's server time (uimessenger.cpp:3412-3415).</summary>
    [Test]
    public void ReportHistoryTimesAreInTheServerZone()
    {
        var m = new MessengerBrowser { ServerTime = () => T };
        m.ReportLine("A", "x", 1);
        InZones(kst => Assert.That(m.FormatReportHistory(T + 1),
            Does.StartWith(kst ? "[ 5: 4: 5]" : "[14: 4: 5]"), kst ? "KST" : "CST"));
    }

    /// <summary>The month reset (type 3) lasts the days of the server zone's month (uishopdialog.cpp:1624-1626): at
    /// 2026-03-01 02:00 UTC it is March in KST, still February in CST.</summary>
    [Test]
    public void ShopMonthResetIsTheServerZoneMonth()
    {
        long t = new DateTimeOffset(2026, 3, 1, 2, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        InZones(kst =>
        {
            var info = new ShopInfo { ResetType = 3 };
            new ShopController { ServerTime = () => t }.ReadShopInfo(info);
            Assert.That(info.ResetInterval, Is.EqualTo((kst ? 31 : 28) * 86400), kst ? "KST" : "CST");
        });
    }

    /// <summary>The buy period's days, 1 Sunday to 7 Saturday, are the server zone's weekday (npcshopproductbase.cpp:311-312 -> npcshopdata.cpp:531-595):
    /// T is Tuesday in KST, Monday in CST.</summary>
    [Test]
    public void ShopBuyDayIsTheServerZoneWeekday()
    {
        var shop = new ShopController { ServerTime = () => T };
        InZones(kst =>
        {
            var day = kst ? DayOfWeek.Tuesday : DayOfWeek.Monday;
            var p = new ShopController.Product { Record = new ShopProduct { Period = new ShopBuyPeriod { HasPart = true, Days = { (int)day + 1 } } } };
            Assert.That(shop.CheckBuyPeriod(p, out _), Is.True, kst ? "KST" : "CST");
        });
    }
}
