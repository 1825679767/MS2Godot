using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Ms2.Formats.World;

/// <summary>A task scheduler over threads of its own at the system's low priority, for work that may take its time (the
/// night sky's bake, <see cref="SkyVisibility.Bake"/>): it runs on what the game's threads leave idle and holds none of
/// them up. At the first dusk the bake on the thread pool (normal priority, half the cores) took the main thread's core
/// for ~8 ms a frame on a loaded machine. The threads start as work comes, at most <see cref="MaximumConcurrencyLevel"/>,
/// and end after <c>idleMs</c> without any, so a scheduler held for the process costs nothing between bakes.</summary>
public sealed class LowPriorityThreads : TaskScheduler
{
    /// <summary>The process's one: half the cores, as the bake's own share.</summary>
    public static readonly LowPriorityThreads Shared = new(Math.Max(1, Environment.ProcessorCount / 2), "low priority work");

    readonly BlockingCollection<Task> queue = new();
    readonly object gate = new();
    readonly int count, idleMs;
    readonly string name;
    int threads;
    [ThreadStatic] static LowPriorityThreads mine;

    public LowPriorityThreads(int count, string name, int idleMs = 2000)
    {
        this.count = Math.Max(1, count);
        this.name = name;
        this.idleMs = idleMs;
    }

    public override int MaximumConcurrencyLevel => count;

    /// <summary>The threads running now (started and not yet ended for want of work).</summary>
    internal int Threads => Volatile.Read(ref threads);

    /// <summary>The Linux nice value the threads take (Windows: <see cref="ThreadPriority.Lowest"/>).</summary>
    internal const int Nice = 10;

    protected override void QueueTask(Task task)
    {
        lock (gate)
        {
            queue.Add(task);
            if (threads >= count) return;
            threads++;
        }
        new Thread(Run) { IsBackground = true, Name = name, Priority = ThreadPriority.Lowest }.Start();
    }

    void Run()
    {
        mine = this;
        Lower();
        while (true)
        {
            if (!queue.TryTake(out var task, idleMs))
            {
                // ends only with nothing queued, under the gate QueueTask counts under: a task added meanwhile either sees
                // this thread gone and starts one, or is still here for this one
                lock (gate)
                {
                    if (queue.Count > 0) continue;
                    threads--;
                }
                mine = null;
                return;
            }
            TryExecuteTask(task);
        }
    }

    // Thread.Priority sets a thread's priority on Windows; on Linux and Android a thread's own nice value does
    // (setpriority on a thread id is that thread's alone). Where neither applies the threads stay at the normal priority.
    static void Lower()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsAndroid()) return;
        try { SetPriority(0, GetTid(), Nice); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }

    [DllImport("libc", EntryPoint = "setpriority")]
    static extern int SetPriority(int which, int who, int prio);

    [DllImport("libc", EntryPoint = "gettid")]
    static extern int GetTid();

    // a task waited on from one of these threads (Parallel.For's first part, the caller's) runs here at once
    protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) =>
        mine == this && !taskWasPreviouslyQueued && TryExecuteTask(task);

    protected override IEnumerable<Task> GetScheduledTasks() => queue.ToArray();
}
