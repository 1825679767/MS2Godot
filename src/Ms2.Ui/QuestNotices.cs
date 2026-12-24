using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui;

/// <summary>
/// The texts the client's quest objects show when the server's quest packet (CQuestManager::OnQuest, @0x1416cbd90)
/// changes a quest: CQuest::DecodeStart / DecodeProgress / Complete / ShowExpired (questmanager_1.cpp:389-430) and their
/// overrides in the story quest (CStoryQuest, stringtable.cpp:174-245) and the mission classes
/// (unnamed/unit_140d72a60_questmissionclasses.cpp), and CQuestManager::ShowQuestErrorMessage (@0x1416cde50). The HUD gives the
/// banner, the main player info's message feed, the chat lines and the notices through the members; the logic here
/// has no scene in it. The quest sounds are <see cref="Hud.QuestSounds"/>'s, not played here.
/// <list type="bullet">
/// <item>mode 2 (accept): the story quest's chapter book (a prologue quest opens its page, <see cref="Started"/>), then the redirect notice of an accept that continues at the same npc (<see cref="RedirectsOnAccept"/>, in the talk's sub scene), then the accept reward items' toasts (ShowRewards 0).</item>
/// <item>mode 3 (progress): each changed counted condition's line in the message feed.</item>
/// <item>mode 4 (complete): the story quest's UIMassiveEvent banner of its notify effect, then the chapter book's epilogue page and the redirect notice (<see cref="Rewarded"/>), then the exp, meso and choice item toasts (ShowRewards 1).</item>
/// <item>mode 6 (give up): nothing is shown (OnQuest :1058).</item>
/// <item>mode 7 (expired): the expired notice.</item>
/// <item>mode 0 (error): the message box or notice of the error code.</item>
/// </list>
/// The event rates of CGameRule::GetQuestAdditionalRewardRate are <see cref="QuestAdditionalRewards"/>' (the QuestAdditionalReward game event).
/// The wedding mission's exp toast is ported (CWeddingMission::ShowRewards); an error code ends an open talk (<see cref="EndTalk"/>).
/// </summary>
public sealed class QuestNotices
{
    /// <summary>CreateQuestByType's classes by quest type (questmanager_2.cpp:803-831): the story quest's types.</summary>
    public static bool IsStoryQuest(int type) => type is 0 or 1 or 2 or 6 or 8 or 9;

    /// <summary>The banner's duration, in milliseconds (CStoryQuest::Complete passes 3000).</summary>
    public const int BannerDuration = 3000;
    /// <summary>The message feed's categories (CQuest::ShowProgress).</summary>
    public const string QuestCategory = "quest", GuideCategory = "guide", WeddingCategory = "wedding";
    /// <summary>The chat line kind of FUN_1412751b0(text, 0x14).</summary>
    public const int SystemLine = 0x14;

    readonly QuestTable table;
    readonly QuestBook book;
    readonly Func<IQuestState> state;

    public QuestNotices(QuestTable table, QuestBook book, Func<IQuestState> state)
    {
        this.table = table;
        this.book = book;
        this.state = state;
    }

    /// <summary>FindMassiveEvent(0x4e4c)->FUN_1419f6a70(subType, text, duration) (@0x1419f6a70): the panel without sounds.</summary>
    public Action<int, string, int> Banner = (_, _, _) => { };
    /// <summary>FindMainPlayerInfo(0x4e5f)->AppendMessage(text, category) (@0x1419f0ef0).</summary>
    public Action<string, string> AppendMessage = (_, _) => { };
    /// <summary>FindMainPlayerInfo(0x4e5f) is not null.</summary>
    public Func<bool> HasPlayerInfo = () => true;
    /// <summary>FUN_1412751b0(text, kind): a line of the chat log.</summary>
    public Action<string, int> Line = (_, _) => { };
    /// <summary>ShowSystemNotice(text, kind, bLog) (@0x1412751f0, unit_141274d10_uihelpers.cpp:255): UISystemText::ShowMessage(text, kind, 0), and chat line 0x14 when bLog is true.</summary>
    public Action<string, int, bool> ShowNotice;
    /// <summary>ShowSystemNotice(text, kind, ...) without the chat-log flag (kept for listeners that only inspect kind).</summary>
    public Action<string, int> Notice = (_, _) => { };

    void EmitNotice(string text, int kind, bool log)
    {
        ShowNotice?.Invoke(text, kind, log);
        Notice(text, kind);
    }
    /// <summary>ShowMessageBox(text, 0, 0, ""): a message box.</summary>
    public Action<string> MessageBox = _ => { };
    /// <summary>GetStringCommon(id): the common string table by id.</summary>
    public Func<int, string> CommonById = _ => "";
    /// <summary>UITalkManager::SendNpcTalkMode0 (uitalkcinematic.cpp:1439): ends an open talk, nothing without one.</summary>
    public Action EndTalk = () => { };
    /// <summary>The name of the alliance quest ticket item (item tag 0xd1, CStringTable::FUN_141811980(1, id)), null when unknown.</summary>
    public Func<string> TicketItemName = () => null;

    /// <summary>The first item with the alliance quest ticket's tag 0xd1 (questmanager_2.cpp:1200-1203), by name; null when the data has none.</summary>
    public static string TicketName(GameTables tables) =>
        tables.Items.TagItemId(0xd1) is var id and not 0 ? tables.ItemName(id) : null;

    /// <summary>WorldService::GetLocalPlayer() is not null.</summary>
    public Func<bool> HasLocalPlayer = () => true;
    /// <summary>FindRewardNotify(0x4e5d) is not null.</summary>
    public Func<bool> HasRewardNotify = () => true;
    /// <summary>The local player's level (Unk_QuestRewardCalc::m_level).</summary>
    public Func<int> PlayerLevel = () => 0;
    /// <summary>CGuildManager::GetNpcLevel(6) (Unk_QuestRewardCalc::m_guildNpcLevel, questmasktable.cpp:847): the guild quest
    /// reward factor's npc level, 0 without a guild.</summary>
    public Func<int> GuildNpcLevel = () => 0;
    /// <summary>The local player's job group (PC::GetJobGroupId).</summary>
    public Func<int> JobGroup = () => 0;
    /// <summary>FUN_140748050's item test: the item has data and its limit recommends the job group.</summary>
    public Func<int, int, bool> ItemFitsJob = (_, _) => true;
    /// <summary>CGameRule::FUN_1404774a0(0x31, pcBang): the quest exp hot time ability's per mille sum; the argument is the PC bang flag.</summary>
    public Func<bool, int> HotTimeTotal = _ => 0;
    /// <summary>The global client's hot time (@0x140be1670): the rate and the flat value a special ability (0x31 quest exp, 0x32 quest meso) adds;
    /// null on a Korean connection, whose client adds <see cref="HotTimeTotal"/> to the exp alone.</summary>
    public Func<int, (float Rate, float Flat)?> HotTimeAdded = _ => null;
    /// <summary>The local player has a PC bang grade above 0 (PC::FUN_141658f30).</summary>
    public Func<bool> PcBang = () => false;
    /// <summary>CGameRule::GetQuestAdditionalRewardRate(type, subtype, index): the event rate in 1/10000, 0 without an event.</summary>
    public Func<int, int, int, uint> AdditionalRate = (_, _, _) => 0;
    /// <summary>CGameRule::GetQuestAdditionalRewardItemRate(type, subtype, itemId).</summary>
    public Func<int, int, int, uint> AdditionalItemRate = (_, _, _) => 0;
    /// <summary>UIRewardNotify::FUN_141abf230(exp, bonus) (@0x141abf230).</summary>
    public Action<long, long> ShowExpToast = (_, _) => { };
    /// <summary>UIRewardNotify::FUN_141abf450(money, bonus) (@0x141abf450).</summary>
    public Action<long, long> ShowMoneyToast = (_, _) => { };
    /// <summary>UIRewardNotify::FUN_141abf6e0(itemId, grade) (@0x141abf6e0). CQuest::ShowRewards passes the reward row's rank
    /// (questmanager_1.cpp:366-378): QuestRewardItem::LoadXml stores "rank" in the field the decomp names m_count
    /// (questdata.cpp:895-903), so the toast takes the grade colour of the rank, never the count.</summary>
    public Action<int, int> ShowItemToast = (_, _) => { };
    /// <summary>UIRewardNotify::FUN_141ac1580(icon, text, effect) (@0x141ac1580): an icon toast.</summary>
    public Action<string, string, int> ShowIconToast = (_, _, _) => { };
    /// <summary>The wedding exp toast's icon (CWeddingMission::ShowRewards).</summary>
    public const string WeddingExpIcon = "./Data/Resource/Image/ETC/wedding.png";

    /// <summary>CFieldMissionTable::GetReward(round) (fieldmissiontable.cpp:136): the exploration reward of a round, null for none.</summary>
    public Func<int, Ms2.Ui.WorldMap.FieldMissionTable.Reward> FieldMissionReward = _ => null;
    /// <summary>UIRewardNotify::FUN_141ac1950(points, subJob) (@0x141ac1950): the skill point toast.</summary>
    public Action<int, int> ShowSkillPointToast = (_, _) => { };
    /// <summary>UIRewardNotify::FUN_141ac1b50(points) (@0x141ac1b50): the stat point toast.</summary>
    public Action<int> ShowStatPointToast = _ => { };

    /// <summary>GetStampEvent's context and GetStampFlag(questId): the quest's special flag and the event's tag, null when there is no stamp event
    /// or it has no stamp for the quest (-1).</summary>
    public Func<int, (bool Special, string Tag)?> StampOf = _ => null;
    /// <summary>UIRewardNotify::ShowStampNotice(text, special, tag) (@0x141ac1730).</summary>
    public Action<string, int, string> ShowStampToast = (_, _, _) => { };

    /// <summary>Client::Constants QuestRewardSAIgnoreLevel (+0x59c0, default 10: constantsblocks.cpp:991).</summary>
    public Func<int> SaIgnoreLevel = () => DefaultSaIgnoreLevel;
    public const int DefaultSaIgnoreLevel = 10;

    /// <summary>The event bonus chat line's id, common string s_quest_additional_reward_event.</summary>
    public const string AdditionalRewardKey = "s_quest_additional_reward_event";

    string Common(string key) => table.Common(key) ?? "";

    /// <summary>The quest's data, null for a quest the table does not have (CreateQuestByType makes no object for it).</summary>
    QuestData Data(int id) => table.Quest(id);

    /// <summary>CQuest::IsComplete (@0x1416c63b0): in progress with every count at its goal.</summary>
    public bool IsComplete(int id)
    {
        var rec = book.Get(id);
        var d = Data(id);
        if (rec == null || d == null || rec.State != 1) return false;
        for (int i = 0; i < d.Conditions.Count; i++)
        {
            long have = i < rec.Progress.Length ? rec.Progress[i] : 0;
            if (have < d.Conditions[i].Goal) return false;
        }
        return true;
    }

    // ---- mode 2 and 4: ShowRewards -------------------------------------------------------------------------------------

    /// <summary>OnQuest mode 2 on a known quest: CQuest::DecodeStart (@0x1416c7960) calls ShowRewards(0) after the counts.</summary>
    public void Started(int id)
    {
        // CStoryQuest::DecodeStart (stringtable.cpp:174-185): with feature 100 and a chapter whose prologue is this quest, the reward
        // notify's toasts are blocked and the chapter book opens as that prologue, before the base class's ShowRewards(0)
        if (Data(id) is { } d && IsStoryQuest(d.Type) && ChapterBookEnabled())
        {
            int bookId = chapterBooks.FindIdByPrologue(id);
            if (bookId != 0) OpenChapterBook(bookId, false);
        }
        // stringtable.cpp:189-196: then the redirect notice of an accept that continues at the same npc
        if (Data(id) is { } s && IsStoryQuest(s.Type) && RedirectsOnAccept(id) && SubScene() == SubSceneId.Talk)
            EmitNotice(ClientFormat.Format(Common("s_quest_redirect_accept"), table.QuestName(id)), RedirectNoticeKind, false);
        ShowRewards(id, 0);
    }

    /// <summary>The kind of ShowSystemNotice(text, 3, 0) the redirect notices pass (stringtable.cpp:194, :238).</summary>
    public const int RedirectNoticeKind = 3;
    /// <summary>CFeatureManager::IsFeatureEnabled(0x6e) ("QuestProgress"): the redirects of FUN_14074b840 / FUN_14074b950.</summary>
    public Func<bool> QuestProgressEnabled = () => true;
    /// <summary>GFxSceneService::GetSubSceneId; the redirect notices show only in the talk's sub scene (0x6200031).</summary>
    public Func<int> SubScene = () => SubSceneId.Field;

    /// <summary>
    /// FUN_14074b840 (questdata.cpp:1704): the quest has data with no conditions and its start npc is its complete npc, with feature
    /// 0x6e on: accepting it leads straight on at that npc.
    /// </summary>
    public bool RedirectsOnAccept(int id) =>
        QuestProgressEnabled() && Data(id) is { } d && d.Conditions.Count == 0 && d.StartNpc == d.CompleteNpc;

    /// <summary>
    /// FUN_14074b950 (questdata.cpp:1721): with feature 0x6e on, the quest has exactly one following quest, which has data and
    /// starts at this quest's complete npc: completing it leads straight on to that quest.
    /// </summary>
    public bool RedirectsOnComplete(int id) =>
        QuestProgressEnabled() && Data(id) is { Following.Count: 1 } d && Data((int)d.Following[0]) is { } next && next.StartNpc == d.CompleteNpc;

    /// <summary>CFeatureManager::IsFeatureEnabled(100): the chapter book (stringtable.cpp:178, :222).</summary>
    public Func<bool> ChapterBookEnabled = () => true;
    /// <summary>The chapter book table (Table/chapterBook.xml); the empty table opens nothing.</summary>
    public Ms2.Formats.World.ChapterBookTable ChapterBooks { set => chapterBooks = value; }
    Ms2.Formats.World.ChapterBookTable chapterBooks = new(Array.Empty<System.Xml.Linq.XElement>());
    /// <summary>RewardNotify.BlockToasts, then UIChapterBook with the chapter book id as the prologue or the epilogue
    /// (FUN_140e0a850 / FUN_140e0a890).</summary>
    public Action<int, bool> OpenChapterBook = (_, _) => { };

    /// <summary>
    /// GetChapterBookIdByEpilogue (questmanager_2.cpp:1810): the first chapter whose epilogue is the quest and whose prologue quest is rewarded, else 0.
    /// </summary>
    public int ChapterBookByEpilogue(int id)
    {
        foreach (var b in chapterBooks.GetByEpilogue(id))
            if (book.Get(b.Prologue) is { State: 2 }) return b.Id;
        return 0;
    }

    /// <summary>
    /// CQuest::ShowRewards (@0x1416c7310, questmanager_1.cpp:318-386). Without the local player or the quest's data nothing is
    /// shown. The event bonus flag is set by any of the 8 rates of the quest's (type, repeat) key; the reward notify (when loaded)
    /// gets the exp toast (exp times the hot time and event bonus, the bonus part only for a quest from the ignore level up), the
    /// meso toast, then the complete choice items that fit the job group (reward 1) or the accept items (reward 0), each toast
    /// with the item's event rate checked. A complete adds the chat line s_quest_additional_reward_event when the event flag is set.
    /// On accept the exp and meso readers are disabled (FUN_140761ba0 / cc0 with 0) and read 0.
    /// </summary>
    public void ShowRewards(int id, int reward)
    {
        BaseRewards(id, reward);
        // CWeddingMission::ShowRewards (@0x140d73600, unit_140d72a60_questmissionclasses.cpp:247-258): after the base, a rewarded
        // wedding quest (type 10) with wedding exp adds the icon toast s_system_quest_reward_wedding_exp(exp) with the wedding
        // picture, when the reward notify is there (no local player check of its own)
        if (reward != 0 && Data(id) is { Type: 10 } w && w.Complete.WeddingExp != 0 && HasRewardNotify())
            ShowIconToast(WeddingExpIcon, ClientFormat.Format(Common("s_system_quest_reward_wedding_exp"), w.Complete.WeddingExp), 0);
    }

    /// <summary>CQuest::ShowRewards itself (see <see cref="ShowRewards"/>).</summary>
    void BaseRewards(int id, int reward)
    {
        if (!HasLocalPlayer() || Data(id) is not { } d) return;
        int type = d.Type, subtype = d.Repeat;
        bool eventBonus = false;
        for (int i = 0; i < 8; i++)
            if (AdditionalRate(type, subtype, i) != 0) { eventBonus = true; break; }
        if (HasRewardNotify())
        {
            bool useBonus = d.Level >= SaIgnoreLevel();
            var ctx = new QuestRewards.Context(PlayerLevel(), GuildNpcLevel());
            long exp = reward != 0 ? table.Rewards.Exp(d, ctx) : 0;
            if (exp != 0)
            {
                float multiplier = 0;
                uint bonus = AdditionalRate(type, subtype, 0);
                if (bonus != 0) multiplier = (float)bonus / 10000.0f;
                long extra = 0;
                if (useBonus && HotTimeAdded(0x31) is { } added) extra = Added(exp, added);
                else if (useBonus)
                {
                    float rate = 1.0f + (float)HotTimeTotal(PcBang()) / 1000.0f;
                    extra = (long)((float)exp * rate - (float)exp);
                }
                exp = (long)((float)exp * (1.0f + multiplier));
                ShowExpToast(exp, extra);
            }
            long money = reward != 0 ? table.Rewards.Meso(d, ctx) : 0;
            if (money != 0)
            {
                float multiplier = 0;
                uint bonus = AdditionalRate(type, subtype, 1);
                if (bonus != 0) multiplier = (float)bonus / 10000.0f;
                long extra = useBonus && HotTimeAdded(0x32) is { } added ? Added(money, added) : 0;
                money = (long)((float)money * (1.0f + multiplier));
                ShowMoneyToast(money, extra);
            }
            if (reward != 0)
            {
                var rows = d.Complete.ChoiceRewards;
                for (int i = 0; i < rows.Count; i++) Row(rows[i], i, d.Complete.ForEveryone, 0);
            }
            else
            {
                var rows = d.AcceptRewards;
                for (int i = 0; i < rows.Count; i++) Row(rows[i], i, d.AcceptForEveryone, rows.Count);
            }

            static long Added(long value, (float Rate, float Flat) by) =>
                (long)((float)value * (by.Rate + 1.0f) + (float)(long)by.Flat - (float)value);

            // one Korean list, whose rows from the index "korean" on ask for the job; the global client's (GMS2 @0x140be1670) two lists: the
            // first for everybody, the second asks for the job and does not look at the event's item rate
            void Row(Ms2.Quest.QuestRewardItem item, int at, int? everybody, int korean)
            {
                if (at >= (everybody ?? korean) && (item.ItemId == 0 || !ItemFitsJob(item.ItemId, JobGroup()))) return;
                ShowItemToast(item.ItemId, item.Rank);
                if ((everybody is not { } first || at < first) && AdditionalItemRate(type, subtype, item.ItemId) != 0) eventBonus = true;
            }
        }
        if (eventBonus && reward != 0 && Common(AdditionalRewardKey) is { Length: > 0 } line) Line(line, SystemLine);
    }

    // ---- mode 3 ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// CQuest::DecodeProgress (@0x1416c7a60): ShowProgress for each counted condition whose count changed (the progress sound is
    /// <see cref="Hud.QuestSounds"/>'s). <paramref name="before"/> is what the quest held before the packet.
    /// </summary>
    public void ProgressDecoded(int id, long[] before)
    {
        if (Data(id) is not { } d || book.Get(id) is not { } rec) return;
        int count = Math.Min(rec.Progress.Length, d.Conditions.Count);
        for (int i = 0; i < count; i++)
        {
            if (!QuestBook.IsConditionTypeCounted(d.Conditions[i].Type)) continue;
            long was = i < before.Length ? before[i] : 0;
            if (rec.Progress[i] != was) ShowProgress(d, i);
        }
    }

    /// <summary>
    /// CQuestManager::UpdateQuestProgress (@0x1416cef90, questmanager_2.cpp:1418-1421): a recount with silent 0 that raised a
    /// condition's count (<see cref="QuestBook.ProgressRecounted"/>) shows that condition's progress, quest->ShowProgress(i). The
    /// sound and the guide trigger that follow are <see cref="QuestRecountShow"/>'s.
    /// </summary>
    public void Recounted(int id, int index)
    {
        if (Data(id) is { } d) ShowProgress(d, index);
    }

    /// <summary>
    /// CQuest::ShowProgress (@0x1416c6ec0) and its overrides: the condition's text (the mission summary for a guide or wedding
    /// quest), its tags stripped, the first line to the main player info's message feed. CDailyMission adds a chat line once the
    /// quest is complete; CEventMission shows only the level package notice.
    /// </summary>
    void ShowProgress(QuestData d, int index)
    {
        if (d.Type == 5)
        {
            if (d.EventMission == 1 && IsComplete(d.Id)) EmitNotice(Common("s_event_mission_levelpackage_complete"), 3, true);
            return;
        }
        if (index >= d.Conditions.Count) return;
        string category = d.Type switch { 3 => GuideCategory, 10 => WeddingCategory, _ => QuestCategory };
        string text = d.Type is 3 or 10 ? table.QuestSummary(d.Id, index, state()) : table.ConditionText(d.Id, index, state());
        text = Ms2.Formats.World.ReservedWords.StripTags(text);
        if (HasPlayerInfo() && FirstLine(text) is { } first) AppendMessage(first, category);
        if (d.Type == 3 && IsComplete(d.Id))
        {
            string key = d.GuideType switch
            {
                1 or 2 => "s_recommend_contents_reward_notify_levelup",
                3 or 4 or 5 => "s_recommend_contents_reward_notify_dailymission",
                _ => "",
            };
            if (key.Length != 0 && Common(key) is { Length: > 0 } line) Line(line, SystemLine);
        }
    }

    /// <summary>FUN_14025a680(text, lines, "\n"): the tokens between line feeds; the first one, null when there is none.</summary>
    static string FirstLine(string text) =>
        (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } lines ? lines[0] : null;

    // ---- mode 4 ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The quest's Complete: CStoryQuest::Complete (@0x14180f2c0): the banner of the quest's notify effect with s_quest_complete_ui_effect and the
    /// chapter's name, for 3000 ms and without a sound, when the quest has an effect (the reward sound is
    /// <see cref="Hud.QuestSounds"/>'s), the chapter book's epilogue and the redirect notice; then CQuest::Complete's
    /// <see cref="ShowRewards"/>(1); then CDailyMission::Complete's mission point line.
    /// </summary>
    public void Rewarded(int id)
    {
        if (Data(id) is not { } d) return;
        if (IsStoryQuest(d.Type) && d.CompleteUiEffect != -1) Banner(d.CompleteUiEffect, BannerText(d), BannerDuration);
        // CStoryQuest::Complete (stringtable.cpp:222-232): after the banner, with feature 100 and a rewarded prologue, the toasts block
        // and the chapter book opens as the epilogue, before the base class's ShowRewards(1)
        if (IsStoryQuest(d.Type) && ChapterBookEnabled() && ChapterBookByEpilogue(id) is var bookId and not 0) OpenChapterBook(bookId, true);
        // stringtable.cpp:233-240: then the redirect notice of a complete that leads on to the quest at the same npc
        if (IsStoryQuest(d.Type) && RedirectsOnComplete(id) && SubScene() == SubSceneId.Talk)
            EmitNotice(ClientFormat.Format(Common("s_quest_redirect_complete"), table.QuestName(id)), RedirectNoticeKind, false);
        // CQuest::Complete (@0x1416c7bd0, questmanager_1.cpp:420-426), which every kind's Complete calls first (CDailyMission's
        // line below comes after it): ShowRewards(1)
        ShowRewards(id, 1);
        // CDailyMission::Complete (@0x140d72c70, unit_140d72a60_questmissionclasses.cpp:130-135): a daily pick mission (guide
        // type 3 or 4) adds the chat line s_daily_mission_reward_mission_point with its complete reward's missionPoint, kind 7
        if (d.Type == 3 && d.GuideType is 3 or 4)
            Line(ClientFormat.Format(Common("s_daily_mission_reward_mission_point"), d.Complete.MissionPoint), MissionPointLine);
        // CFieldMission::Complete (@0x140d72df0, unit_140d72a60_questmissionclasses.cpp:145-167): after CQuest::Complete, the round of the
        // field missions completed so far (CountCompletedQuests80) may pay stat or skill points
        if (d.Type == 4) FieldMissionPoints();
        // CEventMission::Complete (@0x140d73190, :185-198): a stamp event mission (m_78 == 2) shows the stamp notice
        if (d.Type == 5 && d.EventMission == 2) StampNotice(id);
    }

    /// <summary>
    /// The stamp notice of CEventMission::Complete: nothing without a stamp event that has a stamp for the quest (GetStampFlag -1) or without
    /// the reward notify; else ShowStampNotice(s_stampevent_quest_complete with the quest's name, whether the stamp is special, the event's tag).
    /// </summary>
    void StampNotice(int id)
    {
        if (StampOf(id) is not { } stamp || !HasRewardNotify()) return;
        ShowStampToast(ClientFormat.Format(Common("s_stampevent_quest_complete"), table.QuestName(id)), stamp.Special ? 1 : 0, stamp.Tag);
    }

    /// <summary>
    /// The point toast of CFieldMission::Complete: nothing without the round's reward or the reward notify; a skill point round (3)
    /// shows the skill point toast of its value and sub job and the chat line s_reward_notify_skill_point (s_reward_notify_skill_point_sub_1
    /// for sub job 2), a stat point round (2) the stat point toast and the line s_reward_notify_stat_point. An item round shows
    /// nothing here (OnQuest mode 0x1a shows it).
    /// </summary>
    void FieldMissionPoints()
    {
        if (FieldMissionReward(book.CompletedFieldMissions()) is not { } row || !HasRewardNotify()) return;
        switch (row.Type)
        {
            case 3:
                ShowSkillPointToast(row.Value, row.SubJobLevel);
                Line(ClientFormat.Format(Common(row.SubJobLevel == 2 ? "s_reward_notify_skill_point_sub_1" : "s_reward_notify_skill_point"), row.Value), SystemLine);
                break;
            case 2:
                ShowStatPointToast(row.Value);
                Line(ClientFormat.Format(Common("s_reward_notify_stat_point"), row.Value), SystemLine);
                break;
        }
    }

    /// <summary>The chat line kind of CDailyMission::Complete's mission point line (FUN_1412751b0(text, 7)).</summary>
    public const int MissionPointLine = 7;

    /// <summary>The banner text: s_quest_complete_ui_effect with GetChapterName(chapterID).</summary>
    public string BannerText(QuestData d) =>
        ClientFormat.Format(Common("s_quest_complete_ui_effect"), table.ChapterText(d.Chapter)?.Name ?? "");

    // ---- mode 7 ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// CQuest::ShowExpired (@0x1416c7c40): ShowSystemNotice(s_quest_expired_auto_giveup with the quest's name, 1, 1). The event
    /// and mentoring missions show none, and the level boost daily mission (guide type 2) none.
    /// </summary>
    public void Expired(int id)
    {
        if (Data(id) is not { } d || d.Type is 5 or 7 || (d.Type == 3 && d.GuideType == 2)) return;
        EmitNotice(ClientFormat.Format(Common("s_quest_expired_auto_giveup"), table.QuestName(id)), 1, true);
    }

    // ---- mode 0 ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// CQuestManager::ShowQuestErrorMessage (@0x1416cde50): codes 1 to 4 are the message boxes of common strings 0x5ee, 0x5ef,
    /// 0x5f0 and 0x5f2; 5 the message box s_quest_error_fail_complete_by_dead; 7 the notice
    /// s_alliance_quest_completion_ticket_error with the ticket item's name. Any other code shows nothing. Every code, shown or
    /// not, then ends an open talk (SendNpcTalkMode0, questmanager_2.cpp:1205: the talk window's reset after a failed quest
    /// request). Returns whether anything was shown.
    /// </summary>
    public bool Error(int code)
    {
        bool shown = ShowError(code);
        EndTalk();
        return shown;
    }

    bool ShowError(int code)
    {
        switch (code)
        {
            case 1: MessageBox(CommonById(0x5ee)); return true;
            case 2: MessageBox(CommonById(0x5ef)); return true;
            case 3: MessageBox(CommonById(0x5f0)); return true;
            case 4: MessageBox(CommonById(0x5f2)); return true;
            case 5: MessageBox(Common("s_quest_error_fail_complete_by_dead")); return true;
            case 7:
                EmitNotice(ClientFormat.Format(Common("s_alliance_quest_completion_ticket_error"), TicketItemName() ?? ""), 1, true);
                return true;
            default: return false;
        }
    }
}
