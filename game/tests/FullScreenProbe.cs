using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Whether this display gives a full screen window at all. On X11 full screen is a request to the window manager
/// (_NET_WM_STATE_FULLSCREEN): on a bare display server without one the engine reports the mode as full screen and the window
/// keeps its size. Asks the engine alone, not <see cref="ScreenMode"/>, so a fault of the client's screen modes is never
/// taken for the display's. Drive it with <see cref="Step"/> once a frame until <see cref="Done"/>; it leaves a window.
/// </summary>
public sealed class FullScreenProbe
{
    const ulong LimitMs = 3000;

    ulong end;
    Vector2I before;
    bool leaving;

    /// <summary>The answer is in and the window is a window again.</summary>
    public bool Done { get; private set; }
    /// <summary>The window became as large as the screen.</summary>
    public bool Works { get; private set; }
    /// <summary>What a check prints for the steps it leaves out.</summary>
    public const string SkipText = "SKIPPED, this display has no full screen (no window manager)";

    public void Step()
    {
        if (Done) return;
        ulong now = Time.GetTicksMsec();
        if (end == 0)
        {
            before = DisplayServer.WindowGetSize();
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
            end = now + LimitMs;
            return;
        }
        if (!leaving)
        {
            Works = DisplayServer.WindowGetSize() == DisplayServer.ScreenGetSize(DisplayServer.WindowGetCurrentScreen());
            if (!Works && now < end) return;
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
            leaving = true;
            end = now + LimitMs;
            return;
        }
        Done = DisplayServer.WindowGetSize() == before || now >= end;
    }
}
