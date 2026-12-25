using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Ms2.Formats.Text;

namespace Ms2.Ui.Tests;

/// <summary>Guide events as XML trees for the tests that search them, and hand-written events as the table's nodes.</summary>
static class GuideTrees
{
    public static IEnumerable<XElement> Trees(this IEnumerable<TableXml.Node> events) => events.Select(e => e.ToXElement());
    public static List<TableXml.Node> Nodes(this IEnumerable<XElement> events) => events.Select(e => (TableXml.Node)e).ToList();
}
