namespace Ms2.Formats.Options;

/// <summary>
/// The mouse wheel under a held modifier as bindable keys (our own addition; the client's key table has no wheel key: InitKeys,
/// keytable.cpp:622, makes keys for the named ids 1..0xcf only, and the camera reads the wheel straight from the mouse). Ctrl, Shift
/// or Alt with a wheel notch up or down is one key each. Their ids are six of the ids 0xb3..0xc8 that keyname.xml leaves unnamed:
/// past the game pad keys (IsGamepadKey ends below 0xb3), before the mouse buttons (IsMouseButtonKey starts above 0xc8), and inside
/// the single key range 1..0xcf a key table stores, so a binding saves with the rest of the table. The wheel without a modifier stays
/// the camera zoom, and a notch over a window still scrolls it.
/// </summary>
public static class WheelKeys
{
    /// <summary>The first wheel key id (Ctrl + wheel up).</summary>
    public const int FirstId = 0xb3;
    /// <summary>The end of the wheel key ids, exclusive.</summary>
    public const int EndId = 0xb9;
    /// <summary>The number of wheel keys.</summary>
    public const int Count = EndId - FirstId;

    /// <summary>The modifiers in id order: Ctrl, Shift, Alt.</summary>
    public enum Modifier { Ctrl = 0, Shift = 1, Alt = 2 }

    public static bool IsWheelKey(int id) => id >= FirstId && id < EndId;

    /// <summary>The key id of a modifier with a wheel notch up or down.</summary>
    public static int IdOf(Modifier modifier, bool up) => FirstId + (int)modifier * 2 + (up ? 0 : 1);

    /// <summary>The key id of a wheel notch under the held modifiers: exactly one of Ctrl, Shift and Alt, else 0 (a notch with
    /// none is the camera's, and two at once bind nothing, so no notch reads as two keys).</summary>
    public static int IdOfNotch(bool up, bool ctrl, bool shift, bool alt)
    {
        if ((ctrl ? 1 : 0) + (shift ? 1 : 0) + (alt ? 1 : 0) != 1) return 0;
        return IdOf(ctrl ? Modifier.Ctrl : shift ? Modifier.Shift : Modifier.Alt, up);
    }

    /// <summary>The key id is a modifier a wheel key goes with: the left and right Ctrl (0x1d, 0x6b), Shift (0x2a, 0x36) and Alt
    /// (0x38, 0x76), the client's key pairs (CKeyTable::GetPairKey).</summary>
    public static bool IsModifierKey(int id) => id is 0x1d or 0x6b or 0x2a or 0x36 or 0x38 or 0x76;

    static readonly string[] names =
    {
        "Ctrl+Wheel Up", "Ctrl+Wheel Down", "Shift+Wheel Up", "Shift+Wheel Down", "Alt+Wheel Up", "Alt+Wheel Down",
    };

    /// <summary>The key's name in the key list and the key edits; null for an id that is no wheel key.</summary>
    public static string Name(int id) => IsWheelKey(id) ? names[id - FirstId] : null;

    static readonly string[] slotLabels = { "C+WhUp", "C+WhDn", "S+WhUp", "S+WhDn", "A+WhUp", "A+WhDn" };

    /// <summary>The key's short name on a quick slot's key label, which fits about seven letters ("Page Up"): the full name
    /// clips there. null for an id that is no wheel key.</summary>
    public static string SlotLabel(int id) => IsWheelKey(id) ? slotLabels[id - FirstId] : null;
}
