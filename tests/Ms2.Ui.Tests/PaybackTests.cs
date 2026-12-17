using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>PaybackTable (@0x14071aff0) and PaybackManagerClient (@0x140a8afb0): the shares, the period and reset window, the packet effects.</summary>
public class PaybackTests
{
    static XDocument Doc(params (int Level, int Percent)[] rows) =>
        new(new XElement("ms2", rows.Select(r => new XElement("payback", new XAttribute("adventure_level", r.Level), new XAttribute("payback_percent", r.Percent)))));

    static long T(int y, int m, int d, int h = 0, int min = 0, int s = 0) => PaybackTable.MakeTime(y, m, d, h, min, s);

    static PaybackTable Table(int start = 20261105, int end = 20261205) =>
        new(Doc((10, 20), (1, 50), (5, 30), (0, 99)), _ => true, start, end, 5);

    [Test]
    public void TheLevelsAreSortedAndALevelOfZeroIsSkipped()
    {
        var t = Table();
        Assert.That(t.Levels.Select(l => l.Level), Is.EqualTo(new uint[] { 1, 5, 10 }));
        Assert.That(t.TotalWeight, Is.EqualTo(100u));
    }

    [Test]
    public void TheMeratSplitsByWeightAndTheLastLevelTakesTheRest()
    {
        var t = Table();
        Assert.That(t.Levels.Select(l => t.LevelMerat(l, 1001)), Is.EqualTo(new long[] { 500, 300, 201 }));
        Assert.That(t.MeratUpTo(5, 1001), Is.EqualTo(800));
        Assert.That(t.MeratUpTo(0, 1001), Is.Zero);
        Assert.That(t.MeratTotal(1001), Is.EqualTo(1001));
        Assert.That(t.LevelPercent(t.Levels[0]), Is.EqualTo(50f));
        Assert.That(t.PercentUpTo(5), Is.EqualTo(80f));
    }

    [Test]
    public void ATableWithoutFeatureLoadsNothing()
    {
        var t = new PaybackTable(Doc((1, 100)), _ => true, 20261105, 20261205, 5, featureEnabled: false);
        Assert.That(t.Levels, Is.Empty);
        Assert.That(t.MeratTotal(100), Is.Zero);
        Assert.That(t.InPeriod(T(2026, 11, 20)), Is.False);
        Assert.That(t.IsResetWindow(T(2026, 12, 1, 0, 1)), Is.False);
    }

    [Test]
    public void ThePeriodRunsFromTheStartDayToTheEndDayInclusive()
    {
        var t = Table();
        Assert.That(t.InPeriod(T(2026, 11, 4, 23, 59, 59)), Is.False);
        Assert.That(t.InPeriod(T(2026, 11, 5)), Is.True);
        Assert.That(t.InPeriod(T(2026, 12, 5, 23, 59, 58)), Is.True);
        Assert.That(t.InPeriod(T(2026, 12, 5, 23, 59, 59)), Is.False, "start <= time < end, the end is the day's last second");
        Assert.That(Table(0, 0).InPeriod(T(2026, 11, 20)), Is.False);
    }

    [Test]
    public void TheResetWindowIsTheFirstMinutesOfAMonthsFirstDay()
    {
        var t = Table();
        Assert.That(t.IsResetWindow(T(2026, 12, 1, 0, 0, 0)), Is.True);
        Assert.That(t.IsResetWindow(T(2026, 12, 1, 0, 5, 0)), Is.True);
        Assert.That(t.IsResetWindow(T(2026, 12, 1, 0, 5, 1)), Is.False, "PaybackRewardMinutes = 5");
        Assert.That(t.IsResetWindow(T(2026, 12, 1, 1, 0, 0)), Is.False);
        Assert.That(t.IsResetWindow(T(2026, 12, 2, 0, 1, 0)), Is.False);
    }

    [Test]
    public void APaybackDayIsInsideTheMonthPeriodWithAnotherMonthThanNow()
    {
        var t = Table();
        Assert.That(t.InMonthPeriod(T(2026, 11, 20)), Is.False, "the start's own month has no payout");
        Assert.That(t.InMonthPeriod(T(2026, 12, 20)), Is.True);
        Assert.That(t.IsPaybackDay(T(2026, 12, 20), 0), Is.True);
        Assert.That(t.IsPaybackDay(T(2026, 12, 20), T(2026, 11, 20)), Is.True);
        Assert.That(t.IsPaybackDay(T(2026, 12, 20), T(2026, 12, 3)), Is.False);
        Assert.That(t.IsPaybackDay(T(2026, 11, 20), 0), Is.False);
    }

    [Test]
    public void TheMonthPeriodRunsToTheEndOfTheMonthAfterTheEndsMonth()
    {
        var t = Table();                                                 // the end 2026-12-05: its next month start is 2027-01-01
        Assert.That(t.InMonthPeriod(T(2027, 1, 20)), Is.True, "GetNthMonthStart(next month start of the end, 0): the month after the end's month");
        Assert.That(t.InMonthPeriod(T(2027, 1, 31, 23, 59, 58)), Is.True);
        Assert.That(t.InMonthPeriod(T(2027, 1, 31, 23, 59, 59)), Is.False, "time < the last second");
        Assert.That(t.InMonthPeriod(T(2027, 2, 1)), Is.False);
    }

    [TestCase(2024, 2, 29)] [TestCase(2100, 2, 28)] [TestCase(2000, 2, 29)] [TestCase(2026, 4, 30)] [TestCase(2026, 12, 31)]
    public void TheDaysInAMonth(int year, int month, int days) => Assert.That(PaybackTable.DaysInMonth(year, month), Is.EqualTo(days));

    [Test]
    public void TheNextMonthStartCrossesTheYear()
    {
        Assert.That(PaybackTable.NextMonthStart(T(2026, 12, 15, 12)), Is.EqualTo(T(2027, 1, 1)));
        Assert.That(PaybackTable.NextMonthStart(T(2026, 2, 28, 23)), Is.EqualTo(T(2026, 3, 1)));
    }

    // ---- the manager ----

    static MeratProduct Product(int id, long start = 0, long end = 0) => new() { Kind = 0, Premium = new MeratPremiumProduct { Id = id, StartDate = start, EndDate = end } };

    static PaybackManager Manager(long now, bool held = true, bool feature = true) => new()
    {
        Table = Table(),
        ServerNow = () => now,
        EventHeld = () => held,
        FeatureEnabled = () => feature,
        Text = key => key == "s_payback_dialog_period" ? "{0}/{1}/{2}-{3}/{4}/{5}" : key,
    };

    [Test]
    public void AvailableNeedsTheFeatureTheHeldEventAndThePeriod()
    {
        long now = T(2026, 11, 20);
        Assert.That(Manager(now).IsAvailable(), Is.True);
        Assert.That(Manager(now, held: false).IsAvailable(), Is.False);
        Assert.That(Manager(now, feature: false).IsAvailable(), Is.False);
        Assert.That(Manager(T(2027, 1, 1)).IsAvailable(), Is.False);
        Assert.That(Manager(now).MenuButton, Is.EqualTo("$s_meratmarket_btn_payback"));
        Assert.That(Manager(now, held: false).MenuButton, Is.Null);
    }

    [Test]
    public void AStatusKeepsTheLevelAndTheMeratAndTellsTheOldOnes()
    {
        var m = Manager(T(2026, 11, 20));
        var seen = new List<(int, uint)>();
        m.StatusChanged += (l, mer) => seen.Add((l, mer));
        m.OnPacket(new PaybackStatus(3, 100));
        m.OnPacket(new PaybackStatus(4, 250));
        Assert.That((m.Level, m.Merat), Is.EqualTo((4, 250u)));
        Assert.That(seen, Is.EqualTo(new[] { (0, 0u), (3, 100u) }));
    }

    [Test]
    public void AStatusWhileNotAvailableClosesTheDialog()
    {
        var m = Manager(T(2026, 11, 20), held: false);
        int closed = 0, changed = 0;
        m.CloseDialog += () => closed++;
        m.StatusChanged += (_, _) => changed++;
        m.OnPacket(new PaybackStatus(3, 100));
        Assert.That((closed, changed), Is.EqualTo((1, 0)));
        Assert.That(m.Level, Is.EqualTo(3), "the status is kept anyway");
    }

    [Test]
    public void NothingIsKeptWithoutTheFeature()
    {
        var m = Manager(T(2026, 11, 20), feature: false);
        m.OnPacket(new PaybackStatus(3, 100));
        m.OnPacket(new PaybackProducts(new List<MeratProduct> { Product(1) }));
        Assert.That((m.Level, m.Merat, m.Products.Count), Is.EqualTo((0, 0u, 0)));
        Assert.That(m.FirstSellingProduct(), Is.Null);
    }

    [Test]
    public void TheProductsAreSortedByStartDateAndTheFirstOnSaleIsTheSellingOne()
    {
        long now = T(2026, 11, 20);
        var m = Manager(now);
        m.OnPacket(new PaybackProducts(new List<MeratProduct> { Product(3, now - 10, now + 100), Product(1, now + 50, now + 100), Product(2, now - 50, now - 20), Product(4) }));
        Assert.That(m.Products.Select(p => p.Premium.Id), Is.EqualTo(new[] { 4, 2, 3, 1 }));
        Assert.That(m.FirstSellingProduct().Premium.Id, Is.EqualTo(4), "no dates at all is on sale, and sorts first");
        m.OnPacket(new PaybackProducts(new List<MeratProduct> { Product(2, now - 50, now - 20), Product(1, now + 50, now + 100) }));
        Assert.That(m.Products.Count, Is.EqualTo(2), "a new list replaces the old");
        Assert.That(m.FirstSellingProduct(), Is.Null, "one ended, one not started");
        Assert.That(m.HasSellingProduct(Product(3, now - 10, now + 100)), Is.False);
    }

    [Test]
    public void ThePeriodTextFollowsTheStartMonthTheNextMonthAndOtherMonths()
    {
        Assert.That(Manager(T(2026, 11, 20)).PeriodText(), Is.EqualTo("2026/11/5-2026/12/31"), "in the start's month: from its day to the end of the next month");
        Assert.That(Manager(T(2026, 12, 10)).PeriodText(), Is.EqualTo("2026/11/5-2026/12/31"), "in the next month: from the start day");
        Assert.That(Manager(T(2027, 2, 10)).PeriodText(), Is.EqualTo("2027/2/1-2027/2/28"), "another month: the month itself");
        var noStart = Manager(T(2026, 11, 20));
        noStart.Table = Table(0, 0);
        Assert.That(noStart.PeriodText(), Is.EqualTo("2026/11/1-2026/11/30"));
    }

    [Test]
    public void PayTypeFollowsGetPayCurrencyThenTheCurrencyMap()
    {
        // GetPayCurrency (3 paid as 1) then FUN_14069c3e0, as UIPaybackDialog::OnBuy builds the bill's currency
        int Pay(byte c) => MeratProductRules.PayTypeOfCurrency(MeratProductRules.PayCurrency(c));
        Assert.That(Pay(0), Is.EqualTo(1), "meso");
        Assert.That(Pay(1), Is.EqualTo(3), "merat");
        Assert.That(Pay(3), Is.EqualTo(3), "event merat");
        Assert.That(Pay(2), Is.EqualTo(9), "red merat");
    }

    /// <summary>PaybackManagerClient::IsEnabled (@0x140a8be80, paybackmanagerclient.cpp:284-297): content shutdown 0x6f
    /// disables payback and notifies 0x2f7 only when notify is true.</summary>
    [Test]
    public void ContentShutdown0x6FDisablesPaybackAndNotifies0x2F7WhenAsked()
    {
        var notices = new List<int>();
        bool shutdown = true;
        var m = Manager(T(2026, 11, 20));
        m.ContentShutdown = () => shutdown;
        m.NotifyShutdown = notices.Add;

        Assert.That(m.IsEnabled(false), Is.False);
        Assert.That(m.IsAvailable(false), Is.False);
        Assert.That(notices, Is.Empty, "notify=false does not emit 0x2f7");

        Assert.That(m.IsEnabled(true), Is.False);
        Assert.That(notices, Is.EqualTo(new[] { PaybackManager.ShutdownNoticeId }));

        notices.Clear();
        Assert.That(m.IsAvailable(true), Is.False);
        Assert.That(notices, Is.EqualTo(new[] { PaybackManager.ShutdownNoticeId }));

        shutdown = false;
        notices.Clear();
        Assert.That(m.IsAvailable(true), Is.True);
        Assert.That(notices, Is.Empty);
    }

    /// <summary>PaybackManagerClient::FUN_140a8b490 (@0x140a8b490, paybackmanagerclient.cpp:179-225): sets bill Extra to
    /// s_payback_bill_bottom_detail_text when a pay-type-3 row matches the first selling payback product by SerialId or product.</summary>
    [Test]
    public void ApplyBillBottomLineSetsExtraOnlyForFirstSellingMeratRow()
    {
        long now = T(2026, 11, 20);
        var m = Manager(now);
        m.Text = key => key == "s_payback_bill_bottom_detail_text" ? "PAYBACK_BOTTOM" : key;
        var p1 = Product(101, now - 10, now + 10);
        var p2 = Product(202, now - 5, now + 10);
        m.OnPacket(new PaybackProducts(new List<MeratProduct> { p2, p1 }));

        // Match via SerialId with PayType 3 on a Merat Market bill (0x4ec1)
        var bill1 = new Ms2.Ui.Shop.MarketBillParam { DialogId = Ms2.Ui.Shop.MeratMarketDialogController.UiId };
        bill1.Rows.Add(new Ms2.Ui.Shop.MarketBillRow { SerialId = 101, PayType = 3 });
        m.ApplyBillBottomLine(bill1);
        Assert.That(bill1.Extra, Is.EqualTo("PAYBACK_BOTTOM"));

        // Match via MarketProduct.Premium.Id with PayType 3 (e.g., PaybackDialog 0x4f93)
        var bill2 = new Ms2.Ui.Shop.MarketBillParam { DialogId = Ms2.Ui.Hud.PaybackDialogController.UiId };
        bill2.Rows.Add(new Ms2.Ui.Shop.MarketBillRow { SerialId = 0, MarketProduct = p1, PayType = 3 });
        m.ApplyBillBottomLine(bill2);
        Assert.That(bill2.Extra, Is.EqualTo("PAYBACK_BOTTOM"));

        // Match via Premium.Id with PayType 3 (star shop ASMeratMarketBuyBillData row)
        var billStarShop = new Ms2.Ui.Shop.MarketBillParam { DialogId = 0x4e3b };
        billStarShop.Rows.Add(new Ms2.Ui.Shop.MarketBillRow { SerialId = 0, Premium = new PremiumProduct { Id = 101 }, PayType = 3 });
        m.ApplyBillBottomLine(billStarShop);
        Assert.That(billStarShop.Extra, Is.EqualTo("PAYBACK_BOTTOM"));

        // Non-MeratMarket bills (CashShop 0x4ebc, non-Merat shop row without MarketProduct/Premium) do not match dynamic_cast<ASMeratMarketBuyBillData*>
        var billCashShop = new Ms2.Ui.Shop.MarketBillParam { DialogId = Ms2.Ui.Hud.CashShopDialogController.UiId };
        billCashShop.Rows.Add(new Ms2.Ui.Shop.MarketBillRow { SerialId = 101, PayType = 3 });
        m.ApplyBillBottomLine(billCashShop);
        Assert.That(billCashShop.Extra, Is.EqualTo(""), "CashShop bill is not ASMeratMarketBuyBillData");

        var billNonMerat = new Ms2.Ui.Shop.MarketBillParam { DialogId = 0x4e3b };
        billNonMerat.Rows.Add(new Ms2.Ui.Shop.MarketBillRow { SerialId = 101, PayType = 3 });
        m.ApplyBillBottomLine(billNonMerat);
        Assert.That(billNonMerat.Extra, Is.EqualTo(""), "non-Merat row without MarketProduct/Premium is skipped");

        // Non-merat PayType (1 = meso) or second product does not trigger
        var billWrongPay = new Ms2.Ui.Shop.MarketBillParam { DialogId = Ms2.Ui.Shop.MeratMarketDialogController.UiId };
        billWrongPay.Rows.Add(new Ms2.Ui.Shop.MarketBillRow { SerialId = 101, PayType = 1 });
        m.ApplyBillBottomLine(billWrongPay);
        Assert.That(billWrongPay.Extra, Is.EqualTo(""));

        var billSecond = new Ms2.Ui.Shop.MarketBillParam { DialogId = Ms2.Ui.Shop.MeratMarketDialogController.UiId };
        billSecond.Rows.Add(new Ms2.Ui.Shop.MarketBillRow { SerialId = 202, PayType = 3 });
        m.ApplyBillBottomLine(billSecond);
        Assert.That(billSecond.Extra, Is.EqualTo(""));

        // Shutdown suppresses bottom line
        m.ContentShutdown = () => true;
        var billShut = new Ms2.Ui.Shop.MarketBillParam { DialogId = Ms2.Ui.Shop.MeratMarketDialogController.UiId };
        billShut.Rows.Add(new Ms2.Ui.Shop.MarketBillRow { SerialId = 101, PayType = 3 });
        m.ApplyBillBottomLine(billShut);
        Assert.That(billShut.Extra, Is.EqualTo(""));
    }
}
