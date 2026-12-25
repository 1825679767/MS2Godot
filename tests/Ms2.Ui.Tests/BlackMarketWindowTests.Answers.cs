using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

// answers that come late, twice, as a refusal or never; goods and items that change meanwhile
public partial class BlackMarketWindowTests
{
    sealed partial class Rig
    {
        public void Found(params BlackMarketProduct[] found) { Book.OnBlackMarket(new BlackMarketMessage.SearchResult(found)); C.ReplyReceived(4); }
        public BlackMarketProduct[] Products(int from, int count) => Enumerable.Range(from, count).Select(i => Product(i)).ToArray();
        public BlackMarketSearch AskedFor() { Pass(1200); return Take().OfType<BlackMarketSearchRequest>().Single().Condition; }
        public void Refuse(int type) => Book.OnBlackMarket(new BlackMarketMessage.Error((byte)type, 39, 0, 0, 0) { Mode = 0 });
        /// <summary>The window in another form, and its lists asked for again as the hud does.</summary>
        public void Replace() { C.BeforeReplaced(); Open(); C.Opened(); Sent.Clear(); }
        public void PageOn(int times) { for (int i = 0; i < times; i++) W.PickPage(true); }
    }

    // ---- paging

    [Test, GameData]
    public void EveryFurtherAnswerIsAskedForWithItsOwnPage()
    {
        var r = new Rig();
        r.Search(r.Products(1, 70));
        for (int batch = 1; batch <= 3; batch++)
        {
            r.PageOn(10);
            Assert.That(r.AskedFor().Page, Is.EqualTo(batch * 10 + 1));
            r.Found(r.Products(batch * 70 + 1, 70));
            Assert.That((r.W.PageNumber, r.W.IdAt(0)), Is.EqualTo((batch * 10 + 1, batch * 70 + 1L)));
        }
    }

    [Test, GameData]
    public void GoodsTheClientDoesNotKnowDoNotEndTheList()
    {
        var r = new Rig();
        var goods = r.Products(1, 70);
        goods[3] = new BlackMarketProduct { Id = 4, Count = 1, UnitPrice = 1000, ExpireTime = 100, ItemId = 99999999, Item = new EquipItem { Id = 99999999, Uid = 40, Rarity = 1, Amount = 1 } };
        r.Search(goods);
        Assert.That(r.Book.SearchProducts, Has.Count.EqualTo(69));
        r.PageOn(9);
        Assert.That(r.W.CanGoOn, Is.True);
        r.PageOn(1);
        Assert.That(r.AskedFor().Page, Is.EqualTo(11));
    }

    [Test, GameData]
    public void GoodsThatMovedUpStandInTheListOnce()
    {
        var r = new Rig();
        r.Search(r.Products(1, 70));
        r.PageOn(10);
        r.AskedFor();
        r.Found(r.Products(69, 9));      // two were sold in between
        Assert.That(r.Book.SearchProducts.Select(p => p.Id), Is.EqualTo(Enumerable.Range(1, 77).Select(i => (long)i)));
        Assert.That((r.W.PageNumber, r.W.IdAt(0)), Is.EqualTo((11, 71L)));
    }

    [Test, GameData]
    public void ARefusedSearchLeavesTheGoodsAndTheirOrder([Values] bool sorted)
    {
        var r = new Rig();
        r.Search(r.Products(1, 70));
        r.PageOn(3);
        if (sorted) r.W.PickSort("level");
        else { r.Type(MarketField.Name, "abc"); r.W.PickSearch(); }
        r.AskedFor();
        r.Refuse(4);
        Assert.That((r.W.Notice, r.W.PageNumber, r.W.SortColumn, r.W.SortUp), Is.EqualTo((MarketNotice.None, 4, "price", true)));
        r.PageOn(7);
        var asked = r.AskedFor();
        Assert.That((asked.Page, asked.Name, (int)asked.Sort), Is.EqualTo((11, "", 0x15)), "more of the goods that show");
        r.Found(r.Products(71, 3));
        Assert.That((r.Book.SearchProducts.Count, r.W.PageNumber, r.W.IdAt(0)), Is.EqualTo((73, 11, 71L)));
    }

    [Test, GameData]
    public void AFirstSearchThatIsRefusedFoundNothingOut()
    {
        var r = new Rig();
        r.W.PickSearch();
        r.AskedFor();
        r.Refuse(4);
        Assert.That((r.W.Notice, r.W.SearchEnabled), Is.EqualTo((MarketNotice.Start, true)));
    }

    // ---- an answer that is late, or never comes

    [Test, GameData]
    public void ALateAnswerIsAskedForAndNothingIsBoughtTwice()
    {
        var r = new Rig();
        r.Search(r.Product(1, 5));
        r.Click(Rig.RowButton(0));
        r.Count(1);
        r.Say(0);
        r.Take();
        r.Pass(4000);
        Assert.That(r.Sent, Is.Empty);
        r.Pass(2000);
        Assert.That(r.Take(), Is.EqualTo(new IOutPacket[] { new BlackMarketOwnListRequest() }), "whether an answer still comes");
        Assert.That((r.W.Waiting, r.W.RowEnabled(0)), Is.EqualTo((true, false)), "it may");
        r.Book.OnBlackMarket(new BlackMarketMessage.Bought(1, 1) { Mode = 5 });
        Assert.That((r.W.Waiting, r.W.GoodsAt(0).Count), Is.EqualTo((false, 4)));
        r.Click(Rig.RowButton(0)); r.Count(1); r.Say(0);
        r.Own();
        Assert.That(r.W.Waiting, Is.True, "that list was asked for before this purchase");
    }

    [Test, GameData]
    public void AnAnswerThatNeverComesFreesTheButtonsOnceTheServerIsPastIt()
    {
        var r = new Rig();
        r.Search(r.Product(1));
        r.Click(Rig.RowButton(0));
        r.Say(0);
        r.Pass(6000);
        r.Take();
        r.Own();
        Assert.That((r.W.Waiting, r.W.RowEnabled(0), r.Sent.Count), Is.EqualTo((false, true, 0)), "and nothing is sent again");
    }

    [Test, GameData]
    public void ASearchWithoutAnAnswerIsGivenUpOnlyWhenTheServerIsPastIt()
    {
        var r = new Rig();
        r.Search(r.Products(1, 70));
        r.Type(MarketField.Name, "abc");
        r.W.PickSearch();
        r.AskedFor();
        r.Pass(12000);
        Assert.That(r.Take().OfType<BlackMarketOwnListRequest>().Count(), Is.GreaterThan(0));
        Assert.That(r.W.Loading, Is.True);
        r.Own();
        Assert.That((r.W.Loading, r.W.RowCount), Is.EqualTo((false, 7)));
        r.PageOn(10);
        Assert.That((r.AskedFor().Name, r.Book.Reload), Is.EqualTo(("", false)));
    }

    [Test, GameData]
    public void AnotherFormOfTheWindowWaitsForTheSameAnswer([Values] bool answered)
    {
        var r = new Rig();
        r.Search(r.Product(1));
        r.Click(Rig.RowButton(0));
        r.Say(0);
        r.Replace();
        Assert.That((r.W.Waiting, r.W.RowEnabled(0)), Is.EqualTo((true, false)));
        if (answered) r.Book.OnBlackMarket(new BlackMarketMessage.Error(5, 22, 1, 0, 0) { Mode = 0 }); else r.Own();
        Assert.That((r.W.Waiting, r.W.RowEnabled(0)), Is.EqualTo((false, true)));
    }

    [Test, GameData]
    public void AMarketThatOpensAgainWaitsUntilTheServerIsPastTheLastPurchase()
    {
        var r = new Rig();
        r.Search(r.Product(1));
        r.Click(Rig.RowButton(0));
        r.Say(0);
        r.C.CloseAtOnce();
        r.Open();
        Assert.That(r.W.Waiting, Is.True);
        r.C.Opened();
        r.Own();
        Assert.That(r.W.Waiting, Is.False);
    }

    [Test, GameData]
    public void ASearchGoesOnInAnotherFormOfTheWindow()
    {
        var r = new Rig();
        r.Search(r.Products(1, 8));
        r.W.PickSearch();
        r.AskedFor();
        r.Replace();
        Assert.That(r.W.Loading, Is.True);
        r.Found(r.Product(99));
        Assert.That((r.W.Loading, r.W.RowCount, r.W.IdAt(0)), Is.EqualTo((false, 1, 99L)));
    }

    // ---- a question that outlives the window

    [Test, GameData]
    public void AQuestionKeepsItsListingInAnotherFormOfTheWindow()
    {
        var r = new Rig();
        r.Own(r.Product(4, seller: 77));
        r.W.PickTab(true);
        r.Click(Rig.RowButton(0));
        r.Replace();
        r.Say(0);
        Assert.That(r.Take(), Is.EqualTo(new[] { new BlackMarketCancelRequest(4) }));
    }

    [Test, GameData]
    public void TheTermsKeepTheirSaleInAnotherFormOfTheWindow()
    {
        var r = new Rig();
        long uid = r.LayOut(30);
        r.Type(MarketField.Price, "5000"); r.Type(MarketField.Amount, "3");
        r.W.PickRegister();
        r.Replace();
        r.Say(0);
        Assert.That(r.Take(), Is.EqualTo(new[] { new BlackMarketRegisterRequest(uid, 5000, 3) }));
    }

    [Test, GameData]
    public void AMarketThatClosesTakesItsQuestionAlong([Values("buy", "take back", "sell")] string what)
    {
        var r = new Rig();
        r.Search(r.Product(1));
        r.Own(r.Product(4, seller: 77));
        if (what == "sell") { r.LayOut(3); r.Type(MarketField.Price, "5000"); r.W.PickRegister(); }
        else { r.W.PickTab(what == "take back"); r.Click(Rig.RowButton(0)); }
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        var box = r.Boxes[0];
        r.C.CloseAtOnce();
        Assert.That(r.Boxes, Is.Empty);
        box.Callback(0, box);
        Assert.That(r.Sent, Is.Empty, "and a yes that is under way does nothing");
    }

    // ---- what changes while the window is open

    [Test, GameData]
    public void ACountThatIsNoLongerThereIsNotAskedFor([Values(0, 31, 40)] int count)
    {
        var r = new Rig();
        r.Search(r.Product(1, 40));
        r.Click(Rig.RowButton(0));
        r.Book.OnBlackMarket(new BlackMarketMessage.Bought(1, 10) { Mode = 5 });
        r.Count(count);
        Assert.That((r.Boxes.Count, r.Sent.Count), Is.EqualTo((0, 0)));
        Assert.That(r.Shown, Has.Some.Contains("s_blackmarket_error_purchase_count"));
    }

    [Test, GameData]
    public void TheCounterHoldsWhatTheBagHolds()
    {
        var r = new Rig();
        long uid = r.LayOut(30);
        r.Type(MarketField.Price, "5000"); r.Type(MarketField.Amount, "20");
        r.Bag[0].SetCountClamped(8);
        r.C.BagChanged(uid);
        r.Pass(100);
        Assert.That((r.W.Sale?.Count, r.W.Pieces, r.W.PriceEach, r.Shown.Count), Is.EqualTo(((int?)8, 8, 5000L, 0)));
        r.Locked.Add(uid);
        r.C.BagChanged(uid);
        r.Pass(100);
        Assert.That((r.W.Sale, r.Shown.Count), Is.EqualTo(((MarketSale)null, 0)), "locked: off the counter, without a word");
        r.Locked.Clear();
        r.W.PickTab(false);
        r.LayOut(5);
        r.Bag.RemoveAt(1);
        r.C.BagChanged(0);
        r.Pass(100);
        Assert.That(r.W.Sale, Is.Null, "used up");
    }

    [Test, GameData]
    public void TheNewestOwnGoodsStayOnTop()
    {
        var r = new Rig();
        BlackMarketProduct P(long id, long listed) { var p = r.Product(id, seller: 77); return new() { Id = id, Count = 1, UnitPrice = 1000, ListedTime = listed, ExpireTime = 100, ItemId = p.ItemId, SellerAccountId = 77, Item = p.Item }; }
        r.Own(P(1, 10), P(2, 11));
        r.W.PickTab(true);
        r.Book.OnBlackMarket(new BlackMarketMessage.OwnAdded(P(3, 12)) { Mode = 2 });
        long[] before = { r.W.IdAt(0), r.W.IdAt(1), r.W.IdAt(2) };
        r.Own(P(1, 10), P(2, 11), P(3, 12));
        Assert.That((before, new[] { r.W.IdAt(0), r.W.IdAt(1), r.W.IdAt(2) }), Is.EqualTo((new[] { 3L, 2, 1 }, new[] { 3L, 2, 1 })));
    }

    [Test, GameData]
    public void TheFeeIsTheOneOfNow()
    {
        var r = new Rig(x => x.Book.Common = id => id == 0x92a ? "{0}|{1}|{2}|{3}" : $"#{id:x}");
        r.LayOut(3);
        string before = r.W.Told(MarketText.Fee);
        r.Book.FeeDiscountRate = () => 100;
        r.LayOut(4);
        Assert.That((before.Split('|')[1], r.W.Told(MarketText.Fee).Split('|')[1]), Is.EqualTo(("5", "1")));
    }

    [Test, GameData]
    public void TheCounterStaysLaidOutBehindTheSearch()
    {
        var r = new Rig();
        r.C.CanRegister = _ => true;
        long uid = r.LayOut(30);
        r.Type(MarketField.Price, "5000"); r.Type(MarketField.Amount, "3");
        r.W.PickTab(false);
        var filled = r.W.Fill;
        r.Replace();
        r.W.Fill = filled;
        Assert.That((r.W.Page, r.W.Sale?.Uid, r.W.PriceEach, r.W.Pieces), Is.EqualTo((0, (long?)uid, 5000L, 3)));
    }
}
