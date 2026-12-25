using Ms2.Formats.Text;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;

namespace Ms2.Quest;

/// <summary>
/// A field's exploration goals, the field mission panel of the quest guide (UIQuestGuideDialog::FUN_141aaddb0): the
/// field mission quests (questType 4) of the field, or of its parent when it has one (CFieldMetaTable::GetParentField),
/// and each condition's text with the character's count. Without a record of the quest the goal is unmet and its count is
/// 0 (FUN_1416e6900 with no CQuest).
/// </summary>
public sealed class FieldMissions
{
    /// <summary>A field mission quest: its id and each condition's type name and goal (m_nGoal, the condition's value).</summary>
    public sealed record Mission(int QuestId, (string Type, long Goal)[] Conditions);

    /// <summary>A quest's description row (FUN_1416e4590): the manual text per condition and the count flag per condition.</summary>
    public sealed record Description(string[] Manual, int[] Counts);

    readonly SortedDictionary<int, Mission> quests = new();
    readonly Dictionary<int, List<int>> byMap = new();          // QuestDataTable m_1f8: the first progressMap id -> quest ids
    readonly Dictionary<int, Description> descriptions = new();
    public ReservedWords Words = new();
    /// <summary>stringcommon s_quest_desc_with_count ("{0} ({1}/{2})"); null leaves the counts off.</summary>
    public string CountFormat;

    readonly string locale;
    Func<string, bool> featureOn;

    public FieldMissions(string locale, Func<string, bool> featureOn)
    {
        this.locale = locale;
        this.featureOn = featureOn ?? (_ => true);
    }

    /// <summary>
    /// Everything from the client data: the quests (quest/*.xml), the description rows and string tables of the first
    /// language that has them (string/&lt;lang&gt;/questdescription*.xml), and the count format (stringcommon).
    /// <paramref name="words"/>, when given, is a table set already read from the same packs, languages, locale and features
    /// (the quest table's): its reserved word tables are used instead of reading them again (they are not changed after
    /// loading).
    /// </summary>
    public static FieldMissions Load(PackSet packs, string[] languages, string locale, Func<string, bool> featureOn, ReservedWords words = null)
    {
        var m = new FieldMissions(locale, featureOn);
        languages = Ms2.Formats.World.GameStrings.WithOwnFolder(packs, languages);
        var names = packs.List("Xml").ToList();
        foreach (var entry in names.Where(n => n.StartsWith("quest/", StringComparison.OrdinalIgnoreCase)
                                            && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            // only field missions are indexed; the marker is ASCII, so it is in the bytes exactly when it is in the UTF-8 text
            var bytes = packs.Read("Xml", entry);
            if (bytes.AsSpan().IndexOf(QuestType4) < 0) continue;
            try { m.AddQuests(Parse(Encoding.UTF8.GetString(bytes)), packs); } catch (System.Xml.XmlException) { }
        }
        m.BuildIndex();

        var wanted = new HashSet<int>(m.quests.Keys);
        foreach (var lang in languages)
        {
            var rows = new Dictionary<int, Description>();
            string start = $"string/{lang}/questdescription";
            foreach (var entry in names.Where(n => n.StartsWith(start, StringComparison.OrdinalIgnoreCase)
                                                && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.Ordinal))
            {
                XDocument doc;
                try { doc = Parse(PackXml.Text(packs.Read("Xml", entry))); } catch (System.Xml.XmlException) { continue; }
                m.AddDescriptions(doc, rows, wanted);
            }
            foreach (var (id, d) in rows)
            {
                if (!m.descriptions.TryGetValue(id, out var had)) m.descriptions[id] = d;
                else if (HasMarker(had) && d.Manual.Length > 0 && !HasMarker(d)) m.descriptions[id] = had with { Manual = d.Manual };   // a marker takes the next language's text
            }
        }
        m.ClearMarkers();

        if (words != null) m.Words.ShareTables(words);
        else
            foreach (var (table, file) in ReservedWords.Tables)
                foreach (var lang in languages)
                {
                    string entry = $"string/{lang}/{file}.xml";
                    if (!packs.Exists("Xml", entry)) continue;
                    m.Words.AddTable(table, packs.Read("Xml", entry), m.Available, fillOnly: true);
                }
        if (words == null) { m.Words.AddGameStringTables(packs, languages); m.Words.BuildPlurals(languages); m.Words.ResolveTables(); }

        foreach (var lang in languages)
        {
            string entry = $"string/{lang}/stringcommon.xml";
            if (!packs.Exists("Xml", entry)) continue;
            // the first such key (Descendants, FirstOrDefault); the whole file is read, so a malformed one throws as the parse did
            bool found = false;
            string value = null;
            foreach (var k in Ms2.Formats.Text.XmlRows.Elements(packs.Read("Xml", entry), "key"))
                if (!found && k.GetAttribute("id") == "s_quest_desc_with_count") { found = true; value = k.GetAttribute("value"); }
            if (found) { m.CountFormat = value?.Replace("\\n", "\n"); break; }
        }
        return m;
    }

    /// <summary>
    /// <see cref="Load(PackSet, string[], string, Func{string, bool}, ReservedWords)"/> with the features named in
    /// <paramref name="featuresOff"/> off and the quest table's <paramref name="words"/>, from the install's cache when it holds
    /// this load (<see cref="CacheStore.Of"/>; else parsed, and cached). The file holds no word tables: they are the quest
    /// table's, shared after the read as the parse shares them.
    /// </summary>
    public static FieldMissions Load(PackSet packs, string[] languages, string locale, IReadOnlyCollection<string> featuresOff, ReservedWords words)
    {
        var featureOn = QuestTable.FeatureOn(featuresOff);
        if (words == null) return Load(packs, languages, locale, featureOn);
        var m = CacheStore.Load(packs, "missions", QuestTable.CacheConfig(languages, locale, featuresOff), QuestTable.CacheBuild,
                                () => Load(packs, languages, locale, featureOn, new ReservedWords()), t => t.featureOn = featureOn);
        m.Words.ShareTables(words);
        return m;
    }

    /// <summary>Writes the cache file of this load when it is missing (the setup step).</summary>
    public static bool BuildCache(PackSet packs, string[] languages, string locale, IReadOnlyCollection<string> featuresOff, CacheStore cache) =>
        cache.Ensure("missions", QuestTable.CacheConfig(languages, locale, featuresOff), QuestTable.CacheBuild,
                     () => Load(packs, languages, locale, QuestTable.FeatureOn(featuresOff), new ReservedWords()));

    /// <summary>
    /// <see cref="Load(PackSet, string[], string, Func{string, bool}, ReservedWords)"/> with only the features named in
    /// <paramref name="featuresOn"/> on (CFeatureManager::IsFeatureEnabledByName, featuremanager.cpp:832) and the quest
    /// table's <paramref name="words"/>, from the install's cache when it holds this load (<see cref="CacheStore.Of"/>; else
    /// parsed, and cached).
    /// </summary>
    public static FieldMissions LoadEnabled(PackSet packs, string[] languages, string locale, IReadOnlyCollection<string> featuresOn, ReservedWords words)
    {
        var featureOn = QuestTable.FeatureIn(featuresOn);
        if (words == null) return Load(packs, languages, locale, featureOn);
        var m = CacheStore.Load(packs, "missions", QuestTable.CacheConfigEnabled(languages, locale, featuresOn), QuestTable.CacheBuild,
                                () => Load(packs, languages, locale, featureOn, new ReservedWords()), t => t.featureOn = featureOn);
        m.Words.ShareTables(words);
        return m;
    }

    /// <summary>Writes the cache file of an enabled-feature load when it is missing (the setup step).</summary>
    public static bool BuildCacheEnabled(PackSet packs, string[] languages, string locale, IReadOnlyCollection<string> featuresOn, CacheStore cache) =>
        cache.Ensure("missions", QuestTable.CacheConfigEnabled(languages, locale, featuresOn), QuestTable.CacheBuild,
                     () => Load(packs, languages, locale, QuestTable.FeatureIn(featuresOn), new ReservedWords()));

    /// <summary>
    /// IsElementAvailable (commonutil.cpp): a non-empty locale other than the client's skips the element, as does a
    /// feature that is off.
    /// </summary>
    public bool Available(XElement e) => Available((string)e.Attribute("locale"), (string)e.Attribute("feature"));

    /// <summary><see cref="Available(XElement)"/> on the element's locale and feature attributes (null when missing).</summary>
    public bool Available(string loc, string feature)
    {
        if (!string.IsNullOrEmpty(loc) && !string.Equals(loc, locale, StringComparison.OrdinalIgnoreCase)) return false;
        return string.IsNullOrEmpty(feature) || featureOn(feature);
    }

    /// <summary>
    /// One quest file: the one &lt;environment&gt; block the client uses (FUN_14028f8d0, commonutil.cpp:1064: of the blocks
    /// that pass on locale and feature, <see cref="PickEnvironment"/>) and its &lt;quest&gt; elements; a file without
    /// &lt;environment&gt; blocks is read whole. A quest already read keeps its first definition (m_quests.insert).
    /// Conditions whose type the client does not know would be dropped (CConditionCommonData::Load); every type the field
    /// missions use is a known one. <paramref name="packs"/> gives the feature levels when two blocks name different
    /// features (null: every feature is level 0).
    /// </summary>
    public void AddQuests(XDocument doc, PackSet packs = null)
    {
        var root = doc.Root;
        if (root == null) return;
        XElement picked = null;
        bool hasEnvironment = false;
        foreach (var e in root.Elements("environment"))
        {
            hasEnvironment = true;
            if (Available(e)) picked = picked == null ? e : PickEnvironment(packs, picked, e);
        }
        var blocks = !hasEnvironment ? new[] { root } : picked == null ? Array.Empty<XElement>() : new[] { picked };
        foreach (var env in blocks)
            foreach (var q in env.Elements("quest"))
            {
                if (!Available(q)) continue;
                var basic = q.Element("basic");
                int id = Int((string)basic?.Attribute("questID"));
                if (id == 0 || Int((string)basic.Attribute("questType")) != 4 || quests.ContainsKey(id)) continue;
                var conds = q.Elements("condition")
                    .Select(c => ((string)c.Attribute("type") ?? "", Goal((string)c.Attribute("value"))))
                    .Where(c => c.Item1.Length > 0).ToArray();
                var fields = Tokens((string)q.Element("progressMap")?.Attribute("progressMap"), ",").Select(Int).ToArray();
                quests[id] = new Mission(id, conds);
                firstField[id] = fields.Length > 0 ? fields[0] : 0;
                hasField[id] = fields.Length > 0;
            }
    }

    /// <summary>
    /// CFeatureManager::SelectFeatureElement, the fold of FUN_14028f8d0 over the available blocks: of two features the
    /// higher level wins (equal levels: the ordinally greater name, SelectHigherLevelFeatureName); of one feature the
    /// client's locale wins, else the empty one, else the kept block <paramref name="a"/>.
    /// </summary>
    XElement PickEnvironment(PackSet packs, XElement a, XElement b)
    {
        string fa = (string)a.Attribute("feature") ?? "", fb = (string)b.Attribute("feature") ?? "";
        if (fa != fb)
        {
            int la = packs == null ? 0 : Ms2.Ui.LobbyFeatures.LevelOf(packs, fa), lb = packs == null ? 0 : Ms2.Ui.LobbyFeatures.LevelOf(packs, fb);
            return la > lb || (la == lb && string.CompareOrdinal(fa, fb) > 0) ? a : b;
        }
        string xa = (string)a.Attribute("locale") ?? "", xb = (string)b.Attribute("locale") ?? "";
        if (string.Equals(xa, xb, StringComparison.OrdinalIgnoreCase)) return a;
        if (string.Equals(xa, locale, StringComparison.OrdinalIgnoreCase)) return a;
        if (string.Equals(xb, locale, StringComparison.OrdinalIgnoreCase)) return b;
        return xa == "" ? a : xb == "" ? b : a;
    }

    readonly Dictionary<int, int> firstField = new();
    readonly Dictionary<int, bool> hasField = new();

    /// <summary>BuildIndexes (questdata.cpp): a questType 4 quest goes under its first progressMap field, in quest id order.</summary>
    public void BuildIndex()
    {
        byMap.Clear();
        foreach (var id in quests.Keys)
        {
            if (!hasField[id]) continue;
            if (!byMap.TryGetValue(firstField[id], out var l)) byMap[firstField[id]] = l = new List<int>();
            l.Add(id);
        }
    }

    /// <summary>
    /// The &lt;quest&gt; rows of one description file (FUN_1416e4590): a row whose feature is off is skipped and the last
    /// row of a quest wins. manual and count are split on "|" (empty parts dropped, as CString::Tokenize), each manual
    /// trimmed on the right, and the object words replaced (FUN_1416e43d0). The KR client's file holds the rows of its own
    /// locale (string/kr/questdescription_final.xml has no other locale's rows), so the split files' rows of another
    /// locale are skipped too.
    /// </summary>
    public void AddDescriptions(XDocument doc, Dictionary<int, Description> into, ISet<int> wanted = null)
    {
        foreach (var q in doc.Root?.Elements("quest") ?? Enumerable.Empty<XElement>())
        {
            if (!Available(q)) continue;
            int id = Int((string)q.Attribute("questID"));
            if (wanted != null && !wanted.Contains(id)) continue;
            var manual = Tokens((string)q.Attribute("manual"), "|").Select(s => s.TrimEnd()).ToArray();
            var counts = Tokens((string)q.Attribute("count"), "|").Select(Int).ToArray();
            into[id] = new Description(manual, counts);
        }
    }

    public void AddDescriptions(XDocument doc)
    {
        AddDescriptions(doc, descriptions);
        ClearMarkers();
    }

    static bool HasMarker(Description d) => d.Manual.Any(Ms2.Formats.World.GameStrings.IsUntranslated);

    /// <summary>An objective text no language has real text for (GameStrings.IsUntranslated) is no line, never the raw key.</summary>
    void ClearMarkers()
    {
        foreach (var id in descriptions.Where(kv => HasMarker(kv.Value)).Select(kv => kv.Key).ToList())
            descriptions[id] = descriptions[id] with { Manual = Array.Empty<string>() };
    }

    /// <summary>QuestDataTable::CollectQuestsByType(4) (questdata.cpp:1875): the number of field mission quests.</summary>
    public int QuestCount => quests.Count;

    /// <summary>A field mission quest as read, null when none.</summary>
    public Mission Quest(int id) => quests.TryGetValue(id, out var q) ? q : null;

    /// <summary>The quest ids of a field's missions (GetQuestIdsByMap), empty when none.</summary>
    public IReadOnlyList<int> QuestIds(int mapId) => byMap.TryGetValue(mapId, out var l) ? l : Array.Empty<int>();

    /// <summary>
    /// FUN_141aaddb0 (uiquesteventlistener.cpp:1096): the parent field's missions when the field has a parent, every
    /// condition of each quest in order; a condition is met when the character's record of the quest is rewarded or its
    /// progress reaches the goal (none without a record). Empty when the field has none (the panel is not added).
    /// </summary>
    public List<(string Text, bool Satisfied)> Goals(int fieldId, Func<int, int?> parentField = null, IQuestState state = null)
    {
        int mapId = parentField?.Invoke(fieldId) ?? fieldId;
        var goals = new List<(string, bool)>();
        foreach (int id in QuestIds(mapId))
        {
            var r = state?.Get(id);
            for (int j = 0; j < quests[id].Conditions.Length; j++)
            {
                bool met = r != null && (r.IsRewarded || (r.Progress != null && j < r.Progress.Length && r.Progress[j] >= quests[id].Conditions[j].Goal));
                goals.Add((ConditionText(id, j, r), met));
            }
        }
        return goals;
    }

    /// <summary>
    /// CQuestUIData::GetConditionText: the condition's manual text (object words already replaced) with
    /// FUN_1416e6900's count suffix (questuidata.cpp:529), "{text} ({current}/{goal})" with the stringcommon format: the
    /// goal when the record is rewarded, else the condition's progress, held to 0..goal; 0 without a record. A manual
    /// whose count is 0 has no suffix. Every field mission has a manual for each condition, so the per-type texts
    /// (s_condTexts) are not needed: a condition without one comes back empty.
    /// </summary>
    public string ConditionText(int questId, int index, QuestRecord record = null)
    {
        if (!quests.TryGetValue(questId, out var q) || index >= q.Conditions.Length) return "";
        descriptions.TryGetValue(questId, out var d);
        string manual = d != null && index < d.Manual.Length ? Words.ReplaceObjectWords(d.Manual[index]) : "";
        if (manual.Length == 0) return "";
        int count = d != null && index < d.Counts.Length ? d.Counts[index] : 0;
        if (count == 0 || CountFormat == null) return manual;
        long goal = q.Conditions[index].Goal, current = 0;
        if (record != null)
        {
            current = record.IsRewarded ? goal : record.Progress != null && index < record.Progress.Length ? record.Progress[index] : 0;
            if (current < 0) current = 0;
            if (current > goal) current = goal;
        }
        return CountFormat.Replace("{0}", manual).Replace("{1}", current.ToString(CultureInfo.InvariantCulture))
                          .Replace("{2}", goal.ToString(CultureInfo.InvariantCulture));
    }

    // ---- helpers --------------------------------------------------------------------------------------------------

    static readonly byte[] QuestType4 = Encoding.ASCII.GetBytes("questType=\"4\"");

    static XDocument Parse(string text) => XDocument.Parse(text.TrimStart('﻿'));

    /// <summary>CString::Tokenize: the parts between any of the separator characters, empty parts dropped.</summary>
    public static string[] Tokens(string s, string separators) =>
        (s ?? "").Split(separators.ToCharArray(), StringSplitOptions.RemoveEmptyEntries);

    /// <summary>atoi: leading spaces, a sign and the digits, 0 when none.</summary>
    public static int Int(string s) => (int)Long(s);

    /// <summary>
    /// A condition's goal from its "value" attribute (null when missing): CConditionCommonData's constructor sets m_nGoal to 1
    /// (conditionutil.cpp:287) and Load writes it only when XmlQueryInt succeeds (tinyxmlhelper.cpp:57-63), which TinyXML's
    /// QueryIntAttribute does only when sscanf "%d" reads a number; a missing value, an empty one or one without digits keeps 1.
    /// </summary>
    public static long Goal(string value)
    {
        if (value == null) return 1;
        int i = 0;
        while (i < value.Length && char.IsWhiteSpace(value[i])) i++;
        if (i < value.Length && (value[i] == '-' || value[i] == '+')) i++;
        return i < value.Length && value[i] >= '0' && value[i] <= '9' ? Long(value) : 1;
    }

    public static long Long(string s)
    {
        if (s == null) return 0;
        int i = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        bool neg = false;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) neg = s[i++] == '-';
        long v = 0;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9') v = v * 10 + (s[i++] - '0');
        return neg ? -v : v;
    }
}

/// <summary>
/// CReservedWordTable's object words (ReplaceObjectWords, reservedwordtable.cpp) that quest descriptions use, over the
/// CStringTable tables (Table/string.xml: 1 itemName, 2 npcName, 3 mapName, 19 npcTitle, 61 npcNamePlural). The plural
/// words read the plural tables, or in a language without plurals the singular ones (<see cref="BuildPlurals"/>).
/// </summary>
public sealed partial class ReservedWords
{
    public const int ItemName = 1, NpcName = 2, MapName = 3, InteractObjectAction = 11, LiftableTargetBox = 12, RegionName = 18, NpcTitle = 19, FieldEnterance = 20,
                     AchieveName = 24, ContinentName = 25, IslandName = 26, NpcNamePlural = 61, ItemNamePlural = 62,
                     PetCollectGroupName = 65, SkillName = 4, JobName = 6, NpcFunctionName = 10, MasteryRecipeName = 0x2f,
                     MasteryRecipeNamePlural = 0x4e, SpecialQuestType = 0x50;

    public static readonly (int Table, string File)[] Tables =
    {
        (ItemName, "itemname"), (NpcName, "npcname"), (MapName, "mapname"), (NpcTitle, "npctitle"),
        (NpcNamePlural, "npcnameplural"), (RegionName, "regionname"), (FieldEnterance, "stringfieldenterance"),
        (AchieveName, "achievename"), (ContinentName, "continentname"), (IslandName, "islandname"),
        (ItemNamePlural, "itemnameplural"), (PetCollectGroupName, "petcollectgroupname"),
        (InteractObjectAction, "stringinteractobjectaction"), (LiftableTargetBox, "stringliftabletargetbox"),
    };

    /// <summary>
    /// The string tables the words $skill, $job, $npcFunction, $masteryRecipe and $masteryRecipePlural read (string tables 4, 6,
    /// 10, 0x2f and 0x4e), and GetQuestTitle's quest kinds (0x50 SpecialQuestType), read through GameStrings.Table since the data may keep a table in several numbered files.
    /// </summary>
    public static readonly (int Table, string File)[] GameStringTables =
    {
        (SkillName, "skillname"), (JobName, "jobname"), (NpcFunctionName, "npcfunctionname"),
        (MasteryRecipeName, "stringmasteryreceipename"), (MasteryRecipeNamePlural, "stringmasteryreceipenameplural"),
        (SpecialQuestType, "specialquesttype"),
    };

    /// <summary>
    /// Reads <see cref="GameStringTables"/> into this table (the rows of the preferred language first, as GameStrings.Table gives
    /// them). The client keeps every available row with text as it stands (LoadNames, FUN_141814310, stringtable.cpp:1076-1106)
    /// from its kr folder, which holds no localisation marker in these tables; a marker row of another folder reads as the next
    /// language's text or none (GameStrings.Table drops it), the rule
    /// <see cref="AddTable(int, XDocument, Func{XElement, bool}, bool)"/> keeps.
    /// </summary>
    public void AddGameStringTables(Ms2.Formats.Pack.PackSet packs, string[] languages)
    {
        var strings = new Ms2.Formats.World.GameStrings(packs, languages);
        foreach (var (table, file) in GameStringTables)
        {
            var d = tables.TryGetValue(table, out var had) ? had : tables[table] = new Dictionary<long, string>();
            foreach (var (id, name) in strings.Table(file, "name"))
                if (!string.IsNullOrEmpty(name)) d.TryAdd((uint)FieldMissions.Long(id), name.Replace("\\n", "\n"));
        }
    }

    /// <summary>
    /// The plural item and npc names of an English client, as GameStrings.Table gives them: a row that is the data's marker
    /// ("&lt;Korean name&gt;:s", ":s") or Hangul is built from the singular name (GameStrings.PluralName), so the quest texts
    /// read the same plural as every other surface. In Korean, Japanese and Chinese the client's plural words read the singular
    /// names (Rw_ItemPlural, Rw_NpcPlural and Rw_NpcNamePlural for languages 0, 1 and 3, reservedwordtable.cpp:575-630 and
    /// 847-851), so the plural tables are the singular ones there; $masteryRecipePlural reads its own table in every language.
    /// After the tables are read, before <see cref="ResolveTables"/>.
    /// </summary>
    public void BuildPlurals(string[] languages)
    {
        if (languages.Length == 0) return;
        bool singularOnly = !Ms2.Formats.World.GameStrings.ReadsPlurals(languages[0]);
        foreach (var (plural, singular) in new[] { (NpcNamePlural, NpcName), (ItemNamePlural, ItemName) })
            if (singularOnly)
            {
                if (tables.TryGetValue(singular, out var names)) tables[plural] = names;
            }
            else if (tables.TryGetValue(plural, out var d))
                foreach (var id in d.Where(kv => !Ms2.Formats.World.GameStrings.IsPluralName(kv.Value)).Select(kv => kv.Key).ToList())
                    d[id] = Ms2.Formats.World.GameStrings.PluralName(d[id], Get(singular, id));
    }

    /// <summary>
    /// CStringTable::Load (@0x141810f70, stringtable.cpp:640) runs ReplaceObjectWords on every table's rows, so an item or npc
    /// name that holds a word ("$npcName:40000022$'s Satchel") reads replaced wherever a quest text takes it. The rows with a "$"
    /// are replaced in place, once, after the tables are read. While a row is replaced it reads as empty, so a row that names
    /// itself gets an empty text for that word instead of a scan that never ends (the client's scan would not end on such a row;
    /// the data has none).
    /// </summary>
    public void ResolveTables()
    {
        foreach (var d in tables.Values)
            foreach (var id in d.Where(kv => kv.Value.Contains('$')).Select(kv => kv.Key).ToList())
            {
                string had = d[id];
                d[id] = "";
                d[id] = ReplaceObjectWords(had);
            }
    }

    /// <summary>GetQuestName for the $quest word (Rw_Quest); empty when unset.</summary>
    public Func<int, string> QuestName;

    readonly Dictionary<int, Dictionary<long, string>> tables = new();

    /// <summary>
    /// One string file (LoadNames, FUN_141814310 @0x141814310): every available key's name by id that has text (an empty row is not
    /// kept, stringtable.cpp:1102, so it never hides a later language's text), "\n" written as backslash-n turned into a line
    /// break; a later key of the same id wins. With <paramref name="fillOnly"/> an id an earlier language had is kept. A
    /// localisation marker (GameStrings.IsUntranslated) is not kept either, the rule GameStrings.Table follows: a later
    /// language's text fills the id, else it has none, never the raw key.
    /// </summary>
    public void AddTable(int table, XDocument doc, Func<XElement, bool> available, bool fillOnly = false)
    {
        if (!tables.TryGetValue(table, out var d)) tables[table] = d = new Dictionary<long, string>();
        var file = new Dictionary<long, string>();
        foreach (var k in doc.Root?.Elements("key") ?? Enumerable.Empty<XElement>())
        {
            if (available != null && !available(k)) continue;
            string name = (string)k.Attribute("name");
            if (string.IsNullOrEmpty(name)) continue;      // stringtable.cpp:1102: a row with no text is not kept
            if (Ms2.Formats.World.GameStrings.IsUntranslated(name)) continue;   // a marker is no text: a later language's text or none
            file[(uint)FieldMissions.Long((string)k.Attribute("id"))] = name.Replace("\\n", "\n");
        }
        foreach (var (id, s) in file) if (!fillOnly || !d.ContainsKey(id)) d[id] = s;
    }

    /// <summary>
    /// <see cref="AddTable(int, XDocument, Func{XElement, bool}, bool)"/> on the file's bytes, read as rows (XmlRows) without
    /// building the document; <paramref name="available"/> is IsElementAvailable on a key's locale and feature.
    /// </summary>
    public void AddTable(int table, byte[] xml, Func<string, string, bool> available, bool fillOnly = false)
    {
        if (!tables.TryGetValue(table, out var d)) tables[table] = d = new Dictionary<long, string>();
        var file = new Dictionary<long, string>();
        foreach (var k in Ms2.Formats.Text.XmlRows.Elements(xml, "key", rootChildren: true))
        {
            if (available != null && !available(k.GetAttribute("locale"), k.GetAttribute("feature"))) continue;
            string name = k.GetAttribute("name");
            if (string.IsNullOrEmpty(name)) continue;      // stringtable.cpp:1102: a row with no text is not kept
            if (Ms2.Formats.World.GameStrings.IsUntranslated(name)) continue;   // a marker is no text: a later language's text or none
            file[(uint)FieldMissions.Long(k.GetAttribute("id"))] = name.Replace("\\n", "\n");
        }
        foreach (var (id, s) in file) if (!fillOnly || !d.ContainsKey(id)) d[id] = s;
    }

    /// <summary>The reserved word tables of <paramref name="from"/>, shared (both read the same files; neither changes them
    /// after loading).</summary>
    public void ShareTables(ReservedWords from)
    {
        foreach (var (table, d) in from.tables) tables[table] = d;
    }

    /// <summary>CStringTable::FUN_141811980: the text, empty when the table or id has none.</summary>
    public string Get(int table, long id) => tables.TryGetValue(table, out var d) && d.TryGetValue((uint)id, out var s) ? s : "";

    /// <summary>
    /// FUN_1416fc320 over the object words: each "$name:arg$" whose name is a known word is replaced and the scan goes on
    /// from the same place; an unknown one is left and skipped.
    /// </summary>
    public string ReplaceObjectWords(string str) => Scan(str, ObjectWord);

    /// <summary>The scan of FUN_1416fc320 shared by the word maps: <paramref name="word"/> gets (token, name, argument, whole text) and returns the replacement, or null for an unknown word.</summary>
    string Scan(string str, Func<string, string, string, string, string> word)
    {
        if (str == null || !str.Contains('$')) return str ?? "";     // most names have no word in them
        var s = new StringBuilder(str);
        int pos = 0;
        while ((pos = IndexOf(s, '$', pos)) != -1)
        {
            int end = IndexOf(s, '$', pos + 1);
            if (end == -1) break;
            string token = s.ToString(pos, end - pos + 1);
            string outText = word(token, TokenName(token), TokenArgument(token), s.ToString());
            if (outText == null) { pos = end + 1; continue; }
            s.Remove(pos, end - pos + 1).Insert(pos, outText);
        }
        return s.ToString();
    }

    /// <summary>m_mapObject: the word's replacement, or null when it is not an object word.</summary>
    string ObjectWord(string token, string name, string arg, string whole) => name switch
            {
                "$item" => Get(ItemName, FieldMissions.Int(arg)),
                "$map" => Get(MapName, FieldMissions.Int(arg)),
                "$npc" => NpcFullName(FieldMissions.Int(arg)),
                "$npcName" => Get(NpcName, FieldMissions.Int(arg)),
                "$npcNamePlural" => Get(NpcNamePlural, FieldMissions.Int(arg)),
                "$itemPlural" => Get(ItemNamePlural, FieldMissions.Int(arg)),
                "$npcPlural" => NpcPluralName(FieldMissions.Int(arg)),
                "$achieve" => FieldMissions.Int(arg) == 0 ? "" : Get(AchieveName, FieldMissions.Int(arg)),
                "$dungeonTitle" => FieldMissions.Int(arg) == 0 ? "" : Get(FieldEnterance, FieldMissions.Int(arg)),
                "$quest" => FieldMissions.Int(arg) == 0 ? "" : QuestName?.Invoke(FieldMissions.Int(arg)) ?? "",
                "$petCollectGroup" => Get(PetCollectGroupName, FieldMissions.Int(arg)),
                "$skill" => Get(SkillName, FieldMissions.Int(arg)),
                "$npcTitle" => Get(NpcTitle, FieldMissions.Int(arg)),
                "$npcFunction" => Get(NpcFunctionName, FieldMissions.Int(arg)),
                "$job" => Get(JobName, FieldMissions.Int(arg)),
                "$masteryRecipe" => Get(MasteryRecipeName, FieldMissions.Int(arg)),
                "$masteryRecipePlural" => Get(MasteryRecipeNamePlural, FieldMissions.Int(arg)),
                "$pp2" => Ms2.Formats.World.ReservedWords.Pp2(token, arg, whole),
                "$pp" => Ppr(token, arg, whole),
                "$maview" => Ms2.Formats.World.ReservedWords.Maview(token, arg, whole),
                "$externalWeb" => Ms2.Formats.World.ReservedWords.ExternalWeb(token, arg, whole),
                _ => null,
            };

    /// <summary>
    /// ReplaceValueWords (FUN_1416fc320 over m_mapValue) for the words that need no player or dialog state: "$pp" and
    /// "$ppr" (Rw_Ppr). The others ($MyPCHp, $MyPCName, $MyPCLevel, $paneltyPrice, $pp2, the roulette words, $male,
    /// $female, $key) are left as they are; no quest or chapter name uses them.
    /// </summary>
    public string ReplaceValueWords(string str)
    {
        if (str == null || !str.Contains('$')) return str ?? "";     // most names have no word in them
        var s = new StringBuilder(str);
        int pos = 0;
        while ((pos = IndexOf(s, '$', pos)) != -1)
        {
            int end = IndexOf(s, '$', pos + 1);
            if (end == -1) break;
            string token = s.ToString(pos, end - pos + 1);
            string name = TokenName(token);
            if (name != "$pp" && name != "$ppr") { pos = end + 1; continue; }
            s.Remove(pos, end - pos + 1).Insert(pos, Ppr(token, TokenArgument(token), s.ToString()));
        }
        return s.ToString();
    }

    /// <summary>FUN_141700820 ($npcPlural): "&lt;title&gt; &lt;plural name&gt;", or the plural name alone without a title.</summary>
    public string NpcPluralName(long id)
    {
        string title = Get(NpcTitle, id), name = Get(NpcNamePlural, id);
        return title.Length != 0 ? title + " " + name : name;
    }

    /// <summary>FUN_1401aa6a0: "&lt;title&gt; &lt;name&gt;", or the name alone when the npc has no title.</summary>
    public string NpcFullName(long id)
    {
        string title = Get(NpcTitle, id), name = Get(NpcName, id);
        return title.Length != 0 ? title + " " + name : name;
    }

    /// <summary>GetTokenName: up to the colon, else the token without its closing "$".</summary>
    public static string TokenName(string t)
    {
        int c = t.IndexOf(':');
        return c != -1 ? t[..c] : t[..^1];
    }

    /// <summary>GetTokenArgument: between the colon and the closing "$", empty without a colon.</summary>
    public static string TokenArgument(string t)
    {
        int c = t.IndexOf(':');
        return c != -1 ? t.Substring(c + 1, t.Length - c - 2) : "";
    }

    /// <summary>
    /// Rw_Ppr, the Korean particle: the text is split on "$" and space, and the part before this token's part picks the
    /// first form when its last letter has no final consonant (GetFinalConsonantType != 1), else the second. Without
    /// such a part the token stays, without its "$".
    /// </summary>
    static string Ppr(string token, string arg, string whole)
    {
        string outText = token.Replace("$", "");
        var words = FieldMissions.Tokens(whole, "$ ");
        for (int i = 1; i < words.Length; i++)
        {
            if (words[i] != outText) continue;
            string prev = StripTags(words[i - 1]).Replace("]", "").Replace(")", "");
            if (prev.Length < 1) continue;
            var forms = FieldMissions.Tokens(arg, ", ");
            if (forms.Length != 2) return outText;
            return FinalConsonantType(prev[^1]) != 1 ? forms[0] : forms[1];
        }
        return outText;
    }

    /// <summary>GetFinalConsonantType: 0 no final consonant, 1 a final consonant (Hangul syllables and digits), 2 other.</summary>
    public static int FinalConsonantType(char c)
    {
        if (c >= 0xac00 && c <= 0xd7a3) return (c - 0xac00) % 28 == 0 ? 0 : 1;
        if (c >= '0' && c <= '9') return c is '2' or '4' or '5' or '9' ? 0 : 1;
        return 2;
    }

    /// <summary>StripTags (localizedtexthelpers): each "&lt;" up to the next "&gt;" taken out, until one has no "&gt;".</summary>
    static string StripTags(string s)
    {
        int open;
        while ((open = s.IndexOf('<')) != -1)
        {
            int close = s.IndexOf('>', open + 1);
            if (close == -1) break;
            s = s.Remove(open, close - open + 1);
        }
        return s;
    }

    static int IndexOf(StringBuilder s, char c, int from)
    {
        for (int i = Math.Max(0, from); i < s.Length; i++) if (s[i] == c) return i;
        return -1;
    }
}
