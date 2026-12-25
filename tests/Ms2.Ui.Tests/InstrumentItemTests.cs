using Ms2.Formats.Pack;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The instrument id an OpenInstrument item opens (StatePlayInstrumentData::GetInstrumentId @0x140dde200,
/// stateplayinstrumentdata.cpp:200-205: the item's property param1), on the restored data and the GMS2 data.</summary>
[DataFixture]
public class InstrumentItemTests
{
    static IEnumerable<ItemData> OpenInstrumentItems(PackSet packs, GameTables tables)
    {
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
            if (tables.Items.Get(id) is { HasFunction: true } d && d.FunctionName == "OpenInstrument") yield return d;
    }

    [Test, GameData]
    public void Every_open_instrument_item_names_an_instrument_row_the_function_param1_does_not()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var t = tables.Instruments;
        int n = 0;
        foreach (var d in OpenInstrumentItems(packs, tables))
        {
            n++;
            if (DataSets.Name == "cms2" && ItemPreviewCameraTests.WithoutInstrumentRowInCms2.Contains(d.Id)) { Assert.That(t.FindInstrument(d.InstrumentId), Is.Null, $"item {d.Id} has a row now"); continue; }
            Assert.That(t.FindInstrument(d.InstrumentId), Is.Not.Null, $"item {d.Id}: instrument {d.InstrumentId}");
            Assert.That(t.FindInstrument(d.FunctionParam1), Is.Null, $"item {d.Id}: the function's param1 is no instrument");
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: OpenInstrument items {n}");
        Assert.That(n, Is.GreaterThan(0));
    }

    /// <summary>The GMS2 files carry no property param1; the function parameter stands in. On every item both sets have it names an
    /// instrument of the same category as KMS's param1; 89 of 94 are the same id, and 5 (34000058-62) name the GMS2 table's own
    /// rows 86-90 (the same categories as KMS's 53-57, with a relay count of 3).</summary>
    [Test, GameData]
    public void The_gms2_function_parameter_names_the_kms_param1_category()
    {
        if (DataSets.Name != "gms2") Assert.Ignore("compares the two sets once, from the GMS2 build");
        if (DataSets.KmsSlotHoldsGms2Data) Assert.Ignore("compares the GMS2 items with the KMS items, and MS2_DATA holds the GMS2 data");
        var kms = TestData.Packs(DataSets.DirOf("MS2_DATA"));
        var gms = TestData.Packs(DataSets.DirOf("MS2_GMS2_DATA"));
        var kt = GameTables.Shared(kms, "en");
        var gt = GameTables.Shared(gms, "en");
        int shared = 0, sameId = 0;
        foreach (var g in OpenInstrumentItems(gms, gt))
        {
            Assert.That(g.Param1, Is.Zero, $"item {g.Id}");
            if (kt.Items.Get(g.Id) is not { } k) continue;
            shared++;
            if (g.InstrumentId == k.Param1) sameId++;
            Assert.That(gt.Instruments.FindInstrument(g.InstrumentId)?.Category, Is.EqualTo(kt.Instruments.FindInstrument(k.Param1)?.Category), $"item {g.Id}");
        }
        TestContext.Out.WriteLine($"shared OpenInstrument items {shared}, same id {sameId}");
        Assert.That(shared, Is.GreaterThan(0));
    }

    [Test]
    public void The_instrument_id_is_the_property_param1()
    {
        var d = new ItemData { Id = 34000002, Param1 = 2, FunctionName = "OpenInstrument" };
        Assert.That(d.InstrumentId, Is.EqualTo(2));
        Assert.That(new ItemData { Param1 = 0, FunctionName = "OpenInstrument" }.InstrumentId, Is.Zero);
    }
}
