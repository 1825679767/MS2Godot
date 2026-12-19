using Ms2.Swf.Abc;

namespace Ms2.Avm2;

/// <summary>One loaded ABC block: resolved constants, the classes its newclass created, decoded method bodies.</summary>
public sealed class AbcContext
{
    public readonly Runtime Rt;
    public readonly AbcFile Abc;
    public readonly string Label;
    /// <summary>The movie this ABC came with: the label's part before ':' (MovieRun loads each as "movie:abc name"); null
    /// without a label. It stands for the client's movie definition of the ABC file (VMAbcFile +0x188, the key
    /// IntervalTimer::ClearFor compares, sfr_as3_17.cpp:6320).</summary>
    public readonly string MovieKey;
    readonly Ns[] ns;
    readonly Ns[][] sets;
    readonly Name?[] names;
    readonly string[] typeNames;
    public readonly AsClass[] Classes;
    public readonly List<ScriptObject> Scripts = new();
    readonly Code[] code;
    readonly TraitTable[] activationTraits;
    /// <summary>Type multinames already resolved to a class from a script definition (<see cref="Interp.TypeClass"/>): the
    /// definitions only grow and the first match wins, and a class trait never changes once set. Made on first use, by
    /// multiname: a bag open resolves about a dozen of its movie's thousands.</summary>
    internal Dictionary<int, AsClass> TypeClasses;

    public AbcContext(Runtime rt, AbcFile abc, string label)
    {
        Rt = rt; Abc = abc; Label = label;
        MovieKey = label == null ? null : label.IndexOf(':') is int colon and >= 0 ? label[..colon] : label;
        var sh = Shared.GetValue(abc, a => new BlockCache(a));
        // the block's namespaces are the block's in any runtime, but loaded twice into one runtime each load has its own
        // private namespaces
        bool again = false;
        foreach (var c in rt.Abcs) if (ReferenceEquals(c.Abc, abc)) { again = true; break; }
        if (again) (ns, sets) = BlockCache.Namespaces(abc);
        else { ns = sh.Ns; sets = sh.Sets; }
        names = new Name?[abc.Multinames.Length];
        Classes = new AsClass[abc.Instances.Length];
        typeNames = sh.TypeNames; code = sh.Code; constOperands = sh.ConstOperands;
        activationTraits = new TraitTable[abc.Methods.Length];
        CompiledBodies = GeneratedCode.Find(abc.Hash);
    }

    public Ns NsAt(int i) => i > 0 && i < ns.Length ? ns[i] : Ns.Public;

    /// <summary>The compile-time part of a multiname (local name and namespace set; runtime parts come from the stack).</summary>
    public Name NameAt(int mn)
    {
        if (names[mn] is { } n) return n;
        var m = Abc.Multinames[mn];
        Name r = m.Kind switch
        {
            0x07 or 0x0D => new Name(m.Name, new[] { NsAt(m.NsIndex) }, m.Kind == 0x0D),
            0x09 or 0x0E => new Name(m.Name, sets[m.NsSetIndex], m.Kind == 0x0E),
            0x1B or 0x1C => new Name(null, sets[m.NsSetIndex], m.Kind == 0x1C),
            0x0F or 0x10 => new Name(m.Name, null),
            0x1D => new Name(Abc.Multinames[m.TypeBase].Name, new[] { NsAt(Abc.Multinames[m.TypeBase].NsIndex) }),
            _ => new Name(m.Name, Name.PublicSet),
        };
        names[mn] = r;
        return r;
    }

    /// <summary>A type multiname's qualified name ("uri.Local", or the local name); made once per multiname.</summary>
    public string TypeNameAt(int mn) => mn <= 0 ? null : typeNames[mn] ??= MakeTypeName(mn);

    string MakeTypeName(int mn)
    {
        var m = Abc.Multinames[mn];
        if (m.Kind == 0x1D) return "Vector";
        var n = NameAt(mn);
        if (n.Set != null && n.Set.Length == 1 && n.Set[0].Kind == NsKind.Public && n.Set[0].Uri.Length > 0) return n.Set[0].Uri + "." + n.Local;
        return n.Local;
    }

    public object Constant(int kind, int index) => kind switch
    {
        0x03 => Avm2.Rt.Box(Abc.Ints[index]),
        0x04 => Avm2.Rt.Uint(Abc.Uints[index]),
        0x06 => Avm2.Rt.Num(Abc.Doubles[index]),
        0x01 => Abc.Strings[index],
        0x0B => Avm2.Rt.True,
        0x0A => Avm2.Rt.False,
        0x0C => null,
        0x00 => Avm2.Rt.Undef,
        // a namespace constant (CONSTANT_Namespace / Package / PackageInternal / Protected / Explicit / StaticProtected /
        // Private): the value of `namespace foo = "uri"` declarations, which qualify later `foo::name` / RTQName accesses
        0x05 or 0x08 or 0x16 or 0x17 or 0x18 or 0x19 or 0x1A => new AsNamespace(Rt, NsAt(index)),
        _ => Avm2.Rt.Undef,
    };

    static object TypeDefault(string type) => type switch
    {
        "int" or "uint" => Avm2.Rt.Box(0),
        "Number" => double.NaN,
        "Boolean" => Avm2.Rt.False,
        null or "*" => Avm2.Rt.Undef,
        _ => null,
    };

    public MethodImpl Method(int index, Scope scope, AsClass declaring) => new AbcMethod(this, Abc.Methods[index], scope, declaring);

    /// <summary>Turns ABC traits into bindings on a table (classes, scripts, activations, catch scopes).</summary>
    public void ApplyTraits(TraitTable table, List<Trait> traits, Scope scope, AsClass declaring, bool isStatic)
    {
        int baseSlots = table.SlotCount;
        foreach (var t in traits)
        {
            var mn = Abc.Multinames[t.Name];
            var tns = NsAt(mn.NsIndex);
            string local = mn.Name;
            switch (t.Kind)
            {
                case TraitKind.Slot: case TraitKind.Const:
                {
                    var type = TypeNameAt(t.TypeName);
                    var def = t.ValueIndex != 0 ? Constant(t.ValueKind, t.ValueIndex) : TypeDefault(type);
                    int id = t.SlotId == 0 ? 0 : t.SlotId > baseSlots || baseSlots == 0 ? t.SlotId : baseSlots + t.SlotId;
                    table.AddSlot(tns, local, id, def, type, t.Kind == TraitKind.Const);
                    break;
                }
                case TraitKind.Class:
                {
                    int id = t.SlotId == 0 ? 0 : t.SlotId;
                    var b = table.AddSlot(tns, local, id, null, "Class", false);
                    b.Kind = BindingKind.Class;
                    break;
                }
                case TraitKind.Function:
                {
                    var b = table.AddSlot(tns, local, t.SlotId, null, "Function", false);
                    // the script init assigns it (newfunction) in most compilers; give it a value anyway
                    b.Default = new AsPlainFunction(Rt, Method(t.MethodIndex, scope, declaring));
                    table.SlotDefaults[b.Slot] = b.Default;
                    break;
                }
                case TraitKind.Method:
                    table.Set(new Binding { Ns = tns, Local = local, Kind = BindingKind.Method, Method = Named(Method(t.MethodIndex, scope, declaring), declaring, local) });
                    break;
                case TraitKind.Getter: case TraitKind.Setter:
                {
                    var existing = table.Find(new Name(local, new[] { tns }));
                    var b = existing != null && existing.Kind == BindingKind.Accessor && ReferenceEquals(existing.Ns, tns) ? existing.Clone()
                        : new Binding { Ns = tns, Local = local, Kind = BindingKind.Accessor };
                    var m = Named(Method(t.MethodIndex, scope, declaring), declaring, local);
                    if (t.Kind == TraitKind.Getter) b.Getter = m; else b.Setter = m;
                    table.Set(b);
                    break;
                }
            }
        }
    }

    static MethodImpl Named(MethodImpl m, AsClass c, string local) { m.Name = (c?.Name ?? "") + "/" + local; return m; }

    /// <summary>newclass: builds the class object for instance/class info <paramref name="index"/> with base <paramref name="super"/>.</summary>
    public AsClass NewClass(int index, AsClass super, Scope scope)
    {
        var ii = Abc.Instances[index];
        var ci = Abc.Classes[index];
        var qn = Abc.Multinames[ii.Name];
        var cns = NsAt(qn.NsIndex);
        var c = new AsClass
        {
            Runtime = Rt, LocalName = qn.Name, Ns = cns, Name = cns.Uri.Length > 0 && cns.Kind != NsKind.Private ? cns.Uri + "." + qn.Name : qn.Name,
            Super = super, InstancesDynamic = !ii.IsSealed, IsInterface = ii.IsInterface, IsFinal = (ii.Flags & 2) != 0,
            MovieKey = MovieKey,
        };
        c.Class = Rt.ClassClass;
        c.Allocator = super?.Allocator;
        c.NativeType = super?.NativeType;
        c.IsErrorClass = super?.IsErrorClass ?? false;
        foreach (var i in ii.Interfaces)
        {
            var iname = NameAt(i);
            var holder = Rt.FindDefinition(iname);
            if (holder != null && Rt.GetProperty(holder, iname) is AsClass ic) c.Interfaces.Add(ic);
        }
        var classScope = new Scope(c, false, scope);
        c.InstanceTraits = new TraitTable(super?.InstanceTraits);
        ApplyTraits(c.InstanceTraits, ii.Traits, classScope, c, false);
        c.Traits = new TraitTable();
        ApplyTraits(c.Traits, ci.Traits, classScope, c, true);
        c.Slots = c.Traits.NewSlots();
        c.Prototype = new AsObject { Class = Rt.ObjectClass, IsPrototypeObject = true, ProtoParent = super?.Prototype ?? Rt.ObjectClass?.Prototype };
        c.Prototype.SetDynamic("constructor", c);
        c.Ctor = Named(Method(ii.Init, classScope, c), c, "constructor");
        Classes[index] = c;
        var cinit = Method(ci.Init, classScope, c);
        cinit.Invoke(c, Array.Empty<object>());
        return c;
    }

    // ---- decoded bodies -----------------------------------------------------------------------------------

    /// <summary>The translated method bodies registered for this block's hash, by method index (null: none).</summary>
    public CompiledBody[] CompiledBodies;
    readonly int[][] constOperands;
    /// <summary><see cref="Translator.ConstOperands"/> of a body, worked out once per block in this process.</summary>
    public int[] ConstOperands(MethodInfo info) => constOperands[info.Index] ??= Translator.ConstOperands(info);

    /// <summary>
    /// What a block's contexts work out from the block alone, kept per block for the process (each open of a movie makes a
    /// new runtime and contexts, the block is MovieSource's): decoded bodies, pool operands, type names, namespaces and
    /// namespace sets. A runtime that loads the same block again makes its own namespaces for that load (its private
    /// namespaces must differ from the first load's). Names stay per context. The entries are written once and only read
    /// after; two threads filling the same entry store equal values.
    /// </summary>
    sealed class BlockCache
    {
        public readonly Code[] Code;
        public readonly int[][] ConstOperands;
        public readonly string[] TypeNames;
        public readonly Ns[] Ns;          // read only
        public readonly Ns[][] Sets;      // read only
        public BlockCache(AbcFile abc)
        {
            Code = new Code[abc.Methods.Length]; ConstOperands = new int[abc.Methods.Length][]; TypeNames = new string[abc.Multinames.Length];
            (Ns, Sets) = Namespaces(abc);
        }

        public static (Ns[], Ns[][]) Namespaces(AbcFile abc)
        {
            var ns = new Ns[abc.Namespaces.Length];
            for (int i = 1; i < ns.Length; i++) ns[i] = Avm2.Ns.FromAbc(abc.Namespaces[i].Kind, abc.Namespaces[i].Name);
            ns[0] = Avm2.Ns.Public;
            var sets = new Ns[abc.NsSets.Length][];
            for (int i = 0; i < sets.Length; i++)
            {
                var src = abc.NsSets[i];
                var set = sets[i] = new Ns[src.Length];
                for (int j = 0; j < set.Length; j++) set[j] = ns[src[j]];
            }
            return (ns, sets);
        }
    }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AbcFile, BlockCache> Shared = new();

    public sealed class Code
    {
        public byte[] Op; public int[] A, B, Target; public int[][] Cases; public int[] Off;
        public (int From, int To, int Target, int Type, int Var)[] Handlers;
    }

    /// <summary>
    /// A body's instructions as parallel arrays, jump targets, cases and handler ranges as instruction indexes (an offset
    /// between instructions: the next one; past the end: the count, or one more past the code's end). Read straight into
    /// the kept arrays: one count pass, one fill pass, nothing else made.
    /// </summary>
    public Code CodeFor(MethodInfo m)
    {
        var c = code[m.Index];
        if (c != null) return c;
        var bytes = m.Body.Code;
        int n = 0;
        for (int p = 0; p < bytes.Length; n++) Disasm.Read(bytes, ref p, out _, out _, out _, out _, withCases: false);
        var op = new byte[n]; var a = new int[n]; var b = new int[n]; var target = new int[n]; var cases = new int[n][]; var off = new int[n];
        for (int i = 0, p = 0; i < n; i++) { off[i] = p; op[i] = Disasm.Read(bytes, ref p, out a[i], out b[i], out target[i], out cases[i]); }
        int Idx(int o)
        {
            int i = Array.BinarySearch(off, o);
            if (i >= 0) return i;
            i = ~i;
            return i < n || o <= bytes.Length ? i : n + 1;
        }
        for (int i = 0; i < n; i++)
        {
            if (target[i] >= 0) target[i] = Idx(target[i]);
            if (cases[i] is { } cs) for (int k = 0; k < cs.Length; k++) cs[k] = Idx(cs[k]);
        }
        var ex = m.Body.Exceptions;
        var handlers = new (int From, int To, int Target, int Type, int Var)[ex.Count];
        for (int i = 0; i < handlers.Length; i++) { var e = ex[i]; handlers[i] = (Idx(e.From), Idx(e.To), Idx(e.Target), e.ExcType, e.VarName); }
        c = new Code { Op = op, A = a, B = b, Target = target, Cases = cases, Off = off, Handlers = handlers };
        code[m.Index] = c;
        return c;
    }

    public TraitTable ActivationTraits(MethodInfo m)
    {
        var t = activationTraits[m.Index];
        if (t != null) return t;
        t = new TraitTable();
        ApplyTraits(t, m.Body.Traits, null, null, false);
        return activationTraits[m.Index] = t;
    }
}

/// <summary>An ABC method with its captured scope chain and the class it belongs to (for super calls).</summary>
public sealed class AbcMethod : MethodImpl
{
    public readonly AbcContext Ctx;
    public readonly MethodInfo Info;
    public readonly Scope Scope;
    public readonly AsClass Declaring;
    public AbcMethod(AbcContext ctx, MethodInfo info, Scope scope, AsClass declaring)
    {
        Ctx = ctx; Info = info; Scope = scope; Declaring = declaring; Name = declaring?.Name + "/m" + info.Index;
        Compiled = ctx.CompiledBodies is { } cb && info.Index < cb.Length ? cb[info.Index] : null;
    }
    /// <summary>The translated body of this method (<see cref="GeneratedCode"/>), null to interpret it.</summary>
    public readonly CompiledBody Compiled;
    int[] k;
    /// <summary>The pool operands of this body in instruction order (<see cref="Translator.ConstOperands"/>): the
    /// constants a translated body reads, from this movie's own pools.</summary>
    public int[] K => k ??= Ctx.ConstOperands(Info);
    /// <summary>The runtime's native body for this method, if any: Scaleform replaces the stub bodies the movies carry
    /// for scaleform.gfx.* (e.g. Extensions.isScaleform returns false in the SWF). Resolved on the first call.</summary>
    internal MethodImpl NativeOverride;
    internal bool NativeResolved;
    public override object Invoke(object self, object[] args) => Interp.Run(this, self, args);

    [ThreadStatic] static object[][] ones, twos, threes;
    [ThreadStatic] static int oneDepth, twoDepth, threeDepth;

    /// <summary>Whether the call runs this movie's body, which never keeps its argument array (see <see cref="Invoke1"/>).</summary>
    bool KeepsNoArgs => NativeResolved && NativeOverride == null && Info.Body != null;

    /// <summary>The reused array of <paramref name="n"/> arguments for call depth <paramref name="depth"/> (one pool per arity).</summary>
    static object[] Reused(ref object[][] pool, int depth, int n)
    {
        pool ??= new object[8][];
        if (depth == pool.Length) Array.Resize(ref pool, depth * 2);
        return pool[depth] ??= new object[n];
    }

    /// <summary>A body (interpreted or translated) copies its arguments into locals on entry, and builds its own arrays
    /// for <c>arguments</c> and <c>...rest</c>, so it never keeps the array: the one argument goes in a reused array, one
    /// per call depth. A native body (an override, or a body the movie leaves out) gets a new one, since it may keep it.</summary>
    public override object Invoke1(object self, object arg)
    {
        if (!KeepsNoArgs) return Interp.Run(this, self, new[] { arg });
        int d = oneDepth;
        var a = Reused(ref ones, d, 1);
        a[0] = arg; oneDepth = d + 1;
        try { return Interp.Run(this, self, a); }
        finally { a[0] = null; oneDepth = d; }
    }

    /// <summary><see cref="Invoke1"/> with two arguments, in a reused array of two.</summary>
    public override object Invoke2(object self, object a0, object a1)
    {
        if (!KeepsNoArgs) return Interp.Run(this, self, new[] { a0, a1 });
        int d = twoDepth;
        var a = Reused(ref twos, d, 2);
        a[0] = a0; a[1] = a1; twoDepth = d + 1;
        try { return Interp.Run(this, self, a); }
        finally { a[0] = null; a[1] = null; twoDepth = d; }
    }

    /// <summary><see cref="Invoke1"/> with three arguments, in a reused array of three.</summary>
    public override object Invoke3(object self, object a0, object a1, object a2)
    {
        if (!KeepsNoArgs) return Interp.Run(this, self, new[] { a0, a1, a2 });
        int d = threeDepth;
        var a = Reused(ref threes, d, 3);
        a[0] = a0; a[1] = a1; a[2] = a2; threeDepth = d + 1;
        try { return Interp.Run(this, self, a); }
        finally { a[0] = null; a[1] = null; a[2] = null; threeDepth = d; }
    }
}
