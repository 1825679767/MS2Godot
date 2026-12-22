using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The client's string table loader SetAts every row it keeps, in file order, so the last available row of an id wins, and
/// it skips a row with no text (customValue loader FUN_141814310, stringtable.cpp:1076-1106: IsElementAvailable at 1096,
/// IsEmpty at 1102, SetAt at 1105). The race name loader (LoadRaceNames @0x141813f10) has no empty check. A table read
/// here keeps that order inside a language and then falls back to the next language only for ids the first one lacks.
/// </summary>
[DataFixture]
public class StringTableRowOrderTests
{
    static bool Available(PackSet packs, System.Xml.XmlReader r) =>
        FeatureElements.IsAvailable(packs, r.GetAttribute("locale") ?? "", r.GetAttribute("feature") ?? "");

    /// <summary>Per language, the rows of one table the client keeps (available, with a text), in file order: the table file, then its parts.</summary>
    static List<List<(string Id, string Text)>> KeptRows(PackSet packs, GameStrings strings, string name, string attr, bool skipEmpty)
    {
        var result = new List<List<(string, string)>>();
        foreach (var lang in strings.Languages)
        {
            var files = new List<string>();
            if (packs.Exists("Xml", $"string/{lang}/{name}.xml")) files.Add($"string/{lang}/{name}.xml");
            files.AddRange(strings.Parts(lang, name));
            var rows = new List<(string, string)>();
            foreach (var f in files)
                foreach (var r in Ms2.Formats.Text.XmlRows.Elements(packs.Read("Xml", f), "key"))
                {
                    if (r.GetAttribute("id") is not { } id || !Available(packs, r)) continue;
                    var text = r.GetAttribute(attr);
                    if (skipEmpty && string.IsNullOrEmpty(text)) continue;
                    rows.Add((id, text));
                }
            result.Add(rows);
        }
        return result;
    }

    static readonly System.Text.RegularExpressions.Regex HangulRun = new(@"[\uAC00-\uD7A3\u1100-\u11FF\u3130-\u318F]");
    static readonly System.Text.RegularExpressions.Regex ParticleToken = new(@"\$pp2?:[^$]*\$");

    /// <summary>The test's own Korean-text check (Hangul outside the particle tokens), not the code under test's.</summary>
    static bool Korean(string text) => !string.IsNullOrEmpty(text) && HangulRun.IsMatch(ParticleToken.Replace(text, ""));

    static readonly System.Text.RegularExpressions.Regex Placeholder = new(@"^[A-Z]+_[0-9]+_[A-Z]+$");

    /// <summary>
    /// What the table gives an id (<paramref name="perLanguage"/> keeps the rows with no text when the table skips them): the first
    /// language with a real text for it, its last row; else the first placeholder or marker text, unless a language read before it
    /// has an available row with no text for the id (then none), and a bare placeholder key goes when any language has such a row.
    /// null = no entry.
    /// </summary>
    static string Expected(List<List<(string Id, string Text)>> perLanguage, string id, bool skipEmpty, bool koreanGivesWay)
    {
        string marker = null, chosen = null;
        bool claimed = false;
        foreach (var rows in perLanguage)
        {
            var all = rows.Where(r => r.Id == id).Select(r => r.Text).ToList();
            if (all.Count == 0) continue;
            var own = skipEmpty ? all.Where(t => !string.IsNullOrEmpty(t)).ToList() : all;
            if (own.Count > 0)
            {
                var real = own.LastOrDefault(t => !GameStrings.IsUntranslated(t));
                if (real != null)
                {
                    // Korean text of an earlier language gives way to a later language's real text without Hangul, unless kr is first
                    if (chosen == null || koreanGivesWay && Korean(chosen) && real.Length > 0 && !Korean(real)) chosen = real;
                    if (!koreanGivesWay || !Korean(chosen)) return chosen;
                    continue;
                }
                if (marker == null && !claimed) marker = own[^1];
            }
            if (skipEmpty && all.Any(string.IsNullOrEmpty)) claimed = true;
        }
        if (chosen != null) return chosen;
        if (marker != null && skipEmpty && claimed && Placeholder.IsMatch(marker)) return null;
        return marker;
    }

    /// <summary>
    /// Whole list: every table of table/string.xml. Each id has the text of the last available row of the first language that
    /// has one (Korean text of it gives way to a later language's real text without Hangul, unless kr is the first language: the game's
    /// own order). Counts the ids with two available rows of different text (the ones the old first-row rule got wrong).
    /// </summary>
    [GameData]
    [DataCase("MS2_GMS2_DATA", "en")]
    [DataCase("MS2_DATA", "en")]
    [DataCase("MS2_GMS2_DATA", "kr")]
    [DataCase("MS2_DATA", "kr")]
    public void EveryClientStringTableKeepsTheLastAvailableRow(string variable, string first)
    {
        string data = variable == "MS2_DATA" ? RcGap.KmsData() : RcGap.Data(variable);
        using var packs = new PackSet(data);
        var strings = new GameStrings(packs, first);
        bool koreanGivesWay = first != "kr";
        var path = TablePath.Resolve(packs, "string.xml");
        Assert.That(path, Is.Not.Null);
        var tables = Ms2.Formats.Text.XmlRows.Elements(packs.Read("Xml", path), "key")
            .Where(k => k.GetAttribute("name") != null && Available(packs, k))
            .Select(k => k.GetAttribute("name").ToLowerInvariant()).Distinct().ToList();
        int checkedTables = 0, ids = 0, duplicated = 0, filled = 0, dropped = 0, held = 0;
        var dupExamples = new List<string>();
        foreach (var name in tables)
        {
            string attr = null;
            foreach (var lang in strings.Languages)
            {
                if (!packs.Exists("Xml", $"string/{lang}/{name}.xml")) continue;
                attr = GameStrings.Parse(packs.Read("Xml", $"string/{lang}/{name}.xml")).Descendants("key")
                    .SelectMany(r => r.Attributes().Select(a => a.Name.LocalName)).FirstOrDefault(a => a is not ("id" or "locale" or "feature" or "class"));
                if (attr != null) break;
            }
            if (attr == null) continue;
            bool skipEmpty = name != "racename";
            var perLanguage = KeptRows(packs, strings, name, attr, false);   // the rows with no text too
            var table = strings.Table(name, attr);
            // CStringTable::Load replaces the object words of every text it reads, so the table holds the expanded text
            var words = strings.LoadsAttribute(name, attr) ? new ReservedWords(strings, null) : null;
            // the English plural tables mark a plural ":s" (or hold Hangul): the load builds the plural from the singular name instead
            // (the exact words are PluralNameTests'), so such a row only has to read as no marker
            bool pluralFixed = name is "itemnameplural" or "npcnameplural" or "stringmasteryreceipenameplural" && attr == "name" && first is not ("kr" or "jp" or "cn");
            var allIds = perLanguage.SelectMany(l => l.Select(r => r.Id)).Distinct().ToList();
            if (allIds.Count == 0) continue;
            foreach (var id in allIds)
            {
                var expected = Expected(perLanguage, id, skipEmpty, koreanGivesWay);
                if (GameStrings.IsUntranslated(expected)) expected = null;   // a marker no language has a real text for is no text
                if (expected != null && words != null && expected.Contains('$')) expected = words.ReplaceObjectWords(expected);
                Assert.That(table.TryGetValue(id, out var got), Is.EqualTo(expected != null), $"{name} {id} has an entry only with a text");
                if (expected != null && pluralFixed && (expected.EndsWith(":s", StringComparison.Ordinal) || expected.Any(c => c >= '\uAC00' && c <= '\uD7A3')))
                    Assert.That(got, Does.Not.EndWith(":s"), $"{name} {id} reads as a plural name");
                else if (expected != null) Assert.That(got, Is.EqualTo(expected), $"{name} {id}");
                else if (perLanguage.Any(l => l.Any(r => r.Id == id && !string.IsNullOrEmpty(r.Text)))) held++;
            }
            foreach (var rows in perLanguage)
                foreach (var g in rows.Where(r => !skipEmpty || !string.IsNullOrEmpty(r.Text)).GroupBy(r => r.Id).Where(g => g.Select(r => r.Text).Distinct().Count() > 1))
                {
                    duplicated++;
                    dupExamples.Add($"{name} {g.Key}");
                }
            if (skipEmpty)
            {
                // ids a row with no text used to hide: filled from another language, or with no text at all (no entry)
                foreach (var id in allIds)
                {
                    bool emptyFirst = perLanguage.Any(l => l.Any(r => r.Id == id) && l.Where(r => r.Id == id).All(r => string.IsNullOrEmpty(r.Text)));
                    if (emptyFirst && table.ContainsKey(id)) filled++;
                    if (!table.ContainsKey(id)) dropped++;
                }
            }
            ids += allIds.Count;
            checkedTables++;
        }
        TestContext.Out.WriteLine($"{variable} ({first} first): {checkedTables} tables, {ids} ids, {duplicated} ids with two available rows of different text ({string.Join(", ", dupExamples)}), {filled} ids with an empty row in a language that now take another language's text, {dropped} with no entry ({held} of them held back as placeholders)");
        Assert.That(checkedTables, Is.GreaterThan(20));
        if (variable == "MS2_GMS2_DATA") Assert.That(duplicated, Is.GreaterThan(0), "the GMS2 data has ids with two available rows");
    }

    /// <summary>The ids the issue names, by literal text (the GMS2 data's second row).</summary>
    [Test, GameData("gms2")]
    public void TheGms2DuplicateRowsGiveTheLaterText()
    {
        using var packs = new PackSet(RcGap.Data("MS2_GMS2_DATA"));
        var strings = new GameStrings(packs, "en");
        Assert.That(strings.Table("stringfieldenterance", "name")["23006003"], Is.EqualTo("Hard Shadow Altar"));
        Assert.That(strings.Table("npcfunctionname", "name")["11003405"], Is.EqualTo("Lucky Pig Coin Shop"));
    }

    /// <summary>A row with no text does not hide the next language's text: no entry of a client table is empty (race names excepted).</summary>
    [GameData]
    [DataCase("MS2_GMS2_DATA")]
    [DataCase("MS2_DATA")]
    public void NoClientTableEntryIsEmpty(string variable)
    {
        string data = variable == "MS2_DATA" ? RcGap.KmsData() : RcGap.Data(variable);
        using var packs = new PackSet(data);
        var strings = new GameStrings(packs, "en");
        foreach (var name in new[] { "mapname", "npcname", "itemname", "skillname", "npcfunctionname", "stringfieldenterance" })
            if (packs.Exists("Xml", $"string/en/{name}.xml") || packs.Exists("Xml", $"string/kr/{name}.xml"))
                Assert.That(strings.Table(name, "name").Where(kv => string.IsNullOrEmpty(kv.Value)).Select(kv => kv.Key), Is.Empty, name);
    }

    static bool HasHangul(string t) => t != null && t.Any(c => c is >= '\uAC00' and <= '\uD7A3');

    /// <summary>
    /// The kr folder leaves four NPC titles empty (an available row with no text) and the en folder holds only the placeholder key
    /// for them. A placeholder is no text: the id has no entry, so the NPC shows its name alone (FUN_1401aa6a0: the title is "" and
    /// stringtable.cpp:1102, :711).
    /// </summary>
    [GameData("kms")]
    [TestCase(11004101, "Carbona")]
    [TestCase(11004102, "Casanova")]
    [TestCase(11004618, "Kusman")]
    [TestCase(11004619, "Payan")]
    public void AnNpcTitleThatTheDefaultLanguageLeavesEmptyShowsNoPlaceholder(int id, string name)
    {
        using var packs = new PackSet(RcGap.KmsData());
        var strings = new GameStrings(packs, "kr");
        var words = new ReservedWords(strings, null);
        Assume.That(words.Lookup("npcname", id), Is.Not.Empty.And.Matches(@"^[\x20-\x7E]+$"), "the kr folder of this data holds English names");
        // the KMS client data's kr folder gives these ids a real title (feature Fame_Geo01); only the restored data leaves the row empty
        var krTitles = System.Xml.Linq.XDocument.Load(packs.OpenRead("Xml", "string/kr/npctitle.xml"));
        Assume.That(krTitles.Descendants("key").Where(k => (string)k.Attribute("id") == id.ToString()).Select(k => (string)k.Attribute("name")),
            Is.Not.Empty.And.All.Empty, "the kr folder of this data leaves the title empty");
        Assert.That(strings.Table("npctitle", "name").ContainsKey(id.ToString()), Is.False, "npctitle");
        Assert.That(words.Lookup("npctitle", id), Is.Empty);
        Assert.That(words.NpcDisplayName(id), Is.EqualTo(name));
        // the preferred language en reads the same: its own table holds the placeholder, the kr row is empty
        var en = new ReservedWords(new GameStrings(packs, "en"), null);
        Assert.That(en.NpcDisplayName(id), Is.EqualTo(name));
    }

    /// <summary>A text from another language still fills an id whose own row is empty, when it is a real text.</summary>
    [Test, GameData("kms")]
    public void AnEmptyRowStillTakesAnotherLanguagesRealText()
    {
        using var packs = new PackSet(RcGap.KmsData());
        var items = new GameStrings(packs, "en").Table("itemname", "name");
        Assume.That(items.GetValueOrDefault("13100227"), Is.Not.Null.And.Not.Empty);
        Assume.That(HasHangul(items["13100227"]), Is.False, "the kr folder of this data holds English item names");
        Assert.That(items["13100227"], Is.EqualTo("Cherry Blossom Dagger"));
    }

    /// <summary>
    /// Whole list: every client string table, in en and in the default language kr: no entry is a bare placeholder key
    /// (TABLE_id_ATTRIBUTE) when any language has a real text or an empty row for the id. The only keys left are the ones
    /// that are the id's only text in every language (the GMS2 data has no kr folder: 332 ids such as itemname 11301272, which the
    /// restored data's kr folder fills: mostly English, but the shadow buff texts and a few item names there are Korean, as
    /// a kr client shows them); those stay as the data has them, as a ":[F]" marker does.
    /// </summary>
    [GameData]
    [DataCase("MS2_GMS2_DATA", "en")]
    [DataCase("MS2_DATA", "en")]
    [DataCase("MS2_DATA", "kr")]
    public void NoClientTableEntryIsAPlaceholderKey(string variable, string language)
    {
        string data = variable == "MS2_DATA" ? RcGap.KmsData() : RcGap.Data(variable);
        using var packs = new PackSet(data);
        var strings = new GameStrings(packs, language);
        var path = TablePath.Resolve(packs, "string.xml");
        var tables = Ms2.Formats.Text.XmlRows.Elements(packs.Read("Xml", path), "key")
            .Where(k => k.GetAttribute("name") != null && Available(packs, k))
            .Select(k => k.GetAttribute("name").ToLowerInvariant()).Distinct().ToList();
        int checkedTables = 0, entries = 0, onlyText = 0;
        var left = new List<string>();
        foreach (var name in tables)
        {
            string attr = null;
            foreach (var lang in strings.Languages)
            {
                if (!packs.Exists("Xml", $"string/{lang}/{name}.xml")) continue;
                attr = GameStrings.Parse(packs.Read("Xml", $"string/{lang}/{name}.xml")).Descendants("key")
                    .SelectMany(r => r.Attributes().Select(a => a.Name.LocalName)).FirstOrDefault(a => a is not ("id" or "locale" or "feature" or "class"));
                if (attr != null) break;
            }
            if (attr == null) continue;
            var table = strings.Table(name, attr);
            entries += table.Count;
            var keys = table.Where(kv => kv.Value != null && Placeholder.IsMatch(kv.Value)).ToList();
            if (keys.Count > 0)
            {
                var rows = KeptRows(packs, strings, name, attr, false);
                foreach (var kv in keys)
                {
                    var own = rows.SelectMany(l => l).Where(r => r.Id == kv.Key).Select(r => r.Text).ToList();
                    if (own.All(t => !string.IsNullOrEmpty(t) && Placeholder.IsMatch(t))) onlyText++;
                    else left.Add($"{name} {kv.Key} '{kv.Value}'");
                }
            }
            checkedTables++;
        }
        TestContext.Out.WriteLine($"{variable} {language}: {checkedTables} tables, {entries} entries, {left.Count} placeholder keys with another text or an empty row for the id, {onlyText} that are the id's only text");
        Assert.That(left, Is.Empty);
        if (variable == "MS2_DATA") Assert.That(onlyText, Is.Zero, "the restored and raw KMS data have a real text for every placeholder key");
        Assert.That(checkedTables, Is.GreaterThan(20));
    }

    [Test]
    public void ABareKeyIsUntranslatedAndARealTextIsNot()
    {
        foreach (var t in new[] { "NPCTITLE_11004101_NAME", "ITEMNAME_13100227_NAME", "ACHIEVEDESCRIPTION_1_DESC" })
            Assert.That(GameStrings.IsUntranslated(t), Is.True, t);
        foreach (var t in new[] { "", "Carbona", "NPCTITLE_NAME", "NPCTITLE_11004101", "NPCTITLE_11004101_NAME Carbona", "npctitle_1_name", "NPC2_1_NAME", "HP_1_2_MAX" })
            Assert.That(GameStrings.IsUntranslated(t), Is.False, t);
    }
}
