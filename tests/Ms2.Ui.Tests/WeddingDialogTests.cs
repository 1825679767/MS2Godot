using Ms2.Avm2;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIWeddingDialog (uiweddingdialog.cpp, UI id 0x4f8c, movie uiweddingdialog) and its pages (uiweddingpage.cpp) as
/// <see cref="WeddingDialogController"/>: the open check, the divorce boxes, the page flow the movie drives (onChangeTab /
/// onAddPage / onRemovePage), the mission page over every wedding quest (type 10) of the data, the skill page over
/// weddingskill.xml and the sends; WeddingManager mode 0x23; WeddingTable's grades.
/// </summary>
[DataFixture]
public class WeddingDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static QuestTable quests { get => questsBySet.Value; set => questsBySet.Value = value; }
    static readonly PerDataSet<QuestTable> questsBySet = new();

    static PackSet Packs() => packs ??= TestData.Packs(DataSets.Dir());
    static QuestTable Quests() => quests ??= QuestTable.Load(Packs(), new[] { "en" }, LobbyFeatures.LocaleOf(Packs()), f => LobbyFeatures.IsEnabled(Packs(), f));

    internal sealed class FakeState : IQuestState
    {
        readonly SortedDictionary<int, Ms2.Quest.QuestRecord> map = new();
        public FakeState(IEnumerable<Ms2.Quest.QuestRecord> records) { foreach (var r in records) map[r.Id] = r; }
        public IReadOnlyList<Ms2.Quest.QuestRecord> Records => map.Values.Reverse().ToList();     // not in id order, as the client's hash map
        public Ms2.Quest.QuestRecord Get(int questId) => map.TryGetValue(questId, out var r) ? r : null;
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 60;
        public long CharacterId => Groom;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    const long Groom = 10, Bride = 20;
    const long Now = 1_780_000_000;

    static Ms2.Quest.QuestRecord Rec(int id, int state, bool complete = false) => new(id, state, 0, 0, 0, complete, false, new long[] { 0 });

    static WeddingProxyState Proxy(byte state, long exp = 0) => new(1, state, Now - 86400, Now - 3 * 86400,
        new WeddingPartner(Groom, 1, "Me", true), new WeddingPartner(Bride, 2, "You", true), exp, "groom words", "bride words", "", "",
        Array.Empty<WeddingLogEntry>());

    [Test]
    public void OnlyTheMarriedStatesOpenTheWindow()
    {
        foreach (byte s in new byte[] { 0, 1, 2, 3, 4, 5 })
            Assert.That(WeddingDialogController.IsMarried(Proxy(s)), Is.EqualTo(s is 2 or 3 or 4), $"state {s}");
        Assert.That(WeddingDialogController.IsMarried(null), Is.False, "no proxy packet yet");
    }

    [Test]
    public void TheMissionListTakesTheType10RecordsInIdOrder()
    {
        var t = new QuestTable("NA", _ => true);
        t.AddQuests(System.Xml.Linq.XDocument.Parse("<ms2>" +
            @"<quest id=""30""><basic questType=""10""/></quest><quest id=""20""><basic questType=""10""/></quest>" +
            @"<quest id=""40""><basic questType=""3""/></quest></ms2>"));
        var s = new FakeState(new[] { Rec(30, 1), Rec(20, 2), Rec(40, 1), Rec(99, 1) });
        Assert.That(WeddingDialogController.WeddingQuests(t, s).Select(x => x.Record.Id), Is.EqualTo(new[] { 20, 30 }), "type 3 and unknown quests left out");
        Assert.That(WeddingDialogController.WeddingQuests(t, null), Is.Empty);
    }

    [Test]
    public void Mode0x23AsksForTheOwnProfileAndKeepsTheProxy()
    {
        var m = new WeddingManagerState();
        Assert.That(m.OnPacket(new WeddingPacket(0) { Proxy = Proxy(2) }), Is.True);
        int asked = 0;
        m.OwnProfileChanged += () => asked++;
        Assert.That(m.OnPacket(new WeddingPacket(0x23)), Is.True);
        Assert.That(asked, Is.EqualTo(1));
        Assert.That(m.Proxy?.State, Is.EqualTo(2), "OnMode23 does not touch the proxy");
    }

    [Test]
    public void TheGradeIsOneBelowTheFirstGradeAboveTheExp()
    {
        var w = WeddingTable.Of(new[] { (1, 0L), (2, 1300L), (3, 2600L) });
        Assert.That(w.Grade(0), Is.EqualTo(1));
        Assert.That(w.Grade(1299), Is.EqualTo(1));
        Assert.That(w.Grade(1300), Is.EqualTo(2));
        Assert.That(w.Grade(99999), Is.EqualTo(3), "past every grade the max grade");
        Assert.That(w.ExpValue(2), Is.EqualTo(1300));
        Assert.That(w.ExpValue(4), Is.EqualTo(0));
    }

    /// <summary>The data's tables: every grade starts at its own value, the skills' levels never pass their max count.</summary>
    [Test]
    [GameData]
    public void TheDataTablesReadEveryGradeAndSkill()
    {
        var w = WeddingTable.Load(Packs());
        TestContext.WriteLine($"{DataSets.Name}: {w.GradeCount} grades (max {w.MaxGrade}), {w.Skills.Count()} skills: " +
            string.Join(", ", w.Skills.Select(s => $"{s.Id} type {s.Type} grade {s.RequireGrade} item {s.ItemId}")));
        Assert.That(w.GradeCount, Is.GreaterThan(0));
        for (int g = 1; g <= w.MaxGrade; g++)
            if (w.ExpValue(g) > 0 || g == 1) Assert.That(w.Grade(w.ExpValue(g)), Is.GreaterThanOrEqualTo(g), $"grade {g}");
        foreach (var s in w.Skills)
            Assert.That(s.Level(w.MaxGrade), Is.LessThanOrEqualTo(s.MaxCount + 1), $"skill {s.Id}");
    }

    /// <summary>Every available row of the data's weddingSkill.xml (LoadSkill @0x1409088e0: WeddingSkillData::Read @0x1409079c0, its
    /// item part ItemEntity itemID/grade/count, commonstruct_wa.cpp:61-63) and weddingExp.xml (LoadExp), read again by the client's
    /// attribute names, is what the table holds; each grade starts at its own value (GetGrade @0x140908f90).</summary>
    [Test]
    [GameData]
    public void EveryWeddingSkillAndGradeRowReadsByTheClientsAttributes()
    {
        var p = Packs();
        var w = WeddingTable.Load(p);
        IEnumerable<System.Xml.Linq.XElement> Rows(string path) => !p.Exists("Xml", path) ? Enumerable.Empty<System.Xml.Linq.XElement>()
            : Ms2.Formats.Text.PackXml.Parse(p.Read("Xml", path)).Root?.Elements("v").Where(v => Ms2.Ui.FeatureElements.IsAvailable(p, v))
              ?? Enumerable.Empty<System.Xml.Linq.XElement>();
        static int I(System.Xml.Linq.XElement v, string a) => int.TryParse((string)v.Attribute(a), out int x) ? x : 0;
        static float F(System.Xml.Linq.XElement v, string a) => float.TryParse((string)v.Attribute(a), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x) ? x : 0f;
        // m_skills[id] = row: a later row of the same id replaces the kept one
        var skills = Rows("table/weddingskill.xml").GroupBy(v => I(v, "id")).Select(g => g.Last()).ToList();
        Assert.That(w.Skills.Count(), Is.EqualTo(skills.Count), "one skill per id");
        foreach (var v in skills)
        {
            var s = w.FindSkill(I(v, "id"));
            Assert.That(s, Is.Not.Null, $"skill {I(v, "id")}");
            int type = string.Equals((string)v.Attribute("type"), "item", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            Assert.That((s.Type, s.RequireGrade, s.EffectId, s.MaxCount, s.ItemId, s.ItemRank, s.ItemCount),
                Is.EqualTo((type, I(v, "requireGrade"), I(v, "additionalEffectID"), I(v, "maxCount"), I(v, "itemID"), I(v, "grade"), I(v, "count"))), $"skill {s.Id}");
            Assert.That((s.StartValue, s.AddValue), Is.EqualTo((F(v, "startValue"), F(v, "addValue"))), $"skill {s.Id}");
            if (type == 1) Assert.That(s.ItemId, Is.Not.Zero, $"item skill {s.Id} names its item");
        }
        var grades = Rows("table/weddingexp.xml").GroupBy(v => int.TryParse((string)v.Attribute("grade"), out int x) ? x : 1)
            .Select(g => (Grade: g.Key, Value: long.TryParse((string)g.Last().Attribute("value"), out long x) ? x : 0)).OrderBy(x => x.Grade).ToList();
        Assert.That(w.GradeCount, Is.EqualTo(grades.Count));
        for (int i = 0; i < grades.Count; i++)
        {
            var (g, value) = grades[i];
            Assert.That(w.ExpValue(g), Is.EqualTo(value), $"grade {g}");
            Assert.That(w.Grade(value), Is.EqualTo(g), $"grade {g} starts at {value}");
            if (i > 0) Assert.That(w.Grade(value - 1), Is.EqualTo(grades[i - 1].Grade), $"one exp below grade {g}");
        }
        TestContext.WriteLine($"{DataSets.Name}: {skills.Count} skill rows, {grades.Count} grade rows compared");
    }

    /// <summary>
    /// The window over the data: setData, the three tabs, the message page with both couple messages, the mission page with a row
    /// per wedding quest record (every type 10 quest of the data, 50000001 among them), its reward claim and exp tooltip, the skill
    /// page with a row per skill and the item skill request; the divorce boxes; the mission slots cleared by the close.
    /// </summary>
    [Test]
    [GameData]
    public void EveryWeddingQuestOfTheDataShowsOnTheMissionPage()
    {
        var p = Packs();
        var t = Quests();
        var wedding = t.Quests.Where(q => q.Type == 10).OrderBy(q => q.Id).ToList();
        TestContext.WriteLine($"{DataSets.Name}: {wedding.Count} wedding quests, {wedding.Count(q => q.Complete.WeddingExp != 0)} with wedding exp, " +
            $"50000001: " + (t.Quest(50000001) is { } q5 ? $"type {q5.Type} exp {q5.Complete.WeddingExp}" : "none"));
        Assert.That(wedding, Is.Not.Empty, "the data has wedding quests");
        var recs = wedding.Select((q, i) => Rec(q.Id, i % 3 == 0 ? 2 : 1, complete: i % 2 == 1)).ToList();
        var state = new FakeState(recs);
        var model = new UiModel(new Ms2.Ui.GameTables(p, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(p, f), HasLocalPlayer = true };
        model.Player.Name = "Me";
        var proxy = Proxy(2, exp: 1500);
        var boxes = new List<MessageBoxData>();
        var sentQuests = new List<int>();
        var sentSkills = new List<int>();
        var notices = new List<string>();
        var noticeTypes = new List<int>();
        int divorces = 0;
        var c = new WeddingDialogController
        {
            ProxyOf = () => proxy, CharacterId = Groom, Quests = t, State = state, Now = () => Now, ShowBox = boxes.Add,
        };
        c.SendQuestReward += sentQuests.Add;
        c.SendSkillItem += sentSkills.Add;
        c.SendDivorce += () => divorces++;
        c.NoticeText += (text, type) => { notices.Add(text); noticeTypes.Add(type); };
        var (rt, player) = TestData.Movies(p).Open(c.Movie, r => r.Budget = 50_000_000);
        player.StageW = 1280; player.StageH = 720;
        var h = new UiHost(player, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) player.Tick();
        Assert.That(rt.Errors, Is.Empty);

        var bar = h.Child("m_tab");
        Assert.That(bar, Is.Not.Null);
        Assert.That((int)Rt.ToNumber(h.Get(h.Get(bar, "dataProvider"), "length")), Is.EqualTo(3), "a tab per page");
        Assert.That(c.Page, Is.EqualTo(WeddingDialogController.PageMessage), "tab 0 made the message page");
        var page = h.Get(h.Entity, "m_currentPage");
        Assert.That(Rt.ToString(h.Get(h.Child("m_myMessage", page), "text")), Is.EqualTo("groom words"), "the groom's own message");
        Assert.That(Rt.ToString(h.Get(h.Child("m_partnerMessage", page), "text")), Is.EqualTo("bride words"));

        void Select(int index)
        {
            h.Set(bar, "selectedIndex", index);
            for (int i = 0; i < 3; i++) player.Tick();
        }

        // the mission page
        Select(1);
        Assert.That(c.Page, Is.EqualTo(WeddingDialogController.PageMission));
        Assert.That(c.Tab, Is.EqualTo(1), "onChangeTab keeps the tab");
        page = h.Get(h.Entity, "m_currentPage");
        var list = h.Child("m_list", page);
        var dp = h.Get(list, "dataProvider");
        Assert.That((int)Rt.ToNumber(h.Get(dp, "length")), Is.EqualTo(wedding.Count), "a row per wedding quest record");
        var ids = Enumerable.Range(0, wedding.Count).Select(i => (int)Rt.ToUint32(h.Get(h.Invoke(dp, "requestItemAt", new object[] { i }), "id"))).ToList();
        if (ids.All(id => id == 0)) ids = Enumerable.Range(0, wedding.Count).Select(i => (int)Rt.ToUint32(h.Get(h.Get(dp, i.ToString()), "id"))).ToList();
        Assert.That(ids, Is.EqualTo(wedding.Select(q => q.Id)), "id order");
        if (t.Quest(50000001) is { Type: 10 }) Assert.That(ids, Does.Contain(50000001));
        var complete = recs.First(r => r.Complete);
        var open = recs.First(r => !r.Complete);
        c.OnCallback("onReceiveItem", new object[] { (uint)open.Id });
        c.OnCallback("onReceiveItem", new object[] { (uint)complete.Id });
        Assert.That(sentQuests, Is.EqualTo(new[] { complete.Id }), "SendQuest asks only for a complete quest");
        var withExp = wedding.FirstOrDefault(q => q.Complete.WeddingExp != 0);
        if (withExp != null)
        {
            // ApplyTextTooltip shows nothing for an empty text: the GMS2 data has no s_wedding_dialog_page_wedding_exp_tooltip
            bool text = !string.IsNullOrEmpty(model.Tables.Common("s_wedding_dialog_page_wedding_exp_tooltip"));
            TestContext.WriteLine($"exp tooltip text {(text ? "in" : "not in")} the string table");
            Assert.That(c.GetTooltip(new object[] { "exp", (uint)withExp.Id }) != null, Is.EqualTo(text), "the exp column's tooltip");
        }
        int rewards = wedding.Sum(q => Math.Min(2, q.Complete.ChoiceRewards.Count));
        int Slots() => model.ItemSlots.Keys.Count(k => k.StartsWith("UIWeddingPageMission_", StringComparison.Ordinal));
        Assert.That(Slots(), Is.EqualTo(rewards), "the first two choice rewards of each row bound");

        // the skill page
        Select(2);
        Assert.That(c.Page, Is.EqualTo(WeddingDialogController.PageSkill));
        Assert.That(Slots(), Is.EqualTo(0), "leaving the mission page clears its slots");
        page = h.Get(h.Entity, "m_currentPage");
        var skillRows = c.SkillRows(c.Grade()).ToList();
        Assert.That((int)Rt.ToNumber(h.Get(h.Get(h.Child("m_list", page), "dataProvider"), "length")), Is.EqualTo(skillRows.Count));
        var w = c.Wedding;
        TestContext.WriteLine($"grade {c.Grade()}, {skillRows.Count} skill rows of {w.Skills.Count()} skills");
        if (w.Skills.FirstOrDefault(s => s.Type == 1) is { } itemSkill)
        {
            c.OnCallback("onReceive", new object[] { itemSkill.Id });
            Assert.That(sentSkills, Is.EqualTo(new[] { itemSkill.Id }));
            c.HasItem = id => id == itemSkill.ItemId;
            c.OnCallback("onReceive", new object[] { itemSkill.Id });
            Assert.That(sentSkills.Count, Is.EqualTo(1), "an item already in the bag is not asked for again");
            Assert.That(notices.Count, Is.EqualTo(1));
            Assert.That(noticeTypes, Is.EqualTo(new[] { SystemTextController.Warning }), "uiweddingpage.cpp:305: FUN_1412752d0(text, 1)");
            bool known = model.Tables.Items.Get(itemSkill.ItemId) != null;
            TestContext.WriteLine($"item skill {itemSkill.Id}: item {itemSkill.ItemId} {(known ? "in" : "not in")} the item table");
            Assert.That(c.GetTooltip(new object[] { itemSkill.Id }) != null, Is.EqualTo(known), "the item skill's item tooltip (FillById needs the item)");
        }
        if (w.Skills.FirstOrDefault(s => s.Type == 0) is { } passive)
        {
            c.OnCallback("onReceive", new object[] { passive.Id });
            Assert.That(sentSkills.Count, Is.LessThanOrEqualTo(1), "a passive skill sends nothing");
        }

        // the divorce: the confirm box, button 0 sends, any other shows the warn box
        Assert.That(c.OnCallback("onDivorce", Array.Empty<object>()), Is.True);
        Assert.That(boxes.Count, Is.EqualTo(1));
        Assert.That(boxes[0].Type, Is.EqualTo(1));
        boxes[0].Callback(1, boxes[0]);
        Assert.That(boxes.Count, Is.EqualTo(2), "the warn box");
        Assert.That(boxes[1].Type, Is.EqualTo(0));
        Assert.That(divorces, Is.EqualTo(0));
        boxes[0].Callback(0, boxes[0]);
        Assert.That(divorces, Is.EqualTo(1));
        proxy = Proxy(3);                       // the groom asked: his own window shows nothing
        c.OnDivorce();
        Assert.That(boxes.Count, Is.EqualTo(2));

        Select(1);
        Assert.That(Slots(), Is.EqualTo(rewards));
        Assert.That(rt.Errors, Is.Empty);
        c.Close();
        Assert.That(Slots(), Is.EqualTo(0), "Close destroys the bound slots");
        Assert.That(c.Page, Is.Null);
    }
}
