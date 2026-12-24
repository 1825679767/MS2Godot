using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Shop;

/// <summary>
/// UIBlueprintMarketDialog (client/ms2/uiblueprintmarketdialog.cpp, OnLoadComplete @0x140bb9f50; "BlueprintMarketDialog", UI id 0x4f7f, movie
/// uiblueprintmarketdialog): the market of blueprints (home designs).
/// <list type="bullet">
/// <item>OnLoadComplete needs m_search, m_inputSearch and m_sort (a missing one fails the load), calls initData({sendUnitPageCount: 5}) and
/// takes the movie's getSearchData into the search condition (<see cref="ApplySearchData"/>, @0x140bbcc60), which marks a send.</item>
/// <item>The per-frame step (vfunc_72, <see cref="Tick"/>) sends the marked search: the blueprint search with the condition (mode 0x1c, or
/// 0x69 with the search text), the page fix-up of SendSearchCondition (meratmarketman.cpp:607).</item>
/// <item>The answer, mode 0x1c (<see cref="OnBrowse"/>, meratmarketman.cpp:2534), pages the held products (the server sends five pages at
/// once) and shows one with buildItemList; the movie's OnChangePage asks for another of the held ones (buildPage).</item>
/// <item>A row's model house button runs Preview (@0x140bbc870): the already and cool-down notices, then RequestCube 0x44 with the
/// blueprint uid (<see cref="BlueprintPreviewRequest"/>).</item>
/// </list>
/// The opener checks feature 0xec (vfunc_75 @0x140bbb150); Enter in the focused search input searches (vfunc_13 @0x140bbad70).
/// Calculate sends RequestCube 0x42 (<see cref="BlueprintBillAskRequest"/>, FUN_140ec0b50), Buy validates UGC state/ownership/funds
/// and opens MarketBillDialog 0x4f17 (FUN_140ec0c70), Report refuses self-reports with notice 0x8ae (ReportProduct, uimeratmarketcommon.cpp:1254), SavedId sends MeretMarketFindRequest
/// 0x1d, GetTooltip implements vfunc_49, and OnBlindTarget refreshes a reported row.
/// </summary>
public sealed class BlueprintMarketDialogController : UiController
{
    public const int UiId = 0x4f7f;
    /// <summary>The products a search answer holds: five pages (sendUnitPageCount) of the page size.</summary>
    public const int SendUnitPageCount = 5;
    /// <summary>FillPage (meratmarketman.cpp / uiblueprintmarketdialog.cpp): one page shows at most eight rows.</summary>
    public const int RowsPerPage = 8;

    public override string Movie => "uiblueprintmarketdialog";
    protected override string EntityMethod => "";
    const string EntityClass = "scaleform.ms2.controls.dialog.BlueprintMarketDialog";
    public override string TypeName => "BlueprintMarketDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uiblueprintmarketdialog.cpp:183)
    /// <summary>The ctor's SetFlag(0, 1) (uiblueprintmarketdialog.cpp:184): always on (UIDialog::vfunc_56), so the Esc key, the field Esc's
    /// open-dialog test and CloseAllDialogs pass it by (UIDialog::vfunc_13, uidialog.cpp:846; CUIService::IsDialogClosable,
    /// uiservice.cpp:1005).</summary>
    public override bool AlwaysOn => true;

    /// <summary>DAT_1439f8ccc / DAT_1439f8cd0: the exp bar's and the adventure bar's heights.</summary>
    public int BottomBarHeight = 21, AdventureBarHeight = 21;

    /// <summary>vfunc_43 (@0x140bbae80, uiblueprintmarketdialog.cpp:303-310): no UIDialog layout (the movie's alignment and a
    /// saved place are not used); m_90 (the movie root as an ASDialog) goes to the bottom right corner, vfunc_2(8, 0, -h), above
    /// the bottom bars: FUN_1418dd0c0 (the exp bar's height - 2) + FUN_1418dd110 (the adventure bar's - 2 with feature 0xbd, else 0).</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity is not { } e) return;
        Host.Align(e, 8, 0, -(BottomBarHeight - 2 + (Model.IsFeatureEnabled(MainPlayerInfoController.AdventureLevelFeature) ? AdventureBarHeight - 2 : 0)));
    }

    public override AsObject FindEntity()
    {
        static bool Is(AsClass k) { for (; k != null; k = k.Super) if (k.Name == EntityClass) return true; return false; }
        static Ms2.Avm2.Flash.AsDisplayObject Walk(Ms2.Avm2.Flash.AsDisplayObject o)
        {
            if (Is(o.Class)) return o;
            if (o is Ms2.Avm2.Flash.AsContainer c) foreach (var k in c.Children) if (Walk(k) is { } r) return r;
            return null;
        }
        return Host.Player.Root == null ? null : Walk(Host.Player.Root);
    }

    // ---- host-set parts -------------------------------------------------------------------------------------------
    /// <summary>The sends: MeretMarket search and RequestCube.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>CBanTextChecker on the search text: the message, null when it passes.</summary>
    public Func<string, string> BanText = _ => null;
    /// <summary>FUN_1412752d0(key, 1): the notice text of a common resource key.</summary>
    public Action<string> Notice = _ => { };
    /// <summary>The preview cool-down in ms: DAT_143ab2974 (OnGvg kind 34's third value, networkservice.cpp:829) times 1000.</summary>
    public Func<long> PreviewCooldownMs = () => 0;
    /// <summary>UIHomeInfoDialog (0x4ed8)::SetItemInfo(name, seller) when that dialog is open.</summary>
    public Action<string, string> HomeItemInfo = (_, _) => { };
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    public Func<long> Clock = () => Environment.TickCount64;
    /// <summary>OnClickBuy observer; when <see cref="OpenMarketBill"/> is set, Buy opens the bill dialog first.</summary>
    public Action<MeratProduct> Buy = _ => { };
    /// <summary>OnClickReport (uiblueprintmarketdialog.cpp:255, uimeratmarketcommon.cpp:1223): (productKey, targetId, itemName,
    /// sellerName); the key is the row's productOID (args[0], ParseOid). Own-seller rows show notice 0x8ae instead.</summary>
    public Action<MeratKey, long, string, string> Report;
    /// <summary>OnClickCalculate observer (FUN_140ec0b50 sends BlueprintBillAskRequest 0x42 first).</summary>
    public Action<MeratProduct> Calculate = _ => { };
    /// <summary>Host hooks for bill opening, ownership check, affordability, bag room and self-report check.</summary>
    public Action<MarketBillParam> OpenMarketBill;
    public Func<string> PlayerName = () => "";
    public Func<long> AccountId = () => 0;
    public Func<long> CharacterId = () => 0;
    public Func<long> BlueBalance = () => 0;
    /// <summary>GetServerTime, which a row's sold out mark is read against.</summary>
    public Func<long> ServerTime = () => 0;
    MeratRowEnv RowEnv() => new() { Model = Model, Now = ServerTime() };
    public Func<int, int> EmptySlotCount = _ => 99;
    public Func<int, int> ItemTab = _ => -1;
    public Func<int, string> InventoryTabName = _ => "";
    public Func<long, bool> IsBlindProduct = _ => false;
    /// <summary>CUgcManager::FUN_141885d20 (uiblueprintmarketdialog.cpp:491): requests icon download for a blueprint; true when pending (uses DefaultUgcIconPath).</summary>
    public Func<MeratProduct, bool> RequestProductIcon;
    /// <summary>Cached local icon path when a blueprint icon is already on disk (<c>CUgcItemLook::GetLocalPath</c>).</summary>
    public Func<MeratProduct, string> CachedProductIcon;
    /// <summary>CommonResource::m_strUgcIcon (uiblueprintmarketdialog.cpp:493): fallback icon path while UGC icon downloads.</summary>
    public string DefaultUgcIconPath = "";
    public MeratPurchaseQueue Purchases { get; set; } = new();

    // ---- the search condition (CMeratMarketSchCond) -----------------------------------------------------------------
    /// <summary>m_24 the sort, m_30 the page, m_44 the page group steps back, m_3c the reset flag.</summary>
    public int Sort { get; private set; }
    public int Page { get; private set; } = 1;
    public bool Back { get; private set; }
    public bool Reset { get; private set; }
    public string Text { get; private set; } = "";
    int a = 0xcc, kind = 3, mask = 0xfff, c, e = 8;
    /// <summary>m_nFlags bit 1: a search is to be sent at the next frame.</summary>
    public bool SendPending { get; private set; }
    /// <summary>This window sent a search. Until then an answer belongs to an earlier window and fills nothing (the client shows it).</summary>
    bool searchSent;
    /// <summary>The saved query (SetSavedQuery, uiblueprintmarketdialog.cpp:635 -> Find 0x1d in vfunc_72).</summary>
    public long SavedId { get; set; }
    public string SavedText { get; set; } = "";

    public void SetSavedQuery(long ugcUid, string text)
    {
        SavedId = ugcUid;
        SavedText = text ?? "";
        if (Host?.Entity != null && SavedId != 0) SendPending = true;
    }

    /// <summary>CMeratMarketSchCond::FUN_1406a3ea0 (meratmarketbasketinfo.cpp:1936): the products of the page's group of fifteen pages
    /// of m_40 (8) rows, -1 without a page.</summary>
    public int SearchLimit => Page == 0 ? -1 : ((Page - 1) / 15 + 1) * e * 15;

    /// <summary>vfunc_13 (@0x140bbad70): Enter (key 0x1c) while the search input has the focus runs OnSearch.</summary>
    public bool EnterKey()
    {
        if (IsClosed || Host?.Entity == null || input == null) return false;
        if ((int)Rt.ToNumber(Host.Get(input, "focused")) != 1) return false;
        OnSearch();
        return true;
    }

    /// <summary>The merat market manager whose blueprint pages (m_150) the dialog shows; the live session's, offline its own.</summary>
    public MeratHeldProducts Held { get; set; } = new();

    /// <summary>The held products of the last answer (five pages): the manager's (OnBlueprintPage fills them).</summary>
    public List<MeratProduct> Products => Held.BlueprintProducts;
    long previewId;
    long previewAt = long.MinValue / 2;
    object search, input, sort;

    string Key(string id) => Model.Tables.Common(id) ?? "";

    /// <summary>OnLoadComplete (@0x140bb9f50), see the class text.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        search = Host.Child("m_search");
        input = Host.Child("m_inputSearch");
        sort = Host.Child("m_sort");
        if (search == null || input == null || sort == null) { Close(); throw new InvalidOperationException("SwfLoadError: BlueprintMarketDialog m_search / m_inputSearch / m_sort"); }
        Host.Invoke(search, "addEventListener", "buttonClick", (Func<object[], object>)(_ => { Host.RT.Guard("blueprint market search", OnSearch); return null; }), false, 0, false);
        // FUN_140ec0700(&data, 1) (uiblueprintmarketdialog.cpp:212, uimeratmarketcommon.cpp:1061-1109): UGC sort options.
        var sortOptions = new List<object>
        {
            Host.Obj(("label", "$s_meratmarket_dropdown_ugc_sort_create"), ("sortValue", 4), ("sortDataName", "createtime"), ("sortOpt", 2u)),
            Host.Obj(("label", "$s_meratmarket_dropdown_ugc_sort_buy"), ("sortValue", 1), ("sortDataName", "saleCount"), ("sortOpt", 0x12u)),
            Host.Obj(("label", "$s_meratmarket_dropdown_ugc_sort_buy_total"), ("sortValue", 6), ("sortDataName", "saleCountTotal"), ("sortOpt", 0x12u)),
        };
        Host.Invoke(Host.Entity, "initData", Host.Obj(
            ("dpDropDownSort", DataProvider(sortOptions)),
            ("dpDropDownSortSelectedIndex", 0),
            ("sendUnitPageCount", SendUnitPageCount)));
        if (SavedId != 0) SendPending = true;
        else ApplySearchData(Host.Invoke(Host.Entity, "getSearchData"));
    }

    public override void Close()
    {
        base.Close();
        search = input = sort = null;   // the manager keeps its blueprint pages: OnDialogClosed(0x4f7f) clears nothing (meratmarketman.cpp:1602)
        SendPending = searchSent = false;
        SavedId = 0;
        SavedText = "";
        previewId = 0;                     // vfunc_26 (@0x140bbab60): the preview id and time go with the dialog
        previewAt = long.MinValue / 2;
    }

    /// <summary>ApplySearchData (@0x140bbcc60): the movie's sort and page into the condition, the text cleared, a send marked.</summary>
    public void ApplySearchData(object data)
    {
        if (data == null || data is Undefined) return;
        int s = 0;
        var so = Host.Get(data, "sort");
        if (so != null && so is not Undefined) s = (int)Rt.ToNumber(Host.Get(so, "sortValue"));
        Sort = s;
        Page = (int)Rt.ToNumber(Host.Get(data, "page"));
        Text = "";
        a = 0xcc; kind = 3; mask = 0xfff; Back = false; c = 0; Reset = false; e = 8;
        SendPending = true;
    }

    /// <summary>OnSearch: the typed text is searched (SearchText, @0x140bbcef0).</summary>
    public void OnSearch()
    {
        if (input == null) return;
        SearchText(Rt.ToString(Host.Get(input, "text")) ?? "");
    }

    /// <summary>SearchText: empty text is the sort and page search; a banned text shows an empty list with the notice and sends nothing;
    /// any other text is a new search of the first page.</summary>
    public void SearchText(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) { ApplySearchData(Host.Invoke(Host.Entity, "getSearchData")); return; }
        if (BanText(text) is { } message)
        {
            Host.Invoke(Host.Entity, "buildItemList", DataProvider(Array.Empty<object>()), 0, true);
            Host.Invoke(Host.Entity, "updateNoticeText", ClientFormat.Format(Model.Tables.Common(0xa13), message));
            return;
        }
        Text = text;
        Page = 1;
        a = 0xcc; kind = 3; mask = 0xfff; Back = false; c = 0; Reset = false; e = 8;
        SendPending = true;
    }

    /// <summary>vfunc_72 (each frame): a marked search is sent. Saved query sends Find 0x1d (FromBlueprintMarket = true);
    /// otherwise SendSearchCondition (meratmarketman.cpp:607): mode 0x1c, or 0x69 for a text.</summary>
    public void Tick()
    {
        if (!SendPending || Host?.Entity == null) return;
        SendPending = false;
        searchSent = true;
        if (SavedId != 0)
        {
            // Keep SavedId / SavedText until ShowSearchResult arrives (uiblueprintmarketdialog.h:38 IsEmpty is m_nId == 0; .cpp:358-360, :393-441).
            Send(new MeretMarketFindRequest(false, SavedId, true));
            return;
        }
        int page = Page;
        var cond = new MeratSearchCond(a, (byte)kind, mask, (byte)Sort, Text, page, page, (byte)c, (byte)(Reset ? 1 : 0), (byte)e);
        Send(MeretMarketSearchRequest.Blueprint(MeratSearchCond.ForPage(cond, page, Back)));
        if (Back) Page = page - 4;
    }

    /// <summary>OnBlueprintPage (meratmarketman.cpp:2534) and ShowSearchResult: the manager holds the answer's products
    /// (<see cref="MeratHeldProducts.Apply(MeretMarketBrowse)"/>, before this), the page shows.</summary>
    public void OnBrowse(MeretMarketBrowse b)
    {
        if (b == null || Host?.Entity == null || !searchSent) return;
        // a refused search of this window: ClearSearchResults(0x4f7f) (meratmarketman.cpp:2788-2799)
        if (b.Mode == 0x00 && b.Error is { BlueprintDialog: 1 } && MeratHeldProducts.ClearsSearch(b.Error)) { ShowSearchResult(1, 0, 0, 0, false); return; }
        if (b.Mode != 0x1c) return;
        int page = b.Page;
        bool more = false;
        if (page > 1 && b.Count == 0) { page--; more = true; }
        int perPage = Math.Max(b.PerPage, 1);
        int first = Math.Max(page - 1, 0) % SendUnitPageCount * perPage;
        int end = first + perPage - 1;
        int last = Math.Min(end, Products.Count - 1);
        if (!more) more = last < end;
        ShowSearchResult(page, first, last, b.Total, more);
    }

    void ShowSearchResult(int page, int first, int last, int total, bool endPage)
    {
        bool savedActive = SavedId != 0;
        bool hasText;
        string notice = null;
        if (savedActive)
        {
            // uiblueprintmarketdialog.cpp:393-401: populate search input from saved query text and notice when empty.
            hasText = SavedText.Length > 0;
            if (input != null)
            {
                Host.Set(input, "text", SavedText);
                Host.Invoke(input, "validateNow");
            }
            if (first == 0 && first >= last && hasText) notice = ClientFormat.Format(Model.Tables.Common(0xa10), SavedText);
        }
        else
        {
            hasText = Text.Length > 0;
            if (hasText && Products.Count == 0 && page == 1) notice = ClientFormat.Format(Model.Tables.Common(0xa10), Text);   // only a text search names the word
        }
        if (hasText && sort != null)
        {
            Host.Set(sort, "selectedIndex", -1);
            Host.Set(sort, "title", "$s_meratmarket_search_category");      // ASDropdownMenu::SetTitle
            Host.Invoke(sort, "validateNow");                               // vfunc_24(false)
        }
        // FUN_1406a3ea0: the first page of a text search that reached the group's limit asks to narrow the search.
        if (!savedActive && page == 1 && hasText && total >= SearchLimit)
            ShowData(MessageBoxQueue.CreateWithCallback(Key("s_meratmarket_notice_too_many_search_result"), 0, (_, _) => true));
        var rows = FillPage(first, last, out int count);
        Host.Invoke(Host.Entity, "buildItemList", DataProvider(rows), count, true,
            Host.Obj(("isPrevList", !savedActive && Back), ("curPage", page), ("isSearchItemLink", false), ("isEndPage", endPage)));
        if (notice != null && page == 1 && count == 0) Host.Invoke(Host.Entity, "updateNoticeText", notice);
        SendPending = false;
        if (savedActive)
        {
            // uiblueprintmarketdialog.cpp:437-441: auto-preview saved blueprint id and clear saved query.
            long savedId = SavedId;
            SavedId = 0;
            SavedText = "";
            if (savedId != 0)
            {
                var key = new MeratKey(0, savedId);
                var match = Products.Find(x => x != null && x.Key.Equals(key));
                if (match != null) Preview(match);
            }
        }
    }

    /// <summary>FillPage: at most eight rows of the held list from <paramref name="first"/>, designs with a blueprint only.</summary>
    List<object> FillPage(int first, int last, out int count)
    {
        var rows = new List<object>();
        count = Products.Count;
        last = Math.Min(Math.Min(first + RowsPerPage - 1, last), Products.Count - 1);
        for (int i = Math.Max(first, 0); i <= last; i++)
        {
            var p = Products[i];
            if (p.Ugc?.Blueprint == null) continue;
            var row = MeratMarketRows.Ugc(p, RowEnv(), isBlind: IsBlindProduct);
            row["funcClickCalculate"] = (Func<object[], object>)(args => { Host.RT.Guard("blueprint calculate", () => OnRowClick(args, CalculateBlueprint)); return null; });
            row["funcClickModelhouse"] = (Func<object[], object>)(args => { Host.RT.Guard("blueprint model house", () => OnRowClick(args, Preview)); return null; });
            if (RequestProductIcon != null && RequestProductIcon(p)) row["iconPath"] = DefaultUgcIconPath;
            else if (CachedProductIcon?.Invoke(p) is { Length: > 0 } cachedIcon) row["iconPath"] = cachedIcon;
            rows.Add(Host.ToAs(row));
        }
        return rows;
    }

    object DataProvider(IEnumerable<object> values)
    {
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        foreach (var v in values) Host.Invoke(dp, "push", v);
        return dp;
    }

    /// <summary>The held product a row or ASClickOutData names (uiblueprintmarketdialog.cpp:759-765: arg.data.productOID or flat arg.productOID).</summary>
    MeratProduct Find(object row)
    {
        if (row == null || row is Undefined) return null;
        var raw = Host.Get(row, "productOID");
        string oid = Rt.IsNullish(raw) ? "" : (Rt.ToString(raw) ?? "");
        if (oid.Length == 0)
        {
            var data = Host.Get(row, "data");
            if (!Rt.IsNullish(data))
            {
                var nested = Host.Get(data, "productOID");
                oid = Rt.IsNullish(nested) ? "" : (Rt.ToString(nested) ?? "");
            }
        }
        if (oid.Length == 0) return null;
        foreach (var p in Products) if (MeratMarketRows.Key(p.Key) == oid) return p;
        return null;
    }

    void OnRowClick(object[] args, Action<MeratProduct> act)
    {
        if (args.Length == 0 || Find(args[0]) is not { } p) return;
        act(p);
    }

    /// <summary>Preview (@0x140bbc870).</summary>
    public void Preview(MeratProduct p)
    {
        if (p?.Ugc?.Blueprint is not { } bp) return;
        if (previewId == bp.Uid) { Notice("s_err_ugcmap_blueprint_preview_already"); return; }
        long now = Clock();
        if (now - previewAt < PreviewCooldownMs()) { Notice("s_err_ugcmap_blueprint_preview_after"); return; }
        previewAt = now;
        previewId = bp.Uid;
        HomeItemInfo(MeratMarketRows.PlainProductName(p, Model), p.Ugc.SellerName ?? "");
        Send(new BlueprintPreviewRequest(bp.Uid));
    }

    /// <summary>SendRequestCubeMode66 (@0x140ee86f0, uiugccubebilldialog.cpp:311-320), the session's
    /// <see cref="Hud.CubeBill.RequestBlueprintBill"/>: an open bill closes and the pending cost goes before the ask. Unset
    /// (no session bill), only the ask is sent.</summary>
    public Action<long> RequestBlueprintBill;

    /// <summary>FUN_140ec0b50 (@0x140ec0b50, uimeratmarketcommon.cpp:1119): validates blueprint and sends RequestCube 0x42.</summary>
    public void CalculateBlueprint(MeratProduct p)
    {
        if (p == null || p.Kind != 1) return;
        if (p.Ugc?.Blueprint is not { Uid: > 0 } bp)
        {
            ShowData(MessageBoxQueue.Create(0, Key("s_meratmarket_error_ugc_calculate_invalid_blueprint_item"), null, ""));
            return;
        }
        if (RequestBlueprintBill != null) RequestBlueprintBill(bp.Uid);
        else Send(new BlueprintBillAskRequest(bp.Uid));
        Calculate?.Invoke(p);
    }

    /// <summary>OnClickBuy (@0x140bbd990, uiblueprintmarketdialog.cpp:754) + FUN_140ec0c70 (uimeratmarketcommon.cpp:1139):
    /// validates UGC state, own-item refusal and affordability, then opens MarketBillDialog (0x4f17).</summary>
    public bool BuyBlueprint(MeratProduct p)
    {
        if (p is not { Kind: 1, Ugc: { Blueprint: not null } u }) return false;
        if (!ValidateBlueprintBuy(u)) return false;
        if (OpenMarketBill != null)
        {
            var data = Model?.Tables.Items.Get(u.ItemId);
            var preview = data != null ? Ms2.Ui.Items.Item.Create(data, MeratProductTooltip.ItemGrade(Model.Tables, u.ItemId)) : null;
            var icon = new List<(string, object)>();
            if (preview != null && Model != null) Ms2.Ui.Items.ItemSlot.Build(icon, preview, Model.HasLocalPlayer, 0x415, Model, Model.ItemSlotSources);
            var row = new MarketBillRow
            {
                ItemId = u.ItemId,
                Name = MeratMarketRows.ProductName(p, Model),
                Icon = icon,
                Price = u.Price,
                PrevPrice = u.Price,
                PayType = 3,
                SerialId = (int)p.Key.UgcId,
                MarketProduct = p,
                // ASMeratMarketBuyBillData::SetProductInfo (asbilldata.cpp:391); an own product was refused above
                EnableGift = Model != null && MeratProductRules.IsUgcGiftable(false, Model.IsFeatureEnabled, Model.IsContentShutdown),
            };
            var param = new MarketBillParam { Type = 1, DialogId = UiId, Currency = 3, SourceKind = 1 };
            param.Gift = row.EnableGift && Model.IsFeatureEnabled(0x45);   // FUN_140eab940(IsChecked()) (uimeratmarketcommon.cpp:1201)
            param.Rows.Add(row);
            param.Buy = (pa, _) => QueueBlueprintBuy(pa, false, "", "");
            param.Tooltip = (args, pa) => MeratProductTooltip.OfBillRow(Model, args, pa, Host?.Player?.Translate);
            param.GiftBuy = (pa, _, name, msg) => QueueBlueprintBuy(pa, true, name, msg);
            OpenMarketBill(param);
        }
        Buy?.Invoke(p);
        return true;
    }

    bool ValidateBlueprintBuy(MeratUgcProduct u)
    {
        if (u.State == 4) { ShowData(MessageBoxQueue.Create(0, Model?.Tables.Common(0xa15) ?? "", null, "")); return false; }
        if (u.State == 3) { ShowData(MessageBoxQueue.Create(0, Model?.Tables.Common(0xa0e) ?? "", null, "")); return false; }
        if (u.User != null && ((AccountId() != 0 && u.User.AccountId == AccountId()) || (CharacterId() != 0 && u.User.CharacterId == CharacterId())))
        {
            ShowData(MessageBoxQueue.Create(0, Model?.Tables.Common(0xa14) ?? "", null, ""));
            return false;
        }
        if (u.Price > 0 && BlueBalance() < u.Price)
        {
            Notice("s_err_lack_merat");
            return false;
        }
        return true;
    }

    void QueueBlueprintBuy(MarketBillParam pa, bool gift, string name, string message)
    {
        if (pa == null || pa.Rows.Count == 0) return;
        var row = pa.Rows[0];
        if (gift && !row.EnableGift) return;                                   // FUN_140ebef60's IsChecked (uimeratmarketcommon.cpp:712)
        if (row.MarketProduct?.Ugc is not { } u || !ValidateBlueprintBuy(u)) return;
        if (!gift && row.ItemId != 0)
        {
            int tab = ItemTab(row.ItemId);
            if (Ms2.Net.Packets.ItemBook.IsCategory(tab) && EmptySlotCount(tab) < 1)   // FUN_140ebcc20, with the instrument and score tabs
            {
                ShowData(MessageBoxQueue.Create(0, ClientFormat.Format(Model?.Tables.Common(0xa01) ?? "", InventoryTabName(tab), 1), null, ""));
                return;
            }
        }
        var buy = MeratProductRules.BuildBuyPacket(row, pa.SourceKind, pa.ShopId, gift, name, message);
        Purchases.Queue(new MeratPurchaseQueue.Pending { Buy = buy, Name = row.Name, PayType = row.PayType, LevelLimit = MeratPurchaseQueue.LevelLimitOf(row) }, pa.SourceKind);
        Purchases.Start(pa.SourceKind);
    }

    /// <summary>OnBlindTarget (@0x140bbdd50, uiblueprintmarketdialog.cpp:786-797): a reported product (NotifyBlindTarget) is
    /// found among the held ones (FUN_140ec2300) and its row redrawn (UpdateItem), blinded by the list entry the report wrote;
    /// false when the market is closed or does not hold it.</summary>
    public bool OnBlindTarget(MeratKey key)
    {
        if (Host?.Entity == null) return false;
        var p = Products.Find(x => x != null && x.Key.Equals(key));
        if (p == null) return false;
        var row = MeratMarketRows.Ugc(p, RowEnv(), isBlind: IsBlindProduct);
        if (row != null) Host.Invoke(Host.Entity, "updateItemData", Host.ToAs(row));
        return true;
    }

    /// <summary>OnProductChanged / UpdateItem (@0x140bbbc70 / @0x140bbd360, uiblueprintmarketdialog.cpp:447, 670): refreshes a changed product row.</summary>
    public void OnProductChanged(MeratProduct p)
    {
        if (p == null || Host?.Entity == null) return;
        int idx = Products.FindIndex(x => x != null && x.Key.Equals(p.Key));
        if (idx >= 0) Products[idx] = p;
        var row = MeratMarketRows.Ugc(p, RowEnv(), isBlind: IsBlindProduct);
        if (row != null) Host.Invoke(Host.Entity, "updateItemData", Host.ToAs(row));
    }

    /// <summary>vfunc_ugc_3 (@0x140bbb2c0, uiblueprintmarketdialog.cpp:371-380): updates a blueprint row's downloaded UGC icon.</summary>
    public void OnProductIconReady(long ugcId, string iconPath)
    {
        if (Host?.Entity == null) return;
        string oid = MeratMarketRows.Key(new MeratKey(0, ugcId));
        Host.Invoke(Host.Entity, "updateProductIcon", Host.Obj(("productOID", oid), ("iconPath", iconPath ?? "")));
    }

    /// <summary>ClearSearchInput (@0x140bbbcf0, uiblueprintmarketdialog.cpp:456-462): clears the search text input.</summary>
    public void ClearSearchInput()
    {
        if (input == null) return;
        Host.Set(input, "text", "");
    }

    /// <summary>vfunc_49 (@0x140bbaf20, uiblueprintmarketdialog.cpp:315): item tooltip for the blueprint product under cursor.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (args == null || args.Length == 0 || Model == null) return null;
        var key = MeratMarketRows.ParseKey(Rt.ToString(args[0]) ?? "");
        var p = Products.Find(x => x != null && x.Key.Equals(key));
        return MeratProductTooltip.Of(Model, p, Host?.Player?.Translate);
    }

    /// <summary>vfunc_28: the movie's callbacks (case-insensitive).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onchangelist":
                if (args.Length > 0) { ApplySearchData(args[0]); Reset = false; }   // vfunc_28: ChangeList(data, false)
                return true;
            case "onchangepage":
                if (args.Length >= 2)
                {
                    int first = (int)Rt.ToNumber(args[0]), count = (int)Rt.ToNumber(args[1]);
                    Host.Invoke(Host.Entity, "buildPage", DataProvider(FillPage(first, first + count, out _)));
                }
                return true;
            case "onchangepagerequest":
                if (args.Length >= 2)
                {
                    Page = (int)Rt.ToNumber(args[0]);
                    Back = Rt.ToNumber(args[1]) < 0;
                    Reset = false;
                    SendPending = true;
                }
                return true;
            case "onclickbuy":
                if (args.Length > 0 && Find(args[0]) is { } buy) BuyBlueprint(buy);
                return true;
            case "onclickreport":
                if (args.Length >= 4)
                {
                    string local = PlayerName();
                    if (string.IsNullOrEmpty(local)) return true;   // ReportProduct (uimeratmarketcommon.cpp:1225): no local player
                    var key = MeratMarketRows.ParseKey(Rt.ToString(args[0]) ?? "");
                    MeratProduct held = null;
                    foreach (var p in Products) if (p != null && p.Key.Equals(key)) { held = p; break; }
                    string seller = MeratMarketRows.ReportedSeller(RealName(Rt.ToString(args[3])), held);
                    if (string.Equals(local, seller, StringComparison.OrdinalIgnoreCase))
                        Notice(Ms2.Formats.Text.CommonStringIds.Key(UserReportData.SelfProductNotice) ?? "");
                    else
                        Report?.Invoke(key, NumberText.ParseInt64W(Rt.ToString(args[1])),
                            MeratMarketRows.ReportedName(Rt.ToString(args[2]), held, Host?.Model), seller);
                }
                return true;
        }
        return base.OnCallback(name, args);
    }
}
