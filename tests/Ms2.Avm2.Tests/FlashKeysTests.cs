using Ms2.Avm2;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>Each key's code as the client sends it (gfxmovieeventhandler.cpp:28, :554), by its number in Godot's Key enumeration.</summary>
public class FlashKeysTests
{
    static readonly (long Key, uint Code, string Name)[] Keys =
    {
        (0, 0, "None"), (32, 32, "Space"), (39, 222, "Apostrophe"), (44, 188, "Comma"), (45, 189, "Minus"),
        (46, 190, "Period"), (47, 191, "Slash"), (48, 48, "Key0"), (49, 49, "Key1"), (50, 50, "Key2"), (51, 51, "Key3"),
        (52, 52, "Key4"), (53, 53, "Key5"), (54, 54, "Key6"), (55, 55, "Key7"), (56, 56, "Key8"), (57, 57, "Key9"),
        (58, 0, "Colon"), (59, 186, "Semicolon"), (61, 187, "Equal"), (65, 65, "A"), (66, 66, "B"), (67, 67, "C"),
        (68, 68, "D"), (69, 69, "E"), (70, 70, "F"), (71, 71, "G"), (72, 72, "H"), (73, 73, "I"), (74, 74, "J"),
        (75, 75, "K"), (76, 76, "L"), (77, 77, "M"), (78, 78, "N"), (79, 79, "O"), (80, 80, "P"), (81, 81, "Q"),
        (82, 82, "R"), (83, 83, "S"), (84, 84, "T"), (85, 85, "U"), (86, 86, "V"), (87, 87, "W"), (88, 88, "X"),
        (89, 89, "Y"), (90, 90, "Z"), (91, 219, "Bracketleft"), (92, 220, "Backslash"), (93, 221, "Bracketright"),
        (96, 192, "Quoteleft"), (124, 0, "Bar"), (4194305, 27, "Escape"), (4194306, 9, "Tab"),
        (4194308, 8, "Backspace"), (4194309, 13, "Enter"), (4194310, 13, "KpEnter"), (4194311, 45, "Insert"),
        (4194312, 46, "Delete"), (4194313, 19, "Pause"), (4194314, 0, "Print"), (4194315, 0, "Sysreq"),
        (4194316, 12, "Clear"), (4194317, 36, "Home"), (4194318, 35, "End"), (4194319, 37, "Left"), (4194320, 38, "Up"),
        (4194321, 39, "Right"), (4194322, 40, "Down"), (4194323, 33, "Pageup"), (4194324, 34, "Pagedown"),
        (4194325, 16, "Shift"), (4194326, 17, "Ctrl"), (4194327, 0, "Meta"), (4194328, 18, "Alt"),
        (4194329, 20, "Capslock"), (4194330, 144, "Numlock"), (4194331, 145, "Scrolllock"), (4194332, 112, "F1"),
        (4194333, 113, "F2"), (4194334, 114, "F3"), (4194335, 115, "F4"), (4194336, 116, "F5"), (4194337, 117, "F6"),
        (4194338, 118, "F7"), (4194339, 119, "F8"), (4194340, 120, "F9"), (4194341, 121, "F10"), (4194342, 122, "F11"),
        (4194343, 123, "F12"), (4194344, 124, "F13"), (4194345, 125, "F14"), (4194346, 126, "F15"), (4194347, 0, "F16"),
        (4194366, 0, "F35"), (4194370, 0, "Menu"), (4194373, 47, "Help"), (4194382, 0, "Volumeup"),
        (4194388, 0, "Mediaplay"), (4194433, 106, "KpMultiply"), (4194434, 111, "KpDivide"),
        (4194435, 109, "KpSubtract"), (4194436, 110, "KpPeriod"), (4194437, 107, "KpAdd"), (4194438, 96, "Kp0"),
        (4194439, 97, "Kp1"), (4194440, 98, "Kp2"), (4194441, 99, "Kp3"), (4194442, 100, "Kp4"), (4194443, 101, "Kp5"),
        (4194444, 102, "Kp6"), (4194445, 103, "Kp7"), (4194446, 104, "Kp8"), (4194447, 105, "Kp9"),
        (8388607, 0, "Unknown"),
    };

    [Test]
    public void EveryKeyHasTheClientsCode()
    {
        var wrong = Keys.Where(k => FlashKeys.OfGodot(k.Key) != k.Code).Select(k => $"{k.Name}: {FlashKeys.OfGodot(k.Key)}, not {k.Code}");
        Assert.That(string.Join("; ", wrong), Is.Empty);
    }

    [Test]
    public void NoOtherKeyHasOne()
    {
        var known = Keys.Select(k => k.Key).ToHashSet();
        var more = Enumerable.Range(0, (1 << 22) + 512).Where(k => !known.Contains(k) && FlashKeys.OfGodot(k) != 0);
        Assert.That(more, Is.Empty);
    }
}
