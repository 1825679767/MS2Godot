using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// The saved-styles window of the beauty shop, UIBeautyShopStyleDialog (client/ms2/uibeautyshopstyledialog.cpp, type name
/// "BeautyShopStyleDialog" :797, movie uibeautyshopstyledialog). The state is the shop packet's modes (inbound 0x31,
/// FUN_140f05a80 @0x140f05a80, :1205-1366: <see cref="BeautyStylePacket"/>): the shop (mode 2), the saved list (0xd clears,
/// 0xe the expected count, 0xf the items -> <see cref="InitData"/> / <see cref="BuildItems"/>), the slot extend (0x14 ->
/// updateItems), the save (0x10, 0x11 -> updateItem), the delete (0x12 -> removeItemAndAdd), the apply (0x15) and the result (8).
/// The movie callbacks onClickExtendSlot, onClickDeleteCharacterCreateItem, onClickSaveCurStyle and onClickSave ask/bill and
/// send modes 0x13, 0x12, 0x10/0x11 and 0x15.
/// </summary>
public sealed class BeautyStyleDialogController : UiController
{
    public override string Movie => "uibeautyshopstyledialog";
    /// <summary>The CommonDepth layer of the movie: UIBeautyShopStyleDialog's ctor sets m_2c to 0xc (uibeautyshopstyledialog.cpp:782).</summary>
    public override int LoadLayer => CommonDepth.Scene;
    protected override string EntityMethod => "initData";
    public override string TypeName => "BeautyShopStyleDialog";
    /// <summary>UIBeautyShopStyleDialog's ctor (@0x140f03090, uibeautyshopstyledialog.cpp:778) has no SetTweenEnabled: m_c4 stays 0, so CloseDialog
    /// unloads at once (FUN_141924330, uidialog.cpp:393) and a following OpenDialog loads it again.</summary>
    protected override bool TweenEnabled => false;
    /// <summary>The ctor's SetFlag(0, 1) (uibeautyshopstyledialog.cpp:786): always on, so the field Esc's open-dialog test and
    /// CloseAllDialogs pass it by.</summary>
    public override bool AlwaysOn => true;
    /// <summary>vfunc_13 (uibeautyshopstyledialog.cpp:848): UIDialog's passes an always-on dialog, then Esc runs
    /// <see cref="RequestClose"/> and takes the key.</summary>
    public override bool EscapeKey()
    {
        if (IsClosed) return false;
        RequestClose();
        return true;
    }

    /// <summary>FUN_140f082d0 (uibeautyshopstyledialog.cpp:1605), Esc and "OnClickClose": nothing without a Customize; in shop mode 2
    /// or with no change (Customize::FUN_140cd2c20, <see cref="IBeautyCustomize.HasStyleChanges"/>) <see cref="Leave"/> at once; else
    /// common string 0x271 with buttons ok/cancel, whose answer 0 leaves (FUN_140f05850).</summary>
    public void RequestClose()
    {
        if (Customize == null) return;
        if (ShopMode == 2 || !Customize.HasStyleChanges) { Leave(); return; }
        var box = MessageBoxQueue.CreateWithCallback(Model.Tables.Common(0x271), 1, CloseOnOk);
        box.SetButtonPreset(2);
        ShowData(box);
    }

    /// <summary>FUN_140f08220 (uibeautyshopstyledialog.cpp:1591): nothing without a Customize; else the worn slot of the shop kind is
    /// restored and the dialog ends. The field's vfunc_149 and SetSubScene(0x620001d) of the same path are the host's
    /// <see cref="Closed"/> (LeaveBeautyScene of the scene host: the scene ends, the field's sub scene is back).</summary>
    public void Leave()
    {
        if (Customize == null) return;
        Customize.RestoreSlot(SlotOfKind(ShopKind));
        Close();
    }

    // ---- host-set parts -----------------------------------------------------------------------------------------------
    public IBeautyCustomize Customize;
    public Action<IOutPacket> Send = _ => { };
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    /// <summary>PC::GetEquipByUid(uid)->GetItem()->Clone() of the local player (mode 0x10 and 0x11): the worn item by uid, copied; null without one.</summary>
    public Func<long, EquipItem> CloneWorn = _ => null;
    /// <summary>The name of an item id (the string table's item name, FUN_141811980(1, id)).</summary>
    public Func<int, string> ItemName = _ => "";
    /// <summary>ShowSystemNotice(text, type, bLog) (@0x1412751f0): uibeautyshopstyledialog.cpp:1236/:1327 type 3 Info (log 1);
    /// :1298/:1322/:1345/:1348 type 1 Warning (log 1); :971 cap preview 0x270 type 1 Warning (log 0).</summary>
    public event Action<string, int, bool> ShowNotice;
    /// <summary>Same notice without the chat-log flag (kept for listeners that only inspect text and type).</summary>
    public event Action<string, int> NoticeText;

    void EmitNotice(string text, int type, bool log = true)
    {
        ShowNotice?.Invoke(text, type, log);
        NoticeText?.Invoke(text, type);
    }
    /// <summary>FUN_14134a2e0 (not recovered): the "not enough" box of the payment.</summary>
    public Action NotEnough;
    /// <summary>FUN_14134a120(4, 0, 0) of result 0x14 (:1342): ShowLackCurrency(shop kind 4, 0, 0), the lack notice of that currency.</summary>
    public Action Unavailable;
    /// <summary>PlayHairApplyEffect (@0x140f01350, mode 0x15): the own PC takes the wait-select state and its hair sub-state and the hair
    /// apply effect plays on it. Host-set.</summary>
    public Action PlayHairApplyEffect;
    /// <summary>The constants BeautyStyleExpandSlotPrice, BeautyStyleExpandSlotCount1time, BeautyStyleDefaultSlotCount and
    /// BeautyStyleMaxSlotCount (clientconstants.h:428-431), set from <see cref="GameTables"/>.</summary>
    public long ExpandSlotPrice = 790;
    public int ExpandSlotCount1Time = 3, DefaultSlotCount = 1, MaxExtendSlotCount = 12;

    /// <summary>Takes the four constants from the loaded tables (the host calls it when it creates the dialog).</summary>
    public void ApplyTables(GameTables t)
    {
        ExpandSlotPrice = t.BeautyStyleExpandSlotPrice;
        ExpandSlotCount1Time = t.BeautyStyleExpandSlotCount1time;
        DefaultSlotCount = t.BeautyStyleDefaultSlotCount;
        MaxExtendSlotCount = t.BeautyStyleMaxSlotCount;
        if (OpenSlots == 0) OpenSlots = DefaultSlotCount;
    }
    /// <summary>Customize::EquipItem (@0x140cd1c90) of a saved style (FUN_140f07a60 :1490): false when the gender or the slot refuses it. Host-set.</summary>
    public Func<EquipItem, bool> EquipSaved;
    /// <summary>EditItems::SelectId (@0x140ccb680) of the Customize. Host-set.</summary>
    public Action<int> SelectId;
    /// <summary>The item's gender check against the local player (Unk_BSItemData::IsGenderAllowed): false = refused. Host-set; unset = allowed.</summary>
    public Func<int, bool> IsGenderAllowed = _ => true;
    /// <summary>FUN_140f07a00 / FUN_140f079a0 (:1481, :1473): Customize::ShowSlot(6) / HideSlot(6), the cap preview. Host-set.</summary>
    public Action<bool> ApplyCapPreview;
    /// <summary>FUN_140f09630 (:1868): the gem equip's cap slot 0 is hidden (m_268). Host-set; unset = not hidden.</summary>
    public Func<bool> CapSlotHidden;
    /// <summary>PC::FUN_141655e10(slot)->GetItem()->GetItemUid(): the uid of the item worn in the slot, 0 for none. Host-set.</summary>
    public Func<int, long> WornItemUid = _ => 0;
    /// <summary>The selected index of the saved list (ASCoreList::GetSelectedIndex of m_items); unset reads the movie's list, -1 without one.</summary>
    public Func<int> SelectedIndex;
    /// <summary>GetFeePriceText (@0x14134a220) and CanPayFee (@0x14134a1d0): the price text and the affordability. Host-set, as in the shop.</summary>
    public Func<BeautyPayment, long, string> FeePriceText;
    public Func<BeautyPayment, long, bool> CanPay;
    /// <summary>The local player's level (GetPlayerLevel @0x140f01150), for the sale's discount.</summary>
    public Func<int> PlayerLevel = () => 0;
    /// <summary>FUN_14134a2e0(fee) (@0x14134a2e0): the "not enough" box of a fee the wallet does not cover. Host-set.</summary>
    public Action<BeautyPayment> NotEnoughFee;
    /// <summary>The sale events (CGameRule::GetDiscountedPrice); the host sets the shop's, as the shop's own.</summary>
    public BeautyShopSales Sales = new();
    /// <summary>The bill dialog (UIBillDialog 0x4e7b) with its data. Host-set; its answer goes to <see cref="OnBillAnswer"/>.</summary>
    public Action<BillData> OpenBill;
    /// <summary>True while the modal bill dialog is open (blocks callbacks to the style dialog).</summary>
    public Func<bool> BillIsOpen;
    /// <summary>Closes the open bill without an answer when this dialog closes.</summary>
    public Action CloseBill;
    /// <summary>WriteItemInfo (@0x140f324f0) of an item id: the movie fields (itemname, itemid, iconpath, isSkinBg, isHideSlot, itemmovie).</summary>
    public Func<int, IReadOnlyList<(string Name, object Value)>> ItemInfo;
    /// <summary>FUN_140f09630: the hair shop and the avatar currently wears a cap.</summary>
    public Func<bool> IsEquipCap;
    /// <summary>The page was left (the close path, not ported here): the host runs it.</summary>
    public event Action Closed;

    // ---- state --------------------------------------------------------------------------------------------------------
    public int ShopMode;                                     // m_26c
    public BeautyShopData Shop;                              // m_1b8
    public int OpenSlots;                                    // m_290
    public int ExpectedStyles;                               // m_294
    public bool ListArrived;                                 // m_260
    public readonly List<EquipItem> Saved = new();           // m_298
    /// <summary>m_2b0 / FUN_1412761e0(m_30, 1): a send awaits its answer; every mode after the list ones resets it.</summary>
    public bool Waiting;
    /// <summary>FUN_1412761e0(m_30, 0/1): movie input locked while a save/delete/extend/apply request is in flight.</summary>
    public bool InputOff;
    /// <summary>The saved list is complete (m_298.size() == m_294): InitData runs.</summary>
    public bool DataReady { get; private set; }
    public bool Closing;
    /// <summary>m_264: the "preview with cap" box is checked.</summary>
    public bool PreviewWithCap;
    /// <summary>Snapshot of the last slot rows built by <see cref="BuildItems"/> (saved, empty, locked), for verification.</summary>
    public readonly List<(int Idx, uint Merat, bool Enabled, bool Disabled)> BuiltSlots = new();

    public int SaleEventId => Shop?.ShopId ?? 0;
    public int ShopKind => Shop?.Category ?? 0;

    // ---- slot math ----------------------------------------------------------------------------------------------------

    /// <summary>GetMaxSlotCount: FUN_140f011f0() + the max-extend constant.</summary>
    public int MaxSlotCount => DefaultSlotCount + MaxExtendSlotCount;

    /// <summary>FUN_140f08f20: m_290 = min(n, GetMaxSlotCount).</summary>
    public void SetOpenSlots(int n) => OpenSlots = Math.Min(n, MaxSlotCount);

    /// <summary>FUN_140f01470 / FUN_140f09230: the slots are at the maximum.</summary>
    public bool AtMaxSlots => OpenSlots >= MaxSlotCount;

    /// <summary>GetRemainSlotCount @0x140f09260: m_290 - m_298.size().</summary>
    public int RemainSlots => OpenSlots - Saved.Count;

    /// <summary>FUN_140f09020: the saved item of the index, or null outside the list.</summary>
    public EquipItem SavedAt(int index) => (uint)index < (uint)Saved.Count ? Saved[index] : null;

    /// <summary>FUN_140f01070: the worn slot of a shop kind (1 -> 1, 2 -> 3, 3 -> 2, else 0).</summary>
    public static int SlotOfKind(int kind) => kind switch { 1 => 1, 2 => 3, 3 => 2, _ => 0 };

    // ---- load / close -------------------------------------------------------------------------------------------------

    /// <summary>OnLoadComplete (@0x140f03560, uibeautyshopstyledialog.cpp:811-819): chains to base and runs <see cref="InitData"/>
    /// so the movie initializes its title and slot list even when 0 saved styles arrive (no mode 0xf packet).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Closing = false;
        InitData();
    }

    public override void Close()
    {
        if (Closing) return;
        Closing = true;
        ApplyCapPreview?.Invoke(true);   // vfunc_67 -> FUN_140f07a00 (uibeautyshopstyledialog.cpp:825): restore cap slot 6
        PreviewWithCap = false;
        Waiting = false;
        InputOff = false;
        CloseBill?.Invoke();
        base.Close();
        Closed?.Invoke();
    }

    /// <summary>FUN_140f08f70: drop the selection and restore the worn hair (RestoreSlot of the shop kind's slot).</summary>
    public void DropSelection() => Customize?.RestoreSlot(SlotOfKind(ShopKind));

    // ---- packet 0x31 --------------------------------------------------------------------------------------------------

    /// <summary>FUN_140f05a80 (:1205): the first part updates the state; from the movie on (vfunc_55 false and the movie there) every
    /// mode resets the pending send, then modes 0x10, 0x11, 0x12, 0x15 and 8 act.</summary>
    public void OnPacket(BeautyStylePacket p)
    {
        switch (p.Mode)
        {
            case 2:
                ShopMode = p.ShopMode;
                Shop = p.Shop;
                break;
            case 0xd:
                Saved.Clear();
                DataReady = false;
                break;
            case 0xe:
                ExpectedStyles = p.ExpectedStyles;
                ListArrived = true;
                DataReady = false;
                if (Saved.Count == ExpectedStyles && Host?.Entity != null) InitData();
                // FUN_1422dc430 (@0x1422dc430) reads the load-complete flag (+0x54): a loaded movie is shown, vfunc_8(1) (:1220-1221)
                if (Host?.Entity != null) Host.SetVisible(Host.Entity, true);
                break;
            case 0x14:
                OnExtended(p);
                break;
            case 0xf:
                foreach (var s in p.Styles)
                {
                    s.Item.Slot = (EquipSlot)s.StyleSlot;   // CItem::SetSlot(i32 style slot), :1205-1366
                    Saved.Add(s.Item);
                }
                if (Saved.Count == ExpectedStyles) InitData();   // @0x140f06e10 (:1267-1268)
                break;
        }
        if (Closing || Host == null) return;
        Waiting = false;
        InputOff = false;   // FUN_1412761e0(m_30, 1) (:1272)
        switch (p.Mode)
        {
            case 0x10:
            case 0x11:
                OnSaved(p);
                break;
            case 0x12:
                OnRemoved(p);
                break;
            case 0x15:
                EmitNotice(Model.Tables.Common("s_beauty_msg_complete_apply_saved_style"), SystemTextController.Info, true);
                PlayHairApplyEffect?.Invoke();
                DropSelection();                          // FUN_140f092b0: m_2b0 = 0, FUN_140f08f70
                break;
            case 8:
                OnResult(p.Result);
                break;
        }
    }

    /// <summary>FUN_140f08160 (:1568): the shop payment's base amount.</summary>
    uint FeeAmount => (uint)(Shop?.Payment?.Amount ?? 0);

    /// <summary>FUN_140f096f0 (@0x140f096f0, uibeautyshopstyledialog.cpp:1886): builds the saved-style AS object.</summary>
    object BuildSavedItemObj(EquipItem item, int slotIndex, uint merat)
    {
        var members = new List<(string, object)>();
        if (ItemInfo?.Invoke(item.Id) is { } info) members.AddRange(info);
        members.Add(("idx", slotIndex));
        members.Add(("merat", merat));
        members.Add(("enableDelete", true));
        members.Add(("disable", !IsGenderAllowed(item.Id)));
        members.Add(("editable", false));
        return Host.Obj(members.ToArray());
    }

    /// <summary>FUN_140f09810 (@0x140f09810, uibeautyshopstyledialog.cpp:1900): builds an empty (enabled=true) or locked (enabled=false) slot AS object.</summary>
    object BuildEmptySlotObj(bool enabled) => enabled
        ? Host.Obj(("idx", -1), ("merat", 0))
        : Host.Obj(("idx", -1), ("merat", 0), ("enabled", false));

    /// <summary>SetExtendSlotVisible (@0x140f09300, uibeautyshopstyledialog.cpp:1820): m_extendSlot visibility.</summary>
    void SetExtendSlotVisible(bool visible)
    {
        if (Host?.Entity != null && Host.Child("m_extendSlot") is { } btn) Host.Set(btn, "visible", visible);
    }

    /// <summary>InitData (@0x140f06e10, uibeautyshopstyledialog.cpp:1370): populates movie initData, hides cap on hair shop,
    /// selects slot on Customize, refreshes buttons/fee, and builds the saved-style slot list.</summary>
    public void InitData()
    {
        DataReady = true;
        if (Host?.Entity == null) return;
        bool bCap = ShopKind == 1 && (IsEquipCap?.Invoke() ?? false);   // FUN_140f09630 (uibeautyshopstyledialog.cpp:1868-1882)
        bool bSale = SaleEventId > 0 && Sales.SaleIndex(SaleEventId, PlayerLevel()) == 0;
        Host.Invoke(Host.Entity, "initData", "$s_beauty_title_my_style_hair", bCap, bSale);   // :1386
        if (ShopKind == 1) ApplyCapPreview?.Invoke(false);   // FUN_140f079a0 (:1392-1393)
        Customize?.SelectSlot(SlotOfKind(ShopKind));   // :1394
        RefreshButtons();   // FUN_140f07cc0 (:1395)
        BuildItems();   // FUN_140f07e20 (:1396)
        if (ListArrived) Host.SetVisible(Host.Entity, true);   // m_260: vfunc_8(1) (:1400-1401)
    }

    /// <summary>FUN_140f07e20 (@0x140f07e20, uibeautyshopstyledialog.cpp:1530): builds all MaxSlotCount slots (saved items,
    /// open empty slots, locked slots) and invokes buildItems(arr, -1) plus m_extendSlot visibility.</summary>
    public void BuildItems()
    {
        BuiltSlots.Clear();
        uint fee = FeeAmount;
        int max = MaxSlotCount;
        var rows = new List<object>(max);
        for (int i = 0; i < max; i++)
        {
            if (i < OpenSlots)
            {
                if (i < Saved.Count && Saved[i] is { } item)
                {
                    BuiltSlots.Add(((int)item.Slot, fee, true, !IsGenderAllowed(item.Id)));
                    if (Host?.Entity != null) rows.Add(BuildSavedItemObj(item, (int)item.Slot, fee));
                }
                else
                {
                    BuiltSlots.Add((-1, 0, true, false));
                    if (Host?.Entity != null) rows.Add(BuildEmptySlotObj(true));
                }
            }
            else
            {
                BuiltSlots.Add((-1, 0, false, false));
                if (Host?.Entity != null) rows.Add(BuildEmptySlotObj(false));
            }
        }
        if (Host?.Entity == null) return;
        Host.Invoke(Host.Entity, "buildItems", DataProvider(rows), -1);   // ASDataProvider (:1535, :1562)
        SetExtendSlotVisible(OpenSlots < max);   // :1564
    }

    /// <summary>ASDataProvider (uibeautyshopstyledialog.cpp:1535): a scaleform.clik.data.DataProvider with the rows pushed
    /// (BeautyShopStyleDialog.buildItems / CustomStyle.buildStyleTo require IDataProvider).</summary>
    object DataProvider(IEnumerable<object> values)
    {
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        foreach (var v in values) Host.Invoke(dp, "push", v);
        return dp;
    }

    /// <summary>FUN_140f07520 (@0x140f07520, uibeautyshopstyledialog.cpp:1430): updates the movie's setFee line.</summary>
    public void UpdateFee(BeautyPayment fee, uint price)
    {
        if (Host?.Entity == null) return;
        int level = PlayerLevel();
        bool sale = SaleEventId > 0 && Sales.SaleIndex(SaleEventId, level) == 0;
        if (fee == null)
        {
            string d = Model.Tables.Common("s_beauty_fee_default");
            Host.Invoke(Host.Entity, "setFee", d, d, sale, false);
            return;
        }
        if (FeePriceText == null) return;
        uint cut = Sales.DiscountedPrice(SaleEventId, price, level);
        if (cut != price) Host.Invoke(Host.Entity, "setFee", AchieveTexts.Group(price), FeePriceText(fee, cut), sale, true);
        else Host.Invoke(Host.Entity, "setFee", FeePriceText(fee, price), cut.ToString(System.Globalization.CultureInfo.InvariantCulture), sale, false);
    }

    /// <summary>Mode 0x14 (@0x140f05a80 :1225-1247): FUN_140f08f20(extended + default); with the movie and the list there,
    /// shows "s_beauty_msg_complete_extend_style_slot" and invokes updateItems(old, emptySlots) + m_extendSlot visibility.</summary>
    void OnExtended(BeautyStylePacket p)
    {
        int old = OpenSlots;
        SetOpenSlots(p.ExtendedSlots + DefaultSlotCount);
        if (Host == null || !ListArrived) return;
        int added = Math.Max(0, OpenSlots - old);
        if (added > 0)
        {
            // UIBeautyShopStyleDialog (@0x140f05a80, uibeautyshopstyledialog.cpp:1236): ShowSystemNotice(strMsg, 3, 1)
            EmitNotice(ClientFormat.Format(Model.Tables.Common("s_beauty_msg_complete_extend_style_slot"), added), SystemTextController.Info, true);
            if (Host.Entity != null)
            {
                var rows = new List<object>(added);
                for (int i = old; i < OpenSlots; i++) rows.Add(BuildEmptySlotObj(true));
                Host.Invoke(Host.Entity, "updateItems", old, new AsArray(Host.RT, rows));   // :1244
                SetExtendSlotVisible(OpenSlots < MaxSlotCount);
            }
        }
    }

    /// <summary>Modes 0x10 and 0x11 (:1274-1299): the worn item by uid is copied into the new saved slot with the packet's uid,
    /// slot and time, and updateItem(index, obj) updates the movie; no worn item or copy: nothing (returns before the notice).</summary>
    void OnSaved(BeautyStylePacket p)
    {
        var copy = CloneWorn(p.Uid);
        if (copy == null) return;
        copy.Uid = p.NewUid;
        copy.CreationTime = p.Time;
        copy.Slot = (EquipSlot)p.Slot;   // CItem::SetSlot(byte slot)
        int index = Saved.Count;
        Saved.Add(copy);
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "updateItem", index, BuildSavedItemObj(copy, p.Slot, FeeAmount));   // :1297
        EmitNotice(Model.Tables.Common("s_beauty_msg_complete_save_hair_style"), SystemTextController.Warning, true);
    }

    /// <summary>Mode 0x12 (:1301-1324): the item with the uid leaves the list (the first one), removeItemAndAdd(index, newSize,
    /// emptyObj) updates the movie, the notice shows and the selection drops.</summary>
    void OnRemoved(BeautyStylePacket p)
    {
        int at = Saved.FindIndex(s => s != null && s.Uid == p.Uid);
        if (at >= 0) Saved.RemoveAt(at);
        if (at >= 0 && Host?.Entity != null)
            Host.Invoke(Host.Entity, "removeItemAndAdd", at, Saved.Count, BuildEmptySlotObj(true));   // :1320
        EmitNotice(Model.Tables.Common("s_beauty_msg_complete_remove_saved_hair_style"), SystemTextController.Warning, true);
        DropSelection();
    }

    /// <summary>Mode 8, the result (:1332): 2 the payment's box, 0x14 the shortcut, 0x18 and 0x19 a notice, 0x13 and 0x17 a plain
    /// box, 7 common string 0x273 and any other common string 0x272 with the code; the last two end the dialog on ok.</summary>
    void OnResult(int code)
    {
        switch (code)
        {
            case 2: NotEnough?.Invoke(); break;
            case 0x14: Unavailable?.Invoke(); break;
            case 0x18: EmitNotice(Model.Tables.Common("s_beauty_msg_error_style_apply_already"), SystemTextController.Warning, true); break;
            case 0x19: EmitNotice(Model.Tables.Common("s_beauty_msg_error_style_save_cant_not_beauty_day"), SystemTextController.Warning, true); break;
            case 0x13: Plain("s_beauty_msg_error_style_slot_extend_max"); break;
            case 0x17: Plain("s_beauty_msg_error_style_disable_gender"); break;
            case 7: ShowData(MessageBoxQueue.CreateWithCallback(Model.Tables.Common(0x273), 0, CloseOnOk)); break;
            default: ShowData(MessageBoxQueue.CreateWithCallback(ClientFormat.Format(Model.Tables.Common(0x272), code), 0, CloseOnOk)); break;
        }
    }

    void Plain(string key) => ShowData(MessageBoxQueue.CreateWithCallback(Model.Tables.Common(key), 0, (_, _) => true));

    /// <summary>FUN_140f05850 (uibeautyshopstyledialog.cpp:1173): the answer 0 runs FUN_140f08220 (<see cref="Leave"/>).</summary>
    bool CloseOnOk(int button, MessageBoxData _)
    {
        if (button == 0) Leave();
        return true;
    }

    // ---- movie callbacks (vfunc_28) -----------------------------------------------------------------------------------

    public override bool OnCallback(string name, object[] args)
    {
        if (BillIsOpen?.Invoke() == true || InputOff) return false;
        switch (name.ToLowerInvariant())
        {
            case "onclickextendslot": ClickExtendSlot(); return true;
            case "onclickclose": RequestClose(); return true;   // :899
            case "onchangeitem": ChangeItem(args); return true;
            case "onclickreset": ClickReset(); return true;
            case "onclicksave": ClickSave(); return true;
            case "oncheckpreviewwithcap": CheckPreviewWithCap(args); return true;
            case "onclicksavecurstyle": ClickSaveCurStyle(); return true;
            case "onclickdeletecharactercreateitem":
                if (args.Length > 0) ClickDelete((int)Rt.ToNumber(Host.Get(args[0], "index")));
                return true;
        }
        return false;
    }

    /// <summary>FUN_140f08950 (@0x140f08950, :1661): with the movie there and the box not as asked, the cap slot follows and the page's
    /// "forceChangeCheckPreviewWithCap" answers the state.</summary>
    void ForcePreview(bool preview)
    {
        if (Host?.Entity == null || PreviewWithCap == preview) return;
        ApplyCapPreview?.Invoke(preview);
        PreviewWithCap = Rt.ToBoolean(Host.Invoke(Host.Entity, "forceChangeCheckPreviewWithCap", preview));
    }

    int ListSelectedIndex()
    {
        if (SelectedIndex != null) return SelectedIndex();
        var list = Host?.Child("m_customStyle") is { } cs ? Host.Get(cs, "m_items") : null;
        return list == null ? -1 : Rt.ToInt32(Host.Get(list, "selectedIndex"));
    }

    /// <summary>FUN_140f07cc0 (@0x140f07cc0, :1509): save and reset follow the style change; the fee line is updated via
    /// FUN_140f07520 (<see cref="UpdateFee"/>).</summary>
    void RefreshButtons()
    {
        if (Host?.Entity == null || Customize == null) return;
        bool changed = Customize.HasStyleChanges;
        if (Host.Child("m_save") is { } sv) Host.Set(sv, "enabled", changed);
        if (Host.Child("m_reset") is { } rs) Host.Set(rs, "enabled", changed);
        var fee = GetFee(out uint price);
        if (changed) UpdateFee(fee, price); else UpdateFee(null, 0);
    }

    /// <summary>OnChangeItem (@0x140f08950 then FUN_140f08ae0, :877-896): the cap preview off, the argument object's "index" picks the saved
    /// style, which FUN_140f07a60 (:1490) puts on and selects; a refused one is the gender box (only when the gender is the cause).</summary>
    void ChangeItem(object[] args)
    {
        if (args == null || args.Length == 0) return;
        ForcePreview(false);
        if (args.Length > 3 && args[3] != null && Host.Get(args[3], "index") is { } ix && Customize != null)
        {
            var item = SavedAt(Rt.ToInt32(ix));
            if (item != null && item.Id != 0)
            {
                if (EquipSaved?.Invoke(item) == true) SelectId?.Invoke(item.Id);
                else if (!IsGenderAllowed(item.Id)) Plain("s_beauty_msg_error_save_style_disable_gender");
            }
        }
        RefreshButtons();
    }

    /// <summary>OnClickReset (@0x140f08470, :1622): the cap preview off, then the selection dropped and the hair restored.</summary>
    public void ClickReset()
    {
        if (Host?.Entity == null) return;
        ForcePreview(false);
        DropSelection();
        SelectIndexNone();
    }

    void SelectIndexNone()
    {
        var list = Host?.Child("m_customStyle") is { } cs ? Host.Get(cs, "m_items") : null;
        if (list != null) Host.Set(list, "selectedIndex", -1);
        RefreshButtons();   // FUN_140f08ba0
    }

    /// <summary>The NotifyChangeActiveMyCodiTab handler (@0x140f09380, uibeautyshopstyledialog.cpp:1829): the outfit tab in use ran out, so a
    /// box says so and its OK looks at the worn cap again; another tab does it at once.</summary>
    public void OnCodiTabChanged(bool active)
    {
        if (Host?.Entity == null || Customize == null) return;
        if (active) RefreshCapPreview();
        else ShowData(MessageBoxQueue.CreateWithCallback(Model.Tables.Common("s_beauty_msg_by_expired_codi"), 0,
            (button, _) => { if (button == 0) RefreshCapPreview(); return true; }));
    }

    /// <summary>FUN_140f09560 (:1849-1864): the hair shop's cap box follows the cap now worn, and the preview is applied to it.</summary>
    void RefreshCapPreview()
    {
        if (Host?.Entity == null || Customize == null || ShopKind != 1) return;
        Host.Invoke(Host.Entity, "setEnableCheckPreviewWithCap", IsEquipCap?.Invoke() ?? false);
        ApplyCapPreview?.Invoke(PreviewWithCap);
    }

    /// <summary>OnCheckPreviewWithCap (:960): the hair shop only; the box is taken, and a hidden cap slot gives the notice 0x270.</summary>
    void CheckPreviewWithCap(object[] args)
    {
        if (ShopKind != 1 || args == null || args.Length == 0 || Host?.Entity == null) return;
        bool preview = Rt.ToBoolean(args[0]);
        if (PreviewWithCap != preview) ApplyCapPreview?.Invoke(preview);
        PreviewWithCap = preview;
        // uibeautyshopstyledialog.cpp:971: FUN_141275260(0x270, 1, 0) -> bLog = 0
        if (preview && (CapSlotHidden?.Invoke() ?? false)) EmitNotice(Model.Tables.Common(0x270), SystemTextController.Warning, false);
    }

    /// <summary>onClickSaveCurStyle (:970-996): the cap preview off and the selection dropped; with no slot left a plain box at the maximum, else
    /// the extend-and-save ask (answer 0: mode 0x11 with the worn item's uid, FUN_140f05880); with a free slot mode 0x10 (FUN_140f07310).</summary>
    public void ClickSaveCurStyle()
    {
        if (Host?.Entity == null) return;
        ForcePreview(false);
        DropSelection();
        SelectIndexNone();
        if (RemainSlots <= 0)
        {
            if (AtMaxSlots) { Plain("s_beauty_msg_error_style_slot_max_in_style_npc"); return; }
            var box = MessageBoxQueue.CreateWithCallback(
                ClientFormat.Format(Model.Tables.Common("s_beauty_msg_ask_save_style_extend_in_style_npc"), ExpandSlotPrice, ExpandSlotCount1Time), 1, SaveInNewSlot);
            box.EnterAllowed = false;
            ShowData(box);
            return;
        }
        SaveInFreeSlot();
    }

    /// <summary>FUN_140f07310 (@0x140f07310, uibeautyshopstyledialog.cpp:1407): mode 0x10 with the uid of the item worn in
    /// the shop kind's slot and locks input (:1421); nothing without one.</summary>
    bool SaveInFreeSlot()
    {
        long uid = WornItemUid(SlotOfKind(ShopKind));
        if (uid == 0) return false;
        Send(new BeautySaveStyleRequest(uid, false));
        Waiting = true;
        InputOff = true;
        return true;
    }

    /// <summary>FUN_140f05880 (@0x140f05880, :1182): the answer 0 sends mode 0x11 (SendBeautyMode17 @0x140f012d0) with the worn item's uid.</summary>
    bool SaveInNewSlot(int button, MessageBoxData _)
    {
        if (button != 0) return true;
        long uid = WornItemUid(SlotOfKind(ShopKind));
        if (uid == 0) return true;
        Send(new BeautySaveStyleRequest(uid, true));
        Waiting = true;
        InputOff = true;
        return true;
    }

    /// <summary>GetFee (@0x140f08190): the shop's payment; its amount is the price only in shop mode 4.</summary>
    BeautyPayment GetFee(out uint price)
    {
        price = 0;
        if (Shop == null) return null;
        if (Customize != null && ShopMode == 4) price = (uint)Shop.Payment.Amount;
        return Shop.Payment;
    }

    /// <summary>OnClickSave (:900-958): an unselected list is the error box; the selected saved style needs the player's gender; then the bill
    /// (BuildBillRows @0x140f084e0, shop mode 4 only) goes to the bill dialog with shop kind 2. The selected index is the list the page
    /// builds (<see cref="BuildItems"/>, FUN_140f096f0), so without a selection nothing is billed.</summary>
    public void ClickSave()
    {
        if (Customize == null) { }
        else
        {
            int index = ListSelectedIndex();
            if (index == -1) { Plain("s_beauty_msg_error_invalid_selected_style"); return; }
            var item = SavedAt(index);
            if (item == null || item.Id == 0) return;
            if (!IsGenderAllowed(item.Id)) { Plain("s_beauty_msg_error_style_disable_gender"); return; }
        }
        if (OpenBill == null || BuildBill(out var fee) is not { } bill) return;
        OpenBill(new BillData
        {
            Answer = OnBillAnswer,
            Category = bill.Category,
            Rows = new() { (bill.Detail, bill.PriceText) },
            ShopKind = 2,
            FeeType = fee.Type, FeeItemId = fee.ItemId, FeeIconTag = fee.IconTag ?? "",
            Price = bill.Total,
        });
    }

    /// <summary>BuildBillRows (@0x140f084e0, :1632): the one row of a changed hair (its fee) or of an unchanged one (no fee); null without
    /// a Customize or outside shop mode 4.</summary>
    BeautyBill BuildBill(out BeautyPayment fee)
    {
        fee = GetFee(out uint price);
        if (Customize == null || ShopMode != 4 || FeePriceText == null || fee == null) return null;
        bool changed = Customize.HasChanges;   // FUN_140cd2a00
        if (!changed) price = 0;
        string row = Model.Tables.Common("s_bill_list_row");
        return new BeautyBill(Host.Player.Translate?.Invoke("$s_beauty_saved_hair_style") ?? "",
            ClientFormat.Format(row, Host.Player.Translate?.Invoke(changed ? "$s_beauty_change_style" : "$s_beauty_none") ?? ""),
            changed ? FeePriceText(fee, price) : Model.Tables.Common("s_beauty_fee_default"), price);
    }

    // ---- tooltips (vfunc_45 @0x140f04f80, :1064-1106) -------------------------------------------------------------------------

    /// <summary>GetLanguage: the field order of the save date (FUN_14083bab0). Host-set.</summary>
    public Func<int> Language = () => 0;

    /// <summary>
    /// vfunc_45 (@0x140f04f80), the movie's getUserData. "getTooltipFee": the bill rows under the fee, an empty object without them.
    /// "getTooltip"(idx, slot): by the slot's "index" the saved style's name, save date and price (common 0x275), or the advice to
    /// save one for a slot without a style; an empty object without a slot.
    /// </summary>
    public override object GetUserValue(string name, object[] args)
    {
        if (Host?.RT == null) return null;
        if (string.Equals(name, "getTooltipFee", StringComparison.OrdinalIgnoreCase))
            return BeautyShopDialogController.FeeTooltip(Host, BuildBill(out _));
        if (!string.Equals(name, "getTooltip", StringComparison.OrdinalIgnoreCase)) return null;
        if (args is not { Length: >= 2 } || Rt.IsNullish(args[1])) return Host.Obj();
        string text;
        if (SavedAt(Rt.ToInt32(Host.Get(args[1], "index"))) is not { } item) text = Model.Tables.Common("s_beauty_tooltip_recommand_save_style");
        else
        {
            var fee = GetFee(out _);
            if (fee == null || FeePriceText == null) return null;
            string date = HomeSaveSlotDialogController.DateText(Ms2.Net.MsTime.LocalTm(item.CreationTime), Language(), "/");
            text = ClientFormat.Format(Model.Tables.Common(0x275) ?? "", ItemName(item.Id),
                ClientFormat.Format(Model.Tables.Common(0x276) ?? "", date), FeePriceText(fee, FeeAmount));
        }
        var tip = AsTooltip.Text(text);
        tip?.SetTooltipAlign(5);
        return tip;
    }

    /// <summary>The bill dialog's answer (OnMessage @0x140f04e50 :1054): result 0 applies the selected style.</summary>
    public void OnBillAnswer(int result, bool _)
    {
        if (result == 0) ApplySelected();
    }

    /// <summary>FUN_140f08be0 (@0x140f08be0, :1713): the selected style, the cap preview off, the fee after the sale against the wallet (short:
    /// the "not enough" box, nothing sent); the slot is restored, mode 0x15 is sent with the item's uid and slot, and the page waits.</summary>
    public bool ApplySelected()
    {
        if (Customize == null) return false;
        int index = ListSelectedIndex();
        if (index == -1) return false;
        var item = SavedAt(index);
        if (item == null) return false;
        ForcePreview(false);
        var fee = GetFee(out uint nFee);
        if (fee == null || CanPay == null) return false;
        uint pay = Sales.DiscountedPrice(SaleEventId, nFee, PlayerLevel());
        if (!CanPay(fee, pay)) { NotEnoughFee?.Invoke(fee); return false; }
        Customize.RestoreSlot(SlotOfKind(ShopKind));
        Send(new BeautyApplyStyleRequest(item.Uid, (byte)item.Slot));
        Waiting = true;
        InputOff = true;
        return true;
    }

    /// <summary>onClickExtendSlot (:998): at the maximum a plain box; else the ask (ExpandSlotCount1Time, the price) whose answer
    /// 0 is SendBeautyMode19.</summary>
    public void ClickExtendSlot()
    {
        if (AtMaxSlots) { Plain("s_beauty_msg_error_style_slot_extend_max"); return; }
        var box = MessageBoxQueue.CreateWithCallback(
            ClientFormat.Format(Model.Tables.Common("s_beauty_msg_ask_save_style_extend"), ExpandSlotCount1Time, ExpandSlotPrice), 1, SendExtend);
        box.EnterAllowed = false;                         // FUN_141a024a0(0)
        ShowData(box);
    }

    /// <summary>SendBeautyMode19 @0x140f05640: answer 0 sends mode 0x13 and locks the input until the answer.</summary>
    bool SendExtend(int button, MessageBoxData _)
    {
        if (button == 0)
        {
            Send(new BeautyExtendStylesRequest());
            Waiting = true;
            InputOff = true;
        }
        return true;
    }

    /// <summary>onClickDeleteCharacterCreateItem (:1014): an empty slot a plain box; else the ask with the item's name whose
    /// answer 0 is SendBeautyMode18 with the index as the box's first argument.</summary>
    public void ClickDelete(int index)
    {
        var item = SavedAt(index);
        if (item == null) { Plain("s_beauty_msg_error_already_empty_slot"); return; }
        var box = MessageBoxQueue.CreateWithCallback(
            ClientFormat.Format(Model.Tables.Common("s_beauty_msg_ask_delete_style"), ItemName(item.Id)), 1, SendDelete);
        box.Append(index);
        ShowData(box);
    }

    /// <summary>SendBeautyMode18 @0x140f056e0: answer 0 sends mode 0x12 with the item's uid and the index byte (no item: nothing).</summary>
    bool SendDelete(int button, MessageBoxData data)
    {
        if (button == 0)
        {
            var item = SavedAt(data.ArgInt(0, 0));
            if (item == null) return true;
            Send(new BeautyDeleteStyleRequest(item.Uid, (byte)data.ArgInt(0, 0)));
            Waiting = true;
            InputOff = true;
        }
        return true;
    }
}
