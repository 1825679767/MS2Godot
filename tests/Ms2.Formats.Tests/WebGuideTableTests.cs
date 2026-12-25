using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>WebGuideTable (webguide.cpp; DataTable::Load @0x141b82a10): the dialog name keys, the page is the webUrl.</summary>
[DataFixture]
public class WebGuideTableTests
{
    [Test]
    public void ARowIsKeyedByItsDialogNameAndALaterRowReplacesAnEarlierOne()
    {
        var t = new WebGuideTable(XDocument.Parse(
            "<ms2><v dialogName=\"A\" webUrl=\"u1\"/><v dialogName=\"B\" webUrl=\"u2\"/><v dialogName=\"A\" webUrl=\"u3\"/><x dialogName=\"C\" webUrl=\"u4\"/></ms2>"));
        Assert.That(t.Count, Is.EqualTo(2));
        Assert.That(t.Find("A"), Is.EqualTo("u3"));
        Assert.That(t.Find("B"), Is.EqualTo("u2"));
        Assert.That(t.Find("C"), Is.Null, "only <v> rows are read");
        Assert.That(t.Find("a"), Is.Null, "the key compares exactly");
        Assert.That(t.Find(null), Is.Null);
    }

    [Test]
    public void AnUnavailableRowIsSkippedAndAWrongRootLoadsNothing()
    {
        var doc = XDocument.Parse("<ms2><v dialogName=\"A\" webUrl=\"u1\" feature=\"off\"/><v dialogName=\"B\" webUrl=\"u2\"/></ms2>");
        var t = new WebGuideTable(doc, e => (string)e.Attribute("feature") == null);
        Assert.That(t.Dialogs, Is.EqualTo(new[] { "B" }));
        Assert.That(new WebGuideTable(XDocument.Parse("<other><v dialogName=\"A\" webUrl=\"u\"/></other>")).Count, Is.EqualTo(0));
    }

    /// <summary>The data's WebGuide.xml: every row has a dialog name and a web address; the KMS table has no rows (so no KMS dialog
    /// shows a guide button), the GMS2 table has the ItemLulluBoxDialog and ShopDialog rows.</summary>
    [Test, GameData]
    public void TheDataRowsOfWebGuideXml()
    {
        using var packs = new PackSet(DataSets.Dir());
        var t = new WebGuideTable(packs);
        TestContext.Out.WriteLine($"{DataSets.Name}: entry {TablePath.Resolve(packs, WebGuideTable.File)}; rows {t.Count}: " + string.Join(" | ", t.Dialogs.Select(d => d + " -> " + t.Find(d))));
        foreach (var d in t.Dialogs)
        {
            Assert.That(d, Is.Not.Empty);
            Assert.That(t.Find(d), Does.StartWith("http"), d);
        }
        if (DataSets.Name == "gms2")
        {
            Assert.That(t.Find("ItemLulluBoxDialog"), Is.Not.Null);
            Assert.That(t.Find("ShopDialog"), Is.Not.Null);
        }
        else if (DataSets.Name == "cms2") Assert.That(t.Count, Is.EqualTo(16));
        else Assert.That(t.Count, Is.EqualTo(0), "the KMS data has no web guide page");
    }
}
