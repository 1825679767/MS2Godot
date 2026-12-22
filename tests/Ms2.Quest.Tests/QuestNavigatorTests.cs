using System.Xml.Linq;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>CQuestNavigationMap's trace table and CQuestNavigator (questnavigation.cpp, questnavigator.cpp).</summary>
[DataFixture]
public class QuestNavigatorTests
{
    // fields 1 - 2 - 3 in a line, 4 alone; npc 11 in 1 and 3, npc 12 in 2, interact 21 in 2, liftable 31 in 3
    const string Meta = @"<ms2>
  <fieldPortal field=""1""><portal portalType=""0"" targetField=""2""/></fieldPortal>
  <fieldPortal field=""2""><portal portalType=""0"" targetField=""1""/><portal portalType=""0"" targetField=""3""/></fieldPortal>
  <fieldPortal field=""3""><portal portalType=""0"" targetField=""2""/></fieldPortal>
  <fieldPortal field=""4""/>
  <npc id=""11""><field id=""1""/><field id=""3""/></npc>
  <npc id=""12""><field id=""2""/></npc>
  <npc id=""90""><field id=""3""/></npc>
  <interactObject id=""21""><field id=""2""/><field id=""4""/></interactObject>
  <liftable id=""31""><field id=""3""/></liftable>
</ms2>";

    sealed class State : IQuestState
    {
        public readonly List<QuestRecord> List = new();
        public IReadOnlyList<QuestRecord> Records => List;
        public QuestRecord Get(int id) => List.Find(r => r.Id == id);
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 1;
        public long CharacterId => 0;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    static FieldMeta FieldMetaOf() => FieldMeta.Parse(Meta);

    static QuestTable Table(params string[] quests)
    {
        var t = new QuestTable("", null);
        t.AddQuests(XDocument.Parse("<ms2>" + string.Concat(quests) + "</ms2>"));
        t.BuildIndexes();
        return t;
    }

    // 100: talk to npc 12 (field 2), then use interact 21; 101: navi rows naming liftable 31 and npc 11 in field 3 only;
    // 102: npc condition with target fields; 103: no navi flag
    static readonly string[] Quests =
    {
        @"<quest id=""100""><basic useNavi=""1""/><complete npc=""90""/>
            <condition type=""npc"" code=""12"" value=""1""/><condition type=""interact_object"" code=""21"" value=""1""/></quest>",
        @"<quest id=""101""><basic useNavi=""true""/>
            <condition type=""item_move"" code=""5"" value=""1""><navi type=""liftable"" code=""31""/><navi type=""NPC"" code=""11"" map=""3""/><navi type=""other"" code=""77""/></condition></quest>",
        @"<quest id=""102""><basic useNavi=""1""/><condition type=""npc"" code=""11"" target=""3"" value=""1""/></quest>",
        @"<quest id=""103""><condition type=""npc"" code=""12"" value=""1""/></quest>",
        @"<quest id=""104""><basic questType=""4"" useNavi=""1""/><condition type=""npc"" code=""12"" value=""1""/></quest>",
    };

    static QuestRecord Active(int id, bool complete = false, params long[] progress) =>
        new(id, 1, 0, 0, 1, complete, false, progress);

    [Test]
    public void FieldMetaReadsInteractAndLiftableFields()
    {
        var m = FieldMetaOf();
        Assert.That(m.InteractFields[21], Is.EqualTo(new[] { 2, 4 }));
        Assert.That(m.LiftableFields[31], Is.EqualTo(new[] { 3 }));
        Assert.That(m.NpcFields[11], Is.EqualTo(new[] { 1, 3 }));
    }

    [Test]
    public void QuestTableReadsUseNaviAndNaviRows()
    {
        var t = Table(Quests);
        Assert.That(t.Quest(100).UseNavi, Is.True);
        Assert.That(t.Quest(103).UseNavi, Is.False);
        Assert.That(t.Quest(100).Navigation, Is.Empty);
        var rows = t.Quest(101).Navigation[0];
        Assert.That(rows.Select(r => r.Kind), Is.EqualTo(new[] { 2, 0, 3 }));
        Assert.That(rows[1].Ids, Is.EqualTo(new uint[] { 11 }));
        Assert.That(rows[1].Maps, Is.EqualTo(new uint[] { 3 }));
        Assert.That(rows[0].Maps, Is.Empty);
    }

    [Test]
    public void TraceTableClassifiesConditionsAndNaviRows()
    {
        var meta = FieldMetaOf();
        var map = new QuestNavigationMap(Table(Quests), meta, QuestMapGraph.From(meta));
        Assert.That(map.TargetOf(100, 0).ByKind[0][2], Is.EqualTo(new[] { 12 }));
        Assert.That(map.TargetOf(100, 1).ByKind[1].Keys, Is.EqualTo(new[] { 2, 4 }));
        // navi rows win over the condition type; a kind past 2 is dropped; a row's own fields win over the meta
        var t101 = map.TargetOf(101, 0);
        Assert.That(t101.ByKind[2][3], Is.EqualTo(new[] { 31 }));
        Assert.That(t101.ByKind[0].Keys, Is.EqualTo(new[] { 3 }));
        // a type 0xc condition with target ids: those are the fields
        Assert.That(map.TargetOf(102, 0).ByKind[0].Keys, Is.EqualTo(new[] { 3 }));
        Assert.That(QuestNavigationMap.ClassifyCondition(0x1a), Is.EqualTo(0));
        Assert.That(QuestNavigationMap.ClassifyCondition(0x1e), Is.EqualTo(1));
        Assert.That(QuestNavigationMap.ClassifyCondition(0x9c), Is.EqualTo(2));
        Assert.That(QuestNavigationMap.ClassifyCondition(0x1c), Is.EqualTo(3));
    }

    [Test]
    public void TraceQuestPicksTheNearestFieldOfTheUnfinishedConditions()
    {
        var meta = FieldMetaOf();
        var map = new QuestNavigationMap(Table(Quests), meta, QuestMapGraph.From(meta));
        var c = map.TraceQuest(Active(100, false, 0, 0), 1);
        Assert.That(c.MapId, Is.EqualTo(2));
        Assert.That(c.NpcIds, Is.EquivalentTo(new[] { 12 }));
        Assert.That(c.InteractIds, Is.EquivalentTo(new[] { 21 }));      // field 4 is unreachable
        // the npc condition done: only the interact object is left
        c = map.TraceQuest(Active(100, false, 1, 0), 1);
        Assert.That(c.NpcIds, Is.Empty);
        Assert.That(c.InteractIds, Is.EquivalentTo(new[] { 21 }));
        // a complete quest: its complete npc in the nearest field holding it
        c = map.TraceQuest(Active(100, true, 1, 1), 1);
        Assert.That((c.MapId, c.NpcIds.Single()), Is.EqualTo((3, 90)));
        Assert.That(map.TraceQuest(new QuestRecord(100, 2, 0, 0, 1, false, false), 1), Is.Null);

        var ctx = new TraceContext();
        map.AddFieldTargets(Active(101, false, 0), 3, ctx);
        map.AddFieldTargets(Active(100, false, 0, 0), 3, ctx);
        Assert.That(ctx.NpcIds, Is.EquivalentTo(new[] { 11 }));
        Assert.That(ctx.LiftableIds, Is.EquivalentTo(new[] { 31 }));
    }

    static (QuestNavigator nav, State state, List<int> saved) Navigator(int field)
    {
        var meta = FieldMetaOf();
        var table = Table(Quests);
        var state = new State();
        var saved = new List<int>();
        var nav = new QuestNavigator(table, state)
        {
            Map = new QuestNavigationMap(table, meta, QuestMapGraph.From(meta)),
            FieldId = () => field,
            PlayerPosition = () => (0, 0, 0),
            CanShowBeam = () => true,
            SaveTracked = saved.Add,
        };
        return (nav, state, saved);
    }

    [Test]
    // the quest's first field, whatever the flag; a room inside it (field 11 lies in 10); its second field, another field, no field
    [TestCase("10,20", 10, 0, true)]
    [TestCase("10,20", 11, 0, true)]
    [TestCase("10,20", 20, 1, false)]
    [TestCase("10,20", 30, 1, false)]
    [TestCase(null, 10, 1, false)]
    public void AFieldQuestIsTrackedOnItsFirstFieldOnly(string fields, int field, int flag, bool tracked)
    {
        // CFieldQuest::GetTrackingState (stringtable.cpp:372-375) -> CQuestCommon::FUN_140744b90 (questdata.cpp:294-313): the flag is not read
        var table = Table(@"<quest id=""80001""><basic questType=""8"" useNavi=""1""/><complete npc=""90""/>"
            + (fields == null ? "" : $@"<progressMap progressMap=""{fields}""/>") + "</quest>");
        var state = new State();
        var rec = new QuestRecord(80001, 1, 0, 0, flag, false, false);
        state.List.Add(rec);
        QuestNavigator Nav() => new(table, state) { FieldId = () => field, ParentField = f => f == 11 ? 10 : null, LoadTracked = () => 80001 };
        var nav = Nav();
        nav.OnQuestAccepted(rec);
        Assert.That(nav.IsSelected(80001), Is.EqualTo(tracked), "selected on accept");
        nav.SelectQuest(80001);
        nav.OnQuestTracking(rec);
        Assert.That(nav.IsSelected(80001), Is.EqualTo(tracked), "kept when its tracking change comes");
        nav = Nav();
        nav.OnCreateMyPc();
        Assert.That(nav.IsSelected(80001), Is.EqualTo(tracked), "restored in the field");
    }

    [Test]
    public void SameFieldTakesTheClosestKind()
    {
        var (nav, state, _) = Navigator(2);
        state.List.Add(Active(100, false, 0, 0));
        nav.NearestNpc = ids => ids.Contains(12) ? (300, 0, 0, 300f) : null;
        nav.NearestInteract = ids => ids.Contains(21) ? (0, 200, 0, 200f) : null;
        nav.OnQuestAccepted(state.List[0]);
        nav.OnCompleteMyPc();
        nav.Frame();
        Assert.That(nav.Result.QuestId, Is.EqualTo(100));
        Assert.That(nav.Result.Kind, Is.EqualTo(TraceKind.InteractObject));
        Assert.That((nav.Result.X, nav.Result.Y), Is.EqualTo((0.0, 200.0)));
        Assert.That(nav.Result.DistanceText, Is.EqualTo(string.Format(TraceStrings.Default.DistanceM, 2)));
        Assert.That(nav.Result.Context.MapId, Is.EqualTo(2));
        Assert.That(nav.BeamShown, Is.True);
        Assert.That(nav.Context.NpcIds, Is.EquivalentTo(new[] { 12 }));
        Assert.That(nav.Context.InteractIds, Is.EquivalentTo(new[] { 21 }));
    }

    // CQuestManager::AddQuest keeps the mission quests (3, 4, 5, 7, 10) out of m_quests20, the list RebuildTraceContext walks:
    // an accepted mission with a talk-to-npc condition gives that npc no navigation mark (a field mission asking for a talk
    // to an npc had its npc marked).
    [TestCase(0, true)]
    [TestCase(1, true)]
    [TestCase(2, true)]
    [TestCase(3, false)]
    [TestCase(4, false)]
    [TestCase(5, false)]
    [TestCase(6, true)]
    [TestCase(7, false)]
    [TestCase(8, true)]
    [TestCase(9, true)]
    [TestCase(10, false)]
    public void MissionQuestsGiveNoTraceContext(int type, bool marked)
    {
        var meta = FieldMetaOf();
        var table = Table($@"<quest id=""110""><basic questType=""{type}""/><condition type=""dialogue"" code=""12"" value=""1""/></quest>");
        var state = new State();
        state.List.Add(Active(110, false, 0));
        var nav = new QuestNavigator(table, state) { Map = new QuestNavigationMap(table, meta, QuestMapGraph.From(meta)), FieldId = () => 2 };
        nav.RebuildTraceContext();
        Assert.That(nav.Context.NpcIds.Contains(12), Is.EqualTo(marked));
    }

    [Test]
    public void AnotherFieldGoesThroughThePortalOnThePath()
    {
        var (nav, state, saved) = Navigator(1);
        state.List.Add(Active(102, false, 0));
        nav.Portals = () => new[] { new TracePortal(9, 1, 1, 1), new TracePortal(2, 500, 0, 0, Shown: false), new TracePortal(2, 0, 700, 0) };
        nav.OnQuestAccepted(state.List[0]);
        Assert.That(saved, Is.EqualTo(new[] { 102 }));
        nav.OnCompleteMyPc();
        nav.Frame();
        Assert.That(nav.Result.Kind, Is.EqualTo(TraceKind.Portal));
        Assert.That(nav.Result.Y, Is.EqualTo(700.0));
        // FindPortalByDestMap: the first portal to the next field decides, even when hidden
        nav.Portals = () => new[] { new TracePortal(2, 500, 0, 0, Shown: false) };
        nav.Frame();
        Assert.That(nav.Result.Kind, Is.EqualTo(TraceKind.None));
        Assert.That(nav.BeamShown, Is.False);
    }

    [Test]
    public void MissionStartsDoNotSelect()
    {
        // the dispatcher sends quest types 3, 4, 5, 7 and 10 past the navigator: a field mission with navi stays unselected
        var (nav, state, saved) = Navigator(1);
        state.List.Add(Active(104));
        state.List.Add(Active(100, false, 0, 0));
        nav.OnQuestStarted(state.List[0]);
        Assert.That(nav.Result.QuestId, Is.EqualTo(0), "a mission start leaves the navigator unselected");
        nav.OnQuestStarted(state.List[1]);
        Assert.That(nav.Result.QuestId, Is.EqualTo(100), "an epic start with navi is selected");
        Assert.That(saved, Is.EqualTo(new[] { 100 }));
    }

    [Test]
    public void QuestEventsSelectAndDrop()
    {
        var (nav, state, saved) = Navigator(1);
        state.List.Add(Active(103));
        state.List.Add(Active(100, false, 0, 0));
        nav.OnQuestAccepted(state.List[0]);            // no navi: not selected
        Assert.That(nav.Result.QuestId, Is.EqualTo(0));
        nav.OnQuestAccepted(state.List[1]);
        Assert.That(nav.Result.QuestId, Is.EqualTo(100));
        nav.OnQuestAccepted(Active(102));              // one is selected already
        Assert.That(nav.Result.QuestId, Is.EqualTo(100));
        nav.OnQuestTracking(state.List[1] with { Tracking = 0 });
        Assert.That(nav.Result.QuestId, Is.EqualTo(0));
        Assert.That(saved, Is.EqualTo(new[] { 100, 0 }));
        nav.LoadTracked = () => 100;
        nav.OnCreateMyPc();
        Assert.That(nav.Result.QuestId, Is.EqualTo(100));
        nav.OnQuestDropped(100);
        Assert.That(nav.Result.QuestId, Is.EqualTo(0));
        nav.Map = null;
        nav.OnQuestAccepted(state.List[1]);
        Assert.That(nav.TraceQuestTarget(), Is.EqualTo(2));
        Assert.That(nav.Result.DistanceText, Is.EqualTo(TraceStrings.Default.Initializing));
    }

    static long FrameBytes(QuestNavigator nav)
    {
        for (int i = 0; i < 10; i++) nav.Frame();
        return Alloc.Least(() => { for (int i = 0; i < 1000; i++) nav.Frame(); });
    }

    [Test]
    public void FramesBetweenEventsAllocateNothing()
    {
        // same field: the nearest interact object
        var (nav, state, _) = Navigator(2);
        state.List.Add(Active(100, false, 0, 0));
        var hit = ((double, double, double, float)?)(0, 200, 0, 200f);
        nav.NearestNpc = _ => null;
        nav.NearestInteract = _ => hit;
        nav.OnQuestAccepted(state.List[0]);
        nav.OnCompleteMyPc();
        Assert.That(FrameBytes(nav), Is.EqualTo(0));
        Assert.That(nav.Result.Kind, Is.EqualTo(TraceKind.InteractObject));

        // same field: the nearest npc target
        var (npcNav, npcState, _) = Navigator(2);
        npcState.List.Add(Active(100, false, 0, 0));
        var npcHit = ((double, double, double, float)?)(300, 0, 0, 300f);
        npcNav.NearestNpc = _ => npcHit;
        npcNav.NearestInteract = _ => null;
        npcNav.OnQuestAccepted(npcState.List[0]);
        npcNav.OnCompleteMyPc();
        Assert.That(FrameBytes(npcNav), Is.EqualTo(0));
        Assert.That(npcNav.Result.Kind, Is.EqualTo(TraceKind.Npc));

        // another field: a shown portal on the path; only a hidden one (GetNextMapOnPath, then FindPortalByDestMap)
        foreach (var (portals, kind) in new[] { (new[] { new TracePortal(9, 0, 0, 0), new TracePortal(2, 0, 700, 0) }, TraceKind.Portal),
                                                (new[] { new TracePortal(2, 0, 700, 0, Shown: false) }, TraceKind.None) })
        {
            var (other, otherState, _) = Navigator(1);
            otherState.List.Add(Active(102, false, 0));
            other.Portals = () => portals;
            other.OnQuestAccepted(otherState.List[0]);
            other.OnCompleteMyPc();
            Assert.That(FrameBytes(other), Is.EqualTo(0));
            Assert.That(other.Result.Kind, Is.EqualTo(kind));
        }
    }

    [Test]
    public void TraceIsRebuiltOnProgressAndFieldChange()
    {
        int field = 2;
        var (nav, state, _) = Navigator(2);
        nav.FieldId = () => field;
        state.List.Add(Active(100, false, 0, 0));
        nav.NearestNpc = ids => ids.Contains(12) ? (300, 0, 0, 300f) : null;
        nav.NearestInteract = ids => ids.Contains(21) ? (0, 900, 0, 900f) : null;
        nav.OnQuestAccepted(state.List[0]);
        nav.OnCompleteMyPc();
        nav.Frame();
        Assert.That(nav.Result.Kind, Is.EqualTo(TraceKind.Npc));
        // the npc condition done: without the event the kept trace still names the npc, with it the interact object
        state.List[0] = Active(100, false, 1, 0);
        nav.Frame();
        Assert.That(nav.Result.Kind, Is.EqualTo(TraceKind.Npc));
        nav.OnQuestProgress();
        nav.Frame();
        Assert.That(nav.Result.Kind, Is.EqualTo(TraceKind.InteractObject));
        // a new field re-traces without an event: from field 1 the target field 2 is through the portal
        field = 1;
        nav.Portals = () => new[] { new TracePortal(2, 0, 700, 0) };
        nav.Frame();
        Assert.That(nav.Result.Kind, Is.EqualTo(TraceKind.Portal));
    }

    /// <summary>
    /// The quest guide's navigator over a data set (KMS: MS2_DATA, GMS2: MS2_GMS2_DATA): by quest type, the quests it can list
    /// (CQuestManager's m_quests20, every type but 3, 4, 5, 7 and 10) and those with useNavi, the ones whose entity shows the
    /// arrow, the distance and the trace button (SetQuestNavigationState). Prints the table.
    /// </summary>
    [GameData]
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    public void GuideNavigationByQuestType(string env, string region)
    {
        var data = DataSets.DirOf(env);
        using var packs = new Ms2.Formats.Pack.PackSet(data);
        var t = QuestTable.Load(packs, new[] { "en" }, region, _ => true);
        var byType = new SortedDictionary<int, (int Listed, int Navi)>();
        foreach (var q in t.Quests)
        {
            if (!QuestCommon.InMainQuestMap(q)) continue;
            var (l, n) = byType.GetValueOrDefault(q.Type);
            byType[q.Type] = (l + 1, n + (q.UseNavi ? 1 : 0));
        }
        TestContext.WriteLine($"{env}: " + string.Join(", ", byType.Select(kv => $"type {kv.Key}: {kv.Value.Navi}/{kv.Value.Listed} navi")));
        Assert.That(byType.Keys, Has.None.AnyOf(3, 4, 5, 7, 10));
        Assert.That(byType.GetValueOrDefault(0).Navi, Is.GreaterThan(0), "epic quests with the navigator");
        Assert.That(byType.GetValueOrDefault(1).Navi, Is.GreaterThan(0), "world quests with the navigator");
    }

    [Test]
    public void TraceOfAnyQuestFillsItsOwnResultAndKeepsTheFrameTrace()
    {
        // UIQuestGuideDialog::GetNavigation (uiquesteventlistener.cpp:1300-1303): a fresh TraceResult with the listed quest's
        // id (m_18) through TraceQuestTarget (questnavigator.cpp:404-408), whether or not the navigator has it selected
        var (nav, state, _) = Navigator(2);
        state.List.Add(Active(100, false, 0, 0));
        state.List.Add(Active(102, false, 0));
        state.List.Add(Active(103));
        nav.NearestNpc = ids => ids.Contains(12) ? (300, 0, 0, 300f) : null;
        nav.NearestInteract = _ => null;
        var portals = new[] { new TracePortal(3, 0, -500, 0) };
        nav.Portals = () => portals;
        nav.OnQuestAccepted(state.List[0]);
        nav.OnCompleteMyPc();
        nav.Frame();
        Assert.That((nav.Result.QuestId, nav.Result.Kind), Is.EqualTo((100, TraceKind.Npc)));

        // 102's target is field 3, through the portal; 103 has no navi flag; 999 is not the character's
        var r102 = new TraceResult { QuestId = 102 };
        Assert.That(nav.TraceQuestTarget(r102), Is.EqualTo(0));
        Assert.That(r102.Kind, Is.EqualTo(TraceKind.Portal));
        Assert.That(r102.BeamYawDeg, Is.EqualTo(QuestTrace.BeamYaw((0, 0, 0), (0, -500, 0))));
        Assert.That(r102.DistanceText, Is.EqualTo(QuestTrace.DistanceText(500, nav.Strings)));
        Assert.That(nav.TraceQuestTarget(new TraceResult { QuestId = 103 }), Is.EqualTo(1));
        Assert.That(nav.TraceQuestTarget(new TraceResult { QuestId = 999 }), Is.EqualTo(1));
        // the selected quest traced as well: the same answer as the frame's
        var r100 = new TraceResult { QuestId = 100 };
        Assert.That(nav.TraceQuestTarget(r100), Is.EqualTo(0));
        Assert.That((r100.Kind, r100.X, r100.DistanceText), Is.EqualTo((nav.Result.Kind, nav.Result.X, nav.Result.DistanceText)));
        // the frame's own trace is left as it was
        nav.Frame();
        Assert.That((nav.Result.QuestId, nav.Result.Kind, nav.Result.X), Is.EqualTo((100, TraceKind.Npc, 300.0)));

        // repeated traces between quest events reuse each quest's cache
        for (int i = 0; i < 10; i++) { r102.Clear(); r102.QuestId = 102; nav.TraceQuestTarget(r102); }
        long used = Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++) { r102.Clear(); r102.QuestId = 102; nav.TraceQuestTarget(r102); nav.Frame(); }
        });
        Assert.That(used, Is.EqualTo(0), "bytes over 1000 guide traces and frames");

        // a quest event re-traces the listed quests too: 102's target done, its trace follows on the next call
        state.List[1] = new QuestRecord(102, 2, 0, 0, 1, true, false, new long[] { 1 });
        nav.OnQuestProgress();
        Assert.That(nav.TraceQuestTarget(new TraceResult { QuestId = 102 }), Is.EqualTo(1));
        // paths not built: 2 with the initializing text
        nav.Map = null;
        var r = new TraceResult { QuestId = 102 };
        Assert.That(nav.TraceQuestTarget(r), Is.EqualTo(2));
        Assert.That(r.DistanceText, Is.EqualTo(TraceStrings.Default.Initializing));
    }

    [TestCase(99), TestCase(100), TestCase(199), TestCase(99999), TestCase(100000), TestCase(100001), TestCase(250000)]
    public void DistanceTextMatchesItsBucket(int dist)
    {
        var (nav, state, _) = Navigator(2);
        state.List.Add(Active(100, false, 0, 0));
        nav.NearestNpc = _ => null;
        nav.NearestInteract = _ => (dist, 0, 0, dist);
        nav.OnQuestAccepted(state.List[0]);
        nav.OnCompleteMyPc();
        nav.Frame();
        Assert.That(nav.Result.DistanceText, Is.EqualTo(QuestTrace.DistanceText(dist, nav.Strings)));
        // a walk across the edges: each frame's text is the one made from its own distance
        foreach (int d in new[] { 99, 100, 100000, 100001, 99, 150, 199 })
        {
            nav.NearestInteract = _ => (d, 0, 0, d);
            nav.Frame();
            Assert.That(nav.Result.DistanceText, Is.EqualTo(QuestTrace.DistanceText(d, nav.Strings)), d.ToString());
        }
    }
}
