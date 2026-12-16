using System;
using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>
/// Combat feel, readability &amp; quality-of-life options beyond the original client (stored in user://settings.cfg under
/// [combat], never in GameOption.xml so retail option files stay compatible). Every option defaults to today's original look.
/// </summary>
public static class CombatOptions
{
    /// <summary>
    /// Progressive low-HP vignette urgency mode (Experimental -> Combat): Off preserves the original flat MaxAlpha and
    /// 1x pulse speed; Pulse ramps alpha and pulse speed below 15% HP; PulseAudio adds a soft critical-HP audio cue below 15%.
    /// </summary>
    public enum LowHpUrgencyMode
    {
        Off = 0,
        Pulse = 1,
        PulseAudio = 2,
    }

    /// <summary>Dropdown labels for <see cref="LowHpUrgencyMode"/> on the Experimental options page.</summary>
    public static readonly string[] LowHpUrgencyLabels = { "Off", "Pulse", "Pulse + audio" };

    /// <summary>Parses a [combat] low_hp_urgency value; unknown text returns Off and sets <paramref name="known"/> false.</summary>
    public static LowHpUrgencyMode ParseLowHpUrgency(string raw, out bool known)
    {
        if (string.IsNullOrWhiteSpace(raw)) { known = true; return LowHpUrgencyMode.Off; }
        switch (raw.Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_"))
        {
            case "off" or "none" or "0" or "false": known = true; return LowHpUrgencyMode.Off;
            case "pulse" or "visual" or "1": known = true; return LowHpUrgencyMode.Pulse;
            case "pulse_audio" or "pulseaudio" or "audio" or "on" or "true" or "2": known = true; return LowHpUrgencyMode.PulseAudio;
            default: known = false; return LowHpUrgencyMode.Off;
        }
    }

    /// <summary>The config value stored for a <see cref="LowHpUrgencyMode"/>.</summary>
    public static string LowHpUrgencyName(LowHpUrgencyMode mode) => mode switch
    {
        LowHpUrgencyMode.Pulse => "pulse",
        LowHpUrgencyMode.PulseAudio => "pulse_audio",
        _ => "off",
    };

    /// <summary>Converts a dropdown index (0..2) to a <see cref="LowHpUrgencyMode"/>.</summary>
    public static LowHpUrgencyMode LowHpUrgencyFromIndex(int index) =>
        (uint)index <= (uint)LowHpUrgencyMode.PulseAudio ? (LowHpUrgencyMode)index : LowHpUrgencyMode.Off;

    /// <summary>
    /// Boss/monster debuff filter mode on the target HP bar (Experimental -> Combat): Default preserves today's Status tab
    /// setting (DisplayOnlyMyEffectToMonster); All shows all debuffs; MineOnly shows only local player debuffs; MineAndRaid
    /// keeps own debuffs plus shared/raid debuffs (defense shred, damage-taken/resistance debuffs, CC, boss-cast mechanics)
    /// while hiding other players' personal DoTs.
    /// </summary>
    public enum BossDebuffFilterMode
    {
        Default = 0,
        All = 1,
        MineOnly = 2,
        MineAndRaid = 3,
    }

    /// <summary>Dropdown labels for <see cref="BossDebuffFilterMode"/> on the Experimental options page.</summary>
    public static readonly string[] BossDebuffFilterLabels = { "Default (Status)", "All", "Mine only", "Mine + raid" };

    /// <summary>Parses a [combat] boss_debuff_filter value; unknown text returns Default and sets <paramref name="known"/> false.</summary>
    public static BossDebuffFilterMode ParseBossDebuffFilter(string raw, out bool known)
    {
        if (string.IsNullOrWhiteSpace(raw)) { known = true; return BossDebuffFilterMode.Default; }
        switch (raw.Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_"))
        {
            case "default" or "status" or "0": known = true; return BossDebuffFilterMode.Default;
            case "all" or "1": known = true; return BossDebuffFilterMode.All;
            case "mine" or "mine_only" or "mineonly" or "2": known = true; return BossDebuffFilterMode.MineOnly;
            case "raid" or "mine_raid" or "mine_and_raid" or "mineandraid" or "3": known = true; return BossDebuffFilterMode.MineAndRaid;
            default: known = false; return BossDebuffFilterMode.Default;
        }
    }

    /// <summary>The config value stored for a <see cref="BossDebuffFilterMode"/>.</summary>
    public static string BossDebuffFilterName(BossDebuffFilterMode mode) => mode switch
    {
        BossDebuffFilterMode.All => "all",
        BossDebuffFilterMode.MineOnly => "mine",
        BossDebuffFilterMode.MineAndRaid => "raid",
        _ => "default",
    };

    /// <summary>Converts a dropdown index (0..3) to a <see cref="BossDebuffFilterMode"/>.</summary>
    public static BossDebuffFilterMode BossDebuffFilterFromIndex(int index) =>
        (uint)index <= (uint)BossDebuffFilterMode.MineAndRaid ? (BossDebuffFilterMode)index : BossDebuffFilterMode.Default;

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
