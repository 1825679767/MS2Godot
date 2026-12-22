using System;

namespace Ms2.Ui.Items;

/// <summary>Where an item tooltip stands beside its owner. The rule was measured on the running original over the owner's place,
/// the align and the kind of tooltip (stage units); <see cref="TooltipPlacement"/> then gets its say as for every other tooltip.</summary>
public static class ItemTooltipSpot
{
    /// <summary>The align of a tooltip whose data names none.</summary>
    public const int NoAlign = -1;
    const int LeftFirst = 5, RightFirst = 6;
    /// <summary>A tooltip starts this far above its owner, and never above this line.</summary>
    const double Rise = 24, Top = 60;

    public static (double X, double Y) Of(ItemTooltipLayout tip, (double X, double Y, double W, double H) owner, int align, double stageW, double stageH)
        => Of(tip.Width, tip.Height, tip.Flush, tip.IsCompare, owner, align, stageW, stageH);

    /// <param name="flush">Starts at the owner's own height.</param>
    /// <param name="compare">Two tooltips side by side: right of the owner while there is room, whatever the align.</param>
    public static (double X, double Y) Of(double w, double h, bool flush, bool compare, (double X, double Y, double W, double H) owner,
        int align, double stageW, double stageH)
    {
        double right = owner.X + owner.W, left = owner.X - w, x;
        bool above = !compare && TooltipPlacement.AboveOwner(align);
        int side = compare || align == NoAlign ? RightFirst : align;
        if (above) x = owner.X;
        else if (side == RightFirst) x = right + w > stageW && left >= 0 ? left : right;     // with room on neither side it ends at the right edge
        else if (side == LeftFirst) x = left >= 0 ? left : right;
        else x = left;
        x = Math.Floor(Math.Clamp(x, 0, Math.Max(0, stageW - w)));

        double y = owner.Y - (flush ? 0 : Rise) - (above ? h : 0);
        if (y < Top) y = Top;
        else if (y + h > stageH) y = Math.Max(0, stageH - h);
        return TooltipPlacement.Fix(x, Math.Floor(y), w, h, owner, align, stageW, stageH);
    }
}
