namespace Ms2.Avm2;

/// <summary>
/// The key codes the client hands its movies (GFxMovieEventHandler::ProcessKey @0x1422dab20, gfxmovieeventhandler.cpp:554,
/// with its table @0x143a290e0, :28): letters, digits, F1 to F15, the number pad 96 to 111 and the listed other keys; any
/// other key (Print, the Windows keys, F16 on) has none. They equal the Windows virtual key codes, except that nothing is
/// sent for the keys left out. The number pad's Enter is Return, as Windows reports it.
/// </summary>
public static class FlashKeys
{
    const long Special = 1L << 22, F1 = Special + 28, F15 = F1 + 14, KpMultiply = Special + 129, Kp0 = Special + 134;

    /// <summary>The code of a key given by its number in Godot's Key enumeration, 0 for none.</summary>
    public static uint OfGodot(long key) => key switch
    {
        >= 'A' and <= 'Z' or >= '0' and <= '9' or ' ' => (uint)key,
        >= F1 and <= F15 => 112 + (uint)(key - F1),
        >= Kp0 and <= Kp0 + 9 => 96 + (uint)(key - Kp0),
        KpMultiply => 106, KpMultiply + 4 => 107, KpMultiply + 2 => 109, KpMultiply + 3 => 110, KpMultiply + 1 => 111,   // * + - . /
        Special + 1 => 27,                      // Escape
        Special + 2 => 9,                       // Tab
        Special + 4 => 8,                       // Backspace
        Special + 5 or Special + 6 => 13,       // Enter, number pad Enter
        Special + 7 => 45, Special + 8 => 46,   // Insert, Delete
        Special + 9 => 19,                      // Pause
        Special + 12 => 12,                     // Clear
        Special + 13 => 36, Special + 14 => 35, // Home, End
        >= Special + 15 and <= Special + 18 => 37 + (uint)(key - Special - 15),   // Left, Up, Right, Down
        Special + 19 => 33, Special + 20 => 34, // PageUp, PageDown
        Special + 21 => 16, Special + 22 => 17, Special + 24 => 18,   // Shift, Ctrl, Alt
        Special + 25 => 20, Special + 26 => 144, Special + 27 => 145, // CapsLock, NumLock, ScrollLock
        Special + 69 => 47,                     // Help
        ';' => 186, '=' => 187, ',' => 188, '-' => 189, '.' => 190, '/' => 191, '`' => 192,
        '[' => 219, '\\' => 220, ']' => 221, '\'' => 222,
        _ => 0,
    };
}
