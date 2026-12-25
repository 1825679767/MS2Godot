namespace Ms2Godot.Tests;

/// <summary>
/// The measurement for the "N calls allocate nothing" (or under a budget) tests, shared by every test project.
/// A single window around a loop counts more than the calls: the JIT runs on the test thread inside it. A loop of a
/// thousand or more turns makes the runtime compile the method that holds it again mid-run (on-stack replacement), and a
/// method called for the first time in the window is compiled there too. That compile can allocate on the thread: a few
/// bytes (the 24 B a Release run reads) or, with other tests running in parallel, kilobytes (a FieldReactorsTests window
/// of 100000 polls read 872, 7488 and 7944 B in 3 of 6 parallel Release runs, at the compile of its own loop, and 0 B
/// alone). It happens once, so a window run again reads only the calls; a real per-call allocation shows up in every
/// window. So up to 5 windows all run and the least is kept, and the counter is read inside, around the calls alone,
/// never with a constraint or a message built between the reads. A window that reads 0 does not end the loop: a leak that
/// grows a collection allocates only when it doubles, so some windows read 0 and others do not. Of the windows that read
/// something while another read 0, at most <see cref="CompileWindows"/> are taken for a compile at once; with more, 5 windows
/// run again, and when one of those reads something too it is growth and the greatest window is returned so the test fails.
/// </summary>
static class Alloc
{
    /// <summary>Windows run.</summary>
    public const int Windows = 5;

    /// <summary>The windows that may read bytes while another reads 0: a one-time JIT compile or on-stack replacement.</summary>
    public const int CompileWindows = 1;

    /// <summary>The least bytes <paramref name="calls"/> allocates over 5 windows, all run; the greatest when the windows that
    /// read bytes beside a window of 0 are more than <see cref="CompileWindows"/> and 5 more windows read bytes too (a growing collection).
    /// <paramref name="calls"/> must leave the state so that it can run again.</summary>
    public static long Least(Action calls) => Least(() =>
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        calls();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    });

    /// <summary><see cref="Least(Action)"/> for a window that measures itself and returns its bytes (one that must set
    /// something up outside the count each time).</summary>
    public static long Least(Func<long> window)
    {
        var (least, most, nonzero) = Run(window);
        if (least > 0 || nonzero <= CompileWindows) return least;
        // Two compiles (a callee's and the loop's own) or growth: as many windows again tell. The compiles are over, while a
        // collection that doubles must double once more before it holds twice the calls.
        (_, long again, _) = Run(window);
        return again > 0 ? Math.Max(most, again) : 0;
    }

    static (long Least, long Most, int NonZero) Run(Func<long> window)
    {
        long least = long.MaxValue, most = 0;
        int nonzero = 0;
        for (int i = 0; i < Windows; i++)
        {
            long bytes = window();
            least = Math.Min(least, bytes);
            most = Math.Max(most, bytes);
            if (bytes > 0) nonzero++;
        }
        return (least, most, nonzero);
    }

    /// <summary>The least bytes of <paramref name="windows"/> windows that all run, the window's index given: for a run of
    /// calls cut into consecutive parts (the state the last part leaves is what the test reads next), where a run again from
    /// the start would not be the same calls. A per-call allocation shows in every part, a one-time compile in one.</summary>
    public static long LeastOfParts(int windows, Action<int> part)
    {
        long least = long.MaxValue;
        for (int k = 0; k < windows; k++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            part(k);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        return least;
    }
}
