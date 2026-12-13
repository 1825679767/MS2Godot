using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    /// <summary>Two field missions on field 100 (quest types from the quest table, goals and texts from the mission table) and a
    /// tracked main quest.</summary>
    static (QuestTable Table, FieldMissions Missions) FieldMissionData()
    {
        var t = new QuestTable("KR", _ => true) { Common = k => k == "s_quest_name_with_level" ? "{0} (Lv. {1})" : "" };
        t.AddQuests(XDocument.Parse(@"<ms2>
            <quest id=""1""><basic questType=""0"" standardLevel=""3"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>
            <quest id=""9001""><basic questType=""4"" /><condition type=""run"" value=""3"" /></quest>
            <quest id=""9002""><basic questType=""4"" /><condition type=""swim"" value=""1"" /><condition type=""fish"" value=""2"" /></quest></ms2>"));
        t.BuildIndexes();
        t.AddDescriptions(XDocument.Parse(@"<ms2><quest questID=""1"" name=""First"" /></ms2>"));
        var m = new FieldMissions("KR", _ => true);
        m.AddQuests(XDocument.Parse(@"<ms2><environment>
            <quest><basic questID=""9001"" questType=""4"" /><progressMap progressMap=""100"" /><condition type=""run"" value=""3"" /></quest>
            <quest><basic questID=""9002"" questType=""4"" /><progressMap progressMap=""100"" /><condition type=""swim"" value=""1"" /><condition type=""fish"" value=""2"" /></quest>
            </environment></ms2>"));
        m.BuildIndex();
        m.AddDescriptions(XDocument.Parse(@"<ms2><quest questID=""9001"" manual=""Run"" count=""1"" /><quest questID=""9002"" manual=""Swim|Fish"" count=""1|1"" /></ms2>"));
        m.CountFormat = "{0} ({1}/{2})";
        return (t, m);
    }

    [Test, GameData]
    public void QuestGuideMissionRedrawsOnFieldMissionPackets()
    {
        // OnQuest mode 2 / 3 / 4 of a field mission quest (type 4): the dispatcher's vfunc_1 / 3 / 2 (@0x141aa88e0, @0x141aa8b70,
        // @0x141aa8a30) send it to slot 9, UIQuestGuideDialog::vfunc_o178_9 (@0x141aab610, uiquesteventlistener.cpp:671):
        // updateMission with FUN_141aaddb0's object, and the movie's FieldMissionGuideEntity.setData redraws the same entity at
        // once: each condition's text with FUN_1416e6900's count, a line through a met one, its star "on" or "off"
        var model = Model();
        var (t, missions) = FieldMissionData();
        static QuestRecord Q(int id, int state, params long[] progress) => new(id, state, 10, 0, id == 1 ? 1 : 0, false, false, progress);
        var state = new ChangingQuests();
        state.Set(Q(1, 1, 0));
        state.Set(Q(9001, 1, 1));
        var c = new QuestGuideController { Table = t, State = state, Missions = missions, FieldId = 100 };
        var h = Load(c, model);
        var top = (AsContainer)h.Get(h.Entity, "m_topContainer");
        Assert.That(top.Children, Has.Count.EqualTo(1), "the field mission entity");
        var entity = (AsContainer)top.Children[0];
        var rows = (AsContainer)h.Get(entity, "m_container");
        List<string> Texts() => AllTexts(rows).Select(s => s[(s.IndexOf('=') + 1)..]).ToList();
        // the field has no subtitle: the rows are one label per condition, then one line per met condition's text line
        int Lines() => rows.Children.Count - 3;
        string Star(int n) => Rt.ToString(h.Get(entity.Children.First(k => k.InstanceName == "mission" + n), "currentLabel"));
        string[] Stars() => new[] { Star(3), Star(4), Star(5) };
        Assert.That(Texts(), Is.EqualTo(new[] { "Run (1/3)", "Swim (0/1)", "Fish (0/2)" }), "the count of the record at the load");
        Assert.That(Lines(), Is.EqualTo(0));
        Assert.That(Stars(), Is.EqualTo(new[] { "off", "off", "off" }));

        // mode 3, one more count: redrawn on the packet, before any frame
        state.Set(Q(9001, 1, 2));
        c.OnQuestProgress(9001);
        Assert.That(Texts(), Is.EqualTo(new[] { "Run (2/3)", "Swim (0/1)", "Fish (0/2)" }));
        Assert.That(top.Children[0], Is.SameAs(entity), "updateMission redraws the entity, it does not add another");

        // mode 3 reaching the goal, then mode 4 (the server completes a field mission when its goals are met)
        state.Set(Q(9001, 1, 3) with { Complete = true });
        c.OnQuestProgress(9001);
        Assert.That(Texts(), Is.EqualTo(new[] { "Run (3/3)", "Swim (0/1)", "Fish (0/2)" }));
        Assert.That(Lines(), Is.EqualTo(1), "a line through the met goal");
        Assert.That(Stars(), Is.EqualTo(new[] { "on", "off", "off" }));
        state.Set(Q(9001, 2));
        c.OnQuestRewarded(9001);
        Assert.That(Texts(), Is.EqualTo(new[] { "Run (3/3)", "Swim (0/1)", "Fish (0/2)" }), "rewarded: the goal, in the same place");
        Assert.That(Stars(), Is.EqualTo(new[] { "on", "off", "off" }));

        // mode 2 of the other mission, then its counts
        state.Set(Q(9002, 1, 0, 0));
        c.OnQuestStarted(9002);
        state.Set(Q(9002, 1, 1, 1));
        c.OnQuestProgress(9002);
        Assert.That(Texts(), Is.EqualTo(new[] { "Run (3/3)", "Swim (1/1)", "Fish (1/2)" }));
        Assert.That(Stars(), Is.EqualTo(new[] { "on", "on", "off" }));
        Assert.That(Lines(), Is.EqualTo(2));

        // frames alone redraw nothing, and the field missions never enter the tracked quest list
        for (int i = 0; i < 5; i++) c.Tick();
        Assert.That(top.Children[0], Is.SameAs(entity));
        Assert.That(Texts(), Is.EqualTo(new[] { "Run (3/3)", "Swim (1/1)", "Fish (1/2)" }));
        var listed = (AsContainer)h.Get(h.Entity, "m_dragContainer");
        Assert.That(listed.Children, Has.Count.EqualTo(1), "the main quest only");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void QuestGuideMissionUpdateBeforeTheMovieIsSkipped()
    {
        // vfunc_o178_9 builds nothing without m_30 (FUN_141aaddb0 returns false): a field mission packet before the load is
        // drawn by the load's AddMission
        var model = Model();
        var (t, missions) = FieldMissionData();
        var state = new ChangingQuests();
        state.Set(new(9001, 1, 10, 0, 0, false, false, new long[] { 2 }));
        var c = new QuestGuideController { Table = t, State = state, Missions = missions, FieldId = 100 };
        c.OnQuestProgress(9001);
        var h = Load(c, model);
        var top = (AsContainer)h.Get(h.Entity, "m_topContainer");
        Assert.That(top.Children, Has.Count.EqualTo(1));
        Assert.That(AllTexts(top), Has.Some.EndsWith("=Run (2/3)"));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void QuestGuideFieldEntryWithoutMissionsMovesTheListUp()
    {
        // The client loads the tracker movie again at each field entry (FUN_141ad9e50 opens 0x4e43 again,
        // uiservice.cpp:732), so the list sits where a fresh movie puts it. Ours keeps the movie: entering a field without
        // missions after one with them must move the page bar and the list back up, as the fresh movie has them.
        var (t, missions) = FieldMissionData();
        var state = new ChangingQuests();
        state.Set(new(1, 1, 10, 0, 1, false, false, new long[] { 0 }));
        state.Set(new(9001, 1, 10, 0, 0, false, false, new long[] { 1 }));
        var fresh = new QuestGuideController { Table = t, State = state, Missions = missions, FieldId = 200 };
        var hf = Load(fresh, Model());
        double Y(UiHost h, string bar) => Rt.ToNumber(h.Get(h.Get(h.Entity, bar), "y"));
        var bars = new[] { "m_pageBar", "m_dragBar", "m_dragContainer" };
        var want = bars.Select(b => Y(hf, b)).ToArray();

        var c = new QuestGuideController { Table = t, State = state, Missions = missions, FieldId = 100 };
        var h = Load(c, Model());
        var top = (AsContainer)h.Get(h.Entity, "m_topContainer");
        Assert.That(top.Children, Has.Count.EqualTo(1), "the field mission panel");
        Assert.That(Y(h, "m_pageBar"), Is.GreaterThan(want[0] + 20), "the list sits below the mission panel");

        c.FieldId = 200;
        c.FieldEntered();
        c.Tick();
        Assert.That(top.Children, Is.Empty, "no mission panel in the new field");
        Assert.That(bars.Select(b => Y(h, b)).ToArray(), Is.EqualTo(want), "the bars where a fresh movie has them");
        var listed = (AsContainer)h.Get(h.Entity, "m_dragContainer");
        Assert.That(listed.Children, Has.Count.EqualTo(1), "the tracked quest is listed again");
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(hf.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// The quest guide row of a tracked multi user gotoDungeon quest (50001559, Golden Tower room 21005001) draws the Find
    /// Party button from the quest's goto buttons (SetQuestGotoButtons, uiquestguidedialog :897), which hold "partyFind" only
    /// when DirectQuestFindParty (feature 0xdc) passes the server type's level (featuremanager.cpp:777-781). On the KMS2
    /// client data (level 99) the Live default hides it and -env:Dev (unit_1414b1230.cpp:318-319) shows it. Restores Live.
    /// </summary>
    [DataCase("MS2_DATA", "KR")]
    [GameData]
    [NonParallelizable]
    public void QuestGuideRowShowsFindPartyByTheServerType(string env, string locale)
    {
        var p = TestData.Packs(DataSets.Dir());
        var strings = new GameStrings(p, "en");
        var quests = QuestTable.Load(p, strings.Languages, locale, _ => true);
        var meta = FieldMeta.Load(p);
        var rooms = new DungeonRoomTable(p, FeatureElements.Constants(p));
        var name = FeatureTable.Names[0xdc - 1];
        var state = new ChangingQuests();
        state.Set(new(50001559, 1, 10, 0, 1, false, false, new long[] { 0 }));
        int level = LobbyFeatures.LevelOf(p, name);
        // the row's buttons (setGotoButton: one qd_button_movefield per goto button in m_container, labelled by its kind)
        List<string> Buttons()
        {
            var c = new QuestGuideController { Table = quests, State = state, FieldId = 2000062 };
            c.GotoButtons = (d, r) => QuestCommon.Buttons(d, r, new QuestButtonInputs
            {
                FieldExists = _ => true, LocalPlayerAlive = true, HasFieldData = true, FieldId = 2000062,
                DirectQuestFindParty = LobbyFeatures.IsEnabled(p, name),
            }, meta, state, rooms);
            var h = Load(c, Model());
            Assert.That(h.RT.Errors, Is.Empty);
            var list = (AsContainer)h.Get(h.Entity, "m_dragContainer");
            Assert.That(list.Children, Has.Count.EqualTo(1), "the tracked quest's row");
            var shown = new List<string>();
            foreach (var o in Descendants(list.Children[0]))
                if (o.InstanceName == "m_container" && o is AsContainer k)
                    foreach (var b in k.Children)
                        if (h.Get(b, "label") is string label && Rt.ToBoolean(h.Get(b, "visible"))) shown.Add(label);
            return shown;
        }
        static IEnumerable<AsDisplayObject> Descendants(AsDisplayObject o)
        {
            yield return o;
            if (o is AsContainer k) foreach (var ch in k.Children) foreach (var d in Descendants(ch)) yield return d;
        }
        const string partyFind = "$s_quest_guide_party_find";
        try
        {
            var atLive = Buttons();
            LobbyFeatures.SetStartServerType(LobbyFeatures.EnvArg(new[] { "-env:Dev" }));
            var atDev = Buttons();
            TestContext.Out.WriteLine($"{env} DirectQuestFindParty level {level}: guide row buttons at Live [{string.Join(", ", atLive)}], at -env:Dev [{string.Join(", ", atDev)}]");
            Assert.That(atLive, Does.Contain("$s_quest_guide_move_dungeon"));
            Assert.That(atLive.Contains(partyFind), Is.EqualTo(level <= 78), "Live's level (78) against the data's");
            Assert.That(atDev, Does.Contain(partyFind), "Dev's level (99) holds every feature level");
        }
        finally { LobbyFeatures.SetStartServerType("Live"); }
    }
}
