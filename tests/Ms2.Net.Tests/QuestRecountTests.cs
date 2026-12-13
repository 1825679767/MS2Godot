using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// CQuestManager::UpdateQuestProgress (@0x1416cef90, questmanager_2.cpp:1377-1429) and CQuest::DecodeProgress: the client counts the
/// uncounted condition types (item_exist 3, item_inven 4, meso_donation 0x49, equip_exist 0xad) itself, and the server's mode 3
/// counts do not overwrite those. Before the port every server count replaced the local one and nothing recounted.
/// </summary>
public class QuestRecountTests
{
    static QuestBook.ConditionRow Cond(int type, long goal, long code = 0) => new(type, goal, code, new[] { code });

    /// A quest of 2 conditions: a kill count (type 12, counted) and a held item (type 3, uncounted, goal 3).
    static QuestBook Book(out List<(int Id, int Index)> shown, params long[] start)
    {
        var book = new QuestBook { ConditionsOf = id => id == 100 ? new[] { Cond(12, 5), Cond(3, 3, 50001625) } : null };
        var s = new List<(int, int)>(); shown = s;
        book.ProgressRecounted += (id, i) => s.Add((id, i));
        book.Apply(new QuestMessage.Start(100, 0, false, start));
        return book;
    }

    [Test]
    public void TheCountedTypesAreTheServersAndFourAreTheClients()
    {
        Assert.That(new[] { 3, 4, 0x49, 0xad }.Select(QuestBook.IsConditionTypeCounted), Is.All.False);
        Assert.That(new[] { 1, 12, 20, 26, 28, 0x4a, 0xae }.Select(QuestBook.IsConditionTypeCounted), Is.All.True);
    }

    [Test]
    public void ARecountSetsTheUncountedConditionFromTheClientsOwnCount()
    {
        var book = Book(out var shown, 0, 0);
        int calls = 0;
        bool any = book.Recount(c => { calls++; return c.FirstCode == 50001625 ? 2 : -1; }, silent: false);
        Assert.That(any);
        Assert.That(calls, Is.EqualTo(1), "only the item condition is asked for; the kill count is the server's");
        Assert.That(book.Get(100).Progress, Is.EqualTo(new long[] { 0, 2 }));
        Assert.That(shown, Is.EqualTo(new[] { (100, 1) }), "silent 0 and a rise: the progress line and sound");
    }

    [Test]
    public void ASilentRecountShowsNothingAndAFallShowsNothing()
    {
        var book = Book(out var shown, 0, 0);
        book.Recount(_ => 2, silent: true);
        Assert.That(book.Get(100).Progress[1], Is.EqualTo(2));
        book.Recount(_ => 1, silent: false);
        Assert.That(book.Get(100).Progress[1], Is.EqualTo(1), "a lower count is taken (the item was used)");
        Assert.That(shown, Is.Empty);
        Assert.That(book.Recount(_ => 1, silent: false), Is.False, "an equal count changes nothing");
    }

    [Test]
    public void ACompleteConditionIsNotRaisedFurtherButCanFall()
    {
        var book = Book(out var shown, 0, 0);
        book.Recount(_ => 3, silent: false);
        Assert.That(book.Get(100).Progress[1], Is.EqualTo(3));
        shown.Clear();
        Assert.That(book.Recount(_ => 7, silent: false), Is.False, "goal 3 reached: have > progress is skipped (:1412)");
        Assert.That(book.Get(100).Progress[1], Is.EqualTo(3));
        Assert.That(book.Recount(_ => 2, silent: false));
        Assert.That(book.Get(100).Progress[1], Is.EqualTo(2));
    }

    [Test]
    public void OnlyAQuestInStateOneIsRecountedAndEachChangeRaisesTheProgressSlot()
    {
        var book = Book(out _, 0, 0);
        var changed = new List<int>(); var slot3 = new List<int>();
        book.Changed += changed.Add; book.ProgressUpdated += slot3.Add;
        book.Recount(_ => 1, silent: true);
        Assert.That(changed, Is.EqualTo(new[] { 100 })); Assert.That(slot3, Is.EqualTo(new[] { 100 }));
        book.Apply(new QuestMessage.Complete(100, 1, 5));
        Assert.That(book.Recount(_ => 2, silent: true), Is.False, "a completed quest keeps its counts");
    }

    [Test]
    public void TheServersProgressKeepsTheLocalCountOfAnUncountedCondition()
    {
        var book = Book(out _, 0, 0);
        book.Recount(_ => 2, silent: true);
        book.Apply(new QuestMessage.Update(100, new long[] { 4, 0 }));
        Assert.That(book.Get(100).Progress, Is.EqualTo(new long[] { 4, 2 }), "the counted kill count is the server's, the held item count stays");
    }

    [Test]
    public void TheServersProgressPastTheConditionListOrTheCountsChangesNothingThere()
    {
        // two conditions, three held counts: index 2 has no condition (DecodeProgress :409), so it keeps its count
        var book = Book(out _, 0, 0);
        book.Get(100).Progress = new long[] { 0, 0, 7 };
        book.Apply(new QuestMessage.Update(100, new long[] { 4, 9, 5, 6 }));
        Assert.That(book.Get(100).Progress, Is.EqualTo(new long[] { 4, 0, 7 }),
            "the kill count is the server's; the held item, the index without a condition and the one past the counts (SetProgress) keep theirs");
        book.Apply(new QuestMessage.Update(100, Array.Empty<long>()));
        Assert.That(book.Get(100).Progress, Is.EqualTo(new long[] { 4, 0, 7 }), "a packet with fewer counts leaves the rest");
    }

    [Test]
    public void TheQuestStartKeepsTheServersCounts()
    {
        var book = Book(out _, 1, 2);
        Assert.That(book.Get(100).Progress, Is.EqualTo(new long[] { 1, 2 }), "CQuest::DecodeStart stores every count");
    }

    [Test]
    public void WithoutAConditionTableTheBookKeepsEveryServerCount()
    {
        var book = new QuestBook();
        book.Apply(new QuestMessage.Start(7, 0, false, new long[] { 1, 1 }));
        book.Apply(new QuestMessage.Update(7, new long[] { 2, 3 }));
        Assert.That(book.Get(7).Progress, Is.EqualTo(new long[] { 2, 3 }));
        Assert.That(book.Recount(_ => 9, silent: false), Is.False);
    }

    static EquipItem Worn(int id, bool d4 = false) => new() { Id = id, HeaderFlagD4 = d4 };

    [Test]
    public void TheWornCountIsTheDistinctIdsWornOnEveryLayerWithoutTheFlaggedItems()
    {
        var ids = new long[] { 10, 20, 40 };
        var gear = new List<EquipItem> { Worn(10), Worn(10), Worn(30), Worn(20, d4: true) };
        Assert.That(QuestBook.WornCount(ids, gear, null), Is.EqualTo(1), "10 once; 20 has m_d4 set (FUN_140529620); 30 is not asked");
        var outfit = new List<EquipItem> { Worn(20), Worn(40, d4: true) };
        Assert.That(QuestBook.WornCount(ids, gear, outfit), Is.EqualTo(2), "the outfit layer's 20 counts (CollectShownItems: every layer)");
        Assert.That(QuestBook.WornCount(Array.Empty<long>(), gear, outfit), Is.Zero);
        Assert.That(QuestBook.WornCount(ids, null, null), Is.Zero);
    }

    [Test]
    public void WearsAnyIsAWornCountAboveZero()
    {
        // vfunc_o10_20 (a quest's equipment require) reads FUN_1416d3af0 != 0
        var gear = new List<EquipItem> { Worn(10, d4: true), Worn(30) };
        var outfit = new List<EquipItem> { Worn(20) };
        Assert.That(QuestBook.WearsAny(new uint[] { 10 }, gear, outfit), Is.False, "10 has m_d4 set");
        Assert.That(QuestBook.WearsAny(new uint[] { 10, 20 }, gear, outfit), Is.True, "the outfit layer's 20");
        Assert.That(QuestBook.WearsAny(new uint[] { 40 }, gear, outfit), Is.False);
        Assert.That(QuestBook.WearsAny(Array.Empty<uint>(), gear, outfit), Is.False);
        Assert.That(QuestBook.WearsAny(new uint[] { 30 }, null, null), Is.False);
    }

    [Test]
    public void TheWornCountAllocatesNothing()
    {
        var ids = new long[] { 10, 20 };
        var gear = new List<EquipItem> { Worn(10), Worn(30), Worn(20) };
        var outfit = new List<EquipItem> { Worn(20) };
        QuestBook.WornCount(ids, gear, outfit);
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 100; i++) QuestBook.WornCount(ids, gear, outfit); }), Is.Zero);
    }
}
