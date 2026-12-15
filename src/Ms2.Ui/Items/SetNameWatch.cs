namespace Ms2.Ui.Items;

/// <summary>
/// One CEquipment's set-name bookkeeping for a host that learns about worn items from packets: the own character and each
/// remote PC. The host fills it with the worn items (<see cref="Begin"/>, <see cref="Add"/>) at every equipment change and on
/// the 500 ms tick (CEquipment::FUN_1411ebde0 @0x1411ebde0, equipment.cpp:2081-2093), then <see cref="Commit"/>s.
/// <list type="bullet">
/// <item>An item that came, went or changed layer marks the set (FUN_1411ea430 / FUN_1411ea500 via
/// <see cref="EquipmentSetName.ItemChanged"/>, equipmodel.cpp:729 / :760).</item>
/// <item>A shown item that expired since the last commit marks it too (the per-frame loop, equipment.cpp:2950-2957 and
/// :3068-3071, <see cref="EquipmentSetName.MarkExpired"/>); the refresh then leaves it out (equipment.cpp:2697).</item>
/// </list>
/// The buffers are reused, so a commit that finds nothing changed allocates nothing. STILL-OPEN: the client waits on
/// AreAllItemsLoaded (equipment.cpp:2087) before refreshing; the port has no per-item model load, so it refreshes at the tick.
/// </summary>
public sealed class SetNameWatch
{
    EquipmentSetName set = new();
    /// <summary>The worn items the last commit saw, by uid, so a taken-off item still marks the set.</summary>
    readonly Dictionary<long, (int SetItemId, int Layer, bool Expired)> worn = new();
    readonly List<EquipmentSetName.Piece> pieces = new();
    readonly HashSet<long> seen = new();
    readonly List<long> gone = new();

    /// <summary>m_strSetName (the animation prefix while the weapons are not held).</summary>
    public string Name => set.Name;
    /// <summary>m_bHasSetName.</summary>
    public bool HasName => set.HasName;
    /// <summary>The PC's m_str960, the set's ground attribute ("" none).</summary>
    public string Ground => set.Ground;

    /// <summary>The effect service the set effects start and stop through (kept over <see cref="Reset"/>).</summary>
    public EquipmentSetName.EffectHost Effects
    {
        get => set.Host;
        set => set.Host = value;
    }

    /// <summary>The set refreshed again with the worn items the last commit saw, every effect played anew: the PC's body is a new
    /// one (the effects of the old body are gone with it).</summary>
    public void Replay(SetItemTable table) => set.Refresh(table, pieces, true);

    /// <summary>The set effects stopped and the set forgotten: the PC leaves (PCBase::ClearEffects).</summary>
    public void Release()
    {
        set.StopEffects();
        Reset();
    }

    /// <summary>A new CEquipment (a new PC): empty set name, nothing worn.</summary>
    public void Reset()
    {
        var host = set.Host;
        set.StopEffects();
        set = new() { Host = host };
        worn.Clear();
        pieces.Clear();
    }

    /// <summary>Starts a fill: the worn items are added again.</summary>
    public void Begin() => pieces.Clear();

    /// <summary>A worn item: origin-or-item id, uid, layer (0 or 1 gear and skins, 2 outfit; -1 not shown) and whether it has expired.</summary>
    public void Add(int setItemId, long uid, int layer, bool expired) => pieces.Add(new(setItemId, uid, layer, expired));

    /// <summary>A fill from a PC's worn-item lists as CEquipment::FUN_1411ec480 reads them (the own player's and every other
    /// player's): gear and skins on their worn layer (<paramref name="wornLayer"/>, -1 when unknown), the outfit tab on layer 2;
    /// the set id is the item's origin-or-item id (<paramref name="setItemIdOf"/>); expired when the expiry time has passed
    /// (CItem::IsExpired, item.cpp:1303). Indexed loops over the lists, so a fill allocates nothing.</summary>
    public void Fill(IReadOnlyList<Ms2.Net.Packets.EquipItem> equips, IReadOnlyList<Ms2.Net.Packets.EquipItem> outfit,
        Func<int, int?> wornLayer, Func<int, int> setItemIdOf, long now)
    {
        Begin();
        if (equips != null)
            for (int i = 0; i < equips.Count; i++)
            {
                var e = equips[i];
                Add(setItemIdOf(e.Id), e.Uid, wornLayer(e.Id) ?? -1, Expired(e, now));
            }
        if (outfit != null)
            for (int i = 0; i < outfit.Count; i++)
            {
                var e = outfit[i];
                Add(setItemIdOf(e.Id), e.Uid, 2, Expired(e, now));
            }
    }

    /// <summary>CItem::IsExpired (item.cpp:1303): an expiry time is set and has passed.</summary>
    public static bool Expired(Ms2.Net.Packets.EquipItem e, long now) => e.ExpiryTime > 0 && e.ExpiryTime <= now;

    /// <summary>Compares the filled items with the last commit, marks the set for each that came, went or expired, and runs the
    /// refresh when marked. Returns whether the refresh ran (the name may have changed).</summary>
    public bool Commit(SetItemTable table)
    {
        seen.Clear();
        foreach (var w in pieces)
        {
            seen.Add(w.Uid);
            bool had = worn.TryGetValue(w.Uid, out var was);
            if (had && was == (w.SetItemId, w.Layer, w.Expired)) continue;
            if (had) set.ItemChanged(table, was.SetItemId, was.Layer);
            set.ItemChanged(table, w.SetItemId, w.Layer);
            if (w.Expired && !(had && was.Expired)) set.MarkExpired();
            worn[w.Uid] = (w.SetItemId, w.Layer, w.Expired);
        }
        gone.Clear();
        foreach (var (uid, was) in worn)
            if (!seen.Contains(uid)) { set.ItemChanged(table, was.SetItemId, was.Layer); gone.Add(uid); }
        foreach (long uid in gone) worn.Remove(uid);
        return set.RefreshIfDirty(table, pieces);
    }
}
