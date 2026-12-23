using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The micro game dialogs on their movies (needs MS2_DATA): UIMicroGameRps 0x4f60, UIMicroGameCoupleDance 0x4f70,
/// UIMicroGameCoupleDanceMessage 0x4f72 and UICoupleDanceEventDialog 0x4f71.</summary>
[DataFixture]
public class MicrogameDialogsTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static void Setup()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        tables ??= GameTables.Shared(packs, "en");
    }

    static UiHost Load(UiController c, Action<object, string, object[]> invoked = null)
    {
        Setup();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables)) { ClientStageW = 1920, ClientStageH = 1080, Invoked = invoked };
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        return h;
    }

    static readonly object[] None = System.Array.Empty<object>();

    [Test, GameData]
    public void TheRockPaperScissorsMovieHasTheCallsAndSendsTheCardAtTimeUp()
    {
        var sent = new List<MicrogameSend>();
        var c = new MicroGameRpsController { Send = sent.Add, RandomCard = () => 2 };
        var h = Load(c);
        foreach (var m in new[] { "popUp", "hide" }) Assert.That(h.Has(h.Entity, m), Is.True, m);
        c.PopUp();
        Assert.That(c.Shown, Is.True);
        // FUN_140e664a0: the stage centre plus OffsetActionTooltipX/Y (defaults 50, -30), the Y one less 0x32
        Assert.That(c.Place, Is.EqualTo((960 + 50, 540 - 30 - 0x32)));
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "x")), Is.EqualTo(1010));
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "y")), Is.EqualTo(460));
        h.Player.StageW = 1280; h.Player.StageH = 720;
        c.Process();   // vfunc_15 places it again
        Assert.That(c.Place, Is.EqualTo((640 + 50, 360 - 30 - 0x32)));
        Assert.That(c.OnCallback("onSelectCard", new object[] { 1 }), Is.True);
        Assert.That(c.OnCallback("onSelectTimeUp", None), Is.True);
        Assert.That(sent, Is.EqualTo(new MicrogameSend[] { new RpsPlayCard(1) }));
        c.Hide();
        Assert.That(c.Shown, Is.False);
    }

    [Test, GameData]
    public void NoPickAtTimeUpSendsARandomCard()
    {
        var sent = new List<MicrogameSend>();
        var c = new MicroGameRpsController { Send = sent.Add, RandomCard = () => 2 };
        Load(c);
        c.PopUp();
        c.OnCallback("onSelectTimeUp", None);
        Assert.That(sent, Is.EqualTo(new MicrogameSend[] { new RpsPlayCard(2) }));
    }

    [Test, GameData]
    public void TheCoupleDanceMovieShowsThreeDancesAndSendsThePick()
    {
        var sent = new List<MicrogameSend>();
        var c = new MicroGameCoupleDanceController
        {
            Send = sent.Add,
            Context = () => (77, 5),
            Round = () => 2,
            Random = n => 0,
        };
        var h = Load(c);
        foreach (var m in new[] { "popUp", "hide", "selectBtnByDanceIndex" }) Assert.That(h.Has(h.Entity, m), Is.True, m);
        c.Show(0, 7);
        Assert.That(c.Dances.Count(d => d >= 0), Is.EqualTo(3));
        int pick = c.Dances[1];
        c.OnCallback("onSelectDance", new object[] { pick });
        c.OnCallback("onSelectTimeUp", None);
        Assert.That(sent, Is.EqualTo(new MicrogameSend[] { new DanceSelect(77, 2, (short)pick) }));
        c.Hide();
        Assert.That(c.Selected, Is.EqualTo(-1));
    }

    static (double, double) At(UiHost h) => (Rt.ToNumber(h.Get(h.Entity, "x")), Rt.ToNumber(h.Get(h.Entity, "y")));

    [TestCase(0)] [TestCase(1)] [GameData]
    public void TheDancePickStandsBesideTheStageCentre(int mode)
    {
        // UpdatePosition @0x140e648d0: half the stage plus OffsetActionTooltipX/Y (defaults 50, -30), the Y one less 0x32
        var c = new MicroGameCoupleDanceController { Context = () => (77, 5), Random = n => 0 };
        var h = Load(c);
        c.Show(mode, 9);
        Assert.That(At(h), Is.EqualTo((1010d, 460d)));
        h.Player.StageW = 1280; h.Player.StageH = 720;
        c.Process();    // vfunc_15, every frame
        Assert.That(At(h), Is.EqualTo((690d, 280d)));
        c.OffsetX = 10; c.OffsetY = 0;
        c.Process();
        Assert.That(At(h), Is.EqualTo((650d, 310d)), "the constants' values");
        Assert.That(c.Place, Is.EqualTo((650, 310)));
    }

    [Test, GameData]
    public void APickShownBeforeItsMovieIsPlacedInEveryMovie()
    {
        // the scene shows the pick first and loads its movie after that; a movie freed and loaded again starts at 0, 0
        var dance = new MicroGameCoupleDanceController { Context = () => (77, 5), Random = n => 0 };
        dance.Show(1, 9);
        var rps = new MicroGameRpsController();
        rps.PopUp();
        for (int load = 0; load < 2; load++)
        {
            Assert.That(At(Load(dance)), Is.EqualTo((1010d, 460d)), $"dance, load {load}");
            Assert.That(At(Load(rps)), Is.EqualTo((1010d, 460d)), $"rock paper scissors, load {load}");
        }
    }

    [Test, GameData]
    public void AnArcadePickShownBeforeItsMovieGetsThePacketsSeconds()
    {
        // FUN_140e64590 gives the movie's popUp the packet's time; the scene shows the pick first and loads its movie after that
        var c = new MicroGameCoupleDanceController { Context = () => (77, 5), Random = n => 0 };
        c.Show(1, 9);
        var popUps = new List<object[]>();
        Load(c, (_, method, args) => { if (method == "popUp") popUps.Add(args); });
        Assert.That(popUps, Is.EqualTo(new[] { new object[] { 1, 2, 3, 9 } }));
    }

    [Test, GameData]
    public void ADanceOutsideTheShownThreeIsNotKept()
    {
        var sent = new List<MicrogameSend>();
        var c = new MicroGameCoupleDanceController { Send = sent.Add, Context = () => (77, 5), Round = () => 0, Random = n => 1 };
        Load(c);
        c.Show(0, 7);
        int outside = Enumerable.Range(0, 5).First(d => !c.Dances.Contains(d));
        c.OnCallback("onSelectDance", new object[] { outside });
        c.OnCallback("onSelectTimeUp", None);
        var s = (DanceSelect)sent.Single();
        Assert.That(s.Dance, Is.EqualTo((short)c.Dances[1]), "the random one of the three shown");
    }

    [Test, GameData]
    public void TheTimeUpNeedsTheStateAndTheEvent()
    {
        var sent = new List<MicrogameSend>();
        var c = new MicroGameCoupleDanceController { Send = sent.Add, Context = () => null, Round = () => 0, Random = n => 0 };
        Load(c);
        c.Show(0, 7);
        c.OnCallback("onSelectTimeUp", None);
        Assert.That(c.Selected, Is.EqualTo(-1), "without the event nothing is picked");
        c.Context = () => (1, 5);
        c.Round = () => null;
        c.OnCallback("onSelectTimeUp", None);
        Assert.That(sent, Is.Empty);
        Assert.That(c.Selected, Is.EqualTo(c.Dances[0]), "the random pick comes before the state check");
    }

    [Test, GameData]
    public void TheDanceOfTheStageIsAmongTheThreeShown()
    {
        var c = new MicroGameCoupleDanceController { Context = () => (77, 40), Random = n => n - 1 };
        Load(c);
        c.SetPrevious(4);
        c.Show(0, 7);
        Assert.That(c.Dances, Does.Contain(4));
    }


    [Test, GameData]
    public void TheArcadeModeAsksForTheArcadeCodeNotTheDanceSend()
    {
        var sent = new List<MicrogameSend>();
        var codes = new List<int>();
        var c = new MicroGameCoupleDanceController { Send = sent.Add, PlayArcade = codes.Add };
        Load(c);
        c.Show(1, 9);
        codes.Clear();   // the movie's popUp may call back for its own default
        Assert.That(c.Dances.Take(3), Is.EqualTo(new[] { 1, 2, 3 }));
        c.OnCallback("onSelectDance", new object[] { 0 });      // not among the three: nothing
        c.OnCallback("onSelectDance", new object[] { 1 });
        c.OnCallback("onSelectDance", new object[] { 2 });
        c.OnCallback("onSelectDance", new object[] { 3 });
        Assert.That(codes, Is.EqualTo(new[] { 2, 1, 3 }), "the code of the dance's slot");
        Assert.That(sent, Is.Empty);
    }

    [Test, GameData]
    public void TheMessageDialogShowsAMessageAndAStageMessage()
    {
        var c = new MicroGameCoupleDanceMessageController();
        var h = Load(c);
        foreach (var m in new[] { "showMessage", "showStageMessage", "resizeStage" }) Assert.That(h.Has(h.Entity, m), Is.True, m);
        c.ShowMessage("hello", 3f);
        Assert.That(c.Last, Is.EqualTo((-1, "hello", 3f)));
        c.ShowStageMessage(2, "stage", 1.5f);
        Assert.That(c.Last, Is.EqualTo((2, "stage", 1.5f)));
    }

    static CoupleDanceEvent Event(int days) => new(1, 55, 0, 0,
        Enumerable.Range(0, days).Select(i => (20000001 + i, 1, 1)).ToList(), 0, 3,
        new[] { "a", "b" }, new[] { ("x", "y") }, 0);

    [Test, GameData]
    public void TheEventWindowShowsTheStepsAndClaimsOnlyReachedOnes()
    {
        var sent = new List<MicrogameSend>();
        var ev = Event(4);
        string states = "1,2,3,0";
        var c = new EventWindowRig(sent, () => ev, () => states).C;
        var h = Load(c);
        foreach (var m in new[] { "setData", "refreshBannerButton" }) Assert.That(h.Has(h.Entity, m), Is.True, m);
        Assert.That(c.Steps, Is.EqualTo(new[] { (false, true, false), (false, true, true), (true, true, false), (false, false, false) }));
        Assert.That(c.RecountCompletedSteps(), Is.EqualTo(2));
        c.OnCallback("onReward", new object[] { 0 });
        c.OnCallback("onReward", new object[] { 2 });      // already received
        c.OnCallback("onReward", new object[] { 3 });      // not reached
        c.OnCallback("onReward", new object[] { 9 });      // beyond the items
        c.OnCallback("onReward", new object[] { 1 });
        Assert.That(sent, Is.EqualTo(new MicrogameSend[] { new DanceClaimReward(55, 0), new DanceClaimReward(55, 1) }));
        states = "3,2,3,1";
        c.OnUserValueChanged();
        Assert.That(c.Steps[0], Is.EqualTo((true, true, false)));
    }

    [Test, GameData]
    public void TheBannerButtonOpensTheBannerThroughTheChecks()
    {
        var sent = new List<MicrogameSend>();
        var notices = new List<string>();
        var stub = new EventWindowRig(sent, () => Event(1), () => "");
        var c = stub.C;
        c.Notice = notices.Add;
        // uicoupledanceeventdialog.cpp:242-257: the state, the action key, the position, each with its own notice
        bool state = false, action = false, place = false;
        c.StateOk = () => state; c.NoAction = () => action; c.PositionOk = () => place;
        Load(c);
        c.OnCallback("onOpenBanner", None);
        state = true;
        c.OnCallback("onOpenBanner", None);
        action = true;
        c.OnCallback("onOpenBanner", None);
        Assert.That(notices, Is.EqualTo(new[]
        {
            "s_microgame_couple_dance_open_banner_failed_wrong_state",
            "s_microgame_couple_dance_open_banner_failed_action_key",
            "s_microgame_couple_dance_request_failed_wrong_position",
        }));
        Assert.That(sent, Is.Empty);
        place = true;
        c.OnCallback("onOpenBanner", None);
        Assert.That(sent, Is.EqualTo(new MicrogameSend[] { new DanceOpenBanner(55) }));
    }

    [Test, GameData]
    public void TheBannerButtonFollowsThePartyFlag()
    {
        bool? flag = null;
        var c = new EventWindowRig(new List<MicrogameSend>(), () => Event(1), () => "").C;
        c.BannerOpenFlag = () => flag;
        Load(c);
        c.RefreshBannerButton();
        Assert.That(c.BannerOpen, Is.False);
        flag = true;
        c.RefreshBannerButton();
        Assert.That(c.BannerOpen, Is.True);
        int boxes = 0;
        c.CloseBannerBox = () => boxes++;
        c.OnCallback("onCloseBanner", None);
        flag = false;
        c.OnCallback("onCloseBanner", None);
        Assert.That(boxes, Is.EqualTo(1), "the close box only while the banner is open");
    }

    [Test, GameData]
    public void ClosingTheEventWindowInTheBannerStateGoesBackToIdle()
    {
        int idle = 0;
        var c = new EventWindowRig(new List<MicrogameSend>(), () => Event(1), () => "").C;
        c.CloseInBannerState = () => idle++;
        Load(c);
        c.Close();
        Assert.That(idle, Is.EqualTo(1));
    }

    [Test, GameData]
    public void TheCloseAsksWhileThePartyFlagIsSetAndItsAnswerZeroCloses()
    {
        bool? flag = null;
        var boxes = new List<MessageBoxData>();
        var c = new EventWindowRig(new List<MicrogameSend>(), () => Event(1), () => "").C;
        c.BannerOpenFlag = () => flag;
        c.ShowBox = boxes.Add;
        var h = Load(c);
        h.Model.HasLocalPlayer = true;
        Assert.That(c.RequestClose(), Is.False, "no party component: the window just closes");
        flag = false;
        Assert.That(c.RequestClose(), Is.False, "the flag clear: the window just closes");
        flag = true;
        h.Model.HasLocalPlayer = false;
        Assert.That(c.RequestClose(), Is.False, "no local player");
        h.Model.HasLocalPlayer = true;
        Assert.That(c.RequestClose(), Is.True);
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(boxes[0].Extra, Is.EqualTo("askClose"));
        Assert.That(boxes[0].EnterAllowed, Is.True, "the client leaves Enter on for this one");
        Assert.That(boxes[0].Msg, Is.EqualTo(tables.Common("s_microgame_couple_dance_event_ask_close") ?? ""));
        Assert.That(c.IsClosed, Is.False, "the box asks first");
    }

    /// <summary>Esc and the close button ask the same as the game menu toggle: the box while the flag is set, else the close.</summary>
    [Test, GameData]
    public void EscAndTheCloseButtonAskWhileThePartyFlagIsSet()
    {
        foreach (bool esc in new[] { false, true })
        {
            bool? flag = true;
            var boxes = new List<MessageBoxData>();
            var c = new EventWindowRig(new List<MicrogameSend>(), () => Event(1), () => "").C;
            c.BannerOpenFlag = () => flag;
            c.ShowBox = boxes.Add;
            int closes = 0;
            c.CloseInBannerState = () => closes++;     // runs in the close (vfunc_67)
            var h = Load(c);
            h.Model.HasLocalPlayer = true;
            void CloseIt() { if (esc) c.EscapeClose(); else Assert.That(c.OnCallbackBeforeDialog("onCloseDialog", None), Is.True); }
            CloseIt();
            Assert.That((boxes.Count, boxes[0].Extra, closes), Is.EqualTo((1, "askClose", 0)), esc ? "Esc" : "close button");
            flag = false;
            CloseIt();
            Assert.That((boxes.Count, closes), Is.EqualTo((1, 1)), (esc ? "Esc" : "close button") + ": the flag clear closes");
        }
    }

    [Test]
    public void TheRecountRefreshesTheMenuCountAndNoEventKeepsIt()
    {
        CoupleDanceEvent ev = Event(3);
        string states = "1,2,0";
        int refreshed = 0;
        var c = new EventWindowRig(new List<MicrogameSend>(), () => ev, () => states).C;
        c.CountChanged = () => refreshed++;
        c.OnUserValueChanged();     // closed window: a recount
        Assert.That(c.CompletedSteps, Is.EqualTo(2));
        Assert.That(refreshed, Is.EqualTo(1));
        ev = null;
        states = "0,0,0";
        Assert.That(c.RecountCompletedSteps(), Is.EqualTo(2), "no event: the count is kept");
        Assert.That(refreshed, Is.EqualTo(1), "no event: no menu refresh");
    }

    sealed class EventWindowRig
    {
        public readonly CoupleDanceEventDialogController C;
        public EventWindowRig(List<MicrogameSend> sent, Func<CoupleDanceEvent> ev, Func<string> states) =>
            C = new CoupleDanceEventDialogController { Send = sent.Add, Event = ev, StepStates = states };
    }
}
