
namespace Ms2.Quest;

/// <summary>
/// SHOT FIXTURE, not game state: made-up quest records so a shot can show the quest log's rows (--questlog-fixture). The
/// real state comes from the server (<see cref="IQuestState"/>); offline the character has none. Picked from the quest
/// table only, in its own order: of the first two epic chapters with a name, the first has every quest rewarded, the
/// second its first quest rewarded, its second in progress and registered, its third in progress with every condition met;
/// the first quest of each of the first three world chapters with a name is in progress; and the first quest of every
/// chapter the character has no record of can be accepted, when its level is set (the level 0 development chapters are
/// left out).
/// </summary>
public sealed class QuestShotState : IQuestState
{
    readonly QuestTable table;
    readonly SortedDictionary<int, QuestRecord> records = new();

    public QuestShotState(QuestTable table, int playerLevel)
    {
        this.table = table;
        PlayerLevel = playerLevel;
        var named = table.ChapterIds.Where(c => table.ChapterText(c) != null && !table.IsTutorial(c)
                                               && table.QuestIdsByChapter(c).Count >= 3).ToList();
        var epic = named.Where(c => table.Quest(table.QuestIdsByChapter(c)[0]).Type == 0).Take(2).ToList();
        if (epic.Count > 0)
            foreach (uint id in table.QuestIdsByChapter(epic[0])) Add((int)id, 2, 0, false);
        if (epic.Count > 1)
        {
            var ids = table.QuestIdsByChapter(epic[1]);
            Add((int)ids[0], 2, 0, false);
            Add((int)ids[1], 1, 1, false);
            Add((int)ids[2], 1, 0, true);
        }
        foreach (int c in named.Where(c => table.Quest(table.QuestIdsByChapter(c)[0]).Type == 1).Take(3))
            Add((int)table.QuestIdsByChapter(c)[0], 1, 0, false);
    }

    /// <summary>
    /// The given quests in progress (no condition met, tracked or not), started in the listed order, and nothing else: a
    /// capture's state, e.g. the quests a character was given with the server's quest command.
    /// </summary>
    public QuestShotState(QuestTable table, int playerLevel, IEnumerable<int> inProgress, int tracking = 0)
    {
        this.table = table;
        PlayerLevel = playerLevel;
        // started in the listed order: the start time is the position (CollectEpisodes sorts the in-progress chapters by it)
        long start = 0;
        foreach (int id in inProgress) records[id] = new QuestRecord(id, 1, ++start, 0, tracking, false, false);
    }

    readonly HashSet<int> startable;

    QuestShotState(QuestTable table, int playerLevel, HashSet<int> startable) => (this.table, PlayerLevel, this.startable) = (table, playerLevel, startable);

    /// <summary>
    /// A long-played character: of the chapters with a name, in the table's order and over all quest kinds, every third has all its
    /// quests rewarded, every third its first quest rewarded, the next in progress and tracked and the one after it ready to hand in,
    /// and the last third can be begun.
    /// </summary>
    public static QuestShotState Played(QuestTable table, int playerLevel)
    {
        var begin = new HashSet<int>();
        var s = new QuestShotState(table, playerLevel, begin);
        var seen = new Dictionary<int, int>();      // each kind takes its turns by itself
        foreach (int chapter in table.ChapterIds)
        {
            if (table.ChapterText(chapter) == null || table.IsTutorial(chapter)) continue;
            var ids = table.QuestIdsByChapter(chapter);
            if (ids.Count == 0 || table.Quest(ids[0]) is not { Level: > 0 } first) continue;
            int turn = seen[first.Type] = seen.GetValueOrDefault(first.Type) + 1;
            if (turn % 3 == 1) foreach (uint id in ids) s.Add((int)id, 2, 0, false);
            else if (turn % 3 == 0) begin.Add((int)ids[0]);
            else if (ids.Count == 1) s.Add((int)ids[0], 1, 0, false);
            else
            {
                s.Add((int)ids[0], 2, 0, false);
                s.Add((int)ids[1], 1, turn < 60 ? 1 : 0, false);
                if (ids.Count > 2) s.Add((int)ids[2], 1, 0, true);
            }
        }
        return s;
    }

    void Add(int id, int state, int tracking, bool complete) =>
        records[id] = new QuestRecord(id, state, id, state == 2 ? id : 0, tracking, complete, false);

    public IReadOnlyList<QuestRecord> Records => records.Values.ToList();
    public QuestRecord Get(int questId) => records.TryGetValue(questId, out var q) ? q : null;

    public bool CanStart(int questId)
    {
        if (startable != null) return startable.Contains(questId);
        var d = table.Quest(questId);
        if (d == null || d.Level == 0 || records.ContainsKey(questId)) return false;
        var ids = table.QuestIdsByChapter(d.Chapter);
        return ids.Count > 0 && ids[0] == (uint)questId && !ids.Any(i => records.ContainsKey((int)i));
    }

    public int PlayerLevel { get; }
    public long CharacterId => 0;
    public bool NpcFieldOpen(int npcId, int fieldId) => false;
}
