using System.Diagnostics;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Formats.Tests;
using Ms2.Formats.World;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The black market search's names on data without a blackMarketSearchableItemID table (the global client's own way:
/// @0x14034ad80, <see cref="BlackMarketItemIds"/>) and its background list. The names and the matching are in
/// <see cref="BlackMarketDialogTests"/>.</summary>
[DataFixture]
[NonParallelizable]
public class BlackMarketNamesTests
{
    static ItemData Item(int id, int transferType, int? tradableCount = null) => new()
    {
        Id = id, TransferType = transferType, Gms2 = tradableCount is { } n ? new Gms2ItemRules { TradableCount = n } : null,
    };

    /// <summary>@0x1403507d0 and the count beside it: transfer type 0 or 6, or a tradable count of 1 or more.</summary>
    [Test]
    public void AnItemIsNamedByItsTransferTypeOrItsTradableCount()
    {
        Assert.That(Enumerable.Range(0, 10).Where(t => BlackMarketItemIds.Tradable(Item(1, t, 0))), Is.EqualTo(new[] { 0, 6 }));
        Assert.That(Enumerable.Range(0, 10).Where(t => BlackMarketItemIds.Tradable(Item(1, t, 1))).Count(), Is.EqualTo(10));
        Assert.That(BlackMarketItemIds.Tradable(Item(1, 2, -1)), Is.False);
        Assert.That(BlackMarketItemIds.Tradable(Item(1, 2)), Is.False, "an item without the count");
    }

    /// <summary>The list is empty while its ids are read, on a thread that is not the caller's, and holds the names after; the
    /// later of two items of one name gives the id.</summary>
    [Test]
    public void TheNamesArriveInTheBackground()
    {
        using var go = new ManualResetEventSlim();
        using var ended = new ManualResetEventSlim();
        int reader = 0;
        IEnumerable<int> Ids() { reader = Environment.CurrentManagedThreadId; go.Wait(); return new[] { 3, 1, 2, 9 }; }
        Exception stopped = null;
        var list = BlackMarketSearchable.Collect(Ids, id => id switch { 1 => "Sword", 2 => "SWORD", 3 => "Apple", _ => "" }, (_, e) => { stopped = e; ended.Set(); });
        var into = new List<BlackMarketSearchable.Entry>();
        list.Match("S", into);
        Assert.That(list.Entries, Is.Empty);
        Assert.That((list.Pending, list.Failed), Is.EqualTo((true, false)));
        Assert.That(into, Is.Empty, "a search before the list is there finds nothing");
        go.Set();
        Assert.That(ended.Wait(10000), Is.True);
        Assert.That(stopped, Is.Null);
        Assert.That((list.Pending, list.Failed), Is.EqualTo((false, false)));
        Assert.That(reader, Is.Not.Zero.And.Not.EqualTo(Environment.CurrentManagedThreadId));
        Assert.That(list.Entries.Select(e => (e.Name, e.Id)), Is.EqualTo(new[] { ("Apple", 3), ("Sword", 2) }));
    }

    [Test]
    public void AListThatCannotBeReadStaysEmptyAndSaysWhy()
    {
        using var ended = new ManualResetEventSlim();
        Exception stopped = null;
        BlackMarketSearchable told = null;
        var list = BlackMarketSearchable.Collect(() => throw new IOException("gone"), _ => "x", (l, e) => { told = l; stopped = e; ended.Set(); });
        Assert.That(ended.Wait(10000), Is.True);
        Assert.That((stopped as IOException)?.Message, Is.EqualTo("gone"));
        Assert.That(told, Is.SameAs(list));
        Assert.That(list.Entries, Is.Empty);
        Assert.That((list.Pending, list.Failed), Is.EqualTo((false, true)));
    }

    /// <summary>A collection that failed, however soon, is started again at the next use.</summary>
    [GameData]
    [Test]
    public void AFailedCollectionIsTriedAgain()
    {
        var packs = TestData.Packs(DataSets.Dir());
        if (TablePath.Resolve(packs, "blackMarketSearchableItemID.xml") != null) Assert.Ignore("this data has the table");
        var tables = new GameTables(packs, "en");
        var (of, logged) = (CacheStore.Of, CacheStore.Logged);
        try
        {
            using var told = new SemaphoreSlim(0);
            CacheStore.Of = _ => throw new IOException("gone");
            CacheStore.Logged = o => { if (o.Piece == BlackMarketItemIds.Piece) told.Release(); };
            var first = tables.BlackMarketSearchable;
            Assert.That(told.Wait(10000), Is.True);
            Assert.That(first.Failed, Is.True);
            var second = tables.BlackMarketSearchable;
            Assert.That(second, Is.Not.SameAs(first));
            Assert.That(told.Wait(10000), Is.True);
        }
        finally { (CacheStore.Of, CacheStore.Logged) = (of, logged); }
    }

    /// <summary>The ids of the player's data: collected once and read from the install's cache after, every one an item of the
    /// dictionary that passes the rule, in the order of the files' paths; data with the table collects nothing.</summary>
    [GameData]
    [Test]
    public void TheIdsAreCollectedOncePerInstall()
    {
        var packs = TestData.Packs(DataSets.Dir());
        bool table = TablePath.Resolve(packs, "blackMarketSearchableItemID.xml") != null;
        var dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "bmnames-" + Guid.NewGuid().ToString("N"));
        var store = new CacheStore(dir);
        var outcomes = new List<CacheStore.Outcome>();
        var (of, logged) = (CacheStore.Of, CacheStore.Logged);
        try
        {
            CacheStore.Of = p => p == packs ? store : null;
            CacheStore.Logged = o => { lock (outcomes) outcomes.Add(o); };
            if (table)
            {
                var kms = new GameTables(packs, "en");
                lock (outcomes) outcomes.Clear();
                Assert.That(kms.BlackMarketSearchable.Entries, Is.Not.Empty, "the table's names are there at once");
                Assert.That(outcomes.Any(o => o.Piece == BlackMarketItemIds.Piece), Is.False, "nothing is collected");
                Assert.That(BlackMarketItemIds.Collect(packs, new ItemDataTable(packs)), Is.Empty, "no file per item");
                return;
            }
            var sw = Stopwatch.StartNew();
            var first = BlackMarketItemIds.Of(packs, new ItemDataTable(packs));
            double build = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            var again = new ItemDataTable(packs);
            var second = BlackMarketItemIds.Of(packs, again);
            double read = sw.Elapsed.TotalMilliseconds;
            Assert.That(outcomes.Where(o => o.Piece == BlackMarketItemIds.Piece).Select(o => o.Source), Is.EqualTo(new[] { "parse", "cache" }));
            Assert.That(second, Is.EqualTo(first));
            Assert.That(again.PerItemIndexCount, Is.Zero, "a later start does not even list the item files");
            var index = PerItemFiles.Index(packs);
            TestContext.WriteLine($"{DataSets.Name}: {first.Length} of {index.Count} items, first {build:F0} ms, later {read:F1} ms, file {new FileInfo(Directory.GetFiles(dir).Single(f => Path.GetFileName(f).StartsWith(BlackMarketItemIds.Piece))).Length} B");
            Assert.That(first, Is.Not.Empty.And.Unique);
            Assert.That(first.Select(i => index[i]), Is.Ordered.Using((IComparer<string>)StringComparer.Ordinal));

            var dictionary = BlackMarketItemIds.Dictionary(packs);
            var items = new ItemDataTable(packs);
            Assert.That(first.Where(i => !dictionary.Contains(i)), Is.Empty);
            var named = first.ToHashSet();
            foreach (int id in dictionary.Where((_, i) => i % 40 == 0))
                if (items.Get(id) is { } d)
                    Assert.That(named.Contains(id), Is.EqualTo(d.TransferType is 0 or 6 || d.Gms2.TradableCount >= 1), $"item {id}");
        }
        finally
        {
            (CacheStore.Of, CacheStore.Logged) = (of, logged);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    /// <summary>The setup step writes the file, a second one finds it current, and the first use in a session reads it; data with
    /// the client's table gets none.</summary>
    [GameData]
    [Test]
    public void TheSetupWritesTheIds()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "bmsetup-" + Guid.NewGuid().ToString("N"));
        var store = new CacheStore(dir);
        var outcomes = new List<CacheStore.Outcome>();
        var (of, logged) = (CacheStore.Of, CacheStore.Logged);
        try
        {
            var sw = Stopwatch.StartNew();
            bool built = BlackMarketItemIds.BuildCache(packs, store);
            TestContext.WriteLine($"{DataSets.Name}: built {built} in {sw.ElapsedMilliseconds} ms");
            Assert.That(built, Is.EqualTo(TablePath.Resolve(packs, "blackMarketSearchableItemID.xml") == null));
            Assert.That(BlackMarketItemIds.BuildCache(packs, store), Is.False, "current");
            if (!built) return;
            CacheStore.Of = p => p == packs ? store : null;
            CacheStore.Logged = o => { lock (outcomes) outcomes.Add(o); };
            Assert.That(BlackMarketItemIds.Of(packs, new ItemDataTable(packs)), Is.Not.Empty);
            Assert.That(outcomes.Where(o => o.Piece == BlackMarketItemIds.Piece).Select(o => o.Source), Is.EqualTo(new[] { "cache" }));
        }
        finally
        {
            (CacheStore.Of, CacheStore.Logged) = (of, logged);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
