using System.Globalization;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;

namespace Ms2.Ui.Hud;

/// <summary>
/// UICashShopDialog (client/ms2/uicashshopdialog.cpp, @0x141033360-0x141039da0, UI id 0x4ebc, movie uicashshopdialog,
/// type name "CashShopDialog"): sends Balance (1), SaleProducts (0) and InventoryPage(1) (5) on load, renders cash
/// balance (m_cash), sale products (m_saleProduct), basket (m_basketProduct), and inventory pagination
/// (m_btnPrev, m_btnNext, m_page). External real-money charge/unlock flows stay no-ops showing the client's notice.
/// Buying goes through the market bill dialog (OpenBillDialog, :775): its buy sends Cash mode 2 for the first product and
/// keeps the rest waiting for the buy results (OnBuy :1058, OnBuyResult :647); its gift confirms and sends mode 3
/// (OnGift :1126, FUN_141039e80 :1311). The basket (onBasket, onBuyBasketAll), the chat link (OnUseLink) and the two ad
/// banners (BuildBanners :700, onBannerL / onBannerR, OnBannerClick :680) are the movie's other callbacks.
/// The cash inventory page (S5, KR) rebuilds the m_inven bag of <see cref="InventoryPageSize"/> CashInventorySlot rows
/// (vfunc_15, :451-458) with new-item marks (<see cref="IsProductShown"/>, :297-322, cashinventorybag.cpp:262-264, :1044);
/// a slot's double or right click asks to move the row to the bag (pickup box with retraction flag, FUN_140b0d440) or opens
/// item preview when <see cref="PreviewAction"/> is held (MS2DragSlot::vfunc_16, ms2dragslot.cpp:46-56); pickup yes sends
/// Cash mode 7 and retraction confirms via box 0xa58 then sends Cash mode 4 (OnMessage, :485-527; FUN_141039da0, :1296-1309);
/// each received gift not yet accepted gets an accept box that sends mode 6 (FUN_141037360 :929, FUN_141039d30 :1285).
/// CanReceiveItem (@0x141037cd0, :1003-1024) checks maxed inventory-tab expansions (0xa5b) and maxed character-slot
/// expansions (0xa5c) via <see cref="CanReceiveItem"/> and <see cref="ReceiveBlock"/>; both gift accept and gift confirm
/// boxes carry their item slot via <see cref="MessageBoxData.SetItemEntry"/>.
/// </summary>
public sealed class CashShopDialogController : UiController, IMessageBoxListener
{
    public const int UiId = 0x4ebc;
    public const int ClosedBoxStringId = 0xa69;     // s_cashshop_err_closed (uigamemenudialog.cpp:1807)
    public const int LackBalanceStringId = 0xa5e;   // s_cashshop_lack_balance
    public const int InventoryPageSize = 30;        // 0x1e slots per cash inventory page (uicashshopdialog.cpp:815)
    public const int BasketAskStringId = 0xa5f;     // onBasket's box (uicashshopdialog.cpp:578)
    public const int GiftConfirmStringId = 0xa67;   // OnGift's confirm text (:1171)
    public const int GiftNoNameStringId = 0xa6d;    // OnGift without a recipient (:1129)
    public const int GiftBlockedStringId = 0xd56;   // OnGift with feature 0x111 and an unverified account (:1136)
    public const int GiftAccountFeature = 0x111;
    public const int ProductLinkStringId = 0xabf;   // FUN_140d2da30's link text (chatlinkhelpers.cpp:675)
    public const int BannerUgcKind = 0xcb;          // BuildBanners' download kind (:715)
    public const string LackBalanceAskKey = "s_cashshop_lack_balance_ask";  // FUN_141039a90 (:1246)
    public const int PickupStringId = 0xa56;        // FUN_140b0d440's box text (cashinventorybag.cpp:1074)
    public const int PickupRefundStringId = 0xa57;  // the same box of a refundable product (m_n50)
    public const int RetractionConfirmStringId = 0xa58; // OnMessage "retraction" confirm box (uicashshopdialog.cpp:516)
    public const int PickupBoxType = 0x1d;
    public const int GiftAcceptStringId = 0xa66;    // FUN_141037360's box text (uicashshopdialog.cpp:934)
    public const int GiftAcceptBoxType = 0x11;
    public const int ReceiveExpandInvenMaxStringId = 0xa5b;   // CanReceiveItem (@0x141037cd0, uicashshopdialog.cpp:1015)
    public const int ReceiveExpandCharSlotMaxStringId = 0xa5c; // CanReceiveItem (@0x141037cd0, uicashshopdialog.cpp:1020)
    public const int UseDoubleClickStringId = 0xa5d; // CashInventorySlot::vfunc_0's SetEnableUseDbClick (cashinventorybag.cpp:1030)
    /// <summary>CashInventorySlot::vfunc_8 (cashinventorybag.cpp:1040): ASSlot(2).FUN_1409c3860(item, player, 1).</summary>
    public const int InventoryIconType = 1;
    /// <summary>CashInventorySlot::vfunc_0: ASTooltip(player, 0x20, 2).</summary>
    public const int InventoryTooltipFlags = 0x20;
    /// <summary>The preview action (MS2DragSlot::vfunc_19, ms2dragslot.cpp:60).</summary>
    public const int PreviewAction = 0x49406;
    const string PickupTag = "pickup";
    const string RetractionTag = "retraction";

    public override string Movie => "uicashshopdialog";
    protected override bool TweenEnabled => true;   // UICashShopDialog ctor: SetTweenEnabled(1) (uicashshopdialog.cpp:342)
    protected override string EntityMethod => "alignment";
    /// <summary>GetTypeName (@0x141033660, uicashshopdialog.cpp:359).</summary>
    public override string TypeName => "CashShopDialog";

    readonly CashMarketState state;
    readonly List<int> basket = new();
    readonly List<int> waiting = new();
    /// <summary>A mode 2 was sent and its result has not come yet: no other buy is sent until it does.</summary>
    bool buyInFlight;
    readonly Dictionary<string, Banner> banners = new(StringComparer.Ordinal);
    readonly List<string> invSlots = new();
    /// <summary>UICashShopDialog::CategoryFilter (uicashshopdialog.cpp:297-322): visited pages and previously seen product serials.</summary>
    readonly HashSet<int> shownPages = new();
    readonly HashSet<int> shownProductSerials = new();
    BannerImages imagesSubscribed;
    bool subscribed;
    int cash;
    int page = 1;
    // Resolved once per open (OnLoadComplete), cleared on unload: direct children of Entity (GetChild<T>) and nested
    // descendants under m_salePage / m_basketPage (Unk_CashChildFinder::FUN_14103a9d0, uicashshopdialog.cpp:1406-1426).
    object cashField, invenList, btnNext, btnPrev, pageField;
    object saleProductList, basketProductList;
    readonly object[] emptyClips = new object[3];

    public CashShopDialogController(CashMarketState state)
    {
        this.state = state;
        Region = () => state.Region();
        Unloaded += OnUnloaded;
    }

    public CashMarketState State => state;
    public int Page => page;
    public int Cash => cash;
    public IReadOnlyList<int> Basket => basket;
    /// <summary>m_waiting: the products a bill bought after its first one, each sent on the next buy result.</summary>
    public IReadOnlyList<int> Waiting => waiting;
    bool Loaded => Host?.Entity != null && !IsClosed;

    /// <summary>Sends outbound Cash requests (modes 0, 1, 5, etc.).</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>Shows a client message box by string common id (e.g. 0xa69 closed, 0xa5e lack balance).</summary>
    public Action<int> ShowBoxId = _ => { };
    /// <summary>"s_cashshop_buy_success".</summary>
    public const int BuySuccessStringId = 0xa60;
    /// <summary>Current server time (Unix seconds) for filtering expired sale products.</summary>
    public Func<long> ServerTime = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>FUN_140d73c60: shows a built message box.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>FUN_14151f200 (uicashshopdialog.cpp:490): closes the answered message box before opening a follow-up box.</summary>
    public Action NextBox = MessageBoxQueue.Next;
    /// <summary>GetStringCommon / GetStringCommonByKey.</summary>
    public Func<int, string> TextId = MessageBoxData.Common;
    public Func<string, string> TextKey = k => MessageBoxData.CommonByKey(k) ?? "";
    /// <summary>FindMarketBillDialog(0x4f17)->SetParam, then OpenDialog(0x4f17).</summary>
    public Action<MarketBillParam> OpenMarketBill = _ => { };
    /// <summary>FUN_1418fe1c0: a "link" banner's page in the web browser.</summary>
    public Action<string> OpenUrl = _ => { };
    /// <summary>FUN_141a24fb0 on the chat log (m_pLog): the product link in the chat input.</summary>
    public Action<string> PostLink = _ => { };
    /// <summary>CAdBannerManagerCli::FUN_14096b540(1): the running cash shop banners.</summary>
    public Func<IReadOnlyList<AdBannerData>> CashBanners = () => Array.Empty<AdBannerData>();
    /// <summary>The bounded banner downloader (FUN_14102a0b0); null shows no banner images.</summary>
    public BannerImages Images;
    /// <summary>CFeatureManager::IsFeatureEnabled.</summary>
    public Func<int, bool> FeatureEnabled = _ => false;
    /// <summary>DAT_143ab2943, the account's verification state (7 = verified).</summary>
    public Func<int> AccountState = () => 7;
    /// <summary>DAT_143ab0248, the client region (0 KR, the state's by default): SendCashMode3 sends only when
    /// CashRegionSelectA is set (region 0); the inventory page rebuilds the bag in KR only (IsRegionKR, S5 :862).</summary>
    public Func<int> Region;
    /// <summary>GetKeyState(VK_SHIFT): a held Shift makes a slot's double click do nothing (NotifyDragSlot::SlotUse).</summary>
    public Func<bool> ShiftHeld = () => false;
    /// <summary>CKeyTable::IsActionKeyDown.</summary>
    public Func<int, bool> ActionKeyDown = _ => false;
    /// <summary>ItemPreviewMgr::IsHudOn (ms2dragslot.cpp:53): whether the preview cursor HUD is active.</summary>
    public Func<bool> PreviewHudOn = () => true;
    /// <summary>ItemPreviewMgr::OpenPreview(item, 0) (ms2dragslot.cpp:54): opens preview for a cash inventory slot item.</summary>
    public Action<Item> PreviewItem = _ => { };
    /// <summary>CBanTextChecker::FUN_140226260: the error text of a banned gift message, null when allowed.</summary>
    public Func<string, string> BanText = _ => null;
    /// <summary>CanReceiveItem (@0x141037cd0): the refusal's string id (0 = can receive) and inventory tab (-1 = none).</summary>
    public Func<int, (int Reason, int Tab)> ReceiveBlock = _ => (0, -1);
    /// <summary>CStringTable::GetInventoryTabName.</summary>
    public Func<int, string> TabName = _ => "";

    sealed class Banner
    {
        public string Image = "", Type = "", Value = "", Path = "";
    }

    /// <summary>OnLoadComplete (@0x141033970, uicashshopdialog.cpp:413): resolves children once, resets balance/page and sends modes 1, 0, 5(1).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        ResolveChildren();
        Subscribe();
        BuildBanners(CashBanners());
        cash = 0;
        page = 1;
        UpdatePageControls();
        RefreshBasket();
        Send(CashRequest.Balance());
        Send(CashRequest.SaleProducts());
        Send(CashRequest.InventoryPage(page));
    }

    /// <summary>
    /// Unk_CashChildFinder::FUN_14103a9d0 (@0x14103a9d0, uicashshopdialog.cpp:1406-1426) and Unk_Finder::FindTextField
    /// (@0x140d01e20, unit_140cff310_gfxutilwrappers.cpp:650-684): checks direct child first, then depth-first under Entity.
    /// </summary>
    object FindChild(string name) =>
        Host.Child(name) ?? Host.FindNamed(name, Host.Entity as AsDisplayObject);

    void ResolveChildren()
    {
        cashField = Host.Child("m_cash");
        invenList = Host.Child("m_inven");
        btnNext = Host.Child("m_btnNext");
        btnPrev = Host.Child("m_btnPrev");
        pageField = Host.Child("m_page");
        saleProductList = FindChild("m_saleProduct");
        basketProductList = FindChild("m_basketProduct");
        emptyClips[0] = FindChild("empty1");
        emptyClips[1] = FindChild("empty2");
        emptyClips[2] = FindChild("empty3");
    }

    void ClearChildren()
    {
        cashField = null;
        invenList = null;
        btnNext = null;
        btnPrev = null;
        pageField = null;
        saleProductList = null;
        basketProductList = null;
        Array.Clear(emptyClips);
    }

    void Subscribe()
    {
        if (subscribed) return;
        subscribed = true;
        state.SaleListChanged += OnSaleListChanged;
        state.BalanceChanged += OnBalanceChanged;
        state.InventoryPageChanged += OnInventoryPageChanged;
        state.BuySucceeded += OnBuySucceeded;
        state.BuyFailed += OnBuyFailed;
    }

    void OnUnloaded()
    {
        pendingBillProduct = null;
        ResetWaiting();
        ClearChildren();
        if (imagesSubscribed != null) imagesSubscribed.Ready -= OnBannerImage;
        imagesSubscribed = null;
        if (!subscribed) return;
        subscribed = false;
        state.SaleListChanged -= OnSaleListChanged;
        state.BalanceChanged -= OnBalanceChanged;
        state.InventoryPageChanged -= OnInventoryPageChanged;
        state.BuySucceeded -= OnBuySucceeded;
        state.BuyFailed -= OnBuyFailed;
        ClearShownFilter();
        ClearInventoryBag();
    }

    /// <summary>UICashShopDialog::vfunc_67 (uicashshopdialog.cpp:375-381): UIDialog's close, CategoryFilter::FUN_141033200,
    /// then the bag unregistered and cleared (FUN_140b05680) at once, before the close tween ends. The bill's waiting
    /// products are dropped too: no buy is sent for a closed dialog.</summary>
    public override void Close()
    {
        ResetWaiting();
        base.Close();
        ClearShownFilter();
        ClearInventoryBag();
    }

    /// <summary>CategoryFilter::FUN_141033200 (uicashshopdialog.cpp:297): clears visited pages and seen product serials.</summary>
    void ClearShownFilter()
    {
        shownPages.Clear();
        shownProductSerials.Clear();
    }

    /// <summary>CategoryFilter::FUN_141033240 (uicashshopdialog.cpp:304-312): marks the page visited and records all current row serials.</summary>
    void MarkPageShown(int category)
    {
        shownPages.Add(category);
        foreach (var row in state.InventoryProducts) shownProductSerials.Add(row.Serial);
    }

    /// <summary>IsProductShown (@0x141034dc0, uicashshopdialog.cpp:634 -> CategoryFilter::FUN_141033300 :315-322):
    /// returns 1 if the current page was already visited and this product serial was not yet seen (new-item mark).</summary>
    public int IsProductShown(int serial) => shownPages.Contains(page) && !shownProductSerials.Contains(serial) ? 1 : 0;

    void ResetWaiting()
    {
        waiting.Clear();
        buyInFlight = false;
    }

    /// <summary>A failed buy ends the bill: its waiting products are not bought (OnBuyResult, uicashshopdialog.cpp:648-664,
    /// chains only on success).</summary>
    void OnBuyFailed() => ResetWaiting();

    void OnSaleListChanged()
    {
        if (Loaded) RefreshSaleProducts();
        if (pendingBillProduct is int product && Loaded && !CloseAsked)
        {
            pendingBillProduct = null;
            OpenBillDialog("OnUserBillDialog", new[] { product }, false);
        }
    }

    void OnBalanceChanged(int amount)
    {
        cash = amount;
        if (Loaded && cashField != null)
            Host.Set(cashField, "text", amount.ToString("#,0", CultureInfo.InvariantCulture));
    }

    void OnInventoryPageChanged(int newPage)
    {
        page = newPage;
        if (!Loaded || CloseAsked) return;
        UpdatePageControls();
        // FUN_140b08760 (cashinventorybag.cpp:862): IsRegionKR -> SetCategory(page), whose dirty flag 2 the next frame's
        // vfunc_15 (uicashshopdialog.cpp:451-458) takes: the bag rebuilt for the page, then the gift accept boxes.
        if (Region() == 0) RebuildInventoryBag();
    }

    // ---- the cash inventory bag (cashinventorybag.cpp) ----------------------------------------------------------------

    /// <summary>The bag slot names, "CashShopDialog.&lt;row&gt;".</summary>
    public IReadOnlyList<string> InventorySlots => invSlots;

    /// <summary>vfunc_15's dirty 2 (uicashshopdialog.cpp:451-458), with the m_inven list present: FUN_140b05680 (the old bag's
    /// slots cleared, its binding gone), CreateCashInventoryBag(type name, page) of 0x1e slots (:212) whose vfunc_16 (:251)
    /// makes a CashInventorySlot per page row (CItem of the row's item id and rank, :990), the list's bagId, then
    /// <see cref="ShowGiftAcceptBoxes"/>.</summary>
    public void RebuildInventoryBag()
    {
        if (!Loaded || CloseAsked || invenList is not { } list) return;
        ClearInventoryBag();
        var rows = state.InventoryProducts;
        for (int i = 0; i < rows.Count && i < InventoryPageSize; i++)
        {
            string name = string.Create(CultureInfo.InvariantCulture, $"{TypeName}.{i}");
            var item = Item.Create(Model.Tables.Items, rows[i].Data.ItemId, rows[i].Data.ItemRank);
            Model.ItemSlots[name] = new ItemInfoSlot(name, item, i, InventoryIconType, InventoryTooltipFlags)
            {
                ItemNew = IsProductShown(rows[i].Serial), // CashInventoryBag::vfunc_16 (:262-264) -> CashInventorySlot::vfunc_8 (:1044)
            };
            invSlots.Add(name);
        }
        Host.Set(list, "bagId", TypeName);
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
        MarkPageShown(page); // uicashshopdialog.cpp:457
        ShowGiftAcceptBoxes();
    }

    /// <summary>
    /// FUN_140b05680 (cashinventorybag.cpp:228-229): the bag's slots cleared (DragSlotBag::ClearSlots), then the binding
    /// unregistered; called on a dirty 2 refresh before the bag is made again (uicashshopdialog.cpp:454) and on close (:380).
    /// </summary>
    void ClearInventoryBag()
    {
        if (Host?.Model is { } m) foreach (var n in invSlots) m.UnregisterItemSlot(n);
        invSlots.Clear();
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag) =>
        bag == TypeName ? new List<string>(invSlots) : base.GetBagSlotBindings(bag);

    /// <summary>CashInventorySlot::vfunc_0 (cashinventorybag.cpp:1024): the item tooltip (flags 0x20) with the double click
    /// text 0xa5d.</summary>
    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (name != null && invSlots.Contains(name) && Model.ItemSlots.TryGetValue(name, out var slot) && slot.Item != null)
        {
            var tip = new ItemTooltip(Model, InventoryTooltipFlags) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
            if (!tip.Fill(slot.Item)) return null;
            tip.SetEnableUseDbClick(TextId(UseDoubleClickStringId) ?? "");
            return tip.Data;
        }
        return base.GetSlotTooltip(name);
    }

    /// <summary>NotifyDragSlot::SlotUse (notifydragslot.cpp:33) of a bag slot: button 0 (the double click) is vfunc_13 unless
    /// Shift is held; button 1 (the right click) opens item preview with action 0x49406 held (MS2DragSlot::vfunc_16,
    /// ms2dragslot.cpp:46-56), else vfunc_14. vfunc_13 and vfunc_14 are both <see cref="AskPickup"/> (cashinventorybag.cpp:1010-1020).</summary>
    bool SlotUse(object[] args)
    {
        if (!Loaded || CloseAsked) return false;
        int i = args.Length > 0 ? invSlots.IndexOf(Rt.ToString(args[0])) : -1;
        if (i < 0) return false;
        int button = args.Length > 1 ? InventoryController.ArgInt(args[1]) : 0;
        if (button == 0) { if (!ShiftHeld()) AskPickup(i); }
        else if (button == 1)
        {
            if (ActionKeyDown(PreviewAction))
            {
                if (Model.ItemSlots.TryGetValue(invSlots[i], out var slot) && slot.Item is { } item && PreviewHudOn())
                    PreviewItem(item);
            }
            else AskPickup(i);
        }
        return true;
    }

    /// <summary>FUN_140b0d440 (cashinventorybag.cpp:1066): a slot with an item and its page row asks, in box type 0x1d with
    /// the shop as listener and the tag "pickup:{serial},{sub id}", text 0xa57 for a refundable product else 0xa56,
    /// SetRetraction(CanRefund != 0 &amp;&amp; SenderName empty), the item entry and yes/no.</summary>
    public MessageBoxData AskPickup(int index)
    {
        if (index < 0 || index >= invSlots.Count || !Model.ItemSlots.TryGetValue(invSlots[index], out var slot) || slot.Item is not { } item)
            return null;
        var row = state.InventoryProductAt(index);
        if (row == null) return null;
        string tag = string.Create(CultureInfo.InvariantCulture, $"{PickupTag}:{row.Serial},{(uint)row.SubId}");
        var box = MessageBoxQueue.Create(PickupBoxType, TextId(row.Data.CanRefund != 0 ? PickupRefundStringId : PickupStringId) ?? "", this, tag);
        box.SetRetraction(row.Data.CanRefund != 0 && string.IsNullOrEmpty(row.SenderName) ? 1 : 0);
        box.SetItemEntry(item, new ItemTooltip(Model, 0).Name(item), 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);
        box.SetButtonPreset(1);
        ShowBox(box);
        return box;
    }

    /// <summary>OnMessage (@0x141033e40, uicashshopdialog.cpp:485-527): a yes splits the tag on ":" into exactly 2 parts and
    /// splits the payload on "," into exactly 2 (else unanswered); "pickup" sends Cash mode 7 (flag 0), "retraction" opens
    /// confirm box 0xa58 whose yes sends Cash mode 4 via <see cref="OnRetractionConfirm"/> (FUN_141039da0, :1296-1309).</summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        NextBox?.Invoke();
        if (button != 0) return true;
        var parts = (tag ?? "").Split(':');
        if (parts.Length != 2) return false;
        if (tag.Contains(PickupTag, StringComparison.Ordinal))
        {
            var values = parts[1].Split(',');
            if (values.Length != 2) return false;
            int serial = MessageBoxData.WToI(values[0]);
            int subId = (int)ParseUInt(values[1]);
            if (state.FindInventoryProduct(serial, subId) != null) Send(CashRequest.Pickup(serial, subId, 1, 0));
        }
        else if (tag.Contains(RetractionTag, StringComparison.Ordinal))
        {
            var values = parts[1].Split(',');
            if (values.Length != 2) return false;
            int serial = MessageBoxData.WToI(values[0]);
            uint subId = ParseUInt(values[1]);
            var box = MessageBoxQueue.Create(1, TextId(RetractionConfirmStringId) ?? "", null, "");
            box.Append(serial);
            box.Append(subId);
            box.Callback = OnRetractionConfirm;
            ShowBox(box);
        }
        return true;
    }

    /// <summary>FUN_141039da0 (@0x141039da0, uicashshopdialog.cpp:1296-1309): confirms refund/retraction and sends Cash mode 4
    /// (SendCashMode4, cashinventorybag.cpp:372: KR only via CashRegionSelectB).</summary>
    bool OnRetractionConfirm(int button, MessageBoxData data)
    {
        if (button != 0) return true;
        int serial = data.ArgInt(0, 0);
        int subId = (int)data.ArgUInt(1, 0);
        if (state.FindInventoryProduct(serial, subId) is { } row)
        {
            if (row.Data.CanRefund == 0) return false;
            if (Region() == 0) Send(CashRequest.Refund(serial, subId, 1));
        }
        return true;
    }

    /// <summary>FUN_140718200: wcstoul of the text, base 10 (0 without digits).</summary>
    static uint ParseUInt(string s)
    {
        int i = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        ulong v = 0;
        for (; i < s.Length && s[i] >= '0' && s[i] <= '9'; i++) v = Math.Min(v * 10 + (ulong)(s[i] - '0'), uint.MaxValue);
        return (uint)v;
    }

    /// <summary>FUN_141037360 (uicashshopdialog.cpp:929): each page row not yet accepted (m_nB8 0) with a sender gets box type
    /// 0x11 of FormatString(0xa66, sender, message) with the gift's item entry (count 1) and the row's serial and sub id as
    /// arguments; a row whose item cannot be made is skipped. Its yes sends Cash mode 6 (FUN_141039d30, :1285).</summary>
    public void ShowGiftAcceptBoxes()
    {
        foreach (var row in state.InventoryProducts)
        {
            if (row.Flags != 0 || string.IsNullOrEmpty(row.SenderName)) continue;
            var gift = Item.Create(Model.Tables.Items, row.Data.ItemId, 1);
            if (gift == null) continue;
            string text = ClientFormat.Format(TextId(GiftAcceptStringId) ?? "", Model.ShownName(row.SenderName), row.GiftMessage ?? "");
            var box = MessageBoxQueue.Create(GiftAcceptBoxType, text, null, "");
            gift.SetCountClamped(1);
            box.SetItemEntry(gift, new ItemTooltip(Model, 0).Name(gift), 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);
            box.Append(row.Serial);
            box.Append((uint)row.SubId);
            box.Callback = (b, d) =>
            {
                if (b == 0) Send(CashRequest.GiftAccept(d.ArgInt(0, 0), (int)d.ArgUInt(1, 0)));
                return true;
            };
            ShowBox(box);
        }
    }

    void OnBuySucceeded(IReadOnlyList<int> productIds)
    {
        // FUN_140b07490 (cashinventorybag.cpp:665-673): KR, no other product of the bill waits (FUN_1410356a0): "s_cashshop_buy_success"
        if (state.Region() == 0 && waiting.Count == 0) ShowBoxId(BuySuccessStringId);
        bool changed = false;
        foreach (int id in productIds)
            if (basket.Remove(id)) changed = true;
        if (changed && Loaded) RefreshBasket();
        if (!Loaded || CloseAsked)
        {
            ResetWaiting();
            return;
        }
        // OnBuyResult (uicashshopdialog.cpp:659-663): the next waiting product of the bill.
        if (waiting.Count > 0)
        {
            int next = waiting[0];
            waiting.RemoveAt(0);
            Send(CashRequest.Buy(next, 1));
        }
        else buyInFlight = false;
    }

    /// <summary>vfunc_28 (@0x141034350, uicashshopdialog.cpp:531).</summary>
    public override bool OnCallback(string method, object[] args)
    {
        if (base.OnCallback(method, args)) return true;
        if (method.Equals("notifySlotUse", StringComparison.OrdinalIgnoreCase)) return SlotUse(args);
        if (method.Equals("onPrevPage", StringComparison.OrdinalIgnoreCase))
        {
            if (page > 1) Send(CashRequest.InventoryPage(page - 1));
            return true;
        }
        if (method.Equals("onNextPage", StringComparison.OrdinalIgnoreCase))
        {
            Send(CashRequest.InventoryPage(page + 1));
            return true;
        }
        if (method.Equals("onChargeCash", StringComparison.OrdinalIgnoreCase))
        {
            // No real-money external payment page: stay a no-op with the client's closed cash shop notice.
            ShowBoxId(ClosedBoxStringId);
            return true;
        }
        if (method.Equals("onBuyProduct", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length == 0 || !int.TryParse(Rt.ToString(args[0]), out int productId)) return false;
            var product = state.FindSaleProduct(productId);
            if (product == null) return false;
            // uicashshopdialog.cpp:536-549: enough cash opens the bill (gift allowed), else the lack-balance ask.
            if (cash >= product.SalePrice) OpenBillDialog(method, new[] { productId }, true);
            else ShowLackBalanceAsk();
            return true;
        }
        if (method.Equals("OnUseLink", StringComparison.OrdinalIgnoreCase))
        {
            // :552-560, FUN_140d2cd80 (chatlinkhelpers.cpp:551): the product's link in the chat input.
            if (args.Length == 0 || !int.TryParse(Rt.ToString(args[0]), out int productId)) return false;
            var product = state.FindSaleProduct(productId);
            if (product == null) return false;
            PostLink(ProductLink(product));
            return true;
        }
        if (method.Equals("onBasket", StringComparison.OrdinalIgnoreCase))
        {
            // :573-584: a buyable product asks (box 0xa5f, type 1) before it goes in the basket.
            if (args.Length == 0) return true;
            int productId = MessageBoxData.WToI(Rt.ToString(args[0]));
            if (state.PendingCode(productId, ServerTime()) == 0)
            {
                var box = new MessageBoxData(1) { Msg = TextId(BasketAskStringId) ?? "", Callback = OnBasketBox };
                box.Append(productId);
                ShowBox(box);
            }
            return true;
        }
        if (method.Equals("onBuyBasketAll", StringComparison.OrdinalIgnoreCase))
        {
            // :597-613: the basket's comma separated ids in one bill, no gift.
            if (args.Length == 0) return true;
            var parts = (Rt.ToString(args[0]) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0)
            {
                var ids = new int[parts.Length];
                for (int i = 0; i < parts.Length; i++) ids[i] = MessageBoxData.WToI(parts[i]);
                OpenBillDialog(method, ids, false);
            }
            return true;
        }
        if (method.Equals("onBannerL", StringComparison.OrdinalIgnoreCase))
        {
            if (banners.TryGetValue("left", out var b)) OnBannerClick(b);   // :614-618
            return true;
        }
        if (method.Equals("onBannerR", StringComparison.OrdinalIgnoreCase))
        {
            if (banners.TryGetValue("right", out var b)) OnBannerClick(b);  // :619-623
            return true;
        }
        if (method.Equals("onClickRemoveBasketItem", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length > 0 && int.TryParse(Rt.ToString(args[0]), out int productId) && basket.Remove(productId))
                RefreshBasket();
            return true;
        }
        return false;
    }

    /// <summary>OnBannerClick (@0x1410350d0, uicashshopdialog.cpp:680): "link" opens the page, "product" the product's bill.</summary>
    void OnBannerClick(Banner b)
    {
        if (b.Type == "link")
        {
            if (BannerImages.IsAllowedUrl(b.Value)) OpenUrl(b.Value);
        }
        else if (b.Type == "product")
        {
            int productId = MessageBoxData.WToI(b.Value);
            if (state.FindSaleProduct(productId) == null) return;
            OpenBillDialog("OnClickBanner", new[] { productId }, true);
        }
    }

    /// <summary>
    /// BuildBanners (@0x141035260, uicashshopdialog.cpp:700): each running banner by its side ("left" / "right"), its image
    /// through the bounded downloader (kind 0xcb, FUN_14102a0b0); a cached image shows now, a downloaded one when it arrives
    /// (FUN_1410355e0 :725). A failed or refused download leaves the slot blank.
    /// </summary>
    void BuildBanners(IReadOnlyList<AdBannerData> records)
    {
        banners.Clear();
        if (records == null) return;
        foreach (var r in records)
        {
            if (r == null) continue;
            string key = r.TypeName ?? "";
            var b = new Banner { Image = r.Str40 ?? "", Type = r.Str30 ?? "", Value = r.Str38 ?? "" };
            banners[key] = b;
            if (Images == null || !BannerImages.IsAllowedUrl(b.Image)) continue;
            string path = Images.CachedPath(b.Image);
            if (path.Length == 0)
            {
                if (imagesSubscribed == null)
                {
                    imagesSubscribed = Images;
                    Images.Ready += OnBannerImage;
                }
                path = Images.Request(BannerUgcKind, b.Image);
            }
            if (path.Length > 0)
            {
                b.Path = path;
                ShowBanner(key);
            }
        }
    }

    /// <summary>FUN_1410355e0 (@0x1410355e0, uicashshopdialog.cpp:725): a downloaded image of a banner.</summary>
    void OnBannerImage(int kind, string url, string path)
    {
        if (kind != BannerUgcKind) return;
        foreach (var (key, b) in banners)
        {
            if (!string.Equals(b.Image, url, StringComparison.Ordinal)) continue;
            b.Path = path;
            if (Loaded) ShowBanner(key);
        }
    }

    /// <summary>ShowBanner (@0x1410398f0, uicashshopdialog.cpp:1232): setBannerL / setBannerR with the image path.</summary>
    void ShowBanner(string side)
    {
        if (Host?.Entity == null || string.IsNullOrEmpty(side) || !banners.TryGetValue(side, out var b)) return;
        Host.Invoke(Host.Entity, side.Equals("left", StringComparison.OrdinalIgnoreCase) ? "setBannerL" : "setBannerR", b.Path);
    }

    /// <summary>The path a banner side shows ("" = blank).</summary>
    public string BannerPath(string side) => banners.TryGetValue(side, out var b) ? b.Path : "";

    /// <summary>
    /// OpenBillDialog (@0x141035990, uicashshopdialog.cpp:775) and CreateBillParam (:1043): one row per listed product with
    /// item data (the item's slot at its rank, name, sale price, gift by m_n4c, pay type 0, product id), dialog 0x4ebc,
    /// currency 0, the buy (OnBuy) and gift (OnGift) callbacks.
    /// </summary>
    bool OpenBillDialog(string name, IReadOnlyList<int> ids, bool gift)
    {
        var param = new MarketBillParam { Type = 1, DialogId = UiId, Currency = 0, Gift = gift, Buy = OnBuy, GiftBuy = OnGift };
        // FUN_141039540 (uicashshopdialog.cpp:1206): the row's product by its id, the tooltip of an item id with flags 0x20
        param.Tooltip = (args, pa) => !IsClosed && MeratProductTooltip.BillRow(args, pa) is { } row && state.FindSaleProduct(row.SerialId) is { } sale
            ? ItemTooltip.ById(Model, 0x20, sale.Data.ItemId, sale.Data.ItemRank) : null;
        foreach (int id in ids)
        {
            var product = state.FindSaleProduct(id);
            if (product == null) continue;
            int itemId = product.Data.ItemId;
            var icon = new List<(string, object)>();
            if (!ItemSlot.BuildById(icon, itemId, product.Data.ItemRank, 0, Model)) continue;
            param.Rows.Add(new MarketBillRow
            {
                ItemId = itemId,
                Name = Model.Tables.ItemName(itemId) ?? "",
                Icon = icon,
                Price = product.SalePrice,
                PayType = 0,
                EnableGift = product.Data.CanGift == 1,
                SerialId = id,
            });
        }
        OpenMarketBill(param);
        return true;
    }

    /// <summary>FUN_141a16bb0 (uimessenger.cpp:2338): OpenBillDialog("OnUserBillDialog", {product}, false), a chat link's product.</summary>
    public bool OpenProductBill(int productId)
    {
        // The client's shop already holds its catalog; here the controller is created by the click and its SaleProducts reply
        // (sent on load) has not arrived yet, so the bill waits for the first list instead of opening with no rows.
        if (state.SaleProducts.Count == 0 && state.FindSaleProduct(productId) == null)
        {
            pendingBillProduct = productId;
            return true;
        }
        pendingBillProduct = null;
        return OpenBillDialog("OnUserBillDialog", new[] { productId }, false);
    }

    /// <summary>The chat link's product waiting for the first SaleProducts list (<see cref="OpenProductBill"/>).</summary>
    int? pendingBillProduct;

    static long CashTotal(IReadOnlyDictionary<int, long> pay) =>
        pay != null && pay.TryGetValue(0, out long v) ? v : 0;     // FUN_141037ea0 (:1027): the pay type 0 sum

    /// <summary>CItemTabNameTable::FindIndex / FUN_1402912d0 (commonfiles/commonutil.cpp:1278-1383): maps an inventory tab
    /// name (English or localized alias from <c>CItemTabNameTable::Init</c>, ExpandInven arg 1) to its 0..14 tab index, or -1.</summary>
    public static int InventoryTabByName(string name) => (name?.Trim().ToLowerInvariant()) switch
    {
        "game" or "equip" or "\uc7a5\ube44" => 0,                 // commonutil.cpp:1304 (equip)
        "skin" or "\uc2a4\ud0a8" => 1,                            // :1305 (skin)
        "summon" or "\uc18c\ud658" => 2,                          // :1306 (summon)
        "material" or "\uc7ac\ub8cc" => 3,                        // :1307 (material)
        "life" or "\uc0dd\ud65c" => 4,                            // :1308 (life)
        "quest" or "\ud018\uc2a4\ud2b8" => 5,                     // :1309 (quest)
        "gem" or "gemstone" or "\uc82c\uc2a4\ud1a4" => 6,         // :1311 (gemstone)
        "misc" or "etc" or "\uae30\ud0c0" => 7,                   // :1313 (misc)
        "mastery" or "\uc0dd\ud65c\uae30\uc220" => 8,             // :1314 (life skill / mastery)
        "pet" or "\ud3ab" => 9,                                   // :1315 (pet)
        "activeskill" or "\uc18c\ube44" => 10,                    // :1317 (consumable / activeskill)
        "coin" or "\ud654\ud3d0" => 11,                           // :1318 (currency / coin)
        "badge" or "\ubc30\uc9c0" => 12,                          // :1319 (badge)
        "lapenshard" or "\ub77c\ud39c\uc0e4\ub4dc" => 13,         // :1316 (lapenshard)
        "piece" or "\uc870\uac01" => 14,                          // :1320 (piece)
        _ => -1,
    };

    /// <summary>UICashShopDialog::CanReceiveItem (@0x141037cd0, uicashshopdialog.cpp:1003-1024): returns (0xa5b, tab) when an
    /// ExpandInven item targets an already maxed tab (IsExtraSlotsMaxed), (0xa5c, -1) when an ExpendCharacterSlot item is
    /// bought while characterLimit &gt;= characterRows (DAT_1439f4a84 &gt;= DAT_1439f4a88), else (0, -1).</summary>
    public static (int Reason, int Tab) CanReceiveItem(ItemData item, Func<int, bool> isExtraSlotsMaxed, int characterLimit, int characterRows)
    {
        if (item == null) return (0, -1);
        if (string.Equals(item.FunctionName, "ExpandInven", StringComparison.Ordinal))
        {
            int tab = item.FunctionArgs.Count > 1 ? InventoryTabByName(item.FunctionArgs[1]) : -1;
            if (tab >= 0 && isExtraSlotsMaxed != null && isExtraSlotsMaxed(tab))
                return (ReceiveExpandInvenMaxStringId, tab);
        }
        else if (string.Equals(item.FunctionName, "ExpendCharacterSlot", StringComparison.Ordinal)
            && characterRows > 0 && characterLimit >= characterRows)
        {
            return (ReceiveExpandCharSlotMaxStringId, -1);
        }
        return (0, -1);
    }

    /// <summary>
    /// OnBuy (@0x1410382a0, uicashshopdialog.cpp:1058): too little cash asks to charge; a product the character cannot
    /// receive shows why and asks to buy it alone (FUN_141039ca0); a product off sale shows its error (FUN_140b06980(2));
    /// else mode 2 for the first product and the rest waiting.
    /// </summary>
    void OnBuy(MarketBillParam param, IReadOnlyDictionary<int, long> pay)
    {
        if (Host?.Entity == null || !Loaded || CloseAsked || buyInFlight || waiting.Count > 0 || param == null ||
            param.Rows.Count == 0) return;
        if (cash < CashTotal(pay))
        {
            ShowLackBalanceAsk();
            return;
        }
        int first = 0;
        var rest = new List<int>();
        foreach (var row in param.Rows)
        {
            int id = row.SerialId;
            var product = state.FindSaleProduct(id);
            if (product == null) continue;
            var (reason, tab) = ReceiveBlock(product.Data.ItemId);
            if (reason != 0)
            {
                string text = tab > -1 ? ClientFormat.Format(TextId(reason) ?? "", TabName(tab) ?? "") : TextId(reason) ?? "";
                var box = new MessageBoxData(1) { Msg = text, Callback = OnReceiveBox };
                box.Append(id);
                ShowBox(box);
                return;
            }
            int pending = state.PendingCode(id, ServerTime());
            if (pending != 0)
            {
                state.ShowCommonError(2, pending);
                return;
            }
            if (first == 0) first = id;
            else rest.Add(id);
        }
        if (first == 0) return;
        waiting.Clear();
        waiting.AddRange(rest);
        buyInFlight = true;
        Send(CashRequest.Buy(first, 1));
    }

    /// <summary>
    /// OnGift (@0x141038aa0, uicashshopdialog.cpp:1126): no recipient (0xa6d), an unverified account under feature 0x111
    /// (0xd56), too little cash, a product off sale or a banned message stop it; else the confirm box (type 0x11, 0xa67 with
    /// the recipient, buttons 0x477 / 0x478) whose OK sends mode 3 (FUN_141039e80).
    /// </summary>
    void OnGift(MarketBillParam param, IReadOnlyDictionary<int, long> pay, string recipient, string message)
    {
        if (string.IsNullOrEmpty(recipient))
        {
            ShowBoxId(GiftNoNameStringId);
            return;
        }
        if (Host?.Entity == null || param == null) return;
        if (FeatureEnabled(GiftAccountFeature) && AccountState() != 7)
        {
            ShowBoxId(GiftBlockedStringId);
            return;
        }
        if (param.Rows.Count == 0) return;
        if (cash < CashTotal(pay))
        {
            ShowLackBalanceAsk();
            return;
        }
        CashSaleProduct gift = null;
        foreach (var row in param.Rows)
        {
            var product = state.FindSaleProduct(row.SerialId);
            if (product == null) continue;
            int pending = state.PendingCode(row.SerialId, ServerTime());
            if (pending != 0)
            {
                state.ShowCommonError(3, pending);
                return;
            }
            gift ??= product;
        }
        if (gift == null) return;
        if (!string.IsNullOrEmpty(message) && BanText(message) is { } error)
        {
            ShowBox(new MessageBoxData(0) { Msg = error });
            return;
        }
        // uicashshopdialog.cpp:1187-1199: type 0x11 with EnterAllowed=false, SetItemById and Yes/No labels (0x477, 0x478)
        string giftMsg = ClientFormat.Format(TextId(GiftConfirmStringId) ?? "", recipient);
        if (Model?.Tables != null)
            giftMsg = Model.Tables.ReservedWords.ReplaceValueWords(giftMsg, Model.ShownSelfName);
        var confirm = new MessageBoxData(0x11)
        {
            Msg = giftMsg,
            Callback = OnGiftBox,
            EnterAllowed = false,
        };
        confirm.Append(gift.Id);
        confirm.AddStringArg(recipient);
        confirm.AddStringArg(message ?? "");
        if (Model?.Tables != null && Item.Create(Model.Tables.Items, gift.Data.ItemId, Math.Max(1, (int)gift.Data.ItemRank)) is { } giftItem)
            confirm.SetItemEntry(giftItem, new ItemTooltip(Model, 0).Name(giftItem), 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);
        confirm.SetButtonLabelIds(0x477, 0x478, 0);
        ShowBox(confirm);
    }

    /// <summary>FUN_141039a90 (@0x141039a90, uicashshopdialog.cpp:1243): the lack-balance ask; any answer but 1 charges
    /// (FUN_14103a040 :1333, OnChargeCash: the closed notice here).</summary>
    void ShowLackBalanceAsk()
    {
        var box = new MessageBoxData(1)
        {
            Msg = TextKey(LackBalanceAskKey) ?? "",
            Callback = (button, _) =>
            {
                if (button != 1) ShowBoxId(ClosedBoxStringId);
                return true;
            },
        };
        ShowBox(box);
    }

    /// <summary>FUN_141039bf0 (@0x141039bf0, uicashshopdialog.cpp:1253): OK puts a still buyable product in the basket.</summary>
    bool OnBasketBox(int button, MessageBoxData data)
    {
        if (button != 0) return true;
        int productId = data.ArgInt(0, 0);
        int pending = state.PendingCode(productId, ServerTime());
        if (pending != 0)
        {
            state.ShowCommonError(2, pending);
            return false;
        }
        basket.Add(productId);
        if (Loaded) RefreshBasket();
        return true;
    }

    /// <summary>FUN_141039ca0 (@0x141039ca0, uicashshopdialog.cpp:1267): OK buys the one product (mode 2).</summary>
    bool OnReceiveBox(int button, MessageBoxData data)
    {
        if (button != 0) return true;
        if (!Loaded || CloseAsked || buyInFlight || waiting.Count > 0) return true;
        int productId = data.ArgInt(0, 0);
        int pending = state.PendingCode(productId, ServerTime());
        if (pending != 0)
        {
            state.ShowCommonError(2, pending);
            return false;
        }
        waiting.Clear();
        buyInFlight = true;
        Send(CashRequest.Buy(productId, 1));
        return true;
    }

    /// <summary>FUN_141039e80 (@0x141039e80, uicashshopdialog.cpp:1311) and SendCashMode3 (cashinventorybag.cpp:358): OK
    /// sends the gift of a still buyable product; only the KR region (CashRegionSelectA) sends mode 3.</summary>
    bool OnGiftBox(int button, MessageBoxData data)
    {
        if (button != 0) return true;
        int productId = data.ArgInt(0, 0);
        if (state.PendingCode(productId, ServerTime()) == 0 && Region() == 0)
            Send(CashRequest.Gift(productId, 1, data.ArgString(1, ""), data.ArgString(2, "")));
        return true;
    }

    /// <summary>
    /// FUN_140d2da30 (chatlinkhelpers.cpp:668): 'event:billDialog,{product},5,{item},{rank},{sale price}' (CHATLINK_BILL),
    /// white, with common 0xabf of the item's name.
    /// </summary>
    public string ProductLink(CashSaleProduct p)
    {
        if (p == null) return "";
        var inv = CultureInfo.InvariantCulture;
        string href = "'event:billDialog," + ((uint)p.Id).ToString(inv) + ",5," + ((uint)p.Data.ItemId).ToString(inv) + ","
            + p.Data.ItemRank.ToString(inv) + "," + p.SalePrice.ToString(inv) + "'";
        string text = ClientFormat.Format(TextId(ProductLinkStringId) ?? "", Model?.Tables.ItemName(p.Data.ItemId) ?? "");
        return MessengerBrowser.LinkMarkup(href, "#ffffff", text);
    }

    /// <summary>vfunc_49 (@0x1410337e0, uicashshopdialog.cpp:392): tooltip of a listed cash product.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (args.Length == 0 || !int.TryParse(Rt.ToString(args[0]), out int productId)) return null;
        var product = state.FindSaleProduct(productId);
        if (product == null) return null;
        return ItemTooltip.ById(Model, 0x20, product.Data.ItemId, product.Data.ItemRank);
    }

    /// <summary>FUN_141035e40 (@0x141035e40, uicashshopdialog.cpp:811): updates m_btnNext, m_btnPrev and m_page.</summary>
    public void UpdatePageControls()
    {
        if (!Loaded) return;
        if (btnNext != null) Host.Set(btnNext, "enabled", state.InventoryProducts.Count == InventoryPageSize);
        if (btnPrev != null) Host.Set(btnPrev, "enabled", page > 1);
        if (pageField != null) Host.Set(pageField, "text", page.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>FUN_1410360c0 (@0x1410360c0, uicashshopdialog.cpp:825): populates m_saleProduct with 3 page bands and empty1..3.</summary>
    public void RefreshSaleProducts()
    {
        if (!Loaded) return;
        if (saleProductList is not { } list) return;
        Host.Invoke(list, "resetRenderer");
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");

        var pages = new SortedDictionary<int, SortedDictionary<int, object>>
        {
            [1] = new(), [2] = new(), [3] = new(),
        };
        long now = ServerTime();
        foreach (var p in state.SaleProducts)
        {
            if (state.PendingCode(p.Id, now) != 0) continue;      // FUN_140b06680 (:843)
            var item = Model.Tables.Items.Get(p.Data.ItemId);
            if (item == null) continue;
            bool discounted = p.Data.Price > p.SalePrice;
            var fields = new List<(string, object)>
            {
                ("productSN", p.Data.ProductSn.ToString(CultureInfo.InvariantCulture)),
                ("itemName", Model.Tables.ItemName(p.Data.ItemId) ?? ""),
                ("iconPath", item.IconPath ?? ""),
                ("saleTag", (int)p.Data.SaleTag),
                // uicashshopdialog.cpp:857: FUN_1418fec00(0, nSalePrice, 0) -> s_common_payment with export_common_icon_cash_r
                ("salePrice", ShopController.FormatCurrencyPrice(Model.Tables, false, 0, p.SalePrice)),
                ("originalPrice", discounted ? p.Data.Price.ToString("#,0", CultureInfo.InvariantCulture) : ""),
                ("tooltip", 1),
            };
            if (p.Data.LimitType == 3)
                fields.Add(("soldout", p.Data.LimitBought >= p.Data.LimitMax));
            if (!pages.TryGetValue(p.Data.Page, out var slots))
                pages[p.Data.Page] = slots = new SortedDictionary<int, object>();
            slots[p.Data.Slot] = Host.Obj(fields.ToArray());
        }

        var rows = new List<object> { null }; // leading null header (uicashshopdialog.cpp:832)
        foreach (var (pageKey, slots) in pages)
        {
            int cap = pageKey == 1 ? 5 : 6;
            if (pageKey >= 1 && pageKey <= emptyClips.Length && emptyClips[pageKey - 1] is { } emptyClip)
                Host.SetVisible(emptyClip, slots.Count == 0);
            int added = 0;
            foreach (var (_, rowObj) in slots)
            {
                rows.Add(rowObj);
                if (++added >= cap) break;
            }
            for (int j = added; j < cap; j++) rows.Add(null);
        }

        if (!Rt.IsNullish(dp))
        {
            foreach (var r in rows) Host.Invoke(dp, "push", r);
        }
        else
        {
            var fresh = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
            foreach (var r in rows) Host.Invoke(fresh, "push", r);
            Host.Set(list, "dataProvider", fresh);
        }
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }

    /// <summary>FUN_141036ca0 (@0x141036ca0, uicashshopdialog.cpp:898): refreshes m_basketProduct.</summary>
    public void RefreshBasket()
    {
        if (!Loaded) return;
        if (basketProductList is not { } list) return;
        Host.Invoke(list, "resetRenderer");
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
        var rows = new List<object>();
        long now = ServerTime();
        foreach (int id in basket)
        {
            if (state.PendingCode(id, now) != 0) continue;         // FUN_140b06680 (uicashshopdialog.cpp:905)
            var p = state.FindSaleProduct(id);
            if (p == null) continue;
            var item = Model.Tables.Items.Get(p.Data.ItemId);
            if (item == null) continue;
            bool discounted = p.Data.Price > p.SalePrice;
            var obj = Host.Obj(
                ("productSN", p.Data.ProductSn.ToString(CultureInfo.InvariantCulture)),
                ("itemName", Model.Tables.ItemName(p.Data.ItemId) ?? ""),
                ("iconPath", item.IconPath ?? ""),
                ("saleTag", (int)p.Data.SaleTag),
                // uicashshopdialog.cpp:919: FUN_1418fec00(0, nSalePrice, 0) -> s_common_payment with export_common_icon_cash_r
                ("salePrice", ShopController.FormatCurrencyPrice(Model.Tables, false, 0, p.SalePrice)),
                ("price", discounted ? p.Data.Price.ToString("#,0", CultureInfo.InvariantCulture) : ""),
                ("tooltip", 1));
            if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", obj);
            else rows.Add(obj);
        }
        if (Rt.IsNullish(dp))
        {
            var fresh = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
            foreach (var r in rows) Host.Invoke(fresh, "push", r);
            Host.Set(list, "dataProvider", fresh);
        }
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }
}
