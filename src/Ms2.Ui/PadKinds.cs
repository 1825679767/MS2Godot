namespace Ms2.Ui;

/// <summary>
/// MS2InputService's pad kind (m_nPadKind, read by FUN_140a58540()->GetPadKind()): <see cref="None"/> 0, <see cref="XInput"/> 1,
/// <see cref="Dual"/> 2, <see cref="Steam"/> 3 (never set by the client's DetectGamePad).
/// </summary>
public static class PadKinds
{
    public const int None = 0, XInput = 1, Dual = 2, Steam = 3;

    /// <summary>
    /// MS2InputService::DetectGamePad (@0x140d8be40, ms2inputservice.cpp:669-710) and SetGamePadEnabled's off branch (@0x140d8b900,
    /// :623-626): the game pad switch off gives none; with it on, the game pad feature (0xb5) off gives none, a working XInput pad
    /// (slots 0..3) gives 1, otherwise a working DirectInput8 pad (slot 4) gives 2.
    /// STILL-OPEN: Godot reports one joypad list, so which API the client would have opened the pad through is a guess made by the
    /// caller (<paramref name="xinputPad"/> / <paramref name="directInputPad"/>).
    /// </summary>
    public static int Detect(bool padEnabled, bool featureOn, bool xinputPad, bool directInputPad)
    {
        if (!padEnabled || !featureOn) return None;
        if (xinputPad) return XInput;
        return directInputPad ? Dual : None;
    }

    /// <summary>
    /// Whether a pad named <paramref name="name"/> (Godot's joypad name, SDL's gamepad name) is one the client would have opened through
    /// XInput (DetectGamePad slots 0..3, kind 1): an Xbox or XInput pad, or Steam's (Steam Input's "Steam Virtual Gamepad" is an XInput
    /// pad on Windows; the Steam Controller and Deck have the Xbox face layout). Linux's xpad driver spells it "X-Box" ("Microsoft X-Box
    /// 360 pad", "Generic X-Box pad"), which SDL passes on for a pad with no gamepad mapping. Every other pad, the DualShock 4 ("PS4 Controller"),
    /// the DualSense ("PS5 Controller", "DualSense Wireless Controller") and generic pads, is a DirectInput8 pad (kind 2).
    /// </summary>
    public static bool IsXInputName(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        return name.Contains("xbox", System.StringComparison.OrdinalIgnoreCase)
            || name.Contains("x-box", System.StringComparison.OrdinalIgnoreCase)
            || name.Contains("xinput", System.StringComparison.OrdinalIgnoreCase)
            || name.Contains("steam", System.StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>MS2InputService::GetPadFamily (@0x140d8c660, ms2inputservice.cpp:852-857): the Steam pad (3) counts as family 1.</summary>
    public static int Family(int padKind) => padKind == Steam ? XInput : padKind;

    /// <summary>MS2InputService::GetPadKindName (@0x140d8c690, ms2inputservice.cpp:861-868): "dual" for pad kind 2, else "xbox"
    /// (no pad too); the layout part of the game pad key icon names.</summary>
    public static string KindName(int padKind) => padKind == Dual ? "dual" : "xbox";

    /// <summary>MS2InputService::GetPadKindDisplayName (@0x140d8c750, ms2inputservice.cpp:899-909): the common string key of a pad kind's
    /// name, null without a pad.</summary>
    public static string DisplayNameKey(int padKind) => padKind switch
    {
        Dual => "s_gameoption_input_gamepad_dual",
        XInput => "s_gameoption_input_gamepad_xbox",
        Steam => "s_gameoption_input_gamepad_steam",
        _ => null,
    };

    /// <summary>
    /// GetInputDeviceName (@0x141900b70, uicommon.cpp:1398-1412): the pad family 1 gives "xbox", 2 "dualshock", 3 "steam" (never reached,
    /// GetPadFamily folds 3 into 1); with no pad, "mouse" when CMouseController has a mode (mouse control on), else "keyboard".
    /// </summary>
    public static string InputDeviceName(int padKind, bool mouseMode) => Family(padKind) switch
    {
        XInput => "xbox",
        Dual => "dualshock",
        Steam => "steam",
        _ => mouseMode ? "mouse" : "keyboard",
    };
}
