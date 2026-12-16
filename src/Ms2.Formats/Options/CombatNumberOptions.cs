using System;
using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>
/// Display format for the upper target HP bar (<c>UIUpperHpBar</c> / <c>GetHpBarValues</c> @0x141b4a150,
/// <c>uiupperhpbar.cpp:61-84</c>). The original client emits ungrouped raw digits (<see cref="Raw"/>);
/// <see cref="CompactPercent"/> is the default-on readability improvement, with an Experimental Combat option to switch
/// to <see cref="CommasPercent"/> or back to <see cref="Raw"/>. Stored in <c>user://settings.cfg</c> under
/// <c>[combat]</c> (never in <c>GameOption.xml</c>).
/// </summary>
public enum BossHpFormat
{
    CompactPercent = 0,
    CommasPercent = 1,
    Raw = 2,
}

/// <summary>
/// Optional floating damage-number formatting (<c>UIDamageText</c>, <c>GetDamageValueText</c> @0x141914660).
/// Defaults to <see cref="Original"/> (exact contiguous digits) so vanilla appearance is unchanged unless opted in
/// under Experimental Combat options (<c>[combat] damage_number_format</c>).
/// </summary>
public enum DamageNumberFormat
{
    Original = 0,
    Grouped = 1,
    Compact = 2,
}

/// <summary>
/// Combat number formatting options and pure formatting helpers shared by the Experimental options page, the upper
/// target HP bar, and floating damage numbers.
/// </summary>
public static class CombatNumberOptions
{
    /// <summary>Dropdown labels for <see cref="BossHpFormat"/> on the Experimental options page (index 0 = default).</summary>
    public static readonly string[] BossHpFormatLabels = { "Compact + %", "Commas + %", "Raw (Original)" };

    /// <summary>Dropdown labels for <see cref="DamageNumberFormat"/> on the Experimental options page (index 0 = default).</summary>
    public static readonly string[] DamageNumberFormatLabels = { "Original", "Grouped (spaced)", "Compact (K/M/B)" };

    /// <summary>Parses a <c>[combat] damage_number_format</c> value. Empty/missing defaults to <see cref="DamageNumberFormat.Original"/>;
    /// unknown text returns default and sets <paramref name="known"/> false.</summary>
    public static DamageNumberFormat ParseDamageNumberFormat(string raw, out bool known)
    {
        if (string.IsNullOrWhiteSpace(raw)) { known = true; return DamageNumberFormat.Original; }
        switch (raw.Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_"))
        {
            case "original" or "raw" or "off" or "0": known = true; return DamageNumberFormat.Original;
            case "grouped" or "commas" or "spaced" or "1": known = true; return DamageNumberFormat.Grouped;
            case "compact" or "short" or "kmb" or "2": known = true; return DamageNumberFormat.Compact;
            default: known = false; return DamageNumberFormat.Original;
        }
    }

    /// <summary>Config value stored for a <see cref="DamageNumberFormat"/>.</summary>
    public static string DamageNumberFormatName(DamageNumberFormat format) => format switch
    {
        DamageNumberFormat.Grouped => "grouped",
        DamageNumberFormat.Compact => "compact",
        _ => "original",
    };

    /// <summary>Converts a dropdown index (0..2) to a <see cref="DamageNumberFormat"/>.</summary>
    public static DamageNumberFormat DamageNumberFormatFromIndex(int index) =>
        (uint)index <= (uint)DamageNumberFormat.Compact ? (DamageNumberFormat)index : DamageNumberFormat.Original;

    /// <summary>
    /// Formats a damage integer into <paramref name="dst"/> (at least 30 chars) with zero heap allocation:
    /// <see cref="DamageNumberFormat.Original"/> writes raw digits; <see cref="DamageNumberFormat.Grouped"/> inserts
    /// <c>','</c> between digit triads; <see cref="DamageNumberFormat.Compact"/> keeps values &lt; 10,000 exact and
    /// compacts 10,000+ to <c>K</c>/<c>M</c>/<c>B</c>/<c>T</c> (e.g. <c>14.8K</c>, <c>450K</c>, <c>1.48M</c>, <c>510B</c>,
    /// <c>5.16T</c>). Returns the character count written.
    /// </summary>
    public static int FormatDamageChars(long value, DamageNumberFormat format, Span<char> dst)
    {
        if (format == DamageNumberFormat.Original)
            return value.TryFormat(dst, out int rawLen, default, CultureInfo.InvariantCulture) ? rawLen : 0;

        int pos = 0;
        ulong v;
        if (value < 0)
        {
            dst[pos++] = '-';
            v = value == long.MinValue ? 9223372036854775808UL : (ulong)(-value);
        }
        else v = (ulong)value;

        if (format == DamageNumberFormat.Grouped)
            return pos + WriteGroupedUnsigned(v, dst[pos..]);

        return pos + WriteCompactDamageUnsigned(v, dst[pos..]);
    }

    static int WriteGroupedUnsigned(ulong v, Span<char> dst)
    {
        Span<char> tmp = stackalloc char[24];
        if (!v.TryFormat(tmp, out int n, default, CultureInfo.InvariantCulture)) return 0;
        if (n <= 3)
        {
            tmp[..n].CopyTo(dst);
            return n;
        }
        int first = n % 3;
        if (first == 0) first = 3;
        int si = 0, di = 0;
        for (int i = 0; i < first; i++) dst[di++] = tmp[si++];
        while (si < n)
        {
            dst[di++] = ',';
            dst[di++] = tmp[si++];
            dst[di++] = tmp[si++];
            dst[di++] = tmp[si++];
        }
        return di;
    }

    static int WriteCompactDamageUnsigned(ulong v, Span<char> dst)
    {
        if (v < 10_000UL)
            return v.TryFormat(dst, out int n, default, CultureInfo.InvariantCulture) ? n : 0;

        ulong divisor;
        char unit;
        if (v >= 1_000_000_000_000UL) { divisor = 1_000_000_000_000UL; unit = 'T'; }
        else if (v >= 1_000_000_000UL) { divisor = 1_000_000_000UL; unit = 'B'; }
        else if (v >= 1_000_000UL) { divisor = 1_000_000UL; unit = 'M'; }
        else { divisor = 1_000UL; unit = 'K'; }

        // Integer-rounded scaled values so there is zero string/double formatting allocation:
        // < 10 of unit (M/B/T): 2 decimals (e.g. 1.48M); 10..99 of unit: 1 decimal (e.g. 14.8K, 14.8M); >= 100: integer (450K, 510B).
        ulong whole = v / divisor;
        if (whole >= 100UL)
        {
            ulong rounded = (v + divisor / 2) / divisor;
            if (rounded >= 1000UL && PromoteUnit(ref divisor, ref unit))
                return WriteCompactScaled2(v, divisor, unit, dst);
            int n = rounded.TryFormat(dst, out int w, default, CultureInfo.InvariantCulture) ? w : 0;
            dst[n++] = unit;
            return n;
        }
        if (whole >= 10UL)
        {
            // 1 decimal place: scaled10 = round(v * 10 / divisor)
            ulong step = divisor / 10UL;
            ulong scaled10 = (v + step / 2) / step;
            if (scaled10 >= 1000UL)
            {
                ulong w100 = (scaled10 + 5) / 10;
                int n = w100.TryFormat(dst, out int w, default, CultureInfo.InvariantCulture) ? w : 0;
                dst[n++] = unit;
                return n;
            }
            int di = (scaled10 / 10UL).TryFormat(dst, out int iw, default, CultureInfo.InvariantCulture) ? iw : 0;
            dst[di++] = '.';
            dst[di++] = (char)('0' + (scaled10 % 10UL));
            dst[di++] = unit;
            return di;
        }
        return WriteCompactScaled2(v, divisor, unit, dst);
    }

    static int WriteCompactScaled2(ulong v, ulong divisor, char unit, Span<char> dst)
    {
        ulong step = divisor / 100UL;
        ulong scaled100 = (v + step / 2) / step;
        if (scaled100 >= 1000UL)
        {
            // e.g. 9.996M rounds to 10.0M (1 decimal)
            ulong scaled10 = (scaled100 + 5) / 10;
            int di0 = (scaled10 / 10UL).TryFormat(dst, out int iw0, default, CultureInfo.InvariantCulture) ? iw0 : 0;
            dst[di0++] = '.';
            dst[di0++] = (char)('0' + (scaled10 % 10UL));
            dst[di0++] = unit;
            return di0;
        }
        int di = (scaled100 / 100UL).TryFormat(dst, out int iw, default, CultureInfo.InvariantCulture) ? iw : 0;
        ulong frac = scaled100 % 100UL;
        dst[di++] = '.';
        dst[di++] = (char)('0' + (frac / 10UL));
        dst[di++] = (char)('0' + (frac % 10UL));
        dst[di++] = unit;
        return di;
    }

    static bool PromoteUnit(ref ulong divisor, ref char unit)
    {
        switch (unit)
        {
            case 'K': divisor = 1_000_000UL; unit = 'M'; return true;
            case 'M': divisor = 1_000_000_000UL; unit = 'B'; return true;
            case 'B': divisor = 1_000_000_000_000UL; unit = 'T'; return true;
            default: return false;
        }
    }

    /// <summary>Parses a <c>[combat] boss_hp_format</c> value. Empty/missing defaults to <see cref="BossHpFormat.CompactPercent"/>;
    /// unknown text returns default and sets <paramref name="known"/> false.</summary>
    public static BossHpFormat ParseBossHpFormat(string raw, out bool known)
    {
        if (string.IsNullOrWhiteSpace(raw)) { known = true; return BossHpFormat.CompactPercent; }
        switch (raw.Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_"))
        {
            case "compact_percent" or "compact" or "0": known = true; return BossHpFormat.CompactPercent;
            case "commas_percent" or "commas" or "grouped" or "1": known = true; return BossHpFormat.CommasPercent;
            case "raw" or "original" or "2": known = true; return BossHpFormat.Raw;
            default: known = false; return BossHpFormat.CompactPercent;
        }
    }

    /// <summary>Config value stored for a <see cref="BossHpFormat"/>.</summary>
    public static string BossHpFormatName(BossHpFormat format) => format switch
    {
        BossHpFormat.CommasPercent => "commas_percent",
        BossHpFormat.Raw => "raw",
        _ => "compact_percent",
    };

    /// <summary>Converts a dropdown index (0..2) to a <see cref="BossHpFormat"/>.</summary>
    public static BossHpFormat BossHpFormatFromIndex(int index) =>
        (uint)index <= (uint)BossHpFormat.Raw ? (BossHpFormat)index : BossHpFormat.CompactPercent;

    /// <summary>
    /// Formats the upper HP bar text for <paramref name="cur"/> out of <paramref name="max"/> under
    /// <paramref name="format"/>. In <see cref="BossHpFormat.Raw"/>, returns exact ungrouped digits matching
    /// <c>GetHpBarValues</c> (@0x141b4a150, <c>uiupperhpbar.cpp:67,79,84</c>). Otherwise formats the value as compact
    /// units (below 1M grouped with thousands separators; 1M+ as M/B/T) or full grouped digits, plus remaining
    /// percentage when <paramref name="showPercent"/> is true and <paramref name="max"/> &gt; 0.
    /// </summary>
    public static string FormatUpperHp(long cur, long max, BossHpFormat format, bool showPercent = true,
        string thousandsSep = ",", string decimalSep = ".")
    {
        if (format == BossHpFormat.Raw)
            return cur.ToString(CultureInfo.InvariantCulture);

        string num = format == BossHpFormat.CommasPercent
            ? GroupDigits(cur, thousandsSep)
            : FormatCompactHp(cur, thousandsSep, decimalSep);

        if (!showPercent || max <= 0)
            return num;

        return num + " (" + FormatHpPercent(cur, max, decimalSep) + ")";
    }

    /// <summary>
    /// Formats a boss HP value in compact units: values under 1,000,000 stay exact with thousands separators
    /// (e.g. <c>800</c>, <c>4,500</c>, <c>999,999</c>); 1,000,000+ use <c>M</c>, <c>B</c>, <c>T</c> with 2 decimals
    /// below 10 of the unit and 1 decimal at 10+, promoting boundary values (<c>999.95M</c> -&gt; <c>1.00B</c>) so the
    /// scaled figure never reaches 1000.
    /// </summary>
    public static string FormatCompactHp(long value, string thousandsSep = ",", string decimalSep = ".")
    {
        if (value == long.MinValue)
            return "-" + FormatCompactHpUnsigned(9223372036854775808UL, thousandsSep, decimalSep);
        if (value < 0)
            return "-" + FormatCompactHpUnsigned((ulong)(-value), thousandsSep, decimalSep);
        return FormatCompactHpUnsigned((ulong)value, thousandsSep, decimalSep);
    }

    static string FormatCompactHpUnsigned(ulong v, string thousandsSep, string decimalSep)
    {
        if (v < 1_000_000UL)
            return GroupUnsigned(v, thousandsSep);

        double scaled;
        char unit;
        if (v >= 1_000_000_000_000UL)
        {
            scaled = v / 1_000_000_000_000.0;
            unit = 'T';
        }
        else if (v >= 1_000_000_000UL)
        {
            scaled = v / 1_000_000_000.0;
            if (Math.Round(scaled, 1, MidpointRounding.AwayFromZero) >= 1000.0)
            {
                scaled = v / 1_000_000_000_000.0;
                unit = 'T';
            }
            else unit = 'B';
        }
        else
        {
            scaled = v / 1_000_000.0;
            if (Math.Round(scaled, 1, MidpointRounding.AwayFromZero) >= 1000.0)
            {
                scaled = v / 1_000_000_000.0;
                unit = 'B';
            }
            else unit = 'M';
        }

        // 2 decimals below 10 of the unit (e.g. "5.16T", "1.25M"); if rounding 9.996 hits 10.00, switch to 1 decimal ("10.0M")
        string fmt;
        if (scaled < 10.0)
        {
            double r2 = Math.Round(scaled, 2, MidpointRounding.AwayFromZero);
            fmt = r2 >= 10.0
                ? Math.Round(scaled, 1, MidpointRounding.AwayFromZero).ToString("0.0", CultureInfo.InvariantCulture)
                : r2.ToString("0.00", CultureInfo.InvariantCulture);
        }
        else
        {
            fmt = Math.Round(scaled, 1, MidpointRounding.AwayFromZero).ToString("0.0", CultureInfo.InvariantCulture);
        }

        if (decimalSep != "." && !string.IsNullOrEmpty(decimalSep))
            fmt = fmt.Replace(".", decimalSep);

        return fmt + unit;
    }

    /// <summary>
    /// Formats remaining HP percentage with raid-safe boundary clamping: 0 when <paramref name="cur"/> &lt;= 0,
    /// 100% when <paramref name="cur"/> &gt;= <paramref name="max"/>, and strictly in [0.1%, 99.9%] while
    /// 0 &lt; <paramref name="cur"/> &lt; <paramref name="max"/> so a living boss never reads 0% and a damaged boss
    /// never reads 100%.
    /// </summary>
    public static string FormatHpPercent(long cur, long max, string decimalSep = ".")
    {
        if (cur <= 0 || max <= 0) return "0%";
        if (cur >= max) return "100%";
        double pct = (double)cur * 100.0 / max;
        double rounded = Math.Round(pct, 1, MidpointRounding.AwayFromZero);
        if (rounded < 0.1) rounded = 0.1;
        else if (rounded > 99.9) rounded = 99.9;
        string s = rounded.ToString("0.0", CultureInfo.InvariantCulture);
        if (decimalSep != "." && !string.IsNullOrEmpty(decimalSep))
            s = s.Replace(".", decimalSep);
        return s + "%";
    }

    static string GroupDigits(long value, string sep)
    {
        if (value == long.MinValue)
            return "-" + GroupUnsigned(9223372036854775808UL, sep);
        if (value < 0)
            return "-" + GroupUnsigned((ulong)(-value), sep);
        return GroupUnsigned((ulong)value, sep);
    }

    static string GroupUnsigned(ulong value, string sep)
    {
        string raw = value.ToString(CultureInfo.InvariantCulture);
        if (raw.Length <= 3 || string.IsNullOrEmpty(sep)) return raw;
        int seps = (raw.Length - 1) / 3;
        return string.Create(raw.Length + seps * sep.Length, (raw, sep), static (dst, state) =>
        {
            var (r, s) = state;
            int first = r.Length % 3;
            if (first == 0) first = 3;
            int si = 0, di = 0;
            for (int i = 0; i < first; i++) dst[di++] = r[si++];
            while (si < r.Length)
            {
                s.AsSpan().CopyTo(dst[di..]);
                di += s.Length;
                dst[di++] = r[si++];
                dst[di++] = r[si++];
                dst[di++] = r[si++];
            }
        });
    }
}
