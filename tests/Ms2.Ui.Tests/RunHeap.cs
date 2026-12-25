using System;
using System.IO;
using System.Threading;
using NUnit.Framework;

namespace Ms2Godot.Tests;

/// <summary>What the garbage collector finds alive over the run, against the process's heap limit (the csproj's GCHeapHardLimit):
/// at the limit a test fails with an OutOfMemoryException on whatever it allocates next, so the run says how near it came before
/// that happens. Read after every full collection, since between two of them the heap also holds garbage and grows toward the
/// limit whatever is alive.
/// With MS2_HEAP_LOG set to a file, every fixture end also writes a line there.</summary>
static class RunHeap
{
    const double WarnAt = 0.85;
    static readonly object gate = new();
    static readonly string log = Environment.GetEnvironmentVariable("MS2_HEAP_LOG");
    static readonly DateTime start = DateTime.UtcNow;
    static long peak, lastLive, forced;
    static string peakAfter = "", lastEnded = "";
    static int watching;

    /// <summary>Reads the heap after every full collection from now on.</summary>
    public static void Watch()
    {
        if (Interlocked.Exchange(ref watching, 1) == 0) _ = new AfterFullCollection();
    }

    // Unreachable at once, so its finalizer runs after each collection of its generation, which is the oldest from the second time on.
    sealed class AfterFullCollection
    {
        ~AfterFullCollection()
        {
            if (Environment.HasShutdownStarted) return;
            Read();
            GC.ReRegisterForFinalize(this);
        }
    }

    static void Read()
    {
        var i = GC.GetGCMemoryInfo(GCKind.Any);
        if (i.Generation < GC.MaxGeneration) return;
        long live = i.HeapSizeBytes - i.FragmentedBytes;
        lock (gate)
        {
            lastLive = live;
            if (live > peak) { peak = live; peakAfter = lastEnded; }
        }
    }

    /// <summary>What the last full collection left alive; 0 before the first.</summary>
    public static long LastLive { get { lock (gate) return lastLive; } }

    /// <summary>A collection the release rule made (see <see cref="FixtureReleaseAttribute"/>), counted for the report.</summary>
    public static void Forced() { lock (gate) forced++; }

    /// <summary>A fixture has ended and its statics are released.</summary>
    public static void Ended(string fixture)
    {
        lock (gate)
        {
            lastEnded = fixture;
            if (string.IsNullOrEmpty(log)) return;
            var i = GC.GetGCMemoryInfo(GCKind.Any);
            File.AppendAllText(log, FormattableString.Invariant(
                $"{(DateTime.UtcNow - start).TotalSeconds:F0}\t{fixture}\tlive {(i.HeapSizeBytes - i.FragmentedBytes) >> 20}\tgen {i.Generation}\ttotal {GC.GetTotalMemory(false) >> 20}\tcommitted {i.TotalCommittedBytes >> 20}\tfragmented {i.FragmentedBytes >> 20}\tgen2 {GC.CollectionCount(2)}\tpeak {peak >> 20}\tpause {GC.GetTotalPauseDuration().TotalSeconds:F0}\n"));
        }
    }

    public static void Report()
    {
        Read();
        lock (gate)
            foreach (var line in Lines(peak, GC.GetGCMemoryInfo(GCKind.Any).TotalAvailableMemoryBytes, GC.CollectionCount(2), peakAfter))
                TestContext.Error.WriteLine(line);
        // what every fixture's statics still hold once the last one is released: the run-long data (pack sets, tables, library movies)
        double pause = GC.GetTotalPauseDuration().TotalSeconds;
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        long kept = GC.GetTotalMemory(true);
        TestContext.Error.WriteLine(FormattableString.Invariant(
            $"HEAP kept after the last fixture {kept >> 20} MB, {pause:F0} s of garbage collection pauses, {Interlocked.Read(ref forced)} collections forced by the release rule"));
    }

    /// <summary>The run's line, and a second one when the peak passed <see cref="WarnAt"/> of the limit.</summary>
    internal static string[] Lines(long peak, long limit, int full, string after)
    {
        var line = FormattableString.Invariant(
            $"HEAP peak {peak >> 20} MB alive of {limit >> 20} MB ({100.0 * peak / limit:F0} %), {full} full collections, highest after {(after == "" ? "no fixture" : after)}");
        return peak <= limit * WarnAt ? [line]
            : [line, FormattableString.Invariant($"HEAP NEAR ITS LIMIT: over {WarnAt * 100:F0} %; find what stays alive (MS2_HEAP_LOG) before a test runs out of memory")];
    }
}
