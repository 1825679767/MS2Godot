using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The guild window drawn by the engine, over its real controller: every action asks once and is sent once, a rank that may
/// not do something cannot, and an answer that refuses or comes late leaves the window right.</summary>
[DataFixture]
public partial class GuildWindowTests
{
    const int All = 4095;

    /// <summary>The player in a guild of ten, its master or a member with the given rights.</summary>
    internal static GuildBook Guild(bool master, int rights = 0, int members = 10)
    {
        var b = new GuildBook { Common = id => $"c{id:x}", CommonByKey = k => k, PlayerName = () => "Ma", ServerTime = () => 1_700_000_000, LevelByExp = _ => 3, Property = _ => new GuildProperty(100_000, 4, 60), Mesos = () => 1_000_000 };
        var info = new GuildInfo { Id = 7, Name = "Gd", MaxMembers = 50, MasterCharId = master ? 12 : 13, Notice = "note", Fund = 5000 };
        for (int i = 0; i < members; i++)
            info.Members.Add(new GuildMember
            {
                Mode = 3, Grade = i == 0 ? (master ? 0 : 1) : i == 1 ? (master ? 1 : 0) : 2 + i % 3, Name = i == 0 ? "Ma" : i == 1 ? "Boss" : "N" + (char)('a' + i * 7 % 10) + (i < 10 ? "" : (i / 10).ToString()), CharId = 12 + i,
                Level = 10 + i * 13 % 50, JobCode = 10 * (1 + i * 3 % 9), Triple = (i * 5 % 7, 0, 0), ItemLevel = i * 11 % 13, Contribution = i * 13 % 17, TotalContribution = i * 17 % 19, Offline = i % 2,
                Memo = i == 3 ? "memo" : "", LastSeen = 1_600_000_000,
            });
        for (int g = 0; g < 6; g++) info.Grades.Add(new GuildGrade(g, "G" + g, g == 0 ? All : g == 1 ? rights : 0));
        info.StorageItems.Add(new GuildStorageItem(20000004, 1, 7, false, false, false, false));
        info.StorageItems.Add(new GuildStorageItem(20000028, 1, 3, false, false, false, false));
        b.Apply(new GuildMessage(0) { GuildId = 7, Info = info });
        return b;
    }

    /// <summary>The window's controller over a guild, with the words and rules of the tests.</summary>
    internal static GuildDialogController ControllerOf(GuildBook book, List<MessageBoxData> boxes, bool na = false, Func<int, bool> features = null) =>
        new(book)
        {
            Common = id => $"c{id:x}", CommonByKey = k => k, LevelByExp = _ => 3, PlayerName = () => "Ma", PlayerCharId = () => 12, FeatureEnabled = features ?? (_ => true), JobName = j => "job" + j,
            MapName = _ => "map", ImagePath = (_, _) => "x.png", AccumExp = l => l * 100, MaxLevel = () => 9, RegionNA = na, ShowBox = boxes.Add,
        };

    internal sealed class Box
    {
        public readonly GuildBook Book;
        public readonly GuildDialogController C;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<string> Told = new();
        public GuildWindowHost Host;
        public UiHost Ui;
        public long Ms;
        public readonly GameTables Tables;
        public GuildWindow W => (GuildWindow)C.Native;

        public Box(GuildBook book, bool na = false, Action<GuildDialogController> before = null, Func<int, bool> features = null)
        {
            Book = book;
            Tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
            book.Send = Sent.Add;
            book.ClockMs = () => Ms;
            C = ControllerOf(book, Boxes, na, features);
            before?.Invoke(C);
            Open();
        }

        public void Open()
        {
            C.Native = null;
            Host = new GuildWindowHost(C);
            Host.Window.ClockMs = () => Ms;
            (Host.Player.StageW, Host.Player.StageH) = (1920, 1080);
            var report = Host.Window.Report;
            Host.Window.Report = (name, args) => { Told.Add(name + "(" + string.Join(",", args.Select(static a => a is Array ? "[]" : Convert.ToString(a, System.Globalization.CultureInfo.InvariantCulture))) + ")"); report(name, args); };
            Ui = new UiHost(Host.Player, C, new UiModel(Tables) { HasLocalPlayer = true });
            Assert.That(Ui.Load(), Is.True);
            for (int i = 0; i < 30; i++) Host.Advance(0.05);
            Told.Clear(); Sent.Clear();
        }

        public void Tab(GuildPage page) { for (int i = 0; i < W.Tabs.Count; i++) if (W.Tabs[i].Page == page) { Click(GuildSpot.Tab, i); break; } Assert.That(W.Page, Is.EqualTo(page)); Told.Clear(); }

        /// <summary>The left button down and up in the middle of a part.</summary>
        public void Click(GuildSpot spot, int index = 0)
        {
            Assert.That(W.PartOf(new(spot, index)), Is.Not.Null, $"{spot} {index} is there");
            var p = W.PartOf(new(spot, index)).Value;
            Press(p.X + p.Width / 2, p.Y + p.Height / 2);
        }
        public void Press(double x, double y) { W.MouseDown(x, y); W.MouseUp(x, y, false); }
        public bool Enabled(GuildSpot spot, int index = 0) => W.PartOf(new(spot, index)) is { Enabled: true };
        public void Type(GuildField f, string text)
        {
            var field = Host.Fields.Of(f);
            Assert.That(field.visible, Is.True, f + " can be typed in");
            field.text = text;
            Host.Player.Call(field, "dispatchEvent", new object[] { Host.Player.RT.GetClass("flash.events.Event").Construct("change") });
        }
        public void Answer(GuildMessage m) => Book.Apply(m);
        public void Refuse() => Answer(new GuildMessage(0x4f) { ErrorKind = 1, ErrorCode = 1 });
        public string[] TakeTold() { var t = Told.ToArray(); Told.Clear(); return t; }
        public IOutPacket[] TakeSent() { var t = Sent.ToArray(); Sent.Clear(); return t; }
        public void Say(int button, string typed = null)
        {
            var b = Boxes.Single();
            Boxes.Clear();
            if (b.Callback is { } answer) answer(button, b); else b.Listener.OnMessageBox(null, button, typed == null ? b.Extra : b.Extra + "," + typed);
        }
    }

    static readonly string[] Nothing = Array.Empty<string>();
    /// <summary>Everything but the newer guild levels.</summary>
    static readonly Func<int, bool> OldGuilds = static f => f != GuildDialogController.GuildLevelsFeature;

    /// <summary>Every label the window shows is in the player's data: a key that is not there would be drawn as it is.</summary>
    [Test, GameData]
    public void EveryLabelIsInTheGamesTexts()
    {
        var missing = new SortedSet<string>();
        var packs = TestData.Packs(DataSets.Dir());
        bool na = LobbyFeatures.LocaleOf(packs) == "NA";
        var texts = GameStrings.FlashTable(packs, "en", LobbyFeatures.LocaleOf(packs));
        foreach (var b in new[] { new Box(Guild(true), na), new Box(Outside(), na) })
        {
            var keys = new List<string>(GuildWindowState.SortLabels);
            foreach (string page in new[] { "Join", "Create", "Info", "Member", "Manager", "Skill", "MemberSkill", "Event", "House", "Storage", "Raid", "ChampionShip", "ChampionShipHistroy", "AcceptMember" })
            {
                b.C.OpenCategoryPage(page);
                for (int inner = 0; inner == 0 || inner < GuildWindowState.InnerTabs(b.W.Page).Count; inner++) { b.W.PickInner(inner); Keys(); }
            }
            b.W.SetVsGame(true, false); b.C.OpenCategoryPage("Event"); Keys(); b.W.SetVsGame(true, true); Keys();
            if (b.Book.InGuild)
            {
                b.C.OpenCategoryPage("Manager");
                foreach (var open in new Action[] { b.W.PickGrades, b.W.PickMail, b.W.PickPropensity }) { open(); Keys(); b.W.ClosePopup(); }
            }
            foreach (string k in keys) if (!texts.ContainsKey(k)) missing.Add(k);

            void Keys() { foreach (var p in b.W.Parts) if (p.Label is { Length: > 0 } l && !p.Plain && l.StartsWith('$')) keys.Add(l); }
        }
        Assert.That(missing, Is.Empty, () => string.Join(" ", texts.Where(t => t.Key.StartsWith("$s_guild_event") || t.Key.StartsWith("$s_guild_info_b") || t.Key.StartsWith("$s_guild_main_t") || t.Key.StartsWith("$s_guild_member_t")).Select(t => t.Key + "=" + t.Value)));
    }

    /// <summary>The jobs the server sends for a member or an applicant (the first and the second advancement) all have a name.</summary>
    [Test, GameData]
    public void EveryJobOfAMemberHasAName()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        var jobs = Enumerable.Range(1, 11).SelectMany(static j => new[] { j * 100, j * 100 + 1 }).Append(10).ToArray();
        Assert.That(jobs.Where(j => tables.JobName(j) is not { Length: > 0 } n || char.IsDigit(n[0])), Is.Empty);
        Assert.That(jobs.Select(tables.JobName).Distinct().Count(), Is.GreaterThanOrEqualTo(12), "and they are those of the jobs");
    }

    internal static GuildBook Outside() => new() { Common = id => $"c{id:x}", CommonByKey = k => k, PlayerName = () => "Ma", ServerTime = () => 1_700_000_000 };

    [Test, GameData]
    public void TheTabsAreThoseOfTheRanksRights()
    {
        string Names(GuildBook book, bool na = false, params int[] without) => string.Join(" ", new Box(book, na, null, f => !without.Contains(f)).W.Tabs.Select(t => t.Name));
        const int Levels = GuildDialogController.GuildLevelsFeature;
        Assert.That(Names(Outside()), Is.EqualTo("Join Create"));
        Assert.That(Names(Guild(false)), Is.EqualTo("Info Member Skill MemberSkill Event House Storage Raid"));
        Assert.That(Names(Guild(false, GuildWindowState.InviteRight)), Is.EqualTo("Info Member Skill MemberSkill Event House Storage Raid AcceptMember"));
        Assert.That(Names(Guild(true)), Is.EqualTo("Info Member Skill MemberSkill Event House Storage Raid AcceptMember Manager"));
        // the older guilds: the championship's pages, no skills of one's own
        Assert.That(Names(Guild(true), false, Levels), Is.EqualTo("Info Member Skill Event ChampionShip ChampionShipHistroy House Storage Raid AcceptMember Manager"));
        Assert.That(Names(Guild(false), false, Levels, GuildDialogController.ChampionshipFeature), Is.EqualTo("Info Member Skill Event House Storage Raid"));
        Assert.That(Names(Guild(false), true, Levels, GuildDialogController.ChampionshipFeature, GuildDialogController.HouseFeature, GuildDialogController.StorageFeature, GuildDialogController.RaidFeature),
            Is.EqualTo("Info Member Skill Event ChampionShip ChampionShipHistroy"));
    }

    [Test, GameData]
    public void WhatARankMayNotDoIsGrayAndDoesNothing()
    {
        var b = new Box(Guild(false), features: OldGuilds);
        foreach (var spot in new[] { GuildSpot.Invite, GuildSpot.Mail, GuildSpot.ChangeMark, GuildSpot.ChangeNotice, GuildSpot.Capacity })
        {
            Assert.That(b.Enabled(spot), Is.False, spot.ToString());
            b.Click(spot);
        }
        Assert.That((b.Told.Count, b.Boxes.Count, b.Sent.Count, b.W.Popup), Is.EqualTo((0, 0, 0, GuildPopup.None)));
        foreach (var (right, spot) in new[] { (GuildWindowState.InviteRight, GuildSpot.Invite), (GuildWindowState.MailRight, GuildSpot.Mail), (GuildWindowState.MarkRight, GuildSpot.ChangeMark), (GuildWindowState.NoticeRight, GuildSpot.ChangeNotice) })
        {
            b = new Box(Guild(false, right));
            foreach (var other in new[] { GuildSpot.Invite, GuildSpot.Mail, GuildSpot.ChangeMark, GuildSpot.ChangeNotice }) Assert.That(b.Enabled(other), Is.EqualTo(other == spot), $"{right:x}: {other}");
        }
    }

    /// <summary>No right, each alone, each missing, and all.</summary>
    internal static IEnumerable<int> RightSets()
    {
        yield return 0;
        for (int bit = 1; bit <= All; bit <<= 1) { yield return bit; yield return All ^ bit; }
        yield return All;
    }

    /// <summary>A rank's rights changed by the master, another rank, and another master are seen at once in the open window: the buttons, the tabs, and
    /// the page that goes with its right.</summary>
    [Test, GameData]
    public void TheButtonsFollowTheRightsWhileTheWindowIsOpen()
    {
        var b = new Box(Guild(false), features: OldGuilds);
        bool Tab(GuildPage page) => b.W.Tabs.Any(t => t.Page == page);
        void Allowed(int rights, bool master, string when)
        {
            foreach (var (right, spot) in new[] { (GuildWindowState.InviteRight, GuildSpot.Invite), (GuildWindowState.MailRight, GuildSpot.Mail), (GuildWindowState.MarkRight, GuildSpot.ChangeMark), (GuildWindowState.NoticeRight, GuildSpot.ChangeNotice) })
                Assert.That(b.Enabled(spot), Is.EqualTo((rights & right) != 0), $"{when}: {spot}");
            Assert.That((b.Enabled(GuildSpot.Capacity), Tab(GuildPage.Manage), Tab(GuildPage.Accept)), Is.EqualTo((master, master, master || (rights & GuildWindowState.InviteRight) != 0)), when);
        }
        foreach (int rights in RightSets())
        {
            b.Answer(new GuildMessage(0x1d) { Grade = 1, GradeEntry = new GuildGrade(1, "G1", rights) });
            Allowed(rights, false, rights.ToString("x"));
        }
        // the page of a right that was taken away closes
        b.Tab(GuildPage.Accept);
        b.Answer(new GuildMessage(0x1d) { Grade = 1, GradeEntry = new GuildGrade(1, "G1", 0) });
        Assert.That(b.W.Page, Is.EqualTo(GuildPage.Info));
        Allowed(0, false, "none left");
        // a letter that was being written stays, but is not sent
        b.Answer(new GuildMessage(0x1d) { Grade = 1, GradeEntry = new GuildGrade(1, "G1", GuildWindowState.MailRight) });
        b.Click(GuildSpot.Mail);
        b.Type(GuildField.MailTitle, "title");
        b.Type(GuildField.MailBody, "body");
        b.Answer(new GuildMessage(0x1d) { Grade = 1, GradeEntry = new GuildGrade(1, "G1", 0) });
        b.TakeSent();
        b.Click(GuildSpot.PopupOk);
        if (b.Boxes.Count > 0) b.Say(0);
        Assert.That((b.Sent.Count, b.W.Waiting, b.W.Popup, b.W.Mail.Body), Is.EqualTo((0, false, GuildPopup.Mail, "body")));
        b.W.ClosePopup();
        b.Answer(new GuildMessage(0x15) { Name = "Ma", Grade = 3 });
        Allowed(0, false, "another rank");
        // made the master, and then no more
        b.Answer(new GuildMessage(0x19) { Name = "Boss", NewName = "Ma" });
        Allowed(All, true, "the master");
        b.Tab(GuildPage.Manage);
        b.Answer(new GuildMessage(0x19) { Name = "Ma", NewName = "Boss" });
        Assert.That(b.W.Page, Is.EqualTo(GuildPage.Info));
        Allowed(0, false, "no more the master");
    }

    // the question, what yes sends, and where its button is
    static IEnumerable<(string What, bool Master, Action<Box> Ask, Type Sends)> Questions()
    {
        yield return ("leave", false, b => b.Click(GuildSpot.Leave), typeof(GuildLeaveRequest));
        yield return ("break up", true, b => b.Click(GuildSpot.Leave), typeof(GuildBreakRequest));
        yield return ("expel", true, b => { b.Tab(GuildPage.Manage); b.W.PickMember("Boss"); b.Click(GuildSpot.Expel); }, typeof(GuildExpelRequest));
        yield return ("hand over", true, b => { b.Tab(GuildPage.Manage); b.W.PickMember("Boss"); b.Click(GuildSpot.ChangeMaster); }, typeof(GuildChangeMasterRequest));
    }

    /// <summary>What cannot be taken back asks first: no and closing the question send nothing, yes sends once, also for a double click.</summary>
    [Test, GameData]
    public void WhatCannotBeTakenBackAsksFirstAndIsSentOnce()
    {
        foreach (var (what, master, ask, sends) in Questions())
        {
            var b = new Box(Guild(master, 0, what == "break up" ? 1 : 10));   // only a guild without others can be broken up
            ask(b);
            Assert.That((b.Boxes.Count, b.Sent.Count), Is.EqualTo((1, 0)), what + ": asks, sends nothing");
            if (what is "leave" or "break up") Assert.That(b.Boxes[0].Msg, Is.EqualTo(what == "leave" ? "c3e0" : "c3df"), what + ": the original's words");
            b.Say(1);
            Assert.That(b.Sent, Is.Empty, what + ": no");
            ask(b);
            var box = b.Boxes.Single();
            b.Say(0);
            Assert.That(b.TakeSent().Select(p => p.GetType()), Is.EqualTo(new[] { sends }), what + ": yes");
            Assert.That(b.W.Waiting, Is.True, what);
            // the buttons wait for the answer
            b.Click(master && what != "break up" ? GuildSpot.Expel : GuildSpot.Leave);
            Assert.That((b.Boxes.Count, b.Sent.Count), Is.EqualTo((0, 0)), what + ": no second question while the first has no answer");
            b.Refuse();
            Assert.That((b.W.Waiting, b.W.InGuild), Is.EqualTo((false, true)), what + ": refused");
            ask(b);
            Assert.That(b.Boxes, Has.Count.EqualTo(1), what + ": can be asked again");
        }
    }

    /// <summary>A master's guild that can pay for everything: the player's own tables, every skill, event and request there is.</summary>
    internal static GuildBook RichGuild(Action<GuildInfo> change = null)
    {
        var packs = TestData.Packs(DataSets.Dir());
        bool Available(System.Xml.Linq.XElement e) => FeatureElements.IsAvailable(packs, e);
        var b = Guild(true);
        (b.SkillTable, b.Events, b.Houses, b.Npcs) = (new GuildSkillTable(packs, Available), new GuildEventTable(packs, Available), new GuildHouseTable(packs, Available), new GuildNpcTable(packs, Available));
        (b.LevelByExp, b.Level, b.LocalPlayer, b.FeatureEnabled) = (_ => 99, () => 50, () => (false, false), _ => true);
        b.Mesos = () => int.MaxValue;
        var info = b.Info;
        (info.Fund, info.EventFund, info.HouseLevel, info.HouseTheme, info.CreateTime) = (int.MaxValue, int.MaxValue, 1, 1, 1_600_000_000);
        foreach (int id in b.SkillTable.GuildSkillIds().Concat(b.SkillTable.PersonalSkillIds())) info.Skills.Add(new GuildSkillState(id, 1, 0));
        foreach (int id in b.Events.Ids()) info.CustomEvents.Add((id, 0));
        change?.Invoke(info);
        b.Apply(new GuildMessage(0) { GuildId = 7, Info = info });
        b.Apply(new GuildMessage(0x55) { GuildRequests = Enumerable.Range(0, 3).Select(i => new GuildJoinRequestForGuild { Id = 900 + i, GuildId = 7, CharId = 300 + i, Name = "Asks" + i, JobCode = 10, Level = 20, Time = 1_700_000_000 }).ToList() });
        return b;
    }

    internal static GuildBook Seeking()
    {
        var b = Outside();
        (b.Level, b.Mesos, b.Property, b.LevelByExp) = (() => 50, () => 1_000_000, _ => new GuildProperty(100_000, 4, 60), _ => 3);
        return b;
    }

    /// <summary>The first button of its kind that can be clicked.</summary>
    static void First(Box b, GuildSpot spot)
    {
        int row = Enumerable.Range(0, 12).FirstOrDefault(i => b.Enabled(spot, i), -1);
        if (row >= 0) b.Click(spot, row);
    }

    // the button, what is typed in its question (null: it does not ask), and what it sends
    static IEnumerable<(string What, Func<GuildBook> Of, GuildPage Page, Action<Box> Do, string Asks, Type Sends)> Sending()
    {
        yield return ("attend", () => Guild(false), GuildPage.Info, b => b.Click(GuildSpot.Attend), null, typeof(GuildAttendRequest));
        yield return ("enter the house", () => RichGuild(), GuildPage.Info, b => b.Click(GuildSpot.EnterHouse), null, typeof(GuildHouseEnterRequest));
        yield return ("use a skill", () => RichGuild(), GuildPage.Skill, b => First(b, GuildSpot.UseSkill), "", typeof(GuildSkillUseRequest));
        yield return ("raise a skill", () => RichGuild(), GuildPage.Skill, b => First(b, GuildSpot.UpgradeSkill), "", typeof(GuildSkillUpgradeRequest));
        yield return ("use a skill of one's own", () => RichGuild(), GuildPage.MemberSkill, b => First(b, GuildSpot.UseSkill), "", typeof(GuildPersonalSkillUseRequest));
        yield return ("raise a skill of one's own", () => RichGuild(), GuildPage.MemberSkill, b => First(b, GuildSpot.UpgradeSkill), "", typeof(GuildSkillUpgradeRequest));
        yield return ("open an event", () => RichGuild(), GuildPage.Event, b => First(b, GuildSpot.Event), null, typeof(GuildEventOpenRequest));
        yield return ("join an event", () => RichGuild(i => { for (int e = 0; e < i.CustomEvents.Count; e++) i.CustomEvents[e] = (i.CustomEvents[e].Id, 1_700_000_000); }), GuildPage.Event, b => First(b, GuildSpot.Event), null, typeof(GuildEventJoinRequest));
        yield return ("raise a helper", () => RichGuild(), GuildPage.House, b => { b.W.PickInner(1); First(b, GuildSpot.Npc); }, "", typeof(GuildNpcUpgradeRequest));
        yield return ("take a member in", () => RichGuild(), GuildPage.Accept, b => b.Click(GuildSpot.Accept, 1), null, typeof(GuildRespondRequest));
        yield return ("turn someone away", () => RichGuild(), GuildPage.Accept, b => b.Click(GuildSpot.Reject, 1), null, typeof(GuildRespondRequest));
        yield return ("ask to join", Seeking, GuildPage.Join, b => b.Click(GuildSpot.Join, 1), null, typeof(GuildJoinRequestSend));
        yield return ("found a guild", Seeking, GuildPage.Create, b => b.Click(GuildSpot.Create), "Maple", typeof(GuildCreateRequest));
        yield return ("invite", () => RichGuild(), GuildPage.Info, b => b.Click(GuildSpot.Invite), "Friend", typeof(GuildInviteRequest));
        yield return ("notice", () => RichGuild(), GuildPage.Info, b => b.Click(GuildSpot.ChangeNotice), "Hello", typeof(GuildTextRequest));
        yield return ("memo", () => RichGuild(), GuildPage.Member, b => b.Click(GuildSpot.Memo), "Back soon", typeof(GuildMemoRequest));
    }

    /// <summary>Every other button that sends something: no sends nothing, yes sends once, the second click of a double click nothing, and a
    /// refusal or an answer that does not come lets it be clicked again.</summary>
    [Test, GameData]
    public void EveryButtonSendsItsRequestOnce()
    {
        var wrong = new List<string>();
        foreach (var (what, of, page, act, asks, sends) in Sending())
        {
            var guild = of();
            var b = new Box(guild, before: c => { c.EffectIcon = (_, _) => "x.png"; c.EffectText = (_, _, what) => what; c.FieldCapacity = _ => 50; c.Events = guild.Events; });
            uint tick = 10_000;
            var said = new List<string>();
            b.Book.TickMs = () => tick;
            b.Book.Notice += (text, _, _) => said.Add(text);
            if (b.W.Page != page) b.Tab(page);
            if (page == GuildPage.Join)
                b.Book.Apply(new GuildMessage(0x57) { SearchCount = 2, Results = Enumerable.Range(0, 2).Select(i => new GuildSearchEntry { GuildId = 50 + i, Name = "Guild" + i, MemberCount = 5, Capacity = 60, MasterId = 70 + i, MasterName = "Master" + i }).ToList() });
            b.TakeSent();
            foreach (string end in new[] { "refused", "no answer", "refused again" })
            {
                tick += 2000;   // some are sent at most once a second
                b.Ms += 2000;
                if (asks != null)
                {
                    act(b);
                    if (!Is(b.Boxes.Count, 1, "questions")) break;
                    b.Say(1);
                    Is(b.TakeSent().Length, 0, "sent after no");
                }
                act(b);
                if (asks != null)
                {
                    Is(b.TakeSent().Length, 0, "sent before the answer");
                    if (!Is(b.Boxes.Count, 1, "questions after no")) break;
                    b.Say(0, asks.Length > 0 ? asks : null);
                }
                if (!Is(string.Join(" ", b.TakeSent().Select(p => p.GetType().Name)), sends.Name, "sent")) break;
                Is(b.W.Waiting, true, "waits");
                act(b);
                Is((b.TakeSent().Length, b.Boxes.Count), (0, 0), "clicked while it waits");
                if (end == "no answer") { b.Ms += GuildBook.WaitMs + 1; b.Book.Update(); }
                else b.Refuse();
                Is(b.W.Waiting, false, "still waits");
                b.Boxes.Clear();

                bool Is<T>(T got, T want, string of)
                {
                    bool same = EqualityComparer<T>.Default.Equals(got, want);
                    if (!same) wrong.Add($"{what}, {end}: {of} {got}, not {want} ({string.Join(" ", said)})");
                    return same;
                }
            }
        }
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
    }

    [Test, GameData]
    public void AnAnswerThatDoesNotComeFreesTheButtonsAgain()
    {
        var b = new Box(Guild(false));
        b.Click(GuildSpot.Leave);
        b.Say(0);
        b.Ms += GuildBook.WaitMs - 1; b.Book.Update();
        Assert.That(b.W.Waiting, Is.True);
        b.Ms += 2; b.Book.Update();
        Assert.That(b.W.Waiting, Is.False);
        // and the late one still counts: the guild is left, which is said once and closes the window
        int closed = 0;
        var said = new List<string>();
        b.Book.DialogClose += () => closed++;
        b.Book.Box += said.Add;
        b.Answer(new GuildMessage(2) { Result = 0 });
        Assert.That((b.Book.InGuild, closed, string.Join(" ", said)), Is.EqualTo((false, 1, "c38a")));
    }

    /// <summary>The buttons turn gray only when an answer takes longer than a moment, so that a quick one does not flicker.</summary>
    [Test, GameData]
    public void AQuickAnswerDoesNotFlicker()
    {
        var b = new Box(Guild(false));
        b.Click(GuildSpot.Attend);
        Assert.That(b.Sent, Has.Count.EqualTo(1));
        b.Click(GuildSpot.Attend);
        Assert.That(b.Sent, Has.Count.EqualTo(1), "the second click of a double click sends nothing");
        Assert.That(b.Enabled(GuildSpot.Attend), Is.True);
        b.W.Advance(0.2);
        Assert.That(b.Enabled(GuildSpot.Attend), Is.True);
        b.W.Advance(0.2);
        Assert.That(b.Enabled(GuildSpot.Attend), Is.False);
        b.Refuse();
        b.W.Advance(0.01);
        Assert.That(b.Enabled(GuildSpot.Attend), Is.True);
    }

    [Test, GameData]
    public void ADonationIsPickedOnTheSliderAndSentOnce()
    {
        var b = new Box(Guild(false));
        b.Click(GuildSpot.Donate);
        Assert.That((b.W.Popup, b.W.DonateCount, b.W.DonateMax), Is.EqualTo((GuildPopup.Donate, 1, 4)));
        var s = b.W.PartOf(new(GuildSpot.Slider)).Value;
        b.W.MouseDown(s.X + 14, s.Y + 10); b.W.MouseMove(s.X + 900, s.Y + 10); b.W.MouseUp(s.X + 900, s.Y + 10, false);
        Assert.That(b.W.DonateCount, Is.EqualTo(4));
        b.Click(GuildSpot.PopupOk);
        Assert.That(b.TakeSent(), Is.EqualTo(new IOutPacket[] { new GuildDonateRequest(4) }));
        Assert.That(b.W.Popup, Is.EqualTo(GuildPopup.None));
        b.Click(GuildSpot.Donate);
        Assert.That(b.W.Popup, Is.EqualTo(GuildPopup.None), "waits for the answer");
        b.Refuse();
        b.Click(GuildSpot.Donate); b.Click(GuildSpot.PopupCancel);
        Assert.That((b.W.Popup, b.Sent.Count), Is.EqualTo((GuildPopup.None, 0)));
    }

    /// <summary>A press on the bar gives the number the original window gives there; the limits between two numbers were measured on it.</summary>
    [Test, GameData]
    public void APressOnTheSliderGivesTheOriginalsNumber()
    {
        var b = new Box(Guild(false));
        b.Book.Property = _ => new GuildProperty(100_000, 10, 60);
        b.Click(GuildSpot.Donate);
        Assert.That(b.W.DonateMax, Is.EqualTo(10));
        var box = b.W.PopupBox;
        foreach (var (x, count) in new[] { (51, 1), (52, 2), (83, 2), (84, 3), (273, 8), (274, 9), (305, 9), (306, 10) })
        {
            b.W.MouseDown(box.X + x, box.Y + GuildWindow.SliderY); b.W.MouseUp(box.X + x, box.Y + GuildWindow.SliderY, false);
            Assert.That(b.W.DonateCount, Is.EqualTo(count), $"at {x}");
        }
    }

    [Test, GameData]
    public void TheGradesAreSentWithTheRightsThatWereTicked()
    {
        var b = new Box(Guild(true));
        b.Tab(GuildPage.Manage);
        b.Click(GuildSpot.EditGrades);
        Assert.That(Enumerable.Range(0, 8).All(i => !b.Enabled(GuildSpot.Right, i) && b.W.RightOn(i)), Is.True, "the master's grade keeps all");
        b.Click(GuildSpot.GradeTab, 2);
        b.Click(GuildSpot.Right, 1);
        b.Type(GuildField.GradeName, "Knights");
        b.Click(GuildSpot.GradeTab, 1);
        Assert.That(b.Host.Fields.Of(GuildField.GradeName).text, Is.EqualTo("G1"));
        b.Click(GuildSpot.GradeTab, 2);
        Assert.That((b.Host.Fields.Of(GuildField.GradeName).text, b.W.RightOn(1)), Is.EqualTo(("Knights", true)));
        b.Click(GuildSpot.PopupOk);
        Assert.That(b.Sent.OfType<GuildGradeRequest>().Select(r => (r.Index, r.Grade.Name, r.Grade.Permissions)), Does.Contain((2, "Knights", GuildWindowState.MarkRight)));
        Assert.That(b.W.Popup, Is.EqualTo(GuildPopup.None));

        b = new Box(Guild(true));
        b.Tab(GuildPage.Manage);
        b.Click(GuildSpot.EditGrades); b.Type(GuildField.GradeName, ""); b.Click(GuildSpot.PopupOk);
        Assert.That((b.Told.Contains("onChangeGrade([])"), b.Sent.Count), Is.EqualTo((false, 0)), "a grade without a name is not sent");
    }

    [Test, GameData]
    public void AMembersGradeIsPickedFromTheList()
    {
        var b = new Box(Guild(true));
        b.Tab(GuildPage.Manage);
        b.Click(GuildSpot.MemberGrade);
        Assert.That((b.W.Popup, b.TakeTold().Single()), Is.EqualTo((GuildPopup.None, "onChageGradeError(2)")), "not the own one");
        b.Boxes.Clear();
        b.Click(GuildSpot.Row, 3);
        string name = b.W.Chosen.Name;
        b.Click(GuildSpot.MemberGrade); b.Click(GuildSpot.NewGrade);
        Assert.That(b.W.Menu, Is.EqualTo(GuildMenu.Grade));
        b.Click(GuildSpot.MenuRow, 2);
        Assert.That((b.W.Menu, b.W.NewGrade), Is.EqualTo((GuildMenu.None, 3)));
        b.Click(GuildSpot.PopupOk);
        Assert.That(b.TakeTold(), Is.EqualTo(new[] { $"onChangeMemberGrade({name},3)" }));
    }

    [Test, GameData]
    public void AGiftGoesToTheChosenMemberWithNoMoreThanThereAre()
    {
        var b = new Box(Guild(false, All));
        b.C.OpenCategoryPage("Storage");
        Assert.That(b.W.Page, Is.EqualTo(GuildPage.Storage));
        Assert.That(b.W.ShownSlots, Is.EqualTo((0, 2)));
        b.Click(GuildSpot.Gift);
        Assert.That((b.W.Popup, b.Sent.Count), Is.EqualTo((GuildPopup.None, 0)), "nothing is chosen");
        b.Click(GuildSpot.Slot, 0);
        b.Click(GuildSpot.Gift);
        Assert.That((b.W.Popup, b.Enabled(GuildSpot.PopupOk)), Is.EqualTo((GuildPopup.Gift, false)), "nobody is chosen");
        b.Click(GuildSpot.Receiver);
        Assert.That(b.Host.Fields.Of(GuildField.Count).visible, Is.False, "the list lies over the number");
        b.Click(GuildSpot.MenuRow, 1);
        b.Type(GuildField.Count, "99");
        Assert.That((b.W.GiftCount, b.Host.Fields.Of(GuildField.Count).text), Is.EqualTo((7, "7")));
        b.Type(GuildField.Count, "4");
        b.Told.Clear();
        b.Click(GuildSpot.PopupOk);
        Assert.That(b.TakeTold(), Is.EqualTo(new[] { $"onGiftGuildItem({b.W.Receivers[1].Name},20000004,1,4)" }));
    }

    [Test, GameData]
    public void TheLetterIsAskedAboutAndClearedWhenItWasSent()
    {
        var b = new Box(Guild(false, GuildWindowState.MailRight));
        b.Click(GuildSpot.Mail);
        b.Click(GuildSpot.PopupOk);
        Assert.That((b.Boxes.Count, b.Sent.Count), Is.EqualTo((0, 0)), "an empty letter is refused");
        b.Type(GuildField.MailTitle, "Hello"); b.Type(GuildField.MailBody, "to all of you");
        b.Click(GuildSpot.PopupOk);
        Assert.That((b.Boxes.Count, b.Sent.Count), Is.EqualTo((1, 0)));
        b.Say(1);
        Assert.That((b.Sent.Count, b.W.Popup, b.W.Mail.Title), Is.EqualTo((0, GuildPopup.Mail, "Hello")), "no: the letter stays");
        b.Click(GuildSpot.PopupOk);
        b.Say(0);
        Assert.That(b.TakeSent(), Is.EqualTo(new IOutPacket[] { new GuildMailRequest("Hello", "to all of you") }));
        Assert.That((b.W.Popup, b.W.Mail), Is.EqualTo((GuildPopup.None, ("", ""))));
        b.Refuse();
        b.Click(GuildSpot.Mail);
        Assert.That(b.Host.Fields.Of(GuildField.MailBody).text, Is.EqualTo(""));
    }

    /// <summary>The place in the guild that the older guilds sell and the newer ones get with their level.</summary>
    [Test, GameData]
    public void OnlyTheOlderGuildsSellRoomAndTheRightsThatGoWithThem()
    {
        var (old, now) = (new Box(Guild(true), features: OldGuilds), new Box(Guild(true)));
        Assert.That((old.Enabled(GuildSpot.Capacity), now.W.PartOf(new(GuildSpot.Capacity))), Is.EqualTo((true, (GuildPart?)null)));
        int Rights(Box b)
        {
            b.Tab(GuildPage.Manage);
            b.Click(GuildSpot.EditGrades);
            return Enumerable.Range(0, GuildWindowState.GradeRights.Length).Count(i => b.W.PartOf(new(GuildSpot.Right, i)) != null);
        }
        Assert.That((Rights(old), Rights(now)), Is.EqualTo((GuildWindowState.GradeRights.Length, GuildWindowState.GradeRights.Length - 2)));
    }

    /// <summary>More places for an older guild: asked first, no sends nothing, yes sends once; at the most places there is only the refusal.</summary>
    [Test, GameData]
    public void MorePlacesAreAskedAboutAndBoughtOnce()
    {
        var b = new Box(Guild(true), features: OldGuilds);
        (b.Book.Global, b.Book.OldLevels) = (true, true);
        b.Click(GuildSpot.Capacity);
        Assert.That((b.Boxes.Count, b.Sent.Count), Is.EqualTo((1, 0)));
        b.Say(1);
        Assert.That(b.Sent, Is.Empty);
        b.Click(GuildSpot.Capacity);
        b.Say(0);
        b.Click(GuildSpot.Capacity);
        Assert.That((b.TakeSent().Single(), b.Boxes.Count), Is.EqualTo((new GuildExtendCapacityRequest(), 0)), "nothing more while the answer is out");
        b.Answer(new GuildMessage(0x42) { Value = OldGuildLevels.MostPlaces });
        b.Boxes.Clear();
        b.Click(GuildSpot.Capacity);
        Assert.That(b.Boxes.Single().Msg, Is.EqualTo("s_guild_ui_extend_max"));
        Assert.That(b.Sent, Is.Empty);
    }

    /// <summary>The question for more places is the global client's: the price first, then the places.</summary>
    [Test, GameData("gms2")]
    public void TheQuestionForMorePlacesNamesThePriceAndThePlaces()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        var b = new Box(Guild(true), features: OldGuilds, before: c => { c.CommonByKey = k => tables.Common(k) ?? ""; c.Common = tables.Common; });
        b.Book.OldLevels = true;
        b.Click(GuildSpot.Capacity);
        string asked = b.Boxes.Single().Msg;
        Assert.That(asked, Does.Contain(OldGuildLevels.NextPlacesPrice(50).ToString()).And.Contain(OldGuildLevels.NextPlaces(50).ToString()));
        Assert.That(asked, Is.EqualTo(ClientFormat.Format(tables.Common("s_guild_ui_extend_member"), OldGuildLevels.NextPlacesPrice(50), OldGuildLevels.NextPlaces(50))));
    }

    /// <summary>What a question names a price for is paid at that price: when it changed meanwhile, yes asks again and pays nothing yet.</summary>
    [Test, GameData]
    public void AChangedPriceIsAskedAboutAgain()
    {
        var cases = new (string What, bool Old, GuildPage Page, GuildSpot Spot, Action<Box> Change)[]
        {
            ("use a skill", false, GuildPage.Skill, GuildSpot.UseSkill, static b => b.Book.GuildSkillSaleRate = () => 5000),
            ("raise a skill", false, GuildPage.Skill, GuildSpot.UpgradeSkill, Raised),
            ("use a skill of one's own", false, GuildPage.MemberSkill, GuildSpot.UseSkill, static b => b.Book.GuildPersonalSkillSaleRate = () => 5000),
            ("raise a skill of one's own", false, GuildPage.MemberSkill, GuildSpot.UpgradeSkill, Raised),
            ("raise a helper", false, GuildPage.House, GuildSpot.Npc, static b => { b.Book.Info.HouseLevel = 99; for (int kind = 0; kind < 20; kind++) b.Book.Info.Npcs.Add(new(kind, 1)); }),
            ("more places", true, GuildPage.Info, GuildSpot.Capacity, static b => b.Book.Info.MaxMembers = 60),
        };
        foreach (var (what, old, page, spot, change) in cases)
        {
            var guild = old ? Guild(true) : RichGuild();
            guild.OldLevels = old;
            uint tick = 10_000;
            guild.TickMs = () => tick;
            var b = new Box(guild, features: old ? OldGuilds : null, before: c =>
            {
                c.EffectIcon = (_, _) => "x.png"; c.EffectText = (_, _, part) => part; c.FieldCapacity = _ => 50; c.Events = guild.Events;
                c.CommonByKey = static k => k + " {0} {1} {2}";
            });
            if (b.W.Page != page) b.Tab(page);
            if (page == GuildPage.House) b.W.PickInner(1);
            First(b, spot);
            string asked = b.Boxes.Single().Msg;
            change(b);
            b.Say(0);
            Assert.That((b.Sent.Count, b.Boxes.Count), Is.EqualTo((0, 1)), what + ": asks again");
            Assert.That(b.Boxes[0].Msg, Is.Not.EqualTo(asked), what);
            b.Say(1);
            Assert.That(b.Sent, Is.Empty, what + ": no");
            First(b, spot);
            b.Say(0);
            Assert.That((b.Sent.Count, b.Boxes.Count), Is.EqualTo((1, 0)), what + ": the price is as asked");
        }
        static void Raised(Box b) { var s = b.Book.Info.Skills; for (int i = 0; i < s.Count; i++) s[i] = s[i] with { Level = 2 }; }
    }

    /// <summary>A label twice as wide as its button goes on two lines; one that nearly fits, one word and a low button keep theirs.</summary>
    [TestCase("Increase the number of members", 230, 19, 100, 23, true)]
    [TestCase("Guild notice", 90, 19, 100, 23, false)]
    [TestCase("Guild notice", 115, 19, 100, 23, false)]
    [TestCase("Mitgliederzahl", 230, 19, 100, 23, false)]
    [TestCase("Increase the number", 180, 19, 100, 14, false)]
    public void ALongLabelTakesTwoLines(string label, double width, double line, double room, double height, bool two)
        => Assert.That(GuildWindow.InTwoLines(label, width, line, room, height), Is.EqualTo(two));

    /// <summary>The answer to the first click of a double click can be here before the second one, which must not answer the next who asks,
    /// take back the request just made, or enter the event just opened.</summary>
    [Test, GameData]
    public void TheSecondClickOfADoubleClickDoesNothing()
    {
        foreach (var (spot, page) in new[] { (GuildSpot.Accept, GuildPage.Accept), (GuildSpot.Reject, GuildPage.Accept), (GuildSpot.Listed, GuildPage.Accept), (GuildSpot.Join, GuildPage.Join), (GuildSpot.Event, GuildPage.Event) })
        {
            var guild = page == GuildPage.Join ? Seeking() : RichGuild();
            var b = new Box(guild, before: c => { c.FieldCapacity = _ => 50; c.Events = guild.Events; });
            if (b.W.Page != page) b.Tab(page);
            if (page == GuildPage.Join)
                b.Book.Apply(new GuildMessage(0x57) { SearchCount = 2, Results = Enumerable.Range(0, 2).Select(i => new GuildSearchEntry { GuildId = 50 + i, Name = "Guild" + i, MemberCount = 5, Capacity = 60, MasterId = 70 + i, MasterName = "Master" + i }).ToList() });
            b.TakeSent();
            First(b, spot);
            Assert.That(b.TakeSent(), Has.Length.EqualTo(1), spot + ": the first");
            b.Refuse();                                    // whatever comes frees the buttons
            b.Boxes.Clear();
            b.Ms += 200;
            First(b, spot);
            Assert.That(b.TakeSent(), Is.Empty, spot + ": the second");
            b.Ms += GuildWindow.DoubleClickMs;
            First(b, spot);
            Assert.That(b.TakeSent(), Has.Length.EqualTo(1), spot + ": a new one");
        }
    }

    /// <summary>The tick of the search list shows what the guild has: a refusal, no answer and a click that is not sent put it back.</summary>
    [Test, GameData]
    public void TheTickOfTheSearchListIsTheGuilds()
    {
        var b = new Box(RichGuild());
        b.Tab(GuildPage.Accept);
        foreach (bool answer in new[] { true, false })
        {
            b.Ms += 1000;
            b.Click(GuildSpot.Listed);
            Assert.That((b.W.Listed, b.TakeSent().Length), Is.EqualTo((true, 1)));
            if (answer) b.Refuse(); else { b.Ms += GuildBook.WaitMs + 1; b.Book.Update(); }
            b.Boxes.Clear();
            Assert.That(b.W.Listed, Is.False, "answer " + answer);
        }
        b.Ms += 1000;
        b.Click(GuildSpot.Listed);
        b.Answer(new GuildMessage(0x44) { Focus = 1, Value = b.Book.Propensity });
        Assert.That((b.W.Listed, b.W.Waiting), Is.EqualTo((true, false)));
        b.Book.Info.Grades[0] = new GuildGrade(0, "G0", 0);
        b.Book.Info.MasterCharId = 13;
        b.Ms += 1000; b.TakeSent();
        b.Click(GuildSpot.Listed);
        if (b.TakeSent().Length == 0) Assert.That(b.W.Listed, Is.True, "without the right");
    }

    /// <summary>The order by raid points comes with the raids; whoever has the most is first, and those who are away stay behind.</summary>
    [Test, GameData]
    public void TheMembersCanBeSortedByTheirRaids()
    {
        var without = new Box(Guild(true), features: static f => f != GuildDialogController.RaidFeature);
        without.W.SetSort((int)GuildSort.Raid);
        Assert.That((without.W.SortCount, without.W.Sort), Is.EqualTo((GuildWindowState.SortLabels.Length - 1, 0)));
        var book = Guild(true);
        for (int i = 0; i < book.Info.Members.Count; i++) book.Info.Members[i].Raid[1] = i * 7 % 10;
        var b = new Box(book);
        b.Tab(GuildPage.Member);
        b.W.SetSort((int)GuildSort.Raid);
        var here = b.W.Members.Where(m => !m.Offline).Select(m => m.Raid).ToArray();
        Assert.That(here, Is.EqualTo(here.OrderByDescending(r => r)).And.Some.GreaterThan(0));
        Assert.That(b.W.Members.Select(m => m.Offline), Is.Ordered);
    }

    /// <summary>What lies behind an open small window takes no click: the tabs, the bottom's buttons, the page and the window's close button.</summary>
    [Test, GameData]
    public void NothingBehindASmallWindowTakesAClick()
    {
        var b = new Box(Guild(true));
        foreach (var popup in new[] { GuildSpot.Donate, GuildSpot.Mail, GuildSpot.Propensity })
        {
            b.Click(popup);
            var open = b.W.Popup;
            Assert.That(open, Is.Not.EqualTo(GuildPopup.None));
            b.Click(GuildSpot.Tab, 1); b.Click(GuildSpot.Attend); b.Click(GuildSpot.Close);
            for (int i = 0; i < 30; i++) b.Host.Advance(0.05);
            Assert.That((b.W.Page, b.W.Popup, b.Sent.Count, b.C.IsClosed), Is.EqualTo((GuildPage.Info, open, 0, false)), popup.ToString());
            b.W.ClosePopup();
        }
        b.Click(GuildSpot.Attend);
        Assert.That(b.Sent, Has.Count.EqualTo(1), "and does again when it is closed");
    }

    /// <summary>Escape closes the list, then the small window, then the guild window.</summary>
    [Test, GameData]
    public void EscapeClosesTheInnermostFirst()
    {
        var b = new Box(Guild(true));
        b.Tab(GuildPage.Manage);
        b.W.PickMember("Boss");
        b.Click(GuildSpot.MemberGrade); b.Click(GuildSpot.NewGrade);
        Assert.That(b.C.EscapeKey(), Is.True);
        Assert.That((b.W.Menu, b.W.Popup), Is.EqualTo((GuildMenu.None, GuildPopup.MemberGrade)));
        Assert.That(b.C.EscapeKey(), Is.True);
        Assert.That(b.W.Popup, Is.EqualTo(GuildPopup.None));
        b.C.EscapeKey();
        for (int i = 0; i < 30; i++) b.Host.Advance(0.05);
        Assert.That(b.C.IsClosed, Is.True);
        Assert.That(b.Sent, Is.Empty);
    }

    /// <summary>The place of a member can change between the button going down and up: nobody else is taken for them.</summary>
    [Test, GameData]
    public void APressEndsWhenAnotherRowTakesThePlace()
    {
        var b = new Box(Guild(true));
        b.Tab(GuildPage.Manage);
        var p = b.W.PartOf(new(GuildSpot.Row, 2)).Value;
        string pressed = b.W.Managed[2].Name, chosen = b.W.Chosen.Name;
        b.W.MouseDown(p.X + 40, p.Y + 20);
        b.Answer(new GuildMessage(0x13) { Name = pressed });
        Assert.That(b.W.Managed[2].Name, Is.Not.EqualTo(pressed));
        b.W.MouseUp(p.X + 40, p.Y + 20, false);
        Assert.That(b.W.Chosen.Name, Is.EqualTo(chosen));
    }

    /// <summary>Everything on a page is inside the window, and what can be clicked lies over nothing else that can.</summary>
    [Test, GameData]
    public void EveryPartIsInsideTheWindowAndCoversNoOther()
    {
        bool na = LobbyFeatures.LocaleOf(TestData.Packs(DataSets.Dir())) == "NA";
        foreach (var b in new[] { new Box(Guild(true), na), new Box(Outside(), na) })
        {
            foreach (string page in new[] { "Join", "Create", "Info", "Member", "Manager", "Skill", "MemberSkill", "Event", "House", "Storage", "Raid", "ChampionShip", "ChampionShipHistroy", "AcceptMember" })
            {
                b.C.OpenCategoryPage(page);
                for (int inner = 0; inner == 0 || inner < GuildWindowState.InnerTabs(b.W.Page).Count; inner++) { b.W.PickInner(inner); Check(page + " " + inner); }
            }
            if (!b.Book.InGuild) continue;
            b.C.OpenCategoryPage("Manager");
            b.W.PickMember("Boss");
            foreach (var open in new Action[] { b.W.PickGrades, b.W.PickMail, b.W.PickPropensity, b.W.PickMemberGrade, b.W.PickDonate }) { open(); Check(b.W.Popup.ToString()); b.W.ClosePopup(); }

            void Check(string where)
            {
                var parts = b.W.Parts.Where(p => p.Symbol != null).ToList();
                foreach (var p in b.W.Parts) Assert.That(p.X >= 0 && p.Y >= 0 && p.X + p.Width <= GuildWindow.Width && p.Y + p.Height <= GuildWindow.Height, Is.True, $"{where}: {p.Hit} is inside the window");
                for (int i = 0; i < parts.Count; i++)
                    for (int j = 0; j < i; j++)
                    {
                        var (p, o) = (parts[i], parts[j]);
                        if ((p.Area is GuildArea.Popup) != (o.Area is GuildArea.Popup)) continue;
                        Assert.That(p.X + p.Width <= o.X + 0.5 || o.X + o.Width <= p.X + 0.5 || p.Y + p.Height <= o.Y + 0.5 || o.Y + o.Height <= p.Y + 0.5, Is.True, $"{where}: {p.Hit} and {o.Hit}");
                    }
            }
        }
    }

    /// <summary>The option "Original windows" and a new layout replace the window while it is open: the new one has what the old one showed,
    /// and closing right after opening leaves nothing behind.</summary>
    [Test, GameData]
    public void AWindowMadeAnewShowsTheGuildAgainAndTheOldOneIsLetGo()
    {
        var b = new Box(Guild(true));
        var old = b.Host;
        b.Open();
        old.Release();
        Assert.That(b.C.Native, Is.SameAs(b.Host.Window), "the old one's end does not take the new one away");
        Assert.That((b.W.Page, b.W.Members.Count, b.W.IsMaster), Is.EqualTo((GuildPage.Info, 10, true)));
        b.Host.Release();
        Assert.That(b.C.Native, Is.Null);
        b.C.Close();
    }

    /// <summary>Guilds of one, of sixty and of a hundred: every member can be reached, and who comes, goes or logs in does not move the list.</summary>
    [Test, GameData]
    public void AListKeepsItsPlaceWhenMembersComeAndGo([Values(1, 60, 100)] int members)
    {
        var b = new Box(Guild(true, 0, members));
        foreach (var page in new[] { GuildPage.Member, GuildPage.Manage })
        {
            b.Tab(page);
            var rows = page == GuildPage.Member ? b.W.Members : b.W.Managed;
            Assert.That(rows, Has.Count.EqualTo(members));
            b.W.List.MoveTo(int.MaxValue);
            Assert.That(b.W.ShownRows.End, Is.EqualTo(members), page + ": the last one can be reached");
            if (members == 1) continue;
            int at = members / 2;
            b.W.List.MoveTo(at);
            b.Answer(new GuildMessage(0x18) { Name = b.Book.Info.Members[2].Name, Time = 1_700_000_000 });
            b.Answer(new GuildMessage(0x17) { Name = b.Book.Info.Members[2].Name });
            Assert.That(b.W.List.First, Is.EqualTo(at), page + ": one logged in");
            string gone = b.Book.Info.Members[^1].Name;
            b.Answer(new GuildMessage(0x13) { Name = gone });
            Assert.That((b.W.List.First, b.Book.FindMemberByName(gone)), Is.EqualTo((at, (GuildMember)null)), page + ": one left");
            members--;
            // at the end the list goes back with those who leave
            b.W.List.MoveTo(int.MaxValue);
            b.Answer(new GuildMessage(0x13) { Name = b.Book.Info.Members[^1].Name });
            members--;
            _ = b.W.Parts;
            Assert.That(b.W.ShownRows.End, Is.EqualTo(members), page + ": no empty row at the end");
        }
    }
}
