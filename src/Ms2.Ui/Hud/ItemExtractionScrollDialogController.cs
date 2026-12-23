using System.Globalization;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The extraction scroll window, UIItemExtractionScrollDialog (ms2/uiitemextractionscrolldialog.cpp, UI id 0x4f49, type name
/// "ItemExtractionScrollDialog", movie uiitemextractionscrolldialog). The ItemExtraction item use opens it on the scroll
/// (@0x140d21ad0, feature 0x8f); an item dropped on its slot that has tries left and an itemExtraction.xml row is shown with
/// the item the scroll makes from it (the row's ResultItemID with the item's look); onOk asks for the row's ScrollCount, and
/// the yes sends ItemExtractionScroll; GlamourAnvil answers with the made item's look and the item's tries left, then closes.
/// <para>STILL-OPEN: a drag source that is not an inventory slot (the client casts any MS2DragSlot to InvenSlot; only
/// inventory slots count here). The inventory's seal of items without tries (ASItemSlot mode 4, asitemslot.cpp:1208) is
/// handled by <see cref="InventoryController.Sealed"/>.</para>
/// </summary>
public sealed class ItemExtractionScrollDialogController : UiController, IDragSlotOwner
{
    public override string Movie => "uiitemextractionscrolldialog";
    protected override bool TweenEnabled => true;   // UIItemExtractionScrollDialog ctor: SetTweenEnabled(1) (uiitemextractionscrolldialog.cpp:216)
    protected override string EntityMethod => "alignment";
    public override string TypeName => Name;

    public const string Name = "ItemExtractionScrollDialog";
    /// <summary>The UI id (GetItemUseDialog(0x4f49)).</summary>
    public const int UiId = 0x4f49;
    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs.</summary>
    public override int ListedType => UiId;
    /// <summary>The feature the use handler and vfunc_79 test (IsFeatureEnabled(0x8f)).</summary>
    public const int FeatureId = 0x8f;
    /// <summary>m_strBag: the type name (the ctor @0x140e49ec0).</summary>
    public const string Bag = Name;
    /// <summary>The slots' icon type (Slot::vfunc_8: ASSlot(2).FUN_1409c3860(item, player, 0x415)) and tooltip flags
    /// (Slot::vfunc_0: ASTooltip(player, 0x20, 2)).</summary>
    public const int IconType = 0x415, Flags = 0x20;
    /// <summary>The confirm box's type (CreateMessageBox(1, ...)).</summary>
    public const int ConfirmBoxType = 1;

    /// <summary>m_nScrollUid (SetScrollUid @0x140e4b2c0: only an item the inventory holds).</summary>
    public long ScrollUid { get; private set; }
    /// <summary>m_nTargetUid: the item dropped on the window.</summary>
    public long TargetUid { get; private set; }
    /// <summary>The bag's two items (SlotBag m_items, FUN_140e4b640): the target and the made item.</summary>
    public Item Target { get; private set; }
    public Item Made { get; private set; }

    public Action<IOutPacket> Send = _ => { };
    /// <summary>g_143ab2a90.FindItemByUid: the inventory's item of the uid.</summary>
    public Func<long, Item> FindItem = _ => null;
    /// <summary>An item's changed record written back to the inventory (the client edits its shared CItem).</summary>
    public Action<Item> Store = _ => { };
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    /// <summary>The inventory's RefreshInventoryDialog (@0x140e4b340: UpdateButtonState and FUN_141999e00 of 0x4e2d).</summary>
    public event Action InventoryRefresh;
    /// <summary>ShowSystemNotice(text, 1, log): the text and whether it also goes into the chat log (the success line does not).</summary>
    public event Action<string, bool> NoticeText;

    readonly List<string> slots = new();
    bool closing;

    string T(string key) => Model?.Tables.Common(key) ?? "";
    string Fmt(string key, params object[] a) => ClientFormat.Format(T(key), a);
    ItemTooltip Tip => new(Model, 0);

    /// <summary>SetScrollUid (@0x140e4b2c0): set only when the inventory holds the item.</summary>
    public void SetScrollUid(long uid)
    {
        if (FindItem(uid) == null) return;
        ScrollUid = uid;
    }

    // ---- load / close -----------------------------------------------------------------------------------------------

    /// <summary>OnLoadComplete (@0x140e4a580): the inventory refreshed, the bag of no items, and setData with two entries
    /// that bind the bag.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        InventoryRefresh?.Invoke();
        if (Host?.Entity == null) return;
        SetBag(null, null);
        Host.Invoke("setData", Host.Obj(("array", new object[] { Host.Obj(("binding", Bag)), Host.Obj(("binding", Bag)) })));
    }

    /// <summary>vfunc_67 (@0x140e49fc0): UIDialog's close, the bag unregistered, no target.</summary>
    public override void Close()
    {
        // a close at once while the close tween runs still unloads now (UIDialog::vfunc_68, uidialog.cpp:620-633), so the
        // inventory gets its break and lock buttons back
        if (closing) { base.Close(); return; }
        closing = true;
        ClearBag();
        TargetUid = 0;
        base.Close();
    }

    /// <summary>vfunc_26 (@0x140e4a550), the unload: UIDialog's, then the inventory refreshed.</summary>
    public ItemExtractionScrollDialogController() => Unloaded += () => InventoryRefresh?.Invoke();

    public void RequestClose() => Close();

    public override void EscapeClose() => RequestClose();

    public override bool OnCallbackBeforeDialog(string name, object[] args)
    {
        if (!string.Equals(name, "onCloseDialog", StringComparison.OrdinalIgnoreCase)) return false;
        RequestClose();
        return true;
    }

    /// <summary>vfunc_28 (@0x140e4a8b0): onOk; vfunc_28 returns 0 after it.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "onOk", StringComparison.OrdinalIgnoreCase)) OnOk();
        return false;
    }

    /// <summary>
    /// OnOk (@0x140e4b380): the target gone or without a row: nothing; else box type 1 of s_itemextraction_conform with the
    /// row's ScrollCount, whose yes (result 0) is SendItemExtractionScroll (@0x140e4a4b0): the scroll and the target.
    /// </summary>
    void OnOk()
    {
        if (FindItem(TargetUid) is not { } item) return;
        if (Model?.Tables.Extraction.ScrollCount(item.ItemId) is not { } count) return;
        var box = MessageBoxQueue.CreateWithCallback(Fmt("s_itemextraction_conform", count), ConfirmBoxType, (b, _) =>
        {
            if (b == 0) Send(new ItemExtractionScrollRequest(ScrollUid, TargetUid));
            return true;
        });
        ShowData(box);
    }

    // ---- the drop -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// FUN_140e4a920 (@0x140e4a920), an inventory item dropped on a slot: the window closed or the item gone: nothing; no tries
    /// left (GetExtractionCount &lt; 1) or no row: s_itemextraction_cannot. Else the made item from the row's ResultItemID and
    /// its rank (none: nothing) with the item's look (its proxy's vfunc_3) and its transfer's socket flag off and break
    /// refused (SetSocketTransferFlag(false), FUN_140635300); the item is the target, the bag holds both, and setData names
    /// them in their rank colours (FUN_14183e9c0), the target with consume (s_itemextraction_consume of the ScrollCount).
    /// </summary>
    public void Drop(long uid)
    {
        if (IsClosed || Model == null) return;
        if (FindItem(uid) is not { } item) return;
        if (Tries(item) < 1) { NoticeText?.Invoke(T("s_itemextraction_cannot"), true); return; }
        var table = Model.Tables.Extraction;
        if (table.ScrollCount(item.ItemId) is not { } count) { NoticeText?.Invoke(T("s_itemextraction_cannot"), true); return; }
        int resultId = table.ResultItemId(item.ItemId);
        var made = Item.Create(Model.Tables.Items, resultId, ItemTooltip.ItemRank(Model.Tables.Items, resultId));
        if (made?.Data == null) return;
        made.Record = MadeRecord(item, resultId, made.Rarity);
        TargetUid = uid;
        if (Host?.Entity == null) return;
        SetBag(item, made);
        Host.Invoke("setData", Host.Obj(("array", new object[]
        {
            Host.Obj(("binding", Bag), ("name", Colored(Tip.Name(item), item.Rarity)), ("consume", Fmt("s_itemextraction_consume", count))),
            Host.Obj(("binding", Bag), ("name", Colored(Tip.Name(made), made.Rarity))),
        })));
    }

    /// <summary>CItem::GetExtractionCount: m_d8, the record's i16 (<see cref="EquipItem.GlamorForges"/>); 0 without a record.</summary>
    public static int Tries(Item item) => item?.Record?.GlamorForges ?? 0;

    /// <summary>The made item's record: the target's look copied (Unk_ExProxyData::vfunc_3) and its transfer block with the
    /// socket transfer off and the break refused.</summary>
    static EquipItem MadeRecord(Item target, int id, int rarity)
    {
        var src = target.Record;
        var r = new EquipItem { Id = id, Rarity = rarity, Amount = 1 };
        if (src != null)
        {
            r.Color = src.Color;
            r.Appearance = (float[])(src.Appearance ?? Array.Empty<float>()).Clone();
        }
        r.Transfer.SocketTransferEnabled = false;
        r.Transfer.BreakDisabled = true;
        return r;
    }

    string Colored(string name, int rank) => $"<FONT color='#{Model.Tables.Items.TextColor(rank):x}'>{name}</FONT>";

    // ---- the answer ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// vfunc_79 (@0x140e4a010), GlamourAnvil with feature 0x8f on: result 0 finds the item and the made item (either gone:
    /// nothing more, the window stays), reads the made item's look and transfer into it, sets the item's tries and shows
    /// s_itemextraction_success with the made item's name; 1 s_itemextraction_inventoryfull; 2 s_itemextraction_lack_scroll;
    /// then vfunc_67 (the window closes).
    /// </summary>
    public void OnPacket(ItemExtractionPacket p)
    {
        if (Model == null || !Model.IsFeatureEnabled(FeatureId)) return;
        if (p.Result == ItemExtractionPacket.Ok)
        {
            if (FindItem(p.ItemUid) is not { } item) return;
            if (FindItem(p.ResultUid) is not { } made || made.Record == null) return;
            var madeCopy = made.Clone();
            madeCopy.Record = made.Record.Clone();
            madeCopy.Record.Color = p.Color;
            madeCopy.Record.Transfer = p.Transfer;
            Store(madeCopy);
            if (item.Record != null)
            {
                var itemCopy = item.Clone();
                itemCopy.Record = item.Record.Clone();
                itemCopy.Record.GlamorForges = p.Count;
                Store(itemCopy);
            }
            NoticeText?.Invoke(Fmt("s_itemextraction_success", Tip.Name(madeCopy)), false);   // uiitemextractionscrolldialog.cpp:263: bLog 0
        }
        else if (p.Result == ItemExtractionPacket.InventoryFull) NoticeText?.Invoke(T("s_itemextraction_inventoryfull"), true);
        else if (p.Result == ItemExtractionPacket.LackScroll) NoticeText?.Invoke(T("s_itemextraction_lack_scroll"), true);
        Close();
    }

    // ---- the bag (SlotBag of Slot) --------------------------------------------------------------------------------------

    /// <summary>FUN_140e4b640 (@0x140e4b640): the bag unregistered, then registered again with the two items, its slots
    /// "&lt;bag&gt;.&lt;i&gt;" (DragSlotBag::vfunc_15).</summary>
    void SetBag(Item target, Item made)
    {
        ClearBag();
        Target = target;
        Made = made;
        if (Model == null) return;
        Item[] items = { target, made };
        for (int i = 0; i < items.Length; i++)
        {
            string name = string.Create(CultureInfo.InvariantCulture, $"{Bag}.{i}");
            Model.ItemSlots[name] = new ItemInfoSlot(name, items[i], i, IconType, Flags);
            slots.Add(name);
        }
    }

    /// <summary>FUN_140e49c50: the bag unregistered.</summary>
    void ClearBag()
    {
        foreach (var n in slots) Model?.UnregisterItemSlot(n);
        slots.Clear();
        Target = Made = null;
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag) => bag == Bag ? slots : Array.Empty<string>();

    /// <summary>Slot::vfunc_0 (@0x140e499a0): ASTooltip(player, 0x20, 2) of the slot's item; none without one.</summary>
    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!slots.Contains(name)) return base.GetSlotTooltip(name);
        var item = Model?.ItemSlots.TryGetValue(name, out var s) == true ? s.Item : null;
        if (Model == null || !Model.HasLocalPlayer || item == null) return new AsTooltip();
        var tip = new ItemTooltip(Model, Flags) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        return tip.Fill(item) ? tip.Data : new AsTooltip();
    }

    public bool IsDragSlot(string name) => name != null && slots.Contains(name);
    public void RefreshSlot(string name) { if (IsDragSlot(name)) Host?.Push(name); }
    public void SlotDropUnresolved(string name) => RefreshSlot(name);

    /// <summary>Slot::vfunc_18 (@0x140e49900): an inventory slot dropped on it gives FUN_140e4a920 its uid (no local player:
    /// nothing), then the source pushed (DragSlot::vfunc_10).</summary>
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        if (IsDragSlot(name) && Model?.HasLocalPlayer == true && sourceOwner is IInvenSlotOwner inv && inv.InvenSlotUid(source) is long uid) Drop(uid);
        sourceOwner?.RefreshSlot(source);
    }
}
