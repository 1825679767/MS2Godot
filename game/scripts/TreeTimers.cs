using System;
using Godot;

namespace Ms2Godot;

/// <summary>
/// One-shot scene tree timers. <c>GetTree().CreateTimer(s).Timeout += f</c> leaves the timer's C# wrapper to the GC: the
/// wrapper holds a reference, so a timer that has fired stays an engine object, and its wrapper a tracked one, until a
/// collection finalizes it (a skill cast's delayed sounds and timed effect ends left ~50 a minute on a boss field). The
/// wrapper here is disposed once the handler is connected; the tree holds the timer until it fires.
/// </summary>
public static class TreeTimers
{
    public static void After(SceneTree tree, double seconds, Action then, bool ignoreTimeScale = false)
    {
        using var t = tree.CreateTimer(seconds, ignoreTimeScale: ignoreTimeScale);
        t.Timeout += then;
    }

    /// <summary>
    /// <paramref name="then"/> on the next process frame: a poll on data (a server's answer, a load) that goes on as soon as
    /// the data is there, not on a fixed step. A zero timer fires at the next frame's timer pass.
    /// </summary>
    public static void NextFrame(SceneTree tree, Action then) => After(tree, 0, then, ignoreTimeScale: true);
}
