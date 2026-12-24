using System;
using System.Collections.Generic;

namespace Ms2.Ui.Accessibility;

/// <summary>
/// Global UI text size scaling policy (100% to 150%) for accessibility (deliberate improvement over the original client;
/// default is 100%, keeping exact original layout and sizes). Scales AS3 text fields while excluding or clamping compact
/// fixed-box HUD/slot counters so layouts do not clip or break at 150%.
/// </summary>
public static class TextSizePolicy
{
    public const int DefaultPercent = 100, MinPercent = 100, MaxPercent = 150;

    public static readonly int[] Steps = { 100, 110, 125, 140, 150 };

    public static readonly (string Value, string Label)[] Choices =
    {
        ("100", "100% (Default)"),
        ("110", "110%"),
        ("125", "125%"),
        ("140", "140%"),
        ("150", "150%"),
    };

    /// <summary>Fixed-layout micro-fields (slot stack counts, quickslot hotkeys/cooldowns, compact HUD numeric badges,
    /// inventory counts, pagination, narrow dialog title bars) whose boxes sit tightly inside fixed frames and would clip or
    /// overlap if enlarged.</summary>
    static readonly HashSet<string> ExcludedFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "m_salePrice", "m_originalPrice",   // on a buy button
        "m_count", "m_stackCount", "m_quantity", "m_num", "m_itemCount",
        "m_key", "m_hotKey", "m_hotkey", "m_keyText", "m_shortcut",
        "m_cooltime", "m_coolTime", "m_cooldown", "m_time", "m_remainTime",
        "m_slotNum", "m_badge", "m_level", "m_lv", "m_lvText",
        "m_page", "m_pageNum", "m_pageText",
        "m_hp", "m_sp", "m_ep", "m_exp", "m_hpText", "m_spText", "m_epText", "m_expText",
        "m_bagCount", "m_invenCount", "m_slotCount", "m_tabCount",
        "m_meso", "m_merat", "m_price", "m_amount",
        // the bills' sums: auto-sized lines whose box and window are measured at 1x, so a larger text loses its last line, the total
        "m_totalFee", "m_totalFeeText", "m_totalPayback", "m_totalPaybackText",
        "m_title", "title", "m_titleText", "m_windowTitle",
    };

    /// <summary>
    /// Movies whose AS3 layouts place or size geometry tightly around 1.0x unscaled text measurements and would clip or
    /// overlap if text fields were enlarged independently (still receive the readable font swap when enabled):
    /// - uimainplayerinfo: fixed HP/SP hexagon gauge and compact level/nameplate;
    /// - uiexpbar / uiadventurelevelexpbar: thin 12px experience bars at the bottom of the HUD;
    /// - uiminimapdialog: POI labels placed at fixed pixel coordinates on the minimap;
    /// - uiquestguidedialog: right-hand Exploration Goals / Quest Tracker whose rows stack by 1x unscaled textHeight;
    /// - commontooltip: tooltip containers sized by AS3 from 1x unscaled textWidth/textHeight.
    /// </summary>
    static readonly HashSet<string> ExcludedMovies = new(StringComparer.OrdinalIgnoreCase)
    {
        "uimainplayerinfo",
        "uiexpbar",
        "uiadventurelevelexpbar",
        "uiminimapdialog",
        "uiquestguidedialog",
        "commontooltip",
    };

    /// <summary>Wrapped fields (movie, field) that hold one line on a banner: a wrapped second line would fall outside it. The meret
    /// market's row text is the sales period on the home page's banners, and a tall text of several lines on the special tab.</summary>
    static readonly HashSet<(string Movie, string Field)> OneLineFields = new() { ("uimeratmarketdialog", "m_desc") };

    /// <summary>Parses a stored text-size percentage string (e.g. "125" or "125%"), snapped to the nearest supported step
    /// in 100..150 (100 when invalid).</summary>
    public static int ParsePercent(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return DefaultPercent;
        string s = text.Trim().TrimEnd('%').Trim();
        return int.TryParse(s, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int v)
            ? NormalizePercent(v) : DefaultPercent;
    }

    /// <summary>Snaps <paramref name="percent"/> to the nearest step in <see cref="Steps"/>.</summary>
    public static int NormalizePercent(int percent)
    {
        int clamped = Math.Clamp(percent, MinPercent, MaxPercent);
        int best = DefaultPercent, bestDiff = int.MaxValue;
        for (int i = 0; i < Steps.Length; i++)
        {
            int d = Math.Abs(Steps[i] - clamped);
            if (d < bestDiff) { bestDiff = d; best = Steps[i]; }
        }
        return best;
    }

    /// <summary>Normalized choice string ("100".."150") for the Experimental options dropdown.</summary>
    public static string NormalizeChoice(string text) =>
        ParsePercent(text).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>True when <paramref name="fieldName"/> or <paramref name="movieName"/> is excluded from global text enlargement.</summary>
    public static bool IsExcludedField(string fieldName, string movieName = null)
    {
        if (!string.IsNullOrEmpty(movieName) && ExcludedMovies.Contains(movieName)) return true;
        if (!string.IsNullOrEmpty(fieldName) && ExcludedFields.Contains(fieldName)) return true;
        return false;
    }

    /// <summary>
    /// Computes the effective font scale (1.0 .. 1.5) for one AS3 text field given the requested percentage
    /// (<paramref name="percent"/>), its base Flash font size, bounding box, line height ratio, layout flags and names.
    /// Returns 1.0 when <paramref name="percent"/> is 100, when the field/movie is excluded, or when a tight fixed box has no
    /// room without clipping.
    /// </summary>
    public static float ComputeScale(int percent, float baseSize, float boxW, float boxH, float lineHeightRatio,
        bool multiline, bool wordWrap, bool autoSize, bool isInput, string fieldName, string movieName = null, int lineCount = 1)
    {
        if (percent <= DefaultPercent || baseSize <= 0f) return 1f;
        if (IsExcludedField(fieldName, movieName)) return 1f;
        float want = Math.Clamp(percent, MinPercent, MaxPercent) / 100f;
        float ratio = lineHeightRatio > 0.5f ? lineHeightRatio : 1.2f;
        float baseLineH = MathF.Max(1f, baseSize * ratio);
        int lines = Math.Max(1, lineCount);

        // Single-line input boxes: cap vertically so text stays inside the input rect
        if (isInput && !multiline)
        {
            if (boxH <= 0f) return 1f;
            float maxV = MathF.Max(1f, (boxH - 6f) / baseLineH);
            return Math.Clamp(want, 1f, maxV);
        }

        // Fixed single-line non-autoSize fields (buttons, tabs, compact labels): exclude tiny slot/tab boxes and cap by box height
        if (!multiline && !wordWrap && !autoSize)
        {
            if ((boxW > 0f && boxW <= 48f) || (boxH > 0f && boxH <= 22f)) return 1f;
            if (boxH > 0f)
            {
                float maxV = MathF.Max(1f, (boxH - 6f) / baseLineH);
                return Math.Clamp(want, 1f, maxV);
            }
            return want;
        }

        // Compact fixed-size multiline button/badge boxes (e.g. "Close\nESC", "Next\nSpace" buttons in 1080p uitalkcinematic
        // or standard 720p dialogs): keep at 1.0x so wrapped second lines never clip below the fixed button graphic.
        if (multiline && !autoSize && boxW > 0f && boxW <= 260f && boxH > 0f && boxH <= 110f)
            return 1f;

        if (multiline && wordWrap && boxH > 0f && boxH < baseLineH * want * 2f && OneLineFields.Contains((movieName, fieldName)))
            return 1f;

        // Wide wrapped multiline body fields (talk dialog, chat, quest log, notices):
        // always scale to the requested size (AS3 often shrinks a 1-line body box tightly to its unscaled textHeight,
        // e.g. uitalkcinematic typingText at 980x35). Non-multiline single-row wrapped titles still respect vertical box room.
        if (multiline && wordWrap)
            return boxW > 0f && boxW <= 48f ? 1f : want;
        if (!autoSize && boxH > 0f && boxH < baseLineH * 1.8f)
        {
            float maxV = MathF.Max(1f, (boxH - 6f) / baseLineH);
            return Math.Clamp(want, 1f, maxV);
        }
        return want;
    }

    /// <summary>
    /// <paramref name="html"/> with the requested size in its own markup, for a field whose movie places what follows by the text it
    /// measures: the whole in <paramref name="baseSize"/> enlarged, and the sizes it names itself enlarged alike.
    /// </summary>
    public static string Enlarge(string html, int percent, double baseSize)
    {
        if (string.IsNullOrEmpty(html) || percent <= DefaultPercent || baseSize <= 0) return html;
        string Grown(double size) => Math.Round(size * Math.Min(percent, MaxPercent) / 100).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return $"<font size='{Grown(baseSize)}'>" + SizeNamed.Replace(html, m => m.Groups[1].Value + Grown(int.Parse(m.Groups[2].ValueSpan, System.Globalization.CultureInfo.InvariantCulture))) + "</font>";
    }
    static readonly System.Text.RegularExpressions.Regex SizeNamed = new("""(<font\b[^>]*\bsize\s*=\s*["']?\s*)([0-9]{1,4})""",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>When a single-line fixed-box field is enlarged, shrink horizontally if the enlarged text exceeds the box width
    /// so button and header labels never clip past their edges.</summary>
    public static bool ShouldAutoShrink(float effectiveScale, bool multiline, bool wordWrap, bool autoSize, bool isInput, int lineCount = 1) =>
        effectiveScale > 1.001f && !multiline && !wordWrap && !autoSize && !isInput && lineCount <= 1;

    /// <summary>
    /// Maps a script 0-based scroll line in <c>[0 .. scriptMaxScroll]</c> proportionally onto the scaled layout's
    /// <c>[0 .. scaledLastPosition]</c>. Because AS3 computes <c>maxScrollV</c> at 1.0x while the renderer wraps at
    /// <c>TextScale &gt; 1</c>, mapping by proportion lets manual scrolling reach the final lines smoothly without
    /// bottom clipping or stalling short of the end.
    /// </summary>
    public static int MapScrollLine(int scriptLine, int scriptMaxScroll, int scaledLastPosition)
    {
        if (scaledLastPosition <= 0 || scriptLine <= 0) return 0;
        if (scriptMaxScroll <= 0 || scriptLine >= scriptMaxScroll) return scaledLastPosition;
        return Math.Clamp((int)Math.Round((double)scriptLine * scaledLastPosition / scriptMaxScroll), 0, scaledLastPosition);
    }
}
