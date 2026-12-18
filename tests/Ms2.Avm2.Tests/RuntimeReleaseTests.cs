using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Ms2.Avm2;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// A Guard on a thread with no current runtime leaves <see cref="Runtime.Current"/> set to the runtime it ran on (the static
/// natives read it), so the first runtime a thread ran stayed reachable from the thread static for good, after its movie
/// was unloaded too. <see cref="Runtime.Release"/> takes it off when its host lets the movie go, and leaves another
/// runtime that is current alone.
/// </summary>
public class RuntimeReleaseTests
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference GuardOnce()
    {
        var rt = new Runtime();
        rt.Guard("t", () => { });
        return new WeakReference(rt);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool IsCurrent(WeakReference w) => w.Target is Runtime rt && ReferenceEquals(Runtime.Current, rt);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Release(WeakReference w) => Runtime.Release(w.Target as Runtime);

    static void Collect()
    {
        for (int i = 0; i < 3; i++) { GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); }
    }

    [Test]
    public void AReleasedRuntimeIsNoLongerHeldByTheThreadsCurrent()
    {
        bool pinned = false, aliveAfterRelease = true;
        Exception error = null;
        var t = new Thread(() =>
        {
            try
            {
                Runtime.Current = null;
                var w = GuardOnce();
                Collect();
                pinned = w.IsAlive && IsCurrent(w);
                Release(w);
                Collect();
                aliveAfterRelease = w.IsAlive;
            }
            catch (Exception e) { error = e; }
        });
        t.Start();
        t.Join();
        Assert.That(error, Is.Null);
        Assert.That(pinned, Is.True, "a Guard on a thread with no current runtime leaves its runtime current");
        Assert.That(aliveAfterRelease, Is.False, "released: nothing holds it");
    }

    [Test]
    public void ReleasingAnotherRuntimeLeavesTheCurrentOne()
    {
        var a = new Runtime();
        var b = new Runtime();
        var prev = Runtime.Current;
        try
        {
            Runtime.Current = a;
            Runtime.Release(b);
            Assert.That(Runtime.Current, Is.SameAs(a));
            Runtime.Release(null);
            Assert.That(Runtime.Current, Is.SameAs(a));
            Runtime.Release(a);
            Assert.That(Runtime.Current, Is.Null);
        }
        finally { Runtime.Current = prev; }
    }
}
