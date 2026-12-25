using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The guild dialog's movie pages (needs MS2_DATA): the accept page's request rows, a page of 7 at 0, 7 and 8
/// requests (FUN_14196da70).</summary>
[DataFixture]
public class GuildDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GuildDialogController Load(GuildBook book, Func<string, string> translate = null, Action<GuildDialogController> before = null, ICharacterFolder folder = null)
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        tables ??= GameTables.Shared(packs, "en");
        var t = tables;
        var c = new GuildDialogController(book)
        {
            Common = t.Common,
            CommonByKey = key => t.Common(key) ?? "",
            LevelByExp = t.GuildLevelByExp,
            PlayerName = () => "Ma",
            PlayerCharId = () => 12,
            FeatureEnabled = _ => false,
            JobName = t.JobName,
            MapName = id => t.MapName(id) ?? id.ToString(),
            ImagePath = (_, _) => "x.png",
            AccumExp = level => t.GuildAccumExp.TryGetValue(level, out var v) ? v : 0,
            MaxLevel = () => t.GuildAccumExp.Count == 0 ? 0 : t.GuildAccumExp.Keys.Last(),
        };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        if (translate != null) p.Translate = translate;
        before?.Invoke(c);
        var h = new UiHost(p, c, new UiModel(t));
        if (folder != null) { h.Folder = folder; h.ClientStageW = 1920; h.ClientStageH = 1080; }
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        return c;
    }

    /// <summary>The global client reads the level's capacity only with the guild feature on, which its North America data has.</summary>
    [Test]
    [GameData("gms2")]
    public void TheGlobalDataHasTheGuildFeatureOnAndACapacityPerLevel()
    {
        var packs = new PackSet(DataSets.Dir());
        Assert.That(LobbyFeatures.IsEnabled(packs, "GuildSystem01"), Is.True);
        var levels = new GameTables(packs, "en").GuildProperties;
        Assert.That(levels, Is.Not.Empty);
        Assert.That(levels.Values.Select(l => l.Capacity), Has.All.GreaterThan(0));
    }

    sealed class MemoryFolder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.TryGetValue(file, out var t) ? t : null;
        public void Write(string file, string text) => Files[file] = text;
    }

    /// <summary>vfunc_53 / vfunc_54 (@0x141961ec0, @0x141961e40): closing the dialog writes the category bar's tab and the member page's sort
    /// under "Histroy" lastTabIndex and "History" lastMemberSortindex; the next open reads them back and opens on that tab and sort.</summary>
    [Test]
    [GameData]
    public void TheTabAndTheMemberSortAreKeptInTheSettingsFile()
    {
        var folder = new MemoryFolder();
        var c = Load(InGuild(), folder: folder);
        c.OpenCategoryPage("Member");
        c.Host.Set(c.Host.Child("m_category"), "selectedIndex", 2);
        c.Host.Set(c.Host.Child("m_sortDropdown", c.MemberPage), "selectedIndex", 1);
        c.Close();
        var s = DialogSettings.Parse("GuildDialog", folder.Read("GuildDialog.xml"));
        Assert.That(s, Is.Not.Null, "the file is written when the dialog closes");
        int tab = -1, sort = -1;
        s.Get("Histroy", "lastTabIndex", ref tab);
        s.Get("History", "lastMemberSortindex", ref sort);
        Assert.That((tab, sort), Is.EqualTo((2, 1)));

        var again = Load(InGuild(), folder: folder);
        Assert.That(Rt.ToInt32(again.Host.Get(again.Host.Child("m_category"), "selectedIndex")), Is.EqualTo(2), "opens on the saved tab");
        again.OpenCategoryPage("Member");
        Assert.That(Rt.ToInt32(again.Host.Get(again.Host.Child("m_sortDropdown", again.MemberPage), "selectedIndex")), Is.EqualTo(1), "and the saved sort");

        folder.Files["GuildDialog.xml"] = "<GuildDialog><Histroy lastTabIndex=\"x\"/></GuildDialog>";
        var kept = Load(InGuild(), folder: folder);
        Assert.That(Rt.ToInt32(kept.Host.Get(kept.Host.Child("m_category"), "selectedIndex")), Is.EqualTo(0), "an unreadable value keeps the ctor's 0");
    }

    /// <summary>The file replaced while the dialog is up (a settings import): the close keeps the imported tab and sort, a pick made
    /// after the import is saved.</summary>
    [Test]
    [GameData]
    public void AnImportedTabAndSortAreNotOverwrittenByTheOpenDialog()
    {
        (int, int) Saved(MemoryFolder f)
        {
            var s = DialogSettings.Parse("GuildDialog", f.Read("GuildDialog.xml"));
            int tab = -1, sort = -1;
            s.Get("Histroy", "lastTabIndex", ref tab);
            s.Get("History", "lastMemberSortindex", ref sort);
            return (tab, sort);
        }
        const string imported = "<GuildDialog><Histroy lastTabIndex=\"2\"/><History lastMemberSortindex=\"1\"/></GuildDialog>";
        var folder = new MemoryFolder();
        var c = Load(InGuild(), folder: folder);
        c.OpenCategoryPage("Member");
        folder.Files["GuildDialog.xml"] = imported;
        c.ReloadAfterImport();
        c.SaveTransform();
        Assert.That(Saved(folder), Is.EqualTo((2, 1)), "a drag keeps them");
        c.Close();
        Assert.That(Saved(folder), Is.EqualTo((2, 1)), "and so does the close");

        folder = new MemoryFolder();
        c = Load(InGuild(), folder: folder);
        folder.Files["GuildDialog.xml"] = imported;
        c.ReloadAfterImport();
        c.OpenCategoryPage("Member");
        Assert.That(Rt.ToInt32(c.Host.Get(c.Host.Child("m_sortDropdown", c.MemberPage), "selectedIndex")), Is.EqualTo(1), "a member page made after the import has its sort");
        c.Host.Set(c.Host.Child("m_category"), "selectedIndex", 3);
        c.Host.Set(c.Host.Child("m_sortDropdown", c.MemberPage), "selectedIndex", 2);
        c.SaveTransform();
        Assert.That(Saved(folder), Is.EqualTo((3, 2)), "the player's own picks after the import");
        c.Host.Set(c.Host.Child("m_category"), "selectedIndex", 0);
        c.Close();
        Assert.That(Saved(folder), Is.EqualTo((0, 2)), "back on the tab of the import: a pick too");
    }

    /// <summary>InitializeGuildDialog outside a guild on each data set: the KMS client calls setupCategory(false) (@0x14196b2b9), the
    /// GMS2 client does not (its movie's configUI calls setupCategory() itself); the open leaves no runtime error and the category bar
    /// holds its tabs. On the GMS2 movie the KMS call is the "setupCategory is not a function" error.</summary>
    [Test, GameData]
    public void OpeningOutsideAGuildRunsTheCategorySetupOfItsOwnClient()
    {
        var p = TestData.Packs(RcGap.Data(DataSets.Var));
        var movies = TestData.Movies(p);
        var t = GameTables.Shared(p, "en");
        var c = new GuildDialogController(new GuildBook { Common = id => $"c{id:x}", CommonByKey = k => k, PlayerName = () => "Ma" })
        {
            Common = t.Common,
            CommonByKey = key => t.Common(key) ?? "",
            LevelByExp = t.GuildLevelByExp,
            PlayerName = () => "Ma",
            FeatureEnabled = _ => false,
            JobName = t.JobName,
            MapName = id => t.MapName(id) ?? id.ToString(),
            ImagePath = (_, _) => "x.png",
        };
        var (rt, pl) = movies.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        pl.StageW = 1920; pl.StageH = 1080;
        var h = new UiHost(pl, c, new UiModel(t));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        // The movie picks the call: the KMS movie's setupCategory takes the flag, the GMS2 movie's none. Nothing here names a
        // session, so a KMS server with GMS2 data (or the reverse) calls what the loaded movie has.
        Assert.That(c.MovieTakesCategoryFlag, Is.EqualTo(LobbyFeatures.LocaleOf(p) != "NA"));
        if (DataSets.Var == "MS2_GMS2_DATA") Assert.That(c.MovieTakesCategoryFlag, Is.False);
        for (int i = 0; i < 5; i++) pl.Tick();
        Assert.That(rt.Errors, Is.Empty);
        Assert.That(h.Child("m_category") is { } bar ? h.Get(h.Get(bar, "dataProvider"), "length") : null, Is.GreaterThan(0));
    }

    /// <summary>The open in a guild with feature 0x110 on (uiguilddialog.cpp:391-399): m_championshipIcon shows while
    /// CGameRule::IsGuildChampionshipOpen (the GuildChampionship game event runs) and hides when it is closed.</summary>
    [Test, GameData]
    public void TheChampionshipIconShowsWhileTheChampionshipIsOpen()
    {
        bool Shown(bool open)
        {
            var c = Load(InGuild(), before: d => { d.FeatureEnabled = id => id == 0x110; d.GuildChampionshipOpen = () => open; });
            Assert.That(c.Host.Child("m_championshipIcon"), Is.Not.Null, "the movie's icon");
            return Rt.ToBoolean(c.Host.Get(c.Host.Child("m_championshipIcon"), "visible"));
        }
        Assert.That((Shown(true), Shown(false)), Is.EqualTo((true, false)));
    }

    /// <summary>A book in a two-member guild whose grades give the master every right.</summary>
    internal static GuildBook InGuild()
    {
        var b = new GuildBook { Common = id => $"c{id:x}", CommonByKey = k => k, PlayerName = () => "Ma" };
        var info = new GuildInfo { Id = 7, Name = "Gd", MaxMembers = 50, MasterCharId = 12 };
        info.Members.Add(new GuildMember { Mode = 3, Grade = 0, Name = "Ma", CharId = 12, Level = 40, Triple = (0, 0, 0) });
        info.Grades.Add(new GuildGrade(0, "Master", 4095));
        info.Grades.Add(new GuildGrade(1, "Member", 8));
        b.Apply(new GuildMessage((byte)0) { GuildId = 7, Info = info });
        return b;
    }

    const string SkillBoxXml = "<ms2>" +
        "<guildBuff id=\"1\" level=\"1\" requireLevel=\"2\" upgradeCost=\"0\" cost=\"100\" duration=\"1\" cooltime=\"2\"/>" +
        "<guildBuff id=\"1\" level=\"2\" requireLevel=\"5\" upgradeCost=\"300\" cost=\"100\" duration=\"1\" cooltime=\"2\"/>" +
        "<guildBuff id=\"20000\" level=\"1\" requireLevel=\"2\" upgradeCost=\"0\" cost=\"1000\" duration=\"0\" cooltime=\"0\"/>" +
        "</ms2>";

    /// <summary>FUN_1413b8fe0's recall skill (guildmanager.cpp:773-782): the members less the own one; none left shows box 0xb5c
    /// and sends nothing; CanRecall(count) refusing sends nothing; passing sends Guild 0x5a with the skill id. The skill row is
    /// synthetic (a guild skill id, <= 10000, guilddef_2.cpp:380): no shipped guildbuff.xml row names the "recall" function.</summary>
    [Test]
    public void TheRecallSkillCountsTheMembersAndAsksCanRecallBeforeTheSend()
    {
        var sent = new List<IOutPacket>();
        var b = InGuild();
        b.Send = sent.Add;
        b.SkillTable = new Ms2.Formats.World.GuildSkillTable(System.Xml.Linq.XDocument.Parse("<ms2>" +
            "<guildBuff id=\"99\" level=\"1\" requireLevel=\"1\" upgradeCost=\"0\" cost=\"10\" duration=\"0\" cooltime=\"0\" functionName=\"recall\"/>" +
            "</ms2>"));
        b.LevelByExp = _ => 5;
        b.ServerTime = () => 1000;
        b.Info.Fund = 9999;
        b.Info.Skills.Add(new GuildSkillState(99, 1, 0));
        var boxes = new List<int>();
        var asked = new List<int>();
        b.CommonBox = boxes.Add;

        Assert.That(b.UseSkill(99), Is.False, "no session: no members counted");
        Assert.That((boxes.Single(), sent.Count), Is.EqualTo((RecallChecks.NoGuildMemberNotice, 0)));
        boxes.Clear();

        b.RecallMembers = () => 1;
        b.CanRecall = n => { asked.Add(n); return true; };
        Assert.That(b.UseSkill(99), Is.False);
        Assert.That((boxes.Single(), asked.Count, sent.Count), Is.EqualTo((RecallChecks.NoGuildMemberNotice, 0, 0)),
            "only the own member: box 0xb5c before CanRecall");

        b.RecallMembers = () => 3;
        b.CanRecall = n => { asked.Add(n); return false; };
        Assert.That(b.UseSkill(99), Is.False);
        Assert.That((asked.Single(), sent.Count), Is.EqualTo((2, 0)), "CanRecall gets the members less the own one");

        b.CanRecall = n => { asked.Add(n); return true; };
        Assert.That(b.UseSkill(99), Is.True);
        Assert.That(sent.Single(), Is.EqualTo(new GuildSkillUseRequest(99)));
    }

    /// <summary>OnGuildSkillUse / OnGuildMemberSkillUse / OnGuildSkillUpgrade (uiguilddialog.cpp): each callback opens a confirm box; only its yes sends.</summary>
    [Test]
    public void TheSkillCallbacksOpenConfirmBoxesAndOnlyYesSends()
    {
        var sent = new List<IOutPacket>();
        var b = InGuild();
        b.Send = sent.Add;
        b.SkillTable = new Ms2.Formats.World.GuildSkillTable(System.Xml.Linq.XDocument.Parse(SkillBoxXml));
        b.LevelByExp = _ => 5;
        b.ServerTime = () => 1000;
        b.Mesos = () => 5000;
        b.Level = () => 50;
        b.Info.Fund = 9999;
        b.Info.Skills.Add(new GuildSkillState(1, 1, 0));
        b.Info.Skills.Add(new GuildSkillState(20000, 1, 0));
        var c = new GuildDialogController(b) { CommonByKey = k => k, EffectText = (_, _, _) => "n", GroupText = n => n.ToString() };
        var boxes = new List<MessageBoxData>();
        c.ShowBox = boxes.Add;

        Assert.That(c.OnCallback("onGuildSkillUse", new object[] { 1.0 }), Is.True);
        Assert.That(c.OnCallback("onGuildMemberSkillUse", new object[] { 20000.0 }), Is.True);
        Assert.That(c.OnCallback("onGuildSkillUpgrade", new object[] { 1.0 }), Is.False);
        Assert.That(boxes, Has.Count.EqualTo(3));
        Assert.That(sent, Is.Empty, "opening a box sends nothing");
        foreach (var box in boxes) box.InvokeCallback(1, null);
        Assert.That(sent, Is.Empty, "no sends nothing");
        foreach (var box in boxes) box.InvokeCallback(0, null);
        Assert.That(sent.OfType<GuildSkillUseRequest>().Single().SkillId, Is.EqualTo(1));
        Assert.That(sent.OfType<GuildPersonalSkillUseRequest>().Single().SkillId, Is.EqualTo(20000));
        Assert.That(sent.OfType<GuildSkillUpgradeRequest>().Single().SkillId, Is.EqualTo(1));

        boxes.Clear();
        c.OnCallback("onGuildSkillUse", new object[] { 99.0 });
        c.OnCallback("onGuildMemberSkillUse", new object[] { 1.0 });
        Assert.That(boxes, Is.Empty, "no row, and a guild skill is not a personal one");
    }

    /// <summary>OnGuildSkillUse (uiguilddialog.cpp:1105): the box on show closes before the use box shows, so two clicks leave one box.</summary>
    [Test]
    public void TheUseBoxClosesTheShownBoxFirst()
    {
        var b = InGuild();
        b.SkillTable = new Ms2.Formats.World.GuildSkillTable(System.Xml.Linq.XDocument.Parse(SkillBoxXml));
        b.Info.Skills.Add(new GuildSkillState(1, 1, 0));
        var c = new GuildDialogController(b) { CommonByKey = k => k, EffectText = (_, _, _) => "n", GroupText = n => n.ToString() };
        var order = new List<string>();
        c.NextBox = () => order.Add("next");
        c.ShowBox = _ => order.Add("show");
        c.OnCallback("onGuildSkillUse", new object[] { 1.0 });
        c.OnCallback("onGuildSkillUse", new object[] { 1.0 });
        Assert.That(order, Is.EqualTo(new[] { "next", "show", "next", "show" }));
    }

    /// <summary>The guild page writes the duration with FormatTimeSpan (:2213), the member page with the short time text (:2324).</summary>
    [Test]
    public void ThePersonalSkillInfoUsesTheShortTimeText()
    {
        var b = InGuild();
        b.SkillTable = new Ms2.Formats.World.GuildSkillTable(System.Xml.Linq.XDocument.Parse(SkillBoxXml));
        var c = new GuildDialogController(b) { Common = id => "c" + id + ":{0}", CommonByKey = k => k + ":{0}", TimeSpanText = n => "span" + n };
        var s = b.SkillTable.Get(1, 1);
        Assert.That(c.SkillInfoText(s), Does.Contain("span60"));
        Assert.That(c.SkillInfoText(s, true), Does.Not.Contain("span"));
        Assert.That(c.SkillInfoText(s, true), Does.Contain("c2428:1"), "60 s is the one-minute text 0x97c");
    }

    /// <summary>UpdateSkillInfo's inputs are whole seconds, so it pushes once a second and a rebuild waits for the next one.</summary>
    [Test]
    [GameData]
    public void TheSkillInfoUpdateRunsOncePerServerSecond()
    {
        var b = InGuild();
        b.SkillTable = new Ms2.Formats.World.GuildSkillTable(System.Xml.Linq.XDocument.Parse(SkillBoxXml));
        long now = 1000;
        b.ServerTime = () => now;
        b.Level = () => 50;
        b.Info.Skills.Add(new GuildSkillState(1, 1, 990));      // running: 50 s of duration, 110 s of cooldown left
        var c = Load(b);
        int built = 0;
        c.EffectIcon = (_, _) => "icon.png";
        c.EffectText = (_, _, _) => { built++; return "n"; };
        c.OpenCategoryPage("Skill");
        int afterOpen = built;
        Assert.That(afterOpen, Is.GreaterThan(0));
        c.Tick();
        Assert.That(built, Is.EqualTo(afterOpen), "the skill is still running");
        b.Info.Skills[0] = new GuildSkillState(1, 1, 0);        // both times over, in the same second
        c.Tick();
        Assert.That(built, Is.EqualTo(afterOpen), "the same second: nothing is read again");
        now = 1001;
        c.Tick();
        Assert.That(built, Is.GreaterThan(afterOpen), "the next second sees the skill ran out and rebuilds the page");
    }

    /// <summary>CreateSkillPage / CreateMemberSkillPage (@0x14196a590, @0x14196a640): the pages are made on the category, the fund texts
    /// come from the guild fund and the player's mesos, and HideAllPages hides them. The rows go to the AS3 page, which this does not read.</summary>
    [Test]
    [GameData]
    public void TheSkillCategoriesMakeTheSkillPagesWithTheirFunds()
    {
        var b = InGuild();
        b.SkillTable = new Ms2.Formats.World.GuildSkillTable(System.Xml.Linq.XDocument.Parse(SkillBoxXml));
        b.Info.Fund = 12345; b.Info.EventFund = 678;
        b.Mesos = () => 4242;
        b.Level = () => 50;
        b.Info.Skills.Add(new GuildSkillState(1, 1, 0));
        var c = Load(b);
        c.GroupText = n => "g" + n;
        c.EffectIcon = (_, _) => "icon.png";
        c.OpenCategoryPage("Skill");
        Assert.That(c.SkillPage, Is.Not.Null);
        Assert.That(Rt.ToBoolean(c.Host.Get(c.SkillPage, "visible")), Is.True);
        Assert.That(c.Host.Get(c.Host.Child("m_guildFund", c.SkillPage), "text")?.ToString(), Is.EqualTo("g12345"));
        // the event fund text where the page has one (the GMS2 movie's guild_skill_page has no m_guildEventFund)
        if (c.Host.Child("m_guildEventFund", c.SkillPage) is { } eventFund && !Rt.IsNullish(eventFund))
            Assert.That(c.Host.Get(eventFund, "text")?.ToString(), Is.EqualTo("g678"));
        else Assert.That(c.Host.Child("m_guildFund", c.SkillPage), Is.Not.Null, "the page itself is the data's");
        c.OpenCategoryPage("MemberSkill");
        Assert.That(Rt.ToBoolean(c.Host.Get(c.SkillPage, "visible")), Is.False, "HideAllPages");
        Assert.That(c.SkillPage2, Is.Not.Null);
        Assert.That(c.SkillPage2, Is.Not.SameAs(c.SkillPage));
        Assert.That(c.Host.Get(c.Host.Child("m_guildFund", c.SkillPage2), "text")?.ToString(), Is.EqualTo("g4242"));
        b.Mesos = () => 99;                         // vfunc_oa0_11 (uiguilddialog.cpp:3224): the page follows the mesos
        c.OnStatus(StatusEvent.Meso);
        Assert.That(c.Host.Get(c.Host.Child("m_guildFund", c.SkillPage2), "text")?.ToString(), Is.EqualTo("g99"));
    }

    /// <summary>vfunc_26 (@0x1419617e0, uiguilddialog.cpp:340-367): the dialog drops every page it made, the skill pages and the event page
    /// among them, with the lists of the skills in use (m_1b0, m_1c0): the controller outlives its movie, so a page it kept would be
    /// the old movie's and the next open would show nothing.</summary>
    [Test]
    [GameData]
    public void ClosingTheDialogDropsTheSkillAndEventPages()
    {
        var b = InGuild();
        b.SkillTable = new Ms2.Formats.World.GuildSkillTable(System.Xml.Linq.XDocument.Parse(SkillBoxXml));
        b.Info.Skills.Add(new GuildSkillState(1, 1, 0));
        b.Mesos = () => 4242;
        b.Level = () => 50;
        var c = Load(b);
        c.EffectIcon = (_, _) => "icon.png";
        c.OpenCategoryPage("Skill");
        c.OpenCategoryPage("MemberSkill");
        c.OpenCategoryPage("Event");
        Assert.That(c.SkillPage, Is.Not.Null);
        Assert.That(c.SkillPage2, Is.Not.Null);
        Assert.That(c.EventPage, Is.Not.Null);
        c.Close();
        Assert.That(c.SkillPage, Is.Null, "m_skillPage");
        Assert.That(c.SkillPage2, Is.Null, "m_skillPage2");
        Assert.That(c.EventPage, Is.Null, "m_eventPage");
        Assert.That(c.PersonalActiveSkills, Is.Empty, "m_1c0");
    }

    /// <summary>FUN_14196f830 / FUN_141975c80 (@0x14196f830, @0x141975c80): a personal skill whose own effect still runs
    /// (AdditionalCli::GetRemainTicks / 1000 of the first record of its effect id and level) is in use, is kept in m_1c0 and is
    /// pushed once a second; the first one that ran out rebuilds the page.</summary>
    [Test]
    [GameData]
    public void ThePersonalSkillShowsTheRemainingTimeOfItsOwnEffect()
    {
        var b = InGuild();
        b.SkillTable = new Ms2.Formats.World.GuildSkillTable(System.Xml.Linq.XDocument.Parse(
            "<ms2><guildBuff id=\"20000\" level=\"1\" requireLevel=\"1\" upgradeCost=\"0\" cost=\"10\" duration=\"2\" cooltime=\"0\" " +
            "additionalEffectId=\"900\" additionalEffectLevel=\"3\"/></ms2>"));
        b.Info.Skills.Add(new GuildSkillState(20000, 1, 0));
        b.Mesos = () => 5000;
        b.Level = () => 50;
        uint remainMs = 90500;
        var asked = new List<(uint, ushort)>();
        b.OwnEffectRemainTicks = (id, level) => { asked.Add((id, level)); return remainMs; };
        var c = Load(b);
        int built = 0;
        c.EffectIcon = (_, _) => "icon.png";
        c.EffectText = (_, _, _) => { built++; return "n"; };
        c.OpenCategoryPage("MemberSkill");
        Assert.That(asked.Distinct(), Is.EqualTo(new[] { (900u, (ushort)3) }), "the effect of the skill row, not the skill id");
        Assert.That(c.PersonalActiveSkills, Is.EqualTo(new[] { 20000 }), "90 s left: in use");
        int afterOpen = built;
        c.Tick();
        Assert.That(built, Is.EqualTo(afterOpen), "still running: the page is not rebuilt");
        remainMs = 500;                                 // under a second: GetRemainTicks / 1000 = 0
        c.Tick();
        Assert.That(built, Is.GreaterThan(afterOpen), "ran out: the page is rebuilt");
        Assert.That(c.PersonalActiveSkills, Is.Empty);
    }

    /// <summary>The per-frame walk of m_1c0 (FUN_141975c80, run by Tick while a personal skill runs) allocates nothing once the
    /// second's rows are pushed: the ids are a list walked by index, not a tree enumerated each frame.</summary>
    [Test]
    [GameData]
    public void TheRunningPersonalSkillWalkAllocatesNothingPerFrame()
    {
        var b = InGuild();
        b.SkillTable = new Ms2.Formats.World.GuildSkillTable(System.Xml.Linq.XDocument.Parse(
            "<ms2><guildBuff id=\"20000\" level=\"1\" requireLevel=\"1\" upgradeCost=\"0\" cost=\"10\" duration=\"2\" cooltime=\"0\" " +
            "additionalEffectId=\"900\" additionalEffectLevel=\"3\"/></ms2>"));
        b.Info.Skills.Add(new GuildSkillState(20000, 1, 0));
        b.Mesos = () => 5000;
        b.Level = () => 50;
        b.OwnEffectRemainTicks = (_, _) => 90500;
        var c = Load(b);
        c.EffectIcon = (_, _) => "icon.png";
        c.EffectText = (_, _, _) => "n";
        c.OpenCategoryPage("MemberSkill");
        Assert.That(c.PersonalActiveSkills, Is.EqualTo(new[] { 20000 }));
        for (int i = 0; i < 50; i++) c.UpdatePersonalSkillInfo();          // warm up: the first call pushes the second's rows
        long least = long.MaxValue;
        for (int round = 0; round < 5; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) c.UpdatePersonalSkillInfo();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.LessThan(100 * 8), "bytes over 100 frames");
    }

    /// <summary>A personal skill without a running effect stays idle, and a record at another level does not count.</summary>
    [Test]
    [GameData]
    public void ThePersonalSkillWithoutARunningEffectIsNotInUse()
    {
        var b = InGuild();
        b.SkillTable = new Ms2.Formats.World.GuildSkillTable(System.Xml.Linq.XDocument.Parse(
            "<ms2><guildBuff id=\"20000\" level=\"1\" requireLevel=\"1\" upgradeCost=\"0\" cost=\"10\" duration=\"2\" cooltime=\"0\" " +
            "additionalEffectId=\"900\" additionalEffectLevel=\"3\"/></ms2>"));
        b.Info.Skills.Add(new GuildSkillState(20000, 1, 0));
        b.Level = () => 50;
        var c = Load(b);
        c.EffectIcon = (_, _) => "icon.png";
        c.OpenCategoryPage("MemberSkill");
        Assert.That(c.PersonalActiveSkills, Is.Empty);
    }

    const string EventXml = "<ms2><guildEvent id=\"1\" mapCode=\"2000001\" imagePath=\"a.png\"/><guildEvent id=\"2\" mapCode=\"2000002\" imagePath=\"b.png\"/></ms2>";

    static void Click(GuildDialogController c, object button) =>
        c.Host.Player.Call(button, "dispatchEvent", new object[] { c.Host.RT.GetClass("flash.events.Event").Construct("buttonClick", false, false) });

    /// <summary>CreateEventPage / FUN_141970900 / PurgeExpiredRequests (@0x14196a6f0, @0x141970900, @0x1419760c0): the page is made on the category,
    /// each open custom event waits 30 seconds after its time, and once the tick passes the rows are rebuilt.</summary>
    [Test]
    [GameData]
    public void TheEventCategoryMakesThePageAndRebuildsTheRowsWhenAnOpenEventExpires()
    {
        var b = InGuild();
        b.ServerTime = () => 1000;
        b.Info.CustomEvents.Add((1, 990));      // open: 990 + 30 > 1000, expires 20 s on
        b.Info.CustomEvents.Add((2, 900));      // closed
        var c = Load(b);
        uint tick = 5000;
        int built = 0;
        c.TickCount = () => tick;
        c.Events = new Ms2.Formats.World.GuildEventTable(System.Xml.Linq.XDocument.Parse(EventXml));
        c.FieldCapacity = _ => { built++; return 10; };
        c.OpenCategoryPage("Event");
        Assert.That(c.EventPage, Is.Not.Null);
        Assert.That(Rt.ToBoolean(c.Host.Get(c.EventPage, "visible")), Is.True);
        Assert.That(built, Is.EqualTo(2), "a row per event");
        Assert.That(c.EventRequestCount, Is.EqualTo(1), "only the open event waits");
        tick = 5000 + 19_999; c.Tick();
        Assert.That(built, Is.EqualTo(2), "not expired yet");
        tick = 5000 + 20_001; c.Tick();
        Assert.That(built, Is.EqualTo(4), "expired: the rows are rebuilt");
        Assert.That(c.EventRequestCount, Is.EqualTo(1), "the server time is fixed, so the event is open again");
        c.OpenCategoryPage("Skill");
        Assert.That(Rt.ToBoolean(c.Host.Get(c.EventPage, "visible")), Is.False, "HideAllPages");
    }

    /// <summary>FUN_141970900: a row whose custom event or field is missing ends the build (no buildGuildEvent, no later row).</summary>
    [Test]
    [GameData]
    public void AnEventWithoutACustomEventOrAFieldEndsTheBuild()
    {
        var b = InGuild();
        b.Info.CustomEvents.Add((2, 0));
        var c = Load(b);
        int asked = 0;
        c.Events = new Ms2.Formats.World.GuildEventTable(System.Xml.Linq.XDocument.Parse(EventXml));
        c.FieldCapacity = _ => { asked++; return null; };
        c.OpenCategoryPage("Event");
        Assert.That(asked, Is.EqualTo(0), "event 1 has no custom event: the loop returns before the field");
        Assert.That(c.EventRequestCount, Is.EqualTo(0));
    }

    /// <summary>Captures the rows of buildGuildEvent; each call adds the rows (id, eventName, eventDesc, state,
    /// isOpenTag) to the list.</summary>
    static List<List<(object Id, object Name, object Desc, object State, object Open)>> CaptureBuilds(GuildDialogController c)
    {
        var calls = new List<List<(object, object, object, object, object)>>();
        c.EventRowsBuilt += list => calls.Add(list.Select(row => (c.Host.Get(row, "id"), c.Host.Get(row, "eventName"), c.Host.Get(row, "eventDesc"),
            c.Host.Get(row, "state"), c.Host.Get(row, "isOpenTag"))).ToList());
        return calls;
    }

    /// <summary>FUN_141970900: the row's name is string table 3 of the map code, its description table 0x26 of the event id, the open event is
    /// state 1 and tagged open (a swap of the two tables, or of the state, fails).</summary>
    [Test]
    [GameData]
    public void TheRowsTakeTheirNameFromTable3AndTheirDescriptionFromTable38()
    {
        var b = InGuild();
        b.ServerTime = () => 1000;
        b.Info.CustomEvents.Add((1, 990));
        b.Info.CustomEvents.Add((2, 900));
        var c = Load(b);
        c.StringTableText = (t, id) => $"{t}:{id}";
        c.TickCount = () => 5000;
        c.Events = new Ms2.Formats.World.GuildEventTable(System.Xml.Linq.XDocument.Parse(EventXml));
        c.FieldCapacity = _ => 10;
        c.OpenCategoryPage("Event");
        var calls = CaptureBuilds(c);
        b.Apply(new Ms2.Net.Packets.GuildMessage((byte)0x38) { Name = "x", EventId = 1, EventTime = 990 });
        var rows = calls.Single();
        Assert.That(rows.Select(r => (Convert.ToInt32(r.Id), r.Name?.ToString(), r.Desc?.ToString(), Convert.ToInt32(r.State), Rt.ToBoolean(r.Open))),
            Is.EqualTo(new[] { (1, "3:2000001", "38:1", 1, true), (2, "3:2000002", "38:2", 0, false) }));
    }

    /// <summary>FUN_141970900: both custom events exist and the field of event 1 is unknown: the field is asked once and no row is built.</summary>
    [Test]
    [GameData]
    public void AnUnknownFieldEndsTheBuildAfterOneAskAndWithoutTheInvoke()
    {
        var b = InGuild();
        b.Info.CustomEvents.Add((1, 0));
        b.Info.CustomEvents.Add((2, 0));
        var c = Load(b);
        c.Events = new Ms2.Formats.World.GuildEventTable(System.Xml.Linq.XDocument.Parse(EventXml));
        c.FieldCapacity = _ => 10;
        c.OpenCategoryPage("Event");
        var calls = CaptureBuilds(c);
        int asked = 0;
        c.FieldCapacity = _ => { asked++; return null; };
        b.Apply(new Ms2.Net.Packets.GuildMessage((byte)0x38) { Name = "x", EventId = 1, EventTime = 0 });
        Assert.That(asked, Is.EqualTo(1));
        Assert.That(calls, Is.Empty);
    }

    /// <summary>PurgeExpiredRequests: the row expires when the tick passes it; at exactly the expire tick (strict less-than) nothing is rebuilt.</summary>
    [Test]
    [GameData]
    public void ATickExactlyAtTheExpireTimeRebuildsNothing()
    {
        var b = InGuild();
        b.ServerTime = () => 1000;
        b.Info.CustomEvents.Add((1, 990));
        b.Info.CustomEvents.Add((2, 900));
        var c = Load(b);
        uint tick = 5000;
        c.TickCount = () => tick;
        c.Events = new Ms2.Formats.World.GuildEventTable(System.Xml.Linq.XDocument.Parse(EventXml));
        c.FieldCapacity = _ => 10;
        c.OpenCategoryPage("Event");
        var calls = CaptureBuilds(c);
        tick = 25000; c.Tick();
        Assert.That(calls, Is.Empty, "expire = 5000 + (30 - 10) * 1000");
        tick = 25001; c.Tick();
        Assert.That(calls, Has.Count.EqualTo(1));
    }

    /// <summary>The vs game modes 0x76 and 0x77 reach the open dialog's UpdateEventButtons (FUN_141968140): the button follows the registration.</summary>
    [Test]
    [GameData]
    public void TheVsGameModesUpdateTheOpenDialogsButtons()
    {
        var b = InGuild();
        var c = Load(b);
        c.FeatureEnabled = _ => true;
        c.OpenCategoryPage("Event");
        var (reg, unreg) = c.EventButtons;
        Assert.That(Rt.ToBoolean(c.Host.Get(reg, "visible")), Is.True);
        b.Apply(new Ms2.Net.Packets.GuildMessage((byte)0x76) { Accepted = true });
        Assert.That(Rt.ToBoolean(c.Host.Get(unreg, "visible")), Is.True);
        Assert.That(Rt.ToBoolean(c.Host.Get(reg, "visible")), Is.False);
        b.Apply(new Ms2.Net.Packets.GuildMessage((byte)0x77) { Value = 5 });
        Assert.That(Rt.ToBoolean(c.Host.Get(reg, "visible")), Is.True, "0x77 clears the registration");
    }

    /// <summary>UpdateEventButtons (@0x1419761f0) and the click handlers (@0x141976380, @0x1419763d0): both hidden without feature 0x78; else the
    /// register button, or the unregister button once registered; each click sends its mode.</summary>
    [Test]
    [GameData]
    public void TheEventButtonsFollowTheFeatureAndTheRegistrationAndSendTheirModes()
    {
        var b = InGuild();
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        b.Send = sent.Add;
        var c = Load(b);
        bool on = false;
        c.FeatureEnabled = _ => on;
        c.OpenCategoryPage("Event");
        var (reg, unreg) = c.EventButtons;
        Assert.That(reg, Is.Not.Null);
        Assert.That(Rt.ToBoolean(c.Host.Get(reg, "visible")), Is.False);
        Assert.That(Rt.ToBoolean(c.Host.Get(unreg, "visible")), Is.False);
        on = true; c.UpdateEventButtons();
        Assert.That(Rt.ToBoolean(c.Host.Get(reg, "visible")), Is.True);
        Assert.That(Rt.ToBoolean(c.Host.Get(unreg, "visible")), Is.False);
        Click(c, reg);
        Assert.That(sent.OfType<Ms2.Net.Packets.GuildVsGameRegisterRequest>().Count(), Is.EqualTo(1));
        b.Info.F354 = true; c.UpdateEventButtons();
        Assert.That(Rt.ToBoolean(c.Host.Get(reg, "visible")), Is.False);
        Assert.That(Rt.ToBoolean(c.Host.Get(unreg, "visible")), Is.True);
        Click(c, unreg);
        Assert.That(sent.OfType<Ms2.Net.Packets.GuildVsGameUnregisterRequest>().Count(), Is.EqualTo(1));
    }

    /// <summary>The data's guild events (guildevent.xml): each one has a map name (string table 3), a description (table 0x26) and a field
    /// capacity, so the page's rows build whole.</summary>
    [Test]
    [GameData]
    public void TheDataGuildEventsHaveNamesDescriptionsAndFields()
    {
        Load(InGuild());
        var ev = new Ms2.Formats.World.GuildEventTable(packs);
        Assert.That(ev.Count, Is.GreaterThan(0));
        foreach (int id in ev.Ids())
        {
            var e = ev.Get(id);
            Assert.That(tables.StringTableText(3, e.MapCode), Is.Not.Empty, "map name of " + e.MapCode);
            Assert.That(tables.StringTableText(0x26, e.Id), Is.Not.Empty, "description of " + e.Id);
            Assert.That(Ms2.Formats.World.FieldData.FindById(packs, e.MapCode)?.Capacity, Is.GreaterThan(0), "capacity of " + e.MapCode);
        }
    }

    /// <summary>CreateManagePage (@0x14196a1b0): the page is made on the category and hidden by the other categories. The rows it gets
    /// (grades, members) go to the AS3 page, which this does not read.</summary>
    [Test]
    [GameData]
    public void TheManagerCategoryMakesThePageAndTheOthersHideIt()
    {
        var b = InGuild();
        var c = Load(b);
        c.OpenCategoryPage("Manager");
        Assert.That(c.ManagePage, Is.Not.Null);
        Assert.That(Rt.ToBoolean(c.Host.Get(c.ManagePage, "visible")), Is.True);
        c.OpenCategoryPage("Event");
        Assert.That(Rt.ToBoolean(c.Host.Get(c.ManagePage, "visible")), Is.False, "HideAllPages");
        c.OpenCategoryPage("Manager");
        Assert.That(Rt.ToBoolean(c.Host.Get(c.ManagePage, "visible")), Is.True);
    }

    const string HouseTableXml = "<ms2><guildHouse level='1' theme='1' stringKey='4' areaSize='25' facility='11,12,13' imagePath='h.png'/></ms2>";
    const string NpcTableXml = "<ms2>" +
        "<npc type='goods' level='1' upgradeCost='0' requireGuildLevel='2' requireHouseLevel='1' stringKey='6'/>" +
        "<npc type='goods' level='2' upgradeCost='900' requireGuildLevel='3' requireHouseLevel='2' stringKey='6'/>" +
        "<npc type='equip' level='1' upgradeCost='5' requireGuildLevel='1' requireHouseLevel='1' stringKey='7'/></ms2>";

    static (GuildDialogController c, List<IReadOnlyList<object>> npc, List<IReadOnlyList<object>> fac) HousePage(GuildBook b, bool feature = true)
    {
        b.Houses = new Ms2.Formats.World.GuildHouseTable(System.Xml.Linq.XDocument.Parse(HouseTableXml));
        b.Npcs = new Ms2.Formats.World.GuildNpcTable(System.Xml.Linq.XDocument.Parse(NpcTableXml));
        var c = Load(b);
        c.FeatureEnabled = id => feature && id == 0x5b;
        c.StringTableText = (t, id) => $"{t}:{id}";
        var npc = new List<IReadOnlyList<object>>(); var fac = new List<IReadOnlyList<object>>();
        c.NpcRowsBuilt += r => npc.Add(r.ToList()); c.HouseFacilityRowsBuilt += r => fac.Add(r.ToList());
        return (c, npc, fac);
    }

    /// <summary>CreateHousePage / FUN_141971490 / FUN_141971ac0: the page is made on the category, hidden by the others, and does nothing
    /// without feature 0x5b.</summary>
    [Test]
    [GameData]
    public void TheHouseCategoryMakesThePageAndTheOthersHideItAndNoFeatureDoesNothing()
    {
        var (c, npc, fac) = HousePage(InGuild());
        c.OpenCategoryPage("House");
        Assert.That(c.HousePage, Is.Not.Null);
        Assert.That(Rt.ToBoolean(c.Host.Get(c.HousePage, "visible")), Is.True);
        Assert.That(npc.Count, Is.EqualTo(1));
        Assert.That(fac.Count, Is.EqualTo(1));
        c.OpenCategoryPage("Event");
        Assert.That(Rt.ToBoolean(c.Host.Get(c.HousePage, "visible")), Is.False);

        var (off, npc2, fac2) = HousePage(InGuild(), false);
        off.OpenCategoryPage("House");
        Assert.That(npc2.Count + fac2.Count, Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void TheFacilityRowsPairTheNamesFromTable0x37()
    {
        var (c, _, fac) = HousePage(InGuild());
        c.OpenCategoryPage("House");
        var rows = fac.Single();
        Assert.That(rows.Count, Is.EqualTo(2));
        Assert.That(c.Host.Get(rows[0], "facility1"), Is.EqualTo("55:11"));
        Assert.That(c.Host.Get(rows[0], "facility2"), Is.EqualTo("55:12"));
        Assert.That(c.Host.Get(rows[1], "facility1"), Is.EqualTo("55:13"));
    }

    [Test]
    [GameData]
    public void TheNpcRowsHoldTheNextLevelsConditionsAndTheMasterRuleAndMaxAtTheTop()
    {
        var b = InGuild();
        b.LevelByExp = _ => 2;
        var (c, npc, _) = HousePage(b);
        c.OpenCategoryPage("House");
        var rows = npc.Last();
        object Row(int kind) => rows.First(r => Convert.ToInt32(c.Host.Get(r, "type")) == kind);
        Assert.That(rows.Count, Is.EqualTo(2));
        // goods (kind 2) at level 0: the next row is level 1 (guild level 2, house level 1, cost 0): upgradable by the master
        Assert.That(Rt.ToBoolean(c.Host.Get(Row(2), "canUpgrade")), Is.True);
        Assert.That(c.Host.Get(Row(2), "upgradeCost"), Is.EqualTo(tables.Common("s_guild_ui_house_npc_upgrade_nocost") ?? ""));
        // equip (kind 1): the guild level reaches it too
        Assert.That(Rt.ToBoolean(c.Host.Get(Row(1), "canUpgrade")), Is.True);
        // goods at level 2 is the top: MAX and no upgrade
        b.Apply(new GuildMessage((byte)0x3b) { Name = "Ma", NpcKind = 2, NpcLevel = 2 });
        var top = npc.Last().First(r => Convert.ToInt32(c.Host.Get(r, "type")) == 2);
        Assert.That(c.Host.Get(top, "condition"), Is.EqualTo("MAX"));
        Assert.That(c.Host.Get(top, "upgradeCost"), Is.EqualTo("MAX"));
        Assert.That(Rt.ToBoolean(c.Host.Get(top, "canUpgrade")), Is.False);
    }

    [Test]
    [GameData]
    public void OnlyTheMasterCanUpgradeAnNpc()
    {
        var b = InGuild();
        b.LevelByExp = _ => 3;
        b.Info.MasterCharId = 99;
        var (c, npc, _) = HousePage(b);
        c.OpenCategoryPage("House");
        Assert.That(npc.Last().Select(r => Rt.ToBoolean(c.Host.Get(r, "canUpgrade"))), Is.All.False);
    }

    [Test]
    [GameData]
    public void ALowGuildOrHouseLevelBlocksTheUpgrade()
    {
        var b = InGuild();
        b.LevelByExp = _ => 1;                     // goods level 1 needs guild level 2
        var (c, npc, _) = HousePage(b);
        c.OpenCategoryPage("House");
        var goods = npc.Last().First(r => Convert.ToInt32(c.Host.Get(r, "type")) == 2);
        Assert.That(Rt.ToBoolean(c.Host.Get(goods, "canUpgrade")), Is.False, "guild level 1 < 2");
        b.LevelByExp = _ => 3;
        b.Apply(new GuildMessage((byte)0x3b) { Name = "Ma", NpcKind = 2, NpcLevel = 1 });   // next is level 2: house level 2 needed
        goods = npc.Last().First(r => Convert.ToInt32(c.Host.Get(r, "type")) == 2);
        Assert.That(Rt.ToBoolean(c.Host.Get(goods, "canUpgrade")), Is.False, "house level 1 < 2");
        b.Apply(new GuildMessage((byte)0x39) { Name = "Ma", HouseLevel = 2, HouseTheme = 1 });
        goods = npc.Last().First(r => Convert.ToInt32(c.Host.Get(r, "type")) == 2);
        Assert.That(Rt.ToBoolean(c.Host.Get(goods, "canUpgrade")), Is.True);
    }

    /// <summary>onEventOpen (uiguilddialog.cpp:1164) and onEventJoin (:1173) pop the event id into the open (mode 0x63) and the join
    /// (mode 0x64) sends; both end the client's chain without a return 1.</summary>
    [Test]
    public void TheEventCallbacksOpenAndJoinTheEventOfTheId()
    {
        var sent = new List<IOutPacket>();
        var b = InGuild();
        b.Send = sent.Add;
        b.ServerTime = () => 200_000;
        b.Info.CreateTime = 0;
        b.Info.CustomEvents.Add((1, 100));
        b.Info.CustomEvents.Add((2, 199_990));
        b.Events = new Ms2.Formats.World.GuildEventTable(System.Xml.Linq.XDocument.Parse(EventXml));
        var c = new GuildDialogController(b);
        Assert.That(c.OnCallback("onEventOpen", new object[] { 1.0 }), Is.False);
        Assert.That(c.OnCallback("onEventJoin", new object[] { 2.0 }), Is.False);
        Assert.That(c.OnCallback("onEventJoin", Array.Empty<object>()), Is.False);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GuildEventOpenRequest(1), new GuildEventJoinRequest(2) }));
    }

    /// <summary>Every guild event of the data (guildevent.xml): its open sends mode 0x63 with its id when closed, its join mode 0x64
    /// when open and the player stands outside its map, and none in its map.</summary>
    [Test]
    [GameData]
    public void EveryDataEventOpensAndJoinsByItsId()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        var events = new Ms2.Formats.World.GuildEventTable(packs);
        Assert.That(events.Count, Is.GreaterThan(0), DataSets.Name);
        int checkedEvents = 0;
        foreach (int id in events.Ids())
        {
            var sent = new List<IOutPacket>();
            var b = InGuild();
            b.Send = sent.Add;
            b.Events = events;
            b.ServerTime = () => 200_000;
            b.Info.CustomEvents.Add((id, 100));
            Assert.That(b.OpenEvent(id), Is.True, $"{DataSets.Name} {id}");
            b.Info.CustomEvents.Clear();
            b.Info.CustomEvents.Add((id, 199_990));
            b.FieldId = () => events.Get(id).MapCode;
            Assert.That(b.JoinEvent(id), Is.False, $"{DataSets.Name} {id} in its map");
            b.FieldId = () => null;
            Assert.That(b.JoinEvent(id), Is.True, $"{DataSets.Name} {id}");
            Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GuildEventOpenRequest(id), new GuildEventJoinRequest(id) }));
            checkedEvents++;
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {checkedEvents} guild events");
    }

    /// <summary>OnClickEnterHouse (uiguilddialog.cpp:675) runs the house enter, OpenUpgradePopup (:1182) asks for the upgrade dialog,
    /// OnUpgradeNpc (:1187) opens the npc's yes / no box (the first-level text at level 0), whose yes alone sends the upgrade; no box
    /// past the top level.</summary>
    [Test]
    public void TheHouseCallbacksEnterAskTheUpgradeDialogAndBoxTheNpcUpgrade()
    {
        var sent = new List<IOutPacket>();
        var b = InGuild();
        b.Send = sent.Add;
        b.LevelByExp = _ => 5;
        b.Info.Fund = 1000;
        b.LocalPlayer = () => (false, false);
        b.Houses = new Ms2.Formats.World.GuildHouseTable(System.Xml.Linq.XDocument.Parse("<ms2><guildHouse level=\"1\" theme=\"1\" fieldID=\"80000001\"/></ms2>"));
        b.Npcs = new Ms2.Formats.World.GuildNpcTable(System.Xml.Linq.XDocument.Parse(
            "<ms2><npc type=\"goods\" level=\"1\" upgradeCost=\"10\" stringKey=\"7\"/><npc type=\"goods\" level=\"2\" upgradeCost=\"1200\" stringKey=\"7\"/></ms2>"));
        var c = new GuildDialogController(b) { CommonByKey = k => k + "{0}{1}{2}", StringTableText = (t, k) => $"{t}:{k}", GroupText = n => n.ToString() };
        var boxes = new List<MessageBoxData>();
        c.ShowBox = boxes.Add;
        int upgrade = 0;
        c.UpgradePopupRequested += () => upgrade++;

        Assert.That(c.OnCallback("onClickEnterHouse", Array.Empty<object>()), Is.True);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GuildHouseEnterRequest() }));
        Assert.That(c.OnCallback("openUpgradePopup", Array.Empty<object>()), Is.True);
        Assert.That(upgrade, Is.EqualTo(1));

        sent.Clear();
        Assert.That(c.OnCallback("onUpgradeNpc", new object[] { 2.0 }), Is.True);
        Assert.That(boxes.Single().Msg, Is.EqualTo("s_guild_ui_house_npc_upgrade_popup_first63:7{1}{2}"));
        boxes.Single().InvokeCallback(1, null);
        Assert.That(sent, Is.Empty, "no sends nothing");
        boxes.Single().InvokeCallback(0, null);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GuildNpcUpgradeRequest(2) }));

        b.Info.Npcs.Add((2, 1));
        boxes.Clear();
        c.OnCallback("onUpgradeNpc", new object[] { 2.0 });
        Assert.That(boxes.Single().Msg, Is.EqualTo("s_guild_ui_house_npc_upgrade_popup120063:72"));
        b.Info.Npcs[0] = (2, 2);
        boxes.Clear();
        c.OnCallback("onUpgradeNpc", new object[] { 2.0 });
        Assert.That(boxes, Is.Empty, "the top level has no next row");
    }

    [Test]
    public void TheMemberPopupCallbackRaisesTheMemberFoundByName()
    {
        // OnGuildMemberPopupMenu (uiguilddialog.cpp:811): x, y, the name; a name not in the guild opens nothing
        var c = new GuildDialogController(InGuild());
        var seen = new List<(float, float, string)>();
        c.MemberPopupRequested += (x, y, m) => seen.Add((x, y, m.Name));
        Assert.That(c.OnCallback("OnGuildMemberPopupMenu", new object[] { 10.0, 20.0, "Ma" }), Is.True);
        c.OnCallback("OnGuildMemberPopupMenu", new object[] { 10.0, 20.0, "Nobody" });
        Assert.That(seen, Is.EqualTo(new[] { (10f, 20f, "Ma") }));
    }

    [Test]
    public void TheDungeonButtonOpensTheDungeonRoomWindowWithTheGuildGroupType()
    {
        // onOpenDungeonDialog (uiguilddialog.cpp:1230): the window opens with SetGroupType(6)
        var c = new GuildDialogController(InGuild());
        var seen = new List<int>();
        c.OpenDungeonRoomDialog = seen.Add;
        Assert.That(c.OnCallback("onOpenDungeonDialog", Array.Empty<object>()), Is.True);
        Assert.That(seen, Is.EqualTo(new[] { GuildDialogController.DungeonRoomGroupType }));
        Assert.That(GuildDialogController.DungeonRoomGroupType, Is.EqualTo(6));
    }

    [Test]
    public void TheRankButtonsOpenTheRankingDialogOrThePage()
    {
        // OnClickOpenMayview / OnOpenGuildRank / OnViewPvpRank: feature 0x3f the dialog's category, else 0x3b the page
        var c = new GuildDialogController(InGuild());
        var seen = new List<string>();
        c.RankingRequested += k => seen.Add($"dialog {k}");
        c.RankPageRequested += u => seen.Add(u);
        var on = new HashSet<int>();
        c.FeatureEnabled = on.Contains;
        string[] names = { "OnClickOpenMayview", "OnOpenGuildRank", "OnViewPvpRank" };
        foreach (var n in names) Assert.That(c.OnCallback(n, Array.Empty<object>()), Is.True);
        Assert.That(seen, Is.Empty);
        on.Add(0x3b);
        foreach (var n in names) c.OnCallback(n, Array.Empty<object>());
        on.Add(0x3f);
        foreach (var n in names) c.OnCallback(n, Array.Empty<object>());
        Assert.That(seen, Is.EqualTo(new[] { "maview:/Rank/Guild", "maview:/Rank/Guild?tp=realtime", "maview:/Rank/GuildPVP?tp=realtime",
            "dialog 1", "dialog 1", "dialog 5" }));
    }

    [Test]
    [GameData]
    public void TheAttendBackgroundFollowsCanAttendAndTheDonateClickShowsThePopupOrTheMaxBox()
    {
        const long now = 1_795_262_400;
        var b = InGuild();
        b.ServerTime = () => now;
        var me = b.FindMemberByName("Ma");
        me.Fd8 = now - 60;                              // attended today
        var c = Load(b);
        Assert.That(tables.GuildProperties.Values.Any(p => p.FundMax > 0 && p.DonationMax > 0), Is.True, "GuildProperty.xml fundMax / donationMax");
        Assert.That(tables.GuildProperties.Values.All(p => p.Capacity > 0), Is.True, "GuildProperty.xml capacity");
        Assert.That(tables.GuildDonateMeso, Is.GreaterThan(0));
        var h = c.Host;
        var attend = h.Child("m_attendBG");
        Assert.That(attend, Is.Not.Null);
        Assert.That(Rt.ToBoolean(h.Get(attend, "visible")), Is.False);

        var boxes = new List<string>();
        c.ShowBox = d => boxes.Add(d.Msg);
        b.LevelByExp = _ => 1;
        b.Property = _ => new GuildProperty(1_000_000, 2);
        Assert.That(c.OnCallback("onClickDonate", Array.Empty<object>()), Is.True);
        Assert.That(boxes, Is.Empty);
        me.Ff0 = 2; me.Ff8 = now - 60;
        Assert.That(c.OnCallback("onClickDonate", Array.Empty<object>()), Is.True);
        Assert.That(boxes.Single(), Is.EqualTo(c.CommonByKey("s_guild_err_donateMax")));
        b.Property = _ => null;
        Assert.That(c.OnCallback("onClickDonate", Array.Empty<object>()), Is.False, "no property is the client's return 0");
    }

    [Test]
    [GameData]
    public void TheGradeEditSendsTheChangedGradesAndBoxesTheRefusedNames()
    {
        // OnChangeGrade (uiguilddialog.cpp:931): an unchanged grade is skipped, a refused name is a line of 0x423 in the
        // box 0x422 (an empty refusal adds no line), a changed grade is SendGuildMode67; a row past the grades is skipped
        var b = InGuild();
        var sent = new List<IOutPacket>();
        b.Send = sent.Add;
        b.CheckGradeName = n => n == "Bad" ? "ban" : n == "Hush" ? "" : null;
        var c = Load(b);
        var boxes = new List<MessageBoxData>();
        c.ShowBox = boxes.Add;
        var h = c.Host;
        AsArray Rows(params (string name, int auth)[] rows)
        {
            var a = new AsArray();
            a.Items.AddRange(rows.Select(r => (object)h.Obj(("gradeName", r.name), ("gradeAuth", r.auth))));
            return a;
        }

        Assert.That(c.OnCallback("OnChangeGrade", new object[] { Rows(("Master", 4095), ("Mem2", 8), ("Extra", 1)) }), Is.False);
        Assert.That(sent, Is.EqualTo(new[] { new GuildGradeRequest(1, new GuildGrade(1, "Mem2", 8)) }));
        Assert.That(boxes, Is.Empty);

        c.OnCallback("OnChangeGrade", new object[] { Rows(("Bad", 4095), ("Hush", 8)) });
        Assert.That(sent.Count, Is.EqualTo(1));
        var t = tables;
        Assert.That(boxes.Single().Msg, Is.EqualTo(ClientFormat.Format(t.Common(0x422), ClientFormat.Format(t.Common(0x423), "Master", "ban"))));

        b.PlayerName = () => "Bo";                      // not the master: SendGuildMode67 sends nothing
        c.OnCallback("OnChangeGrade", new object[] { Rows(("Master", 4095), ("Mem3", 8)) });
        Assert.That(sent.Count, Is.EqualTo(1));
    }

    static GuildJoinRequestForGuild Request(long id) => new() { Id = id, GuildId = 7, CharId = 13, Name = $"bo{id}", Job = 200, Level = 20 };

    /// <summary>UpdateGuildInfo (uiguilddialog.cpp:1761-1812) sets the member count on the accept page too, with no info page made.</summary>
    [Test]
    [GameData]
    public void TheAcceptPagesMemberCountFollowsAMemberWhoLeft()
    {
        var b = InGuild();
        b.Info.Members.Add(new GuildMember { Mode = 3, Grade = 1, Name = "bo", CharId = 13, Level = 20, Triple = (0, 0, 0) });
        var c = Load(b);
        c.Common = id => id == 1000 ? "{0}/{1}" : "";
        c.OpenCategoryPage("AcceptMember");
        string Count() => c.Host.Get(c.Host.Child("m_memberCountText", c.AcceptRequestPage), "text")?.ToString();
        string before = Count();
        int members = b.MemberCount;
        Assert.That(before, Is.EqualTo($"{members}/{b.Capacity}"));
        var gone = b.Members.First(m => !b.IsMaster(m.Name));
        b.Apply(new GuildMessage(0x13) { Name = gone.Name });
        Assert.That(b.MemberCount, Is.EqualTo(members - 1), "the member left");
        Assert.That(Count(), Is.EqualTo($"{members - 1}/{b.Capacity}"));
    }

    /// <summary>FUN_14196da70 (@0x14196da70, uiguilddialog.cpp:2041): buildRequestMemberPage's flag is
    /// FUN_14028d780(CGuildInfo f154), the guild's "listed in the search" flag the page's m_registSearchGuildCheckBox shows.</summary>
    [Test]
    [GameData]
    public void TheAcceptPageChecksTheListedInSearchBoxFromTheGuildsFlag()
    {
        var b = InGuild();
        var c = Load(b);
        c.OpenCategoryPage("AcceptMember");
        var box = c.Host.Child("m_registSearchGuildCheckBox", c.AcceptRequestPage);
        Assert.That(box, Is.Not.Null);
        void Refresh() => b.Apply(new GuildMessage(0x55) { GuildRequests = new List<GuildJoinRequestForGuild>() });
        Refresh();
        Assert.That(c.Host.Get(box, "selected"), Is.EqualTo(b.PropensityFocus != 0), "the flag as the guild has it");
        b.Apply(new GuildMessage(0x44) { Focus = 1, Value = 0x204 });
        Refresh();
        Assert.That(c.Host.Get(box, "selected"), Is.EqualTo(true), "listed");
        b.Apply(new GuildMessage(0x44) { Focus = 0, Value = 0x204 });
        Refresh();
        Assert.That(c.Host.Get(box, "selected"), Is.EqualTo(false), "not listed");
    }

    /// <summary>BindWebGuideButton (uidialog.cpp:997-1026) hides m_webGuideButton without a WebGuide.xml row for the dialog: neither the KMS
    /// table (empty) nor the NA one (ItemLulluBoxDialog, ShopDialog) has a GuildDialog row. Both movies already ship the button hidden, so
    /// this guards the hide rather than failing on the old code.</summary>
    [Test]
    [GameData]
    public void TheWebGuideButtonStaysHiddenWithoutATableRow()
    {
        var c = Load(InGuild(), before: d => { });
        var web = c.Host.Child("m_webGuideButton");
        Assert.That(web, Is.Not.Null, DataSets.Name);
        Assert.That(Rt.ToBoolean(c.Host.Get(web, "visible")), Is.False);
    }

    [Test]
    [GameData]
    public void TheAcceptPagePagesSevenRequests()
    {
        var b = InGuild();
        var c = Load(b);
        c.OpenCategoryPage("AcceptMember");
        var page = c.AcceptRequestPage;
        Assert.That(page, Is.Not.Null);
        var h = c.Host;

        void Rows(int n) => b.Apply(new GuildMessage(0x55) { GuildRequests = Enumerable.Range(0, n).Select(i => Request(i)).ToList() });

        Rows(0);                                        // the manager's notify builds the rows (FUN_14196da70)
        var list = h.Child("m_list", page);
        Assert.That(list, Is.Not.Null);
        Assert.That(Rt.ToNumber(h.Get(h.Get(list, "dataProvider"), "length")), Is.EqualTo(0));     // no rows
        Assert.That(Rt.ToNumber(h.Get(h.Child("m_pageText", page), "text")), Is.EqualTo(1));       // page 1
        Assert.That(Rt.ToNumber(h.Get(h.Child("m_prevPage", page), "enabled")), Is.EqualTo(0));    // 1 of 0 pages

        Rows(7);
        Assert.That(Rt.ToNumber(h.Get(h.Get(list, "dataProvider"), "length")), Is.EqualTo(7));
        Assert.That(Rt.ToNumber(h.Get(h.Child("m_nextPage", page), "enabled")), Is.EqualTo(0));   // 1 of 1

        Rows(8);
        Assert.That(Rt.ToNumber(h.Get(h.Get(list, "dataProvider"), "length")), Is.EqualTo(7));    // the first page
        Assert.That(Rt.ToNumber(h.Get(h.Child("m_nextPage", page), "enabled")), Is.EqualTo(1));   // 1 of 2
        c.OnCallback("OnAcceptMemberNextPage", Array.Empty<object>());
        Assert.That(Rt.ToNumber(h.Get(h.Get(list, "dataProvider"), "length")), Is.EqualTo(1));     // the eighth row
        c.OnCallback("OnAcceptMemberNextPage", Array.Empty<object>());
        Assert.That(Rt.ToNumber(h.Get(h.Get(list, "dataProvider"), "length")), Is.EqualTo(7));     // past the end: page 1 again
        Assert.That(Rt.ToNumber(h.Get(h.Child("m_pageText", page), "text")), Is.EqualTo(1));
        c.OnCallback("OnAcceptMemberPrevPage", Array.Empty<object>());
        Assert.That(Rt.ToNumber(h.Get(h.Get(list, "dataProvider"), "length")), Is.EqualTo(7));     // page 1 keeps its rows
    }

    /// <summary>The live run's accept step finds an applicant by name: the request's page is shown and its row given, so an
    /// older pending application in row 0 is not the one accepted.</summary>
    [Test]
    [GameData]
    public void TheAcceptRowOfANameIsOnItsPage()
    {
        var b = InGuild();
        var c = Load(b);
        c.OpenCategoryPage("AcceptMember");
        var h = c.Host;
        b.Apply(new GuildMessage(0x55) { GuildRequests = Enumerable.Range(0, 9).Select(i => Request(i)).ToList() });
        var list = h.Child("m_list", c.AcceptRequestPage);
        string NameAt(int row) => Rt.ToString(h.Get(h.Get(h.Get(list, "dataProvider"), row.ToString()), "charname"));

        Assert.That(c.ShowAcceptRowOf("bo3"), Is.EqualTo(3));
        Assert.That(NameAt(3), Is.EqualTo("bo3"));
        Assert.That(c.ShowAcceptRowOf("bo8"), Is.EqualTo(1));                                   // the second page's second row
        Assert.That(Rt.ToNumber(h.Get(h.Child("m_pageText", c.AcceptRequestPage), "text")), Is.EqualTo(2));
        Assert.That(NameAt(1), Is.EqualTo("bo8"));
        Assert.That(c.ShowAcceptRowOf("nobody"), Is.EqualTo(-1));
    }

    /// <summary>A join (Guild 0x12, guildmanager.cpp:1947) reaches the open Members and Manage pages: the per-member refresh
    /// (FUN_141973b20, uiguilddialog.cpp:2735) hands the row to each page's own public addGuildMember, which adds a missing
    /// row and redraws the count field. The client's "addOrUpdateMember" exists on the root class only, so on the pages it did
    /// nothing and the Members page kept the old count and rows until it was rebuilt.</summary>
    [Test]
    [GameData]
    public void AJoinAddsTheRowToTheOpenMemberAndManagePages()
    {
        var b = InGuild();
        var c = Load(b, translate: k => k switch { "$s_guild_member_guild_count" => "{0} / {1}", "$s_guild_manage_guild_count" => "{0}", _ => k.TrimStart('$') });
        c.OpenCategoryPage("Member");
        c.OpenCategoryPage("Manager");
        var h = c.Host;
        var pages = new[] { ("Member", c.MemberPage), ("Manager", c.ManagePage) };
        string Count(object page) => Rt.ToString(h.Get(h.Child("m_memberCount", page), "text"));
        int Rows(object page) => Rt.ToInt32(h.Get(h.Get(h.Child("m_list", page), "dataProvider"), "length"));
        var before = pages.Select(p => (Rows(p.Item2), Count(p.Item2))).ToArray();
        Assert.That(before, Is.EqualTo(new[] { (1, "0 / 1"), (1, "1") }), "the master's row; online / total (the fixture members are offline)");

        b.Apply(new GuildMessage((byte)0x12)
        {
            Name = "Ma", Applicant = "Bo",
            Member = new GuildMember { Mode = 3, Grade = 1, Name = "Bo", CharId = 13, Level = 20, Triple = (0, 0, 0) },
        });

        Assert.That(pages.Select(p => (Rows(p.Item2), Count(p.Item2))), Is.EqualTo(new[] { (2, "0 / 2"), (2, "2") }), "rows and count after the join");
    }

    /// <summary>Whole list: every method the controller invokes on a page object is a method that page's class declares in the
    /// data set's uiguilddialog movie. A missing one is a silent no-op in Scaleform (the cause of the stale Members page above).</summary>
    [Test]
    [GameData]
    public void EveryPageMethodTheControllerInvokesExistsOnThePage()
    {
        var root = SrcRoot();
        if (root == null) Assert.Ignore("no source tree next to the tests");
        var code = File.ReadAllText(Path.Combine(root, "src", "Ms2.Ui", "Hud", "GuildDialogController.cs"));
        var calls = System.Text.RegularExpressions.Regex.Matches(code, "\\bTell\\(([a-z][A-Za-z0-9]*Page[0-9]?), \"([A-Za-z]+)\"")
            .Select(m => (field: m.Groups[1].Value, method: m.Groups[2].Value)).Distinct().ToList();
        Assert.That(calls.Count, Is.GreaterThan(30), "the census found the page calls");

        var inGuild = Load(InGuild(), before: c => c.GuildChampionshipOpen = () => true);
        foreach (var cat in new[] { "Info", "Member", "Skill", "MemberSkill", "Event", "AcceptMember", "Manager", "House", "Storage", "Raid", "ChampionShip", "ChampionShipHistroy" })
            inGuild.OpenCategoryPage(cat);
        var outside = Load(new GuildBook { Common = id => $"c{id:x}", CommonByKey = k => k, PlayerName = () => "Ma" });
        outside.OpenCategoryPage("Join");
        outside.OpenCategoryPage("Create");

        var missing = new List<string>();
        foreach (var (field, method) in calls)
        {
            var prop = typeof(GuildDialogController).GetProperty(char.ToUpperInvariant(field[0]) + field[1..]);
            Assert.That(prop, Is.Not.Null, field + " has a public accessor");
            var c = field is "joinPage" or "createPage" ? outside : inGuild;
            var page = prop.GetValue(c);
            if (page == null) { missing.Add(field + " (page not created)"); continue; }
            if (!c.Host.Has(page, method)) missing.Add(field + "." + method);
        }
        // the GMS2 movie has no guild exp event bar: the KMS client's SetGuildExpEvent invoke is a no-op there
        if (!DataSets.HoldsKmsData) missing.Remove("infoPage.setGuildExpEvent");
        Assert.That(missing, Is.Empty);
    }

    /// <summary>The repository root (the folder holding src/Ms2.Ui), found above the test's base directory.</summary>
    static string SrcRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Ui"))) return d.FullName;
        return null;
    }

    [Test]
    [GameData]
    public void TheMemberCallsOpenTheirBoxesAndTheAnswersSend() {
        var b = InGuild();
        b.Info.Members.Add(new GuildMember { Mode = 3, Grade = 1, Name = "Bo", CharId = 13, Level = 20, Triple = (0, 0, 0) });
        var sent = new List<IOutPacket>(); var notices = new List<string>();
        b.Send = sent.Add;
        b.Notice += (t, _, _) => notices.Add(t);
        var c = Load(b, before: d => { d.ProfileImagePath = (id, code) => $"pic/{id}/{code}"; d.JobName = j => $"job{j}"; });
        var boxes = new List<MessageBoxData>();
        c.ShowBox = boxes.Add;
        var t = tables;

        c.OnCallback("onExpelMember", new object[] { "Ma" });          // the master: the notice 0x3e1, no box
        c.OnCallback("onChangeMemberGrade", new object[] { "Ma", 1 });
        Assert.That((boxes.Count, sent.Count, notices.Count), Is.EqualTo((0, 0, 2)));
        Assert.That(notices[0], Is.EqualTo(t.Common(0x3e1)));

        c.OnCallback("onExpelMember", new object[] { "Bo" });          // m_strDesc, the box 0x14 of FormatStringId(0x3e3)
        Assert.That((boxes[0].Type, boxes[0].Msg), Is.EqualTo((0x14, ClientFormat.Format(t.Common(0x3e3), "Bo"))));
        var card = boxes[0].FillObj(false);               // FillCharProfileObj: the member's character card
        Assert.That((card["charName"], card["charDetail"], card["profile"]),
            Is.EqualTo(("Bo", ClientFormat.Format(t.Common(0xaa0), 20, "job0"), "pic/13/" + b.Info.Members[1].Code)));
        c.OnMessageBox(null, 0, "expelMember");
        Assert.That(sent.Single(), Is.EqualTo(new GuildExpelRequest("Bo")));

        c.OnCallback("onChangeMaster", new object[] { "Bo" });
        Assert.That(boxes[1].Msg, Is.EqualTo(ClientFormat.Format(t.Common(0x3e2), "Bo")));
        Assert.That((boxes[1].CharName, boxes[1].CharDetail), Is.EqualTo(("Bo", ClientFormat.Format(t.Common(0xaa0), 20, "job0"))));
        c.OnMessageBox(null, 0, "changeMaster");
        Assert.That(sent.Last(), Is.EqualTo(new GuildChangeMasterRequest("Bo")));

        c.OnCallback("onChangeMemberGrade", new object[] { "Bo", 1 });
        Assert.That(sent.Last(), Is.EqualTo(new GuildMemberGradeRequest("Bo", 1)));

        c.OnCallback("onClickInviteMember", Array.Empty<object>());
        Assert.That((boxes[2].Type, boxes[2].InputType, boxes[2].Msg), Is.EqualTo((5, 2, t.Common(0x3da))));
        c.OnMessageBox(null, 0, "addMember,Cy");
        Assert.That(sent.Last(), Is.EqualTo(new GuildInviteRequest("Cy")));

        b.Info.Notice = "old";
        c.OnCallback("OnChangeNotify", Array.Empty<object>());
        Assert.That((boxes[3].Type, boxes[3].InputDefault, boxes[3].InputMaxChars), Is.EqualTo((0xb, "old", 300)));
        c.OnMessageBox(null, 0, "changeNotify,new");
        Assert.That(sent.Last(), Is.EqualTo(new GuildTextRequest(1, "new")));

        Assert.That(c.OnCallback("OnClickMemoButton", new object[] { "Bo" }), Is.True);   // another member's row: no box
        Assert.That(boxes.Count, Is.EqualTo(4));
        c.OnCallback("OnClickMemoButton", new object[] { "Ma" });
        Assert.That((boxes[4].InputMaxChars, boxes[4].Msg), Is.EqualTo((0x14, t.Common("s_guild_ui_memo") ?? "")));
        c.OnMessageBox(null, 0, "changeMemo,memo");
        Assert.That(sent.Last(), Is.EqualTo(new GuildMemoRequest("memo")));

        b.Apply(new GuildMessage(0x44) { Focus = 1, Value = 0x204 });
        c.OnCallback("onSetPropensity", new object[] { 2, 0x208 });   // type 2 keeps the focus
        Assert.That(sent.Last(), Is.EqualTo(new GuildPropensityRequest(1, 0x208)));
        c.OnCallback("OnChageRegistSearch", new object[] { false });   // the flag with the propensity it has
        Assert.That(sent.Last(), Is.EqualTo(new GuildPropensityRequest(0, 0x204)));

        c.OnCallback("onChageGradeError", new object[] { 1 });
        Assert.That(notices.Last(), Is.EqualTo(t.Common(999)));
    }

    static (GuildDialogController c, List<string> text) StoragePage(GuildBook b)
    {
        var c = Load(b);
        c.StringTableText = (t, id) => $"{t}:{id}";
        c.CommonByKey = k => k == "s_common_date_month_min" ? "{0}-{1}-{2} {3}:{4}" : k + "|{0}|{1}|{2}|{3}|{4}";
        c.ItemTextColor = g => 0x10 + (uint)g;
        var text = new List<string>(); c.StorageHistoryTextBuilt += text.Add;
        return (c, text);
    }

    static GuildStorageHistory Line(string from, string to, int item, int rank, int count, long time) =>
        new(new(0, 0, from), new(0, 0, to), new GuildStorageItem(item, rank, count, false, false, false, false), time);

    /// <summary>CreateStoragePage / UpdateStorageHistory: the Storage category makes the page, the others hide it, the history shows newest
    /// first and only the last 7 days, with the item in its grade colour.</summary>
    [Test]
    [GameData]
    public void TheStorageHistoryListsTheLast7DaysNewestFirst()
    {
        var b = InGuild();
        long now = 1_700_000_000;
        b.ServerTime = () => now;
        var (c, text) = StoragePage(b);
        c.ServerTime = () => now;
        c.OpenCategoryPage("Storage");
        Assert.That(c.StoragePage, Is.Not.Null);
        Assert.That(Rt.ToBoolean(c.Host.Get(c.StoragePage, "visible")), Is.True);
        Assert.That(text, Is.Empty, "no history received yet: no text built");
        b.Apply(new GuildMessage((byte)0x70) { StorageHistory = new[] {
            Line("old", "x", 1, 1, 1, now - 7 * 86400 - 1),
            Line("a", "b", 5, 2, 3, now - 100),
            Line("c", "d", 6, 3, 4, now - 50) } });
        var t = Ms2.Net.MsTime.LocalTm(now - 50);
        string date = $"{t.Year}-{t.Month}-{t.Day} {t.Hour}:{t.Minute}";
        var lines = text.Single().Split('\n');
        Assert.That(lines.Length, Is.EqualTo(2), "the line older than 7 days is skipped");
        Assert.That(lines[0], Is.EqualTo($"s_guild_storage_history_gift|c|<FONT color='#13'>1:6</FONT>|4|d|{date}"));
        Assert.That(lines[1], Does.StartWith("s_guild_storage_history_gift|a|<FONT color='#12'>1:5</FONT>|3|b|"));
        c.OpenCategoryPage("Event");
        Assert.That(Rt.ToBoolean(c.Host.Get(c.StoragePage, "visible")), Is.False);
    }

    /// <summary>The giver and the receiver are players' names: markup in either is drawn as typed, the item keeps its colour.</summary>
    [Test]
    [GameData]
    public void TheStorageHistoryShowsTheNamesAsTyped()
    {
        var b = InGuild();
        long now = 1_700_000_000;
        b.ServerTime = () => now;
        var (c, text) = StoragePage(b);
        c.ServerTime = () => now;
        c.OpenCategoryPage("Storage");
        b.Apply(new GuildMessage((byte)0x70) { StorageHistory = new[] {
            Line("<a href='event:externalWeb,u'>a</a>", "<img src='x'>", 5, 2, 3, now - 100) } });
        string line = text.Single();
        Assert.That(line, Does.Not.Contain("<a ").And.Not.Contain("<img"));
        Assert.That(line, Does.StartWith("s_guild_storage_history_gift|&lt;a href='event:externalWeb,u'&gt;a&lt;/a&gt;|<FONT color='#12'>1:5</FONT>|3|&lt;img src='x'&gt;|"));
    }

    [Test]
    [GameData]
    public void TheStorageHistoryDoesNothingWithoutThePage()
    {
        var b = InGuild();
        var (c, text) = StoragePage(b);
        b.Apply(new GuildMessage((byte)0x70) { StorageHistory = new[] { Line("a", "b", 5, 2, 3, b.ServerTime()) } });
        Assert.That(text, Is.Empty);
        Assert.That(c.StoragePage, Is.Null);
    }

    [Test]
    [GameData]
    public void TheStorageCallbacksSendTheGiftAndAskForTheHistory()
    {
        var sent = new List<IOutPacket>(); var b = InGuild(); b.Send = sent.Add;
        b.Info.Members.Add(new GuildMember { Mode = 3, Grade = 1, Name = "Bo", CharId = 13, Level = 5, Triple = (0, 0, 0) });
        b.Apply(new GuildMessage((byte)0x6e) { StorageItem = new GuildStorageItem(9, 1, 5, false, false, false, false) });
        b.ItemSlotMax = _ => 99; b.ItemHasStringTag0xd7 = _ => false;
        var (c, _) = StoragePage(b);
        c.OpenCategoryPage("Storage");
        Assert.That(c.OnCallback("requestStorageHistory", new object[0]), Is.True);
        Assert.That(sent.Single(), Is.EqualTo(new GuildStorageHistoryRequest()));
        Assert.That(c.OnCallback("onGiftGuildItem", new object[] { "Bo", 9.0, 1.0, 2.0 }), Is.True);
        Assert.That(sent.Last(), Is.EqualTo(new GuildStorageGiftRequest(new GuildStorageItem(9, 1, 2, false, false, false, false), "Bo")));
        Assert.That(c.OnCallback("onGiftGuildItem", new object[] { "Bo", 9.0, 1.0, 50.0 }), Is.True);
        Assert.That(sent.Count, Is.EqualTo(2), "more than stored: nothing sent");
    }

    /// <summary>UpdateStoragePage (uiguilddialog.cpp:2640): the storage's items fill the bag GuildDialog_storageItems in (item id, rank)
    /// order, an id without item data left out, each slot's count the stored count (not clamped); a removed entry redraws the bag and
    /// the close unregisters its slots.</summary>
    [Test]
    [GameData]
    public void TheStorageGridListsTheStoredItems()
    {
        var b = InGuild();
        var c = Load(b);
        const int instrument = 11400001, score = 20300327;
        Assume.That(tables.Items.Get(instrument), Is.Not.Null);
        Assume.That(tables.Items.Get(score), Is.Not.Null);
        int absent = 99999901;
        while (tables.Items.Get(absent) != null) absent++;
        void Put(int id, int rank, int count) =>
            b.Apply(new GuildMessage((byte)0x6e) { StorageItem = new GuildStorageItem(id, rank, count, false, false, false, false) });
        Put(score, 2, 3);
        Put(absent, 1, 5);
        Put(instrument, 1, 1);
        Put(score, 1, 5000);
        Assert.That(c.GetBagSlotBindings(GuildDialogController.StorageBagId), Is.Empty, "no page: no bag");
        c.OpenCategoryPage("Storage");
        var slots = c.GetBagSlotBindings(GuildDialogController.StorageBagId).ToList();
        Assert.That(slots, Is.EqualTo(new[] { "GuildDialog_storageItems.0", "GuildDialog_storageItems.1", "GuildDialog_storageItems.2" }));
        (uint id, string count) Slot(string n)
        {
            var v = c.GetBinding(n);
            Assert.That(v, Is.Not.Null, n);
            return (Rt.ToUint32(c.Host.Get(v, "itemID")), Rt.ToString(c.Host.Get(v, "itemCount")));
        }
        Assert.That(Slot(slots[0]), Is.EqualTo(((uint)instrument, "1")));
        Assert.That(Slot(slots[1]), Is.EqualTo(((uint)score, "5000")), "the stored count, not clamped to the slot max");
        Assert.That(Slot(slots[2]), Is.EqualTo(((uint)score, "3")));
        Assert.That(c.Model.ItemSlots[slots[1]].Item.Rarity, Is.EqualTo(tables.Items.Get(score).Rank == 0 ? 1 : tables.Items.Get(score).Rank));

        Put(instrument, 1, 0);
        slots = c.GetBagSlotBindings(GuildDialogController.StorageBagId).ToList();
        Assert.That(slots.Count, Is.EqualTo(2), "the removed entry left the bag");
        Assert.That(Slot(slots[0]).id, Is.EqualTo((uint)score));
        Assert.That(c.Model.ItemSlots.ContainsKey("GuildDialog_storageItems.2"), Is.False);
        c.Close();
        Assert.That(c.Model.ItemSlots.Keys.Any(k => k.StartsWith("GuildDialog_storageItems.")), Is.False, "the close destroys the bag");
    }

    const string RaidTableXml = "<ms2><guildRaid dungeonRoomID=\"7\"/><guildRaid dungeonRoomID=\"3\"/></ms2>";

    static (GuildDialogController c, List<IReadOnlyList<object>> history) RaidPage(GuildBook b)
    {
        b.Raids = new Ms2.Formats.World.GuildRaidTable(System.Xml.Linq.XDocument.Parse(RaidTableXml));
        var c = Load(b);
        c.StringTableText = (t, id) => $"{t}:{id}";
        c.CommonByKey = k => k == "s_guild_raid_info_score" ? k + "|{0}|{1}" : k + "|{0}|{1}|{2}";
        var history = new List<IReadOnlyList<object>>(); c.RaidHistoryRowsBuilt += r => history.Add(r.ToList());
        return (c, history);
    }

    /// <summary>CreateRaidPage / UpdateRaidScore / FUN_141973220: the Raid category makes the page, the score text has the member's and the
    /// guild's totals, the history a row per raid of the table (ids ascending) saying whether the member cleared it.</summary>
    [Test]
    [GameData]
    public void TheRaidPageShowsTheScoreAndOneHistoryRowPerRaid()
    {
        var b = InGuild();
        b.Info.Members.Add(new GuildMember { Mode = 3, Grade = 1, Name = "Bo", CharId = 13, Level = 5, Triple = (0, 0, 0) });
        b.Apply(new GuildMessage((byte)0x25) { Name = "Ma", RaidId = 7, Value = 3 });
        b.Apply(new GuildMessage((byte)0x25) { Name = "Bo", RaidId = 3, Value = 5 });
        var (c, history) = RaidPage(b);
        c.OpenCategoryPage("Raid");
        Assert.That(c.RaidPage, Is.Not.Null);
        Assert.That(Rt.ToBoolean(c.Host.Get(c.RaidPage, "visible")), Is.True);
        var score = c.Host.Get(c.Host.Child("m_scoreText", c.Host.Child("m_info", c.RaidPage)), "text");
        Assert.That(score, Is.EqualTo("s_guild_raid_info_score|3|8"));
        var rows = history.Single();
        Assert.That(rows.Count, Is.EqualTo(2));
        Assert.That((c.Host.Get(rows[0], "isComplete"), c.Host.Get(rows[0], "text")), Is.EqualTo((false, "s_guild_raid_history_desc|20:3|Ma|0")));
        Assert.That((c.Host.Get(rows[1], "isComplete"), c.Host.Get(rows[1], "text")), Is.EqualTo((true, "s_guild_raid_history_desc|20:7|Ma|3")));
        c.OpenCategoryPage("Event");
        Assert.That(Rt.ToBoolean(c.Host.Get(c.RaidPage, "visible")), Is.False);
    }

    [Test]
    [GameData]
    public void TheRaidResetPacketUpdatesTheOpenPageAndNothingWithoutIt()
    {
        var b = InGuild();
        b.Apply(new GuildMessage((byte)0x25) { Name = "Ma", RaidId = 7, Value = 3 });
        var (c, history) = RaidPage(b);
        b.Apply(new GuildMessage((byte)0x3e));
        Assert.That(history, Is.Empty, "no page yet");
        b.Apply(new GuildMessage((byte)0x25) { Name = "Ma", RaidId = 7, Value = 3 });
        c.OpenCategoryPage("Raid");
        Assert.That(c.Host.Get(history.Single()[1], "isComplete"), Is.EqualTo(true));
        b.Apply(new GuildMessage((byte)0x3e));
        Assert.That(history.Count, Is.EqualTo(2));
        Assert.That(c.Host.Get(history[1][1], "isComplete"), Is.EqualTo(false));
        Assert.That(c.Host.Get(c.Host.Child("m_scoreText", c.Host.Child("m_info", c.RaidPage)), "text"), Is.EqualTo("s_guild_raid_info_score|0|0"));
    }

    // ---- the ChampionShip and battle history pages ----

    const string SeasonXml = "<ms2><Season seasonID=\"4\" seasonName=\"s\" eventStart=\"2022-1-1-0-0-0\" eventEnd=\"2099-1-1-0-0-0\" grade1=\"0\" grade2=\"100\" grade3=\"200\" grade4=\"300\" grade5=\"400\" grade6=\"500\" grade7=\"600\"/></ms2>";

    static (GuildDialogController c, GuildBook b, List<(int score, float rate, int grade, string text)> rating, List<IReadOnlyList<object>> battles, List<IReadOnlyList<object>> seasons) ChampionPage(bool open = true)
    {
        var b = InGuild();
        b.Seasons = new Ms2.Formats.World.SeasonDataTable(System.Xml.Linq.XDocument.Parse(SeasonXml), "GuildPvP");
        b.ServerTime = () => 4_000_000_000;
        b.ZoneOffset = () => 0;
        b.Common = id => $"c{id:x}|{{0}}|{{1}}|{{2}}";
        b.StringTableText = (t, id) => $"t{t:x}.{id}";
        var c = Load(b);
        c.Common = b.Common;
        c.StringTableText = b.StringTableText;
        c.ServerTime = () => 4_000_000_000;
        c.FeatureEnabled = id => id == 0x110;
        c.GuildChampionshipOpen = () => open;
        c.DateText = u => "d" + u;
        c.TargetGuildName = () => "Tg";
        var rating = new List<(int, float, int, string)>(); c.ChampionshipRatingBuilt += (a, r, g, t) => rating.Add((a, r, g, t));
        var battles = new List<IReadOnlyList<object>>(); c.PvpHistoryRowsBuilt += r => battles.Add(r.ToList());
        var seasons = new List<IReadOnlyList<object>>(); c.PvpSeasonRowsBuilt += r => seasons.Add(r.ToList());
        return (c, b, rating, battles, seasons);
    }

    /// <summary>CreateChampionshipPage / UpdateChampionshipInfo / UpdateChampionshipRating (uiguilddialog.cpp:1611, :2130, :1815): the page is made
    /// only while the championship is open; the season's name and period, the belonging guild, the grade of the score with the share to the next
    /// grade, the result and the member's participation fill the page.</summary>
    [Test]
    [GameData]
    public void TheChampionShipPageShowsTheSeasonTheGradeTheShareAndTheResult()
    {
        var (c, b, rating, _, _) = ChampionPage();
        b.Info.Members[0].Fe0 = 6;
        b.Apply(new GuildMessage((byte)0x29) { Score = 250, Wins = 3, Losses = 2 });
        c.OpenCategoryPage("ChampionShip");
        Assert.That(c.ChampionshipPage, Is.Not.Null);
        Assert.That(Rt.ToBoolean(c.Host.Get(c.ChampionshipPage, "visible")), Is.True);
        Assert.That(c.Host.Get(c.Host.Child("m_titleText", c.ChampionshipPage), "text"), Is.EqualTo(b.GetSeason().Name));
        Assert.That(c.Host.Get(c.Host.Child("m_periodText", c.ChampionshipPage), "text"), Is.EqualTo($"d{b.GetSeason().Begin} ~ d{b.GetSeason().End}"));
        Assert.That(c.Host.Get(c.Host.Child("m_belongGuildText", c.ChampionshipPage), "text"), Is.EqualTo("c3fb|Tg|{1}|{2}"));
        var r = rating.Last();
        Assert.That((r.score, r.grade, r.rate, r.text), Is.EqualTo((250, 3, 0.5f, "c3ed|t2d.3|250|{2}")));
        Assert.That(c.Host.Get(c.Host.Child("m_seasonResult", c.ChampionshipPage), "text"), Is.EqualTo("c3ee|5|3|2"));
        Assert.That(c.Host.Get(c.Host.Child("m_participate", c.ChampionshipPage), "text"), Is.EqualTo("c3f5|6|{1}|{2}"));
        b.Apply(new GuildMessage((byte)0x29) { Score = 900, Wins = 3, Losses = 2 });
        Assert.That(rating.Last().rate, Is.EqualTo(1.0f), "the top grade is full");
        c.OpenCategoryPage("Event");
        Assert.That(Rt.ToBoolean(c.Host.Get(c.ChampionshipPage, "visible")), Is.False);
    }

    [Test]
    [GameData]
    public void TheChampionShipPagesAreNotMadeWhileTheChampionshipIsNotOpen()
    {
        var (c, b, rating, _, _) = ChampionPage(open: false);
        c.OpenCategoryPage("ChampionShip");
        c.OpenCategoryPage("ChampionShipHistroy");
        Assert.That((c.ChampionshipPage, c.PvpHistoryPage), Is.EqualTo(((object)null, (object)null)));
        b.Apply(new GuildMessage((byte)0x29) { Score = 250 });
        Assert.That(rating, Is.Empty);
    }

    static GuildPvpHistory Battle(long first, long second, string rounds, long time, byte result = 0) => new()
    {
        FirstGuildId = first, SecondGuildId = second, FirstGuildName = "A", SecondGuildName = "B", Result = result, Time = time,
        RoundResults = rounds.Select(ch => (byte)ch).ToArray(),
        FirstMembers = new[] { "1,m1:2,m2", "", "bad", "", "" }, SecondMembers = new[] { "3,x", "", "", "", "" },
    };

    /// <summary>FillPvpHistoryRow (@0x141977b70, :3301): the local guild's battle on the left, another guild's mirrored; the time is days, hours,
    /// minutes since; no round fought is a "no fight" row, a loss when the result flag is 1.</summary>
    [Test]
    [GameData]
    public void TheBattleRowsPutTheLocalGuildOnTheLeftAndMirrorTheOthers()
    {
        var (c, b, _, battles, _) = ChampionPage();
        b.Apply(new GuildMessage((byte)0x4a) { PvpHistory = new[] { Battle(7, 9, "WWLWL", 4_000_000_000 - 90000), Battle(8, 7, "WLLWW", 4_000_000_000 - 7300), Battle(7, 9, "\0\0\0\0\0", 4_000_000_000 - 30, 1) } });
        c.OpenCategoryPage("ChampionShipHistroy");
        battles.Clear();
        b.Apply(new GuildMessage((byte)0x4a) { PvpHistory = new GuildPvpHistory[0] });
        var rows = battles.Last();
        Assert.That(rows.Count, Is.EqualTo(3));
        object G(int i, string k) => c.Host.Get(rows[i], k);
        // newest first: the third battle was added last
        Assert.That((G(0, "isNofight"), G(0, "isWin"), G(0, "score"), G(0, "time")), Is.EqualTo((true, false, "c3eb|{0}|{1}|{2}", "c3d5|{0}|{1}|{2}")));
        Assert.That((G(1, "leftSn"), G(1, "rightSn"), G(1, "leftGuildName"), G(1, "isWin"), G(1, "score"), G(1, "time")),
            Is.EqualTo(("7", "8", "B", false, "c3e9|2|3|{2}", "c3d3|2|{1}|{2}")));
        Assert.That((G(1, "result1"), G(1, "result2"), G(1, "left1"), G(1, "right1")), Is.EqualTo((false, true, "x", "m1,m2")));
        Assert.That((G(2, "leftSn"), G(2, "isWin"), G(2, "score"), G(2, "result1"), G(2, "result3"), G(2, "left1"), G(2, "right1"), G(2, "left3"), G(2, "time")),
            Is.EqualTo(("7", true, "c3e9|3|2|{2}", true, false, "m1,m2", "x", "", "c3d2|1|{1}|{2}")));
    }

    /// <summary>Streamer mode hides who fought in the rounds of a battle, as it hides the two guilds, and a switch with the page open is seen.</summary>
    [Test]
    [GameData]
    public void StreamerModeHidesWhoFoughtInARound()
    {
        var (c, b, _, battles, _) = ChampionPage();
        bool hidden = false;
        c.Host.Model.StreamerMode = () => hidden;
        b.Apply(new GuildMessage((byte)0x4a) { PvpHistory = new[] { Battle(7, 9, "WWLWL", 4_000_000_000 - 90000) } });
        c.OpenCategoryPage("ChampionShipHistroy");
        b.Apply(new GuildMessage((byte)0x4a) { PvpHistory = Array.Empty<GuildPvpHistory>() });
        string Row(string k) => (string)c.Host.Get(battles.Last()[0], k);
        Assert.That((Row("left1"), Row("right1")), Is.EqualTo(("m1,m2", "x")));
        hidden = true;
        c.OnStreamerModeChanged();
        string[] shown = (Row("left1") + "," + Row("right1")).Split(',');
        Assert.That(shown, Has.Length.EqualTo(3).And.All.Not.Empty.And.None.EqualTo("m1").And.None.EqualTo("m2").And.None.EqualTo("x"));
    }

    /// <summary>FUN_141974640 / FillPvpSeasonHistoryRow (@0x141974640, @0x141978bb0): a row per finished season, newest first, and the summed result.</summary>
    [Test]
    [GameData]
    public void TheSeasonRowsListTheFinishedSeasonsAndSumTheirResults()
    {
        var (c, b, _, _, seasons) = ChampionPage();
        c.OpenCategoryPage("ChampionShipHistroy");
        b.Apply(new GuildMessage((byte)0x4b) { PvpSeasonHistory = new[]
        {
            new GuildPvpSeasonHistory { SeasonName = "S1", Rank = 3, Grade = 5, Wins = 4, Losses = 1 },
            new GuildPvpSeasonHistory { SeasonName = "S2", Rank = 1, Grade = 6, Wins = 2, Losses = 2 },
        } });
        var rows = seasons.Last();
        Assert.That(rows.Select(r => (c.Host.Get(r, "seasonName"), c.Host.Get(r, "combatHistory"), c.Host.Get(r, "rank"), c.Host.Get(r, "grade"))),
            Is.EqualTo(new[] { ("S2", "c3ee|4|2|2", "c3ef|1|{1}|{2}", (object)6), ("S1", "c3ee|5|4|1", "c3ef|3|{1}|{2}", 5) }.Select(x => ((object)x.Item1, (object)x.Item2, (object)x.Item3, x.Item4))));
    }

    static string VisibleTree(AsDisplayObject o, int depth = 0)
    {
        var sb = new System.Text.StringBuilder();
        void Walk(AsDisplayObject x, int d)
        {
            if (d > 10) return;
            sb.Append(x.InstanceName).Append(x.IsVisible ? '+' : '-').Append(x is AsMovieClip mc ? mc.currentFrame.ToString() : "").Append(' ');
            if (x is AsContainer k) foreach (var ch in k.Children) Walk(ch, d + 1);
        }
        Walk(o, depth);
        return sb.ToString();
    }

    /// <summary>GameEventGuildExp::OnStart / vfunc_6 (gameevent.cpp:3350-3362) call CGuildManager::SetGuildExpEvent (@0x1413bd640) which
    /// calls UIGuildDialog::SetGuildExpEvent (@0x14196e270, uiguilddialog.cpp:2073): the Info page's "setGuildExpEvent"(show). Opening the Info
    /// page asks IsGuildExpEventRunning (:1808, :3171).</summary>
    [Test]
    [GameData]
    public void TheGuildExpEventShowsOnTheInfoPageWhenItRunsAtOpenAndWhenItStartsAndEnds()
    {
        bool running = false;
        var c = Load(InGuild(), before: d => d.GuildExpEventRunning = () => running);
        c.OpenCategoryPage("Info");
        var idle = VisibleTree((AsDisplayObject)c.InfoPage);
        // One data set's Info movie declares no setGuildExpEvent: the client's call is then a no-op there, so the page stays as it is.
        bool declared = c.Host.Has(c.InfoPage, "setGuildExpEvent");
        c.SetGuildExpEvent(true);
        var shown = VisibleTree((AsDisplayObject)c.InfoPage);
        if (declared) Assert.That(shown, Is.Not.EqualTo(idle), "the page shows the event");
        else Assert.That(shown, Is.EqualTo(idle), "a movie without the member is left alone");
        c.SetGuildExpEvent(false);
        Assert.That(VisibleTree((AsDisplayObject)c.InfoPage), Is.EqualTo(idle), "its end hides it again");

        running = true;
        var again = Load(InGuild(), before: d => d.GuildExpEventRunning = () => running);
        again.OpenCategoryPage("Info");
        Assert.That(VisibleTree((AsDisplayObject)again.InfoPage), Is.EqualTo(shown), "opened with the event running: UpdateGuildInfo shows it");
    }

    [Test]
    public void TheMemberMarksAreTheSecondPartOfEachIdAndMarkPairAndAnOddEntryIsLeftOut()
    {
        Assert.That(GuildDialogController.MemberMarks("1,a:2,b"), Is.EqualTo("a,b"));
        Assert.That(GuildDialogController.MemberMarks("1,a::bad:3,c,d:4,e"), Is.EqualTo("a,e"));
        Assert.That(GuildDialogController.MemberMarks(""), Is.EqualTo(""));
    }

    /// <summary>The exp and fund packets with the dialog open: UpdateGuildExp (@0x14196e0a0) sets the Info page's m_guildLevelGauge
    /// (m_guildLevelText and the gauge, 296 wide at a full level) and FUN_14196e2c0 the Info page's m_guildCommonPurseText and the
    /// skill page's m_guildFund / m_guildEventFund. A level change also redraws the skill page (FUN_14196e590).</summary>
    [Test]
    [GameData]
    public void TheExpAndFundPacketsRedrawTheOpenDialog()
    {
        var b = InGuild();
        b.SkillTable = new Ms2.Formats.World.GuildSkillTable(System.Xml.Linq.XDocument.Parse(SkillBoxXml));
        b.Mesos = () => 0;
        b.Level = () => 50;
        b.Info.Skills.Add(new GuildSkillState(1, 1, 0));
        var c = Load(b, k => k.StartsWith('$') ? k[1..] + ":{0}" : k);   // a "$" key's text keeps the key and the first argument; other text is left as it is
        b.LevelByExp = c.LevelByExp;
        c.GroupText = n => "g" + n;
        c.EffectIcon = (_, _) => "icon.png";
        int built = 0;
        c.EffectText = (_, _, _) => { built++; return "n"; };
        c.OpenCategoryPage("Info");
        var gauge = c.Host.Child("m_guildLevelGauge", c.InfoPage);
        object Bar() => c.Host.Get(c.Host.Child("gauge", gauge), "width");
        string LevelText() => c.Host.Get(c.Host.Child("m_guildLevelText", gauge), "text")?.ToString();
        int l1 = c.LevelByExp(0);
        Assert.That(l1, Is.GreaterThan(0), "the data has guild levels");
        int lo = c.AccumExp(l1 - 1), hi = c.AccumExp(l1);
        string before = LevelText();
        Assert.That(before, Does.EndWith(":" + l1), "the open draws the level in the gauge text");
        b.Apply(new GuildMessage((byte) 0x32) { Value = lo + (hi - lo) / 2 });
        Assert.That(Rt.ToNumber(Bar()), Is.EqualTo(296.0 * ((hi - lo) / 2) / (hi - lo)).Within(0.5), "half way through the level");
        Assert.That(LevelText(), Is.EqualTo(before), "the same level");
        c.OpenCategoryPage("Skill");
        int afterOpen = built;
        int next = c.LevelByExp(hi) > l1 ? hi : hi + 1;          // the first exp of the next level
        Assert.That(c.LevelByExp(next), Is.GreaterThan(l1));
        b.Apply(new GuildMessage((byte) 0x32) { Value = next });
        Assert.That(LevelText(), Is.Not.EqualTo(before).And.EndWith(":" + c.LevelByExp(next)), "the next level");
        Assert.That(built, Is.GreaterThan(afterOpen), "a level change redraws the skill page");
        b.Apply(new GuildMessage((byte) 0x33) { Value = 777 });
        b.Apply(new GuildMessage((byte) 0x34) { Value = 55 });
        Assert.That(c.Host.Get(c.Host.Child("m_guildCommonPurseText", c.InfoPage), "htmlText")?.ToString(), Does.Contain("guild_info_fund:g777"), "the fund in the Info page text");
        Assert.That(c.Host.Get(c.Host.Child("m_guildFund", c.SkillPage), "text")?.ToString(), Is.EqualTo("g777"));
        if (c.Host.Child("m_guildEventFund", c.SkillPage) is { } eventFund && !Rt.IsNullish(eventFund))
            Assert.That(c.Host.Get(eventFund, "text")?.ToString(), Is.EqualTo("g55"));
    }

    /// <summary>The unread modes' dialog calls: OnPacketGuildRenamed (0x22) SetGuildName, FUN_1413c15b0 (0x1b) SetGuildMarkFromCode with
    /// FUN_141029590's path, OnPacketGradeUpdated (0x1d) RefreshMembersOfGrade (SetGradeInfo and the grade's rows), OnPacketMemberExpelled
    /// (0x14) the guild skill page, OnPacketMemberContribution (0x24) of the player UpdateAttendBackground. Closed, none of them runs.</summary>
    [Test]
    [GameData]
    public void TheUnreadModesRedrawTheOpenDialog()
    {
        var b = InGuild();
        b.Info.Code = "own";
        b.Info.Members.Add(new GuildMember { Mode = 3, Grade = 1, Name = "bo", CharId = 13, Level = 20, Triple = (0, 0, 0) });
        b.SkillTable = new Ms2.Formats.World.GuildSkillTable(System.Xml.Linq.XDocument.Parse(SkillBoxXml));
        b.Mesos = () => 0;
        b.Level = () => 50;
        b.Info.Skills.Add(new GuildSkillState(1, 1, 0));
        var marks = new List<(long, string)>();
        var c = Load(b, before: d => d.GuildMarkPath = (id, code) => { marks.Add((id, code)); return "mark/" + code + ".png"; });
        c.EffectIcon = (_, _) => "icon.png";
        int built = 0;
        c.EffectText = (_, _, _) => { built++; return "n"; };
        c.OpenCategoryPage("Info");
        Assert.That(marks, Is.EqualTo(new[] { (7L, "own") }), "CreateInfoPage draws the guild's own mark (SetGuildMark(f48, 1))");
        marks.Clear();
        string Text(string child, object page) => c.Host.Get(c.Host.Child(child, page), "text")?.ToString();

        b.Apply(new GuildMessage((byte) 0x22) { Name = "Renamed" });
        Assert.That(Text("m_guildNameText", c.InfoPage), Is.EqualTo("Renamed"), "setGuildName");

        b.Apply(new GuildMessage((byte) 0x1b) { Code = "mk", Changer = new StringIdText(false, 0, 0, Array.Empty<string>(), "bo") });
        Assert.That(marks, Is.EqualTo(new[] { (7L, "mk") }), "SetGuildMark(code, 1) with the guild id");

        c.OpenCategoryPage("Member");
        var rows = new List<string>();
        c.MemberRowDrawn += rows.Add;
        b.Apply(new GuildMessage((byte) 0x1d) { Grade = 1, GradeEntry = new GuildGrade(1, "Elder", 8), Changer = new StringIdText(false, 0, 0, Array.Empty<string>(), "Ma") });
        Assert.That(rows, Is.EqualTo(new[] { "bo" }), "only the grade's members are redrawn");

        c.OpenCategoryPage("Skill");
        int afterOpen = built;
        b.Apply(new GuildMessage((byte) 0x14) { By = "Ma", Name = "bo" });
        Assert.That(built, Is.GreaterThan(afterOpen), "the skill page is redrawn");

        var attend = c.Host.Child("m_attendBG");
        c.Host.SetVisible(attend, false);
        b.Apply(new GuildMessage((byte) 0x24) { Name = "Ma", Contribution = 0 });
        Assert.That(Rt.ToBoolean(c.Host.Get(attend, "visible")), Is.EqualTo(b.CanAttend).And.True, "UpdateAttendBackground after the own check-in time");

        c.Close();
        rows.Clear(); marks.Clear(); built = 0;
        b.Apply(new GuildMessage((byte) 0x1b) { Code = "m2" });
        b.Apply(new GuildMessage((byte) 0x1d) { Grade = 1, GradeEntry = new GuildGrade(1, "E2", 8) });
        b.Apply(new GuildMessage((byte) 0x21) { Name = "Ma" });
        Assert.That((marks.Count, rows.Count, built), Is.EqualTo((0, 0, 0)), "closed: nothing");
    }
    /// <summary>OnSend (uiguilddialog.cpp:753) on each data set's movie: m_guildMail's m_title and m_content texts (FUN_141974ed0,
    /// :3022) decide the sendMail box, its yes reads them again (OnSendMail, :3044) into the mail send (mode 0x47) and the movie's
    /// closeSendMailPopup runs without an error; an empty body is the notice of common 0x244.</summary>
    [Test]
    [GameData]
    public void TheMailPopupsTextsAreSentAfterTheYes()
    {
        var sent = new List<IOutPacket>(); var notices = new List<string>();
        var b = InGuild();
        b.Send = sent.Add;
        b.Notice += (t, _, _) => notices.Add(t);
        var c = Load(b);
        var boxes = new List<MessageBoxData>();
        c.ShowBox = boxes.Add;
        Assert.That(c.Host.Child("m_guildMail"), Is.Null, DataSets.Name + " the popup is made on its first open");
        c.Host.Invoke("onClickSendMail", new object[] { null });   // the dialog's send mail button
        var mail = c.Host.Child("m_guildMail");
        Assert.That(mail, Is.Not.Null, DataSets.Name + " m_guildMail");
        var title = c.Host.Child("m_title", mail);
        var body = c.Host.Child("m_content", mail);
        Assert.That(title, Is.Not.Null, DataSets.Name + " m_title");
        Assert.That(body, Is.Not.Null, DataSets.Name + " m_content");
        c.Host.Set(title, "text", "Hi");
        Assert.That(c.OnCallback("OnSend", Array.Empty<object>()), Is.True);
        Assert.That((boxes.Count, notices.Count), Is.EqualTo((0, 1)), DataSets.Name + " no body");
        c.Host.Set(body, "text", "all of you");
        c.OnCallback("OnSend", Array.Empty<object>());
        Assert.That(boxes.Single().Extra, Is.EqualTo("sendMail"), DataSets.Name);
        Assert.That(sent, Is.Empty);
        int errors = c.Host.RT.Errors.Count;
        c.OnMessageBox(null, 0, "sendMail");
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GuildMailRequest("Hi", "all of you") }), DataSets.Name);
        Assert.That(c.Host.RT.Errors.Skip(errors), Is.Empty, DataSets.Name + " closeSendMailPopup");
    }
    [Test]
    [GameData]
    public void TheChampionshipBoxAnswersSendTheirPvpModes()
    {
        var sent = new List<IOutPacket>(); var notices = new List<string>();
        var b = GuildPvpMailTests.Book(sent, notices);
        var c = Load(b);
        c.OnMessageBox(null, 1, "unregistPvP");
        c.OnMessageBox(null, 1, "checkChampionGuild,1");
        Assert.That(sent, Is.Empty, DataSets.Name + " no");
        c.OnMessageBox(null, 0, "unregistPvP");
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new PvpRequest(2) }), DataSets.Name + " unregistPvP yes: SendPVPMode2");
        sent.Clear();
        c.OnMessageBox(null, 0, "checkChampionGuild,1");
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new PvpRequest(4) }), DataSets.Name + " checkChampionGuild yes: SendPVPMode4");
    }

    /// <summary>OnGuildMarkReceived (@0x1419764f0, uiguilddialog.cpp:3178), a downloaded mark: the own guild's redraws the Info page's mark;
    /// with the battle history page, the page's setGuildMark gets every guild's FUN_141029590 path.</summary>
    [Test]
    [GameData]
    public void ADownloadedMarkRedrawsTheInfoAndBattlePages()
    {
        var (c, _, _, _, _) = ChampionPage();
        var marks = new List<(long, string)>();
        c.GuildMarkPath = (id, code) => { marks.Add((id, code)); return "mark/" + code + ".png"; };
        c.OpenCategoryPage("Info");
        c.OnGuildMarkReceived(9, "k9");
        Assert.That(marks, Is.Empty, "another guild, no battle page");
        c.OnGuildMarkReceived(7, "k7");
        Assert.That(marks, Is.EqualTo(new[] { (7L, "k7") }), "the own guild: SetGuildMark(code, 1)");
        c.OpenCategoryPage("ChampionShipHistroy");
        Assert.That(c.PvpHistoryPage, Is.Not.Null);
        Assert.That(c.Host.Has(c.PvpHistoryPage, "setGuildMark"), Is.True, "the battle page's setGuildMark");
        marks.Clear();
        c.OnGuildMarkReceived(9, "k9");
        c.OnGuildMarkReceived(7, "k7");
        Assert.That(marks, Is.EqualTo(new[] { (9L, "k9"), (7L, "k7"), (7L, "k7") }));
    }
    /// <summary>The battle history's guild marks (FUN_141974240 @0x141974240 :2828-2842, RequestHistoryGuildMarkToWeb @0x141976b60, FUN_141976e00 @0x141976e00,
    /// vfunc_72 @0x1419614e0): the rows' guilds are asked as "api:/data/guild?guilds=" with the ascending ids; the answer's marks go to the page's
    /// setGuildMark on the next tick, once; no web api address means no request; a closed dialog drops the pending request.</summary>
    [Test]
    [GameData]
    public void TheBattleHistoryAsksTheWebForTheGuildMarksAndHandsThemToThePage()
    {
        var (c, b, _, _, _) = ChampionPage();
        var asked = new List<string>(); Action<string> answer = null;
        c.ExpandWebUrl = u => u.StartsWith("api:") ? "http://web" + u.Substring(4) : u;
        c.WebGet = (url, done) => { asked.Add(url); answer = done; };
        var marks = new List<(long, string)>();
        c.GuildMarkPath = (id, code) => { marks.Add((id, code)); return "mark/" + code; };
        c.OpenCategoryPage("ChampionShipHistroy");
        b.Apply(new GuildMessage((byte)0x4a) { PvpHistory = new[] { Battle(9, 7, "WWLWL", 4_000_000_000 - 90000), Battle(7, 12, "WLLWW", 4_000_000_000 - 7300) } });
        Assert.That(asked, Is.EqualTo(new[] { "http://web/data/guild?guilds=7,9,12" }), "the ascending guild ids once each");
        c.Tick();
        Assert.That(marks, Is.Empty, "nothing before the answer");
        answer("<guilds><guild sn=\"9\" mark=\"k9\"/><guild sn=\"7\" mark=\"k7\"/></guilds>");
        c.Tick();
        Assert.That(marks, Is.EqualTo(new[] { (7L, "k7"), (9L, "k9") }), "each guild's mark, FUN_141029590's path to setGuildMark");
        marks.Clear(); c.Tick();
        Assert.That(marks, Is.Empty, "the held marks are dropped once handed over");
        // a body that does not parse leaves nothing to hand over
        b.Apply(new GuildMessage((byte)0x4a) { PvpHistory = new GuildPvpHistory[0] });
        Assert.That(asked.Count, Is.EqualTo(2), "a refreshed history asks again");
        answer("not xml"); c.Tick();
        Assert.That(marks, Is.Empty);
        // closing drops the pending request: a late answer is not applied by a reopened dialog's next tick
        c.Close(); answer("<guilds><guild sn=\"7\" mark=\"k7\"/></guilds>"); c.Tick();
        Assert.That(marks, Is.Empty);
    }

    /// <summary>An answer of a request from before the dialog was closed is not the answer of the reopened dialog's request: only the
    /// answer of the current request reaches the page.</summary>
    [Test]
    [GameData]
    public void ALateWebAnswerAfterCloseDoesNotReachTheReopenedDialog()
    {
        var (c, b, _, _, _) = ChampionPage();
        var answers = new List<Action<string>>();
        c.ExpandWebUrl = u => u.StartsWith("api:") ? "http://web" + u.Substring(4) : u;
        c.WebGet = (url, done) => answers.Add(done);
        var marks = new List<(long, string)>();
        c.GuildMarkPath = (id, code) => { marks.Add((id, code)); return "mark/" + code; };
        c.OpenCategoryPage("ChampionShipHistroy");
        b.Apply(new GuildMessage((byte)0x4a) { PvpHistory = new[] { Battle(9, 7, "WWLWL", 4_000_000_000 - 90000) } });
        Assert.That(answers, Has.Count.EqualTo(1));
        c.Close();
        c.OnLoadComplete();                                    // the reopened window: the book's events are wired again
        c.OpenCategoryPage("ChampionShipHistroy");
        b.Apply(new GuildMessage((byte)0x4a) { PvpHistory = new[] { Battle(9, 7, "WWLWL", 4_000_000_000 - 80000) } });
        Assert.That(answers, Has.Count.EqualTo(2), "the reopened dialog asks again");
        marks.Clear();                                         // the own guild's mark shown by the reopened window is not the web's
        answers[0]("<guilds><guild sn=\"7\" mark=\"old7\"/></guilds>");     // the first request's answer, late
        c.Tick();
        Assert.That(marks, Is.Empty, "the late answer is not applied");
        answers[1]("<guilds><guild sn=\"7\" mark=\"new7\"/></guilds>");
        c.Tick();
        Assert.That(marks, Is.EqualTo(new[] { (7L, "new7") }));
    }

    [Test]
    [GameData]
    public void TheBattleHistoryAsksNothingWithoutAWebApiAddress()
    {
        var (c, b, _, _, _) = ChampionPage();
        int asked = 0;
        c.ExpandWebUrl = _ => null;
        c.WebGet = (_, _) => asked++;
        c.OpenCategoryPage("ChampionShipHistroy");
        b.Apply(new GuildMessage((byte)0x4a) { PvpHistory = new[] { Battle(7, 9, "WWLWL", 4_000_000_000 - 90000) } });
        Assert.That(asked, Is.Zero);
    }

    /// <summary>CreateManagePage (@0x14196a1b0, uiguilddialog.cpp:1591-1609): in the NA region the edit grade popup's grade name gets maxChars 15 (0xf);
    /// in the others it is left as the movie has it. A movie without the popup or the input is left alone.</summary>
    [Test]
    [GameData]
    public void TheManagePageLetsTheNaGradeNameTakeFifteenCharacters()
    {
        foreach (bool na in new[] { false, true })
        {
            var c = Load(InGuild(), before: d => d.RegionNA = na);
            c.OpenCategoryPage("Manager");
            Assert.That(c.ManagePage, Is.Not.Null, DataSets.Name);
            var popup = c.Host.Child("m_editGradePopup", c.ManagePage);
            var input = popup == null ? null : c.Host.Child("m_gradeName", popup);
            if (input == null) { Assert.Ignore(DataSets.Name + " has no m_editGradePopup/m_gradeName"); }
            double max = Rt.ToNumber(c.Host.Get(input, "maxChars"));
            if (na) Assert.That(max, Is.EqualTo(15), DataSets.Name + " NA");
            else Assert.That(max, Is.Not.EqualTo(15), DataSets.Name + " not NA keeps the movie's own limit");
        }
    }

    /// <summary>OnChangeMark (uiguilddialog.cpp:761) opens the guild mark upload (CUgcManager::OpenGuildMarkUpload @0x14187ffe0);
    /// SetGuildMarkIfOpen (:3190) does nothing while the dialog is closed.</summary>
    [Test]
    public void ChangeMarkOpensTheGuildMarkUpload()
    {
        var c = new GuildDialogController(InGuild()) { CommonByKey = k => k };
        int opened = 0;
        c.OpenGuildMarkUpload = () => opened++;
        Assert.That(c.OnCallback("OnChangeMark", System.Array.Empty<object>()), Is.True);
        Assert.That(opened, Is.EqualTo(1));
        Assert.DoesNotThrow(() => c.SetGuildMarkIfOpen("thumb.png"), "closed: no movie, nothing drawn");
    }

    /// <summary>ConfirmLeave, the chat command's ConfirmLeaveGuild (usercommandcli.cpp:1992): the box 0x3e0 with the guild dialog as its
    /// listener and the tag "leaveGuild", answered by the dialog (SendGuildMode7) with its movie never opened, as the dialog's own
    /// onLeaveGuild box is when it is open.</summary>
    [Test]
    [GameData]
    public void TheChatCommandsLeaveQuestionIsTheDialogsBoxAndLeavesWithTheDialogClosed()
    {
        var b = InGuild();
        b.Info.Members.Add(new GuildMember { Mode = 3, Grade = 1, Name = "Bo", CharId = 13, Level = 20, Triple = (0, 0, 0) });
        b.PlayerName = () => "Bo";                                      // a member: the master gets the notice 0x396, no send
        var sent = new List<IOutPacket>();
        b.Send = sent.Add;
        var boxes = new List<MessageBoxData>();
        var closed = new GuildDialogController(b) { Common = id => $"c{id:x}", ShowBox = boxes.Add };
        closed.ConfirmLeave();
        Assert.That((boxes.Single().Type, boxes.Single().Msg, boxes.Single().Listener, boxes.Single().Extra),
            Is.EqualTo((1, "c3e0", (IMessageBoxListener)closed, "leaveGuild")));
        closed.OnMessageBox(null, 1, "leaveGuild");
        Assert.That(sent, Is.Empty, "button 1 is no");
        closed.OnMessageBox(null, 0, "leaveGuild");
        Assert.That(sent.Single(), Is.EqualTo(new GuildLeaveRequest()));

        var open = Load(InGuild());
        var openBoxes = new List<MessageBoxData>();
        open.ShowBox = openBoxes.Add;
        open.OnCallback("onLeaveGuild", System.Array.Empty<object>());
        Assert.That((openBoxes.Single().Type, openBoxes.Single().Msg, openBoxes.Single().Listener, openBoxes.Single().Extra),
            Is.EqualTo((1, tables.Common(0x3e0), (IMessageBoxListener)open, "leaveGuild")), "the dialog's own button asks the same box");
    }

    /// <summary>UIGuildDialog::OnMessage (uiguilddialog.cpp:560) has no closed check and the dialog stays registered when it closes
    /// (uiservice.cpp:2474), so every guild box is answered with the window closed or never opened; the guild mail alone needs the movie
    /// its text is read from.</summary>
    [Test]
    [GameData]
    public void AGuildBoxIsAnsweredWithTheWindowClosedOrNeverOpened()
    {
        foreach (bool opened in new[] { false, true })
        {
            var b = InGuild();
            b.Info.Members.Add(new GuildMember { Mode = 3, Grade = 1, Name = "Bo", CharId = 13, Level = 20, Triple = (0, 0, 0) });
            GuildDialogController c;
            if (opened) { c = Load(b); c.Close(); c.DialogCallback("onEndClose"); }
            else c = new GuildDialogController(b) { Common = id => $"c{id:x}", ShowBox = _ => { } };
            var sent = new List<IOutPacket>();
            b.Send = sent.Add;
            Assert.That(c.IsClosed, Is.True);
            c.OnMessageBox(null, 1, "checkChampionGuild,checkbox0:1");
            c.OnMessageBox(null, 0, "sendMail");
            Assert.That(sent, Is.Empty, $"opened {opened}: no, and the mail without its page");
            c.OnMessageBox(null, 0, "checkChampionGuild,checkbox0:1");
            c.OnMessageBox(null, 0, "unregistPvP");
            c.OnMessageBox(null, 0, "addMember,Zed");
            Assert.That(sent, Is.EqualTo(new IOutPacket[] { new PvpRequest(4), new PvpRequest(2), new GuildInviteRequest("Zed") }), $"opened {opened}");
        }
    }

    /// <summary>A question asked in one guild and answered yes in another does nothing there but close its box; in the guild it was asked
    /// in (again after a new question) the answer counts. The client keeps no guild with the box.</summary>
    [Test]
    public void AYesToAnotherGuildsQuestionSendsNothing()
    {
        var b = InGuild();
        var boxes = new List<MessageBoxData>();
        var c = new GuildDialogController(b) { Common = id => $"c{id:x}", CommonByKey = k => k, ShowBox = boxes.Add };
        var sent = new List<IOutPacket>();
        c.ConfirmLeave();
        c.ShowChampionGuildConfirm();
        Assert.That(boxes.Select(x => x.Extra), Is.EqualTo(new[] { "leaveGuild", "checkChampionGuild" }));

        var other = new GuildInfo { Id = 8, Name = "Ot", MaxMembers = 50, MasterCharId = 13 };
        other.Members.Add(new GuildMember { Mode = 3, Grade = 0, Name = "Ma", CharId = 12, Level = 40, Triple = (0, 0, 0) });
        other.Grades.Add(new GuildGrade(0, "Master", 4095));
        b.Apply(new GuildMessage((byte)0) { GuildId = 8, Info = other });
        Assert.That(b.GuildId, Is.EqualTo(8));
        b.Send = sent.Add;
        Assert.That(c.OnMessageBox(null, 0, "leaveGuild"), Is.True);
        Assert.That(c.OnMessageBox(null, 0, "checkChampionGuild,checkbox0:1"), Is.True);
        Assert.That(sent, Is.Empty, "asked in guild 7, answered in guild 8");

        c.ShowChampionGuildConfirm();
        c.OnMessageBox(null, 0, "checkChampionGuild,checkbox0:1");
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new PvpRequest(4) }), "asked again in guild 8");
    }

    /// <summary>onClickCreateGuild while action 7 is blocked (kind 3): FindBlockedAction(7) -> ShowBlockNotice with listener 0
    /// (uiguilddialog.cpp:737), so the notice has no listener and no create box opens; with no block the create box is the dialog's.</summary>
    [Test]
    [GameData]
    public void ABlockedGuildCreateShowsTheNoticeWithNoListener()
    {
        var c = Load(new GuildBook { Common = id => $"c{id:x}", CommonByKey = k => k, PlayerName = () => "Ma" });
        var boxes = new List<MessageBoxData>();
        c.ShowBox = boxes.Add;
        var blocks = new BlockBook { ServerNow = () => 100, Common = tables.Common, ShowBox = boxes.Add };
        blocks.Set(new AccountBlock(1, 3, 0, "", 0, 200));
        c.Model.BlockManager = () => blocks;
        Assert.That(c.OnCallback("onClickCreateGuild", System.Array.Empty<object>()), Is.False);
        Assert.That((boxes.Count, boxes[0].Listener, boxes[0].Extra), Is.EqualTo((1, (IMessageBoxListener)null, "")));
        c.Model.BlockManager = () => null;
        Assert.That(c.OnCallback("onClickCreateGuild", System.Array.Empty<object>()), Is.True);
        Assert.That((boxes.Count, boxes[1].Listener, boxes[1].Extra), Is.EqualTo((2, (IMessageBoxListener)c, "createGuild")));
    }
}
