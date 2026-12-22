using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The end of a time-limited quest: the tracker's period line (UIQuestGuideDialog::SetQuestPeriod @0x141aac6a0,
/// uiquesteventlistener.cpp:857) and the first line of the quest log's story (QuestProgressStory, uiquestdialog.cpp:1019),
/// both CQuest::GetEndTime (questdata.cpp:229) on the character's quest state.
/// </summary>
[DataFixture]
public class QuestDeadlineTests
{
    static readonly PerDataSet<WorldMapQuestRig> Rigs = new();

    static WorldMapQuestRig Rig()
    {
        var rig = WorldMapQuestRig.For(Rigs, DataSets.Var);
        rig.Reset();
        return rig;
    }

    static string When(QuestTable t, string key, long end)
    {
        var d = DateTimeOffset.FromUnixTimeSeconds(end).UtcDateTime;
        return ClientFormat.Format(t.Common(key), d.Year, d.Month, d.Day, d.Hour, d.Minute);
    }

    /// <summary>Every time-limited quest of the data, an hour after it was taken.</summary>
    [Test]
    [GameData]
    public void TheTrackerShowsTheEndOfEveryTimeLimitedQuest()
    {
        var rig = Rig();
        long start = rig.ServerTime - 3600, tagEnd = rig.ServerTime + 86400 * 30;
        var limited = rig.Table.Quests.Where(QuestCommon.IsTimeLimited).ToList();
        Assert.That(limited, Is.Not.Empty);
        rig.Tags = limited.Where(d => d.Schedule.Length != 0).Select(d => d.Schedule).Distinct()
            .ToDictionary(s => s, _ => new TermTag(start - 3600, tagEnd, false));
        var guide = new QuestGuideController { Table = rig.Table, State = rig };
        int running = 0, over = 0;
        foreach (var d in limited)
        {
            var r = new QuestRecord(d.Id, 1, start, 0, 1, false, QuestCommon.IsExpired(d, new QuestRecord(d.Id, 1, start, 0, 1, false, false), rig) == true);
            var o = guide.QuestEntity(r);
            if (r.Expired)
            {
                over++;
                Assert.That((o["period"], o["expired"]), Is.EqualTo(((object)rig.Table.Common("s_quest_end_time_expired"), (object)1)), d.Id.ToString());
                continue;
            }
            running++;
            long end = QuestCommon.EndTime(d, r, rig).Value;
            Assert.That(end, Is.GreaterThan(rig.ServerTime), d.Id.ToString());
            Assert.That(o.GetValueOrDefault("period"), Is.EqualTo(When(rig.Table, "s_quest_end_time", end)), d.Id.ToString());
            Assert.That(o["expired"], Is.EqualTo(0), d.Id.ToString());
        }
        TestContext.Out.WriteLine($"{limited.Count} limited, {running} running, {over} over");
        Assert.That(running, Is.Not.Zero);
    }

    [Test]
    [GameData]
    public void AQuestWithoutAnEndOrWithAnUnknownOneHasNoPeriod()
    {
        var rig = Rig();
        var guide = new QuestGuideController { Table = rig.Table, State = rig };
        var free = rig.Table.Quests.First(d => !QuestCommon.IsTimeLimited(d));
        Assert.That(guide.QuestEntity(new QuestRecord(free.Id, 1, rig.ServerTime, 0, 1, false, false)), Does.Not.ContainKey("period"));
        // no term tag list yet
        if (rig.Table.Quests.FirstOrDefault(d => d.Schedule.Length != 0) is { } tagged)
            Assert.That(guide.QuestEntity(new QuestRecord(tagged.Id, 1, rig.ServerTime, 0, 1, false, false)), Does.Not.ContainKey("period"));
    }

    [Test]
    [GameData]
    public void TheLogsStoryStartsWithTheEnd()
    {
        var rig = Rig();
        var d = rig.Table.Quests.First(q => q.DurationMinutes != 0 && q.Schedule.Length == 0 && q.ResetType == 0);
        long start = rig.ServerTime, end = start + d.DurationMinutes * 60;
        rig.Book[d.Id] = new QuestRecord(d.Id, 1, start, 0, 1, false, false);
        var c = new QuestDialogController { Log = new QuestLog(rig.Table, rig), OpenSubTab = 1 };
        var (rt, p) = TestData.Movies(rig.Packs).Open(c.Movie, r => { r.Budget = 20_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(rig.Names)) { ClientStageW = 1920, ClientStageH = 1080 };
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        c.SelectQuest(d.Id);
        string story = (h.FindNamed("story", h.Child("m_questInfo") as AsDisplayObject) as AsTextField)?.Text;
        Assert.That(story, Does.StartWith(System.Text.RegularExpressions.Regex.Replace(When(rig.Table, "s_quest_dialog_end_time", end), "<[^>]*>", "")));
    }
}
