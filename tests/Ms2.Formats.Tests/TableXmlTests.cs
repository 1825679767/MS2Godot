using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The byte reader of the tables (<see cref="TableXml"/>) gives what <see cref="PackXml.Parse"/> gives, on every
/// file of the data and on the forms no file has.</summary>
[DataFixture]
public class TableXmlTests
{
    /// <summary>White space written as entities is still white space between elements, which the XML reader leaves out; in a CDATA
    /// section, or beside a letter, it is text.</summary>
    [TestCase("<a>\n&#10;\n<b/></a>", "")]
    [TestCase("<a>&#x20;<b/>&#9;&#13;</a>", "")]
    [TestCase("<a>&#10;</a>", "")]
    [TestCase("<a>&#10;x<b/></a>", "\nx")]
    [TestCase("<a>&#65;<b/></a>", "A")]
    [TestCase("<a><![CDATA[ ]]><b/></a>", " ")]
    public void BlankTextWrittenAsEntities(string xml, string value)
    {
        var data = Encoding.UTF8.GetBytes(xml);
        Assert.That(PackXml.Parse(data).Root!.Value, Is.EqualTo(value));
        using var t = TableXml.Read(data);
        Assert.That(t.Plain, Is.True);
        Assert.That(t.Root.Value, Is.EqualTo(value));
    }

    /// <summary>A kept tree reads as before, also after a Dispose, and holds arrays of its own size: a small file's tree takes a
    /// few hundred bytes where the rented arrays take 22 KB.</summary>
    [TestCase("<ms2><row id=\"1\" v=\"&amp;x\">text</row><row id=\"2\"/></ms2>")]
    [TestCase("<!DOCTYPE ms2><ms2><row id=\"1\" v=\"&amp;x\">text</row><row id=\"2\"/></ms2>")]
    public void AKeptTreeHoldsItsOwnSize(string xml)
    {
        var data = Encoding.UTF8.GetBytes(xml);
        if (xml.StartsWith("<!D")) data = Encoding.UTF8.GetBytes(xml.Replace("<!DOCTYPE ms2>", "").Replace("<ms2>", "<ms2 xmlns:n=\"urn:n\">"));   // not plain: listed from a tree
        var want = PackXml.Parse(data);
        var kept = new TableXml[200];
        TableXml.Read(data).Keep().Dispose();
        long before = GC.GetTotalMemory(true);
        for (int i = 0; i < kept.Length; i++) kept[i] = TableXml.Read(data).Keep();
        long each = (GC.GetTotalMemory(true) - before) / kept.Length;
        foreach (var t in kept)
        {
            t.Dispose();
            Assert.That(Differs(want.Root!, t.Root), Is.Null);
        }
        Assert.That(each, Is.LessThan(2000));
        GC.KeepAlive(kept);
    }

    /// <summary>The first difference between an element and its node, or null.</summary>
    static string Differs(XElement e, TableXml.Node n)
    {
        if (n.Name != e.Name.ToString()) return $"<{e.Name}>: <{n.Name}>";
        int i = 0;
        foreach (var a in e.Attributes())
        {
            if (i >= n.AttributeCount) return $"<{e.Name}>: {n.AttributeCount} attributes";
            var (name, value) = n.Attribute(i++);
            if (name != a.Name.ToString() || value != a.Value) return $"<{e.Name}> {a.Name}={a.Value}: {name}={value}";
            if (n[name] != value) return $"<{e.Name}> {name}: looked up as {n[name]}";
        }
        if (i != n.AttributeCount) return $"<{e.Name}>: {n.AttributeCount} attributes, not {i}";
        if (!e.HasElements && n.Value != e.Value) return $"<{e.Name}> text '{e.Value}': '{n.Value}'";
        var children = n.Elements().GetEnumerator();
        foreach (var c in e.Elements())
        {
            if (!children.MoveNext()) return $"<{e.Name}>: no <{c.Name}>";
            if (Differs(c, children.Current) is { } d) return d;
        }
        if (children.MoveNext()) return $"<{e.Name}>: also <{children.Current.Name}>";
        // blanks between elements are no text; XmlReader still reports a run of some thousand of them as one (it is longer than its
        // buffer; one trigger file has such runs)
        return e.HasElements && e.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)) && n.Value != e.Value ? $"<{e.Name}> mixed text" : null;
    }

    static string Compare(byte[] data, out bool plain)
    {
        plain = false;
        XDocument doc = null;
        try { doc = PackXml.Parse(data); } catch (System.Xml.XmlException) { }
        try
        {
            using var x = TableXml.Read(data);
            plain = x.Plain;
            return doc == null ? "read, where PackXml.Parse throws" : Differs(doc.Root, x.Root);
        }
        catch (System.Xml.XmlException) { return doc == null ? null : "throws, where PackXml.Parse reads"; }
    }

    [Test]
    [GameData]
    public void EveryFileOfTheDataReadsAsBefore()
    {
        var packs = new PackSet(DataSets.Dir());
        var names = packs.List("Xml").Where(n => n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).ToArray();
        Assert.That(names, Is.Not.Empty);
        var wrong = new ConcurrentQueue<string>();
        var slow = new ConcurrentQueue<string>();
        Parallel.ForEach(names, new ParallelOptions { MaxDegreeOfParallelism = 8 }, n =>
        {
            if (Compare(packs.Read("Xml", n), out bool plain) is { } d) wrong.Enqueue($"{n}: {d}");
            if (!plain) slow.Enqueue(n);
        });
        TestContext.Out.WriteLine($"{names.Length} files, {slow.Count} not plain: {string.Join(" ", slow.Order().Take(40))}");
        Assert.That(wrong, Is.Empty, () => string.Join("\n", wrong.Take(20)));
        Assert.That(slow.Count, Is.LessThan(names.Length / 100), "nearly every file takes the fast pass");
    }

    [TestCase("<a/>", true)]
    [TestCase("\uFEFF<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<a b='1'\r\n c=\"2\" />\r\n<!-- end -->\n", true)]
    [TestCase("<a b=\"x\ty\nz\r\nw\rq\"/>", true)]
    [TestCase("<a b=\"&lt;&amp;&quot;&apos;&gt;&#10;&#x20;&#xAC00;'\" c='\"'/>", true)]
    [TestCase("<a>x\r\ny&#13;\rz&amp;</a>", true)]
    [TestCase("<a> <b/> t <c>u</c><!-- n --> v </a>", true)]
    [TestCase("<a>one<!-- n -->two<![CDATA[<three>&amp; ]]></a>", true)]
    [TestCase("<a><![CDATA[ ]]></a>", true)]
    [TestCase("<a>  \r\n </a>", true)]
    [TestCase("<a><b x=\"1\"/><c/><b x=\"2\"><b x=\"3\"/></b></a>", true)]
    [TestCase("<a xmlns=\"u\" b=\"1\"><c/></a>", false)]
    [TestCase("<a xml:lang=\"en\"/>", false)]
    [TestCase("<n:a xmlns:n=\"u\" n:b=\"1\" b=\"2\"/>", false)]
    [TestCase("<!DOCTYPE a [<!ENTITY e \"v\">]><a b=\"&e;\"/>", false)]
    [TestCase("<a b=\"1\" b=\"2\"/>", false)]
    [TestCase("<a b=\"1\"c=\"2\"/>", false)]
    [TestCase("<a b=1/>", false)]
    [TestCase("<a b/>", false)]
    [TestCase("<a b=\"x<y\"/>", false)]
    [TestCase("<a b=\"x & y\"/>", false)]
    [TestCase("<a b=\"&#0;\"/>", false)]
    [TestCase("<a>x & y</a>", false)]
    [TestCase("<a>]]></a>", false)]
    [TestCase("<a/><b/>", false)]
    [TestCase("<a/>text", false)]
    [TestCase("text<a/>", false)]
    [TestCase("<a></b>", false)]
    [TestCase("<a>", false)]
    [TestCase("<a", false)]
    [TestCase("<a b=\"1", false)]
    [TestCase("</a>", false)]
    [TestCase("", false)]
    [TestCase("<a><!-- x -- y --></a>", false)]
    [TestCase("<a><!-- x ---></a>", false)]
    [TestCase("<a><?p i?></a>", false)]
    [TestCase("<a>\u0001</a>", false)]
    [TestCase("<a b=\"\uFFFF\"/>", false)]
    [TestCase(" <?xml version=\"1.0\"?><a/>", false)]
    [TestCase("<?xml version=\"1.1\"?><a/>", false)]
    [TestCase("<?xml encoding=\"utf-8\"?><a/>", false)]
    [TestCase("<\uAC00/>", false)]
    [TestCase("<1a/>", false)]
    [TestCase("<a.b-c_1/>", true)]
    public void FormsReadAsBefore(string text, bool plain)
    {
        Assert.That(Compare(Encoding.UTF8.GetBytes(text), out bool was), Is.Null);
        Assert.That(was, Is.EqualTo(plain));
    }

    [Test]
    public void DeepAndWideFilesReadAsBefore()
    {
        string deep = string.Concat(Enumerable.Range(0, 100).Select(i => $"<d{i} n=\"{i}\">")) + string.Concat(Enumerable.Range(0, 100).Reverse().Select(i => $"</d{i}>"));
        Assert.That(Compare(Encoding.UTF8.GetBytes(deep), out _), Is.Null);
        string wide = "<r>" + string.Concat(Enumerable.Range(0, 5000).Select(i => $"<e {string.Join(" ", Enumerable.Range(0, 90).Select(k => $"a{k}=\"{i * k}\""))}/>")) + "</r>";
        Assert.That(Compare(Encoding.UTF8.GetBytes(wide), out bool plain), Is.Null);
        Assert.That(plain, Is.True);
        Assert.That(Compare(Encoding.UTF8.GetBytes("<a b=\"\0\"/>"), out _), Is.Null);
        Assert.That(Compare([0x3C, 0x61, 0x20, 0x62, 0x3D, 0x22, 0xC0, 0xFF, 0x22, 0x2F, 0x3E], out _), Is.Null, "bytes that are no UTF-8");
    }

    [Test]
    public void ARowsTextIsADocumentOfItsOwn()
    {
        byte[] Bytes(string t) => System.Text.Encoding.UTF8.GetBytes(t);
        var data = Bytes("\uFEFF<?xml version=\"1.0\"?>\r\n<ms2>\n<a id=\"1\"><b/>t</a><!-- c -->\n<a id='2'/>\n<c x=\"&lt;\"> </c >\n</ms2>\n");
        using var x = TableXml.Read(data);
        var rows = x.Root.Elements().ToList();
        Assert.That(rows.Count, Is.EqualTo(3));
        foreach (var row in rows)
        {
            var (start, length) = x.RowText(row);
            using var one = TableXml.Read(data.AsSpan(start, length).ToArray());
            Assert.That(Differs(row.ToXElement(), one.Root), Is.Null);
        }
        Assert.That(x.RowText(default), Is.EqualTo((0, 0)));
        using var mixed = TableXml.Read(Bytes("<ms2><a/>text<b/></ms2>"));
        Assert.That(mixed.RowText(mixed.Root.Element("a")).Length, Is.EqualTo(0), "text between the rows");
        using var odd = TableXml.Read(Bytes("<!DOCTYPE ms2><ms2><a/></ms2>"));
        Assert.That(odd.RowText(odd.Root.Element("a")).Length, Is.EqualTo(0), "a file the fast pass does not take");
    }

    [Test]
    public void AMissingElementAnswersAsAnEmptyOne()
    {
        using var x = TableXml.Read(Encoding.UTF8.GetBytes("<a><b c=\"1\"/></a>"));
        var none = x.Root.Element("x");
        Assert.That((none.Exists, none["c"], none.Has("c"), none.Element("y").Exists, none.Elements().Any(), none.Value), Is.EqualTo((false, (string)null, false, false, false, "")));
        Assert.That(x.Root.Element("b").TryGet("c", out var v) && v.SequenceEqual("1"u8), Is.True);
    }

    /// <summary>Reading a file allocates the reader itself and nothing per element.</summary>
    [Test]
    public void AReadAllocatesNothingPerElement()
    {
        var data = Encoding.UTF8.GetBytes("<r>" + string.Concat(Enumerable.Range(0, 20000).Select(i => $"<e id=\"{i}\" name=\"n{i}\"/>")) + "</r>");
        long Read()
        {
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            using (var x = TableXml.Read(data))
                foreach (var e in x.Root.Elements("e")) e.TryGet("id", out _);
            return GC.GetAllocatedBytesForCurrentThread() - b0;
        }
        Read(); Read();
        Assert.That(Read(), Is.LessThan(1000));
    }

    [Test]
    [GameData]
    [Explicit("times")]
    public void Times()
    {
        var packs = new PackSet(DataSets.Dir());
        var data = packs.List("Xml").Where(n => n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).Select(n => packs.Read("Xml", n)).ToArray();
        for (int round = 0; round < 3; round++)
        {
            var sw = Stopwatch.StartNew();
            long elements = 0, attributes = 0;
            foreach (var d in data) { using var x = TableXml.Read(d); elements += x.ElementCount; attributes += x.AttributeCount; }
            double ms = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            foreach (var d in data) PackXml.Parse(d);
            TestContext.Out.WriteLine($"{data.Length} files, {data.Sum(d => (long)d.Length) >> 20} MB, {elements} elements, {attributes} attributes: {ms:F0} ms, as a tree {sw.Elapsed.TotalMilliseconds:F0} ms");
        }
    }
}
