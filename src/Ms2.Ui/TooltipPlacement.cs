namespace Ms2.Ui;

/// <summary>
/// The host's fix to where the tooltip movie (CommonTooltip) put a new tooltip, applied after the root's createTooltip
/// (<see cref="TooltipController"/>). Tooltip.setPositionInStage keeps the tooltip below the top strip (getClipY, 60) and
/// checks the bottom only when the top was not moved: a tooltip taller than the stage less 60 ran off the bottom, and a
/// bottom-aligned tooltip (alignBottom, above its owner) whose owner is near the top was pushed down over the owner.
/// Every other placement is left as the movie made it.
/// </summary>
public static class TooltipPlacement
{
    /// <summary>Align.ALIGN_BOTTOMLEFT, ALIGN_BOTTOMRIGHT and ALIGN_BOTTOM: Tooltip.alignBottom, above the owner.</summary>
    public static bool AboveOwner(int align) => align is 7 or 8 or 9;

    /// <summary>
    /// The tooltip's place for its placed rect (<paramref name="x"/>, <paramref name="y"/>, <paramref name="w"/>,
    /// <paramref name="h"/>), the owner rect, the tooltip's align and the stage size: a tooltip above its owner that covers
    /// it goes below the owner when it fits there; one past the stage's bottom is moved up to end at it (its top at 0 when
    /// it is taller than the stage). <paramref name="w"/> counts only for a tooltip above its owner (<see cref="AboveOwner"/>).
    /// </summary>
    public static (double X, double Y) Fix(double x, double y, double w, double h, (double X, double Y, double W, double H) owner,
        int align, double stageW, double stageH)
    {
        bool covers = x < owner.X + owner.W && x + w > owner.X && y < owner.Y + owner.H && y + h > owner.Y;
        if (AboveOwner(align) && covers && owner.Y + owner.H + h <= stageH) y = owner.Y + owner.H;
        if (y + h > stageH) y = System.Math.Max(0, stageH - h);
        return (x, y);
    }

    /// <summary>Port extension, not in the client: <paramref name="x"/> moved off the strips at the stage's sides a touch screen
    /// keeps clear. One wider than the rest starts at its left edge.</summary>
    public static double Clear(double x, double w, (double Left, double Right) sides, double stageW)
        => System.Math.Max(sides.Left, System.Math.Min(x, stageW - sides.Right - w));
}
