using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The pad prompt style (GitHub issue #241): the client picks the icon set from the connected pad (GetPadKindName) and draws every face button
/// as the same dot cluster; the player can pick the Kenney Input Prompts Xbox or PlayStation glyphs instead (A/B/X/Y, cross/circle/square/triangle).
/// Each style has to draw, for every button the pad reads, the glyph of that same button, every glyph needs its file (imported at the size the text
/// image path assumes, the pack's licence beside them), and a button without a Kenney glyph keeps the data's.
/// </summary>
[DataFixture]
public class PadPromptStyleTests
{
    const int FirstPadKey = GamePadKeys.DpadUp, LastPadKey = 0xb2;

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

    // the SDL JoyButton index of the button a Kenney glyph shows (its file name without the set's prefix); -1 for an axis
    static int ButtonOfGlyph(string stem) => stem switch
    {
        "xbox_button_a" or "playstation_button_cross" => 0,
        "xbox_button_b" or "playstation_button_circle" => 1,
        "xbox_button_x" or "playstation_button_square" => 2,
        "xbox_button_y" or "playstation_button_triangle" => 3,
        "xbox_button_view" or "playstation5_button_create" => 4,
        "xbox_button_menu" or "playstation5_button_options" => 6,
        "xbox_ls" or "playstation_button_l3" => 7,
        "xbox_rs" or "playstation_button_r3" => 8,
        "xbox_lb" or "playstation_trigger_l1" => 9,
        "xbox_rb" or "playstation_trigger_r1" => 10,
        "xbox_dpad_up" or "playstation_dpad_up" => 11,
        "xbox_dpad_down" or "playstation_dpad_down" => 12,
        "xbox_dpad_left" or "playstation_dpad_left" => 13,
        "xbox_dpad_right" or "playstation_dpad_right" => 14,
        "xbox_lt" or "playstation_trigger_l2" or "xbox_rt" or "playstation_trigger_r2" => -1,
        _ when stem.Contains("_stick_") => -1,
        _ => -2,
    };

    static string KenneyDirOnDisk(string folder) => System.IO.Path.Combine(RepoRoot(), "game", "ui", "pad_prompts", folder);

    static string RepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "game", "project.godot"))) dir = System.IO.Path.GetDirectoryName(dir);
        Assert.That(dir, Is.Not.Null, "repo root");
        return dir;
    }

    // The key table's pad key names, as the data names them: the d-pad, shoulders, face buttons, stick presses, start / back, sticks
    static readonly string[] PadNames =
    {
        "dup", "ddown", "dleft", "dright", "lb", "lt", "rb", "rt", "y", "a", "x", "b", "fa", "fb", "start", "back",
        "lsleft", "lsright", "lsup", "lsdown", "rsleft", "rsright", "rsup", "rsdown",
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

    // Style -> glyph for every pad key in each style and each pad: Original is the client's prompt; Xbox and PlayStation draw the Kenney glyph of
    // the button the pad reads for the key (the face buttons change by slot: the Xbox "a" and the PlayStation "b" are the south button)
    [TestCase(PadKinds.XInput, PadPromptStyle.Original)]
    [TestCase(PadKinds.XInput, PadPromptStyle.Xbox)]
    [TestCase(PadKinds.XInput, PadPromptStyle.PlayStation)]
    [TestCase(PadKinds.Dual, PadPromptStyle.Original)]
    [TestCase(PadKinds.Dual, PadPromptStyle.Xbox)]
    [TestCase(PadKinds.Dual, PadPromptStyle.PlayStation)]
    [TestCase(PadKinds.None, PadPromptStyle.Original)]
    [TestCase(PadKinds.None, PadPromptStyle.PlayStation)]
    [GameData]
    public void EveryPadKeyDrawsTheGlyphOfItsButtonInTheChosenStyle(int kind, PadPromptStyle style)
    {
        var k = Keys(kind, style);
        var baseline = Keys(kind, null);
        var bad = new List<string>();
        int seen = 0, kenney = 0, fallback = 0;
        for (int key = FirstPadKey; key <= LastPadKey; key++)
        {
            if (!KeyTable.IsGamepadKey(key)) continue;
            string html = k.GetKeyName(key);
            if (html.Length == 0) continue;
            seen++;
            var m = System.Text.RegularExpressions.Regex.Match(html, "export_icon_key_(xbox|dual|kxbox|kps)_([a-z0-9_]+)");
            Assert.That(m.Success, Is.True, html);
            string layout = m.Groups[1].Value, icon = m.Groups[2].Value;
            var (_, baseIcon) = IconOf(baseline.GetKeyName(key));
            if (style == PadPromptStyle.Original)
            {
                if (html != baseline.GetKeyName(key)) bad.Add($"key {key:x}: Original differs from the client's prompt");
                if (layout != (kind == PadKinds.Dual ? "dual" : "xbox")) bad.Add($"key {key:x}: Original draws {layout}");
                continue;
            }
            string wantedLayout = style == PadPromptStyle.Xbox ? "kxbox" : "kps";
            if (layout != wantedLayout)
            {
                // a key without a Kenney glyph keeps the data glyph of the pad (only the analog axis names)
                fallback++;
                if (!AxisKeysWithoutArt.Contains(baseIcon)) bad.Add($"key {key:x}: {layout}_{icon} but {baseIcon} has a Kenney glyph");
                if (html != baseline.GetKeyName(key)) bad.Add($"key {key:x}: the fallback is not the data glyph");
                continue;
            }
            kenney++;
            if (!icon.StartsWith(style == PadPromptStyle.Xbox ? "xbox" : "playstation")) bad.Add($"key {key:x}: {icon} is not a glyph of the {style} set");
            if (key <= GamePadKeys.Select)
            {
                int shown = ButtonOfGlyph(icon), read = GamePadKeys.ButtonOfKey(key, kind);
                if (shown != read) bad.Add($"key {key:x}: reads JoyButton {read}, {icon} draws {shown}");
            }
        }
        Assert.That(seen, Is.EqualTo(32));
        if (style != PadPromptStyle.Original) { Assert.That(kenney, Is.EqualTo(24), "d-pad 4, shoulders and triggers 4, face 4, stick presses 2, start and select 2, stick directions 8"); Assert.That(fallback, Is.EqualTo(8), "the eight analog-axis names"); }
        Assert.That(bad, Is.Empty);
    }

    // The combo keys (two buttons) draw each part in the style
    [TestCase(PadKinds.XInput, PadPromptStyle.PlayStation, "kps")]
    [TestCase(PadKinds.Dual, PadPromptStyle.Xbox, "kxbox")]
    [TestCase(PadKinds.XInput, PadPromptStyle.Xbox, "kxbox")]
    [GameData]
    public void EveryBoundComboDrawsBothButtonsInTheChosenStyle(int kind, PadPromptStyle style, string layout)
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
            var icons = System.Text.RegularExpressions.Regex.Matches(k.GetKeyName(key), "export_icon_key_(kxbox|kps)_([a-z0-9_]+)");
            Assert.That(icons.Count, Is.EqualTo(parts.Length), $"icons of key {key:x}");
            for (int i = 0; i < parts.Length; i++)
            {
                Assert.That(icons[i].Groups[1].Value, Is.EqualTo(layout), $"key {key:x} part {i}");
                int shown = ButtonOfGlyph(icons[i].Groups[2].Value), read = GamePadKeys.ButtonOfKey(parts[i], kind);
                Assert.That(shown, Is.EqualTo(read), $"key {key:x} part {parts[i]:x}");
            }
        }
        Assert.That(combos, Is.GreaterThan(5), "the default pad table's combo rows");
    }

    // A combo key (trigger + d-pad) must fit the 1:1 key box in the Kenney styles: the client's own glyphs overflow it and clip the second
    // one (a red sliver of the Kenney d-pad showed). The options key box is 60 units wide; the text field keeps about 2 on each side and the
    // " + " between the glyphs is about 14 wide at the key font, and every image takes its width plus 2 (ImageBox.Advance).
    const int KeyBoxInnerWidth = 56, PlusAndSpaces = 14, KeyBoxHeight = 30;

    [TestCase(PadKinds.XInput, PadPromptStyle.Xbox)]
    [TestCase(PadKinds.XInput, PadPromptStyle.PlayStation)]
    [TestCase(PadKinds.Dual, PadPromptStyle.Xbox)]
    [TestCase(PadKinds.Dual, PadPromptStyle.PlayStation)]
    [GameData]
    public void AComboKeyFitsTheKeyBoxInTheKenneyStyles(int kind, PadPromptStyle style)
    {
        var k = Keys(kind, style);
        Assert.That(k.LoadDefaultPadKeys(kind), Is.True);
        var bound = new List<int>();
        k.GetBoundPadKeys(bound);
        var original = Keys(kind, PadPromptStyle.Original);
        Assert.That(original.LoadDefaultPadKeys(kind), Is.True);
        int combos = 0;
        foreach (int key in bound.Where(b => b > 0xf00000))
        {
            combos++;
            var imgs = System.Text.RegularExpressions.Regex.Matches(k.GetKeyName(key), "<Img Src='(export_icon_key_k[a-z]+_[a-z0-9_]+)' width='(\\d+)' height='(\\d+)' vspace='(-?\\d+)'");
            Assert.That(imgs.Count, Is.EqualTo(2), $"both glyphs of key {key:x} carry a size");
            int advance = 0;
            foreach (System.Text.RegularExpressions.Match m in imgs)
            {
                int w = int.Parse(m.Groups[2].Value), h = int.Parse(m.Groups[3].Value);
                Assert.That(h, Is.LessThanOrEqualTo(KeyBoxHeight), $"key {key:x} glyph height");
                Assert.That(w, Is.EqualTo(h), "square");
                advance += w + 2;
            }
            Assert.That(advance + PlusAndSpaces, Is.LessThanOrEqualTo(KeyBoxInnerWidth), $"key {key:x}: two glyphs and the plus fit the key box");
            // the client's own prompt is untouched
            Assert.That(original.GetKeyName(key), Does.Not.Contain("width="), $"Original keeps the client's html for key {key:x}");
        }
        Assert.That(combos, Is.GreaterThan(5));
        // a single key keeps its full size
        Assert.That(k.GetKeyName(GamePadKeys.South), Does.Not.Contain("width="));
    }

    // A combo's smaller glyph sits on the same centre line as a single glyph (its image region is KenneyDrawn tall, vspace -10 for a single one)
    [Test]
    public void TheComboGlyphKeepsTheCentreLineOfASingleGlyph()
    {
        double single = -(PadPrompts.KenneyDrawn - 10) + PadPrompts.KenneyDrawn / 2.0;   // image centre relative to the baseline
        double ascent = (PadPrompts.KenneyDrawn + PadPrompts.ComboVSpace) * (double)PadPrompts.ComboGlyphSize / PadPrompts.KenneyDrawn;
        double combo = -ascent + PadPrompts.ComboGlyphSize / 2.0;
        Assert.That(combo, Is.EqualTo(single).Within(1.0));
    }

    // The face buttons by name, so a wrong table cannot agree with itself: the south button is the Cross / A, the east the Circle / B
    [Test]
    [GameData]
    public void FaceButtonsKeepTheirPlaceWhenTheStyleChangesTheArt()
    {
        // an Xbox pad with the PlayStation style: the south (slot a) is the Cross, the east (b) the Circle
        var xp = Keys(PadKinds.XInput, PadPromptStyle.PlayStation);
        Assert.That(xp.GetKeyName(GamePadKeys.South), Does.StartWith("<Img Src='export_icon_key_kps_playstation_button_cross'"));
        Assert.That(xp.GetKeyName(GamePadKeys.East), Does.StartWith("<Img Src='export_icon_key_kps_playstation_button_circle'"));
        Assert.That(xp.GetKeyName(GamePadKeys.West), Does.StartWith("<Img Src='export_icon_key_kps_playstation_button_square'"));
        Assert.That(xp.GetKeyName(GamePadKeys.North), Does.StartWith("<Img Src='export_icon_key_kps_playstation_button_triangle'"));
        // a PlayStation pad with the Xbox style: its south button reads slot 0x9d (the dual set's b = Cross) and draws A
        var dp = Keys(PadKinds.Dual, PadPromptStyle.Xbox);
        Assert.That(dp.GetKeyName(GamePadKeys.KeyOfButton(0, PadKinds.Dual)), Does.StartWith("<Img Src='export_icon_key_kxbox_xbox_button_a'"));
        Assert.That(dp.GetKeyName(GamePadKeys.KeyOfButton(1, PadKinds.Dual)), Does.StartWith("<Img Src='export_icon_key_kxbox_xbox_button_b'"));
        Assert.That(dp.GetKeyName(GamePadKeys.KeyOfButton(2, PadKinds.Dual)), Does.StartWith("<Img Src='export_icon_key_kxbox_xbox_button_x'"));
        Assert.That(dp.GetKeyName(GamePadKeys.KeyOfButton(3, PadKinds.Dual)), Does.StartWith("<Img Src='export_icon_key_kxbox_xbox_button_y'"));
        // the style is a prompt and nothing else: the buttons are read as before
        Assert.That(GamePadKeys.KeyOfButton(0, PadKinds.XInput), Is.EqualTo(GamePadKeys.South));
        Assert.That(GamePadKeys.KeyOfButton(0, PadKinds.Dual), Is.EqualTo(GamePadKeys.East));
    }

    // Every name the key table uses maps to a Kenney glyph in each style (the face buttons per button), and the glyph's file exists
    [Test]
    public void EveryPadKeyNameMapsToAKenneyGlyphWithAFile()
    {
        foreach (bool ps in new[] { false, true })
        {
            string folder = ps ? "playstation" : "xbox";
            foreach (string name in PadNames)
            {
                string stem = PadPrompts.FaceButtonOfIcon("xbox", name) is var b and >= 0 ? PadPrompts.KenneyFace(ps, b) : PadPrompts.KenneyGlyph(ps, name);
                Assert.That(stem, Is.Not.Null, $"{(ps ? "PlayStation" : "Xbox")} glyph of {name}");
                Assert.That(System.IO.File.Exists(System.IO.Path.Combine(KenneyDirOnDisk(folder), stem + ".svg")), Is.True, $"{folder}/{stem}.svg");
                Assert.That(System.IO.File.Exists(System.IO.Path.Combine(KenneyDirOnDisk(folder), stem + ".svg.import")), Is.True, $"{folder}/{stem}.svg.import (imported at build)");
            }
        }
    }

    // Only the glyphs the table uses are shipped, each imported at the size the text image path draws it, with the pack's licence beside them
    [Test]
    public void OnlyTheUsedGlyphsShipWithTheirLicence()
    {
        foreach (bool ps in new[] { false, true })
        {
            string folder = ps ? "playstation" : "xbox";
            var used = new HashSet<string>();
            foreach (string name in PadNames)
                used.Add(PadPrompts.FaceButtonOfIcon("xbox", name) is var b and >= 0 ? PadPrompts.KenneyFace(ps, b) : PadPrompts.KenneyGlyph(ps, name));
            var shipped = System.IO.Directory.GetFiles(KenneyDirOnDisk(folder), "*.svg").Select(f => System.IO.Path.GetFileNameWithoutExtension(f)).ToList();
            Assert.That(shipped, Is.EquivalentTo(used), $"{folder}: shipped glyphs vs the ones the key table uses");
            foreach (string f in System.IO.Directory.GetFiles(KenneyDirOnDisk(folder), "*.svg.import"))
                Assert.That(System.IO.File.ReadAllText(f), Does.Contain($"svg/scale={PadPrompts.KenneySize / 64.0:0.0###}"), f);
        }
        string licence = System.IO.Path.Combine(RepoRoot(), "game", "ui", "pad_prompts", "License.txt");
        Assert.That(System.IO.File.Exists(licence), Is.True, "the pack's licence file");
        string text = System.IO.File.ReadAllText(licence);
        Assert.That(text, Does.Contain("Creative Commons Zero").And.Contain("Kenney").And.Contain("Input Prompts"));
        // the credits line wherever the project lists third-party assets
        Assert.That(System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "README.md")), Does.Contain("Kenney Input Prompts"));
        // the licence travels with an exported game, as the font's does
        Assert.That(System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "game", "export_presets.cfg")), Does.Contain("ui/pad_prompts/License.txt"));
    }

    // A name the Kenney set lacks (the analog-axis names) keeps the data glyph of the pad, whatever the style
    [TestCase(PadKinds.XInput, PadPromptStyle.Xbox, "xbox")]
    [TestCase(PadKinds.XInput, PadPromptStyle.PlayStation, "xbox")]
    [TestCase(PadKinds.Dual, PadPromptStyle.PlayStation, "dual")]
    [TestCase(PadKinds.Dual, PadPromptStyle.Xbox, "dual")]
    public void AGlyphTheKenneySetLacksFallsBackToTheDataGlyph(int kind, PadPromptStyle style, string layout)
    {
        foreach (string name in AxisKeysWithoutArt)
        {
            var (l, n) = PadPrompts.Glyph(style, kind, name);
            Assert.That((l, n), Is.EqualTo((layout, name)), name);
        }
        Assert.That(PadPrompts.Glyph(style, kind, "unknown"), Is.EqualTo((layout, "unknown")));
    }

    // The exported image name resolves to the glyph file; nothing else does
    [Test]
    public void TheKenneyIconNamesResolveToTheirFiles()
    {
        Assert.That(PadPrompts.KenneyResource("export_icon_key_kxbox_xbox_button_a"), Is.EqualTo("res://ui/pad_prompts/xbox/xbox_button_a.svg"));
        Assert.That(PadPrompts.KenneyResource("export_icon_key_kps_playstation_button_cross"), Is.EqualTo("res://ui/pad_prompts/playstation/playstation_button_cross.svg"));
        Assert.That(PadPrompts.KenneyResource("export_icon_key_xbox_a"), Is.Null);
        Assert.That(PadPrompts.KenneyResource("export_icon_key_dual_b"), Is.Null);
        Assert.That(PadPrompts.KenneyResource(null), Is.Null);
    }

    // Original = the client: an XInput / Xbox / Steam pad name gives the Xbox set, any other pad the PlayStation set, no pad the keyboard
    [TestCase("Xbox 360 Controller", PadKinds.XInput)]
    [TestCase("Microsoft X-Box One pad", PadKinds.XInput)]
    [TestCase("XInput Gamepad", PadKinds.XInput)]
    [TestCase("Steam Virtual Gamepad", PadKinds.XInput)]
    [TestCase("PS4 Controller", PadKinds.Dual)]
    [TestCase("PS5 Controller", PadKinds.Dual)]
    [TestCase("DualSense Wireless Controller", PadKinds.Dual)]
    [TestCase("Generic USB Joystick", PadKinds.Dual)]
    public void OriginalFollowsThePadsName(string name, int kind)
    {
        int detected = PadKinds.IsXInputName(name) ? PadKinds.XInput : PadKinds.Dual;
        Assert.That(detected, Is.EqualTo(kind));
        Assert.That(PadPrompts.Effective(PadPromptStyle.Original, detected), Is.EqualTo(kind), "Original leaves the pad's kind");
        Assert.That(PadPrompts.Glyph(PadPromptStyle.Original, detected, "lb"), Is.EqualTo((PadKinds.KindName(kind), "lb")));
    }

    [Test]
    public void StyleOverridesThePadKindOnlyWhileAPadIsConnected()
    {
        foreach (int kind in new[] { PadKinds.XInput, PadKinds.Dual, PadKinds.Steam })
        {
            Assert.That(PadPrompts.Effective(PadPromptStyle.Xbox, kind), Is.EqualTo(PadKinds.XInput));
            Assert.That(PadPrompts.Effective(PadPromptStyle.PlayStation, kind), Is.EqualTo(PadKinds.Dual));
            Assert.That(PadPrompts.Effective(PadPromptStyle.Original, kind), Is.EqualTo(kind));
        }
        foreach (var style in new[] { PadPromptStyle.Original, PadPromptStyle.Xbox, PadPromptStyle.PlayStation })
            Assert.That(PadPrompts.Effective(style, PadKinds.None), Is.EqualTo(PadKinds.None), "a keyboard player keeps the keyboard sheet");
        Assert.That(PadKinds.InputDeviceName(PadPrompts.Effective(PadPromptStyle.PlayStation, PadKinds.XInput), false), Is.EqualTo("dualshock"));
        Assert.That(PadKinds.InputDeviceName(PadPrompts.Effective(PadPromptStyle.Xbox, PadKinds.Dual), false), Is.EqualTo("xbox"));
        Assert.That(PadKinds.InputDeviceName(PadPrompts.Effective(PadPromptStyle.PlayStation, PadKinds.None), false), Is.EqualTo("keyboard"));
    }

    // The lookup is switch expressions over string literals and returned inputs: nothing is allocated per call
    [Test]
    public void StyleLookupAllocatesNothing()
    {
        string sink = null;
        void Lookups()
        {
            sink = PadPrompts.Glyph(PadPromptStyle.PlayStation, PadKinds.XInput, "a").Name;
            sink = PadPrompts.Glyph(PadPromptStyle.Xbox, PadKinds.Dual, "lb").Name;
            sink = PadPrompts.Glyph(PadPromptStyle.Xbox, PadKinds.Dual, "x1h0").Layout;
            sink = PadPrompts.Glyph(PadPromptStyle.Original, PadKinds.XInput, "a").Layout;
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
        Assert.That(sink, Is.EqualTo("xbox"));
    }
}
