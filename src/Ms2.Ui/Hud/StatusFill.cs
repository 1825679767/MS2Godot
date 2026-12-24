namespace Ms2.Ui.Hud;

/// <summary>
/// The fill of the main bar's HP and SP (ours): it goes to its new height at one speed over <see cref="MoveMs"/>, up and down
/// alike, from the height it has then. Nothing trails behind it. Measured on the running bar of both data sets, frame by frame.
/// Plain values, nothing allocated; <see cref="Step"/> does nothing while the fill rests.
/// </summary>
public sealed class StatusFill
{
    public const double MoveMs = 100;
    /// <summary>The height of a full bar, and that of an empty one.</summary>
    public const double Full = 152, Least = 1;

    double from = Least, to = Least, at;

    /// <summary>The height drawn now.</summary>
    public double Height { get; private set; } = Least;
    public bool Moving { get; private set; }

    static double HeightOf(double share) => Math.Max(Least, Full * (double.IsNaN(share) ? 0 : Math.Clamp(share, 0, 1)));

    /// <summary>Shows <paramref name="share"/> (0 to 1) at once.</summary>
    public void Set(double share)
    {
        Height = from = to = HeightOf(share);
        Moving = false;
    }

    /// <summary>Moves to <paramref name="share"/> (0 to 1) from the height shown now.</summary>
    public void Go(double share)
    {
        double h = HeightOf(share);
        if (h == to) return;
        (from, to, at) = (Height, h, 0);
        Moving = Height != h;
    }

    /// <summary>Lets <paramref name="ms"/> pass; true when another height is shown.</summary>
    public bool Step(double ms)
    {
        if (!Moving) return false;
        at += ms;
        if (at >= MoveMs - 1e-6) (Height, Moving) = (to, false);
        else Height = from + (to - from) * at / MoveMs;
        return true;
    }
}
