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
}
