using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;

namespace Ms2Godot.Net;

/// <summary>
/// The item a tool state puts in a PC's hands, and the slot it shows in: StatePlayInstrument::vfunc_4 (the instrument item,
/// stateplayinstrumentdata.cpp:300-316) and StateFishing::EquipRod (the rod item, statefishingdata.cpp:464-492) both put the
/// state's own item on (PC::vfunc_127), whose model is its ItemPreset's (CItemData loads a preset's model only from the model
/// table, itemdata.cpp:377-384). Data whose tool items name no preset (itemPreset="empty", the GMS2 item files) keeps the hand
/// model in the tool's table row instead: the instrument row's equipItemId (table/instrumentinfo.xml; the KMS table parses it,
/// unit_14072bdc0_instrumenttable.cpp:55 +0x30, has it 0 on every row and vfunc_4 never reads it) and the rod row's itemCode
/// (table/fishingrod.xml). INFERRED for that data: the GMS2 client is not in the restored source; its rows are the only place
/// that data names a hand model. Shared by the field's and the preview avatar's instrument and fishing states.
/// </summary>
static class HeldTool
{
    /// <summary>The item held for the tool item <paramref name="itemId"/> whose table row names <paramref name="rowItem"/>:
    /// the item itself when it names a preset, else the row's item (0 for none).</summary>
    public static int Item(GameTables t, int itemId, int rowItem) =>
        t.Items.Get(itemId) is { ItemPreset: not 0 } ? itemId : rowItem;

    /// <summary>The slot of the first group of the held item's model (CEquipment::FUN_1411ec190 stores the item in every
    /// group's slot and shows it in the first, equipment.cpp:2174-2196): an LH-only instrument leaves the worn right hand
    /// item. RH when the item has no model group.</summary>
    public static EquipSlot Slot(GameTables t, int heldId)
    {
        if (heldId == 0 || t.Items.Get(heldId) is not { } d) return EquipSlot.RH;
        var assets = t.ItemModels.GetAssets(d.ItemPreset != 0 ? d.ItemPreset : heldId);
        foreach (var a in assets)
            if (!string.IsNullOrEmpty(a.SlotName))
                return System.Enum.TryParse<EquipSlot>(a.SlotName, true, out var s) ? s : EquipSlot.RH;
        return EquipSlot.RH;
    }

    /// <summary>The held item and its slot of an instrument item (<paramref name="equipItemId"/> its instrument row's).</summary>
    public static (int Id, EquipSlot Slot) Instrument(GameTables t, int itemId, int equipItemId)
    {
        int id = Item(t, itemId, equipItemId);
        return (id, Slot(t, id));
    }

    /// <summary>The held item and its slot of a fishing rod row.</summary>
    public static (int Id, EquipSlot Slot) Rod(GameTables t, FishingRods.Rod rod)
    {
        int id = rod == null ? 0 : Item(t, rod.Code, rod.ItemCode);
        return (id, Slot(t, id));
    }

    /// <summary>The tables the held item is read from, for a pack set (the shared ones of the string language).</summary>
    public static GameTables Tables(PackSet packs) => GameTables.Shared(packs, GameOptions.StringLanguage);
}
