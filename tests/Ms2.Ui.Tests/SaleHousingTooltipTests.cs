using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// An install item's tooltip price (ASTooltip::SetItemSellPrice @0x1409cd9c0, astooltip.cpp:1779-1797) over the housing rows of
/// MS2_DATA and MS2_GMS2_DATA: a priced row shows common string 0x6f9 ("Price") and the row's price after the SaleHousing events
/// (CGameRule::FUN_14047bc50), a maid already owned shows none (ItemHousing::FUN_140549470). No install item of either data set has shopSell, so the
/// sellable branch (the sell price in the row's money type) is not reached here. The old code left the member out for every
/// install item.
/// </summary>
[NonParallelizable]
[DataFixture]
public class SaleHousingTooltipTests
{
    static UiModel NewModel()
    {
        var packs = TestData.Packs(DataSets.Dir());
        return new UiModel(GameTables.Shared(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f) };
    }

    static ItemTooltip Tip(UiModel m, int id)
    {
        var tip = new ItemTooltip(m, 0x80);
        tip.Fill(Item.Create(m.Tables.Items, id, 1));
        return tip;
    }

    static string Price(UiModel m, int type, long amount)
    {
        bool red = m.IsFeatureEnabled(Feature.RedMerat);
        var (icon, vspace) = type switch
        {
            9 => (red ? "export_common_icon_redmerat" : "export_common_icon_merat", -4),
            3 when red && m.IsFeatureEnabled(Ms2.Ui.Hud.CubeBillDialogController.RedMeratUGCDesign) => ("export_common_icon_rbmerat", -4),
            _ => Shop.ShopController.CurrencyIcon(type, 0, red),
        };
        return Ms2.Quest.ClientFormat.Format(m.Tables.Common("s_common_payment"), AchieveTexts.Group(amount), icon, vspace);
    }

    [Test]
    [GameData]
    public void APricedInstallItemShowsTheHousingPriceAfterTheSaleEvents()
    {
        var m = NewModel();
        var t = m.Tables;
        var priced = t.Housing.Rows.Where(h => h.HasPrice && h.Price > 0 && t.Items.Get(h.ItemId) is { IsInstallItem: true, ShopSell: false, HasMaidId: false })
            .ToList();
        TestContext.WriteLine($"priced install rows {priced.Count}; money types {string.Join(",", priced.Select(h => h.MoneyType).Distinct().OrderBy(x => x))}");
        Assert.That(priced, Is.Not.Empty);
        string label = t.Common(0x6f9);
        Assert.That(label, Is.Not.Empty);
        int checkedRows = 0;
        foreach (var h in priced.Take(200))
        {
            var tip = Tip(m, h.ItemId);
            string want = label + " : " + Price(m, h.MoneyType, h.Price);
            Assert.That(tip.Data.TryGetValue("itemSellPrice", out var v) ? v : null, Is.EqualTo(want), $"item {h.ItemId}");
            checkedRows++;
        }
        TestContext.WriteLine($"checked {checkedRows}; e.g. {Tip(m, priced[0].ItemId).Data["itemSellPrice"]}");

        // a SaleHousing event on the first row's filter and type: the sale price, drawn by the tooltip
        var row = priced[0];
        var sales = new SaleHousings();
        sales.Apply(new GameEventMessage(0, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false)
        {
            EventContexts = new List<object> { new SaleHousingEvent(10131, new[] { new SaleCube(row.Filter, row.MoneyType, 3000) }) },
        });
        long sale = sales.SalePrice(row.Filter, row.MoneyType, row.Price);
        Assert.That(sale, Is.LessThan(row.Price));
        m.HousingSalePrice = sales.SalePrice;
        var onSale = Tip(m, row.ItemId);
        Assert.That(onSale.Data["itemSellPrice"], Is.EqualTo(label + " : " + Price(m, row.MoneyType, sale)));
        Assert.That(TooltipTests.Draw(onSale.Data), Has.Some.Contains(label + " : " + AchieveTexts.Group(sale)));
    }

    [Test]
    [GameData]
    public void AnUnpricedRowOrAnOwnedMaidShowsNoPrice()
    {
        var m = NewModel();
        var t = m.Tables;
        var unpriced = t.Housing.Rows.FirstOrDefault(h => !h.HasPrice && t.Items.Get(h.ItemId) is { IsInstallItem: true, ShopSell: false });
        if (unpriced != null) Assert.That(Tip(m, unpriced.ItemId).Data.ContainsKey("itemSellPrice"), Is.False, $"unpriced {unpriced.ItemId}");

        var maid = t.Housing.Rows.FirstOrDefault(h => h.HasPrice && t.Items.Get(h.ItemId) is { IsInstallItem: true, ShopSell: false, HasMaidId: true });
        TestContext.WriteLine($"unpriced {unpriced?.ItemId}; maid {maid?.ItemId}");
        Assert.That(unpriced != null || maid != null, Is.True, "a data set with neither case");
        if (maid == null) return;
        var asked = new List<int>();
        m.CubeOwnedCount = (id, _, _) => { asked.Add(id); return 0; };
        Assert.That(Tip(m, maid.ItemId).Data.ContainsKey("itemSellPrice"), Is.True, "a maid not owned yet is priced");
        m.CubeOwnedCount = (id, _, _) => { asked.Add(id); return 1; };
        Assert.That(Tip(m, maid.ItemId).Data.ContainsKey("itemSellPrice"), Is.False, "a maid owned already is not");
        Assert.That(asked, Is.EqualTo(new[] { maid.ItemId, maid.ItemId }));
    }
}
