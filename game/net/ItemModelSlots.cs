using System.Text;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
namespace Ms2Godot.Net;

/// <summary>
/// The first model slot of an item, which picks the appearance variant of an item body (hair HR, decal FD, cap CP;
/// CItemData::CreateExtraData itemdata.cpp:1430, ModelGroup types via GetFirstGroupType). CItemData loads the model of the item
/// named by its tool itemPreset, then itemmodel/{id/100000}.xml gives the slots; the first listed one is used; HR and FD pick the hair and decal layouts, a cap (type 1, subtype 0xd) the cap layout.
/// </summary>
public sealed class ItemModelSlots
{
    readonly PackSet packs;
    /// <summary>Whether each id prefix has an itemdata/{prefix}.xml (GMS2 keeps one file per item instead), asked once per prefix.</summary>
    readonly Dictionary<int, bool> prefixFile = new();
    readonly Ms2.Ui.Items.ItemDataTable perItem;

    /// <param name="items">The item data rows (CItemData::Load of the selected environment); the session passes the table the
    /// windows read, so the itemdata files are parsed once for both. Null makes a table of its own.</param>
    public ItemModelSlots(PackSet packs, Ms2.Ui.Items.ItemDataTable items = null) { this.packs = packs; perItem = items ?? new Ms2.Ui.Items.ItemDataTable(packs); }

    public EquipSlot SlotOf(int id)
    {
        // the item's row of the selected environment (KMS itemdata/{id/100000}.xml, GMS2 item/<a>/<bb>/<id>.xml): its tool
        // itemPreset and property type and subtype
        if (perItem.Get(id) is not { StandIn: false } d) return ItemReader.UnlistedSlot(id);
        var info = (Preset: d.ItemPreset, Cap: d.Type == 1 && d.Subtype == 0xd);   // GetEquipSubtype is 0 unless the type is 1
        int prefix = id / 100000;
        if (!prefixFile.TryGetValue(prefix, out bool hasPrefixFile)) prefixFile[prefix] = hasPrefixFile = packs.Exists("Xml", $"itemdata/{prefix:000}.xml");
        // no itemPreset, no model (itemdata.cpp:377); a cap is told by subtype 0xd, not by its slot (CreateExtraData itemdata.cpp:1430)
        // GMS2 item files name their model slot (<slots><slot name>). The client picks the decal appearance by its first model group type 3 (FD) and
        // the hair by type 1 (HR); a cap only by GetEquipSubtype() == 0xd, CP is never consulted (CreateExtraData itemdata.cpp:1430). Here CP stands in
        // for subtype 0xd: in the KMS data CP <-> subtype 13 one to one (2847 = 2847); the GMS2 subtypes seen are 0 and 16, so the name is what
        // tells a GMS2 cap. The FA face slot (group type 2) is no case of that switch, so leaving it unmapped is what the client does.
        // The name is matched exactly and case-sensitively (Parse_14021bdc0).
        if (!hasPrefixFile && d.FirstSlot is "HR" or "FD" or "CP")
            return d.FirstSlot switch { "HR" => EquipSlot.HR, "FD" => EquipSlot.FD, _ => EquipSlot.CP };
        if (info.Preset == 0) return info.Cap ? EquipSlot.CP : EquipSlot.Unknown;
        var slot = Ms2.Ui.Items.ItemFiles.Of(packs).ModelRow(info.Preset).Element("slots").Element("slot");
        var first = Enum.TryParse<EquipSlot>(slot["name"], true, out var s) ? s : EquipSlot.Unknown;
        if (first is EquipSlot.HR or EquipSlot.FD) return first;   // model group types 1 (hair) and 3 (decal)
        return info.Cap ? EquipSlot.CP : EquipSlot.Unknown;
    }
}
