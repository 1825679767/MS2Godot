namespace Ms2.Formats.Options;

/// <summary>
/// View distance scaling options for effects (<see cref="World.EffectSkipTable"/>), player/NPC world overlays
/// (name tags, HP bars) and sun shadow range. Default 100% matches the original client bit-for-bit; 0 represents
/// Max (Unlimited) where effect and overlay distance culling are disabled and shadow distance is extended.
/// </summary>
public static class ViewDistanceOptions
{
    public const int DefaultPercent = 100, UnlimitedPercent = 0, MinFinitePercent = 100, MaxFinitePercent = 500;
    public const float MaxShadowScale = 2.5f;

    public static readonly string[] Labels = { "Default (100%)", "150%", "200%", "300%", "Max (Unlimited)" };
    public static readonly int[] Values = { 100, 150, 200, 300, UnlimitedPercent };

    /// <summary>Clamps a view distance percent: 0 (Unlimited) stays 0; positive values clamp to 100..500.</summary>
    public static int Clamp(int percent) => percent <= 0 ? UnlimitedPercent : Math.Clamp(percent, MinFinitePercent, MaxFinitePercent);

    /// <summary>Parses a view distance value from config/env text ("default", "100", "200%", "max", "unlimited", "0").</summary>
    public static int Parse(string text, out bool known)
    {
        known = true;
        if (string.IsNullOrWhiteSpace(text)) return DefaultPercent;
        var s = text.Trim().TrimEnd('%').Trim();
        if (s.Equals("default", StringComparison.OrdinalIgnoreCase)) return DefaultPercent;
        if (s.Equals("max", StringComparison.OrdinalIgnoreCase) || s.Equals("unlimited", StringComparison.OrdinalIgnoreCase) || s == "0")
            return UnlimitedPercent;
        if (int.TryParse(s, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int pct)
            && pct >= MinFinitePercent && pct <= MaxFinitePercent)
            return pct;
        known = false;
        return DefaultPercent;
    }

    /// <summary>Scale passed to <see cref="World.EffectSkipTable.DistanceScale"/>: 1 at 100%, 0 at Unlimited (never skip).</summary>
    public static float EffectDistanceScale(int percent)
    {
        int p = Clamp(percent);
        return p == UnlimitedPercent ? 0f : p / 100f;
    }

    /// <summary>Scales an overlay culling distance (name tag, HP bar, banner): unchanged at 100%, PositiveInfinity at Unlimited.</summary>
    public static float ScaleOverlayDistance(float baseDistance, int percent)
    {
        int p = Clamp(percent);
        if (p == DefaultPercent) return baseDistance;
        if (p == UnlimitedPercent) return float.PositiveInfinity;
        return baseDistance * (p / 100f);
    }

    /// <summary>Scales directional sun shadow max distance: unchanged at 100%, capped at <see cref="MaxShadowScale"/>x at Max.</summary>
    public static float ScaleShadowDistance(float baseDistance, int percent)
    {
        int p = Clamp(percent);
        if (p == DefaultPercent) return baseDistance;
        float factor = p == UnlimitedPercent ? MaxShadowScale : MathF.Min(p / 100f, MaxShadowScale);
        return baseDistance * factor;
    }

    /// <summary>UIHudEntity name-tag alpha at distance <paramref name="d"/> with view distance scaling. At 100% (default),
    /// matches the client's 700..1500 fade to 40% bit-for-bit; at Unlimited stays 1.0.</summary>
    public static float NameTagAlpha(float d, float baseOpaque, float baseHide, int percent)
    {
        int p = Clamp(percent);
        if (p == UnlimitedPercent) return 1f;
        if (p == DefaultPercent)
            return d <= baseOpaque ? 1f : Math.Clamp(((baseHide - d) * 0.05f + 40f) / 100f, 0f, 1f);
        float s = p / 100f;
        float opaque = baseOpaque * s, hide = baseHide * s;
        if (d <= opaque) return 1f;
        float span = hide - opaque;
        return span <= 0f ? 0.4f : Math.Clamp(1f - 0.6f * ((d - opaque) / span), 0.4f, 1f);
    }
}
