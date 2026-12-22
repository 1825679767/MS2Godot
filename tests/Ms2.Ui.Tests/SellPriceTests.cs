using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CItemData::GetSellPrice (itemdata.cpp:1508) over every sellable item: the tooltip's line and the sell boxes show the one price.
/// Before, an equipment item without a price from level 57 had no line in the tooltip and 0 in the sell box, where the client takes
/// its rank's SellPrice...Max constant.
/// </summary>
[DataFixture]
public class SellPriceTests
{
    static readonly string[] MaxKeys =
        { "SellPriceNormalMax", "SellPriceRareMax", "SellPriceEliteMax", "SellPriceExcellentMax", "SellPriceLegendaryMax", "SellPriceArtifactMax" };

    /// <summary>The equipmentSellPrice rows of table/multicontrol.xml by rank, read here from the file.</summary>
    static Dictionary<int, float> Rates(PackSet packs)
    {
        var rates = new Dictionary<int, float>();
        if (TablePath.Resolve(packs, "multicontrol.xml") is not { } path) return rates;
        foreach (var e in GameStrings.Parse(packs.Read("Xml", path)).Root!.Elements("multi"))
            if ((string)e.Attribute("type") == "equipmentSellPrice")
                rates.TryAdd((int)e.Attribute("key"), float.Parse((string)e.Attribute("value"), CultureInfo.InvariantCulture));
        return rates;
    }

    [Test]
    [GameData]
    public void EverySellableItemShowsTheClientsPriceInTheTooltipAndTheSellBox()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var model = new UiModel(new GameTables(packs, "en")) { HasLocalPlayer = true };
        var constants = FeatureElements.Constants(packs);
        uint[] max = MaxKeys.Select(k => constants.UInt(k, 0)).ToArray();
        Assert.That(max, Is.All.GreaterThan(0u), "the data has the six constants");
        var rates = Rates(packs);
        var bag = new InventoryController { BoundModel = model };
        int items = 0, prices = 0, atConstant = 0;
        var tooltip = new List<string>();
        var box = new List<string>();
        foreach (int id in model.Tables.Items.Ids())
        {
            if (model.Tables.Items.Get(id) is not { ShopSell: true, IsInstallItem: false } d) continue;
            items++;
            for (int rank = 1; rank <= 6; rank++)
            {
                if (Item.Create(d, rank) is not { } item) continue;
                item.Rarity = rank;
                long expect = d.SellPrices.Count switch { 0 => 0, 1 => d.SellPrices[0], 6 => d.SellPrices[rank - 1], _ => 0 };
                if (d.Type == 1)
                {
                    if (expect == 0 && !d.HasSkinType && d.LevelLimit >= 57) { expect = max[rank - 1]; atConstant++; }
                    expect = (long)((float)expect * (rates.TryGetValue(rank, out float rate) ? rate : 1f));
                }
                prices++;
                var tip = new ItemTooltip(model, 0x80);
                tip.SetSellPrice(item);
                string text = NumberText.MesoText(expect.ToString(CultureInfo.InvariantCulture));
                string line = tip.Data.TryGetValue("itemSellPrice", out var v) ? v as string : null;
                if (line == null || !line.Contains($" : {text} <Img")) tooltip.Add($"{id} rank {rank}: {expect}, the tooltip has {line ?? "no line"}");
                long sells = bag.SellPriceOf(item);
                if (sells != expect) box.Add($"{id} rank {rank}: {expect}, the sell box has {sells}");
            }
        }
        TestContext.Out.WriteLine($"{items} sellable items, {prices} prices, {atConstant} at the constant; {tooltip.Count} other in the tooltip, {box.Count} other in the sell box");
        Assert.That(items, Is.GreaterThan(5000));
        Assert.Multiple(() =>
        {
            Assert.That(tooltip.Take(5), Is.Empty, $"{tooltip.Count} tooltip lines");
            Assert.That(box.Take(5), Is.Empty, $"{box.Count} sell box prices");
        });
    }

    [Test]
    [GameData]
    public void TheConstantIsForEquipmentWithoutPriceAndSkinFromLevel57()
    {
        var t = new GameTables(TestData.Packs(DataSets.Dir()), "en");
        ItemData Load(string env) => ItemData.Load(1, XElement.Parse(env));
        long Of(string property, int level, int rank) => t.SellPrice(Load($"<environment><property {property}<limit levelLimit=\"{level}\"/></environment>"), rank);
        const string free = "type=\"1\"><sell price=\"0,0,0,0,0,0\"/></property>";
        for (int rank = 1; rank <= 6; rank++)
        {
            Assert.That(Of(free, 57, rank), Is.EqualTo((long)((float)t.SellPriceMax(rank) * t.EquipmentSellRate(rank))).And.GreaterThan(0));
            Assert.That(Of(free, 56, rank), Is.Zero, "below level 57");
            Assert.That(Of(free.Replace("type=\"1\"", "type=\"2\""), 60, rank), Is.Zero, "no equipment");
            Assert.That(Of(free.Replace("type=\"1\"", "type=\"1\" skinType=\"1\""), 60, rank), Is.Zero, "a skin");
            Assert.That(Of("type=\"1\"><sell price=\"7000\"/></property>", 60, rank), Is.EqualTo((long)(7000f * t.EquipmentSellRate(rank))), "one price for every rank");
        }
        Assert.That((t.SellPriceMax(0), t.SellPriceMax(7), t.SellPrice(null, 1)), Is.EqualTo((0u, 0u, 0L)));
    }
}
