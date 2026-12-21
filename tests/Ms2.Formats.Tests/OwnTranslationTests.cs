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
