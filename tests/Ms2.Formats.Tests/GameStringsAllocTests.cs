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
