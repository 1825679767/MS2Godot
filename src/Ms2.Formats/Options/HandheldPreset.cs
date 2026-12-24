using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>
/// One switch for a handheld PC on battery (ours; the client has nothing like it): 30 FPS, the 3D image drawn smaller and
/// scaled up, no lamp shadows and no ray tracing. While it is on, each [render] key it names has the preset's value in
/// place of the player's own; nothing the player stored is rewritten, so switching it off gives every one of them back. An
/// environment variable or local.cfg still wins, as over any stored value.
/// </summary>
public static class HandheldPreset
{
    public const string Key = "handheld_preset";
    /// <summary>What a row the preset holds says while it is on.</summary>
    public const string LockNote = "Set by the handheld preset.";

    public const int FrameLimit = 30, BgFrameLimit = 15;
    /// <summary>The idle frame cap's minutes when the player chose none (<see cref="IdleFrameCap"/>).</summary>
    public const int IdleMinutes = 5;

    /// <summary>The [render] keys the preset holds.</summary>
    public static readonly string[] Keys =
    {
        "frame_limit", "bg_frame_limit_on", "bg_frame_limit", "fsr", "screen_aa", "view_distance",
        "lamp_shadows", "rt_shadows", "rt_ao", "path_tracing",
    };

    /// <summary>Whether <paramref name="values"/> switches the preset.</summary>
    public static bool In(System.Collections.Generic.IReadOnlyList<System.Collections.Generic.KeyValuePair<string, bool>> values)
    {
        for (int i = 0; i < values.Count; i++) if (values[i].Key == Key) return true;
        return false;
    }

    public static bool Holds(string key) => System.Array.IndexOf(Keys, key) >= 0;

    /// <summary>The text of <paramref name="key"/> as the settings file would have it while the preset is on; null for a key
    /// it leaves alone.</summary>
    /// <param name="shortSide">The screen's shorter side in pixels; only the scale (fsr) asks for it.</param>
    /// <param name="own">The player's stored text: a scale or a frame limit that already saves more than the preset's stays.</param>
    public static string TextOf(string key, int shortSide, string own = null) => key switch
    {
        "frame_limit" when FrameLimiter.ParseForeground(own, out bool known) is > 0 and < FrameLimit && known => own,
        "bg_frame_limit" when FrameLimiter.ParseBackground(own, out bool known) is > 0 and < BgFrameLimit && known => own,
        "fsr" when FsrScaling.Parse(own, out bool known) < ScaleFor(shortSide) && known => own,
        "frame_limit" => FrameLimit.ToString(CultureInfo.InvariantCulture),
        "bg_frame_limit_on" => "true",
        "bg_frame_limit" => BgFrameLimit.ToString(CultureInfo.InvariantCulture),
        "fsr" => FsrScaling.Name(ScaleFor(shortSide)),
        "screen_aa" => "off",
        "view_distance" => ViewDistanceOptions.DefaultPercent.ToString(CultureInfo.InvariantCulture),
        "lamp_shadows" => "0",
        "rt_shadows" or "rt_ao" or "path_tracing" => "false",
        _ => null,
    };

    static float ScaleFor(int shortSide) => shortSide <= 1200 ? FsrScaling.Quality : FsrScaling.Performance;
}
