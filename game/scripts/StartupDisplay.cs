using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// The window and renderer settings of the next run, kept in the engine's settings override file (project.godot's
/// project_settings_override, read before the engine creates its window): the first window opens with the saved screen mode,
/// size, vsync and multisampling, instead of the project's defaults that the options replace once the game has loaded
/// (<see cref="StartupDisplayFile"/>). Written whenever the options are saved (<see cref="GameOptions.Save"/>) and at the
/// start (so a file saved by an older build gets one); only when its text changes.
/// </summary>
public static class StartupDisplay
{
    /// <summary>The override file named by project.godot.</summary>
    public const string File = "user://startup_display.cfg";

    /// <summary>The file's text for the saved graphic option of the options in use on the target monitor.</summary>
    public static string Text(GameOption.Graphic g, int screenWidth, int screenHeight, int initialScreen = MonitorChoice.Primary)
    {
        // a scene started on its own shows its window in the option but the file keeps the one the option was read with
        var (mode, _, storedWidth, storedHeight) = ScreenMode.StoredWindow ?? (g.ScreenMode, g.ResolutionIndex, g.Width, g.Height);
        var (width, height) = ScreenMode.Modes.Available(storedWidth, storedHeight);   // the size the start uses (ScreenModes.Startup)
        return StartupDisplayFile.Render(mode, width, height, g.MultisamplingIndex, g.Vsync, screenWidth, screenHeight, OperatingSystem.IsWindows(),
            Settings.PathTracingNextStart, initialScreen);
    }

    /// <summary>Writes the file for <paramref name="g"/> unless the run is not the user's own (a test run with its own options
    /// file, the editor, no display). Returns whether the file changed.</summary>
    public static bool Write(GameOption.Graphic g)
    {
        if (!Applies) return false;
        try
        {
            int target = ScreenMode.Screen;
            var screen = DisplayServer.ScreenGetSize(target);
            int initialScreen = Settings.Monitor >= 0 ? target : MonitorChoice.Primary;
            var text = Text(g, screen.X, screen.Y, initialScreen);
            var path = ProjectSettings.GlobalizePath(File);
            if (System.IO.File.Exists(path) && System.IO.File.ReadAllText(path) == text) return false;
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            StartupDisplayFile.WriteAtomic(path, text);   // a second client starting now reads the old file or the new one whole
            return true;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            GD.PushWarning("startup display: " + ex.Message);
            return false;
        }
    }

    /// <summary>Only a run that keeps the user's own option file writes the user's startup window: a test run with an options
    /// file of its own never does, nor does a run of the editor binary (every development run of the project, which reads no
    /// startup file: project.godot's project_settings_override.editor is empty, so the runs on one machine do not leak their window
    /// mode, vsync and multisampling into each other), the editor's embedded game or a run with no display.</summary>
    static bool Applies => DisplayServer.GetName() != "headless" && !Engine.IsEmbeddedInEditor() && !OS.HasFeature("editor")
        && GameOptions.FilePath == ProjectSettings.GlobalizePath(GameOptions.UserFile);

    /// <summary>
    /// A run of the editor binary (a run from the editor, or any development run) reads no startup file (<see cref="Applies"/>),
    /// so its first window is the project's default and the saved one came only with the game's startup apply after the setup
    /// screen (GitHub issue #84). Such a run applies the saved window as the main scene starts instead, as the file gives an
    /// exported run its window: not inside the editor's game view, whose window stays the editor's (<see cref="ScreenMode"/>), and
    /// not on a first run, whose options are the defaults (as an exported first run opens with the engine's window too).
    /// </summary>
    public static void ApplyInEditorRun()
    {
        if (DisplayServer.GetName() == "headless" || !OS.HasFeature("editor") || Engine.IsEmbeddedInEditor()) return;
        GameOptions.Load();
        if (GameOptions.FromDefault) return;
        ScreenMode.ApplyAtStartup();
    }

    /// <summary>The window as the engine made it (before any script changed it), for the log and the start-up check.</summary>
    public readonly record struct Opened(Window.ModeEnum Mode, bool Borderless, bool TopMost, Vector2I Position, Vector2I Size,
        DisplayServer.VSyncMode Vsync, Viewport.Msaa Msaa)
    {
        public override string ToString()
            => $"startup window: {Mode} borderless={Borderless} topmost={TopMost} at {Position} size {Size}, vsync {Vsync}, msaa3d {Msaa}";
    }

    /// <summary>The window of the first frame (<see cref="FrameRateClock"/>, the first script of the run); null before it.</summary>
    public static Opened? First { get; private set; }

    public static Opened Read(Window w)
    {
        var o = new Opened(w.Mode, w.Borderless, w.AlwaysOnTop, w.Position, w.Size, DisplayServer.WindowGetVsyncMode(), w.Msaa3D);
        First ??= o;
        return o;
    }
}
