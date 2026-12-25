namespace Ms2.Ui.Phone;

/// <summary>
/// Makes the parts of the phone windows. A label and its picture stand in the middle of their button as one group, measured by what
/// is seen of them: a text by its capitals and its ink, a picture by its visible pixels. A label that is too long is broken into two
/// lines, then made smaller, and only at the smallest size cut.
/// </summary>
public sealed class PhoneKit
{
    public const uint Ink = 0x2b2b2b, White = 0xffffff, OnCell = 0xe8ecf0, InField = 0xaeb6c0, OffInk = 0x8d9299,
        Gold = 0xffd98a, Good = 0x7be04a, Bad = 0xff7a6e, Quiet = 0xa0a8b4, Yellow = 0xffd200;

    public readonly PhoneMetrics M;
    public readonly IPhoneInk Font;

    public PhoneKit(PhoneMetrics metrics, IPhoneInk font) => (M, Font) = (metrics, font);

    static int Round(double v) => (int)Math.Floor(v + 0.5);
    public double Width(string s, int size) { var (l, r) = Font.Ink(s, size); return r - l; }

    // ---- labels

    /// <summary>The lines a label takes in a room of this size, and the text size it needs for that.</summary>
    public (string[] Lines, int Size) Fit(string label, int size, double width, double height, int most = 2)
    {
        string[] given = label.Split('\n');
        int smallest = Math.Min(size, M.Least);
        for (int s = size; ; s = Math.Max(smallest, s - Math.Max(1, s / 16)))
        {
            if (Holds(given, s, width, height)) return (given, s);
            if (given.Length == 1 && most > 1 && Halves(label, s) is { } two && Holds(two, s, width, height)) return (two, s);
            if (s > smallest) continue;
            string one = label.Replace('\n', ' ');
            // two lines keep more of the words than one
            return (most > 1 && Font.Cap(s) + LinePitch(s) <= height && Halves(one, s) is { } cut
                ? new[] { Cut(cut[0], s, width), Cut(cut[1], s, width) } : new[] { Cut(one, s, width) }, s);
        }
    }

    bool Holds(string[] lines, int size, double width, double height)
    {
        if (Font.Cap(size) + (lines.Length - 1) * LinePitch(size) > height) return false;
        foreach (var l in lines) if (Width(l, size) > width) return false;
        return true;
    }

    /// <summary>Whether a row of this width has room for the words of all its buttons.</summary>
    public bool RowHolds(IReadOnlyList<Cell> cells, double width)
    {
        double each = (width + M.Gap) / cells.Count - M.Gap - 2 * M.TextMargin;
        foreach (var c in cells) if (!Holds(new[] { c.Label }, M.Least, each, M.Button) && !(Halves(c.Label, M.Least) is { } two && Holds(two, M.Least, each, M.Button))) return false;
        return true;
    }

    /// <summary>Two lines as even as the words allow.</summary>
    string[] Halves(string label, int size)
    {
        string[] best = null;
        double widest = double.MaxValue;
        for (int i = label.IndexOf(' '); i > 0; i = label.IndexOf(' ', i + 1))
        {
            string a = label[..i], b = label[(i + 1)..];
            if (b.Length == 0) break;
            double w = Math.Max(Width(a, size), Width(b, size));
            if (w < widest) (widest, best) = (w, new[] { a, b });
        }
        return best;
    }

    /// <summary>A text as much of which is left as the room allows.</summary>
    /// <param name="tail">What stands behind the text and is never cut.</param>
    public string Cut(string s, int size, double width, string tail = "")
    {
        if (Width(s + tail, size) <= width) return s + tail;
        int low = 0, high = s.Length;
        while (low < high)
        {
            int mid = (low + high + 1) / 2;
            if (Width(s[..mid].TrimEnd() + "\u2026" + tail, size) <= width) low = mid; else high = mid - 1;
        }
        if (low > 0 && char.IsHighSurrogate(s[low - 1])) low--;
        return s[..low].TrimEnd() + "\u2026" + tail;
    }

    public static int LinePitch(int size) => Round(size * 1.18);

    // ---- buttons

    /// <summary>Puts a label and a picture into the middle of a part: side by side, or the label under the picture.</summary>
    /// <param name="room">The width the group may take, 0 = the part's less its margins.</param>
    public PhonePart Face(PhonePart p, string label, int size, uint color, string icon = null, int iconHeight = 0, bool column = false, uint iconColor = White,
        int room = 0, PhoneRect? within = null)
    {
        p.Texts.Clear(); p.Icons.Clear();
        p.Label = label;
        p.LabelSize = 0;
        var box = within ?? p.Box;
        double width = room > 0 ? room : box.W - 2 * M.TextMargin, height = box.H - 2 * M.TextMargin;
        double shape = icon == null ? 0 : Font.Shape(icon);
        int iw = 0, ih = 0;
        if (shape > 0)
        {
            ih = iconHeight > 0 ? iconHeight : M.S(44);
            iw = Math.Max(1, Round(ih * shape));
            if (iw > width) { ih = Math.Max(1, Round(ih * width / iw)); iw = (int)width; }
        }
        if (string.IsNullOrEmpty(label))
        {
            if (iw > 0) p.Icons.Add(new PhoneIcon(icon, new PhoneRect(box.X + Round((box.W - iw) / 2.0), box.Y + Round((box.H - ih) / 2.0), iw, ih), iconColor));
            return p;
        }
        int gap = iw == 0 ? 0 : column ? M.S(20) : M.Gap;
        var (lines, s) = Fit(label, size, column || iw == 0 ? width : width - iw - gap, column && iw > 0 ? height - ih - gap : height);
        p.LabelSize = s;
        double cap = Font.Cap(s), block = cap + (lines.Length - 1) * LinePitch(s);
        if (iw == 0 || column)
        {
            double top = box.Y + (box.H - (iw > 0 ? ih + gap + block : block)) / 2;
            if (iw > 0)
            {
                p.Icons.Add(new PhoneIcon(icon, new PhoneRect(box.X + Round((box.W - iw) / 2.0), Round(top), iw, ih), iconColor));
                top = Round(top) + ih + gap;
            }
            Lines(p, lines, s, color, box.X + Round(box.W / 2.0), top + cap / 2, PhoneAlign.Middle);
        }
        else
        {
            double tw = 0;
            foreach (var l in lines) tw = Math.Max(tw, Width(l, s));
            int x = box.X + Round((box.W - iw - gap - tw) / 2);
            p.Icons.Add(new PhoneIcon(icon, new PhoneRect(x, box.Y + Round((box.H - ih) / 2.0), iw, ih), iconColor));
            Lines(p, lines, s, color, x + iw + gap, box.Y + (box.H - block) / 2 + cap / 2, PhoneAlign.Left);
        }
        return p;
    }

    static void Lines(PhonePart p, string[] lines, int size, uint color, int x, double middle, PhoneAlign align)
    {
        for (int i = 0; i < lines.Length; i++) p.Texts.Add(new PhoneText(lines[i], size, color, x, Round(middle + i * LinePitch(size)), align));
    }

    static uint InkOn(PhoneLook look) => look switch
    {
        PhoneLook.Cell => OnCell, PhoneLook.Field => InField, PhoneLook.Off => OffInk, _ => Ink,
    };

    /// <summary>A button. <paramref name="why"/>: it cannot be used now, for this reason.</summary>
    public PhonePart Button(string name, PhoneRect box, string label, Action tap, PhoneLook look = PhoneLook.Grey, string why = null, int size = 0,
        string icon = null, int iconHeight = 0, bool column = false, string row = null, PhoneKind kind = PhoneKind.Button)
    {
        if (why != null) look = PhoneLook.Off;
        var p = new PhonePart { Name = name, Kind = kind, Look = look, Box = box, Tap = tap ?? Nothing, Why = why, Row = row };
        return Face(p, label, size > 0 ? size : M.Small, InkOn(look), icon, iconHeight, column, look == PhoneLook.Off || IsShape(icon) ? InkOn(look) : White);
    }

    /// <summary>A picture of which only the shape is wanted has its label's colour; any other one keeps its own, unless its button is off.</summary>
    static bool IsShape(string icon) => icon != null && (icon.IndexOf('#') is var movie && movie < 0 || icon.IndexOf(':', movie) >= 0 && !icon.EndsWith(":all", StringComparison.Ordinal) && !icon.EndsWith(":still", StringComparison.Ordinal));

    static readonly Action Nothing = () => { };

    /// <summary>What a button of a row is made of.</summary>
    public readonly record struct Cell(string Name, string Label, Action Tap, string Why = null, string Icon = null, PhoneLook Look = PhoneLook.Grey,
        bool Lined = false, string Key = null, bool Again = false, Action Hold = null);

    /// <summary>The contents of buttons one over the other begin at the same place, the widest one in the middle of its button: their
    /// boxes to tick stand in a column.</summary>
    public static void LineUp(IReadOnlyList<PhonePart> buttons)
    {
        int left = int.MaxValue;
        foreach (var p in buttons) if (p.Icons.Count > 0) left = Math.Min(left, p.Icons[0].Box.X - p.Box.X);
        foreach (var p in buttons)
        {
            if (p.Icons.Count == 0) continue;
            int by = left - (p.Icons[0].Box.X - p.Box.X);
            for (int i = 0; i < p.Icons.Count; i++) p.Icons[i] = p.Icons[i] with { Box = p.Icons[i].Box.Moved(by, 0) };
            for (int i = 0; i < p.Texts.Count; i++) p.Texts[i] = p.Texts[i] with { X = p.Texts[i].X + by };
            p.Lined = true;
        }
    }

    /// <summary>Buttons side by side over a width, with gaps between them; the first and the last touch the ends.</summary>
    public void ButtonRow(List<PhonePart> into, string row, PhoneRect box, IReadOnlyList<Cell> cells, int size, int iconHeight = 0, bool column = false) =>
        Spread(into, row, box, cells, size, iconHeight, column, M.Gap, PhoneKind.Button, -1);

    /// <summary>The tabs of an area: cells side by side in one dark bar, the open one yellow.</summary>
    public void TabRow(List<PhonePart> into, string row, PhoneRect box, IReadOnlyList<Cell> cells, int active, int size) =>
        Spread(into, row, box, cells, size, 0, false, M.CellGap, PhoneKind.Tab, active);

    /// <summary>Where a tab of <see cref="TabRow"/> begins, for what stands over it.</summary>
    public int TabLeft(PhoneRect box, int tabs, int tab) => box.X + Round(tab * (double)(box.W + M.CellGap) / tabs);

    void Spread(List<PhonePart> into, string row, PhoneRect box, IReadOnlyList<Cell> cells, int size, int iconHeight, bool column, int gap, PhoneKind kind, int active)
    {
        int n = cells.Count, first = into.Count, least = size;
        for (int round = 0; round < 2; round++)
        {
            into.RemoveRange(first, into.Count - first);
            int seen = least;
            for (int i = 0; i < n; i++)
            {
                int a = Round(i * (double)(box.W + gap) / n), b = Round((i + 1) * (double)(box.W + gap) / n) - gap;
                var c = cells[i];
                var look = kind == PhoneKind.Tab ? i == active ? PhoneLook.CellOn : PhoneLook.Cell : c.Look;
                var p = Button(c.Name, new PhoneRect(box.X + a, box.Y, b - a, box.H), c.Label, c.Tap, look, c.Why, least, c.Icon, iconHeight, column, row, kind);
                (p.Key, p.Again, p.Hold) = (c.Key, c.Again, c.Hold);
                into.Add(p);
                if (p.LabelSize > 0) seen = Math.Min(seen, p.LabelSize);
            }
            if (seen == least) break;
            least = seen;
        }
    }

    /// <summary>The categories at a window's edge: cells one over the other that fill the column. When they are more than fit, only
    /// whole ones show, they swipe, and a last cell goes on to the next ones and from the end back to the first.</summary>
    public void Column(PhoneArea a, string row, PhoneRect view, int pitch, IReadOnlyList<Cell> cells, int active)
    {
        var list = a.List;
        int icon = M.S(104), size = M.Small, whole = cells.Count;
        list.Row = pitch;
        if (cells.Count * pitch - M.RowGap > view.H)
        {
            whole = Math.Max(1, (view.H - M.Tap) / pitch);
            int next = view.Y + whole * pitch, high = M.S(40), wide = Round(high * Shape(Next));
            var p = new PhonePart { Name = row + " next", Kind = PhoneKind.Button, Look = PhoneLook.Cell, Box = new PhoneRect(view.X, next, view.W, view.Bottom - next) };
            p.Icons.Add(new PhoneIcon(Next, new PhoneRect(p.Box.X + Round((p.Box.W - wide) / 2.0), p.Box.Y + Round((p.Box.H - high) / 2.0), wide, high), InField));
            p.Tap = () => list.Scroll.MoveTo(list.Scroll.Offset >= list.Scroll.Max ? 0 : list.Scroll.Offset + whole * pitch);
            a.Parts.Add(p);
            view = new PhoneRect(view.X, view.Y, view.W, whole * pitch - M.RowGap);
        }
        list.View = view;
        for (int round = 0; round < 2; round++)
        {
            list.Clear();
            int seen = size;
            for (int i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                var p = Button(c.Name, new PhoneRect(0, i * pitch, view.W, pitch - M.RowGap), c.Label, c.Tap, i == active ? PhoneLook.CellOn : PhoneLook.Cell,
                    c.Why, size, c.Icon, icon, true, row, PhoneKind.Tab);
                for (int k = 0; k < p.Icons.Count; k++) p.Icons[k] = p.Icons[k] with { Color = White };   // coloured pictures
                list.Parts.Add(p);
                if (p.LabelSize > 0) seen = Math.Min(seen, p.LabelSize);
            }
            if (seen == size) break;
            size = seen;
        }
        list.Content = cells.Count * pitch - M.RowGap;
        list.Sized();
    }

    /// <summary>The sign of the cell that goes on to the next ones.</summary>
    public const string Next = "down";

    double Shape(string icon) => Font.Shape(icon) is > 0 and var s ? s : 1;

    // ---- texts, lines, slots

    public PhonePart Text(string name, string s, int size, uint color, int x, int middle, PhoneAlign align = PhoneAlign.Left, double width = 0, bool shrink = true)
    {
        s ??= "";
        if (width > 0 && Width(s, size) > width)
        {
            if (shrink) { var (lines, z) = Fit(s, size, width, double.MaxValue, 1); (s, size) = (lines[0], z); }
            else s = Cut(s, size, width);
        }
        var (l, r) = Font.Ink(s, size);
        int w = (int)Math.Ceiling(r - l), h = (int)Math.Ceiling(Font.Cap(size));
        int left = align switch { PhoneAlign.Middle => x - w / 2, PhoneAlign.Right => x - w, _ => x };
        var p = new PhonePart { Name = name, Kind = PhoneKind.Text, Look = PhoneLook.None, Box = new PhoneRect(left, middle - h / 2, w, h), Label = s, LabelSize = size };
        p.Texts.Add(new PhoneText(s, size, color, x, middle, align));
        return p;
    }

    /// <summary>A line in a part, smaller or cut when it is longer than its room; <paramref name="cut"/>: only cut. The width it takes.</summary>
    public double Put(PhonePart p, string s, int size, uint color, int x, int middle, double room, bool cut = false, PhoneAlign align = PhoneAlign.Left)
    {
        if (string.IsNullOrEmpty(s) || room <= 0) return 0;
        int small = Math.Min(size, M.Small);
        if (!cut) while (size > small && Width(s, size) > room) size = Math.Max(small, size - Math.Max(1, size / 16));
        if (Width(s, size) > room) s = Cut(s, size, room);
        p.Texts.Add(new PhoneText(s, size, color, x, middle, align));
        return Width(s, size);
    }

    /// <summary>Writes a text over as many lines as it needs; returns where the next one begins.</summary>
    public int Paragraph(List<PhonePart> into, string name, IReadOnlyList<PhoneRun> text, int size, int x, int y, int width)
    {
        int line = LinePitch(size), n = 0;
        foreach (var runs in Wrap(text, size, width))
        {
            into.Add(Line(name + " " + n++, runs, size, x, y, line));
            y += line;
        }
        return y;
    }

    /// <summary>How far to move a text whose field takes its place while it is written, so that its letters stay where they are: a page
    /// sets the first letter's ink at its place, a field the letter's own room.</summary>
    public int Written(string text, int size) => string.IsNullOrEmpty(text) ? 0 : (int)Math.Round(Font.Ink(text, size).Left);

    public PhonePart Divider(int x, int y, int width) => new() { Name = "line", Kind = PhoneKind.Line, Look = PhoneLook.Divider, Box = new PhoneRect(x, y, width, M.S(3)) };

    public PhonePart SlotAt(string name, int slot, PhoneRect box, Action tap, string row = null) =>
        new() { Name = name, Kind = PhoneKind.Slot, Look = PhoneLook.Slot, Box = box, Slot = slot, Tap = tap, Row = row };

    /// <summary>A grid of slots as a list's content.</summary>
    public void Slots(PhoneList list, PhoneRect view, int columns, int cell, int count, Func<int, string> name, Action<int> tap)
    {
        list.Clear();
        list.View = view;
        list.Rim = M.Rim;
        int pitch = cell + M.Gap, rows = (count + columns - 1) / columns;
        if (rows * pitch - M.Gap > view.H) list.View = view with { H = Math.Max(1, (view.H + M.Gap) / pitch) * pitch - M.Gap };     // whole rows
        list.Row = pitch;
        for (int i = 0; i < count; i++)
        {
            int n = i;
            list.Parts.Add(SlotAt(name(i), i, new PhoneRect(i % columns * pitch, i / columns * pitch, cell, cell), () => tap(n)));
        }
        list.Content = Math.Max(0, rows * pitch - M.Gap);
        list.Sized();
    }

    /// <summary>Lines of a wrapped text: at its spaces, and inside a word that is wider than the room (or has no spaces, as Chinese).</summary>
    public List<PhoneRun[]> Wrap(IReadOnlyList<PhoneRun> runs, int size, double width)
    {
        var lines = new List<PhoneRun[]>();
        var line = new List<PhoneRun>();
        double used = 0;
        // words measured one by one can be some pixels shorter than their line: near the end the line itself is measured
        bool Fits(string s)
        {
            double all = used + Advance(s, size);
            if (all > width || all <= width - size) return all <= width;
            string last = line.Count > 0 && line[^1].Icon == null ? line[^1].Text : null;
            double whole = Advance(last + s, size);
            for (int i = 0; i < line.Count - (last != null ? 1 : 0); i++)
                whole += line[i].Icon != null ? SignWidth(line[i].Icon, size) + SignGap(size) : Advance(line[i].Text, size);
            return whole <= width;
        }
        void End() { TrimEnd(line); lines.Add(line.ToArray()); line.Clear(); used = 0; }
        void Add(string s, uint color)
        {
            used += Advance(s, size);
            if (line.Count > 0 && line[^1].Color == color && line[^1].Icon == null) line[^1] = new PhoneRun(line[^1].Text + s, color); else line.Add(new PhoneRun(s, color));
        }
        foreach (var run in runs)
        {
            if (run.Icon != null)
            {
                double wide = SignWidth(run.Icon, size) + SignGap(size);
                if (line.Count > 0 && used + wide > width) End();
                line.Add(run);
                used += wide;
                continue;
            }
            foreach (var word in Words(run.Text))
            {
                if (line.Count == 0 && word.Trim().Length == 0) continue;
                if (Fits(word.TrimEnd())) { Add(word, run.Color); continue; }
                if (Advance(word.TrimEnd(), size) <= width) { End(); Add(word, run.Color); continue; }
                foreach (var letter in Letters(word))
                {
                    if (line.Count > 0 && !Fits(letter)) End();
                    Add(letter, run.Color);
                }
            }
        }
        if (line.Count > 0) End();
        return lines;
    }

    /// <summary>A picture inside a text: as high as its letters with their tails, and the room after it.</summary>
    public static int SignHeight(int size) => size;
    public int SignWidth(string icon, int size) => (int)Math.Round(SignHeight(size) * Shape(icon));
    public static int SignGap(int size) => size / 5;

    /// <summary>One wrapped line of a text, its first letter at <paramref name="x"/>, in a row of <paramref name="pitch"/> from <paramref name="y"/>.</summary>
    public PhonePart Line(string name, PhoneRun[] runs, int size, int x, int y, int pitch)
    {
        var p = new PhonePart { Name = name, Kind = PhoneKind.Text, Look = PhoneLook.None, LabelSize = size };
        double at = x, first = 0;       // where the pen is, and how far the line's first letter is from it
        foreach (var run in runs)
        {
            if (run.Icon != null)
            {
                int high = SignHeight(size), wide = SignWidth(run.Icon, size);
                p.Icons.Add(new PhoneIcon(run.Icon, new PhoneRect((int)Math.Round(at), y + (pitch - high) / 2, wide, high)));
                at += wide + SignGap(size);
                continue;
            }
            if (run.Text.Length == 0) continue;
            double ink = Font.Ink(run.Text, size).Left;
            if (p.Label == null && p.Icons.Count == 0) first = ink;
            p.Texts.Add(new PhoneText(run.Text, size, run.Color, (int)Math.Round(at + ink - first), y + pitch / 2));
            p.Label += run.Text;
            at += Advance(run.Text, size);
        }
        int cap = (int)Math.Ceiling(Font.Cap(size));
        p.Box = new PhoneRect(x, y + (pitch - cap) / 2, Math.Max(1, (int)Math.Ceiling(at) - x), cap);
        return p;
    }

    static void TrimEnd(List<PhoneRun> line)
    {
        if (line.Count > 0 && line[^1].Icon == null) line[^1] = new PhoneRun(line[^1].Text.TrimEnd(), line[^1].Color);
    }

    readonly Dictionary<(string, int), double> advances = new();
    /// <summary>The way from a text's start to the next one's: its ink with the space at its ends.</summary>
    public double Advance(string s, int size)
    {
        if (s.Length == 0) return 0;
        if (advances.TryGetValue((s, size), out double v)) return v;
        if (advances.Count > 4000) advances.Clear();
        var (_, r) = Font.Ink("|" + s + "|", size);
        var (_, bar) = Font.Ink("||", size);
        return advances[(s, size)] = r - bar;
    }

    static IEnumerable<string> Words(string s)
    {
        int from = 0;
        for (int i = 0; i < s.Length; i++)
            if (s[i] == ' ' && (i + 1 == s.Length || s[i + 1] != ' ')) { yield return s[from..(i + 1)]; from = i + 1; }
        if (from < s.Length) yield return s[from..];
    }

    static IEnumerable<string> Letters(string s)
    {
        for (int i = 0; i < s.Length; i += char.IsSurrogatePair(s, i) ? 2 : 1) yield return s.Substring(i, char.IsSurrogatePair(s, i) ? 2 : 1);
    }
}
