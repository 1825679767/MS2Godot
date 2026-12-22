using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Quest;
using QuestRecord = Ms2.Quest.QuestRecord;

namespace Ms2Godot.Net;

/// <summary>
/// The character's quest state from a live session: the records the quest packets built (<see cref="QuestBook"/>), with
/// CQuest::IsComplete and CQuestCommon::IsExpired worked out from the quest data, and CanStart as CQuestManager::vfunc_1
/// (questmanager_2.cpp @0x1416c9e10) through <see cref="QuestRules"/>. The time is the server's
/// (<see cref="ClientSession.ServerTime"/>, CMainSystem::GetServerTime) on the zone it sent (<see cref="MsTime"/>).
/// The rest of the inputs (the vfunc_o10_ row of CQuestManager, questmanager_2.cpp:398-560) are functions of the session's books,
/// given by its one builder, LiveSession.QuestStartState; the game makes no other. An input without its source is unknown, so a
/// quest whose rules read it is not offered (CanStart false), never guessed. A quest of a term tag counts as not expired while the
/// tags are unknown.
/// Every input is the session's at the time of each question (<see cref="LevelSource"/>, <see cref="JobSource"/>,
/// <see cref="FieldSource"/> and the others): a state kept across a quest completion that raised the level still offers the next
/// quest (CQuestManager::MarkLevelAndAvailableDirty, questmanager_2.cpp:727, drops the client's cached level on every level change).
/// </summary>
public sealed class LiveQuestState : IQuestState, IQuestContext
{
    readonly QuestBook book;
    readonly QuestTable table;
    readonly ClientSession session;
    readonly QuestRules rules;
    readonly Func<int, int?> parentField;
    readonly int playerLevel;
    readonly int? jobGroup, fieldId;

    /// <param name="parentField">CFieldMetaTable::GetParentField: a field's outdoor field, null when it has none.</param>
    public LiveQuestState(QuestBook book, QuestTable table, ClientSession session, long characterId, int playerLevel, int? fieldId,
                          Func<int, int?> parentField)
    {
        this.book = book; this.table = table; this.session = session; this.parentField = parentField;
        CharacterId = characterId; this.playerLevel = playerLevel; this.fieldId = fieldId;
        rules = new QuestRules(table, this);
    }

    QuestRecord Map(Ms2.Net.Packets.QuestRecord q)
    {
        var data = table.Quest(q.Id);
        bool complete = data != null && QuestRules.IsComplete(data, q.State, q.Progress);
        bool expired = data != null && rules.IsExpired(data, q.StartTime) == true;
        return new QuestRecord(q.Id, q.State, q.StartTime, q.CompleteTime, q.Tracked ? 1 : 0, complete, expired, q.Progress);
    }

    public IReadOnlyList<QuestRecord> Records => book.All.OrderBy(q => q.Id).Select(Map).ToList();

    public QuestRecord Get(int questId) => book.Get(questId) is { } q ? Map(q) : null;

    /// <summary>
    /// The quest walk of CQuestManager::FUN_1416d3010 (@0x1416d3010, questmanager_2.cpp:2161-2172): the started quests (state 1) whose
    /// time ran out (CQuest::IsExpired) and that were not reported yet, marked as reported. Null when there is none. A quest whose
    /// end is not known yet (its term tag) is asked again the next time.
    /// </summary>
    public List<int> TakeExpired()
    {
        List<int> ids = null;
        foreach (var q in book.All)
        {
            if (q.State != 1 || q.ExpiryReported || rules.IsExpired(table.Quest(q.Id), q.StartTime) != true) continue;
            q.ExpiryReported = true;
            (ids ??= new()).Add(q.Id);
        }
        return ids;
    }

    public bool CanStart(int questId) => rules.CanStart(questId) == true;

    /// <summary>CQuestManagerCommon::CanAcceptQuest(id, 0); null when an input it reads is unknown.</summary>
    public bool? CanAccept(int questId) => rules.CanAcceptQuest(questId);

    /// <summary>Reads the character's level when asked, for a state that is kept (an npc's mark is asked again every second);
    /// without it the level given to the constructor stays.</summary>
    public Func<int> LevelSource { get; init; }
    /// <summary>The same for the job code (<see cref="JobGroup"/>).</summary>
    public Func<int?> JobSource { get; init; }
    /// <summary>The session's dungeon record book (DungeonRecordManagerCli) answer that <see cref="DungeonHelperReward"/> gives:
    /// its HelperRewardFlag (a function, so the quest tests that build this file need no UI assembly).</summary>
    public Func<uint, int?> HelperRewardSource { get; init; }
    public int PlayerLevel => LevelSource?.Invoke() ?? playerLevel;
    public long CharacterId { get; }
    /// <summary>The field meta table (CFieldMetaTable), read when a timed npc is asked for.</summary>
    public Func<FieldMeta> MetaSource { get; init; }
    /// <summary>FUN_1406fbb50 at the server's time (<see cref="FieldMeta.NpcFieldOpen"/>); shut when no table is given.</summary>
    public bool NpcFieldOpen(int npcId, int fieldId) => MetaSource?.Invoke()?.NpcFieldOpen(npcId, fieldId, ServerTime, ZoneOffset) ?? false;

    // ---- IQuestContext ----------------------------------------------------------------------------------------------
    public long ServerTime => session?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public long ZoneOffset => MsTime.CalcZoneOffset;
    /// <summary>m_selector: 0 from the ctor; only the SetQuestSeed user command (usercommandcli.cpp @0x14136d970) sets another.</summary>
    public int? Selector => 0;
    public int? Level => PlayerLevel;
    /// <summary>vfunc_o10_5 (@0x1416c98f0): the gear score of the own proxy (m_c8), 0 without one; null when no source is given.</summary>
    public Func<int?> GearScoreSource { get; init; }
    public int? GearScore => GearScoreSource?.Invoke();
    /// <summary>The character's job code (the field's own FieldAddUser); null when not known.</summary>
    public int? JobGroup { get => JobSource != null ? JobSource() : jobGroup; init => jobGroup = value; }
    /// <summary>vfunc_o10_7 (PC::GetSubJob): the user block's job of the character, asked again at each use; null when not given.</summary>
    public Func<int?> SubJobSource { get; init; }
    public int? SubJob => SubJobSource?.Invoke();
    /// <summary>vfunc_o10_8 (@0x1416c9b90): the time the character was made (the login's "timeCreate", which AddMyPlayer puts in the PC);
    /// null when no source is given.</summary>
    public Func<long?> CharacterTimeSource { get; init; }
    public long? CharacterTime => CharacterTimeSource?.Invoke();
    /// <summary>vfunc_o10_9 (@0x1416c9a20): CGuildManager::IsInGuild; null when no source is given.</summary>
    public Func<bool?> InGuildSource { get; init; }
    public bool? InGuild => InGuildSource?.Invoke();
    /// <summary>vfunc_o10_10 (@0x1416c9a50): the guild's exp, as CGuildXmlData::GetLevelByExp reads it; null when no source is given.</summary>
    public Func<int?> GuildLevelSource { get; init; }
    public int? GuildLevel => GuildLevelSource?.Invoke();
    /// <summary>vfunc_o10_11 (@0x1416c9a80): the level of the guild's npc of kind 6; null when no source is given.</summary>
    public Func<int?> GuildNpcLevelSource { get; init; }
    public int? GuildNpcLevel => GuildNpcLevelSource?.Invoke();
    /// <summary>vfunc_o10_12 (@0x1416c9ab0): the own member row's join time, 0 without the row; null when no source is given.</summary>
    public Func<long?> GuildMemberTimeSource { get; init; }
    public long? GuildMemberTime => GuildMemberTimeSource?.Invoke();
    /// <summary>CQuestManager::vfunc_o10_1 (@0x1416c9760, questmanager_2.cpp:398-404): trophy held with state 3; null when unset.</summary>
    public Func<uint, bool?> AchievementDoneSource { get; init; }
    /// <summary>CQuestManager::vfunc_o10_0 (@0x1416c9810, questmanager_2.cpp:408-411): CAchieveManager::IsGradeCleared; null when unset.</summary>
    public Func<uint, int, bool?> AchievementGradeClearedSource { get; init; }
    public bool? AchievementDone(uint id) => AchievementDoneSource?.Invoke(id);
    public bool? AchievementGradeCleared(uint id, int grade) => AchievementGradeClearedSource?.Invoke(id, grade);
    /// <summary>vfunc_o10_13 (questmanager_2.cpp:501): the grade of the alliance's fame points, GetGradeByPoint(alliance,
    /// GetFamePoints(alliance)); null when no fame source is given.</summary>
    public Func<int, int?> FameGradeSource { get; init; }
    public int? FameGrade(int alliance) => FameGradeSource?.Invoke(alliance);
    /// <summary>vfunc_o10_14 (questmanager_2.cpp:509-514): the own mastery grade of the type; null when no source is given.</summary>
    public Func<int, int?> MasteryGradeSource { get; init; }
    public int? MasteryGrade(int type) => MasteryGradeSource?.Invoke(type);
    /// <summary>vfunc_o10_15 (@0x1416c9c70): the dungeon record's total clears (GetRoomValue5c), 0 for a dungeon without a record; null when
    /// no source is given.</summary>
    public Func<uint, int?> DungeonRecordSource { get; init; }
    public int? DungeonRecord(uint dungeon) => DungeonRecordSource?.Invoke(dungeon);
    /// <summary>vfunc_o10_16 (questmanager_2.cpp:527-530): CMyCharacter::GetDungeonEnterState(id), the table the FieldEntrance packet fills
    /// (0 for a dungeon it does not name); null when no source is given. A quest's enterDungeon needs it under 10 (QuestRules).</summary>
    public Func<uint, int?> DungeonEnterStateSource { get; init; }
    public int? DungeonEnterState(uint dungeon) => DungeonEnterStateSource?.Invoke(dungeon);
    /// <summary>vfunc_o10_17 (questmanager_2.cpp:532-535): the record manager's CanClaimHelperReward, 1 or 0; null without the record
    /// book or its room table (DungeonRecordBook.HelperRewardFlag).</summary>
    public int? DungeonHelperReward(uint dungeon) => HelperRewardSource?.Invoke(dungeon);
    /// <summary>vfunc_o10_18 (@0x1416c9da0): the own mentoring role, 0 without the own character; null when no source is given.</summary>
    public Func<int?> MentoringRoleSource { get; init; }
    public int? MentoringRole => MentoringRoleSource?.Invoke();
    /// <summary>vfunc_o10_19 (@0x1416c9dd0): PC::IsVip, the premium time is past the server's; null when no source is given.</summary>
    public Func<bool?> VipSource { get; init; }
    public bool? Vip => VipSource?.Invoke();
    /// <summary>vfunc_o10_20 (CanAcceptQuest's equipment require): whether one of the items is worn, from the own character's gear and
    /// outfit (LiveSession.WearsAny, CQuestManager::FUN_1416d3af0 over CEquipment::CollectShownItems); null when no source is given.</summary>
    public Func<uint[], bool> EquipmentSource { get; init; }
    public bool? HasEquipment(uint[] items) => EquipmentSource?.Invoke(items);
    /// <summary>CGameRule::GetTermTag (gamerule.cpp:1296-1328): the running tag the TermTag packet registered; once the login list arrived
    /// the set is known and a name nothing registered gives no tag, before it (or on a server that never sends it) the answer is unknown.</summary>
    public (bool Known, TermTag Tag) TermTag(string name) =>
        !Ms2.Net.Packets.TermTagStore.Instance.Loaded ? (false, null)
            : (true, Ms2.Net.Packets.TermTagStore.Instance.Running(name) is { } c ? new TermTag(c.Start, c.End, c.CheckCharacterTime) : null);
    /// <summary>The stamp check of a type 5 quest with eventMission 2 (questmanager_2.cpp:570-575): GetStampEvent(DAT_143ab2fc0), no event
    /// gives 0, else StampEventContext::HasStamp(questId). The session's answer (LiveSession.HasStamp), given as a function so the quest
    /// tests that build this file need no UI assembly.</summary>
    public Func<int, bool> StampSource { get; init; }
    /// <summary>Null when no stamp source is given.</summary>
    public bool? HasStamp(int questId) => StampSource?.Invoke(questId);
    /// <summary>WorldService::GetFieldId, read at the time of the question, for a state that is kept across a field move; without it the
    /// field given to the constructor stays.</summary>
    public Func<int?> FieldSource { get; init; }
    public int? FieldId => FieldSource != null ? FieldSource() : fieldId;
    public int? ParentField(int field) => parentField?.Invoke(field);
    /// <summary>OnQuest 0x1f / 0x20 put an id in the daily or weekly counts with the value 1.</summary>
    public int? DailyCount(int questId) => book.DailyCounts.Contains(questId) ? 1 : 0;
    public int? WeeklyCount(int questId) => book.WeeklyCounts.Contains(questId) ? 1 : 0;
}
