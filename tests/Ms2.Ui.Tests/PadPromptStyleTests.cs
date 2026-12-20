using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The pad prompt style (GitHub issue #241): the client picks the icon set from the connected pad (GetPadKindName); the player can pick
/// the Xbox or the PlayStation set instead. Every glyph of both sets has to exist in the data, and each style has to draw, for every
/// button the pad reads, the glyph of that same button in the chosen set.
/// </summary>
[DataFixture]
public class PadPromptStyleTests
{
    const int FirstPadKey = GamePadKeys.DpadUp, LastPadKey = 0xb2;

    // the SDL JoyButton index of the button an icon shows, per layout (as PadInputTests: Godot 0 south, 1 east, 2 west, 3 north)
    static int ButtonOfIcon(string layout, string icon) => (layout, icon) switch
    {
        ("xbox", "a") => 0, ("xbox", "b") => 1, ("xbox", "x") => 2, ("xbox", "y") => 3,
        ("dual", "b") => 0, ("dual", "x") => 1, ("dual", "a") => 2, ("dual", "y") => 3,
        (_, "back") => 4, (_, "start") => 6, (_, "fa") => 7, (_, "fb") => 8, (_, "lb") => 9, (_, "rb") => 10,
        (_, "dup") => 11, (_, "ddown") => 12, (_, "dleft") => 13, (_, "dright") => 14,
        (_, "lt" or "rt" or "lsleft" or "lsright" or "lsup" or "lsdown" or "rsleft" or "rsright" or "rsup" or "rsdown") => -1,   // axes
        (_, "x1h0" or "x1h1" or "x1v0" or "x1v1" or "x2h0" or "x2h1" or "x2v0" or "x2v1") => -1,
        _ => -2,
    };

    static KeyTable Keys(int kind, PadPromptStyle? style)
    {
        var k = new KeyTable(new PackSet(DataSets.Dir()), "en");
        k.PadFeature = () => true;
        k.PadKind = () => kind;
        if (style is { } s) k.PadStyle = () => s;
        return k;
    }

    static (string layout, string icon) IconOf(string html)
    {
        var m = System.Text.RegularExpressions.Regex.Match(html, "export_icon_key_(xbox|dual)_([a-z0-9]+)");
        Assert.That(m.Success, Is.True, html);
        return (m.Groups[1].Value, m.Groups[2].Value);
    }

    static string ExpectedLayout(PadPromptStyle style, int kind) => style switch
    {
        PadPromptStyle.Xbox => "xbox",
        PadPromptStyle.PlayStation => "dual",
        _ => kind == PadKinds.Dual ? "dual" : "xbox",
    };

    // The client's own table names eight analog-axis keys (0xab..0xb2, export_icon_key_{xbox,dual}_x1h0 .. x2v1) that neither set exports
    // (no key row or default binds them, so nothing draws them): the same gap in both sets, so the style changes nothing for them and
    // there is no generic glyph to fall back to. Every other pad key has its glyph in both sets, so no glyph needs a fallback.
    static readonly string[] AxisKeysWithoutArt = { "x1h0", "x1h1", "x1v0", "x1v1", "x2h0", "x2h1", "x2v0", "x2v1" };

    [Test]
    [GameData]
    public void BothSetsExportEveryGlyphOfEveryPadKey()
    {
        var packs = new PackSet(DataSets.Dir());
        var entry = packs.List("Resource/Gfx").FirstOrDefault(e => System.IO.Path.GetFileNameWithoutExtension(e).Equals("component_v1", StringComparison.OrdinalIgnoreCase));
        Assert.That(entry, Is.Not.Null, "component_v1");
        var lib = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", entry));
        var names = new HashSet<string>(lib.Exports.Values.Concat(lib.SymbolClasses.Values), StringComparer.OrdinalIgnoreCase);
        var missing = new List<string>();
        int checkedIcons = 0;
        foreach (int kind in new[] { PadKinds.XInput, PadKinds.Dual })
        {
            var k = Keys(kind, null);
            for (int key = FirstPadKey; key <= LastPadKey; key++)
            {
                if (!KeyTable.IsGamepadKey(key)) continue;
                string html = k.GetKeyName(key);
                if (html.Length == 0) continue;
                var (_, icon) = IconOf(html);
                foreach (string layout in new[] { "xbox", "dual" })
                {
                    checkedIcons++;
                    if (!names.Contains($"export_icon_key_{layout}_{icon}")) missing.Add($"{layout}_{icon} (key {key:x})");
                }
            }
        }
        TestContext.Out.WriteLine($"glyphs checked {checkedIcons}, missing from a set: [{string.Join(",", missing)}]");
        Assert.That(checkedIcons, Is.GreaterThan(60));
        var expected = new List<string>();
        foreach (int kind in new[] { PadKinds.XInput, PadKinds.Dual })
            for (int key = 0xab; key <= 0xb2; key++)
                foreach (string layout in new[] { "xbox", "dual" })
                    expected.Add($"{layout}_{AxisKeysWithoutArt[key - 0xab]} (key {key:x})");
        Assert.That(missing, Is.EquivalentTo(expected), "only the analog-axis keys lack art, in both sets alike");
    }

    // Style -> glyph for every pad key in each style and each pad: the glyph is of the chosen set, and it shows the button the pad
    // reads for the key (the face buttons change letter, the Xbox "a" and the PlayStation "b" being the south button)
    [TestCase(PadKinds.XInput, PadPromptStyle.Auto)]
    [TestCase(PadKinds.XInput, PadPromptStyle.Xbox)]
    [TestCase(PadKinds.XInput, PadPromptStyle.PlayStation)]
    [TestCase(PadKinds.Dual, PadPromptStyle.Auto)]
    [TestCase(PadKinds.Dual, PadPromptStyle.Xbox)]
    [TestCase(PadKinds.Dual, PadPromptStyle.PlayStation)]
    [TestCase(PadKinds.None, PadPromptStyle.Auto)]
    [TestCase(PadKinds.None, PadPromptStyle.PlayStation)]
    [GameData]
    public void EveryPadKeyDrawsTheGlyphOfItsButtonInTheChosenSet(int kind, PadPromptStyle style)
    {
        var k = Keys(kind, style);
        var baseline = Keys(kind, null);
        string layoutWanted = ExpectedLayout(style, kind);
        var bad = new List<string>();
        int seen = 0;
        for (int key = FirstPadKey; key <= LastPadKey; key++)
        {
            if (!KeyTable.IsGamepadKey(key)) continue;
            string html = k.GetKeyName(key);
            if (html.Length == 0) continue;
            seen++;
            var (layout, icon) = IconOf(html);
            var (_, baseIcon) = IconOf(baseline.GetKeyName(key));
            if (layout != layoutWanted) bad.Add($"key {key:x}: {layout}_{icon}, wanted the {layoutWanted} set");
            if (key <= GamePadKeys.Select)
            {
                int shown = ButtonOfIcon(layout, icon), read = GamePadKeys.ButtonOfKey(key, kind);
                if (shown != read) bad.Add($"key {key:x}: reads JoyButton {read}, {layout}_{icon} draws {shown}");
            }
            else if (icon != baseIcon) bad.Add($"key {key:x}: {icon} for the stick direction, the client names {baseIcon} in both sets");
            if (style == PadPromptStyle.Auto && html != baseline.GetKeyName(key)) bad.Add($"key {key:x}: Auto differs from the client's prompt");
        }
        Assert.That(seen, Is.GreaterThan(30));
        Assert.That(bad, Is.Empty);
    }

    // The combo keys (two buttons) translate each part
    [TestCase(PadKinds.XInput, PadPromptStyle.PlayStation, "dual")]
    [TestCase(PadKinds.Dual, PadPromptStyle.Xbox, "xbox")]
    [GameData]
    public void EveryBoundComboDrawsBothButtonsInTheChosenSet(int kind, PadPromptStyle style, string layout)
    {
        var k = Keys(kind, style);
        Assert.That(k.LoadDefaultPadKeys(kind), Is.True);
        var bound = new List<int>();
        k.GetBoundPadKeys(bound);
        int combos = 0;
        foreach (int key in bound)
        {
            var parts = key > 0xf00000 ? new[] { ((key >> 8) & 0xff) + 0x91, (key & 0xff) + 0x91 } : new[] { key };
            if (parts.Length > 1) combos++;
            var icons = System.Text.RegularExpressions.Regex.Matches(k.GetKeyName(key), "export_icon_key_(xbox|dual)_([a-z0-9]+)");
            Assert.That(icons.Count, Is.EqualTo(parts.Length), $"icons of key {key:x}");
            for (int i = 0; i < parts.Length; i++)
            {
                Assert.That(icons[i].Groups[1].Value, Is.EqualTo(layout), $"key {key:x} part {i}");
                int shown = ButtonOfIcon(layout, icons[i].Groups[2].Value), read = GamePadKeys.ButtonOfKey(parts[i], kind);
                Assert.That(shown, Is.EqualTo(read), $"key {key:x} part {parts[i]:x}");
            }
        }
        Assert.That(combos, Is.GreaterThan(5), "the default pad table's combo rows");
    }

    // The face buttons by name, so a wrong table cannot agree with itself: the south button is the Cross / A, the east the Circle / B
    [Test]
    [GameData]
    public void FaceButtonsKeepTheirPlaceWhenTheStyleChangesTheSet()
    {
        // an Xbox pad with the PlayStation style: the south (slot a) is the Cross = dual_b, the east (b) the Circle = dual_x
        var xp = Keys(PadKinds.XInput, PadPromptStyle.PlayStation);
        Assert.That(xp.GetKeyName(GamePadKeys.South), Does.StartWith("<Img Src='export_icon_key_dual_b'"));
        Assert.That(xp.GetKeyName(GamePadKeys.East), Does.StartWith("<Img Src='export_icon_key_dual_x'"));
        Assert.That(xp.GetKeyName(GamePadKeys.West), Does.StartWith("<Img Src='export_icon_key_dual_a'"));
        Assert.That(xp.GetKeyName(GamePadKeys.North), Does.StartWith("<Img Src='export_icon_key_dual_y'"));
        // a PlayStation pad with the Xbox style: its south button reads slot 0x9d (the dual set's b = Cross) and draws A
        var dp = Keys(PadKinds.Dual, PadPromptStyle.Xbox);
        Assert.That(dp.GetKeyName(GamePadKeys.KeyOfButton(0, PadKinds.Dual)), Does.StartWith("<Img Src='export_icon_key_xbox_a'"));
        Assert.That(dp.GetKeyName(GamePadKeys.KeyOfButton(1, PadKinds.Dual)), Does.StartWith("<Img Src='export_icon_key_xbox_b'"));
        Assert.That(dp.GetKeyName(GamePadKeys.KeyOfButton(2, PadKinds.Dual)), Does.StartWith("<Img Src='export_icon_key_xbox_x'"));
        Assert.That(dp.GetKeyName(GamePadKeys.KeyOfButton(3, PadKinds.Dual)), Does.StartWith("<Img Src='export_icon_key_xbox_y'"));
        // the style is a prompt and nothing else: the buttons are read as before
        Assert.That(GamePadKeys.KeyOfButton(0, PadKinds.XInput), Is.EqualTo(GamePadKeys.South));
        Assert.That(GamePadKeys.KeyOfButton(0, PadKinds.Dual), Is.EqualTo(GamePadKeys.East));
    }

    // Auto = the client: an XInput / Xbox / Steam pad name gives the Xbox set, any other pad the PlayStation set, no pad the keyboard
    [TestCase("Xbox 360 Controller", PadKinds.XInput)]
    [TestCase("Microsoft X-Box One pad", PadKinds.XInput)]
    [TestCase("XInput Gamepad", PadKinds.XInput)]
    [TestCase("Steam Virtual Gamepad", PadKinds.XInput)]
    [TestCase("PS4 Controller", PadKinds.Dual)]
    [TestCase("PS5 Controller", PadKinds.Dual)]
    [TestCase("DualSense Wireless Controller", PadKinds.Dual)]
    [TestCase("Generic USB Joystick", PadKinds.Dual)]
    public void AutoFollowsThePadsName(string name, int kind)
    {
        int detected = PadKinds.IsXInputName(name) ? PadKinds.XInput : PadKinds.Dual;
        Assert.That(detected, Is.EqualTo(kind));
        Assert.That(PadPrompts.Effective(PadPromptStyle.Auto, detected), Is.EqualTo(kind), "Auto leaves the pad's kind");
        Assert.That(PadPrompts.Layout(PadPromptStyle.Auto, detected), Is.EqualTo(PadKinds.KindName(kind)));
    }

    [Test]
    public void StyleOverridesThePadKindOnlyWhileAPadIsConnected()
    {
        foreach (int kind in new[] { PadKinds.XInput, PadKinds.Dual, PadKinds.Steam })
        {
            Assert.That(PadPrompts.Effective(PadPromptStyle.Xbox, kind), Is.EqualTo(PadKinds.XInput));
            Assert.That(PadPrompts.Effective(PadPromptStyle.PlayStation, kind), Is.EqualTo(PadKinds.Dual));
            Assert.That(PadPrompts.Effective(PadPromptStyle.Auto, kind), Is.EqualTo(kind));
        }
        foreach (var style in new[] { PadPromptStyle.Auto, PadPromptStyle.Xbox, PadPromptStyle.PlayStation })
            Assert.That(PadPrompts.Effective(style, PadKinds.None), Is.EqualTo(PadKinds.None), "a keyboard player keeps the keyboard sheet");
        Assert.That(PadKinds.InputDeviceName(PadPrompts.Effective(PadPromptStyle.PlayStation, PadKinds.XInput), false), Is.EqualTo("dualshock"));
        Assert.That(PadKinds.InputDeviceName(PadPrompts.Effective(PadPromptStyle.Xbox, PadKinds.Dual), false), Is.EqualTo("xbox"));
        Assert.That(PadKinds.InputDeviceName(PadPrompts.Effective(PadPromptStyle.PlayStation, PadKinds.None), false), Is.EqualTo("keyboard"));
    }

    // The lookup is switch expressions over string literals and a returned input: nothing is allocated per call
    [Test]
    public void StyleLookupAllocatesNothing()
    {
        string sink = null;
        void Lookups()
        {
            sink = PadPrompts.IconName("xbox", "dual", "a");
            sink = PadPrompts.IconName("dual", "xbox", "lb");
            sink = PadPrompts.Layout(PadPromptStyle.PlayStation, PadKinds.XInput);
        }
        for (int i = 0; i < 2000; i++) Lookups();   // past the first-call and tiering costs
        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) Lookups();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0));
        Assert.That(sink, Is.EqualTo("dual"));
    }
}
