using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui.WorldMap;

namespace Ms2.Ui.Tests;

/// <summary>The real quest, field, npc and map tables of a data set with a made-up character: records the test gives and a level.</summary>
sealed class WorldMapQuestRig : IQuestContext, IQuestState
{
    public readonly PackSet Packs;
    public readonly QuestTable Table;
    public readonly FieldMeta Meta;
    public readonly WorldMapTable Map;
    public readonly GameTables Names;
    public readonly NpcQuestMarks Marks;
    public readonly QuestRules Rules;
    public readonly QuestMaskTable Masks;
    public readonly Dictionary<int, QuestRecord> Book = new();

    /// <summary>The rig of the data set under test, kept in the fixture's <see cref="PerDataSet{T}"/> slot (the tables take a
    /// while to read; the fixture's end drops them).</summary>
    public static WorldMapQuestRig For(PerDataSet<WorldMapQuestRig> slot, string env) =>
        slot.Value ??= new WorldMapQuestRig(env == "MS2_DATA" ? "KR" : "NA");

    WorldMapQuestRig(string locale)
    {
        Packs = TestData.Packs(DataSets.Dir());
        Meta = FieldMeta.Load(Packs);
        Names = GameTables.Shared(Packs, "en");
        Map = WorldMapTable.Load(Packs, Names.MapName, id => Meta.ParentFields.TryGetValue(id, out int p) ? p : null);
        Table = QuestTable.Load(Packs, new GameStrings(Packs, "en").Languages, locale, _ => true);
        Marks = new NpcQuestMarks(Table);
        Rules = new QuestRules(Table, this);
        Masks = new QuestMaskTable(Packs);
    }

    public int Lv = 99;
    public int JobGroupId = 1;

    public WorldMapQuests Quests(int fieldId = 2000001) => new()
    {
        Table = Table, State = this, Rules = Rules, Marks = Marks, Meta = Meta, Map = Map, Masks = Masks,
        Common = id => Names.Common(id), MapName = id => Names.MapName((int)id) ?? "", FieldId = fieldId,
    };

    public void Reset() { Book.Clear(); Tags = null; }
    public void Start(int id, bool complete = false) => Book[id] = new QuestRecord(id, 1, 1, 0, 0, complete, false);
    public void Reward(int id) => Book[id] = new QuestRecord(id, 2, 1, 1, 0, false, false);

    // IQuestState
    public IReadOnlyList<QuestRecord> Records => Book.Values.OrderBy(r => r.Id).ToList();
    public QuestRecord Get(int questId) => Book.TryGetValue(questId, out var r) ? r : null;
    public bool CanStart(int questId) => Rules.CanStart(questId) == true;
    public int PlayerLevel => Lv;
    public bool NpcFieldOpen(int npcId, int fieldId) => true;

    // IQuestContext
    public long ServerTime { get; set; } = 1_800_000_000;
    public long ZoneOffset { get; set; }
    public long CharacterId { get; set; } = 1;
    public int? Selector { get; set; } = 0;
    public int? Level => Lv;
    public int? GearScore { get; set; }
    public int? JobGroup => JobGroupId;
    public int? SubJob { get; set; }
    public long? CharacterTime { get; set; }
    public bool? InGuild { get; set; }
    public int? GuildLevel { get; set; }
    public int? GuildNpcLevel { get; set; }
    public long? GuildMemberTime { get; set; }
    public bool? AchievementDone(uint id) => null;
    public bool? AchievementGradeCleared(uint id, int grade) => null;
    public Func<int, int?> FameGradeOf = _ => null;
    public int? FameGrade(int alliance) => FameGradeOf(alliance);
    public int? MasteryGrade(int type) => null;
    public int? DungeonRecord(uint dungeon) => null;
    public int? DungeonEnterState(uint dungeon) => null;
    public int? DungeonHelperReward(uint dungeon) => null;
    public int? MentoringRole { get; set; }
    public bool? Vip { get; set; }
    public bool? HasEquipment(uint[] items) => null;
    /// <summary>The term tags the login list registered; null = no list yet (every tag unknown).</summary>
    public Dictionary<string, TermTag> Tags;
    public (bool Known, TermTag Tag) TermTag(string name) => (Tags != null, Tags?.GetValueOrDefault(name));
    public bool? HasStamp(int questId) => null;
    public int? FieldId { get; set; }
    public int? ParentField(int field) => Meta.ParentFields.TryGetValue(field, out int p) ? p : null;
    public Func<int, int?> DailyCountOf = _ => 0, WeeklyCountOf = _ => 0;
    public int? DailyCount(int questId) => DailyCountOf(questId);
    public int? WeeklyCount(int questId) => WeeklyCountOf(questId);
}
