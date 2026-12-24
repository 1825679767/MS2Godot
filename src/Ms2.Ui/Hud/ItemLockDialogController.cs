using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>A drag source that is an ItemLockSlot: the uid of the item in the named slot (null for another source).</summary>
public interface IItemLockSlotOwner
{
    long? LockSlotUid(string name);
}

/// <summary>
/// The item lock window, UIItemLockDialog (client/ms2/uiitemlockdialog.cpp, UI id 0x4f08, type name "ItemLockDialog", movie
/// uiitemlockdialog) with its ItemLockSlotBag of ItemLockSlots (itemlockslot.cpp), named "ItemLockDialog.%d". The state is
/// <see cref="ItemLockBook"/> (CItemLockManager); this controller shows it and runs the dialog's own paths: the mode 0 send
/// on load and on close, the lock / unlock buttons' confirm boxes, the tab change (note: SetTab @0x140f57f40 sets
/// CItemLockManager::m_nTab only; uiitemlockdialog.swf drives its own m_tab and calls OnChangeTab), inventory button/flag
/// sync on load, unload and tab change, placement beside the inventory (vfunc_43 / vfunc_66), per-frame missing-item
/// unlock (vfunc_15), and the drops.
/// </summary>
public sealed class ItemLockDialogController : UiController, IDragSlotOwner, IItemLockSlotOwner
{
    public override string Movie => "uiitemlockdialog";
    protected override bool TweenEnabled => true;   // UIItemLockDialog ctor: SetTweenEnabled(1) (uiitemlockdialog.cpp:106)
    protected override string EntityMethod => "alignment";
    public override string TypeName => "ItemLockDialog";

    public const int UiId = 0x4f08;

    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs.</summary>

    public override int ListedType => UiId;
    public const string Bag = "ItemLockDialog";
    /// <summary>ItemLockSlot::vfunc_8 (@0x140d41cf0): ASSlot(2) built with flags 0x1401f; ITooltip::vfunc_0: ASTooltip flags 0x20.</summary>
    public const int SlotFlags = 0x1401f, TooltipFlags = 0x20;
    /// <summary>The confirm box's tag (s_strItemLockConfirm) and type.</summary>
    public const string ConfirmTag = "itemlock_confirm";
    public const int ConfirmBoxType = 0x21;

    public ItemLockBook Book;
    /// <summary>The box is shown (FUN_140d73c60).</summary>
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    /// <summary>ShowSystemNotice / FUN_141275260: the notice text.</summary>
    public event Action<string> NoticeText;
    /// <summary>The server time, the item lock's clock.</summary>
    public Func<long> Now = () => 0;
    /// <summary>The dialog closed.</summary>
    public event Action Closed;
    /// <summary>A callback this port does not handle (the slot preview), raised by name.</summary>
    public event Action<string> Button;
    /// <summary>The key action held (the preview action 0x49406).</summary>
    public Func<int, bool> ActionKeyDown = _ => false;
    /// <summary>ItemPreviewMgr::IsHudOn (ms2dragslot.cpp:53).</summary>
    public Func<bool> IsPreviewHudOn = () => true;
    /// <summary>ItemPreviewMgr::OpenPreview(item, 0) (MS2DragSlot::vfunc_16 @0x140a7bbd0, ms2dragslot.cpp:46-56).</summary>
    public Action<Item> PreviewItem;
    /// <summary>Shift held (DragSlot::vfunc_13's check).</summary>
    public Func<bool> ShiftHeld = () => false;
    /// <summary>FUN_140d2cfc0: the item linked into the chat input.</summary>
    public Action<Item> LinkItem;
    /// <summary>The inventory item of a uid (Unk_Inventory::FindItemByUid) as the UI item; null when unknown.</summary>
    public Func<long, Item> FindItem = _ => null;
    /// <summary>An inventory slot needs a redraw (UIInventoryDialog::RefreshItemSlot).</summary>
    public event Action<long> InventorySlotRefresh;
    /// <summary>Inventory UpdateButtonState + FUN_141999e00 (0x4e2d) after the load (OnLoadComplete @0x140f56b00) and the unload
    /// (vfunc_26 @0x140f57160, uiitemlockdialog.cpp:160-185).</summary>
    public event Action InventoryButtons;
    /// <summary>Inventory FUN_141999e00 (0x4e2d, m_19c = 7) after a tab change while the inventory is open
    /// (UIItemLockDialog::vfunc_28 OnChangeTab, uiitemlockdialog.cpp:260-262).</summary>
    public event Action InventoryReset;
    /// <summary>The inventory window (0x4e2d) when it is open (Unk_BreakDialog&lt;UIInventoryDialog&gt;(0x4e2d) and FUN_141924630), else null.</summary>
    public Func<UiController> OpenInventory = () => null;
    /// <summary>vfunc_66 (@0x140f578f0, uiitemlockdialog.cpp:269-287) with the inventory closed: the "openWindowPos" message to the inventory with this dialog's id (0x4f08).</summary>
    public event Action<int> InventoryWindowPos;

    public ItemLockDialogController() { Unloaded += () => InventoryButtons?.Invoke(); }

    /// <summary>UIItemLockDialog::vfunc_43 (@0x140f57ab0, uiitemlockdialog.cpp:307-330): with the inventory open, sits left of it
    /// (its x minus this width, its y); else UIDialog's.</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity != null && OpenInventory() is { } inv) { PlaceLeftOf(inv); return; }
        base.Layout(stageW, stageH);
    }

    /// <summary>UIItemLockDialog::vfunc_66 (@0x140f578f0, uiitemlockdialog.cpp:269-287): with the inventory closed, sends
    /// "openWindowPos" with this dialog's id (0x4f08). With it open, docking is <see cref="Layout"/>'s.</summary>
    public void PlaceBesideInventory()
    {
        if (Host?.Entity == null || OpenInventory() != null) return;
        InventoryWindowPos?.Invoke(UiId);
    }

    /// <summary>The inventory that "openWindowPos" opened (UIInventoryDialog::vfunc_66, uiinventorydialog.cpp:1569): places the
    /// two side by side from this dialog's open position.</summary>
    public void PlaceBesideOpenedInventory()
    {
        if (Host?.Entity == null || OpenInventory() is not { } inv) return;
        PlaceSideBySide(this, OpenPosition(), inv);
    }

    /// <summary>UIItemLockDialog::vfunc_15 (@0x140f57c20, uiitemlockdialog.cpp:333-340): while the dialog is open (vfunc_55 == 0),
    /// asks CItemLockManager::RequestUnlockMissingItems to remove any bag slot whose item left the inventory. 0 B steady-state.</summary>
    public void Tick()
    {
        if (!IsClosed) Book?.RequestUnlockMissing();
    }

    bool closing;
    object bagChild;

    public static string SlotName(int i) => Bag + "." + i.ToString(CultureInfo.InvariantCulture);

    static bool ParseSlot(object name, out int index)
    {
        index = -1;
        return name is string n && n.StartsWith(Bag + ".", StringComparison.Ordinal)
            && int.TryParse(n.AsSpan(Bag.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out index)
            && index >= 0 && index < ItemLockBook.Slots;
    }

    // ---- load / close ------------------------------------------------------------------------------------------------

    /// <summary>OnLoadComplete (@0x140f56b00): BindItemBag, the item listener, SetTab(0), SendRequestItemLockMode0.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Book == null) return;
        Book.DialogOpen = true;
        Book.Mode = 0;
        Book.BagChanged += BindItemBag;
        Book.ItemRefresh += OnItemRefresh;
        Book.Notice += OnNotice;
        BindItemBag();
        Book.SendReset();
        InventoryButtons?.Invoke();
        UpdateLockButtons();
        PickFirst();
    }

    /// <summary>The item the window is opened for from the phone bag: it is picked as soon as the window can take one, as a click on it
    /// in the window's own list would. 0 for none.</summary>
    public long FirstItem;

    /// <summary>Picks an item from outside the window, now or when it is ready for one.</summary>
    public void Pick(long uid) { FirstItem = uid; PickFirst(); }

    /// <summary>A locked item is for the other tab, which the player opens.</summary>
    void PickFirst()
    {
        if (FirstItem == 0 || closing || Book is not { DialogOpen: true }) return;
        long uid = FirstItem;
        FirstItem = 0;
        if (FindItem(uid) is { Record: { } record } && Book.CanAdd(record)) Book.Select(record);
    }

    /// <summary>vfunc_67 (close): the slot binds released, the listener dropped, the mode 0 send.</summary>
    public override void Close()
    {
        if (closing) return;
        closing = true;
        if (Book != null)
        {
            Book.BagChanged -= BindItemBag;
            Book.ItemRefresh -= OnItemRefresh;
            Book.Notice -= OnNotice;
            Book.DialogOpen = false;
            Book.SendReset();
        }
        base.Close();
        bagChild = null;
        Closed?.Invoke();
    }

    void OnItemRefresh(long uid) => InventorySlotRefresh?.Invoke(uid);

    void OnNotice(int id, int arg)
    {
        string text = id == ItemLockBook.SelectedNotice
            ? Model?.Tables.Common("s_itemlock_selected_item")
            : Model?.Tables.Common(id);
        if (!string.IsNullOrEmpty(text) && arg != 0) text = ClientFormat.Format(text, arg);
        if (!string.IsNullOrEmpty(text)) NoticeText?.Invoke(text);
    }

    /// <summary>BindItemBag (@0x140f56ce0): the bag's "bagId" is the type name and its slots are pushed again; then the lock buttons.</summary>
    void BindItemBag()
    {
        if (Host?.Entity == null || closing) return;
        bagChild ??= Host.Child("m_itemBag");
        if (bagChild != null) Host.Set(bagChild, "bagId", Bag);
        for (int i = 0; i < ItemLockBook.Slots; i++) Host.Push(SlotName(i));
        UpdateLockButtons();
    }

    /// <summary>UpdateLockButtons (@0x140f56e00): m_lock and m_unLock are enabled while the bag holds an item.</summary>
    void UpdateLockButtons()
    {
        if (Host?.Entity == null || Book == null) return;
        bool has = Book.HasLockedItem;
        if (Host.Child("m_lock") is { } l) Host.Set(l, "enabled", has);
        if (Host.Child("m_unLock") is { } u) Host.Set(u, "enabled", has);
    }

    // ---- callbacks ---------------------------------------------------------------------------------------------------

    /// <summary>vfunc_28 (@0x140f572e0): OnItemLock / OnItemUnLock with an item in the bag ask to confirm, OnChangeTab switches.
    /// The slots' NotifyDragSlot callbacks: <see cref="SlotUse"/> and <see cref="SlotShiftClick"/>.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (Book == null) return false;
        switch (name.ToLowerInvariant())
        {
            case "onitemlock":
            case "onitemunlock":
                if (!Book.HasLockedItem) return false;
                AskConfirm();
                return true;
            case "onchangetab":
                if (args.Length == 0) return false; // the client reads the tab from its args and does nothing without them
                ChangeTab((int)Rt.ToUint32(args[0]));
                return true;
            case "notifyslotuse": return SlotUse(args);
            case "notifyslotshiftclick": return SlotShiftClick(args);
        }
        return false;
    }

    /// <summary>
    /// NotifyDragSlot::SlotUse for a lock slot: button 0 without Shift, DragSlot::vfunc_13 (pushed again); button 1, the
    /// preview key held (MS2DragSlot::vfunc_19, ItemLockSlot calls SetEnabled(true) at itemlockslot.cpp:73) calls
    /// MS2DragSlot::vfunc_16 (@0x140a7bbd0, ms2dragslot.cpp:46-56), else ItemLockSlot::vfunc_14 (itemlockslot.cpp:90):
    /// <see cref="RemoveFromSlot"/>.
    /// </summary>
    bool SlotUse(object[] args)
    {
        if (args.Length < 1 || !ParseSlot(args[0], out int i)) return false;
        int button = args.Length > 1 ? InventoryController.ArgInt(args[1]) : 0;
        if (button == 0) { if (!ShiftHeld()) Host.Push(SlotName(i)); }
        else if (button == 1)
        {
            if (ActionKeyDown(0x49406))
            {
                if (PreviewItem != null)
                {
                    if (ItemOf(i) is { } pv && IsPreviewHudOn()) PreviewItem(pv);
                }
                else Button?.Invoke("notifySlotUse");
            }
            else RemoveFromSlot(i);
        }
        return true;
    }

    /// <summary>NotifyDragSlot::SlotShiftClick, ItemLockSlot::vfunc_15 (itemlockslot.cpp:99): the item linked (FUN_140d2cfc0),
    /// then DragSlot::vfunc_15 (pushed again).</summary>
    bool SlotShiftClick(object[] args)
    {
        if (args.Length < 1 || !ParseSlot(args[0], out int i)) return false;
        if (ItemOf(i) is { } item) LinkItem?.Invoke(item);
        Host.Push(SlotName(i));
        return true;
    }

    /// <summary>The tab 0: a box of type 0x21 (tag "itemlock_confirm") whose yes sends mode 3 (UIMessageBox::HandleItemlockConfirmButton);
    /// the tab 1: the unlock confirm (text with ItemUnLockTime / 3600 hours), type 1, whose yes sends mode 3 (OnMessage).</summary>
    void AskConfirm()
    {
        if (Book.Mode == 0)
        {
            var box = MessageBoxQueue.Create(ConfirmBoxType, "", null, ConfirmTag);
            box.Callback = (button, _) => { if (button == 0) Book.Confirm(); return true; };
            ShowData(box);
        }
        else if (Book.Mode == 1)
        {
            int hours = (int)(Model.Tables.ItemUnLockTime / 3600);
            string text = Host.Player.Translate?.Invoke("$s_itemlock_msgbox_unlock_confirm") ?? "";
            var box = MessageBoxQueue.CreateWithCallback(ClientFormat.Format(text, hours), 1,
                (button, _) => { if (button == 0) Book.Confirm(); return true; });
            ShowData(box);
        }
    }

    /// <summary>OnChangeTab (uiitemlockdialog.cpp:248-264): with an item in the bag the bag is dropped (mode 0 send), then
    /// SetTab(mgr, tab) (m_nTab = tab) and the open inventory's FUN_141999e00 (m_19c = 7) refreshes the item seals.</summary>
    public void ChangeTab(int tab)
    {
        if (Book.HasLockedItem) { Book.SendReset(); BindItemBag(); }
        Book.Mode = (byte)(tab == 1 ? 1 : 0);
        UpdateLockButtons();
        InventoryReset?.Invoke();
    }

    // ---- the slots (ItemLockSlot) ------------------------------------------------------------------------------------

    public override IEnumerable<string> GetBagSlotBindings(string bag)
    {
        if (bag != Bag) return Array.Empty<string>();
        return Enumerable.Range(0, ItemLockBook.Slots).Select(SlotName);
    }

    public override object GetBinding(string name)
    {
        if (!ParseSlot(name, out int i)) return base.GetBinding(name);
        var item = ItemOf(i);
        if (item == null || Model == null || !Model.HasLocalPlayer) return null;      // vfunc_8: no local player, none
        var slot = new List<(string, object)>();
        return ItemSlot.Build(slot, item, Model.HasLocalPlayer, SlotFlags, Model, Model.ItemSlotSources) ? Host.Obj(slot.ToArray()) : null;
    }

    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!ParseSlot(name, out int i)) return base.GetSlotTooltip(name);
        var item = ItemOf(i);
        if (Model == null || !Model.HasLocalPlayer) return new AsTooltip();           // vfunc_0: no local player, none
        var tip = new ItemTooltip(Model, TooltipFlags) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        if (item == null || !tip.Fill(item)) return new AsTooltip();
        tip.SetEnablePreview(item);                                                    // the slot is enabled (its ctor)
        return tip.Data;
    }

    Item ItemOf(int slot) => Book[slot] is long uid and not 0 ? FindItem(uid) : null;

    // ---- IDragSlotOwner ----------------------------------------------------------------------------------------------

    public bool IsDragSlot(string name) => ParseSlot(name, out _);
    public void RefreshSlot(string name) { if (ParseSlot(name, out _)) Host.Push(name); }
    public void SlotDragStarted(string name) { }
    public void SlotDropUnresolved(string name) => RefreshSlot(name);

    /// <summary>ItemLockSlot::vfunc_18 (itemlockslot.cpp): an inventory item dropped on a slot is selected (FUN_140612e90); the
    /// source slot is refreshed either way. A bag slot dropped is not an item slot of the inventory and does nothing.</summary>
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        if (ParseSlot(name, out _) && Book != null && sourceOwner is IInvenSlotOwner inv && inv.InvenSlotUid(source) is long uid
            && inv.FindItem(uid) is { Record: { } rec })
            Book.Select(rec);
        sourceOwner?.RefreshSlot(source);
    }

    /// <summary>InvenSlot's right-click with this dialog at the head (use mode 10): the item is selected when the dialog is open.</summary>
    public void SelectFromInventory(Item item)
    {
        if (item?.Record != null && Book != null && Book.DialogOpen) Book.Select(item.Record);
    }

    public long? LockSlotUid(string name) => ParseSlot(name, out int i) && Book != null ? Book[i] : null;

    /// <summary>CItem::CanBeItemLocked (item.cpp): not already locked, not a PC bang, VIP or wedding item, and of an item type that locks.</summary>
    public static bool CanBeItemLocked(Ms2.Net.Packets.EquipItem rec, ItemData d)
    {
        if (rec == null || d == null || rec.LockState == 1 || d.PCBang || d.Vip || d.Wedding) return false;
        return d.Type is 1 or 5 or 9 or 11 or 12 or 13 or 21;
    }

    /// <summary>InvenSlot::vfunc_18's ItemLockSlot branch (invenslot.cpp:1245-1258): an item that can be locked dragged out of
    /// the bag onto an inventory slot: that slot's item replaces it when it can be locked too, else the item is removed.</summary>
    public void DroppedOnInventory(long oldUid, Item mine)
    {
        if (Book == null || FindItem(oldUid) is not { Record: { } old } || !Book.CanBeLocked(old)) return;
        if (mine?.Record != null && Book.CanBeLocked(mine.Record)) Book.Select(mine.Record);
        else Book.Remove(oldUid);
    }

    /// <summary>ItemLockSlot::vfunc_14: the slot's remove action sends mode 2 for its item.</summary>
    public void RemoveFromSlot(int slot)
    {
        if (Book != null && slot >= 0 && slot < ItemLockBook.Slots && Book[slot] != 0) Book.Remove(Book[slot]);
    }
}
