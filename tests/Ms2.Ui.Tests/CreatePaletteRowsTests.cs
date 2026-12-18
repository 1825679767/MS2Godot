using Ms2Godot.Look;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The colours the character creation picks from (ColorPalettes, read by CreateLook): every row of the palette, as the client's
/// buildColors lists them (uicameraeditdialog.cpp:2001-2020), and the colour a row gives carries the row's colorSN (the client's
/// SetFromColor, itemextradata.cpp:120, writes ItemColorEx.m_nColor), which for the GMS2 hair palette 100000000 is not the row.
/// Before, GMS2's palette (table/na/colorpalette_achieve.xml, not read) had no rows at all.
/// </summary>
[DataFixture]
public class CreatePaletteRowsTests
{
    [Test, GameData("gms2")]
    public void Gms2TheHairPaletteHasItsRowsAndSendsTheirSerialNumbers()
    {
        var p = new ColorPalettes(TestData.Packs(DataSets.Dir()));
        Assert.That(p.Rows(100000000).Count, Is.EqualTo(220));
        Assert.That(p.Equip(100000000, 39)?.Index, Is.EqualTo(39));
        Assert.That(p.Equip(100000000, 40)?.Index, Is.EqualTo(110), "row 40 is colorSN 110");
        Assert.That(p.Equip(100000000, 219)?.Index, Is.EqualTo(219));
    }

    [Test, GameData("gms2")]
    public void Gms2TheSkinPaletteIsUnchanged()
    {
        var p = new ColorPalettes(TestData.Packs(DataSets.Dir()));
        Assert.That(p.Rows(1).Count, Is.EqualTo(20));
        Assert.That(p.Rows(10000).Count, Is.EqualTo(2));
        Assert.That(p.Skin(0), Is.Not.Null);
        Assert.That(p.Equip(1, 7)?.Index, Is.EqualTo(7));
    }

    [Test, GameData("kms")]
    public void KmsRowsKeepTheirIndex()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS palette file has no rows for palette 100000000, GMS2's has");
        var p = new ColorPalettes(TestData.Packs(DataSets.Dir()));
        Assert.That(p.Rows(100000000), Is.Empty);
        for (int i = 0; i < p.Rows(1).Count; i++) Assert.That(p.Equip(1, i)?.Index, Is.EqualTo(i));
    }
}
