using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The Design Lab's map (62900000): the data gives it an empty fielddata row (closed feature) and a marker name, so the
/// field table carries one own named row and the map name table one own English name. Neither replaces a usable row of the data.</summary>
[DataFixture]
public class DesignLabFieldTests
{
    [Test, GameData]
    public void TheFieldTableResolvesTheMapWithItsXBlock()
    {
        using var packs = new PackSet(DataSets.Dir());
        var f = FieldData.FindById(packs, DesignLabField.MapId);
        Assert.That(f, Is.Not.Null, "an own row where the data's row is dropped");
        Assert.That(f.Id, Is.EqualTo(62900000));
        Assert.That(f.XBlock, Is.EqualTo("62900000_UGD"));
        Assert.That(FieldData.XBlockOf(packs, DesignLabField.MapId), Is.EqualTo("62900000_UGD"));
        Assert.That(FieldData.FindByXBlock(packs, "62900000_ugd"), Is.Not.Null, "the xblock name matches in any case");
    }

    [Test, GameData]
    public void TheRowCarriesTheMapsEnvironment()
    {
        using var packs = new PackSet(DataSets.Dir());
        var f = FieldData.FindById(packs, DesignLabField.MapId);
        Assert.That(f.MapType, Is.EqualTo(3));
        Assert.That(f.ContinentCode, Is.EqualTo(102));
        Assert.That(f.MinimapInvisible, Is.True);
        Assert.That(f.Capacity, Is.EqualTo(100));
        Assert.That(f.IsIndoor, Is.True);
        Assert.That(f.Camera.Distance, Is.EqualTo(1100f));
    }

    [Test, GameData]
    public void OtherFieldsAreUnchanged()
    {
        using var packs = new PackSet(DataSets.Dir());
        Assert.That(FieldData.FindById(packs, 1), Is.Not.Null);
        Assert.That(FieldData.FindById(packs, 62900001), Is.Null);
    }

    [Test, GameData]
    public void TheMapNameIsOursNotTheMarker()
    {
        using var packs = new PackSet(DataSets.Dir());
        foreach (var lang in new[] { "en", "kr" })
        {
            var name = new GameStrings(packs, lang).Shared("mapname")["62900000"];
            Assert.That(name, Is.Not.Empty);
            Assert.That(name, Does.Not.StartWith("[F]"));
        }
    }

    [TestCase(null), TestCase(""), TestCase("[F]UserGeneratedDungeon_01")]
    public void AMissingEmptyOrMarkerNameGetsOurs(string had)
    {
        var rows = new Dictionary<string, string> { ["00000001"] = "Tria" };
        if (had != null) rows["62900000"] = had;
        var got = DesignLabField.WithMapName(rows);
        Assert.That(got["62900000"], Is.EqualTo("Design Lab"));
        Assert.That(got["00000001"], Is.EqualTo("Tria"));
    }

    [Test]
    public void ARealNameStays()
    {
        var rows = new Dictionary<string, string> { ["62900000"] = "Real Name" };
        Assert.That(DesignLabField.WithMapName(rows)["62900000"], Is.EqualTo("Real Name"));
    }
}
