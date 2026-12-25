using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>GetQuestTitle (questuidata.cpp:342): "[kind] name" for the quest postbox rows and the quest whisper.</summary>
[DataFixture]
public class QuestTitleTests
{
    [Test]
    [GameData]
    public void TheTitleIsTheKindInBracketsThenTheName()
    {
        using var packs = new PackSet(DataSets.Dir());
        var t = QuestTable.Load(packs, new GameStrings(packs, "en").Languages, "KR", _ => true);
        string Row(QuestData q) => t.Words.Get(ReservedWords.SpecialQuestType, q.Id);
        // an event quest (questType 2) without a row: common string 1503, s_quest_event_quest; with the level, s_quest_name_with_level
        var ev = t.Quests.First(q => q.Type == 2 && Row(q).Length == 0 && t.QuestName(q.Id).Length != 0 && !q.Locking);
        string name = t.QuestName(ev.Id);
        Assert.That(t.QuestTitle(ev.Id, false), Is.EqualTo($"[{t.Common("s_quest_event_quest")}] {name}"));
        Assert.That(t.QuestTitle(ev.Id, true), Is.EqualTo($"[{t.Common("s_quest_event_quest")}] " + string.Format(DataSets.Name == "cms2" ? "{0} \uff08{1}\u7ea7\uff09" : "{0} (Lv. {1})", name, ev.Level)), "s_quest_name_with_level");
        // a quest with a SpecialQuestType row (string table 0x50) takes that row (job rank quests)
        var special = t.Quests.First(q => Row(q).Length != 0);
        Assert.That(t.QuestTitle(special.Id, false), Is.EqualTo($"[{Row(special)}] {t.QuestName(special.Id)}"));
        // an epic quest without a row: s_quest_main_quest; a locked epic quest: the old epic literal
        var epic = t.Quests.First(q => q.Type == 0 && !q.Locking && t.Words.Get(ReservedWords.SpecialQuestType, q.Id).Length == 0 && t.QuestName(q.Id).Length != 0);
        Assert.That(t.QuestTitle(epic.Id, false), Is.EqualTo($"[{t.Common("s_quest_main_quest")}] {t.QuestName(epic.Id)}"));
        var old = t.Quests.First(q => q.Type == 0 && q.Locking);
        Assert.That(t.QuestTitle(old.Id, false), Does.StartWith($"[{QuestTable.OldEpicKind}] "));
        // a locked quest of another type keeps its kind
        var lockedEvent = t.Quests.First(q => q.Type == 2 && q.Locking && Row(q).Length == 0);
        Assert.That(t.QuestTitle(lockedEvent.Id, false), Does.StartWith($"[{t.Common("s_quest_event_quest")}] "));
        // no quest data: no kind, no name
        Assert.That(t.QuestTitle(1, false), Is.EqualTo("[] "));
    }
}
