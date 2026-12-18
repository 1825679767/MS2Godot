using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2.Formats.World;

/// <summary>
/// The UGC maps' groups as far as the build checks read them: LoadUGCMap (ugcmapdata_2.cpp:225-300) reads
/// "./Data/Xml/UGCMap/%08d.xml" (Xml.m2d : ugcmap/&lt;map&gt;.xml), &lt;ugcmap&gt;&lt;group no=...&gt;, and GetUGCMap caches each map
/// once (s_cache). Kept are each group's heightLimit (XmlGetAttr int, :244) and adminOnly (XmlQuery's bool, :272); a map
/// with no file or no &lt;ugcmap&gt; root is null there, which this table answers as no map.
/// </summary>
public sealed class UgcMapTable
{
    readonly PackSet packs;
    readonly Dictionary<int, Dictionary<int, UgcGroup>> maps = new();

    public UgcMapTable(PackSet packs) => this.packs = packs;

    /// <summary>The tables from the xml itself (tests): map id to its &lt;ugcmap&gt; document.</summary>
    public UgcMapTable(IReadOnlyDictionary<int, XDocument> docs)
    {
        foreach (var (id, doc) in docs) maps[id] = Groups(doc);
    }

    /// <summary>The entry of a map's file: the client's "%08d" of the map id.</summary>
    public static string EntryOf(int mapId) => $"ugcmap/{mapId:D8}.xml";

    /// <summary>
    /// FUN_1408a06a0 (@0x1408a06a0, ugcmapdata_1.cpp:150-156): false without the map (GetUGCMap null) or without the
    /// group, else the group's adminOnly.
    /// </summary>
    public bool IsAdminOnly(int mapId, int group) => Map(mapId) is { } g && g.TryGetValue(group, out var row) && row.AdminOnly;

    /// <summary>
    /// The outdoor half of CubeMapInformationService::FUN_1410d23f0 (@0x1410d23f0, cubemapinformationservice_3.cpp:2101-2114)
    /// with f218 = GetUGCMap(field id) (FUN_1410b76d0, :428): the group's heightLimit; 0 without the map or the group.
    /// </summary>
    public int HeightLimitOf(int mapId, int group) => Map(mapId) is { } g && g.TryGetValue(group, out var row) ? row.HeightLimit : 0;

    Dictionary<int, UgcGroup> Map(int mapId)
    {
        lock (maps)
        {
            if (!maps.TryGetValue(mapId, out var groups))
            {
                string entry = EntryOf(mapId);
                groups = packs != null && mapId >= 0 && packs.Exists("Xml", entry) ? Groups(PackXml.Parse(packs.Read("Xml", entry))) : null;
                maps[mapId] = groups;
            }
            return groups;
        }
    }

    /// <summary>Whether the pack holds the map's UGC map file, without reading it (a field load asks this once; every file
    /// in the data sets parses to a map, so this is <see cref="HasMap"/> there: PlotGroundCubeSweepTests).</summary>
    public static bool HasFile(PackSet packs, int mapId) => packs != null && mapId >= 0 && packs.Exists("Xml", EntryOf(mapId));

    /// <summary>Whether the map has a UGC map file (GetUGCMap non-null).</summary>
    public bool HasMap(int mapId) => Map(mapId) != null;

    /// <summary>The map's adminOnly when every group has the same one (or it has no group: false); null when they differ.</summary>
    public bool? AdminOnlyOfEveryGroup(int mapId)
    {
        if (Map(mapId) is not { } g) return false;
        bool any = false, all = true;
        foreach (var v in g.Values) { any |= v.AdminOnly; all &= v.AdminOnly; }
        return g.Count == 0 || !any ? false : all ? true : null;
    }

    /// <summary>
    /// FUN_1408a0d30 (the group lookup by map) then group.privilegeInteract (CHomePrivilege::FUN_14050d890, homeprivilege.cpp:97-105):
    /// whether the group lists the interact object row. False without the map or the group.
    /// </summary>
    public bool HasInteractPrivilege(int mapId, int group, int interactId) =>
        Map(mapId) is { } g && g.TryGetValue(group, out var row) && Array.IndexOf(row.PrivilegeInteract, interactId) >= 0;

    /// <summary>
    /// FUN_1408a0d30 (@0x1408a0d30, ugcmapdata_1.cpp:37-45): the group of the map, or null without it. A map id of 0 has no
    /// groups ((unsigned)mapID &gt; 0).
    /// </summary>
    public UgcGroup GroupOf(int mapId, int group) => mapId != 0 && Map(mapId) is { } g && g.TryGetValue(group, out var row) ? row : null;

    /// <summary>CHomePrivilege::FUN_14050d6f0 (@0x14050d6f0, homeprivilege.cpp:63-83): whether <paramref name="portalId"/> is in the group's privilegePortal list.</summary>
    public bool HasPortalPrivilege(int mapId, int group, int portalId) =>
        GroupOf(mapId, group) is { PrivilegePortal: { Length: > 0 } portals } && Array.IndexOf(portals, portalId) >= 0;

    /// <summary>CHomePrivilege::FUN_14050d550 (@0x14050d550, homeprivilege.cpp:36-59): whether <paramref name="npcId"/> is in the group's privilegeNPC list.</summary>
    public bool HasNpcPrivilege(int mapId, int group, int npcId) =>
        GroupOf(mapId, group) is { PrivilegeNpc: { Length: > 0 } npcs } && Array.IndexOf(npcs, npcId) >= 0;

    /// <summary>CHomePrivilege::FUN_14050da30 (@0x14050da30, homeprivilege.cpp:113-128)'s table half: the group's privilegeTaxi,
    /// false without the map or the group (FUN_1408a0d30 finds none: return 0).</summary>
    public bool HasTaxiPrivilege(int mapId, int group) => GroupOf(mapId, group)?.PrivilegeTaxi == true;

    /// <summary>
    /// FUN_1408a0890 (@0x1408a0890, ugcmapdata_1.cpp:171-178): the group's sellType, or null without the map or the group.
    /// </summary>
    public int? SellTypeOf(int mapId, int group) => Map(mapId) is { } g && g.TryGetValue(group, out var row) ? row.SellType : null;

    /// <summary>
    /// FUN_1408a09d0 (@0x1408a09d0, ugcmapdata_1.cpp:180-199) and FUN_1408a0b80 (:200-219): the group's contract (or extension) price
    /// item and price; a meso or merat item (<paramref name="mesoOrMerat"/>, FUN_14053f8c0 / FUN_14053f940) loses
    /// price * rate / 10000 (CGameRule GetUgcMapContractSaleRate / GetUgcMapExtensionSaleRate). Null without the group, where
    /// the client leaves the item as it was and the price 0.
    /// </summary>
    public (int Item, long Price)? Price(int mapId, int group, bool extension, Func<int, bool> mesoOrMerat, uint rate)
    {
        if (Map(mapId) is not { } g || !g.TryGetValue(group, out var row)) return null;
        int item = extension ? row.ExtensionPriceItemCode : row.ContractPriceItemCode;
        long price = extension ? row.ExtensionPrice : row.ContractPrice;
        if (mesoOrMerat != null && mesoOrMerat(item)) price -= (long)((ulong)price * rate) / 10000;
        return (item, price);
    }

    /// <summary>
    /// Unk_UGCGroup as LoadUGCMap fills it (ugcmapdata_2.cpp:237-288), the fields read here. The item codes are atol of the
    /// attribute text; the others XmlGetAttr ints (0 when absent), adminOnly XmlQuery's bool.
    /// </summary>
    public sealed record UgcGroup(bool AdminOnly, int HeightLimit, int[] PrivilegeInteract)
    {
        public int ContractPrice { get; init; }
        public int ContractPriceItemCode { get; init; }
        public int ExtensionPrice { get; init; }
        public int ExtensionPriceItemCode { get; init; }
        /// <summary>ugcHomeContractDate: the contract's days.</summary>
        public int ContractDate { get; init; }
        /// <summary>ugcHomeExtensionDate: the extension's days.</summary>
        public int ExtensionDate { get; init; }
        /// <summary>installableBuildingCount.</summary>
        public int BuildingCount { get; init; }
        public int SellType { get; init; }
        /// <summary>indoorCount (ugcmapdata_2.cpp:250, Unk_UGCGroup +0x24): the rooms of a sellType 2 (apartment) group.</summary>
        public int IndoorCount { get; init; }
        /// <summary>"builingType" (the client's spelling).</summary>
        public int BuildingType { get; init; }
        /// <summary>area (the group's field30).</summary>
        public int Area { get; init; }
        public string PreviewIcon { get; init; } = "";
        public uint TrophyId { get; init; }
        public int MaidCount { get; init; }
        /// <summary>triggerCount (ugcmapdata_2.cpp:267): the trigger (UI function 1) cube limit.</summary>
        public int TriggerCount { get; init; }
        /// <summary>installNpcCount (ugcmapdata_2.cpp:268): the install npc (control type 0xb) cube limit.</summary>
        public int InstallNpcCount { get; init; }
        /// <summary>indoorSizeType (ugcmapdata_2.cpp:273): the "{w}x{h}x{l}" size an indoor package must fit, empty when absent.</summary>
        public string IndoorSizeType { get; init; } = "";
        /// <summary>hideEmoticon (XmlQuery bool, ugcmapdata_2.cpp:270): the sale post mark is shown only while this is false
        /// (cubemapinformationservice_3.cpp:3206).</summary>
        public bool HideEmoticon { get; init; }

        /// <summary>privilegePortal (ugcmapdata_2.cpp:250, homeprivilege.cpp:63 FUN_14050d6f0): portals allowed to this house's owner.</summary>
        public int[] PrivilegePortal { get; init; } = Array.Empty<int>();
        /// <summary>privilegeNPC (ugcmapdata_2.cpp:245, homeprivilege.cpp:36 FUN_14050d550): NPCs allowed to this house's owner.</summary>
        public int[] PrivilegeNpc { get; init; } = Array.Empty<int>();
        /// <summary>privilegeTaxi (XmlQuery bool, ugcmapdata_2.cpp:269/285, homeprivilege.cpp:113 FUN_14050da30): this house's
        /// owner may take the house-privilege taxi station of the house's field.</summary>
        public bool PrivilegeTaxi { get; init; }

        /// <summary>FUN_1408ad2c0: the contract price item is meso (FUN_14053f8c0).</summary>
        public bool IsMeso(Func<int, bool> isMeso) => isMeso != null && isMeso(ContractPriceItemCode);
    }

    /// <summary>LoadUGCMap's &lt;group&gt; loop: no (XmlGetAttr int, default 0) to its row; a repeated no keeps the last
    /// (groups[no] is assigned again). Null without the &lt;ugcmap&gt; root (:232-235).</summary>
    static Dictionary<int, UgcGroup> Groups(XDocument doc)
    {
        if (doc?.Root is not { Name.LocalName: "ugcmap" } root) return null;
        var groups = new Dictionary<int, UgcGroup>();
        foreach (var e in root.Elements("group"))
            groups[Int(e, "no")] = new UgcGroup(Bool((string)e.Attribute("adminOnly")), Int(e, "heightLimit"), Ints((string)e.Attribute("privilegeInteract")))
            {
                ContractPrice = Int(e, "contractPrice"),
                ContractPriceItemCode = Atol((string)e.Attribute("contractPriceItemCode")),
                ExtensionPrice = Int(e, "extensionPrice"),
                ExtensionPriceItemCode = Atol((string)e.Attribute("extensionPriceItemCode")),
                ContractDate = Int(e, "ugcHomeContractDate"),
                ExtensionDate = Int(e, "ugcHomeExtensionDate"),
                BuildingCount = Int(e, "installableBuildingCount"),
                SellType = Int(e, "sellType"),
                IndoorCount = Int(e, "indoorCount"),
                BuildingType = Int(e, "builingType"),
                Area = Int(e, "area"),
                PreviewIcon = (string)e.Attribute("previewIcon") ?? "",
                TrophyId = uint.TryParse((string)e.Attribute("trophyID"), out uint t) ? t : 0,
                MaidCount = Int(e, "maidCount"),
                TriggerCount = Int(e, "triggerCount"),
                PrivilegePortal = Ints((string)e.Attribute("privilegePortal")),
                PrivilegeNpc = Ints((string)e.Attribute("privilegeNPC")),
                InstallNpcCount = Int(e, "installNpcCount"),
                IndoorSizeType = (string)e.Attribute("indoorSizeType") ?? "",
                HideEmoticon = Bool((string)e.Attribute("hideEmoticon")),
                PrivilegeTaxi = Bool((string)e.Attribute("privilegeTaxi")),
            };
        return groups;
    }

    /// <summary>atol of the attribute text (CString of a missing attribute is empty: 0): leading digits after an optional sign.</summary>
    static int Atol(string s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        int i = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        int start = i;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) i++;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
        return long.TryParse(s.AsSpan(start, i - start), out long n) ? (int)n : 0;
    }

    /// <summary>LoadUGCMap's XmlSplit of a comma list into ints (:271-273): empty or unread entries are skipped.</summary>
    static int[] Ints(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<int>();
        var list = new List<int>();
        foreach (var t in text.Split(','))
            if (int.TryParse(t.Trim(), out int n)) list.Add(n);
        return list.ToArray();
    }

    /// <summary>XmlGetAttr's int: 0 when absent or unread.</summary>
    static int Int(XElement e, string name) => int.TryParse((string)e.Attribute(name), out int n) ? n : 0;

    /// <summary>XmlQuery's bool (tinyxmlhelper.cpp:211-214), false when absent or unread.</summary>
    static bool Bool(string s) => s?.ToLowerInvariant() is "true" or "yes" or "1";
}
