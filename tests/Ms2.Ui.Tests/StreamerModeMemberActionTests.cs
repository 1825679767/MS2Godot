using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Streamer mode hides names on the screen only: the movies send a row's drawn name back as its key, so every member action,
/// fed with the name its row draws, sends the same bytes with the mode on as with it off, and no window draws a real name.</summary>
[DataFixture]
[NonParallelizable]
public class StreamerModeMemberActionTests
{
    const string Own = "Ownelda", First = "Zephyrine", Second = "Quillonde", Secret = "Hushword", GuildSecret = "Wyrmhold", Applicant = "Applicanda";
    static readonly string[] Hidden = { Own, First, Second, Secret, GuildSecret, Applicant };

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static UiHost Load(UiController c, UiModel m)
    {
        packs ??= TestData.Packs(DataSets.Dir());
        src ??= TestData.Movies(packs);
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, m);
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        Tick(h);
        return h;
    }

    static void Tick(UiHost h, int n = 10) { for (int i = 0; i < n; i++) h.Player.Tick(); }

    static UiModel Model(Func<bool> streamer)
    {
        var m = HudTests.Model();
        m.HasLocalPlayer = true;
        m.Player.Name = Own;
        m.StreamerMode = streamer;
        return m;
    }

    static string Hex(IOutPacket p)
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        p.Write(w);
        return $"{p.Op} {Convert.ToHexString(w.Buffer.AsSpan(0, w.Length).ToArray())}";
    }

    static IEnumerable<string> Texts(object o)
    {
        if (o is AsTextField tf && !string.IsNullOrEmpty(tf.Text)) yield return tf.Text;
        if (o is AsContainer c)
            foreach (var child in c.Children.ToList())
                foreach (string t in Texts(child)) yield return t;
    }

    static void NothingRealDrawn(UiHost h, string where) =>
        Assert.That(Texts(h.Entity).Where(t => Hidden.Any(t.Contains)), Is.Empty, where + " draws a real name");

    static void NothingRealIn(IEnumerable<string> texts, string where) =>
        Assert.That(texts.Where(t => t != null && Hidden.Any(t.Contains)), Is.Empty, where);

    static List<string> Rows(UiHost h, object list, string field)
    {
        var dp = h.Get(list, "dataProvider");
        int n = Rt.ToInt32(h.Get(dp, "length"));
        return Enumerable.Range(0, n).Select(i => Rt.ToString(h.Get(h.Invoke(dp, "requestItemAt", i), field))).ToList();
    }

    // ---- guild

    static GuildMember Member(string name, long id, byte grade) =>
        new() { Mode = 3, Grade = grade, Name = name, CharId = id, Level = 20, Triple = (0, 0, 0), Memo = Secret };

    sealed class GuildRig
    {
        public bool On;
        public readonly List<string> Log = new();
        public readonly List<MessageBoxData> Boxes = new();
        public GuildBook Book;
        public GuildDialogController C;
        public UiHost H;

        public GuildRig(bool on, bool member = true)
        {
            On = on;
            var model = Model(() => On);
            var t = model.Tables;
            Book = new GuildBook { Common = id => $"c{id:x}", CommonByKey = k => k, PlayerName = () => Own };
            if (member)
            {
                var info = new GuildInfo { Id = 7, Name = GuildSecret, MaxMembers = 50, MasterCharId = 12 };
                info.Members.Add(Member(Own, 12, 0));
                info.Members.Add(Member(First, 13, 1));
                info.Members.Add(Member(Second, 14, 1));
                info.Grades.Add(new GuildGrade(0, "Top", 4095));
                info.Grades.Add(new GuildGrade(1, "Low", 8));
                Book.Apply(new GuildMessage((byte)0) { GuildId = 7, Info = info });
                Book.Apply(new GuildMessage((byte)0x6e) { StorageItem = new GuildStorageItem(9, 1, 5, false, false, false, false) });
                Book.Apply(new GuildMessage((byte)0x55)
                {
                    GuildRequests = new[] { new GuildJoinRequestForGuild { Id = 77, GuildId = 7, AccountId = 1021, CharId = 21, Name = Applicant, Level = 30 } }.ToList(),
                });
            }
            else
                Book.Apply(new GuildMessage((byte)0x57)
                {
                    SearchCount = 2,
                    Results = new[]
                    {
                        new GuildSearchEntry { GuildId = 8, Name = GuildSecret, MasterId = 31, MasterName = First },
                        new GuildSearchEntry { GuildId = 9, Name = "Other", MasterId = 32, MasterName = Second },
                    }.ToList(),
                });
            Book.ItemSlotMax = _ => 99;
            Book.ItemHasStringTag0xd7 = _ => false;
            Book.Send = p => Log.Add(Hex(p));
            C = new GuildDialogController(Book)
            {
                Common = id => $"c{id:x} {{0}} {{1}}", CommonByKey = key => key, LevelByExp = t.GuildLevelByExp,
                PlayerName = () => Own, PlayerCharId = () => 12, FeatureEnabled = _ => false, JobName = t.JobName,
                MapName = id => id.ToString(), ImagePath = (_, _) => "x.png", ProfileImagePath = (_, _) => "x.png",
                AccumExp = level => t.GuildAccumExp.TryGetValue(level, out var v) ? v : 0,
                MaxLevel = () => t.GuildAccumExp.Count == 0 ? 0 : t.GuildAccumExp.Keys.Last(),
                ShowBox = Boxes.Add,
            };
            C.MemberPopupRequested += (_, _, m) => Log.Add($"member menu {m.CharId} {m.Name}");
            C.RequestPopupRequested += (_, _, id, name) => Log.Add($"applicant menu {id} {name}");
            C.PopupRequested += (_, _, id, name) => Log.Add($"master menu {id} {name}");
            H = Load(C, model);
        }

        public List<string> Names(object page) => Rows(H, H.Child("m_list", page), "charname");
        public void Open(string category) { C.OpenCategoryPage(category); Tick(H); }
        public void Yes(string tag) { Assert.That(Boxes, Is.Not.Empty, tag); C.OnMessageBox(null, 0, tag); }
    }

    /// <summary>uiguilddialog.cpp:811-910, 1210: the member menu, memo, grade, master change, expel and storage gift of each member
    /// row, and the applicant menu (:1379), fed with the name the row draws.</summary>
    static GuildRig GuildActions(bool on)
    {
        var g = new GuildRig(on);
        g.Open("Member");
        var names = g.Names(g.C.MemberPage);
        Assert.That(names, Has.Count.EqualTo(3).And.Unique, "a row for each member");
        if (on) NothingRealDrawn(g.H, "the member page");
        foreach (string name in names) g.C.OnCallback("OnGuildMemberPopupMenu", new object[] { 1.0, 2.0, name });
        foreach (string name in names) { g.Boxes.Clear(); g.C.OnCallback("onClickMemoButton", new object[] { name }); g.Log.Add($"memo boxes {g.Boxes.Count}"); }
        g.Open("Manager");
        names = g.Names(g.C.ManagePage);
        Assert.That(names, Has.Count.EqualTo(3).And.Unique, "a row for each member on the manage page");
        if (on) NothingRealDrawn(g.H, "the manage page");
        foreach (string name in names)
        {
            g.C.OnCallback("onChangeMemberGrade", new object[] { name, 1 });
            foreach (var (callback, tag) in new[] { ("onChangeMaster", "changeMaster"), ("onExpelMember", "expelMember") })
            {
                g.Boxes.Clear();
                g.C.OnCallback(callback, new object[] { name });
                if (on) NothingRealIn(g.Boxes.Select(b => b.Msg), callback + " box");
                if (g.Boxes.Any(b => b.Extra == tag)) g.Yes(tag);
            }
        }
        foreach (string name in names) g.C.OnCallback("onGiftGuildItem", new object[] { name, 9.0, 1.0, 2.0 });
        g.Open("AcceptMember");
        var applicants = g.Names(g.C.AcceptRequestPage);
        Assert.That(applicants, Has.Count.EqualTo(1), "the applicant's row");
        if (on) NothingRealDrawn(g.H, "the applicants page");
        g.Log.Add("applicants " + applicants.Count);
        return g;
    }

    [Test, GameData]
    public void GuildMemberActionsSendTheSameBytes()
    {
        var off = GuildActions(false).Log;
        Assert.That(off, Has.Some.EqualTo(Hex(new GuildExpelRequest(First))), "the actions reach the wire");
        Assert.That(off, Has.Some.EqualTo(Hex(new GuildChangeMasterRequest(Second))));
        Assert.That(off, Has.Some.EqualTo("member menu 14 " + Second));
        Assert.That(GuildActions(true).Log, Is.EqualTo(off));
    }

    /// <summary>haveAuth (uiguilddialog.as) reads the rights of the member row with setPlayer's name: the master's buttons stay on.</summary>
    [Test, GameData]
    public void TheGuildMastersRightsAreFoundUnderTheDrawnName()
    {
        List<bool> Rights(bool on)
        {
            var g = new GuildRig(on);
            g.Open("Member");
            return new[] { "m_inviteButton", "m_sendMailButton" }.Select(b => Rt.ToBoolean(g.H.Get(g.H.FindNamed(b), "enabled"))).ToList();
        }
        var off = Rights(false);
        Assert.That(off, Has.Some.True);
        Assert.That(Rights(true), Is.EqualTo(off));
    }

    /// <summary>A toggle with the window open draws every member once, and the rows still act on their member.</summary>
    [Test, GameData]
    public void AToggleRebuildsTheGuildRowsWithoutDoubles()
    {
        var g = new GuildRig(false);
        g.Open("Member");
        var before = g.Names(g.C.MemberPage);
        foreach (bool on in new[] { true, false, true })
        {
            g.On = on;
            g.C.OnStreamerModeChanged();
            Tick(g.H);
            var rows = g.Names(g.C.MemberPage);
            Assert.That(rows, Has.Count.EqualTo(3).And.Unique, $"mode {on}");
            if (on) NothingRealDrawn(g.H, "the member page after the toggle");
            else Assert.That(rows, Is.EquivalentTo(before));
            g.Log.Clear();
            foreach (string name in rows) g.C.OnCallback("OnGuildMemberPopupMenu", new object[] { 1.0, 2.0, name });
            Assert.That(g.Log, Is.EquivalentTo(new[] { $"member menu 12 {Own}", $"member menu 13 {First}", $"member menu 14 {Second}" }));
        }
        // a member who leaves goes from the drawn list too
        g.Book.Apply(new GuildMessage((byte)0x13) { Name = First });
        Tick(g.H);
        Assert.That(g.Names(g.C.MemberPage), Has.Count.EqualTo(2));
    }

    [Test, GameData]
    public void TheMasterOfAFoundGuildGetsTheMenu()
    {
        List<string> Menus(bool on)
        {
            var g = new GuildRig(on, member: false);
            g.Open("Join");
            g.C.BuildSearchGuild(0);
            Tick(g.H);
            var names = Rows(g.H, g.H.Child("m_list", g.H.Child("m_searchGuild", g.C.JoinPage)), "masterName");
            Assert.That(names, Has.Count.EqualTo(2));
            if (on) NothingRealDrawn(g.H, "the guild search page");
            g.Log.Clear();
            foreach (string name in names) g.C.OnCallback("onSearchGuildMasterPopupMenu", new object[] { 1.0, 2.0, name });
            return g.Log;
        }
        Assert.That(Menus(false), Is.EqualTo(new[] { "master menu 31 " + First, "master menu 32 " + Second }));
        Assert.That(Menus(true), Is.EqualTo(Menus(false)));
    }

    // ---- club

    [Test, GameData]
    public void ClubMemberMenusOpenOnTheirMember()
    {
        List<string> Menus(bool on)
        {
            bool mode = on;
            var log = new List<string>();
            var book = new ClubBook { Common = id => $"#{id:x}", Send = p => log.Add(Hex(p)), LocalName = () => Own };
            var club = new ClubInfo { Id = 5, Name = GuildSecret, State = 2, LeaderCharacterId = 100, LeaderName = Own };
            foreach (var (id, name) in new[] { (100L, Own), (101L, First), (102L, Second) })
                club.AddMember(new ClubMember { Type = 2, LastOnlineTime = 1, Info = new ClubMemberProxy { AccountId = id + 1000, CharacterId = id, Name = name, Level = 50 } });
            club.Leader = club.FindMember(Own);
            book.AddClub(club);
            var c = new ClubDialogController
            {
                Book = book, Common = id => "t" + id, CommonKey = k => "k:" + k, ShowBox = _ => { }, MyName = () => Own, InputText = _ => "",
                BuffTable = ClubBuffTable.Parse(System.Xml.Linq.XDocument.Parse("<ms2><clubBuff id=\"2\" additionalEffectId=\"9\" additionalEffectLevel=\"3\"/></ms2>")),
            };
            c.MemberPopupRequested += (_, _, m) => log.Add($"menu {m.Info.CharacterId} {m.Info.Name}");
            var h = Load(c, Model(() => mode));
            c.OnCallback("onSelectCategory", new object[] { 0, "5" });
            Tick(h);
            void Click()
            {
                var names = Rows(h, h.Child("m_items", h.Child("m_clubData")), "name");
                Assert.That(names, Has.Count.EqualTo(3).And.Unique);
                if (mode) NothingRealDrawn(h, "the club window");
                foreach (string name in names) c.OnCallback("OnClubMemberPopupMenu", new object[] { 1.0, 2.0, name });
            }
            Click();
            mode = !mode; c.OnStreamerModeChanged(); Tick(h);
            Click();
            return log;
        }
        var off = Menus(false);
        Assert.That(off, Has.Count.EqualTo(6).And.Some.EqualTo("menu 102 " + Second));
        Assert.That(Menus(true), Is.EqualTo(off));
    }

    // ---- group chat

    static GroupMessengerBrowserController GroupBrowser(UiModel m, List<string> log)
    {
        var b = new GroupMessengerBrowserController { Common = id => $"c{id:x} {{0}}", LocalName = () => Own, LocalCharacterId = () => PartyFixture.SelfCharacterId };
        b.Names.Model = m;
        b.Names.ServerTime = () => 0;
        b.Book.Common = b.Common;
        b.Book.Send = p => log.Add(Hex(p));
        b.Book.LocalName = b.LocalName;
        b.Book.Messenger = () => b;
        b.Book.ShownBox = () => null;
        b.Book.ShowBox = _ => { };
        b.OpenWindow = _ => true;
        b.Book.AddChat(new GroupChat { Oid = 1 }.With(PartyFixture.SelfCharacterId, Own).With(100, First).With(101, Second));
        return b;
    }

    [Test, GameData]
    public void GroupChatMembersAreFoundBehindTheirLabel()
    {
        List<string> Menus(bool on)
        {
            bool mode = on;
            var log = new List<string>();
            var m = Model(() => mode);
            var b = GroupBrowser(m, log);
            b.OpenMemberPopup = (_, _, account, character, name, _) => log.Add($"menu {character} {name}");
            b.OpenJoinedChatWindows();
            var w = b.FindWindowByGroupId(1);
            var h = Load(w, m);
            void Click()
            {
                if (mode) NothingRealDrawn(h, "the group chat window");
                var names = Rows(h, h.Child("m_userList"), "characterName");
                Assert.That(names, Has.Count.EqualTo(3).And.Unique);
                foreach (string name in names) w.OnCallback("OnPopupMenu", new object[] { name, 1.0, 2.0 });
            }
            w.OnCallback("OnShowUserList", Array.Empty<object>());
            Tick(h);
            Click();
            mode = !mode; w.OnStreamerModeChanged(); Tick(h);
            Click();
            return log;
        }
        var off = Menus(false);
        // the own row opens no menu
        Assert.That(off, Is.EquivalentTo(new[] { "menu 100 " + First, "menu 101 " + Second, "menu 100 " + First, "menu 101 " + Second }));
        Assert.That(Menus(true), Is.EqualTo(off));
    }

    [Test, GameData]
    public void GroupChatInvitesGoToTheChosenPlayer()
    {
        List<string> Invites(bool on)
        {
            bool mode = on;
            var log = new List<string>();
            var m = Model(() => mode);
            var b = GroupBrowser(m, log);
            b.Book.AddChat(new GroupChat { Oid = 2 }.With(PartyFixture.SelfCharacterId));
            var d = new InviteGroupDialogController(b)
            {
                PartyMembers = () => new List<PartyMember>
                {
                    new() { User = new PartyUser { CharacterId = PartyFixture.SelfCharacterId, Name = Own, Level = 10 } },
                    new() { User = new PartyUser { CharacterId = 100, Name = First, Level = 10 } },
                },
                Buddies = () => new List<BuddyInfo> { new() { CharacterId = 101, Name = Second, Online = true, Level = 20 } },
                BoxShown = () => false,
            };
            UiHost h = null;
            b.FindInviteDialog = () => d;
            b.OpenDialog = _ => h = Load(d, m);
            b.OpenJoinedChatWindows();
            b.FindWindowByGroupId(2).OnCallback("OnShowInviteDialog", Array.Empty<object>());
            Assert.That(h, Is.Not.Null);
            void Click()
            {
                var names = Rows(h, h.Child("m_userList"), "characterName");
                Assert.That(names, Has.Count.EqualTo(2).And.Unique);
                if (mode) NothingRealDrawn(h, "the invite list");
                foreach (string name in names) d.OnCallback("OnInvite", new object[] { name });
            }
            Click();
            mode = !mode; d.OnStreamerModeChanged(); Tick(h);
            Click();
            return log;
        }
        var off = Invites(false);
        Assert.That(off.Take(2), Is.EquivalentTo(new[] { Hex(new GroupChatInviteRequest(First, 2)), Hex(new GroupChatInviteRequest(Second, 2)) }));
        Assert.That(Invites(true), Is.EqualTo(off));
    }

    // ---- community

    static BuddyInfo Buddy(long id, string name, bool blocked = false) =>
        new() { Id = id, CharacterId = id + 100, Name = name, Online = true, Level = 20, Blocked = blocked, Memo = blocked ? Secret : "" };

    static BuddyBook Buddies()
    {
        var b = new BuddyBook { Common = id => $"#{id:x} {{0}}" };
        b.Apply(new BuddyMessage(1) { Entries = new[] { Buddy(1, First), Buddy(2, Second, true), Buddy(3, "Blockhilda", true) } });
        return b;
    }

    [Test, GameData]
    public void TheBlockMemoEditGoesToTheRowsPlayer()
    {
        List<string> Edits(bool on, string memo)
        {
            bool mode = on;
            var log = new List<string>();
            var book = Buddies();
            var c = new CommunityController(book) { Common = id => $"c{id:x}", ShowBox = _ => { }, Send = p => log.Add(Hex(p)) };
            c.SetTab(3);
            var h = Load(c, Model(() => mode));
            void Edit()
            {
                if (mode) NothingRealDrawn(h, "the block list");
                foreach (var b in book.Buddies.Where(b => b.Blocked).ToList())
                {
                    string shown = Rt.ToString(c.BuddyRow(b, 3)["charname"]);
                    // untouched: what the row's memo field shows
                    string typed = memo ?? (mode ? "" : b.Memo);
                    c.OnCallback("OnEditBanMemo", new object[] { shown, typed, b.Id.ToString() });
                }
            }
            Edit();
            mode = !mode; c.OnStreamerModeChanged(); Tick(h);
            Edit();
            return log;
        }
        var off = Edits(false, "note");
        Assert.That(off, Does.Contain(Hex(BuddyRequest.EditMemo(2, Second, "note"))));
        Assert.That(Edits(true, "note"), Is.EqualTo(off));
        Assert.That(Edits(true, null), Is.EqualTo(Edits(false, null)), "a memo left alone stays");
    }

    /// <summary>The query dialog gives the name in its field back (OnOk): add, block and memo.</summary>
    [Test, GameData]
    public void TheCommunityQueriesNameThePlayer()
    {
        List<string> Queries(bool on)
        {
            var log = new List<string>();
            foreach (var (mode, id, name) in new[] { (1, 0L, Applicant), (2, 0L, Applicant), (4, 2L, Second) })
            {
                var boxes = new List<MessageBoxData>();
                var q = new CommunityQueryController(Buddies())
                {
                    Common = id => $"c{id:x} {{0}}", Checker = new Ms2.Formats.Text.BanTextChecker(_ => null), SelfName = () => Own,
                    Send = p => log.Add(Hex(p)), ShowBox = boxes.Add, NextBox = () => { },
                };
                q.OnQuery(0, mode, name, id.ToString());
                var h = Load(q, Model(() => on));
                if (!Rt.ToBoolean(h.Get(h.Entity, "visible"))) { Assert.That(mode, Is.EqualTo(4)); continue; }      // one client's movie has no memo page
                if (on) NothingRealDrawn(h, "the query dialog " + mode);
                string shown = Rt.ToString(h.Get(h.Child("m_inputID"), "text")), memo = Rt.ToString(h.Get(h.Child("m_inputMemo"), "text"));
                q.OnCallback("OnOk", new object[] { mode, shown, memo });
                if (on) NothingRealIn(boxes.Select(b => b.Msg), "the box of query " + mode);
                foreach (var b in boxes.ToList()) if (!string.IsNullOrEmpty(b.Extra)) q.OnMessageBox(null, 0, b.Extra);
            }
            return log;
        }
        var off = Queries(false);
        Assert.That(off, Has.Count.GreaterThanOrEqualTo(2));
        Assert.That(Queries(true), Is.EqualTo(off));
    }

    // ---- whisper

    static MessengerController Chat(Func<bool> streamer, out UiHost h, out List<UserChatRequest> sent)
    {
        var (c, host, m, list, _) = HudTests.ChatWindow();
        m.StreamerMode = streamer;
        m.Player.Name = Own;
        h = host; sent = list;
        return c;
    }

    static string Typed(UiHost h) => Rt.ToString(h.Get(h.Child("m_textInput"), "text"));

    static void Say(MessengerController c, UiHost h, string text)
    {
        h.Set(h.Get(h.Child("m_textInput"), "textField"), "text", Typed(h) + text);
        c.OnKey(MessengerController.DikReturn, false);
    }

    /// <summary>BeginWhisper (uimessenger.cpp:2482): the menu's, a chat name's and the mentoring's whisper put the target in the line.</summary>
    [Test, GameData]
    public void AWhisperToAChosenPlayerReachesThem()
    {
        foreach (bool on in new[] { false, true })
        {
            var c = Chat(() => on, out var h, out var sent);
            c.WhisperTo(First);
            Tick(h);
            Assert.That(Typed(h), on ? Does.Not.Contain(First) : Does.Contain(First));
            Say(c, h, "hi there");
            Assert.That(sent, Is.EqualTo(new[] { new UserChatRequest(4, "hi there", First, 0) }), $"mode {on}");
            Assert.That(c.Browser.WhisperTarget, Is.EqualTo(First));
        }
    }

    [Test, GameData]
    public void AToggleWhileAWhisperIsTypedKeepsItsTarget()
    {
        foreach (bool start in new[] { false, true })
        {
            bool on = start;
            var c = Chat(() => on, out var h, out var sent);
            c.WhisperTo(First);
            Tick(h);
            on = !on;
            c.OnStreamerModeChanged();
            Tick(h);
            Assert.That(Typed(h), on ? Does.Not.Contain(First) : Does.Contain(First));
            Say(c, h, "hi there");
            Assert.That(sent, Is.EqualTo(new[] { new UserChatRequest(4, "hi there", First, 0) }), $"from {start}");
        }
    }

    [Test, GameData]
    public void ATypedNameIsNeverTakenForALabel()
    {
        bool on = true;
        var c = Chat(() => on, out _, out var sent);
        c.SubmitLine("/whisper Player hi", "");   // "/w" is the world chat in the Chinese files
        on = false;
        c.SubmitLine("/whisper Player 1 hi", "");
        Assert.That(sent, Is.EqualTo(new[] { new UserChatRequest(4, "hi", "Player", 0), new UserChatRequest(4, "1 hi", "Player", 0) }));
    }

    /// <summary>A label the window put in the line counts only until the mode is turned off; a target that reads like somebody's label
    /// is that text with the mode off.</summary>
    [Test, GameData]
    public void WithTheModeOffATargetThatReadsLikeALabelIsThatText()
    {
        bool on = true;
        var c = Chat(() => on, out var h, out var sent);
        c.WhisperTo(First);
        Tick(h);
        string label = c.Host.Model.StreamerNames.Label(First, false, true);
        Assert.That(Typed(h), Does.Contain(label));
        var asTyped = new UserChatRequest(4, label.Split(' ')[1] + " hi", label.Split(' ')[0], 0);
        on = false;
        c.OnStreamerModeChanged();
        Tick(h);
        c.SubmitLine("/whisper " + label + " hi", "");
        Assert.That(sent, Is.EqualTo(new[] { asTyped }), "typed after the toggle");
        sent.Clear();
        c.WhisperTo(label);
        Tick(h);
        Say(c, h, "hi");
        Assert.That(sent, Is.EqualTo(new[] { asTyped }), "put in the line with the mode off");
    }

    // ---- chat report, motto, report window

    /// <summary>The report's chat history (uipopupmenu's report of a chat name) carries the line as it was said.</summary>
    [Test, GameData]
    public void AChatReportCarriesTheRealLine()
    {
        string Extra(bool on, int type)
        {
            var model = Model(() => on);
            var popup = new PopupMenuController { SelfCharacterId = 1, WorldToMovie = _ => (10f, 20f) };
            var ph = Load(popup, model);
            var browser = new MessengerBrowser { Model = model, ServerTime = () => 200 };
            browser.OnUserChat(new ChatMessage(11, 10, First, false, 0, "hi " + Secret, type, false, 0, "", 0, 0, 0));
            if (on) Assert.That(browser.Logs.Last().Msg, Does.Not.Contain(">" + First + "<"));
            browser.ServerTime = () => 300;
            browser.OpenUserMenu = (x, y, acc, cid, name, hist) => popup.OpenForChatUser(x, y, acc, cid, name, hist, model.Player);
            var win = new MessengerController(null, "w", true, browser);
            _ = new UiHost(new Player(new Runtime(), new JsonObject { ["movie"] = "test" }), win, model);
            win.GetUserData("menu", new object[] { First, "9", "10", 5.0, 6.0 });
            Tick(ph);
            if (on) NothingRealDrawn(ph, "the chat name menu");
            var report = popup.BuildReport();
            Assert.That(report.Target, Is.EqualTo(First));
            return report.Extra;
        }
        Assert.That(Extra(false, 0), Does.Contain(First).And.Contain(Secret));
        foreach (int type in new[] { 0, 3, 8 }) Assert.That(Extra(true, type), Is.EqualTo(Extra(false, type)), "chat type " + type);
    }

    [Test, GameData]
    public void TheReportWindowDrawsTheLabelAndReportsThePlayer()
    {
        List<string> Report(bool on)
        {
            bool mode = on;
            var log = new List<string>();
            var c = new ReportDialogController { Common = id => "t" + id, Send = p => log.Add(Hex(p)), NextBox = () => { } };
            var boxes = new List<MessageBoxData>();
            c.ShowBox = boxes.Add;
            c.SetCharacterTarget(42, First);
            var h = Load(c, Model(() => mode));
            Assert.That(Texts(h.Entity).Any(t => t.Contains(First)), Is.EqualTo(!mode));
            mode = !mode; c.OnStreamerModeChanged(); Tick(h);
            Assert.That(Texts(h.Entity).Any(t => t.Contains(First)), Is.EqualTo(!mode), "after the toggle");
            c.OnCallback("onReport", new object[] { "OnSelectCharacter", 1, "spam", true, true, false, false, false });
            c.OnMessageBox(null, 0, boxes.Single().Extra);
            return log;
        }
        var off = Report(false);
        Assert.That(off, Is.Not.Empty);
        Assert.That(Report(true), Is.EqualTo(off));
    }

    /// <summary>setTodayMemo (uimyinfodialog.cpp): the status message is hidden as on the minimap, and an untouched box keeps it.</summary>
    [Test, GameData]
    public void TheStatusMessageIsNotDrawnAndAnUntouchedBoxKeepsIt()
    {
        bool on = true;
        var model = Model(() => on);
        var me = UiFixture.Character();
        me.SetMotto(Secret);
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        var c = new MyInfoController { Record = () => me.ToPcInfo(0), StatPoints = me.StatPoints, Send = p => { sent.Add(p); return true; }, ShowBox = boxes.Add };
        c.OwnMotto = () => Secret;
        c.CheckMotto = _ => null;
        var h = Load(c, model);
        string Tooltip() => Rt.ToString(h.Get(h.Get(h.Child("m_todayMemoBtn"), "_tooltipData"), "text"));
        Assert.That(Tooltip(), Does.Not.Contain(Secret));
        NothingRealDrawn(h, "the character window");
        c.OnCallback("onChangeTodayMemo", Array.Empty<object>());
        Assert.That(boxes.Single().InputDefault, Is.Empty);
        c.OnMessageBox(null, 0, "changeTodayMemo,");
        c.OnMessageBox(null, 0, "changeTodayMemo,hello");
        Assert.That(sent, Is.EqualTo(new[] { new MyInfoMottoRequest(Secret), new MyInfoMottoRequest("hello") }));
        on = false; c.OnStreamerModeChanged(); Tick(h);
        Assert.That(Tooltip(), Does.Contain(Secret), "drawn again with the mode off");
        on = true; c.OnStreamerModeChanged(); Tick(h);
        Assert.That(Tooltip(), Does.Not.Contain(Secret), "hidden again");
    }

    /// <summary>A line drawn again by the toggle takes the font size of now.</summary>
    [Test, GameData]
    public void LinesDrawnAgainUseTheCurrentFontSize()
    {
        bool on = false;
        var browser = new MessengerBrowser { Model = Model(() => on), ServerTime = () => 200 };
        var again = new MessengerBrowser { Model = browser.Model, ServerTime = () => 200 };
        var line = new ChatMessage(11, 10, First, false, 0, "hi", 0, false, 0, "", 0, 0, 0);
        browser.OnUserChat(line);
        int size = browser.GlobalScreen.FontSize + 4;
        browser.GlobalScreen.FontSize = again.GlobalScreen.FontSize = size;
        browser.SetFontSize((uint)size);
        on = true;
        browser.RefreshStreamerMode();
        again.OnUserChat(line);
        Assert.That(browser.Logs.Last().Msg, Is.EqualTo(again.Logs.Last().Msg));
    }
}
