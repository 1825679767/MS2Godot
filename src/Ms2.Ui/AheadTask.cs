namespace Ms2.Ui;

/// <summary>
/// Work a pool worker does ahead of time, which whoever needs it first does itself when no worker has begun it. Waiting for a
/// Task.Run from a thread outside the pool (the main thread) waits for everything queued before it too: with two cores and a
/// field that streams in, that is much more than the work itself.
/// </summary>
public static class AheadTask
{
    /// <summary>Queues <paramref name="make"/> for a worker.</summary>
    public static Task<T> Run<T>(Func<T> make)
    {
        var t = new Task<T>(make);
        ThreadPool.UnsafeQueueUserWorkItem(static t => Begin(t), t, preferLocal: false);
        return t;
    }

    /// <summary>The result, made here when no worker has begun, else waited for. What the work threw is thrown.</summary>
    public static T Take<T>(Task<T> started)
    {
        Begin(started);
        return started.GetAwaiter().GetResult();
    }

    // a task runs once: who comes second finds it started
    static void Begin(Task t)
    {
        if (t.Status != TaskStatus.Created) return;
        try { t.RunSynchronously(TaskScheduler.Default); }
        catch (InvalidOperationException) { }    // begun by the other thread in between; what the work throws stays in the task
    }
}
