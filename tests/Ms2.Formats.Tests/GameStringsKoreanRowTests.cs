using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// A table's English row beats a Korean row of the same id in the language read first: the KMS data's en itemName.xml holds
/// 14 rows in Korean (the +14 enchant scrolls) where the kr folder's patched row is English, and a text that is only a
/// localisation marker was the one case a later language replaced.
/// </summary>
[DataFixture]
public class GameStringsKoreanRowTests
{
    [Test]
    public void KoreanTextTakesALaterLanguagesEnglishRowAndNothingElse()
    {
        string korean = "\uD3EC\uB8E8\uB098", other = "\uB2E4\uB978";
        Assert.That(GameStrings.Replaces(korean, "Runa"), Is.True);
        Assert.That(GameStrings.Replaces(korean, other), Is.False, "Korean never replaces Korean");
        Assert.That(GameStrings.Replaces(korean, ""), Is.False, "an empty row is no text");
        Assert.That(GameStrings.Replaces("Runa", "Other"), Is.False, "English text is the first language's");
        Assert.That(GameStrings.Replaces("Runa", korean), Is.False);
        Assert.That(GameStrings.Replaces("STRINGCOMMON_12_VALUE", "Runa"), Is.True, "a marker takes any real text");
        Assert.That(GameStrings.Replaces("Find $pp:\uC774,\uAC00$", "later"), Is.False, "particles of a token are not Korean text");
    }

    /// <summary>itemName.xml: where the en row is Korean and the kr row is not, the table serves the kr row.</summary>
    [Test, GameData]
    public void ItemNamesServeTheEnglishRowWhereOneExists()
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = new GameStrings(packs, "en").Table("itemname", "name");
        var rowsOf = new Dictionary<string, Dictionary<string, string>>();
        foreach (var lang in new[] { "en", "kr" })
        {
            var rows = rowsOf[lang] = new();
            if (!packs.Exists("Xml", $"string/{lang}/itemname.xml")) continue;
            foreach (var k in PackXmlRows(packs, $"string/{lang}/itemname.xml"))
                rows[k.Key] = k.Value;
        }
        var bad = new List<string>();
        int fixedRows = 0;
        foreach (var (id, en) in rowsOf["en"])
        {
            if (!GameStrings.IsKorean(en) || !rowsOf["kr"].TryGetValue(id, out string kr) || GameStrings.IsKorean(kr) || string.IsNullOrEmpty(kr)) continue;
            fixedRows++;
            if (!table.TryGetValue(id, out string shown) || GameStrings.IsKorean(shown)) bad.Add(id);
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {fixedRows} item names Korean in en and English in kr");
        Assert.That(bad.Take(20), Is.Empty);
    }

    static IEnumerable<KeyValuePair<string, string>> PackXmlRows(PackSet packs, string entry)
    {
        var doc = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", entry));
        foreach (var k in doc.Descendants("key"))
            if ((string)k.Attribute("id") is { } id && (string)k.Attribute("name") is { } name) yield return new(id, name);
    }
}
