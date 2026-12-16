using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>
/// One monitor reported by the OS (<c>DisplayServer.GetScreenCount</c> / <c>ScreenGetSize</c>), for the Display monitor
/// selector. Intentional QoL extension over the original client, which always opens on the primary monitor
/// (windowservice.cpp:291-375, ms2renderservice.cpp:699-743).
/// </summary>
public readonly record struct MonitorInfo(int Index, int Width, int Height, bool Primary);

/// <summary>
/// Pure-C# monitor choice helpers for <c>[display] monitor</c> in <c>user://settings.cfg</c>, <see cref="StartupDisplayFile"/>,
/// and <see cref="ExperimentalOptionPage"/>. Default is <see cref="Primary"/> (-1), which keeps the original client's
/// primary-monitor behaviour unchanged.
/// </summary>
public static class MonitorChoice
{
    /// <summary>System primary monitor (the default, matching original behaviour).</summary>
    public const int Primary = -1;

    /// <summary>Parses a config or env value: empty/"primary"/"default"/"-1" -> <see cref="Primary"/>; a non-negative
    /// integer -> that screen index; anything else -> <see cref="Primary"/> with <paramref name="known"/> = false.</summary>
    public static int Parse(string text, out bool known)
    {
        if (string.IsNullOrWhiteSpace(text)) { known = true; return Primary; }
        string s = text.Trim();
        if (s.Equals("primary", StringComparison.OrdinalIgnoreCase) || s.Equals("default", StringComparison.OrdinalIgnoreCase) || s == "-1")
        {
            known = true;
            return Primary;
        }
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 0)
        {
            known = true;
            return n;
        }
        known = false;
        return Primary;
    }

    /// <summary>Canonical config string stored in <c>user://settings.cfg</c> (<c>"primary"</c> or 0-based index).</summary>
    public static string Format(int monitor) => monitor < 0 ? "primary" : monitor.ToString(CultureInfo.InvariantCulture);

    /// <summary>Resolves a configured monitor index against the currently connected screens, falling back to
    /// <paramref name="primaryScreen"/> (clamped to valid range) when set to <see cref="Primary"/> or when a previously
    /// saved monitor is no longer connected.</summary>
    public static int Resolve(int configured, int screenCount, int primaryScreen)
    {
        if (screenCount <= 0) return 0;
        if (configured >= 0 && configured < screenCount) return configured;
        return Math.Clamp(primaryScreen, 0, screenCount - 1);
    }

    /// <summary>Whether Windows fullscreen/full-window may use <c>DisplayNative.SetDisplayMode</c> (which calls
    /// <c>ChangeDisplaySettingsW(NULL, ...)</c> on the primary display). Secondary monitors stay borderless at the
    /// monitor's native mode with viewport content scaling so the primary monitor's mode is never disturbed.</summary>
    public static bool UsesNativeModeChange(int targetScreen, int primaryScreen) => targetScreen == primaryScreen;

    /// <summary>Dropdown rows for the options UI: Primary (Default) first, followed by each connected monitor.</summary>
    public static List<(string Label, int Index)> BuildRows(IReadOnlyList<MonitorInfo> screens)
    {
        var rows = new List<(string, int)> { ("Primary (Default)", Primary) };
        if (screens == null) return rows;
        for (int i = 0; i < screens.Count; i++)
        {
            var m = screens[i];
            string suffix = m.Primary ? ", Primary" : "";
            rows.Add(($"Monitor {m.Index + 1} ({m.Width}x{m.Height}{suffix})", m.Index));
        }
        return rows;
    }
}
