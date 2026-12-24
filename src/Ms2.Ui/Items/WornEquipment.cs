using Ms2.Ui.Skills;
using Ms2.Net.Packets;

namespace Ms2.Ui.Items;

/// <summary>
/// A player's CEquipment as a record carries it: per layer, the item at its slot. The local player's one answers the
/// inventory hover's worn-item lookup (MyPC::FUN_14152e2f0) and its "equipped" test (PC::GetEquipByUid).
/// </summary>
public sealed partial class WornEquipment
{
    readonly Dictionary<int, Item>[] layers;
    readonly Dictionary<int, bool>[] shown;

    WornEquipment(Dictionary<int, Item>[] layers, Dictionary<int, bool>[] shown) { this.layers = layers; this.shown = shown; }

    /// <summary>The record's equipment; null when the record has no equipment lists. When <paramref name="models"/> is
    /// passed, multi-slot items (two-handed weapons, suits) populate every slot they cover with m_bShown true only on their
    /// primary slot (CEquipment::PutOn, equipment.cpp:2164, :2191).</summary>
    public static WornEquipment Of(PcInfo record, ItemDataTable items, ItemModelTable models = null) =>
        LayersWithShown(record, items, models) is var (m, sh) && m != null ? new WornEquipment(m, sh) : null;

    /// <summary>
    /// The record's m_mapEquip0 / 1 / 2 (PC::vfunc_126, pc.cpp:4171): per layer, the item at its slot (CItem m_68, the
    /// packet's equip slot; FUN_140527a20's model group fallback for slot 0 is not here, such an item is left out). The layer
    /// is CItem::FUN_14052a170 (item.cpp:1629): 2 for the variant-2 outfits, else 1 with a skin type, else 0 (cash or not;
    /// property.flag08, layer 3, is never loaded: ItemProperty::Load, itemdatastruct.cpp:1122). Null when the record has no
    /// equipment lists.
    /// </summary>
    public static Dictionary<int, Item>[] Layers(PcInfo record, ItemDataTable items) =>
        LayersWithShown(record, items, null).Layers;

    static (Dictionary<int, Item>[] Layers, Dictionary<int, bool>[] Shown) LayersWithShown(PcInfo record, ItemDataTable items, ItemModelTable models)
    {
        if (record?.Equips == null) return (null, null);
        var m = new[] { new Dictionary<int, Item>(), new Dictionary<int, Item>(), new Dictionary<int, Item>() };
        var sh = new[] { new Dictionary<int, bool>(), new Dictionary<int, bool>(), new Dictionary<int, bool>() };
        void Add(EquipItem e, bool outfit2)
        {
            var it = Hud.InventoryController.ToItem(e, items);
            if (it == null || (int)e.Slot == 0) return;
            int layer = outfit2 ? 2 : it.Data.HasSkinType ? 1 : 0;
            int primary = (int)e.Slot;
            m[layer][primary] = it;
            sh[layer][primary] = true;                                              // equipment.cpp:2191 (i == 0)
            if (models == null) return;
            var slotTypes = models.Get(it.Data.ItemPreset)?.SlotTypes;
            if (slotTypes != null && slotTypes.Count > 1)
            {
                for (int i = 0; i < slotTypes.Count; i++)
                {
                    int s = slotTypes[i];
                    if (s == 0 || s == primary || m[layer].ContainsKey(s)) continue;
                    m[layer][s] = it;
                    sh[layer][s] = false;                                           // equipment.cpp:2191 (i != 0 -> m_bShown = 0)
                }
            }
        }
        foreach (var e in record.Equips) Add(e, false);
        if (record.Outfit2 != null) foreach (var e in record.Outfit2) Add(e, true);
        return (m, sh);
    }

    /// <summary>CEquipment::GetItemAt: the item at a slot of a layer, null when none.</summary>
    public Item At(int slot, int layer) =>
        layer >= 0 && layer < layers.Length && layers[layer].TryGetValue(slot, out var it) ? it : null;

    /// <summary>CEquipmentSlot::m_bShown (@0x1411e16d0, equipment.cpp:1668): whether the item at (slot, layer) is the shown
    /// primary slot (false for secondary slots of multi-slot items or empty slots).</summary>
    public bool IsSlotShown(int slot, int layer) =>
        layer >= 0 && layer < shown.Length && shown[layer].TryGetValue(slot, out bool s) && s;

    /// <summary>CEquipment::FUN_1411e1fc0(list, 2): the worn items of every layer but 2, each once (only slots with
    /// m_bShown != 0, equipment.cpp:892).</summary>
    public IEnumerable<Item> Shown()
    {
        for (int layer = 0; layer < layers.Length; layer++)
        {
            if (layer == 2) continue;
            foreach (var (slot, it) in layers[layer])
                if (IsSlotShown(slot, layer)) yield return it;
        }
    }

    /// <summary>CEquipment::CollectShownItemsInLayer(list, layer) (@0x1411e1ce0, equipment.cpp:866-876): the worn items of
    /// one layer whose per-slot m_bShown flag is set.</summary>
    public IReadOnlyCollection<Item> InLayer(int layer)
    {
        if (layer < 0 || layer >= layers.Length) return Array.Empty<Item>();
        var list = new List<Item>(layers[layer].Count);
        foreach (var (slot, it) in layers[layer])
            if (IsSlotShown(slot, layer)) list.Add(it);
        return list;
    }

    /// <summary>
    /// CEquipment::CountItemsInLayer (@0x1411e2440, equipment.cpp:952): the worn items of a layer (<see cref="Layers"/>: 0 game,
    /// 1 skin, 2 the variant-2 outfits) that are not of the customize kind (FUN_141421690, <see cref="IsCustomizeKind"/>). The
    /// client counts each slot an item fills; here an item counts once at its slot, which changes only the number, not whether
    /// it is 0 (all the closet's Save reads, uiclosetdialog.cpp:1000). 0 for a layer past 2 or without equipment lists.
    /// </summary>
    public static int CountInLayer(PcInfo record, int layer, ItemDataTable items, ItemModelTable models)
    {
        if (layer is < 0 or > 2 || Layers(record, items) is not { } m) return 0;
        int n = 0;
        foreach (var it in m[layer].Values)
            if (!IsCustomizeKind(it.Data, models)) n++;
        return n;
    }

    /// <summary>PC::GetEquipByUid (CEquipment::FindItemByUid): an item of any slot and layer has the uid.</summary>
    public bool Wears(long uid) => layers.Any(l => l.Values.Any(it => it.Uid == uid));

    /// <summary>
    /// CItemData::FUN_14053d460 (itemdata.cpp:893): a two-handed weapon, type 1 subtypes 0x32-0x38 and 0x50-0x53, or a type
    /// 0x17 item whose model has both an RH and an LH group (ItemModelData::HasGroupType).
    /// </summary>
    public static bool IsTwoHanded(ItemData d, ItemModelTable models)
    {
        if (d.Type == 1) return d.EquipSubtype is (>= 0x32 and <= 0x38) or (>= 0x50 and <= 0x53);
        return d.Type == 0x17 && models.Get(d.ItemPreset) is { } m && m.HasSlotType(5) && m.HasSlotType(4);
    }

    /// <summary>
    /// CItemData::FUN_14053d340 (itemdata.cpp:860): a one-handed weapon, type 1 subtypes 0x1e-0x22, 0x28, 0x29; any type 8;
    /// a type 0x17 item whose model has exactly one of the RH (5) and LH (4) groups.
    /// </summary>
    public static bool IsOneSlotWeapon(ItemData d, ItemModelTable models) => d.Type switch
    {
        1 => d.EquipSubtype is (>= 0x1e and <= 0x22) or 0x28 or 0x29,
        8 => true,
        0x17 => models.Get(d.ItemPreset) is { } m && m.HasSlotType(5) != m.HasSlotType(4),
        _ => false,
    };

    /// <summary>CItemData::FUN_14053d2f0 (itemdata.cpp:853): a weapon, <see cref="IsOneSlotWeapon"/> or a two-handed one.</summary>
    public static bool IsWeapon(ItemData d, ItemModelTable models) => IsOneSlotWeapon(d, models) || IsTwoHanded(d, models);

    /// <summary>
    /// CItemData::FUN_14053d510 (@0x14053d510, commonfiles/itemdata.cpp:925-934): a dual-wield OH weapon, equip subtype
    /// 0x1f (31, dagger) or 0x22 (34, thrown star).
    /// </summary>
    public static bool IsDualWieldWeapon(ItemData d) => d != null && d.EquipSubtype is 0x1f or 0x22;

    /// <summary>
    /// CEquipment::FUN_1411e1860(slot, 6, 0) (equipment.cpp:816), PC::FUN_141655e10: the item at the slot in the highest layer
    /// whose item the wearer can use (PC::CanUseItem, <paramref name="canUse"/>).
    /// </summary>
    public Item TopUsable(int slot, Func<Item, bool> canUse)
    {
        for (int layer = layers.Length - 1; layer >= 0; layer--)
            if (At(slot, layer) is { } it && canUse(it)) return it;
        return null;
    }

    /// <summary>
    /// CMagic::PlayHitEffects' worn weapon material (magicdata.cpp:1709): <see cref="ItemData.AttackMaterial"/> of
    /// <see cref="TopUsable"/>(5), the RH slot; 0 with no usable RH item.
    /// </summary>
    public int WeaponMaterial(Func<Item, bool> canUse) => TopUsable(5, canUse)?.Data.AttackMaterial ?? 0;

    /// <summary>
    /// FUN_141420a70 (unit_141420a70.cpp:25): the equip slot a right-clicked item is sent for (RequestEquipItem with slot 0).
    /// FUN_141420b30 first, 0 for no weapon: a two-handed weapon RH (5). Equip subtype 0x1f / 0x22 (FUN_14053d510): a skin
    /// item by the layer-0 hands (both worn: RH while layer 1 has no RH, else LH while layer 1 has no LH, else RH; one worn:
    /// that hand; none: 0); else by the hands of <see cref="TopUsable"/>: no RH item: RH; a two-handed RH item: RH; an RH and
    /// an LH item: RH, or LH with feature 0xda when the RH item's level (CItem m_b0, <paramref name="itemLevel"/>) is above the
    /// LH one's; only RH: LH. Other weapons 0. When 0, CItem::FUN_140526c30, m_68, as CItem::FUN_140523c40 sets it for a bag
    /// item (item.cpp:2782): 5 for subtype 0x1f / 0x22, else the model's first group type (FUN_140527a20 with m_68 0).
    /// The level is <see cref="ItemLevels.Of"/>; when either is not known the RH result stays.
    /// </summary>
    public int EquipSlotFor(Item item, ItemModelTable models, Func<int, bool> feature, Func<Item, bool> canUse, Func<Item, int?> itemLevel = null)
    {
        if (item == null) return 0;
        var d = item.Data;
        int slot = 0;
        if (IsWeapon(d, models))
        {
            if (IsTwoHanded(d, models)) slot = 5;
            else if (d.EquipSubtype is 0x1f or 0x22)
            {
                if (d.HasSkinType)
                {
                    bool rh = At(5, 0) != null, lh = At(4, 0) != null;
                    if (rh && lh) slot = At(5, 1) == null ? 5 : At(4, 1) == null ? 4 : 5;
                    else if (rh) slot = 5;
                    else if (lh) slot = 4;
                }
                else
                {
                    var lh = TopUsable(4, canUse);
                    var rh = TopUsable(5, canUse);
                    if (rh == null) slot = 5;
                    else if (IsTwoHanded(rh.Data, models)) slot = 5;
                    else if (lh != null)
                    {
                        slot = 5;
                        if (feature(0xda) && itemLevel?.Invoke(rh) is int r && itemLevel(lh) is int l && r > l) slot = 4;
                    }
                    else slot = 4;
                }
            }
        }
        if (slot != 0) return slot;
        return d.EquipSubtype is 0x1f or 0x22 ? 5 : models.Get(d.ItemPreset)?.FirstSlotType ?? 0;
    }

    /// <summary>
    /// MyPC::FUN_14152e2f0 (mypc.cpp:3888): the worn item an item is compared with, in its layer (1 for a skin item, else
    /// 0). A two-handed weapon: RH, else LH. Equip subtype 0x1f / 0x22 (CItemData::FUN_14053d510): LH while
    /// <paramref name="shiftHeld"/> (CUIService m_n128 via FUN_141adcb40), else RH. Subtype 0x16 (FUN_14053d2b0): CL, else PA.
    /// Else the slot of CItem::FUN_140527a20, the model's first group type (its m_68 is read only for subtype 0x1f / 0x22,
    /// handled above). Null when none.
    /// </summary>
    public Item ForCompare(Item item, ItemModelTable models, bool shiftHeld)
    {
        if (item == null) return null;
        var d = item.Data;
        int layer = d.HasSkinType ? 1 : 0;                                          // CItem::HasSkin
        if (IsTwoHanded(d, models)) return At(5, layer) ?? At(4, layer);
        if (d.EquipSubtype is 0x1f or 0x22) return At(shiftHeld ? 4 : 5, layer);
        if (d.EquipSubtype == 0x16) return At(8, layer) ?? At(9, layer);
        return At(models.Get(d.ItemPreset)?.FirstSlotType ?? 0, layer);             // GetModelOrEmpty: no model, no groups
    }

    /// <summary>The worn item a shop shows beside <paramref name="item"/> (FUN_141349210, unit_141347b10.cpp:393-418), in its layer:
    /// subtype 0x1f / 0x22 the right hand, with Shift the left one; else its own slot only (CItem::FUN_140527a20), without
    /// <see cref="ForCompare"/>'s second slots. The equipment has to be made with the models, so that an item is at every slot it covers.</summary>
    public Item InSlotOf(Item item, ItemModelTable models, bool shiftHeld)
    {
        if (item == null) return null;
        int slot = item.Data.EquipSubtype is 0x1f or 0x22 ? (shiftHeld ? 4 : 5) : models.Get(item.Data.ItemPreset)?.FirstSlotType ?? 0;
        return At(slot, item.Data.HasSkinType ? 1 : 0);
    }
    /// <summary>
    /// The worn items' part of CEquipment::GetAbilityTotal (equipment.cpp:740), the record's m_3b0: the m_abilities sum of
    /// CEquipment::FUN_1411e76c0 (equipment.cpp:2921). Per item of layers 0 and 1 (layer 2 only counts set items there) the
    /// wearer can use (PC::CanUseItem, <paramref name="canUse"/>) at its level (CItem::CanUseAtLevel, item.cpp:653,
    /// <see cref="ItemData.IsLevelAllowed"/>), except a suit (subtype 0x16) in PA and a two-handed weapon in LH: per special
    /// ability below 0xcf, CItemStatus::GetSpecialValue(k, 3, 5) (itemsocketsystemutil.cpp:1955), the five option groups
    /// (CItemOption::SumSpecialValue, itemoptiondata_1.cpp:104) plus the limit break's special option. An item in the slot the
    /// wearer's buffs disable (<paramref name="slotDisabled"/>: AdditionalCliList::IsItemSlotDisabled of CItem::FUN_140527a20,
    /// equipment.cpp:3005; item.cpp:1278-1283: the worn hand of a one-handed weapon of subtype 0x1f / 0x22, else the model's first
    /// slot group) adds nothing. In a PvP field (<paramref name="pvpField"/>: CFieldData::FUN_1403744a0, map type 9) the item's value is
    /// CItemStatus::FUN_14062ff70 (@0x14062ff70, itemsocketsystemutil.cpp:1893) = the five option groups only, without the limit break's
    /// special option that GetSpecialValue(k, 3, 5) adds (equipment.cpp:3018-3022). The client reads the field when it rebuilds the list.
    /// The summoned pet's item (<paramref name="pet"/>, equipment.cpp:3023-3049) adds its option groups and limit break's special
    /// option (GetSpecialValue(k, 3, 5), also in a PvP field) plus its first group's value scaled by the pet row's constant option
    /// factor per level above 1; see <see cref="PetTerm"/>. GetAbilityTotal's buff and
    /// game rule (hot time) terms are in <see cref="AbilityTotal(int, int, AdditionalBuffList, SpecialAbilityHotTimes, bool)"/>. Null when the record has no equipment lists.
    /// </summary>
    public static Dictionary<int, int> Abilities(PcInfo record, ItemDataTable items, ItemModelTable models, Func<Item, bool> canUse,
                                                 Func<int, bool> slotDisabled = null, SetItemTable setItems = null, bool pvpField = false,
                                                 PetTerm pet = default)
    {
        if (record?.Equips == null) return null;
        var sum = new Dictionary<int, int>();
        void Add(int k, int v)
        {
            if (k is < 0 or >= 0xcf || v == 0) return;
            sum[k] = (sum.TryGetValue(k, out var x) ? x : 0) + v;
        }
        AddPet(pet, Add);
        // CEquipment::FUN_1411e76c0 (equipment.cpp:2934-3051): count set pieces per (setId, setLayer) for usable
        // level-allowed worn items in layers 0 (Game -> setLayer 1) and 1 (Skin -> setLayer 2); layer 2 (Outfit2 -> setLayer 3)
        // passes bActive = false so it never adds stat/special bonuses (equipment.cpp:2980, setiteminfo_2.cpp:128).
        Dictionary<(int SetId, int SetLayer), int> setCounts = setItems != null ? new() : null;
        foreach (var e in record.Equips)
        {
            var it = Hud.InventoryController.ToItem(e, items);
            if (it == null || (int)e.Slot == 0 || !canUse(it) || !it.Data.IsLevelAllowed(record.Level)) continue;
            if (setCounts != null)
            {
                int setLayer = it.Data.HasSkinType ? 2 : 1;                                  // GetSetItemLayer(i)
                var sets = setItems.SetsOf(it.Data.OriginOrItemId);
                for (int si = 0; si < sets.Count; si++)
                {
                    var key = (sets[si].Id, setLayer);
                    setCounts[key] = (setCounts.TryGetValue(key, out int cnt) ? cnt : 0) + 1;
                }
            }
            if (slotDisabled != null && slotDisabled(ItemSlot(it.Data, e.Slot, models))) continue;
            if ((e.Slot == EquipSlot.PA && it.Data.EquipSubtype == 0x16) || (e.Slot == EquipSlot.LH && IsTwoHanded(it.Data, models)))
                continue;
            AddSpecials(e, !pvpField, Add);
        }
        // CSetItemManager::Refresh (@0x1407b0750, setiteminfo_2.cpp:225-270) + GetSpecialAbility (@0x1407b0cb0, :313)
        if (setCounts != null && setCounts.Count > 0)
        {
            foreach (var ((setId, _), count) in setCounts)
            {
                var set = setItems.Get(setId);
                if (set == null) continue;
                foreach (var part in set.Parts.Values)
                {
                    if (part.Count > count) continue;
                    foreach (var (k, v) in part.Specials) Add(k, v);
                }
            }
        }
        return sum;
    }

    /// <summary>
    /// The pet item's part of CEquipment::FUN_1411e76c0's m_abilities (equipment.cpp:3023-3049), taken while the wearer has a
    /// summoned field pet (PC::FUN_141676a10) with a pet row. <see cref="Item"/> is the PC's pet item (PCBase m_spItem11b8),
    /// <see cref="Factor"/> the row's constantOptionFactor (CPetData m_fConstantOptionFactor). No item: no term.
    /// </summary>
    public readonly record struct PetTerm(EquipItem Item, float Factor)
    {
        /// <summary>The term of a PC's pet item while its field pet exists (<paramref name="petObjectId"/> not 0, FUN_141676a10
        /// non-null) and the item's pet has a row (GetRow, equipment.cpp:3025); none otherwise.</summary>
        public static PetTerm Of(EquipItem item, int petObjectId, ItemDataTable items, PetDataTable pets)
        {
            if (item == null || petObjectId == 0 || items == null || pets == null) return default;
            int petId = items.Get(item.Id)?.PetId ?? 0;
            return pets.Find((uint)petId) is { } row ? new PetTerm(item, row.ConstantOptionFactor) : default;
        }
    }

    /// <summary>Per special ability k below 0xcf: CItemStatus::GetSpecialValue(k, 3, 5) of the pet item (the five option groups and the
    /// limit break's special option) plus floor(FUN_1406198a0(base, factor)) * (GetPetLevel() - 1) of the first group's value
    /// base (GetSpecialValue(k, 0, 0)); FUN_1406198a0(n, f) = (int)(n * (double)f + 1e-06). GetPetLevel is an unsigned short.</summary>
    static void AddPet(PetTerm pet, Action<int, int> add)
    {
        var item = pet.Item;
        if (item == null) return;
        AddSpecials(item, true, add);
        int levels = (ushort)item.PetLevel - 1;
        if (item.Options.Special.Length == 0) return;
        foreach (int k in item.Options.Special[0].Keys)
        {
            var v = ItemOptionReader.Special(item.Options, 0, k).Value;
            // a GMS2 rate grows by a whole step of the fraction, which is 0 (ItemTooltip.PetStep)
            if (v.IsSet) add(k, (v.Global ? (int)ItemTooltip.PetStep(v, false, pet.Factor) : (int)(v.Amount * (double)pet.Factor + 1e-06)) * levels * (v.HasRate ? 1000 : 1));
        }
    }

    /// <summary>CItemOption::SumSpecialValue of an item's counting groups and, when asked, its limit break's special options; a GMS2 record's
    /// rate in thousandths, as the sum's other terms are.</summary>
    static void AddSpecials(EquipItem item, bool limitBreak, Action<int, int> add)
    {
        for (int group = 0; group < item.Options.Special.Length; group++)
            if (ItemOptionReader.Counts(item.Options, group))
                foreach (int k in item.Options.Special[group].Keys) add(k, ItemOptionReader.Special(item.Options, group, k).Value.Units);
        if (limitBreak)
            foreach (int k in item.LimitBreak.Special.Keys) add(k, ItemOptionReader.LimitBreakSpecial(item, k).Units);
    }

    /// <summary>CSetItemManager::GetSpecialAbility (@0x1407b0cb0, setiteminfo_2.cpp:313): computes only the active
    /// set-item special ability totals for worn items in layers 0 and 1 (equipment.cpp:745, :2999-3004).</summary>
    public static Dictionary<int, int> SetAbilities(PcInfo record, ItemDataTable items, SetItemTable setItems, Func<Item, bool> canUse)
    {
        var sum = new Dictionary<int, int>();
        if (record?.Equips == null || setItems == null) return sum;
        var counts = new Dictionary<(int SetId, int SetLayer), int>();
        foreach (var e in record.Equips)
        {
            var it = Hud.InventoryController.ToItem(e, items);
            if (it == null || (int)e.Slot == 0 || !canUse(it) || !it.Data.IsLevelAllowed(record.Level)) continue;
            int setLayer = it.Data.HasSkinType ? 2 : 1;
            var sets = setItems.SetsOf(it.Data.OriginOrItemId);
            for (int si = 0; si < sets.Count; si++)
            {
                var key = (sets[si].Id, setLayer);
                counts[key] = (counts.TryGetValue(key, out int cnt) ? cnt : 0) + 1;
            }
        }
        foreach (var ((setId, _), count) in counts)
        {
            var set = setItems.Get(setId);
            if (set == null) continue;
            foreach (var part in set.Parts.Values)
            {
                if (part.Count > count) continue;
                foreach (var (k, v) in part.Specials)
                {
                    if (k is < 0 or >= 0xcf || v == 0) continue;
                    sum[k] = (sum.TryGetValue(k, out int cur) ? cur : 0) + v;
                }
            }
        }
        return sum;
    }

    /// <summary>CItem::FUN_140527a20 @0x140527a20 (item.cpp:1278-1283): a one-handed weapon of subtype 0x1f / 0x22 worn in a hand
    /// (m_68) gives that hand, any other item its model's first slot group (GetModelOrEmpty()->GetFirstGroupType, 0 without one).</summary>
    public static int ItemSlot(ItemData d, EquipSlot worn, ItemModelTable models) =>
        d.EquipSubtype is 0x1f or 0x22 && worn != 0 ? (int)worn : models.Get(d.ItemPreset)?.FirstSlotType ?? 0;

    /// <summary>
    /// CEquipment::GetAbilityTotal @0x1411e1160 (equipment.cpp:740-746): the worn items' <see cref="Abilities"/> (including
    /// set-item special abilities when <paramref name="setItems"/> is supplied, GetSetItems()->GetSpecialAbility) of
    /// <paramref name="type"/> plus the own buffs' <see cref="AdditionalBuffList.SpecialAbility"/>.
    /// </summary>
    public static int AbilityTotal(int type, PcInfo record, ItemDataTable items, ItemModelTable models, Func<Item, bool> canUse,
                                   AdditionalBuffList buffs, SetItemTable setItems = null)
    {
        int n = Abilities(record, items, models, canUse, null, setItems) is { } worn && worn.TryGetValue(type, out int v) ? v : 0;
        return n + (buffs?.SpecialAbility(type) ?? 0);
    }

    /// <summary>
    /// CEquipment::GetAbilityTotal @0x1411e1160 (equipment.cpp:740-746) over a kept worn+set total
    /// (<paramref name="worn"/>, taken from <see cref="Abilities"/> with <see cref="SetItemTable"/> when the equipment
    /// changes): plus the own buffs' <see cref="AdditionalBuffList.SpecialAbility"/> and the game rule's hot time sum
    /// (CGameRule::FUN_1404774a0, with the PC bang events when PC::FUN_141658f30, <paramref name="pcBang"/>). No allocation.
    /// </summary>
    public static int AbilityTotal(int worn, int type, AdditionalBuffList buffs, SpecialAbilityHotTimes rule, bool pcBang) =>
        worn + (buffs?.SpecialAbility(type) ?? 0) + (rule?.Total(type, pcBang) ?? 0);

    /// <summary>CEquipment::GetAbilityRate @0x1411e1110 (equipment.cpp:731): the ability total over 1000.</summary>
    public static float AbilityRate(int total) => total / 1000.0f;
}
