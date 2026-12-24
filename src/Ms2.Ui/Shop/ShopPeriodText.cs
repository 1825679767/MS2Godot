using System;
using System.Linq;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Shop;

/// <summary>
/// CNpcShopProductCli::CheckBuyPeriod (@0x140db70a0, npcshopproductbase.cpp:307-406): whether a product with a sale period
/// can be bought now, and the text that names the period when it cannot. The periods are half-open (IsOutsidePeriod
/// @0x1406ddb40, IsInWindow @0x1406ddad0, npcshopdata.cpp:627-643: start &lt;= now &lt; end) and the days count from
/// 1, Sunday, to 7, Saturday (CMsTime::GetDayOfWeek, mstime.cpp:227: tm_wday + 1), both in the server's zone.
/// <para>Two cases the client gets wrong are not copied: a period with a start and no end counts as open before its start there
/// (IsOutsidePeriod gives false for an end of 0, so its "from ..." text can never show), and all seven days without
/// hours leaves its window empty, never open.</para>
/// </summary>
public static class ShopPeriodText
{
    /// <summary>Whether <paramref name="now"/> (server time, unix seconds) lies in the period: its dates, days and hours.</summary>
    public static bool Allows(ShopBuyPeriod p, long now)
    {
        if (p.Start > 0 && now < p.Start || p.End > 0 && now >= p.End) return false;
        if (!p.HasSchedule) return true;
        var local = MsTime.LocalTm(now);
        if (p.Days.Count > 0 && !p.Days.Contains((int)local.DayOfWeek + 1)) return false;
        if (p.PartTimes.Count == 0) return true;
        int second = (int)local.TimeOfDay.TotalSeconds;
        foreach (var (start, end) in p.PartTimes)
            if (second >= start && second < end) return true;
        return false;
    }

    /// <summary>The text for a time outside the period. <paramref name="common"/> formats a common string by key,
    /// <paramref name="dayName"/> is GetDayOfWeekName, <paramref name="language"/> orders the dates.</summary>
    public static string Refusal(ShopBuyPeriod p, long now, Func<string, object[], string> common, Func<int, string> dayName, int language)
    {
        string text(string key, params object[] args) => common(key, args);
        if (!p.HasSchedule)
        {
            if (p.Start <= now) return text("s_err_invalid_item_cannot_buy_by_period");
            string from = MailTexts.DateString(p.Start, language);
            return p.End == 0 ? text("s_err_cannot_buy_period_from_start", from)
                : text("s_err_cannot_buy_period", from, MailTexts.DateString(p.End, language));
        }
        string date(long time) => HomeSaveSlotDialogController.DateText(MsTime.LocalTm(time), language, "/");
        string dates = p.Start > 0 && p.End > 0 ? text("s_err_cannot_buy_period_fmt_date", date(p.Start), date(p.End))
            : p.Start > 0 ? text("s_err_cannot_buy_period_fmt_date_from_start", date(p.Start))
            : p.End > 0 ? text("s_err_cannot_buy_period_fmt_date_to_end", date(p.End))
            : "";
        string days = string.Join(", ", p.Days.Distinct().Order().Select(dayName));   // m_setDays is a std::set
        if (p.PartTimes.Count == 0)
            return dates.Length > 0 ? text("s_err_cannot_buy_period_day_and_date", days, dates) : text("s_err_cannot_buy_period_day", days);
        string hours = string.Join(", ", p.PartTimes.Select(t => text("s_err_cannot_buy_period_fmt_part_time",
            t.Start / 3600, t.Start / 60 % 60, t.End / 3600, t.End / 60 % 60)));
        return dates.Length > 0 ? text("s_err_cannot_buy_period_day_and_parttime_and_date", days, hours, dates)
            : text("s_err_cannot_buy_period_day_and_parttime", days, hours);
    }
}
