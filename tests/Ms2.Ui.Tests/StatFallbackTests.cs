using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>A pack without statStringTable.xml (the GMS2 data) takes the stat definitions from the common strings.</summary>
public class StatFallbackTests
{
    static ItemOptionTables Tables()
    {
        var common = new Dictionary<string, string>
        {
            ["s_word_stat_ndd_v"] = "Defense {0}", ["s_word_stat_int_v"] = "Intelligence +{0}", ["s_word_stat_abp_v"] = "Perfect Guard +{0}",
            ["s_word_stat_wap_d_v"] = "Min Attack {0}", ["s_word_stat_wap_u_v"] = "Max Attack {0}",
        };
        var names = new Dictionary<string, string>();
        ItemOptionTables.FallbackStatTexts(common, names);
        return new ItemOptionTables(null, names, new());
    }

    [Test]
    public void StatsAreFoundByOptionName()
    {
        var t = Tables();
        Assert.That(t.FindStatByName("ndd"), Is.EqualTo(20));
        Assert.That(t.FindStatByName("INT"), Is.EqualTo(2));
        Assert.That(t.FindStatByName("rmsp"), Is.EqualTo(32));
        // the ids the GMS2 client gives them (GMS2_64 @0x1404789b0); KMS has bonus attack at 29 and 30
        Assert.That(t.FindStatByName("pen"), Is.EqualTo(31));
        Assert.That(t.FindStatByName("bap"), Is.EqualTo(33));
        Assert.That(t.FindStatByName("bap_pet"), Is.EqualTo(34));
    }

    [Test]
    public void ValueTextKeepsTheSignOfItsString()
    {
        var t = Tables();
        Assert.That(t.StatValueText(2), Is.EqualTo("Intelligence +{0}"));
        Assert.That(t.StatValueText(20), Is.EqualTo("Defense {0}"));
        Assert.That(t.IsStatRate(21), Is.True);
        Assert.That(t.IsStatRate(20), Is.False);
    }

    [Test]
    public void TheWeaponsMinAndMaxAttackUseTheirOwnKeys()
    {
        var t = Tables();
        Assert.That(t.StatValueText(27), Is.EqualTo("Min Attack {0}"));
        Assert.That(t.StatValueText(28), Is.EqualTo("Max Attack {0}"));
        Assert.That(ItemOptionTables.FallbackStatNameKey("wapmin"), Is.EqualTo("s_word_stat_wap"));
        Assert.That(ItemOptionTables.FallbackStatNameKey("wapmax"), Is.EqualTo("s_word_stat_wap"));
        Assert.That(ItemOptionTables.FallbackStatNameKey("str"), Is.EqualTo("s_word_stat_str"));
    }
}

[DataFixture]
public class StatFallbackDataTests
{
    [Test]
    [GameData]
    public void WeaponMinAndMaxStatNamesAreNonEmptyOnBothDataSets()
    {
        // GMS2_64 @0x1404789b0 maps both wapmin (0x1b @0x140479f35) and wapmax (0x1c @0x140479ffd) to common string 0x4bd (s_word_stat_wap).
        var packs = TestData.Packs(DataSets.Dir());
        var tables = new GameTables(packs, "en");
        Assert.That(tables.StatName(0x1b), Is.Not.Empty, "wapmin stat name");
        Assert.That(tables.StatName(0x1c), Is.Not.Empty, "wapmax stat name");
        if (Ms2.Formats.Pack.TablePath.Resolve(packs, "statstringtable.xml") == null)
        {
            string expected = tables.Common("s_word_stat_wap");
            Assert.That(expected, Is.Not.Empty);
            Assert.That(tables.StatName(0x1b), Is.EqualTo(expected));
            Assert.That(tables.StatName(0x1c), Is.EqualTo(expected));
        }
    }
}
