using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Formats.Text;
namespace Ms2Godot.Net;

/// <summary>
/// What the item data says about an item, for the packet readers: which extra blocks follow the item status in
/// CItem::ReadFromStream (item.cpp:2655) and which inventory tab the item sits in (CItemData::FUN_14053e530 itemdata.cpp, the
/// getter Unk_Inventory::FUN_140a617f0 uses; RemoveItemsInCategory acts on that tab).
/// The data: itemdata/{id/100000}.xml, item/environment/property@type, @skinType, environment/ucc@mesh; table/musicscore.xml isCustomNote.
/// </summary>
public sealed class ItemKinds
{
    readonly PackSet packs;
    HashSet<int> customNotes;
    /// <summary>Whether each id prefix has an itemdata/{prefix}.xml (GMS2 keeps one file per item instead), asked once per prefix.</summary>
    readonly Dictionary<int, bool> prefixFile = new();
    readonly Ms2.Ui.Items.ItemDataTable perItem;

    /// <param name="items">The item data rows (CItemData::Load of the selected environment); the session passes the table the
    /// windows read, so the itemdata files are parsed once for both. Null makes a table of its own.</param>
    public ItemKinds(PackSet packs, Ms2.Ui.Items.ItemDataTable items = null) { this.packs = packs; perItem = items ?? new Ms2.Ui.Items.ItemDataTable(packs); }

    static XDocument Doc(PackSet p, string entry) => PackXml.Parse(p.Read("Xml", entry));

    bool NoPrefixFile(int id)
    {
        int prefix = id / 100000;
        if (!prefixFile.TryGetValue(prefix, out bool has)) prefixFile[prefix] = has = packs.Exists("Xml", $"itemdata/{prefix:000}.xml");
        return !has;
    }

    // the client loads the element of the selected environment; an item without one has no data (an empty <item id/> row).
    // GMS2 (item/<a>/<bb>/<id>.xml) gives the same CItemData::Load rows through the table's lazy index.
    (int Type, bool Skin, bool Ucc, uint SlotMax)? Row(int id) =>
        perItem.Get(id) is { StandIn: false } d ? (d.Type, d.HasSkinType, d.HasCubeTextureMesh, Math.Min(d.SlotMax, 99999u)) : null;

    bool CustomNote(int id)
    {
        if (customNotes == null)
        {
            customNotes = new();
            if (TablePath.Resolve(packs, "musicscore.xml") is { } music)   // the locale folder first (kr/ or na/), then the plain path
                foreach (var e in Doc(packs, music).Descendants("MusicScore"))
                    if (((string)e.Attribute("isCustomNote"))?.ToLowerInvariant() is "true" or "1" && int.TryParse((string)e.Attribute("id"), out int i))
                        customNotes.Add(i);
        }
        return customNotes.Contains(id);
    }

    /// <summary>CItem::ReadFromStream: ugc when the item has a cube mesh or type 0x16, gem for type 7, a custom music score for type 0xc, pet for type 0xb. Null = item not in the data.</summary>
    public ItemExtra? ExtraOf(int id)
    {
        if (Row(id) is not { } r) return null;
        var x = ItemExtra.None;
        if (r.Ucc || r.Type == 0x16) x |= ItemExtra.Ugc;
        if (r.Type == 7) x |= ItemExtra.Gem;
        // GMS2 keeps the flag in the item's own file (no itemdata/<n>.xml), KMS in musicscore.xml
        if (r.Type == 0xc && (CustomNote(id) || (NoPrefixFile(id) && perItem.Get(id) is { CustomNote: true }))) x |= ItemExtra.Music;
        if (r.Type == 0xb) x |= ItemExtra.Pet;
        return x;
    }

    /// <summary>CItemData::GetType of the item; 0 when it is not in the table.</summary>
    public int TypeOf(int id) => Row(id)?.Type ?? 0;

    /// <summary>The icon path of the item's data (KMS CItemData::GetIconPath itemdata.cpp:2070; GMS2 slotIconCustom via
    /// <see cref="Ms2.Ui.Items.ItemData.EffectiveSlotIcon"/>): null for an unknown item,
    /// the stand-in's icon for one the server named (<see cref="Ms2.Ui.Items.ItemDataTable.NoteFromServer"/>).</summary>
    public string IconPath(int id) => perItem.Get(id)?.IconPath;

    /// <summary>Whether the item id has item data (CItem::FUN_140523c40 fails without it).</summary>
    public bool Known(int id) => Row(id) != null;

    /// <summary>Whether a window can show the item: it has item data, or the server named it.</summary>
    public bool Shown(int id) => perItem.Get(id) != null;

    /// <summary>CItemData::HasMaidId (itemdata.cpp:1163): a type 6 subtype 7 item with a maid id.</summary>
    public bool HasMaidId(int id) => perItem.Get(id)?.HasMaidId == true;

    /// <summary>CItem::GetSlotMax: the max stack of an item; the largest there is for an unknown item, so its amount is the server's.</summary>
    public uint SlotMax(int id) => Row(id)?.SlotMax ?? Ms2.Ui.Items.ItemData.StandInSlotMax;

    /// <summary>CItemData::HasCubeTextureMesh (itemdata.cpp:987): the item has a UCC cube texture mesh.</summary>
    public bool HasCubeTextureMesh(int id) => Row(id)?.Ucc == true;

    bool? pieceTabOn;

    /// <summary><see cref="TabOf(int, bool)"/> in the current server dialect (stock when no server is joined).</summary>
    public int TabOf(int id) => TabOf(id, Ms2.Net.ServerDialects.Current == Ms2.Net.ServerDialect.Extended);

    /// <summary>The inventory tab of an item (CItemData::FUN_14053e530); for an unknown item, where the
    /// client says 7 (Unk_Inventory::FUN_140a61870), the likely one of its id (<see cref="ItemReader.UnlistedTab"/>).
    /// On the GMS2 data (one file per item) the GMS2 client's own rule (<see cref="Ms2.Ui.Items.ItemData.Gms2InventoryTabOf"/>) in
    /// this client's tab numbers (<see cref="Gms2InventoryTab.FromWire"/>): its survival tab (wire 14, 44 items in the GMS2 data) is
    /// <see cref="ItemBook.SurvivalTab"/>; its pet equipment tab (wire 8, the file type 17, which no GMS2 item has) is -1. With
    /// <paramref name="extendedTabs"/> (the extended server dialect) that server's client rule on top
    /// (<see cref="Ms2.Ui.Items.ItemData.Gms2ExtendedTab"/>), with its instrument and score tabs.</summary>
    public int TabOf(int id, bool extendedTabs)
    {
        if (Row(id) is not { } r) return ItemReader.UnlistedTab(id);
        if (NoPrefixFile(id) && perItem.Get(id)?.Gms2WireTab(pieceTabOn ??= Ms2.Ui.LobbyFeatures.IsEnabled(packs,
                Ms2.Ui.Items.ItemData.Gms2PieceTabFeature), extendedTabs) is int wire)
            return Gms2InventoryTab.FromWire(wire, extendedTabs);
        switch (r.Type)
        {
            case 1: return r.Skin ? 1 : 0;
            case 6: case 8: case 0xc: case 0x17: return 4;
            case 5: case 9: return 2;
            case 0xd: case 0xe: return 6;
            case 3: return 5;
            case 0xf: case 0x13: return 3;
            case 0x10: return 8;
            case 0xb: return 9;
            case 2: return 10;
            case 0x14: return 0xb;
            case 7: return 0xc;
            case 0x15: return 0xd;
            case 0x1b: return 0xe;
        }
        return 7;
    }
}
