using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The merat market's home page: the banners (CAdBannerManagerCli, ApplyBanners @0x1412ee610), the home rows of the 0x65
/// page list (BuildItemList @0x14130c670 -> FillBannerProducts @0x1412fa370 kind 2), the limited rows (FUN_14130db60), my shop's
/// register / remove / update answers (@0x14130e2e0, @0x14130e560, @0x14130e790), CloseMarketAndClearAds (@0x140d5a290),
/// IsLimitedProduct (@0x14130b170) and the dialog key (vfunc_13 @0x1412e9f10).</summary>
public partial class MeratMarketDialogTests
{
    const long Now = 1_800_000_000;

    static AdBannerData Banner(string id, string type = "merat", int slot = -1, long begin = Now - 10, long end = Now + 10) =>
        new(AdBannerStore.Merat, id, type, "text2", "text3", "url", slot, begin, end);

    static int FindItem(GameTables t, int[] bases, Func<ItemData, bool> want) =>
        bases.SelectMany(b => Enumerable.Range(b, 1500)).FirstOrDefault(id => t.Items.Get(id) is { } d && want(d));

    /// <summary>An item that is neither an equip nor a box, with data on both data sets.</summary>
    static int OtherItem(GameTables t)
    {
        int id = FindItem(t, new[] { 20000000, 20300000, 20100000, 30000000 }, d => !d.IsEquipItem && d.Type != 0x19);
        Assert.That(id, Is.Not.Zero, "a plain item");
        return id;
    }

    /// <summary>An equip for <paramref name="gender"/> only (2: any) with no recommended job.</summary>
    static int Equip(GameTables t, int gender)
    {
        int id = FindItem(t, new[] { 11400000, 11300000, 11500000, 11600000, 11200000 },
            d => d.IsEquipItem && d.GenderLimit == gender && d.RecommendJobs.Count == 0);
        Assert.That(id, Is.Not.Zero, "an equip of gender " + gender);
        return id;
    }

    static MeratPremiumProduct Limit(params int[] items)
    {
        var p = new MeratPremiumProduct { Id = 900, JobFlags = 0xfff, Type = 3 };
        foreach (var i in items) p.LimitProducts.Add(new MeratPremiumProduct { ItemId = i });
        return p;
    }

    /// <summary>The product rows the page's item list shows (its dataProvider, the empty slots of the page left out).</summary>
    static int ListRows(UiHost host, object page)
    {
        var dp = host.Get(host.Get(page, "m_itemList"), "dataProvider");
        int n = (int)Rt.ToNumber(host.Get(dp, "length")), rows = 0;
        for (int i = 0; i < n; i++)
            if (host.Get(dp, i.ToString(System.Globalization.CultureInfo.InvariantCulture)) is { } row && !Rt.IsNullish(row) && !Rt.IsNullish(host.Get(row, "asProductType"))) rows++;
        return rows;
    }

    // ---- held lists ----------------------------------------------------------------------------------------------------

    /// <summary>OnMainPageProducts (0x65, meratmarketman.cpp:2043-2128): page 0 holds the three home groups then the flagged products
    /// in m_228 and hands the open market its page; OnUgcProductsPacket (0x66, :2182-2209) splits by home category into m_228 /
    /// m_248; ClearLists (@0x140d57e40) on close; CloseMarketAndClearAds (@0x140d5a290, uiservice.cpp:1154) drops the lists and
    /// the ads.</summary>
    [Test]
    public void TheHomePageAnswerFillsTheHeldListsUntilTheMarketCloses()
    {
        var h = new MeratHeldProducts();
        var pages = new List<int>();
        h.ListsArrived += pages.Add;
        h.Apply(new MeretMarketBrowse { Mode = 0x65, Page = 0, HomeGroups = new[] { new List<MeratProduct> { Ad(1) }, new() { Ad(2) }, new() }, Products = { Ad(3) } });
        Assert.That(h.Premium.Select(p => p.Premium.Id), Is.EqualTo(new[] { 1, 2, 3 }));
        h.Apply(new MeretMarketBrowse { Mode = 0x65, Page = 1, Products = { Ad(4) } });
        Assert.That(h.Premium.Select(p => p.Premium.Id), Is.EqualTo(new[] { 4 }), "a new page replaces the list");
        Assert.That(pages, Is.EqualTo(new[] { 0, 1 }));

        MeratProduct Ugc(long uid, byte home) { var p = Blueprint(uid); p.Ugc.HomeCategory = home; return p; }
        h.Apply(new MeretMarketBrowse { Mode = 0x66, Products = { Ugc(10, 1), Ugc(11, 2), Ugc(12, 3) } });
        Assert.That((h.Premium.Single().Ugc.Uid, h.Second.Single().Ugc.Uid), Is.EqualTo((10L, 11L)));
        Assert.That(pages.Last(), Is.EqualTo(3));

        h.Apply(Answer(0x67, Ad(500)));
        Assert.That(h.AdProducts, Is.Not.Empty);
        h.CloseMarketAndClearAds();
        Assert.That((h.Premium.Count, h.Second.Count, h.AdProducts.Count), Is.EqualTo((0, 0, 0)));
    }

    /// <summary>OnProductRemoved (0x0e) and OnProductUpdated (0x12 / 0x13) of a held product announce it to the open market.</summary>
    [Test]
    public void ARemovedOrUpdatedHeldProductIsAnnounced()
    {
        var h = new MeratHeldProducts();
        var removed = new List<long>();
        var updated = new List<string>();
        h.Removed += p => removed.Add(p.Ugc.Uid);
        h.Updated += p => updated.Add(p.Ugc.Title);
        h.Apply(Answer(0x0b, Blueprint(7), Blueprint(8)));
        var changed = Blueprint(7);
        changed.Ugc.Title = "renamed";
        h.Apply(Answer(0x12, changed));
        h.Apply(Answer(0x13, Blueprint(99)));
        Assert.That(updated, Is.EqualTo(new[] { "renamed" }), "only a held product");
        h.Apply(new MeretMarketBrowse { Mode = 0x0e, Key = new MeratKey(0, 8), Uid = 1 });
        Assert.That(removed, Is.Empty, "another uid keeps it");
        h.Apply(new MeretMarketBrowse { Mode = 0x0e, Key = new MeratKey(0, 8), Uid = 8 });
        Assert.That(removed, Is.EqualTo(new[] { 8L }));
        Assert.That(h.Count, Is.EqualTo(1));
    }

    // ---- banners -------------------------------------------------------------------------------------------------------

    /// <summary>FUN_14096b540 (adbannermanagercli.cpp:49) -> CollectActiveBanners (:79): the banners of the type's name ("merat",
    /// any case) that are running, of the language's slot first, then of slot -1.</summary>
    [Test]
    public void TheRunningMeratBannersAreTheLanguageSlotThenTheCommonOnes()
    {
        var store = new AdBannerStore();
        store.Apply(new BannerList(new[]
        {
            Banner("common"), Banner("cash", "cash"), Banner("mine", "MERAT", slot: 3), Banner("theirs", slot: 4),
            Banner("late", begin: Now + 1), Banner("ended", end: Now), Banner("first", slot: 3),
        }));
        Assert.That(store.Running(AdBannerStore.Merat, 3, Now).Select(b => b.TypeName), Is.EqualTo(new[] { "mine", "first", "common" }));
        store.Apply(new BannerList(Array.Empty<AdBannerData>()));
        Assert.That(store.Running(AdBannerStore.Merat, 3, Now), Is.Empty, "a new list replaces the old one");
    }

    /// <summary>ApplyBanners (@0x1412ee610, uimeratmarketdialog.cpp:1457) types the banners by their id (0xcf "limited_", 0xd2
    /// "homeproduct_" with feature 0x108, else 0xcc); LoadTab(0) hands the home page the banners and homeBannerShowTick 6000
    /// (uimeratmarketdialog.cpp:2061); BuildItemList(0) with 0x108 (:5974) builds the home rows of the held page list, a hidden
    /// limited set skipped, and links the banner of a product's category to its row.</summary>
    [Test, GameData]
    public void TheHomePageGetsTheBannersAndTheHomeRowsOfThePageAnswer()
    {
        var (t, model) = Tables();
        Assert.That(t.MeratMarketHomeBannerShowTick, Is.EqualTo(6000));
        var banners = new[] { Banner("homeproduct_a"), Banner("limited_b"), Banner("other") };
        var c = new MeratMarketDialogController
        {
            Send = _ => { }, Feature = f => f == 0x108, MeratBanners = () => banners, Buyer = new MeratBuyer { ServerTime = () => Now },
        };
        var (host, errs, tick) = Load(c, model);
        Assert.That(errs, Is.Empty);
        Assert.That((c.FindBanner("homeproduct_a")?.Type, c.FindBanner("limited_b")?.Type, c.FindBanner("other")?.Type),
            Is.EqualTo(((int?)0xd2, (int?)0xcf, (int?)0xcc)));
        Assert.That(c.Tab, Is.EqualTo(0));
        var page = c.Page(0);
        Assert.That(page, Is.Not.Null, "the home page");

        int item = OtherItem(t);
        c.Held.Apply(new MeretMarketBrowse
        {
            Mode = 0x65, Page = 0,
            HomeGroups = new[] { new List<MeratProduct> { Ad(500, p => { p.Category = "homeproduct_a"; p.ItemId = item; }) }, new(), new() },
            Products = { Ad(501), Ad(502, p => { p.Type = 3; p.Flag108 = true; }) },
        });
        c.BuildItemList(0);
        tick();
        Assert.That(errs, Is.Empty);
        Assert.That(ListRows(host, page), Is.EqualTo(2), "two home rows, the hidden set skipped");
        var linked = c.FindBanner("homeproduct_a");
        Assert.That((linked.Product, linked.Key), Is.EqualTo((0, new MeratKey(0, 500))));
    }

    /// <summary>Without feature 0x108 every banner but "limited_" is 0xcc and the home page gets no home rows (the old home's
    /// FillPage rows are STILL-OPEN).</summary>
    [Test, GameData]
    public void WithoutTheNewHomeTheHomeProductBannerIsPlain()
    {
        var (_, model) = Tables();
        var c = new MeratMarketDialogController { Send = _ => { }, MeratBanners = () => new[] { Banner("homeproduct_a") } };
        var (_, errs, _) = Load(c, model);
        Assert.That(errs, Is.Empty);
        Assert.That(c.FindBanner("homeproduct_a")?.Type, Is.EqualTo(0xcc));
    }

    /// <summary>The home row (ASMeratMarketHomeProduct::vfunc_1 @0x1409bfd70): productUIType by the product type, sn, the item's
    /// icon, ugctag false, isPreview in the event period, the changeable extra button of m_n158 2, the banner's look; the limited
    /// row (@0x1409bdea0) has the name and the expired flag.</summary>
    [Test, GameData]
    public void TheHomeAndLimitedRowsCarryTheProductFields()
    {
        var (t, model) = Tables();
        int item = OtherItem(t);
        var env = new MeratRowEnv { Model = model, Now = Now };
        var p = Ad(500, m => { m.Type = 7; m.ItemId = item; m.Value158 = 2; m.Text160 = "https://example.com"; m.Name = "box"; m.Currency = 1; m.Price = 100; m.SalePrice = 80; });
        var home = MeratMarketRows.Home(p, new MeratBanner { Name = "homeproduct_a" }, env);
        Assert.That((home["asProductType"], home["productUIType"], home["sn"], home["ugctag"], home["isPreview"], home["type"]),
            Is.EqualTo((2, 2, 500, false, false, "banner")));
        Assert.That(home["iconPath"], Is.EqualTo(t.Items.Get(item).IconPath));
        Assert.That((home["showExtraButton"], home.ContainsKey("itemName")), Is.EqualTo((true, false)));
        Assert.That((home["price"], home["priceType"]), Is.EqualTo(("100", 1)));
        var limited = MeratMarketRows.Limited(Ad(501, m => { m.Name = "set"; m.BannerTag = 3; m.StartDate = Now + 5; m.EndDate = Now + 50; }), null, env);
        Assert.That((limited["asProductType"], limited["itemName"], limited["type"], limited["bgPath"], limited["expired"]),
            Is.EqualTo((1, "set", "normal", "bg3", true)));
        Assert.That(MeratMarketRows.Home(Blueprint(5), null, env), Is.Null, "a user-designed product has no premium row");
    }

    // ---- the limited tab -----------------------------------------------------------------------------------------------

    /// <summary>IsLimitedProduct (@0x14130b170, uimeratmarketdialog.cpp:5710): the limit set split by SplitPackageItems (:2419); no
    /// item is false, only plain items is true, else an equip the local player can wear (FUN_141b48a20,
    /// uiugcitemeditdialog.cpp:2348).</summary>
    [Test, GameData]
    public void ALimitedProductNeedsAPlainItemOrAnEquipThePlayerWears()
    {
        var (t, model) = Tables();
        var c = new MeratMarketDialogController();
        Load(c, model);
        int plain = OtherItem(t), male = Equip(t, 0), female = Equip(t, 1);
        model.Player.Gender = 0;
        Assert.That(c.IsLimitedProduct(Limit()), Is.False, "an empty set");
        Assert.That(c.IsLimitedProduct(Limit(999999999)), Is.False, "an item without data");
        Assert.That(c.IsLimitedProduct(Limit(plain)), Is.True, "plain items only");
        Assert.That(c.IsLimitedProduct(Limit(male)), Is.True);
        Assert.That(c.IsLimitedProduct(Limit(female)), Is.False, "an equip of the other gender only");
        Assert.That(c.IsLimitedProduct(Limit(plain, female)), Is.False, "the equips decide");
        Assert.That(c.IsLimitedProduct(Limit(female, male)), Is.True);
        model.Player.Gender = 1;
        Assert.That(c.IsLimitedProduct(Limit(female)), Is.True);
        model.HasLocalPlayer = false;
        Assert.That(c.IsLimitedProduct(Limit(female)), Is.False, "no local player");
        Assert.That(c.IsLimitedProduct(Limit(plain)), Is.True, "plain items need no player");
    }

    /// <summary>AddEventTab (@0x1412fb7e0, uimeratmarketdialog.cpp:3112) marks the game menu once (ShowHelper); FUN_14130db60
    /// (:6171) builds the limited rows of the ad products on the limited tab.</summary>
    [Test, GameData]
    public void TheLimitedTabMarksTheMenuAndBuildsItsRows()
    {
        var (t, model) = Tables();
        var marks = new List<bool>();
        var c = new MeratMarketDialogController { OpenTab = 7, ShowHelperMark = marks.Add, Buyer = new MeratBuyer { ServerTime = () => Now } };
        var (host, errs, tick) = Load(c, model);
        int plain = OtherItem(t);
        c.Held.RequestAds(2);
        c.Held.AdProductsArrived += flags => { if ((flags & 2) != 0) c.RefreshLimitedTab(c.Held.AdProducts.Count == 0); };
        c.Held.Apply(Answer(0x67, Ad(500, p => p.LimitProducts.Add(new MeratPremiumProduct { ItemId = plain })), Ad(501)));
        for (int i = 0; i < 5; i++) tick();
        Assert.That(errs, Is.Empty);
        Assert.That(c.Tab, Is.EqualTo(7));
        Assert.That(marks, Is.EqualTo(new[] { true }));
        c.RefreshLimitedTab(false);
        tick();
        Assert.That(marks, Has.Count.EqualTo(1), "marked once");
        Assert.That(ListRows(host, c.Page(7)), Is.EqualTo(2));
    }

    /// <summary>OnSelectLimited (@0x141305e70, :4658): a limited row click ({data, renderer}) previews the set's items
    /// (PreviewBundle @0x1412f1180, :1793): the equips the player wears, one preview slot for the set; a set sold out or off sale
    /// is not previewed, and the row refresh goes to no renderer of the movie (none declares updateItemData).</summary>
    [Test, GameData]
    public void ALimitedRowPreviewsTheSetItemsWhileOnSale()
    {
        var (t, model) = Tables();
        model.Player.Gender = 0;
        var invoked = new List<string>();
        var c = new MeratMarketDialogController { OpenTab = 7, Send = _ => { }, Buyer = new MeratBuyer { ServerTime = () => Now } };
        var (host, errs, tick) = Load(c, model);
        int male = Equip(t, 0), female = Equip(t, 1);
        c.Held.RequestAds(2);
        c.Held.AdProductsArrived += flags => { if ((flags & 2) != 0) c.RefreshLimitedTab(c.Held.AdProducts.Count == 0); };
        var set = Ad(500, p => { p.Type = 3; p.LimitProducts.Add(new MeratPremiumProduct { ItemId = female }); p.LimitProducts.Add(new MeratPremiumProduct { ItemId = male }); });
        var soldOut = Ad(501, p => { p.Type = 3; p.LimitCount = 5; p.SoldCount = 5; p.LimitProducts.Add(new MeratPremiumProduct { ItemId = male }); });
        var offSale = Ad(502, p => { p.Type = 3; p.StartDate = Now + 100; p.EndDate = Now + 200; p.LimitProducts.Add(new MeratPremiumProduct { ItemId = male }); });
        foreach (var ad in new[] { set, soldOut, offSale }) ad.Key = new MeratKey(ad.Premium.Id, 0);   // the premium key the row's "P_id" names
        c.Held.Apply(Answer(0x67, set, soldOut, offSale));
        for (int i = 0; i < 5; i++) tick();
        Assert.That(c.Tab, Is.EqualTo(7));
        host.Invoked += (_, method, _) => invoked.Add(method);

        object Click(int premiumId, bool rowSoldOut = false)
        {
            var row = host.Obj(("productOID", "P_" + premiumId), ("asProductType", 1), ("soldOut", rowSoldOut), ("soldOutBuyLimit", false), ("expired", false));
            return host.Obj(("data", row), ("renderer", host.Invoke(host.Get(c.Page(7), "m_itemList"), "getRendererAt", 0)));
        }

        Assert.That(c.OnCallback("onSelectItem", new[] { Click(501, rowSoldOut: true) }), Is.True);
        Assert.That(c.OnCallback("onSelectItem", new[] { Click(502) }), Is.True);
        Assert.That(c.SelectedProduct, Is.Null, "a set sold out or not on sale yet is not previewed");
        Assert.That(c.PreviewEquip, Is.Empty);
        Assert.That(c.AvatarPreview.Items, Is.Empty);

        Assert.That(c.OnCallback("onSelectItem", new[] { Click(500) }), Is.True);
        Assert.That(c.SelectedProduct, Is.SameAs(set));
        Assert.That(c.AvatarPreview.Items.Select(i => i.ItemId), Is.EqualTo(new[] { male }), "only the equip the player wears is dressed");
        Assert.That(c.PreviewEquip.Count, Is.EqualTo(1), "the set takes one preview slot");
        var (item, product, seller) = c.PreviewEquip.Values.Single();
        Assert.That((item.ItemId, product, seller), Is.EqualTo((male, c.SelectedProduct, 0L)));
        Assert.That(invoked, Has.None.EqualTo("updateItemData"), "the stale rows refresh no renderer: the movie's renderer has no updateItemData");
        Assert.That(errs, Is.Empty);
        Console.WriteLine($"{DataSets.Name}: limited rows {ListRows(host, c.Page(7))}");
    }

    /// <summary>The buy click on the limited tab (OnBuyProduct @0x141305ce0 and ShowBuyBill @0x1413061b0, uimeratmarketdialog.cpp:4640-4700):
    /// the bill of type 3 at once. A random coupon among the ads is neither told to the server, at the click or at the payment, nor
    /// checked for its day, and the click previews nothing.</summary>
    [Test, GameData]
    public void TheBuyClickOnTheLimitedTabOpensTheLimitedBillAndTellsNothing()
    {
        var (t, model) = Tables();
        int plain = OtherItem(t);
        MarketBillParam bill = null;
        var sent = new List<object>();
        var c = new MeratMarketDialogController
        {
            OpenTab = 7, Send = p => sent.Add(p), OpenMarketBill = p => bill = p, Categories = ShopCategoryTable.Of(packs),
            BlueBalance = () => 50000, RedBalance = () => 50000, EmptySlotCount = _ => 5,
            Buyer = new MeratBuyer { HasPlayer = () => true, JobGroup = () => 10, Level = () => 50, LevelCap = () => 99, ServerTime = () => Now },
        };
        c.Purchases.Send = b => { sent.Add(b); return true; };
        var (host, errs, tick) = Load(c, model);
        c.Held.RequestAds(2);
        c.Held.AdProductsArrived += flags => { if ((flags & 2) != 0) c.RefreshLimitedTab(c.Held.AdProducts.Count == 0); };
        MeratProduct Sale(int id, byte type) => new()
        {
            Kind = 0, Key = new MeratKey(id, 0),
            Premium = new MeratPremiumProduct { Id = id, Type = type, ItemId = plain, Grade = 1, Currency = 1, Price = 1000, SalePrice = 800, JobFlags = 0xfff },
        };
        c.Held.Apply(Answer(0x67, Sale(500, 3), Sale(506, 6), Sale(507, 7)));
        for (int i = 0; i < 5; i++) tick();
        Assert.That(c.LimitedShown, Is.True);
        c.OnCallback("onChangeTab", new object[] { 7 });   // the ads hold no limited product: the tab is there, the player opens it
        tick();
        Assert.That((c.Tab, c.Held.AdProducts.Count), Is.EqualTo((7, 3)));
        Assert.Multiple(() =>
        {
            foreach (int id in new[] { 500, 506, 507 })
            {
                bill = null; sent.Clear();
                Assert.That(c.OnCallback("OnClickBuy", new object[] { host.Obj(("productOID", "P_" + id)) }), Is.True);
                Assert.That(sent, Is.Empty, $"{id}: the click");
                Assert.That(bill?.Type, Is.EqualTo(3), $"{id}: the limited bill, also with the coupon's day over");
                Assert.That((bill?.RandomSaleProduct, bill?.RandomCouponProduct), Is.EqualTo(((MeratProduct)null, (MeratProduct)null)), $"{id}");
                Assert.That(c.SelectedProduct, Is.Null, $"{id}: no preview");
                bill?.Buy(bill, new Dictionary<int, long>());
                Assert.That(sent.Select(x => x.GetType()), Is.EqualTo(new[] { typeof(MeretMarketBuy) }), $"{id}: the payment is the buy alone");
                c.Purchases.Cancel();
            }
        });
        Assert.That(errs, Is.Empty);
    }

    // ---- my shop -------------------------------------------------------------------------------------------------------

    /// <summary>OnRegisterItem (@0x14130e2e0, :6262) adds the row on my shop's tab, OnRemoveItem (@0x14130e560, :6287) removes it by
    /// its listing id, OnUpdateItem (@0x14130e790, :6311) closes the register dialog for a product with an item.</summary>
    [Test, GameData]
    public void MyShopFollowsTheRegisterRemoveAndUpdateAnswers()
    {
        var (t, model) = Tables();
        int closed = 0;
        var c = new MeratMarketDialogController { OpenTab = 4, Send = _ => { }, CloseRegisterDialog = () => closed++ };
        var (host, errs, tick) = Load(c, model);
        Assert.That(c.Tab, Is.EqualTo(4));
        int Rows() => ListRows(host, c.Page(4));
        Assert.That(Rows(), Is.Zero);
        c.Held.Registered += c.OnRegisterItem;
        c.Held.Removed += c.OnRemoveItem;
        c.Held.Updated += c.OnUpdateItem;
        c.Held.Apply(Answer(0x0d, Blueprint(7)));
        c.Held.Apply(Answer(0x0d, Blueprint(8)));
        tick();
        Assert.That(Rows(), Is.EqualTo(2));
        Assert.That(Rt.ToString(host.Get(host.Get(c.Page(4), "m_itemCounter"), "text")), Does.Contain("2"), "RefreshMyShop");
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x0e, Key = new MeratKey(0, 7), Uid = 7 });
        tick();
        Assert.That(Rows(), Is.EqualTo(1));
        var noItem = Blueprint(8);
        noItem.Ugc.ItemId = 999999999;
        c.Held.Apply(Answer(0x12, noItem));
        Assert.That(closed, Is.Zero, "no item, no close");
        var withItem = Blueprint(8);
        withItem.Ugc.ItemId = OtherItem(t);
        c.Held.Apply(Answer(0x12, withItem));
        Assert.That(closed, Is.EqualTo(1), "a product with its item");
        Assert.That(errs, Is.Empty);
    }

    /// <summary>OnProductStateChanged (@0x14130deb0, :6217), from 0x15 (meratmarketman.cpp:2379): a stopped listing's my-shop row
    /// takes the new sale state and period through the page's changeState while the market is open.</summary>
    [Test, GameData]
    public void AStoppedListingsMyShopRowTakesTheNewSaleState()
    {
        var (_, model) = Tables();
        var c = new MeratMarketDialogController { OpenTab = 4, Send = _ => { }, CloseRegisterDialog = () => { } };
        var (host, errs, tick) = Load(c, model);
        c.Held.Registered += c.OnRegisterItem;
        c.Held.StateChanged += c.OnProductStateChanged;
        c.Held.Apply(Answer(0x0d, Blueprint(7)));
        tick();
        object Row() => host.Get(host.Get(host.Get(c.Page(4), "m_itemList"), "dataProvider"), "0");
        Assert.That(Rt.ToNumber(host.Get(Row(), "saleState")), Is.Not.EqualTo(4));
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x15, Key = new MeratKey(0, 7), State = 4, SaleKind = 2, Time = 0 });
        tick();
        Assert.That(Rt.ToNumber(host.Get(Row(), "saleState")), Is.EqualTo(4), "changeState");
        Assert.That(Rt.ToString(host.Get(Row(), "period")), Is.EqualTo("-"));
        Assert.That(errs, Is.Empty);
    }

    // ---- the key -------------------------------------------------------------------------------------------------------

    /// <summary>vfunc_13 (@0x1412e9f10, uimeratmarketdialog.cpp:688): Enter / Tab go to the movie's onProcessKey and are taken; a
    /// closed market takes nothing.</summary>
    [Test, GameData]
    public void TheMarketTakesEnterAndTabWhileOpen()
    {
        var (_, model) = Tables();
        var c = new MeratMarketDialogController { Send = _ => { } };
        var (_, errs, tick) = Load(c, model);
        Assert.That((c.Key(true), c.Key(false)), Is.EqualTo((true, true)));
        Assert.That(errs, Is.Empty);
        c.Close();
        for (int i = 0; i < 60 && !c.IsClosed; i++) tick();
        Assert.That(c.IsClosed, Is.True);
        Assert.That(c.Key(true), Is.False);
    }

    /// <summary>CUIService::FUN_141add520 (uiservice.cpp:1129) -> FUN_141add880 (:1437) and UIMeratMarketDialog::SearchByText
    /// (uimeratmarketdialog.cpp:6551): confirm box OK opens the market (empty arg) or searches by text on tab 8.</summary>
    [Test, GameData]
    public void AskOpenMeretMarketAndSearchByTextOpenSearchTabOrInvokeMovie()
    {
        var boxes = new List<Ms2.Ui.Hud.MessageBoxData>();
        int opened = 0;
        var searched = new List<string>();

        // Cancel (result 1) does nothing
        var b0 = MeratMarketDialogController.ShowAskOpenMeretMarket("need ticket", "Ticket", boxes.Add, () => opened++, searched.Add);
        b0.Callback(1, b0);
        Assert.That((opened, searched.Count, b0.Type), Is.EqualTo((0, 0, 1)));

        // OK (result 0) with empty search arg opens market
        var b1 = MeratMarketDialogController.ShowAskOpenMeretMarket("open market", "", boxes.Add, () => opened++, searched.Add);
        b1.Callback(0, b1);
        Assert.That((opened, searched.Count), Is.EqualTo((1, 0)));

        // OK (result 0) with item name searches in market
        var b2 = MeratMarketDialogController.ShowAskOpenMeretMarket("need ticket", "Alliance Ticket", boxes.Add, () => opened++, searched.Add);
        b2.Callback(0, b2);
        Assert.That((opened, searched), Is.EqualTo((1, new[] { "Alliance Ticket" })));

        // Pre-load SearchByText opens on tab 8 and consumes PendingSearchText on LoadTab(8)
        var (_, model) = Tables();
        var c = new MeratMarketDialogController { Send = _ => { } };
        c.SearchByText("Alliance Ticket");
        Assert.That((c.OpenTab, c.PendingSearchText), Is.EqualTo((8, "Alliance Ticket")));
        var (_, errs, tick) = Load(c, model);
        tick();
        Assert.That(c.Tab, Is.EqualTo(8));
        Assert.That(c.PendingSearchText, Is.Null, "LoadTab(8) handed searchItemLinkData to the movie");

        // Loaded SearchByText invokes searchFromItemLink immediately without leaving pending text or runtime errors
        c.SearchByText("Second Query");
        tick();
        Assert.That(c.PendingSearchText, Is.Null);
        Assert.That(errs, Is.Empty);
    }

    static MeretMarketBrowse ReadRandomPickPacket(int productId, int saleId, int rate, byte effectLevel, long saleDay)
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        w.WriteByte(0x72);
        w.WriteInt(productId);
        w.WriteInt(saleId);
        w.WriteInt(rate);
        w.WriteByte(effectLevel);
        w.WriteLong(saleDay);
        return MeretMarketBrowse.Read(
            new Maple2.PacketLib.Tools.ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()),
            Ms2.Net.ProtocolProfile.Kms2525);
    }

    /// <summary>ASMeratMarketLimitedProduct::FUN_1409be940 (@0x1409be940, asitemslot.cpp:2298-2434), SetRandomPaybackPrice
    /// (@0x1409bef00), FUN_1409bf300 (@0x1409bf300), CDBPremiumProduct::GetSalePrice (@0x14069f980, meratmarketbasketinfo.cpp:685-691),
    /// and IsRandomSaleExpired (@0x1406a0090, :830-837): type 7 and type 8 Home card fields before pick, after active pick
    /// (single and dual currency), when expired, and on partial vfunc_2 updates (no bgPath).</summary>
    [Test, GameData]
    public void RandomSaleRowsFormatType7AndType8BeforeAfterPickAndExpiry()
    {
        var (t, model) = Tables();
        int item = OtherItem(t);
        var env = new MeratRowEnv { Model = model, Now = Now };

        // Type 8 before pick: expired (RandomSale == 0) -> regular price fallback, no randomSaleID / randomCouponRate / randomExpiredDate
        var p8 = Ad(90000007, m => { m.Type = 8; m.ItemId = item; m.BannerTag = 2; m.Currency = 3; m.Price = 7900; m.SalePrice = 7900; });
        var before8 = MeratMarketRows.Home(p8, null, env);
        Assert.That(before8["productUIType"], Is.EqualTo(3));
        Assert.That(before8.ContainsKey("randomSaleID"), Is.False);
        Assert.That(before8.ContainsKey("randomCouponRate"), Is.False);
        Assert.That(before8.ContainsKey("randomExpiredDate"), Is.False);
        Assert.That((before8["priceType"], before8["priceType2"]), Is.EqualTo((1, 2)));

        // Type 8 after pick today (rate 30 -> 7900 * 70 / 100 = 5530)
        p8.Premium.RandomSale = 14;
        p8.Premium.RandomRate = 30;
        p8.Premium.RandomCount = 2;
        p8.Premium.RandomSaleDay = Now;
        var after8 = MeratMarketRows.Home(p8, null, env);
        string expectedDate = MeratProductRules.RandomSellDayText(model, p8.Premium);
        string expectedRate = Ms2.Quest.ClientFormat.Format(t.Common("s_meratmarket_random_sale") ?? "", 30u);
        Assert.That(after8["randomSaleID"], Is.EqualTo(14u));
        Assert.That(after8["randomExpiredDate"], Is.EqualTo(expectedDate));
        Assert.That(after8["price"], Is.EqualTo("7,900"));
        Assert.That(after8["salePrice"], Is.EqualTo(MeratMarketRows.MeratLarge(model, 3, 5530)));
        Assert.That(after8["randomCouponRate"], Is.EqualTo(expectedRate));
        Assert.That(after8["priceType"], Is.EqualTo(1));
        Assert.That(after8["price2"], Is.EqualTo("7,900"));
        Assert.That(after8["salePrice2"], Is.EqualTo(MeratMarketRows.MeratLarge(model, 9, 5530)));
        Assert.That(after8["randomCouponRate2"], Is.EqualTo(expectedRate));
        Assert.That(after8["priceType2"], Is.EqualTo(2));

        // Partial vfunc_2 update row carries price/random fields without bgPath
        var upd8 = MeratMarketRows.Update(p8, env, home: true);
        Assert.That(upd8.ContainsKey("bgPath"), Is.False);
        Assert.That((upd8["randomSaleID"], upd8["salePrice"], upd8["randomCouponRate"]),
            Is.EqualTo((14u, MeratMarketRows.MeratLarge(model, 3, 5530), expectedRate)));

        // Type 8 with yesterday's pick -> IsRandomSaleExpired -> falls back to unpicked (no randomSaleID)
        p8.Premium.RandomSaleDay = Now - 86400;
        var expired8 = MeratMarketRows.Home(p8, null, env);
        Assert.That(expired8.ContainsKey("randomSaleID"), Is.False);
        Assert.That(expired8.ContainsKey("randomCouponRate"), Is.False);
        Assert.That(expired8.ContainsKey("randomExpiredDate"), Is.False);

        // Type 7 after active pick today (SalePrice 800, rate 25 -> payback 200)
        var p7 = Ad(90000008, m =>
        {
            m.Type = 7; m.ItemId = item; m.BannerTag = 1; m.Currency = 3; m.Price = 1000; m.SalePrice = 800;
            m.RandomSale = 5; m.RandomRate = 25; m.RandomCount = 3; m.RandomSaleDay = Now;
        });
        var after7 = MeratMarketRows.Home(p7, null, env);
        string expectedPayback1 = Ms2.Quest.ClientFormat.Format(t.Common("s_meratmarket_random_payback") ?? "",
            ShopController.FormatCurrencyPrice(t, model.IsFeatureEnabled(Feature.RedMerat), 3, 200));
        string expectedPayback2 = Ms2.Quest.ClientFormat.Format(t.Common("s_meratmarket_random_payback") ?? "",
            ShopController.FormatCurrencyPrice(t, model.IsFeatureEnabled(Feature.RedMerat), 9, 200));
        Assert.That(after7["productUIType"], Is.EqualTo(2));
        Assert.That(after7["randomSaleID"], Is.EqualTo(5u));
        Assert.That(after7["randomExpiredDate"], Is.EqualTo(MeratProductRules.RandomSellDayText(model, p7.Premium)));
        Assert.That(after7["price"], Is.EqualTo(""));
        Assert.That(after7["salePrice"], Is.EqualTo(MeratMarketRows.MeratLarge(model, 3, 800)));
        Assert.That(after7["randomPaybackPrice"], Is.EqualTo(expectedPayback1));
        Assert.That(after7["priceType"], Is.EqualTo(1));
        Assert.That(after7["price2"], Is.EqualTo(""));
        Assert.That(after7["salePrice2"], Is.EqualTo(MeratMarketRows.MeratLarge(model, 9, 800)));
        Assert.That(after7["randomPaybackPrice2"], Is.EqualTo(expectedPayback2));
        Assert.That(after7["priceType2"], Is.EqualTo(2));

        // Type 7 expired -> omits randomSaleID and randomPaybackPrice
        p7.Premium.RandomSaleDay = Now - 86400;
        var expired7 = MeratMarketRows.Home(p7, null, env);
        Assert.That(expired7.ContainsKey("randomSaleID"), Is.False);
        Assert.That(expired7.ContainsKey("randomPaybackPrice"), Is.False);
    }

    static string ExpectedSellDay(GameTables t, long saleDay)
    {
        var tm = Ms2.Net.MsTime.LocalTm(saleDay);
        return Ms2.Quest.ClientFormat.Format(t.Common("s_meratmarket_tooltip_sell_day") ?? "", tm.Year, tm.Month, tm.Day);
    }

    /// <summary>End-to-end reply 0x72 (CMeratMarketMan::OnRandomCouponPick @0x140d5e970, meratmarketman.cpp:2581) ->
    /// UIRandomCoupon (SetProduct + SetPick with effectLevel) -> onButtonShow -> OnProductSelected -> ShowProduct
    /// (updateItemData) updates the live Home card renderer on uimeratmarketdialog; advancing to the next server day
    /// runs RefreshRandomSaleProducts (@0x140d553a0, meratmarketman.cpp:690-717) and reverts both cards to pick mode.</summary>
    [Test, GameData]
    public void RandomCouponPickPacket0x72UpdatesLiveHomeCardAndDayRolloverRevertsIt()
    {
        var (t, model) = Tables();
        int item = OtherItem(t);
        long now = Now;
        var sounds = new List<string>();
        var coupon = new Ms2.Ui.Hud.RandomCouponController { PlaySound = sounds.Add };
        var market = new MeratMarketDialogController
        {
            Send = _ => { },
            Feature = f => f == 0x108,
            Categories = ShopCategoryTable.Of(packs),
            Buyer = new MeratBuyer { HasPlayer = () => true, ServerTime = () => now },
            OpenRandomCouponPick = (mode, a, effectLevel, sellDay, prod) =>
            {
                coupon.SetProduct(prod);
                coupon.SetPick(mode, a, effectLevel, sellDay);
            },
        };
        coupon.ProductSelected = p => { if (p is MeratProduct mp) market.OnProductSelected(mp); };
        var (host, errs, tick) = Load(market, model);
        market.Held.RandomPickArrived += market.OnRandomCouponPick;

        var p8 = new MeratProduct
        {
            Kind = 0, Key = new MeratKey(90000007, 0),
            Premium = new MeratPremiumProduct { Id = 90000007, Type = 8, ItemId = item, Grade = 1, Currency = 1, BannerTag = 2, Price = 7900, SalePrice = 7900, JobFlags = 0xfff },
        };
        var p7 = new MeratProduct
        {
            Kind = 0, Key = new MeratKey(90000008, 0),
            Premium = new MeratPremiumProduct { Id = 90000008, Type = 7, ItemId = item, Grade = 1, Currency = 1, BannerTag = 1, Price = 1000, SalePrice = 800, JobFlags = 0xfff },
        };
        market.Held.Apply(new MeretMarketBrowse { Mode = 0x65, Page = 0, Products = new List<MeratProduct> { p8, p7 } });
        market.BuildItemList(0);
        tick();
        Assert.That(errs, Is.Empty);

        var page = market.Page(0);
        var list = host.Get(page, "m_itemList");
        object Renderer(int idx) => host.Invoke(list, "getRendererAt", idx);
        bool Vis(object obj, string child) => Rt.ToBoolean(host.Get(host.Get(obj, child), "visible"));

        var r8 = Renderer(0);
        var r7 = Renderer(1);
        // GMS2's older uimeratmarketdialog.gfx predates the random-sale renderer controls (m_randomSalePick / m_randomSaleInfo);
        // KMS data always has uirandomcoupon.gfx and both controls.
        bool hasRandomUi = !Rt.IsNullish(host.Get(r8, "m_randomSalePick"));
        if (packs.FindByFileName("Resource/Gfx", "uirandomcoupon.gfx") != null)
            Assert.That(hasRandomUi, Is.True, "KMS uimeratmarketdialog must expose m_randomSalePick");
        if (hasRandomUi)
        {
            Assert.That((Vis(r8, "m_randomSalePick"), Vis(r8, "m_buy"), Vis(r8, "m_randomSaleInfo")), Is.EqualTo((true, false, false)),
                "type 8 before pick shows pick button only");
            Assert.That((Vis(r7, "m_randomSalePick"), Vis(r7, "m_buy"), Vis(r7, "m_randomSaleInfo")), Is.EqualTo((true, false, false)),
                "type 7 before pick shows pick button only");
        }

        // Reply 0x72 for type 8 (product 90000007, saleId 17, rate 30%, effectLevel 2)
        market.Held.Apply(ReadRandomPickPacket(90000007, 17, 30, 2, now));
        Assert.That((coupon.Mode, coupon.A, coupon.Coupon), Is.EqualTo((2, 30, 2)));
        Assert.That(sounds.Last(), Is.EqualTo("System_Random_Coupon_02"));
        Assert.That(coupon.OnCallback("onButtonShow", Array.Empty<object>()), Is.True);
        tick();
        Assert.That(errs, Is.Empty);

        var r8Data = host.Get(r8, "data");
        Assert.That(Rt.ToString(host.Get(r8Data, "bgPath")), Is.EqualTo("bg2"), "vfunc_2 update omits bgPath and preserves normal background");
        Assert.That((p8.Premium.RandomSale, p8.Premium.RandomRate, p8.Premium.RandomCount, p8.Premium.RandomSaleDay), Is.EqualTo((17, 30, 2, now)));
        if (hasRandomUi)
        {
            // GMS2's older MeratMarketLimitedItemRenderer.updateData calls updateRemain only (no updatePrice); KMS updates price + randomSaleInfo.
            Assert.That(Rt.ToString(host.Get(r8Data, "price")), Is.EqualTo("7,900"));
            Assert.That(Rt.ToString(host.Get(r8Data, "salePrice")), Is.EqualTo(MeratMarketRows.MeratLarge(model, 3, 5530)));
            Assert.That((Vis(r8, "m_randomSalePick"), Vis(r8, "m_buy"), Vis(r8, "m_randomSaleInfo")), Is.EqualTo((false, true, true)),
                "type 8 after pick + onButtonShow hides pick, shows buy and random sale info");
            var r8Info = host.Get(r8, "m_randomSaleInfo");
            string expectedRate = Ms2.Quest.ClientFormat.Format(t.Common("s_meratmarket_random_sale") ?? "", 30u);
            string expectedDate = ExpectedSellDay(t, now);
            Assert.That(Rt.ToString(host.Get(host.Get(r8Info, "m_saleInfoText"), "text")), Is.EqualTo(expectedRate));
            Assert.That(Rt.ToString(host.Get(host.Get(r8Info, "m_expiredText"), "text")), Is.EqualTo(expectedDate));
            Assert.That((uint)Rt.ToNumber(host.Get(r8Data, "randomSaleID")), Is.EqualTo(17u));
        }

        // Reply 0x72 for type 7 (product 90000008, saleId 5, rate 25% -> payback 200, effectLevel 3)
        market.Held.Apply(ReadRandomPickPacket(90000008, 5, 25, 3, now));
        Assert.That((coupon.Mode, coupon.A, coupon.Coupon), Is.EqualTo((1, 200, 3)));
        Assert.That(sounds.Last(), Is.EqualTo("System_Random_Coupon_03"));
        Assert.That(coupon.OnCallback("onButtonShow", Array.Empty<object>()), Is.True);
        tick();
        Assert.That(errs, Is.Empty);

        var r7Data = host.Get(r7, "data");
        Assert.That((p7.Premium.RandomSale, p7.Premium.RandomRate, p7.Premium.RandomCount, p7.Premium.RandomSaleDay), Is.EqualTo((5, 25, 3, now)));
        if (hasRandomUi)
        {
            Assert.That(Rt.ToString(host.Get(r7Data, "price")), Is.EqualTo(""));
            Assert.That(Rt.ToString(host.Get(r7Data, "salePrice")), Is.EqualTo(MeratMarketRows.MeratLarge(model, 3, 800)));
            Assert.That((Vis(r7, "m_randomSalePick"), Vis(r7, "m_buy"), Vis(r7, "m_randomSaleInfo")), Is.EqualTo((false, true, true)),
                "type 7 after pick + onButtonShow hides pick, shows buy and payback info");
            var r7Info = host.Get(r7, "m_randomSaleInfo");
            string expectedPayback = Ms2.Quest.ClientFormat.Format(t.Common("s_meratmarket_random_payback") ?? "",
                ShopController.FormatCurrencyPrice(t, model.IsFeatureEnabled(Feature.RedMerat), 3, 200));
            Assert.That(Rt.ToString(host.Get(r7Data, "randomPaybackPrice")), Is.EqualTo(expectedPayback));
            Assert.That(Rt.ToString(host.Get(host.Get(r7Info, "m_saleInfoText"), "text")), Does.Contain("200"));
            Assert.That(Rt.ToString(host.Get(host.Get(r7Info, "m_expiredText"), "text")), Is.EqualTo(ExpectedSellDay(t, now)));
            Assert.That((uint)Rt.ToNumber(host.Get(r7Data, "randomSaleID")), Is.EqualTo(5u));
        }

        // Advance to next server day: Tick -> RefreshRandomSaleProducts clears expired picks and reverts both live cards
        now += 86400;
        market.Tick();
        tick();
        Assert.That(errs, Is.Empty);
        Assert.That((p8.Premium.RandomSale, p7.Premium.RandomSale), Is.EqualTo((0, 0)));
        if (hasRandomUi)
        {
            Assert.That((Vis(r8, "m_randomSalePick"), Vis(r8, "m_buy"), Vis(r8, "m_randomSaleInfo")), Is.EqualTo((true, false, false)),
                "type 8 reverts to pick button after day rollover");
            Assert.That((Vis(r7, "m_randomSalePick"), Vis(r7, "m_buy"), Vis(r7, "m_randomSaleInfo")), Is.EqualTo((true, false, false)),
                "type 7 reverts to pick button after day rollover");
        }
    }

    /// <summary>ASMeratMarketBuyBillData::FUN_1409ac6f0 (@0x1409ac6f0, asbilldata.cpp:416-421): OpenBuyBill populates
    /// MarketBillRow.RandomPayback from GetPaybackPrice for picked type 7 products and leaves it 0 for type 8.</summary>
    [Test, GameData]
    public void OpenBuyBillSetsRandomPaybackForType7AndZeroForType8()
    {
        var (t, model) = Tables();
        int item = OtherItem(t);
        MarketBillParam bill = null;
        var market = new MeratMarketDialogController
        {
            Send = _ => { },
            Feature = f => f == 0x108,
            Categories = ShopCategoryTable.Of(packs),
            BlueBalance = () => 50000,
            RedBalance = () => 50000,
            OpenMarketBill = p => bill = p,
            Buyer = new MeratBuyer { HasPlayer = () => true, JobGroup = () => 10, Level = () => 50, LevelCap = () => 99, ServerTime = () => Now },
        };
        var (host, errs, _) = Load(market, model);

        var p7 = new MeratProduct
        {
            Kind = 0, Key = new MeratKey(90000027, 0),
            Premium = new MeratPremiumProduct
            {
                Id = 90000027, Type = 7, ItemId = item, Grade = 1, Currency = 1, Price = 1000, SalePrice = 800, JobFlags = 0xfff,
                RandomSale = 5, RandomRate = 25, RandomCount = 2, RandomSaleDay = Now,
            },
        };
        var p8 = new MeratProduct
        {
            Kind = 0, Key = new MeratKey(90000028, 0),
            Premium = new MeratPremiumProduct
            {
                Id = 90000028, Type = 8, ItemId = item, Grade = 1, Currency = 1, Price = 7900, SalePrice = 7900, JobFlags = 0xfff,
                RandomSale = 14, RandomRate = 30, RandomCount = 2, RandomSaleDay = Now,
            },
        };
        market.Held.Apply(new MeretMarketBrowse { Mode = 0x65, Page = 0, Products = new List<MeratProduct> { p7, p8 } });

        market.OnCallback("onClickBuy", new object[] { host.Obj(("data", host.Obj(("productOID", "P_90000027")))) });
        Assert.That(bill, Is.Not.Null);
        Assert.That(bill.Rows, Has.Count.EqualTo(1));
        Assert.That((bill.Rows[0].Price, bill.Rows[0].RandomPayback), Is.EqualTo((800L, 200L)));

        bill = null;
        market.OnCallback("onClickBuy", new object[] { host.Obj(("data", host.Obj(("productOID", "P_90000028")))) });
        Assert.That(bill, Is.Not.Null);
        Assert.That((bill.Rows[0].Price, bill.Rows[0].RandomPayback), Is.EqualTo((5530L, 0L)));
        Assert.That(errs, Is.Empty);
    }

    /// <summary>GetPriceType (@0x140ebf520, uimeratmarketcommon.cpp:735-748): onClickBuy uses buyBtnData.priceType
    /// (ahead of flat priceType) for dual-currency (Currency == 3) picked type 7 and type 8 products, and ignores
    /// buyBtnData overrides for single-currency products; BuildBuyPacket carries RandomRate.</summary>
    [Test, GameData]
    public void OnClickBuyUsesBuyBtnDataPriceTypeForDualCurrencyAndIgnoresOverrideForSingleCurrency()
    {
        var (t, model) = Tables();
        int item = OtherItem(t);
        MarketBillParam bill = null;
        var market = new MeratMarketDialogController
        {
            Send = _ => { },
            Feature = f => f == 0x108,
            Categories = ShopCategoryTable.Of(packs),
            BlueBalance = () => 50000,
            RedBalance = () => 50000,
            OpenMarketBill = p => bill = p,
            Buyer = new MeratBuyer { HasPlayer = () => true, JobGroup = () => 10, Level = () => 50, LevelCap = () => 99, ServerTime = () => Now },
        };
        var (host, errs, _) = Load(market, model);

        var p8Dual = new MeratProduct
        {
            Kind = 0, Key = new MeratKey(90000038, 0),
            Premium = new MeratPremiumProduct
            {
                Id = 90000038, Type = 8, ItemId = item, Grade = 1, Currency = 3, Price = 7900, SalePrice = 7900, JobFlags = 0xfff,
                RandomSale = 14, RandomRate = 30, RandomCount = 2, RandomSaleDay = Now,
            },
        };
        var p7Dual = new MeratProduct
        {
            Kind = 0, Key = new MeratKey(90000037, 0),
            Premium = new MeratPremiumProduct
            {
                Id = 90000037, Type = 7, ItemId = item, Grade = 1, Currency = 3, Price = 1000, SalePrice = 800, JobFlags = 0xfff,
                RandomSale = 5, RandomRate = 25, RandomCount = 2, RandomSaleDay = Now,
            },
        };
        var p8BlueOnly = new MeratProduct
        {
            Kind = 0, Key = new MeratKey(90000039, 0),
            Premium = new MeratPremiumProduct
            {
                Id = 90000039, Type = 8, ItemId = item, Grade = 1, Currency = 1, Price = 7900, SalePrice = 7900, JobFlags = 0xfff,
                RandomSale = 15, RandomRate = 20, RandomCount = 1, RandomSaleDay = Now,
            },
        };
        market.Held.Apply(new MeretMarketBrowse { Mode = 0x65, Page = 0, Products = new List<MeratProduct> { p8Dual, p7Dual, p8BlueOnly } });

        // Dual-currency type 8: buyBtnData.priceType 1 -> blue meret (payType 3)
        market.OnCallback("onClickBuy", new object[] { host.Obj(("data", host.Obj(("productOID", "P_90000038"))), ("buyBtnData", host.Obj(("priceType", 1)))) });
        Assert.That(bill, Is.Not.Null);
        Assert.That((bill.Currency, bill.Rows[0].PayType, bill.Rows[0].Price), Is.EqualTo((3, 3, 5530L)));
        Assert.That(MeratProductRules.BuildBuyPacket(bill.Rows[0], 1, 0, false, "", "").RandomRate, Is.EqualTo(30));

        // Dual-currency type 8: buyBtnData.priceType 2 beats flat priceType 1 -> red meret (payType 9)
        bill = null;
        market.OnCallback("onClickBuy", new object[] { host.Obj(("data", host.Obj(("productOID", "P_90000038"))), ("priceType", 1), ("buyBtnData", host.Obj(("priceType", 2)))) });
        Assert.That(bill, Is.Not.Null);
        Assert.That((bill.Currency, bill.Rows[0].PayType, bill.Rows[0].Price), Is.EqualTo((9, 9, 5530L)));
        Assert.That(MeratProductRules.BuildBuyPacket(bill.Rows[0], 1, 0, false, "", "").RandomRate, Is.EqualTo(30));

        // Dual-currency type 7: buyBtnData.priceType 1 -> blue meret (3), price 800, payback 200
        bill = null;
        market.OnCallback("onClickBuy", new object[] { host.Obj(("data", host.Obj(("productOID", "P_90000037"))), ("buyBtnData", host.Obj(("priceType", 1)))) });
        Assert.That(bill, Is.Not.Null);
        Assert.That((bill.Currency, bill.Rows[0].PayType, bill.Rows[0].Price, bill.Rows[0].RandomPayback), Is.EqualTo((3, 3, 800L, 200L)));
        Assert.That(MeratProductRules.BuildBuyPacket(bill.Rows[0], 1, 0, false, "", "").RandomRate, Is.EqualTo(25));

        // Dual-currency type 7: buyBtnData.priceType 2 -> red meret (9), price 800, payback 200
        bill = null;
        market.OnCallback("onClickBuy", new object[] { host.Obj(("data", host.Obj(("productOID", "P_90000037"))), ("buyBtnData", host.Obj(("priceType", 2)))) });
        Assert.That(bill, Is.Not.Null);
        Assert.That((bill.Currency, bill.Rows[0].PayType, bill.Rows[0].Price, bill.Rows[0].RandomPayback), Is.EqualTo((9, 9, 800L, 200L)));
        Assert.That(MeratProductRules.BuildBuyPacket(bill.Rows[0], 1, 0, false, "", "").RandomRate, Is.EqualTo(25));

        // Single-currency (Currency == 1) ignores buyBtnData.priceType override (Currency == 3 guard)
        bill = null;
        market.OnCallback("onClickBuy", new object[] { host.Obj(("data", host.Obj(("productOID", "P_90000039"))), ("buyBtnData", host.Obj(("priceType", 2)))) });
        Assert.That(bill, Is.Not.Null);
        Assert.That((bill.Currency, bill.Rows[0].PayType, bill.Rows[0].Price), Is.EqualTo((3, 3, 6320L)));
        Assert.That(errs, Is.Empty);
    }

    /// <summary>UIMeratMarketDialog's buy click tells the server the product first (SendRandomSaleRequest, uimeratmarketdialog.cpp:2801-2849:
    /// 0x6f, 0x73 or 0x76) and the payment of a random sale or coupon sends 0x70 / 0x74 before the buy (uimeratmarketcommon.cpp:554-590).</summary>
    [Test, GameData]
    public void TheBuyClickAndThePaymentTellTheServerTheProductFirst()
    {
        var (t, model) = Tables();
        int item = OtherItem(t);
        long now = Now;
        MarketBillParam bill = null;
        var sent = new List<object>();
        var notices = new List<string>();
        var market = new MeratMarketDialogController
        {
            Send = p => sent.Add(p),
            Notice = notices.Add,
            Feature = f => f == 0x108,
            Categories = ShopCategoryTable.Of(packs),
            BlueBalance = () => 50000,
            RedBalance = () => 50000,
            EmptySlotCount = _ => 5,
            OpenMarketBill = p => bill = p,
            Buyer = new MeratBuyer { HasPlayer = () => true, JobGroup = () => 10, Level = () => 50, LevelCap = () => 99, ServerTime = () => now },
        };
        market.Purchases.Send = b => { sent.Add(b); return true; };
        var (host, errs, _) = Load(market, model);
        MeratProduct Product(int id, byte type) => new()
        {
            Kind = 0, Key = new MeratKey(id, 0),
            Premium = new MeratPremiumProduct
            {
                Id = id, ParentId = 77, Type = type, ItemId = item, Grade = 1, Currency = 1, Price = 1000, SalePrice = 800, JobFlags = 0xfff,
                RandomSale = 5, RandomRate = 25, RandomCount = 2, RandomSaleDay = Now, RandomSaleEnd = Now + 60,
            },
        };
        var ugc = new MeratProduct { Kind = 1, Key = new MeratKey(0, 9002), Ugc = new MeratUgcProduct { Uid = 9002, State = 2, ItemId = item, Price = 250, Title = "Coat", User = new MeratUgcUser(0, 999, 888, "", "Seller") } };
        market.Held.Apply(new MeretMarketBrowse { Mode = 0x65, Page = 0, Products = new List<MeratProduct> { Product(901, 1), Product(906, 6), Product(907, 7), Product(908, 8) } });
        market.Held.Apply(new MeretMarketBrowse { Mode = 0x1b, Page = 1, Count = 1, Total = 1, Products = new List<MeratProduct> { ugc } });
        List<object> Of(Action a) { bill = null; sent.Clear(); a(); return sent.ToList(); }
        void Click(string oid) => market.OnCallback("OnClickBuy", new object[] { host.Obj(("productOID", oid)) });
        void Pay() => bill.Buy(bill, new Dictionary<int, long>());

        Assert.That(Of(() => Click("P_901")).First(), Is.EqualTo(new MeretMarketSaleProductRequest(901, 77)));
        Assert.That(bill, Is.Not.Null, "the bill opens without an answer");
        Assert.That(Of(() => { Click("P_901"); sent.Clear(); Pay(); }).Select(x => x.GetType()), Is.EqualTo(new[] { typeof(MeretMarketBuy) }), "a plain product pays with the buy alone");
        Assert.That(Of(() => Click("U_9002")).First(), Is.EqualTo(new MeretMarketSaleProductRequest(0, 0)));

        Assert.That(Of(() => Click("P_906")).First(), Is.EqualTo(MeretMarketRandomSaleRequest.From(0x6f, Product(906, 6).Premium, Now)));
        now = Now + 50;
        var paid = Of(() => { Click("P_906"); sent.Clear(); Pay(); });
        Assert.That(paid.First(), Is.EqualTo(MeretMarketRandomSaleRequest.From(0x70, Product(906, 6).Premium, now)), "the seconds left at the payment");
        now = Now;

        foreach (var (id, type, click, pay) in new[] { (907, (byte)7, 0xd67, 0xd68), (908, (byte)8, 0xd71, 0xd72) })
        {
            Assert.That(Of(() => Click("P_" + id)).First(), Is.EqualTo(new MeretMarketRandomCouponRequest(0x73, id, 25, click)), $"type {type}");
            var p = Of(() => { Click("P_" + id); sent.Clear(); Pay(); });
            Assert.That(p.First(), Is.EqualTo(new MeretMarketRandomCouponRequest(0x74, id, 25, pay)), $"type {type}");
        }

        // the day changes between the click and the payment: a notice, and nothing goes out
        Assert.That(Of(() => { Click("P_907"); sent.Clear(); now = Now + 2 * 86400; Pay(); }), Is.Empty);
        Assert.That(notices.Last(), Is.EqualTo(t.Common("s_meratmarket_error_random_expired") ?? ""));
        // a coupon that is over at the click is still told, and opens no bill
        Assert.That(Of(() => Click("P_907")).Single(), Is.EqualTo(new MeretMarketRandomCouponRequest(0x73, 907, 25, 0xd67)));
        Assert.That(bill, Is.Null);
        Assert.That(errs, Is.Empty);
    }
}
