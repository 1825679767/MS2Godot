using System.Collections;
using System.Text;
using System.Text.RegularExpressions;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The constant and random option tables a made item's first tooltip reads (ItemTooltip.MadeRecord) come from the per-install
/// cache the setup step writes, not the XML, and are the tables the XML parse gives: every row, the GMS2 flag, and every
/// filled tooltip field of each item kind.
/// </summary>
[NonParallelizable]   // sets process-wide hooks the product reads
[DataFixture]
public class ItemOptionCacheTests
{
    static readonly string[] Pieces = { "itemoptionconstant", "itemoptionrandom" };

    [Test]
    [GameData]
    public void SetupWritesTheOptionTablesAndTheFirstReadTakesThem()
    {
        var packs = new PackSet(DataSets.Dir());
        var dir = Path.Combine(Path.GetTempPath(), "ms2-itemoption-" + Guid.NewGuid().ToString("N"));
        var store = new CacheStore(dir);
        var outcomes = new List<CacheStore.Outcome>();
        var (of, logged) = (CacheStore.Of, CacheStore.Logged);
        try
        {
            CacheStore.Of = p => p == packs ? store : null;
            CacheStore.Logged = outcomes.Add;
            Assert.That(GameTables.BuildCache(packs, "en", store), Is.True);
            Assert.That(ItemOptionTables.BuildCache(packs, store), Is.False, "built by GameTables.BuildCache");
            outcomes.Clear();
            var tables = new GameTables(packs, "en");
            var t = tables.ItemOptions;
            // the first made item reads both tables, once each, from the store
            Assert.That(t.CheckCache(), Is.Null, "the cached tables are the XML parse");
            // CheckCache read every row: a read row keeps the row, not its snapshot too
            Assert.That(t.SnapshotBytes, Is.Zero, "snapshot bytes held after every row is read");
            Assert.That(outcomes.Where(o => Pieces.Contains(o.Piece)).Select(o => (o.Piece, o.Source)),
                Is.EquivalentTo(Pieces.Select(p => (p, "cache"))));
            Assert.That(t.Loads[(int)ItemOptionTables.Table.Constants], Is.EqualTo(1));
            Assert.That(t.Loads[(int)ItemOptionTables.Table.Randoms], Is.EqualTo(1));
        }
        finally
        {
            (CacheStore.Of, CacheStore.Logged) = (of, logged);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    static readonly string[] Kinds = { "equip", "consumable", "pet", "mount", "furnishing", "skin" };

    static bool OfKind(ItemData d, string kind) => kind switch
    {
        "equip" => d.IsEquip && !d.HasSkinType,
        "consumable" => d.IsConsumable,
        "pet" => d.IsPetItem,
        "mount" => d.IsRideItem,
        "furnishing" => d.IsInstallItem,
        "skin" => d.IsEquip && d.HasSkinType,
        _ => false,
    };

    // a few items of each kind, the first of each item file (KMS itemdata/<nnn>.xml) or per-item file (GMS2)
    static Dictionary<string, List<int>> ItemsByKind(PackSet packs, ItemDataTable items, int perKind = 8)
    {
        var ids = new SortedSet<int>(PerItemFiles.Index(packs.List("Xml")).Keys);
        var rx = new Regex("<item id=\"(\\d+)\"");
        foreach (var name in packs.List("Xml").Where(n => n.StartsWith("itemdata/", StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal)))
            foreach (Match m in rx.Matches(Encoding.UTF8.GetString(packs.Read("Xml", name))).Take(60)) ids.Add(int.Parse(m.Groups[1].Value));
        var byKind = Kinds.ToDictionary(k => k, _ => new List<int>());
        foreach (int id in ids)
            if (items.Get(id) is { } d)
                foreach (var k in Kinds)
                    if (OfKind(d, k) && byKind[k].Count < perKind) byKind[k].Add(id);
        return byKind;
    }

    static string Filled(GameTables tables, string kind, IReadOnlyList<int> ids)
    {
        var model = new UiModel(tables);
        var sb = new StringBuilder();
        for (int i = 0; i < ids.Count; i++)
        {
            var item = Item.Create(tables.Items, ids[i], 5);
            var tip = new ItemTooltip(model, 0x80) { Localize = k => k };
            // equipment as the bag's compare shows it (the worn item beside), the rest alone
            bool ok = kind == "equip" && i + 1 < ids.Count ? tip.FillCompare(Item.Create(tables.Items, ids[i + 1], 5), item) : tip.Fill(item);
            sb.Append($"== {kind} {ids[i]} {ok}\n");
            Dump(sb, "", tip.Data);
        }
        return sb.ToString();
    }

    static void Dump(StringBuilder sb, string prefix, object v)
    {
        switch (v)
        {
            case IDictionary d:
                var keys = new List<string>();
                foreach (var k in d.Keys) keys.Add(k.ToString());
                keys.Sort(StringComparer.Ordinal);
                foreach (var k in keys) Dump(sb, prefix + "." + k, d[k]);
                break;
            case string s: sb.Append(prefix).Append(" = \"").Append(s).Append("\"\n"); break;
            case IEnumerable e:
                int i = 0;
                foreach (var x in e) Dump(sb, $"{prefix}[{i++}]", x);
                break;
            default: sb.Append(prefix).Append(" = ").Append(v).Append('\n'); break;
        }
    }

    [Test]
    [GameData]
    public void EveryTooltipKindFillsTheSameFromTheCache()
    {
        var dataDir = DataSets.Dir();
        var parsedPacks = new PackSet(dataDir);
        var cachedPacks = new PackSet(dataDir);
        var dir = Path.Combine(Path.GetTempPath(), "ms2-itemoption-tip-" + Guid.NewGuid().ToString("N"));
        var store = new CacheStore(dir);
        var outcomes = new List<CacheStore.Outcome>();
        var (of, logged) = (CacheStore.Of, CacheStore.Logged);
        try
        {
            CacheStore.Of = p => p == cachedPacks ? store : null;
            CacheStore.Logged = outcomes.Add;
            Assert.That(ItemOptionTables.BuildCache(cachedPacks, store), Is.True);
            var parsed = new GameTables(parsedPacks, "en");
            var cached = new GameTables(cachedPacks, "en");
            var byKind = ItemsByKind(parsedPacks, parsed.Items);
            foreach (var kind in Kinds)
            {
                TestContext.Out.WriteLine($"{DataSets.Name} {kind}: {string.Join(",", byKind[kind])}");
                if (byKind[kind].Count == 0) continue;   // a kind the data set's first rows do not hold
                string want = Filled(parsed, kind, byKind[kind]);
                Assert.That(Filled(cached, kind, byKind[kind]), Is.EqualTo(want), $"{kind} tooltip fields");
            }
            Assert.That(byKind["equip"], Is.Not.Empty);
            Assert.That(outcomes.Where(o => Pieces.Contains(o.Piece)).Select(o => (o.Piece, o.Source)),
                Is.EquivalentTo(Pieces.Select(p => (p, "cache"))), "the cached side read both tables from the store");
        }
        finally
        {
            (CacheStore.Of, CacheStore.Logged) = (of, logged);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    // the first tooltip's allocation (a GC landing in that fill is the in-game hitch's spread): with the field's prefetches done,
    // the first fill allocates about 15 MB parsing the two tables from the XML and about 1.3 MB reading the item's rows from the
    // cache (KMS; GMS2 126 MB and 11 MB)
    static long FirstFillBytes(GameTables tables, int id)
    {
        // as in game: the field's prefetches (item data, tooltip tables) run before the first hover
        tables.PrefetchItems(new[] { id }).Wait();
        tables.PrefetchItemTooltip().Wait();
        var tip = new ItemTooltip(new UiModel(tables), 0x80) { Localize = k => k };
        var item = Item.Create(tables.Items, id, 5);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.That(tip.Fill(item), Is.True);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [Test]
    [GameData]
    public void TheFirstTooltipReadsOnlyItsRowsFromTheCache()
    {
        var dataDir = DataSets.Dir();
        var parsedPacks = new PackSet(dataDir);
        var cachedPacks = new PackSet(dataDir);
        var dir = Path.Combine(Path.GetTempPath(), "ms2-itemoption-alloc-" + Guid.NewGuid().ToString("N"));
        var store = new CacheStore(dir);
        var (of, logged) = (CacheStore.Of, CacheStore.Logged);
        try
        {
            CacheStore.Of = p => p == cachedPacks ? store : null;
            CacheStore.Logged = _ => { };
            Assert.That(ItemOptionTables.BuildCache(cachedPacks, store), Is.True);
            var parsed = new GameTables(parsedPacks, "en");
            // an equipment item with a constant option row (a GMS2 item of make type 2 takes its options from the pick table instead),
            // so the fill reads one row from the cache; picked on tables of their own, so the parsed side's first fill still pays its table parse
            var pick = new GameTables(new PackSet(dataDir), "en");
            int id = ItemsByKind(parsedPacks, parsed.Items, 40)["equip"]
                .FirstOrDefault(i => pick.Items.Get(i) is { ConstantId: not 0 } d && (!d.IsGms2File || d.ConstantMakeType != 2) && pick.ItemOptions.ConstantOptions(d, 5) is { } c && c.Stat.Count + c.Special.Count > 0);
            Assume.That(id, Is.Not.Zero, "an equipment item with a constant option row in the data set's first rows");
            // the parsed side first: whatever process-wide state the first fill warms is paid there, not on the cached side
            long parse = FirstFillBytes(parsed, id);
            var cachedTables = new GameTables(cachedPacks, "en");
            long cache = FirstFillBytes(cachedTables, id);
            var rows = cachedTables.ItemOptions.RowsRead;
            TestContext.Out.WriteLine($"{DataSets.Name} first fill {id}: parse {parse / 1024} KB, cache {cache / 1024} KB, rows read {rows}");
            Assert.That(cache, Is.LessThan(parse / 4), "the first fill reads the option tables from the cache, not the XML");
            // the fill reads the item's own random and constant rows, not the whole tables (GMS2: 2.3 MB of rows)
            Assert.That(rows.Randoms, Is.InRange(0, 2), "random rows read");
            Assert.That(rows.Constants, Is.InRange(1, 2), "constant rows read (the item's own row, read from the cache)");
        }
        finally
        {
            (CacheStore.Of, CacheStore.Logged) = (of, logged);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
