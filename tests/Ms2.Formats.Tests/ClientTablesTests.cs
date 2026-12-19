using System.Xml.Linq;
using Ms2.Formats.Tables;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The table readers of Ms2.Formats.Tables, which a server can take without the rest of Ms2.Formats: the client's
/// row pick (IsElementAvailable, SelectFeatureElement, FUN_14028faa0) and the gacha_info, itemexchangescrolltable and
/// itemenchanttransform loaders (ItemGachaBoxTable::Load, CItemExchangeScrollTable::Load,
/// CItemEnchantTransformTable::LoadItemEnchantTransform) and the individual drop boxes (ItemDropTable::LoadIndividualBoxes).</summary>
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
    public void LocaleCompareIsExactLikeTheClients()
    {
        // IsElementAvailable and FUN_14036dfa0 compare the locale with CString ==, so a row for "kr" is not the KR row.
        Assert.That(Kr.Available(XElement.Parse("<r locale='kr'/>")), Is.False);
        var root = Root("<x id='1' locale='kr' v='a'/><x id='1' v='b'/>");
        Assert.That(Kr.Collect(root, "x", "id").Select(e => (string)e.Attribute("v")), Is.EqualTo(new[] { "b" }));
    }

    [TestCase("exchange", ExchangeScrollTable.Kind.Exchange)]
    [TestCase("Exchange", ExchangeScrollTable.Kind.Exchange)]
    [TestCase("UPGRADE", ExchangeScrollTable.Kind.Upgrade)]
    [TestCase("Trading", ExchangeScrollTable.Kind.Trading)]
    [TestCase("trade", ExchangeScrollTable.Kind.None)]
    public void ExchangeScrollTypeIgnoresCaseLikeTheClients(string type, ExchangeScrollTable.Kind kind)
    {
        // Parse_14021a270 compares with CompareNoCase.
        Assert.That(ExchangeScrollTable.ParseKind(type), Is.EqualTo(kind));
        var rows = ExchangeScrollTable.Read(Root($"<exchange id='1' type='{type}'/>"), Kr);
        Assert.That(rows[1].Type, Is.EqualTo(kind));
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

    [Test]
    public void DropBoxFiltersBoxByFeatureOnlyAndGroupsAndRowsByLocale()
    {
        var root = Root(
            "<dropBox dropBoxID='7' locale='CN'><group dropGroupID='1' smartDropRate='1' isApplySmartGenderDrop='1'>" +
            "<v itemID='100' minCount='3' uiItemRank='4' enchantLevel='2' socketDataID='9' showTooltip='2' tradableCountDeduction='1' showIconOnGachaUI='0' itemID2='101'/>" +
            "<v itemID='102' locale='CN'/></group>" +
            "<group dropGroupID='2' locale='CN'><v itemID='103'/></group>" +
            "<group dropGroupID='3'><v itemID='104' locale='JP'/></group></dropBox>" +
            "<dropBox dropBoxID='8' feature='Off'><group dropGroupID='1'><v itemID='105'/></group></dropBox>" +
            "<dropBox dropBoxID='9'><group dropGroupID='1' locale='CN'><v itemID='106'/></group></dropBox>");
        var table = IndividualDropBoxTable.Read(root, Kr);
        Assert.That(table.Boxes.Keys, Is.EqualTo(new[] { 7 }), "a box's own locale is not tested; a box with no group that loads is none");
        var g = table.Boxes[7].Groups.Single();
        Assert.That((g.DropGroupId, g.SmartDropRate, g.IsApplySmartGenderDrop), Is.EqualTo((1u, 1u, true)));
        Assert.That(g.DropCount, Is.EqualTo(new[] { (1u, 1u) }));
        var r = g.Rows.Single();
        Assert.That((r.ItemId, r.ItemId2, r.MinCount, r.MaxCount, r.UiItemRank, r.EnchantLevel, r.SocketDataId, r.ShowTooltip),
            Is.EqualTo((100u, 101u, 3u, 3u, 4, 2, 9u, 2)));
        Assert.That((r.TradableCountDeduction, r.ShowIconOnGachaUI, r.Weight, r.ProperJobWeight), Is.EqualTo((true, false, 1u, 0u)));
        Assert.That(r.Attributes, Does.Not.Contain("weight"));
    }

    [Test]
    public void DropBoxReadsRollColumnsAndDropsABadCountList()
    {
        var root = Root(
            "<dropBox dropBoxID='3'><group dropGroupID='1' smartDropRate='13' dropCount='1,2' dropCountProbability='70,30' dropGroupMinLevel='50' serverDrop='1'>" +
            "<v itemID='100' weight='0' properJobWeight='70' imProperJobWeight='30' grade='1,2' gradeProbability='9' isAnnounce='1' minCount='2' maxCount='5' mapDependency='2000001,2000002'/></group>" +
            "<group dropGroupID='2' dropCount='1,2' dropCountProbability='100'><v itemID='101'/></group></dropBox>" +
            "<dropBox dropBoxID='3'><group dropGroupID='9'><v itemID='102'/></group></dropBox>");
        var table = IndividualDropBoxTable.Read(root, Kr);
        Assert.That(table.Duplicates, Is.EqualTo(new[] { 3 }));
        var g = table.Boxes[3].Groups.Single();
        Assert.That((g.DropGroupId, g.SmartDropRate, g.DropGroupMinLevel, g.ServerDrop), Is.EqualTo((1u, 13u, 50u, true)));
        Assert.That(g.DropCount, Is.EqualTo(new[] { (70u, 1u), (30u, 2u) }));
        var r = g.Rows.Single();
        Assert.That((r.Weight, r.ProperJobWeight, r.ImProperJobWeight, r.IsAnnounce, r.MinCount, r.MaxCount), Is.EqualTo((0u, 70u, 30u, true, 2u, 5u)),
            "a row of weight 0 stays in its group");
        Assert.That(r.Grade, Is.EqualTo(new uint[] { 1, 2 }));
        Assert.That(r.GradeProbability, Is.EqualTo(new uint[] { 9 }));
        Assert.That(r.MapDependency, Is.EqualTo(new uint[] { 2000001, 2000002 }));
    }
}
