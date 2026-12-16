using System.Globalization;
using System.Text;

namespace Ms2.Formats.Options;

/// <summary>
/// The engine settings a run starts its first window with, written from the saved graphic options. The engine creates its
/// window from the project's settings before any script runs, so a window made from the options in a script is a second
/// window state: the first one opens at the project's default size and mode and the saved one replaces it a few seconds
/// later (a visible resize, a wrong first frame). The engine reads a second settings file (the project's settings
/// override) before it creates the window; the game keeps this file there, written whenever the options are saved.
/// The client has no such step: it creates its window once, from the saved mode and size (MS2RenderService::OnInit,
/// ms2renderservice.cpp:699-743), which this makes the first window do too.
/// </summary>
public static class StartupDisplayFile
{
    /// <summary>The engine's window mode settings (DisplayServer::WindowMode): windowed and full screen.</summary>
    public const int ModeWindowed = 0, ModeFullscreen = 3;
    /// <summary>Godot display/window/size/initial_position_type values: 1 = Center of Primary Screen, 3 = Center of Other Screen.</summary>
    public const int PositionCenterPrimary = 1, PositionCenterOtherScreen = 3;

    /// <summary>
    /// The file's text. <paramref name="screenMode"/> is the option's screen mode (0 full screen, 1 window, 2 full window),
    /// <paramref name="width"/> x <paramref name="height"/> its size, <paramref name="msaaIndex"/> its antialiasing index
    /// (<see cref="GraphicOptionTable.GetMultisampleValue"/>) and <paramref name="vsync"/> its vsync flag. The window is what
    /// the game makes of the request once it runs: on Windows (<paramref name="windows"/>) the popup of w x h on the primary monitor
    /// (topmost unless the full window, windowservice.cpp:293-334), elsewhere the plan of <see cref="ScreenModes.Plan"/> on a
    /// screen of <paramref name="screenWidth"/> x <paramref name="screenHeight"/> (the window manager's full-screen state, or
    /// the framed window of the size clamped to the screen and centred by the engine). <paramref name="pathTracing"/> (our own
    /// path tracing option) turns on the engine's path tracing switch, which the engine reads once as it starts (it makes its
    /// mesh buffers ray tracing inputs from then on); off, the file has no line for it and the engine keeps its default (off).
    /// </summary>
    public static string Render(int screenMode, int width, int height, int msaaIndex, bool vsync, int screenWidth, int screenHeight, bool windows, bool pathTracing = false, int initialScreen = MonitorChoice.Primary)
    {
        var r = new WindowRequest(screenMode == 0, screenMode == 2, width, height);
        int mode, w, h;
        bool borderless, top;
        if (r.Borderless && windows)
        {
            (mode, w, h, borderless, top) = (ModeWindowed, r.Width, r.Height, true, !r.Maximize);
        }
        else
        {
            var plan = ScreenModes.Plan(r, screenWidth, screenHeight);
            (mode, w, h, borderless, top) = (plan.WmFullscreen ? ModeFullscreen : ModeWindowed, plan.Width, plan.Height, plan.Borderless, plan.TopMost);
        }
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("; the window and renderer the game starts with, written from the saved options; the game rewrites this file\n");
        sb.Append("[display]\n\n");
        sb.Append(inv, $"window/size/mode={mode}\n");
        sb.Append(inv, $"window/size/window_width_override={w}\n");
        sb.Append(inv, $"window/size/window_height_override={h}\n");
        sb.Append(inv, $"window/size/borderless={(borderless ? "true" : "false")}\n");
        sb.Append(inv, $"window/size/always_on_top={(top ? "true" : "false")}\n");
        // 1 = the middle of the primary screen (the engine's default); 3 = the middle of initial_screen (explicit monitor choice).
        // Never an absolute position: on Windows that is relative to the top-left of the whole desktop, not the monitor's.
        if (initialScreen >= 0)
        {
            sb.Append(inv, $"window/size/initial_position_type={PositionCenterOtherScreen}\n");
            sb.Append(inv, $"window/size/initial_screen={initialScreen}\n");
        }
        else
        {
            sb.Append(inv, $"window/size/initial_position_type={PositionCenterPrimary}\n");
        }
        sb.Append(inv, $"window/vsync/vsync_mode={(vsync ? 1 : 0)}\n\n");
        sb.Append("[rendering]\n\n");
        sb.Append(inv, $"anti_aliasing/quality/msaa_3d={MsaaSetting(GraphicOptionTable.GetMultisampleValue(msaaIndex))}\n");
        if (pathTracing) sb.Append(PathTracingLine);
        return sb.ToString();
    }

    /// <summary>The [rendering] line that turns on the engine's path tracing switch.</summary>
    public const string PathTracingLine = "pathtracing/enabled=true\n";

    /// <summary>Puts <paramref name="text"/> in <paramref name="path"/> so that a reader (the engine of a second client starting
    /// while this one saves) sees the old file or the new one whole, never an empty or half-written one: the text goes to a file of
    /// its own beside it and replaces the file in one rename. The file of its own is removed when the write fails.</summary>
    public static void WriteAtomic(string path, string text)
    {
        var tmp = path + "." + Environment.ProcessId + ".tmp";
        try
        {
            File.WriteAllText(tmp, text);
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>The engine's 3D multisampling setting (0 off, 1 2x, 2 4x, 3 8x) of a framebuffer mode
    /// (<see cref="GraphicOptionTable.MultisampleCount"/>).</summary>
    public static int MsaaSetting(int fbMode) => GraphicOptionTable.MultisampleCount(fbMode) switch { >= 8 => 3, >= 4 => 2, >= 2 => 1, _ => 0 };
}
