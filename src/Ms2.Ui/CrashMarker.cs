using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Ms2.Ui;

/// <summary>
/// Port extension, the crash report on the next launch: each run of the game leaves a marker file
/// (<c>running-&lt;pid&gt;.marker</c>, holding the process start time) while it runs, and its clean quit removes it. A marker
/// whose process is no longer running (no process with that id, or one that started at another time: the id was reused)
/// is a run that ended without the clean quit. Several copies of the game running at once each keep their own marker, so
/// a second start does not take the first one for a crash. Nothing leaves the machine: the last crashed run's log is copied
/// beside the normal log (<see cref="LastCrashLogName"/>) and the player can open the folder.
/// </summary>
public static class CrashMarker
{
    public const string MarkerPrefix = "running-", MarkerExtension = ".marker", LastCrashLogName = "last-crash.log";

    /// <summary>The start time a live process with this id must have to still be the run that wrote the marker.</summary>
    static readonly long StartSlackTicks = TimeSpan.TicksPerSecond * 2;

    public static string MarkerPath(string dir, int pid) =>
        Path.Combine(dir, MarkerPrefix + pid.ToString(CultureInfo.InvariantCulture) + MarkerExtension);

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
            return Math.Abs(p.StartTime.ToUniversalTime().Ticks - startTicks) <= StartSlackTicks;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Marks this run as started in <paramref name="dir"/>. Returns true when an earlier run's marker is left whose process
    /// is gone (<paramref name="alive"/> false), or that cannot be read: that run ended without a clean quit. Those markers
    /// are removed, so one crash is reported once.
    /// </summary>
    public static bool Begin(string dir, int pid, long startTicks, Func<int, long, bool> alive)
    {
        Directory.CreateDirectory(dir);
        bool crashed = false;
        foreach (var f in Directory.GetFiles(dir, MarkerPrefix + "*" + MarkerExtension))
        {
            if (TryRead(f, out int p, out long t) && ((p == pid && t == startTicks) || alive(p, t))) continue;   // this run, or one running
            crashed = true;
            TryDelete(f);
        }
        File.WriteAllText(MarkerPath(dir, pid), startTicks.ToString(CultureInfo.InvariantCulture));
        return crashed;
    }

    /// <summary>The clean quit: this run's marker goes.</summary>
    public static void End(string dir, int pid) => TryDelete(MarkerPath(dir, pid));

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

    /// <summary>
    /// The previous run's log: the newest copy the engine's log rotation made of <paramref name="logPath"/> at this start
    /// (<c>godot2026-12-20T18.10.11.log</c> beside <c>godot.log</c>: the base name, the date and time, the extension). Null
    /// when there is none (file logging off, or one log file kept).
    /// </summary>
    public static string PreviousLog(string logPath)
    {
        string dir = Path.GetDirectoryName(logPath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
        string stem = Path.GetFileNameWithoutExtension(logPath), ext = Path.GetExtension(logPath);
        string best = null;
        foreach (var f in Directory.GetFiles(dir, stem + "*" + ext))
        {
            string name = Path.GetFileName(f);
            if (name.Length <= stem.Length + ext.Length || !char.IsAsciiDigit(name[stem.Length])) continue;
            if (!string.Equals(Path.GetExtension(name), ext, StringComparison.Ordinal)) continue;
            if (best == null || string.CompareOrdinal(name, Path.GetFileName(best)) > 0) best = f;
        }
        return best;
    }

    /// <summary>Copies the previous run's log to <see cref="LastCrashLogName"/> beside <paramref name="logPath"/> (the name
    /// does not start with the log's own, so the rotation never counts or removes it). The copy's path, or null.</summary>
    public static string KeepLastCrashLog(string logPath)
    {
        string prev = PreviousLog(logPath);
        if (prev == null) return null;
        string dest = Path.Combine(Path.GetDirectoryName(logPath), LastCrashLogName);
        try
        {
            File.Copy(prev, dest, overwrite: true);
            return dest;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}
