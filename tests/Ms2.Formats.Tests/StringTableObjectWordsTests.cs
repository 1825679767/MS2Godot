using System.Text.RegularExpressions;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// CStringTable::Load runs CReservedWordTable::ReplaceObjectWords over every text of every table of table/string.xml that holds a
/// "$" (stringtable.cpp:631-647), so a reader of such a table never sees the words: the interact object names
/// ("Gather $item:30001033$") read with the item's name, as every other table's "$map", "$achieve", "$dungeonTitle" text does
/// (GitHub issue riyukuro/MS2Godot#228). <see cref="GameStrings.Table"/> does that load step for the client tables.
/// </summary>
[DataFixture]
public class StringTableObjectWordsTests
{
    static readonly Regex Token = new(@"\$([A-Za-z0-9_]+)(?::[^$]*)?\$", RegexOptions.CultureInvariant);

    static bool IsObjectWord(ReservedWords words, string name) => words.ObjectWordNames.Contains("$" + name);

    /// <summary>Every row of every client table that holds an object word, read from the data's own files.</summary>
    static List<(string Table, string Id, string Raw)> RawRowsWithObjectWords(PackSet packs, GameStrings text, ReservedWords words)
    {
        var rows = new List<(string, string, string)>();
        var doc = GameStrings.Parse(packs.Read("Xml", TablePath.Resolve(packs, "string.xml")));
        foreach (var k in doc.Root.Elements("key"))
        {
            string name = (string)k.Attribute("name");
            if (!text.IsClientTable(name)) continue;
            foreach (var lang in text.Languages)
            {
                var files = new List<string> { $"string/{lang}/{name}.xml" };
                files.AddRange(text.Parts(lang, name));
                foreach (var f in files.Where(f => packs.Exists("Xml", f)))
                    foreach (var e in GameStrings.Parse(packs.Read("Xml", f)).Root?.Descendants() ?? Enumerable.Empty<System.Xml.Linq.XElement>())
                    {
                        string raw = (string)e.Attribute("name") ?? (string)e.Attribute("uiDescription");
                        if (raw == null || !raw.Contains('$') || e.Attribute("id") == null) continue;
                        if (Token.Matches(raw).Any(m => IsObjectWord(words, m.Groups[1].Value))) rows.Add((name, (string)e.Attribute("id"), raw));
                    }
            }
        }
        return rows;
    }

    [Test]
    [GameData]
    public void InteractObjectNamesReadWithTheirItemNames()
    {
        using var packs = new PackSet(DataSets.Dir());
        var text = new GameStrings(packs, "en");
        var words = new ReservedWords(text, null);
        var table = text.Table("stringinteractobjectaction", "name");
        var items = text.Shared("itemname");
        var wants = new Dictionary<string, List<string>>();   // by id: the row of each language that has it
        foreach (var (name, id, raw) in RawRowsWithObjectWords(packs, text, words).Where(r => r.Table.Equals("stringinteractobjectaction", StringComparison.OrdinalIgnoreCase)))
        {
            // the row as the client builds it: each "$item:N$" is the item's name, "" for an id the item table does not have
            string want = Regex.Replace(raw, @"\$item:(\d+)\$", m => items.GetValueOrDefault(m.Groups[1].Value, ""));
            if (!wants.TryGetValue(id, out var l)) wants[id] = l = new();
            l.Add(want);
        }
        foreach (var (id, l) in wants)
        {
            Assert.That(table[id], Does.Not.Contain("$"), $"interact object {id} still holds a word");
            Assert.That(l, Does.Contain(table[id]), $"interact object {id}");
        }
        int checkedRows = wants.Count;
        TestContext.Out.WriteLine($"{DataSets.Var}: {checkedRows} interact object names with an object word");
        Assert.That(checkedRows, Is.GreaterThan(0));
    }

    [Test]
    [GameData]
    public void NoClientTableKeepsAnObjectWord()
    {
        using var packs = new PackSet(DataSets.Dir());
        var text = new GameStrings(packs, "en");
        var words = new ReservedWords(text, null);
        var left = new List<string>();
        var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int rows = 0;
        foreach (var (name, id, raw) in RawRowsWithObjectWords(packs, text, words))
        {
            rows++;
            foreach (Match m in Token.Matches(raw)) if (IsObjectWord(words, m.Groups[1].Value)) kinds["$" + m.Groups[1].Value] = kinds.GetValueOrDefault("$" + m.Groups[1].Value) + 1;
            bool attrName = name != "stringFieldEnterance";
            var t = text.Table(name, attrName ? "name" : "uiDescription");
            if (t.TryGetValue(id, out var got) && Token.Matches(got).Any(m => IsObjectWord(words, m.Groups[1].Value)))
                left.Add($"{name} {id}: {got}");
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {rows} client table rows with an object word ({string.Join(", ", kinds.Select(k => k.Key + " x" + k.Value))}), {left.Count} kept one");
        Assert.That(left, Is.Empty, string.Join("\n", left.Take(20)));
    }

    [Test]
    [GameData]
    public void ExpandingReadsNoTableTwice()
    {
        using var packs = new PackSet(DataSets.Dir());
        var text = new GameStrings(packs, "en");
        text.Table("stringinteractobjectaction", "name");
        // the words' own tables are read once each by the shared read, however many tables hold their words
        Assert.That(GameStrings.Reads(packs, "stringinteractobjectaction"), Is.EqualTo(1));
        Assert.That(GameStrings.Reads(packs, "itemname"), Is.LessThanOrEqualTo(1));
    }
}
