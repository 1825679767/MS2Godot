using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The time run event dialog, UITimeRunEventDialog (client/ms2/uitimeruneventdialog.cpp, 0x140ee2190-0x140ee52f0; UI id 0x4f43, movie
/// uitimeruneventdialog) over <see cref="TimeRunBoard"/> (the event, the quest book and the claimed values). OnLoadComplete selects the
/// elapsed day (setDay, which the movie answers with onTabChange and the day's quest list), shows the remaining time (m_remainTime, read
/// again each second by <see cref="Tick"/>), the distance map and reward row (setMapData, setRewardData, setFinalReward, m_totalDistance)
/// and the complete count of each day tab (setTabCount). The movie answers a click with onReceiveItem (Quest mode 0x1b), onClickReward and
/// onClickFinalReward (EventReward modes 4 and 3), and asks for the tab tooltip (getTabTooltip) and the exp tooltip of a quest (getTooltip
/// "guide"). A type 5 quest of event mission kind 3 (<see cref="OnQuestEvent"/>) refreshes the list, the rewards and the tab counts.
/// The server's answer to the reward requests is CSceneStateGame::OnEventReward (@0x141735dd0, scenestategame.cpp:9049-9060): modes 3 and 4
/// show the reward notice and call OpenRewardDialog (@0x140ee4570, uitimeruneventdialog.cpp:372-378: UpdateRewardData, then the game menu's
/// count), handled in the HUD's EventRewardGranted wiring through <see cref="Refresh"/>; no other mode reaches this dialog.
/// No time run event row in either data set: only injected events and the unit tests cover it.
/// </summary>
public sealed class TimeRunEventDialogController : UiController
{
    public const int UiId = 0x4f43;
    /// <summary>The quest event mission kind of a time run quest (CQuestData m_350).</summary>
    public const int TimeRunMission = 3;

    public override string Movie => "uitimeruneventdialog";
    protected override bool TweenEnabled => true;   // UITimeRunEventDialog ctor: SetTweenEnabled(1) (uitimeruneventdialog.cpp:74)
    protected override string EntityMethod => "setDay";
    /// <summary>GetTypeName.</summary>
    public override string TypeName => "TimeRunEventDialog";

    readonly TimeRunBoard board;
    public TimeRunEventDialogController(TimeRunBoard board) { this.board = board; }
    public TimeRunBoard Board => board;

    public QuestTable Table;
    public IQuestState State;

    readonly List<string> missionSlots = new();      // the binder TimeRunEventDialog_mission
    readonly List<string> mapSlots = new();          // the binder TimeRunEventDialog_map
    long lastTickMs = long.MinValue;

    string Common(string key) => Model.Tables.Common(key) ?? "";

    /// <summary>
    /// The two binders cleared, then UIDialog's close. In the client vfunc_67 (uitimeruneventdialog.cpp:92-95) leaves the
    /// binders; their slots go when the dialog is destroyed, in ~ItemSlotBinder (itemslotbinder.cpp:34-36 -> FUN_140d43990,
    /// :110-111, DestroyItemInfoSlot per slot). The close here stands for that destroy.
    /// </summary>
    public override void Close()
    {
        foreach (var s in missionSlots) Model.UnregisterItemSlot(s);
        foreach (var s in mapSlots) Model.UnregisterItemSlot(s);
        missionSlots.Clear();
        mapSlots.Clear();
        base.Close();
    }

    /// <summary>OnLoadComplete (@0x140ee24d0): without an event the dialog closes, else the day, the remaining time, the rewards, the tab counts.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (board.Event() is not { } e) { Close(); return; }
        if (Host.Entity != null) Host.Invoke(Host.Entity, "setDay", board.ElapsedDays(e));
        RefreshRemain(e);
        UpdateRewardData();
        UpdateTabCounts();
    }

    /// <summary>GetSelectedDay: the day tab's selected index plus one, -1 without the bar.</summary>
    public int SelectedDay => Host?.Child("m_tab") is { } tab ? Rt.ToInt32(Host.Get(tab, "selectedIndex")) + 1 : -1;

    /// <summary>The text of m_remainTime (tests, the live log).</summary>
    public string RemainText => Host?.Child("m_remainTime") is { } t ? Rt.ToString(Host.Get(t, "text")) : null;

    /// <summary>FUN_140ee4380: the time left to the end of the event's quest, all four parts.</summary>
    void RefreshRemain(TimeRunEvent e)
    {
        if (Host.Child("m_remainTime") is not { } t) return;
        Host.Set(t, "text", BuffTooltip.FormatTimeSpan(Model.Tables, board.RemainSeconds(e), true, true, true, true));
    }

    /// <summary>vfunc_15 (the 1000 ms tick): without an event the dialog closes, else m_remainTime is read again. <paramref name="nowMs"/> is a
    /// monotonic clock in milliseconds.</summary>
    public void Tick(long nowMs)
    {
        if (IsClosed || Host?.Entity == null) return;
        if (lastTickMs != long.MinValue && nowMs - lastTickMs < 1000) return;
        lastTickMs = nowMs;
        if (board.Event() is not { } e) { Close(); return; }
        RefreshRemain(e);
    }

    /// <summary>UpdateRewardData (@0x140ee3580): the map's distance, the reward row (a key is shown when reached, claimable when it is the next
    /// one after the claimed key), the final reward and the total distance text.</summary>
    public void UpdateRewardData()
    {
        if (IsClosed || Host?.Entity == null || board.Event() is not { } e || !Model.HasLocalPlayer) return;
        int distance = board.EarnedDistance(e);
        int taken = board.Taken(e);
        int received = board.Received(e);
        int next = e.NextRewardKey(taken);
        Host.Invoke(Host.Entity, "setMapData", (uint)e.TotalDistance, (uint)distance);
        foreach (var s in mapSlots) Model.UnregisterItemSlot(s);   // m_mapBinder.FUN_140d43990, uitimeruneventdialog.cpp:280
        mapSlots.Clear();
        var rows = new List<object>();
        foreach (var (key, item) in e.Rewards)
        {
            bool reached = (uint)key <= (uint)distance;
            bool enabled = reached && key == next && !((uint)key < (uint)taken);
            rows.Add(Host.Obj(("distance", (uint)key), ("binding", Bind(item, mapSlots, "TimeRunEventDialog_map")),
                              ("enabled", enabled ? 1 : 0), ("visible", reached ? 1 : 0)));
        }
        Host.Invoke(Host.Entity, "setRewardData", new AsArray(Host.RT, rows), (uint)e.TotalDistance);
        Host.Invoke(Host.Entity, "setFinalReward", Bind(e.FinalItem, mapSlots, "TimeRunEventDialog_map"),
                    distance >= e.TotalDistance && received == 0);
        if (Host.Child("m_totalDistance") is { } t)
            Host.Set(t, "text", Ms2.Quest.ClientFormat.Format(Common("s_timerun_total_distance"), distance));
    }

    /// <summary>The reward item made with its rank and count and bound as an item slot; the binding name, "" for an unknown item.</summary>
    string Bind(Ms2.Net.Packets.GuildStorageItem reward, List<string> slots, string binder)
    {
        var made = Item.Create(Model.Tables.Items, reward.ItemId, reward.Rank);
        if (made == null) return "";
        made.SetCountClamped(reward.Count);
        string bind = string.Create(CultureInfo.InvariantCulture, $"{binder}.{slots.Count + 1}");
        Model.ItemSlots[bind] = new ItemInfoSlot(bind, made, 0, 0x415, 0x800);
        slots.Add(bind);
        return bind;
    }

    /// <summary>UpdateTabCounts (@0x140ee4ca0): setTabCount for the seven day tabs, zeros included.</summary>
    public void UpdateTabCounts()
    {
        if (IsClosed || Host?.Entity == null || board.Event() == null) return;
        var counts = board.TabCounts();
        for (int i = 0; i < counts.Length; i++) Host.Invoke(Host.Entity, "setTabCount", i, counts[i]);
    }

    /// <summary>FillList (FUN_140ee3c00): the quests of the day the book has and that have a choice reward, one row each.</summary>
    public void FillList(int day)
    {
        if (IsClosed || Host?.Entity == null) return;
        if (board.Event() is not { } e) { Close(); return; }
        foreach (var s in missionSlots) Model.UnregisterItemSlot(s);   // m_missionBinder.FUN_140d43990, uitimeruneventdialog.cpp:312
        missionSlots.Clear();
        if (Host.Child("m_list") is not { } list) return;
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
        foreach (var q in e.Quests)
        {
            if (q.Day != day || board.Quest(q.QuestId) is not { } rec || Table?.Quest(q.QuestId) is not { } data) continue;
            if (data.Complete.ChoiceRewards.Count == 0) continue;
            var reward = data.Complete.ChoiceRewards[0];
            string desc = (Table.QuestSummary(q.QuestId, 0, State) ?? "").Replace("#5c2b00", "#ffffff", StringComparison.Ordinal);
            var row = Host.Obj(
                ("id", (uint)q.QuestId), ("completed", rec.IsRewarded ? 1 : 0), ("satisfied", rec.Complete ? 1 : 0),
                ("label", Ms2.Quest.ClientFormat.Format(Common("s_timerun_event_distance"), q.Distance)), ("desc", desc),
                ("binding", Bind(new GuildStorageItem(reward.ItemId, reward.Rank, reward.Count, false, false, false, false), missionSlots, "TimeRunEventDialog_mission")),
                ("exp", (double)Exp(data)));
            if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", row);
        }
        Host.Invoke(list, "validateNow");
    }

    /// <summary>FUN_140761ba0(id, 1): the quest's exp reward at the player's level.</summary>
    long Exp(QuestData q) => Table.Rewards.Exp(q, new QuestRewards.Context(Model.Player.Level, 0));

    /// <summary>vfunc_o178_10 (@0x140ee3320), a type 5 quest's event: while the movie is up and an event runs, a quest of event mission kind 3
    /// refreshes its day's list (when that day is the selected one), the rewards and the tab counts.</summary>
    public void OnQuestEvent(int questId)
    {
        if (IsClosed || Host?.Entity == null || Table?.Quest(questId) is not { } data || data.EventMission != TimeRunMission) return;
        if (board.Event() is not { } e) return;
        foreach (var q in e.Quests)
        {
            if (q.QuestId != questId) continue;
            if (q.Day == SelectedDay) FillList(q.Day);
            break;
        }
        UpdateRewardData();
        UpdateTabCounts();
    }

    /// <summary>OpenRewardDialog (@0x140ee3500): the reward row read again after a claim was answered.</summary>
    public void Refresh() => UpdateRewardData();

    /// <summary>vfunc_28 (@0x140ee3a20): onTabChange(tab) fills the list of day tab + 1, onReceiveItem(quest) asks for the quest's reward,
    /// onClickFinalReward and onClickReward(key) send the claims.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("onTabChange", StringComparison.OrdinalIgnoreCase) && args is { Length: > 0 })
        { FillList(Rt.ToInt32(args[0]) + 1); return true; }
        if (name.Equals("onReceiveItem", StringComparison.OrdinalIgnoreCase) && args is { Length: > 0 })
        { board.SendReceive((int)Rt.ToUint32(args[0])); return true; }
        if (name.Equals("onClickFinalReward", StringComparison.OrdinalIgnoreCase)) { board.SendFinal(); return true; }
        if (name.Equals("onClickReward", StringComparison.OrdinalIgnoreCase) && args is { Length: > 0 })
        { board.SendReward((int)Rt.ToUint32(args[0])); return true; }
        return base.OnCallback(name, args);
    }

    /// <summary>vfunc_45 (@0x140ee3d90): getTabTooltip(tab) is the time left to the day's opening, only while it has not opened;
    /// getTooltip("guide", quest) is the quest's exp, grouped.</summary>
    public override IDictionary<string, object> GetUserData(string name, object[] args)
    {
        if (name.Equals("getTabTooltip", StringComparison.OrdinalIgnoreCase) && args is { Length: > 0 })
        {
            if (board.Event() is not { } e) return null;
            if (!int.TryParse(Rt.ToString(args[0]), NumberStyles.Integer, CultureInfo.InvariantCulture, out int tab)) tab = Rt.ToInt32(args[0]);
            long start = board.StartTime(e) + (long)tab * TimeRunBoard.SecondsPerDay;
            long now = board.ServerTime();
            if (start <= now) return null;
            string text = Ms2.Quest.ClientFormat.Format(Common("s_timerun_remain_time_from_day"),
                BuffTooltip.FormatTimeSpan(Model.Tables, start - now, true, true, true, true));
            var tip = AsTooltip.Text(text);
            return tip;
        }
        if (name.Equals("getTooltip", StringComparison.OrdinalIgnoreCase) && args is { Length: > 1 }
            && Rt.ToString(args[0]) == "guide")
        {
            int id = (int)Rt.ToUint32(args[1]);
            if (Table?.Quest(id) is not { } q || !Model.HasLocalPlayer) return null;
            var tip = new AsTooltip();
            if (!tip.ApplyTextTooltip(NumberText.Group(Exp(q).ToString(CultureInfo.InvariantCulture)))) return null;
            tip.SetTooltipAlign(1);
            return tip;
        }
        return base.GetUserData(name, args);
    }
}
