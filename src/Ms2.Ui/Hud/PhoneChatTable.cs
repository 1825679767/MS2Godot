using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// Port extension, not in the client: where the parts of the phone's chat stand on a screen. One table, so a part moves by one
/// line; the parts' own sizes are <see cref="PhoneChatSizes"/>. While the touch controls are up, their table
/// (<see cref="TouchHudPlaces"/>) finds the closed line and the fading lines a free place among the other parts; the places here
/// are for when the controls are hidden and everything is where the client has it.
/// </summary>
public static class PhoneChatTable
{
    /// <summary>The closed line under the minimap: its size in millimetres, and in units of the interface its top (below the
    /// minimap's frame) and its distance from the screen's safe edge, which is the minimap's.</summary>
    public const double LineW = TouchLayout.ChatLineW, LineH = TouchLayout.ChatLineH, LineTop = TouchLayout.MapBottom + 3, LineEdge = 3;

    /// <summary>The lines that fade, right of the stick (left of it in the left-handed layout), in millimetres: their size, their
    /// distance from the safe edge on the stick's side, and their lower edge above the screen's.</summary>
    public const double FeedW = 26, FeedH = 10.5, FeedEdge = 27.8, FeedBottom = 19;

    const double MmPerInch = 25.4, DesignDpi = 512;

    /// <summary>Asks <paramref name="places"/> for room for the closed line and the fading lines; before each
    /// <see cref="TouchHudPlaces.Resolve"/>.</summary>
    public static void Ask(TouchHudPlaces places, TouchLayout layout)
    {
        float mm = layout.PxPerMm;
        places.SetNew(TouchHudPart.ChatLine, (float)LineW * mm, (float)LineH * mm);
        places.SetNew(TouchHudPart.ChatText, (float)FeedW * mm, (float)FeedH * mm);
    }

    /// <summary>The places on the screen of <paramref name="layout"/>, in units of a stage that is drawn <paramref name="unit"/>
    /// pixels large per unit and starts <paramref name="left"/> pixels from the window's left edge. <paramref name="keyboard"/>
    /// is the height of the phone's keyboard in pixels, 0 without one. <paramref name="places"/> are the placed touch controls, null
    /// while they are hidden; a part they have no room for has no size.</summary>
    public static PhoneChatPlaces At(TouchLayout layout, TouchHudPlaces places, double unit, double left, double keyboard)
    {
        double mm = layout.PxPerMm, px = mm * MmPerInch / DesignDpi;
        double from = layout.InsetLeft, to = layout.Width - layout.InsetRight;
        bool rightHanded = !layout.Mirrored;
        var line = new ChatRect(to - LineEdge * unit - LineW * mm, LineTop * unit, LineW * mm, LineH * mm);
        var feed = new ChatRect(rightHanded ? from + FeedEdge * mm : to - (FeedEdge + FeedW) * mm,
            layout.Height - (FeedBottom + FeedH) * mm, FeedW * mm, FeedH * mm);
        if (places != null) (line, feed) = (Placed(places, TouchHudPart.ChatLine), Placed(places, TouchHudPart.ChatText));
        var open = TouchHudPlaces.OpenChat(layout, (float)unit);
        var room = new ChatRect(open.X, open.Y, open.W, open.H);
        return new(Units(line, unit, left), Units(feed, unit, left), Units(room, unit, left),
            keyboard > 0 ? (layout.Height - keyboard) / unit : 0, rightHanded, line.X + line.W / 2 < layout.Width / 2, px / unit);
    }

    static ChatRect Placed(TouchHudPlaces places, TouchHudPart part) =>
        new(places.X(part), places.Y(part), places.Width(part), places.Height(part));

    static ChatRect Units(in ChatRect r, double unit, double left) => new((r.X - left) / unit, r.Y / unit, r.W / unit, r.H / unit);
}
