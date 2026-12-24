using Ms2.Quest;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// The own-avatar side of the item colour dialog (the client's Customize, m_268 of UIItemColoringDialog): the worn item being
/// dyed and the colour edit. The item controllers behind it (<c>FUN_140f32290</c>'s item rows, the palette apply) are STILL-OPEN, so
/// the host supplies the object that implements this.
/// </summary>
public interface IItemColoringCustomize
{
    /// <summary>Customize::GetEditItem is not null.</summary>
    bool HasEditItem { get; }
    /// <summary>Customize::GetEditItemUid.</summary>
    long EditItemUid { get; }
    /// <summary>Customize::GetEditItemId.</summary>
    int EditItemId { get; }
    /// <summary>GetRarity of Customize::GetEditItem.</summary>
    int EditItemRarity => 1;
    /// <summary>Customize::FUN_140cd2a00: anything of the edit item was changed.</summary>
    bool HasChanges { get; }
    bool IsEditItemColorChanged { get; }
    void SelectUid(long uid);
    void RestoreUid(long uid);
    /// <summary>Customize::ApplyPalette(palette, colorSN, 0).</summary>
    void ApplyPalette(uint palette, uint color);
    /// <summary>Customize::SetColors(palette, type, 0).</summary>
    void SetColors(int palette, int color);
    /// <summary>Customize::ResetEdit: the edit becomes the item's new base.</summary>
    void ResetEdit();
    /// <summary>FUN_140f014f0: Customize::RestoreAll.</summary>
    void RestoreAll();
    /// <summary>Customize::GetModifiedAndSelect(uid): the item as dyed, ready to send; null when it is not found.</summary>
    BeautyColorItem GetModifiedAndSelect(long uid);
    /// <summary>The edit item's slot 0 colour (CItemExtraData::GetSlotPaletteId / GetSlotColorId), false without extra data.</summary>
    bool TryGetEditSlotColor(out uint palette, out uint color);
    /// <summary>Customize::IsDragging (@0x140cd27f0): true while dragging an edit item on the avatar.</summary>
    bool IsDragging => false;
    /// <summary>Customize::UpdateEditItems (@0x140cd1bf0): the edit item's drag on the avatar, once per frame.</summary>
    void UpdateEditItems() { }
    /// <summary>The window's close: a drag on the avatar ends and its mark goes.</summary>
    void StopDrag() { }
    /// <summary>Customize::vfunc_24 (@0x140cd3c60, customize.cpp:2201) -> CloneItems::UpdateItem (:1045): keeps the dyed colour on RestoreUid / RestoreAll.</summary>
    void SyncItemById(int itemId) { }
    /// <summary>Customize::FUN_140cd3820 (@0x140cd3820, customize.cpp:2109-2117) -> RebuildEquipment: rebuilds clone snapshots from current worn equipment.</summary>
    void SyncEquipment() { }
}

/// <summary>A worn, dyeable item of the dialog's list (BuildItems @0x1419ae170: guid, itemid, itemname, iconPath).</summary>
public sealed record ColoringRow(long Uid, int ItemId, string Name, string IconPath);

/// <summary>An item of the basket (m_2a8): its uid and item id.</summary>
public sealed record BasketItem(long Uid, int ItemId);

/// <summary>The bill the dialog hands to UIBillDialog (0x4e7b, OpenBill @0x1419b0ef0): its rows, the total, the coupon line.</summary>
public sealed record ColoringBill(string Category, string PriceText, string Detail, uint Total, bool CouponOffered, string CouponLabel,
    BeautyPayment Fee);

/// <summary>
/// The item colour dialog, UIItemColoringDialog (client/ms2/uiitemcoloringdialog.cpp, UI id 0x4e23, type name "ItemColoringDialog"):
/// the Dye Workshop. The state is the shop packet (inbound 0x31 mode 1: <see cref="BeautyColoringPacket"/>); the dialog lists the worn
/// dyeable items (BuildItems), previews a colour on the Customize, keeps a basket of items to dye (AddCurrentItemToBasket,
/// RemoveBasketItem), shows the fee (SetFee), and sends the basket as Beauty mode 0x16 (@0x1419b0700, <see cref="BeautyColoringRequest"/>).
/// </summary>
public sealed class ItemColoringDialogController : UiController
{
    public override string Movie => "uiitemcoloringdialog";
    /// <summary>The CommonDepth layer of the movie: UIItemColoringDialog's ctor sets m_2c to 0xc (uiitemcoloringdialog.cpp:253).</summary>
    public override int LoadLayer => CommonDepth.Scene;
    protected override string EntityMethod => "initData";
    public override string TypeName => "ItemColoringDialog";
    /// <summary>UIItemColoringDialog's ctor (@0x1419abdd0, uiitemcoloringdialog.cpp:250) has no SetTweenEnabled: m_c4 stays 0, so CloseDialog
    /// unloads at once (FUN_141924330, uidialog.cpp:393) and a following OpenDialog loads it again.</summary>
    protected override bool TweenEnabled => false;
    /// <summary>The ctor's SetFlag(0, 1) (uiitemcoloringdialog.cpp:257): always on, so the field Esc's open-dialog test and
    /// CloseAllDialogs pass it by.</summary>
    public override bool AlwaysOn => true;
    /// <summary>vfunc_13 (uiitemcoloringdialog.cpp:336): UIDialog's passes an always-on dialog, then Esc asks RequestClose.</summary>
    public override bool EscapeKey()
    {
        if (IsClosed) return false;
        RequestClose();
        return true;
    }

    public const int UiId = 0x4e23, BillId = 0x4e7b, ShopCategory = 5, ShopKindColoring = 3;

    // ---- host-set parts -----------------------------------------------------------------------------------------------
    public IItemColoringCustomize Customize;                 // m_268
    public BeautyShopSales Sales = new();
    public Func<int> PlayerLevel = () => 0;                  // FUN_1419b1a50
    public Action<IOutPacket> Send = _ => { };
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    /// <summary>The worn items BuildItems lists (FUN_1411e3000(equips, 4, 0, 1) without the real-item, FUN_1411dcda0 and IsCustomizable skips).</summary>
    public Func<IReadOnlyList<ColoringRow>> EquippedRows;
    /// <summary>PC::FUN_141655b80(uid) for item row tooltips (FUN_1419afcd0, uiitemcoloringdialog.cpp:892-910); falls back to Model.LocalPlayer.</summary>
    public Func<long, Item> FindWornItem;
    /// <summary>g_143ab2a90.FUN_140a5f7b0(tag, 0): the bag's count of the items with the coupon tag.</summary>
    public Func<int, int> CouponCountOfTag = _ => 0;
    /// <summary>GetFeePriceText (not recovered): the price text of a payment and an amount.</summary>
    public Func<BeautyPayment, long, string> FeePriceText;
    /// <summary>g_143ab2a90.FUN_140a5f180(id, 0): the bag's count of an item, read by FUN_141349ef0 for an item payment.</summary>
    public Func<int, long> ItemCount = _ => 0;
    /// <summary>The guild fund (CGuildManager's info), read by FUN_141349ef0 for a guild fund payment.</summary>
    public Func<long> GuildFund = () => 0;
    /// <summary>FUN_14134a2e0 (not recovered): the "not enough" message of a payment.</summary>
    public Action<BeautyPayment> NotEnough;
    /// <summary>OpenBill's UIBillDialog (not ported): the answer comes back through <see cref="OnBillAnswer"/>.</summary>
    public Action<ColoringBill> OpenBillDialog;
    /// <summary>CloseDialog(0x4e7b) of Restart.</summary>
    public Action CloseBillDialog;
    /// <summary>UIBillDialog::FUN_1418cda70(price): the open bill shows the sale price again.</summary>
    public Action<uint> UpdateBillPrice;
    /// <summary>IsDialogOpen(0x4e7b).</summary>
    public Func<bool> IsBillOpen = () => false;
    /// <summary>The name of an item id (the string table's item name, FUN_141811980(1, id)).</summary>
    public Func<int, string> ItemName = _ => "";
    /// <summary>The camera edit dialog 0x4ef2 (m_2d8, uiitemcoloringdialog.cpp:358-359): SetEnableFlagIfHidden(!Customize.IsDragging) every frame.</summary>
    public Action<bool> CameraEnable;
    /// <summary>FUN_1412761e0(m_30, enabled): the movie root's mouseChildren and mouseEnabled; the movie takes input again (true) or
    /// waits for the answer (false).</summary>
    void SetInputEnabled(bool enable)
    {
        var root = Host?.Entity;
        if (root == null) return;
        Host.Set(root, "mouseChildren", enable);
        Host.Set(root, "mouseEnabled", enable);
    }

    /// <summary>Whether the movie root waits for the answer (FUN_1412761e0(root, 0)).</summary>
    public bool InputLocked => Host?.Entity is { } r && !Rt.ToBoolean(Host.Get(r, "mouseChildren"));
    /// <summary>IsPaletteColorLocked(palette, colorSN) (@0x140f02a80, the item data table's palette rows).</summary>
    public Func<uint, uint, bool> IsPaletteColorLocked;
    /// <summary>CAchieveManager::IsBeforeStartGrade(achieveId, grade) == 0 (FUN_140f01800, uibeautyshopstyledialog.cpp:581).</summary>
    public Func<int, int, bool> IsAchieveLocked;
    /// <summary>FUN_140f32290 / FUN_140f328a0: the movie's data object of the edit item (buildCurrentItem, buildResetItem); null when none.</summary>
    public Func<IDictionary<string, object>> CurrentItemData, ResetItemData;
    /// <summary>IsFeatureEnabled(id) of the client's feature switches (0xb6 option, 0xb7 colour scroll).</summary>
    public Func<int, bool> IsFeatureEnabled = _ => false;
    /// <summary>Ensures player state 0xe (StateWaitingSelect) and sets sub-state (PlayDyePose, PreviewItem weapon, FUN_1419af750).</summary>
    public Action<int> EnsurePoseSub;
    /// <summary>Sets the player's current state sub-state (PCBase::FUN_14166cc40; PreviewItem non-weapon 0x4d).</summary>
    public Action<int> SetPoseSub;
    /// <summary>FUN_1419af750 (@0x1419af750, uiitemcoloringdialog.cpp:827-831): CommonResource "customizing_Finish" effect on own PC.</summary>
    public Action PlayDyeAppliedEffect;
    /// <summary>GetTickCountMs2() for the periodic PlayDyePose timer (vfunc_15 @0x1419ac940, uiitemcoloringdialog.cpp:324, 361).</summary>
    public Func<uint> ClockMs = () => (uint)Environment.TickCount64;
    /// <summary>(rand() % 6 + 5) * 1000 ms for the periodic PlayDyePose timer (uiitemcoloringdialog.cpp:325, 364).</summary>
    public Func<int> NextPoseDelayMs = () => (Random.Shared.Next(6) + 5) * 1000;
    /// <summary>ShowSystemNotice: a notice line.</summary>
    public event Action<string> NoticeText;
    /// <summary>FUN_1419ae940 tail: the page was left (the field camera and the sub scene 0x620001d).</summary>
    public event Action Left;
    public event Action Closed;

    // ---- state ------------------------------------------------------------------------------------------------------
    public int Kind;                                          // m_1a0
    public BeautyShopData Shop;                               // m_1a8
    /// <summary>m_25c: the movie is attached (OnLoadComplete).</summary>
    public bool Loaded;
    public bool Closing;
    public bool PageBuilt;
    public readonly List<BasketItem> Basket = new();         // m_2a8
    public readonly List<long> Listed = new();               // m_278 (the uids of the items the list was built with)
    public int SelectedIndex = -1;                            // m_250
    public (uint Palette, uint Color) PaletteColor;           // m_254
    /// <summary>m_264 / m_260: dye requests sent and not answered; <see cref="Dyeing"/> while there is one.</summary>
    public int Pending;
    public bool Dyeing;
    /// <summary>m_10 of the customize listener (the bill's coupon check) and m_14 (free tries, -1 unlimited), m_08 (its shop id).</summary>
    public bool UseCoupon;
    public int FreeTries = -1;
    public int ListenerShopId;
    uint poseTimerTick;                                       // m_198 (uiitemcoloringdialog.cpp:251, 324, 361)
    uint poseDelayMs = 5000;                                  // m_19c (uiitemcoloringdialog.cpp:251, 325, 364)

    public int SaleEventId => Shop?.ShopId ?? 0;           // GetSaleEventId: m_1c0

    // ---- load / close ------------------------------------------------------------------------------------------------

    /// <summary>OnLoadComplete @0x1419ac680: starts the pose timer, builds the page from the shop data that arrived, and sets m_25c.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Loaded = true;
        Closing = false;
        poseTimerTick = ClockMs();
        poseDelayMs = (uint)Math.Max(0, NextPoseDelayMs());
        BuildPage();
    }

    /// <summary>vfunc_15 (@0x1419ac940, uiitemcoloringdialog.cpp:349-366): syncs camera edit enable with !Customize.IsDragging,
    /// runs the edit item's drag on the avatar (after the camera here, unlike the other two windows) and periodically plays the edit item's dye pose every 5-10 s.</summary>
    public void Tick()
    {
        if (!Loaded || Closing || Customize == null) return;
        CameraEnable?.Invoke(!Customize.IsDragging);
        Customize.UpdateEditItems();
        uint now = ClockMs();
        if (unchecked(now - poseTimerTick) > poseDelayMs)
        {
            PlayDyePose();
            poseTimerTick = ClockMs();
            poseDelayMs = (uint)Math.Max(0, NextPoseDelayMs());
        }
    }

    /// <summary>PlayDyePose (@0x1419ae790, uiitemcoloringdialog.cpp:636-664): puts the own PC in state 0xe with the edit item's Equip_Change_* sub.</summary>
    public int PlayDyePose()
    {
        var c = Customize;
        if (c == null) return 0;
        var data = Model?.Tables?.Items?.Get(c.EditItemId);
        int pose = WaitingSelectState.DyePoseSub(data);
        if (pose != 0) EnsurePoseSub?.Invoke(pose);
        return pose;
    }

    public override void Close()
    {
        if (Closing) return;
        Closing = true;
        Customize?.StopDrag();
        Loaded = false; PageBuilt = false;
        // vfunc_67 (@0x1419ac220, uiitemcoloringdialog.cpp:279): PlayDyePose before clearing state; leaving the scene then returns to idle
        PlayDyePose();
        Basket.Clear(); Listed.Clear(); SelectedIndex = -1; PaletteColor = default; Pending = 0; Dyeing = false;
        poseTimerTick = 0;
        base.Close();
        Closed?.Invoke();
    }

    // ---- packet 0x31 -------------------------------------------------------------------------------------------------

    /// <summary>OnBeautyShopPacket (@0x1419b00b0, uiitemcoloringdialog.cpp:937). Mode 8 acts once the dialog is open: result 2
    /// shows the fee's "not enough" message, any other result a box (common string 0x272 with the result, tag "errorcoloring"), and
    /// a non-zero one calls <see cref="OnDyeFailed"/>. Mode 1 stores the shop data and builds the page when the movie is attached.</summary>
    public void OnPacket(BeautyColoringPacket p)
    {
        if (p.Mode == 8)
        {
            if (Closing) return;
            if (p.Result == BeautyResult.NotEnough) NotEnough?.Invoke(GetFee());
            else
                ShowData(MessageBoxQueue.CreateWithCallback(ClientFormat.Format(Model.Tables.Common(0x272), p.Result), 0,
                    (button, _) => { if (button == 0) Leave(); return true; }));
            if (p.Result != 0) OnDyeFailed();
        }
        else if (p.Mode == 1)
        {
            Kind = p.Kind;
            Shop = p.Shop;
            if (Loaded) BuildPage();
        }
    }

    // ---- page ---------------------------------------------------------------------------------------------------------

    /// <summary>FUN_1419afe30 (@0x1419afe30, uiitemcoloringdialog.cpp:913-933): needs the movie, a shop with an id, category 5
    /// and kind 3; shows the entity (vfunc_8(1)), calls initData(default fee text, free-price flag, option, object) and BuildItems.</summary>
    public bool BuildPage()
    {
        if (Host?.Entity == null || Shop == null) return false;
        if (Shop.ShopId == 0 || Shop.Category != ShopCategory || Kind != ShopKindColoring) return false;
        Host.SetVisible(Host.Entity, true);
        bool free = Sales.SaleIndex(SaleEventId, PlayerLevel()) == 0;
        bool option = IsFeatureEnabled(0xb6);
        var obj = new Dictionary<string, object>();
        bool extended = IsFeatureEnabled(0xb7);           // FUN_140f01540
        obj["colorScrollVisible"] = extended;
        if (extended) obj["fixRow"] = option ? 4 : 5;
        Host.Invoke(Host.Entity, "initData", Model.Tables.Common("s_beauty_fee_default"), free, option, obj);
        BuildItems();
        PageBuilt = true;
        return true;
    }

    /// <summary>
    /// BuildItems' list of worn items (@0x1419ae170, uiitemcoloringdialog.cpp:595-635): <see cref="WornEquipment.Listed"/>
    /// (FUN_1411e3000(equips, 4, 0, 1)) without the items FUN_141421690 takes (<see cref="WornEquipment.IsCustomizeKind"/>), an
    /// item whose models hold no shader-textured mesh (CEquipItem::FUN_1411dcda0, <paramref name="hasModelTexture"/>) and one that
    /// is not <see cref="WornEquipment.IsCustomizable"/>. The wearer is the own player, never a ClonePC (the MissMatch tag counts).
    /// STILL-OPEN: <paramref name="hasModelTexture"/> is CNifModel::vfunc_15 / CKfmModel::vfunc_15 over the item's loaded models
    /// (FUN_141422f30, itemugcmesh.cpp:455: a node without a MS2CharacterSkinMaterial whose shader map 0 has a source texture);
    /// a host that does not load the item's models leaves it null and no item is listed.
    /// </summary>
    public static IReadOnlyList<ColoringRow> WornRows(WornEquipment worn, int gender, bool layerActive, bool layer2Feature,
        Func<Item, bool> canUse, Func<Item, bool> hasModelTexture, Func<int, string> name, ItemDataTable items, ItemModelTable models)
    {
        var rows = new List<ColoringRow>();
        if (worn == null || hasModelTexture == null) return rows;
        var missMatch = worn.MissMatched(gender, layer2Feature, canUse, models);
        foreach (var item in worn.Listed(4, true, layerActive, true, canUse, missMatch, items, models))
        {
            if (WornEquipment.IsCustomizeKind(item.Data, models)) continue;
            if (!hasModelTexture(item)) continue;
            if (!WornEquipment.IsCustomizable(item.Data, models)) continue;
            rows.Add(new ColoringRow(item.Uid, item.ItemId, name(item.ItemId), item.IconPath));
        }
        return rows;
    }

    /// <summary>BuildItems (@0x1419ae170): the list of the worn dyeable items, then buildItems(items, -1).</summary>
    public void BuildItems()
    {
        if (Host?.Entity == null) return;
        Listed.Clear();
        var items = new List<object>();
        foreach (var row in EquippedRows?.Invoke() ?? Array.Empty<ColoringRow>())
        {
            long uid = row.Uid;
            items.Add(new Dictionary<string, object>
            {
                ["guid"] = uid.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["itemid"] = row.ItemId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["itemname"] = row.Name,
                ["iconPath"] = row.IconPath,
                ["tooltipFunction"] = (Func<object[], object>)(_ => BuildItemTooltip(uid)),
            });
            Listed.Add(uid);
        }
        Host.Invoke(Host.Entity, "buildItems", items, -1);
    }

    /// <summary>UIItemColoringDialog::FUN_1419afcd0 (@0x1419afcd0, uiitemcoloringdialog.cpp:892-910):
    /// builds ASTooltip(pPc, 0x20, 2) for a listed or basket item on hover.</summary>
    AsTooltip BuildItemTooltip(long uid)
    {
        if (Host?.Entity == null || Listed.Count == 0 || Model?.Tables == null || !Model.HasLocalPlayer) return null;
        PcInfo pc = null;
        var item = FindWornItem?.Invoke(uid);
        if (item == null)
        {
            pc = Model.LocalPlayer?.Invoke();
            var eq = FindWornEquip(pc, uid);
            if (eq == null) return null;
            item = InventoryController.ToItem(eq, Model.Tables.Items);
        }
        if (item == null) return null;
        var tip = new ItemTooltip(Model, 0x20)
        {
            Owner = pc != null ? (pc.CharacterId, pc.Name) : null,
            Localize = k => Host?.Player?.Translate?.Invoke(k) ?? k,
            OwnerWearsUid = Model.ItemSlotSources?.Wears ?? (u => FindWornEquip(pc, u) != null),
            OwnerGender = pc?.Gender ?? Model.Player.Gender,
        };
        return tip.Fill(item) ? tip.Data : null;
    }

    static EquipItem FindWornEquip(PcInfo pc, long uid)
    {
        if (pc == null || uid == 0) return null;
        if (pc.Equips != null)
            foreach (var e in pc.Equips) if (e.Uid == uid) return e;
        if (pc.Outfit2 != null)
            foreach (var e in pc.Outfit2) if (e.Uid == uid) return e;
        return null;
    }

    // ---- fee ---------------------------------------------------------------------------------------------------------

    /// <summary>GetPricePerItem (@0x1419b1a90): the shop's recolor payment amount.</summary>
    public uint GetPricePerItem() => (uint)(Shop?.RecolorPayment.Amount ?? 0);

    /// <summary>GetFee (@0x1419b1ac0).</summary>
    public BeautyPayment GetFee() => Shop?.RecolorPayment;

    /// <summary>GetTotalPrice (@0x1419b1710): the basket's count times the price.</summary>
    public long GetTotalPrice() => Basket.Count * (long)GetPricePerItem();

    /// <summary>GetSalePrice (@0x1419b1af0).</summary>
    public uint GetSalePrice(uint price) => Sales.DiscountedPrice(SaleEventId, price, PlayerLevel());

    /// <summary>SetFee (@0x1419af2f0): the fee row; the default text with an empty basket. The price text is the host's
    /// (GetFeePriceText): without it only the default row is shown.</summary>
    public void SetFee(uint price)
    {
        if (Host?.Entity == null) return;
        bool sale = Sales.SaleIndex(SaleEventId, PlayerLevel()) == 0;
        if (Basket.Count == 0)
        {
            string d = Model.Tables.Common("s_beauty_fee_default");
            Host.Invoke(Host.Entity, "setFee", d, d, sale, false);
            return;
        }
        if (FeePriceText == null) return;
        uint cut = GetSalePrice(price);
        var fee = GetFee();
        if (cut != price) Host.Invoke(Host.Entity, "setFee", Thousands(price), FeePriceText(fee, cut), sale, true);
        else Host.Invoke(Host.Entity, "setFee", FeePriceText(fee, price), Thousands(cut), sale, false);
    }

    static string Thousands(uint v) => v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>NotifyGameEventChanged "SaleBeautyShop" (@0x1419adbe0): the fee, the pc-bang mark and an open bill's price.</summary>
    public void OnSaleEvent()
    {
        SetFee((uint)GetTotalPrice());
        if (Host?.Entity != null && Host.Child("m_pcBang") is { } pc)
            Host.Set(pc, "visible", Sales.SaleIndex(SaleEventId, PlayerLevel()) == 0);
        if (IsBillOpen()) UpdateBillPrice?.Invoke(GetSalePrice((uint)GetTotalPrice()));
    }

    // ---- coupons -----------------------------------------------------------------------------------------------------

    /// <summary>Whether wire item tags use GMS2 InitItemTags indices (GMS2_64 @0x14035a260).</summary>
    public bool IsGms2;
    /// <summary>HasCoupon (@0x1419b1900), GetCouponCount (@0x1419b1970).</summary>
    public int GetCouponCount(bool coupon) => coupon && Shop is { SaleCouponTag: not 0 } s ? CouponCountOfTag(ItemTags.FromWire(s.SaleCouponTag, IsGms2)) : 0;
    public bool HasCoupon(bool coupon) => GetCouponCount(coupon) > 0;

    /// <summary>GetCouponName (@0x1419b19c0): the shop's display coupon, else common string 0x995.</summary>
    public string GetCouponName() => Shop is { DisplayCouponId: not 0 } s ? ItemName(s.DisplayCouponId) : Model.Tables.Common(0x995);

    /// <summary>
    /// FUN_141349ef0 (unit_141347b10.cpp:554) as the dialog calls it (uiitemcoloringdialog.cpp:1166): the amount the player holds of
    /// the payment's currency (GetCurrencyType, then GetCurrencyAmount). The price only picks the red or plain merat balance, and
    /// the item id is 0, so it is not the money left after paying; CanPayBasket takes each item's price off it.
    /// </summary>
    public long CurrencyHeld(BeautyPayment fee, uint price) =>
        CurrencyWallet.Amount(Pc, Ms2.Ui.Shop.ShopController.CurrencyOf(fee.Type), price, () => ItemCount(0), GuildFund);

    /// <summary>FUN_1419b1760 (@0x1419b1760): the basket can be paid, counting the coupons first; the coupons it uses.</summary>
    public bool CanPayBasket(out int coupons)
    {
        coupons = 0;
        int have = GetCouponCount(UseCoupon);
        var fee = GetFee();
        if (fee == null) return false;   // no shop, so no payment to read (the client's shop is always set while the dialog is open)
        long left = CurrencyHeld(fee, GetSalePrice((uint)GetTotalPrice()));
        foreach (var _ in Basket)
        {
            uint price = GetSalePrice(GetPricePerItem());
            if (UseCoupon && have > 0) { coupons++; have--; }
            else left -= price;
        }
        return left >= 0;
    }

    // ---- basket ------------------------------------------------------------------------------------------------------

    /// <summary>AddCurrentItemToBasket (@0x1419b1440): the edit item, when its id is the one asked for, becomes the new base and joins the basket.</summary>
    public BasketItem AddCurrentItemToBasket(int itemId)
    {
        var c = Customize;
        if (c == null || !c.HasEditItem || c.EditItemId != itemId) return null;
        var item = new BasketItem(c.EditItemUid, itemId);
        c.ResetEdit();
        Basket.Add(item);
        return item;
    }

    /// <summary>RemoveBasketItem (@0x1419b1590): the first basket item with the id.</summary>
    public BasketItem RemoveBasketItem(int itemId)
    {
        int i = Basket.FindIndex(b => b.ItemId == itemId);
        if (i < 0) return null;
        var item = Basket[i];
        Basket.RemoveAt(i);
        return item;
    }

    /// <summary>ClearBasket (@0x1419b1db0).</summary>
    public void ClearBasket()
    {
        if (Host?.Entity == null || Basket.Count == 0) return;
        Basket.Clear();
        Host.Invoke(Host.Entity, "forceRemoveBasketItemAll");
    }

    /// <summary>RefreshBasketState (@0x1419aeb50): the save button follows the basket, and the fee.</summary>
    public void RefreshBasketState()
    {
        SetButtonEnabled("m_save", Basket.Count > 0);
        SetFee((uint)GetTotalPrice());
    }

    // ---- buttons ----------------------------------------------------------------------------------------------------

    void SetButtonEnabled(string name, bool enabled)
    {
        if (Host?.Entity != null && Host.Child(name) is { } b) Host.Set(b, "enabled", enabled);
    }

    /// <summary>IsSaveEnabled (@0x1419aef80).</summary>
    public bool IsSaveEnabled()
    {
        if (Host?.Entity == null || Host.Child("m_save") is not { } b) return false;
        return Rt.ToBoolean(Host.Get(b, "enabled"));
    }

    /// <summary>RefreshButtons (@0x1419b0620): reset follows the edit's changes; add-to-basket is off for a locked palette colour, on for a changed colour.</summary>
    public void RefreshButtons()
    {
        var c = Customize;
        if (c == null) return;
        if (c.HasChanges)
        {
            SetButtonEnabled("m_reset", true);
            if (IsPaletteColorLocked?.Invoke(PaletteColor.Palette, PaletteColor.Color) == true) SetButtonEnabled("m_addBasket", false);
            else if (c.IsEditItemColorChanged) SetButtonEnabled("m_addBasket", true);
        }
        else
        {
            SetButtonEnabled("m_reset", false);
            SetButtonEnabled("m_addBasket", false);
        }
    }

    void ClearSelected()
    {
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "forceClearSelected");
    }

    // ---- selecting and previewing ---------------------------------------------------------------------------------------

    /// <summary>SelectItem (@0x1419aebc0): a locked colour on the edit item is dropped without asking; otherwise an unsaved colour is asked about first.</summary>
    public void SelectItem(long uid, int index)
    {
        var c = Customize;
        if (c == null) return;
        bool ask = true;
        if (c.HasEditItem && IsPaletteColorLocked?.Invoke(PaletteColor.Palette, PaletteColor.Color) == true)
        {
            ask = false;
            c.RestoreUid(c.EditItemUid);
            if (index < 0) ClearSelected();
        }
        if (ask)
        {
            if (AskChangeItem(uid, index, "")) return;
            c.RestoreUid(c.EditItemUid);
        }
        PreviewItem(uid, index);
    }

    /// <summary>FUN_1419b1fd0 (@0x1419b1fd0): with an unsaved colour on the edit item the box of common string 0x278 asks; its answer
    /// is <see cref="OnChangeItemAnswer"/>. True when it asked.</summary>
    public bool AskChangeItem(long uid, int index, string next)
    {
        var c = Customize;
        if (c == null || !c.IsEditItemColorChanged) return false;
        // :1339-1342: the edit item's name in its rarity's colour (CItem::FUN_140527b10, FUN_14183e930), empty without one
        string name = c.HasEditItem
            ? $"<FONT color='#{Model.Tables.Items.TextColor(c.EditItemRarity):x}'>{ItemName(c.EditItemId)}</FONT>" : "";
        ShowData(MessageBoxQueue.CreateWithCallback(ClientFormat.Format(Model.Tables.Common(0x278), name), 1,
            (button, _) => { OnChangeItemAnswer(button, uid, index, next); return true; }));
        return true;
    }

    /// <summary>The "changeitem" answer of OnMessage (@0x1419aca80): the edit item's colour is kept in the basket (0) or put back (other);
    /// then the asked item is previewed and a "clickSave" next opens the bill.</summary>
    public void OnChangeItemAnswer(int button, long uid, int index, string next)
    {
        var c = Customize;
        if (c != null)
        {
            long prev = c.EditItemUid;
            if (prev > 0)
            {
                if (button == 0)
                {
                    if (Host?.Entity != null) Host.Invoke(Host.Entity, "forceAddBasket", SelectedIndex, index == -1);
                }
                else
                {
                    c.RestoreUid(prev);
                    if (index < 0) ClearSelected();
                }
            }
        }
        if (uid > 0) PreviewItem(uid, index);
        if (next == "clickSave") OpenBill();
    }

    /// <summary>PreviewItem (@0x1419b02c0, uiitemcoloringdialog.cpp:966-995): selects the item on the Customize, sets sub 0x55
    /// (in state 0xe) for weapons or sub 0x4d for non-weapons, and builds the movie payload.</summary>
    public void PreviewItem(long uid, int index)
    {
        var c = Customize;
        if (c == null) return;
        c.SelectUid(uid);
        if (!c.HasEditItem) return;
        if (Model?.Tables?.Items?.Get(c.EditItemId) is { } itemData)
        {
            int sub = WaitingSelectState.PreviewItemSub(itemData, Model.Tables.ItemModels);
            if (sub == WaitingSelectState.SubWeapon) EnsurePoseSub?.Invoke(sub);
            else SetPoseSub?.Invoke(sub);
        }
        var data = CurrentItemData != null ? CurrentItemData() : DefaultCurrentItemData();
        if (data != null)
        {
            if (c.TryGetEditSlotColor(out uint pal, out uint col)) PaletteColor = (pal, col);
            Host?.Invoke(Host.Entity, "buildCurrentItem", data);
        }
        RefreshButtons();
        SelectedIndex = index;
    }

    IDictionary<string, object> DefaultCurrentItemData() =>
        Customize is ItemColoringOwnCustomize own && Model?.Tables != null
            ? ItemColoringPayload.BuildCurrentItem(own, Model.Tables, IsFeatureEnabled)
            : null;

    IDictionary<string, object> DefaultResetItemData() =>
        Customize is ItemColoringOwnCustomize own && Model?.Tables != null
            ? ItemColoringPayload.BuildResetItem(own, Model.Tables, IsFeatureEnabled)
            : null;

    /// <summary>PreviewPaletteColor (@0x1419aeea0), PreviewDetailColor (@0x1419aef10).</summary>
    public void PreviewPaletteColor(uint palette, uint color) => Customize?.ApplyPalette(palette, color);
    public void PreviewDetailColor(int palette, int color) => Customize?.SetColors(palette, color);

    // ---- bill ---------------------------------------------------------------------------------------------------------

    /// <summary>BuildBillRows (@0x1419b0b10): one row, the category "$s_beauty_change_color", the price of the basket and the item names. Null for an empty basket.</summary>
    public ColoringBill BuildBillRows()
    {
        if (Basket.Count == 0 || FeePriceText == null) return null;
        string row = Model.Tables.Common("s_bill_list_row");
        var detail = new System.Text.StringBuilder();
        foreach (var b in Basket) detail.Append(ClientFormat.Format(row, ItemName(b.ItemId)));
        uint sum = (uint)(Basket.Count * (long)GetPricePerItem());
        var fee = GetFee();
        return new ColoringBill("$s_beauty_change_color", FeePriceText(fee, sum), detail.ToString(), sum, false, "", fee);
    }

    /// <summary>OpenBill (@0x1419b0ef0): the rows, the coupon offer (the bag holds coupons and the sale price is not 0), the coupon label
    /// ("s_beauty_coupon_with_count" with the count when offered).</summary>
    public bool OpenBill()
    {
        if (OpenBillDialog == null) return false;
        var rows = BuildBillRows();
        if (rows == null) return false;
        int coupons = GetCouponCount(true);
        bool offered = coupons != 0 && GetSalePrice((uint)GetTotalPrice()) != 0;
        string name = GetCouponName();
        string label = offered ? ClientFormat.Format(Model.Tables.Common("s_beauty_coupon_with_count"), name, coupons) : name;
        OpenBillDialog(rows with { CouponOffered = offered, CouponLabel = label });
        return true;
    }

    /// <summary>The bill dialog's answer (OnMessage @0x1419aca80): m_10 is the coupon check; result 0 clears the selection and pays.</summary>
    public void OnBillAnswer(int result, bool useCoupon)
    {
        UseCoupon = useCoupon;
        if (result == 0)
        {
            ClearSelected();
            TryPay();
        }
    }

    // ---- paying ------------------------------------------------------------------------------------------------------

    /// <summary>FUN_1419af980 (@0x1419af980): an empty basket is fine; a basket that cannot be paid shows the fee's "not enough" message; with
    /// the coupon checked and fewer coupons than items the rest is asked first (common string "s_beauty_msg_ask_coupon_and_merat_confirm");
    /// else the basket is sent.</summary>
    public bool TryPay()
    {
        if (Customize == null) return false;
        if (Basket.Count == 0) return true;
        var fee = GetFee();
        if (!CanPayBasket(out int coupons)) { NotEnough?.Invoke(fee); return false; }
        FreeTries = coupons;
        int count = Basket.Count;
        if (UseCoupon && coupons < count)
        {
            uint price = (uint)((count - coupons) * (long)GetSalePrice(GetPricePerItem()));
            string text = ClientFormat.Format(Model.Tables.Common("s_beauty_msg_ask_coupon_and_merat_confirm"), count, GetCouponName(), coupons, FeePriceText?.Invoke(fee, price) ?? "");
            ShowData(MessageBoxQueue.CreateWithCallback(text, 1, (button, _) => { if (button == 0) SendBasket(); return true; }));
            return true;
        }
        SendBasket();
        return true;
    }

    /// <summary>UseFreeTry (IItemCustomizeEventListener, @0x140cd5950): -1 is unlimited (then the coupon check); else one try is used.</summary>
    int UseFreeTry()
    {
        if (FreeTries == -1) return UseCoupon ? 1 : 0;
        int old = FreeTries--;
        FreeTries = Math.Max(0, FreeTries);
        return old > 0 ? 1 : 0;
    }

    /// <summary>FUN_1419b0700 (@0x1419b0700): Beauty mode 0x16 with the basket's dyed items; the request count is pending and the movie waits.</summary>
    public void SendBasket()
    {
        var c = Customize;
        if (c == null || Pending > 0) return;   // a request is out: a second click or Enter must not pay twice
        var items = new List<BeautyColorItem>();
        foreach (var b in Basket)
        {
            var it = c.GetModifiedAndSelect(b.Uid);
            if (it == null) continue;
            items.Add(it with { ShopFlag = ListenerShopId != 0, FreeTry = UseFreeTry() > 0 });
        }
        Send(new BeautyColoringRequest(items.ToArray()));
        AddPendingRequests(items.Count);
        SetInputEnabled(false);
    }

    /// <summary>AddPendingRequests (@0x1419b1f50).</summary>
    public void AddPendingRequests(int delta)
    {
        Pending += delta;
        if (Pending < 0) Pending = 0;
        Dyeing = Pending > 0;
    }

    /// <summary>OnDyeFailed (@0x1419af8d0, uiitemcoloringdialog.cpp:852-860): nothing is out any more; the edit is put back and
    /// the movie takes input again. The basket goes out as one request and a refusal answers all of it at once, so every item
    /// counted for it is dropped. The client takes one off here, but its send (@0x1419b0700, :1044) never asks for the count;
    /// <see cref="SendBasket"/> does, against paying twice, and a rest of the count would keep the pay button dead.</summary>
    public void OnDyeFailed()
    {
        AddPendingRequests(-Pending);
        var c = Customize;
        if (c == null) return;
        c.RestoreAll();
        SetInputEnabled(true);
    }

    /// <summary>OnDyeApplied (@0x1419af840, uiitemcoloringdialog.cpp:837-848) + FUN_1419af750 (@0x1419af750, :820-833):
    /// refreshes the fee, re-enables movie input, enters state 0xe with sub 0x53 (Equip_Change_Shoes_A) and plays customizing_Finish.</summary>
    public bool OnDyeApplied()
    {
        Dyeing = false;
        RefreshBasketState();
        SetInputEnabled(true);
        EnsurePoseSub?.Invoke(WaitingSelectState.SubShoes);
        PlayDyeAppliedEffect?.Invoke();
        return true;
    }

    /// <summary>vfunc_24 (@0x1419adf80), the item-event listener: a dyed item leaves the basket; the last one ends the dye.</summary>
    public void OnItemDyed(int itemId)
    {
        if (Host?.Entity == null || Closing) return;
        Customize?.SyncItemById(itemId);   // Customize::vfunc_24 (@0x140cd3c60, customize.cpp:2201) runs before UIItemColoringDialog::vfunc_24
        if (RemoveBasketItem(itemId) != null) AddPendingRequests(-1);
        Host.Invoke(Host.Entity, "removeBasketItem", itemId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (Basket.Count == 0) OnDyeApplied();
    }

    // ---- leaving ------------------------------------------------------------------------------------------------------

    /// <summary>FUN_1419ae940 (@0x1419ae940): the edit is put back and the page is left (the field camera and the sub scene 0x620001d are the host's).</summary>
    public bool Leave()
    {
        if (Customize == null) return false;
        Customize.RestoreAll();
        Left?.Invoke();
        return true;
    }

    /// <summary>RequestClose (@0x1419ae9f0): with the save button on, ask (common string 0x271); else leave.</summary>
    public void RequestClose()
    {
        if (IsSaveEnabled())
            ShowData(MessageBoxQueue.CreateWithCallback(Model.Tables.Common(0x271), 1, (button, _) => { if (button == 0) Leave(); return true; }));
        else Leave();
    }

    /// <summary>UIItemColoringDialog::OnActiveMyCodiTabChanged (@0x1419addc0, uiitemcoloringdialog.cpp:561-575):
    /// on timed outfit tab expiry prompts s_beauty_msg_restart_by_expired_codi (OK -> Restart);
    /// on activation restarts when idle or leaves when a dye send is in flight.</summary>
    public void OnActiveMyCodiTabChanged(bool active)
    {
        if (Host?.Entity == null || Customize == null) return;
        if (!active)
            ShowData(MessageBoxQueue.CreateWithCallback(Model.Tables.Common("s_beauty_msg_restart_by_expired_codi"), 0,
                (button, _) => button == 0 ? Restart() : true));
        else if (!Dyeing) Restart();
        else Leave();
    }

    /// <summary>Restart (@0x1419b1b50, uiitemcoloringdialog.cpp:1244-1263): while a dye is pending shows a notice;
    /// else restores listed/basket edits, rebuilds clones via SyncEquipment (FUN_140cd3820), restores, and rebuilds items.</summary>
    public bool Restart()
    {
        var c = Customize;
        if (Host?.Entity == null || c == null) return true;
        if (Dyeing) { NoticeText?.Invoke(Model.Tables.Common("s_beauty_msg_wait_by_expired_codi")); return false; }
        CloseBillDialog?.Invoke();
        foreach (var b in Basket) c.RestoreUid(b.Uid);
        foreach (var uid in Listed) c.RestoreUid(uid);
        c.RestoreUid(c.EditItemUid);
        c.SelectUid(0);
        c.SyncEquipment();      // Customize::FUN_140cd3820 -> RebuildEquipment (uiitemcoloringdialog.cpp:1257)
        c.RestoreAll();         // FUN_140f014f0 (uiitemcoloringdialog.cpp:1258)
        ClearBasket();
        RefreshBasketState();
        BuildItems();
        return true;
    }

    // ---- movie callbacks (vfunc_28 @0x1419acfb0) -----------------------------------------------------------------------

    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onchangeitem":
                // uiitemcoloringdialog.cpp:434-440: the first string argument is skipped (FUN_1422b8d30); uid is args[1], index args[2].
                if (args.Length >= 3)
                {
                    long.TryParse(Rt.ToString(args[1]), out long uid);
                    SelectItem(uid, (int)Rt.ToNumber(args[2]));
                    return true;
                }
                break;
            case "onchangeinvaliditemindex":
                if (args.Length >= 1) SelectedIndex = -1;
                break;
            case "onchangecolor":
                if (args.Length >= 3)
                {
                    uint color = (uint)Rt.ToNumber(Host.Get(args[2], "colorSN"));
                    uint palette = (uint)Rt.ToNumber(Host.Get(args[2], "paletteID"));
                    PaletteColor = (palette, color);
                    PreviewPaletteColor(palette, color);
                    RefreshButtons();
                }
                return true;
            case "onchangedetailcolor":
                if (args.Length >= 6)
                {
                    PaletteColor = default;
                    int palette = (int)Rt.ToUint32(args[0]);
                    int type = Rt.ToUint32(args[1]) == 0 ? 0 : 2;       // FUN_140f024e0 (uibeautyshopstyledialog.cpp:655-665)
                    string tip = ClientFormat.Format(Model?.Tables?.Common("s_beauty_tooltip_color") ?? "",
                        Rt.ToUint32(args[2]), Rt.ToUint32(args[3]), Rt.ToUint32(args[4]));
                    Host.Set(args[5], "colorTooltip", tip);
                    PreviewDetailColor(palette, type);
                    RefreshButtons();
                }
                return true;
            case "onclickaddbasket":
                if (args.Length >= 1 && Customize != null && int.TryParse(Rt.ToString(args[0]), out int add))
                    if (AddCurrentItemToBasket(add) != null) RefreshBasketState();
                return true;
            case "onclicksubbasket":
                if (args.Length >= 1 && Customize != null && int.TryParse(Rt.ToString(args[0]), out int sub))
                    if (RemoveBasketItem(sub) != null) RefreshBasketState();
                return true;
            case "onclicksave":
                if (!AskChangeItem(0, -1, "clickSave")) OpenBill();
                return true;
            case "onclickreset":
                if (Customize is { } c)
                {
                    c.RestoreUid(c.EditItemUid);
                    var data = ResetItemData != null ? ResetItemData() : DefaultResetItemData();
                    if (data != null) Host.Invoke(Host.Entity, "buildResetItem", data);
                }
                return true;
            case "onclickclose": RequestClose(); return true;
        }
        return false;
    }

    // ---- user data (vfunc_45 @0x1419ada20) ------------------------------------------------------------------------------

    /// <summary>vfunc_45 (@0x1419ada20, uiitemcoloringdialog.cpp:521-538): getTooltipFee returns BuildBillRows as an ASArray
    /// of { category, detail, strPrice } for ItemColoringDialog.onRollOverFee; getTooltipColor builds the palette swatch
    /// tooltip via FUN_140f01670 / FUN_140f01800 (uibeautyshopstyledialog.cpp:538-599).</summary>
    public override object GetUserValue(string name, object[] args)
    {
        if (string.Equals(name, "getTooltipFee", StringComparison.OrdinalIgnoreCase))
        {
            if (Host?.RT == null) return null;
            var bill = BuildBillRows();
            if (bill == null) return new AsArray(Host.RT);
            var row = Host.Obj(("category", bill.Category), ("detail", bill.Detail), ("strPrice", bill.PriceText));
            return new AsArray(Host.RT, new List<object>(1) { row });
        }
        if (string.Equals(name, "getTooltipColor", StringComparison.OrdinalIgnoreCase))
            return BuildColorTooltip(args);
        return null;
    }

    /// <summary>UIItemColoringDialog::vfunc_45 getTooltipColor (uiitemcoloringdialog.cpp:528-537) -> FUN_140f01670
    /// (uibeautyshopstyledialog.cpp:538-548).</summary>
    AsTooltip BuildColorTooltip(object[] args)
    {
        if (Customize == null || !Customize.HasEditItem || args is not { Length: >= 5 } || Host == null) return null;
        uint r = Rt.ToUint32(args[0]);
        uint g = Rt.ToUint32(args[1]);
        uint b = Rt.ToUint32(args[2]);
        object data = args[4];
        int palette = data != null ? (int)Rt.ToUint32(Host.Get(data, "paletteID")) : 0;
        int sn = data != null ? (int)Rt.ToUint32(Host.Get(data, "colorSN")) : 0;
        return ItemColoringPayload.BuildColorTooltip(Model?.Tables, Model?.Tables?.ColorPalettes,
            r, g, b, palette, sn, IsFeatureEnabled, IsAchieveLocked, IsPaletteColorLocked, Model?.RequireAchieveText);
    }
}
