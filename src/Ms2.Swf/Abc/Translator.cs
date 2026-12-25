using System.Text;

namespace Ms2.Swf.Abc;

/// <summary>
/// Translates an ABC block's method bodies into C# that runs on the Ms2.Avm2 runtime: one static method per body with
/// the interpreter's contract (<c>object M(AbcMethod m, object self, object[] args)</c>), registered under the block's
/// hash. The operand stack becomes C# locals (its depth at each instruction is fixed, so a merge point needs nothing);
/// the registers stay in the interpreter's array; every instruction calls the interpreter's own semantics (Ms2.Avm2.Gen,
/// Rt, Runtime). Branches are labels and gotos; a body with exception handlers runs inside one try whose catch picks the
/// handler as the interpreter does and jumps to it. Classes and traits are not translated: the runtime still builds
/// them from the player's ABC at load, and the bodies read constants from it.
/// A body never names a constant pool index: each pool operand is <c>K[j]</c>, the j-th entry of
/// <see cref="ConstOperands"/> of the running method, which the runtime derives from that method's own bytecode. So a
/// body is the same text wherever the same code sits (the CLIK and shared ms2 classes every movie carries), and one
/// translated method serves them all.
/// </summary>
public sealed class Translator
{
    readonly AbcFile abc;
    public int Methods, Skipped;
    public readonly HashSet<string> Unsupported = new();
    /// <summary>Version 4: registers and the scope stack in C# locals (the scope helpers take the stack as a span).
    /// A method that needs what it cannot do is translated as version 3, counted here by reason.</summary>
    public readonly bool V4;
    public readonly Dictionary<string, int> Fallbacks = new();

    /// <summary>Calls with one to three arguments pass them without a per-call array (<c>rt.CallProperty1..3</c>,
    /// <c>rt.Invoke1</c>, <c>Gen.CallSuper1</c>).</summary>
    public readonly bool V5;

    /// <summary>Version 6: Numbers in C# doubles. A version 4 body keeps a Number result of arithmetic (and the
    /// registers that only ever hold such Numbers) unboxed, and boxes it (Rt.Num, the box the old text made) only where an
    /// instruction takes an object: arithmetic on Numbers no longer allocates a box per step.</summary>
    public readonly bool V6;
    public Translator(AbcFile abc, bool v4 = false, bool v5 = false, bool v6 = false) { this.abc = abc; V4 = v4; V5 = v5; V6 = v6; }

    /// <summary>The placeholder <see cref="Body"/> puts where the method's name goes.</summary>
    public const string NamePlaceholder = "@NAME@";

    /// <summary>
    /// The C# of one method body, named <see cref="NamePlaceholder"/>; null when the method has no body or cannot be
    /// translated (it then runs in the interpreter).
    /// </summary>
    public string Body(MethodInfo m)
    {
        if (m.Body == null) return null;
        try
        {
            var t = Method(m);
            if (t == null) { Skipped++; return null; }
            Methods++;
            return t;
        }
        catch (Exception e) { Skipped++; Unsupported.Add("method failed: " + e.Message); return null; }
    }

    /// <summary>Opcodes whose first operand is an index into a constant pool of the block (multiname, string, int, uint,
    /// double, namespace, method or class).</summary>
    static bool PoolOperand(byte op) => op is 0x04 or 0x05 or 0x2C or 0x2D or 0x2E or 0x2F or 0x31 or 0x40 or 0x45 or 0x46
        or 0x4A or 0x4C or 0x4E or 0x4F or 0x58 or 0x59 or 0x5D or 0x5E or 0x5F or 0x60 or 0x61 or 0x66 or 0x68 or 0x6A
        or 0x80 or 0x86 or 0xB2;

    /// <summary>The pool operands of a body in instruction order: what a translated body reads as <c>K</c>.</summary>
    public static int[] ConstOperands(MethodInfo m)
    {
        if (m.Body == null) return Array.Empty<int>();
        // one count pass and one fill pass over the bytes: the kept array and nothing else (a body's first run reads this)
        var code = m.Body.Code;
        int n = 0;
        for (int p = 0; p < code.Length;) if (PoolOperand(Disasm.Read(code, ref p, out _, out _, out _, out _, withCases: false))) n++;
        if (n == 0) return Array.Empty<int>();
        var k = new int[n];
        n = 0;
        for (int p = 0; p < code.Length;) { byte op = Disasm.Read(code, ref p, out int a, out _, out _, out _, withCases: false); if (PoolOperand(op)) k[n++] = a; }
        return k;
    }

    /// <summary>The usings and pragmas a file of translated classes starts with.</summary>
    public const string Header =
        "// <ms2-generated> translated from the player's own movie data; never commit this file\n" +
        "#pragma warning disable CS0162, CS0164, CS0219, CS8600, CS8601, CS8602, CS8603, CS8604, CS8618, CS8625\n" +
        "using System;\nusing System.Collections.Generic;\nusing Ms2.Avm2;\n\n";

    // ---- one method --------------------------------------------------------------------------------------------

    sealed class Code
    {
        public List<Insn> Ins;
        public int[] Target; public int[][] Cases;
        public (int From, int To, int Target)[] Handlers;
        /// <summary>Per instruction, its pool operand's index in <see cref="ConstOperands"/>; -1 for none.</summary>
        public int[] KAt;
    }

    Code Decode(MethodInfo m)
    {
        var ins = Disasm.Decode(m.Body.Code);
        var at = new Dictionary<int, int>();
        for (int i = 0; i < ins.Count; i++) at[ins[i].Off] = i;
        at[m.Body.Code.Length] = ins.Count;
        int Idx(int off)
        {
            if (at.TryGetValue(off, out var x)) return x;
            int best = int.MaxValue, idx = at.Count;
            foreach (var (o, i) in at) if (o >= off && o < best) { best = o; idx = i; }
            return idx;
        }
        var kAt = new int[ins.Count];
        for (int i = 0, j = 0; i < ins.Count; i++) kAt[i] = PoolOperand(ins[i].Op) ? j++ : -1;
        return new Code
        {
            Ins = ins, KAt = kAt,
            Target = ins.Select(i => i.Target >= 0 ? Idx(i.Target) : -1).ToArray(),
            Cases = ins.Select(i => i.Cases?.Select(Idx).ToArray()).ToArray(),
            Handlers = m.Body.Exceptions.Select(e => (Idx(e.From), Idx(e.To), Idx(e.Target))).ToArray(),
        };
    }

    /// <summary>How many stack values a multiname takes at run time (the name and/or namespace).</summary>
    int RCount(int mn) => abc.Multinames[mn].Kind switch
    {
        0x1B or 0x1C or 0x0F or 0x10 => 1,
        0x11 or 0x12 => 2,
        _ => 0,
    };

    /// <summary>(pops, pushes) of an instruction, null for one the interpreter does not run.</summary>
    (int Pop, int Push)? Effect(Insn x)
    {
        int a = x.A, b = x.B;
        switch (x.Op)
        {
            case 0x01: case 0x02: case 0x09: case 0xEF: case 0xF0: case 0xF1: case 0xF2: case 0xF3: case 0x78: case 0x82: case 0x06:
            case 0x08: case 0x10: case 0x1D: case 0x47: case 0x92: case 0x94: case 0xC2: case 0xC3: return (0, 0);
            case 0x07: case 0x03: case 0x11: case 0x12: case 0x1B: case 0x1C: case 0x29: case 0x30: case 0x48: case 0x63:
            case 0xD4: case 0xD5: case 0xD6: case 0xD7: case 0x6F: return (1, 0);
            case 0x04: return (1 + RCount(a), 1);
            case 0x05: return (2 + RCount(a), 0);
            case >= 0x0C and <= 0x0F: case >= 0x13 and <= 0x1A: return (2, 0);
            case 0x1E: case 0x23: case 0x1F: return (2, 1);
            case 0x32: case 0x20: case 0x21: case 0x24: case 0x25: case 0x26: case 0x27: case 0x28: case 0x2C: case 0x2D: case 0x2E:
            case 0x2F: case 0x31: case 0x40: case 0x57: case 0x5A: case 0x5F: case 0x60: case 0x62: case 0x64: case 0x65: case 0x6E:
            case 0xD0: case 0xD1: case 0xD2: case 0xD3: return (0, 1);
            case 0x2A: return (1, 2);
            case 0x2B: return (2, 2);
            case 0x41: return (2 + a, 1);
            case 0x42: case 0x53: return (1 + a, 1);
            case 0x45: case 0x46: case 0x4C: case 0x4A: return (1 + RCount(a) + b, 1);
            case 0x4E: case 0x4F: return (1 + RCount(a) + b, 0);
            case 0x49: return (1 + a, 0);
            case 0x55: return (2 * a, 1);
            case 0x56: return (a, 1);
            case 0x58: return (1, 1);
            case 0x59: return (1 + RCount(a), 1);
            case 0x5D: case 0x5E: return (RCount(a), 1);
            case 0x61: case 0x68: return (2 + RCount(a), 0);
            case 0x66: case 0x6A: return (1 + RCount(a), 1);
            case 0x6C: return (1, 1);
            case 0x6D: return (2, 0);
            case 0x70: case 0x71: case 0x72: case 0x73: case 0x74: case 0x75: case 0x76: case 0x77: case 0x80: case 0x85: case 0x86:
            case 0x90: case 0x91: case 0x93: case 0x95: case 0x96: case 0x97: case 0xB2: case 0xC0: case 0xC1: case 0xC4: return (1, 1);
            case 0x87: case 0xB3: return (2, 1);
            case >= 0xA0 and <= 0xB1: case 0xB4: case 0xC5: case 0xC6: case 0xC7: return (2, 1);
            case 0x43: case 0x44: return (1 + b, 1);
        }
        return null;
    }

    static bool Ends(byte op) => op is 0x03 or 0x10 or 0x1B or 0x47 or 0x48;

    // the method being translated as version 4: its scope depth per instruction and its register count
    bool v4;
    int[] sdepth;
    int regs, used;
    /// <summary>The deepest local scope stack of a version 4 body: the size of Gen.ScopeStack (Ms2.Avm2), kept equal by hand.</summary>
    public const int ScopeMax = 32;

    string Reg(int a) => v4 ? "r" + a : $"L[{a}]";
    string Scopes(int i)
    {
        if (!v4) return "S";
        int k = sdepth[i];
        return k == 0 ? "default" : $"Gen.Sc(in c, {k})";
    }

    static bool RegOp(byte op) => op is 0x08 or 0x62 or 0x63 or 0x92 or 0x94 or 0xC2 or 0xC3 or 0x32;

    /// <summary>Why <paramref name="m"/> cannot be version 4 (null when it can): fills the scope depths and register count.</summary>
    string V4Check(MethodInfo m, Code c, int[] depth)
    {
        var ins = c.Ins; int n = ins.Count;
        regs = Math.Max(m.Body.LocalCount, m.ParamCount + 2);
        used = 1;
        var sd = new int[n + 1];
        Array.Fill(sd, -1);
        var work = new Stack<int>();
        string bad = null;
        void Reach(int i, int d)
        {
            if (i < 0 || i > n) return;
            if (sd[i] == -1) { sd[i] = d; work.Push(i); }
            else if (sd[i] != d) bad ??= "scope depth";
        }
        Reach(0, 0);
        foreach (var h in c.Handlers) Reach(h.Target, 0);
        while (work.Count > 0 && bad == null)
        {
            int i = work.Pop();
            if (i >= n || depth[i] < 0) continue;
            var x = ins[i];
            int d = sd[i];
            switch (x.Op)
            {
                case 0x1C: return "with";
                case 0x30: if (++d > ScopeMax) return "scope depth > " + ScopeMax; break;
                case 0x1D: if (--d < 0) return "scope underflow"; break;
                case 0x65: if (x.A >= d) return "scope index"; break;
            }
            if (RegOp(x.Op) && (x.A >= regs || x.Op == 0x32 && x.B >= regs)) return "register range";
            if (x.Op is >= 0xD0 and <= 0xD7 && (x.Op & 3) >= regs) return "register range";
            if (RegOp(x.Op)) used = Math.Max(used, Math.Max(x.A, x.Op == 0x32 ? x.B : 0) + 1);
            if (x.Op is >= 0xD0 and <= 0xD7) used = Math.Max(used, (x.Op & 3) + 1);
            if (x.Op == 0x1B) { foreach (int t in c.Cases[i]) Reach(t, d); continue; }
            if (x.Op >= 0x0C && x.Op <= 0x1A) Reach(c.Target[i], d);
            if (!Ends(x.Op)) Reach(i + 1, d);
        }
        sdepth = sd;
        return bad;
    }

    // ---- version 6: Numbers unboxed ------------------------------------------------------------------------------

    /// <summary>What a stack value is in a version 6 body: an object (O), an object known to be a number (N: an int or
    /// uint constant or an int operation's result, so reading its Number has no side effect), or a Number held unboxed
    /// in the double local <c>d{slot}</c> (D). The value a D stands for is <c>Rt.Num(d)</c>, the box the object text made.</summary>
    enum Kd : byte { None, O, N, D }

    // the method being translated as version 6: the stack kinds before each instruction, the registers held as doubles
    // (n{r}), and the stack slots that ever hold a double (d{s})
    bool typed;
    Kd[][] kin;
    bool[] dreg, dslot;
    // the register each double slot was copied from by getlocal and still equals (-1: none), before each instruction,
    // and the registers whose box is cached in b{r} (one box per store, however many generic reads follow)
    int[][] alias;
    bool[] cached;

    static Kd Join(Kd a, Kd b) => a == Kd.None ? b : b == Kd.None || a == b ? a : Kd.O;
    static bool IsNum(Kd k) => k is Kd.N or Kd.D;

    static bool SetLocal(byte op, out int r)
    {
        r = op switch { 0x63 => -1, >= 0xD4 and <= 0xD7 => op - 0xD4, _ => -2 };
        return r != -2;
    }
    static bool GetLocal(byte op, out int r)
    {
        r = op switch { 0x62 => -1, >= 0xD0 and <= 0xD3 => op - 0xD0, _ => -2 };
        return r != -2;
    }

    /// <summary>The kind of the one value an instruction pushes, from the kinds it pops (top <paramref name="t0"/>).</summary>
    Kd PushKind(Insn x, Kd t0, Kd t1)
    {
        switch (x.Op)
        {
            case 0x28: case 0x2F: case 0x75: case 0x90: case 0x91: case 0x93: case 0xA1: case 0xA2: case 0xA3: case 0xA4: return Kd.D;
            case 0xA0: return IsNum(t0) && IsNum(t1) ? (t0 == Kd.D || t1 == Kd.D ? Kd.D : Kd.N) : Kd.O;
            case 0x24: case 0x25: case 0x2D: case 0x2E: case 0x73: case 0x74: case 0x97: case >= 0xA5 and <= 0xAA:
            case 0xC0: case 0xC1: case 0xC4: case 0xC5: case 0xC6: case 0xC7: return Kd.N;
        }
        if (GetLocal(x.Op, out int r)) return dreg[r < 0 ? x.A : r] ? Kd.D : Kd.O;
        return Kd.O;
    }

    /// <summary>The stack kinds after instruction <paramref name="i"/>, from those before it.</summary>
    Kd[] Out(Code c, int i, Kd[] k)
    {
        var x = c.Ins[i];
        var e = Effect(x).Value;
        int d = k.Length, keep = d - e.Pop;
        var o = new Kd[keep + e.Push];
        Array.Copy(k, o, keep);
        Kd t0 = d > 0 ? k[d - 1] : Kd.O, t1 = d > 1 ? k[d - 2] : Kd.O;
        if (x.Op == 0x2A) { o[d - 1] = t0; o[d] = t0; }
        else if (x.Op == 0x2B) { o[d - 2] = t0; o[d - 1] = t1; }
        else if (e.Push == 1) o[keep] = PushKind(x, t0, t1);
        return o;
    }

    /// <summary>The instructions control goes to after <paramref name="i"/> (exception edges aside).</summary>
    static IEnumerable<int> Next(Code c, int i)
    {
        var x = c.Ins[i];
        if (x.Op == 0x1B) { foreach (int t in c.Cases[i]) yield return t; yield break; }
        if (x.Op >= 0x0C && x.Op <= 0x1A) yield return c.Target[i];
        if (!Ends(x.Op)) yield return i + 1;
    }

    /// <summary>Fills <see cref="kin"/> for the registers in <see cref="dreg"/>: kinds meet at a merge (D and anything
    /// else is O, boxed on the way in); a handler starts with the thrown object.</summary>
    void Kinds(Code c, int[] depth)
    {
        int n = c.Ins.Count;
        kin = new Kd[n + 1][];
        var work = new Stack<int>();
        void Reach(int t, Kd[] k)
        {
            if (t < 0 || t > n) return;
            var cur = kin[t];
            if (cur == null) { kin[t] = (Kd[])k.Clone(); work.Push(t); return; }
            bool ch = false;
            for (int j = 0; j < cur.Length; j++) { var nk = Join(cur[j], k[j]); if (nk != cur[j]) { cur[j] = nk; ch = true; } }
            if (ch) work.Push(t);
        }
        Reach(0, Array.Empty<Kd>());
        foreach (var h in c.Handlers) Reach(h.Target, new[] { Kd.O });
        while (work.Count > 0)
        {
            int i = work.Pop();
            if (i >= n || depth[i] < 0 || Effect(c.Ins[i]) == null) continue;
            var o = Out(c, i, kin[i]);
            foreach (int t in Next(c, i)) Reach(t, o);
        }
    }

    /// <summary>
    /// Picks the registers a version 6 body holds as doubles and fills the stack kinds. A register qualifies when every
    /// store puts a Number or a number in it (at least one a Number result), it is never killed or enumerated by
    /// hasnext2, and it is stored on every path before it is read (a register starts undefined); handlers assume
    /// nothing stored. Dropping a register can drop another (its stores read the first), so it runs to a fixed point.
    /// </summary>
    void Typed(Code c, int[] depth)
    {
        var ins = c.Ins; int n = ins.Count;
        var cand = new bool[regs];
        for (int r = 1; r < used; r++) cand[r] = true;
        for (int i = 0; i < n; i++)
        {
            if (depth[i] < 0) continue;
            var x = ins[i];
            if (x.Op == 0x08 && x.A < regs) cand[x.A] = false;
            if (x.Op == 0x32) { cand[x.A] = false; cand[x.B] = false; }
        }
        for (;;)
        {
            dreg = (bool[])cand.Clone();
            Kinds(c, depth);
            var hasD = new bool[regs];
            for (int i = 0; i < n; i++)
            {
                if (depth[i] < 0 || kin[i] == null || !SetLocal(ins[i].Op, out int r)) continue;
                if (r < 0) r = ins[i].A;
                var k = kin[i][^1];
                if (k == Kd.O) cand[r] = false;
                else if (k == Kd.D) hasD[r] = true;
            }
            for (int r = 0; r < regs; r++) if (!hasD[r]) cand[r] = false;
            Assigned(c, depth, cand);
            if (cand.AsSpan().SequenceEqual(dreg)) break;
        }
        dslot = new bool[depth.Max() + 2];
        for (int i = 0; i < n; i++)
        {
            if (kin[i] == null) continue;
            for (int p = 0; p < kin[i].Length; p++) if (kin[i][p] == Kd.D) dslot[p] = true;
            if (depth[i] >= 0 && Effect(ins[i]) != null)
            {
                var o = Out(c, i, kin[i]);
                for (int p = 0; p < o.Length; p++) if (o[p] == Kd.D) dslot[p] = true;
            }
        }
        typed = dreg.Contains(true) || dslot.Contains(true);
    }

    /// <summary>Drops from <paramref name="cand"/> each register read where some path has not stored it.</summary>
    void Assigned(Code c, int[] depth, bool[] cand)
    {
        var ins = c.Ins; int n = ins.Count;
        var st = new bool[n + 1][];
        var work = new Stack<int>();
        void Reach(int t, bool[] a)
        {
            if (t < 0 || t > n) return;
            var cur = st[t];
            if (cur == null) { st[t] = (bool[])a.Clone(); work.Push(t); return; }
            bool ch = false;
            for (int j = 0; j < cur.Length; j++) if (cur[j] && !a[j]) { cur[j] = false; ch = true; }
            if (ch) work.Push(t);
        }
        Reach(0, new bool[regs]);
        foreach (var h in c.Handlers) Reach(h.Target, new bool[regs]);
        while (work.Count > 0)
        {
            int i = work.Pop();
            if (i >= n || depth[i] < 0 || Effect(ins[i]) == null) continue;
            var x = ins[i];
            var a = st[i];
            int rd = GetLocal(x.Op, out int g) ? (g < 0 ? x.A : g) : x.Op is 0x92 or 0x94 or 0xC2 or 0xC3 ? x.A : -1;
            if (rd >= 0 && !a[rd]) cand[rd] = false;
            if (SetLocal(x.Op, out int w)) { a = (bool[])a.Clone(); a[w < 0 ? x.A : w] = true; }
            foreach (int t in Next(c, i)) Reach(t, a);
        }
    }

    /// <summary>The register stores and copies of an instruction for <see cref="alias"/>: the slots after
    /// <paramref name="i"/> from those before (<paramref name="a"/>).</summary>
    int[] AliasOut(Code c, int i, int[] a, int dout)
    {
        var x = c.Ins[i];
        int d = a.Length, keep = Math.Min(d - Effect(x).Value.Pop, dout);
        var o = new int[dout];
        Array.Fill(o, -1);
        Array.Copy(a, o, keep);
        if (GetLocal(x.Op, out int g)) { int r = g < 0 ? x.A : g; if (dreg[r]) o[d] = r; }
        else if (x.Op == 0x2A) { o[d - 1] = a[d - 1]; o[d] = a[d - 1]; }
        else if (x.Op == 0x2B) { o[d - 2] = a[d - 1]; o[d - 1] = a[d - 2]; }
        else if (x.Op == 0x75 && kin[i][d - 1] == Kd.D) o[d - 1] = a[d - 1];
        int st = SetLocal(x.Op, out int w) ? (w < 0 ? x.A : w) : x.Op is 0x92 or 0x94 or 0xC2 or 0xC3 ? x.A : -1;
        if (st >= 0 && dreg[st]) for (int j = 0; j < o.Length; j++) if (o[j] == st) o[j] = -1;
        return o;
    }

    /// <summary>Fills <see cref="alias"/>: a slot keeps its register where every path in agrees; a handler starts with none.</summary>
    void Aliases(Code c, int[] depth)
    {
        int n = c.Ins.Count;
        alias = new int[n + 1][];
        cached = new bool[regs];
        var work = new Stack<int>();
        void Reach(int t, int[] a)
        {
            if (t < 0 || t > n) return;
            var cur = alias[t];
            if (cur == null) { alias[t] = (int[])a.Clone(); work.Push(t); return; }
            bool ch = false;
            for (int j = 0; j < cur.Length; j++) if (cur[j] >= 0 && cur[j] != a[j]) { cur[j] = -1; ch = true; }
            if (ch) work.Push(t);
        }
        Reach(0, Array.Empty<int>());
        foreach (var h in c.Handlers) Reach(h.Target, new[] { -1 });
        while (work.Count > 0)
        {
            int i = work.Pop();
            if (i >= n || depth[i] < 0 || kin[i] == null || Effect(c.Ins[i]) == null) continue;
            var e = Effect(c.Ins[i]).Value;
            var o = AliasOut(c, i, alias[i], depth[i] - e.Pop + e.Push);
            foreach (int t in Next(c, i)) Reach(t, o);
        }
    }

    /// <summary>The box of double slot <paramref name="p"/> into s{p}: a copy of a typed register takes the register's
    /// cached box (made at most once per store), any other double a new one.</summary>
    string Box(int p, int[] a)
    {
        int r = a != null && p < a.Length ? a[p] : -1;
        if (r < 0) return $"s{p} = Rt.Num(d{p}); ";
        cached[r] = true;
        return $"s{p} = (b{r} ??= Rt.Num(n{r})); ";
    }

    /// <summary>The boxing on the way from stack kinds <paramref name="from"/> (register copies <paramref name="a"/>) to
    /// instruction <paramref name="t"/>: each double that arrives where the kinds met as an object.</summary>
    string EdgeBox(Kd[] from, int[] a, int t)
    {
        var to = t < kin.Length ? kin[t] : null;
        if (to == null) return "";
        var sb = new StringBuilder();
        for (int p = 0; p < from.Length; p++) if (from[p] == Kd.D && to[p] != Kd.D) sb.Append(Box(p, a));
        return sb.ToString();
    }

    string Method(MethodInfo m)
    {
        var c = Decode(m);
        var ins = c.Ins;
        int n = ins.Count;
        var depth = new int[n + 1];
        Array.Fill(depth, -1);
        var work = new Stack<int>();
        void Reach(int i, int d)
        {
            if (i < 0 || i > n) return;
            if (depth[i] == -1) { depth[i] = d; work.Push(i); }
            else if (depth[i] != d) throw new InvalidOperationException($"stack depth {depth[i]} and {d} meet at {i}");
        }
        Reach(0, 0);
        foreach (var h in c.Handlers) Reach(h.Target, 1);
        while (work.Count > 0)
        {
            int i = work.Pop();
            if (i >= n) continue;
            var x = ins[i];
            var e = Effect(x);
            if (e == null) { Unsupported.Add(x.Name ?? ("0x" + x.Op.ToString("x2"))); continue; }
            int d = depth[i] - e.Value.Pop + e.Value.Push;
            if (d < 0) throw new InvalidOperationException($"stack underflow at {i}");
            if (x.Op == 0x1B) { foreach (int t in c.Cases[i]) Reach(t, d); continue; }
            if (x.Op >= 0x0C && x.Op <= 0x1A) Reach(c.Target[i], d);
            if (!Ends(x.Op)) Reach(i + 1, d);
        }
        int maxDepth = depth.Max() + 2;
        var labels = new HashSet<int>();
        for (int i = 0; i < n; i++)
        {
            if (depth[i] < 0) continue;
            if (c.Target[i] >= 0) labels.Add(c.Target[i]);
            if (c.Cases[i] != null) foreach (int t in c.Cases[i]) labels.Add(t);
        }
        foreach (var h in c.Handlers) labels.Add(h.Target);
        bool eh = c.Handlers.Length > 0;
        v4 = false;
        if (V4)
        {
            var why = V4Check(m, c, depth);
            if (why != null) Fallbacks[why] = Fallbacks.GetValueOrDefault(why) + 1;
            else v4 = true;
        }
        typed = false;
        if (v4 && V6) Typed(c, depth);
        if (typed) Aliases(c, depth);

        var sb = new StringBuilder();
        string ind = "        ";
        if (eh)
        {
            sb.AppendLine("        int E = -1, P = 0;");
            sb.AppendLine("        for (;;)");
            sb.AppendLine("        {");
            sb.AppendLine("            try");
            sb.AppendLine("            {");
            ind = "                ";
            sb.Append(ind).Append("switch (E) { ");
            for (int h = 0; h < c.Handlers.Length; h++) sb.Append($"case {h}: goto L{c.Handlers[h].Target}; ");
            sb.AppendLine("}");
        }
        for (int i = 0; i < n; i++)
        {
            if (labels.Contains(i)) sb.Append(ind).AppendLine($"L{i}: Gen.Tick(rt);");
            if (depth[i] < 0) continue;
            var text = Insn(c, i, depth[i]);
            // a version 6 no-op (a convert_d of a double) has no line
            if (text.Length > 0) sb.Append(ind).Append(eh ? $"P = {i}; " : "").AppendLine(text);
            if (typed && kin[i] != null && alias[i] != null && !Ends(ins[i].Op) && labels.Contains(i + 1) && Effect(ins[i]) != null)
            {
                var e = Effect(ins[i]).Value;
                var eb = EdgeBox(Out(c, i, kin[i]), AliasOut(c, i, alias[i], depth[i] - e.Pop + e.Push), i + 1);
                if (eb.Length > 0) sb.Append(ind).AppendLine(eb);
            }
        }
        if (labels.Contains(n)) sb.Append(ind).AppendLine($"L{n}:");
        sb.Append(ind).AppendLine("return Rt.Undef;");
        if (eh)
        {
            sb.AppendLine("            }");
            sb.AppendLine($"            catch (Exception ex) when (Gen.Catchable(ex)) {{ E = Gen.Handler(m, ex, P, out s0);{(v4 ? "" : " S.Clear();")} }}");
            sb.AppendLine("        }");
        }
        sb.AppendLine("    }");
        // the register stores clear a box cache only where some read takes it
        if (typed) for (int r = 0; r < regs; r++) if (dreg[r] && !cached[r]) sb.Replace($" b{r} = null;", "");

        var head = new StringBuilder();
        head.AppendLine($"    public static object {NamePlaceholder}(AbcMethod m, object self, object[] args)");
        head.AppendLine("    {");
        if (!v4) head.AppendLine("        var rt = m.Ctx.Rt; var abc = m.Ctx.Abc; var K = m.K; var L = Gen.Locals(m, self, args); var S = new List<(object Obj, bool With)>();");
        else
        {
            head.Append("        var rt = m.Ctx.Rt; var abc = m.Ctx.Abc; var K = m.K;");
            head.AppendLine();
            // Only the registers the code uses, each filled at run time from the method's signature (Gen.Reg), and the
            // parameters past them coerced for their side effects (Gen.Params): the text does not depend on the signature,
            // so bodies with the same code share one method, as in version 3.
            head.Append("        object r0 = self");
            for (int i = 1; i < used; i++) head.Append($", r{i} = Gen.Reg(m, args, {i})");
            head.AppendLine(";");
            head.AppendLine($"        Gen.Params(m, args, {used});");
            if (sdepth.Max() > 0) head.AppendLine("        Gen.ScopeStack c = default;");
            if (typed && dreg.Contains(true))
                head.AppendLine("        double " + string.Join(", ", Enumerable.Range(0, regs).Where(r => dreg[r]).Select(r => $"n{r} = 0")) + ";");
            if (typed && cached.Contains(true))
                head.AppendLine("        object " + string.Join(", ", Enumerable.Range(0, regs).Where(r => cached[r]).Select(r => $"b{r} = null")) + ";");
        }
        head.Append("        object ");
        for (int i = 0; i < maxDepth; i++) head.Append(i == 0 ? "" : ", ").Append($"s{i} = null");
        head.AppendLine(";");
        if (typed && dslot.Contains(true))
            head.AppendLine("        double " + string.Join(", ", Enumerable.Range(0, dslot.Length).Where(p => dslot[p]).Select(p => $"d{p} = 0")) + ";");
        return head.Append(sb).ToString();
    }

    /// <summary>The name expression of a multiname whose runtime parts sit on the stack from slot <paramref name="top"/> down.</summary>
    (string Name, string Key, string Has) NameAt(int mn, string k, int top)
    {
        switch (abc.Multinames[mn].Kind)
        {
            case 0x1B: case 0x1C: return ($"Gen.LName(Gen.N(m, {k}), s{top})", $"Gen.LKey(s{top})", $"Gen.LHas(s{top})");
            case 0x0F: case 0x10: return ($"Gen.NsName(Gen.N(m, {k}), s{top})", "null", "false");
            case 0x11: case 0x12: return ($"Gen.NsLName(s{top}, s{top - 1})", "null", "false");
        }
        return ($"Gen.N(m, {k})", "null", "false");
    }

    /// <summary>Stack slots <paramref name="from"/>.. as separate call arguments.</summary>
    static string ArgList(int from, int count) => string.Join(", ", Enumerable.Range(from, count).Select(k => "s" + k));

    static string Args(int from, int count)
    {
        if (count == 0) return "Array.Empty<object>()";
        return "new object[] { " + string.Join(", ", Enumerable.Range(from, count).Select(k => "s" + k)) + " }";
    }

    string Insn(Code c, int i, int d)
    {
        if (!typed || Effect(c.Ins[i]) == null) return InsnObj(c, i, d);
        var x = c.Ins[i];
        var k = kin[i];
        var a = alias[i];
        // the kinds pass reaches what the depth pass reaches, so this is only a guard: no kinds, no doubles
        if (k == null || a == null) return InsnObj(c, i, d);
        var text = TypedInsn(c, i, d, k);
        if (text == null)
        {
            // an instruction that takes objects: its double operands boxed first
            var box = new StringBuilder();
            for (int p = d - Effect(x).Value.Pop; p < d; p++) if (k[p] == Kd.D) box.Append(Box(p, a));
            text = box + InsnObj(c, i, d);
        }
        if (x.Op is >= 0x0C and <= 0x1B)
        {
            // the doubles left under a branch, boxed on the edge whose target holds them as objects: a jump or a
            // switch boxes before it (a switch's boxing is shared by its cases), a conditional branch inside its taken
            // edge; its fall-through edge is boxed after it, like any fall-through into a label
            var o = Out(c, i, k);
            if (x.Op is 0x10 or 0x1B)
            {
                var sb = new StringBuilder();
                for (int p = 0; p < o.Length; p++)
                    if (o[p] == Kd.D && Next(c, i).Any(t => t < kin.Length && kin[t] != null && kin[t][p] != Kd.D)) sb.Append(Box(p, a));
                return sb + text;
            }
            var eb = EdgeBox(o, a, c.Target[i]);
            string go = $"goto L{c.Target[i]};";
            if (eb.Length > 0)
                text = text.EndsWith(go, StringComparison.Ordinal) ? text[..^go.Length] + "{ " + eb + go + " }" : eb + text;
        }
        return text;
    }

    /// <summary>The version 6 text of an instruction that reads or makes doubles; null for the object text.</summary>
    string TypedInsn(Code c, int i, int d, Kd[] k)
    {
        var x = c.Ins[i];
        int a = x.A;
        bool D(int j) => k[d - 1 - j] == Kd.D;
        bool Num(int j) => IsNum(k[d - 1 - j]);
        string S(int j) => "s" + (d - 1 - j);
        string Dn(int j) => "d" + (d - 1 - j);
        string NumX(int j) => D(j) ? Dn(j) : $"Rt.ToNumber({S(j)})";
        string IntX(int j) => D(j) ? $"Rt.ToInt32({Dn(j)})" : $"Rt.ToInt32({S(j)})";
        string UintX(int j) => D(j) ? $"(uint)Rt.ToInt32({Dn(j)})" : $"Rt.ToUint32({S(j)})";
        string Truthy(int j) => $"({Dn(j)} != 0 && !double.IsNaN({Dn(j)}))";
        // both operands numbers, one a double: the relation and equality need no conversion with side effects
        bool Both() => Num(0) && Num(1) && (D(0) || D(1));
        string Rel(string op) => $"{NumX(1)} {op} {NumX(0)}";
        string Cmp(string cond) => $"if ({cond}) goto L{c.Target[i]};";
        string ka = c.KAt[i] >= 0 ? $"K[{c.KAt[i]}]" : null;
        bool Int1() => D(0);
        bool Int2() => D(0) || D(1);
        if (GetLocal(x.Op, out int g)) { int r = g < 0 ? a : g; return dreg[r] ? $"d{d} = n{r};" : null; }
        // a store clears the register's box cache (the clear is dropped where no read takes the cache)
        if (SetLocal(x.Op, out int w)) { int r = w < 0 ? a : w; return !dreg[r] ? null : D(0) ? $"n{r} = {Dn(0)}; b{r} = null;" : $"n{r} = Rt.ToNumber({S(0)}); b{r} = null;"; }
        switch (x.Op)
        {
            case 0x28: return $"d{d} = double.NaN;";
            case 0x2F: return $"d{d} = abc.Doubles[{ka}];";
            case 0x75: return D(0) ? "" : $"{Dn(0)} = Rt.ToNumber({S(0)});";
            case 0x90: return $"{Dn(0)} = -{NumX(0)};";
            case 0x91: return $"{Dn(0)} = {NumX(0)} + 1;";
            case 0x93: return $"{Dn(0)} = {NumX(0)} - 1;";
            case 0xA0: return Both() ? $"{Dn(1)} = {Rel("+")};" : null;
            case 0xA1: return $"{Dn(1)} = {Rel("-")};";
            case 0xA2: return $"{Dn(1)} = {Rel("*")};";
            case 0xA3: return $"{Dn(1)} = {Rel("/")};";
            case 0xA4: return $"{Dn(1)} = {Rel("%")};";
            case 0x29: return ";";
            case 0x2A: return D(0) ? $"d{d} = {Dn(0)};" : null;
            case 0x2B:
            {
                if (!D(0) && !D(1)) return null;
                string lo = (D(1) ? "d" : "s") + (d - 2), hi = (D(0) ? "d" : "s") + (d - 1);
                string nlo = (D(0) ? "d" : "s") + (d - 2), nhi = (D(1) ? "d" : "s") + (d - 1);
                return $"{{ var ta = {lo}; var tb = {hi}; {nlo} = tb; {nhi} = ta; }}";
            }
            case 0x92: return dreg[a] ? $"n{a} += 1; b{a} = null;" : null;
            case 0x94: return dreg[a] ? $"n{a} -= 1; b{a} = null;" : null;
            case 0xC2: return dreg[a] ? $"n{a} = Rt.ToInt32(n{a}) + 1; b{a} = null;" : null;
            case 0xC3: return dreg[a] ? $"n{a} = Rt.ToInt32(n{a}) - 1; b{a} = null;" : null;
            case 0x11: return D(0) ? Cmp(Truthy(0)) : null;
            case 0x12: return D(0) ? Cmp("!" + Truthy(0)) : null;
            case 0x96: return D(0) ? $"{S(0)} = Rt.Box(!{Truthy(0)});" : null;
            case 0x0C: return Both() ? Cmp($"!({Rel("<")})") : null;
            case 0x0D: return Both() ? Cmp($"!({Rel("<=")})") : null;
            case 0x0E: return Both() ? Cmp($"!({Rel(">")})") : null;
            case 0x0F: return Both() ? Cmp($"!({Rel(">=")})") : null;
            case 0x13: case 0x19: return Both() ? Cmp(Rel("==")) : null;
            case 0x14: case 0x1A: return Both() ? Cmp(Rel("!=")) : null;
            case 0x15: return Both() ? Cmp(Rel("<")) : null;
            case 0x16: return Both() ? Cmp(Rel("<=")) : null;
            case 0x17: return Both() ? Cmp(Rel(">")) : null;
            case 0x18: return Both() ? Cmp(Rel(">=")) : null;
            case 0xAB: case 0xAC: return Both() ? $"{S(1)} = Rt.Box({Rel("==")});" : null;
            case 0xAD: return Both() ? $"{S(1)} = Rt.Box({Rel("<")});" : null;
            case 0xAE: return Both() ? $"{S(1)} = Rt.Box({Rel("<=")});" : null;
            case 0xAF: return Both() ? $"{S(1)} = Rt.Box({Rel(">")});" : null;
            case 0xB0: return Both() ? $"{S(1)} = Rt.Box({Rel(">=")});" : null;
            // int and uint operations on a double: the same conversions, from the double
            case 0x73: return Int1() ? $"{S(0)} = Rt.Box({IntX(0)});" : null;
            case 0x74: return Int1() ? $"{S(0)} = Rt.Uint({UintX(0)});" : null;
            case 0x97: return Int1() ? $"{S(0)} = Rt.Box(~{IntX(0)});" : null;
            case 0xC0: return Int1() ? $"{S(0)} = Rt.Box({IntX(0)} + 1);" : null;
            case 0xC1: return Int1() ? $"{S(0)} = Rt.Box({IntX(0)} - 1);" : null;
            case 0xC4: return Int1() ? $"{S(0)} = Rt.Box(-{IntX(0)});" : null;
            case 0xA5: return Int2() ? $"{S(1)} = Rt.Box({IntX(1)} << ({IntX(0)} & 31));" : null;
            case 0xA6: return Int2() ? $"{S(1)} = Rt.Box({IntX(1)} >> ({IntX(0)} & 31));" : null;
            case 0xA7: return Int2() ? $"{S(1)} = Rt.Uint({UintX(1)} >> ({IntX(0)} & 31));" : null;
            case 0xA8: return Int2() ? $"{S(1)} = Rt.Box({IntX(1)} & {IntX(0)});" : null;
            case 0xA9: return Int2() ? $"{S(1)} = Rt.Box({IntX(1)} | {IntX(0)});" : null;
            case 0xAA: return Int2() ? $"{S(1)} = Rt.Box({IntX(1)} ^ {IntX(0)});" : null;
            case 0xC5: return Int2() ? $"{S(1)} = Rt.Box({IntX(1)} + {IntX(0)});" : null;
            case 0xC6: return Int2() ? $"{S(1)} = Rt.Box({IntX(1)} - {IntX(0)});" : null;
            case 0xC7: return Int2() ? $"{S(1)} = Rt.Box({IntX(1)} * {IntX(0)});" : null;
        }
        return null;
    }

    string InsnObj(Code c, int i, int d)
    {
        var x = c.Ins[i];
        int a = x.A, b = x.B;
        string T(int k) => "s" + (d - 1 - k);        // k-th from the top before the instruction
        string ka = c.KAt[i] >= 0 ? $"K[{c.KAt[i]}]" : null;   // the pool operand, read through K
        string Push(string v) => $"s{d} = {v};";
        string Go(int t) => $"goto L{t};";
        string Cmp(string cond) => $"if ({cond}) {Go(c.Target[i])}";
        switch (x.Op)
        {
            case 0x01: case 0x02: case 0x09: case 0xEF: case 0xF0: case 0xF1: case 0xF2: case 0xF3: case 0x78: case 0x82: case 0x06: return ";";
            case 0x07: return ";";
            case 0x03: return $"throw new AsThrow({T(0)});";
            case 0x04: { int r = RCount(a); var nm = NameAt(a, ka, d - 1); return $"{T(r)} = Gen.GetSuper(m, {T(r)}, {nm.Name});"; }
            case 0x05: { int r = RCount(a); var nm = NameAt(a, ka, d - 2); return $"Gen.SetSuper(m, {T(r + 1)}, {nm.Name}, {T(0)});"; }
            case 0x08: return $"{Reg(a)} = Rt.Undef;";
            case 0x0C: return Cmp($"Rt.LessThan({T(1)}, {T(0)}) != true");
            case 0x0D: return Cmp($"Rt.LessThan({T(0)}, {T(1)}) != false");
            case 0x0E: return Cmp($"Rt.LessThan({T(0)}, {T(1)}) != true");
            case 0x0F: return Cmp($"Rt.LessThan({T(1)}, {T(0)}) != false");
            case 0x10: return Go(c.Target[i]);
            case 0x11: return Cmp($"Rt.ToBoolean({T(0)})");
            case 0x12: return Cmp($"!Rt.ToBoolean({T(0)})");
            case 0x13: return Cmp($"Rt.LooseEquals({T(1)}, {T(0)})");
            case 0x14: return Cmp($"!Rt.LooseEquals({T(1)}, {T(0)})");
            case 0x15: return Cmp($"Rt.LessThan({T(1)}, {T(0)}) == true");
            case 0x16: return Cmp($"Rt.LessThan({T(0)}, {T(1)}) == false");
            case 0x17: return Cmp($"Rt.LessThan({T(0)}, {T(1)}) == true");
            case 0x18: return Cmp($"Rt.LessThan({T(1)}, {T(0)}) == false");
            case 0x19: return Cmp($"Rt.StrictEquals({T(1)}, {T(0)})");
            case 0x1A: return Cmp($"!Rt.StrictEquals({T(1)}, {T(0)})");
            case 0x1B:
            {
                var cs = c.Cases[i];
                var sw = new StringBuilder($"switch (Gen.Switch({T(0)}, {cs.Length - 1})) {{ ");
                for (int k = 1; k < cs.Length; k++) sw.Append($"case {k - 1}: {Go(cs[k])} ");
                sw.Append($"default: {Go(cs[0])} }}");
                return sw.ToString();
            }
            case 0x1C: return $"S.Add(({T(0)}, true));";
            case 0x1D: return v4 ? $"Gen.At(ref c, {sdepth[i] - 1}) = null;" : "S.RemoveAt(S.Count - 1);";
            case 0x1E: return $"{T(1)} = Gen.NextName(rt, {T(1)}, {T(0)});";
            case 0x23: return $"{T(1)} = Gen.NextValue(rt, {T(1)}, {T(0)});";
            case 0x1F: return $"{T(1)} = Gen.HasNext({T(1)}, {T(0)});";
            case 0x32: return Push($"Gen.HasNext2(ref {Reg(a)}, ref {Reg(b)})");
            case 0x20: return Push("null");
            case 0x21: return Push("Rt.Undef");
            case 0x24: return Push($"Rt.Box({a})");
            case 0x25: return Push($"Rt.Box({(short)a})");
            case 0x26: return Push("Rt.True");
            case 0x27: return Push("Rt.False");
            case 0x28: return Push("double.NaN");
            case 0x29: return ";";
            case 0x2A: return Push(T(0));
            case 0x2B: return $"{{ var t = {T(0)}; {T(0)} = {T(1)}; {T(1)} = t; }}";
            case 0x2C: return Push($"abc.Strings[{ka}]");
            case 0x2D: return Push($"Rt.Box(abc.Ints[{ka}])");
            case 0x2E: return Push($"Rt.Uint(abc.Uints[{ka}])");
            case 0x2F: return Push($"Rt.Num(abc.Doubles[{ka}])");
            case 0x30: return v4 ? $"Gen.At(ref c, {sdepth[i]}) = {T(0)};" : $"S.Add(({T(0)}, false));";
            case 0x31: return Push($"new AsNamespace(rt, m.Ctx.NsAt({ka}))");
            case 0x40: return Push(v4 ? $"Gen.NewFunctionV(m, {Scopes(i)}, {ka})" : $"Gen.NewFunction(m, S, {ka})");
            default: return InsnObjCalls(c, i, d);
        }
    }

    // InsnObj goes on in the three methods below: one method for all opcodes has a stack frame of 36 KB (docs/stack-frames.md)
    string InsnObjCalls(Code c, int i, int d)
    {
        var x = c.Ins[i];
        int a = x.A, b = x.B;
        string T(int k) => "s" + (d - 1 - k);        // k-th from the top before the instruction
        string ka = c.KAt[i] >= 0 ? $"K[{c.KAt[i]}]" : null;   // the pool operand, read through K
        string Push(string v) => $"s{d} = {v};";
        switch (x.Op)
        {
            case 0x41:
            {
                int f = d - 2 - a;
                return V5 && a == 1 ? $"s{f} = rt.Invoke1(s{f}, s{f + 1}, s{f + 2}, \"value\");" : $"s{f} = rt.Invoke(s{f}, s{f + 1}, {Args(f + 2, a)}, \"value\");";
            }
            case 0x42: { int f = d - 1 - a; return $"s{f} = rt.Construct(s{f}, {Args(f + 1, a)}, \"value\");"; }
            case 0x43: case 0x44: return "throw rt.MakeError(\"VerifyError\", \"callmethod/callstatic not supported\");";
            case 0x45: case 0x4E:
            {
                int r = RCount(a); int o = d - 1 - b - r; var nm = NameAt(a, ka, o + r);
                string call = V5 && b == 1 ? $"Gen.CallSuper1(m, s{o}, {nm.Name}, s{o + 1 + r})" : $"Gen.CallSuper(m, s{o}, {nm.Name}, {Args(o + 1 + r, b)})";
                return x.Op == 0x45 ? $"s{o} = {call};" : call + ";";
            }
            case 0x46: case 0x4C: case 0x4F:
            {
                int r = RCount(a); int o = d - 1 - b - r; var nm = NameAt(a, ka, o + r);
                string call = V5 && b is >= 1 and <= 3
                    ? $"rt.CallProperty{b}(s{o}, {nm.Name}, {ArgList(o + 1 + r, b)}, {nm.Key}, {nm.Has})"
                    : $"rt.CallProperty(s{o}, {nm.Name}, {Args(o + 1 + r, b)}, {nm.Key}, {nm.Has})";
                return x.Op != 0x4F ? $"s{o} = {call};" : call + ";";
            }
            case 0x47: return "return Rt.Undef;";
            case 0x48: return $"return {T(0)};";
            case 0x49: { int o = d - 1 - a; return $"Gen.ConstructSuper(m, s{o}, {Args(o + 1, a)});"; }
            case 0x4A:
            {
                int r = RCount(a); int o = d - 1 - b - r; var nm = NameAt(a, ka, o + r);
                return $"s{o} = Gen.ConstructProp(rt, s{o}, {nm.Name}, {nm.Key}, {nm.Has}, {Args(o + 1 + r, b)});";
            }
            case 0x53: { int f = d - 1 - a; return $"s{f} = rt.ApplyType(s{f}, {Args(f + 1, a)});"; }
            case 0x55: { int f = d - 2 * a; return $"s{f} = Gen.NewObject(rt, {Args(f, 2 * a)});"; }
            case 0x56: { int f = d - a; return $"s{f} = new AsArray(rt, {Args(f, a)});"; }
            case 0x57: return Push("Gen.NewActivation(m)");
            case 0x58: return v4 ? $"{T(0)} = Gen.NewClassV(m, {Scopes(i)}, {ka}, {T(0)});" : $"{T(0)} = Gen.NewClass(m, S, {ka}, {T(0)});";
            default: return InsnObjProperties(c, i, d);
        }
    }

    string InsnObjProperties(Code c, int i, int d)
    {
        var x = c.Ins[i];
        int a = x.A, b = x.B;
        string T(int k) => "s" + (d - 1 - k);        // k-th from the top before the instruction
        string ka = c.KAt[i] >= 0 ? $"K[{c.KAt[i]}]" : null;   // the pool operand, read through K
        string Push(string v) => $"s{d} = {v};";
        switch (x.Op)
        {
            case 0x59: return "throw rt.MakeError(\"Error\", \"E4X descendants are not supported\");";
            case 0x5A: return Push($"Gen.NewCatch(m, {a})");
            case 0x5D: case 0x5E:
            {
                int r = RCount(a); int o = d - r; var nm = NameAt(a, ka, d - 1);
                string strict = x.Op == 0x5D ? "true" : "false";
                if (v4) return $"s{o} = Gen.FindPropS(m, {Scopes(i)}, self, {nm.Name}, {strict});";
                return $"s{o} = Gen.FindProp(m, S, self, {nm.Name}, {strict});";
            }
            case 0x5F: return Push(v4 ? $"Gen.FindDefV(m, {Scopes(i)}, self, {ka})" : $"Gen.FindDef(m, S, self, {ka})");
            case 0x60: return Push(v4 ? $"Gen.GetLexV(m, {Scopes(i)}, self, {ka})" : $"Gen.GetLex(m, S, self, {ka})");
            case 0x61: case 0x68:
            {
                int r = RCount(a); int o = d - 2 - r; var nm = NameAt(a, ka, d - 2);
                return $"rt.SetProperty(s{o}, {nm.Name}, {T(0)}, {nm.Key}, {nm.Has}, {(x.Op == 0x68 ? "true" : "false")});";
            }
            case 0x62: return Push(Reg(a));
            case 0x63: return $"{Reg(a)} = {T(0)};";
            case 0xD0: case 0xD1: case 0xD2: case 0xD3: return Push(Reg(x.Op - 0xD0));
            case 0xD4: case 0xD5: case 0xD6: case 0xD7: return $"{Reg(x.Op - 0xD4)} = {T(0)};";
            case 0x64: return Push(v4 ? $"Gen.GlobalScopeV(m, {Scopes(i)})" : "Gen.GlobalScope(m, S)");
            case 0x65: return Push(v4 ? $"Gen.At(ref c, {a})" : $"S[{a}].Obj");
            case 0x66:
            {
                int r = RCount(a); int o = d - 1 - r; var nm = NameAt(a, ka, d - 1);
                return $"s{o} = rt.GetProperty(s{o}, {nm.Name}, {nm.Key}, {nm.Has});";
            }
            case 0x6A:
            {
                int r = RCount(a); int o = d - 1 - r; var nm = NameAt(a, ka, d - 1);
                return $"s{o} = Rt.Box(rt.DeleteProperty(s{o}, {nm.Name}, {nm.Key}, {nm.Has}));";
            }
            case 0x6C: return $"{T(0)} = Gen.GetSlot({T(0)}, {a});";
            case 0x6D: return $"Gen.SetSlot(rt, {T(1)}, {a}, {T(0)});";
            case 0x6E: return Push(v4 ? $"Gen.GetGlobalSlotV(m, {Scopes(i)}, {a})" : $"Gen.GetGlobalSlot(m, S, {a})");
            case 0x6F: return v4 ? $"Gen.SetGlobalSlotV(m, {Scopes(i)}, {a}, {T(0)});" : $"Gen.SetGlobalSlot(m, S, {a}, {T(0)});";
            case 0x70: case 0x71: case 0x72: return $"{T(0)} = Rt.ToString({T(0)});";
            case 0x73: return $"{T(0)} = Rt.Box(Rt.ToInt32({T(0)}));";
            case 0x74: return $"{T(0)} = Rt.Uint(Rt.ToUint32({T(0)}));";
            case 0x75: return $"{T(0)} = Rt.Num(Rt.ToNumber({T(0)}));";
            case 0x76: return $"{T(0)} = Rt.Box(Rt.ToBoolean({T(0)}));";
            case 0x77: return $"Gen.CheckNull(rt, {T(0)});";
            case 0x80: return $"{T(0)} = Gen.Coerce(m, {ka}, {T(0)});";
            case 0x85: return $"{T(0)} = Rt.CoerceString({T(0)});";
            case 0x86: return $"{T(0)} = Gen.AsType(m, {ka}, {T(0)});";
            case 0x87: return $"{T(1)} = Gen.AsTypeLate(rt, {T(1)}, {T(0)});";
            case 0x90: return $"{T(0)} = Rt.Num(-Rt.ToNumber({T(0)}));";
            default: return InsnObjOperators(c, i, d);
        }
    }

    string InsnObjOperators(Code c, int i, int d)
    {
        var x = c.Ins[i];
        int a = x.A, b = x.B;
        string T(int k) => "s" + (d - 1 - k);        // k-th from the top before the instruction
        string ka = c.KAt[i] >= 0 ? $"K[{c.KAt[i]}]" : null;   // the pool operand, read through K
        switch (x.Op)
        {
            case 0x91: return $"{T(0)} = Gen.Inc({T(0)});";
            case 0x93: return $"{T(0)} = Gen.Dec({T(0)});";
            case 0x92: return $"{Reg(a)} = Gen.Inc({Reg(a)});";
            case 0x94: return $"{Reg(a)} = Gen.Dec({Reg(a)});";
            case 0x95: return $"{T(0)} = Rt.TypeOf({T(0)});";
            case 0x96: return $"{T(0)} = Rt.Box(!Rt.ToBoolean({T(0)}));";
            case 0x97: return $"{T(0)} = Rt.Box(~Rt.ToInt32({T(0)}));";
            case 0xA0: return $"{T(1)} = Rt.Add({T(1)}, {T(0)});";
            case 0xA1: return $"{T(1)} = Gen.Sub({T(1)}, {T(0)});";
            case 0xA2: return $"{T(1)} = Rt.Num(Rt.ToNumber({T(1)}) * Rt.ToNumber({T(0)}));";
            case 0xA3: return $"{T(1)} = Rt.Num(Rt.ToNumber({T(1)}) / Rt.ToNumber({T(0)}));";
            case 0xA4: return $"{T(1)} = Rt.Num(Rt.ToNumber({T(1)}) % Rt.ToNumber({T(0)}));";
            case 0xA5: return $"{T(1)} = Rt.Box(Rt.ToInt32({T(1)}) << (Rt.ToInt32({T(0)}) & 31));";
            case 0xA6: return $"{T(1)} = Rt.Box(Rt.ToInt32({T(1)}) >> (Rt.ToInt32({T(0)}) & 31));";
            case 0xA7: return $"{T(1)} = Rt.Uint(Rt.ToUint32({T(1)}) >> (Rt.ToInt32({T(0)}) & 31));";
            case 0xA8: return $"{T(1)} = Rt.Box(Rt.ToInt32({T(1)}) & Rt.ToInt32({T(0)}));";
            case 0xA9: return $"{T(1)} = Rt.Box(Rt.ToInt32({T(1)}) | Rt.ToInt32({T(0)}));";
            case 0xAA: return $"{T(1)} = Rt.Box(Rt.ToInt32({T(1)}) ^ Rt.ToInt32({T(0)}));";
            case 0xAB: return $"{T(1)} = Rt.Box(Rt.LooseEquals({T(1)}, {T(0)}));";
            case 0xAC: return $"{T(1)} = Rt.Box(Rt.StrictEquals({T(1)}, {T(0)}));";
            case 0xAD: return $"{T(1)} = Rt.Box(Rt.LessThan({T(1)}, {T(0)}) == true);";
            case 0xAE: return $"{T(1)} = Rt.Box(Rt.LessThan({T(0)}, {T(1)}) == false);";
            case 0xAF: return $"{T(1)} = Rt.Box(Rt.LessThan({T(0)}, {T(1)}) == true);";
            case 0xB0: return $"{T(1)} = Rt.Box(Rt.LessThan({T(1)}, {T(0)}) == false);";
            case 0xB1: return $"{T(1)} = Rt.Box(Gen.InstanceOf(rt, {T(1)}, {T(0)}));";
            case 0xB2: return $"{T(0)} = Rt.Box(Gen.IsType(m, {ka}, {T(0)}));";
            case 0xB3: return $"{T(1)} = Rt.Box(Gen.IsTypeLate(rt, {T(1)}, {T(0)}));";
            case 0xB4: return $"{T(1)} = Rt.Box(Gen.In(rt, {T(1)}, {T(0)}));";
            case 0xC0: return $"{T(0)} = Rt.Box(Rt.ToInt32({T(0)}) + 1);";
            case 0xC1: return $"{T(0)} = Rt.Box(Rt.ToInt32({T(0)}) - 1);";
            case 0xC2: return $"{Reg(a)} = Rt.Box(Rt.ToInt32({Reg(a)}) + 1);";
            case 0xC3: return $"{Reg(a)} = Rt.Box(Rt.ToInt32({Reg(a)}) - 1);";
            case 0xC4: return $"{T(0)} = Rt.Box(-Rt.ToInt32({T(0)}));";
            case 0xC5: return $"{T(1)} = Rt.Box(Rt.ToInt32({T(1)}) + Rt.ToInt32({T(0)}));";
            case 0xC6: return $"{T(1)} = Rt.Box(Rt.ToInt32({T(1)}) - Rt.ToInt32({T(0)}));";
            case 0xC7: return $"{T(1)} = Rt.Box(Rt.ToInt32({T(1)}) * Rt.ToInt32({T(0)}));";
        }
        Unsupported.Add(x.Name ?? ("0x" + x.Op.ToString("x2")));
        return $"throw rt.MakeError(\"VerifyError\", \"unsupported opcode 0x{x.Op:x2}\");";
    }
}
