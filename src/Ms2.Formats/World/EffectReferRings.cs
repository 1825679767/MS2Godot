namespace Ms2.Formats.World;

/// <summary>
/// The copies of an effect nif in play, counted per file and caster group: CNifLoadingService::Load's two maps
/// (@0x141551ea0, nifeffectparam.cpp:2376-2425, m_mapMyPool and m_mapOtherPool, a TCircleList per nif path). A nif part with a
/// myReferCount (the caster is the own PC) or an otherReferCount (any other caster, all of them together) draws at most that
/// many copies: the play past the count takes the oldest copy off its node and shows it as its own, so the older effect goes
/// at that moment. A copy that ended by itself keeps its place until its turn, so it is the last N plays that can show.
/// A play with another count for the same file empties the ring and sizes it anew (vfunc_1); the copies in it play on, uncounted.
/// The client's first load of a nif it has not cached is left out of the ring (:2394-2401); here every play counts.
/// </summary>
public sealed class EffectReferRings<T> where T : class
{
    sealed class Ring
    {
        public T[] Copies;
        public int Oldest, Count;
    }
    readonly Dictionary<string, Ring> own = new(StringComparer.Ordinal), others = new(StringComparer.Ordinal);

    Ring Of(string file, bool ownCaster, int count)
    {
        var map = ownCaster ? own : others;
        if (!map.TryGetValue(file, out var r)) map[file] = r = new Ring { Copies = new T[count] };
        else if (r.Copies.Length != count) { r.Copies = new T[count]; r.Oldest = r.Count = 0; }
        return r;
    }

    /// <summary>The copy the next play of <paramref name="file"/> takes over (<see cref="EffectPart.ReferKey"/>), out of the
    /// ring; null while the ring has room. <paramref name="count"/> is above 0.</summary>
    public T Take(string file, bool ownCaster, int count)
    {
        var r = Of(file, ownCaster, count);
        if (r.Count < count) return null;
        var old = r.Copies[r.Oldest];
        r.Copies[r.Oldest] = null;
        r.Oldest = (r.Oldest + 1) % count;
        r.Count--;
        return old;
    }

    /// <summary>The play's copy, the newest of its ring now. Call <see cref="Take"/> before it.</summary>
    public void Put(string file, bool ownCaster, int count, T copy)
    {
        var r = Of(file, ownCaster, count);
        if (r.Count == count) { r.Oldest = (r.Oldest + 1) % count; r.Count--; }
        r.Copies[(r.Oldest + r.Count) % count] = copy;
        r.Count++;
    }

    /// <summary>A copy that ended is given away: its place in the ring stays counted until its turn, but names no copy, so the
    /// play whose turn it is makes its own as for any ended copy.</summary>
    public void Forget(string file, bool ownCaster, T copy)
    {
        if (!(ownCaster ? own : others).TryGetValue(file, out var r)) return;
        int i = Array.IndexOf(r.Copies, copy);
        if (i >= 0) r.Copies[i] = null;
    }

    /// <summary>The copies counted for a file and caster group.</summary>
    public int Held(string file, bool ownCaster) => (ownCaster ? own : others).TryGetValue(file, out var r) ? r.Count : 0;

    /// <summary>No copy is counted any more (the field and its effects went).</summary>
    public void Clear() { own.Clear(); others.Clear(); }
}
