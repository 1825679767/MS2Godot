using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The client's key ids are Gamebryo NiInputKeyboard codes (<see cref="KeyboardKeys"/>), and the physical key each one means is
/// settled here against the key names of the data: every key id with a name row, on the KMS and the GMS2 data, means the key the
/// name says; an id with no row, a mouse button and a game pad button mean no keyboard key.
/// </summary>
[DataFixture]
public class KeyboardKeysTests
{
    // the key name of the data (string keyname.xml) -> the Godot Key member it means; written from the names, not from the table under test
    static readonly Dictionary<string, string> PhysicalOfName = new()
    {
        ["ESC"] = "Escape", ["Backspace"] = "Backspace", ["Tab"] = "Tab", ["Enter"] = "Enter", ["Ctrl"] = "Ctrl", ["Shift"] = "Shift",
        ["Alt"] = "Alt", ["Space"] = "Space", ["Caps Lock"] = "Capslock", ["Scroll Lock"] = "Scrolllock",
        ["-"] = "Minus", ["="] = "Equal", ["["] = "Bracketleft", ["]"] = "Bracketright", [";"] = "Semicolon", ["'"] = "Apostrophe",
        ["`"] = "Quoteleft", ["\\"] = "Backslash", [","] = "Comma", ["."] = "Period", ["/"] = "Slash",
        ["Num *"] = "KpMultiply", ["Num -"] = "KpSubtract", ["Num +"] = "KpAdd", ["Num ."] = "KpPeriod", ["Num /"] = "KpDivide",
        ["Num Enter"] = "KpEnter", ["Print Scrn"] = "Print", ["Pause"] = "Pause", ["Home"] = "Home", ["End"] = "End",
        ["Page Up"] = "Pageup", ["Page Dn"] = "Pagedown", ["Insert"] = "Insert", ["Delete"] = "Delete",
        ["Up"] = "Up", ["Down"] = "Down", ["Left"] = "Left", ["Right"] = "Right", ["Window"] = "Meta",
    };

    static string ExpectedPhysical(string name)
    {
        if (PhysicalOfName.TryGetValue(name, out var key)) return key;
        if (name.Length == 1 && char.IsAsciiLetter(name[0])) return name.ToUpperInvariant();
        if (name.Length == 1 && char.IsAsciiDigit(name[0])) return "Key" + name;
        if (name.StartsWith("Num ") && name.Length == 5 && char.IsAsciiDigit(name[4])) return "Kp" + name[4];
        if (name.Length is 2 or 3 && name[0] == 'F' && int.TryParse(name.AsSpan(1), out int f) && f is >= 1 and <= 12) return name;
        return null;
    }

    static KeyTable Table(string variable) => new(TestData.Packs(DataSets.DirOf(variable)), "en");

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryNamedKeyboardIdMeansTheKeyItsNameSays(string variable)
    {
        var table = Table(variable);
        var wrong = new List<string>();
        int keyboard = 0;
        for (int id = 1; id < KeyboardKeys.Count; id++)
        {
            string name = table.GetKeyName(id);
            string want = string.IsNullOrEmpty(name) ? null : ExpectedPhysical(name);
            if (want != null) keyboard++;
            if (KeyboardKeys.PhysicalKeyName(id) != want) wrong.Add($"id {id} (0x{id:x}) \"{name}\": {KeyboardKeys.PhysicalKeyName(id) ?? "no key"}, the name says {want ?? "no key"}");
        }
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        Assert.That(keyboard, Is.GreaterThan(100), "the sweep reached the keyboard's named keys");
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void MouseAndGamepadIdsAreNoKeyboardKeys(string variable)
    {
        // every id above the keyboard the data names is a mouse button or a game pad key as the client sorts them
        // (CKeyTable::IsMouseButtonKey 0xc8 < id < 0xd0, IsGamepadKey 0x91 < id < 0xb3; keytable.cpp:2527, :2536), or one of
        // our own wheel keys in the unnamed ids between the two (WheelKeys, 0xb3..0xb8), and has no keyboard key; and no default
        // binding sits on such an id
        var table = Table(variable);
        var wrong = new List<string>();
        int named = 0;
        for (int id = KeyboardKeys.Count; id < 0xd0; id++)
        {
            if (string.IsNullOrEmpty(table.GetKeyName(id))) continue;
            named++;
            if (id is not (> 0xc8 and < 0xd0 or > 0x91 and < 0xb3) && !Ms2.Formats.Options.WheelKeys.IsWheelKey(id)) wrong.Add($"id 0x{id:x} \"{table.GetKeyName(id)}\" is neither a mouse nor a pad id");
            if (KeyboardKeys.PhysicalKeyName(id) != null || KeyboardKeys.NiName(id) != null) wrong.Add($"id 0x{id:x} has a keyboard key");
        }
        foreach (var b in table.SnapshotBindings())
            if (b.Key >= KeyboardKeys.Count && b.Code != 0)
                wrong.Add($"default binding of id 0x{b.Key:x} \"{table.GetKeyName(b.Key)}\" (action {b.Code}) is not read by the keyboard path");
        Assert.That(named, Is.GreaterThanOrEqualTo(30), "mouse and pad ids the data names");
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryDefaultKeyboardBindingHasItsPhysicalKey(string variable)
    {
        var table = Table(variable);
        var unmapped = new List<string>();
        int bound = 0;
        foreach (var b in table.SnapshotBindings())
        {
            if (b.Code == 0 || b.Key >= KeyboardKeys.Count) continue;
            bound++;
            if (KeyboardKeys.PhysicalKeyName(b.Key) == null) unmapped.Add($"id {b.Key} \"{table.GetKeyName(b.Key)}\" bound to {b.Code}");
        }
        Assert.That(unmapped, Is.Empty, string.Join("\n", unmapped));
        Assert.That(bound, Is.GreaterThan(30), "the default table binds keyboard keys");
    }

    [TestCase(0x7a, "Pageup"), TestCase(0x7f, "Pagedown"), TestCase(0x55, "F11"), TestCase(0x56, "F12"), TestCase(0x6b, "Ctrl"),
     TestCase(0x76, "Alt"), TestCase(0x6a, "KpEnter"), TestCase(0x75, "Print"), TestCase(0x77, "Pause"), TestCase(0x79, "Up"),
     TestCase(0x7e, "Down"), TestCase(0x82, "Meta"), TestCase(0x1c, "Enter"), TestCase(0x2a, "Shift"), TestCase(0x36, "Shift")]
    public void KeysThatAreNotTheirDirectInputCode(int id, string key) => Assert.That(KeyboardKeys.PhysicalKeyName(id), Is.EqualTo(key));

    [TestCase(0), TestCase(0x54), TestCase(0x91), TestCase(0xc7), TestCase(0xc9), TestCase(0xcb), TestCase(0xcd), TestCase(0xcf), TestCase(0x9d), TestCase(0xb8), TestCase(-1), TestCase(0x1000)]
    public void NoKeyboardKeyMeansNothing(int id) => Assert.That(KeyboardKeys.PhysicalKeyName(id), Is.Null);
}
