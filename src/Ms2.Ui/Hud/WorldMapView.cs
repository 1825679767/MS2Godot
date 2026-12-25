namespace Ms2.Ui.Hud;

/// <summary>
/// Which part of the world map a native window shows, and how large: a place in the window, a scale, and the motion between two
/// scales. The map's own coordinates are those its fields are laid out in (<see cref="WorldMapMarks.Canvas"/>); a point of them lies in
/// the window at <see cref="X"/> + its own x times <see cref="Scale"/>. It knows no window, draws nothing and allocates nothing.
/// </summary>
public class WorldMapView
{
    /// <summary>The rectangle of the window the map shows in.</summary>
    public double Left { get; private set; } = WorldMapZoom.MaskX;
    public double Top { get; private set; } = WorldMapZoom.MaskY;
    public double Width { get; private set; } = WorldMapZoom.MaskWidth;
    public double Height { get; private set; } = WorldMapZoom.MaskHeight;

    /// <summary>Where the map's own 0, 0 lies in the window.</summary>
    public double X { get; private set; }
    public double Y { get; private set; }
    public double Scale { get; private set; } = WorldMapZoom.MaxScale;

    /// <summary>How far the map reaches, from the bounds of its fields (<see cref="WorldMapMarks.Extent"/>).</summary>
    public double MapWidth { get; private set; }
    public double MapHeight { get; private set; }

    /// <summary>The place or the scale changed.</summary>
    public Action Moved;

    /// <summary>Whether a step goes to its scale over <see cref="WorldMapZoom.GlideSeconds"/> instead of at once.</summary>
    public bool Glide { get => glide; set { glide = value; if (!value) Settle(); } }
    bool glide;

    public void Place(double left, double top, double width, double height)
    {
        (Left, Top, Width, Height) = (left, top, width, height);
        Set(X, Y, Scale);
    }

    public void SetMap(double width, double height)
    {
        EndMotion();
        (MapWidth, MapHeight) = (width, height);
        Set(X, Y, Scale);
    }

    /// <summary>The least and the greatest place of the map at a scale. The original's: the first field's corner stays at the window's,
    /// the last one goes to the middle at the largest scale and to the far edge at the smallest; a map smaller than half the view
    /// does not move.</summary>
    protected virtual (double MinX, double MaxX, double MinY, double MaxY) Edges(double scale)
    {
        if (!WorldMapZoom.Pans(MapWidth, MapHeight)) return default;
        double k = WorldMapZoom.PanFactor(scale);
        return (-(MapWidth - WorldMapZoom.StartX) * k, 0, -(MapHeight - WorldMapZoom.StartY) * k, 0);
    }

    protected virtual double LeastScale => WorldMapZoom.MinScale;
    protected virtual double MostScale => WorldMapZoom.MaxScale;
    public double ScaleAt(int step) => step >= WorldMapZoom.Steps ? MostScale : step <= 0 ? LeastScale : LeastScale * Math.Pow(MostScale / LeastScale, (double)step / WorldMapZoom.Steps);
    int StepOf(double scale) => Math.Clamp((int)Math.Round(Math.Log(scale / LeastScale) / Math.Log(MostScale / LeastScale) * WorldMapZoom.Steps), 0, WorldMapZoom.Steps);
    /// <summary>The step the map stands at, or goes to.</summary>
    public int Step => gliding ? glideStep : StepOf(Scale);

    void Set(double x, double y, double scale)
    {
        var e = Edges(scale);
        // a map that fits its room has both its edges in one place
        x = Math.Max(Math.Min(x, e.MaxX), Math.Min(e.MinX, e.MaxX));
        y = Math.Max(Math.Min(y, e.MaxY), Math.Min(e.MinY, e.MaxY));
        if (x == X && y == Y && scale == Scale) return;
        (X, Y, Scale) = (x, y, scale);
        Moved?.Invoke();
    }

    /// <summary>Moves the map by a way in the window; it stops at its edges.</summary>
    public void Pan(double dx, double dy)
    {
        if (gliding) { glideX += dx; glideY += dy; }
        Set(X + dx, Y + dy, Scale);
    }

    // ---- dragging: from where it was taken, so a map that stopped at its edge goes on when the mouse is back where it stopped

    double dragX, dragY, fromX, fromY;
    public bool Dragging
    {
        get => dragging;
        private set
        {
            if (value == dragging) return;
            dragging = value;
            DragChanged?.Invoke(value);
        }
    }
    bool dragging;
    /// <summary>The map was taken (true) or let go.</summary>
    public Action<bool> DragChanged;

    public void Take(double x, double y)
    {
        Settle();
        Dragging = true;
        (dragX, dragY, fromX, fromY) = (x, y, X, Y);
    }

    public void Drag(double x, double y)
    {
        if (!Dragging) return;
        // the wheel turned during the drag: what is under the mouse now goes on with it
        if (gliding) { Pan(x - dragX, y - dragY); (dragX, dragY, fromX, fromY) = (x, y, X, Y); return; }
        Set(fromX + x - dragX, fromY + y - dragY, Scale);
    }

    public void Release() => Dragging = false;

    // ---- the scale

    /// <summary>Another scale with the point of the window in place.</summary>
    public void ScaleTo(double scale, double x, double y)
    {
        scale = Math.Clamp(scale, LeastScale, MostScale);
        Set(WorldMapZoom.Anchor(x, X, Scale, scale), WorldMapZoom.Anchor(y, Y, Scale, scale), scale);
        if (Dragging) (fromX, fromY, dragX, dragY) = (X, Y, x, y);
    }

    bool gliding;
    int glideStep;
    double glideFrom, glideTo, glideTime, glideX, glideY, underX, underY;
    /// <summary>The map is on its way to another scale.</summary>
    public bool Gliding => gliding;
    /// <summary>The scale stays as it is for now.</summary>
    public virtual bool Rests => !gliding;

    /// <summary>Goes some steps in (or out, less than 0) with a point of the window in place. Whether the scale changes.</summary>
    public bool Zoom(int steps, double x, double y)
    {
        int to = Math.Clamp(Step + steps, 0, WorldMapZoom.Steps);
        if (to == Step) return false;
        if (!Glide) { ScaleTo(ScaleAt(to), x, y); return true; }
        (gliding, glideStep, glideFrom, glideTo, glideTime) = (true, to, Scale, ScaleAt(to), 0);
        (glideX, glideY, underX, underY) = (x, y, (x - X) / Scale, (y - Y) / Scale);
        Moved?.Invoke();        // a window at rest runs again
        return true;
    }

    public void ZoomAtMiddle(int steps) => Zoom(steps, Left + Width / 2, Top + Height / 2);

    public void Advance(double dt)
    {
        if (!gliding) return;
        glideTime += dt;
        double e = WorldMapZoom.GlideEase(glideTime / WorldMapZoom.GlideSeconds), s = WorldMapZoom.GlideScale(glideFrom, glideTo, e);
        if (e >= 1) gliding = false;
        Set(glideX - underX * s, glideY - underY * s, s);
        if (Dragging) (fromX, fromY, dragX, dragY) = (X, Y, glideX, glideY);
        if (!gliding) Moved?.Invoke();      // the end of the way counts also where the edges held the map
    }

    /// <summary>A motion that runs is at its end.</summary>
    public void Settle() { if (gliding) Advance(WorldMapZoom.GlideSeconds); }
    void EndMotion() { gliding = false; Dragging = false; }

    // ---- bringing a place into view

    /// <summary>Puts a field where the original shows the one it opens on: <paramref name="deltaX"/> is its way from the field that
    /// size at the grid's 0, 0, 0, whose middle is the second point.</summary>
    public virtual void Focus(double deltaX, double deltaY, double middleX, double middleY)
    {
        Settle();
        Set(WorldMapZoom.Focus(deltaX, middleX, Scale), WorldMapZoom.Focus(deltaY, middleY, Scale), Scale);
    }

    /// <summary>Goes with what moves over the map, as the original does: it stays where that can not reach the middle.</summary>
    public virtual void Follow(double mapX, double mapY) =>
        Set(WorldMapZoom.Trace(mapX, Width, Scale), WorldMapZoom.Trace(mapY, Height, Scale), Scale);

    /// <summary>Puts a point of the map in the middle of the view.</summary>
    public void Centre(double mapX, double mapY)
    {
        Settle();
        Set(Left + Width / 2 - mapX * Scale, Top + Height / 2 - mapY * Scale, Scale);
    }

    public bool Holds(double x, double y) => x >= Left && y >= Top && x < Left + Width && y < Top + Height;
    public (double X, double Y) MapPoint(double x, double y) => ((x - X) / Scale, (y - Y) / Scale);
    public (double X, double Y) WindowPoint(double mapX, double mapY) => (X + mapX * Scale, Y + mapY * Scale);
}
