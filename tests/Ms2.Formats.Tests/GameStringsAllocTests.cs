using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>What the string tables read while a field loads costs: the files of a table are found without a text made per entry
/// of the archive, a few ids are read without the rest of their table, and the feature levels are hashed once per pack set.</summary>
[DataFixture]
public class GameStringsAllocTests
{
    [Test, GameData]
    public void FindingATablesFilesMakesNoTextPerEntry()
    {
        using var packs = new PackSet(DataSets.Dir());
        var text = new GameStrings(packs, "en");
        int entries = packs.List("Xml").Count(), files = 0;
        void Run() => files = text.RowFiles("nosuchtable").Count();
        Run();
        long bytes = Alloc.Least(Run);
        TestContext.Out.WriteLine($"{DataSets.Name}: {entries} entries, {bytes} B");
        Assert.That(files, Is.Zero);
        Assert.That(entries, Is.GreaterThan(1000));
        Assert.That(bytes, Is.LessThan(4096), "a path text per entry took several MB");
        Assert.That(text.RowFiles("seasonname").Any(f => f.Count > 0) || text.RowFiles("stringcommon").Any(f => f.Count > 0), Is.True, "a table that is there is found");
    }

    [Test, GameData]
    public void AFewIdsReadAsInTheWholeTable()
    {
        using var packs = new PackSet(DataSets.Dir());
        foreach (var lang in new[] { "en", "kr" })
            foreach (var (name, attr) in new[] { ("stringcommon", "value"), ("itemnameplural", "name"), ("npctitle", "name") })
            {
                var text = new GameStrings(packs, lang);
                Dictionary<string, string> whole = null, few = null;
                long all = Alloc.Least(() => whole = text.Table(name, attr));
                var ids = whole.Keys.Where((_, i) => i % 97 == 0).Append("no such id").ToHashSet(StringComparer.Ordinal);
                long some = Alloc.Least(() => few = text.Table(name, attr, only: ids));
                TestContext.Out.WriteLine($"{DataSets.Name} {lang} {name}: {whole.Count} rows {all} B, {few.Count} of them {some} B");
                Assert.That(few, Is.EquivalentTo(whole.Where(p => ids.Contains(p.Key))), $"{lang} {name}");
                if (whole.Count > 1000) Assert.That(some, Is.LessThan(all * 8 / 10), $"{lang} {name}");
            }
    }

    /// <summary>The same for every string table of every language the data has, by every attribute its rows carry.</summary>
    [Test, GameData]
    public void AFewIdsReadAsInTheWholeTableInEveryLanguage()
    {
        using var packs = new PackSet(DataSets.Dir());
        var files = packs.List("Xml").Select(n => n.Split('/')).Where(p => p.Length == 3 && p[0].Equals("string", StringComparison.OrdinalIgnoreCase)
            && p[2].EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).Select(p => (Lang: p[1].ToLowerInvariant(), Name: p[2][..^4].ToLowerInvariant())).Distinct().ToList();
        int tables = 0, rows = 0;
        var bad = new List<string>();
        foreach (var lang in files.Select(f => f.Lang).Distinct().Order())
        {
            var text = new GameStrings(packs, lang);
            foreach (var name in files.Where(f => f.Lang == lang).Select(f => f.Name))
                foreach (var attr in new[] { "name", "value", "desc" })
                {
                    var whole = text.Table(name, attr);
                    if (whole.Count == 0) continue;
                    var ids = whole.Keys.Where((_, i) => i % 13 == 0).ToHashSet(StringComparer.Ordinal);
                    var few = text.Table(name, attr, only: ids);
                    tables++;
                    rows += few.Count;
                    if (few.Count != ids.Count || few.Any(p => !whole.TryGetValue(p.Key, out var t) || t != p.Value)) bad.Add($"{lang} {name} {attr}");
                }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {files.Count} files, {tables} tables, {rows} rows");
        Assert.That(tables, Is.GreaterThan(50));
        Assert.That(bad, Is.Empty);
    }

    [Test, GameData]
    public void TheFeatureLevelsAreHashedOnce()
    {
        using var packs = new PackSet(DataSets.Dir());
        using var again = new PackSet(DataSets.Dir());
        string stamp = LobbyFeatures.Stamp(packs);
        Assert.That(stamp, Has.Length.EqualTo(16));
        Assert.That(LobbyFeatures.Stamp(again), Is.EqualTo(stamp), "the levels of the same data");
        Assert.That(Alloc.Least(() => LobbyFeatures.Stamp(packs)), Is.Zero, "the least of up to 5 windows");
    }
}
