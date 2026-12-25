using System.Collections.Generic;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2Godot.Ui;

/// <summary>
/// The blinking text cursor of the focused input field, as Scaleform's EditorKit draws it (SF 4.1.8,
/// src/ms2/scaleform/gfx/sfr_gfx_07.cpp). It is drawn in the field's holder, in field units, so it takes the field's
/// matrix, visibility and colour transform as the field's text does.
/// <list type="bullet">
/// <item>Blink (EditorKit::Advance): while the field has the cursor, the blink flips once more than 0.5 s has passed since
/// the last flip, unless the timer is blocked; the block lasts one period.</item>
/// <item>ResetBlink: shown and the timer restarted when the cursor moves (EditorKit::SetCursorPos, ResetBlink(true)); shown,
/// restarted and the next flip skipped when the field gets the focus (TextField::OnFocus, sfr_gfx_03e.cpp:1124,
/// ResetBlink(true, true)).</item>
/// <item>Box (CalcCursorRectInLineBuffer, AddDrawCursorInfo): x is the line's x plus the advances of the glyphs before the
/// cursor, y the line's top and the height the line's (ascent plus descent, no leading); moved by the scroll into the
/// text rect (the field less its 2 px gutter), cut at the text rect's bottom when the line is shown, drawn 1 px wide and
/// only when the text rect holds it.</item>
/// <item>Colour: the default text format's colour when it is set, else opaque black (CursorColor's 0xFF000000); over a
/// highlight with a text colour (the selection, TextNode.SetSelection), that colour (the highlighter's at the cursor
/// position).</item>
/// <item>Only an editable field (not read-only) that has the focus draws it.</item>
/// </list>
/// </summary>
public partial class TextCaret : Node2D
{
    AsTextField field;
    int pos = -1, version = -1, imeVersion;
    int compStart, compEnd, compCaret, clauseStart, clauseEnd;
    string compText;
    List<(string Line, int Start)> compLines;
    bool blink, lastBlink, blocked;
    double timer;
    Rect2? box;
    Rect2? compLine, clauseLine;
    Color color;

    public TextCaret() { Name = "Caret"; }

    /// <summary>Window-space caret rectangle for OS IME candidate window positioning, false when no caret box is visible.</summary>
    public bool TryGetScreenRect(out Rect2 rect)
    {
        if (field == null || box is not Rect2 b || !IsInsideTree()) { rect = default; return false; }
        var xf = GetViewport().GetFinalTransform() * GetGlobalTransformWithCanvas();
        var p0 = xf * b.Position;
        var p1 = xf * b.End;
        rect = new Rect2(MathF.Min(p0.X, p1.X), MathF.Min(p0.Y, p1.Y), MathF.Abs(p1.X - p0.X), MathF.Abs(p1.Y - p0.Y));
        return true;
    }

    /// <summary>Follows the movie's focus: the field that has it (when it is an input field drawn under
    /// <paramref name="holder"/>), its cursor moves, any active OS IME composition underline, and the blink;
    /// <paramref name="delta"/> is the time since the last call.</summary>
    public void Update(AsTextField focused, Node2D holder, Node2D content, double delta, Ms2.Ui.ImeComposition comp = null)
    {
        if (focused != null && (focused.type != "input" || holder == null)) focused = null;
        if (focused != field)
        {
            field?.EndCompose();
            field = focused;
            if (field != null) ResetBlink(true, true);
            pos = field?.caretIndex ?? -1;
            version = field?.Version ?? -1;
            imeVersion = 0;
            compStart = compEnd = compCaret = clauseStart = clauseEnd = 0;
            compText = null;
            compLines = null;
        }
        if (field == null)
        {
            GetParent()?.RemoveChild(this);
            return;
        }
        if (GetParent() != holder) { GetParent()?.RemoveChild(this); holder.AddChild(this); }
        if (GetIndex() != holder.GetChildCount() - 1) holder.MoveChild(this, -1);
        int cv = comp is { Active: true } ? comp.Version : 0;
        if (field.caretIndex != pos || field.Version != version || cv != imeVersion)
        {
            if (field.caretIndex != pos || cv != imeVersion) ResetBlink(true, false);
            pos = field.caretIndex;
            version = field.Version;
            imeVersion = cv;
            if (cv != 0)
            {
                compText = comp.Compose(field.Text, field.SelBegin, field.SelEnd, out compStart, out compEnd, out compCaret, out clauseStart, out clauseEnd);
                compLines = field.Compose(compText, compCaret);
            }
            else
            {
                if (compLines != null) field.EndCompose();
                compText = null;
                compLines = null;
                compStart = compEnd = compCaret = clauseStart = clauseEnd = 0;
            }
        }
        Advance(delta);
        var node = (content as FieldText)?.Node;
        int at = cv != 0 ? compCaret : field.caretIndex;
        int textLen = cv != 0 ? (node?.Source?.Length ?? compText?.Length ?? (field.Text.Length + (compEnd - compStart))) : field.Text.Length;
        var b = Box(field, node, at, textLen, compLines);
        Rect2? ul = null, cl = null;
        if (cv != 0 && compEnd > compStart)
        {
            ul = UnderlineRect(field, node, compStart, compEnd, textLen, 1f, compLines);
            if (clauseEnd > clauseStart) cl = UnderlineRect(field, node, clauseStart, clauseEnd, textLen, 2f, compLines);
        }
        var c = node != null && cv == 0 && node.SelectedUtf16(field.caretIndex) ? node.SelectionText
            : content is FieldNode own && cv == 0 && own.Selected(field.caretIndex) ? As3View.SelectionText : Color(field);
        bool vis = ul.HasValue || blink;
        bool drawChanged = b != box || ul != compLine || cl != clauseLine || c != color || (ul.HasValue && blink != lastBlink);
        if (drawChanged || Visible != vis)
        {
            box = b; compLine = ul; clauseLine = cl; color = c; lastBlink = blink; Visible = vis;
            QueueRedraw();
        }
    }

    void ResetBlink(bool state, bool block)
    {
        blink = state;
        timer = 0;
        if (block) blocked = true;
    }

    void Advance(double delta)
    {
        if (timer + delta > 0.5)
        {
            if (!blocked) blink = !blink;
            timer = 0;
            blocked = false;
        }
        else timer += delta;
    }

    static Color Color(AsTextField tf)
    {
        uint c = tf.Format?.color is { } v && !Rt.IsNullish(v) ? 0xff000000 | Rt.ToUint32(v) : 0xff000000;
        return new Color(((c >> 16) & 255) / 255f, ((c >> 8) & 255) / 255f, (c & 255) / 255f, (c >> 24) / 255f);
    }

    /// <summary>The cursor box in field units, null when the text rect does not hold it.</summary>
    Rect2? Box(AsTextField tf, TextNode node, int caretAt, int textLen, List<(string Line, int Start)> composedLines)
    {
        var text = new Rect2((float)tf.Box.X + 2, (float)tf.Box.Y + 2, (float)tf.Box.W - 4, (float)tf.Box.H - 4);
        int at = Math.Clamp(caretAt, 0, Math.Max(0, textLen));
        float lineH = (float)TextMeasure.LineHeight(tf.FontClass, tf.FontSize, tf.Leading);
        float height = (float)TextMeasure.LineHeight(tf.FontClass, tf.FontSize, 0);
        int line; float x;
        if (node != null) (line, x) = LabelCursor(node, at);
        else (line, x) = MeasuredCursor(tf, at, text, composedLines);
        float y = (float)tf.FirstLineTop(Math.Max(1, tf.numLines)) + (line - (tf.scrollV - 1)) * lineH;
        var r = new Rect2(x, y, 0, height);
        bool shown = line >= tf.scrollV - 1 && line <= tf.bottomScrollV - 1;
        if (r.End.Y > text.End.Y && shown) r = new Rect2(r.Position, 0, text.End.Y - r.Position.Y);
        // RectF::Contains with the zero-width box (x2 = x1 until it is drawn)
        if (r.Position.X < text.Position.X || r.Position.X > text.End.X || r.Position.Y < text.Position.Y || r.End.Y > text.End.Y) return null;
        return new Rect2(r.Position, 1, r.Size.Y);
    }

    /// <summary>Inline IME composition underline rect for [<paramref name="start"/>, <paramref name="end"/>) in field units.</summary>
    Rect2? UnderlineRect(AsTextField tf, TextNode node, int start, int end, int textLen, float thickness, List<(string Line, int Start)> composedLines)
    {
        var text = new Rect2((float)tf.Box.X + 2, (float)tf.Box.Y + 2, (float)tf.Box.W - 4, (float)tf.Box.H - 4);
        int a = Math.Clamp(start, 0, Math.Max(0, textLen));
        int b = Math.Clamp(end, a, Math.Max(0, textLen));
        if (b <= a) return null;
        float lineH = (float)TextMeasure.LineHeight(tf.FontClass, tf.FontSize, tf.Leading);
        float height = (float)TextMeasure.LineHeight(tf.FontClass, tf.FontSize, 0);
        int line0, line1; float x0, x1;
        if (node != null) { (line0, x0) = LabelCursor(node, a); (line1, x1) = LabelCursor(node, b); }
        else { (line0, x0) = MeasuredCursor(tf, a, text, composedLines); (line1, x1) = MeasuredCursor(tf, b, text, composedLines); }
        float y = (float)tf.FirstLineTop(Math.Max(1, tf.numLines)) + (line0 - (tf.scrollV - 1)) * lineH + height - thickness;
        if (line1 != line0) x1 = text.End.X;
        float left = MathF.Max(text.Position.X, MathF.Min(x0, x1));
        float right = MathF.Min(text.End.X, MathF.Max(x0, x1));
        if (right <= left || y < text.Position.Y || y > text.End.Y) return null;
        return new Rect2(left, y, right - left, thickness);
    }

    /// <summary>
    /// The cursor's line and x in field units from the label the field is drawn with: the pen of the first glyph at or past
    /// the cursor on its line (the sum of the advances before it), the end of the last glyph past the line's text, the line's
    /// own x on an empty line; mapped through the label's transforms as the glyphs are drawn.
    /// </summary>
    (int Line, float X) LabelCursor(TextNode node, int at)
    {
        var label = node.Label;
        var lines = node.Layout();
        float lx;
        int li = 0;
        if (lines.Count == 0)
            lx = label.HorizontalAlignment switch
            {
                HorizontalAlignment.Center => (int)label.Size.X / 2,
                HorizontalAlignment.Right => (int)label.Size.X,
                _ => 0,
            };
        else
        {
            li = lines.FindIndex(l => at >= l.Start && at < l.End);
            if (li < 0) li = at < lines[0].Start ? 0 : lines.Count - 1;
            var line = lines[li];
            lx = line.LabelX + line.Dx;
            float pen = 0;
            bool found = false;
            foreach (var g in line.Shaped)
            {
                if (g.Index >= at) { pen = g.Pen; found = true; break; }
                pen = g.Pen + g.Advance * g.Repeat;
            }
            if (found || line.Shaped.Length > 0) lx += pen;
        }
        var global = label.GetGlobalTransform() * new Vector2(lx, 0);
        return (li, (GetParent<Node2D>().GetGlobalTransform().AffineInverse() * global).X);
    }

    /// <summary>The cursor's line and x for a field drawn from the runtime's lines (FieldNode): the measured width of the
    /// line's text before the cursor from where FieldNode puts the line.</summary>
    internal static (int Line, float X) MeasuredCursor(AsTextField tf, int at, Rect2 text, List<(string Line, int Start)> composedLines)
    {
        var (fittedLines, fit) = tf.Fitted();
        int count = composedLines?.Count ?? fittedLines.Count;
        double size = tf.FontSize * fit;
        // the lines come without the break that ends them: each knows where it starts
        int StartOf(int line) => composedLines != null ? composedLines[line].Start : line > 0 ? tf.getLineOffset(line) : 0;
        int li = 0;
        while (li < count - 1 && StartOf(li + 1) is var next && next >= 0 && next <= at) li++;
        int start = StartOf(li);
        string s = composedLines != null ? composedLines[li].Line : count > 0 ? fittedLines[li] : "";
        double w = TextMeasure.Width(tf.FontClass, size, s), before = TextMeasure.Width(tf.FontClass, size, s[..Math.Clamp(at - start, 0, s.Length)]);
        double x = text.Position.X + tf.AlignOffset(w) - tf.ScrolledX;              // the align and the format's margins, as FieldNode draws the line
        return (li, (float)(x + before));
    }

    public override void _Draw()
    {
        if (compLine is Rect2 ul) DrawRect(ul, color);
        if (clauseLine is Rect2 cl) DrawRect(cl, color);
        if (blink && box is Rect2 r) DrawRect(r, color);
    }
}
