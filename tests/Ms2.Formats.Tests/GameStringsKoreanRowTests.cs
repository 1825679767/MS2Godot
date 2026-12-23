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

    [Test]
    public void KoreanStaysWhenKrIsTheFirstLanguage()
    {
        string korean = "\uD3EC\uB8E8\uB098";
        Assert.That(GameStrings.Replaces(korean, "Runa", koreanGivesWay: false), Is.False, "the kr folder is the one the game reads");
        Assert.That(GameStrings.Replaces("STRINGCOMMON_12_VALUE", "Runa", koreanGivesWay: false), Is.True, "a marker still takes the next language's text");
    }

    /// <summary>The strings the client asks for that no English table has: our own text, unless the data has a row that can be shown.</summary>
    [Test]
    public void OurOwnTextStandsInForAMissingRowAndForAKoreanOne()
    {
        const string key = "s_mastery_autominingbuff_button";
        string own = GameStrings.OwnCommonText[key], korean = "\uD3EC\uB8E8\uB098";
        var none = new Dictionary<string, string>();
        var hangul = new Dictionary<string, string> { [key] = korean, ["1"] = korean };
        var english = new Dictionary<string, string> { [key] = "Row" };
        Assert.That(GameStrings.Common(none, none)(key), Is.EqualTo(own));
        Assert.That(GameStrings.Common(none, none)("no_such_key"), Is.Null);
        Assert.That(GameStrings.Common(hangul, none, koreanGivesWay: true)(key), Is.EqualTo(own));
        Assert.That(GameStrings.Common(hangul, none)(key), Is.EqualTo(korean), "kr is the language the game reads");
        Assert.That(GameStrings.Common(hangul, none, koreanGivesWay: true)("1"), Is.EqualTo(korean), "only the listed strings have our text");
        Assert.That(GameStrings.Common(english, none, koreanGivesWay: true)(key), Is.EqualTo("Row"), "the data's row wins");
    }

    /// <summary>In both data sets an English player reads no Korean in the listed strings.</summary>
    [Test, GameData]
    public void TheListedStringsAreNeverKoreanForAnEnglishPlayer()
    {
        using var packs = new PackSet(DataSets.Dir());
        var common = new GameStrings(packs, "en").Common();
        foreach (string key in GameStrings.OwnCommonText.Keys)
        {
            string text = common(key);
            Assert.That(text, Is.Not.Null.And.Not.Empty, key);
            Assert.That(GameStrings.IsKorean(text), Is.False, key);
        }
    }

    [Test]
    public void ARawStringCommonKeyWithWordsIsAMarker()
    {
        Assert.That(GameStrings.IsUntranslated("STRINGCOMMON_S_MICROGAME_COUPLE_DANCE_FAIL_MESSAGE_VALUE"), Is.True);
        Assert.That(GameStrings.IsUntranslated("STRINGCOMMON_S_LIMIT_BREAK_2_VALUE"), Is.True);
        Assert.That(GameStrings.IsUntranslated("STRINGCOMMON_s_word_VALUE"), Is.False, "lower case is text");
        Assert.That(GameStrings.IsUntranslated("STRINGCOMMON_ARE_YOU_SURE?_VALUE"), Is.False, "other characters are text");
        Assert.That(GameStrings.IsUntranslated("Couple Dance Failed"), Is.False);
        Assert.That(GameStrings.Replaces("\uD3EC\uB8E8\uB098", "STRINGCOMMON_S_MICROGAME_COUPLE_DANCE_FAIL_MESSAGE_VALUE"), Is.False, "a raw key never replaces text");
    }

    /// <summary>
    /// stringcommon.xml: the en folder holds raw keys for ids it has no text for. In either language order no id shows one, and an
    /// id with kr text shows it (en first: the kr row of an id whose en row is a raw key; kr first: the kr row itself, never the
    /// en folder's raw key that used to replace it).
    /// </summary>
    [Test, GameData]
    public void NoStringCommonIdShowsARawKeyInEitherOrder()
    {
        using var packs = new PackSet(DataSets.Dir());
        var rows = new Dictionary<string, Dictionary<string, string>>();
        var repeated = new HashSet<string>();                    // an id with two rows in one language: which row shows is the feature/locale pick
        foreach (var lang in new[] { "en", "kr" })
        {
            var d = rows[lang] = new();
            if (packs.Exists("Xml", $"string/{lang}/stringcommon.xml"))
                foreach (var k in Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", $"string/{lang}/stringcommon.xml")).Descendants("key"))
                    if ((string)k.Attribute("id") is { } id && (string)k.Attribute("value") is { } v)
                    {
                        if (d.ContainsKey(id)) repeated.Add(id);
                        d[id] = v;
                    }
        }
        int rawRows = rows["en"].Values.Count(GameStrings.IsUntranslated);
        foreach (var first in new[] { "en", "kr" })
        {
            var table = new GameStrings(packs, first).Table("stringcommon", "value");
            int raw = table.Values.Count(v => GameStrings.IsUntranslated(v));
            int krText = 0, krTextShown = 0;
            foreach (var (id, kr) in rows["kr"])
            {
                if (string.IsNullOrEmpty(kr) || GameStrings.IsUntranslated(kr)) continue;
                if (!rows["en"].TryGetValue(id, out var en) || !GameStrings.IsUntranslated(en)) continue;
                krText++;
                if (table.TryGetValue(id, out var shown) && (shown == kr || repeated.Contains(id) && !GameStrings.IsUntranslated(shown) && shown.Length > 0)) krTextShown++;
            }
            TestContext.Out.WriteLine($"{DataSets.Name}, {first} first: {rawRows} raw key rows in en, {raw} raw keys in the table, {krTextShown} of {krText} ids with a raw key in en show the kr text");
            Assert.That(raw, Is.EqualTo(0), $"{first} first");
            Assert.That(krTextShown, Is.EqualTo(krText), $"{first} first: an id whose en row is a raw key shows the kr row");
        }
    }

    /// <summary>
    /// The game's order (kr first): the kr rows stand where the en folder's rows are other words (ban and reserved name lists, event
    /// titles, cutscene lines) or raw keys. Pinned on the ids the review named.
    /// </summary>
    [Test, GameData("kms")]
    public void KrFirstKeepsTheKrRowsOfTheTablesTheEnFolderHoldsOtherWordsIn()
    {
        using var packs = new PackSet(DataSets.Dir());
        var kr = new GameStrings(packs, "kr");
        Assert.That(kr.KoreanGivesWay, Is.False);
        foreach (var (table, attr) in new[] { ("banword", "name"), ("reserveidall", "name"), ("stringgameevent", "name"), ("stringmovie", "name"), ("stringcommon", "value") })
        {
            if (!packs.Exists("Xml", $"string/kr/{table}.xml")) continue;
            var t = kr.Table(table, attr);
            bool gated = kr.IsClientTable(table) || table == "stringcommon";
            int checkedRows = 0;
            var keys = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", $"string/kr/{table}.xml")).Descendants("key").ToList();
            var seen = keys.GroupBy(k => (string)k.Attribute("id")).ToDictionary(g => g.Key ?? "", g => g.Count());
            foreach (var k in keys)
            {
                if ((string)k.Attribute("id") is not { } id || seen[id] != 1 || (string)k.Attribute(attr) is not { } own || own.Length == 0 || GameStrings.IsUntranslated(own)) continue;
                if (gated && (k.Attribute("locale") != null || k.Attribute("feature") != null)) continue;    // the client tables skip rows of another locale / feature
                checkedRows++;
                Assert.That(t.TryGetValue(id, out var shown) && shown == own, Is.True, $"{table} {id}: kr first shows the kr row");
            }
            Assert.That(checkedRows, Is.GreaterThan(0), table);
            TestContext.Out.WriteLine($"{table}: {checkedRows} kr rows checked kr first");
        }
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
