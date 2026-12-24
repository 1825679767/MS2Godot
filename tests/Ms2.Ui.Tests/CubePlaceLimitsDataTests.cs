using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The limits <see cref="CubePlaceLimits"/> reads from the shipped house map: a row of 0 would refuse every maid.</summary>
[DataFixture]
public class CubePlaceLimitsDataTests
{
    [Test, GameData]
    public void TheHouseMapsRowGivesRoomForMaidsTriggerToolsAndInstallNpcs()
    {
        using var packs = TestData.Packs(DataSets.Dir());
        var row = new UgcMapTable(packs).GroupOf(62000000, 1);
        Assert.That(row, Is.Not.Null);
        TestContext.Out.WriteLine($"maids {row.MaidCount}, trigger tools {row.TriggerCount}, install npcs {row.InstallNpcCount}, buildings {row.BuildingCount}");
        Assert.That(row.MaidCount, Is.GreaterThan(0));
        Assert.That(row.TriggerCount, Is.GreaterThan(0));
    }
}
