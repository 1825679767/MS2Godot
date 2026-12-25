using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The merat market's three movies (uimeratmarketdialog, uimeratmarketregisterdialog, uiblueprintmarketdialog; UIMeratMarketDialog
/// vfunc_28 @0x1412ea0e0, UIMeratMarketRegisterDialog, UIBlueprintMarketDialog @0x140bb9f50): each loads and takes its init data, every
/// callback of the movie is answered, and the sends go out as packets. Runs on both data sets.</summary>
[DataFixture]
public partial class MeratMarketDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static (GameTables, UiModel) Tables()
    {
        if (packs == null)
        {
            packs = TestData.Packs(DataSets.Dir());
            src = TestData.Movies(packs);
        }
        var t = GameTables.Shared(packs, "en");
        return (t, new UiModel(t) { HasLocalPlayer = true });
    }

    static (UiHost, IEnumerable<string>, Action) Load(UiController c, UiModel model)
    {
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 60_000_000);
        p.StageW = 1600; p.StageH = 1200;
        p.Translate = k => k.TrimStart('$');
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 20; i++) p.Tick();
        return (host, rt.Errors, () => p.Tick());
    }

    /// <summary>A blueprint answer as the live session routes it: the manager holds its products, then the dialog shows the page.</summary>
    static void BlueprintAnswer(BlueprintMarketDialogController c, MeretMarketBrowse b)
    {
        c.Tick();   // the window's own search goes out first
        c.Held.Apply(b);
        c.OnBrowse(b);
    }

    static MeratProduct Blueprint(long uid, int price = 100) => new()
    {
        Kind = 1,
        Key = new MeratKey(0, uid),
        Ugc = new MeratUgcProduct
        {
            Uid = uid, ItemId = 35200000, Price = price, Title = "plan" + uid, SellerName = "maker",
            User = new MeratUgcUser(0, 1, 2, "", "maker"),
            Blueprint = new MeratBlueprint(uid + 1000, 2, 2, 2, 0, 0, 1, 2, "bp" + uid),
        },
    };

    // ---- the blueprint market ------------------------------------------------------------------------------------------

    [Test, GameData]
    public void TheBlueprintMarketLoadsAndSearchesTheFirstPage()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new BlueprintMarketDialogController { Send = sent.Add };
        var (host, errs, tick) = Load(c, model);
        Assert.That(errs, Is.Empty);
        Assert.That(c.IsClosed, Is.False);
        c.Tick();
        var search = sent.OfType<MeretMarketSearchRequest>().Single();
        Assert.That(search.Mode, Is.EqualTo(0x1c));
        Assert.That(search.Cond.Page, Is.EqualTo(1));
        c.Tick();
        Assert.That(sent, Has.Count.EqualTo(1), "a search is sent once");
    }

    [Test, GameData]
    public void TheBlueprintMarketShowsTheRowsOfAnAnswerAndPagesByRequest()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new BlueprintMarketDialogController { Send = sent.Add };
        Load(c, model);
        c.Tick();
        var browse = new MeretMarketBrowse { Mode = 0x1c, Page = 1, Total = 2, Count = 2, PerPage = 8 };
        browse.Products.Add(Blueprint(1));
        browse.Products.Add(Blueprint(2));
        BlueprintAnswer(c, browse);
        Assert.That(c.Products, Has.Count.EqualTo(2));
        sent.Clear();
        Assert.That(c.OnCallback("onChangePageRequest", new object[] { 6, 1 }), Is.True);
        c.Tick();
        var next = sent.OfType<MeretMarketSearchRequest>().Single();
        Assert.That((next.Mode, next.Cond.PageCopy), Is.EqualTo(((byte)0x1c, 6)));
        sent.Clear();
        c.OnCallback("onChangePageRequest", new object[] { 6, -1 });
        c.Tick();
        Assert.That(sent.OfType<MeretMarketSearchRequest>().Single().Cond.Page, Is.EqualTo(2), "a step back moves the page by four");
    }

    /// <summary>m_itemList (a CLIK TileList that measures its cell from the first renderer, 184.02 px exact) fits one row of
    /// eight in its 184 px: Scaleform's sizes are whole twips (DisplayObjectBase::GetHeight, sfr_gfx_06.cpp:466-470), so
    /// the cell is 184 px in the client; the exact size fit no row at all.</summary>
    [Test, GameData]
    public void TheBlueprintListShowsOneRowOfEight()
    {
        var (_, model) = Tables();
        var c = new BlueprintMarketDialogController { Send = _ => { } };
        var (host, _, _) = Load(c, model);
        c.Tick();
        var list = host.Child("m_itemList");
        Assert.That(Rt.IsNullish(list), Is.False, "m_itemList");
        host.Invoke(list, "validateNow");
        Assert.That((Rt.ToNumber(host.Get(list, "rowCount")), Rt.ToNumber(host.Get(list, "columnCount")), Rt.ToNumber(host.Get(list, "rowHeight"))),
            Is.EqualTo((1.0, 8.0, 184.0)));
    }

    [Test, GameData]
    public void ABannedSearchTextSendsNothing()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new BlueprintMarketDialogController { Send = sent.Add, BanText = t => t == "zzz" ? "banned " + t : null };
        Load(c, model);
        c.Tick();
        sent.Clear();
        c.SearchText("zzz");
        c.Tick();
        Assert.That(sent, Is.Empty);
        c.SearchText("ok");
        Assert.That(c.Text, Is.EqualTo("ok"));
    }

    [Test, GameData]
    public void AClosedBlueprintMarketSendsNothing()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new BlueprintMarketDialogController { Send = sent.Add };
        var (_, _, tick) = Load(c, model);
        var held = Blueprint(3);
        BlueprintAnswer(c, new MeretMarketBrowse { Mode = 0x1c, Page = 1, PerPage = 8, Count = 1, Total = 1, Products = new List<MeratProduct> { held } });
        c.Close();
        for (int i = 0; i < 60 && !c.IsClosed; i++) tick();
        Assert.That(c.IsClosed, Is.True);
        // OnDialogClosed(0x4f7f) clears nothing (meratmarketman.cpp:1602): the manager keeps the page the dialog showed
        Assert.That(c.Held.FindBlueprintProduct(held.Key), Is.SameAs(held));
        c.Tick();
        BlueprintAnswer(c, new MeretMarketBrowse { Mode = 0x1c, Page = 1 });
        Assert.That(sent.Count(p => p is MeretMarketSearchRequest), Is.LessThanOrEqualTo(1));
    }

    [Test, GameData]
    public void ThePreviewAsksForTheBlueprintOnceAndWaitsOutTheCooldown()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var notices = new List<string>();
        long now = 1000;
        var c = new BlueprintMarketDialogController { Send = sent.Add, Notice = notices.Add, Clock = () => now, PreviewCooldownMs = () => 5000 };
        Load(c, model);
        var p1 = Blueprint(1);
        c.Preview(p1);
        Assert.That(sent.OfType<BlueprintPreviewRequest>().Single().BlueprintUid, Is.EqualTo(1001));
        c.Preview(p1);
        Assert.That(notices, Has.Count.EqualTo(1), "the same blueprint again");
        c.Preview(Blueprint(2));
        Assert.That(notices, Has.Count.EqualTo(2), "inside the cool-down");
        now += 6000;
        c.Preview(Blueprint(2));
        Assert.That(sent.OfType<BlueprintPreviewRequest>().Count(), Is.EqualTo(2));
    }

    // ---- the register dialog -------------------------------------------------------------------------------------------

    [Test, GameData]
    public void TheRegisterDialogLoadsAndAnswersEveryCallback()
    {
        var (_, model) = Tables();
        var c = new MeratMarketRegisterDialogController();
        var (_, errs, _) = Load(c, model);
        Assert.That(errs, Is.Empty);
        Assert.That(c.IsClosed, Is.False);
        // an unknown selection, an empty fee ask and a register without an item are answered and send nothing
        var sent = new List<IOutPacket>();
        c.Send = sent.Add;
        Assert.That(c.OnCallback("onChangeSelectedIndex", new object[] { -1, false, Undefined.Value }), Is.True);
        Assert.That(c.OnCallback("onGetFee", new object[] { false, Undefined.Value }), Is.True);
        Assert.That(c.OnCallback("onClickRegister", new object[] { Undefined.Value, 0, 7u, "n", "d", false }), Is.True);
        Assert.That(sent, Is.Empty);
    }

    /// <summary>buildUGCItems (uimeratmarketregisterdialog.cpp:788): CreateItemSlotBag with ASSlot flags 0x1d15, whose 0x1000
    /// (asitemslot.cpp:1366) sets itemCategory, the equipment kind's name; the list fills without a runtime error.</summary>
    [Test, GameData]
    public void TheRegisterDialogListsTheItemsWithTheirCategory()
    {
        var (t, model) = Tables();
        var item = Ms2.Ui.Items.Item.Create(t.Items, 13100313, 0);
        item.Uid = 7;
        var c = new MeratMarketRegisterDialogController { Candidates = () => new[] { item }, ShowData = _ => { }, PlaySound = _ => { } };
        var (host, errs, _) = Load(c, model);
        Assert.That(errs, Is.Empty);
        Assert.That(c.IsClosed, Is.False);
        Assert.That(c.Items.Count, Is.EqualTo(1));
        Assert.That(c.SlotCount, Is.GreaterThanOrEqualTo(1));
        var slot = c.GetBinding(MeratMarketRegisterDialogController.SlotName(0));
        Assert.That(slot, Is.Not.Null);
        Assert.That(host.Get(slot, "itemCategory"), Is.EqualTo(t.SlotName(item.Data.EquipSubtype)));
    }

    /// <summary>MeratMarketRegDialog.buildUGCItems (m_itemBag.bagId = the bag, then validateNow) makes the window's own ItemBag ask
    /// GameDataModel.getBagSlotBindings for the bag, one tile per slot: the listable item is the first row's data and the padding
    /// rows stay empty.</summary>
    [Test, GameData]
    public void TheRegisterWindowsOwnGridShowsTheListableItemInItsFirstRow()
    {
        var (t, model) = Tables();
        var item = Ms2.Ui.Items.Item.Create(t.Items, 13100313, 0);
        item.Uid = 7;
        var c = new MeratMarketRegisterDialogController { Candidates = () => new[] { item }, ShowData = _ => { }, PlaySound = _ => { } };
        var (host, errs, _) = Load(c, model);
        Assert.That(errs, Is.Empty);
        for (int i = 0; i < 30; i++) host.Player.Tick();
        var bag = host.Child("m_itemBag");
        Assert.That(Rt.ToString(host.Get(bag, "bagId")), Is.EqualTo(MeratMarketRegisterDialogController.Bag));
        Assert.That(Rt.ToNumber(host.Get(host.Get(bag, "dataProvider"), "length")), Is.EqualTo(c.SlotCount));
        Assert.That(host.BindingNames, Does.Contain(MeratMarketRegisterDialogController.SlotName(0)));
        var first = host.Get(host.Invoke(bag, "getRendererAt", 0), "data");
        Assert.That(Rt.ToNumber(host.Get(first, "itemID")), Is.EqualTo(13100313));
        var second = host.Get(host.Invoke(bag, "getRendererAt", 1), "data");
        Assert.That(Rt.IsNullish(host.Get(second, "itemID")), Is.True, "a padding row has no item");
        Assert.That(host.Unhandled, Is.Empty);
    }

    [Test, GameData]
    public void TheRegisterDialogHasTheSlotFlagsOfTheClient()
    {
        Assert.That(MeratMarketRegisterDialogController.SlotFlags, Is.EqualTo(0x1d15));
        Assert.That(MeratMarketRegisterDialogController.ResaleSlotFlags, Is.EqualTo(0x415));
        Assert.That(MeratMarketRegisterDialogController.UiId, Is.EqualTo(0x4ec5));
    }

    // ---- the main dialog -----------------------------------------------------------------------------------------------

    [Test, GameData]
    public void TheMarketLoadsOnTheHomeTabAndAsksForTheShopsList()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController { Send = sent.Add };
        var (_, errs, _) = Load(c, model);
        Assert.That(errs, Is.Empty);
        Assert.That(c.Tab, Is.EqualTo(0));
        Assert.That(sent.OfType<MeretMarketTabRequest>().Any(), Is.True, "the home page's list is asked");
    }

    /// <summary>UIMeratMarketDialog::RefreshHome (uimeratmarketdialog.cpp:6527), the 0x6e packet: only the home page asks again.</summary>
    [Test, GameData]
    public void TheRefreshPacketAsksForTheHomeListAgain()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController { Send = sent.Add };
        c.Held.HomeRefreshArrived += c.RefreshHome;
        var (_, errs, _) = Load(c, model);
        sent.Clear();
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x6e });
        Assert.That(sent.OfType<MeretMarketTabRequest>().Count(), Is.EqualTo(1));
        c.OnCallback("onChangeTab", new object[] { 4 });
        sent.Clear();
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x6e });
        Assert.That(sent.OfType<MeretMarketTabRequest>(), Is.Empty, "another page is open");
        c.CloseAtOnce();
        sent.Clear();
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x6e });
        Assert.That(sent, Is.Empty, "the market is closed");
        Assert.That(errs, Is.Empty);
    }

    [Test, GameData]
    public void ChangingToTheMyShopTabAsksForTheSellersOnceAndTheLimitedTabEveryTime()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController { Send = sent.Add };
        c.Held.Apply(Answer(0x67, Ad(500)));
        Load(c, model);
        sent.Clear();
        Assert.That(c.OnCallback("onChangeTab", new object[] { 4 }), Is.True);
        Assert.That(c.Tab, Is.EqualTo(4));
        Assert.That(sent.OfType<MeretMarketModeRequest>().Select(m => m.Mode), Is.EqualTo(new byte[] { 0x0b, 0x0c }));
        sent.Clear();
        c.OnCallback("onChangeTab", new object[] { 4 });
        Assert.That(sent, Is.Empty, "the tab's data is loaded once");
        c.OnCallback("onChangeTab", new object[] { 7 });
        c.OnCallback("onChangeTab", new object[] { 0 });
        sent.Clear();
        c.OnCallback("onChangeTab", new object[] { 7 });
        Assert.That(sent.OfType<MeretMarketModeRequest>().Select(m => m.Mode), Is.EqualTo(new byte[] { 0x67 }));
    }

    [Test, GameData]
    public void ACategoryListIsSearchedWithTheMovieConditionAndAPageStepsBack()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController { Send = sent.Add };
        var (host, _, _) = Load(c, model);
        c.OnCallback("onChangeTab", new object[] { 1 });
        sent.Clear();
        var data = host.Obj(("categoryIndex", 3), ("page", 1), ("gender", 2), ("sort", host.Obj(("sortValue", 1))), ("sortJob", host.Obj(("jobCode", 200))));
        Assert.That(c.OnCallback("onChangeList", new object[] { data }), Is.True);
        c.Tick();
        var search = sent.OfType<MeretMarketSearchRequest>().Single();
        Assert.That((search.Mode, search.Cond.A, search.Cond.B), Is.EqualTo(((byte)0x1b, 3, (byte)1)));
        sent.Clear();
        Assert.That(c.OnCallback("onChangePageRequest", new object[] { 6, -1 }), Is.True);
        c.Tick();
        Assert.That(sent.OfType<MeretMarketSearchRequest>().Single().Cond.Page, Is.EqualTo(2));
    }

    [Test, GameData]
    public void TheWalletAndStoreButtonsGoToTheHost()
    {
        var (_, model) = Tables();
        var seen = new List<string>();
        var c = new MeratMarketDialogController
        {
            BuyMerat = () => seen.Add("buy"), StarShop = () => seen.Add("star"),
            Command = (n, _) => seen.Add(n),
        };
        Load(c, model);
        seen.Clear();   // the movie's own OnChangeModel at its load goes to the host too
        c.OnCallback("onClickBuyMerat", Array.Empty<object>());
        c.OnCallback("onClickStarShop", Array.Empty<object>());
        c.OnCallback("onClickBanner", new object[] { 1 });
        Assert.That(seen, Is.EqualTo(new[] { "buy", "star", "onClickBanner" }));
    }

    [Test, GameData]
    public void TheRefreshButtonsAskThePlatformAndThisPlatformGivesTheFiveMinuteLine()
    {
        // OnClickRefreshBlueMerat @0x1412f97d0, OnClickRefreshRedMerat @0x1412f98b0; OnLoadComplete :683.
        var (_, model) = Tables();
        var lines = new List<string>();
        var asked = new List<(int, bool, int)>();
        bool ran = false;
        var c = new MeratMarketDialogController { ChatNotice = lines.Add, CheckBalance = (k, on, d) => { asked.Add((k, on, d)); return ran; } };
        Load(c, model);
        Assert.That(asked, Is.EqualTo(new[] { (0xe, false, 1000) }), "the load's vfunc_43(0xe, false, 1000)");
        asked.Clear();
        Assert.That(c.OnCallback("onClickRefreshBlueMerat", Array.Empty<object>()), Is.True);
        Assert.That(c.OnCallback("onClickRefreshRedMerat", Array.Empty<object>()), Is.True);
        Assert.That(asked, Is.EqualTo(new[] { (2, true, 300000), (8, true, 300000) }));
        string wait = Ms2.Quest.ClientFormat.Format(model.Tables.Common(0x9f3), 5);
        Assert.That(wait, Does.Contain("5"), "0x9f3 with its 5 minutes");
        Assert.That(lines, Is.EqualTo(new[] { wait, wait }));
        ran = true;
        lines.Clear();
        c.OnCallback("onClickRefreshBlueMerat", Array.Empty<object>());
        Assert.That(lines, Is.EqualTo(new[] { model.Tables.Common(0x9e5) }).And.None.Empty, "a check that ran: 0x9e5");

        var plain = new MeratMarketDialogController { ChatNotice = lines.Add };
        Load(plain, model);
        lines.Clear();
        plain.OnCallback("onClickRefreshRedMerat", Array.Empty<object>());
        Assert.That(lines, Is.EqualTo(new[] { wait }), "this client's platform (CClientPlatformBase vfunc_43): false");
    }

    [Test, GameData]
    public void TheMarketPriceConstantsAreReadFromTheConstantsTable()
    {
        var (t, _) = Tables();
        Assert.That(t.UgcShopSellMinPrice, Is.GreaterThan(0));
        Assert.That(t.UgcShopSellMaxPrice, Is.GreaterThanOrEqualTo(t.UgcShopSellMinPrice));
        Assert.That(t.UgcShopSaleDay, Is.GreaterThan(0));
        Assert.That(t.UgcShopAdFeeMerat, Is.GreaterThanOrEqualTo(0));
    }

    [Test]
    public void TheTabsAreNamedAsTheMovieNamesThem()
    {
        Assert.That(Enumerable.Range(0, MeratMarketDialogController.TabCount).Select(MeratMarketDialogController.TabName),
            Is.EqualTo(new[] { "m_tabHome", "m_tabBlueShop", "m_tabRedShop", "m_tabDesigners", "m_tabMyShop", "m_tabBookmark", "m_tabBasket", "m_tabLimited", "m_tabSearch" }));
        Assert.That(MeratMarketDialogController.IsShopCategory(10), Is.True);
        Assert.That(MeratMarketDialogController.IsShopCategory(12), Is.True);
        Assert.That(MeratMarketDialogController.IsShopCategory(9), Is.False);
        // IsShopTab (@0x1406a5040): 10..12 only; the search categories of meratmarketcategory.xml (100-300, 40300, 40600) are not shop lists
        Assert.That(MeratMarketDialogController.IsShopCategory(13), Is.False);
        Assert.That(MeratMarketDialogController.IsShopCategory(100), Is.False);
        Assert.That(MeratMarketDialogController.IsShopCategory(40300), Is.False);
    }

    /// <summary>FillSearchData (@0x14130fc10, uimeratmarketdialog.cpp:6624-6636) through FUN_140ec1da0: on a list tab the
    /// movie's gender is kept only on a sortGender tab and its job only on a sortJob tab of the list (110000 on tab 3).</summary>
    [Test, GameData]
    public void TheSortTabOfTheCategoryKeepsTheGenderOrTheJobFilter()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController { Send = sent.Add, Categories = new ShopCategoryTable(packs) };
        var (host, _, _) = Load(c, model);
        c.OnCallback("onChangeTab", new object[] { 3 });
        Assert.That(c.CurrentListId(), Is.EqualTo(110000));
        MeratSearchCond Search(int category)
        {
            sent.Clear();
            var data = host.Obj(("categoryIndex", category), ("page", 1), ("gender", 1), ("sort", host.Obj(("sortValue", 1))), ("sortJob", host.Obj(("jobCode", 10))));
            c.OnCallback("onChangeList", new object[] { data });
            c.Tick();
            return sent.OfType<MeretMarketSearchRequest>().Single().Cond;
        }
        var outfit = Search(102);   // <tab id="102" sortGender="true">
        Assert.That((outfit.Kind, outfit.Mask), Is.EqualTo(((byte)2, 0xfff)), "the female filter kept, the job dropped");
        var weapon = Search(112);   // <tab id="112" sortJob="true">
        Assert.That((weapon.Kind, weapon.Mask), Is.EqualTo(((byte)3, 2)), "the gender dropped, the level 10 job mask kept");
        var none = Search(300);     // not a tab of 110000
        Assert.That((none.Kind, none.Mask), Is.EqualTo(((byte)3, 0xfff)));
    }

    /// <summary>OnGetSearchAttrVisible (@0x1412ff700, uimeratmarketdialog.cpp:3757-3768): the search panel's genderVisible /
    /// jobVisible come from the category's sort tab of the current list (FUN_140ec1da0), not from the Command host.</summary>
    [Test, GameData]
    public void TheSearchPanelShowsGenderAndJobByTheSortTab()
    {
        var (_, model) = Tables();
        var commands = new List<string>();
        var c = new MeratMarketDialogController { Send = _ => { }, Categories = new ShopCategoryTable(packs), Command = (n, _) => commands.Add(n) };
        var (host, _, _) = Load(c, model);
        c.OnCallback("onChangeTab", new object[] { 3 });
        commands.Clear();   // the tab change's own OnChangeModel
        (bool, bool) Visible(int category)
        {
            var o = host.Obj();
            Assert.That(c.OnCallback("OnGetSearchAttrVisible", new object[] { category, o }), Is.True);
            return ((bool)host.Get(o, "genderVisible"), (bool)host.Get(o, "jobVisible"));
        }
        Assert.That(Visible(102), Is.EqualTo((true, false)), "<tab id=\"102\" sortGender=\"true\">");
        Assert.That(Visible(112), Is.EqualTo((false, true)), "<tab id=\"112\" sortJob=\"true\">");
        Assert.That(Visible(300), Is.EqualTo((false, false)), "not a tab of 110000");
        Assert.That(commands, Is.Empty, "answered here, not forwarded");
    }

    /// <summary>CShopCategoryTable's sort tabs on both data sets: the merat market list 110000 and the item design list 99999
    /// (BuildShopTabs(99999): the static tabs; FUN_141b41090 keeps the sort tabs with their sortGender).</summary>
    [Test, GameData]
    public void TheSortTabsKeepTheirGenderAndJobFlags()
    {
        Tables();
        var t = new ShopCategoryTable(packs);
        Assert.That(t.SortFlags(110000, 102), Is.EqualTo((true, false)));
        Assert.That(t.SortFlags(110000, 112), Is.EqualTo((false, true)));
        Assert.That(t.SortFlags(0, 102), Is.EqualTo((false, false)), "FUN_140ec1da0 returns for category 0");
        Assert.That(t.SortFlags(110000, 99), Is.EqualTo((false, false)));
        var design = t.StaticTabs(99999);
        Assert.That(design.Select(x => x.Id), Is.EqualTo(new[] { 0, 60001, 60002, 60003, 60004, 60005, 60006, 60007, 60008, 60009, 60010, 60011 }));
        Assert.That(design.All(x => x.IsSort), Is.True);
        Assert.That(design.Select(x => x.SortGender), Is.EqualTo(Enumerable.Repeat(true, 10).Concat(new[] { false, false })));
        var tables = GameTables.Shared(packs, "en");
        Assert.That(design.Select(x => tables.CategoryName(x.NameId)), Has.All.Not.Empty, "string table 13 names every design category");
    }

    [Test, GameData]
    public void ACategoryAboveTheShopListsIsSearchedNotAskedAsAShopList()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController { Send = sent.Add };
        var (host, _, _) = Load(c, model);
        c.OnCallback("onChangeTab", new object[] { 1 });
        sent.Clear();
        var data = host.Obj(("categoryIndex", 102), ("page", 1), ("gender", 2), ("sort", host.Obj(("sortValue", 1))), ("sortJob", host.Obj(("jobCode", 200))));
        c.OnCallback("onChangeList", new object[] { data });
        c.Tick();
        Assert.That(sent.OfType<MeretMarketTabRequest>(), Is.Empty, "102 is a search category");
        Assert.That(sent.OfType<MeretMarketSearchRequest>().Single().Cond.A, Is.EqualTo(102));
        sent.Clear();
        data = host.Obj(("categoryIndex", 10), ("page", 1), ("gender", 2), ("sort", host.Obj(("sortValue", 1))), ("sortJob", host.Obj(("jobCode", 200))));
        c.OnCallback("onChangeList", new object[] { data });
        c.Tick();
        // ApplySearch returns at IsShopTab before RequestPending: a shop list picked on the page asks nothing here
        Assert.That(sent, Is.Empty, "a shop category is not searched (uimeratmarketdialog.cpp ApplySearch)");
        Assert.That(c.Category, Is.EqualTo(10));
    }

    [Test, GameData]
    public void TheSearchButtonClearsTheConditionSendsTheTabIndexAndShowsTheSearchTab()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController { Send = sent.Add };
        var (host, _, _) = Load(c, model);
        // the designers' entry of the search drop-down (tabIndex 3): OnClickSearchAll -> ApplySearchAll(bAll) -> vfunc_15 sends mode 0x68
        // with SendMeretMarketMode104's trailer = the condition's tab index (uimeratmarketdialog.cpp:936)
        host.Set(host.Get(host.Entity, "m_inputSearchAll"), "text", "chair");
        var drop = host.Get(host.Entity, "m_dropDownSearchAll");
        host.Set(drop, "selectedIndex", 2);
        Assert.That(Ms2.Avm2.Rt.ToNumber(host.Get(host.Invoke(drop, "getItemData", 2), "tabIndex")), Is.EqualTo(3));
        sent.Clear();
        Assert.That(c.OnCallback("onClickSearchAll", new object[] { null }), Is.True);
        Assert.That(c.Tab, Is.EqualTo(8), "changeTabToSearch after every press (uimeratmarketdialog.cpp:4052)");
        c.Tick();
        var s = sent.OfType<MeretMarketSortedSearchRequest>().Last();
        Assert.That((s.Cond.Text, s.Sort, c.SearchTabIndex, c.SearchCurrency), Is.EqualTo(("chair", (byte)3, 3, 1)));
        Assert.That(s.Cond.D, Is.EqualTo(0), "Clear sets the reset byte 0");
    }

    [Test, GameData]
    public void AResaleSendsTheHeldProductsOwnUidAndNothingWithoutIt()
    {
        var (t, model) = Tables();
        int itemId = new[] { 11000000, 34000002, 20000001 }.First(i => t.Items.Get(i) != null);
        var product = new MeratProduct
        {
            Kind = 1, Key = new MeratKey(0, 777),
            Ugc = new MeratUgcProduct { Uid = 555, ItemId = itemId, Price = 100, Title = "chair", SellerName = "maker", User = new MeratUgcUser(0, 1, 2, "", "maker") },
        };
        MeratProduct held = product;
        Func<int, MessageBoxData, bool> answer = null;
        var sent = new List<IOutPacket>();
        var c = new MeratMarketRegisterDialogController
        {
            ResaleKey = new MeratKey(0, 777), Mode = 1, FindProduct = k => k == held?.Key ? held : null, Send = sent.Add,
            ShowTermsBox = (_, _, _, cb) => { answer = cb; return null; },
        };
        var (host, errs, _) = Load(c, model);
        Assert.That(c.IsClosed, Is.False, string.Join("; ", errs));
        var slot = host.Obj(("productOID", "U_777"));
        Assert.That(c.OnCallback("onClickReRegister", new object[] { slot, 0, 7u, "chair", "a chair", false }), Is.True);
        Assert.That(answer, Is.Not.Null, "the terms box");
        answer(0, null);
        // SendMeretMarketMode18 (meratmarketman.cpp:495-504): FindProduct(key of the ugc id) and the product's m_n20
        Assert.That(sent.OfType<MeretMarketResaleRequest>().Single().Product.Product, Is.EqualTo(555));
        sent.Clear();
        held = null;
        answer(0, null);
        Assert.That(sent, Is.Empty, "no held product, no send");
    }

    /// <summary>The "list again" form's item is CreateProductItem's (uimeratmarketregisterdialog.cpp:745): it carries the
    /// product's own design, not the plain item.</summary>
    [Test, GameData]
    public void TheResaleFormShowsTheProductsOwnDesign()
    {
        var (t, model) = Tables();
        int itemId = new[] { 11400003, 11300003, 13100319, 11500003 }.First(i => t.Items.Get(i) is { HasCubeTextureMesh: true });
        var look = new UgcLook { Uid = 7001, Flag30 = 1, Url = "item/ms2/01/11400003/7001.m2u" };
        var product = new MeratProduct
        {
            Kind = 1, Key = new MeratKey(0, 777),
            Ugc = new MeratUgcProduct { Uid = 555, ItemId = itemId, Price = 100, Title = "shirt", SellerName = "maker", User = new MeratUgcUser(0, 1, 2, "", "maker"), Look = look },
        };
        var c = new MeratMarketRegisterDialogController { ResaleKey = product.Key, Mode = 1, FindProduct = k => k == product.Key ? product : null };
        var (_, errs, _) = Load(c, model);
        Assert.That(c.IsClosed, Is.False, string.Join("; ", errs));
        Assert.That(c.Selected?.Data.Id, Is.EqualTo(itemId));
        Assert.That(c.Selected.Record?.Ugc, Is.SameAs(look));
        Assert.That(c.Selected.Rarity, Is.EqualTo(MeratProductTooltip.CreateItem(model, product).Rarity), "GetItemGrade");
    }

    [Test, GameData]
    public void TheBlueprintListResetsAndClosingForgetsThePreview()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var notices = new List<string>();
        long now = 1000;
        var c = new BlueprintMarketDialogController { Send = sent.Add, Notice = notices.Add, Clock = () => now, PreviewCooldownMs = () => 5000 };
        var (host, _, _) = Load(c, model);
        c.Tick();
        // vfunc_28 onChangeList: ChangeList(data, false), whatever the movie passes second
        c.OnCallback("onChangeList", new object[] { host.Invoke(host.Entity, "getSearchData"), true });
        Assert.That(c.Reset, Is.False);
        c.Preview(Blueprint(1));
        Assert.That(sent.OfType<BlueprintPreviewRequest>().Count(), Is.EqualTo(1));
        // vfunc_26 (@0x140bbab60) clears the held preview id and time with the dialog
        c.Close();
        Assert.That(notices, Is.Empty);
        sent.Clear();
        c.Preview(Blueprint(1));
        Assert.That(notices, Is.Empty, "the preview of a closed dialog is forgotten");
        Assert.That(sent.OfType<BlueprintPreviewRequest>().Count(), Is.EqualTo(1));
    }

    // ---- the held products, the register checks, the blueprint search ----------------------------------------------

    static MeratProduct Held(long key, long uid, int category, long lookUid = 0, long musicItem = 0, byte state = 2) => new()
    {
        Kind = 1,
        Key = new MeratKey(0, key),
        Ugc = new MeratUgcProduct
        {
            Uid = uid, ItemId = 11000000, CategoryId = category, Title = "t", SellerName = "maker", State = state,
            Look = lookUid != 0 ? new UgcLook { Uid = lookUid } : null,
            Music = musicItem != 0 ? new MeratMusicNote(musicItem, 1, 0, "", "song", "", 0, 0, 0, "") : null,
        },
    };

    static MeretMarketBrowse Answer(byte mode, params MeratProduct[] products)
    {
        var b = new MeretMarketBrowse { Mode = mode };
        b.Products.AddRange(products);
        return b;
    }

    /// <summary>CMeratMarketMan's held products: 0x0b replaces the list, 0x0d adds and announces a new key, 0x0e removes the key
    /// only for its uid, 0x15 changes the state and announces it; FindProductByDesignUid / FindProductByMusicUid
    /// (meratmarketman.cpp:769/783) find by the look uid and the music block's item uid.</summary>
    [Test]
    public void TheHeldProductsFollowTheSellersAnswers()
    {
        var h = new MeratHeldProducts();
        h.Apply(Answer(0x0b, Held(1, 10, 100, lookUid: 55), Held(2, 20, 400, musicItem: 99)));
        Assert.That((h.Count, h.DesignCount(false)), Is.EqualTo((2, 1)));
        Assert.That(h.FindByDesignUid(55)?.Key.UgcId, Is.EqualTo(1));
        Assert.That(h.FindByMusicUid(99)?.Key.UgcId, Is.EqualTo(2));
        Assert.That(h.FindByMusicUid(55), Is.Null, "a design is not a music product");
        var registered = new List<long>();
        var changed = new List<long>();
        h.Registered += p => registered.Add(p.Key.UgcId);
        h.StateChanged += p => changed.Add(p.Key.UgcId);
        h.Apply(Answer(0x0d, Held(3, 30, 100, lookUid: 56)));
        h.Apply(Answer(0x0d, Held(3, 30, 100, lookUid: 56)));
        Assert.That(registered, Is.EqualTo(new long[] { 3 }), "a held key is not announced again");
        h.Apply(new MeretMarketBrowse { Mode = 0x0e, Key = new MeratKey(0, 3), Uid = 31 });
        Assert.That(h.Count, Is.EqualTo(3), "another uid keeps the product");
        h.Apply(new MeretMarketBrowse { Mode = 0x0e, Key = new MeratKey(0, 3), Uid = 30 });
        Assert.That(h.Count, Is.EqualTo(2));
        h.Apply(new MeretMarketBrowse { Mode = 0x15, Key = new MeratKey(0, 1), State = 4, SaleKind = 2, Time = 77 });
        Assert.That((h.Find(new MeratKey(0, 1)).Ugc.State, h.Find(new MeratKey(0, 1)).Ugc.SaleEnd), Is.EqualTo(((byte)4, 77L)));
        Assert.That(changed, Is.EqualTo(new long[] { 1 }));
        h.Apply(Answer(0x0b));
        Assert.That(h.Count, Is.EqualTo(0));
    }

    /// <summary>OnBookMarkList clears and adds, OnBookMarkAdded skips a held id, OnBookMarkRemoved drops it; AddBookMark keeps at most 16
    /// (meratmarketman.cpp:1002-1023).</summary>
    [Test]
    public void TheHeldBookmarksStopAtSixteen()
    {
        var h = new MeratHeldProducts();
        var list = new MeretMarketBrowse { Mode = 0x16, BookMarks = new() };
        for (int i = 1; i <= 17; i++) list.BookMarks.Add(new MeratBookMark(0, i, "s" + i, ""));
        h.Apply(list);
        Assert.That(h.BookMarkCount, Is.EqualTo(16));
        Assert.That(h.HasBookMark(17), Is.False);
        h.Apply(new MeretMarketBrowse { Mode = 0x18, Id = 3 });
        Assert.That(h.BookMarkCount, Is.EqualTo(15));
        h.Apply(new MeretMarketBrowse { Mode = 0x17, BookMarks = new() { new MeratBookMark(0, 5, "s5", "") } });
        Assert.That(h.BookMarkCount, Is.EqualTo(15), "a held id is not added twice");
        h.Apply(new MeretMarketBrowse { Mode = 0x17, BookMarks = new() { new MeratBookMark(0, 3, "s3", "") } });
        Assert.That(h.BookMarkCount, Is.EqualTo(16));
    }

    /// <summary>BuildSellerRow (@0x1412ef960): each saved seller has a row of its own with its id, the caption with its name and its picture;
    /// a click asks for that seller's products, and a picture that arrives later goes to its row.</summary>
    [Test, GameData]
    public void EverySavedSellerHasARowWithItsId()
    {
        var (tables, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController { OpenTab = 5, Send = sent.Add, ProfileImagePath = (id, key) => $"{key}/{id}.png" };
        var (host, errs, _) = Load(c, model);
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x16, BookMarks = new() { new MeratBookMark(0, 5, "first", "a"), new MeratBookMark(0, 6, "second", "b") } });
        c.UpdateSellerList();
        object list = host.Get(c.Page(5), "m_sellerList"), rows = host.Get(list, "dataProvider");
        Assert.That(StreamerRig.Fields(host, rows, "charSN", "name", "imgpath"), Is.EqualTo(new[] { "5", "first", "a/5.png", "6", "second", "b/6.png" }));
        Assert.That(StreamerRig.Fields(host, rows, "tooltip"), Is.EqualTo(new[] { "first", "second" }.Select(n => Ms2.Quest.ClientFormat.Format(tables.Common(0x9de), n))));
        sent.Clear();
        host.Set(list, "selectedIndex", 1);
        StreamerRig.Tick(host);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new MeretMarketIdRequest(0x19, 6) }));
        c.OnProfileImage(6, "later.png");
        Assert.That(new[] { 0, 1 }.Select(i => Rt.ToString(host.Get(host.Invoke(list, "getRendererAt", i), "profile"))), Is.EqualTo(new[] { "a/5.png", "later.png" }));
        Assert.That(errs, Is.Empty);
    }

    /// <summary>GetRegisteredDesignCount, FUN_1406a50b0 (meratmarketbasketinfo.cpp:2355): only the designs on sale (state 2)
    /// count toward the register fee; a pending, expired or sold design and a music score do not.</summary>
    [Test]
    public void TheRegisterFeeCountsOnlyTheDesignsOnSale()
    {
        var h = new MeratHeldProducts();
        h.Apply(Answer(0x0b, Held(1, 10, 100, lookUid: 55), Held(2, 20, 100, lookUid: 56, state: 1), Held(3, 30, 100, lookUid: 57, state: 3),
            Held(4, 40, 100, lookUid: 58, state: 4), Held(5, 50, 400, musicItem: 99)));
        Assert.That((h.Count, h.DesignCount(false)), Is.EqualTo((5, 1)));
        Assert.That(h.DesignCount(true), Is.EqualTo(2), "in the China region the pending one counts too");
        Assert.That(MeratHeldProducts.RegisterFee(h.DesignCount(false), "KR"), Is.EqualTo(30));
    }

    /// <summary>calcMarketRegisterFee of the data's Lua (luautil.cpp:563-578): the expected fees are the GMS2 chunk run in Lua 5.1
    /// for the counts -1, 0, 1, 2, 8, 9 and 40 (the KMS chunk gives the same for KR and CN).</summary>
    [TestCase("KR", new long[] { 100, 0, 30, 50, 50, 100, 100 })]
    [TestCase("NA", new long[] { 390, 190, 290, 390, 390, 390, 390 })]
    [TestCase("JP", new long[] { 110, 0, 30, 60, 60, 110, 110 })]
    [TestCase("CN", new long[] { 300, 0, 120, 200, 200, 300, 300 })]
    [TestCase("TW", new long[] { 100, 0, 30, 50, 50, 100, 100 })]
    public void TheRegisterFeeIsTheLuaFeeOfTheLocale(string locale, long[] fees)
    {
        Assert.That(new[] { -1, 0, 1, 2, 8, 9, 40 }.Select(n => MeratHeldProducts.RegisterFee(n, locale)), Is.EqualTo(fees));
    }

    /// <summary>calcMarketSellPriceMinMaxMusicScore of the data's Lua (luautil.cpp:581-597): KR (15, 0), CN (100, 0), nothing (read as
    /// (0, 0)) for the other locales of the GMS2 chunk.</summary>
    [Test]
    public void TheScorePriceBoundsAreTheLuaBoundsOfTheLocale()
    {
        Assert.That(new[] { "KR", "CN", "NA", "JP", "TW" }.Select(MeratHeldProducts.ScoreSellPriceBounds),
            Is.EqualTo(new (long, long)[] { (15, 0), (100, 0), (0, 0), (0, 0), (0, 0) }));
    }

    /// <summary>The data's locale picks the Lua's branch: the KR data asks 30 for the second design and keeps a score at 15 or more,
    /// the NA data asks 290 and keeps a score at the UGCShopSellMinPrice constant (GetSellPriceRange, meratmarketbasketinfo.cpp:2466-2480).</summary>
    [Test, GameData]
    public void TheRegisterDialogUsesTheDataLocaleForTheScoreBoundsAndTheFee()
    {
        var (t, model) = Tables();
        var item = Ms2.Ui.Items.Item.Create(new Ms2.Ui.Items.ItemData { Id = 35000001, Type = 0xc }, 0);
        item.Uid = 8;
        var (c, _, _, _) = Register(model, item, _ => { });
        long min = c.SellPriceRange(item.Data).Min;
        if (t.Locale == "NA")
        {
            Assert.That(min, Is.EqualTo(Math.Max(0, t.UgcShopSellMinPrice)), "the NA script has no score bounds: the constant stays");
            Assert.That(MeratHeldProducts.RegisterFee(1, t.Locale), Is.EqualTo(290));
        }
        else if (t.Locale == "CN")
        {
            Assert.That(min, Is.EqualTo(100));
            Assert.That(MeratHeldProducts.RegisterFee(1, t.Locale), Is.EqualTo(120));
        }
        else
        {
            Assert.That(t.Locale, Is.EqualTo("KR"));
            Assert.That(min, Is.EqualTo(15));
            Assert.That(MeratHeldProducts.RegisterFee(1, t.Locale), Is.EqualTo(30));
        }
    }

    /// <summary>IsAlreadyListed (@0x141319f10): a design by its ugc uid, a written score by its item uid; an empty score is never
    /// listed.</summary>
    [Test]
    public void AnItemIsListedByItsDesignOrItsWrittenScore()
    {
        var h = new MeratHeldProducts();
        h.Apply(Answer(0x0b, Held(1, 10, 100, lookUid: 55), Held(2, 20, 400, musicItem: 99)));
        var design = Ms2.Ui.Items.Item.Create(new Ms2.Ui.Items.ItemData { Id = 11000000, Type = 0x16 }, 0);
        design.Record = new EquipItem { Ugc = new UgcLook { Uid = 55 } };
        Assert.That(h.IsListed(design), Is.True);
        design.Record.Ugc.Uid = 54;
        Assert.That(h.IsListed(design), Is.False);
        var score = Ms2.Ui.Items.Item.Create(new Ms2.Ui.Items.ItemData { Id = 35000001, Type = 0xc }, 0);
        score.Uid = 99;
        score.Record = new EquipItem { HasMusic = true, MusicWriter = "me" };
        Assert.That(h.IsListed(score), Is.True);
        score.Record.MusicWriter = "";
        Assert.That(h.IsListed(score), Is.False, "an empty score");
    }

    static (MeratMarketRegisterDialogController, List<MessageBoxData>, List<IOutPacket>, Func<Func<int, MessageBoxData, bool>>) Register(
        UiModel model, Ms2.Ui.Items.Item item, Action<MeratMarketRegisterDialogController> setup = null)
    {
        var boxes = new List<MessageBoxData>();
        var sent = new List<IOutPacket>();
        Func<int, MessageBoxData, bool> terms = null;
        var c = new MeratMarketRegisterDialogController
        {
            Candidates = () => new[] { item }, ShowData = boxes.Add, Send = sent.Add, PlaySound = _ => { },
            ShowTermsBox = (_, _, _, cb) => { terms = cb; return null; },
        };
        setup?.Invoke(c);
        var (_, errs, _) = Load(c, model);
        Assert.That(c.IsClosed, Is.False, string.Join("; ", errs));
        return (c, boxes, sent, () => terms);
    }

    static object[] RegisterArgs(MeratMarketRegisterDialogController c, long uid) =>
        new object[] { c.Host.Obj(("itemGUID", uid.ToString())), 0, 7u, "chair", "a chair", false };

    /// <summary>OnClickRegister's FUN_140ebc4a0 (uimeratmarketregisterdialog.cpp:~970): at 100 held products the notice
    /// BlockFormat(0xa29, 100) and nothing more; below it the terms box. A registered listing raises guide trigger 5.</summary>
    [Test, GameData]
    public void TheHundredthProductIsRefusedWithTheCapNotice()
    {
        var (t, model) = Tables();
        var item = Ms2.Ui.Items.Item.Create(new Ms2.Ui.Items.ItemData { Id = 11000000, Type = 0x16 }, 0);
        item.Uid = 7;
        int count = 100;
        var guides = new List<int>();
        var (c, boxes, sent, terms) = Register(model, item, r => { r.ProductCount = () => count; r.GuideTrigger = guides.Add; });
        Assert.That(c.OnCallback("onClickRegister", RegisterArgs(c, 7)), Is.True);
        Assert.That(boxes.Select(b => b.Msg), Is.EqualTo(new[] { Ms2.Quest.ClientFormat.Format(t.Common(0xa29) ?? "", 100) }));
        Assert.That(terms(), Is.Null);
        count = 99;
        boxes.Clear();
        c.OnCallback("onClickRegister", RegisterArgs(c, 7));
        Assert.That(boxes, Is.Empty);
        Assert.That(terms(), Is.Not.Null);
        terms()(0, null);
        Assert.That(sent.OfType<MeretMarketAddProductRequest>().Count(), Is.EqualTo(1));
        Assert.That(guides, Is.EqualTo(new[] { 5 }));
    }

    /// <summary>SendRegisterRequest's fee check: a fee that changed since it was shown asks to refresh it
    /// (s_ugc_itemedit_error_check_register_fee) and sends nothing; the box's OK runs OnForceUpdateFeeMsgBox (@0x141319180).</summary>
    [Test, GameData]
    public void AChangedFeeAsksToRefreshItAndSendsNothing()
    {
        var (_, model) = Tables();
        var item = Ms2.Ui.Items.Item.Create(new Ms2.Ui.Items.ItemData { Id = 11000000, Type = 0x16 }, 0);
        item.Uid = 7;
        long fee = 30;
        var (c, boxes, sent, terms) = Register(model, item, r => r.Fee = _ => fee);
        c.OnCallback("onChangeSelectedIndex", new object[] { 0, false, c.Host.Obj() });
        c.OnCallback("onClickRegister", RegisterArgs(c, 7));
        fee = 50;
        terms()(0, null);
        Assert.That(sent, Is.Empty);
        var box = boxes.Single();
        Assert.That(box.HasCallback, Is.True);
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That(c.IsClosed, Is.False);
    }

    /// <summary>OnChangeSelectedIndex (@0x14131c570): the selection plays Market_ItemChoice and changes the fee even when the movie
    /// passes no object; GetSellPriceRange gives a score the script's lowest price (KR) or the constant, a design its table row's.</summary>
    [Test, GameData]
    public void ASelectionWithoutAnObjectStillPlaysTheSoundAndTheScoreKeepsItsLowestPrice()
    {
        var (t, model) = Tables();
        var item = Ms2.Ui.Items.Item.Create(new Ms2.Ui.Items.ItemData { Id = 35000001, Type = 0xc }, 0);
        item.Uid = 8;
        var sounds = new List<string>();
        var (c, _, _, _) = Register(model, item, r => r.PlaySound = sounds.Add);
        Assert.That(c.OnCallback("onChangeSelectedIndex", new object[] { 0, false, Undefined.Value }), Is.True);
        Assert.That(c.Selected, Is.SameAs(item));
        Assert.That(sounds, Is.EqualTo(new[] { "Market_ItemChoice" }));
        Assert.That(c.SellPriceRange(item.Data).Min, Is.EqualTo(t.Locale == "KR" ? 15 : t.Locale == "CN" ? 100 : Math.Max(0, t.UgcShopSellMinPrice)));
        var row = t.UgcDesigns.All.FirstOrDefault(r => r.MarketMinPrice > 0);
        if (row != null)
        {
            var (min, max) = c.SellPriceRange(new Ms2.Ui.Items.ItemData { Id = row.ItemId, Type = 0x16 });
            Assert.That(min, Is.EqualTo(row.MarketMinPrice));
            Assert.That(max, Is.GreaterThanOrEqualTo(min));
        }
        Assert.That(c.Key(true), Is.True, "Tab goes to onProcessKey");
        Assert.That(c.Key(false), Is.False, "only Tab");
    }

    /// <summary>The resale form: the tags are m_str200 up to its last ','; a resale does not raise the guide trigger, and
    /// Close (vfunc_67) puts the mode and key back to a new listing.</summary>
    [Test, GameData]
    public void TheResaleTagsDropTheNameAndCloseForgetsTheResale()
    {
        Assert.That(MeratMarketRegisterDialogController.TagsHead("red,chair,My Chair"), Is.EqualTo("red,chair"));
        Assert.That(MeratMarketRegisterDialogController.TagsHead("My Chair"), Is.EqualTo(""));
        Assert.That(MeratMarketRegisterDialogController.TagsHead(null), Is.EqualTo(""));
        var (t, model) = Tables();
        int itemId = new[] { 11000000, 34000002, 20000001 }.First(i => t.Items.Get(i) != null);
        var product = new MeratProduct
        {
            Kind = 1, Key = new MeratKey(0, 777),
            Ugc = new MeratUgcProduct { Uid = 555, ItemId = itemId, Price = 100, Title = "a,b,chair", SellerName = "maker", User = new MeratUgcUser(0, 1, 2, "", "maker") },
        };
        var guides = new List<int>();
        Func<int, MessageBoxData, bool> answer = null;
        var sent = new List<IOutPacket>();
        var c = new MeratMarketRegisterDialogController
        {
            ResaleKey = new MeratKey(0, 777), Mode = 1, FindProduct = k => k == product.Key ? product : null, Send = sent.Add,
            GuideTrigger = guides.Add, ShowTermsBox = (_, _, _, cb) => { answer = cb; return null; },
        };
        var (host, errs, _) = Load(c, model);
        Assert.That(c.IsClosed, Is.False, string.Join("; ", errs));
        c.OnCallback("onClickReRegister", new object[] { host.Obj(("productOID", "U_777")), 0, 7u, "chair", "a chair", false });
        answer(0, null);
        Assert.That(sent.OfType<MeretMarketResaleRequest>().Count(), Is.EqualTo(1));
        Assert.That(guides, Is.Empty);
        c.Close();
        Assert.That((c.Mode, c.ResaleKey), Is.EqualTo((0, new MeratKey(0, 0))));
    }

    /// <summary>onClickBookMark (uimeratmarketdialog.cpp:836-846): at 16 bookmarks the notice BlockFormat(0xa1e, 16) instead of the
    /// bookmark flow.</summary>
    [Test, GameData]
    public void ASeventeenthBookmarkShowsTheCapNotice()
    {
        var (t, model) = Tables();
        int count = 16;
        var boxes = new List<MessageBoxData>();
        var commands = new List<string>();
        var c = new MeratMarketDialogController { BookMarkCount = () => count, ShowData = boxes.Add, Command = (n, _) => commands.Add(n) };
        Load(c, model);
        Assert.That(c.OnCallback("onClickBookMark", new object[] { 1 }), Is.True);
        Assert.That(boxes.Select(b => b.Msg), Is.EqualTo(new[] { Ms2.Quest.ClientFormat.Format(t.Common(0xa1e) ?? "", 16) }));
        Assert.That(commands, Does.Not.Contain("onClickBookMark"));
        count = 15;
        c.OnCallback("onClickBookMark", new object[] { 1 });
        Assert.That(commands, Does.Contain("onClickBookMark"));
    }

    /// <summary>OnChangeTab (@0x1412fdf30, uimeratmarketdialog.cpp:3482-3489): leaving the event tab when the event is over hides
    /// the tab and clears m_2f2; BuildTabs sets it when it adds the tab.</summary>
    [Test, GameData]
    public void LeavingAnEndedEventTabClearsTheEventFlag()
    {
        var (_, model) = Tables();
        var c = new MeratMarketDialogController();
        c.Held.Apply(Answer(0x67, Ad(500)));
        Load(c, model);
        Assert.That(c.LimitedShown, Is.True);
        c.OnCallback("onChangeTab", new object[] { 7 });
        c.OnCallback("onChangeTab", new object[] { 0 });
        Assert.That(c.LimitedShown, Is.True, "the event still runs");
        c.OnCallback("onChangeTab", new object[] { 7 });
        Assert.That((c.Held.AdProducts.Count, c.Held.AdFlags), Is.EqualTo((0, 2)), "a loaded limited tab asks for the ads again");
        Assert.That(c.HasEventTab(), Is.True, "the shown tab holds while its answer is out");
        c.Held.Apply(Answer(0x67));
        c.OnCallback("onChangeTab", new object[] { 0 });
        Assert.That(c.LimitedShown, Is.False);
    }

    /// <summary>A premium ad product every job may buy, on sale without dates.</summary>
    static MeratProduct Ad(int id, Action<MeratPremiumProduct> set = null)
    {
        var p = new MeratPremiumProduct { Id = id, JobFlags = 0xfff };
        set?.Invoke(p);
        return new MeratProduct { Kind = 0, Key = new MeratKey(0, id), Premium = p };
    }

    /// <summary>vfunc_65 (@0x1412ec7d0, uimeratmarketdialog.cpp:1157-1178): the open asks for the sale settings (0x6b), the bookmarks
    /// (0x16) and the ads of flag 2 (0x67, SendMeretMarketMode103 drops the held ads first).</summary>
    [Test]
    public void TheOpenAsksForTheSettingsTheBookmarksAndTheAds()
    {
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController { Send = sent.Add };
        c.Held.Apply(Answer(0x67, Ad(500)));
        c.Open();
        Assert.That(sent.OfType<MeretMarketModeRequest>().Select(m => m.Mode), Is.EqualTo(new byte[] { 0x6b, 0x16, 0x67 }));
        Assert.That((c.Held.AdProducts.Count, c.Held.AdFlags), Is.EqualTo((0, 2)));
    }

    /// <summary>A GMS2 server has no case for the MeretMarket modes 0x6b and 0x67: the open asks for the bookmarks only and keeps the
    /// held ads, and the limited tab sends no 0x67 either.</summary>
    [Test]
    public void TheGms2OpenAsksForTheBookmarksOnly()
    {
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController { Send = sent.Add, Gms2 = true };
        c.Held.Apply(Answer(0x67, Ad(500)));
        c.Open();
        Assert.That(sent.OfType<MeretMarketModeRequest>().Select(m => m.Mode), Is.EqualTo(new byte[] { 0x16 }));
        Assert.That((c.Held.AdProducts.Count, c.Held.AdFlags), Is.EqualTo((1, 0)));
    }

    /// <summary>vfunc_65 (uimeratmarketdialog.cpp:1157-1178) runs before the movie loads: its 0x67 request drops the ads of an earlier
    /// answer, so BuildTabs adds no limited tab, and the new answer appends it (RefreshLimitedTab). Loading first would build the tab
    /// from the old ads, and the open's reset of m_2f1 would let the answer append a second one.</summary>
    [Test, GameData]
    public void TheOpenBeforeTheLoadBuildsNoLimitedTabFromEarlierAds()
    {
        var (_, model) = Tables();
        var early = new MeratMarketDialogController();
        early.Held.Apply(Answer(0x67, Ad(500)));
        Load(early, model);
        Assert.That(early.LimitedShown, Is.True, "held ads at the load build the limited tab");

        var c = new MeratMarketDialogController();
        c.Held.Apply(Answer(0x67, Ad(500)));
        c.Held.AdProductsArrived += flags => { if ((flags & 2) != 0) c.RefreshLimitedTab(c.Held.AdProducts.Count == 0); };
        c.Open();
        var (_, errs, tick) = Load(c, model);
        Assert.That(errs, Is.Empty);
        Assert.That(c.LimitedShown, Is.False, "the open dropped the earlier ads before the load");
        c.Held.Apply(Answer(0x67, Ad(501)));
        for (int i = 0; i < 5; i++) tick();
        Assert.That(errs, Is.Empty);
        Assert.That(c.LimitedShown, Is.True, "the answer appends the limited tab");
    }

    /// <summary>BuildTabs (uimeratmarketdialog.cpp:3139) adds the limited tab only when HasEventTab (@0x14130b490, :5748-5771) finds an
    /// ad product; RefreshLimitedTab (@0x14130ce70, :6049), on the 0x67 answer of flag 2, appends it to the open market and opens it
    /// when it is the asked tab with a limited product (DefaultTab @0x14130abd0).</summary>
    [Test, GameData]
    public void TheAdAnswerAppendsTheLimitedTabToTheOpenMarket()
    {
        var (t, model) = Tables();
        var c = new MeratMarketDialogController { OpenTab = 7 };
        var (_, errs, tick) = Load(c, model);
        Assert.That(errs, Is.Empty);
        Assert.That(c.LimitedShown, Is.False, "no ads: no limited tab");
        Assert.That(c.Tab, Is.Not.EqualTo(7), "the asked limited tab needs a limited product");
        c.Held.RequestAds(2);
        c.Held.AdProductsArrived += flags => { if ((flags & 2) != 0) c.RefreshLimitedTab(c.Held.AdProducts.Count == 0); };
        int other = OtherItem(t);
        c.Held.Apply(Answer(0x67, Ad(500, p => p.LimitProducts.Add(new MeratPremiumProduct { ItemId = other }))));
        for (int i = 0; i < 5; i++) tick();
        Assert.That(errs, Is.Empty);
        Assert.That(c.LimitedShown, Is.True);
        Assert.That(c.Tab, Is.EqualTo(7));
    }

    /// <summary>TabFromName (@0x14130a270, uimeratmarketdialog.cpp:5455) compares the event's tab name without case; a name it does not know is 9.</summary>
    [Test]
    public void TheOpenTabEventNamesMapToTheirTabs()
    {
        var names = new (string, int)[]
        {
            ("designers", 3), ("BLUE", 1), ("Premium", 1), ("red", 2), ("Limited", 7), ("MYSHOP", 4), ("bookmark", 5), ("home", 0), ("Search", 8),
            ("", 9), ("blue ", 9), ("other", 9),
        };
        foreach (var (n, tab) in names) Assert.That(MeratMarketDialogController.TabFromName(n), Is.EqualTo(tab), n);
        Assert.That(MeratMarketDialogController.TabFromName(null), Is.EqualTo(9));
    }

    /// <summary>DefaultTab (@0x14130abd0, uimeratmarketdialog.cpp:5603) opens the tab a running MeratMarketOpenTab event names ahead of the
    /// asked tab; a name it does not know falls back to the asked tab; the limited tab needs a limited product.</summary>
    [Test, GameData]
    public void TheOpenTabEventPicksTheMarketsFirstTab()
    {
        var (_, model) = Tables();
        var c = new MeratMarketDialogController { OpenTab = 5, EventTab = () => "bookmark" };
        var (_, errs, _) = Load(c, model);
        Assert.That(errs, Is.Empty);
        Assert.That(c.Tab, Is.EqualTo(5), "the event's tab");

        var c2 = new MeratMarketDialogController { OpenTab = 5, EventTab = () => "red" };
        Load(c2, model);
        Assert.That(c2.Tab, Is.EqualTo(2), "the event beats the asked tab");

        var c3 = new MeratMarketDialogController { OpenTab = 5, EventTab = () => "nonsense" };
        Load(c3, model);
        Assert.That(c3.Tab, Is.EqualTo(5), "an unknown name leaves the asked tab");

        var c4 = new MeratMarketDialogController { OpenTab = 5, EventTab = () => "limited" };
        Load(c4, model);
        var home = new MeratMarketDialogController { OpenTab = 0 };
        Load(home, model);
        Assert.That(c4.Tab, Is.EqualTo(home.Tab).And.Not.EqualTo(7), "no limited product: ResolveTab(0), the home tab");
    }

    /// <summary>An empty answer skips the refresh (OnAdProducts passes m_270.IsEmpty()), and an ad the buyer cannot take adds no tab.</summary>
    [Test, GameData]
    public void AnAdTheBuyerCannotTakeAddsNoLimitedTab()
    {
        var (_, model) = Tables();
        var c = new MeratMarketDialogController { Buyer = new MeratBuyer { JobGroup = () => 10 } };
        Load(c, model);
        c.Held.Apply(Answer(0x67, Ad(500, p => p.JobFlags = 1)));
        c.RefreshLimitedTab(false);
        Assert.That(c.LimitedShown, Is.False);
        c.Held.Apply(Answer(0x67, Ad(501, p => p.FlagF0 = true)));
        Assert.That(c.HasEventTab(), Is.True, "m_bf0 skips the buyer checks of the loose test");
    }

    /// <summary>OnChangeTab (uimeratmarketdialog.cpp:3497-3501): leaving my shop sets the seller state 0 (SetSellerState
    /// meratmarketman.cpp:963) and refreshes the shop.</summary>
    [Test, GameData]
    public void LeavingMyShopClearsTheSellerState()
    {
        var (_, model) = Tables();
        var c = new MeratMarketDialogController();
        c.Held.SetSellerState(1);
        Load(c, model);
        c.OnCallback("onChangeTab", new object[] { 4 });
        Assert.That(c.Held.SellerState, Is.EqualTo(1), "my shop keeps it");
        c.OnCallback("onChangeTab", new object[] { 0 });
        Assert.That(c.Held.SellerState, Is.EqualTo(0));
    }

    /// <summary>OnAdProducts (@0x140d5c2f0, meratmarketman.cpp:2129-2181) keeps the premium ads only, hands the dialog the flags and clears
    /// them; OnSaleNoticeTimes (@0x140d5de90, :2454-2466) keeps the sales total and writes the sale end into every held product.</summary>
    [Test]
    public void TheHeldAdsAndSaleNoticeFollowTheAnswers()
    {
        var h = new MeratHeldProducts();
        var flags = new List<int>();
        h.AdProductsArrived += flags.Add;
        h.RequestAds(2);
        h.Apply(Answer(0x67, Ad(500), Held(1, 10, 100), Ad(501)));
        Assert.That(h.AdProducts.Select(p => p.Premium.Id), Is.EqualTo(new[] { 500, 501 }));
        Assert.That((flags.Single(), h.AdFlags), Is.EqualTo((2, 0)));
        h.Apply(Answer(0x0b, Held(1, 10, 100), Held(2, 20, 400)));
        h.Apply(new MeretMarketBrowse { Mode = 0x1a, SalesTotal = 900, SaleEnd = 1234 });
        Assert.That(h.SalesTotal, Is.EqualTo(900));
        Assert.That(h.Find(new MeratKey(0, 1)).Ugc.Time88, Is.EqualTo(1234));
        Assert.That(h.Find(new MeratKey(0, 2)).Ugc.Time88, Is.EqualTo(1234));
        h.Clear();
        Assert.That((h.AdProducts.Count, h.SellerState), Is.EqualTo((0, 0)));
    }

    /// <summary>IsProductAvailable (@0x140d5b4c0, meratmarketman.cpp:2909) and IsLevelAllowed (@0x140ebfc70, uimeratmarketcommon.cpp:832).</summary>
    [Test]
    public void TheAdProductChecksFollowTheClient()
    {
        var buyer = new MeratBuyer { Level = () => 30, LevelCap = () => 70, JobGroup = () => 10, ServerTime = () => 1000 };
        bool Avail(bool strict, Action<MeratPremiumProduct> set) => MeratProductRules.IsAvailable(Ad(1, set), strict, buyer);
        Assert.That(Avail(true, _ => { }), Is.True);
        Assert.That(Avail(false, p => p.Flag108 = true), Is.False, "hidden");
        Assert.That(Avail(true, p => p.MinLevel = 40), Is.False);
        Assert.That(Avail(false, p => { p.MinLevel = 40; p.FlagF0 = true; }), Is.True, "m_bf0 skips the buyer checks when loose");
        Assert.That(Avail(true, p => p.JobFlags = 1), Is.False, "the knight bit is 2");
        Assert.That(Avail(true, p => p.AchievementId = 5), Is.False, "the achievement is not started");
        Assert.That(Avail(true, p => { p.StartDate = 2000; p.EndDate = 3000; }), Is.False, "not on sale yet");
        Assert.That(Avail(false, p => { p.StartDate = 2000; p.EndDate = 3000; p.BuyLimitReset = 1; }), Is.True, "a loose check with a limit reset");
        Assert.That(Avail(false, p => { p.StartDate = 2000; p.EndDate = 3000; p.BuyLimitReset = 99; }), Is.False);
        Assert.That(Avail(true, p => { p.Type = 3; p.LimitCount = 5; p.SoldCount = 5; }), Is.False, "sold out");
        Assert.That(Avail(true, p => { p.StartDate = 500; p.EndDate = 900; p.EventStart = 900; p.EventEnd = 2000; p.BuyLimitReset = 1; }), Is.False,
            "the strict check refuses a product off sale");
        Assert.That(MeratProductRules.IsLevelAllowed(80, new MeratPremiumProduct { MinLevel = 10 }, 70), Is.False, "0 is the level cap");
        Assert.That(MeratProductRules.IsLevelAllowed(0, new MeratPremiumProduct { MinLevel = 10 }, 70), Is.True);
    }

    /// <summary>ShowSearchResult (@0x140bbb5c0): a text search titles the sort list $s_meratmarket_search_category, and its first page
    /// at FUN_1406a3ea0's limit (the group of fifteen pages of eight rows: 120) asks to narrow the search.</summary>
    [Test, GameData]
    public void ATextSearchAtTheLimitAsksToNarrowIt()
    {
        var (_, model) = Tables();
        var boxes = new List<MessageBoxData>();
        var c = new BlueprintMarketDialogController { ShowData = boxes.Add };
        var (host, _, _) = Load(c, model);
        c.Tick();
        Assert.That(c.SearchLimit, Is.EqualTo(120));
        c.SearchText("chair");
        c.Tick();
        var answer = new MeretMarketBrowse { Mode = 0x1c, Page = 1, Total = 119, Count = 1, PerPage = 8 };
        answer.Products.Add(Blueprint(1));
        BlueprintAnswer(c, answer);
        Assert.That(boxes, Is.Empty);
        Assert.That(Rt.ToString(host.Get(host.Child("m_sort"), "title")), Is.EqualTo("$s_meratmarket_search_category"));
        answer.Total = 120;
        BlueprintAnswer(c, answer);
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(boxes[0].HasCallback, Is.True);
    }

    /// <summary>vfunc_13 (@0x140bbad70): Enter searches only while the search input has the focus.</summary>
    [Test, GameData]
    public void EnterSearchesOnlyFromTheFocusedInput()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new BlueprintMarketDialogController { Send = sent.Add };
        var (host, _, _) = Load(c, model);
        c.Tick();
        sent.Clear();
        var input = host.Child("m_inputSearch");
        host.Set(input, "focused", 0);
        Assert.That(c.EnterKey(), Is.False);
        host.Set(input, "focused", 1);
        Assert.That(c.EnterKey(), Is.True);
        c.Tick();
        Assert.That(sent.OfType<MeretMarketSearchRequest>().Count(), Is.EqualTo(1));
    }

    /// <summary>Preview (@0x140bbc870): the cool-down is the server's (OnGvg kind 34, seconds x 1000), and an open home info dialog
    /// takes the product's name and seller before the blueprint is asked.</summary>
    [Test, GameData]
    public void ThePreviewTellsTheHomeInfoTheNameAndSeller()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var info = new List<(string, string)>();
        long now = 1000, cooldown = 0;
        var c = new BlueprintMarketDialogController { Send = sent.Add, Clock = () => now, PreviewCooldownMs = () => cooldown, HomeItemInfo = (n, s) => info.Add((n, s)) };
        Load(c, model);
        c.Preview(Blueprint(1));
        Assert.That(info.Single().Item2, Is.EqualTo("maker"));
        cooldown = 30_000;
        c.Preview(Blueprint(2));
        Assert.That(sent.OfType<BlueprintPreviewRequest>().Count(), Is.EqualTo(1), "inside the server's cool-down");
        now += 30_001;
        c.Preview(Blueprint(2));
        Assert.That(sent.OfType<BlueprintPreviewRequest>().Count(), Is.EqualTo(2));
    }

    /// <summary>FUN_14193b630 (uigamemenudialog.cpp:1812): the ugcshop entry opens the market only when CanStartTrade holds.</summary>
    [Test]
    public void TheUgcShopEntryAsksTheTradeFirst()
    {
        Assert.That(GameMenuBindings.UgcShopMayOpen(null), Is.True);
        var book = new TradeBook();
        Assert.That(GameMenuBindings.UgcShopMayOpen(book), Is.True);
        book.Dialog = () => new FakeTradeDialog();
        var notices = new List<string>();
        book.Notice += (text, _, _) => notices.Add(text);
        Assert.That(GameMenuBindings.UgcShopMayOpen(book), Is.False);
        Assert.That(notices, Has.Count.EqualTo(1));
    }

    sealed class FakeTradeDialog : ITradeDialog
    {
        public string Partner => "";
        public void Close() { }
        public void SetTradeSlotItem(bool mine, int slot, Ms2.Ui.Items.Item item) { }
        public void ClearTradeSlot(bool mine, int slot) { }
        public void SetSideMeso(int side, long meso) { }
        public void SetLatch(bool mine, bool on) { }
        public void RequestFailed(int result) { }
    }

    [Test, GameData]
    public void MeratMarketBuildsShopRowsCategoriesAndSearchPages()
    {
        var (_, model) = Tables();
        model.Player.JobGroup = 10;
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = sent.Add };
        Load(c, model);

        // Switching to Blue Shop (tab 1) populates categories via BuildCategoryList and sort dropdown
        c.ChangeTab(1);
        var shopProduct = new MeratProduct
        {
            Kind = 0,
            Key = new MeratKey(5001, 0),
            Premium = new MeratPremiumProduct { Id = 5001, Type = 2, ItemId = 11400003, Grade = 1, Currency = 1, Price = 500, SalePrice = 300, SaleTag = 4, JobFlags = 0xfff },
        };
        var row = MeratMarketRows.Product(shopProduct, new MeratRowEnv { Model = model, Now = 1000, SalePrice = p => p.SalePrice });
        Assert.That(row, Is.Not.Null);
        Assert.That(row["productOID"], Is.EqualTo("P_5001"));
        Assert.That(row["isPremium"], Is.EqualTo(true));
        Assert.That(row["price"], Is.EqualTo("500"));
        Assert.That((string)row["saleTagText"], Does.Contain("40"));

        // Mode 0x65 page 1 -> BuildItemList(1) builds shop rows without throwing
        var page1 = new MeretMarketBrowse { Mode = 0x65, Page = 1, Products = new List<MeratProduct> { shopProduct } };
        c.Held.Apply(page1);
        Assert.DoesNotThrow(() => c.BuildItemList(1));

        // Mode 0x1b search result -> SearchResultArrived -> ShowSearchPage + onChangePage BuildPage
        int arrivedCount = 0;
        c.Held.SearchResultArrived += (pg, first, last, total, end) => { arrivedCount++; c.ShowSearchPage(pg, first, last, total, end); };
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x1b, Page = 1, Count = 1, Total = 1, Products = new List<MeratProduct> { shopProduct } });
        Assert.That(arrivedCount, Is.EqualTo(1));
        Assert.That(c.OnCallback("onChangePage", new object[] { 0, 18 }), Is.True);
    }

    [Test, GameData]
    public void MeratMarketCommandsEnforceRulesAndSendExactPackets()
    {
        var (t, model) = Tables();
        model.Player.JobGroup = 10;
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        var notices = new List<string>();
        var buys = new List<MeretMarketBuy>();
        MarketBillParam openedBill = null;
        int regOpenedMode = -1;
        MeratKey regOpenedKey = default;
        var c = new MeratMarketDialogController
        {
            Categories = ShopCategoryTable.Of(packs),
            Send = sent.Add,
            ShowData = boxes.Add,
            Notice = notices.Add,
            BlueBalance = () => 10000,
            AccountId = () => 100,
            CharacterId = () => 200,
            OpenMarketBill = b => openedBill = b,
            OpenRegisterDialog = (m, k) => { regOpenedMode = m; regOpenedKey = k; },
        };
        c.Purchases.Send = b => { buys.Add(b); return true; };
        var (h, _, _) = Load(c, model);

        // Own UGC product: buy and basket both refuse with 0xa14 and send nothing
        var ownUgc = new MeratProduct
        {
            Kind = 1,
            Key = new MeratKey(0, 9001),
            Ugc = new MeratUgcProduct { Uid = 9001, State = 2, ItemId = 11400003, Price = 200, Title = "MyCoat", User = new MeratUgcUser(0, 100, 200, "", "Me") },
        };
        var otherUgc = new MeratProduct
        {
            Kind = 1,
            Key = new MeratKey(0, 9002),
            Ugc = new MeratUgcProduct { Uid = 9002, State = 2, ItemId = 11400003, Price = 250, Title = "OtherCoat", User = new MeratUgcUser(0, 999, 888, "", "Seller") },
        };
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x1b, Page = 1, Count = 2, Total = 2, Products = new List<MeratProduct> { ownUgc, otherUgc } });

        c.OnCallback("OnClickBuy", new object[] { h.Obj(("productOID", "U_9001")) });
        Assert.That(openedBill, Is.Null, "own UGC buy must be refused");
        Assert.That(buys, Is.Empty);
        Assert.That(boxes.Last().Msg, Is.EqualTo(t.Common(0xa14)));

        // Other UGC product: buy opens bill, confirming queues exact MeretMarketBuy packet
        c.OnCallback("OnClickBuy", new object[] { h.Obj(("productOID", "U_9002")) });
        Assert.That(openedBill, Is.Not.Null);
        Assert.That(openedBill.Rows.Count, Is.EqualTo(1));
        openedBill.Buy(openedBill, new Dictionary<int, long>());
        Assert.That(buys.Count, Is.EqualTo(1));
        Assert.That((buys[0].Kind, buys[0].PremiumId, buys[0].UgcId, buys[0].Price, buys[0].PayType, buys[0].Quantity, buys[0].Gift),
            Is.EqualTo((1, 0, 9002L, 250L, 3, 1, 0)));

        // Basket: add otherUgc succeeds; ownUgc refused with 0xa14
        boxes.Clear();
        c.OnCallback("OnClickBasket", new object[] { h.Obj(("productOID", "U_9001")) });
        Assert.That(c.Held.Basket.Count, Is.EqualTo(0));
        c.OnCallback("OnClickBasket", new object[] { h.Obj(("productOID", "U_9002")) });
        Assert.That(c.Held.Basket.Count, Is.EqualTo(1));

        // Bookmark: sends mode 0x17; duplicate refused with 0xa02
        sent.Clear();
        c.OnCallback("onClickBookMark", new object[] { "888" });
        Assert.That(sent.OfType<MeretMarketIdRequest>().Single(), Is.EqualTo(new MeretMarketIdRequest(0x17, 888)));

        // MyShop: onClickStopSale asks confirm 0xa2b then sends mode 0x0f; onClickReSale opens register in mode 1
        c.Held.Add(ownUgc);
        c.OnCallback("onChangeTab", new object[] { 4 });
        sent.Clear(); boxes.Clear();
        c.OnCallback("onClickStopSale", new object[] { "U_9001" });
        Assert.That(boxes.Count, Is.EqualTo(1));
        boxes[0].InvokeCallback(0, null);
        Assert.That(sent.OfType<MeretMarketProductRequest>().Single(), Is.EqualTo(new MeretMarketProductRequest(0x0f, new MeratKey(0, 9001), 9001)));

        ownUgc.Ugc.State = 3;
        c.OnCallback("onClickReSale", new object[] { "U_9001" });
        Assert.That((regOpenedMode, regOpenedKey), Is.EqualTo((1, new MeratKey(0, 9001))));

        // Preview avatar state: OnSelectItem previews item, OnClickUnequipAll / OnClickShowMyEquip clear it
        c.OnCallback("OnSelectItem", new object[] { h.Obj(("productOID", "U_9002")) });
        Assert.That(c.SelectedProduct, Is.SameAs(otherUgc));
        Assert.That(c.PreviewEquip.Count, Is.GreaterThan(0));
        c.OnCallback("onClickShowMyEquip", Array.Empty<object>());
        Assert.That(c.PreviewEquip, Is.Empty);

        // SearchByCategory switches tab via searchFromItemLink and queues search for category 40600 (index 1 in tab 1)
        sent.Clear();
        c.SearchByCategory(1, 40600);
        c.Tick();
        var catReq = sent.OfType<MeretMarketSearchRequest>().Single();
        Assert.That((catReq.Mode, catReq.Cond.A), Is.EqualTo(((byte)0x1b, 40600)));
    }

    /// <summary>The bag room check of both markets (FUN_140ebcc20, uimeratmarketcommon.cpp:426-455) covers every category tab: the
    /// instrument (16) and score (17) tabs of an extended bag too, not the survival tab (15) or an item without one.</summary>
    [TestCase(0, true)]
    [TestCase(14, true)]
    [TestCase(15, false)]
    [TestCase(16, true)]
    [TestCase(17, true)]
    [TestCase(18, false)]
    [TestCase(-1, false)]
    [GameData]
    public void MarketBuysNeedRoomInTheItemsOwnTab(int tab, bool needsRoom)
    {
        var (_, model) = Tables();
        foreach (int room in new[] { 1, 2 })
        {
            // merat market: two rows in the same tab need two slots
            var buys = new List<MeretMarketBuy>();
            var boxes = new List<MessageBoxData>();
            MarketBillParam bill = null;
            var c = new MeratMarketDialogController
            {
                OpenTab = 6, Send = _ => { }, CloseRegisterDialog = () => { }, BlueBalance = () => 10_000, AccountId = () => 10,
                CharacterId = () => 20, OpenMarketBill = p => bill = p, ShowData = boxes.Add, ItemTab = _ => tab, EmptySlotCount = _ => room,
                Buyer = new MeratBuyer { HasPlayer = () => true, JobGroup = () => 10, Level = () => 30, LevelCap = () => 99, ServerTime = () => 1500 },
            };
            c.Purchases.Send = b => { buys.Add(b); return true; };
            c.Held.BasketAdded += c.OnBasketAdded;
            var (host, _, tick) = Load(c, model);
            var arr = host.RT.Construct(host.RT.GetClass("Array"), Array.Empty<object>());
            for (int i = 0; i < 2; i++)
            {
                c.Held.AddBasketLine(new MeratBasketEntry
                {
                    Currency = 1,
                    Product = new MeratProduct
                    {
                        Kind = 0, Key = new MeratKey(8101 + i, 0),
                        Premium = new MeratPremiumProduct { Id = 8101 + i, Type = 1, ItemId = 11400003, Grade = 1, JobFlags = 0xfff, Currency = 1, Price = 100, SalePrice = 100, Name = "P" },
                    },
                });
                host.Invoke(arr, "push", host.Obj(("index", i)));
            }
            tick();
            Assert.That(c.OnCallback("onClickBuyBasketItemAll", new object[] { arr }), Is.True);
            Assert.That(bill.Rows, Has.Count.EqualTo(2));
            bill.Buy(bill, new Dictionary<int, long>());
            bool refused = needsRoom && room < 2;
            Assert.That((buys.Count, boxes.Count), Is.EqualTo(refused ? (0, 1) : (1, 0)), $"merat market, tab {tab}, {room} free");

            // blueprint market: one row
            var bpBuys = new List<MeretMarketBuy>();
            var bpBoxes = new List<MessageBoxData>();
            MarketBillParam bpBill = null;
            var b = new BlueprintMarketDialogController
            {
                Send = _ => { }, ShowData = bpBoxes.Add, OpenMarketBill = p => bpBill = p, PlayerName = () => "Hero", AccountId = () => 10,
                CharacterId = () => 20, BlueBalance = () => 5000, ItemTab = _ => tab, EmptySlotCount = _ => room - 1,
            };
            b.Purchases.Send = p => { bpBuys.Add(p); return true; };
            var (bh, _, _) = Load(b, model);
            var product = Blueprint(500);
            product.Ugc.ItemId = 11400003;
            product.Ugc.Price = 300;
            product.Ugc.State = 2;
            product.Ugc.User = new MeratUgcUser(0, 99, 88, "", "Architect");
            BlueprintAnswer(b, new MeretMarketBrowse { Mode = 0x1c, Page = 1, PerPage = 8, Count = 1, Total = 1, Products = new List<MeratProduct> { product } });
            Assert.That(b.OnCallback("OnClickBuy", new object[] { bh.Obj(("productOID", "U_500")) }), Is.True);
            bpBill.Buy(bpBill, new Dictionary<int, long>());
            Assert.That((bpBuys.Count, bpBoxes.Count), Is.EqualTo(refused ? (0, 1) : (1, 0)), $"blueprint market, tab {tab}, {room - 1} free");
        }
    }

    [Test, GameData]
    public void BlueprintMarketBuyCalculateSavedQueryReportSelfCheckAndTooltip()
    {
        var (t, model) = Tables();
        model.FeatureEnabledByName = f => f == FeatureTable.Names[0x45 - 1] || f == FeatureTable.Names[0x46 - 1];   // the gift of a design
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        var notices = new List<string>();
        var reports = new List<(MeratKey, long, string, string)>();
        var buys = new List<MeretMarketBuy>();
        MarketBillParam bill = null;
        var c = new BlueprintMarketDialogController
        {
            Send = sent.Add,
            ShowData = boxes.Add,
            Notice = notices.Add,
            Report = (k, id, r, s) => reports.Add((k, id, r, s)),
            OpenMarketBill = b => bill = b,
            PlayerName = () => "Hero",
            AccountId = () => 10,
            CharacterId = () => 20,
            BlueBalance = () => 5000,
        };
        c.Purchases.Send = b => { buys.Add(b); return true; };

        // SavedId sends MeretMarketFindRequest(false, id, true) (mode 0x1d) instead of blueprint search
        c.SetSavedQuery(7777L, "MyHouse");
        var (h, _, _) = Load(c, model);
        c.Tick();
        var find = sent.OfType<MeretMarketFindRequest>().Single();
        Assert.That((find.Premium, find.Id, find.FromBlueprintMarket), Is.EqualTo((false, 7777L, true)));

        // Browse populates a blueprint product; Calculate sends BlueprintBillAskRequest (RequestCube 0x42)
        var bpProd = Blueprint(500);
        bpProd.Ugc.ItemId = 11400003;
        bpProd.Ugc.Price = 300;
        bpProd.Ugc.State = 2;
        bpProd.Ugc.User = new MeratUgcUser(0, 99, 88, "", "Architect");
        BlueprintAnswer(c, new MeretMarketBrowse { Mode = 0x1c, Page = 1, PerPage = 8, Count = 1, Total = 1, Products = new List<MeratProduct> { bpProd } });

        sent.Clear();
        c.CalculateBlueprint(bpProd);
        Assert.That(sent.OfType<BlueprintBillAskRequest>().Single().BlueprintUid, Is.EqualTo(bpProd.Ugc.Blueprint.Uid));

        // Calculate on a non-blueprint UGC shows error box and sends nothing
        sent.Clear(); boxes.Clear();
        c.CalculateBlueprint(new MeratProduct { Kind = 1, Key = new MeratKey(0, 501), Ugc = new MeratUgcProduct { Uid = 501 } });
        Assert.That(sent, Is.Empty);
        Assert.That(boxes.Count, Is.EqualTo(1));

        // Buy opens bill; confirming sends exact MeretMarketBuy packet
        Assert.That(c.OnCallback("OnClickBuy", new object[] { h.Obj(("productOID", "U_500")) }), Is.True);
        Assert.That(bill, Is.Not.Null);
        Assert.That((bill.DialogId, bill.SourceKind, bill.Gift), Is.EqualTo((0x4f7f, 1, true)));
        Assert.That(bill.Tooltip(new object[] { "row", 0 }, bill), Is.InstanceOf<AsTooltip>(), "the bill's row has the product's tooltip");
        bill.Buy(bill, new Dictionary<int, long>());
        Assert.That(buys.Count, Is.EqualTo(1));
        Assert.That((buys[0].Kind, buys[0].UgcId, buys[0].Price, buys[0].PayType), Is.EqualTo((1, 500L, 300L, 3)));

        // Self-report skipped; other seller forwarded
        c.OnCallback("OnClickReport", new object[] { "U_500", "500", "House", "Hero" });
        Assert.That(reports, Is.Empty);
        c.OnCallback("OnClickReport", new object[] { "U_500", "500", "House", "Architect" });
        Assert.That(reports.Count, Is.EqualTo(1));

        // Product tooltip (vfunc_49)
        var tip = c.GetTooltip(new object[] { "U_500" });
        Assert.That(tip, Is.Not.Null);
    }

    [Test, GameData]
    public void RegisterDialogDedupesUgcUidEnforcesCanListAndBuildsTooltips()
    {
        var (t, model) = Tables();
        var designData = new Ms2.Ui.Items.ItemData { Id = 11400003, Type = 1, UccMesh = "mesh", EnableRegisterMeratMarket = true };
        var nonRegData = new Ms2.Ui.Items.ItemData { Id = 11400004, Type = 1, UccMesh = "mesh", EnableRegisterMeratMarket = false };

        var d1 = Ms2.Ui.Items.Item.Create(designData, 1);
        d1.Uid = 101;
        d1.Record = new EquipItem { Id = 11400003, Uid = 101, HasUgc = true, Ugc = new UgcLook { Uid = 5555, AccountId = 10 } };
        var d1Dup = Ms2.Ui.Items.Item.Create(designData, 1);
        d1Dup.Uid = 102;
        d1Dup.Record = new EquipItem { Id = 11400003, Uid = 102, HasUgc = true, Ugc = new UgcLook { Uid = 5555, AccountId = 10 } };
        var d2 = Ms2.Ui.Items.Item.Create(designData, 1);
        d2.Uid = 103;
        d2.Record = new EquipItem { Id = 11400003, Uid = 103, HasUgc = true, Ugc = new UgcLook { Uid = 6666, AccountId = 10 } };
        var foreign = Ms2.Ui.Items.Item.Create(designData, 1);
        foreign.Uid = 104;
        foreign.Record = new EquipItem { Id = 11400003, Uid = 104, HasUgc = true, Ugc = new UgcLook { Uid = 7777, AccountId = 99 } };
        var blocked = Ms2.Ui.Items.Item.Create(nonRegData, 1);
        blocked.Uid = 105;
        blocked.Record = new EquipItem { Id = 11400004, Uid = 105, HasUgc = true, Ugc = new UgcLook { Uid = 8888, AccountId = 10 } };

        // FUN_1406a5a50 + FUN_140633d50
        Assert.That(MeratMarketRegisterDialogController.IsListableCandidate(d1, 10, t.Items, _ => true), Is.True);
        Assert.That(MeratMarketRegisterDialogController.IsListableCandidate(foreign, 10, t.Items, _ => true), Is.False, "other account design rejected");
        Assert.That(MeratMarketRegisterDialogController.IsListableCandidate(blocked, 10, t.Items, _ => true), Is.False, "non-registrable item rejected");

        // Dedupe by UGC uid in BuildItemGrid + tooltips (m_btnRoyaltyInfo and m_selectedItem)
        var costs = new SortedDictionary<long, int> { [0] = 70, [10000] = 80 };
        var c = new MeratMarketRegisterDialogController
        {
            Candidates = () => new[] { d1, d1Dup, d2 },
            CanList = it => MeratMarketRegisterDialogController.CanRegisterItem(it, t.Items, _ => true),
            CostTable = () => costs,
            PlaySound = _ => { },
        };
        Load(c, model);
        Assert.That(c.Items.Select(x => x.Uid), Is.EqualTo(new[] { 101L, 103L }), "duplicate UGC uid 5555 deduped");

        var royaltyTip = c.GetTooltip(new object[] { "m_btnRoyaltyInfo" });
        Assert.That(royaltyTip, Is.Not.Null);
        string royaltyText = (string)royaltyTip["text"];
        string royaltyFmt = t.Common("s_meratmarket_tooltip_charge") ?? "";
        if (royaltyFmt.Contains("{0}")) Assert.That(royaltyText, Does.Contain("30").And.Contain("20"));
        else Assert.That(royaltyText, Is.EqualTo(royaltyFmt).And.Not.Empty);

        var selTip = c.GetTooltip(new object[] { "m_selectedItem", 0 });
        Assert.That(selTip, Is.Not.Null);
    }

    /// <summary>CMeratMarketMan::OnRandomCouponPick (@0x140d5e970, meratmarketman.cpp:2581, mode 0x72) updates the
    /// held type 7 (payback) / type 8 (discount) product, computes GetPaybackPrice / GetSellDayText, drives
    /// UIRandomCoupon (SetProduct + SetPick), and onButtonShow calls UIMeratMarketDialog::OnProductSelected.</summary>
    [Test, GameData]
    public void RandomCouponPickUpdatesProductDrivesCouponAndRefreshesMarketRow()
    {
        var (_, model) = Tables();
        var picks = new List<(int Mode, int A, int Coupon, string Text, MeratProduct Product)>();
        var coupon = new RandomCouponController { PlaySound = _ => { } };
        var market = new MeratMarketDialogController
        {
            Categories = ShopCategoryTable.Of(packs),
            OpenRandomCouponPick = (mode, a, kind, text, prod) =>
            {
                picks.Add((mode, a, kind, text, prod));
                coupon.SetProduct(prod);
                coupon.SetPick(mode, a, kind, text);
            },
        };
        coupon.ProductSelected = p => { if (p is MeratProduct mp) market.OnProductSelected(mp); };
        Load(market, model);

        var p7 = new MeratProduct
        {
            Kind = 0, Key = new MeratKey(7001, 0),
            Premium = new MeratPremiumProduct { Id = 7001, Type = 7, ItemId = 11400003, Grade = 1, Currency = 1, Price = 1000, SalePrice = 800, JobFlags = 0xfff },
        };
        var p8 = new MeratProduct
        {
            Kind = 0, Key = new MeratKey(8001, 0),
            Premium = new MeratPremiumProduct { Id = 8001, Type = 8, ItemId = 11400003, Grade = 1, Currency = 1, Price = 1000, SalePrice = 1000, JobFlags = 0xfff },
        };
        var p2 = new MeratProduct
        {
            Kind = 0, Key = new MeratKey(2001, 0),
            Premium = new MeratPremiumProduct { Id = 2001, Type = 2, ItemId = 11400003, Grade = 1, Currency = 1, Price = 500, SalePrice = 500, JobFlags = 0xfff },
        };
        market.Held.Apply(new MeretMarketBrowse { Mode = 0x65, Page = 0, Products = new List<MeratProduct> { p7, p8, p2 } });
        market.Held.RandomPickArrived += market.OnRandomCouponPick;

        // Type 7 payback: SalePrice=800, Rate=25 => payback = 200, mode 1
        market.Held.Apply(new MeretMarketBrowse { Mode = 0x72, RandomPick = new MeratRandomPick(7001, 1, 25, 2, 1700000000) });
        Assert.That(picks, Has.Count.EqualTo(1));
        Assert.That((picks[0].Mode, picks[0].A, picks[0].Coupon), Is.EqualTo((1, 200, 2)));
        Assert.That((p7.Premium.RandomSale, p7.Premium.RandomRate, p7.Premium.RandomCount), Is.EqualTo((1, 25, 2)));
        Assert.That(coupon.Product, Is.SameAs(p7));
        Assert.DoesNotThrow(() => coupon.OnCallback("onButtonShow", Array.Empty<object>()));
        Assert.That(coupon.ButtonShown, Is.True);

        // Type 8 discount: mode 2 with raw rate 35
        market.Held.Apply(new MeretMarketBrowse { Mode = 0x72, RandomPick = new MeratRandomPick(8001, 1, 35, 3, 1700000000) });
        Assert.That(picks, Has.Count.EqualTo(2));
        Assert.That((picks[1].Mode, picks[1].A, picks[1].Coupon), Is.EqualTo((2, 35, 3)));
        Assert.That(coupon.Product, Is.SameAs(p8));

        // Non-7/8 product ignored
        market.Held.Apply(new MeretMarketBrowse { Mode = 0x72, RandomPick = new MeratRandomPick(2001, 1, 10, 1, 1700000000) });
        Assert.That(picks, Has.Count.EqualTo(2));
    }

    [Test, GameData]
    public void FreeRelistSendsNineByteMode13IdRequest()
    {
        var (t, model) = Tables();
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        var c = new MeratMarketDialogController { Send = sent.Add, ShowData = boxes.Add };
        Load(c, model);

        var expiredFree = new MeratProduct
        {
            Kind = 1,
            Key = new MeratKey(0, 9001),
            Ugc = new MeratUgcProduct
            {
                Uid = 9001, State = 3, SellKind = 3, ItemId = 11400003, Price = 200, Title = "MyCoat",
                User = new MeratUgcUser(0, 100, 200, "", "Me"),
            },
        };
        c.Held.Add(expiredFree);
        c.OnCallback("onChangeTab", new object[] { 4 });
        sent.Clear(); boxes.Clear();

        c.OnCallback("onClickReSale", new object[] { "U_9001" });
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(boxes[0].Msg, Is.EqualTo(t.Common(0xa37)));
        boxes[0].InvokeCallback(0, null);

        Assert.That(sent.OfType<MeretMarketProductRequest>(), Is.Empty, "mode 0x13 must not send 21-byte MeretMarketProductRequest");
        var req = sent.OfType<MeretMarketIdRequest>().Single();
        Assert.That(req, Is.EqualTo(new MeretMarketIdRequest(0x13, 9001)));

        var w = new Maple2.PacketLib.Tools.ByteWriter();
        req.Write(w);
        var bytes = w.ToArray();
        Assert.That(bytes.Length, Is.EqualTo(9), "CMeratMarketMan::SendMeretMarketMode19 (meratmarketman.cpp:513) writes u8 0x13 + i64 uid");
        Assert.That(bytes[0], Is.EqualTo(0x13));
        Assert.That(BitConverter.ToInt64(bytes, 1), Is.EqualTo(9001L));
    }

    [Test, GameData]
    public void ValidateCanBuyOrderNoticesAndGiftRulesMatchClient()
    {
        var (t, model) = Tables();
        var notices = new List<string>();
        var buys = new List<MeretMarketBuy>();
        MarketBillParam opened = null;
        var features = new HashSet<int> { 0x45, 0x46 }; // Gift + GiftUgc enabled; GiftPremium (0x47) off
        var c = new MeratMarketDialogController
        {
            Send = _ => { },
            Feature = id => features.Contains(id),
            Notice = notices.Add,
            BlueBalance = () => 10000,
            AccountId = () => 100,
            CharacterId = () => 200,
            PcBangGrade = () => 0,
            TaggedAchieveTitle = (id, g, _) => $"ACH_{id}_{g}",
            OpenMarketBill = p => opened = p,
            Buyer = new MeratBuyer { HasPlayer = () => true, JobGroup = () => 10, Level = () => 30, LevelCap = () => 99, ServerTime = () => 1500 },
        };
        c.Purchases.Send = b => { buys.Add(b); return true; };
        Load(c, model);

        // 1. Wrong job with PcCafe > 0 AND off-sale: job check runs first (not 0xa17, not PC bang)
        var wrongJob = new MeratProduct
        {
            Kind = 0, Key = new MeratKey(6001, 0),
            Premium = new MeratPremiumProduct { Id = 6001, Type = 1, ItemId = 11400003, Price = 100, SalePrice = 100, JobFlags = MeratProductRules.JobBit(20), PcCafe = 1, StartDate = 2000, EndDate = 3000 },
        };
        Assert.That(c.OpenBuyBill(new[] { (wrongJob, 0L, 1) }, 1, 1), Is.False);
        Assert.That(notices.Last(), Is.Not.EqualTo(t.Common(0xa17)), "wrong job must emit specific job limit notice, not generic 0xa17");
        int sub20 = t.Skills.Jobs.GetSubJob1(20);
        string job20 = t.StringTableText(6, sub20);
        Assert.That(notices.Last(), Is.EqualTo(Ms2.Quest.ClientFormat.Format(t.Common("s_meratmarket_error_buy_limit_job_detail") ?? "", job20)));

        // 2. Wrong level emits s_meratmarket_error_buy_limit_level_range (not 0xa17)
        notices.Clear();
        var wrongLevel = new MeratProduct
        {
            Kind = 0, Key = new MeratKey(6002, 0),
            Premium = new MeratPremiumProduct { Id = 6002, Type = 1, ItemId = 11400003, Price = 100, SalePrice = 100, JobFlags = 0xfff, MinLevel = 50, MaxLevel = 60 },
        };
        Assert.That(c.OpenBuyBill(new[] { (wrongLevel, 0L, 1) }, 1, 1), Is.False);
        Assert.That(notices.Last(), Is.EqualTo(Ms2.Quest.ClientFormat.Format(t.Common("s_meratmarket_error_buy_limit_level_range") ?? "", 50, 60)));

        // 3. Missing achievement emits Common(0x5c, TaggedAchieveTitle) (not 0xa17)
        notices.Clear();
        var missingAchieve = new MeratProduct
        {
            Kind = 0, Key = new MeratKey(6003, 0),
            Premium = new MeratPremiumProduct { Id = 6003, Type = 1, ItemId = 11400003, Price = 100, SalePrice = 100, JobFlags = 0xfff, AchievementId = 1234, AchievementRank = 2 },
        };
        Assert.That(c.OpenBuyBill(new[] { (missingAchieve, 0L, 1) }, 1, 1), Is.False);
        Assert.That(notices.Last(), Is.EqualTo(Ms2.Quest.ClientFormat.Format(t.Common(0x5c) ?? "", "ACH_1234_2")));

        // 4. Premium product gift disabled when GiftPremium (0x47) off or Giftable == 0 or BuyLimit != 0 or Type != 1;
        //    enabled only when 0x45 && 0x47 && Giftable != 0 && BuyLimit == 0 && Type == 1 (CMeratMarketPremiumProduct::IsGiftable)
        opened = null;
        var premNoGift = new MeratProduct
        {
            Kind = 0, Key = new MeratKey(6004, 0),
            Premium = new MeratPremiumProduct { Id = 6004, Type = 1, ItemId = 11400003, Price = 100, SalePrice = 100, JobFlags = 0xfff, Giftable = 0 },
        };
        Assert.That(c.OpenBuyBill(new[] { (premNoGift, 0L, 1) }, 1, 1), Is.True);
        Assert.That((opened.Gift, opened.HasUgc, opened.Rows[0].EnableGift), Is.EqualTo((false, false, false)));

        opened = null;
        var premGiftable = new MeratProduct
        {
            Kind = 0, Key = new MeratKey(6005, 0),
            Premium = new MeratPremiumProduct { Id = 6005, Type = 1, ItemId = 11400003, Price = 100, SalePrice = 100, JobFlags = 0xfff, Giftable = 1 },
        };
        Assert.That(c.OpenBuyBill(new[] { (premGiftable, 0L, 1) }, 1, 1), Is.True);
        Assert.That(opened.Gift, Is.False, "GiftPremium (0x47) disabled disables gift on premium item");

        features.Add(0x47);
        opened = null;
        Assert.That(c.OpenBuyBill(new[] { (premGiftable, 0L, 1) }, 1, 1), Is.True);
        Assert.That((opened.Gift, opened.HasUgc, opened.Rows[0].EnableGift), Is.EqualTo((true, false, true)));

        // BuyLimit != 0 disables gift even with GiftPremium enabled
        premGiftable.Premium.BuyLimit = 1;
        premGiftable.Premium.BuyLimitMax = 5;
        opened = null;
        Assert.That(c.OpenBuyBill(new[] { (premGiftable, 0L, 1) }, 1, 1), Is.True);
        Assert.That((opened.Gift, opened.Rows[0].EnableGift), Is.EqualTo((false, false)));

        // 5. UGC product enables gift (0x45 && 0x46 && !own) and sets HasUgc = true
        opened = null;
        var ugcProd = new MeratProduct
        {
            Kind = 1, Key = new MeratKey(0, 9100),
            Ugc = new MeratUgcProduct { Uid = 9100, State = 2, ItemId = 11400003, Price = 200, Title = "Hat", User = new MeratUgcUser(0, 999, 888, "", "Seller") },
        };
        Assert.That(c.OpenBuyBill(new[] { (ugcProd, 888L, 1) }, 1, 1), Is.True);
        Assert.That((opened.Gift, opened.HasUgc, opened.Rows[0].EnableGift), Is.EqualTo((true, true, true)));

        // 6. Gift confirm (FUN_140ebef60) does not re-check buyer job/level/achieve and skips rows with EnableGift == false
        var giftParam = new MarketBillParam { Type = 1, DialogId = MeratMarketDialogController.UiId, Currency = 3, SourceKind = 1, Gift = true };
        giftParam.Rows.Add(new MarketBillRow { ItemId = 11400003, Name = "GiftOk", Price = 100, PayType = 3, MarketProduct = wrongJob, EnableGift = true });
        giftParam.Rows.Add(new MarketBillRow { ItemId = 11400003, Name = "SkipMe", Price = 100, PayType = 3, MarketProduct = premNoGift, EnableGift = false });
        buys.Clear();
        opened.GiftBuy(giftParam, new Dictionary<int, long>(), "Friend", "Enjoy");
        Assert.That(buys, Has.Count.EqualTo(1), "gift buy sends only rows with EnableGift == true without buyer job/level gate");
        Assert.That((buys[0].PremiumId, buys[0].Gift, buys[0].Receiver, buys[0].Message), Is.EqualTo((6001, 1, "Friend", "Enjoy")));
    }

    [Test, GameData]
    public void CalculateSalesPreventsDoubleSendRemovesSettledAndChainsNext()
    {
        var (t, model) = Tables();
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        long now = 2_000_000_000L;
        var c = new MeratMarketDialogController
        {
            Categories = ShopCategoryTable.Of(packs),
            Send = sent.Add,
            ShowData = boxes.Add,
            Buyer = new MeratBuyer { HasPlayer = () => true, ServerTime = () => now },
        };
        c.Held.SellerSettled += c.OnSellerSettled;
        Load(c, model);

        c.Held.Apply(new MeretMarketBrowse { Mode = 0x6b, Settings = new[] { 0, 0, 0, 10 } });
        var s1 = new MeratSeller(101L, 0, "ItemA", 0, null, 1, 500, now - 11 * 86400L, 550);
        var s2 = new MeratSeller(102L, 0, "ItemB", 0, null, 1, 300, now - 12 * 86400L, 330);
        var pending = new MeratSeller(103L, 0, "ItemC", 0, null, 1, 900, now - 2 * 86400L, 990);
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x0c, Sellers = new List<MeratSeller> { s1, s2, pending } });
        c.OnCallback("onChangeTab", new object[] { 4 });
        sent.Clear(); boxes.Clear();

        // Double-click Collect: sends exactly one 9-byte mode 0x14 for s1 (no duplicate)
        c.OnCallback("onClickCalculate", new object[] { true });
        c.OnCallback("onClickCalculate", new object[] { true });
        var firstReqs = sent.OfType<MeretMarketIdRequest>().Where(r => r.Mode == 0x14).ToList();
        Assert.That(firstReqs, Has.Count.EqualTo(1), "double-clicking Collect must not send a second 0x14");
        Assert.That(firstReqs[0], Is.EqualTo(new MeretMarketIdRequest(0x14, 101L)));
        var w1 = new Maple2.PacketLib.Tools.ByteWriter();
        firstReqs[0].Write(w1);
        Assert.That(w1.ToArray().Length, Is.EqualTo(9));
        Assert.That(w1.ToArray()[0], Is.EqualTo(0x14));
        Assert.That(BitConverter.ToInt64(w1.ToArray(), 1), Is.EqualTo(101L));

        // Inbound 0x14 for s1: removes s1 from Held.Sellers and automatically chains 0x14 for s2
        sent.Clear();
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x14, Id = 101L, Result = 0x3fa, Amount = 500 });
        Assert.That(c.Held.Sellers.Select(s => s.Id), Is.EqualTo(new[] { 102L, 103L }));
        Assert.That(c.Held.SellerState, Is.EqualTo(1));
        var secondReq = sent.OfType<MeretMarketIdRequest>().Single(r => r.Mode == 0x14);
        Assert.That(secondReq, Is.EqualTo(new MeretMarketIdRequest(0x14, 102L)));

        // Inbound 0x14 for s2: removes s2, stops at unsettled pending row, resets SellerState == 0, shows 0xa36 with 800
        sent.Clear();
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x14, Id = 102L, Result = 0x3fa, Amount = 300 });
        Assert.That(c.Held.Sellers.Select(s => s.Id), Is.EqualTo(new[] { 103L }));
        Assert.That(c.Held.SellerState, Is.EqualTo(0));
        Assert.That(sent.OfType<MeretMarketIdRequest>().Where(r => r.Mode == 0x14), Is.Empty);
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(boxes[0].Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(t.Common(0xa36) ?? "", "800")));
    }

    [Test, GameData]
    public void CalculateSalesErrorReplyMidChainAndFirstItemResetsStateShowsNoticesAndAllowsRetry()
    {
        var (t, model) = Tables();
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        long now = 2_000_000_000L;
        var c = new MeratMarketDialogController
        {
            OpenTab = 4,
            Categories = ShopCategoryTable.Of(packs),
            Send = sent.Add,
            ShowData = boxes.Add,
            Buyer = new MeratBuyer { HasPlayer = () => true, ServerTime = () => now },
        };
        Action<long, int, long> settledSub = c.OnSellerSettled;
        Action<MeratMarketError> errorSub = c.OnMarketError;
        c.Held.SellerSettled += settledSub;
        c.Held.ErrorReceived += errorSub;
        c.Unloaded += () =>
        {
            c.Held.SellerSettled -= settledSub;
            c.Held.ErrorReceived -= errorSub;
        };
        var (host, _, tick) = Load(c, model);
        tick();

        c.Held.Apply(new MeretMarketBrowse { Mode = 0x6b, Settings = new[] { 0, 0, 0, 10 } });
        var s1 = new MeratSeller(201L, 0, "ItemA", 0, null, 1, 500, now - 11 * 86400L, 550);
        var s2 = new MeratSeller(202L, 0, "ItemB", 0, null, 1, 300, now - 12 * 86400L, 330);
        var pending = new MeratSeller(203L, 0, "ItemC", 0, null, 1, 900, now - 2 * 86400L, 990);
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x0c, Sellers = new List<MeratSeller> { s1, s2, pending } });
        c.RefreshSellerInfo();
        var page4 = c.Page(4);
        Assert.That(page4, Is.Not.Null, "MyShop tab 4 Flash page must be loaded");
        var calcBtn = host.Get(page4, "m_btnCalculate");
        Assert.That(calcBtn, Is.Not.Null.And.Not.EqualTo(Undefined.Value));
        sent.Clear(); boxes.Clear();

        // First-item failure (0x00 Kind == 0x14 while SettledTotal == 0): shows only 0xa04, resets collect state, keeps s1, retryable
        c.OnCallback("onClickCalculate", new object[] { true });
        Assert.That(Rt.ToString(host.Get(calcBtn, "label")), Is.EqualTo("$s_meratmarket_btn_calculating"));
        Assert.That(sent.OfType<MeretMarketIdRequest>().Single(r => r.Mode == 0x14), Is.EqualTo(new MeretMarketIdRequest(0x14, 201L)));

        // Unrelated 0x00 error (Kind != 0x14) must not disturb collect state
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x00, Error = new MeratMarketError(0x1b, 0xbc, default, 0, 0) });
        Assert.That(c.Held.SellerState, Is.EqualTo(1));
        Assert.That(boxes, Is.Empty);

        c.Held.Apply(new MeretMarketBrowse { Mode = 0x00, Error = new MeratMarketError(0x14, 0xbc, default, 0, 0) });
        Assert.That(c.Held.SellerState, Is.EqualTo(0), "0x00 Kind 0x14 must clear SellerState");
        Assert.That(c.Held.SettledTotal, Is.EqualTo(0));
        Assert.That(c.Held.Sellers.Select(s => s.Id), Is.EqualTo(new[] { 201L, 202L, 203L }), "error must not remove failed seller");
        Assert.That(Rt.ToString(host.Get(calcBtn, "label")), Is.EqualTo("$s_meratmarket_btn_calculate"), "SetCollectState(0, 0) must reset Flash button label");
        Assert.That(Rt.ToBoolean(host.Get(calcBtn, "enabled")), Is.True, "RefreshSellerInfo must keep Collect enabled while settleable sales remain");
        Assert.That(boxes.Select(b => b.Msg), Is.EqualTo(new[] { t.Common(0xa04) ?? "" }), "SettledTotal == 0 shows only 0xa04");

        // Retry with double-click after first-item failure: sends exactly one 0x14 for s1
        sent.Clear(); boxes.Clear();
        c.OnCallback("onClickCalculate", new object[] { true });
        c.OnCallback("onClickCalculate", new object[] { true });
        Assert.That(sent.OfType<MeretMarketIdRequest>().Where(r => r.Mode == 0x14).ToList(), Is.EqualTo(new[] { new MeretMarketIdRequest(0x14, 201L) }),
            "double-click after failure must send only one 0x14");
        Assert.That(Rt.ToString(host.Get(calcBtn, "label")), Is.EqualTo("$s_meratmarket_btn_calculating"));

        // s1 settles (+500) and chains s2, then mid-chain 0x00 Kind == 0x14 arrives
        sent.Clear();
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x14, Id = 201L, Result = 0x3fa, Amount = 500 });
        Assert.That(sent.OfType<MeretMarketIdRequest>().Single(r => r.Mode == 0x14), Is.EqualTo(new MeretMarketIdRequest(0x14, 202L)));
        Assert.That(c.Held.SettledTotal, Is.EqualTo(500));

        sent.Clear(); boxes.Clear();
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x00, Error = new MeratMarketError(0x14, 0xbc, default, 0, 0) });
        Assert.That(c.Held.SellerState, Is.EqualTo(0));
        Assert.That(c.Held.SettledTotal, Is.EqualTo(0), "mid-chain 0x00 Kind 0x14 must clear SettledTotal");
        Assert.That(c.Held.Sellers.Select(s => s.Id), Is.EqualTo(new[] { 202L, 203L }));
        Assert.That(Rt.ToString(host.Get(calcBtn, "label")), Is.EqualTo("$s_meratmarket_btn_calculate"));
        Assert.That(Rt.ToBoolean(host.Get(calcBtn, "enabled")), Is.True);
        Assert.That(boxes.Select(b => b.Msg), Is.EqualTo(new[]
        {
            Ms2.Quest.ClientFormat.Format(t.Common(0xa36) ?? "", "500"),
            t.Common(0xa04) ?? "",
        }), "mid-chain error shows 0xa36 for earlier settled sum then 0xa04");

        // Retry with double-click after mid-chain failure: sends exactly one 0x14 for s2 and finishes with 300 (not 800)
        sent.Clear(); boxes.Clear();
        c.OnCallback("onClickCalculate", new object[] { true });
        c.OnCallback("onClickCalculate", new object[] { true });
        Assert.That(sent.OfType<MeretMarketIdRequest>().Where(r => r.Mode == 0x14).ToList(), Is.EqualTo(new[] { new MeretMarketIdRequest(0x14, 202L) }));
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x14, Id = 202L, Result = 0x3fa, Amount = 300 });
        Assert.That(c.Held.SellerState, Is.EqualTo(0));
        Assert.That(c.Held.SettledTotal, Is.EqualTo(0));
        Assert.That(boxes.Select(b => b.Msg), Is.EqualTo(new[] { Ms2.Quest.ClientFormat.Format(t.Common(0xa36) ?? "", "300") }));

        // Closing dialog unsubscribes ErrorReceived; late 0x00 Kind 0x14 still clears Held.SellerState without invoking closed dialog
        c.CloseAtOnce();
        boxes.Clear();
        c.Held.SetSellerState(1);
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x00, Error = new MeratMarketError(0x14, 0xbc, default, 0, 0) });
        Assert.That(c.Held.SellerState, Is.EqualTo(0));
        Assert.That(boxes, Is.Empty);
    }

    [Test, GameData]
    public void CalculateSalesNonSettledReplyFirstAndMidChainResetsCollectStateAndAllowsRetry()
    {
        var (t, model) = Tables();
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        long now = 2_000_000_000L;
        var c = new MeratMarketDialogController
        {
            OpenTab = 4,
            Categories = ShopCategoryTable.Of(packs),
            Send = sent.Add,
            ShowData = boxes.Add,
            Buyer = new MeratBuyer { HasPlayer = () => true, ServerTime = () => now },
        };
        c.Held.SellerSettled += c.OnSellerSettled;
        var (host, _, tick) = Load(c, model);
        tick();

        c.Held.Apply(new MeretMarketBrowse { Mode = 0x6b, Settings = new[] { 0, 0, 0, 10 } });
        var s1 = new MeratSeller(301L, 0, "ItemA", 0, null, 1, 400, now - 11 * 86400L, 440);
        var s2 = new MeratSeller(302L, 0, "ItemB", 0, null, 1, 500, now - 12 * 86400L, 550);
        var s3 = new MeratSeller(303L, 0, "ItemC", 0, null, 1, 200, now - 13 * 86400L, 220);
        var s4 = new MeratSeller(304L, 0, "ItemD", 0, null, 1, 300, now - 14 * 86400L, 330);
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x0c, Sellers = new List<MeratSeller> { s1, s2, s3, s4 } });
        c.RefreshSellerInfo();
        var page4 = c.Page(4);
        Assert.That(page4, Is.Not.Null, "MyShop tab 4 Flash page must be loaded");
        var calcBtn = host.Get(page4, "m_btnCalculate");
        Assert.That(calcBtn, Is.Not.Null.And.Not.EqualTo(Undefined.Value));
        sent.Clear(); boxes.Clear();

        // First-item non-0x3fa reply: resets SellerState, SettledTotal and Flash Collect button state despite Apply resetting SellerState first
        c.OnCallback("onClickCalculate", new object[] { true });
        Assert.That(Rt.ToString(host.Get(calcBtn, "label")), Is.EqualTo("$s_meratmarket_btn_calculating"));
        sent.Clear();
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x14, Id = 301L, Result = 0, Amount = 0 });
        Assert.That(c.Held.Sellers.Select(s => s.Id), Is.EqualTo(new[] { 302L, 303L, 304L }));
        Assert.That(c.Held.SellerState, Is.EqualTo(0));
        Assert.That(c.Held.SettledTotal, Is.EqualTo(0));
        Assert.That(Rt.ToString(host.Get(calcBtn, "label")), Is.EqualTo("$s_meratmarket_btn_calculate"),
            "first-item non-0x3fa reply must still call SetCollectState(0, 0)");
        Assert.That(Rt.ToBoolean(host.Get(calcBtn, "enabled")), Is.True);
        Assert.That(sent.OfType<MeretMarketIdRequest>().Where(r => r.Mode == 0x14), Is.Empty);
        Assert.That(boxes, Is.Empty);

        // Retry with double-click after first-item failure -> s2 succeeds (+500) and chains s3
        c.OnCallback("onClickCalculate", new object[] { true });
        c.OnCallback("onClickCalculate", new object[] { true });
        Assert.That(sent.OfType<MeretMarketIdRequest>().Where(r => r.Mode == 0x14).ToList(), Is.EqualTo(new[] { new MeretMarketIdRequest(0x14, 302L) }),
            "double-click after first-item failure must send only one 0x14");
        sent.Clear();
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x14, Id = 302L, Result = 0x3fa, Amount = 500 });
        Assert.That(sent.OfType<MeretMarketIdRequest>().Single(r => r.Mode == 0x14), Is.EqualTo(new MeretMarketIdRequest(0x14, 303L)));
        Assert.That(c.Held.SettledTotal, Is.EqualTo(500));

        // Mid-chain non-0x3fa reply on s3: resets SellerState, SettledTotal (from 500 -> 0) and Flash Collect button state
        sent.Clear();
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x14, Id = 303L, Result = 0, Amount = 0 });
        Assert.That(c.Held.Sellers.Select(s => s.Id), Is.EqualTo(new[] { 304L }));
        Assert.That(c.Held.SellerState, Is.EqualTo(0));
        Assert.That(c.Held.SettledTotal, Is.EqualTo(0), "mid-chain non-0x3fa reply must reset SettledTotal");
        Assert.That(Rt.ToString(host.Get(calcBtn, "label")), Is.EqualTo("$s_meratmarket_btn_calculate"),
            "mid-chain non-0x3fa reply must still call SetCollectState(0, 0)");
        Assert.That(Rt.ToBoolean(host.Get(calcBtn, "enabled")), Is.True);
        Assert.That(sent.OfType<MeretMarketIdRequest>().Where(r => r.Mode == 0x14), Is.Empty);

        // Retry with double-click after mid-chain failure -> collects s4 and shows 300 (not 800)
        c.OnCallback("onClickCalculate", new object[] { true });
        c.OnCallback("onClickCalculate", new object[] { true });
        Assert.That(sent.OfType<MeretMarketIdRequest>().Where(r => r.Mode == 0x14).ToList(), Is.EqualTo(new[] { new MeretMarketIdRequest(0x14, 304L) }),
            "double-click after mid-chain failure must send only one 0x14");
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x14, Id = 304L, Result = 0x3fa, Amount = 300 });
        Assert.That(c.Held.SellerState, Is.EqualTo(0));
        Assert.That(c.Held.SettledTotal, Is.EqualTo(0));
        Assert.That(boxes.Select(b => b.Msg), Is.EqualTo(new[] { Ms2.Quest.ClientFormat.Format(t.Common(0xa36) ?? "", "300") }));
    }

    [Test, GameData]
    public void CloseDuringTweenThenCloseAtOnceFiresUnloadedOnceAndDefersRenderTarget()
    {
        var (_, model) = Tables();
        var c = new MeratMarketDialogController { Send = _ => { }, DeferRenderTargetLoad = true };
        int unloaded = 0;
        c.Unloaded += () => unloaded++;
        var (_, _, tick) = Load(c, model);

        // Close while open tween is still running -> closeState == 1 (IsClosed stays false until tween finishes), Unloaded has not fired yet
        tick();
        c.Close();
        Assert.That(c.IsClosed, Is.False);
        Assert.That(unloaded, Is.EqualTo(0));

        // CloseAtOnce during the close tween (e.g. rapid reopen or logout teardown) fires Unloaded immediately and only once
        c.CloseAtOnce();
        Assert.That(c.IsClosed, Is.True);
        Assert.That(unloaded, Is.EqualTo(1));
        for (int i = 0; i < 60; i++) tick();
        c.CloseAtOnce();
        Assert.That(unloaded, Is.EqualTo(1));
    }

    [Test, GameData]
    public void RegisterCandidateRejectsZeroAccountIdAndUsedMusicScore()
    {
        var (t, _) = Tables();
        var designData = new Ms2.Ui.Items.ItemData { Id = 11400003, Type = 1, UccMesh = "mesh", EnableRegisterMeratMarket = true };
        var zeroAccDesign = Ms2.Ui.Items.Item.Create(designData, 1);
        zeroAccDesign.Uid = 201;
        zeroAccDesign.Record = new EquipItem { Id = 11400003, Uid = 201, HasUgc = true, Ugc = new UgcLook { Uid = 5555, AccountId = 0 } };
        Assert.That(MeratMarketRegisterDialogController.IsListableCandidate(zeroAccDesign, 10, t.Items, _ => true), Is.False,
            "design with AccountId == 0 must be rejected when accountId == 10");

        var bpData = new Ms2.Ui.Items.ItemData { Id = 11400005, Type = 0x1e, EnableRegisterMeratMarket = true };
        var zeroAccBp = Ms2.Ui.Items.Item.Create(bpData, 1);
        zeroAccBp.Uid = 202;
        zeroAccBp.Record = new EquipItem { Id = 11400005, Uid = 202, HasUgc = true, Ugc = new UgcLook { Uid = 5556, AccountId = 0 } };
        Assert.That(MeratMarketRegisterDialogController.IsListableCandidate(zeroAccBp, 10, t.Items, _ => true), Is.False,
            "blueprint with AccountId == 0 must be rejected when accountId == 10");

        // Real game-data music score verifies ItemData.LoadMusicScore parses playCount on both KMS and GMS2
        var realScore = t.Items.Get(35100001);
        Assert.That(realScore, Is.Not.Null);
        Assert.That(realScore.MusicPlayCount, Is.EqualTo(10), "ItemData.LoadMusicScore must parse playCount from MusicScore XML");

        var scoreData = new Ms2.Ui.Items.ItemData { Id = 35100001, Type = 0xc, EnableRegisterMeratMarket = true, MusicPlayCount = realScore.MusicPlayCount };

        var unusedScore = Ms2.Ui.Items.Item.Create(scoreData, 2);
        unusedScore.Uid = 203;
        unusedScore.Record = new EquipItem { Id = scoreData.Id, Uid = 203, HasMusic = true, MusicOwnerId = 10, MusicWriter = "Composer", MusicState = 0, RemainUses = scoreData.MusicPlayCount };
        var usedScore = Ms2.Ui.Items.Item.Create(scoreData, 2);
        usedScore.Uid = 204;
        usedScore.Record = new EquipItem { Id = scoreData.Id, Uid = 204, HasMusic = true, MusicOwnerId = 10, MusicWriter = "Composer", MusicState = 0, RemainUses = scoreData.MusicPlayCount - 1 };

        Assert.That(MeratMarketRegisterDialogController.IsListableCandidate(unusedScore, 10, t.Items, _ => true), Is.True,
            "unused score (RemainUses == MusicPlayCount) is listable");
        Assert.That(MeratMarketRegisterDialogController.IsListableCandidate(usedScore, 10, t.Items, _ => true), Is.False,
            "partially used score (RemainUses < MusicPlayCount) must be rejected");
        // an account that is not known yet owns nothing (meratmarketbasketinfo.cpp:2617, :2626, :2636: always an exact match)
        Assert.That(MeratMarketRegisterDialogController.IsListableCandidate(unusedScore, 0, t.Items, _ => true), Is.False, "score, no account");
        zeroAccDesign.Record.Ugc.AccountId = 10;
        Assert.That(MeratMarketRegisterDialogController.IsListableCandidate(zeroAccDesign, 10, t.Items, _ => true), Is.True);
        Assert.That(MeratMarketRegisterDialogController.IsListableCandidate(zeroAccDesign, 0, t.Items, _ => true), Is.False, "design, no account");
        unusedScore.Record.MusicOwnerId = 11;
        Assert.That(MeratMarketRegisterDialogController.IsListableCandidate(unusedScore, 10, t.Items, _ => true), Is.False, "another account's score");
    }

    /// <summary>FUN_1406a5a50 (meratmarketbasketinfo.cpp:2597): a blueprint goes by its own uid and account, not its look's, and a
    /// look that is the template or blocked is refused.</summary>
    [Test, GameData]
    public void RegisterCandidateReadsTheBlueprintAndTheLooksState()
    {
        var (t, _) = Tables();
        bool Lists(int type, UgcLook look, UgcBlueprint plan)
        {
            var item = Ms2.Ui.Items.Item.Create(new Ms2.Ui.Items.ItemData { Id = 11400005, Type = type, UccMesh = type == 1 ? "mesh" : "", EnableRegisterMeratMarket = true }, 1);
            item.Record = new EquipItem { Id = 11400005, Uid = 205, HasUgc = true, Ugc = look, Blueprint = plan };
            return MeratMarketRegisterDialogController.IsListableCandidate(item, 10, t.Items, _ => true);
        }
        Assert.That(Lists(0x16, new UgcLook(), new UgcBlueprint { Uid = 7, AccountId = 10 }), Is.True);
        Assert.That(Lists(0x16, new UgcLook { Uid = 5, AccountId = 10 }, new UgcBlueprint { Uid = 7, AccountId = 11 }), Is.False);
        Assert.That(Lists(0x16, new UgcLook { Uid = 5, AccountId = 10 }, new UgcBlueprint { AccountId = 10 }), Is.False);
        Assert.That(Lists(1, new UgcLook { Uid = 5, AccountId = 10 }, null), Is.True);
        foreach (int type in new[] { 1, 0x16 })
            foreach (var look in new[] { new UgcLook { Uid = 1, AccountId = 10 }, new UgcLook { Uid = 5, AccountId = 10, State = 1 }, new UgcLook { Uid = 5, AccountId = 10, State = 2 } })
                Assert.That(Lists(type, look, new UgcBlueprint { Uid = 7, AccountId = 10 }), Is.False, $"type {type} uid {look.Uid} state {look.State}");
    }

    [Test, GameData]
    public void RandomSaleExpiryChecksRandomSaleDayForBuyAndPick()
    {
        var (t, model) = Tables();
        long now = 1_700_100_000L;
        var sent = new List<IOutPacket>();
        var notices = new List<string>();
        MarketBillParam opened = null;
        var c = new MeratMarketDialogController
        {
            Categories = ShopCategoryTable.Of(packs),
            Send = sent.Add,
            Notice = notices.Add,
            BlueBalance = () => 10000,
            OpenMarketBill = p => opened = p,
            Buyer = new MeratBuyer { HasPlayer = () => true, JobGroup = () => 10, Level = () => 50, LevelCap = () => 99, ServerTime = () => now },
        };
        var (h, _, _) = Load(c, model);

        var randProd = new MeratProduct
        {
            Kind = 0, Key = new MeratKey(7050, 0),
            Premium = new MeratPremiumProduct
            {
                Id = 7050, Type = 7, ItemId = 11400003, Grade = 1, Currency = 1,
                Price = 1000, SalePrice = 800, JobFlags = 0xfff,
                RandomSale = 1, RandomSaleDay = now - 86400L, // yesterday -> expired
            },
        };
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x65, Page = 0, Products = new List<MeratProduct> { randProd } });
        sent.Clear(); notices.Clear();

        // Expired yesterday coupon: OnClickBuy refuses with s_meratmarket_error_random_expired
        c.OnCallback("OnClickBuy", new object[] { h.Obj(("productOID", "P_7050")) });
        Assert.That(opened, Is.Null, "expired random coupon must not open buy bill");
        Assert.That(notices, Has.Count.EqualTo(1));
        Assert.That(notices.Last(), Is.EqualTo(t.Common("s_meratmarket_error_random_expired") ?? ""));

        // Expired yesterday coupon: OnClickRandomSalePick sends mode 0x72 to roll a new coupon
        notices.Clear();
        c.OnCallback("OnClickRandomSalePick", new object[] { h.Obj(("productOID", "P_7050")) });
        var pickReq = sent.OfType<MeretMarketRandomCouponPickRequest>().Single();
        Assert.That((pickReq.ProductId, pickReq.Type), Is.EqualTo((7050, (byte)7)));

        // Today's coupon: OnClickRandomSalePick refuses with s_meratmarket_error_random_already_exist, OnClickBuy opens bill
        randProd.Premium.RandomSaleDay = now;
        sent.Clear(); notices.Clear();
        c.OnCallback("OnClickRandomSalePick", new object[] { h.Obj(("productOID", "P_7050")) });
        Assert.That(sent.OfType<MeretMarketRandomCouponPickRequest>(), Is.Empty);
        Assert.That(notices, Has.Count.EqualTo(1));
        Assert.That(notices.Last(), Is.EqualTo(t.Common("s_meratmarket_error_random_already_exist") ?? ""));

        c.OnCallback("OnClickBuy", new object[] { h.Obj(("productOID", "P_7050")) });
        Assert.That(opened, Is.Not.Null);
    }

    [Test, GameData]
    public void SearchByCategoryUsesSelectedCategoryIndexAndSearchFromItemLink()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController
        {
            Categories = ShopCategoryTable.Of(packs),
            Send = sent.Add,
        };
        var (h, errs, tick) = Load(c, model);

        // Pre-load BuildQueryObject inspection: selectedCategoryIndex matches StaticTabsWithDepth(100000) index of 40600 (index 1)
        var c2 = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = sent.Add };
        int expectedIdx = c2.FindCategoryIndex(1, 40600);
        Assert.That(expectedIdx, Is.EqualTo(1), "40600 is at index 1 of tab 1 category list (100000) on both KMS and GMS2");
        Assert.That(c2.FindCategoryIndex(3, 200), Is.GreaterThan(0), "category 200 resolves to its index in tab 3 list (110000)");
        Assert.That(c2.FindCategoryIndex(8, 1), Is.EqualTo(0), "tab 8 resolves selectedCategoryIndex to 0");

        // Re-seed pending query before invoking BuildQueryObject to check exact serialized keys
        c.CloseAtOnce();
        c.SearchByCategory(1, 40600);
        var qObj = c.BuildQueryObject();
        Assert.That(Ms2.Avm2.Rt.IsNullish(h.Get(qObj, "categoryIndex")), Is.True, "BuildQuery must not emit old 'categoryIndex' key");
        Assert.That((int)Ms2.Avm2.Rt.ToNumber(h.Get(qObj, "selectedCategoryIndex")), Is.EqualTo(expectedIdx));
        Assert.That((int)Ms2.Avm2.Rt.ToNumber(h.Get(qObj, "selectedTab")), Is.EqualTo(1));

        // On an already-loaded dialog, SearchByCategory(1, 40600) invokes searchFromItemLink (switching tab 1 + highlighting index 1 -> 40600)
        var (_, errs2, tick2) = Load(c2, model);
        tick2();
        sent.Clear();
        c2.SearchByCategory(1, 40600);
        tick2();
        c2.Tick();
        Assert.That(c2.Tab, Is.EqualTo(1));
        Assert.That(c2.Category, Is.EqualTo(40600));
        var req = sent.OfType<MeretMarketSearchRequest>().Single();
        Assert.That((req.Mode, req.Cond.A), Is.EqualTo(((byte)0x1b, 40600)));
        Assert.That(errs2.Where(e => !e.Contains("TreeViewDataProvider")), Is.Empty);
        Assert.That(errs, Is.Empty);
    }

    [Test, GameData]
    public void SearchByKeyHoldsTheKeyAndExactFlagAsMarketSnAndIsUgc()
    {
        var (_, model) = Tables();
        var c = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = _ => { } };
        var (h, errs, _) = Load(c, model);
        c.CloseAtOnce();

        // SearchByKey (@0x14130f9e0, uimeratmarketdialog.cpp:6539): the sort key is marketSN, the exact flag isUgc, tab 8, index 0.
        c.SearchByKey("30004567", true, "", 40600);
        var q = c.BuildQueryObject();
        Assert.That(Ms2.Avm2.Rt.ToString(h.Get(q, "marketSN")), Is.EqualTo("30004567"));
        Assert.That(Ms2.Avm2.Rt.ToBoolean(h.Get(q, "isUgc")), Is.True);
        Assert.That((int)Ms2.Avm2.Rt.ToNumber(h.Get(q, "selectedTab")), Is.EqualTo(8));
        Assert.That((int)Ms2.Avm2.Rt.ToNumber(h.Get(q, "selectedCategoryIndex")), Is.EqualTo(0));
        Assert.That(Ms2.Avm2.Rt.IsNullish(h.Get(q, "searchText")), Is.True, "category 0: no searchText (:1681)");
    }

    /// <summary>RunQuery (@0x141308de0, uimeratmarketdialog.cpp:5224-5230) on a closed dialog (vfunc_55): the query's tab becomes
    /// the tab to open on (m_250) and the market opens (CUIService::OpenDialog(0x4ec1)); the opened market loads on that tab with
    /// the query. An open dialog whose movie has not loaded holds the tab without opening anything.</summary>
    [Test, GameData]
    public void AQueryOnAClosedMarketOpensTheMarketOnTheQuerysTab()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        MeratMarketDialogController reopened = null;
        int opens = 0;
        var c = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = sent.Add };
        c.OpenDialog = () =>
        {
            opens++;
            return reopened = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = sent.Add, OpenTab = 2 };
        };
        Load(c, model);

        c.SearchByCategory(1, 40600);                          // loaded and open: searchFromItemLink, nothing opens
        Assert.That(opens, Is.EqualTo(0));

        c.CloseAtOnce();
        Assume.That(c.IsClosed, Is.True);
        c.SearchByCategory(1, 40600);
        Assert.That(opens, Is.EqualTo(1), "a closed dialog's query opens the market (0x4ec1)");
        Assert.That(reopened, Is.Not.Null);
        Assert.That(c.OpenTab, Is.EqualTo(1), "m_250 = m_query.m_44");

        var (_, errs, tick) = Load(reopened, model);
        tick();
        sent.Clear();
        reopened.Tick();
        Assert.That(reopened.Tab, Is.EqualTo(1), "the opened market loads on the query's tab, not the one it was opened with");
        Assert.That(reopened.Category, Is.EqualTo(40600));
        var req = sent.OfType<MeretMarketSearchRequest>().Single();
        Assert.That((req.Mode, req.Cond.A), Is.EqualTo(((byte)0x1b, 40600)));
        Assert.That(errs.Where(e => !e.Contains("TreeViewDataProvider")), Is.Empty);
        Assert.That(opens, Is.EqualTo(1), "the opened market runs the query without opening again");
    }

    /// <summary>DefaultTab (@0x14130abd0, uimeratmarketdialog.cpp:5605-5608): a query held before the load opens on its own tab
    /// (ResolveTab(m_250)) with no limited check, so a limited-tab query opens on the limited tab with no limited product on sale.</summary>
    [Test, GameData]
    public void AHeldLimitedTabQueryOpensOnTheLimitedTabWithoutALimitedProduct()
    {
        var (_, model) = Tables();
        var c = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = _ => { } };
        c.SearchByCategory(7, 0);
        Assume.That(c.OpenTab, Is.EqualTo(7));
        Load(c, model);
        Assert.That(c.Tab, Is.EqualTo(7), "the held query's tab, no ResolveTab(0) fallback");
    }

    /// <summary>DefaultTab (@0x14130abd0, uimeratmarketdialog.cpp:5605-5610): a held query is checked before the running
    /// MeratMarketOpenTab event, so the query's tab beats the event's tab.</summary>
    [Test, GameData]
    public void AHeldQuerysTabBeatsTheOpenTabEvent()
    {
        var (_, model) = Tables();
        var c = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = _ => { }, EventTab = () => "red" };
        c.SearchByCategory(1, 40600);
        Load(c, model);
        Assert.That(c.Tab, Is.EqualTo(1), "the query's tab, not the event's red tab (2)");
        Assert.That(c.Category, Is.EqualTo(40600));
    }

    [Test, GameData]
    public void SearchByKeyOnALoadedMarketSendsThePremiumSearch()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = sent.Add };
        var (_, errs, tick) = Load(c, model);
        tick();
        sent.Clear();

        c.SearchByKey("30004567,30004568", false, "", 1);
        tick();
        c.Tick();

        // The movie's searchFromItemLink answers onSearchItemLink once per step (the same two calls reach OnSearchItemLink for
        // a text search too, see the .Last() above), so the request is read as "at least one, every one the same ids".
        var reqs = sent.OfType<MeretMarketPremiumIdsRequest>().ToList();
        Assert.That(reqs, Is.Not.Empty);
        Assert.That(reqs.Select(r => r.Ids), Is.All.EqualTo(new[] { 30004567, 30004568 }));
        Assert.That(sent.OfType<MeretMarketUgcIdsRequest>(), Is.Empty, "exact false = premium ids, not the UGC list");
    }

    /// <summary>RunQuery (@0x141308de0, uimeratmarketdialog.cpp:5216-5242) keeps m_query after sending searchFromItemLink (it clears
    /// only when BuildQuery fails, which it never does); ShowSearchPage (@0x14130d390, :6101) reads m_query.IsActive() for the
    /// item-link flag and the empty-result notice (0xa12 / 0xa11), then clears it. A chat link search that finds nothing shows both.</summary>
    [Test, GameData]
    public void AChatLinkSearchWithNoResultShowsTheNoticeAndTheItemLinkFlag()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = sent.Add };
        var (_, errs, tick) = Load(c, model);
        tick();
        c.Held.SearchResultArrived += c.ShowSearchPage;

        c.SearchByKey("30004567", false, "NoSuchProduct", 1);   // searchFromMeratmarket with a product and its name; a name alone sends no search
        tick();
        Assert.That(sent.OfType<MeretMarketFindRequest>(), Is.Not.Empty, "the search the answer belongs to");
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x1b, Page = 1, Count = 0, Total = 0, Products = new List<MeratProduct>() });

        Assert.That(c.LastSearchPage.IsItemLink, Is.True, "m_query.IsActive() when the result arrives");
        Assert.That(c.LastSearchPage.Notice, Is.Not.Null.And.Not.Empty, "the empty-result notice");
        Assert.That(errs, Is.Empty);

        // the query is spent by its page: the next result (a search the player typed) is not an item link
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x1b, Page = 1, Count = 0, Total = 0, Products = new List<MeratProduct>() });
        Assert.That(c.LastSearchPage.IsItemLink, Is.False);
    }

    static MeretMarketBrowse EmptySearchPage() => new() { Mode = 0x1b, Page = 1, Count = 0, Total = 0, Products = new List<MeratProduct>() };

    /// <summary>RequestPending (@0x14130fba0, uimeratmarketdialog.cpp:6576-6581) clears m_query for every search the player starts
    /// (ApplySearchAll :6723, ApplySearch :6660, OnChangePageRequest :3568): an unspent link query does not reach the next page.</summary>
    [Test, GameData]
    public void APlainSearchAfterAnUnspentLinkQueryIsNotAnItemLink()
    {
        var (_, model) = Tables();
        var c = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = _ => { } };
        var (h, errs, tick) = Load(c, model);
        tick();
        c.Held.SearchResultArrived += c.ShowSearchPage;

        c.SearchByKey("", false, "OldLink", 1);
        tick();
        h.Set(h.Child("m_inputSearchAll"), "text", "Sword");
        c.OnCallback("onClickSearchAll", new object[] { h.Obj() });
        tick();
        c.Tick();
        c.Held.Apply(EmptySearchPage());

        Assert.That(c.LastSearchPage.IsItemLink, Is.False);
        Assert.That(c.LastSearchPage.Notice, Does.Contain("Sword").And.Not.Contain("OldLink"));
        Assert.That(errs, Is.Empty);
    }

    [Test, GameData]
    public void ACategoryBrowseAfterALinkQueryIsNotAnItemLink()
    {
        var (_, model) = Tables();
        var c = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = _ => { } };
        var (_, errs, tick) = Load(c, model);
        tick();
        c.Held.SearchResultArrived += c.ShowSearchPage;

        c.SearchByCategory(1, 40600);                          // the movie answers with onChangeCategory -> ChangeList -> RequestPending
        tick();
        c.Tick();
        c.Held.Apply(EmptySearchPage());

        Assert.That(c.LastSearchPage.IsItemLink, Is.False);
        Assert.That(c.LastSearchPage.Notice, Is.Null);
        Assert.That(errs, Is.Empty);
    }

    /// <summary>OnLoadComplete (@0x1412ec0b0, uimeratmarketdialog.cpp:614-685) never calls RunQuery: a query held before the open
    /// reaches the movie once, as LoadTab's searchItemLinkData.</summary>
    [Test, GameData]
    public void AQueryHeldBeforeTheOpenSendsOneSearch()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = sent.Add };
        c.SearchByText("Alliance Ticket");
        var (_, errs, tick) = Load(c, model);
        tick();
        c.Tick();

        Assert.That(sent.OfType<MeretMarketSortedSearchRequest>().Count(), Is.EqualTo(1));
        Assert.That(errs, Is.Empty);
    }

    [Test, GameData]
    public void MarketControllersIdleTickAllocatesZeroBytes()
    {
        var (_, model) = Tables();
        var market = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = _ => { } };
        Load(market, model);
        market.Tick();
        Assert.That(Ms2Godot.Tests.Alloc.Least(() => { for (int i = 0; i < 100; i++) market.Tick(); }), Is.EqualTo(0),
            "MeratMarketDialogController.Tick must allocate 0 B when idle");

        var bp = new BlueprintMarketDialogController { Send = _ => { } };
        Load(bp, model);
        bp.Tick();
        Assert.That(Ms2Godot.Tests.Alloc.Least(() => { for (int i = 0; i < 100; i++) bp.Tick(); }), Is.EqualTo(0),
            "BlueprintMarketDialogController.Tick must allocate 0 B when idle");

        var reg = new MeratMarketRegisterDialogController { Send = _ => { }, PlaySound = _ => { } };
        Load(reg, model);
        reg.Tick();
        Assert.That(Ms2Godot.Tests.Alloc.Least(() => { for (int i = 0; i < 100; i++) reg.Tick(); }), Is.EqualTo(0),
            "MeratMarketRegisterDialogController.Tick must allocate 0 B when idle");
    }

    /// <summary>
    /// UIMeratMarketDialog::vfunc_28 (@0x1412ea0e0, uimeratmarketdialog.cpp:715) -> m_spAvatar->vfunc_27:
    /// UIAvatarBase::vfunc_27 (@0x1418b9390, uiavatarbase.cpp:513) handles OnAvatarMouseDown/Move/Wheel and drops
    /// OnAvatarMouseUp; UIAvatarPC::vfunc_27 (@0x1418bac20, uiavatarbase.cpp:986) handles OnAvatarSkinColor and
    /// OnAvatarClickPose on PC avatar slots (models 0 and 1 only). Runtime failing-before test on base.
    /// </summary>
    [Test, GameData]
    public void MeratMarketHandlesAvatarCallbacksAndDropsMouseUpAndNonPcSkinPose()
    {
        var (_, model) = Tables();
        var c = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = _ => { } };
        Load(c, model);

        Assert.That(c.OnCallback("OnAvatarMouseDown", new object[] { 1 }), Is.True);
        Assert.That(c.OnCallback("OnAvatarMouseMove", new object[] { 20, 0, 1 }), Is.True);
        Assert.That(c.OnCallback("OnAvatarMouseWheel", new object[] { 1 }), Is.True);
        Assert.That(c.OnCallback("OnAvatarMouseUp", Array.Empty<object>()), Is.False, "UIAvatarBase::vfunc_27 drops OnAvatarMouseUp");
        Assert.That(c.OnCallback("OnAvatarSkinColor", new object[] { 0xFFFFCCAAu, 0xFFDDAA88u }), Is.True);
        Assert.That(c.OnCallback("OnAvatarClickPose", new object[] { 2 }), Is.True);

        // Switching to mannequin (slot 1 = m_spMyAvatarPC, still UIAvatarPC) keeps skin/pose active
        c.OnCallback("OnChangeModel", new object[] { 1 });
        Assert.That(c.OnCallback("OnAvatarSkinColor", new object[] { 0xFFEEBB99u, 0xFFCC9977u }), Is.True);
        Assert.That(c.OnCallback("OnAvatarClickPose", new object[] { 1 }), Is.True);

        // Non-PC preview models (slot 2 cube, slot 3 ridee, slot 4 pet) keep mouse turn/zoom but drop PC-only skin/pose
        foreach (int nonPc in new[] { 2, 3, 4 })
        {
            c.OnCallback("OnChangeModel", new object[] { nonPc });
            Assert.That(c.OnCallback("OnAvatarMouseDown", new object[] { 1 }), Is.True);
            Assert.That(c.OnCallback("OnAvatarSkinColor", new object[] { 0xFF112233u, 0xFF445566u }), Is.False);
            Assert.That(c.OnCallback("OnAvatarClickPose", new object[] { 0 }), Is.False);
        }
    }

    /// <summary>
    /// Verifies AvatarControl angle/zoom updates, OnAvatarSkinColor/OnAvatarClickPose events, and FUN_1418bee30(&amp;data, 10000)
    /// skin colour list population on load (uimeratmarketdialog.cpp:650, uiavatarbase.cpp:2093).
    /// </summary>
    [Test, GameData]
    public void MeratMarketAvatarStateEventsAndSkinColorsList()
    {
        var (t, model) = Tables();
        var skins = new List<(uint, uint)>();
        var poses = new List<int>();
        var zooms = new List<bool>();
        var c = new MeratMarketDialogController
        {
            Categories = ShopCategoryTable.Of(packs),
            Send = _ => { },
            PlayerSkinColor = () => (0xFFF0D0B0u, 0xFFD0B090u),
        };
        c.AvatarSkinColorChanged += (c0, c1) => skins.Add((c0, c1));
        c.AvatarPoseChanged += poses.Add;
        Load(c, model);

        Assert.That(c.Avatar, Is.Not.Null);
        c.Avatar.Zoom += zooms.Add;
        float startZ = c.Avatar.Angle.Z;
        c.OnCallback("OnAvatarMouseDown", new object[] { 1 });
        c.OnCallback("OnAvatarMouseMove", new object[] { 40, 0, 1 });
        Assert.That(c.Avatar.Angle.Z, Is.Not.EqualTo(startZ), "right-drag must rotate preview avatar");
        c.OnCallback("OnAvatarMouseWheel", new object[] { 1 });
        c.OnCallback("OnAvatarMouseWheel", new object[] { -1 });
        Assert.That(zooms, Is.EqualTo(new[] { true, false }));

        c.OnCallback("OnAvatarSkinColor", new object[] { 0xFFFFCCAAu, 0xFFDDAA88u });
        Assert.That(c.AvatarSkinColor, Is.EqualTo((0xFFFFCCAAu, 0xFFDDAA88u)));
        Assert.That(skins, Is.EqualTo(new[] { (0xFFFFCCAAu, 0xFFDDAA88u) }));

        c.OnCallback("OnAvatarClickPose", new object[] { 3 });
        Assert.That(c.AvatarPose, Is.EqualTo(3));
        Assert.That(poses, Is.EqualTo(new[] { 3 }));

        // Palette 10000 exists in both KMS and GMS2 data
        Assert.That(t.ColorPalettes.Rows(10000), Is.Not.Empty);

        c.CloseAtOnce();
        Assert.That(c.Avatar, Is.Null);
        Assert.That(c.AvatarSkinColor, Is.Null);
        Assert.That(c.AvatarPose, Is.EqualTo(0));
    }

    /// <summary>
    /// Money/confirm paths send only after confirm and never repeat on double-click of the confirm box:
    /// UIMeratMarketRegisterDialog::FUN_141319100 (@0x141319100) and UIMeratMarketDialog MyShop cancel/relist/remove confirms.
    /// </summary>
    [Test, GameData]
    public void RegisterAndMyShopConfirmCallbacksDoNotRepeatOnDoubleClick()
    {
        var (_, model) = Tables();
        var item = Ms2.Ui.Items.Item.Create(new Ms2.Ui.Items.ItemData { Id = 11000000, Type = 0x16 }, 0);
        item.Uid = 77;
        var (reg, _, regSent, terms) = Register(model, item);
        reg.OnCallback("onClickRegister", RegisterArgs(reg, 77));
        Assert.That(regSent, Is.Empty, "must not send before terms confirm");
        Assert.That(terms(), Is.Not.Null);
        terms()(0, null);
        terms()(0, null);
        Assert.That(regSent.OfType<MeretMarketAddProductRequest>().Count(), Is.EqualTo(1),
            "double-clicking OK on register terms box must send only once");

        // Cancel on terms box sends nothing even if followed by a stray OK
        regSent.Clear();
        reg.OnCallback("onClickRegister", RegisterArgs(reg, 77));
        terms()(1, null);
        terms()(0, null);
        Assert.That(regSent, Is.Empty, "cancelling register terms must consume pending request");

        // MyShop cancel sale (0x0f), free relist (0x13), and remove sale (0x0e) confirm boxes
        var marketSent = new List<IOutPacket>();
        var marketBoxes = new List<MessageBoxData>();
        var market = new MeratMarketDialogController
        {
            Categories = ShopCategoryTable.Of(packs),
            Send = marketSent.Add,
            ShowData = marketBoxes.Add,
        };
        Load(market, model);
        market.ChangeTab(4);
        var selling = new MeratProduct
        {
            Kind = 1,
            Key = new MeratKey(0, 501),
            Ugc = new MeratUgcProduct { Uid = 501, State = 2, ItemId = 11000000 },
        };
        var expired = new MeratProduct
        {
            Kind = 1,
            Key = new MeratKey(0, 502),
            Ugc = new MeratUgcProduct { Uid = 502, State = 3, SellKind = 3, ItemId = 11000000 },
        };
        market.Held.Apply(new MeretMarketBrowse { Mode = 0x0b, Products = new List<MeratProduct> { selling, expired } });
        marketSent.Clear();

        market.OnCallback("onClickStopSale", new object[] { "U_501", 0 });
        Assert.That(marketSent, Is.Empty);
        var cancelBox = marketBoxes.Last();
        cancelBox.Callback(0, cancelBox);
        cancelBox.Callback(0, cancelBox);
        Assert.That(marketSent.OfType<MeretMarketProductRequest>().Count(p => p.Mode == 0x0f), Is.EqualTo(1));

        market.OnCallback("onClickReSale", new object[] { "U_502" });
        var relistBox = marketBoxes.Last();
        relistBox.Callback(0, relistBox);
        relistBox.Callback(0, relistBox);
        Assert.That(marketSent.OfType<MeretMarketIdRequest>().Count(p => p.Mode == 0x13), Is.EqualTo(1));

        market.OnCallback("onClickRemove", new object[] { "U_502", 1 });
        var removeBox = marketBoxes.Last();
        removeBox.Callback(0, removeBox);
        removeBox.Callback(0, removeBox);
        Assert.That(marketSent.OfType<MeretMarketProductRequest>().Count(p => p.Mode == 0x0e), Is.EqualTo(1));
    }

    [Test, GameData]
    public void BlueprintMarketPopulatesSortDropdownHandlesClickOutDataSavedPreviewAndIcons()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        MarketBillParam bill = null;
        var c = new BlueprintMarketDialogController
        {
            Send = sent.Add,
            OpenMarketBill = b => bill = b,
            BlueBalance = () => 10000,
            RequestProductIcon = _ => true,
            DefaultUgcIconPath = "ugc_default.png",
        };
        c.SetSavedQuery(801L, "Villa");
        var (h, _, _) = Load(c, model);

        // FUN_140ec0700(&data, 1) (uiblueprintmarketdialog.cpp:212): sort dropdown has 3 UGC sort options (4, 1, 6).
        var sort = h.Child("m_sort");
        var dp = h.Get(sort, "dataProvider");
        Assert.That((int)Rt.ToNumber(h.Get(dp, "length")), Is.EqualTo(3), "m_sort must have 3 UGC sort entries");

        // Tick sends Find 0x1d and retains SavedId/SavedText until browse arrives.
        c.Tick();
        Assert.That(sent.OfType<MeretMarketFindRequest>().Count(), Is.EqualTo(1));
        Assert.That(c.SavedId, Is.EqualTo(801L));

        // Browse populates m_inputSearch from SavedText and auto-previews SavedId (RequestCube 0x44), then clears saved state.
        var bp = Blueprint(801);
        bp.Ugc.ItemId = 11400003;
        bp.Ugc.Price = 200;
        bp.Ugc.State = 2;
        bp.Ugc.User = new MeratUgcUser(0, 99, 88, "", "Builder");
        sent.Clear();
        BlueprintAnswer(c, new MeretMarketBrowse { Mode = 0x1c, Page = 1, PerPage = 8, Count = 1, Total = 1, Products = new List<MeratProduct> { bp } });
        Assert.That(Rt.ToString(h.Get(h.Child("m_inputSearch"), "text")), Is.EqualTo("Villa"));
        Assert.That(sent.OfType<BlueprintPreviewRequest>().Single().BlueprintUid, Is.EqualTo(bp.Ugc.Blueprint.Uid));
        Assert.That((c.SavedId, c.SavedText), Is.EqualTo((0L, "")));

        // OnClickBuy with real Flash ASClickOutData shape ({ data: { productOID } }) opens MarketBillDialog.
        Assert.That(c.OnCallback("OnClickBuy", new object[] { h.Obj(("data", h.Obj(("productOID", "U_801")))) }), Is.True);
        Assert.That(bill, Is.Not.Null);

        // OnProductChanged, OnProductIconReady (vfunc_ugc_3), and ClearSearchInput run cleanly.
        c.OnProductChanged(bp);
        c.OnProductIconReady(801L, "custom/bp801.png");
        c.ClearSearchInput();
        Assert.That(Rt.ToString(h.Get(h.Child("m_inputSearch"), "text")), Is.EqualTo(""));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void RegisterDialogClearsTagInputsSelectionAndMatchesRegisteredProductByDesignUid()
    {
        var (t, model) = Tables();
        var data = new Ms2.Ui.Items.ItemData { Id = 11400003, Type = 1, UccMesh = "mesh", EnableRegisterMeratMarket = true };
        var d1 = Ms2.Ui.Items.Item.Create(data, 1);
        d1.Uid = 7001;
        d1.Record = new EquipItem { Id = 11400003, Uid = 7001, HasUgc = true, Ugc = new UgcLook { Uid = 9101, AccountId = 10 } };
        var d2 = Ms2.Ui.Items.Item.Create(data, 1);
        d2.Uid = 7002;
        d2.Record = new EquipItem { Id = 11400003, Uid = 7002, HasUgc = true, Ugc = new UgcLook { Uid = 9102, AccountId = 10 } };

        var c = new MeratMarketRegisterDialogController
        {
            Candidates = () => new[] { d1, d2 },
            PlaySound = _ => { },
        };
        var (h, _, _) = Load(c, model);

        // ClearTagInputs empties m_inputTag1..3 (uimeratmarketregisterdialog.cpp:467).
        foreach (var n in new[] { "m_inputTag1", "m_inputTag2", "m_inputTag3" })
            if (h.Child(n) is { } inp) h.Set(inp, "text", "tag");
        c.ClearTagInputs();
        foreach (var n in new[] { "m_inputTag1", "m_inputTag2", "m_inputTag3" })
            if (h.Child(n) is { } inp) Assert.That(Rt.ToString(h.Get(inp, "text")), Is.EqualTo(""));

        // ClearSelectedItem drops Selected (uimeratmarketregisterdialog.cpp:933).
        c.OnCallback("OnChangeSelectedIndex", new object[] { 0, false, h.Obj() });
        Assert.That(c.Selected, Is.SameAs(d1));
        c.ClearSelectedItem();
        Assert.That(c.Selected, Is.Null);

        // ItemRegistered(MeratProduct) finds item by UGC Look uid (FindItemIndex @0x1413197a0, :585-609) and moves it to listed end.
        var registered = new MeratProduct
        {
            Kind = 1,
            Key = new MeratKey(0, 9999),
            Ugc = new MeratUgcProduct { Uid = 9999, ItemId = 11400003, Look = new UgcLook { Uid = 9101 } },
        };
        Assert.That(c.AlreadyIndex, Is.EqualTo(2));
        c.ItemRegistered(registered);
        Assert.That(c.AlreadyIndex, Is.EqualTo(1));
        Assert.That(c.Items[1], Is.SameAs(d1));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void BlueprintMarketSetSavedQueryWithZeroIdDoesNotSendFindRequest()
    {
        // uiblueprintmarketdialog.h:38 (IsEmpty is m_nId == 0): SavedId == 0 with non-empty SavedText must not send mode 0x1d.
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new BlueprintMarketDialogController { Send = sent.Add };
        c.SetSavedQuery(0L, "Villa");
        var (h, _, _) = Load(c, model);
        c.Tick();
        Assert.That(sent.OfType<MeretMarketFindRequest>(), Is.Empty);
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void WalletRefreshesBlueAndRedMeratWhileOpen()
    {
        // uimeratmarketdialog.cpp:1244-1255 (vfunc_oa0_14 / vfunc_oa0_15): updateBlueMerat / updateRedMerat on wallet changes.
        var (_, model) = Tables();
        long blue = 200_000, red = 5_000;
        var c = new MeratMarketDialogController
        {
            Feature = _ => true,
            RedEnabled = true,
            BlueBalance = () => blue,
            RedBalance = () => red,
        };
        var (h, _, _) = Load(c, model);
        var bottom = h.Child("m_bottomMerat");
        Assert.That(bottom, Is.Not.Null);
        var blueField = h.Get(bottom, "m_blueMerat");
        var redField = h.Get(bottom, "m_redMerat");
        Assert.That(Rt.ToString(h.Get(blueField, "text")), Is.EqualTo("200,000"));
        if (redField is not null and not Undefined)
            Assert.That(Rt.ToString(h.Get(redField, "text")), Is.EqualTo("5,000"));

        blue = 199_400;
        model.Notify(StatusEvent.Merat);
        Assert.That(Rt.ToString(h.Get(blueField, "text")), Is.EqualTo("199,400"), "blue merat text updates live while dialog is open");

        red = 4_900;
        model.Notify(StatusEvent.RedMerat);
        if (redField is not null and not Undefined)
            Assert.That(Rt.ToString(h.Get(redField, "text")), Is.EqualTo("4,900"), "red merat text updates live while dialog is open");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void OnRegisterItemPopulatesMyShopSellCountAndPeriod()
    {
        // uimeratmarketdialog.cpp:6265, :7189 (Unk_MmViewScope::Set m_bDebug=true): My Shop registerItemComplete rows carry sellCount & period.
        var (_, model) = Tables();
        model.HasLocalPlayer = true;
        var c = new MeratMarketDialogController
        {
            Feature = _ => true,
            OpenTab = 4,
        };
        var (h, _, _) = Load(c, model);
        var page = c.Page(4);
        Assert.That(page, Is.Not.Null, "My Shop page created");
        var product = new MeratProduct
        {
            Kind = 1,
            Key = new MeratKey(0, 777),
            Ugc = new MeratUgcProduct
            {
                Uid = 777,
                ItemId = 11400003,
                Price = 600,
                State = 1,
                SalesCount = 3,
                SaleEnd = 1_700_000_000,
                Title = "TestUgc",
            },
        };
        c.OnRegisterItem(product);
        var list = h.Get(page, "m_itemList");
        var dp = h.Get(list, "dataProvider");
        int len = (int)Rt.ToNumber(h.Get(dp, "length"));
        Assert.That(len, Is.GreaterThanOrEqualTo(1));
        var row = h.Invoke(dp, "requestItemAt", len - 1);
        string sellCount = Rt.ToString(h.Get(row, "sellCount")) ?? "";
        string period = Rt.ToString(h.Get(row, "period")) ?? "";
        Assert.That(sellCount, Is.Not.Empty.And.Not.EqualTo("undefined").And.Not.EqualTo("count"), "My Shop row must supply sellCount");
        Assert.That(sellCount, Does.Contain("3"));
        Assert.That(period, Is.Not.Empty.And.Not.EqualTo("undefined"), "My Shop row must supply period");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    public void UgcProductIconsMapsPathsBoundsConcurrencyDeduplicatesAndSkipsFailed()
    {
        Assert.That(UgcProductIcons.ItemIconKey("item/ms2/01/13100319/42.m2u"), Is.EqualTo("itemicon/ms2/01/13100319/42.png"));
        Assert.That(UgcProductIcons.ItemIconKey("itemicon/ms2/01/13100319/42.png"), Is.EqualTo("itemicon/ms2/01/13100319/42.png"));
        Assert.That(UgcProductIcons.ItemIconKey("other/ms2/01/13100319/42.m2u"), Is.EqualTo(""));
        Assert.That(UgcProductIcons.BlueprintIconKey("blueprint/ms2/01/900/900.png"), Is.EqualTo("blueprint/ms2/01/900/900_icon.png"));
        Assert.That(UgcProductIcons.BlueprintIconKey("blueprint/ms2/01/900/900_icon.png"), Is.EqualTo("blueprint/ms2/01/900/900_icon.png"));
        Assert.That(UgcProductIcons.FileName(UgcProductIcons.ItemIconKind, "item/ms2/01/13100319/42.m2u"), Is.EqualTo("ms201_13100319_42.png"));
        Assert.That(UgcProductIcons.FileName(UgcProductIcons.BlueprintIconKind, "blueprint/ms2/01/900/900.png"), Is.EqualTo("ms201_900_900_icon.png"));
        Assert.That(UgcProductIcons.FileOfPath("img://icon:./Custom/Download/Icon/ms201_13100319_42.png", out int k1), Is.EqualTo("ms201_13100319_42.png"));
        Assert.That(k1, Is.EqualTo(UgcProductIcons.ItemIconKind));
        Assert.That(UgcProductIcons.FileOfPath("./Custom/Download/Blueprint/ms201_900_900_icon.png", out int k2), Is.EqualTo("ms201_900_900_icon.png"));
        Assert.That(k2, Is.EqualTo(UgcProductIcons.BlueprintIconKind));
        Assert.That(UgcProductIcons.FileOfPath("./Custom/Download/Icon/../evil.png", out _), Is.Null);

        var cached = new HashSet<(int, string)>();
        var started = new List<(int Kind, string Key, string Url, string File)>();
        var ready = new List<(int Kind, string Key, string Path)>();
        var icons = new UgcProductIcons
        {
            Host = "http://ugc.example",
            DefaultIconPath = "ugc_loading.png",
            Exists = (k, f) => cached.Contains((k, f)),
        };
        icons.DownloadRequested += (k, key, url, file) => started.Add((k, key, url, file));
        icons.Ready += (k, key, path) => ready.Add((k, key, path));

        // 18-card page: bounded to MaxInFlight concurrent downloads, remaining queued and drained as each completes.
        for (int i = 1; i <= 18; i++)
        {
            var look = new UgcLook { Flag30 = 1, Url = $"item/ms2/01/13100319/{i}.m2u" };
            bool pending = icons.Request(look, UgcProductIcons.ItemIconKind, out string path, out _);
            Assert.That(pending, Is.True);
            Assert.That(path, Is.EqualTo("ugc_loading.png"));
        }
        Assert.That(icons.InFlightCount, Is.EqualTo(UgcProductIcons.MaxInFlight));
        Assert.That(icons.QueuedCount, Is.EqualTo(18 - UgcProductIcons.MaxInFlight));
        Assert.That(started.Count, Is.EqualTo(UgcProductIcons.MaxInFlight));

        // Redrawing the same 18 cards starts zero extra downloads.
        for (int i = 1; i <= 18; i++)
        {
            var look = new UgcLook { Flag30 = 1, Url = $"item/ms2/01/13100319/{i}.m2u" };
            Assert.That(icons.Request(look, UgcProductIcons.ItemIconKind, out _, out _), Is.True);
        }
        Assert.That(started.Count, Is.EqualTo(UgcProductIcons.MaxInFlight));

        // Completing each in-flight download drains the queue until all 18 finish (17 ok, 1 failed).
        int idx = 0;
        while (idx < started.Count)
        {
            var cur = started[idx++];
            bool ok = idx != 2;
            if (ok) cached.Add((cur.Kind, cur.File));
            icons.Downloaded(cur.Kind, cur.Key, ok);
        }
        Assert.That(started.Count, Is.EqualTo(18));
        Assert.That(ready.Count, Is.EqualTo(17));
        Assert.That(icons.InFlightCount, Is.EqualTo(0));
        Assert.That(icons.QueuedCount, Is.EqualTo(0));

        // Cached item returns local movie path directly with zero downloads; failed item is skipped without re-requesting.
        var okLook = new UgcLook { Flag30 = 1, Url = "item/ms2/01/13100319/1.m2u" };
        Assert.That(icons.Request(okLook, UgcProductIcons.ItemIconKind, out string cachedPath, out _), Is.False);
        Assert.That(cachedPath, Is.EqualTo("./Custom/Download/Icon/ms201_13100319_1.png"));

        var failedLook = new UgcLook { Flag30 = 1, Url = "item/ms2/01/13100319/2.m2u" };
        Assert.That(icons.Request(failedLook, UgcProductIcons.ItemIconKind, out string failedPath, out _), Is.False);
        Assert.That(failedPath, Is.EqualTo(""));
        Assert.That(started.Count, Is.EqualTo(18), "failed icon must not re-download on redraw");

        // Clear (logout) resets failed memory so a later session can try again.
        icons.Clear();
        Assert.That(icons.Request(failedLook, UgcProductIcons.ItemIconKind, out _, out _), Is.True);
        Assert.That(started.Count, Is.EqualTo(19));
    }

    [Test, GameData]
    public void MeratMarketFillProductRowDownloadsUgcIconOnceAndUpdatesMovieOnArrival()
    {
        var (_, model) = Tables();
        var cached = new HashSet<(int, string)>();
        var started = new List<(int Kind, string Key, string Url, string File)>();
        var icons = new UgcProductIcons
        {
            Host = "http://ugc.example",
            DefaultIconPath = "ugc_placeholder.png",
            Exists = (k, f) => cached.Contains((k, f)),
        };
        icons.DownloadRequested += (k, key, url, file) => started.Add((k, key, url, file));

        var held = new MeratHeldProducts();
        var c = new MeratMarketDialogController
        {
            Held = held,
            Categories = ShopCategoryTable.Of(TestData.Packs(DataSets.Dir())),
            ProductIcons = icons,
            OpenTab = 3,
            Buyer = new MeratBuyer { HasPlayer = () => true },
        };
        var (h, _, _) = Load(c, model);
        h.Invoke(h.Entity, "changeTab", 3);
        c.OnCallback("onChangeCategoryOnly", new object[] { 10 });

        var pendingItem = new MeratProduct
        {
            Kind = 1,
            Key = new MeratKey(0, 7001),
            Ugc = new MeratUgcProduct
            {
                Uid = 7001,
                ItemId = 11400003,
                CategoryId = 100,
                HomeCategory = 1,
                Price = 300,
                State = 2,
                Title = "CustomTop",
                Look = new UgcLook { Uid = 7001, Flag30 = 1, Url = "item/ms2/01/11400003/7001.m2u" },
            },
        };
        var cachedItem = new MeratProduct
        {
            Kind = 1,
            Key = new MeratKey(0, 7002),
            Ugc = new MeratUgcProduct
            {
                Uid = 7002,
                ItemId = 11400003,
                CategoryId = 100,
                HomeCategory = 1,
                Price = 400,
                State = 2,
                Title = "CachedTop",
                Look = new UgcLook { Uid = 7002, Flag30 = 1, Url = "item/ms2/01/11400003/7002.m2u" },
            },
        };
        var musicItem = new MeratProduct
        {
            Kind = 1,
            Key = new MeratKey(0, 7003),
            Ugc = new MeratUgcProduct
            {
                Uid = 7003,
                ItemId = 11400003,
                CategoryId = 401,
                HomeCategory = 1,
                Price = 500,
                State = 2,
                Title = "MusicScore",
                Look = new UgcLook { Uid = 7003, Flag30 = 1, Url = "item/ms2/01/11400003/7003.m2u" },
            },
        };
        cached.Add((UgcProductIcons.ItemIconKind, "ms201_11400003_7002.png"));

        held.Apply(new MeretMarketBrowse { Mode = 0x66, Products = new List<MeratProduct> { pendingItem, cachedItem, musicItem } });

        // First draw starts exactly one download (pendingItem); cachedItem uses local path and musicItem is skipped.
        c.BuildItemList(3);
        Assert.That(started.Count, Is.EqualTo(1), "only the uncached non-music UGC item must start a download");
        Assert.That(started[0].Key, Is.EqualTo("itemicon/ms2/01/11400003/7001.png"));
        Assert.That(started[0].Url, Is.EqualTo("http://ugc.example/itemicon/ms2/01/11400003/7001.png"));

        // Redrawing the same list must not trigger another download.
        c.BuildItemList(3);
        Assert.That(started.Count, Is.EqualTo(1), "redraw must not re-request an in-flight icon");

        // Inspect rendered item list dataProvider and live renderer on Designers best page.
        var page3 = c.Page(3);
        var bestPage = h.Get(page3, "m_bestPage");
        var itemList = h.Get(bestPage, "m_itemList");
        h.Invoke(itemList, "validateNow");
        var dp = h.Get(itemList, "dataProvider");
        Assert.That(Rt.ToString(h.Get(h.Get(dp, "0"), "iconPath")), Is.EqualTo("ugc_placeholder.png"));
        Assert.That(Rt.ToString(h.Get(h.Get(dp, "1"), "iconPath")), Is.EqualTo("./Custom/Download/Icon/ms201_11400003_7002.png"));

        var renderer0 = h.Invoke(itemList, "getRendererAt", 0);
        Assert.That(renderer0, Is.Not.Null);
        var icon0 = h.Get(renderer0, "m_icon");
        Assert.That(Rt.ToString(h.Get(h.Get(icon0, "data"), "iconPath")), Is.EqualTo("ugc_placeholder.png"));

        // When the download finishes, updateProductIcon refreshes the waiting card's icon slot in place.
        cached.Add((UgcProductIcons.ItemIconKind, started[0].File));
        icons.Downloaded(started[0].Kind, started[0].Key, true);
        Assert.That(Rt.ToString(h.Get(h.Get(icon0, "data"), "iconPath")), Is.EqualTo("./Custom/Download/Icon/ms201_11400003_7001.png"));
        Assert.That(h.RT.Errors, Is.Empty);

        c.Close();
    }

    [Test]
    public void UgcProductIconsClearCancelsInFlightAndDropsLateCompletionByGeneration()
    {
        var icons = new UgcProductIcons { Host = "http://ugc.example", DefaultIconPath = "ugc_placeholder.png" };
        var started = new List<(int Kind, string Key, int Gen)>();
        var ready = new List<(int Kind, string Key, string Path)>();
        int cancels = 0;
        icons.DownloadRequested += (k, key, _, _) => started.Add((k, key, icons.Generation));
        icons.Ready += (k, key, path) => ready.Add((k, key, path));
        icons.CancelRequested += () => cancels++;

        // Session 1: fill all MaxInFlight slots plus one queued entry.
        for (int i = 1; i <= UgcProductIcons.MaxInFlight + 1; i++)
        {
            var look = new UgcLook { Uid = 8000 + i, Flag30 = 1, Url = $"item/ms2/01/11400003/{8000 + i}.m2u" };
            Assert.That(icons.Request(look, UgcProductIcons.ItemIconKind, out _, out _), Is.True);
        }
        Assert.That(icons.InFlightCount, Is.EqualTo(UgcProductIcons.MaxInFlight));
        Assert.That(icons.QueuedCount, Is.EqualTo(1));
        int gen1 = started[0].Gen;
        string key1 = started[0].Key;
        string key2 = started[1].Key;

        // Logout / server switch cancels in-flight downloads and advances generation.
        icons.Clear();
        Assert.That(cancels, Is.EqualTo(1), "Clear must notify CancelRequested so active HTTP requests are aborted");
        Assert.That(icons.Generation, Is.GreaterThan(gen1));
        Assert.That(icons.InFlightCount, Is.EqualTo(0));
        Assert.That(icons.QueuedCount, Is.EqualTo(0));

        // Session 2: switches server and requests the same keys again (+ one queued).
        started.Clear();
        icons.Host = "http://ugc2.example";
        for (int i = 1; i <= UgcProductIcons.MaxInFlight + 1; i++)
        {
            var look = new UgcLook { Uid = 8000 + i, Flag30 = 1, Url = $"item/ms2/01/11400003/{8000 + i}.m2u" };
            Assert.That(icons.Request(look, UgcProductIcons.ItemIconKind, out _, out _), Is.True);
        }
        Assert.That(icons.InFlightCount, Is.EqualTo(UgcProductIcons.MaxInFlight));
        Assert.That(icons.QueuedCount, Is.EqualTo(1));

        // Late completions (both success and failure) from session 1 must be dropped by generation check.
        icons.Downloaded(UgcProductIcons.ItemIconKind, key1, true, gen1);
        icons.Downloaded(UgcProductIcons.ItemIconKind, key2, false, gen1);
        Assert.That(ready, Is.Empty, "stale pre-logout completion must not fire Ready");
        Assert.That(icons.InFlightCount, Is.EqualTo(UgcProductIcons.MaxInFlight), "stale completion must not remove session 2 in-flight entry");
        Assert.That(icons.QueuedCount, Is.EqualTo(1), "stale completion must not drain session 2 queue");

        // Session 2's own completion fires Ready and drains the queued item.
        int gen2 = started[0].Gen;
        icons.Downloaded(UgcProductIcons.ItemIconKind, key1, true, gen2);
        Assert.That(ready.Count, Is.EqualTo(1));
        Assert.That(ready[0].Key, Is.EqualTo(key1));
        Assert.That(icons.QueuedCount, Is.EqualTo(0));
        Assert.That(icons.InFlightCount, Is.EqualTo(UgcProductIcons.MaxInFlight));
    }

    /// <summary>vfunc_43 (@0x140bbae80, uiblueprintmarketdialog.cpp:303-310): the market sits in the bottom right corner above the
    /// exp bar (21 - 2) and, with feature 0xbd, the adventure bar (21 - 2), on every stage size.</summary>
    [Test, GameData]
    public void TheBlueprintMarketSitsInTheBottomRightCornerAboveTheBars()
    {
        var (_, model) = Tables();
        foreach (bool adventure in new[] { false, true })
        {
            if (adventure) model.Features.Add(MainPlayerInfoController.AdventureLevelFeature);
            else model.Features.Remove(MainPlayerInfoController.AdventureLevelFeature);
            var c = new BlueprintMarketDialogController();
            var (host, errs, _) = Load(c, model);
            Assert.That(errs, Is.Empty);
            foreach (var (w, h) in new[] { (1600, 1200), (1920, 1080) })
            {
                host.Player.StageW = w; host.Player.StageH = h;
                c.Layout(w, h);
                double x = Rt.ToNumber(host.Get(host.Entity, "x")), y = Rt.ToNumber(host.Get(host.Entity, "y"));
                int ew = (int)Rt.ToNumber(host.Get(host.Entity, "width")), eh = (int)Rt.ToNumber(host.Get(host.Entity, "height"));
                TestContext.WriteLine($"adventure {adventure} {w}x{h}: ({x}, {y}), size {ew}x{eh}");
                Assert.That((x, y), Is.EqualTo(((double)(w - ew), (double)(h - eh - (adventure ? 38 : 19)))), $"adventure {adventure} {w}x{h}");
            }
        }
    }
}
