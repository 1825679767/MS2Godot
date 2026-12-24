namespace Ms2.Ui.Hud;

/// <summary>
/// How far a mask's outline reaches in one pixel row, for a picture the engine draws in rows because the movie cuts it with a shape
/// that is no rectangle: the bright line on the edge of the main bar's HP and SP halves. One stretch a row; the halves are bows that
/// no row meets twice.
/// </summary>
public sealed class OutlineRows(double[] xs, double[] ys)
{
    /// <summary>The left and right end of the outline at height <paramref name="y"/>, null above and below it.</summary>
    public (double Left, double Right)? At(double y)
    {
        double left = double.PositiveInfinity, right = double.NegativeInfinity;
        for (int i = 0, j = ys.Length - 1; i < ys.Length; j = i++)
        {
            if (ys[i] <= y == ys[j] <= y) continue;                             // the edge does not cross this height
            double x = xs[i] + (y - ys[i]) / (ys[j] - ys[i]) * (xs[j] - xs[i]);
            left = Math.Min(left, x);
            right = Math.Max(right, x);
        }
        return right > left ? (left, right) : null;
    }
}
