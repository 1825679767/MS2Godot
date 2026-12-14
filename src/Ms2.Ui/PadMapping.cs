namespace Ms2.Ui;

/// <summary>
/// The button order a pad reaches the game with, and the mapping a pad that SDL has no gamepad mapping for gets.
/// <para>Godot 4.8's SDL driver (drivers/sdl/joypad_sdl.cpp, joystick added) opens a pad SDL knows as a gamepad: its buttons arrive in
/// the positional order (JoyButton 0 south, 1 east, 2 west, 3 north) and the joypad info's mapping_handled makes Input.is_joy_known
/// true. Any other pad is opened as a plain joystick and its raw button, axis and hat numbers go out as they are; Input's
/// joy_connection_changed then finds no row for its GUID and Input::joy_button passes the raw number on as the JoyButton
/// (core/input/input.cpp, "joy.mapping == -1"). A DualShock or DualSense that SDL does not know (a clone, an id missing from SDL's
/// list) gives its DirectInput order there: 0 Square, 1 Cross, 2 Circle, 3 Triangle.</para>
/// <para>The client reads every DirectInput8 pad in that raw order (MS2InputService::DetectGamePad @0x140d8be40, ms2inputservice.cpp:669-710,
/// picks the DirectInput pad as kind 2; its action map @0x141d116c0 gives DI button 0 key 0x9b, 1 0x9d, 2 0x9c, 3 0x9a), and
/// <see cref="GamePadKeys.KeyOfButton"/>'s kind 2 read is that order after SDL's positional mapping. So on Windows a pad Godot reports
/// unknown, with a name that is not an XInput one, gets SDL's own Windows DualShock 4 row (<see cref="DualShockRawLayout"/>) through
/// Input.add_joy_mapping: its raw buttons then come out positional like a known pad's and the kind 2 read, the PlayStation key file
/// and the dual icons agree.</para>
/// <para>On Linux SDL builds a gamepad mapping by itself for every evdev pad with gamepad buttons, in the kernel's order (south
/// first), so an unknown pad there is not a pad of this order and is left as it is; the connect line in the log says so.</para>
/// </summary>
public static class PadMapping
{
    /// <summary>SDL's Windows row for the DualShock 4 over DirectInput (Godot 4.8 gamecontrollerdb.txt, GUID
    /// 030000004c050000c405000000000000 "PS4 Controller"; the DualSense row 030000004c050000e60c000000000000 is the same but
    /// misc1): raw 0 Square (x), 1 Cross (a), 2 Circle (b), 3 Triangle (y), 4/5 L1/R1, 8 Share, 9 Options, 10/11 L3/R3, 12 PS,
    /// 13 touch pad; axes 0/1 left stick, 2/5 right stick, 3/4 L2/R2; hat 0 the d-pad.</summary>
    public const string DualShockRawLayout =
        "a:b1,b:b2,back:b8,dpdown:h0.4,dpleft:h0.8,dpright:h0.2,dpup:h0.1,guide:b12,leftshoulder:b4,leftstick:b10,lefttrigger:a3," +
        "leftx:a0,lefty:a1,rightshoulder:b5,rightstick:b11,righttrigger:a4,rightx:a2,righty:a5,start:b9,touchpad:b13,x:b0,y:b3";

    /// <summary>How a pad's buttons reach the game: SDL's own mapping (<see cref="Sdl"/>), the DualShock row added here
    /// (<see cref="DualShock"/>), or raw numbers (<see cref="Raw"/>).</summary>
    public const string Sdl = "sdl", DualShock = "dualshock-raw-order", Raw = "raw";

    /// <summary>Whether the pad gets <see cref="DualShockRawLayout"/>: Godot does not know it (Input.is_joy_known false), the game
    /// runs on Windows (DirectInput's order), the name is not an XInput one (an XInput pad is already in the positional order) and the
    /// pad has a GUID: Input.add_joy_mapping with an empty uid would also match every empty joypad slot (core/input/input.cpp
    /// add_joy_mapping with update_existing, a disconnected slot's uid is "") and rename it.</summary>
    public static bool NeedsDualShockMapping(bool known, bool windows, string guid, string name) =>
        !known && windows && !string.IsNullOrEmpty(guid) && !PadKinds.IsXInputName(name);

    /// <summary>The mapping line for Input.add_joy_mapping: the pad's GUID, its own name (so the name the kind is read from stays;
    /// Input._set_joypad_mapping takes the line's name) and <see cref="DualShockRawLayout"/>.</summary>
    public static string DualShockLine(string guid, string name)
    {
        string clean = string.IsNullOrWhiteSpace(name) ? "DirectInput pad" : name.Replace(',', ' ').Trim();
        return $"{guid},{clean},{DualShockRawLayout}";
    }

    /// <summary>The kind of a pad's buttons for the log: <see cref="Sdl"/> when Godot knows the pad, else <see cref="DualShock"/>
    /// when <see cref="NeedsDualShockMapping"/> says so, else <see cref="Raw"/>.</summary>
    public static string MappingOf(bool known, bool windows, string guid, string name) =>
        known ? Sdl : NeedsDualShockMapping(false, windows, guid, name) ? DualShock : Raw;

    /// <summary>The joypad info keys whose value is not written to the log (a pad's serial number names the device).</summary>
    public static bool HiddenInfoValue(string key) => key == "serial_number";

    /// <summary>The pad connect line of the log: device, name, GUID, Input.is_joy_known, the joypad info (<see cref="HiddenInfoValue"/>
    /// keys by name only), the pad kind the face buttons and icons follow (<see cref="PadKinds.KindName"/>) and
    /// <see cref="MappingOf"/>.</summary>
    public static string ConnectLine(long device, string name, string guid, bool known,
        System.Collections.Generic.IEnumerable<(string Key, string Value)> info, int padKind, string mapping)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("pad ").Append(device).Append(" connected: name='").Append(name).Append("' guid=").Append(guid)
            .Append(" known=").Append(known ? "yes" : "no").Append(" info={");
        bool first = true;
        foreach (var (key, value) in info)
        {
            if (!first) sb.Append(", ");
            first = false;
            sb.Append(key);
            if (!HiddenInfoValue(key)) sb.Append('=').Append(value);
        }
        sb.Append("} kind=").Append(PadKinds.KindName(padKind)).Append(" mapping=").Append(mapping);
        return sb.ToString();
    }
}
