using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The socket unlock scroll window, UIItemSocketScrollDialog (ms2/uiitemsocketscrolldialog.cpp, UI id 0x4f10, type name
/// "ItemSocketScrollDialog", movie uiitemsocketscrolldialog). The server's ItemSocketScroll type 0 names the scroll (with its
/// chance and slot count) and opens the window; an item dropped on the slot that the scroll's row (itemSocketScroll.xml)
/// accepts is shown with the chance and the slots it would get; the action sends the request (asking first when the scroll would
/// open more slots than the item has); type 2 shows the item with its new slots and type 3 is the error notice.
/// <para>STILL-OPEN: a drag source that is not an inventory slot (the client casts any MS2DragSlot to InvenSlot; only
/// inventory slots count here).</para>
/// </summary>
public sealed class ItemSocketScrollDialogController : UiController, IItemScrollSlotOwner
{
    public override string Movie => "uiitemsocketscrolldialog";
    protected override bool TweenEnabled => true;   // UIItemSocketScrollDialog ctor: SetTweenEnabled(1) (uiitemsocketscrolldialog.cpp:164)
    protected override string EntityMethod => "alignment";
    public override string TypeName => "ItemSocketScrollDialog";

    /// <summary>vfunc_48 (@0x140f688b0).</summary>
    public const int UiId = 0x4f10;
    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs.</summary>
    public override int ListedType => UiId;
    /// <summary>m_strSlot: "{0}.slot" of the type name (the constructor).</summary>
    public const string Slot = "ItemSocketScrollDialog.slot";
    /// <summary>ItemScrollSlot's CreateItemInfoSlot icon type (1) and tooltip flags (0x20).</summary>
    public const int SlotFlags = 1, TipFlags = 0x20;
    /// <summary>The used box: CreateMessageBox(0x11, ...) and its button (Common 0x475).</summary>
    public const int UsedBoxType = 0x11, UsedButton = 0x475;

    /// <summary>m_nScrollUid: set by the type 0 answer before the open.</summary>
    public long ScrollUid { get; set; }
    /// <summary>m_nCount: the slot count the scroll opens (type 0's byte).</summary>
    public int Count { get; set; }
    /// <summary>m_nProb: type 0's value / 100, the chance in percent.</summary>
    public int Prob { get; set; }
    /// <summary>m_bHasItem (SetHasItem @0x140f65a90).</summary>
    public bool HasItem { get; private set; }
    /// <summary>m_spItem: the item dropped on the slot.</summary>
    public Item Target { get; private set; }
    /// <summary>The item the ItemScrollSlot shows.</summary>
    public Item SlotItem { get; private set; }

    public Action<IOutPacket> Send = _ => { };
    /// <summary>g_143ab2a90.FindItemByUid: the inventory's item of the uid.</summary>
    public Func<long, Item> FindItem = _ => null;
    /// <summary>The item's new slots written back into the inventory (the client edits the shared CItem in place).</summary>
    public Action<Item> Store = _ => { };
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    public Func<bool> ShiftHeld = () => false;
    /// <summary>ShowSystemNotice(text, 1, 1) and FUN_1412752d0(key, 1).</summary>
    public event Action<string> NoticeText;
    public event Action Closed;

    bool slotRegistered, closing;

    string T(string key) => Model?.Tables.Common(key) ?? "";
    string Fmt(string key, params object[] a) => ClientFormat.Format(T(key), a);
    ItemTooltip Tip => new(Model, 0);
    /// <summary>ShowMessageBox(text, 0, 0, ""): a plain box.</summary>
    void PlainBox(string text) => ShowData(MessageBoxQueue.Create(0, text, null, ""));

    // ---- load / close -----------------------------------------------------------------------------------------------

    /// <summary>
    /// OnLoadComplete (@0x140f64ac0, :210): the table reloaded, no item, the slot registered with its remove and drop fns; with
    /// the scroll held and its data the row's limit notice (FUN_140f65c10) and description (FUN_140f66680); initData with the
    /// slot name and the two texts.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity == null) return;
        HasItem = false;
        slotRegistered = true;                                                    // FUN_140d42540
        string notice = "", desc = "";
        var scroll = FindItem(ScrollUid);
        if (scroll?.Data != null)
        {
            var row = Row(scroll);
            notice = LimitNotice(row);
            desc = Description(scroll, row);
        }
        Host.Invoke("initData", Host.Obj(("bindSlotId", Slot), ("notice", notice), ("desc", desc)));
    }

    /// <summary>vfunc_67 (@0x140f64990): the slot unregistered, the scroll uid, the item flag, the item, the chance and the count
    /// reset.</summary>
    public override void Close()
    {
        if (closing) return;
        closing = true;
        slotRegistered = false;                                                   // FUN_140d42630
        SlotItem = null;
        ScrollUid = 0;
        HasItem = false;
        Target = null;
        Prob = Count = 0;
        base.Close();
        Closed?.Invoke();
    }

    /// <summary>The close button and Escape (UIDialog vfunc_69 / vfunc_70: this window has no vfunc_71 guard).</summary>
    public void RequestClose() => Close();

    public override void EscapeClose() => RequestClose();

    public override bool OnCallbackBeforeDialog(string name, object[] args)
    {
        if (!string.Equals(name, "onCloseDialog", StringComparison.OrdinalIgnoreCase)) return false;
        RequestClose();
        return true;
    }

    // ---- the movie's commands -------------------------------------------------------------------------------------

    /// <summary>vfunc_28 (@0x140f65030, :240): onClickAction, and the slot's notifyslotuse / notifyslotshiftclick (ItemScrollSlot,
    /// itemscrollslot.cpp).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onclickaction": OnClickAction(); return true;
            case "notifyslotuse": return SlotUse(args);
            case "notifyslotshiftclick":
                if (args.Length < 1 || !IsDragSlot(args[0] as string)) return false;
                Host.Push((string)args[0]);                                          // DragSlot::vfunc_15
                return true;
        }
        return false;
    }

    /// <summary>NotifyDragSlot::SlotUse: button 0 without Shift pushes the slot again; button 1 takes the item off
    /// (ItemScrollSlot vfunc_14 -> vfunc_17: SetItem(null), the remove fn, vfunc_10).</summary>
    bool SlotUse(object[] args)
    {
        if (args.Length < 1 || args[0] is not string slot || !IsDragSlot(slot)) return false;
        int button = args.Length > 1 ? InventoryController.ArgInt(args[1]) : 0;
        if (button == 0) { if (!ShiftHeld()) Host.Push(slot); }
        else if (button == 1) RemoveFromSlot(slot);
        return true;
    }

    public void RemoveFromSlot(string slot)
    {
        if (slot != Slot) return;
        SlotItem = null;
        OnRemoved();
        Host?.Push(slot);
    }

    /// <summary>
    /// OnClickAction (@0x140f66870, :457): nothing on the slot: nothing; the item gone or the scroll gone: their boxes; no row:
    /// nothing. An unlock row at a 100% chance: an item with fewer slots than the scroll opens asks first
    /// (s_itemsocket_scroll_ask_continue_socket_unlock, a yes sends, FUN_140f65a40); an item that cannot open more
    /// (CanExpandSlotsTo) gets the already_socket_unlock box. Else the request goes out.
    /// </summary>
    void OnClickAction()
    {
        if (!slotRegistered || SlotItem == null) return;                          // vfunc_25
        long uid = SlotItem.Uid;
        var target = FindItem(uid);
        if (target == null) { PlainBox(T("s_itemsocket_scroll_error_have_not_item")); return; }
        var scroll = FindItem(ScrollUid);
        if (scroll?.Data == null) { PlainBox(T("s_itemsocket_scroll_error_have_not_scroll")); return; }
        var row = Row(scroll);
        if (row == null) return;
        if (row.Type == ItemSocketScroll.TypeUnlock && Prob == 100)
        {
            // STILL-OPEN: the client reads the target's socket without a null check (a crash); an item without one sends here
            if (target.Record?.Socket is { } socket)
            {
                if (socket.MaxSlot < Count)
                {
                    var ask = MessageBoxQueue.CreateWithCallback(
                        Fmt("s_itemsocket_scroll_ask_continue_socket_unlock", (uint)Count, (uint)socket.MaxSlot, (uint)socket.MaxSlot), 1,
                        (b, box) => { if (b == 0) SendRequest(box.ItemUid); return true; });
                    ask.ItemUid = uid;
                    ShowData(ask);
                    return;
                }
                if (!ItemSocketScroll.CanExpandSlotsTo(socket, Count))
                {
                    PlainBox(Fmt("s_itemsocket_scroll_error_already_socket_unlock_msgbox", (uint)Count));
                    return;
                }
            }
        }
        SendRequest(uid);
    }

    /// <summary>SendItemSocketScroll (@0x140f670e0, :519): u8 1, the item and the scroll.</summary>
    void SendRequest(long uid) => Send(new ItemSocketScrollRequest(uid, ScrollUid));

    // ---- the answers ------------------------------------------------------------------------------------------------

    /// <summary>
    /// OnItemSocketScrollPacket (@0x140f64a20, :190), the open window's part: type 2 (FUN_140f672a0) while open, type 3
    /// (FUN_140f67650) always. Type 0 is the open (<see cref="ScrollUid"/>, <see cref="Count"/>, <see cref="Prob"/>, then the
    /// open, by the caller). <paramref name="readUsed"/> reads type 2's body for the item uid it is given
    /// (<see cref="ItemSocketScrollPacket.ReadUsed"/>).
    /// </summary>
    public void OnPacket(ItemSocketScrollPacket p, Func<long, ItemSocketScrollUsed> readUsed)
    {
        if (p.Type == 2) { if (!IsClosed) OnUsed(readUsed); }
        else if (p.Type == 3) { if (Model != null && ErrorText(Model.Tables, p.ErrorType, p.Code) is { } text) NoticeText?.Invoke(text); }
    }

    /// <summary>
    /// FUN_140f672a0 (@0x140f672a0, :547): FUN_14062a230 reads with the window's item (nothing while it has none or no socket);
    /// with the flag and its uid the item's transfer count and socket are replaced. The item of the uid gone: nothing; else the
    /// used box (0x11, s_itemsocket_scroll_complete_use with the count, Enter does not answer, the item and its plain name,
    /// button 0x475); its answer (OnUsedMsgBox @0x140f659e0) closes the window on button 0 while an item is held.
    /// </summary>
    void OnUsed(Func<long, ItemSocketScrollUsed> readUsed)
    {
        long held = Target?.Record?.Socket != null ? Target.Uid : 0;
        var used = readUsed?.Invoke(held) ?? default;
        if (used.HasSocket)
        {
            var record = Target.Record.Clone();
            record.Transfer = record.Transfer.Copy();
            record.Transfer.Count = used.TransferCount;                          // SetTransferCount
            record.Socket = used.Socket;
            var n = Target.Clone();
            n.Record = record;
            Target = n;
            if (SlotItem?.Uid == n.Uid) SlotItem = n;
            Store(n);
        }
        var item = FindItem(used.Uid);
        if (item == null) return;
        var box = MessageBoxQueue.Create(UsedBoxType, Fmt("s_itemsocket_scroll_complete_use", (uint)used.Count), null, "");
        box.EnterAllowed = false;
        box.SetItemEntry(item, Tip.Name(item), 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);
        box.SetButtonLabelIds(UsedButton, 0, 0);
        box.Callback = (button, _) =>
        {
            if (Target == null) return true;
            if (button == 0) Close();
            return true;
        };
        ShowData(box);
    }

    /// <summary>
    /// FUN_140f67650 (@0x140f67650, :569): code 0 nothing; 1-8 the check's key (ShowSocketScrollError); 9 the scroll not used;
    /// 10 the slot not opened; else s_itemsocket_scroll_error_server_default with the type and the code. Also while the window is
    /// shut.
    /// </summary>
    public static string ErrorText(GameTables t, int type, int code)
    {
        if (code == 0) return null;
        string Common(string k) => t.Common(k) ?? "";
        if (code is >= 1 and <= 8) return Common(CheckErrorKey(code));
        return code switch
        {
            9 => Common("s_itemsocket_scroll_error_server_fail_consume_scroll"),
            10 => Common("s_itemsocket_scroll_error_server_fail_unlock_socket"),
            _ => ClientFormat.Format(Common("s_itemsocket_scroll_error_server_default"), type, code),
        };
    }

    /// <summary>ShowSocketScrollError's table (@0x140f66f70, :492); an unknown code is the empty key.</summary>
    public static string CheckErrorKey(int code) => code switch
    {
        1 => "s_itemsocket_scroll_error_invalid_target",
        2 => "s_itemsocket_scroll_error_invalid_scroll",
        8 => "s_itemsocket_scroll_error_impossible_usepart",
        5 => "s_itemsocket_scroll_error_impossible_slot",
        6 => "s_itemsocket_scroll_error_impossible_rank",
        7 => "s_itemsocket_scroll_error_impossible_level",
        3 => "s_itemsocket_scroll_error_invalid_disable",
        4 => "s_itemsocket_scroll_error_socket_unlock_all",
        0xb => "s_itemsocket_scroll_error_already_socket_unlock",
        _ => "",
    };

    /// <summary>ShowSocketScrollError (@0x140f66f70): code 0 nothing; else the key's notice (FUN_1412752d0(key, 1)).</summary>
    void ShowError(int code)
    {
        if (code == 0) return;
        NoticeText?.Invoke(T(CheckErrorKey(code)));
    }

    // ---- the texts ----------------------------------------------------------------------------------------------------

    /// <summary>FUN_140f65b30 (@0x140f65b30, :358): the row of the scroll's first function argument.</summary>
    ItemSocketScrollData Row(Item scroll) => scroll?.Data == null ? null : Model?.Tables.SocketScroll(scroll.Data.FunctionArgInt(0, 0));

    /// <summary>
    /// FUN_140f65c10 (@0x140f65c10, :368): the level line (one level, upward, or the range), the coloured rank names and the slot
    /// names (FUN_141811980(8, slot), empty ones skipped), each after the first through s_itemsocket_scroll_limit_add; with
    /// feature 0x5e the parts (m_nUnk1c: 1 s_word_game, 2 Common 0x594); joined by lines into s_itemsocket_scroll_limit.
    /// </summary>
    public string LimitNotice(ItemSocketScrollData row)
    {
        if (row == null) return "";
        string level = row.LevelMin == row.LevelMax ? Fmt("s_itemsocket_scroll_limit_level", (ushort)row.LevelMin)
            : row.LevelMax == 0 ? Fmt("s_itemsocket_scroll_limit_level_upper", (ushort)row.LevelMin)
            : Fmt("s_itemsocket_scroll_limit_level_range", (ushort)row.LevelMin, (ushort)row.LevelMax);
        string sep = T("s_itemsocket_scroll_limit_add");
        var ranks = new System.Text.StringBuilder();
        for (int i = 0; i < row.Ranks.Length; i++)
        {
            string one = ColoredRank(row.Ranks[i]);
            ranks.Append(i != 0 ? ClientFormat.Format(sep, one) : one);
        }
        var slots = new System.Text.StringBuilder();
        foreach (uint s in row.Slots)
        {
            string one = Model.Tables.SlotName((int)s);
            if (one.Length == 0) continue;
            slots.Append(slots.Length != 0 ? ClientFormat.Format(sep, one) : one);
        }
        string use = "";
        if (Model.IsFeatureEnabled(0x5e))
        {
            int usePart = ItemSocketScroll.UsePart;   // a variable: the client reads the row's field, always 1 in this build
            if ((usePart & 1) != 0) use += T("s_word_game");
            if ((usePart & 2) != 0)
            {
                string outfit = Model.Tables.Common(0x594) ?? "";
                use += use.Length != 0 ? ClientFormat.Format(sep, outfit) : outfit;
            }
        }
        var all = new System.Text.StringBuilder();
        all.Append(level).Append('\n');
        all.Append(Fmt("s_itemsocket_scroll_limit_rank", ranks.ToString())).Append('\n');
        if (use.Length != 0) all.Append(Fmt("s_itemsocket_scroll_limit_usepart", use)).Append('\n');
        all.Append(Fmt("s_itemsocket_scroll_limit_slot", slots.ToString()));
        return Fmt("s_itemsocket_scroll_limit", all.ToString());
    }

    /// <summary>FUN_140f66680 (@0x140f66680, :439): s_itemsocket_scroll_desc with the scroll's coloured name and the count; a
    /// tradableCountDeduction row adds its line.</summary>
    public string Description(Item scroll, ItemSocketScrollData row)
    {
        if (scroll == null || row == null) return "";
        string desc = Fmt("s_itemsocket_scroll_desc", ColoredName(scroll), (uint)Count);
        if (row.TradableCountDeduction)
        {
            if (desc.Length != 0) desc += "\n";
            desc += T("s_itemsocket_scroll_tradableCountDeduction_desc");
        }
        return desc;
    }

    /// <summary>FUN_14183e9c0 of CStringTable::GetRankName: the rank's name in its colour.</summary>
    string ColoredRank(uint rank)
    {
        string name = rank == 0 ? Model.Tables.Common(0x4f9) ?? "" : T("s_word_rank_" + rank.ToString("00", CultureInfo.InvariantCulture));
        return Colored(name, (int)rank);
    }

    string Colored(string name, int rank) => $"<FONT color='#{Model.Tables.Items.TextColor(rank):x}'>{name}</FONT>";
    /// <summary>CItem::FUN_140528160: the item's name in its rarity's colour.</summary>
    string ColoredName(Item item) => Colored(Tip.Name(item), item.Rarity);

    // ---- the slot (ItemScrollSlot) ------------------------------------------------------------------------------------

    /// <summary>FUN_140f650a0 (:252): the remove fn: no item, selectItem with no argument, no item flag.</summary>
    void OnRemoved()
    {
        if (Host?.Entity == null) return;
        Target = null;
        Host.Invoke("selectItem");
        HasItem = false;
    }

    /// <summary>
    /// FUN_140f65130 (@0x140f65130, :262), the drop fn: no scroll uid, the item gone or the scroll gone: their boxes; the row's
    /// check (FUN_140627450) refusing: its notice; else the item on the slot, and selectItem with its coloured name and, for an
    /// unlock row, the chance (s_itemsocket_scroll_success_prob) and the result line (s_itemsocket_scroll_result: the slots it
    /// opens up to the most, the open ones, the most).
    /// </summary>
    public void Drop(long uid)
    {
        if (Host?.Entity == null) return;
        if (ScrollUid == 0) { PlainBox(T("s_itemsocket_scroll_error_have_not_scroll")); return; }
        if (FindItem(uid) is not { } target) { PlainBox(T("s_itemsocket_scroll_error_have_not_item")); return; }
        var scroll = FindItem(ScrollUid);
        if (scroll?.Data == null) { PlainBox(T("s_itemsocket_scroll_error_have_not_scroll")); return; }
        var row = Row(scroll);
        int err = ItemSocketScroll.Check(target, row, Model.IsFeatureEnabled);
        if (err != ItemSocketScroll.Ok) { ShowError(err); return; }
        Target = target;
        SlotItem = target;
        Host.Push(Slot);                                                          // SetItem, vfunc_10
        string prob = "", result = "";
        if (row.Type == ItemSocketScroll.TypeUnlock)
        {
            prob = Fmt("s_itemsocket_scroll_success_prob", (uint)Prob);
            var socket = target.Record.Socket;                                    // Check proved it is there
            int max = socket.MaxSlot;
            result = Fmt("s_itemsocket_scroll_result", (uint)Math.Min(max, Count), (uint)socket.Gems.Count, (uint)max);
        }
        Host.Invoke("selectItem", Host.Obj(("itemName", ColoredName(target)), ("successProb", prob), ("result", result)));
        HasItem = true;
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag) => Array.Empty<string>();

    public override object GetBinding(string name)
    {
        if (name != Slot) return base.GetBinding(name);
        var item = slotRegistered ? SlotItem : null;
        if (item == null || Model == null || !Model.HasLocalPlayer) return null;
        var slot = new List<(string, object)>();
        return ItemSlot.Build(slot, item, Model.HasLocalPlayer, SlotFlags, Model, Model.ItemSlotSources) ? Host.Obj(slot.ToArray()) : null;
    }

    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (name != Slot) return base.GetSlotTooltip(name);
        var item = slotRegistered ? SlotItem : null;
        if (Model == null || !Model.HasLocalPlayer || item == null) return new AsTooltip();
        var tip = new ItemTooltip(Model, TipFlags) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        return tip.Fill(item) ? tip.Data : new AsTooltip();
    }

    public bool IsDragSlot(string name) => slotRegistered && name == Slot;
    public void RefreshSlot(string name) { if (IsDragSlot(name)) Host?.Push(name); }
    public void SlotDragStarted(string name) { }
    public bool ScrollSlotDroppedOnBag(string source)
    {
        if (!IsDragSlot(source)) return false;
        RemoveFromSlot(source);
        return true;
    }

    public void SlotDropUnresolved(string name) => RefreshSlot(name);

    /// <summary>ItemScrollSlot::vfunc_18: the drop fn with the dragged slot, then the source pushed (DragSlot::vfunc_10).</summary>
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        if (IsDragSlot(name) && sourceOwner is IInvenSlotOwner inv && inv.InvenSlotUid(source) is long uid) Drop(uid);
        sourceOwner?.RefreshSlot(source);
    }
}
