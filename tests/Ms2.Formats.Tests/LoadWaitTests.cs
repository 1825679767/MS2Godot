using Ms2Godot;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// <see cref="LoadWait.ForTask"/>, the field load's wait for the own body's bore keys (Field.ListOwnBoreEffects): behind a
/// loading screen it gives one frame back per check, and without one it blocks once. Before, it looped on the load's frame
/// budget, which returns at once inside a frame's first 10 ms (and always without a loading screen): the main thread spun
/// on the task's state, thousands of checks per frame.
/// </summary>
public class LoadWaitTests
{
    [Test]
    public void BehindALoadingScreenEachCheckGivesAFrameBack()
    {
        var keys = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        int frames = 0;
        async Task NextFrame()
        {
            await Task.Delay(2);
            if (++frames == 3) keys.SetResult(0);
        }
        Assert.That(LoadWait.ForTask(Task.CompletedTask, staged: true, NextFrame).Result, Is.EqualTo(0), "a finished task waits no frame");
        var wait = LoadWait.ForTask(keys.Task, staged: true, NextFrame);
        Assert.That(wait.Wait(TimeSpan.FromSeconds(10)), Is.True);
        Assert.That(wait.Result, Is.EqualTo(3), "checks of the task's state: one per frame given back");
        Assert.That(frames, Is.EqualTo(3));
    }

    [Test]
    public void WithoutALoadingScreenTheWaitBlocksOnce()
    {
        int frames = 0;
        Task NextFrame() { frames++; return Task.CompletedTask; }
        var keys = Task.Run(() => Thread.Sleep(30));
        var wait = LoadWait.ForTask(keys, staged: false, NextFrame);
        Assert.That(wait.IsCompleted, Is.True, "the wait finished in the call (the load's one frame)");
        Assert.That(wait.Result, Is.EqualTo(0), "no frame given back and no spin");
        Assert.That(frames, Is.EqualTo(0));

        var failed = Task.Run(() => throw new InvalidOperationException("keys"));
        var after = LoadWait.ForTask(failed, staged: false, NextFrame);
        Assert.That(after.IsCompletedSuccessfully, Is.True, "a failed task's fault is observed, not thrown");
        Assert.That(failed.IsFaulted, Is.True);
    }
}
