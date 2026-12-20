namespace Ms2.Formats.Options;

/// <summary>Which button art the game pad prompts draw.</summary>
public enum PadPromptStyle
{
    /// <summary>What the client does: the game's own icon sets, picked by the connected pad (an Xbox / XInput / Steam pad draws export_icon_key_xbox_*,
    /// any other pad export_icon_key_dual_*). The default, and the glyph a Kenney style lacks.</summary>
    Original = 0,
    /// <summary>The Kenney Input Prompts "Xbox Series" glyphs (CC0) whatever pad is connected.</summary>
    Xbox = 1,
    /// <summary>The Kenney Input Prompts "PlayStation Series" (PS5) glyphs (CC0) whatever pad is connected.</summary>
    PlayStation = 2,
}

/// <summary>
/// Configuration helpers for the <c>pad_prompt_style</c> option (<see cref="ExperimentalOptionPage"/>, Interface tab). The client has no such
/// option: it picks its set from the pad it found (MS2InputService::GetPadKindName), and its face buttons are the same position-dot art in both
/// sets, so the Xbox and PlayStation styles draw the Kenney Input Prompts glyphs (A/B/X/Y, cross/circle/square/triangle). Stored as <c>[ui] pad_prompt_style</c>.
/// </summary>
public static class PadPromptOptions
{
    public const string Key = "pad_prompt_style";

    /// <summary>Dropdown labels in index order matching <see cref="PadPromptStyle"/>.</summary>
    public static readonly string[] Labels =
    {
        "Original (the game's own, by pad)",
        "Xbox",
        "PlayStation",
    };

    public static PadPromptStyle FromIndex(int index) => index switch
    {
        1 => PadPromptStyle.Xbox,
        2 => PadPromptStyle.PlayStation,
        _ => PadPromptStyle.Original,
    };

    public static int ToIndex(PadPromptStyle style) => (int)style;

    public static string Name(PadPromptStyle style) => style switch
    {
        PadPromptStyle.Xbox => "xbox",
        PadPromptStyle.PlayStation => "playstation",
        _ => "original",
    };

    public static PadPromptStyle Parse(string raw, out bool known)
    {
        if (string.IsNullOrWhiteSpace(raw)) { known = true; return PadPromptStyle.Original; }
        switch (raw.Trim().ToLowerInvariant())
        {
            case "original":
            case "auto":
            case "default":
            case "0":
                known = true;
                return PadPromptStyle.Original;
            case "xbox":
            case "xinput":
            case "1":
                known = true;
                return PadPromptStyle.Xbox;
            case "playstation":
            case "ps":
            case "dualshock":
            case "dual":
            case "2":
                known = true;
                return PadPromptStyle.PlayStation;
            default:
                known = false;
                return PadPromptStyle.Original;
        }
    }
}
