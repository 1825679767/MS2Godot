using System.Xml.Linq;
using Ms2.Formats.Pack;

namespace Ms2.Formats.World;

/// <summary>
/// WebGuide and WebGuideTable (<c>Table/WebGuide.xml</c> through <see cref="TablePath"/>; webguide.cpp): one
/// <c>&lt;v dialogName webUrl/&gt;</c> row per dialog that has a web guide page. The table is a DataTableMap keyed by the dialog
/// name (<c>WebGuide::GetKey @0x141b81b20</c>, <c>LoadXml @0x141b81b70</c>); <c>DataTable::Load @0x141b82a10</c> skips the
/// rows <c>IsElementAvailable</c> turns down and a later row of the same key replaces the earlier one (<c>Add @0x141b82890</c>
/// is CAtlMap::SetAt). <c>WebGuideTable::FUN_141927640</c> (@0x141927640) is <see cref="Find"/>.
/// </summary>
public sealed class WebGuideTable
{
    public const string File = "WebGuide.xml";

    /// <summary>The element the table's rows are named by (<c>Load(Table, WebGuide.xml, "v")</c>, @0x141b81bd0).</summary>
    public const string RowElement = "v";

    public static readonly WebGuideTable Empty = new();

    readonly Dictionary<string, string> urlByDialog = new(StringComparer.Ordinal);

    WebGuideTable() { }

    public WebGuideTable(PackSet packs)
    {
        if (packs == null) return;
        string entry = TablePath.Resolve(packs, File);
        if (entry == null) return;
        Load(XDocument.Load(new MemoryStream(packs.Read("Xml", entry))), e => Ms2.Ui.FeatureElements.IsAvailable(packs, e));
    }

    /// <summary>Loads directly from an XML document (tests).</summary>
    public WebGuideTable(XDocument doc, Func<XElement, bool> available = null) => Load(doc, available);

    void Load(XDocument doc, Func<XElement, bool> available)
    {
        var root = doc?.Root;
        if (root == null || root.Name.LocalName != "ms2") return;                 // DataTable::Load logs the bad format and returns 0
        foreach (var node in root.Elements(RowElement))
        {
            if (available != null && !available(node)) continue;
            urlByDialog[(string)node.Attribute("dialogName") ?? ""] = (string)node.Attribute("webUrl") ?? "";   // XmlGetAttr leaves the string empty
        }
    }

    /// <summary>The number of rows.</summary>
    public int Count => urlByDialog.Count;

    /// <summary>The dialog names that have a row.</summary>
    public IEnumerable<string> Dialogs => urlByDialog.Keys;

    /// <summary>FUN_141927640 (@0x141927640): the page of the dialog <paramref name="key"/> (the dialog's type name with its index), null without a row.</summary>
    public string Find(string key) => key != null && urlByDialog.TryGetValue(key, out var url) ? url : null;
}
