using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;

namespace Ms2.Formats.World;

/// <summary>
/// What the client's minimap (UIMinimapEntity / UIMinimapDialog) puts on the map for a field's portals and npcs, from the
/// player's data. Each entity has an icon (the movie class "minimap_entity_" + icon), a frame, a layer and an optional label.
/// - Npcs (SetFromNpcData): no icon unless the npc is on the minimap (environment minimap, default on). The icon is
///   minimapIconName, else event_boss / elite_boss / boss / gatekeeper by type, else the icon of the npc's function kind,
///   else friendly or enemy. They have no label, only a tooltip.
/// - Portals (SetFromPortal / UpdatePortal): a portal to the field itself is left out. The icon is event_portal (type 4),
///   the dungeon room's icon (type 8) or portal. The label is the portal's name (PortalName). The portal shows when MinimapIconVisible is set and the
///   portal is shown. A portal into an indoor field instead shows the icon of that field's first npc with a function
///   (FieldMetaData npc list, a function kind icon and an npcFunctionName), still labelled with the map name.
/// </summary>
public sealed class MinimapIcons
{
    public sealed record Entity(string Icon, string Frame, string Layer, string Label, bool Visible, bool InFieldNpc)
    {
        /// <summary>UIMinimapEntityProxyPortal::m_state (SetState): 2 a housing portal drawn as a home (its tooltip is
        /// BuildHousingText), 1 a portal drawn as its field's npc (BuildFieldText), 0 the plain portal.</summary>
        public int PortalState { get; init; }
        /// <summary>m_guideName of a portal drawn with its field npc's quest (FUN_141a44c00); empty otherwise.</summary>
        public string Guide { get; init; } = "";
        /// <summary>m_field of a state 1 portal: the npc it is drawn with (the best quest npc, else the first npc with a minimap
        /// icon of its own); 0 otherwise.</summary>
        public int Npc { get; init; }
        /// <summary>m_flag of a state 1 portal: it is drawn with its npc's quest.</summary>
        public bool NpcQuest { get; init; }
    }

    /// <summary>
    /// FindPortalNpc's quest half (uiminimapentity.cpp:399-415): the best quest state of the portal's field npcs
    /// (CQuestManager::GetBestNpcQuestState) after ResolveQuestIcon: the frame and layer it gives and
    /// GetQuestGuideText's guide.
    /// </summary>
    public sealed record PortalQuest(string Frame, string Layer, string Guide, int Npc = 0);

    /// <summary>
    /// CFieldMetaTable::GetGroupNpcs (fieldmetatable.cpp:540-558) of a portal's destination <paramref name="group"/>, asked from
    /// <paramref name="currentField"/>: from an indoor field the group's own npcs (FUN_1406fb610), from an outdoor one the npcs
    /// of every field in FUN_1406fc2f0(group) (the group and the fields its indoor portals reach), in ascending field id.
    /// FUN_1406fb610 drops an npc whose (npc, field) pair has a time window the server time is outside of (FUN_1406fbb50).
    /// </summary>
    public IReadOnlyList<int> GroupNpcs(int currentField, int group)
    {
        if (IsIndoor(currentField) || connectedFields == null) return Present(group);
        var fields = connectedFields(group);
        if (fields.Count == 1 && fields[0] == group) return Present(group);
        var all = new List<int>();
        foreach (int f in fields)
            foreach (int id in NpcsOf(f))
                if (Here(id, f)) all.Add(id);
        return all;
    }

    IReadOnlyList<int> NpcsOf(int field) => fieldNpcs.TryGetValue(field, out var list) ? list : Array.Empty<int>();

    /// <summary>FUN_1406fb610 for one field: its npcs, as the table holds them when none of the field's pairs is timed (no
    /// copy), else without the npcs outside their window.</summary>
    IReadOnlyList<int> Present(int field)
    {
        var list = NpcsOf(field);
        if (timedFields == null || !timedFields.Contains(field)) return list;
        var open = new List<int>(list.Count);
        foreach (int id in list)
            if (Here(id, field)) open.Add(id);
        return open;
    }

    /// <summary>FUN_1406fbb50: a pair without a time window is always there; one with a window only while it is open.</summary>
    bool Here(int npc, int field) => timedNpcFields == null || !timedNpcFields.Contains((npc, field)) || npcOpen?.Invoke(npc, field) == true;

    readonly IReadOnlyDictionary<int, List<int>> fieldNpcs;
    readonly Func<int, IList<int>> connectedFields;
    readonly HashSet<(int Npc, int Field)> timedNpcFields;
    readonly HashSet<int> timedFields;
    readonly Func<int, int, bool> npcOpen;
    readonly HashSet<int> indoor = new();
    readonly ICollection<int> taxiFields;
    readonly IReadOnlyDictionary<string, string> mapNames, functionNames;
    readonly NpcTable npcs;

    /// <summary>GetNpcMovieName: the icon of an npc function kind (UIEmoticon's npc movie names).</summary>
    static readonly Dictionary<int, string> KindIcons = new()
    {
        [2] = "emoticon_movie_npc_warehouse", [3] = "emoticon_movie_npc_mail", [11] = "emoticon_movie_npc_equip",
        [12] = "emoticon_movie_npc_equip", [13] = "emoticon_movie_npc_shopetc", [14] = "emoticon_movie_npc_ugc",
        [15] = "emoticon_movie_npc_shopetc", [80] = "emoticon_movie_npc_headhunter", [81] = "emoticon_movie_npc_doctor",
        [82] = "emoticon_movie_npc_trans", [83] = "emoticon_movie_npc_container", [84] = "emoticon_movie_npc_landagent",
    };

    readonly GameStrings text;

    /// <summary>
    /// <paramref name="fieldNpcs"/> and <paramref name="taxiFields"/> are CFieldMetaTable's m_fieldNpcs (field -> its npcs, in
    /// file order) and m_taxi fields: the caller passes the field meta table it already holds, so the 1.8 MB
    /// fieldmetadata.xml is not read a second time here. The indoor fields come from the shared FieldData document.
    /// <paramref name="connectedFields"/> is the table's FUN_1406fc2f0 (FieldMeta.ConnectedFields): without it a group is only itself.
    /// <paramref name="timedNpcFields"/> are the (npc, field) pairs with a time window (FieldMeta.TimedNpcFields) and
    /// <paramref name="npcOpen"/> asks whether a timed pair's window is open now (the quest state's NpcFieldOpen); without
    /// the set every npc is there.
    /// </summary>
    public MinimapIcons(PackSet packs, NpcTable npcs, GameStrings text, IReadOnlyDictionary<int, List<int>> fieldNpcs, ICollection<int> taxiFields, Func<int, IList<int>> connectedFields = null,
        HashSet<(int Npc, int Field)> timedNpcFields = null, Func<int, int, bool> npcOpen = null)
    {
        this.connectedFields = connectedFields;
        this.timedNpcFields = timedNpcFields;
        this.npcOpen = npcOpen;
        if (timedNpcFields != null) { timedFields = new HashSet<int>(); foreach (var pair in timedNpcFields) timedFields.Add(pair.Field); }
        this.npcs = npcs;
        this.fieldNpcs = fieldNpcs;
        this.taxiFields = taxiFields;
        this.text = text;
        mapNames = text.Shared("mapname");
        functionNames = text.Shared("npcfunctionname");
        // CFieldData: <indoor type="1|2"/> makes a field indoor (mask 2 or 4)
        if (FieldData.Exists(packs))
            foreach (var fd in FieldData.Document(packs).Root!.Elements("fieldData"))
            {
                if (!int.TryParse((string)fd.Attribute("id"), out int fid)) continue;
                var env = FieldData.SelectedEnvironment(packs, fd) ?? fd.Element("environment");
                var ind = env?.Element("indoor") ?? fd.Element("indoor");
                if (ind != null && (string)ind.Attribute("type") is "1" or "2") indoor.Add(fid);
            }
    }

    public bool IsIndoor(int fieldId) => indoor.Contains(fieldId);

    /// <summary>Every indoor field (CFieldDataCli::IsIndoor).</summary>
    public IReadOnlyCollection<int> IndoorFields => indoor;

    public string MapName(int fieldId) => Lookup(mapNames, fieldId);

    static string Lookup(IReadOnlyDictionary<string, string> d, int id) =>
        d.TryGetValue(id.ToString(), out var s) || d.TryGetValue(id.ToString("D8"), out s) ? s : null;

    /// <summary>UIMinimapEntity::GetNpcIcon ("empty" when the npc is not on the minimap).</summary>
    public static string NpcIcon(NpcRow r)
    {
        if (!r.Minimap) return "empty";
        if (!string.IsNullOrEmpty(r.MinimapIcon)) return r.MinimapIcon;
        if (r.HasTag("event_icon")) return "event_boss";      // HasPropertyTag(0xd): tag 13 is event_icon (npcdata.cpp:1355)
        int type = r.NpcType;
        if (type == 0 && r.IsBoss) return r.Class is 3 or 7 ? "elite_boss" : "boss";
        if (type == 0x55) return "gatekeeper";
        if (KindIcons.TryGetValue(r.Kind, out var k)) return k;
        return r.Friendly > 0 ? "friendly" : "enemy";
    }

    /// <summary>GetStateForIcon / GetLayerForNpc.</summary>
    public static string NpcFrame(string icon) => icon is "elite_boss" or "boss" or "event_boss" ? "alive" : "";

    public static string NpcLayer(NpcRow r, string icon) =>
        r.NpcType switch { 1 => "shop", 0x55 => "interact", _ => icon == "friendly" ? "friendly" : "npc" };

    /// <summary>A spawned npc (UpdateNpc without quests).</summary>
    public static Entity Npc(NpcRow r)
    {
        var icon = NpcIcon(r);
        return new Entity(icon, NpcFrame(icon), NpcLayer(r, icon), null, icon != "empty", false);
    }

    /// <summary>HasNpcMinimapInfo: a function kind with an icon and a function name.</summary>
    public bool HasNpcMinimapInfo(NpcRow r) =>
        r.Kind != 0 && KindIcons.ContainsKey(r.Kind) && !string.IsNullOrEmpty(Lookup(functionNames, r.Id));

    /// <summary>FindPortalNpc's npc half (uiminimapentity.cpp:416-433): the first npc of GetGroupNpcs that stands in the
    /// destination field itself (IsNpcInField) and has minimap info.</summary>
    public NpcRow PortalNpc(int currentField, int targetField)
    {
        if (!fieldNpcs.ContainsKey(targetField)) return null;
        foreach (var id in GroupNpcs(currentField, targetField))
            if (MinimapNpcOf(id, targetField) is { } r) return r;
        return null;
    }

    /// <summary>The npc's row when it stands in the field itself (IsNpcInField) and has minimap info, else null.</summary>
    public NpcRow MinimapNpcOf(int npc, int field) =>
        fieldNpcs.TryGetValue(field, out var own) && own.Contains(npc) && Here(npc, field) && npcs.Find(npc) is { } r && HasNpcMinimapInfo(r) ? r : null;

    /// <summary>The npc table's row, null without one.</summary>
    public NpcRow NpcRowOf(int npc) => npcs.Find(npc);

    /// <summary>CTaxiManager::FUN_14085f6e0: the field has a taxi station (fieldmetadata taxiStation), so BuildTaxi runs.</summary>
    public bool HasTaxi(int fieldId) => taxiFields.Contains(fieldId);

    /// <summary>
    /// UIMinimapEntityTaxi::Initialize: frame enabled when the field is in the server's found-taxi list, else disabled; icon
    /// taxibest when the player's level reaches TaxiCallBestDriverLevel (FUN_141b71c00), else taxi; layer taxi. Its name
    /// (s_word_taxistation) is only the tooltip: showtext stays off.
    /// </summary>
    public static Entity Taxi(bool found, bool best) => new(best ? "taxibest" : "taxi", found ? "enabled" : "disabled", "taxi", null, true, false);

    /// <summary>
    /// UIMinimapEntityTaxi::Initialize (@0x141a34890, uiminimapentity.cpp:961-980) with its house branch: in a house-privilege
    /// taxi field (CTaxiManager::FUN_14085f730) the entity is enabled with the house-taxi privilege (FUN_14050da30) and without
    /// it Initialize returns before the icon and m_visible are set: null, nothing is drawn.
    /// The re-check on a plot bought or given up (UIMinimapDialog::FUN_141a39e60 from vfunc_ugc_5/6, :1596-1612) returns unless
    /// the current field is a house-taxi field (FUN_14085f730), a field no play reaches: not player facing; the
    /// minimap's next build reads it again. The same events' UpdateReturn (the own home's mark) is MinimapController's.
    /// </summary>
    public static Entity Taxi(bool found, bool best, bool homeTaxiField, bool homePrivilege) =>
        !homeTaxiField ? Taxi(found, best) : homePrivilege ? Taxi(true, best) : null;

    /// <summary>BuildReturn's entity (uiminimapentity.cpp:2730-2745): UIMinimapEntity(4), icon s_strMyHome "my_home", layer
    /// s_strLayerMyHome "myhome", no frame, shown, no text.</summary>
    public static readonly Entity MyHome = new("my_home", "", "myhome", null, true, false);

    /// <summary>The global client's mark of an apartment building's sale post (its 0x140deebf0; not in the KMS client): a
    /// UIMinimapEntity(5) on the layer "apartment", icon "apartment", or "apartment_merat" for a contract paid in merets; no
    /// frame, shown, no text drawn beside it.</summary>
    public static Entity Apartment(bool merets) => merets ? meretApartment : mesoApartment;
    static readonly Entity mesoApartment = new("apartment", "", "apartment", null, true, false);
    static readonly Entity meretApartment = new("apartment_merat", "", "apartment", null, true, false);

    /// <summary>BuildTelescope's entity (@0x141a3df40, uiminimapentity.cpp:2791): UIMinimapEntity(3), icon and layer "telescope", state
    /// "enabled" for one whose object id is in the used list, else "disabled"; shown, no text drawn beside it.</summary>
    public static Entity Telescope(bool used) => used ? usedTelescope : freshTelescope;
    static readonly Entity usedTelescope = new("telescope", "enabled", "telescope", null, true, false);
    static readonly Entity freshTelescope = new("telescope", "disabled", "telescope", null, true, false);

    /// <summary>BuildTelescope's test: an object whose interact row gives another first use experience than the telescope's (type 3) has
    /// no mark; one without a row has it.</summary>
    public static bool TelescopeMarked(InteractObjectRow row) => row == null || row.FirstExpTelescope;

    /// <summary>The model whose entities BuildTelescope walks.</summary>
    public const string TelescopeModel = "MS2Telescope";

    /// <summary>A telescope's mark: its interact object id (property interactID) and the point. A class: a list of a
    /// struct of ours is compiled in every field load.</summary>
    public sealed record TelescopeMark(int Id, Vec3 Position);

    /// <summary>BuildTelescope (@0x141a3df40, uiminimapentity.cpp:2791): the field's MS2Telescope entities that have a mark, in the
    /// field's order.</summary>
    public static List<TelescopeMark> TelescopeMarks(IEnumerable<FieldEntity> entities, Func<InteractObjectTable> table)
    {
        var marks = new List<TelescopeMark>();
        InteractObjectTable rows = null;
        foreach (var e in entities)
        {
            if (!string.Equals(e.ModelName, TelescopeModel, StringComparison.OrdinalIgnoreCase) && !e.HasMixin(TelescopeModel)) continue;
            int id = (int)e.Number("interactID");
            if (TelescopeMarked((rows ??= table()).Get(id))) marks.Add(new(id, e.Position));
        }
        return marks;
    }

    /// <summary>UpdatePet's entity (@0x141a43ac0, uiminimapentity.cpp:2413): icon and layer "taming_pet", state "alive", shown, no
    /// guide.</summary>
    public static readonly Entity TamingPet = new("taming_pet", "alive", "taming_pet", null, true, false);

    static readonly PackCache<Dictionary<int, (string icon, int type)>> interactRows = new();

    /// <summary>The interact object row (table/interactobject.xml): its display minimapIcon ("" when none) and type.</summary>
    public (string icon, int type) InteractRow(PackSet packs, int interactId) => InteractRowOf(packs, interactId);

    /// <summary><see cref="InteractRow"/> without a minimap: the same table, read once per pack set.</summary>
    public static (string icon, int type) InteractRowOf(PackSet packs, int interactId) =>
        interactRows.GetValue(packs, InteractRows).GetValueOrDefault(interactId, ("", 0));

    /// <summary>
    /// Each &lt;interact&gt; row's id, type and first &lt;display&gt; child's minimapIcon (the last available row of an id wins,
    /// CAtlMap::SetAt at interactobjectdata.cpp:434; table/interactobject.xml and then table/interactobject_mastery.xml, as
    /// CInteractObjectData::LoadAll reads them), read once per pack set. The table is 5-6 MB of about 3600 rows with 25 children
    /// each and only these three values are read, so it is streamed (<see cref="Text.XmlRows"/>, the text and settings
    /// XDocument.Parse uses) instead of parsed into a tree.
    /// </summary>
    public static Dictionary<int, (string icon, int type)> InteractRows(PackSet packs)
    {
        var rows = new Dictionary<int, (string, int)>();
        foreach (var entry in new[] { "table/interactobject.xml", "table/interactobject_mastery.xml" })
            if (packs.Exists("Xml", entry))
                ReadInteractRows(packs.Read("Xml", entry), (loc, feat) => Ms2.Ui.FeatureElements.IsAvailable(packs, loc, feat), rows);
        return rows;
    }

    /// <summary>The rows of one interact table buffer into <paramref name="rows"/>; a later row of an id replaces the earlier.</summary>
    public static void ReadInteractRows(byte[] xml, Func<string, string, bool> available, Dictionary<int, (string icon, int type)> rows)
    {
        foreach (var r in Text.XmlRows.Elements(xml, "interact", rootChildren: true))
        {
            if (!available(r.GetAttribute("locale") ?? "", r.GetAttribute("feature") ?? ""))
                continue;
            bool ok = int.TryParse(r.GetAttribute("id"), out int id);
            int.TryParse(r.GetAttribute("type"), out int type);
            string icon = null;
            if (!r.IsEmptyElement)
            {
                using var sub = r.ReadSubtree();
                sub.Read();
                while (sub.Read())
                    if (sub.NodeType == System.Xml.XmlNodeType.Element && sub.Depth == 1 && sub.LocalName == "display" && sub.NamespaceURI.Length == 0)
                    {
                        icon = sub.GetAttribute("minimapIcon") ?? "";
                        break;
                    }
            }
            if (ok) rows[id] = (icon ?? "", type);
        }
    }

    /// <summary>BuildMapObjects: a world object tagged MS2Minimap; icon and frame = its MinimapIconFrame lower-cased, layer interact.</summary>
    public static Entity MapObject(string iconFrame)
    {
        var icon = (iconFrame ?? "").ToLowerInvariant();
        return new Entity(icon, icon, "interact", null, true, false);
    }

    /// <summary>A trigger object's mark: its id (property 0x6c37a861, TriggerObjectID), the entity and the point.</summary>
    public sealed record TriggerMark(int Id, Entity Entity, Vec3 Position);

    /// <summary>
    /// AddTrigger (@0x141a3e4e0, uiminimapentity.cpp:2818-2843): an entity with a non-empty icon property (0x6814a50e,
    /// MinimapIconFrame) gets the entity "triggerobject", layer "triggerobject", state = the icon as written (not lower-cased),
    /// no label, visible = its IsVisible (0xa0b6b179, false when unset), kept by its id. BuildTriggers (:2851-2878) walks the
    /// world's MS2TriggerMesh objects (tag 0x74b363a7) and then its MS2TriggerActor objects (0x4714f9ea); no other kind is
    /// marked. A later entity of the same id replaces the earlier in the dialog's id map (CAtlMap::SetAt), so a caller looks
    /// the mark up by the last of an id.
    /// </summary>
    public static Entity TriggerObject(string iconFrame, bool visible) => new("triggerobject", iconFrame, "triggerobject", null, visible, false);

    /// <summary>The marks BuildTriggers makes for these world entities, in its order (meshes, then actors).</summary>
    public static List<TriggerMark> TriggerMarks(IEnumerable<FieldEntity> entities)
    {
        var all = entities as IReadOnlyCollection<FieldEntity> ?? entities.ToList();
        var marks = new List<TriggerMark>();
        foreach (var model in TriggerMarkModels)
            foreach (var e in all)
                if (e.HasMixin(model) && e.Get("MinimapIconFrame") is { Length: > 0 } icon)
                    marks.Add(new TriggerMark((int)e.Number("TriggerObjectID"), TriggerObject(icon, e.Bool("IsVisible")), e.Position));
        return marks;
    }

    /// <summary>BuildTriggers' two world lists: MS2TriggerMesh (0x74b363a7) then MS2TriggerActor (0x4714f9ea).</summary>
    public static readonly string[] TriggerMarkModels = { "MS2TriggerMesh", "MS2TriggerActor" };

    /// <summary>The dungeon room table a dungeon portal's icon is read from; null = no room is found.</summary>
    public Func<DungeonRoomTable> DungeonRooms;

    /// <summary>
    /// CPortal::FUN_14169c5f0 (portal.cpp:354-383): event_portal for type 4; for type 8 the icon of the dungeon room the portal id
    /// names (an id below 100000 is a dungeon: its last room; else the room itself): boss_portal with isUseBossIcon, else dungeon,
    /// each with "_special" while the room's isTimeUp is set, and the plain portal without a room; portal for the other types.
    /// </summary>
    public string PortalIcon(int portalType, int portalId)
    {
        if (portalType == 4) return "event_portal";
        if (portalType != 8) return "portal";
        var rooms = DungeonRooms?.Invoke();
        var room = portalId < 100000 ? rooms?.GetLastRoom(unchecked((uint)portalId)) : rooms?.GetRoom(portalId);
        if (room == null) return "portal";
        bool special = room.IsTimeUp != 0;
        return room.IsUseBossIcon ? special ? "boss_portal_special" : "boss_portal" : special ? "dungeon_special" : "dungeon";
    }

    /// <summary>
    /// CPortal::GetName (@0x14169cae0, portal.cpp:387-400): string table 0x14 (stringFieldEnterance) by the portal id for type 0x11;
    /// the destination's map name; without a destination stringPortal's name of the (field, portal id) pair. Null when there is none.
    /// </summary>
    public string PortalName(int fieldId, int targetField, int portalType, int portalId)
    {
        if (portalType == 0x11) return text.SharedIds("stringfieldenterance").TryGetValue(portalId, out var room) ? room : null;
        if (targetField > 0) return MapName(targetField);
        return (portalNames ??= ReadPortalNames()).TryGetValue((fieldId, portalId), out var name) ? name : null;
    }

    Dictionary<(int Field, int Portal), string> portalNames;

    Dictionary<(int Field, int Portal), string> ReadPortalNames() =>
        PortalNames(text.RowFiles("stringportal", "v", available: true));

    /// <summary>CPortalTable::LoadNames (@0x1407301d0, portaltable.cpp:97-124): stringPortal.xml's names by (fieldID, portalID); each row sets
    /// its key, so the last row of a file wins. Of the languages' files (<paramref name="files"/>, preferred language first) the first
    /// with the key wins, and its untranslated marker gives way to another language's text, as in <see cref="GameStrings"/>' tables.</summary>
    public static Dictionary<(int Field, int Portal), string> PortalNames(IEnumerable<IEnumerable<XElement>> files)
    {
        var names = new Dictionary<(int Field, int Portal), string>();
        foreach (var file in files)
        {
            var own = new Dictionary<(int Field, int Portal), string>();
            foreach (var v in file)
                if (int.TryParse((string)v.Attribute("fieldID"), out int field) && int.TryParse((string)v.Attribute("portalID"), out int portal))
                {
                    string name = (string)v.Attribute("name") ?? "";
                    if (!own.TryGetValue((field, portal), out var had) || GameStrings.IsUntranslated(had) || !GameStrings.IsUntranslated(name))
                        own[(field, portal)] = name;
                }
            foreach (var (key, name) in own)
                if (!names.TryGetValue(key, out var had) || GameStrings.IsUntranslated(had) && !GameStrings.IsUntranslated(name))
                    names[key] = name;
        }
        return names;
    }

    /// <summary>
    /// UpdatePortal(init) for a portal of <paramref name="fieldId"/>: null for a portal into the field itself.
    /// <paramref name="shown"/> is the portal's shown state (after the quest masks); <paramref name="minimapVisible"/> its
    /// MinimapIconVisible.
    /// A housing portal (an indoor destination of a type other than 4) takes the home icon first (FUN_141a44850,
    /// uiminimapentity.cpp:3363-3405): <paramref name="homeIcon"/> is "my_home" when the destination is the player's home
    /// map, else "friend_home" when a friend's home is listed there, else empty (the npc icon then). That entity is drawn on
    /// the "home" layer, without text, as a field npc, shown by IsShown (<paramref name="homeShown"/>, else
    /// <paramref name="shown"/>), and its state is 2.
    /// A <paramref name="quest"/> (FindPortalNpc's bSpecial) goes before it: the home icon is only tried when there is none
    /// (uiminimapentity.cpp:3325-3331), and the portal is drawn as the quest npc's quest mark (FUN_141a44c00 with its first
    /// flag set: icon "quest", the quest's frame and layer and guide, shown by IsShown), state 1.
    /// </summary>
    public Entity Portal(int fieldId, int targetField, int portalType, bool shown, bool minimapVisible, string homeIcon = null, bool? homeShown = null, PortalQuest quest = null, int portalId = 0)
    {
        if (targetField == fieldId) return null;
        bool visible = minimapVisible && shown;
        string label = PortalName(fieldId, targetField, portalType, portalId);
        bool housing = targetField > 0 && IsIndoor(targetField) && portalType != 4;
        if (housing && quest != null)
            return new Entity("quest", quest.Frame, quest.Layer, label, homeShown ?? shown, true) { PortalState = 1, Guide = quest.Guide ?? "", Npc = quest.Npc, NpcQuest = true };
        if (housing && !string.IsNullOrEmpty(homeIcon))
            return new Entity(homeIcon, "", "home", null, homeShown ?? shown, true) { PortalState = 2 };
        if (housing && PortalNpc(fieldId, targetField) is { } npc)
        {
            var icon = NpcIcon(npc);     // FUN_141a44c00: the npc's icon, frame = icon, layer npc, label shown
            return new Entity(icon, icon, "npc", label, visible, true) { PortalState = 1, Npc = npc.Id };
        }
        return new Entity(PortalIcon(portalType, portalId), "", "portal", label, visible, false);
    }
}
