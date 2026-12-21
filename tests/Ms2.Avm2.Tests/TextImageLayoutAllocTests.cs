using System.Text;
using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// A chat log's field: lines with IMG chars (the channel icons), appended one at a time with the scroll asked before and
/// after each append and on every frame while it follows the end. Its lines are kept for the text and its images' sizes:
/// an ask on the same text lays out nothing, an append lays out only the new paragraph, and an image whose size arrives
/// later still moves the lines.
/// </summary>
public class TextImageLayoutAllocTests
{
    static string Line(int i) => $"<img src='icon'/> <font color='#ffd200'>Player{i % 7}</font> : a chat line number {i} long enough to wrap once or twice in the log";

    (AsTextField Field, Player Player) Log(int lines, int icon = 16)
    {
        var rt = new Runtime();
        var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        var p = new Player(rt, layout);
        Runtime.Current = rt;
        p.ExportedImageSize = (movie, name) => name == "icon" ? (icon, icon) : null;
        var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        tf.multiline = true; tf.wordWrap = true; tf.width = 300; tf.height = 100;
        p.Stage.addChild(tf);
        var sb = new StringBuilder();
        for (int i = 0; i < lines; i++) sb.Append(i == 0 ? "" : "<br>").Append(Line(i));
        tf.htmlText = sb.ToString();
        return (tf, p);
    }

    Func<string, double, string, double> width;
    Func<string, double> height, ascent;

    [SetUp]
    public void Measure()
    {
        (width, height, ascent) = (TextMeasure.Width, TextMeasure.HeightRatio, TextMeasure.AscentRatio);
        // a font's advances without LINQ (the default sums an enumerator): what is counted is the layout's own
        TextMeasure.Width = (font, size, s) => { double w = 0; foreach (char c in s) w += c == ' ' ? 0.3 : 0.55; return w * size; };
        TextMeasure.HeightRatio = _ => 1.0;
        TextMeasure.AscentRatio = _ => 0.8;
    }

    [TearDown]
    public void Restore() => (TextMeasure.Width, TextMeasure.HeightRatio, TextMeasure.AscentRatio) = (width, height, ascent);

    [Test]
    public void AskingTheScrollOfTheSameTextLaysOutNothing()
    {
        var (tf, _) = Log(120);
        int max = tf.maxScrollV;
        const int n = 100;
        // the loop once outside the count: on a loaded 2-core run its compile (and the getters' tier-up) landed in two of the
        // five windows, which Alloc.Least reads as growth (66 B an ask in 1 of 3 runs, 0 otherwise)
        Action asks = () => { for (int i = 0; i < n; i++) max = tf.maxScrollV + tf.numLines + (int)tf.textHeight; };
        asks();
        long bytes = Alloc.Least(asks) / n;
        TestContext.WriteLine($"maxScrollV + numLines + textHeight of a 120 line log with images: {bytes} B an ask");
        Assert.That(max, Is.GreaterThan(0));
        Assert.That(bytes, Is.LessThan(MaxAskBytes));
    }

    [Test]
    public void AnAppendLaysOutOnlyTheNewLine()
    {
        // the bytes of an append and its asks on a 40 line log and a 160 line one: the relayout of every old line was most of
        // it; what grows with the log now is the text and its formats being copied
        long Append(int lines)
        {
            var (tf, _) = Log(lines);
            _ = tf.maxScrollV;
            int k = lines;
            return Alloc.Least(() =>
            {
                for (int i = 0; i < 10; i++) { _ = tf.maxScrollV; tf.AppendHtml("<br>" + Line(k++)); _ = tf.maxScrollV; _ = tf.maxScrollV; }
            }) / 10;
        }
        long small = Append(40), big = Append(160);
        TestContext.WriteLine($"an append and three asks: {small} B on 40 lines, {big} B on 160 lines");
        Assert.That(big - small, Is.LessThan(MaxGrowthBytes));
    }

    [Test]
    public void LinesFollowTheirImagesSizes()
    {
        var (tf, p) = Log(30);
        int lines = tf.numLines;
        double h = tf.textHeight;
        // the exported image arrives at another size after the text was laid out: wider icons wrap more lines, taller ones
        // make taller lines, as a field laid out at that size from the start
        p.ExportedImageSize = (movie, name) => name == "icon" ? (200, 200) : null;
        var (big, _) = Log(30, 200);
        Assert.That(tf.numLines, Is.GreaterThan(lines));
        Assert.That(tf.textHeight, Is.GreaterThan(h));
        Assert.That(tf.numLines, Is.EqualTo(big.numLines));
        Assert.That(tf.textHeight, Is.EqualTo(big.textHeight));
        Assert.That(tf.maxScrollV, Is.EqualTo(big.maxScrollV));
        for (int i = 0; i < tf.numLines; i++) Assert.That(tf.getLineText(i), Is.EqualTo(big.getLineText(i)));
        // and back, and an append on the kept lines lays out as a whole new text
        p.ExportedImageSize = (movie, name) => name == "icon" ? (16, 16) : null;
        Assert.That(tf.numLines, Is.EqualTo(lines));
        Assert.That(tf.textHeight, Is.EqualTo(h));
        tf.AppendHtml("<br>" + Line(30));
        var (more, _) = Log(31);
        Assert.That(tf.numLines, Is.EqualTo(more.numLines));
        Assert.That(tf.textHeight, Is.EqualTo(more.textHeight));
        Assert.That(tf.maxScrollV, Is.EqualTo(more.maxScrollV));
    }

    const long MaxAskBytes = 64;
    const long MaxGrowthBytes = 250_000;
}
