using System.Linq;
// Layouts from the restored client's CQuestManager::OnQuest (questmanager_2.cpp:942) and CQuest::Init/DecodeStart/DecodeProgress/Complete (questmanager_1.cpp:127, 389-425),
// checked against the server fork's QuestPacket writers (Maple2.Server.Game/Packets/QuestPacket.cs, Quest.WriteTo).
using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

/// <summary>CQuest state values: 1 started, 2 completed (rewarded); 3 is the untaken default of a fresh CQuest (m_state(3)).</summary>
public enum QuestStateValue { Untaken = 3, Started = 1, Completed = 2 }

/// <summary>One quest as the client keeps it: CQuest::Init(id, state), Set68 (the completion count), start and complete time, tracking flag, per-condition progress.</summary>
public sealed class QuestRecord {
    public int Id; public int State; public int CompletionCount; public long StartTime, CompleteTime; public bool Tracked;
    public long[] Progress = Array.Empty<long>();
    /// <summary>CQuest m_trackedValue (0x70, 0 from the ctor, questmanager_1.cpp:97): the quest's end was reported to the server
    /// (<see cref="QuestExpiredRequest"/>). A new start or a new quest list makes a new record, so it can be reported again.</summary>
    public bool ExpiryReported;
}

/// <summary>A decoded Inbound 0x52 packet (one per OnQuest mode). Unread modes are kept as <see cref="Other"/> with the mode number.</summary>
public abstract record QuestMessage {
    /// <summary>Mode 0x16: every quest the character has (id, state, completion count, start, complete, tracking, then a count and progress ints each).
    /// <see cref="Skipped"/>: the ids the client could not create (no quest data), whose progress it then does not read, so the records after
    /// one are misread; <see cref="Overrun"/>: the reads ran past the packet's end (the client's handler stops there).</summary>
    public sealed record Load(IReadOnlyList<QuestRecord> Quests) : QuestMessage {
        public IReadOnlyList<int> Skipped { get; init; } = Array.Empty<int>();
        public bool Overrun { get; init; }
    }
    /// <summary>Mode 0x17: the pinned (loaded) quest ids.</summary>
    public sealed record Pinned(IReadOnlyList<int> Ids) : QuestMessage;
    /// <summary>Mode 0x15: i32 group, i32 refresh count; the client clears all its quest lists (the server sends it as exploration progress before the states).</summary>
    public sealed record Reset(int Group, int RefreshCount) : QuestMessage;
    /// <summary>Mode 2: quest taken. i32 id, i64 start time, u8 tracking, i32 count + progress ints (DecodeStart).</summary>
    public sealed record Start(int Id, long StartTime, bool Tracked, IReadOnlyList<long> Progress) : QuestMessage;
    /// <summary>Mode 3: i32 id, i32 count + progress ints (DecodeProgress; state forced to 1).</summary>
    public sealed record Update(int Id, IReadOnlyList<long> Progress) : QuestMessage;
    /// <summary>Mode 4: i32 id, i32 completion count, i64 complete time (state becomes 2).</summary>
    public sealed record Complete(int Id, int CompletionCount, long CompleteTime) : QuestMessage;
    /// <summary>Mode 5: i32 id, i32 result; result 0 removes the quest.</summary>
    public sealed record Result(int Id, int ResultCode) : QuestMessage;
    /// <summary>Mode 6: i32 id; the quest is removed (abandon).</summary>
    public sealed record Abandon(int Id) : QuestMessage;
    /// <summary>Mode 7: i32 count + ids; each is removed with the expired notice.</summary>
    public sealed record Expired(IReadOnlyList<int> Ids) : QuestMessage;
    /// <summary>Mode 9: i32 id, u8 tracking.</summary>
    public sealed record Tracking(int Id, bool Tracked) : QuestMessage;
    /// <summary>Mode 0: i32 error code (ShowQuestErrorMessage).</summary>
    public sealed record Error(int Code) : QuestMessage;
    /// <summary>Mode 1: i32 npc id, i32 count + quest ids (the quests an npc offers).</summary>
    public sealed record Talk(int NpcId, IReadOnlyList<int> Ids) : QuestMessage;
    /// <summary>Modes 0x1f / 0x20: u8 drop flag, i32 count + ids (daily / weekly reputation counts; drop removes the type-9 quests of state 2 / 3).</summary>
    public sealed record Counts(bool Weekly, bool Drop, IReadOnlyList<int> Ids) : QuestMessage;
    /// <summary>Mode 0x12: i32 npc id, i32 target object, i32 request tick — the quest summon portal (questmanager_2.cpp:1125-1128:
    /// the client looks the target object up among the field's portals and highlights it with the common resource's portal effect,
    /// once as a one-shot effect at the portal, <c>QuestSummonPortalEffect</c>, and raises the guide trigger 0x1a).</summary>
    public sealed record SummonPortal(int NpcId, int TargetObject, int RequestTick) : QuestMessage;
    /// <summary>Mode 0x1a: i32 group, the exploration round last rewarded (questmanager_2.cpp:1108: m_group, then the world map's
    /// UpdateFieldMission and the round's reward notice).</summary>
    public sealed record ExplorationReward(int Group) : QuestMessage;
    /// <summary>Mode 0x1e, no body: the daily reset of the field quests (questmanager_2.cpp:1142-1144, RemoveQuestsByTypeAndState(8, 2, 0):
    /// every type 8 quest whose repeatable value is 2 is removed, grouped ones too) and the quest dialogs reload.</summary>
    public sealed record ResetDailyField : QuestMessage;
    /// <summary>Mode 0x26, no body: every quest of the type 10 list is removed (questmanager_2.cpp:1172-1180).</summary>
    public sealed record DropType10 : QuestMessage;
    /// <summary>Modes 0x22 (accept all) and 0x23 (complete all), u16 alliance: the server has done the alliance dialog's request for
    /// every quest (questmanager_2.cpp:1159-1171). Nothing of the book changes with it; the dialog closes and a side popup tells it.</summary>
    public sealed record AllianceAll(bool Completed, int Alliance) : QuestMessage;
    /// <summary>Mode 0x19, i64 the server's time: the daily reset of the daily missions (questmanager_2.cpp:1083-1107), the quests of
    /// type 3: every daily pick (guide type 3 and 4) is removed, and a mission point quest (5) whose week has ended by then
    /// (NextWeekdayStart(6) of its start time), whatever their state.</summary>
    public sealed record ResetDailyMissions(long Now) : QuestMessage;
    /// <summary>Modes the quest book does not apply.</summary>
    public sealed record Other(int Mode) : QuestMessage;

    /// <summary>i32 count, then the ids; a count the packet cannot hold sizes nothing (the read ends the packet).</summary>
    static IReadOnlyList<int> IdList(ByteReader r) { int n = r.ReadInt(); var l = new List<int>(Math.Clamp(n, 0, r.Available / 4)); for (int i = 0; i < n; i++) l.Add(r.ReadInt()); return l; }
    /// <summary>i32 count, then that many i32 progress values. The client reads them one at a time (questmanager_2.cpp:976-980), so a
    /// count misread from the wrong offset only reads until the packet ends; nothing is sized by it up front.</summary>
    static long[] Prog(ByteReader r) {
        int n = r.ReadInt();
        var a = new List<long>(Math.Clamp(n, 0, r.Available / 4));
        for (int i = 0; i < n; i++) a.Add(r.ReadInt());
        return a.ToArray();
    }

    public static QuestMessage Read(ByteReader r) => Read(r, null);

    /// <summary>
    /// <paramref name="hasQuestData"/>: whether the client's quest data has the id (GetQuestData). Mode 0x16 then reads as OnQuest does
    /// (questmanager_2.cpp:959): CreateQuestByType gives no quest for an id without data (FUN_14074bc90 returns type 11), and the
    /// progress count and ints are read only inside the quest's Init branch, so every record after such an id is read from the wrong
    /// offset. Null: every id counts as known.
    /// </summary>
    public static QuestMessage Read(ByteReader r, Func<int, bool> hasQuestData) {
        int mode = r.ReadByte();
        switch (mode) {
            case 0: return new Error(r.ReadInt());
            case 1: { int npc = r.ReadInt(); return new Talk(npc, IdList(r)); }
            case 2: { int id = r.ReadInt(); long t = r.ReadLong(); bool tr = r.ReadByte() != 0; return new Start(id, t, tr, Prog(r)); }
            case 3: { int id = r.ReadInt(); return new Update(id, Prog(r)); }
            case 4: return new Complete(r.ReadInt(), r.ReadInt(), r.ReadLong());
            case 5: return new Result(r.ReadInt(), r.ReadInt());
            case 6: return new Abandon(r.ReadInt());
            case 7: return new Expired(IdList(r));
            case 9: return new Tracking(r.ReadInt(), r.ReadByte() != 0);
            case 0x15: return new Reset(r.ReadInt(), r.ReadInt());
            case 0x12: return new SummonPortal(r.ReadInt(), r.ReadInt(), r.ReadInt());
            case 0x16: {
                int n = r.ReadInt(); var l = new List<QuestRecord>(); var skipped = new List<int>(); bool overrun = false;
                try {
                    for (int i = 0; i < n; i++) {
                        var q = new QuestRecord { Id = r.ReadInt(), State = r.ReadInt(), CompletionCount = r.ReadInt(), StartTime = r.ReadLong(), CompleteTime = r.ReadLong(), Tracked = r.ReadByte() != 0 };
                        if (hasQuestData != null && !hasQuestData(q.Id)) { skipped.Add(q.Id); continue; }
                        q.Progress = Prog(r); l.Add(q);
                    }
                } catch (Exception) when (hasQuestData != null) { overrun = true; }   // CInPacket throws past the end; the quests added so far stay
                return new Load(l) { Skipped = skipped, Overrun = overrun };
            }
            case 0x17: return new Pinned(IdList(r));
            case 0x19: return new ResetDailyMissions(r.ReadLong());
            case 0x1a: return new ExplorationReward(r.ReadInt());
            case 0x1e: return new ResetDailyField();
            case 0x22: case 0x23: return new AllianceAll(mode == 0x23, (ushort) r.ReadShort());
            case 0x26: return new DropType10();
            case 0x1f: case 0x20: { bool drop = r.ReadByte() != 0; return new Counts(mode == 0x20, drop, IdList(r)); }
            default: return new Other(mode);
        }
    }
}

/// <summary>
/// The quest state a live session builds from the quest packets, the client's CQuestManager lists as far as the quest log needs them.
/// Apply each decoded message in arrival order; <see cref="Changed"/> fires after every message that altered the book.
/// </summary>
public sealed class QuestBook {
    readonly Dictionary<int, QuestRecord> quests = new();
    readonly HashSet<int> pinned = new(), daily = new(), weekly = new();
    public IReadOnlyCollection<QuestRecord> All => quests.Values;
    public IReadOnlyCollection<int> Pinned => pinned;
    public IReadOnlyCollection<int> DailyCounts => daily;
    public IReadOnlyCollection<int> WeeklyCounts => weekly;
    public int Group { get; private set; }
    public int RefreshCount { get; private set; }
    /// <summary>Clears every cached quest record, pinned/daily/weekly set and counters (full session reset on return to login).</summary>
    public void Clear() {
        quests.Clear();
        pinned.Clear();
        daily.Clear();
        weekly.Clear();
        Group = 0;
        RefreshCount = 0;
    }

    /// <summary>CQuestManager::ResetRefreshCount (@0x1416ca830, questmanager_2.cpp:766), on the daily reset packet: the refresh count back to 0.</summary>
    public void ResetRefreshCount() => RefreshCount = 0;
    /// <summary>CQuestManager::SendQuestMode15 (questmanager_2.cpp:1779): m_refreshCount++ before sending mode 0xf.</summary>
    public void IncrementRefreshCount() => RefreshCount++;
    public QuestRecord Get(int id) => quests.TryGetValue(id, out var q) ? q : null;
    /// <summary>Raised after a message changed the book; the argument is the quest id, or 0 when the whole book changed.</summary>
    public event Action<int> Changed;
    /// <summary>The server's error code of the last mode 0 packet, and the quests an npc offered in the last mode 1 packet.</summary>
    public event Action<int> ErrorReceived;
    public event Action<int, IReadOnlyList<int>> NpcOffer;
    /// <summary>After <see cref="Changed"/> for OnQuest mode 2 (a quest the server started): UIQuestEventListener slot 1.</summary>
    public event Action<int> Started;
    /// <summary>After <see cref="Changed"/> for OnQuest mode 3 on a known quest (its progress): UIQuestEventListener slot 3.</summary>
    public event Action<int> ProgressUpdated;
    /// <summary>
    /// OnQuest mode 3 on a known quest, before <see cref="Changed"/>: CQuest::DecodeProgress (@0x1416c7a60) compares each decoded
    /// count with the one the quest held, shows the changed counts' progress lines and plays the progress sound. The arguments are
    /// the quest id and the counts it held before the packet (a copy; empty when it held none).
    /// </summary>
    public event Action<int, long[]> ProgressDecoded;
    /// <summary>
    /// OnQuest mode 7, once for each known id before it is removed (questmanager_2.cpp:1062-1070): CQuest::ShowExpired
    /// (@0x1416c7c40), the notice of a quest whose time ran out. Mode 6 (a given up quest) raises none.
    /// </summary>
    public event Action<int> Expired;
    /// <summary>After <see cref="Changed"/> for OnQuest mode 4 on a known quest (its reward, questmanager_2.cpp:1035-1044):
    /// UIQuestEventDispatcher::vfunc_2 (@0x141aa8a30), which calls UIQuestEventListener slot 2 for the quest types without a
    /// slot of their own.</summary>
    public event Action<int> Rewarded;
    /// <summary>After <see cref="Changed"/> for OnQuest mode 5, known quest or not (questmanager_2.cpp:1047-1054):
    /// UIQuestEventDispatcher::vfunc_7 (@0x141aa8e60), UIQuestEventListener slot 7 with the id and the result.</summary>
    public event Action<int, int> ResultReceived;
    /// <summary>After <see cref="Changed"/> for OnQuest mode 6 on a known quest, and mode 7 for each known id
    /// (questmanager_2.cpp:1058-1074): UIQuestEventDispatcher::vfunc_5 (@0x141aa8d40), UIQuestEventListener slot 5.</summary>
    public event Action<int> Removed;
    /// <summary>After <see cref="Changed"/> for OnQuest mode 9 on a known quest (questmanager_2.cpp:1076-1082):
    /// UIQuestEventDispatcher::vfunc_6 (@0x141aa8dd0), UIQuestEventListener slot 6.</summary>
    public event Action<int> TrackingChanged;
    /// <summary>After <see cref="Changed"/> for OnQuest mode 0x16 (the quest list), mode 0x1e (the daily field quests) and modes
    /// 0x1f / 0x20 with the drop byte: CloseQuestDialogs (@0x1416d37c0, questmanager_2.cpp:988 and :2303), which asks the quest
    /// tracker for a rebuild (UIQuestGuideDialog FUN_141aacf20), closes the quest log and the world map and clears the npc
    /// talk popup's opened quests. No other mass change (0x15 reset, 0x17 pinned, 0x19, 0x1a, 0x26) calls it.</summary>
    public event Action Reloaded;
    /// <summary>
    /// The client's CQuest object for this quest is freed or replaced without a RemoveQuest: an entry of the mode 0x16 list
    /// (CreateQuestByType then AddQuest, whose SetAt replaces the old object, questmanager_2.cpp:959-981 and :843-856), or a
    /// quest that a reset drops (modes 0x19, 0x1e, 0x1f, 0x20 and 0x26). Per-object state (a story quest's m_7c) goes with it;
    /// other quests keep theirs.
    /// </summary>
    public event Action<int> Dropped;
    /// <summary>After OnQuest mode 0x1a set <see cref="Group"/> (questmanager_2.cpp:1108-1111): the open world map's
    /// UpdateFieldMission (@0x141b5be10).</summary>
    public event Action ExplorationRewarded;
    /// <summary>Modes 0x22 and 0x23 (<see cref="QuestMessage.AllianceAll"/>): whether it was complete all, and the alliance.</summary>
    public event Action<bool, int> AllianceAllDone;

    /// <summary>CountCompletedQuests80 (@0x1416d0150, questmanager_2.cpp:1589): the quests of m_quests80, the field missions
    /// (questType 4, AddQuest :848), in state 2. 0 without <see cref="QuestInfo"/>.</summary>
    public int CompletedFieldMissions() {
        if (QuestInfo == null) return 0;
        int n = 0;
        foreach (var q in quests.Values) if (q.State == 2 && QuestInfo(q.Id) is { Type: 4 }) n++;
        return n;
    }

    /// <summary>Per-quest table data the client reads from the quest XML: basic questType, basic repeatable, require groupID and
    /// guide guideType (3 and 4 the daily picks, 5 the mission points; 0 none).</summary>
    public readonly record struct QuestInfoRow(int Type, int Repeatable, int GroupId, int GuideType = 0);
    /// <summary>Quest table lookup (null row = quest not in the table). Without it the count packets only replace the count sets.</summary>
    public Func<int, QuestInfoRow?> QuestInfo { get; set; }

    /// <summary>NextWeekdayStart (timeutil.cpp @0x14086b190) in the client's time zone: the weekday (1 Sunday .. 7 Saturday) and the
    /// time; the start of the next such day. Without it a reset keeps the mission point quests.</summary>
    public Func<int, long, long> NextWeekdayStart { get; set; }
    /// <summary>After <see cref="Changed"/> for OnQuest mode 0x19 (<see cref="QuestMessage.ResetDailyMissions"/>): DAT_143abdf50 = 7
    /// (questmanager_2.cpp:1107), the daily mission window's refresh of its bar, list and counts.</summary>
    public event Action DailyMissionsReset;

    /// <summary>One condition of a quest as the recount reads it: CConditionCommonData m_nType, m_nGoal, the first value of m_code
    /// (GetFirstValue) and all of its ids.</summary>
    public readonly record struct ConditionRow(int Type, long Goal, long FirstCode, IReadOnlyList<long> Ids);
    /// <summary>The quest's conditions in order (null = quest not in the table); the progress counts are indexed the same way.
    /// Without it the book keeps every server count, as before.</summary>
    public Func<int, IReadOnlyList<ConditionRow>> ConditionsOf { get; set; }

    /// <summary>IsConditionTypeCounted (@0x14029f3b0): item_exist (3), item_inven (4), meso_donation (0x49) and equip_exist (0xad)
    /// are counted by the client from its own item, meso and worn item state, never by the server.</summary>
    public static bool IsConditionTypeCounted(int type) => type is not (3 or 4 or 0x49 or 0xad);

    /// <summary>CQuestManager::FUN_1416d3af0 (@0x1416d3af0, questmanager_2.cpp:2308-2327), equip_exist's count: the distinct item ids
    /// of <paramref name="ids"/> among the worn items (CEquipment::CollectShownItems, every layer: the gear and the outfit layer),
    /// skipping an item whose CItem m_d4 is set (FUN_140529620, <see cref="EquipItem.HeaderFlagD4"/>). No allocation.</summary>
    public static int WornCount(IReadOnlyList<long> ids, IReadOnlyList<EquipItem> gear, IReadOnlyList<EquipItem> outfit) {
        if (ids == null || ids.Count == 0) return 0;
        int n = 0, total = (gear?.Count ?? 0) + (outfit?.Count ?? 0);
        for (int i = 0; i < total; i++) {
            var e = WornAt(gear, outfit, i);
            if (e == null || e.HeaderFlagD4 || !HasId(ids, e.Id)) continue;
            bool seen = false;
            for (int j = 0; j < i && !seen; j++)
                seen = WornAt(gear, outfit, j) is { HeaderFlagD4: false } o && o.Id == e.Id;
            if (!seen) n++;
        }
        return n;
    }

    /// <summary>Whether any of <paramref name="items"/> is worn: <see cref="WornCount"/> over the quest data's equipment list is not 0
    /// (CQuestManager::vfunc_o10_20, questmanager_2.cpp, the require of CanAcceptQuest). No allocation.</summary>
    public static bool WearsAny(uint[] items, IReadOnlyList<EquipItem> gear, IReadOnlyList<EquipItem> outfit) {
        if (items == null || items.Length == 0) return false;
        int total = (gear?.Count ?? 0) + (outfit?.Count ?? 0);
        for (int i = 0; i < total; i++) {
            var e = WornAt(gear, outfit, i);
            if (e == null || e.HeaderFlagD4) continue;
            for (int k = 0; k < items.Length; k++) if (items[k] == e.Id) return true;
        }
        return false;
    }

    static EquipItem WornAt(IReadOnlyList<EquipItem> gear, IReadOnlyList<EquipItem> outfit, int i) {
        int g = gear?.Count ?? 0;
        return i < g ? gear[i] : outfit[i - g];
    }

    static bool HasId(IReadOnlyList<long> ids, long id) {
        for (int i = 0; i < ids.Count; i++) if (ids[i] == id) return true;
        return false;
    }

    /// <summary>After a recount raised a condition's count with <c>silent</c> 0 (UpdateQuestProgress, questmanager_2.cpp:1418-1425):
    /// CQuest::ShowProgress for the quest id and condition index, the progress or complete sound, the guide trigger 0x1d.</summary>
    public event Action<int, int> ProgressRecounted;

    /// <summary>
    /// CQuestManager::UpdateQuestProgress (@0x1416cef90, questmanager_2.cpp:1377-1429). For each quest in state 1 and each of its
    /// conditions of an uncounted type (<see cref="IsConditionTypeCounted"/>): <paramref name="have"/> is the client's own count
    /// (inventory item count, meso balance, worn item ids). When it differs from the held count the count becomes it, unless the
    /// condition is already complete and the count would rise (:1412); each change is UIQuestEventListener slot 3
    /// (<see cref="Changed"/>, <see cref="ProgressUpdated"/>), and with <paramref name="silent"/> false a rise also raises
    /// <see cref="ProgressRecounted"/>. Returns whether any count changed.
    /// </summary>
    public bool Recount(Func<ConditionRow, long> have, bool silent) {
        if (ConditionsOf == null || have == null) return false;
        bool any = false;
        foreach (var q in quests.Values.ToList()) {
            if (q.State != 1 || q.Progress == null || ConditionsOf(q.Id) is not { } conds) continue;
            for (int i = 0; i < conds.Count && i < q.Progress.Length; i++) {
                var c = conds[i];
                if (IsConditionTypeCounted(c.Type)) continue;
                long now = have(c), held = q.Progress[i];
                if (held == now) continue;
                if (held >= c.Goal && now > held) continue;   // IsConditionComplete and a rise (:1412)
                q.Progress[i] = now; any = true;
                Changed?.Invoke(q.Id); ProgressUpdated?.Invoke(q.Id);
                if (!silent && now > held) ProgressRecounted?.Invoke(q.Id, i);
            }
        }
        return any;
    }

    /// <summary>CQuest::DecodeProgress (@0x1416c7a60, questmanager_1.cpp:403-417): each sent count is stored only when its index has a
    /// condition (:409) of a counted type (:410), through SetProgress, which ignores an index past the quest's counts (:151-155).
    /// So the quest keeps its count array: the uncounted conditions keep what the client counted itself, an index past the
    /// condition list or past the array keeps its count, and a shorter packet leaves the rest as they were.
    /// <paramref name="held"/> is the quest's counts before the packet. Without the condition table the sent counts are taken.</summary>
    long[] KeepUncounted(int id, long[] held, long[] sent) {
        if (ConditionsOf == null || held == null || ConditionsOf(id) is not { } conds) return sent;
        var kept = (long[])held.Clone();
        for (int i = 0; i < sent.Length && i < conds.Count && i < kept.Length; i++)
            if (IsConditionTypeCounted(conds[i].Type)) kept[i] = sent[i];
        return kept;
    }

    /// <summary>CQuest::Init (questmanager_1.cpp:127-136) sizes the counts with one zero per condition of the quest data, and SetProgress
    /// (:151-155) takes a sent count only for an index inside that array (DecodeStart :392-396, OnQuest mode 0x16 :975-979). A quest
    /// sent with fewer counts than conditions therefore keeps zeroes for the rest, which Update and Recount then fill. Without the
    /// condition table the sent counts are kept as they came.</summary>
    long[] InitProgress(int id, IReadOnlyList<long> sent) {
        if (ConditionsOf?.Invoke(id) is not { } conds) return sent?.ToArray() ?? Array.Empty<long>();
        var a = new long[conds.Count];
        for (int i = 0; sent != null && i < sent.Count && i < a.Length; i++) a[i] = sent[i];
        return a;
    }

    /// <summary>Modes 6 and 7 call RemoveQuest(id, 0) (questmanager_2.cpp:861-878, 1058-1075); a rewarded quest (state 2) stays in the
    /// book then, unless forced. Returns whether the quest left the book; the notices still fire for the id as the client's do.</summary>
    bool RemoveUnlessRewarded(int id) {
        if (!quests.TryGetValue(id, out var q)) return false;
        if (q.State == 2) return true;
        return quests.Remove(id);
    }

    public void Apply(QuestMessage m) {
        switch (m) {
            case QuestMessage.Reset x: quests.Clear(); pinned.Clear(); Group = x.Group; RefreshCount = x.RefreshCount; Changed?.Invoke(0); break;
            case QuestMessage.Load x:
                foreach (var q in x.Quests) { q.Progress = InitProgress(q.Id, q.Progress); quests[q.Id] = q; }
                Changed?.Invoke(0);
                foreach (var q in x.Quests) Dropped?.Invoke(q.Id);
                Reloaded?.Invoke();
                break;
            case QuestMessage.Pinned x: foreach (int id in x.Ids) pinned.Add(id); Changed?.Invoke(0); break;
            case QuestMessage.Start x: quests[x.Id] = new QuestRecord { Id = x.Id, State = 1, StartTime = x.StartTime, Tracked = x.Tracked, Progress = InitProgress(x.Id, x.Progress) }; Changed?.Invoke(x.Id); Started?.Invoke(x.Id); break;
            case QuestMessage.Update x:
                if (quests.TryGetValue(x.Id, out var u)) {
                    var before = u.Progress.ToArray();
                    u.State = 1; u.Progress = KeepUncounted(x.Id, before, x.Progress.ToArray());
                    ProgressDecoded?.Invoke(x.Id, before);
                    Changed?.Invoke(x.Id); ProgressUpdated?.Invoke(x.Id);
                }   // an unknown id returns early in OnQuest
                break;
            case QuestMessage.Complete x:
                if (quests.TryGetValue(x.Id, out var c)) { c.State = 2; c.CompletionCount = x.CompletionCount; c.CompleteTime = x.CompleteTime; Changed?.Invoke(x.Id); Rewarded?.Invoke(x.Id); }
                break;
            case QuestMessage.Result x: if (x.ResultCode == 0 && quests.Remove(x.Id)) Changed?.Invoke(x.Id); ResultReceived?.Invoke(x.Id, x.ResultCode); break;
            case QuestMessage.Abandon x: if (RemoveUnlessRewarded(x.Id)) { Changed?.Invoke(x.Id); Removed?.Invoke(x.Id); } break;
            case QuestMessage.Expired x: {
                var gone = x.Ids.Where(RemoveUnlessRewarded).ToList();
                if (x.Ids.Count > 0) Changed?.Invoke(0);
                foreach (int id in gone) { Expired?.Invoke(id); Removed?.Invoke(id); }
                break; }
            case QuestMessage.Tracking x: if (quests.TryGetValue(x.Id, out var t)) { t.Tracked = x.Tracked; Changed?.Invoke(x.Id); TrackingChanged?.Invoke(x.Id); } break;
            case QuestMessage.Counts x: {
                var set = x.Weekly ? weekly : daily; set.Clear(); foreach (int id in x.Ids) set.Add(id);
                // OnQuest modes 0x1f/0x20 with the drop byte set: RemoveQuestsByTypeAndState(9, 2 daily / 3 weekly, skipGrouped 1)
                // (0x1416d38a0) removes every quest whose questType is 9 and repeatable equals the state, unless it has a require groupID.
                List<int> dropped = null;
                if (x.Drop && QuestInfo != null) {
                    int state = x.Weekly ? 3 : 2;
                    foreach (int id in quests.Keys.ToList())
                        if (QuestInfo(id) is { } row && row.Type == 9 && row.Repeatable == state && row.GroupId == 0 && quests.Remove(id))
                            (dropped ??= new List<int>()).Add(id);
                }
                Changed?.Invoke(0);
                if (dropped != null) foreach (int id in dropped) Dropped?.Invoke(id);
                if (x.Drop) Reloaded?.Invoke();
                break; }
            case QuestMessage.ResetDailyField: {
                // OnQuest mode 0x1e: RemoveQuestsByTypeAndState(8, 2, 0) (questmanager_2.cpp:2284-2304), then the dialogs reload.
                var dropped = new List<int>();
                if (QuestInfo != null)
                    foreach (int id in quests.Keys.ToList())
                        if (QuestInfo(id) is { } row && row.Type == 8 && row.Repeatable == 2 && quests.Remove(id)) dropped.Add(id);
                Changed?.Invoke(0);
                foreach (int id in dropped) Dropped?.Invoke(id);
                Reloaded?.Invoke();
                break; }
            case QuestMessage.ResetDailyMissions x: {
                var dropped = new List<int>();
                if (QuestInfo != null)
                    foreach (int id in quests.Keys.ToList())
                        if (QuestInfo(id) is { Type: 3 } row
                            && (row.GuideType is 3 or 4 || row.GuideType == 5 && NextWeekdayStart != null && x.Now >= NextWeekdayStart(6, quests[id].StartTime))
                            && quests.Remove(id)) dropped.Add(id);
                Changed?.Invoke(0);
                foreach (int id in dropped) Dropped?.Invoke(id);
                DailyMissionsReset?.Invoke();
                break; }
            case QuestMessage.DropType10: {
                // OnQuest mode 0x26: the type 10 list is emptied and its ids leave the id map (questmanager_2.cpp:1172-1180)
                var dropped = new List<int>();
                if (QuestInfo != null)
                    foreach (int id in quests.Keys.ToList())
                        if (QuestInfo(id) is { Type: 10 } && quests.Remove(id)) dropped.Add(id);
                if (dropped.Count > 0) Changed?.Invoke(0);
                foreach (int id in dropped) Dropped?.Invoke(id);     // no CloseQuestDialogs in this branch
                break; }
            case QuestMessage.ExplorationReward x: Group = x.Group; ExplorationRewarded?.Invoke(); break;
            case QuestMessage.AllianceAll x: AllianceAllDone?.Invoke(x.Completed, x.Alliance); break;
            case QuestMessage.Error x: ErrorReceived?.Invoke(x.Code); break;
            case QuestMessage.Talk x: NpcOffer?.Invoke(x.NpcId, x.Ids); break;
        }
    }
}
