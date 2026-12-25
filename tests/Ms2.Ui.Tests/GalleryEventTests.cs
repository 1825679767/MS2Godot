using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using QuestRecord = Ms2.Quest.QuestRecord;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The gallery event board (uigalleryeventdialog, UIGalleryEventDialog 0x4f59, uigalleryeventdialog.cpp): <see cref="GalleryBoard"/> over the held
/// event, the quest records of the cards and the attend values 1600 and 1601, and the movie of <see cref="GalleryEventDialogController"/> on the
/// restored data (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA). Neither data set has a gallery event row, so the event is injected. The board and the
/// controller are new, so these do not compile on the old code.
/// </summary>
[DataFixture]
public class GalleryEventTests
{
    const long Day = 86_400;
    const int EventId = 9;
    static readonly int[] Cards = { 10001, 10002, 10003 };
    const int RewardA = 20300001, RewardB = 20300002;

    static GuildStorageItem Item(int id, int rank, int count) => new(id, rank, count, false, false, false, false);

    static GalleryEvent Event(int limit = 2) => new(EventId, Cards, new[] { Item(RewardA, 1, 3), Item(RewardB, 1, 1) }, limit, "gallery_title", 1_800_000_000L);

    static QuestRecord Rec(int id, int state, bool complete = false, bool expired = false) => new(id, state, 0, 0, 0, complete, expired, null);

    sealed class Rig
    {
        public GalleryEvent Held;
        public Dictionary<int, QuestRecord> Quests = new();
        public long Now = 1_700_000_000;
        public GameEventUserValues Values;
        public GalleryBoard Board;
        public List<IOutPacket> Sent = new();
        public Rig(GalleryEvent e = null)
        {
            Held = e;
            Values = new GameEventUserValues(() => Now);
            Board = new GalleryBoard { Event = () => Held, Values = Values, Send = Sent.Add, Quest = id => Quests.GetValueOrDefault(id) };
        }
        public void Value(int type, int v) =>
            Values.Apply(new GameEventUserValueMessage(1, 0, new[] { new GameEventVariable(type, EventId, v.ToString(), Now + 1000 * Day) }));
    }

    [Test]
    public void TheCardStatesFollowTheQuestRecords()
    {
        var r = new Rig(Event());
        Assert.That(Enumerable.Range(0, 3).Select(r.Board.CardState), Is.EqualTo(new[] { 0, 0, 0 }), "no records");
        r.Quests[Cards[0]] = Rec(Cards[0], 1);
        r.Quests[Cards[1]] = Rec(Cards[1], 2);
        Assert.That(Enumerable.Range(0, 3).Select(r.Board.CardState), Is.EqualTo(new[] { 1, 2, 0 }), "active 1, rewarded 2");
        Assert.That(r.Board.CardState(3), Is.EqualTo(0), "out of range");
        Assert.That(r.Board.CardState(-1), Is.EqualTo(0));
    }

    [Test]
    public void TheQuestStateIsRewardedOrCanBeCompleted()
    {
        var r = new Rig(Event());
        r.Quests[Cards[0]] = Rec(Cards[0], 1, complete: true);
        r.Quests[Cards[1]] = Rec(Cards[1], 2);
        r.Quests[Cards[2]] = Rec(Cards[2], 1, complete: true, expired: true);
        Assert.That(Enumerable.Range(0, 3).Select(r.Board.QuestState), Is.EqualTo(new[] { 1, 2, 0 }));
        r.Quests[Cards[2]] = Rec(Cards[2], 1);
        Assert.That(r.Board.QuestState(2), Is.EqualTo(0), "active but not complete");
    }

    [Test]
    public void TheCompletedCountIsTheCardsWhoseQuestIsComplete()
    {
        var r = new Rig(Event());
        Assert.That(r.Board.CompletedCardCount(), Is.EqualTo(0));
        r.Quests[Cards[0]] = Rec(Cards[0], 1, complete: true);
        r.Quests[Cards[2]] = Rec(Cards[2], 2, complete: true);
        r.Quests[Cards[1]] = Rec(Cards[1], 1);
        Assert.That(r.Board.CompletedCardCount(), Is.EqualTo(2));
        Assert.That(new Rig().Board.CompletedCardCount(), Is.EqualTo(0), "no event");
    }

    [Test]
    public void TheBoardRewardIsOpenOnceEveryCardIsRewardedAndNotYetReceived()
    {
        var r = new Rig(Event());
        foreach (int c in Cards.Take(2)) r.Quests[c] = Rec(c, 2);
        Assert.That(r.Board.AllRewarded(), Is.False, "two of three");
        Assert.That(r.Board.SendBoardReward(), Is.False);
        Assert.That(r.Sent, Is.Empty);
        r.Quests[Cards[2]] = Rec(Cards[2], 2);
        Assert.That(r.Board.AllRewarded(), Is.True);
        Assert.That(r.Board.SendBoardReward(), Is.True);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new GalleryBoardRewardRequest() }));
        r.Value(GalleryBoard.ReceivedType, 1);
        Assert.That(r.Board.Received(r.Held), Is.True);
        Assert.That(r.Board.AllRewarded(), Is.False, "received already");
        Assert.That(r.Board.SendBoardReward(), Is.False);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
    }

    [Test]
    public void TheCardRequestsGoOnlyForACardOfTheEvent()
    {
        var r = new Rig(Event());
        Assert.That(r.Board.SendCardOpen(1), Is.True);
        Assert.That(r.Board.SendQuestReward(2), Is.True);
        Assert.That(r.Board.SendCardOpen(3), Is.False, "no fourth card");
        Assert.That(r.Board.SendQuestReward(-1), Is.False);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new GalleryCardOpenRequest(1), new GalleryQuestRewardRequest(2) }));
        var none = new Rig();
        Assert.That(none.Board.SendCardOpen(0), Is.False);
        Assert.That(none.Board.SendQuestReward(0), Is.False);
        Assert.That(none.Board.SendBoardReward(), Is.False);
        Assert.That(none.Board.HasEvent, Is.False);
        Assert.That(none.Sent, Is.Empty);
    }

    [Test]
    public void TheOpenLimitIsTheOpenedValueAgainstTheEventLimit()
    {
        var r = new Rig(Event(2));
        Assert.That(r.Board.OpenedCount(r.Held), Is.EqualTo(0));
        Assert.That(r.Board.LimitReached(), Is.False);
        r.Value(GalleryBoard.OpenedType, 1);
        Assert.That(r.Board.LimitReached(), Is.False);
        r.Value(GalleryBoard.OpenedType, 2);
        Assert.That(r.Board.OpenedCount(r.Held), Is.EqualTo(2));
        Assert.That(r.Board.LimitReached(), Is.True);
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

    sealed class Opened
    {
        public GalleryEventDialogController C; public UiHost Host; public Runtime Rt; public Player P;
        public List<string> Notices = new(), Boxes = new();
    }

    /// <summary>Loads the dialog on the data set; both data sets have the movie.</summary>
    static Opened Open(string set, Rig r)
    {
        var (packs, src) = SetData();
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        var o = new Opened();
        var c = new GalleryEventDialogController(r.Board)
        {
            QuestName = id => "quest" + id,
            ConditionLines = id => "cond" + id,
            CardReward = id => (RewardA, 1, 1),
            EventMission = id => Cards.Contains(id) ? GalleryEventDialogController.GalleryMission : null,
            Notice = o.Notices.Add,
            ShowText = o.Boxes.Add,
        };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        o.C = c; o.Host = host; o.Rt = rt; o.P = p;
        return o;
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheWindowOpensWithItsCardsAndTheCardClickSendsModeSevenUntilTheLimit(string set)
    {
        var r = new Rig(Event(2));
        r.Quests[Cards[0]] = Rec(Cards[0], 1, complete: true);
        var o = Open(set, r);
        var c = o.C;
        Assert.That(c.Movie, Is.EqualTo("uigalleryeventdialog"));
        Assert.That(c.OnCallback("onCardOpen", new object[] { 1u }), Is.True);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new GalleryCardOpenRequest(1) }));
        Assert.That(c.OnCallback("onQuestReward", new object[] { 0u }), Is.True);
        Assert.That(r.Sent.Last(), Is.EqualTo(new GalleryQuestRewardRequest(0)));
        Assert.That(c.OnCallback("onBoardReward", Array.Empty<object>()), Is.True);
        Assert.That(r.Sent, Has.Count.EqualTo(2), "the board is not claimable");
        r.Value(GalleryBoard.OpenedType, 2);
        Assert.That(c.OnCallback("onCardOpen", new object[] { 2u }), Is.True);
        Assert.That(r.Sent, Has.Count.EqualTo(2), "at the limit: the box, no request");
        Assert.That(o.Boxes, Has.Count.EqualTo(1));
        Assert.That(c.OnCallback("OnPreviewItem", new object[] { 1u, 1u }), Is.True, "answered");
        // UIGalleryEventDialog::OpenItemPreview (@0x140c18e10, uigalleryeventdialog.cpp:500-507):
        // requires action key 300038 held AND ItemPreviewMgr::IsHudOn.
        var previewed = new List<int>();
        bool keyHeld = false, hudOn = false;
        c.ActionKeyDown = key => key == GalleryEventDialogController.PreviewAction && keyHeld;
        c.IsPreviewHudOn = () => hudOn;
        c.PreviewItem = item => previewed.Add(item.Data.Id);
        Assert.That(c.OnCallback("OnPreviewItem", new object[] { (uint)RewardA, 1u }), Is.True);
        Assert.That(previewed, Is.Empty, "no preview when key not held");
        keyHeld = true;
        Assert.That(c.OnCallback("OnPreviewItem", new object[] { (uint)RewardA, 1u }), Is.True);
        Assert.That(previewed, Is.Empty, "no preview when preview HUD is off");
        hudOn = true;
        Assert.That(c.OnCallback("OnPreviewItem", new object[] { (uint)RewardA, 1u }), Is.True);
        Assert.That(previewed, Is.EqualTo(new[] { RewardA }), "preview opens when key held and HUD on");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheServersAnswersDriveTheMovieAndNeverFailTheRuntime(string set)
    {
        var r = new Rig(Event(2));
        r.Quests[Cards[0]] = Rec(Cards[0], 1, complete: true);
        var o = Open(set, r);
        var c = o.C;
        r.Value(GalleryBoard.OpenedType, 1);
        c.OnGrant(7, 0);
        r.Quests[Cards[0]] = Rec(Cards[0], 2);
        c.OnGrant(8, 0);
        r.Quests[Cards[1]] = Rec(Cards[1], 2); r.Quests[Cards[2]] = Rec(Cards[2], 2);
        c.OnQuestEvent(Cards[1]);
        c.OnQuestEvent(Cards[2]);
        c.OnQuestEvent(999);                       // not a card of the event: nothing
        c.OnGrant(8, 2);
        c.OnGrant(9, 0);
        for (int i = 0; i < 20; i++) o.P.Tick();
        Assert.That(o.Rt.Errors, Is.Empty);
        Assert.That(c.GetUserData("getTooltipQuest", new object[] { (uint) Cards[0] }), Is.Not.Null, "rewarded quest has a tooltip");
        Assert.That(c.GetUserData("getTooltipQuest", new object[] { 777u }), Is.Null, "no record");
    }

    /// <summary>uigalleryeventdialog.cpp:180-193: a reward's tooltip is the one by item id, with the preview line.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ARewardsTooltipIsTheOneByItemId(string set)
    {
        var o = Open(set, new Rig(Event()));
        var items = o.C.Model.Tables.Items;
        int shown = items.Ids().Order().Select(items.Get).First(d => d is { DoNotPreview: 0 }).Id;
        int hidden = items.Ids().Order().Select(items.Get).First(d => d != null && d.DoNotPreview != 0).Id;
        foreach (int id in new[] { RewardA, shown, hidden })
        {
            var want = Ms2.Ui.Items.ItemTooltip.ById(o.C.Model, 0x20, id, 1);
            Assert.That(want, Is.Not.Null);
            var got = o.C.GetUserData("getTooltipItem", new object[] { (uint)id, 1u }) as IDictionary<string, object>;
            Assert.That(got, Is.Not.Null);
            Assert.That(got.Keys.Where(k => k != "enablePreview"), Is.EquivalentTo(want.Keys));
            Assert.That(got.ContainsKey("enablePreview"), Is.EqualTo(items.Get(id).DoNotPreview == 0), $"item {id}");
        }
        Assert.That(o.C.GetUserData("getTooltipItem", new object[] { 999999999u, 1u }), Is.Null, "an unknown item has none");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void WithoutAnEventTheClickShowsTheInvalidEventNoticeAndSendsNothing(string set)
    {
        var r = new Rig();
        var o = Open(set, r);
        Assert.That(o.C.OnCallback("onCardOpen", new object[] { 0u }), Is.True);
        Assert.That(o.Notices, Is.EqualTo(new[] { "s_galleryevent_invalid_event" }));
        Assert.That(r.Sent, Is.Empty);
        o.C.Close();
        for (int i = 0; i < 5; i++) o.P.Tick();
        o.C.OnGrant(7, 0);                         // closed: ignored
        Assert.That(o.Rt.Errors, Is.Empty);
    }
}
