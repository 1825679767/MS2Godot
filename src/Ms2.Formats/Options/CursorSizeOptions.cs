using System;
using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>
/// Port extension: the cursor size option (Interface tab, beside the system cursor): the game's cursor clip, and the shapes
/// the system cursor option draws from it, at 1x (default, the size before the option), 1.5x or 2x. The clip is scaled about
/// its origin, the point the movie puts at the mouse, so the hotspot scales with the art.
/// </summary>
public static class CursorSizeOptions
{
    public const int DefaultPercent = 100;

    /// <summary>The sizes in percent, as the option lists them.</summary>
    public static readonly int[] Percents = { 100, 150, 200 };
    public static readonly string[] Labels = { "1x (Default)", "1.5x", "2x" };

    /// <summary>A listed size, else the default.</summary>
    public static int Snap(int pct) => Array.IndexOf(Percents, pct) >= 0 ? pct : DefaultPercent;

    /// <summary>The clip's scale: exactly 1 at the default.</summary>
    public static float Factor(int pct) => Snap(pct) == DefaultPercent ? 1f : Snap(pct) / 100f;

    /// <summary>A stored size ("150", "150%", "1.5x" or "2x"): <paramref name="known"/> false, and the default, when it is not
    /// one of the listed sizes. Empty is the default.</summary>
    public static int Parse(string text, out bool known)
    {
        known = true;
        if (string.IsNullOrWhiteSpace(text)) return DefaultPercent;
        var t = text.Trim().ToLowerInvariant();
        int pct = -1;
        if (t.EndsWith('x') && double.TryParse(t[..^1].TrimEnd(), NumberStyles.Float, CultureInfo.InvariantCulture, out double f))
            pct = (int)Math.Round(f * 100);
        else
        {
            if (t.EndsWith('%')) t = t[..^1].TrimEnd();
            if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p)) pct = p;
        }
        if (Array.IndexOf(Percents, pct) >= 0) return pct;
        known = false;
        return DefaultPercent;
    }
}
