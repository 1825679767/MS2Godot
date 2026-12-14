using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    /// <summary>A quest state with what the recommended quest reads: the level, the quests that can be accepted, and the
    /// records the test changes.</summary>
    sealed class RecommendQuests : IQuestState
    {
        public readonly List<QuestRecord> List = new();
        public readonly HashSet<int> Startable = new();
        public int Level = 5;
        public IReadOnlyList<QuestRecord> Records => List.OrderBy(r => r.Id).ToList();
        public QuestRecord Get(int questId) => List.Find(r => r.Id == questId);
        public void Set(QuestRecord r) { List.RemoveAll(x => x.Id == r.Id); List.Add(r); }
        public bool CanStart(int questId) => Startable.Contains(questId);
        public int PlayerLevel => Level;
        public long CharacterId => 0;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    static string RecommendCommon(string k) => k switch
    {
        "s_quest_name_with_level" => "{0} (Lv. {1})",
        "s_quest_main_quest" => "Epic",
        "s_quest_desc_beginable" => "Find {1} in {0}",
        "s_quest_desc_beginable_current_field" => "Find {0} here",
        "s_quest_desc_beginable_invalid_field" => "Find {0} nowhere",
        "s_quest_condition_lack_level" => "Level {0} needed",
        _ => "",
    };

    /// <summary>Epic quests 10 -> 11 -> 12 (11 also needs level 11, 12 is a warrior's quest), a side quest 20 and a locking epic.</summary>
    static QuestTable RecommendTable()
    {
        var t = new QuestTable("KR", _ => true) { Common = RecommendCommon };
        t.AddQuests(XDocument.Parse(@"<ms2>
            <quest id=""10""><basic questType=""0"" standardLevel=""3"" chapterID=""1"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>
            <quest id=""11""><basic questType=""0"" standardLevel=""11"" chapterID=""1"" /><require level=""11"" quest=""10"" /><start npc=""2001"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>
            <quest id=""12""><basic questType=""0"" standardLevel=""12"" chapterID=""1"" /><require quest=""11"" job=""10"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>
            <quest id=""13""><basic questType=""0"" standardLevel=""12"" chapterID=""1"" locking=""1"" /><require quest=""11"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>
            <quest id=""20""><basic questType=""1"" standardLevel=""4"" /><require quest=""10"" /><condition type=""npc"" code=""7"" value=""1"" /></quest></ms2>"));
        t.BuildIndexes();
        t.AddDescriptions(XDocument.Parse(@"<ms2><quest questID=""10"" name=""Ten"" /><quest questID=""11"" name=""Eleven"" /><quest questID=""12"" name=""Twelve"" />
            <quest questID=""13"" name=""Thirteen"" /><quest questID=""20"" name=""Twenty"" /></ms2>"));
        return t;
    }

    static QuestRecord Rewarded(int id, long completed) => new(id, 2, 1, completed, 0, true, false);
    static QuestRecord Running(int id, int tracking = 1) => new(id, 1, 5, 0, tracking, false, false, new long[] { 0 });

    /// <summary>The tracker over the epic quests of <see cref="RecommendTable"/>: 10 rewarded at time 100, 11 can be accepted.</summary>
    static (QuestGuideController C, RecommendQuests State, int[] Counts) RecommendGuide(Action<RecommendQuests> setup = null, Func<int?> job = null)
    {
        var state = new RecommendQuests();
        state.Set(Rewarded(10, 100));
        state.Startable.Add(11);
        setup?.Invoke(state);
        var counts = new int[2];
        var c = new QuestGuideController
        {
            Table = RecommendTable(), State = state, FieldId = 50,
            ServerTime = () => { counts[0]++; return 1000; },
            JobGroup = job ?? (() => null),
            NpcFields = npc => { counts[1]++; return npc == 2001 ? new[] { 60 } : Array.Empty<int>(); },
            NearestMap = (_, fields) => fields.FirstOrDefault(),
        };
        return (c, state, counts);
    }

    /// <summary>The label of the icon clip of the listed entity (the movie's m_effect.icon1: "able", "init", "progress", ...).</summary>
    static List<string> Icons(UiHost h, AsContainer container)
    {
        var icons = new List<string>();
        void Walk(AsContainer node)
        {
            foreach (var k in node.Children.OfType<AsContainer>())
            {
                if (k.InstanceName == "icon1") icons.Add(Rt.ToString(h.Get(k, "currentLabel")));
                else Walk(k);
            }
        }
        Walk(container);
        return icons;
    }

    static int ListedEntities(UiHost h, AsContainer container) =>
        container.Children.Count(e => Rt.ToString(h.Get(e, "currentLabel")) != "hide");

    [Test]
    public void QuestGuideEntitiesCarryTheQuestsAllianceSymbol()
    {
        // EntityTail (questmasktable.cpp:562) and FUN_141aae8d0: "alliance" is GetAllianceSymbol of the quest's alliance, only for a quest with one
        var (c, state, _) = RecommendGuide();
        c.AllianceSymbol = a => "sym" + a;
        c.Table.Quest(11).Alliance = 3;
        c.Table.Quest(20).Alliance = 2;
        Assert.That(c.RecommendedEntity(11)["alliance"], Is.EqualTo("sym3"));
        Assert.That(c.RecommendedEntity(12), Does.Not.ContainKey("alliance"));
        state.Set(Running(20));
        Assert.That(c.QuestEntity(Running(20))["alliance"], Is.EqualTo("sym2"));
        state.Set(Running(10));
        Assert.That(c.QuestEntity(Running(10)), Does.Not.ContainKey("alliance"));
    }

    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void EveryAllianceQuestEntityCarriesTheFameTableSymbol(string env, string region)
    {
        // Whole list: every quest with an alliance on this data, its running entity and its recommended entity
        using var packs = new Ms2.Formats.Pack.PackSet(DataSets.Dir());
        var table = QuestTable.Load(packs, new[] { "en" }, region, _ => true);
        var fame = GameTables.Shared(packs, "en").Fame;
        var state = new RecommendQuests { Level = 99 };
        var c = new QuestGuideController { Table = table, State = state, FieldId = 2000001, ServerTime = () => 1000, AllianceSymbol = fame.GetSymbol };
        int withAlliance = 0, symbols = 0;
        foreach (var d in table.Quests.Where(q => q.Alliance != 0).OrderBy(q => q.Id))
        {
            withAlliance++;
            int id = (int)d.Id;
            state.List.Clear();
            state.Set(Running(id));
            var e = c.QuestEntity(Running(id));
            Assert.That(e, Does.ContainKey("alliance"), id.ToString());
            Assert.That(e["alliance"], Is.EqualTo(fame.GetSymbol(d.Alliance)), id.ToString());
            Assert.That(c.RecommendedEntity(id)["alliance"], Is.EqualTo(fame.GetSymbol(d.Alliance)), id.ToString());
            if (!string.IsNullOrEmpty(fame.GetSymbol(d.Alliance))) symbols++;
        }
        TestContext.WriteLine($"{region}: {withAlliance} quests with an alliance, {symbols} with a symbol");
        Assert.That(withAlliance, Is.GreaterThan(0));
    }

    [Test]
    [GameData]
    public void QuestGuideListsTheNextEpicQuestBeforeItIsAccepted()
    {
        // BuildAll (uiquesteventlistener.cpp:730) adds FUN_141aae8d0's entity of FUN_141aae6d0's pick: the epic quest after the
        // last rewarded one, with the "able" icon, the chapter header and the line naming the start npc and its map
        var (c, _, _) = RecommendGuide();
        var h = Load(c, Model());
        Assert.That(h.RT.Errors, Is.Empty);
        var container = (AsContainer)h.Get(h.Entity, "m_dragContainer");
        var texts = AllTexts(container);
        Assert.That(ListedEntities(h, container), Is.EqualTo(1), "the next epic quest is listed");
        Assert.That(texts, Has.Some.Contains("Eleven (Lv. 11)"));
        Assert.That(texts, Has.Some.Contains("[Epic] "));
        Assert.That(texts, Has.Some.Contains("Find 2001 in 60"));
        Assert.That(texts, Has.Some.Contains("Level 11 needed"), "below the quest's level: the lack level line");
        Assert.That(Icons(h, container), Is.EqualTo(new[] { "able" }));
    }

    [Test]
    public void QuestGuideRecommendedQuestPickRules()
    {
        // FUN_141aae6d0 (uiquesteventlistener.cpp:1192)
        int Pick(Action<RecommendQuests> setup, Func<int?> job = null, Func<int, bool> feature = null)
        {
            var (c, _, _) = RecommendGuide(setup, job);
            if (feature != null) c.FeatureOn = feature;
            return c.RecommendedQuest();
        }
        Assert.That(Pick(_ => { }), Is.EqualTo(11));
        Assert.That(Pick(_ => { }, feature: id => id != 0xd0), Is.EqualTo(0), "feature 0xd0 (the recommendation) off");
        Assert.That(Pick(s => s.List.Clear()), Is.EqualTo(0), "no rewarded quest");
        Assert.That(Pick(s => s.Set(Running(11))), Is.EqualTo(0), "an epic quest in progress");
        Assert.That(Pick(s => s.Set(Running(20))), Is.EqualTo(11), "a side quest in progress does not stop it (type 0 only)");
        Assert.That(Pick(s => s.Startable.Clear()), Is.EqualTo(0), "the next quest cannot be accepted yet");
        // the last rewarded one by its completion time, not after the server time + 20 s
        Assert.That(Pick(s => { s.Set(Rewarded(11, 200)); s.Startable.Add(12); }, () => 10), Is.EqualTo(12), "the latest rewarded quest leads on");
        Assert.That(Pick(s => { s.Set(Rewarded(11, 1021)); s.Startable.Add(12); }, () => 10), Is.EqualTo(11), "a completion time past the limit is skipped");
        Assert.That(Pick(s => { s.Set(Rewarded(11, 1020)); s.Startable.Add(12); }, () => 10), Is.EqualTo(12), "the limit itself counts");
        // following quests: a locking one never, one for another job never
        Assert.That(Pick(s => { s.Set(Rewarded(11, 200)); s.Startable.Add(12); s.Startable.Add(13); }, () => 20), Is.EqualTo(0), "job 20 is not in quest 12's jobs, 13 is locking");
        Assert.That(Pick(s => { s.Set(Rewarded(11, 200)); s.Startable.Add(12); }, () => null), Is.EqualTo(0), "the job is not known");
    }

    [Test]
    [GameData]
    public void QuestGuideRecommendedQuestFollowsTheQuestEvents()
    {
        // vfunc_15 (@0x141aaa450): removals, then RefreshRecommendedQuest when an epic quest started, was rewarded or removed
        // (uiquesteventlistener.cpp:613-669), then the additions
        var (c, state, counts) = RecommendGuide(null, () => 10);
        var h = Load(c, Model());
        var container = (AsContainer)h.Get(h.Entity, "m_dragContainer");
        Assert.That(ListedEntities(h, container), Is.EqualTo(1));
        Assert.That(AllTexts(container), Has.Some.Contains("Eleven (Lv. 11)"));

        // frames without an event do not pick again
        int serverTime = counts[0], npcs = counts[1];
        for (int i = 0; i < 50; i++) c.Tick();
        Assert.That(counts, Is.EqualTo(new[] { serverTime, npcs }), "no pick, no entity built on a frame without an event");

        // accepted: the quest is listed as the tracked quest in progress, the recommendation is gone (one entity, "progress")
        state.Set(Running(11));
        c.OnQuestStarted(11);
        c.Tick();
        Assert.That(ListedEntities(h, container), Is.EqualTo(1));
        Assert.That(Icons(h, container), Is.EqualTo(new[] { "progress" }));
        Assert.That(AllTexts(container), Has.None.Contains("Find 2001"));

        // rewarded: it leaves and the next quest (12, job 10) is recommended
        state.Set(Rewarded(11, 200));
        state.Startable.Add(12);
        c.OnQuestRewarded(11);
        c.Tick();
        Assert.That(ListedEntities(h, container), Is.EqualTo(1));
        Assert.That(AllTexts(container), Has.Some.Contains("Twelve (Lv. 12)"));
        Assert.That(AllTexts(container), Has.None.Contains("Eleven"));

        // a side quest rewarded does not ask again
        serverTime = counts[0];
        state.Set(Rewarded(20, 300));
        c.OnQuestRewarded(20);
        c.Tick();
        Assert.That(counts[0], Is.EqualTo(serverTime), "a side quest does not mark the recommendation dirty");

        // the recommended quest is not startable any more (removed: an epic quest gone): the entity leaves
        state.Startable.Remove(12);
        state.Set(Running(12));
        state.List.RemoveAll(r => r.Id == 12);
        c.OnQuestRemoved(12);
        c.Tick();
        Assert.That(ListedEntities(h, container), Is.EqualTo(0), "no pick: the listed recommendation is removed");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void QuestGuideRecommendedQuestFollowsTheLevel()
    {
        // OnChangeMyLevel (@0x141aab760, uiquesteventlistener.cpp:692): the recommended quest's entity again, updateEntity
        var (c, state, counts) = RecommendGuide();
        var h = Load(c, Model());
        var container = (AsContainer)h.Get(h.Entity, "m_dragContainer");
        Assert.That(AllTexts(container), Has.Some.Contains("Level 11 needed"));
        int before = counts[1];
        state.Level = 11;
        c.OnChangeMyLevel();
        Assert.That(counts[1], Is.GreaterThan(before), "the entity is built again");
        Assert.That(AllTexts(container), Has.None.Contains("Level 11 needed"), "the level line goes at the required level");
        Assert.That(ListedEntities(h, container), Is.EqualTo(1));
        state.Startable.Clear();
        c.OnChangeMyLevel();
        Assert.That(Icons(h, container), Is.EqualTo(new[] { "init" }), "not acceptable (any more): the init icon");
        Assert.That(h.RT.Errors, Is.Empty);

        // with none recommended it does nothing
        var (none, _, noneCounts) = RecommendGuide(s => s.List.Clear());
        Load(none, Model());
        int n = noneCounts[1];
        none.OnChangeMyLevel();
        Assert.That(noneCounts[1], Is.EqualTo(n));
    }

    [Test]
    public void QuestGuideRecommendedQuestStartText()
    {
        // FUN_141aaedd0 (@0x141aaedd0): the npc's one field, the nearest of several, none, the player's own field
        var (c, _, _) = RecommendGuide();
        var d = c.Table.Quest(11);
        string Text(IReadOnlyList<int> fields, int field, Func<int, IEnumerable<int>, int> near = null)
        {
            c.NpcFields = _ => fields;
            c.FieldId = field;
            if (near != null) c.NearestMap = near;
            return c.BeginableText(d);
        }
        Assert.That(Text(new[] { 60 }, 50), Is.EqualTo("Find 2001 in 60"));
        Assert.That(Text(new[] { 60, 70 }, 50, (current, fields) => { Assert.That(current, Is.EqualTo(50)); return fields.Last(); }), Is.EqualTo("Find 2001 in 70"));
        Assert.That(Text(Array.Empty<int>(), 50), Is.EqualTo("Find 2001 nowhere"));
        Assert.That(Text(new[] { 60 }, 60), Is.EqualTo("Find 2001 here"));
    }

    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void QuestGuideCensusOverTheQuestData(string env, string region)
    {
        // Whole list: every quest the tracker can list on this data. In progress (BuildAll's GetQuestsFiltered(1, all types)):
        // each quest outside the types the main quest map hides, with its chapter header kind and, once complete, its icon by
        // type. Recommended (FUN_141aae6d0): after each rewarded epic quest, the quest picked with its text and icon.
        using var packs = new Ms2.Formats.Pack.PackSet(DataSets.Dir());
        var table = QuestTable.Load(packs, new[] { "en" }, region, _ => true);
        var meta = FieldMeta.Load(packs);
        var state = new RecommendQuests { Level = 99 };
        var c = new QuestGuideController
        {
            Table = table, State = state, FieldId = 2000001, ServerTime = () => 1000,
            NpcFields = npc => QuestCommon.NpcFields(meta, state, npc),
            NearestMap = (_, fields) => fields.FirstOrDefault(),
        };
        var byType = new SortedDictionary<int, (int Listed, int Hidden, int NoKind, HashSet<string> Icons)>();
        foreach (var d in table.Quests.OrderBy(q => q.Id))
        {
            int id = (int)d.Id;
            var running = Running(id);
            var done = running with { Complete = true };
            var shown = QuestCommon.InMainQuestMap(d);
            var (listed, hidden, noKind, icons) = byType.GetValueOrDefault(d.Type, (0, 0, 0, new HashSet<string>()));
            if (!shown) { byType[d.Type] = (listed, hidden + 1, noKind, icons); continue; }
            state.List.Clear();
            state.Set(running);
            var progress = c.QuestEntity(running);
            state.Set(done);
            var complete = c.QuestEntity(done);
            Assert.That(progress["icon"], Is.EqualTo("progress"), id.ToString());
            icons.Add((string)complete["icon"]);
            if (((string)progress["chapterName"]).StartsWith("[] ", StringComparison.Ordinal) || ((string)progress["chapterName"]).StartsWith("[ ] ", StringComparison.Ordinal)) noKind++;
            byType[d.Type] = (listed + 1, hidden, noKind, icons);
        }
        foreach (var (type, v) in byType)
            TestContext.WriteLine($"{region} quest type {type}: {v.Listed} listed in progress, {v.Hidden} hidden (main quest map), {v.NoKind} without a chapter kind, complete icons [{string.Join(",", v.Icons.Order())}]");

        int epics = 0, picked = 0, tails = 0, jobBound = 0, invalidField = 0, currentField = 0;
        foreach (var d in table.Quests.Where(q => q.Type == 0).OrderBy(q => q.Id))
        {
            epics++;
            int id = (int)d.Id;
            state.List.Clear();
            state.Startable.Clear();
            state.Set(Rewarded(id, 100));
            foreach (uint f in d.Following) state.Startable.Add((int)f);
            c.JobGroup = () => null;
            int none = c.RecommendedQuest();
            Assert.That(none == 0 || d.Following.Contains((uint)none), id.ToString());
            if (d.Following.Count == 0) { tails++; Assert.That(none, Is.EqualTo(0)); continue; }
            // with every job tried, the pick is a following epic quest that is not locking
            int pick = none;
            if (pick == 0)
                foreach (int job in d.Following.SelectMany(f => table.Quest((int)f)?.Require.Job ?? Array.Empty<int>()).Distinct())
                {
                    int j = job;
                    c.JobGroup = () => j;
                    if ((pick = c.RecommendedQuest()) != 0) { jobBound++; break; }
                }
            if (pick == 0) continue;
            picked++;
            var pd = table.Quest(pick);
            Assert.That(pd.Type, Is.EqualTo(0), $"after {id}");
            Assert.That(pd.Locking, Is.False, $"after {id}");
            Assert.That(d.Following, Does.Contain((uint)pick), $"after {id}");
            var e = c.RecommendedEntity(pick);
            Assert.That(e["icon"], Is.EqualTo("able"));
            Assert.That((string)e["title"], Is.Not.Empty, pick.ToString());
            Assert.That((string)e["chapterName"], Is.Not.Empty, pick.ToString());
            var conditions = (List<object>)e["conditions"];
            Assert.That(conditions, Has.Count.EqualTo(1), "level 99: no lack level line");
            string text = (string)((Dictionary<string, object>)conditions[0])["text"];
            Assert.That(text, Is.Not.Empty, pick.ToString());
            if (meta.NpcFields.TryGetValue(pd.StartNpc, out var fields) && fields.Count > 0) { if (fields.Contains(2000001)) currentField++; }
            else invalidField++;
        }
        TestContext.WriteLine($"{region} recommended: {epics} epic quests, {tails} without a following quest, {picked} lead to a recommended quest ({jobBound} for one job only), start npc without a field {invalidField}, in the player's field {currentField}");
        Assert.That(picked, Is.GreaterThan(0));
    }
}
