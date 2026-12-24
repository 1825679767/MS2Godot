using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The quest book's rules from CQuestManager (questmanager_2.cpp): a started quest's progress sized to its conditions, the
/// daily field quest reset (mode 0x1e), the type 10 drop (mode 0x26) and a rewarded quest staying through give up and expiry.</summary>
public class QuestBookClientRulesTests
{
    static QuestMessage Mode(byte mode)
    {
        var w = new ByteWriter(); w.WriteByte(mode);
        return QuestMessage.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()));
    }

    [Test]
    public void AStartedQuestHasOneProgressValuePerCondition()
    {
        var book = new QuestBook
        {
            ConditionsOf = id => id == 100
                ? new[]
                {
                    new QuestBook.ConditionRow(1, 5, 0, Array.Empty<long>()),   // counted
                    new QuestBook.ConditionRow(4, 3, 20001, new[] { 20001L }),  // item_inven (uncounted)
                }
                : null
        };
        book.Apply(new QuestMessage.Start(100, 1000, true, Array.Empty<long>()));
        Assert.That(book.Get(100).Progress, Has.Length.EqualTo(2), "Start pads the progress to the condition count");
        book.Recount(_ => 2, silent: true);
        book.Apply(new QuestMessage.Update(100, new long[] { 4, 0 }));
        Assert.That(book.Get(100).Progress, Is.EqualTo(new long[] { 4, 2 }));
    }

    [Test]
    public void TheDailyResetDropsTheRepeatableFieldQuestsOnly()
    {
        var book = new QuestBook
        {
            QuestInfo = id => id == 81001 ? new QuestBook.QuestInfoRow(8, 2, 0) : id == 81002 ? new QuestBook.QuestInfoRow(8, 1, 0) : new QuestBook.QuestInfoRow(0, 0, 0)
        };
        foreach (int id in new[] { 81001, 81002, 10001 }) book.Apply(new QuestMessage.Start(id, 1000, true, Array.Empty<long>()));
        var dropped = new List<int>();
        book.Dropped += dropped.Add;
        Assert.That(Mode(0x1e), Is.EqualTo(new QuestMessage.ResetDailyField()), "mode 0x1e has no body and is read");
        book.Apply(Mode(0x1e));
        Assert.That(book.Get(81001), Is.Null);
        Assert.That(book.Get(81002), Is.Not.Null, "repeatable 1 stays");
        Assert.That(book.Get(10001), Is.Not.Null);
        Assert.That(dropped, Is.EqualTo(new[] { 81001 }));
    }

    [Test]
    public void TheDailyMissionResetDropsTheDailyPicksAndThePointQuestsOfAnEndedWeek()
    {
        var rows = new Dictionary<int, QuestBook.QuestInfoRow>
        {
            [1] = new(3, 0, 0, 3), [2] = new(3, 0, 0, 4), [3] = new(3, 0, 0, 5), [4] = new(3, 0, 0, 5),
            [5] = new(3, 0, 0, 1), [6] = new(3, 0, 0, 0), [7] = new(0, 0, 0, 3),
        };
        var book = new QuestBook
        {
            QuestInfo = id => rows.TryGetValue(id, out var r) ? r : null,
            NextWeekdayStart = (weekday, t) => { Assert.That(weekday, Is.EqualTo(6)); return t + 100; },
        };
        // 1 and 2 any state; 3 started a week ago, 4 in the running week; 8 has no data
        foreach (var (id, start) in new[] { (1, 1000L), (2, 1000L), (3, 900L), (4, 901L), (5, 900L), (6, 900L), (7, 900L), (8, 900L) })
            book.Apply(new QuestMessage.Start(id, start, true, Array.Empty<long>()));
        book.Apply(new QuestMessage.Complete(2, 1, 1000));
        var dropped = new List<int>(); var order = new List<string>();
        book.Dropped += dropped.Add;
        book.Changed += id => order.Add("changed " + id);
        book.DailyMissionsReset += () => order.Add("reset");
        book.Reloaded += () => order.Add("reloaded");

        var w = new ByteWriter(); w.WriteByte(0x19); w.WriteLong(1000);
        var m = QuestMessage.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()));
        Assert.That(m, Is.EqualTo(new QuestMessage.ResetDailyMissions(1000)));
        book.Apply(m);

        Assert.That(dropped, Is.EquivalentTo(new[] { 1, 2, 3 }), "the week that ends at the server's time is over");
        Assert.That(new[] { 4, 5, 6, 7, 8 }.All(id => book.Get(id) != null), Is.True);
        Assert.That(order, Is.EqualTo(new[] { "changed 0", "reset" }), "no rebuild of the quest tracker");
    }

    [Test]
    public void ADailyMissionResetWithoutItsTimeChangesNothing()
    {
        Assert.That(() => Mode(0x19), Throws.Exception, "the packet is dropped as a fault, the book keeps its quests");
    }

    [Test]
    public void ModeX26DropsTheType10Quests()
    {
        var book = new QuestBook { QuestInfo = id => new QuestBook.QuestInfoRow(id == 91001 ? 10 : 0, 0, 0) };
        foreach (int id in new[] { 91001, 10001 }) book.Apply(new QuestMessage.Start(id, 1000, true, Array.Empty<long>()));
        var dropped = new List<int>();
        book.Dropped += dropped.Add;
        book.Apply(Mode(0x26));
        Assert.That(book.Get(91001), Is.Null);
        Assert.That(book.Get(10001), Is.Not.Null);
        Assert.That(dropped, Is.EqualTo(new[] { 91001 }));
    }

    /// <summary>
    /// The mass changes of the quest list and which of them end in CloseQuestDialogs (questmanager_2.cpp:2270): the quest list
    /// (0x16, :988) and RemoveQuestsByTypeAndState (:2303) of the daily field quests (0x1e) and of the counts with their drop byte
    /// (0x1f, 0x20). The reset before the list (0x15, :948), the pinned quests (0x17, :989) and the type 10 drop
    /// (0x26, :1172-1180) close nothing.
    /// </summary>
    [Test]
    public void OnlyTheListAndTheTypeDropsCloseTheQuestDialogs()
    {
        (string Name, QuestMessage Message, int Closes)[] changes =
        {
            ("0x15", new QuestMessage.Reset(0, 0), 0),
            ("0x16", new QuestMessage.Load(new List<QuestRecord>()), 1),
            ("0x17", new QuestMessage.Pinned(new[] { 10001 }), 0),
            ("0x1e", new QuestMessage.ResetDailyField(), 1),
            ("0x1f", new QuestMessage.Counts(false, false, Array.Empty<int>()), 0),
            ("0x1f drop", new QuestMessage.Counts(false, true, Array.Empty<int>()), 1),
            ("0x20 drop", new QuestMessage.Counts(true, true, Array.Empty<int>()), 1),
            ("0x26", new QuestMessage.DropType10(), 0),
        };
        foreach (var (name, message, closes) in changes)
        {
            var book = new QuestBook { QuestInfo = id => new QuestBook.QuestInfoRow(id == 91001 ? 10 : 0, 0, 0) };
            foreach (int id in new[] { 91001, 10001 }) book.Apply(new QuestMessage.Start(id, 1000, true, Array.Empty<long>()));
            int reloaded = 0;
            book.Reloaded += () => reloaded++;
            book.Apply(message);
            Assert.That(reloaded, Is.EqualTo(closes), name);
        }
    }

    [Test]
    public void ARewardedQuestStaysThroughGiveUpAndExpiry()
    {
        var book = new QuestBook();
        book.Apply(new QuestMessage.Start(10001, 1000, true, Array.Empty<long>()));
        book.Apply(new QuestMessage.Complete(10001, 1, 2000));
        book.Apply(new QuestMessage.Abandon(10001));
        Assert.That(book.Get(10001)?.State, Is.EqualTo(2));
        book.Apply(new QuestMessage.Expired(new[] { 10001 }));
        Assert.That(book.Get(10001)?.State, Is.EqualTo(2));
        book.Apply(new QuestMessage.Start(10002, 1000, true, Array.Empty<long>()));
        book.Apply(new QuestMessage.Abandon(10002));
        Assert.That(book.Get(10002), Is.Null, "a quest still taken is removed");
    }
}
