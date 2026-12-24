namespace Ms2.Quest;

/// <summary>A goal of a quest apart from its count: how much is done of how much, when the client counts it.</summary>
public readonly record struct QuestGoalNote(string Text, long Count, long Goal, bool Counted, bool Done);

/// <summary>
/// What a quest list says of its quests in a few words: the level and the goal a quest is at, how many of a chapter are done, how
/// many quests are tracked. The words are <see cref="QuestTable.ConditionText"/>'s, the states the log's.
/// </summary>
public sealed class QuestNotes(QuestLog log)
{
    /// <summary>A goal of a quest. A finished quest's goals are done.</summary>
    public QuestGoalNote Goal(int id, int index)
    {
        var d = log.Table.Quest(id);
        if (d == null || (uint)index >= (uint)d.Conditions.Count) return new("", 0, 0, false, false);
        string text = log.Table.ConditionText(id, index, null);
        var q = log.State?.Get(id);
        var (count, goal, done) = At(d, q, index);
        return new(text, count, goal, log.Table.ConditionText(id, index, log.State) != text, done);
    }

    static (long Count, long Goal, bool Done) At(QuestData d, QuestRecord q, int index)
    {
        long goal = d.Conditions[index].Goal, count = q == null ? 0 : q.IsRewarded ? goal : q.Progress != null && index < q.Progress.Length ? q.Progress[index] : 0;
        count = Math.Clamp(count, 0, Math.Max(0, goal));
        return (count, goal, q != null && (q.IsRewarded || q.Complete || goal > 0 && count >= goal));
    }

    /// <summary>The sign of a quest's state as it is now (<see cref="QuestLog.QuestStateName"/>); null without a record of it.</summary>
    public string Sign(int id) => log.State?.Get(id) is { } q ? log.QuestStateName(q) : null;

    /// <summary>A level as the journal writes a quest's.</summary>
    public string LevelText(int level) => ClientFormat.Format(log.Table.Common("s_quest_standard_level"), level);

    /// <summary>The quest's level, 0 for one without data; whether every goal is met and only its end is left; and the first goal
    /// that is not met, -1 for none.</summary>
    public (int Level, bool Ready, int Next) Of(int id)
    {
        if (log.Table.Quest(id) is not { } d) return (0, false, -1);
        if (log.State?.Get(id) is not { IsActive: true } q) return (d.Level, false, -1);
        if (q.Complete) return (d.Level, true, -1);
        for (int i = 0; i < d.Conditions.Count; i++) if (!At(d, q, i).Done) return (d.Level, false, i);
        return (d.Level, false, -1);
    }

    /// <summary>How many of a chapter's quests are done, of how many.</summary>
    public (int Done, int All) Chapter(int chapter)
    {
        int done = 0, all = 0;
        foreach (uint id in log.Table.QuestIdsByChapter(chapter))
        {
            all++;
            if (log.State?.Get((int)id) is { IsRewarded: true }) done++;
        }
        return (done, all);
    }

    /// <summary>How many quests in progress are tracked.</summary>
    public int Tracked()
    {
        int n = 0;
        if (log.State == null) return 0;
        foreach (var q in log.State.Records) if (q.IsActive && log.TrackingState(q) != 0) n++;
        return n;
    }
}
