using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The window of the cash attendance gifts, UICashAttendDialog (client/ms2/uicashattenddialog.cpp, 0x140bc1b00-0x140bd09e0; UI id 0x4eb9,
/// movie uicashattendgiftdialog) over <see cref="CashAttendState"/> (the part of the client's one dialog object that outlives the window).
/// Up to seven event buttons (m_eventButton0..6, each with the lock and the icon item's slot) pick an event, five rows (m_giftList1..5, the
/// UICashAttendGifList renderers of the scrolling list m_giftLists) show the days of its gifts, m_progressGauge the days attended, and
/// m_usePointButton asks the server to spend the event's points (Attendance mode 8).
/// The movie never calls a row renderer's data handler (the client's SetDataHandler is not called by this runtime, as-runtime gaps), so
/// the rows are filled here from each renderer's index (<see cref="ApplyRows"/>) and again by <see cref="Tick"/> after a scroll.
/// STILL-OPEN: the early participation box <see cref="OnAttendMsgBox"/> (mode 4) and the mode 3 send (FUN_140bc5640) have no caller in
/// the recovered unit; the row clips' item slots take a gift's item and count only (FUN_1409ba630 reads an ItemAble the table's gifts do
/// not make into an entity here); the use-point button's table read is the user value 0x69 (see <see cref="CashAttendState"/>).
/// </summary>
public sealed class CashAttendDialogController : UiController
{
    public const int UiId = 0x4eb9;
    /// <summary>The event buttons the movie has (m_eventButton0..6; OnLoadComplete :146).</summary>
    public const int ButtonCount = 7;
    /// <summary>The row clips (m_giftList1..5; :140).</summary>
    public const int RowCount = 5;
    /// <summary>The gifts of a row (m_rewardItem0..4 and m_check0..4; :34-37).</summary>
    public const int GiftsPerRow = 5;

    public override string Movie => "uicashattendgiftdialog";
    protected override bool TweenEnabled => true;   // UICashAttendDialog ctor: SetTweenEnabled(1) (uicashattenddialog.cpp:321)
    protected override string EntityMethod => "alignment";
    /// <summary>GetTypeName (@0x140bc3250).</summary>
    public override string TypeName => "CashAttendGiftDialog";

    readonly CashAttendState state;
    readonly List<object> buttons = new();
    readonly List<object> rows = new();
    object usePoint, giftList, gauge;
    int lastScroll = -1;

    public CashAttendDialogController(CashAttendState state)
    {
        this.state = state;
        state.IsOpen = () => Loaded && !IsClosed;
        state.IsLoaded = () => Loaded;
        state.RefreshAll = RefreshAll;
        state.UpdateEventButtons = RefreshEventButtons;
        state.UpdateUsePointButton = RefreshUsePointButton;
        state.Close = Close;
        Unloaded += state.Unload;
    }

    public CashAttendState State => state;

    /// <summary>FUN_1422dc2d0: the movie is loaded.</summary>
    bool Loaded => Host?.Entity != null;

    /// <summary>The use-point request (Attendance mode 8, SendSelectedEventRequest @0x140bc56a0).</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>GetLanguage: the period text's field order.</summary>
    public Func<int> Language = () => NumberText.DefaultLanguage;

    string Common(string key, params object[] args) => ClientFormat.Format(Model.Tables.Common(key) ?? "", args);

    // ---- load ----

    /// <summary>
    /// OnLoadComplete (@0x140bc32a0, uicashattenddialog.cpp:127): UIDialog's, RebuildActiveEvents, ResolveSelectedEvent, the close button
    /// and drag bar, m_usePointButton, m_giftLists and m_progressGauge (a missing one is a load failure), the row clips m_giftList1..5,
    /// m_eventButton0..6 each bound to its index, the use-point click, RefreshAll.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        BindDragBar();   // BindDragBar("m_dragBar")
        state.RebuildActiveEvents();
        state.ResolveSelectedEvent();
        if (Host.Child("m_closeButton") is { } close) Listen(close, Close);
        else Host.RT.NoteMissing("cash attend dialog: m_closeButton");
        usePoint = Host.Child("m_usePointButton");
        giftList = Host.Child("m_giftLists");
        gauge = Host.Child("m_progressGauge");
        if (usePoint == null || giftList == null || gauge == null)
        {
            Host.RT.NoteMissing("cash attend dialog: m_usePointButton, m_giftLists or m_progressGauge");      // GfxExceptionSwfLoad (:136-138)
            return;
        }
        rows.Clear();
        for (int i = 1; i <= RowCount; i++)
            if (Host.Child("m_giftList" + i) is { } row) { InitRow(row); rows.Add(row); }
        buttons.Clear();
        for (int i = 0; i < ButtonCount; i++)
        {
            if (Host.Child("m_eventButton" + i) is not { } b) continue;
            int index = i;
            Listen(b, () => SelectEventByIndex(index));
            buttons.Add(b);
        }
        Listen(usePoint, SendSelectedEventRequest);
        RefreshAll();
    }

    /// <summary>UICashAttendGifList::UICashAttendGifList (@0x140bc1b00): the marks take no mouse, the disabled cover is off and takes no hit.</summary>
    void InitRow(object row)
    {
        for (int i = 0; i < GiftsPerRow; i++)
            if (Host.Child("m_check" + i, row) is { } check) Host.Set(check, "mouseEnabled", false);
        if (Host.Child("m_disabled", row) is { } disabled) { Host.SetVisible(disabled, false); Host.Set(disabled, "mouseEnabled", false); }
    }

    void Listen(object target, Action a)
    {
        Func<object[], object> f = _ => { Host.RT.Guard("cash attend click", a); return null; };
        Host.Invoke(target, "addEventListener", "buttonClick", f, false, 0, false);
    }

    // ---- the events ----

    /// <summary>OnEventTabClick (@0x140bc4150): the button's event, a refresh when it changed the selection.</summary>
    public void SelectEventByIndex(int index)
    {
        if (state.SelectEventByIndex(index)) RefreshAll();
    }

    // ---- refresh ----

    /// <summary>FUN_140bc4460 (:178): only a loaded window; the buttons, the list and gauge, the use-point button.</summary>
    public void RefreshAll()
    {
        if (!Loaded) return;
        RefreshEventButtons();
        RefreshList();
        RefreshUsePointButton();
    }

    /// <summary>
    /// RefreshEventButtons (@0x140bc44b0): the events shown are the requested one alone or the active ones; the first seven get a button
    /// (shown, the icon item's name as its label, the lock while the character has no time of the event, the description as tooltip, selected
    /// when it is the shown event, the icon item in m_slot); the other buttons are hidden.
    /// </summary>
    public void RefreshEventButtons()
    {
        if (!Loaded) return;
        IReadOnlyList<CashAttendEvent> events = state.Requested != null ? new[] { state.Requested } : state.ActiveEvents;
        for (int i = 0; i < ButtonCount && i < buttons.Count; i++)
        {
            var b = buttons[i];
            if (i >= events.Count) { Host.SetVisible(b, false); continue; }
            var e = events[i];
            Host.SetVisible(b, true);
            Host.Set(b, "label", state.NameOf(e));
            Host.SetChildVisible("m_lock", !state.HasTime(e.Id), b as AsDisplayObject);
            if (AsTooltip.Text(e.Desc) is { } tip) Host.Set(b, "tooltip", Host.Obj(tip.Select(kv => (kv.Key, kv.Value)).ToArray()));
            Host.Set(b, "selected", ReferenceEquals(e, state.Selected));
            if (Host.Child("m_slot", b) is { } slot)
            {
                var data = new List<(string, object)>();
                int rank = ItemTooltip.ItemRank(Model.Tables.Items, e.IconItem);
                if (ItemSlot.BuildById(data, e.IconItem, rank, 0, Model, Model.ItemSlotSources))
                    Host.Invoke(slot, "setSlotData", Host.Obj(data.ToArray()));
            }
        }
    }

    /// <summary>
    /// FUN_140bc4980 (:204): for a loaded window and a shown event, the gauge (days attended of the days), the list sized to the days
    /// (SetEmptyItemCount), the rows filled, and the period text (the two dates with their time).
    /// </summary>
    public void RefreshList()
    {
        if (!Loaded || giftList == null) return;
        var e = state.Selected;
        if (e == null) return;
        int days = state.GroupCount(e);
        Host.Invoke(gauge, "setValue", state.GetAttendedDays(e), days);
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        for (int i = 0; i < days; i++) Host.Invoke(dp, "push", Host.Obj());
        Host.Set(giftList, "dataProvider", dp);                                   // ASCoreList::SetEmptyItemCount
        Host.Invoke(giftList, "invalidate");
        Host.Invoke(giftList, "validateNow");
        ApplyRows();
        string period = Common("s_attendGift_event_period", DateText(e.Begin), DateText(e.End));
        Host.SetChildText("m_eventPeriod", period);
    }

    /// <summary>FUN_14083bdc0(time, true, "/", ":"): the date and the time of day.</summary>
    string DateText(long time) => MailTexts.DateString(time, Language());

    readonly List<(string, object)> slotData = new();

    /// <summary>One gift's slot: the item slot data of the gift's item, grade and count.</summary>
    void SetGiftSlot(object slot, AttendGiftDataTable.Gift g)
    {
        slotData.Clear();
        if (!ItemSlot.BuildById(slotData, g.ItemId, g.Grade, (uint)g.Count, Model, Model.ItemSlotSources)) return;
        var o = Host.Obj();
        foreach (var (k, v) in slotData) Host.Set(o, k, v);
        Host.Invoke(slot, "setSlotData", o);
    }

    /// <summary>
    /// UICashAttendGifList::FUN_140bc2620 (@0x140bc2620) for each row clip: the renderer's index is the day; the two backgrounds
    /// alternate by it; a day without gifts clears the row (ClearRow @0x140bc2b10); else the title "s_cashAttend_day_index" (day + 1),
    /// the row's mouse children on, the disabled cover and the checks on for a day before the attended days, and the gifts: a slot of the
    /// item and count and a check for each, the rest hidden.
    /// </summary>
    void ApplyRows()
    {
        var e = state.Selected;
        if (e == null) return;
        int attended = state.GetAttendedDays(e);
        foreach (var row in rows)
        {
            int day = Rt.ToInt32(Host.Get(row, "index"));
            if (Host.Child("m_bg1", row) is { } bg1) Host.SetVisible(bg1, day % 2 == 0);
            if (Host.Child("m_bg2", row) is { } bg2) Host.SetVisible(bg2, day % 2 == 1);
            var gifts = day >= 0 ? state.DayGroup(e, day) : null;
            if (gifts == null) { ClearRow(row); continue; }
            bool passed = (uint)day < (uint)attended;
            Host.Set(row, "mouseChildren", true);
            if (Host.Child("m_disabled", row) is { } disabled) Host.SetVisible(disabled, passed);
            Host.SetChildText("m_title", Common("s_cashAttend_day_index", (uint)(day + 1)), row as AsDisplayObject);
            for (int i = 0; i < GiftsPerRow; i++)
            {
                var slot = Host.Child("m_rewardItem" + i, row);
                var check = Host.Child("m_check" + i, row);
                if (i >= gifts.Count)
                {
                    if (slot != null) Host.SetVisible(slot, false);
                    if (check != null) Host.SetVisible(check, false);
                    continue;
                }
                if (slot != null)
                {
                    SetGiftSlot(slot, gifts[i]);
                    Host.SetVisible(slot, true);
                }
                if (check != null) Host.SetVisible(check, passed);
            }
        }
    }

    /// <summary>ClearRow (@0x140bc2b10): the cover off, the title empty, the gifts and checks hidden.</summary>
    void ClearRow(object row)
    {
        if (Host.Child("m_disabled", row) is { } disabled) Host.SetVisible(disabled, false);
        Host.SetChildText("m_title", "", row as AsDisplayObject);
        for (int i = 0; i < GiftsPerRow; i++)
        {
            if (Host.Child("m_rewardItem" + i, row) is { } slot) Host.SetVisible(slot, false);
            if (Host.Child("m_check" + i, row) is { } check) Host.SetVisible(check, false);
        }
    }

    /// <summary>The per-tick look at the list: a changed scroll position redraws the renderers, whose rows the redraw cleared.</summary>
    public void Tick()
    {
        if (!Loaded || IsClosed || giftList == null) return;
        int pos = Rt.ToInt32(Host.Get(giftList, "scrollPosition"));
        if (pos == lastScroll) return;
        lastScroll = pos;
        Host.Invoke(giftList, "validateNow");
        ApplyRows();
    }

    /// <summary>
    /// RefreshUsePointButton (@0x140bc4d40): hidden; for a shown event visible with "s_attendGift_usePoint_button" of its points (user value
    /// 0x69), enabled when there are some.
    /// </summary>
    public void RefreshUsePointButton()
    {
        if (usePoint == null) return;
        Host.SetVisible(usePoint, false);
        var e = state.Selected;
        if (e == null) return;
        int points = state.UsablePoints(e);
        Host.SetVisible(usePoint, true);
        Host.Set(usePoint, "label", Common("s_attendGift_usePoint_button", (uint)points));
        Host.Set(usePoint, "enabled", (uint)points > 0);
    }

    // ---- the requests ----

    /// <summary>SendSelectedEventRequest (@0x140bc56a0): Attendance mode 8 with the shown event; nothing without one.</summary>
    public void SendSelectedEventRequest()
    {
        if (state.Selected == null) return;
        Send(new AttendanceSelectEvent(state.Selected.Id));
    }

    /// <summary>
    /// OnAttendMsgBox (@0x140bc4260): on yes, Attendance mode 4 with the shown event and the coupon's uid when its checkbox is checked
    /// (else 0); always handled. STILL-OPEN: the client's caller of this box is not in the recovered unit.
    /// </summary>
    public bool OnAttendMsgBox(int result, long couponUid)
    {
        if (result == 0 && state.Selected != null) Send(new AttendanceEarlyParticipation(state.Selected.Id, couponUid));
        return true;
    }
}
