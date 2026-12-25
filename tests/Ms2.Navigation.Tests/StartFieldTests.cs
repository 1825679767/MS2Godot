using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Navigation.Tests;

/// <summary>The start field (map 2000001) by its name in the field table: the xblock Field.StartField names, except in the Chinese
/// files, whose map 2000001 has an xblock of its own (Field.StartFieldOf takes the map id's there).</summary>
[DataFixture]
public class StartFieldTests
{
    [Test]
    [GameData]
    public void TheMapIdsXBlockIsFoundByItsName()
    {
        var packs = new PackSet(DataSets.Dir());
        var live = FieldData.XBlockOf(packs, 2000001);
        Assert.That(live, Is.Not.Null);
        bool named = FieldData.EntryByXBlock(packs, "02000001_tw_tria") != null;
        Assert.That(named, Is.EqualTo(DataSets.Name != "cms2"), "only the Chinese files have a Tria map under another name");
        Assert.That(FieldData.FindByXBlock(packs, live)?.Id, Is.EqualTo(2000001));
        if (named) Assert.That(FieldData.FindByXBlock(packs, "02000001_tw_tria").XBlock, Is.EqualTo(live));
    }
}
