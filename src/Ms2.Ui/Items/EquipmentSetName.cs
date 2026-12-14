namespace Ms2.Ui.Items;

/// <summary>
/// CEquipment's set name (m_strSetName, GetSetName @0x1411eabd0, equipment.cpp:2074) and its show-effect flag (m_bHasSetName,
/// IsHasSetName @0x1411eac20, equipment.cpp:1636): the animation prefix PC::vfunc_60 (@0x141658a30, pc.cpp:1737-1749) returns
/// while the weapons are not held, and the flag vfunc_62 (pc.cpp:1766-1771) reads. Both start empty with the CEquipment
/// (a new PC) and are set by the set refresh, CEquipment::FUN_1411ec480 (@0x1411ec480, equipment.cpp:2681-2792):
/// <list type="bullet">
/// <item>Each worn, shown item of layer 0, 1 or 2 that has not expired (CItem::IsExpired, item.cpp:1303) adds its uid to
/// every set that lists its origin-or-item id (GetSetItemInfos), per layer; a slot shows an item once, in the slot of its
/// model's first group (FUN_1411ec190, equipment.cpp:2191).</item>
/// <item>Per layer and set, in set id order (std::map), the parts for 1 to the piece count (SetItemInfo::GetOptionParts
/// @0x1407ad900) give the set's effect (the last non-empty setEffect), the ground attribute and the animation prefix (the
/// last non-empty animationPrefix of all layers and sets, with that set's IsShowEffect). A set's effect goes into its layer's
/// entry; the same effect in an earlier layer's entry is dropped (FindSetEffectIndex @0x1411efb90, equipment.cpp:1698).</item>
/// <item>The name and flag are stored only when the refresh is forced or a layer's entry differs from the stored one
/// (Equipment::SetEffectInfo::FUN_1411dfcf0, equipment.cpp:520: group, effect name and the uid list); the entries are
/// stored with them (ClearSetEffects / FUN_1411efa00, FUN_1411eaa00).</item>
/// </list>
/// The refresh runs from CEquipment::FUN_1411ee930 (equipment.cpp:2097-2103) once a set item's model is loaded or taken off
/// (FUN_1411ea430 / FUN_1411ea500, equipment.cpp:1986-2010, called from equipmodel.cpp:729 and :760; a layer 3 item too) or
/// a worn item expired (equipment.cpp:3068-3071). The uid lists are compared in uid order: the client's lists follow its slot
/// map (m_slots), whose order does not change for the same slots.
/// The client refreshes on the next 500 ms equipment tick once all item models are loaded (FUN_1411ebde0,
/// equipment.cpp:2081-2093); <see cref="SetNameWatch"/> runs <see cref="RefreshIfDirty"/> on that tick, and marks an item's
/// expiry with <see cref="MarkExpired"/>.
/// The refresh also plays the set effects: per layer, an entry that changed has its effect stopped (FUN_1411efa00, the old
/// entry dropped) and the new one started (FUN_1411eaa00, CEffectService::FUN_1411a49c0 on the PC, its object kind and its
/// layer as the group); all three changing clears them all first (ClearSetEffects, equipment.cpp:1672, which also empties the
/// name, the flag and the ground attribute). The last layer's entry counts as changed while its effect has not started or has
/// ended (m_nEffect == 0, equipment.cpp:2768-2772; OnSetEffectNotice, :2118, zeroes it when the effect is removed), so the next
/// refresh plays it again. The ground attribute (<see cref="Ground"/>, PC::FUN_141670e50) is stored with the name.
/// The fitting doll (class 0x6200016, equipment.cpp:2100) never refreshes: its host does not feed this class.
/// </summary>
public sealed class EquipmentSetName
{
    /// <summary>One worn item as the refresh reads it: its origin-or-item id (CItemData::GetOriginOrItemId, itemdata.cpp:477),
    /// uid, layer (CItem::FUN_14052a170) and whether it has expired.</summary>
    public readonly record struct Piece(int SetItemId, long Uid, int Layer, bool Expired);

    const int Layers = 3;

    /// <summary>Equipment::SetEffectInfo: an effect, the layer it is on and the uids that make it (sorted), and the id the
    /// effect service gave it (m_nEffect, 0 when it did not start or has ended).</summary>
    sealed class Effect(string name, int group, long[] uids)
    {
        public readonly string Name = name;
        public readonly int Group = group;
        public readonly long[] Uids = uids;
        public int Handle;
        public bool SameAs(Effect other) => other != null && Group == other.Group && Name == other.Name && Uids.AsSpan().SequenceEqual(other.Uids);
    }

    /// <summary>The effect service as the set effects use it: CEffectService::FUN_1411a49c0 of a name on the PC (the layer is the
    /// request's mode 48), FUN_1411a6060 of its id, and whether an id is still in (what OnSetEffectNotice's removal reports).</summary>
    public sealed class EffectHost
    {
        /// <summary>The id of the effect started on the PC, 0 when none started.</summary>
        public Func<string, int, int> Start;
        public Action<int> Stop;
        /// <summary>Whether the id still plays; null: it does.</summary>
        public Func<int, bool> Alive;
    }

    /// <summary>The host the set effects start and stop through; null starts none (the effect service is off).</summary>
    public EffectHost Host;

    /// <summary>m_setEffects: three entries, none at the start (equipment.cpp:570).</summary>
    readonly Effect[] stored = new Effect[Layers];
    /// <summary>m_bSetDirty.</summary>
    bool dirty;

    /// <summary>m_strSetName.</summary>
    public string Name { get; private set; } = "";
    /// <summary>m_bHasSetName: the named set's showEffectIfItsSetItemMotion.</summary>
    public bool HasName { get; private set; }
    /// <summary>The PC's m_str960 (PCBase::FUN_141670e50): the last non-empty groundAttribute of the worn sets' parts.</summary>
    public string Ground { get; private set; } = "";

    /// <summary>The entity kind of water (PCBase m_unk_9c4 == 8): the set's ground never replaces it.</summary>
    public const int WaterKind = 8;

    /// <summary>PCBase::FUN_141671480 (@0x141671480, pcbase.cpp:2488-2500): the ground the ground effects play for, the set's
    /// ground attribute (m_str960) when it has one, the touched ground (m_str958) is not water (m_unk_9c4 != 8) and, when the
    /// set's name shows its effect (PC::vfunc_62, pc.cpp:1766), no weapon action is held (vfunc_61 == 2, pc.cpp:1752); else the
    /// touched ground.</summary>
    public static string GroundFor(string touched, string setGround, int touchedKind, bool setNameShowsEffect, bool weaponActionHeld) =>
        setGround.Length > 0 && touchedKind != WaterKind && !(setNameShowsEffect && weaponActionHeld) ? setGround : touched;

    /// <summary>The set effects that play, stopped (the PC goes: PCBase::ClearEffects).</summary>
    public void StopEffects()
    {
        for (int i = 0; i < Layers; i++) Stop(i);
    }

    /// <summary>FUN_1411efa00: the layer's effect stopped and its entry dropped.</summary>
    void Stop(int layer)
    {
        var e = stored[layer];
        if (e == null) return;
        if (e.Handle != 0) Host?.Stop?.Invoke(e.Handle);
        stored[layer] = null;
    }

    /// <summary>FUN_1411eaa00: the entry's effect started on its layer.</summary>
    void Start(Effect e)
    {
        if (e == null) return;
        e.Handle = Host?.Start?.Invoke(e.Name, e.Group) ?? 0;
        stored[e.Group] = e;
    }

    /// <summary>FUN_1411ea430 / FUN_1411ea500: a worn item's model was loaded or taken off; a set item, or one on layer 3,
    /// marks the set for the next refresh.</summary>
    public void ItemChanged(SetItemTable table, int setItemId, int layer)
    {
        if (table.HasSetItem(setItemId) || layer == 3) dirty = true;
    }

    /// <summary>A shown worn item expired: the per-frame loop marks the set dirty (FUN_1411e7660; m_bSetDirty = true,
    /// equipment.cpp:3068-3071), so the next tick refreshes without it (the refresh skips expired items, equipment.cpp:2697).</summary>
    public void MarkExpired() => dirty = true;

    /// <summary>FUN_1411ee930: the refresh when marked, which clears the mark. Returns whether it ran.</summary>
    public bool RefreshIfDirty(SetItemTable table, IEnumerable<Piece> worn)
    {
        if (!dirty) return false;
        dirty = false;
        Refresh(table, worn, false);
        return true;
    }

    /// <summary>FUN_1411ec480(bForce).</summary>
    public void Refresh(SetItemTable table, IEnumerable<Piece> worn, bool force)
    {
        var pieces = new SortedDictionary<int, List<long>>[Layers];
        for (int i = 0; i < Layers; i++) pieces[i] = new();
        foreach (var w in worn)
        {
            if (w.Layer < 0 || w.Layer >= Layers || w.Expired) continue;
            foreach (var set in table.SetsOf(w.SetItemId))
            {
                if (!pieces[w.Layer].TryGetValue(set.Id, out var uids)) pieces[w.Layer][set.Id] = uids = new();
                uids.Add(w.Uid);
            }
        }
        var effects = new Effect[Layers];
        string animation = "", ground = "";
        bool showEffect = false;
        for (int i = 0; i < Layers; i++)
            foreach (var (setId, uids) in pieces[i])
            {
                var set = table.Get(setId);
                if (set == null) continue;
                string effect = "";
                for (int n = 1; n <= uids.Count; n++)
                {
                    if (!set.Parts.TryGetValue(n, out var part)) continue;
                    if (part.SetEffect.Length > 0) effect = part.SetEffect;
                    if (part.GroundAttribute.Length > 0) ground = part.GroundAttribute;
                    if (part.AnimationPrefix.Length > 0)
                    {
                        animation = part.AnimationPrefix;
                        showEffect = table.IsShowEffect(setId);
                    }
                }
                if (effect.Length == 0) continue;
                for (int k = 0; k < Layers; k++)
                    if (effects[k] != null && effects[k].Name == effect) { effects[k] = null; break; }
                var sorted = uids.ToArray();
                Array.Sort(sorted);
                effects[i] = new Effect(effect, i, sorted);
            }
        // OnSetEffectNotice(removed): an effect that ended has no id now
        for (int i = 0; i < Layers; i++)
            if (stored[i] is { Handle: not 0 } live && Host?.Alive is { } alive && !alive(live.Handle)) live.Handle = 0;
        Span<bool> changed = stackalloc bool[Layers];
        bool any = false, all = force;
        if (force) changed.Fill(true);
        else
        {
            int last = -1;
            for (int i = 0; i < Layers; i++)
            {
                var was = stored[i];
                var now = effects[i];
                if (was == null && now == null) continue;
                changed[i] = was == null || now == null || !now.SameAs(was);
                if (now != null) last = i;
            }
            // the last entry whose effect has not started (m_nEffect == 0) counts as changed (equipment.cpp:2768-2772)
            if (last >= 0 && stored[last] is { Handle: 0 }) changed[last] = true;
            all = changed[0] && changed[1] && changed[2];
        }
        for (int i = 0; i < Layers; i++) any |= changed[i];
        if (!any) return;
        if (all)
        {
            // ClearSetEffects (equipment.cpp:1672-1681): every effect stopped, the ground attribute, flag and name emptied
            StopEffects();
            Ground = "";
            HasName = false;
            Name = "";
            for (int i = 0; i < Layers; i++) Start(effects[i]);
        }
        else
            for (int i = 0; i < Layers; i++)
            {
                if (!changed[i]) continue;
                Stop(i);
                Start(effects[i]);
            }
        Name = animation;
        HasName = showEffect;
        Ground = ground;
    }
}
