using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    [Test, GameData]
    public void QuestGuideListsTheTrackedQuestsInTheMoviesOwnOrder()
    {
        // BuildAll hands the movie the quests in quest-id order and does not sort them: the movie's own buildAll sorts its
        // entities (onSortEntity) by getPriority of the quest data, then by acceptedDate, the start time, earliest first.
        // So the row order follows the start times, not the ids, whatever order the list came in.
        var model = Model();
        var t = new QuestTable("KR", _ => true) { Common = k => k == "s_quest_name_with_level" ? "{0} (Lv. {1})" : "" };
        t.AddQuests(XDocument.Parse(@"<ms2>
            <quest id=""1""><basic questType=""0"" standardLevel=""3"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>
            <quest id=""2""><basic questType=""0"" standardLevel=""4"" /><condition type=""npc"" code=""7"" value=""2"" /></quest>
            <quest id=""3""><basic questType=""0"" standardLevel=""5"" /><condition type=""npc"" code=""7"" value=""1"" /></quest></ms2>"));
        t.BuildIndexes();
        t.AddDescriptions(XDocument.Parse(@"<ms2>
            <quest questID=""1"" name=""First"" /><quest questID=""2"" name=""Second"" /><quest questID=""3"" name=""Third"" /></ms2>"));
        static QuestRecord Q(int id, long started) => new(id, 1, started, 0, 1, false, false, new long[] { 0 });
        var state = new ChangingQuests();
        state.Set(Q(1, 300));
        state.Set(Q(2, 100));
        state.Set(Q(3, 200));
        var c = new QuestGuideController { Table = t, State = state };
        var h = Load(c, model);
        var container = (AsContainer)h.Get(h.Entity, "m_dragContainer");
        string Name(AsDisplayObject e) => AllTexts(e).First(s => s.Contains("Lv.")).Split('=')[1].Split(" (")[0];
        var rows = container.Children.OrderBy(e => Rt.ToNumber(h.Get(e, "y"))).Select(e => Name((AsDisplayObject)e)).ToArray();
        Assert.That(rows, Is.EqualTo(new[] { "Second", "Third", "First" }), "earliest accepted first, not quest id order");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>One quest of every input the movie's getPriority reads, on the fields 10 (town), 11 (a room inside 10) and 20.</summary>
    static readonly (int Id, string Name, string Basic, string Fields, int Tracking, bool Complete, long Started)[] OrderQuests =
    {
        (1, "Epic", "questType=\"0\"", "20", 1, false, 100),
        (2, "EpicDone", "questType=\"0\"", "20", 1, true, 900),
        (3, "World", "questType=\"1\"", "20", 1, false, 50),
        (4, "Event", "questType=\"2\"", "20", 1, false, 40),
        (5, "Timed", "questType=\"1\" usePeriod=\"60\"", "20", 1, false, 45),
        (6, "Forced", "questType=\"1\" forceRegistGuide=\"1\"", "10", 0, false, 800),
        (7, "Selected", "questType=\"1\" useNavi=\"1\"", "20", 1, false, 950),
        (8, "Untracked", "questType=\"0\"", "10", 0, false, 1),
        (9, "FieldTown", "questType=\"8\"", "10", 1, false, 10),
        (10, "FieldOther", "questType=\"8\"", "20,10", 1, false, 20),
        (11, "FieldNowhere", "questType=\"8\"", null, 1, false, 30),
    };

    static (UiHost H, QuestGuideController C) OrderGuide(UiModel model, int field)
    {
        var t = new QuestTable("KR", _ => true) { Common = k => k == "s_quest_name_with_level" ? "{0} (Lv. {1})" : "" };
        t.AddQuests(XDocument.Parse("<ms2>" + string.Concat(OrderQuests.Select(q =>
            $"<quest id=\"{q.Id}\"><basic {q.Basic} standardLevel=\"3\" />" + (q.Fields == null ? "" : $"<progressMap progressMap=\"{q.Fields}\" />")
            + "<condition type=\"npc\" code=\"7\" value=\"1\" /></quest>")) + "</ms2>"));
        t.BuildIndexes();
        t.AddDescriptions(XDocument.Parse("<ms2>" + string.Concat(OrderQuests.Select(q => $"<quest questID=\"{q.Id}\" name=\"{q.Name}\" />")) + "</ms2>"));
        var state = new ChangingQuests();
        foreach (var q in OrderQuests) state.Set(new QuestRecord(q.Id, 1, q.Started, 0, q.Tracking, q.Complete, false, new long[] { 0 }));
        var c = new QuestGuideController
        {
            Table = t, State = state, FieldId = field, ParentField = f => f == 11 ? 10 : null, PageCount = 20,
            FeatureOn = _ => true, IsTraced = id => id == 7,
        };
        return (Load(c, model), c);
    }

    [Test, GameData]
    // the town: its field quest and its forced quest are forceRegistGuide (priority 0), by start time
    [TestCase(10, "Selected | FieldTown Forced EpicDone Epic Event Timed World")]
    // a room inside the town: the field quest is tracked through the parent field but not forced (priority 2); the forced quest is
    // listed like any world quest (priority 6)
    [TestCase(11, "Selected | FieldTown EpicDone Epic Event Timed World Forced")]
    // elsewhere: a field quest is listed only where its FIRST field is, whatever its tracking flag says
    [TestCase(20, "Selected | FieldOther EpicDone Epic Event Timed World Forced")]
    [TestCase(30, "Selected | EpicDone Epic Event Timed World Forced")]
    public void QuestGuideOrdersEveryKindOfQuestAsTheMovieDoes(int field, string expected)
    {
        // getPriority: forceRegistGuide 0, tracing 1 (kept above the pages), field quest 2, epic satisfied 3, epic in progress 4, every
        // other type 6; one priority by acceptedDate. A time limit is not read. Which quests are listed is CQuest::GetTrackingState
        // (questmanager_1.cpp:203) and CFieldQuest's (stringtable.cpp:372, questdata.cpp:294).
        var (h, _) = OrderGuide(Model(), field);
        string Name(object e) => AllTexts((AsDisplayObject)e).First(s => s.Contains("Lv.")).Split('=')[1].Split(" (")[0];
        string[] Rows(string container) => ((AsContainer)h.Get(h.Entity, container)).Children
            .Where(e => AllTexts(e).Any(s => s.Contains("Lv."))).OrderBy(e => Rt.ToNumber(h.Get(e, "y"))).Select(Name).ToArray();
        Assert.That(string.Join(" ", Rows("m_topContainer")) + " | " + string.Join(" ", Rows("m_dragContainer")), Is.EqualTo(expected));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void APartySearchChangeUpdatesTheRowsWithARoomForAParty()
    {
        // FUN_141aab840 (uiquesteventlistener.cpp:706-727): party modes 2, 3, 7, 8, 9 and 0x1e update each tracked quest with a multi user
        // room, so its party search button turns to the cancel one and back
        var (h, c) = OrderGuide(Model(), 10);
        var asked = new List<int>();
        c.HasMultiUserRoom = (d, _) => { asked.Add((int)d.Id); return d.Id is 1 or 3; };
        var updated = new List<int>();
        c.GotoButtons = (d, _) => { updated.Add((int)d.Id); return new List<string> { "partyFindCancel" }; };
        for (int mode = 0; mode < 0x30; mode++)
        {
            updated.Clear();
            c.OnParty(mode);
            Assert.That(updated, Is.EqualTo(mode is 2 or 3 or 7 or 8 or 9 or 0x1e ? new[] { 1, 3 } : Array.Empty<int>()), $"mode 0x{mode:x}");
        }
        Assert.That(asked, Has.None.EqualTo(8).And.None.EqualTo(10), "an untracked quest and another field's field quest are not asked");
        Assert.That(h.RT.Errors, Is.Empty);
    }
}
