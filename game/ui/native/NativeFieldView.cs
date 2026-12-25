using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// Draws a <see cref="NativeTextField"/> into canvas items of its window: the text cut at its room, the selection (white on
/// black, as Scaleform's highlighter shows it in a focused field), the line under what is being composed with a thicker one
/// under its chosen clause, and the blinking caret. The window draws the field's frame, gives the place and calls
/// <see cref="Frame"/> once a frame while it is shown; nothing is drawn or allocated there while nothing changed.
/// <para>The caret blinks as <see cref="TextCaret"/> does. The input method's window is put under it.</para>
/// </summary>
public sealed class NativeFieldView
{
    const double BlinkSeconds = 0.5;
    static readonly Color SelectionBack = Colors.Black, SelectionText = Colors.White;

    readonly CanvasItem on;
    readonly TextPainter text;
    readonly DrawLayer line, marks, caret;

    public NativeTextField Field { get; }

    PaintStyle style;
    Rect2 place;
    float lineHeight;
    string hint;
    Color hintColor;
    bool redraw = true, lit, held, shown, focused;
    const float HintRim = 2;   // what stays free behind a hint made smaller
    double timer;
    int caretVersion = -1;

    /// <param name="on">The node the window is drawn on: its transform places the input method's window.</param>
    public NativeFieldView(CanvasItem on, Rid parent, int index, TextPainter text, NativeTextField field)
    {
        (this.on, this.text, Field) = (on, text, field);
        line = new DrawLayer(parent, index);
        marks = new DrawLayer(parent, index + 1);
        caret = new DrawLayer(parent, index + 2);
        RenderingServer.CanvasItemSetVisible(caret.Id, false);   // until the field has the focus
        field.Pens = s => text.Pens(style, s);
    }

    /// <summary>
    /// Where the text stands: <paramref name="field"/> is the box a movie's field of this style would have, whose text starts
    /// 2 units inside. <paramref name="lineHeight"/> is the font's line at the style's size.
    /// </summary>
    public void Place(PaintStyle style, Rect2 field, float lineHeight)
    {
        if (this.style == style && place == field && this.lineHeight == lineHeight) return;
        (this.style, place, this.lineHeight) = (style, field, lineHeight);
        Field.Room = TextPainter.TextRect(field, Vector2.One).Size.X;
        Again();
    }

    /// <summary>What an empty field says, or null.</summary>
    public void Hint(string text, Color color)
    {
        if (hint == text && hintColor == color) return;
        (hint, hintColor, redraw) = (text, color, true);
    }

    /// <summary>The font, its size or the raster scale changed.</summary>
    public void Again() { Field.Remeasure(); redraw = true; }

    /// <summary>The room's left edge in the window, which the field's own mouse places start from.</summary>
    public float Left => place.Position.X + 2;

    /// <summary>Once a frame. True when the text or the focus changed.</summary>
    public bool Frame(double delta)
    {
        if (style == null) return false;
        bool changed = Field.Update(As3View.CompositionOf(Field.Field));
        bool focus = Field.Focused;
        if (focus != focused)
        {
            focused = focus;
            if (focus) (lit, timer, held) = (true, 0, true);      // the first flip after the focus is skipped
        }
        if (Field.CaretVersion != caretVersion) { caretVersion = Field.CaretVersion; (lit, timer) = (true, 0); }
        else if (focus && (timer += delta) > BlinkSeconds) { timer = 0; if (!held) lit = !lit; held = false; }
        if (changed || redraw) Draw();
        bool see = focus && lit;
        if (see != shown) { shown = see; RenderingServer.CanvasItemSetVisible(caret.Id, see); }
        if (focus) As3View.CaretShown(Field.Field, on, CaretRect);
        return changed;
    }

    Rect2 CaretRect => new(Left + (float)Field.CaretX, place.Position.Y + 2, (float)NativeTextField.CaretWidth, lineHeight);

    void Draw()
    {
        redraw = false;
        line.Clear(); marks.Clear(); caret.Clear();
        var room = TextPainter.TextRect(place, Vector2.One);
        if (Field.Empty)
        {
            if (!string.IsNullOrEmpty(hint))
            {
                // a hint wider than the field is made smaller, halfway down the line: nobody can move it to read its end
                float width = text.WholeWidth(style, hint), size = width > room.Size.X ? (room.Size.X - HintRim) / width : 1;
                text.Draw(line.Cut(room), size < 1 ? style.Sized(style.Grown * size) : style, hint, new Rect2(place.Position + new Vector2(0, lineHeight * (1 - size) / 2), place.Size),
                    Vector2.Zero, Vector2.One, hintColor, line.Pages);
            }
        }
        else
        {
            // a box as wide as the text at its place, so that it is neither moved nor made smaller
            var box = new Rect2(place.Position + new Vector2((float)Field.Start, 0), new Vector2(text.Width(style, Field.Shown) + 6, place.Size.Y));
            // each part in its colour and nothing twice: a second drawing would thicken the letters' edges
            double done = 0;
            for (int i = 0; i < Field.ColorCount; i++)
            {
                var (left, right, rgb) = Field.ColorAt(i);
                if (right <= left) continue;
                Part(done, left, style.Color);
                Part(left, right, Color.Color8((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
                done = right;
            }
            Part(done, room.Size.X, style.Color);

            void Part(double left, double right, Color color)
            {
                if (right <= left) return;
                var part = new Rect2(room.Position.X + (float)left, room.Position.Y, (float)(right - left), room.Size.Y);
                text.Draw(line.Cut(part), style, Field.Shown, box, Vector2.Zero, Vector2.One, color, line.Pages);
            }

            var (from, to) = Field.SelectedAt;
            if (to > from)
            {
                var back = new Rect2(room.Position.X + (float)from, room.Position.Y, (float)(to - from), Math.Min(lineHeight, room.Size.Y));
                var cut = line.Cut(back);
                RenderingServer.CanvasItemAddRect(cut, back, SelectionBack);
                text.Draw(cut, style, Field.Shown, box, Vector2.Zero, Vector2.One, SelectionText, line.Pages);
            }
        }
        Under(Field.Composed, 1);
        Under(Field.Clause, 2);
        RenderingServer.CanvasItemAddRect(caret.Id, CaretRect, style.Color);
        TextPainter.End();
    }

    void Under((double Left, double Right) at, float thick)
    {
        if (at.Right <= at.Left) return;
        RenderingServer.CanvasItemAddRect(marks.Id, new Rect2(Left + (float)at.Left, place.Position.Y + 2 + lineHeight - thick, (float)(at.Right - at.Left), thick), style.Color);
    }

    public void Free() { line.Free(); marks.Free(); caret.Free(); }
}
