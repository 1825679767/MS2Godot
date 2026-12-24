using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The chat's dungeon help lines (UIMessengerBrowser::FUN_141a230e0 and FUN_141a233d0, uimessenger.cpp:3018-3066) and the chat
/// windows' target list: its tooltip, its prices during a sale, the window a target choice goes to, and the windows' places after a
/// reset of the UI positions (needs MS2_DATA).</summary>
[DataFixture]
public class MessengerDungeonHelpTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static KeyTable keys { get => keysBySet.Value; set => keysBySet.Value = value; }
    static readonly PerDataSet<KeyTable> keysBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static UiModel Model()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
            keys = new KeyTable(packs, "en");
        }
        var m = new UiModel(tables) { Keys = keys };
        UiFixture.Apply(m);
        m.HasLocalPlayer = true;
        m.Player.Name = "Me";
        m.ServerTime = () => new DateTime(2026, 1, 1, 9, 5, 0);
        return m;
    }

    static (MessengerController c, UiHost h) Window(UiModel m, MessengerBrowser browser, int index)
    {
        var c = new MessengerController(m.Tables.DefaultMessengers[0], $"messengerdialog{index}.xml", true, browser);
        var (rt, p) = src.Open(c.Movie, r => { r.Budget = 20_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, m);
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return (c, h);
    }

    static AsObject Subject(UiHost h) => (AsObject)h.Child("m_subject");
    static int Selected(UiHost h) => (int)Rt.ToNumber(h.Get(Subject(h), "selectedIndex"));
    static double Num(UiHost h, string prop) => Rt.ToNumber(h.Get(h.Entity, prop));

    // ---- the dungeon help line

    const string Leader = "Lead";

    static DungeonRoomData Room(GameTables t)
    {
        var room = t.DungeonRooms.RoomList.FirstOrDefault(r => r.MaxUserCount > 3 && !string.IsNullOrEmpty(t.FieldEnteranceName((int)r.Id)));
        Assert.That(room, Is.Not.Null, "a dungeon room with a name");
        return room;
    }

    static (DungeonHelpLines lines, MessengerBrowser log, List<int> deadlines, int room) Lines(Func<bool> streamer = null)
    {
        var m = Model();
        if (streamer != null) m.StreamerMode = streamer;
        var log = new MessengerBrowser { Model = m };
        var deadlines = new List<int>();
        var lines = new DungeonHelpLines { Browser = log, RoomOf = id => m.Tables.DungeonRooms.GetRoom(id), SetPartyDeadline = deadlines.Add };
        return (lines, log, deadlines, (int)Room(m.Tables).Id);
    }

    [Test]
    [GameData]
    public void AHelperCallShowsTheUserTheRoomAndTheJoinLinks()
    {
        var (lines, log, deadlines, room) = Lines();
        lines.Apply(new DungeonHelpHelper(77, Leader, 5, 6, room, 3));
        var line = log.Pending.Single();
        Assert.That(line.Kind, Is.EqualTo(TalkKind.DungeonHelp));
        Assert.That(line.Msg, Does.Contain($"event:userSelect,{Leader},5,6").And.Contain($"event:dungeonRoom,{room}")
            .And.Contain($"event:joinPartyDungeonHelper,77,{Leader},{room}").And.Contain(tables.FieldEnteranceName(room)));
        Assert.That(line.Msg, Does.Not.Contain("joinPartyDungeonMember"));
        // the exe's fixed colour: the text of the line up to its first field, by the data's own string
        string head = ClientFormat.Format(tables.Common("s_html_chat_system_notice"), 0xa493feu, (uint)log.GlobalScreen.FontSize, "<B>");
        Assert.That(line.Msg, Does.StartWith(head[..head.IndexOf("<B>", StringComparison.Ordinal)]));
        Assert.That(head, Is.Not.EqualTo(ClientFormat.Format(tables.Common("s_html_chat_system_notice"), 0xffffffu, (uint)log.GlobalScreen.FontSize, "<B>")));
        Assert.That(deadlines, Is.EqualTo(new[] { 77 }));
    }

    [Test]
    [GameData]
    public void AMemberCallShowsTheMemberJoinLink()
    {
        var (lines, log, deadlines, room) = Lines();
        lines.Apply(new DungeonHelpMember(1, 2, 77, Leader, 5, 6, room, 3));
        var line = log.Pending.Single();
        Assert.That(line.Kind, Is.EqualTo(TalkKind.DungeonHelp));
        Assert.That(line.Msg, Does.Contain($"event:userSelect,{Leader},5,6").And.Contain($"event:dungeonRoom,{room}")
            .And.Contain($"event:joinPartyDungeonMember,77,{Leader},{room}").And.Contain(tables.FieldEnteranceName(room)));
        // the counts by the data's own string: members, the room's most, needed members, needed helpers
        int max = (int)tables.DungeonRooms.GetRoom(room).MaxUserCount;
        string text = ClientFormat.Format(tables.Common("s_html_chat_find_dungeon_member"), "<U>", "<D>", 3, max, 2, 1, "<J>");
        string counts = text[(text.IndexOf("<D>", StringComparison.Ordinal) + 3)..text.IndexOf("<J>", StringComparison.Ordinal)];
        Assert.That(line.Msg, Does.Contain(counts));
        Assert.That(deadlines, Is.EqualTo(new[] { 77 }));
    }

    [Test]
    [GameData]
    public void ABlockedLeaderAndAnUnknownRoomDoNothing()
    {
        var (lines, log, deadlines, room) = Lines();
        lines.IsBlocked = id => id == 6;
        lines.Apply(new DungeonHelpHelper(77, Leader, 5, 6, room, 3));
        lines.Apply(new DungeonHelpMember(1, 2, 77, Leader, 5, 6, room, 3));
        lines.Apply(new DungeonHelpHelper(77, Leader, 5, 7, -1, 3));
        Assert.That(log.Pending, Is.Empty);
        Assert.That(deadlines, Is.Empty);
        lines.Apply(new DungeonHelpHelper(77, Leader, 6, 7, room, 3));
        Assert.That(log.Pending, Has.Count.EqualTo(1), "the block list is asked for the character id, not the account id");
    }

    [Test]
    [GameData]
    public void StreamerModeKeepsTheLinksAndNoTextNamesTheLeader()
    {
        // the data's own strings say "someone", not the name; the two links need it
        var (lines, log, _, room) = Lines(() => true);
        lines.Apply(new DungeonHelpHelper(77, "Qwxzv", 5, 6, room, 3));
        lines.Apply(new DungeonHelpMember(1, 2, 77, "Qwxzv", 5, 6, room, 3));
        Assert.That(log.Pending, Has.Count.EqualTo(2));
        foreach (var line in log.Pending)
        {
            Assert.That(line.Msg, Does.Contain("event:userSelect,Qwxzv,").And.Contain($",77,Qwxzv,{room}"));
            Assert.That(System.Text.RegularExpressions.Regex.Replace(line.Msg, "<[^>]*>", ""), Does.Not.Contain("Qwxzv"));
        }
    }

    // ---- the target list

    [Test]
    [GameData]
    public void TheTargetButtonsTooltipListsTheChatCommands()
    {
        var m = Model();
        var (_, h) = Window(m, new MessengerBrowser { Model = m }, 0);
        string expected = m.Tables.UserCommands.Tooltip();
        Assert.That(expected, Is.Not.Empty);
        var data = h.Get(Subject(h), "_tooltipData");
        Assert.That(Rt.IsNullish(data), Is.False, "the target button has a tooltip");
        Assert.That(new[] { h.Get(data, "text"), h.Get(data, "id") }.Where(v => !Rt.IsNullish(v)).Select(Rt.ToString), Does.Contain(expected));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void AChatSaleThatStartsOrEndsGivesTheWindowsNewPrices()
    {
        var m = Model();
        var sales = new GameRuleSales();
        var browser = new MessengerBrowser { Model = m, WorldChatRate = () => sales.WorldChatRate };
        sales.ChatSaleChanged += browser.RebuildSubjectLists;
        var (c, h) = Window(m, browser, 0);
        double Shown()
        {
            var dp = h.Get(Subject(h), "dataProvider");
            for (int i = 0; i < (int)Rt.ToNumber(h.Get(dp, "length")); i++)
                if (h.Get(dp, i.ToString()) is { } row && Rt.ToString(h.Get(row, "frame")) == "world") return Rt.ToNumber(h.Get(row, "price"));
            Assert.Fail("no world row");
            return 0;
        }
        double full = Shown();
        Assert.That(full, Is.EqualTo((double)m.Tables.MeratConsumeWorldChat).And.GreaterThan(0));
        sales.Apply(new GameEventMessage(0, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false)
            { GameRuleSaleEvents = new[] { new GameRuleSaleEvent(GameRuleSaleKind.SuperChat, 1, 10000, WorldRate: 10000, ChannelRate: 0) } });
        Assert.That(Shown(), Is.Zero, "the sale started");
        sales.Apply(new GameEventMessage(2, Array.Empty<ShutdownInteractObjectEvent>(), new[] { 1 }, false));
        Assert.That(Shown(), Is.EqualTo(full), "the sale ended");
        // no local player any more (the session ends): the list is left alone
        m.HasLocalPlayer = false;
        sales.Apply(new GameEventMessage(0, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false)
            { GameRuleSaleEvents = new[] { new GameRuleSaleEvent(GameRuleSaleKind.SuperChat, 2, 10000, WorldRate: 10000, ChannelRate: 0) } });
        Assert.That(Shown(), Is.EqualTo(full), "no list is built without the local player");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void ATargetChoiceChangesTheCurrentWindowOnly()
    {
        var m = Model();
        var browser = new MessengerBrowser { Model = m };
        var (c0, h0) = Window(m, browser, 0);
        var (c1, h1) = Window(m, browser, 1);
        foreach (var (c, h) in new[] { (c0, h0), (c1, h1) })
        {
            h.Set(Subject(h), "selectedIndex", 1);
            c.OnCallback("eventChangeTalkTarget", Array.Empty<object>());
        }
        browser.HasSuperChatItem = () => false;
        browser.MakeCurrent(c1.Name);
        browser.SelectDefaultSubjects();
        Assert.That(Selected(h0), Is.EqualTo(1), "the other window keeps its target");
        Assert.That(Selected(h1), Is.Not.EqualTo(1), "the current window takes the default target");
    }

    [Test]
    [GameData]
    public void OnlyASquadFieldThatLosesTheOwnPlayerTakesTheWindowToTheParty()
    {
        int Row(int kind)
        {
            var m = Model();
            var browser = new MessengerBrowser { Model = m, SurvivalField = () => kind };
            var (c, h) = Window(m, browser, 0);
            h.Set(Subject(h), "selectedIndex", 0);
            c.OnCallback("eventChangeTalkTarget", Array.Empty<object>());
            browser.MakeCurrent(c.Name);
            browser.OwnPcRemoved();
            Assert.That(h.RT.Errors, Is.Empty);
            return Selected(h);
        }
        Assert.That((Row(0), Row(1)), Is.EqualTo((0, 0)), "another field, and one played alone");
        Assert.That(Row(2), Is.Not.EqualTo(0), "a squad field");
    }

    // ---- the reset of the UI positions

    [Test]
    [GameData]
    public void ThePositionResetStacksTheWindowsFromTheBottomLeft()
    {
        var m = Model();
        var browser = new MessengerBrowser { Model = m };
        var h = new[] { Window(m, browser, 0).h, Window(m, browser, 1).h, Window(m, browser, 2).h };
        foreach (var w in h) { w.Set(w.Entity, "x", 700); w.Set(w.Entity, "y", 300); }
        const int bottom = 40;
        browser.RestackWindows(1920, 1080, bottom);
        double edge = 1080 - bottom;
        foreach (var w in h)
        {
            Assert.That(Num(w, "x"), Is.Zero);
            Assert.That(Num(w, "y") + (int)Num(w, "height"), Is.EqualTo(edge).Within(1.0), "the lower edge");
            edge -= Math.Ceiling(Num(w, "height")) + 10;
        }
        // the place is kept as an offset: a layout pass leaves the windows there
        double y1 = Num(h[1], "y");
        browser.Windows[1].Layout(1920, 1080);
        Assert.That(Num(h[1], "y"), Is.EqualTo(y1).Within(1.0));
    }

    [Test]
    [GameData]
    public void AStackThatReachesTheTopGoesOnToTheRight()
    {
        var m = Model();
        var browser = new MessengerBrowser { Model = m };
        var h = new[] { Window(m, browser, 0).h, Window(m, browser, 1).h, Window(m, browser, 2).h };
        browser.RestackWindows(1920, 1080, 1000);      // y passes 50 - 1080 after the first window
        Assert.That(h.Select(w => Num(w, "x")), Is.EqualTo(new[] { 0.0, 100.0, 200.0 }));
        browser.RestackWindows(250, 1080, 1000);       // 200 is past 250 - 100: from the left again
        Assert.That(h.Select(w => Num(w, "x")), Is.EqualTo(new[] { 0.0, 100.0, 0.0 }));
    }
}
