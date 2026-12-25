using System.Runtime.InteropServices;

namespace Ms2.Ui.Pad;

/// <summary>A place of a window the pad's focus can stand on, in the window's own units. <see cref="Kind"/> and <see cref="Index"/> name
/// it as the window's own hit does (the part, and which one of its kind), so it stays the same place while the window scrolls.</summary>
/// <param name="Out">It lies beyond what the window shows now, and the window goes there with the focus. Only a place of its own area leads to it.</param>
public readonly record struct PadPart(int Kind, int Index, double X, double Y, double Width, double Height, int Area, bool Out = false)
{
    public double MiddleX => X + Width / 2;
    public double MiddleY => Y + Height / 2;
    public bool Is(int kind, int index) => Kind == kind && Index == index;
    public bool Same(in PadPart o) => Kind == o.Kind && Index == o.Index;
}

/// <summary>
/// The places of a window as it stands now, in areas: a grid, a list, a row of tabs or buttons. A direction stays in its area while
/// that has a place there, then goes on to the nearest place of another one. An area that has more than it shows says so, and is
/// scrolled when the focus goes on past its edge. One list is filled again and again, so asking costs no memory.
/// </summary>
public sealed class PadParts
{
    /// <summary>An area: its places are <see cref="First"/> up to the next area's; whether there is more above and below them.</summary>
    public readonly record struct Area(int First, bool Above, bool Below)
    {
        public bool Scrolls => Above || Below;
    }

    readonly List<PadPart> parts = new();
    readonly List<Area> areas = new();

    public int Count => parts.Count;
    public PadPart this[int i] => parts[i];
    public int Areas => areas.Count;
    public Area AreaOf(int area) => areas[area];

    public void Clear() { parts.Clear(); areas.Clear(); }

    /// <summary>Begins an area; the places added after it are in it.</summary>
    /// <param name="above">The area can be scrolled up.</param>
    /// <param name="below">The area can be scrolled down.</param>
    public void Begin(bool above = false, bool below = false) => areas.Add(new(parts.Count, above, below));

    public void Add(int kind, int index, double x, double y, double width, double height, bool hidden = false)
    {
        if (areas.Count == 0) Begin();
        parts.Add(new(kind, index, x, y, width, height, areas.Count - 1, hidden));
    }

    /// <summary>A place of a window whose parts are named by an enum.</summary>
    public void Add<TPart>(TPart kind, int index, double x, double y, double width, double height, bool hidden = false) where TPart : unmanaged, Enum =>
        Add(MemoryMarshal.Cast<TPart, int>(MemoryMarshal.CreateReadOnlySpan(ref kind, 1))[0], index, x, y, width, height, hidden);

    /// <summary>Where a place is in the list, -1 when the window does not have it now.</summary>
    public int Find(int kind, int index)
    {
        for (int i = 0; i < parts.Count; i++) if (parts[i].Is(kind, index)) return i;
        return -1;
    }

    /// <summary>The place nearest to a point, -1 in a window without one.</summary>
    /// <param name="area">Only of this area, one beyond the view only when none of it shows; -1: of all that show.</param>
    public int Nearest(double x, double y, int area = -1) => Nearest(x, y, area, null);

    /// <summary>Where the focus goes from a place that is gone: the nearest one of its kind (the item beside it, not the button that
    /// may be closer), else the nearest of all.</summary>
    public int InsteadOf(in PadPart gone) =>
        Nearest(gone.MiddleX, gone.MiddleY, -1, gone.Kind) is >= 0 and var like ? like : Nearest(gone.MiddleX, gone.MiddleY);

    int Nearest(double x, double y, int area, int? kind)
    {
        int best = -1;
        double least = double.MaxValue;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            if (kind is { } k && p.Kind != k || (area >= 0 ? p.Area != area : p.Out)) continue;
            double dx = p.MiddleX - x, dy = p.MiddleY - y, d = dx * dx + dy * dy + (p.Out ? 1e12 : 0);
            if (d < least) (best, least) = (i, d);
        }
        return best;
    }

    /// <summary>The next place from <paramref name="from"/> in a direction (one of the two is -1 or 1), -1 for none.</summary>
    /// <param name="same">Only in its own area; else only in the others.</param>
    /// <param name="aim">The row or column the way began in: of two places as near as each other the one closer to it is taken, so a
    /// way over places that lie between each other's columns stays straight. By itself that of <paramref name="from"/>.</param>
    public int Next(in PadPart from, int dx, int dy, bool same, double? aim = null)
    {
        int best = -1;
        double least = double.MaxValue;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            if (p.Area == from.Area != same || p.Out && !same || p.Same(from)) continue;
            // how far it lies ahead (from edge to edge, places may touch or overlap by a border), and how far beside
            var (ahead, middle, aside, beside) = Gaps(from, p, dx, dy);
            if (middle <= 0 || ahead < -Overlap) continue;
            // out of its own column or row a place counts only while it is more ahead than beside
            if (aside > 0 && aside > Math.Max(ahead, middle) * (same ? 0.5 : 1.5)) continue;
            if (aim is { } line) beside = Math.Abs((dy != 0 ? p.MiddleX : p.MiddleY) - line);
            double d = Math.Max(ahead, 0) + 2 * aside + beside / 16;
            if (d < least) (best, least) = (i, d);
        }
        return best;
    }

    const double Overlap = 4;

    static (double Ahead, double Middle, double Aside, double Beside) Gaps(in PadPart a, in PadPart b, int dx, int dy)
    {
        if (dy != 0)
            return (dy > 0 ? b.Y - a.Y - a.Height : a.Y - b.Y - b.Height, (b.MiddleY - a.MiddleY) * dy,
                Math.Max(0, Math.Max(b.X - a.X - a.Width, a.X - b.X - b.Width)), Math.Abs(b.MiddleX - a.MiddleX));
        return (dx > 0 ? b.X - a.X - a.Width : a.X - b.X - b.Width, (b.MiddleX - a.MiddleX) * dx,
            Math.Max(0, Math.Max(b.Y - a.Y - a.Height, a.Y - b.Y - b.Height)), Math.Abs(b.MiddleY - a.MiddleY));
    }

    /// <summary>The place at the far side of the window from <paramref name="from"/>, in its own row or column where there is one:
    /// going on past the last place comes back at the first, as in the client's pad menu.</summary>
    public int Around(in PadPart from, int dx, int dy)
    {
        int best = -1;
        double least = double.MaxValue;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            var (_, middle, aside, beside) = Gaps(from, p, dx, dy);
            if (middle >= 0 || p.Out && p.Area != from.Area || p.Same(from)) continue;
            double d = 4096 * aside + middle + beside / 16;     // middle is below 0: the farthest back wins
            if (d < least) (best, least) = (i, d);
        }
        return best;
    }
}
