using System;
using System.Collections.Generic;
using Ms2.Formats.Options;

namespace Ms2.Ui;

/// <summary>
/// The first-run quick setup's rules (ours; the client has no such screen). On the very first launch (no user settings file
/// before the setup screen's Start) the state is <see cref="Pending"/>, and three short pages show before login: display
/// (screen mode, resolution, UI scale), controls (keyboard or pad, button prompt style) and text size. Done or Skip on any
/// page stores <see cref="Done"/>, so it never shows again by itself; Interface > Client > Quick setup opens it again.
/// The state is <c>[client] quick_setup</c> in the user settings file.
/// </summary>
public static class QuickSetupPlan
{
    public const string Section = "client";
    public const string Key = "quick_setup";
    public const string Pending = "pending";
    public const string Done = "done";
    /// <summary>The Interface > Client button that opens the quick setup again.</summary>
    public const string ActionKey = "quick_setup";

    /// <summary>The state to store after the setup screen's Start: a launch with no user settings file before it is the
    /// first one (pending); otherwise the stored state stays.</summary>
    public static string StateAfterStart(bool hadSettingsFile, string current) => hadSettingsFile ? current ?? "" : Pending;

    /// <summary>Whether the quick setup opens by itself before login.</summary>
    public static bool ShouldShow(string state) => string.Equals(state, Pending, StringComparison.Ordinal);

    /// <summary>The display page's screen modes, in list order.</summary>
    public static readonly string[] ModeLabels = { "Window", "Full window (borderless)", "Full screen" };
    // GameOption.Graphic.ScreenMode: 0 full screen, 1 window, 2 full window (gameoptionstruct.cpp:2223-2262)
    static readonly int[] StoredModes = { 1, 2, 0 };

    /// <summary>The stored screen mode of a list index (an unknown index is a window).</summary>
    public static int ScreenModeOf(int index) => index >= 0 && index < StoredModes.Length ? StoredModes[index] : 1;

    /// <summary>The list index of a stored screen mode (an unknown mode shows as a window).</summary>
    public static int IndexOfScreenMode(int screenMode) => screenMode switch { 2 => 1, 0 => 2, _ => 0 };

    /// <summary>One resolution of the display page: a size and the mode row stored for it.</summary>
    public readonly record struct SizeRow(int Width, int Height, int Row);

    /// <summary>The display page's resolutions: each usable size once (<see cref="ScreenModes.Usable"/>), with the last
    /// usable row of that size as the options dialog's PickRow takes it (gameoptionstruct.cpp:2265-2291), sorted by width
    /// then height as FillResolutionCombo sorts its rows.</summary>
    public static List<SizeRow> Sizes(IReadOnlyList<DisplayMode> modes)
    {
        var rows = new List<SizeRow>();
        if (modes == null) return rows;
        for (int i = 0; i < modes.Count; i++)
        {
            var m = modes[i];
            if (!ScreenModes.Usable(m)) continue;
            int at = rows.FindIndex(r => r.Width == m.Width && r.Height == m.Height);
            if (at >= 0) rows[at] = rows[at] with { Row = i };
            else rows.Add(new SizeRow(m.Width, m.Height, i));
        }
        rows.Sort((a, b) => a.Width != b.Width ? a.Width.CompareTo(b.Width) : a.Height.CompareTo(b.Height));
        return rows;
    }

    /// <summary>The list index of the stored size; else the stored row's size; else the largest (-1 for an empty list).</summary>
    public static int IndexOfSize(IReadOnlyList<SizeRow> rows, int width, int height, int row)
    {
        if (rows == null || rows.Count == 0) return -1;
        for (int i = 0; i < rows.Count; i++) if (rows[i].Width == width && rows[i].Height == height) return i;
        for (int i = 0; i < rows.Count; i++) if (rows[i].Row == row) return i;
        return rows.Count - 1;
    }

    /// <summary>The display page's UI scale steps (<c>[render] ui_scale</c>, 100..200).</summary>
    public static readonly int[] ScaleSteps = { 100, 110, 120, 130, 140, 150, 160, 170, 180, 190, 200 };

    /// <summary>The index of the scale step nearest to <paramref name="percent"/> (the lower one on a tie).</summary>
    public static int NearestScaleStep(int percent)
    {
        int best = 0;
        for (int i = 1; i < ScaleSteps.Length; i++)
            if (Math.Abs(ScaleSteps[i] - percent) < Math.Abs(ScaleSteps[best] - percent)) best = i;
        return best;
    }

    /// <summary>The input choices of the controls page (index 1 = pad).</summary>
    public static readonly string[] InputLabels = { "Keyboard and mouse", "Game pad" };

    /// <summary>Whether the <c>SteamDeck</c> variable Steam sets for games it starts on a Steam Deck is on (SDL_GetStringBoolean:
    /// "0" and "false" in any case are off, any other non-empty value is on; <see cref="OskPlatform.SteamDeckVar"/>).</summary>
    public static bool SteamDeckEnv(string value) =>
        !string.IsNullOrEmpty(value) && value != "0" && !value.Equals("false", StringComparison.OrdinalIgnoreCase);

    /// <summary>The controls page's preselection: on a Steam Deck (the variable, or the connected pad is one) the pad with
    /// Steam Deck prompts; else the pad when it is the stored default or a pad is connected, with the stored prompt style.</summary>
    public static (bool Pad, PadPromptStyle Style) Preselect(bool steamDeck, PadModel connected, bool padDefault, PadPromptStyle current)
    {
        if (steamDeck || connected == PadModel.SteamDeck) return (true, PadPromptStyle.SteamDeck);
        return (padDefault || connected != PadModel.None, current);
    }
}
