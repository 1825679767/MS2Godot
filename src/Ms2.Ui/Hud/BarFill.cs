namespace Ms2.Ui.Hud;

/// <summary>
/// The moving fill of a native bar (ours): a front in the bar's colour and a trail behind it in a second colour, as wide as their
/// share of the bar. A change moves both to the new width over <see cref="MoveMs"/> from the widths they have then: the edge in
/// the lead starts fast and slows down, the other starts slowly and catches up. On a loss the front leads, so the trail shows what
/// was lost; on a gain the trail leads. Two thin lights sit at the edges and fade while they move.
/// The times and curves are measured on the running target bar of both data sets, frame by frame.
/// Plain values, nothing allocated; <see cref="Step"/> does nothing while the fill rests.
/// </summary>
public sealed class BarFill
{
    public const double MoveMs = 300;
    /// <summary>A new width nearer to the front than this is shown at once, front and trail.</summary>
    public const double Jump = 3;

    /// <summary>The bar's width when full, and the width an empty bar still has.</summary>
    public readonly double Full, Least;

    double frontFrom, trailFrom, to, at, asked;
    bool gain, jumped;

    public BarFill(double full, double least = 1)
    {
        Full = full;
        Least = least;
        Front = Trail = to = least;
    }

    /// <summary>The widths drawn now.</summary>
    public double Front { get; private set; }
    public double Trail { get; private set; }
    /// <summary>How bright the two edge lights are, 0 when the fill rests.</summary>
    public double Light { get; private set; }
    public bool Moving { get; private set; }
    /// <summary>It stands at nothing.</summary>
    public bool Empty => !Moving && Front <= Least;

    double WidthOf(double share) => Math.Max(Least, Full * (double.IsNaN(share) ? 0 : Math.Clamp(share, 0, 1)));

    /// <summary>Shows <paramref name="share"/> (0 to 1) at once; the next <see cref="Step"/> asks for the picture.</summary>
    public void Set(double share)
    {
        asked = share;
        At(WidthOf(share));
    }

    void At(double w)
    {
        Front = Trail = to = w;
        Light = 0;
        Moving = false;
        jumped = true;
    }

    /// <summary>Moves to <paramref name="share"/> (0 to 1) from the widths shown now.</summary>
    public void Go(double share)
    {
        double w = WidthOf(share);
        if (share == asked) return;
        asked = share;
        if (Math.Abs(w - Front) < Jump) { At(w); return; }
        gain = w > Front;
        (frontFrom, trailFrom, to, at) = (Front, Trail, w, 0);
        Moving = true;
        jumped = false;
    }

    /// <summary>Lets <paramref name="ms"/> pass; true when something has to be drawn again.</summary>
    public bool Step(double ms)
    {
        if (!Moving) { bool now = jumped; jumped = false; return now; }
        at += ms;
        if (at >= MoveMs - 1e-6)
        {
            Front = Trail = to;
            Light = 0;
            Moving = false;
            return true;
        }
        double t = at / MoveMs, lead = 1 - (1 - t) * (1 - t), follow = t * t;
        Front = frontFrom + (to - frontFrom) * (gain ? follow : lead);
        Trail = trailFrom + (to - trailFrom) * (gain ? lead : follow);
        Light = 1 - t;
        return true;
    }
}
