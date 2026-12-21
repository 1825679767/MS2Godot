namespace Ms2.Formats.Options;

/// <summary>The hover tooltips of our option rows, by settings key, in the client's tooltip form (gameoption movie,
/// tooltipData text): one sentence of what the row does, then a yellow line with its default and any caveat.</summary>
public static class OptionTooltips
{
    static readonly Dictionary<string, string> Texts = new(StringComparer.Ordinal)
    {
        ["audio_device"] = "Speakers or headphones the game plays on.\n\n<FONT color='#FFD200' >Default: your system's output.</FONT>",
        ["audio_mono"] = "Plays both stereo channels in each ear.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["headphone_spatial_audio"] = "3D sound for headphones: you hear where sounds come from.\n\n<FONT color='#FFD200' >Default: Off. Use it with headphones only.</FONT>",
        ["bg_volume"] = "Volume while the game is in the background.\n\n<FONT color='#FFD200' >Default: 100%. Needs Play Sounds in Background.</FONT>",
        ["combat_volume"] = "Volume of skills, hits and monsters.\n\n<FONT color='#FFD200' >Default: 100%.</FONT>",
        ["other_volume"] = "Volume of other players' skills, hits, voices and instruments.\n\n<FONT color='#FFD200' >Default: 100%.</FONT>",
        ["night_mode"] = "Softens loud hits so voices stay clear at low volume.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
    };

    /// <summary>The tooltip of the row for <paramref name="key"/>, null when it has none.</summary>
    public static string Of(string key) => key != null && Texts.TryGetValue(key, out var t) ? t : null;
}
