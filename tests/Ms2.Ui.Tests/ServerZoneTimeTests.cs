using Ms2.Ui.Hud;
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
}
