using System;
using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>
/// Port extension: the pad's stick dead zone and rumble strength as player options (Interface tab, Gamepad), both stored in
/// percent. The defaults are the values the game used before the options: a 20 % dead zone (PadInput's 0.2) and full
/// rumble (MS2InputService::StartRumbleFor's weak and strong 1.0f, ms2inputservice.cpp:460-481); 0 % rumble is off.
/// </summary>
public static class PadOptions
{
    public const int DeadZoneDefaultPercent = 20, DeadZoneMinPercent = 5, DeadZoneMaxPercent = 50, DeadZoneStepPercent = 5;
    public const int RumbleDefaultPercent = 100, RumbleMinPercent = 0, RumbleMaxPercent = 100, RumbleStepPercent = 10;

    /// <summary>The dead zone before the option: PadInput.DefaultDeadZone.</summary>
    public const float DefaultDeadZone = 0.2f;

    public static int ClampDeadZone(int pct) => Math.Clamp(pct, DeadZoneMinPercent, DeadZoneMaxPercent);
    public static int ClampRumble(int pct) => Math.Clamp(pct, RumbleMinPercent, RumbleMaxPercent);

    /// <summary>The stick radius (0..1) that reads centred: exactly <see cref="DefaultDeadZone"/> at the default.</summary>
    public static float DeadZoneOf(int pct)
    {
        pct = ClampDeadZone(pct);
        return pct == DeadZoneDefaultPercent ? DefaultDeadZone : pct / 100f;
    }

    /// <summary>The motors' magnitude (0..1): exactly 1f at the default, 0 = no rumble.</summary>
    public static float RumbleOf(int pct)
    {
        pct = ClampRumble(pct);
        return pct == RumbleDefaultPercent ? 1f : pct / 100f;
    }

    /// <summary>A stored percent ("30" or "30%"): <paramref name="known"/> false, and <paramref name="def"/>, when it is not a
    /// whole number within <paramref name="min"/>..<paramref name="max"/>. Empty is the default.</summary>
    public static int ParsePercent(string text, int min, int max, int def, out bool known)
    {
        known = true;
        if (string.IsNullOrWhiteSpace(text)) return def;
        var t = text.Trim();
        if (t.EndsWith('%')) t = t[..^1].TrimEnd();
        if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pct) && pct >= min && pct <= max)
            return pct;
        known = false;
        return def;
    }
}
