using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// PaybackManagerClient (client/ms2/paybackmanagerclient.cpp): the client side of the merat payback event: the player's payback level
/// and merat (Payback packet kind 0), the product list sorted by start date (kind 1), the availability checks (including
/// content shutdown 0x6f), the market bill bottom line (<see cref="ApplyBillBottomLine"/>, FUN_140a8b490), and the period text.
/// The queries need feature 0x109 (<see cref="FeatureEnabled"/>).
/// </summary>
public sealed class PaybackManager
{
    /// <summary>The feature the payback needs (CFeatureManager id 0x109).</summary>
    public const int FeatureId = 0x109;
    /// <summary>CContentShutdown::Content id checked in IsEnabled (0x6f, paybackmanagerclient.cpp:290).</summary>
    public const int ShutdownContentId = 0x6f;
    /// <summary>System notice common string id when content shutdown 0x6f blocks payback (0x2f7, paybackmanagerclient.cpp:293).</summary>
    public const int ShutdownNoticeId = 0x2f7;

    public PaybackTable Table = PaybackTable.Empty;
    /// <summary>CFeatureManager::IsFeatureEnabled(0x109).</summary>
    public Func<bool> FeatureEnabled = () => true;
    /// <summary>GameEventManagerCli::IsEnabled(L"FinishPayback"): a FinishPayback event is held.</summary>
    public Func<bool> EventHeld = () => false;
    /// <summary>CContentShutdown::Get(0x6f) (paybackmanagerclient.cpp:290).</summary>
    public Func<bool> ContentShutdown = () => false;
    /// <summary>FUN_141275260(0x2f7, 1, 1) when IsEnabled(notify: true) is blocked by content shutdown 0x6f.</summary>
    public Action<int> NotifyShutdown;
    /// <summary>GetServerTime: unix seconds.</summary>
    public Func<long> ServerNow = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>GetStringByKey.</summary>
    public Func<string, string> Text = key => key;

    /// <summary>m_nLevel and m_nMerat.</summary>
    public int Level { get; private set; }
    public uint Merat { get; private set; }
    readonly List<MeratProduct> products = new();
    /// <summary>The product list, by start date.</summary>
    public IReadOnlyList<MeratProduct> Products => products;

    /// <summary>The status changed while the payback is available (FindPaybackDialog(0x4f93)->OnPaybackChanged(old level, old merat)).</summary>
    public event Action<int, uint> StatusChanged;
    /// <summary>The status came while the payback is not available: CUIService::CloseDialog(0x4f93).</summary>
    public event Action CloseDialog;

    /// <summary>OnPaybackPacket @0x140a8afb0: nothing without feature 0x109; kind 0 keeps the level and merat (the dialog closes when the
    /// payback is not available, else it refreshes); kind 1 replaces and sorts the list by start date.</summary>
    public void OnPacket(PaybackMessage m)
    {
        if (!FeatureEnabled()) return;
        switch (m)
        {
            case PaybackStatus s:
                int oldLevel = Level;
                uint oldMerat = Merat;
                Level = s.Level;
                Merat = s.Merat;
                if (!IsAvailable()) CloseDialog?.Invoke();
                else StatusChanged?.Invoke(oldLevel, oldMerat);
                break;
            case PaybackProducts p:
                products.Clear();
                products.AddRange(p.List.OrderBy(StartDate));          // CompareByStartDate (@0x140a8c0c0); std::sort is not stable, equal starts are not told apart
                break;
        }
    }

    static long StartDate(MeratProduct p) => p.Premium?.StartDate ?? 0;

    /// <summary>CMeratMarketPremiumProduct::IsSelling(0) @0x1406a0da0: no dates at all, or now within start..end.</summary>
    public bool IsSelling(MeratProduct p)
    {
        var d = p.Premium;
        if (d == null || (d.StartDate == 0 && d.EndDate == 0)) return true;
        long now = ServerNow();
        return now >= d.StartDate && now <= d.EndDate;
    }

    /// <summary>IsEnabled @0x140a8be80 (paybackmanagerclient.cpp:284-297): feature 0x109, a held FinishPayback event, and
    /// content shutdown 0x6f clear (notifying 0x2f7 when <paramref name="notify"/> is true).</summary>
    public bool IsEnabled(bool notify = false)
    {
        if (!FeatureEnabled() || !EventHeld()) return false;
        if (ContentShutdown())
        {
            if (notify) NotifyShutdown?.Invoke(ShutdownNoticeId);
            return false;
        }
        return true;
    }

    /// <summary>IsAvailable @0x140a8be20: enabled and the server time inside the payback period.</summary>
    public bool IsAvailable(bool notify = false) => IsEnabled(notify) && Table.InPeriod(ServerNow());

    /// <summary>PaybackManagerClient::FUN_140a8b490 (@0x140a8b490, paybackmanagerclient.cpp:179-225): when payback is available
    /// and a Merat Market buy bill row (<c>ASMeratMarketBuyBillData</c>) buys the first selling payback product with pay type 3
    /// (merat), sets <see cref="Shop.MarketBillParam.Extra"/> to <c>s_payback_bill_bottom_detail_text</c>.</summary>
    public void ApplyBillBottomLine(Ms2.Ui.Shop.MarketBillParam param)
    {
        if (!IsAvailable() || products.Count == 0 || param == null || param.Rows.Count == 0) return;
        if (param.DialogId == Hud.CashShopDialogController.UiId) return;
        var first = FirstSellingProduct();
        if (first?.Premium == null) return;
        int firstId = first.Premium.Id;
        bool meratDialog = param.DialogId == Shop.MeratMarketDialogController.UiId;
        foreach (var row in param.Rows)
        {
            if (row == null || row.PayType != 3) continue;
            // PaybackManagerClient::FUN_140a8b490 (paybackmanagerclient.cpp:197-199): dynamic_cast<ASMeratMarketBuyBillData*>(spBill).
            if (!meratDialog && row.MarketProduct == null && row.Premium == null) continue;
            if (row.SerialId == firstId || row.MarketProduct?.Premium?.Id == firstId || row.Premium?.Id == firstId)
            {
                param.Extra = Text("s_payback_bill_bottom_detail_text") ?? "";
                break;
            }
        }
    }

    /// <summary>The reset window of the month's first minutes (PaybackTable::IsResetWindow).</summary>
    public bool IsResetWindow() => FeatureEnabled() && Table.IsResetWindow(ServerNow());

    /// <summary>GetMenuButton @0x140a8b240: the payback button of the merat market when available.</summary>
    public string MenuButton => IsAvailable() ? "$s_meratmarket_btn_payback" : null;

    /// <summary>GetFirstSellingProduct @0x140a8b360: the first product on sale; null without feature 0x109 or one.</summary>
    public MeratProduct FirstSellingProduct()
    {
        if (!FeatureEnabled()) return null;
        foreach (var p in products) if (IsSelling(p)) return p;
        return null;
    }

    /// <summary>FUN_140a8bf50 @0x140a8bf50: the product is on sale and a product of the list has its id.</summary>
    public bool HasSellingProduct(MeratProduct p)
    {
        if (!FeatureEnabled() || p == null || !IsSelling(p)) return false;
        return products.Any(o => o.Premium?.Id == p.Premium?.Id);
    }

    /// <summary>GetPeriodText @0x140a8ba00: s_payback_dialog_period with the period's first and last day: the month of now, or, when the
    /// start is set and now is in the start's month, from the start's day to the end of the next month, or, in that next month, from the start.</summary>
    public string PeriodText()
    {
        var now = Ms2.Net.MsTime.LocalTm(ServerNow());
        int year = now.Year, month = now.Month, day = 1;
        int endYear = now.Year, endMonth = now.Month, endDay = PaybackTable.DaysInMonth(now.Year, now.Month);
        long startTime = Table.StartTime;
        if (startTime != 0)
        {
            var start = Ms2.Net.MsTime.LocalTm(startTime);
            var end = Ms2.Net.MsTime.LocalTm(PaybackTable.NextMonthStart(startTime));
            if (now.Year == start.Year && now.Month == start.Month)
            {
                day = start.Day;
                endYear = end.Year;
                endMonth = end.Month;
                endDay = PaybackTable.DaysInMonth(end.Year, end.Month);
            }
            else if (now.Year == end.Year && now.Month == end.Month)
            {
                year = start.Year;
                month = start.Month;
                day = start.Day;
            }
        }
        return Ms2.Quest.ClientFormat.Format(Text("s_payback_dialog_period"), year, month, day, endYear, endMonth, endDay);
    }
}
