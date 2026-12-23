using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The packs of a merat market product, from the click to the packet: the market opens the bill's movie, the pack is picked in
/// the movie's own list, and what the bill shows is what the packet pays. Runs on both data sets.</summary>
[DataFixture]
public class MeratPackTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    const int Product = 143060, Pack10 = 143061, Pack50 = 143062;

    sealed class Rig
    {
        public readonly GameTables T;
        public readonly UiModel Model;
        public readonly MeratMarketDialogController Market;
        public readonly UiHost MarketHost;
        public readonly List<MeretMarketBuy> Buys = new();
        public readonly List<MessageBoxData> Boxes = new(), BillBoxes = new();
        public readonly List<string> Notices = new(), Results = new();
        public readonly int Stack;
        public long Merets = 10_000;
        public MarketBillDialogController Bill;
        public MarketBillParam Param;
        public UiHost BillHost;
        Player billPlayer;
        readonly Player marketPlayer;

        public Rig(bool starEvent = false)
        {
            if (packs == null) { packs = TestData.Packs(DataSets.Dir()); src = TestData.Movies(packs); }
            T = GameTables.Shared(packs, "en");
            Model = new UiModel(T) { HasLocalPlayer = true };
            Model.Player.StarPointEvent = starEvent;
            Stack = Enumerable.Range(20000001, 400).First(id => T.Items.Get(id) is { SlotMax: > 1 });
            Market = new MeratMarketDialogController
            {
                Send = _ => { }, Notice = Notices.Add, ShowData = Boxes.Add, BlueBalance = () => Merets, AccountId = () => 10, CharacterId = () => 20,
                Feature = _ => true, OpenMarketBill = Open, EmptySlotCount = _ => 40,
                Buyer = new MeratBuyer { HasPlayer = () => true, JobGroup = () => 10, Level = () => 30, LevelCap = () => 99, ServerTime = () => 1500 },
            };
            Market.Purchases.Send = b => { Buys.Add(b); return true; };
            Market.Purchases.Text = id => T.Common(id);
            Market.Purchases.ShowResult = (_, text, _) => Results.Add(text);
            Market.Held.BasketAdded += Market.OnBasketAdded;
            Market.Held.BasketRemoved += Market.OnBasketRemoved;
            Market.Held.BasketUpdated += Market.OnBasketUpdated;
            MarketHost = Load(Market, out marketPlayer);
        }

        UiHost Load(UiController c, out Player player)
        {
            var (rt, p) = src.Open(c.Movie, r => r.Budget = 60_000_000);
            p.StageW = 1600; p.StageH = 1200;
            p.Translate = k => k.TrimStart('$');
            var host = new UiHost(p, c, Model);
            Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 20; i++) p.Tick();
            Assert.That(rt.Errors, Is.Empty);
            player = p;
            return host;
        }

        void Open(MarketBillParam p)
        {
            Param = p;
            Bill = new MarketBillDialogController { ShowBox = BillBoxes.Add, PlayerName = () => "Me", FeatureOn = _ => false };
            Bill.SetParam(p);
            BillHost = Load(Bill, out billPlayer);
        }

        public MeratPremiumProduct Premium(int id = Product, long pack10 = 65)
        {
            MeratPremiumProduct New(int i, int type, int count, long list, long sale, int bonus = 0) => new()
            {
                Id = i, Type = type, ItemId = Stack, Grade = 1, Quantity = count, BonusQuantity = bonus, Price = list, SalePrice = sale,
                Currency = 1, JobFlags = 0xfff, Giftable = 1, HasPoint = true, Point = count,
            };
            var m = New(id, 1, 1, 7, 7);
            m.Subs.Add(New(id + 2, 2, 50, 350, 300, bonus: 5));       // not in the order of the pieces
            m.Subs.Add(New(id + 1, 2, 10, 70, pack10));
            return m;
        }

        /// <summary>A page of the market with the products.</summary>
        public void Page(params MeratPremiumProduct[] products) => Market.Held.Apply(new MeretMarketBrowse
        {
            Mode = 0x1b, Page = 1, Count = products.Length, Total = products.Length,
            Products = products.Select(m => new MeratProduct { Kind = 0, Key = new MeratKey(m.Id, 0), Premium = m }).ToList(),
        });

        public void Click(string callback, int id = Product) => Market.OnCallback(callback, new object[] { MarketHost.Obj(("productOID", "P_" + id)) });

        public void ClickBasketRows(string callback, params int[] rows)
        {
            var arr = MarketHost.RT.Construct(MarketHost.RT.GetClass("Array"), Array.Empty<object>());
            foreach (int i in rows) MarketHost.Invoke(arr, "push", MarketHost.Obj(("index", i)));
            Market.OnCallback(callback, new object[] { arr });
        }

        object List => BillHost.Get(BillHost.Child("m_option"), "m_list");
        public object Line(int row) => BillHost.Invoke(BillHost.Child("m_itemList"), "getRendererAt", row);
        public string LineText(int row, string field) => (Rt.ToString(BillHost.Get(BillHost.Get(Line(row), field), "text")) ?? "").Trim();

        /// <summary>The choices the movie lists for a bill of one product: a member of each.</summary>
        public string[] Choices(string member)
        {
            var data = BillHost.Get(List, "dataProvider");
            int n = (int)Rt.ToNumber(BillHost.Get(data, "length"));
            return Enumerable.Range(0, n).Select(i => Rt.ToString(BillHost.Get(BillHost.Get(data, i.ToString()), member))).ToArray();
        }

        public void Pick(int choice) { BillHost.Set(List, "selectedIndex", choice); Tick(); }
        /// <summary>The line's drop down reports a choice only while its list is open.</summary>
        public void PickInLine(int row, int choice)
        {
            var menu = BillHost.Get(Line(row), "m_dropdownOption");
            BillHost.Invoke(menu, "open"); Tick();
            BillHost.Set(menu, "selectedIndex", choice);
            BillHost.Invoke(menu, "close"); Tick();
        }
        /// <summary>The basket's page, opened as a click on its tab does (the movie makes the page).</summary>
        public void OpenBasket() { MarketHost.Invoke(MarketHost.Entity, "changeTab", 6); Assert.That(Market.Page(6), Is.Not.Null); }

        /// <summary>A value of the row the basket page's list holds.</summary>
        public string BasketText(int row, string field)
        {
            var list = MarketHost.Get(Market.Page(6), "m_itemList");
            return (Rt.ToString(MarketHost.Get(MarketHost.Get(MarketHost.Get(list, "dataProvider"), row.ToString()), field)) ?? "").Trim();
        }
        /// <summary>The pack's name the basket page's first line has on the screen.</summary>
        public string BasketDrawn()
        {
            for (int i = 0; i < 5; i++) marketPlayer.Tick();
            var line = MarketHost.Invoke(MarketHost.Get(Market.Page(6), "m_itemList"), "getRendererAt", 0, 0);
            return (Rt.ToString(MarketHost.Get(MarketHost.Get(line, "m_selectedOption"), "text")) ?? "").Trim();
        }
        /// <summary>The server's answer to the packet <paramref name="i"/>: 0 bought, else its error.</summary>
        public void Answer(int i, int error = 0) =>
            Market.Purchases.OnAnswer(new MeretMarketPacket { Mode = (byte)(error == 0 ? 0x1e : 0x1f), Error = error, Buy = Buys[i] });
        public void GiftPage() { BillHost.Invoke(BillHost.Entity, "goGiftMode"); Tick(); }
        public void Tick() { for (int i = 0; i < 5; i++) billPlayer.Tick(); }
        public void BuyClick() => Bill.OnCallback("onClickBuy", Array.Empty<object>());

        public string Count(int n, int bonus = 0) => ClientFormat.Format(T.Common(bonus == 0 ? "s_common_count" : "s_common_count_bonus"), n, bonus);
        public string PriceChanged => T.Common("s_meratmarket_error_result_buy_change_price");
        public (int, int, long, int, int)[] Sent => Buys.Select(b => (b.PremiumId, b.Option, b.Price, b.Kind, b.Quantity)).ToArray();
    }

    [Test, GameData]
    public void TheBillListsTheProductAndItsPacksByPieces()
    {
        var r = new Rig();
        r.Page(r.Premium());
        r.Click("OnClickBuy");
        Assert.That(r.Choices("label"), Is.EqualTo(new[] { r.Count(1), r.Count(10), r.Count(50, 5) }));
        Assert.That(r.Choices("strSalePrice"), Is.EqualTo(new[] { "7", "65", "300" }));
        string off = r.T.Common("s_meratmarket_bill_sale_off");
        Assert.That(r.Choices("saleText"), Is.EqualTo(new[] { "", ClientFormat.Format(off, 7), ClientFormat.Format(off, 14) }), "whole percents, none without a sale");
        Assert.That(r.Choices("strPrice"), Is.EqualTo(new[] { "", "70", "350" }), "the struck list price");
        Assert.That((r.Bill.Total, r.LineText(0, "m_salePrice"), r.LineText(0, "m_selectedOption")), Is.EqualTo((7L, "7", r.Count(1))), "the single piece first");
    }

    [Test, GameData]
    public void ThePickedPackIsTheTotalThePacketAndTheNotice()
    {
        var r = new Rig();
        r.Page(r.Premium());
        r.Click("OnClickBuy");
        r.Pick(2);
        Assert.That((r.Bill.Total, r.LineText(0, "m_salePrice")), Is.EqualTo((300L, "300")));
        r.Pick(1);
        Assert.That((r.Bill.Total, r.Bill.Prices[3], r.LineText(0, "m_salePrice"), r.LineText(0, "m_selectedOption")), Is.EqualTo((65L, 65L, "65", r.Count(10))));
        r.BuyClick();
        r.BuyClick();
        Assert.That(r.Sent, Is.EqualTo(new[] { (Product, Pack10, 65L, 1, 1) }), "one packet for a double click");
        r.Market.Purchases.OnAnswer(MeretMarketPacket.Read(new Maple2.PacketLib.Tools.ByteReader(MeretMarketPacket.WriteSucceeded(r.Buys[0], 1, 0, 0, 0))));
        string name = ClientFormat.Format(r.T.Common("s_meratmarket_buy_itemname"), r.T.ItemName(r.Stack), r.Count(10));
        Assert.That(r.Results.Single(), Does.Contain(name));
    }

    [Test, GameData]
    public void WithoutAChoiceTheSinglePieceIsBought()
    {
        var r = new Rig();
        r.Page(r.Premium());
        r.Click("OnClickBuy");
        r.Pick(1);
        r.Pick(0);
        r.BuyClick();
        Assert.That(r.Sent, Is.EqualTo(new[] { (Product, 0, 7L, 1, 1) }));
    }

    /// <summary>The gift page draws the line again from its row; it keeps the pack's price, and the gift is that pack.</summary>
    [Test, GameData]
    public void AGiftIsThePickedPackAtTheShownPrice()
    {
        var r = new Rig();
        r.Page(r.Premium());
        r.Click("OnClickBuy");
        r.Pick(1);
        r.GiftPage();
        Assert.That((r.Bill.Total, r.LineText(0, "m_salePrice"), r.LineText(0, "m_selectedOption")), Is.EqualTo((65L, "65", r.Count(10))));
        r.Bill.OnCallback("onClickGiftOk", new object[] { "Friend", "hi" });
        Assert.That(r.Buys, Is.Empty, "the question first");
        r.BillBoxes.Single().InvokeCallback(0, null);
        Assert.That(r.Sent, Is.EqualTo(new[] { (Product, Pack10, 65L, 1, 1) }));
        Assert.That((r.Buys[0].Gift, r.Buys[0].Receiver), Is.EqualTo((1, "Friend")));
    }

    [Test, GameData]
    public void APackDearerThanTheMeretsIsRefused()
    {
        var r = new Rig { Merets = 30 };
        r.Page(r.Premium());
        r.Click("OnClickBuy");
        r.Pick(1);
        r.BuyClick();
        Assert.That(r.Buys, Is.Empty);
        Assert.That(r.Notices.Last(), Is.EqualTo(r.T.Common("s_err_lack_merat")));
    }

    /// <summary>A newer page came while the bill was open: a dearer pack, one with fewer pieces and one that is gone are refused, the same pack is bought.</summary>
    [TestCase(80, 10, 0)]
    [TestCase(65, 5, 0)]
    [TestCase(65, 0, 0)]
    [TestCase(65, 10, 1)]
    [GameData]
    public void APriceThatChangedUnderTheOpenBillIsNotBought(long newPrice, int pieces, int sent)
    {
        var r = new Rig();
        r.Page(r.Premium());
        r.Click("OnClickBuy");
        r.Pick(1);
        var newer = r.Premium(pack10: newPrice);
        newer.Subs.First(s => s.Id == Pack10).Quantity = pieces;
        newer.Subs.RemoveAll(s => s.Quantity == 0);
        r.Page(newer);
        r.BuyClick();
        Assert.That(r.Buys, Has.Count.EqualTo(sent));
        Assert.That(r.Boxes.Select(b => b.Msg), Is.EqualTo(sent == 0 ? new[] { r.PriceChanged } : Array.Empty<string>()));
    }

    [Test, GameData]
    public void ASaleThatEndedUnderTheOpenBillIsNotBought()
    {
        var r = new Rig();
        long off = 5;
        r.Market.SalePrice = p => p.SalePrice - off;
        r.Page(r.Premium());
        r.Click("OnClickBuy");
        r.Pick(1);
        Assert.That(r.Bill.Total, Is.EqualTo(60));
        off = 0;
        r.BuyClick();
        Assert.That((r.Buys.Count, r.Boxes.Single().Msg), Is.EqualTo((0, r.PriceChanged)));
    }

    /// <summary>A newer page says the buy limit is reached: the pack goes with its product.</summary>
    [Test, GameData]
    public void APackOfAProductThatSoldOutUnderTheOpenBillIsNotBought()
    {
        var r = new Rig();
        r.Page(r.Premium());
        r.Click("OnClickBuy");
        r.Pick(1);
        var newer = r.Premium();
        newer.BuyLimit = 1; newer.BuyLimitMax = 1; newer.BuyCount = 1;
        r.Page(newer);
        r.BuyClick();
        Assert.That((r.Buys.Count, r.Notices.Count), Is.EqualTo((0, 1)));
    }

    [Test, GameData]
    public void TheBasketAsksForThePackAndKeepsIt()
    {
        var r = new Rig();
        r.Page(r.Premium());
        r.Click("OnClickBasket");
        Assert.That((r.Market.Held.Basket.Count, r.Param?.Type), Is.EqualTo((0, (int?)4)), "the choice first");
        r.Pick(1);
        r.BuyClick();
        Assert.That(r.Buys, Is.Empty, "the basket buys nothing");
        Assert.That(r.Market.Held.Basket.Select(l => (l.Product.Key.PremiumId, l.Option)), Is.EqualTo(new[] { (Product, Pack10) }));

        var row = MeratMarketRows.BasketRow(r.Market.Held.Basket[0], 0, new MeratRowEnv { Model = r.Model });
        var single = MeratMarketRows.BasketRow(new MeratBasketEntry { Product = r.Market.Held.Basket[0].Product }, 0, new MeratRowEnv { Model = r.Model });
        Assert.That((row["selectedOption"], single["selectedOption"]), Is.EqualTo(((object)r.Count(10), (object)r.Count(1))));
        Assert.That((row["price"], single["price"]), Is.EqualTo(((object)"70", (object)"")), "the pack's list price");
        Assert.That((string)row["salePrice"], Does.Contain("65"));

        r.Market.ChangeTab(6);
        r.Market.OnCallback("onClickBuyBasketItem", new object[] { r.MarketHost.Obj(("index", 0)) });
        Assert.That((r.Bill.Total, r.LineText(0, "m_salePrice"), r.LineText(0, "m_selectedOption")), Is.EqualTo((65L, "65", r.Count(10))));
        r.BuyClick();
        Assert.That(r.Sent, Is.EqualTo(new[] { (Product, Pack10, 65L, 2, 1) }));
    }

    [Test, GameData]
    public void ClosingTheBasketsBillPutsNothingIn()
    {
        var r = new Rig();
        r.Page(r.Premium());
        r.Click("OnClickBasket");
        r.Pick(1);
        r.Bill.Close();
        Assert.That((r.Market.Held.Basket.Count, r.Buys.Count), Is.EqualTo((0, 0)));
    }

    /// <summary>Two lines: each has its own drop down, and the two packets are the two picks.</summary>
    [Test, GameData]
    public void EveryLineOfABasketBillHasItsOwnPack()
    {
        var r = new Rig();
        const int other = Product + 100;
        r.Page(r.Premium(), r.Premium(other));
        r.Market.Held.AddBasketLine(new MeratBasketEntry { Product = r.Market.Held.FindProduct(new MeratKey(Product, 0)), Option = Pack10 });
        r.Market.Held.AddBasketLine(new MeratBasketEntry { Product = r.Market.Held.FindProduct(new MeratKey(other, 0)) });
        r.Market.ChangeTab(6);
        r.ClickBasketRows("onClickBuyBasketItemAll", 0, 1);
        Assert.That(r.Bill.Total, Is.EqualTo(72));
        r.PickInLine(1, 2);
        Assert.That((r.Bill.Total, r.LineText(0, "m_salePrice"), r.LineText(1, "m_salePrice")), Is.EqualTo((365L, "65", "300")));
        r.PickInLine(0, 0);
        Assert.That(r.Bill.Total, Is.EqualTo(307));
        r.BuyClick();
        foreach (int i in new[] { 0, 1 })
            r.Market.Purchases.OnAnswer(MeretMarketPacket.Read(new Maple2.PacketLib.Tools.ByteReader(MeretMarketPacket.WriteSucceeded(r.Buys[i], 1, 0, 0, 0))));
        Assert.That(r.Sent, Is.EqualTo(new[] { (Product, 0, 7L, 2, 1), (other, other + 2, 300L, 2, 1) }));
    }

    /// <summary>The bill's line says how many pieces a product without packs has; an item that does not stack says nothing.</summary>
    [Test, GameData]
    public void TheLineOfAProductWithoutPacksNamesItsPieces()
    {
        var r = new Rig();
        var bundle = r.Premium();
        bundle.Subs.Clear(); bundle.Quantity = 5; bundle.BonusQuantity = 2;
        var coat = r.Premium(Product + 100);
        coat.Subs.Clear(); coat.ItemId = 11400003;
        r.Page(bundle, coat);
        r.Click("OnClickBuy");
        Assert.That(r.LineText(0, "m_selectedOption"), Is.EqualTo(r.Count(5, 2)));
        r.Click("OnClickBuy", Product + 100);
        Assert.That(r.LineText(0, "m_selectedOption"), Is.Empty);
        r.Click("OnClickBasket", Product + 100);
        Assert.That(r.Market.Held.Basket, Has.Count.EqualTo(1), "without packs there is no choice to make");
    }

    /// <summary>With the star point event the bill sums the points of the picked pack and the packet says so.</summary>
    [Test, GameData]
    public void TheStarPointsAreThePickedPacks()
    {
        var r = new Rig(starEvent: true);
        r.Page(r.Premium());
        r.Click("OnClickBuy");
        Assert.That(r.Bill.Paybacks.GetValueOrDefault(0xf), Is.EqualTo(1));
        r.Pick(1);
        Assert.That(r.Bill.Paybacks.GetValueOrDefault(0xf), Is.EqualTo(10));
        r.BuyClick();
        Assert.That((r.Buys.Single().StarPoint, r.Buys[0].Option), Is.EqualTo((true, Pack10)));
    }

    /// <summary>A pack without a point price gives none, whatever number the server sends with it.</summary>
    [Test, GameData]
    public void APackWithoutStarPointsAddsNone()
    {
        var r = new Rig(starEvent: true);
        var m = r.Premium();
        m.Subs.First(s => s.Id == Pack10).HasPoint = false;
        r.Page(m);
        r.Click("OnClickBuy");
        r.Pick(1);
        Assert.That(r.Bill.Paybacks.GetValueOrDefault(0xf), Is.EqualTo(0));
    }

    /// <summary>The same number in another currency, or another grade of the item, is not what the bill showed.</summary>
    [TestCase(2, 1)]
    [TestCase(1, 4)]
    [GameData]
    public void ACurrencyOrGradeThatChangedUnderTheOpenBillIsNotBought(byte currency, byte grade)
    {
        var r = new Rig();
        r.Page(r.Premium());
        r.Click("OnClickBuy");
        r.Pick(1);
        var newer = r.Premium();
        foreach (var p in newer.Subs.Append(newer)) { p.Currency = currency; p.Grade = grade; }
        r.Page(newer);
        r.BuyClick();
        Assert.That((r.Buys.Count, r.Boxes.Single().Msg), Is.EqualTo((0, r.PriceChanged)));
    }

    /// <summary>The bill of a product with merets back shows how many: another rate is another offer.</summary>
    [TestCase(30, 0)]
    [TestCase(50, 1)]
    [GameData]
    public void APaybackThatChangedUnderTheOpenBillIsNotBought(int rate, int sent)
    {
        var r = new Rig();
        MeratPremiumProduct Payback(int percent)
        {
            var m = r.Premium();
            m.Type = 7; m.RandomRate = (byte)percent; m.Price = m.SalePrice = 1000; m.Subs.Clear();
            return m;
        }
        r.Page(Payback(50));
        Assert.That(r.Market.OpenBuyBill(new[] { (r.Market.Held.FindProduct(new MeratKey(Product, 0)), 0L, 1) }, 3, 1), Is.True);
        Assert.That(r.Param.Rows[0].RandomPayback, Is.GreaterThan(0));
        r.Page(Payback(rate));
        r.BuyClick();
        Assert.That(r.Buys, Has.Count.EqualTo(sent));
        Assert.That(r.Boxes.Select(b => b.Msg), Is.EqualTo(sent == 0 ? new[] { r.PriceChanged } : Array.Empty<string>()));
    }

    /// <summary>A basket of which the server refuses one line: the box says so, the bought line goes and the refused one stays for another try.</summary>
    [Test, GameData]
    public void ARefusedLineStaysInTheBasket()
    {
        var r = new Rig();
        const int other = Product + 100;
        r.Page(r.Premium(), r.Premium(other));
        r.Market.Held.AddBasketLine(new MeratBasketEntry { Product = r.Market.Held.FindProduct(new MeratKey(Product, 0)), Option = Pack10 });
        r.Market.Held.AddBasketLine(new MeratBasketEntry { Product = r.Market.Held.FindProduct(new MeratKey(other, 0)) });
        r.Market.ChangeTab(6);
        r.ClickBasketRows("onClickBuyBasketItemAll", 0, 1);
        r.BuyClick();
        r.Answer(0, error: 0x95);
        r.Answer(1);
        Assert.That(r.Results, Has.Count.EqualTo(1));
        Assert.That(r.Market.Held.Basket.Select(l => (l.Product.Key.PremiumId, l.Option)), Is.EqualTo(new[] { (Product, Pack10) }));
        r.Market.OnCallback("onClickBuyBasketItem", new object[] { r.MarketHost.Obj(("index", 0)) });
        r.BuyClick();
        Assert.That(r.Sent.Last(), Is.EqualTo((Product, Pack10, 65L, 2, 1)), "and can be bought again");
    }

    /// <summary>A line taken out of the basket while the answer is on its way moves the others up: the bought one still is the one that goes.</summary>
    [Test, GameData]
    public void ALineRemovedDuringTheBuyDoesNotChangeWhichOneWasBought()
    {
        var r = new Rig();
        int[] ids = { Product, Product + 100, Product + 200 };
        r.Page(ids.Select(id => r.Premium(id)).ToArray());
        foreach (int id in ids) r.Market.Held.AddBasketLine(new MeratBasketEntry { Product = r.Market.Held.FindProduct(new MeratKey(id, 0)) });
        r.Market.ChangeTab(6);
        r.Market.OnCallback("onClickBuyBasketItem", new object[] { r.MarketHost.Obj(("index", 1)) });
        r.BuyClick();
        r.Market.OnCallback("onClickRemoveBasketItem", new object[] { 0 });
        r.Answer(0);
        Assert.That(r.Market.Held.Basket.Select(l => l.Product.Key.PremiumId), Is.EqualTo(new[] { ids[2] }));
    }

    /// <summary>A basket line is of the product as the last page brought it: its row, its bill and its packet have the price of now, also when
    /// the page came long before the bill was opened.</summary>
    [TestCase(false)]
    [TestCase(true)]
    [GameData]
    public void ABasketLineHasThePriceOfTheNewestPage(bool pageOpen)
    {
        var r = new Rig();
        r.Page(r.Premium());
        r.Market.Held.AddBasketLine(new MeratBasketEntry { Product = r.Market.Held.FindProduct(new MeratKey(Product, 0)), Option = Pack10 });
        if (pageOpen) r.OpenBasket();
        r.Page(r.Premium(pack10: 68));
        if (!pageOpen) r.OpenBasket();
        Assert.That(r.BasketText(0, "salePrice"), Does.Contain("68"));
        r.Market.OnCallback("onClickBuyBasketItem", new object[] { r.MarketHost.Obj(("index", 0)) });
        Assert.That((r.Bill.Total, r.LineText(0, "m_salePrice")), Is.EqualTo((68L, "68")));
        r.BuyClick();
        Assert.That(r.Sent, Is.EqualTo(new[] { (Product, Pack10, 68L, 2, 1) }));
        Assert.That(r.Boxes, Is.Empty);
    }

    /// <summary>The product of a basket line lost its pack: the line shows no price (the single piece's is another offer) and a buy says why not.</summary>
    [Test, GameData]
    public void ABasketLineWhosePackIsGoneIsNotBought()
    {
        var r = new Rig();
        r.Page(r.Premium());
        r.Market.Held.AddBasketLine(new MeratBasketEntry { Product = r.Market.Held.FindProduct(new MeratKey(Product, 0)), Option = Pack10 });
        r.OpenBasket();
        Assert.That(r.BasketDrawn(), Is.EqualTo(r.Count(10)));
        var newer = r.Premium();
        newer.Subs.RemoveAll(s => s.Id == Pack10);
        r.Page(newer);
        Assert.That((r.BasketText(0, "salePrice"), r.BasketText(0, "price"), r.BasketText(0, "selectedOption")), Is.EqualTo(("", "", "")));
        Assert.That(r.BasketDrawn(), Is.Empty);
        r.Market.OnCallback("onClickBuyBasketItem", new object[] { r.MarketHost.Obj(("index", 0)) });
        Assert.That((r.Param, r.Boxes.Single().Msg), Is.EqualTo(((MarketBillParam)null, r.T.Common("s_meratmarket_error_result_buy_not_sale"))));
        Assert.That(r.Market.Held.Basket, Has.Count.EqualTo(1), "the player takes it out");
    }

    /// <summary>A page that came while the pack was picked for the basket: the line has the new price, and a pack that is gone does not go in.</summary>
    [TestCase(false)]
    [TestCase(true)]
    [GameData]
    public void ThePackPutInTheBasketIsTheNewestPages(bool gone)
    {
        var r = new Rig();
        r.Page(r.Premium());
        r.Click("OnClickBasket");
        r.Pick(1);
        var newer = r.Premium(pack10: 68);
        if (gone) newer.Subs.RemoveAll(s => s.Id == Pack10);
        r.Page(newer);
        r.BuyClick();
        Assert.That(r.Market.Held.Basket.Select(l => (ReferenceEquals(l.Product.Premium, newer), l.Option)), Is.EqualTo(gone ? Array.Empty<(bool, int)>() : new[] { (true, Pack10) }));
        Assert.That(r.Boxes.Count, Is.EqualTo(gone ? 1 : 0));
    }

    /// <summary>MailBook asks the field for its tutorial flag: the HUD hands it over where it takes the session's mails.</summary>
    [Test]
    public void TheHudTellsTheMailBookAboutTutorialFields()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "game", "ui", "HudScene.Mail.cs"))) d = d.Parent;
        string hud = File.ReadAllText(Path.Combine(d!.FullName, "game", "ui", "HudScene.Mail.cs"));
        int watch = hud.IndexOf("void WatchMails()", StringComparison.Ordinal), end = hud.IndexOf("Action unwatchMails;", StringComparison.Ordinal);
        Assert.That(hud[watch..end], Does.Contain("book.HasTutorial = FieldHasTutorial;"));
    }

    [TestCase(false, 3)]
    [TestCase(true, 0)]
    public void ATutorialFieldShowsNoMailNotices(bool tutorial, int notices)
    {
        var book = new MailBook(MailTexts.Empty()) { HasTutorial = () => tutorial };
        int shown = 0;
        book.Notice += (_, _, _) => shown++;
        book.Apply(new MailMessage.New(1, true, 1), false, 0);
        book.Apply(new MailMessage.Full(), false, 0);
        book.Apply(new MailMessage.Gift("Friend", 0, 1, 1, 1, "", ""), false, 0);
        Assert.That(shown, Is.EqualTo(notices));
    }
}
