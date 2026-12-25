using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The skill window (uiskillbooktreedialog_jobchange01) run by its own ActionScript with UISkillBookTreeDialog's C++
/// side, for a level 1 archer as in the capture (needs MS2_DATA).</summary>
[DataFixture]
public partial class SkillBookTreeTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    // one read of the tables per set: a new GameTables re-reads every skill file (9915 on GMS2) in each test
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    // every movie a test opens: an AS3 error in any of them fails the test (TearDown), except the one the client's own movie
    // raises on a press of a learnt skill's slot (see DraggingALearntSkillOutRaisesOneStackOverflowAndStillStartsTheDrag)
    [ThreadStatic] static List<Runtime> opened;

    [SetUp]
    public void ForgetOpenedMovies() => opened = new List<Runtime>();

    [TearDown]
    public void NoUnexpectedAs3Errors()
    {
        var all = (opened ?? new List<Runtime>()).SelectMany(r => r.Errors).ToList();
        opened = null;
        var unexpected = all.Where(e => !IsSlotPressOverflow(e)).ToList();
        Assert.That(unexpected, Is.Empty, "AS3 errors during the test");
    }

    /// <summary>Error #1023 raised on the slot press recursion: the skill slot's handleMousePress re-dispatches a bubbling
    /// MOUSE_DOWN on its own slot, so the call chain is the SkillSlot press listener repeated up to the VM's frame limit.</summary>
    static bool IsSlotPressOverflow(string error) =>
        error.Contains("Error #1023") && error.Contains("SkillSlot/handleMousePress < scaleform.ms2.controls.dialog.SkillBookTree.SkillSlot/handleMousePress");

    static (Runtime Rt, Ms2.Avm2.Flash.Player Player) OpenMovie(MovieSource movies, string key, Action<Runtime> setup)
    {
        var r = movies.Open(key, setup);
        opened?.Add(r.Rt);
        return r;
    }

    static Func<Ms2.Net.Wire.IOutPacket, bool> Sink(List<Ms2.Net.Wire.IOutPacket> sent) => pk => { sent.Add(pk); return true; };

    static PackSet Packs()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        return packs;
    }

    static GameTables Tables() { Packs(); return tables; }

    /// <summary>The GMS2 data set (MS2_GMS2_DATA, the running set of a GMS2-only test) and its movies.</summary>
    static (PackSet, MovieSource) Gms2()
    {
        Assert.That(DataSets.Name, Is.EqualTo("gms2"));
        var p = Packs();
        return (p, src);
    }

    internal static (UiHost, SkillBookTreeController, int Requests) Load() => Load(Packs(), src);

    static (UiHost, SkillBookTreeController, int Requests) Load(PackSet packs, MovieSource src, bool? jobChange01 = null)
    {
        var model = new UiModel(Tables()) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        model.Player.Level = 1;
        var t = model.Tables.Skills;
        var jobs = new JobSystem(t);
        // a new archer's book: the skills learnt with the rank learnt at level 1
        jobs.Read(1, 50, t.Jobs.GetJobData(50).Skills.Select(r => new BookSkill((int)r.SkillId, 1, false, r.IsLearn, false)));
        var c = new SkillBookTreeController { JobChange01 = jobChange01 ?? model.IsFeatureEnabled(0xca), Jobs = jobs };
        c.SkillTooltip = (d, id, lv) => new AsTooltip { ["tooltip"] = "export_common_tooltip_kindsSkill", ["skillID"] = id, ["level"] = lv };
        int requests = 0;
        c.RequestTree += () => requests++;
        var (rt, p) = OpenMovie(src, c.Movie, r => r.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
        return (h, c, requests);
    }

    /// <summary>The quick slot bar (MainPlayerInfoController) on the same model, with an empty server key table.</summary>
    static (UiHost, MainPlayerInfoController, List<Ms2.Net.Wire.IOutPacket> Sent, ServerKeyTable Keys) QuickSlotBar(UiModel m)
    {
        var t = new ServerKeyTable();
        t.Apply(new ByteReader(ServerKeyTable.Write(0, false, Array.Empty<KeyBinding>(), 0,
            new IReadOnlyList<(int, QuickSlotEntry)>[] { Array.Empty<(int, QuickSlotEntry)>() })));
        m.Keys = new KeyTable(Packs(), "en"); m.ServerKeys = t; m.Keys.Apply(t);
        var bar = new MainPlayerInfoController();
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        bar.Send = sent.Add;
        var (rt, p) = OpenMovie(src, bar.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, bar, m);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        return (h, bar, sent, t);
    }

    internal static SkillBookTreePacket NoTabs() => SkillBookTreePacket.Read(new ByteReader(SkillBookTreePacket.WriteTabs(1, 0, Array.Empty<SkillTreeTab>())));

    [Test]
    [GameData]
    public void TheWindowWaitsForTheTabsThenShowsTheRankOneTree()
    {
        var (h, c, requests) = Load();
        Assert.That(c.Movie, Is.EqualTo("uiskillbooktreedialog_jobchange01"));
        Assert.That(requests, Is.EqualTo(1), "RequestSkillBookTree on load");
        Assert.That(Rt.ToBoolean(h.Get(h.Entity, "visible")), Is.False, "hidden until the tab packet");

        c.OnSkillBookTree(NoTabs());
        Assert.That(Rt.ToBoolean(h.Get(h.Entity, "visible")), Is.True);
        Assert.That(c.Tabs.Count, Is.EqualTo(1));
        Assert.That(c.Tabs[0].Name, DataSets.Name == "cms2" ? Does.EndWith("1") : Is.EqualTo("Build 1"));

        var tree = h.Child("m_treeSkills");
        int n = (int)Rt.ToNumber(h.Get(tree, "numChildren"));
        var skills = Enumerable.Range(0, n).Select(i => h.Invoke(tree, "getChildAt", i)).ToList();
        var byId = skills.ToDictionary(s => (uint)Rt.ToNumber(h.Get(s, "m_skillID")));
        TestContext.WriteLine(string.Join(", ", byId.Keys));
        // the rank 1 tree of job.xml group 50: 17 skills (the capture's 3 + 1 + 4 + 3 + 3 + 3)
        Assert.That(n, Is.EqualTo(17));
        string Level(uint id) => Rt.ToString(h.Get(h.Get(byId[id], "m_currentLevel"), "textField") is AsObject tf ? h.Get(tf, "htmlText") : null);
        TestContext.WriteLine($"{Level(10500001)} {Level(10500111)} {Level(10500041)}");
        Assert.That(Level(10500001), Does.Contain("1/10"));
        Assert.That(Level(10500111), Does.Contain("1/1"));
        Assert.That(Level(10500041), Does.Contain("0/10"));
        // placement: x * 180, y * 128 (setSkill)
        Assert.That((Rt.ToNumber(h.Get(byId[10500151], "x")), Rt.ToNumber(h.Get(byId[10500021], "y"))), Is.EqualTo((540.0, 256.0)));
        // the locked skill's slot is disabled, the learnt one not
        var slot41 = h.Get(byId[10500041], "m_skillSlot");
        Assert.That(Rt.ToBoolean(h.Get(slot41, "m_disabled")), Is.True);
        Assert.That(Rt.ToBoolean(h.Get(h.Get(byId[10500001], "m_skillSlot"), "m_disabled")), Is.False);

        // 0 points at level 1
        Assert.That(Rt.ToString(h.Get(h.Get(h.Child("m_point"), "textField"), "text")), Is.EqualTo("0"));
        Assert.That(Rt.ToBoolean(h.Get(h.Child("m_applySkill"), "enabled")), Is.False);
        Assert.That(Rt.ToBoolean(h.Get(h.Child("m_autoDistribute"), "enabled")), Is.False);

        // the slot binding of Arrow Stream
        var names = c.GetBagSlotBindings(SkillBookTreeController.BagName).ToList();
        Assert.That(names.Count, Is.GreaterThanOrEqualTo(17));
        var bound = names.Select(nm => (nm, h.ToAs(c.GetBinding(nm)))).ToList();
        Assert.That(bound.Any(b => b.Item2 is AsObject o && Rt.ToString(h.Get(o, "iconPath")).EndsWith("10500001.png")), Is.True);

        // the tooltip request reaches the skill tooltip at the shown level
        var tip = c.GetUserData("getTooltipFromSkillID", new object[] { 10500001u });
        Assert.That((tip["skillID"], tip["level"]), Is.EqualTo(((object)10500001u, (object)1)));
        Assert.That(c.GetUserData("getTooltipFromPrevLevel", new object[] { 10500001u }), Is.Null);
        Assert.That(c.GetUserData("getTooltipFromNextLevel", new object[] { 10500001u })["tooltipAlign"], Is.EqualTo(7));
    }

    /// <summary>
    /// The GMS2 data's level 1 archer: the requirements come from the skill files (skill/&lt;nn&gt;/&lt;id&gt;.xml &lt;upgrade&gt;), so
    /// IsDisabled (CheckRequirements) locks the skills whose level 1 needs a player level or other skills (10500041: level 10;
    /// 10500021: level 16, 10500001 3 and 10500011 3), and not the ones learnt with the rank. The old reader had no requirement
    /// on GMS2, so every slot was open.
    /// </summary>
    [Test]
    [GameData("gms2")]
    public void TheGms2TreeLocksTheGatedSkillsOfALevelOneArcher()
    {
        var (p, s) = Gms2();
        var (h, c, _) = Load(p, s);
        c.OnSkillBookTree(NoTabs());
        var tree = h.Child("m_treeSkills");
        int n = (int)Rt.ToNumber(h.Get(tree, "numChildren"));
        var byId = Enumerable.Range(0, n).Select(i => h.Invoke(tree, "getChildAt", i)).ToDictionary(x => (uint)Rt.ToNumber(h.Get(x, "m_skillID")));
        bool Disabled(uint id) => Rt.ToBoolean(h.Get(h.Get(byId[id], "m_skillSlot"), "m_disabled"));
        var job = c.Jobs.Job;
        int locked = 0, gated = 0;
        foreach (var (id, _) in byId)
        {
            var row = job.FindSkill(id);
            // unmet at level 1: a player level above 1, a required skill not learnt at its level, a quest (none rewarded)
            bool needs = row != null && (row.GetRequireLevel(1) > 1 || row.RequireQuestId != 0 || row.RequireSkillIds.Select((r, i) =>
                c.Jobs.FindSkill(r) is not { Learned: true } have || have.Level < row.RequireSkillLevel(i)).Any(x => x));
            if (needs) gated++;
            if (Disabled(id)) locked++;
            Assert.That(Disabled(id), Is.EqualTo(needs), $"{id}");
        }
        TestContext.WriteLine($"{n} skills in the tree, {gated} gated, {locked} locked");
        Assert.That((Disabled(10500041), Disabled(10500021), Disabled(10500001)), Is.EqualTo((true, true, false)));
        Assert.That(gated, Is.GreaterThan(5));
    }

    [Test]
    [GameData]
    public void ThePointTooltipCountsTheLevelAndSourcePoints()
    {
        var (h, c, _) = Load();
        h.Model.Player.Level = 20;
        c.Points.Apply(SkillPointPacket.Read(new ByteReader(SkillPointPacket.Write(0, new (int, IEnumerable<(int, int)>)[] { (2, new[] { (1, 2) }) }, 0))));
        c.OnSkillBookTree(NoTabs());
        Assert.That(Rt.ToString(h.Get(h.Get(h.Child("m_point"), "textField"), "text")), Is.EqualTo("13"));
        var t = c.PointTooltip();
        TestContext.WriteLine(t["text"]);
        Assert.That(t["tooltip"], Is.EqualTo("export_common_tooltip_tooltipText"));
        Assert.That((string)t["text"], Does.Contain("13"));
    }
    [Test]
    [GameData]
    public void TheOpenWindowFollowsLevelPointsAndJobEvents()
    {
        var (h, c, _) = Load();
        c.OnSkillBookTree(NoTabs());
        string Point() => Rt.ToString(h.Get(h.Get(h.Child("m_point"), "textField"), "text"));
        Assert.That(Point(), Is.EqualTo("0"));
        // vfunc_oa0_9: level 20 gives 11 rank 1 points
        h.Model.Player.Level = 20;
        c.OnLevelChanged(20);
        Assert.That((Point(), c.Simulator.GetRemainPoints(1)), Is.EqualTo(("11", 11)));
        // vfunc_oa0_28: 2 more rank 1 points from a source
        c.Points.Apply(SkillPointPacket.Read(new ByteReader(SkillPointPacket.Write(0, new (int, IEnumerable<(int, int)>)[] { (2, new[] { (1, 2) }) }, 0))));
        c.OnSkillPointsChanged();
        Assert.That(Point(), Is.EqualTo("13"));
        // vfunc_oa0_7: a job change closes the window
        c.OnJobChanged();
        for (int i = 0; i < 60 && !c.IsClosed; i++) h.Player.Tick();
        Assert.That((c.IsClosed, c.Simulator), Is.EqualTo((true, (SkillPointSimulator)null)));
    }
    /// <summary>OnJob (scenestategame.cpp:7456-7513): modes 0, 2 and 7 close the open window (status 4); mode 1, the level-up book,
    /// sends no status, so the window stays open and its job system takes the new book.</summary>
    [Test, GameData]
    public void JobModeOneKeepsTheWindowOpenAndRereadsTheBookWhileZeroTwoAndSevenClose()
    {
        var book = new SkillBook { Rank = 1, JobGroup = 50, Skills = new[] { new BookSkill(10500041, 3, false, true, false) } };
        var (h, c, _) = Load();
        c.OnSkillBookTree(NoTabs());
        Assert.That(c.Jobs.FindSkill(10500041)?.Level ?? 0, Is.Not.EqualTo(3));
        c.OnJob(1, book);
        for (int i = 0; i < 10; i++) h.Player.Tick();
        Assert.That(c.IsClosed, Is.False, "mode 1 sends no status event");
        Assert.That(c.Simulator, Is.Not.Null);
        Assert.That(c.Jobs.FindSkill(10500041)?.Level, Is.EqualTo(3), "the book of the level up is read");
        foreach (int mode in new[] { 0, 2, 7 })
        {
            var (h2, c2, _) = Load();
            c2.OnSkillBookTree(NoTabs());
            c2.OnJob(mode, book);
            for (int i = 0; i < 60 && !c2.IsClosed; i++) h2.Player.Tick();
            Assert.That(c2.IsClosed, Is.True, "mode " + mode);
        }
    }

    /// <summary>
    /// A user click on the Save Skills button (m_applySkill). RefreshPoints (@0x140ecc2e0, :1485) disables it while the preview
    /// is unchanged; the CLIK Button's enabled setter then turns mouseEnabled and mouseChildren off, so the client's mouse
    /// walk (sfr_gfx_06d.cpp:371-380) never reaches its click listener: no onApplySkill, nothing sent, no sound, no chat line.
    /// Once a point is spent the button is enabled and the same click applies.
    /// </summary>
    [Test, GameData]
    public void AClickOnTheDisabledSaveSkillsButtonDoesNothing()
    {
        var (h, c, _) = Load();
        h.Model.Player.Level = 20;
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var sounds = new List<string>();
        var lines = new List<(string, int)>();
        c.Send = Sink(sent);
        c.Sound += sounds.Add;
        c.ChatLine += (t, k) => lines.Add((t, k));
        c.OnSkillBookTree(NoTabs());
        c.OnLevelChanged(20);
        var p = h.Player;
        // the centred window's bottom row is below a 720 stage: moved up, as by its title bar
        h.Set(h.Entity, "y", Rt.ToNumber(h.Get(h.Entity, "y")) - 200);
        var apply = (AsDisplayObject)h.Child("m_applySkill");
        Assert.That(Rt.ToBoolean(h.Get(apply, "enabled")), Is.False, "nothing to save");
        var b = apply.GetBounds(null);
        double x = b.X + b.W / 2, y = b.Y + b.H / 2;
        Assert.That(x > 0 && x < p.StageW && y > 0 && y < p.StageH, Is.True, $"the button is on the stage: {b.X} {b.Y} {b.W} {b.H}");
        void Click() { p.MouseMove(x, y); p.MouseButton(true); p.MouseButton(false); for (int i = 0; i < 3; i++) p.Tick(); }

        h.Calls.Clear();
        Click();
        Assert.That(h.Calls, Does.Not.Contain("onApplySkill"));
        Assert.That(sent, Is.Empty);
        Assert.That(sounds, Is.Empty);
        Assert.That(lines, Is.Empty);

        Assert.That(c.OnCallback("onSkillPointUp", new object[] { 10500041u }), Is.True);
        Assert.That(Rt.ToBoolean(h.Get(apply, "enabled")), Is.True, "a spent point enables it");
        Click();
        Assert.That(h.Calls.Count(n => n == "onApplySkill"), Is.EqualTo(1));
        Assert.That(sent.Select(s => s.Op), Is.EqualTo(new[] { Ms2.Net.Outbound.RequestSkillBookTree, Ms2.Net.Outbound.Job }));
        Assert.That(lines, Has.Count.EqualTo(1));
    }

    [Test]
    [GameData]
    public void ApplySendsTheTabsThenTheMergedSkillsAndWaitsForTheAnswer()
    {
        var (h, c, _) = Load();
        h.Model.Player.Level = 20;
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var sounds = new List<string>();
        var lines = new List<(string, int)>();
        c.Send = Sink(sent);
        c.Sound += sounds.Add;
        c.ChatLine += (t, k) => lines.Add((t, k));
        c.OnSkillBookTree(NoTabs());
        c.OnLevelChanged(20);
        Assert.That(c.OnCallback("onSkillPointUp", new object[] { 10500041u }), Is.True);
        Assert.That(c.OnCallback("onApplySkill", Array.Empty<object>()), Is.True);
        // RequestTree (RequestSkillBookTree mode 1), then Job mode 9 with the merged skills
        Assert.That(sent.Select(x => x.Op), Is.EqualTo(new[] { Ms2.Net.Outbound.RequestSkillBookTree, Ms2.Net.Outbound.Job }));
        var save = (SkillBookTreeSave)sent[0];
        Assert.That(save.Tabs.Single().Slots, Does.Contain((10500041, 1)));
        var job = (JobSkillsRequest)sent[1];
        Assert.That(job.Mode, Is.EqualTo(9));
        Assert.That(job.Skills, Does.Contain((10500041, 1, true)));
        Assert.That(c.WaitServer, Is.True);
        Assert.That(sounds, Is.EqualTo(new[] { "System_Skillbook_Skill_Fixed_01" }));
        Assert.That(lines.Single().Item2, Is.EqualTo(0x14));
        // the answer is awaited: a second apply and a +/- send nothing and change nothing
        sent.Clear();
        Assert.That(c.OnCallback("onApplySkill", Array.Empty<object>()), Is.False);
        Assert.That(c.OnCallback("onSkillPointUp", new object[] { 10500041u }), Is.False);
        Assert.That(sent, Is.Empty);
        c.RefreshSlotsIfShown();
        Assert.That(c.WaitServer, Is.False);
        // the close clears the wait too
        c.OnCallback("onApplySkill", Array.Empty<object>());
        c.OnJobChanged();
        Assert.That(c.WaitServer, Is.False);
    }

    [Test]
    [GameData]
    public void ApplyInBattleOrWithAFieldLimitShowsItsBoxAndSendsNothing()
    {
        var (h, c, _) = Load();
        h.Model.Player.Level = 20;
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var boxes = new List<MessageBoxData>();
        c.Send = Sink(sent);
        c.ShowBox = boxes.Add;
        c.OnSkillBookTree(NoTabs());
        c.OnLevelChanged(20);
        c.OnCallback("onSkillPointUp", new object[] { 10500041u });
        c.InBattle = () => true;
        c.OnCallback("onApplySkill", Array.Empty<object>());
        c.InBattle = () => false;
        c.FieldLimitsSkillSet = () => true;
        c.OnCallback("onApplySkill", Array.Empty<object>());
        Assert.That(sent, Is.Empty);
        Assert.That(boxes.Count, Is.EqualTo(2));
        Assert.That(boxes[0].Msg, Is.Not.EqualTo(boxes[1].Msg));
        Assert.That(c.WaitServer, Is.False);
    }

    [Test]
    [GameData]
    public void TheJobSystemFeedsTheCooldownTablesLevelCooldownEvenWhenItArrivesLate()
    {
        var model = new UiModel(Tables());
        var t = model.Tables.Skills;
        JobSystem jobs = null;
        var cool = new SkillCooltimes(t.GetSkillData);
        cool.UseJobSystem(() => jobs);                        // wired with the table, before any window and before the book
        uint id = t.Jobs.GetJobData(50).Skills.First(r => !r.IsLearn).SkillId;
        Assert.That(cool.LevelCooldown(id), Is.Null);
        jobs = new JobSystem(t);
        jobs.Read(1, 50, t.Jobs.GetJobData(50).Skills.Select(r => new BookSkill((int)r.SkillId, 1, false, true, false)));
        Assert.That(cool.LevelCooldown(id), Is.EqualTo(jobs.LevelData(id)?.Cooldown));
        Assert.That(jobs.LevelData(id), Is.Not.Null);
    }

    [Test]
    [GameData]
    public void ResetAsksFirstThenSendsTheRankAndWaitsForTheAnswer()
    {
        var (h, c, _) = Load();
        h.Model.Player.Level = 20;
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var boxes = new List<MessageBoxData>();
        var lines = new List<(string, int)>();
        c.Send = Sink(sent);
        c.ShowBox = boxes.Add;
        c.ChatLine += (t, k) => lines.Add((t, k));
        c.OnSkillBookTree(NoTabs());
        c.OnLevelChanged(20);
        // nothing pending: PromptReset returns before any box
        Assert.That(c.OnCallback("onResetSkill", Array.Empty<object>()), Is.True);
        Assert.That(boxes, Is.Empty);
        c.OnCallback("onSkillPointUp", new object[] { 10500041u });
        Assert.That(c.OnCallback("onResetSkill", Array.Empty<object>()), Is.True);
        Assert.That(boxes.Count, Is.EqualTo(1));
        Assert.That(sent, Is.Empty);                       // nothing is sent before the answer
        // cancel: nothing sent
        boxes[0].Callback(1, boxes[0]);
        Assert.That(sent, Is.Empty);
        Assert.That(boxes[0].Callback(0, boxes[0]), Is.True);
        Assert.That(sent.Select(x => x.Op), Is.EqualTo(new[] { Ms2.Net.Outbound.RequestSkillBookTree, Ms2.Net.Outbound.Job }));
        Assert.That(((JobResetRequest)sent[1]).Rank, Is.EqualTo(0));
        Assert.That(((SkillBookTreeSave)sent[0]).Tabs.Single().Slots, Is.Empty);
        Assert.That(c.WaitServer, Is.True);
        Assert.That(lines.Single().Item2, Is.EqualTo(0x14));
        // the answer is awaited
        boxes.Clear();
        Assert.That(c.OnCallback("onResetSkill", Array.Empty<object>()), Is.False);
        Assert.That(boxes, Is.Empty);
        c.RefreshSlotsIfShown();
        Assert.That(c.WaitServer, Is.False);
    }

    /// <summary>PromptReset: the Korean client asks for the ranks from rank 1 on, the global one (0x1407fb9d0) only from the second.</summary>
    [TestCase(false, 1, true)] [TestCase(true, 1, false)] [TestCase(true, 2, true)]
    [GameData]
    public void AGlobalResetAsksForTheRankOnlyWhenThereAreTwo(bool gms2, int rank, bool asks)
    {
        var (h, c, _) = Load();
        c.JobChange01 = true;
        c.IsGms2 = gms2;
        h.Model.Player.Level = 20;
        var boxes = new List<MessageBoxData>();
        c.ShowBox = boxes.Add;
        c.OnSkillBookTree(NoTabs());
        c.OnLevelChanged(20);
        c.OnCallback("onSkillPointUp", new object[] { 10500041u });
        c.Jobs.Read(rank, 50, h.Model.Tables.Skills.Jobs.GetJobData(50).Skills.Select(r => new BookSkill((int)r.SkillId, 1, false, r.IsLearn, false)));
        Assert.That(c.OnCallback("onResetSkill", Array.Empty<object>()), Is.True);
        Assert.That(boxes.Single().MustCheck, Is.EqualTo(asks));
    }

    /// <summary>A table with, for the book's job group, one preset for any sub job and one for a sub job the player has not.</summary>
    static AutoDistributeTable PresetTable(int group) => AutoDistributeTable.Load(Packs(), System.Xml.Linq.XDocument.Parse(
        $"<ms2><job code=\"{group}\">" +
        "<type name=\"s_a\" tooltip=\"s_a_tip\" subJobCode=\"0\"><skill id=\"10500041\" point=\"3\"/><skill id=\"10500001\" point=\"5\"/></type>" +
        "<type name=\"s_b\" tooltip=\"\" subJobCode=\"999\"><skill id=\"10500041\" point=\"1\"/></type></job></ms2>"));

    [Test]
    [GameData]
    public void AutoDistributeTableOfTheRealDataIsPerSubJob()
    {
        var t = AutoDistributeTable.Load(Packs());
        // job.xml group 10 has presets for sub job 101 only (types carry subJobCode); another sub job gets none
        Assert.That(t.HasPresets(10), Is.True);
        Assert.That(t.For(10, 101)!.Count, Is.GreaterThan(0));
        Assert.That(t.For(10, 101)!.All(p => p.SubJob == 101 && p.SkillIds.Count == p.SkillPoints.Count && p.SkillIds.Count > 0), Is.True);
        Assert.That(t.For(10, 0), Is.Empty);
        Assert.That(t.For(-5, 0), Is.Null);
    }

    [Test]
    [GameData]
    public void AutoDistributeTableIsParsedOncePerPackSet()
    {
        // the skill window loads it at every open (perfgate open.skill.repeat.main_bytes)
        var packs = Packs();
        Assert.That(AutoDistributeTable.Load(packs), Is.SameAs(AutoDistributeTable.Load(packs)));
    }

    [Test]
    [GameData]
    public void AutoDistributeOpensTheDialogWithTheSubJobsPresetsAndWaitsForTheServer()
    {
        var (h, c, _) = Load();
        h.Model.Player.Level = 20;
        c.Send = _ => true;
        c.AutoTable = PresetTable(c.Jobs.JobGroupId);
        IReadOnlyList<AutoDistributePreset> opened = null;
        c.OpenAutoDistribute = p => opened = p;
        c.OnSkillBookTree(NoTabs());
        c.OnLevelChanged(20);
        Assert.That(c.OnCallback("onAutoDistribute", Array.Empty<object>()), Is.True);
        Assert.That(opened!.Select(p => p.Name), Is.EqualTo(new[] { "s_a" }), "the preset of another sub job is left out");
        // FUN_1419246f0 (uidialog.cpp:455): with the dialog open (not vfunc_55) the button closes it and fills no names
        opened = null;
        int closes = 0;
        c.AutoDistributeClosed = () => false;
        c.CloseAutoDistribute = () => closes++;
        Assert.That(c.OnCallback("onAutoDistribute", Array.Empty<object>()), Is.True);
        Assert.That(opened, Is.Null, "an open dialog is not refilled");
        Assert.That(closes, Is.EqualTo(1));
        c.AutoDistributeClosed = () => true;
        // no presets for the job group: nothing opens
        opened = null;
        c.AutoTable = AutoDistributeTable.Empty;
        c.OnCallback("onAutoDistribute", Array.Empty<object>());
        Assert.That(opened, Is.Null);
        // a request is out: the button waits
        c.AutoTable = PresetTable(c.Jobs.JobGroupId);
        c.OnCallback("onSkillPointUp", new object[] { 10500041u });
        c.OnCallback("onApplySkill", Array.Empty<object>());
        Assert.That(c.WaitServer, Is.True);
        Assert.That(c.OnCallback("onAutoDistribute", Array.Empty<object>()), Is.False);
        Assert.That(opened, Is.Null);
    }

    [Test]
    [GameData]
    public void ApplyDistributeSpendsThePresetAndSendsTheConfirmedJobOnTheTabInUse()
    {
        var (h, c, _) = Load();
        h.Model.Player.Level = 20;
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var lines = new List<(string, int)>();
        c.Send = Sink(sent);
        c.ChatLine += (t, k) => lines.Add((t, k));
        c.AutoTable = PresetTable(c.Jobs.JobGroupId);
        c.OnSkillBookTree(NoTabs());
        c.OnLevelChanged(20);
        c.ApplyDistribute(5);                               // past the list: nothing
        Assert.That(sent, Is.Empty);
        c.ApplyDistribute(0);
        Assert.That(sent.Select(x => x.Op), Is.EqualTo(new[] { Ms2.Net.Outbound.RequestSkillBookTree, Ms2.Net.Outbound.Job }));
        var job = (JobSkillsRequest)sent[1];
        Assert.That(job.Mode, Is.EqualTo(0xb));
        Assert.That(job.Skills.Single(k => k.SkillId == 10500041).Level, Is.GreaterThan(0), "the preset's first skill took points");
        Assert.That(((SkillBookTreeSave)sent[0]).Tabs.Single().Slots.Any(), Is.True);
        Assert.That(c.WaitServer, Is.True);
        Assert.That(lines.Single().Item2, Is.EqualTo(0x14));
    }

    [Test]
    [GameData]
    public void TheAutoDistributeWindowShowsThePresetsAsksAndApplies()
    {
        var model = new UiModel(Tables()) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f), HasLocalPlayer = true };
        var presets = new[]
        {
            new AutoDistributePreset("s_skillbook_auto_distribute_kngiht_type_a_jobChange01", "s_skillbook_auto_distribute_kngiht_type_a_guide_jobChange01", 0, new uint[] { 1 }, new uint[] { 1 }),
            new AutoDistributePreset("s_skillbook_auto_distribute_kngiht_type_b_jobChange01", "", 0, new uint[] { 1 }, new uint[] { 1 }),
        };
        var applied = new List<int>();
        var boxes = new List<MessageBoxData>();
        bool treeClosed = false;
        var c = new SkillBookAutoDistributeController { Presets = presets, ApplyDistribute = applied.Add, ShowBox = boxes.Add, TreeClosed = () => treeClosed };
        var (rt, p) = OpenMovie(src, c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That(Rt.ToBoolean(h.Get(h.Child("m_distribute1"), "visible")), Is.True);
        Assert.That(Rt.ToBoolean(h.Get(h.Child("m_distribute2"), "visible")), Is.True);
        Assert.That(Rt.ToBoolean(h.Get(h.Child("m_distribute3"), "visible")), Is.False, "no third preset");
        Assert.That(Rt.ToString(h.Get(h.Child("m_distribute1"), "label")), Is.Not.Empty);
        Assert.That(Rt.ToNumber(h.Get(h.Child("m_bg"), "height")), Is.EqualTo(2 * 0x2a + 0x41));
        // a click on the second button (onDistribute, 2) asks; the preset is applied only after the yes
        Assert.That(c.OnCallback("onDistribute", new object[] { 2 }), Is.True);
        Assert.That(boxes.Count, Is.EqualTo(1));
        Assert.That(applied, Is.Empty);
        boxes[0].Callback(1, boxes[0]);
        Assert.That(applied, Is.Empty);
        Assert.That(c.IsClosed, Is.False);
        boxes[0].Callback(0, boxes[0]);
        Assert.That(applied, Is.EqualTo(new[] { 1 }));
        for (int i = 0; i < 60; i++) p.Tick();             // the close tween
        Assert.That(c.IsClosed, Is.True);
        // a button with no preset asks nothing
        boxes.Clear();
        c.OnCallback("onDistribute", new object[] { 3 });
        Assert.That(boxes, Is.Empty);
    }

    /// <summary>OnMessage @0x140ec4660 (uiskillbookautodistributedialog.cpp:236-237): the yes applies only while the skill window
    /// is there and not closed (UIDialog::vfunc_55, m_68 &amp;&amp; m_c0 == 2); the window closes either way.</summary>
    [Test]
    [GameData]
    public void TheAutoDistributeYesAppliesOnlyWhileTheSkillWindowIsOpen()
    {
        var model = new UiModel(Tables()) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f), HasLocalPlayer = true };
        var presets = new[] { new AutoDistributePreset("s_skillbook_auto_distribute_kngiht_type_a_jobChange01", "", 0, new uint[] { 1 }, new uint[] { 1 }) };
        foreach (bool? closed in new bool?[] { true, null, false })
        {
            var applied = new List<int>();
            var boxes = new List<MessageBoxData>();
            var c = new SkillBookAutoDistributeController { Presets = presets, ApplyDistribute = applied.Add, ShowBox = boxes.Add };
            if (closed is { } v) c.TreeClosed = () => v;
            var (rt, p) = OpenMovie(src, c.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            var h = new UiHost(p, c, model);
            Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
            c.OnCallback("onDistribute", new object[] { 1 });
            boxes.Single().Callback(0, boxes[0]);
            Assert.That(applied, closed == false ? Is.EqualTo(new[] { 0 }) : Is.Empty, $"skill window closed={closed?.ToString() ?? "none"}");
            for (int i = 0; i < 60; i++) p.Tick();
            Assert.That(c.IsClosed, Is.True, "the window closes either way");
        }
    }

    [Test]
    [GameData]
    public void ResetInBattleShowsItsBoxAndAsksNothing()
    {
        var (h, c, _) = Load();
        h.Model.Player.Level = 20;
        var boxes = new List<MessageBoxData>();
        c.Send = _ => true;
        c.ShowBox = boxes.Add;
        c.OnSkillBookTree(NoTabs());
        c.OnLevelChanged(20);
        c.OnCallback("onSkillPointUp", new object[] { 10500041u });
        c.InBattle = () => true;
        c.OnCallback("onResetSkill", Array.Empty<object>());
        Assert.That(boxes.Count, Is.EqualTo(1));
        Assert.That(boxes[0].Callback, Is.Null);
    }

    [Test]
    public void ResetWritesTheClientsPacketLayout()
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        new JobResetRequest(2).Write(w);
        Assert.That(w.Buffer.AsSpan(0, w.Length).ToArray(), Is.EqualTo(new byte[] { 10, 2, 0, 0, 0 }));
    }

    [Test]
    public void ApplyWritesTheClientsPacketLayouts()
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        new JobSkillsRequest(9, new[] { (10500001, 2, true) }).Write(w);
        Assert.That(w.Buffer.AsSpan(0, w.Length).ToArray(), Is.EqualTo(new byte[] { 9, 1, 0, 0, 0, 0xA1, 0x37, 0xA0, 0, 2, 0, 1 }));
        w = new Maple2.PacketLib.Tools.ByteWriter();
        new SkillBookTreeSave(5, 6, 1, new[] { new SkillTreeTab(5, "A", new[] { (7, 2) }) }).Write(w);
        var r = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
        Assert.That((r.ReadByte(), r.ReadLong(), r.ReadLong(), r.ReadInt(), r.ReadInt()), Is.EqualTo(((byte)1, 5L, 6L, 1, 1)));
        Assert.That(SkillTreeTab.Read(r), Is.EqualTo(new SkillTreeTab(5, "A", new[] { (7, 2) })).Using<SkillTreeTab>((a, b) => a.Id == b.Id && a.Name == b.Name && a.Slots.SequenceEqual(b.Slots)));
        Assert.That(Ms2.Net.Outbound.Job, Is.EqualTo((Ms2.Net.Outbound)0x25));
    }

    [Test]
    [GameData]
    public void ABagRightClickPutsAQuickSlotItemOnThePageWithItsUidByItsKind()
    {
        // InvenSlot::vfunc_14 case 7 (invenslot.cpp:960): FUN_141769320's skill; uid 0 for a consumable whose skill is not of
        // the item count kinds (FUN_1407e9ea0); FUN_14092fac0 on CKeyTable::FUN_140a700b0's page
        var (bh, _, _) = Load();
        var m = bh.Model;
        var (h, bar, sent, t) = QuickSlotBar(m);
        var item = Ms2.Ui.Items.Item.Create(m.Tables.Items, 20000021, 1);
        if (item == null || !item.Data.IsQuickSlotUsable) Assert.Ignore("no quick slot potion 20000021 in this data");
        item.Uid = 77;
        int skill = item.Data.SkillId;
        bool countKind = m.Tables.Skills.GetSkillData((uint)skill)?.IsItemCountKind == true;
        Assert.That(bar.QuickSlotsFull(), Is.False, "an empty page");
        Assert.That(bar.AddItemFromBag(item), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { new KeyTableAddQuickSlotRequest(0, new QuickSlotEntry(skill, 20000021, countKind ? 77 : 0)) }));
        var gear = Ms2.Ui.Items.Item.Create(m.Tables.Items, 13000001, 1);
        Assert.That(bar.AddItemFromBag(gear), Is.False, "not a quick slot item");
        Assert.That(sent, Has.Count.EqualTo(1));
    }

    /// <summary>The SkillSlot (m_skillSlot) of a skill's tree slot (skillbooktree_dialog_skill), or null.</summary>
    static object TreeSlot(UiHost h, uint id)
    {
        if (h.Child("m_treeSkills") is not { } tree) return null;
        int n = (int)Rt.ToNumber(h.Get(tree, "numChildren"));
        for (int i = 0; i < n; i++)
            if (h.Invoke(tree, "getChildAt", i) is { } s && (uint)Rt.ToNumber(h.Get(s, "m_skillID")) == id) return h.Get(s, "m_skillSlot");
        return null;
    }

    /// <summary>A right click on a display object: its "rightClick" mouse event (EventString.RIGHT_CLICK) dispatched.</summary>
    static void RightClick(UiHost h, object target) =>
        h.Player.Call(target, "dispatchEvent", new object[] { h.RT.GetClass("flash.events.MouseEvent").Construct("rightClick", true, false) });

    [Test]
    [GameData]
    public void ARightClickedBookSkillGoesOnTheQuickSlotPage()
    {
        // SkillSlot's rightClick listener onRegisterShortcutkey (added in its configUI): a learnt, enabled, unchanged, non-passive slot
        // calls OnRegisterShortcutkey (vfunc_28 :2192, no m_nWaitServer check), RegisterShortcut @0x140ec91c0 (:708):
        // FUN_14092fac0(skill, 0, 0, CKeyTable::FUN_140a700b0), KeyTable mode 4 on the page
        var (bh, book, _) = Load();
        var m = bh.Model;
        var (_, bar, sent, _) = QuickSlotBar(m);
        var notices = new List<int>();
        bar.Notice = notices.Add;
        book.RegisterShortcut = s => bar.AddSkillFromBook(s);
        Assert.That(book.OnCallback("OnRegisterShortcutkey", new object[] { 10500001.0 }), Is.False, "before the tab packet (m_n290)");
        book.OnSkillBookTree(NoTabs());

        RightClick(bh, TreeSlot(bh, 10500001));
        Assert.That(sent, Is.EqualTo(new[] { new KeyTableAddQuickSlotRequest(0, new QuickSlotEntry(10500001, 0, 0)) }));
        // not learnt (10500041 opens at level 10): the movie does not call
        Assert.That(TreeSlot(bh, 10500041), Is.Not.Null);
        RightClick(bh, TreeSlot(bh, 10500041));
        Assert.That(sent, Has.Count.EqualTo(1));
        // a passive skill reaching the C++ side: FUN_14092fac0's 0x9a7 notice and no send
        var passive = m.Tables.Skills.Jobs.GetJobData(50).Skills.Select(r => r.SkillId)
            .FirstOrDefault(id => m.Tables.Skills.GetSkillData(id) is { IsPassive: true });
        if (passive != 0)
        {
            Assert.That(book.OnCallback("OnRegisterShortcutkey", new object[] { (double)passive }), Is.True);
            Assert.That((notices.LastOrDefault(), sent.Count), Is.EqualTo((QuickSlotEdit.PassiveNotice, 1)));
        }
        // the window waiting for the server's answer to an apply still registers
        var jobSent = new List<Ms2.Net.Wire.IOutPacket>();
        book.Send = Sink(jobSent);
        m.Player.Level = 20;
        book.OnLevelChanged(20);
        book.OnCallback("onSkillPointUp", new object[] { 10500041u });
        book.OnCallback("onApplySkill", Array.Empty<object>());
        Assert.That(book.WaitServer, Is.True);
        Assert.That(book.OnCallback("OnRegisterShortcutkey", new object[] { 10500001.0 }), Is.True);
        Assert.That(sent, Has.Count.EqualTo(2));
    }

    [Test]
    [GameData]
    public void ABookSkillDroppedOnAQuickSlotIsSentAndKept()
    {
        // NotifyDragSlot::SlotDragEnd from a BookSlot to a SkillSlot: SkillSlot::vfunc_18 (skillslot.cpp:507) reads the book
        // slot's skill (BookSlot::FUN_140a366a0, bookslot.cpp:54) and puts it on the slot through FUN_14092f690, KeyTable mode 3
        var (bh, book, _) = Load();
        book.OnSkillBookTree(NoTabs());
        var m = bh.Model;
        var names = book.GetBagSlotBindings(SkillBookTreeController.BagName).ToList();
        Assert.That(book.IsDragSlot(names[0]), Is.True);
        Assert.That(book.IsDragSlot("m_treeSkills"), Is.False);
        Assert.That(book.BookSkillId("m_treeSkills"), Is.EqualTo(0u));
        string from = names.First(n => m.Tables.Skills.GetSkillData(book.BookSkillId(n)) is { IsPassive: false });
        int skill = (int)book.BookSkillId(from);
        var (h, bar, sent, t) = QuickSlotBar(m);

        bar.SlotDroppedOn(MainPlayerInfoController.SlotBag + ".22", from, book);     // a key bound slot: nothing
        Assert.That(sent, Is.Empty);
        bar.SlotDroppedOn(MainPlayerInfoController.SlotBag + ".3", from, book);
        Assert.That(sent.Select(s => s.Op), Is.EqualTo(new[] { Ms2.Net.Outbound.KeyTable }));
        Assert.That(sent[0], Is.EqualTo(new KeyTableSetQuickSlotRequest(0, skill, 0, 0, 3)));
        Assert.That(bar.ShownEntry(3), Is.EqualTo(new QuickSlotEntry(skill, 0, 0)));
        Assert.That(t.Entry(0, 3).IsEmpty, Is.True, "a book drop writes only the slot (skillslot.cpp, the BookSlot branch)");
        var slot3 = (AsObject)h.ToAs(bar.GetBinding(MainPlayerInfoController.SlotBag + ".3"));
        Assert.That(Rt.ToString(h.Get(slot3, "iconPath")), Is.EqualTo(m.Tables.Skills.GetSkillData((uint)skill).Icon));
    }

    /// <summary>The cooldown events reach the quick slot's movie: UIMainPlayerInfo vfunc_oa0_25 / 26 give each SkillSlot
    /// vfunc_23 / 24, which call NotifyCooldownStart / NotifyCooldownEnd (invenslot.cpp:493, :541) and the slot's AS onCooldownStart /
    /// onCooldownEnd, then queue the gray and recharge refresh.</summary>
    [Test]
    [GameData]
    public void TheCooldownEventsRunTheSlotsOnCooldownStartAndEnd()
    {
        var (bh, book, _) = Load();
        book.OnSkillBookTree(NoTabs());
        var m = bh.Model;
        var names = book.GetBagSlotBindings(SkillBookTreeController.BagName);
        string from = names.First(n => m.Tables.Skills.GetSkillData(book.BookSkillId(n)) is { IsPassive: false, Condition.UseCoolDownShowUI: true });
        uint skill = book.BookSkillId(from);
        var (h, bar, _, _) = QuickSlotBar(m);
        float left = 3f;
        bar.SlotWorld = () => new SlotWorld
        {
            Tables = m.Tables.Skills, ItemData = m.Tables.Items.Get, Level = 99, HasPc = true, IsRiding = true,   // riding: the level 1 row (invenslot.cpp:505)
            CooldownRemain = (_, _) => left,
        };
        bar.SlotDroppedOn(MainPlayerInfoController.SlotBag + ".3", from, book);
        var calls = new List<string>();
        void Count(string n) { if (n.Contains("onCooldown")) calls.Add(n); }
        Interp.OnCall += Count;
        try
        {
            ulong key = m.Tables.Skills.GetSkillData(skill).CooldownKey;
            bar.OnCooldownStarted(key);
            Assert.That(calls.Count(c => c.EndsWith("onCooldownStart", StringComparison.Ordinal)), Is.EqualTo(1), string.Join(",", calls));
            bar.OnCooldownStarted(key + (3ul << 40));
            Assert.That(calls.Count, Is.EqualTo(1), "another key: no slot takes it");
            left = 0;
            bar.OnCooldownEnded(key);
            Assert.That(calls.Count(c => c.EndsWith("onCooldownEnd", StringComparison.Ordinal)), Is.EqualTo(1), string.Join(",", calls));
        }
        finally { Interp.OnCall -= Count; }
    }

    /// <summary>The quick slot's cooldown text counts down on real time when frames are dropped. BaseSlot.onCooldownStart keeps
    /// getTimer(), and each flash.utils.Timer fire in updateCooldownData takes the real ms since the last one off the time left,
    /// then setCooldownRemainTime shows "N" + the seconds word, "0.x" under 1 s and "" under 0.01 s. getTimer is real ms
    /// (GetASTimerMs, sfr_gfx_01i.cpp:1169), so a slow client still clears the slot when the cooldown ends; counted in frames
    /// the text lagged ("1sec" long after the end, no "0.x" step).</summary>
    [Test]
    [GameData]
    public void TheQuickSlotCooldownCountsDownOnRealTimeWhenFramesAreDropped()
    {
        var (bh, book, _) = Load();
        book.OnSkillBookTree(NoTabs());
        var m = bh.Model;
        var names = book.GetBagSlotBindings(SkillBookTreeController.BagName);
        string from = names.First(n => m.Tables.Skills.GetSkillData(book.BookSkillId(n)) is { IsPassive: false, Condition.UseCoolDownShowUI: true });
        uint skill = book.BookSkillId(from);
        var (h, bar, _, _) = QuickSlotBar(m);
        bar.SlotWorld = () => new SlotWorld
        {
            Tables = m.Tables.Skills, ItemData = m.Tables.Items.Get, Level = 99, HasPc = true, IsRiding = true,
            CooldownRemain = (_, _) => 2f, CooldownTotal = _ => (2f, true),
        };
        bar.SlotDroppedOn(MainPlayerInfoController.SlotBag + ".3", from, book);
        var p = h.Player;
        double now = 0;
        p.Clock = () => now;                    // the real clock; the frames below run at a third of the movie's rate
        var slot = (AsObject)bar.SlotObject(3);
        string Text() => Rt.ToString(h.Get((AsObject)h.Get((AsObject)h.Get(slot, "m_cooldown"), "textField"), "text"));
        bar.OnCooldownStarted(m.Tables.Skills.GetSkillData(skill).CooldownKey);
        var seen = new List<(double Ms, string Text)> { (0, Text()) };
        while (now < 4000)
        {
            now += 100;                         // 100 ms pass per frame: two of every three ticks are dropped
            p.Tick();
            if (Text() != seen[^1].Text) seen.Add((now, Text()));
        }
        string steps = string.Join(", ", seen.Select(x => $"{x.Ms}:{x.Text}"));
        Assert.That(seen[0].Text, Does.StartWith("2"), steps);
        int one = seen.FindIndex(x => x.Text.StartsWith("1", StringComparison.Ordinal));
        int tenths = seen.FindIndex(x => x.Text.StartsWith("0.", StringComparison.Ordinal));
        int clear = seen.FindIndex(x => x.Text.Length == 0);
        Assert.That(one, Is.GreaterThan(0), "1 s left: " + steps);
        Assert.That(tenths, Is.GreaterThan(one), "then tenths under 1 s: " + steps);
        Assert.That(clear, Is.GreaterThan(tenths), "then clear: " + steps);
        // the last Timer fire is at most one 100 ms delay (getCooltimeTimerDelay under 1 s) plus a frame past the end
        Assert.That(seen[clear].Ms, Is.InRange(2000, 2300), "cleared at the real end: " + steps);
    }

    [Test]
    [GameData]
    public void ABookSkillDroppedWithNoKeyTablePageShowsOnItsSlotUntilTheServerPagesComeIn()
    {
        // A new character's key table (mode 0, useDefault 1) has no page. SkillSlot::vfunc_18 (skillslot.cpp:551) still sends
        // mode 3 for the slot labelled 2 (index 9) and sets the slot's own skill, which its vfunc_8 shows. The server's mode 7
        // posts NotifyShortkeyPage only for a page in range (SetQuickSlotPage, keytable.cpp:2547), and UpdateQuickSlots
        // (uimainplayerinfo.cpp:1209) gives each slot its page entry: kept when the page holds it, emptied when not.
        var (bh, book, _) = Load();
        book.OnSkillBookTree(NoTabs());
        var m = bh.Model;
        string from = book.GetBagSlotBindings(SkillBookTreeController.BagName).First(n => m.Tables.Skills.GetSkillData(book.BookSkillId(n)) is { IsPassive: false });
        int skill = (int)book.BookSkillId(from);
        var t = new ServerKeyTable();
        t.Apply(new ByteReader(ServerKeyTable.Write(0, true, null, 0, null)));
        m.Keys = new KeyTable(Packs(), "en"); m.ServerKeys = t; m.Keys.Apply(t);
        var bar = new MainPlayerInfoController();
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        bar.Send = sent.Add;
        var (rt, p) = OpenMovie(src, bar.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, bar, m);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        string s9 = MainPlayerInfoController.SlotBag + ".9";
        string Icon() => Rt.ToString(h.Get((AsObject)h.ToAs(bar.GetBinding(s9)), "iconPath"));
        Assert.That((t.PageCount, Icon()), Is.EqualTo((0, "")));

        bar.SlotDroppedOn(s9, from, book);
        Assert.That(sent, Is.EqualTo(new[] { new KeyTableSetQuickSlotRequest(0, skill, 0, 0, 9) }));
        string icon = m.Tables.Skills.GetSkillData((uint)skill).Icon;
        Assert.That(icon, Is.Not.Empty);
        Assert.That(Icon(), Is.EqualTo(icon));

        void Server(byte[] packet) { t.Apply(new ByteReader(packet)); bar.OnKeyTable(); }
        Server(ServerKeyTable.Write(0, true, null, 0, null));
        Assert.That(Icon(), Is.EqualTo(icon), "a default-keys load takes no page");
        Server(ServerKeyTable.Write(7, false, null, 0, Array.Empty<IReadOnlyList<(int, QuickSlotEntry)>>()));
        Assert.That(Icon(), Is.EqualTo(icon), "no page in range: no notify");
        Server(ServerKeyTable.Write(7, false, null, 0, new IReadOnlyList<(int, QuickSlotEntry)>[] { new[] { (9, new QuickSlotEntry(skill, 0, 0)) } }));
        Assert.That(Icon(), Is.EqualTo(icon));
        Server(ServerKeyTable.Write(7, false, null, 0, new IReadOnlyList<(int, QuickSlotEntry)>[] { Array.Empty<(int, QuickSlotEntry)>() }));
        Assert.That(Icon(), Is.EqualTo(""));
    }
    /// <summary>A press, move and release on a learnt skill's slot (the user's drag out of the book). SkillSlot.handleMousePress
    /// re-dispatches a bubbling MOUSE_DOWN on its own m_slot, which bubbles back to the skill slot's MOUSE_DOWN listeners and
    /// so runs handleMousePress again: in the client the movie recurses until the VM refuses the 129th call frame
    /// (VM::AddFrame, as3_callframe.h: Error #1023) and the listener that threw is output and ignored by the dispatch
    /// (EventDispatcher::DispatchSingleEvent, sfr_as3_09.cpp), so the press returns and the drag still starts. Our dispatch
    /// throws that same error once one object's listeners of one type run MaxNestedFires deep inside each other: the same one
    /// error, the same listener marked and the same drag, for a few calls' cost instead of 124 (both movies of the window).</summary>
    [TestCase(true)]
    [TestCase(false)]
    [GameData]
    public void DraggingALearntSkillOutRaisesOneStackOverflowAndStillStartsTheDrag(bool jobChange01)
    {
        var (h, c, _) = Load(Packs(), src, jobChange01);
        Assert.That(c.Movie, Is.EqualTo(jobChange01 ? "uiskillbooktreedialog_jobchange01" : "uiskillbooktreedialog"));
        c.OnSkillBookTree(NoTabs());
        var p = h.Player;
        var tree = h.Child("m_treeSkills");
        int n = (int)Rt.ToNumber(h.Get(tree, "numChildren"));
        var skill = Enumerable.Range(0, n).Select(i => h.Invoke(tree, "getChildAt", i)).Single(s => (uint)Rt.ToNumber(h.Get(s, "m_skillID")) == 10500001);
        var slot = (AsDisplayObject)h.Get(h.Get(skill, "m_skillSlot"), "m_slot");
        var b = slot.GetBounds(null);
        double x = b.X + b.W / 2, y = b.Y + b.H / 2;
        int before = h.RT.Errors.Count;
        int presses = 0;
        void Count(string m) { if (m.Contains("SkillSlot") && m.EndsWith("handleMousePress", StringComparison.Ordinal)) presses++; }
        Interp.OnCall += Count;
        try
        {
            p.MouseMove(x, y);
            p.MouseButton(true);
        }
        finally { Interp.OnCall -= Count; }
        var errors = h.RT.Errors.Skip(before).ToList();
        foreach (var e in errors) TestContext.WriteLine("  press error: " + e);
        TestContext.WriteLine($"SkillSlot.handleMousePress calls: {presses}");
        Assert.That(errors.Count(e => e.Contains("#1023")), Is.EqualTo(1), "one stack overflow error, output and ignored");
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(presses, Is.EqualTo(Ms2.Avm2.Flash.AsEventDispatcher.MaxNestedFires), "the runtime ends the recursion at its nested dispatch limit");

        // the skill slot whose MOUSE_DOWN listener threw is marked (Dispatch: Mask_ExecutionAborted on the bubble phase's
        // object) and its own timeline no longer advances: the press's state tween stays on the label's first frame
        var skillSlot = (AsMovieClip)h.Get(skill, "m_skillSlot");
        Assert.That(skillSlot.ExecutionAborted, Is.True, "the skill slot's listener threw");
        Assert.That(slot.ExecutionAborted, Is.False, "the press's own target ran its listeners");
        for (int i = 0; i < 6; i++)
        {
            p.Tick();
            TestContext.WriteLine($"tick {i}: skill slot frame {skillSlot.Frame + 1} label {Rt.ToString(h.Get(skillSlot, "currentLabel"))}");
        }
        string label = Rt.ToString(h.Get(skillSlot, "currentLabel"));
        Assert.That(Rt.ToNumber(h.Get(skillSlot, "currentFrame")), Is.EqualTo(LabelFrame(h, skillSlot, label)),
            "the skill slot stays on the first frame of the state it went to");

        // SkillSlot.handleMouseDown armed the stage's MOUSE_MOVE: a move off the slot dispatches DRAG_START on m_slot
        // (SkillSlot.handleMouseMove), which bubbles to the stage, where the host hears it (UiStage.OnDragStart)
        var drags = new List<object>();
        p.Call(p.Stage, "addEventListener", new object[] { "dragStart",
            new AsPlainFunction(h.RT, new NativeMethod("dragStart", (_, a) => { drags.Add(h.Get(a[0], "dragTarget")); return Rt.Undef; })) });
        p.MouseMove(b.X + b.W + 20, y);
        Assert.That(drags, Is.Not.Empty.And.All.SameAs(slot), "the drag starts from the skill's slot");
        p.MouseMove(b.X + b.W + 300, y);
        p.MouseButton(false);
        Assert.That(h.RT.Errors.Skip(before + 1), Is.Empty);
    }

    /// <summary>Our cost of one press on a learnt skill's slot (measured before the cut: 9.5-14.6 ms and 2.16 MB per press with
    /// the full 128 frames, 124 calls of handleMousePress; with the cut at MaxNestedFires = 4: 0.4-0.7 ms and 86 KB): under
    /// 112 KB allocated, the time printed.</summary>
    [TestCase(true)]
    [TestCase(false)]
    [GameData]
    public void APressOnALearntSkillsSlotAllocatesLittle(bool jobChange01)
    {
        var (h, c, _) = Load(Packs(), src, jobChange01);
        c.OnSkillBookTree(NoTabs());
        var p = h.Player;
        var tree = h.Child("m_treeSkills");
        int n = (int)Rt.ToNumber(h.Get(tree, "numChildren"));
        var skill = Enumerable.Range(0, n).Select(i => h.Invoke(tree, "getChildAt", i)).Single(s => (uint)Rt.ToNumber(h.Get(s, "m_skillID")) == 10500001);
        var b = ((AsDisplayObject)h.Get(h.Get(skill, "m_skillSlot"), "m_slot")).GetBounds(null);
        double x = b.X + b.W / 2, y = b.Y + b.H / 2;
        var ms = new List<double>(); var bytes = new List<long>();
        for (int r = 0; r < 25; r++)
        {
            p.MouseMove(x, y);
            // alloc-window: a report of the bytes of one press (no limit), the first 5 presses dropped
            long a0 = GC.GetAllocatedBytesForCurrentThread(); long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            p.MouseButton(true);
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp(); long a1 = GC.GetAllocatedBytesForCurrentThread();
            p.MouseButton(false);
            for (int i = 0; i < 2; i++) p.Tick();
            if (r >= 5) { ms.Add((t1 - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency); bytes.Add(a1 - a0); }
        }
        TestContext.WriteLine($"PRESS {(jobChange01 ? "jobchange01" : "plain")}: ms avg {ms.Average():F3} max {ms.Max():F3}; bytes avg {bytes.Average():F0} max {bytes.Max()}");
        Assert.That(bytes.Max(), Is.LessThan(112 * 1024), "bytes allocated by one press");
    }

    /// <summary>The frame (1-based) of <paramref name="label"/> on <paramref name="mc"/>'s timeline (currentLabels).</summary>
    static double LabelFrame(UiHost h, AsObject mc, string label)
    {
        var labels = h.Get(mc, "currentLabels");
        int n = (int)Rt.ToNumber(h.Get(labels, "length"));
        for (int i = 0; i < n; i++)
        {
            var l = h.Get(labels, i.ToString());
            if (Rt.ToString(h.Get(l, "name")) == label) return Rt.ToNumber(h.Get(l, "frame"));
        }
        return double.NaN;
    }

    /// <summary>
    /// The user's drag of a learnt skill out of the book onto a quick slot, with both movies on one stage. The client starts
    /// the drag manager once, on main.gfx's stage (Main.addedToStage: DragManager.init(stage)), and every dialog uses it,
    /// so DRAG_START from the book's slot puts the skill's icon on the drag canvas and drags it (handleStartDragEvent); the
    /// release over the bar finds the bar's slot (handleEndDragEvent), and Main's drag end sends the drop to the bar:
    /// KeyTable mode 3.
    /// </summary>
    [Test]
    [GameData]
    public void ABookSkillDraggedOntoAQuickSlotShowsItsIconAndIsSent()
    {
        var (bh, book, _) = Load();
        book.OnSkillBookTree(NoTabs());
        var (h, bar, sent, keys) = QuickSlotBar(bh.Model);
        var stage = new UiStage();
        (double X, double Y) mouse = (0, 0);
        stage.Add(h, () => mouse, () => 0);
        stage.Add(bh, () => mouse, () => 1);
        var p = bh.Player;
        void Move(double x, double y) { mouse = (x, y); p.MouseMove(x, y); }
        // the window (951 high on this 720 high stage, opened with its top on the stage top) covers the bar's skill slots: set well above
        // the stage first so the drop target is clear (a test shortcut, a drag cannot lift a window above the stage)
        bh.Set(bh.Entity, "y", Rt.ToNumber(bh.Get(bh.Entity, "y")) - 450);

        var tree = bh.Child("m_treeSkills");
        int n = (int)Rt.ToNumber(bh.Get(tree, "numChildren"));
        var skill = Enumerable.Range(0, n).Select(i => bh.Invoke(tree, "getChildAt", i)).Single(s => (uint)Rt.ToNumber(bh.Get(s, "m_skillID")) == 10500001);
        var slot = (AsDisplayObject)bh.Get(bh.Get(skill, "m_skillSlot"), "m_slot");
        var b = slot.GetBounds(null);
        double x = b.X + b.W / 2, y = b.Y + b.H / 2;
        var target = FindBound(h, h.Player.Stage, MainPlayerInfoController.SlotBag + ".3");
        Assert.That(target, Is.Not.Null, "the bar's quick slot 3");
        var tb = target.GetBounds(null);
        Assert.That(p.GetTopMostEntity(tb.X + tb.W / 2, tb.Y + tb.H / 2, true, null), Is.Null, "slot 3 is clear of the book");
        int before = bh.RT.Errors.Count;

        var sprites = new List<AsDisplayObject>();
        p.Call(p.Stage, "addEventListener", new object[] { "dragStart",
            new AsPlainFunction(bh.RT, new NativeMethod("dragStart", (_, a) => { sprites.Add(bh.Get(a[0], "dragSprite") as AsDisplayObject); return Rt.Undef; })) });
        Move(x, y);
        p.MouseButton(true);
        Move(x + 30, y + 10);
        var dm = bh.RT.GetClass("scaleform.clik.managers.DragManager");
        Assert.That(Rt.ToBoolean(bh.Invoke(dm, "inDrag")), Is.True, "DragManager is in a drag");
        Assert.That(sprites, Has.Count.EqualTo(1).And.All.Not.Null, "one DRAG_START with the skill's icon");
        var icon = sprites[0];
        Assert.That(p.DrawnOnTop, Is.SameAs(icon), "the dragged icon, drawn over the other movies");
        var up = icon;
        while (up != null && up != p.Stage)
        {
            Assert.That(up.visible, Is.True);
            Assert.That(up, Is.Not.SameAs(slot), "moved out of the slot onto the drag canvas");
            up = up.Parent;
        }
        Assert.That(up, Is.SameAs(p.Stage), "the icon is on the stage");

        Move(tb.X + tb.W / 2, tb.Y + tb.H / 2);
        p.MouseButton(false);
        Assert.That(Rt.ToBoolean(bh.Invoke(dm, "inDrag")), Is.False, "dropped");
        Assert.That(p.DrawnOnTop, Is.Null);
        Assert.That(sent, Is.EqualTo(new[] { new KeyTableSetQuickSlotRequest(0, 10500001, 0, 0, 3) }));
        // the BookSlot branch of SkillSlot::vfunc_18 (skillslot.cpp:547-557) sets the slot's own entry once the send is made and
        // never writes the key table page: the page fills only from the server's mode 7
        Assert.That(bar.ShownEntry(3), Is.EqualTo(new QuickSlotEntry(10500001, 0, 0)));
        Assert.That(keys.Entry(0, 3).IsEmpty, Is.True, "a book drop writes only the slot");
        var slot3 = (AsObject)h.ToAs(bar.GetBinding(MainPlayerInfoController.SlotBag + ".3"));
        Assert.That(Rt.ToString(h.Get(slot3, "iconPath")), Is.EqualTo(bh.Model.Tables.Skills.GetSkillData(10500001).Icon));
        Assert.That(bh.RT.Errors.Skip(before).Count(e => !e.Contains("#1023")), Is.Zero, string.Join("; ", bh.RT.Errors.Skip(before)));
    }

    /// <summary>The display object under <paramref name="root"/> whose binding is <paramref name="binding"/>.</summary>
    static AsDisplayObject FindBound(UiHost h, AsDisplayObject root, string binding)
    {
        object v = null;
        try { v = h.RT.GetProperty(root, Name.Public("binding")); } catch (AsThrow) { }
        if (v is string s && s == binding) return root;
        if (root is AsContainer c)
            foreach (var d in c.Children.ToList())
                if (FindBound(h, d, binding) is { } f) return f;
        return null;
    }

    /// <summary>A send that went nowhere (offline, or an op the connection cannot number) leaves the window usable: no wait, no
    /// notice, no sound, and the preview is still pending.</summary>
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [GameData]
    public void AFailedSendDoesNotLockTheWindow(int how)
    {
        var (h, c, _) = Load();
        h.Model.Player.Level = 20;
        var boxes = new List<MessageBoxData>();
        var lines = new List<(string, int)>();
        var sounds = new List<string>();
        var sentTry = new List<Ms2.Net.Wire.IOutPacket>();
        c.Send = how == 0 ? null : how == 1 ? (pk => { sentTry.Add(pk); return false; }) : (pk => throw new KeyNotFoundException("no number"));
        c.ShowBox = boxes.Add;
        c.ChatLine += (t, k) => lines.Add((t, k));
        c.Sound += sounds.Add;
        c.OnSkillBookTree(NoTabs());
        c.OnLevelChanged(20);
        c.OnCallback("onSkillPointUp", new object[] { 10500041u });
        c.OnCallback("onApplySkill", Array.Empty<object>());
        if (boxes.Count > 0) boxes[0].Callback(0, boxes[0]);
        Assert.That(c.WaitServer, Is.False);
        Assert.That(sounds, Is.Empty);
        c.OnCallback("onResetSkill", Array.Empty<object>());
        var reset = boxes.Last();
        reset.Callback(0, reset);
        Assert.That(c.WaitServer, Is.False);
        Assert.That(sounds, Is.Empty);
        Assert.That(lines, Is.Empty);                     // no notice for a request that never left
        Assert.That(c.OnCallback("onSkillPointUp", new object[] { 10500041u }), Is.True);
    }

    [Test]
    [GameData]
    public void UseTabWaitsForTheServerLikeTheOtherCallbacks()
    {
        var (_, c, _) = Load();
        var shown = new List<MessageBoxData>();
        c.ShowBox = shown.Add;
        c.OnSkillBookTree(NoTabs());
        c.OnCallback("onUseTab", new object[] { "1" });
        Assert.That(shown.Count, Is.EqualTo(1));
        c.OnLevelChanged(20);
        c.OnCallback("onSkillPointUp", new object[] { 10500041u });
        c.Send = _ => true;
        c.ShowBox = b => b.Callback(0, b);
        c.OnCallback("onApplySkill", Array.Empty<object>());
        Assert.That(c.WaitServer, Is.True);
        Assert.That(c.OnCallback("onUseTab", new object[] { "1" }), Is.False);
        Assert.That(shown.Count, Is.EqualTo(1));
    }

    static (SkillBookTreeController c, List<Ms2.Net.Wire.IOutPacket> sent, List<MessageBoxData> boxes) OpenForClose()
    {
        var (h, c, _) = Load();
        h.Model.Player.Level = 20;
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var boxes = new List<MessageBoxData>();
        c.Send = Sink(sent);
        c.ShowBox = boxes.Add;
        c.OnSkillBookTree(NoTabs());
        c.OnLevelChanged(20);
        return (c, sent, boxes);
    }

    [Test]
    [GameData]
    public void ClosingWithNothingChangedSendsTheJobCloseOnceAndAsksNothing()
    {
        var (c, sent, boxes) = OpenForClose();
        Assert.That(c.OnCallbackBeforeDialog("onCloseDialog", Array.Empty<object>()), Is.True);
        c.RequestClose();
        Assert.That(boxes, Is.Empty);
        Assert.That(sent.OfType<JobCloseRequest>().Count(), Is.EqualTo(1));
    }

    [Test]
    [GameData]
    public void ClosingWithAPendingPreviewAsksFirstAndNoLeavesWithoutApplying()
    {
        var (c, sent, boxes) = OpenForClose();
        c.OnCallback("onSkillPointUp", new object[] { 10500041u });
        Assert.That(c.OnCallbackBeforeDialog("onCloseDialog", Array.Empty<object>()), Is.True);
        Assert.That(boxes.Count, Is.EqualTo(1));
        Assert.That(sent, Is.Empty);                          // asked, nothing closed or sent
        boxes[0].Callback(1, boxes[0]);
        Assert.That(sent.Select(x => x.Op), Is.EqualTo(new[] { Ms2.Net.Outbound.Job }));
        Assert.That(sent[0], Is.TypeOf<JobCloseRequest>());
    }

    [Test]
    [GameData]
    public void ClosingWithAPendingPreviewAndYesAppliesThenCloses()
    {
        var (c, sent, boxes) = OpenForClose();
        var lines = new List<(string, int)>();
        c.ChatLine += (t, k) => lines.Add((t, k));
        c.OnCallback("onSkillPointUp", new object[] { 10500041u });
        c.RequestClose();
        boxes[0].Callback(0, boxes[0]);
        Assert.That(sent.Select(x => x.GetType()), Is.EqualTo(new[] { typeof(SkillBookTreeSave), typeof(JobSkillsRequest), typeof(JobCloseRequest) }));
        Assert.That(((JobSkillsRequest)sent[1]).Mode, Is.EqualTo(9));
        Assert.That(lines.Single().Item2, Is.EqualTo(0x14));
        Assert.That(c.WaitServer, Is.False);                  // the close cleared it
    }

    [Test]
    [GameData]
    public void UseTabAsksFirstAndNoSendsNothing()
    {
        var (c, sent, boxes) = OpenForClose();
        var notices = new List<string>();
        c.SystemNotice += notices.Add;
        Assert.That(c.OnCallback("onUseTab", Array.Empty<object>()), Is.True);
        Assert.That(boxes.Count, Is.EqualTo(1));
        Assert.That(sent, Is.Empty);
        boxes[0].Callback(1, boxes[0]);
        Assert.That(sent, Is.Empty);
        Assert.That(notices, Is.Empty);
        Assert.That(c.WaitServer, Is.False);
    }

    [Test]
    [GameData]
    public void UseTabYesSavesTheTabsKeepsThePreviewSendsEveryRankAndShowsTheNotice()
    {
        var (c, sent, boxes) = OpenForClose();
        var notices = new List<string>();
        c.SystemNotice += notices.Add;
        c.OnCallback("onUseTab", Array.Empty<object>());
        Assert.That(boxes[0].Callback(0, boxes[0]), Is.True);
        // RequestTree(0, 1, 0) then RequestJob(0, 1, 0): the tabs as they are, then the whole snapshot with mode 9
        Assert.That(sent.Select(x => x.GetType()), Is.EqualTo(new[] { typeof(SkillBookTreeSave), typeof(JobSkillsRequest) }));
        Assert.That(((JobSkillsRequest)sent[1]).Mode, Is.EqualTo(9));
        Assert.That(notices.Count, Is.EqualTo(1));
        Assert.That(c.WaitServer, Is.True);
    }

    [Test]
    [GameData]
    public void UseTabIsRefusedWhileWaitingForTheServerAndInBattle()
    {
        var (c, sent, boxes) = OpenForClose();
        c.InBattle = () => true;
        c.OnCallback("onUseTab", Array.Empty<object>());
        Assert.That(boxes.Count, Is.EqualTo(1));              // only the in-battle refusal
        Assert.That(boxes[0].Callback, Is.Null);
        c.InBattle = () => false;
        boxes.Clear();
        c.OnCallback("onUseTab", Array.Empty<object>());
        boxes[0].Callback(0, boxes[0]);                       // WaitServer is now set
        boxes.Clear();
        Assert.That(c.OnCallback("onUseTab", Array.Empty<object>()), Is.False);
        Assert.That(boxes, Is.Empty);
        Assert.That(sent.Count, Is.EqualTo(2));
    }

    [Test]
    [GameData]
    public void RenameTabAsksWithTheNameAndSendsMode2OnlyForAnAcceptedName()
    {
        var (c, sent, boxes) = OpenForClose();
        var notices = new List<string>();
        c.SystemNotice += notices.Add;
        string typed = "";
        c.InputText = _ => typed;
        string banned = null;
        c.CheckEntryName = n => n == banned ? "no" : null;
        long tab = c.Tabs.First().Id;
        c.OnCallback("onRenameTab", new object[] { tab.ToString(), "old" });
        Assert.That(boxes.Count, Is.EqualTo(1));
        var box = boxes[0];
        Assert.That(box.ArgLong(0, -1), Is.EqualTo(tab));
        typed = "";                                                   // empty: stays open, sends nothing
        Assert.That(box.Callback(0, box), Is.False);
        banned = "bad"; typed = "x,bad";                              // banned: notice, stays open
        Assert.That(box.Callback(0, box), Is.False);
        Assert.That(notices, Is.EqualTo(new[] { "no" }));
        Assert.That(sent, Is.Empty);
        typed = "x,fine";                                             // text after the first comma
        Assert.That(box.Callback(0, box), Is.True);
        var req = (SkillBookTreeRename)sent.Single();
        Assert.That((req.Tab, req.Name), Is.EqualTo((tab, "fine")));
    }

    [Test]
    [GameData]
    public void AnAcceptedRenameAnswerSavesTheTabsAndARefusedOneDoesNot()
    {
        var (c, sent, _) = OpenForClose();
        long tab = c.Tabs.First().Id;
        c.OnSkillBookTree(new SkillBookTreePacket { Mode = 2, TabId = tab, Name = "kept", Result = 1 });   // refused
        Assert.That(sent, Is.Empty);
        c.OnSkillBookTree(new SkillBookTreePacket { Mode = 2, TabId = tab + 99, Name = "none", Result = 0 });   // no such tab
        Assert.That(sent, Is.Empty);
        c.OnSkillBookTree(new SkillBookTreePacket { Mode = 2, TabId = tab, Name = "kept", Result = 0 });
        var save = (SkillBookTreeSave)sent.Single();                  // RenameTab @0x140ecb1a0: RequestTree(id, 0, 0)
        Assert.That(save.Tabs.Single(t => t.Id == tab).Name, Is.EqualTo("kept"));
        Assert.That(save.Rank, Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void ATabNameKeepsItsFirstTenCharactersWhenSavedAndWhenLoaded()
    {
        var (c, sent, _) = OpenForClose();
        long tab = c.Tabs.First().Id;
        c.OnSkillBookTree(new SkillBookTreePacket { Mode = 2, TabId = tab, Name = "ABCDEFGHIJK", Result = 0 });   // 11 characters
        var save = (SkillBookTreeSave)sent.Single();
        Assert.That(save.Tabs.Single(t => t.Id == tab).Name, Is.EqualTo("ABCDEFGHIJ"));
        Assert.That(c.Tabs.Single(t => t.Id == tab).Name, Is.EqualTo("ABCDEFGHIJ"));
        var exact = new SkillTreeTab(5, "0123456789", Array.Empty<(int, int)>());
        var longer = new SkillTreeTab(6, "0123456789ABC", Array.Empty<(int, int)>());
        c.OnSkillBookTree(SkillBookTreePacket.Read(new ByteReader(SkillBookTreePacket.WriteTabs(3, 5, new[] { exact, longer }))));
        Assert.That(c.Tabs.Select(t => t.Name), Is.EqualTo(new[] { "0123456789", "0123456789" }));
    }

    /// <summary>JobSystemCli::vfunc_1 / vfunc_2 (jobsystemcli.cpp:58-121): a skill the player's held skill set carries is learnt at
    /// the set's level, so a skill that needs it can be learnt. Arrow Barrage needs two skills the book here does not hold at the
    /// level it asks. The window's job system is the one JobSystem.ForPlayer builds from the model's set list.</summary>
    [Test]
    [GameData]
    public void ASkillTheHeldSetCarriesCountsForTheSkillsThatNeedIt()
    {
        var (h, c, _) = Load();
        var model = c.Model;
        var jobData = Tables().Skills.Jobs.GetJobData(50);
        var row = jobData.FindSkill(10500021);
        Assert.That(row.RequireSkillIds.Count, Is.GreaterThan(0));
        model.Player.Level = 80;
        var book = new SkillBook { Rank = 1, JobGroup = 50, Skills = jobData.Skills.Select(r => new BookSkill((int)r.SkillId, 1, false, r.IsLearn, false)).ToList() };
        c.Jobs = JobSystem.ForPlayer(model, book);
        var barrage = c.Jobs.FindSkill(10500021);
        Assert.That(barrage, Is.Not.Null);
        Assert.That(c.CanUpgrade(barrage, 1), Is.False, "the book holds the required skills below the asked level");
        var table = SkillSetTable.Load(System.Xml.Linq.XDocument.Parse("<ms2><skillSet id=\"7\" skillIDs=\"" + string.Join(",", row.RequireSkillIds)
            + "\" skillLevels=\"" + string.Join(",", row.RequireSkillIds.Select((_, i) => row.RequireSkillLevel(i))) + "\" /></ms2>"), _ => true);
        model.SkillSets.Add(7, table);                                // a ride's set, held now
        Assert.That(c.CanUpgrade(barrage, 1), Is.True);
        var held = row.RequireSkillIds[0];
        Assert.That(c.Jobs.IsLearned(held), Is.True);
        Assert.That(c.Jobs.SkillLevel(held), Is.EqualTo(row.RequireSkillLevel(0)));
        model.SkillSets.Remove(7, table);
        Assert.That(c.CanUpgrade(barrage, 1), Is.False, "the set is gone");
    }

    [Test]
    [GameData]
    public void RenameAndChangeTabAreRefusedWhileWaitingForTheServer()
    {
        var (c, sent, boxes) = OpenForClose();
        c.OnCallback("onUseTab", Array.Empty<object>());
        boxes[0].Callback(0, boxes[0]);                               // WaitServer set
        boxes.Clear();
        long tab = c.Tabs.First().Id;
        Assert.That(c.OnCallback("onRenameTab", new object[] { tab.ToString(), "n" }), Is.False);
        Assert.That(c.OnCallback("onChangeTab", new object[] { tab.ToString() }), Is.False);
        Assert.That(boxes, Is.Empty);
    }

    [Test]
    [GameData]
    public void AddTabWithRoomAsksForANameAndTheFullTabListAsksToPay()
    {
        var (c, sent, boxes) = OpenForClose();
        c.OnSkillBookTree(SkillBookTreePacket.Read(new ByteReader(SkillBookTreePacket.WriteTabs(2, 0, Array.Empty<SkillTreeTab>()))));
        Assert.That(c.OnCallback("onAddTab", Array.Empty<object>()), Is.True);
        Assert.That(boxes.Count, Is.EqualTo(1));
        Assert.That(boxes[0].Callback, Is.Not.Null);
        string typed = "";
        c.InputText = _ => typed;
        Assert.That(boxes[0].Callback(0, boxes[0]), Is.False);        // empty name keeps the box
        typed = "a,Mine";
        c.PlatformAddTab = n => { Assert.That(n, Is.EqualTo("Mine")); return true; };
        int before = c.Tabs.Count;
        Assert.That(boxes[0].Callback(0, boxes[0]), Is.True);
        Assert.That(c.Tabs.Count, Is.EqualTo(before + 1));            // AddPaidTab
        Assert.That(c.Tabs.Last().Name, Is.EqualTo("Mine"));
        Assert.That(sent.OfType<SkillBookTreeSave>().Count(), Is.EqualTo(1));   // RequestTree(shown, 0, 0)
    }

    /// <summary>OnAddTabConfirm @0x140ec8d30 with the KMS platform: CClientPlatformBase::vfunc_37 (Execute) answers 1, so the
    /// name box adds the tab (AddPaidTab: a new tab from no points spent, saved with RequestSkillBookTree mode 1, shown as the
    /// second tab). The client makes no name check on this box; a platform that refuses adds nothing and sends nothing.</summary>
    [Test]
    [GameData]
    public void AddTabWithTheDefaultPlatformAddsTheSecondTabWithoutANameCheck()
    {
        var (c, sent, boxes) = OpenForClose();
        c.OnSkillBookTree(SkillBookTreePacket.Read(new ByteReader(SkillBookTreePacket.WriteTabs(2, 0, Array.Empty<SkillTreeTab>()))));
        var notices = new List<string>();
        c.SystemNotice += notices.Add;
        int checks = 0;
        c.CheckEntryName = n => { checks++; return "no"; };
        string typed = "";
        c.InputText = _ => typed;
        Assert.That(c.Tabs.Count, Is.EqualTo(1));
        Assert.That(c.OnCallback("onAddTab", Array.Empty<object>()), Is.True);
        var box = boxes.Single();
        sent.Clear();
        var basePlatform = c.PlatformAddTab;                          // the default: the base platform's Execute
        c.PlatformAddTab = _ => false;
        typed = "a,Refused";
        Assert.That(box.Callback(0, box), Is.True, "a refusing platform closes the box");
        Assert.That((c.Tabs.Count, sent.Count), Is.EqualTo((1, 0)));
        c.PlatformAddTab = basePlatform;
        typed = "a,Second";
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That((checks, notices.Count), Is.EqualTo((0, 0)), "no name check on the add box");
        Assert.That(c.Tabs.Count, Is.EqualTo(2));
        Assert.That(c.Tabs[1].Name, Is.EqualTo("Second"));
        Assert.That(c.Simulator, Is.Not.Null);
        var save = sent.OfType<SkillBookTreeSave>().Single();
        Assert.That(save.Tabs.Select(t => t.Name), Does.Contain("Second"));
    }

    [Test]
    [GameData]
    public void PaidAddTabSendsMode4OnlyWithTheCouponOrTheMoneyAndWaits()
    {
        var (c, sent, boxes) = OpenForClose();
        var buttons = new List<string>();
        c.Button += buttons.Add;
        c.OnCallback("onAddTab", Array.Empty<object>());
        var box = boxes.Last();
        int shorts = 0;
        c.PaymentShort += () => shorts++;
        uint asked = 0;
        c.CanPayTab = price => { asked = price; return false; };
        c.CheckboxChecked = (b, n) => false;
        int tabs = c.Tabs.Count;
        Assert.That(box.Callback(0, box), Is.True);                   // no coupon, cannot pay: the payment box, nothing sent
        Assert.That((shorts, asked, sent.Count, c.WaitServer, c.Tabs.Count), Is.EqualTo((1, c.TabPrice(), 0, false, tabs)));
        c.CheckboxChecked = (b, n) => true;                           // ticked, but no usable coupon in the bag
        c.HasTabCoupon = () => false;
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That((shorts, sent.Count, c.WaitServer, c.Tabs.Count), Is.EqualTo((2, 0, false, tabs)));
        c.CheckboxChecked = (b, n) => false;
        c.CanPayTab = _ => true;
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That(sent.OfType<SkillBookTreeAddPaid>().Single().Coupon, Is.False);
        Assert.That((shorts, c.Tabs.Count), Is.EqualTo((2, tabs)));   // no tab until the server answers
        Assert.That(c.WaitServer, Is.True);
        // the server's mode 4 answer: max tabs, the success notice, one more tab, and the wait is over
        var notices = new List<string>();
        c.SystemNotice += notices.Add;
        int tabsBefore = c.Tabs.Count;
        c.OnSkillBookTree(new SkillBookTreePacket { Mode = 4, MaxTabs = 3 });
        Assert.That(c.WaitServer, Is.False);
        Assert.That(c.Tabs.Count, Is.EqualTo(tabsBefore + 1));
        Assert.That(notices.Count, Is.EqualTo(1));
    }

    [Test]
    [GameData]
    public void PaidAddTabPaysWithRedMeratOnlyForAGmWithTheFeatureAndShowsTheRainbowIcon()
    {
        // HasMoney (vfunc_41 @0x140c75c80): feature 0x43, GM level 52 and up, red merat balance >= price; the icon of currency 10
        // with feature 0x43 (FUN_14036d6d0), else of 3
        var (h, c, _) = Load();
        h.Model.Player.Level = 20;
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var boxes = new List<MessageBoxData>();
        c.Send = Sink(sent);
        c.ShowBox = boxes.Add;
        c.OnSkillBookTree(NoTabs());
        c.OnLevelChanged(20);
        var byName = h.Model.FeatureEnabledByName;
        h.Model.FeatureEnabledByName = f => f != "RedMerat" && byName(f);
        c.TabPrice = () => 1000;
        c.CheckboxChecked = (b, n) => false;
        c.CanPayTab = _ => false;
        int shorts = 0;
        c.PaymentShort += () => shorts++;
        c.GmLevel = () => 52;
        c.RedMeratBalance = () => 1000;
        c.OnCallback("onAddTab", Array.Empty<object>());
        var box = boxes.Last();
        Assert.That(box.Msg, Does.Contain("Src='export_common_icon_merat'").IgnoreCase);
        box.Callback(0, box);
        Assert.That((shorts, sent.Count), Is.EqualTo((1, 0)), "without the feature the red merat is not read");
        h.Model.FeatureEnabledByName = f => f == "RedMerat" || byName(f);
        c.OnCallback("onAddTab", Array.Empty<object>());
        box = boxes.Last();
        Assert.That(box.Msg, Does.Contain("Src='export_common_icon_rbmerat'").IgnoreCase);
        c.GmLevel = () => 51;
        box.Callback(0, box);
        Assert.That((shorts, sent.Count), Is.EqualTo((2, 0)), "below GM level 52");
        c.GmLevel = () => 52;
        c.RedMeratBalance = () => 999;
        box.Callback(0, box);
        Assert.That((shorts, sent.Count), Is.EqualTo((3, 0)), "short by one");
        c.RedMeratBalance = () => 1000;
        box.Callback(0, box);
        Assert.That((shorts, sent.OfType<SkillBookTreeAddPaid>().Count(), c.WaitServer), Is.EqualTo((3, 1, true)));
    }

    [Test]
    [GameData]
    public void PaidAddTabShowsThePriceAndTheNoMoneyBoxCallsThePlatform()
    {
        var (c, sent, boxes) = OpenForClose();
        c.TabPrice = () => 1234;
        int shorts = 0;
        c.PaymentShort += () => shorts++;
        c.CheckboxChecked = (b, n) => false;
        c.OnCallback("onAddTab", Array.Empty<object>());
        Assert.That(boxes.Single().Msg, Does.Contain("1234"));
        Assert.That(boxes[0].Msg, Does.Contain(DataSets.Name == "cms2" ? "Src='export_common_icon_rbmerat'" : "Src='export_common_icon_merat'").IgnoreCase.And.Not.Contain("<img"));
        boxes[0].Callback(0, boxes[0]);
        Assert.That(shorts, Is.EqualTo(1));
        Assert.That(sent, Is.Empty);
    }

    [Test]
    [GameData]
    public void OnlyTheLapenshardButtonOfTheTwoLeftOverCallbacksIsRaisedToTheHost()
    {
        // The client's dispatch has no onRemoveTab; onLapenshardBtn is ToggleDialog(0x4f6d).
        var (c, sent, _) = OpenForClose();
        var pressed = new List<string>();
        c.Button += pressed.Add;
        Assert.That(c.OnCallback("onRemoveTab", new object[] { "x" }), Is.False);
        Assert.That(pressed, Is.Empty);
        Assert.That(c.OnCallback("onLapenshardBtn", Array.Empty<object>()), Is.True);
        Assert.That(pressed, Is.EqualTo(new[] { "onLapenshardBtn" }));
        Assert.That(sent, Is.Empty);
    }

    [Test]
    [GameData]
    public void ChangeSubJobWithoutAnArgumentIsRefused()
    {
        var (c, _, _) = OpenForClose();
        Assert.That(c.OnCallback("onChangeSubJob", Array.Empty<object>()), Is.False);
    }

    // vfunc_79 (uiskillbookautodistributedialog.cpp:2040): ShowMessageBox(FormatStringId(0x8b9, name), 0, 0, "")
    [Test]
    [GameData]
    public void ARefusedRenameShowsTheBoxWithTheName()
    {
        var (c, sent, boxes) = OpenForClose();
        long tab = c.Tabs.First().Id;
        string kept = c.Tabs.First().Name;
        c.OnSkillBookTree(new SkillBookTreePacket { Mode = 2, TabId = tab, Name = "refused", Result = 1 });
        Assert.That(boxes.Count, Is.EqualTo(1));
        Assert.That(boxes[0].Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(MessageBoxData.Common(0x8b9), "refused")));
        Assert.That(boxes[0].Type, Is.EqualTo(0));
        Assert.That(c.Tabs.First().Name, Is.EqualTo(kept));
        Assert.That(sent, Is.Empty);
    }

    // SkillPointDown @0x140ecaab0 (:1366-1374): a level another learnt skill needs stays, with the notice naming that skill
    [Test]
    [GameData]
    public void TakingALevelAnotherSkillNeedsShowsTheNoticeWithThatSkill()
    {
        var (h, c, _) = Load();
        h.Model.Player.Level = 50;
        c.OnSkillBookTree(NoTabs());
        c.OnLevelChanged(50);
        var notices = new List<string>();
        c.SystemNotice += notices.Add;
        var data = h.Model.Tables.Skills.Jobs.GetJobData(50);
        int checkedPairs = 0;
        foreach (var row in data.Skills)
        {
            var need = data.FindSkill(row.SkillId);
            if (need == null || need.RequireSkillIds.Count == 0) continue;
            uint low = (uint)need.RequireSkillIds[0];
            c.Simulator.ResetRank(1);
            // raise the required skill only until the dependent one can be learnt, then learn that one
            for (int i = 0; i < 10 && !c.Simulator.CanLevelUp(row.SkillId) && c.Simulator.CanLevelUp(low); i++) c.Simulator.LevelUp(low);
            if (c.Simulator.GetEditSkill(row.SkillId) is not { Learned: false } || !c.Simulator.CanLevelUp(row.SkillId)) continue;
            c.Simulator.LevelUp(row.SkillId);
            int level = c.Simulator.GetEditSkill(low).Level;
            notices.Clear();
            Assert.That(c.OnCallback("onSkillPointDown", new object[] { (double)low }), Is.True);
            if (notices.Count == 0) continue;                  // the requirement was met without this level
            string text = h.Model.Tables.Common("s_msg_skillbook_require_learn_skill");
            Assert.That(notices, Is.EqualTo(new[] { Ms2.Quest.ClientFormat.Format(text, h.Model.Tables.SkillName(row.SkillId)) }), $"{low} -> {row.SkillId}");
            Assert.That(h.Model.Tables.SkillName(row.SkillId), Is.Not.Empty);
            Assert.That(c.Simulator.GetEditSkill(low).Level, Is.EqualTo(level), "the level stays");
            checkedPairs++;
        }
        TestContext.WriteLine($"pairs {checkedPairs}");
        Assert.That(checkedPairs, Is.GreaterThan(0));
    }

    [Test]
    [GameData]
    public void ChangeSubJobToARankTheSubJobLacksShowsTheNoticeAndKeepsTheRank()
    {
        var (c, sent, boxes) = OpenForClose();
        var notices = new List<string>();
        c.SystemNotice += notices.Add;
        int rank = c.JobLevel;
        Assert.That(c.OnCallback("onChangeSubJob", new object[] { (double)(rank - 1) }), Is.True);   // the same rank
        Assert.That(notices, Is.Empty);
        Assert.That(c.OnCallback("onChangeSubJob", new object[] { (double)rank }), Is.True);         // one above this book's sub job
        Assert.That(notices.Count, Is.EqualTo(1));
        Assert.That(c.JobLevel, Is.EqualTo(rank));
    }

    // CheckApply @0x140ecd6d0 (uiskillbookautodistributedialog.cpp:634): the platform state 1 holds apply, reset, change-tab and
    // auto distribute back with a notice box; the close then leaves at once. Display only: the window sends nothing.
    [Test]
    [GameData]
    [NonParallelizable]                                                 // it swaps MessageBoxData.CommonByKey, a process-wide hook
    public void ABusyPlatformHoldsEveryApplyBackWithTheNoticeAndSendsNothing()
    {
        var (c, sent, boxes) = OpenForClose();
        c.AutoTable = PresetTable(c.Jobs.JobGroupId);
        c.OnCallback("onSkillPointUp", new object[] { 10500041u });
        bool opened = false;
        c.OpenAutoDistribute = _ => opened = true;
        c.PlatformBusy = () => true;
        c.PlatformBusyValue = () => 7;
        var texts = MessageBoxData.CommonByKey;
        MessageBoxData.CommonByKey = k => k == "s_system_property_protection_time" ? "{0}|{1}" : "w:" + k;   // the number, then the word s_word_skill
        try
        {
            foreach (var name in new[] { "onApplySkill", "onResetSkill", "onAutoDistribute", "onUseTab" })
            {
                int before = boxes.Count;
                // vfunc_28 answers 0 for a held apply (:2122-2125), 1 for the others (they ignore CheckApply's answer)
                Assert.That(c.OnCallback(name, Array.Empty<object>()), Is.EqualTo(name != "onApplySkill"), name);
                Assert.That(boxes.Count, Is.EqualTo(before + 1), name);
                Assert.That(boxes.Last().Msg, Is.EqualTo("7|w:s_word_skill"), name);
                Assert.That(boxes.Last().Callback, Is.Null, name);        // a plain notice box
            }
        }
        finally { MessageBoxData.CommonByKey = texts; }
        Assert.That(opened, Is.False);
        Assert.That(sent, Is.Empty);
        Assert.That(c.WaitServer, Is.False);
        Assert.That(c.Simulator.IsChanged(), Is.True);                // the preview is untouched
        // the platform free again: the same press goes on to its own box
        c.PlatformBusy = () => false;
        int n = boxes.Count;
        c.OnCallback("onApplySkill", Array.Empty<object>());
        Assert.That(sent.OfType<SkillBookTreeSave>().Count(), Is.EqualTo(1));
        Assert.That(boxes.Count, Is.EqualTo(n));
    }

    [Test]
    [GameData]
    public void ABusyPlatformClosesTheWindowAtOnceWithoutAskingOrSaving()
    {
        var (c, sent, boxes) = OpenForClose();
        c.OnCallback("onSkillPointUp", new object[] { 10500041u });
        c.PlatformBusy = () => true;
        c.RequestClose();
        Assert.That(boxes, Is.Empty);
        Assert.That(sent.OfType<SkillBookTreeSave>(), Is.Empty);
        Assert.That(sent.OfType<JobSkillsRequest>(), Is.Empty);
        Assert.That(sent.OfType<JobCloseRequest>().Count(), Is.EqualTo(1));   // only the window's own close message
        Assert.That(c.Simulator, Is.Null);                                     // closed: the previews are dropped
    }

    [Test]
    [GameData]
    public void TheTabCouponIsTheItemTagWithId0x76()
    {
        Assert.That(Ms2.Ui.Items.ItemTags.ByName("SkillBookTreeAddTabCoupon"), Is.EqualTo(0x76));
    }

    [Test]
    [GameData]
    public void ATabCouponTickedAndHeldSendsTheCouponFlagWithoutThePaymentBox()
    {
        var (c, sent, boxes) = OpenForClose();
        int shorts = 0;
        c.PaymentShort += () => shorts++;
        c.HasTabCoupon = () => true;
        c.CheckboxChecked = (b, n) => true;
        c.OnCallback("onAddTab", Array.Empty<object>());
        boxes.Last().Callback(0, boxes.Last());
        Assert.That(shorts, Is.EqualTo(0));
        Assert.That(sent.OfType<SkillBookTreeAddPaid>().Single().Coupon, Is.True);
        Assert.That(c.WaitServer, Is.True);
    }
}
