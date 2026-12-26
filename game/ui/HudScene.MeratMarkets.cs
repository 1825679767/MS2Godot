using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using Ms2.Net.Packets;

namespace Ms2Godot.Ui;

/// <summary>
/// The merat market's three dialogs over the HUD: UIMeratMarketDialog (0x4ec1), UIMeratMarketRegisterDialog (0x4ec5) and
/// UIBlueprintMarketDialog (0x4f7f), each with the sends of its controller going out on the talk channel
/// (<c>CNetworkService::Send</c>, the MeretMarket opcode); trade-start gating (FUN_14193b630), star shop, interior preview,
/// and avatar previews are wired here and in HudScene. See each controller for any remaining STILL-OPEN details.
/// </summary>
public partial class HudScene
{
    ShopCategoryTable shopCategories;
    /// <summary>TSingleton&lt;CShopCategoryTable&gt;: one table for the merat market search and the item design categories.</summary>
    ShopCategoryTable ShopCategories => shopCategories ??= ShopCategoryTable.Of(assets.Packs);

    /// <summary>UIUGCItemEditDialog's dpCategory (vfunc_65 @0x141b3ce00 BuildShopTabs(99999), FUN_141b41090
    /// uiugcitemeditdialog.cpp:1246-1266): the static tabs of shop category 99999 that are sort tabs, each with its name (string
    /// table 13), id and sortGender.</summary>
    IReadOnlyList<UgcCategory> UgcItemCategories()
        => ShopCategories.StaticTabs(99999).Where(t => t.IsSort)
            .Select(t => new UgcCategory(hudModel.Tables.CategoryName(t.NameId), t.Id, t.SortGender)).ToList();

    MeratMarketDialogController meratMarket;
    /// <summary>The open merat market, for the live harness's state line.</summary>
    public MeratMarketDialogController MeratMarketDialog => meratMarket is { IsClosed: false } ? meratMarket : null;
    /// <summary>The open meret market's preview model views (for the live check), null before the movie loads its render target.</summary>
    public MeratPreviewViews MeratPreviewViewsScripted { get; private set; }
    MovieDialog meratMarketMovie;
    MeratMarketRegisterDialogController meratRegister;
    /// <summary>The open merat market register dialog, for the live harness.</summary>
    public MeratMarketRegisterDialogController MeratRegisterDialog => meratRegister is { IsClosed: false } ? meratRegister : null;
    MovieDialog meratRegisterMovie;
    BlueprintMarketDialogController blueprintMarket;
    /// <summary>The open blueprint market dialog, for the live harness.</summary>
    public BlueprintMarketDialogController BlueprintMarketDialog => blueprintMarket is { IsClosed: false } ? blueprintMarket : null;
    MovieDialog blueprintMarketMovie;

    Ms2.Formats.Text.BanTextChecker MarketChecker() => partyNameChecker ??= WindowTables.Checker(assets.Packs, assets.Language);
    string BanMarketSearchOrNull(string text) => MarketChecker().CheckMarketSearchText(text, out var msg) == 0 ? null : (msg ?? "");
    string BanMarketDescOrNull(string text) => MarketChecker().CheckMarketDescription(text, out var msg) == 0 ? null : (msg ?? "");
    string BanMarketNameOrNull(string text) => MarketChecker().CheckMarketProductName(text, hudModel.Tables.UgcTagLengthMax, out var msg) == 0 ? null : (msg ?? "");

    bool MarketFeature(int id) => hudModel.IsFeatureEnabled(id);

    /// <summary>The ugcshop menu entry: CUIService::ToggleDialog(0x4ec1).</summary>
    void ToggleMeratMarket()
    {
        if (meratMarket is { IsClosed: false }) { meratMarket.Close(); return; }
        OpenMeratMarket();
    }

    /// <summary>UIChatEmoticonDialog::OnClickShopButton (@0x140bd2990, uichatemoticondialog.cpp:143): opens or focuses
    /// UIMeratMarketDialog (0x4ec1) on <paramref name="tab"/> and searches <paramref name="category"/>.</summary>
    public void OpenMeratMarketCategory(int tab, int category)
    {
        if (meratMarket is not { IsClosed: false }) OpenMeratMarket(tab);
        if (meratMarket is { IsClosed: false })
        {
            meratMarket.SearchByCategory(tab, category);
            if (meratMarketMovie != null) uiRoot.MoveChild(meratMarketMovie, -1);
        }
    }

    /// <summary>UIMeratMarketDialog's movie over the HUD, on the tab <paramref name="tab"/> (-1 = the home tab),
    /// optionally pre-seeded with a SearchByText query (<paramref name="searchText"/>).</summary>
    public MeratMarketDialogController OpenMeratMarket(int tab = -1, string searchText = null)
    {
        if (meratMarket is { IsClosed: false }) return null;
        if (GuideRefusesOpen("MeratMarketDialog")) return null;
        var live = Ms2Godot.Net.LiveSession.Instance;
        var t = hudModel.Tables;
        var c = new MeratMarketDialogController
        {
            Send = p => live?.SendTalk(p),
            RequestBlueprintBill = live == null ? null : uid => live.Bill.RequestBlueprintBill(uid),
            BlockedAction = a => live?.Blocks.Blocked(a) == true,    // ShowBlockNotice(block, a, 0)
            IsBlindProduct = BlindProduct,
            ProfileImagePath = (id, picture) => Ms2Godot.Net.ProfileImageService.Images.Path(id, picture, false),
            Gms2 = live?.GameProfile.IsGms2 == true,
            WeaponFilter = MarketWeaponFilter(live),
            Feature = MarketFeature,
            BlueBalance = () => Ms2.Ui.Shop.CurrencyWallet.Merat(hudModel.Player),
            ScoreBalance = () => Ms2.Ui.Shop.CurrencyWallet.ScoreMerat(hudModel.Player),
            RedBalance = () => hudModel.Player.RedMerat,
            PlayerGender = () => hudModel.Player.Gender,
            PlayerJob = () => hudModel.Player.JobGroup,
            PlayerName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : "",
            AccountId = () => live?.OwnAccountId ?? 0,
            CharacterId = () => live?.CharacterId ?? 0,
            Categories = ShopCategories,
            Jobs = () => MarketJobDropdown(t),
            BanText = BanMarketSearchOrNull,
            OpenTab = tab,
            EventTab = () => live?.GameRuleSales.MeratMarketOpenTab ?? "",
            MarketNotice = () => t.Common(0xa46) ?? "",      // GetMarketNotice (meratmarketman.cpp:1517): its text while no notice event runs
            Report = OpenReportDesignItem,
            OpenSellerPopup = (x, y, id, name) => EnsurePopupMenu().OpenForMarketSeller(x, y, id, name, hudModel.HasLocalPlayer ? hudModel.Player : null),
            BuyMerat = OpenCashShop,        // CClientPlatformBase::vfunc_45 (ms2clientplatformbase.cpp:349): OpenDialog(0x4ebc)
            Notice = SystemNoticeText,
            ChatNotice = text => ChatLog.AddSystemLine(text, Ms2.Ui.Hud.TalkKind.SystemNotice),
            OpenMarketBill = OpenMarketBill,
            OpenRegisterDialog = (mode, key) => OpenMeratMarketRegister(mode, key),
            OpenMaidRecipe = OpenMaidRecipeList,
            OpenInteriorPreview = OpenInteriorPreview,
            OpenCoinShop = itemId => { if (ShopOpen) shop.Close(); live?.SendShop(new SystemShopCoinRequest(itemId)); },   // RequestCloseDialog(0x4e3b)
            TogglePayback = TogglePayback,
            PaybackButton = () => live?.Payback.MenuButton,
            OpenWebPage = WebBrowser.Navigate,
            CanOpenWebPage = WebBrowser.CanOpen,
            ShopOpened = () => ShopOpen,
            HeldCount = BagCountOf,
            LinkKeyHeld = () => Input.IsKeyPressed(Key.Shift),
            LinkProduct = p => ChatLog.LinkMeratProduct(p),
            StarShop = () => ToggleShopTab(8),
            EmptySlotCount = bag => live?.Inventory?.Cells(bag).Count(cell => cell.Empty) ?? 0,
            ItemTab = id => live?.Inventory?.TabOfItem(id) ?? -1,
            InventoryTabName = bag => InventoryController.InventoryTabName(t, bag),
            TaggedAchieveTitle = (id, grade, fmt) => live != null ? AchieveTextsFor(live.Achieves).TaggedTitle(id, grade, fmt) : "",
            PcBangGrade = () => live?.Me.User?.PcBangGrade ?? 0,
            SendChatCommand = cmd => live?.SendChat(new Ms2.Net.Packets.UserChatRequest(0, cmd, "", 0)),
            OpenRandomCouponPick = (mode, a, coupon, text, prod) => OpenRandomCoupon(mode, a, coupon, text, prod),
            BringDialogToFront = () => { if (meratMarketMovie != null) uiRoot.MoveChild(meratMarketMovie, -1); },
            OpenDialog = () => meratMarket is { IsClosed: false } open ? open : OpenMeratMarket(),
            RotateLimit = avatarLimit ??= Ms2.Ui.Hud.AvatarRotateLimit.FromConstants(assets.Packs),
            PlayerSkinColor = () => live?.Me.User is { Skin: var sk }
                ? (0xFF000000u | ((uint)sk.Primary.R << 16) | ((uint)sk.Primary.G << 8) | sk.Primary.B,
                   0xFF000000u | ((uint)sk.Secondary.R << 16) | ((uint)sk.Secondary.G << 8) | sk.Secondary.B)
                : null,
            DeferRenderTargetLoad = true,
        };
        Action<int> ads = null, lists = null;
        Action<MeratProduct> registered = null, removed = null, updated = null, stateChanged = null;
        Action myShopLoaded = null, sellerHistory = null, bmLoaded = null, saleNotice = null, settleDays = null;
        Action<long> bmAdded = null, bmRemoved = null, bmUpdated = null;
        Action<long, int, long> sellerSettled = null;
        Action<MeratMarketError> errorReceived = null;
        Action<int, int, int, int, bool> searchArrived = null;
        Action<MeratBasketEntry, int> basketAdded = null;
        Action<MeratKey, int> basketRemoved = null;
        Action<MeratBasketEntry, int> basketUpdated = null;
        Action<MeratRandomPick> randomPick = null;
        Action homeRefresh = null;
        Action<int, string, int> gameEventChanged = null;
        if (live != null)
        {
            c.BookMarkCount = () => live.MeratHeld.BookMarkCount;
            c.Instruments = () => EnsureInstrumentManager(live);
            c.Clock = () => live.ClientTick;
            c.PlayInstrumentOpen = () => instrumentDialog is { IsClosed: false };
            c.Held = live.MeratHeld;
            if (liveShop != null) c.Purchases = liveShop.Purchases;
            c.Buyer = new Ms2.Ui.Shop.MeratBuyer
            {
                HasPlayer = () => live.HasLocalPlayer,
                Level = () => live.Me.User?.Level ?? 0,
                LevelCap = () => live.Factors.LevelCap,
                JobGroup = () => live.Me.User?.JobCode ?? 0,
                ServerTime = () => live.ServerTime,
                BeforeStartGrade = (id, grade) => live.Achieves.Find(id) is { } a && a.StartGrade > grade,
            };
            // OnAdProducts (meratmarketman.cpp:2158-2161): the open market's limited tab on a flag 2 answer.
            ads = flags => { if ((flags & 2) != 0 && !c.IsClosed) c.RefreshLimitedTab(live.MeratHeld.AdProducts.Count == 0); };
            live.MeratHeld.AdProductsArrived += ads;
            c.MeratBanners = () => live.AdBanners.Running(Ms2.Ui.Shop.AdBannerStore.Merat, ClientLanguageIndex(), live.ServerTime);
            c.Images = Net.BannerImageService.Images;
            c.OpenUrl = WebBrowser.OpenExternal;   // ShopBanner::OpenBannerLink: FUN_1418fe1c0, no prefix expanded
            int region = LobbyFeatures.RegionOf(assets.Packs);
            c.Region = () => region;   // ShowUgcTerms: GetRegion
            c.TermsGuide = NewUgcTermsGuide;   // OnUgcTermsConfirm: FUN_141900c80
            c.PlotMode = () => live.CubeMap?.PlotMode ?? 0;   // ShowModelHouse: FUN_1410c3650
            c.MoveToModelHouse = () => live.SendRequestMoveFieldMode(6);   // OnAskMoveToModelHouse: MyPC::SendRequestMoveFieldMode6
            c.SaveBlueprintQuery = (uid, name) => blueprintMarket?.SetSavedQuery(uid, name);   // UIBlueprintMarketDialog::SetSavedQuery
            c.ProductIcons = Net.ProfileImageService.ProductIcons;
            // OnGameEventChanged (NotifyGameEventChanged): the star shop button
            gameEventChanged = (_, name, type) => { if (!c.IsClosed) c.OnGameEventChanged(name, type); };
            live.EventStates.Changed += gameEventChanged;
            c.SalePrice = live.SaleEvents.SalePrice;
            // 0x65 / 0x66 BuildItemList, 0x0d / 0x0e / 0x12 / 0x13 OnRegisterItem / OnRemoveItem / OnUpdateItem (CMeratMarketMan)
            lists = kind => { if (!c.IsClosed) c.BuildItemList(kind); };
            registered = p => { if (!c.IsClosed) c.OnRegisterItem(p); };
            removed = p => { if (!c.IsClosed) c.OnRemoveItem(p); };
            updated = p => { if (!c.IsClosed) c.OnUpdateItem(p); };
            // 0x15 OnProductSaleStateChanged -> OnProductStateChanged (meratmarketman.cpp:2379)
            stateChanged = p => { if (!c.IsClosed) c.OnProductStateChanged(p); };
            myShopLoaded = () => { if (!c.IsClosed) { c.RefreshMyShopPage(); c.InitMarketData(); } };
            sellerHistory = () => { if (!c.IsClosed) c.OnSellerHistory(); };
            sellerSettled = (id, res, amt) => { if (!c.IsClosed) c.OnSellerSettled(id, res, amt); };
            errorReceived = err => { if (!c.IsClosed) c.OnMarketError(err); };
            bmLoaded = () => { if (!c.IsClosed) c.UpdateSellerList(); };
            bmAdded = id => { if (!c.IsClosed) c.ShowSellerProducts(id); };
            bmRemoved = id => { if (!c.IsClosed) c.OnRemoveSellerComplete(id); };
            bmUpdated = id => { if (!c.IsClosed) c.ShowSellerShop(id, true); };
            saleNotice = () => { if (!c.IsClosed) c.RefreshSellerInfo(); };
            settleDays = () => { if (!c.IsClosed) c.OnSettleDaysChanged(); };
            searchArrived = (page, first, last, total, end) => { if (!c.IsClosed) c.ShowSearchPage(page, first, last, total, end); };
            basketAdded = (e, idx) => { if (!c.IsClosed) c.OnBasketAdded(e, idx); };
            basketRemoved = (key, idx) => { if (!c.IsClosed) c.OnBasketRemoved(key, idx); };
            basketUpdated = (e, idx) => { if (!c.IsClosed) c.OnBasketUpdated(e, idx); };
            randomPick = pick => { if (!c.IsClosed) c.OnRandomCouponPick(pick); };
            homeRefresh = c.RefreshHome;
            live.MeratHeld.ListsArrived += lists;
            live.MeratHeld.Registered += registered;
            live.MeratHeld.Removed += removed;
            live.MeratHeld.Updated += updated;
            live.MeratHeld.StateChanged += stateChanged;
            live.MeratHeld.MyShopLoaded += myShopLoaded;
            live.MeratHeld.SellerHistoryLoaded += sellerHistory;
            live.MeratHeld.SellerSettled += sellerSettled;
            live.MeratHeld.ErrorReceived += errorReceived;
            live.MeratHeld.BookMarksLoaded += bmLoaded;
            live.MeratHeld.BookMarkAdded += bmAdded;
            live.MeratHeld.BookMarkRemoved += bmRemoved;
            live.MeratHeld.BookMarkUpdated += bmUpdated;
            live.MeratHeld.SaleNoticeUpdated += saleNotice;
            live.MeratHeld.SettleDaysChanged += settleDays;
            live.MeratHeld.SearchResultArrived += searchArrived;
            live.MeratHeld.BasketAdded += basketAdded;
            live.MeratHeld.BasketRemoved += basketRemoved;
            live.MeratHeld.BasketUpdated += basketUpdated;
            live.MeratHeld.RandomPickArrived += randomPick;
            live.MeratHeld.HomeRefreshArrived += homeRefresh;
        }
        c.ShowHelperMark = on => gameMenu?.SetEventMark(on);
        c.CloseRegisterDialog = () => { if (meratRegister is { IsClosed: false }) meratRegister.Close(); };
        // vfunc_65 (MeretMarket 0x6b, 0x16, 0x67) runs before the movie loads (the MovieDialog loads in its constructor): the 0x67
        // request drops the held ads first, so BuildTabs adds no limited tab from an earlier answer and the answer appends it once
        if (!string.IsNullOrEmpty(searchText)) c.SearchByText(searchText);
        c.Open();
        if (meratMarket != null && meratMarketMovie != null) meratMarket.CloseAtOnce();
        if (meratMarketMovie != null) { meratMarketMovie.Host.Unload(); meratMarketMovie.QueueFree(); meratMarketMovie = null; }
        BindBoxAnswers();
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        HookMeratMarketAvatar(m, c);
        c.Unloaded += () =>
        {
            if (ads != null)
            {
                live.MeratHeld.AdProductsArrived -= ads;
                live.MeratHeld.ListsArrived -= lists;
                live.MeratHeld.Registered -= registered;
                live.MeratHeld.Removed -= removed;
                live.MeratHeld.Updated -= updated;
                live.MeratHeld.StateChanged -= stateChanged;
                live.MeratHeld.MyShopLoaded -= myShopLoaded;
                live.MeratHeld.SellerHistoryLoaded -= sellerHistory;
                live.MeratHeld.SellerSettled -= sellerSettled;
                live.MeratHeld.ErrorReceived -= errorReceived;
                live.MeratHeld.BookMarksLoaded -= bmLoaded;
                live.MeratHeld.BookMarkAdded -= bmAdded;
                live.MeratHeld.BookMarkRemoved -= bmRemoved;
                live.MeratHeld.BookMarkUpdated -= bmUpdated;
                live.MeratHeld.SaleNoticeUpdated -= saleNotice;
                live.MeratHeld.SettleDaysChanged -= settleDays;
                live.MeratHeld.SearchResultArrived -= searchArrived;
                live.MeratHeld.BasketAdded -= basketAdded;
                live.MeratHeld.BasketRemoved -= basketRemoved;
                live.MeratHeld.BasketUpdated -= basketUpdated;
                live.MeratHeld.RandomPickArrived -= randomPick;
                live.MeratHeld.HomeRefreshArrived -= homeRefresh;
                live.EventStates.Changed -= gameEventChanged;
                // OnDialogClosed(0x4ec1) (meratmarketman.cpp:1602): the page lists cleared and the pending buys finished
                live.MeratHeld.ClearLists();
                liveShop?.Purchases.MarketClosed();
            }
            m.Host.Unload();
            m.QueueFree();
            if (meratMarketMovie == m) meratMarketMovie = null;
            gameMenu?.OnDialogClosed(0x4ec1);
        };
        meratMarket = c; meratMarketMovie = m;
        uiRoot.AddChild(m);
        gameMenu?.OnDialogOpened(0x4ec1);
        return c;
    }

    /// <summary>Scripted runs: a window point on each icon of the market's preview.</summary>
    public List<Vector2> MeratIconPointsScripted() => meratMarket is not { IsClosed: false } || meratMarketMovie == null ? new()
        : meratMarket.PreviewEquip.Values.Select(i => i.ShownClip is Ms2.Avm2.Flash.AsDisplayObject o ? WindowPoint(meratMarketMovie, o) : null)
            .OfType<Vector2>().ToList();

    /// <summary>CUIService::FUN_141add880 (@0x141add880, uiservice.cpp:1444-1447) -> UIMeratMarketDialog::SearchByText
    /// (@0x14130fa40, uimeratmarketdialog.cpp:6551): runs the text search on the open market, or opens it on tab 8 with it.</summary>
    public MeratMarketDialogController OpenMeratMarketSearch(string text)
    {
        if (meratMarket is { IsClosed: false } open)
        {
            open.SearchByText(text);
            return open;
        }
        return OpenMeratMarket(8, text);
    }

    /// <summary>UIMessenger::vfunc_45 "searchFromMeratmarket" (uimessenger.cpp:4721-4730): UIMeratMarketDialog::SearchByKey
    /// (@0x14130f9e0) on the market dialog 0x4ec1; a closed market opens on tab 8 and holds the query for its load.</summary>
    void SearchMeratMarketByKey(string key, bool exact, string text, int value)
    {
        var market = meratMarket is { IsClosed: false } open ? open : OpenMeratMarket(8);
        market?.SearchByKey(key, exact, text, value);
    }

    static readonly int[] MarketJobGroups = { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 };

    static IReadOnlyList<(int Code, string Name)> MarketJobDropdown(GameTables t)
    {
        var list = new List<(int, string)>();
        foreach (int g in MarketJobGroups)
        {
            int sub = t.Skills.Jobs.GetSubJob1(g);
            if (sub <= 0) continue;
            string name = t.StringTableText(6, sub);
            if (!string.IsNullOrEmpty(name)) list.Add((g, name));
        }
        return list;
    }

    /// <summary>Preview avatar render target for UIMeratMarketDialog (uimeratmarketdialog.cpp:2611 InitAvatars): serves
    /// img://&lt;movie&gt;:avatar/&lt;w&gt;/&lt;h&gt; from <see cref="MeratPreviewViews"/>, which shows the avatar of the controller's
    /// model index (the player, the other gender's body, the cube, the pet).</summary>
    void HookMeratMarketAvatar(MovieDialog m, MeratMarketDialogController c)
    {
        string prefix = "img://" + m.Host.Id + ":avatar/";
        MeratPreviewViews views = null;
        // EquipPreview's ridee camera scale: the ridee row's collision depth (GetRideeData(GetRideeId())->m_collision.m_fDepth)
        c.RideeCollisionDepth = d => d is { RideeId: > 0 } && assets.Packs.Exists("Xml", $"riding/{d.RideeId:D8}.xml")
            && Ms2Godot.Movement.RideData.HasAvailableRow(assets.Packs, d.RideeId)
            ? Ms2Godot.Movement.RideData.Load(assets.Packs, d.RideeId)?.Depth : null;
        if (m.View is { } v) v.ImageLookup = url =>
            {
                if (!url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || c.AvatarPreview == null) return null;
                if (views == null && AvatarView.SizeOf(url) is { } size
                    && (views = MeratPreviewViews.Create(c, assets.Packs, Settings.NifXml, hudModel.Tables, size, PlayShopAction,
                        CubePresetModel)) != null)
                {
                    m.AddChild(views);
                    MeratPreviewViewsScripted = views;
                }
                return views?.Image;
            };
        // MovieDialog loads synchronously in its constructor before ImageLookup is attached; trigger loadRenderTarget once now.
        if (m.Host?.Entity != null) m.Host.Invoke(m.Host.Entity, "loadRenderTarget");
        c.Unloaded += () =>
        {
            if (ReferenceEquals(MeratPreviewViewsScripted, views)) MeratPreviewViewsScripted = null;
            views?.QueueFree();
            views = null;
        };
    }

    /// <summary>UIMeratMarketRegisterDialog (0x4ec5): the item listing dialog.</summary>
    public MeratMarketRegisterDialogController OpenMeratMarketRegister(int mode = 0, MeratKey resaleKey = default)
    {
        if (meratRegister is { IsClosed: false }) return null;
        if (GuideRefusesOpen("MeratMarketRegisterDialog")) return null;
        var live = Ms2Godot.Net.LiveSession.Instance;
        var t = hudModel.Tables;
        var c = new MeratMarketRegisterDialogController
        {
            Send = p => live?.SendTalk(p),
            Blocked = () => live?.Blocks.Blocked(0x21) == true,
            Candidates = () => CollectRegisterCandidates(live, t.Items),
            CanList = item => MeratMarketRegisterDialogController.CanRegisterItem(item, t.Items, MarketFeature),
            CostTable = () => live?.MeratHeld.CostTable,
            BanDescription = BanMarketDescOrNull,
            BanName = BanMarketNameOrNull,
            // UIMeratMarketRegisterDialog::FUN_14131ae60 (@0x14131ae60, uimeratmarketregisterdialog.cpp:848-867) returns
            // FUN_1418ff110(3, nFee, true): a shortfall also asks to charge merets (ShowLackMeratAsk)
            HasFunds = fee => UgcCanPay(3, fee),
            Mode = mode,
            ResaleKey = resaleKey,
            PlayerGender = () => hudModel.HasLocalPlayer ? hudModel.Player.Gender : 2,
            GuideTrigger = kind => Ms2.Ui.Guide.GuideManager.Current?.AddTrigger((Ms2.Ui.Guide.GuideTrigger)kind, 0, 0),
            CanFind = (uid, hint) => CanFindRegisterItem(live, uid, hint),
        };
        if (live != null)
        {
            var held = live.MeratHeld;
            c.IsListed = held.IsListed;
            c.FindProduct = held.Find;
            c.ProductCount = () => held.Count;
            c.Fee = _ => MeratHeldProducts.RegisterFee(held.DesignCount(hudModel.Tables.ServerLocale == "CN"), hudModel.Tables.ServerLocale);
            // OnProductRegistered (FUN_141318aa0) and OnProductSaleStateChanged (OnProductChanged) while the dialog is open.
            Action<MeratProduct> onRegistered = c.ItemRegistered;
            Action<MeratProduct> onChanged = _ => c.ProductChanged();
            held.Registered += onRegistered;
            held.StateChanged += onChanged;
            c.Unloaded += () => { held.Registered -= onRegistered; held.StateChanged -= onChanged; };
        }
        if (meratRegister != null && meratRegisterMovie != null) meratRegister.CloseAtOnce();
        if (meratRegisterMovie != null) { meratRegisterMovie.Host.Unload(); meratRegisterMovie.QueueFree(); meratRegisterMovie = null; }
        BindBoxAnswers();
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (meratRegisterMovie == m) meratRegisterMovie = null;
        };
        meratRegister = c; meratRegisterMovie = m;
        uiRoot.AddChild(m);
        return c;
    }

    /// <summary>The weapon filter a market or item preview window is built with: the global client's looks at the weapons in the
    /// hands of a beginner (@0x1407f05a0), the Korean one at nothing.</summary>
    Ms2.Ui.Shop.MeratWeaponFilter MarketWeaponFilter(Ms2Godot.Net.LiveSession live)
    {
        if (live?.GameProfile.IsGms2 != true || !hudModel.HasLocalPlayer) return default;
        Ms2.Ui.Items.ItemData In(Ms2.Net.Packets.EquipSlot slot) =>
            live.Me?.Equips.FirstOrDefault(e => e?.Slot == slot) is { } e ? hudModel.Tables.Items.Get(e.Id) : null;
        return Ms2.Ui.Shop.MeratWeaponFilter.ForGlobal(hudModel.Player.JobGroup, In(Ms2.Net.Packets.EquipSlot.LH),
            In(Ms2.Net.Packets.EquipSlot.RH), hudModel.Tables.ItemModels);
    }

    /// <summary>CollectListableItems (@0x141319920, uimeratmarketregisterdialog.cpp:614-648): collects listable candidates
    /// from inventory bags, home furnishing storage (DAT_143ab2e20), cube stock (DAT_143ab2e50) and worn equipment
    /// (Me.Equips); never Bank Safe (live.Storage, CStore DAT_143ab2d80).</summary>
    IReadOnlyList<Ms2.Ui.Items.Item> CollectRegisterCandidates(Ms2Godot.Net.LiveSession live, Ms2.Ui.Items.ItemDataTable items)
    {
        if (live == null) return Array.Empty<Ms2.Ui.Items.Item>();
        var list = new List<Ms2.Ui.Items.Item>();
        long acc = live.OwnAccountId;
        void AddFrom(IEnumerable<EquipItem> source)
        {
            if (source == null) return;
            foreach (var e in source)
            {
                var it = InventoryController.ToItem(e, items);
                if (it != null && MeratMarketRegisterDialogController.IsListableCandidate(it, acc, items, MarketFeature))
                    list.Add(it);
            }
        }
        AddFrom(live.Items.All);
        if (live.Furnishing != null)
        {
            foreach (var s in live.Furnishing.StorageItems)
                if (s.Item is { } r && InventoryController.ToItem(r, items) is { } it
                    && MeratMarketRegisterDialogController.IsListableCandidate(it, acc, items, MarketFeature))
                    list.Add(it);
            // Unk_CubeStock::FUN_140dfcd00 (@0x140dfcd00, ugcmapitem.cpp:243): synthesizes a CItem carrying the cube look.
            foreach (var s in live.Furnishing.StockItems)
                if (s.Look != null && InventoryController.ToItem(
                        new EquipItem { Id = s.ItemId, Uid = s.Uid, Amount = 1, HasUgc = true, Ugc = s.Look }, items) is { } it
                    && MeratMarketRegisterDialogController.IsListableCandidate(it, acc, items, MarketFeature))
                    list.Add(it);
        }
        AddFrom(live.Me.Equips);
        return list;
    }

    /// <summary>UIMeratMarketRegisterDialog::CanFindItem (@0x1413192d0, uimeratmarketregisterdialog.cpp:529-582): verifies
    /// the item is still in bag, worn equipment, furnishing storage, or cube stock.</summary>
    static bool CanFindRegisterItem(Ms2Godot.Net.LiveSession live, long uid, Ms2.Ui.Items.Item hint)
    {
        if (live == null || uid == 0) return false;
        bool InFurnishing() =>
            live.Furnishing != null && (live.Furnishing.StorageItems.Any(s => s.Item?.Uid == uid) || live.Furnishing.StockItems.Any(s => s.Uid == uid));
        bool InBagOrWorn() =>
            live.Items.Get(uid) != null || live.Me?.Equips.Any(e => e?.Uid == uid) == true;
        if (hint?.Data != null) return hint.Data.IsInstallItem ? InFurnishing() : InBagOrWorn();
        return InBagOrWorn() || InFurnishing();
    }

    /// <summary>UIBlueprintMarketDialog (0x4f7f): the blueprint market's search and preview.</summary>
    public BlueprintMarketDialogController OpenBlueprintMarket()
    {
        if (blueprintMarket is { IsClosed: false }) return null;
        if (!MarketFeature(0xec)) return null;                              // vfunc_75 (@0x140bbb150)
        if (GuideRefusesOpen("BlueprintMarketDialog")) return null;
        var live = Ms2Godot.Net.LiveSession.Instance;
        var c = new BlueprintMarketDialogController
        {
            Send = p => live?.SendTalk(p),
            RequestBlueprintBill = live == null ? null : uid => live.Bill.RequestBlueprintBill(uid),
            IsBlindProduct = BlindProduct,
            BanText = BanMarketSearchOrNull,
            // UIBlueprintMarketDialog (uiblueprintmarketdialog.cpp:565, :571): FUN_1412752d0(key, 1) -> common string lookup + ShowSystemNotice(text, 1, 1)
            Notice = SystemNotice,
            PreviewCooldownMs = () => (live?.BlueprintPreviewCooldownSeconds ?? 0) * 1000L,
            HomeItemInfo = (name, seller) => { if (HomeInfoOpen) homeInfo.SetItemInfo(name, seller); },
            Report = OpenReportDesignItem,
            OpenMarketBill = OpenMarketBill,
            PlayerName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : "",
            AccountId = () => live?.OwnAccountId ?? 0,
            CharacterId = () => live?.CharacterId ?? 0,
            BlueBalance = () => Ms2.Ui.Shop.CurrencyWallet.Merat(hudModel.Player),
            EmptySlotCount = bag => live?.Inventory?.Cells(bag).Count(cell => cell.Empty) ?? 0,
            ItemTab = id => live?.Inventory?.TabOfItem(id) ?? -1,
            InventoryTabName = InventoryTabName,
            DefaultUgcIconPath = Net.ProfileImageService.ProductIcons.DefaultIconPath,
            ServerTime = () => live?.ServerTime ?? 0,
        };
        var bpIcons = Net.ProfileImageService.ProductIcons;
        var bpPendingIcons = new Dictionary<string, List<long>>(StringComparer.Ordinal);
        c.CachedProductIcon = p =>
        {
            if (p?.Ugc?.Look is not { Flag30: 1 } look) return "";
            string file = UgcProductIcons.FileName(UgcProductIcons.BlueprintIconKind, look.Url);
            return file.Length > 0 && bpIcons.Exists(UgcProductIcons.BlueprintIconKind, file)
                ? UgcProductIcons.MoviePath(UgcProductIcons.BlueprintIconKind, file)
                : "";
        };
        c.RequestProductIcon = p =>
        {
            if (p?.Ugc?.Look is not { } look) return false;
            bool pending = bpIcons.Request(look, UgcProductIcons.BlueprintIconKind, out _, out string key);
            if (pending && key.Length > 0)
            {
                long id = p.Key.UgcId != 0 ? p.Key.UgcId : p.Ugc.Uid;
                if (!bpPendingIcons.TryGetValue(key, out var ids)) bpPendingIcons[key] = ids = new List<long>(1);
                if (!ids.Contains(id)) ids.Add(id);
            }
            return pending;
        };
        Action<int, string, string> onBpIconReady = (kind, key, moviePath) =>
        {
            if (kind != UgcProductIcons.BlueprintIconKind || c.IsClosed || !bpPendingIcons.Remove(key, out var ids)) return;
            for (int i = 0; i < ids.Count; i++) c.OnProductIconReady(ids[i], moviePath);
        };
        bpIcons.Ready += onBpIconReady;
        if (live != null && liveShop != null) c.Purchases = liveShop.Purchases;
        if (live != null) c.Held = live.MeratHeld;            // the manager's blueprint pages (m_150), filled before OnBrowse
        Action<Ms2.Net.Packets.MeretMarketBrowse> onBrowse = c.OnBrowse;
        if (live != null) live.MeretMarketBrowseReceived += onBrowse;
        if (blueprintMarket != null && blueprintMarketMovie != null) blueprintMarket.CloseAtOnce();
        if (blueprintMarketMovie != null) { blueprintMarketMovie.Host.Unload(); blueprintMarketMovie.QueueFree(); blueprintMarketMovie = null; }
        BindBoxAnswers();
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            bpIcons.Ready -= onBpIconReady;
            bpPendingIcons.Clear();
            if (live != null) live.MeretMarketBrowseReceived -= onBrowse;
            m.Host.Unload();
            m.QueueFree();
            if (blueprintMarketMovie == m) blueprintMarketMovie = null;
        };
        blueprintMarket = c; blueprintMarketMovie = m;
        uiRoot.AddChild(m);
        return c;
    }

    /// <summary>The dialogs' key steps (their vfunc_13): Tab in the register dialog goes to its onProcessKey (onTabKey), Enter in
    /// the blueprint market's focused search input searches, Enter and Tab in the market go to its onProcessKey; each only while
    /// the dialog is the top one of its layer (GetTopEntity(m_e0) == this: uimeratmarketregisterdialog.cpp:403,
    /// uiblueprintmarketdialog.cpp:291, uimeratmarketdialog.cpp:694).</summary>
    bool MeratMarketKeys(InputEventKey k)
    {
        if (k.Keycode == Key.Tab && meratRegister is { IsClosed: false } reg && ViewShown(meratRegisterMovie) && DialogGates.IsTop(MovieDialog.Live, reg) && reg.Key(true)) return true;
        if (k.Keycode == Key.Enter && blueprintMarket is { IsClosed: false } bp && ViewShown(blueprintMarketMovie) && DialogGates.IsTop(MovieDialog.Live, bp) && bp.EnterKey()) return true;
        if (k.Keycode is Key.Enter or Key.Tab && meratMarket is { IsClosed: false } mm && ViewShown(meratMarketMovie) && DialogGates.IsTop(MovieDialog.Live, mm) && mm.Key(k.Keycode == Key.Enter)) return true;
        return false;
    }

    /// <summary>The three dialogs' per-frame work (their vfunc_72): the sends a callback queued.</summary>
    void TickMeratMarkets()
    {
        if (meratMarket is { IsClosed: false } a) a.Tick();
        if (meratRegister is { IsClosed: false } b) b.Tick();
        if (blueprintMarket is { IsClosed: false } d) d.Tick();
    }

    /// <summary>BlindManager::IsBlockedId(3, the design's uid): a product the player blinded from a report
    /// (uimeratmarketcommon.cpp:180, uimeratmarketdialog.cpp:1749).</summary>
    static bool BlindProduct(long uid) => GameOptions.Blind.IsBlockedId(3, (ulong)uid);
}
