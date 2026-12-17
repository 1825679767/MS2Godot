namespace Ms2.Ui;

/// <summary>
/// The tooltip delay option (Interface, "tooltip_delay"): how long a new tooltip of the tooltip movie stays hidden.
/// Classic is the client's: a text or world map tooltip (TooltipLabel, TooltipCommon) hides for its data's onDelay
/// (the sender's TooltipManager makes 0 into 300 ms), an item, skill, equip or trophy tooltip ignores onDelay and shows at
/// once. Instant shows every tooltip at once. Smooth waits <see cref="SmoothFirstMs"/> for every kind, and shows at once
/// a tooltip made while another is open or within <see cref="SmoothGraceMs"/> of the last one's close (moving from one
/// slot to the next). <see cref="TooltipController"/> applies it.
/// </summary>
public static class TooltipDelay
{
    public const int Classic = 0, Instant = 1, Smooth = 2;
    public const double SmoothFirstMs = 100, SmoothGraceMs = 250;

    static int mode;

    /// <summary>The option's mode for the tooltip movie (set from the game's settings). A change reaches the tooltip movie
    /// at once (<see cref="TooltipController.DelayModeChanged"/>): a tooltip still waiting under the old mode does not
    /// keep that wait.</summary>
    public static int Mode
    {
        get => mode;
        set
        {
            if (mode == value) return;
            mode = value;
            (UiHost.Tooltips as TooltipController)?.DelayModeChanged();
        }
    }

    /// <summary>The ms a new tooltip stays hidden under <paramref name="mode"/>, <paramref name="sinceCloseMs"/> after the
    /// last tooltip closed (0 while one is open); null under Classic: as the movie does.</summary>
    public static double? Wait(int mode, double sinceCloseMs) => mode switch
    {
        Instant => 0,
        Smooth => sinceCloseMs >= 0 && sinceCloseMs <= SmoothGraceMs ? 0 : SmoothFirstMs,
        _ => null,
    };
}
