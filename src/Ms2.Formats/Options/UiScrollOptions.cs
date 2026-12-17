using System;

namespace Ms2.Formats.Options;

/// <summary>
/// Configuration helpers for the <c>ui_scroll_speed</c> experimental option (<see cref="ExperimentalOptionPage"/>)
/// and faster held scrollbar arrow auto-repeat timing.
/// </summary>
public static class UiScrollOptions
{
    public const string Key = "ui_scroll_speed";

    /// <summary>Default lines per mouse wheel notch (retail client ±1).</summary>
    public const int DefaultStep = 1;

    /// <summary>Allowed scroll step sizes in dropdown order.</summary>
    public static readonly int[] Steps = { 1, 2, 3, 5 };

    /// <summary>Dropdown labels in index order matching <see cref="Steps"/>.</summary>
    public static readonly string[] Labels =
    {
        "Classic (1 line)",
        "2 lines",
        "3 lines",
        "5 lines",
    };

    /// <summary>Retail CLIK Button held-arrow initial repeat delay in ms (kept in Classic 1-line mode).</summary>
    public const double RetailScrollbarRepeatDelayMs = 500.0;

    /// <summary>Retail CLIK Button held-arrow repeat interval in ms (kept in Classic 1-line mode).</summary>
    public const double RetailScrollbarRepeatIntervalMs = 200.0;

    /// <summary>Faster held scrollbar arrow initial repeat delay in ms when UI scroll speed is above Classic.</summary>
    public const double ScrollbarRepeatDelayMs = 300.0;

    /// <summary>Faster held scrollbar arrow repeat interval in ms when UI scroll speed is above Classic.</summary>
    public const double ScrollbarRepeatIntervalMs = 60.0;

    public static int FromIndex(int index) =>
        index >= 0 && index < Steps.Length ? Steps[index] : DefaultStep;

    public static int ToIndex(int step) => step switch
    {
        <= 1 => 0,
        2 => 1,
        3 or 4 => 2,
        _ => 3,
    };

    public static int Clamp(int step) => FromIndex(ToIndex(step));

    public static string ConfigText(int step) => Clamp(step).ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static int Parse(string raw, out bool known)
    {
        if (string.IsNullOrWhiteSpace(raw)) { known = true; return DefaultStep; }
        var s = raw.Trim().ToLowerInvariant();
        switch (s)
        {
            case "1":
            case "classic":
            case "default":
                known = true;
                return 1;
            case "2":
                known = true;
                return 2;
            case "3":
                known = true;
                return 3;
            case "5":
                known = true;
                return 5;
            default:
                known = false;
                return DefaultStep;
        }
    }
}
