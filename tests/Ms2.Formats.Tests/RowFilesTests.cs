using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The rows of the tables that are spread over several files (<see cref="RowFiles"/>): found without listing the files, the
/// same rows as the whole document has.</summary>
[DataFixture]
public class RowFilesTests
{
    /// <summary>Every form gives the document's rows, the last of a number; only the client's own form is cut without a list.</summary>
    [TestCase("<ms2><npc id=\"1\" a=\"x\"><b/></npc>\r\n<npc id=\"2\">t</npc></ms2>", 0)]
    [TestCase("\uFEFF<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<ms2>\n\t<npc id=\"1\"><npb/></npc></ms2>\n", 0)]
    [TestCase("<ms2></ms2>", 0)]
    [TestCase("<ms2><npc id=\"1\" a=\"&lt;/npc&gt;>\"></npc><npc id=\"1\"><late/></npc></ms2>", 0)]
    [TestCase("<ms2/>", 1)]
    [TestCase("<ms2><!-- <npc id=\"9\"></npc> --><npc id=\"1\"></npc></ms2>", 1)]
    [TestCase("<ms2><npc id=\"1\"><![CDATA[</npc>]]></npc></ms2>", 1)]
    [TestCase("<ms2><npc id=\"1\"/><npc id=\"2\"></npc></ms2>", 1)]
    [TestCase("<ms2><npc id=\"1\"><npc id=\"3\"></npc></npc></ms2>", 1)]
    [TestCase("<ms2><npc a=\"b\" id=\"1\"></npc></ms2>", 1)]
    [TestCase("<ms2><npc id='1'></npc></ms2>", 1)]
    [TestCase("<ms2><npc id=\"&#49;\"></npc></ms2>", 1)]
    [TestCase("<ms2><other/><npc id=\"1\"></npc></ms2>", 1)]
    [TestCase("<ms2><npc id=\"1\"></npc>text<npc id=\"2\"></npc></ms2>", 1)]
    [TestCase("<ms2><npc id=\"1\"></npc ></ms2>", 1)]
    [TestCase("<ms2 v=\"1\"><npc id=\"1\"></npc></ms2>", 1)]
    [TestCase("<set><npc id=\"1\"></npc></set>", 1)]
    [TestCase("<ms2><npc id=\"1\"></npc></ms2><ms2></ms2>", 1)]
    [TestCase("<ms2><npc id=\"1\"></npc>", 1)]
    [TestCase(" ", 1)]
    public void TheRowsOfEveryForm(string text, int listed)
    {
        using var small = new SmallPack(("npcdata/110.xml", text));
        var packs = small.Open();
        var rows = new RowFiles(packs, new[] { "npcdata/110.xml" }, "npc");
        XElement root = null;
        try { root = PackXml.Parse(packs.Read("Xml", "npcdata/110.xml")).Root; } catch (System.Xml.XmlException) { }
        var want = (root?.Name == "ms2" ? root.Elements("npc") : Enumerable.Empty<XElement>()).GroupBy(e => (uint)(int)e.Attribute("id")).ToDictionary(g => g.Key, g => g.Last());
        Assert.That(rows.Ids, Is.EquivalentTo(want.Keys));
        foreach (var (id, e) in want) Assert.That(Text(rows.Element(id)), Is.EqualTo(Text(e)));
        Assert.That(rows.Listed, Is.EqualTo(listed));
    }

    // names, attributes and values in order; <a/> and <a></a>, and text in or out of a CDATA section, read the same
    static string Text(XElement e) =>
        $"<{e.Name} {string.Join(' ', e.Attributes().Select(a => $"{a.Name}={a.Value}\0"))}>{string.Concat(e.Nodes().Select(n => n is XElement c ? Text(c) : (n as XText)?.Value))}</>";

    /// <summary>The npc, skill and effect files of the data: every row reads as in its document, and no file needs the list, which takes
    /// five times as long and which the first npc of a file would wait for on its frame.</summary>
    [Test, GameData("kms")]   // the global data has a file per row: PerFileTable's tests
    public void TheDataFilesAreCutNotListed()
    {
        var packs = PackSet.Shared(DataSets.Dir());
        foreach (var (folder, element) in new[] { ("npcdata/", "npc"), ("skilldata/", "skill"), ("additional/", "additional") })
        {
            var files = packs.List("Xml").Where(n => n.StartsWith(folder) && n.EndsWith(".xml") && n.IndexOf('/', folder.Length) < 0).Order(StringComparer.Ordinal).ToArray();
            Assert.That(files, Is.Not.Empty, folder);
            Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 4 }, file =>
            {
                var rows = new RowFiles(packs, new[] { file }, element);
                Assert.That(rows.Listed, Is.Zero, file);
                int n = 0;
                foreach (var g in PackXml.Parse(packs.Read("Xml", file)).Root!.Elements(element).GroupBy(e => (uint)(int)e.Attribute("id")))
                {
                    n++;
                    Assert.That(rows.Elements(g.Key).Select(Text), Is.EqualTo(g.Reverse().Select(Text)), $"{file} {g.Key}");
                }
                Assert.That(rows.Ids, Has.Count.EqualTo(n), file);
            });
        }
    }

    /// <summary>A row that no longer reads (broken inside, or its archive changed under the running game) is no row; the others stay.</summary>
    [Test]
    public void ARowThatDoesNotReadIsNone()
    {
        using var small = new SmallPack(("npcdata/110.xml", "<ms2><npc id=\"1\"><b></npc><npc id=\"2\"><b/></npc></ms2>"));
        var rows = new RowFiles(small.Open(), new[] { "npcdata/110.xml" }, "npc");
        Assert.That(rows.Element(1), Is.Null);
        Assert.That(rows.Elements(1), Is.Empty);
        Assert.That(rows.First(1, n => n.Name), Is.Null);
        Assert.That(rows.Element(2), Is.Not.Null);
    }

    /// <summary>The archive's body is replaced after the rows were found: a later question gives no row and does not throw.</summary>
    [Test]
    public void AnArchiveChangedUnderTheGame()
    {
        using var small = new SmallPack(("npcdata/110.xml", "<ms2><npc id=\"1\"><b/></npc></ms2>"));
        var rows = Found(small);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        small.Damage("npcdata/110.xml", b => b.Span.Fill((byte)'A'));
        XElement e = null;
        Assert.DoesNotThrow(() => e = rows.Element(1));
        Assert.That(e == null || e.Name == "npc");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static RowFiles Found(SmallPack small) => new(small.Open(), new[] { "npcdata/110.xml" }, "npc");
}
