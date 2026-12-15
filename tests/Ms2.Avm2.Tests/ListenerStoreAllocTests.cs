using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// What a new display object pays for its listeners and method closures (a tooltip builds some hundred objects per hover,
/// GitHub issue #12): the listeners are one array in the order they run, the first method closure is stored by itself.
/// The run order and closure identity rules are the ones <see cref="ListenerOrderTests"/> checks.
/// </summary>
public class ListenerStoreAllocTests
{
    static Runtime Started()
    {
        var rt = new Runtime();
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject(), ["root"] = new JsonObject { ["frames"] = 1 },
        };
        var p = new Player(rt, layout);
        Runtime.Current = rt;
        Assert.That(p.Start(), Is.True);
        return rt;
    }

    const int N = 1000;

    static AsEventDispatcher[] Dispatchers(Runtime rt)
    {
        var cls = rt.GetClass("flash.events.EventDispatcher");
        var all = new AsEventDispatcher[N];
        for (int i = 0; i < N; i++) all[i] = (AsEventDispatcher)cls.Construct();
        return all;
    }

    /// <summary>Two listeners of one type take one array of two entries (a map per phase, a list per type and its array
    /// before: several hundred bytes per object).</summary>
    [Test]
    public void TwoListenersOfOneTypeTakeOneSmallArray()
    {
        var rt = Started();
        AsFunction f = new AsPlainFunction(rt, new NativeMethod("f", (_, _) => Rt.Undef));
        AsFunction g = new AsPlainFunction(rt, new NativeMethod("g", (_, _) => Rt.Undef));
        foreach (var d in Dispatchers(rt)) { d.addEventListener("ping", f); d.addEventListener("ping", g); }
        var all = Dispatchers(rt);
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        foreach (var d in all) { d.addEventListener("ping", f); d.addEventListener("ping", g); }
        double per = (GC.GetAllocatedBytesForCurrentThread() - b0) / (double)N;
        TestContext.WriteLine($"two listeners: {per:F1} B per object");
        Assert.That(per, Is.LessThanOrEqualTo(80), "one array of two listeners");
        Assert.That(all[0].hasEventListener("ping"), Is.True);
        Assert.That(all[0].hasEventListener("pong"), Is.False);
    }

    /// <summary>A listener removed while the event runs still hears that event (the listeners are copied first); one
    /// removed before does not, and a capture listener is apart from the bubble one of the same function.</summary>
    [Test]
    public void RemovalKeepsTheRunningListenersAndThePhases()
    {
        var rt = Started();
        var s = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        var ran = new List<string>();
        AsFunction b = null;
        AsFunction a = new AsPlainFunction(rt, new NativeMethod("a", (_, _) => { ran.Add("a"); s.removeEventListener("ping", b); return Rt.Undef; }));
        b = new AsPlainFunction(rt, new NativeMethod("b", (_, _) => { ran.Add("b"); return Rt.Undef; }));
        AsFunction c = new AsPlainFunction(rt, new NativeMethod("c", (_, _) => { ran.Add("c"); return Rt.Undef; }));
        s.addEventListener("ping", a);
        s.addEventListener("ping", b);
        s.addEventListener("ping", c);
        s.addEventListener("ping", c, true);
        s.removeEventListener("ping", c);
        Assert.That(s.hasEventListener("ping"), Is.True);
        s.dispatchEvent((AsEvent)rt.GetClass("flash.events.Event").Construct("ping"));
        Assert.That(ran, Is.EqualTo(new[] { "a", "b" }), "b removed while running still hears it; c's bubble listener is gone, its capture one is not at the target");
        ran.Clear();
        s.dispatchEvent((AsEvent)rt.GetClass("flash.events.Event").Construct("ping"));
        Assert.That(ran, Is.EqualTo(new[] { "a" }));
        s.addEventListener("ping", b);
        s.addEventListener("ping", c, false, 1);
        ran.Clear();
        s.dispatchEvent((AsEvent)rt.GetClass("flash.events.Event").Construct("ping"));
        Assert.That(ran, Is.EqualTo(new[] { "c", "a", "b" }));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>An object's first method closure is the only allocation (an array of closures came with it before); the same
    /// method gives the same closure before and after a second method's, so removeEventListener finds it.</summary>
    [Test]
    public void FirstMethodClosureIsStoredByItself()
    {
        var rt = Started();
        var m1 = new NativeMethod("m1", (_, _) => Rt.Undef);
        var m2 = new NativeMethod("m2", (_, _) => Rt.Undef);
        var objs = Dispatchers(rt);
        foreach (var o in Dispatchers(rt)) o.Closure(m1);
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        foreach (var o in objs) o.Closure(m1);
        double per = (GC.GetAllocatedBytesForCurrentThread() - b0) / (double)N;
        b0 = GC.GetAllocatedBytesForCurrentThread();
        var alone = new AsMethodClosure(rt, objs[0], m2);
        long one = GC.GetAllocatedBytesForCurrentThread() - b0;
        TestContext.WriteLine($"first closure: {per:F1} B per object, a closure {one} B");
        Assert.That(per, Is.EqualTo(one), "the closure alone");
        Assert.That(alone, Is.Not.Null);

        var o0 = objs[1];
        var c1 = o0.Closure(m1);
        var c2 = o0.Closure(m2);
        Assert.That(c2, Is.Not.SameAs(c1));
        Assert.That(o0.Closure(m1), Is.SameAs(c1));
        Assert.That(o0.Closure(m2), Is.SameAs(c2));
        o0.addEventListener("ping", c1);
        o0.removeEventListener("ping", o0.Closure(m1));
        Assert.That(o0.hasEventListener("ping"), Is.False, "the same closure removes the listener");
    }
}
