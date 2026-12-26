using System;
using System.IO;
using System.Linq;
using System.Text;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Our translation file (Xml/string/&lt;folder&gt;/ms2godot.xml, docs/translations.md): its rows, and that every own key
/// has text in every string folder of the data.</summary>
[DataFixture]
public class OwnTranslationTests
{
    static byte[] Xml(string rows) => Encoding.UTF8.GetBytes($"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<ms2>\n{rows}\n</ms2>");

    [Test]
    public void RowsAreReadLikeKorflash()
    {
        var map = GameStrings.OwnTranslationRows(Xml(
            "<key id=\"$a\" value=\"one\\ntwo\"/>\n<key id=\"$b\" value=\"first\"/>\n<key id=\"$b\" value=\"second\"/>"), "");
        Assert.That(map["$a"], Is.EqualTo("one\ntwo"), "\\n is a line break");
        Assert.That(map["$b"], Is.EqualTo("second"), "a later row replaces an earlier one");
    }

    const string Key = "$s_unlimited_enchant_dialog_retry";

    static System.Collections.Generic.Dictionary<string, string> One(string text) => text == null ? new() : new() { [Key] = text };

    [Test]
    public void TheDataRowWinsThenTheFileThenTheKrFolderThenBuiltInEnglish()
    {
        string Fill(string data, string own, string kr) =>
            GameStrings.FillFlashTable(One(data), own == null ? null : One(own), kr == null ? null : One(kr), null)[Key];
        Assert.That(Fill("data", "own", "kr"), Is.EqualTo("data"), "the folder's own table keeps its row");
        Assert.That(Fill(null, "own", "kr"), Is.EqualTo("own"), "ms2godot.xml fills before the kr folder");
        Assert.That(Fill(null, null, "kr"), Is.EqualTo("kr"), "the kr folder fills before the built-in English");
        Assert.That(Fill(null, null, "\uD55C\uAE00"), Is.EqualTo(GameStrings.OwnFlashText[Key]), "a kr row in Hangul is skipped outside kr");
        Assert.That(Fill(null, null, null), Is.EqualTo(GameStrings.OwnFlashText[Key]), "the built-in English fills last");
    }

    [Test]
    public void TheKrFolderIsFilledFromTheEnFolder()
    {
        var map = GameStrings.FillFlashTable(One(null), null, null, One("en"));
        Assert.That(map[Key], Is.EqualTo("en"), "the kr folder takes the en folder's row before the built-in English");
    }

    [Test]
    public void AKoreanFolderTakesOurKoreanTextsBeforeAnyEnglish()
    {
        const string Own = "$s_ms2godot_shop_price";
        string Fill(string file, bool korean) => GameStrings.FillFlashTable(new(), file == null ? null : new System.Collections.Generic.Dictionary<string, string> { [Own] = file },
            null, new System.Collections.Generic.Dictionary<string, string> { [Own] = "en" }, korean)[Own];
        Assert.That(Fill(null, true), Is.EqualTo("\uAC00\uACA9"));
        Assert.That(Fill("file", true), Is.EqualTo("file"), "a translation file wins over ours");
        Assert.That(Fill(null, false), Is.EqualTo("en"), "a kr folder in another language keeps it");
    }

    [Test]
    public void EveryPhoneAndGamepadTextIsThereInKorean()
    {
        string[] windows = { "$s_ms2godot_bag_", "$s_ms2godot_shop_", "$s_ms2godot_market_", "$s_ms2godot_skill_", "$s_ms2godot_pad_", "$s_ms2godot_trade_", "$s_ms2godot_party_", "$s_ms2godot_guild_", "$s_ms2godot_mail_", "$s_ms2godot_map_",
            "$s_ms2godot_touch_", "$s_ms2godot_scale_", "$s_ms2godot_community_", "$s_ms2godot_quest_", "$s_ms2godot_guide_", "$s_ms2godot_option", SetupTexts.Prefix };
        // the button that opens the Accessibility page has that page's name, which is English everywhere
        var english = GameStrings.OwnFlashText.Where(r => r.Key != "$s_ms2godot_option_go_there" && windows.Any(w => r.Key.StartsWith(w, StringComparison.Ordinal))).ToList();
        Assert.That(OwnKoreanText.Rows.Keys, Is.EquivalentTo(english.Select(r => r.Key)));
        static string Places(string s) => string.Join(" ", System.Text.RegularExpressions.Regex.Matches(s, @"\{\d\}").Select(m => m.Value).Order());
        foreach (var (key, text) in english)
        {
            Assert.That(GameStrings.IsKorean(OwnKoreanText.Rows[key]), key);
            Assert.That(Places(OwnKoreanText.Rows[key]), Is.EqualTo(Places(text)), key);
        }
    }

    [Test]
    public void TheSetupsStatusLinesAreShownInTheLanguageOfTheFiles()
    {
        const string Line = "Reading the UI movies", Key = SetupTexts.Prefix + "movies";
        Assert.That(SetupTexts.Shown(Line, OwnKoreanText.Rows), Is.EqualTo(OwnKoreanText.Rows[Key]).And.Not.EqualTo(Line));
        Assert.That(SetupTexts.Shown(Line, OwnPhoneText.Languages["cn"]), Is.EqualTo(OwnPhoneText.Languages["cn"][Key]).And.Not.EqualTo(Line));
        Assert.That(SetupTexts.Shown(Line, null), Is.EqualTo(Line), "the table is not read yet");
        Assert.That(SetupTexts.Shown("Another step", OwnPhoneText.Languages["cn"]), Is.EqualTo("Another step"));
    }

    /// <summary>A step whose English line was changed at one side only would be shown in English again.</summary>
    [Test]
    public void EveryStatusLineTheSetupNamesHasItsTexts()
    {
        string root = TestContext.CurrentContext.TestDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "MS2Godot.sln"))) root = Path.GetDirectoryName(root);
        if (root == null) Assert.Ignore("no source tree above the tests");
        var named = new System.Collections.Generic.HashSet<string>();
        foreach (string file in new[] { "game/scripts/SetupScreen.cs", "game/scripts/DataCache.cs", "game/scripts/PipelineWarmup.cs", "src/Ms2.UiGen/UiGenerator.cs" })
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Path.Combine(root, file)),
                @"(?:progress\??(?:\.Invoke)?\(|uiPhase = |(?:Building|Label|Opening|Field|Frames)Text = |(?:layout|atlas)Phase = )""([^""]+)"""))
                named.Add(m.Groups[1].Value);
        var keys = GameStrings.OwnFlashText.Where(r => r.Key.StartsWith(SetupTexts.Prefix, StringComparison.Ordinal)).ToList();
        Assert.That(named, Is.EquivalentTo(keys.Select(r => r.Value)));
        foreach (var (key, _) in keys) Assert.That(OwnKoreanText.Rows.ContainsKey(key) && OwnPhoneText.Languages.Values.All(rows => rows.ContainsKey(key)), key);
    }

    [Test]
    public void ThePagesOfAPhoneAndTheGamepadHaveTheirTextsInEveryLanguage()
    {
        string[] folders = Enumerable.Range(0, 8).Select(GameOptionLocale.StringDirectory).Distinct().Where(f => f != "kr" && f != "en").ToArray();
        Assert.That(OwnPhoneText.Languages.Keys, Is.EquivalentTo(folders));
        string[] windows = { "$s_ms2godot_shop_", "$s_ms2godot_market_", "$s_ms2godot_touch_", "$s_ms2godot_pad_", "$s_ms2godot_trade_", "$s_ms2godot_party_", "$s_ms2godot_guild_", "$s_ms2godot_mail_", "$s_ms2godot_map_", "$s_ms2godot_scale_",
            SetupTexts.Prefix, "$s_ms2godot_bag_more", "$s_ms2godot_option" };
        string[] single = { "$s_ms2godot_bag_not_now", "$s_ms2godot_skill_not_now", "$s_ms2godot_community_more", "$s_ms2godot_quest_track" };
        var english = GameStrings.OwnFlashText.Where(r => single.Contains(r.Key) || windows.Any(w => r.Key.StartsWith(w, StringComparison.Ordinal))).ToList();
        static string Places(string s) => string.Join(" ", System.Text.RegularExpressions.Regex.Matches(s, @"\{\d\}").Select(m => m.Value).Order());
        foreach (var (folder, rows) in OwnPhoneText.Languages)
        {
            var map = GameStrings.FillFlashTable(new(), null, new System.Collections.Generic.Dictionary<string, string> { ["$s_ms2godot_shop_price"] = "Price" }, null, ours: rows);
            foreach (var (key, _) in english) Assert.That(rows.ContainsKey(key), $"{folder}: {key}");
            foreach (var (key, text) in rows)
            {
                Assert.That(map[key], Is.EqualTo(text), "our text comes before any English");
                Assert.That(Places(text), Is.EqualTo(Places(GameStrings.OwnFlashText[key])), $"{folder}: {key}");
            }
        }
    }

    [Test]
    public void EveryTextOfOursIsThereInChinese()
    {
        var chinese = OwnPhoneText.Languages["cn"];
        Assert.That(chinese.Keys, Is.EquivalentTo(GameStrings.OwnFlashText.Keys.Where(k => k.StartsWith("$s_ms2godot_", StringComparison.Ordinal))));
        // names and units that read the same, and texts of numbers alone
        foreach (var (key, text) in chinese)
            Assert.That(text.Any(c => c is >= '\u4e00' and <= '\u9fff') || !text.Any(char.IsLetter) || text == GameStrings.OwnFlashText[key], $"{key}: {text}");
    }

    /// <summary>The name of a text of ours is put together in the code, so nothing else notices when a text is taken away that a
    /// window still asks for: the player then reads its key.</summary>
    [Test]
    public void EveryTextThatAPhoneWindowAsksForIsThere()
    {
        string ui = Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "..", "src", "Ms2.Ui");
        var asked = new System.Collections.Generic.SortedSet<string>(StringComparer.Ordinal);
        foreach (var (folder, files, prefix) in new[]
        {
            ("Shop", "PhoneShopWindow*.cs", "shop_"), ("Shop", "ShopController*.cs", "shop_"), ("Hud", "PhoneBagWindow*.cs", "bag_"),
            ("Hud", "InventoryController.Offers.cs", "bag_"), ("Hud", "PhoneSkillWindow*.cs", "skill_"), ("Hud", "PhoneMapWindow*.cs", "map_"),
            ("Hud", "PhoneQuestWindow*.cs", "quest_"),
        })
        {
            int before = asked.Count;
            foreach (string file in Directory.GetFiles(Path.Combine(ui, folder), files))
            {
                string code = File.ReadAllText(file);
                foreach (System.Text.RegularExpressions.Match call in System.Text.RegularExpressions.Regex.Matches(code, @"\b(?:(?<how>Own|With|Amount|Bags|Why)\((?<args>[^()]*)|Word\(""[a-z_]+"", (?<args>""[a-z_]+""))"))
                    foreach (System.Text.RegularExpressions.Match name in System.Text.RegularExpressions.Regex.Matches(call.Groups["args"].Value, "\"(?<name>[a-z_]+)\""))
                        asked.Add("$s_ms2godot_" + (call.Groups["how"].Value == "Bags" ? "bag_" : prefix) + name.Groups["name"].Value);
            }
            Assert.That(asked.Count, Is.GreaterThan(before), files + ": no text found, so nothing is checked");
        }
        Assert.That(asked.Where(k => !GameStrings.OwnFlashText.ContainsKey(k)), Is.Empty);
        Assert.That(asked, Does.Contain("$s_ms2godot_shop_locked"));
    }

    static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string path = null) => path;

    static (System.Collections.Generic.Dictionary<string, string> Rows, System.Collections.Generic.List<string> Warnings) ReadUntrusted(byte[] xml)
    {
        var warnings = new System.Collections.Generic.List<string>();
        return (GameStrings.OwnTranslationOrEmpty(xml, "", "string/de/ms2godot.xml", warnings.Add), warnings);
    }

    [Test]
    public void AFileThatDoesNotReadIsLeftOutWithOneWarning()
    {
        var (rows, warnings) = ReadUntrusted(Encoding.UTF8.GetBytes("<ms2>\n<key id=\"$a\" value=\"one\"/>\n<key id=\"$b\" value=\"two"));
        Assert.That(rows, Is.Empty, "a bad file is left out whole, so the data's tables and the English fill");
        Assert.That(warnings, Has.Count.EqualTo(1));
        Assert.That(warnings[0], Does.StartWith("string/de/ms2godot.xml: left out"));
    }

    [Test]
    public void AFileWithADoctypeIsLeftOut()
    {
        var (rows, warnings) = ReadUntrusted(Encoding.UTF8.GetBytes(
            "<?xml version=\"1.0\"?>\n<!DOCTYPE ms2 [<!ENTITY e \"expanded\">]>\n<ms2><key id=\"$a\" value=\"&e;\"/></ms2>"));
        Assert.That(rows, Is.Empty, "no DTD is read and no entity expanded");
        Assert.That(warnings, Has.Count.EqualTo(1));
    }

    [Test]
    public void AFileOverTheCapIsLeftOut()
    {
        var big = new byte[GameStrings.OwnTranslationMaxBytes + 1];
        Assert.Throws<InvalidDataException>(() => GameStrings.OwnTranslationRows(big, ""));
        var (rows, warnings) = ReadUntrusted(big);
        Assert.That(rows, Is.Empty);
        Assert.That(warnings, Has.Count.EqualTo(1));
    }

    [Test]
    public void RowsWithoutTextAreLeftOut()
    {
        var map = GameStrings.OwnTranslationRows(Xml(
            "<key id=\"$none\"/>\n<key id=\"$empty\" value=\"\"/>\n<key id=\"$self\" value=\"$self\"/>\n<key id=\"$ok\" value=\"x\"/>"), "");
        Assert.That(map.Keys, Is.EquivalentTo(new[] { "$ok" }), "a row with no text lets the next fill's text show instead of the key");
    }

    [Test]
    public void ALocaleRowIsReadOnlyForItsLocale()
    {
        byte[] xml = Xml("<key id=\"$a\" value=\"all\"/>\n<key id=\"$b\" value=\"na\" locale=\"NA\"/>\n<key id=\"$c\" value=\"eu\" locale=\"EU\"/>");
        Assert.That(GameStrings.OwnTranslationRows(xml, "NA").Keys, Is.EquivalentTo(new[] { "$a", "$b" }));
        Assert.That(GameStrings.OwnTranslationRows(xml, "eu").Keys, Is.EquivalentTo(new[] { "$a", "$c" }), "the locale compare ignores case");
    }

    [Test]
    public void EveryOwnKeyIsListedInTheTranslationDoc()
    {
        string doc = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "translations.md"));
        var missing = GameStrings.OwnFlashText.Keys.Where(k => !doc.Contains($"| `{k}` |", StringComparison.Ordinal)).ToList();
        Assert.That(missing, Is.Empty, "docs/translations.md lists every key a translation file can fill");
        Assert.That(doc, Does.Contain(GameStrings.OwnTranslationFile));
    }

    // every string folder the data has: each own key resolves to text, never the bare key the Flash translator would show
    [Test]
    [GameData]
    public void EveryOwnKeyHasTextInEveryStringFolder()
    {
        var packs = PackSet.Shared(DataSets.Dir());
        int folders = 0;
        foreach (int language in new[] { 0, 1, 2, 3, 4, 5, 6, 7 })
        {
            string folder = GameOptionLocale.StringDirectory(language);
            if (!packs.List("Xml").Any(e => e.StartsWith($"string/{folder}/korflash.xml", StringComparison.OrdinalIgnoreCase))) continue;
            folders++;
            var map = GameStrings.FlashTable(packs, folder, "");
            foreach (var key in GameStrings.OwnFlashText.Keys)
            {
                Assert.That(map.TryGetValue(key, out var text), $"{folder}: {key} has a row");
                Assert.That(text, Is.Not.Empty.And.Not.EqualTo(key), $"{folder}: {key} has text");
            }
        }
        Assert.That(folders, Is.GreaterThan(0), "the data has a string folder");
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln")))
            dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "could not find MS2Godot.sln above test output");
        return dir!.FullName;
    }
}
