using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Linq.Expressions;
using System.Reflection;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// A count from the wire is checked before anything is made for it: every packet reader is run over bodies in which each i32 it
/// reads is -1 or int.MaxValue in turn. A reader may refuse the packet, but not by an allocation that fails or by one of more than
/// <see cref="MostBytes"/> for a body of <see cref="BodyLength"/> bytes.
/// </summary>
public class PacketCountTests {
    const int BodyLength = 300;
    const long MostBytes = 1 << 20;

    static byte[] Body(Action<ByteWriter> f) { var w = new ByteWriter(); f(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    /// <summary>Every static method of the packet types that takes the reader first, with each set of its other arguments.</summary>
    static IEnumerable<(string Name, MethodInfo Method, object[] Args)> Readers(List<string> skipped) {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly;
        foreach (var t in typeof(FieldAddUser).Assembly.GetTypes().Where(t => t.Namespace == "Ms2.Net.Packets").OrderBy(t => t.FullName, StringComparer.Ordinal))
            foreach (var m in t.GetMethods(flags)) {
                var ps = m.GetParameters();
                if (ps.Length == 0 || ps[0].ParameterType != typeof(ByteReader)) continue;
                string name = t.FullName["Ms2.Net.Packets.".Length..] + "." + m.Name + "(" + string.Join(", ", ps.Skip(1).Select(p => p.ParameterType.Name)) + ")";
                if (m.ContainsGenericParameters) { skipped.Add(name); continue; }
                var sets = new List<object[]> { new object[] { null } };
                foreach (var p in ps.Skip(1)) {
                    var values = Values(p.ParameterType);
                    if (values == null) { sets = null; skipped.Add(name); break; }
                    sets = sets.SelectMany(s => values.Select(v => s.Append(v).ToArray())).ToList();
                }
                foreach (var s in sets ?? new()) yield return (name, m, s);
            }
    }

    static object[] Values(Type t) {
        if (t.IsByRef) return new object[] { null };
        if (t == typeof(ProtocolProfile)) return new object[] { ProtocolProfile.Kms2525, ProtocolProfile.Gms2 };
        if (t == typeof(bool)) return new object[] { false, true };
        if (t == typeof(string)) return new object[] { "" };
        if (t == typeof(int)) return new object[] { 1, 4 };
        if (t == typeof(Func<int, NpcLayout>)) return new object[] { (Func<int, NpcLayout>) (_ => new NpcLayout(true, true)), (Func<int, NpcLayout>) (_ => default) };
        if ((Nullable.GetUnderlyingType(t) ?? t) is { IsEnum: true } e) return Enum.GetValues(e).Cast<object>().ToArray();
        if (t.IsPrimitive) return new[] { Convert.ChangeType(1, t) };
        if (typeof(Delegate).IsAssignableFrom(t)) {   // one lookup for each answer; the answers are made as the arguments are
            var call = t.GetMethod("Invoke");
            var answers = call.ReturnType == typeof(void) ? new Expression[] { Expression.Empty() }
                : Values(call.ReturnType)?.Select(v => (Expression) Expression.Constant(v, call.ReturnType)).ToArray();
            var ps = call.GetParameters().Select(p => Expression.Parameter(p.ParameterType)).ToArray();
            return answers?.Select(a => (object) Expression.Lambda(t, a, ps).Compile()).ToArray();
        }
        if (t.IsValueType || t.GetConstructor(Type.EmptyTypes) != null) return new[] { Activator.CreateInstance(t) };
        return null;
    }

    /// <summary>One run: the bytes it read, what is wrong with it (null: nothing) and, when asked for, how it went: two first bytes with
    /// the same way over every fill select the same reads.</summary>
    static (int Used, string Wrong, string Way) Run(MethodInfo m, object[] args, byte[] body, bool way = false) {
        var r = new ByteReader(body);
        var a = (object[]) args.Clone();
        a[0] = r;
        long before = GC.GetAllocatedBytesForCurrentThread(), at = Stopwatch.GetTimestamp();
        Exception ex = null; object made = null;
        try { made = m.Invoke(null, BindingFlags.DoNotWrapExceptions, null, a, null); } catch (Exception e) { ex = e; }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        string wrong = ex is OutOfMemoryException or OverflowException ? ex.GetType().Name
            : ex is ArgumentOutOfRangeException { ParamName: "capacity" } ? "a negative capacity"
            : bytes > MostBytes ? $"{bytes >> 20} MB allocated"
            : Stopwatch.GetElapsedTime(at).TotalSeconds > 5 ? "more than 5 s" : null;
        int used = body.Length - r.Available;
        return (used, wrong, !way ? null : $"{used} {bytes} {made?.GetType()} {ex?.GetType()} " + (ex == null ? "" : string.Join(' ',
            new StackTrace(ex).GetFrames().Select(f => $"{f.GetMethod()?.DeclaringType}.{f.GetMethod()?.Name}+{f.GetILOffset()}"))));
    }

    /// <summary>The first fault of a reader over every first byte that selects reads of its own, both fills and both counts at every
    /// offset it reads; null when there is none.</summary>
    static string FirstFault(MethodInfo method, object[] args, ref long runs) {
        var body = new byte[BodyLength];
        byte[] fills = { 0, 1 };
        var ways = new HashSet<string>();
        Run(method, args, body);   // what the first call alone allocates is not part of a way
        for (int mode = 0; mode < 256; mode++) {
            var plain = new (int Used, string Wrong, string Way)[fills.Length];
            for (int i = 0; i < fills.Length; i++) {
                Array.Fill(body, fills[i]);
                body[0] = (byte) mode;
                plain[i] = Run(method, args, body, way: true);
                if (plain[i].Wrong is { } bad) return $"mode 0x{mode:x} fill {fills[i]}: {bad}";
            }
            if (!ways.Add(string.Join('|', plain.Select(p => p.Way)))) continue;   // an earlier first byte went the same way
            for (int i = 0; i < fills.Length; i++)
                for (int offset = 0; offset + 4 <= plain[i].Used; offset++)
                    foreach (int count in new[] { -1, int.MaxValue }) {
                        Array.Fill(body, fills[i]);
                        body[0] = (byte) mode;
                        BitConverter.TryWriteBytes(body.AsSpan(offset), count);
                        Interlocked.Increment(ref runs);
                        if (Run(method, args, body).Wrong is { } bad) return $"mode 0x{mode:x} fill {fills[i]}, {count} at {offset}: {bad}";
                    }
        }
        return null;
    }

    [Test]
    public void NoReaderAllocatesForACountTheBodyCannotHold() {
        var skipped = new List<string>();
        var readers = Readers(skipped).ToList();
        Assert.That(skipped, Is.Empty, "readers this walk has no arguments for");
        Assert.That(readers.Select(r => r.Name).Distinct().Count(), Is.GreaterThan(300));
        var wrong = new ConcurrentDictionary<string, string>();
        long runs = 0;
        Parallel.ForEach(readers, new ParallelOptions { MaxDegreeOfParallelism = 4 }, reader => {
            if (!wrong.ContainsKey(reader.Name) && FirstFault(reader.Method, reader.Args, ref runs) is { } fault) wrong.TryAdd(reader.Name, fault);
        });
        TestContext.Out.WriteLine($"{readers.Count} readers, {runs} runs");
        Assert.That(wrong.OrderBy(w => w.Key, StringComparer.Ordinal).Select(w => w.Key + ": " + w.Value), Is.Empty);
    }

    [Test]
    public void ADeflatedBlockInflatesNoFurtherThanItsHeaderSays() {
        var zeros = new MemoryStream();
        using (var z = new ZLibStream(zeros, CompressionLevel.SmallestSize, true)) z.Write(new byte[64 << 20]);
        byte[] Block(int says) => Body(w => {
            w.WriteBool(true); w.WriteInt((int) zeros.Length + 4);
            w.WriteByte((byte) (says >> 24)); w.WriteByte((byte) (says >> 16)); w.WriteByte((byte) (says >> 8)); w.WriteByte((byte) says);
            w.WriteBytes(zeros.ToArray());
        });
        foreach (int says in new[] { 100, 64 << 20, -1, int.MaxValue }) {
            var r = new ByteReader(Block(says));
            long before = GC.GetAllocatedBytesForCurrentThread();
            Assert.Throws<PacketLayoutException>(() => r.ReadDeflated(), $"{says}");
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(MostBytes), $"{says}");
        }
    }

    [TestCase(0)] [TestCase(3)] [TestCase(4)]
    public void ADeflatedBlockWithoutAStreamIsRefused(int size) =>
        Assert.Throws<PacketLayoutException>(() => new ByteReader(Body(w => { w.WriteBool(true); w.WriteInt(size); w.WriteBytes(new byte[size]); })).ReadDeflated());

    [Test]
    public void ADeflatedBlockReadsWhole() {
        var data = Enumerable.Range(0, 20000).Select(i => (byte) (i * 7)).ToArray();
        var s = new MemoryStream();
        using (var z = new ZLibStream(s, CompressionLevel.Optimal, true)) z.Write(data);
        var r = new ByteReader(Body(w => {
            w.WriteBool(true); w.WriteInt((int) s.Length + 4);
            w.WriteByte(0); w.WriteByte(0); w.WriteByte((byte) (data.Length >> 8)); w.WriteByte((byte) data.Length);
            w.WriteBytes(s.ToArray()); w.WriteByte(9);
        }));
        var b = r.ReadDeflated();
        Assert.That(b.ReadBytes(b.Available), Is.EqualTo(data));
        Assert.That(r.Available, Is.EqualTo(1));
    }
}
