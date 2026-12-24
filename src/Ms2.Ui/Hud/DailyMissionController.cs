using System.Globalization;
using Ms2.Avm2;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIDailyMissionDialog (UI id 0x4f53, ms2/client/ms2/uidailymissiondialog.cpp): the game menu's daily mission window. Its
/// group tabs (m_groupTab) are the six daily mission groups, the recommended list (m_recommendList) the daily pick quests
/// (type 3, guide type 3 / 4) of the selected group the character has in progress or rewarded, the level guide bar
/// (m_guideBar) the mission point quests (guide type 5) and the mission point gauge (m_missionPoint) the points reached
/// against the highest step. The dialog object is kept between opens (the auto open flag carries over).
/// </summary>
public sealed class DailyMissionController : UiController
{
    public override string TypeName => "DailyMissionDialog";      // GetTypeName (@0x140bff660)
    public override string Movie => "uidailymissiondialog";
    protected override bool TweenEnabled => true;   // UIDailyMissionDialog ctor: SetTweenEnabled(1) (uidailymissiondialog.cpp:112)
    protected override string EntityMethod => "refreshClearCount";     // DailyMissionDialog's own (setPC is the guide bar's too)

    /// <summary>vfunc_48: the dialog's UI id.</summary>
    public const int UiId = 0x4f53;
    /// <summary>The feature FUN_140bffff0 checks (CFeatureManager::IsFeatureEnabled(0x92), "DailyMission").</summary>
    public const int Feature = 0x92;

    public QuestTable Table;
    /// <summary>CQuestManager's records (vfunc_o10_3, GetQuestsByStateAndGrade).</summary>
    public IQuestState State;
    /// <summary>The records one refresh pass walks: <see cref="State"/>'s list read once for the pass (each walk below would
    /// otherwise map and copy every record again; the client walks m_quests50 in place).</summary>
    IQuestState Walk => pass ?? State;
    Snapshot pass;

    /// <summary>SendQuest (@0x140c00070): Quest mode 0x18 with the quest (<see cref="Ms2.Net.Packets.QuestGuideRewardRequest"/>).</summary>
    public event Action<int> SendGuideReward;

    readonly List<string> slots = new();      // m_188
    /// <summary>m_1b0: the selected group (0 at each open).</summary>
    public int Group { get; private set; }
    /// <summary>DAT_143abdf50: the refreshes vfunc_72 applies (1 level guide, 2 recommended list, 4 counts).</summary>
    public int Pending { get; private set; }

    /// <summary>The group keys of FUN_14021a8b0 (commonenum.cpp:199's names), the tab labels' s_daily_mission_&lt;key&gt;.</summary>
    static readonly string[] GroupKeys = { "levelup", "community", "special", "specup", "farmmeso", "farmingredient" };

    /// <summary>FUN_140bffff0 (@0x140bffff0): the DailyMission feature is on and the local player has a level.</summary>
    public static bool CanOpen(UiModel model) =>
        model != null && model.IsFeatureEnabled(Feature) && model.HasLocalPlayer && model.Player.Level >= 1;

    /// <summary>vfunc_65 (@0x140bff6b0) after the check the HUD makes (<see cref="CanOpen"/>): the selected group back to 0.</summary>
    public void Opened()
    {
        Group = 0;
    }

    /// <summary>vfunc_67 (@0x140bff7d0): the bound reward slots destroyed and forgotten, then UIDialog's.</summary>
    public override void Close()
    {
        foreach (var s in slots) Model.UnregisterItemSlot(s);      // DestroyItemInfoSlot, uidailymissiondialog.cpp:152
        slots.Clear();
        base.Close();
    }

    /// <summary>OnLoadComplete (@0x140bff950): UIDialog's, then the tabs (and counts), the recommended list and the level guide.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        pass = Snapshot.Of(State);
        try
        {
            RefreshGroupTabs();
            RefreshRecommendList();
            RefreshLevelGuide();
        }
        finally { pass = null; }
    }

    /// <summary>
    /// vfunc_72 (@0x140bff8c0), each frame: while open, the pending refreshes (level guide, recommended list, counts), then
    /// none pending.
    /// </summary>
    public void Update()
    {
        if (IsClosed || Pending == 0) return;
        int p = Pending;
        pass = Snapshot.Of(State);
        try
        {
            if ((p & 1) != 0) RefreshLevelGuide();
            if ((p & 2) != 0) RefreshRecommendList();
            if ((p & 4) != 0) RefreshCounts();
        }
        finally { pass = null; }
        Pending = 0;
    }

    /// <summary>
    /// vfunc_28 (@0x140bff990), after UIDialog's: onReceiveItem asks for the reward of the quest (PopUInt); onChangeIndex
    /// selects the group (PopInt) and refills the list, while the group held before is one of the six.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("onReceiveItem", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) SendQuest((int)Rt.ToUint32(args[0]));
        }
        else if (name.Equals("onChangeIndex", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 })
            {
                int index = Rt.ToInt32(args[0]);
                if (Group >= 0 && Group < 6)
                {
                    Group = index;
                    RefreshRecommendList();
                }
            }
        }
        else return false;
        return true;
    }

    /// <summary>
    /// vfunc_49 (@0x140bffb20): with a local player, the type and the quest id; for a quest with data, "point" gives the
    /// mission point reward (FUN_140763e10, grouped), any other type the exp reward (FUN_140761ba0, grouped), each as the text
    /// tooltip with align 1.
    /// </summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (!Model.HasLocalPlayer || args is not { Length: > 0 }) return null;
        string type = Rt.ToString(args[0]);
        int id = args.Length > 1 ? (int)Rt.ToUint32(args[1]) : 0;
        if (Table?.Quest(id) is not { } q) return null;
        var tip = new AsTooltip();
        string text = type == "point" ? AchieveTexts.Group(q.Complete.MissionPoint) : NumberText.Group(Exp(q).ToString(CultureInfo.InvariantCulture));
        if (!tip.ApplyTextTooltip(text)) return null;
        tip.SetTooltipAlign(1);
        return tip;
    }

    /// <summary>
    /// vfunc_o178_8 (@0x140bffd70), a type 3 quest's event: while open, a daily pick quest (guide type 3 / 4) queues the
    /// counts and, in the selected group, updates its row; a mission point quest (guide type 5) queues the level guide.
    /// </summary>
    public void OnQuestUpdated(int id)
    {
        if (IsClosed || Host?.Entity == null) return;
        if (Table?.Quest(id) is not { Type: 3 } q) return;      // the dispatcher calls slot 8 for type 3 quests only
        switch (q.GuideType)
        {
            case 3:
            case 4:
                Pending |= 4;
                if (q.GuideGroup == Group && State?.Get(id) is { } rec) UpdateQuestRow(rec, q);
                break;
            case 5:
                Pending |= 1;
                break;
        }
    }

    /// <summary>The daily missions' reset (OnQuest mode 0x19 sets DAT_143abdf50 to 7, questmanager_2.cpp:1107): the next frame
    /// refills the point bar, the list and the counts.</summary>
    public void OnMissionsReset() => Pending = 7;

    /// <summary>
    /// SendQuest (@0x140c00070): a quest the character has, complete, with data: Quest 0x18 with it.
    /// </summary>
    void SendQuest(int quest)
    {
        if (State?.Get(quest) is not { Complete: true }) return;
        if (Table?.Quest(quest) == null) return;
        SendGuideReward?.Invoke(quest);
    }

    /// <summary>
    /// RefreshRecommendList (@0x140c001d0): the list's provider cleared, then the type 3 records in progress, then the
    /// rewarded ones (each in quest id order), of a daily pick guide type (not 1, 2 or 5) in the selected group, each row
    /// added; vfunc_24(true).
    /// </summary>
    void RefreshRecommendList()
    {
        if (Host?.Entity == null || Host.Child("m_recommendList") is not { } list) return;
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");       // FUN_1422dd1d0 (ascorelist.cpp:150)
        foreach (var (rec, q) in RecommendedRows(Table, Walk, Group))
        {
            // the row is added even when FillQuestRow left it empty (no local player), so the list keeps one row per quest
            var row = QuestRow(rec, q) ?? new List<(string, object)>();
            if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", Host.Obj(row.ToArray()));     // AddItem (ascorelist.cpp:159)
        }
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }

    /// <summary>
    /// RefreshLevelGuide (@0x140c00500): the guide bar emptied (removeAll), each mission point quest with a condition added
    /// (addLevelGuide) when its row is made; with a local player the bar's point (setPC) and the gauge ("on", "cur / max").
    /// </summary>
    void RefreshLevelGuide()
    {
        if (Host?.Entity == null) return;
        if (Host.Child("m_guideBar") is { } bar) Host.Invoke(bar, "removeAll");
        foreach (var q in Table?.CollectType3QuestsByGuideType(5) ?? new List<QuestData>())
        {
            if (q.Conditions.Count == 0) continue;
            var row = LevelGuideRow(q.Id);
            if (row != null) Host.Invoke("addLevelGuide", Host.Obj(row.ToArray()));
        }
        if (!Model.HasLocalPlayer) return;
        int cur = MissionPoints(Table, Walk), max = MaxMissionPoint(Table, Walk);
        Host.Invoke("setPC", cur);
        SetPointGauge(cur, max);
    }

    /// <summary>
    /// RefreshGroupTabs (@0x140c009b0): with a local player, the six tabs, each {label: s_daily_mission_&lt;group key&gt;
    /// (newbee for the special group below level 50), enabled: the group has a quest}; the first selected, vfunc_24(true);
    /// then the counts.
    /// </summary>
    void RefreshGroupTabs()
    {
        if (Host?.Entity == null || !Model.HasLocalPlayer) return;
        if (Host.Child("m_groupTab") is { } bar)
        {
            var dp = Host.Get(bar, "dataProvider");
            for (int g = 0; g < 6; g++)
            {
                string key = g == 2 && Pc.Level < 0x32 ? "newbee" : GroupKeys[g];
                if (!Rt.IsNullish(dp))
                    Host.Invoke(dp, "push", Host.Obj(("label", Model.Tables.Common("s_daily_mission_" + key) ?? ""),
                                                     ("enabled", GroupHasQuest(Table, Walk, g) ? 1 : 0)));
            }
            Host.Set(bar, "selectedIndex", 0);
            Host.Invoke(bar, "invalidate");
            Host.Invoke(bar, "validateNow");
        }
        RefreshCounts();
    }

    /// <summary>UpdateQuestRow (@0x140c00c10): the quest's row given to updateQuest.</summary>
    void UpdateQuestRow(QuestRecord rec, QuestData q)
    {
        var row = QuestRow(rec, q);
        if (row != null) Host.Invoke("updateQuest", Host.Obj(row.ToArray()));
    }

    /// <summary>
    /// RefreshCounts (@0x140c00cd0): refreshClearCount with each group's rewarded count, refreshSatisfiedCount with each
    /// group's complete count, then the gauge.
    /// </summary>
    void RefreshCounts()
    {
        if (Host?.Entity == null) return;
        var clear = new List<object>(6);
        var satisfied = new List<object>(6);
        for (int g = 0; g < 6; g++) clear.Add(RewardedCount(Table, Walk, g));
        for (int g = 0; g < 6; g++) satisfied.Add(SatisfiedCount(Table, Walk, g));
        Host.Invoke("refreshClearCount", new AsArray(Host.RT, clear));       // InvokeWithArray
        Host.Invoke("refreshSatisfiedCount", new AsArray(Host.RT, satisfied));
        int max = MaxMissionPoint(Table, Walk);
        int cur = MissionPoints(Table, Walk);
        SetPointGauge(cur, max);
    }

    /// <summary>The m_missionPoint clip played from "on" (vfunc_13), its textField "{0} / {1}".</summary>
    void SetPointGauge(int cur, int max)
    {
        if (Host.Child("m_missionPoint") is not { } point) return;
        Host.Invoke(point, "gotoAndPlay", "on");      // vfunc_13 (asmovieclip.cpp:111)
        if (Host.Child("textField", point) is { } text)
            Host.Set(text, "text", ClientFormat.Format("{0} / {1}", cur, max));      // SetTextW
    }

    /// <summary>
    /// FillQuestRow (@0x140c01040): with a local player, id, icon (guideIcon), desc (the quest's first summary line with
    /// #5c2b00 made #000000), satisfied (complete), completed (rewarded), exp (FUN_140761ba0), then the reward's binding and
    /// name.
    /// </summary>
    List<(string, object)> QuestRow(QuestRecord rec, QuestData q)
    {
        if (!Model.HasLocalPlayer) return null;
        string desc = (Table.QuestSummary(q.Id, 0, State) ?? "").Replace("#5c2b00", "#000000", StringComparison.Ordinal);
        var row = new List<(string, object)>
        {
            ("id", (uint)q.Id), ("icon", q.GuideIcon ?? ""), ("desc", desc), ("satisfied", rec.Complete ? 1 : 0),
            ("completed", rec.IsRewarded ? 1 : 0), ("exp", (double)Exp(q)),
        };
        BindReward(row, q, true);
        return row;
    }

    /// <summary>
    /// FillLevelGuideRow (@0x140c012d0): a mission point quest with data the character has, not state 3: id, state
    /// ("active" complete, "inactive" rewarded, else "lock"), level (its first condition's goal), levelStr
    /// (s_daily_mission_mission_point with it), then the reward's binding. Null when not shown.
    /// </summary>
    List<(string, object)> LevelGuideRow(int quest)
    {
        if (Table?.Quest(quest) is not { } q) return null;
        if (Host?.Entity == null || !Model.HasLocalPlayer) return null;
        if (State?.Get(quest) is not { } rec || rec.State == 3) return null;
        string state = rec.Complete ? "active" : rec.IsRewarded ? "inactive" : "lock";
        if (q.Conditions.Count == 0) return null;
        int level = Goal(q);
        string levelStr = ClientFormat.Format(Model.Tables.Common("s_daily_mission_mission_point") ?? "", level);
        var row = new List<(string, object)> { ("id", (uint)q.Id), ("state", state), ("level", level), ("levelStr", levelStr) };
        BindReward(row, q, false);
        return row;
    }

    /// <summary>
    /// BindRewardItem (@0x140c01790): a daily mission quest's (guide type 3 / 4 / 5) first choice reward, made as a new item
    /// (rank as the rarity) with its count, bound as "DailyMissionDialog.&lt;n&gt;" (CreateItemInfoSlot, icon type 0x415,
    /// flags 0x800; n counts the names bound since the open); itemName (string table 1) for a list row.
    /// </summary>
    void BindReward(List<(string, object)> row, QuestData q, bool withName)
    {
        if (!Model.HasLocalPlayer) return;
        if (q.GuideType is not (3 or 4 or 5) || q.Complete.ChoiceRewards.Count == 0) return;
        var reward = q.Complete.ChoiceRewards[0];
        var made = Item.Create(Model.Tables.Items, reward.ItemId, reward.Rank);     // FUN_14052b130
        if (made == null) return;
        made.SetCountClamped(reward.Count);
        string bind = string.Create(CultureInfo.InvariantCulture, $"{TypeName}.{slots.Count + 1}");
        Model.ItemSlots[bind] = new ItemInfoSlot(bind, made, 0, 0x415, 0x800);
        row.Add(("binding", bind));
        if (withName) row.Add(("itemName", Model.Tables.ItemName(reward.ItemId)));
        slots.Add(bind);
    }

    /// <summary>FUN_140761ba0(id, 1): the quest's exp reward at the player's level.</summary>
    long Exp(QuestData q) => Table.Rewards.Exp(q, new QuestRewards.Context(Pc.Level, 0));

    // ---- the record walks (CQuestManager::GetQuestsByStateAndGrade over m_quests50: the type 3 records, id order) ----

    /// <summary>GetQuestsByStateAndGrade (questmanager_2.cpp:1526): the type 3 records of the state (4: any) and guide type
    /// (0: any), in quest id order, with their data.</summary>
    public static IEnumerable<(QuestRecord Record, QuestData Data)> Type3(QuestTable table, IQuestState state, int st, int grade)
    {
        if (table == null || state == null) yield break;
        foreach (var rec in state.Records.OrderBy(r => r.Id))
        {
            if (table.Quest(rec.Id) is not { Type: 3 } q) continue;
            if (st != 4 && rec.State != st) continue;
            if (grade != 0 && q.GuideType != grade) continue;
            yield return (rec, q);
        }
    }

    /// <summary>The recommended list's rows (RefreshRecommendList): in progress then rewarded, guide type not 1, 2 or 5, in the group.</summary>
    public static IEnumerable<(QuestRecord Record, QuestData Data)> RecommendedRows(QuestTable table, IQuestState state, int group) =>
        Type3(table, state, 1, 0).Concat(Type3(table, state, 2, 0))
            .Where(x => x.Data.GuideType is not (1 or 2 or 5) && x.Data.GuideGroup == group);

    /// <summary>CountGroupQuests (@0x140c01b50): the rewarded type 3 records of the group.</summary>
    public static int RewardedCount(QuestTable table, IQuestState state, int group) =>
        Type3(table, state, 2, 0).Count(x => x.Data.GuideGroup == group);

    /// <summary>FUN_140c01d30: the type 3 records in progress of the group that are complete.</summary>
    public static int SatisfiedCount(QuestTable table, IQuestState state, int group) =>
        Type3(table, state, 1, 0).Count(x => x.Data.GuideGroup == group && x.Record.Complete);

    /// <summary>FUN_140c01f50: the highest first count of the mission point quests (the points reached).</summary>
    public static int MissionPoints(QuestTable table, IQuestState state)
    {
        int best = 0;
        foreach (var (rec, q) in Type3(table, state, 4, 0))
        {
            if (q.GuideType != 5) continue;
            int p = rec.Progress is { Length: > 0 } pr ? (int)pr[0] : 0;      // GetProgress(0)
            if (p > best) best = p;
        }
        return best;
    }

    /// <summary>FUN_140c020d0: the highest goal of the mission point quests in progress or rewarded with one condition.</summary>
    public static int MaxMissionPoint(QuestTable table, IQuestState state)
    {
        int best = 0;
        foreach (var (rec, q) in Type3(table, state, 4, 5))
        {
            if (!rec.IsActive && !rec.IsRewarded) continue;
            if (q.Conditions.Count != 1) continue;
            if (best < Goal(q)) best = Goal(q);
        }
        return best;
    }

    /// <summary>FUN_140c02320: the group has a daily pick quest (guide type 3 / 4) in progress or rewarded.</summary>
    public static bool GroupHasQuest(QuestTable table, IQuestState state, int group) =>
        Type3(table, state, 4, 0).Any(x => x.Data.GuideType is 3 or 4 && x.Data.GuideGroup == group && (x.Record.IsActive || x.Record.IsRewarded));

    /// <summary>The first condition's goal (m_conditions[0]-&gt;m_nGoal).</summary>
    static int Goal(QuestData q) => (int)q.Conditions[0].Goal;

    /// <summary>A refresh pass's view of the quest state: the record list read once, the rest asked of the state.</summary>
    sealed class Snapshot : IQuestState
    {
        readonly IQuestState inner;
        Snapshot(IQuestState inner) { this.inner = inner; Records = inner.Records; }
        public static Snapshot Of(IQuestState state) => state == null ? null : new Snapshot(state);
        public IReadOnlyList<QuestRecord> Records { get; }
        public QuestRecord Get(int questId) => inner.Get(questId);
        public bool CanStart(int questId) => inner.CanStart(questId);
        public int PlayerLevel => inner.PlayerLevel;
        public long CharacterId => inner.CharacterId;
        public bool NpcFieldOpen(int npcId, int fieldId) => inner.NpcFieldOpen(npcId, fieldId);
    }
}
