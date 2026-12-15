using Ms2.Ui.Items;

namespace Ms2.Ui;

/// <summary>
/// The placed cubes' set items and house effect (CubeMapInformationService, cubemapinformationservice_3.cpp).
/// <para>Set items. A cube whose item's housing row names a set (setItemID) that lists the item joins that set's cells
/// in its group (f440: field50 group, then set id, then the cell keys; FUN_1410be6e0, :4189-4228; an item its set does
/// not list is only logged). Each cube entity load runs every set (FUN_1410bf470, :3064-3077) once the field's cubes are
/// in (f248, the entity load handler FUN_1410cf5c0, :5700-5709). A cube's removal or replacement takes its cell out and
/// runs its set with the cell as the other one (FUN_1410bec60, :3011-3051, before the cube leaves: :2736, :2759).</para>
/// <para>A set's pass (FUN_1410bf610, :2865-2992): with any piece limited (itemCount not 0) the set is complete when the
/// sum over its items of the placed count, at most the itemCount, reaches minCount; else when the placed count does. Every
/// placed cube of the set whose entity is an Actor (FlatModel 0x48ccc02d) plays the piece's aniWork when complete, else its
/// aniIdle (PlayAnimation(.., 1.0, true)). A piece with an effect, complete: skipped while that effect already plays
/// UGCMapSetItemEffectCountLimit times (f358, the key counts, :1046-1075); else the cube's IsStatic goes false, the effect
/// starts at the entity's node named effectNode (the entity root without one) and replaces the one the cell had (f348).
/// Incomplete: the cell's effect stops. The other cell's effect stops.</para>
/// <para>House effect (FUN_1410c06b0, :5107-5135): in a field with a UGC map (f218) a placed cube (field48) of an item with
/// an install objCode (fieldB4) and iconCode 0xd that is the own account's (indoors the house owner f1c0, outdoors the plot
/// owner of its group and floor, FindCubeOwner(f138, field50, field54)) gets the common resource's TROPHY_BUFF at its
/// entity root (m_bFlag32 set, IsStatic false), replacing the one the cell had (f338). It stops with the cube (:5221-5224);
/// the field's clear stops both kinds and the counts (:5519-5530).</para>
/// </summary>
public sealed class CubeSetEffects
{
    /// <summary>What the passes do on a cube's entity (the field's cube layer).</summary>
    public interface IView
    {
        /// <summary>FlatModel::ContainsModel(0x48ccc02d): the cube's entity is an Actor.</summary>
        bool IsActor(int key);
        /// <summary>PlayAnimation(entity, sequence, 1.0, true): the sequence plays forced.</summary>
        void PlayAnimation(int key, string sequence);
        /// <summary>CEffectService::FUN_1411a49c0 at the entity's node named <paramref name="node"/> (the root for none or
        /// no such node), object 0: the kept effect's id, 0 when nothing spawned.</summary>
        int Spawn(int key, string effect, string node);
        /// <summary>CEffectService::FUN_1411a6060: a kept effect stops at once.</summary>
        void Stop(int handle);
    }

    /// <summary>The field facts the house effect reads at a cube's load: the field has a UGC map (f218 = GetUGCMap(field
    /// id), :428), the field is indoors (f208->IsIndoor), the own account (DAT_143ab2820).</summary>
    public readonly record struct HouseFacts(bool UgcMap, bool Indoor, long AccountId);

    /// <summary>The common resource key of the house effect (CommonResource +0x2a8 m_strTrophyBuff, commonresource.h:112).</summary>
    public const string HouseEffectKey = "TROPHY_BUFF";
    /// <summary>The item icon code that takes the house effect.</summary>
    public const int HouseIconCode = 0xd;

    sealed class Bucket
    {
        public int Group;
        public uint SetId;
        public UgcMapSetItemTable.Set Set;
        public bool AnyLimited;
        public readonly List<int> Keys = new();   // std::set<int>: ascending
    }

    readonly CubeCellMap cells;
    readonly UgcMapSetItemTable sets;
    readonly Func<int, uint> setItemOf;
    readonly Func<int, ItemData> itemOf;
    readonly int limit;
    readonly IView view;
    string houseEffect;

    readonly List<Bucket> buckets = new();                                         // f440, by group then set id
    readonly Dictionary<int, (Bucket Bucket, int Item)> members = new();           // a cell's set and item (the cube leaves first here)
    readonly Dictionary<int, (int Handle, string Name)> setEffects = new();        // f348
    readonly Dictionary<string, int> keyCounts = new(StringComparer.Ordinal);      // f358
    readonly Dictionary<int, int> houseEffects = new();                            // f338
    readonly Dictionary<int, int> counting = new();                                // the pass's mapCount

    /// <param name="setItemOf">GetHousing(item)->setItemID: 0 without item data, a housing row or a set.</param>
    /// <param name="itemOf">The item data (its iconCode).</param>
    /// <param name="limit">UGCMapSetItemEffectCountLimit.</param>
    /// <param name="houseEffect">The common resource's TROPHY_BUFF path; none plays without it.</param>
    public CubeSetEffects(CubeCellMap cells, UgcMapSetItemTable sets, Func<int, uint> setItemOf, Func<int, ItemData> itemOf,
        int limit, string houseEffect, IView view)
    {
        this.cells = cells;
        this.sets = sets ?? UgcMapSetItemTable.Empty;
        this.setItemOf = setItemOf;
        this.itemOf = itemOf;
        this.limit = limit;
        this.houseEffect = houseEffect;
        this.view = view;
    }

    /// <summary>The kept set effect at the cell (f348); 0 without one.</summary>
    public int SetEffectAt(int key) => setEffects.TryGetValue(key, out var e) ? e.Handle : 0;
    /// <summary>The kept house effect at the cell (f338); 0 without one.</summary>
    public int HouseEffectAt(int key) => houseEffects.TryGetValue(key, out int h) ? h : 0;
    /// <summary>GetKeyCount (f358): how many cells play the effect now.</summary>
    public int CountOf(string effect) => keyCounts.TryGetValue(effect, out int n) ? n : 0;
    /// <summary>The set (group, set id) the cell is in; false for none.</summary>
    public bool TrySetOf(int key, out int group, out uint setId)
    {
        if (members.TryGetValue(key, out var m)) { group = m.Bucket.Group; setId = m.Bucket.SetId; return true; }
        group = 0; setId = 0;
        return false;
    }

    /// <summary>
    /// A cube's entity load, the part FUN_1410cf5c0 runs for it: the house effect (FUN_1410c06b0, :5107-5135), then its set
    /// membership (FUN_1410be6e0, :5700). <paramref name="runSets"/> (f248 on: the field's cubes are in) runs every set
    /// after (FUN_1410bf470, :5708-5709).
    /// </summary>
    public void Loaded(int key, int itemId, HouseFacts facts, bool runSets)
    {
        House(key, itemId, facts);
        Join(key, itemId);
        if (runSets) RunAll();
    }

    /// <summary>
    /// A cell map change: a placed cube loads (<see cref="Loaded"/>), its sets run only outside a <see cref="CubeCellMap.Load"/>
    /// batch (f248, :5708-5709: the batch's caller runs <see cref="RunAll"/> once at <see cref="CubeCellMap.BatchLoaded"/>); a
    /// removed or replaced one leaves its set at once (FUN_1410bec60 calls FUN_1410bf610 with no f248 check, :3011-3051).
    /// </summary>
    public void Changed(CubeChange c, Func<HouseFacts> facts)
    {
        switch (c.Kind)
        {
            case CubeChangeKind.Placed:
                if (c.Item != null && c.Item.ItemId != 0) Loaded(c.Key, c.Item.ItemId, facts?.Invoke() ?? default, !cells.Loading);
                break;
            case CubeChangeKind.Removed:
            case CubeChangeKind.MapRemoved:
                Removed(c.Key);
                break;
        }
    }

    /// <summary>FUN_1410bf470: every set's pass, by group then set id.</summary>
    public void RunAll()
    {
        for (int i = 0; i < buckets.Count; i++) Pass(buckets[i], false, 0, 0);
    }

    /// <summary>A cube's removal or replacement (it already left the cell map): its house effect stops (:5221-5224), its cell
    /// leaves its set and the set runs with it as the other cell (FUN_1410bec60).</summary>
    public void Removed(int key)
    {
        if (houseEffects.Remove(key, out int h)) view.Stop(h);
        if (!members.Remove(key, out var m)) return;
        m.Bucket.Keys.Remove(key);
        Pass(m.Bucket, true, key, m.Item);
    }

    /// <summary>The field's clear (:5519-5530): every house and set effect stops, the counts and the sets go.</summary>
    public void Clear()
    {
        foreach (int h in houseEffects.Values) if (h != 0) view.Stop(h);
        houseEffects.Clear();
        foreach (var e in setEffects.Values) if (e.Handle != 0) view.Stop(e.Handle);
        setEffects.Clear();
        keyCounts.Clear();
        buckets.Clear();
        members.Clear();
    }

    void House(int key, int itemId, HouseFacts facts)
    {
        if (!facts.UgcMap || itemId == 0) return;
        if (!cells.TryTraits(key, out var t) || !t.Placed || t.ObjCode == 0) return;
        bool mine = facts.Indoor
            ? facts.AccountId == cells.Owner
            : cells.Plots.FindOwner(t.Group, t.Floor) is { } owner && owner.OwnerId == facts.AccountId;
        if (!mine || itemOf?.Invoke(itemId)?.IconCode != HouseIconCode) return;
        cells.SetStatic(key, false);
        if (string.IsNullOrEmpty(houseEffect)) return;
        // m_bFlag32 set: no effect path this port has reads it
        int effect = view.Spawn(key, houseEffect, null);
        if (effect == 0) return;
        if (houseEffects.TryGetValue(key, out int old)) view.Stop(old);
        houseEffects[key] = effect;
    }

    void Join(int key, int itemId)
    {
        if (itemId == 0) return;
        uint setId = setItemOf?.Invoke(itemId) ?? 0;
        if (setId == 0) return;
        var set = sets.Get(setId);
        if (set == null || !set.Pieces.ContainsKey((uint)itemId)) return;
        if (!cells.TryTraits(key, out var t)) return;
        var b = BucketOf(t.Group, setId, set);
        if (members.TryGetValue(key, out var was) && was.Bucket != b) was.Bucket.Keys.Remove(key);
        members[key] = (b, itemId);
        int at = b.Keys.BinarySearch(key);
        if (at < 0) b.Keys.Insert(~at, key);
    }

    Bucket BucketOf(int group, uint setId, UgcMapSetItemTable.Set set)
    {
        int i = 0;
        for (; i < buckets.Count; i++)
        {
            var b = buckets[i];
            if (b.Group == group && b.SetId == setId) return b;
            if (b.Group > group || (b.Group == group && b.SetId > setId)) break;
        }
        var n = new Bucket { Group = group, SetId = setId, Set = set };
        foreach (var p in set.Pieces.Values) if (p.Count != 0) { n.AnyLimited = true; break; }
        buckets.Insert(i, n);
        return n;
    }

    // FUN_1410bf610: the set's cells, and the other cell (if any) with the item it held
    void Pass(Bucket b, bool hasOther, int otherKey, int otherItem)
    {
        var set = b.Set;
        var keys = b.Keys;
        counting.Clear();
        int placed = 0;
        for (int i = 0; i < keys.Count; i++)
        {
            if (!cells.TryCubeItemAtKey(keys[i], out var item) || item == null) continue;
            counting[item.ItemId] = counting.TryGetValue(item.ItemId, out int n) ? n + 1 : 1;
            placed++;
        }
        long limited = 0;
        if (b.AnyLimited)
            foreach (var (itemId, have) in counting)
                if (set.Pieces.TryGetValue((uint)itemId, out var p))
                    limited += Math.Min((uint)have, p.Count);
        bool complete = b.AnyLimited ? limited >= set.MinCount : placed >= set.MinCount;

        for (int i = 0; i < keys.Count; i++)
        {
            int key = keys[i];
            if (!cells.TryCubeItemAtKey(key, out var item) || item == null) continue;
            if (!set.Pieces.TryGetValue((uint)item.ItemId, out var piece)) continue;
            if (view.IsActor(key)) view.PlayAnimation(key, complete ? piece.AniWork : piece.AniIdle);
            if (string.IsNullOrEmpty(piece.Effect)) continue;
            if (complete)
            {
                if (CountOf(piece.Effect) >= limit) continue;
                cells.SetStatic(key, false);
                int effect = view.Spawn(key, piece.Effect, piece.EffectNode);
                if (effect == 0) continue;
                if (setEffects.TryGetValue(key, out var old))
                {
                    view.Stop(old.Handle);
                    Decrement(old.Name);
                }
                setEffects[key] = (effect, piece.Effect);
                keyCounts[piece.Effect] = CountOf(piece.Effect) + 1;
            }
            else StopSetEffect(key);
        }

        if (hasOther && set.Pieces.TryGetValue((uint)otherItem, out var gone) && !string.IsNullOrEmpty(gone.Effect))
            StopSetEffect(otherKey);
    }

    void StopSetEffect(int key)
    {
        if (!setEffects.Remove(key, out var e)) return;
        view.Stop(e.Handle);
        Decrement(e.Name);
    }

    // DecrementKeyCount: never below 0
    void Decrement(string name)
    {
        if (keyCounts.TryGetValue(name, out int n) && n > 0) keyCounts[name] = n - 1;
    }
}
