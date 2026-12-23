using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>What a quest list says of its quests in a few words, for every quest of the game data.</summary>
[DataFixture]
public class QuestNotesTests
{
    static readonly PerDataSet<QuestTable> tables = new();
    static QuestTable Table
    {
        get
        {
            if (tables.Value != null) return tables.Value;
            var packs = TestData.Packs(DataSets.Dir());
            return tables.Value = QuestTable.Load(packs, new[] { "en" }, LobbyFeatures.LocaleOf(packs), f => LobbyFeatures.IsEnabled(packs, f));
        }
    }

    static (QuestNotes Notes, QuestLog Log) Of(IQuestState state) { var log = new QuestLog(Table, state); return (new QuestNotes(log), log); }

    /// <summary>A quest just begun has none of its counted goals done and is at its first goal; the count is the end of the words
    /// the journal shows.</summary>
    [Test, GameData]
    public void AQuestJustBegunIsAtItsFirstGoal()
    {
        var table = Table;
        var ids = table.Quests.Where(q => q.Conditions.Count > 0).Select(q => q.Id).ToList();
        var state = new QuestShotState(table, 45, ids);
        var (notes, _) = Of(state);
        int counted = 0;
        Assert.Multiple(() =>
        {
            foreach (int id in ids)
            {
                var (level, ready, next) = notes.Of(id);
                if (level != table.Quest(id).Level || ready || next < 0) Assert.Fail($"quest {id}: level {level}, ready {ready}, at goal {next}");
                for (int i = 0; i < table.Quest(id).Conditions.Count; i++)
                {
                    var g = notes.Goal(id, i);
                    if (g.Counted) counted++;
                    if (g.Count != 0 || g.Done) Assert.Fail($"quest {id} goal {i}: {g}");
                    string shown = table.ConditionText(id, i, state);
                    if (!shown.StartsWith(g.Text) || g.Counted != (shown.Length > g.Text.Length)) Assert.Fail($"quest {id} goal {i}: '{g.Text}' of '{shown}'");
                }
            }
        });
        Assert.That(counted, Is.GreaterThan(100));
    }

    /// <summary>In a long-played character's journal each chapter counts its finished quests, a quest with every goal met is ready, and
    /// a finished one's goals are done.</summary>
    [Test, GameData]
    public void AChapterCountsItsFinishedQuests()
    {
        var table = Table;
        var state = QuestShotState.Played(table, 45);
        var (notes, log) = Of(state);
        foreach (int chapter in table.ChapterIds)
        {
            var ids = table.QuestIdsByChapter(chapter);
            Assert.That(notes.Chapter(chapter), Is.EqualTo((ids.Count(id => state.Get((int)id) is { IsRewarded: true }), ids.Count)));
        }
        foreach (var q in state.Records)
        {
            Assert.That(notes.Of(q.Id).Ready, Is.EqualTo(q.IsActive && q.Complete), $"quest {q.Id}");
            if (q.IsRewarded) for (int i = 0; i < table.Quest(q.Id).Conditions.Count; i++) Assert.That(notes.Goal(q.Id, i).Done, $"quest {q.Id} goal {i}");
        }
        Assert.That(state.Records.Count(q => q.Complete && q.IsActive), Is.GreaterThan(0));
        Assert.That(notes.Tracked(), Is.EqualTo(state.Records.Count(q => q.IsActive && log.TrackingState(q) != 0)).And.GreaterThan(0));
    }

    /// <summary>A quest the client has no data of has no goal and no level.</summary>
    [Test, GameData]
    public void AnUnknownQuestSaysNothing()
    {
        var (notes, _) = Of(new QuestShotState(Table, 45, new[] { 1 }));
        Assert.That((notes.Of(-5), notes.Goal(-5, 0).Text, notes.Goal(-5, 3).Goal), Is.EqualTo(((0, false, -1), "", 0L)));
    }
}
