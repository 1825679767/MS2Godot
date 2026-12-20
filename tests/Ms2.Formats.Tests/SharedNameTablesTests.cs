using System.Diagnostics;
using System.Globalization;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The npc name, npc title and map name tables (string tables 2, 19 and 3) are read once per data set: the npc table's row
/// names, the reserved words of every surface that makes its own (the guide, the loading tips) and the minimap all get the
/// same rows (<see cref="GameStrings.Shared"/>), and the rows are the ones <see cref="GameStrings.Table"/> reads.
/// </summary>
[DataFixture]
public class SharedNameTablesTests
{
    static readonly string[] Names = { "npcname", "npctitle", "npcfunctionname", "mapname" };

    [Test]
    [GameData]
    public void EveryReaderSharesOneRead()
    {
        using var packs = new PackSet(DataSets.Dir());
        var npcs = new NpcTable(packs, "en");
        var words = new ReservedWords(new GameStrings(packs, "en"), null);
        var icons = new MinimapIcons(packs, npcs, new GameStrings(packs, "en"), new Dictionary<int, List<int>>(), new HashSet<int>());
        var other = new ReservedWords(new GameStrings(packs, "en"), null);   // a surface's own words (the guide, the loading tips)
        int npc = npcs.Rows.First(r => !string.IsNullOrEmpty(r.Name)).Id;
        foreach (var w in new[] { words, other })
        {
            w.Lookup("npcname", npc);
            w.NpcDisplayName(npc);
            w.Lookup("mapname", 2000001);
        }
        icons.MapName(2000001);
        var reads = Names.Select(n => $"{n} {GameStrings.Reads(packs, n)}").ToList();
        TestContext.Out.WriteLine($"{DataSets.Var}: reads {string.Join(", ", reads)}");
        foreach (var n in Names) Assert.That(GameStrings.Reads(packs, n), Is.EqualTo(1), n);
    }

    /// <summary>
    /// First reads on several threads at once (the field's npc prefetch is a worker's): each table is read once and every
    /// thread gets its rows object, while reads of the other shared table and of an unshared one go on beside it.
    /// </summary>
    [Test]
    [GameData]
    public void ConcurrentFirstReadsShareOneRead()
    {
        using var packs = new PackSet(DataSets.Dir());
        string[] names = { "npcname", "mapname", "npctitle", "npcfunctionname", "itemname" };
        const int threads = 10;
        var got = new IReadOnlyDictionary<string, string>[threads];
        var failed = new Exception[threads];
        using var start = new Barrier(threads);
        var run = Enumerable.Range(0, threads).Select(i => new Thread(() =>
        {
            try
            {
                start.SignalAndWait();
                var strings = new GameStrings(packs, "en");
                string n = names[i % names.Length];
                got[i] = GameStrings.SharedNames.Contains(n) ? strings.Shared(n) : strings.Table(n, "name");
            }
            catch (Exception e) { failed[i] = e; }
        })).ToList();
        run.ForEach(t => t.Start());
        run.ForEach(t => t.Join());
        Assert.That(failed.Where(e => e != null), Is.Empty);
        for (int i = 0; i < names.Length; i++)
        {
            var n = names[i];
            Assert.That(got[i], Is.Not.Null.And.Not.Empty, n);
            if (GameStrings.SharedNames.Contains(n))
            {
                Assert.That(got[i + names.Length], Is.SameAs(got[i]), n + ": one rows object");
                Assert.That(GameStrings.Reads(packs, n), Is.EqualTo(1), n);
            }
            else Assert.That(GameStrings.Reads(packs, n), Is.EqualTo(2), n + ": an unshared table is read by each reader");
        }
    }

    /// <summary>
    /// The int view follows the client's loader (CStringTable FUN_141814310, stringtable.cpp:1076): a row with empty text is not
    /// stored, and of two rows whose ids parse to the same number the later one is (CAtlMap::SetAt). The data sets have neither
    /// case with two texts, so made rows show it.
    /// </summary>
    [Test]
    [GameData]
    public void SharedIdsSkipEmptyRowsAndKeepTheLaterRow()
    {
        using var packs = new PackSet(DataSets.Dir());   // its own shared set: the made table reaches no other test
        var strings = new GameStrings(packs, "en");
        strings.Adopt("madeids", new Dictionary<string, string>
        {
            ["00000005"] = "first", ["5"] = "later", ["00000007"] = "seven", ["7"] = "", ["8"] = null, ["word"] = "x",
        });
        Assert.That(strings.SharedIds("madeids"), Is.EquivalentTo(new Dictionary<int, string> { [5] = "later", [7] = "seven" }));
    }

    [Test]
    [GameData]
    public void SharedRowsAreTheTableRows()
    {
        using var packs = new PackSet(DataSets.Dir());
        var strings = new GameStrings(packs, "en");
        foreach (var n in Names)
        {
            strings.Table(n, "name");   // warm: the archive index
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            var table = strings.Table(n, "name");
            double ms = sw.Elapsed.TotalMilliseconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - b0;
            TestContext.Out.WriteLine($"{DataSets.Var}: {n} {table.Count} rows, one read {bytes / 1048576.0:F2} MB {ms:F1} ms");
            if (n == "mapname") table = DesignLabField.WithMapName(table);   // the one own row: the Design Lab's English name
            var shared = strings.Shared(n);
            Assert.That(shared, Is.EquivalentTo(table), n);
            Assert.That(new GameStrings(packs, "en").Shared(n), Is.SameAs(shared), n + ": one rows object per data set");
            // the client's int view (CStringTable FUN_141814310): empty rows skipped, SetAt by the number the id parses to, the
            // later row winning. Two rows of one number have one text (KMS npcname: 02040998 and 2040998), so the rows' order
            // never changes a name
            var ids = new Dictionary<int, string>();
            List<string> same = new(), differ = new();
            foreach (var (k, v) in table)
            {
                if (string.IsNullOrEmpty(v) || !int.TryParse(k, out int id)) continue;
                if (ids.TryGetValue(id, out var had)) (had == v ? same : differ).Add(k);
                ids[id] = v;   // SetAt: the later row
            }
            if (same.Count != 0) TestContext.Out.WriteLine($"{DataSets.Name}: {n} rows whose number an earlier row with the same text has: {string.Join(" ", same)}");
            Assert.That(differ, Is.Empty, n + ": ids that parse to a number an earlier row with another text has");
            Assert.That(strings.SharedIds(n), Is.EquivalentTo(ids), n);
            var words = new ReservedWords(new GameStrings(packs, "en"), null);
            foreach (var id in ids.Keys.Take(500)) Assert.That(words.Lookup(n, id), Is.EqualTo(ids[id]), $"{n} {id}");
        }
        var npcs = new NpcTable(packs, "en");
        var names = strings.Table("npcname", "name");
        var icons = new MinimapIcons(packs, npcs, new GameStrings(packs, "en"), new Dictionary<int, List<int>>(), new HashSet<int>());
        var maps = strings.Table("mapname", "name");
        int checkedMaps = 0;
        foreach (var k in maps.Keys)
            if (int.TryParse(k, out int id))
            {
                string want = maps.TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var s) || maps.TryGetValue(id.ToString("D8", CultureInfo.InvariantCulture), out s) ? s : null;
                Assert.That(icons.MapName(id), Is.EqualTo(want), $"map {id}");
                checkedMaps++;
            }
        foreach (var row in npcs.Rows)
            Assert.That(row.Name, Is.EqualTo(names.GetValueOrDefault(row.Id.ToString(CultureInfo.InvariantCulture))), $"npc {row.Id}");
        Assert.That(checkedMaps, Is.GreaterThan(0));
    }
}
