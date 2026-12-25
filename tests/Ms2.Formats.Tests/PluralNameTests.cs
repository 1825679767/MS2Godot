using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The plural name tables (itemNamePlural, npcNamePlural) of the data hold ":s" as a marker: a bare ":s", "&lt;name&gt;:s", and the kr
/// rows "&lt;Korean name&gt;:s". The English quest tracker printed them as they are ("Gather &lt;Korean name&gt;:s (9/20)", "Defeat
/// &lt;npc&gt;:s (0/30)"). An English client builds the plural from the English singular name instead (<see cref="GameStrings.EnglishPlural"/>);
/// the kr, jp and cn clients read no plural table.
/// </summary>
[DataFixture]
public class PluralNameTests
{
    static readonly (string Plural, string Singular)[] Tables = { ("itemnameplural", "itemname"), ("npcnameplural", "npcname"), ("stringmasteryreceipenameplural", "stringmasteryreceipename") };

    [TestCase("Box", "Boxes"), TestCase("Gem", "Gems"), TestCase("Berry", "Berries"), TestCase("Key", "Keys"), TestCase("Dish", "Dishes")]
    [TestCase("Torch", "Torches"), TestCase("Buzz", "Buzzes"), TestCase("Moss", "Mosses"), TestCase("Scroll (Top)", "Scrolls (Top)"), TestCase("", "")]
    [TestCase("Knuckles", "Knuckles"), TestCase("Boots", "Boots"), TestCase("Cactus", "Cactuses"), TestCase("Iris", "Irises"), TestCase("Berry (Red)", "Berries (Red)")]
    [TestCase("Star 7", "Star 7"), TestCase("Gold Star (Thrown Weapon)", "Gold Stars (Thrown Weapon)")]
    public void SimpleEnglishRules(string singular, string plural) => Assert.That(GameStrings.EnglishPlural(singular), Is.EqualTo(plural));

    /// <summary>The ids the load builds the plural for: the row that wins for the id (the last available row of the first language
    /// that has one, as the table merges them) is the marker or Hangul. An id whose English row is plain text keeps that row, whatever
    /// the kr row says (npc 11000935: the English row is the data's own "Greedleses", the kr row "&lt;Hangul&gt;:s"). The merge is the
    /// load's own (<see cref="GameStrings.MergedRows"/>), so the feature and locale gate and the Korean-gives-way rule match it.</summary>
    static HashSet<string> MarkedIds(GameStrings text, string table)
        => text.MergedRows(table, "name").Where(kv => kv.Value.EndsWith(":s", StringComparison.Ordinal) || GameStrings.HasHangul(kv.Value)).Select(kv => kv.Key).ToHashSet();

    /// <summary>Every plural row of both tables: no marker is left, and no Hangul where the singular name has none.</summary>
    // a Chinese client reads the singular names, never these rows
    [Test, GameData("kms", "gms2")]
    public void NoPluralRowKeepsTheMarkerOrKoreanText()
    {
        using var packs = new PackSet(DataSets.Dir());
        var text = new GameStrings(packs, "en");
        int fixedRows = 0, keptKorean = 0;
        foreach (var (plural, singular) in Tables)
        {
            var rows = text.Table(plural, "name");
            var names = text.Shared(singular);
            var merged = text.MergedRows(plural, "name");
            var marked = MarkedIds(text, plural);
            // the set is the one the load rebuilds: every row the table holds differently from the merged text is marked, and the marked rows are in the table
            var rebuilt = rows.Where(kv => merged.TryGetValue(kv.Key, out var raw) && raw != kv.Value && !raw.Contains('$')).Select(kv => kv.Key).ToHashSet();
            Assert.That(rebuilt.IsSubsetOf(marked), Is.True, $"{plural}: rows rebuilt that are not marked");
            Assert.That(marked.All(id => rows.ContainsKey(id)), Is.True, $"{plural}: marked ids the table does not hold");
            Assert.That(marked.Count(id => rows[id] == merged[id]), Is.LessThanOrEqualTo(marked.Count / 20 + 5), $"{plural}: marked rows the load left as they were");
            foreach (var (id, value) in rows)
            {
                Assert.That(value, Does.Not.EndWith(":s"), $"{plural} {id}");
                // an id the singular table has no row for (the later GMS2 build's kr-only plural of a Level60Item earring) has no English
                // name to build the plural from: the Korean text stays, as the singular's own fallback would
                if (!names.ContainsKey(id)) { if (GameStrings.HasHangul(value)) keptKorean++; }
                else if (!GameStrings.HasHangul(names[id])) Assert.That(GameStrings.HasHangul(value), Is.False, $"{plural} {id}: {value}");
            }
            foreach (var id in marked)
            {
                // a marked row is built from the singular name (or the English text before the marker), never kept
                Assert.That(rows.GetValueOrDefault(id, ""), Does.Not.EndWith(":s"), $"{plural} {id}");
                // a name already plural is not pluralised again ("Knuckles", never "Knuckleses")
                if (names.GetValueOrDefault(id, "").EndsWith("es", StringComparison.Ordinal)) Assert.That(rows.GetValueOrDefault(id, ""), Does.Not.EndWith("eses"), $"{plural} {id}");
                fixedRows++;
            }
            // the data's own plain English rows are kept as they are ("Greedleses"); none of the rows built here is a double plural
            int builtDouble = marked.Count(id => rows.TryGetValue(id, out var v) && (v.EndsWith("eses", StringComparison.Ordinal) || v.EndsWith("ssses", StringComparison.Ordinal)));
            Assert.That(builtDouble, Is.Zero, $"{plural}: rows built from the singular name that read as a double plural");
            TestContext.Out.WriteLine($"{DataSets.Name}: {plural} {rows.Count} rows, {marked.Count} with the marker or Hangul, {rows.Count(kv => !marked.Contains(kv.Key) && kv.Value.EndsWith("eses", StringComparison.Ordinal))} plain data rows ending eses (kept)");
        }
        Assert.That(fixedRows, Is.GreaterThan(0));
        // Korean rows kept for want of a singular row: 61 on the later GMS2 build, none on the other data sets
        TestContext.Out.WriteLine($"{DataSets.Name}: {keptKorean} Korean plural rows with no singular row (kept)");
        Assert.That(keptKorean, Is.LessThanOrEqualTo(DataSets.IsLaterGms2Build(packs) ? 61 : 0), "Korean plural rows kept because the singular table has no row");
    }

    /// <summary>A row without the marker and without Hangul stays as the data has it.</summary>
    [Test, GameData]
    public void PlainPluralRowsStayVerbatim()
    {
        using var packs = new PackSet(DataSets.Dir());
        var text = new GameStrings(packs, "en");
        var plain = new Dictionary<string, string>();
        var seen = new HashSet<string>();
        foreach (var lang in text.Languages.Take(1))
            foreach (var f in new[] { $"string/{lang}/itemnameplural.xml" }.Concat(text.Parts(lang, "itemnameplural")).Where(f => packs.Exists("Xml", f)))
                foreach (var e in GameStrings.Parse(packs.Read("Xml", f)).Root?.Descendants() ?? Enumerable.Empty<System.Xml.Linq.XElement>())
                {
                    string raw = (string)e.Attribute("name"), id = (string)e.Attribute("id");
                    if (raw == null || id == null) continue;
                    // an id in two rows (two files of the language) is left out: which one the table takes is not this test's matter
                    if (!seen.Add(id)) { plain.Remove(id); continue; }
                    if (raw.Length != 0 && !raw.Contains('$') && !GameStrings.IsUntranslated(raw) && !raw.EndsWith(":s", StringComparison.Ordinal) && !GameStrings.HasHangul(raw))
                        plain[id] = raw;
                }
        var rows = text.Table("itemnameplural", "name");
        Assert.That(plain, Is.Not.Empty);
        int present = 0, same = 0;
        foreach (var (id, raw) in plain)
        {
            // an id the table's own read leaves out (the KMS en folder has rows the loader does not take) is not this test's matter
            if (!rows.TryGetValue(id, out var got)) continue;
            present++;
            if (got == raw) same++;
        }
        // a plain row is never rewritten by the marker rule; the few ids whose row the table takes from another language file differ before and after it alike
        Assert.That(same, Is.GreaterThan(present * 98 / 100), $"{present - same} of {present} plain rows differ");
        Assert.That(present, Is.GreaterThan(plain.Count * 9 / 10));
    }

    /// <summary>The tracker lines "Gather &lt;item&gt; (9/20)" and "Defeat &lt;npc&gt; (0/30)" read the plural words of a marked row as the English plural.</summary>
    [Test, GameData]
    public void TrackerLinesReadThePluralOfTheSingularName()
    {
        using var packs = new PackSet(DataSets.Dir());
        var text = new GameStrings(packs, "en");
        var words = new ReservedWords(text, null);
        int checkedRows = 0;
        foreach (var (plural, singular, word) in new[] { ("itemnameplural", "itemname", "$itemPlural"), ("npcnameplural", "npcname", "$npcNamePlural") })
        {
            var names = text.Shared(singular);
            foreach (var id in MarkedIds(text, plural))
            {
                string name = names.GetValueOrDefault(id, "");
                if (name.Length == 0 || GameStrings.HasHangul(name) || checkedRows > 400) continue;
                string line = words.ReplaceObjectWords($"Gather {word}:{id}$ (9/20)");
                Assert.That(line, Does.Not.Contain(":s"));
                Assert.That(GameStrings.HasHangul(line), Is.False, line);
                checkedRows++;
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {checkedRows} marked rows through the tracker word");
    }

    /// <summary>The npc rows "male:s" and "female:s" of the KMS data.</summary>
    [Test, GameData("kms")]
    public void MaleAndFemaleNpcRowsReadPlural()
    {
        using var packs = new PackSet(DataSets.Dir());
        var text = new GameStrings(packs, "en");
        var rows = text.Table("npcnameplural", "name");
        Assert.That(rows["2040998"], Is.EqualTo("males"));
        Assert.That(rows["2040999"], Is.EqualTo("females"));
    }

    /// <summary>The kr client reads no plural table: its plural words are the singular names, so nothing changes there.</summary>
    [Test, GameData("kms")]
    public void KoreanClientIsUnchanged()
    {
        using var packs = new PackSet(DataSets.Dir());
        var text = new GameStrings(packs, "kr");
        var words = new ReservedWords(text, null);
        var items = text.Shared("itemname");
        string id = items.Keys.First(k => items[k].Length != 0);
        Assert.That(words.ReplaceObjectWords($"$itemPlural:{id}$"), Is.EqualTo(items[id]));
    }
}
