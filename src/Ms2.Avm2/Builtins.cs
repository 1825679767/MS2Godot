using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ms2.Avm2;

/// <summary>The ECMAScript/AS3 top level: Object, Class, Function, Array, String, Number, int, uint, Boolean, Math, errors,
/// RegExp, Date, Vector, Dictionary and the global functions.</summary>
static class Builtins
{
    static object A(object[] a, int i) => i < a.Length ? a[i] : Rt.Undef;

    public static void Install(Runtime rt)
    {
        // bootstrap Object and Class by hand
        var obj = new AsClass { Runtime = rt, Name = "Object", LocalName = "Object", Ns = Ns.Public, InstancesDynamic = true, IsNative = true };
        obj.InstanceTraits = new TraitTable(); obj.Traits = new TraitTable(); obj.Slots = Array.Empty<object>();
        obj.Prototype = new AsObject { IsPrototypeObject = true };
        obj.Allocator = c => new AsObject();
        rt.ObjectClass = obj;
        obj.Prototype.Class = obj;
        var cls = new AsClass { Runtime = rt, Name = "Class", LocalName = "Class", Ns = Ns.Public, Super = obj, IsNative = true, InstancesDynamic = true };
        cls.InstanceTraits = new TraitTable(obj.InstanceTraits); cls.Traits = new TraitTable(); cls.Slots = Array.Empty<object>();
        cls.Prototype = new AsObject { Class = obj, IsPrototypeObject = true, ProtoParent = obj.Prototype };
        rt.ClassClass = cls;
        obj.Class = cls; cls.Class = cls;
        rt.DefineGlobal("Object", obj); rt.DefineGlobal("Class", cls);
        obj.CallAsFunction = a => Rt.IsNullish(A(a, 0)) ? new AsObject(obj) : A(a, 0);

        var ot = obj.InstanceTraits;
        Runtime.Method(ot, "hasOwnProperty", (s, a) => Rt.Box(rt.HasProperty(s, Name.Public(Rt.ToString(A(a, 0))), A(a, 0), true)));
        Runtime.Method(ot, "propertyIsEnumerable", (s, a) => Rt.Box(s is AsObject o && (o.HasDynamic(Rt.ToString(A(a, 0))) || (o.TryHasKey(A(a, 0), out var h) && h))));
        Runtime.Method(ot, "setPropertyIsEnumerable", (s, a) => Rt.Undef);
        Runtime.Method(ot, "isPrototypeOf", (s, a) => Rt.Box(false));
        Runtime.Method(ot, "toString", (s, a) => s is AsObject o ? o.DefaultString() : Rt.ToString(s));
        Runtime.Method(ot, "toLocaleString", (s, a) => s is AsObject o ? o.DefaultString() : Rt.ToString(s));
        Runtime.Method(ot, "valueOf", (s, a) => s);
        // Class instances (class objects) expose prototype
        Runtime.Accessor(cls.InstanceTraits, "prototype", s => (s as AsClass)?.Prototype);

        var fn = rt.FunctionClass = rt.NewNativeClass("Function", obj, null, true);
        Runtime.Method(fn.InstanceTraits, "call", (s, a) => ((AsFunction)s).Call(A(a, 0), a.Length > 1 ? a[1..] : Array.Empty<object>()));
        Runtime.Method(fn.InstanceTraits, "apply", (s, a) => ((AsFunction)s).Call(A(a, 0), A(a, 1) is AsArray arr ? arr.Items.ToArray() : Array.Empty<object>()));
        Runtime.Accessor(fn.InstanceTraits, "length", s => s is AsMethodClosure mc && mc.Method is AbcMethod am ? Rt.Box(am.Info.ParamCount) : s is AsPlainFunction pf && pf.Method is AbcMethod pm ? Rt.Box(pm.Info.ParamCount) : Rt.Box(0));
        Runtime.Accessor(fn.InstanceTraits, "prototype", s => ((AsObject)s).GetDynamic("prototype"), (s, v) => ((AsObject)s).SetDynamic("prototype", v));
        // fix up the classes made before Function existed
        foreach (var c in new[] { obj, cls, fn }) c.Class = cls;

        rt.NamespaceClass = rt.NewNativeClass("Namespace", obj);
        Runtime.Accessor(rt.NamespaceClass.InstanceTraits, "uri", s => ((AsNamespace)s).Ns.Uri);

        InstallArray(rt);
        InstallString(rt);
        InstallNumbers(rt);
        InstallMath(rt);
        InstallErrors(rt);
        InstallRegExp(rt);
        InstallDate(rt);
        InstallGlobals(rt);
    }

    // ---- Array / Vector ------------------------------------------------------------------------------------

    static void InstallArray(Runtime rt)
    {
        var arr = rt.ArrayClass = rt.NewNativeClass("Array", rt.ObjectClass, c => new AsArray(), true);
        arr.Ctor = new NativeMethod("Array", (s, a) =>
        {
            var self = (AsArray)s;
            if (a.Length == 1 && Rt.IsNumber(a[0])) self.Length = Rt.ToInt32(a[0]);
            else self.Items.AddRange(a);
            return Rt.Undef;
        });
        arr.CallAsFunction = a => arr.Construct(a);
        foreach (var (k, v) in new[] { ("CASEINSENSITIVE", 1), ("DESCENDING", 2), ("UNIQUESORT", 4), ("RETURNINDEXEDARRAY", 8), ("NUMERIC", 16) }) Runtime.Const(arr, k, Rt.Box(v));
        DefineListMethods(rt, arr.InstanceTraits, () => arr);

        var vec = rt.VectorClass = rt.NewNativeClass("__AS3__.vec.Vector", rt.ObjectClass, c => new AsArray(), true);
        rt.DefineGlobal("Vector", vec);
        foreach (var n in new[] { "__AS3__.vec.Vector$object", "__AS3__.vec.Vector$int", "__AS3__.vec.Vector$uint", "__AS3__.vec.Vector$double" }) rt.DefineGlobal(n, vec);
        vec.Ctor = new NativeMethod("Vector", (s, a) =>
        {
            var self = (AsArray)s;
            int len = Rt.ToInt32(A(a, 0));
            object def = self.Class?.TypeArg == rt.IntClass || self.Class?.TypeArg == rt.UintClass ? Rt.Box(0) : self.Class?.TypeArg == rt.NumberClass ? 0.0 : null;
            for (int i = 0; i < len; i++) self.Items.Add(def);
            return Rt.Undef;
        });
        vec.CallAsFunction = a => A(a, 0) is AsArray src ? new AsArray(rt, src.Items, vec) : new AsArray(rt, null, vec);
        Runtime.Accessor(vec.InstanceTraits, "fixed", s => Rt.False, (s, v) => { });
        DefineListMethods(rt, vec.InstanceTraits, () => vec);
    }

    static void DefineListMethods(Runtime rt, TraitTable t, Func<AsClass> cls)
    {
        AsArray Me(object s) => (AsArray)s;
        AsArray New(object s, IEnumerable<object> items) => new AsArray(rt, items, (s as AsObject)?.Class ?? cls());
        Runtime.Accessor(t, "length", s => Rt.Box(Me(s).Length), (s, v) => Me(s).Length = Rt.ToInt32(v));
        Runtime.Method(t, "push", (s, a) => { Me(s).Items.AddRange(a); return Rt.Box(Me(s).Length); });
        Runtime.Method(t, "pop", (s, a) => { var l = Me(s).Items; if (l.Count == 0) return Rt.Undef; var v = l[^1]; l.RemoveAt(l.Count - 1); return v; });
        Runtime.Method(t, "shift", (s, a) => { var l = Me(s).Items; if (l.Count == 0) return Rt.Undef; var v = l[0]; l.RemoveAt(0); return v; });
        Runtime.Method(t, "unshift", (s, a) => { Me(s).Items.InsertRange(0, a); return Rt.Box(Me(s).Length); });
        Runtime.Method(t, "splice", (s, a) =>
        {
            var l = Me(s).Items; int n = l.Count;
            if (a.Length == 0) return New(s, null);
            int st = Rel(Rt.ToNumber(A(a, 0)), n);
            int dc = a.Length < 2 ? n - st : Math.Clamp(Rt.ToInt32(a[1]), 0, n - st);
            var removed = l.GetRange(st, dc);
            l.RemoveRange(st, dc);
            if (a.Length > 2) l.InsertRange(st, a[2..]);
            return New(s, removed);
        });
        Runtime.Method(t, "slice", (s, a) =>
        {
            var l = Me(s).Items; int n = l.Count;
            int st = Rel(a.Length > 0 ? Rt.ToNumber(a[0]) : 0, n), en = Rel(a.Length > 1 && !Rt.IsUndef(a[1]) ? Rt.ToNumber(a[1]) : n, n);
            return New(s, en > st ? l.GetRange(st, en - st) : null);
        });
        Runtime.Method(t, "concat", (s, a) =>
        {
            var r = New(s, Me(s).Items);
            foreach (var x in a) if (x is AsArray xa) r.Items.AddRange(xa.Items); else r.Items.Add(x);
            return r;
        });
        Runtime.Method(t, "join", (s, a) => string.Join(Rt.IsUndef(A(a, 0)) ? "," : Rt.ToString(a[0]), Me(s).Items.Select(x => Rt.IsNullish(x) ? "" : Rt.ToString(x))));
        Runtime.Method(t, "toString", (s, a) => string.Join(",", Me(s).Items.Select(x => Rt.IsNullish(x) ? "" : Rt.ToString(x))));
        Runtime.Method(t, "reverse", (s, a) => { Me(s).Items.Reverse(); return s; });
        Runtime.Method(t, "indexOf", (s, a) => { var l = Me(s).Items; for (int i = Math.Max(0, Rt.ToInt32(A(a, 1))); i < l.Count; i++) if (Rt.StrictEquals(l[i], A(a, 0))) return Rt.Box(i); return Rt.Box(-1); });
        Runtime.Method(t, "lastIndexOf", (s, a) => { var l = Me(s).Items; for (int i = l.Count - 1; i >= 0; i--) if (Rt.StrictEquals(l[i], A(a, 0))) return Rt.Box(i); return Rt.Box(-1); });
        Runtime.Method(t, "forEach", (s, a) => { var f = A(a, 0) as AsFunction; var l = Me(s).Items.ToList(); for (int i = 0; i < l.Count; i++) f?.Call(A(a, 1), new[] { l[i], Rt.Box(i), s }); return Rt.Undef; });
        Runtime.Method(t, "map", (s, a) => { var f = (AsFunction)A(a, 0); var l = Me(s).Items.ToList(); return New(s, l.Select((x, i) => f.Call(A(a, 1), new[] { x, Rt.Box(i), s }))); });
        Runtime.Method(t, "filter", (s, a) => { var f = (AsFunction)A(a, 0); var l = Me(s).Items.ToList(); return New(s, l.Where((x, i) => Rt.ToBoolean(f.Call(A(a, 1), new[] { x, Rt.Box(i), s })))); });
        Runtime.Method(t, "some", (s, a) => { var f = (AsFunction)A(a, 0); var l = Me(s).Items.ToList(); for (int i = 0; i < l.Count; i++) if (Rt.ToBoolean(f.Call(A(a, 1), new[] { l[i], Rt.Box(i), s }))) return Rt.True; return Rt.False; });
        Runtime.Method(t, "every", (s, a) => { var f = (AsFunction)A(a, 0); var l = Me(s).Items.ToList(); for (int i = 0; i < l.Count; i++) if (!Rt.ToBoolean(f.Call(A(a, 1), new[] { l[i], Rt.Box(i), s }))) return Rt.False; return Rt.True; });
        // Array::AS3sort (@0x1423ffba0, sfr_as3_03.cpp): the elements are collected with their index (and their number or string
        // key), sorted by the client's quicksort (QuickSortSafe, sf_alg.h) and copied back; UniqueSort gives null when two
        // neighbours compare equal, ReturnIndexedArray the original indices.
        Runtime.Method(t, "sort", (s, a) =>
        {
            var l = Me(s).Items;
            AsFunction f = A(a, 0) as AsFunction;
            int opts = a.Length > 1 ? Rt.ToInt32(a[1]) : f == null ? Rt.ToInt32(A(a, 0)) : 0;
            // VectorSort (sfr_as3_20.cpp:1995): the same sort, but Numeric is always ascending, a numeric UniqueSort tie returns 0
            // and ReturnIndexedArray returns a new Vector of the sorted elements.
            bool vector = cls() != rt.ArrayClass;
            var e = Collect(l, f != null ? 0 : (opts & 16) != 0 ? 1 : 2);
            bool unique;
            if (f != null) { var by = new ByFunction(f); unique = SortUnique(e, ref by, opts); }
            else if ((opts & 16) != 0)
            {
                var by = new ByNumber(!vector && (opts & 2) != 0);
                unique = SortUnique(e, ref by, opts);
                if (!unique && vector) return Rt.Box(0);
            }
            else { var by = new ByString((opts & 2) != 0, (opts & 1) != 0, (opts & 0x400) != 0); unique = SortUnique(e, ref by, opts); }
            if (!unique) return null;
            if (vector && (opts & 8) != 0)
            {
                var sorted = new object[e.Length];
                for (int i = 0; i < e.Length; i++) sorted[i] = e[i].V;
                return New(s, sorted);
            }
            return CopyBack(s, l, e, opts);
        });
        // Array::AS3sortOn (@0x142400500): one field name or an array of them, one set of option bits or an array with one per
        // field (used only when the lengths agree); the first field's bits decide the unique and indexed results.
        Runtime.Method(t, "sortOn", (s, a) =>
        {
            var l = Me(s).Items;
            var fArg = A(a, 0);
            var optsV = A(a, 1);
            if (fArg is AsArray fa && fa.Items.Count != 1)
            {
                int n = fa.Items.Count;
                var names = n == 0 ? Array.Empty<Name>() : new Name[n];
                for (int i = 0; i < n; i++) names[i] = Name.Public(Rt.ToString(fa.Items[i]));
                var opts = n == 0 ? Array.Empty<int>() : new int[n];
                if (optsV is AsArray oa) { if (oa.Items.Count == n) for (int i = 0; i < n; i++) opts[i] = Rt.ToInt32(oa.Items[i]); }
                else if (!Rt.IsNullish(optsV)) Array.Fill(opts, Rt.ToInt32(optsV));
                var e = Collect(l, 0);
                var by = new ByFields(rt, names, opts);
                int first = n > 0 ? opts[0] : 0;
                return SortUnique(e, ref by, first) ? CopyBack(s, l, e, first) : null;
            }
            var single = fArg is AsArray fa1 ? fa1.Items[0] : fArg;
            var name0 = Name.Public(Rt.ToString(single));
            int opt0 = optsV is AsArray oa1 ? (oa1.Items.Count == 1 ? Rt.ToInt32(oa1.Items[0]) : 0)
                : Rt.IsNullish(optsV) ? 0 : Rt.ToInt32(optsV);
            var e0 = Collect(l, 0);
            var by0 = new ByFields(rt, name0, opt0);
            return SortUnique(e0, ref by0, opt0) ? CopyBack(s, l, e0, opt0) : null;
        });
        object CopyBack(object s, List<object> l, SortEntry[] e, int opts)
        {
            if ((opts & 8) != 0)
            {
                var idx = new object[e.Length];
                for (int i = 0; i < e.Length; i++) idx[i] = Rt.Box(e[i].I);
                return New(s, idx);
            }
            if (l.Count == e.Length)
                for (int i = 0; i < e.Length; i++) l[i] = e[i].V;
            else
            {
                l.Clear();
                for (int i = 0; i < e.Length; i++) l.Add(e[i].V);
            }
            return s;
        }
    }

    /// <summary>A collected element: the value, its index and its key (ValuePtrPair / NumberValueTriple / StringValueTriple,
    /// as3_obj_arraysort.h).</summary>
    struct SortEntry
    {
        public object V;
        public int I;
        public double N;
        public string S;
    }

    interface ISortLess
    {
        bool Less(in SortEntry a, in SortEntry b);
        bool Equal(in SortEntry a, in SortEntry b);
    }

    /// <summary>The collectors (SparseArray::ForEach visits every element): kind 0 keeps the value only, 1 its number, 2 its string.</summary>
    static SortEntry[] Collect(List<object> l, int kind)
    {
        var e = new SortEntry[l.Count];
        for (int i = 0; i < e.Length; i++)
        {
            var v = l[i];
            e[i].V = v;
            e[i].I = i;
            if (kind == 1) e[i].N = Rt.ToNumber(v);
            else if (kind == 2) e[i].S = Rt.ToString(v);
        }
        return e;
    }

    static bool SortUnique<L>(SortEntry[] e, ref L by, int opts) where L : struct, ISortLess
    {
        QuickSortSlicedSafe(e, 0, e.Length, ref by);
        if ((opts & 4) != 0)
            for (int i = 1; i < e.Length; i++) if (by.Equal(e[i - 1], e[i])) return false;
        return true;
    }

    /// <summary>Alg::QuickSortSlicedSafe (sf_alg.h): quicksort of [start, end) with the middle element swapped to the front, a median of
    /// three and an explicit range stack, insertion sort for ranges of 9 or fewer. The same compares and swaps as the client, so equal
    /// keys end where the client puts them (the sort is not stable). False when a scan leaves the range (an inconsistent compare).</summary>
    static bool QuickSortSlicedSafe<L>(SortEntry[] arr, int start, int end, ref L less) where L : struct, ISortLess
    {
        const int InsertionSortMax = 9;
        if (end - start < 2) return true;
        Span<int> ranges = stackalloc int[80];
        int top = 0, lo = start, hi = end;
        for (;;)
        {
            int count = hi - lo;
            int i, j;
            if (count > InsertionSortMax)
            {
                Swap(arr, lo, lo + count / 2);
                i = lo + 1;
                j = hi - 1;
                if (less.Less(arr[j], arr[i])) Swap(arr, j, i);
                if (less.Less(arr[lo], arr[i])) Swap(arr, lo, i);
                if (less.Less(arr[j], arr[lo])) Swap(arr, j, lo);
                for (;;)
                {
                    do { if (++i >= hi) return false; } while (less.Less(arr[i], arr[lo]));
                    do { if (--j < 0) return false; } while (less.Less(arr[lo], arr[j]));
                    if (i > j) break;
                    Swap(arr, i, j);
                }
                Swap(arr, lo, j);
                // keep sorting the smaller part, remember the larger one
                if (j - lo > hi - i) { ranges[top] = lo; ranges[top + 1] = j; lo = i; }
                else { ranges[top] = i; ranges[top + 1] = hi; hi = j; }
                top += 2;
            }
            else
            {
                for (j = lo, i = lo + 1; i < hi; j = i, ++i)
                    for (; less.Less(arr[j + 1], arr[j]); --j)
                    {
                        Swap(arr, j + 1, j);
                        if (j == lo) break;
                    }
                if (top <= 0) return true;
                top -= 2;
                lo = ranges[top];
                hi = ranges[top + 1];
            }
        }
    }

    readonly struct ByComparison<T> : ISortLess
    {
        readonly Comparison<T> f;
        public ByComparison(Comparison<T> f) => this.f = f;
        public bool Less(in SortEntry a, in SortEntry b) => f((T)a.V, (T)b.V) < 0;
        public bool Equal(in SortEntry a, in SortEntry b) => f((T)a.V, (T)b.V) == 0;
    }

    internal static void Sort<T>(List<T> l, Comparison<T> by)
    {
        var e = new SortEntry[l.Count];
        for (int i = 0; i < e.Length; i++) e[i].V = l[i];
        var less = new ByComparison<T>(by);
        QuickSortSlicedSafe(e, 0, e.Length, ref less);
        for (int i = 0; i < e.Length; i++) l[i] = (T)e[i].V;
    }

    static void Swap(SortEntry[] arr, int a, int b) => (arr[a], arr[b]) = (arr[b], arr[a]);

    /// <summary>CompareValuePtr::Compare (@0x142406e70, sfr_as3_03.cpp:1923-1927): passes undefined as this and converts the script
    /// function's result to a number; below zero or -0 is -1, anything else (+0 and NaN too) is 1. Reuses one 2-element argument
    /// array per sort (Interp.Exec copies args into locals; nested sorts construct their own ByFunction).</summary>
    readonly struct ByFunction : ISortLess
    {
        readonly AsFunction f;
        readonly object[] pair;
        public ByFunction(AsFunction f) { this.f = f; pair = new object[2]; }
        int Compare(object x, object y)
        {
            pair[0] = x;
            pair[1] = y;
            double n = Rt.ToNumber(f.Call(Rt.Undef, pair));
            return n < 0 || (n == 0 && double.IsNegative(n)) ? -1 : 1;
        }
        public bool Less(in SortEntry a, in SortEntry b) => Compare(a.V, b.V) < 0;
        public bool Equal(in SortEntry a, in SortEntry b) => Compare(a.V, b.V) == 0;
    }

    /// <summary>CompareAsNumber: the keys by &lt; (NaN never less), Descending swaps them.</summary>
    readonly struct ByNumber : ISortLess
    {
        readonly bool desc;
        public ByNumber(bool desc) { this.desc = desc; }
        public bool Less(in SortEntry a, in SortEntry b) => desc ? b.N < a.N : a.N < b.N;
        public bool Equal(in SortEntry a, in SortEntry b) => a.N == b.N;
    }

    /// <summary>CompareAsString::Compare (@0x1424066d0): strcmp, _stricmp with CaseInsensitive, the locale compare with Locale;
    /// Descending negates.</summary>
    readonly struct ByString : ISortLess
    {
        readonly bool desc, ci, locale;
        public ByString(bool desc, bool ci, bool locale) { this.desc = desc; this.ci = ci; this.locale = locale; }
        public bool Less(in SortEntry a, in SortEntry b) => CompareStrings(a.S, b.S, desc, ci, locale) < 0;
        public bool Equal(in SortEntry a, in SortEntry b) => CompareStrings(a.S, b.S, desc, ci, locale) == 0;
    }

    static int CompareStrings(string a, string b, bool desc, bool ci, bool locale)
    {
        if (locale)
        {
            var o = ci ? CompareOptions.IgnoreCase : CompareOptions.None;
            return desc ? string.Compare(b, a, CultureInfo.InvariantCulture, o) : string.Compare(a, b, CultureInfo.InvariantCulture, o);
        }
        int r = ByteOrder(a, b, ci);
        return desc ? -r : r;
    }

    /// <summary>strcmp of the UTF-8 strings (code point order: a surrogate pair sorts above U+E000-U+FFFF); _stricmp folds A-Z only.</summary>
    static int ByteOrder(string a, string b, bool ci)
    {
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
        {
            int x = a[i], y = b[i];
            if (x == y) continue;
            if (ci)
            {
                if (x >= 'A' && x <= 'Z') x += 32;
                if (y >= 'A' && y <= 'Z') y += 32;
                if (x == y) continue;
            }
            return CodeOrder(x) - CodeOrder(y);
        }
        return a.Length - b.Length;
    }

    static int CodeOrder(int c) => c >= 0xD800 && c <= 0xDFFF ? c + 0x2000 : c >= 0xE000 ? c - 0x800 : c;

    /// <summary>CompareOn::Compare (@0x1424067e0): the first field both elements have whose compare is not 0 decides; Numeric compares
    /// (int)(a - b) (truncated, the x64 conversion: NaN and out of range are int.MinValue), else the string compare of the field's
    /// bits; Descending negates.</summary>
    readonly struct ByFields : ISortLess
    {
        readonly Runtime rt;
        readonly Name name0;
        readonly int opt0;
        readonly Name[] names;
        readonly int[] opts;
        public ByFields(Runtime rt, Name name, int opt) { this.rt = rt; name0 = name; opt0 = opt; names = null; opts = null; }
        public ByFields(Runtime rt, Name[] names, int[] opts) { this.rt = rt; name0 = default; opt0 = 0; this.names = names; this.opts = opts; }

        bool Find(object o, in Name n, out object v)
        {
            if (o is AsObject ao)
            {
                if (!rt.HasProperty(ao, n)) { v = null; return false; }
                v = rt.GetProperty(ao, n);
                return true;
            }
            v = Rt.IsNullish(o) ? Rt.Undef : rt.GetProperty(o, n);
            return !Rt.IsUndef(v);
        }

        int CompareField(object x, object y, in Name n, int f)
        {
            if (!Find(x, n, out var vx) || !Find(y, n, out var vy)) return 0;
            if ((f & 16) != 0)
            {
                double d = Rt.ToNumber(vx) - Rt.ToNumber(vy);
                int r = double.IsNaN(d) || d >= 2147483648.0 || d <= -2147483649.0 ? int.MinValue : (int)d;
                return (f & 2) != 0 ? unchecked(-r) : r;
            }
            return CompareStrings(Rt.ToString(vx), Rt.ToString(vy), (f & 2) != 0, (f & 1) != 0, (f & 0x400) != 0);
        }

        int Compare(object x, object y)
        {
            if (names == null) return CompareField(x, y, name0, opt0);
            int result = 0;
            for (int i = 0; i < names.Length && result == 0; i++)
                result = CompareField(x, y, names[i], opts[i]);
            return result;
        }

        public bool Less(in SortEntry a, in SortEntry b) => Compare(a.V, b.V) < 0;
        public bool Equal(in SortEntry a, in SortEntry b) => Compare(a.V, b.V) == 0;
    }

    static int Rel(double v, int n) => double.IsNaN(v) ? 0 : v < 0 ? (int)Math.Max(0, n + v) : (int)Math.Min(v, n);

    // ---- String ---------------------------------------------------------------------------------------------

    static void InstallString(Runtime rt)
    {
        var str = rt.StringClass = rt.NewNativeClass("String", rt.ObjectClass);
        str.IsFinal = true;
        str.CallAsFunction = a => a.Length == 0 ? "" : Rt.ToString(a[0]);
        var t = str.InstanceTraits;
        string S(object s) => s is string x ? x : Rt.ToString(s);
        Runtime.Accessor(t, "length", s => Rt.Box(S(s).Length));
        Runtime.Method(t, "charAt", (s, a) => { var x = S(s); int i = Rt.ToInt32(A(a, 0)); return i >= 0 && i < x.Length ? x[i].ToString() : ""; });
        Runtime.Method(t, "charCodeAt", (s, a) => { var x = S(s); int i = Rt.ToInt32(A(a, 0)); return i >= 0 && i < x.Length ? Rt.Box(x[i]) : double.NaN; });
        Runtime.Method(t, "indexOf", (s, a) => { var x = S(s); int st = Math.Clamp(Rt.ToInt32(A(a, 1)), 0, x.Length); return Rt.Box(x.IndexOf(Rt.ToString(A(a, 0)), st, StringComparison.Ordinal)); });
        Runtime.Method(t, "lastIndexOf", (s, a) => { var x = S(s); var sub = Rt.ToString(A(a, 0)); int st = a.Length > 1 ? Math.Clamp(Rt.ToInt32(a[1]), 0, x.Length) : x.Length; int from = Math.Min(st + sub.Length - 1, x.Length - 1); return Rt.Box(from < 0 ? (sub.Length == 0 ? 0 : -1) : x.LastIndexOf(sub, from, StringComparison.Ordinal)); });
        Runtime.Method(t, "substr", (s, a) =>
        {
            var x = S(s); int st = Rel(Rt.ToNumber(A(a, 0)), x.Length);
            int len = Rt.IsUndef(A(a, 1)) ? x.Length - st : Math.Clamp(Rt.ToInt32(a[1]), 0, x.Length - st);
            return x.Substring(st, len);
        });
        Runtime.Method(t, "substring", (s, a) =>
        {
            var x = S(s);
            int st = Math.Clamp(Rt.ToInt32(A(a, 0)), 0, x.Length), en = Rt.IsUndef(A(a, 1)) ? x.Length : Math.Clamp(Rt.ToInt32(a[1]), 0, x.Length);
            if (st > en) (st, en) = (en, st);
            return x[st..en];
        });
        Runtime.Method(t, "slice", (s, a) =>
        {
            var x = S(s); int st = Rel(Rt.ToNumber(A(a, 0)), x.Length), en = Rt.IsUndef(A(a, 1)) ? x.Length : Rel(Rt.ToNumber(a[1]), x.Length);
            return en > st ? x[st..en] : "";
        });
        Runtime.Method(t, "toUpperCase", (s, a) => S(s).ToUpperInvariant());
        Runtime.Method(t, "toLowerCase", (s, a) => S(s).ToLowerInvariant());
        Runtime.Method(t, "toLocaleUpperCase", (s, a) => S(s).ToUpperInvariant());
        Runtime.Method(t, "toLocaleLowerCase", (s, a) => S(s).ToLowerInvariant());
        Runtime.Method(t, "toString", (s, a) => S(s));
        Runtime.Method(t, "valueOf", (s, a) => S(s));
        Runtime.Method(t, "concat", (s, a) => S(s) + string.Concat(a.Select(Rt.ToString)));
        Runtime.Method(t, "localeCompare", (s, a) => Rt.Box(Math.Sign(string.Compare(S(s), Rt.ToString(A(a, 0)), StringComparison.CurrentCulture))));
        Runtime.Method(t, "split", (s, a) =>
        {
            var x = S(s); var sep = A(a, 0);
            int lim = Rt.IsUndef(A(a, 1)) ? int.MaxValue : Rt.ToInt32(a[1]);
            IEnumerable<string> parts;
            if (Rt.IsUndef(sep)) parts = new[] { x };
            else if (sep is AsRegExp re) parts = re.Regex.Split(x);
            else { var ss = Rt.ToString(sep); parts = ss.Length == 0 ? x.Select(ch => ch.ToString()) : x.Split(ss); }
            return new AsArray(rt, parts.Take(lim).Select(p => (object)p));
        });
        Runtime.Method(t, "replace", (s, a) =>
        {
            var x = S(s); var pat = A(a, 0); var rep = A(a, 1);
            string Repl(Match m)
            {
                if (rep is AsFunction f)
                {
                    var args = new List<object> { m.Value };
                    for (int g = 1; g < m.Groups.Count; g++) args.Add(m.Groups[g].Value);
                    args.Add(Rt.Box(m.Index)); args.Add(x);
                    return Rt.ToString(f.Call(null, args.ToArray()));
                }
                var r = Rt.ToString(rep);
                return Regex.Replace(r, @"\$(\$|&|\d{1,2})", mm => mm.Groups[1].Value == "$" ? "$" : mm.Groups[1].Value == "&" ? m.Value : int.TryParse(mm.Groups[1].Value, out var gi) && gi < m.Groups.Count ? m.Groups[gi].Value : mm.Value);
            }
            if (pat is AsRegExp re) return re.Global ? re.Regex.Replace(x, Repl) : re.Regex.Replace(x, Repl, 1);
            var ps = Rt.ToString(pat); int idx = x.IndexOf(ps, StringComparison.Ordinal);
            if (idx < 0) return x;
            var mm2 = Regex.Match(x[idx..], Regex.Escape(ps));
            return x[..idx] + Repl(mm2) + x[(idx + ps.Length)..];
        });
        Runtime.Method(t, "match", (s, a) =>
        {
            var x = S(s); var re = A(a, 0) as AsRegExp ?? new AsRegExp(rt, Regex.Escape(Rt.ToString(A(a, 0))), "");
            if (re.Global) { var ms = re.Regex.Matches(x); return ms.Count == 0 ? null : new AsArray(rt, ms.Select(m => (object)m.Value)); }
            var m1 = re.Regex.Match(x); return m1.Success ? AsRegExp.MatchArray(rt, m1, x) : null;
        });
        Runtime.Method(t, "search", (s, a) => { var x = S(s); var re = A(a, 0) as AsRegExp ?? new AsRegExp(rt, Regex.Escape(Rt.ToString(A(a, 0))), ""); var m = re.Regex.Match(x); return Rt.Box(m.Success ? m.Index : -1); });
        Runtime.Method(str.Traits, "fromCharCode", (s, a) => new string(a.Select(c => (char)Rt.ToInt32(c)).ToArray()));
    }

    // ---- numbers ----------------------------------------------------------------------------------------------

    static void InstallNumbers(Runtime rt)
    {
        var num = rt.NumberClass = rt.NewNativeClass("Number", rt.ObjectClass);
        var i32 = rt.IntClass = rt.NewNativeClass("int", rt.ObjectClass);
        var u32 = rt.UintClass = rt.NewNativeClass("uint", rt.ObjectClass);
        var bo = rt.BooleanClass = rt.NewNativeClass("Boolean", rt.ObjectClass);
        num.CallAsFunction = a => a.Length == 0 ? Rt.Box(0) : Rt.Num(Rt.ToNumber(a[0]));
        i32.CallAsFunction = a => Rt.Box(a.Length == 0 ? 0 : Rt.ToInt32(a[0]));
        u32.CallAsFunction = a => Rt.Uint(a.Length == 0 ? 0 : Rt.ToUint32(a[0]));
        bo.CallAsFunction = a => Rt.Box(a.Length > 0 && Rt.ToBoolean(a[0]));
        Runtime.Const(num, "MAX_VALUE", double.MaxValue); Runtime.Const(num, "MIN_VALUE", double.Epsilon); Runtime.Const(num, "NaN", double.NaN);
        Runtime.Const(num, "POSITIVE_INFINITY", double.PositiveInfinity); Runtime.Const(num, "NEGATIVE_INFINITY", double.NegativeInfinity);
        Runtime.Const(i32, "MAX_VALUE", Rt.Box(int.MaxValue)); Runtime.Const(i32, "MIN_VALUE", Rt.Box(int.MinValue));
        Runtime.Const(u32, "MAX_VALUE", (double)uint.MaxValue); Runtime.Const(u32, "MIN_VALUE", Rt.Box(0));
        foreach (var c in new[] { num, i32, u32 })
        {
            var t = c.InstanceTraits;
            Runtime.Method(t, "toString", (s, a) =>
            {
                int radix = Rt.IsUndef(A(a, 0)) ? 10 : Rt.ToInt32(a[0]);
                double d = Rt.ToNumber(s);
                if (radix == 10 || double.IsNaN(d) || double.IsInfinity(d)) return Rt.NumberToString(d);
                long l = (long)d; bool neg = l < 0; l = Math.Abs(l);
                var sb = new StringBuilder(); do { sb.Insert(0, "0123456789abcdefghijklmnopqrstuvwxyz"[(int)(l % radix)]); l /= radix; } while (l > 0);
                return (neg ? "-" : "") + sb;
            });
            Runtime.Method(t, "toFixed", (s, a) => Rt.ToNumber(s).ToString("F" + Math.Clamp(Rt.ToInt32(A(a, 0)), 0, 20), CultureInfo.InvariantCulture));
            Runtime.Method(t, "toPrecision", (s, a) => Rt.IsUndef(A(a, 0)) ? Rt.NumberToString(Rt.ToNumber(s)) : Rt.ToNumber(s).ToString("G" + Math.Clamp(Rt.ToInt32(a[0]), 1, 21), CultureInfo.InvariantCulture));
            Runtime.Method(t, "toExponential", (s, a) => Rt.ToNumber(s).ToString("e" + Math.Clamp(Rt.ToInt32(A(a, 0)), 0, 20), CultureInfo.InvariantCulture));
            Runtime.Method(t, "valueOf", (s, a) => s);
        }
        Runtime.Method(bo.InstanceTraits, "toString", (s, a) => Rt.ToBoolean(s) ? "true" : "false");
        Runtime.Method(bo.InstanceTraits, "valueOf", (s, a) => Rt.Box(Rt.ToBoolean(s)));
    }

    static void InstallMath(Runtime rt)
    {
        var m = rt.NewNativeClass("Math", rt.ObjectClass);
        foreach (var (k, v) in new[] { ("PI", Math.PI), ("E", Math.E), ("LN10", Math.Log(10)), ("LN2", Math.Log(2)), ("LOG10E", Math.Log10(Math.E)), ("LOG2E", Math.Log2(Math.E)), ("SQRT1_2", Math.Sqrt(0.5)), ("SQRT2", Math.Sqrt(2)) })
            Runtime.Const(m, k, v);
        // one argument (or two for atan2/pow), the common call, takes no array
        void M(string n, Func<object, object[], object> f, Func<object, object, object> f1 = null, Func<object, object, object, object> f2 = null) =>
            m.Traits.Set(new Binding { Ns = Ns.Public, Local = n, Kind = BindingKind.Method, Method = new NativeMethod(n, f, f1, f2) });
        void F(string n, Func<double, double> f) => M(n, (s, a) => Rt.Num(f(Rt.ToNumber(A(a, 0)))), (s, x) => Rt.Num(f(Rt.ToNumber(x))));
        F("abs", Math.Abs); F("ceil", Math.Ceiling); F("floor", Math.Floor); F("round", x => Math.Floor(x + 0.5)); F("sqrt", Math.Sqrt);
        F("sin", Math.Sin); F("cos", Math.Cos); F("tan", Math.Tan); F("asin", Math.Asin); F("acos", Math.Acos); F("atan", Math.Atan);
        F("exp", Math.Exp); F("log", Math.Log);
        M("atan2", (s, a) => Rt.Num(Math.Atan2(Rt.ToNumber(A(a, 0)), Rt.ToNumber(A(a, 1)))),
            f2: (s, y, x) => { double dy = Rt.ToNumber(y); return Rt.Num(Math.Atan2(dy, Rt.ToNumber(x))); });
        M("pow", (s, a) => Rt.Num(Math.Pow(Rt.ToNumber(A(a, 0)), Rt.ToNumber(A(a, 1)))),
            f2: (s, x, y) => { double dx = Rt.ToNumber(x); return Rt.Num(Math.Pow(dx, Rt.ToNumber(y))); });
        // Every argument is converted, in order, before the answer (valueOf runs on each even after a NaN); any NaN gives
        // NaN; Math.Max/Min order +0 above -0. Two arguments (the common call) take no array.
        static double Pick(double x, double y, bool max) => double.IsNaN(x) || double.IsNaN(y) ? double.NaN : max ? Math.Max(x, y) : Math.Min(x, y);
        static object Fold(object[] a, bool max)
        {
            if (a.Length == 0) return Rt.Num(max ? double.NegativeInfinity : double.PositiveInfinity);
            double r = Rt.ToNumber(a[0]);
            for (int i = 1; i < a.Length; i++) r = Pick(r, Rt.ToNumber(a[i]), max);
            return Rt.Num(r);
        }
        foreach (bool max in new[] { true, false })
        {
            string n = max ? "max" : "min";
            m.Traits.Set(new Binding
            {
                Ns = Ns.Public, Local = n, Kind = BindingKind.Method,
                Method = new NativeMethod(n, (s, a) => Fold(a, max), (s, x) => Rt.Num(Rt.ToNumber(x)),
                    (s, x, y) => { double dx = Rt.ToNumber(x); return Rt.Num(Pick(dx, Rt.ToNumber(y), max)); }),
            });
        }
        Runtime.Method(m.Traits, "random", (s, a) => rt.Random.NextDouble());   // @0x142429fb0
    }

    // ---- errors -------------------------------------------------------------------------------------------------

    static void InstallErrors(Runtime rt)
    {
        var err = rt.ErrorClass = rt.NewNativeClass("Error", rt.ObjectClass, null, true);
        err.IsErrorClass = true;
        err.InstanceTraits.AddSlot(Ns.Public, "message", 0, "", "String", false);
        err.InstanceTraits.AddSlot(Ns.Public, "name", 0, "Error", "String", false);
        var idB = err.InstanceTraits.AddSlot(Ns.Public, "__errorID", 0, Rt.Box(0), "int", false);
        err.Ctor = new NativeMethod("Error", (s, a) =>
        {
            var o = (AsObject)s;
            o.SetPublic("message", Rt.IsUndef(A(a, 0)) ? "" : Rt.ToString(a[0]));
            o.SetPublic("name", o.Class?.LocalName ?? "Error");
            o.Slots[idB.Slot] = Rt.Box(Rt.ToInt32(A(a, 1)));
            return Rt.Undef;
        });
        Runtime.Accessor(err.InstanceTraits, "errorID", s => ((AsObject)s).Slots[idB.Slot]);
        Runtime.Method(err.InstanceTraits, "getStackTrace", (s, a) => null);
        Runtime.Method(err.InstanceTraits, "toString", (s, a) => { var o = (AsObject)s; var msg = Rt.ToString(o.GetPublic("message")); return Rt.ToString(o.GetPublic("name")) + (msg.Length > 0 ? ": " + msg : ""); });
        foreach (var n in new[] { "TypeError", "ReferenceError", "ArgumentError", "RangeError", "SecurityError", "EvalError", "SyntaxError", "URIError", "VerifyError", "DefinitionError", "UninitializedError" })
            rt.NewNativeClass(n, err, null, true);
        foreach (var n in new[] { "flash.errors.IOError", "flash.errors.IllegalOperationError", "flash.errors.EOFError", "flash.errors.MemoryError", "flash.errors.ScriptTimeoutError", "flash.errors.StackOverflowError", "flash.errors.InvalidSWFError" })
            rt.NewNativeClass(n, err, null, true);
    }

    // ---- RegExp ----------------------------------------------------------------------------------------------

    static void InstallRegExp(Runtime rt)
    {
        var re = rt.NewNativeClass("RegExp", rt.ObjectClass, c => new AsRegExp(), true);
        re.Ctor = new NativeMethod("RegExp", (s, a) => { ((AsRegExp)s).Set(A(a, 0) is AsRegExp r ? r.Source : Rt.IsUndef(A(a, 0)) ? "" : Rt.ToString(a[0]), Rt.IsUndef(A(a, 1)) ? "" : Rt.ToString(a[1])); return Rt.Undef; });
        var t = re.InstanceTraits;
        Runtime.Method(t, "test", (s, a) => Rt.Box(((AsRegExp)s).Regex.IsMatch(Rt.ToString(A(a, 0)))));
        Runtime.Method(t, "exec", (s, a) =>
        {
            var r = (AsRegExp)s; var x = Rt.ToString(A(a, 0));
            int st = r.Global ? r.LastIndex : 0;
            if (st > x.Length) { r.LastIndex = 0; return null; }
            var m = r.Regex.Match(x, st);
            if (!m.Success) { r.LastIndex = 0; return null; }
            if (r.Global) r.LastIndex = m.Index + Math.Max(1, m.Length);
            return AsRegExp.MatchArray(rt, m, x);
        });
        Runtime.Accessor(t, "source", s => ((AsRegExp)s).Source);
        Runtime.Accessor(t, "global", s => Rt.Box(((AsRegExp)s).Global));
        Runtime.Accessor(t, "lastIndex", s => Rt.Box(((AsRegExp)s).LastIndex), (s, v) => ((AsRegExp)s).LastIndex = Rt.ToInt32(v));
    }

    // ---- Date --------------------------------------------------------------------------------------------------

    static void InstallDate(Runtime rt)
    {
        var dc = rt.NewNativeClass("Date", rt.ObjectClass, c => new AsDate(), true);
        dc.Ctor = new NativeMethod("Date", (s, a) =>
        {
            var d = (AsDate)s;
            if (a.Length == 0) d.Ms = rt.WallClockMs();
            else if (a.Length == 1) d.Ms = a[0] is string str && DateTime.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? AsDate.FromLocal(dt) : Rt.ToNumber(a[0]);
            else
            {
                int Y = Rt.ToInt32(a[0]), M = Rt.ToInt32(A(a, 1)), D = a.Length > 2 ? Rt.ToInt32(a[2]) : 1, h = Rt.ToInt32(A(a, 3)), mi = Rt.ToInt32(A(a, 4)), se = Rt.ToInt32(A(a, 5)), ms = Rt.ToInt32(A(a, 6));
                d.Ms = AsDate.FromLocal(new DateTime(Y, 1, 1).AddMonths(M).AddDays(D - 1).AddHours(h).AddMinutes(mi).AddSeconds(se).AddMilliseconds(ms));
            }
            return Rt.Undef;
        });
        dc.CallAsFunction = a => new AsDate { Ms = rt.WallClockMs() }.Local.ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture);
        var t = dc.InstanceTraits;
        AsDate D0(object s) => (AsDate)s;
        void G(string n, Func<DateTime, double> f, bool utc = false)
        {
            Runtime.Method(t, "get" + n, (s, a) => Rt.Num(f(utc ? D0(s).Utc : D0(s).Local)));
            var prop = char.ToLowerInvariant(n[0]) + n[1..];
            Runtime.Accessor(t, prop, s => Rt.Num(f(utc ? D0(s).Utc : D0(s).Local)));
        }
        G("FullYear", d => d.Year); G("Month", d => d.Month - 1); G("Date", d => d.Day); G("Day", d => (int)d.DayOfWeek);
        G("Hours", d => d.Hour); G("Minutes", d => d.Minute); G("Seconds", d => d.Second); G("Milliseconds", d => d.Millisecond);
        G("UTCFullYear", d => d.Year, true); G("UTCMonth", d => d.Month - 1, true); G("UTCDate", d => d.Day, true); G("UTCDay", d => (int)d.DayOfWeek, true);
        G("UTCHours", d => d.Hour, true); G("UTCMinutes", d => d.Minute, true); G("UTCSeconds", d => d.Second, true);
        Runtime.Method(t, "getTime", (s, a) => Rt.Num(D0(s).Ms));
        Runtime.Method(t, "valueOf", (s, a) => Rt.Num(D0(s).Ms));
        Runtime.Accessor(t, "time", s => Rt.Num(D0(s).Ms), (s, v) => D0(s).Ms = Rt.ToNumber(v));
        Runtime.Method(t, "setTime", (s, a) => { D0(s).Ms = Rt.ToNumber(A(a, 0)); return Rt.Num(D0(s).Ms); });
        Runtime.Method(t, "getTimezoneOffset", (s, a) => Rt.Num(-TimeZoneInfo.Local.GetUtcOffset(D0(s).Utc).TotalMinutes));
        void S(string n, Func<DateTime, object[], DateTime> f) => Runtime.Method(t, "set" + n, (s, a) => { var d = D0(s); d.Ms = AsDate.FromLocal(f(d.Local, a)); return Rt.Num(d.Ms); });
        S("FullYear", (d, a) => d.AddYears(Rt.ToInt32(A(a, 0)) - d.Year)); S("Month", (d, a) => d.AddMonths(Rt.ToInt32(A(a, 0)) - (d.Month - 1)));
        S("Date", (d, a) => d.AddDays(Rt.ToInt32(A(a, 0)) - d.Day)); S("Hours", (d, a) => d.AddHours(Rt.ToInt32(A(a, 0)) - d.Hour));
        S("Minutes", (d, a) => d.AddMinutes(Rt.ToInt32(A(a, 0)) - d.Minute)); S("Seconds", (d, a) => d.AddSeconds(Rt.ToInt32(A(a, 0)) - d.Second));
        S("Milliseconds", (d, a) => d.AddMilliseconds(Rt.ToInt32(A(a, 0)) - d.Millisecond));
        Runtime.Method(t, "toString", (s, a) => D0(s).Local.ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture));
        Runtime.Method(dc.Traits, "UTC", (s, a) => Rt.Num((new DateTime(Rt.ToInt32(A(a, 0)), 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(Rt.ToInt32(A(a, 1))).AddDays(a.Length > 2 ? Rt.ToInt32(a[2]) - 1 : 0) - DateTime.UnixEpoch).TotalMilliseconds));
    }

    // ---- globals -------------------------------------------------------------------------------------------------

    static void InstallGlobals(Runtime rt)
    {
        rt.DefineGlobal("NaN", double.NaN); rt.DefineGlobal("Infinity", double.PositiveInfinity); rt.DefineGlobal("undefined", Rt.Undef);
        rt.Function("trace", a => { rt.Trace(string.Join(" ", a.Select(Rt.ToString))); return Rt.Undef; });
        rt.Function("isNaN", a => Rt.Box(double.IsNaN(Rt.ToNumber(A(a, 0)))));
        rt.Function("isFinite", a => Rt.Box(double.IsFinite(Rt.ToNumber(A(a, 0)))));
        rt.Function("parseFloat", a =>
        {
            var s = Rt.ToString(A(a, 0)).TrimStart();
            var m = Regex.Match(s, @"^[+-]?(Infinity|\d+\.?\d*([eE][+-]?\d+)?|\.\d+([eE][+-]?\d+)?)");
            return m.Success ? Rt.Num(m.Value.EndsWith("Infinity") ? (m.Value.StartsWith("-") ? double.NegativeInfinity : double.PositiveInfinity) : double.Parse(m.Value, CultureInfo.InvariantCulture)) : double.NaN;
        });
        rt.Function("parseInt", a =>
        {
            var s = Rt.ToString(A(a, 0)).Trim(); int radix = Rt.ToInt32(A(a, 1));
            bool neg = s.StartsWith("-"); if (s.StartsWith("-") || s.StartsWith("+")) s = s[1..];
            if ((radix == 0 || radix == 16) && s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) { s = s[2..]; radix = 16; }
            if (radix == 0) radix = 10;
            double v = 0; int n = 0;
            foreach (var ch in s)
            {
                int d = ch >= '0' && ch <= '9' ? ch - '0' : ch >= 'a' && ch <= 'z' ? ch - 'a' + 10 : ch >= 'A' && ch <= 'Z' ? ch - 'A' + 10 : 99;
                if (d >= radix) break;
                v = v * radix + d; n++;
            }
            return n == 0 ? double.NaN : Rt.Num(neg ? -v : v);
        });
        // no argument is "undefined", an explicit null or undefined "null" (escape @0x1424282f0, unescape @0x14242b590)
        static string Text(object[] a) => a.Length == 0 ? "undefined" : a[0] is null or Undefined ? "null" : Rt.ToString(a[0]);
        rt.Function("escape", a => UriText.Encode(Text(a), UriText.Escape));
        rt.Function("unescape", a => { UriText.Decode(Text(a), out var s); return s; });
        rt.Function("encodeURI", a => UriText.Encode(Rt.ToString(A(a, 0)), UriText.Uri));   // @0x142428140
        rt.Function("encodeURIComponent", a => UriText.Encode(Rt.ToString(A(a, 0)), UriText.UriComponent));   // @0x142428210
        // both name "decodeURI" in the error (@0x142427cf0, @0x142427e00)
        Func<object[], object> decode = a => UriText.Decode(Rt.ToString(A(a, 0)), out var s) ? s
            : throw rt.MakeError("URIError", "Error #1052: Invalid URI passed to decodeURI function.", 1052);
        rt.Function("decodeURI", decode);
        rt.Function("decodeURIComponent", decode);
        rt.Function("isXMLName", a => Rt.False);

        var dict = rt.NewNativeClass("flash.utils.Dictionary", rt.ObjectClass, c => new AsDictionary(), true);
        dict.Ctor = new NativeMethod("Dictionary", (s, a) => Rt.Undef);
        rt.Function("flash.utils.getQualifiedClassName", a => QualifiedName(rt, A(a, 0)));
        rt.Function("flash.utils.getQualifiedSuperclassName", a => { var c = A(a, 0) as AsClass ?? rt.ClassOf(A(a, 0)); return c?.Super == null ? null : QName(c.Super); });
        rt.Function("flash.utils.getDefinitionByName", a =>
        {
            var n = Rt.ToString(A(a, 0)).Replace("::", ".");
            var v = rt.GetGlobal(n);
            // Scaleform's getDefinitionByName gives undefined for an unknown class (no #1065 as in Flash); the movies
            // rely on it (MinimapDialogMax asks for a symbol no movie exports). Noted as a data gap, not a missing API.
            if (Rt.IsUndef(v)) rt.NoteMissing("data: definition " + n);
            return v;
        });
        rt.Function("flash.utils.getTimer", a => Rt.Box(rt.Player is { } p ? p.ASTimerMs : (int)rt.TimerMs));   // Player.ASTimerMs; no movie: the tick clock
        rt.Function("flash.utils.describeType", a => { rt.NoteMissing("flash.utils.describeType"); return null; });
        rt.Function("flash.utils.setTimeout", a => Rt.Box(rt.AddTimeout(A(a, 0) as AsFunction, Rt.ToUint32(A(a, 1)), a.Length > 2 ? a[2..] : Array.Empty<object>(), false)));
        rt.Function("flash.utils.setInterval", a => Rt.Box(rt.AddTimeout(A(a, 0) as AsFunction, Rt.ToUint32(A(a, 1)), a.Length > 2 ? a[2..] : Array.Empty<object>(), true)));
        rt.Function("flash.utils.clearTimeout", a => { rt.ClearTimeout(Rt.ToInt32(A(a, 0))); return Rt.Undef; });
        rt.Function("flash.utils.clearInterval", a => { rt.ClearTimeout(Rt.ToInt32(A(a, 0))); return Rt.Undef; });
    }

    static string QName(AsClass c)
    {
        int dot = c.Name.LastIndexOf('.');
        return dot < 0 ? c.Name : c.Name[..dot] + "::" + c.Name[(dot + 1)..];
    }

    static string QualifiedName(Runtime rt, object v)
    {
        if (v == null) return "null";
        if (Rt.IsUndef(v)) return "void";
        if (v is int) return "int";
        if (v is double d) return d == Math.Truncate(d) && d >= int.MinValue && d <= int.MaxValue ? "int" : "Number";
        var c = v as AsClass ?? rt.ClassOf(v);
        return c == null ? "Object" : QName(c);
    }
}

public sealed class AsRegExp : AsObject
{
    public Regex Regex; public string Source; public bool Global; public int LastIndex;
    public AsRegExp() { }
    public AsRegExp(Runtime rt, string src, string flags) { Init(rt.GetClass("RegExp")); Set(src, flags); }
    public void Set(string src, string flags)
    {
        Source = src; Global = flags.Contains('g');
        var o = RegexOptions.ECMAScript;
        if (flags.Contains('i')) o |= RegexOptions.IgnoreCase;
        if (flags.Contains('m')) o |= RegexOptions.Multiline;
        if (flags.Contains('s') || flags.Contains('x')) o &= ~RegexOptions.ECMAScript;
        if (flags.Contains('s')) o |= RegexOptions.Singleline;
        if (flags.Contains('x')) o |= RegexOptions.IgnorePatternWhitespace;
        try { Regex = new Regex(src, o); } catch { Regex = new Regex(src, o & ~RegexOptions.ECMAScript); }
    }
    public static AsArray MatchArray(Runtime rt, Match m, string input)
    {
        var a = new AsArray(rt, m.Groups.Cast<Group>().Select(g => g.Success ? (object)g.Value : Rt.Undef));
        a.SetDynamic("index", Rt.Box(m.Index)); a.SetDynamic("input", input);
        return a;
    }
}

public sealed class AsDate : AsObject
{
    public double Ms;
    public DateTime Utc => DateTime.UnixEpoch.AddMilliseconds(double.IsNaN(Ms) ? 0 : Ms);
    public DateTime Local => Utc.ToLocalTime();
    public static double FromLocal(DateTime local) => (DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime() - DateTime.UnixEpoch).TotalMilliseconds;
    public override object ToPrimitive(bool numberHint) => numberHint ? Rt.Num(Ms) : Local.ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture);
}
