using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2.Ui.Shop;

public sealed partial class MeratMarketDialogController
{
    // ---- host delegates for market commands, bills, avatars & tooltips -------------------------------------------------
    /// <summary>The local player's name (MyPC::vfunc_77), for self-report skip and bill gift checks.</summary>
    public Func<string> PlayerName = () => "";
    /// <summary>Local player's account id and character id (for own-item buy/basket refusal, uimeratmarketcommon.cpp:1162).</summary>
    public Func<long> AccountId = () => 0;
    public Func<long> CharacterId = () => 0;
    /// <summary>GM level (DAT_143ab2914 >= 50 for OnClickSaleCommand, uimeratmarketdialog.cpp:4550).</summary>
    public Func<int> GmLevel = () => 0;
    /// <summary>System notice (ShowSystemNotice, uimeratmarketdialog.cpp).</summary>
    public Action<string> Notice = _ => { };
    /// <summary>Chat line (FUN_1412751b0, type 0x14, uimeratmarketdialog.cpp:4441).</summary>
    public Action<string> ChatNotice = _ => { };
    /// <summary>Open MarketBillDialog (0x4f17) with the prepared bill param (uimeratmarketcommon.cpp:1206).</summary>
    public Action<MarketBillParam> OpenMarketBill;
    /// <summary>Open MeratMarketRegisterDialog (0x4ec5) in mode 0 (new) or mode 1 (resale with key) (uimeratmarketdialog.cpp:3379, 4520).</summary>
    public Action<int, MeratKey> OpenRegisterDialog;
    /// <summary>Open MaidRecipeListDialog (0x4ecb) at (maidId, x, y) (uimeratmarketdialog.cpp:4021).</summary>
    public Action<int, float, float> OpenMaidRecipe;
    /// <summary>OnClickExtraButton (uimeratmarketdialog.cpp:4145): the shop of a coin item (an open npc shop closes first), the payback
    /// window (TogglePaybackDialog) and the web window (0x4e6a) on an address.</summary>
    public Action<int> OpenCoinShop;
    public Action TogglePayback;
    public Action<string> OpenWebPage;
    /// <summary>Whether <see cref="OpenWebPage"/> opens the address; an address button that opens nothing is not shown.</summary>
    public Func<string, bool> CanOpenWebPage;
    /// <summary>Whether a shop window is open, and how many of an item the player has: for a coin shop the server does not open.</summary>
    public Func<bool> ShopOpened;
    public Func<int, int> HeldCount;
    /// <summary>PaybackManagerClient::GetMenuButton: the payback button's text, null while there is no payback.</summary>
    public Func<string> PaybackButton = () => null;
    /// <summary>IsKeyDown(0x2a), Shift: a click on a product links it (<see cref="LinkProduct"/>) instead of showing it (:1752).</summary>
    public Func<bool> LinkKeyHeld = () => false;
    /// <summary>FUN_140d2ce40 (chatlinkhelpers.cpp:559): the product's link in the chat log's input.</summary>
    public Action<MeratProduct> LinkProduct;
    /// <summary>Right-click popup menu on a bookmarked seller (OnRightClickSeller, uimeratmarketdialog.cpp:4399): (x, y, charId, name).</summary>
    public Action<float, float, long, string> OpenSellerPopup;
    /// <summary>FindBlockedAction(action) with ShowBlockNotice(block, action, 0) (0x21 register, 0x23 settle;
    /// uimeratmarketdialog.cpp:3343): true when blocked (the host shows the box).</summary>
    public Func<int, bool> BlockedAction = _ => false;
    /// <summary>Tagged achieve title (FUN_14093bad0).</summary>
    public Func<int, int, string, string> TaggedAchieveTitle = (_, _, _) => "";
    /// <summary>Blind manager check for UGC product uid (IsBlockedId(3, uid)).</summary>
    public Func<long, bool> IsBlindProduct = _ => false;
    /// <summary>Empty inventory slot count per tab & item tab lookup (FUN_140ebcc20, uimeratmarketcommon.cpp:594).</summary>
    public Func<int, int> EmptySlotCount = _ => 99;
    public Func<int, int> ItemTab = _ => -1;
    public Func<int, string> InventoryTabName = _ => "";
    /// <summary>Purchase queue used by OnBillBuy / OnBillGift (CMeratMarketMan::QueuePurchase / StartPendingPurchases).</summary>
    public MeratPurchaseQueue Purchases { get; set; } = new();
    /// <summary>PC bang grade (PC::FUN_141658f10) for CanBuyPremiumProduct.</summary>
    public Func<int> PcBangGrade = () => 0;
    /// <summary>Send chat command for GM OnClickSaleCommand (uimeratmarketdialog.cpp:4559).</summary>
    public Action<string> SendChatCommand = _ => { };
    /// <summary>Bring this dialog to front (SetTopMostLayer, uichatemoticondialog.cpp:151).</summary>
    public Action BringDialogToFront = () => { };
    /// <summary>CUIService::OpenDialog(0x4ec1) from RunQuery on a closed dialog (:5228): opens the market and gives back the
    /// open one (null when it cannot open).</summary>
    public Func<MeratMarketDialogController> OpenDialog = () => null;

    // ---- query state (SearchByCategory / SearchByText / BuildQuery / RunQuery) -----------------------------------------
    bool queryActive;
    int queryKind;          // m_nCategory: 3 tab and category, 4 text (sent as searchText), 5 serial search
    int queryTab;           // m_44: target tab
    int queryCategory;      // m_30: category id
    string queryText = "";  // m_strText
    string queryMarketSn = "";
    bool queryIsUgc;
    long selectedSellerId;  // m_2a0: current bookmark seller id

    // ---- preview avatar state (InitAvatars / OnChangeModel / OnSelectItem / OnUnEquip) ---------------------------------
    /// <summary>Active preview avatar index (0 = my character, 1..4 = mannequins/views, uimeratmarketdialog.cpp:2611).</summary>
    public int ModelIndex { get; private set; }
    /// <summary>Preview coloring toggle (OnCheckPreviewColoring, uimeratmarketdialog.cpp:3573).</summary>
    public bool PreviewColoring { get; private set; }
    /// <summary>Currently selected product in the preview pane (m_spProduct).</summary>
    public MeratProduct SelectedProduct { get; private set; }
    /// <summary>Optional avatar preview helper (same ItemPreview dressing used by ShopController.Avatar.cs).</summary>
    public ShopAvatarPreview AvatarPreview { get; private set; }
    /// <summary>UIAvatarPC::vfunc_1's CLimitCharRotate; null: no limit.</summary>
    public AvatarRotateLimit RotateLimit;
    /// <summary>Local player's skin colours as packed ARGB words (Float3ToArgb @0x141b6df90) for FUN_1418bee30(&amp;data, 10000).</summary>
    public Func<(uint Color0, uint Color1)?> PlayerSkinColor = () => null;
    /// <summary>Active preview avatar turn and zoom control (UIAvatarBase::vfunc_27 @0x1418b9390); null while closed.</summary>
    public AvatarControl Avatar { get; private set; }
    /// <summary>Selected preview skin colour pair from OnAvatarSkinColor (UIAvatarPC::vfunc_27 @0x1418bac20); null before selection.</summary>
    public (uint Color0, uint Color1)? AvatarSkinColor { get; private set; }
    /// <summary>Selected preview pose index from OnAvatarClickPose (UIAvatarPC::SetPose @0x1418bd860).</summary>
    public int AvatarPose { get; private set; }
    /// <summary>Raised when preview items or active model change so HUD AvatarView refreshes.</summary>
    public event Action PreviewChanged;
    /// <summary>Raised on OnAvatarSkinColor (color0, color1) for PC avatar slots (models 0 and 1).</summary>
    public event Action<uint, uint> AvatarSkinColorChanged;
    /// <summary>Raised on OnAvatarClickPose (pose index) for PC avatar slots (models 0 and 1).</summary>
    public event Action<int> AvatarPoseChanged;

    MeratRowEnv RowEnv() => new() { Model = Model, Gms2 = Gms2, WeaponFilter = WeaponFilter, Now = Buyer.ServerTime(), SalePrice = SalePrice, PaybackButton = PaybackButton, CanOpenPage = CanOpenWebPage, Translate = Host?.Player?.Translate };
    string Common(int id, params object[] args) => ClientFormat.Format(Model?.Tables.Common(id) ?? "", args);
    string CommonKey(string key, params object[] args) => ClientFormat.Format(Model?.Tables.Common(key) ?? "", args);
    bool HasAchieve(int id, int grade) => Buyer.BeforeStartGrade(id, grade);

    // ---- categories & sort dropdown (uimeratmarketdialog.cpp:3244, uimeratmarketcommon.cpp:1061) -----------------------

    /// <summary>LoadSearchResult (@0x1412fd140, uimeratmarketdialog.cpp:3244) + BuildCategoryList (unit_141347b10.cpp:335)
    /// with OnSearchLoaded (showFoldArrow = true, :3256).</summary>
    void BuildCategoryList(object page, int tabKind)
    {
        int listId = tabKind switch { 1 => 100000, 2 => 100001, 3 => 110000, _ => 0 };
        if (listId == 0 || page == null) return;
        var entries = Categories.StaticTabsWithDepth(listId);
        var rows = new List<object>(entries.Count);
        int maxDepth = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            var (t, depth) = entries[i];
            var o = new List<(string, object)>();
            if (t.Id != -1) o.Add(("id", t.Id));
            o.Add(("symbol", t.Symbol));
            o.Add(("priority", t.Priority));
            o.Add(("name", Model.Tables.CategoryName(t.NameId)));
            if (t.Static == 1 && IsShopCategory(t.Id)) o.Add(("bestPage", true));
            o.Add(("alwaysOpen", t.AlwaysOpen));
            o.Add(("depth", depth));
            maxDepth = Math.Max(maxDepth, depth);
            o.Add(("tabindex", (uint)i));
            o.Add(("space", 1));
            o.Add(("showFoldArrow", true));   // OnSearchLoaded (@0x1412fd2e0, uimeratmarketdialog.cpp:3256)
            rows.Add(Host.Obj(o.ToArray()));
        }
        Host.Invoke(page, "buildCategoryList", ToArray(rows), maxDepth);
    }

    /// <summary>SetMarketInitData (@0x1412fd310) -> FUN_140ec0700 (uimeratmarketcommon.cpp:1061): fills dpDropDownSort.</summary>
    void AddSortDropDown(List<(string, object)> data, int shopKind)
    {
        var list = new List<object>();
        if (shopKind == 0)
        {
            list.Add(Host.Obj(("label", "$s_meratmarket_dropdown_premium_sort_chartorder"), ("sortValue", 5)));
            list.Add(Host.Obj(("label", "$s_meratmarket_dropdown_premium_sort_price_low"), ("sortValue", 2)));
            list.Add(Host.Obj(("label", "$s_meratmarket_dropdown_premium_sort_price_high"), ("sortValue", 3)));
            list.Add(Host.Obj(("label", "$s_meratmarket_dropdown_premium_sort_create"), ("sortValue", 4)));
        }
        else if (shopKind == 1)
        {
            list.Add(Host.Obj(("label", "$s_meratmarket_dropdown_ugc_sort_create"), ("sortValue", 4), ("sortDataName", "createtime"), ("sortOpt", 2u)));
            list.Add(Host.Obj(("label", "$s_meratmarket_dropdown_ugc_sort_buy"), ("sortValue", 1), ("sortDataName", "saleCount"), ("sortOpt", 0x12u)));
            list.Add(Host.Obj(("label", "$s_meratmarket_dropdown_ugc_sort_buy_total"), ("sortValue", 6), ("sortDataName", "saleCountTotal"), ("sortOpt", 0x12u)));
        }
        data.Add(("dpDropDownSort", DataProvider(list)));
        data.Add(("dpDropDownSortSelectedIndex", 0));
    }

    // ---- page rows & search paging (uimeratmarketdialog.cpp:2881, 2971, 6101) ------------------------------------------

    /// <summary>FillPage (@0x1412f9fe0, uimeratmarketdialog.cpp:2881): up to 18 rows from <paramref name="list"/>.</summary>
    int FillPageRows(int first, int last, List<object> rows, IReadOnlyList<MeratProduct> list, bool myShop = false)
    {
        if (list == null || list.Count == 0 || first < 0 || first > last) return 0;
        last = Math.Min(Math.Min(first + 17, last), list.Count - 1);
        var env = RowEnv();
        for (int i = first; i <= last; i++)
        {
            var p = list[i];
            if (p == null) continue;
            var row = MeratMarketRows.Product(p, env, myShop, HasAchieve, TaggedAchieveTitle, IsBlindProduct);
            if (row != null)
            {
                ApplyProductIcon(p, row);
                rows.Add(Host.ToAs(row));
            }
        }
        return list.Count;
    }

    /// <summary>BuildPage (@0x1412fa7b0, uimeratmarketdialog.cpp:2971): serves onChangePage from the held list.</summary>
    public void BuildPage(int first, int last)
    {
        if (Host?.Entity == null || Page(Tab) is not { } page) return;
        var list = IsCurrentShopTab() ? Held.Premium : Held.SearchProducts;
        var rows = new List<object>();
        FillPageRows(first, last, rows, list);
        Host.Invoke(page, "buildPage", ToArray(rows));
    }

    /// <summary>ClearSearchInput (@0x141310970, uimeratmarketdialog.cpp:6727): a refused word leaves the search input.</summary>
    public void ClearSearchInput()
    {
        if (Host?.Child("m_inputSearchAll") is { } input) Host.Set(input, "text", "");
    }

    /// <summary>ShowSearchPage (@0x14130d390, uimeratmarketdialog.cpp:6101): renders a 0x1b / 0x20 / 0x21 search page, when this window
    /// sent a search from the open tab.</summary>
    public void ShowSearchPage(int page, int first, int last, int total, bool endPage)
    {
        if (Host?.Entity == null || !Buyer.HasPlayer() || Tab is 0 or 4 or 5 or 6 or 7 || searchTab != Tab) return;
        if (Page(Tab) is not { } pageObj) return;
        bool firstPage = page == 1;
        string notice = "";
        bool isLink = queryActive;
        if (queryActive)
        {
            if (first == 0 && first >= last)
                notice = queryKind != 0 ? Common(0xa12) : !string.IsNullOrEmpty(queryText) ? Common(0xa11, queryText) : "";
        }
        else if (!string.IsNullOrEmpty(SearchText))
        {
            notice = Common(0xa10, SearchText);
        }
        if (firstPage && Tab == 8)
        {
            int limit = SearchTabIndex == 0 ? 0xb4 : 0x10e;
            if (total >= limit)
                ShowData(MessageBoxQueue.CreateWithCallback(CommonKey("s_meratmarket_notice_too_many_search_result"), 0, (_, _) => true));
        }
        var rows = new List<object>();
        int count = FillPageRows(first, last, rows, Held.SearchProducts);
        var info = Host.Obj(
            ("isPrevList", SearchBack),
            ("curPage", page),
            ("isSearchItemLink", isLink),
            ("isEndPage", endPage));
        Host.Invoke(pageObj, "buildItemList", ToArray(rows), count, true, info);
        bool showNotice = firstPage && count == 0 && notice.Length > 0;
        if (showNotice) Host.Invoke(pageObj, "updateNoticeText", notice);
        LastSearchPage = (isLink, showNotice ? notice : null);
        if (queryActive) ClearQuery();
    }

    /// <summary>What the last search page was given: the item-link flag (m_query.IsActive) and the empty-result notice, null when none.</summary>
    internal (bool IsItemLink, string Notice) LastSearchPage { get; private set; }

    // ---- query entry points (uimeratmarketdialog.cpp:1665, 3702, 5216, 6563) -------------------------------------------

    /// <summary>SearchByCategory (@0x14130fac0, uimeratmarketdialog.cpp:6563): opens or switches to <paramref name="tab"/>
    /// and selects <paramref name="category"/> (used by UIChatEmoticonDialog::OnClickShopButton with (1, 0x9dd0)).</summary>
    public void SearchByCategory(int tab, int category)
    {
        if (tab < 0 || tab >= TabCount) return;
        ClearQuery();
        queryActive = true;
        queryKind = 3;
        queryTab = tab;
        queryCategory = category;
        queryOpened = true;
        RunQuery();
    }

    void ClearQuery() { queryActive = false; queryKind = 0; queryTab = 0; queryCategory = 0; queryText = ""; queryMarketSn = ""; queryIsUgc = false; }

    /// <summary>FindCategoryIndex (@0x140ec1d00, uimeratmarketcommon.cpp:1288-1303) inside BuildQuery
    /// (uimeratmarketdialog.cpp:1665-1676): 0-based index of <paramref name="category"/> in <paramref name="tab"/>'s
    /// category list, 0 when category is 0 or tab is 8, or -1 if not found.</summary>
    public int FindCategoryIndex(int tab, int category)
    {
        int listId = tab switch { 1 => 100000, 2 => 100001, 3 => 110000, _ => 0 };
        if (listId != 0)
        {
            if (!IsListedCategory(category)) return 0;   // BuildQuery: FUN_1406a5060, else index 0
            if (Categories == null) return -1;
            var entries = Categories.StaticTabsWithDepth(listId);
            for (int i = 0; i < entries.Count; i++)
                if (entries[i].Tab.Id == category) return i;
            return -1;
        }
        return tab == 8 ? 0 : -1;
    }

    /// <summary>BuildQuery (@0x1412efc30, uimeratmarketdialog.cpp:1665-1684): serializes the pending query for the movie
    /// with "selectedCategoryIndex" matching the tab's category list.</summary>
    internal object BuildQueryObject()
    {
        int catIndex = FindCategoryIndex(queryTab, queryCategory);
        var fields = new List<(string, object)>(5)
        {
            ("marketSN", queryMarketSn),
            ("selectedTab", queryTab),
            ("selectedCategoryIndex", catIndex),
            ("isUgc", queryIsUgc),
        };
        if (queryKind == 4) fields.Add(("searchText", queryText));
        return Host.Obj(fields.ToArray());
    }

    /// <summary>RunQuery (@0x141308de0, uimeratmarketdialog.cpp:5216-5242): when the movie is loaded, clears pending
    /// searches and invokes searchFromItemLink with BuildQueryObject() so Flash highlights selectedCategoryIndex. The query stays
    /// held (it clears only when BuildQuery fails, which it never does) until the result page: ShowSearchPage reads it for the
    /// item-link flag and the empty-result notice, then clears it. A closed dialog (vfunc_55, @0x1419247d0: m_68 and m_c0 == 2)
    /// or one whose movie has not loaded keeps the query's tab as the tab to open on (m_250, which DefaultTab reads at the load)
    /// and, when closed, opens the market (CUIService::OpenDialog(0x4ec1), :5224-5230), which takes the held query.</summary>
    void RunQuery()
    {
        if (queryText.Length > 0)
        {
            // a text query is a search-tab query on value 1 (:5218-5223)
            queryTab = 8;
            queryCategory = 1;
            queryActive = queryOpened = true;
        }
        if (IsClosed || !loadDone || Host?.Entity == null)
        {
            OpenTab = queryTab;   // m_250 = m_query.m_44 (:5226)
            if (IsClosed) OpenDialog()?.TakeQuery(this);
            return;
        }
        SendPending = SearchPending = false;
        var obj = BuildQueryObject();
        Host.Invoke(Host.Entity, "searchFromItemLink", obj);
        // no ClearQuery here: BuildQuery (@0x14130b8a0) never fails, so the client keeps m_query until ShowSearchPage ends with
        // m_query.Clear() (:6101); clearing it now made every result page see queryActive false (no item-link flag, no 0xa11/0xa12 notice)
    }

    /// <summary>The market a closed dialog's RunQuery opens takes its query: one not loaded yet holds it for its load (the
    /// tab to open on and LoadTab's searchItemLinkData), a loaded one runs it. In the client the reopened dialog is the same one,
    /// so the query it held carries over.</summary>
    internal void TakeQuery(MeratMarketDialogController from)
    {
        if (from == this) return;
        queryActive = from.queryActive;
        queryKind = from.queryKind;
        queryTab = from.queryTab;
        queryCategory = from.queryCategory;
        queryText = from.queryText;
        queryMarketSn = from.queryMarketSn;
        queryIsUgc = from.queryIsUgc;
        queryOpened = from.queryOpened;
        RunQuery();
    }

    /// <summary>OnSearchItemLink (@0x1412ff230, uimeratmarketdialog.cpp:3702): text search, comma-separated product id
    /// batch (0x20 / 0x21), or single product find (0x1d).</summary>
    void OnSearchItemLink(object[] args)
    {
        if (args.Length == 0 || Rt.IsNullish(args[0])) return;
        var obj = args[0];
        int tab = (int)Rt.ToNumber(Host.Get(obj, "selectedTab"));
        string text = Rt.IsNullish(Host.Get(obj, "searchText")) ? "" : (Rt.ToString(Host.Get(obj, "searchText")) ?? "");
        int from = tab is 1 or 2 or 3 or 8 ? tab : Tab;
        if (text.Length > 0)
        {
            searchTab = from;
            var cond = new MeratSearchCond(1, (byte)GenderCode(2), 0xfff, 0, text, 1, 1, 0, 0, ConditionTail);
            Send(new MeretMarketSortedSearchRequest(cond, 0));
            return;
        }
        string sn = Rt.IsNullish(Host.Get(obj, "marketSN")) ? "" : (Rt.ToString(Host.Get(obj, "marketSN")) ?? "");
        if (tab is not (1 or 2 or 3 or 8) || sn.Length == 0) return;
        bool premium = !Rt.ToBoolean(Host.Get(obj, "isUgc"));
        searchTab = from;
        if (sn.Contains(','))
        {
            var parts = sn.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (premium)
            {
                var ids = new List<int>();
                foreach (var s in parts) if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) ids.Add(v);
                if (ids.Count > 0) Send(new MeretMarketPremiumIdsRequest(ids.ToArray()));
            }
            else
            {
                var ids = new List<long>();
                foreach (var s in parts) if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v)) ids.Add(v);
                if (ids.Count > 0) Send(new MeretMarketUgcIdsRequest(ids.ToArray()));
            }
        }
        else if (long.TryParse(sn, NumberStyles.Integer, CultureInfo.InvariantCulture, out long single) && single > 0)
        {
            Send(new MeretMarketFindRequest(premium, single, false));
        }
    }

    // ---- avatars & preview (uimeratmarketdialog.cpp:2611, 3530, 3573, 3584, 3678, 3771, 3793) --------------------------

    /// <summary>True when the host invokes loadRenderTarget once after attaching ImageLookup (avoids a duplicate call in InitAvatars).</summary>
    public bool DeferRenderTargetLoad;

    /// <summary>FUN_1418bee30 (@0x1418bee30, uiavatarbase.cpp:2093, called from OnLoadComplete uimeratmarketdialog.cpp:650
    /// with nSkinTable = 10000): populates skinColors from palette 10000 plus the local player's current skin colour.</summary>
    List<object> BuildSkinColors()
    {
        var rows = Model?.Tables.ColorPalettes.Rows(10000);
        var list = new List<object>((rows?.Count ?? 0) + 1);
        if (rows != null)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                var c = rows[i];
                list.Add(Host.Obj(("color0", c.Ch0), ("color1", c.Ch2), ("realColor", c.Visible), ("visibleColor", c.Visible)));
            }
        }
        if (PlayerSkinColor?.Invoke() is { } own)
            list.Add(Host.Obj(("color0", own.Color0), ("color1", own.Color1), ("realColor", own.Color0), ("visibleColor", own.Color0)));
        return list;
    }

    /// <summary>InitAvatars (@0x1412f7e40, uimeratmarketdialog.cpp:2611): initializes preview model state (slot 0 = my PC).</summary>
    void InitAvatars()
    {
        ModelIndex = 0;
        PreviewColoring = false;
        AvatarSkinColor = null;
        AvatarPose = 0;
        Avatar = new AvatarControl(RotateLimit ?? new AvatarRotateLimit(0, 360), 0, 0, AvatarControl.PlayerStartZ);
        AvatarPreview = new ShopAvatarPreview(Model?.Tables.ItemModels, Model?.Tables) { Gender = PlayerGender, Job = PlayerJob, Now = Buyer.ServerTime, WeaponFilter = () => WeaponFilter };
        InitAvatarSet();
        if (!DeferRenderTargetLoad && Host?.Entity != null) Host.Invoke(Host.Entity, "loadRenderTarget");
        HookMusicControl();   // :2671-2682
    }

    void ResetPreviewState()
    {
        ModelIndex = 0;
        ResetPreviewSlot();
        PreviewColoring = false;
        SelectedProduct = null;
        ClearAllIcons();
        AvatarPreview?.ShowMyEquip();
        AvatarPreview = null;
        ResetAvatarSet();
        Avatar = null;
        AvatarSkinColor = null;
        AvatarPose = 0;
    }

    /// <summary>
    /// UIMeratMarketDialog::vfunc_28 (@0x1412ea0e0, uimeratmarketdialog.cpp:715) -> m_spAvatar->vfunc_27:
    /// UIAvatarBase::vfunc_27 (@0x1418b9390, uiavatarbase.cpp:513) handles OnAvatarMouseDown, OnAvatarMouseWheel,
    /// OnAvatarMouseMove (drops OnAvatarMouseUp); UIAvatarPC::vfunc_27 (@0x1418bac20, uiavatarbase.cpp:986) handles
    /// OnAvatarSkinColor (:990) and OnAvatarClickPose (:1001) when the active preview avatar is a UIAvatarPC
    /// (InitAvatars uimeratmarketdialog.cpp:2624,2647: slots 0 = m_spAvatarPC and 1 = m_spMyAvatarPC).
    /// </summary>
    bool HandleAvatarCallback(string name, object[] args)
    {
        if (Avatar == null || !name.StartsWith("OnAvatar", StringComparison.OrdinalIgnoreCase)) return false;
        var a = args ?? Array.Empty<object>();
        if (ControlOf(ModelIndex).OnCallback(name, a)) return true;
        if (ModelIndex is not (0 or 1)) return false;
        if (name.Equals("OnAvatarSkinColor", StringComparison.OrdinalIgnoreCase))
        {
            if (a.Length >= 2)
            {
                uint c0 = (uint)Rt.ToNumber(a[0]);
                uint c1 = (uint)Rt.ToNumber(a[1]);
                AvatarSkinColor = (c0, c1);
                AvatarSkinColorChanged?.Invoke(c0, c1);
            }
            return true;
        }
        if (name.Equals("OnAvatarClickPose", StringComparison.OrdinalIgnoreCase))
        {
            if (a.Length >= 1)
            {
                int pose = (int)Rt.ToNumber(a[0]);
                AvatarPose = pose;
                if (pose >= 0) AvatarPoseChanged?.Invoke(pose);
            }
            return true;
        }
        return false;
    }

    /// <summary>OnChangeModel (@0x1412fe3f0, :3530): before InitAvatars it runs it; else ShowAvatarItem of the index's avatar,
    /// the shown item only when the previewed product is on that index, a change when another avatar was shown.</summary>
    void OnChangeModel(object[] args)
    {
        if (Avatar == null) { InitAvatars(); return; }
        int index = args.Length > 0 ? (int)Rt.ToNumber(args[0]) : ModelIndex;
        // GetPreview of an index outside 0-4 is null: ShowAvatarItem(null) lets every avatar go and shows none (index -1)
        int shownIndex = index is >= 0 and <= 4 ? index : -1;
        var d = PreviewIndex == index ? previewItemData : null;
        ShowAvatarItem(shownIndex, SlotKindOf(index, d), d, ModelIndex != shownIndex);
        // The movie answers our own changeModel with OnChangeModel (twice: the radio's change event, then processChangeModel);
        // the selection that called ChangeModel raises PreviewChanged once itself, so the avatar is dressed once per selection.
        if (changingModel) return;
        FlushAvatar();
        PreviewChanged?.Invoke();
    }

    void OnCheckPreviewColoring(object[] args)
    {
        if (args.Length > 0) PreviewColoring = Rt.ToBoolean(args[0]);
        if (AvatarPreview != null) AvatarPreview.PaletteColoring = PreviewColoring;   // UIAvatarPC::FUN_1418bc280 (:3577-3580)
        PreviewChanged?.Invoke();
    }

    /// <summary>OnClickShowMyEquip (@0x1412ff7f0, :3770): the shown avatar's own items again, no shown item, its icons gone.</summary>
    void OnClickShowMyEquip()
    {
        PcPreview(ModelIndex)?.ShowMyEquip();
        ResetPreviewSlot();
        DropIconsOf(ModelIndex);
        PreviewChanged?.Invoke();
    }

    /// <summary>OnClickUnequipAll (@0x1412ff9a0, :3795): the shown avatar bare, no shown item, its icons gone.</summary>
    void OnClickUnequipAll()
    {
        PcPreview(ModelIndex)?.ResetAvatarOutfit();
        ResetPreviewSlot();
        DropIconsOf(ModelIndex);
        PreviewChanged?.Invoke();
    }

    /// <summary>
    /// OnUnEquip (@0x1412fe760, :3585-3674): the icon of the slot leaves the shown avatar's container and what it put on leaves the
    /// avatar. A set or a score always ends the shown item (ResetPreview), any other icon when it is the shown one; a playing score
    /// or instrument preview is wound back with it. The container is the one shown before that.
    /// </summary>
    void OnUnEquip(object[] args)
    {
        if (args.Length == 0) return;
        int slot = (int)Rt.ToNumber(args[0]);
        int kind = ShownIconKind;
        var icons = IconsOf(kind);
        if (icons != null && icons.Remove(slot, out var icon))
        {
            Undress(kind, icon);
            HideClip(kind, icon);
            bool always = slot is IconSet or IconScore;
            if (always || ReferenceEquals(icon, shownIcon))
            {
                bool music = always || previewItemData is { } d && (d.IsScoreItem || d.Type == 0x17);
                if (MusicPlaying && music) RefreshMusic(false);
                ResetPreviewSlot();
            }
        }
        if (icons is not { Count: > 0 }) ChangeModelAfterUnequip();
        PreviewChanged?.Invoke();
    }

    static bool Contains(ShopAvatarPreview pc, Item item)
    {
        if (pc == null) return false;
        foreach (var w in pc.Items)
            if (ReferenceEquals(w, item)) return true;
        return false;
    }

    void OnSelectItem(object[] args)
    {
        if (args.Length == 0 || Rt.IsNullish(args[0])) return;
        if (Tab == 7) { OnSelectLimited(args[0]); return; }
        var product = Held.FindProduct(ExtractOid(args[0]), CurrentSearchId(), IsCurrentShopTab());
        if (product == null) return;
        PreviewProduct(product);
    }

    /// <summary>
    /// OnSelectLimited (@0x141305e70, uimeratmarketdialog.cpp:4658), the limited tab's row click ({data, renderer}, ASOutData
    /// uimeratmarketcommon.cpp:1423): the held ad of the row's productOID; a row whose sold out (soldOut || soldOutBuyLimit,
    /// ASMeratMarketLimitedProduct::vfunc_4) or expired (vfunc_5) differs from the product's IsSoldOut / IsNotSelling gets the
    /// fresh row (vfunc_2) through the renderer's updateItemData, which neither data set's MeratMarketLimitedItemRenderer
    /// declares, so it is only sent to a renderer that has it; a product sold out or not on sale is not previewed, any other
    /// is (<see cref="PreviewBundle"/>).
    /// </summary>
    void OnSelectLimited(object arg)
    {
        var data = Host.Get(arg, "data");
        if (Rt.IsNullish(data)) return;
        var product = Held.FindAdProduct(ExtractOid(arg));
        if (product?.Premium is not { } m) return;
        var env = RowEnv();
        bool soldOut = MeratProductRules.IsSoldOut(m), notSelling = !MeratProductRules.IsSelling(m, env.Now);
        bool rowSoldOut = Rt.ToBoolean(Host.Get(data, "soldOut")) || Rt.ToBoolean(Host.Get(data, "soldOutBuyLimit"));
        bool rowExpired = Rt.ToBoolean(Host.Get(data, "expired"));
        if ((soldOut != rowSoldOut || notSelling != rowExpired)
            && Host.Get(arg, "renderer") is { } renderer && Host.Has(renderer, "updateItemData")
            && MeratMarketRows.Update(product, env, home: false) is { } row)
            Host.Invoke(renderer, "updateItemData", Host.ToAs(row));
        if (soldOut || notSelling) return;
        PreviewBundle(product);
    }

    /// <summary>
    /// PreviewBundle (@0x1412f1180, uimeratmarketdialog.cpp:1793): a limited set (type 3) previews its items. Split as
    /// <see cref="SplitPackageItems"/> does: with equips, the ones the player wears (<see cref="SplitEquipItems"/>) dress the
    /// main avatar, else the rest dress the player's own (FUN_1418bb3f0, a new item of each), the first of them the shown
    /// item; with plain items beside them on the main avatar, the first previewable one that is not a pet
    /// (FindPreviewablePackageItem) is shown instead. With no equips the first previewable plain item, a pet too, is shown.
    /// The set takes one preview slot (AddPreviewSlot event 0x7a) with the product, of the shown item's slot. The plain item
    /// is made on its avatar (GetAvatarForItem, CreateItemAvatar): an action item on the player's, a pet on the pet avatar.
    /// </summary>
    public void PreviewBundle(MeratProduct product)
    {
        if (product?.Premium is not { Type: 3 } m || Model == null) return;
        var first = new List<ItemData>();
        var second = new List<ItemData>();
        SplitPackageItems(m, first, second);
        if (first.Count == 0 && second.Count == 0) return;
        ItemData pick;
        Item shown = null;
        var pieces = new List<Item>();
        int index = 0;   // FindPreview of the dressed avatar: the player's own (others) is index 1
        ClearIcons(PreviewKind);   // ShowEquipIcons with bClear (:1858)
        if (first.Count != 0)
        {
            var equip = new List<ItemData>();
            var other = new List<ItemData>();
            SplitEquipItems(first, equip, other);
            if (equip.Count == 0 && other.Count == 0) return;
            bool main = equip.Count != 0;
            if (!main) index = 1;
            var items = main ? equip : other;
            if (PcPreview(index) is not { } av) return;
            pick = items[0];
            var plain = second.Count != 0 && main ? Hud.ItemPackagePreview.FindPreviewable(second, true) : null;
            ClearIcons(SlotKindOf(index, plain ?? pick));
            foreach (var d in items) pieces.Add(PutOn(av, Item.Create(d, 1)));
            shown = pieces[0];
            if (plain != null && CreateItemAvatar(plain, out var oShown) != null)
            {
                pick = plain;
                shown = oShown;
                pieces.Add(oShown);
            }
        }
        else
        {
            pick = Hud.ItemPackagePreview.FindPreviewable(second, false);
            if (pick == null || AvatarIndexForItem(pick) is not { } at) return;
            ClearIcons(SlotKindOf(at, pick));
            if (CreateItemAvatar(pick, out shown) is not { } made) return;
            index = made;
            pieces.Add(shown);
        }
        SelectedProduct = product;
        SetIcon(SlotKindOf(index, pick), IconSet, shown, product, 0, pieces);
        ShowPreviewSlot(index, SlotKindOf(index, pick), product, pick);
        PreviewChanged?.Invoke();
    }

    /// <summary>OpenProduct (@0x1412f07e0, uimeratmarketdialog.cpp:1744-1772): refuses an already-blinded design item
    /// (BlindManager::IsBlockedId(3, m_ugc.m_n20)); with Shift held links the product in the chat (FUN_140d2ce40), else previews <paramref name="product"/> on the avatar of its path
    /// (<see cref="OpenProduct"/>).</summary>
    public void PreviewProduct(MeratProduct product)
    {
        if (product == null) return;
        if (product.Kind == 1 && product.Ugc is { } ugc && IsBlindProduct?.Invoke(ugc.Uid) == true) return;
        if (LinkKeyHeld()) { LinkProduct?.Invoke(product); return; }
        SelectedProduct = product;
        int itemId = product.Kind == 0 ? (product.Premium?.ItemId ?? 0) : (product.Ugc?.ItemId ?? 0);
        int rarity = product.Kind == 0 ? (product.Premium?.Grade ?? 0) : Model != null ? MeratProductTooltip.ItemGrade(Model.Tables, itemId) : 0;
        if (itemId != 0 && Model?.Tables.Items.Get(itemId) is { } data && Item.Create(data, rarity) is { } item)
            OpenProduct(product, data, item);
        PreviewChanged?.Invoke();
    }

    long CurrentSearchId() => Tab == 5 ? selectedSellerId : 0;

    // ---- row & tab command dispatch (uimeratmarketdialog.cpp:3298, 3386, 3427, 3823-4180) ------------------------------

    bool HandleMarketCommand(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onchangemodel": OnChangeModel(args); Command(name, args); return true;
            case "oncheckpreviewcoloring": OnCheckPreviewColoring(args); Command(name, args); return true;
            case "onclickshowmyequip": OnClickShowMyEquip(); Command(name, args); return true;
            case "onclickunequipall": OnClickUnequipAll(); Command(name, args); return true;
            case "onunequip": OnUnEquip(args); Command(name, args); return true;
            case "onselectitem": OnSelectItem(args); Command(name, args); return true;
            case "onclickbuy": OnClickBuy(args); Command(name, args); return true;
            case "onclickrandomsalepick": OnClickRandomSalePick(args); Command(name, args); return true;
            case "onclickbuyequipall": OnClickBuyEquipAll(); Command(name, args); return true;
            case "onclickbookmark": OnClickBookMark(args); Command(name, args); return true;
            case "onclickrecipe": OnClickRecipe(args); Command(name, args); return true;
            case "onclickbasket": OnClickBasket(args); Command(name, args); return true;
            case "onsearchitemlink": OnSearchItemLink(args); Command(name, args); return true;
            case "onclickbanner": OnClickBanner(args); Command(name, args); return true;
            case "onclickextrabutton": OnClickExtraButton(args); Command(name, args); return true;
            default: return false;
        }
    }

    bool HandleTabCommand(int tab, string name, object[] args)
    {
        bool handled = tab switch
        {
            4 => OnCommandMyShop(name, args),
            5 => OnCommandBookmark(name, args),
            6 => OnCommandBasket(name, args),
            7 => false,   // OnCommandLimited (@0x1412fdf10, uimeratmarketdialog.cpp:3461) returns 0
            _ => false,
        };
        if (handled) Command(name, args);
        return handled;
    }

    // ---- My Shop commands (uimeratmarketdialog.cpp:3298, 4471-4637, 6343-6405) -----------------------------------------

    bool OnCommandMyShop(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onclickstopsale": OnClickCancelSale(args); return true;
            case "onclickresale": OnClickReSale(args); return true;
            case "onclickremove": OnClickRemoveSale(args); return true;
            case "onclickpasssuccess":
            case "onclickpassfailed": OnClickSaleCommand(args); return true;
            case "onclickhistory": OnShowHistory(); return true;
            case "onclickcalculate": OnClickCalculateSales(args); return true;
            case "onclickaddnewitem": OnClickAddNewItem(); return true;
            default: return false;
        }
    }

    /// <summary>RefreshMyShopPage (@0x14130eaa0, uimeratmarketdialog.cpp:6343): populates my shop list &amp; counter.</summary>
    public void RefreshMyShopPage()
    {
        if (Host?.Entity == null || IsClosed) return;
        RefreshSellerList();
        RefreshMyShop();
    }

    /// <summary>RefreshSellerList (@0x1412f9d10, uimeratmarketdialog.cpp:2852): builds my shop rows on tab 4.</summary>
    public bool RefreshSellerList()
    {
        if (Host?.Entity == null || Tab != 4 || Page(4) is not { } page) return false;
        var rows = new List<object>();
        var env = RowEnv();
        foreach (var p in Held.All)
        {
            if (p == null) continue;
            var row = MeratMarketRows.Product(p, env, true, HasAchieve, TaggedAchieveTitle, IsBlindProduct);
            if (row != null)
            {
                ApplyProductIcon(p, row);
                rows.Add(Host.ToAs(row));
            }
        }
        Host.Invoke(page, "buildItemList", ToArray(rows));
        return true;
    }

    /// <summary>InitMarketData (@0x14130eaf0, uimeratmarketdialog.cpp:6352): initializes MyShop seller info.</summary>
    public void InitMarketData()
    {
        if (Host?.Entity == null || IsClosed || Page(4) is not { } page) return;
        var info = BuildSellerInfoObject();
        Host.Invoke(page, "initData", info);
    }

    /// <summary>RefreshSellerInfo (@0x141305a20, uimeratmarketdialog.cpp:4609): updates MyShop proceeds/calculate state.</summary>
    public void RefreshSellerInfo()
    {
        if (!loaded[4] || Host?.Entity == null || Page(4) is not { } page) return;
        Host.Invoke(page, "updateData", BuildSellerInfoObject());
    }

    object BuildSellerInfoObject()
    {
        long now = Buyer.ServerTime();
        long calc = Held.SettleableAmount(now);
        return Host.Obj(
            ("notice", Common(0xa2a, Money(Held.TotalHistoryAmount()), Held.SettleDays)),
            ("calcMerat", Money(calc)),
            ("enableCalculate", calc > 0),
            ("noticeForSales", ""),
            ("noticeImageForSalesTitle", ""));
    }

    void OnClickCancelSale(object[] args)
    {
        if (args.Length == 0) return;
        string oid = Rt.ToString(args[0]) ?? "";
        var key = MeratMarketRows.ParseKey(oid);
        if (Held.Find(key) is not { Ugc.State: 2 }) return;
        bool answered = false;
        ShowData(MessageBoxQueue.CreateWithCallback(Common(0xa2b), 1, (btn, _) =>
        {
            if (answered) return true;
            answered = true;
            if (btn == 0 && Held.Find(key) is { Ugc: { } u }) Send(new MeretMarketProductRequest(0x0f, key, u.Uid));
            return true;
        }));
    }

    void OnClickReSale(object[] args)
    {
        if (args.Length == 0) return;
        string oid = Rt.ToString(args[0]) ?? "";
        var key = MeratMarketRows.ParseKey(oid);
        if (Held.Find(key) is not { Ugc: { State: 3 } u }) return;
        if (BlockedAction(0x21)) return;
        if (u.SellKind == 3)
        {
            bool answered = false;
            ShowData(MessageBoxQueue.CreateWithCallback(Common(0xa37), 1, (btn, _) =>
            {
                if (answered) return true;
                answered = true;
                // CMeratMarketMan::SendMeretMarketMode19 (@0x140d54960, meratmarketman.cpp:513-524): u8 0x13 + i64 listing uid (9 bytes)
                if (btn == 0 && Held.Find(key) is { Ugc: { } cur }) Send(new MeretMarketIdRequest(0x13, cur.Uid));
                return true;
            }));
        }
        else
        {
            CloseRegisterDialog();
            OpenRegisterDialog?.Invoke(1, key);
        }
    }

    void OnClickRemoveSale(object[] args)
    {
        if (args.Length == 0) return;
        string oid = Rt.ToString(args[0]) ?? "";
        var key = MeratMarketRows.ParseKey(oid);
        if (Held.Find(key) is not { Ugc: { } u }) return;
        if (u.State == 2) { ShowData(MessageBoxQueue.Create(0, Common(0xa03), null, "")); return; }
        bool answered = false;
        ShowData(MessageBoxQueue.CreateWithCallback(Common(0xa2c), 1, (btn, _) =>
        {
            if (answered) return true;
            answered = true;
            if (btn == 0 && Held.Find(key) is { Ugc: { } cur }) Send(new MeretMarketProductRequest(0x0e, key, cur.Uid));
            return true;
        }));
    }

    void OnClickSaleCommand(object[] args)
    {
        if (GmLevel() < 50 || args.Length < 2) return;
        var key = MeratMarketRows.ParseKey(Rt.ToString(args[0]) ?? "");
        int count = (int)Rt.ToNumber(args[1]);
        if (Held.Find(key) is not { Ugc: { } u }) return;
        SendChatCommand($"/UgcProductSale {(ulong)u.Uid} {count}");
    }

    void OnShowHistory()
    {
        string text;
        if (Held.Sellers.Count == 0) text = Common(0xa2d);
        else
        {
            var sb = new System.Text.StringBuilder();
            long now = Buyer.ServerTime();
            bool red = RedEnabled;
            foreach (var s in Held.Sellers)
            {
                if (s == null) continue;
                int stateId = Held.IsSettled(s, now) ? 0xa2f : 0xa30;
                string sellerName = string.IsNullOrEmpty(s.Name) ? Common(0x573) : ShownName(s.Name);
                var tm = Ms2.Net.MsTime.LocalTm(s.Value88);
                string date = $"{tm.Year:0000}-{tm.Month:00}-{tm.Day:00}";
                string line = Common(0xa2e, date, sellerName, s.Value78,
                    ShopController.FormatCurrencyPrice(Model.Tables, red, 3, s.Value90),
                    Common(stateId),
                    ShopController.FormatCurrencyPrice(Model.Tables, red, 3, s.Value80));
                if (!string.IsNullOrEmpty(line)) sb.Append(line);
            }
            text = sb.ToString();
        }
        var box = MessageBoxQueue.Create(0x10, text, null, "");
        box.Title = Common(0xa31);
        ShowData(box);
    }

    /// <summary>meratmarketman.cpp:129-130: the sound of the settled sum's box (SetSound) and the system sound played with it.</summary>
    public const string CalculateSound = "Market_Caculate", EndSaleSound = "PC_ugc_endsale";

    /// <summary>PlaySystemSound(name, "") (@0x141276180).</summary>
    public Action<string> PlaySystemSound = UiSound.PlayName;

    void OnClickCalculateSales(object[] args)
    {
        if (BlockedAction(0x23)) return;
        bool start = args.Length > 0 && Rt.ToBoolean(args[0]);
        if (start)
        {
            // the run belongs to the manager and outlives this dialog, so its hooks are the session's, not the page's
            var send = Send; var show = ShowData; var time = Buyer.ServerTime; var play = PlaySystemSound;
            if (Held.StartSettlement(new MeratHeldProducts.Settlement(time,
                    id => send(new MeretMarketIdRequest(0x14, id)),
                    total =>
                    {
                        var box = MessageBoxQueue.Create(0, Common(0xa36, Money(total)), null, "");
                        box.Sound = CalculateSound;
                        show(box);
                        play?.Invoke(EndSaleSound);
                    },
                    () => show(MessageBoxQueue.Create(0, Common(0xa04), null, "")))))
                SetCollectState(1, Held.SettleableAmount(time()));
        }
        else if (Held.SetSellerState(0))
        {
            Held.ResetSettledTotal();
            SetCollectState(0, 0);
            RefreshSellerInfo();
        }
    }

    /// <summary>My shop after an answered 0x14 (CMeratMarketMan::OnSellerSettled @0x140d5d500, meratmarketman.cpp:2334-2360): the
    /// button follows the run's state (SetSellerState :955 tells the open market). The next request and the box of the sum are
    /// <see cref="MeratHeldProducts"/>'s: they come with the market closed too.</summary>
    public void OnSellerSettled(long id, int result, long amount) => ShowSettlementState();

    /// <summary>My shop after a refused 0x14 (HandleErrorByRequestKind @0x140d5fea0, meratmarketman.cpp:2749-2757); the boxes are
    /// <see cref="MeratHeldProducts"/>'s.</summary>
    public void OnMarketError(MeratMarketError err)
    {
        if (err is { Kind: 0x14 }) ShowSettlementState();
    }

    /// <summary>My shop after OnSellerList (@0x140d5cf10, meratmarketman.cpp:2250), whose RecalcSalesSums ends a run.</summary>
    public void OnSellerHistory() => ShowSettlementState();

    /// <summary>My shop after changed settlement days (OnSettleSettings, meratmarketman.cpp:2476-2494, and OnSellerVisible,
    /// uimeratmarketdialog.cpp:6454): a run ends and the collectable sum is counted again.</summary>
    public void OnSettleDaysChanged() => ShowSettlementState();

    void ShowSettlementState()
    {
        SetCollectState(Held.SellerState, Held.SellerState != 0 ? Held.SettleableAmount(Buyer.ServerTime()) : 0);
        RefreshSellerInfo();
    }

    void OnClickAddNewItem()
    {
        if (Held.Count >= MeratMarketRegisterDialogController.ProductCap)
        {
            ShowData(MessageBoxQueue.Create(0, Common(0xa29, MeratMarketRegisterDialogController.ProductCap), null, ""));
            return;
        }
        if (BlockedAction(0x21)) return;
        OpenRegisterDialog?.Invoke(0, default);
    }

    // ---- Basket commands (uimeratmarketdialog.cpp:3386, 4056, 4253-4370) -----------------------------------------------

    bool OnCommandBasket(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onclickbasketitem":
                if (args.Length > 0 && Held.GetBasketLine((int)Rt.ToNumber(args[0])) is { Product: { } bp }) PreviewProduct(bp);
                return true;
            case "onclickremovebasketitem":
                if (args.Length > 0) Held.RemoveBasketLine((int)Rt.ToNumber(args[0]));
                return true;
            case "onclickbuybasketitem": OnBuyBasketItem(args); return true;
            case "onclickbuybasketitemall": OnBuySelected(args, false); return true;
            case "onclickgiftbasketitemall": OnBuySelected(args, true); return true;
            default: return false;
        }
    }

    List<object> BuildBasketRows()
    {
        var rows = new List<object>(Held.Basket.Count);
        var env = RowEnv();
        for (int i = 0; i < Held.Basket.Count; i++)
        {
            var entry = Held.Basket[i];
            var row = MeratMarketRows.BasketRow(entry, i, env, HasAchieve, TaggedAchieveTitle, IsBlindProduct);
            if (row != null)
            {
                ApplyProductIcon(entry.Product, row);
                rows.Add(BasketRowObject(entry, row));
            }
        }
        return rows;
    }

    /// <summary>AddBasket (@0x14130f010, uimeratmarketdialog.cpp:6410): notice 0xa23 and refreshes basket page.</summary>
    public void OnBasketAdded(MeratBasketEntry entry, int index)
    {
        if (Host?.Entity == null || entry?.Product == null) return;
        Notice(Common(0xa23, ProductDisplayName(entry.Product)));
        if (loaded[6] && Page(6) is { } page)
        {
            var row = MeratMarketRows.BasketRow(entry, index, RowEnv(), HasAchieve, TaggedAchieveTitle, IsBlindProduct);
            if (row != null)
            {
                ApplyProductIcon(entry.Product, row);
                Host.Invoke(page, "addBasket", BasketRowObject(entry, row));
            }
        }
    }

    /// <summary>The object the basket page holds for a line, and its members.</summary>
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<MeratBasketEntry, Tuple<object, List<string>>> basketRows = new();

    object BasketRowObject(MeratBasketEntry entry, Dictionary<string, object> row)
    {
        object o = Host.ToAs(row);
        basketRows.AddOrUpdate(entry, Tuple.Create(o, row.Keys.ToList()));
        return o;
    }

    /// <summary>A basket line has a newer product: its row on a loaded basket page shows the new price. The movie has no call for it
    /// (its updateItemData is empty), so the row object it holds takes the values and the list draws again.</summary>
    public void OnBasketUpdated(MeratBasketEntry entry, int index)
    {
        if (Host?.Entity == null || !loaded[6] || Page(6) is not { } page || !basketRows.TryGetValue(entry, out var held)) return;
        var row = MeratMarketRows.BasketRow(entry, index, RowEnv(), HasAchieve, TaggedAchieveTitle, IsBlindProduct);
        if (row == null) return;
        ApplyProductIcon(entry.Product, row);
        foreach (string gone in held.Item2) if (!row.ContainsKey(gone)) Host.Set(held.Item1, gone, Rt.Undef);
        foreach (var (key, value) in row) Host.Set(held.Item1, key, value);
        basketRows.AddOrUpdate(entry, Tuple.Create(held.Item1, held.Item2.Union(row.Keys).ToList()));
        Host.Invoke(Host.Get(Host.Get(page, "m_itemList"), "dataProvider"), "invalidate");
    }

    /// <summary>RemoveBasket (@0x14130f310, uimeratmarketdialog.cpp:6441-6451): removes the basket row at
    /// <paramref name="index"/> from the loaded basket page.</summary>
    public void OnBasketRemoved(MeratKey key, int index)
    {
        if (Host?.Entity == null || (key.PremiumId <= 0 && key.UgcId <= 0) || !loaded[6] || Page(6) is not { } page) return;
        Host.Invoke(page, "removeBasket", MeratMarketRows.Key(key), index);
    }

    void OnClickBasket(object[] args)
    {
        if (args.Length == 0 || Rt.IsNullish(args[0])) return;
        var key = ExtractOid(args[0]);
        long seller = Tab == 5 ? CurrentSearchId() : 0;
        var p = Held.FindProduct(key, seller, IsCurrentShopTab());
        if (p == null) return;
        if (p.Kind == 1 && p.Ugc != null)
        {
            if (IsOwnUgc(p.Ugc)) { ShowData(MessageBoxQueue.Create(0, Common(0xa14), null, "")); return; }
            if (Region() != 3 && MeratHeldProducts.IsMusicType(p.Ugc)) { ShowData(MessageBoxQueue.Create(0, CommonKey("s_meratmarket_error_add_basket_by_music_score"), null, "")); return; }
        }
        if (p.Kind == 0 && p.Premium != null && MeratProductRules.HasLimit(p.Premium))
        {
            ShowData(MessageBoxQueue.Create(0, Common(0xa16), null, ""));
            return;
        }
        if (Held.Basket.Count >= MeratHeldProducts.BasketCap)
        {
            Notice(Common(0xa21, MeratHeldProducts.BasketCap));
            return;
        }
        int currency = MeratProductRules.BillCurrency(p);
        if (p.Kind == 0 && MeratPacks.Has(p.Premium)) OpenBasketBill(p, seller, currency);
        else Held.AddBasketLine(new MeratBasketEntry { Product = p, SellerId = seller, Currency = currency });
    }

    /// <summary>OnClickBasket's bill of a product with packs (uimeratmarketdialog.cpp:4100-4125, CreateBillParam type 4): the pack is picked
    /// first, then OnBillToBasket (@0x141308070) puts the row in the basket. Closing the bill puts nothing in.</summary>
    void OpenBasketBill(MeratProduct p, long seller, int currency)
    {
        if (OpenMarketBill == null || BillRow(p, seller, currency, 0, null) is not { } row) return;
        var param = new MarketBillParam
        {
            Type = 4, DialogId = UiId, Currency = MeratProductRules.PayTypeOfCurrency(currency), SourceKind = 2,
            Tooltip = (args, pa) => MeratProductTooltip.OfBillRow(Model, args, pa, Host?.Player?.Translate),
            Cancel = pa =>
            {
                foreach (var r in pa.Rows)
                {
                    // a page that came while the pack was picked: the line is of the product as it is sold now
                    var now = CurrentProduct(r);
                    if (PackGone(now, r.Option)) continue;
                    Held.AddBasketLine(new MeratBasketEntry { Product = now, SellerId = r.SellerId, Currency = MeratProductRules.BillCurrency(now), Option = r.Option });
                }
            },
        };
        param.Rows.Add(row);
        OpenMarketBill(param);
    }

    void OnBuyBasketItem(object[] args)
    {
        if (args.Length == 0 || Rt.IsNullish(args[0])) return;
        int idx = (int)Rt.ToNumber(Host.Get(args[0], "index"));
        if (Held.GetBasketLine(idx) is not { Product: { } p } entry) return;
        OpenBuyBill(new[] { (p, entry.SellerId, entry.Currency) }, 1, 2, new[] { entry });
    }

    void OnBuySelected(object[] args, bool gift)
    {
        var items = new List<(MeratProduct, long, int)>();
        var lines = new List<MeratBasketEntry>();
        if (args.Length > 0 && !Rt.IsNullish(args[0]))
        {
            int len = (int)Rt.ToNumber(Host.Get(args[0], "length"));
            for (int i = 0; i < len; i++)
            {
                var el = Host.Get(args[0], i.ToString(CultureInfo.InvariantCulture));
                if (Rt.IsNullish(el)) continue;
                int idx = (int)Rt.ToNumber(Host.Get(el, "index"));
                if (Held.GetBasketLine(idx) is { Product: { } p } entry)
                {
                    items.Add((p, entry.SellerId, entry.Currency));
                    lines.Add(entry);
                }
            }
        }
        if (items.Count == 0)
        {
            ShowData(MessageBoxQueue.Create(0, gift ? CommonKey("s_meratmarket_basket_empty_giftall") : Common(0xa22), null, ""));
            return;
        }
        OpenBuyBill(items, gift ? 2 : 1, 2, lines);
    }

    // ---- Bookmark commands (uimeratmarketdialog.cpp:3427, 2986-3092, 3982, 4373-4468, 6196-6215) -----------------------

    bool OnCommandBookmark(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onclickremoveseller":
                if (args.Length > 0 && long.TryParse(Rt.ToString(args[0]), NumberStyles.Integer, CultureInfo.InvariantCulture, out long rid) && rid > 0)
                    Send(new MeretMarketIdRequest(0x18, rid));
                return true;
            case "onchangeindexseller":
                if (args.Length > 0)
                {
                    long.TryParse(Rt.ToString(args[0]), NumberStyles.Integer, CultureInfo.InvariantCulture, out selectedSellerId);
                    string sname = args.Length > 1 ? (Rt.ToString(args[1]) ?? "") : "";
                    if (sname.Length > 0 && args.Length > 2 && !Rt.IsNullish(args[2]))
                        Host.Set(args[2], "text", Common(0xa10, sname));
                }
                return true;
            case "ongetsellerproductlist":
                if (args.Length > 0 && long.TryParse(Rt.ToString(args[0]), NumberStyles.Integer, CultureInfo.InvariantCulture, out long sid) && sid > 0)
                    Send(new MeretMarketIdRequest(0x19, sid));
                return true;
            case "onrightclickseller":
                if (args.Length >= 4)
                {
                    float x = (float)Rt.ToNumber(args[0]), y = (float)Rt.ToNumber(args[1]);
                    long.TryParse(Rt.ToString(args[2]), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cid);
                    string cname = RealName(Rt.ToString(args[3]));
                    if (cid > 0) OpenSellerPopup?.Invoke(x, y, cid, cname);
                }
                return true;
            default: return false;
        }
    }

    /// <summary>FUN_141028be0(character, picture, 0, ""): the picture to draw for a saved seller; a missing one starts its download.</summary>
    public Func<long, string, string> ProfileImagePath = (_, _) => "";

    /// <summary>A profile image arrived (@0x1412ed430, uimeratmarketdialog.cpp:1303): the saved seller's row draws it.</summary>
    public void OnProfileImage(long characterId, string path)
    {
        if (Host?.Entity == null || IsClosed || !loaded[5] || Page(5) is not { } page) return;
        Host.Invoke(page, "updateProfile", Host.Obj(("charSN", characterId.ToString(CultureInfo.InvariantCulture)), ("imgpath", path ?? "")));
    }

    List<object> BuildSellerRows()
    {
        var rows = new List<object>();
        string cap = Model?.Tables.Common(0x9de);
        foreach (var entry in Held.BookMarkEntries)
            if (MeratMarketRows.SellerRow(entry.Info, cap, Model, ProfileImagePath) is { } r) rows.Add(Host.ToAs(r));
        return rows;
    }

    /// <summary>UpdateSellerList (@0x14130ed10, uimeratmarketdialog.cpp:6374): refreshes tab 5 seller list.</summary>
    public void UpdateSellerList()
    {
        if (Host?.Entity == null || IsClosed || !loaded[5] || Page(5) is not { } page) return;
        Host.Invoke(page, "buildSellerList", ToArray(BuildSellerRows()));
    }

    /// <summary>ShowSellerProducts (@0x141304270, uimeratmarketdialog.cpp:4422): called on 0x17 OnBookMarkAdded.</summary>
    public void ShowSellerProducts(long sellerId)
    {
        if (Host?.Entity == null || Held.FindBookMark(sellerId) is not { Info: { } bm } entry) return;
        string msg = Common(0xa1d, ShownName(bm.Name));
        ShowData(MessageBoxQueue.Create(0, msg, null, ""));
        ChatNotice(msg);
        var rows = new List<object>();
        var env = RowEnv();
        foreach (var p in entry.Products)
            if (MeratMarketRows.Product(p, env, false, HasAchieve, TaggedAchieveTitle, IsBlindProduct) is { } r)
            {
                ApplyProductIcon(p, r);
                rows.Add(Host.ToAs(r));
            }
        var sellerRow = MeratMarketRows.SellerRow(bm, Model?.Tables.Common(0x9de), Model, ProfileImagePath);
        if (Page(5) is { } page && sellerRow != null)
            Host.Invoke(page, "addSellerComplete", Host.ToAs(sellerRow), ToArray(rows), rows.Count, true);
    }

    /// <summary>ShowSellerShop (@0x1412fa950, uimeratmarketdialog.cpp:2986): called on 0x19 OnBookMarkUpdated.</summary>
    public void ShowSellerShop(long sellerId, bool force)
    {
        if (Host?.Entity == null || Held.FindBookMark(sellerId) is not { } entry) return;
        if (entry.Products.Count == 0 && !force) { Send(new MeretMarketIdRequest(0x19, sellerId)); return; }
        var rows = new List<object>();
        var env = RowEnv();
        foreach (var p in entry.Products)
            if (MeratMarketRows.Product(p, env, false, HasAchieve, TaggedAchieveTitle, IsBlindProduct) is { } r)
            {
                ApplyProductIcon(p, r);
                rows.Add(Host.ToAs(r));
            }
        if (Page(5) is { } page)
            Host.Invoke(page, "buildSellerItemList", sellerId.ToString(CultureInfo.InvariantCulture), ToArray(rows), rows.Count, true, "");
    }

    /// <summary>OnRemoveSellerComplete (@0x14130de20, uimeratmarketdialog.cpp:6196): called on 0x18 OnBookMarkRemoved.</summary>
    public void OnRemoveSellerComplete(long sellerId)
    {
        if (Host?.Entity == null || !loaded[5] || Page(5) is not { } page) return;
        Host.Invoke(page, "removeSellerComplete", sellerId.ToString(CultureInfo.InvariantCulture));
    }

    void OnClickBookMark(object[] args)
    {
        if (args.Length == 0) return;
        if (!long.TryParse(Rt.ToString(args[0]), NumberStyles.Integer, CultureInfo.InvariantCulture, out long id) || id <= 0) return;
        if (Held.HasBookMark(id)) { ShowData(MessageBoxQueue.Create(0, Common(0xa02), null, "")); return; }
        Send(new MeretMarketIdRequest(0x17, id));
    }

    // ---- Buy, RandomSalePick, Recipe, ExtraButton, Banner, ShowProduct, Tooltip ----------------------------------------

    /// <summary>CDBPremiumProduct::IsRandomSaleExpired (@0x1406a0090, meratmarketbasketinfo.cpp:830-837):
    /// expired when RandomSale == 0 or RandomSaleDay is not on the current server day (IsNotRecentDayChange).</summary>
    public bool IsRandomSaleExpired(MeratPremiumProduct p) => MeratProductRules.IsRandomSaleExpired(p, Buyer.ServerTime());

    /// <summary>OnClickBuy (@0x1412ffb80, uimeratmarketdialog.cpp:3819-3860). The limited tab goes its own way (OnBuyProduct
    /// @0x141305ce0, ShowBuyBill @0x1413061b0, :4640-4700): the ad product's bill of type 3 at once, no word to the server first, no random
    /// sale kept in the bill and no preview.</summary>
    void OnClickBuy(object[] args)
    {
        if (args.Length == 0 || Rt.IsNullish(args[0])) return;
        var key = ExtractOid(args[0]);
        if (Tab == 7)
        {
            if (Held.FindAdProduct(key) is { } ad) OpenBuyBill(new[] { (ad, 0L, ExtractPriceType(args[0], ad)) }, 3, 1);
            return;
        }
        long seller = CurrentSearchId();
        var product = Held.FindProduct(key, seller, IsCurrentShopTab());
        if (product == null) return;
        SendRandomSaleRequest(product);
        if (product.Kind == 0 && product.Premium is { Type: 7 or 8 } rand && IsRandomSaleExpired(rand))
        {
            Notice(CommonKey("s_meratmarket_error_random_expired"));
            return;
        }
        int currency = ExtractPriceType(args[0], product);
        OpenBuyBill(new[] { (product, seller, currency) }, 1, 1, clicked: product);
        ShowProduct(product);
    }

    /// <summary>SendRandomSaleRequest (uimeratmarketdialog.cpp:2801-2849): the buy click on a product, told to the server before anything
    /// is checked: mode 0x6f for a type 6 product, 0x73 for type 7 / 8, else 0x76. A UGC product has an empty premium part, so its 0x76
    /// holds two zeros. The client waits for no answer.</summary>
    void SendRandomSaleRequest(MeratProduct product)
    {
        var p = product.Kind == 0 ? product.Premium : null;
        if (p is { Type: 6 }) Send(MeretMarketRandomSaleRequest.From(0x6f, p, Buyer.ServerTime()));
        else if (p is { Type: 7 or 8 }) Send(MeretMarketRandomCouponRequest.From(0x73, p));
        else Send(new MeretMarketSaleProductRequest(p?.Id ?? 0, p?.ParentId ?? 0));
    }

    /// <summary>OnClickRandomSalePick (@0x1413000d0, uimeratmarketdialog.cpp:3867): sends mode 0x72 for type 7 / 8.</summary>
    void OnClickRandomSalePick(object[] args)
    {
        if (args.Length == 0 || Rt.IsNullish(args[0])) return;
        var key = ExtractOid(args[0]);
        var product = Held.FindProduct(key, CurrentSearchId(), IsCurrentShopTab());
        if (product == null) return;
        if (product.Kind != 0 || product.Premium is not { Type: 7 or 8 } prem)
        {
            Notice(CommonKey("s_meratmarket_error_random_create_fail"));
            return;
        }
        if (!IsRandomSaleExpired(prem))
        {
            Notice(CommonKey("s_meratmarket_error_random_already_exist"));
            return;
        }
        Send(new MeretMarketRandomCouponPickRequest(prem.Id, (byte)prem.Type));
    }

    /// <summary>OnClickRecipe (@0x141301360, uimeratmarketdialog.cpp:3994): opens UIMaidRecipeListDialog (0x4ecb).</summary>
    void OnClickRecipe(object[] args)
    {
        if (args.Length < 2) return;
        string idStr = args[1] is string s ? s : Rt.ToString(args[1]) ?? "";
        if (!int.TryParse(idStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int itemId)) return;
        if (Model?.Tables.Items.Get(itemId) is not { MaidId: > 0 } data) return;
        var (dx, dy) = OpenPosition();
        OpenMaidRecipe?.Invoke(data.MaidId, dx + 90f, dy + 240f);
    }

    /// <summary>OnClickBanner (@0x141302490, uimeratmarketdialog.cpp:4127): the clicked banner opens by its link kind and its
    /// target text (OpenBanner(m_nKind, m_strName3)); the banner's product is not previewed.</summary>
    void OnClickBanner(object[] args)
    {
        if (args.Length == 0) return;
        if (FindBanner(Rt.ToString(args[0]) ?? "") is not { } b) return;
        OpenBanner(b.Kind, b.Name3);
    }

    /// <summary>OpenBanner (@0x141310d30, uimeratmarketdialog.cpp:6772): before the movie is loaded the kind and the target are
    /// held (m_4f8 / m_500) for the load's end; else 1 opens the address (ShopBanner::OpenBannerLink @0x141348160), 3 the tab and
    /// category, 4 a text search, 5 a serial search. Kind 2 ("product") and 0 do nothing.</summary>
    public void OpenBanner(int kind, string target)
    {
        target ??= "";
        if (!loadDone)
        {
            pendingBannerKind = kind;
            pendingBannerTarget = target;
            return;
        }
        switch (kind)
        {
            case 1: OpenUrl(target); break;
            case 3: OpenBannerProduct(target); break;
            case 4: OpenBannerSeller(target); break;
            case 5: OpenBannerSearch(target); break;
        }
    }

    /// <summary>FUN_14025a680 (@0x14025a680, commonstringtable.cpp:1044) with ",": CString::Tokenize, so empty tokens are skipped.</summary>
    static string[] BannerTokens(string target) => target.Split(',', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>OpenBannerProduct (@0x1412ee920, uimeratmarketdialog.cpp:1489), the "changeTab" banner: "tab[,category]" as a
    /// category query (m_nCategory 3) on that tab.</summary>
    void OpenBannerProduct(string target)
    {
        var tokens = BannerTokens(target);
        if (tokens.Length == 0) return;
        int tab = TabFromName(tokens[0]);
        if (tab == 9) return;
        int category = tokens.Length >= 2 ? Ms2.Formats.Options.GraphicOptionPage.Wtoi(tokens[1]) : 0;   // FUN_1407181a0, _wtoi
        ClearQuery();
        queryCategory = category;
        queryKind = 3;
        queryTab = tab;
        queryActive = category != 0;   // SearchQuery::IsActive (@0x141315f60): m_30 != 0
        queryOpened = true;
        RunQuery();
    }

    /// <summary>OpenBannerSeller (@0x1412eeaa0, uimeratmarketdialog.cpp:1510), the "searchByStr" banner: the first token, trimmed,
    /// as a text query (m_nCategory 4), which RunQuery moves to the search tab.</summary>
    void OpenBannerSeller(string target)
    {
        var tokens = BannerTokens(target);
        if (tokens.Length < 1) return;
        ClearQuery();
        queryText = tokens[0].Trim();
        queryKind = 4;
        queryOpened = true;
        RunQuery();
    }

    /// <summary>OpenBannerSearch (@0x1412eebe0, uimeratmarketdialog.cpp:1526), the "searchBySN" banner: "tab,category,text,sn[,sn..]"
    /// with at least four tokens; a category of -1 or a listed one (<see cref="IsListedCategory"/>); the serials go to the movie
    /// as marketSN, the designers' tab marks them UGC (m_48).</summary>
    void OpenBannerSearch(string target)
    {
        var tokens = BannerTokens(target);
        if (tokens.Length < 4) return;
        int tab = TabFromName(tokens[0]);
        if (tab == 9) return;
        int category = Ms2.Formats.Options.GraphicOptionPage.Wtoi(tokens[1]);
        if (category != -1 && !IsListedCategory(category)) return;
        ClearQuery();
        queryMarketSn = string.Join(",", tokens, 3, tokens.Length - 3);
        queryText = tokens[2].Trim();
        queryCategory = category;
        queryKind = 5;
        queryTab = tab;
        queryIsUgc = tab == 3;
        queryActive = category != 0;
        queryOpened = true;
        RunQuery();
    }

    /// <summary>OnClickExtraButton (@0x1413025a0, uimeratmarketdialog.cpp:4145-4186), by the product's button kind (m_n158): 0 the shop of
    /// the coin its gacha box takes (ItemGachaBoxTable::FUN_14059e6a0), 1 the payback window, 2 the product's address. The global client (@0x140a2e190)
    /// answers 1 only.</summary>
    void OnClickExtraButton(object[] args)
    {
        if (args.Length == 0 || Rt.IsNullish(args[0])) return;
        var key = ExtractOid(args[0]);
        if (Held.FindProduct(key, CurrentSearchId(), IsCurrentShopTab()) is not { Kind: 0, Premium: { } prem }) return;
        if (Gms2 && prem.Value158 != 1) return;
        switch (prem.Value158)
        {
            case 0:
                if (MeratProductRules.GachaCoinItem(prem.ItemId, Model) is > 0 and int coin)
                {
                    OpenCoinShop?.Invoke(coin);
                    askedCoin = coin;
                    coinShopDue = Clock() + CoinShopWaitMs;
                }
                break;
            case 1: TogglePayback?.Invoke(); break;
            case 2: if (!string.IsNullOrEmpty(prem.Text160)) OpenWebPage?.Invoke(prem.Text160); break;
        }
    }

    internal const int CoinShopWaitMs = 3000;
    int askedCoin, coinShopDue;

    /// <summary>A server may answer the coin shop's request with nothing (the player has no such coin, or no shop sells it): the button says
    /// so then. The original stays silent.</summary>
    void TickCoinShop()
    {
        if (askedCoin == 0) return;
        if (ShopOpened?.Invoke() == true) { askedCoin = 0; return; }
        if (unchecked(Clock() - coinShopDue) < 0) return;
        int coin = askedCoin;
        askedCoin = 0;
        Notice(HeldCount?.Invoke(coin) == 0
            ? CommonKey("s_itemgacha_dialog_not_enough_capsulemachine", Model.Tables.ItemName(coin) ?? "")
            : CommonKey("s_itemgacha_dialog_err_unknown"));
    }

    /// <summary>OnBlindTarget (@0x14130ba70, uimeratmarketdialog.cpp:5851-5863): a reported product (NotifyBlindTarget) is
    /// found in the current search (FindProduct) and its row redrawn (ShowProduct), blinded by the list entry the report wrote;
    /// false when the movie is not loaded or the product is not held.</summary>
    public bool OnBlindTarget(MeratKey key)
    {
        if (Host?.Entity == null || Held == null) return false;
        if (Held.FindProduct(key, CurrentSearchId(), IsCurrentShopTab()) is not { } p) return false;
        ShowProduct(p);
        return true;
    }

    /// <summary>Streamer mode switched: the saved sellers' names again. A product's seller is not drawn; a report reads it from the held product.</summary>
    public override void OnStreamerModeChanged() => UpdateSellerList();

    /// <summary>ShowProduct (@0x1412ebc40, uimeratmarketdialog.cpp:1060): refreshes a single product row on its page
    /// using ASMeratMarketLimitedProduct::vfunc_2 (@0x1409be1f0) for limited/home cards.</summary>
    public void ShowProduct(MeratProduct p)
    {
        if (Host?.Entity == null || p == null) return;
        var env = RowEnv();
        if (p.Kind == 0 && p.Premium is { Type: 3 })
        {
            if (Page(7) is { } p7 && MeratMarketRows.Update(p, env, home: false) is { } r7) Host.Invoke(p7, "updateItemData", Host.ToAs(r7));
        }
        else if ((p.Kind == 0 && p.Premium is { Type: 6 or 7 or 8 }) || Tab == 0)
        {
            if (Page(0) is { } p0 && MeratMarketRows.Update(p, env, home: true) is { } r0) Host.Invoke(p0, "updateItemData", Host.ToAs(r0));
        }
        else if (Page(Tab) is { } pt && MeratMarketRows.Product(p, env, Tab == 4, HasAchieve, TaggedAchieveTitle, IsBlindProduct) is { } rt)
        {
            ApplyProductIcon(p, rt);
            Host.Invoke(pt, "updateItemData", Host.ToAs(rt));
        }
    }

    /// <summary>CMeratMarketMan::RefreshRandomSaleProducts (@0x140d553a0, meratmarketman.cpp:690-717), invoked once
    /// per server second from UIMeratMarketDialog::vfunc_72 (@0x1412eb730, uimeratmarketdialog.cpp:974-985): refreshes
    /// type 7 / 8 cards on day rollover and clears expired active picks.</summary>
    public void RefreshRandomSaleProducts(long now)
    {
        if (Held == null) return;
        bool dayChanged = lastRandomRefreshTime != 0 && Ms2.Net.MsTime.IsNotRecentDayChange(lastRandomRefreshTime, now) != 0;
        var list = Held.Premium;
        for (int i = 0; i < list.Count; i++)
        {
            var p = list[i];
            if (p == null || p.Kind != 0 || p.Premium is not { Type: 7 or 8 } prem) continue;
            if (dayChanged)
            {
                if (prem.RandomSale != 0 && MeratProductRules.IsRandomSaleExpired(prem, now)) prem.RandomSale = 0;
                ShowProduct(p);
                continue;
            }
            if (prem.RandomSale == 0 || !MeratProductRules.IsRandomSaleExpired(prem, now)) continue;
            prem.RandomSale = 0;
            ShowProduct(p);
        }
        lastRandomRefreshTime = now;
    }

    /// <summary>Opens UIRandomCoupon (0x4f99) with (mode, value, couponKind, sellDayText, product) from mode 0x72
    /// (CMeratMarketMan::OnRandomCouponPick, meratmarketman.cpp:2581).</summary>
    public Action<int, int, int, string, MeratProduct> OpenRandomCouponPick;

    /// <summary>CMeratMarketMan::OnRandomCouponPick (@0x140d5e970, meratmarketman.cpp:2581, mode 0x72): updates the
    /// held type 7 (payback) or type 8 (discount) product and hands it to UIRandomCoupon.</summary>
    public void OnRandomCouponPick(MeratRandomPick pick)
    {
        if (pick == null || Held == null) return;
        var product = Held.FindProduct(new MeratKey(pick.ProductId, 0));
        if (product == null || product.Kind != 0 || product.Premium is not { Type: 7 or 8 } prem) return;
        prem.RandomSale = pick.Sale;
        prem.RandomRate = pick.Rate;
        prem.RandomCount = pick.Count;
        prem.RandomSaleDay = pick.SaleDay;
        string sellDay = MeratProductRules.RandomSellDayText(Model, prem);
        if (prem.Type == 7)
        {
            long payback = MeratProductRules.PaybackPrice(prem.SalePrice, prem.RandomRate);
            OpenRandomCouponPick?.Invoke(1, (int)payback, pick.Count, sellDay, product);
        }
        else
        {
            OpenRandomCouponPick?.Invoke(2, pick.Rate, pick.Count, sellDay, product);
        }
    }

    /// <summary>CDBPremiumProduct::GetPaybackPrice (@0x1406a0270) / FUN_1406a6150 (meratmarketbasketinfo.cpp:871,2683).</summary>
    public static long ComputePaybackPrice(long salePrice, int rate) => MeratProductRules.PaybackPrice(salePrice, rate);

    /// <summary>OnProductSelected (@0x14130ea00, uimeratmarketdialog.cpp:6335): called by UIRandomCoupon onButtonShow.</summary>
    public void OnProductSelected(MeratProduct p)
    {
        if (Host?.Entity == null || p == null) return;
        ShowProduct(p);
    }

    /// <summary>vfunc_49 (@0x1412ec1e0, uimeratmarketdialog.cpp:1107): m_bgCalculate charge tooltip on tab 4, else item tooltip.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (args == null || args.Length == 0 || Model == null) return null;
        string name = Rt.ToString(args[0]) ?? "";
        if (Tab == 4 && string.Equals(name, "m_bgCalculate", StringComparison.Ordinal))
        {
            long charge = Held.SalesTotal;
            string timeText = ShopController.FormatCurrencyPrice(Model.Tables, RedEnabled, 3, charge);
            string tableText = MeratMarketRows.FormatChargeTable(Held.CostTable, Model, true, charge);
            string full = Common(0x9df, timeText, tableText);
            var tip = new AsTooltip();
            tip["tooltip"] = "export_common_tooltip_tooltipText";
            tip["text"] = full;
            tip["offsetX"] = 0;
            tip["offsetY"] = 0;
            tip["offDelay"] = -1;
            tip.SetTooltipAlign(5);
            return tip;
        }
        var key = MeratMarketRows.ParseKey(name);
        MeratProduct p = Tab switch
        {
            4 => Held.Find(key),
            6 when args.Length > 1 => Held.GetBasketLine((int)Rt.ToNumber(args[1]))?.Product,
            7 => Held.FindAdProduct(key),
            _ => Held.FindProduct(key, CurrentSearchId(), IsCurrentShopTab()),
        };
        return MeratProductTooltip.Of(Model, p, Host?.Player?.Translate, plain: Tab == 4);   // GetProductTooltip (@0x14130b770, :5804)
    }

    // ---- Bill preparation & purchase queue (uimeratmarketcommon.cpp:543, 685, 1139; meratmarketman.cpp:3037) ----------

    bool IsOwnUgc(MeratUgcProduct u)
    {
        if (u?.User == null) return false;
        long acc = AccountId(), chr = CharacterId();
        return (acc != 0 && u.User.AccountId == acc) || (chr != 0 && u.User.CharacterId == chr);
    }

    string ProductDisplayName(MeratProduct p) => p.Kind == 1
        ? MeratMarketRows.ProductName(p, Model)
        : Model?.Tables.ItemNameInFiles(p.Premium?.ItemId ?? 0) is { Length: > 0 } n ? n
        : p.Premium?.Name is { Length: > 0 } sent ? sent : Model?.Tables.ItemName(p.Premium?.ItemId ?? 0) ?? "";

    /// <summary>FUN_140ec0c70 (uimeratmarketcommon.cpp:1139) + CreateBillParam (uimeratmarketdialog.cpp:5015):
    /// validates UGC state/ownership, premium availability/limits and affordability, then opens MarketBillDialog (0x4f17).
    /// <paramref name="validate"/> false: a caller that opens the bill unchecked (the buy checks each product again).
    /// <paramref name="clicked"/>: the product of the buy click, which the bill keeps when it is a random sale or a random coupon.</summary>
    public bool OpenBuyBill(IReadOnlyList<(MeratProduct Product, long SellerId, int Currency)> entries, int billType, int sourceKind,
        IReadOnlyList<MeratBasketEntry> basketLines = null, bool validate = true, MeratProduct clicked = null)
    {
        if (entries == null || entries.Count == 0 || OpenMarketBill == null) return false;
        var param = new MarketBillParam
        {
            Type = billType,
            DialogId = UiId,
            Currency = MeratProductRules.PayTypeOfCurrency(entries[0].Currency),
            SourceKind = sourceKind,
            Gift = false,
            RandomSaleProduct = clicked is { Kind: 0, Premium.Type: 6 } ? clicked : null,
            RandomCouponProduct = clicked is { Kind: 0, Premium.Type: 7 or 8 } ? clicked : null,
        };
        bool anyUgc = false;
        for (int entryIndex = 0; entryIndex < entries.Count; entryIndex++)
        {
            var (p, seller, currency) = entries[entryIndex];
            if (p == null) continue;
            var line = basketLines != null && entryIndex < basketLines.Count ? basketLines[entryIndex] : null;
            int option = line?.Option ?? 0;   // SetBasketInfo (asbilldata.cpp:399)
            if (PackGone(p, option)) return false;
            if (validate && !ValidateCanBuyProduct(p, currency, option)) return false;
            if (BillRow(p, seller, currency, option, line) is not { } row) return false;
            if (p.Kind == 1) anyUgc = true;
            param.Rows.Add(row);
        }
        if (param.Rows.Count == 0) return false;
        // TMarketBillDataParam::FUN_140eab940 (uimarketbilldialog.cpp:242-245): m_b2c = Feature(0x45) && any row EnableGift;
        // TMeratMarketBillDataParam::SetGift (uimeratmarketcommon.cpp:1203, uimeratmarketdialog.cpp:3972,4279): m_bGift = anyUgc (noticeKey).
        param.Gift = Feature(0x45) && param.Rows.Any(r => r.EnableGift);
        param.HasUgc = anyUgc;
        param.Buy = (pa, _) => QueueMarketBuys(pa, false, "", "");
        param.Tooltip = (args, pa) => MeratProductTooltip.OfBillRow(Model, args, pa, Host?.Player?.Translate);
        param.GiftBuy = (pa, _, name, msg) => QueueMarketBuys(pa, true, name, msg);
        OpenMarketBill(param);
        return true;
    }

    /// <summary>ASMeratMarketBuyBillData::SetProductInfo (@0x1409ac360, asbilldata.cpp): the bill row of a product and the pack
    /// <paramref name="option"/> of it, null for a pack the product does not have.</summary>
    MarketBillRow BillRow(MeratProduct p, long seller, int currency, int option, MeratBasketEntry line)
    {
        int itemId = p.Kind == 1 ? (p.Ugc?.ItemId ?? 0) : (p.Premium?.ItemId ?? 0);
        int rarity = p.Kind != 1 ? (p.Premium?.Grade ?? 0) : Model != null ? MeratProductTooltip.ItemGrade(Model.Tables, itemId) : 0;
        var preview = Model != null ? Item.Create(Model.Tables.Items, itemId, rarity) : null;
        var icon = new List<(string, object)>();
        if (preview != null && Model != null) ItemSlot.Build(icon, preview, Model.HasLocalPlayer, 0x415, Model, Model.ItemSlotSources);
        // UGC uses CUgcMarketProduct::FUN_1408963f0 (0x45 && 0x46 && !own) (asbilldata.cpp:391-392, 424-425);
        // Premium uses CMeratMarketPremiumProduct::IsGiftable(0) (0x45 && 0x47 && Giftable != 0 && BuyLimit == 0 && Type == 1).
        bool gift = p.Kind == 1
            ? MeratProductRules.IsUgcGiftable(IsOwnUgc(p.Ugc), Feature, Shutdown)
            : MeratProductRules.IsPremiumGiftable(p.Premium, Feature, Shutdown);
        var row = new MarketBillRow
        {
            ItemId = itemId,
            Name = ProductDisplayName(p),
            Icon = icon,
            // ASMeratMarketBuyBillData::FUN_1409ac6f0 (@0x1409ac6f0, asbilldata.cpp:416-421): type 7 payback amount.
            RandomPayback = RandomPayback(p),
            PayType = MeratProductRules.PayTypeOfCurrency(currency),
            SerialId = p.Key.PremiumId != 0 ? p.Key.PremiumId : (int)p.Key.UgcId,
            MarketProduct = p,
            HeldProduct = Held.FindProduct(p.Key, seller, IsCurrentShopTab()),
            SellerId = seller,
            BasketLine = line,
            EnableGift = gift,
        };
        if (p.Kind != 1 && p.Premium is { } m) return MeratPacks.Fill(row, PacksOf(m), option, Model) ? row : null;
        row.Price = row.PrevPrice = p.Ugc?.Price ?? 0;
        return row;
    }

    static long RandomPayback(MeratProduct p) =>
        p is { Kind: 0, Premium: { Type: 7 } m } ? MeratProductRules.PaybackPrice(m.SalePrice, m.RandomRate) : 0;

    List<MeratPack> PacksOf(MeratPremiumProduct m) => MeratPacks.Of(m, Model?.Tables, SalePrice);

    /// <summary>The product has no such pack any more: the box says it is not on sale.</summary>
    bool PackGone(MeratProduct p, int option)
    {
        if (option == 0 || p is not { Kind: 0, Premium: { } m } || MeratPacks.Find(PacksOf(m), option) != null) return false;
        ShowData(MessageBoxQueue.Create(0, CommonKey("s_meratmarket_error_result_buy_not_sale"), null, ""));
        return true;
    }

    /// <summary>The product as the market holds it now: a page that came while the bill was open brings a newer one. A basket line has the
    /// newest that came.</summary>
    MeratProduct CurrentProduct(MarketBillRow r)
    {
        if (r.BasketLine != null) return r.BasketLine.Product;
        var held = Held.FindProduct(r.MarketProduct.Key, r.SellerId, IsCurrentShopTab());
        return held == null || ReferenceEquals(held, r.HeldProduct) ? r.MarketProduct : held;
    }

    /// <summary>The bill's price is still the price of what the row names. False when a sale event began or ended, or a newer page changed
    /// the price, the currency, the payback or the pieces, or dropped the pack.</summary>
    bool PriceStands(MarketBillRow r) => CurrentProduct(r) switch
    {
        { Kind: 1, Ugc: { } u } => u.Price == r.Price,
        { Premium: { } m } now => RandomPayback(now) == r.RandomPayback
            && MeratPacks.Stands(PacksOf(m), PacksOf(r.MarketProduct.Premium), r.Option, r.Price),
        _ => false,
    };

    bool ValidateCanBuyProduct(MeratProduct p, int currency, int option = 0)
    {
        if (p.Kind == 1 && p.Ugc is { } u)
        {
            if (u.State == 4) { ShowData(MessageBoxQueue.Create(0, Common(0xa15), null, "")); return false; }
            if (u.State == 3) { ShowData(MessageBoxQueue.Create(0, Common(0xa0e), null, "")); return false; }
            if (IsOwnUgc(u)) { ShowData(MessageBoxQueue.Create(0, Common(0xa14), null, "")); return false; }
            if (!CanAfford(MeratProductRules.PayTypeOfCurrency(currency), u.Price, IsMusic(p))) return false;
            return true;
        }
        if (p.Kind == 0 && p.Premium is { } m)
        {
            // FUN_140ec0c70 (uimeratmarketcommon.cpp:1170-1179): limit sold-out pre-check before CanBuyProduct.
            if (MeratProductRules.HasLimit(m) && MeratProductRules.IsSoldOut(m))
            {
                Notice(Common(0xa17));
                return false;
            }
            long now = Buyer.ServerTime();
            // CMeratMarketMan::CanBuyPremiumProduct (@0x140d5b280, meratmarketman.cpp:1745-1762):
            // exact order: job -> level -> PC bang -> achievement -> sold-out/selling/eventPeriod.
            if (!MeratProductRules.CheckCanBuyPremium(
                Model?.Tables,
                m.JobFlags, m.MinLevel, m.MaxLevel, m.PcCafe,
                m.AchievementId, m.AchievementRank,
                MeratProductRules.IsSoldOut(m), MeratProductRules.IsSelling(m, now), MeratProductRules.IsEventPeriod(m, now),
                Buyer.JobGroup(), Buyer.Level(), Buyer.LevelCap(), PcBangGrade(),
                HasAchieve, TaggedAchieveTitle,
                CommonKey, Common, Notice))
                return false;
            long price = option == 0 ? SalePrice(m) : MeratPacks.Find(PacksOf(m), option)?.SalePrice ?? 0;
            if (!CanAfford(MeratProductRules.PayTypeOfCurrency(currency), price)) return false;
            return true;
        }
        return false;
    }

    static bool IsMusic(MeratProduct p) => p is { Kind: 1, Ugc: { } u } && MeratHeldProducts.IsMusicType(u);

    /// <summary>The refusal in data without its text (GMS2).</summary>
    internal const string ScoreGradeText = "Music scores cannot be purchased with event merets.";

    /// <summary>CanAffordProduct (@0x140ebc630, uimeratmarketcommon.cpp:365): <paramref name="music"/>, a player's score, takes only the
    /// first three kinds of merat (FUN_1406a6140, mask 7); when all kinds together would do, its own message says so.</summary>
    bool CanAfford(int payType, long price, bool music = false)
    {
        if (price <= 0) return true;
        if (music)
        {
            if ((ScoreBalance ?? BlueBalance)() >= price) return true;
            if (BlueBalance() >= price)
            {
                string grade = CommonKey("s_meratmarket_buy_fail_music_score_by_merat_grade");
                ShowData(MessageBoxQueue.Create(0, string.IsNullOrEmpty(grade) ? ScoreGradeText : grade, null, ""));
                return false;
            }
            Notice(CommonKey("s_err_lack_merat"));
            return false;
        }
        long have = payType == 9 ? RedBalance() : BlueBalance();
        if (have >= price) return true;
        Notice(CommonKey(payType == 9 ? "s_err_lack_redmerat" : "s_err_lack_merat"));
        return false;
    }

    /// <summary>FUN_140ebded0 / FUN_140ebef60 (uimeratmarketcommon.cpp:543 / :685) + CMeratMarketBuy::FUN_140d604c0
    /// (meratmarketman.cpp:3037): checks affordability, bag room and per-product rules, then queues exact MeretMarketBuy packets. A price
    /// that changed under the open bill is refused with the text of the server's own refusal: the client sends the old price.</summary>
    void QueueMarketBuys(MarketBillParam pa, bool gift, string name, string message)
    {
        if (pa == null || pa.Rows.Count == 0) return;
        var rows = new List<MarketBillRow>();
        foreach (var r in pa.Rows)
        {
            // FUN_140ebef60 (uimeratmarketcommon.cpp:712): gift mode filters by spBill->IsChecked() (m_b40 = EnableGift).
            if (gift && !r.EnableGift) continue;
            if (r.MarketProduct != null) rows.Add(r);
        }
        if (rows.Count == 0) return;
        if (!rows.TrueForAll(PriceStands))
        {
            ShowData(MessageBoxQueue.Create(0, CommonKey("s_meratmarket_error_result_buy_change_price"), null, ""));
            return;
        }
        if (!gift)
        {
            // FUN_140ebded0 (uimeratmarketcommon.cpp:554-590): the random sale's or coupon's packet goes before every check of the payment
            if (pa.RandomSaleProduct?.Premium is { } sale) Send(MeretMarketRandomSaleRequest.From(0x70, sale, Buyer.ServerTime()));
            if (pa.RandomCouponProduct?.Premium is { } coupon)
            {
                if (IsRandomSaleExpired(coupon)) { Notice(CommonKey("s_meratmarket_error_random_expired")); return; }
                Send(MeretMarketRandomCouponRequest.From(0x74, coupon));
            }
        }
        var pay = new Dictionary<int, long>();
        foreach (var r in rows) pay[r.PayType] = pay.GetValueOrDefault(r.PayType) + r.Price;
        foreach (var kv in pay) if (!CanAfford(kv.Key, kv.Value)) return;
        // the scores of one bill share the three kinds they may take; the original checks each alone and leaves the rest to the server
        if (!CanAfford(3, rows.Where(r => IsMusic(r.MarketProduct)).Sum(r => r.Price), music: true)) return;
        if (!gift)
        {
            // FUN_140ebcc20 (uimeratmarketcommon.cpp:426-455), with the extended dialect's instrument and score tabs (ItemBook.IsCategory)
            var need = new Dictionary<int, int>();
            foreach (var r in rows)
            {
                if (r.ItemId == 0) continue;
                int tab = ItemTab(r.ItemId);
                if (Ms2.Net.Packets.ItemBook.IsCategory(tab)) need[tab] = need.GetValueOrDefault(tab) + 1;
            }
            for (int tab = 0; tab < Ms2.Net.Packets.ItemBook.Tabs; tab++)
            {
                if (!need.TryGetValue(tab, out int n) || n <= 0 || EmptySlotCount(tab) >= n) continue;
                ShowData(MessageBoxQueue.Create(0, Common(0xa01, InventoryTabName(tab), n), null, ""));
                return;
            }
            foreach (var r in rows)
            {
                int currency = r.PayType == 9 ? 2 : 1;
                if (!ValidateCanBuyProduct(CurrentProduct(r), currency, r.Option)) return;
            }
        }
        else
        {
            // FUN_140ebef60 (uimeratmarketcommon.cpp:685-731): gift confirm checks affordability and UGC state/ownership only
            // (not the buyer's job/level/PC-bang/achievement limits).
            foreach (var r in rows)
            {
                if (r.MarketProduct is { Kind: 1, Ugc: { } u })
                {
                    if (u.State == 4) { ShowData(MessageBoxQueue.Create(0, Common(0xa15), null, "")); return; }
                    if (u.State == 3) { ShowData(MessageBoxQueue.Create(0, Common(0xa0e), null, "")); return; }
                    if (IsOwnUgc(u)) { ShowData(MessageBoxQueue.Create(0, Common(0xa14), null, "")); return; }
                }
            }
        }
        foreach (var r in rows)
        {
            r.MarketProduct = CurrentProduct(r);   // the same price and pieces; the counts and the rate of the newest page
            var buy = MeratProductRules.BuildBuyPacket(r, pa.SourceKind, pa.ShopId, gift, name, message);
            string shown = r.MarketProduct.Kind == 0 ? MeratPacks.NoticeName(r, Model?.Tables) : r.Name;
            Purchases.Queue(new MeratPurchaseQueue.Pending { Buy = buy, Name = shown, PayType = r.PayType, BasketLine = r.BasketLine, LevelLimit = MeratPurchaseQueue.LevelLimitOf(r) }, pa.SourceKind);
        }
        Purchases.Start(pa.SourceKind);
    }

    MeratKey ExtractOid(object arg)
    {
        if (arg is string s) return MeratMarketRows.ParseKey(s);
        var oid = Host.Get(arg, "productOID");
        if (!Rt.IsNullish(oid)) return MeratMarketRows.ParseKey(Rt.ToString(oid) ?? "");
        var data = Host.Get(arg, "data");
        if (!Rt.IsNullish(data))
        {
            var inner = Host.Get(data, "productOID");
            if (!Rt.IsNullish(inner)) return MeratMarketRows.ParseKey(Rt.ToString(inner) ?? "");
        }
        return default;
    }

    /// <summary>GetPriceType (@0x140ebf520, uimeratmarketcommon.cpp:735-748): returns the product's currency directly
    /// unless Currency == 3 (dual currency), in which case buyBtnData.priceType takes precedence over flat priceType
    /// (defaulting to 1 when null/undefined).</summary>
    int ExtractPriceType(object arg, MeratProduct p)
    {
        if (p?.Kind == 0 && p.Premium is { Currency: not 3 } prem)
            return prem.Currency == 2 ? 2 : 1;
        if (arg != null && arg is not string && !Rt.IsNullish(arg))
        {
            var btn = Host.Get(arg, "buyBtnData");
            object pt = !Rt.IsNullish(btn) ? Host.Get(btn, "priceType") : null;
            if (Rt.IsNullish(pt)) pt = Host.Get(arg, "priceType");
            if (!Rt.IsNullish(pt))
            {
                int v = (int)Rt.ToNumber(pt);
                if (v is 1 or 2) return v;
            }
        }
        return MeratProductRules.BillCurrency(p);
    }
}
