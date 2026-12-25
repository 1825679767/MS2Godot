namespace Ms2.Ui.Phone;

/// <summary>
/// A list moved by a finger, in pixels: it follows the finger, runs on when the finger lets go while moving, and comes to rest with
/// a whole row at its top when it has rows. Nothing here allocates.
/// </summary>
public sealed class PhoneScroll
{
    /// <summary>The time the way left shrinks to 1/e in, seconds.</summary>
    const double Glide = 0.2;
    /// <summary>Only the last moment of the finger's way counts for the speed it lets go with.</summary>
    const double Recent = 0.08;
    const int Kept = 8;

    readonly double[] ys = new double[Kept], ts = new double[Kept];
    int count;
    double from, held, target, exact;
    bool arriving;

    /// <summary>How far the list can move, and the height of a row with its gap (0 = it may rest anywhere).</summary>
    public int Max { get; private set; }
    public int Row { get; private set; }
    /// <summary>How far the list has moved, whole pixels.</summary>
    public int Offset => (int)Math.Floor(exact + 0.5);
    public bool Held { get; private set; }
    /// <summary>It moves by itself.</summary>
    public bool Running { get; private set; }

    /// <summary>The content or the view changed: the place is kept as far as it exists.</summary>
    public void Size(int content, int view, int row = 0)
    {
        Max = Math.Max(0, content - view);
        Row = row;
        if (exact > Max) { exact = Max; Running = false; }
        if (target > Max) target = Max;
    }

    /// <summary>A finger comes down. True when it stopped a moving list: that press chooses nothing. The last piece of the way, a tenth
    /// of a row, takes longer than all before it and looks like rest: a press then chooses what it is on.</summary>
    public bool Press(double y, double time)
    {
        bool stopped = Running && Math.Abs(target - exact) > Row * 0.1;
        arriving = Running && !stopped;
        Running = false;
        Held = true;
        (from, held, count) = (y, exact, 0);
        Keep(y, time);
        return stopped;
    }

    /// <summary>The press became a swipe here: the list moves from this place on, without a jump by the way that made it one.</summary>
    public void Take(double y, double time) { (from, held, count) = (y, exact, 0); Keep(y, time); }

    /// <summary>The finger moved. Returns whether the list did.</summary>
    public bool Drag(double y, double time)
    {
        if (!Held) return false;
        Keep(y, time);
        int was = Offset;
        exact = Math.Clamp(held + from - y, 0, Max);
        return Offset != was;
    }

    public void Release(double time)
    {
        if (!Held) return;
        Held = false;
        if (arriving && exact == held) { MoveTo(target); return; }   // only a tap: it goes the rest of its way
        double speed = 0;
        int last = count - 1, first = last;
        while (first > 0 && count - first < Kept && time - ts[(first - 1) % Kept] <= Recent) first--;
        // a slow frame's one step is longer than that: it still tells the speed when the finger left right after it
        if (first == last && first > 0 && time - ts[last % Kept] <= Recent) first--;
        if (first < last && ts[last % Kept] > ts[first % Kept])
            speed = (ys[first % Kept] - ys[last % Kept]) / Math.Max(0.004, time - ts[first % Kept]);
        MoveTo(Rest(exact + speed * Glide, speed));
    }

    /// <summary>The finger is gone without letting go (the window lost it): the list rests where the next row is.</summary>
    public void Cancel() { if (Held) { Held = false; MoveTo(arriving && exact == held ? target : Rest(exact, 0)); } }

    double Rest(double to, double speed)
    {
        to = Math.Clamp(to, 0, Max);
        if (Row <= 0 || to >= Max) return to;
        double rows = to / Row;
        // a clear swipe never comes back to the row it left
        rows = speed > 4 * Row ? Math.Ceiling(rows - 0.25) : speed < -4 * Row ? Math.Floor(rows + 0.25) : Math.Round(rows);
        return Math.Clamp(rows * Row, 0, Max);
    }

    /// <summary>Glides to a place.</summary>
    public void MoveTo(double to)
    {
        target = Math.Clamp(to, 0, Max);
        Running = Math.Abs(target - exact) >= 0.5;
        if (!Running) exact = target;
    }

    /// <summary>Is there at once.</summary>
    public void Jump(double to) { Running = false; exact = target = Math.Clamp(to, 0, Max); }

    /// <summary>Lets time pass. Returns whether the list moved.</summary>
    public bool Advance(double dt)
    {
        if (!Running) return false;
        int was = Offset;
        exact = target + (exact - target) * Math.Exp(-dt / Glide);
        if (Math.Abs(target - exact) < 0.5) { exact = target; Running = false; }
        return Offset != was;
    }

    void Keep(double y, double time)
    {
        ys[count % Kept] = y;
        ts[count % Kept] = time;
        count++;
        if (count >= 2 * Kept * 1024) count = Kept + count % Kept;
    }

    /// <summary>The scroll bar's thumb in a track of this length: its start and length.</summary>
    public (int At, int Length) Thumb(int track, int smallest)
    {
        if (Max <= 0 || track <= 0) return (0, track);
        int length = Math.Clamp((int)((long)track * track / (track + Max)), Math.Min(smallest, track), track);
        return ((int)((long)(track - length) * Offset / Max), length);
    }
}
