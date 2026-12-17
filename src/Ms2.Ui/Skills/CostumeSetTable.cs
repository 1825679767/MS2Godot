using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2.Ui.Skills;

/// <summary>One gender row of a &lt;costumeSet&gt; in Table/CostumeSet.xml (CostumeSet,
/// unit_140535bc0_costumesettable.cpp:193-240; GMS2 @0x140341a50).</summary>
public sealed class CostumeSet
{
    public uint SetId;
    public int Gender;
    /// <summary>m_mapTransparency: transparencySlots mapped through s_mapSlotType to Client::Constants Transparency* item ids.</summary>
    public readonly Dictionary<EquipSlot, int> TransparencySlots = new();
    /// <summary>m_mapSlotItems: slot_HR..slot_OH item ids (slots in <see cref="TransparencySlots"/> are skipped).</summary>
    public readonly Dictionary<EquipSlot, int> SlotItems = new();
}

/// <summary>
/// CostumeSetTable (Table/CostumeSet.xml, unit_140535bc0_costumesettable.cpp:98-244 @0x140535cd0/@0x1405361e0; GMS2
/// @0x140341a50): costume sets keyed by (set id, gender 0/1) with their transparency and slot item ids.
/// </summary>
public sealed class CostumeSetTable
{
    public static readonly CostumeSetTable Empty = new();

    static readonly (EquipSlot Slot, string Constant)[] TransparencyConstants =
    {
        (EquipSlot.CP, "TransparencyCP"), (EquipSlot.EY, "TransparencyEY"), (EquipSlot.CL, "TransparencyCL"),
        (EquipSlot.PA, "TransparencyPA"), (EquipSlot.MT, "TransparencyMT"), (EquipSlot.EA, "TransparencyEA"),
        (EquipSlot.FH, "TransparencyFH"), (EquipSlot.GL, "TransparencyGL"), (EquipSlot.RI, "TransparencyRI"),
        (EquipSlot.SH, "TransparencySH"),
    };

    readonly Dictionary<uint, CostumeSet>[] sets = { new(), new() };

    public static CostumeSetTable Load(PackSet packs, ClientConstants constants)
    {
        if (packs == null) return Empty;
        string path = TablePath.Resolve(packs, "costumeset.xml") ?? "table/costumeset.xml";
        if (!packs.Exists("Xml", path)) return Empty;
        return Load(GameStrings.Parse(packs.Read("Xml", path)), constants, e => FeatureElements.IsAvailable(packs, e));
    }

    public static CostumeSetTable Load(XDocument doc, ClientConstants constants, Func<XElement, bool> available = null)
    {
        var root = doc?.Root;
        if (root == null || root.Name.LocalName != "ms2") return Empty;
        var slotMap = new Dictionary<EquipSlot, int>(TransparencyConstants.Length);
        foreach (var (slot, key) in TransparencyConstants)
            slotMap[slot] = constants?.Int(key, 0) ?? 0;

        var table = new CostumeSetTable();
        foreach (var setEl in root.Elements("costumeSet"))
        {
            if (available != null && !available(setEl)) continue;
            uint setId = Xml.UInt(setEl, "id");
            foreach (var node in setEl.Elements("set"))
            {
                int gender = Xml.Int(node, "gender");
                if ((uint)gender >= 2u) continue;
                var row = new CostumeSet { SetId = setId, Gender = gender };
                string trans = (string)node.Attribute("transparencySlots") ?? "";
                if (trans.Length > 0)
                {
                    foreach (var raw in trans.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (!Enum.TryParse<EquipSlot>(raw, ignoreCase: true, out var slot) || slot == EquipSlot.SK || slot == EquipSlot.Unknown)
                            continue;
                        if (slotMap.TryGetValue(slot, out int transItemId))
                            row.TransparencySlots[slot] = transItemId;
                    }
                }
                for (int i = 0; i < 0x14; i++)
                {
                    var slot = (EquipSlot)i;
                    if (row.TransparencySlots.ContainsKey(slot)) continue;
                    int itemId = Xml.Int(node, "slot_" + slot.ToString());
                    if (itemId == 0) continue;
                    row.SlotItems[slot] = itemId;
                }
                table.sets[gender][setId] = row;
            }
        }
        return table;
    }

    /// <summary>CostumeSetTable::GetSet (@0x1405360b0, unit_140535bc0_costumesettable.cpp:148): null outside gender 0..1 or when missing.</summary>
    public CostumeSet GetSet(uint setId, int gender) =>
        (uint)gender < 2u && sets[gender].TryGetValue(setId, out var s) ? s : null;
}

/// <summary>
/// CostumeManager (client/ms2/costumemanager.cpp:36-102, Apply @0x140b1d360, Remove @0x140b1d890): applies a
/// <see cref="CostumeSet"/> from an additional effect's <see cref="AdditionalLevelData.CostumeSetId"/>
/// (AdditionalCliList::Add/Remove, additionalcli_2.cpp:203-204, :253-254) as layer-4 (Variant = 4) equipment overlays
/// above gear/outfits (layers 0-2) and below craft gear/held items (layer 5).
/// </summary>
public sealed class CostumeManager
{
    static readonly EquipItem[] None = Array.Empty<EquipItem>();

    public uint ActiveSetId { get; private set; }
    public IReadOnlyList<EquipItem> Items { get; private set; } = None;

    /// <summary>CostumeManager::FUN_140b1d360 (@0x140b1d360, costumemanager.cpp:46-86): looks up the set for the PC's
    /// gender, removes any active set, equips transparency items then slot items at Variant 4, and records the active set id.</summary>
    public bool Apply(uint costumeSetId, int gender, CostumeSetTable table, Func<int, bool> itemExists)
    {
        var row = table?.GetSet(costumeSetId, gender);
        if (row == null) return false;
        if (ActiveSetId != 0) Remove(ActiveSetId);
        var built = new List<EquipItem>(row.TransparencySlots.Count + row.SlotItems.Count);
        foreach (var (slot, itemId) in row.TransparencySlots)
        {
            if (itemId == 0 || (itemExists != null && !itemExists(itemId))) continue;
            built.Add(Piece(itemId, slot));
        }
        foreach (var (slot, itemId) in row.SlotItems)
        {
            if (itemId == 0) continue;
            if (itemExists != null && !itemExists(itemId))
            {
                Items = built.Count == 0 ? None : built;
                return built.Count > 0;
            }
            built.Add(Piece(itemId, slot));
        }
        Items = built.Count == 0 ? None : built;
        ActiveSetId = costumeSetId;
        return true;
    }

    /// <summary>CostumeManager::FUN_140b1d890 (@0x140b1d890, costumemanager.cpp:89-102): takes off the active costume set
    /// when its id matches <paramref name="costumeSetId"/>.</summary>
    public bool Remove(uint costumeSetId)
    {
        if (ActiveSetId != costumeSetId) return false;
        Items = None;
        ActiveSetId = 0;
        return true;
    }

    /// <summary>Clears any active costume set (buff list ClearAll or session/body reset).</summary>
    public bool Clear()
    {
        if (ActiveSetId == 0 && Items.Count == 0) return false;
        Items = None;
        ActiveSetId = 0;
        return true;
    }

    /// <summary>Composes the active layer-4 costume items onto <paramref name="look"/>.</summary>
    public static IEnumerable<EquipItem> With(IEnumerable<EquipItem> look, IReadOnlyList<EquipItem> costume) =>
        costume == null || costume.Count == 0 ? look : (look ?? None).Concat(costume);

    static EquipItem Piece(int id, EquipSlot slot) => new() { Id = id, Slot = slot, Amount = 1, Variant = 4 };
}
