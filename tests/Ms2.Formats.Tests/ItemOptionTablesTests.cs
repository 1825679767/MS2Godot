using System.Xml.Linq;
using Ms2.Formats.Tables;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The item option readers of Ms2.Formats.Tables: itemoptionconstant.xml (ItemOptionConstant and
/// FindConstantOption), itemoptionrandom.xml (LoadItemOptionRandom, GetPickCount, RollOptions) and itemoptionvariation.xml
/// (ItemOptionVariationData, RollVariation).</summary>
public class ItemOptionTablesTests
{
    static readonly RowPick Kr = new("KR", f => f == "A", f => f == "A" ? 1 : 0);

    static XElement Root(string rows) => RowPick.Ms2Root("<ms2>" + rows + "</ms2>");

    /// <summary>A random source that returns <paramref name="values"/> in turn.</summary>
    static Func<uint> Seq(params uint[] values)
    {
        int i = 0;
        return () => values[i++ % values.Length];
    }

    [Test]
    public void ConstantKeepsEnabledRanksAndDropsZeroPlainValues()
    {
        var root = Root(
            "<option code='0'><rank><v name='str' value='5'/></rank></option>" +
            "<option code='7'><rank><v name='wapmin' value='100'/><v name='cap' value='0'/><v value='3'/></rank>" +
            "<rank grade='4' feature='Off'><v name='str' value='9'/></rank>" +
            "<rank grade='5' feature='A'><v name='wapmin' value='200'/></rank></option>" +
            "<option code='8' feature='Off'><rank><v name='str' value='1'/></rank></option>" +
            "<option code='9'><rank grade='3' createType='3'><v name='wapmin' value='0' luaIndex='4'/><v name='sgi' value='0'/></rank></option>");
        var t = ItemOptionConstantTable.Read(root, Kr);
        Assert.That(t.Keys, Is.EquivalentTo(new[] { 7, 9 }));
        Assert.That(t[7].Count, Is.EqualTo(2));
        Assert.That(t[7][0].Values.Select(v => v.Name), Is.EqualTo(new[] { "wapmin" }), "0 and unnamed values dropped");
        var formula = t[9][0];
        Assert.That(formula.Formula, Is.True);
        Assert.That(formula.Values.Select(v => (v.Name, v.LuaIndex)), Is.EqualTo(new[] { ("wapmin", 4u), ("sgi", 0u) }),
            "a createType 3 rank keeps its 0 rows for the caller");
    }

    [Test]
    public void FindTakesTheLastRankNotAboveTheRarity()
    {
        var root = Root("<option code='7'><rank><v name='a' value='1'/></rank><rank grade='3'><v name='b' value='1'/></rank>" +
            "<rank grade='5'><v name='c' value='1'/></rank></option>");
        var ranks = ItemOptionConstantTable.Read(root, Kr)[7];
        string At(int rarity) => ItemOptionConstantTable.Find(ranks, rarity)?.Values[0].Name;
        Assert.That(At(1), Is.EqualTo("a"));
        Assert.That(At(3), Is.EqualTo("b"));
        Assert.That(At(4), Is.EqualTo("b"));
        Assert.That(At(6), Is.EqualTo("c"));
        Assert.That(ItemOptionConstantTable.Find(null, 3), Is.Null);
        var graded = ItemOptionConstantTable.Read(Root("<option code='1'><rank grade='4'><v name='a' value='1'/></rank></option>"), Kr)[1];
        Assert.That(ItemOptionConstantTable.Find(graded, 3), Is.Null);
    }

    [Test]
    public void RandomKeepsTheFirstEnabledRowOfACode()
    {
        var root = Root(
            "<option code='5' feature='Off' pickCount='9'/>" +
            "<option code='5' pickCount='2' isRarePickOne='1' statGroup='2'><v name='str' statID='11'/><v name='dex' statID='12' weight='4'/>" +
            "<v statID='13'/><v name='luk' statID='14' feature='Off'/></option>" +
            "<option code='5' pickCount='3'/><option code='0' pickCount='1'/>");
        var t = ItemOptionRandomTable.Read(root, Kr);
        Assert.That(t.Keys, Is.EqualTo(new[] { 5 }));
        var r = t[5];
        Assert.That((r.PickCount, r.RarePickOne, r.StatGroup), Is.EqualTo((2, true, 2)));
        Assert.That(r.Values.Select(v => (v.Name, v.StatId, v.Weight)), Is.EqualTo(new[] { ("str", 11, 1), ("dex", 12, 4) }));
    }

    [Test]
    public void PickCountAndCodeFollowTheItem()
    {
        var rare = new ItemOptionRandomTable.Row { PickCount = 3, RarePickOne = true };
        Assert.That(new[] { 1, 2, 3, 6 }.Select(r => ItemOptionRandomTable.PickCount(rare, r)), Is.EqualTo(new[] { 0, 1, 3, 3 }));
        Assert.That(ItemOptionRandomTable.PickCount(new ItemOptionRandomTable.Row { PickCount = 3 }, 1), Is.EqualTo(3));
        Assert.That(ItemOptionRandomTable.Code(1234, false, 0, 5), Is.EqualTo(1234));
        Assert.That(ItemOptionRandomTable.Code(0, false, 99, 5), Is.EqualTo(0), "no randomID: no random option");
        Assert.That(ItemOptionRandomTable.Code(1234, true, 0, 5), Is.EqualTo(0), "a pet without a constantID");
        Assert.That(new[] { 1, 2, 3, 4, 5, 6 }.Select(r => ItemOptionRandomTable.Code(0, true, 1, r)),
            Is.EqualTo(new[] { 0, 0x3a2c941, 0x3a2c942, 0x3a2c943, 0x3a2c944, 0x3a2c944 }));
    }

    [Test]
    public void VariationRollsByCumulativeWeightAndSkipsZeroWeights()
    {
        var t = ItemOptionVariationTable.Read(Root(
            "<option id='11'><v stat='10' weight='1'/><v stat='20' weight='0'/><v stat='30' weight='3'/></option>" +
            "<option id='11'><v stat='99'/></option><option id='12'/>"));
        var r = t[11];
        Assert.That(r.TotalWeight, Is.EqualTo(4u), "the later row of an id is not read");
        Assert.That(ItemOptionVariationTable.Roll(r, Seq(0)), Is.EqualTo(10));
        Assert.That(ItemOptionVariationTable.Roll(r, Seq(1)), Is.EqualTo(30));
        Assert.That(ItemOptionVariationTable.Roll(r, Seq(7)), Is.EqualTo(30));
        Assert.That(ItemOptionVariationTable.Roll(t[12], Seq(0)), Is.EqualTo(0));
    }

    [Test]
    public void RollDrawsWithoutReplacementAndKeepsOneExclusiveName()
    {
        var variations = ItemOptionVariationTable.Read(Root(
            "<option id='1'><v stat='5'/></option><option id='2'><v stat='7'/></option><option id='3'><v stat='9'/></option>" +
            "<option id='4'><v stat='0'/></option>"));
        var plain = ItemOptionRandomTable.Read(Root(
            "<option code='1' pickCount='2'><v name='hp' statID='1'/><v name='ndd' statID='2'/><v name='wapmax' statID='3'/></option>"), Kr)[1];
        // Main picker hp/ndd/wapmax (1 each): roll 2 -> ndd, then of hp/wapmax roll 2 -> wapmax.
        Assert.That(ItemOptionRandomTable.Roll(plain, 3, variations, null, Seq(1, 1, 0, 0)),
            Is.EqualTo(new[] { ("ndd", 7), ("wapmax", 9) }));
        // An unknown name is never drawn; fewer entries than the count rolls nothing.
        Assert.That(ItemOptionRandomTable.Roll(plain, 3, variations, n => n == "hp", Seq(0)), Is.Empty);

        var armor = ItemOptionRandomTable.Read(Root(
            "<option code='2' pickCount='2' statGroup='2'><v name='str' statID='1'/><v name='dex' statID='2'/><v name='hp' statID='3'/></option>"), Kr)[2];
        // The armor picker gives one of str/dex (weight 2 in the main picker): never both.
        for (uint s = 0; s < 8; s++)
        {
            var got = ItemOptionRandomTable.Roll(armor, 3, variations, null, Seq(s, s + 1, s + 2, s + 3, s + 4));
            Assert.That(got.Count(p => p.Name is "str" or "dex"), Is.LessThanOrEqualTo(1), $"seed {s}");
            Assert.That(got.Count, Is.EqualTo(2));
        }

        var zero = ItemOptionRandomTable.Read(Root(
            "<option code='3' pickCount='2'><v name='hp' statID='4'/><v name='ndd' statID='1'/></option>"), Kr)[3];
        Assert.That(ItemOptionRandomTable.Roll(zero, 3, variations, null, Seq(0, 0, 0)), Is.EqualTo(new[] { ("ndd", 5) }),
            "a variation roll of 0 does not count");
    }

    [Test]
    public void FormulaAddsAPositiveComputedValueToTheBase()
    {
        var item = new ItemOptionFormula.Item(LevelFactor: 50, EquipSubtype: 0, Job: 0, OptionLevel: 1, ManyJobs: false);
        // Accuracy (stat 0x15): round(1.6 * level + 75.4).
        Assert.That(ItemOptionFormula.Compute(item, 0x15, 1, 5), Is.EqualTo(155));
        Assert.That(ItemOptionFormula.ResolveValue(item, 0x15, 1, 10, 5), Is.EqualTo(165));
        Assert.That(ItemOptionFormula.Compute(item, 0x15, 0, 5), Is.EqualTo(0), "luaIndex 0 has no formula");
        Assert.That(ItemOptionFormula.ResolveValue(item, 0x15, 0, 10, 5), Is.EqualTo(10));
    }

    [Test]
    public void OptionNamesFindTheLowestIdWithoutCase()
    {
        var names = OptionNameTable.Read(Root("<key id='0' option='str'/><key id='2' option='Dex'/><key id='3' option='dex'/>" +
            "<key id='1' option='a'/><key id='1' option='hp'/><key id='35' option='far'/><key id='-1' option='neg'/>"), OptionNameTable.StatCount);
        Assert.That(names.Length, Is.EqualTo(0x23));
        Assert.That(OptionNameTable.Find(names, "STR"), Is.EqualTo(0));
        Assert.That(OptionNameTable.Find(names, "dex"), Is.EqualTo(2));
        Assert.That(OptionNameTable.Find(names, "hp"), Is.EqualTo(1), "a later key of an id replaces the earlier one");
        Assert.That(OptionNameTable.Find(names, "a"), Is.EqualTo(-1));
        Assert.That(OptionNameTable.Find(names, "far"), Is.EqualTo(-1), "an id past the table is not read");
        Assert.That(OptionNameTable.Find(names, "neg"), Is.EqualTo(-1));
        Assert.That(OptionNameTable.Read(null, 3), Is.EqualTo(new string[3]));
    }
}
