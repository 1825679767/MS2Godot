using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2.Ui.Shop;

/// <summary>
/// UIMeratMarketDialog (client/ms2/uimeratmarketdialog.cpp, OnLoadComplete @0x1412e9890; "MeratMarketDialog", UI id 0x4ec1, movie
/// uimeratmarketdialog): the meret market with its tabs, the home (0), the blue and red shops (1, 2), the designers' shop (3), my shop (4),
/// the bookmarks (5), the basket (6), the limited tab (7) and the search tab (8).
/// <list type="bullet">
/// <item>OnLoadComplete: initData with the tab list (BuildTabs @0x1412fbb10: only the tabs the features allow, the event tab only while
/// one runs), the selected tab, unitPageCount 5, the model counts, the radio labels, the balances, the notice and the search drop-down
/// (BuildSearchProvider @0x1412fcda0).</item>
/// <item>OnChangeTab (@0x1412fe0d0): the tab is stored and its page filled once (LoadTab @0x1412f3b00: initDataTo with the page's data,
/// category list BuildCategoryList, sort dropdown SetMarketInitData, the gender and job drop-downs; my shop asks modes 0x0b and 0x0c);
/// the home tab and a shop tab ask the category (mode 0x65, my designers' mode 0x66); the limited tab, once loaded, asks mode 0x67 and
/// leaving it after its event ended drops the tab (<see cref="HasEventTab"/>); leaving my shop clears the seller state and refreshes
/// the shop's counter (:3497-3501).</item>
/// <item><see cref="Open"/> (vfunc_65 @0x1412ec7d0) asks modes 0x6b, 0x16 and 0x67; the 0x67 answer adds or shows the limited tab
/// (<see cref="RefreshLimitedTab"/>).</item>
/// <item>The search (OnClickSearchAll @0x14130e350 with ApplySearchAll @0x141310110 and FillSearchData @0x14130fc10) reads the movie's
/// getSearchAllData, runs the ban check, fills the condition and marks a send; <see cref="Tick"/> (vfunc_15) sends it, mode 0x68 for a
/// search and 0x1b for a category list. A page request (OnChangePageRequest) sets the page and the direction and marks a send.</item>
/// <item>Shop rows, search paging, MyShop/Basket/Bookmark/Limited commands, buy/gift/basket/bookmark/recipe/preview, preview avatar
/// state, random sale picks, queries (<see cref="SearchByCategory"/>) and tooltips (vfunc_49) are in
/// <c>MeratMarketDialogController.Commands.cs</c>.</item>
/// </list>
/// STILL-OPEN: OnChangeTab's "dialog_open" merat_* logs (:3503-3525):
/// they go to CBigDataLogSystem, a log system this client does not have (the enchant and cut scene logs wait on it too).
/// </summary>
public sealed partial class MeratMarketDialogController : UiController
{
    public const int UiId = 0x4ec1;
    public const int UnitPageCount = 5;
    public const int TabCount = 9;
    /// <summary>The send's condition tail (m_40), 0x12 for this dialog.</summary>
    const int ConditionTail = 0x12;

    public override string Movie => "uimeratmarketdialog";
    protected override bool TweenEnabled => true;   // UIMeratMarketDialog ctor: SetTweenEnabled(1) (uimeratmarketdialog.cpp:229)
    protected override string EntityMethod => "";
    const string EntityClass = "scaleform.ms2.controls.dialog.MeratMarket.MeratMarketDialog";
    public override string TypeName => "MeratMarketDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uimeratmarketdialog.cpp:231)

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
    public Action<IOutPacket> Send = _ => { };
    /// <summary>A GMS2 connection: its server answers neither the sale settings (0x6b) nor the ads (0x67) of the MeretMarket request
    /// (its handler has no case for either mode), so those two are not sent and the limited tab waits on no answer.</summary>
    public bool Gms2;
    /// <summary>The feature switches: 0x108 (the home tab layout), 0xec (the model house button).</summary>
    public Func<int, bool> Feature = _ => false;
    /// <summary>FUN_1406a56f0 (the blue shop), IsRedMeratEnabled, IsUgcMarketEnabled.</summary>
    public bool BlueEnabled = true, RedEnabled, UgcEnabled = true;
    /// <summary>CMeratMarketMan's held lists: the ads of mode 0x67 and their request flags, the seller state, the own products.</summary>
    public MeratHeldProducts Held = new();
    /// <summary>The local player and the clock of IsProductAvailable.</summary>
    public MeratBuyer Buyer = new();
    /// <summary>The blue and red meret balances (GetMeratBalance, GetRedMeratBalance).</summary>
    public Func<long> BlueBalance = () => 0, RedBalance = () => 0;
    /// <summary>FUN_1409404f0: a balance as text.</summary>
    public Func<long, string> Money = n => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
    /// <summary>CMeratMarketMan::GetMarketNotice.</summary>
    public Func<string> MarketNotice = () => "";
    /// <summary>The local player's gender (0 male, 1 female) and job group (200 none).</summary>
    public Func<int> PlayerGender = () => 0, PlayerJob = () => 200;
    /// <summary>CShopCategoryTable: the sort tabs' gender / job flags the search reads (FUN_140ec1da0).</summary>
    public ShopCategoryTable Categories = ShopCategoryTable.Empty;
    /// <summary>The jobs of the drop-down (FUN_140222be0 and the job table): the job code and its name.</summary>
    public Func<IReadOnlyList<(int Code, string Name)>> Jobs = () => Array.Empty<(int, string)>();
    /// <summary>CBanTextChecker on the search text: the message, null when it passes.</summary>
    public Func<string, string> BanText = _ => null;
    /// <summary>The default tab (DefaultTab @0x14130a... with the game event's open tab, the opener's query), -1 for none.</summary>
    public int OpenTab = -1;
    /// <summary>CGameEventValueMeratMarketOpenTab::GetTab (@0x140424020): the tab name of the running MeratMarketOpenTab game event, "" for none.</summary>
    public Func<string> EventTab = () => "";
    /// <summary>The host's handling of the buttons that open other windows: buy meret, the star shop.</summary>
    public Action BuyMerat = () => { }, StarShop = () => { };
    /// <summary>
    /// IClientPlatform::vfunc_43(kind, on, delay): the platform's balance check, true when it ran. Kind 2 is the blue merat, 8 the
    /// red one and 0xe both. This client's platform is CClientPlatformNexonKorea (CreateClientPlatform @0x140d86270, country 0;
    /// country 3 makes the Tencent one), which keeps CClientPlatformBase's vfunc_43 (@0x140c75d10): false, nothing asked. The
    /// Tencent one (@0x140c7d9b0) runs its throttled query (FUN_140c7e3d0).
    /// </summary>
    public Func<int, bool, int, bool> CheckBalance = (_, _, _) => false;
    /// <summary>The refresh buttons' delay (uimeratmarketdialog.cpp:2784, :2794): 300000 ms, the notice's 5 minutes.</summary>
    public const int BalanceCheckDelay = 300000, BalanceCheckDelayMinutes = 5;

    /// <summary>OnClickRefreshBlueMerat (@0x1412f97d0) and OnClickRefreshRedMerat (@0x1412f98b0): the platform's balance check
    /// (<see cref="CheckBalance"/>, kind 2 or 8, delay 300000); a check that ran gives the chat line 0x9e5, else 0x9f3 with the 5
    /// minutes (FUN_1412751b0 kind 20). The buttons show only in the CN region (useMeratRefreshButton, IsRegionCN).</summary>
    void OnClickRefreshMerat(int kind)
    {
        string text = CheckBalance(kind, true, BalanceCheckDelay)
            ? CommonKey("s_meratmarket_complete_check_balance_success")
            : CommonKey("s_meratmarket_error_result_check_balance_delay_time", BalanceCheckDelayMinutes);
        ChatNotice(text);
    }

    /// <summary>OnClickReport (uimeratmarketdialog.cpp:813, uimeratmarketcommon.cpp:1223): (productKey, targetId, itemName,
    /// sellerName); the key is the row's productOID (args[0], ParseOid). Own-seller rows show notice 0x8ae instead.</summary>
    public Action<MeratKey, long, string, string> Report;
    /// <summary>The call-backs the client answers with a flow of its own (a row's buy, recipe, preview, basket, bookmark, the
    /// avatar and my shop / basket / bookmark / limited commands): the method name and the arguments.</summary>
    public Action<string, object[]> Command = (_, _) => { };
    /// <summary>CMeratMarketMan::GetBookMarkCount (@0x140d56e40) for onClickBookMark's cap.</summary>
    public Func<int> BookMarkCount = () => 0;
    public Action<Ms2.Ui.Hud.MessageBoxData> ShowData = d => Ms2.Ui.Hud.MessageBoxQueue.Show(d);
    /// <summary>m_2f2: the event tab is shown (set when BuildTabs adds it, cleared when OnChangeTab leaves it without an event).</summary>
    public bool LimitedShown { get; private set; }
    /// <summary>m_2f1: AddEventTab ran since the open.</summary>
    bool eventTabAdded;
    /// <summary>FUN_1422dc430: OnLoadComplete ran.</summary>
    bool loadDone;
    /// <summary>FUN_14096b540(2, ...) of CAdBannerManagerCli (OnLoadInit @0x1412e91a0): the running "merat" banners of the client's
    /// language slot, then of slot -1.</summary>
    public Func<IReadOnlyList<AdBannerData>> MeratBanners = () => Array.Empty<AdBannerData>();
    /// <summary>ShowHelper (@0x14130b610, uimeratmarketdialog.cpp:5775): the game menu's event mark (UIGameMenuDialog 0x4e28,
    /// FUN_14193daf0).</summary>
    public Action<bool> ShowHelperMark = _ => { };
    /// <summary>CDBPremiumProduct::GetSalePrice with the running sale events, for the market rows.</summary>
    public Func<MeratPremiumProduct, long> SalePrice = MeratProductRules.DefaultSalePrice;
    /// <summary>CloseDialog(0x4ec5) of OnUpdateItem: the register dialog.</summary>
    public Action CloseRegisterDialog = () => { };
    /// <summary>m_banner (ShopBannerManager): the banners keyed by their name (AddBanner, SetAt of m_strName, no case).</summary>
    readonly SortedDictionary<string, MeratBanner> banners = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>m_dirty flag 2: the home banners are to be built again at the next frame.</summary>
    bool bannersDirty;
    /// <summary>m_dirty flag 0x10: the star shop button is to be updated at the next frame (OnGameEventChanged).</summary>
    bool starShopDirty;
    /// <summary>The bounded banner downloader (FUN_14102a0b0, ugcimagepath.cpp:579; CUgcManager::DownloadShopBannerWithProxy);
    /// null shows no banner images.</summary>
    public BannerImages Images;
    BannerImages imagesSubscribed;
    /// <summary>The bounded UGC product icon downloader (CUgcManager::FUN_1418841f0 / FUN_141885d20, ugcmanager_4.cpp:1964-2004;
    /// UIMeratMarketDialog::FillProductRow, uimeratmarketdialog.cpp:1612-1645); null keeps the static item icon.</summary>
    public UgcProductIcons ProductIcons;
    UgcProductIcons productIconsSubscribed;

    readonly record struct SearchQueryKey(int Category, int Gender, int Level, int Sort, string Text, int Page, int Currency, int TabIndex);
    readonly record struct PendingProductIcon(long UgcId, int Tab, bool OwnShop, SearchQueryKey Query);
    readonly Dictionary<(int Kind, string Key), List<PendingProductIcon>> pendingIcons = new();

    public MeratMarketDialogController()
    {
        Unloaded += UnsubscribeImages;
        Purchases.MarkBasketLineBought = i => Held?.MarkBasketLineBought(i);
        Purchases.ClearBoughtBasketLines = () => Held?.ClearBoughtBasketLines();
    }

    void UnsubscribeImages()
    {
        if (imagesSubscribed != null) imagesSubscribed.Ready -= OnBannerImage;
        imagesSubscribed = null;
        if (productIconsSubscribed != null) productIconsSubscribed.Ready -= OnProductIconReady;
        productIconsSubscribed = null;
    }
    /// <summary>m_2f3: the dialog was opened on a query (<see cref="SearchByCategory"/>, <see cref="SearchByText"/>).</summary>
    bool queryOpened;
    /// <summary>m_4f8 / m_500: a banner opened before the movie loaded (<see cref="OpenBanner"/>), opened at the load's end (:682).</summary>
    int pendingBannerKind;
    string pendingBannerTarget = "";
    /// <summary>FUN_1418fe1c0 (uicommon.cpp:705) from ShopBanner::OpenBannerLink (@0x141348160): a "link" banner's address in the
    /// external browser.</summary>
    public Action<string> OpenUrl = _ => { };
    /// <summary>m_query.m_strText for SearchByText (@0x14130fa40, uimeratmarketdialog.cpp:6551): text search on tab 8, held while the movie is not loaded (once it is, the query is sent and kept only until its result page).</summary>
    public string PendingSearchText => queryActive && queryKind == 4 && !loadDone ? queryText : null;
    /// <summary>OnClickPreview (@0x141301710): GetInteriorPreviewDialog(0x4ee3)->FUN_140f4cd90(item id).</summary>
    public Action<int> OpenInteriorPreview;

    // ---- state --------------------------------------------------------------------------------------------------------
    /// <summary>m_250, the current tab.</summary>
    public int Tab { get; private set; }
    /// <summary>m_254, the current category (10 the hot list, 11 the new list in a shop).</summary>
    public int Category { get; private set; }
    /// <summary>The search condition (CMeratMarketSchCond): m_18 category, m_30 page, m_44 back, m_48 tab index, text.</summary>
    public int SearchCategory { get; private set; }
    public int SearchPage { get; private set; } = 1;
    public bool SearchBack { get; private set; }
    public bool SearchReset { get; private set; }
    public int SearchSort { get; private set; }
    public int SearchGender { get; private set; } = 2;
    public int SearchLevel { get; private set; } = 200;
    public int SearchCurrency { get; private set; }
    public int SearchTabIndex { get; private set; }
    public string SearchText { get; private set; } = "";
    /// <summary>m_dirty bit 1: a search or a category request is to be sent at the next frame; <see cref="SearchPending"/> is the search
    /// flavour (mode 0x68), else a category request (mode 0x65, or 0x1b with the condition).</summary>
    public bool SendPending { get; private set; }
    public bool SearchPending { get; private set; }
    /// <summary>The tab the last search was sent from, -1 before one and after the close. The client fills whatever page is up with any
    /// answer that comes; here an answer that comes for a search of an earlier window, or of a tab that was left, fills nothing
    /// (<see cref="ShowSearchPage"/>).</summary>
    int searchTab = -1;
    /// <summary>The tabs whose page was filled (GetTabCount / MarkTab).</summary>
    readonly bool[] loaded = new bool[TabCount];
    object layerPage;
    /// <summary>The tab names (TabName @0x14130a1b0), the page of a tab is its name and "Page".</summary>
    public static string TabName(int tab) => tab switch
    {
        0 => "m_tabHome", 1 => "m_tabBlueShop", 2 => "m_tabRedShop", 3 => "m_tabDesigners", 4 => "m_tabMyShop",
        5 => "m_tabBookmark", 6 => "m_tabBasket", 7 => "m_tabLimited", 8 => "m_tabSearch", _ => "",
    };
    /// <summary>ShopKindOf (@0x14130a210): the shop kind of a tab, 5 for the tabs with no shop.</summary>
    public static int ShopKindOf(int tab) => tab is >= 0 and <= 3 ? tab : 5;
    /// <summary>IsShopTab (@0x1406a5040, meratmarketbasketinfo.cpp:2336): the shop lists 10..12; every other category
    /// (100-300, 40300, 40600 in meratmarketcategory.xml) is a search.</summary>
    public static bool IsShopCategory(int category) => category is >= 10 and <= 12;
    /// <summary>FUN_1406a5060 (@0x1406a5060, meratmarketbasketinfo.cpp:2345): a shop list (10..12) or a category in 100..10000
    /// (FUN_1406a4fe0) or 40000..50000 (FUN_1406a5010).</summary>
    public static bool IsListedCategory(int category) =>
        IsShopCategory(category) || category is >= 100 and <= 10000 or >= 40000 and <= 50000;

    string Text(string key) => key;

    /// <summary>IsCurrentShopTab (@0x1412eeee0, uimeratmarketdialog.cpp:1559): the home tab, a shop tab on a shop list, the designers' tab on 10.</summary>
    bool IsCurrentShopTab() => Tab switch { 0 => true, 1 or 2 => IsShopCategory(Category), 3 => Category == 10, _ => false };

    // ---- load ---------------------------------------------------------------------------------------------------------
    /// <summary>OnLoadComplete (@0x1412e9890), see the class text.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        ApplyBanners(MeratBanners());   // OnLoadInit (@0x1412e91a0)
        layerPage = Host.Child("m_layerPage");
        HookModelHouseButton();
        var tabs = new List<object>();
        BuildTabs(tabs);
        Tab = DefaultTab();
        var data = new List<(string, object)>
        {
            ("arrTab", ToArray(tabs)),
            ("selectedTabIndex", Tab),
            ("unitPageCount", UnitPageCount),
            ("skinColors", ToArray(BuildSkinColors())),
            ("skinColorSelectedIndex", 0),
            ("myModelIndex", 0),
            ("modelCount", 5),
            ("equipContCount", 7),
            ("bgAlpha", 100),
            ("radio1Label", "$s_meratmarket_radio_my_character"),
            ("radio2Label", PlayerGender() == 0 ? "$s_meratmarket_radio_mannequin_female" : "$s_meratmarket_radio_mannequin_male"),
            ("useUgcMarket", UgcEnabled),
            ("useRedMerat", RedEnabled),
        };
        if (RedEnabled) data.Add(("redMerat", Money(RedBalance())));
        data.Add(("dpDropDownSearch", DataProvider(BuildSearchItems())));
        data.Add(("blueMerat", Money(BlueBalance())));
        data.Add(("notice", MarketNotice()));
        data.Add(("useMeratRefreshButton", false));   // IsRegionCN
        data.Add(("useStarShop", Pc.StarPointEvent));   // IsStarPointEventActive (uimeratmarketdialog.cpp:673)
        Host.Invoke(Host.Entity, "initData", Host.Obj(data.ToArray()));
        InitAvatars();
        lastTickSecond = lastRandomRefreshTime = Buyer.ServerTime();
        loadDone = true;   // no RunQuery here: a held query reaches the movie once, as LoadTab's searchItemLinkData (OnLoadComplete :614-685)
        if (pendingBannerKind != 0) OpenBanner(pendingBannerKind, pendingBannerTarget);   // :682-683
        CheckBalance(0xe, false, 1000);   // :683
        LoadSampleScore();   // :684
    }

    /// <summary>UIMeratMarketDialog::vfunc_oa0_14 (@0x1412ecf10, blue merat) and vfunc_oa0_15 (@0x1412ecfc0, red merat)
    /// (uimeratmarketdialog.cpp:1242-1255): push updated wallet text to the open movie on balance changes.</summary>
    public override void OnStatus(StatusEvent e)
    {
        if (Host?.Entity == null) return;
        if (e == StatusEvent.Merat) Host.Invoke(Host.Entity, "updateBlueMerat", Money(BlueBalance()));
        else if (e == StatusEvent.RedMerat) Host.Invoke(Host.Entity, "updateRedMerat", Money(RedBalance()));
    }

    /// <summary>vfunc_65 (@0x1412ec7d0, uimeratmarketdialog.cpp:1157-1178): the sale settings (0x6b), the bookmarks (0x16) and the
    /// ads for the limited tab (0x67, flag 2). RequestLists (BuildShopTabs) is read from the category table on demand here. The host
    /// calls it before the movie loads, as the client does: the 0x67 request drops the held ads, so the load's BuildTabs adds no limited
    /// tab from an earlier answer. A GMS2 connection sends 0x16 only (<see cref="Gms2"/>).</summary>
    public void Open()
    {
        pendingBannerKind = 0;                                 // m_4f8 / m_500 cleared
        pendingBannerTarget = "";
        if (!Gms2) Send(new MeretMarketModeRequest(0x6b));     // SendMeretMarketMode107
        Send(new MeretMarketModeRequest(0x16));                // SendMeretMarketMode22
        eventTabAdded = false;
        RequestAds();                                          // SendMeretMarketMode103(2)
    }

    void RequestAds()
    {
        if (!Gms2) Send(Held.RequestAds(2));
    }

    /// <summary>The close (uimeratmarketdialog.cpp:1198-1222): ClearTabCounts, m_2f1, m_2f2 and m_2f3 cleared; the music
    /// preview wound back, the sample cleared and the instrument manager's flag 2 dropped.</summary>
    public override void Close()
    {
        ResetPreviewSlot();   // ResetPreview (:1193) before Refresh7710 (:1208): kind 7, no pose
        CloseMusic();
        base.Close();
        UnsubscribeImages();
        pendingIcons.Clear();
        pendingBlueprintImages.Clear();
        layerPage = null;
        Array.Clear(loaded);
        SendPending = SearchPending = false;
        searchTab = -1;
        eventTabAdded = LimitedShown = loadDone = queryOpened = bannersDirty = starShopDirty = false;
        lastTickSecond = lastRandomRefreshTime = 0;
        ClearQuery();
        ResetPreviewState();
    }

    /// <summary>
    /// UIMeratMarketDialog::SearchByText (@0x14130fa80, uimeratmarketdialog.cpp:6551-6560) and RunQuery (@0x141308de0,
    /// :5216-5242): sets a tab-8 text query (category 4); when the movie is already loaded, clears any pending search and
    /// invokes searchFromItemLink on it; when not yet open/loaded, holds the query for LoadTab(8) (searchItemLinkData, :1417-1421).
    /// </summary>
    public void SearchByText(string text)
    {
        ClearQuery();
        queryActive = true;
        queryKind = 4;
        queryTab = 8;
        queryCategory = 1;
        queryText = text ?? "";
        queryOpened = true;
        RunQuery();
    }

    /// <summary>
    /// SearchByKey (@0x14130f9e0, uimeratmarketdialog.cpp:6539-6548), the chat's 'event:searchFromMeratmarket' link
    /// (UIMessenger::vfunc_45 :4719-4729): no Clear (the earlier query's other fields stay), category 0, the sort key (the
    /// market serial list, movie field marketSN), the text, the value (m_30, which makes the query active), tab 8 and the
    /// exact flag (movie field isUgc), then RunQuery (:5216); a text lifts it to value 1 and sets m_2f3 (:5218-5223).
    /// Held for the first load when the movie is not ready.
    /// </summary>
    public void SearchByKey(string key, bool exact, string text, int value)
    {
        queryKind = 0;
        queryMarketSn = key ?? "";
        queryText = text ?? "";
        queryCategory = value;
        queryTab = 8;
        queryIsUgc = exact;
        if (queryText.Length > 0) { queryTab = 8; queryCategory = 1; queryOpened = true; }
        queryActive = queryCategory != 0;
        RunQuery();
    }

    /// <summary>
    /// CUIService::FUN_141add520 (@0x141add520, uiservice.cpp:1129-1138) and its callback FUN_141add880 (@0x141add880,
    /// :1437-1451): shows a type-1 confirm box with <paramref name="text"/>; on OK (result 0), opens the Meret Market
    /// (0x4ec1) when <paramref name="searchArg"/> is empty, else runs SearchByText(<paramref name="searchArg"/>).
    /// </summary>
    public static MessageBoxData ShowAskOpenMeretMarket(
        string text, string searchArg, Action<MessageBoxData> showBox,
        Action openMarket, Action<string> searchInMarket)
    {
        string arg = searchArg ?? "";
        var box = MessageBoxQueue.CreateWithCallback(text ?? "", 1, (result, _) =>
        {
            if (result == 0)
            {
                if (arg.Length == 0) openMarket?.Invoke();
                else searchInMarket?.Invoke(arg);
            }
            return true;
        });
        showBox?.Invoke(box);
        return box;
    }

    /// <summary>TabFromName (@0x14130a270, uimeratmarketdialog.cpp:5465): the tab of a MeratMarketOpenTab event's name or a banner
    /// link's first token (:1495, :1532), compared without case; 9 for a name it does not know.</summary>
    public static int TabFromName(string name)
    {
        string n = name ?? "";
        if (n.Equals("designers", StringComparison.OrdinalIgnoreCase)) return 3;
        if (n.Equals("blue", StringComparison.OrdinalIgnoreCase) || n.Equals("premium", StringComparison.OrdinalIgnoreCase)) return 1;
        if (n.Equals("red", StringComparison.OrdinalIgnoreCase)) return 2;
        if (n.Equals("limited", StringComparison.OrdinalIgnoreCase)) return 7;
        if (n.Equals("myShop", StringComparison.OrdinalIgnoreCase)) return 4;
        if (n.Equals("bookmark", StringComparison.OrdinalIgnoreCase)) return 5;
        if (n.Equals("home", StringComparison.OrdinalIgnoreCase)) return 0;
        if (n.Equals("search", StringComparison.OrdinalIgnoreCase)) return 8;
        return 9;
    }

    /// <summary>DefaultTab (@0x14130abd0, uimeratmarketdialog.cpp:5603): with no query open, the tab the running MeratMarketOpenTab game
    /// event names (TabFromName; a name it does not know is no tab; its limited tab needs a limited product on sale, :5611-5613);
    /// else the asked tab (m_250, :5609-5610). A held query opens on its own tab whatever it is (:5605-5608). The port's
    /// opener-given tab 7 falls back to 0 without a limited product (HasLimitedTab): the client has no opener tab, its m_250 is 0
    /// or the last picked tab here.</summary>
    int DefaultTab()
    {
        int asked = OpenTab < 0 || OpenTab >= TabCount ? Tab : OpenTab;
        if (queryActive) return ResolveTab(asked);   // a held query opens on its tab, the limited one too (:5605-5608)
        int eventTab = TabFromName(EventTab());
        if (eventTab >= TabCount) return OpenTab == 7 && !HasLimitedTab() ? ResolveTab(0) : ResolveTab(asked);
        return eventTab == 7 && !HasLimitedTab() ? ResolveTab(0) : ResolveTab(eventTab);
    }

    /// <summary>HasEventTab (@0x14130b490, uimeratmarketdialog.cpp:5748-5771): an ad product that is available (loosely); with none
    /// held, the shown flag while the loaded limited tab's 0x67 is still out.</summary>
    public bool HasEventTab()
    {
        var ads = Held.AdProducts;
        if (ads.Count == 0) return loaded[7] && (Held.AdFlags & 2) != 0 && LimitedShown;
        for (int i = 0; i < ads.Count; i++) if (MeratProductRules.IsAvailable(ads[i], false, Buyer)) return true;
        return false;
    }

    /// <summary>vfunc_13 (@0x1412e9f10, uimeratmarketdialog.cpp:688): for the top dialog of its layer (the host's check), Enter
    /// (DIK 0x1c) goes to the movie's onProcessKey("onEnterKey") and Tab (0xf) to onProcessKey("onTabKey"); true = taken.</summary>
    public bool Key(bool enter)
    {
        if (IsClosed || Host?.Entity == null) return false;
        Host.Invoke(Host.Entity, "onProcessKey", enter ? "onEnterKey" : "onTabKey");
        return true;
    }

    /// <summary>IsLimitedProduct (@0x14130b170, uimeratmarketdialog.cpp:5710): the limit set's items split into equips and others
    /// (<see cref="SplitPackageItems"/>); none is false, only others is true, else an equip the local player can wear
    /// (<see cref="SplitEquipItems"/> with no item data).</summary>
    public bool IsLimitedProduct(MeratPremiumProduct p)
    {
        var equips = new List<ItemData>();
        var others = new List<ItemData>();
        SplitPackageItems(p, equips, others);
        if (equips.Count == 0) return others.Count != 0;
        var matched = new List<ItemData>();
        SplitEquipItems(equips, matched, new List<ItemData>());
        return matched.Count != 0;
    }

    /// <summary>SplitPackageItems (@0x1412f73d0, uimeratmarketdialog.cpp:2419): every limit product's item with data, an equip
    /// (type 1) to <paramref name="equips"/>, a box (type 0x19) walked through its drop box (FUN_1418bf430), anything else to
    /// <paramref name="others"/>.</summary>
    void SplitPackageItems(MeratPremiumProduct p, List<ItemData> equips, List<ItemData> others)
    {
        if (p == null) return;
        foreach (var sub in p.LimitProducts)
        {
            if (sub == null || Model.Tables.Items.Get(sub.ItemId) is not { } d) continue;
            if (d.Type != 0x19) (d.IsEquipItem ? equips : others).Add(d);
            else SplitBoxItems(0, d, equips, others);
        }
    }

    /// <summary>FUN_1418bf500 (uiavatarbase.cpp:2209), at most 4 deep: the box's drops (ItemDropTable::GetBoxItems(box, out),
    /// itemdroptable.cpp:1171) other than the box itself, split as <see cref="SplitPackageItems"/> does, a box inside walked
    /// again.</summary>
    void SplitBoxItems(int depth, ItemData box, List<ItemData> equips, List<ItemData> others)
    {
        if (depth > 3) return;
        depth++;
        int boxId = ItemTooltip.BoxId(box, Model.Tables);
        if (boxId == 0) return;
        var drops = new List<(ItemDropEntry Entry, bool ShowIconOnGachaUI)>();
        Model.Tables.IndividualDrops.GetBoxItems(boxId, drops);
        foreach (var (drop, _) in drops)
        {
            if (drop.ItemId == box.Id || Model.Tables.Items.Get(drop.ItemId) is not { } d) continue;
            if (d.Type != 0x19) (d.IsEquipItem ? equips : others).Add(d);
            else SplitBoxItems(depth, d, equips, others);
        }
    }

    /// <summary>
    /// SplitEquipItems (@0x1412f7590) -> FUN_141b48a20 (uiugcitemeditdialog.cpp:2348) with no item data: for the local player,
    /// the side (nResult) is the player's gender at the first item that passes the weapon filter and has that gender, else the
    /// other gender after any item that fails it; the items match when that side is not the other gender or every item
    /// looked at allows both. An item that passes the filter goes to <paramref name="matched"/> when it has the player's gender
    /// or the items match, else to <paramref name="others"/>. The filter (WeaponType::FUN_140ebb780, uimeratmarketcommon.cpp:101)
    /// has its two weapon categories 0 in this client (the ctor's FUN_140ebb730 sets none), so it is IsJobRecommended and
    /// IsGenderAllowed.
    /// </summary>
    void SplitEquipItems(List<ItemData> items, List<ItemData> matched, List<ItemData> others) => SplitEquipItems(null, items, matched, others);

    /// <summary>FUN_141b48a20 with item data (<paramref name="data"/>, PreviewBoxProduct's box): a data with a job limit
    /// (ItemLimit::HasJobLimit) gives the player's gender when the player passes the filter for it, else the other one; a data
    /// with a gender limit gives that gender; either way the items match only on the player's gender. A data with neither
    /// falls back to the items as <see cref="SplitEquipItems(List{ItemData}, List{ItemData}, List{ItemData})"/> does.</summary>
    void SplitEquipItems(ItemData data, List<ItemData> items, List<ItemData> matched, List<ItemData> others)
    {
        if (!Model.HasLocalPlayer) return;
        int gender = Model.Player.Gender, other = gender == 0 ? 1 : 0, job = Model.Player.JobGroup;
        bool Passes(ItemData d) => d.IsJobRecommended(job) && d.IsGenderAllowed(gender);
        int side = 2;
        bool match;
        if (data != null && (data.HasJobLimit || data.GenderLimit != 2))
        {
            side = data.HasJobLimit ? (Passes(data) ? gender : other) : data.GenderLimit;
            match = side == gender;
        }
        else
        {
            bool allAny = true;
            foreach (var d in items)
            {
                if (d == null) continue;
                if (d.GenderLimit != 2) allAny = false;
                if (Passes(d)) { if (gender == d.GenderLimit) { side = gender; break; } }
                else side = other;
            }
            match = side != other || allAny;
        }
        foreach (var d in items)
        {
            if (d == null) continue;
            if (Passes(d) && (gender == d.GenderLimit || match)) matched.Add(d);
            else others.Add(d);
        }
    }

    /// <summary>HasLimitedTab (@0x14130b330, uimeratmarketdialog.cpp:5726): an ad product available strictly that is a limited one.</summary>
    bool HasLimitedTab()
    {
        var ads = Held.AdProducts;
        for (int i = 0; i < ads.Count; i++)
            if (MeratProductRules.IsAvailable(ads[i], true, Buyer) && IsLimitedProduct(ads[i].Premium)) return true;
        return false;
    }

    /// <summary>RefreshLimitedTab (@0x14130ce70, uimeratmarketdialog.cpp:6049), from the 0x67 answer of flag 2: an unloaded limited
    /// tab is appended once (appendLimitedTab at 3 with feature 0x108, else appendTab) and opened when it is the default tab and the
    /// dialog was not opened on a query (m_2f3); a loaded one is shown again. The limited rows are built again in every case
    /// (FUN_14130db60, also on a skip).</summary>
    public void RefreshLimitedTab(bool skip)
    {
        if (Host?.Entity == null || !loadDone) return;
        if (skip) { }
        else if (!loaded[7])
        {
            if (!eventTabAdded && HasEventTab())
            {
                LimitedShown = true;
                var tab = new List<object>();
                AddEventTab(tab);
                if (Feature(0x108)) Host.Invoke(Host.Entity, "appendLimitedTab", ToArray(tab), 3);
                else Host.Invoke(Host.Entity, "appendTab", ToArray(tab));
            }
            if (!queryOpened && DefaultTab() == 7) Host.Invoke(Host.Entity, "changeTab", 7);
        }
        else if (!LimitedShown)
        {
            LimitedShown = true;
            Host.Invoke(Host.Entity, "setVisibleLimitedTab", true);
        }
        BuildLimitedRows();
    }

    /// <summary>AddEventTab (@0x1412fb7e0, uimeratmarketdialog.cpp:3112).</summary>
    void AddEventTab(List<object> tabs)
    {
        if (!eventTabAdded) ShowHelperMark(true);
        eventTabAdded = true;
        AddTab(tabs, 7, "$s_meratmarket_title_limited", "$s_meratmarket_tooltip_tab_limited", "UIMeratMarketDialog_limited", "UIMeratMarketDialog_tab_limited");
    }

    /// <summary>SetCollectState (@0x14130d150, uimeratmarketdialog.cpp:6086): my shop's collect button, only on its tab.</summary>
    public void SetCollectState(int state, long count)
    {
        if (Host?.Entity == null || Tab != 4 || Page(4) is not { } page) return;
        Host.Invoke(page, "changeCollectState", state, count > 0 ? Money(count) : "");
    }

    /// <summary>RefreshMyShop (@0x1412eef70, uimeratmarketdialog.cpp:1571): my shop's counter, the held products of 100.</summary>
    public void RefreshMyShop()
    {
        if (Host?.Entity == null || Tab != 4 || Page(4) is not { } page) return;
        var counter = Host.Get(page, "m_itemCounter");
        if (counter == null || counter is Undefined) return;
        Host.Set(counter, "text", Ms2.Quest.ClientFormat.Format(Model.Tables.Common("s_common_cur_max") ?? "", Held.Count, 100));
    }

    // ---- banners and the banner rows ------------------------------------------------------------------------------------
    /// <summary>ApplyBanners (@0x1412ee610, uimeratmarketdialog.cpp:1457): the banners again, typed by their type name (0xcf for
    /// "limited_", 0xd2 for "homeproduct_" with feature 0x108, else 0xcc); a loaded home tab rebuilds them at the next frame.
    /// FUN_141347c30 (@0x141347c30) keeps the type name, the two texts, the type and the image: FUN_14102a0b0 of the type and the
    /// url in the banner's last string (<see cref="BannerImage"/>), and the link kind of the first text (GetBannerLinkKind
    /// @0x141349e30, :136) that <see cref="OpenBanner"/> reads on a click; the movie is not given it (vfunc_1 writes imgpath and name).</summary>
    void ApplyBanners(IReadOnlyList<AdBannerData> list)
    {
        banners.Clear();
        bool home = Feature(0x108);
        if (list != null)
            foreach (var b in list)
            {
                if (b == null) continue;
                string name = b.TypeName ?? "";
                int type = name.StartsWith("limited_", StringComparison.Ordinal) ? 0xcf
                    : home && name.StartsWith("homeproduct_", StringComparison.Ordinal) ? 0xd2 : 0xcc;
                var mb = new MeratBanner { Name = name, Name2 = b.Str30 ?? "", Name3 = b.Str38 ?? "", Type = type, Url = b.Str40 ?? "", Kind = MeratBanner.LinkKind(b.Str30) };
                mb.ImgPath = BannerImage(type, mb.Url);
                banners[name] = mb;
            }
        if (loadDone && loaded[0]) bannersDirty = true;
    }

    /// <summary>FUN_14102a0b0 (@0x14102a0b0, ugcimagepath.cpp:579): the cached file of the url, or "" with a download started
    /// (CUgcManager::DownloadShopBannerWithProxy) that reaches <see cref="OnBannerImageLoaded"/>. An empty, refused or failed url
    /// stays "" (a blank slot); the downloader is bounded (<see cref="BannerImages.MaxInFlight"/>, <see cref="BannerImages.MaxDownloadSize"/>).</summary>
    string BannerImage(int kind, string url)
    {
        if (Images == null || !BannerImages.IsAllowedUrl(url)) return "";
        string path = Images.CachedPath(url);
        if (path.Length > 0) return path;
        if (imagesSubscribed == null)
        {
            imagesSubscribed = Images;
            Images.Ready += OnBannerImage;
        }
        return Images.Request(kind, url);
    }

    /// <summary>CUgcDownloadShopBanner::ProcessResult (ugcmanager_2.cpp:1106-1138): a downloaded image of the types 0xcc, 0xcf and 0xd2
    /// goes to every banner proxy of its url.</summary>
    void OnBannerImage(int kind, string url, string path)
    {
        if (kind != 0xcc && kind != 0xcf && kind != 0xd2) return;
        foreach (var b in banners.Values)
            if (b.Type == kind && string.Equals(b.Url, url, StringComparison.Ordinal)) OnBannerImageLoaded(b.Name, path, true);
    }

    /// <summary>OnBannerImageLoaded (@0x14130bf20, uimeratmarketdialog.cpp:5919): the banner's image path; with the dialog loaded a home
    /// banner (0xcc) goes to the home page's setBanner when the home tab was filled, a limited (0xcf, tab 7) or home product
    /// (0xd2, tab 0) banner rebuilds its product's row and hands it to the page's updateBg with the row's index.</summary>
    public void OnBannerImageLoaded(string key, string path, bool ok)
    {
        if (FindBanner(key) is not { } b) return;
        b.ImgPath = path ?? "";
        if (!ok || !loadDone || Host?.Entity == null) return;
        if (b.Type == 0xcc)
        {
            if (!loaded[0]) return;
            if (Page(0) is { } home) Host.Invoke(home, "setBanner", key, b.ImgPath);
            return;
        }
        int tab = b.Type == 0xcf ? 7 : b.Type == 0xd2 ? 0 : 9;
        if (tab == 9 || Page(tab) is not { } page) return;
        // FindProductInTab: the ad products on the limited tab, the shop lists on the home tab
        var product = tab == 7 ? Held.FindAdProduct(b.Key) : Held.FindProduct(b.Key, 0, true);
        if (product == null) return;
        var env = new MeratRowEnv { Model = Model, Now = Buyer.ServerTime(), SalePrice = SalePrice };
        var row = tab == 0 ? MeratMarketRows.Home(product, b, env) : MeratMarketRows.Limited(product, b, env);
        if (row == null) return;
        Host.Invoke(page, "updateBg", Host.ToAs(row), b.Product);
    }

    /// <summary>OnGameEventChanged (@0x14130b970, uimeratmarketdialog.cpp:5829): a StarShop event added (0) or removed (1) marks the
    /// star shop button for the next frame (m_dirty 0x10). The PremiumMarketSale branch is not here.</summary>
    public void OnGameEventChanged(string name, int changeType)
    {
        if (changeType is 0 or 1 && string.Equals(name, "StarShop", StringComparison.OrdinalIgnoreCase)) starShopDirty = true;
    }

    /// <summary>WriteBanners: every banner's vfunc_1 (@0x141347dd0): imgpath and name.</summary>
    List<object> WriteBanners()
    {
        var list = new List<object>(banners.Count);
        foreach (var b in banners.Values) list.Add(Host.Obj(("imgpath", b.ImgPath), ("name", b.Name)));
        return list;
    }

    /// <summary>The banner of a name (FindBanner), null for none.</summary>
    public MeratBanner FindBanner(string name) => banners.TryGetValue(name ?? "", out var b) ? b : null;

    /// <summary>FillBannerProducts (@0x1412fa370, uimeratmarketdialog.cpp:2920): a row of <paramref name="type"/> (FUN_1409bbf30:
    /// 1 the limited row, 2 the home row) for every product that can be shown; a limited set (type 3) is skipped when hidden
    /// (m_b108) or when the buyer fails it (m_bf0 not set). A premium product with no tag (FUN_1406a0fe0: m_n9c 0) links the banner
    /// of its category to the row. Returns the rows added. The generic row of type 2 without feature 0x108 is not ported (the
    /// only caller asks type 2 with the feature).</summary>
    int FillBannerProducts(int type, List<object> rows, IReadOnlyList<MeratProduct> list)
    {
        int added = 0;
        var env = new MeratRowEnv { Model = Model, Now = Buyer.ServerTime(), SalePrice = SalePrice };
        foreach (var p in list)
        {
            if (p == null) continue;
            var m = p.Premium;
            if (p.Kind == 0 && m != null && m.Type == 3)
            {
                if (m.Flag108) continue;
                if (!m.FlagF0 && !MeratProductRules.BuyerAllowed(m, Buyer)) continue;
            }
            if (type == 2 && !Feature(0x108)) continue;
            MeratBanner banner = null;
            if ((m?.BannerTag ?? 0) == 0 && FindBanner(m?.Category ?? "") is { } b)
            {
                banner = b;
                b.Product = added;
                b.Key = p.Key;
            }
            var row = type == 2 ? MeratMarketRows.Home(p, banner, env) : MeratMarketRows.Limited(p, banner, env);
            if (row == null) continue;
            rows.Add(Host.ToAs(row));
            added++;
        }
        return added;
    }

    /// <summary>
    /// BuildItemList (@0x14130c670, uimeratmarketdialog.cpp:5974), after a 0x65 page or the 0x66 list:
    /// kinds 1 and 2 build up to 18 rows of Held.Premium with page info; kind 0 with feature 0x108 calls buildHomeItemList
    /// with FillBannerProducts(2); kind 0 without 0x108 and kind 3 (designers) call buildHomeItemList with arr (Held.Premium)
    /// and arr1 (Held.Second).
    /// </summary>
    public void BuildItemList(int kind)
    {
        if (Host?.Entity == null || kind is < 0 or > 3 || Page(kind) is not { } page) return;
        if (kind == 1 || kind == 2)
        {
            var rows = new List<object>();
            int total = Held.Premium.Count;
            int to = Math.Min(17, total - 1);
            int count = FillPageRows(0, to, rows, Held.Premium);
            int endPage = total / 18;
            var info = Host.Obj(("isPrevList", false), ("curPage", 1), ("isSearchItemLink", false), ("isEndPage", false), ("endPage", endPage));
            Host.Invoke(page, "buildItemList", ToArray(rows), count, true, info);
            return;
        }
        if (kind == 0 && Feature(0x108))
        {
            var rows = new List<object>();
            if (Held.Premium.Count > 0) FillBannerProducts(2, rows, Held.Premium);
            Host.Invoke(page, "buildHomeItemList", Host.Obj(("arr", ToArray(rows))));
            return;
        }
        var rowsA = new List<object>();
        if (Held.Premium.Count > 0) FillPageRows(0, Held.Premium.Count - 1, rowsA, Held.Premium);
        var rowsB = new List<object>();
        if (Held.Second.Count > 0) FillPageRows(0, Held.Second.Count - 1, rowsB, Held.Second);
        Host.Invoke(page, "buildHomeItemList", Host.Obj(("arr", ToArray(rowsA)), ("arr1", ToArray(rowsB))));
    }

    /// <summary>FUN_14130db60 (@0x14130db60, uimeratmarketdialog.cpp:6171): on the limited tab, buildItemList of the limited rows
    /// of the ad products.</summary>
    void BuildLimitedRows()
    {
        if (Host?.Entity == null || Tab != 7 || Page(7) is not { } page) return;
        var rows = new List<object>();
        int count = FillBannerProducts(1, rows, Held.AdProducts);
        Host.Invoke(page, "buildItemList", ToArray(rows), count, true);
    }

    // ---- my shop answers ------------------------------------------------------------------------------------------------
    SearchQueryKey CurrentSearchKey() =>
        new(SearchCategory, SearchGender, SearchLevel, SearchSort, SearchText ?? "", SearchPage, SearchCurrency, SearchTabIndex);

    /// <summary>
    /// UIMeratMarketDialog::FillProductRow (@0x1412ef330, uimeratmarketdialog.cpp:1620-1643): for a non-music UGC product
    /// whose look carries an icon URL (<see cref="UgcLook.Flag30"/> == 1), sets <c>iconPath</c> to the cached local download
    /// path when already on disk, or starts a bounded icon download (<see cref="UgcProductIcons"/>), sets <c>iconPath</c> to
    /// <see cref="UgcProductIcons.DefaultIconPath"/> while loading, and records the callback target for
    /// <see cref="OnProductIconReady"/> (<c>vfunc_ugc_3</c>).
    /// A product with a blueprint first gets its calculate and model house functions (<see cref="ApplyBlueprintFunctions"/>).
    /// </summary>
    void ApplyProductIcon(MeratProduct p, Dictionary<string, object> row)
    {
        ApplyBlueprintFunctions(p, row);
        if (row == null || ProductIcons == null || p is not { Kind: 1, Ugc: { Look: { } look } u }) return;
        if (MeratHeldProducts.IsMusicType(u)) return;
        bool isBlueprint = Model?.Tables.Items.Get(u.ItemId)?.IsType16 == true
            || (!string.IsNullOrEmpty(look.Url) && look.Url.Contains("blueprint/", StringComparison.Ordinal));
        int kind = isBlueprint ? UgcProductIcons.BlueprintIconKind : UgcProductIcons.ItemIconKind;
        SubscribeProductIcons();
        bool pending = ProductIcons.Request(look, kind, out string iconPath, out string iconKey);
        if (pending)
        {
            if (!string.IsNullOrEmpty(iconPath)) row["iconPath"] = iconPath;
            long ugcId = p.Key.UgcId != 0 ? p.Key.UgcId : u.Uid;
            bool ownShop = !queryActive && !IsCurrentShopTab() && (Tab == 1 || Tab == 3);
            var cb = new PendingProductIcon(ugcId, Tab, ownShop, CurrentSearchKey());
            var k = (kind, iconKey);
            if (!pendingIcons.TryGetValue(k, out var list)) pendingIcons[k] = list = new List<PendingProductIcon>(1);
            if (!list.Contains(cb)) list.Add(cb);
        }
        else if (!string.IsNullOrEmpty(iconPath))
        {
            row["iconPath"] = iconPath;
        }
    }

    /// <summary>Hooks <see cref="OnProductIconReady"/> to the current <see cref="ProductIcons"/> once.</summary>
    void SubscribeProductIcons()
    {
        if (productIconsSubscribed == ProductIcons) return;
        if (productIconsSubscribed != null) productIconsSubscribed.Ready -= OnProductIconReady;
        productIconsSubscribed = ProductIcons;
        ProductIcons.Ready += OnProductIconReady;
    }

    /// <summary>
    /// UIMeratMarketDialog::vfunc_ugc_3 (@0x1412ed650, uimeratmarketdialog.cpp:1319-1343): refreshes every market row
    /// waiting on the downloaded product icon via <c>updateProductIcon</c> with <c>{ productOID, iconPath }</c>.
    /// </summary>
    void OnProductIconReady(int kind, string iconKey, string moviePath)
    {
        if (IsClosed || Host?.Entity == null || string.IsNullOrEmpty(iconKey)) return;
        if (kind == UgcProductIcons.BlueprintImageKind)
        {
            OnBlueprintImageReady(iconKey, moviePath);
            return;
        }
        if (!pendingIcons.Remove((kind, iconKey), out var waiters)) return;
        var currentQuery = CurrentSearchKey();
        for (int i = 0; i < waiters.Count; i++)
        {
            var cb = waiters[i];
            object target;
            if (cb.Tab != Tab)
            {
                if (!cb.OwnShop && cb.Tab != 0) target = Page(cb.Tab);
                else continue;
            }
            else if (!cb.OwnShop || cb.Query == currentQuery)
            {
                target = Host.Entity;
            }
            else
            {
                continue;
            }
            if (target == null) continue;
            string oid = MeratMarketRows.Key(new MeratKey(0, cb.UgcId));
            Host.Invoke(target, "updateProductIcon", Host.Obj(("productOID", oid), ("iconPath", moviePath ?? "")));
        }
    }

    /// <summary>FillProductRow (@0x1412ef330, uimeratmarketdialog.cpp:1612) of a My Shop user-designed product
    /// (OnRegisterItem :6265 and OnUpdateItem :6316 pass Unk_MmViewScope::Set with m_bDebug=true at :7189 so sellCount and
    /// period are populated): its row, null without a local player or for a premium product.</summary>
    internal Dictionary<string, object> ProductRow(MeratProduct p)
    {
        if (!Buyer.HasPlayer()) return null;
        var row = MeratMarketRows.Ugc(p, Model, myShop: true, isBlind: IsBlindProduct);
        ApplyProductIcon(p, row);
        return row;
    }

    /// <summary>OnProductStateChanged (@0x14130deb0, uimeratmarketdialog.cpp:6217), from 0x15 (OnProductSaleStateChanged,
    /// meratmarketman.cpp:2379): my shop's page gets changeState with {saleState, period}, the product key and the preview model's
    /// index (m_model.IndexOf: the client never fills m_model, so it is always -1 there too); then on my shop's tab a product
    /// that went to state 3 with sale kind 1 shows its item with common 0xa32 (:6238-6257).</summary>
    public void OnProductStateChanged(MeratProduct p)
    {
        if (Host?.Entity == null || p?.Ugc is not { } u) return;
        if (Page(4) is { } page)
            Host.Invoke(page, "changeState", Host.Obj(("saleState", (int)u.State), ("period", MeratMarketRows.Period(u.SaleEnd))),
                MeratMarketRows.Key(p.Key), -1);
        if (Tab == 4 && u.State == 3 && u.SellKind == 1) ShowProductItemMessage(p, 0xa32);
    }

    /// <summary>OnRegisterItem (@0x14130e2e0, uimeratmarketdialog.cpp:6262), from 0x0d: on my shop's tab registerItemComplete with
    /// the row, the product's item with common 0xa33, then RefreshMyShop.</summary>
    public void OnRegisterItem(MeratProduct p)
    {
        if (Host?.Entity == null || p == null) return;
        if (Tab == 4 && Page(4) is { } page && ProductRow(p) is { } row) Host.Invoke(page, "registerItemComplete", Host.ToAs(row));
        ShowProductItemMessage(p, 0xa33, DesignUploadSound);   // :6281
        RefreshMyShop();
    }

    /// <summary>OnRemoveItem (@0x14130e560, uimeratmarketdialog.cpp:6287), from 0x0e: removeItemComplete with the listing id as
    /// text and the preview model's index (m_model's key never matches: -1, as in the client), the product's item with common
    /// 0xa34, then RefreshMyShop.</summary>
    public void OnRemoveItem(MeratProduct p)
    {
        if (Host?.Entity == null || p == null) return;
        if (Page(4) is { } page)
            Host.Invoke(page, "removeItemComplete", (p.Ugc?.Uid ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture), -1);
        ShowProductItemMessage(p, 0xa34);
        RefreshMyShop();
    }

    /// <summary>OnUpdateItem (@0x14130e790, uimeratmarketdialog.cpp:6311), from 0x12 / 0x13: updateItemData with the row, then when
    /// the product has an item (CreateProductItem @0x140ebc070) the register dialog closed and the item shown with common 0xa35.</summary>
    public void OnUpdateItem(MeratProduct p)
    {
        if (Host?.Entity == null || p == null) return;
        if (Page(4) is { } page && ProductRow(p) is { } row) Host.Invoke(page, "updateItemData", Host.ToAs(row));
        if (CreateProductItem(p) is not { } item) return;
        CloseRegisterDialog();
        ShowItemMessageBox(item, Common(0xa35), DesignUploadSound);   // :6330
    }

    /// <summary>DAT_143ad76a8 (uimeratmarketdialog.cpp:213): the sound the register (0xa33) and update (0xa35) item boxes play.</summary>
    public const string DesignUploadSound = "design_Upload";

    /// <summary>FUN_141349ae0 (unit_141347b10.cpp:504): the product's item (CreateProductItem) in an item box with common
    /// <paramref name="stringId"/> and <paramref name="sound"/>; nothing when the product has no item.</summary>
    void ShowProductItemMessage(MeratProduct p, int stringId, string sound = "")
    {
        if (CreateProductItem(p) is { } item) ShowItemMessageBox(item, Common(stringId), sound);
    }

    /// <summary>ShowItemMessageBox (@0x141349ba0, unit_141347b10.cpp:518): a type 0x11 box with the text, a callback that only
    /// closes it, the sound when one is given (SetSound; 0xa33 and 0xa35 pass "design_Upload", 0xa32 and 0xa34 an empty one,
    /// which keeps the box's own) and the item entry (its name coloured by rarity, count 0, max -1, price -1, unit count 1).</summary>
    void ShowItemMessageBox(Item item, string text, string sound = "")
    {
        var box = MessageBoxQueue.Create(0x11, text, null, "");
        box.Callback = (_, _) => true;   // FUN_141349e10
        if (sound.Length > 0) box.Sound = sound;
        box.SetItemEntry(item, new ItemTooltip(Model, 0).Name(item), 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);
        ShowData(box);
    }

    /// <summary>The client constant UgcMarketNewMusicScoreItemID (+0x8ff0, default 35100001, constantsblocks.cpp:1142): the item
    /// a music product is made of.</summary>
    public int MusicScoreItemId = 35100001;

    /// <summary>CreateProductItem (@0x140ebc070, uimeratmarketcommon.cpp:254): a UGC product's item (the score item of the
    /// constants for music, category 400..499) at the item's grade (m_n1f8 = GetItemGrade, ugcdef.cpp:2091), with the score
    /// copied in (SetFromScoreInfo, itemsocketsystemutil.cpp:1816) and, when the item has a UGC block, the look and (a type 0x16
    /// item) the blueprint; a premium product's item at its grade; null for an unknown item.</summary>
    public Item CreateProductItem(MeratProduct p)
    {
        if (Host?.Model is not { } model || p == null) return null;
        var items = model.Tables.Items;
        if (p.Kind == 0) return p.Premium is { } pm ? Item.Create(items, pm.ItemId, pm.Grade) : null;
        if (p.Kind != 1 || p.Ugc is not { } u) return null;
        bool music = MeratHeldProducts.IsMusicType(u);
        var data = items.Get(music ? MusicScoreItemId : u.ItemId);
        if (data == null) return null;
        var item = Item.Create(data, items.Get(u.ItemId)?.Rank ?? 0);
        var rec = new Ms2.Net.Packets.EquipItem { Id = data.Id, Rarity = item.Rarity, Amount = 1 };
        if (music && u.Music is { } m)
        {
            rec.HasMusic = true;
            rec.MusicDuration = m.Length; rec.MusicCategory = m.Instrument;      // m_n18 = info.m_n20, m_n1c = info.m_n24
            rec.MusicTitle = m.Text30 ?? ""; rec.MusicWriter = m.Text28 ?? "";   // m_str28 = info.m_str30, m_str20 = info.m_str28
            rec.MusicState = 1;                                                  // m_n38 = 1
        }
        if (data.HasCubeTextureMesh || data.IsUgcType)
        {
            rec.HasUgc = true;
            rec.Ugc = u.Look;
            if (data.IsUgcType && u.Blueprint is { } b)                          // CItem::FUN_140526010: GetType() == 0x16
                rec.Blueprint = new Ms2.Net.Packets.UgcBlueprint
                {
                    Uid = b.Uid, Length = b.Length, Width = b.Width, Height = b.Height, CreationTime = b.CreationTime, Type = b.Type,
                    AccountId = b.AccountId, CharacterId = b.CharacterId, CharacterName = b.Name ?? "",
                };
        }
        item.Record = rec;
        return item;
    }

    /// <summary>GetPage (@0x14130a410, uimeratmarketdialog.cpp:5500): the layer's child named the tab's name and "Page" (the
    /// movie's createPage adds it with addChild, so it is a child, not a member).</summary>
    internal object Page(int tab)
    {
        if (layerPage == null || Host?.Entity == null) return null;
        var page = Host.Invoke(layerPage, "getChildByName", TabName(tab) + "Page");
        return page == null || page is Undefined ? null : page;
    }

    int ResolveTab(int tab)
    {
        if (tab != 0) return tab;
        if (BlueEnabled) return 0;
        if (RedEnabled) return 2;
        if (UgcEnabled) return 3;
        return 6;
    }

    object ToArray(IEnumerable<object> values)
    {
        var arr = Host.RT.Construct(Host.RT.GetClass("Array"), Array.Empty<object>());
        foreach (var v in values) Host.Invoke(arr, "push", v);
        return arr;
    }

    object DataProvider(IEnumerable<object> values)
    {
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        foreach (var v in values) Host.Invoke(dp, "push", v);
        return dp;
    }

    void AddTab(List<object> tabs, int index, string label, string tooltip, string pageCls, string clsName)
    {
        tabs.Add(Host.Obj(
            ("clsName", clsName.Length == 0 ? "UIMeratMarketDialog_tab" : clsName),
            ("name", TabName(index)),
            ("label", label),
            ("tooltip", tooltip),
            ("tabIndex", index),
            ("pageCls", pageCls),
            ("visible", index != 8)));
    }

    /// <summary>BuildTabs (@0x1412fbb10): the home layout of feature 0x108 puts the limited tab before the designers' tabs.</summary>
    void BuildTabs(List<object> tabs)
    {
        bool home = BlueEnabled;
        bool hasEvent = HasEventTab();
        void Limited()
        {
            AddEventTab(tabs);
            LimitedShown = true;
        }
        void Ugc()
        {
            AddTab(tabs, 3, "$s_meratmarket_title_designers", "$s_meratmarket_tooltip_tab_designers", "UIMeratMarketDialog_shop", "");
            AddTab(tabs, 4, "$s_meratmarket_title_myshop", "$s_meratmarket_tooltip_tab_myshop", "UIMeratMarketDialog_myshop", "");
            AddTab(tabs, 5, "", "$s_meratmarket_tooltip_tab_bookmark", "UIMeratMarketDialog_bookmark", "");
        }
        bool newHome = Feature(0x108);
        if (home) AddTab(tabs, 0, "", "$s_meratmarket_tooltip_tab_home", newHome ? "UIMeratMarketDialog_home_newbm" : "UIMeratMarketDialog_home", "UIMeratMarketDialog_tab_home");
        if (BlueEnabled) AddTab(tabs, 1, "$s_meratmarket_title_blue", "$s_meratmarket_tooltip_tab_premium", "UIMeratMarketDialog_shop", "");
        AddTab(tabs, 6, "", "$s_meratmarket_tooltip_tab_basket", "UIMeratMarketDialog_basket", "");
        if (RedEnabled) AddTab(tabs, 2, "$s_meratmarket_title_red", "$s_meratmarket_tooltip_tab_red", "UIMeratMarketDialog_shop", "");
        if (newHome)
        {
            if (hasEvent) Limited();
            if (UgcEnabled) Ugc();
        }
        else
        {
            if (UgcEnabled) Ugc();
            if (hasEvent) Limited();
        }
        AddTab(tabs, 8, "", "", "UIMeratMarketDialog_search", "");
    }

    /// <summary>BuildSearchProvider (@0x1412fcda0).</summary>
    IEnumerable<object> BuildSearchItems()
    {
        yield return Host.Obj(("label", "$s_meratmarket_dropdown_search_all"), ("tabIndex", 0));
        if (BlueEnabled) yield return Host.Obj(("label", "$s_meratmarket_dropdown_search_blue"), ("tabIndex", 1));
        if (RedEnabled) yield return Host.Obj(("label", "$s_meratmarket_dropdown_search_red"), ("tabIndex", 2));
        if (UgcEnabled) yield return Host.Obj(("label", "$s_meratmarket_dropdown_search_designers"), ("tabIndex", 3));
    }

    // ---- tabs ---------------------------------------------------------------------------------------------------------
    /// <summary>OnChangeTab (@0x1412fe0d0).</summary>
    public void ChangeTab(int tab)
    {
        if (Host?.Entity == null || tab < 0 || tab >= TabCount) return;
        int prev = Tab;
        Tab = tab;
        ShowUgcTerms(prev, tab);
        bool fresh = !loaded[tab];
        if (fresh) LoadTab(tab);
        if (prev == 7 && !HasEventTab())
        {
            Host.Invoke(Host.Entity, "setVisibleLimitedTab", false);
            LimitedShown = false;
        }
        if (tab == 0) SelectCategory(ShopKindOf(tab), 10);
        else if (tab == 7 && !fresh) RequestAds();
        if (prev == 4 && tab != prev)
        {
            // SetSellerState(0) tells the open market (SetCollectState with m_nd8, the settled sum, not held: the tab is no longer 4).
            if (Held.SetSellerState(0)) { Held.ResetSettledTotal(); SetCollectState(0, 0); }
            RefreshMyShop();
        }
    }

    /// <summary>GetRegion (localepath.cpp:394, the data's region: KR 0, JP 1, NA 2, CN 3); the UGC terms box shows at 1 only.</summary>
    public Func<int> Region = () => 0;
    /// <summary>FUN_141900c80 (uicommon.cpp:1416), which the terms box's answer runs first: buttons 2 and 3 open the story book and
    /// the web page and keep the box.</summary>
    public Func<UgcTermsGuide> TermsGuide = () => new UgcTermsGuide();
    /// <summary>m_638: the designers' terms were agreed while the dialog lives (OnUgcTermsConfirm button 0); ResetUgcTermsAgreed clears it.</summary>
    public bool UgcTermsAgreed { get; private set; }

    /// <summary>ResetUgcTermsAgreed (@0x141310fe0): the terms box shows again on the next designers' tab.</summary>
    public void ResetUgcTermsAgreed() => UgcTermsAgreed = false;

    /// <summary>ShowUgcTerms (@0x1412ee460, uimeratmarketdialog.cpp:1436), from OnChangeTab with the tab left and the tab opened:
    /// on the designers' tab (3) at region 1 until agreed, the terms box (type 0x1e, "$s_msgbox_ugc_shop_terms_content" titled
    /// "$s_msgbox_ugc_shop_terms_title"; the movie resolves the keys) carrying the tab left as its int argument. Its answer,
    /// OnUgcTermsConfirm (@0x141306850): FUN_141900c80, then button 0 marks the terms agreed and button 1 changes back to that tab.</summary>
    void ShowUgcTerms(int prevTab, int tab)
    {
        if (tab != 3 || Region() != 1 || UgcTermsAgreed) return;
        var box = MessageBoxQueue.CreateWithCallback("$s_msgbox_ugc_shop_terms_content", 0x1e, (button, b) =>
        {
            bool close = TermsGuide().Answer(button);
            if (button == 0) UgcTermsAgreed = true;
            else if (button == 1 && !IsClosed && Host?.Entity is { } root) Host.Invoke(root, "changeTab", b.ArgInt(0, 0));
            return close;
        });
        box.Title = "$s_msgbox_ugc_shop_terms_title";
        box.Append(prevTab);
        ShowData(box);
    }

    /// <summary>LoadTab (@0x1412f3b00): the page's data, once.</summary>
    void LoadTab(int tab)
    {
        loaded[tab] = true;
        var data = new List<(string, object)>();
        int shop = 2;
        switch (tab)
        {
            case 0:
                data.Add(("banners", ToArray(WriteBanners())));
                data.Add(("homeBannerShowTick", Model.Tables.MeratMarketHomeBannerShowTick));
                break;
            case 4:
                Send(new MeretMarketModeRequest(0x0b));
                Send(new MeretMarketModeRequest(0x0c));
                break;
            case 5:
                data.Add(("sellerMax", 16));
                data.Add(("arrSeller", ToArray(BuildSellerRows())));
                AddSortDropDown(data, 1);
                AddGenderJob(data, true);
                break;
            case 6:
                data.Add(("arrItems", ToArray(BuildBasketRows())));
                break;
            case 1: case 2: case 3:
                shop = tab == 3 ? 1 : 0;
                if (Page(tab) is { } shopPage) BuildCategoryList(shopPage, tab);
                AddSortDropDown(data, shop);
                AddGenderJob(data, true);
                if (queryActive && queryTab == tab)
                {
                    data.Add(("searchItemLinkData", BuildQueryObject()));   // m_query stays held for ShowSearchPage (:1395-1399, :1416-1420)
                }
                data.Add(("bestPageClsName", shop == 0 ? "UIMeratMarketDialog_shop_bestpage" : "UIMeratMarketDialog_shop_bestpage_2"));
                break;
            case 8:
                data.Add(("arrSearch", ToArray(new[] { Host.Obj(("label", "$s_meratmarket_search_category"), ("findWord", ""), ("id", 1)) })));
                AddGenderJob(data, false);
                if (queryActive && queryTab == 8)
                {
                    data.Add(("searchItemLinkData", BuildQueryObject()));   // m_query stays held for ShowSearchPage (:1395-1399, :1416-1420)
                }
                break;
        }
        if (Page(tab) is { } page)
            Host.Invoke(Host.Entity, "initDataTo", page, Host.Obj(data.ToArray()), shop == 2 ? "" : shop == 0 ? "premium" : "ugc");
        if (tab == 7) BuildLimitedRows();
    }

    /// <summary>SetGenderSelection and FillJobDropDown: the player's gender and job, or every gender and job.</summary>
    void AddGenderJob(List<(string, object)> data, bool mine)
    {
        int gender = mine ? PlayerGender() : 2;
        data.Add(("genderData", Host.Obj(("male", 0), ("female", 1), ("all", 2), ("selectGender", gender))));
        int job = mine ? PlayerJob() : 200;
        var list = new List<object> { Host.Obj(("label", "$s_blackmarket_dropdown_joball"), ("jobCode", 200)) };
        int selected = 0;
        foreach (var (code, name) in Jobs())
        {
            if (code is 0 or 1) continue;
            list.Add(Host.Obj(("label", name), ("jobCode", code)));
            if (code == job) selected = list.Count - 1;
        }
        data.Add(("dpDropDownJob", DataProvider(list)));
        data.Add(("dpDropDownJobSelectedIndex", selected));
    }

    /// <summary>SelectCategory (@0x1412f9990): a shop category asks the shop's list.</summary>
    void SelectCategory(int kind, int category)
    {
        if (kind == 5 || !IsShopCategory(category)) return;
        Category = category;
        if (kind == 3) Send(new MeretMarketModeRequest(0x66));
        else Send(new MeretMarketTabRequest((byte)kind, (byte)category));
    }

    // ---- search -------------------------------------------------------------------------------------------------------
    static int GenderCode(int g) => g switch { 2 => 3, 0 => 1, 1 => 2, _ => 0 };   // FUN_140222b30
    /// <summary>CurrentListId (@0x14130ab70): the category list of tabs 1 / 2 / 3 (100000 / 100001 / 110000), else 0.</summary>
    public int CurrentListId() => Tab switch { 1 => 100000, 2 => 100001, 3 => 110000, _ => 0 };

    /// <summary>FillSearchData (@0x14130fc10, uimeratmarketdialog.cpp:6584-6650): the movie's gender, sort, level and page into
    /// the condition. The movie's gender and job are kept on the search tab (8), when forced, or when the category's sort tab
    /// of the current list sets sortGender / sortJob (FUN_140ec1da0); else 2 and 200.</summary>
    void FillSearchData(object data, bool force)
    {
        int gender = 2, job = 200;
        if (data != null && data is not Undefined)
        {
            var g = Host.Get(data, "gender");
            if (!Rt.IsNullish(g)) gender = (int)Rt.ToNumber(g);
            var so = Host.Get(data, "sort");
            SearchSort = Rt.IsNullish(so) ? 0 : (int)Rt.ToNumber(Host.Get(so, "sortValue"));
            var sj = Host.Get(data, "sortJob");
            if (!Rt.IsNullish(sj)) job = (int)Rt.ToNumber(Host.Get(sj, "jobCode"));
            SearchPage = (int)Rt.ToNumber(Host.Get(data, "page"));
        }
        var (byGender, byJob) = Tab == 8 || force ? (true, true) : Categories.SortFlags(CurrentListId(), Category);
        SearchGender = byGender ? gender : 2;
        SearchLevel = byJob ? job : 200;
        SearchCurrency = Tab switch { 1 => 1, 2 => 2, _ => 0 };
        SearchBack = false;
    }

    /// <summary>OnClickSearchAll (@0x14130e350) through ApplySearchAll (@0x141310110): the movie's text, the ban check, the condition.</summary>
    public void SearchAll(object obj) => SearchAll(obj, true);

    /// <summary>ApplySearchAll (@0x141310110): <paramref name="all"/> (the search button) clears the condition (reset 0) and takes the
    /// movie's text, currency and tab index; the list's own path (OnChangeList on the search tab) keeps the held ones.</summary>
    void SearchAll(object obj, bool all)
    {
        if (Host?.Entity == null) return;
        var data = Host.Invoke(Host.Entity, "getSearchAllData");
        string word = "";
        int tabIndex = SearchTabIndex;
        if (data != null && data is not Undefined)
        {
            word = (Rt.ToString(Host.Get(data, "findWord")) ?? "").Trim();
            if (word.Length == 0) return;
            if (BanText(word) is { } message)
            {
                if (Page(Tab) is { } page)
                {
                    Host.Invoke(page, "buildItemList", DataProvider(Array.Empty<object>()), 0, true);
                    Host.Invoke(page, "updateNoticeText", Ms2.Quest.ClientFormat.Format(Model.Tables.Common(0xa13), message));
                }
                return;
            }
            var drop = Host.Get(data, "dropDownData");
            if (!Rt.IsNullish(drop)) tabIndex = (int)Rt.ToNumber(Host.Get(drop, "tabIndex"));
        }
        int saved = SearchCurrency;
        if (all) { SearchSort = 0; SearchPage = 1; SearchReset = false; }   // Clear (@0x1406a35e0): m_3c 0
        Category = 1;
        FillSearchData(obj, all);
        if (all)
        {
            SearchText = word;
            SearchCurrency = tabIndex == 2 ? 2 : tabIndex is 1 or 3 ? 1 : 0;
            SearchTabIndex = tabIndex;
        }
        else SearchCurrency = saved;
        SearchPage = 1;
        SearchCategory = 1;
        SendPending = SearchPending = true;
        ClearQuery();   // RequestPending (@0x14130fba0, uimeratmarketdialog.cpp:6576-6581): m_query.Clear()
    }

    /// <summary>OnChangeList (@0x1412f9490): the page's own search (a category list), a refresh when asked.</summary>
    bool ChangeList(object[] args, bool refresh)
    {
        if (args.Length == 0) return false;
        if (Tab == 8) { SearchAll(args[0], false); SearchReset = refresh; return true; }
        int category = (int)Rt.ToNumber(Host.Get(args[0], "categoryIndex"));
        Category = category;
        if (IsShopCategory(category)) { if (searchTab == Tab) searchTab = -1; return true; }   // the shop's own list: a late search answer does not replace it
        FillSearchData(args[0], false);
        SearchCategory = category;
        SearchText = "";
        SearchReset = refresh;
        SendPending = true; SearchPending = false;
        ClearQuery();   // RequestPending (:6660)
        return true;
    }

    /// <summary>m_640 / m_openTime: last server second ticked (vfunc_72 @0x1412eb730) and last random-sale refresh time
    /// (CMeratMarketMan::RefreshRandomSaleProducts @0x140d553a0, meratmarketman.cpp:690-717).</summary>
    long lastTickSecond;
    long lastRandomRefreshTime;

    /// <summary>vfunc_15 + vfunc_72 (each frame): a marked send and the once-per-second random-sale expiry refresh.
    /// A search is mode 0x68 with the tab index, a shop category its list, any other category mode 0x1b with the
    /// condition (the page fix-up of SendMeretMarketMode27: the page stepping back by four).</summary>
    public void Tick()
    {
        long now = Buyer.ServerTime();
        if (now != lastTickSecond)
        {
            lastTickSecond = now;
            if (!IsClosed && loadDone && Buyer.HasPlayer()) RefreshRandomSaleProducts(now);
        }
        if (bannersDirty && Host?.Entity != null)
        {
            bannersDirty = false;
            Host.Invoke(Host.Entity, "buildBanners", ToArray(WriteBanners()));
        }
        if (starShopDirty && Host?.Entity != null)   // vfunc_15 (uimeratmarketdialog.cpp:959): updateStarShop
        {
            starShopDirty = false;
            Host.Invoke(Host.Entity, "updateStarShop", Pc.StarPointEvent);
        }
        if (MusicPlaying && Host?.Entity != null) TickMusic();   // :964-970
        if (!SendPending || Host?.Entity == null) return;
        SendPending = false;
        if (!SearchPending && IsShopCategory(SearchCategory)) { Send(new MeretMarketTabRequest((byte)ShopKindOf(Tab), (byte)SearchCategory)); return; }
        // vfunc_15 (uimeratmarketdialog.cpp:943): mode 0x1b only for a category above 0
        if (!SearchPending && SearchCategory <= 0) return;
        int page = SearchPage;
        var cond = new MeratSearchCond(SearchCategory, (byte)GenderCode(SearchGender), MeratProductRules.JobBit(SearchLevel), (byte)SearchSort, SearchText,
            page, page, (byte)SearchCurrency, (byte)(SearchReset ? 1 : 0), ConditionTail);
        cond = MeratSearchCond.ForPage(cond, page, SearchBack);
        searchTab = Tab;
        // SendMeretMarketMode104(m_spSearch, m_spSearch->m_48) (uimeratmarketdialog.cpp:936): the trailer is the condition's tab index
        Send(SearchPending ? new MeretMarketSortedSearchRequest(cond, (byte)SearchTabIndex) : new MeretMarketSearchRequest(cond));
        SearchPending = false;
    }

    // ---- callbacks (vfunc_28, @0x1412ea0e0) -------------------------------------------------------------------------------
    public override bool OnCallback(string name, object[] args)
    {
        if (HandleAvatarCallback(name, args)) return true;
        switch (name.ToLowerInvariant())
        {
            case "onchangetab":
                if (args.Length > 0) ChangeTab((int)Rt.ToNumber(args[0]));
                return true;
            case "onchangehomecategory":
                if (args.Length >= 2)
                {
                    int category = (int)Rt.ToNumber(args[0]);
                    SelectCategory(ShopKindOf(Tab), category);
                    if (!Rt.IsNullish(args[1])) Host.Set(args[1], "frame", category == 0xb ? "new" : "hot");
                }
                return true;
            case "onchangecategory": case "onchangelist":
                ChangeList(args, false);
                return true;
            case "ongetsearchattrvisible":
                // OnGetSearchAttrVisible @0x1412ff700 (uimeratmarketdialog.cpp:3757-3768): the category's sort tab of the current
                // list (FUN_140ec1da0) answers genderVisible / jobVisible into the movie's object.
                if (args.Length >= 2 && !Rt.IsNullish(args[1]))
                {
                    var (byGender, byJob) = Categories.SortFlags(CurrentListId(), (int)Rt.ToNumber(args[0]));
                    Host.Set(args[1], "genderVisible", byGender);
                    Host.Set(args[1], "jobVisible", byJob);
                }
                return true;
            case "onchangecategoryonly":
                if (args.Length > 0) Category = (int)Rt.ToNumber(args[0]);
                return true;
            case "onclickreport":
                if (args.Length >= 4)
                {
                    string local = PlayerName();
                    if (string.IsNullOrEmpty(local)) return true;   // ReportProduct (uimeratmarketcommon.cpp:1225): no local player
                    var key = MeratMarketRows.ParseKey(Rt.ToString(args[0]) ?? "");
                    string seller = MeratMarketRows.ReportedSeller(RealName(Rt.ToString(args[3])), Held?.FindProduct(key, selectedSellerId));
                    if (string.Equals(local, seller, StringComparison.OrdinalIgnoreCase))
                        Notice(Common(Ms2.Ui.Hud.UserReportData.SelfProductNotice));
                    else
                        Report?.Invoke(key, NumberText.ParseInt64W(Rt.ToString(args[1])),
                            Rt.ToString(args[2]) ?? "", seller);
                }
                return true;
            case "onchangepage":
                if (args.Length >= 2)
                {
                    int first = (int)Rt.ToNumber(args[0]), count = (int)Rt.ToNumber(args[1]);
                    BuildPage(first, first + count);
                }
                return true;
            case "onchangepagerequest":
                if (args.Length >= 2 && !IsShopCategory(Category))
                {
                    SearchPage = (int)Rt.ToNumber(args[0]);
                    SearchBack = Rt.ToNumber(args[1]) < 0;
                    SearchReset = false;
                    SendPending = true; SearchPending = Tab == 8;
                    ClearQuery();   // RequestPending (:3568)
                }
                return true;
            case "onclickrefresh":
                if (IsCurrentShopTab()) SelectCategory(ShopKindOf(Tab), 10);
                else ChangeList(args, true);
                return true;
            case "onclickbuymerat": BuyMerat(); return true;
            case "onclickrefreshbluemerat": OnClickRefreshMerat(2); return true;
            case "onclickrefreshredmerat": OnClickRefreshMerat(8); return true;
            case "onclickstarshop": StarShop(); return true;
            case "onclicksearchall":
                SearchAll(args.Length > 0 ? args[0] : null);
                Host?.Invoke(Host.Entity, "changeTabToSearch", Host.Obj());   // OnClickSearchAll (uimeratmarketdialog.cpp:4052), every press
                return true;
        }
        // onClickBookMark: at 16 bookmarks the notice BlockFormat(0xa1e, 16) instead (uimeratmarketdialog.cpp:836-846)
        if (name.Equals("onClickBookMark", StringComparison.OrdinalIgnoreCase) && BookMarkCount() >= MeratHeldProducts.BookMarkCap)
        {
            ShowData(Ms2.Ui.Hud.MessageBoxQueue.Create(0, Ms2.Quest.ClientFormat.Format(Model.Tables.Common(0xa1e) ?? "", MeratHeldProducts.BookMarkCap), null, ""));
            return true;
        }
        if (string.Equals(name, "onClickPreview", StringComparison.OrdinalIgnoreCase)) { OnClickPreview(args); return true; }
        if (HandleMarketCommand(name, args)) return true;
        if (Tab is 4 or 5 or 6 or 7 && HandleTabCommand(Tab, name, args)) return true;
        return base.OnCallback(name, args);
    }

    /// <summary>
    /// OnClickPreview (@0x141301710, uimeratmarketdialog.cpp:4030-4040; the movie's (productOID, itemID, x, y)): the key, then
    /// the item id as text (FUN_1422b8d30: a non-string argument reads ""); a UGCMapPackage item opens the interior preview where
    /// it last was (the movie's x and y are not read).
    /// </summary>
    void OnClickPreview(object[] args)
    {
        string id = args.Length > 1 && args[1] is string s ? s : "";
        int itemId = uint.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint u) ? (int)u : 0;
        if (Host?.Model?.Tables.Items.Get(itemId) is not { FunctionName: "UGCMapPackage" }) return;
        OpenInteriorPreview?.Invoke(itemId);
    }
}
