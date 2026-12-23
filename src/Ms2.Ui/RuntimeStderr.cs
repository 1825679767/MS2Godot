using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Ms2.Ui;

/// <summary>
/// Port extension, for the crash report: the process's standard error goes to a file in the log folder. The .NET runtime writes
/// why it ends the process (an unhandled exception, a stack overflow, a fault in managed code) to standard error only, and
/// the C library does the same for heap corruption; a game started from a menu has none, so the reason was lost. The engine's
/// own log keeps what the engine prints, never these.
/// <para>Standard error is left as it is when somebody already keeps it: a terminal, or a file it was sent to. The file is made
/// once at the start and costs nothing until something is written to it. The engine's warnings go there too, so on Linux it is
/// emptied when it has grown past <see cref="MaxBytes"/> (the engine's log has them). A program that outlives the game (the
/// browser) must not get it, or it would write to it after the quit: start one inside <see cref="ForChild"/>.</para>
/// </summary>
public static class RuntimeStderr
{
    public const string Prefix = "runtime-", Extension = ".log";

    /// <summary>The size past which the file is emptied, and how often it is looked at.</summary>
    internal const long MaxBytes = 4 * 1024 * 1024;
    static readonly TimeSpan TrimEvery = TimeSpan.FromSeconds(30);

    static SafeFileHandle file;
    static int before = -1;   // what standard error was, -1 when it was closed (Linux)
    static Timer trim;
    static readonly object childLock = new();

    /// <summary>The run's file: beside the engine's log, by a name its rotation does not count.</summary>
    public static string PathOf(string logFolder, int pid) =>
        Path.Combine(logFolder, Prefix + pid.ToString(CultureInfo.InvariantCulture) + Extension);

    /// <summary>Sends standard error to the run's file. False when it stays where it is (a terminal, a file, another system,
    /// or the file cannot be made).</summary>
    public static bool Redirect(string logFolder, int pid)
    {
        if (file != null || !(OperatingSystem.IsLinux() || OperatingSystem.IsWindows()) || Kept()) return false;
        SafeFileHandle made = null;
        try
        {
            Directory.CreateDirectory(logFolder);
            made = File.OpenHandle(PathOf(logFolder, pid), FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            if (OperatingSystem.IsWindows() ? SetStdHandle(StdErrorHandle, made.DangerousGetHandle()) : RedirectLinux((int)made.DangerousGetHandle()))
            {
                file = made;   // held to the process's end: standard error is this file now
                if (OperatingSystem.IsLinux()) trim = new Timer(_ => Trim(MaxBytes), null, TrimEvery, TrimEvery);
                return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException) { }
        if (made == null) return false;
        made.Dispose();
        TryDelete(PathOf(logFolder, pid));
        return false;
    }

    /// <summary>Empties the file when it is longer than <paramref name="max"/>; what is written next stands at its start.</summary>
    internal static void Trim(long max)
    {
        try { if (file != null && RandomAccess.GetLength(file) > max) RandomAccess.SetLength(file, 0); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Starts a program that can outlive the game: it gets the standard error the game was started with, not the
    /// run's file. The runtime's own last words still go to the file meanwhile (<see cref="RedirectLinux"/>).</summary>
    public static void ForChild(Action start)
    {
        if (file == null || !OperatingSystem.IsLinux()) { start(); return; }   // a Windows program inherits no handle
        lock (childLock)
        {
            int none = before < 0 ? open("/dev/null", WriteOnly | CloseOnExec) : -1;
            try
            {
                dup2(before < 0 ? none : before, 2);
                start();
            }
            finally
            {
                dup2((int)file.DangerousGetHandle(), 2);
                if (none >= 0) close(none);
            }
        }
    }

    /// <summary>For a test: standard error as it was, and the file let go.</summary>
    internal static void Undo()
    {
        if (file == null) return;
        trim?.Dispose();
        if (before >= 0) { dup2(before, 2); close(before); }
        file.Dispose();
        (file, trim, before) = (null, null, -1);
    }

    /// <summary>The clean quit: the run's file goes (what is written after it is lost, as it was without the file).</summary>
    public static void RemoveOwn(string logFolder, int pid)
    {
        if (file == null) return;
        TryDelete(PathOf(logFolder, pid));
    }

    /// <summary>Removes the files of runs that are over: every one but those <paramref name="keep"/> is true for.</summary>
    public static void RemoveOthers(string logFolder, Func<int, bool> keep) => RemoveOthers(logFolder, Prefix, Extension, keep);

    /// <summary>The same for another kind of file named by its process.</summary>
    internal static void RemoveOthers(string logFolder, string prefix, string extension, Func<int, bool> keep)
    {
        string[] files;
        try { files = Directory.Exists(logFolder) ? Directory.GetFiles(logFolder, prefix + "*" + extension) : Array.Empty<string>(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        foreach (var f in files)
        {
            string name = Path.GetFileNameWithoutExtension(f);
            if (int.TryParse(name.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int pid) && !keep(pid)) TryDelete(f);
        }
    }

    internal static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Whether what is written to standard error is already kept or seen.</summary>
    static bool Kept()
    {
        if (OperatingSystem.IsWindows())
        {
            IntPtr h = GetStdHandle(StdErrorHandle);   // a windowed program has none
            return h != IntPtr.Zero && h != new IntPtr(-1);
        }
        try
        {
            if (isatty(2) != 0) return true;
            // a standard descriptor is there for child programs too. One that is not was opened after a start with standard
            // error closed, which gave its number to something of the engine's or the runtime's
            if (fcntl(2, GetFlags, 0) is var flags && flags >= 0 && (flags & 1) != 0) return true;
            string target = new FileInfo("/proc/self/fd/2").LinkTarget;   // "/path", "pipe:[1]", "socket:[1]", or none when closed
            return target != null && target.StartsWith('/') && target != "/dev/null";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DllNotFoundException) { return true; }
    }

    /// <summary>Descriptor 2, and the copies of it made before this call: the runtime copies the standard descriptors when it
    /// starts and writes its last message to its copy, not to 2.</summary>
    static bool RedirectLinux(int to)
    {
        var copies = new List<int>();
        int self = System.Environment.ProcessId;
        foreach (var f in Directory.GetFiles("/proc/self/fd"))
            if (int.TryParse(Path.GetFileName(f), NumberStyles.None, CultureInfo.InvariantCulture, out int fd) && fd > 2 && fd != to && SameFile(self, 2, fd))
                copies.Add(fd);
        int old = fcntl(2, CopyCloseOnExec, 3);
        // every write at the end: the descriptors share one position, which stays behind when the file is emptied
        if (fcntl(to, SetStatus, Append) < 0 || dup2(to, 2) < 0) { if (old >= 0) close(old); return false; }
        before = old;
        foreach (int fd in copies) dup3(to, fd, CloseOnExec);
        return true;
    }

    /// <summary>Whether two descriptors are copies of one another (kcmp's KCMP_FILE), not only the same path opened twice.</summary>
    static bool SameFile(int pid, int a, int b)
    {
        nint call = RuntimeInformation.ProcessArchitecture switch { Architecture.X64 => 312, Architecture.Arm64 => 272, _ => 0 };
        return call != 0 && syscall(call, pid, pid, 0, a, b) == 0;
    }

    const int StdErrorHandle = -12, CloseOnExec = 0x80000, WriteOnly = 1, Append = 0x400;
    const int GetFlags = 1, SetStatus = 4, CopyCloseOnExec = 1030;   // fcntl's F_GETFD, F_SETFL, F_DUPFD_CLOEXEC

    [DllImport("libc")] static extern int isatty(int fd);
    [DllImport("libc")] static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport("libc")] static extern int close(int fd);
    [DllImport("libc")] static extern int fcntl(int fd, int command, int value);
    [DllImport("libc")] static extern int dup2(int from, int to);
    [DllImport("libc")] static extern int dup3(int from, int to, int flags);
    [DllImport("libc")] static extern nint syscall(nint number, nint pid1, nint pid2, nint type, nint a, nint b);
    [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int which);
    [DllImport("kernel32.dll")] static extern bool SetStdHandle(int which, IntPtr handle);
}
