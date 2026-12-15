using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>A native class whose members take and return the value types the flash classes use most.</summary>
[AsClass("test.NativeAllocProbe", "flash.events.EventDispatcher")]
public class NativeAllocProbe : AsEventDispatcher
{
    public int Heard;
    [As] public double width { get; set; } = 4;
    [As] public int count { get; set; }
    [As] public string label { get; set; } = "x";
    [As] public double scaled(double a, int b) => a * b;
    [As] public int plus(int a, int b = 3, bool twice = false) => twice ? 2 * (a + b) : a + b;
    [As] public void heard(object e) => Heard++;
    [As] public NativeAllocProbe other { get; set; }
}

/// <summary>
/// A native getter, setter, method call and listener call with arguments the member's own types take: the call passes the
/// values without an argument array or a box for each coerced value (Native.Caller's typed path). Each count is per call.
/// </summary>
public class NativeCallAllocTests
{
    static (Runtime rt, NativeAllocProbe p) Probe()
    {
        var rt = new Runtime();
        var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        _ = new Player(rt, layout);
        Runtime.Current = rt;
        var cls = rt.Bind(typeof(NativeAllocProbe));
        return (rt, (NativeAllocProbe)rt.Construct(cls, Array.Empty<object>()));
    }

    const int N = 10_000;

    [Test]
    public void GetterAllocatesNothing()
    {
        var (rt, p) = Probe();
        var w = Name.Public("width"); var c = Name.Public("count"); var l = Name.Public("label");
        Assert.That(rt.GetProperty(p, w), Is.EqualTo(4));
        long bytes = Alloc.Least(() => { for (int i = 0; i < N; i++) { rt.GetProperty(p, w); rt.GetProperty(p, c); rt.GetProperty(p, l); } });
        TestContext.WriteLine($"getters: {bytes / (3.0 * N):F1} B per get");
        Assert.That(bytes, Is.EqualTo(0));
    }

    /// <summary>
    /// A getter's whole number answer up to 4095 is a shared box: a HUD element's place on a 1920 stage (an x of 1500 read
    /// every frame) boxed a new int per read when the shared ones ended at 1151.
    /// </summary>
    [Test]
    public void AStagePlaceGetterAllocatesNothing()
    {
        var (rt, p) = Probe();
        var w = Name.Public("width");
        p.width = 1500;
        Assert.That(rt.GetProperty(p, w), Is.EqualTo(1500));
        Assert.That(Rt.Num(1500), Is.SameAs(Rt.Num(1500.0)));
        Assert.That(Rt.Num(-1000), Is.SameAs(Rt.Box(-1000)));
        Assert.That(Rt.Num(4095), Is.SameAs(Rt.Box(4095)));
        long bytes = Alloc.Least(() => { for (int i = 0; i < N; i++) rt.GetProperty(p, w); });
        TestContext.WriteLine($"stage place getter: {bytes / (double)N:F1} B per get");
        Assert.That(bytes, Is.EqualTo(0));
    }

    [Test]
    public void SetterAllocatesNothing()
    {
        var (rt, p) = Probe();
        var w = Name.Public("width"); var c = Name.Public("count"); var l = Name.Public("label");
        object two = Rt.Box(2), half = 0.5, s = "y";
        rt.SetProperty(p, w, half);
        Assert.That(p.width, Is.EqualTo(0.5));
        rt.SetProperty(p, c, half);
        Assert.That(p.count, Is.EqualTo(0), "0.5 into an int property is coerced first");
        long bytes = Alloc.Least(() => { for (int i = 0; i < N; i++) { rt.SetProperty(p, w, two); rt.SetProperty(p, c, two); rt.SetProperty(p, l, s); } });
        TestContext.WriteLine($"setters: {bytes / (3.0 * N):F1} B per set");
        Assert.That((p.width, p.count, p.label), Is.EqualTo((2.0, 2, "y")));
        Assert.That(bytes, Is.EqualTo(0));
    }

    [Test]
    public void MethodCallAllocatesOnlyItsResult()
    {
        var (rt, p) = Probe();
        var m = Name.Public("scaled");
        var args = new object[] { 1.5, Rt.Box(2) };
        Assert.That(rt.CallProperty(p, m, args), Is.EqualTo(3));
        long bytes = Alloc.Least(() => { for (int i = 0; i < N; i++) rt.CallProperty(p, m, args); });
        TestContext.WriteLine($"method: {bytes / (double)N:F1} B per call");
        Assert.That(bytes, Is.EqualTo(0), "3 is a small int: its box is shared");
    }

    [Test]
    public void CallThatLeavesOutDefaultedArgumentsAllocatesNothing()
    {
        var (rt, p) = Probe();
        var m = Name.Public("plus");
        var one = new object[] { Rt.Box(1) };
        Assert.That(rt.CallProperty(p, m, one), Is.EqualTo(4), "b takes its default 3");
        Assert.That(rt.CallProperty(p, m, new object[] { Rt.Box(1), Rt.Box(2), true }), Is.EqualTo(6));
        long bytes = Alloc.Least(() => { for (int i = 0; i < N; i++) rt.CallProperty(p, m, one); });
        TestContext.WriteLine($"defaulted: {bytes / (double)N:F1} B per call");
        Assert.That(bytes, Is.EqualTo(0), "the left-out arguments come from the defaults read once, not a new argument array");
    }

    /// <summary>
    /// A call of three arguments passes them in an array reused per call depth (a member's caller coerces them into the
    /// member's parameters and keeps none): it made a new array of three per call (32 B; tooltip hovers, GitHub issue #12).
    /// </summary>
    [Test]
    public void ThreeArgumentMethodCallAllocatesNothing()
    {
        var (rt, p) = Probe();
        var m = Name.Public("plus");
        object one = Rt.Box(1), two = Rt.Box(2), yes = Rt.Box(true);
        Assert.That(rt.CallProperty3(p, m, one, two, yes), Is.EqualTo(6));
        long bytes = Alloc.Least(() => { for (int i = 0; i < N; i++) rt.CallProperty3(p, m, one, two, yes); });
        TestContext.WriteLine($"three arguments: {bytes / (double)N:F1} B per call");
        Assert.That(bytes, Is.EqualTo(0));
    }

    /// <summary>An object whose number value runs a call (as a class's valueOf does).</summary>
    sealed class CallingValue : AsObject
    {
        public CallingValue(AsClass c) : base(c) { }
        public Func<object> OnValue;
        public override object ToPrimitive(bool numberHint) => OnValue();
    }

    /// <summary>A three-argument call made while another one coerces its arguments (a valueOf that calls the same member)
    /// takes the next depth's array: the outer call still has its own second and third arguments.</summary>
    [Test]
    public void AThreeArgumentCallInsideAnotherKeepsItsArguments()
    {
        var (rt, p) = Probe();
        var m = Name.Public("plus");
        int inner = 0;
        var a = new CallingValue(rt.ObjectClass);
        a.OnValue = () => { inner = (int)rt.CallProperty3(p, m, Rt.Box(100), Rt.Box(200), Rt.Box(false)); return Rt.Box(1); };
        Assert.That(rt.CallProperty3(p, m, a, Rt.Box(2), Rt.Box(true)), Is.EqualTo(6), "2 * (1 + 2)");
        Assert.That(inner, Is.EqualTo(300));
        Assert.That(rt.CallProperty3(p, m, Rt.Box(1), Rt.Box(2), Rt.Box(true)), Is.EqualTo(6), "the arrays are clear after the calls");
    }

    [Test]
    public void NativeListenerCallAllocatesNothing()
    {
        var (rt, p) = Probe();
        var listener = p.Closure(((NativeMethod)p.Class.InstanceTraits.FindPublic("heard").Method));
        p.addEventListener("ping", listener);
        var e = (AsEvent)rt.GetClass("flash.events.Event").Construct("ping");
        p.Dispatch(e);
        Assert.That(p.Heard, Is.EqualTo(1));
        const int n = 1000;
        long bytes = Alloc.Least(() => { for (int i = 0; i < n; i++) p.Dispatch(e); });
        TestContext.WriteLine($"dispatch: {bytes / (double)n:F1} B per dispatch to one native listener");
        Assert.That(bytes, Is.EqualTo(0));
    }

    /// <summary>The typed path coerces as the array path did: a value of the wrong class is the same TypeError, null and
    /// undefined go in as null, and a native call observer still sees the setter's one argument.</summary>
    [Test]
    public void TypedPathKeepsCoercionAndObserver()
    {
        var (rt, p) = Probe();
        var o = Name.Public("other");
        var e = Assert.Catch(() => rt.SetProperty(p, o, "str"));
        Assert.That(e.ToString(), Does.Contain("Error #1034: Type Coercion failed: cannot convert").And.Contain("to NativeAllocProbe (value)"));
        rt.SetProperty(p, o, p);
        Assert.That(p.other, Is.SameAs(p));
        rt.SetProperty(p, o, Rt.Undef);
        Assert.That(p.other, Is.Null);
        var seen = new List<string>();
        NativeMethod.Observer = (m, self, a) => seen.Add($"{m.Name} {a.Length} {a[0]}");
        try { rt.SetProperty(p, Name.Public("width"), Rt.Box(7)); }
        finally { NativeMethod.Observer = null; }
        Assert.That(seen, Is.EqualTo(new[] { "test.NativeAllocProbe/set width 1 7" }));
        Assert.That(p.width, Is.EqualTo(7.0));
    }
}
