using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui;
using Ms2.Ui.DebugInfo;
using Ms2.Ui.Hud;

namespace Ms2Godot;

/// <summary>
/// Port extension, the crash report on the next launch (<see cref="CrashMarker"/>). The game's own start (the first autoload,
/// <see cref="QuitFinalizers"/>) marks the run in <c>user://</c> and the clean quit (its exit) removes the mark. When the previous run left its mark, this start keeps that run's log as <c>last-crash.log</c> beside the normal
/// one and the front end shows a box: "The game closed unexpectedly last time", with Log Folder and Dismiss, or Dismiss
/// alone when there is no log to keep (Android, where the engine writes no log file). The kept log is written without names,
/// paths and secrets (<see cref="CrashLogText"/>), and what the system knows of the crashed run's end is added to it (<see cref="CrashDetails"/>): an export sends its standard error to a file for it
/// (<see cref="RuntimeStderr"/>), since the .NET runtime names its reason nowhere else. All of it stays on the machine. A run that the system asks to
/// end (the end of the session, a closed terminal) while it still draws did not crash (<see cref="Asked"/>). A test
/// scene started on its own (a .tscn on the command line) marks nothing, so a check that is stopped is not a crash.
/// </summary>
public static class CrashReport
{
    public const string NoLogText = "The game closed unexpectedly last time.";
    public const string Text = NoLogText + " Its log is kept in the log folder as last-crash.log.", OpenLabel = "Log Folder", DismissLabel = "Dismiss";
    public const string BoxTag = "crashReport";

    static string markerDir, logFolder;
    static int markerPid;
    static long markerTicks;
    static bool paused;
    static long beat;
    static PosixSignalRegistration[] asked = Array.Empty<PosixSignalRegistration>();
    static readonly ManualResetEventSlim written = new(true);

    /// <summary>How long after its last frame a run counts as one that hangs, and how long a quit waits for the kept log's first text.</summary>
    const int HangMs = 5000, QuitWaitMs = 1000;

    /// <summary>A frame of the main loop (<see cref="QuitFinalizers"/>).</summary>
    public static void Beat() => Volatile.Write(ref beat, System.Environment.TickCount64);

    /// <summary>Adds the details to the kept log, off the main thread (checks wait for it).</summary>
    internal static Task Details { get; private set; } = Task.CompletedTask;

    /// <summary>Whether the previous run ended without the clean quit (set by <see cref="Begin()"/>).</summary>
    public static bool LastRunCrashed { get; private set; }

    /// <summary>The copy of the crashed run's log, or null.</summary>
    public static string KeptLog { get; private set; }

    /// <summary>The engine's log file (<c>debug/file_logging/log_path</c>), as a path on disk.</summary>
    public static string LogPath =>
        ProjectSettings.GlobalizePath((string)ProjectSettings.GetSetting("debug/file_logging/log_path", "user://logs/godot.log"));

    /// <summary>The folder Log Folder opens.</summary>
    public static string LogFolder => System.IO.Path.GetDirectoryName(LogPath);

    /// <summary>A scene other than the main one named on the command line: a check run (none in the release export, which
    /// ships no check scene).</summary>
    static bool CheckRun
    {
        get
        {
#if MS2_TESTHOOKS
            string main = (string)ProjectSettings.GetSetting("application/run/main_scene", "");
            return OS.GetCmdlineArgs().Any(a => a.EndsWith(".tscn", StringComparison.Ordinal) && a != main);
#else
            return false;
#endif
        }
    }

    /// <summary>The game's own start: marks the run in <c>user://</c> and reads whether the previous one crashed.</summary>
    public static void Begin()
    {
        if (markerDir != null || CheckRun) return;
        Begin(ProjectSettings.GlobalizePath("user://"), LogPath);
    }

    /// <summary>Marks the run in <paramref name="dir"/>; when the previous run crashed, keeps its log (the rotated
    /// copy of <paramref name="logPath"/> that holds its run token). Returns whether the previous run crashed.</summary>
    public static bool Begin(string dir, string logPath)
    {
        markerDir = dir;
        markerPid = OS.GetProcessId();
        System.Collections.Generic.List<CrashMarker.CrashedRun> crashedRuns = null;
        try
        {
            long ticks = markerTicks = CrashMarker.OwnStartTicks();
            GD.Print(CrashMarker.RunToken(markerPid, ticks));   // the next start finds this run's log by it
            GD.Print(BuildLine);
            LastRunCrashed = CrashMarker.Begin(dir, markerPid, ticks, CrashMarker.ProcessAlive, out crashedRuns);
            if (LastRunCrashed && OperatingSystem.IsAndroidVersionAtLeast(30)) LastRunCrashed = CrashMarker.DropPlanned(crashedRuns, AndroidEnd);
            logFolder = System.IO.Path.GetDirectoryName(logPath);
            if (OS.HasFeature("template")) RuntimeStderr.Redirect(logFolder, markerPid);   // after the mark: a file without one is an old run's
            ListenForEnd();
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"crash report: cannot mark the run ({e.Message})");
            markerDir = null;
            LastRunCrashed = false;
        }
        CrashMarker.CrashedRun run = default;
        string source = null;
        KeptLog = LastRunCrashed ? CrashMarker.KeepLastCrashLog(logPath, crashedRuns, out run, out source) : null;
        CrashDetails.RemoveOthers(logFolder, markerPid, KeptLog != null ? run.Pid : null, pid => System.IO.File.Exists(CrashMarker.MarkerPath(dir, pid)));
        if (LastRunCrashed) GD.Print($"crash report: the previous run ended without a clean quit; {(KeptLog == null ? "no log file of it was found" : "its log kept as " + KeptLog)}");
        if (KeptLog != null) AddDetails(KeptLog, source, run);
        return LastRunCrashed;
    }

    /// <summary>What Android wrote down of a run's end (ActivityManager.getHistoricalProcessExitReasons), null for nothing.</summary>
    static (int Reason, int Status)? AndroidEnd(CrashMarker.CrashedRun run)
    {
        if (!Engine.HasSingleton("AndroidRuntime")) return null;
        using var app = Engine.GetSingleton("AndroidRuntime").Call("getApplicationContext").AsGodotObject();
        using var manager = app?.Call("getSystemService", "activity").AsGodotObject();
        using var ends = manager?.Call("getHistoricalProcessExitReasons", app.Call("getPackageName"), run.Pid, 1).AsGodotObject();   // the newest of this id
        if (ends == null || ends.Call("size").AsInt32() == 0) return null;
        using var end = ends.Call("get", 0).AsGodotObject();
        if (end == null || DateTime.UnixEpoch.AddMilliseconds(end.Call("getTimestamp").AsInt64()).Ticks < run.StartTicks) return null;   // an older run's that had the id
        var how = (end.Call("getReason").AsInt32(), end.Call("getStatus").AsInt32());
        GD.Print($"crash report: Android ended run {run.Pid} for reason {how.Item1}, status {how.Item2}");
        return how;
    }

    /// <summary>The build of this run, for its log: a report names it even when the player has updated since.</summary>
    static string BuildLine
    {
        get
        {
            var (commit, dirty) = DebugInfoText.SplitBuildVersion(System.Reflection.CustomAttributeExtensions
                .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(CrashReport).Assembly)?.InformationalVersion);
            return $"build {(string.IsNullOrEmpty(commit) ? "unknown" : commit)}{(dirty ? " (changed)" : "")}, engine {Engine.GetVersionInfo()["string"]}, .NET {System.Environment.Version}";
        }
    }

    /// <summary>The system asks the process to end: the mark goes when the main loop still runs. A player who ends a game that
    /// hangs gets the report. The signal then does what it does without this.</summary>
    static void ListenForEnd()
    {
        if (!OperatingSystem.IsLinux() || asked.Length > 0) return;
        Beat();
        asked = new[] { PosixSignal.SIGTERM, PosixSignal.SIGHUP, PosixSignal.SIGINT }.Select(s => PosixSignalRegistration.Create(s, Asked)).ToArray();
    }

    static void Asked(PosixSignalContext signal)
    {
        if (System.Environment.TickCount64 - Volatile.Read(ref beat) < HangMs) EndMark();
    }

    static void EndMark()
    {
        if (markerDir is not { } dir) return;
        CrashMarker.End(dir, markerPid);
        CrashDetails.RemoveOwn(logFolder, markerPid);
    }

    /// <summary>How long the kept log's worker waits for systemd's crash record of a run that ended just now.</summary>
    static readonly TimeSpan RecordWait = TimeSpan.FromSeconds(8);

    /// <summary>Writes the kept log, with what the system knows of the run's end. The engine's values are read here, the rest runs on
    /// a worker: the system's tools take some hundredths of a second, up to seconds on a slow disk.</summary>
    static void AddDetails(string kept, string source, CrashMarker.CrashedRun run)
    {
        var input = new CrashDetails.Input
        {
            Source = source,
            RecordWait = !CheckRun && CrashDetails.KeepsRecords() ? RecordWait : TimeSpan.Zero,
            Pid = run.Pid,
            Started = run.StartTicks != 0 ? new DateTime(run.StartTicks, DateTimeKind.Utc) : DateTime.MinValue,
            Program = System.IO.Path.GetFileName(OS.GetExecutablePath()),
            Windows = OperatingSystem.IsWindows(),
            Build = new[]
            {
                "This start: " + BuildLine,
                $"This start: {OS.GetName()} {OS.GetVersionAlias()}, GPU {RenderingServer.GetVideoAdapterName()}, driver {string.Join(" ", OS.GetVideoAdapterDriverInfo())}",
            },
        };
        written.Reset();
        Details = Task.Run(() => CrashDetails.AddTo(kept, input, written.Set));
    }

    /// <summary>The clean quit: removes the run's mark (<see cref="QuitFinalizers"/>).</summary>
    public static void CleanExit()
    {
        paused = false;
        if (markerDir == null) return;
        written.Wait(QuitWaitMs);   // set but for a moment after a start that follows a crash: the log is told once
        EndMark();
        markerDir = null;
        foreach (var signal in asked) signal.Dispose();
        asked = Array.Empty<PosixSignalRegistration>();
    }

    /// <summary>The app goes to the background (Android's pause, <see cref="QuitFinalizers"/>): the system may end it there
    /// without a quit, which is no crash, so the mark goes until <see cref="Resume"/>.</summary>
    public static void Pause()
    {
        if (markerDir == null || paused) return;
        CrashMarker.Suspend(markerDir, markerPid);
        paused = true;
    }

    /// <summary>The app is back from <see cref="Pause"/>: the run is marked again.</summary>
    public static void Resume()
    {
        if (markerDir == null || !paused) return;
        paused = false;
        try { CrashMarker.Resume(markerDir, markerPid, markerTicks); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"crash report: cannot mark the run again ({e.Message})");
        }
    }

    /// <summary>Opens a folder in the system's file manager (replaced by checks).</summary>
    public static Action<string> OpenFolder = path => RuntimeStderr.ForChild(() => OS.ShellOpen(path));

    /// <summary>The box, when the previous run crashed (the front end, after the message box layer is up). Once.</summary>
    public static MessageBoxData ShowIfCrashed()
    {
        if (!LastRunCrashed) return null;
        LastRunCrashed = false;
        return Show();
    }

    /// <summary>The box: Log Folder opens <see cref="LogFolder"/>, Dismiss (and Escape) closes it. Without a kept log it has Dismiss alone.</summary>
    public static MessageBoxData Show()
    {
        bool log = KeptLog != null;
        var box = MessageBoxQueue.Create(1, log ? Text : NoLogText, null, BoxTag);
        if (log) box.SetButtonLabels(OpenLabel, DismissLabel, "");
        else box.SetButtonLabels(DismissLabel, "", "");
        box.EnterAllowed = false;   // Enter does not open a file manager; Escape is Dismiss
        box.Callback = (button, _) =>
        {
            if (log && button == 0) OpenFolder(LogFolder);
            return true;
        };
        MessageBoxQueue.Show(box);
        return box;
    }
}
