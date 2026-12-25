using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Ms2.Ui;

/// <summary>
/// Port extension, the crash report on the next launch: each run of the game leaves a marker file
/// (<c>running-&lt;pid&gt;.marker</c>, holding the process start time) while it runs, and its clean quit removes it. A marker
/// whose process is no longer running (no process with that id, or one that started at another time: the id was reused)
/// is a run that ended without the clean quit. Several copies of the game running at once each keep their own marker, so
/// a second start does not take the first one for a crash. Nothing leaves the machine: the last crashed run's log is kept
/// beside the normal log (<see cref="LastCrashLogName"/>) and the player can open the folder.
/// </summary>
public static class CrashMarker
{
    public const string MarkerPrefix = "running-", MarkerExtension = ".marker", LastCrashLogName = "last-crash.log";

    /// <summary>The start time a live process with this id must have to still be the run that wrote the marker.</summary>
    static readonly long StartSlackTicks = TimeSpan.TicksPerSecond * 2;

    public const string TempExtension = ".tmp";

    /// <summary>A marker being written lives under this extension and is moved onto its name when complete.</summary>
    static readonly TimeSpan StaleTempAge = TimeSpan.FromMinutes(1);

    public static string MarkerPath(string dir, int pid) =>
        Path.Combine(dir, MarkerPrefix + pid.ToString(CultureInfo.InvariantCulture) + MarkerExtension);

    static string TempPath(string dir, int pid) =>
        Path.Combine(dir, MarkerPrefix + pid.ToString(CultureInfo.InvariantCulture) + TempExtension);

    /// <summary>Test seam: runs after a marker's temp file is written and before it is moved onto its name.</summary>
    internal static Action<string> BeforeCommit;

    /// <summary>The line a run writes to the engine log at its start. The next start finds the crashed run's log by it, so a second
    /// copy of the game running beside it never gets its own log taken for the crashed one.</summary>
    public static string RunToken(int pid, long startTicks) =>
        "crash-marker run " + pid.ToString(CultureInfo.InvariantCulture) + ":" + startTicks.ToString(CultureInfo.InvariantCulture);

    /// <summary>A run whose marker was left behind: its process id, and its start time (0 when the marker could not be read).</summary>
    public readonly record struct CrashedRun(int Pid, long StartTicks);

    /// <summary>This process's start time (UTC ticks), as written in its marker.</summary>
    public static long OwnStartTicks()
    {
        using var p = Process.GetCurrentProcess();
        return p.StartTime.ToUniversalTime().Ticks;
    }

    /// <summary>Whether process <paramref name="pid"/> runs and started at <paramref name="startTicks"/> (UTC).</summary>
    public static bool ProcessAlive(int pid, long startTicks)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.HasExited) return false;
            if (Math.Abs(p.StartTime.ToUniversalTime().Ticks - startTicks) <= StartSlackTicks) return true;
            // Linux counts a start time from the boot, so setting the clock moves it. A process that runs this very program is
            // the run itself, or a later one: that one read the marker of its id when it started.
            return pid != System.Environment.ProcessId && ProgramOf(pid) is { } program && program == ProgramOf(System.Environment.ProcessId);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>The program file a process runs (Linux), or null (a test replaces it).</summary>
    internal static Func<int, string> ProgramOf = pid =>
    {
        if (!OperatingSystem.IsLinux()) return null;
        try { return new FileInfo("/proc/" + pid.ToString(CultureInfo.InvariantCulture) + "/exe").LinkTarget?.Replace(" (deleted)", "", StringComparison.Ordinal); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    };

    /// <summary>
    /// Marks this run as started in <paramref name="dir"/>. Returns true when an earlier run's marker is left whose process
    /// is gone (<paramref name="alive"/> false), or that cannot be read: that run ended without a clean quit. Those markers
    /// are removed, so one crash is reported once.
    /// </summary>
    public static bool Begin(string dir, int pid, long startTicks, Func<int, long, bool> alive) =>
        Begin(dir, pid, startTicks, alive, out _);

    /// <summary><see cref="Begin(string,int,long,Func{int,long,bool})"/> that also tells which runs left their marker
    /// (<paramref name="crashedRuns"/>, for <see cref="PreviousLog(string,IReadOnlyList{CrashedRun})"/>).</summary>
    public static bool Begin(string dir, int pid, long startTicks, Func<int, long, bool> alive, out List<CrashedRun> crashedRuns)
    {
        Directory.CreateDirectory(dir);
        crashedRuns = new List<CrashedRun>();
        foreach (var f in Directory.GetFiles(dir, MarkerPrefix + "*" + MarkerExtension))
        {
            bool read = TryRead(f, out int p, out long t);
            if (read && ((p == pid && t == startTicks) || alive(p, t))) continue;   // this run, or one running
            crashedRuns.Add(new CrashedRun(PidOfFile(f), read ? t : 0));
            TryDelete(f);
        }
        DeleteStaleTemps(dir);
        Write(dir, pid, startTicks);
        return crashedRuns.Count > 0;
    }

    /// <summary>The marker appears whole or not at all: a second copy starting while this one writes never reads half a file
    /// (and takes this run's live marker for a crashed run's).</summary>
    static void Write(string dir, int pid, long startTicks)
    {
        string tmp = TempPath(dir, pid);
        File.WriteAllText(tmp, startTicks.ToString(CultureInfo.InvariantCulture));
        BeforeCommit?.Invoke(tmp);
        File.Move(tmp, MarkerPath(dir, pid), overwrite: true);
    }

    /// <summary>A start that died between writing a marker's temp file and moving it leaves the temp file; one older than a
    /// minute is no copy's work in progress.</summary>
    static void DeleteStaleTemps(string dir)
    {
        foreach (var f in Directory.GetFiles(dir, MarkerPrefix + "*" + TempExtension))
        {
            try
            {
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > StaleTempAge) File.Delete(f);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Takes the runs out that Android ended or that ended themselves on its word, and returns whether any is left. A run in the
    /// background has no marker (<see cref="Suspend"/>), but a pause reaches the game only between two frames: while it loads, it can
    /// be closed, or made anew for a new theme, before it hears of it. <paramref name="endOf"/> gives what the system wrote down of a run's end:
    /// ApplicationExitInfo's reason and status, null when it knows nothing.
    /// </summary>
    public static bool DropPlanned(List<CrashedRun> runs, Func<CrashedRun, (int Reason, int Status)?> endOf)
    {
        runs.RemoveAll(r => r is { Pid: > 0, StartTicks: > 0 } && endOf(r) is { } end && PlannedEnd(end.Reason, end.Status));
        return runs.Count > 0;
    }

    /// <summary>
    /// Whether an ApplicationExitInfo tells of a planned end: the player closed the app or stopped it in the settings (10, 11), a
    /// permission was taken away (8), it was updated or switched off (15, 16), or it was killed by signal 9 (2), which is how the
    /// engine leaves when its window is destroyed. A crash (4, 5), a hang (6), another signal, an exit of its own (1) and a kill for want
    /// of memory (3) are none: with a marker the game was on the screen.
    /// </summary>
    public static bool PlannedEnd(int reason, int status) => reason is 8 or 10 or 11 or 15 or 16 || reason == 2 && status == 9;

    static int PidOfFile(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        return int.TryParse(name.AsSpan(MarkerPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int pid) ? pid : 0;
    }

    /// <summary>The clean quit: this run's marker goes.</summary>
    public static void End(string dir, int pid) => TryDelete(MarkerPath(dir, pid));

    /// <summary>The run goes to the background, where the system may end it without a quit (Android ends a paused app to
    /// free memory, and that is no crash): its marker goes as at the clean quit, until <see cref="Resume"/>.</summary>
    public static void Suspend(string dir, int pid) => End(dir, pid);

    /// <summary>The run is back from the background (<see cref="Suspend"/>): marked again, with its own start time.</summary>
    public static void Resume(string dir, int pid, long startTicks) => Write(dir, pid, startTicks);

    static bool TryRead(string path, out int pid, out long startTicks)
    {
        pid = 0; startTicks = 0;
        string name = Path.GetFileNameWithoutExtension(path);
        if (!int.TryParse(name.AsSpan(MarkerPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out pid)) return false;
        try
        {
            return long.TryParse(File.ReadAllText(path).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out startTicks);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>How much of a log's start is searched for the run token (it is the run's first own line).</summary>
    const int TokenSearchBytes = 64 * 1024;

    /// <summary>
    /// The crashed runs' log: the newest copy the engine's log rotation made of <paramref name="logPath"/>
    /// (<c>godot2026-12-20T18.10.11.log</c> beside <c>godot.log</c>: the base name, the date and time, the extension) that holds
    /// the <see cref="RunToken"/> of one of <paramref name="crashedRuns"/>. A copy of the game that was running beside the crashed
    /// one has its own token and is never taken. Null when there is none (file logging off, or no copy holds a token).
    /// </summary>
    public static string PreviousLog(string logPath, IReadOnlyList<CrashedRun> crashedRuns) => PreviousLog(logPath, crashedRuns, out _);

    static string PreviousLog(string logPath, IReadOnlyList<CrashedRun> crashedRuns, out CrashedRun run)
    {
        run = default;
        if (crashedRuns == null || crashedRuns.Count == 0) return null;
        string best = null;
        foreach (var f in RotatedLogs(logPath))
        {
            if (best != null && string.CompareOrdinal(Path.GetFileName(f), Path.GetFileName(best)) <= 0) continue;
            if (RunOf(f, crashedRuns) is { } r) (best, run) = (f, r);
        }
        return best;
    }

    static IEnumerable<string> RotatedLogs(string logPath)
    {
        string dir = Path.GetDirectoryName(logPath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) yield break;
        string stem = Path.GetFileNameWithoutExtension(logPath), ext = Path.GetExtension(logPath);
        foreach (var f in Directory.GetFiles(dir, stem + "*" + ext))
        {
            string name = Path.GetFileName(f);
            if (name.Length <= stem.Length + ext.Length || !char.IsAsciiDigit(name[stem.Length])) continue;
            if (!string.Equals(Path.GetExtension(name), ext, StringComparison.Ordinal)) continue;
            yield return f;
        }
    }

    /// <summary>The run whose token the log holds, or null.</summary>
    static CrashedRun? RunOf(string path, IReadOnlyList<CrashedRun> runs)
    {
        string head;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buf = new byte[(int)Math.Min(fs.Length, TokenSearchBytes)];
            int n = fs.Read(buf, 0, buf.Length);
            head = System.Text.Encoding.UTF8.GetString(buf, 0, n);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        for (int i = 0; i < runs.Count; i++)
        {
            // a marker that could not be read has no start time: its process id alone names the run
            string token = runs[i].StartTicks != 0 ? RunToken(runs[i].Pid, runs[i].StartTicks)
                : "crash-marker run " + runs[i].Pid.ToString(CultureInfo.InvariantCulture) + ":";
            if (head.Contains(token, StringComparison.Ordinal)) return runs[i];
        }
        return null;
    }

    /// <summary>Where the crashed runs' log (<see cref="PreviousLog(string,IReadOnlyList{CrashedRun})"/>) is kept: <see cref="LastCrashLogName"/>
    /// beside <paramref name="logPath"/> (the name does not start with the log's own, so the rotation never counts or removes
    /// it), or null when there is none or the file cannot be made. It is empty here, an older crash's text goes;
    /// <see cref="CrashDetails.AddTo"/> writes it from <paramref name="source"/>, the log of <paramref name="run"/>.</summary>
    public static string KeepLastCrashLog(string logPath, IReadOnlyList<CrashedRun> crashedRuns, out CrashedRun run, out string source)
    {
        source = PreviousLog(logPath, crashedRuns, out run);
        if (source == null) return null;
        string dest = Path.Combine(Path.GetDirectoryName(logPath), LastCrashLogName);
        try { File.WriteAllText(dest, ""); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return dest;
    }
}
