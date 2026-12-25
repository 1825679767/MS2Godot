using Ms2.Formats.Text;
using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2.Quest;

/// <summary>
/// One quest's static data, the parts of CQuestData (CQuestData::Load, questdata.cpp) the quest log reads.
/// </summary>
public sealed class QuestData
{
    public int Id;
    /// <summary>basic questType (FUN_14074b050): 0 epic, 1 world, 2 event, 4 field mission, 6, 8 field, 9 alliance.</summary>
    public int Type;
    /// <summary>basic repeatable (m_20, FUN_14074b070): 1 repeatable, 2 daily, 3 weekly.</summary>
    public int Repeat;
    /// <summary>basic standardLevel (m_level).</summary>
    public int Level;
    /// <summary>basic chapterID (m_28).</summary>
    public int Chapter;
    /// <summary>basic locking (m_30).</summary>
    public bool Locking;
    /// <summary>basic tabIndex (m_48), -1 when absent.</summary>
    public int TabIndex = -1;
    /// <summary>basic forceRegistGuide (m_31).</summary>
    public bool ForceRegist;
    /// <summary>basic exceptChapterClear (m_2f).</summary>
    public bool ExceptChapterClear;
    /// <summary>basic account (m_2c, questdata.cpp:1289): an account quest.</summary>
    public bool Account;
    /// <summary>basic property bits (m_54, ParseProperty): 0 special, 1 hidebeginablelist, 2 availablecompletionticket, 3 HideWorldMap.</summary>
    public int Properties;
    /// <summary>
    /// &lt;notify&gt; completeUiEffect (m_2d0.m_id, questdata.cpp:1316; Parse_140219300 commonenum.cpp:514): the UIMassiveEvent
    /// banner kind shown when the quest completes: lose 0, gameover 1, winner 2, bonus 3, draw 4, success 5, notice 6; -1 when the
    /// attribute is absent or any other text (the quest shows no banner).
    /// </summary>
    public int CompleteUiEffect = -1;
    /// <summary>start npc (m_2e8).</summary>
    public int StartNpc;
    /// <summary>m_2ec: &lt;complete npc&gt;, the npc the quest is completed at.</summary>
    public int CompleteNpc;
    /// <summary>require quest / selectableQuest (m_require.m_quest / m_selectableQuest).</summary>
    public uint[] RequireQuest = Array.Empty<uint>(), SelectableQuest = Array.Empty<uint>();
    /// <summary>
    /// m_require.m_followingQuests (FUN_1407503f0): the quests that require this one, then those that may select it, each
    /// added once per list in quest id order.
    /// </summary>
    public readonly List<uint> Following = new();
    /// <summary>m_require.m_requiredBy (FUN_1407503f0, questdata.cpp:2585-2587): the quests that require this one, each added
    /// once, in quest id order.</summary>
    public readonly List<uint> RequiredBy = new();
    /// <summary>&lt;summonPortal&gt; fieldID / portalID (m_318.m_0 / m_4): a progress talk on such a quest sends Quest mode 0x12.</summary>
    public int SummonPortalField, SummonPortalId;
    /// <summary>basic alliance (m_4c, Parse_14021a330): 0 none, 1 darkwind .. 5 greenhood, 6 .. 8 the expedition ones, 9 georg.</summary>
    public int Alliance;
    /// <summary>basic rank (m_50, Parse_14021a570): S 0, A 1, B 2, C 3, D 4; 5 when absent or another value.</summary>
    public int Rank = 5;
    /// <summary>The &lt;completeReward&gt; block (m_complete).</summary>
    public readonly CompleteReward Complete = new();
    /// <summary>m_rewards: the &lt;acceptReward&gt; &lt;v&gt; rows that load (questdata.cpp:1432-1440), in order.</summary>
    public readonly List<QuestRewardItem> AcceptRewards = new();
    /// <summary>The rows of <see cref="AcceptRewards"/> before the global data's job rows; null for the Korean list, which has no job test here.</summary>
    public int? AcceptForEveryone;
    /// <summary>m_conditions: the &lt;condition&gt; rows that load (CConditionCommonData::Load), in order.</summary>
    public readonly List<QuestCondition> Conditions = new();
    /// <summary>basic autoStart (m_2d).</summary>
    public bool AutoStart;
    /// <summary>basic eventTag (m_schedule): the term tag the quest runs in, empty for none.</summary>
    public string Schedule = "";
    /// <summary>
    /// basic usePeriod: a day name (FUN_14028e160: sun 1 .. sat 7) is the weekday the quest resets on (m_resetType); any
    /// other text is its duration in minutes (atoi, m_durationMinutes).
    /// </summary>
    public int ResetType, DurationMinutes;
    /// <summary>progressMap progressMap (m_fields): the fields of the quest, the first one a field mission's field.</summary>
    public uint[] Fields = Array.Empty<uint>();
    /// <summary>guide guideType (m_338.m_value, Parse_140217a00 commonenum.cpp:187): 1 level, 2 level_boost, 3
    /// daily_pick_once, 4 daily_pick_repeat, 5 mission_point, 0 none.</summary>
    public int GuideType;
    /// <summary>
    /// guide guideGroup (m_338.m_4, FUN_1407524b0 over Parse_140217ad0 commonenum.cpp:199): the daily mission tab a quest of guide
    /// type 3 / 4 sits in (UIDailyMissionDialog, uidailymissiondialog.cpp:264, :357, :581-673): levelup 0, community 1, special 2,
    /// specup 3, farmmeso 4, farmingredient 5; 6 when the attribute is absent, empty or any other text (CQuestData::Grade
    /// constructor, questdata.cpp:1484).
    /// </summary>
    public int GuideGroup = 6;
    /// <summary>guide guideIcon (m_338.m_8, questdata.cpp:1453): the row icon name of the daily mission list (uidailymissiondialog.cpp:483).</summary>
    public string GuideIcon = "";
    /// <summary>guide guideMinLevel / guideMaxLevel (m_338.m_levelRange, questdata.cpp:1454-1458; unsigned short, 0 when absent).</summary>
    public int GuideMinLevel, GuideMaxLevel;
    /// <summary>
    /// &lt;mentoringMission&gt; (m_358, questdata.cpp:1462-1467): openingDay (m_0, the day of the mentoring season a mission opens on),
    /// mentoringSeason (m_4, the season it belongs to) and mentoringIcon (m_8, its row icon); 0, 0 and empty without the block. Read
    /// for the mentoring mission list; nothing of the client reads them yet outside the quest data comparison.
    /// </summary>
    public int MentoringOpeningDay, MentoringSeason;
    public string MentoringIcon = "";
    /// <summary>eventMission event (m_350, Parse_140217bd0): 1 levelup_package, 2 stamp, 3 timerun, 4 gallery.</summary>
    public int EventMission;
    /// <summary>The &lt;require&gt; block (m_require).</summary>
    public readonly QuestRequire Require = new();
    /// <summary>basic disableGiveup (m_2e, questdata.cpp:1285): no "giveup" button.</summary>
    public bool DisableGiveup;
    /// <summary>basic useReEntryHiddenMap (m_34, questdata.cpp:1298): the "gotoReEntry" button is possible.</summary>
    public bool UseReEntryHiddenMap;
    /// <summary>notify acceptSoundKey / completeSoundKey (m_2d0.m_accept / m_reward, questdata.cpp:1315-1320): the system
    /// sounds of a start and a reward, empty for the defaults (CQuest::PlayAcceptSound / PlayRewardSound).</summary>
    public string AcceptSound = "", CompleteSound = "";
    /// <summary>basic usePostbox (m_33, questdata.cpp:1297): the quest is offered by the quest postbox (game menu), taken
    /// without an npc.</summary>
    public bool UsePostbox;
    /// <summary>
    /// &lt;gotoNpc&gt; (m_300, questdata.cpp:1481-1486; read only with feature 0x42 EnableGoToNpc): enable (m_0), gotoField
    /// (m_4), gotoPortal (m_8).
    /// </summary>
    public int GotoNpcEnable, GotoNpcField, GotoNpcPortal;
    /// <summary>
    /// &lt;gotoDungeon&gt; (m_30c, questdata.cpp:1488-1494): state (m_0, a plain int: 1 active and not complete, 2 complete,
    /// 3 active), gotoDungeon (m_roomId, a DungeonRoom id), gotoInstanceID (m_fieldId).
    /// </summary>
    public int GotoDungeonState, GotoDungeonRoom, GotoDungeonField;
    /// <summary>
    /// &lt;remoteAccept&gt; (m_320, questdata.cpp:1495-1500): useRemote (m_0, FUN_1407513c0 @0x1407513c0: cinematic 1, popup 2,
    /// system 3, any other text 0, any case) and requireField (m_4).
    /// </summary>
    public int RemoteAccept, RemoteRequireField;
    /// <summary>
    /// &lt;remoteComplete&gt; (m_32c, questdata.cpp:1501-1507): useRemote (m_0, as RemoteAccept), requireField (m_4),
    /// requireDungeonClear (m_8).
    /// </summary>
    public int RemoteComplete, RemoteCompleteField, RemoteCompleteDungeonClear;
    /// <summary>
    /// &lt;dispatch&gt; (m_2f0, questdata.cpp:1470-1476): type (m_0, FUN_140751330 @0x140751330: directaccept 1, directcomplete
    /// 2, monologueaccept 3, monologuecomplete 4, any other text 0, any case), field (m_4), portal (m_8) and script (m_c, an id
    /// of string table 71 QuestDispatchScript).
    /// </summary>
    public int DispatchType, DispatchField, DispatchPortal, DispatchScript;

    /// <summary>basic useNavi (m_flag, questdata.cpp:1294): the quest navigator may trace it.</summary>
    public bool UseNavi;
    /// <summary>
    /// m_navigation (questdata.cpp:1385-1400): condition index -> its &lt;navi&gt; rows, for the conditions that have any
    /// (GetNavigationData).
    /// </summary>
    public readonly Dictionary<int, List<QuestNaviTarget>> Navigation = new();

    /// <summary>HasProperty (questdata.cpp).</summary>
    public bool HasProperty(int bit) => (Properties & (1 << bit)) != 0;

    /// <summary>property bit 0 "special" (ParseProperty, questdata.cpp:2801): the alliance quest dialog's row shows the grade
    /// "Special" for it instead of the rank (UIAllianceQuestDialog, FUN_140bf7630).</summary>
    public bool Special => HasProperty(0);
    /// <summary>property bit 1 "hidebeginablelist": the quest dialog's list of quests that can be begun skips it (uiquestdialog.cpp:1675, :1701).</summary>
    public bool HideBeginableList => HasProperty(1);
    /// <summary>property bit 2 "availablecompletionticket": an active alliance quest can be completed with fame completion tickets
    /// (UIAllianceQuestDialog::CanUseCompletionTicket, with feature 0xef).</summary>
    public bool AvailableCompletionTicket => HasProperty(2);
    /// <summary>property bit 3 "HideWorldMap": the world map's npc quest lines skip the quest, both its start and its complete rows
    /// (uiworldmapdialog.cpp:1210, :1232; WorldMapQuests).</summary>
    public bool HideWorldMap => HasProperty(3);
}

/// <summary>
/// CQuestData::NavigationTarget, a &lt;navi&gt; row of a condition: type (Parse_14021a1f0: npc 0, interact 1, liftable 2,
/// else 3, 3 when absent), code (m_ids) and map (m_maps), both comma lists.
/// </summary>
public sealed record QuestNaviTarget(int Kind, uint[] Ids, uint[] Maps);

/// <summary>CQuestData::Require (questdata.h; ctor 0x140747910): the &lt;require&gt; attributes.</summary>
public sealed class QuestRequire
{
    public int Level, MaxLevel, AchievementGrade, UnreqAchievementGrade, GroupId, FameGrade, MasteryType, MasteryGrade, Mentor, Mentee, Vip;
    public uint Achievement, GearScore, Dungeon, UnrequireDungeon, EnterDungeon;
    public int UnreqAchievement;
    /// <summary>m_guildLevel: -1 when absent (no guild rule), 0 not in a guild, else the lowest guild level.</summary>
    public int GuildLevel = -1;
    public int GuildNpcLevel;
    /// <summary>alliance (Parse_14021a330).</summary>
    public int Alliance;
    public int[] Job = Array.Empty<int>(), SubJob = Array.Empty<int>(), UnrequireGroup = Array.Empty<int>(), DayOfWeek = Array.Empty<int>();
    public uint[] Unrequire = Array.Empty<uint>(), ProgressQuest = Array.Empty<uint>(), Equipment = Array.Empty<uint>(),
                  DungeonBeginner = Array.Empty<uint>();
}

/// <summary>CQuestData::CompleteReward (questdata.h; ctor 0x140748100): the &lt;completeReward&gt; attributes.</summary>
public sealed class CompleteReward
{
    public int Money, Karma, Lu, Exp, GuildFund, GuildExp, GuildCoin, MenteeCoin, UseMainFamePoint, RewardExpExtra;
    /// <summary>
    /// missionPoint (m_missionPoint, questdata.cpp:1417): the daily mission points a quest gives, the number on its row tooltip
    /// (UIDailyMissionDialog, uidailymissiondialog.cpp:231); 0 when absent.
    /// </summary>
    public int MissionPoint;
    /// <summary>
    /// weddingExp (m_weddingExp, a 64 bit value, questdata.cpp:1422): the wedding exp a wedding mission gives, the "exp" column of
    /// the wedding dialog's mission list and its tooltip (UIWeddingPageMission, uiweddingpage.cpp:414, :465); 0 when absent.
    /// </summary>
    public long WeddingExp;
    /// <summary>m_38 / m_40: the global exp and meso rates applied to the quest (FUN_14074ee30), 1 until the server sends them.</summary>
    public float ExpRate = 1, MesoRate = 1;
    /// <summary>relativeExp (m_3c): the exp type (Parse_14021af40), -1 when absent.</summary>
    public int RelativeExp = -1;
    /// <summary>relativeMeso (m_44): the reward contents id (Parse_140217cd0), 0 when absent.</summary>
    public int RelativeMeso;
    /// <summary>m_choiceRewards: the &lt;v&gt; rows that load (QuestRewardItem::LoadXml, questdata.cpp:895).</summary>
    public readonly List<QuestRewardItem> ChoiceRewards = new();
    /// <summary>
    /// The global data has two lists (essentialItem, then essentialJobItem): this many first rows are everybody's and only the rows after
    /// them ask for the player's job (GMS2 0x1408fc490, 0x140e1d720, 0x140be1670). null: the one Korean list, every row of which asks.
    /// </summary>
    public int? ForEveryone;

    /// <summary>The rows the player gets: no empty one, and of those that ask for a job only the ones <paramref name="suits"/> (the item
    /// id) takes.</summary>
    public IEnumerable<QuestRewardItem> Given(Func<int, bool> suits)
    {
        for (int i = 0; i < ChoiceRewards.Count; i++)
            if (ChoiceRewards[i].ItemId != 0 && (i < (ForEveryone ?? 0) || suits(ChoiceRewards[i].ItemId)))
                yield return ChoiceRewards[i];
    }
}

/// <summary>
/// CQuestData::QuestRewardItem (questdata.cpp:895): code, rank and count of a &lt;v&gt; row whose feature (if any) is
/// enabled (IsElementFeatureEnabled, commonutil.cpp:1034; no locale test).
/// </summary>
public sealed record QuestRewardItem(int ItemId, int Rank, int Count);

/// <summary>
/// QuestDataTable's quest and chapter indexes (LoadQuestData over questdata/QuestData.xml, BuildIndexes, FUN_1407503f0, BuildChapterFieldCodes) and
/// the quest and chapter texts (CQuestUIData FUN_1416e4590, CChapterUIData FUN_1416e7c00), from the client data.
/// </summary>
public sealed partial class QuestTable
{
    /// <summary>A chapter's text (CChapterUIData): its name and the isTutorial flag.</summary>
    public sealed record Chapter(int Id, string Name, bool Tutorial);

    readonly SortedDictionary<uint, QuestData> quests = new();          // m_quests, a std::map: quest id order
    // the same quests for a lookup by id: SortedDictionary.TryGetValue allocates 24 B per call on .NET 8 (QuestItemState and
    // QuestUserFindAction look quests up per bag slot and per poll)
    readonly Dictionary<uint, QuestData> questById = new();
    readonly Dictionary<int, List<uint>> chapterQuests = new();         // m_chapter
    readonly Dictionary<int, List<uint>> groupQuests = new();           // m_390: group id -> its quests in id order
    readonly List<uint> autoStartQuests = new();                        // m_128: the auto start quests that are not field missions
    readonly List<uint> postboxQuests = new();                          // m_360: the usePostbox quests, quest id order
    readonly Dictionary<int, List<uint>> allianceQuests = new();        // m_318: the alliance (type 9) quests by alliance, quest id order
    readonly List<uint> remoteAcceptQuests = new();                     // m_1d8: the remoteAccept useRemote="cinematic" quests, quest id order
    readonly Dictionary<uint, List<uint>> fieldMissionQuests = new();   // m_1f8: a field mission's first field -> its quests
    readonly Dictionary<uint, List<uint>> missionAttackQuests = new();  // m_240: a type-8 mission attack quest's first field -> its quests (questdata.cpp:2461-2468)
    // m_148[2]: an item id -> the quests (id order; a code naming it twice adds it twice) with a condition of type 3 (kind 0) or 0xad (kind 1) naming it
    readonly Dictionary<uint, List<uint>>[] itemKeyQuests = { new(), new() };
    readonly Dictionary<int, (int Count, int Kind)> groupPicks = new(); // m_3d8: QuestGroupTable.xml
    List<int> chapterOrder = new();                                     // m_chapter's CAtlMap order
    readonly Dictionary<int, Chapter> chapters = new();                 // s_chapters
    readonly Dictionary<uint, QuestDescription> descriptions = new();   // s_quests: the CQuestUIData rows
    public ReservedWords Words = new();
    /// <summary>stringcommon text of a key (GetStringCommonByKey), empty when it has none.</summary>
    public Func<string, string> Common = _ => "";
    /// <summary>The reward tables and readers (questmasktable.cpp); empty tables until loaded.</summary>
    public QuestRewards Rewards = new();

    readonly string locale;
    Func<string, bool> featureOn;
    Dictionary<string, string> commonStrings;                           // stringcommon, the first language that has a key

    public QuestTable(string locale, Func<string, bool> featureOn)
    {
        this.locale = locale;
        Wire(featureOn);
    }

    // a quest's completion exp and money as the files give them, once rates were applied
    Dictionary<uint, (int Exp, int Money)> fileRewards;

    /// <summary>
    /// QuestDataTable::FUN_14074ee30 (@0x14074ee30, questdata.cpp:2349), after the global factor packet: every quest's completion exp
    /// and money times the rates of its type and level (each cut to an int), and the rates kept for the relative rewards. The client
    /// runs it once a process on its own table; ours outlives a session, so the rates always go over the files' values and null
    /// puts those back.
    /// </summary>
    /// <param name="rates">(exp, meso) of a quest type and level.</param>
    public void ApplyRates(Func<int, int, (float Exp, float Meso)> rates)
    {
        if (rates == null)
        {
            if (fileRewards == null) return;
            foreach (var (id, file) in fileRewards)
            {
                var r = questById[id].Complete;
                (r.Exp, r.Money, r.ExpRate, r.MesoRate) = (file.Exp, file.Money, 1f, 1f);
            }
            fileRewards = null;
            return;
        }
        fileRewards ??= new();
        foreach (var (id, d) in quests)
        {
            var r = d.Complete;
            if (!fileRewards.TryGetValue(id, out var file)) fileRewards[id] = file = (r.Exp, r.Money);
            var (exp, meso) = rates(d.Type, d.Level);
            r.Exp = (int)((float)file.Exp * exp);
            r.Money = (int)((float)file.Money * meso);
            r.ExpRate = exp;
            r.MesoRate = meso;
        }
    }

    /// <summary>The table's functions over its own data: set by the constructor, and again on a table read from a cache
    /// (with the overlay of its pack set, which the parse gives <see cref="Rewards"/> itself).</summary>
    void Wire(Func<string, bool> featureOn, BalanceOverlay balance = null)
    {
        Rewards?.Follow(balance);
        this.featureOn = featureOn ?? (_ => true);
        Words.QuestName = id => QuestName(id);
        if (commonStrings != null) Common = CommonString;
    }

    string CommonString(string key) => commonStrings.TryGetValue(key, out var v) ? v : "";

    /// <summary>
    /// Everything from the client data: QuestData.xml (the quests), the chapter and quest texts and the string tables
    /// of the first language that has them, and stringcommon.
    /// </summary>
    public static QuestTable Load(PackSet packs, string[] languages, string locale, Func<string, bool> featureOn)
    {
        var t = new QuestTable(locale, featureOn);
        languages = Ms2.Formats.World.GameStrings.WithOwnFolder(packs, languages);
        bool koreanGivesWay = languages.Length == 0 || !string.Equals(languages[0], "kr", StringComparison.OrdinalIgnoreCase);   // the game's own order is kr first: its folder is the one it reads
        var entries = packs.List("Xml").ToList();
        if (packs.Exists("Xml", QuestDataFile))
            try { t.AddQuests(Parse(PackXml.Text(packs.Read("Xml", QuestDataFile)))); } catch (System.Xml.XmlException) { }
        else if (PerFileTable.Rows(packs, "quest/", "quest") is { } perFile) t.AddQuests(PerFileQuests(perFile));      // GMS2: quest/<id>.xml
        t.BuildIndexes();
        if (packs.Exists("Xml", "table/questgrouptable.xml"))
            try { t.AddGroups(Parse(PackXml.Text(packs.Read("Xml", "table/questgrouptable.xml")))); } catch (System.Xml.XmlException) { }
        t.Rewards = QuestRewards.Load(packs, locale, t.Available);

        foreach (var (table, file) in ReservedWords.Tables)
            foreach (var lang in languages)
            {
                string entry = $"string/{lang}/{file}.xml";
                if (!packs.Exists("Xml", entry)) continue;
                t.Words.AddTable(table, packs.Read("Xml", entry), t.Available, fillOnly: true);
            }

        t.Words.AddGameStringTables(packs, languages);
        t.Words.BuildPlurals(languages);
        t.Words.ResolveTables();
        t.Words.LoadBold(packs, t.Available, FieldMeta.EntryOf(packs) != null ? QuestMapGraph.SharedMeta(packs).ParentFields : null);   // the shared table, not a second read

        var common = t.commonStrings = new Dictionary<string, string>();
        foreach (var lang in languages)
        {
            string entry = $"string/{lang}/stringcommon.xml";
            if (!packs.Exists("Xml", entry)) continue;
            foreach (var k in Parse(PackXml.Text(packs.Read("Xml", entry))).Descendants("key"))
                common.TryAdd((string)k.Attribute("id") ?? "", ((string)k.Attribute("value") ?? "").Replace("\\n", "\n"));
        }
        t.Common = t.CommonString;

        // the texts of the client's language: the first language that has a file kind fills the ids it holds
        foreach (var lang in languages)
        {
            string folder = $"string/{lang}/";
            var files = entries.Where(n => n.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
                                        && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.Ordinal).ToList();
            var chapterRows = new Dictionary<int, Chapter>();
            var nameRows = new Dictionary<uint, QuestDescription>();
            foreach (var entry in files)
            {
                string file = entry[(entry.LastIndexOf('/') + 1)..].ToLowerInvariant();
                XDocument doc;
                if (file.Contains("chapterdescription", StringComparison.Ordinal))
                {
                    try { doc = Parse(PackXml.Text(packs.Read("Xml", entry))); } catch (System.Xml.XmlException) { continue; }
                    t.AddChapters(doc, chapterRows);
                }
                else if (file.StartsWith("questdescription", StringComparison.Ordinal))
                {
                    try { doc = Parse(PackXml.Text(packs.Read("Xml", entry))); } catch (System.Xml.XmlException) { continue; }
                    t.AddDescriptions(doc, nameRows);
                }
            }
            foreach (var (id, c) in chapterRows) t.chapters.TryAdd(id, c);
            foreach (var (id, n) in nameRows)
                if (!t.descriptions.TryAdd(id, n)) t.descriptions[id].FillMarkers(n, koreanGivesWay);   // a marker field takes the next language's text
        }
        foreach (var d in t.descriptions.Values) d.ClearMarkers();
        return t;
    }

    /// <summary>
    /// GMS2 keeps a file per quest: quest/&lt;id&gt;.xml holds &lt;environment&gt; blocks whose &lt;quest&gt; has the children of the KMS
    /// &lt;quest id&gt; row. The rows of <see cref="PerFileTable.Rows"/> (the environment the client picks) become &lt;quest id&gt; rows of
    /// that shape. The global client's LoadQuestFile (@0x14042c5b0) returns without a quest when no environment passes its
    /// locale and feature test (@0x140246a70): 55 files (71000009 to 71000194) write a content name such as "Fishing" as the
    /// locale, and no client has that locale, so those quests are not in the game.
    /// </summary>
    static XDocument PerFileQuests(XDocument rows)
    {
        var root = new XElement("ms2");
        foreach (var row in rows.Root.Elements("quest"))
            if (row.Element("environment")?.Element("quest") is { } q)
                root.Add(new XElement("quest", row.Attribute("id"), q.Elements()));
        return new XDocument(root);
    }

    /// <summary>QuestDataTable::LoadQuestData's file (GetXmlPath("QuestData", "QuestData.xml"), questdata.cpp:1800).</summary>
    const string QuestDataFile = "questdata/questdata.xml";

    /// <summary>IsElementFeatureEnabled (commonutil.cpp:1034): no feature, or an enabled one.</summary>
    bool FeatureEnabled(XElement e) => (string)e.Attribute("feature") is not { Length: > 0 } f || featureOn(f);

    /// <summary>IsElementAvailable (commonutil.cpp): the client's locale (or none) and an enabled feature (or none).</summary>
    public bool Available(XElement e) => Available((string)e.Attribute("locale"), (string)e.Attribute("feature"));

    /// <summary><see cref="Available(XElement)"/> on the element's locale and feature attributes (null when missing).</summary>
    public bool Available(string loc, string feature)
    {
        if (!string.IsNullOrEmpty(loc) && !string.Equals(loc, locale, StringComparison.OrdinalIgnoreCase)) return false;
        return string.IsNullOrEmpty(feature) || featureOn(feature);
    }

    /// <summary>
    /// QuestDataTable::LoadQuestData (@0x14074c320, questdata.cpp:1797): each &lt;quest&gt; of &lt;ms2&gt; whose feature is on
    /// (IsElementFeatureEnabled; no locale test), loaded by CQuestData::Load. A quest id already read keeps its first row
    /// (m_quests.insert).
    /// </summary>
    public void AddQuests(XDocument doc)
    {
        if (doc.Root is not { Name.LocalName: "ms2" } root) return;
        foreach (var q in root.Elements("quest"))
        {
            if (!FeatureEnabled(q)) continue;
            var d = Load(q, featureOn);
            if (quests.TryAdd((uint)d.Id, d)) questById.Add((uint)d.Id, d);
        }
    }

    /// <summary>
    /// CQuestData::Load (@0x1407495d0, questdata.cpp:1276): the &lt;quest&gt;'s id, then each child it reads when present; it
    /// always succeeds.
    /// </summary>
    static QuestData Load(XElement q, Func<string, bool> featureOn)
    {
        var d = new QuestData();
        QueryUInt(q, "id", ref d.Id);
        var basic = q.Element("basic") ?? new XElement("basic");
        QueryInt(basic, "chapterID", ref d.Chapter);
        QueryInt(basic, "standardLevel", ref d.Level);
        QueryBool(basic, "exceptChapterClear", ref d.ExceptChapterClear);
        QueryAccount(basic, ref d.Account);
        QueryInt(basic, "repeatable", ref d.Repeat);
        QueryInt(basic, "questType", ref d.Type);
        QueryBool(basic, "locking", ref d.Locking);
        QueryInt(basic, "tabIndex", ref d.TabIndex);
        QueryBool(basic, "forceRegistGuide", ref d.ForceRegist);
        QueryBool(basic, "useNavi", ref d.UseNavi);
        QueryBool(basic, "disableGiveup", ref d.DisableGiveup);
        QueryBool(basic, "usePostbox", ref d.UsePostbox);
        QueryBool(basic, "useReEntryHiddenMap", ref d.UseReEntryHiddenMap);
        foreach (var p in FieldMissions.Tokens((string)basic.Attribute("property"), ","))
        {
            int bit = ParseProperty(p.Trim());
            if (bit < 4) d.Properties |= 1 << bit;
        }
        QueryBool(basic, "autoStart", ref d.AutoStart);
        d.Schedule = (string)basic.Attribute("eventTag") ?? "";
        string period = (string)basic.Attribute("usePeriod") ?? "";
        int reset = DayNumber(period);
        if (reset != 0) d.ResetType = reset;
        else d.DurationMinutes = FieldMissions.Int(period);
        var require = q.Element("require");
        if (require != null) LoadRequire(require, d);
        if (q.Element("progressMap") is { } progressMap) d.Fields = Split((string)progressMap.Attribute("progressMap"));
        if (q.Element("guide") is { } guide)
        {
            d.GuideType = ParseGuideType((string)guide.Attribute("guideType"));
            if (guide.Attribute("guideGroup") != null) d.GuideGroup = ParseGuideGroup((string)guide.Attribute("guideGroup"));
            d.GuideIcon = (string)guide.Attribute("guideIcon") ?? "";
            QueryUShort(guide, "guideMinLevel", ref d.GuideMinLevel);
            QueryUShort(guide, "guideMaxLevel", ref d.GuideMaxLevel);
        }
        if (q.Element("eventMission") is { } eventMission) d.EventMission = ParseEventMission((string)eventMission.Attribute("event"));
        if (q.Element("notify") is { } notify)
        {
            d.AcceptSound = (string)notify.Attribute("acceptSoundKey") ?? "";
            d.CompleteSound = (string)notify.Attribute("completeSoundKey") ?? "";
            if ((string)notify.Attribute("completeUiEffect") is { } effect) d.CompleteUiEffect = ParseCompleteUiEffect(effect);
        }
        if (q.Element("mentoringMission") is { } mentoring)
        {
            d.MentoringIcon = (string)mentoring.Attribute("mentoringIcon") ?? "";
            QueryInt(mentoring, "openingDay", ref d.MentoringOpeningDay);
            QueryInt(mentoring, "mentoringSeason", ref d.MentoringSeason);
        }
        var start = q.Element("start");
        if (start != null) QueryUInt(start, "npc", ref d.StartNpc);
        var complete = q.Element("complete");
        if (complete != null) QueryUInt(complete, "npc", ref d.CompleteNpc);
        // 0x42 = EnableGoToNpc (featuremanager.cpp:261-262); questdata.cpp:1479-1487
        if (featureOn("EnableGoToNpc") && q.Element("gotoNpc") is { } gotoNpc)
        {
            QueryInt(gotoNpc, "enable", ref d.GotoNpcEnable);
            QueryUInt(gotoNpc, "gotoField", ref d.GotoNpcField);
            QueryInt(gotoNpc, "gotoPortal", ref d.GotoNpcPortal);
        }
        if (q.Element("gotoDungeon") is { } gotoDungeon)
        {
            QueryInt(gotoDungeon, "state", ref d.GotoDungeonState);
            QueryUInt(gotoDungeon, "gotoDungeon", ref d.GotoDungeonRoom);
            QueryUInt(gotoDungeon, "gotoInstanceID", ref d.GotoDungeonField);
        }
        if (q.Element("remoteAccept") is { } remoteAccept)
        {
            d.RemoteAccept = ParseRemote((string)remoteAccept.Attribute("useRemote"), d.RemoteAccept);
            QueryUInt(remoteAccept, "requireField", ref d.RemoteRequireField);
        }
        if (q.Element("remoteComplete") is { } remoteComplete)
        {
            d.RemoteComplete = ParseRemote((string)remoteComplete.Attribute("useRemote"), d.RemoteComplete);
            QueryUInt(remoteComplete, "requireField", ref d.RemoteCompleteField);
            QueryInt(remoteComplete, "requireDungeonClear", ref d.RemoteCompleteDungeonClear);
        }
        if (q.Element("dispatch") is { } dispatch)
        {
            d.DispatchType = ParseDispatch((string)dispatch.Attribute("type"), d.DispatchType);
            QueryUInt(dispatch, "field", ref d.DispatchField);
            QueryInt(dispatch, "portal", ref d.DispatchPortal);
            QueryInt(dispatch, "script", ref d.DispatchScript);
        }
        if (q.Element("summonPortal") is { } summonPortal)
        {
            QueryInt(summonPortal, "fieldID", ref d.SummonPortalField);
            QueryInt(summonPortal, "portalID", ref d.SummonPortalId);
        }
        foreach (var c in q.Elements("condition"))
        {
            if (QuestCondition.Load(c) is not { } cond) continue;
            int index = d.Conditions.Count;
            d.Conditions.Add(cond);
            List<QuestNaviTarget> navi = null;
            foreach (var n in c.Elements("navi"))
            {
                navi ??= new List<QuestNaviTarget>();
                navi.Add(new QuestNaviTarget(NaviKind((string)n.Attribute("type")), Split((string)n.Attribute("code")),
                    Split((string)n.Attribute("map"))));
            }
            if (navi != null) d.Navigation[index] = navi;
        }
        if ((string)basic.Attribute("alliance") is { } alliance) d.Alliance = QuestRewards.ParseAlliance(alliance);
        if ((string)basic.Attribute("rank") is { } rank) d.Rank = QuestRewards.ParseRank(rank);
        var reward = q.Element("completeReward");
        if (reward != null)
        {
            var c = d.Complete;
            QueryInt(reward, "money", ref c.Money);
            QueryInt(reward, "exp", ref c.Exp);
            QueryInt(reward, "guildFund", ref c.GuildFund);
            QueryInt(reward, "guildExp", ref c.GuildExp);
            QueryInt(reward, "guildCoin", ref c.GuildCoin);
            QueryInt(reward, "menteeCoin", ref c.MenteeCoin);
            QueryInt(reward, "missionPoint", ref c.MissionPoint);
            QueryInt(reward, "useMainFamePoint", ref c.UseMainFamePoint);
            QueryInt(reward, "rewardExpExtra", ref c.RewardExpExtra);
            if ((string)reward.Attribute("relativeExp") is { } relExp) c.RelativeExp = QuestRewards.ParseExpType(relExp);
            if ((string)reward.Attribute("relativeMeso") is { } relMeso) c.RelativeMeso = QuestRewards.ParseRewardContents(relMeso);
            if ((string)reward.Attribute("weddingExp") is { } wedding && ScanInt(wedding, out long weddingExp)) c.WeddingExp = weddingExp;
            QueryInt(reward, "karma", ref c.Karma);
            QueryInt(reward, "lu", ref c.Lu);
            // the <v> rows QuestRewardItem::LoadXml (:895) takes: one whose feature is on, code, rank and count
            foreach (var v in reward.Elements("v"))
            {
                if ((string)v.Attribute("feature") is { Length: > 0 } f && !featureOn(f)) continue;
                c.ChoiceRewards.Add(RewardItem(v));
            }
            c.ForEveryone = Gms2Rewards(reward, featureOn("GlobalQuestRewardItem"), c.ChoiceRewards);
        }
        // <acceptReward>'s <v> rows into m_rewards (questdata.cpp:1432), loaded as the complete reward's are
        if (q.Element("acceptReward") is { } accept)
        {
            foreach (var v in accept.Elements("v"))
            {
                if ((string)v.Attribute("feature") is { Length: > 0 } f && !featureOn(f)) continue;
                d.AcceptRewards.Add(RewardItem(v));
            }
            d.AcceptForEveryone = Gms2Rewards(accept, global: false, d.AcceptRewards);
        }
        return d;
    }

    static QuestRewardItem RewardItem(XElement v)
    {
        int code = 0, itemRank = 0, count = 0;
        QueryInt(v, "code", ref code);
        QueryInt(v, "rank", ref itemRank);
        QueryInt(v, "count", ref count);
        return new QuestRewardItem(code, itemRank, count);
    }

    /// <summary>
    /// The reward rows of GMS2's quest files (the global client's 0x14042c5b0): &lt;essentialItem&gt; and &lt;essentialJobItem&gt; (code,
    /// rank, count) in place of the KMS &lt;v&gt; rows. In a complete reward with the feature GlobalQuestRewardItem on, a list with
    /// rows in &lt;globalEssentialItem&gt; (&lt;globalEssentialJobItem&gt;) holds those in place of its own, each list by itself; a
    /// global row of all zeros leaves the list empty. A row with code 0 is an empty slot and is skipped. The third list of that
    /// client, &lt;selectedItem&gt; (the player picks one row, its item id goes out with the completion), has no row in either global
    /// data set and its reward page is never told of one; it is not read. Adds the rows to <paramref name="to"/> and gives the number
    /// of those for everybody, null for a reward without such rows.
    /// </summary>
    static int? Gms2Rewards(XElement reward, bool global, List<QuestRewardItem> to)
    {
        static List<QuestRewardItem> Rows(XElement e, string name) => e.Elements(name).Select(Gms2RewardItem).ToList();
        bool any = false;
        void Add(string plain, string own)
        {
            var g = global ? Rows(reward, own) : [];
            var plainRows = Rows(reward, plain);
            any |= g.Count + plainRows.Count > 0;
            if (g.Count == 0) g = plainRows;
            else if (g.Contains(new QuestRewardItem(0, 0, 0))) return;
            to.AddRange(g.Where(r => r.ItemId != 0));
        }
        Add("essentialItem", "globalEssentialItem");
        int everybody = to.Count;
        Add("essentialJobItem", "globalEssentialJobItem");
        return any ? everybody : null;
    }

    static QuestRewardItem Gms2RewardItem(XElement v)
    {
        int code = 0, itemRank = 1, count = 0;
        QueryInt(v, "code", ref code);
        QueryInt(v, "rank", ref itemRank);
        QueryInt(v, "count", ref count);
        return new QuestRewardItem(code, itemRank, count);
    }

    /// <summary>
    /// basic@account: the KMS data writes 1, GMS2's 2 (1,956 quests) and 1 (two). The client reads a bool (a value that is not
    /// one leaves the default, false), which would drop every GMS2 account quest, so a number reads as not 0.
    /// INFERRED: the GMS2 reader is not in the restored source; 2 is read as an account quest.
    /// </summary>
    static void QueryAccount(XElement basic, ref bool v)
    {
        if (int.TryParse((string)basic.Attribute("account"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n)) v = n != 0;
        else QueryBool(basic, "account", ref v);
    }

    /// <summary>The &lt;require&gt; attributes (CQuestData::Load); groupID is kept only for a quest that is not locked.</summary>
    static void LoadRequire(XElement e, QuestData d)
    {
        var r = d.Require;
        QueryUShort(e, "level", ref r.Level);
        QueryUShort(e, "maxLevel", ref r.MaxLevel);
        QueryUInt(e, "achievement", ref r.Achievement);
        QueryInt(e, "achievementGrade", ref r.AchievementGrade);
        QueryUInt(e, "gearScore", ref r.GearScore);
        QueryUShort(e, "guildNpcLevel", ref r.GuildNpcLevel);
        QueryUInt(e, "dungeon", ref r.Dungeon);
        QueryUInt(e, "unrequireDungeon", ref r.UnrequireDungeon);
        QueryUInt(e, "enterDungeon", ref r.EnterDungeon);
        if ((string)e.Attribute("alliance") is { } alliance) r.Alliance = QuestRewards.ParseAlliance(alliance);
        QueryInt(e, "fameGrade", ref r.FameGrade);
        QueryInt(e, "masteryType", ref r.MasteryType);
        QueryInt(e, "masteryGrade", ref r.MasteryGrade);
        r.DungeonBeginner = Split((string)e.Attribute("dungeonBeginner"));
        QueryInt(e, "mentor", ref r.Mentor);
        QueryInt(e, "mentee", ref r.Mentee);
        QueryInt(e, "vip", ref r.Vip);
        r.Equipment = Split((string)e.Attribute("equipment"));
        r.SubJob = SplitInt((string)e.Attribute("subJob"));
        r.ProgressQuest = Split((string)e.Attribute("progressQuest"));
        string guildLevel = (string)e.Attribute("guildLevel") ?? "";
        if (guildLevel.Length > 0) r.GuildLevel = FieldMissions.Int(guildLevel);
        var unreq = ((string)e.Attribute("unreqAchievement") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (unreq.Length == 2)
        {
            r.UnreqAchievement = FieldMissions.Int(unreq[0]);
            r.UnreqAchievementGrade = FieldMissions.Int(unreq[1]);
        }
        d.RequireQuest = Split((string)e.Attribute("quest"));
        d.SelectableQuest = Split((string)e.Attribute("selectableQuest"));
        r.Job = SplitInt((string)e.Attribute("job"));
        r.Unrequire = Split((string)e.Attribute("unrequire"));
        r.UnrequireGroup = SplitInt((string)e.Attribute("unrequireGroup"));
        r.DayOfWeek = SplitInt((string)e.Attribute("dayOfWeek"));
        int group = 0;
        QueryInt(e, "groupID", ref group);
        if (group != 0 && !d.Locking) r.GroupId = group;
    }

    /// <summary>FUN_140751330 through FUN_140751f70 (questdata.cpp:2758, :2913): a missing attribute keeps the value.</summary>
    static int ParseDispatch(string s, int keep) => s == null ? keep : s.ToLowerInvariant() switch
    {
        "directaccept" => 1, "directcomplete" => 2, "monologueaccept" => 3, "monologuecomplete" => 4, _ => 0,
    };

    /// <summary>FUN_1407513c0 (questdata.cpp:2772): cinematic 1, popup 2, system 3, other 0; an absent attribute keeps the value.</summary>
    static int ParseRemote(string s, int keep) => s == null ? keep : s.ToLowerInvariant() switch
    {
        "cinematic" => 1, "popup" => 2, "system" => 3, _ => 0,
    };

    /// <summary>FUN_14028e160: the day number of a three letter day name (sun 1 .. sat 7, any case), 0 for anything else.</summary>
    public static int DayNumber(string s) => s.ToLowerInvariant() switch
    {
        "sun" => 1, "mon" => 2, "tue" => 3, "wed" => 4, "thu" => 5, "fri" => 6, "sat" => 7, _ => 0,
    };

    /// <summary>Parse_140219300 (commonenum.cpp:514), case-insensitive: the UIMassiveEvent banner kind, -1 for any other text.</summary>
    public static int ParseCompleteUiEffect(string s) => (s ?? "").ToLowerInvariant() switch
    {
        "lose" => 0, "gameover" => 1, "winner" => 2, "bonus" => 3, "draw" => 4, "success" => 5, "notice" => 6, _ => -1,
    };

    /// <summary>Parse_140217a00 (commonenum.cpp:187), case-insensitive: the guide type.</summary>
    internal static int ParseGuideType(string s) => (s ?? "").ToLowerInvariant() switch
    {
        "level" => 1, "level_boost" => 2, "mission_point" => 5, "daily_pick_once" => 3, "daily_pick_repeat" => 4, _ => 0,
    };

    /// <summary>Parse_140217ad0 (commonenum.cpp:199), case-insensitive: the daily mission group, 6 for an empty or any other text.</summary>
    public static int ParseGuideGroup(string s) => (s ?? "").ToLowerInvariant() switch
    {
        "levelup" => 0, "community" => 1, "special" => 2, "specup" => 3, "farmmeso" => 4, "farmingredient" => 5, _ => 6,
    };

    /// <summary>Parse_140217bd0 (commonenum.cpp): the event mission kind.</summary>
    static int ParseEventMission(string s) => (s ?? "").ToLowerInvariant() switch
    {
        "levelup_package" => 1, "stamp" => 2, "timerun" => 3, "gallery" => 4, _ => 0,
    };

    /// <summary>
    /// QuestDataTable::LoadQuestGroupTable (@0x140750120): each available &lt;group&gt; of &lt;ms2&gt;: id, pickCount (1 when
    /// absent) and dependency (ParseScope: global 0, character 1, account 2). A later row of an id replaces it.
    /// </summary>
    public void AddGroups(XDocument doc)
    {
        if (doc.Root is not { Name.LocalName: "ms2" } root) return;
        foreach (var g in root.Elements("group"))
        {
            if (!Available(g)) continue;
            int id = 0, count = 1;
            QueryInt(g, "id", ref id);
            QueryInt(g, "pickCount", ref count);
            int kind = (string)g.Attribute("dependency") is { } dep ? ParseScope(dep) : 0;
            groupPicks[id] = (count, kind);
        }
    }

    /// <summary>ParseScope (@0x140751440).</summary>
    static int ParseScope(string s) => s.ToLowerInvariant() switch { "character" => 1, "account" => 2, _ => 0 };

    /// <summary>GetGroupPickKind (@0x14074e390): 0 when the group has no row.</summary>
    public int GroupPickKind(int groupId) => groupPicks.TryGetValue(groupId, out var g) ? g.Kind : 0;

    /// <summary>GetGroupPickCount (@0x14074e450): 1 when the group has no row.</summary>
    public int GroupPickCount(int groupId) => groupPicks.TryGetValue(groupId, out var g) ? g.Count : 1;

    /// <summary>CollectType3QuestsByGuideType (questdata.cpp:1899): the type 3 quests in quest id order, with the guide
    /// type when it is not 0.</summary>
    public List<QuestData> CollectType3QuestsByGuideType(int guideType) =>
        quests.Values.Where(q => q.Type == 3 && (guideType == 0 || q.GuideType == guideType)).ToList();

    /// <summary>m_390: the quests of a group in quest id order, null when none.</summary>
    public IReadOnlyList<uint> GroupQuests(int groupId) => groupQuests.TryGetValue(groupId, out var l) ? l : null;

    /// <summary>ParseProperty (questdata.cpp): the bit of a property name, 4 for an unknown one.</summary>
    static int ParseProperty(string s) => s.ToLowerInvariant() switch
    {
        "special" => 0,
        "hidebeginablelist" => 1,
        "availablecompletionticket" => 2,
        "hideworldmap" => 3,
        _ => 4,
    };

    // m_2d0: the locked quests and every quest that requires one, directly or down the require chain
    readonly HashSet<uint> lockedDependents = new();

    /// <summary>
    /// QuestDataTable::FUN_14074e510 (@0x14074e510, questdata.cpp:2290): the quest is in m_2d0, the set of locked quests and
    /// the quests behind them. CQuestManager::GetQuestItemLinks (questmanager_2.cpp:1317) leaves such a quest out of an
    /// item's quest links.
    /// </summary>
    public bool IsBehindLockedQuest(uint questId) => lockedDependents.Contains(questId);

    /// <summary>Number of quests in m_2d0 (the whole-list counts).</summary>
    public int BehindLockedQuestCount => lockedDependents.Count;

    /// <summary>
    /// QuestDataTable::FUN_140750f30 (@0x140750f30, questdata.cpp:2709), run by LoadQuestData after FUN_1407503f0 has built
    /// m_requiredBy: in quest id order, every locked quest (m_30) and the quests that require it; then, again in id order,
    /// every quest whose selectable quests are all in the set by then (the set grows during the pass) and the quests that
    /// require it. CollectDependentQuests (@0x14074eac0, :2315) skips a quest with no data and one already in the set, adds
    /// it, then walks its m_requiredBy; the result is a set, so the walk here uses a stack.
    /// </summary>
    void BuildLockedDependents()
    {
        lockedDependents.Clear();
        var stack = new Stack<uint>();
        foreach (var (id, d) in quests)
            if (d.Locking) CollectDependents(id, stack);
        foreach (var (id, d) in quests)
        {
            if (d.SelectableQuest.Length == 0) continue;
            bool all = true;
            foreach (uint s in d.SelectableQuest)
                if (!lockedDependents.Contains(s)) all = false;
            if (all) CollectDependents(id, stack);
        }
    }

    void CollectDependents(uint first, Stack<uint> stack)
    {
        stack.Push(first);
        while (stack.Count > 0)
        {
            uint id = stack.Pop();
            if (!quests.TryGetValue(id, out var d) || !lockedDependents.Add(id)) continue;
            for (int i = d.RequiredBy.Count - 1; i >= 0; i--) stack.Push(d.RequiredBy[i]);
        }
    }

    /// <summary>
    /// BuildIndexes then FUN_1407503f0: each quest, in id order, under its chapter (m_chapter, a CAtlMap) and under the
    /// item keys of its type 3 and 0xad conditions (m_148, questdata.cpp:2433); each quest's require and selectable
    /// quests get it as a following quest; then each chapter of two or more quests whose quests are all non-repeat,
    /// non-event quests is reordered along its chain from its head quest, when the chain reaches all of them.
    /// </summary>
    public void BuildIndexes()
    {
        chapterQuests.Clear();
        var insertOrder = new List<int>();
        foreach (var (id, d) in quests)
        {
            if (!chapterQuests.TryGetValue(d.Chapter, out var l)) { chapterQuests[d.Chapter] = l = new List<uint>(); insertOrder.Add(d.Chapter); }
            l.Add(id);
        }
        chapterOrder = FieldMeta.AtlMapOrder(insertOrder);
        groupQuests.Clear();
        foreach (var (id, d) in quests)
            if (d.Require.GroupId != 0)
            {
                if (!groupQuests.TryGetValue(d.Require.GroupId, out var g)) groupQuests[d.Require.GroupId] = g = new List<uint>();
                g.Add(id);
            }
        // FUN_14074f160 (questdata.cpp:2416, :2453-2458): m_128 takes each non field mission (type 4) auto start quest
        // that is not locked (m_30); m_1f8 takes each field mission with a field under its first field
        // and m_360 (:2413-2414) each quest with usePostbox (m_33)
        autoStartQuests.Clear();
        fieldMissionQuests.Clear();
        missionAttackQuests.Clear();
        postboxQuests.Clear();
        allianceQuests.Clear();
        remoteAcceptQuests.Clear();
        foreach (var (id, d) in quests)
        {
            if (d.UsePostbox) postboxQuests.Add(id);
            if (d.RemoteAccept == 1) remoteAcceptQuests.Add(id);         // :2470-2471 m_1d8, every quest of m_320.m_0 == 1
            if (d.Type != 4 && d.AutoStart && !d.Locking) autoStartQuests.Add(id);
            if (d.Type == 9)                                              // :2418-2419 m_318 by m_4c
            {
                if (!allianceQuests.TryGetValue(d.Alliance, out var a)) allianceQuests[d.Alliance] = a = new List<uint>();
                a.Add(id);
            }
            if (d.Type == 4 && d.Fields.Length > 0)
            {
                if (!fieldMissionQuests.TryGetValue(d.Fields[0], out var f)) fieldMissionQuests[d.Fields[0]] = f = new List<uint>();
                f.Add(id);
            }
            else if (d.Type == 8 && d.Fields.Length > 0)                  // questdata.cpp:2461-2468 m_240
            {
                if (!missionAttackQuests.TryGetValue(d.Fields[0], out var m)) missionAttackQuests[d.Fields[0]] = m = new List<uint>();
                m.Add(id);
            }
        }
        foreach (var keys in itemKeyQuests) keys.Clear();
        foreach (var (id, d) in quests)
            foreach (var c in d.Conditions)
            {
                if (c.Type != 3 && c.Type != 0xad) continue;
                var keys = itemKeyQuests[c.Type == 3 ? 0 : 1];
                foreach (uint key in Split(c.Code.Text))
                {
                    if (!keys.TryGetValue(key, out var l)) keys[key] = l = new List<uint>();
                    l.Add(id);
                }
            }

        // once per list: this quest is the only one adding its own id in this pass, so only a quest named twice in its own
        // require (or selectable) list could add it twice; the first time it is named adds it. A second BuildIndexes (after
        // more AddQuests) builds the lists again from the start, in id order.
        foreach (var d in quests.Values) { d.Following.Clear(); d.RequiredBy.Clear(); }
        foreach (var (id, d) in quests)
        {
            for (int i = 0; i < d.RequireQuest.Length; i++)
                if (Array.IndexOf(d.RequireQuest, d.RequireQuest[i]) == i && quests.TryGetValue(d.RequireQuest[i], out var other))
                {
                    other.RequiredBy.Add(id);
                    other.Following.Add(id);
                }
            for (int i = 0; i < d.SelectableQuest.Length; i++)
                if (Array.IndexOf(d.SelectableQuest, d.SelectableQuest[i]) == i && quests.TryGetValue(d.SelectableQuest[i], out var other)) other.Following.Add(id);
        }

        BuildLockedDependents();

        foreach (int chain in chapterOrder)
        {
            var ids = chapterQuests[chain];
            if (ids.Count < 2) continue;
            QuestData head = null;
            bool invalid = false;
            foreach (uint id in ids)
            {
                if (!quests.TryGetValue(id, out var q)) continue;
                if (q.Repeat != 0 || q.Type == 2 || q.Type == 3) { invalid = true; break; }
                var prev = q.RequireQuest.Concat(q.SelectableQuest).ToArray();
                if (prev.Length == 0) { head = q; break; }
                // the first previous quest that exists decides: one of this chapter means q is not the head
                foreach (uint p in prev)
                {
                    if (!quests.TryGetValue(p, out var pq)) continue;
                    if (pq.Chapter == chain) break;
                    head = q;
                    break;
                }
                if (head != null) break;
            }
            if (invalid || head == null) continue;
            var ordered = new List<uint>();
            CollectChain(chain, ordered, head, 0);
            if (ordered.Count != ids.Count) continue;
            chapterQuests[chain] = ordered;
        }
    }

    /// <summary>QuestDataTable::GetQuestIdsByAlliance (@0x14074d2b0, questdata.cpp:1983): m_318, the alliance's type 9 quests in
    /// quest id order (BuildIndexes adds them in its m_quests walk); empty for an alliance without any.</summary>
    public IReadOnlyList<uint> QuestIdsByAlliance(int alliance) =>
        allianceQuests.TryGetValue(alliance, out var l) ? l : Array.Empty<uint>();

    /// <summary>QuestDataTable::FUN_14074d360 (@0x14074d360, questdata.cpp:1993): m_240, the type-8 mission-attack quests whose
    /// first field is <paramref name="fieldId"/>, in quest id order; empty for any other field.</summary>
    public IReadOnlyList<uint> MissionAttackQuestsByField(int fieldId) =>
        missionAttackQuests.TryGetValue((uint)fieldId, out var l) ? l : Array.Empty<uint>();

    /// <summary>CQuestManager::FUN_1416d0800 (@0x1416d0800, questmanager_2.cpp:1707-1719): the alliance (m_4c) of the first
    /// active type-8 quest on <paramref name="fieldId"/>, or 0 when none is active. Non-zero is CQuestManager::FUN_1416d0e60
    /// (@0x1416d0e60, :1788-1791).</summary>
    public int MissionAttackAlliance(int fieldId, Func<uint, bool> isQuestActive)
    {
        if (isQuestActive == null) return 0;
        var ids = MissionAttackQuestsByField(fieldId);
        for (int i = 0; i < ids.Count; i++)
        {
            uint qid = ids[i];
            if (!isQuestActive(qid)) continue;
            if (quests.TryGetValue(qid, out var data)) return data.Alliance;
        }
        return 0;
    }

    /// <summary>QuestDataTable::FUN_14074e0d0 (questdata.cpp @0x14074e0d0): m_360, the postbox quests in quest id order.</summary>
    public IReadOnlyList<uint> PostboxQuestIds => postboxQuests;

    /// <summary>QuestDataTable::GetRemoteAcceptQuestIds (questdata.cpp @0x14074d410): m_1d8, the quests whose remoteAccept useRemote is
    /// kind 1 (cinematic), in quest id order: BuildIndexes adds them in its m_quests walk (:2470-2471). SortQuestIdsByLevel (@0x140750ea0,
    /// a level qsort of m_1d8) has no caller in the client exe (no call, jump or pointer to it), so the list keeps the id order.</summary>
    public IReadOnlyList<uint> RemoteAcceptQuestIds => remoteAcceptQuests;

    /// <summary>QuestDataTable::GetAutoStartAndMapQuestIds (questdata.cpp @0x14074d080): the auto start quests (m_128) then
    /// the field missions of the field (m_1f8), both in quest id order, added to <paramref name="into"/>.</summary>
    public void AutoStartAndMapQuestIds(int fieldId, List<uint> into)
    {
        into.AddRange(autoStartQuests);
        if (fieldMissionQuests.TryGetValue((uint)fieldId, out var f)) into.AddRange(f);
    }

    /// <summary>QuestDataTable::GetQuestIdsByKey (m_148[kind]): the quests whose type 3 (kind 0) or type 0xad (kind 1)
    /// condition codes name the key, in quest id order; empty when none do.</summary>
    public IReadOnlyList<uint> QuestIdsByKey(uint key, int kind) =>
        (uint)kind < 2 && itemKeyQuests[kind].TryGetValue(key, out var l) ? l : Array.Empty<uint>();

    /// <summary>CollectChainQuestIds: depth first along the following quests that stay in the chapter (the depth counts every visit).</summary>
    void CollectChain(int chain, List<uint> into, QuestData q, int depth)
    {
        if (depth > 1000 || q == null || q.Chapter != chain) return;
        if (into.Contains((uint)q.Id)) return;
        into.Add((uint)q.Id);
        foreach (uint f in q.Following)
            CollectChain(chain, into, Quest(f), ++depth);
    }

    /// <summary>
    /// FUN_1416e7c00: one chapter text file. Each available chapter's name with the object words replaced, and isTutorial
    /// read as an int (TinyXML QueryIntAttribute: "1" is a tutorial, a value that is not a number such as "OK" leaves it 0).
    /// A later row of the same id wins.
    /// </summary>
    public void AddChapters(XDocument doc, Dictionary<int, Chapter> into)
    {
        foreach (var c in doc.Root?.Elements("chapter") ?? Enumerable.Empty<XElement>())
        {
            if (!Available(c)) continue;
            int id = 0, tutorial = 0;
            QueryInt(c, "id", ref id);
            QueryInt(c, "isTutorial", ref tutorial);
            into[id] = new Chapter(id, Words.ReplaceObjectWords((string)c.Attribute("name") ?? ""), tutorial != 0);
        }
    }

    public void AddChapters(XDocument doc) => AddChapters(doc, chapters);

    /// <summary>
    /// FUN_1416e4590: each quest's description row (the last available row of a quest wins): name and summary (both the
    /// name attribute), desc, complete and descFameUI with backslash-n turned into line breaks, manual split on "|" (each
    /// part trimmed on the right) and count parsed on "|". FUN_1416e43d0's object words are replaced when read. The rows
    /// of another locale are skipped, as the field mission texts are.
    /// </summary>
    public void AddDescriptions(XDocument doc, Dictionary<uint, QuestDescription> into)
    {
        var rows = new Dictionary<uint, QuestDescription>();
        foreach (var q in doc.Root?.Elements("quest") ?? Enumerable.Empty<XElement>())
        {
            if (!Available(q)) continue;
            rows[(uint)FieldMissions.Int((string)q.Attribute("questID"))] = QuestDescription.Read(q);
        }
        foreach (var (id, n) in rows) into[id] = n;
    }

    public void AddDescriptions(XDocument doc)
    {
        AddDescriptions(doc, descriptions);
        foreach (var d in descriptions.Values) d.ClearMarkers();
    }

    // ---- QuestDataTable / CQuestUIData lookups -------------------------------------------------------------------

    /// <summary>GetQuestData, null when the quest is not in the table.</summary>
    public QuestData Quest(uint id) => questById.TryGetValue(id, out var q) ? q : null;
    public QuestData Quest(int id) => Quest((uint)id);

    /// <summary>Every quest of the table, in quest id order.</summary>
    public IEnumerable<QuestData> Quests => quests.Values;

    /// <summary>GetChapterIds: the chapter ids in m_chapter's order.</summary>
    public IReadOnlyList<int> ChapterIds => chapterOrder;

    /// <summary>GetQuestIdsByChapter: the chapter's quest ids, chain order when it was reordered, else id order.</summary>
    public IReadOnlyList<uint> QuestIdsByChapter(int chapter) =>
        chapterQuests.TryGetValue(chapter, out var l) ? l : Array.Empty<uint>();

    /// <summary>FUN_1416e7f30: the chapter's text, null when it has none.</summary>
    public Chapter ChapterText(int chapter) => chapters.TryGetValue(chapter, out var c) ? c : null;

    /// <summary>FUN_1416e8060: the chapter is a tutorial chapter.</summary>
    public bool IsTutorial(int chapter) => ChapterText(chapter)?.Tutorial ?? false;

    /// <summary>
    /// GetQuestName (questuidata.cpp): the quest's name, the object words replaced, after the repeat kind's word for a
    /// repeatable (s_quest_repeat_infinite, common string 1504), daily (s_quest_repeat_daily, 1505) or weekly
    /// (s_quest_repeat_week) quest, then the value words replaced. Empty when the quest has no text or no data.
    /// </summary>
    public string QuestName(int id)
    {
        if (!descriptions.TryGetValue((uint)id, out var row)) return "";
        var d = Quest(id);
        if (d == null) return "";
        string name = Words.ReplaceObjectWords(row.Name);
        name = d.Repeat switch
        {
            1 => Common("s_quest_repeat_infinite") + " " + name,
            2 => Common("s_quest_repeat_daily") + " " + name,
            3 => Common("s_quest_repeat_week") + " " + name,
            _ => name,
        };
        return Words.ReplaceValueWords(name);
    }

    /// <summary>GetQuestNameWithLevel (questuidata.cpp:256 @0x1416e5210): FUN_14028dfa0 of the common string
    /// <paramref name="key"/> with GetQuestName and the quest's level; the name alone without quest data.</summary>
    public string QuestNameWithLevel(int id, string key = "s_quest_name_with_level")
    {
        string name = QuestName(id);
        var d = Quest(id);
        return d == null ? name : ClientFormat.Format(Common(key), name, d.Level);
    }

    /// <summary>The "old epic" kind GetQuestTitle gives a locked epic quest (its literal, not a string table row).</summary>
    public const string OldEpicKind = "\uad6c\uc5d0\ud53d";

    /// <summary>
    /// GetQuestTitle (questuidata.cpp:342 @0x1416e5900): "[kind] name". The kind is the quest's SpecialQuestType row (string
    /// table 0x50), else by quest type (FUN_14074bc90): common strings 1501-1503 (s_quest_main_quest, s_quest_sub_quest,
    /// s_quest_event_quest) for 0-2, then s_quest_daily_mission 3, s_quest_field_mission 4, s_quest_event_mission 5,
    /// s_quest_guild_quest 6, s_quest_field_quest 8, s_quest_alliance_quest 9, none for any other. A locked (m_30) epic quest
    /// (FUN_14074b050 == 0) is <see cref="OldEpicKind"/> whatever the row says. The name is GetQuestName, or with
    /// <paramref name="withLevel"/> GetQuestNameWithLevel(s_quest_name_with_level).
    /// </summary>
    public string QuestTitle(int id, bool withLevel)
    {
        var d = Quest(id);
        string kind = Words.Get(ReservedWords.SpecialQuestType, id);
        if (kind.Length == 0)
            kind = (d?.Type ?? 11) switch
            {
                0 => Common("s_quest_main_quest"), 1 => Common("s_quest_sub_quest"), 2 => Common("s_quest_event_quest"),
                6 => Common("s_quest_guild_quest"), 3 => Common("s_quest_daily_mission"), 4 => Common("s_quest_field_mission"),
                5 => Common("s_quest_event_mission"), 8 => Common("s_quest_field_quest"), 9 => Common("s_quest_alliance_quest"),
                _ => "",
            };
        if (d != null && d.Type == 0 && d.Locking) kind = OldEpicKind;
        return $"[{kind}] {(withLevel ? QuestNameWithLevel(id) : QuestName(id))}";
    }

    /// <summary>FUN_14074b790: a field quest (type 8) or one with forceRegistGuide is always registered.</summary>
    public bool ForceRegist(int id)
    {
        var d = Quest(id);
        return d != null && (d.Type == 8 || d.ForceRegist);
    }

    // ---- chapter field codes (BuildChapterFieldCodes) -------------------------------------------------------------

    /// <summary>
    /// BuildChapterFieldCodes: each chapter's region and continent code, those of the field its first quest's start npc
    /// stands in (CFieldMetaTable::FindNpcField: the first of the npc's fields whose time window, if it has one, holds the
    /// server time, FUN_1406fbb50) per table/fielddata.xml (CFieldData continentCode / regionCode). The client builds them
    /// when the table loads; here they are built on the first call, the time window checked by the caller (it needs the
    /// server time). FieldMetaData's npcs without npc data are skipped by the client (FindNpcData); every quest start npc
    /// has npc data.
    /// </summary>
    public void BuildChapterFieldCodes(FieldMeta meta, IReadOnlyDictionary<int, (int Continent, int Region)> fields,
                                       Func<int, int, bool> npcFieldOpen)
    {
        regionCodes.Clear();
        continentCodes.Clear();
        foreach (int chapter in chapterOrder)
        {
            var ids = chapterQuests[chapter];
            if (ids.Count == 0) continue;
            var d = Quest(ids[0]);
            if (d == null) continue;
            if (!meta.NpcFields.TryGetValue(d.StartNpc, out var npcFields)) continue;
            int? field = null;
            foreach (int f in npcFields)
                if (!meta.TimedNpcFields.Contains((d.StartNpc, f)) || npcFieldOpen(d.StartNpc, f)) { field = f; break; }
            if (field == null || !fields.TryGetValue(field.Value, out var codes)) continue;
            regionCodes[chapter] = codes.Region;
            continentCodes[chapter] = codes.Continent;
        }
        FieldCodesBuilt = true;
    }

    readonly Dictionary<int, int> regionCodes = new(), continentCodes = new();
    public bool FieldCodesBuilt { get; private set; }

    /// <summary>GetChapterRegionCode, 0 when the chapter has none.</summary>
    public int ChapterRegionCode(int chapter) => regionCodes.TryGetValue(chapter, out var v) ? v : 0;
    /// <summary>GetChapterContinentCode, 0 when the chapter has none.</summary>
    public int ChapterContinentCode(int chapter) => continentCodes.TryGetValue(chapter, out var v) ? v : 0;

    /// <summary>
    /// CFieldData::LoadFieldData over table/fielddata.xml: each fieldData's continentCode and regionCode from its
    /// environment FUN_14028f8d0 picks (fielddata.cpp:583, FieldData.SelectedEnvironment); a field with none is not loaded.
    /// </summary>
    public static Dictionary<int, (int Continent, int Region)> FieldCodes(Ms2.Formats.Pack.PackSet packs, XDocument doc)
    {
        var codes = new Dictionary<int, (int, int)>();
        foreach (var fd in doc.Root?.Elements("fieldData") ?? Enumerable.Empty<XElement>())
        {
            int id = 0;
            QueryUInt(fd, "id", ref id);
            var env = Ms2.Formats.World.FieldData.SelectedEnvironment(packs, fd);
            if (env == null) continue;
            int continent = 0, region = 0;
            var p = env.Element("property");
            if (p != null) { QueryInt(p, "continentCode", ref continent); QueryInt(p, "regionCode", ref region); }
            codes[id] = (continent, region);
        }
        return codes;
    }

    // ---- TinyXML attribute queries ---------------------------------------------------------------------------------

    /// <summary>QueryIntAttribute: sscanf "%d"; a value that does not start with a number leaves the field as it was.</summary>
    public static void QueryInt(XElement e, string name, ref int v)
    {
        var s = (string)e.Attribute(name);
        if (s != null && ScanInt(s, out long n)) v = (int)n;
    }

    /// <summary>QueryUnsignedAttribute: sscanf "%u".</summary>
    public static void QueryUInt(XElement e, string name, ref int v)
    {
        var s = (string)e.Attribute(name);
        if (s != null && ScanInt(s, out long n)) v = (int)(uint)n;
    }

    /// <summary>QueryUnsignedAttribute into an unsigned field.</summary>
    public static void QueryUInt(XElement e, string name, ref uint v)
    {
        var s = (string)e.Attribute(name);
        if (s != null && ScanInt(s, out long n)) v = (uint)n;
    }

    /// <summary>QueryBoolAttribute (MS2's TinyXML 2.6): true / yes / 1 and false / no / 0, any case; anything else leaves it.</summary>
    public static void QueryBool(XElement e, string name, ref bool v)
    {
        var s = (string)e.Attribute(name);
        if (string.IsNullOrEmpty(s)) return;
        switch (s.ToLowerInvariant())
        {
            case "true": case "yes": case "1": v = true; break;
            case "false": case "no": case "0": v = false; break;
        }
    }

    static bool ScanInt(string s, out long v)
    {
        v = 0;
        int i = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        bool neg = false;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) neg = s[i++] == '-';
        int start = i;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9') v = v * 10 + (s[i++] - '0');
        if (i == start) return false;
        if (neg) v = -v;
        return true;
    }

    /// <summary>Parse_14021a1f0 (commonenum.cpp:703): a navi row's type, any case; 3 when absent or unknown.</summary>
    static int NaviKind(string s) =>
        s == null ? 3 : s.Equals("npc", StringComparison.OrdinalIgnoreCase) ? 0
        : s.Equals("interact", StringComparison.OrdinalIgnoreCase) ? 1
        : s.Equals("liftable", StringComparison.OrdinalIgnoreCase) ? 2 : 3;

    /// <summary>XmlSplit over ",": each part's unsigned value.</summary>
    static uint[] Split(string s) =>
        FieldMissions.Tokens(s, ",").Select(p => (uint)FieldMissions.Long(p)).ToArray();

    /// <summary>XmlSplit over "," into an int array: each part's atoi.</summary>
    static int[] SplitInt(string s) => FieldMissions.Tokens(s, ",").Select(FieldMissions.Int).ToArray();

    /// <summary>QueryUnsignedAttribute into an unsigned short (XmlGetAttr's unsigned short form keeps the low 16 bits).</summary>
    static void QueryUShort(XElement e, string name, ref int v)
    {
        int n = v;
        QueryUInt(e, name, ref n);
        v = (ushort)n;
    }

    static XDocument Parse(string text) => XDocument.Parse(text.TrimStart('﻿'));
}
