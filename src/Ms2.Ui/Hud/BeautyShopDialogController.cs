using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The own-avatar side of the beauty shop (the client's Customize, m_1b8 of the dialog): the edit item of the shop's slot and its
/// preview. Step 3 of the beauty shop (the avatar rebuild) fills it; with none set the dialog does the paths the client does
/// without a Customize (GetFee's default payment, no list build, no buy).
/// </summary>
public interface IBeautyCustomize
{
    int EditItemId { get; }
    /// <summary>Customize::FUN_140cd2a00: anything of the slot was changed (a save is worth asking for).</summary>
    bool HasChanges { get; }
    /// <summary>Customize::FUN_140cd2c20 (customize.cpp:1948): <see cref="HasChanges"/>, except that an added edit item equal to a copy
    /// of the same id and slot (CloneItems::IsSameUid) is no change. The saved-styles dialog's close ask and buttons use it.</summary>
    bool HasStyleChanges { get; }
    bool IsEditItemAdded { get; }
    bool IsEditItemColorChanged { get; }
    /// <summary>Customize::HasSelectedChangeFlag2 (@0x140cd3000, customize.cpp:1995): the edit item's shape was changed
    /// (position, size or angle).</summary>
    bool IsEditItemAppearanceChanged => false;
    bool IsDragging { get; }
    void UpdateEditItems();
    /// <summary>Customize::CommitSlot; true when a change of the slot (or the skin colour) was sent.</summary>
    bool CommitSlot(int slot);
    void RestoreSlot(int slot);
    /// <summary>Customize::SelectSlot: the slot's worn item becomes the edit item (the item edit dialog selects slot 6 at its load).</summary>
    void SelectSlot(int slot) { }
    /// <summary>The item controller's set on the edit item (FUN_1418c79f0, FUN_1418c7830, SetPartSize): <paramref name="edit"/> changes
    /// the worn edit item's appearance floats and answers whether it set one. False without an edit item worn.</summary>
    bool ReshapeEditItem(Func<float[], bool> edit) => false;
    /// <summary>The window's close: a drag on the avatar ends and its mark goes.</summary>
    void StopDrag() { }
    /// <summary>The window a drag on the avatar tells of (Customize's IItemCustomizeEventListener).</summary>
    IItemDragListener DragListener { get => null; set { } }
}

/// <summary>
/// The beauty shop window, UIBeautyShopDialog (client/ms2/uibeautyshopdialog.cpp, UI id 0x4eee, type name "BeautyShopDialog",
/// movie uibeautyshopdialog, sub scene 0x620001f of UISceneGameBeautyShop). The state is the shop packet (inbound 0x31, mode 0:
/// <see cref="BeautyShopPacket"/>); this controller shows the fee and runs the dialog's paths: the fee row (UpdateFee), the fee by
/// shop page (GetFee), the bill rows (BuildBillRows), the buy (@0x1418c9f20), the close ask (RequestClose) and the packets' modes
/// 0, 8, 9, 0xb, 0xc, 0x10 and 0x11.
/// <para>The price text (GetFeePriceText @0x14134a220), the affordability (CanPayFee @0x14134a1d0: CanPayCurrency, then
/// HasEnoughCurrency) and the "not enough" box (FUN_14134a2e0) belong to the shop host, so <see cref="FeePriceText"/>,
/// <see cref="CanPay"/> and <see cref="NotEnough"/> are set by it and a path that needs one does nothing without it.
/// The per-frame state (vfunc_15) is <see cref="Tick"/>, and the camera dialog 0x4ef2 is <see cref="CameraEditDialogController"/>.
/// The drags of a part on the avatar (Customize::UpdateEditItems @0x140cd1bf0) are <see cref="ItemPartDrag"/>; this window follows
/// them as an <see cref="IItemDragListener"/> (:926-1023). The "[debug] shopId" suffix of the
/// title (uibeautyshopdialog.cpp:1661-1672) only shows while the client's debug mode is on, so it is not ported.</para>
/// </summary>
public sealed class BeautyShopDialogController : UiController, IItemDragListener
{
    public override string Movie => "uibeautyshopdialog";
    /// <summary>The CommonDepth layer of the movie: UIBeautyShopDialog's ctor sets m_2c to 0xc (uibeautyshopdialog.cpp:508).</summary>
    public override int LoadLayer => CommonDepth.Scene;
    protected override string EntityMethod => "initData";
    public override string TypeName => "BeautyShopDialog";
    /// <summary>UIBeautyShopDialog's ctor (@0x1418c3630, uibeautyshopdialog.cpp:504) has no SetTweenEnabled: m_c4 stays 0, so CloseDialog
    /// unloads at once (FUN_141924330, uidialog.cpp:393) and a following OpenDialog loads it again.</summary>
    protected override bool TweenEnabled => false;
    /// <summary>The ctor's SetFlag(0, 1) (uibeautyshopdialog.cpp:512): always on, so the field Esc's open-dialog test and
    /// CloseAllDialogs pass it by.</summary>
    public override bool AlwaysOn => true;
    /// <summary>vfunc_13 (uibeautyshopdialog.cpp:588): UIDialog's passes an always-on dialog, then Esc asks RequestClose unless
    /// the style select is open (m_2b5) and is taken either way.</summary>
    public override bool EscapeKey()
    {
        if (IsClosed) return false;
        if (!StyleSelectOpen) RequestClose();
        return true;
    }

    public const int UiId = 0x4eee, SubScene = 0x620001f, ExitSubScene = 0x620001d;
    /// <summary>Shop pages (m_290, the first byte of the mode 0 packet): 1 = items, 2 = special hair (a list of slots), 3 = colours, 4 = skin.</summary>
    public const int PageItems = 1, PageSpecial = 2, PageColors = 3, PageSkin = 4;
    /// <summary>Shop kinds (the shop data's category; GetShopKind): 1 hair, 2 makeup, 3, 4 skin, 5.</summary>
    public const int KindHair = 1, KindMakeup = 2;

    // ---- host-set parts -----------------------------------------------------------------------------------------------
    public IBeautyCustomize Customize;
    public BeautyShopSales Sales = new();
    public Func<int> PlayerLevel = () => 0;
    public Action<IOutPacket> Send = _ => { };
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    /// <summary>g_143ab2a90.HasItemWithTag: the bag holds an item with the tag (IsCouponSaleActive).</summary>
    public Func<int, bool> HasItemWithTag = _ => false;
    /// <summary>GetFeePriceText @0x14134a220: the price text of a payment and an amount (set by the host).</summary>
    public Func<BeautyPayment, long, string> FeePriceText;
    /// <summary>CanPayFee @0x14134a1d0 (unit_141347b10.cpp:614: CanPayCurrency, then HasEnoughCurrency), set by the host.</summary>
    public Func<BeautyPayment, long, bool> CanPay;
    /// <summary>FUN_14134a2e0 (@0x14134a2e0, unit_141347b10.cpp:630): ShowLackCurrency(kind, item, 0), the "not enough" box of a payment.</summary>
    public Action<BeautyPayment> NotEnough;
    /// <summary>FUN_14134a120(4, 0, 0) (result 0x14, uibeautyshopdialog.cpp:1598): ShowLackCurrency(shop kind 4, 0, 0), the lack notice of that currency.</summary>
    public Action Unavailable;
    /// <summary>OnClickSave's UIBillDialog (0x4e7b: FUN_140f0a350's dialog, SetData, OpenDialog; <see cref="BillDialogController"/>): the bill
    /// is handed over and its answer comes back through <see cref="OnBillAnswer"/>. Unset = the dialog does not exist, nothing opens.</summary>
    public Action<BillData> OpenBill;
    /// <summary>The bill dialog is open. It is modal (UIModalDialog vfunc_8 @0x141a55380, uimodaldialog.cpp:32, SetModalDialogId): while it
    /// is, the shop takes no movie callback. Unset = no bill is open.</summary>
    public Func<bool> BillIsOpen;
    /// <summary>Closes the open bill without an answer; the shop's close calls it, so the bill never outlives the shop.</summary>
    public Action CloseBill;
    /// <summary>The open bill's total is shown again (OnGameEventChanged @0x1418c9780: IsDialogOpen(0x4e7b), FUN_1418cda70).</summary>
    public Action<uint> UpdateBill;
    /// <summary>The notice of an item id of mode 9 (FUN_141811980(1, id): the item's name in the common string 0x996).</summary>
    public Func<int, string> ItemNoticeText;
    /// <summary>GetMaxSlotCount / FUN_140f01220 (mode 0x11's slot count): not recovered, set by the host.</summary>
    public int MaxSlotCount = int.MaxValue, ExtendBy;
    /// <summary>The name of an item id (the string table's item name, FUN_141811980(1, id)); falls back to <see cref="Model"/>'s tables when unset.</summary>
    Func<int, string> itemName;
    public Func<int, string> ItemName
    {
        get => itemName ?? (id => Model?.Tables?.ItemName(id) ?? "");
        set => itemName = value;
    }
    /// <summary>ShowSystemNotice(text, type, bLog) (@0x1412751f0): uibeautyshopdialog.cpp:1570 type 3 Info (log 1) for mode 0xc;
    /// :1543/:1575/:1582 type 1 Warning (log 1) for modes 9, 0x10, 0x11; :824 type 1 Warning (log 0) for cap preview 0x270.</summary>
    public event Action<string, int, bool> ShowNotice;
    /// <summary>Same notice without the chat-log flag (kept for listeners that only inspect text and type).</summary>
    public event Action<string, int> NoticeText;

    void EmitNotice(string text, int type, bool log = true)
    {
        ShowNotice?.Invoke(text, type, log);
        NoticeText?.Invoke(text, type);
    }
    /// <summary>FUN_14134a2e0-like exit: the page was left (FUN_1418c9cd0: the field camera and the sub scene 0x620001d).</summary>
    public event Action Left;
    public event Action Closed;

    // ---- state (the mode 0 packet) -------------------------------------------------------------------------------------
    public int Page;                                  // m_290
    public BeautyShopData Shop;                       // m_1d0
    public int SavedStyles, StyleCount;               // m_294, m_298
    public long Context;                              // m_2a0
    public readonly List<BeautyShopItem> Items = new();   // m_198
    public bool Loaded;                               // m_2a8
    /// <summary>m_2d8: a buy / preview answer is awaited.</summary>
    public bool Waiting;
    /// <summary>The shop root's input is off (FUN_1412761e0(m_30, 0) at uibeautyshopdialog.cpp:1860, after the send): the shop takes no
    /// callback and the host blocks its view until the answer turns it on (FUN_1418ca380 :1885, on a result other than 0) or an item event does (<see cref="OnItemEvent"/>).
    /// The host feeds vfunc_21, vfunc_24 and vfunc_25 (the own skin colour, inbound 0x30; KMS2 only, STILL-OPEN: the GMS2 number).</summary>
    public bool InputOff;
    /// <summary>m_2b8: the item worn in the shop's slot, kept before the mode-7 send (uibeautyshopdialog.cpp:1849, FUN_141655e10
    /// of FUN_140f01070(kind)), as a copy with its colours and lengths; null = none. <see cref="WornItem"/> reads it; unchanged when
    /// that answers null.</summary>
    public Ms2.Net.Packets.EquipItem OldItem;
    /// <summary>m_2c8: a copy of the item the server put on (the item event listener vfunc_21 @0x1418c57b0, kept on the special page
    /// only); null = none.</summary>
    public Ms2.Net.Packets.EquipItem NewItem;
    /// <summary>The ids of the kept items; 0 = none.</summary>
    public int OldItemId => OldItem?.Id ?? 0;
    public int NewItemId => NewItem?.Id ?? 0;
    /// <summary>FUN_141655e10(FUN_140f01070(kind)): the item worn in a slot; null = no local player, m_2b8 stays.</summary>
    public Func<int, Ms2.Net.Packets.EquipItem> WornItem;
    /// <summary>WriteItemInfo (@0x140f324f0) of an item id: the movie members of its row (icon, flags), from the item data. Host-set;
    /// unset = the item data is not reachable and the style select dialog does not open.</summary>
    public Func<int, IReadOnlyList<(string Name, object Value)>> ItemInfo;
    /// <summary>FUN_14053f870: the item data of an id exists (the return coupon's line needs it). Host-set; unset = no item data.</summary>
    public Func<int, bool> HasItemData = _ => false;
    /// <summary>The preview equip of a listed item's id. Host-set; unset = nothing is equipped.</summary>
    public Action<int> EquipPreview;
    /// <summary>Customize::EquipItem (@0x140cd1c90) of a kept item, as it is. Host-set; unset = nothing is equipped.</summary>
    public Action<Ms2.Net.Packets.EquipItem> EquipKept;
    /// <summary>CEquipment::FUN_1411e0c30 (equipment.cpp:653, "HasItem"): an item of the id is among the player's shown items. Host-set; unset =
    /// no local player (FUN_1418caf20 returns 0 at once).</summary>
    public Func<int, bool> IsItemShown;
    /// <summary>EditItems::SelectId (@0x140ccb680) of the Customize. Host-set.</summary>
    public Action<int> SelectId;
    /// <summary>Customize::ApplyPalette(palette, colorSN, 0) / Customize::SetColors(value, slot, 0) (@0x1418c7750, @0x1418c77c0). Host-set.</summary>
    public Action<uint, uint> ApplyPalette;
    public Action<int, int> SetColors;
    /// <summary>ApplyPreviewMode (@0x1418c7d90): FUN_1418cae60 shows the cap slot 6 (Customize::ShowSlot), FUN_1418caec0 hides it. Host-set.</summary>
    public Action<bool> ApplyCapPreview;
    /// <summary>PlayHairApplyEffect (@0x140f01350), run by FUN_1418ca400 in every item event with a Customize: the own PC enters the
    /// wait-select state if it is not in it, takes the hair sub-state and the hair apply effect is inserted on it. Host-set.</summary>
    public Action PlayHairApplyEffect;
    /// <summary>The gem equip's cap slot 0 is hidden (FUN_1418cbc70 :2171, m_2b0). Host-set; read by <see cref="BuildPage"/>.</summary>
    public Func<bool> CapSlotHidden;
    /// <summary>The achieve check of FUN_140f02790 (@0x140f02790): CAchieveManager::IsBeforeStartGrade(achieve, grade) == 0, the grade is not
    /// reached. Host-set; unset = nothing locked (STILL-OPEN: the achieve manager is not reachable from here).</summary>
    public Func<int, int, bool> AchieveLocked;
    /// <summary>Full FUN_140f02790 (@0x140f02790, uibeautyshopstyledialog.cpp:694-706) check: (Found, Locked). When an item's achieve
    /// is missing (Found == false), FUN_140f02860 returns false and FUN_1418c6870 hides the row from the shop list. Unset falls back
    /// to <see cref="AchieveLocked"/> with Found = true.</summary>
    public Func<int, int, (bool Found, bool Locked)> AchieveRowLock;
    /// <summary>CFeatureManager::IsFeatureEnabled for 0xb6 (detail colour) and 0xb7 (colour scroll, FUN_140f01540). Host-set.</summary>
    public Func<int, bool> IsFeatureEnabled;
    /// <summary>ShowItem's FUN_140f32290 (@0x140f32290, uibeautyshopdialog.cpp:1254) payload: (itemId, modeFlags, colorFlags) ->
    /// dictionary for buildCurrentItem. Host-set; unset = ShowItem skips buildCurrentItem.</summary>
    public Func<int, int, int, IDictionary<string, object>> CurrentItemData;
    /// <summary>vfunc_86's FUN_140f327a0 (@0x1418c5ec0, uibeautyshopdialog.cpp:1066-1071) skin colour payload: (itemId) ->
    /// { skincolor, skinSelectedIndex } for buildCurrentItem. Host-set.</summary>
    public Func<int, IDictionary<string, object>> SkinColorData;
    /// <summary>The item of the skin colours (<see cref="WornEquipment.SkinColorItem"/>). Unset = the avatar colour item.</summary>
    public Func<int> SkinColorItem;
    /// <summary>UIBeautyShopDialog::SetPalette (uibeautyshopdialog.cpp:1784): the id of the npc whose talk opened the shop, 0 for a
    /// shop opened any other way. A dialog is one open here, so the reset on closing (vfunc_67 @0x1418c3b50, :535-550) is a new one.</summary>
    public int NpcPalette;

    /// <summary>UIBeautyShopDialog::GetPaletteId (@0x1418cbdc0, uibeautyshopdialog.cpp:2193-2205): the npc's palette when the colour
    /// table has one of that id, else 0 (the item's own palette is used).</summary>
    public int ShopPalette => NpcPalette > 0 && Model?.Tables is { } t && t.ColorPalettes.Rows(NpcPalette).Count > 0 ? NpcPalette : 0;
    /// <summary>IsPaletteColorLocked (@0x140f02a80): the palette's colour of the serial number is locked. Host-set; unset = not locked.</summary>
    public Func<int, int, bool> IsPaletteColorLocked;
    /// <summary>m_2b0: the player's cap slot is hidden (read by the cap-preview notice).</summary>
    bool capHidden;
    /// <summary>m_2e0 / m_2e4 (uibeautyshopdialog.cpp:1094-1095): worn item id and its index in <see cref="Items"/> (-1 if not sold).</summary>
    int wornRowId, wornRowIndex = -1;
    /// <summary>Snapshot of the item ids passed to buildItems by <see cref="BuildItems"/>, for verification.</summary>
    public readonly List<int> BuiltItemIds = new();
    /// <summary>m_288: the palette id and colour serial number of the last OnChangeColor (0, 0 after a detail colour).</summary>
    public (uint Palette, uint Color) PickedColor;

    /// <summary>OpenStyleSelectDialog (@0x1418cb000, uibeautyshopdialog.cpp:2013) of the kept old and new item ids: only on the special
    /// page with the movie attached. The old row carries the "current hair" text, plus the return coupon line when the shop has a
    /// return coupon (the row's itemname is only set then, :2043); the new row the "new hair" text. m_2b5 = 1.</summary>
    public void OpenStyleSelectDialog(int curId, int newId)
    {
        if (Host?.Entity == null || curId == 0 || newId == 0 || Page != PageSpecial || ItemInfo == null) return;
        var (cur, nw) = StyleSelectRows(curId, newId);
        Host.Invoke(Host.Entity, "openStyleSelectDialog", Host.Obj(("item0", Host.Obj(cur.ToArray())), ("item1", Host.Obj(nw.ToArray()))));
        StyleSelectOpen = true;
    }

    /// <summary>The two rows OpenStyleSelectDialog hands the movie (:2019-2054). The return coupon line is the coupon's icon
    /// (FUN_1418fe870(2, &amp;vspace, id): "export_common_icon_item_{id}", vspace -6) in an img tag, then the coupon format; it is added only
    /// when the coupon has item data and the text is not empty, and the old row's itemname is set only when the shop has a return coupon.</summary>
    public (List<(string Name, object Value)> Cur, List<(string Name, object Value)> New) StyleSelectRows(int curId, int newId)
    {
        string Name(int id) => ItemName(id);
        static void Set(List<(string Name, object Value)> row, string name, object value)   // SetWStringMember: a member set twice keeps the last
        {
            int i = row.FindIndex(m => m.Name == name);
            if (i >= 0) row[i] = (name, value); else row.Add((name, value));
        }
        var cur = new List<(string Name, object Value)>(ItemInfo(curId));
        string strCur = ClientFormat.Format(Model?.Tables.Common("s_beauty_fmt_style_select_cur_hair"), Name(curId));
        int coupon = Shop?.ReturnCouponId ?? 0;
        if (coupon > 0)
        {
            if (HasItemData(coupon))
            {
                string img = ClientFormat.Format("<img src='{0}' vspace='{1}'>", "export_common_icon_item_" + coupon, "-6");
                string line = ClientFormat.Format(Model?.Tables.Common("s_beauty_fmt_return_coupon"), img, Name(coupon), "1");
                if (!string.IsNullOrEmpty(line)) strCur += "\n" + line;
            }
            Set(cur, "itemname", strCur);
        }
        var nw = new List<(string Name, object Value)>(ItemInfo(newId));
        Set(nw, "itemname", ClientFormat.Format(Model?.Tables.Common("s_beauty_fmt_style_select_new_hair"), Name(newId)));
        return (cur, nw);
    }

    /// <summary>SendBeautyMode12 (uibeautyshopdialog.cpp:1472): slot -1 asks (0x272) and leaves on the first button; else the worn slot
    /// is restored and, on the special page, the slot is sent (mode 0xc). STILL-OPEN: slot 1's FUN_1418cb6a0 does nothing in the client.</summary>
    void SendBeautyMode12(int slot)
    {
        if (Host?.Entity == null) return;
        if (slot == -1)
        {
            ShowData(MessageBoxQueue.CreateWithCallback(Model.Tables.Common(0x272), 0, (button, _) => { if (button == 0) Leave(); return true; }));
            return;
        }
        Customize?.RestoreSlot(WornSlot());
        if (Page == PageSpecial) Send(new BeautySlotRequest((byte)slot));
    }

    /// <summary>FUN_1418c7fe0: the preview equip of the kept old (0) or new (other) item; -1 does nothing.</summary>
    void ChangeSelectedIndex(int index)
    {
        if (Host?.Entity == null || index == -1) return;
        // a copy goes on: what the avatar wears may be written to, the kept item stays as it was
        if ((index == 0 ? OldItem : NewItem) is { } item) EquipKept?.Invoke(item.Clone());
    }

    /// <summary>The Customize's commit sends (SendColors, SendAdded, SendModified, SendRemoved) behind CommitSlot on the items,
    /// colour and skin pages are enabled (wired by <see cref="WireCommit"/> or the host).</summary>
    public bool CommitSendsPorted;
    /// <summary>The answer of the special hair buy (mode 0xb: m_2b8 kept before the send, OpenStyleSelectDialog @0x1418cb000)
    /// is enabled (wired by <see cref="WireCommit"/> or the host).</summary>
    public bool StyleSelectPorted;
    /// <summary>IItemCustomizeEventListener::GetShopId (m_08, uibeautyshopstyledialog.h:34,53): 0 for UIBeautyShopDialog.</summary>
    public byte ListenerShopId;
    /// <summary>IItemCustomizeEventListener::UseFreeTry (m_10 set from UIBillDialog at uibeautyshopdialog.cpp:658, :59).</summary>
    public byte UseFreeTry => (byte)(couponChecked ? 1 : 0);

    /// <summary>Wires <paramref name="cust"/>'s SendColors/SendAdded/SendModified/SendRemoved callbacks to this dialog's
    /// <see cref="Send"/> and enables both <see cref="CommitSendsPorted"/> and <see cref="StyleSelectPorted"/>.</summary>
    public void WireCommit(BeautyCustomize cust)
    {
        if (cust == null) return;
        cust.WireCommit(p => Send(p), () => ListenerShopId, () => UseFreeTry, () => Context);
        CommitSendsPorted = true;
        StyleSelectPorted = true;
    }
    /// <summary>m_2b5: the style select dialog is open.</summary>
    public bool StyleSelectOpen;
    /// <summary>m_2ac: "preview with cap".</summary>
    public bool PreviewWithCap;
    /// <summary>vfunc_55: the dialog is closed (every packet mode but 0 and 9 is dropped).</summary>
    public bool Closing;
    /// <summary>The initData page was built.</summary>
    public bool PageBuilt;

    public int SaleEventId => Shop?.ShopId ?? 0;
    public int ShopKind => Shop?.Category ?? 0;

    /// <summary>The camera edit dialog 0x4ef2 (m_1c8, found at OnLoadInit @0x1418c3f40, uibeautyshopdialog.cpp:571):
    /// SetEnableFlagIfHidden(!Customize::IsDragging) every frame.</summary>
    public Action<bool> CameraEnable;

    /// <summary>vfunc_15 (@0x1418c41d0, :602-614): with the Customize and the dialog shown, Customize::UpdateEditItems and
    /// the camera dialog enabled while no edit item drag is on. STILL-OPEN: the own player's state 0xe (vfunc_59(0xe), :612-613)
    /// is not set per frame (the beauty shop's player states sit with the sub scene's, <see cref="BeautyShopScene"/>).</summary>
    public void Tick()
    {
        if (Customize == null || Closing) return;
        Customize.UpdateEditItems();
        CameraEnable?.Invoke(!Customize.IsDragging);
    }

    // ---- load / close ------------------------------------------------------------------------------------------------

    /// <summary>OnLoadComplete: m_2a8 = 1, and the page is built when the shop list already arrived.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Loaded = true;
        Closing = false;
        if (Shop != null) BuildPage();
    }

    public override void Close()
    {
        if (Closing) return;
        Closing = true;
        Customize?.StopDrag();
        ApplyCapPreview?.Invoke(true);   // vfunc_67 -> FUN_1418cae60 (uibeautyshopdialog.cpp:533): restore cap slot 6
        PreviewWithCap = false;
        Loaded = false; PageBuilt = false; Waiting = false; InputOff = false; StyleSelectOpen = false;
        wornRowId = 0; wornRowIndex = -1; picked = null;
        Items.Clear();
        BuiltItemIds.Clear();
        CloseBill?.Invoke();
        base.Close();
        Closed?.Invoke();
    }

    // ---- packet 0x31 -------------------------------------------------------------------------------------------------

    /// <summary>OnBeautyShopPacket (@0x1418c80b0): modes 0 and 9 act first; the others act only while the dialog is open and reset m_2d8.</summary>
    public void OnPacket(BeautyShopPacket p)
    {
        if (p.Mode == 0)
        {
            Items.Clear();
            Page = p.Kind;
            Shop = p.Shop;
            SavedStyles = p.SlotCount;
            StyleCount = p.SavedStyles;
            Context = p.Context;
            Items.AddRange(p.Items);
            if (Loaded) BuildPage();
        }
        else if (p.Mode == 9 && p.ShowsItemNotice)
        {
            var text = ItemNoticeText?.Invoke(p.ItemId);
            if (text != null) EmitNotice(text, SystemTextController.Warning, true);
        }
        // the gated modes read the string tables and show boxes: they act only once the movie is attached
        if (Closing || Host == null) return;
        Waiting = false;
        switch (p.Mode)
        {
            case 0xb:
                // :1541-1548: the two ids of the packet must be the kept ones (m_2b8, m_2c8), as the items are not null
                if (OldItemId != 0 && OldItemId == p.OldItemId && NewItemId != 0 && NewItemId == p.NewItemId)
                    OpenStyleSelectDialog(OldItemId, NewItemId);
                break;
            case 0xc:
                // uibeautyshopdialog.cpp:1570: ShowSystemNotice(strMsg, 3, 1)
                EmitNotice(CouponNotice(p.CouponId, p.Mailed), SystemTextController.Info, true);
                break;
            case 0x10:
                StyleCount++;
                EmitNotice(Model?.Tables.Common("s_beauty_msg_complete_save_hair_style"), SystemTextController.Warning, true);
                break;
            case 0x11:
                StyleCount++;
                SavedStyles = Math.Min(MaxSlotCount, SavedStyles + ExtendBy);
                EmitNotice(Model?.Tables.Common("s_beauty_msg_complete_save_hair_style"), SystemTextController.Warning, true);
                break;
            case 8:
                OnBuyResult(p.Result);
                break;
        }
    }


    string CouponNotice(int coupon, bool mailed)
    {
        if (coupon == 0) return Model?.Tables.Common("s_beauty_msg_complete_apply_special_hair");
        string key = mailed ? "s_beauty_msg_complete_apply_return_coupon_to_mail" : "s_beauty_msg_complete_apply_return_coupon";
        return ClientFormat.Format(Model?.Tables.Common(key), ItemName(coupon));
    }

    /// <summary>Mode 8: the buy result. Not enough: the payment's box; colour error, slot max: a box; 0x14: the lack notice of shop kind 4 (<see cref="Unavailable"/>), 0x12: nothing here;
    /// 7: common string 0x273 whose ok leaves the page; any other: common string 0x272 with the result. A result other than 0
    /// unlocks the page (m_2d8 = 0, UI input back on). The global codes are read by <see cref="BeautyResult.FromGms2"/>; the box
    /// shows the code as it was sent.</summary>
    void OnBuyResult(int result)
    {
        var fee = GetFee(out _);
        switch (IsGms2 ? BeautyResult.FromGms2(result) : result)
        {
            case BeautyResult.NotEnough: NotEnough?.Invoke(fee); break;
            case BeautyResult.ColorError: ShowData(MessageBoxQueue.CreateWithCallback(Model.Tables.Common("s_beauty_msg_error_color"), 0, (_, _) => true)); break;
            case BeautyResult.SlotMax: ShowData(MessageBoxQueue.CreateWithCallback(Model.Tables.Common("s_beauty_msg_error_style_slot_max"), 0, (_, _) => true)); break;
            case BeautyResult.Unavailable: Unavailable?.Invoke(); break;   // FUN_14134a120(4, 0, 0)
            case BeautyResult.Silent: break;
            case BeautyResult.MessageBoxOk:
                ShowData(MessageBoxQueue.CreateWithCallback(Model.Tables.Common(0x273), 0, LeaveOnOk));
                break;
            default:
                ShowData(MessageBoxQueue.CreateWithCallback(ClientFormat.Format(Model.Tables.Common(0x272), result), 0, LeaveOnOk));
                break;
        }
        if (result != 0) { Waiting = false; InputOff = false; }   // FUN_1418ca380 (:1885): input back on
    }

    bool LeaveOnOk(int button, MessageBoxData _)
    {
        if (button == 0) Leave();
        return true;
    }

    // ---- fee ---------------------------------------------------------------------------------------------------------

    /// <summary>GetFee (@0x1418c74e0): the payment of the page and its amount. Without a Customize, or for a page that charges
    /// nothing, the shop's own payment and 0.</summary>
    public BeautyPayment GetFee(out uint price)
    {
        price = 0;
        if (Shop == null) return null;
        var c = Customize;
        if (c == null) return Shop.Payment;
        BeautyPayment fee = null;
        switch (Page)
        {
            case PageItems:
                if (c.IsEditItemAdded) fee = RowOf(c.EditItemId)?.Payment ?? Shop.Payment;
                else if (c.IsEditItemColorChanged) fee = Shop.RecolorPayment;
                break;
            case PageColors:
                if (c.IsEditItemColorChanged) fee = Shop.RecolorPayment;
                break;
            case PageSpecial:
                fee = Shop.Payment;
                break;
        }
        if (fee != null) price = (uint)fee.Amount;
        return fee ?? Shop.Payment;
    }

    /// <summary>The row the page picked for an item (m_198 by item id; the client keeps the row of the last OnChangeItem, m_278).</summary>
    BeautyShopItem RowOf(int itemId) => picked is { } r && r.ItemId == itemId ? r : Items.FirstOrDefault(i => i.ItemId == itemId);
    BeautyShopItem picked;

    /// <summary>UpdateFee (@0x1418c6d40): the page's fee row: "setFee"(text, text, sale, discounted).</summary>
    public void UpdateFee(BeautyPayment fee, uint price)
    {
        if (Host?.Entity == null) return;
        int level = PlayerLevel();
        bool sale = Sales.SaleIndex(SaleEventId, level) == 0;
        if (fee == null)
        {
            string d = Model.Tables.Common("s_beauty_fee_default");
            Host.Invoke(Host.Entity, "setFee", d, d, sale, false);
            return;
        }
        if (FeePriceText == null) return;   // GetFeePriceText is not recovered: nothing is shown rather than a guessed text
        uint cut = Sales.DiscountedPrice(SaleEventId, price, level);
        if (cut != price) Host.Invoke(Host.Entity, "setFee", Thousands(price), FeePriceText(fee, cut), sale, true);
        else Host.Invoke(Host.Entity, "setFee", FeePriceText(fee, price), cut.ToString(System.Globalization.CultureInfo.InvariantCulture), sale, false);
    }

    // ---- page ---------------------------------------------------------------------------------------------------------

    /// <summary>SetGuideInfo (@0x1418cb750, uibeautyshopdialog.cpp:2081-2108): the hair shop (kind 1) names the "hair" guide and the
    /// makeup shop (kind 2) the "makeUp" one, each with its Client::Constants movie path; the other kinds add nothing, so the
    /// movie leaves its guide panel hidden. The client's mode test (<c>m_290 == 1 || 2</c>) is always true (the exe tests a bare 2).</summary>
    IEnumerable<(string, object)> GuideInfo()
    {
        var t = Model?.Tables;
        if (ShopKind == KindHair) return new (string, object)[] { ("guideCategory", "hair"), ("guideMoviePath", t?.HairGuideMoviePath ?? "") };
        if (ShopKind == KindMakeup) return new (string, object)[] { ("guideCategory", "makeUp"), ("guideMoviePath", t?.MakeUpGuideMoviePath ?? "") };
        return System.Array.Empty<(string, object)>();
    }

    /// <summary>@0x1418c8ee0 (uibeautyshopdialog.cpp:1622-1675): initializes the movie (initData: type, category, isEquipCap, isPcBang,
    /// useDetailColor, FUN_140f01540 colorScrollVisible/fixRow), hides cap on hair shop (:1652), selects the worn slot (:1654), refreshes
    /// buttons (:1657), shows the current item's colours (ShowItem :1658) and populates the item list / skin palette (vfunc_84 :1659).
    /// STILL-OPEN: the debug shopId title suffix.</summary>
    void BuildPage()
    {
        if (SaleEventId == 0 || Host?.Entity == null) return;
        UpdateFee(null, 0);
        bool sale = Sales.SaleIndex(SaleEventId, PlayerLevel()) == 0;
        if (ShopKind == KindHair) capHidden = CapSlotHidden?.Invoke() ?? false;   // FUN_1418cbc70 :2171
        bool useDetailColor = false;
        var initMembers = new List<(string, object)>
        {
            ("type", Page), ("category", ShopKind), ("isEquipCap", ShopKind == KindHair && (IsEquipCap?.Invoke() ?? false)), ("isPcBang", sale),
        };
        if (ShopKind != 4)
        {
            useDetailColor = IsFeatureEnabled?.Invoke(0xb6) == true;   // :1644
            // FUN_140f01540 (@0x140f01540, uibeautyshopstyledialog.cpp:512-522)
            bool scrollVisible = IsFeatureEnabled?.Invoke(0xb7) == true;
            initMembers.Add(("colorScrollVisible", scrollVisible));
            if (scrollVisible) initMembers.Add(("fixRow", useDetailColor ? 4 : 5));
        }
        initMembers.Add(("useDetailColor", useDetailColor));
        initMembers.AddRange(GuideInfo());   // SetGuideInfo (:1648)
        Host.Invoke(Host.Entity, "initData", Host.Obj(initMembers.ToArray()));
        if (ShopKind == KindHair) ApplyCapPreview?.Invoke(false);   // FUN_1418caec0 (:1652-1653)
        Customize?.SelectSlot(WornSlot());   // uibeautyshopdialog.cpp:1654
        PageBuilt = true;
        RefreshButtons();   // FUN_1418c7ab0 (:1657)
        if (Customize != null)
        {
            ShowItem(Customize.EditItemId);   // :1658
            BuildList();                      // vfunc_84 (:1659)
        }
    }

    /// <summary>FUN_1418cbd30 (@0x1418cbd30, uibeautyshopdialog.cpp:2181-2189): whether colour selection is allowed for
    /// <paramref name="itemId"/> (false when Shop.WornItemCheck is set, the worn item is not in the shop list, and itemId is it).</summary>
    bool CanColorItem(int itemId)
    {
        if (Host?.Entity == null) return false;
        if (Shop is { WornItemCheck: true } && wornRowIndex == -1) return wornRowId != itemId;
        return true;
    }

    /// <summary>ShowItem (@0x1418c7180, uibeautyshopdialog.cpp:1247-1263): builds the item's colour/option payload via
    /// FUN_140f32290 and invokes buildCurrentItem on the movie.</summary>
    public void ShowItem(int itemId)
    {
        if (Host?.Entity == null || itemId == 0 || CurrentItemData == null) return;
        int mode = CanColorItem(itemId) ? 3 : 2;
        var payload = CurrentItemData(itemId, mode, 0xf);
        if (payload == null) return;
        Host.Invoke(Host.Entity, "buildCurrentItem", payload);
    }

    /// <summary>vfunc_84 (@0x1418c5dc0) / vfunc_85 (@0x1418c5e40, uibeautyshopdialog.cpp:1026-1050): populates the skin colour
    /// page (vfunc_86, Page == PageColors) or the style item grid (vfunc_87, all other pages).</summary>
    public void BuildList()
    {
        if (Host?.Entity == null || Customize == null || Page == 0) return;
        if (Page == PageColors) BuildSkinColor();
        else BuildItems();
    }

    /// <summary>vfunc_86 (@0x1418c5ec0, uibeautyshopdialog.cpp:1054-1079): populates buildCurrentItem({ skincolor, skinSelectedIndex })
    /// for the skin shop (ShopKind == 4), or shows error box 0x272(-1) for any other kind on PageColors.</summary>
    void BuildSkinColor()
    {
        if (ShopKind != 4)
        {
            ShowData(MessageBoxQueue.CreateWithCallback(ClientFormat.Format(Model.Tables.Common(0x272), -1), 0, LeaveOnOk));
            return;
        }
        int id = SkinColorItem?.Invoke() ?? WornEquipment.AvatarColorItemId;   // 0x9a1d21
        if (SkinColorData == null) return;
        var payload = SkinColorData(id);
        if (payload == null) return;
        PreviewUnlessWorn(id);   // FUN_1418caf20 (:1067)
        Host.Invoke(Host.Entity, "buildCurrentItem", payload);
    }

    /// <summary>vfunc_87 (@0x1418c6250, uibeautyshopdialog.cpp:1084-1117): builds the style grid (worn item first on PageItems via
    /// FUN_1418c6580, then each shop row via FUN_1418c6870 skipping the worn id) and invokes buildItems(items, select).</summary>
    void BuildItems()
    {
        BuiltItemIds.Clear();
        int wornId = 0, wornIdx = -1;
        var rows = new List<object>(Items.Count + 1);
        if (Page == PageItems) AddWornRow(rows, out wornId, out wornIdx);   // FUN_1418c6580 (:1092-1093)
        wornRowId = wornId;
        wornRowIndex = wornIdx;
        for (int i = 0; i < Items.Count; i++)
        {
            var row = Items[i];
            if (row == null || wornRowId == row.ItemId) continue;
            if (BuildItemRow(row, my: false) is { } obj)
            {
                Host.Set(obj, "idx", i);
                rows.Add(obj);
                BuiltItemIds.Add(row.ItemId);
            }
        }
        int select = Page == PageSpecial ? -1 : 0;   // :1115
        Host.Invoke(Host.Entity, "buildItems", new AsArray(Host.RT, rows), select);
    }

    /// <summary>FUN_1418c6580 (@0x1418c6580, uibeautyshopdialog.cpp:1122-1151): prepends the worn item's row (my = true) using
    /// its matching shop row if sold, else a blank CreatePriceRow (@0x1418cbeb0) with idx = -1.</summary>
    void AddWornRow(List<object> outRows, out int wornId, out int wornIdx)
    {
        wornId = 0;
        wornIdx = -1;
        if (Customize == null) return;
        wornId = Customize.EditItemId;
        BeautyShopItem found = null;
        for (int i = 0; i < Items.Count; i++)
        {
            if (Items[i] != null && Items[i].ItemId == wornId) { found = Items[i]; wornIdx = i; break; }
        }
        found ??= new BeautyShopItem(wornId, 0, 0, 0, 0, null);   // CreatePriceRow (@0x1418cbeb0)
        if (BuildItemRow(found, my: true) is { } obj)
        {
            Host.Set(obj, "idx", wornIdx);
            outRows.Add(obj);
            BuiltItemIds.Add(wornId);
        }
    }

    /// <summary>FUN_1418c6870 (@0x1418c6870, uibeautyshopdialog.cpp:1155-1177): fills one shop row with WriteItemInfo, my, merat,
    /// saleTag (when !my) and saleLock (FUN_140f02860). Returns null when the item has no data or its required achieve is absent.</summary>
    object BuildItemRow(BeautyShopItem row, bool my)
    {
        if (row == null || row.ItemId == 0) return null;
        var info = ItemInfo != null ? ItemInfo(row.ItemId) : ItemColoringPayload.BuildBeautyItemInfo(Model?.Tables, row.ItemId);
        if (info == null) return null;
        if (!TryCheckRowLock(row, PlayerLevel(), out bool locked)) return null;
        var members = new List<(string, object)>(info.Count + 4);
        members.AddRange(info);
        members.Add(("my", my));
        uint merat = row.Payment is { Amount: > 0 } p ? (uint)p.Amount : 0u;
        members.Add(("merat", merat));
        if (!my) members.Add(("saleTag", row.SaleTag));
        members.Add(("saleLock", locked));
        return Host.Obj(members.ToArray());
    }

    /// <summary>FUN_1418cbc70: the hair shop and the avatar wears a cap (the equip set is the host's).</summary>
    public Func<bool> IsEquipCap;

    /// <summary>@0x1418c7ab0: the save / reset buttons and the fee row of the page.</summary>
    public void RefreshButtons()
    {
        if (Customize == null) return;
        var (save, reset) = ButtonStates();
        if (Host?.Entity != null)
        {
            if (Host.Child("m_save") is { } s) Host.Set(s, "enabled", save);
            if (Host.Child("m_reset") is { } r) Host.Set(r, "enabled", reset);
        }
        var fee = GetFee(out uint price);
        if (save || price > 0) UpdateFee(fee, price); else UpdateFee(null, 0);
    }

    /// <summary>The save and reset buttons of FUN_1418c7ab0 (:1401-1430): both are on when the edit item or the skin colour was changed
    /// (Customize::FUN_140cd2a00) and always on the special page; a locked pick turns the save off and the reset on.</summary>
    (bool Save, bool Reset) ButtonStates()
    {
        if (Customize is not { } c) return (false, false);
        if (Page == PageSpecial) return (true, true);
        // :1417-1429: the picked row (m_278) is locked by the player's level or its achieve, or the picked colour is locked
        if (picked != null && (RowLocked(picked, PlayerLevel())
            || (PickedColor.Palette > 0 && IsPaletteColorLocked?.Invoke((int)PickedColor.Palette, (int)PickedColor.Color) == true))) return (false, true);
        bool changed = c.HasChanges;
        return (changed, changed);
    }

    /// <summary>FUN_140f02860 (@0x140f02860, uibeautyshopstyledialog.cpp:709-725): checks level and achieve requirements;
    /// returns false when AchieveId &gt; 0 and the achieve is missing from CAchieveManager (row hidden).</summary>
    bool TryCheckRowLock(BeautyShopItem row, int level, out bool locked)
    {
        locked = false;
        if (row == null) return false;
        bool low = row.RequireLevel > 0 && row.RequireLevel > level;
        bool achieve = false;
        if (row.AchieveId > 0)
        {
            if (AchieveRowLock != null)
            {
                var (found, isLocked) = AchieveRowLock(row.AchieveId, row.AchieveGrade);
                if (!found) return false;
                achieve = isLocked;
            }
            else if (AchieveLocked != null)
            {
                achieve = AchieveLocked(row.AchieveId, row.AchieveGrade);
            }
        }
        locked = low || achieve;
        return true;
    }

    /// <summary>FUN_140f02b10 (@0x140f02b10, uibeautyshopstyledialog.cpp:757): whether the row is locked by level or achieve.</summary>
    bool RowLocked(BeautyShopItem row, int level)
    {
        TryCheckRowLock(row, level, out bool locked);
        return locked;
    }

    /// <summary>NotifyGameEventChanged "SaleBeautyShop" (@0x1418c9780): the sale price is shown again.</summary>
    public void OnSaleEvent()
    {
        var fee = GetFee(out uint price);
        UpdateFee(fee, price);
        if (Host?.Entity != null && Host.Child("m_pcBang") is { } pc)
            Host.Set(pc, "visible", Sales.SaleIndex(SaleEventId, PlayerLevel()) == 0);
        UpdateBill?.Invoke(price);
    }

    // ---- close / leave --------------------------------------------------------------------------------------------------

    /// <summary>FUN_1418c9cd0: the worn slot is restored and the page is left.</summary>
    public void Leave()
    {
        Customize?.RestoreSlot(WornSlot());
        Left?.Invoke();
    }

    /// <summary>FUN_140f01070 of the shop kind: the equip slot the shop edits (1 -> 1, 2 -> 3, 3 -> 2, else 0; recovered at
    /// uibeautyshopstyledialog.cpp:381, <see cref="BeautyStyleDialogController.SlotOfKind"/>).</summary>
    public Func<int, int> SlotOfKind = BeautyStyleDialogController.SlotOfKind;
    int WornSlot() => SlotOfKind(ShopKind);

    /// <summary>RequestClose (@0x1418c9d80): leave at once for the special page or with nothing changed; else ask (common string 0x271).</summary>
    public void RequestClose()
    {
        if (Page == PageSpecial || Customize == null || !Customize.HasChanges) { Leave(); return; }
        ShowData(MessageBoxQueue.CreateWithCallback(Model.Tables.Common(0x271), 1, (button, _) => { if (button == 0) Leave(); return true; }));
    }

    // ---- bill -----------------------------------------------------------------------------------------------------------

    /// <summary>BuildBillRows (@0x1418ca510): the bill's category and rows, and the total price. Null without a Customize or a page.</summary>
    public BeautyBill BuildBill()
    {
        var c = Customize;
        if (c == null || Page == 0 || FeePriceText == null) return null;
        var fee = GetFee(out uint price);
        string row = Model.Tables.Common("s_bill_list_row");
        string detail, cost, category;
        if (Page == PageSpecial)
        {
            category = Host.Player.Translate?.Invoke("$s_beauty_special_hair") ?? "";
            detail = ClientFormat.Format(row, Host.Player.Translate?.Invoke("$s_beauty_change_style") ?? "");
            cost = FeePriceText(fee, price);
        }
        else
        {
            category = ItemName(c.EditItemId);
            if (c.IsEditItemAdded)
            {
                detail = ClientFormat.Format(row, Host.Player.Translate?.Invoke("$s_beauty_change_style") ?? "");
                cost = FeePriceText(fee, price);
            }
            else if (c.IsEditItemColorChanged)
            {
                detail = ClientFormat.Format(row, Host.Player.Translate?.Invoke("$s_beauty_change_color") ?? "");
                cost = FeePriceText(fee, price);
            }
            else
            {
                // BuildBillRows (@0x1418ca510, uibeautyshopdialog.cpp:1960-1970): a changed shape alone is the crop row at price
                // 0, nothing changed the "none" row; neither goes through s_bill_list_row
                bool crop = c.IsEditItemAppearanceChanged;
                price = 0;
                detail = Host.Player.Translate?.Invoke(crop ? "$s_beauty_crop" : "$s_beauty_none") ?? "";
                cost = crop ? FeePriceText(fee, price) : Model.Tables.Common("s_beauty_fee_default");
            }
        }
        return new BeautyBill(category, detail, cost, price);
    }

    // ---- tooltips (vfunc_45 @0x1418c5410, uibeautyshopdialog.cpp:853-893) ----------------------------------------------------

    /// <summary>
    /// vfunc_45 (@0x1418c5410), the movie's getUserData; nothing without a Customize. "getTooltipFee": the bill rows (BuildBillRows)
    /// under the fee; "getTooltip"(idx): the price of a list row; "getTooltipColor"(r, g, b, index, {paletteID, colorSN}): a colour
    /// of the palette.
    /// </summary>
    public override object GetUserValue(string name, object[] args)
    {
        if (Customize == null || Host?.RT == null) return null;
        if (string.Equals(name, "getTooltipFee", StringComparison.OrdinalIgnoreCase)) return FeeTooltip(Host, BuildBill());
        if (string.Equals(name, "getTooltip", StringComparison.OrdinalIgnoreCase)) return RowTooltip(args);
        if (string.Equals(name, "getTooltipColor", StringComparison.OrdinalIgnoreCase)) return ColorTooltip(args);
        return null;
    }

    /// <summary>The object of the fee tooltip: "category" and "list", an array of {detail, strPrice}; empty without a bill.</summary>
    internal static object FeeTooltip(UiHost host, BeautyBill bill) => bill == null ? host.Obj()
        : host.Obj(("category", bill.Category),
            ("list", new AsArray(host.RT, new List<object>(1) { host.Obj(("detail", bill.Detail), ("strPrice", bill.PriceText)) })));

    /// <summary>"getTooltip" (:868-885): the row of <see cref="Items"/>; the special page charges the shop's own payment.</summary>
    AsTooltip RowTooltip(object[] args)
    {
        if (!Model.HasLocalPlayer || args is not { Length: >= 1 }) return null;
        int index = Rt.ToInt32(args[0]);
        if ((uint)index >= (uint)Items.Count || Items[index] is not { } row) return null;
        var fee = Page == PageSpecial ? Shop?.Payment : row.Payment;
        return fee == null || FeePriceText == null ? null : PriceTooltip(row, FeePriceText(fee, fee.Amount));
    }

    /// <summary>FUN_140f01eb0 (@0x140f01eb0, uibeautyshopstyledialog.cpp:604-629): the item's name and price; a locked row
    /// (<see cref="RowLocked"/>) names the level it needs, or else the trophy.</summary>
    AsTooltip PriceTooltip(BeautyShopItem row, string price)
    {
        string text = null, item = ItemName(row.ItemId);
        if (RowLocked(row, PlayerLevel()))
        {
            if (row.RequireLevel > 0)
                text = ClientFormat.Format(Model.Tables.Common("s_beauty_tooltip_price_with_requirelevel") ?? "", item, row.RequireLevel, price);
            else if (row.AchieveId > 0)
                text = ClientFormat.Format(Model.Tables.Common("s_beauty_tooltip_price_with_achieve") ?? "", item,
                    Model.RequireAchieveText?.Invoke(row.AchieveId, row.AchieveGrade) ?? "", price);
        }
        if (string.IsNullOrEmpty(text)) text = ClientFormat.Format(Model.Tables.Common(0x274) ?? "", item, price);
        var tip = AsTooltip.Text(text);
        tip?.SetTooltipAlign(5);
        return tip;
    }

    /// <summary>"getTooltipColor" (:886-892) -> FUN_140f01670 (@0x140f01670, uibeautyshopstyledialog.cpp:535-548), as the dye workshop's.</summary>
    AsTooltip ColorTooltip(object[] args)
    {
        if (args is not { Length: >= 5 }) return null;
        object data = args[4];
        int palette = data != null ? (int)Rt.ToUint32(Host.Get(data, "paletteID")) : 0;
        int sn = data != null ? (int)Rt.ToUint32(Host.Get(data, "colorSN")) : 0;
        return ItemColoringPayload.BuildColorTooltip(Model.Tables, Model.Tables?.ColorPalettes, Rt.ToUint32(args[0]), Rt.ToUint32(args[1]), Rt.ToUint32(args[2]),
            palette, sn, IsFeatureEnabled, AchieveLocked, (p, s) => IsPaletteColorLocked?.Invoke((int)p, (int)s) == true, Model.RequireAchieveText);
    }

    /// <summary>The bill title's coupon line (@0x1418cb920): the shop's coupon item, else the common string of the shop kind.</summary>
    public string BillCouponLine(int kind, int mode)
    {
        if (Shop != null && Shop.DisplayCouponId != 0)
            return ClientFormat.Format(Model.Tables.Common("s_bill_coupon_beauty_coupon"), ItemName(Shop.DisplayCouponId));
        return kind switch
        {
            1 => mode == 2 ? Model.Tables.Common("s_bill_coupon_special") : Model.Tables.Common(0x991),
            3 => Model.Tables.Common(0x992),
            2 => Model.Tables.Common(0x993),
            4 => Model.Tables.Common(0x994),
            5 => Model.Tables.Common(0x995),
            _ => "",
        };
    }

    /// <summary>@0x1418cbb40: the bill's warning (the special hair page only).</summary>
    public string BillWarning(int mode) => mode == 2 ? Model.Tables.Common("s_beauty_msg_bill_warning_special_hair") : "";

    /// <summary>Whether wire item tags use GMS2 InitItemTags indices (GMS2_64 @0x14035a260).</summary>
    public bool IsGms2;
    /// <summary>IsCouponSaleActive (@0x1418cbc00): <paramref name="coupon"/> true and the bag holds the shop's sale coupon item.</summary>
    public bool IsCouponSaleActive(bool coupon) => coupon && Shop is { SaleCouponTag: not 0 } s && HasItemWithTag(ItemTags.FromWire(s.SaleCouponTag, IsGms2));

    /// <summary>The bill dialog's answer (OnMessage): result 0 buys.</summary>
    public void OnBillAnswer(int result, bool useCoupon)
    {
        couponChecked = useCoupon;
        if (result == 0) Buy();
    }
    bool couponChecked;

    /// <summary>OnClickSave (@0x1418c8700, uibeautyshopdialog.cpp:771): with the bill dialog there, the rows are built (none: nothing opens), the
    /// coupon is offered when the sale coupon is active and the fee after the sale is not 0, and the bill (shop kind 1, the fee's type, item and
    /// icon tag, the price) goes to the dialog. The check box's line, warning and state are set only for a shop with a display coupon (m_1d0.m_20).</summary>
    public void ClickSave()
    {
        if (OpenBill == null) return;
        // a button that is off gives no click (SetSaveButtonEnabled, :1431); one still lit though the change is gone goes off with it
        if (!ButtonStates().Save) { RefreshButtons(); return; }
        var bill = BuildBill();
        if (bill == null) return;
        int kind = ShopKind;
        string title = BillCouponLine(kind, Page);
        bool coupon = IsCouponSaleActive(true);
        var fee = GetFee(out uint nFee);
        if (Sales.DiscountedPrice(SaleEventId, nFee, PlayerLevel()) == 0) coupon = false;
        var data = new BillData
        {
            Answer = OnBillAnswer,
            Category = bill.Category,
            Rows = new() { (bill.Detail, bill.PriceText) },
            ShopKind = 1,
            FeeType = fee?.Type ?? 0,
            FeeItemId = fee?.ItemId ?? 0,
            FeeIconTag = fee?.IconTag ?? "",
            Price = bill.Total,
        };
        if (Shop is { DisplayCouponId: not 0 })
        {
            data.Checked = coupon;
            data.CheckText = title;
            data.Warning = BillWarning(Page);
        }
        OpenBill(data);
    }

    /// <summary>The buy (@0x1418c9f20): the preview cap off, the price after the sale; a fee that can't be paid (and no coupon) shows
    /// the "not enough" box and buys nothing. The special hair page sends mode 7 after restoring the slot; the other pages commit the
    /// slot. The page then waits for the answer (m_2d8).</summary>
    public bool Buy()
    {
        var c = Customize;
        if (c == null || CanPay == null) return false;
        // an unported path does nothing: not the commit without its send, not the send without its answer
        if (!(Page == PageSpecial ? StyleSelectPorted : CommitSendsPorted)) return false;
        if (Host?.Entity != null) ForcePreviewWithCap(false);   // FUN_1418c7400(0) (uibeautyshopdialog.cpp:1827)
        else if (PreviewWithCap) { ApplyCapPreview?.Invoke(false); PreviewWithCap = false; }
        int ev = SaleEventId;
        var fee = GetFee(out uint price);
        if (fee == null) return false;
        uint pay = Sales.DiscountedPrice(ev, price, PlayerLevel());
        bool coupon = IsCouponSaleActive(couponChecked);
        // Ours: the bill named the coupon and the bag no longer holds it. The client sends the buy all the same when the fee can be paid;
        // a server without the item then answers with a notice only, or takes the money the bill did not show. Said here, nothing is sent.
        if (couponChecked && !coupon) { EmitNotice(Model?.Tables.Common("s_err_invalid_item") ?? "", SystemTextController.Warning, true); return false; }
        if (!CanPay(fee, pay) && !coupon) { NotEnough?.Invoke(fee); return false; }
        int slot = WornSlot();
        if (Page == PageSpecial)
        {
            c.RestoreSlot(slot);
            if (WornItem?.Invoke(slot) is { } worn) OldItem = worn.Clone();   // m_2b8 (:1849), after the restore
            Send(new BeautyBuyRequest(ev, couponChecked, Context));
        }
        // Ours: a commit with nothing to send (the item event of a server update can put the slot back while the bill is open) gets no
        // answer, so the shop stays open to input. The client locks it here all the same and never opens it again.
        else if (!c.CommitSlot(slot)) { RefreshButtons(); return false; }
        InputOff = true;   // FUN_1412761e0(m_30, 0) (:1860)
        Waiting = true;
        return true;
    }

    /// <summary>The item event listener vfunc_21 (@0x1418c57b0): the own equip's new item is on. The special page keeps it (m_2c8).</summary>
    public void OnItemPutOn(Ms2.Net.Packets.EquipItem item)
    {
        if (Host?.Entity == null) return;   // m_30 == 0
        ItemEvent(item.Id, true);
        if (Page == PageSpecial) NewItem = item.Clone();   // m_2c8, after the call
    }

    /// <summary>The item event listeners vfunc_24 (@0x1418c5850, OnItemUpdate) and vfunc_25 (@0x1418c58a0, the skin colour) of the dialog (uibeautyshopdialog.cpp:896-925):
    /// with the movie attached (m_30) each runs FUN_1418ca240 (:1868): the wait ends, the slot is restored and the shop takes input again,
    /// which is how a successful buy unlocks. FUN_1418ca400 is the hair apply
    /// effect (<see cref="PlayHairApplyEffect"/>). STILL-OPEN: FUN_1418c7ce0 (the refresh), vfunc_84 (the list rebuild) and, on
    /// page 1, FUN_1418cb6a0.</summary>
    public void OnItemEvent(int itemId = 0)
    {
        if (Host?.Entity != null) ItemEvent(itemId, false);   // m_30
    }

    void ItemEvent(int itemId, bool ownEquip)
    {
        Waiting = false;
        if (Customize != null)               // m_1b8 == 0 (:1871): the restore, the input and the rest do not run
        {
            // Customize::vfunc_21/24 (customize.cpp:2171,2201) refreshes CloneItems before UIBeautyShopDialog calls RestoreSlot
            if (Customize is BeautyCustomize bc)
            {
                if (ownEquip) bc.SyncEquipment();
                else if (itemId != 0) bc.SyncItemById(itemId);
            }
            Customize.RestoreSlot(WornSlot());
            picked = null;
            PickedColor = (0, 0);
            if (!Closing) RefreshButtons();   // FUN_1418c7ce0 (:1875)
            PlayHairApplyEffect?.Invoke();    // FUN_1418ca400 (:1876)
            InputOff = false;                 // FUN_1412761e0(m_30, 1) (:1877)
            BuildList();                      // vfunc_84 (:1878)
        }
    }

    // ---- movie callbacks (vfunc_28) -----------------------------------------------------------------------------------

    /// <summary>
    /// The item controller's set of OnChangeDegree, OnChangePosition and OnChangeSize (uibeautyshopdialog.cpp:724-757): the degree
    /// (FUN_1418c79f0 with the int as a float), the position index (FUN_1418c7830) or the size of a slider (SetPartSize(index,
    /// value)) on the edit item, through the controller its model gives (<see cref="ItemCustomizeModel"/>). Nothing without an
    /// edit item worn or a controller.
    /// </summary>
    void ChangeEditPart(string name, object[] args)
    {
        var c = Customize;
        var tables = Model?.Tables;
        if (c == null || tables == null || c.EditItemId == 0) return;
        var part = tables.ItemModels.CustomizeFor(tables.Items.Get(c.EditItemId));
        if (!part.HasController) return;
        int n = ArgInt(args, 0);
        switch (name)
        {
            case "onchangedegree": c.ReshapeEditItem(a => part.SetDegree(a, n)); break;
            case "onchangeposition": c.ReshapeEditItem(a => part.SetPosition(a, n)); break;
            default:
                float size = args.Length > 1 ? (float)Ms2.Avm2.Rt.ToNumber(args[1]) : 0f;
                c.ReshapeEditItem(a => part.SetSize(a, n, size));
                break;
        }
    }

    // ---- the drags on the avatar (IItemCustomizeEventListener, uibeautyshopdialog.cpp:926-1023) -------------------------

    bool PartIsEdited(int itemId) => Customize != null && Host?.Entity != null && Customize.EditItemId == itemId;

    /// <summary>vfunc_0 (@0x1418c58f0): the wheel over a part takes the cap preview off.</summary>
    void IItemDragListener.OnPartWheel() { if (Customize != null) ForcePreviewWithCap(false); }

    /// <summary>vfunc_1 (@0x1418c5980): a part's place is dragged: no preset is picked any more, and the buttons follow.</summary>
    void IItemDragListener.OnPartDragStarted(int itemId)
    {
        if (!PartIsEdited(itemId)) return;
        ForcePreviewWithCap(false);
        Host.Invoke(Host.Entity, "startChangeCustomPosition");
        RefreshButtons();
    }

    /// <summary>vfunc_2 (@0x1418c5a90): the page's slider follows a size the wheel set (the sliders are listed last to first).</summary>
    void IItemDragListener.OnPartSized(int itemId, float value, int index)
    {
        if (!PartIsEdited(itemId) || Model?.Tables is not { } tables) return;
        ForcePreviewWithCap(false);
        var part = tables.ItemModels.CustomizeFor(tables.Items.Get(itemId));
        var r = part.RangeAt(index);
        if (r.Reverse) value = r.Max - value + r.Min;
        Host.Invoke(Host.Entity, "changeCustomSize", (double)value, Math.Max(0, part.SliderCount - index - 1));
    }

    /// <summary>vfunc_3 (@0x1418c5c90): the page's angle follows a turn, 0 to 359 degrees.</summary>
    void IItemDragListener.OnPartTurned(int itemId, float degrees)
    {
        if (!PartIsEdited(itemId)) return;
        ForcePreviewWithCap(false);
        int d = (int)degrees;
        if (d < 0) d += 360;
        Host.Invoke(Host.Entity, "changeCustomDegree", d % 360);
    }

    static int ArgInt(object[] a, int i) => a != null && i < a.Length ? Ms2.Avm2.Rt.ToInt32(a[i]) : 0;

    /// <summary>FUN_1418c7400 (@0x1418c7400, uibeautyshopdialog.cpp:1268): with the movie loaded and the preview box not as asked, the cap slot
    /// is shown or hidden and the box is set on the page ("forceChangeCheckPreviewWithCap"); its answer is the new state.</summary>
    void ForcePreviewWithCap(bool preview)
    {
        if (Host?.Entity == null || PreviewWithCap == preview) return;
        ApplyCapPreview?.Invoke(preview);
        PreviewWithCap = Ms2.Avm2.Rt.ToBoolean(Host.Invoke(Host.Entity, "forceChangeCheckPreviewWithCap", preview));
    }

    /// <summary>OnChangeItem (@0x1418c4550, :673-691): the picked row (the list's row at the index, else a blank one of the item id),
    /// then SelectAndShowItem (@0x1418c76d0, :1327: preview/select + ShowItem) and RefreshButtons.</summary>
    void ChangeItem(object[] args)
    {
        if (args == null || args.Length == 0) return;
        ForcePreviewWithCap(false);
        int.TryParse(Ms2.Avm2.Rt.ToString(args[0]), out int id);
        int index = ArgInt(args, 1);
        picked = index >= 0 && index < Items.Count ? Items[index] : new BeautyShopItem(id, 0, 0, 0, 0, null);   // CreatePriceRow (@0x1418cbeb0)
        if (Customize != null)
        {
            if (!PreviewUnlessWorn(id)) SelectId?.Invoke(id);   // SelectAndShowItem (@0x1418c76d0)
            ShowItem(id);                                       // :1333
        }
        RefreshButtons();
    }

    /// <summary>FUN_1418caf20 (@0x1418caf20, :1995): the item is put on as a preview unless the edit item is it or it is already shown;
    /// false without a local player. The page selects the id except on the skin page.</summary>
    bool PreviewUnlessWorn(int id)
    {
        if (IsItemShown == null) return false;
        int cur = Customize.EditItemId;
        if (cur == 0 || cur != id)
        {
            if (!IsItemShown(id)) EquipPreview?.Invoke(id);
            if (Page != PageSkin) SelectId?.Invoke(id);
        }
        return true;
    }

    /// <summary>OnChangeColor (:692-708): the unused int, the name, the object with colorSN and paletteID: the palette is applied.</summary>
    void ChangeColor(object[] args)
    {
        if (args == null || args.Length < 3) return;
        uint sn = Ms2.Avm2.Rt.ToUint32(Host.Get(args[2], "colorSN"));
        uint palette = Ms2.Avm2.Rt.ToUint32(Host.Get(args[2], "paletteID"));
        PickedColor = (palette, sn);
        if (Customize != null) ApplyPalette?.Invoke(palette, sn);
        RefreshButtons();
    }

    /// <summary>OnChangeDetailColor (:709-723; FUN_140f024e0 @0x140f024e0): the value, the type flag (0 stays 0, else 2), then r, g, b and the
    /// tooltip object, whose "colorTooltip" is set (s_beauty_tooltip_color). The colour is set on the edit item.</summary>
    void ChangeDetailColor(object[] args)
    {
        if (args == null || args.Length == 0) return;
        PickedColor = (0, 0);
        int palette = (int)Ms2.Avm2.Rt.ToUint32(args[0]);
        int type = args.Length > 1 && Ms2.Avm2.Rt.ToUint32(args[1]) != 0 ? 2 : 0;
        if (args.Length >= 6)
        {
            string tip = ClientFormat.Format(Model?.Tables.Common("s_beauty_tooltip_color"),
                Ms2.Avm2.Rt.ToUint32(args[2]), Ms2.Avm2.Rt.ToUint32(args[3]), Ms2.Avm2.Rt.ToUint32(args[4]));
            Host.Set(args[5], "colorTooltip", tip);
        }
        if (Customize != null) SetColors?.Invoke(palette, type);
        RefreshButtons();
    }

    /// <summary>OnCheckPreviewWithCap (:814-828): the hair shop only; the box is taken, and a hidden cap slot shows the notice 0x270.</summary>
    void CheckPreviewWithCap(object[] args)
    {
        if (ShopKind != KindHair || args == null || args.Length == 0) return;
        if (Host?.Entity == null) return;   // SetPreviewMode (@0x1418c7d20): no movie
        bool preview = Ms2.Avm2.Rt.ToBoolean(args[0]);
        if (PreviewWithCap != preview) ApplyCapPreview?.Invoke(preview);
        PreviewWithCap = preview;
        // uibeautyshopdialog.cpp:824: FUN_141275260(0x270, 1, 0) -> bLog = 0
        if (preview && capHidden) EmitNotice(Model?.Tables.Common(0x270), SystemTextController.Warning, false);
    }

    /// <summary>OnChangeActiveMyCodiTab (@0x1418c9b20, uibeautyshopdialog.cpp:1769): the outfit tab in use ran out, so a box says so and
    /// its OK looks at the worn cap again; another tab does it at once.</summary>
    public void OnCodiTabChanged(bool active)
    {
        if (Host?.Entity == null) return;
        if (active) RefreshCapPreview();
        else ShowData(MessageBoxQueue.CreateWithCallback(Model.Tables.Common("s_beauty_msg_by_expired_codi"), 0,
            (button, _) => { if (button == 0) RefreshCapPreview(); return true; }));
    }

    /// <summary>FUN_1418c9610 (:1679-1700): the hair shop's cap box follows the cap now worn, and the preview is applied to it.</summary>
    void RefreshCapPreview()
    {
        if (Host?.Entity == null || Customize == null || ShopKind != KindHair) return;
        capHidden = CapSlotHidden?.Invoke() ?? false;
        Host.Invoke(Host.Entity, "setEnableCheckPreviewWithCap", IsEquipCap?.Invoke() ?? false);
        ApplyCapPreview?.Invoke(PreviewWithCap);
    }

    public override bool OnCallback(string name, object[] args)
    {
        if (BillIsOpen?.Invoke() == true || InputOff) return false;   // behind the modal bill, and after a buy until its answer, the shop takes no input
        switch (name.ToLowerInvariant())
        {
            case "onclickclose": RequestClose(); return true;
            case "onclicksave": ClickSave(); return true;
            case "onclickrandomselect":
                if (args is { Length: >= 1 })
                {
                    SendBeautyMode12(Ms2.Avm2.Rt.ToInt32(args[0]));
                    StyleSelectOpen = false;
                }
                return true;
            case "onchangeselectedindexitem":
                if (args is { Length: >= 1 }) ChangeSelectedIndex(Ms2.Avm2.Rt.ToInt32(args[0]));
                return true;
            case "onclickreset":
                // OnClickReset (@0x1418ca420, uibeautyshopdialog.cpp:1902-1917)
                if (Host?.Entity != null)
                {
                    ForcePreviewWithCap(false);
                    Customize?.RestoreSlot(WornSlot());
                    picked = null;
                    PickedColor = (0, 0);
                    if (!Closing) RefreshButtons();
                    if (Page == PageSpecial) Host.Invoke(Host.Entity, "setItemsSelectedIndex", -1);
                    else
                    {
                        BuildList();   // vfunc_85 (:1916)
                        if (Page == PageItems && Customize != null) ShowItem(Customize.EditItemId);
                    }
                }
                return true;
            case "onchangeitem": ChangeItem(args); return true;
            case "onchangecolor": ChangeColor(args); return true;
            case "onchangedetailcolor": ChangeDetailColor(args); return true;
            case "onchangedegree":
            case "onchangeposition":
            case "onchangesize":
                // :724-757: the preview box off, the item controller's part set, then the buttons and the fee
                if (args is { Length: >= 1 }) { ForcePreviewWithCap(false); ChangeEditPart(name.ToLowerInvariant(), args); RefreshButtons(); }
                return true;
            case "oncheckpreviewwithcap": CheckPreviewWithCap(args); return true;
        }
        return false;
    }
}

/// <summary>The beauty bill (BuildBillRows): the category, the one row (detail, price text) and the total.</summary>
public sealed record BeautyBill(string Category, string Detail, string PriceText, uint Total);
