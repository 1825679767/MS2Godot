using Ms2.Formats.Pack;
using Ms2.Formats.Tables;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The roll range of a GMS2 item's static group. The expected numbers of the formula are the global data's own precompiled chunk run on the same
/// inputs (Lua 5.1, g_locale NA).</summary>
[DataFixture]
public class Gms2StaticFormulaTests
{
    static (long, long) Range(int stat, int slot, int job, int level, int random, int rank, int itemLevel) =>
        Gms2StaticFormula.Range(stat, new ItemOptionFormula.Item(level, slot, job, 1, false), random, rank, itemLevel);

    [TestCase(0x1c, 54, 80, 56, 0, 4, 50, 388, 497, TestName = "a scepter")]
    [TestCase(0x1c, 30, 10, 70, 0, 5, 70, 1192, 1529, TestName = "a sword")]
    [TestCase(0x1c, 30, 10, 70, 91, 5, 70, 1392, 1392, TestName = "a sword with one number")]
    [TestCase(0x1c, 33, 60, 45, 0, 3, 45, 63, 81, TestName = "a dagger below level 50")]
    [TestCase(0x14, 13, 10, 56, 0, 4, 50, 49, 60, TestName = "a hat")]
    [TestCase(0x14, 14, 0, 92, 0, 6, 90, 5940, 6015, TestName = "a level 90 top")]
    [TestCase(0x14, 12, 0, 56, 0, 4, 56, 57, 69, TestName = "the defence of an earring")]
    [TestCase(4, 22, 0, 56, 0, 4, 50, 85, 105, TestName = "the health of an overall")]
    [TestCase(0x1a, 12, 0, 56, 0, 4, 56, 15, 20, TestName = "the resistance of an earring")]
    [TestCase(0x18, 53, 0, 56, 0, 4, 56, 7, 10, TestName = "the magic attack of a weapon")]
    public void ARangeIsTheChunks(int stat, int slot, int job, int level, int random, int rank, int itemLevel, long min, long max) =>
        Assert.That(Range(stat, slot, job, level, random, rank, itemLevel), Is.EqualTo((min, max)));

    /// <summary>554400 inputs a stat, each range in a rolling sum that the chunk gives as well.</summary>
    [TestCase(0x1c, 943188935L)]
    [TestCase(0x14, 1073215457L)]
    [TestCase(4, 1049281358L)]
    [TestCase(0x19, 1775991664L)]
    [TestCase(0x1a, 1845209045L)]
    [TestCase(0x18, 1110056767L)]
    public void EveryInputGivesTheChunksRange(int stat, long sum)
    {
        long h = 0;
        foreach (int slot in new[] { 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 30, 31, 32, 33, 34, 40, 41, 50, 51, 52, 53, 54, 55, 56 })
            foreach (int job in new[] { 0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 })
                foreach (int level in new[] { 1, 10, 30, 45, 49, 50, 56, 61, 70, 80, 92 })
                    foreach (int random in new[] { 0, 50, 91, 100 })
                        for (int rank = 1; rank <= 6; rank++)
                            foreach (int itemLevel in new[] { 40, 50, 60, 70, 80, 90, 99 })
                            {
                                var (min, max) = Range(stat, slot, job, level, random, rank, itemLevel);
                                h = (h * 31 + min * 7 + max) % 2147483647;
                            }
        Assert.That(h, Is.EqualTo(sum));
    }

    /// <summary>13200028 (staticMakeType 0) takes its row of itemoption/option/static/: 104 with a spread of 38 and 424 hidden; 13200046 (2) the formula, with
    /// its globalOptionLevelFactor 56 in place of 54. A stat neither names has no range.</summary>
    [Test, GameData("gms2")]
    public void AnItemsStaticRangeComesFromItsMakeType()
    {
        using var packs = new PackSet(DataSets.Dir());
        var items = new ItemDataTable(packs);
        var o = new ItemOptionTables(packs, new(), new());
        var row = items.Get(13200028);
        Assert.That(o.Gms2StaticRange(row, 5, 0x1c), Is.EqualTo((528f, 566f)));
        Assert.That((o.Gms2StaticHigh(row, 5, 0x1c, 565), o.Gms2StaticHigh(row, 5, 0x1c, 566)), Is.EqualTo((false, true)));
        Assert.That(o.Gms2StaticRange(row, 5, 0x14), Is.EqualTo((0f, 0f)));
        var formula = items.Get(13200046);
        Assert.That((formula.StaticMakeType, formula.OptionLevelFactor), Is.EqualTo((2, 56)));
        Assert.That(o.Gms2StaticRange(formula, 5, 0x1c), Is.EqualTo((462f, 593f)));
        Assert.That((o.Gms2StaticHigh(formula, 5, 0x1c, 592), o.Gms2StaticHigh(formula, 5, 0x1c, 593)), Is.EqualTo((false, true)));
    }

    /// <summary>The KMS item files have no static group (<see cref="AnItemsStaticRangeComesFromItsMakeType"/> is the GMS2 one).</summary>
    [Test, GameData("kms")]
    public void AKmsItemHasNoStaticRange()
    {
        using var packs = new PackSet(DataSets.Dir());
        var d = new ItemDataTable(packs).Get(13200028);
        Assert.That((d.StaticId, d.StaticMakeType, d.OptionRandom), Is.EqualTo((0, 0, 0)));
        Assert.That(new ItemOptionTables(packs, new(), new()).Gms2StaticRange(d, 5, 0x1c), Is.EqualTo((0f, 0f)));
    }
}
