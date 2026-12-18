using Ms2.Avm2;
using Ms2.Swf.Abc;
using Ms2.UiGen;
using NUnit.Framework;

namespace Ms2Godot.Tests;

/// <summary>
/// Translated code at the shipped generator version keeps Number registers and stack values in C# doubles (version 6).
/// Each method here gives the interpreter's answer for every pair of awkward inputs (-0, NaN, the int and uint edges,
/// strings, null, undefined, booleans): the same value of the same type, bit for bit. A fractional sum in a loop
/// allocates no box per step.
/// </summary>
[NonParallelizable]
public class TypedNumberLocalTests
{
    static MethodInfo M(int i, byte[] code) => new()
    {
        Index = i, ParamCount = 2, ParamTypes = new int[2],
        Body = new MethodBody { Method = i, MaxStack = 4, LocalCount = 5, MaxScopeDepth = 1, Code = code },
    };

    static AbcFile Abc(string hash, MethodInfo[] methods) => new()
    {
        Ints = new int[1], Uints = new uint[1], Doubles = new[] { double.NaN, 0.5 }, Strings = new[] { "" },
        Namespaces = new[] { new Namespace { Name = "*" } },
        NsSets = new[] { System.Array.Empty<int>() },
        Multinames = new[] { new Multiname { Kind = 0, Name = "*" } },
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
    public void TypedNumberCodeGivesTheInterpretersAnswers()
    {
        var methods = Bodies.Select((b, i) => M(i, b.Code)).ToArray();
        var abc = Abc("typed-number-locals", methods);
        var tr = new Translator(abc, v4: true, v5: true, v6: true);
        foreach (var (b, i) in Bodies.Select((b, i) => (b, i)))
            Assert.That(tr.Body(methods[i]), Does.Contain("double d").Or.Contain("double n"), $"{b.Name} keeps a Number unboxed");
        var build = UiGenerator.LoadInMemory(new[] { abc });
        try
        {
            Assert.That(build.Ok, Is.True, string.Join("; ", build.Errors));
            var rt = new Runtime();
            Runtime.Current = rt;
            var ctx = new AbcContext(rt, abc, "test");
            var bad = new List<string>();
            int checks = 0;
            for (int i = 0; i < Bodies.Length; i++)
            {
                var m = (AbcMethod)ctx.Method(i, null, null);
                Assert.That(m.Compiled, Is.Not.Null, $"{Bodies[i].Name} runs translated code");
                foreach (var a in Inputs)
                    foreach (var b in Inputs)
                    {
                        string want, got;
                        Interp.UseOracle = true;
                        try { want = Show(m.Invoke(null, new[] { a, b })); }
                        catch (Exception e) { want = "throws " + e.GetType().Name; }
                        finally { Interp.UseOracle = false; }
                        try { got = Show(m.Invoke(null, new[] { a, b })); }
                        catch (Exception e) { got = "throws " + e.GetType().Name; }
                        checks++;
                        if (want != got) bad.Add($"{Bodies[i].Name} ({Show(a)}, {Show(b)}): interpreter {want}, translated {got}");
                    }
            }
            TestContext.WriteLine($"{Bodies.Length} methods, {checks} input pairs");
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
}
