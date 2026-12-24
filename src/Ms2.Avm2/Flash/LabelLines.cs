using System;

namespace Ms2.Ui;

/// <summary>
/// Where a text field's label puts its lines, in label pixels (Godot-free so it can be tested; TextNode's layout and its line
/// spacing use it). The client starts each line IRound(lineHeight + leading) twips below the one before
/// (ParagraphFormatter::FinalizeLine, sfr_render_03b.cpp:1743), whole twips of the field; the label is the field scaled by the UI
/// scale, so that advance is a fractional number of label pixels at a scale that is not a whole multiple (1.5 at 1920x1080).
/// </summary>
public static class LabelLines
{
    /// <summary>The label's line spacing that makes its line box (<paramref name="fontHeight"/>) plus it the client's line advance
    /// (<paramref name="advance"/> field units) at <paramref name="labelScale"/> field units per label pixel.</summary>
    public static float Spacing(double advance, double labelScale, float fontHeight) => (float)(advance / labelScale - fontHeight);

    /// <summary>
    /// A line's pitch: its box (its ascent plus descent, at least the font height) plus the spacing. <paramref name="exact"/>:
    /// the exact spacing, as LineFace draws the lines; otherwise as a Godot label places the lines it draws itself
    /// (Label::get_layout_data: the font height and the line spacing truncated to whole pixels), each line lower than the
    /// client's by the fraction.
    /// </summary>
    public static double Pitch(double ascent, double descent, float fontHeight, float spacing, bool exact) =>
        Math.Max(ascent + descent, Whole(fontHeight, exact)) + Whole(spacing, exact);

    /// <summary>
    /// True when LineFace can draw the label's face, so the layout places its lines at the exact advance: no outline and no
    /// soft shadow the label draws itself. A shadow of no colour draws nothing, whatever its size (a new LabelSettings has
    /// shadow size 1 and a transparent shadow colour; only a field with a filter gets size 0, TextNode.ApplyFilters).
    /// </summary>
    public static bool Exact(int outlineSize, int shadowSize, float shadowAlpha) =>
        outlineSize <= 0 && (shadowSize <= 0 || shadowAlpha <= 0);

    /// <summary>
    /// True when LineFace draws the label's face and the label's own face is hidden: past one line at a fractional line or
    /// paragraph spacing, which the label would truncate (Label::get_layout_data), on a label whose face LineFace can draw
    /// (<see cref="Exact"/>). Then the lines are drawn where the layout puts them.
    /// </summary>
    public static bool FaceByLine(int outlineSize, int shadowSize, float shadowAlpha, int lineCount, float lineSpacing, float paragraphSpacing) =>
        Exact(outlineSize, shadowSize, shadowAlpha) && lineCount > 1
        && (lineSpacing != MathF.Truncate(lineSpacing) || paragraphSpacing != MathF.Truncate(paragraphSpacing));

    /// <summary>
    /// True when the label's own wrap breaks the text into other lines than the layout (the client's advance-based
    /// CheckWordWrap), on a label whose face LineFace can draw (<see cref="Exact"/>). The label's face would then show
    /// lines the layout, the shadow and the field's own numLines do not have (a word that fits the client's line but not
    /// the label's shaped one), so the face is drawn by line from the layout too. <paramref name="hung"/>: the layout has
    /// a break where the label's wrap has none (a hanging space, a Korean word kept whole): its lines differ even when the
    /// counts are the same (a word moved up a line, the last line kept).
    /// </summary>
    public static bool FaceByLayout(int outlineSize, int shadowSize, float shadowAlpha, bool wraps, bool hung, int layoutLines, int labelLines) =>
        Exact(outlineSize, shadowSize, shadowAlpha) && wraps && (hung || labelLines != layoutLines);

    /// <summary><paramref name="v"/> as the label takes it: itself when exact, truncated to a whole pixel otherwise.</summary>
    public static float Whole(float v, bool exact) => exact ? v : (int)v;
}
