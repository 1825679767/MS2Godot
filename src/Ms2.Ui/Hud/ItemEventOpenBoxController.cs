using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIItemEventOpenBoxDialog (client/ms2/uiitemeventopenboxdialog.cpp, UI id 0x4f42, type name "ItemEventOpenBoxDialog", movie
/// uiitemeventopenboxdialog): the pop up of a game event "ItemBox" that gives a box item once a day. It is opened when the own PC
/// is complete (NotifyCompleteMyPC, FUN_140e48050 @0x140e48050) with the field's event (CGameEventValueItemBox::Get(field id)) when
/// the day's user value (list 0x578, the event's key) is older than today (YYYYMMDD of the server time). It shows the event's
/// name and description (the game event strings), the banner image (movie "LoadImage") and the box item as a slot, its request
/// button sends EventReward mode 2 (SendEventReward @0x140e48600, throttled key 100 / 1000 ms); the EventReward answer
/// (FUN_140e47f10 @0x140e47f10, result 2: a failed one shows a notice) closes the dialog.
/// </summary>
public sealed class ItemEventOpenBoxController : UiController
{
    public override string Movie => "uiitemeventopenboxdialog";
    protected override string EntityMethod => "LoadImage";
    /// <summary>The ctor (uiitemeventopenboxdialog.cpp) never calls SetTweenEnabled: the dialog unloads at once.</summary>
    protected override bool TweenEnabled => false;
    /// <summary>GetTypeName (@0x140e47a50).</summary>
    public override string TypeName => Name;
    public const string Name = "ItemEventOpenBoxDialog";
    public const int UiId = 0x4f42;
    /// <summary>The user value list of the last opened day (g_attendTable.GetValue(0x578, key)).</summary>
    public const int DayValueList = 0x578;
    /// <summary>SendPacketThrottled(&amp;packet, 100, 1000): the send key and the delay in milliseconds.</summary>
    public const int ThrottleKey = 100, ThrottleMsec = 1000;
    public const string ButtonKey = "s_event_open_item_box_ui_button", FailKey = "s_event_open_item_box_ui_fail",
        NotEventTimeKey = "s_event_open_item_box_ui_not_event_time";

    // the event's context (m_180 name, m_188 description, m_190 banner, m_178 box item id, m_1e8 the bound slot)
    string eventName = "", eventDesc = "", banner = "";
    int boxItemId;
    string boundSlot = "";
    object title, name, desc, slot, requestButton;

    public string EventName => eventName;
    public string EventDescription => eventDesc;
    public string Banner => banner;
    public int BoxItemId => boxItemId;
    public string BoundSlot => boundSlot;
    /// <summary>The EventReward sends made (after the throttle).</summary>
    public int Sent { get; private set; }

    /// <summary>The field's running ItemBox event (CGameEventValueItemBox::Get(GetFieldId)), null when none.</summary>
    public Func<ItemBoxEvent> CurrentEvent = () => null;
    /// <summary>SendPacketThrottled's send.</summary>
    public Action<EventRewardBoxRequest> Send = _ => { };
    /// <summary>GetTickCount stand in for the throttle.</summary>
    public Func<long> NowMsec = () => Environment.TickCount64;
    /// <summary>SendPacketThrottled's table: the client's one g_packetThrottle (the HUD gives <see cref="PacketThrottle.Global"/>),
    /// not the dialog's, so a closed and reopened box keeps the wait.</summary>
    public PacketThrottle Throttle = new();
    /// <summary>ShowSystemNotice(common string, 1, 1).</summary>
    public Action<string> Notice = _ => { };

    /// <summary>Which event's name and text the dialog shows (FUN_140e48050's m_180-m_190 and BindBoxItem(m_178)); the strings are
    /// the game event strings already replaced (<see cref="EventText"/>).</summary>
    public void SetEvent(ItemBoxEvent e, string title, string description)
    {
        eventName = title ?? "";
        eventDesc = description ?? "";
        banner = e.BannerPath ?? "";
        boxItemId = e.BoxItemId;
        if (Host?.Model != null) BindBoxItem(boxItemId);   // else OnLoadComplete binds it once the model is known
    }

    /// <summary>
    /// OnLoadComplete @0x140e47b40: BindDragBar("m_dragBar") (UIDialog::BindDragBar @0x141925fa0, the movie's setDragBar; its
    /// configUI already ran setupDragBar on the same bar), the title, event name, description and slot children, the request
    /// button with its label and click, then FUN_140e483b0 (the texts, the slot's binding, the banner).
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host.Child("m_dragBar") is { } bar) Host.Invoke(Host.Entity, "setDragBar", bar);
        title = Host.Child("m_title");
        name = Host.Child("m_eventName");
        desc = Host.Child("m_eventDesc");
        slot = Host.Child("m_slot");
        if (Host.Child("m_close") is { } close)
        {
            Func<object[], object> f = _ => { Host.RT.Guard("event box close", Close); return null; };
            Host.Invoke(close, "addEventListener", "buttonClick", f, false, 0, false);   // BindCloseButton
        }
        if (boxItemId != 0 && boundSlot.Length == 0) BindBoxItem(boxItemId);
        requestButton = Host.Child("m_requestButton");
        if (requestButton != null)
        {
            Func<object[], object> f = _ => { Host.RT.Guard("event box request", SendEventReward); return null; };
            Host.Invoke(requestButton, "addEventListener", "buttonClick", f, false, 0, false);   // AddClickHandler
            Host.Set(requestButton, "label", Model?.Tables.Common(ButtonKey) ?? "");
        }
        ShowEvent();
    }

    /// <summary>FUN_140e483b0 @0x140e483b0: the texts (title plain, name and description html), the slot's binding when an item
    /// is bound, and the banner's LoadImage.</summary>
    void ShowEvent()
    {
        if (Host?.Entity == null || title == null || desc == null || name == null) return;
        Host.Set(title, "text", eventName);
        Host.Set(name, "htmlText", eventName);
        Host.Set(desc, "htmlText", eventDesc);
        if (boundSlot.Length > 0 && slot != null) Host.Set(slot, "binding", boundSlot);
        Host.Invoke(Host.Entity, "LoadImage", banner);
    }

    /// <summary>BindBoxItem @0x140e48770: the earlier slot dropped, the box item (its default rank) shown under
    /// "ItemEventOpenBoxDialog_{id}"; an item the data does not have binds nothing.</summary>
    void BindBoxItem(int itemId)
    {
        UnbindBoxItem();
        if (Model == null) return;
        var item = Item.Create(Model.Tables.Items, itemId, ItemTooltip.ItemRank(Model.Tables.Items, itemId));
        if (item == null) return;
        boundSlot = $"{TypeName}_{itemId}";
        Model.ItemSlots[boundSlot] = new ItemInfoSlot(boundSlot, item, 0, 0, 0);
    }

    /// <summary>UnbindBoxItem @0x140e48990: DestroyItemInfoSlot of the bound name.</summary>
    void UnbindBoxItem()
    {
        if (boundSlot.Length > 0) Model?.UnregisterItemSlot(boundSlot);
        boundSlot = "";
    }

    /// <summary>vfunc_67 @0x140e47aa0: UIDialog's close, the slot dropped and the children cleared; the event (m_178 box item,
    /// m_180 name, m_188 description, m_190 banner) stays until the next FUN_140e48050.</summary>
    public override void Close()
    {
        base.Close();
        UnbindBoxItem();
        title = name = desc = slot = requestButton = null;
    }

    /// <summary>SendEventReward @0x140e48600: with no event in the field a notice and the close; else EventReward mode 2, sent at most
    /// once a second (SendPacketThrottled key 100).</summary>
    public void SendEventReward()
    {
        if (Host?.Entity == null) return;
        if (CurrentEvent() == null)
        {
            Notice(Model?.Tables.Common(NotEventTimeKey) ?? "");
            Close();
            return;
        }
        if (Throttle.Send(new EventRewardBoxRequest(), ThrottleKey, ThrottleMsec, NowMsec(), p => Send((EventRewardBoxRequest)p))) Sent++;
    }

    /// <summary>FUN_140e47f10 @0x140e47f10 (EventReward 0xf7): result 2 with a failure shows the notice; an open dialog closes.</summary>
    public void OnEventReward(EventRewardMessage m)
    {
        if (m.Result != 2) return;
        if (!m.Ok) Notice(Model?.Tables.Common(FailKey) ?? "");
        if (!IsClosed) Close();
    }

    /// <summary>FUN_140e48050's CReservedWordTable::ReplaceObjectAndValueWords (reservedwordtable.cpp:253) of a game event
    /// string: the object words, then the value words (the local player's name for $MyPCName).</summary>
    public static string EventText(UiModel model, string text)
    {
        var words = model.Tables.ReservedWords;
        return words.ReplaceValueWords(words.ReplaceObjectWords(text ?? ""), model.HasLocalPlayer ? model.Player.Name : null);
    }

    /// <summary>The day's check of FUN_140e48050: the last opened day (YYYYMMDD) against today's.</summary>
    public static bool ShouldOpen(int lastOpenedDay, int today) => lastOpenedDay < today;

    /// <summary>YYYYMMDD of a calendar time (CMsTime year * 10000 + month * 100 + day).</summary>
    public static int DayNumber(DateTime time) => time.Year * 10000 + time.Month * 100 + time.Day;

    /// <summary>FUN_140e48050's today: CMsTime(GetServerTime()) is the server time in the server's time zone (MsTime.LocalTm),
    /// not the machine's.</summary>
    public static int DayNumber(long serverTime) => DayNumber(Ms2.Net.MsTime.LocalTm(serverTime));
}

/// <summary>
/// UIItemEventOpenBoxDialog's open triggers and FUN_140e48050 (@0x140e48050, uiitemeventopenboxdialog.cpp:164-192):
/// NotifyCompleteMyPC (OnNotifyCompleteMyPC @0x140e48020) on field entry and GameEventItemBox::OnStart (@0x1403caad0,
/// commonfiles/gameevent.cpp:4238-4243) when an ItemBox event starts while already in the field.
/// GameEventItemBox::vfunc_6 (@0x1403cab70, :4247-4251) only removes the event from CGameEventValueItemBox and leaves an
/// already-open dialog up; clicking the request button afterwards sees CurrentEvent() == null, shows
/// s_event_open_item_box_ui_not_event_time and closes (SendEventReward @0x140e48600, uiitemeventopenboxdialog.cpp:212-229).
/// </summary>
public sealed class ItemEventOpenBoxWatcher
{
    readonly ItemBoxEvents events;
    readonly Func<bool> hasLocalPlayer;
    readonly Func<int> fieldId;
    readonly Func<long> serverTime;
    readonly Func<int, int> lastOpenedDay;
    readonly Action<ItemBoxEvent> openDialog;
    bool attached;

    public ItemEventOpenBoxWatcher(
        ItemBoxEvents events,
        Func<bool> hasLocalPlayer,
        Func<int> fieldId,
        Func<long> serverTime,
        Func<int, int> lastOpenedDay,
        Action<ItemBoxEvent> openDialog)
    {
        this.events = events;
        this.hasLocalPlayer = hasLocalPlayer;
        this.fieldId = fieldId;
        this.serverTime = serverTime;
        this.lastOpenedDay = lastOpenedDay;
        this.openDialog = openDialog;
    }

    /// <summary>Subscribes to GameEventItemBox::OnStart (ItemBoxEvents.Started) so an Add while already in the field runs FUN_140e48050.</summary>
    public void Attach()
    {
        if (attached || events == null) return;
        attached = true;
        events.Started += OnEventStarted;
    }

    /// <summary>Unsubscribes from ItemBoxEvents.Started on HUD teardown.</summary>
    public void Detach()
    {
        if (!attached || events == null) return;
        attached = false;
        events.Started -= OnEventStarted;
    }

    void OnEventStarted(ItemBoxEvent _) => TryOpen();

    /// <summary>FUN_140e48050 (@0x140e48050, uiitemeventopenboxdialog.cpp:164-192): checks the field's active ItemBox event,
    /// local player presence, field match, and daily user value (list 0x578, event key) before opening the dialog.</summary>
    public bool TryOpen()
    {
        if (events == null) return false;
        int fid = fieldId();
        var e = events.Get(fid);
        if (e == null) return false;
        if (!hasLocalPlayer()) return false;
        if (e.FieldId != fid) return false;
        int today = ItemEventOpenBoxController.DayNumber(serverTime());
        if (!ItemEventOpenBoxController.ShouldOpen(lastOpenedDay(e.Key), today)) return false;
        openDialog(e);
        return true;
    }
}
