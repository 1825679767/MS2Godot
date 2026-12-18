using System.Linq;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Net;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>
/// Every npc in a field asks its quest mark again every second (CNpc::RefreshQuestState): over the real quest table the
/// question makes no object, so the field's steady frames do not feed the collector.
/// </summary>
[DataFixture]
public class NpcQuestMarksAllocTests
{
    [Test]
    [GameData]
    public void TheMarkOfEveryQuestNpcMakesNoObject()
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = QuestTable.Load(packs, new[] { "en" }, DataSets.Name == "gms2" ? "NA" : "KR", _ => true);
        var marks = new NpcQuestMarks(table);
        var state = new LiveQuestState(new QuestBook(), table, null, 1, 30, 2000001, null) { JobSource = () => 1 };
        var rules = new QuestRules(table, state);
        int[] npcs = table.Quests.Select(q => q.StartNpc).Where(n => n != 0).Distinct().Take(400).ToArray();
        int marked = 0;
        void Run()
        {
            marked = 0;
            foreach (int npc in npcs)
                if (marks.Get(npc, state, rules).State == 0) marked++;
        }
        Run();
        Assert.That(npcs, Has.Length.GreaterThan(100));
        Assert.That(marked, Is.GreaterThan(0), "some npc offers a quest to a new level 30 character");
        Assert.That(Alloc.Least(Run), Is.EqualTo(0), "the least of up to 5 windows");
    }
}
