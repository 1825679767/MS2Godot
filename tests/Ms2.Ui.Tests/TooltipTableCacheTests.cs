using System.Text.RegularExpressions;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The small tables an item tooltip reads (set items, merge options, extraction, enchant transform, beauty coupons, housing,
/// gacha boxes) and the item models come from the per-install cache the setup step writes, not from their XML, and hold what
/// the XML parse gives.
/// </summary>
[NonParallelizable]   // sets process-wide hooks the product reads
[DataFixture]
public class TooltipTableCacheTests
{
    static readonly string[] Pieces = { "setitems", "mergeoptions", "itemextraction", "enchanttransform", "beautycoupons", "housing", "gachaboxes" };

    // the tables read for real: a kept parse of each, and one row looked up where the table reads on the lookup
    static void ReadAll(GameTables t)
    {
        _ = (t.SetItems, t.MergeOptions, t.Extraction, t.EnchantTransform, t.BeautyCoupons, t.Housing);
        t.GachaBoxes.HasBox(1);
    }

    static void WithStore(Action<PackSet, CacheStore, List<CacheStore.Outcome>> body)
    {
        var packs = new PackSet(DataSets.Dir());
        var dir = Path.Combine(Path.GetTempPath(), "ms2-tooltip-tables-" + Guid.NewGuid().ToString("N"));
        var store = new CacheStore(dir);
        var outcomes = new List<CacheStore.Outcome>();
        var (of, logged) = (CacheStore.Of, CacheStore.Logged);
        try
        {
            CacheStore.Of = p => p == packs ? store : null;
            CacheStore.Logged = o => { lock (outcomes) outcomes.Add(o); };
            body(packs, store, outcomes);
        }
        finally
        {
            (CacheStore.Of, CacheStore.Logged) = (of, logged);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Test]
    [GameData]
    public void SetupWritesTheTablesAndTheFirstReadTakesThem() => WithStore((packs, store, outcomes) =>
    {
        Assert.That(GameTables.BuildCache(packs, "en", store), Is.True);
        Assert.That(GameTables.BuildCache(packs, "en", store), Is.False, "every piece is there after the first setup");
        // no store for the other packs: this side parses the XML
        var parsed = new GameTables(new PackSet(DataSets.Dir()), "en");
        var cached = new GameTables(packs, "en");
        outcomes.Clear();
        ReadAll(cached);
        Assert.That(outcomes.Where(o => Pieces.Contains(o.Piece)).Select(o => (o.Piece, o.Source)),
            Is.EquivalentTo(Pieces.Select(p => (p, "cache"))));

        Assert.That(Snapshot.Diff(parsed.SetItems, cached.SetItems), Is.Null);
        Assert.That(Snapshot.Diff(parsed.MergeOptions, cached.MergeOptions), Is.Null);
        Assert.That(Snapshot.Diff(parsed.Extraction, cached.Extraction), Is.Null);
        Assert.That(Snapshot.Diff(parsed.EnchantTransform, cached.EnchantTransform), Is.Null);
        Assert.That(Snapshot.Diff(parsed.BeautyCoupons, cached.BeautyCoupons), Is.Null);
        Assert.That(parsed.BeautyCoupons.ShopIds, Is.Not.Empty);

        // the housing table and the gacha boxes keep their packs, so they are compared by row
        int housing = 0, prices = 0, boxes = 0;
        foreach (int id in parsed.Items.Ids())
        {
            Assert.That(cached.Housing.PriceOf((uint)id), Is.EqualTo(parsed.Housing.PriceOf((uint)id)), $"price row {id}");
            if (parsed.Housing.HasPriceRow((uint)id)) prices++;
            // per-item data reads a file for each row, by the same code on both sides: the first few are enough there
            if (DataSets.Name != "kms" && housing >= 100) continue;
            var row = parsed.Housing.Get(id);
            var other = cached.Housing.Get(id);
            if (row == null) { Assert.That(other, Is.Null, $"housing row {id}"); continue; }
            Assert.That(Snapshot.Diff(row, other), Is.Null, $"housing row {id}");
            housing++;
        }
        var (g, h) = (parsed.GachaBoxes, cached.GachaBoxes);
        foreach (int id in Regex.Matches(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/gacha_info.xml")), "randomBoxID=\"(\\d+)\"")
                     .Select(m => int.Parse(m.Groups[1].Value)).Append(1).Distinct())
        {
            Assert.That(h.HasBox(id), Is.EqualTo(g.HasBox(id)), $"box {id}");
            if (!g.HasBox(id)) continue;
            Assert.That((h.Ui(id), h.Coin(id), h.IndividualDropBoxId(id), h.IsSeasonNumberOnIcon(id), h.SeasonText(id)),
                Is.EqualTo((g.Ui(id), g.Coin(id), g.IndividualDropBoxId(id), g.IsSeasonNumberOnIcon(id), g.SeasonText(id))), $"box {id}");
            Assert.That(h.SaleEnd(id), Is.EqualTo(g.SaleEnd(id)), $"box {id}");
            boxes++;
        }
        Assert.That(h.ShopIds(), Is.EqualTo(g.ShopIds()));
        TestContext.Out.WriteLine($"{DataSets.Name}: {housing} housing rows, {prices} price rows, {boxes} gacha boxes");
        Assert.That(housing, Is.GreaterThanOrEqualTo(100));
        Assert.That(prices, Is.GreaterThan(0));
        Assert.That(boxes, Is.GreaterThan(0));
    });

    [Test]
    [GameData]
    public void TheFirstReadAllocatesTheRowsNotTheXml() => WithStore((packs, store, outcomes) =>
    {
        GameTables.BuildCache(packs, "en", store);
        long Bytes(PackSet p)
        {
            var t = new GameTables(p, "en");
            t.Items.Get(1);            // the item index and the option tables are other pieces
            _ = t.ItemOptions.FindStatByName("str");
            long before = GC.GetAllocatedBytesForCurrentThread();
            ReadAll(t);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        // twice each, the second counted: the first pays the serializer's and the parsers' own set-up
        Bytes(new PackSet(DataSets.Dir()));
        long parse = Bytes(new PackSet(DataSets.Dir()));
        Bytes(packs);
        long cache = Bytes(packs);
        TestContext.Out.WriteLine($"{DataSets.Name}: parse {parse / 1024} KB, cache {cache / 1024} KB");
        Assert.That(cache, Is.LessThan(parse / 3));
    });

    [Test]
    [GameData]
    public void TheItemModelsComeFromTheCache() => WithStore((packs, store, outcomes) =>
    {
        // the GMS2 data has a file per preset and no itemmodel/<n>.xml: nothing to write there
        var files = packs.List("Xml").Select(n => Regex.Match(n, @"^itemmodel/(\d+)\.xml$")).Where(m => m.Success)
            .Select(m => int.Parse(m.Groups[1].Value)).ToList();
        Assert.That(ItemModelTable.BuildCache(packs, store), Is.EqualTo(files.Count > 0));
        Assert.That(files.Count > 0, Is.EqualTo(DataSets.Name != "gms2"));
        Assert.That(ItemModelTable.BuildCache(packs, store), Is.False);
        var parsed = new ItemModelTable(new PackSet(DataSets.Dir()));
        var cached = new ItemModelTable(packs);
        outcomes.Clear();
        long parseBytes = 0, cacheBytes = 0;
        int rows = 0;
        foreach (int file in files)
        {
            var ids = Regex.Matches(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", $"itemmodel/{file}.xml")), "<ItemModel[^>]* id=\"(\\d+)\"")
                .Select(m => int.Parse(m.Groups[1].Value)).ToList();
            if (ids.Count == 0) continue;
            long a = GC.GetAllocatedBytesForCurrentThread();
            parsed.Get(ids[0]);
            long b = GC.GetAllocatedBytesForCurrentThread();
            cached.Get(ids[0]);
            long c = GC.GetAllocatedBytesForCurrentThread();
            if (rows > 0) { parseBytes += b - a; cacheBytes += c - b; }   // the first file pays the set-up of both readers
            foreach (int id in ids)
            {
                Assert.That(Snapshot.Diff(parsed.Get(id), cached.Get(id)), Is.Null, $"model {id}");
                rows++;
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {files.Count} files, {rows} models, parse {parseBytes / 1024} KB, cache {cacheBytes / 1024} KB");
        Assert.That(outcomes.Where(o => o.Piece.StartsWith("itemmodel-")).Select(o => o.Source), Is.All.EqualTo("cache"));
        if (files.Count == 0) return;
        Assert.That(outcomes.Count(o => o.Piece.StartsWith("itemmodel-")), Is.GreaterThan(0));
        Assert.That(cacheBytes, Is.LessThan(parseBytes / 3));
    });
}
