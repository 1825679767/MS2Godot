using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2Godot.Net;

/// <summary>
/// CQuestManager's auto start (questmanager_2.cpp): m_availableDirty, set by NotifyChangeMyLevel (MarkLevelAndAvailableDirty
/// :727), NotifyChangeMyJob (FUN_1416ca760 :735), NotifyClearAchieve (FUN_1416ca780 :742), NotifyCompleteMyPC (FUN_1416ca7a0
/// :749), NotifyGameEventChanged (OnNotifyGameEventChanged :756, ignoring remove type 1) and the quest complete packet
/// (OnQuest mode 4, :1045-1046), is cleared by UpdateQuests (:694-696) before FUN_1416d3250 sends Quest mode 8 with the auto
/// start quests the character may take (<see cref="QuestRules.AutoStartQuests"/>). The flag is 0 from the ctor (:369).
/// NotifyCompleteMyPC is the own FieldAddUser (the MyPC built, its level known), not the field answer, which comes first.
/// </summary>
public partial class LiveSession
{
    bool questAvailableDirty;
    bool questAutoStartWatched;

    /// <summary>The notifies that set m_availableDirty: the own level (NotifyChangeMyLevel), the own job change
    /// (NotifyChangeMyJob), the own pc loaded (NotifyCompleteMyPC).</summary>
    void MarkQuestAvailableDirty() => questAvailableDirty = true;

    /// <summary>OnQuest mode 4 (:1045-1046), NotifyClearAchieve (:354, :742) and NotifyGameEventChanged (:356, :756) set
    /// m_availableDirty: watched from the first field entry on.</summary>
    void WatchQuestAutoStart()
    {
        if (questAutoStartWatched) return;
        questAutoStartWatched = true;
        Quests.Rewarded += _ => questAvailableDirty = true;
        Achieves.Cleared += _ => questAvailableDirty = true;
        EventStates.Changed += (_, _, type) =>
        {
            if (Ms2.Ui.GameEventStates.MarksQuestAvailableDirty(type)) questAvailableDirty = true;
        };
    }

    /// <summary>UpdateQuests' m_availableDirty part (questmanager_2.cpp:694-696), then FUN_1416d3250 (@0x1416d3250): only in
    /// the game scene (scene 0x620000c, the game link here); nothing is sent when no quest passes.</summary>
    void TickQuestAutoStart()
    {
        if (!questAvailableDirty) return;
        questAvailableDirty = false;
        if (game == null || FieldId is not int field || Me.User == null) return;   // vfunc_o10_4: no level yet, every start check is unknown
        System.Collections.Generic.List<int> ids;
        try
        {
            var packs = PackSet.Shared(Settings.DataDir);
            var table = Ms2Godot.World.NpcTalk.ClientQuests(packs);
            ids = new QuestRules(table, QuestStartState(packs, table)).AutoStartQuests(field);
        }
        catch (System.Exception e) { GD.PushWarning($"live: quest auto start skipped ({e.Message})"); return; }
        if (ids.Count == 0) return;
        Send(new QuestAutoStartRequest(ids));
        GD.Print($"live: quest auto start sent {string.Join(" ", ids)}");
    }

    /// <summary>The start rules' inputs (CQuestManager::vfunc_1 and its vfunc_o10_ row) as the session knows them, each read when a rule
    /// asks: a state may be kept across level-ups, job changes and field moves. The one place the game makes a <see cref="LiveQuestState"/>: a
    /// state with fewer inputs answers "unknown" for the quests that need them, and those are never offered. Before the own user is known
    /// the level is 0 (vfunc_o10_4 without a player) and the job unknown; <see cref="CanAskQuestStart"/> asks for it.</summary>
    public LiveQuestState QuestStartState(PackSet packs, QuestTable table) =>
        new(Quests, table, GameSession, CharacterId, 0, null, f => QuestMapGraph.SharedMeta(packs).ParentFields.TryGetValue(f, out int p) ? p : null)
        {
            LevelSource = () => Me.User?.Level ?? 0, JobSource = () => Me.User?.JobCode, SubJobSource = () => Me.User?.Job,
            FieldSource = () => FieldId, GearScoreSource = () => (int)Me.GearScore, CharacterTimeSource = () => Me.User?.CreationTime,
            FameGradeSource = a => QuestTables(packs).Fame.GetGradeByPoint(a, Fame.GetFamePoints(a)),
            MasteryGradeSource = t => MasteryGradeOf(t),
            InGuildSource = () => Guilds.InGuild, GuildLevelSource = () => QuestTables(packs).GuildLevelByExp(Guilds.Info?.Exp ?? 0),
            GuildNpcLevelSource = () => Guilds.NpcLevel(6),
            GuildMemberTimeSource = () => Me.User?.Name is { } own ? Guilds.FindMemberByName(own)?.Fc8 ?? 0 : null,
            DungeonRecordSource = DungeonRecords.QuestClearCount,
            HelperRewardSource = DungeonRecords.HelperRewardFlag, DungeonEnterStateSource = QuestDungeonEnterState,
            AchievementDoneSource = id => Achieves.Find((int)id)?.State == 3,
            AchievementGradeClearedSource = (id, g) => Achieves.IsGradeCleared((int)id, g),
            MentoringRoleSource = () => Mentoring.LocalRole(), VipSource = () => Me.PremiumTime > ServerTime,   // pc.cpp:2209
            StampSource = HasStamp, EquipmentSource = WearsAny, MetaSource = () => QuestMapGraph.SharedMeta(packs),
        };

    static Ms2.Ui.GameTables QuestTables(PackSet packs) => Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);

    /// <summary>The start rules can be asked: in the game, on a field, with the own user (its level) known (vfunc_o10_4).</summary>
    public bool CanAskQuestStart => game != null && FieldId is int && Me.User != null;
}
