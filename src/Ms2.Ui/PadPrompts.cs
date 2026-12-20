using System;
using Ms2.Formats.Options;

namespace Ms2.Ui;

/// <summary>
/// The button art a game pad prompt draws. <see cref="PadPromptStyle.Original"/> is the client's: it picks the icon set
/// (export_icon_key_xbox_* or export_icon_key_dual_*) from the pad it found (MS2InputService::GetPadKindName, <see cref="PadKinds.KindName"/>).
/// The two data sets draw their four face buttons as the same position-dot cluster, so a player never sees A/B/X/Y or cross/circle/square/triangle;
/// <see cref="PadPromptStyle.Xbox"/> and <see cref="PadPromptStyle.PlayStation"/> draw the Kenney Input Prompts glyphs (CC0, kenney.nl; "Xbox Series" and
/// "PlayStation Series", game/ui/pad_prompts) instead, through the same text image path: an icon name of the layout <see cref="KenneyXboxLayout"/> or
/// <see cref="KenneyPlayStationLayout"/> is the glyph's file name, and <see cref="KenneyResource"/> is the file it is drawn from. A key the Kenney set has no
/// glyph for keeps the original art (<see cref="Glyph"/>). The style changes only the art: the buttons that are read, the default key rows and the quick slot
/// behaviour follow the pad. The key table names are the Xbox letters in both data sets' order (a / b / x / y), whose button differs per set: the Xbox
/// a / b / x / y are the south / east / west / north buttons, the PlayStation set's b / x / a / y are its Cross / Circle / Square / Triangle
/// (the south / east / west / north buttons, <see cref="GamePadKeys"/>); a Kenney glyph is picked by that button.
/// </summary>
public static class PadPrompts
{
    /// <summary>The icon layout of the Kenney Xbox Series glyphs ("export_icon_key_kxbox_&lt;file name&gt;").</summary>
    public const string KenneyXboxLayout = "kxbox";
    /// <summary>The icon layout of the Kenney PlayStation Series glyphs ("export_icon_key_kps_&lt;file name&gt;").</summary>
    public const string KenneyPlayStationLayout = "kps";
    /// <summary>The pixel size the Kenney glyphs are imported at (a square; the vector's 64 unit canvas scaled, game/ui/pad_prompts/*.svg.import).</summary>
    public const int KenneySize = 36;

    /// <summary>The glyph's transparent margin in the imported texture (the SVG's 8 of 64 units at the import scale, rounded down) and the square drawn inside it.</summary>
    public const int KenneyMargin = 4;

    public const int KenneyDrawn = KenneySize - 2 * KenneyMargin;

    /// <summary>
    /// The size of each Kenney glyph in a combo key ("LT + d-pad"): the two glyphs and the plus must fit the 1:1 key box, which the
    /// client's own glyphs overflow (the second one is clipped). The vertical space is the one that keeps the smaller glyph on the
    /// same centre line as a single one (a single glyph is <see cref="KenneyDrawn"/> tall with a space of -10).
    /// </summary>
    public const int ComboGlyphSize = 18;
    public const int ComboVSpace = -8;

    static readonly System.Text.RegularExpressions.Regex KenneyImg = new(
        "(<Img Src='export_icon_key_k(?:xbox|ps)_[a-z0-9_]+')( vspace='-?[0-9]+')?",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The combine key's html with each Kenney glyph at the combo size, so both fit the key box.</summary>
    public static string FitCombo(string html) =>
        KenneyImg.Replace(html, $"$1 width='{ComboGlyphSize}' height='{ComboGlyphSize}' vspace='{ComboVSpace}'");

    /// <summary>Where the glyph files are (res:// directory of the game project) and the folder per layout.</summary>
    public const string KenneyDir = "res://ui/pad_prompts/";

    /// <summary>
    /// The pad kind the prompts around the screen follow (the HUD slot captions, the guide's device sheet): the pad's own kind with
    /// <see cref="PadPromptStyle.Original"/> and while no pad is connected (<see cref="PadKinds.None"/> stays none, so a keyboard player
    /// keeps the keyboard sheet), else the kind of the chosen set.
    /// </summary>
    public static int Effective(PadPromptStyle style, int padKind)
    {
        if (padKind == PadKinds.None) return PadKinds.None;
        return style switch
        {
            PadPromptStyle.Xbox => PadKinds.XInput,
            PadPromptStyle.PlayStation => PadKinds.Dual,
            _ => padKind,
        };
    }

    /// <summary>The SDL face button (Godot JoyButton 0 south, 1 east, 2 west, 3 north) icon <paramref name="name"/> draws in <paramref name="layout"/>; -1 for a name that is no face button.</summary>
    public static int FaceButtonOfIcon(string layout, string name) => (layout, name) switch
    {
        ("xbox", "a") => 0, ("xbox", "b") => 1, ("xbox", "x") => 2, ("xbox", "y") => 3,
        ("dual", "b") => 0, ("dual", "x") => 1, ("dual", "a") => 2, ("dual", "y") => 3,
        _ => -1,
    };

    /// <summary>
    /// The icon (layout, name) a prompt for the pad key whose key table name is <paramref name="name"/> draws, for a pad of kind <paramref name="padKind"/> in
    /// <paramref name="style"/>: the original style, and a name the Kenney set has no glyph for (<see cref="KenneyGlyph"/> null), keep the data icon of the pad
    /// kind (<see cref="PadKinds.KindName"/>, the name as it is); the Xbox and PlayStation styles give the Kenney layout and the glyph's file name.
    /// Every string is a literal: no allocation.
    /// </summary>
    public static (string Layout, string Name) Glyph(PadPromptStyle style, int padKind, string name)
    {
        string padLayout = PadKinds.KindName(padKind);
        if (style != PadPromptStyle.Xbox && style != PadPromptStyle.PlayStation) return (padLayout, name);
        bool ps = style == PadPromptStyle.PlayStation;
        int button = FaceButtonOfIcon(padLayout, name);
        string glyph = button >= 0 ? KenneyFace(ps, button) : KenneyGlyph(ps, name);
        return glyph == null ? (padLayout, name) : (ps ? KenneyPlayStationLayout : KenneyXboxLayout, glyph);
    }

    /// <summary>The Kenney file name (without ".svg") of the face button <paramref name="button"/> (0 south, 1 east, 2 west, 3 north): A B X Y, or Cross Circle Square Triangle.</summary>
    public static string KenneyFace(bool playStation, int button) => playStation
        ? button switch { 0 => "playstation_button_cross", 1 => "playstation_button_circle", 2 => "playstation_button_square", 3 => "playstation_button_triangle", _ => null }
        : button switch { 0 => "xbox_button_a", 1 => "xbox_button_b", 2 => "xbox_button_x", 3 => "xbox_button_y", _ => null };

    /// <summary>
    /// The Kenney file name (without ".svg") of the pad key named <paramref name="name"/> (a key table name other than a face button): the d-pad, the shoulder
    /// buttons and triggers, the stick presses (fa / fb, the left and right stick buttons), the stick directions, start (Menu / Options) and back (View / Create);
    /// null for a name the set has no glyph for (the eight analog-axis names x1h0..x2v1, which the data lacks too).
    /// </summary>
    public static string KenneyGlyph(bool playStation, string name) => playStation
        ? name switch
        {
            "dup" => "playstation_dpad_up", "ddown" => "playstation_dpad_down", "dleft" => "playstation_dpad_left", "dright" => "playstation_dpad_right",
            "lb" => "playstation_trigger_l1", "rb" => "playstation_trigger_r1", "lt" => "playstation_trigger_l2", "rt" => "playstation_trigger_r2",
            "fa" => "playstation_button_l3", "fb" => "playstation_button_r3",
            "start" => "playstation5_button_options", "back" => "playstation5_button_create",
            "lsup" => "playstation_stick_l_up", "lsdown" => "playstation_stick_l_down", "lsleft" => "playstation_stick_l_left", "lsright" => "playstation_stick_l_right",
            "rsup" => "playstation_stick_r_up", "rsdown" => "playstation_stick_r_down", "rsleft" => "playstation_stick_r_left", "rsright" => "playstation_stick_r_right",
            _ => null,
        }
        : name switch
        {
            "dup" => "xbox_dpad_up", "ddown" => "xbox_dpad_down", "dleft" => "xbox_dpad_left", "dright" => "xbox_dpad_right",
            "lb" => "xbox_lb", "rb" => "xbox_rb", "lt" => "xbox_lt", "rt" => "xbox_rt",
            "fa" => "xbox_ls", "fb" => "xbox_rs",
            "start" => "xbox_button_menu", "back" => "xbox_button_view",
            "lsup" => "xbox_stick_l_up", "lsdown" => "xbox_stick_l_down", "lsleft" => "xbox_stick_l_left", "lsright" => "xbox_stick_l_right",
            "rsup" => "xbox_stick_r_up", "rsdown" => "xbox_stick_r_down", "rsleft" => "xbox_stick_r_left", "rsright" => "xbox_stick_r_right",
            _ => null,
        };

    const string KenneyXboxPrefix = "export_icon_key_" + KenneyXboxLayout + "_";
    const string KenneyPlayStationPrefix = "export_icon_key_" + KenneyPlayStationLayout + "_";

    /// <summary>
    /// The glyph file an exported image name of the Kenney layouts ("export_icon_key_kxbox_xbox_button_a") is drawn from
    /// (<see cref="KenneyDir"/>xbox/xbox_button_a.svg); null for any other name. Not per frame: the asset lookup caches the answer.
    /// </summary>
    public static string KenneyResource(string exportName)
    {
        if (exportName == null) return null;
        if (exportName.StartsWith(KenneyXboxPrefix, StringComparison.Ordinal)) return $"{KenneyDir}xbox/{exportName.AsSpan(KenneyXboxPrefix.Length)}.svg";
        if (exportName.StartsWith(KenneyPlayStationPrefix, StringComparison.Ordinal)) return $"{KenneyDir}playstation/{exportName.AsSpan(KenneyPlayStationPrefix.Length)}.svg";
        return null;
    }
}
