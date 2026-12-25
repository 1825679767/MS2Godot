using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The C++ side of the black market, UIBlackMarketDialog (client/ms2/uiblackmarketdialog.cpp; UI id 0x4e97) and its item
/// pages (uiblackmarketpage.cpp), for the movie uiblackmarketdialog. Pages in the ctor's order: 0 the item search
/// (BlackMarketPageItemSearch), 1 the item register (BlackMarketPageItemRegister), 2..4 the meso pages
/// (uiblackmarketpagemeso.cpp: 2 and 4 BlackMarketPageMesoSearch, 4 the one-unit page of feature 0xf4, 3
/// BlackMarketPageMesoRegister) whose sends go through <see cref="MesoMarketBook"/>.
/// Every item send goes through <see cref="BlackMarketBook"/>; nothing local changes before the server answers.
/// Mode 6 has nothing to port: CBlackMarketMan keeps its flag and two times, which nothing reads, and its send
/// (SendBlackMarketMode6) has no caller (blackmarketman.cpp:117-126, :163).
/// </summary>
public sealed partial class BlackMarketDialogController : UiController, IBlackMarketDialog
{
    public override string Movie => "uiblackmarketdialog";
    protected override bool TweenEnabled => true;   // UIBlackMarketDialog ctor: SetTweenEnabled(1) (uiblackmarketdialog.cpp:103)
    protected override string EntityMethod => "onProcessKey";
    /// <summary>The own pc's move and skill keys (UIObject::vfunc_47, FUN_141901420, uiblackmarketdialog.cpp:148 and :218): OnLoadInit takes them with the
    /// dialog's UI id as the layer, the close (vfunc_67) and the unload give them back.</summary>
    readonly KeyLayerHold keys = new(KeyLayerHold.MoveAndSkill, 0x4e97);
    protected override KeyLayerHold KeyHold => keys;

    public bool KeysHeld => keys.Held;

    /// <summary>GetTypeName.</summary>
    public override string TypeName => "BlackMarketDialog";
    /// <summary>The UI id (eUI_4e97).</summary>
    public const int UiId = 0x4e97;
    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs.</summary>
    public override int ListedType => UiId;
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uiblackmarketdialog.cpp:104)

    public BlackMarketBook Book { get; }
    /// <summary>The black market tab and option tables (vfunc_65's table Load).</summary>
    public BlackMarketTable Table = BlackMarketTable.Empty;
    /// <summary>CItemDataTable::GetBlackMarketSearchable: the item search's name candidates.</summary>
    public BlackMarketSearchable Searchable = BlackMarketSearchable.Empty;

    // ---- hooks ------------------------------------------------------------------------------------------------------

    /// <summary>The local player's account id (the seller test of OnClickBuy and the rows' myItem).</summary>
    public Func<long> OwnAccountId = () => 0;
    /// <summary>GetServerTime, unix seconds.</summary>
    public Func<long> ServerTime = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>timeGetTime for the search page's tick (m_tick).</summary>
    public Func<long> Milliseconds = () => Environment.TickCount64;
    /// <summary>CFeatureManager::GetLevelCap (the search page's initData maxLevel).</summary>
    public Func<int> LevelCap = () => 99;
    /// <summary>CFeatureManager::IsEnabled(feature id).</summary>
    public Func<int, bool> FeatureEnabled = _ => false;
    /// <summary>The preview HUD test of OnClickBuy and OnRightClick (FUN_14199a750).</summary>
    public Func<bool> PreviewHudOn = () => false;
    /// <summary>ItemPreviewMgr::OpenPreview(item, 0): OnRightClick's preview window of an item.</summary>
    public Action<Item> OpenPreview = _ => { };
    /// <summary>Content shutdown of kind 7 (vfunc_73).</summary>
    public Func<bool> ContentShutdown = () => false;
    /// <summary>The local player is dead (vfunc_72 / vfunc_73).</summary>
    public Func<bool> IsDead = () => false;
    /// <summary>FUN_141275260(text, 1, 1): a system notice (also to the chat log).</summary>
    public Action<string> Notice = _ => { };
    /// <summary>CBlockManager's notice of a blocked action (the block notice of the action id).</summary>
    public Action<int> BlockNotice = _ => { };
    /// <summary>FUN_14151f150: show a message box.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>ShowMessageBox(text, 0, 0, ""): a plain box.</summary>
    public Action<string> ShowText = t => MessageBoxQueue.ShowMessageBox(t, 0, null, "");
    /// <summary>ShowTermsMessageBoxWithCallback(bit, title, text, callback).</summary>
    public Func<int, string, string, Func<int, MessageBoxData, bool>, MessageBoxData> ShowTerms =
        (bit, title, text, cb) => MessageBoxQueue.ShowTermsWithCallback(bit, title, text, cb);
    /// <summary>FUN_140d74e50(bit): the terms bit agreed.</summary>
    public Action<int> AgreeTerms = MessageBoxQueue.Agree;
    /// <summary>The item message (CItemMessage: an item with a text, as the item get notice).</summary>
    public Action<Item, string> ItemMessage = (_, _) => { };
    /// <summary>PlaySound2D of a UI sound key.</summary>
    public Action<string> Sound = _ => { };
    /// <summary>SendNpcTalkMode0 (vfunc_67).</summary>
    public Action SendNpcTalkEnd = () => { };
    /// <summary>FindBinding(slot)->GetInvenSlot()->GetItemUid(): the item uid of a bag slot binding, 0 for none.</summary>
    public Func<string, long> SlotItemUid = _ => 0;
    /// <summary>InvenSlot::CanRegisterToBlackMarket (<see cref="InventoryController.CanRegisterToBlackMarket"/>); the default keeps every slot out.</summary>
    public Func<Item, bool> CanRegister = _ => false;
    /// <summary>The same test without its notices, for an item that lies on the counter already.</summary>
    public Func<Item, bool> StaysRegistrable = _ => true;
    /// <summary>JobOffered (FUN_140222be0's filter) of a job code.</summary>
    public Func<int, bool> JobOffered = code => code switch { 1 or 90 or 100 or 110 => false, _ => true };
    /// <summary>String table 0x4d: a job's name.</summary>
    public Func<int, string> JobName = _ => "";
    /// <summary>CStringTable::GetRankName.</summary>
    public Func<int, string> RankName = _ => "";
    /// <summary>Client::Constants BlackMarketSellEndDay.</summary>
    public Func<int> SellEndDay = () => 7;
    /// <summary>A unix time as the client shows it (the period text of the own rows): CMsTime, the server's zone, not the
    /// PC's (uiblackmarketpage.cpp:1720-1722 CMsTime tEnd(m_nExpire); mesomarketproductcli.cpp:93 -> util.cpp:1099-1108).</summary>
    public Func<long, DateTime> LocalTime = Ms2.Net.MsTime.LocalTm;
    /// <summary>The local player's character and worn equipment for tooltip comparison (FUN_141349210, unit_141347b10.cpp:395-413).</summary>
    public Func<PcInfo> Wearer;
    /// <summary>CUIService::FUN_141adcb40: Shift held compares the left-hand slot for dual-wield weapons (unit_141347b10.cpp:402).</summary>
    public Func<bool> ShiftHeld = () => false;

    // ---- the dialog -------------------------------------------------------------------------------------------------

    readonly SearchPage search;
    readonly RegisterPage register;
    readonly MesoSearchPage mesoSearch, mesoSingle;
    readonly MesoRegisterPage mesoRegister;
    /// <summary>m_curPage: the page index, -1 for none.</summary>
    int curPage = -1;

    public BlackMarketDialogController(BlackMarketBook book)
    {
        Unloaded += keys.Give;
        Book = book;
        search = new SearchPage(this);
        register = new RegisterPage(this);
        mesoSearch = new MesoSearchPage(this, "m_mesoSearchPage");
        mesoRegister = new MesoRegisterPage(this);
        mesoSingle = new MesoSearchPage(this, "m_mesoSearchPageSingleRange");
    }

    string Common(int id) => Book.Common(id);
    string CommonKey(string k) => Book.CommonKey(k);
    /// <summary>GFxManager::Localize of a "$s_" key (the Flash table).</summary>
    internal string Localize(string key) => Host?.Player?.Translate?.Invoke(key) ?? key;
    static string Grp(long n) => Thousands(n);
    AsObject Root => Host?.Entity;

    /// <summary>The page shown: 0 the search, 1 the register, 2 the meso search, 3 the meso register, 4 the one-unit meso
    /// search, -1 none.</summary>
    public int CurrentPage => curPage;

    /// <summary>vfunc_73 (@0x1418cf770), can open: content shutdown 7 → notice 0x2f7; dead → the dead notice; else true.</summary>
    public bool CanOpen()
    {
        if (ContentShutdown()) { Notice(Common(0x2f7)); return false; }
        if (IsDead()) { Notice(CommonKey("s_blackmarket_error_not_useable_by_dead")); return false; }
        return true;
    }

    /// <summary>CMesoMarketMan, the meso pages' book; null when there is none (offline, tests).</summary>
    public MesoMarketBook MesoBook { get; init; }

    /// <summary>vfunc_65 (@0x1418cf620) after the base open succeeds: SendBlackMarketMode1, then SendMesoMarket.</summary>
    public void Opened()
    {
        if (AnswerAwaited) Probe();      // from before the market closed, or showed in another form
        Book.SendOwnList();
        MesoBook?.SendLoad();
    }

    /// <summary>vfunc_72: dead while open → the dead notice and close.</summary>
    public void CheckDead()
    {
        if (IsClosed || CloseAsked || !IsDead()) return;   // once: the close plays its tween
        Notice(CommonKey("s_blackmarket_error_not_useable_by_dead"));
        Close();
    }

    /// <summary>OnLoadComplete (uiblackmarketdialog.cpp:222): the base, the meso tab hidden without feature 0x15, with
    /// feature 0xf4 the root's SetIsSingleRangeMesoMarketProductUnit(one unit) and m_mesoMarketDetailButton's click
    /// (OnDetailButtonClick), each page's SetRoot + OnInit in page order, then the root's initData.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        keys.Take();
        if (Native != null) { StartNative(); return; }
        if (!FeatureEnabled(0x15)) Host.SetChildVisible("m_radioMeso", false);
        if (FeatureEnabled(0xf4))
        {
            Host.Invoke("SetIsSingleRangeMesoMarketProductUnit", Units.Count == 1);
            detailButton = Host.Child("m_mesoMarketDetailButton");
            detailHandler = Listen(detailButton, "buttonClick", "meso market detail", OnDetailButtonClick);
        }
        search.OnInit();
        register.OnInit();
        mesoSearch.OnInit();
        mesoRegister.OnInit();
        mesoSingle.OnInit();
        Host.Invoke("initData");
        GoOnWaiting();
    }

    object detailButton;
    Func<object[], object> detailHandler;

    /// <summary>The detail page's url opener (FUN_1418fe1c0, the external browser).</summary>
    public Action<string> OpenUrl = _ => { };
    /// <summary>DAT_143ab2943, the account's state byte (7 = the state that may buy with feature 0x111).</summary>
    public Func<int> AccountState = () => 7;
    /// <summary>GetLanguage (@0x1406516a0, localepath.cpp:388): active client language id for GetDigitGroupSize (localepath.cpp:406).</summary>
    public Func<int> Language;

    /// <summary>OnDetailButtonClick (@0x1418d1430): only on the one-unit meso search or the meso register page; the
    /// MesoMarketTokenDetailUrl opened in the browser, nothing when it is empty.</summary>
    void OnDetailButtonClick()
    {
        if (curPage != 4 && curPage != 3) return;
        string url = Tables?.MesoMarketTokenDetailUrl ?? "";
        if (url.Length == 0) return;
        OpenUrl(url);
    }

    /// <summary>The status listeners of the meso pages: the register page's vfunc_oa0_11 (mesos), the search page's
    /// vfunc_oa0_14 (merats); the token page's vfunc_7 (NotifyChangedTokenMoney type 13).</summary>
    public override void OnStatus(StatusEvent e)
    {
        if (Down) return;
        switch (e)
        {
            case StatusEvent.Meso: mesoRegister.UpdateCurrentMeso(); break;
            case StatusEvent.Merat: mesoSearch.UpdateMerat(); break;
            case StatusEvent.TokenMoney: mesoSingle.UpdateMyToken(); break;
        }
    }

    /// <summary>vfunc_67 (@0x1418cf680): the base close, no page, each page's vfunc_2, SendNpcTalkMode0.</summary>
    public override void Close()
    {
        keys.Give();
        base.Close();
        curPage = -1;
        DropQuestion();
        if (Native == null) DropWait();
        search.Shutdown();
        register.Shutdown();
        mesoSearch.Shutdown();
        mesoRegister.Shutdown();
        mesoSingle.Shutdown();
        Unlisten(detailButton, "buttonClick", detailHandler);
        detailButton = null;
        detailHandler = null;
        SendNpcTalkEnd();
    }

    /// <summary>vfunc_28: "onChangeTab" → FUN_1418d0c20(index); every other call goes to the current page's vfunc_4.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("onChangeTab", StringComparison.OrdinalIgnoreCase))
        {
            ChangeTab(Rt.ToInt32(Arg(args, 0)));
            return true;
        }
        // The client's FUN_1412761e0(root, 0) takes the mouse from the whole dialog until the answer, so no click reaches
        // these callbacks while locked. Our runtime's hit test still lets clicks reach the children of a root with
        // mouseChildren and mouseEnabled both off (logged in the AS3 runtime gaps), so the locked clicks are dropped here.
        if (Locked && IsLockedClick(name)) return true;
        return curPage switch
        {
            0 => search.OnCallback(name, args),
            1 => register.OnCallback(name, args),
            2 => mesoSearch.OnCallback(name, args),
            3 => mesoRegister.OnCallback(name, args),
            4 => mesoSingle.OnCallback(name, args),
            _ => false,
        };
    }

    static bool IsLockedClick(string name) =>
        name.Equals("OnClickBuy", StringComparison.OrdinalIgnoreCase)
        || name.Equals("OnClickCancelSell", StringComparison.OrdinalIgnoreCase)
        || name.Equals("OnClickRegister", StringComparison.OrdinalIgnoreCase);

    /// <summary>FUN_1418d0c20 (@0x1418d0c20): 0 &lt;= index &lt; 5 → that page current and its vfunc_3; with feature 0xf4
    /// a meso page shows m_mesoMarketDetailButton.</summary>
    void ChangeTab(int index)
    {
        if (index < 0 || index >= 5) return;
        curPage = index;
        switch (index)
        {
            case 0: search.Show(); break;
            case 1: register.Show(); break;
            case 2: mesoSearch.Show(); break;
            case 3: mesoRegister.Show(); break;
            case 4: mesoSingle.Show(); break;
        }
        if (index >= 2 && FeatureEnabled(0xf4) && Native == null) Host.SetChildVisible("m_mesoMarketDetailButton", true);
    }

    /// <summary>FUN_140d2cfc0: an item's link into the chat input (<see cref="MessengerBrowser.LinkItem(Item)"/>).</summary>
    public Action<Item> LinkItem;
    /// <summary>FUN_140d2cf00: a listing's item link by its number into the chat log's input
    /// (<see cref="MessengerBrowser.LinkItemRef"/>).</summary>
    public Action<long, Item> LinkItemRef;

    /// <summary>
    /// vfunc_45 (@0x1418d0270, uiblackmarketdialog.cpp:295): nothing without a current page.
    /// "getRegisterItemTooltip" (:301) builds an item tooltip (flags 0x80) with SetEnablePreview for the bag item of that uid;
    /// "getEquipmentItemTooltip" (:313) builds the listed product's compare tooltip via FUN_1413490b0 (@0x1413490b0,
    /// unit_141347b10.cpp:379-457, flags 0x400, right-click buy caption 0x758 on the search page) with SetEnablePreviewBoth;
    /// "OnSlotShiftClick" (:352), a row's Shift+click: "ItemGUID" (the register page's slot) links the bag item of that uid
    /// (FindItemByUid), "MarketSN" (a listed row) links the current page's product of that number (vfunc_6: the search page's
    /// FindSearchProduct, the register page's FindOwnProduct, none on the meso pages) by its number. "OnRightClick" (:326)
    /// is <see cref="RightClick"/>.
    /// </summary>
    public override IDictionary<string, object> GetUserData(string name, object[] args)
    {
        if (curPage < 0) return null;
        if (name.Equals("getRegisterItemTooltip", StringComparison.OrdinalIgnoreCase))
            return RegisterItemTooltip(ParseInt64(Str(args, 0)));
        if (name.Equals("getEquipmentItemTooltip", StringComparison.OrdinalIgnoreCase))
            return EquipmentItemTooltip(ParseInt64(Str(args, 0)));
        if (name.Equals("OnSlotShiftClick", StringComparison.OrdinalIgnoreCase))
        {
            string kind = Str(args, 0);
            if (kind == "ItemGUID")
            {
                if (Book.FindItem(ParseInt64(Str(args, 1))) is { } item) LinkItem?.Invoke(item);
            }
            else if (kind == "MarketSN")
            {
                long sn = ParseInt64(Str(args, 1));
                if (PageProduct(sn) is { } e) LinkItemRef?.Invoke(sn, e.Item);
            }
        }
        else if (name.Equals("OnRightClick", StringComparison.OrdinalIgnoreCase)) RightClick(Str(args, 0), Str(args, 1));
        return null;
    }

    ItemTooltip NewTooltip(int flags, PcInfo record, WornEquipment equipment) => new(Model, flags)
    {
        Owner = record != null ? (record.CharacterId, record.Name) : null,
        Localize = Localize,
        OwnerWearsUid = uid => equipment?.Wears(uid) == true,
        OwnerEquipment = equipment,
        OwnerGender = record?.Gender ?? 2,
        ShiftHeld = ShiftHeld,
    };

    /// <summary>UIBlackMarketDialog::vfunc_45 "getRegisterItemTooltip" (@0x1418d0270, uiblackmarketdialog.cpp:301-312).</summary>
    IDictionary<string, object> RegisterItemTooltip(long uid)
    {
        if (Model == null || Book.FindItem(uid) is not { } item) return null;
        var record = Wearer?.Invoke();
        var equipment = WornEquipment.Of(record, Model.Tables.Items, Model.Tables.ItemModels);
        var tip = NewTooltip(0x80, record, equipment);
        if (!tip.Fill(item)) return null;
        tip.SetEnablePreview(item);
        return tip.Data;
    }

    /// <summary>
    /// UIBlackMarketDialog::vfunc_45 "getEquipmentItemTooltip" (@0x1418d0270, uiblackmarketdialog.cpp:313-325) and
    /// FUN_1413490b0 / FUN_141349210 (@0x1413490b0 / @0x141349210, unit_141347b10.cpp:379-457): side-by-side compare
    /// tooltip against worn gear (or exchange result for ItemExchangeScroll), flags 0x400, right-click buy caption
    /// (common 0x758) on the search page only, and SetEnablePreviewBoth(null, item).
    /// </summary>
    IDictionary<string, object> EquipmentItemTooltip(long sn)
    {
        if (Model == null || PageProduct(sn)?.Item is not { } item || item.Data == null) return null;
        bool onSearch = curPage == 0;
        var record = Wearer?.Invoke();
        var equipment = WornEquipment.Of(record, Model.Tables.Items, Model.Tables.ItemModels);
        if (item.Data.IsGms2SkillBook)
        {
            var book = NewTooltip(0x400, record, equipment);
            book.FillSkillBook(item, onSearch ? Common(0x758) ?? "" : null);
            book.SetEnablePreviewBoth(null, item);
            return book.Data;
        }
        if (string.Equals(item.Data.FunctionName, "ItemExchangeScroll", StringComparison.Ordinal))
        {
            var info = Model.Tables.ExchangeScroll(item.ItemId);
            if (info == null) return null;
            var result = Item.Create(Model.Tables.Items, info.Exchange.Id, info.Exchange.Rank);
            if (result == null) return null;
            var scrollTip = NewTooltip(0x400, record, equipment);
            if (!scrollTip.FillCompare(result, item, 0x800, 0x80)) return null;
            scrollTip.SetEnableUseDbClickBoth("", "");
            scrollTip.SetItemEquipBoth(Model.Tables.Common("s_word_compose_result") ?? "", "");
            if (onSearch) scrollTip.SetEnablePutonBoth("", Common(0x758));
            scrollTip.SetEnablePreviewBoth(null, item);
            return scrollTip.Data;
        }
        var worn = equipment?.ForCompare(item, Model.Tables.ItemModels, ShiftHeld());
        var tip = NewTooltip(0x400, record, equipment);
        if (!tip.FillCompare(worn, item, 0x400, 0x400)) return null;
        if (onSearch) tip.SetEnablePutonBoth("", Common(0x758));
        tip.SetEnablePreviewBoth(null, item);
        return tip.Data;
    }

    /// <summary>The current page's vfunc_6: its product of the number, or null.</summary>
    BlackMarketEntry PageProduct(long sn) => curPage switch
    {
        0 => Book.FindSearchProduct(sn),
        1 => Book.FindOwnProduct(sn),
        _ => null,
    };

    /// <summary>vfunc_15: the current page's vfunc_5 each frame, after vfunc_72's death check.</summary>
    public void Process()
    {
        CheckDead();
        if (Root == null || IsClosed) return;
        WatchAnswer();
        if (bagMoved && Native != null && !AnswerAwaited) { bagMoved = false; register.CheckLaidOut(); }
        if (curPage == 0) search.Tick();
        else if (curPage == 1) register.Tick();
    }

    /// <summary>vfunc_74 (@0x1418cfa40, uiblackmarketdialog.cpp:203): a typed character (WM_CHAR 0x102, an IME composition 0x10f)
    /// on the item search page rebuilds its name candidates (<c>UpdateNameCandidates</c>). The client adds the key to a copy of
    /// the input's text (FUN_1418fccc0); here the input has taken the key and its text is read on the next frame.</summary>
    public void UpdateNameCandidates()
    {
        if (Root == null || IsClosed) return;
        if (curPage == 0) search.UpdateNameCandidates();
    }

    /// <summary>vfunc_13: Enter → onProcessKey("onEnterKey"), Tab → onProcessKey("onTabKey").</summary>
    public void Key(bool enter)
    {
        if (Native != null) { Native.Key(enter); return; }
        Host.Invoke("onProcessKey", (object)(enter ? "onEnterKey" : "onTabKey"));
    }

    /// <summary>Up and down in the open list of names; the movie takes these keys itself.</summary>
    public bool StepName(int by) => Native?.StepName(by) == true;

    /// <summary>UIBlackMarketDialog::IsRegisterPageSelected (@0x1418d0be0): the current page is the item register page.</summary>
    public bool IsRegisterPageSelected => curPage == 1;

    /// <summary>
    /// UIBlackMarketDialog::FUN_1418d0fc0 (@0x1418d0fc0, uiblackmarketdialog.cpp:434), the bag's right click (InvenSlot::vfunc_14
    /// case 11): nothing while the dialog is down or without its movie, or off the register page; else BlackMarketPageItemRegister::
    /// FUN_140f13420 (@0x140f13420, uiblackmarketpage.cpp:1437) gives the movie's setRegisterItem the bag slot and the register
    /// slot's data (FUN_140f14650), then SelectItem (the reference price request). <paramref name="slot"/> is the bag slot's data.
    /// </summary>
    public void RegisterFromBag(Item item, object slot)
    {
        if (Down || Host.Entity == null || curPage != 1 || item == null) return;
        if (Native != null) { register.LayOut(item); return; }
        if (slot == null) return;
        register.SetRegisterItem(slot, item);
    }

    /// <summary>vfunc_45 "OnRightClick" (uiblackmarketdialog.cpp:326-349): with the preview HUD on, the preview window
    /// (OpenPreview(item, 0)) of the bag item of that uid ("ItemGUID", the register page's slot) or of the current page's
    /// product of that number ("MarketSN", vfunc_6 as the Shift+click); an id that finds nothing opens nothing. With the HUD
    /// off the movie's clearRegisterPageSlot.</summary>
    public void RightClick(string kind = null, string id = null)
    {
        if (!PreviewHudOn()) { if (Native == null) Host.Invoke("clearRegisterPageSlot"); return; }
        if (PreviewItem(kind, id) is { } item) OpenPreview(item);
    }

    Item PreviewItem(string kind, string id) => kind == "ItemGUID" ? Book.FindItem(ParseInt64(id))
        : kind == "MarketSN" ? PageProduct(ParseInt64(id))?.Item
        : null;

    /// <summary>The preview by a line of the pad's list, which has no key to hold.</summary>
    internal void Preview(string kind, long id)
    {
        if (!Down && PreviewItem(kind, id.ToString(System.Globalization.CultureInfo.InvariantCulture)) is { } item) OpenPreview(item);
    }

    /// <summary>The register slot's item name field as the movie shows it (empty without a movie or an item); for scripted runs.</summary>
    public string RegisterSlotText()
    {
        if (Native != null) return register.LaidOut?.Name ?? "";
        if (Down || Host.Entity == null || Host.Child("m_registerPage") is not { } page || Host.Invoke(page, "getName") is not { } name) return "";
        return Convert.ToString(Host.Get(name, "htmlText"), System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }

    // ---- IBlackMarketDialog (the manager's calls) ------------------------------------------------------------------

    bool Down => Host == null || IsClosed;   // vfunc_55

    public void BuildOwnerItemList(IReadOnlyList<BlackMarketEntry> own)
    {
        if (!Down) register.BuildOwnerItemList(own);
        OwnListCame();
    }
    public void OwnAdded(BlackMarketEntry entry) { if (!Down) register.OwnAdded(entry); }
    public void OwnRemoved(BlackMarketEntry entry, int reason) { if (!Down) register.OwnRemoved(entry, reason); }
    public void BuildItemList(int first, int end, int tail) { if (!Down) search.BuildItemList(first, end, tail); }

    /// <summary>FUN_1418d1080: a new item of the product's id and rarity with the count bought, ItemMessage 0x945, and the
    /// search page's UpdateItem(entry, GetState(false)).</summary>
    public void Bought(BlackMarketEntry entry, int count)
    {
        if (Down || entry?.Item == null) return;
        var item = Item.Create(Book.ItemData, entry.Item.ItemId, entry.Item.Rarity);
        if (item != null) { item.Count = (uint)count; ItemMessage(item, Common(0x945)); }
        search.UpdateItem(entry, entry.GetState(false, ServerTime()));
    }

    public void ReferencePrice(int itemId, int rarity, long price) { if (!Down && (curPage == 1 || Native != null)) register.ReferencePrice(itemId, rarity, price); }
    public void SearchNotice(int type, int result, long value) { if (!Down) search.SearchNotice(type, result, value); }

    /// <summary>vfunc_79: the register page's OnReplyReceived, then the search page's.</summary>
    public void ReplyReceived(int action)
    {
        register.OnReplyReceived(action);       // a market that closed meanwhile has its answer all the same
        search.OnReplyReceived(action);
    }

    // ---- shared helpers ---------------------------------------------------------------------------------------------

    static object Arg(object[] a, int i) => a != null && i < a.Length ? a[i] : null;
    static string Str(object[] a, int i) => Arg(a, i) is { } v && !Rt.IsNullish(v) ? Rt.ToString(v) : "";

    /// <summary>FUN_1412761e0(root, b): the root's mouseEnabled and mouseChildren.</summary>
    void Lock(bool enable)
    {
        if (Root == null) return;
        WaitFor(enable ? Waits.No : Waits.Items);
        if (Native == null) LockRoot(enable);
    }

    void LockRoot(bool enable)
    {
        Host.Set(Root, "mouseChildren", enable);
        Host.Set(Root, "mouseEnabled", enable);
    }

    /// <summary>Whether the root is locked (FUN_1412761e0(root, 0)).</summary>
    public bool Locked => Native != null ? waiting != Waits.No : Root != null && !Rt.ToBoolean(Host.Get(Root, "mouseChildren"));

    /// <summary>The item's name in its rarity colour (SetName with colour).</summary>
    string ColoredName(Item item) =>
        $"<FONT color='#{Model.Tables.Items.TextColor(item.Rarity):x}'>{Book.ItemName(item.ItemId)}</FONT>";

    /// <summary>_wcstoui64 / _wcstoi64 of a movie string: blanks, a sign, the digits; 0 without digits.</summary>
    public static long ParseInt64(string s)
    {
        s ??= "";
        int i = 0; bool neg = false; long v = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) neg = s[i++] == '-';
        for (; i < s.Length && s[i] >= '0' && s[i] <= '9'; i++)
            v = v > (long.MaxValue - 9) / 10 ? long.MaxValue : v * 10 + (s[i] - '0');
        return neg ? -v : v;
    }

    /// <summary>StateName: 1 wait, 2 sale, 3 expired, 4 soldout, 5 hide.</summary>
    public static string StateName(int st) => st switch
    {
        1 => "wait", 2 => "sale", 3 => "expired", 4 => "soldout", 5 => "hide", _ => "",
    };

    /// <summary>FUN_140f156d0: "level" up 0xb / down 0xc, "price" up 0x15 / down 0x16, else 0.</summary>
    public static byte SortCode(string sort, bool up) => sort switch
    {
        "level" => (byte)(up ? 0xb : 0xc),
        "price" => (byte)(up ? 0x15 : 0x16),
        _ => 0,
    };

    /// <summary>FUN_1402227e0: the job group mask of a job code (200 or <paramref name="all"/>: every job).</summary>
    public static int JobMask(int job, bool all)
    {
        if (all || job == 200) return 0xfff;
        return job switch
        {
            1 => 1, 10 => 2, 20 => 4, 30 => 8, 40 => 0x10, 50 => 0x20, 60 => 0x40, 70 => 0x80,
            80 => 0x100, 90 => 0x200, 100 => 0x400, 110 => 0x800, _ => 0,
        };
    }

    /// <summary>The minor category of a category (FUN_1401bd010): 30000 → 99999, a major (n00) → n99, else itself.</summary>
    public static int MinorCategory(int cat) => cat == 30000 ? 99999 : cat % 100 == 0 ? cat + 99 : cat;

    /// <summary>The stat key (%01d%01d%03d of group, percent, index) as the condition's stat min.</summary>
    public static int OptionKey(int group, bool percent, int idx) =>
        int.Parse(group.ToString("D1", CultureInfo.InvariantCulture) + (percent ? "1" : "0")
            + idx.ToString("D3", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>A percent stat's search value: (int)(100 × value + 1e-6) rounded to tens (a rest of 5 up), then 5 below it
    /// (or 5 above when that rounding went up past the value); not below 0.</summary>
    public static int OptionPercentValue(double value)
    {
        int s = (int)(100 * (double)(float)value + 1e-06);
        int rem = s % 10, round = s - rem, step;
        if (s != round)
        {
            round = rem >= 5 ? round + 10 : round;
            step = s < round ? -5 : 5;
        }
        else step = -5;
        return Math.Max(0, round + step);
    }

    /// <summary>The job codes of FUN_140222be0.</summary>
    static readonly int[] JobCodes = { 1, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 };

    /// <summary>
    /// FUN_140f14ce0: a product row. No entry or item → null; the slot data, the listing id, the coloured name, the level
    /// limit, the price of what remains, the unit price when the item stacks (0x91b), the state; own rows (<paramref
    /// name="manage"/>) also the listing time and, on sale, the end of the period (0x91d); others <see cref="MarketGoods.Mine"/>
    /// when the seller is the player.
    /// </summary>
    MarketGoods GoodsOf(BlackMarketEntry e, bool manage)
    {
        if (e?.Item == null) return null;
        var g = new MarketGoods { Id = e.Id, Own = manage };
        if (!Model.HasLocalPlayer) return g;
        var item = e.Item;
        ItemSlot.Build(g.Slot, item, true, 0x4415, Model, Model.ItemSlotSources);
        g.Name = ColoredName(item);
        g.Level = item.Data.LevelLimit;
        (g.Count, g.Each) = (e.Remain, e.Product.UnitPrice);
        g.Price = Grp(e.Product.PriceFor(e.Remain));
        if (item.Data.SlotMax > 1) g.UnitPrice = ClientFormat.Format(Common(0x91b), Grp(e.Product.UnitPrice));
        // of what others sell, a listing with nothing left is as good as one that was just bought up
        g.State = !manage && e.Remain <= 0 ? 4 : e.GetState(manage, ServerTime());
        if (manage)
        {
            g.ListedTime = e.Product.ListedTime;
            if (g.State == 2)
            {
                var t = LocalTime(e.Product.ExpireTime);
                g.Period = ClientFormat.Format(Common(0x91d), t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second);
            }
        }
        else g.Mine = e.Product.SellerAccountId == OwnAccountId();
        return g;
    }

    /// <summary>The row as the movie's object; false for no entry or item.</summary>
    bool Row(Dictionary<string, object> obj, BlackMarketEntry e, bool manage)
    {
        if (GoodsOf(e, manage) is not { } g) return false;
        if (!Model.HasLocalPlayer) return true;
        obj["slotData"] = g.Slot.ToDictionary(p => p.Name, p => p.Value);
        obj["marketSN"] = ((ulong)g.Id).ToString(CultureInfo.InvariantCulture);
        obj["name"] = g.Name;
        obj["level"] = g.Level;
        obj["price"] = g.Price;
        if (g.UnitPrice.Length > 0) obj["price_1"] = g.UnitPrice;
        obj["saleState"] = StateName(g.State);
        if (manage)
        {
            obj["manage"] = true;
            obj["createtime"] = g.ListedTime.ToString(CultureInfo.InvariantCulture);
            if (g.State == 2) obj["period"] = g.Period;
        }
        else if (g.Mine) obj["myItem"] = true;
        return true;
    }

    // ---- BlackMarketRequest (uiblackmarketpage.cpp:225) -------------------------------------------------------------

    sealed class Request
    {
        public int Action, Count;
        public long Key;
        public void SetProduct(int action, long key, int count) { Action = action; Key = key; Count = count; }
        public void Reset() { Action = 0; Key = 0; Count = 0; }
        /// <summary>Done(action): the pending action answered → reset, true. Without a request no answer is one to it.</summary>
        public bool Done(int action)
        {
            if (Action == 0 || Action != action) return false;
            Reset();
            return true;
        }
    }

    // ---- the meso pages (uiblackmarketpagemeso.cpp) -----------------------------------------------------------------

    /// <summary>The page's named child: the page's member, else the named object below the page (SetChildText /
    /// SetChildHtmlText find it by name).</summary>
    object PageChild(object page, string name)
    {
        if (page == null) return null;
        return Host.Child(name, page) ?? Host.FindNamed(name, page as Ms2.Avm2.Flash.AsDisplayObject);
    }

    void SetPageText(object page, string name, string text) => Host.Set(PageChild(page, name), "text", text);
    void SetPageText(object page, string name, MarketText which, string text) { if (Native != null) Native.SetText(which, text); else SetPageText(page, name, text); }
    void SetPageHtml(object page, string name, MarketText which, string text) { if (Native != null) Native.SetText(which, text); else Host.Set(PageChild(page, name), "htmlText", text); }

    /// <summary>GetNumberText (@0x1412757d0, unit_141274d10_uihelpers.cpp:447): the meso amount with its unit word in the active language's digit grouping.</summary>
    string NumberWord(long n) => NumberText.GetNumberText(n, CommonKey, Lang);
    int Lang => GameTables.NumberLanguageOf(Model?.Tables, Language);
    /// <summary>FUN_141275860: s_number_string_meso of GetNumberText(n).</summary>
    string MesoNumber(long n) => NumberText.MesoNumberText(n, CommonKey, Lang);
    /// <summary>FUN_141275900: s_number_string_meso of FUN_141275790 (FUN_140b8f7a0, the number words) of a digit text.</summary>
    string MesoNumberString(string digits) => ClientFormat.Format(CommonKey("s_number_string_meso") ?? "", NumberText.NumberString(digits, CommonKey, Lang));

    /// <summary>FUN_14028dfa0(key, args): the common string of the key formatted with the arguments.</summary>
    string KeyFormat(string key, params object[] args) => ClientFormat.Format(CommonKey(key), args);

    /// <summary>GetCurrencyIconHtml (@0x140d6e230): the currency's icon as an img tag.</summary>
    static string IconHtml(int currency)
    {
        var (icon, vspace) = Shop.ShopController.CurrencyIcon(currency, 0, false);
        return $"<img src='{icon}' vspace='{vspace}'/>";
    }

    /// <summary>FormatPercent(nValue, bLocalized=false) (localizedtexthelpers.cpp:302): a permyriad as a percent, two
    /// decimals with a fraction ("{0:.2f}" of "int.frac" parsed), else the whole number.</summary>
    public static string FormatPercent(int value)
    {
        int frac = value % 100, whole = value / 100;
        if (frac > 0)
        {
            double v = double.Parse($"{whole}.{frac}", CultureInfo.InvariantCulture);
            return v.ToString("0.00", CultureInfo.InvariantCulture);
        }
        return whole.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>FormatPercent(nValue, true) (@0x14083cf50): the same number inside the s_common_percent text.</summary>
    public string FormatPercentLocalized(int value)
    {
        int frac = value % 100, whole = value / 100;
        return KeyFormat("s_common_percent", frac > 0 ? FormatPercent(value) : whole.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>FUN_14083bab0(CMsTime(t), "/") (@0x14083bab0): the date of an MS time in the client language.</summary>
    string FeeDate(long t) =>
        HomeSaveSlotDialogController.DateText(Ms2.Net.MsTime.LocalTm(t), Language?.Invoke() ?? Model?.Tables.LanguageId ?? NumberText.DefaultLanguage, "/");

    GameTables Tables => Model?.Tables;
    IReadOnlyList<long> Units => Tables?.MesoMarketProductUnit ?? Array.Empty<long>();
    long BasePrice => Tables?.MesoMarketBasePrice ?? 10000000;
    int BuyPayType => Tables?.MesoMarketBuyPayType ?? 3;
    int ProfitCurrency => (Tables?.MesoMarketIconType ?? 0) switch { 1 => 10, 2 => 9, _ => 3 };

    /// <summary>FillCommonRow (@0x140d6db30): marketSN, sellMeso, buyMerat with the pay icon, and without feature 0xf4 the
    /// sellMesoText and buyMeratPerUnit; then FillOwnRow's (@0x140d6d940) or FillMarketRow's (@0x140d6dab0) sub text and
    /// button text (the own row's end time as s_mesoMarket_endSellTime of the local Y M D h m s, FUN_141b70f90).</summary>
    MarketMesos MesosOf(MesoMarketRow r)
    {
        var p = r.Product;
        string words = null, perUnit = null, sub = r.SubText;
        if (!FeatureEnabled(0xf4))
        {
            words = KeyFormat("s_mesoMarket_listItem_sellMesoText", NumberWord(p.Meso));
            perUnit = KeyFormat("s_mesoMarket_listItem_unitPrice", NumberWord(BasePrice), Grp(r.UnitPrice));
        }
        if (sub == null && r.EndTime is { } end)
        {
            var t = LocalTime(end);
            sub = ClientFormat.Format(CommonKey("s_mesoMarket_endSellTime"), t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second);
        }
        return new(p.Id, Grp(p.Meso), words, KeyFormat("s_mesoMarket_listItem_buyMerat", Grp(p.Price), IconHtml(BuyPayType)), perUnit, sub ?? "", r.ButtonText);
    }

    /// <summary>The row as the movie's object.</summary>
    AsObject MesoRow(MesoMarketRow r)
    {
        var m = MesosOf(r);
        var row = Host.Obj(("marketSN", ((ulong)m.Id).ToString(CultureInfo.InvariantCulture)), ("sellMeso", m.Mesos), ("buyMerat", m.Price));
        if (m.Words != null) Host.Set(row, "sellMesoText", m.Words);
        if (m.PerUnit != null) Host.Set(row, "buyMeratPerUnit", m.PerUnit);
        Host.Set(row, "subText", m.Note);
        Host.Set(row, "buttonText", m.Button);
        return row;
    }

    /// <summary>ASDataProvider of the rows.</summary>
    object MesoProvider(List<MesoMarketRow> rows)
    {
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        foreach (var r in rows) Host.Invoke(dp, "push", MesoRow(r));
        return dp;
    }

    /// <summary>The meso unit dropdown's rows {label, meso} (OnInit's lists): label = the key's text of GetNumberText(unit).</summary>
    object UnitProvider(string key)
    {
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        foreach (long u in Units) Host.Invoke(dp, "push", Host.Obj(("label", KeyFormat(key, NumberWord(u))), ("meso", u)));
        return dp;
    }

    /// <summary>FUN_140f1fe00(dropdown, "meso"): the meso of the dropdown's selected row, 0 for none.</summary>
    long SelectedUnit(object dropdown)
    {
        if (dropdown == null) return 0;
        int i = Rt.ToInt32(Host.Get(dropdown, "selectedIndex"));
        var u = Units;
        return i >= 0 && i < u.Count ? u[i] : 0;
    }

    Func<object[], object> Listen(object target, string type, string what, Action a)
    {
        if (target == null) return null;
        Func<object[], object> f = _ => { Host.RT.Guard(what, a); return null; };
        Host.Invoke(target, "addEventListener", type, f, false, 0, false);
        return f;
    }

    void Unlisten(object target, string type, Func<object[], object> f)
    {
        if (target != null && f != null) Host.Invoke(target, "removeEventListener", type, f, false);
    }

    /// <summary>The paging both meso pages share: MovePage (@0x140f1ac40 / @0x140f1dfa0) and UpdatePageControls
    /// (@0x140f1aa20 / @0x140f1dbe0): the list scrolled to page × rowCount, the buttons enabled inside the pages and m_page
    /// the page + 1.</summary>
    sealed class MesoPaging
    {
        readonly BlackMarketDialogController d;
        public object Page, List, Prev, Next;
        public int Count, Current, Last;
        public MesoPaging(BlackMarketDialogController d) => this.d = d;

        public void Move(int delta)
        {
            if (List == null) return;
            if (Count == 0) Current = 0;
            else
            {
                int rows = Math.Max(1, Rt.ToInt32(d.Host.Get(List, "rowCount")));
                Last = (Count - 1) / rows;
                Current = Math.Clamp(Current + delta, 0, Last);
            }
            Controls();
        }

        void Controls()
        {
            if (Page == null || List == null || Prev == null || Next == null) return;
            d.Host.Set(List, "scrollPosition", Current * Rt.ToInt32(d.Host.Get(List, "rowCount")));
            d.Host.Set(Prev, "enabled", 0 < Current);
            d.Host.Set(Next, "enabled", Current < Last);
            d.SetPageText(Page, "m_page", (Current + 1).ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>
    /// BlackMarketPageMesoSearch (uiblackmarketpagemeso.cpp), pages 2 ("m_mesoSearchPage") and 4
    /// ("m_mesoSearchPageSingleRange", the one-unit page of feature 0xf4).
    /// </summary>
    sealed partial class MesoSearchPage
    {
        readonly BlackMarketDialogController d;
        readonly string name;
        readonly bool single;
        readonly MesoPaging paging;
        object page, begin, end, button;
        Func<object[], object> beginHandler, endHandler, searchHandler, prevHandler, nextHandler;
        Action<MesoMarketMessage> changed;
        bool searched;                                          // m_bSearched

        public MesoSearchPage(BlackMarketDialogController d, string name)
        {
            this.d = d;
            this.name = name;
            single = name == "m_mesoSearchPageSingleRange";
            paging = new MesoPaging(d);
        }

        UiHost Host => d.Host;
        MesoMarketBook B => d.MesoBook;

        /// <summary>OnInit (@0x140f18720): the page and its list (BlackMarketPage::OnInit @0x140f0c1c0), the range dropdowns
        /// filled with every unit (s_mesoMarket_sellMesoText), begin at the first and end at the last, their
        /// listIndexChange, the search and page buttons, and the MesoMarket packet, status and token listeners.</summary>
        public void OnInit()
        {
            searched = false;
            if (d.Native != null) { if (B != null) B.Changed += changed ??= OnMesoPacket; return; }
            page = Host.Child(name);
            paging.Page = page;
            paging.List = page != null ? Host.Child("m_itemList", page) : null;
            if (page == null) return;
            begin = Host.Child("m_searchBegin", page);
            end = Host.Child("m_searchEnd", page);
            button = Host.Child("m_searchButton", page);
            paging.Prev = Host.Child("m_prevPage", page);
            prevHandler = d.Listen(paging.Prev, "buttonClick", "meso search prev", () => paging.Move(-1));
            paging.Next = Host.Child("m_nextPage", page);
            nextHandler = d.Listen(paging.Next, "buttonClick", "meso search next", () => paging.Move(1));
            if (begin != null && end != null)
            {
                Host.Set(begin, "dataProvider", d.UnitProvider("s_mesoMarket_sellMesoText"));
                Host.Set(begin, "selectedIndex", 0);
                beginHandler = d.Listen(begin, "listIndexChange", "meso search begin", () => OnRangeChanged(true));
                Host.Invoke(begin, "invalidate");
                Host.Set(end, "dataProvider", d.UnitProvider("s_mesoMarket_sellMesoText"));
                Host.Set(end, "selectedIndex", d.Units.Count - 1);
                endHandler = d.Listen(end, "listIndexChange", "meso search end", () => OnRangeChanged(false));
                Host.Invoke(end, "invalidate");
            }
            searchHandler = d.Listen(button, "buttonClick", "meso search", OnSearchButtonClick);
            if (B != null) B.Changed += changed ??= OnMesoPacket;
        }

        /// <summary>vfunc_2 (@0x140f19320): the listeners off and the controls dropped.</summary>
        public void Shutdown()
        {
            if (B != null && changed != null) B.Changed -= changed;
            if (Host != null)
            {
                d.Unlisten(begin, "listIndexChange", beginHandler);
                d.Unlisten(end, "listIndexChange", endHandler);
                d.Unlisten(button, "buttonClick", searchHandler);
                d.Unlisten(paging.Prev, "buttonClick", prevHandler);
                d.Unlisten(paging.Next, "buttonClick", nextHandler);
            }
            page = begin = end = button = null;
            paging.Page = paging.List = paging.Prev = paging.Next = null;
            beginHandler = endHandler = searchHandler = prevHandler = nextHandler = null;
        }

        /// <summary>vfunc_3 (@0x140f19550): the single range page searches its one unit at once; then RefreshPage.</summary>
        public void Show()
        {
            if (single && d.Units.Count > 0) SearchBetween(d.Units[0], d.Units[0]);
            RefreshPage();
        }

        /// <summary>
        /// vfunc_4 (@0x140f195d0) "OnClickListItem"(marketSN): nothing unless CanBuy (its message shown) and the search
        /// result has the id; the block of action 0x26 → its notice; feature 0x111 with the account state not 7 → box
        /// 0xd56; else the yes/no box s_mesoMarket_ask_buy_text(mesos, price) whose yes sends mode 8 (SendMesoMarketMode8
        /// @0x140f19ef0).
        /// </summary>
        public bool OnCallback(string method, object[] a)
        {
            if (!method.Equals("OnClickListItem", StringComparison.OrdinalIgnoreCase)) return false;
            if (B == null || a == null || a.Length == 0) return true;
            long id = ParseInt64(Str(a, 0));
            if (!B.CanBuy(id)) return true;
            if (B.FindMarketProduct(id) is not { } p) return true;
            if (B.ActionBlocked(0x26)) { d.BlockNotice(0x26); return true; }
            if (d.FeatureEnabled(0x111) && d.AccountState() != 7) { d.ShowText(d.Common(0xd56)); return true; }
            string msg = d.KeyFormat("s_mesoMarket_ask_buy_text", Grp(p.Meso), Grp(p.Price));
            // uiblackmarketpagemeso.cpp:186: ShowYesNoMessageBox (@0x140d74230, box type 1, Yes/No preset)
            d.Ask(new MessageBoxData(1)
            {
                Msg = msg,
                Callback = (result, _) => { if (result == 0 && !d.Down && !d.Locked && B.SendBuy(id)) d.WaitForMesos(); return true; },
            });
            return true;
        }

        /// <summary>OnMesoPacket (@0x140f19ae0): 7 the list; 8 the explain texts, the list and the buy count; 2 the buy count.</summary>
        void OnMesoPacket(MesoMarketMessage m)
        {
            if (page == null && d.Native == null) return;
            d.MesosAnswered(m);
            switch (m)
            {
                case MesoMarketMessage.MarketList: UpdateMarketList(); break;
                case MesoMarketMessage.BuyResult: Explain(); UpdateMarketList(); UpdateBuyCount(); break;
                case MesoMarketMessage.Counts: UpdateBuyCount(); break;
            }
        }

        /// <summary>OnRangeDropdownChanged (@0x140f19b80): the begin above the end pulls the end up; the end below the begin
        /// pulls the begin down.</summary>
        void OnRangeChanged(bool fromBegin)
        {
            if (begin == null || end == null) return;
            int b = Rt.ToInt32(Host.Get(begin, "selectedIndex")), e = Rt.ToInt32(Host.Get(end, "selectedIndex"));
            if (fromBegin) { if (b > e) Host.Set(end, "selectedIndex", b); }
            else if (e < b) Host.Set(begin, "selectedIndex", e);
        }

        /// <summary>OnSearchButtonClick (@0x140f19d00): the single page searches its unit; else the dropdowns' mesos, nothing
        /// when the begin is 0 or above the end.</summary>
        public void OnSearchButtonClick()
        {
            if (single)
            {
                if (d.Units.Count > 0) SearchBetween(d.Units[0], d.Units[0]);
                return;
            }
            if (begin == null || end == null) return;
            long b = d.SelectedUnit(begin), e = d.SelectedUnit(end);
            if (b == 0 || b > e) return;
            SearchBetween(b, e);
        }

        /// <summary>SendMesoMarketMode7 (@0x140f1ad40): the search sent, m_bSearched.</summary>
        void SearchBetween(long b, long e)
        {
            B?.SendSearch(b, e);
            searched = true;
        }

        /// <summary>RefreshPage (@0x140f19f80): the list, the merat, the token, the explain texts, the buy count; on the
        /// single page m_myToken's setIconHtmlStr of the pay icon.</summary>
        void RefreshPage()
        {
            UpdateMarketList();
            UpdateMerat();
            UpdateMyToken();
            Explain();
            UpdateBuyCount();
            if (d.Native == null && single && d.PageChild(page, "m_myToken") is { } token)
                Host.Invoke(token, "setIconHtmlStr", IconHtml(d.BuyPayType));
        }

        /// <summary>UpdateMarketList (@0x140f1a230): the rows (FillMarketRows), the root's updateNoticeSymbol(count, searched,
        /// page), page 0.</summary>
        void UpdateMarketList()
        {
            if (paging.List == null && d.Native == null) return;
            var rows = B?.MarketRows() ?? new List<MesoMarketRow>();
            if (d.Native is { } w)
            {
                if (!Current) return;
                w.SetMesos(false, d.MesosOf(rows));
                w.SetNotice(Index, rows.Count > 0 ? MarketNotice.None : searched ? MarketNotice.Empty : MarketNotice.Start);
                return;
            }
            Host.Set(paging.List, "dataProvider", d.MesoProvider(rows));
            Host.Invoke(paging.List, "invalidate");
            paging.Count = rows.Count;
            Host.Invoke("updateNoticeSymbol", (uint)rows.Count, searched, page);
            paging.Current = 0;
            paging.Move(0);
        }

        /// <summary>UpdateMerat (@0x140f1a420), only the "m_mesoSearchPage": the root's UpdateMerat("{0}  {1}" of
        /// $s_mesoMarket_myMerat and the merats).</summary>
        public void UpdateMerat()
        {
            if (page == null && d.Native == null || single) return;
            string merats = ClientFormat.Format("{0}  {1}", d.Localize("$s_mesoMarket_myMerat"), Grp(d.Model?.Player.Merats ?? 0));
            if (d.Native != null) d.Native.SetText(MarketText.Merats, merats); else Host.Invoke("UpdateMerat", (object)merats);
        }

        /// <summary>UpdateMyToken (@0x140f1a5a0), only the single page: m_myToken's html of the meso market tokens.</summary>
        public void UpdateMyToken()
        {
            if (page == null && d.Native == null || !single) return;
            long tokens = d.Model?.Player.Tokens.GetValueOrDefault(MesoTokenId) ?? 0;
            d.SetPageHtml(page, "m_myToken", MarketText.Tokens, Grp(tokens));
        }

        /// <summary>FUN_140f1a690: m_explainText s_mesoMarket_search_explain(monthly limit, page size), m_marketPrice
        /// s_mesoMarket_market_price(GetNumberText(base), market price).</summary>
        void Explain()
        {
            if (page == null && d.Native == null) return;
            var l = B?.Limits;
            if (l == null) return;
            d.SetPageHtml(page, "m_explainText", MarketText.MesoExplain, d.KeyFormat("s_mesoMarket_search_explain", l.MonthlyBuyLimit, l.PageSize));
            d.SetPageHtml(page, "m_marketPrice", MarketText.MesoAverage, d.KeyFormat("s_mesoMarket_market_price", d.NumberWord(d.BasePrice), l.MarketPrice));
        }

        /// <summary>UpdateBuyCount (@0x140f1a8f0): m_buyCount s_mesoMarket_buy_count(bought, monthly limit).</summary>
        void UpdateBuyCount()
        {
            if (page == null && d.Native == null || B == null) return;
            d.SetPageHtml(page, "m_buyCount", MarketText.MesoBought, d.KeyFormat("s_mesoMarket_buy_count", B.Bought, B.Limits.MonthlyBuyLimit));
        }
    }

    /// <summary>The meso market token's id in the token wallet (GetMesoMarketTokens, NotifyChangedTokenMoney type 13 →
    /// TokenMoney 0x10).</summary>
    const int MesoTokenId = 0x10;

    /// <summary>BlackMarketPageMesoRegister (uiblackmarketpagemeso.cpp), page 3 "m_mesoRegisterPage".</summary>
    sealed partial class MesoRegisterPage
    {
        readonly BlackMarketDialogController d;
        readonly MesoPaging paging;
        object page, dropdown, singleRange, buyMerat, afterTax, register;
        Func<object[], object> dropHandler, buyHandler, registerHandler, prevHandler, nextHandler;
        Action<MesoMarketMessage> changed;

        public MesoRegisterPage(BlackMarketDialogController d)
        {
            this.d = d;
            paging = new MesoPaging(d);
        }

        UiHost Host => d.Host;
        MesoMarketBook B => d.MesoBook;

        /// <summary>OnInit (@0x140f1afd0): the page and list, m_afterTaxMerat, the unit dropdown (rows of
        /// s_mesoMarket_sellMeso_dropdownItem, the first selected, listIndexChange → UpdateTotalPrice), m_mesoSingleRange,
        /// m_buyMerat's change, the register and page buttons, the listeners, m_unitPriceTitle
        /// s_mesoMarket_sale_per_price(GetNumberText(base)), then FUN_140f1cc00.</summary>
        public void OnInit()
        {
            if (d.Native is { } w)
            {
                if (B != null) B.Changed += changed ??= OnMesoPacket;
                w.SetText(MarketText.MesoPriceTitle, d.KeyFormat("s_mesoMarket_sale_per_price", d.NumberWord(d.BasePrice)));
                return;
            }
            page = Host.Child("m_mesoRegisterPage");
            paging.Page = page;
            paging.List = page != null ? Host.Child("m_itemList", page) : null;
            if (page == null) return;
            afterTax = Host.Child("m_afterTaxMerat", page);
            dropdown = Host.Child("m_mesoDropdown", page);
            dropHandler = d.Listen(dropdown, "listIndexChange", "meso register unit", UpdateTotalPrice);
            singleRange = Host.Child("m_mesoSingleRange", page);
            buyMerat = Host.Child("m_buyMerat", page);
            buyHandler = d.Listen(buyMerat, "change", "meso register price", OnBuyMeratChanged);
            register = Host.Child("m_register", page);
            registerHandler = d.Listen(register, "buttonClick", "meso register", OnRegisterButtonClick);
            paging.Prev = Host.Child("m_prevPage", page);
            prevHandler = d.Listen(paging.Prev, "buttonClick", "meso register prev", () => paging.Move(-1));
            paging.Next = Host.Child("m_nextPage", page);
            nextHandler = d.Listen(paging.Next, "buttonClick", "meso register next", () => paging.Move(1));
            if (dropdown != null)
            {
                Host.Set(dropdown, "dataProvider", d.UnitProvider("s_mesoMarket_sellMeso_dropdownItem"));
                Host.Set(dropdown, "selectedIndex", 0);
                Host.Invoke(dropdown, "invalidate");
            }
            if (B != null) B.Changed += changed ??= OnMesoPacket;
            d.SetPageHtml(page, "m_unitPriceTitle", MarketText.MesoPriceTitle, d.KeyFormat("s_mesoMarket_sale_per_price", d.NumberWord(d.BasePrice)));
            SingleUnitLayout();
        }

        /// <summary>vfunc_2 (@0x140f1bdc0): the listeners off and the controls dropped.</summary>
        public void Shutdown()
        {
            if (B != null && changed != null) B.Changed -= changed;
            if (Host != null)
            {
                d.Unlisten(dropdown, "listIndexChange", dropHandler);
                d.Unlisten(buyMerat, "change", buyHandler);
                d.Unlisten(register, "buttonClick", registerHandler);
                d.Unlisten(paging.Prev, "buttonClick", prevHandler);
                d.Unlisten(paging.Next, "buttonClick", nextHandler);
            }
            page = dropdown = singleRange = buyMerat = afterTax = register = null;
            paging.Page = paging.List = paging.Prev = paging.Next = null;
            dropHandler = buyHandler = registerHandler = prevHandler = nextHandler = null;
        }

        /// <summary>vfunc_3 (@0x140f1bf80): RefreshAll.</summary>
        public void Show() => RefreshAll();

        /// <summary>vfunc_4 (@0x140f1bfa0) "OnClickListItem"(marketSN): an own listing → the yes/no box
        /// s_mesoMarket_ask_stopsale (_expire for an expired one) of its mesos, whose yes sends mode 6
        /// (SendMesoMarketMode6 @0x140f1cb70).</summary>
        public bool OnCallback(string method, object[] a)
        {
            if (!method.Equals("OnClickListItem", StringComparison.OrdinalIgnoreCase)) return false;
            if (B == null || a == null || a.Length == 0) return true;
            long id = ParseInt64(Str(a, 0));
            if (B.FindOwnProduct(id) is not { } p) return true;
            string key = p.IsExpired(d.ServerTime()) ? "s_mesoMarket_ask_stopsale_expire" : "s_mesoMarket_ask_stopsale";
            // uiblackmarketpagemeso.cpp:511: ShowYesNoMessageBox (@0x140d74230, box type 1, Yes/No preset)
            d.Ask(new MessageBoxData(1)
            {
                Msg = d.KeyFormat(key, Grp(p.Meso)),
                Callback = (result, _) => { if (result == 0 && !d.Down && !d.Locked && B.SendCancel(id)) d.WaitForMesos(); return true; },
            });
            return true;
        }

        /// <summary>OnMesoPacket (@0x140f1c300): 5 the inputs reset, the list and the count; 4 and 6 the list; 2 the count.</summary>
        void OnMesoPacket(MesoMarketMessage m)
        {
            if (page == null && d.Native == null) return;
            d.MesosAnswered(m);
            switch (m)
            {
                case MesoMarketMessage.Registered: ResetInputs(); UpdateOwnList(); UpdateRegisterCount(); break;
                case MesoMarketMessage.OwnList or MesoMarketMessage.OwnRemoved: UpdateOwnList(); break;
                case MesoMarketMessage.Counts: UpdateRegisterCount(); break;
            }
        }

        /// <summary>
        /// OnRegisterButtonClick (@0x140f1c3b0): the dropdown's mesos 0 → box s_mesoMarket_error_invalidSaleMoney; the block
        /// of action 0x25 → its notice; CanRegister(mesos, the price field) failing → its message; else the terms box 7 of
        /// s_mesoMarket_register_terms_title(daily limit) and s_mesoMarket_register_terms_content(sell end day, deposit
        /// percent and max, FormatPercent(cost rate), mail expiry days, sale days, tax %, range %, daily limit, monthly
        /// limit), whose yes agrees to bit 7 and sends mode 5 (SendMesoMarketMode5 @0x140f1cac0).
        /// </summary>
        public void OnRegisterButtonClick()
        {
            if (dropdown == null && d.Native == null || B == null) return;
            long meso = Unit();
            if (meso == 0) { d.ShowText(d.CommonKey("s_mesoMarket_error_invalidSaleMoney")); return; }
            if (B.ActionBlocked(0x25)) { d.BlockNotice(0x25); return; }
            long price = BuyMeratValue();
            if (!B.CanRegister(meso, price)) return;
            var l = B.Limits;
            string title = d.KeyFormat("s_mesoMarket_register_terms_title", l.DailyRegisterLimit);
            string text = d.KeyFormat("s_mesoMarket_register_terms_content", d.SellEndDay(),
                BlackMarketBook.RegisterDepositPercent, BlackMarketBook.RegisterDepositMax, FormatPercent(d.Book.CostRatePermyriad()),
                d.Tables?.MailExpiryDays ?? 30, l.SaleDays, l.TaxPercent, l.RangePercent, l.DailyRegisterLimit, l.MonthlyBuyLimit);
            d.question = d.ShowTerms(7, title, text, (result, _) =>
            {
                if (result == 0)
                {
                    d.AgreeTerms(7);
                    if (!d.Down && !d.Locked && B.SendRegister(meso, price)) d.WaitForMesos();
                }
                return true;
            });
        }

        /// <summary>OnBuyMeratChanged (@0x140f1c930): a price above the highest is set to the highest; UpdateTotalPrice.</summary>
        public void OnBuyMeratChanged()
        {
            if (buyMerat == null && d.Native == null) return;
            long max = B?.Limits.MaxPrice ?? 0;
            if (BuyMeratValue() > max)
            {
                if (d.Native != null) d.Native.SetMesoPrice(max); else Host.Set(buyMerat, "text", max.ToString(CultureInfo.InvariantCulture));
            }
            UpdateTotalPrice();
        }

        /// <summary>FUN_140f1cc00: with feature 0xf4 and one unit the dropdown hidden and m_mesoSingleRange shown with the
        /// unit; m_noticeFee aligned to the bottom; m_totalPrice and m_saleTotalPriceTitle hidden.</summary>
        void SingleUnitLayout()
        {
            if (page == null || !d.FeatureEnabled(0xf4)) return;
            if (d.Units.Count == 1)
            {
                if (dropdown != null) Host.SetDisplayVisible(dropdown, false);
                if (singleRange != null)
                {
                    Host.SetDisplayVisible(singleRange, true);
                    Host.Set(singleRange, "text", Grp(d.Units[0]));
                }
            }
            if (d.PageChild(page, "m_noticeFee") is { } fee) Host.SetTextVerticalAlign(fee, 3);
            if (d.PageChild(page, "m_totalPrice") is { } total) Host.SetDisplayVisible(total, false);
            if (d.PageChild(page, "m_saleTotalPriceTitle") is { } title) Host.SetDisplayVisible(title, false);
        }

        /// <summary>ResetInputs (@0x140f1cf70): the first unit, the price "0".</summary>
        void ResetInputs()
        {
            if (d.Native != null) { d.Native.ClearMesoSale(); UpdateTotalPrice(); return; }
            if (dropdown != null) Host.Set(dropdown, "selectedIndex", 0);
            if (buyMerat != null) Host.Set(buyMerat, "text", "0");
        }

        /// <summary>RefreshAll (@0x140f1d020): the list, the mesos, the total, the notices, the count; the price field's pay
        /// icon and the after-tax field's icon of MesoMarketIconType (0 → 3, 1 → 10, 2 → 9).</summary>
        void RefreshAll()
        {
            UpdateOwnList();
            UpdateCurrentMeso();
            UpdateTotalPrice();
            Notices();
            UpdateRegisterCount();
            if (buyMerat != null) Host.Invoke(buyMerat, "setIconHtmlStr", IconHtml(d.BuyPayType));
            if (afterTax != null) Host.Invoke(afterTax, "setIconHtmlStr", IconHtml(d.ProfitCurrency));
        }

        /// <summary>UpdateOwnList (@0x140f1d1c0): the rows (FillOwnRows), m_listCount s_mesoMarket_register_count(rows, own
        /// limit), the root's updateNoticeSymbol(count, false, page), page 0.</summary>
        void UpdateOwnList()
        {
            if (d.Native == null && (page == null || paging.List == null)) return;
            var rows = B?.OwnRows() ?? new List<MesoMarketRow>();
            if (d.Native is { } w)
            {
                w.SetMesos(true, d.MesosOf(rows));
                w.SetText(MarketText.MesoListCount, d.KeyFormat("s_mesoMarket_register_count", (uint)rows.Count, B?.Limits.OwnLimit ?? 0));
                w.SetNotice(3, rows.Count > 0 ? MarketNotice.None : MarketNotice.Own);
                return;
            }
            Host.Set(paging.List, "dataProvider", d.MesoProvider(rows));
            Host.Invoke(paging.List, "invalidate");
            paging.Count = rows.Count;
            d.SetPageText(page, "m_listCount", d.KeyFormat("s_mesoMarket_register_count", (uint)rows.Count, B?.Limits.OwnLimit ?? 0));
            Host.Invoke("updateNoticeSymbol", (uint)rows.Count, false, page);
            paging.Current = 0;
            paging.Move(0);
        }

        /// <summary>UpdateCurrentMeso (@0x140f1d4e0): m_currentMeso the held mesos.</summary>
        public void UpdateCurrentMeso()
        {
            if (page == null && d.Native == null) return;
            d.SetPageText(page, "m_currentMeso", MarketText.HeldMesos, Grp(d.Model?.Player.Mesos ?? 0));
        }

        /// <summary>UpdateTotalPrice (@0x140f1d5b0): m_totalPrice the total; m_afterTaxMerat total - (long)((float)total ×
        /// tax rate).</summary>
        void UpdateTotalPrice()
        {
            if (page == null && d.Native == null) return;
            long total = TotalPrice();
            d.SetPageText(page, "m_totalPrice", MarketText.MesoTotal, Grp(total));
            long fee = (long)((float)total * (B?.Limits.TaxRate ?? 0f));
            if (d.Native != null) d.Native.SetText(MarketText.MesoProfit, Grp(total - fee));
            else if (afterTax != null) Host.Set(afterTax, "text", Grp(total - fee));
        }

        /// <summary>FUN_140f1d730: m_saleRangeRate s_mesoMarket_sale_range_rate(range %), m_marketPrice as the search page,
        /// m_noticeFee s_mesoMarket_register_notice(sale days, tax %, daily limit).</summary>
        void Notices()
        {
            if (page == null && d.Native == null || B == null) return;
            var l = B.Limits;
            d.SetPageHtml(page, "m_saleRangeRate", MarketText.MesoRange, d.KeyFormat("s_mesoMarket_sale_range_rate", l.RangePercent));
            d.SetPageHtml(page, "m_marketPrice", MarketText.MesoAverage, d.KeyFormat("s_mesoMarket_market_price", d.NumberWord(d.BasePrice), l.MarketPrice));
            d.SetPageHtml(page, "m_noticeFee", MarketText.MesoFee, d.KeyFormat("s_mesoMarket_register_notice", l.SaleDays, l.TaxPercent, l.DailyRegisterLimit));
        }

        /// <summary>UpdateRegisterCount (@0x140f1dab0): m_registerCount s_mesoMarket_register_count_per_day(registered, daily
        /// limit).</summary>
        void UpdateRegisterCount()
        {
            if (page == null && d.Native == null || B == null) return;
            d.SetPageHtml(page, "m_registerCount", MarketText.MesoListedToday, d.KeyFormat("s_mesoMarket_register_count_per_day", B.Registered, B.Limits.DailyRegisterLimit));
        }

        /// <summary>GetBuyMeratValue (@0x140f1de00): the price field's number (FUN_14083cf10, the separators out).</summary>
        long BuyMeratValue() => d.Native != null ? d.Native.MesoPrice : buyMerat == null ? 0 : NumberText.ParseInt64W(NumberText.NumericText(Rt.ToString(Host.Get(buyMerat, "text"))));

        /// <summary>GetTotalPrice (@0x140f1dec0): the price × (the unit's mesos / base).</summary>
        long TotalPrice() => B?.TotalPrice(Unit(), BuyMeratValue()) ?? 0;

        /// <summary>The mesos laid out to be sold.</summary>
        long Unit()
        {
            if (d.Native is not { } w) return d.SelectedUnit(dropdown);
            var units = d.Units;
            return (uint)w.MesoUnit < (uint)units.Count ? units[w.MesoUnit] : 0;
        }
    }

    // ---- the search page (BlackMarketPageItemSearch) ----------------------------------------------------------------

    sealed partial class SearchPage
    {
        readonly BlackMarketDialogController d;
        readonly Request request = new();
        /// <summary>m_tabs: the tabs shown so far by id. The second list's tabs join when their main tab is picked.</summary>
        readonly Dictionary<int, BlackMarketTable.Tab> tabs = new();
        object page, itemList, inputName;
        BlackMarketSearch cond;
        int pending, optionId = -1;
        bool sendPending, optionsBuilt, autoCompleteName;
        readonly List<BlackMarketSearchable.Entry> matches = new();
        long tick = long.MinValue / 2;

        public SearchPage(BlackMarketDialogController d) => this.d = d;
        UiHost Host => d.Host;

        /// <summary>OnInit: m_searchPage, its m_itemList and m_inputName; the page's initData (maxLevel, enableSocketSystem 0x2e).</summary>
        public void OnInit()
        {
            if (d.Native != null) return;
            page = Host.Child("m_searchPage");
            itemList = page != null ? Host.Child("m_itemList", page) : null;
            inputName = page != null ? Host.Child("m_inputName", page) : null;
            Host.Invoke(page, "initData", Host.Obj(("maxLevel", d.LevelCap()), ("enableSocketSystem", d.FeatureEnabled(0x2e))));
        }

        /// <summary>vfunc_2: everything reset, option id -1, the tabs cleared.</summary>
        public void Shutdown()
        {
            page = itemList = inputName = null;
            if (!d.AnswerAwaited) request.Reset();
            KeepFor(d.KeepsSearch);
            cond = null; pending = 0; sendPending = false; optionId = -1; optionsBuilt = false; autoCompleteName = false; namesAwaited = false;
            shownPage = 0; wantedPage = -1; ended = false; held = null;
            tabs.Clear();
        }

        /// <summary>vfunc_3: the option list once.</summary>
        public void Show()
        {
            if (optionsBuilt) return;
            optionsBuilt = true;
            BuildSearchOptionList();
            ShowKept();
        }

        /// <summary>
        /// UpdateNameCandidates (@0x140f0d630, uiblackmarketpage.cpp:542): only for a tab with autoCompleteName and while
        /// m_inputName has the focus; an empty text gives m_inputName.setCandidates an empty DataProvider, else the
        /// searchable names that hold the typed text ({label: name, id}, <see cref="BlackMarketSearchable.Match"/>).
        /// </summary>
        public void UpdateNameCandidates()
        {
            if (d.Native != null) { OfferAwaitedNames(); return; }
            namesAwaited = false;
            if (!autoCompleteName) return;
            if (inputName == null || Rt.ToNumber(Host.Get(inputName, "focused")) <= 0) return;
            string text = Rt.ToString(Host.Get(inputName, "text")) ?? "";
            var candidates = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
            if (text.Length > 0)
            {
                matches.Clear();
                namesAwaited = d.Searchable.Pending;   // before the match: names that arrive in between are asked for again
                d.Searchable.Match(text, matches);
                foreach (var m in matches) Host.Invoke(candidates, "push", Host.Obj(("label", m.Name), ("id", (uint)m.Id)));
                matches.Clear();
            }
            Host.Invoke(inputName, "setCandidates", candidates);
        }

        /// <summary>The text was typed while the names were still being collected (<see cref="BlackMarketSearchable.Pending"/>).</summary>
        bool namesAwaited;

        bool CanSearchNow => (uint)d.Milliseconds() >= tick + 1000;

        /// <summary>vfunc_5: a pending search goes out once the 1 s delay is over. Ours: the names that arrive after a text was
        /// typed are offered for it at once (the client offers them at the next key).</summary>
        public void Tick()
        {
            if (namesAwaited && !d.Searchable.Pending) UpdateNameCandidates();
            if (!sendPending || pending <= 0 || cond == null) return;
            if (!CanSearchNow) return;
            if (d.Native == null) Host.Invoke("updateNoticeSymbolFrom", (object)"loading", page);
            d.Book.SendSearch(cond);
            tick = (uint)d.Milliseconds();
            asked = d.Milliseconds();
            askedOrder = ++d.order;
            sendPending = false;
        }

        public bool OnCallback(string name, object[] a)
        {
            switch (name.ToLowerInvariant())
            {
                case "onchangecategory":
                    FillSubTabArray(Arg(a, 1), Rt.ToInt32(Arg(a, 0)));
                    return true;
                case "onchangelowcategory":
                    BuildOptionLists(Arg(a, 1), Rt.ToInt32(Arg(a, 0)));
                    return true;
                case "onchangepage":
                {
                    bool r = false;
                    if (pending == 0 && CanSearchNow)
                    {
                        int first = Rt.ToInt32(Arg(a, 0)), count = Rt.ToInt32(Arg(a, 1));
                        int pos = first < d.Book.SearchProducts.Count ? first : -1;
                        // the count is the whole list's, not the page's (FillSearchResults @0x140f0f0f0, uiblackmarketpage.cpp:796)
                        Host.Invoke("buildPage", Rows(first, first + count, pos), d.Book.SearchProducts.Count);
                        r = true;
                    }
                    Host.Set(Arg(a, 2), "result", r);
                    return true;
                }
                case "onchangelist":
                {
                    bool r = false;
                    if (pending == 0 && CanSearchNow && cond != null)
                    {
                        cond.Page = Rt.ToInt32(Arg(a, 0));
                        Ask();
                        r = true;
                    }
                    Host.Set(Arg(a, 1), "result", r);
                    return true;
                }
                case "onclicksearch":
                    Host.Set(Arg(a, 1), "result", ReadSearchCondition(Arg(a, 0)));
                    return true;
                case "onclicksortbutton":
                {
                    bool r = false;
                    if (pending == 0 && CanSearchNow && cond != null)
                    {
                        cond.Page = 1;
                        cond.Sort = SortCode(Str(a, 0), Rt.ToBoolean(Arg(a, 1)));
                        Ask();
                        r = true;
                    }
                    Host.Set(Arg(a, 2), "result", r);
                    return true;
                }
                case "onclickbuy":
                    ClickBuy(ParseInt64(Str(a, 0)), Str(a, 1));
                    return true;
            }
            return false;
        }

        /// <summary>AppendTabs (@0x140f0e7b0, uiblackmarketpage.cpp:700): each tab into the list and by its id into m_tabs,
        /// with its children when it shows them.</summary>
        void AppendTabs(List<BlackMarketTable.Tab> list, IEnumerable<BlackMarketTable.Tab> from)
        {
            foreach (var t in from)
            {
                list.Add(t);
                tabs[t.Id] = t;
                if (t.ShowIncludeLowTab) AppendTabs(list, t.Children);
            }
        }

        /// <summary>The tabs as the movie's rows {label, id, priority}.</summary>
        static List<object> TabRows(List<BlackMarketTable.Tab> list) =>
            list.ConvertAll(static t => (object)new Dictionary<string, object> { ["label"] = t.Name, ["id"] = t.Id, ["priority"] = t.Priority });

        /// <summary>BuildSearchOptionList: the categories, the jobs (all + the offered ones), level 99 and the ranks (all + 2..6).</summary>
        void BuildSearchOptionList()
        {
            var cats = new List<BlackMarketTable.Tab>();
            AppendTabs(cats, d.Table.Tabs);
            var jobs = new List<MarketChoice> { new("$s_blackmarket_dropdown_joball", MarketQuery.AllJobs) };
            foreach (int code in JobCodes)
                if (d.JobOffered(code)) jobs.Add(new(d.JobName(code), code));
            var ranks = new List<MarketChoice> { new("$s_blackmarket_dropdown_rankall", 0) };
            for (int r = 2; r <= 6; r++) ranks.Add(new(ClientFormat.Format(d.Common(0x91c), d.RankName(r)), r));
            if (d.Native != null) { d.Native.SetChoices(Choices(cats), jobs, ranks); return; }
            List<object> Rows(List<MarketChoice> list, string id) => list.ConvertAll(c => (object)new Dictionary<string, object> { ["label"] = c.Label, [id] = c.Id });
            Host.Invoke("buildSearchOptionList", new Dictionary<string, object>
            {
                ["categoryArray"] = TabRows(cats), ["jobArray"] = Rows(jobs, "code"), ["maxLevel"] = 99, ["itemRankArray"] = Rows(ranks, "rank"),
            });
        }

        BlackMarketTable.Tab FindTab(int id) => tabs.GetValueOrDefault(id);

        /// <summary>
        /// FillSubTabArray (@0x140f0efe0, uiblackmarketpage.cpp:784): ret.array = the tab's children through
        /// <see cref="AppendTabs"/>, so a search finds the picked one in m_tabs (@0x140f0f310 looks it up there and sends
        /// nothing without it). The array is always set: an empty one for a tab that shows its children itself or has none
        /// turns the second list off, without one the movie keeps the last tab's list and searches by it.
        /// </summary>
        void FillSubTabArray(object ret, int id)
        {
            Host.Set(ret, "array", TabRows(SubTabs(id)));
        }

        List<BlackMarketTable.Tab> SubTabs(int id)
        {
            var list = new List<BlackMarketTable.Tab>();
            if (FindTab(id) is { ShowIncludeLowTab: false } t) AppendTabs(list, t.Children);
            return list;
        }

        /// <summary>BuildOptionLists (@0x140f0e940, uiblackmarketpage.cpp:719): the tab's option stat lists when its option is new,
        /// then autoCompleteName and optionId; null without the tab.</summary>
        public MarketOptions OptionsOf(int id)
        {
            var t = FindTab(id);
            if (t == null) return null;
            int opt = t.OptionId;
            List<(int, uint, IReadOnlyList<MarketOption>)> lists = null;
            if (opt >= 0 && optionId != opt && d.Table.OptionStats((uint)opt) is { Length: > 0 } stats)
            {
                for (int i = 0; i < stats.Length; i++)
                {
                    if (d.Table.StatTable(stats[i]) is not { } st) continue;
                    var list = new List<MarketOption> { new("$s_blackmarket_dropdown_notselect", -1, 0, false, 0) };
                    foreach (var s in st) list.Add(new(s.Percent ? s.Name + " (%)" : s.Name, s.Id, s.Kind, s.Percent, s.Default));
                    optionId = opt;
                    (lists ??= new()).Add((i, stats[i], list));
                }
            }
            autoCompleteName = t.AutoCompleteName;
            return new(opt, t.AutoCompleteName, lists);
        }

        /// <summary>The tab's options as the movie's object, with result.</summary>
        void BuildOptionLists(object ret, int id)
        {
            if (OptionsOf(id) is not { } o) return;
            if (o.Lists != null)
                foreach (var (place, table, rows) in o.Lists)
                {
                    var list = new List<object>();
                    foreach (var s in rows)
                        list.Add(s.Index < 0 ? new Dictionary<string, object> { ["label"] = s.Label, ["idx"] = s.Index } : new Dictionary<string, object>
                        {
                            ["label"] = s.Label, ["idx"] = s.Index, ["group"] = s.Group, ["percent"] = s.Percent ? 1 : 0, ["defaultValue"] = s.Default,
                        });
                    Host.Set(ret, "option" + place, list);
                    Host.Set(ret, "option" + place + "_id", table);
                }
            Host.Set(ret, "autoCompleteName", o.NamesOffered);
            Host.Set(ret, "optionId", o.Id);
            Host.Set(ret, "result", true);
        }

        int GetInt(object o, string k) => Rt.ToInt32(Host.Get(o, k));
        int AToI(object o, string k)
        {
            var v = Host.Get(o, k);
            return Rt.IsNullish(v) ? 0 : (int)Math.Clamp(ParseInt64(Rt.ToString(v)), int.MinValue, int.MaxValue);
        }

        /// <summary>ReadSearchCondition (uiblackmarketpage.cpp:875-939): the movie's search data as the condition.</summary>
        bool ReadSearchCondition(object data)
        {
            if (pending > 0) return false;
            var nameV = Host.Get(data, "itemName");
            var sortV = Host.Get(data, "sortDataName");
            var q = new MarketQuery
            {
                Category = GetInt(data, "categoryId"), Name = Rt.IsNullish(nameV) ? "" : Rt.ToString(nameV),
                MinLevel = AToI(data, "minLevel"), MaxLevel = AToI(data, "maxLevel"),
                Job = GetInt(data, "jobCode"), Rank = GetInt(data, "rank"), Page = GetInt(data, "pageNumber"),
                Sort = SortCode(Rt.IsNullish(sortV) ? "" : Rt.ToString(sortV), Rt.ToBoolean(Host.Get(data, "isSortUp"))),
                Details = Rt.ToBoolean(Host.Get(data, "isOptionSearch")),
                EnchantMin = GetInt(data, "enchantMinLevel"), EnchantMax = GetInt(data, "enchantMaxLevel"),
                SocketMin = GetInt(data, "socketMinCount"), SocketMax = GetInt(data, "socketMaxCount"),
            };
            if (q.Details)
                for (int i = 0; i < 3; i++)
                    if (Host.Get(data, "option" + i) is { } o && !Rt.IsNullish(o))
                        q.Wishes[i] = new(GetInt(o, "idx"), GetInt(o, "group"), GetInt(o, "percent") == 1, Rt.ToNumber(Host.Get(o, "minValue")));
            return Search(q);
        }

        /// <summary>The condition of a search, and the search asked for: it goes out with the next <see cref="Tick"/> that may send.</summary>
        public bool Search(MarketQuery q)
        {
            if (pending > 0) return false;
            cond ??= new BlackMarketSearch();
            if (FindTab(q.Category) == null) return false;
            int max = q.MaxLevel == 0 ? 99 : q.MaxLevel;
            var c = cond;
            c.MajorCategory = q.Category;
            c.MinorCategory = MinorCategory(q.Category);
            c.MinLevel = Math.Min(q.MinLevel, max); c.MaxLevel = Math.Max(q.MinLevel, max);
            c.JobGroup = JobMask(q.Job, q.Job == MarketQuery.AllJobs);
            c.Rank = q.Rank;
            c.Name = q.Name;
            c.Page = q.Page;
            c.Sort = q.Sort;
            c.OptionSearch = (byte)(q.Details ? 1 : 0);
            c.Limit = 1;
            c.EnchantMin = q.EnchantMin; c.EnchantMax = q.EnchantMax == -1 ? 15 : q.EnchantMax;
            c.SocketMin = (byte)q.SocketMin; c.SocketMax = (byte)(q.SocketMax == -1 ? 3 : q.SocketMax);
            if (q.Details)
                for (int i = 0; i < 3; i++)
                {
                    if (q.Wishes[i] is not { } o) { c.StatMin[i] = c.StatMax[i] = 0; continue; }
                    c.StatMin[i] = OptionKey(o.Group, o.Percent, o.Index);
                    c.StatMax[i] = o.Percent ? OptionPercentValue(o.Least) : (int)o.Least;
                }
            if (c.OptionSearch == 1)
            {
                c.Name = c.Name.Trim();
                if (c.Name.Length == 0 && c.MinorCategory == 99999)
                {
                    cond = null;
                    d.ShowText(d.CommonKey("s_blackmarket_error_cannot_searchex_without_condition"));
                    return false;
                }
            }
            Ask();
            return true;
        }

        void Ask()
        {
            pending = cond.MajorCategory;
            sendPending = true;
            if (d.Native != null) { asked = d.Milliseconds(); ShowNotice(); }
        }

        /// <summary>FUN_140f15350: up to 7 rows from <paramref name="first"/> (end clamped to first + 6), walking from
        /// <paramref name="pos"/> (or the head) with i counting from first.</summary>
        List<object> Rows(int first, int end, int pos)
        {
            var list = new List<object>();
            var all = d.Book.SearchProducts;
            if (first < 0 || first > end || all.Count == 0) return list;
            int i = first;
            end = Math.Min(first + 6, end);
            for (int cur = pos >= 0 ? pos : 0; cur < all.Count; cur++, i++)
            {
                if (i > end) break;
                var obj = new Dictionary<string, object>();
                if (d.Row(obj, all[cur], false)) { all[cur].Row = i; list.Add(obj); }
            }
            return list;
        }

        /// <summary>
        /// BuildItemList (@0x140f0d990, uiblackmarketpage.cpp:580): the answer of the pending search → buildItemList(rows, total,
        /// first == 0). The total is the row walk's return (@0x140f15350, :1737), the length of the whole list: the movie makes
        /// its page count from it.
        /// Two differences from the original, both on purpose. It walks an added batch from the old last row, which shows that row
        /// again and leaves out a later one; here the walk starts at the first new row. And when the asked batch is empty (the
        /// results end exactly at a batch of 70), the original gives the whole length all the same: its movie opens a page that does
        /// not exist and fills it with the first rows again. Here the movie gets 0, which is its own way to stay on the page and
        /// switch the next button off, and then its item count back.
        /// </summary>
        public void BuildItemList(int first, int end, int tail)
        {
            if (Host?.Entity == null || cond == null || cond.MajorCategory != pending) return;
            pending = 0;
            held = cond.Copy();
            ended = d.Book.LastAnswer < Batch;
            if (d.Native != null) { ShowAnswer(first); return; }
            int total = d.Book.SearchProducts.Count;
            bool added = first < total;
            var rows = added ? Rows(first, end, tail + 1) : new List<object>();
            Host.Invoke("buildItemList", rows, added ? total : 0, first == 0);
            if (!added && first > 0) Host.Invoke(page, "offsetTotalItemCount", total);
        }

        /// <summary>UpdateItem(entry, state): the row's state, price and count.</summary>
        public void UpdateItem(BlackMarketEntry e, int st)
        {
            if (Host?.Entity == null || e?.Item == null) return;
            if (d.Native != null) { ShowRows(); return; }
            Host.Invoke("updateItem", new Dictionary<string, object>
            {
                ["marketSN"] = ((ulong)e.Id).ToString(CultureInfo.InvariantCulture), ["saleState"] = StateName(st),
                ["price"] = Grp(e.Product.PriceFor(e.Remain)),
                ["slotData"] = new Dictionary<string, object> { ["count"] = e.Item.Count },
            }, e.Row);
        }

        /// <summary>FUN_140f0de60: result 0x24 clears the name input; type 5 marks the row sold out (0x17) or expired
        /// (0x1b); type 4 drops the pending search (errorSearchFromDelay).</summary>
        public void SearchNotice(int type, int result, long value)
        {
            if (result == 0x24 && d.Native != null) d.Native.ClearName();
            else if (result == 0x24 && Host.Child("m_inputName", page) is { } input) Host.Set(input, "text", "");
            if (type == 5)
            {
                if (d.Book.FindSearchProduct(value) is not { } e) return;
                if (result == 0x17) { e.StateA = true; UpdateItem(e, 4); }
                else if (result == 0x1b) UpdateItem(e, 3);
            }
            else if (type == 4)
            {
                if (d.Native != null) { Refused(); return; }
                pending = 0;
                sendPending = false;
                Host.Invoke("errorSearchFromDelay");
            }
        }

        public void OnReplyReceived(int action) { if (request.Done(action)) d.Answered(); }
        public void DropRequest() => request.Reset();

        public void ClickBuy(long id, string state)
        {
            if (d.PreviewHudOn()) return;
            if (d.Book.ActionBlocked(0x26)) { d.BlockNotice(0x26); return; }
            OnClickBuy(id, state);
        }

        /// <summary>OnClickBuy: the state re-read (a stale row updated), sold out 0x87, expired, an own product, the mesos of
        /// one unit (0x34); else the count box.</summary>
        void OnClickBuy(long id, string state)
        {
            if (d.Book.FindSearchProduct(id) is not { Item: not null } e) return;
            int st = e.GetState(false, d.ServerTime());
            if (!string.Equals(state, StateName(st), StringComparison.OrdinalIgnoreCase)) UpdateItem(e, st);
            // the drawn window shows a listing with nothing left as sold out, so a press says the same
            if (st == 4 || d.Native != null && e.Remain <= 0) { d.Notice(d.Common(0x87)); return; }
            if (st == 3) { d.Notice(d.CommonKey("s_blackmarket_error_buy_expired")); return; }
            if (e.Product.SellerAccountId == d.OwnAccountId())
            {
                d.ShowText(d.CommonKey("s_blackmarket_error_cannot_buy_ownProduct"));
                return;
            }
            if (d.Book.Mesos() < e.Product.PriceFor(1)) { d.Notice(d.Common(0x34)); return; }
            AskBuyCount(e);
        }

        /// <summary>AskBuyCount: a count box (0x12) when more than one is listed, else the confirm of one.</summary>
        void AskBuyCount(BlackMarketEntry e)
        {
            if (e.Product.Count <= 1) { Confirm(e, 1); return; }
            long unit = e.Product.UnitPrice;
            uint roll = unit > 0 ? (uint)Math.Min(d.Book.Mesos() / unit, e.Remain) : 1;
            var box = new MessageBoxData(0x12) { Msg = d.Common(0x295), Title = d.Common(0x45f), EnterAllowed = false };
            box.SetButtonLabelIds(0x47d, 0x476, 0);
            box.SetItemEntry(e.Item, d.ColoredName(e.Item), 0, 1, (int)roll, e.Product.PriceFor(1), 1, d.Model.Tables.Items.TextColor);
            box.Callback = CountAnswer;
            box.Append(e.Id);
            d.Ask(box);
        }

        /// <summary>FUN_140f113e0: yes → the count from the click tag ("id,count") → the confirm.</summary>
        bool CountAnswer(int result, MessageBoxData box)
        {
            if (Host?.Entity == null) return true;
            if (result != 0) return true;
            var parts = (box.ClickedTag ?? "").Split(',', 2);
            if (parts.Length < 2) return true;
            long id = box.ArgLong(0, 0);
            int n = MessageBoxData.WToI(parts[1]);
            if (d.Book.FindSearchProduct(id) is not { Item: not null } e) return true;
            // others may have bought of it while the count was asked for
            if (n < 1 || n > e.Remain) d.ShowText(d.CommonKey("s_blackmarket_error_purchase_count"));
            else Confirm(e, n);
            return true;
        }

        /// <summary>The buy confirm (0x11): the item (a copy of the count bought when it differs), the price text.</summary>
        void Confirm(BlackMarketEntry e, int n)
        {
            var show = e.Item;
            if (n != show.Count)
            {
                show = Item.Create(d.Book.ItemData, e.Item.ItemId, e.Item.Rarity) ?? e.Item;
                if (show != e.Item) show.Count = (uint)n;
            }
            long price = e.Product.PriceFor(n);
            string def = d.CommonKey("s_msg_blackmarket_ask_buy_text_default");
            string msg = ItemTradeRules.LimitedTradeCount(e.Item) is int tc   // FUN_140633a90, GetTransferCount
                ? ClientFormat.Format(d.CommonKey("s_msg_blackmarket_ask_buy_limit_tradecount"), Grp(price), tc, tc - 1, def)
                : ClientFormat.Format(d.Common(0x947), Grp(price), def);
            var box = new MessageBoxData(0x11) { Msg = msg };
            box.SetItemEntry(show, d.ColoredName(show), 1, 0, -1, -1, 1, d.Model.Tables.Items.TextColor);
            box.SetButtonLabelIds(0x477, 0x478, 0);
            box.Callback = BuyAnswer;
            box.Append(e.Id);
            box.Append(n);
            box.Append(price);
            d.Ask(box);
        }

        /// <summary>OnBuyCountMsgBox (@0x140f115b0): yes → BuyProduct.</summary>
        bool BuyAnswer(int result, MessageBoxData box)
        {
            if (result == 0 && !d.Down) BuyProduct(box.ArgLong(0, 0), box.ArgInt(1, 0), box.ArgLong(2, 0));
            return true;
        }

        /// <summary>BuyProduct (@0x140f107a0): the product and its item, the mesos of the count (0x34); then the root
        /// locked (FUN_1412761e0(root, 0)), the request kept as action 5 and SendBlackMarketMode5.</summary>
        void BuyProduct(long id, int n, long agreed)
        {
            if (d.Book.FindSearchProduct(id) is not { Item: not null } e) return;
            // the listing changed while the question stood: the player agreed to another price, or to pieces that are gone
            if (n > e.Remain) { d.ShowText(d.CommonKey("s_blackmarket_error_purchase_count")); return; }
            if (e.Product.PriceFor(n) != agreed) { Confirm(e, n); return; }
            if (d.Locked) return;
            if (d.Book.Mesos() < e.Product.PriceFor(n)) { d.Notice(d.Common(0x34)); return; }
            d.Lock(false);
            request.SetProduct(5, 0, 0);
            d.Book.SendBuy(id, n);
        }
    }

    // ---- the register page (BlackMarketPageItemRegister) ------------------------------------------------------------

    sealed partial class RegisterPage
    {
        readonly BlackMarketDialogController d;
        readonly Request request = new();
        object page, counter, totalPrice, totalPriceNumber;
        Func<object[], object> totalHandler;
        bool filled, shown, built;
        // RegisterItem
        int regId, regRank, regDefault;
        long regPrice;

        public RegisterPage(BlackMarketDialogController d) { this.d = d; ResetItem(); }
        UiHost Host => d.Host;

        void ResetItem() { regId = 0; regRank = 0; regPrice = 0; regDefault = d.Book.CostRatePermyriad(); }
        bool IsSame(int id, int rank) => regId == id && regRank == rank;
        bool SetItem(Item item)
        {
            if (item == null) { ResetItem(); return false; }
            if (IsSame(item.ItemId, item.Rarity)) return false;
            regId = item.ItemId; regRank = item.Rarity; regPrice = 0; regDefault = d.Book.CostRatePermyriad();
            return true;
        }

        /// <summary>FUN_140f14900 (uiblackmarketpage.cpp:1643-1654): the fee text 0x92a (sale days, the cost rate through
        /// FormatPercent, the deposit percent, the deposit max: with feature 0xc5 its GetNumberText words, else grouped).</summary>
        public string FeeText()
        {
            long max = BlackMarketBook.RegisterDepositMax;
            return ClientFormat.Format(d.Common(0x92a), d.SellEndDay(), FormatPercent(d.Book.CostRatePermyriad()),
                BlackMarketBook.RegisterDepositPercent, d.FeatureEnabled(0xc5) ? d.NumberWord(max) : Grp(max));
        }

        /// <summary>OnInit (uiblackmarketpage.cpp:1219-1244): m_registerPage, initData (the price limits, their tooltip 0x94a, the
        /// fee), m_counter; m_registerControl's m_totalprice and its m_totalpriceNumberString: with feature 0xc5 the number
        /// text shows FUN_141275860(0) (the meso word of 0), without it the number text is hidden and m_maxPrice and
        /// m_textMaxPrice take its y; then the page's changeTotalPrice runs <see cref="UpdateTotalPriceNumber"/>.</summary>
        public void OnInit()
        {
            if (d.Native != null) { d.Native.SetText(MarketText.PriceWords, d.MesoNumber(0)); d.Native.SetText(MarketText.Fee, FeeText()); return; }
            page = Host.Child("m_registerPage");
            Host.Invoke(page, "initData", Host.Obj(
                ("minPrice", d.Book.SellMinPrice()), ("maxPrice", d.Book.SellMaxPrice()),
                ("tooltipSellPrice", ClientFormat.Format(d.Common(0x94a), Grp(d.Book.SellMinPrice()), Grp(d.Book.SellMaxPrice()))),
                ("noticeFee", FeeText())));
            counter = page != null ? Host.Child("m_counter", page) : null;
            var ctl = page != null ? Host.Child("m_registerControl", page) : null;
            if (ctl != null)
            {
                totalPrice = Host.Child("m_totalprice", ctl);
                if (Host.Child("m_totalpriceNumberString", ctl) is { } number)
                {
                    if (d.FeatureEnabled(0xc5))
                    {
                        Host.SetVisible(number, true);
                        Host.Set(number, "htmlText", d.MesoNumber(0));
                        totalPriceNumber = number;
                    }
                    else
                    {
                        Host.SetVisible(number, false);
                        var y = Host.Get(number, "y");
                        if (Host.Child("m_maxPrice", ctl) is { } mp) Host.Set(mp, "y", y);
                        if (Host.Child("m_textMaxPrice", ctl) is { } tm) Host.Set(tm, "y", y);
                    }
                }
            }
            totalHandler = d.Listen(page, "changeTotalPrice", "register total price number", UpdateTotalPriceNumber);
        }

        /// <summary>UpdateTotalPriceNumber (@0x140f13610, uiblackmarketpage.cpp:1456): with both texts bound, the number text
        /// shown with s_blackmarket_totalprice_numberstring of FUN_141275900 (s_number_string_meso of the grouped number words)
        /// of m_totalprice's digits (FUN_14083cf10).</summary>
        void UpdateTotalPriceNumber()
        {
            if (totalPriceNumber == null || totalPrice == null) return;
            string digits = NumberText.NumericText(Rt.ToString(Host.Get(totalPrice, "text")) ?? "", d.Lang);
            Host.SetVisible(totalPriceNumber, true);
            Host.Set(totalPriceNumber, "htmlText", d.KeyFormat("s_blackmarket_totalprice_numberstring", d.MesoNumberString(digits)));
        }

        public void Shutdown()
        {
            if (page != null) d.Unlisten(page, "changeTotalPrice", totalHandler);
            totalHandler = null;
            page = counter = totalPrice = totalPriceNumber = null;
            filled = shown = built = false;
            LaidOut = null;
            shownOwn.Clear();
            ResetItem();
            if (!d.AnswerAwaited) request.Reset();
        }

        /// <summary>vfunc_3: the own list once.</summary>
        public void Show()
        {
            if (built) return;
            built = true;
            BuildOwnerItemList(d.Book.OwnProducts);
            filled = true;
            shown = true;
        }

        /// <summary>vfunc_5: the counter text (s_blackmarket_register_counter of the own count and the limit).</summary>
        public void Tick()
        {
            if (!filled || counter == null && d.Native == null) return;
            string count = ClientFormat.Format(d.CommonKey("s_blackmarket_register_counter"), d.Book.OwnProducts.Count, BlackMarketBook.OwnProductLimit);
            if (d.Native != null) d.Native.SetText(MarketText.OwnCount, count); else Host.Set(counter, "htmlText", count);
            filled = false;
        }

        public bool OnCallback(string name, object[] a)
        {
            switch (name.ToLowerInvariant())
            {
                case "onenableregister":
                {
                    long uid = d.SlotItemUid(Str(a, 0));
                    var ret = Arg(a, 1);
                    if (Registrable(uid) is not { } item) return true;
                    if (RegisterObj(ret, item)) { Host.Set(ret, "success", true); SelectItem(item); }
                    return true;
                }
                case "onclickregister":
                    OnClickRegister(ParseInt64(Str(a, 0)), ParseInt64(Str(a, 1)), Rt.ToInt32(Arg(a, 2)));
                    return true;
                case "onclickcancelsell":
                    OnClickCancelSell(ParseInt64(Str(a, 0)));
                    return true;
                case "onclearslot":
                    ResetItem();
                    return true;
            }
            return false;
        }

        /// <summary>The bag's item of a uid when it can be sold here, or null.</summary>
        Item Registrable(long uid) => uid != 0 && d.Book.FindItem(uid) is { } item && d.CanRegister(item) ? item : null;

        List<object> OwnRows(IReadOnlyList<BlackMarketEntry> own)
        {
            var list = new List<object>();
            int index = 0;
            foreach (var e in own)
            {
                index++;
                var obj = new Dictionary<string, object>();
                if (d.Row(obj, e, true)) { list.Add(obj); e.Row = index; }
            }
            return list;
        }

        public void BuildOwnerItemList(IReadOnlyList<BlackMarketEntry> own)
        {
            if (Host?.Entity == null) return;
            // The engine-drawn window counts again here: a sale brings a new list only (mode 7, then mode 1), and the
            // original, which sets the flag for one row added or removed, keeps the old count over it.
            if (d.Native != null)
            {
                // the newest on top, where a new listing comes in too
                shownOwn.Clear();
                shownOwn.AddRange(own.OrderByDescending(static e => e.Product.ListedTime).ThenByDescending(static e => e.Id));
                ShowOwn();
                filled = true;
                return;
            }
            Host.Invoke("buildOwnerItemList", OwnRows(own));
        }

        /// <summary>FUN_140f12d40 (uiblackmarketpage.cpp:1380-1396): registItemComplete of the row when its data builds, then
        /// whether it did or not the item message 0x943, the ready sound and the filled flag. A product without an item gets
        /// no message: ShowItemMessageBox (@0x141349ba0) returns at once on a null item.</summary>
        public void OwnAdded(BlackMarketEntry e)
        {
            if (Host?.Entity == null || e == null || !shown) return;
            var obj = new Dictionary<string, object>();
            if (d.Native != null) { shownOwn.Insert(0, e); ShowOwn(); ClearSale(); }
            else if (d.Row(obj, e, true)) e.Row = Rt.ToInt32(Host.Invoke("registItemComplete", obj));
            if (e.Item != null) d.ItemMessage(e.Item, ClientFormat.Format(d.Common(0x943), d.SellEndDay()));
            d.Sound("BlackMarket_Ready");
            filled = true;
        }

        /// <summary>FUN_140f13030: removeItemComplete of the id, the item message (0x944, or "already" for another reason).</summary>
        public void OwnRemoved(BlackMarketEntry e, int reason)
        {
            if (Host?.Entity == null || e == null || !shown) return;
            if (d.Native != null) { shownOwn.RemoveAll(o => o.Id == e.Id); ShowOwn(); }
            else Host.Invoke("removeItemComplete", (object)((ulong)e.Id).ToString(CultureInfo.InvariantCulture));
            filled = true;
            string msg = reason == 0 ? d.Common(0x944) : d.CommonKey("s_msg_blackmarket_complete_remove_already");
            if (e.Item != null) d.ItemMessage(e.Item, msg);
        }

        /// <summary>FUN_140f137a0: the reference price of the selected item (setRefPrice; 0 → unknown).</summary>
        public void ReferencePrice(int itemId, int rarity, long price)
        {
            if (Host?.Entity == null || !IsSame(itemId, rarity)) return;
            regPrice = price;
            string text = price == 0 ? "$s_blackmarket_price_in_shop_unknown" : Grp(price);
            if (d.Native != null) d.Native.SetReferencePrice(text); else Host.Invoke("setRefPrice", (object)text);
        }

        public void OnReplyReceived(int action) { if (request.Done(action)) d.Answered(); }
        public void DropRequest() => request.Reset();

        /// <summary>FUN_140f13420 (@0x140f13420): setRegisterItem(the slot, FUN_140f14650's data), then SelectItem. The movie's
        /// setRegisterItem only forwards slot.data to selectRegisterItem (IDragSlot is a typed parameter), and the bag slot's data
        /// is what this side holds, so selectRegisterItem is called with it directly.</summary>
        public void SetRegisterItem(object slotData, Item item)
        {
            var info = Host.Obj();
            if (!RegisterObj(info, item)) return;
            Host.Invoke("selectRegisterItem", slotData, info);
            SelectItem(item);
        }

        /// <summary>SelectItem (@0x140f13ce0): a newly selected item → SendBlackMarketMode8 (its reference price).</summary>
        void SelectItem(Item item)
        {
            if (item != null && SetItem(item)) d.Book.SendReferencePrice(item.ItemId, item.Rarity);
        }

        /// <summary>FUN_140f14650: the register slot's data (refPrice, maxPrice, defaultPrice, itemGUID, itemName, the fee).</summary>
        bool RegisterObj(object ret, Item item)
        {
            if (IsSame(item.ItemId, item.Rarity) && regPrice != 0) Host.Set(ret, "refPrice", Grp(regPrice));
            Host.Set(ret, "maxPrice", Grp(d.Book.SellMaxPrice()));
            Host.Set(ret, "defaultPrice", Grp(0));
            Host.Set(ret, "itemGUID", ((ulong)item.Uid).ToString(CultureInfo.InvariantCulture));
            Host.Set(ret, "itemName", d.ColoredName(item));
            if (item.Rarity != regRank && regDefault != d.Book.CostRatePermyriad()) Host.Set(ret, "noticeFee", FeeText());
            return true;
        }

        /// <summary>OnClickCancelSell (uiblackmarketpage.cpp:1318-1342): the stop-sale confirm (0x11) of the own product, its
        /// text by state (5 hidden, 3 expired, else on sale) each formatted with the remaining price grouped; the request
        /// kept as action 3.</summary>
        public void OnClickCancelSell(long id)
        {
            if (d.Book.FindOwnProduct(id) is not { Item: not null } e) return;
            long price = e.Product.PriceFor(e.Remain);
            string msg = e.GetState(true, d.ServerTime()) switch
            {
                5 => ClientFormat.Format(d.CommonKey("s_msg_blackmarket_ask_stopsale_hide"), Grp(price)),
                3 => ClientFormat.Format(d.CommonKey("s_msg_blackmarket_ask_stopsale_expired"), Grp(price)),
                _ => ClientFormat.Format(d.CommonKey("s_msg_blackmarket_ask_stopsale"), Grp(price)),
            };
            var box = new MessageBoxData(0x11) { Msg = msg };
            box.SetItemEntry(e.Item, d.ColoredName(e.Item), 1, 0, -1, -1, 1, d.Model.Tables.Items.TextColor);
            box.SetButtonLabelIds(0x477, 0x478, 0);
            box.Callback = (result, _) => { if (result == 0) TakeBack(id); return true; };
            d.Ask(box);
        }

        /// <summary>FUN_140f13950's yes: the request kept as action 3, the root locked and SendBlackMarketMode3. The original keeps the
        /// request from the question on; here the question has its own listing, which another view of the window leaves alone.</summary>
        void TakeBack(long id)
        {
            if (d.Down || d.Locked) return;
            request.SetProduct(3, id, 0);
            d.Lock(false);
            d.Book.SendCancel(id);
        }

        /// <summary>OnClickRegister (@0x140f13e70): the book's checks in order with their boxes; the terms box last.</summary>
        public void OnClickRegister(long uid, long price, int count)
        {
            switch (d.Book.CheckRegister(uid, price, count, out long deposit))
            {
                case BlackMarketBook.RegisterCheck.None: return;
                case BlackMarketBook.RegisterCheck.NoItem: d.ShowText(d.Common(0x935)); return;
                case BlackMarketBook.RegisterCheck.LackCount: d.ShowText(d.Common(0x931)); return;
                case BlackMarketBook.RegisterCheck.Blocked: d.BlockNotice(BlackMarketBook.RegisterBlockAction); return;
                case BlackMarketBook.RegisterCheck.PriceRange:
                    d.ShowText(ClientFormat.Format(d.Common(0x930), Grp(d.Book.SellMinPrice()), Grp(d.Book.SellMaxPrice())));
                    return;
                case BlackMarketBook.RegisterCheck.LackDeposit:
                    d.ShowText(d.CommonKey("s_blackmarket_error_register_lack_deposit"));
                    return;
                case BlackMarketBook.RegisterCheck.Full:
                    d.ShowText(ClientFormat.Format(d.Common(0x933), BlackMarketBook.OwnProductLimit));
                    return;
                case BlackMarketBook.RegisterCheck.Terms:
                    d.question = d.ShowTerms(6, ClientFormat.Format(d.Common(0x9d8), Grp(deposit)), TermsText(), (result, _) => TermsAnswer(result, uid, price, count));
                    return;
            }
        }

        /// <summary>The terms text 0x9d9 of OnClickRegister (uiblackmarketpage.cpp:1597-1606): the sale days, the deposit percent,
        /// the deposit max grouped, the cost rate, the mail expiry days, then CMesoMarketMan's limits (the sale days m_n24,
        /// the tax and range rates as percents, the daily register and monthly buy limits); the limits stay zero until the
        /// server's limits packet arrives, as in the client.</summary>
        string TermsText()
        {
            var l = d.MesoBook?.Limits ?? NoLimits;
            return ClientFormat.Format(d.Common(0x9d9), d.SellEndDay(), BlackMarketBook.RegisterDepositPercent,
                Grp(BlackMarketBook.RegisterDepositMax), FormatPercent(d.Book.CostRatePermyriad()), d.Tables?.MailExpiryDays ?? 30,
                l.SaleDays, l.TaxPercent, l.RangePercent, l.DailyRegisterLimit, l.MonthlyBuyLimit);
        }

        static readonly MesoMarketLimits NoLimits = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

        /// <summary>FUN_140f13a10: yes → terms bit 6 agreed; with a fee discount the notice 0x949 first, whose close sends;
        /// else SendRegisterRequest at once.</summary>
        bool TermsAnswer(int result, long uid, long price, int count)
        {
            if (result != 0 || d.Down) return true;
            d.AgreeTerms(6);
            if (d.Book.FeeDiscountRate() >= 0)
            {
                var n = new MessageBoxData(0)
                {
                    Msg = ClientFormat.Format(d.Common(0x949), d.FeeDate(d.Book.FeeDiscountBegin()), d.FeeDate(d.Book.FeeDiscountEnd()),
                        d.FormatPercentLocalized(d.Book.FeeDiscountRate())),
                    Callback = (_, _) => { SendRegisterRequest(uid, price, count); return true; },
                };
                d.Ask(n);
                return true;
            }
            SendRegisterRequest(uid, price, count);
            return true;
        }

        /// <summary>SendRegisterRequest (@0x140f13d80): SendBlackMarketMode2 of what the terms were asked for (no lock in the original).</summary>
        void SendRegisterRequest(long uid, long price, int count)
        {
            if (d.Down || d.Locked) return;
            if (d.Native != null)
            {
                request.SetProduct(2, uid, count);
                d.Lock(false);      // the drawn window waits for the answer: a second press lists nothing twice
            }
            d.Book.SendRegister(uid, price, count);
        }
    }
}
