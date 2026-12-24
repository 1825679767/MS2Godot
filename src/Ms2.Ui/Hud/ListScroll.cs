using Ms2.Formats.Options;

namespace Ms2.Ui.Hud;

/// <summary>The part of a scroll bar at a point.</summary>
public enum ScrollPart { None, Up, Down, Thumb, Track }

/// <summary>
/// The scroll bar of a native window's list that moves by whole rows: two arrows with a track between them. The thumb is as long as
/// the shown share of the rows, an arrow held down repeats, a press on the track moves one row. It knows no window and draws nothing.
/// </summary>
public sealed class ListScroll
{
    /// <summary>The bar's place in the window, its arrows' height and the height of the track between them.</summary>
    public double X { get; private set; }
    public double Y { get; private set; }
    public double Width { get; private set; }
    public double Arrow { get; private set; }
    public double Track { get; private set; }

    public int Rows { get; private set; }
    public int ShownRows { get; private set; } = 1;
    public int First { get; private set; }
    public int Last => Math.Max(0, Rows - ShownRows);
    /// <summary>What an arrow, a notch or the track moves by: 1 where rows are counted, more where a "row" is one unit of a text.
    /// The thumb goes in these steps too, and to the very end.</summary>
    public int Unit = 1;

    /// <summary>The scroll speed option (<see cref="UiModel.EffectiveUiScrollSpeed"/>): how fast a held arrow repeats.</summary>
    public Func<int> ScrollSpeed;
    /// <summary>The first shown row changed.</summary>
    public Action Moved;

    int Speed => ScrollSpeed?.Invoke() ?? UiScrollOptions.DefaultStep;
    bool Fast => Speed > UiScrollOptions.DefaultStep;

    public void Place(double x, double y, double width, double arrow, double track) => (X, Y, Width, Arrow, Track) = (x, y, width, arrow, track);

    /// <summary>The list has another length; the first row stays where it is as long as the list reaches there.</summary>
    public void SetRows(int rows, int shown)
    {
        (Rows, ShownRows) = (Math.Max(0, rows), Math.Max(1, shown));
        MoveTo(First);
    }

    /// <summary>Whether the first row changed.</summary>
    public bool MoveTo(int row)
    {
        row = Math.Clamp(row, 0, Last);
        if (row == First) return false;
        First = row;
        Moved?.Invoke();
        return true;
    }

    // ---- the thumb

    /// <summary>The thumb never gets longer than this.</summary>
    public double MaxThumb = double.PositiveInfinity;
    /// <summary>The thumb never gets shorter than this; with the same <see cref="MaxThumb"/> it has one length for every list.</summary>
    public double MinThumb;

    /// <summary>0 when nothing is to scroll.</summary>
    public double ThumbHeight => Last == 0 ? 0 : Math.Max(MinThumb, Math.Min(MaxThumb, Track * ShownRows / Rows));

    /// <summary>On whole pixels, but at the end of the track exactly.</summary>
    public double ThumbY
    {
        get
        {
            if (Last == 0) return Y + Arrow;
            double down = (Track - ThumbHeight) * First / Last;
            return Y + Arrow + (First == Last ? down : Math.Floor(down + 0.5));
        }
    }

    public ScrollPart PartAt(double x, double y)
    {
        if (x < X || x >= X + Width || y < Y || y >= Y + Track + 2 * Arrow) return ScrollPart.None;
        if (y < Y + Arrow) return ScrollPart.Up;
        if (y >= Y + Arrow + Track) return ScrollPart.Down;
        return Last > 0 && y >= ThumbY && y < ThumbY + ThumbHeight ? ScrollPart.Thumb : ScrollPart.Track;
    }

    // ---- the mouse

    ScrollPart held;
    double grab;
    double repeatIn = double.PositiveInfinity;

    /// <summary>The thumb follows the mouse.</summary>
    public bool Dragging => held == ScrollPart.Thumb;
    /// <summary>An arrow is held: <see cref="Advance"/> wants the time.</summary>
    public bool Repeating => repeatIn < double.PositiveInfinity;

    public void Press(ScrollPart part, double y)
    {
        held = part;
        switch (part)
        {
            case ScrollPart.Up or ScrollPart.Down:
                Step();
                repeatIn = (Fast ? UiScrollOptions.ScrollbarRepeatDelayMs : UiScrollOptions.RetailScrollbarRepeatDelayMs) / 1000;
                break;
            case ScrollPart.Thumb: grab = y - ThumbY; break;
            case ScrollPart.Track: MoveTo(First + (y < ThumbY ? -Unit : Unit)); break;
        }
    }

    public void Release() => (held, repeatIn) = (ScrollPart.None, double.PositiveInfinity);

    /// <summary>The mouse moved with the thumb.</summary>
    public void Drag(double y)
    {
        double free = Track - ThumbHeight;
        if (!Dragging || free <= 0) return;
        double to = (y - grab - Y - Arrow) / free * Last;
        MoveTo(to >= Last ? Last : (int)Math.Round(to / Unit) * Unit);
    }

    /// <summary>One row for each step: a notch already comes as so many steps as the scroll speed option says.</summary>
    public void Wheel(int steps) => MoveTo(First - steps * Unit);

    void Step() => MoveTo(First + (held == ScrollPart.Up ? -Unit : Unit));

    /// <summary>Lets time pass for a held arrow, which rests while the mouse is not over it.</summary>
    public void Advance(double dt, bool over)
    {
        if (!Repeating) return;
        repeatIn -= dt;
        while (repeatIn <= 0)
        {
            if (over) Step();
            repeatIn += (Fast ? UiScrollOptions.ScrollbarRepeatIntervalMs : UiScrollOptions.RetailScrollbarRepeatIntervalMs) / 1000;
        }
    }
}
