using System;

namespace Ms2.Formats.Options;

/// <summary>
/// Combat feel &amp; readability options beyond the original client (stored in user://settings.cfg under [combat], never in
/// GameOption.xml so retail option files stay compatible). Every option defaults to today's original look.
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

    /// <summary>Parses a [combat] low_hp_urgency / MS2_LOW_HP_URGENCY value; unknown text returns Off and sets <paramref name="known"/> false.</summary>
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
}
