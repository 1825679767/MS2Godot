namespace Ms2.Formats.Options;

/// <summary>
/// Frame rate cap and background throttling rules (MS2Godot improvement over the client's hidden COptimizer::SetFrameLimit,
/// optimizer.cpp:359-371, and WM_ACTIVATEAPP audio mute, windowservice.cpp:801-831). Default values keep today's behaviour:
/// foreground cap off (0), background cap off (rate 30 when enabled), and background forced mute off.
/// </summary>
public static class FrameLimiter
{
    /// <summary>Foreground frame rate dropdown presets in FPS; 0 means unlimited (Off).</summary>
    public static readonly int[] Presets = { 0, 30, 60, 120, 144, 165, 240 };

    /// <summary>Dropdown index for a custom foreground frame limit.</summary>
    public const int CustomPresetIndex = 7;

    /// <summary>Dropdown labels for the foreground frame limit control, matching <see cref="Presets"/> plus Custom.</summary>
    public static readonly string[] PresetLabels = { "Off", "30 FPS", "60 FPS", "120 FPS", "144 FPS", "165 FPS", "240 FPS", "Custom" };

    /// <summary>Background frame rate dropdown presets in FPS.</summary>
    public static readonly int[] BgPresets = { 10, 15, 20, 30, 60 };

    /// <summary>Dropdown labels for the background frame limit control, matching <see cref="BgPresets"/>.</summary>
    public static readonly string[] BgPresetLabels = { "10 FPS", "15 FPS", "20 FPS", "30 FPS", "60 FPS" };

    /// <summary>Default background cap rate when background limiting is turned on.</summary>
    public const int DefaultBgFps = 30;

    /// <summary>Optional background audio volume percentage (0..100; 100 = unchanged when unfocused).</summary>
    public const int MinBgVolume = 0, MaxBgVolume = 100, DefaultBgVolume = 100;

    /// <summary>Safe bounds for a custom foreground or background FPS cap.</summary>
    public const int MinFps = 10, MaxFps = 1000;

    /// <summary>Clamps a background volume percentage to 0..100.</summary>
    public static int ClampBackgroundVolume(int percent) => Math.Clamp(percent, MinBgVolume, MaxBgVolume);

    /// <summary>Parses a background volume percentage from config/env text ("25", "25%", "100").</summary>
    public static int ParseBackgroundVolume(string text, out bool known)
    {
        known = true;
        if (string.IsNullOrWhiteSpace(text)) return DefaultBgVolume;
        var s = text.Trim().TrimEnd('%').Trim();
        if (int.TryParse(s, out int pct) && pct >= MinBgVolume && pct <= MaxBgVolume) return pct;
        known = false;
        return DefaultBgVolume;
    }

    /// <summary>Normalizes a foreground FPS setting: 0 (Off) when non-positive, else clamped to <see cref="MinFps"/>..<see cref="MaxFps"/>.</summary>
    public static int ClampForeground(int fps) => fps <= 0 ? 0 : Math.Clamp(fps, MinFps, MaxFps);

    /// <summary>Normalizes a background FPS setting: <see cref="DefaultBgFps"/> when non-positive, else clamped to <see cref="MinFps"/>..<see cref="MaxFps"/>.</summary>
    public static int ClampBackground(int fps) => fps <= 0 ? DefaultBgFps : Math.Clamp(fps, MinFps, MaxFps);

    /// <summary>Parses a foreground frame limit from config/env text ("off", "none", "0", or an integer FPS).</summary>
    public static int ParseForeground(string text, out bool known)
    {
        known = true;
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var s = text.Trim();
        if (s.Equals("off", StringComparison.OrdinalIgnoreCase) || s.Equals("none", StringComparison.OrdinalIgnoreCase) || s == "0")
            return 0;
        if (int.TryParse(s, out int fps))
            return fps <= 0 ? 0 : Math.Clamp(fps, MinFps, MaxFps);
        known = false;
        return 0;
    }

    /// <summary>Parses a background frame limit from config/env text (an integer FPS, or <see cref="DefaultBgFps"/> when empty).</summary>
    public static int ParseBackground(string text, out bool known)
    {
        known = true;
        if (string.IsNullOrWhiteSpace(text)) return DefaultBgFps;
        var s = text.Trim();
        if (int.TryParse(s, out int fps) && fps > 0)
            return Math.Clamp(fps, MinFps, MaxFps);
        known = false;
        return DefaultBgFps;
    }

    /// <summary>The foreground dropdown index for <paramref name="fps"/>: 0..6 for a preset, <see cref="CustomPresetIndex"/> otherwise.</summary>
    public static int PresetIndexOf(int fps)
    {
        int clamped = ClampForeground(fps);
        for (int i = 0; i < Presets.Length; i++)
            if (Presets[i] == clamped) return i;
        return CustomPresetIndex;
    }

    /// <summary>The foreground FPS for a dropdown <paramref name="index"/> and custom text input <paramref name="customText"/>.</summary>
    public static int ForegroundFromControls(int index, string customText, int fallbackCustom = 60)
    {
        if (index >= 0 && index < Presets.Length) return Presets[index];
        int parsed = ParseForeground(customText, out bool known);
        if (known && parsed > 0) return parsed;
        return ClampForeground(fallbackCustom > 0 ? fallbackCustom : 60);
    }

    /// <summary>The background dropdown index for <paramref name="fps"/> (nearest preset, defaulting to 30 FPS).</summary>
    public static int BgPresetIndexOf(int fps)
    {
        int clamped = ClampBackground(fps);
        int best = 3; // 30 FPS
        int bestDiff = int.MaxValue;
        for (int i = 0; i < BgPresets.Length; i++)
        {
            int diff = Math.Abs(BgPresets[i] - clamped);
            if (diff < bestDiff) { bestDiff = diff; best = i; }
        }
        return best;
    }

    /// <summary>The background FPS for a dropdown <paramref name="index"/>.</summary>
    public static int BgFromIndex(int index) =>
        (uint)index < (uint)BgPresets.Length ? BgPresets[index] : DefaultBgFps;

    /// <summary>
    /// The Engine.MaxFps value in force now. A perf benchmark cap (<paramref name="perfOverride"/>) always wins so perf runs
    /// stay reproducible. While unfocused or minimized with background limiting on, returns the background cap (never higher
    /// than a set foreground cap). Otherwise returns the foreground cap (0 = unlimited).
    /// </summary>
    public static int EffectiveMaxFps(int foregroundFps, bool bgCapEnabled, int bgFps, bool focused, bool minimized, int? perfOverride = null)
    {
        if (perfOverride is int perf) return Math.Max(0, perf);
        int fg = ClampForeground(foregroundFps);
        if ((!focused || minimized) && bgCapEnabled)
        {
            int bg = ClampBackground(bgFps);
            return fg > 0 ? Math.Min(fg, bg) : bg;
        }
        return fg;
    }

    /// <summary>
    /// Whether background state should mute audio: true only when unfocused or minimized and either the Experimental
    /// <paramref name="bgMute"/> switch is on or the client's Sound option has PlayAll off.
    /// </summary>
    public static bool ShouldMuteInBackground(bool bgMute, GameOption.Sound soundOption, bool focused, bool minimized)
    {
        if (focused && !minimized) return false;
        return bgMute || soundOption is { PlayAll: false };
    }
}
