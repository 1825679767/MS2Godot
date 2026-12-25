using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UILevelUpGuideDialog (UI id 0x4efa, uilevelupguidedialog.cpp): whole-list sweep of every guide entry state on
/// m_guideBar (guideType 1) and m_eventDialog (guideType 2), reward bindings across job groups, start anchor, progress
/// fill, current level marker, skipped lower step claiming, live quest updates and live level changes.
/// </summary>
[DataFixture]
public class LevelUpGuideTests
{
    static readonly PerDataSet<PackSet> packsBySet = new();
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static readonly PerDataSet<QuestTable> questsBySet = new();
    static readonly PerDataSet<SortedDictionary<int, LevelUpGuideController.Contents>> contentsBySet = new();

    static void EnsureData()
    {
        if (packsBySet.Value != null) return;
        var packs = TestData.Packs(DataSets.Dir());
        var locale = LobbyFeatures.LocaleOf(packs);
        var langs = new GameStrings(packs, "en").Languages;
        packsBySet.Value = packs;
        srcBySet.Value = TestData.Movies(packs);
        tablesBySet.Value = GameTables.Shared(packs, "en");
        questsBySet.Value = QuestTable.LoadEnabled(packs, langs, locale, LobbyFeatures.Enabled(packs), null, out _);
        var doc = GameStrings.Parse(packs.Read("Xml", "table/recommendcontents.xml"));
        contentsBySet.Value = LevelUpGuideController.LoadContents(doc, e => FeatureElements.IsAvailable(packs, e));
    }

    static UiModel Model(int level, int jobGroup = 30)
    {
        EnsureData();
        var m = new UiModel(tablesBySet.Value) { HasLocalPlayer = true };
        UiFixture.Apply(m);
        m.Player.Level = level;
        m.Player.JobGroup = jobGroup;
        return m;
    }

    sealed class State : IQuestState
    {
        readonly Dictionary<int, QuestRecord> map = new();
        public State(params QuestRecord[] records) { foreach (var r in records) map[r.Id] = r; }
        public void Set(QuestRecord r) => map[r.Id] = r;
        public IReadOnlyList<QuestRecord> Records => map.Values.ToList();
        public QuestRecord Get(int questId) => map.TryGetValue(questId, out var r) ? r : null;
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 0;
        public long CharacterId => 0;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    static QuestRecord ActiveIncomplete(int id) => new(id, 1, 0, 0, 0, false, false);
    static QuestRecord ActiveComplete(int id) => new(id, 1, 0, 0, 0, true, false);
    static QuestRecord RewardedClean(int id) => new(id, 2, 0, 0, 0, false, false);
    static QuestRecord RewardedWithCompleteFlag(int id) => new(id, 2, 0, 0, 0, true, false);
    static QuestRecord ExpiredComplete(int id) => new(id, 1, 0, 0, 0, true, true);

    static (UiHost Host, LevelUpGuideController Ctrl, UiModel Model, Player Player) Open(
        int level, IQuestState state, QuestTable table = null, int jobGroup = 30)
    {
        var model = Model(level, jobGroup);
        var ctrl = new LevelUpGuideController
        {
            Table = table ?? questsBySet.Value,
            State = state,
            Rows = contentsBySet.Value,
        };
        var (rt, player) = srcBySet.Value.Open(ctrl.Movie, x => x.Budget = 50_000_000);
        player.StageW = 1280;
        player.StageH = 720;
        var host = new UiHost(player, ctrl, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) player.Tick();
        return (host, ctrl, model, player);
    }

    static object GuideEntity(UiHost host, object bar, int questId)
    {
        if (host.Get(bar, "m_container") is not AsArray arr) return null;
        for (int i = 0; i < arr.Length; i++)
            if (Rt.ToUint32(host.Get(arr.Items[i], "id")) == (uint)questId) return arr.Items[i];
        return null;
    }

    static (int Frame, string Label, bool ReceiveVisible, bool PointVisible, double GaugeWidth, bool LevelSelected, string LevelLabel)
        ReadEntity(UiHost host, object e)
    {
        var receive = host.Get(e, "m_receive");
        var point = host.Get(e, "m_point");
        var gauge = host.Get(e, "m_gauge");
        var levelBtn = host.Get(e, "m_level");
        return (
            Rt.ToInt32(host.Get(e, "currentFrame")),
            Rt.ToString(host.Get(e, "currentLabel")),
            receive != null && Rt.ToBoolean(host.Get(receive, "visible")),
            point != null && Rt.ToBoolean(host.Get(point, "visible")),
            gauge != null ? Rt.ToNumber(host.Get(gauge, "width")) : -1,
            levelBtn != null && Rt.ToBoolean(host.Get(levelBtn, "selected")),
            levelBtn != null ? Rt.ToString(host.Get(levelBtn, "label")) : ""
        );
    }

    const double StepWidth = 144;       // from one step of the bar to the next

    /// <summary>
    /// Every guideType 1 step: 23 steps starting at Lv. 10 on KMS and GMS2 data; the Chinese data has the CN-only Lv. 5 quest 70000015 before them;
    /// valid reward bindings for every job group, all five quest record states (including rewarded with Complete=true),
    /// fixed Level 1 start anchor, and marker/gauge/scroll/selection at Lv. 1, exact step, between steps, and past max.
    /// </summary>
    [Test]
    [GameData]
    public void WholeListSweepGuideBarStatesLevelsAndRewards()
    {
        EnsureData();
        var table = questsBySet.Value;
        var guide = table.CollectType3QuestsByGuideType(1)
            .OrderBy(q => q.Conditions.Count != 1 ? 1 : 0)
            .ThenBy(q => q.Conditions.Count == 1 ? q.Conditions[0].Target.FirstValue : 0)
            .ToList();
        bool cn = tablesBySet.Value.Locale == "CN";
        int lv10 = cn ? 1 : 0;       // the place of the Lv. 10 step
        Assert.That(guide.Count, Is.EqualTo(23 + lv10));
        Assert.That(guide.FindIndex(q => q.Id == 70000015), Is.EqualTo(cn ? 0 : -1), "the CN-only Lv. 5 quest");
        var levels = guide.Select(q => (int)q.Conditions[0].Target.FirstValue).ToList();
        Assert.That(levels.Take(lv10 + 1), Is.EqualTo(cn ? new[] { 5, 10 } : new[] { 10 }));
        int beforeFirst = levels[0] - 1;
        Assert.That(levels, Is.Ordered.Ascending);
        int maxStep = levels[^1];

        // Every playable job group resolves a real reward item for every guide step
        int[] jobGroups = { 1, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 };
        foreach (int jg in jobGroups)
            foreach (var q in guide)
            {
                bool found = q.Complete.ChoiceRewards.Any(r =>
                    r.ItemId != 0 && tablesBySet.Value.Items.Get(r.ItemId) is { } item && item.IsJobRecommended(jg));
                Assert.That(found, Is.True, $"quest {q.Id} missing reward for job group {jg}");
            }

        // Verify all five record states on the five steps from Lv. 10 at Lv. 22:
        // [0] Lv.10 active complete -> active (frame 10)
        // [1] Lv.15 rewarded (Complete=false) -> inactive (frame 15)
        // [2] Lv.20 rewarded (Complete=true) -> inactive (frame 15, CQuest::IsComplete requires state 1)
        // [3] Lv.25 active incomplete -> lock (frame 1)
        // [4] Lv.30 untaken (null) -> lock (frame 1)
        var state = new State(
            ActiveComplete(guide[lv10].Id),
            RewardedClean(guide[lv10 + 1].Id),
            RewardedWithCompleteFlag(guide[lv10 + 2].Id),
            ActiveIncomplete(guide[lv10 + 3].Id));

        var (host, ctrl, model, _) = Open(22, state);
        var bar = host.Child("m_guideBar");
        var start = host.Get(bar, "m_starting");
        var startBtn = host.Get(start, "levelBtn");
        var pc = host.Get(bar, "m_pc");

        // Start anchor stays fixed at Level 1 (MCLevelupRewardStart_5, client never calls setStarting)
        Assert.That(Rt.ToInt32(host.Get(start, "level")), Is.EqualTo(1));
        Assert.That(Rt.ToString(host.Get(startBtn, "label")), Is.EqualTo("$s_levelup_guide_1lv"));

        // Every step has a bound reward slot and proper levelStr formatting
        Assert.That(model.ItemSlots.Count, Is.EqualTo(guide.Count));
        for (int i = 0; i < guide.Count; i++)
        {
            var e = GuideEntity(host, bar, guide[i].Id);
            Assert.That(e, Is.Not.Null, $"missing entity for quest {guide[i].Id}");
            var r = ReadEntity(host, e);
            string expectedLabel = ClientFormat.Format(
                tablesBySet.Value.Common(levels[i] == maxStep ? "s_recommend_contents_max_level" : "s_recommend_contents_level"),
                (ushort)levels[i]);
            Assert.That(r.LevelLabel, Is.EqualTo(expectedLabel), $"quest {guide[i].Id}");
        }

        // State checks on the five distinct record shapes
        var s0 = ReadEntity(host, GuideEntity(host, bar, guide[lv10].Id));
        var s1 = ReadEntity(host, GuideEntity(host, bar, guide[lv10 + 1].Id));
        var s2 = ReadEntity(host, GuideEntity(host, bar, guide[lv10 + 2].Id));
        var s3 = ReadEntity(host, GuideEntity(host, bar, guide[lv10 + 3].Id));
        var s4 = ReadEntity(host, GuideEntity(host, bar, guide[lv10 + 4].Id));
        Assert.That((s0.Frame, s0.Label, s0.ReceiveVisible), Is.EqualTo((10, "active", true)), "Lv.10 active complete -> active");
        Assert.That((s1.Frame, s1.Label, s1.ReceiveVisible), Is.EqualTo((15, "inactive", false)), "Lv.15 rewarded -> inactive");
        Assert.That((s2.Frame, s2.Label, s2.ReceiveVisible), Is.EqualTo((15, "inactive", false)), "Lv.20 rewarded with Complete=true -> inactive");
        Assert.That((s3.Frame, s3.Label, s3.ReceiveVisible), Is.EqualTo((5, "lock", false)), "Lv.25 active incomplete -> lock");
        Assert.That((s4.Frame, s4.Label, s4.ReceiveVisible), Is.EqualTo((5, "lock", false)), "Lv.30 untaken -> lock");

        // At Lv. 22: reached steps Lv.10/15/20 have full gauge (129) and orange dot; Lv.25 has partial gauge; Lv.30 has 0
        Assert.That((s0.PointVisible, s0.GaugeWidth), Is.EqualTo((true, 129.0)));
        Assert.That((s1.PointVisible, s1.GaugeWidth), Is.EqualTo((true, 129.0)));
        Assert.That((s2.PointVisible, s2.GaugeWidth, s2.LevelSelected), Is.EqualTo((true, 129.0, true)));
        Assert.That(s3.PointVisible, Is.False);
        Assert.That(s3.GaugeWidth, Is.GreaterThan(0).And.LessThan(129.0));
        Assert.That((s4.PointVisible, s4.GaugeWidth), Is.EqualTo((false, 0.0)));
        Assert.That(Rt.ToBoolean(host.Get(startBtn, "selected")), Is.False);
        double X(int i) => Rt.ToNumber(host.Get(GuideEntity(host, bar, guide[i].Id), "x"));
        Assert.That(X(1) - X(0), Is.EqualTo(StepWidth).Within(0.1));
        Assert.That(Rt.ToNumber(host.Get(pc, "x")), Is.EqualTo(524.6 + lv10 * StepWidth).Within(0.1));
        Assert.That(Rt.ToNumber(host.Get(bar, "x")), Is.LessThan(51.0));
        Assert.That(Rt.ToBoolean(host.Get(host.Child("m_prevPage"), "enabled")), Is.True);
        Assert.That(Rt.ToBoolean(host.Get(host.Child("m_nextPage"), "enabled")), Is.True);
        Assert.That(Rt.ToString(host.Get(host.Child("m_contentsLevel"), "text")),
            Is.EqualTo(ClientFormat.Format(tablesBySet.Value.Common("s_recommend_contents_title"), (ushort)20, (ushort)24)));

        // Clicking start anchor selects Lv. 1 - 9 contents range
        Assert.That(ctrl.OnCallback("onLevelSelect", new object[] { 1 }), Is.True);
        Assert.That(Rt.ToString(host.Get(host.Child("m_contentsLevel"), "text")),
            Is.EqualTo(ClientFormat.Format(tablesBySet.Value.Common("s_recommend_contents_title"), (ushort)1, (ushort)beforeFirst)));

        // Sweep levels: Lv. 1, exact step Lv. 10, exact maxStep, past maxStep
        double prevPcX = -1;
        foreach (int lv in new[] { 1, 10, 22, 50, maxStep, maxStep + 10 })
        {
            var (h, _, _, _) = Open(lv, state);
            var b = h.Child("m_guideBar");
            double pcX = Rt.ToNumber(h.Get(h.Get(b, "m_pc"), "x"));
            Assert.That(pcX, Is.GreaterThanOrEqualTo(prevPcX), $"m_pc.x monotonic at Lv.{lv}");
            prevPcX = pcX;
            bool startSelected = Rt.ToBoolean(h.Get(h.Get(h.Get(b, "m_starting"), "levelBtn"), "selected"));
            var maxEntity = ReadEntity(h, GuideEntity(h, b, guide[^1].Id));
            string title = Rt.ToString(h.Get(h.Child("m_contentsLevel"), "text"));
            if (lv == 1)
            {
                Assert.That(startSelected, Is.True);
                Assert.That(Rt.ToNumber(h.Get(b, "x")), Is.EqualTo(51.0));
                Assert.That(Rt.ToBoolean(h.Get(h.Child("m_prevPage"), "enabled")), Is.False);
                Assert.That(Rt.ToBoolean(h.Get(h.Child("m_nextPage"), "enabled")), Is.True);
                Assert.That(title, Is.EqualTo(ClientFormat.Format(tablesBySet.Value.Common("s_recommend_contents_title"), (ushort)1, (ushort)beforeFirst)));
            }
            else if (lv >= maxStep)
            {
                Assert.That(maxEntity.LevelSelected, Is.True);
                Assert.That(maxEntity.PointVisible, Is.True);
                Assert.That(maxEntity.GaugeWidth, Is.EqualTo(129.0));
                Assert.That(title, Is.EqualTo(ClientFormat.Format(tablesBySet.Value.Common("s_recommend_contents_max_level"), (ushort)maxStep))
                    .Or.EqualTo(ClientFormat.Format(tablesBySet.Value.Common("s_recommend_contents_title_equal"), (ushort)maxStep)));
            }
        }
    }

    /// <summary>
    /// Claiming a skipped lower step (Lv. 10 complete while Lv. 15/20 already rewarded at Lv. 22): sends Quest 0x18 for
    /// active+complete, sends nothing for locked/untaken/rewarded (even if Complete=true), transitions the step to
    /// inactive on OnQuestUpdated, ignores non-type-3 quests in OnQuestUpdated, and confirms beginners first.
    /// </summary>
    [Test]
    [GameData]
    public void SkippedLowerStepClaimAndQuestUpdateFiltering()
    {
        EnsureData();
        var table = questsBySet.Value;
        var guide = table.CollectType3QuestsByGuideType(1)
            .OrderBy(q => q.Conditions[0].Target.FirstValue).Where(q => q.Conditions[0].Target.FirstValue >= 10).ToList();
        int lv10 = guide[0].Id, lv15 = guide[1].Id, lv20 = guide[2].Id, lv25 = guide[3].Id, lv30 = guide[4].Id;
        var state = new State(
            ActiveComplete(lv10),
            RewardedClean(lv15),
            RewardedWithCompleteFlag(lv20),
            ActiveIncomplete(lv25));

        var (host, ctrl, _, player) = Open(22, state, jobGroup: 30);
        var sent = new List<int>();
        ctrl.SendGuideReward += sent.Add;

        // Locked, untaken, and already-rewarded (including State=2 Complete=true) must NOT send Quest 0x18
        ctrl.OnCallback("onReceiveItem", new object[] { (uint)lv25 });
        ctrl.OnCallback("onReceiveItem", new object[] { (uint)lv30 });
        ctrl.OnCallback("onReceiveItem", new object[] { (uint)lv15 });
        ctrl.OnCallback("onReceiveItem", new object[] { (uint)lv20 });
        Assert.That(sent, Is.Empty, "only active+complete guide quests may send Quest 0x18");

        // Skipped lower step Lv. 10 sends Quest 0x18
        ctrl.OnCallback("onReceiveItem", new object[] { (uint)lv10 });
        Assert.That(sent, Is.EqualTo(new[] { lv10 }));

        // Server reply marks Lv. 10 rewarded; OnQuestUpdated transitions it in place to inactive
        state.Set(RewardedWithCompleteFlag(lv10));
        ctrl.OnQuestUpdated(lv10);
        for (int i = 0; i < 10; i++) player.Tick();
        var bar = host.Child("m_guideBar");
        var after = ReadEntity(host, GuideEntity(host, bar, lv10));
        Assert.That((after.Frame, after.ReceiveVisible), Is.EqualTo((15, false)), "claimed step must turn inactive");

        // Non-type-3 quest with guideType=level must be ignored by OnQuestUpdated (UIQuestEventDispatcher gates on questType == 3)
        var synth = new QuestTable("KR", _ => true);
        synth.AddQuests(XDocument.Parse(
            @"<ms2>" +
            @"<quest id=""70000001""><basic questType=""3""/><guide guideType=""level""/><condition type=""level"" target=""10"" value=""1""/></quest>" +
            @"<quest id=""99000001""><basic questType=""0""/><guide guideType=""level""/><condition type=""level"" target=""15"" value=""1""/></quest>" +
            @"</ms2>"));
        var synthState = new State(ActiveComplete(70000001), ActiveComplete(99000001));
        var (sh, sc, _, sp) = Open(22, synthState, synth, jobGroup: 30);
        sc.OnQuestUpdated(99000001);
        for (int i = 0; i < 5; i++) sp.Tick();
        Assert.That(GuideEntity(sh, sh.Child("m_guideBar"), 99000001), Is.Null, "non-type-3 quest must not be added to m_guideBar");

        // Beginner (jobGroup 1) opens the confirmation message box before sending Quest 0x18
        var begState = new State(ActiveComplete(lv10));
        var (_, begCtrl, _, _) = Open(22, begState, jobGroup: 1);
        var begSent = new List<int>();
        var boxes = new List<MessageBoxData>();
        begCtrl.SendGuideReward += begSent.Add;
        begCtrl.ShowBox = boxes.Add;
        begCtrl.OnCallback("onReceiveItem", new object[] { (uint)lv10 });
        Assert.That(begSent, Is.Empty, "beginner must confirm before sending");
        Assert.That(boxes.Count, Is.EqualTo(1));
        boxes[0].Callback(1, boxes[0]);
        Assert.That(begSent, Is.Empty, "cancel must not send");
        boxes[0].Callback(0, boxes[0]);
        Assert.That(begSent, Is.EqualTo(new[] { lv10 }), "OK sends Quest 0x18");
    }

    /// <summary>
    /// Event panel (m_eventDialog, guideType 2): hidden when no active/rewarded non-expired records exist; shown with
    /// lock/active/inactive states when present (skipping expired and untaken); StatusEvent.Level updates both bars;
    /// OnQuestUpdated updates an event quest in place.
    /// </summary>
    [Test]
    [GameData]
    public void EventDialogGuideType2StatesAndLiveLevelUpdate()
    {
        EnsureData();
        var synth = new QuestTable("KR", _ => true);
        synth.AddQuests(XDocument.Parse(
            @"<ms2>" +
            @"<quest id=""70000001""><basic questType=""3""/><guide guideType=""level""/><condition type=""level"" target=""10"" value=""1""/></quest>" +
            @"<quest id=""70000002""><basic questType=""3""/><guide guideType=""level""/><condition type=""level"" target=""20"" value=""1""/></quest>" +
            @"<quest id=""70000003""><basic questType=""3""/><guide guideType=""level""/><condition type=""level"" target=""30"" value=""1""/></quest>" +
            @"<quest id=""70009001""><basic questType=""3""/><guide guideType=""level_boost""/><condition type=""level"" target=""10"" value=""1""/></quest>" +
            @"<quest id=""70009002""><basic questType=""3""/><guide guideType=""level_boost""/><condition type=""level"" target=""15"" value=""1""/></quest>" +
            @"<quest id=""70009003""><basic questType=""3""/><guide guideType=""level_boost""/><condition type=""level"" target=""20"" value=""1""/></quest>" +
            @"<quest id=""70009004""><basic questType=""3""/><guide guideType=""level_boost""/><condition type=""level"" target=""25"" value=""1""/></quest>" +
            @"<quest id=""70009005""><basic questType=""3""/><guide guideType=""level_boost""/><condition type=""level"" target=""30"" value=""1""/></quest>" +
            @"</ms2>"));

        // Without guideType 2 records (or only expired ones), m_eventDialog stays hidden
        var (hEmpty, _, _, _) = Open(15, new State(ExpiredComplete(70009001)), synth);
        Assert.That(Rt.ToBoolean(hEmpty.Get(hEmpty.Child("m_eventDialog"), "visible")), Is.False);

        // With active/rewarded records: untaken (9005) and expired (9004) are skipped; states map accurately
        var state = new State(
            ActiveComplete(70009001),
            RewardedWithCompleteFlag(70009002),
            ActiveIncomplete(70009003),
            ExpiredComplete(70009004));
        var (host, ctrl, model, player) = Open(15, state, synth);
        var ev = host.Child("m_eventDialog");
        Assert.That(Rt.ToBoolean(host.Get(ev, "visible")), Is.True);
        var evBar = host.Get(ev, "m_guideBar");

        Assert.That(GuideEntity(host, evBar, 70009004), Is.Null, "expired event quest must be skipped");
        Assert.That(GuideEntity(host, evBar, 70009005), Is.Null, "untaken event quest must be skipped");
        Assert.That((ReadEntity(host, GuideEntity(host, evBar, 70009001)).Frame, ReadEntity(host, GuideEntity(host, evBar, 70009001)).Label), Is.EqualTo((10, "active")), "active complete -> active");
        Assert.That((ReadEntity(host, GuideEntity(host, evBar, 70009002)).Frame, ReadEntity(host, GuideEntity(host, evBar, 70009002)).Label), Is.EqualTo((15, "inactive")), "rewarded (Complete=true) -> inactive");
        Assert.That((ReadEntity(host, GuideEntity(host, evBar, 70009003)).Frame, ReadEntity(host, GuideEntity(host, evBar, 70009003)).Label), Is.EqualTo((5, "lock")), "active incomplete -> lock");

        // Live level change updates m_pc.x on both main bar and visible m_eventDialog, plus contents title
        double mainBefore = Rt.ToNumber(host.Get(host.Get(host.Child("m_guideBar"), "m_pc"), "x"));
        double evBefore = Rt.ToNumber(host.Get(host.Get(evBar, "m_pc"), "x"));
        model.Player.Level = 25;
        model.Notify(StatusEvent.Level);
        for (int i = 0; i < 5; i++) player.Tick();
        double mainAfter = Rt.ToNumber(host.Get(host.Get(host.Child("m_guideBar"), "m_pc"), "x"));
        double evAfter = Rt.ToNumber(host.Get(host.Get(evBar, "m_pc"), "x"));
        Assert.That(mainAfter, Is.GreaterThan(mainBefore));
        Assert.That(evAfter, Is.GreaterThan(evBefore));
        Assert.That(Rt.ToString(host.Get(host.Child("m_contentsLevel"), "text")),
            Is.EqualTo(ClientFormat.Format(tablesBySet.Value.Common("s_recommend_contents_title"), (ushort)20, (ushort)29)));

        // OnQuestUpdated updates the event panel entry in place
        state.Set(RewardedClean(70009001));
        ctrl.OnQuestUpdated(70009001);
        for (int i = 0; i < 10; i++) player.Tick();
        Assert.That(ReadEntity(host, GuideEntity(host, evBar, 70009001)).Frame, Is.EqualTo(15));
    }

    /// <summary>
    /// Every dungeon row of the guide: the global client (GMS2 @0x14087fef0) gives each one the dungeon tooltip, with the level line of a
    /// player below the room's level and of one on it; the Korean client has no tooltip there (@0x140f84dc0).
    /// </summary>
    [Test, GameData]
    public void EveryDungeonRowHasItsTooltipInTheGlobalClientOnly()
    {
        EnsureData();
        bool global = DataSets.Name == "gms2";
        var tables = tablesBySet.Value;
        var (_, ctrl, model, _) = Open(10, new State());
        int rows = 0, withItems = 0, below = 0;
        foreach (var (id, row) in contentsBySet.Value.Where(r => r.Value.Kind == 2))
        {
            rows++;
            var args = new object[] { "contents", id };
            var room = tables.DungeonRooms.GetRoom((uint)row.Code);
            if (!global) { Assert.That(ctrl.GetTooltip(args), Is.Null, $"row {id}"); continue; }   // some of its rooms are gone from the data

            Assert.That(room, Is.Not.Null, $"row {id}");
            model.Player.Level = Math.Max(room.LimitPlayerLevel, (ushort)1);
            var tip = ctrl.GetTooltip(args);
            Assert.That(tip, Is.Not.Null, $"row {id}");
            Assert.That((tip["tooltip"], tip["onDelay"], tip["offDelay"]), Is.EqualTo(((object)"WorldMapTooltip_Dungeon", (object)300, (object)60000)));
            Assert.That(tip["text"], Is.EqualTo(ClientFormat.Format(tables.Common("s_field_enteracne_dungeon_boss_tooltip"), tables.FieldEnteranceName(row.Code) ?? "")), $"row {id}");
            Assert.That(tip.ContainsKey("reward") || tip.ContainsKey("enableLClick"), Is.False, "those are the boss row's");
            var ranks = (List<object>)tip["ranks"];
            Assert.That(ranks, Has.Count.EqualTo(1));
            var rank = (Dictionary<string, object>)ranks[0];
            Assert.That(rank["rank"], Is.EqualTo(room.RoomIndex));
            Assert.That(rank["level"], Is.EqualTo(ClientFormat.Format(tables.Common("s_worldmap_dungeon_rank_level_proper"), room.LimitPlayerLevel, (int)room.MaxUserCount)));
            if (rank.TryGetValue("previewItems", out var items))
            {
                withItems++;
                Assert.That((List<object>)items, Is.Not.Empty, $"row {id}");
            }
            if (room.LimitPlayerLevel <= 1) continue;
            below++;
            model.Player.Level = room.LimitPlayerLevel - 1;
            rank = (Dictionary<string, object>)((List<object>)ctrl.GetTooltip(args)["ranks"])[0];
            Assert.That(rank["level"], Is.EqualTo(ClientFormat.Format(tables.Common("s_worldmap_dungeon_rank_level_upper"), room.LimitPlayerLevel, (int)room.MaxUserCount)), $"row {id}");
        }
        TestContext.Out.WriteLine($"dungeon rows {rows}, with items {withItems}, with a level below {below}");
        Assert.That(global ? rows == 75 : rows > 0, Is.True, rows + " rows");   // 85 elements of 75 ids, a later one replaces the earlier
        if (global) Assert.That((withItems, below), Is.Not.EqualTo((0, 0)));
    }

    /// <summary>The dungeon tooltip's preview needs its feature (GMS2 @0x140ec2310), the tooltip itself a local player; the Korean
    /// data has neither (<see cref="EveryDungeonRowHasItsTooltipInTheGlobalClientOnly"/>).</summary>
    [Test, GameData("gms2")]
    public void ADungeonRowsPreviewFollowsItsFeature()
    {
        EnsureData();
        var (_, ctrl, model, _) = Open(60, new State());
        model.FeatureEnabledByName = null;
        Dictionary<string, object> Rank(int id) => (Dictionary<string, object>)((List<object>)ctrl.GetTooltip(new object[] { "contents", id })["ranks"])[0];
        var rows = contentsBySet.Value.Where(r => r.Value.Kind == 2).Select(r => r.Key).ToList();
        model.Features.Remove(NpcRewardPreview.Feature);
        Assert.That(rows.Count(id => Rank(id).ContainsKey("previewItems")), Is.Zero);
        model.Features.Add(NpcRewardPreview.Feature);
        Assert.That(rows.Count(id => Rank(id).ContainsKey("previewItems")), Is.GreaterThan(0));
        model.HasLocalPlayer = false;
        Assert.That(rows.Select(id => ctrl.GetTooltip(new object[] { "contents", id })), Is.All.Null);
    }
}
