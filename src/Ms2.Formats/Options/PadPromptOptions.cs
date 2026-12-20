namespace Ms2.Formats.Options;

/// <summary>Which button art the game pad prompts draw.</summary>
public enum PadPromptStyle
{
    /// <summary>What the client does: the game's own icon sets, picked by the connected pad (an Xbox / XInput / Steam pad draws export_icon_key_xbox_*,
    /// any other pad export_icon_key_dual_*). The default, and the glyph a Kenney style lacks.</summary>
    Original = 0,
    /// <summary>The style of the connected pad (its name, GUID, vendor and product id), Generic for a pad that is not known, Original while no pad is connected. Opt-in.</summary>
    Auto = 1,
    /// <summary>The Kenney Input Prompts "Xbox Series" glyphs (CC0) whatever pad is connected.</summary>
    Xbox = 2,
    /// <summary>The Kenney Input Prompts "PlayStation Series" glyphs (CC0) whatever pad is connected: PS5 Options / Create, PS4 Options / Share on a DualShock 4.</summary>
    PlayStation = 3,
    /// <summary>The Kenney "Nintendo Switch" glyphs (Switch Pro, Joy-Con pair).</summary>
    NintendoSwitch = 4,
    /// <summary>The Kenney "Nintendo Switch 2" glyphs (they differ from the Switch set in ZL and ZR).</summary>
    NintendoSwitch2 = 5,
    /// <summary>The Kenney "Steam Deck" glyphs.</summary>
    SteamDeck = 6,
    /// <summary>The Kenney "Steam Controller" glyphs (the right stick is its right trackpad).</summary>
    SteamController = 7,
    /// <summary>The game's own glyphs of the pad's kind for every button (a pad no style knows has no named buttons to draw), with a combo key's glyphs fitted to the key box.</summary>
    Generic = 8,
}

/// <summary>
/// Configuration helpers for the <c>pad_prompt_style</c> option (<see cref="ExperimentalOptionPage"/>, Interface tab). The client has no such
/// option: it picks its set from the pad it found (MS2InputService::GetPadKindName), and its face buttons are the same position-dot art in both
/// sets, so the other styles draw the Kenney Input Prompts glyphs (A/B/X/Y, cross/circle/square/triangle, ...). Stored as <c>[ui] pad_prompt_style</c>.
/// </summary>
public static class PadPromptOptions
{
    public const string Key = "pad_prompt_style";

    /// <summary>Dropdown labels in index order matching <see cref="PadPromptStyle"/>.</summary>
    public static readonly string[] Labels =
    {
        "Original (the game's own, by pad)",
        "Auto (the connected pad)",
        "Xbox",
        "PlayStation",
        "Nintendo Switch",
        "Nintendo Switch 2",
        "Steam Deck",
        "Steam Controller",
        "Generic",
    };

    public static PadPromptStyle FromIndex(int index) =>
        index >= 0 && index < Labels.Length ? (PadPromptStyle)index : PadPromptStyle.Original;

    public static int ToIndex(PadPromptStyle style) => (int)style;

    public static string Name(PadPromptStyle style) => style switch
    {
        PadPromptStyle.Auto => "auto",
        PadPromptStyle.Xbox => "xbox",
        PadPromptStyle.PlayStation => "playstation",
        PadPromptStyle.NintendoSwitch => "switch",
        PadPromptStyle.NintendoSwitch2 => "switch2",
        PadPromptStyle.SteamDeck => "steamdeck",
        PadPromptStyle.SteamController => "steamcontroller",
        PadPromptStyle.Generic => "generic",
        _ => "original",
    };

    public static PadPromptStyle Parse(string raw, out bool known)
    {
        known = true;
        if (string.IsNullOrWhiteSpace(raw)) return PadPromptStyle.Original;
        switch (raw.Trim().ToLowerInvariant())
        {
            case "original":
            case "default":
            case "0":
                return PadPromptStyle.Original;
            case "auto":
            case "1":
                return PadPromptStyle.Auto;
            case "xbox":
            case "xinput":
            case "2":
                return PadPromptStyle.Xbox;
            case "playstation":
            case "ps":
            case "dualshock":
            case "dual":
            case "3":
                return PadPromptStyle.PlayStation;
            case "switch":
            case "nintendo":
            case "nintendoswitch":
            case "4":
                return PadPromptStyle.NintendoSwitch;
            case "switch2":
            case "nintendoswitch2":
            case "5":
                return PadPromptStyle.NintendoSwitch2;
            case "steamdeck":
            case "deck":
            case "6":
                return PadPromptStyle.SteamDeck;
            case "steamcontroller":
            case "7":
                return PadPromptStyle.SteamController;
            case "generic":
            case "8":
                return PadPromptStyle.Generic;
            default:
                known = false;
                return PadPromptStyle.Original;
        }
    }
}
