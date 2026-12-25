using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The world map's places for the pad's focus: its buttons, its list, and every field of the shown world. The map goes along with
/// the focus, so a field beyond the view is reached from the one beside it.</summary>
public sealed partial class WorldMapWindow
{
    bool padOnField;

    internal void PadPlaces(PadParts into)
    {
        into.Begin();
        if (SettingsOpen)
        {
            for (int i = 0; i < Filters; i++) PadPart(into, new(WorldMapSpot.Filter, i));
            PadPart(into, new(WorldMapSpot.FilterOk));
            return;
        }
        PadPart(into, new(WorldMapSpot.Close));
        PadPart(into, new(WorldMapSpot.World));
        into.Begin();
        for (int i = 0; i < Islands; i++) PadPart(into, new(WorldMapSpot.Island, i));
        if (ModesShown)
        {
            into.Begin();
            for (int i = 0; i < Modes; i++) PadPart(into, new(WorldMapSpot.Mode, i));
        }
        into.Begin();
        foreach (var part in OverMap) if (part is not (WorldMapSpot.MissionPanel or WorldMapSpot.Attack) && Shows(part)) PadPart(into, new(part));
        into.Begin();
        for (int i = 0; i < Fields.Count; i++) PadField(into, i, Fields[i]);
        for (int i = 0; i < Flying.Count; i++) PadField(into, Fields.Count + i, Flying[i]);
        if (SearchShown)
        {
            into.Begin();
            var (x, y, width, height) = Box(new(WorldMapSpot.Search));
            into.Add(WorldMapSpot.Search, 0, x, y, width, height);
            PadPart(into, new(WorldMapSpot.SearchButton));
        }
        into.Begin(List.First > 0, List.First < List.Last);
        for (int i = List.First; i < Math.Min(Rows.Count, List.First + ShownRows); i++)
            if (Rows[i].Line == MapLine.Row) PadPart(into, new(WorldMapSpot.Row, i));
    }

    void PadPart(PadParts into, WorldMapHit h)
    {
        var (x, y, width, height) = Box(h);
        into.Add(h.Part, h.Index, x, y, width, height);
    }

    // the grounds are squares seen from a corner, each beside and half under its neighbours: only a flat piece of the middle is the place
    const double FieldPlaceWidth = 0.6, FieldPlaceHeight = 0.2;

    void PadField(PadParts into, int index, MapField f)
    {
        if (f.Scenery) return;
        var (x, y, width, height) = PadGround(f);
        double middleX = x + width / 2, middleY = y + height / 2;
        width *= FieldPlaceWidth;
        height *= FieldPlaceHeight;
        into.Add(WorldMapSpot.Map, index, middleX - width / 2, middleY - height / 2, width, height, !View.Holds(middleX, middleY));
    }

    /// <summary>All of a field's ground, or of what flies, in the window.</summary>
    internal (double X, double Y, double Width, double Height) PadGround(MapField f)
    {
        var a = f.Flies ? WorldMapMarks.FlyingArea(f.Type) : (X: 0, Y: 0, f.Width, f.Height);
        var (x, y) = View.WindowPoint(f.X + a.X, f.Y + a.Y);
        return (x, y, a.Width * View.Scale, a.Height * View.Scale);
    }

    /// <summary>The field the player is on, 0 for none: its number in a hit.</summary>
    internal int PadOwnField()
    {
        for (int i = 0; i < Fields.Count; i++) if (Fields[i].Self.Length > 0) return i;
        return 0;
    }

    /// <summary>A part looks as under the mouse; the map goes to a field at its edge.</summary>
    internal void Light(WorldMapHit on, double x, double y)
    {
        if (on != hover && FieldOf(on) is { } f)
        {
            var g = PadGround(f);
            View.Pan(Way(g.X, g.Width, View.Left, View.Width), Way(g.Y, g.Height, View.Top, View.Height));
            g = PadGround(f);
            (x, y) = (g.X + g.Width / 2, g.Y + g.Height / 2);
        }
        (mouseX, mouseY, padOnField) = (x, y, on.Part == WorldMapSpot.Map);
        SetHover(on);
        if (SearchFocused && on.Part != WorldMapSpot.Search) FocusSearch(false);
    }

    /// <summary>How far the map goes for something to lie clear of the view's edge, where the buttons are.</summary>
    static double Way(double at, double size, double view, double viewSize)
    {
        double edge = viewSize / 6, middle = at + size / 2;
        size = Math.Min(size, viewSize - 2 * edge);
        double first = view + edge + size / 2, last = view + viewSize - edge - size / 2;
        return Math.Clamp(middle, first, Math.Max(first, last)) - middle;
    }

    /// <summary>What letting go of the mouse on a part does. A field is chosen; what its marks are for is in its list.</summary>
    internal void PadClick(WorldMapHit on)
    {
        if (on.Part == WorldMapSpot.Search) { if (!SearchFocused) FocusSearch(true); }
        else if (on.Part == WorldMapSpot.Map) PickField(FieldOf(on), MapMark.None);
        else if (Enabled(on)) Click(on);
    }

    internal void StepIsland(int by) => PickIsland(((ShownIsland < 0 ? Island : ShownIsland) + by + Islands) % Islands);
    internal void StepMode(int by) => PickMode((Mode + by + Modes) % Modes);

    /// <summary>The rows of the list, or the map's scale about the focused place.</summary>
    internal bool ScrollBy(WorldMapHit on, double x, double y, int rows)
    {
        if (SettingsOpen) return false;
        if (on.Part == WorldMapSpot.Map) return View.Zoom(-rows, x, y);
        int first = List.First;
        List.MoveTo(first + rows);
        return List.First != first;
    }
}
