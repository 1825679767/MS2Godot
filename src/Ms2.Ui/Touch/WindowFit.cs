using System;
using Ms2.Formats.Options;

namespace Ms2.Ui.Touch;

/// <summary>How a window is drawn: as on a PC, filling a phone's screen, a tablet's window, large enough for a finger, or a phone's
/// panel at its own edge with the game beside it.</summary>
public enum WindowForm : byte { Pc, Phone, Tablet, Side }

/// <summary>A rectangle: a window's shown part in stage units, or an area of the screen in pixels.</summary>
public readonly record struct FitBox(float X, float Y, float W, float H)
{
    public float Right => X + W;
    public float Bottom => Y + H;

    public FitBox Union(FitBox o)
    {
        float x = MathF.Min(X, o.X), y = MathF.Min(Y, o.Y);
        return new(x, y, MathF.Max(Right, o.Right) - x, MathF.Max(Bottom, o.Bottom) - y);
    }

    /// <summary>The part it has in common with <paramref name="o"/>, where there is one.</summary>
    public FitBox Within(FitBox o)
    {
        float x = MathF.Max(X, o.X), y = MathF.Max(Y, o.Y);
        return new(x, y, MathF.Max(0f, MathF.Min(Right, o.Right) - x), MathF.Max(0f, MathF.Min(Bottom, o.Bottom) - y));
    }

    /// <summary>The area it has in common with <paramref name="o"/>.</summary>
    public float Common(FitBox o) =>
        MathF.Max(0f, MathF.Min(Right, o.Right) - MathF.Max(X, o.X)) * MathF.Max(0f, MathF.Min(Bottom, o.Bottom) - MathF.Max(Y, o.Y));

    /// <summary>It reaches over an edge of <paramref name="area"/> by more than <paramref name="slack"/>.</summary>
    public bool Leaves(FitBox area, float slack) =>
        X < area.X - slack || Y < area.Y - slack || Right > area.Right + slack || Bottom > area.Bottom + slack;
}

/// <summary>Where a movie's stage is drawn: its scale and the pixel its origin lies on.</summary>
public readonly record struct FitPlace(float Scale, float X, float Y)
{
    /// <summary>The pixels a box of the stage covers.</summary>
    public FitBox Of(FitBox box) => new(X + box.X * Scale, Y + box.Y * Scale, box.W * Scale, box.H * Scale);
}

/// <summary>
/// Port extension, not in the client: the size and place a window gets on a touch screen. The window itself is not changed; its
/// movie is drawn larger and moved, and a finger's place goes through the same transform.
/// </summary>
public static class WindowFit
{
    /// <summary>The largest a stage unit is drawn on a phone, so a small box does not fill the screen: a slot is 7.5 mm then.</summary>
    public const float MaxMmPerUnit = 0.14f;
    /// <summary>Free space between a window and the safe area's edge, and between two windows beside each other.</summary>
    public const float MarginMm = 0.8f;
    /// <summary>The smallest side of an item slot for a finger, and that side in stage units.</summary>
    public const float SlotMm = 7f, SlotUnits = 54f;
    /// <summary>A window that covers this much of its stage in both directions is a full screen of its own: it is not drawn larger.</summary>
    public const float FullPart = 0.95f;

    /// <summary>The short and the long side a full screen of its own keeps in stage units: on a smaller stage its parts run into
    /// each other.</summary>
    public const float FullShort = 720f, FullLong = 1024f;

    /// <summary>Pixels in a millimetre, as the controls count them.</summary>
    public static float PxPerMm(float width, float height, float dpi) => TouchLayout.Density(width, height, dpi);

    /// <summary>Whether the size of the screen has a say in <see cref="FormOf"/>. Where it has none nobody needs to measure the screen.</summary>
    public static bool BySize(TouchOptions.Mode mode, bool touchDevice) => touchDevice && mode is not (TouchOptions.Mode.Off or TouchOptions.Mode.On);

    public static WindowForm FormOf(TouchOptions.Mode mode, bool touchDevice, float shortSideMm) => mode switch
    {
        TouchOptions.Mode.Off => WindowForm.Pc,
        TouchOptions.Mode.On => WindowForm.Phone,
        _ => !touchDevice ? WindowForm.Pc : TouchOptions.IsPhone(shortSideMm) ? WindowForm.Phone : WindowForm.Tablet,
    };

    /// <summary>Whether a window with a layout of its own for a phone opens in it: never while the player asks for the original
    /// windows, which are then only drawn larger.</summary>
    public static bool OwnLayout(TouchOptions.Mode mode, bool touchDevice, float shortSideMm, bool original) =>
        !original && FormOf(mode, touchDevice, shortSideMm) == WindowForm.Phone;

    /// <summary>The part of the screen windows may cover: inside the safe area, with the margin. The wider side inset counts on both
    /// sides, so a window is in the screen's middle whichever way the phone is turned.</summary>
    public static FitBox Area(float width, float height, float left, float top, float right, float bottom, float pxPerMm)
    {
        float side = MathF.Ceiling(MathF.Max(left, right)), m = MathF.Round(MarginMm * pxPerMm);
        float w = MathF.Max(1f, width - 2f * (side + m)), y = MathF.Ceiling(top) + m;
        return new FitBox((width - w) * 0.5f, y, w, MathF.Max(1f, height - MathF.Ceiling(bottom) - m - y));
    }

    /// <summary>What of the box is on the stage covers it: a screen's parts may reach over the stage's edges.</summary>
    public static bool IsFull(FitBox box, float stageW, float stageH) =>
        MathF.Min(box.Right, stageW) - MathF.Max(box.X, 0f) >= stageW * FullPart && MathF.Min(box.Bottom, stageH) - MathF.Max(box.Y, 0f) >= stageH * FullPart;

    /// <summary>The largest scale a window is drawn at: on a phone a readable one, on a tablet the one that makes a slot
    /// <see cref="SlotMm"/>; never less than the PC's.</summary>
    public static float MaxScale(WindowForm form, float pcScale, float pxPerMm) =>
        MathF.Max(pcScale, pxPerMm * (form == WindowForm.Tablet ? SlotMm / SlotUnits : MaxMmPerUnit));

    /// <summary>The scale of a full screen of its own: its stage gets smaller instead, so it still covers the screen.</summary>
    public static float FullScale(WindowForm form, float pcScale, float pxPerMm, float width, float height, float stageLong = FullLong, float stageShort = FullShort) =>
        MathF.Max(pcScale, MathF.Min(MaxScale(form, pcScale, pxPerMm), MathF.Min(height / stageShort, width / stageLong)));

    /// <summary>The part of the screen's width an npc's talk is laid out for: between the safe edges, in their middle, and no wider
    /// than its movie draws large (a client wider than 2:1 gets the movie by its height, which is smaller).</summary>
    public static (float X, float Width) TalkPart(FitBox area, float height)
    {
        float w = MathF.Floor(MathF.Min(area.W, height * TalkWidest));
        return (area.X + (area.W - w) * 0.5f, w);
    }
    const float TalkWidest = 1.98f;

    /// <summary>The part of a window the eye takes for its edges: its own size (<paramref name="own"/>) where the movie tells it well,
    /// what it shows (<paramref name="shown"/>) otherwise. Ornaments that hang over the edge do not count, nor does a side of its
    /// size where nothing is drawn (the trade window's right one). A size told right but beside what is drawn (the treasure map's)
    /// is where it is drawn.</summary>
    public static FitBox Frame(FitBox own, FitBox shown)
    {
        if (own.Common(shown) < FramePart * MathF.Max(own.W * own.H, shown.W * shown.H)) return shown;
        var frame = own.Within(shown);
        if (Beside(own.X, own.Right, shown.X, shown.Right)) frame = frame with { X = shown.X, W = shown.W };
        if (Beside(own.Y, own.Bottom, shown.Y, shown.Bottom)) frame = frame with { Y = shown.Y, H = shown.H };
        return frame;
    }

    // both ends lie off to the same side, and the length is the same: an ornament over one edge makes it another
    static bool Beside(float from, float to, float shownFrom, float shownTo) =>
        (from - shownFrom) * (to - shownTo) > 0f && MathF.Abs(to - from - (shownTo - shownFrom)) <= SameLength;
    const float SameLength = 1f;
    const float FramePart = 0.7f;

    /// <summary>A window alone, with its frame in the middle of the area and all it shows inside it: an ornament over one edge
    /// makes it a little smaller. Where that would take more than <see cref="MiddlePart"/> leaves, the middle gives way instead.</summary>
    public static FitPlace One(FitBox box, FitBox frame, FitBox area, float max)
    {
        float midX = frame.X + frame.W * 0.5f, midY = frame.Y + frame.H * 0.5f;
        float all = MathF.Min(area.W / MathF.Max(1f, box.W), area.H / MathF.Max(1f, box.H));
        float middle = MathF.Min(area.W / MathF.Max(1f, 2f * MathF.Max(midX - box.X, box.Right - midX)),
            area.H / MathF.Max(1f, 2f * MathF.Max(midY - box.Y, box.Bottom - midY)));
        float s = MathF.Min(max, middle >= all * MiddlePart ? middle : all);
        float x = area.X + (area.W - frame.W * s) * 0.5f + (box.X - frame.X) * s, y = area.Y + (area.H - frame.H * s) * 0.5f + (box.Y - frame.Y) * s;
        return At(frame, s, Inside(x, area.X, area.Right - box.W * s) + (frame.X - box.X) * s, Inside(y, area.Y, area.Bottom - box.H * s) + (frame.Y - box.Y) * s);
    }
    const float MiddlePart = 0.85f;

    static float Inside(float at, float from, float to) => Math.Clamp(at, from, MathF.Max(from, to));

    /// <summary>A list that opened at a finger: its corner lies at that point, moved as far as the area needs.</summary>
    public static FitPlace Anchored(FitBox box, float atX, float atY, FitBox area, float max)
    {
        float s = MathF.Min(max, MathF.Min(area.W / MathF.Max(1f, box.W), area.H / MathF.Max(1f, box.H)));
        return At(box, s, Math.Clamp(atX, area.X, MathF.Max(area.X, area.Right - box.W * s)),
            Math.Clamp(atY, area.Y, MathF.Max(area.Y, area.Bottom - box.H * s)));
    }

    /// <summary>How far a window goes up so that a part of it (<paramref name="top"/> to <paramref name="bottom"/>, where they are
    /// with no lift) ends above <paramref name="end"/>; its top edge stays on the screen's side of <paramref name="start"/>.</summary>
    public static float Lift(float top, float bottom, float start, float end) =>
        MathF.Round(MathF.Max(0f, MathF.Min(bottom - end, top - start)));

    /// <summary>Two windows that belong together: beside each other at one scale, the tops of their frames in line, in the middle of
    /// the area.</summary>
    public static (FitPlace Left, FitPlace Right) Pair(FitBox left, FitBox leftFrame, FitBox right, FitBox rightFrame, FitBox area, float max, float gap)
    {
        float over = MathF.Max(leftFrame.Y - left.Y, rightFrame.Y - right.Y);
        float tall = MathF.Max(1f, over + MathF.Max(left.Bottom - leftFrame.Y, right.Bottom - rightFrame.Y));
        float s = MathF.Min(max, MathF.Min((area.W - gap) / MathF.Max(1f, left.W + right.W), area.H / tall));
        float x = area.X + (area.W - gap - (left.W + right.W) * s) * 0.5f, y = area.Y + (area.H - tall * s) * 0.5f + over * s;
        return (At(leftFrame, s, x + (leftFrame.X - left.X) * s, y), At(rightFrame, s, x + left.W * s + gap + (rightFrame.X - right.X) * s, y));
    }

    /// <summary>A tablet's window: larger than on a PC where that fits, at the place it has there (the same share of the free space
    /// on each side), inside the area.</summary>
    public static FitPlace Placed(FitBox box, FitPlace pc, float width, float height, FitBox area, float max)
    {
        float s = MathF.Min(max, MathF.Min(area.W / MathF.Max(1f, box.W), area.H / MathF.Max(1f, box.H)));
        var at = pc.Of(box);
        return At(box, s, Share(at.X, width - at.W, area.X, area.W - box.W * s), Share(at.Y, height - at.H, area.Y, area.H - box.H * s));
    }

    static float Share(float at, float free, float from, float room) =>
        from + (free > 0f ? Math.Clamp(at / free, 0f, 1f) : 0.5f) * MathF.Max(0f, room);

    /// <summary>A window moved by a drag: it stays inside the area.</summary>
    public static FitPlace Moved(FitBox box, FitPlace from, float dx, float dy, FitBox area)
    {
        var at = from.Of(box);
        return At(box, from.Scale, Math.Clamp(at.X + dx, area.X, MathF.Max(area.X, area.Right - at.W)),
            Math.Clamp(at.Y + dy, area.Y, MathF.Max(area.Y, area.Bottom - at.H)));
    }

    // the box's corner lies on a whole pixel, so the edges of two windows beside each other are in line
    static FitPlace At(FitBox box, float s, float x, float y) => new(s, MathF.Round(x) - box.X * s, MathF.Round(y) - box.Y * s);
}
