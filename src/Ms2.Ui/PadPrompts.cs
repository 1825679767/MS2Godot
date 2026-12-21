using System;
using Ms2.Formats.Options;

namespace Ms2.Ui;

/// <summary>
/// The button art a game pad prompt draws. <see cref="PadPromptStyle.Original"/> is the client's: it picks the icon set
/// (export_icon_key_xbox_* or export_icon_key_dual_*) from the pad it found (MS2InputService::GetPadKindName, <see cref="PadKinds.KindName"/>).
/// The two data sets draw their four face buttons as the same position-dot cluster, so a player never sees A/B/X/Y or cross/circle/square/triangle; every other
/// style draws Kenney Input Prompts glyphs (CC0, kenney.nl, v1.5A: the Xbox Series, PlayStation Series, Nintendo Switch, Nintendo Switch 2, Steam Deck and Steam Controller
/// sets, game/ui/pad_prompts) instead, through the same text image path: an icon name of a <see cref="KenneyLayouts"/> layout is the glyph's file name, and
/// <see cref="KenneyResource"/> is the file it is drawn from. <see cref="PadPromptStyle.Auto"/> picks the style from the connected pad (<see cref="PadModels"/>). A key the Kenney set has no
/// glyph for keeps the original art (<see cref="Glyph"/>). The style changes only the art: the buttons that are read, the default key rows and the quick slot
/// behaviour follow the pad. The key table names are the Xbox letters in both data sets' order (a / b / x / y), whose button differs per set: the Xbox
/// a / b / x / y are the south / east / west / north buttons, the PlayStation set's b / x / a / y are its Cross / Circle / Square / Triangle
/// (the south / east / west / north buttons, <see cref="GamePadKeys"/>); a Kenney glyph is picked by that button.
/// </summary>
public static class PadPrompts
{
    /// <summary>The icon layouts of the Kenney sets ("export_icon_key_&lt;layout&gt;_&lt;file name&gt;"): Xbox Series, PlayStation Series, Nintendo Switch, the Switch 2 glyphs that differ
    /// from the Switch set (ZL, ZR), Steam Deck, Steam Controller.</summary>
    public const string KenneyXboxLayout = "kxbox", KenneyPlayStationLayout = "kps", KenneySwitchLayout = "ksw", KenneySwitch2Layout = "ksw2",
        KenneySteamDeckLayout = "ksd", KenneySteamControllerLayout = "ksc";

    /// <summary>Every Kenney layout with the folder of <see cref="KenneyDir"/> it is drawn from.</summary>
    public static readonly (string Layout, string Folder)[] KenneyLayouts =
    {
        (KenneyXboxLayout, "xbox"), (KenneyPlayStationLayout, "playstation"), (KenneySwitchLayout, "switch"), (KenneySwitch2Layout, "switch2"),
        (KenneySteamDeckLayout, "steamdeck"), (KenneySteamControllerLayout, "steamcontroller"),
    };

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
        "(<Img Src='export_icon_key_k(?:xbox|ps|sw2|sw|sd|sc)_[a-z0-9_]+')( vspace='-?[0-9]+')?",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The game's own pad glyph tags (<c>export_icon_key_xbox_lt</c>, <c>export_icon_key_dual_dleft</c>): a style that has no Kenney glyph for a button (Generic, the analog-axis names) draws these.</summary>
    static readonly System.Text.RegularExpressions.Regex DataImg = new(
        "<Img Src='export_icon_key_(xbox|dual)_([a-z0-9_]+)'",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    static readonly string KenneyComboSize = $"$1 width='{ComboGlyphSize}' height='{ComboGlyphSize}' vspace='{ComboVSpace}'";

    static readonly System.Text.RegularExpressions.MatchEvaluator DataComboSize = m =>
        $"{m.Value} width='{DataComboWidth(m.Groups[1].Value, m.Groups[2].Value)}' height='{ComboGlyphSize}'";

    /// <summary>The height of the game's own pad glyphs in component_v1 (all of them are this tall; the widths differ, <see cref="DataGlyphWidth"/>).</summary>
    public const int DataGlyphHeight = 30;

    /// <summary>The width of the game's own glyph <c>export_icon_key_&lt;layout&gt;_&lt;name&gt;</c> (component_v1's image rect; the pill glyphs are 49 wide: dual start, select, back2).</summary>
    public static int DataGlyphWidth(string layout, string name) => name switch
    {
        "start" => layout == "dual" ? 49 : 25,
        "select" or "back2" => 49,
        "back" => layout == "dual" ? 49 : 25,
        "lt" or "rt" => 32,
        "lb" or "rb" => layout == "dual" ? 28 : 31,
        "dup" or "ddown" or "dleft" or "dright" => 24,
        "home" => layout == "dual" ? 26 : 25,
        "fa" or "fb" => 27,
        _ when name.StartsWith("ls", StringComparison.Ordinal) || name.StartsWith("rs", StringComparison.Ordinal) => 27,
        _ => 25,
    };

    /// <summary>The width one of the game's glyphs gets in a combo: its own aspect at <see cref="ComboGlyphSize"/> tall (a square size would squash the wide ones).</summary>
    public static int DataComboWidth(string layout, string name) => (DataGlyphWidth(layout, name) * ComboGlyphSize + DataGlyphHeight / 2) / DataGlyphHeight;

    /// <summary>
    /// The combine key's html with each glyph at the combo size, so both fit the key box: a Kenney glyph is a square of <see cref="ComboGlyphSize"/>, one of the game's own glyphs
    /// keeps its aspect at the same height (its vertical space scales with it). Only for a style other than Original, whose combos keep the client's html.
    /// </summary>
    public static string FitCombo(string html) =>
        DataImg.Replace(KenneyImg.Replace(html, KenneyComboSize), DataComboSize);

    /// <summary>Where the glyph files are (res:// directory of the game project) and the folder per layout.</summary>
    public const string KenneyDir = "res://ui/pad_prompts/";

    /// <summary>The style that is drawn: <see cref="PadPromptStyle.Auto"/> becomes the style of the connected pad (<see cref="PadModels.StyleOf"/>: Generic for an unknown pad,
    /// Original while no pad is connected), every other style is its own.</summary>
    public static PadPromptStyle Resolve(PadPromptStyle style, PadModel model) => style == PadPromptStyle.Auto ? PadModels.StyleOf(model) : style;

    /// <summary>
    /// The pad kind the prompts around the screen follow (the HUD slot captions, the guide's device sheet): the pad's own kind with
    /// <see cref="PadPromptStyle.Original"/>, with a style that has no sheet of its own (Switch, Steam, Generic) and while no pad is connected
    /// (<see cref="PadKinds.None"/> stays none, so a keyboard player keeps the keyboard sheet), else the kind of the chosen set.
    /// </summary>
    public static int Effective(PadPromptStyle style, int padKind, PadModel model = PadModel.None)
    {
        if (padKind == PadKinds.None) return PadKinds.None;
        return Resolve(style, model) switch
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
    /// The icon (layout, name) a prompt for the pad key whose key table name is <paramref name="name"/> draws, for a pad of kind <paramref name="padKind"/> and make
    /// <paramref name="model"/> in <paramref name="style"/>: the original style, and a name the style has no glyph for (<see cref="KenneyGlyph"/> null), keep the data icon of the pad
    /// kind (<see cref="PadKinds.KindName"/>, the name as it is); every other style gives its Kenney layout and the glyph's file name. Every string is a literal: no allocation.
    /// </summary>
    public static (string Layout, string Name) Glyph(PadPromptStyle style, int padKind, string name, PadModel model = PadModel.None)
    {
        style = Resolve(style, model);
        string padLayout = PadKinds.KindName(padKind);
        if (style == PadPromptStyle.Original) return (padLayout, name);
        int button = FaceButtonOfIcon(padLayout, name);
        string glyph = button >= 0 ? KenneyFace(style, button) : KenneyGlyph(style, name, model);
        return glyph == null ? (padLayout, name) : (KenneyLayout(style, name, button >= 0), glyph);
    }

    /// <summary>The layout of the glyph <see cref="KenneyGlyph"/> / <see cref="KenneyFace"/> gave for a pad key: the style's own, the Switch 2 ZL / ZR files apart from the Switch ones it shares.</summary>
    public static string KenneyLayout(PadPromptStyle style, string name, bool face) => style switch
    {
        PadPromptStyle.Xbox => KenneyXboxLayout,
        PadPromptStyle.PlayStation => KenneyPlayStationLayout,
        PadPromptStyle.NintendoSwitch => KenneySwitchLayout,
        PadPromptStyle.NintendoSwitch2 => !face && (name == "lt" || name == "rt") ? KenneySwitch2Layout : KenneySwitchLayout,
        PadPromptStyle.SteamDeck => KenneySteamDeckLayout,
        PadPromptStyle.SteamController => KenneySteamControllerLayout,
        _ => null,
    };

    /// <summary>
    /// The Kenney file name (without ".svg") of the face button <paramref name="button"/> (0 south, 1 east, 2 west, 3 north) in <paramref name="style"/>: A B X Y (Xbox, Steam Deck, Steam
    /// Controller), Cross Circle Square Triangle, or on a Nintendo pad B A Y X. The engine hands SDL's gamepad buttons through by position (Godot's JoyButton, drivers/sdl/joypad_sdl.cpp;
    /// SDL's Switch driver swaps to labels only for the NES / N64 / GameCube / Genesis pads), so the button under the thumb at the south is the one a Switch pad labels B.
    /// Null for a style with no face art (Generic) or an Original / Auto one.
    /// </summary>
    public static string KenneyFace(PadPromptStyle style, int button) => style switch
    {
        PadPromptStyle.Xbox => button switch { 0 => "xbox_button_a", 1 => "xbox_button_b", 2 => "xbox_button_x", 3 => "xbox_button_y", _ => null },
        PadPromptStyle.PlayStation => button switch { 0 => "playstation_button_cross", 1 => "playstation_button_circle", 2 => "playstation_button_square", 3 => "playstation_button_triangle", _ => null },
        PadPromptStyle.NintendoSwitch or PadPromptStyle.NintendoSwitch2 => button switch { 0 => "switch_button_b", 1 => "switch_button_a", 2 => "switch_button_y", 3 => "switch_button_x", _ => null },
        PadPromptStyle.SteamDeck => button switch { 0 => "steamdeck_button_a", 1 => "steamdeck_button_b", 2 => "steamdeck_button_x", 3 => "steamdeck_button_y", _ => null },
        PadPromptStyle.SteamController => button switch { 0 => "steam_button_a", 1 => "steam_button_b", 2 => "steam_button_x", 3 => "steam_button_y", _ => null },
        _ => null,
    };

    /// <summary>
    /// The Kenney file name (without ".svg") of the pad key named <paramref name="name"/> (a key table name other than a face button) in <paramref name="style"/>: the d-pad, the shoulder
    /// buttons and triggers, the stick presses (fa / fb, the left and right stick buttons), the stick directions, start (Menu / Options / Plus) and back (View / Create / Share / Minus);
    /// null for a name the set has no glyph for (the eight analog-axis names x1h0..x2v1, which the data lacks too; every button of Generic, which draws the game's own glyphs).
    /// <paramref name="model"/> picks the pad's own Start / Back glyphs: the DualShock 3's Start / Select, the DualShock 4's Options / Share (the DualSense has Options / Create),
    /// the Xbox 360's Start / Back (the newer pads have Menu / View).
    /// </summary>
    public static string KenneyGlyph(PadPromptStyle style, string name, PadModel model = PadModel.None)
    {
        switch (style)
        {
            case PadPromptStyle.Xbox:
                return name switch
                {
                    "dup" => "xbox_dpad_up", "ddown" => "xbox_dpad_down", "dleft" => "xbox_dpad_left", "dright" => "xbox_dpad_right",
                    "lb" => "xbox_lb", "rb" => "xbox_rb", "lt" => "xbox_lt", "rt" => "xbox_rt",
                    "fa" => "xbox_ls", "fb" => "xbox_rs",
                    "start" => model == PadModel.Xbox360 ? "xbox_button_start" : "xbox_button_menu",
                    "back" => model == PadModel.Xbox360 ? "xbox_button_back" : "xbox_button_view",
                    "lsup" => "xbox_stick_l_up", "lsdown" => "xbox_stick_l_down", "lsleft" => "xbox_stick_l_left", "lsright" => "xbox_stick_l_right",
                    "rsup" => "xbox_stick_r_up", "rsdown" => "xbox_stick_r_down", "rsleft" => "xbox_stick_r_left", "rsright" => "xbox_stick_r_right",
                    _ => null,
                };
            case PadPromptStyle.PlayStation:
                return name switch
                {
                    "dup" => "playstation_dpad_up", "ddown" => "playstation_dpad_down", "dleft" => "playstation_dpad_left", "dright" => "playstation_dpad_right",
                    "lb" => "playstation_trigger_l1", "rb" => "playstation_trigger_r1", "lt" => "playstation_trigger_l2", "rt" => "playstation_trigger_r2",
                    "fa" => "playstation_button_l3", "fb" => "playstation_button_r3",
                    "start" => model switch { PadModel.DualShock3 => "playstation3_button_start", PadModel.DualShock4 => "playstation4_button_options", _ => "playstation5_button_options" },
                    "back" => model switch { PadModel.DualShock3 => "playstation3_button_select", PadModel.DualShock4 => "playstation4_button_share", _ => "playstation5_button_create" },
                    "lsup" => "playstation_stick_l_up", "lsdown" => "playstation_stick_l_down", "lsleft" => "playstation_stick_l_left", "lsright" => "playstation_stick_l_right",
                    "rsup" => "playstation_stick_r_up", "rsdown" => "playstation_stick_r_down", "rsleft" => "playstation_stick_r_left", "rsright" => "playstation_stick_r_right",
                    _ => null,
                };
            case PadPromptStyle.NintendoSwitch:
            case PadPromptStyle.NintendoSwitch2:
                return name switch
                {
                    "dup" => "switch_dpad_up", "ddown" => "switch_dpad_down", "dleft" => "switch_dpad_left", "dright" => "switch_dpad_right",
                    "lb" => "switch_button_l", "rb" => "switch_button_r", "lt" => "switch_button_zl", "rt" => "switch_button_zr",
                    "fa" => "switch_stick_l_press", "fb" => "switch_stick_r_press",
                    "start" => "switch_button_plus", "back" => "switch_button_minus",
                    "lsup" => "switch_stick_l_up", "lsdown" => "switch_stick_l_down", "lsleft" => "switch_stick_l_left", "lsright" => "switch_stick_l_right",
                    "rsup" => "switch_stick_r_up", "rsdown" => "switch_stick_r_down", "rsleft" => "switch_stick_r_left", "rsright" => "switch_stick_r_right",
                    _ => null,
                };
            case PadPromptStyle.SteamDeck:
                return name switch
                {
                    "dup" => "steamdeck_dpad_up", "ddown" => "steamdeck_dpad_down", "dleft" => "steamdeck_dpad_left", "dright" => "steamdeck_dpad_right",
                    "lb" => "steamdeck_button_l1", "rb" => "steamdeck_button_r1", "lt" => "steamdeck_button_l2", "rt" => "steamdeck_button_r2",
                    "fa" => "steamdeck_stick_l_press", "fb" => "steamdeck_stick_r_press",
                    "start" => "steamdeck_button_options", "back" => "steamdeck_button_view",
                    "lsup" => "steamdeck_stick_l_up", "lsdown" => "steamdeck_stick_l_down", "lsleft" => "steamdeck_stick_l_left", "lsright" => "steamdeck_stick_l_right",
                    "rsup" => "steamdeck_stick_r_up", "rsdown" => "steamdeck_stick_r_down", "rsleft" => "steamdeck_stick_r_left", "rsright" => "steamdeck_stick_r_right",
                    _ => null,
                };
            case PadPromptStyle.SteamController:
                // one stick: the right one is the right trackpad (steam_pad_*), whose click is the right stick press
                return name switch
                {
                    "dup" => "steam_dpad_up", "ddown" => "steam_dpad_down", "dleft" => "steam_dpad_left", "dright" => "steam_dpad_right",
                    "lb" => "steam_lb", "rb" => "steam_rb", "lt" => "steam_lt", "rt" => "steam_rt",
                    "fa" => "steam_stick_l_press", "fb" => "steam_button_rp",
                    "start" => "steam_button_start_icon", "back" => "steam_button_back_icon",
                    "lsup" => "steam_stick_up", "lsdown" => "steam_stick_down", "lsleft" => "steam_stick_left", "lsright" => "steam_stick_right",
                    "rsup" => "steam_pad_up", "rsdown" => "steam_pad_down", "rsleft" => "steam_pad_left", "rsright" => "steam_pad_right",
                    _ => null,
                };
            default:
                return null;
        }
    }

    /// <summary>
    /// The colour a Kenney glyph is drawn in next to text of colour (<paramref name="r"/>, <paramref name="g"/>, <paramref name="b"/>)
    /// (our addition; the SVGs are white, drawn through a modulate, not a copy per colour): the text's own colour when it is not a
    /// light one, so a glyph on a light button (the talk window's yellow Next, the grey Close) takes the label's tone as the client's
    /// own pad icons do there; white, the file's own colour, beside a light label (on a dark background). False = draw white.
    /// The labels the movies give (uitalkcinematic, uipopupnpctalkdialog buttons): #303030 up, #000000 down and #909090 (luma 0.565)
    /// disabled, all on the light ground; the light labels a glyph sits beside on a dark ground start at #aaaaaa (luma 0.667,
    /// uidynamicaction) and run to white and #bdff64. <see cref="DarkTextLuma"/> lies between the two, so a disabled button's grey
    /// glyph stays as grey as its label instead of turning white again.
    /// </summary>
    public static bool GlyphFollowsText(float r, float g, float b) => 0.2126f * r + 0.7152f * g + 0.0722f * b < DarkTextLuma;

    /// <summary>The text luma (sRGB values, linear weights) under which a Kenney glyph follows the text's colour (<see cref="GlyphFollowsText"/>).</summary>
    public const float DarkTextLuma = 0.6f;

    /// <summary>The glyph file an exported image name of the Kenney layouts ("export_icon_key_kxbox_xbox_button_a") is drawn from
    /// (<see cref="KenneyDir"/>xbox/xbox_button_a.svg); null for any other name. Not per frame: the asset lookup caches the answer.</summary>
    public static string KenneyResource(string exportName)
        => KenneySplit(exportName, out string folder, out int stem) ? $"{KenneyDir}{folder}/{exportName.AsSpan(stem)}.svg" : null;

    /// <summary>True when <see cref="KenneyResource"/> names a file for <paramref name="exportName"/>, without making the path.</summary>
    public static bool IsKenney(string exportName) => KenneySplit(exportName, out _, out _);

    /// <summary>The folder of the colour parts of the Kenney glyphs (<see cref="KenneyAccentResource"/>).</summary>
    public const string KenneyAccentDir = KenneyDir + "accent/";

    /// <summary>
    /// The colour part of a Kenney glyph, drawn over the glyph in its own colour when the glyph takes a dark label's colour
    /// (<see cref="GlyphFollowsText"/>): a d-pad glyph's pressed arm is red (#E73246), the one non-white fill of the set, which the
    /// dark modulate would turn into the body's near-black. <see cref="KenneyAccentDir"/>&lt;folder&gt;/&lt;glyph&gt;.svg holds that
    /// path alone on the same 64 unit canvas, imported at the same size. Null for a glyph that is all white or any other name.
    /// </summary>
    public static string KenneyAccentResource(string exportName)
        => KenneySplit(exportName, out string folder, out int stem) && exportName.AsSpan(stem).Contains("_dpad_", StringComparison.Ordinal)
            ? $"{KenneyAccentDir}{folder}/{exportName.AsSpan(stem)}.svg" : null;

    // a Kenney layout's export name: its folder and where the glyph's file name starts
    static bool KenneySplit(string exportName, out string folder, out int stem)
    {
        const string prefix = "export_icon_key_";
        folder = null; stem = 0;
        if (exportName == null || !exportName.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var rest = exportName.AsSpan(prefix.Length);
        foreach (var (layout, f) in KenneyLayouts)
            if (rest.Length > layout.Length + 1 && rest[layout.Length] == '_' && rest.StartsWith(layout.AsSpan(), StringComparison.Ordinal))
            {
                folder = f; stem = prefix.Length + layout.Length + 1;
                return true;
            }
        return false;
    }
}
