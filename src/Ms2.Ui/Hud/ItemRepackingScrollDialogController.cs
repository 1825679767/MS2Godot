using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The repacking scroll window, UIItemRePackingScrollDialog (ms2/uiitemrepackingscrolldialog.cpp, UI id 0x4f11, type name
/// "ItemRePackingScrollDialog", movie uiitemrepackingscrolldialog). The server's ItemRepackage type 0 names the scroll and opens
/// the window; the window shows the scroll's row (itemRePackingScroll.xml: levels, ranks, slots or pets); an item dropped on the
/// slot that the row accepts (CItemRePackingScrollTable::Check) is shown with the scrolls it takes; onRePacking sends the
/// request when enough scrolls are held; type 2 shows the repacked item's box and chat line, type 3 the error notice.
/// <para>STILL-OPEN: a drag source that is not an inventory slot (the client casts any MS2DragSlot to InvenSlot; only
/// inventory slots count here).</para>
/// </summary>
public sealed class ItemRepackingScrollDialogController : UiController, IItemScrollSlotOwner
{
    public override string Movie => "uiitemrepackingscrolldialog";
    protected override bool TweenEnabled => true;   // UIItemRePackingScrollDialog ctor: SetTweenEnabled(1) (uiitemrepackingscrolldialog.cpp:181)
    protected override string EntityMethod => "alignment";
    public override string TypeName => "ItemRePackingScrollDialog";

    /// <summary>vfunc_48 (@0x140f64160).</summary>
    public const int UiId = 0x4f11;
    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs.</summary>
    public override int ListedType => UiId;
    /// <summary>m_strSlot: "{0}.slot" of the type name (OnLoadComplete).</summary>
    public const string Slot = "ItemRePackingScrollDialog.slot";
    /// <summary>ItemScrollSlot's CreateItemInfoSlot icon type (1) and tooltip flags (0x20).</summary>
    public const int SlotFlags = 1, TipFlags = 0x20;
    /// <summary>The repacked box: FUN_140d73e40(0x11, Common 0x967, the window, "repacking_ok") and its button (Common 0x475).</summary>
    public const int DoneBoxType = 0x11, DoneText = 0x967, DoneButton = 0x475;
    public const string DoneTag = "repacking_ok";
    /// <summary>The slot's desc (FUN_140f63810: Common 0x966 with the scroll's item id and the count) and the pet row's limit
    /// (Common 0x53a).</summary>
    public const int SlotDesc = 0x966, PetLimit = 0x53a;
    /// <summary>The not enough scrolls code of the key map (FUN_140f62710 0xd).</summary>
    public const int NotValidStackCount = 0xd;
    /// <summary>The chat line kind of the repacked line (FUN_1412751b0(text, 0x14)).</summary>
    public const int ChatKind = 0x14;

    /// <summary>m_nOwner: the scroll's uid, set by the type 0 answer before the open.</summary>
    public long ScrollUid { get; set; }
    /// <summary>m_spItem: the item dropped on the slot.</summary>
    public Item Target { get; private set; }
    /// <summary>The item the ItemScrollSlot shows.</summary>
    public Item SlotItem { get; private set; }
    /// <summary>The window root takes input (FUN_1412761e0(m_30, 1) on each answer).</summary>
    public bool InputEnabled { get; private set; } = true;

    public Action<IOutPacket> Send = _ => { };
    /// <summary>g_143ab2a90.FindItemByUid: the inventory's item of the uid.</summary>
    public Func<long, Item> FindItem = _ => null;
    /// <summary>The repacked item written back to the inventory (the client reads into its shared CItem).</summary>
    public Action<Item> Store = _ => { };
    /// <summary>g_143ab2a90.FUN_140a5f180(id, 0): the bag count of an item id.</summary>
    public Func<int, int> CountItem = _ => 0;
    /// <summary>GetServerTime, in seconds (the lock's unlock time).</summary>
    public Func<long> ServerTime = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>The local player's name for the value words ($MyPCName).</summary>
    public Func<string> PlayerName = () => "";
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    public Func<bool> ShiftHeld = () => false;
    /// <summary>FUN_1412752d0(key, 1) and ShowSystemNotice(text, 1, 1).</summary>
    public event Action<string> NoticeText;
    /// <summary>FUN_1412751b0(text, kind): the chat log's system line.</summary>
    public event Action<string, int> ChatLine;
    public event Action Closed;

    bool slotRegistered, closing;

    string T(string key) => Model?.Tables.Common(key) ?? "";
    string Fmt(string key, params object[] a) => ClientFormat.Format(T(key), a);
    ItemTooltip Tip => new(Model, 0);

    // ---- load / close -----------------------------------------------------------------------------------------------

    /// <summary>
    /// OnLoadComplete (@0x140f610a0): the slot registered with its remove and drop fns; with the scroll held and its data the
    /// title is the scroll's name; with its row setData: itemGUID "0", the slot name and scrollDesc (<see cref="Description"/>).
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity == null) return;
        slotRegistered = true;                                                    // FUN_140d42540
        var scroll = FindItem(ScrollUid);
        if (scroll?.Data == null) return;
        if (Host.Child("m_title") is { } title) Host.Set(title, "text", Tip.Name(scroll));   // SetTextW of FUN_140527b10
        var row = Row(scroll);
        if (row == null) return;
        Host.Invoke("setData", Host.Obj(("itemGUID", "0"), ("bindID", Slot), ("scrollDesc", Description(row))));
    }

    /// <summary>vfunc_67 (@0x140f61ea0): the scroll uid reset, the slot unregistered, no item.</summary>
    public override void Close()
    {
        if (closing) return;
        closing = true;
        ScrollUid = 0;
        slotRegistered = false;                                                   // FUN_140d42630
        SlotItem = null;
        Target = null;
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

    /// <summary>vfunc_28 (@0x140f61b60): onRePacking, and the slot's notifyslotuse / notifyslotshiftclick (ItemScrollSlot,
    /// itemscrollslot.cpp).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onrepacking": OnRePacking(args); return false;              // vfunc_28 returns 0 after it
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
    /// "onRePacking" (vfunc_28 @0x140f61b60), with an argument: the item's uid (ParseUInt64W of its string). The item gone: code
    /// 1; the scroll or its data gone: 7; fewer of the scroll's item held (FUN_140a5f180(id, 0)) than the item's
    /// rePackingItemConsumeCount (GetRepackConsumeCount): 0xd; else ItemRepack: u8 1, the scroll, the item.
    /// </summary>
    void OnRePacking(object[] args)
    {
        if (args.Length < 1) return;                                             // SetArgsIfAny
        long uid = ParseUid(args[0]);
        var target = FindItem(uid);
        if (target == null) { ShowError(ItemRepackingScroll.InvalidTarget); return; }
        var scroll = FindItem(ScrollUid);
        if (scroll?.Data == null) { ShowError(ItemRepackingScroll.InvalidScroll); return; }
        int need = target.Data?.RePackingItemConsumeCount ?? 0;
        if (CountItem(scroll.Data.Id) < need) { ShowError(NotValidStackCount); return; }
        Send(new ItemRepackRequest(ScrollUid, uid));
    }

    /// <summary>ParseUInt64W: the digits of the string as an unsigned 64-bit number (0 when none).</summary>
    static long ParseUid(object arg)
    {
        string s = arg switch { string t => t, double d => d.ToString("R", CultureInfo.InvariantCulture), null => "", _ => arg.ToString() };
        ulong v = 0;
        foreach (char c in s.TrimStart())
        {
            if (!char.IsAsciiDigit(c)) break;
            v = unchecked(v * 10 + (ulong)(c - '0'));
        }
        return (long)v;
    }

    // ---- the answers ------------------------------------------------------------------------------------------------

    /// <summary>
    /// OnRePackingScrollPacket (@0x140f62020), the loaded window's part: the root's input back on (FUN_1412761e0(m_30, 1)),
    /// then type 2 (FUN_140f62200, its body in <paramref name="r"/>) or type 3 (FUN_140f625e0). Type 0 is the open (the scroll
    /// uid, then the open, by the caller). <paramref name="readBody"/> is CItem::ReadFromStream into a copy of the held record.
    /// </summary>
    public void OnPacket(ItemRepackPacket p, Maple2.PacketLib.Tools.ByteReader r, Func<EquipItem, EquipItem> readBody)
    {
        if (Host?.Entity == null) return;                                         // m_30
        SetInputEnabled(true);
        if (p.Type == 2) OnRepacked(r, readBody);
        else if (p.Type == 3 && Model != null && ErrorText(Model.Tables, p.Flag, p.Code) is { } text) NoticeText?.Invoke(text);
    }

    /// <summary>
    /// FUN_140f62200 (@0x140f62200): i16 result, i64 uid; a result other than 0 or the item of the uid gone: nothing. Else the
    /// item's body read in (the inventory's record replaced through <see cref="Store"/>; the inventory window redraws,
    /// FUN_141999e00), the repacked box (0x11, Common 0x967, tag repacking_ok, Enter does not answer, the item and its plain
    /// name, button 0x475; its button 0 closes the window, OnMessage @0x140f61f20) and the chat line
    /// s_item_repacking_scroll_success_system with the name.
    /// </summary>
    void OnRepacked(Maple2.PacketLib.Tools.ByteReader r, Func<EquipItem, EquipItem> readBody)
    {
        if (r == null) return;
        var (result, uid) = ItemRepackPacket.ReadRepackedHead(r);
        if (result != 0) return;
        if (FindItem(uid) is not { } held) return;
        var item = held.Clone();
        if (readBody != null && held.Record != null) item.Record = readBody(held.Record);
        Store(item);
        if (Target?.Uid == uid) Target = item;
        if (SlotItem?.Uid == uid) SlotItem = item;
        string name = Tip.Name(item);
        var box = MessageBoxQueue.Create(DoneBoxType, Model.Tables.Common(DoneText) ?? "", null, DoneTag);
        box.ItemUid = uid;
        box.EnterAllowed = false;                                                // FUN_141a024a0(0)
        box.SetItemEntry(item, name, 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);
        box.SetButtonLabelIds(DoneButton, 0, 0);
        box.Callback = (button, _) =>
        {
            if (button == 0) Close();                                             // vfunc_67
            return true;
        };
        ShowData(box);
        ChatLine?.Invoke(Fmt("s_item_repacking_scroll_success_system", name), ChatKind);
    }

    /// <summary>
    /// FUN_140f625e0 (@0x140f625e0): code 0 nothing; 1-7 and 0xc the key map's key (FUN_140f62710); else
    /// s_item_repacking_scroll_error_server_default with the flag and the code (ShowSystemNotice). Only while the window is
    /// loaded (the handler returns first while m_30 is null).
    /// </summary>
    public static string ErrorText(GameTables t, int flag, int code)
    {
        if (code == 0) return null;
        if (code is >= 1 and <= 7 or 0xc) return t.Common(ErrorKey(code)) ?? "";
        return ClientFormat.Format(t.Common("s_item_repacking_scroll_error_server_default") ?? "", flag, code);
    }

    /// <summary>FUN_140f62710's table (@0x140f62710); an unknown code is the empty key.</summary>
    public static string ErrorKey(int code) => code switch
    {
        1 => "s_item_repacking_scroll_error_invalid_target",
        7 => "s_item_repacking_scroll_error_invalid_scroll",
        2 => "s_item_repacking_scroll_error_invalid_target_data",
        3 => "s_item_repacking_scroll_error_impossible_slot",
        4 => "s_item_repacking_scroll_error_impossible_rank",
        5 => "s_item_repacking_scroll_error_impossible_level",
        9 => "s_item_repacking_scroll_error_tradable_item",
        8 => "s_item_repacking_scroll_error_not_limit_tradable_item",
        10 => "s_item_repacking_scroll_error_remain_count",
        0xd => "s_item_repacking_scroll_error_not_valid_stack_count",
        0xc => "s_item_repacking_scroll_error_server_fail_consume_scroll",
        0xb => "s_item_repacking_scroll_error_not_unlock_item",
        _ => "",
    };

    /// <summary>FUN_140f62710 (@0x140f62710): code 0 nothing; else the key's notice (FUN_1412752d0(key, 1)).</summary>
    void ShowError(int code)
    {
        if (code == 0) return;
        NoticeText?.Invoke(T(ErrorKey(code)));
    }

    void SetInputEnabled(bool enable)
    {
        InputEnabled = enable;
        var root = Host?.Entity;
        if (root == null) return;
        Host.Set(root, "mouseChildren", enable);
        Host.Set(root, "mouseEnabled", enable);
    }

    // ---- the texts ----------------------------------------------------------------------------------------------------

    /// <summary>GetRePackingScrollData (@0x140f62a90): the row of the scroll's first function argument.</summary>
    ItemRepackingScrollData Row(Item scroll) => scroll?.Data == null ? null : Model?.Tables.RepackingScroll(scroll.Data.FunctionArgInt(0, 0));

    /// <summary>
    /// OnLoadComplete's scrollDesc: the level ("{min}" or "{min}~{max}"), the coloured rank names (FUN_14183e9c0 of GetRankName)
    /// joined by ", ", and for a plain row the slot names (FUN_141811980(8, slot)) joined by ", " into
    /// s_item_repacking_item_limit_desc, for a pet row Common 0x53a into s_item_repacking_pet_limit_desc.
    /// </summary>
    public string Description(ItemRepackingScrollData row)
    {
        if (row == null) return "";
        string level = row.LevelMin == row.LevelMax ? ((ushort)row.LevelMin).ToString(CultureInfo.InvariantCulture)
            : $"{(ushort)row.LevelMin}~{(ushort)row.LevelMax}";
        string ranks = string.Join(", ", row.Ranks.Select(ColoredRank)).TrimEnd(',', ' ');
        string key, limit;
        if (!row.Pet)
        {
            key = "s_item_repacking_item_limit_desc";
            limit = string.Join(", ", row.Slots.Select(s => Model.Tables.SlotName((int)s))).TrimEnd(',', ' ');
        }
        else
        {
            key = "s_item_repacking_pet_limit_desc";
            limit = Model.Tables.Common(PetLimit) ?? "";
        }
        return Fmt(key, level, ranks, limit);
    }

    /// <summary>FUN_14183e9c0 of CStringTable::GetRankName: the rank's name in its colour.</summary>
    string ColoredRank(uint rank)
    {
        string name = rank == 0 ? Model.Tables.Common(0x4f9) ?? "" : T("s_word_rank_" + rank.ToString("00", CultureInfo.InvariantCulture));
        return Colored(name, (int)rank);
    }

    string Colored(string name, int rank) => $"<FONT color='#{Model.Tables.Items.TextColor(rank):x}'>{name}</FONT>";

    /// <summary>
    /// The slot's desc: FUN_140f63810, Common 0x966 formatted with the scroll's item id (unsigned) and the count it takes, then
    /// CReservedWordTable::ReplaceObjectAndValueWords (reservedwordtable.cpp:253: the object words, then the value words).
    /// </summary>
    public string SlotDescription(Item scroll, Item item)
    {
        string s = ClientFormat.Format(Model.Tables.Common(SlotDesc) ?? "", (uint)scroll.Data.Id, item.Data?.RePackingItemConsumeCount ?? 0);
        var words = Model.Tables.ReservedWords;
        return words.ReplaceValueWords(words.ReplaceObjectWords(s), PlayerName());
    }

    // ---- the slot (ItemScrollSlot) ------------------------------------------------------------------------------------

    /// <summary>FUN_140f62b70 (@0x140f62b70), the remove fn: selectItem with no argument (m_spItem stays, as in the client).</summary>
    void OnRemoved()
    {
        if (Host?.Entity == null) return;
        Host.Invoke("selectItem");
    }

    /// <summary>
    /// FUN_140f62be0 (@0x140f62be0), the drop fn: no scroll uid, the item gone, or the scroll or its data gone: nothing; the
    /// row's check (CItemRePackingScrollTable::Check) refusing: its notice; else the item on the slot, and selectItem with its
    /// coloured name (FUN_140528160), its uid and <see cref="SlotDescription"/>.
    /// </summary>
    public void Drop(long uid)
    {
        if (Host?.Entity == null) return;
        if (ScrollUid == 0) return;
        if (FindItem(uid) is not { } target) return;
        var scroll = FindItem(ScrollUid);
        if (scroll?.Data == null) return;
        var row = Row(scroll);
        int err = ItemRepackingScroll.Check(target, row, Model.IsFeatureEnabled, ServerTime());
        if (err != ItemRepackingScroll.Ok) { ShowError(err); return; }
        SlotItem = target;
        Host.Push(Slot);                                                          // SetItem, vfunc_10
        string desc = SlotDescription(scroll, target);
        Target = target;
        Host.Invoke("selectItem", Host.Obj(("itemName", Colored(Tip.Name(target), target.Rarity)),
            ("itemGUID", target.Uid.ToString(CultureInfo.InvariantCulture)), ("desc", desc)));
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
