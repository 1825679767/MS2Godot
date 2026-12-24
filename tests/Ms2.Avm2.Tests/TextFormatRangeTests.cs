using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// TextField's ranged setTextFormat / getTextFormat (sfr_as3_13.cpp:2847 / :2828) and its paragraph functions
/// (getFirstCharInParagraph :1303, getParagraphLength :1394): the member sweep of the movies' TextField uses found the
/// keyword-colour pattern (getTextFormat(b, e), set the colour, setTextFormat(f, b, e)) in 700+ call sites.
/// </summary>
public class TextFormatRangeTests
{
    static AsTextField Field(string text)
    {
        var rt = new Runtime();
        var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        var p = new Player(rt, layout);
        Runtime.Current = rt;
        var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        tf.multiline = true; tf.wordWrap = true; tf.width = 300; tf.height = 100;
        p.Stage.addChild(tf);
        tf.text = text;
        return tf;
    }

    static AsTextFormat Fmt(AsTextField tf, Action<AsTextFormat> set)
    {
        var f = (AsTextFormat)Runtime.Current.GetClass("flash.text.TextFormat").Construct();
        set(f); return f;
    }

    [Test]
    public void ColourOnARangeIsKeptPerCharAndRead()
    {
        var tf = Field("say red words now");
        tf.setTextFormat(Fmt(tf, f => f.color = Rt.Uint(0xff0000)), 4, 7);
        Assert.That(Rt.ToUint32(tf.getTextFormat(4, 7).color), Is.EqualTo(0xff0000u), "inside the range");
        Assert.That(Rt.ToUint32(tf.getTextFormat(8, 13).color), Is.EqualTo(0u), "outside it, the field's own colour");
        Assert.That(tf.getTextFormat(0, 17).color, Is.Null, "a range that mixes colours has none");
        Assert.That(tf.getTextFormat(3, 5).color, Is.Null, "a range across the edge");
        Assert.That(tf.RenderHtml, Does.Contain("red").And.Contain("FF0000").IgnoreCase);
        Assert.That(tf.text, Is.EqualTo("say red words now"));
    }

    /// <summary>What draws a field asks for the colour of each character, and first whether any has one.</summary>
    [Test]
    public void HtmlGivesEachCharacterItsColourUntilTheTextIsAnother()
    {
        var tf = Field("plain");
        Assert.That(tf.HasColours, Is.False);
        tf.htmlText = "say <font color=\"#808080\">gray</font> now";
        Assert.That((tf.HasColours, tf.ColorOf(4), tf.ColorOf(7)), Is.EqualTo((true, (uint?)0x808080u, (uint?)0x808080u)));
        Assert.That(tf.ColorOf(100), Is.Null);
        tf.text = "other words";
        Assert.That((tf.HasColours, tf.ColorOf(4)), Is.EqualTo((false, (uint?)null)));
    }

    /// <summary>What the user types has the field's own format, the characters around it keep theirs (StyledText::InsertString).</summary>
    [Test]
    public void AnEditKeepsTheFormatsOfTheOtherCharacters()
    {
        const uint Gray = 0x808080;
        var tf = Field("");
        tf.type = "input";
        tf.htmlText = "a<font color=\"#808080\">bcd</font>e";
        string Grays() => string.Concat(Enumerable.Range(0, tf.text.Length).Select(i => tf.ColorOf(i) == Gray ? 'g' : '-'));
        tf.setSelection(0, 0); tf.TypeText("xy");
        Assert.That((tf.text, Grays()), Is.EqualTo(("xyabcde", "---ggg-")));
        tf.setSelection(4, 4); tf.TypeText("z");
        Assert.That((tf.text, Grays()), Is.EqualTo(("xyabzcde", "---g-gg-")));
        tf.Backspace();
        Assert.That((tf.text, Grays()), Is.EqualTo(("xyabcde", "---ggg-")));
        tf.setSelection(2, 4); tf.Delete();
        Assert.That((tf.text, Grays()), Is.EqualTo(("xycde", "--gg-")));
        tf.setSelection(2, 3); tf.TypeText("q");
        Assert.That((tf.text, Grays()), Is.EqualTo(("xyqde", "---g-")));
        tf.setSelection(0, 5); tf.Backspace();
        Assert.That((tf.text, tf.HasColours), Is.EqualTo(("", false)));
    }

    [Test]
    public void ReadModifyWriteTheKeywordPattern()
    {
        var tf = Field("Name: Hero");
        tf.setTextFormat(Fmt(tf, f => f.bold = true), 0, 4);
        var l = tf.getTextFormat(0, 4);          // component_v1: l10 = a1.getTextFormat(l8, l9); ....color = a3; a1.setTextFormat(l10, l8, l9)
        l.color = Rt.Uint(0x00ff00);
        tf.setTextFormat(l, 0, 4);
        var after = tf.getTextFormat(0, 4);
        Assert.That(Rt.ToUint32(after.color), Is.EqualTo(0x00ff00u));
        Assert.That(Rt.ToBoolean(after.bold), Is.True);
        Assert.That(tf.getTextFormat(4, 10).bold is { } b && Rt.ToBoolean(b), Is.False);
    }

    [Test]
    public void OnlyABeginIsToTheEndAndAReversedRangeNothing()
    {
        var tf = Field("abcdef");
        tf.setTextFormat(Fmt(tf, f => f.color = Rt.Uint(0x112233)), 3);
        Assert.That(tf.getTextFormat(3, 6).color, Is.Not.Null);
        Assert.That(Rt.ToUint32(tf.getTextFormat(3).color), Is.EqualTo(0x112233u));
        Assert.That(tf.getTextFormat(0, 3).color is { } c && Rt.ToUint32(c) == 0, Is.True);
        tf.setTextFormat(Fmt(tf, f => f.color = Rt.Uint(0xabcdef)), 4, 2);
        Assert.That(Rt.ToUint32(tf.getTextFormat(3).color), Is.EqualTo(0x112233u), "begin after end changes nothing");
    }

    [Test]
    public void FormatsFromHtmlSurviveARangeEditAndAppendedHtml()
    {
        var tf = Field("");
        tf.htmlText = "<p><font color='#ffd200'>Name</font> plain text</p>";
        tf.setTextFormat(Fmt(tf, f => f.underline = true), 5, 10);
        Assert.That(Rt.ToUint32(tf.getTextFormat(0, 4).color), Is.EqualTo(0xffd200u), "the html's colour stays");
        Assert.That(Rt.ToBoolean(tf.getTextFormat(5, 10).underline), Is.True);
        tf.AppendHtml("<p>more</p>");
        Assert.That(Rt.ToUint32(tf.getTextFormat(0, 4).color), Is.EqualTo(0xffd200u), "and after appendHtml");
        Assert.That(Rt.ToBoolean(tf.getTextFormat(5, 10).underline), Is.True);
    }

    [Test]
    public void ReplaceTextKeepsTheFormatsInTheRenderedHtml()
    {
        var tf = Field("");
        tf.htmlText = "<font color='#ff0000'>red</font> tail";
        tf.replaceText(4, 8, "end");
        Assert.That(tf.text, Is.EqualTo("red end"));
        Assert.That(tf.RenderHtml, Does.Contain("FF0000").IgnoreCase, "the renderer is given the html the formats make");
    }

    [Test]
    public void PlainTextHasNoRenderHtml()
    {
        var tf = Field("plain");
        Assert.That(tf.RenderHtml, Is.Null);
    }

    [TestCase("one\rtwo\rthree", 0, 0, 4)]
    [TestCase("one\rtwo\rthree", 2, 0, 4)]
    [TestCase("one\rtwo\rthree", 3, 0, 4)]
    [TestCase("one\rtwo\rthree", 4, 4, 4)]
    [TestCase("one\rtwo\rthree", 9, 8, 5)]
    [TestCase("one\rtwo\rthree", 13, 8, 5)]
    [TestCase("one\r\ntwo", 2, 0, 5)]
    [TestCase("one\r\ntwo", 5, 5, 3)]
    [TestCase("", 0, 0, 0)]
    public void ParagraphStartAndLength(string text, int c, int start, int length)
    {
        var tf = Field(text);
        Assert.That(tf.getFirstCharInParagraph(c), Is.EqualTo(start));
        Assert.That(tf.getParagraphLength(c), Is.EqualTo(length));
    }

    [Test]
    public void ParagraphOutOfTheText()
    {
        var tf = Field("one\rtwo");
        Assert.That(tf.getFirstCharInParagraph(-1), Is.EqualTo(-1));
        Assert.That(tf.getFirstCharInParagraph(8), Is.EqualTo(-1));
        Assert.That(tf.getParagraphLength(8), Is.EqualTo(-1));
        Assert.That(tf.getParagraphLength(-3), Is.EqualTo(-1));
    }

    [Test]
    public void LineMetricsStartWhereTheLineIsDrawn()
    {
        var tf = Field("abc");
        tf.multiline = false; tf.wordWrap = false;
        tf.setTextFormat(Fmt(tf, f => f.align = "right"));
        var m = tf.getLineMetrics(0);
        var box = tf.getCharBoundaries(0);
        Assert.That(m.x, Is.EqualTo(box.x).Within(1e-9), "the first char's x");
        Assert.That(m.width, Is.EqualTo(tf.textWidth).Within(1e-9));
        Assert.That(m.x, Is.GreaterThan(2));
    }

    [Test]
    public void AnEventLinkIsHitWhereItIsDrawnOnAScrolledField()
    {
        var tf = Field("");
        tf.height = 40;
        tf.htmlText = "one<br>two<br>three<br>four<br><a href='event:externalWeb,http://example.test/x'>link</a><br>six<br>seven<br>eight";
        var box = tf.getCharBoundaries(tf.text.IndexOf("link", StringComparison.Ordinal));
        double cx = box.x + box.width / 2, cy = box.y + box.height / 2;
        Assert.That(tf.maxScrollV, Is.GreaterThan(4), "the link's line can be the first shown one");
        Assert.That(tf.EventLinkAt(cx, cy), Is.EqualTo("externalWeb,http://example.test/x"), "unscrolled");
        tf.scrollV = 5;
        // the link's line is drawn at the top: the first line's place
        double topY = tf.getCharBoundaries(0).y + box.height / 2;
        Assert.That(tf.EventLinkAt(cx, topY), Is.EqualTo("externalWeb,http://example.test/x"), "where it is drawn after the scroll");
        Assert.That(tf.EventLinkAt(cx, cy), Is.Null, "not at the old place");
    }

    [Test]
    public void AnEventLinkIsHitWhereTheViewDrewItsRun()
    {
        var tf = Field("");
        tf.htmlText = "one <a href='event:externalWeb,http://example.test/a'>first</a> two <a href='event:webPage,http://example.test/b'>second</a>";
        string t = tf.text;
        int a = t.IndexOf("first", StringComparison.Ordinal), b = t.IndexOf("second", StringComparison.Ordinal);
        var asked = new System.Collections.Generic.List<(int, int)>();
        // the view draws the second link at (500, 500) whatever the runtime's own layout says
        tf.LinkRunHit = (x, y, begin, end) => { asked.Add((begin, end)); return begin == b && x == 500 && y == 500; };
        Assert.That(tf.EventLinkAt(500, 500), Is.EqualTo("webPage,http://example.test/b"));
        Assert.That(asked, Is.EqualTo(new[] { (a, a + 5), (b, b + 6) }), "each run of one link is asked once, whole");
        Assert.That(tf.EventLinkAt(1, 1), Is.Null, "the runtime's own boxes are not used when the view answers");
    }

    /// <summary>AvmTextField::OnMouseEvent (sfr_as3_18.cpp:7128) sends the link with the click only: the prefix "event:" in
    /// any case (String::CompareNoCase), none while the field has a selection, none on the release that is a doubleClick,
    /// and the event bubbles and is cancelable (its construct params true, true), so the stage hears it too.</summary>
    [Test]
    public void ALinkComesWithTheClickOnlyBubblesAndReadsThePrefixInAnyCase()
    {
        var rt = new Runtime();
        var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        var p = new Player(rt, layout);
        Runtime.Current = rt;
        double now = 1000;
        p.Clock = () => now;
        var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        tf.multiline = true; tf.wordWrap = true; tf.width = 300; tf.height = 100;
        p.Stage.addChild(tf);
        tf.htmlText = "<a href='EVENT:externalWeb,http://example.test/a'>link</a> after";
        var seen = new System.Collections.Generic.List<string>();
        foreach (var (o, tag) in new (object, string)[] { (tf, "field"), (p.Stage, "stage") })
            p.Call(o, "addEventListener", new object[] { "link", new AsPlainFunction(rt, new NativeMethod("f", (_, a) =>
            {
                var e = (AsTextEvent)a[0];
                seen.Add($"{tag} {e.text} {e.bubbles} {e.cancelable}");
                return Rt.Undef;
            })) });
        var box = tf.getCharBoundaries(1);
        var (gx, gy) = tf.LocalToGlobal(box.x + box.width / 2, box.y + box.height / 2);
        void Click() { p.MouseMove(gx, gy); p.MouseButton(true); p.MouseButton(false); }

        Click();
        Assert.That(seen, Is.EqualTo(new[] { "field externalWeb,http://example.test/a True True", "stage externalWeb,http://example.test/a True True" }));

        // a second release at the same pixel within the window is a doubleClick on a field that takes them: no link
        seen.Clear();
        tf.doubleClickEnabled = true;
        now += 1000; Click();
        Assert.That(seen, Has.Count.EqualTo(2), "a plain click");
        seen.Clear();
        now += 100; Click();
        Assert.That(seen, Is.Empty, "the doubleClick release");

        // a selection in the field: the click ends a selection, no link
        now += 1000;
        tf.SelBegin = 0; tf.SelEnd = 3;
        p.MouseMove(gx, gy); p.MouseButton(true); tf.SelBegin = 0; tf.SelEnd = 3; p.MouseButton(false);
        Assert.That(seen, Is.Empty, "with a selection");
        Assert.That(rt.Errors, Is.Empty);
    }
}
