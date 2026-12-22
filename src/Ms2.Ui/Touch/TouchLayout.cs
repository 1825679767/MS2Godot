using System;

namespace Ms2.Ui.Touch;

/// <summary>The touch controls' buttons. The eight arc places come first, so a place's button is <c>(TouchButton)place</c>.</summary>
public enum TouchButton : sbyte
{
    None = -1,
    Slot1, Slot2, Slot3, Slot4, Slot5, Slot6, Slot7, Slot8,
    Attack, Jump, Interact, Dash, Item1, Item2, NextTarget, Page, Cancel,
}

/// <summary>One button of the layout, as data: its centre in millimetres from the arc's pivot (x to the screen's middle, y up)
/// and its diameter in millimetres, at the size setting 100 %.</summary>
public readonly record struct TouchPlace(TouchButton Button, float X, float Y, float Size);

/// <summary>
/// Port extension, not in the client: where the touch controls sit. The places are data in millimetres (<see cref="Default"/>),
/// anchored to the screen's bottom corner inside the safe area; <see cref="Resolve"/> gives the pixels for a window, a pixel
/// density, a size setting and the left-handed mirror. The large button (quick slot 1) is the arc's pivot, slots 2 to 4 are the
/// inner ring and 5 to 8 the outer one, and the other buttons lie outside them, all in the reach of a thumb that rests in the corner.
/// </summary>
public sealed class TouchLayout
{
    /// <summary>The arc's places (quick slots per page) and the pages of the 22 quick slots.</summary>
    public const int Places = 8, Pages = 3, Slots = 22;
    public const int Buttons = (int)TouchButton.Cancel + 1;
    /// <summary>The smallest arc button and the smallest other button, in millimetres.</summary>
    public const float MinArcMm = 9f, MinOtherMm = 7f;
    /// <summary>The size setting's range in percent; its low end gives the smallest sizes.</summary>
    public const int SizeMin = 90, SizeMax = 150, SizeDefault = 100, SizeStep = 10;

    const float PivotX = 16.5f, PivotY = 15.5f;   // the large button's centre from the corner, mm: clear of the menu's icons
    const float StickMm = 11f;                    // the stick's radius

    /// <summary>The standard layout.</summary>
    public static readonly TouchPlace[] Default =
    {
        new(TouchButton.Slot1, 0f, 0f, 15f),
        At(TouchButton.Slot2, 176f, 14.6f, 10f), At(TouchButton.Slot3, 131f, 14.6f, 10f), At(TouchButton.Slot4, 86f, 14.6f, 10f),
        At(TouchButton.Slot5, 177f, 25.8f, 10f), At(TouchButton.Slot6, 153.3f, 25.8f, 10f), At(TouchButton.Slot7, 129.6f, 25.8f, 10f),
        At(TouchButton.Slot8, 106f, 25.8f, 10f),   // the ring ends below the quest guide
        At(TouchButton.Attack, 177.5f, 36.8f, 9f), At(TouchButton.Jump, 162.8f, 36.8f, 9f), At(TouchButton.Dash, 149f, 36.2f, 8f),
        At(TouchButton.Interact, 135.5f, 36f, 8f), At(TouchButton.NextTarget, 122.3f, 36f, 8f),
        At(TouchButton.Item1, 134f, 45f, 8f), At(TouchButton.Item2, 146f, 45f, 8f),   // left of the quest guide
        At(TouchButton.Page, 53f, 18.1f, 8f), At(TouchButton.Cancel, 120f, 47f, 10f),
    };

    static TouchPlace At(TouchButton b, float degrees, float radius, float size)
    {
        float a = degrees * MathF.PI / 180f;
        return new(b, -MathF.Cos(a) * radius, MathF.Sin(a) * radius, size);
    }

    readonly float[] x = new float[Buttons], y = new float[Buttons], r = new float[Buttons];
    readonly bool[] shown = new bool[Buttons];

    /// <summary>Pixels per millimetre before the size setting, for the distances a finger moves.</summary>
    public float PxPerMm { get; private set; } = 4f;
    /// <summary>The size in force (1 = 100 %), after the fit to the window.</summary>
    public float Scale { get; private set; } = 1f;
    public float Width { get; private set; }
    public float Height { get; private set; }
    public float StickRadius { get; private set; }
    public bool Mirrored { get; private set; }
    /// <summary>The arc's pivot (the large button's centre) and the radius the arc's own area reaches to.</summary>
    public float PivotPxX { get; private set; }
    public float PivotPxY { get; private set; }
    public float ArcReach { get; private set; }
    /// <summary>Raised by each <see cref="Resolve"/> and <see cref="Show"/> that changed something.</summary>
    public int Version { get; private set; }

    public float X(TouchButton b) => x[(int)b];
    public float Y(TouchButton b) => y[(int)b];
    public float Radius(TouchButton b) => r[(int)b];
    public bool Shown(TouchButton b) => b != TouchButton.None && shown[(int)b];

    public void Show(TouchButton b, bool on)
    {
        if (shown[(int)b] == on) return;
        shown[(int)b] = on;
        Version++;
    }

    /// <summary>The largest short side the layout counts with, a 10 inch tablet's. A window on a monitor (or a screen that names too
    /// low a density) is laid out as that tablet: by the monitor's own density the buttons were a small heap under the menu's icons.</summary>
    public const float ShortSideMm = 150f;

    /// <summary>Places every button for a window of <paramref name="width"/> x <paramref name="height"/> pixels with the safe area's
    /// insets. A size that does not fit the window's height is lowered, never below the smallest sizes. The wider side inset
    /// counts on both sides: a phone turned round keeps every button in its place, and the menu's icons in the corner stay clear.</summary>
    public void Resolve(float width, float height, float dpi, int sizePercent, bool mirrored,
        float insetLeft = 0f, float insetTop = 0f, float insetRight = 0f, float insetBottom = 0f, TouchPlace[] places = null)
    {
        places ??= Default;
        PxPerMm = MathF.Max(MathF.Max(1f, dpi / 25.4f), MathF.Min(width, height) / ShortSideMm);
        float top = 0f, side = 0f;
        foreach (var p in places)
        {
            if (p.Button == TouchButton.Cancel) continue;   // placed in the window by itself below
            top = MathF.Max(top, PivotY + p.Y + p.Size * 0.5f);
            side = MathF.Max(side, PivotX + p.X + p.Size * 0.5f);
        }
        float insetSide = MathF.Max(insetLeft, insetRight);
        float want = Math.Clamp(sizePercent, SizeMin, SizeMax) / 100f;
        float fit = MathF.Min((height - insetTop - insetBottom) / (top * PxPerMm), (width - 2f * insetSide) * 0.5f / (side * PxPerMm));
        Scale = MathF.Max(SizeMin / 100f, MathF.Min(want, fit));
        float mm = PxPerMm * Scale;
        Width = width;
        Height = height;
        Mirrored = mirrored;
        StickRadius = StickMm * mm;
        PivotPxX = mirrored ? insetSide + PivotX * mm : width - insetSide - PivotX * mm;
        PivotPxY = height - insetBottom - PivotY * mm;
        ArcReach = 0f;
        foreach (var p in places)
        {
            int i = (int)p.Button;
            r[i] = p.Size * 0.5f * mm;
            x[i] = PivotPxX + (mirrored ? p.X : -p.X) * mm;
            y[i] = PivotPxY - p.Y * mm;
            if (p.Button == TouchButton.Cancel) y[i] = MathF.Max(y[i], insetTop + r[i]);
            if (i < Places) ArcReach = MathF.Max(ArcReach, MathF.Sqrt(p.X * p.X + p.Y * p.Y) * mm + r[i]);
        }
        Version++;
    }

    /// <summary>The shown button under a point: the one whose centre is nearest for its size, with a tenth of its radius to spare.</summary>
    public TouchButton Hit(float px, float py)
    {
        var best = TouchButton.None;
        float bestAt = 1.1f * 1.1f;
        for (int i = 0; i < Buttons; i++)
        {
            if (!shown[i] || i == (int)TouchButton.Cancel || r[i] <= 0f) continue;
            float dx = px - x[i], dy = py - y[i], at = (dx * dx + dy * dy) / (r[i] * r[i]);
            if (at < bestAt) { bestAt = at; best = (TouchButton)i; }
        }
        return best;
    }

    public bool Over(TouchButton b, float px, float py, float grow = 1.1f)
    {
        float dx = px - X(b), dy = py - Y(b), reach = Radius(b) * grow;
        return dx * dx + dy * dy <= reach * reach;
    }

    /// <summary>The point lies in the arc's own area, so a finger there turns pages and never the camera.</summary>
    public bool InArc(float px, float py)
    {
        float dx = px - PivotPxX, dy = py - PivotPxY;
        return dx * dx + dy * dy <= ArcReach * ArcReach;
    }

    /// <summary>The third of the window where the stick appears: the side away from the arc.</summary>
    public bool InStickZone(float px) => Mirrored ? px >= Width * 2f / 3f : px < Width / 3f;
}
