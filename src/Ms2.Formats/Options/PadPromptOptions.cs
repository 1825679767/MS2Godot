namespace Ms2.Formats.Options;

/// <summary>Which button art the game pad prompts draw.</summary>
public enum PadPromptStyle
{
    /// <summary>What the client does: the set follows the connected pad (an Xbox / XInput / Steam pad draws the Xbox set, any other pad the PlayStation set).</summary>
    Auto = 0,
    /// <summary>The Xbox set (export_icon_key_xbox_*) whatever pad is connected.</summary>
    Xbox = 1,
    /// <summary>The PlayStation set (export_icon_key_dual_*) whatever pad is connected.</summary>
    PlayStation = 2,
}

/// <summary>
/// Configuration helpers for the <c>pad_prompt_style</c> option (<see cref="ExperimentalOptionPage"/>, Interface tab). The client has no such
/// option: it picks the set from the pad it found (MS2InputService::GetPadKindName). Stored as <c>[ui] pad_prompt_style</c>.
/// </summary>
public static class PadPromptOptions
{
    public const string Key = "pad_prompt_style";

    /// <summary>Dropdown labels in index order matching <see cref="PadPromptStyle"/>.</summary>
    public static readonly string[] Labels =
    {
        "Auto (from the pad)",
        "Xbox",
        "PlayStation",
    };

    public static PadPromptStyle FromIndex(int index) => index switch
    {
        1 => PadPromptStyle.Xbox,
        2 => PadPromptStyle.PlayStation,
        _ => PadPromptStyle.Auto,
    };

    public static int ToIndex(PadPromptStyle style) => (int)style;

    public static string Name(PadPromptStyle style) => style switch
    {
        PadPromptStyle.Xbox => "xbox",
        PadPromptStyle.PlayStation => "playstation",
        _ => "auto",
    };

    public static PadPromptStyle Parse(string raw, out bool known)
    {
        if (string.IsNullOrWhiteSpace(raw)) { known = true; return PadPromptStyle.Auto; }
        switch (raw.Trim().ToLowerInvariant())
        {
            case "auto":
            case "default":
            case "0":
                known = true;
                return PadPromptStyle.Auto;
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
                return PadPromptStyle.Auto;
        }
    }
}
