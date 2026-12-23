using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// A pack's XML entry may start with a UTF-8 byte-order mark (KMS2 Character/female/female.xml does); the client's TinyXML
/// skips it. A field load stopped on "Data at the root level is invalid. Line 1, position 1" where a reader left it in.
/// </summary>
[DataFixture]
public class PackXmlTests
{
    const string Body = "<ms2><key text=\"a\" time=\"0.5\"/></ms2>";

    static byte[] WithBom(string text) => new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(text)).ToArray();

    [Test]
    public void Utf8BomEntryParses()
    {
        var doc = PackXml.Parse(WithBom(Body));
        Assert.That((string)doc.Root!.Element("key")!.Attribute("text")!, Is.EqualTo("a"));
    }

    [Test]
    public void TheOldReadFailsOnTheSameBytes()
    {
        // XDocument.Parse(Encoding.UTF8.GetString(bytes)), the shape every site had before PackXml
        Assert.Throws<XmlException>(() => XDocument.Parse(Encoding.UTF8.GetString(WithBom(Body))));
    }

    [Test]
    public void PlainRepeatedBomAndUtf16Parse()
    {
        Assert.That(PackXml.Parse(Encoding.UTF8.GetBytes(Body)).Root!.Name.LocalName, Is.EqualTo("ms2"));
        Assert.That(PackXml.Parse(new byte[] { 0xEF, 0xBB, 0xBF }.Concat(WithBom(Body)).ToArray()).Root!.Name.LocalName, Is.EqualTo("ms2"));
        Assert.That(PackXml.Parse(new byte[] { 0xFF, 0xFE }.Concat(Encoding.Unicode.GetBytes(Body)).ToArray()).Root!.Name.LocalName, Is.EqualTo("ms2"));
        Assert.That(PackXml.Parse(new byte[] { 0xFE, 0xFF }.Concat(Encoding.BigEndianUnicode.GetBytes(Body)).ToArray()).Root!.Name.LocalName, Is.EqualTo("ms2"));
    }

    [Test]
    public void AnEncodingDeclarationIsIgnoredAsTinyXmlDoes()
    {
        var doc = PackXml.Parse(WithBom("<?xml version=\"1.0\" encoding=\"euc-kr\"?>" + Body));
        Assert.That(doc.Root!.Name.LocalName, Is.EqualTo("ms2"));
    }

    [Test]
    public void TheReaderGivesTheTextAndTakesTheSameEntries()
    {
        // the forward-only form of Text: the same characters for every mark (a cut one too), and an XmlReader over it ignores a declaration
        var forms = new[]
        {
            Encoding.UTF8.GetBytes(Body), WithBom(Body), new byte[] { 0xEF, 0xBB, 0xBF }.Concat(WithBom(Body)).ToArray(),
            new byte[] { 0xFF, 0xFE }.Concat(Encoding.Unicode.GetBytes("\uFEFF" + Body)).ToArray(),
            new byte[] { 0xFE, 0xFF }.Concat(Encoding.BigEndianUnicode.GetBytes(Body)).ToArray(),
            WithBom("<?xml version=\"1.0\" encoding=\"euc-kr\"?>" + Body), Encoding.UTF8.GetBytes("\uFEFF\uFEFF" + Body),
            new byte[] { 0xFF }, new byte[] { 0xEF, 0xBB }, Array.Empty<byte>(),
        };
        foreach (var data in forms)
        {
            using (var r = PackXml.Reader(new MemoryStream(data))) Assert.That(r.ReadToEnd(), Is.EqualTo(PackXml.Text(data)));
            if (data.Length < Body.Length) continue;   // the cut marks: text only
            using var x = XmlReader.Create(PackXml.Reader(new MemoryStream(data)), new XmlReaderSettings { CloseInput = true });
            Assert.That(x.MoveToContent() == XmlNodeType.Element && x.LocalName == "ms2", Is.True);
        }
    }

    static XElement Root(string text) => PackXml.Parse(Encoding.UTF8.GetBytes(text)).Root!;

    [Test]
    public void AFileWithASecondRootReadsAsItsFirst()
    {
        // 11003583_m_conder.xml: the sequences, then an empty <ms2 />; RootElement() is the first one
        var root = Root("<?xml version=\"1.0\"?>\r\n<ms2>\r\n  <key text=\"a\" time=\"0.5\"/>\r\n</ms2>\r\n<ms2 />\r\n");
        Assert.That((string?)root.Element("key")?.Attribute("text"), Is.EqualTo("a"));
        Assert.That(Root(Body + " left over").Elements().Count(), Is.EqualTo(1), "text after the root ends the document");
    }

    [Test]
    public void WhatOnlyTheClientsReaderTakesReadsAsItDoes()
    {
        Assert.That((string)Root("<a t=\"x & y &amp; &#65;&#x42; &no;\"/>").Attribute("t")!, Is.EqualTo("x  y & AB no;"), "a lone & is dropped");
        Assert.That((string)Root("<a t=\"1\"u='2'v=3 w=\"<b>\"/>").Attribute("w")!, Is.EqualTo("<b>"), "no space, no quotes, a < in a value");
        Assert.That(Root("<a><!-- x -- y --><b/><1 c><?p?><b/></a>").Elements("b").Count(), Is.EqualTo(2), "-- in a comment, a tag with no name");
        Assert.That(Root("\n<!-- first --><?xml version=\"1.0\"?><a/>").Name.LocalName, Is.EqualTo("a"), "a late declaration");
        Assert.That(Root("<a> one & \n two <b/><![CDATA[<c>]]></a>").Value, Is.EqualTo("one  two<c>"), "condensed text and CDATA");
        Assert.That(Root("<a><b><c/></b><b x=\"&\"/></a>").Descendants().Count(), Is.EqualTo(3), "nesting");
    }

    [TestCase("")]
    [TestCase("no element")]
    [TestCase("<!-- only a comment -->")]
    [TestCase("text <a/>")]
    [TestCase("<a><b></a>")]
    [TestCase("<a><b></b>")]
    [TestCase("<a></a><b>")]
    [TestCase("<a t=\"1\" t=\"2\"/>")]
    [TestCase("<a t/>")]
    [TestCase("<a 1t=\"1\"/>")]
    [TestCase("<a t=\"1/>")]
    [TestCase("<a t=\"&#zz;\"/>")]
    [TestCase("<a>&#65</a>")]
    [TestCase("<a / >")]
    public void WhatTheClientRefusesTooIsRefused(string text)
    {
        Assert.Throws<XmlException>(() => Root(text));
        Assert.That(TinyXml.Parse(text), Is.Null);
    }

    [Test]
    public void BothReadersTakeAWellFormedFileAlike()
    {
        const string text = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<ms2 a=\"1\"><!-- c --><k n='&lt;\u00e9'>v</k><k/><m><k z=\"&quot;\"/></m></ms2>";
        Assert.That(XNode.DeepEquals(TinyXml.Parse(text)!.Root, XDocument.Parse(text.Replace("<!-- c -->", "")).Root), Is.True);
    }

    /// <summary>The npc whose companion file has the second root: its keys (92) are read, in every data set that has it.</summary>
    [Test]
    [GameData]
    public void TheConductorsCompanionFileGivesItsKeys()
    {
        var data = DataSets.Dir();
        if (string.IsNullOrEmpty(data)) Assert.Ignore("MS2_DATA not set");
        using var packs = new PackSet(data!);
        const string archive = "Resource/Model/Npc", entry = "11/11003583/11003583_m_conder.xml";
        if (!packs.Exists(archive, entry)) Assert.Ignore("not in this data set");
        Assert.That(PackXml.Read(packs, archive, entry).Descendants("key").Count(), Is.EqualTo(92));
    }

    /// <summary>No site parses a pack entry with XDocument.Parse(Encoding.UTF8.GetString(...Read(...))): that is PackXml.Parse.</summary>
    [Test]
    public void NoSiteParsesAPackEntryByHand()
    {
        string? root = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && Directory.Exists(Path.Combine(d.FullName, "game"))) { root = d.FullName; break; }
        if (root == null) Assert.Ignore("source tree not found");
        var hand = new Regex(@"XDocument\.Parse\(\s*(System\.Text\.)?Encoding\.UTF8\.GetString\(");
        var bad = new List<string>();
        foreach (var dir in new[] { "src", "game" })
            foreach (var f in Directory.EnumerateFiles(Path.Combine(root!, dir), "*.cs", SearchOption.AllDirectories))
            {
                if (f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") || f.Contains($"{Path.DirectorySeparatorChar}.godot{Path.DirectorySeparatorChar}")) continue;
                if (hand.IsMatch(File.ReadAllText(f))) bad.Add(Path.GetRelativePath(root!, f));
            }
        Assert.That(bad, Is.Empty, "use PackXml.Parse(bytes)");
    }

    /// <summary>
    /// The body companion files and the action table of every client set beside MS2_DATA (Game Versions/*/Data), as the field
    /// load reads them: KMS2_DEV's male.xml and female.xml start with a UTF-8 mark, KMS2's do not; all must parse.
    /// </summary>
    [Test]
    [GameData]
    public void EverySetsBodyXmlAndActionTableParse()
    {
        var data = DataSets.Dir();
        var versions = string.IsNullOrEmpty(data) ? null : Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(data.TrimEnd('/', '\\'))));
        if (versions == null || !Directory.Exists(versions)) Assert.Ignore("MS2_DATA not set");
        int sets = 0;
        // the data set under test too: it need not sit in a Game Versions/<set>/Data layout
        var dirs = Directory.EnumerateDirectories(versions!).Select(d => Path.Combine(d, "Data")).Where(Directory.Exists)
            .Append(Path.GetFullPath(data!.TrimEnd('/', '\\'))).Distinct();
        foreach (var dir in dirs)
        {
            if (!File.Exists(Path.Combine(dir, "Xml.m2d"))) continue;
            using var packs = new PackSet(dir);
            Assert.That(PackXml.Read(packs, "Xml", "table/pcactiondata.xml").Root, Is.Not.Null, dir);
            if (File.Exists(Path.Combine(dir, "Resource", "Model", "Character.m2d")))
                foreach (var body in new[] { "male", "female" })
                    Assert.That(PackXml.Read(packs, "Resource/Model/Character", $"{body}/{body}.xml").Root, Is.Not.Null, $"{dir} {body}");
            sets++;
        }
        Assert.That(sets, Is.GreaterThan(0));
    }
}
