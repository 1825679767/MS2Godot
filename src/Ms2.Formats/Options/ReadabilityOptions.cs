using System;
using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>
/// Combat readability options beyond the original client (stored in user://settings.cfg under [readability], never in
/// GameOption.xml so retail option files stay compatible). Defaults match the original client exactly.
/// </summary>
public static class ReadabilityOptions
{
    /// <summary>The selectable damage text scale overrides on the Experimental options page: 0 uses the Interface tab's
    /// DamageTextScaleStep (default 100%); 125..200 override it up to 200%.</summary>
    public static readonly int[] DamageTextScaleSteps = { 0, 125, 150, 175, 200 };

    /// <summary>The labels shown for <see cref="DamageTextScaleSteps"/> in the Experimental options dropdown.</summary>
    public static readonly string[] DamageTextScaleLabels = { "Default (Interface)", "125%", "150%", "175%", "200%" };

    /// <summary>Parses a [readability] damage_text_scale / MS2_DAMAGE_TEXT_SCALE value: "default"/"off"/"0" -> 0, or an integer
    /// percentage (optional trailing '%'), clamped to 50..200. Unknown text returns 0 and sets <paramref name="known"/> false.</summary>
    public static int ParseDamageTextScale(string raw, out bool known)
    {
        if (string.IsNullOrWhiteSpace(raw)) { known = true; return 0; }
        var s = raw.Trim();
        if (s.Equals("default", StringComparison.OrdinalIgnoreCase) || s.Equals("off", StringComparison.OrdinalIgnoreCase) || s == "0")
        {
            known = true;
            return 0;
        }
        if (s.EndsWith('%')) s = s[..^1].Trim();
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
        {
            known = true;
            return n <= 0 ? 0 : Math.Clamp(n, GameOption.Interface.MinDamageTextScaleStep, GameOption.Interface.MaxDamageTextScaleStep);
        }
        known = false;
        return 0;
    }

    /// <summary>The dropdown index (0..4) for a stored damage text scale step; a non-preset positive value snaps to the nearest preset.</summary>
    public static int DamageTextScaleToIndex(int step)
    {
        if (step <= 0) return 0;
        int best = 1, bestDiff = Math.Abs(step - DamageTextScaleSteps[1]);
        for (int i = 2; i < DamageTextScaleSteps.Length; i++)
        {
            int d = Math.Abs(step - DamageTextScaleSteps[i]);
            if (d < bestDiff) { best = i; bestDiff = d; }
        }
        return best;
    }

    /// <summary>The damage text scale step (0 or 125..200) for a dropdown index; out-of-range returns 0.</summary>
    public static int DamageTextScaleFromIndex(int index) =>
        (uint)index < (uint)DamageTextScaleSteps.Length ? DamageTextScaleSteps[index] : 0;

    /// <summary>The config text stored for a damage text scale step ("default" for 0, else the integer).</summary>
    public static string DamageTextScaleName(int step) =>
        step <= 0 ? "default" : Math.Clamp(step, GameOption.Interface.MinDamageTextScaleStep, GameOption.Interface.MaxDamageTextScaleStep).ToString(CultureInfo.InvariantCulture);
}
