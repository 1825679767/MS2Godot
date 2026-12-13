using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The low priority scheduler the night sky's bake runs on (<see cref="LowPriorityThreads"/>).</summary>
public class LowPriorityThreadsTests
{
    /// <summary>A Parallel.For started from one of its tasks runs every part on its threads, no more of them at once than
    /// its level, and each at the low priority (Linux: the thread's nice value); the threads end once idle.</summary>
    [Test]
    public void ParallelWorkRunsOnItsLowThreadsAndTheyEnd()
    {
        var low = new LowPriorityThreads(3, "low test", idleMs: 100);
        var names = new System.Collections.Concurrent.ConcurrentBag<string>();
        var nices = new System.Collections.Concurrent.ConcurrentBag<int>();
        int running = 0, most = 0;
        Task.Factory.StartNew(() =>
        {
            var opt = new ParallelOptions { MaxDegreeOfParallelism = 8, TaskScheduler = low };
            Parallel.For(0, 64, opt, _ =>
            {
                int now = Interlocked.Increment(ref running);
                int seen;
                while ((seen = Volatile.Read(ref most)) < now && Interlocked.CompareExchange(ref most, now, seen) != seen) { }
                names.Add(Thread.CurrentThread.Name);
                if (OperatingSystem.IsLinux()) nices.Add(OwnNice());
                Thread.Sleep(2);
                Interlocked.Decrement(ref running);
            });
        }, CancellationToken.None, TaskCreationOptions.DenyChildAttach, low).Wait();

        Assert.That(names, Has.Count.EqualTo(64));
        Assert.That(names, Has.All.EqualTo("low test"), "every part on the scheduler's threads");
        Assert.That(most, Is.InRange(1, 3), "no more at once than its level");
        if (OperatingSystem.IsLinux()) Assert.That(nices, Has.All.EqualTo(LowPriorityThreads.Nice));

        var until = DateTime.UtcNow.AddSeconds(5);
        while (low.Threads > 0 && DateTime.UtcNow < until) Thread.Sleep(20);
        Assert.That(low.Threads, Is.Zero, "the threads end once idle");

        // and start again for later work
        Assert.That(Task.Factory.StartNew(() => Thread.CurrentThread.Name, CancellationToken.None, TaskCreationOptions.None, low).Result,
            Is.EqualTo("low test"));
    }

    /// <summary>The sky's bake goes through the scheduler it is given: the same probes as on the thread pool.</summary>
    [Test]
    public void TheBakeOnTheLowThreadsMatchesThePool()
    {
        // a floor and a roof over part of it
        float[] tris =
        {
            -400, 0, -400, 400, 0, -400, 400, 0, 400,
            -400, 0, -400, 400, 0, 400, -400, 0, 400,
            -100, 300, -100, 100, 300, -100, 100, 300, 100,
            -100, 300, -100, 100, 300, 100, -100, 300, 100,
        };
        var pool = SkyVisibility.Bake(tris, threads: 2);
        var low = new LowPriorityThreads(2, "low bake test", idleMs: 100);
        var onLow = Task.Factory.StartNew(() => SkyVisibility.Bake(tris, threads: 2, scheduler: low),
            CancellationToken.None, TaskCreationOptions.DenyChildAttach, low).Result;
        Assert.That(onLow.Probes, Is.EqualTo(pool.Probes));
    }

    // /proc/thread-self/stat: the nice value is the 19th field, counted after the command's closing parenthesis
    static int OwnNice()
    {
        string stat = File.ReadAllText("/proc/thread-self/stat");
        var rest = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
        return int.Parse(rest[16]);
    }
}
