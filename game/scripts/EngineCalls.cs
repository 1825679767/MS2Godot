using System;
using System.Collections.Concurrent;
using Godot;

namespace Ms2Godot;

/// <summary>
/// The log lines of code that can run on a worker thread (a pool task: the setup build, a failed send). GD.Print and
/// GD.PushWarning are engine calls, and one a worker makes after the quit reaches the engine's teardown (the exit crash
/// of the music decode, SIGSEGV). On the main thread a line goes straight to the engine; on another thread it waits in a
/// queue that <see cref="QuitFinalizers"/> empties each frame on the main thread. Once the quit closes the queue
/// (<see cref="QuitFinalizers"/>' _ExitTree, after every other node has left the tree) a worker's line goes to the
/// process's standard error instead, which makes no engine call.
/// </summary>
public static class EngineCalls
{
    static int mainThread = -1;
    static volatile bool closed;
    static readonly ConcurrentQueue<(bool Warning, string Text)> pending = new();

    /// <summary>Held by a worker for an engine call it makes itself (an engine object built off the main thread) and by the
    /// quit while it closes; a worker checks <see cref="Closed"/> under it, so no such call runs into the engine's teardown.</summary>
    public static readonly object Gate = new();

    static int working;

    /// <summary>A worker starts engine work of its own that takes a while (pixels decoded, a texture or mesh handed to the renderer).
    /// Unlike <see cref="Gate"/> it keeps nobody waiting: several workers may be in it at once, the main thread takes the gate
    /// meanwhile, and only the quit waits for them. False: the quit has closed the engine calls, so make none and do not call
    /// <see cref="Leave"/>.</summary>
    public static bool Enter()
    {
        System.Threading.Interlocked.Increment(ref working);
        if (!closed) return true;
        System.Threading.Interlocked.Decrement(ref working);
        return false;
    }

    /// <summary>The end of <see cref="Enter"/>'s work.</summary>
    public static void Leave() => System.Threading.Interlocked.Decrement(ref working);

    /// <summary>The quit has closed the engine calls (read under <see cref="Gate"/>).</summary>
    public static bool Closed => closed;

    /// <summary>Whether the caller is the engine's main thread (the one that opened the queue).</summary>
    public static bool OnMainThread => System.Environment.CurrentManagedThreadId == mainThread;

    public static void Print(string text) => Log(false, text);

    public static void Warn(string text) => Log(true, text);

    /// <summary>A warning logged once for <paramref name="key"/> (a file that fails to decode, read again by each user of it);
    /// any thread.</summary>
    public static void WarnOnce(string key, string text)
    {
        bool first;
        lock (warnedOnce) first = warnedOnce.Add(key);
        if (first) Warn(text);
    }

    static readonly System.Collections.Generic.HashSet<string> warnedOnce = new(StringComparer.Ordinal);

    static void Log(bool warning, string text)
    {
        if (closed) { Console.Error.WriteLine(text); return; }
        if (OnMainThread) Write(warning, text);
        else pending.Enqueue((warning, text));
    }

    static void Write(bool warning, string text)
    {
        if (warning) GD.PushWarning(text); else GD.Print(text);
    }

    /// <summary>The main thread's start (the first autoload entering the tree).</summary>
    internal static void Open()
    {
        mainThread = System.Environment.CurrentManagedThreadId;
        closed = false;
    }

    /// <summary>Writes the queued lines (the main thread, each frame).</summary>
    internal static void Drain()
    {
        while (pending.TryDequeue(out var line)) Write(line.Warning, line.Text);
    }

    /// <summary>The quit: the queued lines are written, later ones go to standard error.</summary>
    internal static void Close()
    {
        lock (Gate)
        {
            Drain();
            closed = true;
        }
        // outside the gate: work that started before may take it to hand over what it made
        System.Threading.Interlocked.MemoryBarrier();
        while (System.Threading.Volatile.Read(ref working) > 0) System.Threading.Thread.Yield();
    }
}
