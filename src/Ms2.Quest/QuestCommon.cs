using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Formats.Text;

namespace Ms2.Quest;

/// <summary>
/// What the quest buttons read from the live client (the globals the field-enter packet sets, the world and the local
/// player). STUB for the network lane: every member is supplied by the caller.
/// </summary>
public sealed class QuestButtonInputs
{
    /// <summary>WorldService::GetFieldId (uiquestdialog.cpp:1490).</summary>
    public int FieldId;
    /// <summary>CFieldData::FindField(field) != null (FUN_140744cd0 @0x140744cd0, questdata.cpp:328-335): the field is loaded; the global client also wants no Mushking Royale field.</summary>
    public Func<int, bool> FieldExists = _ => false;
    /// <summary>CFeatureManager::IsFeatureEnabled(0xdc) = DirectQuestFindParty (questmanager_1.cpp:231, featuremanager.cpp:569-570).</summary>
    public bool DirectQuestFindParty;
    /// <summary>DAT_143ab2878 (service type), set by OnRequestFieldEnter (scenestategame.cpp:2341).</summary>
    public int ServiceType;
    /// <summary>DAT_143ab287c, set by OnRequestFieldEnter (scenestategame.cpp:2342).</summary>
    public int FieldKind;
    /// <summary>DAT_143ab2880, set by OnRequestFieldEnter (scenestategame.cpp:2343): the instance id the player is in.</summary>
    public int InstanceId;
    /// <summary>DAT_1439f4a7c (read by FUN_1409312f0, unit_14092f420_accountsessionstate.cpp:970): non-zero.</summary>
    public bool Flag1439f4a7c;
    /// <summary>The local player exists and is not dead (FUN_1409312f0: GetLocalPlayer, PCBase::IsDead).</summary>
    public bool LocalPlayerAlive;
    /// <summary>WorldService::GetFieldData() is not null (FUN_1409312f0).</summary>
    public bool HasFieldData;
    /// <summary>FUN_1418fd280 (uicommon.cpp:353): the home convenience of the story quest remote complete (field 62000000).</summary>
    public bool HomeConvenience;
    /// <summary>CQuestManager::FUN_1416d0760 = m_field180 (questmanager_2.cpp:1671, set by MarkField180).</summary>
    public bool DungeonClearMarked;
    /// <summary>
    /// CPartyManager::IsMatchSearching (uiquestdialog.cpp:1511): gets Unk_ClubBuffTypeOf(room groupType) (<see cref="QuestCommon.ClubBuffTypeOf"/>).
    /// </summary>
    public Func<int, bool> IsMatchSearching = _ => false;
}

/// <summary>
/// The quest button and period rules of CQuestCommon / CQuest / CStoryQuest that UIQuestDialog::AddButtons
/// (uiquestdialog.cpp:1483) and QuestProgressStory (:1020) use.
/// </summary>
public static class QuestCommon
{
    /// <summary>The quest types that are CStoryQuest (questmanager_2.cpp:807-815, questkinds.h): epic 0, world 1, event 2, guild 6, field 8, alliance 9.</summary>
    public static bool IsStory(int type) => type is 0 or 1 or 2 or 6 or 8 or 9;

    /// <summary>Unk_ClubBuffTypeOf @0x1402178b0 (clubcommon.cpp:1632): 1 and 2 give 1, 8 gives 2, 11 gives 3, 5 gives 4, else 0.</summary>
    public static int ClubBuffTypeOf(int n) => n switch { 1 or 2 => 1, 8 => 2, 11 => 3, 5 => 4, _ => 0 };

    /// <summary>
    /// CQuestManager::CountCompletedLevelGuideQuests (@0x1416cff70, questmanager_2.cpp:1555-1568): type-3 quests in m_quests50
    /// whose IsComplete holds and whose guideType is 1 (level) or 2 (level_boost).
    /// </summary>
    public static int CountCompletedLevelGuideQuests(QuestTable table, IQuestState state)
    {
        if (table == null || state == null) return 0;
        int count = 0;
        foreach (var q in state.Records)
            if (q.Complete && table.Quest(q.Id) is { Type: 3, GuideType: 1 or 2 }) count++;
        return count;
    }

    /// <summary>
    /// CQuestManager::CountCompletedDailyMissionQuests (@0x1416cfe20, questmanager_2.cpp:1538-1551): type-3 quests in
    /// m_quests50 whose IsComplete holds and whose guideType is 3, 4 or 5.
    /// </summary>
    public static int CountCompletedDailyMissionQuests(QuestTable table, IQuestState state)
    {
        if (table == null || state == null) return 0;
        int count = 0;
        foreach (var q in state.Records)
            if (q.Complete && table.Quest(q.Id) is { Type: 3, GuideType: 3 or 4 or 5 }) count++;
        return count;
    }

    /// <summary>
    /// CQuestManager::AddQuest (questmanager_2.cpp:843): quest types 3 (daily missions, with the level-up package), 4, 5, 7 and 10 are
    /// kept in their own maps; every other record is in m_quests20, the map GetQuestsFiltered (:915) walks.
    /// </summary>
    public static bool InMainQuestMap(QuestData d) => d == null || d.Type is not (3 or 4 or 5 or 7 or 10);

    /// <summary>
    /// CQuestManager FUN_1416cede0 (questmanager_2.cpp:1357): the first started quest (state 1) of m_quests20
    /// (GetQuestsFiltered(1, 11, -1), id order), then of the daily mission map m_quests50 (GetQuestsByStateAndGrade(1, 0), the
    /// type 3 quests), that has an npc kind condition (<see cref="ConditionTypes.IsNpcKind"/>) whose code holds the npc
    /// (FUN_14074b0e0(data, npc, 1), questdata.cpp:1560); 0 for none.
    /// </summary>
    public static int NpcTargetQuest(QuestTable table, IQuestState state, int npc)
    {
        if (table == null || state == null) return 0;
        for (int pass = 0; pass < 2; pass++)
            foreach (var q in state.Records)
            {
                if (q.State != 1) continue;
                var d = table.Quest(q.Id);
                if (d == null || (pass == 0 ? !InMainQuestMap(d) : d.Type != 3)) continue;
                foreach (var c in d.Conditions)
                    if (ConditionTypes.IsNpcKind(c.Type) && c.Code.Matches(npc)) return q.Id;
            }
        return 0;
    }

    /// <summary>
    /// FUN_14074b090 (questdata.cpp:1549): a quest with a duration, a term tag (eventTag) or a reset weekday has an end.
    /// QuestProgressStory shows the end time line only for these (uiquestdialog.cpp:1032).
    /// </summary>
    public static bool IsTimeLimited(QuestData d) => d.DurationMinutes != 0 || d.Schedule.Length != 0 || d.ResetType != 0;

    /// <summary>
    /// CQuestCommon::GetEndTime (questdata.cpp @0x1407448a0 -> QuestRules.EndTime): the end time, 0 for none; null when the
    /// term tag is not known yet.
    /// </summary>
    public static long? EndTime(QuestData d, QuestRecord r, IQuestContext ctx) =>
        new QuestRules(null, ctx).EndTime(d, r?.StartTime ?? 0);

    /// <summary>The same on a character's quest state: null too for a state that holds no server time and term tags (<see cref="IQuestContext"/>).</summary>
    public static long? EndTimeOn(QuestData d, QuestRecord r, IQuestState state) => state is IQuestContext ctx ? EndTime(d, r, ctx) : null;

    /// <summary>CQuestCommon::IsExpired (questdata.cpp:@0x1407447c0 -> QuestRules.IsExpired); null when the end time is not known.</summary>
    public static bool? IsExpired(QuestData d, QuestRecord r, IQuestContext ctx) =>
        new QuestRules(null, ctx).IsExpired(d, r?.StartTime ?? 0);

    /// <summary>CFieldMetaTable::FUN_1406fb520 (fieldmetatable.cpp:472): the fields an npc stands in, minus a timed one that is shut now (FUN_1406fbb50).</summary>
    public static List<int> NpcFields(FieldMeta meta, IQuestState state, int npc)
    {
        var l = new List<int>();
        if (meta.NpcFields.TryGetValue(npc, out var fields))
            foreach (int f in fields)
                if (!meta.TimedNpcFields.Contains((npc, f)) || state.NpcFieldOpen(npc, f)) l.Add(f);
        return l;
    }

    /// <summary>CQuestCommon::FUN_1407441f0 (pvpinfo.cpp:238-261): the "gotoNpc" button.</summary>
    public static bool GotoNpc(QuestData d, QuestRecord r, int field, QuestButtonInputs live, FieldMeta meta, IQuestState state)
    {
        if (!live.FieldExists(field)) return false;                         // FUN_140744cd0, :240
        if (d.GotoNpcEnable == 0) return false;                             // m_300.m_0, :245
        if (!r.Complete) return false;                                      // IsComplete, :247
        int target = d.GotoNpcField;                                        // m_300.m_4, :249
        if (target == 0) return false;
        if (NpcFields(meta, state, d.CompleteNpc).Contains(field)) return false;   // the complete npc (m_2ec) stands here, :253-255
        return target != field;                                             // :257
    }

    /// <summary>
    /// CQuest::FUN_1407443e0 (questmanager_1.cpp:245-253) over CQuestCommon::FUN_1407443e0 (pvpinfo.cpp:263-300): the
    /// "gotoDungeon" button.
    /// </summary>
    public static bool GotoDungeon(QuestData d, QuestRecord r, int field, QuestButtonInputs live, DungeonRoomTable rooms)
    {
        if (!live.FieldExists(field)) return false;
        int kind = d.GotoDungeonState, roomId = d.GotoDungeonRoom, fieldId = d.GotoDungeonField;
        if (roomId == 0 && fieldId == 0) return false;                      // :272
        if (roomId != 0)
        {
            var room = rooms.GetRoom(roomId);
            if (room == null) return false;                                 // :277
            if (room.FieldIds.Contains(unchecked((uint)field))) return false;     // already in one of its fields, :279
        }
        bool ok = kind switch
        {
            1 => r.IsActive && !r.Complete,                                 // :283
            2 => r.Complete,                                                // :288
            3 => r.IsActive,                                                // :292
            _ => false,
        };
        if (!ok) return false;
        if (roomId != 0 && !Field930b70(live)) return false;                // CQuest override, questmanager_1.cpp:251
        if (fieldId != 0 && fieldId == live.InstanceId) return false;       // DAT_143ab2880, :252
        return true;
    }

    /// <summary>
    /// FUN_140930b70 (@0x140930b70, unit_14092f420_accountsessionstate.cpp:794-801) over the last field entry's two bytes
    /// (CSceneStateGame::OnRequestFieldEnter, scenestategame.cpp:2341-2342): false for field type 2 (DAT_143ab2878) and for
    /// any instance type but 0 (DAT_143ab287c; the client names 7, 8, 0xd and 0xf among them: skillslot.cpp:3324, FUN_140930b40,
    /// scenestategame.cpp:2360, itemfunctiondispatch.cpp:1834), true otherwise; both 0 before any entry. The one rule for every
    /// reader: the quest's dungeon button here and the learning quest guide's open check (uilearningquestdialog.cpp:323).
    /// </summary>
    public static bool FieldEntryAllows(int fieldType, int instanceType) => fieldType != 2 && instanceType == 0;

    /// <summary><see cref="FieldEntryAllows"/> over the inputs' copy of the entry bytes.</summary>
    static bool Field930b70(QuestButtonInputs live) => FieldEntryAllows(live.ServiceType, live.FieldKind);

    /// <summary>
    /// CQuest::FUN_140744670 (questmanager_1.cpp:257-260) over CQuestCommon::FUN_140744670 (questdata.cpp:222-240): the
    /// "gotoReEntry" button.
    /// </summary>
    public static bool GotoReEntry(QuestData d, QuestRecord r, int field, QuestButtonInputs live)
    {
        if (!live.FieldExists(field)) return false;
        if (!d.UseReEntryHiddenMap) return false;                           // m_34, :228
        if (!r.IsActive) return false;
        int first = d.Fields.Length == 0 ? 0 : (int)d.Fields[0];            // GetFirstFieldId (questdata.cpp:1616)
        if (first == 0 || first == field) return false;
        return Field9312f0(live);
    }

    /// <summary>FUN_1409312f0 (unit_14092f420_accountsessionstate.cpp:970-985).</summary>
    static bool Field9312f0(QuestButtonInputs live) =>
        live.Flag1439f4a7c && live.ServiceType == 0 && live.LocalPlayerAlive && live.HasFieldData;     // FUN_140930b10 is DAT_143ab2878 != 0

    /// <summary>
    /// CStoryQuest::FUN_14180fc80 (stringtable.cpp:324-347): the story quest's remote complete is ready. Only for story
    /// quest types.
    /// </summary>
    static bool StoryRemoteReady(QuestData d, QuestRecord r, QuestButtonInputs live)
    {
        if (d.RemoteComplete == 0) return false;                            // m_32c.m_0
        if (!r.IsActive) return false;                                      // GetState() != 1
        if (!r.Complete) return false;
        return StoryRemoteFieldReady(d, live);
    }

    /// <summary>
    /// The part of <see cref="StoryRemoteReady"/> that reads no record: the remote complete's field (m_32c.m_4, and the home
    /// convenience for field 62000000, FUN_1418fd280) and the dungeon clear mark (m_32c.m_8, FUN_1416d0760). Each test is a pure read,
    /// so asking it before the record changes nothing but the cost (the poll runs it each second).
    /// </summary>
    public static bool StoryRemoteFieldReady(QuestData d, QuestButtonInputs live)
    {
        int map = d.RemoteCompleteField;                                    // m_32c.m_4
        if (map != 0)
        {
            if (live.FieldId != map) return false;
            if (map == 62000000 && !live.HomeConvenience) return false;     // FUN_1418fd280
        }
        if (d.RemoteCompleteDungeonClear != 0 && !live.DungeonClearMarked) return false;   // m_32c.m_8, FUN_1416d0760
        return true;
    }

    /// <summary>
    /// CQuest::FUN_140d738c0 (unit_140d72a60_questmissionclasses.cpp:71 returns 0) overridden by CStoryQuest
    /// (stringtable.cpp:304-311, @0x14180fbe0): story quests with remoteComplete kind 1.
    /// </summary>
    public static bool Dispatch738c0(QuestData d, QuestRecord r, QuestButtonInputs live) =>
        IsStory(d.Type) && StoryRemoteReady(d, r, live) && d.RemoteComplete == 1;

    /// <summary>
    /// CQuest::FUN_140d738d0 (returns 0, :73) overridden by CStoryQuest (stringtable.cpp:314-322): remoteComplete kind 2;
    /// and by CFieldQuest (type 8, :399-406, @0x1418101a0): active and complete.
    /// </summary>
    public static bool Dispatch738d0(QuestData d, QuestRecord r, QuestButtonInputs live)
    {
        if (d.Type == 8) return r.IsActive && r.Complete;
        return IsStory(d.Type) && StoryRemoteReady(d, r, live) && d.RemoteComplete == 2;
    }

    /// <summary>
    /// CQuest::GetTrackingState, a virtual. The base (@0x1416c6b70, questmanager_1.cpp:203-207): 1 for a forced quest
    /// (FUN_14074b790), else the record's flag. A field quest (type 8, the CFieldQuest CreateQuestByType makes, @0x1416ca9d0)
    /// overrides it (@0x141810070, stringtable.cpp:372-375) with <see cref="FieldQuestTracked"/>, whatever its flag says.
    /// </summary>
    public static int TrackingState(QuestTable table, QuestRecord r, int field, Func<int, int?> parentField) =>
        table.Quest(r.Id) is { Type: 8 } d ? FieldQuestTracked(d, field, parentField) ? 1 : 0
        : table.ForceRegist(r.Id) ? 1 : r.Tracking;

    /// <summary>
    /// CQuestCommon::FUN_140744b90 (@0x140744b90, questdata.cpp:294-313): the quest's first field is this field or the field this
    /// one lies in (CFieldMetaTable::GetParentField); false for a quest without fields.
    /// </summary>
    public static bool FieldQuestTracked(QuestData d, int field, Func<int, int?> parentField)
    {
        if (d.Fields.Length == 0) return false;
        int first = (int)d.Fields[0];
        return first == field || parentField?.Invoke(field) == first;
    }

    /// <summary>
    /// CQuest::HasMultiUserRoom (questmanager_1.cpp:231-241): feature DirectQuestFindParty, the gotoDungeon button, and a
    /// room with more than one user.
    /// </summary>
    public static bool HasMultiUserRoom(QuestData d, QuestRecord r, int field, QuestButtonInputs live, DungeonRoomTable rooms)
    {
        if (!live.DirectQuestFindParty) return false;
        if (!GotoDungeon(d, r, field, live, rooms)) return false;
        if (d.GotoDungeonRoom == 0) return false;
        var room = rooms.GetRoom(d.GotoDungeonRoom);
        return room != null && room.MaxUserCount > 1;
    }

    /// <summary>
    /// UIQuestDialog::AddButtons (uiquestdialog.cpp:1483-1520) "gotoButton" array, in the client's order: giveup (no
    /// disableGiveup and active, :1494-1498), gotoNpc, gotoDungeon, gotoReEntry, gotoDispatch (FUN_140d738d0 or
    /// FUN_140d738c0), then partyFind or partyFindCancel for a multi user room. Null when the client sets no array: no
    /// record, or the party branch returns early because the room is missing (:1506-1510); the array is set
    /// (possibly empty) otherwise.
    /// </summary>
    public static List<string> Buttons(QuestData d, QuestRecord r, QuestButtonInputs live, FieldMeta meta, IQuestState state, DungeonRoomTable rooms)
    {
        if (d == null || r == null) return null;                            // :1485-1491
        int field = live.FieldId;
        var b = new List<string>();
        if (!d.DisableGiveup && r.IsActive) b.Add("giveup");
        if (GotoNpc(d, r, field, live, meta, state)) b.Add("gotoNpc");
        if (GotoDungeon(d, r, field, live, rooms)) b.Add("gotoDungeon");
        if (GotoReEntry(d, r, field, live)) b.Add("gotoReEntry");
        if (Dispatch738d0(d, r, live) || Dispatch738c0(d, r, live)) b.Add("gotoDispatch");
        if (HasMultiUserRoom(d, r, field, live, rooms))
        {
            var room = rooms.GetRoom(d.GotoDungeonRoom);
            if (room == null) return null;
            b.Add(live.IsMatchSearching(ClubBuffTypeOf(room.GroupType)) ? "partyFindCancel" : "partyFind");
        }
        return b;
    }
}
