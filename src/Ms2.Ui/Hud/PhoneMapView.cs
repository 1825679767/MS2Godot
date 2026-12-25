namespace Ms2.Ui.Hud;

/// <summary>
/// The part of the world map a page for fingers shows, in the screen's pixels. At the largest scale the smallest field is as high as a
/// finger needs; the map stops where its outermost fields are inside the page, and a part of the page that is covered counts as
/// outside, so every field can be brought beside it.
/// </summary>
public sealed class PhoneMapView : WorldMapView
{
    /// <summary>The height of the smallest field, and the scales a map opens at and shrinks to, against the largest.</summary>
    const double FieldHeight = 50, OpenShare = 0.82, LeastShare = 0.3;

    readonly double most, margin;
    double least, minX, minY, maxX, maxY, covered;

    /// <param name="tap">The pixels a finger needs.</param>
    /// <param name="margin">The room between the outermost fields and the page's edges.</param>
    public PhoneMapView(double left, double top, double width, double height, double tap, double margin)
    {
        this.margin = margin;
        most = tap / FieldHeight;
        least = most * LeastShare;
        Place(left, top, width, height);
        ScaleTo(most * OpenShare, left, top);
    }

    protected override double LeastScale => least;
    protected override double MostScale => most > 0 ? most : base.MostScale;

    /// <summary>The scale against the largest one, which another screen's page can take.</summary>
    public double Share { get => Scale / most; set => ScaleTo(value * most, Left + Free / 2, Top + Height / 2); }

    /// <summary>The page's width that is not covered.</summary>
    public double Free => Width - covered;
    /// <summary>What lies over the page's right side.</summary>
    public double Covered { get => covered; set { covered = value; Again(); } }
    void Again() => Place(Left, Top, Width, Height);

    /// <summary>The fields that are there: the map reaches from the first to the last of them.</summary>
    public void Bound(IReadOnlyList<MapField> fields)
    {
        (minX, minY, maxX, maxY) = (double.MaxValue, double.MaxValue, double.MinValue, double.MinValue);
        foreach (var f in fields)
        {
            (minX, minY) = (Math.Min(minX, f.X), Math.Min(minY, f.Y));
            (maxX, maxY) = (Math.Max(maxX, f.X + f.Width), Math.Max(maxY, f.Y + f.Height));
        }
        if (minX > maxX) minX = minY = maxX = maxY = 0;
        // the whole map, but its fields not smaller than eyes can tell apart
        double all = Math.Min((Width - 2 * margin) / Math.Max(1, maxX - minX), (Height - 2 * margin) / Math.Max(1, maxY - minY));
        least = Math.Clamp(all, most * LeastShare, most * OpenShare);
        if (Scale < least) ScaleTo(least, Left + Free / 2, Top + Height / 2);
        Again();
    }

    static (double Min, double Max) Reach(double from, double room, double low, double high)
    {
        double max = from - low, min = from + room - high;
        // a map smaller than the page stands in its middle
        return min > max ? ((min + max) / 2, (min + max) / 2) : (min, max);
    }

    protected override (double MinX, double MaxX, double MinY, double MaxY) Edges(double scale)
    {
        var (left, right) = Reach(Left + margin, Free - 2 * margin, minX * scale, maxX * scale);
        var (top, bottom) = Reach(Top + margin, Height - 2 * margin, minY * scale, maxY * scale);
        return (left, right, top, bottom);
    }

    // ---- bringing a place into view

    /// <summary>The middle of all fields.</summary>
    public double MidX => (minX + maxX) / 2;
    public double MidY => (minY + maxY) / 2;

    /// <summary>Puts a point of the map in the middle of what is free.</summary>
    public void Show(double mapX, double mapY) => Centre(mapX + covered / 2 / Scale, mapY);

    public override void Focus(double deltaX, double deltaY, double middleX, double middleY) => Show(deltaX + middleX, deltaY + middleY);
    public override void Follow(double mapX, double mapY) { if (!pinched) Show(mapX, mapY); }

    /// <summary>Moves the map no further than a field needs to stand free.</summary>
    public void Clear(MapField f)
    {
        var (x, y) = WindowPoint(f.X, f.Y);
        double w = f.Width * Scale, h = f.Height * Scale;
        static double By(double at, double size, double from, double room) =>
            size > room ? from + (room - size) / 2 - at : at < from ? from - at : at + size > from + room ? from + room - size - at : 0;
        double dx = By(x, w, Left + margin, Free - 2 * margin), dy = By(y, h, Top + margin, Height - 2 * margin);
        if (dx != 0 || dy != 0) Pan(dx, dy);
    }

    // ---- two fingers

    double gap, from, underX, underY;
    bool pinched;
    public override bool Rests => base.Rests && !pinched;

    static double Between(double x1, double y1, double x2, double y2) => Math.Max(1, Math.Sqrt((x1 - x2) * (x1 - x2) + (y1 - y2) * (y1 - y2)));

    /// <summary>Two fingers lie on the map: what is between them stays there while they move.</summary>
    public void TakeTwo(double x1, double y1, double x2, double y2)
    {
        Settle();
        Release();
        (pinched, gap, from) = (true, Between(x1, y1, x2, y2), Scale);
        (underX, underY) = MapPoint((x1 + x2) / 2, (y1 + y2) / 2);
    }

    public void DragTwo(double x1, double y1, double x2, double y2)
    {
        if (!pinched) return;
        double x = (x1 + x2) / 2, y = (y1 + y2) / 2;
        ScaleTo(from * Between(x1, y1, x2, y2) / gap, x, y);
        var (atX, atY) = WindowPoint(underX, underY);
        Pan(x - atX, y - atY);
    }

    /// <summary>One of them, or both, let go.</summary>
    public void LetGo()
    {
        if (!pinched) return;
        pinched = false;
        Moved?.Invoke();        // the names are drawn for the new scale now
    }
}
