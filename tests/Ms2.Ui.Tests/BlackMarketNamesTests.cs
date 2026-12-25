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
        var tables = new GameTables(packs, "en") { BlackMarketIds = () => throw new IOException("gone") };
        var logged = CacheStore.Logged;
        try
        {
            using var told = new SemaphoreSlim(0);
            CacheStore.Logged = o => { if (o.Piece == "blackmarketnames") told.Release(); };
            var first = tables.BlackMarketSearchable;
            Assert.That(told.Wait(10000), Is.True);
            Assert.That(first.Failed, Is.True);
            var second = tables.BlackMarketSearchable;
            Assert.That(second, Is.Not.SameAs(first));
            Assert.That(told.Wait(10000), Is.True);
        }
        finally { CacheStore.Logged = logged; }
    }

    /// <summary>The ids of the player's data: every one an item of the dictionary that passes the rule, in the order of the files'
    /// paths; data with the table collects nothing.</summary>
    [GameData]
    [Test]
    public void TheIdsAreTheDictionarysTradableItems()
    {
        var packs = TestData.Packs(DataSets.Dir());
        if (TablePath.Resolve(packs, "blackMarketSearchableItemID.xml") != null)
        {
            Assert.That(new GameTables(packs, "en").BlackMarketSearchable.Entries, Is.Not.Empty, "the table's names are there at once");
            Assert.That(BlackMarketItemIds.Collect(packs, new ItemDataTable(packs)), Is.Empty, "no file per item");
            return;
        }
        var items = new ItemDataTable(packs);
        var sw = Stopwatch.StartNew();
        var ids = BlackMarketItemIds.Collect(packs, items);
        TestContext.WriteLine($"{DataSets.Name}: {ids.Length} ids in {sw.Elapsed.TotalMilliseconds:F0} ms");
        var index = PerItemFiles.Index(packs);
        Assert.That(ids, Is.Not.Empty.And.Unique);
        Assert.That(ids.Select(i => index[i]), Is.Ordered.Using((IComparer<string>)StringComparer.Ordinal));
        var dictionary = BlackMarketItemIds.Dictionary(packs);
        Assert.That(ids.Where(i => !dictionary.Contains(i)), Is.Empty);
        var named = ids.ToHashSet();
        foreach (int id in dictionary.Where((_, i) => i % 40 == 0))
            if (items.Get(id) is { } d)
                Assert.That(named.Contains(id), Is.EqualTo(d.TransferType is 0 or 6 || d.Gms2.TradableCount >= 1), $"item {id}");
    }
}
