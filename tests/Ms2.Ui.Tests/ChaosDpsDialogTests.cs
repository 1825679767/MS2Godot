using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The chaos damage meter on its movie (needs MS2_DATA): the party meter's body over the record manager's chaos group, its
/// option flag cleared by the close button and the frame update's three close conditions (uichaosdpsdialog.cpp). No test asserts a
/// language-specific string.</summary>
[DataFixture]
public class ChaosDpsDialogTests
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
        public bool On = true, Feature = true, OptionCleared;
        public readonly PartyBook Book = new();
        public readonly BattleRecordManager Records;
        public readonly List<string> Chat = new();
        public Env(int members = 3)
        {
            Records = new BattleRecordManager { Tick = () => Now, CharacterIdOf = id => id, NpcClassOf = _ => 6, ChaosRoomMeter = () => true };
            Book.BattleRecords = Records;
            var list = Enumerable.Range(1, members).Select(i => new PartyInfoMember(false, new PartyUser { CharacterId = i, Name = "M" + i, Level = (short)(10 + i), Job = 10 * i })).ToArray();
            Book.Apply(new PartyInfo(false, 7, 1, list, false, 0), 1, true);
        }
    }

    static ChaosDpsController Dialog(Env e)
    {
        var c = new ChaosDpsController(e.Book, e.Records)
        {
            SelfCharacterId = () => 2,
            ServerNow = () => new DateTimeOffset(2026, 11, 21, 13, 4, 5, TimeSpan.Zero).ToUnixTimeSeconds(),
            PartyChat = e.Chat.Add,
            MeterOn = () => e.On,
            FeatureEnabled = () => e.Feature,
            ClearMeterOption = () => e.OptionCleared = true,
        };
        Open(c);
        return c;
    }

    [Test]
    [GameData]
    public void TheOpenStartsTheChaosGroupAndRanksByTheChaosGroupsMeter()
    {
        var e = new Env();
        var c = Dialog(e);
        Assert.That((e.Records.IsGroupActive(ChaosDpsController.Group), e.Records.IsGroupActive(PartyDpsController.Group)), Is.EqualTo((true, false)));
        e.Records.StartGroup(PartyDpsController.Group);
        e.Records.RecordDamage(3, 99, new[] { new Hit(0, -3000) });
        e.Records.RecordDamage(2, 99, new[] { new Hit(0, -1234) });
        e.Records.StopGroup(PartyDpsController.Group);
        c.RebuildRanking();
        Assert.That(c.Ranking.Select(m => m.CharacterId), Is.EqualTo(new long[] { 3, 2, 1 }));
        Assert.That(c.TypeName, Is.Not.EqualTo(new PartyDpsController(e.Book, e.Records).TypeName));
    }

    [Test]
    [GameData]
    public void TheModeCyclesSevenAndTheNoticeGoesToThePartyChat()
    {
        var e = new Env();
        var c = Dialog(e);
        for (int i = 1; i <= 7; i++) { c.OnCallback("onTextToggle", Array.Empty<object>()); Assert.That(c.Mode, Is.EqualTo(i % 7)); }
        e.Records.RecordDamage(1, 99, new[] { new Hit(0, -70) });
        c.RebuildRanking();
        c.OnCallback("onNotice", Array.Empty<object>());
        Assert.That(e.Chat.Single(), Does.Contain("M1").And.Contain("70"));
    }

    [Test]
    [GameData]
    public void OnCloseDialogClearsTheOptionStopsTheChaosGroupAndCloses()
    {
        var e = new Env();
        var c = Dialog(e);
        e.Records.StartGroup(PartyDpsController.Group);
        Assert.That(c.OnCallbackBeforeDialog("OnCloseDialog", Array.Empty<object>()), Is.True);
        Assert.That((e.OptionCleared, e.Records.IsGroupActive(ChaosDpsController.Group), e.Records.IsGroupActive(PartyDpsController.Group), c.Closing),
            Is.EqualTo((true, false, true, true)));
    }

    [Test]
    [GameData]
    public void EscapeClosesWithoutClearingTheOptionOrStoppingTheGroup()
    {
        var e = new Env();
        var c = Dialog(e);
        c.EscapeClose();
        Assert.That((c.Closing, e.OptionCleared, e.Records.IsGroupActive(ChaosDpsController.Group)), Is.EqualTo((true, false, true)));
    }

    [TestCase(false, true, true)]
    [TestCase(true, false, true)]
    [TestCase(true, true, false)]
    [GameData]
    public void TheFrameUpdateClosesWhenTheMeterIsOffTheFeatureIsOffOrOutOfAParty(bool on, bool feature, bool inParty)
    {
        var e = new Env { On = on, Feature = feature };
        var c = Dialog(e);
        if (!inParty) e.Book.Apply(new PartyLeave(1, true), 1, true);
        c.Update(10_000);
        Assert.That(c.Closing, Is.True);
    }

    [Test]
    [GameData]
    public void TheFrameUpdateKeepsAnOpenMeterOpenAndRefreshesEveryHundredMilliseconds()
    {
        var e = new Env();
        var c = Dialog(e);
        c.Update(10_000);
        e.Records.RecordDamage(3, 99, new[] { new Hit(0, -500) });
        c.Update(10_050);
        Assert.That(c.Ranking.Select(m => m.CharacterId).First(), Is.Not.EqualTo(3), "under 100 ms: the ranking is not rebuilt");
        c.Update(10_100);
        Assert.That((c.Closing, c.Ranking.First().CharacterId), Is.EqualTo((false, 3L)));
    }

    /// <summary>
    /// PartyInfo mode 9 (CPartyManager::OnPartyInfo, partymanager.cpp:1106-1139) closes only 0x4e45 (UIPartyDialog),
    /// never 0x4f23 (UIChaosDPSDialog): an open ChaosDps stays open across PartyInfo (Closed -> Opened -> ChaosMeterAsked),
    /// keeps the player's selected Mode, and refreshes/trims excess m_members rows in place.
    /// </summary>
    [Test]
    [GameData]
    public void PartyInfoMode9KeepsChaosDpsOpenPreservesModeAndTrimsRowsInPlace()
    {
        var e = new Env(members: 4);
        var c = Dialog(e);
        var membersClip = c.Host.Child("m_members");
        Assert.That(membersClip, Is.Not.Null);
        Assert.That((int)Rt.ToNumber(c.Host.Get(membersClip, "numChildren")), Is.EqualTo(3), "4 members -> 1 top + 3 m_members");

        // Switch mode via onTextToggle twice (Mode 0 -> 2)
        Assert.That(c.OnCallback("onTextToggle", Array.Empty<object>()), Is.True);
        Assert.That(c.OnCallback("onTextToggle", Array.Empty<object>()), Is.True);
        Assert.That(c.Mode, Is.EqualTo(2));

        bool closedFired = false, openedFired = false, chaosAsked = false;
        e.Book.Closed += () => closedFired = true;
        e.Book.Opened += () => openedFired = true;
        e.Book.ChaosMeterAsked += () => chaosAsked = true;

        // GameToGame PartyInfo (mode 9) while already in a party fires Closed -> Opened -> ChaosMeterAsked
        var two = new[]
        {
            new PartyInfoMember(false, new PartyUser { CharacterId = 1, Name = "M1", Level = 70, Job = 10 }),
            new PartyInfoMember(false, new PartyUser { CharacterId = 2, Name = "M2", Level = 70, Job = 20 }),
        };
        e.Book.Apply(new PartyInfo(false, 7, 1, two, false, 0), 1, true);

        Assert.That((closedFired, openedFired, chaosAsked), Is.EqualTo((true, true, true)));
        Assert.That((c.Closing, c.IsClosed), Is.EqualTo((false, false)), "PartyInfo mode 9 must not close ChaosDps");
        Assert.That(c.Mode, Is.EqualTo(2), "ChaosDps must preserve selected Mode across PartyInfo mode 9");
        c.Update(10_000);
        c.Update(10_100);
        Assert.That(c.Ranking.Count, Is.EqualTo(2), "RebuildRanking refreshes ranking in place");
        Assert.That((int)Rt.ToNumber(c.Host.Get(membersClip, "numChildren")), Is.EqualTo(1), "2 members -> 1 top + 1 m_members");
        Assert.That(c.Host.RT.Errors, Is.Empty);

        // HudScene.ChaosDps must wire PartyBook.Opened in WatchChaosDps (unsubscribed in unwatchChaosDps) and never hook Closed
        var root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var hudSrc = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.ChaosDps.cs"));
        Assert.That(hudSrc, Does.Not.Contain("book.Closed +="), "HudScene.ChaosDps must not close on PartyBook.Closed");
        Assert.That(hudSrc, Does.Contain("book.Opened += opened;"), "HudScene.ChaosDps must subscribe PartyBook.Opened in WatchChaosDps");
        Assert.That(hudSrc, Does.Contain("book.Opened -= opened;"), "HudScene.ChaosDps must unsubscribe PartyBook.Opened in unwatchChaosDps");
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
    /// (uiservice.cpp:1496; HudScene.cs:244). ChaosDpsController must not subscribe directly to PartyBook.Opened,
    /// or LiveSession.Party would retain dead controllers and SWF movies across scene transitions.
    /// </summary>
    [Test]
    [GameData]
    public void FieldChangeWithoutCloseDoesNotLeakPartyOpenedSubscription()
    {
        var e = new Env(members: 4);
        int before = OpenedSubscriberCount(e.Book);

        var c = Dialog(e);
        // Simulate HudScene._ExitTree() on field change / dungeon warp / logout:
        // HudScene does not call c.Close(); MovieDialog._ExitTree() does not fire Unloaded;
        // even explicit Host.Unload() fires no Unloaded (HudScene.cs:244).
        c.Host.Unload();

        int after = OpenedSubscriberCount(e.Book);
        Assert.That(after, Is.EqualTo(before),
            "PartyDpsController/ChaosDpsController must not retain a PartyBook.Opened subscription after Host.Unload() / scene exit");
    }

    /// <summary>
    /// A party info with the dialog kept open (a field change into a chaos raid keeps the scene's dialog) empties and stops the
    /// chaos group (OnPartyInfo -> ClearParty -> ClearPartyGroups, partymanager.cpp:430, 1106). The client builds the dialog anew at
    /// the field entry and its OnLoadComplete restarts the group (uichaosdpsdialog.cpp:212-218); the kept dialog runs
    /// RestartAtFieldEntry, so damage after the entry counts without the reset button.
    /// </summary>
    [Test]
    [GameData]
    public void APartyInfoWithTheDialogOpenStopsTheGroupAndTheFieldEntryStartsItAgain()
    {
        var e = new Env(members: 3);
        var c = Dialog(e);
        Assert.That(e.Records.IsGroupActive(ChaosDpsController.Group), Is.True, "the open starts the group");

        var same = Enumerable.Range(1, 3).Select(i => new PartyInfoMember(false, new PartyUser { CharacterId = i, Name = "M" + i, Level = (short)(10 + i), Job = 10 * i })).ToArray();
        e.Book.Apply(new PartyInfo(false, 7, 1, same, false, 0), 1, true);
        Assert.That(e.Records.IsGroupActive(ChaosDpsController.Group), Is.False, "ClearPartyGroups stopped the chaos group");

        e.Now = 5_000;
        c.RestartAtFieldEntry();
        Assert.That((e.Records.IsGroupActive(ChaosDpsController.Group), e.Records.GroupStartTick(ChaosDpsController.Group)), Is.EqualTo((true, 5_000u)));
        e.Records.RecordDamage(2, 99, new[] { new Hit(0, -1234) });
        c.RebuildRanking();
        Assert.That(e.Records.GetRecord(ChaosDpsController.Group, 2).Amount(BattleRecord.Dealt), Is.EqualTo(1234L));
        Assert.That(c.Ranking[0].CharacterId, Is.EqualTo(2L), "the damage dealer leads the ranking");

        e.Now = 9_000;
        c.RestartAtFieldEntry();
        Assert.That(e.Records.GroupStartTick(ChaosDpsController.Group), Is.EqualTo(5_000u), "a running group keeps its start and tallies (StartGroupIfInactive)");
    }

    /// <summary>
    /// Across a field change (old HudScene unsubscribes WatchChaosDps and unloads without Close; new HudScene reopens
    /// ChaosDps and re-subscribes WatchChaosDps), a subsequent PartyInfo refreshes the reopened ChaosDps ranking in place
    /// without invoking the unloaded controller or leaking PartyBook.Opened subscribers.
    /// </summary>
    [Test]
    [GameData]
    public void ReopenedChaosDpsAfterFieldChangeRebuildsRankingOnPartyInfo()
    {
        var e = new Env(members: 4);

        // Scene 1: open dialog and attach WatchChaosDps handler, then leave field without Close()
        var c1 = Dialog(e);
        Action opened1 = () => { if (!c1.IsClosed && !c1.Closing) c1.RebuildRanking(); };
        e.Book.Opened += opened1;
        Assert.That(c1.Ranking.Count, Is.EqualTo(4));

        e.Book.Opened -= opened1;
        c1.Host.Unload();
        Assert.That(OpenedSubscriberCount(e.Book), Is.Zero, "Scene 1 exit must leave zero PartyBook.Opened subscribers");

        // Scene 2: reopen dialog and attach new WatchChaosDps handler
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
        Assert.That(c2.Ranking.Select(m => m.CharacterId), Is.EqualTo(new long[] { 1, 2 }), "Reopened ChaosDps must rebuild ranking on PartyInfo");
        Assert.That((int)Rt.ToNumber(c2.Host.Get(c2.Host.Child("m_members"), "numChildren")), Is.EqualTo(1));
        Assert.That(c2.OnCallback("onReset", Array.Empty<object>()), Is.True);
        e.Records.RecordDamage(2, 99, new[] { new Hit(0, -500) });
        c2.Update(10_000);
        c2.Update(10_100);
        Assert.That(c2.Ranking.Select(m => m.CharacterId), Is.EqualTo(new long[] { 2, 1 }), "Reopened ChaosDps must keep ranking new damage after PartyInfo");
        Assert.That(c2.Host.RT.Errors, Is.Empty);
        Assert.That(c1.Ranking.Count, Is.EqualTo(4), "Unloaded Scene 1 controller must not be invoked after field change");

        e.Book.Opened -= opened2;
        c2.Host.Unload();
        Assert.That(OpenedSubscriberCount(e.Book), Is.Zero);
    }
}
