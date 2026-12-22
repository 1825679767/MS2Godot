using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The quest navigator fed from the live quest book (QuestNavigatorEvents): which OnQuest modes reach which CQuestNavigator
/// slot (questnavigator.cpp:143-196, questmanager_2.cpp:942-1185, uiquesteventlistener.cpp:222-320), and so when the
/// selected quest is dropped and when it is kept.
/// </summary>
public class QuestNavigatorEventsTests
{
    sealed class BookState : IQuestState
    {
        public QuestBook Book;
        public IReadOnlyList<Ms2.Quest.QuestRecord> Records => Book.All.OrderBy(q => q.Id).Select(Map).ToList();
        public Ms2.Quest.QuestRecord Get(int id) => Book.Get(id) is { } q ? Map(q) : null;
        static Ms2.Quest.QuestRecord Map(Ms2.Net.Packets.QuestRecord q) =>
            new(q.Id, q.State, q.StartTime, q.CompleteTime, q.Tracked ? 1 : 0, false, false, q.Progress);
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 1;
        public long CharacterId => 0;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    // 100: an epic quest with navi; 104: a field mission (questType 4) with navi
    const int General = 100, Mission = 104;

    static (QuestBook Book, QuestNavigator Nav) Watched()
    {
        var t = new QuestTable("", null);
        t.AddQuests(XDocument.Parse(@"<ms2>
  <quest id=""100""><basic useNavi=""1""/><condition type=""npc"" code=""12"" value=""1""/></quest>
  <quest id=""104""><basic questType=""4"" useNavi=""1""/><condition type=""npc"" code=""12"" value=""1""/></quest>
</ms2>"));
        t.BuildIndexes();
        var book = new QuestBook();
        var state = new BookState { Book = book };
        var nav = new QuestNavigator(t, state);
        QuestNavigatorEvents.Watch(book, nav, state.Get);
        return (book, nav);
    }

    static void Take(QuestBook book, QuestNavigator nav, int id)
    {
        book.Apply(new QuestMessage.Start(id, 0, true, new long[] { 0 }));
        nav.SelectQuest(id);      // a mission is never auto-selected; the quest tracker's navigation button selects it
        Assert.That(nav.Result.QuestId, Is.EqualTo(id));
    }

    [Test]
    public void ARewardDropsTheSelectedQuestOnlyForTheGeneralTypes()
    {
        // OnQuest mode 4 -> vfunc_2: the general types reach vfunc_o178_2, which drops the selection; types 3, 4, 5, 7 and 10
        // go to slots 8 to 12, which the navigator does not override
        var (book, nav) = Watched();
        Take(book, nav, General);
        book.Apply(new QuestMessage.Complete(General, 1, 0));
        Assert.That(nav.Result.QuestId, Is.EqualTo(0), "a general quest's reward drops it");

        (book, nav) = Watched();
        Take(book, nav, Mission);
        book.Apply(new QuestMessage.Complete(Mission, 1, 0));
        Assert.That(nav.Result.QuestId, Is.EqualTo(Mission), "a mission's reward keeps the selection");
    }

    [Test]
    public void AResultKeepsTheSelectionEvenWhenItRemovesTheQuest()
    {
        // OnQuest mode 5: RemoveQuest(id, 1) on result 0, then vfunc_7 -> vfunc_o178_7, which only rebuilds the context
        var (book, nav) = Watched();
        Take(book, nav, General);
        book.Apply(new QuestMessage.Result(General, 0));
        Assert.That(book.Get(General), Is.Null);
        Assert.That(nav.Result.QuestId, Is.EqualTo(General), "the mode 5 removal keeps the selection");
        book.Apply(new QuestMessage.Result(General, 3));
        Assert.That(nav.Result.QuestId, Is.EqualTo(General));
    }

    [Test]
    public void AGiveUpOrAnExpiryDropsTheSelectedQuestOfAnyType()
    {
        // OnQuest modes 6 and 7 -> vfunc_5 -> vfunc_o178_5 for every type
        foreach (int id in new[] { General, Mission })
        {
            var (book, nav) = Watched();
            Take(book, nav, id);
            book.Apply(new QuestMessage.Abandon(id));
            Assert.That(nav.Result.QuestId, Is.EqualTo(0), $"{id} given up");

            (book, nav) = Watched();
            Take(book, nav, id);
            book.Apply(new QuestMessage.Expired(new[] { id }));
            Assert.That(nav.Result.QuestId, Is.EqualTo(0), $"{id} expired");
        }
    }

    [Test]
    public void AWholeBookChangeKeepsARewardedSelection()
    {
        // OnCreateMyPC (questnavigator.cpp:247-258) restores a tracked quest of any state; modes 0x15, 0x16, 0x17, 0x1e - 0x20
        // and 0x26 call no listener, so the selection stays
        var (book, nav) = Watched();
        book.Apply(new QuestMessage.Load(new[] { new Ms2.Net.Packets.QuestRecord { Id = General, State = 2, Tracked = true } }));
        nav.LoadTracked = () => General;
        nav.OnCreateMyPc();
        Assert.That(nav.Result.QuestId, Is.EqualTo(General));
        book.Apply(new QuestMessage.Pinned(new[] { General }));
        Assert.That(nav.Result.QuestId, Is.EqualTo(General), "a pinned list keeps it");
        book.Apply(new QuestMessage.Load(new[] { new Ms2.Net.Packets.QuestRecord { Id = General, State = 2, Tracked = true } }));
        Assert.That(nav.Result.QuestId, Is.EqualTo(General), "a reloaded list keeps it");
    }

    [Test]
    public void ATrackingChangeDropsTheSelectionOnlyWhenTrackingGoesOff()
    {
        // OnQuest mode 9 -> vfunc_6 -> vfunc_o178_6: dropped only when the quest is no longer tracked, whatever its state
        var (book, nav) = Watched();
        book.Apply(new QuestMessage.Load(new[] { new Ms2.Net.Packets.QuestRecord { Id = General, State = 2, Tracked = true } }));
        nav.SelectQuest(General);
        book.Apply(new QuestMessage.Tracking(General, true));
        Assert.That(nav.Result.QuestId, Is.EqualTo(General), "still tracked");
        book.Apply(new QuestMessage.Tracking(General, false));
        Assert.That(nav.Result.QuestId, Is.EqualTo(0), "tracking off");
    }

    [Test]
    public void ProgressAndAStartKeepTheSelection()
    {
        var (book, nav) = Watched();
        Take(book, nav, General);
        book.Apply(new QuestMessage.Update(General, new long[] { 1 }));
        book.Apply(new QuestMessage.Start(Mission, 0, true, new long[] { 0 }));
        Assert.That(nav.Result.QuestId, Is.EqualTo(General));
    }

    [Test]
    public void TheUnwatchStopsTheEvents()
    {
        var t = new QuestTable("", null);
        var book = new QuestBook();
        var state = new BookState { Book = book };
        var nav = new QuestNavigator(t, state);
        var unwatch = QuestNavigatorEvents.Watch(book, nav, state.Get);
        book.Apply(new QuestMessage.Start(7, 0, true, new long[0]));
        nav.SelectQuest(7);
        unwatch();
        book.Apply(new QuestMessage.Abandon(7));
        Assert.That(nav.Result.QuestId, Is.EqualTo(7));
    }

    /// <summary>The time from the field change to the field's contents: the game option, and the navigator that stands in.</summary>
    sealed class Waiting
    {
        public readonly QuestBook Book = new();
        public readonly BookState State;
        public readonly QuestTable Table = new("", null);
        public QuestNavigator Nav;
        public int Saved, Field = 20;
        public Action Unwatch;

        public Waiting(int saved, params Ms2.Net.Packets.QuestRecord[] held)
        {
            Saved = saved;
            State = new BookState { Book = Book };
            Table.AddQuests(XDocument.Parse(@"<ms2>
  <quest id=""100""><basic useNavi=""1""/><condition type=""npc"" code=""12"" value=""1""/></quest>
  <quest id=""101""><basic useNavi=""1""/><condition type=""npc"" code=""12"" value=""1""/></quest>
  <quest id=""104""><basic questType=""4"" useNavi=""1""/><condition type=""npc"" code=""12"" value=""1""/></quest>
  <quest id=""108""><basic questType=""8"" useNavi=""1""/><progressMap progressMap=""10""/><condition type=""npc"" code=""12"" value=""1""/></quest>
</ms2>"));
            Table.BuildIndexes();
            if (held.Length > 0) Book.Apply(new QuestMessage.Load(held));
            Nav = Make();
            Unwatch = QuestNavigatorEvents.WatchUntilFieldIsUp(Book, Nav, State.Get);
        }

        QuestNavigator Make() => new(Table, State) { FieldId = () => Field, LoadTracked = () => Saved, SaveTracked = id => Saved = id };

        /// <summary>The field is up: its own navigator restores the option.</summary>
        public int FieldUp()
        {
            Unwatch();
            var nav = Make();
            nav.OnCreateMyPc();
            return nav.Result.QuestId;
        }
    }

    static Ms2.Net.Packets.QuestRecord Held(int id, bool tracked = true) => new() { Id = id, State = 1, Tracked = tracked, Progress = new long[] { 0 } };

    [Test]
    public void AQuestStartedBeforeTheFieldIsUpIsSelected()
    {
        var w = new Waiting(0);
        w.Book.Apply(new QuestMessage.Start(Mission, 0, true, new long[] { 0 }));
        Assert.That(w.Saved, Is.EqualTo(0), "a mission is never selected by its start");
        w.Book.Apply(new QuestMessage.Start(General, 0, true, new long[] { 0 }));
        w.Book.Apply(new QuestMessage.Start(101, 0, true, new long[] { 0 }));
        Assert.That(w.Nav.IsSelected(General), Is.True, "the first one stays");
        Assert.That(w.FieldUp(), Is.EqualTo(General));
    }

    [Test]
    public void TheSelectionBeforeTheFieldIsUpKeepsAndDropsAsInTheField()
    {
        var w = new Waiting(101, Held(101));
        w.Book.Apply(new QuestMessage.Start(General, 0, true, new long[] { 0 }));
        Assert.That(w.FieldUp(), Is.EqualTo(101), "a restored quest is not replaced by a start");

        w = new Waiting(101, Held(101));
        w.Book.Apply(new QuestMessage.Complete(101, 1, 0));
        w.Book.Apply(new QuestMessage.Start(General, 0, true, new long[] { 0 }));
        Assert.That(w.FieldUp(), Is.EqualTo(General), "a reward drops it, the next start is selected");

        w = new Waiting(108, Held(108));
        w.Book.Apply(new QuestMessage.Start(General, 0, true, new long[] { 0 }));
        Assert.That(w.FieldUp(), Is.EqualTo(General), "another field's field quest is not restored here");

        w = new Waiting(101);
        w.Book.Apply(new QuestMessage.Load(new[] { Held(101) }));
        w.Book.Apply(new QuestMessage.Start(General, 0, true, new long[] { 0 }));
        Assert.That(w.FieldUp(), Is.EqualTo(101), "a book that comes after the field entry restores it");
    }

    [Test]
    public void TheNavigatorBeforeTheFieldHearsNothingOnceTheFieldIsUp()
    {
        var w = new Waiting(0);
        w.Unwatch();
        w.Book.Apply(new QuestMessage.Start(General, 0, true, new long[] { 0 }));
        w.Book.Apply(new QuestMessage.Load(new[] { Held(General) }));
        Assert.That(w.Saved, Is.EqualTo(0));
        Assert.That(w.Nav.IsSelected(0), Is.True);
    }
}
