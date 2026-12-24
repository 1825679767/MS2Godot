using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// Port extension, not in the client: where the parts of the phone's chat stand on a screen. One table, so a part moves by one
/// line here; the parts' own sizes are <see cref="PhoneChatSizes"/>.
/// </summary>
public static class PhoneChatTable
{
    /// <summary>The closed line under the minimap: its size in millimetres, and in units of the interface its top (below the
    /// minimap's frame) and its distance from the screen's safe edge, which is the minimap's.</summary>
    public const double LineW = 30, LineH = 7, LineTop = 314, LineEdge = 3;

    /// <summary>The lines that fade, right of the stick (left of it in the left-handed layout), in millimetres: their size, their
    /// distance from the safe edge on the stick's side, and their lower edge above the screen's.</summary>
    public const double FeedW = 26, FeedH = 10.5, FeedEdge = 27.8, FeedBottom = 19;

    /// <summary>The space between the open window and the safe edge, in pixels of a 512 dpi screen.</summary>
    public const double WindowEdge = 5;

    /// <summary>The space between the open window and the middle of the screen, where the player's character stands, in pixels of a
    /// 512 dpi screen.</summary>
    public const double WindowClear = 155;

    const double MmPerInch = 25.4, DesignDpi = 512;

    /// <summary>The places on the screen of <paramref name="layout"/>, in units of a stage that is drawn <paramref name="unit"/>
    /// pixels large per unit and starts <paramref name="left"/> pixels from the window's left edge. <paramref name="keyboard"/>
    /// is the height of the phone's keyboard in pixels, 0 without one.</summary>
    public static PhoneChatPlaces At(TouchLayout layout, double unit, double left, double keyboard)
    {
        double mm = layout.PxPerMm, px = mm * MmPerInch / DesignDpi;
        double from = layout.InsetLeft, to = layout.Width - layout.InsetRight;
        bool rightHanded = !layout.Mirrored;
        var line = new ChatRect(to - LineEdge * unit - LineW * mm, LineTop * unit, LineW * mm, LineH * mm);
        var feed = new ChatRect(rightHanded ? from + FeedEdge * mm : to - (FeedEdge + FeedW) * mm,
            layout.Height - (FeedBottom + FeedH) * mm, FeedW * mm, FeedH * mm);
        double middle = layout.Width / 2, first = rightHanded ? from + WindowEdge * px : Math.Max(from + WindowEdge * px, middle + WindowClear * px);
        double last = rightHanded ? Math.Min(to - WindowEdge * px, middle - WindowClear * px) : to - WindowEdge * px;
        var room = new ChatRect(first, 0, last - first, layout.Height - layout.InsetBottom);
        return new(Units(line, unit, left), Units(feed, unit, left), Units(room, unit, left),
            keyboard > 0 ? (layout.Height - keyboard) / unit : 0, rightHanded, px / unit);
    }

    static ChatRect Units(in ChatRect r, double unit, double left) => new((r.X - left) / unit, r.Y / unit, r.W / unit, r.H / unit);
}
