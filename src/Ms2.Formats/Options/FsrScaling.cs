using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>
/// The game's FSR 1 resolution scaling ([render] fsr, MS2_FSR; our own option, the client has none): the 3D world is drawn
/// below the window size and the engine's FSR 1 upscales it, the 2D layers (HUD, names, damage numbers) stay at window
/// size. A value is a mode, AMD's scale factors (<see cref="Quality"/> 1/1.5, <see cref="Balanced"/> 1/1.7,
/// <see cref="Performance"/> 1/2, <see cref="Ultra"/> 1/3), or a custom scale between <see cref="MinScale"/> and just
/// under 1. Everything here is engine-free so the parse and the sizes are tested without the engine.
/// </summary>
public static class FsrScaling
{
    public const float Off = 1f;
    public const float Quality = 1f / 1.5f;
    public const float Balanced = 1f / 1.7f;
    public const float Performance = 0.5f;
    public const float Ultra = 1f / 3f;

    /// <summary>The engine runs a spatial scale within this of 1 as exactly 1 (no reduction, no FSR).</summary>
    const float NearOne = 1e-4f;

    /// <summary>The smallest scale the setting accepts (the engine itself goes down to 0.1).</summary>
    public const float MinScale = 0.25f;

    /// <summary>AMD's default sharpening, which the engine's FSR sharpness shares (0 sharpest, halves per whole number, up to 2).</summary>
    public const float DefaultSharpness = 0.2f;
    public const float MaxSharpness = 2f;

    /// <summary>The scale a [render] fsr value names: 1 for off (also none, nothing or empty). A value that is no mode and
    /// no scale in [<see cref="MinScale"/>, 1] gives 1 with <paramref name="known"/> false, so the caller says so once.</summary>
    public static float Parse(string value, out bool known)
    {
        known = true;
        var v = value?.Trim().ToLowerInvariant();
        switch (v)
        {
            case null or "" or "off" or "none": return Off;
            case "quality": return Quality;
            case "balanced": return Balanced;
            case "performance": return Performance;
            case "ultra": return Ultra;
        }
        if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s >= MinScale && s <= 1f)
            return s > 1f - NearOne ? Off : s;   // the engine treats a scale this close to 1 as exactly 1
        known = false;
        return Off;
    }

    /// <summary>The sharpness a [render] fsr_sharpness value names, 0..2; an unknown one gives the default with
    /// <paramref name="known"/> false.</summary>
    public static float ParseSharpness(string value, out bool known)
    {
        known = true;
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) return DefaultSharpness;
        if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s >= 0f && s <= MaxSharpness)
            return s;
        known = false;
        return DefaultSharpness;
    }

    /// <summary>The scale reduces the render size, so the engine's FSR runs.</summary>
    public static bool IsOn(float scale) => scale <= 1f - NearOne;

    /// <summary>The value written for a scale: the mode name when it is one, else the number.</summary>
    public static string Name(float scale)
    {
        if (!IsOn(scale)) return "off";
        if (scale == Quality) return "quality";
        if (scale == Balanced) return "balanced";
        if (scale == Performance) return "performance";
        if (scale == Ultra) return "ultra";
        return scale.ToString("0.####", CultureInfo.InvariantCulture);
    }

    /// <summary>The values of the named levels on the Experimental page's dropdown, in its order (the [render] fsr text of each).</summary>
    public static readonly string[] LevelValues = { "off", "quality", "balanced", "performance", "ultra" };

    /// <summary>The dropdown label of each entry of <see cref="LevelValues"/>.</summary>
    public static readonly string[] LevelLabels = { "Off", "Quality", "Balanced", "Performance", "Ultra performance" };

    /// <summary>True when <paramref name="scale"/> is one of the five named levels (off included).</summary>
    public static bool IsNamed(float scale)
    {
        if (!IsOn(scale)) return true;
        return scale == Quality || scale == Balanced || scale == Performance || scale == Ultra;
    }

    /// <summary>The label of the extra dropdown entry a custom scale gets: the render scale as a whole percent. A custom scale
    /// is always below 100 % (FSR is off at full size), so a scale that rounds up to 100 shows as 99.</summary>
    public static string CustomLabel(float scale)
        => "Custom (" + System.Math.Min(99, (int)System.MathF.Round(scale * 100f)).ToString(CultureInfo.InvariantCulture) + "%)";

    /// <summary>The dropdown entries (value text, label) for the scale now in force: the five named levels, and for a custom
    /// scale a sixth entry whose value is the scale's own text (<see cref="Name"/>), so it stays selected and unchanged until a
    /// named level is picked. The value of the entry for <paramref name="scale"/> is <see cref="Name"/>(scale) in every case.</summary>
    public static (string Value, string Label)[] ChoiceRows(float scale)
    {
        bool custom = !IsNamed(scale);
        var rows = new (string, string)[LevelValues.Length + (custom ? 1 : 0)];
        for (int i = 0; i < LevelValues.Length; i++) rows[i] = (LevelValues[i], LevelLabels[i]);
        if (custom) rows[LevelValues.Length] = (Name(scale), CustomLabel(scale));
        return rows;
    }

    /// <summary>The 3D render size for a window size: the window times the scale, cut to whole pixels, at least 1.</summary>
    public static (int Width, int Height) InternalSize(int width, int height, float scale)
        => (System.Math.Max(1, (int)(width * scale)), System.Math.Max(1, (int)(height * scale)));
}
