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

    static KeyTable Keys(int kind, PadPromptStyle? style, PadModel model = PadModel.None)
    {
        var k = new KeyTable(new PackSet(DataSets.Dir()), "en");
        k.PadFeature = () => true;
        k.PadKind = () => kind;
        if (style is { } s) k.PadStyle = () => s;
        k.PadModelOf = () => model;
        return k;
    }

    // The styles that draw Kenney glyphs, the layout each draws its glyphs under (the Switch 2 one draws ZL and ZR from its own files) and the file name prefix
    static readonly PadPromptStyle[] KenneyStyles =
    {
        PadPromptStyle.Xbox, PadPromptStyle.PlayStation, PadPromptStyle.NintendoSwitch, PadPromptStyle.NintendoSwitch2,
        PadPromptStyle.SteamDeck, PadPromptStyle.SteamController,
    };

    static string LayoutOf(PadPromptStyle style) => style switch
    {
        PadPromptStyle.Xbox => "kxbox", PadPromptStyle.PlayStation => "kps", PadPromptStyle.NintendoSwitch or PadPromptStyle.NintendoSwitch2 => "ksw",
        PadPromptStyle.SteamDeck => "ksd", PadPromptStyle.SteamController => "ksc", _ => throw new ArgumentException(style.ToString()),
    };

    static string PrefixOf(PadPromptStyle style) => style switch
    {
        PadPromptStyle.Xbox => "xbox_", PadPromptStyle.PlayStation => "playstation", PadPromptStyle.NintendoSwitch or PadPromptStyle.NintendoSwitch2 => "switch_",
        PadPromptStyle.SteamDeck => "steamdeck_", PadPromptStyle.SteamController => "steam_", _ => throw new ArgumentException(style.ToString()),
    };

    static bool LayoutFits(PadPromptStyle style, string layout, string icon) =>
        layout == LayoutOf(style) || (style == PadPromptStyle.NintendoSwitch2 && layout == "ksw2" && (icon == "switch_button_zl" || icon == "switch_button_zr"));

    // The face buttons by position (Godot's JoyButton 0 south, 1 east, 2 west, 3 north) in each style, written out by hand so a wrong table cannot agree with itself.
    // A Nintendo pad labels its south button B, its east A, its west Y and its north X (the engine gives SDL's buttons by position, not by label).
    static string[] FaceStems(PadPromptStyle style) => style switch
    {
        PadPromptStyle.Xbox => new[] { "xbox_button_a", "xbox_button_b", "xbox_button_x", "xbox_button_y" },
        PadPromptStyle.PlayStation => new[] { "playstation_button_cross", "playstation_button_circle", "playstation_button_square", "playstation_button_triangle" },
        PadPromptStyle.NintendoSwitch or PadPromptStyle.NintendoSwitch2 => new[] { "switch_button_b", "switch_button_a", "switch_button_y", "switch_button_x" },
        PadPromptStyle.SteamDeck => new[] { "steamdeck_button_a", "steamdeck_button_b", "steamdeck_button_x", "steamdeck_button_y" },
        PadPromptStyle.SteamController => new[] { "steam_button_a", "steam_button_b", "steam_button_x", "steam_button_y" },
        _ => null,
    };

    static (string layout, string icon) IconOf(string html)
    {
        var m = System.Text.RegularExpressions.Regex.Match(html, "export_icon_key_(xbox|dual)_([a-z0-9]+)");
        Assert.That(m.Success, Is.True, html);
        return (m.Groups[1].Value, m.Groups[2].Value);
    }

    // the SDL JoyButton index of the button a Kenney glyph shows (its file name without the set's prefix); -1 for an axis (a trigger or a stick direction)
    static int ButtonOfGlyph(string stem) => stem switch
    {
        "xbox_button_a" or "playstation_button_cross" or "steamdeck_button_a" or "steam_button_a" or "switch_button_b" => 0,
        "xbox_button_b" or "playstation_button_circle" or "steamdeck_button_b" or "steam_button_b" or "switch_button_a" => 1,
        "xbox_button_x" or "playstation_button_square" or "steamdeck_button_x" or "steam_button_x" or "switch_button_y" => 2,
        "xbox_button_y" or "playstation_button_triangle" or "steamdeck_button_y" or "steam_button_y" or "switch_button_x" => 3,
        "xbox_button_view" or "xbox_button_back" or "playstation3_button_select" or "playstation5_button_create" or "playstation4_button_share" or "steamdeck_button_view" or "steam_button_back_icon" or "switch_button_minus" => 4,
        "xbox_button_menu" or "xbox_button_start" or "playstation3_button_start" or "playstation5_button_options" or "playstation4_button_options" or "steamdeck_button_options" or "steam_button_start_icon" or "switch_button_plus" => 6,
        "xbox_ls" or "playstation_button_l3" or "steamdeck_stick_l_press" or "steam_stick_l_press" or "switch_stick_l_press" => 7,
        "xbox_rs" or "playstation_button_r3" or "steamdeck_stick_r_press" or "steam_button_rp" or "switch_stick_r_press" => 8,
        "xbox_lb" or "playstation_trigger_l1" or "steamdeck_button_l1" or "steam_lb" or "switch_button_l" => 9,
        "xbox_rb" or "playstation_trigger_r1" or "steamdeck_button_r1" or "steam_rb" or "switch_button_r" => 10,
        "xbox_dpad_up" or "playstation_dpad_up" or "steamdeck_dpad_up" or "steam_dpad_up" or "switch_dpad_up" => 11,
        "xbox_dpad_down" or "playstation_dpad_down" or "steamdeck_dpad_down" or "steam_dpad_down" or "switch_dpad_down" => 12,
        "xbox_dpad_left" or "playstation_dpad_left" or "steamdeck_dpad_left" or "steam_dpad_left" or "switch_dpad_left" => 13,
        "xbox_dpad_right" or "playstation_dpad_right" or "steamdeck_dpad_right" or "steam_dpad_right" or "switch_dpad_right" => 14,
        "xbox_lt" or "playstation_trigger_l2" or "xbox_rt" or "playstation_trigger_r2" or "steamdeck_button_l2" or "steamdeck_button_r2" or "steam_lt" or "steam_rt"
            or "switch_button_zl" or "switch_button_zr" => -1,
        _ when stem.Contains("_stick_") || stem.StartsWith("steam_pad_") => -1,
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

    // the width table of the game's own glyphs (what a combo key scales from) is the movie's: every export_icon_key_(xbox|dual)_* of component_v1
    [Test]
    [GameData]
    public void TheDataGlyphSizeTableIsTheMoviesOwn()
    {
        var packs = new PackSet(DataSets.Dir());
        var entry = packs.List("Resource/Gfx").FirstOrDefault(e => System.IO.Path.GetFileNameWithoutExtension(e).Equals("component_v1", StringComparison.OrdinalIgnoreCase));
        Assert.That(entry, Is.Not.Null, "component_v1");
        var lib = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", entry));
        var wrong = new List<string>();
        int seen = 0;
        foreach (var (id, name) in lib.Exports.Concat(lib.SymbolClasses))
        {
            var m = System.Text.RegularExpressions.Regex.Match(name, "^export_icon_key_(xbox|dual)_([a-z0-9_]+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!m.Success || !lib.Characters.TryGetValue(id, out var c)) continue;
            seen++;
            string layout = m.Groups[1].Value.ToLowerInvariant(), glyph = m.Groups[2].Value.ToLowerInvariant();
            int w = (int)Math.Round(c.Bounds.W), h = (int)Math.Round(c.Bounds.H);
            if (w != PadPrompts.DataGlyphWidth(layout, glyph) || h != PadPrompts.DataGlyphHeight) wrong.Add($"{layout}_{glyph} is {w}x{h}, table {PadPrompts.DataGlyphWidth(layout, glyph)}x{PadPrompts.DataGlyphHeight}");
        }
        Assert.That(seen, Is.GreaterThan(50), "the glyph exports were found");
        Assert.That(wrong, Is.Empty);
    }

    // Style -> glyph for every pad key in each style and each pad: Original is the client's prompt; every other style draws the Kenney glyph of
    // the button the pad reads for the key (the face buttons change by slot: the Xbox "a" and the PlayStation "b" are the south button)
    [Test]
    [GameData]
    public void EveryPadKeyDrawsTheGlyphOfItsButtonInTheChosenStyle(
        [Values(PadKinds.XInput, PadKinds.Dual, PadKinds.None)] int kind,
        [Values(PadPromptStyle.Original, PadPromptStyle.Xbox, PadPromptStyle.PlayStation, PadPromptStyle.NintendoSwitch, PadPromptStyle.NintendoSwitch2,
            PadPromptStyle.SteamDeck, PadPromptStyle.SteamController, PadPromptStyle.Generic)] PadPromptStyle style)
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
            var m = System.Text.RegularExpressions.Regex.Match(html, "export_icon_key_(xbox|dual|kxbox|kps|ksw2|ksw|ksd|ksc)_([a-z0-9_]+)");
            Assert.That(m.Success, Is.True, html);
            string layout = m.Groups[1].Value, icon = m.Groups[2].Value;
            var (_, baseIcon) = IconOf(baseline.GetKeyName(key));
            if (style == PadPromptStyle.Original)
            {
                if (html != baseline.GetKeyName(key)) bad.Add($"key {key:x}: Original differs from the client's prompt");
                if (layout != (kind == PadKinds.Dual ? "dual" : "xbox")) bad.Add($"key {key:x}: Original draws {layout}");
                continue;
            }
            if (layout is "xbox" or "dual")
            {
                // a key without a Kenney glyph keeps the data glyph of the pad (the analog axis names; Generic is the data glyphs of every key)
                fallback++;
                bool allowed = AxisKeysWithoutArt.Contains(baseIcon) || style == PadPromptStyle.Generic;
                if (!allowed) bad.Add($"key {key:x}: {layout}_{icon} but {baseIcon} has a {style} glyph");
                if (html != baseline.GetKeyName(key)) bad.Add($"key {key:x}: the fallback is not the data glyph");
                continue;
            }
            kenney++;
            if (!LayoutFits(style, layout, icon)) bad.Add($"key {key:x}: {layout}_{icon} is not a glyph of the {style} set");
            if (!icon.StartsWith(PrefixOf(style))) bad.Add($"key {key:x}: {icon} is not a glyph of the {style} set");
            if (key <= GamePadKeys.Select)
            {
                int shown = ButtonOfGlyph(icon), read = GamePadKeys.ButtonOfKey(key, kind);
                if (shown != read) bad.Add($"key {key:x}: reads JoyButton {read}, {icon} draws {shown}");
            }
        }
        Assert.That(seen, Is.EqualTo(32));
        if (style == PadPromptStyle.Generic) { Assert.That(kenney, Is.EqualTo(0), "Generic draws the game's own glyphs only"); Assert.That(fallback, Is.EqualTo(32)); }
        else if (style != PadPromptStyle.Original) { Assert.That(kenney, Is.EqualTo(24), "d-pad 4, shoulders and triggers 4, face 4, stick presses 2, start and select 2, stick directions 8"); Assert.That(fallback, Is.EqualTo(8), "the eight analog-axis names"); }
        Assert.That(bad, Is.Empty);
    }

    // The combo keys (two buttons) draw each part in the style
    [Test]
    [GameData]
    public void EveryBoundComboDrawsBothButtonsInTheChosenStyle(
        [Values(PadKinds.XInput, PadKinds.Dual)] int kind,
        [Values(PadPromptStyle.Xbox, PadPromptStyle.PlayStation, PadPromptStyle.NintendoSwitch, PadPromptStyle.NintendoSwitch2,
            PadPromptStyle.SteamDeck, PadPromptStyle.SteamController)] PadPromptStyle style)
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
            var icons = System.Text.RegularExpressions.Regex.Matches(k.GetKeyName(key), "export_icon_key_(kxbox|kps|ksw2|ksw|ksd|ksc)_([a-z0-9_]+)");
            Assert.That(icons.Count, Is.EqualTo(parts.Length), $"icons of key {key:x}");
            for (int i = 0; i < parts.Length; i++)
            {
                Assert.That(LayoutFits(style, icons[i].Groups[1].Value, icons[i].Groups[2].Value), Is.True, $"key {key:x} part {i}: {icons[i].Value}");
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

    [Test]
    [GameData]
    public void AComboKeyFitsTheKeyBoxInTheKenneyStyles(
        [Values(PadKinds.XInput, PadKinds.Dual)] int kind,
        [Values(PadPromptStyle.Xbox, PadPromptStyle.PlayStation, PadPromptStyle.NintendoSwitch, PadPromptStyle.NintendoSwitch2,
            PadPromptStyle.SteamDeck, PadPromptStyle.SteamController)] PadPromptStyle style)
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
            var imgs = System.Text.RegularExpressions.Regex.Matches(k.GetKeyName(key), "<Img Src='(export_icon_key_k[a-z0-9]+_[a-z0-9_]+)' width='(\\d+)' height='(\\d+)' vspace='(-?\\d+)'");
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

    // Generic draws the game's own glyphs, so a combo's two parts are data glyphs: each keeps its aspect at the combo height and the pair fits the key box like the Kenney ones.
    // Original keeps the client's html (the same clipping as the client).
    [Test]
    [GameData]
    public void AGenericComboFitsTheKeyBoxAndOriginalStaysAsTheClientDrawsIt(
        [Values(PadKinds.XInput, PadKinds.Dual)] int kind,
        [Values(PadPromptStyle.Generic, PadPromptStyle.Auto)] PadPromptStyle style)
    {
        var k = Keys(kind, style, PadModel.Unknown);
        Assert.That(k.LoadDefaultPadKeys(kind), Is.True);
        var bound = new List<int>();
        k.GetBoundPadKeys(bound);
        var original = Keys(kind, PadPromptStyle.Original);
        Assert.That(original.LoadDefaultPadKeys(kind), Is.True);
        string layout = PadKinds.KindName(kind);
        int combos = 0;
        foreach (int key in bound.Where(b => b > 0xf00000))
        {
            combos++;
            string html = k.GetKeyName(key);
            var imgs = System.Text.RegularExpressions.Regex.Matches(html, $"<Img Src='export_icon_key_{layout}_([a-z0-9_]+)'([^>]*)>");
            Assert.That(imgs.Count, Is.EqualTo(2), $"both data glyphs of key {key:x}: {html}");
            int advance = 0;
            foreach (System.Text.RegularExpressions.Match m in imgs)
            {
                var w = System.Text.RegularExpressions.Regex.Match(m.Groups[2].Value, @"width='(\d+)'");
                var h = System.Text.RegularExpressions.Regex.Match(m.Groups[2].Value, @"height='(\d+)'");
                Assert.That(w.Success && h.Success, Is.True, $"key {key:x} {m.Value} carries a size");
                Assert.That(int.Parse(h.Groups[1].Value), Is.EqualTo(PadPrompts.ComboGlyphSize));
                Assert.That(int.Parse(w.Groups[1].Value), Is.EqualTo(PadPrompts.DataComboWidth(layout, m.Groups[1].Value)), $"{m.Groups[1].Value} keeps its aspect");
                advance += int.Parse(w.Groups[1].Value) + 2;
            }
            Assert.That(advance + PlusAndSpaces, Is.LessThanOrEqualTo(KeyBoxInnerWidth), $"key {key:x}: two glyphs and the plus fit the key box");
            Assert.That(original.GetKeyName(key), Does.Not.Contain("width="), $"Original keeps the client's html for key {key:x}");
        }
        Assert.That(combos, Is.GreaterThan(5));
        Assert.That(k.GetKeyName(GamePadKeys.South), Does.Not.Contain("width="), "a single key keeps its full size");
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

    // The face buttons by position in every style, on both data layouts' slots: the south button is the Cross / A, the east the Circle / B, and on a Nintendo pad
    // (whose buttons the engine reports by position, not label) the south button is the one labelled B, the east A, the west Y and the north X.
    [Test]
    [GameData]
    public void EveryFaceButtonDrawsItsGlyphInEveryStyle(
        [Values(PadKinds.XInput, PadKinds.Dual)] int kind,
        [Values(PadPromptStyle.Xbox, PadPromptStyle.PlayStation, PadPromptStyle.NintendoSwitch, PadPromptStyle.NintendoSwitch2,
            PadPromptStyle.SteamDeck, PadPromptStyle.SteamController, PadPromptStyle.Generic)] PadPromptStyle style)
    {
        var k = Keys(kind, style);
        var stems = FaceStems(style);
        for (int button = 0; button < 4; button++)
        {
            string html = k.GetKeyName(GamePadKeys.KeyOfButton(button, kind));
            if (stems == null)
            {
                // Generic has no face art: the data glyph of the pad stays, so the player still sees the prompt the client draws
                Assert.That(html, Does.StartWith($"<Img Src='export_icon_key_{PadKinds.KindName(kind)}_"), $"button {button}");
                continue;
            }
            Assert.That(html, Does.StartWith($"<Img Src='export_icon_key_{LayoutOf(style)}_{stems[button]}'"), $"{style} button {button}");
        }
        // the style is a prompt and nothing else: the buttons are read as before
        Assert.That(GamePadKeys.KeyOfButton(0, PadKinds.XInput), Is.EqualTo(GamePadKeys.South));
        Assert.That(GamePadKeys.KeyOfButton(0, PadKinds.Dual), Is.EqualTo(GamePadKeys.East));
    }

    // The two data layouts' key slots land on the same physical buttons in a style: Xbox slots south = "a", PlayStation slots south = "b"
    [Test]
    [GameData]
    public void TheSameButtonDrawsTheSameGlyphOnBothPadKinds()
    {
        foreach (var style in KenneyStyles)
        {
            var xp = Keys(PadKinds.XInput, style);
            var dp = Keys(PadKinds.Dual, style);
            for (int button = 0; button < 4; button++)
                Assert.That(dp.GetKeyName(GamePadKeys.KeyOfButton(button, PadKinds.Dual)), Is.EqualTo(xp.GetKeyName(GamePadKeys.KeyOfButton(button, PadKinds.XInput))), $"{style} button {button}");
        }
    }

    // DualShock 4: Start / Select are the Options / Share glyphs; the DualSense (and an unknown PlayStation pad) keeps the PS5 ones. No other style looks at it.
    [Test]
    [GameData]
    public void ADualShock4DrawsOptionsAndShareAndADualSenseOptionsAndCreate()
    {
        foreach (int kind in new[] { PadKinds.XInput, PadKinds.Dual })
        {
            var ds4 = Keys(kind, PadPromptStyle.PlayStation, PadModel.DualShock4);
            Assert.That(ds4.GetKeyName(GamePadKeys.Start), Does.StartWith("<Img Src='export_icon_key_kps_playstation4_button_options'"));
            Assert.That(ds4.GetKeyName(GamePadKeys.Select), Does.StartWith("<Img Src='export_icon_key_kps_playstation4_button_share'"));
            foreach (var model in new[] { PadModel.DualSense, PadModel.None, PadModel.Unknown })
            {
                var ds5 = Keys(kind, PadPromptStyle.PlayStation, model);
                Assert.That(ds5.GetKeyName(GamePadKeys.Start), Does.StartWith("<Img Src='export_icon_key_kps_playstation5_button_options'"), model.ToString());
                Assert.That(ds5.GetKeyName(GamePadKeys.Select), Does.StartWith("<Img Src='export_icon_key_kps_playstation5_button_create'"), model.ToString());
            }
            // Auto on a DualShock 4 is the PlayStation style with the same Start / Select
            var auto = Keys(kind, PadPromptStyle.Auto, PadModel.DualShock4);
            Assert.That(auto.GetKeyName(GamePadKeys.Start), Does.StartWith("<Img Src='export_icon_key_kps_playstation4_button_options'"));
            Assert.That(auto.GetKeyName(GamePadKeys.Select), Does.StartWith("<Img Src='export_icon_key_kps_playstation4_button_share'"));
            // the other styles draw their own whatever the pad is
            var xbox = Keys(kind, PadPromptStyle.Xbox, PadModel.DualShock4);
            Assert.That(xbox.GetKeyName(GamePadKeys.Start), Does.StartWith("<Img Src='export_icon_key_kxbox_xbox_button_menu'"));
        }
        Assert.That(PadPrompts.KenneyGlyph(PadPromptStyle.PlayStation, "start", PadModel.DualShock4), Is.EqualTo("playstation4_button_options"));
        Assert.That(PadPrompts.KenneyGlyph(PadPromptStyle.PlayStation, "back", PadModel.DualShock4), Is.EqualTo("playstation4_button_share"));
        Assert.That(PadPrompts.KenneyGlyph(PadPromptStyle.PlayStation, "start"), Is.EqualTo("playstation5_button_options"));
        Assert.That(PadPrompts.KenneyGlyph(PadPromptStyle.PlayStation, "back"), Is.EqualTo("playstation5_button_create"));
    }

    // DualShock 3: Start / Select glyphs of the PlayStation 3 pad; an Xbox 360 pad: Start / Back where the newer Xbox pads have Menu / View. Auto picks them from the model.
    [Test]
    [GameData]
    public void ADualShock3DrawsStartAndSelectAndAnXbox360StartAndBack()
    {
        foreach (int kind in new[] { PadKinds.XInput, PadKinds.Dual })
        {
            foreach (var style in new[] { PadPromptStyle.PlayStation, PadPromptStyle.Auto })
            {
                var ds3 = Keys(kind, style, PadModel.DualShock3);
                Assert.That(ds3.GetKeyName(GamePadKeys.Start), Does.StartWith("<Img Src='export_icon_key_kps_playstation3_button_start'"), style.ToString());
                Assert.That(ds3.GetKeyName(GamePadKeys.Select), Does.StartWith("<Img Src='export_icon_key_kps_playstation3_button_select'"), style.ToString());
                var x360 = Keys(kind, style == PadPromptStyle.Auto ? PadPromptStyle.Auto : PadPromptStyle.Xbox, PadModel.Xbox360);
                Assert.That(x360.GetKeyName(GamePadKeys.Start), Does.StartWith("<Img Src='export_icon_key_kxbox_xbox_button_start'"), style.ToString());
                Assert.That(x360.GetKeyName(GamePadKeys.Select), Does.StartWith("<Img Src='export_icon_key_kxbox_xbox_button_back'"), style.ToString());
            }
            foreach (var model in new[] { PadModel.Xbox, PadModel.None, PadModel.DualShock4 })
            {
                var xb = Keys(kind, PadPromptStyle.Xbox, model);
                Assert.That(xb.GetKeyName(GamePadKeys.Start), Does.StartWith("<Img Src='export_icon_key_kxbox_xbox_button_menu'"), model.ToString());
                Assert.That(xb.GetKeyName(GamePadKeys.Select), Does.StartWith("<Img Src='export_icon_key_kxbox_xbox_button_view'"), model.ToString());
            }
            // the other styles ignore the model
            Assert.That(Keys(kind, PadPromptStyle.NintendoSwitch, PadModel.Xbox360).GetKeyName(GamePadKeys.Start), Does.Contain("switch_button_plus"));
        }
    }

    // Auto: the connected pad's model picks the style (no pad: the client's own prompts); the table is name -> model -> style in PadModelTests
    [Test]
    [GameData]
    public void AutoDrawsTheStyleOfTheConnectedPad(
        [Values(PadKinds.XInput, PadKinds.Dual)] int kind,
        [Values(PadModel.Xbox, PadModel.Xbox360, PadModel.DualShock3, PadModel.DualShock4, PadModel.DualSense, PadModel.SwitchPro, PadModel.Switch2, PadModel.SteamDeck, PadModel.SteamController, PadModel.Unknown, PadModel.None)] PadModel model)
    {
        var auto = Keys(kind, PadPromptStyle.Auto, model);
        var wanted = (model switch
        {
            PadModel.None => (PadPromptStyle?)null,
            PadModel.Xbox or PadModel.Xbox360 => PadPromptStyle.Xbox,
            PadModel.DualShock3 or PadModel.DualShock4 or PadModel.DualSense => PadPromptStyle.PlayStation,
            PadModel.SwitchPro => PadPromptStyle.NintendoSwitch,
            PadModel.Switch2 => PadPromptStyle.NintendoSwitch2,
            PadModel.SteamDeck => PadPromptStyle.SteamDeck,
            PadModel.SteamController => PadPromptStyle.SteamController,
            _ => PadPromptStyle.Generic,
        });
        var fixedStyle = Keys(kind, wanted ?? PadPromptStyle.Original, model);
        for (int key = FirstPadKey; key <= LastPadKey; key++)
            if (KeyTable.IsGamepadKey(key))
                Assert.That(auto.GetKeyName(key), Is.EqualTo(fixedStyle.GetKeyName(key)), $"{model} key {key:x}");
        // and it is that style's art, not the client's (unless no pad is connected)
        string south = auto.GetKeyName(GamePadKeys.South);
        if (model is PadModel.None or PadModel.Unknown) Assert.That(south, Does.StartWith($"<Img Src='export_icon_key_{PadKinds.KindName(kind)}_"), "the game's own glyphs");
        else Assert.That(south, Does.StartWith($"<Img Src='export_icon_key_{LayoutOf(wanted.Value)}_"));
        // Auto without a model hook is the original (no pad known)
        var bare = new KeyTable(new PackSet(DataSets.Dir()), "en") { PadFeature = () => true, PadKind = () => kind, PadStyle = () => PadPromptStyle.Auto };
        Assert.That(bare.GetKeyName(GamePadKeys.South), Is.EqualTo(Keys(kind, null).GetKeyName(GamePadKeys.South)));
    }

    // Every name the key table uses maps to a Kenney glyph in each style (the face buttons per button), and the glyph's file exists
    [Test]
    public void EveryPadKeyNameMapsToAKenneyGlyphWithAFile()
    {
        foreach (var style in KenneyStyles)
            foreach (var model in PadModelsWithOwnGlyphs)
                foreach (string name in PadNames)
                {
                    int b = PadPrompts.FaceButtonOfIcon("xbox", name);
                    string stem = b >= 0 ? PadPrompts.KenneyFace(style, b) : PadPrompts.KenneyGlyph(style, name, model);
                    Assert.That(stem, Is.Not.Null, $"{style} glyph of {name}");
                    string folder = FolderOf(PadPrompts.KenneyLayout(style, name, b >= 0));
                    Assert.That(System.IO.File.Exists(System.IO.Path.Combine(KenneyDirOnDisk(folder), stem + ".svg")), Is.True, $"{folder}/{stem}.svg");
                    Assert.That(System.IO.File.Exists(System.IO.Path.Combine(KenneyDirOnDisk(folder), stem + ".svg.import")), Is.True, $"{folder}/{stem}.svg.import (imported at build)");
                    // and the exported name the text draws resolves to that file
                    Assert.That(PadPrompts.KenneyResource($"export_icon_key_{PadPrompts.KenneyLayout(style, name, b >= 0)}_{stem}"), Is.EqualTo($"res://ui/pad_prompts/{folder}/{stem}.svg"));
                }
    }

    // the pads whose Start / Back glyphs differ: the DualShock 3's, 4's and the DualSense's, the Xbox 360's and the newer pads'
    static readonly PadModel[] PadModelsWithOwnGlyphs = { PadModel.None, PadModel.DualShock3, PadModel.DualShock4, PadModel.DualSense, PadModel.Xbox, PadModel.Xbox360 };

    static string FolderOf(string layout) => PadPrompts.KenneyLayouts.First(l => l.Layout == layout).Folder;

    // Only the glyphs the table uses are shipped, each imported at the size the text image path draws it, with the pack's licence beside them
    [Test]
    public void OnlyTheUsedGlyphsShipWithTheirLicence()
    {
        var used = PadPrompts.KenneyLayouts.ToDictionary(l => l.Folder, _ => new HashSet<string>());
        foreach (var style in KenneyStyles)
            foreach (var model in PadModelsWithOwnGlyphs)
                foreach (string name in PadNames)
                {
                    int b = PadPrompts.FaceButtonOfIcon("xbox", name);
                    string stem = b >= 0 ? PadPrompts.KenneyFace(style, b) : PadPrompts.KenneyGlyph(style, name, model);
                    if (stem != null) used[FolderOf(PadPrompts.KenneyLayout(style, name, b >= 0))].Add(stem);
                }
        foreach (var (layout, folder) in PadPrompts.KenneyLayouts)
        {
            var shipped = System.IO.Directory.GetFiles(KenneyDirOnDisk(folder), "*.svg").Select(f => System.IO.Path.GetFileNameWithoutExtension(f)).ToList();
            Assert.That(shipped, Is.EquivalentTo(used[folder]), $"{folder}: shipped glyphs vs the ones the key table uses");
            foreach (string f in System.IO.Directory.GetFiles(KenneyDirOnDisk(folder), "*.svg.import"))
                Assert.That(System.IO.File.ReadAllText(f), Does.Contain($"svg/scale={PadPrompts.KenneySize / 64.0:0.0###}"), f);
            Assert.That(System.IO.Directory.GetFiles(KenneyDirOnDisk(folder), "*.svg.import").Length, Is.EqualTo(shipped.Count), $"{folder}: one import per glyph");
        }
        // the Switch 2 set ships only what differs from the Switch one (ZL, ZR); Generic ships nothing, it draws the game's own glyphs
        Assert.That(used["switch2"], Is.EquivalentTo(new[] { "switch_button_zl", "switch_button_zr" }));
        Assert.That(PadPrompts.KenneyLayouts.Select(l => l.Folder), Does.Not.Contain("generic"));
        Assert.That(System.IO.Directory.Exists(KenneyDirOnDisk("generic")), Is.False);
        Assert.That(used["playstation"], Does.Contain("playstation3_button_start").And.Contain("playstation3_button_select").And.Contain("playstation4_button_options").And.Contain("playstation4_button_share")
            .And.Contain("playstation5_button_options").And.Contain("playstation5_button_create"));
        Assert.That(used["xbox"], Does.Contain("xbox_button_start").And.Contain("xbox_button_back").And.Contain("xbox_button_menu").And.Contain("xbox_button_view"));
        // the glyphs the Switch 2 set draws differently really differ from the Switch ones (else it would be one Nintendo style)
        foreach (string stem in new[] { "switch_button_zl", "switch_button_zr" })
            Assert.That(System.IO.File.ReadAllBytes(System.IO.Path.Combine(KenneyDirOnDisk("switch2"), stem + ".svg")),
                Is.Not.EqualTo(System.IO.File.ReadAllBytes(System.IO.Path.Combine(KenneyDirOnDisk("switch"), stem + ".svg"))), stem);
        string licence = System.IO.Path.Combine(RepoRoot(), "game", "ui", "pad_prompts", "License.txt");
        Assert.That(System.IO.File.Exists(licence), Is.True, "the pack's licence file");
        string text = System.IO.File.ReadAllText(licence);
        Assert.That(text, Does.Contain("Creative Commons Zero").And.Contain("Kenney").And.Contain("Input Prompts"));
        // the credits line wherever the project lists third-party assets, naming every set that ships
        string readme = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "README.md"));
        Assert.That(readme, Does.Contain("Kenney Input Prompts"));
        foreach (string set in new[] { "Xbox Series", "PlayStation Series", "Nintendo Switch", "Nintendo Switch 2", "Steam Deck", "Steam Controller" })
            Assert.That(readme, Does.Contain(set), $"README credits the {set} set");
        // the licence travels with an exported game, as the font's does
        Assert.That(System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "game", "export_presets.cfg")), Does.Contain("ui/pad_prompts/License.txt"));
    }

    // A name the Kenney set lacks keeps the data glyph of the pad, whatever the style: the analog-axis names everywhere, Generic, which draws the data glyph of every button
    [Test]
    public void AGlyphTheKenneySetLacksFallsBackToTheDataGlyph(
        [Values(PadKinds.XInput, PadKinds.Dual)] int kind,
        [Values(PadPromptStyle.Xbox, PadPromptStyle.PlayStation, PadPromptStyle.NintendoSwitch, PadPromptStyle.NintendoSwitch2,
            PadPromptStyle.SteamDeck, PadPromptStyle.SteamController, PadPromptStyle.Generic)] PadPromptStyle style)
    {
        string layout = PadKinds.KindName(kind);
        foreach (string name in AxisKeysWithoutArt)
            Assert.That(PadPrompts.Glyph(style, kind, name), Is.EqualTo((layout, name)), name);
        Assert.That(PadPrompts.Glyph(style, kind, "unknown"), Is.EqualTo((layout, "unknown")));
        if (style == PadPromptStyle.Generic)
            foreach (string name in PadNames)
                Assert.That(PadPrompts.Glyph(style, kind, name), Is.EqualTo((layout, name)), name);
    }

    // The exported image name resolves to the glyph file; nothing else does
    [Test]
    public void TheKenneyIconNamesResolveToTheirFiles()
    {
        Assert.That(PadPrompts.KenneyResource("export_icon_key_kxbox_xbox_button_a"), Is.EqualTo("res://ui/pad_prompts/xbox/xbox_button_a.svg"));
        Assert.That(PadPrompts.KenneyResource("export_icon_key_kps_playstation_button_cross"), Is.EqualTo("res://ui/pad_prompts/playstation/playstation_button_cross.svg"));
        Assert.That(PadPrompts.KenneyResource("export_icon_key_kps_playstation4_button_share"), Is.EqualTo("res://ui/pad_prompts/playstation/playstation4_button_share.svg"));
        Assert.That(PadPrompts.KenneyResource("export_icon_key_ksw_switch_button_b"), Is.EqualTo("res://ui/pad_prompts/switch/switch_button_b.svg"));
        Assert.That(PadPrompts.KenneyResource("export_icon_key_ksw2_switch_button_zl"), Is.EqualTo("res://ui/pad_prompts/switch2/switch_button_zl.svg"));
        Assert.That(PadPrompts.KenneyResource("export_icon_key_ksd_steamdeck_button_a"), Is.EqualTo("res://ui/pad_prompts/steamdeck/steamdeck_button_a.svg"));
        Assert.That(PadPrompts.KenneyResource("export_icon_key_ksc_steam_pad_up"), Is.EqualTo("res://ui/pad_prompts/steamcontroller/steam_pad_up.svg"));
        Assert.That(PadPrompts.KenneyResource("export_icon_key_kps_playstation3_button_start"), Is.EqualTo("res://ui/pad_prompts/playstation/playstation3_button_start.svg"));
        Assert.That(PadPrompts.KenneyResource("export_icon_key_kxbox_xbox_button_back"), Is.EqualTo("res://ui/pad_prompts/xbox/xbox_button_back.svg"));
        Assert.That(PadPrompts.KenneyResource("export_icon_key_kgen_generic_stick_press"), Is.Null, "the Generic art is gone");
        Assert.That(PadPrompts.KenneyResource("export_icon_key_xbox_a"), Is.Null);
        Assert.That(PadPrompts.KenneyResource("export_icon_key_dual_b"), Is.Null);
        Assert.That(PadPrompts.KenneyResource("export_icon_key_ksw_"), Is.Null);
        Assert.That(PadPrompts.KenneyResource("export_icon_key_kother_a"), Is.Null);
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
            // a style with no sheet of its own (Nintendo, Steam, Generic) leaves the pad's kind
            foreach (var style in new[] { PadPromptStyle.NintendoSwitch, PadPromptStyle.NintendoSwitch2, PadPromptStyle.SteamDeck, PadPromptStyle.SteamController, PadPromptStyle.Generic })
                Assert.That(PadPrompts.Effective(style, kind), Is.EqualTo(kind), style.ToString());
            // Auto follows the model of the pad
            Assert.That(PadPrompts.Effective(PadPromptStyle.Auto, kind, PadModel.Xbox), Is.EqualTo(PadKinds.XInput));
            Assert.That(PadPrompts.Effective(PadPromptStyle.Auto, kind, PadModel.DualShock4), Is.EqualTo(PadKinds.Dual));
            Assert.That(PadPrompts.Effective(PadPromptStyle.Auto, kind, PadModel.DualShock3), Is.EqualTo(PadKinds.Dual));
            Assert.That(PadPrompts.Effective(PadPromptStyle.Auto, kind, PadModel.Xbox360), Is.EqualTo(PadKinds.XInput));
            Assert.That(PadPrompts.Effective(PadPromptStyle.Auto, kind, PadModel.DualSense), Is.EqualTo(PadKinds.Dual));
            Assert.That(PadPrompts.Effective(PadPromptStyle.Auto, kind, PadModel.SwitchPro), Is.EqualTo(kind));
            Assert.That(PadPrompts.Effective(PadPromptStyle.Auto, kind, PadModel.None), Is.EqualTo(kind));
        }
        foreach (var style in Enum.GetValues<PadPromptStyle>())
            Assert.That(PadPrompts.Effective(style, PadKinds.None, PadModel.Xbox), Is.EqualTo(PadKinds.None), "a keyboard player keeps the keyboard sheet");
        Assert.That(PadKinds.InputDeviceName(PadPrompts.Effective(PadPromptStyle.PlayStation, PadKinds.XInput), false), Is.EqualTo("dualshock"));
        Assert.That(PadKinds.InputDeviceName(PadPrompts.Effective(PadPromptStyle.Xbox, PadKinds.Dual), false), Is.EqualTo("xbox"));
        Assert.That(PadKinds.InputDeviceName(PadPrompts.Effective(PadPromptStyle.PlayStation, PadKinds.None), false), Is.EqualTo("keyboard"));
    }

    // The lookup is switch expressions over string literals and returned inputs: nothing is allocated per call
    [Test]
    public void StyleLookupAllocatesNothing()
    {
        string sink = null;
        void HotLookups()
        {
            sink = PadPrompts.Glyph(PadPromptStyle.PlayStation, PadKinds.XInput, "a").Name;
            sink = PadPrompts.Glyph(PadPromptStyle.Xbox, PadKinds.Dual, "lb").Name;
            sink = PadPrompts.Glyph(PadPromptStyle.Xbox, PadKinds.Dual, "x1h0").Layout;
            sink = PadPrompts.Glyph(PadPromptStyle.Original, PadKinds.XInput, "a").Layout;
            sink = PadPrompts.Glyph(PadPromptStyle.NintendoSwitch2, PadKinds.Dual, "lt").Layout;
            sink = PadPrompts.Glyph(PadPromptStyle.SteamController, PadKinds.XInput, "rsup").Name;
            sink = PadPrompts.Glyph(PadPromptStyle.SteamDeck, PadKinds.Dual, "b").Name;
            sink = PadPrompts.Glyph(PadPromptStyle.Generic, PadKinds.XInput, "lsup").Name;
            sink = PadPrompts.Glyph(PadPromptStyle.Auto, PadKinds.Dual, "start", PadModel.DualShock4).Name;
            sink = PadPrompts.Glyph(PadPromptStyle.Auto, PadKinds.XInput, "a", PadModel.Unknown).Layout;
            sink = PadModels.StyleOf(PadModels.Identify("Wireless Controller", "030000004c050000cc09000000006800", -1, -1)) == PadPromptStyle.PlayStation ? "ok" : "bad";
        }
        for (int i = 0; i < 2000; i++) HotLookups();   // past the first-call and tiering costs
        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) HotLookups();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0));
        Assert.That(sink, Is.EqualTo("ok"));
    }

    // A glyph beside a dark or mid grey label (the Close / Next labels on the grey and yellow dialog buttons: #303030 up, #000000 down, #909090 disabled, as
    // the movies give them, GamepadPromptTests) is drawn in the label's colour; one beside a light label (the HUD hints on dark ground: white, #bdff64,
    // #aaaaaa) stays white like the pack's art. The tint costs nothing per draw, the same texture is used
    [TestCase(0x30, 0x30, 0x30, true)]
    [TestCase(0x00, 0x00, 0x00, true)]
    [TestCase(0x90, 0x90, 0x90, true)]
    [TestCase(0x8c, 0x8c, 0x8c, true)]
    [TestCase(0xaa, 0xaa, 0xaa, false)]
    [TestCase(0xa6, 0xa6, 0xa6, false)]
    [TestCase(0xff, 0xff, 0xff, false)]
    [TestCase(0xbd, 0xff, 0x64, false)]
    [TestCase(0xff, 0xe6, 0x33, false)]
    public void AGlyphBesideDarkTextTakesTheTextColour(int r, int g, int b, bool follows)
    {
        Assert.That(PadPrompts.GlyphFollowsText(r / 255f, g / 255f, b / 255f), Is.EqualTo(follows));
    }

    // A glyph with a coloured part (the d-pad's red pressed arm, the one non-white fill of the set) has it as a file of its own under accent/: those paths
    // alone, on the same canvas, imported at the glyph's size, so a glyph drawn in a dark label's colour gets its red arm back over the tinted body;
    // an all-white glyph has none
    [Test]
    public void EveryColouredGlyphHasItsColourPartAtTheGlyphsSize()
    {
        var path = new System.Text.RegularExpressions.Regex("<path [^>]*fill=\"#([0-9A-Fa-f]{6})\"[^>]*/>");
        int coloured = 0;
        var accents = new HashSet<string>();
        foreach (var (layout, folder) in PadPrompts.KenneyLayouts)
            foreach (string file in System.IO.Directory.GetFiles(KenneyDirOnDisk(folder), "*.svg"))
            {
                string stem = System.IO.Path.GetFileNameWithoutExtension(file), name = $"export_icon_key_{layout}_{stem}";
                string svg = System.IO.File.ReadAllText(file);
                var parts = path.Matches(svg).Where(m => !m.Groups[1].Value.Equals("FFFFFF", StringComparison.OrdinalIgnoreCase)).Select(m => m.Value).ToList();
                Assert.That(PadPrompts.IsKenney(name), Is.True, name);
                string accent = PadPrompts.KenneyAccentResource(name);
                if (parts.Count == 0) { Assert.That(accent, Is.Null, $"{folder}/{stem}: all white"); continue; }
                coloured++;
                Assert.That(accent, Is.EqualTo($"res://ui/pad_prompts/accent/{folder}/{stem}.svg"));
                string onDisk = System.IO.Path.Combine(KenneyDirOnDisk("accent"), folder, stem + ".svg");
                accents.Add(onDisk);
                string part = System.IO.File.ReadAllText(onDisk);
                Assert.That(path.Matches(part).Select(m => m.Value), Is.EqualTo(parts), $"{folder}/{stem}: the coloured paths alone");
                Assert.That(part.Substring(0, part.IndexOf('>')), Is.EqualTo(svg.Substring(0, svg.IndexOf('>'))), $"{folder}/{stem}: the same canvas");
                string import = System.IO.File.ReadAllText(onDisk + ".import");
                Assert.That(import, Does.Contain($"svg/scale={PadPrompts.KenneySize / 64.0:0.0###}").And.Contain($"source_file=\"{accent}\""), onDisk + ".import");
            }
        Assert.That(coloured, Is.EqualTo(20), "the four d-pad glyphs of the five styles that draw their own");
        var shipped = System.IO.Directory.GetFiles(KenneyDirOnDisk("accent"), "*.svg", System.IO.SearchOption.AllDirectories);
        Assert.That(shipped, Is.EquivalentTo(accents), "no colour part without its glyph");
        Assert.That(System.IO.Directory.GetFiles(KenneyDirOnDisk("accent"), "*.svg.import", System.IO.SearchOption.AllDirectories).Length, Is.EqualTo(shipped.Length));
        Assert.That(PadPrompts.IsKenney("export_icon_key_xbox_a"), Is.False, "a data glyph");
        Assert.That(PadPrompts.KenneyAccentResource("export_icon_key_xbox_dup"), Is.Null, "a data glyph");
    }

    // The text image's test for a Kenney glyph runs per image box; it makes no path string
    [Test]
    public void TheKenneyNameTestAllocatesNothing()
    {
        const string name = "export_icon_key_kps_playstation_button_cross";
        bool sink = PadPrompts.IsKenney(name);
        long least = long.MaxValue;
        for (int i = 0; i < 5; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int k = 0; k < 100; k++) sink &= PadPrompts.IsKenney(name);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0));
        Assert.That(sink, Is.True);
    }
}
