using System.Xml.Linq;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CItemDataTable::LoadColorPalette (itemdatatable.cpp:1134), AddColor (:303), GetPaletteColors (:820).</summary>
[DataFixture]
public class ColorPaletteTableTests
{
    const string Xml = @"<ms2>
  <colorPalette id='5'>
    <color colorSN='3' ch0='0x11' ch0_eye='0xaa' ch2_eye='0xbb'/>
    <color ch0='0x22'/>
    <color colorSN='3' ch0='0x33'/>
    <color colorSN='1' ch0='ff00zz' ch1='zz' ch2='0xFFFFFFFFF'/>
  </colorPalette>
</ms2>";

    static ColorPaletteTable Table() => ColorPaletteTable.Parse(XDocument.Parse(Xml).Root);

    [Test]
    public void RowsAreTheFileOrderWithARepeatedSerialNumberKept()
    {
        var rows = Table().Rows(5);
        Assert.That(rows.Select(r => r.Ch0), Is.EqualTo(new uint[] { 0x11, 0x22, 0x33, 0xff00 }));
        Assert.That(Table().Rows(6), Is.Empty);
    }

    [Test]
    public void BySNKeepsTheLaterRowOfARepeatedSerialNumber()
        => Assert.That(Table().BySN(5, 3).Ch0, Is.EqualTo(0x33u));

    [Test]
    public void ARowWithoutColorSNIsMinusOne()
    {
        Assert.That(Table().Rows(5)[1].ColorSN, Is.EqualTo(-1));
        Assert.That(Table().BySN(5, -1).Ch0, Is.EqualTo(0x22u));
    }

    [Test]
    public void EyeColoursAreRead()
    {
        var c = Table().BySN(5, 1);
        Assert.That((Table().Rows(5)[0].Eye0, Table().Rows(5)[0].Eye2), Is.EqualTo((0xaau, 0xbbu)));
        Assert.That(c.Eye0, Is.EqualTo(0u));
    }

    [Test]
    public void HexReadsTheLeadingDigitsAsStrtoulDoes()
    {
        var r = Table().BySN(5, 1);
        Assert.That(r.Ch0, Is.EqualTo(0xff00u), "ff00zz");
        Assert.That(r.Ch1, Is.EqualTo(0u), "no digits");
        Assert.That(r.Ch2, Is.EqualTo(uint.MaxValue), "too many digits clamp");
    }

    [Test]
    public void ALaterFileReplacesARepeatedPaletteAndKeepsTheOthers()
    {
        var later = XDocument.Parse("<ms2><colorPalette id='5'><color ch0='0x99'/></colorPalette><colorPalette id='7'><color ch0='0x77'/></colorPalette></ms2>").Root;
        var t = ColorPaletteTable.Parse(XDocument.Parse(Xml).Root, later);
        Assert.That(t.Rows(5).Select(r => r.Ch0), Is.EqualTo(new uint[] { 0x99 }));
        Assert.That(t.Rows(7).Count, Is.EqualTo(1));
        Assert.That(ColorPaletteTable.Parse(later, XDocument.Parse(Xml).Root).Rows(7).Count, Is.EqualTo(1), "a palette only the earlier file has stays");
    }

    // The real tables: GMS2 holds the skin palettes (1, 10000) in table/colorpalette.xml only and the hair palettes the
    // trophy colours extend (100000000) in table/na/colorpalette_achieve.xml; the client reads both (one table).
    [Test, GameData("gms2")]
    public void Gms2ReadsBothFilesOverOneAnother()
    {
        var t = new ColorPaletteTable(TestData.Packs(DataSets.Dir()));
        Assert.That(t.Rows(1).Count, Is.EqualTo(20), "the skin palette of the gender's base item (colorpalette.xml only)");
        Assert.That(t.Rows(10000).Count, Is.EqualTo(2));
        Assert.That(t.Rows(100000000).Count, Is.EqualTo(220), "colorpalette_achieve.xml");
        Assert.That(t.Rows(100000000).All(c => c.AchieveId != 0), Is.True, "every hair colour of it names a trophy");
        Assert.That(t.Rows(2).Count, Is.EqualTo(20));
    }

    [Test, GameData("kms")]
    public void KmsKeepsItsOnePalettesFile()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS palette file has no rows for palette 100000000, GMS2's has");
        var t = new ColorPaletteTable(TestData.Packs(DataSets.Dir()));
        Assert.That(t.Rows(1).Count, Is.EqualTo(20));
        Assert.That(t.Rows(10000).Count, Is.EqualTo(2));
        Assert.That(t.Rows(100000000), Is.Empty);
    }
}
