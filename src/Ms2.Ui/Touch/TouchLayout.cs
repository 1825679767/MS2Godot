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

/// <summary>What of the interface lies in the corners: it grows with the interface and not with the screen.</summary>
/// <param name="Unit">Window pixels per stage unit, 0 with no interface.</param>
/// <param name="ByStick">The menu's icons stand in the stick's corner; else its bottom row is under the large button.</param>
/// <param name="Side">What the interface leaves free at either side (the option "HUD aspect limit"): the layout is
/// that of a screen without these sides.</param>
/// <param name="MapWidth">How far the minimap reaches from the upper right corner, in stage units.</param>
public readonly record struct TouchFloor(float Unit, bool ByStick = false, float Side = 0f,
    float MapWidth = TouchLayout.MapWidth, float MapBottom = TouchLayout.MapBottom);

/// <summary>
/// Port extension, not in the client: where the touch controls sit. The places are data in millimetres (<see cref="Default"/>),
/// anchored to the screen's bottom corner inside the safe area; <see cref="Resolve"/> gives the pixels for a window, a pixel
/// density, a size setting and the left-handed mirror. The large button (quick slot 1) is the arc's pivot, slots 2 to 4 are the
/// inner ring and 5 to 8 the outer one, and the other buttons lie outside them, all in the reach of a thumb that rests in the corner.
/// </summary>
public sealed class TouchLayout
{
    /// <summary>The arc's places (quick slots per page) and the pages of the 22 quick slots, in the full layout and in the compact one.</summary>
    public const int Places = 8, Pages = 3, CompactPlaces = 6, CompactPages = 4, Slots = 22;
    public const int Buttons = (int)TouchButton.Cancel + 1;
    /// <summary>The smallest arc button and the smallest other button, in millimetres.</summary>
    public const float MinArcMm = 9f, MinOtherMm = 7f;
    /// <summary>The size setting's range in percent; its low end gives the smallest sizes.</summary>
    public const int SizeMin = 90, SizeMax = 150, SizeDefault = 100, SizeStep = 10;

    const float PivotX = 16.5f, PivotY = 15.5f;   // the large button's centre from the corner, mm: clear of the menu's icons
    /// <summary>The same in a corner without the menu's icons: as far from the side as from the experience bars.</summary>
    const float CornerX = 11f, CornerY = 11f;
    const float StickMm = 11f;                    // the stick's radius
    /// <summary>Stage units: how far the experience bars reach up, and the minimap down and to the side.</summary>
    public const float BarsTop = 31f, MapBottom = 311f, MapWidth = 298f;
    /// <summary>One line of chat with its button, millimetres: it stands under the minimap.</summary>
    public const float ChatLineW = 30f, ChatLineH = 7f;

    /// <summary>The standard layout: three rings and a pair, each of one size and with <see cref="GapMm"/> between neighbours, along
    /// the ring and to the ring outside it; the large button has <see cref="InnerGapMm"/> all round. Every ring starts on the same
    /// line; the page button is level with slot 4.</summary>
    public static readonly TouchPlace[] Default =
    {
        new(TouchButton.Slot1, 0f, 0f, 15f),
        At(TouchButton.Slot2, 178f, 14.6f, 10f), At(TouchButton.Slot3, 133f, 14.6f, 10f), At(TouchButton.Slot4, 88f, 14.6f, 10f),
        At(TouchButton.Slot5, 178f, 25.8f, 10f), At(TouchButton.Slot6, 153f, 25.8f, 10f), At(TouchButton.Slot7, 128f, 25.8f, 10f),
        At(TouchButton.Slot8, 103f, 25.8f, 10f),
        At(TouchButton.Attack, 178f, 36.2f, 8.4f), At(TouchButton.Jump, 162.8f, 36.2f, 8.4f), At(TouchButton.Dash, 147.6f, 36.2f, 8.4f),
        At(TouchButton.Interact, 132.4f, 36.2f, 8.4f), At(TouchButton.NextTarget, 117.2f, 36.2f, 8.4f),
        At(TouchButton.Item1, 132f, 45.8f, 8.4f), At(TouchButton.Item2, 144f, 45.8f, 8.4f),
        new(TouchButton.Page, -10.88f, 14.59f, 8.4f), At(TouchButton.Cancel, 120f, 47f, 10f),
    };
    /// <summary>The layout for a corner without the menu's icons, nearer to the edge: the page button goes from there to the outer
    /// ring's end, a neighbour's distance after slot 8, and the target button beside the items, off the line of chat under the
    /// minimap.</summary>
    public static readonly TouchPlace[] Corner = InCorner();

    static TouchPlace[] InCorner()
    {
        var a = (TouchPlace[])Default.Clone();
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i].Button == TouchButton.Page) a[i] = At(TouchButton.Page, 79.7f, 25.8f, 8.4f);
            if (a[i].Button == TouchButton.NextTarget) a[i] = At(TouchButton.NextTarget, 156f, 45.8f, 8.4f);
        }
        return a;
    }

    /// <summary>A phone's own layout: the attack is the large button, round it the jump and two skills, then the dodge and four; one
    /// button for both items over the outer ring, the use button beside it and no other. A dot for each page stands outside
    /// the ring's upper end, in the order the finger turns them.</summary>
    public static readonly TouchPlace[] Compact =
    {
        new(TouchButton.Attack, 0f, 0f, 15f),
        At(TouchButton.Jump, 178f, 14.6f, 10f), At(TouchButton.Slot1, 133f, 14.6f, 10f), At(TouchButton.Slot2, 88f, 14.6f, 10f),
        At(TouchButton.Dash, 178f, 25.8f, 10f), At(TouchButton.Slot3, 153f, 25.8f, 10f), At(TouchButton.Slot4, 128f, 25.8f, 10f),
        At(TouchButton.Slot5, 103f, 25.8f, 10f), At(TouchButton.Slot6, 78f, 25.8f, 10f),
        At(TouchButton.Interact, 178f, 37f, 10f), At(TouchButton.Item1, 145f, 36.2f, 8.4f), At(TouchButton.Cancel, 120f, 47f, 10f),
    };
    const float DotAngle = 72f, DotStep = 4.2f, DotRadius = 32.6f, DotMm = .55f;

    /// <summary>The space between two neighbours of the standard layout, mm.</summary>
    public const float GapMm = 1.2f;
    /// <summary>The space between the large button and the ring round it, mm.</summary>
    public const float InnerGapMm = 2.1f;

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
    /// <summary>The centre of the stick at rest.</summary>
    public float StickX { get; private set; }
    public float StickY { get; private set; }
    /// <summary>The menu's icons stand in the stick's corner.</summary>
    public bool MenuByStick { get; private set; }
    public bool Mirrored { get; private set; }
    /// <summary>The layout is <see cref="Compact"/>.</summary>
    public bool IsCompact { get; private set; }
    /// <summary>The slots a page shows, and how many pages there are.</summary>
    public int PagePlaces => IsCompact ? CompactPlaces : Places;
    public int PageCount => IsCompact ? CompactPages : Pages;
    /// <summary>The large button, in the arc's pivot.</summary>
    public TouchButton Pivot => IsCompact ? TouchButton.Attack : TouchButton.Slot1;

    /// <summary>The quick slot a place shows on a page, -1 past the last.</summary>
    public int SlotOf(int place, int page)
    {
        int s = page * PagePlaces + place;
        return place >= 0 && place < PagePlaces && s < Slots ? s : -1;
    }

    /// <summary>The safe area's insets; the buttons and the stick count the wider side on both.</summary>
    public float InsetLeft { get; private set; }
    public float InsetTop { get; private set; }
    public float InsetRight { get; private set; }
    public float InsetBottom { get; private set; }
    /// <summary>What the interface leaves free at either side (<see cref="TouchFloor.Side"/>); the side insets are never less.</summary>
    public float HudSide { get; private set; }
    /// <summary>The arc's pivot (the large button's centre) and the radius the arc's own area reaches to.</summary>
    public float PivotPxX { get; private set; }
    public float PivotPxY { get; private set; }
    public float ArcReach { get; private set; }
    /// <summary>Raised by each <see cref="Resolve"/> and <see cref="Show"/> that changed something.</summary>
    public int Version { get; private set; }
    /// <summary>Raised by each <see cref="Resolve"/> only: a button that shows or hides does not move the others.</summary>
    public int Resolved { get; private set; }

    public float X(TouchButton b) => x[(int)b];
    public float Y(TouchButton b) => y[(int)b];
    public float Radius(TouchButton b) => r[(int)b];
    public bool Shown(TouchButton b) => b != TouchButton.None && shown[(int)b] && r[(int)b] > 0f;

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
    /// counts on both sides: a phone turned round keeps every button in its place, and the menu's icons in the corner stay clear.
    /// <paramref name="floor"/> is what the interface has in the corners: the buttons go up as far as the large one needs to stay
    /// above the menu's row or the experience bars, and are a little smaller where they would meet the minimap (at 100 % and less the
    /// line of chat under it too); the stick rests over the icons in its corner. <paramref name="compact"/>: the buttons of
    /// <see cref="Compact"/>; one that is not in it has no radius.</summary>
    public void Resolve(float width, float height, float dpi, int sizePercent, bool mirrored,
        float insetLeft = 0f, float insetTop = 0f, float insetRight = 0f, float insetBottom = 0f, TouchFloor floor = default, bool compact = false)
    {
        (MenuByStick, HudSide, IsCompact) = (floor.ByStick, floor.Side, compact);
        PxPerMm = Density(width, height, dpi);
        (Width, Height, Mirrored) = (width, height, mirrored);
        (InsetLeft, InsetTop, InsetRight, InsetBottom) = (MathF.Max(insetLeft, HudSide), insetTop, MathF.Max(insetRight, HudSide), insetBottom);
        int percent = Math.Clamp(sizePercent, SizeMin, SizeMax);
        float unit = floor.Unit, gap = TouchHudPlaces.Gap * unit;
        float map = unit > 0f ? insetTop + floor.MapBottom * unit + gap : 0f, line = map + ChatLineH * PxPerMm + gap;
        var places = compact ? Compact : floor.ByStick ? Corner : Default;
        PlaceStick(Fit(compact ? Compact : Default, PivotX, PivotY, 0f, percent), unit, map, line);
        if (floor.ByStick)
        {
            float bars = BarsTop * unit, room = Under(places, CornerX, CornerY, bars, line, ChatLineW);
            float most = room >= SizeMin / 100f && percent <= 100 ? room : Under(places, CornerX, CornerY, bars, map, floor.MapWidth * unit / PxPerMm);
            (Scale, PivotPxX, PivotPxY) = Fit(places, CornerX, CornerY, bars, percent, most);
        }
        else
        {
            float row = TouchMenu.Top(unit, PxPerMm, row: true, above: false);
            (Scale, PivotPxX, PivotPxY) = Fit(places, PivotX, PivotY, row, percent, Under(places, PivotX, PivotY, row, map, floor.MapWidth * unit / PxPerMm));
        }
        float mm = PxPerMm * Scale;
        ArcReach = compact ? (DotRadius + GapMm) * mm : 0f;     // the dots are part of what a finger turns
        Array.Clear(r);
        foreach (var p in places)
        {
            int i = (int)p.Button;
            r[i] = p.Size * 0.5f * mm;
            float dx = MathF.Round(p.X * mm);
            x[i] = PivotPxX + (mirrored ? dx : -dx);
            y[i] = PivotPxY - MathF.Round(p.Y * mm);
            if (p.Button == TouchButton.Cancel) y[i] = MathF.Max(y[i], MathF.Ceiling(insetTop + r[i]));
            if (i < PagePlaces) ArcReach = MathF.Max(ArcReach, MathF.Sqrt(p.X * p.X + p.Y * p.Y) * mm + r[i]);
        }
        Version++;
        Resolved++;
    }

    /// <summary>The dot of a page of the compact layout: its middle and its radius.</summary>
    public (float X, float Y, float Radius) Dot(int page)
    {
        float mm = PxPerMm * Scale, a = (DotAngle - (page - (PageCount - 1) * .5f) * DotStep) * MathF.PI / 180f, dx = MathF.Cos(a) * DotRadius * mm;
        return (PivotPxX + (Mirrored ? -dx : dx), PivotPxY - MathF.Sin(a) * DotRadius * mm, DotMm * mm);
    }

    /// <summary>Pixels per millimetre for a window.</summary>
    public static float Density(float width, float height, float dpi) => MathF.Max(MathF.Max(1f, dpi / 25.4f), MathF.Min(width, height) / ShortSideMm);

    /// <summary>The stick at rest: a thumb's reach from the corner, over the menu's icons there. Under a minimap that is too large
    /// for that it lies on them.</summary>
    void PlaceStick((float Scale, float X, float Y) corner, float unit, float map, float line)
    {
        StickRadius = StickMm * PxPerMm * corner.Scale;
        StickX = Width - corner.X;
        float over = MathF.Floor(Height - TouchMenu.Top(unit, PxPerMm, row: MenuByStick, above: true) - StickRadius);
        float under = MathF.Ceiling((over - StickRadius >= line - .5f || !MenuByStick ? line : map) + StickRadius);
        StickY = unit > 0f ? MathF.Min(corner.Y, MathF.Max(over, under)) : corner.Y;
    }

    /// <summary>The largest size with which the buttons in the outer <paramref name="reach"/> millimetres of the screen stay under
    /// <paramref name="roof"/> pixels.</summary>
    float Under(TouchPlace[] places, float pivotX, float pivotY, float under, float roof, float reach)
    {
        float top = 0f, low = 0f;
        foreach (var p in places)
        {
            if (p.Button == TouchButton.Cancel) continue;
            low = MathF.Max(low, p.Size * 0.5f - p.Y + GapMm);
            if (pivotX + p.X - p.Size * 0.5f < reach) top = MathF.Max(top, p.Y + p.Size * 0.5f);
        }
        if (roof <= 0f || top <= 0f) return float.MaxValue;
        return MathF.Min((Height - InsetBottom - roof - 1f) / ((top + pivotY) * PxPerMm), (Height - under - roof - 1f) / ((top + low) * PxPerMm));
    }

    /// <summary>The size and the large button's centre for a set of places whose pivot is that far from the corner, with
    /// <paramref name="under"/> pixels of the bottom edge taken and no larger than <paramref name="most"/>.</summary>
    (float Scale, float X, float Y) Fit(TouchPlace[] places, float pivotX, float pivotY, float under, int percent, float most = float.MaxValue)
    {
        float top = 0f, side = 0f, low = 0f;
        foreach (var p in places)
        {
            if (p.Button == TouchButton.Cancel) continue;   // placed in the window by itself
            top = MathF.Max(top, p.Y + p.Size * 0.5f);
            side = MathF.Max(side, pivotX + p.X + p.Size * 0.5f);
            low = MathF.Max(low, p.Size * 0.5f - p.Y);
        }
        low += GapMm;
        float insetSide = MathF.Max(InsetLeft, InsetRight);
        float fit = MathF.Min((Height - InsetTop - InsetBottom) / ((top + pivotY) * PxPerMm), (Width - 2f * insetSide) * 0.5f / (side * PxPerMm));
        if (under > 0f) fit = MathF.Min(fit, (Height - InsetTop - under) / ((top + low) * PxPerMm));
        float scale = MathF.Max(SizeMin / 100f, MathF.Min(MathF.Min(percent / 100f, most), fit)), mm = PxPerMm * scale;
        // whole pixels: a button's rim and what it shows are then the same on both sides of its centre
        float x = MathF.Round(Mirrored ? insetSide + pivotX * mm : Width - insetSide - pivotX * mm), y = MathF.Round(Height - InsetBottom - pivotY * mm);
        return (scale, x, under > 0f ? MathF.Min(y, MathF.Floor(Height - under - low * mm)) : y);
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

    /// <summary>The cancel mark lies on this button (it does on a low window) and takes its place while a skill is aimed.</summary>
    public bool UnderCancel(TouchButton b)
    {
        float dx = X(b) - X(TouchButton.Cancel), dy = Y(b) - Y(TouchButton.Cancel), reach = Radius(b) + Radius(TouchButton.Cancel);
        return dx * dx + dy * dy < reach * reach;
    }

    public bool Over(TouchButton b, float px, float py, float grow = 1.1f)
    {
        float dx = px - X(b), dy = py - Y(b), reach = Radius(b) * grow;
        return dx * dx + dy * dy <= reach * reach;
    }

    /// <summary>A box reaches a round button that has a quick slot, one that is hidden for the moment too.</summary>
    public bool ReachesSlots(float left, float top, float width, float height)
    {
        for (var b = TouchButton.Slot1; b <= TouchButton.Slot8; b++)
        {
            if (Radius(b) <= 0f) continue;      // not in this layout
            float dx = X(b) - Math.Clamp(X(b), left, left + width), dy = Y(b) - Math.Clamp(Y(b), top, top + height);
            if (dx * dx + dy * dy < Radius(b) * Radius(b)) return true;
        }
        return false;
    }

    /// <summary>The point lies in the arc's own area, so a finger there turns pages and never the camera.</summary>
    public bool InArc(float px, float py)
    {
        float dx = px - PivotPxX, dy = py - PivotPxY;
        return dx * dx + dy * dy <= ArcReach * ArcReach;
    }

    /// <summary>On the circle where the stick rests.</summary>
    public bool OnStick(float px, float py) => (px - StickX) * (px - StickX) + (py - StickY) * (py - StickY) <= StickRadius * StickRadius;

    /// <summary>The third of the window where the stick appears: the side away from the arc.</summary>
    public bool InStickZone(float px) => Mirrored ? px >= Width * 2f / 3f : px < Width / 3f;
}
