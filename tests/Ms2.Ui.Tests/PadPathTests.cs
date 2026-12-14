using Ms2.Formats.Pack;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// GitHub issue #128: every way a pad reaches the game, from the physical button to the action and the prompt icon. A pad SDL knows
/// comes positional (Godot 4.8 drivers/sdl/joypad_sdl.cpp, the gamepad path); a pad it does not know comes as raw numbers
/// (Input::joy_button with no mapping), DirectInput's order for a DualShock or DualSense (0 Square, 1 Cross, 2 Circle, 3 Triangle),
/// which <see cref="PadMapping"/> maps on Windows. The kind follows the names of the connected pads (<see cref="PadKindCache"/>), the
/// key table the kind's pad file (at the login, or the pad row check when the pad came on later). Ids and structure only.
/// </summary>
[DataFixture]
public class PadPathTests
{
    static KeyTable Keys() => new(new PackSet(DataSets.Dir()), "en");

    const long Jump = 0x493e1, Interact = 0x493e2, Triangle300033 = 0x49401, Cancel = 0x49409;

    // the physical face buttons by place: bottom (Cross / A), right (Circle / B), left (Square / X), top (Triangle / Y); both pad
    // files give them jump, cancel, interact, 300033, and the icons draw the place (dual: a left, b bottom, x right, y top)
    static readonly string[] Places = { "bottom", "right", "left", "top" };
    static readonly long[] PlaceAction = { Jump, Cancel, Interact, Triangle300033 };
    static readonly string[] DualIcon = { "b", "x", "a", "y" }, XboxIcon = { "a", "b", "x", "y" };

    // the raw button number of each place: SDL's positional order (a known pad), DirectInput's DualShock order, XInput's order
    static readonly int[] Positional = { 0, 1, 2, 3 }, DualShockRaw = { 1, 2, 0, 3 }, XInputRaw = { 0, 1, 2, 3 };

    public enum Os { Windows, Linux }

    public static readonly object[] Paths =
    {
        // name(s) of the connected pads (pad 0 first), Godot knows pad 0, the OS, pad 0's raw order, the kind and icons wanted
        new object[] { "DualShock 4, USB or Bluetooth, SDL's HIDAPI or DirectInput row", new[] { "PS4 Controller" }, true, Os.Windows, Positional, "dual" },
        new object[] { "DualSense, SDL's HIDAPI or DirectInput row", new[] { "PS5 Controller" }, true, Os.Windows, Positional, "dual" },
        new object[] { "DualShock 4 SDL does not know (a clone)", new[] { "Wireless Controller" }, false, Os.Windows, DualShockRaw, "dual" },
        new object[] { "DualSense SDL does not know", new[] { "DualSense Wireless Controller" }, false, Os.Windows, DualShockRaw, "dual" },
        new object[] { "DualShock 4 on Linux (hid-playstation, SDL's evdev mapping)", new[] { "Sony Interactive Entertainment Wireless Controller" }, true, Os.Linux, Positional, "dual" },
        new object[] { "Xbox pad (XInput)", new[] { "Xbox Series X Controller" }, true, Os.Windows, Positional, "xbox" },
        new object[] { "DualShock 4 through DS4Windows (an Xbox 360 pad)", new[] { "Xbox 360 Controller" }, true, Os.Windows, XInputRaw, "xbox" },
        new object[] { "DS4Windows with the DualShock 4 still shown", new[] { "PS4 Controller", "Xbox 360 Controller" }, true, Os.Windows, Positional, "xbox" },
        new object[] { "PlayStation pad through Steam Input", new[] { "Steam Virtual Gamepad" }, true, Os.Windows, Positional, "xbox" },
        new object[] { "Xbox pad Godot does not know (raw XInput order)", new[] { "Xbox One Wired Controller" }, false, Os.Windows, XInputRaw, "xbox" },
    };

    /// <summary>The JoyButton Godot gives for raw button <paramref name="raw"/> of pad 0: the raw number for a pad with no mapping,
    /// else the mapping line's output (SDL names: a 0, b 1, x 2, y 3, back 4, guide 5, start 6, leftstick 7, rightstick 8,
    /// leftshoulder 9, rightshoulder 10; Input::_get_mapped_button_event).</summary>
    static int JoyButtonOf(string mappingLine, int raw)
    {
        if (mappingLine == null) return raw;
        string[] names = { "a", "b", "x", "y", "back", "guide", "start", "leftstick", "rightstick", "leftshoulder", "rightshoulder" };
        foreach (string entry in mappingLine.Split(',').Skip(2))
        {
            var parts = entry.Split(':');
            if (parts.Length == 2 && parts[1] == "b" + raw) return System.Array.IndexOf(names, parts[0]);
        }
        return -1;
    }

    /// <summary>The mapping pad 0 ends with: none for a known pad (SDL maps it), <see cref="PadMapping.DualShockLine"/> when
    /// <see cref="PadMapping.NeedsDualShockMapping"/> says so, else none (raw numbers).</summary>
    static string MappingOf(bool known, Os os, string name) =>
        known ? null : PadMapping.NeedsDualShockMapping(known, os == Os.Windows, "guid", name) ? PadMapping.DualShockLine("guid", name) : null;

    static int PhysicalJoyButton(bool known, Os os, string name, int[] rawOrder, int place) =>
        known ? Positional[place] : JoyButtonOf(MappingOf(known, os, name), rawOrder[place]);

    // the login with the pad on: the kind's pad file; or the pad turned on later over the Xbox rows a login with no pad saved
    [TestCaseSource(nameof(Paths))]
    [GameData]
    public void EveryPathGivesThePlacesActionAndIcon(string path, string[] names, bool known, Os os, int[] rawOrder, string layout)
    {
        foreach (bool padOnLater in new[] { false, true })
        {
            int kind = new PadKindCache(() => names).Kind;
            Assert.That(PadKinds.KindName(kind), Is.EqualTo(layout), $"{path}: kind");
            var k = Keys();
            k.Apply(UiFixture.NewCharacterKeyTable(), () => padOnLater ? PadKinds.None : kind);
            if (padOnLater) k.LoadDefaultPadKeysIfUnset(kind);
            k.PadFeature = () => true;
            k.PadKind = () => kind;
            for (int place = 0; place < 4; place++)
            {
                string at = $"{path}{(padOnLater ? ", pad on later" : "")}: the {Places[place]} button";
                int button = PhysicalJoyButton(known, os, names[0], rawOrder, place);
                int key = GamePadKeys.KeyOfButton(button, kind);
                Assert.That(k.GetKeyAction(key), Is.EqualTo(PlaceAction[place]), $"{at} (JoyButton {button}, key {key:x}) action");
                string icon = (layout == "dual" ? DualIcon : XboxIcon)[place];
                Assert.That(k.GetKeyName(k.FindKeyByActionAndPriority(PlaceAction[place], 2)),
                    Does.StartWith($"<Img Src='export_icon_key_{layout}_{icon}'"), $"{at}: the prompt of its action draws it");
            }
        }
    }

    // the rest of an unknown DualShock's buttons: L1/R1 raw 4/5, Share 8, Options 9, L3/R3 10/11 reach their key slots
    [TestCase(4, GamePadKeys.L1)]
    [TestCase(5, GamePadKeys.R1)]
    [TestCase(8, GamePadKeys.Select)]
    [TestCase(9, GamePadKeys.Start)]
    [TestCase(10, GamePadKeys.LeftStick)]
    [TestCase(11, GamePadKeys.RightStick)]
    public void UnknownDualShockOtherButtonsReachTheirKeys(int raw, int key) =>
        Assert.That(GamePadKeys.KeyOfButton(JoyButtonOf(MappingOf(false, Os.Windows, "Wireless Controller"), raw), PadKinds.Dual), Is.EqualTo(key));

    [TestCase(true, true, "guid", "PS4 Controller", false, PadMapping.Sdl)]
    [TestCase(false, true, "guid", "Wireless Controller", true, PadMapping.DualShock)]
    [TestCase(false, true, "guid", "Xbox One Wired Controller", false, PadMapping.Raw)]
    [TestCase(false, false, "guid", "Wireless Controller", false, PadMapping.Raw)]
    [TestCase(false, true, "", "", false, PadMapping.Raw)]                      // no GUID: a row with an empty uid would match every empty joypad slot
    [TestCase(false, true, "", "Wireless Controller", false, PadMapping.Raw)]
    public void OnlyUnknownNonXInputPadsOnWindowsGetTheDualShockRow(bool known, bool windows, string guid, string name, bool mapped, string mapping)
    {
        Assert.That(PadMapping.NeedsDualShockMapping(known, windows, guid, name), Is.EqualTo(mapped));
        Assert.That(PadMapping.MappingOf(known, windows, guid, name), Is.EqualTo(mapping));
    }

    [Test]
    public void TheMappingLineKeepsThePadsName()
    {
        Assert.That(PadMapping.DualShockLine("0300abcd", "Pad, Wireless"), Does.StartWith("0300abcd,Pad  Wireless,a:b1,b:b2,"));
        Assert.That(PadMapping.DualShockLine("0300abcd", ""), Does.StartWith("0300abcd,DirectInput pad,"));
    }

    [Test]
    public void TheConnectLineNamesThePadButNotItsSerial()
    {
        string line = PadMapping.ConnectLine(0, "Wireless Controller", "0300abcd", false,
            new[] { ("raw_name", "Wireless Controller"), ("vendor_id", "1356"), ("product_id", "2508"), ("serial_number", "aa:bb") },
            PadKinds.Dual, PadMapping.DualShock);
        Assert.That(line, Is.EqualTo("pad 0 connected: name='Wireless Controller' guid=0300abcd known=no "
            + "info={raw_name=Wireless Controller, vendor_id=1356, product_id=2508, serial_number} kind=dual mapping=dualshock-raw-order"));
    }

    // the two pad files differ only by the face buttons' layout: the face keys 0x9b-0x9d and their combos with the three held
    // shoulder buttons (0xf005/0xf006/0xf008 with 0x0a-0x0c), on every data set
    [Test]
    [GameData]
    public void ThePadFilesDifferOnlyInTheFaceButtons() =>
        Assert.That(Keys().PadLayoutKeys(), Is.EquivalentTo(new[] { GamePadKeys.South, GamePadKeys.West, GamePadKeys.East,
            0xf0050a, 0xf0050b, 0xf0050c, 0xf0060a, 0xf0060b, 0xf0060c, 0xf0080a, 0xf0080b, 0xf0080c }));
}
