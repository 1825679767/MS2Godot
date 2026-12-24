namespace Ms2.Ui.Hud;

/// <summary>
/// Where a part of a movie file stands on its own timeline, for a part the engine draws: the frame, and the stretch it runs through.
/// The places, sizes and colours of the frames stay in the file; what draws the part reads them there by <see cref="Frame"/>.
/// </summary>
public sealed class Reel(int frame = 0)
{
    /// <summary>The movies' frames per second.</summary>
    public const double Fps = 60;

    int first = frame, last = frame;
    bool loops;
    double ms;

    /// <summary>The frame shown now, counted from 0.</summary>
    public int Frame { get; private set; } = frame;
    public bool Moving { get; private set; }

    /// <summary>Stands still at <paramref name="frame"/>.</summary>
    public void Stop(int frame)
    {
        first = last = Frame = frame;
        (loops, Moving, ms) = (false, false, 0);
    }

    /// <summary>Runs from <paramref name="from"/> to <paramref name="to"/> and stands there, or begins again with <paramref name="loop"/>.</summary>
    public void Play(int from, int to, bool loop = false)
    {
        (first, last, loops, ms) = (from, Math.Max(from, to), loop, 0);
        Frame = from;
        Moving = last > first;
    }

    /// <summary>Lets <paramref name="time"/> milliseconds pass; true when another frame is shown.</summary>
    public bool Step(double time)
    {
        if (!Moving) return false;
        ms += time;
        int n = (int)(ms * Fps / 1000 + 1e-6);                                  // whole frames since the first
        int at = first + n;
        if (loops)
        {
            int length = last - first + 1;
            if (n >= length) { ms -= n / length * (length * 1000 / Fps); at = first + n % length; }
        }
        else if (at >= last) { at = last; Moving = false; }
        if (at == Frame) return false;
        Frame = at;
        return true;
    }
}
