using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The guild window for fingers over its real controller: a tap on a row only chooses it, a button asks and sends as the
/// desktop's does and once, and the way back closes the innermost first.</summary>
[DataFixture]
public class PhoneGuildWindowTests
{
    sealed class Folder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.GetValueOrDefault(file);
        public void Write(string file, string text) => Files[file] = text;
    }

    sealed class Page
    {
        public readonly GuildBook Book;
        public readonly GuildDialogController C;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly PhoneGuildWindow W;
        public readonly PhoneGuildHost Host;
        public double Now = 100;
        public GuildWindowState Guild => W.Guild;

        public Page(GuildBook book, double text = 1, Func<int, bool> features = null, Folder folder = null, PhoneScreen? screen = null)
        {
            Book = book;
            book.Send = Sent.Add;
            C = GuildWindowTests.ControllerOf(book, Boxes, false, features);
            (W, Host) = Lay(text, folder, screen);
        }

        public (PhoneGuildWindow, PhoneGuildHost) Lay(double text = 1, Folder folder = null, PhoneScreen? screen = null)
        {
            var w = new PhoneGuildWindow(new PhoneKit(new PhoneMetrics(screen ?? PhonePartsTests.Phone, PhoneGuildWindow.LayoutWidth, text), new PhonePartsTests.Letters())) { Clock = () => Now };
            C.Native = null;
            var host = new PhoneGuildHost(C, w);
            var ui = new UiHost(host.Player, C, new UiModel(GameTables.Shared(TestData.Packs(DataSets.Dir()), "en")) { HasLocalPlayer = true }) { Folder = folder };
            Assert.That(ui.Load(), Is.True);
            for (int i = 0; i < 30; i++) host.Advance(0.05);
            Sent.Clear();
            return (w, host);
        }

        public PhonePart Part(PhoneArea area, string name) { W.Settle(); return area.Hidden ? null : area.Find(name); }
        public bool Can(PhoneArea area, string name) => Part(area, name) is { Why: null, Tap: not null };

        public void Tap(PhoneArea area, string name, int times = 1, Action between = null)
        {
            var p = Part(area, name);
            Assert.That(p, Is.Not.Null, name + " is there");
            if (area.List != null && area.List.Parts.Contains(p)) area.List.Scroll.Jump(Math.Clamp(p.Box.Y, 0, area.List.Scroll.Max));
            var b = area.Parts.Contains(p) ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
            var (x, y) = (b.X + b.W / 2.0, b.Y + b.H / 2.0);
            for (int i = 0; i < times; i++)
            {
                W.MouseDown(x, y);
                between?.Invoke();
                W.Settle();
                W.MouseUp(x, y, false);
                Now += 0.05;
            }
            Now++;       // a second tap this soon after it would count for nothing
        }

        public void Row(string name)
        {
            var rows = Guild.Page == GuildPage.Manage ? Guild.Managed : Guild.Members;
            Tap(W.List, "member " + rows.TakeWhile(m => m.Name != name).Count());
        }
        public void Tab(string name) { Tap(W.Tabs, "tab " + name); Sent.Clear(); }
        public void Refuse() => Book.Apply(new GuildMessage(0x4f) { ErrorKind = 1, ErrorCode = 1 });
        public Type[] Take() { var t = Sent.Select(p => p.GetType()).ToArray(); Sent.Clear(); return t; }
        public void Say(int button)
        {
            var b = Boxes.Single();
            Boxes.Clear();
            if (b.Callback is { } answer) answer(button, b); else b.Listener.OnMessageBox(null, button, b.Extra);
        }
        public void Type(GuildField f, string text)
        {
            var field = Host.Fields.Of(f);
            Assert.That(field.visible, Is.True, f + " can be typed in");
            field.text = text;
            Host.Player.Call(field, "dispatchEvent", new object[] { Host.Player.RT.GetClass("flash.events.Event").Construct("change") });
        }
    }

    static readonly Func<int, bool> OldGuilds = static f => f != GuildDialogController.GuildLevelsFeature;

    static IEnumerable<(string What, bool Master, Action<Page> Ask, Type Sends)> Questions()
    {
        yield return ("leave", false, p => p.Tap(p.W.Detail, "leave"), typeof(GuildLeaveRequest));
        yield return ("break up", true, p => p.Tap(p.W.Detail, "leave"), typeof(GuildBreakRequest));
        yield return ("expel", true, p => { p.Tab("Manager"); p.Row("Boss"); p.Tap(p.W.Detail, "expel"); }, typeof(GuildExpelRequest));
        yield return ("hand over", true, p => { p.Tab("Manager"); p.Row("Boss"); p.Tap(p.W.Detail, "master"); }, typeof(GuildChangeMasterRequest));
    }

    /// <summary>What cannot be taken back asks first: no sends nothing, yes sends once, and the button waits for the answer.</summary>
    [Test, GameData]
    public void WhatCannotBeTakenBackAsksFirstAndIsSentOnce()
    {
        foreach (var (what, master, ask, sends) in Questions())
        {
            var p = new Page(GuildWindowTests.Guild(master, 0, what == "break up" ? 1 : 10));
            ask(p);
            Assert.That((p.Boxes.Count, p.Sent.Count), Is.EqualTo((1, 0)), what + ": asks, sends nothing");
            if (what is "leave" or "break up") Assert.That(p.Boxes[0].Msg, Does.StartWith("Gd\n"), what + ": names the guild");
            p.Say(1);
            Assert.That(p.Sent, Is.Empty, what + ": no");
            ask(p);
            p.Say(0);
            Assert.That(p.Take(), Is.EqualTo(new[] { sends }), what + ": yes");
            string button = what is "expel" ? "expel" : what is "hand over" ? "master" : "leave";
            Assert.That(p.Can(p.W.Detail, button), Is.False, what + ": waits");
            p.Tap(p.W.Detail, button, times: 2);
            Assert.That((p.Boxes.Count, p.Sent.Count), Is.EqualTo((0, 0)), what + ": nothing more while the answer is out");
            p.Refuse();
            Assert.That(p.Can(p.W.Detail, button), Is.True, what + ": refused, so it can be asked again");
        }
    }

    [Test, GameData]
    public void ATapOnARowOnlyChoosesIt()
    {
        var p = new Page(GuildWindowTests.Guild(true));
        foreach (var (tab, row) in new[] { ("Member", "member 1"), ("Manager", "member 2"), ("Storage", "slot 0") })
        {
            p.Tab(tab);
            p.Tap(p.W.List, row, times: 2);
            Assert.That((p.Sent.Count, p.Boxes.Count, p.W.PopupName), Is.EqualTo((0, 0, (string)null)), tab);
        }
    }

    [Test, GameData]
    public void WhatARankMayNotDoSaysSoAndDoesNothing()
    {
        var p = new Page(GuildWindowTests.Guild(false), features: OldGuilds);
        foreach (var (area, name) in new[] { (p.W.Bar, "invite"), (p.W.Bar, "mail"), (p.W.List, "notice"), (p.W.List, "mark"), (p.W.List, "capacity") })
        {
            Assert.That(p.Part(area, name)?.Why, Is.Not.Null.And.Not.Empty, name);
            p.Tap(area, name);
        }
        Assert.That((p.Boxes.Count, p.Sent.Count, p.W.PopupName), Is.EqualTo((0, 0, (string)null)));
        foreach (var (right, name) in new[] { (GuildWindowState.InviteRight, "invite"), (GuildWindowState.MailRight, "mail") })
        {
            p = new Page(GuildWindowTests.Guild(false, right));
            foreach (string other in new[] { "invite", "mail" }) Assert.That(p.Can(p.W.Bar, other), Is.EqualTo(other == name), right + ": " + other);
        }
    }

    /// <summary>For a day after joining the buffs are shown but neither used nor raised; the buttons say why.</summary>
    [Test, GameData]
    public void ANewMemberUsesNoBuffsForADay([Values("Skill", "MemberSkill")] string tab)
    {
        const long joined = 1_700_000_000;
        var book = GuildWindowTests.RichGuild();
        book.Me.Fc8 = joined;
        foreach (bool early in new[] { true, false })
        {
            book.ServerTime = () => joined + (early ? 86399 : 86400);
            var p = new Page(book);
            p.C.EffectIcon = (_, _) => "x.png";
            p.C.EffectText = (_, _, what) => what;
            p.Tab(tab);
            foreach (string name in new[] { "use", "upgrade" })
            {
                Assert.That(p.Can(p.W.Detail, name), Is.EqualTo(!early), $"{name}, early {early}");
                p.Tap(p.W.Detail, name);
                if (early) Assert.That((p.Boxes.Count, p.Sent.Count), Is.EqualTo((0, 0)), name);
                p.Boxes.Clear();
            }
            p.Guild.PickSkill(p.Guild.Skills(p.Guild.Page).Rows[0].Id, false);
            Assert.That(p.Boxes.Count + p.Sent.Count, Is.EqualTo(early ? 0 : 1));
            p.Boxes.Clear();
        }
    }

    [Test, GameData]
    public void ADonationIsSentOnceAndNeverMoreThanThereIs()
    {
        var p = new Page(GuildWindowTests.Guild(false));
        p.Tap(p.W.Bar, "donate");
        p.Tap(p.W.Popup, "no");
        Assert.That((p.W.PopupName, p.Sent.Count), Is.EqualTo(((string)null, 0)));
        p.Tap(p.W.Bar, "donate");
        p.Tap(p.W.Popup, "-1");
        Assert.That(p.Guild.DonateCount, Is.EqualTo(1));
        p.Tap(p.W.Popup, "+1", times: 9);
        Assert.That(p.Guild.DonateCount, Is.EqualTo(p.Guild.DonateMax));
        p.Tap(p.W.Popup, "yes", times: 2);
        Assert.That(p.Sent, Is.EqualTo(new IOutPacket[] { new GuildDonateRequest(4) }), "a double tap is one donation");
        p.Tap(p.W.Bar, "donate");
        Assert.That(p.W.PopupName, Is.Null, "waits for the answer");
        p.Refuse();
        Assert.That(p.Can(p.W.Bar, "donate"), Is.True);
    }

    [Test, GameData]
    public void AMembersRankIsChosenAndSentOnce()
    {
        var p = new Page(GuildWindowTests.Guild(true));
        p.Tab("Manager");
        p.Row("Ne");
        p.Tap(p.W.Detail, "grade");
        Assert.That((p.W.PopupName, p.Part(p.W.Popup, "grade 0")), Is.EqualTo(("guild MemberGrade", (PhonePart)null)), "nobody is made the master here");
        int other = p.Guild.NewGrade == 4 ? 5 : 4;
        p.Tap(p.W.Popup, "grade " + other);
        Assert.That(p.Sent, Is.Empty);
        p.Tap(p.W.Popup, "yes", times: 2);
        Assert.That((p.Take().Length, p.W.PopupName), Is.EqualTo((1, (string)null)));
    }

    [Test, GameData]
    public void AGiftNeedsAMemberAndIsSentOnce()
    {
        var book = GuildWindowTests.Guild(true);
        (book.ItemSlotMax, book.ItemHasStringTag0xd7) = (static _ => 100, static _ => false);
        var p = new Page(book);
        p.Tab("Storage");
        p.Tap(p.W.List, "slot 0");
        p.Tap(p.W.Detail, "gift");
        Assert.That(p.Can(p.W.Popup, "yes"), Is.False, "nobody is chosen");
        p.Tap(p.W.Popup, "receiver 1");
        p.Tap(p.W.Popup, "most");
        Assert.That(p.Guild.GiftCount, Is.EqualTo(7));
        p.Tap(p.W.Popup, "yes", times: 2);
        Assert.That(p.Sent.OfType<GuildStorageGiftRequest>().Select(g => (g.Receiver, g.Item.Count)), Is.EqualTo(new[] { (p.Guild.Receivers[1].Name, 7) }));
    }

    /// <summary>The letter to all: asked about, sent once, and kept when the answer to the question is no.</summary>
    [Test, GameData]
    public void TheLetterIsAskedAboutAndSentOnce()
    {
        var p = new Page(GuildWindowTests.Guild(false, GuildWindowState.MailRight));
        p.Tap(p.W.Bar, "mail");
        p.Type(GuildField.MailTitle, "Hello"); p.Type(GuildField.MailBody, "to all of you");
        p.Tap(p.W.Popup, "yes");
        p.Say(1);
        Assert.That((p.Sent.Count, p.W.PopupName, p.Guild.Mail.Title), Is.EqualTo((0, "guild Mail", "Hello")));
        p.Tap(p.W.Popup, "yes");
        p.Say(0);
        Assert.That(p.Sent, Is.EqualTo(new IOutPacket[] { new GuildMailRequest("Hello", "to all of you") }));
        Assert.That((p.W.PopupName, p.Guild.Mail), Is.EqualTo(((string)null, ("", ""))));
    }

    static GuildBook Asked()
    {
        var b = GuildWindowTests.Guild(true);
        b.Apply(new GuildMessage(0x55) { GuildRequests = Enumerable.Range(0, 3).Select(i => new GuildJoinRequestForGuild { Id = 900 + i, GuildId = 7, CharId = 300 + i, Name = "Asks" + i, JobCode = 10, Level = 20, Time = 1_700_000_000 }).ToList() });
        return b;
    }

    [TestCase("accept", true), TestCase("reject", false), GameData]
    public void AnApplicantIsAnsweredOnce(string button, bool accept)
    {
        var p = new Page(Asked());
        p.Tab("AcceptMember");
        Assert.That(p.Part(p.W.Detail, button), Is.Null, "nobody is chosen yet");
        p.Tap(p.W.List, "request 1");
        Assert.That(p.Sent, Is.Empty);
        p.Tap(p.W.Detail, button, times: 2);
        p.Tap(p.W.Detail, accept ? "reject" : "accept");
        Assert.That(p.Take(), Is.EqualTo(new[] { typeof(GuildRespondRequest) }), "a double tap and the other button beside it send nothing more");
    }

    /// <summary>A list that changes under the finger never hands the tap to another player.</summary>
    [Test, GameData]
    public void ATapMeansTheMemberItBeganOn()
    {
        var p = new Page(GuildWindowTests.Guild(true));
        p.Tab("Manager");
        p.Row("Ne");
        p.Tap(p.W.Detail, "expel", between: () => p.Guild.PickMember("Boss"));
        Assert.That((p.Boxes.Count, p.Sent.Count), Is.EqualTo((0, 0)), "the button was put on for another member");
        string chosen = p.Guild.Chosen.Name, pressed = p.Guild.Managed[2].Name;
        p.Tap(p.W.List, "member 2", between: () => p.Book.Apply(new GuildMessage(0x13) { Name = pressed }));
        Assert.That(p.Guild.Chosen.Name, Is.EqualTo(chosen), "the row that slid under the finger is not chosen");
    }

    [Test, GameData]
    public void TheWayBackClosesTheInnermostFirst()
    {
        var p = new Page(GuildWindowTests.Guild(true));
        p.Tab("Member");
        p.Tap(p.W.List, "sort");
        Assert.That(p.W.PopupName, Is.Not.Null);
        Assert.That((p.C.EscapeKey(), p.W.PopupName, p.C.IsClosed), Is.EqualTo((true, (string)null, false)));
        p.Tap(p.W.Bar, "donate");
        p.W.Back();
        Assert.That((p.W.PopupName, p.C.IsClosed, p.Sent.Count), Is.EqualTo(((string)null, false, 0)));
        p.W.Back();
        for (int i = 0; i < 30; i++) p.Host.Advance(0.05);
        Assert.That((p.C.IsClosed, p.Sent.Count), Is.EqualTo((true, 0)));
    }

    /// <summary>A leader's tabs are more than the column shows: the open one is in view when the page opens, and a swipe away from it is kept.</summary>
    [Test, GameData]
    public void TheOpenTabIsInView()
    {
        var p = new Page(GuildWindowTests.Guild(true));
        p.Tab("Manager");
        var was = p.W;
        var (w, _) = p.Lay(1.5);
        w.TakeOver(was, true);
        w.Settle();
        var list = w.Tabs.List;
        Assert.That(list.Scroll.Max, Is.GreaterThan(0), "the column scrolls");
        var open = list.Parts[w.Guild.Category].Box;
        Assert.That((open.Y >= list.Scroll.Offset, open.Bottom <= list.Scroll.Offset + list.View.H), Is.EqualTo((true, true)));
        list.Scroll.Jump(0);
        p.Book.Apply(new GuildMessage(0x55) { GuildRequests = new List<GuildJoinRequestForGuild> { new() { Id = 900, GuildId = 7, CharId = 300, Name = "Asks", JobCode = 10, Level = 20, Time = 1_700_000_000 } } });
        w.Settle();
        Assert.That(list.Scroll.Offset, Is.EqualTo(0));
    }

    /// <summary>A row of the leader's list says what the original's line says, where the rank stands behind the job, and not the rank again.</summary>
    [Test, GameData]
    public void ARankIsNamedOnceInARow()
    {
        var p = new Page(GuildWindowTests.Guild(true));
        p.Tab("Manager");
        var m = p.Guild.Managed[1];
        Assert.That(p.Part(p.W.List, "member 1").Texts.Select(t => t.Text), Is.EquivalentTo(new[] { m.Name, m.Info, m.Contribution.ToString() }));
    }

    /// <summary>The phone turned over or the text made larger: the tab, the chosen member and the letter go on in the new window.</summary>
    [Test, GameData]
    public void AnotherScreenGoesOnWhereTheLastOneWas()
    {
        var p = new Page(GuildWindowTests.Guild(true));
        p.Tab("Member");
        p.Guild.SetSort((int)GuildSort.Level);
        p.Row("Nb");
        p.Tap(p.W.Bar, "mail");
        p.Type(GuildField.MailTitle, "Hello"); p.Type(GuildField.MailBody, "to all");
        var was = p.W;
        var (w, host) = p.Lay(1.5);
        w.TakeOver(was, true);
        Assert.That((w.Guild.Page, w.Guild.Sort, w.Picked, w.PopupName), Is.EqualTo((GuildPage.Member, (int)GuildSort.Level, "Nb", "guild Mail")));
        Assert.That((w.Guild.Mail, host.Fields.Of(GuildField.MailBody).text), Is.EqualTo((("Hello", "to all"), "to all")));
        Assert.That(p.Sent, Is.Empty.Or.All.TypeOf<GuildSearchRequest>());
    }

    /// <summary>The page has no place to keep, but its tab and order are; the place of the desktop's window stays in the file.</summary>
    [Test, GameData]
    public void TheTabAndTheOrderAreKeptBesideTheDesktopsPlace()
    {
        const string file = "GuildDialog.xml";
        var folder = new Folder();
        var p = new Page(GuildWindowTests.Guild(true), folder: folder);
        p.Tab("Member");
        p.C.SaveTransform();
        Assert.That(folder.Files, Is.Empty, "without a desktop's place there is nothing to write beside");
        var s = new DialogSettings("GuildDialog");
        s.Set("transform", "x", 321);
        folder.Files[file] = s.ToString();
        p = new Page(GuildWindowTests.Guild(true), folder: folder);
        p.Tab("Member");
        p.Guild.SetSort((int)GuildSort.Level);
        p.C.SaveTransform();
        Assert.That(folder.Files[file], Does.Contain("321"));
        p = new Page(GuildWindowTests.Guild(true), folder: folder);
        Assert.That(p.Guild.Page, Is.EqualTo(GuildPage.Member));
    }

    /// <summary>Four long labels stand in two rows, each of them whole.</summary>
    [TestCase(1.0), TestCase(1.5), GameData]
    public void TheButtonsUnderTheNoticeAreWhole(double text)
    {
        var p = new Page(GuildWindowTests.Guild(true), text, OldGuilds, screen: new PhoneScreen(1280, 720, 267, Left: 60));
        // the longest words of the languages
        var words = new Dictionary<string, string>
        {
            ["$s_guild_info_button_change_master"] = "Gildennotiz", ["$s_guild_info_button_change_mark"] = "Gildenwappen", ["$s_guild_info_button_change_propensity"] = "Gildenfokus",
            ["$s_guild_info_button_extend_capacity"] = "Max. Anzahl der Mitglieder erweitern",
        };
        p.Guild.Translate = key => words.GetValueOrDefault(key, "");
        p.W.Start(null);
        var parts = new[] { "notice", "mark", "focus", "capacity" }.Select(n => p.Part(p.W.List, n)).ToArray();
        foreach (var b in parts)
        {
            Assert.That(b, Is.Not.Null);
            Assert.That(string.Concat(b.Texts.Select(t => t.Text)), Does.Not.Contain("\u2026").And.Not.Contain("..."), b.Name);
            Assert.That(b.Box.Y, Is.GreaterThanOrEqualTo(p.W.List.List.View.Bottom), b.Name + " is under the notice");
        }
        for (int i = 0; i < parts.Length; i++)
            for (int j = 0; j < i; j++) Assert.That(parts[i].Box.X >= parts[j].Box.Right || parts[j].Box.X >= parts[i].Box.Right || parts[i].Box.Y >= parts[j].Box.Bottom || parts[j].Box.Y >= parts[i].Box.Bottom, Is.True);
    }

    [Test, GameData]
    public void NothingRunsWhileNothingChanges()
    {
        var p = new Page(GuildWindowTests.Guild(true));
        foreach (string tab in new[] { "Info", "Member", "Skill", "Event", "House", "Storage", "Raid", "AcceptMember", "Manager" })
        {
            if (p.Guild.Tabs[p.Guild.Category].Name != tab) p.Tab(tab);
            p.W.Settle();
            for (int i = 0; i < 200; i++) { p.Now += 0.05; p.Host.Advance(0.05); p.W.Settle(); }
            Assert.That(Alloc.Least(() => { for (int i = 0; i < 100; i++) p.W.Settle(); }), Is.Zero, tab);
        }
    }

    /// <summary>Two battles against the same guild on the same day read alike in the list; each still opens its own rounds, also after the words of
    /// the times have moved on.</summary>
    [Test, GameData]
    public void EachOfTwoBattlesWithTheSameGuildOpensItsOwnRounds()
    {
        static GuildPvpHistory Battle(long time, string who) => new()
        {
            FirstGuildId = 7, SecondGuildId = 9, FirstGuildName = "Gd", SecondGuildName = "Ot", Time = time, RoundResults = "WWWWW"u8.ToArray(),
            FirstMembers = new[] { "12," + who, "", "", "", "" }, SecondMembers = new[] { "40,Foe", "", "", "", "" },
        };
        long now = 1_700_000_000;
        var p = new Page(GuildWindowTests.Guild(true), features: OldGuilds);
        p.Book.ServerTime = p.C.ServerTime = () => now;
        p.C.GuildChampionshipOpen = p.Book.GuildChampionshipOpen = static () => true;
        p.Tab("ChampionShipHistroy");
        p.Book.Apply(new GuildMessage(0x4a) { PvpHistory = new[] { Battle(now - 90_000, "Early"), Battle(now - 88_000, "Late") } });
        Assert.That(p.Guild.Matches.Select(static m => m.Time).Distinct().Count(), Is.EqualTo(1));
        bool Shows(string who) { p.W.Settle(); return p.W.Detail.Parts.Concat(p.W.Detail.List?.Parts ?? new()).Any(d => d.Texts.Any(l => l.Text.Contains(who))); }
        p.Tap(p.W.List, "match 1");
        Assert.That((Shows("Early"), Shows("Late")), Is.EqualTo((true, false)));
        now += 86_400;
        p.Book.Apply(new GuildMessage(0x4a) { PvpHistory = Array.Empty<GuildPvpHistory>() });
        Assert.That((Shows("Early"), Shows("Late")), Is.EqualTo((true, false)));
    }

    /// <summary>Every set of rights a rank can have, given while the window is open, frees and stops the same buttons as in the desktop's window.</summary>
    [Test, GameData]
    public void TheButtonsFollowTheRightsWhileTheWindowIsOpen()
    {
        var p = new Page(GuildWindowTests.Guild(false), features: OldGuilds);
        foreach (int rights in GuildWindowTests.RightSets())
        {
            p.Book.Apply(new GuildMessage(0x1d) { Grade = 1, GradeEntry = new GuildGrade(1, "G1", rights) });
            foreach (var (right, area, name) in new[] { (GuildWindowState.InviteRight, p.W.Bar, "invite"), (GuildWindowState.MailRight, p.W.Bar, "mail"), (GuildWindowState.NoticeRight, p.W.List, "notice"), (GuildWindowState.MarkRight, p.W.List, "mark") })
                Assert.That(p.Can(area, name), Is.EqualTo((rights & right) != 0), $"{rights:x}: {name}");
            Assert.That(p.Can(p.W.List, "capacity"), Is.False);
            Assert.That(p.Part(p.W.Tabs, "tab AcceptMember") != null, Is.EqualTo((rights & GuildWindowState.InviteRight) != 0), $"{rights:x}");
            Assert.That(p.Part(p.W.Tabs, "tab Manager"), Is.Null);
        }
    }

    /// <summary>The pages use none of our own words that a language of the client has no text for: such a word would be shown in English.</summary>
    [Test, GameData]
    public void OurOwnWordsAreThereInEveryLanguage([Values] bool member)
    {
        var p = new Page(member ? GuildWindowTests.RichGuild() : GuildWindowTests.Seeking());
        var own = new HashSet<string>();
        p.Guild.Translate = key => { if (key.StartsWith("$s_ms2godot_", StringComparison.Ordinal)) own.Add(key); return key; };
        if (!member) p.Book.Apply(new GuildMessage(0x57) { SearchCount = 1, Results = [new GuildSearchEntry { GuildId = 50, Name = "Guild", MemberCount = 5, Capacity = 60, MasterId = 70, MasterName = "Master" }] });
        foreach (string tab in p.Guild.Tabs.Select(t => t.Name).Reverse().ToArray())
        {
            p.Tab(tab);
            p.W.Settle();
            if (p.W.List.List?.Parts.FirstOrDefault(r => r.Tap != null)?.Name is { } row) p.Tap(p.W.List, row);
            p.W.Settle();
        }
        Assert.That(own, Does.Contain("$s_ms2godot_bag_more"));
        foreach (string key in own)
        {
            Assert.That(OwnKoreanText.Rows.ContainsKey(key), key);
            foreach (var (folder, rows) in OwnPhoneText.Languages) Assert.That(rows.ContainsKey(key), $"{folder}: {key}");
        }
    }

    /// <summary>The list of a large guild stays where the finger left it, and the chosen member chosen, when others come and go.</summary>
    [Test, GameData]
    public void AListKeepsItsPlaceWhenMembersComeAndGo([Values("Member", "Manager")] string tab)
    {
        var p = new Page(GuildWindowTests.Guild(true, 0, 60));
        p.Tab(tab);
        var rows = p.Guild.Page == GuildPage.Manage ? p.Guild.Managed : p.Guild.Members;
        string chosen = rows[30].Name;
        p.Row(chosen);
        double at = p.W.List.List.Scroll.Offset;
        Assert.That(at, Is.GreaterThan(0));
        string other = p.Book.Info.Members.Last(m => m.Name != chosen).Name;
        p.Book.Apply(new GuildMessage(0x18) { Name = other, Time = 1_700_000_000 });
        p.Book.Apply(new GuildMessage(0x17) { Name = other });
        p.Book.Apply(new GuildMessage(0x13) { Name = other });
        p.W.Settle();
        Assert.That(p.W.List.List.Scroll.Offset, Is.EqualTo(at).Within(1));
        Assert.That(p.W.Detail.Parts.Any(d => d.Texts.Any(t => t.Text == chosen)), "the chosen member is still the one shown");
        // the chosen one leaves: the next buttons are not another member's without a choice
        p.Book.Apply(new GuildMessage(0x13) { Name = chosen });
        p.W.Settle();
        Assert.That(p.W.Detail.Hidden || !p.W.Detail.Parts.Any(d => d.Texts.Any(t => t.Text == chosen)));
        Assert.That((p.Sent.Count, p.Boxes.Count), Is.EqualTo((0, 0)));
    }
}
