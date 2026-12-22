using System.Globalization;
using Ms2.Avm2;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using QuestRecord = Ms2.Quest.QuestRecord;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIAllianceQuestDialog (UI id 0x4f50, ms2/client/ms2/uialliancequestdialog.h, movie uialliancequestdialog): the alliance officer's
/// window, opened by the server's talk ui open for an officer npc (the alliance of the npc's kind, CFameTable::GetAllianceByNpc). The
/// header shows the fame grade and gauge (setData), the left the officer's portrait, name and line (setNpc), the list the alliance's
/// quests (m_list) with their reward, grade, choice rewards, completion ticket cost and an accept / complete button; m_acceptAll and
/// m_completeAll ask for every daily and weekly quest at once.
/// STILL-OPEN: the ticket shortage box's yes opens the meret market (CUIService::FUN_141add520, uiservice.cpp:1129), not ported:
/// the host gets <see cref="OpenMeretMarket"/>. CAllianceQuest::DecodeStart / Complete (stringtable.cpp:408-436) clear a quest's
/// notice kind when it is one of the collected accept-all / complete-all ids (<see cref="IsAcceptableQuest"/>); that quest class is
/// not ported.
/// </summary>
public sealed class AllianceQuestDialogController : UiController
{
    public override string TypeName => "AllianceQuestDialog";      // GetTypeName (@0x140bf6290)
    public override string Movie => "uialliancequestdialog";
    protected override string EntityMethod => "setData";

    /// <summary>vfunc_48: the dialog's UI id (the talk ui open's id, NpcTalkUi.FameId).</summary>
    public const int UiId = 0x4f50;
    /// <summary>CanUseCompletionTicket's feature (CFeatureManager::IsFeatureEnabled(0xef)).</summary>
    public const int TicketFeature = 0xef;
    /// <summary>The completion ticket's item tag (GetItemCountByTag / GetTagItemId 0xd1).</summary>
    public const int TicketTag = 0xd1;
    /// <summary>vfunc_o178_2: a rewarded quest of this type closes the window.</summary>
    public const int CloseQuestType = 9;

    public QuestTable Quests;
    /// <summary>CQuestManager: the records and vfunc_1 (CanStart).</summary>
    public IQuestState State;
    /// <summary>CQuestManagerCommon's context: the daily and weekly flags.</summary>
    public IQuestContext Context;
    /// <summary>The group picks (QuestDataTable::FUN_14074e6c0) and their seed (FUN_140747000).</summary>
    public QuestRules Rules;
    /// <summary>The fame table and the character's points.</summary>
    public FameTexts Fame = new();
    /// <summary>DAT_143abdc30: the talk npc's id.</summary>
    public int NpcId;
    /// <summary>CNpcData::GetKind of the talk npc: its alliance is the officer kind's (FUN_140bf6af0).</summary>
    public int NpcKind;
    /// <summary>The talk npc's scripts (GetNpcPickTalk / FindNpcTalkByTag), null for none.</summary>
    public NpcScriptTable.Npc NpcScripts;

    /// <summary>A talk content's text with its "$script:..$" object words replaced (NpcScriptTable.ObjectText or Resolve); null
    /// leaves the text as it is. <see cref="SetNpc"/> also expands value words ($MyPCName$, $male:..,female:..$) through
    /// CReservedWordTable::ReplaceValueWords (reservedwordtable.cpp:179-180, uitalkcinematic.cpp:1041).</summary>
    public Func<string, string> ScriptText;
    /// <summary>NpcDataTableCli::GetIllust: the npc's illust name.</summary>
    public Func<int, string> NpcIllust = _ => "";
    /// <summary>g_143ab2a90.GetItemCountByTag(tag, 0): the bag's count of a tag's items.</summary>
    public Func<int, int> ItemCountByTag = _ => 0;
    /// <summary>FUN_140710590: the packet out.</summary>
    public Action<IOutPacket> Send = _ => { };
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>SendNpcTalkMode0: the talk's end (NpcTalk 1); null sends the packet through <see cref="Send"/>.</summary>
    public Action EndTalk;

    /// <summary>onShop: the shop window (0x4e3b) closes when open, else opens.</summary>
    public event Action ToggleShop;
    /// <summary>CEffectService::PlayVoiceAt the local player: the npc line's voice.</summary>
    public event Action<string> PlayVoice;
    /// <summary>CUIService::FUN_141add520 (text, item name): the ticket shortage box whose yes opens the meret market.</summary>
    public event Action<string, string> OpenMeretMarket;

    readonly List<int> acceptable = new();      // m_1c0
    readonly List<int> completable = new();     // m_1e0

    /// <summary>m_180: the list's item binder (named after the type).</summary>
    ItemSlotBinder Binder => binderField ??= new ItemSlotBinder(Model, TypeName);
    ItemSlotBinder binderField;

    /// <summary>FUN_140bf6af0: the talk npc's alliance.</summary>
    public int Alliance => Fame.Table.GetAllianceByNpcKind(NpcKind);

    /// <summary>vfunc_67 (@0x140bf62e0): the binder cleared, UIDialog's, then the talk ends (SendNpcTalkMode0).</summary>
    public override void Close()
    {
        binderField?.Clear();
        base.Close();
        if (EndTalk != null) EndTalk();
        else Send(new NpcTalkEndRequest());
    }

    /// <summary>
    /// OnLoadComplete (@0x140bf6360): UIDialog's, then the list (FUN_140bf7630), the npc (FUN_140bf70f0), the header
    /// (SetFameHeader) and the two all buttons enabled by CanAcceptAllQuests / CanCompleteAllQuests.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        RefreshList();
        SetNpc();
        SetFameHeader();
        if (Host.Child("m_acceptAll") is { } a) Host.Set(a, "enabled", CanAcceptAllQuests());
        if (Host.Child("m_completeAll") is { } c) Host.Set(c, "enabled", CanCompleteAllQuests());
    }

    /// <summary>
    /// vfunc_28 (@0x140bf6520): onAccept a quest (complete: NpcTalk 8 with kind 2; else when it can start: kind 0), onShop toggles
    /// the shop, onTalk NpcTalk 9, onTicket the completion ticket, onAcceptAll / onCompleteAll a confirm box whose yes sends Quest
    /// 0x22 / 0x23.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("onAccept", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 })
            {
                int q = (int)Rt.ToUint32(args[0]);
                if (IsQuestComplete(q)) Send(new NpcTalkAllianceQuestRequest(q, 2));
                else if (CanStart(q)) Send(new NpcTalkAllianceQuestRequest(q, 0));
            }
            return true;
        }
        if (name.Equals("onShop", StringComparison.OrdinalIgnoreCase)) ToggleShop?.Invoke();
        else if (name.Equals("onTalk", StringComparison.OrdinalIgnoreCase)) Send(new NpcTalkAllianceRequest());
        else if (name.Equals("onTicket", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) UseTicket((int)Rt.ToUint32(args[0]));
        }
        else if (name.Equals("onAcceptAll", StringComparison.OrdinalIgnoreCase))
        {
            if (CanAcceptAllQuests())
                Confirm("s_quest_alliance_accept_all_confirm", () => { Send(new QuestAllianceAcceptAllRequest()); CollectAcceptableQuests(); });
        }
        else if (name.Equals("onCompleteAll", StringComparison.OrdinalIgnoreCase) && CanCompleteAllQuests())
            Confirm("s_quest_alliance_complete_all_confirm", () => { Send(new QuestAllianceCompleteAllRequest()); CollectCompletableQuests(); });
        return base.OnCallback(name, args);
    }

    /// <summary>FUN_140d74090: a type 1 box of the common text; yes (button 0) runs the answer (SendQuestMode34 / 35).</summary>
    void Confirm(string key, Action yes) =>
        ShowBox(MessageBoxQueue.CreateWithCallback(Str(key), 1, (button, _) =>
        {
            if (button == 0) yes();
            return true;
        }));

    /// <summary>vfunc_o178_2 (@0x140bf6a90), a quest rewarded: a type 9 quest closes the window.</summary>
    public void OnQuestRewarded(int questId)
    {
        if (Quests?.Quest(questId)?.Type == CloseQuestType) Close();
    }

    // ---- the header and the npc ----

    /// <summary>
    /// SetFameHeader (@0x140bf6ef0): setData {fameStr (GetCurrentFameGradeText: s_alliance_quest_current_fame_grade of the grade
    /// name), allianceStr (GetDailyMissionText: s_alliance_quest_daily_mission of the alliance name), currentFame, maxFame,
    /// famePoint (GetFamePointProgress), alliance (the symbol)}.
    /// </summary>
    public void SetFameHeader()
    {
        if (Host?.Entity == null) return;
        int a = Alliance;
        var (current, max, text) = Fame.Progress(a);
        Host.Invoke("setData", Host.Obj(
            ("fameStr", Fmt("s_alliance_quest_current_fame_grade", Fame.GradeName(a))),
            ("allianceStr", Fmt("s_alliance_quest_daily_mission", Fame.AllianceName(a))),
            ("currentFame", current), ("maxFame", max), ("famePoint", text),
            ("alliance", Fame.AllianceSymbol(a) ?? "")));
    }

    /// <summary>Streamer mode switched: the npc's words name the player, said again without the voice.</summary>
    public override void OnStreamerModeChanged()
    {
        if (!IsClosed && Host?.Entity != null) SetNpc(false);
    }

    /// <summary>
    /// FUN_140bf70f0 (@0x140bf70f0): the npc's select talk; with a limit text its "limitFameGrade" talk; with a requirement text the
    /// season's LimitNpcScriptTag talk (no season: nothing is set). The talk's first page gives the line (its voice plays at the
    /// local player). setNpc {imgPath (FUN_140cc2c70: ILLUST_PATH + illust + ".dds", "" for none), npcName (with the title),
    /// npcScript}.
    /// </summary>
    public void SetNpc() => SetNpc(true);

    void SetNpc(bool voice)
    {
        if (Host?.Entity == null) return;
        var script = NpcScripts?.Select;
        if (LimitText().Length != 0) script = NpcScripts?.ByTag("limitFameGrade");
        if (RequirementText().Length != 0)
        {
            if (Fame.Table.GetSeason(Alliance) is not { } season) return;
            script = NpcScripts?.ByTag(season.LimitNpcScriptTag);
        }
        string text = "";
        if (script is { Contents.Count: > 0 })
        {
            var page = script.Contents[0];
            text = page.Text == null ? "" : ScriptText?.Invoke(page.Text) ?? page.Text;
            if (text.Length > 0 && Model?.Tables is { } tables)
                text = tables.ReservedWords.ReplaceValueWords(text,
                    Model.ShownSelfName,
                    Model.HasLocalPlayer ? Model.Player.Gender : null);
            if (voice && !string.IsNullOrEmpty(page.VoiceId) && Model.HasLocalPlayer) PlayVoice?.Invoke(page.VoiceId);
        }
        Host.Invoke("setNpc", Host.Obj(
            ("imgPath", IllustPath(NpcIllust(NpcId))),
            ("npcName", Model.Tables?.NpcNameWithTitle(NpcId) ?? ""),
            ("npcScript", text)));
    }

    /// <summary>FUN_140cc2c70 (commonresource.cpp:57): "" for no name, else ILLUST_PATH + name + ".dds".</summary>
    string IllustPath(string name) =>
        string.IsNullOrEmpty(name) ? "" : (Model.Tables?.CommonResource("ILLUST_PATH") ?? "") + name + ".dds";

    // ---- the list ----

    /// <summary>
    /// FUN_140bf7630 (@0x140bf7630): the alliance's quests with data, less a repeat 0 one without a record that cannot start or is
    /// rewarded, a repeat 2 one without a record that cannot start or without the daily flag, a repeat 3 one without a shown quest
    /// (FUN_140bf9580); in CompareQuestOrder's order. m_list emptied (cleanUp, resetRenderer); a requirement text gives one row of
    /// it alone; else a row per quest (<see cref="Row"/>); then validateNow.
    /// </summary>
    public void RefreshList()
    {
        if (Host?.Entity == null || Host.Child("m_list") is not { } list) return;
        var shown = ListQuests();
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
        Host.Invoke(list, "resetRenderer");
        binderField?.Clear();
        string require = RequirementText();
        if (require.Length != 0)
        {
            if (!Rt.IsNullish(dp))
                Host.Invoke(dp, "push", Host.Obj(("group", ""), ("desc", ""), ("exp", ""), ("enabled", 0), ("buttonStr", ""), ("complete", require)));
        }
        else
        {
            string limit = LimitText();
            foreach (var q in shown)
                if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", Host.Obj(Row(q, limit).ToArray()));
        }
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }

    /// <summary>FUN_140bf7630's filter and sort: the quests the list shows, in order.</summary>
    public List<QuestData> ListQuests()
    {
        var quests = new List<QuestData>();
        if (Quests == null) return quests;
        foreach (uint id in Quests.QuestIdsByAlliance(Alliance))
        {
            int q = (int)id;
            if (Quests.Quest(q) is not { } d) continue;
            if (d.Repeat == 0)
            {
                if (Record(q) == null && !CanStart(q)) continue;
                if (IsRewarded(q)) continue;
            }
            else if (d.Repeat == 2)
            {
                if (Record(q) == null && !CanStart(q)) continue;
                if ((Context?.DailyCount(q) ?? 0) == 0) continue;      // GetDailyCompletedFlag
            }
            else if (d.Repeat == 3)
            {
                if (ShownQuest(q) == 0) continue;
            }
            quests.Add(d);
        }
        // CompareQuestOrder (@0x140bfa2d0) under std::sort: state order 0 (startable, or accepted and not rewarded) before 1
        // (no record, or rewarded); the same state by the repeat order (GetRepeatSortOrder: 0, 3, 2, others) then the rank (m_50).
        // FUN_140bfa200 returns only 0 or 1, so the compare is a strict weak order; OrderBy keeps the table order on ties.
        return quests.OrderBy(d => StateOrder(d.Id)).ThenBy(d => RepeatOrder(d.Repeat)).ThenBy(d => d.Rank).ToList();
    }

    /// <summary>FUN_140bfa200 (@0x140bfa200): 0 when the quest can start, 1 without a record, else rewarded (1) or not (0).</summary>
    int StateOrder(int q)
    {
        if (CanStart(q)) return 0;
        if (Record(q) == null) return 1;
        return IsRewarded(q) ? 1 : 0;
    }

    /// <summary>GetRepeatSortOrder (@0x140bfa1b0).</summary>
    static int RepeatOrder(int repeat) => repeat switch { 0 => 0, 3 => 1, 2 => 2, _ => 3 };

    /// <summary>
    /// A quest's row (FUN_140bf7630): id, group (the name), desc (DescFameUI), grade (the rank's letter, "Special" for property bit 0),
    /// exp (the fame point and exp reward lines), expIcon, bind1 / bind2 (the first two choice rewards), ticketStr (the completion
    /// ticket cost when usable), complete (the limit text, else for a quest that cannot start: the reset time when rewarded, or
    /// without a record the reset time or the rumble warning by the shown quest), enabled and buttonStr (accept when it can start,
    /// else complete, enabled when complete).
    /// </summary>
    public List<(string, object)> Row(QuestData d, string limit)
    {
        int q = d.Id;
        int fame = Quests.Rewards.FamePoint(d);
        long exp = Quests.Rewards.Exp(d, new QuestRewards.Context(Pc.Level, 0));
        string reward = "";
        if (fame != 0) reward += Fmt("s_alliance_quest_reward_fame_point", AchieveTexts.Group(fame));
        if (exp != 0)
        {
            if (reward.Length != 0) reward += "\n";
            reward += Fmt("s_alliance_quest_reward_exp", NumberText.Group(exp.ToString(CultureInfo.InvariantCulture)));
        }
        string grade = d.Special ? "Special" : GradeLetter(d.Rank);
        var row = new List<(string, object)>
        {
            ("id", (uint)q), ("group", Quests.QuestName(q)), ("desc", Quests.QuestDescFameUI(q)), ("grade", grade),
            ("exp", reward), ("expIcon", exp != 0),
        };
        var choices = d.Complete.ChoiceRewards;
        if (choices.Count > 0) row.Add(("bind1", Binder.BindNewItem(choices[0].ItemId, choices[0].Rank, choices[0].Count)));
        if (choices.Count > 1) row.Add(("bind2", Binder.BindNewItem(choices[1].ItemId, choices[1].Rank, choices[1].Count)));
        if (CanUseCompletionTicket(q))
        {
            int cost = QuestRewards.LuaFameCompletionTicketCount(d.Alliance, d.Rank);
            if (cost > 0) row.Add(("ticketStr", Fmt("s_alliance_quest_completion_ticket_count", cost)));
        }
        bool canStart = CanStart(q);
        if (limit.Length != 0) row.Add(("complete", limit));
        else if (!canStart)
        {
            if (IsRewarded(q)) row.Add(("complete", ResetTimeText(q)));
            else if (Record(q) == null)
            {
                int prev = ShownQuest(q);
                if (IsRewarded(prev)) row.Add(("complete", ResetTimeText(q)));
                else if (IsActive(prev)) row.Add(("complete", Str("s_alliance_quest_rumble_warn")));
            }
        }
        if (canStart)
        {
            row.Add(("enabled", 1));
            row.Add(("buttonStr", Str("s_alliance_quest_accept")));
        }
        else
        {
            row.Add(("enabled", IsQuestComplete(q) ? 1 : 0));
            row.Add(("buttonStr", Str("s_alliance_quest_complete")));
        }
        return row;
    }

    /// <summary>Name_14021aa20 (commonenum.cpp:821): the rank's letter, "" past D.</summary>
    public static string GradeLetter(int rank) => rank switch { 0 => "S", 1 => "A", 2 => "B", 3 => "C", 4 => "D", _ => "" };

    /// <summary>
    /// GetQuestResetTimeText (@0x140bf6c90): a daily quest resets at the next local midnight, a weekly one at NextWeekdayStart of its
    /// reset day; the time left (FormatTimeSpan with days, hours and minutes, s_alliance_quest_complete_mission_sec when that is
    /// empty) in s_alliance_quest_complete_mission. "" for a quest without data.
    /// </summary>
    public string ResetTimeText(int q)
    {
        if (Quests?.Quest(q) is not { } d) return "";
        long now = Context?.ServerTime ?? 0, zone = Context?.ZoneOffset ?? 0;
        long reset = now;
        if (d.Repeat == 2)
        {
            var t = QuestTime.LocalTm(now, zone);
            reset = QuestTime.LocalMidnight(t.Year, t.Month, t.Day, zone) + 86400;
        }
        else if (d.Repeat == 3) reset = QuestTime.NextWeekdayStart(d.ResetType, now, zone);
        string time = Model.Tables == null ? "" : BuffTooltip.FormatTimeSpan(Model.Tables, Math.Max(0, reset - now), true, true, true, false);
        if (time.Length == 0) time = Str("s_alliance_quest_complete_mission_sec");
        return Fmt("s_alliance_quest_complete_mission", time);
    }

    // ---- the rules ----

    /// <summary>
    /// FUN_140bf9580 (@0x140bf9580): the quest itself when active, when rewarded and in its group's pick (a group quest) or with the
    /// weekly flag (no group), or when it can start; a weekly quest with an unrequire group whose requirements are met: the first
    /// picked quest of the group with a record; else 0.
    /// </summary>
    public int ShownQuest(int q)
    {
        if (IsActive(q)) return q;
        if (IsRewarded(q))
        {
            if (Quests?.Quest(q) is not { } r) return 0;
            if (r.Require.GroupId != 0)
            {
                if (Picked(r) is { } picked && picked.Contains((uint)q)) return q;
            }
            else if ((Context?.WeeklyCount(q) ?? 0) != 0) return q;
        }
        if (CanStart(q)) return q;
        if (Quests?.Quest(q) is not { } d) return 0;
        if (d.Repeat == 3 && d.Require.UnrequireGroup.Length != 0)
        {
            if (!AreQuestRequirementsMet(d)) return 0;
            for (int i = 0; i < d.Require.UnrequireGroup.Length; i++)
                if (Picked(d) is { } picked)
                    foreach (uint p in picked)
                        if (Record((int)p) != null) return (int)p;
        }
        return 0;
    }

    /// <summary>QuestDataTable::FUN_14074e6c0 of the quest's group with its seed; null when the selector or seed is unknown.</summary>
    List<uint> Picked(QuestData d) => Rules?.Seed(d) is int seed ? Rules.Pick(d.Require.GroupId, seed) : null;

    /// <summary>
    /// AreQuestRequirementsMet (@0x140bf9a40): the required alliance's grade (FUN_140931250) reaches the fame grade (when both are
    /// set) and every required quest is rewarded.
    /// </summary>
    public bool AreQuestRequirementsMet(QuestData d)
    {
        if (d.Require.Alliance != 0 && d.Require.FameGrade != 0 && Fame.Grade(d.Require.Alliance) < d.Require.FameGrade) return false;
        foreach (uint r in d.RequireQuest)
            if (r != 0 && !IsRewarded((int)r)) return false;
        return true;
    }

    /// <summary>
    /// GetRequirementText (@0x140bf9bd0): with the alliance's season and a local player, below the season's level or without its
    /// quest rewarded: s_alliance_quest_require_condition(level, the quest's name); else "".
    /// </summary>
    public string RequirementText()
    {
        if (Fame.Table.GetSeason(Alliance) is not { } s || !Model.HasLocalPlayer) return "";
        if (Pc.Level < s.RequireLv || !IsRewarded(s.RequireQuest))
            return Fmt("s_alliance_quest_require_condition", s.RequireLv, Quests?.QuestName(s.RequireQuest) ?? "");
        return "";
    }

    /// <summary>
    /// FUN_140bf9e10 (@0x140bf9e10): each fameLimit row of the alliance whose other alliance's grade is below the row's, as
    /// s_alliance_quest_limit_alliance(name, grade name) joined by s_alliance_quest_limit_alliance_delimeter, in
    /// s_alliance_quest_limit_alliance_condition; "" when none is short.
    /// </summary>
    public string LimitText()
    {
        if (Fame.Table.GetLimit(Alliance) is not { } limit) return "";
        string all = "";
        foreach (var (other, grade) in limit)
        {
            if (Fame.Grade(other) >= grade) continue;
            if (all.Length != 0) all += Str("s_alliance_quest_limit_alliance_delimeter");
            all += Fmt("s_alliance_quest_limit_alliance", Fame.AllianceName(other), Fame.GradeNameOf(grade));
        }
        return all.Length == 0 ? "" : Fmt("s_alliance_quest_limit_alliance_condition", all);
    }

    /// <summary>CanUseCompletionTicket (@0x140bf8800): the feature on, the quest's property bit 2 and the quest active.</summary>
    public bool CanUseCompletionTicket(int q) =>
        Model.IsFeatureEnabled(TicketFeature) && Quests?.Quest(q) is { AvailableCompletionTicket: true } && IsActive(q);

    /// <summary>CanAcceptAllQuests (@0x140bf8900): a daily or weekly alliance quest without an unrequire group that can start.</summary>
    public bool CanAcceptAllQuests() => AllianceRepeatQuests().Any(d => d.Require.UnrequireGroup.Length == 0 && CanStart(d.Id));

    /// <summary>CanCompleteAllQuests (@0x140bf8ab0): a daily or weekly alliance quest that can complete (FUN_140746ba0 gives 0).</summary>
    public bool CanCompleteAllQuests() => AllianceRepeatQuests().Any(d => CanComplete(d.Id));

    /// <summary>CollectAcceptableQuests (@0x140bf91b0): m_1c0 = the quests CanAcceptAllQuests looks for.</summary>
    void CollectAcceptableQuests()
    {
        acceptable.Clear();
        acceptable.AddRange(AllianceRepeatQuests().Where(d => d.Require.UnrequireGroup.Length == 0 && CanStart(d.Id)).Select(d => d.Id));
    }

    /// <summary>CollectCompletableQuests (@0x140bf9360): m_1e0 = the quests CanCompleteAllQuests looks for.</summary>
    void CollectCompletableQuests()
    {
        completable.Clear();
        completable.AddRange(AllianceRepeatQuests().Where(d => CanComplete(d.Id)).Select(d => d.Id));
    }

    /// <summary>IsAcceptableQuest (@0x140bf94e0): the quest was collected by the last accept-all.</summary>
    public bool IsAcceptableQuest(int q) => acceptable.Contains(q);
    /// <summary>IsCompletableQuest (@0x140bf9530): the quest was collected by the last complete-all.</summary>
    public bool IsCompletableQuest(int q) => completable.Contains(q);

    IEnumerable<QuestData> AllianceRepeatQuests()
    {
        if (Quests == null) yield break;
        foreach (uint id in Quests.QuestIdsByAlliance(Alliance))
            if (Quests.Quest((int)id) is { Repeat: 2 or 3 } d) yield return d;
    }

    /// <summary>
    /// FUN_140bf8c30 (@0x140bf8c30): with the ticket usable and a cost, the bag's tickets below the cost give the shortage text (its
    /// yes opens the meret market); else a type 1 box s_alliance_quest_completion_ticket_use(name, cost) whose yes sends Quest 0x21.
    /// </summary>
    public void UseTicket(int q)
    {
        if (!CanUseCompletionTicket(q) || Quests.Quest(q) is not { } d) return;
        int cost = QuestRewards.LuaFameCompletionTicketCount(d.Alliance, d.Rank);
        if (cost == 0) return;
        int count = ItemCountByTag(TicketTag);
        string itemName = Model.Tables?.ItemName(Model.Tables.Items.TagItemId(TicketTag)) ?? "";
        if (count < cost)
        {
            OpenMeretMarket?.Invoke(Fmt("s_alliance_quest_completion_ticket_lack", itemName), itemName);
            return;
        }
        ShowBox(MessageBoxQueue.CreateWithCallback(Fmt("s_alliance_quest_completion_ticket_use", itemName, cost), 1, (button, _) =>
        {
            if (button == 0) Send(new QuestAllianceTicketRequest(q));      // SendQuestMode33 (@0x140bf9110)
            return true;
        }));
    }

    // ---- the quest manager ----

    QuestRecord Record(int q) => State?.Get(q);
    bool CanStart(int q) => State?.CanStart(q) ?? false;
    bool IsActive(int q) => Record(q)?.IsActive ?? false;
    bool IsRewarded(int q) => Record(q)?.IsRewarded ?? false;
    /// <summary>CQuestManager::IsQuestComplete: active and its conditions done.</summary>
    bool IsQuestComplete(int q) => Record(q) is { IsActive: true, Complete: true };
    /// <summary>FUN_140746ba0 (questdata.cpp:652) giving 0: a record, not expired, active and complete.</summary>
    bool CanComplete(int q) => Record(q) is { Expired: false, IsActive: true, Complete: true };

    // ---- text ----

    string Str(string key) => Model.Tables?.Common(key) ?? "";
    string Fmt(string key, params object[] a) => ClientFormat.Format(Str(key), a);
}
