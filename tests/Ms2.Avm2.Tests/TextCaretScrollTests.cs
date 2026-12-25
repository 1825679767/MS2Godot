using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// A field scrolls to its caret whenever the caret is set (EditorKit::SetCursorPos sfr_gfx_07.cpp:74, ScrollToPosition :452): up and
/// down in a field of several lines, sideways in one that does not wrap (DocView::GetMaxHScrollValue sfr_render_03b.cpp:409).
/// </summary>
public class TextCaretScrollTests
{
    const uint End = 0x23, Home = 0x24, Left = 0x25, Up = 0x26, Down = 0x28;

    static (Player, AsTextField) Field(bool lines, double width = 200, string type = "input")
    {
        var rt = new Runtime();
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(),
            ["root"] = new JsonObject { ["frames"] = new JsonArray() },
        };
        var p = new Player(rt, layout);
        Runtime.Current = rt;
        var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        (tf.type, tf.multiline, tf.wordWrap, tf.width, tf.height) = (type, lines, lines, width, lines ? 100 : 20);
        p.Stage.addChild(tf);
        p.Focus = tf;
        return (p, tf);
    }

    static void Press(Player p, uint key, bool shift = false, bool ctrl = false)
    {
        p.Key(key, 0, true, shift, ctrl);
        p.Key(key, 0, false, shift, ctrl);
    }

    static int CaretLine(AsTextField tf)
    {
        int line = 0;
        while (line + 1 < tf.numLines && tf.getLineOffset(line + 1) <= tf.caretIndex) line++;
        return line + 1;
    }

    static void Shown(AsTextField tf, string what) => Assert.That(CaretLine(tf), Is.InRange(tf.scrollV, tf.bottomScrollV), what);

    // where the caret stands in the text rect
    static double CaretX(AsTextField tf) => TextMeasure.Width(tf.FontClass, tf.FontSize, tf.Text[..tf.caretIndex]) - tf.ScrolledX;

    [Test]
    public void TypedLinesStayInSight()
    {
        var (p, tf) = Field(true);
        for (int i = 0; i < 30; i++)
        {
            tf.TypeText("line " + i + "\r");
            Shown(tf, "after line " + i);
        }
        Assert.That(tf.bottomScrollV, Is.EqualTo(tf.numLines), "the line typed on is the last shown one");
        for (int i = 0; i < 30; i++) { Press(p, Up); Shown(tf, "up " + i); }
        Assert.That(tf.scrollV, Is.EqualTo(1));
        Press(p, End, ctrl: true);
        Shown(tf, "the end of the text");
        Press(p, Home, ctrl: true);
        Assert.That(tf.scrollV, Is.EqualTo(1));
        tf.setSelection(tf.Text.Length, tf.Text.Length);
        Shown(tf, "a script sets the caret");
    }

    [Test]
    public void AFieldScrolledAwayComesBackWhenItIsTypedInto()
    {
        var (_, tf) = Field(true);
        tf.TypeText(string.Join("\r", Enumerable.Repeat("words", 30)));
        tf.scrollV = 1;
        Assert.That(tf.scrollV, Is.EqualTo(1), "the wheel moves the text away from the caret");
        tf.TypeText("x");
        Shown(tf, "typed");
        tf.scrollV = 1;
        tf.Backspace();
        Shown(tf, "backspace");
        tf.scrollV = 1;
        var board = new Board { Text = "a\rb" };
        tf.Paste(board);
        Shown(tf, "pasted");
    }

    sealed class Board : ITextClipboard
    {
        public string Text = "";
        public string GetText() => Text;
        public void SetText(string text) => Text = text;
    }

    [Test]
    public void ALongLineMovesSideways()
    {
        var (p, tf) = Field(false);
        double room = tf.Box.W - 4;
        for (int i = 0; i < 80; i++)
        {
            tf.TypeText("m");
            Assert.That(CaretX(tf), Is.InRange(0, room), "letter " + i);
        }
        Assert.That(tf.ScrolledX, Is.GreaterThan(0));
        Press(p, Home);
        Assert.That(tf.ScrolledX, Is.Zero);
        Press(p, End);
        Assert.That(tf.scrollH, Is.EqualTo(tf.maxScrollH), "the last letter with the room beside it");
        Assert.That(room - CaretX(tf), Is.EqualTo(60).Within(0.1), "GFX_EDIT_HSCROLL_DELTA");
        double before = tf.ScrolledX;
        Press(p, Left);
        Assert.That(tf.ScrolledX, Is.EqualTo(before), "a caret in sight moves nothing");
        for (int i = 0; i < 80; i++)
        {
            Press(p, Left);
            Assert.That(CaretX(tf), Is.InRange(0, room), "left " + i);
        }
        Assert.That(tf.ScrolledX, Is.Zero);
        Press(p, End);
        Assert.That(CaretX(tf), Is.InRange(0, room), "the end");
        tf.text = "short";
        Assert.That(tf.ScrolledX, Is.Zero, "a shorter text takes it back");
    }

    [Test]
    public void AShortLineAndAWrappedOneNeverMoveSideways()
    {
        var (_, line) = Field(false);
        line.TypeText("mm");
        Assert.That((line.ScrolledX, line.maxScrollH), Is.EqualTo((0d, 0)));
        var (_, letter) = Field(true);
        letter.TypeText(new string('m', 200));
        Assert.That((letter.ScrolledX, letter.maxScrollH), Is.EqualTo((0d, 0)));
    }

    [Test]
    public void APressFindsTheLetterThatIsShownThere()
    {
        var (_, tf) = Field(false);
        tf.TypeText(new string('m', 80));
        double m = TextMeasure.Width(tf.FontClass, tf.FontSize, "m");
        int at = (int)(tf.ScrolledX / m) + 3;
        double x = tf.Box.X + 2 + at * m - tf.ScrolledX;
        Assert.That(tf.CursorPosAtPoint(x, tf.Box.Y + 5), Is.EqualTo(at));
    }

    [Test]
    public void AComposedTextStaysInSight()
    {
        var (_, tf) = Field(true);
        tf.TypeText(string.Join("\r", Enumerable.Repeat("a", tf.bottomScrollV)));
        while (tf.maxScrollV == 1) tf.TypeText("\ra");
        tf.scrollV = 1;
        // the method's text opens a line the field does not have yet
        string text = tf.Text + new string('m', 100);
        var lines = tf.Compose(text, text.Length);
        Assert.That(lines.Count, Is.GreaterThan(tf.numLines));
        Assert.That(tf.bottomScrollV, Is.EqualTo(lines.Count));
        tf.EndCompose();
        Assert.That(tf.bottomScrollV, Is.EqualTo(tf.numLines));
        Assert.That(tf.scrollV, Is.EqualTo(tf.maxScrollV));
    }

    [Test]
    public void AFieldNobodyTypesIntoStays()
    {
        var (_, tf) = Field(true, type: "dynamic");
        tf.selectable = false;
        tf.text = string.Join("\r", Enumerable.Repeat("words", 30));
        tf.setSelection(tf.Text.Length, tf.Text.Length);
        Assert.That(tf.scrollV, Is.EqualTo(1));
    }

    [Test]
    public void LinesOfAnotherTextKeepTheirPlaces()
    {
        var (_, tf) = Field(true);
        foreach (string text in new[] { "one\rtwo", "one\r\ntwo", "one\ntwo", "a long line that wraps in this field for sure, twice even\rend" })
        {
            var lines = tf.LinesOf(text);
            Assert.That(lines, Has.Count.GreaterThan(1), text);
            foreach (var (line, start) in lines) Assert.That(text.AsSpan(start, line.Length).ToString(), Is.EqualTo(line));
        }
    }
}
