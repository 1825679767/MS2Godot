using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// CInteractObjectData::LoadAll (@0x14051f2b0, commonfiles/interactobjectdata.cpp:424) skips every &lt;interact&gt; row
/// where IsElementAvailable (@0x14028f710, commonutil.cpp:1047) returns false. Both InteractObjectTable and
/// MinimapIcons.InteractRows must apply the same filter.
/// </summary>
[DataFixture]
public class InteractObjectLocaleTests
{
    [Test]
    [GameData]
    public void InteractObjectTableAndMinimapRowsFilterByLocaleAndFeature()
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = InteractObjectTable.Load(packs);
        var icons = MinimapIcons.InteractRows(packs);
        string locale = LobbyFeatures.LocaleOf(packs);

        Assert.That(table.Get(10001009) != null, Is.EqualTo(locale == "CN"), "the interact object 10001009 is there on CN only");
        if (locale != "CN") Assert.That(icons.ContainsKey(10001009), Is.False, "CN-only interact object 10001009 excluded from minimap rows");

        if (locale == "KR")
        {
            Assert.That(table.Get(10002119), Is.Null, "non-KR interact object 10002119 excluded on KR");
            Assert.That(icons.ContainsKey(10002119), Is.False, "non-KR interact object 10002119 excluded from minimap rows on KR");
            Assert.That(table.Get(10003156), Is.Not.Null, "KR Event interact object 10003156 kept on KR");
        }
        else if (locale == "NA")
        {
            Assert.That(table.Get(10002119), Is.Not.Null, "NA interact object 10002119 kept on NA");
            Assert.That(table.Get(10003156), Is.Null, "KR-only interact object 10003156 excluded on NA");
            Assert.That(icons.ContainsKey(10003156), Is.False, "KR-only interact object 10003156 excluded from minimap rows on NA");
        }
        else if (locale == "CN")
        {
            Assert.That(table.Get(10002119), Is.Null, "the interact object 10002119 has rows of four other regions, none for CN");
            Assert.That(table.Get(10003156), Is.Null, "KR-only interact object 10003156 excluded on CN");
            Assert.That(icons.ContainsKey(10003156), Is.False, "KR-only interact object 10003156 excluded from minimap rows on CN");
        }
        else
        {
            Assert.Fail($"Unexpected locale: {locale}");
        }
    }

    /// <summary>CAtlMap::SetAt (interactobjectdata.cpp:434): of two rows with one id the later one is kept, as InteractObjectTable keeps it.</summary>
    [Test]
    public void MinimapRowsKeepTheLastRowOfAnId()
    {
        var xml = System.Text.Encoding.UTF8.GetBytes(
            "<ms2><interact id=\"7\" type=\"1\"><display minimapIcon=\"first\"/></interact>" +
            "<interact id=\"7\" type=\"2\"><display minimapIcon=\"last\"/></interact></ms2>");
        var rows = new Dictionary<int, (string icon, int type)>();
        MinimapIcons.ReadInteractRows(xml, (_, _) => true, rows);
        Assert.That(rows[7], Is.EqualTo(("last", 2)));
    }
}
