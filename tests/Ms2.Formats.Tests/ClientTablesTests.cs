using System.Xml.Linq;
using Ms2.Formats.Tables;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The table readers of Ms2.Formats.Tables, which a server can take without the rest of Ms2.Formats: the client's
/// row pick (IsElementAvailable, SelectFeatureElement, FUN_14028faa0) and the gacha_info, itemexchangescrolltable and
/// itemenchanttransform loaders (ItemGachaBoxTable::Load, CItemExchangeScrollTable::Load,
/// CItemEnchantTransformTable::LoadItemEnchantTransform).</summary>
public class ClientTablesTests
{
    static readonly Dictionary<string, int> Levels = new() { ["A"] = 1, ["B"] = 2 };
    static readonly RowPick Kr = new("KR", f => Levels.ContainsKey(f), f => Levels.GetValueOrDefault(f));

    static XElement Root(string rows) => RowPick.Ms2Root("<ms2>" + rows + "</ms2>");

    [Test]
    public void AvailableNeedsOwnLocaleAndEnabledFeature()
    {
        Assert.That(Kr.Available(new XElement("r")), Is.True);
        Assert.That(Kr.Available(XElement.Parse("<r locale='KR' feature='A'/>")), Is.True);
        Assert.That(Kr.Available(XElement.Parse("<r locale='CN'/>")), Is.False);
        Assert.That(Kr.Available(XElement.Parse("<r feature='Off'/>")), Is.False);
    }

    [Test]
    public void CollectKeepsHigherFeatureThenOwnLocaleInTheKeptPlace()
    {
        var root = Root(
            "<x id='1' v='a'/><x id='2' v='b'/><x id='1' feature='B' v='c'/><x id='1' feature='A' v='d'/>" +
            "<x id='3' locale='KR' v='e'/><x id='3' v='f'/><x id='2' locale='CN' v='g'/>");
        var rows = Kr.Collect(root, "x", "id").Select(e => (string)e.Attribute("v")).ToArray();
        // id 1: B (level 2) replaces the plain row and moves to its position; A (level 1) loses. id 3: the KR row stays.
        Assert.That(rows, Is.EqualTo(new[] { "b", "c", "e" }));
    }

    [Test]
    public void GachaBoxDefaultsCoinAmountToOneAndPicksOwnLocale()
    {
        var root = Root(
            "<randomBox randomBoxID='5' randomBoxGroup='9' individualDropBoxID='77' shopID='3' coinItemID='20300' locale='CN' coinItemAmount='7'/>" +
            "<randomBox randomBoxID='5' randomBoxGroup='9' individualDropBoxID='78' shopID='3' coinItemID='20300' locale='KR'/>" +
            "<randomBox randomBoxID='2' coinItemAmount='10' seasonNumberOnIcon='true'/>");
        var boxes = GachaBoxTable.Read(root, Kr);
        Assert.That(boxes.Keys, Is.EqualTo(new[] { 2, 5 }));
        Assert.That(boxes[5].IndividualDropBoxId, Is.EqualTo(78u));
        Assert.That(boxes[5].CoinItemAmount, Is.EqualTo(1u));
        Assert.That(boxes[2].CoinItemAmount, Is.EqualTo(10u));
        Assert.That(boxes[2].SeasonNumberOnIcon, Is.True);
    }

    [Test]
    public void ExchangeScrollLaterAvailableRowWins()
    {
        var root = Root(
            "<exchange id='4' type='exchange' maxGrade='2'><receipe id='100' rank='1' count='1'/><exchange id='200' rank='3' count='2'/>" +
            "<require meso='5000000000'><item id='300:Tag1,2,4'/><item id='0,1,1'/><item id='301,1'/></require></exchange>" +
            "<exchange id='4' type='upgrade' feature='Off'/>" +
            "<exchange id='4' type='trading' tradableCountDeduction='1'><requireEquip id='9' rank='x'/></exchange>");
        var rows = ExchangeScrollTable.Read(root, Kr);
        var r = rows[4];
        Assert.That(r.Type, Is.EqualTo(ExchangeScrollTable.Kind.Trading));
        Assert.That(r.TradableCountDeduction, Is.EqualTo(1));
        Assert.That(r.Recipe, Is.Null, "the later row replaces the whole info");
        Assert.That(r.RequireEquip!.Value.Id, Is.EqualTo(9u));
        Assert.That(r.RequireEquip!.Value.Rank, Is.EqualTo(0), "Unk_ReadRank leaves 0 for a rank that is no number");
    }

    [Test]
    public void ExchangeScrollRequireItemsNeedThreePartsAndAnId()
    {
        var root = Root(
            "<exchange id='1' type='bogus'><require meso='5000000000'><item id='300:Tag1,2,4'/><item id='0,1,1'/><item id='301,1'/><item id='302,,1,5'/></require></exchange>");
        var r = ExchangeScrollTable.Read(root, Kr)[1];
        Assert.That(r.Type, Is.EqualTo(ExchangeScrollTable.Kind.None));
        Assert.That(r.Meso, Is.EqualTo(5000000000L));
        Assert.That(r.Require.Select(i => (i.Id, i.Tag, i.Rank, i.Count)),
            Is.EqualTo(new[] { (300u, "Tag1", "2", 4u), (302u, (string)null, "1", 5u) }));
    }

    [Test]
    public void EnchantTransformStopsAtABadRow()
    {
        const string good = "<transform inputRank='4' inputLimitLevel='60' inputEnchantLevel='10' inputSlot='1,2' inputItemId='11,12' needMeso='5000000000' output1Id='90' output1Rank='4' output1Count='1' output2Id='91' output2Rank='0' output2Count='1'/>";
        var ok = EnchantTransformTable.Read(Root(good + "<transform locale='CN' inputRank='0'/>"), Kr);
        Assert.That(ok.Loaded, Is.True);
        Assert.That(ok.Rows, Has.Count.EqualTo(1));
        Assert.That(ok.Rows[0].InputSlots, Is.EqualTo(new uint[] { 1, 2 }));
        Assert.That(ok.Rows[0].NeedMeso, Is.EqualTo(5000000000L));
        Assert.That(ok.Rows[0].Outputs, Has.Count.EqualTo(1), "output2 with a rank of 0 is not read");

        var bad = EnchantTransformTable.Read(Root(good + "<transform inputRank='4' inputSlot='1' inputItemId='11' output1Id='90' output1Rank='4'/>" + good), Kr);
        Assert.That(bad.Loaded, Is.False);
        Assert.That(bad.FailedRow, Is.EqualTo(1));
        Assert.That(bad.Rows, Has.Count.EqualTo(1));
    }
}
