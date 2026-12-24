using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Formats.Pack;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIDailyMissionDialog (uidailymissiondialog.cpp, UI id 0x4f53, movie uidailymissiondialog) as
/// <see cref="DailyMissionController"/>: FUN_140bffff0's open check, the record walks over the type 3 quests
/// (GetQuestsByStateAndGrade, questmanager_2.cpp:1526) and the window the movie shows for every daily mission quest of the data.
/// </summary>
[DataFixture]
public class DailyMissionTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static QuestTable quests { get => questsBySet.Value; set => questsBySet.Value = value; }
    static readonly PerDataSet<QuestTable> questsBySet = new();

    static PackSet Packs() => packs ??= TestData.Packs(DataSets.Dir());
    static QuestTable Quests() => quests ??= QuestTable.Load(Packs(), new[] { "en" }, LobbyFeatures.LocaleOf(Packs()), f => LobbyFeatures.IsEnabled(Packs(), f));

    sealed class FakeState : IQuestState
    {
        readonly SortedDictionary<int, QuestRecord> map = new();
        public FakeState(IEnumerable<QuestRecord> records) { foreach (var r in records) map[r.Id] = r; }
        public IReadOnlyList<QuestRecord> Records { get { Reads++; return map.Values.ToList(); } }
        /// <summary>How often <see cref="Records"/> was read (a live state maps and copies every record on each read).</summary>
        public int Reads;
        public QuestRecord Get(int questId) => map.TryGetValue(questId, out var r) ? r : null;
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 0;
        public long CharacterId => 0;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    static QuestRecord Rec(int id, int state, bool complete = false, long progress = 0) =>
        new(id, state, 0, 0, 0, complete, false, new[] { progress });

    /// <summary>A table of type 3 quests: two daily picks in group 1 (community), one in group 0, a mission point quest,
    /// and a type 1 quest with a daily pick guide that the walks skip.</summary>
    static QuestTable Synthetic()
    {
        var t = new QuestTable("NA", _ => true);
        static string Q(int id, int type, string guide, string group, int goal = 0, int point = 0) =>
            $@"<quest id=""{id}""><basic questType=""{type}""/><guide guideType=""{guide}"" guideGroup=""{group}""/>" +
            (goal != 0 ? $@"<condition type=""level"" value=""{goal}""/>" : "") +
            $@"<completeReward missionPoint=""{point}""/></quest>";
        t.AddQuests(XDocument.Parse("<ms2>" +
            Q(30, 3, "daily_pick_once", "community", point: 10) + Q(20, 3, "daily_pick_repeat", "community", point: 20) +
            Q(40, 3, "daily_pick_once", "levelup") + Q(50, 3, "mission_point", "", goal: 100) + Q(60, 3, "mission_point", "", goal: 300) +
            Q(70, 1, "daily_pick_once", "community") + "</ms2>"));
        return t;
    }

    [Test]
    public void TheWindowOpensWithTheFeatureAndALeveledPlayerOnly()
    {
        var model = new UiModel(null) { HasLocalPlayer = true };
        model.Player.Level = 1;
        model.Features.Add(DailyMissionController.Feature);
        Assert.That(DailyMissionController.CanOpen(model), Is.True);
        model.Player.Level = 0;
        Assert.That(DailyMissionController.CanOpen(model), Is.False, "level 0");
        model.Player.Level = 10;
        model.HasLocalPlayer = false;
        Assert.That(DailyMissionController.CanOpen(model), Is.False, "no local player");
        model.HasLocalPlayer = true;
        model.Features.Remove(DailyMissionController.Feature);
        Assert.That(DailyMissionController.CanOpen(model), Is.False, "feature 0x92 off");
        Assert.That(DailyMissionController.CanOpen(null), Is.False);
    }

    [Test]
    public void TheDailyMissionResetRefreshesTheWindowsThreePartsAndTheSceneListens()
    {
        var c = new DailyMissionController();
        c.OnMissionsReset();
        Assert.That(c.Pending, Is.EqualTo(7), "level guide, recommended list and counts (DAT_143abdf50 = 7)");
        string watch = HudSource.Body("HudScene.DailyMission.cs", "void WatchDailyMission");
        Assert.That(watch, Does.Contain("live.Quests.DailyMissionsReset += onMissionsReset").And.Contain("live.Quests.DailyMissionsReset -= onMissionsReset"));
    }

    [Test]
    public void TheWalksTakeTheType3RecordsInQuestIdOrderAndCountByGroup()
    {
        var t = Synthetic();
        var s = new FakeState(new[]
        {
            Rec(30, 1, complete: true), Rec(20, 1), Rec(40, 2), Rec(70, 1, complete: true),
            Rec(50, 2, progress: 140), Rec(60, 1, progress: 180),
        });
        Assert.That(DailyMissionController.Type3(t, s, 4, 0).Select(x => x.Record.Id), Is.EqualTo(new[] { 20, 30, 40, 50, 60 }), "type 1 quest 70 skipped");
        Assert.That(DailyMissionController.Type3(t, s, 1, 0).Select(x => x.Record.Id), Is.EqualTo(new[] { 20, 30, 60 }));
        Assert.That(DailyMissionController.Type3(t, s, 4, 5).Select(x => x.Record.Id), Is.EqualTo(new[] { 50, 60 }));
        Assert.That(DailyMissionController.RecommendedRows(t, s, 1).Select(x => x.Record.Id), Is.EqualTo(new[] { 20, 30 }));
        Assert.That(DailyMissionController.RecommendedRows(t, s, 0).Select(x => x.Record.Id), Is.EqualTo(new[] { 40 }), "rewarded rows after the ones in progress");
        Assert.That(DailyMissionController.RewardedCount(t, s, 0), Is.EqualTo(1));
        Assert.That(DailyMissionController.RewardedCount(t, s, 1), Is.EqualTo(0));
        Assert.That(DailyMissionController.SatisfiedCount(t, s, 1), Is.EqualTo(1), "quest 30 complete, type 1 quest 70 not counted");
        Assert.That(DailyMissionController.MissionPoints(t, s), Is.EqualTo(180), "the highest first progress of the mission point quests");
        Assert.That(DailyMissionController.MaxMissionPoint(t, s), Is.EqualTo(300), "the highest goal");
        Assert.That(DailyMissionController.GroupHasQuest(t, s, 1), Is.True);
        Assert.That(DailyMissionController.GroupHasQuest(t, s, 0), Is.True);
        Assert.That(DailyMissionController.GroupHasQuest(t, s, 2), Is.False);
        Assert.That(DailyMissionController.GroupHasQuest(t, new FakeState(new[] { Rec(30, 3) }), 1), Is.False, "state 3 is neither in progress nor rewarded");
    }

    /// <summary>
    /// Every daily mission quest of the data (type 3, guide type daily_pick_once / daily_pick_repeat / mission_point) as a record:
    /// the movie loads, each group's list holds that group's quests (in progress first), every quest of groups 0-5 shows in
    /// one list, the guide bar holds one entry per mission point quest, the reward claim sends the complete quest only.
    /// </summary>
    [Test]
    [GameData]
    public void EveryDailyMissionQuestOfTheDataShowsInItsGroup()
    {
        var p = Packs();
        var t = Quests();
        var daily = t.CollectType3QuestsByGuideType(0).Where(q => q.GuideType is 3 or 4).ToList();
        var points = t.CollectType3QuestsByGuideType(5).Where(q => q.Conditions.Count > 0).ToList();
        foreach (int id in new[] { 70200001, 50000001, 74000006 })
            TestContext.WriteLine($"{id}: " + (t.Quest(id) is { } q ? $"type {q.Type} guide {q.GuideType} group {q.GuideGroup} point {q.Complete.MissionPoint}" : "none"));
        TestContext.WriteLine($"{DataSets.Name}: {daily.Count} daily pick quests, {points.Count} mission point quests");
        if (daily.Count == 0) Assert.Ignore("no daily mission quests in this data");
        // every other daily quest complete; the first one rewarded
        var recs = daily.Select((q, i) => Rec(q.Id, i == 0 ? 2 : 1, complete: i % 2 == 1))
            .Concat(points.Select((q, i) => Rec(q.Id, i == 0 ? 2 : 1, complete: i == 1, progress: 5))).ToList();
        var state = new FakeState(recs);
        var model = new UiModel(new Ms2.Ui.GameTables(p, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(p, f), HasLocalPlayer = true };
        model.Player.Level = 60;
        var sent = new List<int>();
        var c = new DailyMissionController { Table = t, State = state };
        c.SendGuideReward += sent.Add;
        c.Opened();
        var (rt, player) = TestData.Movies(p).Open(c.Movie, r => r.Budget = 50_000_000);
        player.StageW = 1280; player.StageH = 720;
        var h = new UiHost(player, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) player.Tick();
        var list = h.Child("m_recommendList");
        Assert.That(list, Is.Not.Null);
        int Rows() => (int)Rt.ToNumber(h.Get(h.Get(list, "dataProvider"), "length"));
        int shown = 0;
        for (int g = 0; g < 6; g++)
        {
            Assert.That(c.OnCallback("onChangeIndex", new object[] { g }), Is.True);
            int want = daily.Count(q => q.GuideGroup == g);
            Assert.That(Rows(), Is.EqualTo(want), $"group {g}");
            if (daily[0].GuideGroup == g)
                Assert.That(DailyMissionController.RecommendedRows(t, state, g).Last().Record.Id, Is.EqualTo(daily[0].Id), "the rewarded quest after the ones in progress");
            shown += want;
        }
        TestContext.WriteLine($"shown {shown}, outside the six groups {daily.Count - shown}");
        var bar = h.Child("m_guideBar");
        Assert.That(bar, Is.Not.Null);
        Assert.That((int)Rt.ToNumber(h.Get(h.Get(bar, "m_container"), "length")), Is.EqualTo(points.Count), "one guide entry per mission point quest");
        Assert.That(rt.Errors, Is.Empty);
        // one refresh pass (vfunc_72) reads the record list once, however many walks it makes
        c.OnQuestUpdated(daily[0].Id);
        if (points.Count > 0) c.OnQuestUpdated(points[0].Id);
        Assert.That(c.Pending, Is.Not.EqualTo(0));
        state.Reads = 0;
        c.Update();
        Assert.That(state.Reads, Is.EqualTo(1), "record list reads in one refresh pass");
        // without a local player FillQuestRow leaves each row empty, but RefreshRecommendList still adds it
        int g0 = Enumerable.Range(0, 6).First(g => daily.Any(q => q.GuideGroup == g));
        model.HasLocalPlayer = false;
        c.OnCallback("onChangeIndex", new object[] { g0 });
        Assert.That(Rows(), Is.EqualTo(daily.Count(q => q.GuideGroup == g0)), "one row per quest without a local player");
        model.HasLocalPlayer = true;
        c.OnCallback("onChangeIndex", new object[] { g0 });
        var complete = recs.First(r => r.Complete && r.IsActive);
        var open = recs.First(r => !r.Complete && r.IsActive);
        c.OnCallback("onReceiveItem", new object[] { (uint)complete.Id });
        c.OnCallback("onReceiveItem", new object[] { (uint)open.Id });
        Assert.That(sent, Is.EqualTo(new[] { complete.Id }), "SendQuest asks only for a complete quest");
        Assert.That(model.ItemSlots.Keys.Count(k => k.StartsWith("DailyMissionDialog.", StringComparison.Ordinal)), Is.GreaterThan(0), "reward items bound");
        c.Close();
        Assert.That(model.ItemSlots.Keys.Count(k => k.StartsWith("DailyMissionDialog.", StringComparison.Ordinal)), Is.EqualTo(0), "Close destroys the bound slots");
    }
}
