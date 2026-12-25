using System.Text;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2.Quest;

/// <summary>
/// CReservedWordTable::m_mapBold (reservedwordtable.cpp:205-220): the object words with $item, $map, $npc, $npcName,
/// $npcPlural, $npcNamePlural, $dungeonTitle, $quest and $petCollectGroup replaced by the Rw_*Bold functions
/// (reservedwordtable.cpp:930-1066), which wrap the name in a link.
/// </summary>
public sealed partial class ReservedWords
{
    /// <summary>
    /// CFeatureManager::IsFeatureEnabled by feature id; the client asks for 0x2f, "GameDictionary" (FeatureTable.Names[0x2f - 1]).
    /// Defaults to false for every id, as a client without the feature.
    /// </summary>
    public Func<int, bool> FeatureEnabled = _ => false;

    /// <summary>The feature id of "GameDictionary" (reservedwordtable.cpp:938, 995; itemdata.cpp:386; npcdata.cpp:1470).</summary>
    public const int GameDictionaryFeature = 0x2f;

    // The link colour of every Bold word (reservedwordtable.cpp:940-1066).
    const string LinkColor = "#5c2b00";

    /// <summary>The ids of CItemDataTable (itemdatatable.cpp:743-765, LoadItemDataFile): an item exists when its element has an available environment.</summary>
    public Func<long, bool> ItemExists { get; private set; } = _ => false;
    /// <summary>The npcs of FindNpcData with their "friendly" attribute (npcdata.cpp:1449).</summary>
    public Func<long, int?> NpcFriendly { get; private set; } = _ => null;
    /// <summary>GameDictionaryManager m_items, m_npcs, m_mobs (gamedictionarymanager.cpp:52-128, LoadEntry): the keys whose value is not 0, by id.</summary>
    SortedDictionary<long, DictionaryEntry> dictItems = new(), dictNpcs = new(), dictMobs = new();
    /// <summary>The CFieldData rows (fielddata.cpp:573-749) by id with their m_bMapSearch.</summary>
    Dictionary<long, bool> fieldMapSearch = new();

    /// <summary>GameDictionaryData (gamedictionarymanager.cpp:117-126, LoadEntry): a &lt;key&gt;'s id, grade, invisibleLevel and FieldID.</summary>
    public sealed record DictionaryEntry(int Id, int Grade, int InvisibleLevel, int FieldId);

    /// <summary>GameDictionaryManager::GetAll(1) (gamedictionarymanager.cpp:131): the npc entries in id order (a CRBMap).</summary>
    public IEnumerable<DictionaryEntry> DictionaryNpcs => dictNpcs.Values;
    /// <summary>GetAll(2): the monster entries in id order.</summary>
    public IEnumerable<DictionaryEntry> DictionaryMobs => dictMobs.Values;
    /// <summary>GetAll(3): the item entries in id order.</summary>
    public IEnumerable<DictionaryEntry> DictionaryItems => dictItems.Values;

    /// <summary>CFieldData::FindField(id) finds a row and its m_bMapSearch is set (fielddata.cpp:548, 697).</summary>
    public bool FieldMapSearch(long id) => fieldMapSearch.TryGetValue(id, out bool search) && search;
    /// <summary>WorldMapManager m_68 (worldmapmanager.cpp:527, LoadFieldTiles) keys; HasFieldSearchInfo (worldmapmanager.cpp:924) is a find in it.</summary>
    HashSet<long> fieldSearch = new();

    /// <summary>
    /// ReplaceBoldWords (reservedwordtable.cpp:378): FUN_1416fc320 over m_mapBold, the object words with the nine
    /// link words in place of their plain ones. "$pp" is still the particle word, read over the text with the links in.
    /// </summary>
    public string ReplaceBoldWords(string str) => Scan(str, BoldWord);

    string BoldWord(string token, string name, string arg, string whole)
    {
        long id = FieldMissions.Int(arg);
        switch (name)
        {
            case "$item": return ItemBold(id);
            case "$map": return MapBold(id);
            case "$npc": return NpcLink(id, NpcFullName(id));                     // Rw_NpcBold
            case "$npcName": return NpcLink(id, Get(NpcName, id));               // Rw_NpcNameBold
            case "$npcPlural": return NpcLink(id, NpcPluralName(id));            // Rw_NpcPluralBold
            case "$npcNamePlural": return NpcLink(id, Get(NpcNamePlural, id));   // Rw_NpcNamePluralBold
            case "$dungeonTitle": return DungeonTitleBold(id);
            case "$quest": return QuestBold(id);
            case "$petCollectGroup": return PetCollectGroupBold(id);
            default: return ObjectWord(token, name, arg, whole);                 // m_mapBold = m_mapObject copy (reservedwordtable.cpp:205-210)
        }
    }

    /// <summary>
    /// Rw_NpcLink (reservedwordtable.cpp:930-947): a link only for an npc FindNpcData has (id 0 has none, npcdata.cpp:1047)
    /// whose m_bBossNotifyDefault is set, else the plain text. With the GameDictionary feature the link is the
    /// "npcdictionary" event. Without it the client builds a "webPage" link from "maview:/Encyclopedia/..." through
    /// FUN_14016a730 (STILL-OPEN, not in the decomp); m_bBossNotifyDefault is only ever set with the feature on
    /// (npcdata.cpp:1470), so that branch cannot be reached with <see cref="FeatureEnabled"/> consistent, and the text is returned.
    /// </summary>
    string NpcLink(long id, string text)
    {
        if (NpcFriendly(id) is not { } friendly || !BossNotifyDefault(id, friendly)) return text;
        if (!FeatureEnabled(GameDictionaryFeature)) return text;
        return $"<u><a href='event:npcdictionary,{id}'><FONT color='{LinkColor}'>{text}</FONT></a></u>";
    }

    /// <summary>
    /// m_bBossNotifyDefault (npcdata.cpp:1470-1490): false unless the feature is on; then, with the dictionary manager, "Get(1, id) == 0"
    /// for a friendly npc (GetFriendly() &gt; 0) or "Get(2, id) == 0" for a monster, where Get returns a null pointer for an id the
    /// dictionary lacks. Taken literally: the flag is set for an id the dictionary does NOT hold (polarity unverified against the binary).
    /// </summary>
    bool BossNotifyDefault(long id, int friendly)
    {
        if (!FeatureEnabled(GameDictionaryFeature)) return false;
        return friendly > 0 ? !dictNpcs.ContainsKey(id) : !dictMobs.ContainsKey(id);
    }

    /// <summary>
    /// Rw_ItemBold (reservedwordtable.cpp:982-1020): "" for id 0 and for an item the table lacks. The item's name text is
    /// returned unless its flag09 is set (itemdata.cpp:386: the GameDictionary feature on and the item in the dictionary),
    /// when it is the "itemdictionary" link. Without the feature the client builds a "webPage" link from FUN_14016a730
    /// (STILL-OPEN); flag09 needs the feature, so that branch is not reached and the name is returned.
    /// </summary>
    string ItemBold(long id)
    {
        if (id == 0) return "";
        if (!ItemExists(id)) return "";
        string name = Get(ItemName, id);
        if (FeatureEnabled(GameDictionaryFeature) && dictItems.ContainsKey(id))
            return $"<u><a href='event:itemdictionary,{id}'><FONT color='{LinkColor}'>{name}</FONT></a></u>";
        return name;
    }

    /// <summary>CReservedWordTable::GetWorldMapLink (reservedwordtable.cpp:392): the "worldmap" link in the colour when
    /// WorldMapManager::HasFieldSearchInfo(id), else the map name (string table 3).</summary>
    public string GetWorldMapLink(long id, string color)
    {
        string name = Get(MapName, id);
        return fieldSearch.Contains(id) ? $"<u><a href='event:worldmap,{id}'><FONT color='{color}'>{name}</FONT></a></u>" : name;
    }

    /// <summary>Rw_MapBold (reservedwordtable.cpp:1022-1037): "" for id 0; the "worldmap" link when WorldMapManager::HasFieldSearchInfo(id), else the map name.</summary>
    string MapBold(long id)
    {
        if (id == 0) return "";
        string name = Get(MapName, id);
        return fieldSearch.Contains(id) ? $"<u><a href='event:worldmap,{id}'><FONT color='{LinkColor}'>{name}</FONT></a></u>" : name;
    }

    /// <summary>Rw_DungeonTitleBold (reservedwordtable.cpp:1039-1046): "" for id 0, else the "dungeon" link around the dungeon title (FUN_1416ff950, the $dungeonTitle text).</summary>
    string DungeonTitleBold(long id) =>
        id == 0 ? "" : $"<u><a href='event:dungeon,{id}'><FONT color='{LinkColor}'>{Get(FieldEnterance, id)}</FONT></a></u>";

    /// <summary>Rw_QuestBold (reservedwordtable.cpp:1049-1058): "" for id 0, else the "quest" link around GetQuestName.</summary>
    string QuestBold(long id) =>
        id == 0 ? "" : $"<u><a href='event:quest,{id}'><FONT color='{LinkColor}'>{QuestName?.Invoke((int)id) ?? ""}</FONT></a></u>";

    /// <summary>Rw_PetCollectGroupBold (reservedwordtable.cpp:1060-1066): the "petCollectGroup" link, no test for id 0.</summary>
    string PetCollectGroupBold(long id) =>
        $"<u><a href='event:petCollectGroup,{id}'><FONT color='{LinkColor}'>{Get(PetCollectGroupName, id)}</FONT></a></u>";

    /// <summary>
    /// Loads what the Bold words test: the three dictionary tables and the world map's field search set. An item and an npc are
    /// asked for when a text names one (<see cref="WireBold"/>). <paramref name="available"/> is IsElementAvailable;
    /// <paramref name="parentField"/> is CFieldMetaTable::GetParentField (<see cref="FieldMeta.ParentFields"/>).
    /// Where a file has several available environments the client picks one (FUN_14028f8d0, SelectFeatureElement,
    /// featuremanager.cpp:1049: the higher feature level, then the locale): the npc rows, the fieldData rows and the world map
    /// group; for an item only whether one is available counts.
    /// </summary>
    public void LoadBold(PackSet packs, Func<string, string, bool> availableAttrs, IReadOnlyDictionary<int, int> parentField)
    {
        const string A = "Xml";
        bool available(TableXml.Node e) => availableAttrs(e["locale"], e["feature"]);
        // FUN_14028f8d0 (worldmapmanager.cpp:412): SelectFeatureElement folds the available environments
        TableXml.Node Pick(TableXml.Node e)
        {
            TableXml.Node k = default;
            foreach (var x in e.Elements("environment"))
                if (available(x)) k = !k.Exists ? x : Ms2.Ui.FeatureElements.Fold(packs, k, x, y => y["feature"] ?? "", y => y["locale"] ?? "");
            return k;
        }
        TableXml Doc(string entry)
        {
            try { return TableXml.Read(packs, A, entry); }
            catch (Exception bad) when (TableXml.Unreadable(bad)) { return null; }
        }
        var entries = packs.List(A).ToList();
        // the table's entry as the pack names it: the locale folder first, then the plain path (GetXmlPath("Table", file))
        string FindTable(string file) => TablePath.Candidates(file)
            .Select(c => entries.FirstOrDefault(n => string.Equals(n, c, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(n => n != null);

        WireBold(packs, availableAttrs);

        // gamedictionarymanager.cpp:52-128, 245-: <key id value>, value 0 skipped; no availability test in LoadEntry
        SortedDictionary<long, DictionaryEntry> Dict(string file)
        {
            var map = new SortedDictionary<long, DictionaryEntry>();
            string entry = FindTable(file);
            if (entry == null) return map;
            using var x = Doc(entry);
            if (x == null) return map;
            foreach (var r in x.Root.Elements("key"))
                if (FieldMissions.Int(r["value"]) != 0)      // SetAt: a later key of the same id replaces the earlier
                {
                    var row = new DictionaryEntry(FieldMissions.Int(r["id"]), FieldMissions.Int(r["grade"]), FieldMissions.Int(r["invisibleLevel"]), FieldMissions.Int(r["FieldID"]));
                    map[row.Id] = row;
                }
            return map;
        }
        dictNpcs = Dict("monsterwebfinder_npc.xml");
        dictMobs = Dict("monsterwebfinder_mob.xml");
        dictItems = Dict("itemwebfinder.xml");

        // fielddata.cpp:573-749: the CFieldData rows (a later duplicate id overrides); worldmapmanager.cpp:392-523: the map tiles
        var searchable = new Dictionary<long, bool>();
        foreach (var f in Ms2.Formats.World.FieldData.Rows(packs))      // the session's rows, not a second read
        {
            var env = f.Environment;
            if (string.IsNullOrEmpty(env.Element("xblock")["name"])) continue;                   // fielddata.cpp:654-658
            var prop = env.Element("property");
            bool search = true;                                                                  // m_bMapSearch default true (fielddata.cpp:548)
            if (prop.Exists)
            {
                int group = FieldMissions.Int(prop["channelGroupID"]);
                if (group < 0 || group >= 8) continue;                                           // fielddata.cpp:667
                if (FieldMissions.Tokens(prop["enteranceBuffIDs"], ",").Length
                    != FieldMissions.Tokens(prop["enteranceBuffLevels"], ",").Length) continue;   // fielddata.cpp:712
                var ms = prop["mapSearch"];
                if (ms != null) search = ms.Trim() is not ("0" or "false" or "False" or "");     // fielddata.cpp:697
            }
            searchable[f.Id] = search;
        }
        fieldMapSearch = searchable;
        var tiles = new HashSet<long>();
        string Table(string name) =>
            FindTable(name);
        using var list = Table("worldmap.xml") is { } wm ? Doc(wm) : null;
        foreach (var x in list?.Root.Elements("xml") ?? default)
        {
            if (!available(x) || Table((x["name"] ?? "").ToLowerInvariant()) is not { } file) continue;
            using var map = Doc(file);
            if (map == null || !map.Root.Is("ms2worldmap")) continue;
            var group = Pick(map.Root);
            foreach (var m in group.Elements("map"))
            {
                if (!available(m)) continue;
                long code = FieldMissions.Long(m["code"]);
                if (searchable.ContainsKey(code)) tiles.Add(code);                               // CFieldDataCli::Find(code)
            }
        }
        fieldSearch = new();
        foreach (var (id, search) in searchable)
        {
            long mapped = parentField != null && parentField.TryGetValue((int)id, out int p) ? p : id;   // worldmapmanager.cpp:538
            if (search && tiles.Contains(mapped)) fieldSearch.Add(id);                           // worldmapmanager.cpp:544-547
        }
    }

    /// <summary>
    /// How the Bold words find an item and an npc: by the one file that has it, read at the first text that names one of its
    /// ids, as the client's FindItemData and FindNpcData do.
    /// </summary>
    public void WireBold(PackSet packs, Func<string, string, bool> available)
    {
        // npcdata.cpp:1449: friendly of the environment the client picks (FindNpcData; CNpcData::Load, npcdata.cpp:776); the
        // same in every language, so the table's language does not matter
        NpcFriendly = id => id is > 0 and <= int.MaxValue ? Ms2.Formats.World.NpcTable.Held(packs).Find((int)id)?.Friendly : null;

        // itemdatatable.cpp:743-765, LoadItemDataFile: itemdata/<id / 100000>.xml, an <item id> with an available environment.
        // GMS2: no itemdata/, one item/<a>/<bb>/<id>.xml per item (PerItemFiles, the item table's own rule). The GMS2 exe's
        // item table (@0x140765520) builds "./Data/Xml/item/" + id + ".xml" and reads one item at a time.
        // STILL-OPEN: whether its find also tests the file's environments; every item file counts here.
        var perItem = new Lazy<Dictionary<int, string>>(() => Ms2.Formats.World.PerItemFiles.Index(packs));
        var files = new System.Collections.Concurrent.ConcurrentDictionary<long, HashSet<long>>();
        ItemExists = id => perItem.Value.Count > 0 ? id is > 0 and <= int.MaxValue && perItem.Value.ContainsKey((int)id)
            : files.GetOrAdd(id / 100000, number => ItemIds(packs, number, available)).Contains(id);
    }

    static HashSet<long> ItemIds(PackSet packs, long number, Func<string, string, bool> available)
    {
        var ids = new HashSet<long>();
        string entry = $"itemdata/{number:000}.xml";
        if (!packs.Exists("Xml", entry)) return ids;
        try
        {
            using var x = TableXml.Read(packs, "Xml", entry);
            foreach (var item in x.Root.Elements("item"))
                foreach (var env in item.Elements("environment"))
                    if (available(env["locale"], env["feature"])) { ids.Add(FieldMissions.Long(item["id"])); break; }
        }
        catch (Exception bad) when (TableXml.Unreadable(bad)) { }
        return ids;
    }
}
