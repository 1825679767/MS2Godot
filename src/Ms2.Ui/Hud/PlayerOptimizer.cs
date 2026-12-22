namespace Ms2.Ui.Hud;

/// <summary>
/// COptimizer's hiding of the other players (optimizer.cpp): the "optimalHide" game option's flags and their per-PC hide
/// (PC::vfunc_24's m_unk_40, read back by GameObject::vfunc_25 and COptimizer::FUN_14161ce60).
/// <list type="bullet">
/// <item>The option (FUN_14125ef90, gameoptionstruct.cpp:2360-2380, <see cref="Configure(int,bool,bool,bool,int,bool)"/>):
/// flags 0 with optimalHide 0, else 1 | 2 showParty | 4 showGuild | 8 showCustom; the limit customCount; enabled
/// hideBossBattle; mode 1 for optimalHide 1 (the effects only), else 0 (the model too).</item>
/// <item>FUN_14161cc80 (:512): the limit at least 0, enabled set, the selection cleared, SetModeAndLimit(0, 0) under the old
/// mode, the new mode, SetModeAndLimit(flags, limit). SetModeAndLimit (:839): with flag 8 and a limit
/// UpdateSelectedPlayers(true), else ApplyModeToAllPlayers(flags).</item>
/// <item>PC::vfunc_24 (pc.cpp:2708-2750, <see cref="Hide"/>): hidden unless the flags are 0, or the optimizer is enabled and
/// not suppressed, or the PC is a party member (flag 2) or guild member (flag 4) while visible; in mode 0 the model follows
/// (property 0xa0b6b179, shown again only without a hide of its own, GameObject::vfunc_23's m_unk_b0).</item>
/// <item>The suppressors (AddSuppressor :615, RemoveSuppressor :625) are the boss npcs' set of <see cref="OptimizerUpdate"/>:
/// the first boss in and the last one out call SetSuppressed (:576, <see cref="SetSuppressed"/>), which, enabled, applies the
/// flags again.</item>
/// <item>Update (:158) each frame in a loaded world: without flag 8 the preloaded players (AddPreloadPlayer :536, flags not
/// 0 or 1) take the flags; with it, while not enabled or suppressed, UpdateSelectedPlayers(false) every 0.05 s.</item>
/// <item>UpdateSelectedPlayers (:654): the party (flag 2, the local player in a party) and guild (flag 4) members in the
/// world first, new ones given the flags; with flag 8 the other PCs, by distance (Entry's operator&lt;, :871; std::list::sort
/// is stable), fill the limit past those, new ones shown (flags 0); with force every candidate takes the flags first and the
/// old selection is dropped; the old selection's rest takes the flags.</item>
/// <item>A PC added (ApplyModeToPlayer :598, pc.cpp:862): shown when selected, else the flags.</item>
/// </list>
/// The PCs of class 0x6200044, 0x6200047, 0x620005e and 0x6200016 (ApplyFlagsToPlayer :795) are never a FieldAddUser player,
/// so the world's list (<see cref="IWorld.Players"/>) is the other players only. 0 B per update past the lists' growth.
/// </summary>
public sealed class PlayerOptimizer
{
    /// <summary>One other PC: its object id and character id, distance to the local player (Entry's m_fDistance, FUN_140f4a450), and whether it is
    /// a member of the local player's party (CPartyManager::IsMemberByCharId) and guild (CGuildManager::FindMemberByName).</summary>
    public readonly record struct Pc(int Id, long CharacterId, float Distance, bool Party, bool Guild);

    /// <summary>The PCs of one pass, an array and a count (a List of the struct is a generic instance no precompiled image holds:
    /// the JIT compiled its 13 methods when the first other player came in).</summary>
    public sealed class PcList
    {
        Pc[] items = new Pc[8];
        public int Count { get; private set; }
        public ref Pc this[int i] => ref items[i];
        public void Clear() => Count = 0;
        public void Add(in Pc pc)
        {
            if (Count == items.Length)
            {
                var grown = new Pc[Count * 2];
                System.Array.Copy(items, grown, Count);
                items = grown;
            }
            items[Count++] = pc;
        }
    }

    public interface IWorld
    {
        /// <summary>WorldService::FUN_141bca2e0: a field is loaded.</summary>
        bool Loaded { get; }
        /// <summary>MyPC::IsInParty.</summary>
        bool LocalInParty { get; }
        /// <summary>The other PCs now (GetPlayerMap without the MyPC) into <paramref name="into"/>, cleared first.</summary>
        void Players(PcList into);
        /// <summary>The hide of a PC changed (PC::vfunc_24): <paramref name="hidden"/> is m_unk_40; <paramref name="model"/> is
        /// true when mode 0 makes the model follow it.</summary>
        void Applied(int id, bool hidden, bool model);
    }

    readonly IWorld world;
    public PlayerOptimizer(IWorld world) => this.world = world;

    /// <summary>preloadMode, m_nLimit, m_nEnabled, m_nSuppressed, m_nMode.</summary>
    public int Flags { get; private set; }
    public int Limit { get; private set; }
    public bool Enabled { get; private set; }
    public bool Suppressed { get; private set; }
    public int Mode { get; private set; }

    readonly Dictionary<int, bool> hidden = new();
    Dictionary<int, float> selected = new(), next = new();
    readonly HashSet<long> preload = new();   // character ids
    readonly PcList pcs = new(), candidates = new();
    readonly List<int> preferred = new();
    float updateTime;

    /// <summary>The selection (m_selected), for the checks.</summary>
    public IReadOnlyCollection<int> Selected => selected.Keys;

    /// <summary>FUN_14125ef90 from the option's values.</summary>
    public void Configure(int optimalHide, bool showParty, bool showGuild, bool showCustom, int customCount, bool hideBossBattle)
    {
        int flags = optimalHide == 0 ? 0 : 1 | (showParty ? 2 : 0) | (showGuild ? 4 : 0) | (showCustom ? 8 : 0);
        Configure(flags, customCount, hideBossBattle, optimalHide == 1 ? 1 : 0);
    }

    /// <summary>COptimizer::FUN_14161cc80.</summary>
    public void Configure(int flags, int limit, bool enabled, int mode)
    {
        if (limit < 0) limit = 0;
        Enabled = enabled;
        selected.Clear();
        SetModeAndLimit(0, 0);
        Mode = mode;
        SetModeAndLimit(flags, limit);
    }

    void SetModeAndLimit(int flags, int limit)
    {
        Limit = limit;
        Flags = flags;
        updateTime = 0;
        if (!world.Loaded) return;
        if ((flags & 8) != 0 && limit != 0) UpdateSelectedPlayers(true);
        else ApplyModeToAllPlayers(flags);
    }

    /// <summary>COptimizer::Reset (:526).</summary>
    public void Reset()
    {
        selected.Clear();
        preload.Clear();
        Suppressed = false;
    }

    /// <summary>GameObject::vfunc_25 of the PC (m_unk_40).</summary>
    public bool Hidden(int id) => hidden.TryGetValue(id, out var h) && h;

    /// <summary>COptimizer::FUN_14161ce60: the object's m_unk_40 while the flags are set and a field is loaded; 0 for any other
    /// object (GameObject::vfunc_24 sets nothing).</summary>
    public bool OptimalHidden(int id) => Flags != 0 && world.Loaded && Hidden(id);

    /// <summary>AddPreloadPlayer (:536): a character that became or stopped being a party or guild member
    /// (<see cref="Ms2.Net.Packets.PartyBook.PreloadPlayer"/>, <see cref="GuildBook.PreloadPlayer"/>); the next <see cref="Update"/> gives its PC
    /// the flags.</summary>
    public void AddPreloadPlayer(long characterId)
    {
        if (Flags != 0 && Flags != 1 && world.Loaded) preload.Add(characterId);
    }

    /// <summary>A PC left the world: RemoveSelectedPlayer (:548), and its m_unk_40 goes with it.</summary>
    public void RemovePlayer(int id)
    {
        selected.Remove(id);
        hidden.Remove(id);
    }

    /// <summary>ApplyModeToPlayer (:598) for a PC just added.</summary>
    public void PlayerAdded(in Pc pc) => Hide(pc, selected.ContainsKey(pc.Id) ? 0 : Flags);

    /// <summary>SetSuppressed (:576): m_nSuppressed, then, enabled in a loaded field, the flags applied again. AddSuppressor
    /// calls it for the first boss in and RemoveSuppressor for the last one out (<see cref="OptimizerUpdate.SuppressedChanged"/>).</summary>
    public void SetSuppressed(bool on)
    {
        Suppressed = on;
        if (Enabled && world.Loaded) ApplyModeToAllPlayers(Flags);
    }

    /// <summary>COptimizer::Update's player part.</summary>
    public void Update(float dt)
    {
        if (!world.Loaded) return;
        if ((Flags & 8) == 0)
        {
            if (preload.Count != 0)
            {
                world.Players(pcs);
                for (int i = 0; i < pcs.Count; i++) if (preload.Contains(pcs[i].CharacterId)) Hide(pcs[i], Flags);
                preload.Clear();
            }
            return;
        }
        if (!Enabled || Suppressed)
        {
            updateTime += dt;
            if (0.05f < updateTime)
            {
                updateTime = 0;
                UpdateSelectedPlayers(false);
            }
        }
        preload.Clear();
    }

    void ApplyModeToAllPlayers(int flags)
    {
        if (!world.Loaded) return;
        world.Players(pcs);
        for (int i = 0; i < pcs.Count; i++) Hide(pcs[i], flags);
    }

    void UpdateSelectedPlayers(bool force)
    {
        if (!world.Loaded) return;
        world.Players(pcs);
        next.Clear();
        preferred.Clear();
        bool party = (Flags & 2) != 0 && world.LocalInParty, guild = (Flags & 4) != 0;
        for (int i = 0; i < pcs.Count; i++)
        {
            ref readonly var pc = ref pcs[i];
            if ((party && pc.Party) || (guild && pc.Guild))
            {
                preferred.Add(pc.Id);
                if (selected.Remove(pc.Id, out var old)) next[pc.Id] = old;
                else { Hide(pc, Flags); next[pc.Id] = 0; }
            }
        }
        if ((Flags & 8) != 0)
        {
            candidates.Clear();
            for (int i = 0; i < pcs.Count; i++) if (!next.ContainsKey(pcs[i].Id)) candidates.Add(pcs[i]);
            if (force)
            {
                for (int i = 0; i < candidates.Count; i++) Hide(candidates[i], Flags);
                selected.Clear();
            }
            if (preferred.Count < Limit)
            {
                SortByDistance(candidates);
                int want = Limit - preferred.Count;
                for (int i = 0; i < candidates.Count && i < want; i++)
                {
                    ref readonly var pc = ref candidates[i];
                    if (selected.Remove(pc.Id)) next[pc.Id] = pc.Distance;
                    else { Hide(pc, 0); next[pc.Id] = 0; }
                }
            }
        }
        if (selected.Count != 0)
            for (int i = 0; i < pcs.Count; i++) if (selected.ContainsKey(pcs[i].Id)) Hide(pcs[i], Flags);
        (selected, next) = (next, selected);
        next.Clear();
    }

    /// <summary>std::list::sort by the distance: stable (an insertion sort, no allocation).</summary>
    static void SortByDistance(PcList list)
    {
        for (int i = 1; i < list.Count; i++)
        {
            var x = list[i];
            int j = i - 1;
            while (j >= 0 && x.Distance < list[j].Distance) { list[j + 1] = list[j]; j--; }
            list[j + 1] = x;
        }
    }

    /// <summary>PC::vfunc_24 (with ApplyFlagsToPlayer's MyPC skip the world's list already makes).</summary>
    void Hide(in Pc pc, int flags)
    {
        if (!world.Loaded) return;
        bool hide = true, visible = true;
        if (Enabled)
        {
            visible = Suppressed;
            if (!visible) hide = false;
        }
        if (flags == 0) { hide = false; visible = false; }
        if (visible)
        {
            if (hide && (flags & 2) != 0 && pc.Party) hide = false;
            if (hide && (flags & 4) != 0 && pc.Guild) hide = false;
        }
        hidden[pc.Id] = hide;
        world.Applied(pc.Id, hide, Mode == 0);
    }
}
