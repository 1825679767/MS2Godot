using Ms2.Formats.Pack;
using Ms2.Swf;
using Ms2.Swf.Abc;
using NUnit.Framework;

namespace Ms2.Swf.Tests;

/// <summary>
/// The first-run reads of a method body over every method body of the player's Gfx.m2d: Disasm.Read without the
/// lookupswitch cases walks a body instruction by instruction as Decode does (every opcode: offsets, operands, jump
/// targets), and Translator.ConstOperands (what a translated body reads as K) gives the pool operands Decode gives, there
/// and in one made body that holds every pool opcode.
/// </summary>
[DataFixture]
public class AbcPoolOperandTests
{
    // the opcodes whose first operand is a constant pool index, kept here so that the test does not take the list it checks
    static readonly HashSet<byte> PoolOps = new()
    {
        0x04, 0x05, 0x2C, 0x2D, 0x2E, 0x2F, 0x31, 0x40, 0x45, 0x46, 0x4A, 0x4C, 0x4E, 0x4F, 0x58, 0x59, 0x5D, 0x5E, 0x5F,
        0x60, 0x61, 0x66, 0x68, 0x6A, 0x80, 0x86, 0xB2,
    };

    static int[] ByDecode(MethodInfo m) => Disasm.Decode(m.Body.Code).Where(x => PoolOps.Contains(x.Op)).Select(x => x.A).ToArray();

    static IEnumerable<AbcFile> Blocks(PackSet p, Func<string, bool> pick)
    {
        foreach (var e in p.List("Resource/Gfx").Where(e => e.EndsWith(".gfx", StringComparison.OrdinalIgnoreCase) && pick(e)))
        {
            SwfMovie m;
            try { m = SwfMovie.ParseLight(p.Read("Resource/Gfx", e)); }
            catch (FormatException) { continue; }   // a pack-reader limitation (fonts_kr.gfx), as EveryMovieInGfxPackParses
            foreach (var a in m.ParsedAbc()) yield return a.Abc;
        }
    }

    static IEnumerable<MethodInfo> Bodies(Func<string, bool> pick) =>
        Blocks(new PackSet(DataSets.Dir()), pick).SelectMany(a => a.Methods).Where(m => m.Body != null);

    [Test]
    [GameData]
    public void AReadWithoutCasesWalksEveryBodyAsTheDecodeDoes()
    {
        int bodies = 0; long insns = 0;
        var ops = new HashSet<byte>();
        var bad = new List<string>();
        foreach (var m in Bodies(_ => true))
        {
            var code = m.Body.Code;
            var want = Disasm.Decode(code);
            int i = 0;
            for (int p = 0; p < code.Length && bad.Count < 5; i++)
            {
                int off = p;
                byte op = Disasm.Read(code, ref p, out int a, out int b, out int target, out var cases, withCases: false);
                if (cases != null) { bad.Add($"cases at {off}"); break; }
                if (i >= want.Count) { bad.Add($"past the decode at {off}"); break; }
                var w = want[i];
                if ((off, op, a, b, target, p) != (w.Off, w.Op, w.A, w.B, w.Target, w.Next)) bad.Add($"insn {i} at {off}: op {op:x2}");
                ops.Add(op);
            }
            if (i != want.Count && bad.Count < 5) bad.Add($"{i} / {want.Count} instructions");
            bodies++; insns += want.Count;
        }
        TestContext.Out.WriteLine($"{bodies} bodies, {insns} instructions, {ops.Count} opcodes");
        Assert.That(bad, Is.Empty);
        Assert.That(bodies, Is.GreaterThan(10000));
        Assert.That(ops, Does.Contain((byte)0x1B), "lookupswitch is walked");
    }

    [Test]
    [GameData]
    public void ConstOperandsGivesTheDecodedPoolOperandsOfEveryBody()
    {
        int bodies = 0, operands = 0;
        var bad = new List<string>();
        var seen = new HashSet<byte>();
        foreach (var m in Bodies(_ => true))
        {
            foreach (var x in Disasm.Decode(m.Body.Code)) if (PoolOps.Contains(x.Op)) seen.Add(x.Op);
            var want = ByDecode(m);
            var got = Translator.ConstOperands(m);
            bodies++; operands += want.Length;
            if (!got.SequenceEqual(want) && bad.Count < 5) bad.Add($"{got.Length} / {want.Length} operands");
        }
        TestContext.Out.WriteLine($"{bodies} bodies, {operands} pool operands; pool opcodes not in any body: "
            + string.Join(" ", PoolOps.Except(seen).Order().Select(o => o.ToString("x2"))));
        Assert.That(bad, Is.Empty);
        Assert.That(bodies, Is.GreaterThan(10000));
        Assert.That(operands, Is.GreaterThan(bodies));
    }

    // six of the pool opcodes (pushuint, callproplex, getdescendants, finddef, astype, istype) are in no body of either
    // data set, so one made body holds every one of them, each with a two-byte operand and a nop after it
    [Test]
    public void ConstOperandsGivesThePoolOperandOfEveryPoolOpcode()
    {
        var twoOperands = new HashSet<byte> { 0x45, 0x46, 0x4A, 0x4C, 0x4E, 0x4F };
        var code = new List<byte>();
        var want = new List<int>();
        foreach (var op in PoolOps.Order())
        {
            int a = 200 + op;   // past 127: a two-byte u30
            code.Add(op); code.Add((byte)(a & 0x7F | 0x80)); code.Add((byte)(a >> 7));
            if (twoOperands.Contains(op)) code.Add(1);
            code.Add(0x02);
            want.Add(a);
        }
        var m = new MethodInfo { Body = new MethodBody { Code = code.ToArray() } };
        Assert.That(Disasm.Decode(m.Body.Code).Select(x => x.Op), Is.EqualTo(PoolOps.Order().SelectMany(o => new[] { o, (byte)0x02 })));
        Assert.That(ByDecode(m), Is.EqualTo(want));
        Assert.That(Translator.ConstOperands(m), Is.EqualTo(want));
    }

    // a tooltip's first open reads some thousand bodies: their reads make the kept arrays and nothing else (prints the time)
    [Test]
    [GameData]
    public void ConstOperandsAllocatesOnlyItsResult()
    {
        var bodies = Bodies(e => e.Contains("uitooltip", StringComparison.OrdinalIgnoreCase) || e.Contains("uiinventorydialog", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.That(bodies, Has.Count.GreaterThan(500));
        foreach (var m in bodies) Translator.ConstOperands(m);   // JIT
        long results = 0;
        foreach (var m in bodies) { int n = ByDecode(m).Length; results += n == 0 ? 0 : 24 + 4L * ((n + 1) & ~1); }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long before = GC.GetAllocatedBytesForCurrentThread();
        foreach (var m in bodies) Translator.ConstOperands(m);
        long used = GC.GetAllocatedBytesForCurrentThread() - before;
        TestContext.Out.WriteLine($"{bodies.Count} bodies: {used} bytes, {clock.Elapsed.TotalMilliseconds:F2} ms");
        Assert.That(used, Is.LessThanOrEqualTo(results + 4096), $"{bodies.Count} bodies, {used} bytes, results {results}");
    }
}
