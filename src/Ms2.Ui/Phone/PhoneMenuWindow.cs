namespace Ms2.Ui.Phone;

/// <summary>A line of the player menu. <see cref="Danger"/>: it never lies where the menu was opened from. <see cref="Off"/>: it is
/// shown switched off and takes no tap.</summary>
public readonly record struct PhoneMenuLine(int Id, string Label, bool Danger = false, bool Off = false);

/// <summary>
/// The menu of a player for fingers: the name, and below it the lines as buttons no lower than a finger needs, in more columns when one
/// would leave the screen. It opens beside the finger. A tap on a line closes it and then acts, a tap beside it only closes it.
/// </summary>
public sealed class PhoneMenuWindow : PhoneWindow
{
    /// <summary>The width the bag and the talk are made for: the menu is drawn with their pictures.</summary>
    public const int LayoutWidth = 2826;

    public PhoneMenuWindow(PhoneKit kit) : base(kit, dims: false) { }

    protected override bool Framed => false;
    protected override void Build(PhoneArea area) { }

    /// <summary>A line was tapped. The menu is closed by then.</summary>
    public Action<int> Picked;
    public bool Open => !Popup.Hidden;

    readonly List<PhoneMenuLine> lines = new();
    public IReadOnlyList<PhoneMenuLine> Lines => lines;
    string name = "";
    (double X, double Y) from;

    /// <summary>The height of a line: the windows' button, on a small screen the least a finger hits surely.</summary>
    public int LineHeight => Math.Max(M.Button, M.Tap);
    int Letters => Math.Max(M.Big, LineHeight / 3);
    int Head => Math.Max(M.S(100), 2 * Letters);
    /// <summary>What is kept free around the finger that opened the menu.</summary>
    public int Clear => M.Tap;

    public static string PartOf(int id) => "line " + id;

    /// <param name="x">Where the finger was, in pixels of the screen.</param>
    public void Show(string name, IEnumerable<PhoneMenuLine> lines, double x, double y)
    {
        this.lines.Clear();
        this.lines.AddRange(lines);
        (this.name, from) = (name ?? "", (x, y));
        OpenedBy(x, y);
        OpenPopup("player", default, Lay);
    }

    void Lay()
    {
        int g = M.Gap, line = LineHeight, pitch = line + g, size = Letters, frame = 2 * g + Head;
        var room = new PhoneRect(M.SafeLeft, M.SafeTop + g, M.SafeRight - M.SafeLeft, M.SafeBottom - M.SafeTop - 2 * g);
        int most = Math.Max(1, (room.H - frame) / pitch), fewest = (lines.Count + most - 1) / most;
        double widest = 0;
        foreach (var l in lines) widest = Math.Max(widest, Kit.Width(l.Label, size));
        int cell = 0, rows = 1, w = 0, h = 0, x = 0, y = 0;
        PhoneRect Line(int i) => new(g + i / rows * (cell + g), g + Head + g + i % rows * pitch, cell, line);
        void Columns(int columns)
        {
            rows = (lines.Count + columns - 1) / columns;
            cell = Math.Clamp((int)Math.Ceiling(widest) + 2 * M.TextMargin, M.S(480), M.S(800));
            cell = Math.Max(cell, ((int)Math.Ceiling(Kit.Width(name, size)) + 2 * g + columns - 1) / columns);
            cell = Math.Min(cell, (room.W - 2 * g - (columns - 1) * g) / columns);
            (w, h) = (2 * g + columns * (cell + g) - g, frame + rows * pitch);
        }
        // a long menu can have no place in as few columns as it needs that keeps its dangerous lines off the finger: more are lower
        var (best, far) = (fewest, -1.0);
        for (int columns = fewest; columns <= fewest + 2; columns++)
        {
            Columns(columns);
            if (columns > fewest && cell < widest + 2 * M.TextMargin) break;
            double off = Put();
            if (off > far) (best, far) = (columns, off);
            if (off >= Clear) break;
        }
        Columns(best);
        Put();

        double Put()
        {
            var danger = new List<PhoneRect>();
            for (int i = 0; i < lines.Count; i++) if (lines[i].Danger) danger.Add(Line(i));
            (x, y, double off) = Place(room, w, h, (int)from.X, (int)from.Y, Clear, Head / 2, danger, g);
            return off;
        }

        var inside = PopupPanel(x, y, w, h);
        Popup.Parts.Add(Kit.Text("title", name, size, PhoneKit.Gold, inside.X + inside.W / 2, inside.Y + Head / 2, PhoneAlign.Middle, inside.W - 2 * g));
        Popup.Parts.Add(Kit.Divider(inside.X, inside.Y + Head, inside.W));
        // all lines have the text size of the one that needs the smallest
        for (int round = 0, least = size; round < 2; round++)
        {
            Popup.Parts.RemoveRange(2, Popup.Parts.Count - 2);
            for (int i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                var p = Kit.Button(PartOf(l.Id), Line(i).Moved(x, y), l.Label, () => { ClosePopup(); Picked?.Invoke(l.Id); }, why: l.Off ? "" : null, size: least);
                if (l.Off) p.Tap = null;
                Popup.Parts.Add(p);
                if (p.LabelSize > 0) size = Math.Min(size, p.LabelSize);
            }
            if (size == least) break;
            least = size;
        }
    }

    /// <summary>Where a menu of a size stands: beside the finger, else above or below it. One too large for that covers the finger's
    /// place, with the dangerous lines as far from it as the room allows.</summary>
    /// <param name="head">How far below the menu's top the finger stands when it is beside it.</param>
    /// <param name="danger">The dangerous lines, from the menu's corner.</param>
    /// <returns>The corner, and how far the finger is from the nearest dangerous line.</returns>
    internal static (int X, int Y, double Off) Place(PhoneRect room, int w, int h, int x, int y, int clear, int head, IReadOnlyList<PhoneRect> danger, int step)
    {
        int right = Math.Max(room.X, room.Right - w), bottom = Math.Max(room.Y, room.Bottom - h);
        int besideY = Math.Clamp(y - head, room.Y, bottom), overX = Math.Clamp(x - w / 2, room.X, right);
        if (x + clear <= right) return (Math.Max(room.X, x + clear), besideY, clear);
        if (x - clear - w >= room.X) return (Math.Min(right, x - clear - w), besideY, clear);
        if (y + clear <= bottom) return (overX, Math.Max(room.Y, y + clear), clear);
        if (y - clear - h >= room.Y) return (overX, Math.Min(bottom, y - clear - h), clear);
        (int X, int Y) best = (right, besideY);
        double far = -1;
        // from the right edge to the left one, and at each place first level with the finger
        for (int px = right; ; px = Math.Max(room.X, px - step))
        {
            for (int py = room.Y; ; py = Math.Min(bottom, py + step))
            {
                double near = double.MaxValue;
                foreach (var d in danger)
                {
                    double dx = Math.Max(0, Math.Max(px + d.X - x, x - px - d.Right)), dy = Math.Max(0, Math.Max(py + d.Y - y, y - py - d.Bottom));
                    near = Math.Min(near, dx * dx + dy * dy);
                }
                if (near > far) (far, best) = (near, (px, py));
                if (py == bottom) break;
            }
            if (px == room.X) break;
        }
        return (best.X, best.Y, Math.Sqrt(far));
    }
}
