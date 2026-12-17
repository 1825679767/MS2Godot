namespace Ms2Godot;

/// <summary>
/// A field load's wait for work on a pool thread it needs before it goes on (the own body's bore text keys,
/// Field.ListOwnBoreEffects). Behind a loading screen (<paramref name="staged"/>) the load gives whole frames back until
/// the work is done; a load with no loading screen (built in one frame) blocks on it, as its one frame would. Before, the
/// wait looped on the load's frame budget, which gives no frame back for the first 10 ms of a frame (and never without a
/// loading screen): the main thread spun on the task's state until it finished. Godot-free: tests drive it with made-up
/// frames.
/// </summary>
public static class LoadWait
{
    /// <summary>Waits for <paramref name="task"/> (its fault observed, not thrown) and returns the frames it gave back
    /// (<paramref name="nextFrame"/> calls).</summary>
    public static async System.Threading.Tasks.Task<int> ForTask(System.Threading.Tasks.Task task, bool staged,
        System.Func<System.Threading.Tasks.Task> nextFrame)
    {
        int waited = 0;
        if (staged)
            while (!task.IsCompleted) { waited++; await nextFrame(); }
        else if (!task.IsCompleted)
        {
            try { task.Wait(); }
            catch (System.AggregateException) { }   // observed below
        }
        if (task.IsFaulted) _ = task.Exception;
        return waited;
    }
}
