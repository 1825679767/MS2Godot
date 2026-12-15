using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// A word-wrapped field keeps the lines of its paragraphs for the next layout at the same width (see
/// <see cref="TextAppendLayoutTests"/>). A layout cut off part way (the host's text measure threw) must not leave lines of
/// the old width behind for a later layout at another width.
/// </summary>
public class TextLaidParagraphsTests
{
    Func<string, double, string, double> width;

    [SetUp]
    public void Measure() => width = TextMeasure.Width;

    [TearDown]
    public void Restore() => TextMeasure.Width = width;

    static AsTextField Field(string text, double w)
    {
        var rt = new Runtime();
        var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        var p = new Player(rt, layout);
        Runtime.Current = rt;
        var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        tf.multiline = true; tf.wordWrap = true; tf.width = w; tf.height = 400;
        p.Stage.addChild(tf);
        tf.text = text;
        return tf;
    }

    static string[] Lines(AsTextField tf) => Enumerable.Range(0, tf.numLines).Select(tf.getLineText).ToArray();

    [Test]
    public void ALayoutCutOffPartWayLeavesNoLinesOfTheOldWidth()
    {
        string text = string.Join(" ", Enumerable.Range(0, 30).Select(i => $"alpha{i}")) + "\r" + string.Join(" ", Enumerable.Range(0, 30).Select(i => $"beta{i}"));
        bool fail = true;
        TextMeasure.Width = (font, size, s) =>
        {
            if (fail && s.Contains("beta")) throw new InvalidOperationException("measure failed");
            return s.Length * 0.55 * size;
        };
        var tf = Field(text, 300);
        Assert.Throws<InvalidOperationException>(() => _ = tf.numLines, "the first paragraph is laid, the second throws");
        fail = false;
        tf.width = 180;
        var expected = Lines(Field(text, 180));
        Assert.That(Lines(tf), Is.EqualTo(expected), "the lines at the new width, none kept from the cut-off layout at the old one");
    }
}
