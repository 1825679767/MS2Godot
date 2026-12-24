using Godot;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The texts of the phone windows, in the interface font at whole pixel sizes. A text is placed by what is seen of it: the outlines
/// of its first and last letter and the height of the capitals, not the box the font gives it. Main thread only.
/// </summary>
public sealed class PhoneInk(UiAssets assets, Func<string, double> shape) : IPhoneInk
{
    const string Face = "$Font_SD_Neo_1";
    /// <summary>The size the outlines are measured at: large enough that the grid of the font's points does not show.</summary>
    const int Measured = 512;
    const int MostLines = 2000;

    sealed class Line
    {
        public ShapedGlyphs.Glyph[] Glyphs;
        public double Left, Right, Top, Bottom;      // of the ink, from the line's start; y down
    }

    readonly Dictionary<(string Text, int Size), Line> lines = new();
    readonly Dictionary<(Rid Font, long Glyph), Rect2> outlines = new();
    double cap, drop;
    int revision = -1;

    void Follow()
    {
        if (revision == Settings.UiFontRevision && lines.Count < MostLines) return;
        if (revision != Settings.UiFontRevision) { outlines.Clear(); cap = 0; }
        revision = Settings.UiFontRevision;
        lines.Clear();
    }

    Line Of(string s, int size)
    {
        Follow();
        if (lines.TryGetValue((s, size), out var l)) return l;
        l = new Line();
        using var line = new TextLine();
        line.AddString(s, assets.FontFor(Face, false, 0, UiAssets.HalfSubpixel(size)), size);
        l.Glyphs = ShapedGlyphs.Read(TextServerManager.GetPrimaryInterface(), line.GetRid()).ToArray();
        double pen = 0;
        bool any = false;
        foreach (var g in l.Glyphs)
        {
            for (int r = 0; r < Math.Max(1, g.Repeat); r++, pen += g.Advance)
            {
                if (g.Index == 0) continue;
                var o = Outline(g.FontRid, g.Index);
                if (o.Size.X <= 0) continue;
                double k = size / (double)Measured, left = pen + g.Offset.X + o.Position.X * k, right = pen + g.Offset.X + o.End.X * k;
                if (!any || left < l.Left) l.Left = left;
                if (!any || right > l.Right) l.Right = right;
                double top = g.Offset.Y + o.Position.Y * k, bottom = g.Offset.Y + o.End.Y * k;
                if (!any || top < l.Top) l.Top = top;
                if (!any || bottom > l.Bottom) l.Bottom = bottom;
                any = true;
            }
        }
        if (!any) l.Right = pen;
        return lines[(s, size)] = l;
    }

    /// <summary>The box of a letter's outline at <see cref="Measured"/> pixels, from its place on the line; y down.</summary>
    Rect2 Outline(Rid font, long glyph)
    {
        if (outlines.TryGetValue((font, glyph), out var box)) return box;
        using var d = TextServerManager.GetPrimaryInterface().FontGetGlyphContours(font, Measured, glyph);
        if (d.TryGetValue("points", out var p) && d.TryGetValue("contours", out var c)) box = Bounds(p.AsVector3Array(), c.AsInt32Array());
        return outlines[(font, glyph)] = box;
    }

    /// <summary>The box of closed curves: points with the font format's marks (1 = on the curve, 2 = of a cubic curve, 0 = of a
    /// quadratic one, where two in a row have a point of the curve between them) and the last point of each curve.</summary>
    internal static Rect2 Bounds(Vector3[] pts, int[] ends)
    {
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        void Take(Vector2 v) { x0 = Math.Min(x0, v.X); y0 = Math.Min(y0, v.Y); x1 = Math.Max(x1, v.X); y1 = Math.Max(y1, v.Y); }
        static Vector2 At(Vector3 v) => new(v.X, v.Y);
        const int Steps = 12;
        int first = 0;
        foreach (int last in ends)
        {
            int n = last - first + 1;
            if (n >= 2 && last < pts.Length)
            {
                int start = first;
                while (start <= last && ((int)pts[start].Z & 1) == 0) start++;
                bool none = start > last;      // a curve without a point on it begins between two of its points
                if (none) start = first;
                var from = none ? (At(pts[first]) + At(pts[last])) / 2 : At(pts[start]);
                var end = from;
                Take(from);
                Vector3 P(int i) => pts[first + (start - first + i) % n];
                for (int i = none ? 0 : 1; i < n + (none ? 0 : 1);)
                {
                    var a = P(i);
                    if (((int)a.Z & 1) != 0) { from = At(a); Take(from); i++; continue; }
                    Vector2 c1 = At(a), to;
                    if (((int)a.Z & 2) != 0)
                    {
                        var c2 = At(P(i + 1));
                        to = At(P(i + 2));
                        for (int s = 1; s <= Steps; s++) Take(from.BezierInterpolate(c1, c2, to, s / (float)Steps));
                        i += 3;
                    }
                    else
                    {
                        bool closing = i + 1 >= n + (none ? 0 : 1);
                        var b = P(i + 1);
                        bool on = ((int)b.Z & 1) != 0;
                        to = closing ? end : on ? At(b) : (c1 + At(b)) / 2;
                        for (int s = 1; s <= Steps; s++) { float t = s / (float)Steps; Take(from.Lerp(c1, t).Lerp(c1.Lerp(to, t), t)); }
                        i += on && !closing ? 2 : 1;
                    }
                    from = to;
                }
            }
            first = last + 1;
        }
        return x1 < x0 ? default : new Rect2(x0, y0, x1 - x0, y1 - y0);
    }

    public double Cap(int size)
    {
        Capitals();
        return cap * size;
    }

    /// <summary>How far under the line of the text its capitals reach: the game's font sets them a little below it.</summary>
    public double Drop(int size)
    {
        Capitals();
        return drop * size;
    }

    void Capitals()
    {
        Follow();
        if (cap != 0) return;
        foreach (var g in Of("H", Measured).Glyphs)
            if (g.Index != 0)
            {
                var o = Outline(g.FontRid, g.Index);
                (cap, drop) = (o.Size.Y / Measured, (g.Offset.Y + o.End.Y) / Measured);
            }
        if (cap <= 0) (cap, drop) = (0.7, 0);
    }

    public (double Left, double Right) Ink(string text, int size)
    {
        if (string.IsNullOrEmpty(text)) return default;
        var l = Of(text, size);
        return (l.Left, l.Right);
    }

    public double Shape(string icon) => shape(icon);

    Vector2 Pen(in PhoneText t, Line l)
    {
        double ink = t.Align switch { PhoneAlign.Left => l.Left, PhoneAlign.Right => l.Right, _ => (l.Left + l.Right) / 2 };
        return new Vector2((float)Math.Round(t.X - ink), (float)Math.Round(t.Y + Cap(t.Size) / 2 - Drop(t.Size)));
    }

    /// <summary>The box the ink of a text fills where it is drawn, and the middle of its capitals.</summary>
    public (Rect2 Box, double Middle) Where(in PhoneText t)
    {
        if (string.IsNullOrEmpty(t.Text)) return default;
        var l = Of(t.Text, t.Size);
        var pen = Pen(t, l);
        return (new Rect2(pen.X + (float)l.Left, pen.Y + (float)l.Top, (float)(l.Right - l.Left), (float)(l.Bottom - l.Top)), pen.Y + Drop(t.Size) - Cap(t.Size) / 2);
    }

    /// <summary>Draws the text at its place moved by <paramref name="at"/>, its first letter and its line on whole pixels.</summary>
    public void Draw(Rid item, in PhoneText t, Vector2 at, float oversampling)
    {
        if (string.IsNullOrEmpty(t.Text)) return;
        var l = Of(t.Text, t.Size);
        var pen = at + Pen(t, l);
        var ts = TextServerManager.GetPrimaryInterface();
        if (t.Outline > 0) Glyphs(ts, item, l, t.Size, pen, new Color(0, 0, 0), t.Outline, oversampling);
        Glyphs(ts, item, l, t.Size, pen, PhoneArt.Rgb(t.Color), 0, oversampling);
    }

    static void Glyphs(TextServer ts, Rid item, Line l, int size, Vector2 pen, Color color, int outline, float oversampling)
    {
        foreach (var g in l.Glyphs)
            for (int r = 0; r < Math.Max(1, g.Repeat); r++, pen.X += g.Advance)
            {
                if (g.Index == 0) continue;
                if (outline > 0) ts.FontDrawGlyphOutline(g.FontRid, item, size, outline, pen + g.Offset, g.Index, color, oversampling);
                else ts.FontDrawGlyph(g.FontRid, item, size, pen + g.Offset, g.Index, color, oversampling);
            }
    }
}
