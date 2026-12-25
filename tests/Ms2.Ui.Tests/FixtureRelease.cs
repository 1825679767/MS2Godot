using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using NUnit.Framework.Interfaces;

[assembly: Ms2Godot.Tests.FixtureRelease]

namespace Ms2Godot.Tests;

/// <summary>When the last test of a fixture has finished in every build of its class (a [TestFixtureSource] or
/// <see cref="DataFixtureAttribute"/> class is built several times, and the builds run side by side and share the statics), drops what that fixture's static fields hold (pack sets,
/// movie sources, tables, generated code), so the data of finished fixtures does not stay reachable until the process ends.
/// Fixtures run side by side, so the release happens per fixture, when its own tests are all done, never when "the next
/// fixture" starts. (NUnit runs an assembly-level suite action only for the assembly, so the end of a fixture is detected
/// by counting its tests.) A fixture with a <c>[OneTimeTearDown]</c> is released after it, and what is still held when the
/// run ends (a <c>--filter</c> run never counts a fixture down) is released then.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class FixtureReleaseAttribute : Attribute, ITestAction
{
    public ActionTargets Targets => ActionTargets.Test | ActionTargets.Suite;
    // keyed by the class and the suite holding its builds: the builds of one class share its statics, so none is released
    // while another build of the class still runs
    static readonly System.Collections.Generic.Dictionary<string, int> left = new();
    static readonly System.Collections.Generic.Dictionary<string, Type> pending = new();
    static readonly object gate = new();

    public void BeforeTest(ITest test) => RunHeap.Watch();

    public void AfterTest(ITest test)
    {
        if (test.IsSuite)
        {
            if (test.Parent != null) return;       // only the assembly's own end
            Type[] rest;
            lock (gate) { rest = pending.Values.Distinct().ToArray(); pending.Clear(); }
            foreach (var r in rest) Release(r);
            RunHeap.Report();
            return;
        }
        var t = test.TypeInfo?.Type;
        if (t == null) return;
        var fixture = Fixture(test);
        var key = (fixture.Parent?.Id ?? "") + "|" + t.FullName;
        bool last;
        lock (gate)
        {
            if (!left.TryGetValue(key, out var n)) { n = Builds(fixture, t).Sum(Runnable); pending[key] = t; }
            left[key] = --n;
            last = n == 0;
            if (last && !HasTearDown(t)) pending.Remove(key);
        }
        if (last && !HasTearDown(t)) Release(t);
        if (last) RunHeap.Ended(t.Name);
    }

    static bool HasTearDown(Type t) =>
        t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Any(m => m.GetCustomAttribute<OneTimeTearDownAttribute>(true) != null);

    static ITest Fixture(ITest test)
    {
        for (var s = test.Parent; s != null; s = s.Parent)
            if (s.TestType != null && s.TestType.EndsWith("Fixture", StringComparison.Ordinal) && s.TypeInfo?.Type == test.TypeInfo?.Type) return s;
        return test;
    }

    /// <summary>The fixture and its sibling builds of the same class.</summary>
    static System.Collections.Generic.IEnumerable<ITest> Builds(ITest fixture, Type t) =>
        fixture.Parent == null || !fixture.IsSuite ? [fixture]
            : fixture.Parent.Tests.Where(s => s.IsSuite && s.TypeInfo?.Type == t && s.TestType != null && s.TestType.EndsWith("Fixture", StringComparison.Ordinal));

    static int Runnable(ITest t)
    {
        if (!t.IsSuite) return t.RunState == RunState.Runnable ? 1 : 0;
        int n = 0;
        foreach (var c in t.Tests) n += Runnable(c);
        return n;
    }

    /// <summary>A full collection stops every fixture running beside this one, so the release makes one only when the heap is
    /// large with live data: what the last full collection left alive reaches this, and not within <see cref="CollectEvery"/> of the
    /// last forced one. Below it the collector's own budget, bounded by the project's heap limit, does the work. (It used to
    /// ask GC.GetTotalMemory, which counts the garbage too: past 3 GB it forced two collections after every class, 1478 in one group.)</summary>
    const long CollectAboveLive = 2L << 30;
    const long CollectEvery = 20_000;   // ms
    static long lastForced = -CollectEvery;

    /// <summary>Whether a release should force a full collection now; <paramref name="live"/> is what the last full collection left alive.</summary>
    internal static bool ShouldCollect(long live, long nowMs, long lastForcedMs) => live >= CollectAboveLive && nowMs - lastForcedMs >= CollectEvery;

    /// <summary>Only nulls the fields; it never disposes. A handle nobody else holds is freed by its finalizer after the
    /// collection below, and one the product code hands out again (the session's shared pack set) stays alive through its owner.</summary>
    internal static void Release(Type t)
    {
        const BindingFlags F = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var f in t.GetFields(F))
        {
            if (f.IsLiteral || f.FieldType.IsValueType) continue;
            var v = f.GetValue(null);
            // a readonly per-data-set field keeps its holder; what it holds for every set goes
            if (v is IPerDataSet slots) { for (int i = 0; i <= DataSets.All.Length; i++) slots.Drop(i); continue; }
            if (f.IsInitOnly) continue;
            if (v == null) continue;
            f.SetValue(null, null);
        }
        long now = Environment.TickCount64;
        lock (gate)
        {
            if (!ShouldCollect(RunHeap.LastLive, now, lastForced)) return;
            lastForced = now;
        }
        RunHeap.Forced();
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    }
}
