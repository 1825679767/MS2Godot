using System.Xml.Linq;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The quest tracker's two links (UIQuestGuideDialog::vfunc_28 @0x141aaa670, uiquesteventlistener.cpp:493-529): a click on a
/// quest's name opens the quest log on it, a click on the field mission panel opens the world map in its field mission mode.
/// </summary>
public class QuestGuideLinkTests
{
    sealed class Quests : IQuestState
    {
        public readonly List<QuestRecord> List = new();
        public readonly HashSet<int> Startable = new();
        public IReadOnlyList<QuestRecord> Records => List;
        public QuestRecord Get(int questId) => List.Find(r => r.Id == questId);
        public bool CanStart(int questId) => Startable.Contains(questId);
        public int PlayerLevel => 10;
        public long CharacterId => 0;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    static (QuestGuideController Guide, Quests State, List<int> Opened) Rig()
    {
        var t = new QuestTable("KR", _ => true) { Common = _ => "" };
        t.AddQuests(XDocument.Parse(@"<ms2><quest id=""1""><basic questType=""0"" /></quest><quest id=""2""><basic questType=""1"" /></quest>
            <quest id=""3""><basic questType=""1"" /></quest><quest id=""4""><basic questType=""1"" /></quest></ms2>"));
        t.BuildIndexes();
        var state = new Quests();
        state.List.Add(new QuestRecord(1, 1, 10, 0, 1, false, false));
        state.List.Add(new QuestRecord(2, 1, 10, 0, 0, false, false));
        state.Startable.Add(2);      // a held quest is judged by its tracking only
        state.Startable.Add(3);
        var guide = new QuestGuideController { Table = t, State = state };
        var opened = new List<int>();
        guide.OpenQuest += opened.Add;
        return (guide, state, opened);
    }

    [Test]
    public void AClickOnAQuestOpensTheLogOnATrackedOrStartableQuest()
    {
        var (guide, _, opened) = Rig();
        guide.OnCallback("onLinkQuestDialog", new object[] { 1.0 });
        Assert.That(opened, Is.EqualTo(new[] { 1 }), "held and tracked");
        guide.OnCallback("onLinkQuestDialog", new object[] { 3u });
        Assert.That(opened, Is.EqualTo(new[] { 1, 3 }), "not held, startable (the recommended quest)");
    }

    [Test]
    public void AClickOnAnUntrackedOrUnstartableQuestOpensNothing()
    {
        var (guide, _, opened) = Rig();
        guide.OnCallback("onLinkQuestDialog", new object[] { 2.0 });
        guide.OnCallback("onLinkQuestDialog", new object[] { 4.0 });
        guide.OnCallback("onLinkQuestDialog", Array.Empty<object>());
        Assert.That(opened, Is.Empty, "held but not tracked, not held and not startable, no argument");
        guide.State = null;
        guide.OnCallback("onLinkQuestDialog", new object[] { 1.0 });
        Assert.That(opened, Is.Empty, "no quest manager");
    }

    [Test]
    public void AClickOnTheFieldMissionPanelOpensTheMapOnlyOutsideADungeonStage()
    {
        var (guide, _, _) = Rig();
        int asked = 0;
        guide.OpenFieldMission += () => asked++;
        guide.OnCallback("onLinkFieldMission", Array.Empty<object>());
        Assert.That(asked, Is.EqualTo(1), "GetStage() == 0");
        var stage = new RoomStageDungeonCli(1, 0, false, null, null);
        guide.Stage = () => stage;
        guide.OnCallback("onLinkFieldMission", Array.Empty<object>());
        Assert.That(asked, Is.EqualTo(1), "in a stage");
    }
}
