using System;
using Ms2.Formats.Options;

namespace Ms2.Ui;

/// <summary>The make of a connected pad, as far as its name, GUID and USB ids tell (<see cref="PadModels.Identify"/>).</summary>
public enum PadModel
{
    /// <summary>No pad is connected.</summary>
    None = 0,
    /// <summary>A pad that none of the rules know (drawn with the Generic style under Auto).</summary>
    Unknown = 1,
    /// <summary>An Xbox One / Series pad, an XInput pad, or Steam Input's virtual gamepad: View / Menu buttons.</summary>
    Xbox = 2,
    /// <summary>A DualShock 4: Start / Select are Options / Share.</summary>
    DualShock4 = 3,
    /// <summary>A DualSense or DualSense Edge: Start / Select are Options / Create.</summary>
    DualSense = 4,
    /// <summary>A Switch Pro controller or a Joy-Con pair.</summary>
    SwitchPro = 5,
    /// <summary>A Switch 2 Pro controller or Joy-Con 2 pair.</summary>
    Switch2 = 6,
    SteamDeck = 7,
    SteamController = 8,
    /// <summary>An Xbox 360 pad, or a third party pad of its protocol: the Xbox style with Back / Start where the newer pads have View / Menu.</summary>
    Xbox360 = 9,
    /// <summary>A DualShock 3: the PlayStation style with Start / Select where the DualShock 4 has Options / Share.</summary>
    DualShock3 = 10,
}

/// <summary>
/// Which pad is connected, for the Auto pad prompt style. Godot hands over only the pad's name, GUID and the joypad info (raw name, USB vendor / product id as
/// decimal text): the engine's SDL layer (drivers/sdl/joypad_sdl.cpp) exposes no gamepad type, so the table below is the whole of it: the USB ids first (a name
/// differs by OS and driver), then the ids inside the GUID, then the name. Zero allocations; called once per pad change.
/// </summary>
public static partial class PadModels
{
    const int Sony = 0x054c, Nintendo = 0x057e, Valve = 0x28de, Microsoft = 0x045e;

    /// <summary>The model of a pad named <paramref name="name"/> with <paramref name="guid"/> (SDL's 32 hex digit GUID text) and USB ids (-1 when unknown;
    /// the ids in the GUID are used then). <paramref name="xinput"/>: the engine reports an XInput user index for the pad (Windows), which only an Xbox 360 / One protocol pad has.
    /// <see cref="PadModel.None"/> is never returned: a pad that is there but unknown gives <see cref="PadModel.Unknown"/>.</summary>
    public static PadModel Identify(string name, string guid, int vendor, int product, bool xinput = false)
    {
        if (vendor < 0 || product < 0)
        {
            var (gv, gp) = IdsOfGuid(guid);
            if (vendor < 0) vendor = gv;
            if (product < 0) product = gp;
        }
        var byId = ByIds(vendor, product);
        if (byId != PadModel.Unknown) return byId;
        var byName = ByName(name);
        if (byName != PadModel.Unknown) return byName;
        // a pad of the Xbox protocol that no id or name rule knows: XInput is the Xbox 360 / One layout (A B X Y, LB RB LT RT)
        return xinput ? PadModel.Xbox : PadModel.Unknown;
    }

    /// <summary>The USB vendor and product id inside an SDL GUID (little endian words at bytes 4-5 and 8-9); -1, -1 for a GUID that carries none (the bus is not USB or Bluetooth, or the pad is an XInput one).</summary>
    public static (int Vendor, int Product) IdsOfGuid(string guid)
    {
        if (guid == null || guid.Length != 32) return (-1, -1);
        int bus = Word(guid, 0);
        if (bus != 0x03 && bus != 0x05) return (-1, -1);   // SDL_HARDWARE_BUS_USB, _BLUETOOTH
        if (Word(guid, 12) != 0 || Word(guid, 20) != 0) return (-1, -1);   // a GUID that carries a name hash there has no ids
        return (Word(guid, 8), Word(guid, 16));
    }

    /// <summary>The little endian 16 bit word whose two bytes start at hex digit <paramref name="at"/> of the GUID text; -1 for a non hex digit.</summary>
    static int Word(string guid, int at)
    {
        int lo0 = Hex(guid[at]), lo1 = Hex(guid[at + 1]), hi0 = Hex(guid[at + 2]), hi1 = Hex(guid[at + 3]);
        if (lo0 < 0 || lo1 < 0 || hi0 < 0 || hi1 < 0) return -1;
        return (hi0 * 16 + hi1) * 256 + lo0 * 16 + lo1;
    }

    static int Hex(char c) => c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;

    /// <summary>The model of the USB ids: Sony, Nintendo, Valve and Microsoft by their own ids, any other maker by SDL's product lists (a maker
    /// like PowerA, PDP or Hori sells Xbox, Switch and PlayStation pads, so a vendor id alone says nothing). Unknown for an id no list has (the name rules go on).</summary>
    static PadModel ByIds(int vendor, int product)
    {
        if (vendor < 0 || product < 0) return PadModel.Unknown;
        switch (vendor)
        {
            case Sony:
                return product switch
                {
                    0x0268 => PadModel.DualShock3,   // Start / Select, drawn with the pack's playstation3 glyphs
                    0x05c4 or 0x09cc or 0x0ba0 => PadModel.DualShock4,
                    0x0ce6 or 0x0df2 => PadModel.DualSense,
                    _ => PadModel.Unknown,
                };
            case Nintendo:
                return product switch
                {
                    // 2008: the Joy-Con pair joycond combines; 2006 / 2007: a single Joy-Con, held sideways its buttons carry no B A Y X labels (drawn as the pair's);
                    // 0330: the Wii U Pro controller, whose A B X Y sit and read like the Switch Pro's
                    0x2009 or 0x2006 or 0x2007 or 0x2008 or 0x200e or 0x0330 => PadModel.SwitchPro,
                    0x2069 or 0x2066 or 0x2067 => PadModel.Switch2,
                    _ => PadModel.Unknown,
                };
            case Valve:
                return product switch
                {
                    0x1205 => PadModel.SteamDeck,
                    // SDL usb_ids.h: the Steam Controller wired (1101, 1102), Bluetooth (1105, 1106), the dongle (1142) and the HEADCRAB V2 (1201, 1202)
                    0x1101 or 0x1102 or 0x1105 or 0x1106 or 0x1142 or 0x1201 or 0x1202 => PadModel.SteamController,
                    0x11ff => PadModel.Xbox,   // "Steam Virtual Gamepad": Steam Input's Xbox 360 pad
                    _ => PadModel.Unknown,
                };
            case Microsoft:
                return Listed(Xbox360Ids, vendor, product) ? PadModel.Xbox360 : PadModel.Xbox;
        }
        // SDL's third party PlayStation 3 / 4 / 5 pads (Razer, Hori, Nacon, Mad Catz ...): none of these ids is in another list
        if (Listed(PlayStation5Ids, vendor, product)) return PadModel.DualSense;
        if (Listed(PlayStation4Ids, vendor, product)) return PadModel.DualShock4;
        if (Listed(PlayStation3Ids, vendor, product)) return PadModel.DualShock3;
        // the Switch and PlayStation labelled pads that speak the Xbox 360 protocol are in SDL's Xbox 360 list too: they go first
        if (Listed(SwitchIds, vendor, product) || Listed(XInputSwitchIds, vendor, product)) return PadModel.SwitchPro;
        if (Listed(XInputPlayStationIds, vendor, product)) return PadModel.DualShock4;
        if (Listed(Xbox360Ids, vendor, product)) return PadModel.Xbox360;
        if (Listed(XboxOneIds, vendor, product)) return PadModel.Xbox;
        return PadModel.Unknown;
    }

    static PadModel ByName(string name)
    {
        if (string.IsNullOrEmpty(name)) return PadModel.Unknown;
        if (Has(name, "dualsense")) return PadModel.DualSense;
        if (Has(name, "ps5")) return PadModel.DualSense;
        if (Has(name, "ps3") || Has(name, "dualshock 3") || Has(name, "dualshock3")) return PadModel.DualShock3;
        if (Has(name, "dualshock") || Has(name, "ps4") || name.Equals("Wireless Controller", StringComparison.OrdinalIgnoreCase)) return PadModel.DualShock4;
        if (Has(name, "switch 2") || Has(name, "switch2") || Has(name, "joy-con 2") || Has(name, "joycon 2")) return PadModel.Switch2;
        if (Has(name, "switch") || Has(name, "joy-con") || Has(name, "joycon")) return PadModel.SwitchPro;
        if (Has(name, "steam deck") || Has(name, "steamdeck")) return PadModel.SteamDeck;
        if (Has(name, "steam controller")) return PadModel.SteamController;
        if (Has(name, "xbox 360") || Has(name, "x-box 360") || Has(name, "xbox360")) return PadModel.Xbox360;
        if (PadKinds.IsXInputName(name)) return PadModel.Xbox;
        return PadModel.Unknown;
    }

    static bool Has(string name, string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);

    /// <summary>The concrete style Auto draws for <paramref name="model"/>: its own set, Generic for a pad no rule knows, Original while no pad is connected.</summary>
    public static PadPromptStyle StyleOf(PadModel model) => model switch
    {
        PadModel.None => PadPromptStyle.Original,
        PadModel.Xbox or PadModel.Xbox360 => PadPromptStyle.Xbox,
        PadModel.DualShock3 or PadModel.DualShock4 or PadModel.DualSense => PadPromptStyle.PlayStation,
        PadModel.SwitchPro => PadPromptStyle.NintendoSwitch,
        PadModel.Switch2 => PadPromptStyle.NintendoSwitch2,
        PadModel.SteamDeck => PadPromptStyle.SteamDeck,
        PadModel.SteamController => PadPromptStyle.SteamController,
        _ => PadPromptStyle.Generic,
    };
}
