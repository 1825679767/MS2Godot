using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The stamp board (uistampeventdialog, UIStampEventDialog, uistampeventdialog.cpp): the reward states and the claim sends of
/// <see cref="StampBoard"/>, and the movie of <see cref="StampEventDialogController"/> on the restored data (MS2_DATA) and the GMS2
/// data (MS2_GMS2_DATA). Neither data set has a stamp event row, so the events here are injected. The board is new, so these do not
/// compile on the old code.
/// </summary>
[DataFixture]
public class StampBoardTests
{
    const int Potion = 20000004, Id = 77;

    static GuildStorageItem Item(int id, int count) => new(id, 1, count, false, false, false, false);

    static StampEventEvent Event(bool firstList = true) =>
        new(Id, "tag", 5, new[] { new StampRow(1001, false, 10, 20), new StampRow(1002, false, 30, 40), new StampRow(1003, true, 50, 60) })
        {
            FirstList = firstList,
            Rewards = new[] { new StampReward(2, false, Item(Potion, 3), Item(0, 0)), new StampReward(1, true, Item(Potion, 1), Item(0, 0)) },
            CompleteItem = Item(Potion, 9),
        };

    sealed class Rig
    {
        public StampEventEvent Ev = Event();
        public HashSet<int> Rewarded = new();
        public GameEventUserValues Values = new(() => 1_700_000_000);
        public List<byte[]> Sent = new();
        public StampBoard Board;
    }

    static Rig Make(Action<Rig> before = null)
    {
        var r = new Rig();
        before?.Invoke(r);
        r.Board = new StampBoard
        {
            Event = () => r.Ev, IsRewarded = r.Rewarded.Contains, Values = r.Values,
            Send = p => { var w = new Maple2.PacketLib.Tools.ByteWriter(); w.WriteShort((short)(int)p.Op); p.Write(w); r.Sent.Add(w.ToArray()); },
        };
        return r;
    }

    static void Claimed(Rig r, int list, int key, string text) =>
        r.Values.Apply(new GameEventUserValueMessage(1, (byte)list, new[] { new GameEventVariable(key, Id, text, 1_700_100_000) }));

    [Test]
    public void ARewardIsReachedByTheStampsOfItsKindAndClaimedByTheStringValue()
    {
        var r = Make();
        Assert.That(r.Board.RewardState(2, false), Is.EqualTo(0));
        r.Rewarded.Add(1001);
        Assert.That(r.Board.RewardState(2, false), Is.EqualTo(0), "one of two normal stamps");
        r.Rewarded.Add(1002);
        Assert.That(r.Board.RewardState(2, false), Is.EqualTo(1));
        Assert.That(r.Board.RewardState(1, true), Is.EqualTo(0), "the special stamp is not done");
        Claimed(r, 0, StampBoard.NormalKey, "1,2");
        Assert.That(r.Board.RewardState(2, false), Is.EqualTo(2), "the claimed counts list holds 2");
        Assert.That(r.Board.RewardState(1, false), Is.EqualTo(2));
    }

    [Test]
    public void AnEmptyClaimedListHoldsNoCount()
    {
        var r = Make();
        Claimed(r, 0, StampBoard.NormalKey, "");
        Assert.That(r.Board.RewardState(0, false), Is.EqualTo(1), "ParseIntArray gives no element for an empty string, so no 0 is claimed");
        Claimed(r, 0, StampBoard.NormalKey, "1,,2");
        Assert.That(r.Board.RewardState(0, false), Is.EqualTo(1), "nor for an empty element");
    }

    [Test]
    public void TheClaimedValuesAreReadFromTheListTheEventNames()
    {
        var r = Make(x => x.Ev = Event(firstList: false));
        r.Rewarded.UnionWith(new[] { 1001, 1002 });
        Claimed(r, 0, StampBoard.NormalKey, "2");
        Assert.That(r.Board.RewardState(2, false), Is.EqualTo(1), "the first list is not the event's");
        Claimed(r, 1, StampBoard.NormalKey, "2");
        Assert.That(r.Board.RewardState(2, false), Is.EqualTo(2));
    }

    [Test]
    public void TheCompleteRewardNeedsEveryStampAndNoClaimFlag()
    {
        var r = Make();
        r.Rewarded.UnionWith(new[] { 1001, 1002 });
        Assert.That(r.Board.CanClaimComplete(), Is.False);
        r.Rewarded.Add(1003);
        Assert.That(r.Board.CanClaimComplete(), Is.True);
        Assert.That(r.Board.DoneCount(), Is.EqualTo(3));
        Assert.That(r.Board.ClaimableCount(), Is.EqualTo(3), "two rewards and the complete reward");
        Claimed(r, 0, StampBoard.CompleteKey, "1");
        Assert.That(r.Board.CanClaimComplete(), Is.False);
        Assert.That(r.Board.ClaimableCount(), Is.EqualTo(2));
    }

    [Test]
    public void TheSendsAreMode0WithTheCountAndMode1AndOnlyWhenTheStateAllows()
    {
        var r = Make();
        Assert.That(r.Board.SendReward(2, false), Is.False);
        Assert.That(r.Board.SendComplete(), Is.False);
        Assert.That(r.Sent, Is.Empty);
        r.Rewarded.UnionWith(new[] { 1001, 1002, 1003 });
        Assert.That(r.Board.SendReward(1, true), Is.True);
        Assert.That(r.Board.SendComplete(), Is.True);
        Assert.That(r.Sent, Has.Count.EqualTo(2));
        // opcode (2 bytes), mode 0, i32 1, special 1; then mode 1
        Assert.That(r.Sent[0].Skip(2).ToArray(), Is.EqualTo(new byte[] { 0, 1, 0, 0, 0, 1 }));
        Assert.That(r.Sent[1].Skip(2).ToArray(), Is.EqualTo(new byte[] { 1 }));
    }

    [Test]
    public void WithoutAnEventNothingIsReachedOrSent()
    {
        var r = Make(x => x.Ev = null);
        Assert.That(r.Board.RewardState(1, false), Is.EqualTo(0));
        Assert.That(r.Board.ClaimableCount(), Is.EqualTo(0));
        Assert.That(r.Board.SendComplete(), Is.False);
    }

    [Test]
    public void ATypeFiveQuestGoesToTheStampSlotAndNoOtherQuestDoes()
    {
        var l = new QuestEventListeners();
        var seen = new List<int>();
        l.Type5 = seen.Add;
        l.Data = id => new Ms2.Quest.QuestData { Type = id == 1 ? 5 : 1 };
        l.Started(1); l.Progress(1); l.Rewarded(1);
        l.Started(2); l.Progress(2); l.Rewarded(2);
        Assert.That(seen, Is.EqualTo(new[] { 1, 1, 1 }));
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
    public void TheMovieShowsTheStampsTheRewardsTheCountAndAnswersTheClicks(string set)
    {
        var (packs, src) = SetData();
        var r = Make();
        r.Rewarded.UnionWith(new[] { 1001, 1002 });
        var model = new UiModel(GameTables.Shared(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        var c = new StampEventDialogController(r.Board)
        {
            QuestName = id => "quest " + id, ConditionLines = id => "do " + id,
            EventMission = id => 2, QuestState = id => r.Rewarded.Contains(id) ? 2 : 0,
        };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        Assert.That(c.Movie, Is.EqualTo("uistampeventdialog"));
        Assert.That(host.Entity, Is.Not.Null, "the entity the addStamp calls go to");
        Assert.That(c.CountText, Is.Not.Empty.And.Contain("2").And.Contain("3"), "2 of 3 stamps");
        var list = host.Child("m_reward");
        Assert.That(list, Is.Not.Null);
        var dp = host.Get(list, "dataProvider");
        Assert.That((int)Rt.ToNumber(host.Get(dp, "length")), Is.EqualTo(2), "a row per reward");
        // the reward of 2 normal stamps can be claimed: its click sends mode 0
        Assert.That(c.OnCallback("onClickReward", new object[] { 2, 0 }), Is.True);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.Sent[0].Skip(2).ToArray(), Is.EqualTo(new byte[] { 0, 2, 0, 0, 0, 0 }));
        // a stamp quest's reward updates the movie (the third stamp)
        r.Rewarded.Add(1003);
        c.OnQuestEvent(1003);
        Assert.That(c.CountText, Does.Contain("3"));
        Assert.That(c.OnCallback("onClickCompleteReward", new object[0]), Is.True);
        Assert.That(r.Sent, Has.Count.EqualTo(2));
        Assert.That(r.Sent[1].Skip(2).ToArray(), Is.EqualTo(new byte[] { 1 }));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>getTooltipItem (uistampeventdialog.cpp:138) is the tooltip by item id, the one form with the sell price line.</summary>
    [Test]
    [GameData]
    public void ARewardsTooltipIsTheOneByItemId()
    {
        var (packs, src) = SetData();
        var model = new UiModel(GameTables.Shared(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        var c = new StampEventDialogController(Make().Board);
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        Assert.That(new UiHost(p, c, model).Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        var want = Ms2.Ui.Items.ItemTooltip.ById(model, 0x20, Potion, 1);
        Assert.That(want, Is.Not.Null);
        var got = c.GetUserData("getTooltipItem", new object[] { Potion, 1 }) as IDictionary<string, object>;
        Assert.That(got, Is.Not.Null);
        Assert.That(got.Keys, Is.EquivalentTo(want.Keys));
        // the item form has other members: the two must not be mixed up
        var item = new Ms2.Ui.Items.ItemTooltip(model, 0x20);
        Assert.That(item.Fill(Ms2.Ui.Items.Item.Create(model.Tables.Items, Potion, 1)), Is.True);
        Assert.That(((IDictionary<string, object>)item.Data).Keys, Is.Not.EquivalentTo(want.Keys));
    }

    /// <summary>OnLoadComplete (uistampeventdialog.cpp:108-111) plays the background clip m_eventBg at the event's title tag
    /// (ASMovieClip::vfunc_13 = GotoAndPlay, asmovieclip.cpp:111): a "halloween" event shows the halloween background.</summary>
    [Test]
    [GameData]
    public void TheBackgroundPlaysTheEventsTag()
    {
        var (packs, src) = SetData();
        var r = Make(x => x.Ev = Event() with { Tag = "halloween" });
        var model = new UiModel(GameTables.Shared(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        var c = new StampEventDialogController(r.Board);
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        var bg = host.Child("m_eventBg");
        Assert.That(bg, Is.Not.Null);
        Assert.That(Rt.ToString(host.Get(bg, "currentLabel")), Is.EqualTo("halloween"));
        Assert.That(rt.Errors, Is.Empty);
    }
}
