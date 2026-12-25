using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The party damage meter on its movie (needs MS2_DATA): the ranking from the battle record manager's party group,
/// the modes, the reset, close and notice calls and the member removal (uipartydialog.cpp:1191-1414).</summary>
[DataFixture]
public class PartyDpsDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static void Open(UiController c)
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        tables ??= GameTables.Shared(packs, "en");
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 5; i++) p.Tick();
    }

    sealed class Env
    {
        public uint Now = 1_000;
        public readonly PartyBook Book = new();
        public readonly BattleRecordManager Records;
        public readonly List<string> Chat = new();
        public Env(int members = 3)
        {
            Records = new BattleRecordManager { Tick = () => Now, CharacterIdOf = id => id, NpcClassOf = _ => 6 };
            Book.BattleRecords = Records;
            var list = Enumerable.Range(1, members).Select(i => new PartyInfoMember(false, User(i))).ToArray();
            Book.Apply(new PartyInfo(false, 7, 1, list, false, 0), 1, true);
        }
    }

    static PartyUser User(long id) => new() { CharacterId = id, Name = "M" + id, Level = (short)(10 + id), Job = 10 * (int)id };

    static PartyDpsController Dialog(Env e)
    {
        var c = new PartyDpsController(e.Book, e.Records)
        {
            SelfCharacterId = () => 2,
            ServerNow = () => new DateTimeOffset(2026, 11, 21, 13, 4, 5, TimeSpan.Zero).ToUnixTimeSeconds(),
            PartyChat = e.Chat.Add,
        };
        Open(c);
        return c;
    }

    static object Get(UiHost h, object o, params string[] path)
    {
        foreach (var k in path) o = h.Get(o, k);
        return o;
    }

    [Test]
    [GameData]
    public void TheOpenStartsTheGroupAndRanksTheMembersByTheMeter()
    {
        var e = new Env();
        var c = Dialog(e);
        var h = c.Host;
        Assert.That((e.Records.IsGroupActive(1), e.Records.GroupStartTick(1)), Is.EqualTo((true, 1000u)), "StartGroupIfInactive");
        e.Records.RecordDamage(3, 99, new[] { new Hit(0, -3000) });
        e.Records.RecordDamage(2, 99, new[] { new Hit(1, -1234) });
        e.Now = 2_000;
        c.Update(e.Now);                                    // arms the timer
        c.Update(e.Now + 100);
        Assert.That(c.Ranking.Select(m => m.CharacterId), Is.EqualTo(new long[] { 3, 2, 1 }));
        var top = Get(h, h.Entity, "m_TopRank", "data");
        Assert.That((Rt.ToString(h.Get(top, "name")), Rt.ToString(h.Get(top, "meterText")), Rt.ToNumber(h.Get(top, "meterValue"))),
            Is.EqualTo(("M3", "3,000", 3000.0)), "rank 1 goes to SetTopRank, the text grouped");
        Assert.That(Rt.ToInt32(Get(h, h.Entity, "m_members", "numChildren")), Is.EqualTo(2), "ranks 2 and 3 are rows");
        Assert.That(Rt.ToString(Get(h, h.Entity, "m_MyRank", "m_nameText", "text")), Is.EqualTo("M2"), "SetMyRank: the own row");
        Assert.That(Rt.ToString(Get(h, h.Entity, "m_MyRank", "m_rankText", "text")), Is.EqualTo("2"));
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "m_bottomMeterValue")), Is.Zero, "the last member's value");
        Assert.That(Rt.ToString(Get(h, h.Entity, "m_timer", "m_timerText", "text")), Is.EqualTo("00:00:01"));
    }

    [Test]
    [GameData]
    public void TheToggleCyclesTheSevenModesAndModeSixRanksAscending()
    {
        var e = new Env();
        var c = Dialog(e);
        var h = c.Host;
        string title0 = Rt.ToString(Get(h, h.Entity, "m_titleBar", "m_titleText", "text"));
        Assert.That(title0, Is.Not.Empty);
        e.Records.RecordDamage(99, 1, new[] { new Hit(0, -50) });
        e.Records.RecordDamage(99, 3, new[] { new Hit(0, -10) });
        for (int i = 0; i < 6; i++) c.OnCallback("onTextToggle", Array.Empty<object>());
        Assert.That((c.Mode, Rt.ToBoolean(h.Get(h.Entity, "m_ascendingMeterValue"))), Is.EqualTo((6, true)));
        Assert.That(Rt.ToString(Get(h, h.Entity, "m_titleBar", "m_titleText", "text")), Is.Not.EqualTo(title0));
        c.RebuildRanking();
        Assert.That(c.Ranking.Select(m => m.CharacterId), Is.EqualTo(new long[] { 2, 3, 1 }), "damage taken: the least first");
        c.OnCallback("onTextToggle", Array.Empty<object>());
        Assert.That((c.Mode, Rt.ToBoolean(h.Get(h.Entity, "m_ascendingMeterValue"))), Is.EqualTo((0, false)), "7 wraps to 0");
    }

    [Test]
    public void TheRatesShowTwoDecimalsWithAPercentSign()
    {
        var e = new Env();
        e.Records.StartGroup(1);
        e.Records.RecordDamage(1, 99, new[] { new Hit(0, -1), new Hit(1, -1), new Hit(2, 0) });
        Assert.That(PartyDpsController.MeterText(e.Records, 1, 1, 4), Is.EqualTo("66.67%"));
        Assert.That(PartyDpsController.MeterText(e.Records, 1, 1, 5), Is.EqualTo("50.00%"));
        Assert.That(PartyDpsController.MeterText(e.Records, 1, 9, 0), Is.Empty, "no record");
    }

    [Test]
    [GameData]
    public void ResetCloseNoticeAndTheMemberRemoval()
    {
        var e = new Env(4);
        var c = Dialog(e);
        var h = c.Host;
        e.Records.RecordDamage(1, 99, new[] { new Hit(0, -70) });
        c.RebuildRanking();
        e.Now = 1_000 + 65_000;
        c.OnCallback("onNotice", Array.Empty<object>());
        string notice = e.Chat.Single();
        Assert.That(notice, Does.Contain("M1").And.Contain("M4").And.Contain("70").And.Contain("01:05"), notice);
        Assert.That(PlayerText.IsDpsNotice(notice, c.Model.Tables), Is.EqualTo(notice.Contains("<b>")), "PartyDps notice matches IsDpsNotice (the Chinese text has no bold part)");

        c.OnCallback("onReset", Array.Empty<object>());
        Assert.That((e.Records.GroupStartTick(1), e.Records.GetRecord(1, 1).Amount(BattleRecord.Dealt)), Is.EqualTo((66_000u, 0L)));

        Assert.That(Rt.ToInt32(Get(h, h.Entity, "m_members", "numChildren")), Is.EqualTo(3));
        e.Book.Apply(new PartyLeave(4, false), 1, true);
        c.RemoveMemberIfUnderLimit();
        Assert.That(Rt.ToInt32(Get(h, h.Entity, "m_members", "numChildren")), Is.EqualTo(2), "under ten: the last row goes");

        Assert.That(c.OnCallbackBeforeDialog("OnCloseDialog", Array.Empty<object>()), Is.True);
        Assert.That((c.Closing, e.Records.IsGroupActive(1)), Is.EqualTo((true, false)), "the close stops the group");
    }

    /// <summary>The notice's time is CMsTime(GetServerTime()) (uipartydialog.cpp:1344): the hour in the zone the server
    /// gave, the same on every PC.</summary>
    [Test]
    [GameData]
    [NonParallelizable]   // sets the process-wide CMsTime zone
    public void TheNoticeTimeIsInTheServerZone()
    {
        var zone = Ms2.Net.MsTime.Save();
        try
        {
            var e = new Env();
            var c = Dialog(e);
            string prefix = c.Model.Tables.Common("s_partydps_notice_history_prefix") ?? "";
            Assume.That(prefix, Does.Contain("{0"), "the notice prefix has the hour");
            string mode = c.Model.Tables.Common(BattleRecordManager.ModeKey(c.Mode)) ?? "";
            Ms2.Net.MsTime.SetTimeZone(-32400, 0);   // 13:04:05 UTC is 22:04:05 KST
            Assert.That(c.NoticeText(), Does.StartWith(Ms2.Quest.ClientFormat.Format(prefix, 22, 4, 5, mode)));
            Ms2.Net.MsTime.SetTimeZone(21600, 0);    // and 07:04:05 CST
            Assert.That(c.NoticeText(), Does.StartWith(Ms2.Quest.ClientFormat.Format(prefix, 7, 4, 5, mode)));
        }
        finally { Ms2.Net.MsTime.Restore(zone); }
    }

    [Test]
    [GameData]
    public void TheHudCloseKeepsTheGroupAndAReopenShowsTheTallies()
    {
        var e = new Env();
        var c = Dialog(e);
        e.Records.RecordDamage(1, 99, new[] { new Hit(0, -300) });
        e.Now = 31_000;
        c.CloseKeepingTheGroup();                           // Ctrl+Q or Escape: vfunc_67, no StopGroup
        Assert.That((c.Closing, e.Records.IsGroupActive(1)), Is.EqualTo((true, true)));
        var again = Dialog(e);                              // OnLoadComplete: StartGroupIfInactive keeps the run
        again.RebuildRanking();
        Assert.That((e.Records.GroupStartTick(1), e.Records.GetRecord(1, 1).Amount(BattleRecord.Dealt)), Is.EqualTo((1_000u, 300L)));
        Assert.That(Rt.ToString(Get(again.Host, again.Host.Entity, "m_timer", "m_timerText", "text")), Is.EqualTo("00:00:30"));
    }

    [Test]
    [GameData]
    public void TheRollOverShowsTheTitleBarAndTheTimer()
    {
        var e = new Env();
        var c = Dialog(e);
        var h = c.Host;
        Assert.That(Rt.ToBoolean(Get(h, h.Entity, "m_timer", "visible")), Is.False, "configUI hides the timer");
        double x = Rt.ToNumber(h.Get(h.Entity, "x")) + Rt.ToNumber(Get(h, h.Entity, "m_TopRank", "x")) + 20;
        double y = Rt.ToNumber(h.Get(h.Entity, "y")) + Rt.ToNumber(Get(h, h.Entity, "m_TopRank", "y")) + 10;
        h.Player.MouseMove(x, y);                           // the pointer over the meter: ROLL_OVER, onMouseRollOver
        for (int i = 0; i < 30; i++) h.Player.Tick();
        Assert.That((Rt.ToString(h.Get(h.Entity, "currentLabel")), Rt.ToBoolean(Get(h, h.Entity, "m_timer", "visible"))), Is.EqualTo(("show", true)));
        Assert.That(Rt.ToNumber(Get(h, h.Entity, "m_titleBar", "alpha")), Is.EqualTo(1.0), "the title bar faded in");
        Assert.That(Rt.ToString(Get(h, h.Entity, "m_titleBar", "m_titleText", "text")), Is.Not.Empty);
    }

    /// <summary>The rollOver's gotoAndPlay("show") swaps the frame's children under the pointer; leaving still rolls the
    /// dialog out (the player's rollover stack names it, not the swapped child's parents): onMouseRollOut hides the timer
    /// and plays "hide". GitHub issue #164.</summary>
    [Test]
    [GameData]
    public void LeavingAfterTheRollOverHidesTheTimerAgain()
    {
        var e = new Env();
        var c = Dialog(e);
        var h = c.Host;
        double x = Rt.ToNumber(h.Get(h.Entity, "x")) + Rt.ToNumber(Get(h, h.Entity, "m_TopRank", "x")) + 20;
        double y = Rt.ToNumber(h.Get(h.Entity, "y")) + Rt.ToNumber(Get(h, h.Entity, "m_TopRank", "y")) + 10;
        h.Player.MouseMove(x, y);
        for (int i = 0; i < 30; i++) h.Player.Tick();
        Assert.That(Rt.ToString(h.Get(h.Entity, "currentLabel")), Is.EqualTo("show"));
        h.Player.MouseMove(-500, -500);
        for (int i = 0; i < 30; i++) h.Player.Tick();
        Assert.That((Rt.ToString(h.Get(h.Entity, "currentLabel")), Rt.ToBoolean(Get(h, h.Entity, "m_timer", "visible"))), Is.EqualTo(("hide", false)));
    }

    [Test]
    [GameData]
    public void OutOfAPartyTheMeterCloses()
    {
        var e = new Env(2);
        var c = Dialog(e);
        e.Book.Apply(new PartyLeave(2, false), 1, true);
        c.Update(5_000);
        Assert.That(c.Closing, Is.True);
    }

    /// <summary>
    /// CPartyManager::OnPartyInfo (partymanager.cpp:1106-1139) closes only 0x4e45 (UIPartyDialog), never 0x4e8c
    /// (UIPartyDPSDialog): PartyInfo mode 9 while in a party leaves PartyDps open, preserves its Mode, and trims
    /// excess m_members rows in place.
    /// </summary>
    [Test]
    [GameData]
    public void PartyInfoMode9LeavesPartyDpsOpenPreservesModeAndTrimsRowsInPlace()
    {
        var e = new Env(4);
        var c = Dialog(e);
        var membersClip = c.Host.Child("m_members");
        Assert.That(membersClip, Is.Not.Null);
        Assert.That(Rt.ToInt32(c.Host.Get(membersClip, "numChildren")), Is.EqualTo(3));

        Assert.That(c.OnCallback("onTextToggle", Array.Empty<object>()), Is.True);
        Assert.That(c.Mode, Is.EqualTo(1));

        bool closedFired = false, openedFired = false;
        e.Book.Closed += () => closedFired = true;
        e.Book.Opened += () => openedFired = true;

        var two = new[]
        {
            new PartyInfoMember(false, new PartyUser { CharacterId = 1, Name = "M1", Level = 70, Job = 10 }),
            new PartyInfoMember(false, new PartyUser { CharacterId = 2, Name = "M2", Level = 70, Job = 20 }),
        };
        e.Book.Apply(new PartyInfo(false, 7, 1, two, false, 0), 1, true);

        Assert.That((closedFired, openedFired), Is.EqualTo((true, true)));
        Assert.That((c.Closing, c.IsClosed), Is.EqualTo((false, false)), "PartyInfo mode 9 must leave PartyDps open");
        Assert.That(c.Mode, Is.EqualTo(1));
        c.Update(10_000);
        c.Update(10_100);
        Assert.That(c.Ranking.Count, Is.EqualTo(2));
        Assert.That(Rt.ToInt32(c.Host.Get(membersClip, "numChildren")), Is.EqualTo(1));
        Assert.That(c.Host.RT.Errors, Is.Empty);

        var root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var hudSrc = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.PartyDps.cs"));
        Assert.That(hudSrc, Does.Not.Contain("book.Closed +="), "HudScene.PartyDps must not close on PartyBook.Closed");
        Assert.That(hudSrc, Does.Contain("book.Opened += opened;"), "HudScene.PartyDps must subscribe PartyBook.Opened in WatchPartyDps");
        Assert.That(hudSrc, Does.Contain("book.Opened -= opened;"), "HudScene.PartyDps must unsubscribe PartyBook.Opened in unwatchPartyDps");
    }

    static int OpenedSubscriberCount(PartyBook book)
    {
        var openedField = typeof(PartyBook).GetField("Opened",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.That(openedField, Is.Not.Null);
        return ((Delegate)openedField!.GetValue(book))?.GetInvocationList().Length ?? 0;
    }

    /// <summary>
    /// On field change / logout, HudScene._ExitTree() unloads dialogs without calling Close() or firing Unloaded
    /// (uiservice.cpp:1496; HudScene.cs:244). PartyDpsController must not subscribe directly to PartyBook.Opened,
    /// or LiveSession.Party would retain dead controllers and SWF movies across scene transitions.
    /// </summary>
    [Test]
    [GameData]
    public void FieldChangeWithoutCloseDoesNotLeakPartyOpenedSubscription()
    {
        var e = new Env(members: 4);
        int before = OpenedSubscriberCount(e.Book);

        var c = Dialog(e);
        c.Host.Unload();

        int after = OpenedSubscriberCount(e.Book);
        Assert.That(after, Is.EqualTo(before),
            "PartyDpsController must not retain a PartyBook.Opened subscription after Host.Unload() / scene exit");
    }

    /// <summary>
    /// Across a field change (old HudScene unsubscribes WatchPartyDps and unloads without Close; new HudScene reopens
    /// PartyDps and re-subscribes WatchPartyDps), a subsequent PartyInfo refreshes the reopened PartyDps ranking in place
    /// without invoking the unloaded controller or leaking PartyBook.Opened subscribers.
    /// </summary>
    [Test]
    [GameData]
    public void ReopenedPartyDpsAfterFieldChangeRebuildsRankingOnPartyInfo()
    {
        var e = new Env(members: 4);

        // Scene 1: open dialog and attach WatchPartyDps handler, then leave field without Close()
        var c1 = Dialog(e);
        Action opened1 = () => { if (!c1.IsClosed && !c1.Closing) c1.RebuildRanking(); };
        e.Book.Opened += opened1;
        Assert.That(c1.Ranking.Count, Is.EqualTo(4));

        e.Book.Opened -= opened1;
        c1.Host.Unload();
        Assert.That(OpenedSubscriberCount(e.Book), Is.Zero, "Scene 1 exit must leave zero PartyBook.Opened subscribers");

        // Scene 2: reopen dialog and attach new WatchPartyDps handler
        var c2 = Dialog(e);
        Action opened2 = () => { if (!c2.IsClosed && !c2.Closing) c2.RebuildRanking(); };
        e.Book.Opened += opened2;
        Assert.That(OpenedSubscriberCount(e.Book), Is.EqualTo(1), "Only Scene 2 watcher should subscribe to PartyBook.Opened");
        Assert.That(c2.OnCallback("onTextToggle", Array.Empty<object>()), Is.True);
        Assert.That(c2.Mode, Is.EqualTo(1));

        var two = new[]
        {
            new PartyInfoMember(false, new PartyUser { CharacterId = 1, Name = "M1", Level = 70, Job = 10 }),
            new PartyInfoMember(false, new PartyUser { CharacterId = 2, Name = "M2", Level = 70, Job = 20 }),
        };
        e.Book.Apply(new PartyInfo(false, 7, 1, two, false, 0), 1, true);

        Assert.That((c2.Closing, c2.IsClosed), Is.EqualTo((false, false)));
        Assert.That(c2.Mode, Is.EqualTo(1));
        Assert.That(c2.Ranking.Select(m => m.CharacterId), Is.EqualTo(new long[] { 1, 2 }), "Reopened PartyDps must rebuild ranking on PartyInfo");
        Assert.That(Rt.ToInt32(c2.Host.Get(c2.Host.Child("m_members"), "numChildren")), Is.EqualTo(1));
        Assert.That(c2.OnCallback("onReset", Array.Empty<object>()), Is.True);
        e.Records.RecordDamage(2, 99, new[] { new Hit(0, -500) });
        c2.Update(10_000);
        c2.Update(10_100);
        Assert.That(c2.Ranking.Select(m => m.CharacterId), Is.EqualTo(new long[] { 2, 1 }), "Reopened PartyDps must keep ranking new damage after PartyInfo");
        Assert.That(c2.Host.RT.Errors, Is.Empty);
        Assert.That(c1.Ranking.Count, Is.EqualTo(4), "Unloaded Scene 1 controller must not be invoked after field change");

        e.Book.Opened -= opened2;
        c2.Host.Unload();
        Assert.That(OpenedSubscriberCount(e.Book), Is.Zero);
    }
}
