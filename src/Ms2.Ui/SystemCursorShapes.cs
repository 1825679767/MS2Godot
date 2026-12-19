namespace Ms2.Ui;

/// <summary>
/// The system cursor option (off by default): the cursor movie's art for each of its types (CommonMouseCursor.gfx's m_enums,
/// <see cref="MouseCursorController"/>) is drawn once into an image and handed to the OS as the mouse cursor, which moves with
/// the mouse at the OS's rate instead of one game frame behind. The client always draws the movie's clip at the stage mouse
/// (ASMouseCursor::SetCursorMode mode 1, asmousecursor.cpp:53-79); with the option on the OS draws the same art. Talk and
/// interact keep the movie as well, for the hint beside the cursor (the clip's m_talk: bg and textField), with the movie's own
/// art hidden so the shape is not drawn twice.
/// </summary>
public static class SystemCursorShapes
{
    /// <summary>The cursor types the movie's m_enums names: hand 0 .. interact 11.</summary>
    public const int Count = 12;

    /// <summary>talk (9) and interact (11) draw the clip's m_talk, whose bg and textField hold the cursor hint.</summary>
    public const int Talk = 9;

    /// <summary>The OS takes cursor images up to 256 pixels on a side.</summary>
    public const int MaxSize = 256;

    /// <summary>The types that keep the movie shown (art hidden) for the hint beside the cursor.</summary>
    public static bool KeepsMovie(int type) => type is Talk or MouseCursorController.Interact;

    /// <summary>
    /// The cursor mode for the window's state. Without the option (or before the shapes are drawn): SetCursorMode, the movie
    /// while active (the OS cursor hidden), the OS arrow while inactive or under a Godot window. With it: the OS cursor shows
    /// the shape while active (<c>Custom</c>), and the movie is shown only for <see cref="KeepsMovie"/>; while inactive the
    /// OS arrow comes back as without the option. While the hide-UI key holds every movie hidden (<paramref name="hidden"/>,
    /// GFxMovieMouseCursor::vfunc_5 gfxmoviemousecursor.cpp:128-135 outside the CN font) the active window shows no cursor:
    /// the movie is hidden and the OS cursor stays hidden as for the movie. The idle hide (<paramref name="idle"/>,
    /// <see cref="CursorIdleHide"/>) is the same mode.
    /// </summary>
    public static (bool Movie, bool HideOs, bool Custom) Mode(bool active, bool ready, bool popup, bool system, int type, bool hidden = false, bool idle = false)
    {
        bool soft = active && ready && !popup;
        if (soft && (hidden || idle)) return (false, true, false);
        if (!system) return (soft, soft, false);
        return soft ? (KeepsMovie(type), false, true) : (false, false, false);
    }

    /// <summary>
    /// The part of a drawn image kept for the cursor: the drawn pixels' bounds (<paramref name="minX"/>..<paramref name="maxX"/>,
    /// inclusive; none when <paramref name="maxX"/> is below <paramref name="minX"/>) and the hotspot pixel, at most
    /// <see cref="MaxSize"/> on a side, cut on the side away from the hotspot. Returns the rect and the hotspot in it.
    /// </summary>
    public static (int X, int Y, int W, int H, int HotX, int HotY) Crop(int minX, int minY, int maxX, int maxY, int hotX, int hotY)
    {
        var (x, w) = Span(minX, maxX, hotX);
        var (y, h) = Span(minY, maxY, hotY);
        return (x, y, w, h, hotX - x, hotY - y);
    }

    static (int Start, int Size) Span(int min, int max, int hot)
    {
        if (max < min) { min = hot; max = hot; }
        int a = System.Math.Min(min, hot), b = System.Math.Max(max, hot);
        if (b - a + 1 <= MaxSize) return (a, b - a + 1);
        // too wide: keep the hotspot and as much of the art after it (the hand points from its top left) as fits
        int start = System.Math.Max(a, System.Math.Min(hot, b - MaxSize + 1));
        return (start, MaxSize);
    }
}
