using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The reconnect's driver loop: one at a time, and a start that comes while it ends is not lost.</summary>
public class SoloLoopTests {
    /// <summary>The next reconnect begins between the loop's last look (nothing to do) and its end: the refused start still gets its round.</summary>
    [Test] public async Task AStartWhileTheLoopIsEndingStillRuns() {
        SoloLoop loop = null;
        int rounds = 0;
        bool work = true, second = false;
        var done = new TaskCompletionSource();
        loop = new SoloLoop(() => {
            bool now = Volatile.Read(ref work);
            if (!now && !second) { second = true; Volatile.Write(ref work, true); loop.Start(); }   // after the look, before the end
            return now;
        }, () => {
            Volatile.Write(ref work, false);
            if (Interlocked.Increment(ref rounds) == 2) done.TrySetResult();
            return Task.CompletedTask;
        });
        loop.Start();
        await Task.WhenAny(done.Task, Task.Delay(2000));
        Assert.That(rounds, Is.EqualTo(2));
    }

    [Test] public async Task OnlyOneLoopRunsAtATime() {
        int inside = 0, most = 0, rounds = 0;
        var loop = new SoloLoop(() => Volatile.Read(ref rounds) < 20, async () => {
            most = Math.Max(most, Interlocked.Increment(ref inside));
            await Task.Delay(1);
            Interlocked.Decrement(ref inside);
            Interlocked.Increment(ref rounds);
        });
        for (int i = 0; i < 8; i++) loop.Start();
        for (int i = 0; i < 400 && Volatile.Read(ref rounds) < 20; i++) await Task.Delay(5);
        Assert.That(rounds, Is.EqualTo(20));
        Assert.That(most, Is.EqualTo(1));
    }
}
