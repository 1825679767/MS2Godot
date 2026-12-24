using System.Diagnostics;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Work done ahead on the thread pool (<see cref="AheadTask"/>): made once, and never waited for behind other queued work.</summary>
[NonParallelizable]
public class AheadTaskTests
{
    /// <summary>Every worker is busy and more work is queued before ours, as on a machine with few cores while a field loads.</summary>
    [Test]
    public void AWaiterDoesTheWorkNoWorkerHasBegun()
    {
        using var open = new ManualResetEventSlim();
        ThreadPool.GetMinThreads(out int workers, out _);
        int queued = Math.Max(workers, Environment.ProcessorCount) + 200, left = queued;
        using var drained = new ManualResetEventSlim();
        for (int i = 0; i < queued; i++)
            ThreadPool.UnsafeQueueUserWorkItem(_ => { open.Wait(); if (Interlocked.Decrement(ref left) == 0) drained.Set(); }, null);
        try
        {
            int made = 0, by = 0, got = 0, waiter = 0;
            var t = new Thread(() =>
            {
                waiter = Environment.CurrentManagedThreadId;
                got = AheadTask.Take(AheadTask.Run(() => { by = Environment.CurrentManagedThreadId; return Interlocked.Increment(ref made); }));
            }) { IsBackground = true };
            var clock = Stopwatch.StartNew();
            t.Start();
            Assert.That(t.Join(TimeSpan.FromSeconds(5)), "the waiter is stuck behind the work queued before");
            TestContext.Out.WriteLine($"{queued} items queued before, {clock.Elapsed.TotalMilliseconds:0.0} ms");
            Assert.That((got, by), Is.EqualTo((1, waiter)));
            open.Set();
            Assert.That(drained.Wait(TimeSpan.FromSeconds(30)));
            Thread.Sleep(50);       // the queued copy finds the work done
            Assert.That(made, Is.EqualTo(1));
        }
        finally { open.Set(); drained.Wait(TimeSpan.FromSeconds(30)); }
    }

    [Test]
    public void AWorkerDoesItWhenNobodyWaits()
    {
        int by = 0;
        var t = AheadTask.Run(() => by = Environment.CurrentManagedThreadId);
        Assert.That(SpinWait.SpinUntil(() => t.IsCompleted, 10_000));
        Assert.That(by, Is.Not.EqualTo(Environment.CurrentManagedThreadId));
        Assert.That(AheadTask.Take(t), Is.EqualTo(by));
    }

    /// <summary>Worker and waiter come at the same moment: one of them makes it, both see it.</summary>
    [Test]
    public void ItIsMadeOnceWhoeverComesFirst()
    {
        int made = 0;
        for (int i = 0; i < 20_000; i++)
        {
            var t = AheadTask.Run(() => Interlocked.Increment(ref made));
            if ((i & 1) == 0) Thread.SpinWait(i % 400);
            Assert.That(AheadTask.Take(t), Is.EqualTo(i + 1));
        }
        Assert.That(made, Is.EqualTo(20_000));
    }

    /// <summary>The work's own exception reaches the one who takes it, each time, an InvalidOperationException too.</summary>
    [Test]
    public void WhatTheWorkThrowsIsThrownToWhoTakesIt()
    {
        var bad = AheadTask.Run<int>(() => throw new InvalidDataException("damaged"));
        Assert.Throws<InvalidDataException>(() => AheadTask.Take(bad));
        Assert.Throws<InvalidDataException>(() => AheadTask.Take(bad));
        Assert.Throws<InvalidOperationException>(() => AheadTask.Take(AheadTask.Run<int>(() => throw new InvalidOperationException("own"))));
    }
}
