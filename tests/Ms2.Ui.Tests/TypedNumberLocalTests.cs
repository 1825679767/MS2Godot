using Ms2.Avm2;
using Ms2.Swf.Abc;
using Ms2.UiGen;
using Ms2Godot.Tests;
using NUnit.Framework;
using System.Text.RegularExpressions;

namespace Ms2.Ui.Tests;

/// <summary>An object whose valueOf and getter <c>v</c> note each call (v gives the object itself).</summary>
[AsClass("test.NumberOrderProbe")]
public class NumberOrderProbe : AsObject
{
    public string Tag; public double Value; public List<string> Seen;
    [As] public double valueOf() { Seen.Add(Tag + ".valueOf"); return Value; }
    [As] public object v { get { Seen.Add(Tag + ".v"); return this; } }
}

/// <summary>
/// Translated code at the shipped generator version keeps Number registers and stack values in C# doubles (version 6
/// on). Each method here gives the interpreter's answer for every pair of awkward inputs (-0, NaN, the int and uint
/// edges, strings, null, undefined, booleans, objects whose valueOf and getter note their calls): the same value of the
/// same type, bit for bit, and the same calls in the same order. A fractional sum in a loop allocates no box per step,
/// and a fractional register read by generic instructions allocates no more than when registers were objects.
/// </summary>
[NonParallelizable]
public class TypedNumberLocalTests
{
    static MethodInfo M(int i, byte[] code, params ExceptionInfo[] ex)
    {
        var m = new MethodInfo
        {
            Index = i, ParamCount = 2, ParamTypes = new int[2],
            Body = new MethodBody { Method = i, MaxStack = 4, LocalCount = 5, MaxScopeDepth = 1, Code = code },
        };
        m.Body.Exceptions.AddRange(ex);
        return m;
    }

    // multiname 1 is the public name w, 2 the public name v
    static AbcFile Abc(string hash, MethodInfo[] methods) => new()
    {
        Ints = new int[1], Uints = new uint[1], Doubles = new[] { double.NaN, 0.5 }, Strings = new[] { "" },
        Namespaces = new[] { new Namespace { Name = "*" }, new Namespace { Kind = 0x16, Name = "" } },
        NsSets = new[] { System.Array.Empty<int>() },
        Multinames = new[] { new Multiname { Kind = 0, Name = "*" }, new Multiname { Kind = 0x07, Name = "w", NsIndex = 1 },
                             new Multiname { Kind = 0x07, Name = "v", NsIndex = 1 } },
        Methods = methods,
        Instances = System.Array.Empty<InstanceInfo>(), Classes = System.Array.Empty<ClassInfo>(), Scripts = System.Array.Empty<ScriptInfo>(),
        Hash = hash,
    };

    // r3 = Number(a), r4 = Number(b), then the operation on r3 and r4
    static readonly byte[] TwoTyped = { 0xD1, 0x75, 0xD7, 0xD2, 0x75, 0x63, 0x04, 0xD3, 0x62, 0x04 };
    static byte[] Cat(params object[] parts) => parts.SelectMany(p => p as byte[] ?? new[] { System.Convert.ToByte(p) }).ToArray();

    static readonly (string Name, byte[] Code)[] Bodies = BuildBodies();
    static (string, byte[])[] BuildBodies()
    {
        var l = new List<(string, byte[])>
        {
            ("a*b-a", Cat(TwoTyped, 0xA2, 0xD3, 0xA1, 0x48)),
            ("a/b", Cat(TwoTyped, 0xA3, 0x48)),
            ("a%b", Cat(TwoTyped, 0xA4, 0x48)),
            ("a+b typed", Cat(TwoTyped, 0xA0, 0x48)),
            ("(a|0)+(a>>>0)", new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0x24, 0x00, 0xA9, 0xD3, 0x24, 0x00, 0xA7, 0xA0, 0x48 }),
            ("a&b, a^b, a<<b, a>>b", Cat(TwoTyped, 0xA8, 0xD3, 0x62, 0x04, 0xAA, 0xA0, 0xD3, 0x62, 0x04, 0xA5, 0xA0, 0xD3, 0x62, 0x04, 0xA6, 0xA0, 0x48)),
            ("Number(a)+b", new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0xD2, 0xA0, 0x48 }),
            ("b+Number(a)", new byte[] { 0xD1, 0x75, 0xD7, 0xD2, 0xD3, 0xA0, 0x48 }),
            ("Number(a)-b", new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0xD2, 0xA1, 0x48 }),
            ("-a", new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0x90, 0x48 }),
            ("negate_i a", new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0xC4, 0x48 }),
            ("a+1", new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0x91, 0x48 }),
            ("a-1", new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0x93, 0x48 }),
            ("increment_i a", new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0xC0, 0x48 }),
            ("decrement_i a", new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0xC1, 0x48 }),
            ("inclocal", new byte[] { 0xD1, 0x75, 0xD7, 0x92, 0x03, 0xD3, 0x48 }),
            ("declocal", new byte[] { 0xD1, 0x75, 0xD7, 0x94, 0x03, 0xD3, 0x48 }),
            ("inclocal_i", new byte[] { 0xD1, 0x75, 0xD7, 0xC2, 0x03, 0xD3, 0x48 }),
            ("declocal_i", new byte[] { 0xD1, 0x75, 0xD7, 0xC3, 0x03, 0xD3, 0x48 }),
            ("int(a)", new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0x73, 0x48 }),
            ("uint(a)", new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0x74, 0x48 }),
            ("!a", new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0x96, 0x48 }),
            ("a stored over a param", new byte[] { 0x24, 0x03, 0x75, 0xD5, 0xD1, 0xD2, 0xA0, 0x48 }),
            // r3 = Number(a); if (b) r3 += 1; return r3 (a typed register over a merge)
            ("if (b) a+1", new byte[] { 0xD1, 0x75, 0xD7, 0xD2, 0x12, 0x05, 0x00, 0x00, 0xD3, 0x24, 0x01, 0xA0, 0xD7, 0xD3, 0x48 }),
            // Number(a), and *2 unless b: an unboxed stack value over a merge
            ("b ? a : a*2", new byte[] { 0xD1, 0x75, 0xD2, 0x11, 0x03, 0x00, 0x00, 0x24, 0x02, 0xA2, 0x48 }),
            // r3 = 0; for (r4 = 0; r4 < 10; r4++) r3 += a * 0.5; return r3
            ("loop", new byte[] { 0x24, 0x00, 0x75, 0xD7, 0x24, 0x00, 0x75, 0x63, 0x04, 0x09, 0x62, 0x04, 0x24, 0x0A, 0x0C, 0x0D, 0x00, 0x00,
                                  0xD3, 0xD1, 0x2F, 0x01, 0xA2, 0xA0, 0xD7, 0x92, 0x04, 0x10, 0xEA, 0xFF, 0xFF, 0xD3, 0x48 }),
        };
        // the compare values: <, <=, >, >=, ==, ===, on two typed registers and on a typed register against the raw b
        foreach (var (op, n) in new (byte, string)[] { (0xAD, "<"), (0xAE, "<="), (0xAF, ">"), (0xB0, ">="), (0xAB, "=="), (0xAC, "===") })
        {
            l.Add(("a" + n + "b typed", Cat(TwoTyped, op, 0x48)));
            l.Add(("Number(a)" + n + "b", new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0xD2, op, 0x48 }));
        }
        // the compare branches: taken gives 2, not taken 1
        foreach (var (op, n) in new (byte, string)[] { (0x15, "iflt"), (0x0C, "ifnlt"), (0x16, "ifle"), (0x0D, "ifnle"), (0x17, "ifgt"), (0x0E, "ifngt"),
                                                       (0x18, "ifge"), (0x0F, "ifnge"), (0x13, "ifeq"), (0x14, "ifne"), (0x19, "ifstricteq"), (0x1A, "ifstrictne") })
        {
            l.Add((n + " typed", Cat(TwoTyped, op, 0x03, 0x00, 0x00, 0x24, 0x01, 0x48, 0x24, 0x02, 0x48)));
            l.Add((n + " Number(a), b", new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0xD2, op, 0x03, 0x00, 0x00, 0x24, 0x01, 0x48, 0x24, 0x02, 0x48 }));
        }
        // truthiness branches on a typed register
        l.Add(("iftrue a", new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0x11, 0x03, 0x00, 0x00, 0x24, 0x01, 0x48, 0x24, 0x02, 0x48 }));
        l.Add(("iffalse a", new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0x12, 0x03, 0x00, 0x00, 0x24, 0x01, 0x48, 0x24, 0x02, 0x48 }));
        return l.ToArray();
    }

    static readonly object[] Inputs =
    {
        Rt.Box(0), -0.0, Rt.Box(1), Rt.Box(-1), 2.5, -2.5, Rt.Box(int.MaxValue), Rt.Box(int.MinValue), 4294967295.0, 4294967296.5,
        double.NaN, double.PositiveInfinity, double.NegativeInfinity, "3", "x", "", null, Rt.Undef, Rt.Box(true), Rt.Box(false),
    };

    static string Show(object v) => v switch
    {
        null => "null",
        double d => $"double {BitConverter.DoubleToInt64Bits(double.IsNaN(d) ? double.NaN : d):X16} ({d})",
        _ => v.GetType().Name + " " + Rt.ToString(v),
    };

    [Test]
    public void TypedNumberCodeGivesTheInterpretersAnswers() =>
        Agree("typed-number-locals", Bodies.Select(b => (b.Name, M(0, b.Code), true)).ToArray());

    /// <summary>A register read where some path has not stored it, killed, enumerated by hasnext2 or given a
    /// non-number stays an object, and still gives the interpreter's answers.</summary>
    [Test]
    public void RegistersThatCannotBeDoublesStayObjects() =>
        Agree("typed-number-negatives", new (string, MethodInfo, bool)[]
        {
            // r3 = Number(a); kill r3; return b
            ("kill", M(0, new byte[] { 0xD1, 0x75, 0xD7, 0x08, 0x03, 0xD2, 0x48 }), false),
            // r3 = Number(a); r4 = 0; return hasnext2(r3, r4)
            ("hasnext2", M(0, new byte[] { 0xD1, 0x75, 0xD7, 0x24, 0x00, 0x63, 0x04, 0x32, 0x03, 0x04, 0x48 }), false),
            // return [r3 before any store, then r3 = Number(a)]
            ("read before store", M(0, new byte[] { 0xD3, 0xD1, 0x75, 0xD7, 0x48 }), false),
            // if (b) r3 = Number(a); return r3 (one path reads it unstored)
            ("stored on one path", M(0, new byte[] { 0xD2, 0x12, 0x03, 0x00, 0x00, 0xD1, 0x75, 0xD7, 0xD3, 0x48 }), false),
            // r3 = Number(a); r3 = b; return r3
            ("non-number store", M(0, new byte[] { 0xD1, 0x75, 0xD7, 0xD2, 0xD7, 0xD3, 0x48 }), false),
            // try { r3 = Number(a) * 0.5; throw b } catch { return r3 } (a handler starts with nothing stored)
            ("read in a handler", M(0, new byte[] { 0xD1, 0x75, 0x2F, 0x01, 0xA2, 0xD7, 0xD2, 0x03, 0x29, 0xD3, 0x48 },
                new ExceptionInfo { From = 0, To = 8, Target = 8 }), false),
        });

    /// <summary>Conversions and getters run in the interpreter's order, a handler, a switch and dup and swap see the
    /// same values, and a double meets an object at a label on each kind of edge.</summary>
    [Test]
    public void TypedNumberEdgesGiveTheInterpretersAnswers() =>
        Agree("typed-number-edges", new (string, MethodInfo, bool)[]
        {
            // r3 = Number(a.v); r4 = Number(b.v); return r3 - r4
            ("getter, valueOf order", M(0, new byte[] { 0xD1, 0x66, 0x02, 0x75, 0xD7, 0xD2, 0x66, 0x02, 0x75, 0x63, 0x04, 0xD3, 0x62, 0x04, 0xA1, 0x48 }), true),
            // a - Number(b): b converts first, a at the subtract
            ("a - Number(b)", M(0, new byte[] { 0xD1, 0xD2, 0x75, 0xA1, 0x48 }), true),
            // Number(a) * b
            ("Number(a) * b", M(0, new byte[] { 0xD1, 0x75, 0xD2, 0xA2, 0x48 }), true),
            // r3 = Number(a); return b < r3
            ("b < Number(a)", M(0, new byte[] { 0xD1, 0x75, 0xD7, 0xD2, 0xD3, 0xAD, 0x48 }), true),
            // try { r3 = Number(a) * 0.5; if (b) throw b; return r3 } catch { return 7 }
            ("try/catch", M(0, new byte[] { 0xD1, 0x75, 0x2F, 0x01, 0xA2, 0xD7, 0xD2, 0x12, 0x02, 0x00, 0x00, 0xD2, 0x03, 0xD3, 0x48, 0x29, 0x24, 0x07, 0x48 },
                new ExceptionInfo { From = 0, To = 15, Target = 15 }), true),
            // Number(b) under switch (Number(a)) { default: null; case 0: Number(b) + 1; case 1: the top }, the default's
            // null meeting the double at case 1
            ("lookupswitch on a double", M(0, new byte[] { 0xD2, 0x75, 0xD1, 0x75, 0x1B, 0x0B, 0x00, 0x00, 0x01, 0x11, 0x00, 0x00, 0x15, 0x00, 0x00,
                                                            0x29, 0x20, 0x10, 0x04, 0x00, 0x00, 0x24, 0x01, 0xA0, 0x48, 0x48 }), true),
            // r3 = Number(a); return r3 * r3 through dup
            ("dup", M(0, new byte[] { 0xD1, 0x75, 0xD7, 0xD3, 0x2A, 0xA2, 0x48 }), true),
            // r3 = Number(a) * 0.5; return [r3, r3] through dup (two generic reads of one store)
            ("dup into an array", M(0, new byte[] { 0xD1, 0x75, 0x2F, 0x01, 0xA2, 0xD7, 0xD3, 0x2A, 0x56, 0x02, 0x48 }), true),
            // Number(a), Number(b), swap, subtract
            ("swap doubles", M(0, new byte[] { 0xD1, 0x75, 0xD2, 0x75, 0x2B, 0xA1, 0x48 }), true),
            // Number(a), b, swap, subtract
            ("swap a double and an object", M(0, new byte[] { 0xD1, 0x75, 0xD2, 0x2B, 0xA1, 0x48 }), true),
            // r3 = Number(a) * 0.5; return b ? r3 : null (the taken edge boxes)
            ("taken edge meets an object", M(0, new byte[] { 0xD1, 0x75, 0x2F, 0x01, 0xA2, 0xD7, 0xD3, 0xD2, 0x11, 0x02, 0x00, 0x00, 0x29, 0x20, 0x48 }), true),
            // r3 = Number(a) * 0.5; if (!b) { r3 (if (a) return r3 + 1) } else null; return the top (the fall-through boxes)
            ("fall-through edge meets an object", M(0, new byte[] { 0xD1, 0x75, 0x2F, 0x01, 0xA2, 0xD7, 0xD2, 0x12, 0x05, 0x00, 0x00, 0x20, 0x10, 0x06, 0x00, 0x00,
                                                                     0xD3, 0xD1, 0x11, 0x01, 0x00, 0x00, 0x48, 0x24, 0x01, 0xA0, 0x48 }), true),
        });

    /// <summary>Builds the bodies with the shipped generator and checks each gives the interpreter's value, exception
    /// and probe calls for every pair of inputs; <c>Typed</c> says whether its generated C# declares a double.</summary>
    static void Agree(string hash, (string Name, MethodInfo M, bool Typed)[] bodies)
    {
        var methods = bodies.Select((b, i) => { b.M.Index = i; b.M.Body.Method = i; return b.M; }).ToArray();
        var abc = Abc(hash, methods);
        var tr = new Translator(abc, v4: true, v5: true, v6: true);
        foreach (var b in bodies)
        {
            var text = tr.Body(b.M);
            if (b.Typed) Assert.That(text, Does.Contain("double d").Or.Contain("double n"), $"{b.Name} keeps a Number unboxed");
            else Assert.That(Regex.IsMatch(text, @"double [^;]*\bn3 = 0"), Is.False, $"{b.Name}: r3 is not a double\n{text}");
        }
        var build = UiGenerator.LoadInMemory(new[] { abc });
        try
        {
            Assert.That(build.Ok, Is.True, string.Join("; ", build.Errors));
            var rt = new Runtime();
            Runtime.Current = rt;
            var seen = new List<string>();
            var cls = rt.Bind(typeof(NumberOrderProbe));
            NumberOrderProbe Probe(string tag, double v)
            {
                var o = (NumberOrderProbe)rt.Construct(cls, System.Array.Empty<object>());
                o.Tag = tag; o.Value = v; o.Seen = seen;
                return o;
            }
            var inputs = Inputs.Append(Probe("p", 2.5)).Append(Probe("q", -0.25)).ToArray();
            var ctx = new AbcContext(rt, abc, "test");
            var bad = new List<string>();
            int checks = 0;
            for (int i = 0; i < bodies.Length; i++)
            {
                var m = (AbcMethod)ctx.Method(i, null, null);
                Assert.That(m.Compiled, Is.Not.Null, $"{bodies[i].Name} runs translated code");
                foreach (var a in inputs)
                    foreach (var b in inputs)
                    {
                        string want, got;
                        seen.Clear();
                        Interp.UseOracle = true;
                        try { want = Show(m.Invoke(null, new[] { a, b })); }
                        catch (Exception e) { want = "throws " + e.GetType().Name; }
                        finally { Interp.UseOracle = false; }
                        want += " [" + string.Join(" ", seen) + "]";
                        seen.Clear();
                        try { got = Show(m.Invoke(null, new[] { a, b })); }
                        catch (Exception e) { got = "throws " + e.GetType().Name; }
                        got += " [" + string.Join(" ", seen) + "]";
                        checks++;
                        if (want != got) bad.Add($"{bodies[i].Name} ({Show(a)}, {Show(b)}): interpreter {want}, translated {got}");
                    }
            }
            TestContext.WriteLine($"{bodies.Length} methods, {checks} input pairs");
            Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(30)));
        }
        finally { Interp.UseOracle = false; GeneratedCode.Remove(abc.Hash); }
    }

    [Test]
    public void AFractionalSumInALoopAllocatesNoBoxPerStep()
    {
        int loop = Array.FindIndex(Bodies, b => b.Name == "loop");
        var abc = Abc("typed-number-loop-alloc", new[] { M(0, Bodies[loop].Code) });
        var build = UiGenerator.LoadInMemory(new[] { abc });
        try
        {
            Assert.That(build.Ok, Is.True, string.Join("; ", build.Errors));
            var rt = new Runtime();
            Runtime.Current = rt;
            var m = (AbcMethod)new AbcContext(rt, abc, "test").Method(0, null, null);
            Assert.That(m.Compiled, Is.Not.Null, "the loop runs translated code");
            var args = new object[] { 0.3, null };
            Assert.That(m.Invoke(null, args), Is.EqualTo(1.5).Within(1e-12));
            const int n = 1000;
            long bytes = Alloc.Least(() => { for (int i = 0; i < n; i++) m.Invoke(null, args); });
            TestContext.WriteLine($"v{UiGenerator.Version}: {bytes / (double)n:F1} B per call of ten fractional steps");
            // the answer's own box (24 B) is all a call allocates; a box per step was ten more
            Assert.That(bytes, Is.LessThanOrEqualTo(n * 24), "bytes for the result box only");
        }
        finally { GeneratedCode.Remove(abc.Hash); }
    }

    /// <summary>A fractional register stored once and read by three setproperty calls: its box is made once per store,
    /// as when registers were objects (version 5), not once per read.</summary>
    [Test]
    public void AFractionalRegisterReadThreeTimesAllocatesNoMoreThanObjectRegisters()
    {
        // r3 = a + 1; b.w = r3; b.w = r3; b.w = r3 (as objects the increment made the one box)
        var code = new byte[] { 0xD1, 0x91, 0xD7, 0xD2, 0xD3, 0x61, 0x01, 0xD2, 0xD3, 0x61, 0x01, 0xD2, 0xD3, 0x61, 0x01, 0x47 };
        long Bytes(int version)
        {
            var abc = Abc($"typed-number-setproperty-v{version}", new[] { M(0, code) });
            var build = UiGenerator.LoadInMemory(new[] { abc }, version);
            try
            {
                Assert.That(build.Ok, Is.True, string.Join("; ", build.Errors));
                var rt = new Runtime();
                Runtime.Current = rt;
                var m = (AbcMethod)new AbcContext(rt, abc, "test").Method(0, null, null);
                Assert.That(m.Compiled, Is.Not.Null, "the body runs translated code");
                var o = (AsObject)Gen.NewObject(rt, new object[] { "w", 0 });
                var args = new object[] { 0.3, o };
                m.Invoke(null, args);
                Assert.That(Rt.ToNumber(o.GetDynamic("w")), Is.EqualTo(1.3).Within(1e-12));
                const int n = 1000;
                long bytes = Alloc.Least(() => { for (int i = 0; i < n; i++) m.Invoke(null, args); });
                TestContext.WriteLine($"v{version}: {bytes / (double)n:F1} B per call (one store, three reads)");
                return bytes;
            }
            finally { GeneratedCode.Remove($"typed-number-setproperty-v{version}"); }
        }
        long v5 = Bytes(5), shipped = Bytes(UiGenerator.Version);
        Assert.That(shipped, Is.LessThanOrEqualTo(v5), "bytes at the shipped version against object registers");
        Assert.That(shipped, Is.LessThanOrEqualTo(1000 * 24), "one box per call");
    }
}
