using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The stamp board, UIStampEventDialog (client/ms2/uistampeventdialog.cpp, 0x140ed74c0-0x140ed9b80; UI id 0x4f33, movie
/// uistampeventdialog) over <see cref="StampBoard"/> (the event, the reward states and the two requests). OnLoadComplete adds a stamp per
/// quest of the event (addStamp), fills the reward list (m_reward) and the complete reward (setCompleteReward), the count text (m_count)
/// and the background's event tag (m_eventBg). The movie answers its clicks with onClickReward and onClickCompleteReward and asks for the
/// tooltips of a stamp's quest (getTooltipQuest) and of a reward item (getTooltipItem). A rewarded stamp quest (an event mission of
/// kind 2, <see cref="OnQuestEvent"/>) updates its stamp, the count and the rewards.
/// The server's answer to the two reward requests is CSceneStateGame::OnEventReward (@0x141735dd0, scenestategame.cpp:9025-9060): modes 0
/// and 1 show the reward notice and refresh this board (FUN_140ed7ea0), handled in the HUD's EventRewardGranted wiring.
/// No event row with a stamp event in either data set and no stamp event sent by our servers: only injected events and the unit tests cover it.
/// </summary>
public sealed class StampEventDialogController : UiController
{
    public const int UiId = 0x4f33;
    /// <summary>The quest event mission kind of a stamp quest (CQuestData m_350).</summary>
    public const int StampMission = 2;

    public override string Movie => "uistampeventdialog";
    protected override bool TweenEnabled => true;   // UIStampEventDialog ctor: SetTweenEnabled(1) (uistampeventdialog.cpp:71)
    protected override string EntityMethod => "addStamp";
    /// <summary>GetTypeName (@0x140ed7680).</summary>
    public override string TypeName => "StampEventDialog";

    readonly StampBoard board;

    public StampEventDialogController(StampBoard board) { this.board = board; }

    public StampBoard Board => board;

    /// <summary>CQuestManager::IsQuestActive.</summary>
    public Func<int, bool> IsActive = _ => false;
    /// <summary>GetQuestName.</summary>
    public Func<int, string> QuestName = _ => "";
    /// <summary>FUN_1416e5660: every condition text of a quest, one per line.</summary>
    public Func<int, string> ConditionLines = _ => "";
    /// <summary>The quest data's event mission kind (m_350), null for a quest without data.</summary>
    public Func<int, int?> EventMission = _ => null;
    /// <summary>CQuest::GetState of the quest: 2 is rewarded.</summary>
    public Func<int, int> QuestState = _ => 0;

    string Common(string key) => Model.Tables.Common(key) ?? "";

    /// <summary>OnLoadComplete (@0x140ed7790): without an event nothing is added.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (board.Event() is not { } e) return;
        AddStamps(e);
        RefreshRewards(e);
        SetCompleteReward(e);
        RefreshCount();
        // ASMovieClip::vfunc_13 @0x1422c2220 (asmovieclip.cpp:111) is GotoAndPlay(label); the label is GetEventTag (@0x140ed9560,
        // uistampeventdialog.cpp:394-399), the event's title tag (uistampeventdialog.cpp:108-111).
        if (Host.Child("m_eventBg") is { } bg) Host.Invoke(bg, "gotoAndPlay", e.Tag ?? "");
    }

    /// <summary>AddStamps (@0x140ed81a0): the stamp's text is its quest's name once the quest is active or rewarded, else the closed stamp text.</summary>
    void AddStamps(StampEventEvent e)
    {
        if (Host.Entity == null) return;
        foreach (var s in e.Stamps)
        {
            string icon = IsActive(s.Quest) || board.IsRewarded(s.Quest) ? QuestName(s.Quest) : Common("s_stampevent_closed_stamp");
            Host.Invoke(Host.Entity, "addStamp", Host.Obj(
                ("x", s.X), ("y", s.Y), ("id", (uint)s.Quest), ("text", icon ?? ""), ("isSpecial", s.Special ? 1 : 0), ("isNew", 0),
                ("isComplete", board.IsRewarded(s.Quest) ? 1 : 0), ("eventTag", e.Tag ?? "")));
        }
    }

    /// <summary>FUN_140ed8590: m_reward's list cleared, a row per reward added, the list validated.</summary>
    void RefreshRewards(StampEventEvent e)
    {
        if (Host.Child("m_reward") is not { } list) return;
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
        foreach (var r in e.Rewards)
        {
            var row = Host.Obj(
                ("count", r.Count), ("isSpecial", r.Special ? 1 : 0), ("state", board.RewardState(r.Count, r.Special)),
                ("slotID01", (uint)r.Item1.ItemId), ("slotID02", (uint)r.Item2.ItemId),
                ("slotRank01", (int)r.Item1.Rank), ("slotRank02", (int)r.Item2.Rank),
                ("slotIcon01", IconPath(r.Item1.ItemId)), ("slotIcon02", IconPath(r.Item2.ItemId)),
                ("slotItemCount01", (uint)r.Item1.Count), ("slotItemCount02", (uint)r.Item2.Count), ("eventTag", e.Tag ?? ""));
            if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", row);
        }
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }

    /// <summary>SetCompleteReward (@0x140ed89f0): the item, whether it can be claimed, its name and icon and count.</summary>
    void SetCompleteReward(StampEventEvent e)
    {
        if (Host.Entity == null) return;
        var item = e.CompleteItem;
        Host.Invoke(Host.Entity, "setCompleteReward", Host.Obj(
            ("id", (uint)item.ItemId), ("rank", (int)item.Rank), ("active", board.CanClaimComplete() ? 1 : 0),
            ("itemName", Model.Tables.ItemName(item.ItemId) ?? ""), ("icon", IconPath(item.ItemId)), ("itemCount", (uint)item.Count)));
    }

    /// <summary>FUN_140ed8c70: m_count shows s_stampevent_count with the done and the total stamps.</summary>
    void RefreshCount()
    {
        if (board.Event() is not { } e || Host.Child("m_count") is not { } count) return;
        Host.Set(count, "text", Ms2.Quest.ClientFormat.Format(Common("s_stampevent_count"), board.DoneCount(), e.Stamps.Count));
    }

    /// <summary>The text of m_count (tests, the live log).</summary>
    public string CountText => Host?.Child("m_count") is { } c ? Rt.ToString(Host.Get(c, "text")) : null;

    /// <summary>GetItemIconPath (@0x140ed9480): "" for item 0 or an unknown item.</summary>
    string IconPath(int itemId) => itemId == 0 ? "" : Model.Tables.Items.Get(itemId)?.IconPath ?? "";

    /// <summary>vfunc_o178_10 (@0x140ed7cf0), a type 5 quest's event: while the movie is up and an event runs, a rewarded quest of event
    /// mission kind 2 updates its stamp, the count and the rewards.</summary>
    public void OnQuestEvent(int questId)
    {
        if (IsClosed || Host?.Entity == null || board.Event() is not { } e) return;
        if (EventMission(questId) != StampMission || QuestState(questId) != 2) return;
        Host.Invoke(Host.Entity, "updateStamp", (uint)questId);
        RefreshCount();
        RefreshRewards(e);
    }

    /// <summary>FUN_140ed7ea0 (@0x140ed7ea0): the rewards and the complete reward are sent again (a claim answered, a user value changed).</summary>
    public void Refresh()
    {
        if (IsClosed || Host?.Entity == null || board.Event() is not { } e) return;
        RefreshRewards(e);
        SetCompleteReward(e);
    }

    /// <summary>vfunc_28 (@0x140ed7bb0): onClickCompleteReward sends mode 1; onClickReward(count, special) mode 0.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("onClickCompleteReward", StringComparison.OrdinalIgnoreCase)) { board.SendComplete(); return true; }
        if (!name.Equals("onClickReward", StringComparison.OrdinalIgnoreCase) || args is not { Length: >= 2 }) return false;
        board.SendReward(Rt.ToInt32(args[0]), Rt.ToBoolean(args[1]));
        return true;
    }

    /// <summary>vfunc_45 (@0x140ed79b0): getTooltipQuest(quest) is the text of its conditions, only for a quest that is active or rewarded;
    /// getTooltipItem(item, rank) is the item's tooltip for the local player.</summary>
    public override IDictionary<string, object> GetUserData(string name, object[] args)
    {
        if (name.Equals("getTooltipQuest", StringComparison.OrdinalIgnoreCase) && args is { Length: > 0 })
        {
            int quest = (int)Rt.ToUint32(args[0]);
            if (!IsActive(quest) && !board.IsRewarded(quest)) return null;
            var tip = AsTooltip.Text(ConditionLines(quest));
            tip?.SetTooltipAlign(1);
            return tip;
        }
        if (name.Equals("getTooltipItem", StringComparison.OrdinalIgnoreCase) && args is { Length: >= 2 })
        {
            if (!Model.HasLocalPlayer) return null;
            int id = (int)Rt.ToUint32(args[0]);
            int rank = (int)Rt.ToUint32(args[1]);
            var item = Item.Create(Model.Tables.Items, id, rank);
            if (item == null) return null;
            var tip = new ItemTooltip(Model, 32);
            return tip.Fill(item) ? tip.Data : null;
        }
        return base.GetUserData(name, args);
    }
}
