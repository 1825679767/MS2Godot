using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The tracking check box of a quest log row (QuestListRenderer.onRegister, uiquestdialog movie): it asks the tracker
/// dialog's CanAdd (uiquestdialog.cpp:406, UIQuestGuideDialog 0x4e43), and only when that answers true does it keep the
/// tick and call onRegister (the tracking packet, questmanager_1.cpp). An unanswered CanAdd used to read as "full": the
/// box cleared at once, the limit message was asked for and the packet was never sent (GitHub issue 127).
/// </summary>
[DataFixture]
public class QuestDialogTrackBoxTests
{
    sealed class State : IQuestState
    {
        public readonly SortedDictionary<int, QuestRecord> ById = new();
        public IReadOnlyList<QuestRecord> Records => ById.Values.ToList();
        public QuestRecord Get(int questId) => ById.TryGetValue(questId, out var q) ? q : null;
        public bool CanStart(int questId) => false;
        public int PlayerLevel { get; set; } = 10;
        public long CharacterId => 7;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
        public void Add(int id, int tracking = 0) => ById[id] = new QuestRecord(id, 1, id, 0, tracking, false, false, new long[] { 0 });
    }

    sealed class Folder : ICharacterFolder
    {
        public string Read(string file) => null;
        public void Write(string file, string text) { }
    }

    // one quest of each kind of the journal's tabs: 0 epic, 1 sub, 2 event, 6 guild, 8 field, 9 alliance
    static readonly int[] Kinds = { 0, 1, 2, 6, 8, 9 };
    static int IdOf(int kind) => 100 + kind;

    static QuestTable Table()
    {
        var t = new QuestTable("KR", _ => true);
        string Q(int kind) =>
            $@"<quest id=""{IdOf(kind)}""><basic chapterID=""{10 + kind}"" questType=""{kind}"" standardLevel=""1"" /><require quest="""" /><start npc=""0"" /></quest>";
        t.AddQuests(XDocument.Parse("<ms2>" + string.Concat(Kinds.Select(Q)) + "</ms2>"));
        t.BuildIndexes();
        t.AddChapters(XDocument.Parse("<ms2>" + string.Concat(Kinds.Select(k => $@"<chapter id=""{10 + k}"" name=""Ch{k}"" />")) + "</ms2>"));
        return t;
    }

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static UiHost Open(UiController c, UiModel model = null)
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        var (rt, p) = src.Open(c.Movie, r => { r.Budget = 20_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, model ?? new UiModel(tables)) { Folder = new Folder(), ClientStageW = 1920, ClientStageH = 1080 };
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return h;
    }

    /// <summary>The journal over the tab and the tracker over the same records, with the CanAdd wiring HudScene makes.</summary>
    static (QuestDialogController Log, QuestGuideController Guide, UiHost LogHost, State State, List<(int Id, bool On)> Sent, List<int> Notices) Setup(
        int tab, int tracked = 0, int maxCount = 40, bool guideOpen = true)
    {
        var state = new State();
        foreach (int k in Kinds) state.Add(IdOf(k));
        for (int i = 0; i < tracked; i++) state.Add(500 + i, 1);
        var table = Table();
        var sent = new List<(int, bool)>();
        var notices = new List<int>();
        var guide = new QuestGuideController { Table = table, State = state, FieldId = 50, MaxCount = maxCount, Notice = notices.Add };
        if (guideOpen) HudTests.Load(guide, HudTests.Model());
        var log = new QuestDialogController { Log = new QuestLog(table, state), OpenTab = tab, OpenSubTab = 1, Notice = notices.Add };
        if (guideOpen) log.Guide = () => guide;
        // HudScene.RequestQuestTracking: the packet only when the state changes (QuestTrackingAsk), the server's echo sets it
        log.RegisterQuest += (id, on) =>
        {
            if (!QuestTrackingAsk.Sends(table, state, id, on)) return;
            sent.Add((id, on));
            state.Add(id, on ? 1 : 0);
        };
        var h = Open(log);
        return (log, guide, h, state, sent, notices);
    }

    /// <summary>The row of the quest in the list: the display object holding the m_checkBox of that data id.</summary>
    static AsContainer Row(UiHost h, int id)
    {
        AsContainer found = null;
        void Walk(AsContainer node)
        {
            foreach (var k in node.Children.OfType<AsContainer>())
            {
                if (found != null) return;
                if (k.Children.OfType<AsDisplayObject>().Any(c => c.InstanceName == "m_checkBox")
                    && h.Get(k, "data") is { } d && Rt.ToNumber(h.Get(d, "id")) == id) { found = k; return; }
                Walk(k);
            }
        }
        Walk((AsContainer)h.Player.Root);
        return found;
    }

    static object Box(UiHost h, AsContainer row) => h.Child("m_checkBox", row);
    static bool Ticked(UiHost h, AsContainer row) => Rt.ToBoolean(h.Get(Box(h, row), "selected"));

    /// <summary>A user tick: the box flips and raises select (the CLIK selected setter), which the row's onRegister handles.</summary>
    static void Toggle(UiHost h, AsContainer row)
    {
        var box = Box(h, row);
        h.Set(box, "selected", !Rt.ToBoolean(h.Get(box, "selected")));
        for (int i = 0; i < 3; i++) h.Player.Tick();
    }

    /// <summary>OnPacketParty (uiquestdialog.cpp:1856-1875): a match search that starts or ends (mode 0x1e) fills the shown quest's pane again,
    /// so its party search button turns over; no other mode does, and a log with no quest shown or a closed one does nothing.</summary>
    [Test]
    [GameData]
    public void ASearchThatStartsOrEndsShowsTheQuestAgain()
    {
        var (log, _, h, _, _, _) = Setup(0);
        bool searching = false;
        var asked = new List<string>();
        log.Detail.Buttons = (d, _) => { asked.Add($"{d.Id} {(searching ? "partyFindCancel" : "partyFind")}"); return new[] { searching ? "partyFindCancel" : "partyFind" }; };
        var listeners = new QuestEventListeners { QuestLog = () => log };
        listeners.Party(0x1e);
        Assert.That(asked, Is.Empty, "no quest is shown yet");

        h.Player.Call(Row(h, IdOf(0)), "dispatchEvent", new object[] { h.RT.GetClass("flash.events.MouseEvent").Construct("click", true, false) });
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(Rt.ToInt32(h.Invoke("getSelectedID")), Is.EqualTo(IdOf(0)), "the click selects the row");
        asked.Clear();
        searching = true;
        listeners.Party(0x1e);
        Assert.That(asked, Is.EqualTo(new[] { $"{IdOf(0)} partyFindCancel" }));
        foreach (int mode in new[] { 0, 1, 2, 3, 7, 8, 9, 0x1d, 0x1f }) listeners.Party(mode);
        Assert.That(asked, Has.Count.EqualTo(1), "the other party modes leave the pane");
        log.CloseAtOnce();
        listeners.Party(0x1e);
        Assert.That(asked, Has.Count.EqualTo(1), "a closed log hears nothing");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>SelectChapter (uiquestdialog.cpp:1895-1907): the open sound for a chapter that opens, the close sound for one that closes,
    /// none on a tab without chapters.</summary>
    [Test]
    [GameData]
    public void AChapterPlaysItsOpenAndCloseSounds()
    {
        var (log, _, h, _, _, _) = Setup(0);
        var sounds = new List<string>();
        log.PlaySound = sounds.Add;
        bool open = log.Log.IsChapterOpen(10);
        log.OnCallback("onSelectChapter", new object[] { 10.0 });
        log.OnCallback("onSelectChapter", new object[] { 10.0 });
        string first = open ? "QuestChapter_Close" : "QuestChapter_Open", second = open ? "QuestChapter_Open" : "QuestChapter_Close";
        Assert.That(sounds, Is.EqualTo(new[] { first, second }));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>CloseQuestDialogs (questmanager_2.cpp:2270-2281): the open quest log and the open world map close and the talk popup's
    /// opened quests go; closed ones stay as they are.</summary>
    [Test]
    [GameData]
    public void AReloadedBookClosesTheOpenQuestWindows()
    {
        var (log, _, h, _, _, _) = Setup(0);
        var (map, _, mapHost, _, _, _) = Setup(1);      // any window: the listener only closes it
        (bool, bool) Closed()                           // the close tween runs first
        {
            for (int i = 0; i < 120; i++) { h.Player.Tick(); mapHost.Player.Tick(); }
            return (log.IsClosed, map.IsClosed);
        }
        int cleared = 0;
        var book = new Ms2.Net.Packets.QuestBook();
        var listeners = new QuestEventListeners { QuestLog = () => log, WorldMap = () => map, ClearOpenedTalks = () => cleared++ };
        book.Reloaded += listeners.Reloaded;
        book.Apply(new Ms2.Net.Packets.QuestMessage.DropType10());
        Assert.That((Closed(), cleared), Is.EqualTo(((false, false), 0)));
        book.Apply(new Ms2.Net.Packets.QuestMessage.Load(new List<Ms2.Net.Packets.QuestRecord>()));
        Assert.That((Closed(), cleared), Is.EqualTo(((true, true), 1)));
        new QuestEventListeners().Reloaded();      // neither window made yet
    }

    /// <summary>The settings pane shows the character's stored display flags (initializeSetting, uiquestdialog.cpp:335-337) and
    /// its OK writes them back to the same options and tells the host (onOkSetting :443-461).</summary>
    [Test]
    [GameData]
    public void TheDisplaySettingsAreTheCharactersOptions()
    {
        var etc = new Ms2.Formats.Options.GameOption.Etc { DisplayWorldQuestV2 = false };
        var table = Table();
        int changed = 0;
        var log = new QuestDialogController { Log = new QuestLog(table, new State()), Options = () => etc };
        log.SettingsChanged += () => changed++;
        var h = Open(log);
        object Pane(string key) => h.Child(key, h.Child("m_setting"));
        bool Shown(string key) => Rt.ToBoolean(h.Get(Pane(key), "selected"));
        Assert.That((Shown("epic"), Shown("world"), Shown("repeat")), Is.EqualTo((true, false, true)));

        foreach (var key in new[] { "epic", "world", "repeat" }) h.Set(Pane(key), "selected", !Shown(key));
        Assert.That((Shown("epic"), Shown("world"), Shown("repeat")), Is.EqualTo((false, true, false)));
        h.Player.Call(Pane("ok"), "dispatchEvent", new object[] { h.RT.GetClass("flash.events.MouseEvent").Construct("click", false, false) });
        Assert.That((etc.DisplayEpicQuest, etc.DisplayWorldQuestV2, etc.DisplayRepeatQuest), Is.EqualTo((false, true, false)));
        Assert.That(changed, Is.EqualTo(1));

        // a settings import with the log open: the boxes show the imported options, and nothing is sent back
        etc = new Ms2.Formats.Options.GameOption.Etc { DisplayRepeatQuest = false };
        log.ReloadAfterImport();
        Assert.That((Shown("epic"), Shown("world"), Shown("repeat")), Is.EqualTo((true, true, false)));
        Assert.That(changed, Is.EqualTo(1));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void EveryQuestKindOfTheJournalTabsKeepsATickAndSendsTheTrackingPacket()
    {
        // tab 0 epic, 1 sub / event / guild, 2 world (questType 1), 3 alliance (field quests are forced: ticked and disabled, see ForcedFieldQuestRowIsTickedAndDisabled)
        foreach (var (tab, kinds) in new[] { (0, new[] { 0 }), (1, new[] { 2, 6 }), (2, new[] { 1 }), (3, new[] { 9 }) })
            foreach (int kind in kinds)
            {
                var (log, guide, h, state, sent, notices) = Setup(tab);
                var row = Row(h, IdOf(kind));
                Assert.That(row, Is.Not.Null, $"tab {tab}: the row of the type {kind} quest is listed");
                Assert.That(Ticked(h, row), Is.False);
                Toggle(h, row);
                Assert.That(Ticked(h, row), Is.True, $"tab {tab} type {kind}: the tick stays");
                Assert.That(sent, Is.EqualTo(new[] { (IdOf(kind), true) }), $"tab {tab} type {kind}: the tracking packet");
                Assert.That(notices, Is.Empty);
                Toggle(h, row);
                Assert.That(Ticked(h, row), Is.False, $"tab {tab} type {kind}: untick");
                Assert.That(sent[^1], Is.EqualTo((IdOf(kind), false)), $"tab {tab} type {kind}: the untrack packet");
                Assert.That(h.RT.Errors, Is.Empty);
            }
    }

    [Test]
    [GameData]
    public void AFullTrackerRefusesTheTickWithTheLimitNotice()
    {
        // the tracker lists non-forced quests up to its limit (canAdd): one slot, taken
        var (log, guide, h, state, sent, notices) = Setup(0, tracked: 1, maxCount: 1);
        var row = Row(h, IdOf(0));
        Assert.That(row, Is.Not.Null);
        Toggle(h, row);
        Assert.That(Ticked(h, row), Is.False, "full: the box clears");
        Assert.That(sent, Is.Empty, "full: no packet");
        Assert.That(notices, Is.EqualTo(new[] { 0x5f1 }), "full: the limit notice");
    }

    [Test]
    [GameData]
    public void WithoutTheTrackerDialogTheCallIsNotHandled()
    {
        // pGuide == 0: the client returns 0 for CanAdd, nothing is answered; the movie reads that as full and calls
        // ShowLimitMessage, which the log shows itself (uiquestdialog.cpp:414)
        var (log, _, h, _, sent, notices) = Setup(0, guideOpen: false);
        Assert.That(log.Guide(), Is.Null);
        Assert.That(log.OnCallback("CanAdd", Array.Empty<object>()), Is.False);
        notices.Clear();
        var row = Row(h, IdOf(0));
        Assert.That(row, Is.Not.Null);
        Toggle(h, row);
        Assert.That(Ticked(h, row), Is.False, "no tracker: the box clears");
        Assert.That(sent, Is.Empty, "no tracker: no packet");
        Assert.That(notices, Is.EqualTo(new[] { 0x5f1 }), "no tracker: the limit notice from the log");
    }

    [Test]
    [GameData]
    public void ForcedFieldQuestRowIsTickedAndDisabled()
    {
        // kind 8 (field) quests are forced (QuestTable.ForceRegist): the row is ticked and disabled, a toggle sends nothing
        var (_, _, h, _, sent, notices) = Setup(3);
        var row = Row(h, IdOf(8));
        Assert.That(row, Is.Not.Null, "the field quest row is listed");
        Assert.That(Ticked(h, row), Is.True, "forced: ticked");
        Assert.That(Rt.ToBoolean(h.Get(Box(h, row), "enabled")), Is.False, "forced: disabled");
        Toggle(h, row);
        Assert.That(sent, Is.Empty, "forced: no tracking packet");
    }
}
