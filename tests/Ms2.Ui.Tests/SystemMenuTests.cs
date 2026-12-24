using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The system menu movie (uisystemmenudialog) run by its own ActionScript with UISystemMenuDialog's C++ side
/// (needs MS2_DATA).</summary>
[DataFixture]
public class SystemMenuTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static (UiHost, SystemMenuController) Load(Action<SystemMenuController> setup = null)
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        var c = new SystemMenuController
        {
            MapType = 0, ChannelWord = "Ch.", CurrentChannel = 2,
            Channels = new[] { new ChannelRow(1), new ChannelRow(2), new ChannelRow(3) },
        };
        setup?.Invoke(c);
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        TestContext.WriteLine($"calls [{string.Join(", ", h.Calls)}] unhandled [{string.Join(", ", h.Unhandled)}]");
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
        return (h, c);
    }

    static double Num(UiHost h, object o, string m) => Rt.ToNumber(h.Get(o, m));

    static void Click(UiHost h, string name)
    {
        var b = ((AsDisplayObject)h.Child(name)).GetBounds(null);
        h.Player.Click(b.X + b.W / 2, b.Y + b.H / 2);
        for (int i = 0; i < 5; i++) h.Player.Tick();
    }

    [Test]
    [GameData]
    public void LeaveEntryShowsOnlyForItsMapTypes()
    {
        var (h, c) = Load();
        Assert.That(c.IsOpen, Is.True);
        Assert.That(Rt.ToBoolean(h.Get(h.Child("m_exitRoom"), "visible")), Is.False, "map type 0 has no leave entry");
        double bgNone = Num(h, h.Child("m_bg"), "height");
        (h, c) = Load(x => { x.MapType = 5; x.LeaveText = "Leave Dungeon"; });
        var exit = h.Child("m_exitRoom");
        Assert.That(Rt.ToBoolean(h.Get(exit, "visible")), Is.True);
        Assert.That(Rt.ToString(h.Get(exit, "label")), Is.EqualTo("Leave Dungeon"));
        Assert.That(Num(h, h.Child("m_bg"), "height"), Is.GreaterThan(bgNone), "arrangeConrols docks the shown entry");
        var boxes = new List<MessageBoxData>();
        c.FieldId = () => 61000001;
        c.ShowBox = boxes.Add;
        Click(h, "m_exitRoom");
        Assert.That(boxes, Has.Count.EqualTo(1), "the click of a dungeon's leave entry asks first");
    }

    /// <summary>OnLeaveFieldClick @0x141b13880 and OnMessage @0x141b131c0 (uisystemmenudialog.cpp:203-226, :326): the leave
    /// click of every map type that has the entry (the home, map type 3, is LeaveHome) shows the "leaveInField" box with
    /// GetLeaveBoxText's text, the leave label and a countdown; the countdown's end sends RequestMoveField mode 1 and the answer
    /// 0 shows the next box.</summary>
    [Test]
    [GameData]
    public void TheLeaveClickAsksAndTheCountdownLeavesTheField()
    {
        var types = Enumerable.Range(0, 100).Where(t => SystemMenuController.HasLeaveEntry(t) && t != 3).ToArray();
        Assert.That(types, Is.Not.Empty);
        foreach (int type in types)
        {
            var boxes = new List<MessageBoxData>();
            var sent = new List<Ms2.Net.Wire.IOutPacket>();
            int nexts = 0;
            var (h, c) = Load(x =>
            {
                x.MapType = type; x.LeaveText = "Leave";
                x.FieldId = () => 61000001;
                x.DungeonName = () => "Dungeon";
                x.LeaveBoxSeconds = () => 7;
                x.ShowBox = boxes.Add;
                x.Send = sent.Add;
                x.NextBox = () => nexts++;
            });
            Click(h, "m_exitRoom");
            Assert.That(boxes, Has.Count.EqualTo(1), $"map type {type}: one box");
            var box = boxes[0];
            // map type 90 has no s_room_exit_msg_90 row in either data set: the client's box text is empty there too
            if (type != 90) Assert.That(box.Msg, Is.Not.Empty, $"map type {type}: the text resolves in this data set");
            Assert.That(box.Extra, Is.EqualTo("leaveInField"), $"map type {type}");
            Assert.That(box.Listener, Is.SameAs(c), $"map type {type}");
            Assert.That(box.Btn0, Is.EqualTo(MessageBoxData.Common(0x476)), $"map type {type}: the leave label");
            Assert.That((box.HasTimer, box.Timer.Sec), Is.EqualTo((true, 7)), $"map type {type}: the countdown");
            Assert.That(sent, Is.Empty, $"map type {type}: asking sends nothing");

            Assert.That(c.OnMessageBox(null, 1, "leaveInField"), Is.False);
            Assert.That(nexts, Is.EqualTo(0), $"map type {type}: another button keeps the queue");
            c.OnMessageBox(null, 0, "leaveInField");
            Assert.That(nexts, Is.EqualTo(1), $"map type {type}: answer 0 shows the next box");

            ((IMessageBoxTimerListener)c).OnTimerComplete(null, "leaveInField");
            Assert.That(sent.Select(p => p.GetType()), Is.EqualTo(new[] { typeof(Ms2.Net.Packets.RequestMoveFieldLeave) }), $"map type {type}");
        }
    }

    /// <summary>The box text per map type (map type 5 with a room limit takes its own text).</summary>
    [Test]
    [GameData]
    public void TheLeaveBoxTextFollowsTheMapType()
    {
        Load();   // fills tables
        string ById(int id) => tables.Common(id);
        string ByKey(string k) => tables.Common(k);
        string Text(int type, bool limit = false) => SystemMenuController.LeaveBoxText(type, ById, ByKey, "NAME", limit);
        foreach (int type in new[] { 3, 5, 7, 8, 9, 13, 14, 17 })
            Assert.That(Text(type), Is.Not.Empty, $"map type {type}");
        Assert.That(Text(90), Is.Empty, "no s_room_exit_msg_90 row");
        Assert.That(Text(8), Is.EqualTo(Text(14)), "8 and 14 share 0xab8");
        Assert.That(Text(5, true), Is.Not.EqualTo(Text(5)), "a room with a revival limit has its own text");
    }

    /// <summary>GetLeaveButtonText @0x141b146a0 (uisystemmenudialog.cpp:493-494): map types 8 and 14 format 0xab1 with the dungeon
    /// name, so their entry has a label (the system menu's caller gives only the name).</summary>
    [Test]
    [GameData]
    public void TheMassiveEventLeaveLabelTakesTheDungeonName()
    {
        Load();   // fills tables
        string Common(string k) => tables.Common(k);
        foreach (int type in new[] { 8, 14 })
        {
            string label = SystemMenuController.LeaveButtonText(type, Common, dungeonName: "NAME");
            Assert.That(label, Is.Not.Null.And.Not.Empty, $"map type {type}: the entry has a label");
            Assert.That(label, Is.EqualTo(Ms2.Quest.ClientFormat.Format(Common("s_room_exit_massive_event"), "NAME")), $"map type {type}");
        }
        Assert.That(SystemMenuController.LeaveButtonText(8, Common), Is.Not.Null, "no name formats with \"\" as the client's empty string");
    }

    /// <summary>The global client's leave texts (0x140e67490, 0x140e676f0): the survival map types 15 and 16 have the entry and one text
    /// each for the button and the box; Korean data keeps the numbered keys and no entry.</summary>
    [Test]
    [GameData]
    public void TheSurvivalMapsHaveOneLeaveTextOnGlobalData()
    {
        Load();   // fills tables
        bool global = LobbyFeatures.RegionOf(packs) == 2;
        string Common(string k) => tables.Common(k);
        foreach (int type in new[] { 15, 16 })
        {
            Assert.That(SystemMenuController.HasLeaveEntry(type), Is.False);
            Assert.That(SystemMenuController.HasLeaveEntry(type, true), Is.True);
            string button = SystemMenuController.LeaveButtonText(type, Common, global: global);
            string box = SystemMenuController.LeaveBoxText(type, i => tables.Common(i), Common, "NAME", false, global);
            Assert.That(button, Is.EqualTo(Common(global ? "s_room_exit_maple_survival" : "s_room_exit_name_" + type)), $"button {type}");
            Assert.That(box, Is.EqualTo(global ? Common("s_room_exit_msg_maple_survival")
                : Ms2.Quest.ClientFormat.Format(Common("s_room_exit_msg_" + type) ?? "", "NAME")), $"box {type}");
            if (global) Assert.That(new[] { button, box }, Has.All.Not.Empty.And.All.Not.Null, $"map type {type}");
        }
    }

    /// <summary>OnLeaveFieldClick: no field data shows no box and sends nothing.</summary>
    [Test]
    [GameData]
    public void TheLeaveClickWithoutFieldDataAsksNothing()
    {
        var boxes = new List<MessageBoxData>();
        var (h, c) = Load(x => { x.MapType = 5; x.LeaveText = "Leave"; x.FieldId = () => null; x.ShowBox = boxes.Add; });
        Click(h, "m_exitRoom");
        Assert.That(boxes, Is.Empty);
    }

    /// <summary>OnLeaveFieldClick on the UGC OX quiz field (uisystemmenudialog.cpp:331) shows ShowLeaveWarning @0x140dffb50
    /// (unit_140dfef30_ugcoxevent.cpp:341): the host's text (object and value words replaced) or the entrants', a yes/no box of
    /// type 1 tagged "leaveInField" with the menu as the listener; asking sends nothing, no sends nothing, and yes
    /// (FUN_140dffdf0, :363) sends the host's HomeAction (10, 9) before RequestMoveField mode 1, the entrant only the move.</summary>
    [Test]
    [GameData]
    public void TheOxQuizFieldLeaveClickWarnsAndYesLeaves()
    {
        foreach (bool host in new[] { true, false })
        {
            var boxes = new List<MessageBoxData>();
            var sent = new List<Ms2.Net.Wire.IOutPacket>();
            var replaced = new List<string>();
            var (h, c) = Load(x =>
            {
                x.MapType = 0; x.LeaveText = "Leave";
                x.FieldId = () => SystemMenuController.LeaveWarningField;
                x.ShowBox = boxes.Add;
                x.Send = sent.Add;
                x.UgcOxHost = () => host;
                x.ReplaceObjectAndValueWords = s => { replaced.Add(s); return "[" + s + "]"; };
            });
            c.OnLeaveFieldClick();
            Assert.That(boxes, Has.Count.EqualTo(1), $"host {host}: one box");
            var box = boxes[0];
            string key = host ? "s_ugcox_leave_warning_host" : "s_ugcox_leave_warning_entry";
            string text = tables.Common(key);
            Assert.That(text, Is.Not.Null.And.Not.Empty, $"{key} is in this data set");
            Assert.That(box.Msg, Is.EqualTo(host ? "[" + text + "]" : text), $"host {host}: the text");
            Assert.That(replaced, Has.Count.EqualTo(host ? 1 : 0), $"host {host}: only the host's text takes the reserved words");
            Assert.That(box.Type, Is.EqualTo(1));
            Assert.That(box.Extra, Is.EqualTo("leaveInField"));
            Assert.That(box.Listener, Is.SameAs(c));
            Assert.That(box.HasCallback, Is.True);
            Assert.That(box.HasTimer, Is.False, "the warning has no countdown");
            Assert.That(sent, Is.Empty, $"host {host}: asking sends nothing");

            Assert.That(box.InvokeCallback(1, null), Is.True);
            Assert.That(sent, Is.Empty, $"host {host}: no sends nothing");
            Assert.That(box.InvokeCallback(0, null), Is.True);
            var expect = host
                ? new[] { typeof(Ms2.Net.Packets.UgcOxRequest), typeof(Ms2.Net.Packets.RequestMoveFieldLeave) }
                : new[] { typeof(Ms2.Net.Packets.RequestMoveFieldLeave) };
            Assert.That(sent.Select(p => p.GetType()), Is.EqualTo(expect), $"host {host}: yes");
            if (host) Assert.That(((Ms2.Net.Packets.UgcOxRequest)sent[0]).Sub, Is.EqualTo(Ms2.Net.Packets.UgcOxRequest.SubHostLeave));
        }
    }

    [Test]
    [GameData]
    public void ChannelListHasTheRowsAndTheCurrentOne()
    {
        var (h, c) = Load(x => x.ChannelGroupName = "Grp");
        var list = h.Child("m_channel");
        var dp = h.Get(list, "dataProvider");
        Assert.That(Rt.ToInt32(h.Get(dp, "length")), Is.EqualTo(3));
        Assert.That(Rt.ToInt32(h.Get(list, "selectedIndex")), Is.EqualTo(1));
        TestContext.WriteLine("row 0 label: " + Rt.ToString(h.Get(h.Invoke(dp, "requestItemAt", 0), "label")));
        int asked = 0;
        c.ChangeChannel = ch => { asked = ch; return false; };
        Assert.That(c.OnCallback("OnChangeChannel", new object[] { 3 }), Is.True);
        Assert.That(asked, Is.EqualTo(3));
    }

    [Test]
    [GameData]
    public void EntriesCallTheBridgeAndCloseEnds()
    {
        var (h, c) = Load();
        int page = -1;
        c.OpenGameOption += p => page = p;
        bool unloaded = false;
        c.Unloaded += () => unloaded = true;
        Click(h, "m_graphic");
        Assert.That(page, Is.EqualTo(6));
        Assert.That(c.IsOpen, Is.False, "OpenGameOptionDialog closes the menu");
        for (int i = 0; i < 60 && !unloaded; i++) h.Player.Tick();
        Assert.That(h.Calls, Does.Contain("OnEndClose"));
        Assert.That((unloaded, c.IsClosed), Is.EqualTo((true, true)));

        (h, c) = Load();
        bool character = false, exit = false;
        c.SelectCharacter += () => character = true;
        c.GameExit += () => exit = true;
        Click(h, "m_selectCharacter");
        Assert.That((character, c.IsOpen), Is.EqualTo((true, true)), "the menu stays for character select");
        Click(h, "m_exitGame");
        Assert.That((exit, c.IsOpen), Is.EqualTo((true, false)), "exit asks, then the movie closes the menu");
        Assert.That(h.Unhandled, Is.Empty);
    }
}
