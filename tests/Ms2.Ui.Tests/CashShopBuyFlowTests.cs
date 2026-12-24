using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UICashShopDialog buy flow (uicashshopdialog.cpp:531-625, OnBuy :1058, OnGift :1126, OnBuyResult :647-663):
/// onBuyProduct, onBasket, onBuyBasketAll, OnUseLink, onBannerL/R, the bill's buy and gift, and Cash mode 3.
/// Every rejected case sends nothing and changes nothing before the server answers.
/// </summary>
[NonParallelizable]
[DataFixture]
public class CashShopBuyFlowTests
{
    const long Now = 1_800_000_000;

    sealed class Rig
    {
        public readonly CashMarketState State = new();
        public readonly List<IOutPacket> Sent = new();
        public readonly List<int> BoxIds = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<MarketBillParam> Bills = new();
        public readonly List<string> Urls = new(), Links = new();
        public readonly List<int> ErrorBoxes = new();
        public CashShopDialogController C;
        public UiModel Model;
        public UiHost Host;
    }

    static CashProductData Data(int itemId, long saleStart = 0, long saleEnd = 0, byte canGift = 1) =>
        new(1, "", itemId, 1, 100, 100, 0, 1, 1, 0, 0, canGift, 0, 0, saleStart, saleEnd, 0, 0, 0);

    static CashPacket SaleList(params CashSaleProduct[] products) =>
        new(CashPacketKind.SaleList, 0, 1, 0, 0, false, 0, "", products, Array.Empty<CashInventoryProduct>(), Array.Empty<int>());

    static CashPacket Bought(params int[] ids) =>
        new(CashPacketKind.BuyResult, 2, 1, 0, 0, false, 0, "", Array.Empty<CashSaleProduct>(), Array.Empty<CashInventoryProduct>(), ids);

    static byte[] OutBytes(IOutPacket p)
    {
        var w = new ByteWriter();
        p.Write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    static int ItemOrIgnore(GameTables tables)
    {
        foreach (int id in new[] { 11400001, 13000001, 20800001, 11120025 })
            if (tables.Items.Get(id) != null) return id;
        Assert.Ignore("no known item id in this data set");
        return 0;
    }

    static void Run(Action<Rig, int> body, IReadOnlyList<AdBannerData> banners = null, BannerImages images = null)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, "en");
        int itemId = ItemOrIgnore(tables);
        var rig = new Rig { Model = new UiModel(tables) { HasLocalPlayer = true } };
        rig.State.ErrorBoxId += id => rig.ErrorBoxes.Add(id);
        rig.C = new CashShopDialogController(rig.State)
        {
            Send = p => rig.Sent.Add(p),
            ShowBoxId = id => rig.BoxIds.Add(id),
            ShowBox = b => rig.Boxes.Add(b),
            TextId = id => "t" + id.ToString("x"),
            TextKey = k => k,
            ServerTime = () => Now,
            OpenMarketBill = p => rig.Bills.Add(p),
            OpenUrl = u => rig.Urls.Add(u),
            PostLink = l => rig.Links.Add(l),
            CashBanners = () => banners ?? Array.Empty<AdBannerData>(),
            Images = images,
        };
        var (rt, player) = src.Open(rig.C.Movie, x => x.Budget = 40_000_000);
        player.StageW = 1280; player.StageH = 720;
        rig.Host = new UiHost(player, rig.C, rig.Model);
        Assert.That(rig.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        try
        {
            for (int i = 0; i < 10; i++) player.Tick();
            // Balance 500 (mode 1), then the sale list.
            rig.State.Apply(CashPacket.Read(new ByteReader(new byte[] { 1, 1, 0, 0, 0, 0xF4, 0x01, 0, 0 })));
            rig.Sent.Clear();
            body(rig, itemId);
        }
        finally
        {
            rig.Host.Unload();
        }
    }

    /// <summary>FUN_140b07490 (cashinventorybag.cpp:654-679): in the KR region each bought product plays the sound and the last one,
    /// with none waiting, shows "s_cashshop_buy_success"; another region shows and plays nothing.</summary>
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [GameData]
    public void ABoughtProductIsConfirmedInTheKrRegion(int region)
    {
        Run((r, item) =>
        {
            r.State.Region = () => region;
            var sounds = new List<string>();
            r.State.PlaySound += sounds.Add;
            r.State.Apply(SaleList(new CashSaleProduct(8, 100, Data(item, canGift: 0)), new CashSaleProduct(9, 50, Data(item, canGift: 0))));
            r.State.Apply(Bought(8));
            Assert.That(r.BoxIds, Is.EqualTo(region == 0 ? new[] { 0xa60 } : Array.Empty<int>()));
            Assert.That(sounds, Is.EqualTo(region == 0 ? new[] { CashMarketState.CashBuySound } : Array.Empty<string>()));
        });
    }

    /// <summary>The errors' notices name the answer's code (Unk_CashMessage(id, 1, 1, code)), the unknown error the protocol and the
    /// code (cashinventorybag.cpp:521): no "{0}" is left in the text on either data set.</summary>
    [Test, GameData]
    public void TheErrorNoticesNameTheCode()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        var state = new CashMarketState();
        var got = new List<(int Id, int[] Numbers)>();
        state.ErrorNotice += (id, n) => got.Add((id, n));
        CashPacket P(CashPacketKind kind, int code, byte sub = 0) =>
            new(kind, 0, code, 0, 0, false, sub, "", Array.Empty<CashSaleProduct>(), Array.Empty<CashInventoryProduct>(), Array.Empty<int>());
        foreach (var kind in new[] { CashPacketKind.Balance, CashPacketKind.BuyResult, CashPacketKind.InventoryPage, CashPacketKind.GiftResult,
                                     CashPacketKind.RefundResult, CashPacketKind.PickupResult })
            state.Apply(P(kind, 4321));
        state.Apply(P(CashPacketKind.Error, 4321, 6));
        Assert.That(got.Select(g => g.Id), Is.EqualTo(new[] { 0xa78, 0xa7c, 0xa8c, 0xa9b, 0xa92, 0xa8e, 0xa68 }));
        foreach (var (id, numbers) in got)
        {
            Assert.That(numbers, Is.EqualTo(id == 0xa68 ? new[] { 6, 4321 } : new[] { 4321 }), id.ToString("x"));
            string text = Ms2.Quest.ClientFormat.Format(tables.Common(id) ?? "", Array.ConvertAll(numbers, n => (object)n));
            TestContext.WriteLine($"{id:x}: {text}");
            Assert.That(text, Does.Contain("4321").And.Not.Contain("{"));
        }
    }

    /// <summary>The cash lock's box asks (type 1) with the tag "unlockcash" (cashinventorybag.cpp:702, :784); the others only tell.</summary>
    [Test]
    public void TheCashLockBoxAsks()
    {
        Assert.That(CashMarketState.BoxShape(0xa85), Is.EqualTo((1, "unlockcash")));
        Assert.That(CashMarketState.BoxShape(0xa86), Is.EqualTo((0, "")));
    }

    [Test, GameData]
    public void BuyProductOpensGiftBillAndChainsTheWaitingProductsOnBuyResults()
    {
        Run((r, item) =>
        {
            r.State.Apply(SaleList(new CashSaleProduct(7, 200, Data(item, canGift: 1)),
                new CashSaleProduct(8, 100, Data(item, canGift: 0)), new CashSaleProduct(9, 50, Data(item))));

            Assert.That(r.C.OnCallback("onBuyProduct", new object[] { "7" }), Is.True);
            Assert.That(r.Sent, Is.Empty, "the bill opens first, nothing is sent");
            Assert.That(r.Bills, Has.Count.EqualTo(1));
            var bill = r.Bills[0];
            Assert.That((bill.Type, bill.DialogId, bill.Currency, bill.Gift), Is.EqualTo((1, CashShopDialogController.UiId, 0, true)));
            Assert.That(bill.Rows, Has.Count.EqualTo(1));
            Assert.That((bill.Rows[0].ItemId, bill.Rows[0].Price, bill.Rows[0].PayType, bill.Rows[0].EnableGift, bill.Rows[0].SerialId),
                Is.EqualTo((item, 200L, 0, true, 7L)));
            Assert.That(bill.Rows[0].Icon, Is.Not.Empty);
            Assert.That(bill.Tooltip(new object[] { "row", 0 }, bill)?["itemName"], Is.EqualTo(r.C.GetTooltip(new object[] { "7" })["itemName"]));
            Assert.That(bill.Tooltip(new object[] { "row", 1 }, bill), Is.Null, "no such row");

            // The basket's bill: three products, no gift; the buy sends the first and keeps the rest waiting.
            r.Bills.Clear();
            Assert.That(r.C.OnCallback("onBuyBasketAll", new object[] { "7,8,,9" }), Is.True);
            Assert.That(r.Bills, Has.Count.EqualTo(1));
            Assert.That(r.Bills[0].Gift, Is.False);
            Assert.That(r.Bills[0].Rows.Select(x => x.SerialId), Is.EqualTo(new long[] { 7, 8, 9 }));
            Assert.That(r.Bills[0].Rows[1].EnableGift, Is.False);
            r.Bills[0].Buy(r.Bills[0], new Dictionary<int, long> { [0] = 350 });
            Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { CashRequest.Buy(7, 1) }));
            Assert.That(r.C.Waiting, Is.EqualTo(new[] { 8, 9 }));

            r.Sent.Clear();
            r.State.Apply(Bought(7));
            Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { CashRequest.Buy(8, 1) }));
            Assert.That(r.C.Waiting, Is.EqualTo(new[] { 9 }));
            r.State.Apply(Bought(8));
            Assert.That(r.BoxIds, Has.No.Member(0xa60), "a product still waits");
            r.State.Apply(Bought(9));
            Assert.That(r.BoxIds, Is.EqualTo(new[] { 0xa60 }), "the last one: purchase complete");
            Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { CashRequest.Buy(8, 1), CashRequest.Buy(9, 1) }));
            Assert.That(r.C.Waiting, Is.Empty);
        });
    }

    static MarketBillParam BuyBasket(Rig r, string ids, long total)
    {
        r.Bills.Clear();
        Assert.That(r.C.OnCallback("onBuyBasketAll", new object[] { ids }), Is.True);
        var bill = r.Bills.Single();
        bill.Buy(bill, new Dictionary<int, long> { [0] = total });
        return bill;
    }

    static CashPacket BuyFailed(int code) =>
        new(CashPacketKind.BuyResult, 2, code, 0, 0, false, 0, "", Array.Empty<CashSaleProduct>(), Array.Empty<CashInventoryProduct>(), Array.Empty<int>());

    static CashPacket CommonError(int code) =>
        new(CashPacketKind.Error, 8, code, 0, 0, false, 0, "", Array.Empty<CashSaleProduct>(), Array.Empty<CashInventoryProduct>(), Array.Empty<int>());

    static void ThreeProducts(Rig r, int item) =>
        r.State.Apply(SaleList(new CashSaleProduct(7, 100, Data(item)), new CashSaleProduct(8, 100, Data(item)),
            new CashSaleProduct(9, 100, Data(item))));

    [Test, GameData]
    public void AChatBillLinkWaitsForTheFirstSaleList()
    {
        Run((r, item) =>
        {
            // FUN_141a16bb0 on a shop that has just been opened: the SaleProducts reply is not in yet, so no empty bill opens.
            Assert.That(r.C.OpenProductBill(7), Is.True);
            Assert.That(r.Bills, Is.Empty);

            r.State.Apply(SaleList(new CashSaleProduct(7, 200, Data(item)), new CashSaleProduct(8, 100, Data(item))));
            Assert.That(r.Bills, Has.Count.EqualTo(1), "the list opens the waiting bill once");
            Assert.That(r.Bills[0].Rows.Select(x => x.SerialId), Is.EqualTo(new long[] { 7 }));

            r.State.Apply(SaleList(new CashSaleProduct(7, 200, Data(item))));
            Assert.That(r.Bills, Has.Count.EqualTo(1), "a later list opens nothing more");

            // With the catalog already in, the bill opens at once.
            Assert.That(r.C.OpenProductBill(8), Is.True);
            Assert.That(r.Bills, Has.Count.EqualTo(2));
        });
    }

    [Test, GameData]
    public void OnlyOneBuyIsInFlightUntilItsResult()
    {
        Run((r, item) =>
        {
            ThreeProducts(r, item);
            var bill = BuyBasket(r, "7,8", 200);
            Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { CashRequest.Buy(7, 1) }));

            // The same bill bought again before the result, and another bill: nothing more is sent, the chain is unchanged.
            bill.Buy(bill, new Dictionary<int, long> { [0] = 200 });
            BuyBasket(r, "9", 100);
            Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { CashRequest.Buy(7, 1) }));
            Assert.That(r.C.Waiting, Is.EqualTo(new[] { 8 }));

            // The last product of the chain is in flight with nothing waiting: still no second buy.
            r.State.Apply(Bought(7));
            Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { CashRequest.Buy(7, 1), CashRequest.Buy(8, 1) }));
            Assert.That(r.C.Waiting, Is.Empty);
            BuyBasket(r, "9", 100);
            Assert.That(r.Sent, Has.Count.EqualTo(2));

            // Its result ends the chain; the next buy is sent.
            r.State.Apply(Bought(8));
            r.Sent.Clear();
            BuyBasket(r, "9", 100);
            Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { CashRequest.Buy(9, 1) }));
        });
    }

    [Test, GameData]
    public void AFailedBuyOrACommonErrorEndsTheChain()
    {
        Run((r, item) =>
        {
            ThreeProducts(r, item);
            foreach (var failure in new[] { BuyFailed(3), CommonError(0xff) })
            {
                r.Sent.Clear();
                BuyBasket(r, "7,8", 200);
                Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { CashRequest.Buy(7, 1) }), failure.Kind.ToString());
                Assert.That(r.C.Waiting, Is.EqualTo(new[] { 8 }));

                r.State.Apply(failure);
                Assert.That(r.C.Waiting, Is.Empty, failure.Kind.ToString());
                Assert.That(r.Sent, Has.Count.EqualTo(1), "a failure sends no follow-up buy");

                // A later single buy sends only its own product, and its result sends nothing more.
                r.Sent.Clear();
                BuyBasket(r, "9", 100);
                Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { CashRequest.Buy(9, 1) }), failure.Kind.ToString());
                r.State.Apply(Bought(9));
                Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { CashRequest.Buy(9, 1) }));
                Assert.That(r.C.Waiting, Is.Empty);
            }
        });
    }

    [Test, GameData]
    public void ClosingOrUnloadingTheDialogDropsTheWaitingBuys()
    {
        Run((r, item) =>
        {
            ThreeProducts(r, item);
            BuyBasket(r, "7,8,9", 300);
            Assert.That(r.C.Waiting, Is.EqualTo(new[] { 8, 9 }));
            r.C.Close();
            Assert.That(r.C.Waiting, Is.Empty);
            r.Sent.Clear();
            r.State.Apply(Bought(7));
            Assert.That(r.Sent, Is.Empty, "no follow-up buy after the close");
        });
        Run((r, item) =>
        {
            ThreeProducts(r, item);
            BuyBasket(r, "7,8,9", 300);
            Assert.That(r.C.Waiting, Is.EqualTo(new[] { 8, 9 }));
            // The movie's end-of-close callback unloads the dialog (uidialog.cpp:879).
            Assert.That(r.C.DialogCallback("onEndClose"), Is.True);
            Assert.That(r.C.Waiting, Is.Empty);
            r.Sent.Clear();
            r.State.Apply(Bought(7));
            Assert.That(r.Sent, Is.Empty, "no follow-up buy after the unload");
        });
    }

    [Test, GameData]
    public void BuyRejectsLackOfCashAndClosedSalesWithoutSending()
    {
        Run((r, item) =>
        {
            r.State.Apply(SaleList(new CashSaleProduct(7, 900, Data(item)), new CashSaleProduct(8, 100, Data(item)),
                new CashSaleProduct(9, 100, Data(item, saleStart: Now - 100, saleEnd: Now + 100))));

            // 900 > 500 cash: the lack-balance ask, no bill.
            Assert.That(r.C.OnCallback("onBuyProduct", new object[] { "7" }), Is.True);
            Assert.That(r.Bills, Is.Empty);
            Assert.That(r.Boxes, Has.Count.EqualTo(1));
            Assert.That(r.Boxes[0].Msg, Is.EqualTo(CashShopDialogController.LackBalanceAskKey));
            Assert.That(r.Boxes[0].Callback(0, r.Boxes[0]), Is.True);
            Assert.That(r.BoxIds, Is.EqualTo(new[] { CashShopDialogController.ClosedBoxStringId }));

            // The bill's total above the cash: the ask again, nothing sent.
            r.Boxes.Clear();
            Assert.That(r.C.OnCallback("onBuyProduct", new object[] { "8" }), Is.True);
            var bill = r.Bills.Single();
            bill.Buy(bill, new Dictionary<int, long> { [0] = 501 });
            Assert.That(r.Sent, Is.Empty);
            Assert.That(r.Boxes, Has.Count.EqualTo(1));

            // The sale window closes after the bill opened: the error box (0x6a -> 0xa71), nothing sent, nothing waiting.
            r.Bills.Clear();
            Assert.That(r.C.OnCallback("onBuyBasketAll", new object[] { "8,9" }), Is.True);
            r.State.Apply(SaleList(new CashSaleProduct(8, 100, Data(item)),
                new CashSaleProduct(9, 100, Data(item, saleStart: Now - 100, saleEnd: Now))));
            bill = r.Bills.Single();
            bill.Buy(bill, new Dictionary<int, long> { [0] = 200 });
            Assert.That(r.Sent, Is.Empty);
            Assert.That(r.C.Waiting, Is.Empty);
            Assert.That(r.ErrorBoxes, Is.EqualTo(new[] { 0xa71 }));

            // A product no longer listed is skipped (OnBuy :1088 continue); the listed one is bought.
            r.State.Apply(SaleList(new CashSaleProduct(8, 100, Data(item))));
            bill.Buy(bill, new Dictionary<int, long> { [0] = 200 });
            Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { CashRequest.Buy(8, 1) }));
            Assert.That(r.C.Waiting, Is.Empty);
            Assert.That(r.ErrorBoxes, Is.EqualTo(new[] { 0xa71 }));
        });
    }

    /// <summary>The basket is the session's, not the window's: it is there again after closing the shop, a product bought meanwhile
    /// leaves it, and the end of the session empties it.</summary>
    [Test, GameData]
    public void TheBasketSurvivesClosingTheShop()
    {
        Run((r, item) =>
        {
            r.State.Apply(SaleList(new CashSaleProduct(7, 100, Data(item)), new CashSaleProduct(8, 100, Data(item))));
            foreach (string id in new[] { "7", "8" })
            {
                r.C.OnCallback("onBasket", new object[] { id });
                r.Boxes.Last().Callback(0, r.Boxes.Last());
            }
            Assert.That(r.C.Basket, Is.EqualTo(new[] { 7, 8 }));
            r.C.Close();

            var again = new CashShopDialogController(r.State);
            Assert.That(again.Basket, Is.EqualTo(new[] { 7, 8 }), "opened again");
            r.State.Apply(Bought(7));
            Assert.That(again.Basket, Is.EqualTo(new[] { 8 }), "bought with no window up");
            r.State.Reset();
            Assert.That(again.Basket, Is.Empty, "the next session");
        });
    }

    [Test, GameData]
    public void BasketAsksFirstAndAddsOnlyOnOk()
    {
        Run((r, item) =>
        {
            r.State.Apply(SaleList(new CashSaleProduct(7, 100, Data(item)),
                new CashSaleProduct(9, 100, Data(item, saleStart: Now + 10))));

            Assert.That(r.C.OnCallback("onBasket", new object[] { "9" }), Is.True);
            Assert.That(r.Boxes, Is.Empty, "a product outside its sale window does not ask");
            Assert.That(r.C.OnCallback("onBasket", new object[] { "7" }), Is.True);
            var box = r.Boxes.Single();
            Assert.That((box.Type, box.Msg, box.ArgInt(0, -1)), Is.EqualTo((1, "t" + CashShopDialogController.BasketAskStringId.ToString("x"), 7)));
            Assert.That(r.C.Basket, Is.Empty, "nothing changes before the answer");

            box.Callback(1, box);
            Assert.That(r.C.Basket, Is.Empty, "cancel adds nothing");
            box.Callback(0, box);
            Assert.That(r.C.Basket, Is.EqualTo(new[] { 7 }));
            Assert.That(r.Sent, Is.Empty);
        });
    }

    [Test, GameData]
    public void UseLinkPostsTheBillDialogChatLink()
    {
        Run((r, item) =>
        {
            r.State.Apply(SaleList(new CashSaleProduct(7, 120, Data(item))));
            Assert.That(r.C.OnCallback("OnUseLink", new object[] { "7" }), Is.True);
            var link = r.Links.Single();
            Assert.That(link, Does.Contain("event:billDialog,7,5," + item + ",1,120"));
            Assert.That(r.Sent, Is.Empty);
            Assert.That(r.C.OnCallback("OnUseLink", new object[] { "8" }), Is.False, "no link for an unknown product");
            Assert.That(r.Links, Has.Count.EqualTo(1));
        });
    }

    [Test, GameData]
    public void BannersOpenTheirLinkOrTheProductBillAndShowCachedImages()
    {
        const string img = "https://example.com/banner/left.png";
        var images = new BannerImages { Exists = name => name == BannerImages.FileName(img) };
        var requested = new List<(int, string)>();
        images.DownloadRequested += (k, u, _) => requested.Add((k, u));
        var banners = new[]
        {
            new AdBannerData(1, "left", "l", "link", "https://example.com/event", img, 0, 0, 0),
            new AdBannerData(1, "right", "r", "product", "7", "https://example.com/banner/right.png", 0, 0, 0),
        };
        Run((r, item) =>
        {
            r.State.Apply(SaleList(new CashSaleProduct(7, 100, Data(item))));
            Assert.That(r.C.BannerPath("left"), Is.EqualTo(BannerImages.BannerPath(img)), "cached image shown at once");
            Assert.That(r.C.BannerPath("right"), Is.Empty, "uncached image waits for its download");
            Assert.That(requested, Is.EqualTo(new[] { (CashShopDialogController.BannerUgcKind, "https://example.com/banner/right.png") }));

            images.Completed(CashShopDialogController.BannerUgcKind, "https://example.com/banner/right.png", true);
            Assert.That(r.C.BannerPath("right"), Is.EqualTo(BannerImages.BannerPath("https://example.com/banner/right.png")));

            Assert.That(r.C.OnCallback("onBannerL", Array.Empty<object>()), Is.True);
            Assert.That(r.Urls, Is.EqualTo(new[] { "https://example.com/event" }));
            Assert.That(r.C.OnCallback("onBannerR", Array.Empty<object>()), Is.True);
            Assert.That(r.Bills.Single().Rows.Single().SerialId, Is.EqualTo(7L));
            Assert.That(r.Sent, Is.Empty);
        }, banners, images);
    }

    [Test, GameData]
    public void GiftChecksRecipientMessageAndRegionBeforeSendingMode3()
    {
        foreach (int region in new[] { 1, 0 })
        Run((r, item) =>
        {
            r.C.Region = () => region;
            r.C.BanText = t => t.Contains("bad", StringComparison.Ordinal) ? "banned" : null;
            r.State.Apply(SaleList(new CashSaleProduct(7, 100, Data(item))));
            Assert.That(r.C.OnCallback("onBuyProduct", new object[] { "7" }), Is.True);
            var bill = r.Bills.Single();
            var pay = new Dictionary<int, long> { [0] = 100 };

            bill.GiftBuy(bill, pay, "", "hi");
            Assert.That(r.BoxIds, Is.EqualTo(new[] { CashShopDialogController.GiftNoNameStringId }));

            r.C.FeatureEnabled = f => f == CashShopDialogController.GiftAccountFeature;
            r.C.AccountState = () => 3;
            bill.GiftBuy(bill, pay, "friend", "hi");
            Assert.That(r.BoxIds.Last(), Is.EqualTo(CashShopDialogController.GiftBlockedStringId));
            r.C.AccountState = () => 7;

            bill.GiftBuy(bill, pay, "friend", "bad words");
            Assert.That(r.Boxes.Single().Msg, Is.EqualTo("banned"));
            r.Boxes.Clear();

            bill.GiftBuy(bill, pay, "friend", "hi");
            var confirm = r.Boxes.Single();
            Assert.That(confirm.Type, Is.EqualTo(0x11));
            Assert.That(confirm.EnterAllowed, Is.False, "uicashshopdialog.cpp:1196 disables Enter on gift confirm");
            Assert.That(r.Sent, Is.Empty, "the gift waits for the confirm");
            confirm.Callback(1, confirm);
            Assert.That(r.Sent, Is.Empty, "cancel sends nothing");
            confirm.Callback(0, confirm);
            if (region != 0) Assert.That(r.Sent, Is.Empty, "mode 3 is sent only in region 0");
            else Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { CashRequest.Gift(7, 1, "friend", "hi") }));
        });
    }

    [Test, GameData]
    public void BuyFlowCallbacksAreHandledAndLackOfCashAsks()
    {
        Run((r, item) =>
        {
            r.State.Apply(SaleList(new CashSaleProduct(7, 900, Data(item))));
            Assert.Multiple(() =>
            {
                Assert.That(r.C.OnCallback("onBasket", new object[] { "7" }), Is.True, "onBasket handled");
                Assert.That(r.C.OnCallback("onBuyBasketAll", new object[] { "7" }), Is.True, "onBuyBasketAll handled");
                Assert.That(r.C.OnCallback("OnUseLink", new object[] { "7" }), Is.True, "OnUseLink handled");
                Assert.That(r.C.OnCallback("onBannerL", Array.Empty<object>()), Is.True, "onBannerL handled");
                Assert.That(r.C.OnCallback("onBannerR", Array.Empty<object>()), Is.True, "onBannerR handled");
                r.C.OnCallback("onBuyProduct", new object[] { "7" });
                Assert.That(r.BoxIds, Does.Not.Contain(CashShopDialogController.LackBalanceStringId), "lack of cash asks, not the plain box");
            });
        });
    }

    [Test]
    public void GiftRequestWritesMode3ProductCountRecipientAndMessage()
    {
        var w = new ByteWriter();
        w.WriteUnicodeString("ab");
        w.WriteUnicodeString("c");
        byte[] strings = w.Buffer.AsSpan(0, w.Length).ToArray();
        Assert.That(OutBytes(CashRequest.Gift(0x0102, 1, "ab", "c")),
            Is.EqualTo(new byte[] { 3, 2, 1, 0, 0, 1, 0, 0, 0 }.Concat(strings).ToArray()));
    }

    static CashInventoryProduct InvRow(int serial, int subId, int itemId, byte canRefund = 1, string sender = "") =>
        new(subId, serial, 0, 1, 0, sender, "",
            new CashProductData(1, "", itemId, 1, 100, 100, 0, 1, 1, 0, 0, 1, canRefund, 0, 0, 0, 0, 0, 0));

    static CashPacket InvPage(int page, params CashInventoryProduct[] rows) =>
        new(CashPacketKind.InventoryPage, 5, 1, 0, page, false, 0, "", Array.Empty<CashSaleProduct>(), rows, Array.Empty<int>());

    [Test, GameData]
    public void RetractionSetsBoxFlagOpensConfirm0xA58AndSendsMode4InKrOnly()
    {
        Run((r, item) =>
        {
            r.State.Apply(InvPage(1, InvRow(101, 5, item, canRefund: 1), InvRow(102, 6, item, canRefund: 1, sender: "alice")));
            r.Boxes.Clear();

            var ownBox = r.C.AskPickup(0);
            Assert.That(ownBox.Type, Is.EqualTo(CashShopDialogController.PickupBoxType));
            Assert.That(ownBox.Retraction, Is.EqualTo(1));
            Assert.That(ownBox.FillObj(false, false, r.Model)["retraction"], Is.EqualTo(1));

            var giftBox = r.C.AskPickup(1);
            Assert.That(giftBox.Retraction, Is.EqualTo(0), "gifted items cannot be retracted");
            r.Boxes.Clear();

            Assert.That(r.C.OnMessageBox(null, 0, "retraction:101,5"), Is.True);
            var confirm = r.Boxes.Single();
            Assert.That(confirm.Type, Is.EqualTo(1));
            Assert.That(confirm.Msg, Is.EqualTo("ta58"));
            Assert.That(r.Sent, Is.Empty);

            confirm.Callback(1, confirm);
            Assert.That(r.Sent, Is.Empty, "cancel sends nothing");

            r.C.Region = () => 1;
            confirm.Callback(0, confirm);
            Assert.That(r.Sent, Is.Empty, "CashRegionSelectB blocks mode 4 outside KR");

            r.C.Region = () => 0;
            confirm.Callback(0, confirm);
            Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { CashRequest.Refund(101, 5, 1) }));
            Assert.That(OutBytes(CashRequest.Refund(101, 5, 1)),
                Is.EqualTo(new byte[] { 4, 101, 0, 0, 0, 5, 0, 0, 0, 1, 0, 0, 0 }));
        });
    }

    [Test, GameData]
    public void PickupAndRetractionMessageBoxClosesCleanlyThroughMessageBoxQueue()
    {
        Run((r, item) =>
        {
            var packs = TestData.Packs(DataSets.Dir());
            var src = TestData.Movies(packs);
            var msgCtrl = new MessageBoxController();
            var (rt, player) = src.Open(msgCtrl.Movie, x => x.Budget = 40_000_000);
            player.StageW = 1280; player.StageH = 720;
            var msgHost = new UiHost(player, msgCtrl, r.Model);
            Assert.That(msgHost.Load(), Is.True, "msgbox load: " + string.Join("; ", rt.Errors));

            var prevLayer = MessageBoxQueue.Layer;
            try
            {
                MessageBoxQueue.Clear(0);
                MessageBoxQueue.Layer = msgCtrl;
                r.C.ShowBox = MessageBoxQueue.Show;
                r.C.Region = () => 0;
                r.State.Apply(InvPage(1, InvRow(101, 5, item, canRefund: 1)));

                // 1. Retraction button closes the 0x1d pickup box before opening 0xa58 confirm;
                //    confirming 0xa58 sends Cash mode 4 and leaves the message box layer idle (no re-opened 0x1d box).
                var pickupBox = r.C.AskPickup(0);
                Assert.That(MessageBoxQueue.Current(), Is.SameAs(pickupBox));
                Assert.That(msgCtrl.IsIdle, Is.False);

                msgCtrl.OnClick(0, pickupBox.Id, "retraction:101,5", null);
                var confirm = MessageBoxQueue.Current();
                Assert.That(confirm, Is.Not.Null);
                Assert.That(confirm, Is.Not.SameAs(pickupBox));
                Assert.That(confirm.Msg, Is.EqualTo("ta58"));
                Assert.That(r.Sent, Is.Empty);

                msgCtrl.OnClick(0, confirm.Id, "", null);
                Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { CashRequest.Refund(101, 5, 1) }));
                Assert.That(msgCtrl.IsIdle, Is.True, "old 0x1d pickup box must not re-open after refund confirm");
                Assert.That(MessageBoxQueue.Current(), Is.Null);

                // 2. Cancel on 0x1d closes the box and sends nothing.
                r.Sent.Clear();
                var cancelBox = r.C.AskPickup(0);
                Assert.That(msgCtrl.IsIdle, Is.False);
                msgCtrl.OnClick(1, cancelBox.Id, "pickup:101,5", null);
                Assert.That(r.Sent, Is.Empty);
                Assert.That(msgCtrl.IsIdle, Is.True, "Cancel on 0x1d must close the box");

                // 3. OK (pickup) on 0x1d sends Cash mode 7 and closes the box.
                var okBox = r.C.AskPickup(0);
                Assert.That(msgCtrl.IsIdle, Is.False);
                msgCtrl.OnClick(0, okBox.Id, "pickup:101,5", null);
                Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { CashRequest.Pickup(101, 5, 1, 0) }));
                Assert.That(msgCtrl.IsIdle, Is.True, "OK pickup on 0x1d must close the box");
            }
            finally
            {
                MessageBoxQueue.Clear(0);
                MessageBoxQueue.Layer = prevLayer;
                msgHost.Unload();
            }
        });
    }

    [Test, GameData]
    public void NewItemMarkAppearsOnlyOnNewlyArrivedSerialsOnRevisitedPage()
    {
        Run((r, item) =>
        {
            r.State.Apply(InvPage(1, InvRow(10, 1, item)));
            Assert.That(r.Model.ItemSlots["CashShopDialog.0"].ItemNew, Is.EqualTo(0), "first visit marks nothing as new");

            r.State.Apply(InvPage(1, InvRow(10, 1, item), InvRow(20, 2, item)));
            Assert.That(r.Model.ItemSlots["CashShopDialog.0"].ItemNew, Is.EqualTo(0), "previously seen serial is not new");
            Assert.That(r.Model.ItemSlots["CashShopDialog.1"].ItemNew, Is.EqualTo(1), "new serial on visited page gets itemNew=1");
            var slotObj = r.Model.ItemSlots["CashShopDialog.1"].Value(r.Host, r.Model);
            Assert.That(Ms2.Avm2.Rt.ToInt32(r.Host.Get(slotObj, "itemNew")), Is.EqualTo(1));

            // Subsequent revisit clears the new mark once seen.
            r.State.Apply(InvPage(1, InvRow(10, 1, item), InvRow(20, 2, item)));
            Assert.That(r.Model.ItemSlots["CashShopDialog.1"].ItemNew, Is.EqualTo(0));
        });
    }

    [Test, GameData]
    public void RightClickWithPreviewActionOpensItemPreviewInsteadOfPickup()
    {
        Run((r, item) =>
        {
            var previewed = new List<Ms2.Ui.Items.Item>();
            bool hudOn = true;
            r.C.ActionKeyDown = a => a == CashShopDialogController.PreviewAction;
            r.C.PreviewHudOn = () => hudOn;
            r.C.PreviewItem = previewed.Add;

            r.State.Apply(InvPage(1, InvRow(10, 1, item)));
            r.Boxes.Clear();

            Assert.That(r.C.OnCallback("notifySlotUse", new object[] { "CashShopDialog.0", 1 }), Is.True);
            Assert.That(previewed, Has.Count.EqualTo(1));
            Assert.That(previewed[0].ItemId, Is.EqualTo(item));
            Assert.That(r.Boxes, Is.Empty, "preview right-click must not open pickup box");

            hudOn = false;
            Assert.That(r.C.OnCallback("notifySlotUse", new object[] { "CashShopDialog.0", 1 }), Is.True);
            Assert.That(previewed, Has.Count.EqualTo(1), "IsHudOn false suppresses OpenPreview");
            Assert.That(r.Boxes, Is.Empty);
        });
    }

    [Test]
    public void PickupResultPlaysRegionSoundAndOpensFigureAddressPageForTag0x13()
    {
        var state = new CashMarketState();
        var sounds = new List<string>();
        var urls = new List<string>();
        var boxes = new List<int>();
        state.PlaySound += sounds.Add;
        state.OpenUrl += urls.Add;
        state.ResultBoxId += boxes.Add;
        state.ItemHasStringTag0x13 = id => id == 555;
        state.FigureAddressPageUrl = () => "https://example.com/cashshop/address";

        state.Apply(InvPage(1, InvRow(10, 1, 555), InvRow(11, 2, 777)));

        // KR pickup of tag 0x13 item: box 0xa65 + cash_InventorytoBag + URL open.
        state.Region = () => 0;
        state.Apply(new CashPacket(CashPacketKind.PickupResult, 7, 1, 0, 0, false, 0, "",
            Array.Empty<CashSaleProduct>(), Array.Empty<CashInventoryProduct>(), Array.Empty<int>(),
            Pickup: new CashPickupResult(10, 1, 1, 100)));
        Assert.That(boxes, Is.EqualTo(new[] { 0xa65 }));
        Assert.That(sounds, Is.EqualTo(new[] { CashMarketState.CashInventoryToBagSound }));
        Assert.That(urls, Is.EqualTo(new[] { "https://example.com/cashshop/address" }));

        // JP pickup of non-tag-0x13 item: box 0xa61 + cash_Buy, no URL.
        boxes.Clear(); sounds.Clear(); urls.Clear();
        state.Region = () => 1;
        state.Apply(new CashPacket(CashPacketKind.PickupResult, 7, 1, 0, 0, false, 0, "",
            Array.Empty<CashSaleProduct>(), Array.Empty<CashInventoryProduct>(), Array.Empty<int>(),
            Pickup: new CashPickupResult(11, 2, 1, 950000)));
        Assert.That(boxes, Is.EqualTo(new[] { 0xa61 }));
        Assert.That(sounds, Is.EqualTo(new[] { CashMarketState.CashBuySound }));
        Assert.That(urls, Is.Empty);
    }

    static CashSaleProduct SaleRow(int id, int itemId, int page, int slot, long price, int salePrice,
        byte saleTag = 0, long saleStart = 0, long saleEnd = 0, byte limitType = 0, int limitMax = 0, int limitBought = 0) =>
        new(id, salePrice, new CashProductData(
            id, "", itemId, 1, price, price, saleTag, 1, 1, slot, page, 1, 1, 0, saleStart, saleEnd,
            limitType, limitMax, limitBought));

    static int DataProviderLength(UiHost host, object list)
    {
        var dp = host.Get(list, "dataProvider");
        return Ms2.Avm2.Rt.IsNullish(dp) ? 0 : Ms2.Avm2.Rt.ToInt32(host.Get(dp, "length"));
    }

    static object DataProviderItem(UiHost host, object list, int index)
    {
        var dp = host.Get(list, "dataProvider");
        return host.Invoke(dp, "requestItemAt", index);
    }

    [Test, GameData]
    public void SaleCatalogEmptyMarkersAndBasketPopulateNestedMovieLists()
    {
        Run((r, item) =>
        {
            var salePage = r.Host.Child("m_salePage");
            var basketPage = r.Host.Child("m_basketPage");
            Assert.That(salePage, Is.Not.Null, "m_salePage");
            Assert.That(basketPage, Is.Not.Null, "m_basketPage");
            var saleList = r.Host.Child("m_saleProduct", salePage);
            var basketList = r.Host.Child("m_basketProduct", basketPage);
            var empty1 = r.Host.Child("empty1", salePage);
            var empty2 = r.Host.Child("empty2", salePage);
            var empty3 = r.Host.Child("empty3", salePage);
            Assert.That(saleList, Is.Not.Null, "m_salePage.m_saleProduct");
            Assert.That(basketList, Is.Not.Null, "m_basketPage.m_basketProduct");
            Assert.That(empty1, Is.Not.Null, "m_salePage.empty1");
            Assert.That(empty2, Is.Not.Null, "m_salePage.empty2");
            Assert.That(empty3, Is.Not.Null, "m_salePage.empty3");

            // 18-product catalog across 3 pages: 5 on page 1, 6 on page 2, 7 on page 3 (5 active incl. discounted,
            // limited-in-stock, sold-out, plus 2 outside sale window).
            var catalog = new CashSaleProduct[]
            {
                SaleRow(1, item, page: 1, slot: 1, price: 1000, salePrice: 1000),
                SaleRow(2, item, page: 1, slot: 2, price: 2000, salePrice: 2000),
                SaleRow(3, item, page: 1, slot: 3, price: 3000, salePrice: 3000),
                SaleRow(4, item, page: 1, slot: 4, price: 4000, salePrice: 4000),
                SaleRow(5, item, page: 1, slot: 5, price: 5000, salePrice: 5000),
                SaleRow(19, item, page: 2, slot: 6, price: 6000, salePrice: 6000, saleTag: 1),
                SaleRow(20, item, page: 2, slot: 7, price: 7000, salePrice: 7000, saleTag: 1),
                SaleRow(30000003, item, page: 2, slot: 11, price: 7900, salePrice: 7900),
                SaleRow(30000015, item, page: 2, slot: 12, price: 9900, salePrice: 9900),
                SaleRow(30000005, item, page: 2, slot: 13, price: 14900, salePrice: 14900),
                SaleRow(30000006, item, page: 2, slot: 14, price: 20800, salePrice: 20800),
                SaleRow(30000013, item, page: 3, slot: 18, price: 12900, salePrice: 12900),
                SaleRow(90000001, item, page: 3, slot: 19, price: 7900, salePrice: 5900, saleTag: 1),
                SaleRow(90000002, item, page: 3, slot: 20, price: 9900, salePrice: 9900, limitType: 3, limitMax: 3, limitBought: 0),
                SaleRow(90000003, item, page: 3, slot: 21, price: 14900, salePrice: 14900, limitType: 3, limitMax: 1, limitBought: 1),
                SaleRow(90000004, item, page: 3, slot: 22, price: 7900, salePrice: 7900),
                SaleRow(90000005, item, page: 3, slot: 23, price: 9900, salePrice: 9900, saleStart: Now + 60),
                SaleRow(90000006, item, page: 3, slot: 24, price: 14900, salePrice: 14900, saleEnd: Now - 60),
            };
            Assert.That(catalog, Has.Length.EqualTo(18));
            r.State.Apply(SaleList(catalog));

            // 1 leading null header + 5 (page 1) + 6 (page 2) + 6 (page 3: 5 active + 1 filler null) = 18 rows.
            Assert.That(DataProviderLength(r.Host, saleList), Is.EqualTo(18));
            Assert.That(Ms2.Avm2.Rt.IsNullish(DataProviderItem(r.Host, saleList, 0)), Is.True, "leading null header");
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(DataProviderItem(r.Host, saleList, 1), "productSN")), Is.EqualTo("1"));
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(DataProviderItem(r.Host, saleList, 6), "productSN")), Is.EqualTo("19"));

            var discountedRow = DataProviderItem(r.Host, saleList, 13);
            string expectedSale5900 = ShopController.FormatCurrencyPrice(r.Model.Tables, false, 0, 5900);
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(discountedRow, "productSN")), Is.EqualTo("90000001"));
            Assert.That(Ms2.Avm2.Rt.ToInt32(r.Host.Get(discountedRow, "saleTag")), Is.EqualTo(1));
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(discountedRow, "salePrice")), Is.EqualTo(expectedSale5900));
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(discountedRow, "originalPrice")), Is.EqualTo("7,900"));
            Assert.That(Ms2.Avm2.Rt.ToInt32(r.Host.Get(discountedRow, "tooltip")), Is.EqualTo(1));

            var limitedRow = DataProviderItem(r.Host, saleList, 14);
            Assert.That(Ms2.Avm2.Rt.ToBoolean(r.Host.Get(limitedRow, "soldout")), Is.False);
            var soldOutRow = DataProviderItem(r.Host, saleList, 15);
            Assert.That(Ms2.Avm2.Rt.ToBoolean(r.Host.Get(soldOutRow, "soldout")), Is.True);
            Assert.That(Ms2.Avm2.Rt.IsNullish(DataProviderItem(r.Host, saleList, 17)), Is.True, "page 3 trailing filler null");

            Assert.That(Ms2.Avm2.Rt.ToBoolean(r.Host.Get(empty1, "visible")), Is.False, "empty1 hidden");
            Assert.That(Ms2.Avm2.Rt.ToBoolean(r.Host.Get(empty2, "visible")), Is.False, "empty2 hidden");
            Assert.That(Ms2.Avm2.Rt.ToBoolean(r.Host.Get(empty3, "visible")), Is.False, "empty3 hidden");

            // Add discounted and regular products to basket via onBasket -> confirm box -> m_basketProduct fills.
            Assert.That(r.C.OnCallback("onBasket", new object[] { "90000001" }), Is.True);
            r.Boxes.Last().Callback(0, r.Boxes.Last());
            Assert.That(r.C.OnCallback("onBasket", new object[] { "1" }), Is.True);
            r.Boxes.Last().Callback(0, r.Boxes.Last());
            Assert.That(DataProviderLength(r.Host, basketList), Is.EqualTo(2));

            var basket0 = DataProviderItem(r.Host, basketList, 0);
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(basket0, "productSN")), Is.EqualTo("90000001"));
            Assert.That(Ms2.Avm2.Rt.ToInt32(r.Host.Get(basket0, "saleTag")), Is.EqualTo(1));
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(basket0, "salePrice")), Is.EqualTo(expectedSale5900));
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(basket0, "price")), Is.EqualTo("7,900"));
            Assert.That(Ms2.Avm2.Rt.ToInt32(r.Host.Get(basket0, "tooltip")), Is.EqualTo(1));

            var basket1 = DataProviderItem(r.Host, basketList, 1);
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(basket1, "productSN")), Is.EqualTo("1"));
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(basket1, "salePrice")),
                Is.EqualTo(ShopController.FormatCurrencyPrice(r.Model.Tables, false, 0, 1000)));
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(basket1, "price")), Is.EqualTo(""));
            Assert.That(Ms2.Avm2.Rt.ToInt32(r.Host.Get(basket1, "tooltip")), Is.EqualTo(1));

            // Removing one basket item and buying the remaining one empties m_basketProduct.
            Assert.That(r.C.OnCallback("onClickRemoveBasketItem", new object[] { "1" }), Is.True);
            Assert.That(DataProviderLength(r.Host, basketList), Is.EqualTo(1));
            r.State.Apply(Bought(90000001));
            Assert.That(DataProviderLength(r.Host, basketList), Is.EqualTo(0));

            // A basket entry whose sale window later closes is omitted on RefreshBasket (uicashshopdialog.cpp:905).
            Assert.That(r.C.OnCallback("onBasket", new object[] { "2" }), Is.True);
            r.Boxes.Last().Callback(0, r.Boxes.Last());
            Assert.That(DataProviderLength(r.Host, basketList), Is.EqualTo(1));
            r.State.Apply(SaleList(SaleRow(2, item, page: 1, slot: 2, price: 2000, salePrice: 2000, saleEnd: Now - 1)));
            r.C.RefreshBasket();
            Assert.That(DataProviderLength(r.Host, basketList), Is.EqualTo(0));

            // Only page 1 populated: empty1 hidden, empty2 and empty3 visible.
            r.State.Apply(SaleList(SaleRow(1, item, page: 1, slot: 1, price: 1000, salePrice: 1000)));
            Assert.That(Ms2.Avm2.Rt.ToBoolean(r.Host.Get(empty1, "visible")), Is.False, "empty1 hidden when page 1 has rows");
            Assert.That(Ms2.Avm2.Rt.ToBoolean(r.Host.Get(empty2, "visible")), Is.True, "empty2 visible when page 2 is empty");
            Assert.That(Ms2.Avm2.Rt.ToBoolean(r.Host.Get(empty3, "visible")), Is.True, "empty3 visible when page 3 is empty");
        });
    }

    /// <summary>
    /// uicashshopdialog.cpp:857 (RefreshSaleProducts) and :919 (RefreshBasket) format salePrice through
    /// FUN_1418fec00(0, salePrice, 0) -&gt; FUN_1418fec90 (uicommon.cpp:824-827, 913-935): s_common_payment with
    /// export_common_icon_cash_r and vspace -4, while originalPrice/price (:856, :918) and m_cash (:644) stay plain
    /// grouped numbers.
    /// </summary>
    [Test, GameData]
    public void SaleAndBasketRowsFormatSalePriceWithCashPaymentIcon()
    {
        Run((r, item) =>
        {
            string paymentFmt = r.Model.Tables.Common("s_common_payment");
            Assert.That(paymentFmt, Is.Not.Null.And.Not.Empty, "s_common_payment must exist in common string table");

            string expected1000 = ShopController.FormatCurrencyPrice(r.Model.Tables, false, 0, 1000);
            string expected5900 = ShopController.FormatCurrencyPrice(r.Model.Tables, false, 0, 5900);
            Assert.That(expected5900, Does.Contain("export_common_icon_cash_r"));
            Assert.That(expected5900, Does.Contain("-4"));
            Assert.That(expected5900, Does.Contain("5,900"));
            Assert.That(expected5900, Is.Not.EqualTo("5,900"));

            var salePage = r.Host.Child("m_salePage");
            var basketPage = r.Host.Child("m_basketPage");
            var saleList = r.Host.Child("m_saleProduct", salePage);
            var basketList = r.Host.Child("m_basketProduct", basketPage);

            r.State.Apply(new CashPacket(CashPacketKind.Balance, 1, 1, 500_000, 0, false, 0, "",
                Array.Empty<CashSaleProduct>(), Array.Empty<CashInventoryProduct>(), Array.Empty<int>()));
            r.State.Apply(SaleList(
                SaleRow(1, item, page: 1, slot: 1, price: 1000, salePrice: 1000),
                SaleRow(90000001, item, page: 3, slot: 19, price: 7900, salePrice: 5900, saleTag: 1)));

            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(r.Host.Child("m_cash"), "text")), Is.EqualTo("500,000"),
                "m_cash stays a plain grouped number");

            var regularSale = DataProviderItem(r.Host, saleList, 1);
            var discountedSale = DataProviderItem(r.Host, saleList, 12);
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(regularSale, "salePrice")), Is.EqualTo(expected1000),
                "regular sale row formats salePrice with s_common_payment cash icon");
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(regularSale, "originalPrice")), Is.EqualTo(""));
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(discountedSale, "salePrice")), Is.EqualTo(expected5900),
                "discounted sale row formats salePrice with s_common_payment cash icon");
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(discountedSale, "originalPrice")), Is.EqualTo("7,900"),
                "discounted sale row keeps originalPrice as a plain grouped number");

            Assert.That(r.C.OnCallback("onBasket", new object[] { "90000001" }), Is.True);
            r.Boxes.Last().Callback(0, r.Boxes.Last());
            Assert.That(r.C.OnCallback("onBasket", new object[] { "1" }), Is.True);
            r.Boxes.Last().Callback(0, r.Boxes.Last());

            var discountedBasket = DataProviderItem(r.Host, basketList, 0);
            var regularBasket = DataProviderItem(r.Host, basketList, 1);
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(discountedBasket, "salePrice")), Is.EqualTo(expected5900),
                "discounted basket row formats salePrice with s_common_payment cash icon");
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(discountedBasket, "price")), Is.EqualTo("7,900"),
                "discounted basket row keeps price as a plain grouped number");
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(regularBasket, "salePrice")), Is.EqualTo(expected1000),
                "regular basket row formats salePrice with s_common_payment cash icon");
            Assert.That(Ms2.Avm2.Rt.ToString(r.Host.Get(regularBasket, "price")), Is.EqualTo(""));
            Assert.That(r.Host.RT.Errors, Is.Empty, "uicashshopdialog renders formatted salePrice without AS3 errors");
        });
    }
}
