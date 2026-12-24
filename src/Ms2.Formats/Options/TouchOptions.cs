using System;
using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>The values of the touch controls' options ([touch] in the settings file). Not in the client, which has no touch input.</summary>
public static class TouchOptions
{
    /// <summary>Auto: on for a touch device; On: also at a desktop, where the mouse is one finger; Off: never.</summary>
    public enum Mode { Auto, On, Off }

    /// <summary>The corner of the game menu's icons: the stick's, or the skill buttons' (where the original has them, right-handed).</summary>
    public enum MenuSide { Stick, Skills }

    public const int SizeMin = 90, SizeMax = 150, SizeDefault = 100, SizeStep = 10;
    public const int OpacityMin = 30, OpacityMax = 100, OpacityDefault = 80, OpacityStep = 10;
    /// <summary>The quick slots a small button or the chain button can hold.</summary>
    public const int Slots = 22;
    /// <summary>The large button and the seven round it.</summary>
    public const int Places = 8;
    public const int ChainSteps = 4;
    /// <summary>A small button's slot: none, the next quick slot with an item, or a quick slot from 1.</summary>
    public const int ItemOff = -1, ItemAuto = 0;

    /// <summary>The settings section, and the option keys in it.</summary>
    public const string Section = "touch", ModeKey = "touch_mode", WindowsKey = "touch_windows", SizeKey = "touch_size", OpacityKey = "touch_opacity",
        LeftHandedKey = "touch_left_handed", MenuSideKey = "touch_menu_side", CompactKey = "touch_compact", KeepPageKey = "touch_keep_page",
        CompactControlsKey = "touch_compact_controls", CompactChatKey = "touch_compact_chat", FadeKey = "touch_fade", PageReturnKey = "touch_page_return", CameraDragKey = "touch_camera_drag",
        Item1Key = "touch_item1", Item2Key = "touch_item2", ChainPlaceKey = "touch_chain_place", Chain1Key = "touch_chain1",
        Chain2Key = "touch_chain2", Chain3Key = "touch_chain3", Chain4Key = "touch_chain4";

    public static bool IsKey(string key) => key != null && key.StartsWith("touch_", StringComparison.Ordinal);

    public static readonly string[] ModeLabels = { "Auto", "On", "Off" };
    public static readonly int[] ModeValues = { (int)Mode.Auto, (int)Mode.On, (int)Mode.Off };
    public static readonly string[] MenuSideLabels = { "Beside the stick", "Below the skills" };
    public static readonly int[] MenuSideValues = { (int)MenuSide.Stick, (int)MenuSide.Skills };
    public static readonly string[] CompactControlsLabels = { "On phones", "Always", "Never" };
    public static readonly int[] CompactControlsValues = ModeValues;
    public static readonly string[] ItemLabels = SlotLabels("Off", "Next item");
    public static readonly int[] ItemValues = Numbers(ItemOff, Slots);
    public static readonly string[] ChainLabels = SlotLabels("None");
    public static readonly int[] ChainValues = Numbers(0, Slots);
    public static readonly string[] ChainPlaceLabels =
        { "Off", "Large button", "Button 2", "Button 3", "Button 4", "Button 5", "Button 6", "Button 7", "Button 8" };
    public static readonly int[] ChainPlaceValues = Numbers(0, Places);

    static string[] SlotLabels(params string[] first)
    {
        var all = new string[first.Length + Slots];
        for (int i = 0; i < all.Length; i++)
            all[i] = i < first.Length ? first[i] : "Slot " + (i - first.Length + 1).ToString(CultureInfo.InvariantCulture);
        return all;
    }

    static int[] Numbers(int from, int to)
    {
        var all = new int[to - from + 1];
        for (int i = 0; i < all.Length; i++) all[i] = from + i;
        return all;
    }

    public static Mode ParseMode(string v) => (v ?? "").Trim().ToLowerInvariant() switch
    {
        "on" => Mode.On,
        "off" => Mode.Off,
        _ => Mode.Auto,
    };

    public static string ModeValue(Mode m) => m switch { Mode.On => "on", Mode.Off => "off", _ => "auto" };

    /// <summary>The number in <paramref name="v"/> within the limits, <paramref name="otherwise"/> when it is none.</summary>
    public static int ParseNumber(string v, int otherwise, int min, int max) =>
        int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? Math.Clamp(n, min, max) : otherwise;

    /// <summary>A size or opacity on its step.</summary>
    public static int Snap(int value, int min, int max, int step) => Math.Clamp((value + step / 2) / step * step, min, max);

    /// <summary>Whether the controls may show: the mode, and for Auto a touch device.</summary>
    public static bool Wanted(Mode m, bool touchDevice) => m == Mode.On || (m == Mode.Auto && touchDevice);

    /// <summary>A touch device whose short side is smaller than this gets the phone windows; a tablet shows the desktop's well.</summary>
    public const double PhoneShortSideMm = 100;

    /// <summary>Whether windows open in their layout for a phone: the option, and for Auto a touch device of a phone's size.</summary>
    /// <param name="shortSidePx">The shorter side of the window in pixels of a screen with <paramref name="dpi"/> of them per inch.</param>
    /// <param name="original">The player asked for the original windows ("Original windows"): those open, on a phone too.</param>
    public static bool PhoneWindows(Mode m, bool touchDevice, double shortSidePx, double dpi, bool original = false) =>
        !original && (m == Mode.On || m == Mode.Auto && touchDevice && dpi > 0 && shortSidePx * 25.4 / dpi < PhoneShortSideMm);

    /// <summary>Whether the chat is the phone's: only with the touch controls, and for Auto on a phone.</summary>
    public static bool CompactChat(Mode m, bool touchControls, double shortSideMm) =>
        touchControls && Wanted(m, shortSideMm < PhoneShortSideMm);
}
