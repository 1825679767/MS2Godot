using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2.Ui.Items;

/// <summary>
/// CItemSocketTable (ms2/commonfiles/itemsocketsystemutil.cpp), the parts the item tooltip reads. Load (:1368) takes
/// each available &lt;itemSocket&gt; of table/itemSocket.xml with an id into that id's rows, in file order. It is read on
/// first use.
/// </summary>
public sealed class ItemSocketTable
{
    /// <summary>CItemSocketData (ctor :1316: grade, maxCount, openType 0): "grade", "maxCount", "openType", and the
    /// minimum of the open range ("fixOpenCount" for open type 0).</summary>
    sealed record Row(int Grade, uint MaxCount, int OpenType, int OpenMin);

    readonly PackSet packs;
    Dictionary<int, List<Row>> rows;

    public static readonly ItemSocketTable Empty = new(null);

    public ItemSocketTable(PackSet packs) { this.packs = packs; }

    Dictionary<int, List<Row>> Rows() => rows ??= LoadRows();

    // built whole, then published by one write: a thread that finds it set reads every row (GameTables.Shared)
    Dictionary<int, List<Row>> LoadRows()
    {
        var rows = new Dictionary<int, List<Row>>();
        if (packs == null || !packs.Exists("Xml", "table/itemsocket.xml")) return rows;
        foreach (var e in GameStrings.Parse(packs.Read("Xml", "table/itemsocket.xml")).Root.Elements("itemSocket"))
        {
            if (!FeatureElements.IsAvailable(packs, e)) continue;
            int id = ItemData.Atoi((string)e.Attribute("id") ?? "");
            if (id == 0) continue;
            int grade = ItemData.Atoi((string)e.Attribute("grade") ?? "0");
            uint max = (uint)ItemData.Atoi((string)e.Attribute("maxCount") ?? "0");
            int openType = ItemData.Atoi((string)e.Attribute("openType") ?? "0");
            // open type 1 reads randomOpenRange into the range; its minimum is not read here (GetInitialSocketCount
            // reads it only for open type 0)
            int min = openType == 0 ? ItemData.Atoi((string)e.Attribute("fixOpenCount") ?? "0") : 0;
            if (!rows.TryGetValue(id, out var list)) rows[id] = list = new();
            list.Add(new Row(grade, max, openType, min));
        }
        return rows;
    }

    /// <summary>CItemSocketTable::Find (:1432) and CItemSocketDataContainer::Find (:1337): the row of the grade, else
    /// the last grade 0 row; null when none.</summary>
    Row Find(int id, int grade)
    {
        if (!Rows().TryGetValue(id, out var list)) return null;
        Row fallback = null;
        foreach (var r in list)
        {
            if (r.Grade == grade) return r;
            if (r.Grade == 0) fallback = r;
        }
        return fallback;
    }

    /// <summary>IsSocketFeatureEnabled (:1499): feature 0x2e, and for a skin item also 0x5e.</summary>
    static bool SocketFeature(ItemData d, Func<int, bool> feature) => feature(0x2e) && (!d.HasSkinType || feature(0x5e));

    /// <summary>
    /// CItemSocketTable::GetMaxSocketCount (:1448): 0 with the socket feature off or for a Lapenshard; without a
    /// socketDataId the client's Lua (<see cref="LuaMaxCount"/>); else the row's maxCount, 0 without the row.
    /// </summary>
    public uint GetMaxSocketCount(ItemData d, int grade, Func<int, bool> feature)
    {
        if (d == null || !SocketFeature(d, feature) || d.IsLapenshard) return 0;
        if (d.SocketDataId == 0) return LuaMaxCount(d.EquipSubtype, grade, (ushort)d.LevelLimit, d.SkinType);
        return Find(d.SocketDataId, grade)?.MaxCount ?? 0;
    }

    /// <summary>
    /// CLua::CalcItemSocketMaxCount (luautil.cpp:1048, called at itemsocketsystemutil.cpp:1462 with the equip subtype,
    /// the grade, the level limit as an unsigned short and the skin type): calcItemSocketMaxCount of the client chunk
    /// (Data/lua/Precompiled.m2d luapack64.o, source lines 623-653 in KMS and 1246-1276 in GMS2, the same code): 0 for a skin; 0 unless an earring, necklace or ring (equip subtype 19, 20, 12);
    /// 0 below level 50; grade 3 one socket, grade 4 and up three, else 0.
    /// </summary>
    public static uint LuaMaxCount(int equipSubtype, int grade, ushort level, int skinType)
    {
        if (skinType > 0) return 0;
        if (equipSubtype is not (19 or 20 or 12)) return 0;
        if (level < 50) return 0;
        if (grade < 3) return 0;
        return grade == 3 ? 1u : 3u;
    }

    /// <summary>
    /// FUN_14062d980 (:1512), the transfer's m_b41 (CItemTransfer::InitFromItem): true without a socketDataId; false
    /// without its row; else whether the max count (GetMaxSocketCount :1448) is above the initial count
    /// (GetInitialSocketCount :1473).
    /// </summary>
    public bool SocketCanGrow(ItemData d, int grade, Func<int, bool> feature)
    {
        int id = d.SocketDataId;
        if (id == 0) return true;
        var r = Find(id, grade);
        if (r == null) return false;
        bool on = SocketFeature(d, feature);
        uint max = !on || d.IsLapenshard ? 0 : r.MaxCount;
        uint start = !on ? 1 : r.OpenType == 0 ? (uint)r.OpenMin : 0;
        return max > start;
    }
}
