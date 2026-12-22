namespace Ms2.Net;

/// <summary>
/// A background loop that runs at most once at a time and only while it is needed. <see cref="Start"/> may come from any thread; one
/// that comes while the loop is just ending is not lost, because the loop asks again after it has given up its place.
/// </summary>
/// <param name="needed">true while the loop has work; the caller makes it true before <see cref="Start"/></param>
/// <param name="step">one round, with its own wait</param>
public sealed class SoloLoop(Func<bool> needed, Func<Task> step) {
    int running;

    public void Start() {
        if (Interlocked.Exchange(ref running, 1) != 0) return;
        _ = Task.Run(RunAsync);
    }

    async Task RunAsync() {
        try { while (needed()) await step(); }
        finally { Interlocked.Exchange(ref running, 0); }   // a full fence: the read below sees what a refused Start was for
        if (needed()) Start();
    }
}
