namespace Ms2.Ui;

/// <summary>
/// The cursor's idle hide (GitHub issue riyukuro/MS2Godot#186): with the keyboard control type, the cursor is taken away after
/// <see cref="IdleSeconds"/> without the mouse and comes back with its next motion, button or wheel. The client has no such
/// rule (its software cursor clip follows the stage mouse whenever the window is active, ASMouseCursor::SetCursorMode mode 1,
/// asmousecursor.cpp:53-79, and only the first-person camera and the screenshot scene call ShowCursor themselves,
/// fpscameramode.cpp:94, uiscenegame.cpp:1721/1742), so this sits on top of it: the hide-UI key's "no cursor" mode
/// (<see cref="SystemCursorShapes.Mode"/>), which moves nothing, so the stage mouse, the hover pick and the tooltip carry on
/// under a hidden cursor. The control type is the character option interface/EnableMouseControl (the key setting select
/// dialog's keyboard / mouse + keyboard, uikeysettingselectdialog.cpp:101-123).
/// </summary>
public static class CursorIdleHide
{
    /// <summary>Seconds without the mouse before the cursor hides: long enough that a pause between two mouse moves does not
    /// flicker it, short enough to be out of the way within a fight.</summary>
    public const double IdleSeconds = 3.0;

    /// <summary>How often the check asks again while the cursor is hidden (may it stay hidden: a dialog opened by a key, the option
    /// switched) or blocked (has the block ended: the idle time starts then, so a closed dialog does not hide the cursor at once).</summary>
    public const double RecheckSeconds = 0.25;

    /// <summary>
    /// Whether the cursor may be hidden now: the control type is keyboard only (<paramref name="mouseControl"/> off, so
    /// mouse + keyboard never hides), the window is active, a field is being played (<paramref name="inPlay"/>: no login,
    /// server or character screen) with no dialog, popup menu or message box open (<paramref name="uiOpen"/>: the mouse is
    /// needed there) and no Godot window shown, no mouse button held (a click or a drag runs), and the pad is not in its
    /// cursor mode (the pad moves that cursor). The pad's other input never counts as the mouse: it neither shows nor hides.
    /// </summary>
    public static bool Allowed(bool mouseControl, bool active, bool inPlay, bool uiOpen, bool popupShown, bool buttonHeld, bool padCursorMode) =>
        !mouseControl && active && inPlay && !uiOpen && !popupShown && !buttonHeld && !padCursorMode;

    /// <summary>The seconds to wait before the next check, from the milliseconds since the last mouse input, the idle time and
    /// whether the cursor is hidden or blocked: those recheck soon (the caller restarts the idle time while blocked), a shown
    /// and allowed one waits for the end of the idle time and then hides (<paramref name="hide"/>).</summary>
    public static double NextCheck(bool hidden, bool allowed, double sinceInputMs, double idleSeconds, out bool hide)
    {
        hide = false;
        if (hidden) return RecheckSeconds;
        if (!allowed) return RecheckSeconds;
        double left = idleSeconds - sinceInputMs / 1000.0;
        if (left > 0) return left;
        hide = true;
        return RecheckSeconds;
    }
}
