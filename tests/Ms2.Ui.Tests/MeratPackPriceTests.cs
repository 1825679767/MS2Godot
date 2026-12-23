using Ms2.Net.Packets;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>GetSalePrice of a pack (meratmarketbasketinfo.cpp:685): a sub product (type 2) takes the sale of its parent's coupon flags.</summary>
public class MeratPackPriceTests
{
    [Test]
    public void APacksSaleGoesByItsParentsCouponFlags()
    {
        var events = new ShopSaleEvents();
        events.Add(new PremiumMarketSaleEvent(1, 1000, new[] { 10 }, 100000));     // 10% off what coupon flag 2 covers
        var parent = new MeratPremiumProduct { Id = 1, Type = 1, ItemId = 1, Currency = 1, Price = 10, SalePrice = 10, CouponFlags = 2 };
        parent.Subs.Add(new MeratPremiumProduct { Id = 2, Type = 2, ItemId = 1, Currency = 1, Price = 100, SalePrice = 100, Parent = parent });
        Assert.That(MeratPacks.Of(parent, null, events.SalePrice).Select(p => (p.Id, p.SalePrice)), Is.EqualTo(new[] { (0, 9L), (2, 90L) }));

        var star = new PremiumProduct { Id = 1, Type = 1, ItemId = 1, Currency = 1, Price = 10, SalePrice = 10, CouponFlags = 2 };
        star.Sub.Add(new PremiumProduct { Id = 2, Type = 2, ItemId = 1, Currency = 1, Price = 100, SalePrice = 100 });
        Assert.That(MeratPacks.Of(star, null, events).Select(p => (p.Id, p.SalePrice)), Is.EqualTo(new[] { (0, 9L), (2, 90L) }), "the star shop's");
    }

    [Test]
    public void AProductHasOnlyItsOwnPacks()
    {
        var parent = new MeratPremiumProduct { Id = 1, Type = 1, ItemId = 1, SalePrice = 10 };
        parent.Subs.Add(new MeratPremiumProduct { Id = 2, Type = 2, ItemId = 1, SalePrice = 50 });
        var packs = MeratPacks.Of(parent, null, MeratProductRules.DefaultSalePrice);
        Assert.That(MeratPacks.Find(packs, 3), Is.Null);
        Assert.That(MeratPacks.Fill(new MarketBillRow(), packs, 3, null), Is.False, "no price for a pack the product does not have");
    }
}
