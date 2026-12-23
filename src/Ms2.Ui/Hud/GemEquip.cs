using System.Globalization;

namespace Ms2.Ui.Hud;

/// <summary>
/// A PC's worn gems (the PC's gem equipment at +0x1078, gemslot_2.cpp), as far as the chat balloon reads them: one item
/// per gem type, applied (CItemGem::vfunc_6) and removed (vfunc_7) through its gem. The chat balloon gem (type 3,
/// CGemChatBalloon, itemgem.cpp:668) sets the PC balloon's skin to its gem id; removing it sets "".
/// <para>
/// FUN_141270610 (:203, from PC::vfunc_12 at the model's load, pc.cpp:856) applies every slot; EquipByGemType (:280, from
/// OnBadgeEquip mode 0) stores the item and applies it; RemoveByGemType (:257, mode 1) removes it and clears the slot.
/// Applying (FUN_1412712e0, :370) needs the owner's CanUseItem and the field's gemSystem (CFieldDataCli m_bGemSystem);
/// removing (FUN_141271500, :385) needs neither. FUN_141270740 (:228), the gem worn for a type, needs CanUseItem only.
/// </para>
/// <para>
/// The owner's decision is PC::CanUseItem (pc.cpp:4683), ported in <see cref="PcItemUse"/>: the live field sets
/// <see cref="CanUse"/> to it with the packet record of each gem and its owner's state. A gem distilled without a record
/// (the tests) has no item state, so the default passes it. The buddy badge (type 7, CGemCharEffect) applies and removes
/// through <see cref="CharEffect"/>. The transparency gem (type 1, CGemTransparency, itemgem.cpp:300-346) hides the slots
/// its record flags (<see cref="TransparentSlots"/>), the name tag gem (type 4, CGemNametag, :701-724) gives the PC's name tag
/// its skin (<see cref="NameTag"/>) and the effect gem (type 10, CGemEffect, :843-873) keeps its effect on the PC while worn
/// (<see cref="Effects"/>).
/// </para>
/// <para>
/// The other gem types need nothing here: the damage font (2), tombstone (5) and swim (6) gems are read where they act, and
/// the base CGemBase::vfunc_6 / vfunc_7 (itemgem.cpp @0x1405a3ad0 / @0x1405a3b10, "return 1") are all the buff (8), 9, pet skin (11) and 12
/// gems have: a pet skin gem's pet id (<see cref="WornPetSkinId"/>) is only read by the owner's pet, for its name tag's offset
/// (CPet::vfunc_89, <see cref="Ms2.Ui.Items.PetActor.TagRowOffset"/>); the pet's look is the npc the server sends.
/// </para>
/// </summary>
public sealed class GemEquip
{
    /// <summary>GEM_CHATBALLOON (itemgem.h:127).</summary>
    public const int ChatBalloonType = 3;
    /// <summary>GEM_TRANSPARENCY (itemgem.h): hides the worn equipment slots its record flags.</summary>
    public const int TransparencyType = 1;
    /// <summary>GEM_NAMETAG (itemgem.h): the name tag's background skin.</summary>
    public const int NameTagType = 4;
    /// <summary>GEM_EFFECT (itemgem.h): an effect kept on the PC.</summary>
    public const int EffectType = Ms2.Ui.EffectGems.GemType;
    /// <summary>GEM_CHAREFFECT (itemgem.h): the buddy badge.</summary>
    public const int CharEffectType = Ms2.Ui.CharEffectGems.GemType;
    /// <summary>GEM_AUTOMASTERY (itemgem.h:134): auto-gathering badge (slot 9), read by StateHomemade::HasCubeInReach
    /// (statehomemade.cpp:323) and StateInteraction::CanUseObject (stateinteractdata.cpp:549).</summary>
    public const int AutoMasteryType = 9;

    /// <summary>
    /// A worn gem item: its item id and its gem's id (CGemBase m_nGemId), with the packet's item record (the CItem the
    /// client holds) when it came from one — what PC::CanUseItem reads.
    /// </summary>
    public readonly record struct Gem(int ItemId, int GemId)
    {
        /// <summary>The packet's item record (CItem::ReadFromStream); null when the gem was distilled without one.</summary>
        public Ms2.Net.Packets.EquipItem Record { get; init; }
    }

    readonly Dictionary<int, Gem> items = new();
    readonly ChatBalloonController balloons;
    readonly ChatBalloonController.Actor owner;

    /// <summary>The field's gemSystem (WorldService::GetFieldData()->m_bGemSystem).</summary>
    public Func<bool> GemSystem = () => true;
    /// <summary>
    /// PC::CanUseItem of the owner (pc.cpp:4683, ported in <see cref="PcItemUse"/>); the default passes a gem distilled
    /// without a record, which has no item state to test.
    /// </summary>
    public Func<Gem, bool> CanUse = _ => true;
    /// <summary>The owner's CGemCharEffect (type 7, itemgem.cpp:791-830); null leaves a buddy badge unapplied.</summary>
    public Ms2.Ui.CharEffectGem CharEffect;

    /// <summary>
    /// CGemNametag::vfunc_6 / vfunc_7 (itemgem.cpp @0x1405a4ed0 / @0x1405a5060): the PC's name tag entity's skin (UINameTag::Entity::FUN_141a5f040,
    /// uinametag.cpp:374) — the gem id as a decimal string, "" on removal. Null for a PC without a name tag.
    /// </summary>
    public Action<string> NameTag;

    /// <summary>The effect table of the type 10 gems (itemgemproperty_effect.xml); null leaves an effect gem unapplied.</summary>
    public Ms2.Ui.EffectGems Effects;
    /// <summary>CEffectService::FUN_1411a49c0 on the PC (PCGemEquip::FUN_141271090): the effect kept on the owner, its handle (0: none).</summary>
    public Func<string, int> SpawnEffect;
    /// <summary>CEffectService::FUN_1411a6060 (PCGemEquip::FUN_1412711e0): a kept effect stopped.</summary>
    public Action<int> StopEffect;
    /// <summary>PCGemEquip m_mapEffect: the kept effect of each worn effect gem item, by item uid.</summary>
    readonly Dictionary<long, int> effectKeys = new();

    /// <summary>Raised when <see cref="TransparentSlots"/> changed: the PC's model dresses again without them.</summary>
    public event Action TransparencyChanged;
    readonly HashSet<Ms2.Net.Packets.EquipSlot> transparent = new();
    /// <summary>
    /// The equipment slots the applied transparency gem hides (CGemTransparency::vfunc_6, itemgem.cpp:300-331: per gem slot the
    /// layer 3 constants item, PC::vfunc_127, over the slot when the gem's flag for it is set, taken off again, vfunc_128, when
    /// not; the 3D look leaves a hidden slot out). Empty without an applied gem.
    /// </summary>
    public IReadOnlyCollection<Ms2.Net.Packets.EquipSlot> TransparentSlots => transparent;

    /// <summary>
    /// FUN_1405a46d0 (itemgem.cpp:349-370): the equipment slot of a transparency gem's slot index 0-9 (the order of the setting
    /// window's boxes, <see cref="GemSettingDialogController.Boxes"/>); null for an index past them.
    /// </summary>
    public static Ms2.Net.Packets.EquipSlot? SlotOf(int index) => index switch
    {
        0 => Ms2.Net.Packets.EquipSlot.CP, 1 => Ms2.Net.Packets.EquipSlot.EY, 2 => Ms2.Net.Packets.EquipSlot.CL,
        3 => Ms2.Net.Packets.EquipSlot.PA, 4 => Ms2.Net.Packets.EquipSlot.MT, 5 => Ms2.Net.Packets.EquipSlot.EA,
        6 => Ms2.Net.Packets.EquipSlot.FH, 7 => Ms2.Net.Packets.EquipSlot.GL, 8 => Ms2.Net.Packets.EquipSlot.RI,
        9 => Ms2.Net.Packets.EquipSlot.SH, _ => null,
    };

    public GemEquip(ChatBalloonController balloons, ChatBalloonController.Actor owner)
    {
        this.balloons = balloons;
        this.owner = owner;
    }

    /// <summary>The item worn for a gem type, when any (GetItemAt of FUN_141271290's index).</summary>
    public Gem? Item(int type) => items.TryGetValue(type, out var g) ? g : null;

    /// <summary>ReadFromStream / SetItemByGemType: the worn items of a packet, stored without applying them.</summary>
    public void Set(IEnumerable<(int Type, Gem Gem)> worn)
    {
        items.Clear();
        foreach (var (type, gem) in worn)
            if (type != 0) items[type] = gem;
        Refresh();
    }

    /// <summary>FUN_141270610: every slot applied (FUN_1412712e0).</summary>
    public void ApplyAll()
    {
        foreach (var type in items.Keys.OrderBy(t => t).ToList()) ApplySlot(type);
    }

    /// <summary>EquipByGemType: the item stored at its type, then applied.</summary>
    public void Equip(int type, Gem gem)
    {
        if (type == 0) return;
        items[type] = gem;
        ApplySlot(type);
        Refresh();
    }

    /// <summary>RemoveByGemType: the type's item removed (FUN_141271500) and its slot cleared.</summary>
    public void Remove(int type)
    {
        if (!items.TryGetValue(type, out var gem)) return;
        Unapply(type, gem);
        items.Remove(type);
        Refresh();
    }

    /// <summary>FUN_141270740(type) != 0: a gem of the type is worn and usable.</summary>
    public bool Worn(int type) => items.TryGetValue(type, out var g) && CanUse(g);

    /// <summary>The worn pet skin gem's pet id (PC::GetPetSkinGem's CGemPetSkin m_nPetId, @0x14165df00; the feature test is the
    /// caller's): 0 when no usable pet skin gem is worn.</summary>
    public int WornPetSkinId() => items.TryGetValue(Ms2.Ui.Items.PetActor.PetSkinGemType, out var g) && CanUse(g) ? g.Record?.GemPetId ?? 0 : 0;

    /// <summary>FUN_141270740(type)'s gem id (CGemBase::GetGemId): 0 when no gem of the type is worn and usable.</summary>
    public int WornGemId(int type) => items.TryGetValue(type, out var g) && CanUse(g) ? g.GemId : 0;

    /// <summary>FUN_1412712e0: applied when usable and the field has the gem system.</summary>
    void ApplySlot(int type)
    {
        if (!items.TryGetValue(type, out var gem)) return;
        if (!CanUse(gem)) return;
        if (!GemSystem()) return;
        if (type == ChatBalloonType && balloons.PcBalloon(owner) is { } e)
            ChatBalloonController.SetSkin(e, ChatBalloonSkin(gem.GemId));
        if (type == CharEffectType) CharEffect?.Apply(gem.Record, gem.GemId);
        if (type == NameTagType) NameTag?.Invoke(ChatBalloonSkin(gem.GemId));
        if (type == EffectType) ApplyEffect(gem);
        if (type == TransparencyType) ApplyTransparency(gem);
    }

    /// <summary>CGemEffect::vfunc_6 (itemgem.cpp:843-855): the gem's data (null: nothing), then FUN_141271090 — a gem item whose
    /// uid already keeps an effect is left, else the data's effect is spawned on the owner and its handle kept under the uid.</summary>
    void ApplyEffect(Gem gem)
    {
        if (Effects?.Find(gem.GemId) is not { } effect || gem.Record == null || SpawnEffect == null) return;
        if (effectKeys.ContainsKey(gem.Record.Uid)) return;
        int handle = SpawnEffect(effect);
        if (handle != 0) effectKeys[gem.Record.Uid] = handle;
    }

    /// <summary>CGemEffect::vfunc_7 (:857-865), FUN_1412711e0: the effect kept for the item's uid is stopped and forgotten.</summary>
    void RemoveEffect(Gem gem)
    {
        if (gem.Record == null || !effectKeys.Remove(gem.Record.Uid, out int handle)) return;
        if (handle != 0) StopEffect?.Invoke(handle);
    }

    /// <summary>The PC's model going away: the kept effects of its effect gems stopped (their handles die with the PC's model in the
    /// client, whose effects are the model's children).</summary>
    public void ReleaseEffects()
    {
        if (effectKeys.Count == 0) return;
        foreach (var handle in effectKeys.Values) if (handle != 0) StopEffect?.Invoke(handle);
        effectKeys.Clear();
    }

    void ApplyTransparency(Gem gem)
    {
        if (ApplyTransparency(gem.Record?.GemHidden, transparent)) TransparencyChanged?.Invoke();
    }

    /// <summary>CGemTransparency::vfunc_6 (itemgem.cpp:300-331): each gem slot's equipment slot hidden when the gem's flag for
    /// it is set, shown again when not. True when the set changed.</summary>
    static bool ApplyTransparency(bool[] flags, HashSet<Ms2.Net.Packets.EquipSlot> into)
    {
        bool changed = false;
        for (int i = 0; i < 10; i++)
        {
            var slot = SlotOf(i);
            if (slot is not { } s) continue;
            bool hide = flags != null && i < flags.Length && flags[i];
            changed |= hide ? into.Add(s) : into.Remove(s);
        }
        return changed;
    }

    /// <summary>PCGemEquip::IsSlotHidden (@0x1412706f0, gemslot_2.cpp:219-225): the flag of the first worn transparency gem for a
    /// slot index (0 the cap); false without one.</summary>
    public static bool IsSlotHidden(IReadOnlyList<Ms2.Net.Packets.EquipItem> gems, int slot)
    {
        for (int i = 0; gems != null && i < gems.Count; i++)
            if (gems[i] is { GemType: TransparencyType, GemHidden: var flags })
                return flags != null && slot >= 0 && slot < flags.Length && flags[slot];
        return false;
    }

    /// <summary>
    /// The slots a character record's transparency gem hides on its window avatar: UIPCInfoDialog::FUN_14132c330
    /// (uipcinfodialog.cpp:436-446) wears each of the record's gems on the AvatarPC (PCGemEquip::EquipItem, gemslot_2.cpp:270
    /// -> EquipByGemType :280 -> FUN_1412712e0 :370, applied only when the avatar's CanUseItem passes and the field has the gem
    /// system), whose CGemTransparency::vfunc_6 hides the flagged slots. Empty when no transparency gem applies.
    /// </summary>
    public static IReadOnlyCollection<Ms2.Net.Packets.EquipSlot> TransparentSlotsOf(IReadOnlyList<Ms2.Net.Packets.EquipItem> gems,
        Func<Ms2.Net.Packets.EquipItem, bool> canUse, bool gemSystem)
    {
        HashSet<Ms2.Net.Packets.EquipSlot> slots = null;
        if (gems == null || !gemSystem) return Array.Empty<Ms2.Net.Packets.EquipSlot>();
        for (int i = 0; i < gems.Count; i++)
        {
            var g = gems[i];
            if (g == null || g.GemType != TransparencyType || canUse?.Invoke(g) == false) continue;
            ApplyTransparency(g.GemHidden, slots ??= new HashSet<Ms2.Net.Packets.EquipSlot>());
        }
        return (IReadOnlyCollection<Ms2.Net.Packets.EquipSlot>)slots ?? Array.Empty<Ms2.Net.Packets.EquipSlot>();
    }

    /// <summary>CItemGem::vfunc_7 of the type's gem.</summary>
    void Unapply(int type, Gem gem)
    {
        if (type == ChatBalloonType && balloons.PcBalloon(owner) is { } e)
            ChatBalloonController.SetSkin(e, "");
        if (type == CharEffectType) CharEffect?.Remove();
        if (type == NameTagType) NameTag?.Invoke("");
        if (type == EffectType) RemoveEffect(gem);
        if (type == TransparencyType && transparent.Count > 0) { transparent.Clear(); TransparencyChanged?.Invoke(); }
    }

    /// <summary>OnBuddyBadge kind 3 (networkservice.cpp:1196-1199): the worn type 7 gem's item, when its uid is this one, takes
    /// the couple name (CItem::SetCoupleName); the couple system keeps the name it was made with.</summary>
    public bool SetCoupleName(long itemUid, string name)
    {
        if (!items.TryGetValue(CharEffectType, out var g) || g.Record is not { } rec || rec.Uid != itemUid) return false;
        rec.CoupleName = name ?? "";
        return true;
    }

    /// <summary>FUN_1405a7e80: the gem id as a decimal string, the skin CGemChatBalloon::vfunc_6 gives the balloon.</summary>
    public static string ChatBalloonSkin(int gemId) => gemId.ToString(CultureInfo.InvariantCulture);

    /// <summary>The open's gem test (<see cref="ChatBalloonController.Actor.BalloonGem"/>) follows the worn items.</summary>
    void Refresh() => owner.BalloonGem = Worn(ChatBalloonType);
}
