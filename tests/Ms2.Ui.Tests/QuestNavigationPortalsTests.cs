using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;
using QuestRecord = Ms2.Quest.QuestRecord;
using Status = Ms2.Formats.World.QuestMaskTable.QuestStatus;

namespace Ms2.Ui.Tests;

/// <summary>
/// The navigator's portals (<see cref="QuestNavigationPortals"/>): CQuestNavigator::TraceQuestTarget (@0x140c9a4c0,
/// questnavigator.cpp:398-433) takes a portal on the path only when CPortal::IsShown (@0x14169d160, portal.cpp:489), the flag
/// the registered portal keeps from the server's packet and the quest mask (FUN_14169d0e0) with the player's quests.
/// </summary>
[DataFixture]
public class QuestNavigationPortalsTests
{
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

    [Test]
    public void TheTraceListFollowsEachPortalsShownFlagAndPositionAndItsAddsAndRemoves()
    {
        var list = new QuestNavigationPortals();
        bool shown = false;
        var at = new Vec3(1, 2, 3);
        list.Add(4, 300, () => at, () => shown);
        list.Add(5, 400, () => new Vec3(9, 9, 9), () => true);
        Assert.That(list.Trace, Is.EqualTo(new[] { new TracePortal(300, 1, 2, 3, false), new TracePortal(400, 9, 9, 9, true) }));
        Assert.That(list.ShownOf(4), Is.False);
        shown = true; at = new Vec3(7, 8, 9);
        list.Sync();
        Assert.That(list.Trace[0], Is.EqualTo(new TracePortal(300, 7, 8, 9, true)));
        Assert.That((list.ShownOf(4), list.PositionOf(4)), Is.EqualTo((true, (Vec3?)new Vec3(7, 8, 9))));
        list.Remove(4);
        Assert.That(list.Trace, Is.EqualTo(new[] { new TracePortal(400, 9, 9, 9, true) }));
        Assert.That((list.Has(4), list.ShownOf(4), list.PositionOf(4)), Is.EqualTo((false, false, (Vec3?)null)));
    }

    /// <summary>
    /// The epic step that talks to an npc behind a portal the xblock keeps hidden: field 2000139's portal 6 to field 52000020
    /// has IsVisible False, and the questmaskportal row of that portal shows it from the step's acceptance on. The server
    /// registers it hidden; the mask with the accepted quest shows it, so the trace points at it instead of "No Route".
    /// </summary>
    [GameData]
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    public void AHiddenPortalTheTrackedQuestsMaskOpensIsOnTheTrace(string env, string region)
    {
        const int Field = 2000139, Quest = 60100090, Portal = 6, Target = 52000020;
        var packs = TestData.Packs(DataSets.DirOf(env));
        var map = FieldMap.Load(packs, new FlatLibrary(packs), FieldData.FindById(packs, Field).XBlock);
        var portals = map.Entities.Where(e => e.HasMixin("Portal")).ToList();
        var hidden = portals.Single(e => (int)e.Number("PortalID") == Portal);
        Assert.That(((int)hidden.Number("TargetFieldSN"), hidden.Bool("IsVisible", true)), Is.EqualTo((Target, false)), "the xblock keeps the portal hidden");

        var quests = new Dictionary<int, Status>();
        var live = new LivePortals(Field, new QuestMaskTable(packs), null, q => quests.GetValueOrDefault(q));
        live.Attach(map.Entities);
        var list = new QuestNavigationPortals();
        var markers = new List<int>();
        list.Watch(live, markers.Add);
        // the server registers each xblock portal with the xblock's flags
        foreach (var e in portals)
            live.Apply(new FieldPortalMessage
            {
                Mode = 0, Id = (int)e.Number("PortalID"), TargetMap = (int)e.Number("TargetFieldSN"),
                Visible = e.Bool("IsVisible", true), Enabled = e.Bool("PortalEnable", true), Minimap = e.Bool("MinimapIconVisible", true),
            });
        Assert.That(markers, Has.Member(Portal));

        var table = QuestTable.Load(packs, new[] { "en" }, region, _ => true);
        var graph = QuestMapGraph.Shared(packs);
        var state = new State();
        state.List.Add(new QuestRecord(Quest, 1, 0, 0, 1, true, false, null));
        var nav = new QuestNavigator(table, state)
        {
            Map = new QuestNavigationMap(table, graph.Meta, graph.Graph),
            FieldId = () => Field,
            PlayerPosition = () => (0, 0, 0),
            Portals = () => list.Trace,
        };

        // before the step is taken the mask keeps the portal hidden
        Assert.That(list.ShownOf(Portal), Is.False);
        Assert.That(nav.TraceQuestTarget(new TraceResult { QuestId = Quest }), Is.EqualTo(1));

        // the step taken: the quest manager's change runs the masks again, and the frame reads the flags
        quests[Quest] = Status.Active;
        live.RefreshMasks();
        list.Sync();
        Assert.That(list.ShownOf(Portal), Is.True);
        var r = new TraceResult { QuestId = Quest };
        Assert.That(nav.TraceQuestTarget(r), Is.EqualTo(0));
        Assert.That(r.Kind, Is.EqualTo(TraceKind.Portal));
        Assert.That((r.X, r.Y, r.Z), Is.EqualTo((hidden.Position.X, hidden.Position.Y, hidden.Position.Z)));
    }
    /// <summary>
    /// Every navigation target of the data: each navigable quest's unfinished condition and its complete npc, traced from the
    /// field of the npc that gives the quest (or where the quest it requires ends). The first hop of the map path is a portal of that field; the client takes it when
    /// the registered portal is shown, with the server's flags and the quest masks of the player that holds the quest (the
    /// quest itself, the quests it requires rewarded). The counts are printed by cause; no target may stay without a route
    /// because a portal that its own quest's mask opens is read hidden.
    /// </summary>
    [GameData]
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    public void EveryQuestNavigationTargetFindsTheShownPortalOnItsPath(string env, string region)
    {
        var packs = TestData.Packs(DataSets.DirOf(env));
        var flats = new FlatLibrary(packs);
        var masks = new QuestMaskTable(packs);
        var table = QuestTable.Load(packs, new[] { "en" }, region, _ => true);
        var (meta, graph) = QuestMapGraph.Shared(packs);
        var nav = new QuestNavigationMap(table, meta, graph);
        var fieldPortals = new Dictionary<int, List<FieldEntity>>();
        var unread = new UnreadFiles();
        List<FieldEntity> PortalsOf(int field)
        {
            if (fieldPortals.TryGetValue(field, out var l)) return l;
            return fieldPortals[field] = unread.Read("field " + field, () => FieldData.FindById(packs, field)?.XBlock is { } xb
                ? FieldMap.Load(packs, flats, xb).Entities.Where(e => e.HasMixin("Portal")).ToList() : null);
        }
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Count(string k) => counts[k] = counts.GetValueOrDefault(k) + 1;
        var rows = new List<string>();
        var maskOpened = new List<string>();
        int targets = 0;
        int FieldOf(int npc) => npc != 0 && meta.NpcFields.TryGetValue(npc, out var l) && l.Count > 0 ? l[0] : 0;
        foreach (var q in table.Quests.Where(q => q.UseNavi).OrderBy(q => q.Id))
        {
            // the field of the npc that gives the quest, else (a quest given without an npc) where the quest it requires ends
            int from = FieldOf(q.StartNpc);
            foreach (uint r in q.RequireQuest) if (from == 0) from = FieldOf(table.Quest((int)r)?.CompleteNpc ?? 0);
            if (from == 0) { Count("skip: no start field"); continue; }
            // the player holds the quest and has the quests it requires
            var have = new Dictionary<int, Status>();
            var todo = new Stack<uint>(q.RequireQuest);
            while (todo.Count > 0)
            {
                uint r = todo.Pop();
                if (r == 0 || !have.TryAdd((int)r, Status.Rewarded)) continue;
                foreach (uint rr in table.Quest((int)r)?.RequireQuest ?? Array.Empty<uint>()) todo.Push(rr);
            }
            var steps = new List<QuestRecord>();
            for (int c = 0; c < q.Conditions.Count; c++)
            {
                var progress = q.Conditions.Select((x, i) => i == c ? 0L : x.Goal).ToArray();
                steps.Add(new QuestRecord(q.Id, 1, 0, 0, 1, false, false, progress));
            }
            steps.Add(new QuestRecord(q.Id, 1, 0, 0, 1, true, false, q.Conditions.Select(x => (long)x.Goal).ToArray()));
            foreach (var step in steps)
            {
                var ctx = nav.TraceQuest(step, from);
                if (ctx == null) { Count("skip: no trace target"); continue; }
                targets++;
                if (ctx.MapId == from) { Count("found: same field"); continue; }
                if (ctx.MapId == 0) { Count("no route: the target has no field (map 0)"); continue; }
                var path = graph.FindMapPath(from, ctx.MapId);
                if (path == null)
                {
                    bool fromIn = meta.PortalTargets.ContainsKey(from), toIn = meta.PortalTargets.Values.Any(l => l.Contains(ctx.MapId));
                    Count("no route: no map path, " + (!fromIn ? "the start field has no portals in the field table" : !toIn ? "no portal leads to the target field" : "the fields are not connected"));
                    continue;
                }
                var portals = PortalsOf(from);
                if (portals == null) { Count("no route: the field has no xblock"); continue; }
                have[q.Id] = step.Complete ? Status.Completed : Status.Active;     // QuestMaskStatus.Of of the record
                var live = new LivePortals(from, masks, null, id => have.GetValueOrDefault(id));
                live.Attach(portals);
                foreach (var e in portals)
                    live.Apply(new FieldPortalMessage
                    {
                        Mode = 0, Id = (int)e.Number("PortalID"), TargetMap = (int)e.Number("TargetFieldSN"),
                        Visible = e.Bool("IsVisible", true), Enabled = e.Bool("PortalEnable", true),
                    });
                var list = new QuestNavigationPortals();
                list.Watch(live);
                bool Pick(Func<int, bool> shown, out int id)
                {
                    // TraceQuestTarget: the first shown portal whose target is on the path, else the one to the next map
                    id = 0;
                    foreach (var p in live.All) if (shown(p.Id) && path.Contains(p.TargetMap)) { id = p.Id; return true; }
                    int next = graph.GetNextMapOnPath(from, ctx.MapId);
                    foreach (var p in live.All) if (p.TargetMap == next) { id = p.Id; return shown(p.Id); }
                    return false;
                }
                // before: the field's own flags for a fresh character (the xblock's IsVisible, every quest untaken)
                bool Before(int id)
                {
                    var e = portals.First(x => (int)x.Number("PortalID") == id);
                    if (!e.Bool("IsVisible", true)) return false;
                    var own = QuestMaskTable.FromEntity(e.Get("MaskQuestID"), e.Get("MaskQuestState"));
                    return from == 2000499 && id == 2 || !masks.HasPortalMask(from, id, own) || masks.CheckPortal(from, id, own, QuestMaskTable.NoQuests);
                }
                bool now = Pick(list.ShownOf, out int nowId), before = Pick(Before, out _);
                Count(before ? "before: found" : "before: no route");
                if (now) { Count("found: portal shown"); if (!before) maskOpened.Add($"{q.Id} from {from} to {ctx.MapId} portal {nowId}"); continue; }
                bool anyOnPath = live.All.Any(p => path.Contains(p.TargetMap));
                string cause = !anyOnPath ? "no route: no portal of the field on the path" : "no route: portal on the path hidden";
                Count(cause);
                rows.Add($"{q.Id} type {q.Type} from {from} to {ctx.MapId} path {string.Join(">", path)}: {cause}");
            }
        }
        TestContext.WriteLine($"{env}: {targets} targets; " + string.Join("; ", counts.Select(kv => $"{kv.Key} {kv.Value}")));
        TestContext.WriteLine($"{env}: route found now, No Route before ({maskOpened.Count}): " + string.Join(" | ", maskOpened.Take(40)));
        foreach (var r in rows.Take(60)) TestContext.WriteLine($"{env}: {r}");
        unread.Check();
        Assert.That(targets, Is.GreaterThan(500));
        Assert.That(maskOpened, Is.Not.Empty, "targets the quest masks open");
    }
}
