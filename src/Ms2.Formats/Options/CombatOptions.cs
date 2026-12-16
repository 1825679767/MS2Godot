using System;
using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>
/// Combat quality-of-life options beyond the original client, stored in <c>user://settings.cfg</c> under
/// <c>[combat]</c> (never in <c>GameOption.xml</c> so retail option files stay compatible). Every option defaults to
/// off / original client look.
/// </summary>
public static class CombatOptions
{
    /// <summary>Experimental option key: distinct unusable quickslot visual cues (SP / EP / buff / lock).</summary>
    public const string QuickslotUnusableCuesKey = "quickslot_unusable_cues";

    /// <summary>Experimental option key: cooldown-ready chime and icon pop threshold (0 = off, else seconds).</summary>
    public const string CooldownReadyAlertKey = "cooldown_ready_alert";

    /// <summary>Experimental option key: compact tracker for cooling skills bound on inactive quickslot pages.</summary>
    public const string InactiveBarCooldownsKey = "inactive_bar_cooldowns";

    /// <summary>Selectable cooldown-ready alert thresholds in seconds: 0 = Off (default), else 5..30 s.</summary>
    public static readonly int[] CooldownReadySteps = { 0, 5, 8, 15, 30 };

    /// <summary>Dropdown labels for <see cref="CooldownReadySteps"/> on the Experimental options page.</summary>
    public static readonly string[] CooldownReadyLabels = { "Off", "5s+", "8s+", "15s+", "30s+" };

    public const int MinCooldownReadySeconds = 5;
    public const int MaxCooldownReadySeconds = 30;

    /// <summary>
    /// Parses a <c>[combat] cooldown_ready_alert</c> config value: <c>"off"</c>/<c>"0"</c>/empty -> 0, or an integer
    /// seconds value (optional trailing <c>'s'</c>/<c>'+'</c>) clamped to 5..30. Unknown text returns 0 with
    /// <paramref name="known"/> false.
    /// </summary>
    public static int ParseCooldownReadySeconds(string raw, out bool known)
    {
        if (string.IsNullOrWhiteSpace(raw)) { known = true; return 0; }
        var s = raw.Trim();
        if (s.Equals("off", StringComparison.OrdinalIgnoreCase)
            || s.Equals("none", StringComparison.OrdinalIgnoreCase)
            || s == "0")
        {
            known = true;
            return 0;
        }
        if (s.EndsWith('+')) s = s[..^1].Trim();
        if (s.EndsWith("sec", StringComparison.OrdinalIgnoreCase)) s = s[..^3].Trim();
        else if (s.EndsWith('s') || s.EndsWith('S')) s = s[..^1].Trim();
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
        {
            known = true;
            return n <= 0 ? 0 : Math.Clamp(n, MinCooldownReadySeconds, MaxCooldownReadySeconds);
        }
        known = false;
        return 0;
    }

    /// <summary>Dropdown index (0..4) for a cooldown-ready threshold; positive non-preset values snap to the nearest preset.</summary>
    public static int CooldownReadyToIndex(int seconds)
    {
        if (seconds <= 0) return 0;
        int best = 1, bestDiff = Math.Abs(seconds - CooldownReadySteps[1]);
        for (int i = 2; i < CooldownReadySteps.Length; i++)
        {
            int d = Math.Abs(seconds - CooldownReadySteps[i]);
            if (d < bestDiff) { best = i; bestDiff = d; }
        }
        return best;
    }

    /// <summary>Threshold seconds (0 or 5..30) for a dropdown index; out-of-range returns 0.</summary>
    public static int CooldownReadyFromIndex(int index) =>
        (uint)index < (uint)CooldownReadySteps.Length ? CooldownReadySteps[index] : 0;

    /// <summary>Config string stored for a cooldown-ready threshold (<c>"off"</c> for 0, else <c>"&lt;n&gt;s"</c>).</summary>
    public static string CooldownReadyName(int seconds) =>
        seconds <= 0 ? "off" : Math.Clamp(seconds, MinCooldownReadySeconds, MaxCooldownReadySeconds).ToString(CultureInfo.InvariantCulture) + "s";
}
