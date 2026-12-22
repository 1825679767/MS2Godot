namespace Ms2.Avm2;

public enum NsKind { Public, Internal, Protected, Explicit, Private }

/// <summary>
/// A namespace. Public, package-internal and explicit namespaces are interned by URI; every private namespace is its own
/// object. All protected namespaces are treated as one (a subclass sees its bases' protected members under its own protected
/// namespace in AVM2; folding them gives the same result for the code compilers emit).
/// </summary>
public sealed class Ns
{
    public readonly NsKind Kind;
    public readonly string Uri;
    Ns(NsKind k, string uri) { Kind = k; Uri = uri; }

    // read on every global lookup by name (each event, display object and frame script resolves its class): a hit takes no lock.
    // One table per kind, keyed by the URI alone: a string key and a class value use the runtime's shared generic code,
    // where a tuple key would make the JIT compile the whole dictionary again for it
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Ns>[] interned =
        { new(), new(), new(), new(), new() };
    public static readonly Ns Public = Get(NsKind.Public, "");
    public static readonly Ns Protected = new(NsKind.Protected, "");
    /// <summary>The AS3 namespace (http://adobe.com/AS3/2006/builtin) the compiler uses for some builtin methods.</summary>
    public static readonly Ns AS3 = Get(NsKind.Public, "http://adobe.com/AS3/2006/builtin");

    public static Ns Get(NsKind k, string uri)
    {
        if (k == NsKind.Protected) return Protected;
        if (k == NsKind.Private) return new Ns(k, uri);
        var table = interned[(int)k];
        return table.TryGetValue(uri, out var n) ? n : table.GetOrAdd(uri, new Ns(k, uri));
    }

    /// <summary>From an ABC namespace kind byte.</summary>
    public static Ns FromAbc(int kind, string name) => kind switch
    {
        0x08 or 0x16 => Get(NsKind.Public, name ?? ""),
        0x17 => Get(NsKind.Internal, name ?? ""),
        0x18 or 0x1A => Protected,
        0x19 => Get(NsKind.Explicit, name ?? ""),
        0x05 => new Ns(NsKind.Private, name ?? ""),
        _ => Get(NsKind.Public, name ?? ""),
    };

    public bool IsPublicLike => Kind == NsKind.Public && (Uri.Length == 0 || ReferenceEquals(this, AS3));

    public override string ToString() => Kind == NsKind.Public ? Uri : Kind.ToString().ToLowerInvariant() + ":" + Uri;
}

/// <summary>A resolved name for a lookup: a local name and the namespaces it may be in.</summary>
public readonly struct Name
{
    public readonly string Local;
    public readonly Ns[] Set;
    public readonly bool Attribute;
    public Name(string local, Ns[] set, bool attr = false) { Local = local; Set = set; Attribute = attr; }
    public static Name Public(string local) => new(local, PublicSet);
    public static readonly Ns[] PublicSet = { Ns.Public };
    /// <summary>Whether the set reaches public names (dynamic properties live there).</summary>
    public bool HasPublic { get { foreach (var n in Set) if (n.Kind == NsKind.Public) return true; return false; } }
    public override string ToString() => Local;
}

public enum BindingKind { Slot, Const, Method, Accessor, Class }

/// <summary>A trait of a class, a script, an activation or a class object.</summary>
public sealed class Binding
{
    public Ns Ns;
    public string Local;
    public BindingKind Kind;
    public int Slot;                // Slot/Const/Class: index into the owner's slots
    public MethodImpl Method;       // Method
    public MethodImpl Getter, Setter;
    public string TypeName;         // slot type (for coercion), qualified
    public object Default;          // slot initial value
    public Binding Clone() => (Binding)MemberwiseClone();
}

/// <summary>Traits by local name; several namespaces may share a local name.</summary>
/// <remarks>A subclass's table starts as a copy of its base's (every runtime builds the flash classes again, so a dialog
/// open copies each class's inherited traits). The copy shares the base's binding arrays: no array held by the map is ever
/// written, <see cref="Set"/> stores a new one, so a change to either table leaves the other's arrays as they were.</remarks>
public sealed class TraitTable
{
    readonly Dictionary<string, Binding[]> map;
    public int SlotCount;
    public readonly List<object> SlotDefaults;
    public readonly List<string> SlotTypes;

    public TraitTable() { map = new(); SlotDefaults = new(); SlotTypes = new(); }
    public TraitTable(TraitTable baseTable)
    {
        if (baseTable == null) { map = new(); SlotDefaults = new(); SlotTypes = new(); return; }
        map = new(baseTable.map);
        SlotCount = baseTable.SlotCount;
        SlotDefaults = new(baseTable.SlotDefaults);
        SlotTypes = new(baseTable.SlotTypes);
    }

    public IEnumerable<Binding> All => map.Values.SelectMany(x => x);

    // The answers of earlier lookups, by the name's own objects: a multiname gives the same Local and Set on every use, so a
    // repeat needs no string hash. A script that searches the display list by name asks the same few names of every child, and
    // most of a scope chain's tables only ever answer "no". An answer of null is kept too; Set drops them all.
    struct Answer { public string Local; public Ns[] Set; public Binding Binding; }
    Answer[] answers;            // a power of two long; made at the FirstAnswers-th lookup (most tables are asked once or twice)
    int asked;                   // lookups answered by Search since the array was made, or before there is one
    const int FirstAnswers = 8, MaxAnswers = 256;

    public Binding Find(in Name n)
    {
        var local = n.Local;
        if (local == null) return null;
        var kept = answers;
        if (kept != null && n.Set != null)
        {
            ref var e = ref kept[Place(local, n.Set) & (kept.Length - 1)];
            if (ReferenceEquals(e.Local, local) && ReferenceEquals(e.Set, n.Set)) return e.Binding;
        }
        return FindNew(n);
    }

    static int Place(string s, Ns[] set)
    {
        int len = s.Length;
        return len == 0 ? 0 : s[0] * 7 + s[len >> 1] * 31 + s[len - 1] * 3 + len * 5 + set.Length;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    Binding FindNew(in Name n)
    {
        var b = Search(n);
        if (n.Set == null) return b;
        if (asked < int.MaxValue) asked++;
        if (asked < FirstAnswers) return b;
        // room for the names the table is asked for: doubled while lookups keep missing the array
        if (answers == null || (asked > answers.Length * 4 && answers.Length < MaxAnswers))
        {
            answers = new Answer[answers == null ? FirstAnswers : answers.Length * 2];
            asked = FirstAnswers;
        }
        answers[Place(n.Local, n.Set) & (answers.Length - 1)] = new Answer { Local = n.Local, Set = n.Set, Binding = b };
        return b;
    }

    /// <summary>Drops the kept answers: the next lookups run <see cref="Search"/> again (the tests' comparison without them).</summary>
    internal void Forget() { answers = null; asked = 0; }

    /// <summary>The lookup itself; <see cref="Find"/> gives the same answer.</summary>
    internal Binding Search(in Name n)
    {
        if (n.Local == null || !map.TryGetValue(n.Local, out var arr)) return null;
        foreach (var b in arr)
            foreach (var ns in n.Set)
                if (ReferenceEquals(b.Ns, ns) || (b.Ns.Kind == NsKind.Public && ns.Kind == NsKind.Public && b.Ns.IsPublicLike && ns.IsPublicLike)) return b;
        // a call through an interface type names the interface's namespace ("pkg:IName"); the implementing class's public member answers it
        foreach (var ns in n.Set)
            if (ns.Kind == NsKind.Public && ns.Uri.IndexOf(':') > 0 && !ns.Uri.Contains("://"))
                foreach (var b in arr) if (b.Ns.IsPublicLike || ReferenceEquals(b.Ns, ns)) return b;
        return null;
    }

    public Binding FindPublic(string local) => Find(Name.Public(local));

    /// <summary>Any binding with this local name (used when a namespace could not be matched, e.g. natives called from code
    /// compiled against another namespace).</summary>
    public Binding FindAny(string local) => local != null && map.TryGetValue(local, out var arr) && arr.Length > 0 ? arr[0] : null;

    /// <summary>Adds or replaces (override) the binding with the same namespace and local name.</summary>
    public void Set(Binding b)
    {
        Forget();
        if (!map.TryGetValue(b.Local, out var arr)) { map[b.Local] = new[] { b }; return; }
        // a new array, never a write into the stored one: a subclass's table may share it (see the remarks)
        for (int i = 0; i < arr.Length; i++)
            if (ReferenceEquals(arr[i].Ns, b.Ns)) { var c = (Binding[])arr.Clone(); c[i] = b; map[b.Local] = c; return; }
        var a = new Binding[arr.Length + 1];
        arr.CopyTo(a, 0); a[^1] = b;
        map[b.Local] = a;
    }

    /// <summary>Adds a slot binding with a fresh or given (1-based, 0 = next) slot id.</summary>
    public Binding AddSlot(Ns ns, string local, int slotId, object def, string type, bool isConst)
    {
        int idx = slotId > 0 ? slotId - 1 : SlotCount;
        while (SlotDefaults.Count <= idx) { SlotDefaults.Add(Rt.Undef); SlotTypes.Add(null); }
        SlotDefaults[idx] = def; SlotTypes[idx] = type;
        SlotCount = Math.Max(SlotCount, idx + 1);
        var b = new Binding { Ns = ns, Local = local, Kind = isConst ? BindingKind.Const : BindingKind.Slot, Slot = idx, TypeName = type, Default = def };
        Set(b);
        return b;
    }

    /// <summary>
    /// <paramref name="slots"/> with <paramref name="value"/> in the new slot <paramref name="slot"/> of
    /// <paramref name="table"/>, for an object whose slots are added one at a time (the native globals, a native class's
    /// constants). The array grows by doubling, so it may be longer than <see cref="SlotCount"/>; a slot past the count has
    /// no binding and is never read. Earlier slots keep their values.
    /// </summary>
    public static object[] GrowSlots(object[] slots, TraitTable table, int slot, object value)
    {
        int n = table.SlotCount;
        if (n > slots.Length)
        {
            int old = slots.Length;
            Array.Resize(ref slots, Math.Max(n, Math.Max(16, old * 2)));
            for (int i = old; i < n; i++) slots[i] = i < table.SlotDefaults.Count ? table.SlotDefaults[i] : Rt.Undef;
        }
        slots[slot] = value;
        return slots;
    }

    /// <summary>A new object's slots, set to their defaults. A table of no slots gives the one shared empty array (no
    /// write can reach it; <see cref="GrowSlots"/> makes a new one).</summary>
    public object[] NewSlots()
    {
        if (SlotCount == 0) return Array.Empty<object>();
        var s = new object[SlotCount];
        for (int i = 0; i < SlotCount; i++) s[i] = i < SlotDefaults.Count ? SlotDefaults[i] : Rt.Undef;
        return s;
    }
}
