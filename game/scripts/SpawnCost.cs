using System.Diagnostics;
using System.Text;

namespace Ms2Godot;

/// <summary>
/// The main thread's time and managed bytes of another player coming into view, per part (mesh build, material, texture
/// upload, skeleton, name tag, shadow ...), for the entry cost check (res://tests/remote_entry_cost.tscn). A part entered
/// inside another one counts for itself alone, so the parts add up to the whole. The calls are empty in a player build
/// (no MS2_TESTHOOKS) and do nothing while <see cref="On"/> is off. Main thread.
/// </summary>
public static class SpawnCost
{
    public enum Part { Hooks, Mesh, Material, Texture, Skeleton, Skin, Dress, ItemEffects, NameTag, Shadow, Body, Ground, Anims, Casts, Mount, Pet, Leave, Prep, Buffs, Shown }

    public static readonly int Parts = Enum.GetValues<Part>().Length;
    /// <summary>Counts; off but in the check and while a live check run dresses a player.</summary>
    public static bool On;
    /// <summary>Since the last <see cref="Reset"/>: Stopwatch ticks, bytes and calls by part.</summary>
    public static readonly long[] Ticks = new long[Parts], Bytes = new long[Parts], Calls = new long[Parts];

    static readonly int[] stack = new int[64];
    static int depth, thread;
    static long cpu;

    /// <summary>The processor time of the parts since the last <see cref="Reset"/>: without the waits for a worker, the disk or a
    /// processor another program holds, which the ticks count (Linux; 0 elsewhere).</summary>
    public static double CpuMs => cpu / 1e6;

#if MS2_TESTHOOKS
    static long ticksAt, bytesAt, cpuAt;
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct TimeSpec { public long Sec, Nsec; }
    [System.Runtime.InteropServices.DllImport("libc")]
    static extern int clock_gettime(int clock, out TimeSpec at);
    static long CpuNow() => OperatingSystem.IsLinux() && clock_gettime(3 /* the thread's own time */, out var t) == 0 ? t.Sec * 1000000000 + t.Nsec : 0;

    /// <summary>The time and bytes since the last mark go to the part on top.</summary>
    static void Charge()
    {
        long t = Stopwatch.GetTimestamp(), b = GC.GetAllocatedBytesForCurrentThread(), c = CpuNow();
        if (depth > 0) { Ticks[stack[depth - 1]] += t - ticksAt; Bytes[stack[depth - 1]] += b - bytesAt; cpu += c - cpuAt; }
        ticksAt = t; bytesAt = b; cpuAt = c;
    }
#endif

    /// <summary>Starts over; the caller's thread is the one counted.</summary>
    public static void Reset()
    {
        thread = System.Environment.CurrentManagedThreadId;
        depth = 0;
        cpu = 0;
        Array.Clear(Ticks); Array.Clear(Bytes); Array.Clear(Calls);
    }

    public static double Ms(Part p) => Ticks[(int)p] * 1000.0 / Stopwatch.Frequency;

    public static void Enter(Part part)
    {
#if MS2_TESTHOOKS
        if (!On || System.Environment.CurrentManagedThreadId != thread || depth >= stack.Length) return;
        Charge();
        stack[depth++] = (int)part;
        Calls[(int)part]++;
#endif
    }

    public static void Leave()
    {
#if MS2_TESTHOOKS
        if (!On || System.Environment.CurrentManagedThreadId != thread || depth == 0) return;
        Charge();
        depth--;
#endif
    }

    /// <summary>The parts that took <paramref name="from"/> ms or more since the last <see cref="Reset"/>, the longest first (for logs).</summary>
    public static string Longest(double from = 1)
    {
        var s = new StringBuilder();
        foreach (var p in Enum.GetValues<Part>().Where(p => Ms(p) >= from).OrderByDescending(Ms))
            s.Append(s.Length > 0 ? ", " : "").Append(p).Append(' ').Append(Ms(p).ToString("0.0")).Append(" ms");
        return s.ToString();
    }
}
