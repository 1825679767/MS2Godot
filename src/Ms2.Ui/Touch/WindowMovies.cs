using System;
using System.Collections.Generic;

namespace Ms2.Ui.Touch;

/// <summary>What a movie is on a touch screen.</summary>
public enum WindowKind
{
    /// <summary>No window: it keeps the client's place and size.</summary>
    None,
    /// <summary>A window: on a phone in the middle, the screen behind it dark.</summary>
    Window,
    /// <summary>A panel beside what it works on, the character in the beauty shop for one: larger at its own edge, nothing dark.</summary>
    Side,
    /// <summary>A screen the game itself lays over the whole display, an npc's talk: it keeps covering it, its parts are larger.</summary>
    Screen,
}

/// <summary>Port extension, not in the client: which movies are windows a touch screen draws larger, and which are pieces of the
/// HUD, tips and scenes that keep their place.</summary>
public static class WindowMovies
{
    /// <summary>In a windows' layer, but part of the HUD or drawn over the field: gauges, timers, damage lists, key help, the frame
    /// a photo of the field is taken through.</summary>
    static readonly HashSet<string> Never = new(StringComparer.OrdinalIgnoreCase)
    {
        "uinpcduelhpbardialog", "uipartydpsdialog", "uiindividualdpsdialog", "uitimerdialog", "uitimergaugedialog", "uitriggertimerdialog",
        "uismartrecommendnotifydialog", "uipvpobserverdialog", "uicameramodehelpdialog", "uiconstructhelpdialog", "uiugccameradialog",
    };

    /// <summary>Windows by use that the client loads in the HUD's layers, as no dialog or as a standing one.</summary>
    static readonly HashSet<string> Always = new(StringComparer.OrdinalIgnoreCase)
    {
        "uimessagebox", "uisystemmenudialog", "uirevivaldialog", "uismartrecommendbillingdialog", "uipvpguildteamresultdialog",
        "uipvprankduelresultdialog", "uibluemarblegamedialog", "uicardreversegamedialog", "uibanneradvertisingdialog",
        "uiwritemusicdialog",
    };

    /// <summary>Panels beside the character, the house or the player they are about, and small ones with buttons used during play: an
    /// event's notice, automatic fishing, the concert's and the spectators' strips, the quiz host's.</summary>
    static readonly HashSet<string> Sides = new(StringComparer.OrdinalIgnoreCase)
    {
        "uibeautyshopdialog", "uibeautyshopstyledialog", "uiitemcoloringdialog", "uiitemeditdialog", "uiblueprintmarketdialog",
        "uiugccubepalettedialog", "uihomeresizedialog", "uiugchousingpointdialog", "uiugccubenoticedialog", "uigamemakermaindialog",
        "uitokenpocketdialog", "uimanufacturestatus", "uiobservedialog", "uisurvivalobserverdialog",
        "uiglobalportaldialog", "uisystemshopdialog", "uimusicconcertdialog", "uiwatchagamedialog", "uiquizhostdialog",
    };

    /// <summary>Screens laid over the whole display that a finger answers.</summary>
    static readonly HashSet<string> Screens = new(StringComparer.OrdinalIgnoreCase) { "uitalkcinematic" };

    /// <summary>Windows laid out over the whole stage, with bars or parts at its edges, and the stage they need in units: a box round
    /// all they show is the screen itself, so their stage is made smaller instead.</summary>
    static readonly Dictionary<string, (float Long, float Short)> Stages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["uialliancequestdialog"] = (1780f, 980f),
        ["uisurvivalgameresultdialog"] = (WindowFit.FullLong, WindowFit.FullShort),
    };

    /// <summary>Whether <paramref name="movie"/> is laid out over its whole stage and lays itself out again on a smaller one.</summary>
    public static bool OnWholeStage(string movie) => movie != null && Stages.ContainsKey(movie);

    /// <summary>The scale of a window that covers the screen, 0 for the PC's. Only those laid out over their stage get larger, as far
    /// as their parts have room: another one covers it with a picture of a fixed size, and a smaller stage would cut that off.</summary>
    /// <param name="side">The wider of the safe edges left and right: the parts at the sides stay within it, if need be a little
    /// smaller than on a PC.</param>
    public static float StageScale(string movie, WindowForm form, float pcScale, float pxPerMm, float width, float height, float side = 0f) =>
        movie != null && Stages.TryGetValue(movie, out var stage)
            ? MathF.Min(WindowFit.FullScale(form, pcScale, pxPerMm, width, height, stage.Long, stage.Short), (width - 2f * side) / stage.Long) : 0f;

    /// <param name="layer">The movie's layer as a finger counts it (<see cref="TouchRoute.LayerOf"/>).</param>
    /// <param name="dialog">The controller is a dialog.</param>
    /// <param name="overlay">It covers the whole viewport by itself (a cut scene, a screen mask).</param>
    /// <param name="standing">The client keeps it open by itself (<see cref="UiController.AlwaysOn"/>) or does not let the player close
    /// it (<see cref="UiController.NotClosable"/>): scores, bars and notices.</param>
    public static WindowKind KindOf(string movie, int layer, bool dialog, bool overlay, bool standing) =>
        movie == null || Never.Contains(movie) ? WindowKind.None
        : Sides.Contains(movie) ? WindowKind.Side
        : Screens.Contains(movie) ? WindowKind.Screen
        : Always.Contains(movie) || dialog && !overlay && !standing && TouchRoute.IsWindow(layer) ? WindowKind.Window : WindowKind.None;
}
