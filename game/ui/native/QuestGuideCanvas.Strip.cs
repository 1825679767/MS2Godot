using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>What the quest tracker draws in a phone's compact panel only: the strip with one quest, the button that closes the
/// list, and the arrow below a list that goes on.</summary>
public sealed partial class QuestGuideCanvas
{
    /// <summary>The strip's ground stays even up to here, then fades to nothing at the right end, in so many steps.</summary>
    const float StripEven = 0.35f;
    const int StripSteps = 10;
    const float ArrowWidth = 14, ArrowHeight = 6;
    static readonly Color StripGround = new(12 / 255f, 15 / 255f, 13 / 255f, 0.62f), Accent = new("ffbf37"), MoreColor = new(1, 1, 1, 0.8f);
    static readonly Vector2[] stripPoints = StripPoints();
    static readonly Color[] stripColors = StripColors();
    static readonly int[] stripCorners = StripCorners();
    static readonly Vector2[] morePoints = new Vector2[3];
    static readonly Color[] moreColors = { MoreColor, MoreColor, MoreColor };

    DrawLayer more, strip;

    static float StripShare(int i) => i == 0 ? 0 : StripEven + (1 - StripEven) * (i - 1) / StripSteps;

    static Vector2[] StripPoints()
    {
        var points = new Vector2[(StripSteps + 2) * 2];
        for (int i = 0; i < StripSteps + 2; i++)
        {
            float x = StripShare(i) * (float)CompactPanel.Width;
            points[2 * i] = points[2 * i + 1] = new Vector2(x, 0);
        }
        return points;
    }

    static Color[] StripColors()
    {
        var colors = new Color[(StripSteps + 2) * 2];
        for (int i = 0; i < StripSteps + 2; i++)
            colors[2 * i] = colors[2 * i + 1] = StripGround with { A = StripGround.A * (1 - Mathf.SmoothStep(StripEven, 1, StripShare(i))) };
        return colors;
    }

    static int[] StripCorners()
    {
        var corners = new int[(StripSteps + 1) * 6];
        for (int i = 0, n = 0; i <= StripSteps; i++)
            foreach (int c in new[] { 0, 1, 2, 2, 1, 3 }) corners[n++] = 2 * i + c;
        return corners;
    }

    void FillStrip()
    {
        strip.Clear();
        if (guide.Strip is not { } s) return;
        float high = (float)guide.StripHigh;
        for (int i = 1; i < stripPoints.Length; i += 2) stripPoints[i].Y = high;
        RenderingServer.CanvasItemAddTriangleArray(strip.Id, stripCorners, stripPoints, stripColors);
        RenderingServer.CanvasItemAddRect(strip.Id, new Rect2(0, 0, (float)NativeQuestGuide.AccentWidth, high), Accent);
        DrawGrowing(strip, Narrow(titleText, (float)NativeQuestGuide.StripTextWidth), s.Title, At(NativeQuestGuide.StripTextX, s.TitleY));
        if (s.Goal != null) DrawGrowing(strip, Narrow(goalText, (float)NativeQuestGuide.StripTextWidth), s.Goal, At(NativeQuestGuide.StripTextX, s.GoalY));
    }

    /// <summary>What the open list has beside its page buttons.</summary>
    void FillCompactBar(bool compact)
    {
        more.Clear();
        if (!compact)
        {
            if (listFold.State != null) Hide(listFold);
            return;
        }
        var at = guide.PlaceOf(guide.ListFold);
        RenderingServer.CanvasItemSetTransform(listFold.Layer.Id, new Transform2D(0, At(at.X - NativeQuestGuide.FoldPlace.X, at.Y - guide.BarY - NativeQuestGuide.FoldPlace.Y)));
        Show(listFold, States[guide.LookOf(guide.ListFold)]);
        if (!guide.MoreFollow) return;
        float x = (float)CompactPanel.Width / 2, y = (float)(guide.MoreY - guide.BarY);
        (morePoints[0], morePoints[1], morePoints[2]) = (new(x - ArrowWidth / 2, y), new(x + ArrowWidth / 2, y), new(x, y + ArrowHeight));
        RenderingServer.CanvasItemAddPolygon(more.Id, morePoints, moreColors);
    }
}
