using System;

namespace Ms2.Ui.Touch;

/// <summary>
/// Port extension, not in the client: the game menu's icons as a finger needs them. Each has a cell of at least
/// <see cref="FingerMm"/> and is drawn as much larger as its cell is; the client's own places are 56 by 60 stage units. The bottom
/// row keeps the client's line, the icons above it stand in rows of the same columns. All lengths are stage units but for those in mm.
/// </summary>
public static class TouchMenu
{
    /// <summary>The least side of a cell, millimetres: that of the smallest touch button.</summary>
    public const float FingerMm = TouchLayout.MinOtherMm;
    /// <summary>The client's step from one icon to the next and from one row to the next, and the height of a row with its names.</summary>
    public const float Step = 56f, RowStep = 60f, RowHeight = 66f;
    /// <summary>How far over the window's bottom edge the bottom row ends (in the client), and how far the cells stay from the side.</summary>
    public const float Foot = 40f, Edge = 6f;
    /// <summary>An icon's button, from the icon's own origin.</summary>
    public const float Button = 37f;
    public const int Columns = 6;

    /// <summary>A cell's width in whole pixels.</summary>
    public static float Cell(float unit, float pxPerMm) => MathF.Ceiling(MathF.Max(Step * unit, FingerMm * pxPerMm) - .01f);
    /// <summary>The middle of a cell on a whole pixel. Halves always go up: a cell is often an odd number of pixels wide, and to the
    /// even number the steps between the icons would be one pixel too short and one too long by turns.</summary>
    public static float Middle(float left, float cell) => MathF.Floor(left + cell * .5f + .5f);
    /// <summary>How much larger than the client's an icon is.</summary>
    public static float Scale(float unit, float pxPerMm) => unit <= 0f ? 1f : Cell(unit, pxPerMm) / (Step * unit);
    /// <summary>How far the bottom row, or that many pixels more with the rows above it, reaches up from the window's edge.</summary>
    public static float Top(float unit, float pxPerMm, bool row, bool above)
    {
        if (unit <= 0f) return 0f;
        float scale = Scale(unit, pxPerMm);
        return (Foot + (row ? RowHeight * scale : 0f) + (above ? RowStep * scale : 0f)) * unit;
    }
    /// <summary>The rows <paramref name="icons"/> icons take.</summary>
    public static int Rows(int icons) => (icons + Columns - 1) / Columns;
}
