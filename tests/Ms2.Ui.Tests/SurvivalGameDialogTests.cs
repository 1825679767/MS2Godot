using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The Mushking Royale game windows over <see cref="MapleSurvivalManager"/> (the restored client's survivalkilllogdialog.cpp and
/// survivalgameresultdialog.cpp): the kill log HUD UISurvivalKillLogDialog (0x4fc5) lists the kill feed (Survival 0x19) and the
/// counts (0x1a, 0x1b), keeps the local player's killer; the result window UISurvivalGameResultDialog (0x4fc4) fills from the result
/// (0x11), its watch button sends SpectateMushtopia u8 0 + the killer, its exit leaves the field.
/// </summary>
[DataFixture]
public class SurvivalGameDialogTests
{
    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet Packs, MovieSource Src) Data()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static byte[] Bytes(IOutPacket p) { var w = new Maple2.PacketLib.Tools.ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    const string Me = "Hero", Killer = "Rival", Other = "Third";
    const long KillerChar = 4242;

    static UiHost Load(UiController c, UiModel model, MovieSource src)
    {
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        Assert.That(rt.Errors, Is.Empty);
        return h;
    }

    sealed class KillRig
    {
        public UiHost Host;
        public SurvivalKillLogDialogController C;
        public MapleSurvivalManager M;
        public readonly List<(string, int)> Lines = new();
        public readonly List<string> Sounds = new();
        public object Member(int i) => Host.Child("m_member" + i);
        public string Text(object parent, string n) => Rt.ToString(Host.Get(Host.Child(n, parent), "text"));
        public string Text(string n) => Rt.ToString(Host.Get(Host.Child(n), "text"));
        public bool Visible(string n) => Rt.ToBoolean(Host.Get(Host.Child(n), "visible"));
    }

    static KillRig OpenKillLog(bool load = true)
    {
        var (packs, src) = Data();
        var model = new UiModel(GameTables.Shared(packs, "en"));
        var r = new KillRig { M = new MapleSurvivalManager() };
        r.C = new SurvivalKillLogDialogController(r.M)
        {
            ChatLine = (t, k) => r.Lines.Add((t, k)),
            Sound = r.Sounds.Add,
            Common = id => model.Tables.Common(id),
            MyName = () => Me,
            CharacterIdByName = n => n == Killer ? KillerChar : 0,
        };
        if (load) r.Host = Load(r.C, model, src);
        return r;
    }

    static SurvivalPacket KillFeed(string killer, string victim) => new(SurvivalPacket.KillFeedMode) { Kill = new SurvivalKill(0, killer, victim, 0, 0) };

    [Test]
    [GameData]
    public void KillFeedFillsTheNewestLineFirst()
    {
        var r = OpenKillLog();
        r.M.Killed += k => r.C.AddKill(k.Killer, k.Victim);
        r.M.Apply(KillFeed(Killer, Other));
        r.M.Apply(KillFeed(Me, Killer));
        Assert.That(r.Text(r.Member(1), "m_attackerName"), Is.EqualTo(Me));
        Assert.That(r.Text(r.Member(1), "m_targetName"), Is.EqualTo(Killer));
        Assert.That(r.Text(r.Member(2), "m_attackerName"), Is.EqualTo(Killer));
        Assert.That(r.Text(r.Member(2), "m_targetName"), Is.EqualTo(Other));
        // isMyLog: the own kill is coloured, another's is white (SurvivalKillLogDialog.updateMemberInfo).
        Assert.That(Rt.ToNumber(r.Host.Get(r.Host.Child("m_attackerName", r.Member(1)), "textColor")), Is.EqualTo(16737530));
        Assert.That(Rt.ToNumber(r.Host.Get(r.Host.Child("m_attackerName", r.Member(2)), "textColor")), Is.EqualTo(16777215));
        // The own kill: BattleField_Kill and the 0x973 line with the victim, then System_KillPlayer.
        Assert.That(r.Sounds, Is.EqualTo(new[] { SurvivalKillLogDialogController.KillSound, SurvivalKillLogDialogController.KillPlayerSound }));
        Assert.That(r.Lines, Has.Count.EqualTo(1));
        Assert.That(r.Lines[0].Item1, Does.Contain(Killer));
        Assert.That(r.Lines[0].Item2, Is.EqualTo(SurvivalKillLogDialogController.ChatKind));
        Assert.That(r.C.KillerId, Is.Zero, "the local player was not killed");
    }

    [Test]
    [GameData]
    public void TheOwnDeathKeepsTheKillerForTheWatch()
    {
        var r = OpenKillLog();
        r.C.AddKill(Killer, Me);
        Assert.That(r.C.KillerName, Is.EqualTo(Killer));
        Assert.That(r.C.KillerId, Is.EqualTo(KillerChar));
        Assert.That(r.Lines.Single().Item1, Does.Contain(Killer), "0x972 names the killer");
        Assert.That(r.Sounds, Is.EqualTo(new[] { SurvivalKillLogDialogController.KillPlayerSound }));
        r.C.OnGameStart();
        Assert.That(r.C.KillerId, Is.Zero, "the game start clears the killer");
        Assert.That(r.C.KillerName, Is.Empty);
    }

    [Test]
    [GameData]
    public void AKillBeforeTheMovieWaitsForTheLoad()
    {
        var r = OpenKillLog(load: false);
        r.C.AddKill(Killer, Me);
        Assert.That(r.C.KillerId, Is.EqualTo(KillerChar), "the killer is kept at once");
        var (packs, src) = Data();
        r.Host = Load(r.C, new UiModel(GameTables.Shared(packs, "en")), src);
        Assert.That(r.Text(r.Member(1), "m_attackerName"), Is.EqualTo(Killer));
        Assert.That(r.Text(r.Member(1), "m_targetName"), Is.EqualTo(Me));
    }

    [Test]
    [GameData]
    public void TheCountsShowTheSurvivorsAndTheOwnKills()
    {
        var r = OpenKillLog();
        Action refresh = r.C.RefreshStatus;
        r.M.OwnKillsChanged += refresh;
        r.M.AliveCountsChanged += _ => refresh();
        r.M.Apply(new SurvivalPacket(SurvivalPacket.AliveCountsMode) { Alive = 17, Participants = 3 });
        r.M.Apply(new SurvivalPacket(SurvivalPacket.OwnKillsMode) { OwnKills = 2 });
        // setStatus(the 0x1b first count, its second, the 0x1a count): the first is the survivor text, the third the own kills.
        Assert.That(r.Text("m_textSurvivor"), Is.EqualTo("17"));
        Assert.That(r.Text("m_textKilledByMe"), Is.EqualTo("2"));
        r.C.SetVisiblePlayInfo(false);
        Assert.That(r.Visible("m_textKilledByMe"), Is.False);
        r.C.OnGameStart();
        Assert.That(r.Visible("m_textKilledByMe"), Is.True, "the game start shows the play info");
        Assert.That(r.C.InGame, Is.True);
        r.C.EndGame();
        Assert.That(r.C.InGame, Is.False);
    }

    sealed class ResultRig
    {
        public UiHost Host;
        public SurvivalGameResultDialogController C;
        public MapleSurvivalManager M;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<string> Notices = new();
        public int Leaves, HiddenPlayInfo, Field = 2000;
        public long Killer = KillerChar;
        public readonly List<bool> Hud = new(), Countdown = new();
        public bool CountdownOpen = true;
        public string Text(string path)
        {
            object o = Host.Entity;
            foreach (var n in path.Split('/')) o = Host.Child(n, o);
            return Rt.ToString(Host.Get(o, "text"));
        }
        public bool Visible(string path)
        {
            object o = Host.Entity;
            foreach (var n in path.Split('/')) o = Host.Child(n, o);
            return Rt.ToBoolean(Host.Get(o, "visible"));
        }
    }

    static ResultRig OpenResult(bool observer = true, int items = 2, bool countdown = true)
    {
        var (packs, src) = Data();
        var model = new UiModel(GameTables.Shared(packs, "en"));
        var r = new ResultRig { M = new MapleSurvivalManager(), CountdownOpen = countdown };
        r.C = new SurvivalGameResultDialogController(r.M)
        {
            CommonByKey = k => model.Tables.Common(k),
            Notice = r.Notices.Add,
            Table = () => model.Tables.MapleSurvival,
            FeatureEnabled = id => observer && id == SurvivalGameResultDialogController.ObserverFeature,
            HasLocalPlayer = () => true,
            FieldId = () => r.Field,
            KillerId = () => r.Killer,
            HidePlayInfo = () => r.HiddenPlayInfo++,
            Watch = id => r.Sent.Add(new SpectateMushtopiaWatch(id)),
            Leave = () => r.Leaves++,
            ShowHud = r.Hud.Add,
            CountdownShown = () => r.CountdownOpen,
            ShowCountdown = r.Countdown.Add,
        };
        var values = new int[16];
        values[SurvivalGameResultDialogController.Record4] = 20;
        values[SurvivalGameResultDialogController.Rank] = 1;
        values[SurvivalGameResultDialogController.Seconds] = 3725;
        values[SurvivalGameResultDialogController.Record15] = 4;
        var rewards = new[] { new SurvivalResultItem(20000001, 1, 3, new bool[4]), new SurvivalResultItem(20000002, 1, 1, new bool[4]) }.Take(items).ToArray();
        r.M.Apply(new SurvivalPacket(SurvivalPacket.ResultMode) { ResultValues = values, ResultFloats = new float[4], ResultItems = rewards });
        r.Host = Load(r.C, model, src);
        r.C.Show();
        return r;
    }

    [Test]
    [GameData]
    public void TheResultFillsTheRecordAndTheRewardSlots()
    {
        var r = OpenResult();
        Assert.That(r.Text("m_top/m_text/m_textRanking/m_Text"), Is.EqualTo("1/20"));
        Assert.That(r.Text("m_top/m_text/m_textKill/m_Text"), Is.EqualTo("4"));
        Assert.That(r.Text("m_top/m_text/m_textPlayTime/m_Text"), Is.EqualTo("01:02:05"));
        Assert.That(r.Visible("m_bottom/m_RewardItems/m_slot1"), Is.True);
        Assert.That(r.Visible("m_bottom/m_RewardItems/m_slot2"), Is.True);
        Assert.That(r.Visible("m_bottom/m_RewardItems/m_slot3"), Is.False);
        Assert.That(r.Visible("m_bottom/m_btnWatch"), Is.True, "observer feature on: the watch button shows");
        Assert.That(SurvivalGameResultDialogController.MessageKey(1), Is.EqualTo(SurvivalGameResultDialogController.VictoryKey));
        Assert.That(SurvivalGameResultDialogController.MessageKey(10), Is.EqualTo(SurvivalGameResultDialogController.TopNKey));
        Assert.That(SurvivalGameResultDialogController.MessageKey(11), Is.EqualTo(SurvivalGameResultDialogController.EtcKey));
    }

    [Test]
    [GameData]
    public void WithoutTheObserverFeatureTheWatchButtonHides()
    {
        var r = OpenResult(observer: false);
        Assert.That(r.Visible("m_bottom/m_btnWatch"), Is.False);
        Assert.That(r.C.OnWatch(), Is.False);
        Assert.That(r.Sent, Is.Empty);
    }

    [Test]
    [GameData]
    public void WatchSendsTheKillerAndDoesNotLeave()
    {
        var r = OpenResult();
        Assert.That(r.C.OnCallback("OnWatch", Array.Empty<object>()), Is.True);
        Assert.That(r.Sent.Select(Bytes).Single(), Is.EqualTo(new byte[] { 0, 0x92, 0x10, 0, 0, 0, 0, 0, 0 }));
        Assert.That(r.Sent[0].Op, Is.EqualTo(Outbound.SpectateMushtopia));
        Assert.That(r.HiddenPlayInfo, Is.EqualTo(1), "the kill log hides its play info");
        Assert.That(r.C.CloseAsked, Is.True);
        Assert.That(r.Leaves, Is.Zero, "a watch keeps the player on the field");
    }

    [Test]
    [GameData]
    public void AFinishedGameRefusesTheWatch()
    {
        var r = OpenResult();
        r.M.Apply(new SurvivalPacket(SurvivalPacket.GameFinishMode) { Finished = new long[] { 7 } });
        Assert.That(r.C.OnWatch(), Is.False);
        Assert.That(r.Notices, Has.Count.EqualTo(1));
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.C.CloseAsked, Is.False);
    }

    [Test]
    [GameData]
    public void ExitLeavesTheFieldOnlyFromTheResultField()
    {
        var r = OpenResult();
        r.C.OnCallback("OnExit", Array.Empty<object>());
        Assert.That(r.C.CloseAsked, Is.True);
        Assert.That(r.Leaves, Is.EqualTo(1), "RequestMoveField 1");
        r.C.Close();
        Assert.That(r.Leaves, Is.EqualTo(1), "a second close of the closing window sends nothing");

        var moved = OpenResult();
        moved.Field = 2001;
        moved.C.OnCallback("OnExit", Array.Empty<object>());
        Assert.That(moved.Leaves, Is.Zero, "the player already left the result's field");
    }

    [Test]
    [GameData]
    public void TheResultHidesTheHudAndTheCountdownUntilItCloses()
    {
        var r = OpenResult();
        Assert.That(r.Hud, Is.EqualTo(new[] { false }), "slot 8 Show hides the player info, game menu and quest guide");
        Assert.That(r.Countdown, Is.EqualTo(new[] { false }), "the open countdown hides under the result window");
        r.C.Show();
        Assert.That(r.Hud, Has.Count.EqualTo(1), "a second result packet hides nothing twice");
        r.C.OnCallback("OnExit", Array.Empty<object>());
        Assert.That(r.Hud, Is.EqualTo(new[] { false, true }), "vfunc_67 shows them again");
        Assert.That(r.Countdown, Is.EqualTo(new[] { false, true }));
        r.C.Close();
        Assert.That(r.Hud, Has.Count.EqualTo(2), "a second close shows nothing twice");

        var watch = OpenResult();
        watch.C.OnWatch();
        Assert.That(watch.Hud, Is.EqualTo(new[] { false, true }), "the watch close shows them again too");
    }

    [Test]
    [GameData]
    public void AClosedCountdownIsNotReopenedByTheResult()
    {
        var r = OpenResult(countdown: false);
        r.C.OnCallback("OnExit", Array.Empty<object>());
        Assert.That(r.Countdown, Is.Empty, "no countdown was open: nothing is hidden or shown");
        Assert.That(r.Hud, Is.EqualTo(new[] { false, true }));
    }

    [Test]
    public void TheWatchRequestIsModeZeroAndTheCharacter()
    {
        var p = new SpectateMushtopiaWatch(0x0102030405060708);
        Assert.That(p.Op, Is.EqualTo(Outbound.SpectateMushtopia));
        Assert.That(Bytes(p), Is.EqualTo(new byte[] { 0, 8, 7, 6, 5, 4, 3, 2, 1 }));
    }

    sealed class ObserverRig
    {
        public UiHost Host;
        public SurvivalObserverDialogController C;
        public readonly List<string> Calls = new();
        public readonly List<string> Notices = new();
        public (string Text, Action Ok)? Asked;
        public long Now = 1000;
        public int Field = 2000;
        public bool Observing = true, Squad;
        public readonly Dictionary<string, string> Texts = new();
        public Func<string, string> Common;
        public UiModel Model;
        public string Message => Rt.ToString(Host.Get(Host.Child("m_gameMessage"), "text"));
        public string Target => Rt.ToString(Host.Get(Host.Entity, "m_targetName"));
    }

    static ObserverRig OpenObserver(bool load = true)
    {
        var (packs, src) = Data();
        var model = new UiModel(GameTables.Shared(packs, "en"));
        var r = new ObserverRig();
        r.C = new SurvivalObserverDialogController
        {
            CommonByKey = k => r.Common != null ? r.Common(k) : r.Texts.TryGetValue(k, out var t) ? t : "<" + k + ">",
            Notice = r.Notices.Add,
            SquadGame = () => r.Squad,
            AskExit = (t, ok) => r.Asked = (t, ok),
            Stop = () => r.Calls.Add("stop"),
            Leave = () => r.Calls.Add("leave"),
            NowMs = () => r.Now,
            FieldId = () => r.Field,
            Observing = () => r.Observing,
        };
        r.C.OnOpen(Killer);
        if (load) r.Host = Load(r.C, model, src);
        r.Model = model;
        return r;
    }

    [Test]
    [GameData]
    public void TheObserverHudNamesTheWatchedPlayerOnLoad()
    {
        var r = OpenObserver();
        Assert.That(r.Target, Is.EqualTo(Killer), "initData(name) on the load");
        Assert.That(r.Message, Is.Empty);
        r.C.ChangePlayerName(Other);
        Assert.That(r.Target, Is.EqualTo(Other));
        Assert.That(r.C.PlayerName, Is.EqualTo(Other));
    }

    [Test]
    [GameData]
    public void EscAsksAndOkStopsWatchingThenLeaves()
    {
        var r = OpenObserver();
        Assert.That(r.C.EscapeKey(), Is.True, "the observer HUD takes the Esc");
        Assert.That(r.Asked?.Text, Is.EqualTo("<" + SurvivalObserverDialogController.ExitKey + ">"));
        Assert.That(r.Calls, Is.Empty, "nothing is sent before the box's OK");
        r.Asked!.Value.Ok();
        Assert.That(r.Calls, Is.EqualTo(new[] { "stop", "leave" }));
    }

    [Test]
    [GameData]
    public void AClosedObserverHudLetsTheEscGo()
    {
        var r = OpenObserver();
        r.C.Close();
        Assert.That(r.C.IsOpen, Is.False);
        Assert.That(r.C.EscapeKey(), Is.False);
        Assert.That(r.Asked, Is.Null);
    }

    [Test]
    [GameData]
    public void TheGameFinishStartsTheLeaveTimerOnce()
    {
        var r = OpenObserver();
        r.C.OnGameFinish(localIn: true);
        Assert.That(r.C.LeaveTimerOn, Is.True);
        Assert.That(r.Notices, Is.EqualTo(new[] { "<" + SurvivalObserverDialogController.FinishKey + ">" }), "no squad game: the notice");
        Assert.That(r.Message, Is.Empty);
        r.Now += SurvivalObserverDialogController.LeaveDelayMs - 1;
        r.C.Tick();
        Assert.That(r.Calls, Is.Empty, "not due yet");
        r.Now += 1;
        r.C.Tick();
        r.C.Tick();
        Assert.That(r.Calls, Is.EqualTo(new[] { "leave" }), "the due timer leaves once, without the stop");
        Assert.That(r.C.LeaveTimerOn, Is.False);
    }

    [Test]
    [GameData]
    public void TheGameFinishWithoutTheOwnSquadIsANotice()
    {
        var r = OpenObserver();
        r.C.OnGameFinish(localIn: false);
        Assert.That(r.Notices, Is.EqualTo(new[] { "<" + SurvivalObserverDialogController.FinishKey + ">" }));
        Assert.That(r.Message, Is.Empty);
        Assert.That(r.C.LeaveTimerOn, Is.True);
    }

    [Test]
    [GameData]
    public void TheSoloFinishNoticeNamesTheWinner()
    {
        var r = OpenObserver();
        r.Texts[SurvivalObserverDialogController.FinishKey] = "{0} is the last Mapler standing!";
        r.C.OnGameFinish(localIn: false);
        Assert.That(r.Notices, Is.EqualTo(new[] { Killer + " is the last Mapler standing!" }));
        Assert.That(r.Message, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheOwnIdInTheFinishListIsNoSquadGame()
    {
        // the fork's end packet lists the fallen too, so a fallen solo watcher is in the list: still the solo notice
        var r = OpenObserver();
        r.Texts[SurvivalObserverDialogController.FinishKey] = "{0} is the last Mapler standing!";
        r.Texts[SurvivalObserverDialogController.SquadFinishKey] = "{0} wins!";
        r.C.OnGameFinish(localIn: true);
        Assert.That(r.Notices, Is.EqualTo(new[] { Killer + " is the last Mapler standing!" }));
        Assert.That(r.Message, Is.Empty);
    }

    [Test]
    [GameData]
    public void ASquadGameWithoutTheSquadTextFallsBackToTheNotice()
    {
        var r = OpenObserver();
        r.Squad = true;
        r.Texts[SurvivalObserverDialogController.FinishKey] = "{0} is the last Mapler standing!";
        r.Texts[SurvivalObserverDialogController.SquadFinishKey] = "";
        r.C.OnGameFinish(localIn: true);
        Assert.That(r.Notices, Is.EqualTo(new[] { Killer + " is the last Mapler standing!" }));
        Assert.That(r.Message, Is.Empty);
    }

    [Test]
    [GameData]
    public void ASquadGameShowsTheSquadTextInTheHud()
    {
        var r = OpenObserver();
        r.Squad = true;
        r.Texts[SurvivalObserverDialogController.SquadFinishKey] = "{0} wins!";
        r.C.OnGameFinish(localIn: true);
        Assert.That(r.Message, Is.EqualTo(Killer + " wins!"));
        Assert.That(r.Notices, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheDataFinishTextsAreFilled()
    {
        // the data set's own texts: KMS has no squad key (the notice), GMS2 has "{0} wins!" (the HUD message)
        foreach (var squad in new[] { false, true })
        {
            var r = OpenObserver();
            r.Common = k => r.Model.Tables.Common(k);
            r.Squad = squad;
            r.C.OnGameFinish(localIn: true);
            var shown = r.Notices.Append(r.Message).Where(t => t.Length != 0).ToList();
            Assert.That(shown, Has.Count.EqualTo(1), $"squad {squad}: one text, notice or HUD message");
            Assert.That(shown[0], Does.Contain(Killer).And.Not.Contain("{0}"), $"squad {squad}");
        }
    }

    [Test]
    [GameData]
    public void AFieldChangeOrTheObserverStateEndingClosesTheHud()
    {
        var moved = OpenObserver();
        moved.Field = 2001;
        moved.C.Tick();
        Assert.That(moved.C.IsOpen, Is.False, "a field other than the one it opened on");
        var back = OpenObserver();
        back.Observing = false;
        back.C.Tick();
        Assert.That(back.C.IsOpen, Is.False, "the local player left the observer state");
        var stays = OpenObserver();
        stays.C.Tick();
        Assert.That(stays.C.IsOpen, Is.True);
    }

    [Test]
    [GameData]
    public void AFinishOnAClosedObserverHudDoesNothing()
    {
        var r = OpenObserver();
        r.C.Close();
        r.C.OnGameFinish(localIn: false);
        r.Now += SurvivalObserverDialogController.LeaveDelayMs * 2;
        r.C.Tick();
        Assert.That(r.Notices, Is.Empty);
        Assert.That(r.Calls, Is.Empty);
        Assert.That(r.C.LeaveTimerOn, Is.False);
    }

    [Test]
    public void TheStopRequestIsModeThree()
    {
        var p = new SpectateMushtopiaStop();
        Assert.That(p.Op, Is.EqualTo(Outbound.SpectateMushtopia));
        Assert.That(Bytes(p), Is.EqualTo(new byte[] { 3 }));
    }

    [Test]
    [GameData]
    public void TheGlobalResultNamesTheWinnersAndHasRulesForWatching()
    {
        var r = OpenResult();
        string finish = ClientText(r, "s_maple_survival_finish", "Ann, Bob"), squadWin = ClientText(r, "s_maple_survival_squad_finish", "Ann, Bob");
        r.C.WinnerNames = () => "Ann, Bob";
        r.C.OnGameFinish(true);
        Assert.That(r.Notices, Is.Empty, "the Korean version says nothing here");
        r.C.Gms2 = () => true;
        r.C.OnGameFinish(false);
        Assert.That(r.Notices, Is.EqualTo(new[] { finish }));
        r.Notices.Clear();

        r.C.SquadField = () => true;
        r.C.PartyMemberAlive = () => false;
        Assert.That(r.C.OnWatch(), Is.False, "no party member left to watch");
        Assert.That(r.Notices, Is.EqualTo(new[] { r.C.CommonByKey("s_maple_survival_ui_observer_not_exist_alive_party_member") }));
        Assert.That(r.Sent, Is.Empty);
        int shut = 0;
        r.C.ShutdownNotice = () => shut++;
        r.C.ObserverShutdown = () => true;
        Assert.That((r.C.OnWatch(), shut), Is.EqualTo((false, 1)));

        r.C.OnGameFinish(true);
        if (squadWin.Length != 0) Assert.That(squadWin, Does.Contain("Ann, Bob"));       // the Korean data has no such text
        Assert.That(r.Notices, Has.Count.EqualTo(1), "a squad's win is the headline, not a notice");
    }

    static string ClientText(ResultRig r, string key, string names) => Ms2.Quest.ClientFormat.Format(r.C.CommonByKey(key) ?? "", names);

    [Test]
    [GameData]
    public void TheResultsBonusIconTellsItsExpBonuses()
    {
        var r = OpenResult();
        if (string.IsNullOrEmpty(r.C.CommonByKey("s_maple_survival_pass_buff_improve_kill_exp"))) Assert.Ignore("the data has no bonus texts");
        Assert.That(r.C.GetTooltip(new object[] { "buffIcon" })?["text"] as string ?? "", Is.Empty, "no bonus");
        r.M.Apply(new SurvivalPacket(SurvivalPacket.ResultMode) { ResultValues = r.M.Result.ResultValues, ResultFloats = new[] { 10f, 0f, 0f, 25f } });
        string text = (string)r.C.GetTooltip(new object[] { "buffIcon" })?["text"];
        Assert.That(text, Does.Contain("10").And.Contain("25"));
        Assert.That(text.Split('\n'), Has.Length.EqualTo(2));
        Assert.That(r.C.GetTooltip(new object[] { "other" }), Is.Null);
    }
}
