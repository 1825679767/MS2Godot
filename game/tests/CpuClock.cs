using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// The processor time of the main thread, the render thread and all others over a run of frames, for the measuring scenes: from
/// the scheduler's counters (Linux: /proc/self/task/N/schedstat, nanoseconds on a core), so a wait, a frame cap or another
/// program holding the core is not in it. <see cref="FindRenderThread"/> once, a few frames before the first use.
/// </summary>
sealed class CpuClock
{
    public static int RenderTid;
    [DllImport("libc")] static extern int gettid();
    public static void FindRenderThread() => RenderingServer.CallOnRenderThread(Callable.From(() => RenderTid = gettid()));

    readonly Dictionary<int, long> at = Read();
    readonly long bytes = GC.GetAllocatedBytesForCurrentThread(), started = Stopwatch.GetTimestamp();
    /// <summary>The frames of the run, counted by the caller.</summary>
    public int Frames;
    /// <summary>Per frame once <see cref="End"/> was called; <see cref="GpuMs"/> is the caller's.</summary>
    public double MainMs, RenderMs, OtherMs, GpuMs, Bytes;
    /// <summary>The whole run's wall and thread time, ms.</summary>
    public double WallMs, MainAll, RenderAll, OtherAll;

    static Dictionary<int, long> Read()
    {
        var to = new Dictionary<int, long>();
        foreach (var d in Directory.EnumerateDirectories("/proc/self/task"))
            try
            {
                string s = File.ReadAllText(d + "/schedstat");
                to[int.Parse(Path.GetFileName(d), CultureInfo.InvariantCulture)] = long.Parse(s.AsSpan(0, s.IndexOf(' ')), CultureInfo.InvariantCulture);
            }
            catch (IOException) { }   // a thread that ended meanwhile
        return to;
    }

    public CpuClock End()
    {
        long b = GC.GetAllocatedBytesForCurrentThread() - bytes;
        WallMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        foreach (var (tid, ns) in Read())
        {
            double ms = (ns - at.GetValueOrDefault(tid)) / 1e6;
            if (tid == System.Environment.ProcessId) MainAll += ms;
            else if (tid == RenderTid) RenderAll += ms;
            else OtherAll += ms;
        }
        int k = Math.Max(1, Frames);
        (MainMs, RenderMs, OtherMs, Bytes) = (MainAll / k, RenderAll / k, OtherAll / k, (double)b / k);
        return this;
    }

    public static string Load() => File.Exists("/proc/loadavg") ? File.ReadAllText("/proc/loadavg").Split(' ')[0] : "?";
    public static double Median(IEnumerable<CpuClock> l, Func<CpuClock, double> of) { var v = l.Select(of).OrderBy(x => x).ToList(); return v.Count == 0 ? 0 : v[v.Count / 2]; }
}
