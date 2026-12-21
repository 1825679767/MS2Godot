using System.Text;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The house layout reader's item check (<see cref="HouseBlueprint.IsHousingItem"/>) on real item tables: every
/// item with an install model passes, equipment does not, and a file naming both keeps only the housing item.</summary>
[DataFixture]
public class HouseBlueprintDataTests
{
    // a Twinkling Starlight Pink Bean Speaker, a Sparkling Disco Ball, a Garden Party Acorn Fence (placeable cubes)
    const int Speaker = 50400320, DiscoBall = 50400090, Fence = 50200996;

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void HousingItemsPassAndEquipmentDoesNot(string variable)
    {
        var packs = TestData.Packs(RcGap.Data(variable));
        var tables = GameTables.Shared(packs, "en");
        bool housing(int id) => HouseBlueprint.IsHousingItem(tables.Items.Get(id));

        Assert.That(housing(Speaker) && housing(DiscoBall) && housing(Fence), Is.True, "the named cube items are housing items");

        int cubes = 0, equipment = 0, equipmentHousing = 0;
        for (int id = 50000000; id < 60000000; id++)
            if (housing(id)) cubes++;
        for (int id = 11000000; id < 16000000; id++)
        {
            if (tables.Items.Get(id) == null) continue;
            equipment++;
            if (housing(id)) equipmentHousing++;
        }
        TestContext.Out.WriteLine($"{variable}: {cubes} housing items, {equipment} equipment items");
        Assert.That(cubes, Is.GreaterThan(1000));
        Assert.That(equipment, Is.GreaterThan(1000));
        Assert.That(equipmentHousing, Is.Zero, "no equipment item counts as a housing item");
        Assert.That(housing(0) || housing(-1) || housing(int.MaxValue), Is.False, "unknown ids are refused");

        int sword = Enumerable.Range(11000000, 5000000).First(id => tables.Items.Get(id) != null);
        var json = "{ \"format\": \"ms2godot-house-blueprint\", \"version\": 1, \"area\": 4, \"height\": 4, \"cubes\": [\n" +
                   $"  {{ \"item\": {Fence}, \"x\": 0, \"y\": 0, \"z\": 0, \"rot\": 0 }},\n" +
                   $"  {{ \"item\": {sword}, \"x\": 1, \"y\": 0, \"z\": 0, \"rot\": 0 }}\n] }}";
        var r = HouseBlueprint.Read(Encoding.UTF8.GetBytes(json), housing);
        Assert.That(r.Error, Is.Null);
        Assert.That(r.Blueprint.Cubes.Select(c => c.ItemId), Is.EqualTo(new[] { Fence }));
        Assert.That(r.Rejected.Select(x => x.Index), Is.EqualTo(new[] { 1 }));
    }
}
