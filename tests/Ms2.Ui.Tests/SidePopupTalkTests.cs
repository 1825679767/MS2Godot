using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The side popup talk pane (UISidePopupTalk, uisidepopuptalk_1.cpp) run by its movie: a popup shown before the
/// load waits for it, addPopup's members, kind 1's minimap and quest guide, the voice and sound calls (needs MS2_DATA).</summary>
[DataFixture]
public class SidePopupTalkTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    sealed class Rig
    {
        public SidePopupTalkController C;
        public UiHost H;
        public Runtime RT;
        public Player P;
        public int Loads;
        public readonly List<bool> Visible = new();
        public readonly List<string> Voices = new(), Sounds = new();
        public readonly List<int> Stopped = new();
    }

    static Rig New()
    {
        var d = DataSets.Dir();
        if (packs == null)
        {
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        var g = new Rig();
        int next = 40;
        g.C = new SidePopupTalkController
        {
            LoadRequested = () => g.Loads++,
            ReplaceObjectAndValueWords = s => s.Replace("$x$", "X"),
            SoundState = () => (false, 0.5f),
            MinimapAndQuestGuideVisible = g.Visible.Add,
            PlayVoice = v => { g.Voices.Add(v); return ++next; },
            StopEffect = g.Stopped.Add,
            SystemSound = g.Sounds.Add,
            ServerTime = () => 1000,
        };
        return g;
    }

    static void Load(Rig g)
    {
        var (rt, p) = src.Open(g.C.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1920; p.StageH = 1080;
        g.RT = rt; g.P = p;
        g.H = new UiHost(p, g.C, new UiModel(tables));
        Assert.That(g.H.Load(), Is.True, g.C.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
    }

    static SidePopupTalkParam Param(int kind) => new(kind, "", "npc_illust", 4000, "voice_a", "sound_a", "hello $x$");

    [Test]
    [GameData]
    public void APopupBeforeTheLoadWaitsAndTheLoadAddsIt()
    {
        var g = New();
        g.C.ShowPopup(Param(0));
        Assert.That((g.C.Pending, g.Loads), Is.EqualTo((1, 1)), "waits and asks for the load");
        Load(g);
        Assert.That(g.C.Pending, Is.Zero);
        var m = g.C.LastPopup;
        Assert.That(m["type"], Is.EqualTo(0));
        Assert.That(m["msg"], Is.EqualTo("hello X"), "through ReplaceObjectAndValueWords");
        Assert.That((m["illust"], m["duration"], m["voice"], m["sound"]), Is.EqualTo(("npc_illust", 4000, "voice_a", "sound_a")));
        Assert.That(m["volume"], Is.EqualTo(0.5));
        Assert.That(g.Visible, Is.Empty, "kind 0 leaves the minimap");
        for (int i = 0; i < 10; i++) g.P.Tick();
        Assert.That(g.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void KindOneHidesTheMinimapUntilItsHideComplete()
    {
        var g = New();
        Load(g);
        g.C.ShowPopup(Param(1));
        Assert.That(g.Loads, Is.Zero, "loaded: added at once");
        Assert.That(g.Visible, Is.EqualTo(new[] { false }));
        Assert.That(g.C.OnCallback("onHideComplete", new object[] { 0 }), Is.True);
        Assert.That(g.C.OnCallback("onHideComplete", new object[] { 1 }), Is.True);
        Assert.That(g.Visible, Is.EqualTo(new[] { false, true }));
        Assert.That(g.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void AVoiceKeyStopsItsLastVoiceAndTheSoundPlays()
    {
        var g = New();
        Load(g);
        g.C.OnCallback("onPlayVoice", new object[] { 2, "v1" });
        g.C.OnCallback("onPlayVoice", new object[] { 2, "v2" });
        g.C.OnCallback("onPlayVoice", new object[] { 2, "" });
        Assert.That(g.Voices, Is.EqualTo(new[] { "v1", "v2" }));
        Assert.That(g.Stopped, Is.EqualTo(new[] { 41, 42 }));
        g.C.OnCallback("onPlaySound", new object[] { 0, "snd" });
        Assert.That(g.Sounds, Is.EqualTo(new[] { "snd" }));
        Assert.That(g.C.GetUserValue("getExpireDuration", new object[] { "1300" }), Is.EqualTo(300));
    }

    // ---- the field war announce (CSceneStateGame::OnFieldWar, scenestategame.cpp:9102) and onEnterFieldWar ----

    [Test]
    [GameData]
    public void EveryFieldWarRowBuildsItsKindFourPopup()
    {
        New();
        var rows = tables.FieldWars.Rows.ToList();
        TestContext.Progress.WriteLine($"field war rows: {rows.Count}");
        Assert.That(rows, Is.Not.Empty, "both data sets carry FieldWarData rows");
        string tilePath = tables.CommonResource("WORLDMAP_TILE_PATH");
        foreach (var row in rows)
        {
            var p = SidePopupTalkController.FieldWarParam(tables, row.Id, 1_800_000_123);
            Assert.That(p, Is.Not.Null, $"field war {row.Id}");
            string tile = row.UiFieldId.ToString("D8") + ".png";
            Assert.That((p.Kind, p.Icon, p.Duration, p.Script, p.Name, p.Sound), Is.EqualTo((4, "Neirin_normal", 30000, "System_FieldWar", "", "")));
            Assert.That(p.MapName, Is.Not.Empty, $"field war {row.Id}: field {row.UiFieldId} has a map name");
            Assert.That(p.MapTile, Does.StartWith(tilePath).And.EndWith(tile));
            Assert.That(packs.FindByFileName("Resource/Image", tile), Is.Not.Null, $"field war {row.Id}: the world map tile {tile} is in the data");
            Assert.That(p.Expire, Is.EqualTo("1800000123"));
            Assert.That(p.Text, Is.Not.Empty.And.Contains(p.MapName), "the map name goes into the script text");
            Assert.That(p.Text, Does.Not.Contain("{0}"), "no raw argument left in the script text");
        }
    }

    /// <summary>CQuestManager::OnQuest modes 0x22 / 0x23 (questmanager_2.cpp:1159-1171): the alliance's own picture and text.</summary>
    [Test]
    [GameData]
    public void AnAlliancesAcceptAllAndCompleteAllHaveTheirPictureAndText()
    {
        New();
        var texts = new HashSet<string>();
        foreach (int alliance in tables.Fame.AllianceIds)
            foreach (bool complete in new[] { false, true })
            {
                var p = SidePopupTalkController.AllianceAllParam(tables, complete, alliance);
                string what = $"alliance {alliance}, complete {complete}";
                Assert.That((p.Kind, p.Duration, p.Script, p.Name, p.Sound), Is.EqualTo((0, 3000, "", "", "")), what);
                Assert.That(p.Icon, Is.Not.Empty, what);
                Assert.That(p.Text, Is.Not.Empty.And.Not.Contains("{0}"), what);
                texts.Add(p.Text);
            }
        TestContext.Progress.WriteLine($"alliance popup texts: {texts.Count}");
    }

    [Test]
    [GameData]
    public void AFieldWarWithoutARowShowsNothing()
    {
        New();
        int missing = 1;
        while (tables.FieldWars.Get(missing) != null) missing++;
        Assert.That(SidePopupTalkController.FieldWarParam(tables, missing, 5), Is.Null);
        Assert.That(SidePopupTalkController.FieldWarParam(null, 1, 5), Is.Null);
    }

    [Test]
    [GameData]
    public void TheFieldWarPopupPlaysAndItsEnterSendsTheSidePopup()
    {
        var g = New();
        int sends = 0;
        g.C.EnterFieldWar = () => sends++;
        Load(g);
        var row = tables.FieldWars.Rows.FirstOrDefault();
        var p = row != null ? SidePopupTalkController.FieldWarParam(tables, row.Id, 1300)
            : new SidePopupTalkParam(4, "", "Neirin_normal", 30000, "", "System_FieldWar", "x") { Expire = "1300" };
        g.C.ShowPopup(p);
        var m = g.C.LastPopup;
        Assert.That((m["type"], m["illust"], m["duration"], m["sound"], m["expire"]), Is.EqualTo((4, "Neirin_normal", 30000, "System_FieldWar", "1300")));
        Assert.That(g.C.GetUserValue("getExpireDuration", new object[] { m["expire"] }), Is.EqualTo(300));
        for (int i = 0; i < 10; i++) g.P.Tick();
        Assert.That(g.C.OnCallback("onEnterFieldWar", Array.Empty<object>()), Is.False, "the client's branch returns 0");
        Assert.That(sends, Is.EqualTo(1));
        Assert.That(g.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void AnEntryButtonWaitsWhileTheMovieIsAwayAndTheRestRunsOn()
    {
        var g = New();
        Load(g);
        SidePopupTalkParam Entry(int kind, string text, string expire) => new(kind, "", "Neirin_normal", 30000, "", "System_FieldWar", text) { Expire = expire };
        g.C.Away = true;
        g.C.ShowPopup(Param(0));
        Assert.That(g.C.LastPopup["msg"], Is.EqualTo("hello X"), "a talk runs on unseen");
        g.C.ShowPopup(Entry(4, "first", "1200"));
        g.C.ShowPopup(Entry(4, "second", "1300"));
        g.C.ShowPopup(Entry(5, "over", "1000"));
        Assert.That(g.C.LastPopup["msg"], Is.EqualTo("hello X"), "the entry buttons wait");
        g.C.Away = false;
        Assert.That((g.C.LastPopup["type"], g.C.LastPopup["msg"]), Is.EqualTo((4, "second")), "the newest of its kind, and none whose time is over");
        g.C.ShowPopup(Param(0));
        g.C.Away = true;
        g.C.Away = false;
        Assert.That(g.C.LastPopup["type"], Is.EqualTo(0), "it shows once");
        g.C.Away = true;
        g.C.ShowPopup(Entry(4, "third", "1300"));
        g.C.Unload();
        g.C.Away = false;
        Assert.That(g.C.LastPopup["type"], Is.EqualTo(0), "the field's end takes the waiting ones");
        for (int i = 0; i < 10; i++) g.P.Tick();
        Assert.That(g.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheWeddingEnterCallTogglesTheHallListForZeroElseSendsTheInvitation()
    {
        var g = New();
        int toggles = 0;
        var sent = new List<ulong>();
        g.C.ToggleWeddingHallList = () => toggles++;
        g.C.EnterWeddingHall = sent.Add;
        Load(g);
        Assert.That(g.C.OnCallback("onEnterWeddingHall", new object[] { "0" }), Is.False);
        Assert.That((toggles, sent.Count), Is.EqualTo((1, 0)), "number 0 opens the hall list");
        g.C.OnCallback("onEnterWeddingHall", new object[] { "12345678901" });
        Assert.That((toggles, sent.ToArray()), Is.EqualTo((1, new ulong[] { 12345678901 })), "a number sends the invitation");
        g.C.OnCallback("onEnterWeddingHall", Array.Empty<object>());
        Assert.That((toggles, sent.Count), Is.EqualTo((1, 1)), "no argument does nothing");
    }

    // ---- the table's quest popups and the map entry popup (UIQuestEventListener slots 1, 2, 3; OnNotifyFadeInComplete) ----

    static IEnumerable<SidePopupTalkTable.Row> RowsOf(int kind) => tables.SidePopupTalk.Rows.Where(r => r.Kind == kind);

    /// <summary>A quest the character has: type 0 (a quest without a slot of its own), the counts as given.</summary>
    static SidePopupTalkController.QuestView Quest(bool complete, params long[] progress) => new(0, complete, progress);

    static Rig Events(Func<int, SidePopupTalkController.QuestView> quest, int field)
    {
        var g = New();
        g.C.Table = tables.SidePopupTalk;
        g.C.Quest = quest;
        g.C.FieldId = () => field;
        return g;
    }

    [Test]
    [GameData]
    public void EveryQuestAcceptRowShowsOnTheStartOfItsQuestOnItsMap()
    {
        New();
        var rows = RowsOf(SidePopupTalkTable.QuestAccept).ToList();
        TestContext.Out.WriteLine($"quest accept rows: {rows.Count}");
        foreach (var r in rows)
        {
            var g = Events(_ => Quest(false), r.Map);
            g.C.OnQuestStarted((int)r.Key);
            Assert.That(g.C.PendingPopups, Is.EqualTo(new[] { r.Param }), $"accept {r.Key}");
            Assert.That(g.C.Pending, Is.EqualTo(1));
            if (r.Map != 0)
            {
                g = Events(_ => Quest(false), r.Map + 1);
                g.C.OnQuestStarted((int)r.Key);
                Assert.That(g.C.Pending, Is.Zero, $"accept {r.Key} on another map");
            }
        }
    }

    [Test]
    [GameData]
    public void EveryQuestCompleteRowShowsOnTheRewardOfItsQuest()
    {
        New();
        var rows = RowsOf(SidePopupTalkTable.QuestComplete).ToList();
        TestContext.Out.WriteLine($"quest complete rows: {rows.Count}");
        foreach (var r in rows)
        {
            var g = Events(_ => Quest(false), r.Map);
            g.C.OnQuestRewarded((int)r.Key);
            Assert.That(g.C.PendingPopups, Is.EqualTo(new[] { r.Param }), $"complete {r.Key}");
            g = Events(_ => Quest(false), r.Map);
            g.C.OnQuestStarted((int)r.Key);
            g.C.OnQuestProgress((int)r.Key);
            Assert.That(g.C.PendingPopups, Does.Not.Contain(r.Param), "a start or a progress is not a reward");
        }
    }

    [Test]
    [GameData]
    public void EveryQuestProgressRowShowsOnlyWhileEveryCountEqualsItsArgs()
    {
        New();
        var rows = RowsOf(SidePopupTalkTable.QuestProgress).ToList();
        TestContext.Out.WriteLine($"quest progress rows: {rows.Count}");
        foreach (var r in rows)
        {
            var args = r.Args.Select(a => (long)a).ToArray();
            var g = Events(_ => Quest(false, args), r.Map);
            g.C.OnQuestProgress((int)r.Key);
            Assert.That(g.C.PendingPopups, Is.EqualTo(new[] { r.Param }), $"progress {r.Key}");
            if (args.Length > 0)
            {
                var off = (long[])args.Clone();
                off[^1]++;
                g = Events(_ => Quest(false, off), r.Map);
                g.C.OnQuestProgress((int)r.Key);
                Assert.That(g.C.Pending, Is.Zero, $"progress {r.Key} with a count off");
            }
            g = Events(_ => null, r.Map);
            g.C.OnQuestProgress((int)r.Key);
            Assert.That(g.C.Pending, Is.Zero, "a quest the character does not have");
        }
    }

    [Test]
    [GameData]
    public void EverySatisfiedRowShowsAfterTheStartOrProgressOfACompleteQuest()
    {
        New();
        var rows = RowsOf(SidePopupTalkTable.QuestSatisfied).ToList();
        TestContext.Out.WriteLine($"quest satisfied rows: {rows.Count}");
        foreach (var r in rows)
        {
            foreach (bool progress in new[] { false, true })
            {
                var g = Events(_ => Quest(true), r.Map);
                if (progress) g.C.OnQuestProgress((int)r.Key); else g.C.OnQuestStarted((int)r.Key);
                Assert.That(g.C.PendingPopups.Last(), Is.EqualTo(r.Param), $"satisfied {r.Key}");
                g = Events(_ => Quest(false), r.Map);
                if (progress) g.C.OnQuestProgress((int)r.Key); else g.C.OnQuestStarted((int)r.Key);
                Assert.That(g.C.PendingPopups, Does.Not.Contain(r.Param), "not complete");
            }
        }
    }

    [Test]
    [GameData]
    public void TheQuestTypesWithTheirOwnSlotsShowNoSidePopup()
    {
        New();
        foreach (int type in new[] { 3, 4, 5, 7, 10 })
        {
            foreach (var r in tables.SidePopupTalk.Rows.Where(r => r.Kind is >= 1 and <= 4))
            {
                var g = Events(_ => new SidePopupTalkController.QuestView(type, true, r.Args.Select(a => (long)a).ToArray()), r.Map);
                g.C.OnQuestStarted((int)r.Key);
                g.C.OnQuestProgress((int)r.Key);
                g.C.OnQuestRewarded((int)r.Key);
                Assert.That(g.C.Pending, Is.Zero, $"type {type} quest {r.Key}");
            }
        }
    }

    [Test]
    [GameData]
    public void TheFieldEntryShowsTheFirstMapRowWhoseConditionHolds()
    {
        New();
        var withMap = tables.SidePopupTalk.Rows.Where(r => r.Map != 0).ToList();
        TestContext.Out.WriteLine($"rows with a map: {withMap.Count}, of progress/satisfied: {withMap.Count(r => r.Kind is SidePopupTalkTable.QuestProgress or SidePopupTalkTable.QuestSatisfied)}");
        foreach (int map in withMap.Select(r => r.Map).Distinct())
        {
            var rows = withMap.Where(r => r.Map == map).OrderBy(r => r.Kind).ThenBy(r => r.Key).ToList();
            // every quest complete with its counts at the args: the rows of the two kinds with a vfunc_4 hold, the others never do
            var g = Events(id => rows.FirstOrDefault(r => r.Key == id) is { } r ? Quest(true, r.Args.Select(a => (long)a).ToArray()) : Quest(true), map);
            g.C.OnFadeInComplete();
            var expect = rows.FirstOrDefault(r => r.Kind is SidePopupTalkTable.QuestProgress or SidePopupTalkTable.QuestSatisfied);
            if (expect == null) Assert.That(g.C.Pending, Is.Zero, $"map {map}: no row has a vfunc_4");
            else Assert.That(g.C.PendingPopups, Is.EqualTo(new[] { expect.Param }), $"map {map}");
            // the character has no quest: nothing holds
            g = Events(_ => null, map);
            g.C.OnFadeInComplete();
            Assert.That(g.C.Pending, Is.Zero, $"map {map}: no quests");
            // on another map the rows of this one stay silent unless that one has rows of its own
            g = Events(_ => Quest(true), -map);
            g.C.OnFadeInComplete();
            Assert.That(g.C.Pending, Is.Zero, $"map {-map}");
        }
    }

    /// <summary>
    /// The quest events on rows the data sets do not have: neither data set has a QuestAccept row and each has one QuestComplete
    /// and one QuestSatisfied row without a map, so the sweeps above cannot show the accept row, the satisfied row after it
    /// (UISidePopupTalk vfunc_o178_1 @0x140e87a40: ACCEPT, then SATISFIED when the quest is complete), an accept row's map
    /// filter, or that a field entry never shows an accept or complete row (their vfunc_4 is the base class's 0).
    /// </summary>
    [Test]
    public void AStartShowsItsAcceptRowThenItsSatisfiedRowOnARowMap()
    {
        static System.Xml.Linq.XElement Row(string type, int key, string map, string illust, string args = "") =>
            new("popup", new System.Xml.Linq.XAttribute("eventType", type), new System.Xml.Linq.XAttribute("key", key),
                new System.Xml.Linq.XAttribute("args", args), new System.Xml.Linq.XAttribute("map", map),
                new System.Xml.Linq.XAttribute("illust", illust), new System.Xml.Linq.XAttribute("duration", "10000"));
        var table = new SidePopupTalkTable(new[]
        {
            Row("QuestAccept", 100, "", "accept100"), Row("QuestSatisfied", 100, "", "satisfied100"),
            Row("QuestComplete", 100, "", "complete100"), Row("QuestAccept", 200, "5", "accept200"),
            Row("QuestComplete", 300, "5", "complete300"),
        });
        SidePopupTalkController.QuestView quest = null;
        int field = 5;
        var c = new SidePopupTalkController { LoadRequested = () => { }, Table = table, Quest = _ => quest, FieldId = () => field };
        string[] Shown() => c.PendingPopups.Select(p => p.Icon).ToArray();

        quest = new(0, false, Array.Empty<long>());
        c.OnQuestStarted(100);
        Assert.That(Shown(), Is.EqualTo(new[] { "accept100" }), "an accept row of any map, no satisfied row while the quest is not complete");
        quest = new(0, true, Array.Empty<long>());
        c.OnQuestStarted(100);
        Assert.That(Shown(), Is.EqualTo(new[] { "accept100", "accept100", "satisfied100" }), "no repeat guard; the satisfied row after the accept row");
        c.OnQuestRewarded(100);
        Assert.That(Shown().Last(), Is.EqualTo("complete100"));

        c = new SidePopupTalkController { LoadRequested = () => { }, Table = table, Quest = _ => quest, FieldId = () => field };
        field = 6;
        c.OnQuestStarted(200);
        Assert.That(Shown(), Is.Empty, "the accept row of map 5 on map 6");
        field = 5;
        c.OnQuestStarted(200);
        Assert.That(Shown(), Is.EqualTo(new[] { "accept200" }));

        c = new SidePopupTalkController { LoadRequested = () => { }, Table = table, Quest = _ => quest, FieldId = () => field };
        c.OnFadeInComplete();
        Assert.That(Shown(), Is.Empty, "a field entry shows no accept or complete row, its map's or not");
        quest = new(4, true, Array.Empty<long>());
        c.OnQuestStarted(100);
        c.OnQuestRewarded(100);
        Assert.That(Shown(), Is.Empty, "a type 4 quest has its own slot");
    }
}
