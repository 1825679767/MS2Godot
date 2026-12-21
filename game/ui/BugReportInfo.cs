using Godot;
using Ms2.Ui;
using Ms2.Ui.DebugInfo;

namespace Ms2Godot.Ui;

/// <summary>
/// Interface &gt; Client's bug-report buttons: "Copy info for a bug report" reads the system once and copies
/// <see cref="DebugInfoText.BuildSystem"/>'s text (no names, paths or server addresses); the folder buttons open the
/// screenshot and log folders in the system file manager. Nothing runs per frame. Works before login too (no field, no HUD).
/// </summary>
public static class BugReportInfo
{
    /// <summary>The folder the screenshot key and the photo studio save to (HudScene.SceneHotkeys).</summary>
    public const string ScreenshotFolder = "user://screenshot";

    /// <summary>The text last copied, for checks; empty before the first copy.</summary>
    public static string LastText { get; private set; } = "";

    /// <summary>Builds the text, puts it on the clipboard and returns it.</summary>
    public static string Copy()
    {
        string text = DebugInfoText.BuildSystem(Gather());
        LastText = text;
        DisplayServer.ClipboardSet(text);
        GD.Print("bug report: system info copied to the clipboard");
        return text;
    }

    /// <summary>The system values of the report; the field, account and log stay empty.</summary>
    public static DebugInfoReport Gather()
    {
        var (commit, dirty) = DebugInfoText.SplitBuildVersion(
            typeof(BugReportInfo).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                is [System.Reflection.AssemblyInformationalVersionAttribute v, ..] ? v.InformationalVersion : null);
        string locale = "";
        try { locale = LobbyFeatures.LocaleOf(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)); }
        catch (System.Exception ex) { GD.PushWarning("bug report data set: " + ex.Message); }
        string patch = HudScene.ReadPatchVersion();
        var root = (Engine.GetMainLoop() as SceneTree)?.Root;
        var win = root?.Size ?? Vector2I.Zero;
        int screen = DisplayServer.WindowGetCurrentScreen();
        var screenSize = DisplayServer.ScreenGetSize(screen);
        return new DebugInfoReport
        {
            Commit = commit, Dirty = dirty,
            Engine = (string)Engine.GetVersionInfo()["string"],
            Os = OS.GetName() + " " + OS.GetVersionAlias(),
            Renderer = RenderingServer.GetVideoAdapterName(),
            GpuDriver = string.Join(" ", OS.GetVideoAdapterDriverInfo()),
            RenderPath = $"{RenderingServer.GetCurrentRenderingMethod()}, {RenderingServer.GetCurrentRenderingDriverName()}"
                + (PathTracer.Active ? ", path tracing" : ""),
            DataSet = DebugInfoText.DataSetName(locale, patch != null),
            PatchVersion = patch,
            ScreenMode = WindowModeName(),
            WindowWidth = win.X, WindowHeight = win.Y,
            ScreenWidth = screenSize.X, ScreenHeight = screenSize.Y,
            UiScalePercent = Settings.UiScale,
        };
    }

    static string WindowModeName()
    {
        var mode = DisplayServer.WindowGetMode();
        return mode switch
        {
            DisplayServer.WindowMode.ExclusiveFullscreen => "exclusive fullscreen",
            DisplayServer.WindowMode.Fullscreen => "fullscreen",
            DisplayServer.WindowMode.Maximized => DisplayServer.WindowGetFlag(DisplayServer.WindowFlags.Borderless) ? "borderless maximized" : "maximized",
            DisplayServer.WindowMode.Minimized => "minimized",
            _ => DisplayServer.WindowGetFlag(DisplayServer.WindowFlags.Borderless) ? "borderless window" : "window",
        };
    }

    /// <summary>The folder the game log goes to: the project's file logging path's (user://logs).</summary>
    public static string LogFolder()
    {
        string logPath = ProjectSettings.GetSetting("debug/file_logging/log_path", "user://logs/godot.log").AsString();
        return System.IO.Path.GetDirectoryName(ProjectSettings.GlobalizePath(logPath));
    }

    /// <summary>The screenshot folder on disk.</summary>
    public static string ScreenshotFolderPath() => ProjectSettings.GlobalizePath(ScreenshotFolder);
}
