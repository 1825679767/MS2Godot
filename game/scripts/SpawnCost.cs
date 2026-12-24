using System.Diagnostics;

namespace Ms2Godot;

/// <summary>
/// The main thread's time and managed bytes of another player coming into view, per part (mesh build, material, texture
/// upload, skeleton, name tag, shadow ...), for the entry cost check (res://tests/remote_entry_cost.tscn). A part entered
/// inside another one counts for itself alone, so the parts add up to the whole. The calls are left out of a player build
/// (no MS2_TESTHOOKS) and do nothing while <see cref="On"/> is off. Main thread.
/// </summary>
public static class SpawnCost
{
    public enum Part { Hooks, Mesh, Material, Texture, Skeleton, Skin, Dress, ItemEffects, NameTag, Shadow, Body, Ground, Anims, Casts, Mount, Pet, Leave, Prep }

    public static readonly int Parts = Enum.GetValues<Part>().Length;
    /// <summary>Counts; off but in the check.</summary>
    public static bool On;
    /// <summary>Since the last <see cref="Reset"/>: Stopwatch ticks, bytes and calls by part.</summary>
    public static readonly long[] Ticks = new long[Parts], Bytes = new long[Parts], Calls = new long[Parts];

    static readonly int[] stack = new int[64];
    static int depth, thread;
    static long ticksAt, bytesAt;

    /// <summary>Starts over; the caller's thread is the one counted.</summary>
    public static void Reset()
    {
        thread = System.Environment.CurrentManagedThreadId;
        depth = 0;
        Array.Clear(Ticks); Array.Clear(Bytes); Array.Clear(Calls);
    }

    public static double Ms(Part p) => Ticks[(int)p] * 1000.0 / Stopwatch.Frequency;

    [Conditional("MS2_TESTHOOKS")]
    public static void Enter(Part part)
    {
        if (!On || System.Environment.CurrentManagedThreadId != thread || depth >= stack.Length) return;
        Charge();
        stack[depth++] = (int)part;
        Calls[(int)part]++;
    }

    [Conditional("MS2_TESTHOOKS")]
    public static void Leave()
    {
        if (!On || System.Environment.CurrentManagedThreadId != thread || depth == 0) return;
        Charge();
        depth--;
    }

    /// <summary>The time and bytes since the last mark go to the part on top.</summary>
    static void Charge()
    {
        long t = Stopwatch.GetTimestamp(), b = GC.GetAllocatedBytesForCurrentThread();
        if (depth > 0) { Ticks[stack[depth - 1]] += t - ticksAt; Bytes[stack[depth - 1]] += b - bytesAt; }
        ticksAt = t; bytesAt = b;
    }
}
