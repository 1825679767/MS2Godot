using System;
using System.IO;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// A move to another server waits under the loading screen for the new server's field entry. The wait checks each frame
/// and goes on in the frame the entry is there; a fixed 50 ms step added up to 50 ms to every such move.
/// </summary>
public class MoveReadyPollTests
{
    [Test]
    public void MoveWaitsCheckEveryFrame()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "game"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root with game/ not found");
        var field = File.ReadAllText(Path.Combine(dir!.FullName, "game", "scripts", "world", "FieldContents.cs"));
        Assert.That(field, Does.Contain("if (moveReady != null && !moveReady()) { TreeTimers.NextFrame(GetTree(), Fire); return; }"),
            "the loading screen's wait for the new server's entry checks again next frame");
        Assert.That(field, Does.Contain("WaitForEntry(tree, map, ready, abandoned);"),
            "the field entry's wait for the new server goes through its own poll");
        Assert.That(field, Does.Contain("else TreeTimers.NextFrame(tree, poll);"),
            "the field entry's wait for the new server checks again next frame");
        Assert.That(field, Does.Not.Contain("0.05, Fire"), "no fixed step on the move wait");
        Assert.That(field, Does.Not.Contain("0.05, () => ServerMove("), "no fixed step on the entry wait");
        Assert.That(field, Does.Not.Contain("0.05, poll"), "no fixed step on the entry poll");
        var timers = File.ReadAllText(Path.Combine(dir.FullName, "game", "scripts", "TreeTimers.cs"));
        Assert.That(timers, Does.Contain("NextFrame(SceneTree tree, Action then) => After(tree, 0, then, ignoreTimeScale: true)"));
    }
}
