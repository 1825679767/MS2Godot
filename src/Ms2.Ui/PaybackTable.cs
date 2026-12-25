using System.Globalization;
using System.Xml.Linq;
using Ms2.Net;

namespace Ms2.Ui;

/// <summary>
/// PaybackTable (@0x14071aff0, commonfiles/paybacktable.cpp, Table/PaybackTable.xml): the merat payback share per adventure level
/// (&lt;ms2&gt;/&lt;payback adventure_level payback_percent&gt;, a row failing IsElementAvailable or with level 0 is skipped, the rest sorted
/// by level) and the payback period the client constants PaybackStartDate / PaybackEndDate (yyyymmdd, 0 = unset) give.
/// The client builds the period's times with the host's mktime; here the server zone's local time is used (the one every other
/// CMsTime reading in this client uses), STILL-OPEN as the host's zone is not read.
/// </summary>
public sealed class PaybackTable
{
    public static readonly PaybackTable Empty = new(null, _ => true, 0, 0, 5, false);

    public readonly record struct LevelEntry(uint Level, uint Weight);

    readonly List<LevelEntry> levels = new();
    readonly uint totalWeight;
    readonly long start, end;
    readonly int rewardMinutes;
    readonly bool enabled;

    /// <param name="doc">the table; null without one.</param>
    /// <param name="available">IsElementAvailable.</param>
    /// <param name="startDate">PaybackStartDate (yyyymmdd).</param>
    /// <param name="endDate">PaybackEndDate (yyyymmdd).</param>
    /// <param name="rewardMinutes">PaybackRewardMinutes (default 5): the minutes after the month's midnight the reset window lasts.</param>
    /// <param name="featureEnabled">feature 0x109: without it the table loads nothing (Load's early return) and every query answers false or 0.</param>
    public PaybackTable(XDocument doc, Func<XElement, bool> available, int startDate, int endDate, int rewardMinutes, bool featureEnabled = true)
    {
        enabled = featureEnabled;
        this.rewardMinutes = rewardMinutes;
        if (!enabled) return;
        var root = doc?.Root;
        if (root != null && root.Name == "ms2")
        {
            foreach (var row in root.Elements("payback"))
            {
                if (!available(row)) continue;
                uint level = UInt((string)row.Attribute("adventure_level"));
                uint weight = UInt((string)row.Attribute("payback_percent"));
                if (level == 0) continue;
                levels.Add(new LevelEntry(level, weight));
                totalWeight += weight;
            }
            levels.Sort((a, b) => a.Level.CompareTo(b.Level));
        }
        if (startDate != 0) start = MakeTime(startDate / 10000, startDate / 100 % 100, startDate % 100, 0, 0, 0);
        if (endDate != 0) end = MakeTime(endDate / 10000, endDate / 100 % 100, endDate % 100, 23, 59, 59);
    }

    static uint UInt(string s) => uint.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out uint v) ? v : 0;

    /// <summary>MakeTime: the unix time of a local date and time (the inverse of <see cref="MsTime.LocalTm"/>).</summary>
    public static long MakeTime(int year, int month, int day, int hour, int minute, int second)
    {
        var local = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Utc);
        return new DateTimeOffset(local).ToUnixTimeSeconds() + MsTime.CalcZoneOffset;
    }

    /// <summary>GetNextMonthStart (@0x14086b380, timeutil.cpp:432): the first second of the month after the time's.</summary>
    public static long NextMonthStart(long time)
    {
        var t = MsTime.LocalTm(time);
        int year = t.Year, month = t.Month + 1;
        if (month > 12) { month -= 12; year++; }
        return MakeTime(year, month, 1, 0, 0, 0);
    }

    /// <summary>GetDaysInMonth (@0x14086b4a0, timeutil.cpp:449).</summary>
    public static int DaysInMonth(int year, int month) => month switch
    {
        4 or 6 or 9 or 11 => 30,
        2 => year % 4 == 0 && (year % 100 != 0 || year % 400 == 0) ? 29 : 28,
        _ => 31,
    };

    /// <summary>GetLevels @0x14071b4c0: the levels, sorted.</summary>
    public IReadOnlyList<LevelEntry> Levels => levels;

    /// <summary>GetTotalWeight @0x14071bac0.</summary>
    public uint TotalWeight => totalWeight;

    /// <summary>GetStartTime @0x14071baa0: the period's first second (0 unset).</summary>
    public long StartTime => start;

    /// <summary>IsLocaleEnabled @0x14071bc00 (paybacktable.cpp:112): the China region with feature 0x43 (the red merat,
    /// FUN_14036d650), where the share is paid back in red merat. DEPARTURE: false with the Chinese files too, as the servers they are
    /// played on (<see cref="GameTables.ServerLocale"/>) pay merat.</summary>
    public bool IsLocaleEnabled => false;

    /// <summary>GetLevelPercent @0x14071b4e0: (weight * 100) / total as a float.</summary>
    public float LevelPercent(LevelEntry e) => (float)unchecked(e.Weight * 100) / totalWeight;

    /// <summary>GetPercentUpTo @0x14071b540: the percents of the levels up to the level.</summary>
    public float PercentUpTo(uint level)
    {
        if (!enabled) return 0f;
        float percent = 0f;
        foreach (var e in levels)
        {
            if (e.Level > level) break;
            percent += LevelPercent(e);
        }
        return percent;
    }

    /// <summary>GetWeightedMerat @0x14071bc20: floor(amount * weight / total).</summary>
    public long WeightedMerat(LevelEntry e, long amount) => (long)Math.Floor((double)(amount * e.Weight) / totalWeight);

    /// <summary>GetLevelMerat @0x14071bae0: the last level takes what the others leave of the amount.</summary>
    public long LevelMerat(LevelEntry e, long amount)
    {
        if (levels[^1].Level != e.Level) return WeightedMerat(e, amount);
        long merat = amount;
        foreach (var o in levels)
        {
            if (levels[^1].Level == o.Level) continue;
            merat -= WeightedMerat(o, amount);
        }
        return merat;
    }

    /// <summary>GetMeratUpTo @0x14071b630: the merat of the levels up to the level.</summary>
    public long MeratUpTo(uint level, long amount)
    {
        if (!enabled) return 0;
        long merat = 0;
        foreach (var e in levels)
        {
            if (e.Level > level) continue;
            merat += LevelMerat(e, amount);
        }
        return merat;
    }

    /// <summary>GetMeratTotal @0x14071b730: the merat of every level (0 without levels).</summary>
    public long MeratTotal(long amount) => !enabled || levels.Count == 0 ? 0 : MeratUpTo(levels[^1].Level, amount);

    /// <summary>InPeriod @0x14071b7c0: start &lt;= time &lt; end; false when either is unset.</summary>
    public bool InPeriod(long time) => enabled && start != 0 && end != 0 && start <= time && time < end;

    /// <summary>InMonthPeriod @0x14071b8d0: from the month after the start to the last second of the month after the end's month
    /// (GetNthMonthStart(&amp;t, 0) is GetNextMonthStart(t) - 1, timeutil.cpp:522, of the end's next month start).</summary>
    public bool InMonthPeriod(long time)
    {
        if (!enabled || start == 0 || end == 0) return false;
        long from = NextMonthStart(start);
        long to = NextMonthStart(NextMonthStart(end)) - 1;
        return from <= time && time < to;
    }

    /// <summary>IsPaybackDay @0x14071b860: now is inside the month period and (no time given, or the time is of another month than now).</summary>
    public bool IsPaybackDay(long now, long time)
    {
        if (!InMonthPeriod(now)) return false;
        if (time == 0) return true;
        var a = MsTime.LocalTm(time);
        var b = MsTime.LocalTm(now);
        return a.Year * 100 + a.Month != b.Year * 100 + b.Month;       // IsMonthChanged (timeutil.cpp:361)
    }

    /// <summary>IsResetWindow @0x14071b9c0: the first minutes of a month's first day (PaybackRewardMinutes), while it is not a payback day,
    /// when the server pays out and the dialog is closed.</summary>
    public bool IsResetWindow(long now)
    {
        if (!enabled) return false;
        var t = MsTime.LocalTm(now);
        if (t.Day != 1 || t.Hour != 0) return false;
        if (t.Minute * 60 + t.Second > rewardMinutes * 60) return false;
        return !IsPaybackDay(now, now);
    }
}
