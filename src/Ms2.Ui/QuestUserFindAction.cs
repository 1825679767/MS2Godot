using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui;

/// <summary>
/// A live remote PC inspected by CQuestManager::FindNearestQuestTarget (@0x1416d1e90, questmanager_2.cpp:2010-2065)
/// and QuestUserFindAction (@0x14095fe10, actionkeyobject.cpp:3010-3059).
/// </summary>
public readonly struct UserFindCandidate
{
    public long CharacterId { get; init; }
    public string Name { get; init; }
    public Vector3 Position { get; init; }
    /// <summary>PCBase::FUN_141670a00(4): current HP (&lt;= 0 is skipped).</summary>
    public long Hp { get; init; }
    /// <summary>PCBase::FUN_141674bc0(): AdditionalCliList::IsHidden (hidden PCs are skipped).</summary>
    public bool BuffHidden { get; init; }
    public int JobGroup { get; init; }
    public ushort Level { get; init; }
    public int Gender { get; init; }
    public int TitleId { get; init; }
    public int RideeId { get; init; }
    public IReadOnlyList<int> ShownEquipItemIds { get; init; }
}

/// <summary>
/// QuestUserFindAction (action key 7, actionkeyobject.cpp:3006-3063) and CQuestManager::FindNearestQuestTarget
/// (@0x1416d1e90, questmanager_2.cpp:2010-2065): polls active incomplete user_find (0x11f) quests against nearby
/// visible alive PCs within Client::Constants::InteractionDistance, shows the action caption
/// (s_action_questUserFind_{questId} else s_action_questUserFind), and sends SendOp::Quest mode 0x1c on activation.
/// </summary>
public sealed class QuestUserFindAction
{
    /// <summary>QuestUserFindAction::vfunc_5 (@0x140960020, actionkeyobject.cpp:3062).</summary>
    public const int ActionKey = 7;

    /// <summary>QuestUserFindAction::vfunc_6 (@0x140960040, actionkeyobject.cpp:3052).</summary>
    public const string CaptionKeyPrefix = "s_action_questUserFind";

    /// <summary>CFieldData::FUN_1403744a0 (@0x1403744a0, fielddata.cpp:644-649): mapType 9 (survival) disables target search.</summary>
    public const int SurvivalMapType = 9;

    // Parsed condition dictionaries cached by raw target text so polling allocates nothing after first encounter.
    readonly Dictionary<string, Dictionary<string, string>> dictCache = new(StringComparer.Ordinal);
    readonly List<int> activeUserFindIds = new();

    /// <summary>m_n18 (actionkeyobject.h:508): character id of the polled target player, 0 when none.</summary>
    public long TargetCharacterId { get; private set; }

    /// <summary>m_n20 (actionkeyobject.h:509): quest id of the polled user_find quest, 0 when none.</summary>
    public int QuestId { get; private set; }

    /// <summary>Clears the last polled target (e.g. on field leave).</summary>
    public void Clear()
    {
        TargetCharacterId = 0;
        QuestId = 0;
    }

    /// <summary>Fast check whether the quest log currently holds any active, incomplete user_find (0x11f) quest.
    /// Zero allocations so callers skip filling candidate lists when no such quest is active.</summary>
    public static bool HasActiveUserFindQuest(QuestTable table, IQuestState quests)
    {
        if (table == null || quests == null) return false;
        var records = quests.Records;
        for (int i = 0; i < records.Count; i++)
        {
            var r = records[i];
            if (!r.IsActive || r.Complete) continue;
            var d = table.Quest(r.Id);
            if (d != null && UserFindCondition.HasUserFindCondition(d)) return true;
        }
        return false;
    }

    /// <summary>Fast check whether the live quest book currently holds any active, incomplete user_find (0x11f) quest.
    /// Zero allocations so callers skip filling candidate lists when no such quest is active.</summary>
    public static bool HasActiveUserFindQuest(QuestTable table, QuestBook book)
    {
        if (table == null || book == null) return false;
        if (book.All is Dictionary<int, Ms2.Net.Packets.QuestRecord>.ValueCollection vc)
        {
            foreach (var r in vc)
                if (IsActiveIncompleteUserFind(table, r)) return true;
            return false;
        }
        foreach (var r in book.All)
            if (IsActiveIncompleteUserFind(table, r)) return true;
        return false;
    }

    static bool IsActiveIncompleteUserFind(QuestTable table, Ms2.Net.Packets.QuestRecord r)
    {
        if (r == null || r.State != 1) return false;
        var d = table.Quest(r.Id);
        if (d == null || !UserFindCondition.HasUserFindCondition(d)) return false;
        return !IsComplete(r, d);
    }

    /// <summary>CQuest::IsComplete (@0x1416c63b0, questmanager_1.cpp:106-113).</summary>
    static bool IsComplete(Ms2.Net.Packets.QuestRecord r, QuestData d)
    {
        if (r.State != 1) return false;
        var prog = r.Progress;
        for (int i = 0; i < d.Conditions.Count; i++)
        {
            long cur = prog != null && i < prog.Length ? prog[i] : 0;
            if (cur < d.Conditions[i].Goal) return false;
        }
        return true;
    }

    /// <summary>
    /// CQuest::CheckUserFind (@0x1416c67e0, questmanager_1.cpp:181-189) -> CEquipment::CollectShownItemsInLayer
    /// (equipment.cpp:866-876): collects every equipped item id from gear and outfit layers. The client only clears
    /// m_bShown[nLayer] on unequip (equipment.cpp:2164, 2191); transparency badges and expired layer-2 outfits only add
    /// render tags (equipment.cpp:1395-1400) and never exclude items here. Zero allocations.
    /// </summary>
    public static void CollectShownEquipIds(List<int> dst, IReadOnlyList<EquipItem> equips, IReadOnlyList<EquipItem> outfit2)
    {
        dst.Clear();
        if (equips != null)
            for (int i = 0; i < equips.Count; i++)
                dst.Add(equips[i].Id);
        if (outfit2 != null)
            for (int i = 0; i < outfit2.Count; i++)
                dst.Add(outfit2[i].Id);
    }

    /// <summary>
    /// QuestUserFindAction::vfunc_1 (@0x14095fe10, actionkeyobject.cpp:3010-3030) over
    /// CQuestManager::FindNearestQuestTarget (@0x1416d1e90, questmanager_2.cpp:2010-2065), reading active quests from
    /// a live <see cref="QuestBook"/>. Always clears any previously polled target first so a failed poll never leaves
    /// stale target state. Zero allocations after warm-up.
    /// </summary>
    public bool Poll(int fieldMapType, long myCharacterId, int myGender, Vector3 myPosition, float interactionDistance,
        QuestTable table, QuestBook book, IReadOnlyList<UserFindCandidate> candidates, bool localPlayerDead = false)
    {
        Clear();
        if (localPlayerDead || fieldMapType == SurvivalMapType) return false;
        if (table == null || book == null || candidates == null || candidates.Count == 0) return false;

        activeUserFindIds.Clear();
        if (book.All is Dictionary<int, Ms2.Net.Packets.QuestRecord>.ValueCollection vc)
        {
            foreach (var r in vc)
                if (IsActiveIncompleteUserFind(table, r)) activeUserFindIds.Add(r.Id);
        }
        else
        {
            foreach (var r in book.All)
                if (IsActiveIncompleteUserFind(table, r)) activeUserFindIds.Add(r.Id);
        }
        return PollActiveIds(myCharacterId, myGender, myPosition, interactionDistance, table, candidates);
    }

    /// <summary>
    /// QuestUserFindAction::vfunc_1 (@0x14095fe10, actionkeyobject.cpp:3010-3030) over
    /// CQuestManager::FindNearestQuestTarget (@0x1416d1e90, questmanager_2.cpp:2010-2065):
    /// picks the nearest matching alive non-hidden remote PC across active incomplete user_find quests (ascending
    /// quest id order, matching m_targets250) and succeeds iff its 3D distance is &lt;= <paramref name="interactionDistance"/>.
    /// Always clears any previously polled target first so a failed poll never leaves stale target state.
    /// </summary>
    public bool Poll(int fieldMapType, long myCharacterId, int myGender, Vector3 myPosition, float interactionDistance,
        QuestTable table, IQuestState quests, IReadOnlyList<UserFindCandidate> candidates, bool localPlayerDead = false)
    {
        Clear();
        if (localPlayerDead || fieldMapType == SurvivalMapType) return false;
        if (table == null || quests == null || candidates == null || candidates.Count == 0) return false;

        activeUserFindIds.Clear();
        var records = quests.Records;
        for (int i = 0; i < records.Count; i++)
        {
            var r = records[i];
            if (!r.IsActive || r.Complete) continue;
            var d = table.Quest(r.Id);
            if (d != null && UserFindCondition.HasUserFindCondition(d))
                activeUserFindIds.Add(r.Id);
        }
        return PollActiveIds(myCharacterId, myGender, myPosition, interactionDistance, table, candidates);
    }

    bool PollActiveIds(long myCharacterId, int myGender, Vector3 myPosition, float interactionDistance,
        QuestTable table, IReadOnlyList<UserFindCandidate> candidates)
    {
        if (activeUserFindIds.Count == 0) return false;
        if (activeUserFindIds.Count > 1)
            activeUserFindIds.Sort();

        int bestQuest = 0;
        long bestChar = 0;
        float bestDist = float.MaxValue;

        for (int qi = 0; qi < activeUserFindIds.Count; qi++)
        {
            var q = table.Quest(activeUserFindIds[qi]);
            if (q == null) continue;
            for (int ci = 0; ci < candidates.Count; ci++)
            {
                var c = candidates[ci];
                if (c.CharacterId == 0 || c.CharacterId == myCharacterId) continue;
                if (c.Hp <= 0) continue;           // pc->FUN_141670a00(4) <= 0 (questmanager_2.cpp:2053)
                if (c.BuffHidden) continue;        // pc->FUN_141674bc0() != 0 (questmanager_2.cpp:2054)

                var ctx = new UserFindContext
                {
                    JobGroup = c.JobGroup,
                    Level = c.Level,
                    MyGender = myGender,
                    TargetGender = c.Gender,
                    TitleId = c.TitleId,
                    RideeId = c.RideeId,
                    ShownEquipItemIds = c.ShownEquipItemIds,
                };
                if (!MatchesQuest(q, in ctx)) continue;

                float dist = Vector3.Distance(myPosition, c.Position);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestQuest = q.Id;
                    bestChar = c.CharacterId;
                }
            }
        }

        if (bestQuest == 0 || bestChar == 0) return false;
        if (bestDist > interactionDistance) return false;
        TargetCharacterId = bestChar;
        QuestId = bestQuest;
        return true;
    }

    /// <summary>
    /// QuestUserFindAction::vfunc_2 (@0x14095ff70, actionkeyobject.cpp:3033-3043): builds SendOp::Quest mode 0x1c
    /// with the polled quest id and target character id when the target is still in the field; null otherwise.
    /// </summary>
    public QuestUserFindRequest Use(Func<long, bool> targetStillPresent = null)
    {
        if (TargetCharacterId == 0 || QuestId == 0) return null;
        if (targetStillPresent != null && !targetStillPresent(TargetCharacterId)) return null;
        return new QuestUserFindRequest(QuestId, TargetCharacterId);
    }

    /// <summary>
    /// QuestUserFindAction::vfunc_6 (@0x140960040, actionkeyobject.cpp:3046-3059): formats
    /// "s_action_questUserFind_{questId}" with the target player's name, falling back to "s_action_questUserFind".
    /// </summary>
    public static string Caption(int questId, string targetName, Func<string, string> commonString)
    {
        if (string.IsNullOrEmpty(targetName) || commonString == null) return "";
        string specificKey = $"{CaptionKeyPrefix}_{questId}";
        string specific = commonString(specificKey);
        if (!string.IsNullOrEmpty(specific)) return ClientFormat.Format(specific, targetName);
        string fallback = commonString(CaptionKeyPrefix);
        return !string.IsNullOrEmpty(fallback) ? ClientFormat.Format(fallback, targetName) : "";
    }

    bool MatchesQuest(QuestData quest, in UserFindContext ctx)
    {
        for (int i = 0; i < quest.Conditions.Count; i++)
        {
            var cond = quest.Conditions[i];
            if (cond.Type != UserFindCondition.ConditionType) continue;
            string raw = cond.Target.Text;
            if (string.IsNullOrEmpty(raw)) continue;
            if (!dictCache.TryGetValue(raw, out var dict))
                dictCache[raw] = dict = UserFindCondition.ParseDict(raw);
            if (dict != null && UserFindCondition.Check(dict, in ctx)) return true;
        }
        return false;
    }
}
