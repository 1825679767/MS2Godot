namespace Ms2.Ui;

/// <summary>
/// ATL's CAtlMap&lt;unsigned, V&gt; with the default constructor (atlcoll.h, MSVC 14.16: 17 bins, load 0.75 optimal, 0.25 low, 2.25 high), only
/// as far as its iteration order shows. The hash of an integer is the integer; a new key goes to the head of bin hash % bins (SetAt of a
/// held key replaces the value where it is); after the insert, past floor(bins * 2.25) elements the map rehashes to the smallest listed prime
/// not below elements / 0.75 (PickSize), walking the old bins in order and pushing each node to the head of its new bin (so nodes that
/// shared a chain end up in the reverse order). RemoveKey (FreeNode) rehashes the same way when the element count falls below
/// floor(bins * 0.25), a threshold that only counts from 17 up (so from 83 bins); RemoveAll goes back to PickSize(0) = 17 bins.
/// GetStartPosition / GetNext walk the bins in order, each from its head.
/// </summary>
public sealed class AtlUintMap<TValue>
{
    /// <summary>s_anPrimes (atlcoll.h): the smallest prime above 2^(5+i/3).</summary>
    static readonly uint[] Primes =
    {
        17, 23, 29, 37, 41, 53, 67, 83, 103, 131, 163, 211, 257, 331, 409, 521, 647, 821, 1031, 1291, 1627, 2053, 2591, 3251, 4099,
        5167, 6521, 8209, 10331, 13007, 16411, 20663, 26017, 32771, 41299, 52021, 65537, 82571, 104033, 131101, 165161, 208067, 262147,
        330287, 416147, 524309, 660563, 832291, 1048583, 1321139, 1664543, 2097169, 2642257, 3329023, 4194319, 5284493, 6658049,
        8388617, 10568993, 13316089,
    };

    List<KeyValuePair<uint, TValue>>[] bins = NewBins(17);   // each bin head first
    int count;

    static List<KeyValuePair<uint, TValue>>[] NewBins(uint n)
    {
        var b = new List<KeyValuePair<uint, TValue>>[n];
        for (int i = 0; i < n; i++) b[i] = new();
        return b;
    }

    public int Count => count;

    public bool ContainsKey(uint key) => IndexOf(bins[key % (uint)bins.Length], key) >= 0;

    /// <summary>The value of a held key.</summary>
    public bool TryGetValue(uint key, out TValue value)
    {
        var bin = bins[key % (uint)bins.Length];
        int i = IndexOf(bin, key);
        value = i >= 0 ? bin[i].Value : default;
        return i >= 0;
    }

    /// <summary>SetAt.</summary>
    public void SetAt(uint key, TValue value)
    {
        var bin = bins[key % (uint)bins.Length];
        int i = IndexOf(bin, key);
        if (i >= 0) { bin[i] = new(key, value); return; }
        bin.Insert(0, new(key, value));
        count++;
        if (count > (int)(2.25f * bins.Length)) Rehash(PickSize(count));
    }

    /// <summary>RemoveKey: false when the key is not held.</summary>
    public bool RemoveKey(uint key)
    {
        var bin = bins[key % (uint)bins.Length];
        int i = IndexOf(bin, key);
        if (i < 0) return false;
        bin.RemoveAt(i);
        count--;
        int low = (int)(0.25f * bins.Length);
        if (low < 17) low = 0;   // UpdateRehashThresholds
        if (count < low) Rehash(PickSize(count));
        return true;
    }

    /// <summary>RemoveAll: the bins are dropped and the table starts over with PickSize(0) bins.</summary>
    public void RemoveAll()
    {
        count = 0;
        bins = NewBins(PickSize(0));
    }

    /// <summary>The bin count of the table.</summary>
    public int BinCount => bins.Length;

    /// <summary>The pairs as GetStartPosition / GetNext give them.</summary>
    public IEnumerable<KeyValuePair<uint, TValue>> InOrder()
    {
        foreach (var bin in bins)
            foreach (var kv in bin) yield return kv;
    }

    /// <summary>CAtlMap::PickSize: the smallest listed prime not below elements / 0.75 (past the table, the estimate itself).</summary>
    internal static uint PickSize(int elements)
    {
        uint estimate = (uint)(elements / 0.75f);
        foreach (uint p in Primes) if (estimate <= p) return p;
        return estimate;
    }

    void Rehash(uint next)
    {
        if (next == bins.Length) return;
        var nb = NewBins(next);
        foreach (var bin in bins)
            foreach (var kv in bin) nb[kv.Key % next].Insert(0, kv);
        bins = nb;
    }

    static int IndexOf(List<KeyValuePair<uint, TValue>> bin, uint key)
    {
        for (int i = 0; i < bin.Count; i++) if (bin[i].Key == key) return i;
        return -1;
    }
}
