using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The collect item group event window, UICollectItemGroupEventDialog (client/ms2/uicollectitemgroupeventdialog.cpp, 0x140be6eb0-0x140be8ca0;
/// UI id 0x4f81, movie uicollectitemgroupeventdialog) over <see cref="CollectItemGroupBoard"/>. The window is driven by the C++ side: the
/// three tab buttons m_eventButton0..2 (one per held event, "s_attendGift_title_name" of the two dates and the event name), the condition
/// panel m_conditionItem.item_panelN (N = 2..5 condition items, each m_slotMovieK with an item slot m_slot, "checking" or "normal" and the
/// received mark m_recivedMovie), the reward panel m_rewardPanel and the receive button m_recieveItemButton, enabled while every condition is
/// held and the reward is not received. The user value 0x898 and the bag's item events refresh it; a click on the receive button sends
/// EventReward mode 0x13 (OnReceive @0x140be8ba0).
/// STILL-OPEN: no event row in either data set runs a collect item group event, so the unit tests and an injected event cover it.
/// </summary>
public sealed class CollectItemGroupEventDialogController : UiController
{
    public const int UiId = 0x4f81;
    /// <summary>Tab buttons, and the condition counts the movie has panels for (Refresh @0x140be7b60).</summary>
    public const int ButtonCount = 3, MinConditions = 2, MaxConditions = 5;

    public override string Movie => "uicollectitemgroupeventdialog";
    protected override bool TweenEnabled => true;   // UICollectItemGroupEventDialog ctor: SetTweenEnabled(1) (uicollectitemgroupeventdialog.cpp:121)
    protected override string EntityMethod => "alignment";
    /// <summary>GetTypeName (@0x140be70e0).</summary>
    public override string TypeName => "CollectItemGroupEventDialog";
    public override bool AlwaysOn => false;

    readonly CollectItemGroupBoard board;
    readonly List<CollectItemGroupEvent> contexts = new();     // m_contexts
    readonly object[] buttons = new object[ButtonCount];       // m_eventButtons
    object conditionItem, rewardPanel, receiveButton;          // m_conditionItem, m_rewardPanel, m_recieveItemButton
    int selected = -1;                                         // m_selected
    bool listening;
    readonly Action<GameEventVariable> onVariable;

    public CollectItemGroupEventDialogController(CollectItemGroupBoard board)
    {
        this.board = board;
        onVariable = _ => { if (Host?.Entity != null && !IsClosed) Refresh(); };
        Unloaded += OnUnloaded;
    }

    public CollectItemGroupBoard Board => board;
    /// <summary>m_selected, the shown event's index (-1 = none).</summary>
    public int Selected => selected;
    public IReadOnlyList<CollectItemGroupEvent> Contexts => contexts;
    /// <summary>The slots the last Refresh filled (m_slots: the condition slots, then the reward slot), for tests.</summary>
    public int SlotCount { get; private set; }

    /// <summary>OnLoadComplete @0x140be7130: the X (BindCloseButton("m_closeButton"), uicollectitemgroupeventdialog.cpp:141), the three
    /// tab clicks, the three members, the receive click, the condition panel hidden, RefreshEvents, SelectEvent(0) and the 0x898
    /// listener.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        BindDragBar();   // BindDragBar("m_dragBar")
        if (Host.Child("m_closeButton") is { } close) Listen(close, Close);
        selected = -1;
        for (int i = 0; i < ButtonCount; i++)
        {
            int index = i;
            buttons[i] = Host.Child("m_eventButton" + i);
            if (buttons[i] != null) Listen(buttons[i], () => SelectEvent(index));
        }
        conditionItem = Host.Child("m_conditionItem");
        rewardPanel = Host.Child("m_rewardPanel");
        receiveButton = Host.Child("m_recieveItemButton");
        if (receiveButton != null) Listen(receiveButton, OnReceive);
        if (conditionItem != null) Host.SetVisible(conditionItem, false);
        RefreshEvents();
        SelectEvent(0);
        if (board.Values != null && !listening) { board.Values.RegisterListener(CollectItemGroupBoard.ReceivedType, onVariable); listening = true; }
    }

    /// <summary>vfunc_26 @0x140be76c0: the lists and members are dropped and the listener comes off (the item event hub's removal is the HUD's).</summary>
    void OnUnloaded()
    {
        contexts.Clear();
        for (int i = 0; i < ButtonCount; i++) buttons[i] = null;
        conditionItem = rewardPanel = receiveButton = null;
        if (listening && board.Values != null) board.Values.UnregisterListener(CollectItemGroupBoard.ReceivedType, onVariable);
        listening = false;
    }

    void Listen(object button, Action action)
    {
        Func<object[], object> f = _ => { Host.RT.Guard("collect item group click", action); return null; };
        Host.Invoke(button, "addEventListener", "buttonClick", f, false, 0, false);
    }

    /// <summary>"s_common_month_day" of the day of a time in the character's zone (FormatMonthDay @0x140b8e910).</summary>
    string FormatMonthDay(long time)
    {
        var t = MsTime.LocalTm(time);
        return ClientFormat.Format(Model.Tables.Common("s_common_month_day") ?? "", t.Month, t.Day);
    }

    /// <summary>RefreshEvents @0x140be7880: the held events (GetAll), the first three get a tab labelled "s_attendGift_title_name" of the
    /// begin day, the end day and the event's name; the other tabs are hidden.</summary>
    public void RefreshEvents()
    {
        contexts.Clear();
        contexts.AddRange(board.Events());
        for (int i = 0; i < ButtonCount; i++)
        {
            if (buttons[i] == null) continue;
            if (contexts.Count > i)
            {
                var e = contexts[i];
                string name = Model.Tables.ServerText(Model.Tables.GameEventStrings, e.Name, Model.ShownSelfName) ?? e.Name;
                Host.SetVisible(buttons[i], true);
                Host.Set(buttons[i], "label", ClientFormat.Format(Model.Tables.Common("s_attendGift_title_name") ?? "",
                    FormatMonthDay(e.Begin), FormatMonthDay(e.End), name));
            }
            else Host.SetVisible(buttons[i], false);
        }
    }

    /// <summary>A tab's text may name the user.</summary>
    public override void OnStreamerModeChanged()
    {
        if (Host?.Entity != null) RefreshEvents();
    }

    /// <summary>SelectEvent @0x140be85f0: an index past the events is ignored; the tab is selected, the others not, then Refresh.</summary>
    public void SelectEvent(int index)
    {
        if (index < 0 || index >= contexts.Count) return;
        selected = index;
        for (int i = 0; i < ButtonCount; i++)
            if (buttons[i] != null) Host.Set(buttons[i], "selected", selected == i);
        Refresh();
    }

    /// <summary>OnReceive @0x140be8ba0: the shown event, when complete, sends the reward request (throttled).</summary>
    public void OnReceive()
    {
        if (selected < 0 || selected >= contexts.Count) return;
        board.Receive(contexts[selected]);
    }

    /// <summary>
    /// Refresh @0x140be7b60: the condition panel of the shown event (2..5 conditions: item_panelN, each m_slotMovieK set "checking" when the
    /// item is held and the reward not received, else "normal", its received mark, its item slot), the reward slot, the reward panel's state
    /// and effect, and the receive button enabled while complete and not received.
    /// </summary>
    public void Refresh()
    {
        SlotCount = 0;
        if (conditionItem == null) return;
        if (selected < 0 || selected >= contexts.Count) return;
        Host.SetVisible(conditionItem, false);
        var e = contexts[selected];
        HideItemPanels();
        bool received = board.Received(e);
        int n = e.Conditions.Count;
        if (n > MaxConditions || n < MinConditions) return;
        if (Host.Child("item_panel" + n, conditionItem) is not { } panel) return;
        Host.SetVisible(conditionItem, true);
        Host.SetVisible(panel, true);
        for (int i = 0; i < n; i++)
        {
            var item = e.Conditions[i];
            bool have = board.HasItem(item.ItemId, item.Rank, item.Count);
            if (Host.Child("m_slotMovie" + i, panel) is not { } movie) continue;
            Host.Invoke(movie, "gotoAndStop", have && !received ? "checking" : "normal");
            if (Host.Child("m_recivedMovie", movie) is { } mark) Host.SetVisible(mark, received);
            if (Host.Child("m_slot", movie) is not { } slot) continue;
            SlotCount++;
            SetItem(slot, item);
        }
        if (rewardPanel != null && Host.Child("m_slot", rewardPanel) is { } rewardSlot)
        {
            SlotCount++;
            SetItem(rewardSlot, e.Result);
        }
        bool complete = board.IsComplete(e);
        if (rewardPanel != null)
        {
            Host.Invoke(rewardPanel, "gotoAndStop", complete && !received ? "checking" : "normal");
            if (Host.Child("m_recivedMovie", rewardPanel) is { } mark) Host.SetVisible(mark, received);
            if (Host.Child("m_effect", rewardPanel) is { } effect) Host.SetVisible(effect, complete && !received);
        }
        if (receiveButton != null) Host.Set(receiveButton, "enabled", complete && !received);
    }

    /// <summary>HideItemPanels @0x140be8900: item_panel2 .. item_panel5 hidden.</summary>
    void HideItemPanels()
    {
        for (int i = MinConditions; i <= MaxConditions; i++)
            if (Host.Child("item_panel" + i, conditionItem) is { } p) Host.SetVisible(p, false);
    }

    /// <summary>ASItemSlot::SetItem(id, rarity, count): the slot data of the item.</summary>
    void SetItem(object slot, GuildStorageItem item)
    {
        var data = new List<(string, object)>();
        if (!ItemSlot.BuildById(data, item.ItemId, item.Rank, (uint)item.Count, Model, Model.ItemSlotSources))
        {
            if (item.ItemId != 0) return;
            data.Add(("itemID", 0u));
        }
        Host.Invoke(slot, "setSlotData", Host.Obj(data.ToArray()));
    }

    /// <summary>The shown event's tab label (tests, the live log).</summary>
    public string ButtonLabel(int index) => index < 0 || index >= ButtonCount || buttons[index] == null ? null : Rt.ToString(Host.Get(buttons[index], "label"));
}
