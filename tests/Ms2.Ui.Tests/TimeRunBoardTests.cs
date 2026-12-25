using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;
using QuestRecord = Ms2.Quest.QuestRecord;

namespace Ms2.Ui.Tests;

/// <summary>
/// The time run board (uitimeruneventdialog, UITimeRunEventDialog, uitimeruneventdialog.cpp): the claim rules and sends of
/// <see cref="TimeRunBoard"/>, and the movie of <see cref="TimeRunEventDialogController"/> on the restored data (MS2_DATA) and the GMS2
/// data (MS2_GMS2_DATA). Neither data set has a time run event row, so the events here are injected. The board is new, so these do not
/// compile on the old code.
/// </summary>
[DataFixture]
public class TimeRunBoardTests
{
    const int Potion = 20000004, Id = 9, Day = 86400;
    const long Start = 1_700_000_000;

    static GuildStorageItem Item(int id, int count) => new(id, 1, count, false, false, false, false);

    static TimeRunEvent Event() => new(Id, 0, 300,
        new[] { new TimeRunQuest(1001, 100, 1), new TimeRunQuest(1002, 100, 1), new TimeRunQuest(1003, 100, 2) },
        Item(Potion, 9), new[] { (100, Item(Potion, 1)), (200, Item(Potion, 2)), (300, Item(Potion, 3)) });

    sealed class Rig
    {
        public TimeRunEvent Ev = Event();
        public Dictionary<int, QuestRecord> Quests = new();
        public GameEventUserValues Values = new(() => 1_700_000_000);
        public long Now = Start + Day / 2;
        public List<byte[]> Sent = new();
        public TimeRunBoard Board;
    }

    static QuestRecord Rec(int id, int state, bool complete = false) => new(id, state, Start, 0, 0, complete, false);

    static Rig Make(Action<Rig> before = null)
    {
        var r = new Rig();
        foreach (int q in new[] { 1001, 1002, 1003 }) r.Quests[q] = Rec(q, 1);
        before?.Invoke(r);
        r.Board = new TimeRunBoard
        {
            Event = () => r.Ev, Quest = id => r.Quests.GetValueOrDefault(id), Values = r.Values, ServerTime = () => r.Now,
            QuestEnd = id => Start + 7 * Day,
            Send = p => { var w = new Maple2.PacketLib.Tools.ByteWriter(); w.WriteShort((short)(int)p.Op); p.Write(w); r.Sent.Add(w.ToArray()); },
        };
        return r;
    }

    static void Value(Rig r, int key, int value) =>
        r.Values.Apply(new GameEventUserValueMessage(1, 1, new[] { new GameEventVariable(key, Id, value.ToString(), 1_700_100_000) }));

    [Test]
    public void TheEarnedDistanceIsTheSumOfTheRewardedQuests()
    {
        var r = Make();
        Assert.That(r.Board.EarnedDistance(r.Ev), Is.EqualTo(0));
        r.Quests[1001] = Rec(1001, 2);
        r.Quests[1003] = Rec(1003, 2);
        Assert.That(r.Board.EarnedDistance(r.Ev), Is.EqualTo(200));
    }

    [Test]
    public void TheElapsedDaysAreWholeDaysSinceTheStartAtMostSix()
    {
        var r = Make();
        Assert.That(r.Board.ElapsedDays(r.Ev), Is.EqualTo(0));
        r.Now = Start + 2 * Day + 5;
        Assert.That(r.Board.ElapsedDays(r.Ev), Is.EqualTo(2));
        r.Now = Start + 30 * Day;
        Assert.That(r.Board.ElapsedDays(r.Ev), Is.EqualTo(6));
        Assert.That(r.Board.RemainSeconds(r.Ev), Is.EqualTo(7 * Day - 30 * Day));
    }

    [Test]
    public void TheMenuEntryIsEnabledWhileAnyQuestIsInTheBookAndSomethingCanStillBeClaimed()
    {
        var r = Make();
        Assert.That(r.Board.Claimable(), Is.True, "the final reward was not claimed");
        r.Quests.Remove(1002);
        Assert.That(r.Board.Claimable(), Is.False, "a quest is not in the book");
        r.Quests[1002] = Rec(1002, 3);
        Assert.That(r.Board.Claimable(), Is.False, "a quest in state 3");
        r.Quests[1002] = Rec(1002, 1);
        Value(r, TimeRunBoard.FinalKey, 1);
        Value(r, TimeRunBoard.TakenKey, 300);
        Assert.That(r.Board.Claimable(), Is.False, "everything was claimed");
        Value(r, TimeRunBoard.TakenKey, 200);
        Assert.That(r.Board.Claimable(), Is.True, "a key above the claimed one");
    }

    [Test]
    public void TheCountIsTheCompleteQuestsOfTheOpenDaysTheFinalRewardAndTheNextDistanceReward()
    {
        var r = Make();
        r.Quests[1001] = Rec(1001, 1, complete: true);
        r.Quests[1003] = Rec(1003, 1, complete: true);          // day 2 has not opened
        Assert.That(r.Board.ClaimableCount(), Is.EqualTo(1));
        Assert.That(r.Board.TabCounts(), Is.EqualTo(new[] { 1, 0, 0, 0, 0, 0, 0 }));
        r.Now = Start + Day + 1;
        Assert.That(r.Board.TabCounts(), Is.EqualTo(new[] { 1, 1, 0, 0, 0, 0, 0 }));
        Assert.That(r.Board.ClaimableCount(), Is.EqualTo(2));
        r.Quests[1001] = Rec(1001, 2);
        r.Quests[1002] = Rec(1002, 2);
        r.Quests[1003] = Rec(1003, 2);
        Assert.That(r.Board.ClaimableCount(), Is.EqualTo(2), "the final reward and the distance reward");
        Value(r, TimeRunBoard.FinalKey, 1);
        Value(r, TimeRunBoard.TakenKey, 100);
        Assert.That(r.Board.ClaimableCount(), Is.EqualTo(1), "the next key (200) above the claimed one");
    }

    [Test]
    public void TheSendsAreTheModesAndOnlyForTheNextKeyAndAnUnclaimedFinalReward()
    {
        var r = Make();
        Assert.That(r.Board.SendReward(200), Is.False, "not the next key");
        Assert.That(r.Board.SendReward(100), Is.True);
        Assert.That(r.Board.SendFinal(), Is.True);
        r.Board.SendReceive(1001);
        Assert.That(r.Sent, Has.Count.EqualTo(3));
        Assert.That(r.Sent[0].Skip(2).ToArray(), Is.EqualTo(new byte[] { 4, 100, 0, 0, 0 }));
        Assert.That(r.Sent[1].Skip(2).ToArray(), Is.EqualTo(new byte[] { 3 }));
        Assert.That(r.Sent[2].Skip(2).ToArray(), Is.EqualTo(new byte[] { 0x1b, 0xe9, 0x03, 0, 0 }));
        Value(r, TimeRunBoard.FinalKey, 1);
        Assert.That(r.Board.SendFinal(), Is.False, "claimed");
        Value(r, TimeRunBoard.TakenKey, 100);
        Assert.That(r.Board.SendReward(100), Is.False);
        Assert.That(r.Board.SendReward(200), Is.True);
    }

    [Test]
    public void WithoutAnEventNothingIsClaimableOrSent()
    {
        var r = Make(x => x.Ev = null);
        Assert.That(r.Board.Claimable(), Is.False);
        Assert.That(r.Board.ClaimableCount(), Is.EqualTo(0));
        Assert.That(r.Board.SendFinal(), Is.False);
        Assert.That(r.Board.SendReward(100), Is.False);
        Assert.That(r.Sent, Is.Empty);
    }

    [Test]
    public void TheHeldContextIsTheCurrentTimeRunEvent()
    {
        var held = new HeldEventContexts<TimeRunEvent>(e => e.Id);
        Assert.That(held.Current, Is.Null);
        held.Apply(new GameEventMessage(0, new List<ShutdownInteractObjectEvent>(), new List<int>(), false) { EventContexts = new List<object> { Event() } });
        Assert.That(held.Current?.Id, Is.EqualTo(Id));
        held.Apply(new GameEventMessage(2, new List<ShutdownInteractObjectEvent>(), new List<int> { Id }, false));
        Assert.That(held.Current, Is.Null);
    }

    [Test]
    public void TheLastEventStartedIsTheCurrentOne()
    {
        var held = new HeldEventContexts<TimeRunEvent>(e => e.Id);
        var later = Event() with { Id = Id + 1 };
        held.Apply(new GameEventMessage(0, new List<ShutdownInteractObjectEvent>(), new List<int>(), false) { EventContexts = new List<object> { Event(), later } });
        Assert.That(held.Current?.Id, Is.EqualTo(Id + 1), "OnStart sets the rule's slot: the last one started wins");
        held.Apply(new GameEventMessage(3, new List<ShutdownInteractObjectEvent>(), new List<int>(), false) { EventContexts = new List<object> { Event() } });
        Assert.That(held.Current?.Id, Is.EqualTo(Id), "a replacement is started again");
    }

    [Test]
    public void StartAndEndAreHeardPerContext()
    {
        var held = new HeldEventContexts<TimeRunEvent>(e => e.Id);
        var log = new List<string>();
        held.Started += e => log.Add($"start {e.Id} held={held.Current?.Id}");
        held.Ended += e => log.Add($"end {e.Id}");
        var later = Event() with { Id = Id + 1 };
        held.Apply(new GameEventMessage(0, new List<ShutdownInteractObjectEvent>(), new List<int>(), false) { EventContexts = new List<object> { Event(), later } });
        held.Apply(new GameEventMessage(1, new List<ShutdownInteractObjectEvent>(), new List<int>(), false) { EventContexts = new List<object> { Event() } });
        held.Apply(new GameEventMessage(3, new List<ShutdownInteractObjectEvent>(), new List<int>(), false) { EventContexts = new List<object> { Event() } });
        held.Apply(new GameEventMessage(2, new List<ShutdownInteractObjectEvent>(), new List<int> { Id + 1, 999 }, false));
        held.Clear();
        Assert.That(log, Is.EqualTo(new[]
        {
            $"start {Id} held={Id}", $"start {Id + 1} held={Id + 1}",   // raised once the context is held
            $"end {Id}", $"start {Id} held={Id}",                         // kind 3: the old one ends before the new one starts
            $"end {Id + 1}",                                              // kind 2: an id not held ends nothing
        }), "an id held already starts nothing again (kind 1), and the session's own clear ends nothing");
    }

    [Test]
    public void ATypeFiveQuestIsHeardByEveryHook()
    {
        var l = new QuestEventListeners();
        var a = new List<int>(); var b = new List<int>();
        l.Type5 += a.Add; l.Type5 += b.Add;
        l.Data = id => new Ms2.Quest.QuestData { Type = 5 };
        l.Rewarded(7);
        Assert.That((a, b), Is.EqualTo((new List<int> { 7 }, new List<int> { 7 })));
    }

    // ---- the movie ----

    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();
    static (PackSet, MovieSource) SetData()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMovieShowsTheDayTheRewardsTheCountsAndAnswersTheClicks(string set)
    {
        var (packs, src) = SetData();
        var r = Make(x => { x.Now = Start + Day + 100; x.Quests[1001] = Rec(1001, 2); });
        var model = new UiModel(GameTables.Shared(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        var c = new TimeRunEventDialogController(r.Board);
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        Assert.That(c.Movie, Is.EqualTo("uitimeruneventdialog"));
        Assert.That(host.Entity, Is.Not.Null, "the entity the setDay calls go to");
        Assert.That(c.SelectedDay, Is.EqualTo(2), "setDay(1) selects the second tab");
        Assert.That(c.RemainText, Is.Not.Null.And.Not.Empty, "the remaining time");
        Assert.That(Rt.ToString(host.Get(host.Child("m_totalDistance"), "text")), Does.Contain("100"), "the earned distance");
        // the clicks: nothing was claimed, so the next key is 100; the final reward is not claimed
        Assert.That(c.OnCallback("onClickReward", new object[] { 100u }), Is.True);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.Sent[0].Skip(2).ToArray(), Is.EqualTo(new byte[] { 4, 100, 0, 0, 0 }));
        Assert.That(c.OnCallback("onClickFinalReward", new object[0]), Is.True);
        Assert.That(c.OnCallback("onReceiveItem", new object[] { 1002u }), Is.True);
        Assert.That(r.Sent, Has.Count.EqualTo(3));
        Assert.That(c.OnCallback("onNothing", new object[0]), Is.False);
        // a tab tooltip only for a day that has not opened yet
        Assert.That(c.GetUserData("getTabTooltip", new object[] { 3 }), Is.Not.Null);
        Assert.That(c.GetUserData("getTabTooltip", new object[] { 0 }), Is.Null);
        c.Close();
        Assert.That(rt.Errors, Is.Empty);
    }
}
