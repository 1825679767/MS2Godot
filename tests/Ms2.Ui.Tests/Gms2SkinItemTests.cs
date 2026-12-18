using Ms2.Formats.Pack;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>A face decoration is an outfit (put on layer 1 or 2, invenslot.cpp:601) on both data sets: the KMS data marks it
/// skinType="10", the GMS2 data skin="1". Before, a GMS2 outfit went out as layer 0 and the server refused it.</summary>
[DataFixture]
public class Gms2SkinItemTests
{
    static ItemData FaceDecoration() => new ItemDataTable(new PackSet(DataSets.Dir())).Get(10400000);

    [Test, GameData("kms")]
    public void TheKmsFaceDecorationIsAnOutfit()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS face decoration row has a skin type, GMS2's names it by its skin attribute");
        var d = FaceDecoration();
        Assert.That(d.SkinType, Is.Not.Zero);
        Assert.That(d.HasSkinType, Is.True);
    }

    [Test, GameData("gms2")]
    public void TheGms2FaceDecorationIsAnOutfitByItsSkinAttribute()
    {
        var d = FaceDecoration();
        Assert.That(d.Skin, Is.EqualTo(1));
        Assert.That(d.HasSkinType, Is.True);
    }

    [Test]
    public void AnItemWithNeitherIsNotAnOutfit()
    {
        Assert.That(new ItemData { Id = 11300000, Type = 1 }.HasSkinType, Is.False);
        Assert.That(new ItemData { Id = 10400000, Type = 1, Skin = 1 }.HasSkinType, Is.True);
    }
}
