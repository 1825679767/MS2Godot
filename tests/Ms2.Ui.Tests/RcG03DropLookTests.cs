using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The KMS drop row of 90000001 at 20 is style 12 (meso). The GMS2 drop rows, named by the item's dropDisplay, are
/// ItemDropTableGms2Tests'.
/// </summary>
[DataFixture]
public class RcG03DropLookTests
{
    // GMS2: ItemDropTableGms2Tests.AnOrdinaryItemTakesTheItemBoxRowAndTheGradeNif
    [Test]
    [GameData("kms")]
    public void TheKmsMesoStillTakesItsDropRow()
    {
        using var packs = new PackSet(RcGap.KmsData());
        var look = new ItemDropTable(packs).Look(0x55d4a81, 20, 3, false);
        Assert.That(look, Is.Not.Null, "kms table/itemdata.xml dropItemAsset 90000001 min 20");
        Assert.That(look.Style.TypeId, Is.EqualTo(12));
        Assert.That(look.IsMeso, Is.True);
    }
}
