using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Streamer mode in the minimap, the party finder, the kick vote, the mentoring windows, the trade window and the party and
/// drop lines of the chat: nothing real is handed to the movie or the log while it is on, every action still uses the real name, and
/// a toggle with the window open draws the same rows again.</summary>
[DataFixture]
[NonParallelizable]
public class StreamerModeWindowNameTests
{
    const string Own = "Ownelda", First = "Zephyrine", Second = "Quillonde";
    static readonly string[] Hidden = { Own, First, Second };

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static UiHost Load(UiController c, UiModel m, Action<string, object[]> invoked = null)
    {
        packs ??= TestData.Packs(DataSets.Dir());
        src ??= TestData.Movies(packs);
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, m);
        if (invoked != null) h.Invoked += (_, method, args) => invoked(method, args);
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

    static bool Real(string text) => text != null && Hidden.Any(text.Contains);

    static void NothingRealDrawn(UiHost h, string where) =>
        Assert.That(Texts(h.Entity).Where(Real), Is.Empty, where + " draws a real name");

    static List<string> Fields(UiHost h, object rows, string field)
    {
        int n = Rt.ToInt32(h.Get(rows, "length"));
        return Enumerable.Range(0, n).Select(i => Rt.ToString(h.Get(h.Invoke(rows, "requestItemAt", i), field))).ToList();
    }

    // ---- minimap

    [Test]
    [GameData]
    public void TheMinimapHidesTheChannelFromItsFirstBuild()
    {
        bool on = true;
        var m = Model(() => on);
        m.Field.Name = "Field"; m.Field.MapId = 2000001; m.Field.Channel = 2; m.Field.Channels = new[] { 1, 2, 3 };
        string word = m.Tables.Common("s_word_ch") ?? "";
        Assert.That(word, Is.Not.Empty);
        var builds = new List<(List<string> Labels, string Prefix)>();
        UiHost h = null;
        MinimapController c = null;
        void Seen(string method, object[] args)
        {
            foreach (var a in args)
                if (a is AsObject o && h != null && h.Get(o, "channelprefix") is string prefix)
                    builds.Add((Labels(h.Get(o, "channel")), prefix));
            if (method == "buildChannelList") builds.Add((Labels(args[0]), Rt.ToString(args[2])));
        }
        List<string> Labels(object rows) => rows switch
        {
            IEnumerable<object> l => l.Select(Label).ToList(),
            AsArray a => Enumerable.Range(0, Rt.ToInt32(h.Get(a, "length"))).Select(i => Label(h.Get(a, i.ToString()))).ToList(),
            _ => new List<string>(),
        };
        string Label(object row) => row is IDictionary<string, object> d ? Rt.ToString(d["label"]) + Rt.ToString(d["labelDropdown"])
            : Rt.ToString(h.Get(row, "label")) + Rt.ToString(h.Get(row, "labelDropdown"));

        c = new MinimapController { ImageName = "map/minimap/02000001.dds", LocalPlayer = () => (default, 90f, false) };
        h = Load(c, m, Seen);
        c.OnCallback("onFieldLoadComplete", new object[] { c.FieldClip });
        builds.Clear();
        c.OnLoadComplete();
        Assert.That(builds, Is.Not.Empty, "a load builds the channel rows");
        Assert.That(builds.Select(b => b.Prefix), Is.All.Empty, "the word drawn before the channel");
        foreach (var (labels, _) in builds) Assert.That(labels, Has.Count.EqualTo(3).And.All.Contain(StreamerMode.HiddenChannelLabel));

        on = false;
        builds.Clear();
        c.OnStreamerModeChanged();
        Assert.That(builds, Is.Not.Empty);
        Assert.That(builds[^1].Prefix, Is.EqualTo(word));
        Assert.That(builds[^1].Labels.Select((l, i) => l.Contains($"{word} {i + 1}")), Is.All.True);
    }

    [Test]
    [GameData]
    public void AMinimapPingOfAnotherPlayerShowsTheirLabel()
    {
        bool on = true;
        var tips = new List<string>();
        AsObject ping = null;
        UiHost h = null;
        var c = new MinimapController
        {
            ImageName = "map/minimap/02000001.dds", LocalPlayer = () => (default, 90f, false), PingAllowed = true,
            CharacterName = _ => First,
        };
        var m = Model(() => on);
        m.Field.Name = "Field"; m.Field.MapId = 2000001;
        h = Load(c, m, (method, args) =>
        {
            if (method == "createEntity" && args[0] is AsObject o && h != null && h.Get(o, "userFunction") != null) ping = o;
        });
        c.OnCallback("onFieldLoadComplete", new object[] { c.FieldClip });
        ping = null;
        c.AddPing(7, 0, new Ms2.Formats.Model.Vec3(10, 20, 0));
        Assert.That(ping, Is.Not.Null, "the ping's icon");
        string Tip() => Rt.ToString(h.Get(h.Invoke(ping, "userFunction", "tooltip"), "text"));
        Assert.That(Tip(), Does.Contain(StreamerMode.NeutralPlayerLabel).And.Not.Contain(First));
        on = false;
        Assert.That(Tip(), Does.Contain(First));
    }

    // ---- party finder

    static PartyRecruit Recruit(long id, string leader, long leaderChar) => new()
    {
        Id = id, PartyId = (int)id + 8, Category = 3, Kind = 4, Title = "t" + id, AutoJoin = true, MemberCount = 2, MaxMembers = 4,
        LeaderAccountId = leaderChar + 100, LeaderCharacterId = leaderChar, LeaderName = leader, Created = 1,
    };

    [Test]
    [GameData]
    public void PartyFinderActionsUseTheLeadersRealName()
    {
        (List<string> Log, List<string> Drawn) Run(bool on)
        {
            var log = new List<string>();
            var book = new PartyBook { Send = p => log.Add(Hex(p)) };
            var c = new PartySearchDialogController(book)
            {
                Common = id => $"c{id:x}", TickMs = () => 10_000, PlayerCharId = () => 12, PlayerName = () => Own, Notice = i => log.Add("notice " + i),
                OpenRegister = () => { }, ShowBox = _ => { }, Whisper = n => log.Add("whisper " + n),
            };
            var h = Load(c, Model(() => on));
            book.Apply(new PartySearchResults(new[] { Recruit(1, First, 21), Recruit(2, Second, 22) }));
            Tick(h);
            object Rows() => h.Get(h.Child("m_itemList"), "dataProvider");
            var drawn = Fields(h, Rows(), "chiefName");
            log.Clear();
            foreach (string name in drawn)
            {
                c.OnCallback("onClickPartyInvite", new object[] { name });
                c.OnCallback("onClickWhisper", new object[] { name });
            }
            if (on) NothingRealDrawn(h, "the party finder");
            var sent = log.ToList();

            on = !on;
            c.OnStreamerModeChanged();
            Tick(h);
            Assert.That(Fields(h, Rows(), "sn"), Is.EqualTo(new[] { "1", "2" }), "the same rows after a toggle");
            Assert.That(Fields(h, Rows(), "chiefName").Any(Real), Is.EqualTo(!on));
            if (on) NothingRealDrawn(h, "the party finder after a toggle");
            Assert.That(h.RT.Errors, Is.Empty);
            return (sent, drawn);
        }
        var off = Run(false);
        var hidden = Run(true);
        Assert.That(off.Drawn, Is.EqualTo(new[] { First, Second }));
        Assert.That(hidden.Drawn.Any(Real), Is.False);
        Assert.That(hidden.Drawn, Is.Unique.And.Count.EqualTo(2));
        Assert.That(off.Log, Has.Some.EqualTo(Hex(new PartyInviteRequest(First))));
        Assert.That(hidden.Log, Is.EqualTo(off.Log));
    }

    // ---- kick vote

    [Test]
    [GameData]
    public void TheKickVoteNamesNobody()
    {
        var m = Model(() => true);
        var v = PartyVote.Create(PartyVote.KickUser);
        v.Name = First; v.Reason = 2; v.Expires = 1065; v.Owner = 3;
        string label = m.ShownName(First);
        Assert.That(Real(label), Is.False);
        Assert.That(PartyController.VoteTitle(m.Tables, v, 1000, label), Does.Contain(label).And.Not.Contain(First));

        var book = new PartyBook();
        book.Apply(new PartyInfo(false, 9, 3, new[]
        {
            new PartyInfoMember(false, new PartyUser { AccountId = 103, CharacterId = 3, Name = Second }),
            new PartyInfoMember(false, new PartyUser { AccountId = 101, CharacterId = 1, Name = Own }),
        }, false, 0), 1, false);
        var chat = new List<string>();
        var ui = new PartyVoteUi { Tables = m.Tables, ShownName = m.ShownName, ChatLine = (t, _) => chat.Add(t) };
        ui.OnStarted(book, v);
        Assert.That(chat, Has.Count.EqualTo(1));
        Assert.That(chat.Any(Real), Is.False);
    }

    // ---- mentoring

    static MentorEntry Mentor(long id, string name) => new(id, id + 100, id + 200, name, 60, "", 0, true, 50);

    [Test]
    [GameData]
    public void MentoringActionsUseTheRealName([Values(false, true)] bool mentors)
    {
        (List<string> Log, List<string> Drawn, bool SameAfterRefresh) Run(bool on)
        {
            var log = new List<string>();
            var rows = new List<(string Name, string Key, string Sn)>();
            var book = new MentoringBook { FindPlayer = id => id == 7, SelfObject = () => 7 };
            var w = new Maple2.PacketLib.Tools.ByteWriter();
            w.WriteByte(1); w.WriteByte((byte)(mentors ? 2 : 5)); w.WriteInt(7);      // the role of object 7
            book.OnPacket(MentoringPacket.Read(new Maple2.PacketLib.Tools.ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray())));
            book.OnPacket(new MentoringPacket(3) { Entries = new[] { Mentor(1, First), Mentor(2, Second) } });
            var c = new MentoringDialogController
            {
                Book = book, Event = new MentoringEventValue(), PartyInvite = n => log.Add("party " + n),
                PopupMenu = (_, _, n, sn) => log.Add($"menu {n} {sn}"),
            };
            var h = Load(c, Model(() => on), (method, args) =>
            {
                if (method == "setData" && args.Length > 0 && args[0] is AsObject o && c.Host.Get(o, "charName") is string key)
                    rows.Add((Rt.ToString(c.Host.Get(o, "name")), key, Rt.ToString(c.Host.Get(o, "charSN"))));
            });
            Assert.That(c.Page, Is.EqualTo(mentors ? MentoringDialogController.MenteePage : MentoringDialogController.MentorPage));
            Tick(h, 30);
            if (on) NothingRealDrawn(h, "the mentoring window");
            var first = rows.Distinct().ToList();
            Assert.That(first, Has.Count.EqualTo(mentors ? 1 : 2));
            foreach (var (name, key, sn) in first)       // the movie sends data.name to the party request, data.charName to the menu
            {
                c.OnCallback("onPartyRequest", new object[] { name });
                c.OnCallback("OnPopupMenu", new object[] { 1, 2, key, sn });
            }
            rows.Clear();
            c.OnStreamerModeChanged();
            return (log, first.Select(r => r.Name).ToList(), rows.SequenceEqual(first));
        }
        var off = Run(false);
        var hidden = Run(true);
        Assert.That(off.Drawn, Is.EqualTo(mentors ? new[] { First } : new[] { First, Second }));
        Assert.That(hidden.Drawn, Has.Count.EqualTo(off.Drawn.Count));
        Assert.That(hidden.Drawn.Any(Real), Is.False);
        Assert.That(off.Log, Has.Count.EqualTo(2 * off.Drawn.Count));
        Assert.That(hidden.Log, Is.EqualTo(off.Log));
        Assert.That((off.SameAfterRefresh, hidden.SameAfterRefresh), Is.EqualTo((true, true)), "a refresh draws the same rows");
    }

    [Test]
    [GameData]
    public void MentorInviteActionsUseTheRealName([Values(false, true)] bool mentee)
    {
        (List<string> Log, List<string> Drawn) Run(bool on)
        {
            var log = new List<string>();
            var names = new List<string>();
            UiHost h = null;
            int builds = 0;
            var c = new InviteMentoringDialogController
            {
                ChatLine = (_, _) => { }, Send = p => log.Add(Hex(p)), FeatureEnabled = _ => true, Event = new MentoringEventValue(),
                Whisper = n => log.Add("whisper " + n), BuddyQuery = (a, b, n, id) => log.Add($"buddy {a} {b} {n} {id}"),
                PopupMenu = (_, _, n, sn) => log.Add($"menu {n} {sn}"),
            };
            var boxes = new List<string>();
            c.ShowBox = b => boxes.Add(b.Msg);
            if (mentee) c.ShowMenteePage();
            h = Load(c, Model(() => on), (method, args) =>
            {
                if (method != "buildCandidate" || h == null) return;
                builds++;
                names.Clear();
                var rows = (AsArray)args[0];
                for (int i = 0, n = Rt.ToInt32(h.Get(rows, "length")); i < n; i++) names.Add(Rt.ToString(h.Get(h.Get(rows, i.ToString()), "charName")));
            });
            var list = new[] { Mentor(1, First), Mentor(2, Second) };
            if (mentee) c.RefreshInviteList(list); else c.SetMentorList(list);
            Tick(h);
            var drawn = names.ToList();
            if (on) NothingRealDrawn(h, "the mentor invite window");
            int before = builds;
            on = !on; c.OnStreamerModeChanged(); Tick(h);
            Assert.That((builds, names.Count, names.Any(Real)), Is.EqualTo((before + 1, 2, !on)), "a toggle draws the two rows again");
            on = !on; c.OnStreamerModeChanged(); Tick(h);
            Assert.That(names, Is.EqualTo(drawn));
            log.Clear();
            foreach (string name in drawn)
            {
                c.OnCallback("onBuddy", new object[] { name });
                c.OnCallback("onWhisper", new object[] { name });
                c.OnCallback("OnPopupMenu", new object[] { 1, 2, name, "5" });
                if (mentee) c.OnCallback("OnAcceptMentoring", new object[] { "1", name });
                else c.OnCallback("onInviteMenteeBySN", new object[] { "0", name });
            }
            if (on) Assert.That(boxes.Any(Real), Is.False, "the accept box");
            return (log, drawn);
        }
        var off = Run(false);
        var hidden = Run(true);
        Assert.That(off.Drawn, Is.EqualTo(new[] { First, Second }));
        Assert.That(hidden.Drawn.Any(Real), Is.False);
        Assert.That(off.Log, Has.Count.EqualTo(mentee ? 6 : 8));
        Assert.That(hidden.Log, Is.EqualTo(off.Log));
    }

    // ---- trade

    [Test]
    [GameData]
    public void AToggleInTheMiddleOfATradeOnlyChangesTheTwoNames()
    {
        bool on = false;
        int inits = 0;
        var book = new TradeBook { Send = _ => { }, Common = id => $"#{id:x}" };
        var c = new TradeDialogController { Book = book, OwnedMeso = () => 5000, MyName = () => Own };
        book.Begin(9, First, "");
        var h = Load(c, Model(() => on), (method, _) => { if (method == "initData") inits++; });
        string Text(string child) => Rt.ToString(h.Get(h.Child(child), "text"));
        h.Set(h.Child("m_myInputMeso"), "text", "1234");
        Tick(h);
        string typed = Text("m_myInputMeso");
        Assert.That(typed, Does.EndWith("234"));
        int before = inits;
        on = true;
        c.OnStreamerModeChanged();
        Tick(h);
        Assert.That((Text("m_myInputMeso"), inits), Is.EqualTo((typed, before)), "the typed mesos stay");
        Assert.That((Text("m_myName"), Text("m_targetName")), Is.EqualTo((StreamerMode.NeutralSelfLabel, StreamerMode.NeutralPlayerLabel + " 1")));
        NothingRealDrawn(h, "the trade window");
        on = false;
        c.OnStreamerModeChanged();
        Assert.That((Text("m_myName"), Text("m_targetName")), Is.EqualTo((Own, First)));
    }

    // ---- lines

    [Test]
    [GameData]
    public void PartyNoticesUseTheLabel()
    {
        var m = Model(() => true);
        var lines = new List<string>();
        var invites = new List<string>();
        var book = new PartyBook();
        PartyUser User(long id, string name) => new() { AccountId = id + 100, CharacterId = id, Name = name, Level = 30, Channel = 1, MaxHp = 10, Hp = 10 };
        book.Apply(new PartyInfo(false, 9, 11, new[] { new PartyInfoMember(false, User(11, Own)), new PartyInfoMember(false, User(12, First)) }, false, 0), 11, false);
        var ui = new PartyNotices
        {
            Tables = m.Tables, SelfCharacterId = 11, ShownName = m.ShownName, ChatLine = (t, _) => lines.Add(t), Notice = lines.Add, PlaySound = _ => { },
            ShowBox = b => lines.Add(b.Msg), InviteLine = n => { invites.Add(n); return true; }, DungeonName = id => "dungeon" + id, StringIdText = t => t.Text,
        };
        for (int code = 0; code < 0x40; code++) if (code != 0x24) ui.OnApplied(book, new PartyResult(code, First));
        Assert.That(lines, Is.Not.Empty);
        Assert.That(lines.Where(Real), Is.Empty);
        Assert.That(lines.Any(l => l != null && l.Contains(StreamerMode.NeutralPlayerLabel)), Is.True);
        Assert.That(invites, Is.All.EqualTo(First), "the invite link needs the real name");
    }

    [Test]
    [GameData]
    public void ChatLinesHideTheDrawnNameAndKeepTheInviteLink()
    {
        bool on = false;
        var m = Model(() => on);
        var log = new MessengerBrowser { Model = m, ServerTime = () => 200 };
        log.AddInvitePartyLine(First);
        string plain = log.Logs.Last().Msg;
        on = true;
        log.RefreshStreamerMode();
        string hidden = log.Logs.Last().Msg;
        int Count(string s) => s.Split(First).Length - 1;
        Assert.That(Count(hidden), Is.EqualTo(Count(plain) - 1), "only the link still has the name");
        Assert.That(hidden, Does.Contain(StreamerMode.NeutralPlayerLabel));
        log.AddItemDropNotice(First, 15000001, 3, 7);
        Assert.That(log.Logs.Last().Msg, Does.Contain(StreamerMode.NeutralPlayerLabel).And.Not.Contain(First));
        on = false;
        log.RefreshStreamerMode();
        Assert.That(log.Logs.First(l => l.Msg.Contains(First)).Msg, Is.EqualTo(plain));
    }

    /// <summary>A line with a text of its own for streamer mode, as the guild's notice: that one is shown while the mode is on.</summary>
    [Test]
    [GameData]
    public void ALineWithATextForStreamerModeFollowsTheSwitch()
    {
        bool on = false;
        var log = new MessengerBrowser { Model = Model(() => on), ServerTime = () => 200 };
        log.AddSystemLine("raid at the old mill", TalkKind.SystemNotice, "hidden text");
        Assert.That(log.Logs.Last().Msg, Does.Contain("old mill"));
        on = true;
        log.RefreshStreamerMode();
        Assert.That(log.Logs.Last().Msg, Does.Contain("hidden text").And.Not.Contain("old mill"));
        log.AddSystemLine("raid at the old mill", TalkKind.SystemNotice, "hidden text");
        Assert.That(log.Logs.Last().Msg, Does.Contain("hidden text"));
    }

    [Test]
    [GameData]
    public void NoticesPrintedBeforeTheSwitchHideTheirNames()
    {
        bool on = false;
        var m = Model(() => on);
        var log = new MessengerBrowser { Model = m, ServerTime = () => 200 };
        const string club = "Night Owls", guild = "Harbour";
        log.AddSystemLine(m.ShownName(First) + " joined the party. <a href='event:x," + First + "'>" + First + "</a>", TalkKind.SystemNotice);
        log.AddSystemLine(m.ShownGroup(club) + " and " + m.ShownGuild(guild), TalkKind.SystemNotice);
        log.AddSystemLine("$MyPCName rests", TalkKind.SystemNotice);
        log.AddItemDropNotice(Second, 15000001, 3, 7);
        log.AddSystemLine("No names here", TalkKind.SystemNotice);
        var plain = log.Logs.Select(l => l.Msg).ToArray();
        Assert.That(plain[0], Does.Contain(First + " joined"));
        on = true;
        log.RefreshStreamerMode();
        var hidden = log.Logs.Select(l => l.Msg).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(hidden[0], Does.Contain(m.ShownName(First) + " joined").And.Contain("event:x," + First + "'>" + m.ShownName(First) + "<"),
                "the drawn name is hidden, the link keeps what it sends");
            Assert.That(hidden[1], Does.Not.Contain(club).And.Not.Contain(guild));
            Assert.That(hidden[2], Does.Not.Contain(Own));
            Assert.That(hidden[3], Does.Not.Contain(Second).And.Contain(m.ShownName(Second)));
            Assert.That(hidden[4], Is.EqualTo(plain[4]));
        });
        on = false;
        log.RefreshStreamerMode();
        Assert.That(log.Logs.Select(l => l.Msg), Is.EqualTo(plain));
    }

    [Test]
    public void DrawingANameWithTheModeOffAllocatesNothing()
    {
        var names = new StreamerNames();
        string[] shown = { First, Second, Own };
        void Round() { foreach (string n in shown) { names.Label(n, false, false); names.GroupLabel(n, false); names.GuildLabel(n, false); } }
        for (int i = 0; i < 100; i++) Round();
        long bytes = Alloc.Least(() => { for (int i = 0; i < 1000; i++) Round(); });
        Assert.That(bytes, Is.Zero);
    }
}
