using System.Reflection;

namespace Ms2.Net;

/// <summary>
/// The wire numbers of one direction's opcodes, in plain arrays: a dictionary keyed by an opcode enum has no precompiled code, so the
/// two profiles' tables were compiled at run time (about 70 methods, in the frame of whatever window or packet asked first).
/// </summary>
public abstract class OpNumbers {
    const int None = -1;
    int[] low = NewLow(0x140);          // op -> number, None without one
    int[] highOps = [], high = [];      // the few ops past the low ones (the server extensions)

    static int[] NewLow(int size) {
        var a = new int[size];
        Array.Fill(a, None);
        return a;
    }

    /// <summary>Sets an op's number, as a dictionary's indexer does: the last one stays.</summary>
    protected void Set(ushort op, ushort number) {
        if (op < 0x1000) {
            if (op >= low.Length) {
                int old = low.Length;
                Array.Resize(ref low, Math.Max(op + 1, old * 2));
                Array.Fill(low, None, old, low.Length - old);
            }
            low[op] = number;
            return;
        }
        for (int i = 0; i < highOps.Length; i++)
            if (highOps[i] == op) { high[i] = number; return; }
        Array.Resize(ref highOps, highOps.Length + 1);
        Array.Resize(ref high, high.Length + 1);
        (highOps[^1], high[^1]) = (op, number);
    }

    protected bool TryGet(ushort op, out ushort number) {
        if (op < low.Length) {
            int n = low[op];
            number = n == None ? (ushort) 0 : (ushort) n;
            return n != None;
        }
        for (int i = 0; i < highOps.Length; i++)
            if (highOps[i] == op) { number = (ushort) high[i]; return true; }
        number = 0;
        return false;
    }

    /// <summary>Fills <paramref name="to"/> with number -> op. Two ops of one number throw.</summary>
    private protected void Invert(OpNumbers to) {
        for (int op = 0; op < low.Length; op++)
            if (low[op] != None) Add(to, (ushort) low[op], (ushort) op);
        for (int i = 0; i < highOps.Length; i++) Add(to, (ushort) high[i], (ushort) highOps[i]);

        static void Add(OpNumbers to, ushort number, ushort op) {
            if (to.TryGet(number, out _)) throw new ArgumentException($"two opcodes with the number 0x{number:X2}");
            to.Set(number, op);
        }
    }

    /// <summary>Gives every member of an opcode enum the number it carries. By its fields: the enum's own list of values is sorted
    /// first, by code that is compiled at run time.</summary>
    protected void SetAll(Type ops) {
        foreach (var f in ops.GetFields(BindingFlags.Public | BindingFlags.Static)) {
            ushort op = (ushort) f.GetRawConstantValue();
            Set(op, op);
        }
    }
}

/// <summary>The numbers of the opcodes a server sends.</summary>
public sealed class InboundNumbers : OpNumbers {
    public ushort this[Inbound op] { set => Set((ushort) op, value); }
    public bool TryGet(Inbound op, out ushort number) => TryGet((ushort) op, out number);

    /// <summary>The numbers the enum carries.</summary>
    public static InboundNumbers OfEnum() {
        var t = new InboundNumbers();
        t.SetAll(typeof(Inbound));
        return t;
    }

    /// <summary>number -> op. Two ops of one number throw.</summary>
    internal InboundOps ByNumber() {
        var t = new InboundOps();
        Invert(t);
        return t;
    }
}

/// <summary>The opcodes a server sends, by their numbers.</summary>
sealed class InboundOps : OpNumbers {
    public bool TryGet(ushort number, out Inbound op) {
        bool found = base.TryGet(number, out ushort o);
        op = (Inbound) o;
        return found;
    }
}

/// <summary>The numbers of the opcodes a client sends.</summary>
public sealed class OutboundNumbers : OpNumbers {
    public ushort this[Outbound op] { set => Set((ushort) op, value); }
    public bool TryGet(Outbound op, out ushort number) => TryGet((ushort) op, out number);

    /// <summary>The numbers the enum carries.</summary>
    public static OutboundNumbers OfEnum() {
        var t = new OutboundNumbers();
        t.SetAll(typeof(Outbound));
        return t;
    }
}
