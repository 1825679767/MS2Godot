using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Opt-in persistence of light utility panels across relog (DPS meters, quest guide collapsed/page state, minimap
/// mode/zoom/filters) in the character dialog folder (<see cref="UtilityPanelState"/>): default off keeps the original
/// client's behaviour untouched; opt-in saves and restores across fresh controller + movie reloads on both data sets.
/// </summary>
[DataFixture]
public sealed class UtilityPanelPersistenceTests
{
    static readonly PerDataSet<PackSet> packsBySet = new();
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static readonly MinimapInfo View = new()
    {
        FrLeft = -5000, FrRight = 5000, FrBottom = -5000, FrTop = 5000,
        ScrLeft = 0, ScrRight = 1024, ScrBottom = 1024, ScrTop = 0,
        ImgLeft = 0, ImgRight = 1024, ImgTop = 0, ImgBottom = 1024,
    };

    sealed class MemoryFolder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> WriteCounts = new(StringComparer.Ordinal);
        public string Read(string fileName) => Files.TryGetValue(fileName, out var s) ? s : null;
        public void Write(string fileName, string content)
        {
            Files[fileName] = content;
            WriteCounts[fileName] = WriteCounts.GetValueOrDefault(fileName) + 1;
        }
        public int WritesOf(string fileName) => WriteCounts.GetValueOrDefault(fileName);
    }

    static UiHost Open(UiController c, ICharacterFolder folder)
    {
        var d = DataSets.Dir();
        packsBySet.Value ??= TestData.Packs(d);
        srcBySet.Value ??= TestData.Movies(packsBySet.Value);
        tablesBySet.Value ??= GameTables.Shared(packsBySet.Value, "en");
        var model = new UiModel(tablesBySet.Value)
        {
            FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packsBySet.Value, f),
        };
        var (rt, p) = srcBySet.Value.Open(c.Movie, r => r.Budget = 200_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, model) { Folder = folder };
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 5; i++) p.Tick();
        return h;
    }

    sealed class SimpleQuests : IQuestState
    {
        readonly List<Ms2.Quest.QuestRecord> list = new();
        public void Set(Ms2.Quest.QuestRecord r) { list.RemoveAll(x => x.Id == r.Id); list.Add(r); list.Sort((a, b) => a.Id.CompareTo(b.Id)); }
        public IReadOnlyList<Ms2.Quest.QuestRecord> Records => list;
        public Ms2.Quest.QuestRecord Get(int questId) => list.Find(x => x.Id == questId);
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 50;
        public long CharacterId => 1;
        public bool NpcFieldOpen(int npcId, int fieldId) => true;
    }

    static (QuestTable Table, FieldMissions Missions, IQuestState State) QuestData()
    {
        var t = new QuestTable("KR", _ => true) { Common = k => k == "s_quest_name_with_level" ? "{0} (Lv. {1})" : "" };
        t.AddQuests(XDocument.Parse(@"<ms2>
            <quest id=""1""><basic questType=""0"" standardLevel=""3"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>
            <quest id=""2""><basic questType=""0"" standardLevel=""3"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>
            <quest id=""3""><basic questType=""0"" standardLevel=""3"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>
            <quest id=""4""><basic questType=""0"" standardLevel=""3"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>
            <quest id=""5""><basic questType=""0"" standardLevel=""3"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>
            <quest id=""9001""><basic questType=""4"" /><condition type=""run"" value=""3"" /></quest></ms2>"));
        t.BuildIndexes();
        t.AddDescriptions(XDocument.Parse(@"<ms2>
            <quest questID=""1"" name=""First"" /><quest questID=""2"" name=""Second"" />
            <quest questID=""3"" name=""Third"" /><quest questID=""4"" name=""Fourth"" />
            <quest questID=""5"" name=""Fifth"" /></ms2>"));
        var m = new FieldMissions("KR", _ => true);
        m.AddQuests(XDocument.Parse(@"<ms2><environment>
            <quest><basic questID=""9001"" questType=""4"" /><progressMap progressMap=""100"" /><condition type=""run"" value=""3"" /></quest>
            </environment></ms2>"));
        m.BuildIndex();
        m.AddDescriptions(XDocument.Parse(@"<ms2><quest questID=""9001"" manual=""Run"" count=""1"" /></ms2>"));
        m.CountFormat = "{0} ({1}/{2})";
        var s = new SimpleQuests();
        for (int id = 1; id <= 5; id++)
            s.Set(new Ms2.Quest.QuestRecord(id, 1, 10, 0, 1, false, false, new long[] { 0 }));
        s.Set(new Ms2.Quest.QuestRecord(9001, 1, 10, 0, 0, false, false, new long[] { 1 }));
        return (t, m, s);
    }

    static PartyBook MakeParty(BattleRecordManager rec)
    {
        var book = new PartyBook { BattleRecords = rec };
        var list = Enumerable.Range(1, 3)
            .Select(i => new PartyInfoMember(false, new PartyUser { CharacterId = i, Name = "M" + i, Level = (short)(10 + i), Job = 10 * i }))
            .ToArray();
        book.Apply(new PartyInfo(false, 7, 1, list, false, 0), 1, true);
        return book;
    }

    /// <summary>A settings import replaces the files under open panels: the movie shows the imported state, and the next save
    /// keeps it.</summary>
    [Test, GameData]
    public void ReplacedFilesShowOnTheOpenPanels()
    {
        var folder = new MemoryFolder();
        var rec = new BattleRecordManager { Tick = () => 1000, CharacterIdOf = id => id, NpcClassOf = _ => 6 };
        var ind = new IndividualDpsController(rec) { SelfCharacterId = () => 2, MeterOn = () => true, ClearMeterOption = () => { }, RememberState = true };
        Open(ind, folder);
        var party = new PartyDpsController(MakeParty(rec), rec) { SelfCharacterId = () => 2, RememberState = true };
        var partyHost = Open(party, folder);
        string indTitle = ind.Title;
        UtilityPanelState.WriteOpen(folder, "IndividualDPSDialog", true, mode: 3);
        UtilityPanelState.WriteOpen(folder, "PartyDPSDialog", true, mode: 6);
        ind.ReloadAfterImport();
        party.ReloadAfterImport();
        Assert.That((ind.Mode, party.Mode), Is.EqualTo((3, 6)));
        Assert.That(ind.Title, Is.Not.EqualTo(indTitle), "the title is the imported mode's");
        ind.SaveTransform();
        Assert.That(folder.Files["IndividualDPSDialog.xml"], Does.Contain("mode=\"3\""));

        var (t, m, s) = QuestData();
        var guide = new QuestGuideController { Table = t, State = s, Missions = m, FieldId = 100, RememberState = true };
        var gh = Open(guide, folder);
        guide.SaveTransform();
        var file = DialogSettings.Parse("QuestGuideDialog", folder.Files["QuestGuideDialog.xml"]);
        file.Set(UtilityPanelState.PanelElement, "collapsed", true);
        file.Set(UtilityPanelState.PanelElement, "page", 1);
        folder.Files["QuestGuideDialog.xml"] = file.ToString();
        guide.ReloadAfterImport();
        Assert.That((guide.Collapsed, guide.SavedPageIndex), Is.EqualTo((true, 1)));
        Assert.That(Rt.ToInt32(gh.Get(gh.Entity, "m_pageIndex")), Is.EqualTo(1));
        Assert.That(Rt.ToBoolean(gh.Get(gh.Get(gh.Entity, "m_dragContainer"), "visible")), Is.False);

        var map = new MinimapController
        {
            ImageName = "map/minimap/02000001.dds",
            LocalPlayer = () => (default, 0f, false),
            Viewport = View,
            RememberState = true,
        };
        var mh = Open(map, folder);
        map.SaveTransform();
        file = DialogSettings.Parse("MinimapDialog", folder.Files["MinimapDialog.xml"]);
        file.Set("transform", "mapAlpha", 40);
        file.Set("iconCheck", "shop", 0);
        folder.Files["MinimapDialog.xml"] = file.ToString();
        map.ReloadAfterImport();
        Assert.That(map.IconFilterState("shop"), Is.Zero);
        map.SaveTransform();        // reads the movie's own state
        file = DialogSettings.Parse("MinimapDialog", folder.Files["MinimapDialog.xml"]);
        int alpha = 0;
        file.Get("transform", "mapAlpha", ref alpha);
        Assert.That(alpha, Is.EqualTo(40), "the movie has the imported map alpha");
    }

    /// <summary>Without the option the panels keep what they show: an import resets no zoom, page or mode.</summary>
    [Test, GameData]
    public void ReplacedFilesLeaveThePanelsAloneWithTheOptionOff()
    {
        var folder = new MemoryFolder();
        var (t, m, s) = QuestData();
        var guide = new QuestGuideController { Table = t, State = s, Missions = m, FieldId = 100 };
        var gh = Open(guide, folder);
        gh.Set(gh.Entity, "m_pageIndex", 1);
        guide.ReloadAfterImport();
        Assert.That(Rt.ToInt32(gh.Get(gh.Entity, "m_pageIndex")), Is.EqualTo(1));
    }

    [Test, GameData]
    public void DefaultOffLeavesUtilityPanelStateUnwrittenAndUnread()
    {
        var folder = new MemoryFolder();
        UtilityPanelState.WriteOpen(folder, "IndividualDPSDialog", true, mode: 4);

        var rec = new BattleRecordManager { Tick = () => 1000, CharacterIdOf = id => id, NpcClassOf = _ => 6 };
        var dps = new IndividualDpsController(rec)
        {
            SelfCharacterId = () => 2,
            MeterOn = () => true,
            ClearMeterOption = () => { },
            RememberState = false,
        };
        Open(dps, folder);
        Assert.That(dps.Mode, Is.EqualTo(0), "default off ignores saved mode");
        dps.OnCallback("onTextToggle", Array.Empty<object>());
        Assert.That(dps.Mode, Is.EqualTo(1));
        var parsed = DialogSettings.Parse("IndividualDPSDialog", folder.Read("IndividualDPSDialog.xml"));
        Assert.That(UtilityPanelState.ReadMode(parsed, 9), Is.EqualTo(4), "default off does not overwrite saved panel state");

        var (t, m, s) = QuestData();
        var qg = new QuestGuideController { Table = t, State = s, Missions = m, FieldId = 100, RememberState = false };
        Open(qg, folder);
        qg.OnCallback("onFieldMissionToggle", new object[] { true });
        qg.SetCollapsed(true);
        Assert.That(folder.Files.ContainsKey("QuestGuideDialog.xml"), Is.False, "default off does not write QuestGuideDialog.xml");

        var mm = new MinimapController
        {
            ImageName = "map/minimap/02000001.dds",
            LocalPlayer = () => (default, 0f, false),
            Viewport = View,
            RememberState = false,
        };
        Open(mm, folder);
        mm.OnCallback("OnChangeMode", new object[] { 1, 0 });
        Assert.That(folder.Files.ContainsKey("MinimapDialog.xml"), Is.False, "default off does not write MinimapDialog.xml");
    }

    [Test, GameData]
    public void IndividualPartyAndChaosDpsPersistOpenStateAndModeAcrossRelog()
    {
        var folder = new MemoryFolder();
        var rec = new BattleRecordManager { Tick = () => 1000, CharacterIdOf = id => id, NpcClassOf = _ => 6 };

        // Individual DPS: open -> toggle mode twice -> relog restores mode 2 and open=true -> close writes open=false
        var ind1 = new IndividualDpsController(rec)
        {
            SelfCharacterId = () => 2,
            MeterOn = () => true,
            ClearMeterOption = () => { },
            RememberState = true,
        };
        Open(ind1, folder);
        Assert.That(UtilityPanelState.ReadOpen(folder, "IndividualDPSDialog"), Is.True);
        ind1.OnCallback("onTextToggle", Array.Empty<object>());
        ind1.OnCallback("onTextToggle", Array.Empty<object>());
        Assert.That(ind1.Mode, Is.EqualTo(2));

        var ind2 = new IndividualDpsController(rec)
        {
            SelfCharacterId = () => 2,
            MeterOn = () => true,
            ClearMeterOption = () => { },
            RememberState = true,
        };
        Open(ind2, folder);
        Assert.That(ind2.Mode, Is.EqualTo(2), "individual DPS mode restored on relog");
        ind2.OnCallbackBeforeDialog("OnCloseDialog", Array.Empty<object>());
        Assert.That(UtilityPanelState.ReadOpen(folder, "IndividualDPSDialog"), Is.False, "user close persists closed state");

        // Party DPS: open -> toggle mode -> relog restores mode 1 and open=true -> CloseKeepingTheGroup persists open=false
        var book = MakeParty(rec);
        var p1 = new PartyDpsController(book, rec) { SelfCharacterId = () => 2, RememberState = true };
        Open(p1, folder);
        Assert.That(UtilityPanelState.ReadOpen(folder, "PartyDPSDialog"), Is.True);
        p1.OnCallback("onTextToggle", Array.Empty<object>());
        Assert.That(p1.Mode, Is.EqualTo(1));

        var p2 = new PartyDpsController(book, rec) { SelfCharacterId = () => 2, RememberState = true };
        Open(p2, folder);
        Assert.That(p2.Mode, Is.EqualTo(1), "party DPS mode restored on relog");
        p2.CloseKeepingTheGroup();
        Assert.That(UtilityPanelState.ReadOpen(folder, "PartyDPSDialog"), Is.False);

        // Chaos DPS: open -> toggle mode 3 times -> relog restores mode 3 and open=true -> CloseKeepingTheGroup persists open=false
        var ch1 = new ChaosDpsController(book, rec) { SelfCharacterId = () => 2, MeterOn = () => true, FeatureEnabled = () => true, RememberState = true };
        Open(ch1, folder);
        Assert.That(UtilityPanelState.ReadOpen(folder, "ChaosDPSDialog"), Is.True);
        for (int i = 0; i < 3; i++) ch1.OnCallback("onTextToggle", Array.Empty<object>());
        Assert.That(ch1.Mode, Is.EqualTo(3));

        var ch2 = new ChaosDpsController(book, rec) { SelfCharacterId = () => 2, MeterOn = () => true, FeatureEnabled = () => true, RememberState = true };
        Open(ch2, folder);
        Assert.That(ch2.Mode, Is.EqualTo(3), "chaos DPS mode restored on relog");
        ch2.CloseKeepingTheGroup();
        Assert.That(UtilityPanelState.ReadOpen(folder, "ChaosDPSDialog"), Is.False);
    }

    [Test, GameData]
    public void QuestGuidePersistsMissionCollapsedCollapsedAndPageAcrossRelog()
    {
        var folder = new MemoryFolder();
        var (t, m, s) = QuestData();

        var q1 = new QuestGuideController { Table = t, State = s, Missions = m, FieldId = 100, RememberState = true };
        var h1 = Open(q1, folder);
        q1.OnCallback("onFieldMissionToggle", new object[] { true });
        q1.SetCollapsed(true);
        h1.Set(h1.Entity, "m_pageIndex", 1);
        q1.SaveTransform();

        Assert.That(folder.Files.ContainsKey("QuestGuideDialog.xml"), Is.True);

        var q2 = new QuestGuideController { Table = t, State = s, Missions = m, FieldId = 100, RememberState = true };
        var h2 = Open(q2, folder);
        Assert.That(q2.MissionCollapsed, Is.True, "mission collapsed restored");
        Assert.That(q2.Collapsed, Is.True, "panel collapsed restored");
        Assert.That(q2.SavedPageIndex, Is.EqualTo(1), "page index restored");
        Assert.That(Rt.ToInt32(h2.Get(h2.Entity, "m_pageIndex")), Is.EqualTo(1));
        var drag = h2.Get(h2.Entity, "m_dragContainer");
        Assert.That(Rt.ToBoolean(h2.Get(drag, "visible")), Is.False, "collapsed quest guide hides drag container on reload");
    }

    [Test, GameData]
    public void MinimapPersistsModeZoomAndFiltersAcrossRelogWithoutForceMinimizeClobber()
    {
        var folder = new MemoryFolder();

        var m1 = new MinimapController
        {
            ImageName = "map/minimap/02000001.dds",
            LocalPlayer = () => (default, 0f, false),
            Viewport = View,
            RememberState = true,
        };
        var h1 = Open(m1, folder);
        // Set zoom scale to 1.5, minimize via the movie's setWindowSize(true), and toggle shop icon filter off
        h1.Invoke("setScale", 1.5);
        h1.Invoke("setWindowSize", true);
        m1.OnCallback("OnCheckIcon", new object[] { "shop", false });
        m1.SaveTransform();

        Assert.That(folder.Files.ContainsKey("MinimapDialog.xml"), Is.True);

        // Fresh reload restores minimized mode, scale 1.5 and shop filter off
        var m2 = new MinimapController
        {
            ImageName = "map/minimap/02000001.dds",
            LocalPlayer = () => (default, 0f, false),
            Viewport = View,
            RememberState = true,
        };
        var h2 = Open(m2, folder);
        Assert.That(m2.Minimize, Is.True, "minimize restored; xml=" + folder.Read("MinimapDialog.xml"));
        Assert.That(m2.FullMap, Is.False, "fullmap restored");
        Assert.That(m2.SavedScale, Is.EqualTo(1.5).Within(0.01), "zoom scale restored");
        Assert.That(m2.IconFilterState("shop"), Is.EqualTo(0), "icon filter restored");
        var saved2 = h2.Invoke("getSaveData");
        Assert.That(Rt.ToNumber(h2.Get(saved2, "scale")), Is.EqualTo(1.5).Within(0.01));
        Assert.That(Rt.ToBoolean(h2.Get(saved2, "minimize")), Is.True);

        // Unminimize, switch to fullmap via the movie's setMode(MODE_FULL_MAP=1), save, then enter a force-minimized field
        h2.Invoke("setWindowSize", false);
        h2.Invoke("setMode", 1);
        m2.SaveTransform();

        var mForced = new MinimapController
        {
            ImageName = "map/minimap/02000001.dds",
            MinimapInvisible = true,
            LocalPlayer = () => (default, 0f, false),
            Viewport = View,
            RememberState = true,
        };
        Open(mForced, folder);
        mForced.SaveTransform();

        var m3 = new MinimapController
        {
            ImageName = "map/minimap/02000001.dds",
            LocalPlayer = () => (default, 0f, false),
            Viewport = View,
            RememberState = true,
        };
        Open(m3, folder);
        Assert.That(m3.FullMap, Is.True, "fullmap persisted");
        Assert.That(m3.Minimize, Is.False, "ForceMinimize did not overwrite user minimize state");
    }

    [Test, GameData]
    public void QuestGuideRebuildKeepsPageBarHiddenWhileCollapsed()
    {
        var folder = new MemoryFolder();
        var (t, m, s) = QuestData();
        var q = new QuestGuideController { Table = t, State = s, Missions = m, FieldId = 100, RememberState = true };
        var h = Open(q, folder);
        q.SetCollapsed(true);
        var bar = h.Get(h.Entity, "m_pageBar");
        var drag = h.Get(h.Entity, "m_dragContainer");
        Assert.That(Rt.ToBoolean(h.Get(bar, "visible")), Is.False, "page bar hidden immediately on SetCollapsed(true)");

        q.FieldEntered();
        q.Tick();
        Assert.That(Rt.ToBoolean(h.Get(drag, "visible")), Is.False, "drag container stays hidden after rebuild");
        Assert.That(Rt.ToBoolean(h.Get(bar, "visible")), Is.False, "page bar stays hidden after rebuild while collapsed");
    }

    [Test, GameData]
    public void MinimapHomeFieldCloseDoesNotClobberSavedState()
    {
        var folder = new MemoryFolder();
        var m1 = new MinimapController
        {
            ImageName = "map/minimap/02000001.dds",
            LocalPlayer = () => (default, 0f, false),
            Viewport = View,
            RememberState = true,
        };
        var h1 = Open(m1, folder);
        h1.Invoke("setScale", 0.5, true);
        h1.Invoke("setWindowSize", true);
        m1.OnCallback("OnCheckIcon", new object[] { "shop", false });
        m1.SaveTransform();

        // Entering a Home field closes MinimapController in OnLoadComplete before BuildUIData invokes initData.
        var mHome = new MinimapController
        {
            ImageName = "map/minimap/02000001.dds",
            InHomeField = true,
            LocalPlayer = () => (default, 0f, false),
            Viewport = View,
            RememberState = true,
        };
        Open(mHome, folder);

        // Returning to a regular field must still restore the player's saved minimap state intact.
        var m2 = new MinimapController
        {
            ImageName = "map/minimap/02000001.dds",
            LocalPlayer = () => (default, 0f, false),
            Viewport = View,
            RememberState = true,
        };
        Open(m2, folder);
        Assert.That(m2.FullMap, Is.True, "Home field close must not clobber saved fullmap");
        Assert.That(m2.Minimize, Is.True, "Home field close must not clobber saved minimize");
        Assert.That(m2.SavedScale, Is.EqualTo(0.5).Within(0.01), "Home field close must not clobber saved scale");
        Assert.That(m2.IconFilterState("shop"), Is.EqualTo(0), "Home field close must not clobber saved iconCheck");
    }

    [Test]
    public void GameWiringConnectsRememberUtilityPanelsToSettingsAndHudControllers()
    {
        var root = FindRepoRoot();
        var settings = File.ReadAllText(Path.Combine(root, "game/scripts/Settings.cs"));
        var exp = File.ReadAllText(Path.Combine(root, "game/ui/ExperimentalOptions.cs"));
        var hud = File.ReadAllText(Path.Combine(root, "game/ui/HudScene.cs"));
        var ind = File.ReadAllText(Path.Combine(root, "game/ui/HudScene.IndividualDps.cs"));
        var party = File.ReadAllText(Path.Combine(root, "game/ui/HudScene.PartyDps.cs"));
        var chaos = File.ReadAllText(Path.Combine(root, "game/ui/HudScene.ChaosDps.cs"));
        var teardown = File.ReadAllText(Path.Combine(root, "game/ui/HudScene.Teardown.cs"));

        Assert.That(settings, Does.Contain("RememberUtilityPanels"));
        Assert.That(settings, Does.Contain("MS2_REMEMBER_UTILITY_PANELS"));
        Assert.That(exp, Does.Contain("\"remember_utility_panels\""));
        Assert.That(hud, Does.Contain("RememberState = Settings.RememberUtilityPanels"));
        Assert.That(hud, Does.Contain("ApplyRememberUtilityPanels"));
        int reload = hud.IndexOf("public void ReloadLayoutAfterImport()", StringComparison.Ordinal);
        string import = hud[reload..hud.IndexOf("void CollectMovies(", reload, StringComparison.Ordinal)];
        foreach (var step in new[] { "SetRememberUtilityPanels(", "c.ReloadAfterImport()", "MetersAfterImport()", "learningQuest?.LoadSeen()" })
            Assert.That(import, Does.Contain(step), "an import reads the panels, the meters and the learning quest marks again");
        foreach (var (shown, allowed) in new[] { (ind, "IndividualDamageMeterAllowed"), (chaos, "ChaosDamageMeterAllowed") })
            Assert.That(shown, Does.Match(@"SettingsBackupHost\.Applying\) return;.*\s+//.*\s+if \(Settings\.RememberUtilityPanels && GameOptions\.Current\.InterfaceOption is not \{ "
                    + allowed + @": false \}\)\s+UtilityPanelState\.WriteOpen"),
                "neither the import's own apply nor one on a field without the meter writes the meter's state");
        Assert.That(ind, Does.Contain("UtilityPanelState.ReadOpen"));
        Assert.That(ind, Does.Contain("UtilityPanelState.WriteOpen(CharacterFolder.ForChosen(), \"IndividualDPSDialog\", on)"));
        Assert.That(party, Does.Contain("UtilityPanelState.ReadOpen"));
        Assert.That(chaos, Does.Contain("UtilityPanelState.ReadOpen"));
        Assert.That(chaos, Does.Contain("UtilityPanelState.WriteOpen(CharacterFolder.ForChosen(), \"ChaosDPSDialog\", on)"));
        Assert.That(teardown, Does.Contain("minimapSide?.SaveTransform()"));
        Assert.That(teardown, Does.Contain("questGuideSide?.SaveTransform()"));
        Assert.That(hud, Does.Contain("questGuideSide?.SavePageIndex(persist: false)"));
    }

    [Test, GameData]
    public void QuestGuideCloseAndHudExitWriteSettingsOnce()
    {
        var folder = new MemoryFolder();
        var (t, m, s) = QuestData();
        var pages = new Dictionary<long, int>();

        var q1 = new QuestGuideController
        {
            Table = t,
            State = s,
            Missions = m,
            FieldId = 100,
            CharacterId = () => 1001,
            SavedPages = pages,
            RememberState = true,
        };
        var h1 = Open(q1, folder);
        h1.Set(h1.Entity, "m_pageIndex", 1);
        int beforeClose = folder.WritesOf("QuestGuideDialog.xml");
        q1.Close();
        Assert.That(folder.WritesOf("QuestGuideDialog.xml") - beforeClose, Is.EqualTo(1), "Close() writes QuestGuideDialog.xml once");
        Assert.That(pages[1001], Is.EqualTo(1), "Close() still records the per-character page");
        Assert.That(folder.Read("QuestGuideDialog.xml"), Does.Contain("page=\"1\""));

        // HUD teardown: SavePageIndex(persist: false) updates per-character store without writing; SaveTransform owns the one write.
        var q2 = new QuestGuideController
        {
            Table = t,
            State = s,
            Missions = m,
            FieldId = 100,
            CharacterId = () => 1001,
            SavedPages = pages,
            RememberState = true,
        };
        var h2 = Open(q2, folder);
        h2.Set(h2.Entity, "m_pageIndex", 2);
        int beforeExit = folder.WritesOf("QuestGuideDialog.xml");
        q2.SavePageIndex(persist: false);
        Assert.That(folder.WritesOf("QuestGuideDialog.xml") - beforeExit, Is.EqualTo(0), "SavePageIndex(persist: false) does not write disk");
        Assert.That(pages[1001], Is.EqualTo(2));
        q2.SaveTransform();
        Assert.That(folder.WritesOf("QuestGuideDialog.xml") - beforeExit, Is.EqualTo(1), "HUD exit writes QuestGuideDialog.xml once");
        Assert.That(folder.Read("QuestGuideDialog.xml"), Does.Contain("page=\"2\""));
    }

    static string FindRepoRoot()
    {
        for (var d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "MS2Godot.sln"))) return d.FullName;
        throw new DirectoryNotFoundException("MS2Godot.sln not found above " + TestContext.CurrentContext.TestDirectory);
    }
}
