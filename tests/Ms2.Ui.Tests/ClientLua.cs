using System.Text;
using Ms2.Formats.Pack;

namespace Ms2.Ui.Tests;

/// <summary>
/// The game data's own precompiled client script (Data/lua/Precompiled.m2d, luapack64.o) run in a small Lua 5.1 bytecode
/// interpreter, so a test compares a hand port with the script of the data set it runs on. It is set up as the client's
/// CLuaContext::Initialize does (commonfiles/luautil.cpp): the chunk is run once, then set_locale gets the data's locale.
/// Only what the script uses is there: no upvalues, metatables, varargs or coroutines; an opcode it does not know throws
/// <see cref="NotSupportedException"/>, which is a gap of the interpreter and never a failed call.
/// </summary>
public sealed class ClientLua
{
    /// <summary>The call's lua_pcall failed; the client's wrappers then return 0.</summary>
    public sealed class LuaError : Exception { public LuaError(string m) : base(m) { } }

    /// <summary>A call's results, read as CLuaContext reads them (luautil.cpp:155-188): past the last one is 0.</summary>
    public sealed class Results
    {
        readonly object[] values;
        public readonly bool Failed;
        public Results(object[] values, bool failed) { this.values = values; Failed = failed; }
        public int Count => values.Length;
        /// <summary>CLuaContext::Number.</summary>
        public double Num(int i) => i <= values.Length && values[i - 1] is double d ? d : 0;
        /// <summary>CLuaContext::Integer: lua_tointeger truncates toward zero.</summary>
        public long Int(int i) => (long)Num(i);
        /// <summary>CLuaContext::String.</summary>
        public string Str(int i) => i <= values.Length ? values[i - 1] as string ?? "" : "";
    }

    sealed class Proto
    {
        public int Params, Stack;
        public uint[] Code;
        public object[] K;
        public Proto[] Protos;
    }

    sealed class Table
    {
        readonly Dictionary<object, object> map = new();
        /// <summary>A library of the interpreter's own: a function it lacks is a gap here, not a nil.</summary>
        public string Library;
        public object this[object key]
        {
            get => key != null && map.TryGetValue(key, out var v) ? v
                : Library != null ? throw new NotSupportedException($"{Library}.{key}") : null;
            set
            {
                if (key == null) throw new LuaError("table index is nil");
                if (value == null) map.Remove(key); else map[key] = value;
            }
        }
        public int Length { get { int n = 0; while (map.ContainsKey((double)(n + 1))) n++; return n; } }
    }

    readonly Table globals = new();
    readonly HashSet<string> own = new(StringComparer.Ordinal);

    public string Locale { get; }
    /// <summary>What math.random(low, high) gives.</summary>
    public Func<int, int, int> Random = (low, _) => low;
    /// <summary>How many calls of <see cref="Call"/> ended in a Lua error.</summary>
    public int Failures { get; private set; }

    /// <summary>Lua's own globals that are not here: asking for one is a gap of the interpreter.</summary>
    static readonly HashSet<object> Missing = new()
    {
        "assert", "collectgarbage", "coroutine", "debug", "dofile", "error", "getfenv", "getmetatable", "io", "ipairs", "load", "loadfile",
        "loadstring", "module", "next", "package", "pairs", "pcall", "print", "rawequal", "rawget", "rawset", "require", "select",
        "setfenv", "setmetatable", "table", "tonumber", "tostring", "type", "unpack", "xpcall",
    };

    public ClientLua(PackSet packs)
    {
        Native("math", "floor", a => Math.Floor(N(a[0])));
        Native("math", "abs", a => Math.Abs(N(a[0])));
        Native("math", "ceil", a => Math.Ceiling(N(a[0])));
        Native("math", "sqrt", a => Math.Sqrt(N(a[0])));
        Native("math", "log", a => Math.Log(N(a[0])));
        Native("math", "pow", a => Math.Pow(N(a[0]), N(a[1])));
        Native("math", "max", a => a.Select(N).Aggregate((x, y) => y > x ? y : x));
        Native("math", "min", a => a.Select(N).Aggregate((x, y) => y < x ? y : x));
        Native("math", "random", a => (double)Random((int)N(a[0]), (int)N(a[1])));
        Native("math", "randomseed", _ => null);
        Native("os", "time", _ => 0.0);
        Native("string", "format", a => a is ["s_killcount_msg%d", double n] ? $"s_killcount_msg{(long)n}"
            : throw new NotSupportedException($"string.format({a[0]})"));
        Run(Load(packs.Read("lua/Precompiled", "luapack64.o")), Array.Empty<object>());
        Locale = LobbyFeatures.LocaleOf(packs);
        if (Call("set_locale", Locale).Failed) throw new InvalidDataException("set_locale failed");
    }

    /// <summary>The functions the script defines.</summary>
    public IReadOnlyCollection<string> Functions => own;
    public bool Has(string function) => own.Contains(function);

    /// <summary>Calls a function of the script; numbers of any type are pushed as Lua numbers.</summary>
    public Results Call(string function, params object[] args)
    {
        if (globals[function] is not Proto p) throw new ArgumentException($"the script has no function {function}");
        var pushed = args.Select(a => a is string or bool or null ? a : Convert.ToDouble(a)).ToArray();
        try { return new Results(Run(p, pushed), false); }
        catch (LuaError) { Failures++; return new Results(Array.Empty<object>(), true); }
    }

    void Native(string table, string name, Func<object[], object> f)
    {
        if (globals[table] is not Table t) globals[table] = t = new Table { Library = table };
        t[name] = f;
    }

    static double N(object v) => v switch
    {
        double d => d,
        string => throw new NotSupportedException("a string used as a number"),
        _ => throw new LuaError("a number was expected"),
    };

    // ---- the interpreter (lvm.c, luaV_execute) ----------------------------------------------------------------------

    object[] Run(Proto p, object[] args)
    {
        var r = new object[p.Stack + 1];
        Array.Copy(args, r, Math.Min(args.Length, p.Params));
        int top = 0;                                                     // one past the last value of an open result list
        void Room(int n) { if (n > r.Length) Array.Resize(ref r, n + 8); }
        object RK(int x) => (x & 0x100) != 0 ? p.K[x & 0xff] : r[x];
        for (int pc = 0; ;)
        {
            uint i = p.Code[pc++];
            int op = (int)(i & 0x3f), a = (int)(i >> 6 & 0xff), c = (int)(i >> 14 & 0x1ff), b = (int)(i >> 23), bx = (int)(i >> 14), sbx = bx - 131071;
            switch (op)
            {
                case 0: r[a] = r[b]; break;                              // MOVE
                case 1: r[a] = p.K[bx]; break;                           // LOADK
                case 2: r[a] = b != 0; if (c != 0) pc++; break;          // LOADBOOL
                case 3: for (int n = a; n <= b; n++) r[n] = null; break; // LOADNIL
                case 5:                                                  // GETGLOBAL
                    r[a] = globals[p.K[bx]];
                    if (r[a] == null && Missing.Contains(p.K[bx])) throw new NotSupportedException($"{p.K[bx]}");
                    break;
                case 6: r[a] = Tab(r[b])[Key(RK(c))]; break;             // GETTABLE
                case 7:                                                  // SETGLOBAL
                    if (r[a] is Proto) own.Add((string)p.K[bx]);
                    globals[p.K[bx]] = r[a];
                    break;
                case 9: Tab(r[a])[Key(RK(b))] = RK(c); break;            // SETTABLE
                case 10: r[a] = new Table(); break;                      // NEWTABLE
                case 12: r[a] = N(RK(b)) + N(RK(c)); break;              // ADD
                case 13: r[a] = N(RK(b)) - N(RK(c)); break;              // SUB
                case 14: r[a] = N(RK(b)) * N(RK(c)); break;              // MUL
                case 15: r[a] = N(RK(b)) / N(RK(c)); break;              // DIV
                case 16:                                                 // MOD (luai_nummod)
                {
                    double x = N(RK(b)), y = N(RK(c));
                    r[a] = x - Math.Floor(x / y) * y;
                    break;
                }
                case 17: r[a] = Math.Pow(N(RK(b)), N(RK(c))); break;     // POW
                case 18: r[a] = -N(r[b]); break;                         // UNM
                case 19: r[a] = !True(r[b]); break;                      // NOT
                case 20: r[a] = r[b] is string s ? s.Length : (double)Tab(r[b]).Length; break; // LEN
                case 22: pc += sbx; break;                               // JMP
                case 23: if (Same(RK(b), RK(c)) != (a != 0)) pc++; break; // EQ
                case 24: if (Less(RK(b), RK(c), false) != (a != 0)) pc++; break; // LT
                case 25: if (Less(RK(b), RK(c), true) != (a != 0)) pc++; break;  // LE
                case 26: if (True(r[a]) != (c != 0)) pc++; break;        // TEST
                case 27: if (True(r[b]) == (c != 0)) r[a] = r[b]; else pc++; break; // TESTSET
                case 28:                                                 // CALL
                {
                    var got = Invoke(r[a], Slice(r, a + 1, b == 0 ? top - a - 1 : b - 1));
                    int want = c == 0 ? got.Length : c - 1;
                    Room(a + want);
                    for (int n = 0; n < want; n++) r[a + n] = n < got.Length ? got[n] : null;
                    if (c == 0) top = a + want;
                    break;
                }
                case 29: return Invoke(r[a], Slice(r, a + 1, b == 0 ? top - a - 1 : b - 1)); // TAILCALL
                case 30: return Slice(r, a, b == 0 ? top - a : b - 1);   // RETURN
                case 31:                                                 // FORLOOP
                {
                    double step = N(r[a + 2]), at = N(r[a]) + step, end = N(r[a + 1]);
                    r[a] = at;
                    if (step > 0 ? at <= end : end <= at) { pc += sbx; r[a + 3] = at; }
                    break;
                }
                case 32: r[a] = N(r[a]) - N(r[a + 2]); pc += sbx; break; // FORPREP
                case 34:                                                 // SETLIST
                {
                    if (c == 0) throw new NotSupportedException("SETLIST with its block in the next word");
                    int count = b == 0 ? top - a - 1 : b;
                    for (int n = 1; n <= count; n++) Tab(r[a])[(double)((c - 1) * 50 + n)] = r[a + n];
                    break;
                }
                case 36: r[a] = p.Protos[bx]; break;                     // CLOSURE (without upvalues, see Load)
                default: throw new NotSupportedException($"Lua opcode {op}");
            }
        }
    }

    object[] Invoke(object f, object[] args) => f switch
    {
        Proto p => Run(p, args),
        Func<object[], object> n => new[] { n(args) },
        null => throw new LuaError("attempt to call a nil value"),
        _ => throw new LuaError("attempt to call a value that is no function"),
    };

    static object[] Slice(object[] r, int from, int count) => r.AsSpan(from, count).ToArray();
    static Table Tab(object v) => v as Table ?? throw new LuaError("attempt to index a value that is no table");
    static object Key(object k) => k is double d && d == 0 ? 0.0 : k;    // -0 and 0 are one key
    static bool True(object v) => v is not (null or false);
    static bool Same(object x, object y) => x is double a && y is double b ? a == b : x is string or bool ? x.Equals(y) : ReferenceEquals(x, y);
    static bool Less(object x, object y, bool orEqual)
    {
        if (x is string && y is string) throw new NotSupportedException("a comparison of strings");
        if (x is not double a || y is not double b) throw new LuaError("attempt to compare");
        return orEqual ? a <= b : a < b;
    }

    // ---- the chunk (lundump.c) --------------------------------------------------------------------------------------

    static Proto Load(byte[] chunk)
    {
        // Lua 5.1, little endian, int 4, size_t 8, instruction 4, number a double
        byte[] head = { 0x1b, 0x4c, 0x75, 0x61, 0x51, 0, 1, 4, 8, 4, 8, 0 };
        if (!chunk.AsSpan(0, head.Length).SequenceEqual(head)) throw new InvalidDataException("not a 64-bit Lua 5.1 chunk");
        using var r = new BinaryReader(new MemoryStream(chunk, head.Length, chunk.Length - head.Length));
        return Function(r);
    }

    static Proto Function(BinaryReader r)
    {
        Text(r);                                                         // the source name
        r.ReadInt32(); r.ReadInt32();                                    // the first and last line
        if (r.ReadByte() != 0) throw new NotSupportedException("a function with upvalues");
        var p = new Proto { Params = r.ReadByte() };
        r.ReadByte();                                                    // vararg (the main chunk's)
        p.Stack = r.ReadByte();
        p.Code = new uint[r.ReadInt32()];
        for (int i = 0; i < p.Code.Length; i++) p.Code[i] = r.ReadUInt32();
        p.K = new object[r.ReadInt32()];
        for (int i = 0; i < p.K.Length; i++)
            p.K[i] = r.ReadByte() switch
            {
                0 => null, 1 => r.ReadByte() != 0, 3 => Key(r.ReadDouble()), 4 => Text(r),
                var t => throw new InvalidDataException($"constant type {t}"),
            };
        p.Protos = new Proto[r.ReadInt32()];
        for (int i = 0; i < p.Protos.Length; i++) p.Protos[i] = Function(r);
        for (int n = r.ReadInt32(); n > 0; n--) r.ReadInt32();           // the lines
        for (int n = r.ReadInt32(); n > 0; n--) { Text(r); r.ReadInt32(); r.ReadInt32(); } // the locals
        for (int n = r.ReadInt32(); n > 0; n--) Text(r);                 // the upvalue names
        return p;
    }

    static string Text(BinaryReader r)
    {
        int n = checked((int)r.ReadInt64());
        return n == 0 ? null : Encoding.Latin1.GetString(r.ReadBytes(n), 0, n - 1);
    }
}
