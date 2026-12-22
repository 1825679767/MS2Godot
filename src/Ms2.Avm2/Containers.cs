namespace Ms2.Avm2;

/// <summary>Array (also used for Vector.&lt;T&gt;): a dense list plus dynamic properties.</summary>
public class AsArray : AsObject
{
    public readonly List<object> Items;
    public AsArray(Runtime rt, IEnumerable<object> items = null, AsClass cls = null)
    {
        Items = items == null ? new List<object>() : new List<object>(items);
        if (rt != null) Init(cls ?? rt.ArrayClass);
    }
    public AsArray() { Items = new List<object>(); }

    /// <summary>An array of <paramref name="items"/>, copied once (no slice or enumerator in between).</summary>
    public static AsArray Of(Runtime rt, ReadOnlySpan<object> items)
    {
        var a = new AsArray(items.Length, rt);
        a.Items.AddRange(items);
        return a;
    }

    AsArray(int capacity, Runtime rt)
    {
        Items = new List<object>(capacity);
        if (rt != null) Init(rt.ArrayClass);
    }
    public override bool IsDynamic => true;

    public int Length
    {
        get => Items.Count;
        set
        {
            if (value < Items.Count) { Items.RemoveRange(value, Items.Count - value); return; }
            // One resize for the whole growth (new Array(n), length = n), not one per doubling while the holes are added.
            Items.EnsureCapacity(value);
            while (Items.Count < value) Items.Add(Rt.Undef);
        }
    }

    static bool Index(object key, out int i)
    {
        switch (key)
        {
            case int x when x >= 0: i = x; return true;
            case double d when d >= 0 && d == Math.Truncate(d) && d < int.MaxValue: i = (int)d; return true;
            case uint u when u < int.MaxValue: i = (int)u; return true;
            case string s when s.Length > 0 && s.Length < 10 && s[0] >= '0' && s[0] <= '9' && (s.Length == 1 || s[0] != '0') && int.TryParse(s, out var p): i = p; return true;
        }
        i = -1; return false;
    }

    public override bool TryGetKey(object key, out object v)
    {
        if (Index(key, out var i)) { v = i < Items.Count ? Items[i] : Rt.Undef; return true; }
        v = null; return false;
    }

    public override bool TrySetKey(object key, object v)
    {
        if (!Index(key, out var i)) return false;
        if (i >= Items.Count) { if (i > 10_000_000) throw new ArgumentOutOfRangeException(nameof(key)); Length = i + 1; }
        Items[i] = v;
        return true;
    }

    public override bool TryHasKey(object key, out bool has)
    {
        if (Index(key, out var i)) { has = i < Items.Count && !Rt.IsUndef(Items[i]); return true; }
        has = false; return false;
    }

    public override bool TryDeleteKey(object key, out bool done)
    {
        if (Index(key, out var i)) { if (i < Items.Count) Items[i] = Rt.Undef; done = true; return true; }
        done = false; return false;
    }

    /// <summary>The elements at places 1 to the length, then the dynamic properties; an element's name is its index as a
    /// number (Array::GetNextDynPropIndex @0x142416100, GetDynPropName @0x142416200, sfr_as3_04.cpp:1039; Vector the same,
    /// sfr_as3_21.cpp:868).
    /// STILL-OPEN: the client gives an element set to undefined too and leaves out only a hole; a hole is an undefined
    /// element here, so both are left out.</summary>
    internal override int EnumNext(int i)
    {
        for (int j = Math.Max(i, 0); j < Items.Count; j++) if (!Rt.IsUndef(Items[j])) return j + 1;
        int d = NextDynamic(i - Items.Count);
        return d == 0 ? 0 : d + Items.Count;
    }
    internal override object EnumKey(int i) => i < 1 ? Rt.Undef : i <= Items.Count ? Rt.Box(i - 1) : base.EnumKey(i - Items.Count);
    internal override object EnumValue(int i) => i < 1 ? Rt.Undef : i <= Items.Count ? Items[i - 1] : base.EnumValue(i - Items.Count);

    public override object ToPrimitive(bool numberHint) => string.Join(",", Items.Select(x => Rt.IsNullish(x) ? "" : Rt.ToString(x)));
}

/// <summary>flash.utils.Dictionary: keys compared by identity (objects) or value (primitives).</summary>
public sealed class AsDictionary : AsObject
{
    sealed class KeyCmp : IEqualityComparer<object>
    {
        public new bool Equals(object a, object b) => a is AsObject || b is AsObject ? ReferenceEquals(a, b) : Rt.StrictEquals(Norm(a), Norm(b));
        public int GetHashCode(object o) => o is AsObject ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o) : Norm(o)?.GetHashCode() ?? 0;
        // a number key is its string (shared for small ints): 1, 1.0 and "1" are one key
        static object Norm(object o) => o switch
        {
            int i => Rt.IntString(i),
            uint u => u < int.MaxValue ? Rt.IntString((int)u) : Rt.ToString(u),
            double d => d >= 0 && d < 4096 && d == Math.Truncate(d) ? Rt.IntString((int)d) : Rt.ToString(d),
            _ => o,
        };
    }
    // a key's slot, the slots in the order the keys were added. A deleted key leaves its slot empty (a null key), so a for-in
    // that deletes meets every other key (the client walks its table's slots, sfr_as3_14.cpp:795)
    readonly Dictionary<object, int> map = new(new KeyCmp());
    readonly List<(object Key, object Value)> slots = new();
    public override bool IsDynamic => true;

    public override bool TryGetKey(object key, out object v) { v = map.TryGetValue(key ?? NullKey, out int i) ? slots[i].Value : Rt.Undef; return true; }
    public override bool TrySetKey(object key, object v)
    {
        key ??= NullKey;
        if (map.TryGetValue(key, out int i)) { slots[i] = (slots[i].Key, v); return true; }
        if (slots.Count == slots.Capacity && (slots.Count - map.Count) * 2 >= slots.Count && slots.Count > 0) CloseGaps();
        map[key] = slots.Count;
        slots.Add((key, v));
        return true;
    }
    public override bool TryHasKey(object key, out bool has) { has = map.ContainsKey(key ?? NullKey); return true; }
    public override bool TryDeleteKey(object key, out bool done)
    {
        done = map.Remove(key ?? NullKey, out int i);
        if (done) slots[i] = default;
        return true;
    }

    // a full list, half of it empty slots: the keys move together instead of the list growing
    void CloseGaps()
    {
        int n = 0;
        for (int j = 0; j < slots.Count; j++)
        {
            if (slots[j].Key == null) continue;
            slots[n] = slots[j];
            map[slots[n].Key] = n;
            n++;
        }
        slots.RemoveRange(n, slots.Count - n);
    }

    internal override int EnumNext(int i)
    {
        for (int j = Math.Max(i, 0); j < slots.Count; j++) if (slots[j].Key != null) return j + 1;
        return 0;
    }
    internal override object EnumKey(int i) => i >= 1 && i <= slots.Count ? slots[i - 1].Key ?? Rt.Undef : Rt.Undef;
    internal override object EnumValue(int i) => i >= 1 && i <= slots.Count && slots[i - 1].Key != null ? slots[i - 1].Value : Rt.Undef;
    static readonly object NullKey = "null";
}

public sealed class AsNamespace : AsObject
{
    public readonly Ns Ns;
    public AsNamespace(Runtime rt, Ns ns) { Ns = ns; Init(rt.NamespaceClass); }
    public override object ToPrimitive(bool numberHint) => Ns.Uri;
}

public sealed class AsQName : AsObject
{
    public readonly Ns Ns; public readonly string Local;
    public AsQName(Ns ns, string local) { Ns = ns; Local = local; }
}
