using System.Xml.Linq;
using Ms2.Formats.World;

namespace Ms2.Ui.Tests;

/// <summary>Tests: a WebGuide table with one synthetic row per dialog name, put over a pack-backed GameTables.</summary>
static class GuideRows
{
    public static string Url(string dialog) => "https://guide.invalid/" + dialog;

    public static GameTables Over(GameTables tables, params string[] dialogs)
    {
        var doc = new XDocument(new XElement("ms2", dialogs.Select(d => new XElement("v", new XAttribute("dialogName", d), new XAttribute("webUrl", Url(d))))));
        return tables.ReplaceWebGuides(new WebGuideTable(doc));
    }
}
