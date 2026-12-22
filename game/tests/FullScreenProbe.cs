using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Whether this display gives a full screen window at all. On X11 full screen is a request to the window manager
/// (_NET_WM_STATE_FULLSCREEN): on a bare display server without one the engine reports the mode as full screen and the window
/// keeps its size. Asks the engine alone, not <see cref="ScreenMode"/>, so a fault of the client's screen modes is never
/// taken for the display's. With MS2_SCENES_WM=1 (tools/scenes/run-all.sh sets it when the display has a window manager) full
/// screen must work: a check then fails where it would leave the steps out (<see cref="Missing"/>). Drive it with <see cref="Step"/> once a frame until <see cref="Done"/>; it leaves a window.
/// </summary>
public sealed class FullScreenProbe
{
    static readonly bool HasWindowManager = System.Environment.GetEnvironmentVariable("MS2_SCENES_WM") == "1";
    static readonly ulong LimitMs = HasWindowManager ? 15000u : 3000u;

    ulong end;
    Vector2I before;
    int shrinks;
    bool leaving;

    /// <summary>The answer is in and the window is a window again.</summary>
    public bool Done { get; private set; }
    /// <summary>The window became as large as the screen.</summary>
    public bool Works { get; private set; }
    /// <summary>The display has a window manager and full screen still did not come: a fault, not a reason to skip.</summary>
    public bool Missing => Done && !Works && HasWindowManager;
    /// <summary>What a check prints for the steps it leaves out.</summary>
    public const string SkipText = "SKIPPED, this display has no full screen (no window manager)";

    public void Step()
    {
        if (Done) return;
        ulong now = Time.GetTicksMsec();
        if (end == 0)
        {
            var screen = DisplayServer.ScreenGetSize(DisplayServer.WindowGetCurrentScreen());
            // a window that is as large as the screen already would answer yes by itself
            if (DisplayServer.WindowGetSize() == screen) DisplayServer.WindowSetSize(screen / 2);
            before = DisplayServer.WindowGetSize();
            if (before == screen && ++shrinks < 60) return;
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
