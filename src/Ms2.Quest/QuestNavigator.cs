namespace Ms2.Quest;

/// <summary>
/// CQuestNavigator (questnavigator.cpp): the tracked quest the guide beam points at. It keeps the selected quest
/// (<see cref="Result"/>.QuestId, saved in the game option Etc m_n30), re-traces it each frame
/// (FUN_140c99ee0 -> TraceQuestTarget) and rebuilds <see cref="Context"/>, the targets of every active quest in the
/// current field, after a quest event (m_68).
/// <para>
/// The world is the host's: the field id, the local player's position, the nearest npc / interact object / liftable of an
/// id set (WorldService::FindNearest*), the field's portals and CanShowBeam. Feature 0x77 is taken as on.
/// </para>
/// </summary>
public sealed class QuestNavigator
{
    /// <summary>The nearest object of an id set: its position and distance, or null when none is in the field.</summary>
    public delegate (double X, double Y, double Z, float Dist)? FindNearest(HashSet<int> ids);

    readonly QuestTable table;
    readonly IQuestState quests;
    /// <summary>GetQuestNavigationMap(); null while the map paths are not built (IsPathsBuilt 0).</summary>
    public QuestNavigationMap Map;

    public Func<int> FieldId = () => 0;
    /// <summary>The local player's position (PCBase vfunc_18), null when there is none.</summary>
    public Func<(double X, double Y, double Z)?> PlayerPosition = () => null;
    public FindNearest NearestNpc = _ => null;
    public FindNearest NearestInteract = _ => null;
    public FindNearest NearestLiftable = _ => null;
    /// <summary>GetFieldObjectsByType(6): the field's portals in their order.</summary>
    public Func<IReadOnlyList<TracePortal>> Portals = () => Array.Empty<TracePortal>();
    /// <summary>CanShowBeam (@0x140c9af60): the field state, a local player, not riding without a beam, not hidden.</summary>
    public Func<bool> CanShowBeam = () => false;
    /// <summary>CGameOption Etc m_n30, the tracked quest id: read on NotifyCreateMyPC, written by SelectQuest.</summary>
    public Func<int> LoadTracked = () => 0;
    public Action<int> SaveTracked = _ => { };
    public TraceStrings Strings = TraceStrings.Default;

    /// <summary>m_18: the trace result.</summary>
    public readonly TraceResult Result = new();
    /// <summary>m_70: the targets of the active quests in the current field.</summary>
    public readonly TraceContext Context = new();
    /// <summary>m_10 is loaded (NotifyCompleteMyPC): the frame traces only then.</summary>
    public bool HasBeam { get; private set; }
    /// <summary>m_10's culling: the beam is up.</summary>
    public bool BeamShown { get; private set; }
    /// <summary>m_68: rebuild the context next frame.</summary>
    bool dirty;
    int tracked;
    // TraceQuest's record and context, kept between quest events: the client re-traces each frame, but the trace reads only
    // the record (changed by the quest events), the field and the map, so a frame between events gets the same context.
    // A quest event bumps the generation; a cache of an older one is traced again.
    int traceGen;
    readonly TraceCache frameCache = new();
    // the quest guide's traces of the quests it lists (UIQuestGuideDialog::GetNavigation), one cache each
    readonly Dictionary<int, TraceCache> questCaches = new();

    sealed class TraceCache
    {
        public int Gen = -1, Quest = -1, Field;
        public bool NaviUsed;
        public QuestNavigationMap Map;
        public QuestRecord Record;
        public TraceContext Context;
        public List<int> Path;      // FindMapPath(current, context field) for a target in another field, with its second field
        public int Next;
        // the last distance text by its value bucket, so an unchanged distance makes no new string
        public int DistanceKey = int.MinValue;
        public string DistanceText;
        public TraceStrings DistanceStrings;
    }

    public QuestNavigator(QuestTable table, IQuestState quests)
    {
        this.table = table;
        this.quests = quests;
    }

    /// <summary>CQuest::GetTrackingState (questmanager_1.cpp:203-207, questdata.cpp:1693-1701): a forced quest or a field quest (type 8) is
    /// always tracked, else the record's flag.</summary>
    int TrackingState(QuestRecord r) => table.ForceRegist(r.Id) ? 1 : r.Tracking;

    bool UseNavi(int questId) => table.Quest(questId) is { UseNavi: true };

    public bool IsSelected(int questId) => Result.QuestId == questId;

    /// <summary>SelectQuest (@0x140c9a420).</summary>
    public void SelectQuest(int questId)
    {
        traceGen++;
        Result.Clear();
        Result.QuestId = questId;
        if (tracked != questId) { tracked = questId; SaveTracked(questId); }
    }

    /// <summary>
    /// UIQuestEventDispatcher::vfunc_1 (@0x141aa88e0) for the navigator, the start of a quest: quest types 3, 4, 5, 7 and 10
    /// (the mission classes CreateQuestByType makes, @0x1416ca9d0) go to listener slots 8 to 12, which CQuestNavigator
    /// does not override; every other type reaches <see cref="OnQuestAccepted"/>.
    /// </summary>
    public void OnQuestStarted(QuestRecord q)
    {
        if (MissionType(q.Id)) return;
        OnQuestAccepted(q);
    }

    /// <summary>The quest types the dispatcher's vfunc_1 / _2 / _3 send to listener slots 8 to 12 (uiquesteventlistener.cpp:222-320),
    /// none of which CQuestNavigator overrides.</summary>
    bool MissionType(int questId) => table.Quest(questId)?.Type is 3 or 4 or 5 or 7 or 10;

    /// <summary>
    /// UIQuestEventDispatcher::vfunc_2 (@0x141aa8a30) for the navigator, a quest rewarded (OnQuest mode 4,
    /// questmanager_2.cpp:1034-1049): the mission types go to slots 8 to 12 and change nothing here; every other type reaches
    /// vfunc_o178_2 (@0x140c99d20, questnavigator.cpp:171-176), which drops the quest from the beam.
    /// </summary>
    public void OnQuestRewarded(int questId)
    {
        if (MissionType(questId)) return;
        OnQuestDropped(questId);
    }

    /// <summary>UIQuestEventDispatcher::vfunc_3 (@0x141aa8b70) for the navigator, a quest's progress (OnQuest mode 3,
    /// questmanager_2.cpp:1023-1033, and UpdateQuestProgress :1416): only the types outside slots 8 to 12 reach
    /// vfunc_o178_3.</summary>
    public void OnQuestProgressed(int questId)
    {
        if (MissionType(questId)) return;
        OnQuestProgress();
    }

    /// <summary>vfunc_o178_1 (@0x140c99c40): a quest was accepted or changed; with none selected, a tracked navi quest is.</summary>
    public void OnQuestAccepted(QuestRecord q)
    {
        dirty = true; traceGen++;
        if (IsSelected(0) && TrackingState(q) != 0 && UseNavi(q.Id)) SelectQuest(q.Id);
    }

    /// <summary>vfunc_o178_2 (@0x140c99d20) and vfunc_o178_5 (@0x140c99da0, questnavigator.cpp:185-190, a quest given up or
    /// expired, for every type): the quest is dropped from the beam.</summary>
    public void OnQuestDropped(int questId)
    {
        dirty = true; traceGen++;
        if (IsSelected(questId)) SelectQuest(0);
    }

    /// <summary>vfunc_o178_3 (@0x140c99d80) and vfunc_o178_7 (@0x140c99e00, questnavigator.cpp:193-196, a quest result for every
    /// type, also the mode 5 removal): the context is rebuilt and the selection is kept.</summary>
    public void OnQuestProgress() { dirty = true; traceGen++; }

    /// <summary>vfunc_o178_6 (@0x140c99be0): the selected quest is dropped when it is no longer tracked.</summary>
    public void OnQuestTracking(QuestRecord q)
    {
        traceGen++;
        if (IsSelected(q.Id) && TrackingState(q) == 0) SelectQuest(0);
    }

    /// <summary>OnCreateMyPC (@0x140c9a0e0): restore the tracked quest from the option when it is still tracked.</summary>
    public void OnCreateMyPc()
    {
        traceGen++;
        Result.Clear();
        Result.QuestId = 0;
        tracked = LoadTracked();
        if (quests.Get(tracked) is { } q && TrackingState(q) != 0) Result.QuestId = tracked;
    }

    /// <summary>OnCompleteMyPC (@0x140c9a1c0): the beam is made (culled) and the context rebuilt.</summary>
    public void OnCompleteMyPc()
    {
        HasBeam = true;
        BeamShown = false;
        RebuildTraceContext();
    }

    /// <summary>
    /// RebuildTraceContext (@0x140c9ac80): the targets in the current field of every active quest of m_quests20
    /// (GetQuestsFiltered(1, 11, -1)). The mission quests (types 3, 4, 5, 7 and 10) are kept in their own maps and give no
    /// target here (<see cref="QuestCommon.InMainQuestMap"/>).
    /// </summary>
    public void RebuildTraceContext()
    {
        Context.NpcIds.Clear();
        Context.InteractIds.Clear();
        Context.LiftableIds.Clear();
        if (Map == null) return;
        int field = FieldId();
        foreach (var r in quests.Records)
            if (r.State == 1 && QuestCommon.InMainQuestMap(table.Quest(r.Id))) Map.AddFieldTargets(r, field, Context);
    }

    /// <summary>FUN_140c99ee0, each frame: re-trace the selected quest while the beam exists, then the context when dirty.</summary>
    public void Frame()
    {
        if (PlayerPosition() == null) return;
        if (HasBeam)
        {
            Result.Clear();
            int failed = TraceQuestTarget();
            BeamShown = failed == 0 && CanShowBeam();
        }
        if (dirty)
        {
            dirty = false;
            RebuildTraceContext();
        }
    }

    /// <summary>
    /// TraceQuestTarget (@0x140c9a4c0) of the selected quest into <see cref="Result"/>: 0 with it filled, 1 when the quest
    /// cannot be navigated, 2 while the paths are not built. Same field: the nearest npc (kind 2 once the quest is complete),
    /// interact object or liftable, the closest kind winning (ties keep the earlier). Another field: the first shown portal
    /// whose target is on the path, else the first portal to the next field on it when that is shown.
    /// </summary>
    public int TraceQuestTarget() => Trace(Result, frameCache);

    /// <summary>
    /// TraceQuestTarget (@0x140c9a4c0) of <paramref name="result"/>'s quest (m_18), as UIQuestGuideDialog::GetNavigation
    /// (@0x141aaf150) calls it for each quest it lists with a fresh result. Each quest keeps its own trace cache, so these
    /// calls leave the selected quest's frame trace as it is.
    /// </summary>
    public int TraceQuestTarget(TraceResult result)
    {
        if (!questCaches.TryGetValue(result.QuestId, out var cache))
        {
            if (questCaches.Count >= 64) questCaches.Clear();        // quests long gone from the guide
            questCaches[result.QuestId] = cache = new TraceCache();
        }
        return Trace(result, cache);
    }

    int Trace(TraceResult result, TraceCache cache)
    {
        if (Map == null)
        {
            result.DistanceText = Strings.Initializing;
            return 2;
        }
        int questId = result.QuestId;
        if (cache.Quest != questId)                     // the table's SortedDictionary lookup allocates on .NET 8
        {
            (cache.Quest, cache.NaviUsed) = (questId, UseNavi(questId));
            cache.Gen = -1;
        }
        if (!cache.NaviUsed) return 1;
        int current = FieldId();
        if (cache.Gen != traceGen || cache.Field != current || cache.Map != Map)
        {
            (cache.Gen, cache.Field, cache.Map) = (traceGen, current, Map);
            cache.Record = quests.Get(questId);
            cache.Context = Map.TraceQuest(cache.Record, current);
            cache.Path = cache.Context != null && cache.Context.MapId != current ? Map.Graph.FindMapPath(current, cache.Context.MapId) : null;
            cache.Next = cache.Path is { Count: > 1 } ? cache.Path[1] : 0;     // GetNextMapOnPath over the same path
        }
        var record = cache.Record;
        var context = cache.Context;
        if (context == null) return 1;
        int failed = 1;
        if (context.MapId == current)
        {
            float best = float.MaxValue;
            if (NearestNpc(context.NpcIds) is { } n) Take(n, record.Complete ? TraceKind.NpcDone : TraceKind.Npc);
            if (NearestInteract(context.InteractIds) is { } i) Take(i, TraceKind.InteractObject);
            if (NearestLiftable(context.LiftableIds) is { } l) Take(l, TraceKind.Liftable);

            void Take((double X, double Y, double Z, float Dist) hit, TraceKind kind)
            {
                failed = 0;
                if (!(hit.Dist < best)) return;
                best = hit.Dist;
                result.Kind = kind;
                (result.X, result.Y, result.Z) = (hit.X, hit.Y, hit.Z);
            }
        }
        else if (cache.Path is { } path)
        {
            var portals = Portals();
            bool found = false;
            for (int k = 0; k < portals.Count; k++)
            {
                var p = portals[k];
                if (!p.Shown || !path.Contains(p.TargetField)) continue;
                SetPortal(p);
                found = true;
                break;
            }
            if (!found)
            {
                int next = cache.Next;
                if (next != 0)
                    for (int k = 0; k < portals.Count; k++)
                        if (portals[k] is var p && p.TargetField == next)
                        {
                            // FindPortalByDestMap: the first portal to the field, then IsShown
                            if (p.Shown) SetPortal(p);
                            break;
                        }
            }

            void SetPortal(TracePortal p)
            {
                result.Kind = TraceKind.Portal;
                (result.X, result.Y, result.Z) = (p.X, p.Y, p.Z);
                failed = 0;
            }
        }
        if (failed == 0 && PlayerPosition() is { } me)
        {
            var target = (result.X, result.Y, result.Z);
            result.BeamYawDeg = QuestTrace.BeamYaw(me, target);
            result.DistanceText = DistanceText(QuestTrace.Distance(me, target), cache);
            result.Context = context;
        }
        return failed;
    }

    /// <summary><see cref="QuestTrace.DistanceText"/>, the string made again only when its number or the strings change.</summary>
    string DistanceText(double dist, TraceCache cache)
    {
        int n = (int)dist;
        int key = n > 100000 ? -1 - n / 100000 : n >= 100 && n < 100000 ? n / 100 : 0;
        if (key != cache.DistanceKey || !ReferenceEquals(Strings, cache.DistanceStrings))
        {
            (cache.DistanceKey, cache.DistanceStrings) = (key, Strings);
            cache.DistanceText = QuestTrace.DistanceText(dist, Strings);
        }
        return cache.DistanceText;
    }
}
