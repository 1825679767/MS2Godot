using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Net;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>
/// CQuestManager::FUN_1416d3010 (@0x1416d3010, questmanager_2.cpp:2157): once a second the client reports the started quests whose time
/// ran out, each one once, and the server takes them away. Before, nothing was reported: an ended quest stayed in the log and the
/// tracker.
/// </summary>
[DataFixture]
public class ExpiredQuestReportTests
{
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();   // the state's clock without a session

    static (QuestBook Book, LiveQuestState State) Rig(QuestTable table)
    {
        var book = new QuestBook();
        return (book, new LiveQuestState(book, table, null, 1, 50, 2000001, null));
    }

    static QuestTable Table()
    {
        var t = new QuestTable("", null);
        t.AddQuests(XDocument.Parse(@"<ms2><quest id=""1""><basic questType=""1"" usePeriod=""10"" /></quest>
<quest id=""2""><basic questType=""1"" /></quest><quest id=""3""><basic questType=""1"" eventTag=""no_such_tag"" /></quest></ms2>"));
        t.BuildIndexes();
        return t;
    }

    static void Take(QuestBook book, int id, long start) => book.Apply(new QuestMessage.Start(id, start, true, Array.Empty<long>()));

    [Test]
    public void AQuestThatEndsWhileItIsOpenIsReportedOnce()
    {
        var table = Table();
        Assert.That(table.Quest(1).DurationMinutes, Is.EqualTo(10));
        var (book, state) = Rig(table);
        Take(book, 1, Now - 500);
        Take(book, 2, 1000);
        Take(book, 3, 1000);
        Assert.That(state.TakeExpired(), Is.Null, "none has ended: one is running, one has no end, one's term tag is not known");
        book.Get(1).StartTime = Now - 600;
        Assert.That(state.TakeExpired(), Is.EqualTo(new[] { 1 }));
        Assert.That(state.TakeExpired(), Is.Null, "reported once");
        book.Apply(new QuestMessage.Expired(new[] { 1 }));
        Assert.That(book.Get(1), Is.Null, "the server's answer takes it away");
        Take(book, 1, Now - 700);
        Assert.That(state.TakeExpired(), Is.EqualTo(new[] { 1 }), "a new start is a new quest");
    }

    [Test]
    public void AFinishedQuestIsNotReported()
    {
        var (book, state) = Rig(Table());
        Take(book, 1, Now - 700);
        book.Apply(new QuestMessage.Complete(1, 1, Now - 650));
        Assert.That(state.TakeExpired(), Is.Null);
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryQuestWithATimeLimitIsReportedAtItsEnd(string env)
    {
        using var packs = new PackSet(DataSets.DirOf(env));
        var table = QuestTable.Load(packs, new[] { "en" }, env == "MS2_DATA" ? "KR" : "NA", _ => true);
        var (book, state) = Rig(table);
        var timed = table.Quests.Where(d => d.DurationMinutes != 0 && d.ResetType == 0 && d.Schedule.Length == 0).ToList();
        Assert.That(timed, Is.Not.Empty);
        foreach (var d in table.Quests) Take(book, d.Id, Now - (long)d.DurationMinutes * 60 + 3600);
        Assert.That(state.TakeExpired() ?? new(), Has.No.Member(timed[0].Id), "an hour is left");
        foreach (var d in timed) Take(book, d.Id, Now - (long)d.DurationMinutes * 60);
        Assert.That(state.TakeExpired(), Is.EquivalentTo(timed.Select(d => d.Id)));
        Assert.That(state.TakeExpired(), Is.Null);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) state.TakeExpired();
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(100 * 200), "a second with nothing to report");
    }
}
