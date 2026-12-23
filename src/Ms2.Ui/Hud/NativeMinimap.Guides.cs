namespace Ms2.Ui.Hud;

// the arrows at the map's edge that point to marks beside it
public sealed partial class NativeMinimap
{
    /// <summary>A guide arrow in the map's cut: its middle, where it points (degrees), and the left top corner of its words.</summary>
    public readonly record struct GuidePlace(double X, double Y, double Turn, double TextX, double TextY);

    /// <summary>Half an arrow, the words' line and where they stand under and over the arrow.</summary>
    const double GuideHalf = 9, GuideTextUnder = 9, GuideTextOver = 23;
    public const double GuideTextHeight = 16;
    /// <summary>What the words' field is wider than they are; it takes whole units, the nearest.</summary>
    const double GuideTextRoom = 5;

    public static double GuideTextWidth(double text) => Math.Floor(text + .5) + GuideTextRoom;

    /// <summary>Where a mark's arrow stands, with words of a width; null while the mark's own picture touches the shown part of the map,
    /// and while the whole map shows.</summary>
    public GuidePlace? GuideOf(MinimapMarker m, double textWidth)
    {
        if (m.Guide == MinimapGuide.None || WholeMap || Large || Minimized) return null;
        double w = Width - LessWidth, h = Height - LessHeight, top = PanelTop + MapY;
        var box = MarkBox(m);
        if (box.X < MapX + w && box.X + box.W > MapX && box.Y < top + h && box.Y + box.H > top) return null;
        var (x, y) = PlaceIn(m);
        return GuideAt(x - MapX, y - MapY, w, h, textWidth);
    }

    /// <summary>The arrow for a place beside a <paramref name="w"/> by <paramref name="h"/> map: where the way from the map's middle to
    /// the place leaves the map, and from there half an arrow back towards the middle on each axis (an axis with no way counts as one
    /// to the right or down).</summary>
    public static GuidePlace GuideAt(double x, double y, double w, double h, double textWidth)
    {
        double dx = x - w / 2, dy = y - h / 2;
        double k = Math.Min(dx == 0 ? double.PositiveInfinity : w / 2 / Math.Abs(dx), dy == 0 ? double.PositiveInfinity : h / 2 / Math.Abs(dy));
        if (double.IsInfinity(k)) k = 0;
        double ax = w / 2 + dx * k + (dx < 0 ? GuideHalf : -GuideHalf), ay = h / 2 + dy * k + (dy < 0 ? GuideHalf : -GuideHalf);
        double wide = GuideTextWidth(textWidth);
        return new(ax, ay, Math.Atan2(dy, dx) * 180 / Math.PI, Math.Max(0, Math.Min(ax - wide / 2, w - wide)), ay < GuideTextOver ? ay + GuideTextUnder : ay - GuideTextOver);
    }
}
