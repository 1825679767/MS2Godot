using Ms2.Net.Packets;

namespace Ms2.Ui.Items;

/// <summary>
/// CEquipment's slots (m_slots: the ctor @0x1411dfe00, equipment.cpp:534-543, makes CEquipmentSlot 0 to 19, each with an item
/// per layer) as CEquipment::FUN_1411ec190 (ApplyEquipItem @0x1411ec190, equipment.cpp:2174) fills them: a worn item goes in
/// the slot of every group of its model (FUN_141420990, itemservice.cpp:568: the group's type, 0x13 the item's own slot m_68,
/// 0 none), at its layer (CItem::FUN_14052a170). So an item whose model takes several slots answers for each of them: a
/// top-and-bottom outfit worn at CL is also the item at PA, a two-hander worn at RH is also the item at LH. An item whose model
/// has no groups takes no slot. CEquipment::GetItemAt (@0x1411e1780, :806) and PC::GetEquipBySlotKind (pc.cpp:1370) read one.
/// <see cref="WornEquipment"/> is the PC's per-slot maps instead (an item at its packet slot only).
/// </summary>
public sealed class EquipmentSlots
{
    /// <summary>The ctor's slot count (0 to 19).</summary>
    public const int SlotCount = 20;
    /// <summary>The layers a slot keeps (the PC's m_mapEquip0 / 1 / 2; layer 3, property.flag08, is never loaded).</summary>
    public const int LayerCount = 3;
    /// <summary>FUN_141420990's group type for "the item's own slot" (OH).</summary>
    public const int OwnSlotGroup = 0x13;

    readonly Item[,] items = new Item[SlotCount, LayerCount];
    /// <summary>CEquipmentSlot::m_bShown per layer: set for the slot of the item's first model group only (equipment.cpp:2191).</summary>
    readonly bool[,] shown = new bool[SlotCount, LayerCount];

    /// <summary>
    /// The record's equipment as the client applies it: each worn item (the equip list, then the variant-2 outfit list at layer
    /// 2) through <see cref="Apply"/> in list order, at its packet slot, its layer as <see cref="WornEquipment.Layers"/> gives
    /// it. Null when the record has no equipment lists.
    /// </summary>
    public static EquipmentSlots Of(PcInfo record, ItemDataTable items, ItemModelTable models) =>
        record?.Equips == null ? null : Of(record.Equips, record.Outfit2, items, models);

    /// <summary><see cref="Of(PcInfo, ItemDataTable, ItemModelTable)"/> over the equip list and the variant-2 outfit list.</summary>
    public static EquipmentSlots Of(IEnumerable<EquipItem> equips, IEnumerable<EquipItem> outfit2, ItemDataTable items, ItemModelTable models)
    {
        var s = new EquipmentSlots();
        void Add(EquipItem e, bool outfit2)
        {
            var it = Hud.InventoryController.ToItem(e, items);
            if (it?.Data == null) return;
            int layer = outfit2 ? 2 : it.Data.HasSkinType ? 1 : 0;
            s.Apply(it, (int)e.Slot, layer, models.Get(it.Data.ItemPreset)?.SlotTypes);
        }
        if (equips != null) foreach (var e in equips) if (e != null) Add(e, false);
        if (outfit2 != null) foreach (var e in outfit2) if (e != null) Add(e, true);
        return s;
    }

    /// <summary>
    /// FUN_1411ec190's loop: for each of the model's group types, the slot FUN_141420990 gives (the type itself; 0x13 the item's
    /// own slot; 0 skipped) gets the item at the layer, a later item replacing an earlier one; the slot is marked shown for the
    /// first group only (m_bShown[layer] = i == 0, equipment.cpp:2191). An 0x13 group of an
    /// item whose m_68 is 0 would take FUN_141420b30's slot (the hand pair 4 (LH) or 5 (RH), unit_141420a70.cpp); a worn record item never
    /// has m_68 0: the client sets it from the packet's slot byte before the item is worn (scenestategame.cpp:3101, :11239), so
    /// <paramref name="ownSlot"/> is always the slot and that branch is not reached.
    /// </summary>
    public void Apply(Item item, int ownSlot, int layer, IReadOnlyList<int> groupTypes)
    {
        if (item == null || groupTypes == null || layer < 0 || layer >= LayerCount) return;
        for (int i = 0; i < groupTypes.Count; i++)
        {
            int type = groupTypes[i];
            int slot = type == OwnSlotGroup ? ownSlot : type;
            if (slot <= 0 || slot >= SlotCount) continue;   // FUN_141420990's 0, and m_slots.Lookup's miss
            items[slot, layer] = item;
            shown[slot, layer] = i == 0;
        }
    }

    /// <summary>
    /// CEquipment::CollectShownItemsInLayer (@0x1411e1ce0, equipment.cpp:866-876): the item of each slot at the layer whose
    /// shown flag is set, in m_slots order (a CRBMap keyed by the slot index: 0 to 19). So each worn item once, by its first
    /// model group's slot; an item whose first group takes no slot, or whose first slot a later item took, is not in it.
    /// </summary>
    public IEnumerable<Item> ShownInLayer(int layer)
    {
        if (layer < 0 || layer >= LayerCount) yield break;
        for (int slot = 0; slot < SlotCount; slot++)
            if (items[slot, layer] is { } item && shown[slot, layer]) yield return item;
    }

    /// <summary>
    /// CEquipment::CollectShownItems (@0x1411e1b80, equipment.cpp:850-862): per slot in m_slots order, the item of each layer whose
    /// shown flag is set (the client walks 6 layers; layers 3 to 5 are never loaded here, so these are 0 to 2). A worn item
    /// answers once, by its first model group's slot.
    /// </summary>
    public IEnumerable<Item> Shown()
    {
        for (int slot = 0; slot < SlotCount; slot++)
            for (int layer = 0; layer < LayerCount; layer++)
                if (items[slot, layer] is { } item && shown[slot, layer]) yield return item;
    }

    /// <summary>
    /// CEquipment::FUN_1411e22c0 (@0x1411e22c0, equipment.cpp:936-950): per slot, the shown item of each layer from
    /// <paramref name="layer"/> down to 0.
    /// </summary>
    public IEnumerable<Item> ShownDownFrom(int layer)
    {
        for (int slot = 0; slot < SlotCount; slot++)
            for (int l = Math.Min(layer, LayerCount - 1); l >= 0; l--)
                if (items[slot, l] is { } item && shown[slot, l]) yield return item;
    }

    /// <summary>CEquipment::GetItemAt(slot, layer): the item in the slot at the layer, null when none.</summary>
    public Item At(int slot, int layer) =>
        slot >= 0 && slot < SlotCount && layer >= 0 && layer < LayerCount ? items[slot, layer] : null;

    /// <summary>The slots the model's groups take for an item at <paramref name="ownSlot"/> (FUN_141420990 per group), each once,
    /// in group order.</summary>
    public static List<int> SlotsOf(IReadOnlyList<int> groupTypes, int ownSlot)
    {
        var r = new List<int>();
        if (groupTypes == null) return r;
        foreach (int type in groupTypes)
        {
            int slot = type == OwnSlotGroup ? ownSlot : type;
            if (slot > 0 && slot < SlotCount && !r.Contains(slot)) r.Add(slot);
        }
        return r;
    }
}
