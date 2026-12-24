using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The dungeon result window (UIDungeonRewardDialog, uidungeonrewarddialog.cpp) on its movie (needs MS2_DATA): the packet's modes and
/// what they open, the texts the result fills, the two timers, the bag and the close sends. No test asserts a language-specific string.</summary>
[DataFixture]
public class DungeonRewardDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    // the calling fixture's source (others open windows through this class too)
    static MovieSource src => TestData.Movies(packs);
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    internal static GameTables Tables()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        return tables ??= GameTables.Shared(packs, "en");
    }

    sealed class Env
    {
        public DungeonRewardDialogController C;
        public UiHost Host;
        public Player Player;
        public long Now = 1000;
        public readonly List<IOutPacket> Sent = new();
        public UiModel Model;
    }

    internal static DungeonRoomData RoomOf(Func<DungeonRoomData, bool> pick, string what)
    {
        var list = Tables().DungeonRooms.RoomList;
        if (list.Count == 0) Assert.Ignore("the data has no dungeon room table");
        var r = list.FirstOrDefault(pick);
        Assert.That(r, Is.Not.Null, "no " + what + " in the room table");
        return r;
    }

    static int AnItemId()
    {
        foreach (int id in new[] { 20000001, 20000002, 30000001, 30000002, 40100001, 11000001, 90000001, 20300001 })
            if (Tables().Items.Get(id) != null) return id;
        Assert.Ignore("none of the sample items is in the table");
        return 0;
    }

    static void Info(ByteWriter w, (byte key, int value)[] rewards, (int id, int count, int rank)[] items)
    {
        w.WriteInt(rewards.Length);
        foreach (var (key, value) in rewards) { w.WriteByte(key); w.WriteInt(value); }
        w.WriteInt(items.Length);
        foreach (var (id, count, rank) in items) { w.WriteInt(id); w.WriteInt(count); w.WriteInt(rank); w.WriteBool(false); w.WriteBool(false); w.WriteBool(false); }
    }

    internal static DungeonRewardPacket Result(int roomId, bool win, bool party, int seconds, byte bits, (byte, int)[] main, (int, int, int)[] mainItems,
        (byte, int)[] bonus, (int, int, int)[] bonusItems)
    {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteBool(win); w.WriteInt(roomId); w.WriteBool(party); w.WriteInt(seconds); w.WriteInt(10); w.WriteInt(20);
        w.WriteByte(bits); w.WriteByte(0); w.WriteByte(0); w.WriteByte(0);
        Info(w, main, mainItems); Info(w, bonus, bonusItems);
        return DungeonRewardPacket.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()));
    }

    static DungeonRewardPacket Mode(byte mode, Action<ByteWriter> body = null)
    {
        var w = new ByteWriter();
        w.WriteByte(mode);
        body?.Invoke(w);
        return DungeonRewardPacket.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()));
    }

    static Env Open(DungeonRewardPacket packet, bool load = true, Action<DungeonRewardDialogController> setup = null, Action<Player> player = null)
    {
        var t = Tables();
        var e = new Env();
        e.Model = new UiModel(t);
        e.Model.Player.Name = "Tester";
        e.Model.Player.SubJob = 100;
        var c = new DungeonRewardDialogController { NowMs = () => e.Now, Send = p => e.Sent.Add(p) };
        e.C = c;
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        e.Player = p;
        player?.Invoke(p);
        e.Host = new UiHost(p, c, e.Model);
        setup?.Invoke(c);
        c.OnPacket(packet);
        if (!load) return e;
        Assert.That(e.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 5; i++) p.Tick();
        return e;
    }

    static string Text(Env e, string name)
    {
        var n = e.Host.FindNamed(name, null);
        Assert.That(n, Is.Not.Null, name);
        var f = e.Host.Has(n, "htmlText") ? n : e.Host.Child("textField", n);
        return Rt.ToString(e.Host.Get(f, "text"));
    }

    static bool Visible(Env e, string name) =>
        Rt.ToBoolean(e.Host.Get(e.Host.FindNamed(name, null), "visible"));

    [Test]
    public void TheClientsTypeNameAndUiIdAreTheDialogs()
    {
        var c = new DungeonRewardDialogController();
        Assert.That(c.TypeName, Is.EqualTo("DungeonRewardDialog"));
        Assert.That(DungeonRewardDialogController.UiId, Is.EqualTo(0x4ef9));
    }

    /// <summary>The global client's result window has flag 1: Escape does not close it, its own button does. The Korean one closes.</summary>
    [Test]
    [GameData]
    public void EscapeLeavesTheGlobalResultWindowOpen()
    {
        var result = Result(1, true, false, 5, 0, new (byte, int)[0], new (int, int, int)[0], new (byte, int)[0], new (int, int, int)[0]);
        var korean = Open(result).C;
        Assert.That((korean.NotClosable, korean.EscapeKey()), Is.EqualTo((false, true)));
        var global = Open(result, setup: c => c.IsGms2 = true).C;
        Assert.That((global.NotClosable, global.EscapeKey(), global.IsClosed, global.CloseAsked), Is.EqualTo((true, false, false, false)));
        global.Close();
        Assert.That(global.CloseAsked || global.IsClosed, Is.True, "the close button's way");
    }

    [Test]
    [GameData]
    public void ModesZeroOneAndThreeOpenTheWindowAndModeTwoOnlyStores()
    {
        Tables();
        var c = new DungeonRewardDialogController();
        _ = new UiHost(src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries).Item2, c, new UiModel(Tables()));
        Assert.That(c.OnPacket(Result(1, true, false, 5, 0, new (byte, int)[0], new (int, int, int)[0], new (byte, int)[0], new (int, int, int)[0])), Is.True);
        Assert.That(c.Type, Is.EqualTo(1));
        c.ResetState();
        Assert.That(c.OnPacket(Mode(1, w => { w.WriteInt(3); w.WriteInt(2); Info(w, new (byte, int)[] { (1, 5) }, new (int, int, int)[0]); })), Is.True);
        Assert.That((c.Type, c.Round, c.Stage), Is.EqualTo((2, 3, 2)));
        c.ResetState();
        Assert.That(c.OnPacket(Mode(2, w => Info(w, new (byte, int)[] { (1, 8) }, new (int, int, int)[0]))), Is.False);
        Assert.That(c.Type, Is.EqualTo(3));
        Assert.That(c.Main.GetMeso(), Is.EqualTo(8));
        c.ResetState();
        Assert.That(c.OnPacket(Mode(3, w => { w.WriteBool(false); Info(w, new (byte, int)[0], new (int, int, int)[0]); })), Is.True);
        Assert.That((c.Type, c.Win), Is.EqualTo((4, false)));
        c.ResetState();
        Assert.That(c.OnPacket(Mode(9)), Is.False);
        Assert.That(c.Type, Is.EqualTo(0));
        Assert.That((c.Win, c.Party, c.Room), Is.EqualTo((true, false, (DungeonRoomData)null)));
    }

    [Test]
    [GameData]
    public void ThePacketFindsItsRoomBeforeTheMovieLoads()
    {
        var room = RoomOf(r => r.GroupType > 0, "a dungeon room");
        var c = new DungeonRewardDialogController { PreloadTables = Tables() };
        Info0(out var none);
        Assert.That(c.OnPacket(Result((int)room.Id, true, false, 1, 0b0000_0010, none.a, none.b, none.a, none.b)), Is.True);
        Assert.That(c.Room?.Id, Is.EqualTo(room.Id));
        Assert.That(c.TipLine(2), Is.Not.Empty);
    }

    [Test]
    [GameData]
    public void TheResultFillsTheMesoAndExpTexts()
    {
        var room = RoomOf(r => r.GroupType > 0, "a dungeon room");
        var e = Open(Result((int)room.Id, true, false, 125, 0, new (byte, int)[] { (1, 12345), (2, 987) }, new (int, int, int)[0], new (byte, int)[0], new (int, int, int)[0]));
        Assert.That(Text(e, "m_mesoText"), Does.Contain("12").And.Contain("345"));
        Assert.That(Text(e, "m_expText"), Does.Contain("987"));
        Assert.That(Text(e, "m_charName"), Is.EqualTo("Tester"));
    }

    [Test]
    [GameData]
    public void TheClearTimeIsMinutesAndSeconds()
    {
        var room = RoomOf(r => r.GroupType > 0, "a dungeon room");
        var e = Open(Result((int)room.Id, true, false, 125, 0, new (byte, int)[0], new (int, int, int)[0], new (byte, int)[0], new (int, int, int)[0]));
        var time = e.Host.FindNamed("m_timeMovie", null);
        var text = Rt.ToString(e.Host.Get(e.Host.Child("textField", time), "text"));
        Assert.That(text, Is.EqualTo(ClientFormat.Format(Tables().Common(0x97e) ?? "", 125 / 60, 125 % 60)), "string 0x97e with minutes and seconds");
        Assert.That(text, Is.Not.Empty);
    }

    [Test]
    [GameData]
    public void TheTitleAndTheClearTimeNameFollowTheWin()
    {
        var room = RoomOf(r => r.GroupType > 0, "a dungeon room");
        Info0(out var none);
        foreach (bool win in new[] { true, false })
        {
            var e = Open(Result((int)room.Id, win, false, 90, 0, none.a, none.b, none.a, none.b));
            var title = e.Host.Child("m_name", e.Host.Child("m_title"));
            Assert.That(title, Is.Not.Null);
            string titleKey = win ? "s_dungeon_reward_title_success" : "s_dungeon_reward_title_fail";
            string want = Tables().Common(titleKey);
            Assert.That(want, Is.Not.Null.And.Not.Empty, titleKey);
            Assert.That(Plain(Rt.ToString(e.Host.Get(title, "htmlText"))), Does.Contain(Plain(want)), "title of a " + (win ? "win" : "loss"));
            // The clear time name goes through FUN_140cff310 (uidungeonrewarddialog.cpp:632,635): the texts the client picks exist.
            string nameKey = win ? "s_dungeon_reward_clear_time" : "s_dungeon_reward_fail_time";
            Assert.That(Tables().Common(nameKey), Is.Not.Null.And.Not.Empty, nameKey);
        }
    }

    [Test]
    [GameData]
    public void TheClearTimeNameIsTheHtmlTextOfTheTimeMoviesChildWhenItExists()
    {
        var room = RoomOf(r => r.GroupType > 0, "a dungeon room");
        Info0(out var none);
        var e = Open(Result((int)room.Id, true, false, 90, 0, none.a, none.b, none.a, none.b));
        var time = e.Host.Child("m_timeMovie", e.Host.Child("m_rewardAni") is { } ani ? e.Host.Child("m_rewardInfo", ani) : null);
        Assert.That(time, Is.Not.Null);
        // The movies of every data set have no m_clearTimeName in the time movie: the setter writes nothing (FUN_140cff310 returns when the find fails).
        Assert.That(e.Host.FindNamed("m_clearTimeName", (AsDisplayObject)time), Is.Null, "no such child in the shipped movie");
        Assert.That(e.C.SetClearTimeName(time, "x"), Is.False, "no child: nothing is set");
        Assert.That(e.C.SetClearTimeName(null, "x"), Is.False, "no time movie: nothing is set");
        // With the child present the text goes to its htmlText.
        var field = e.Host.RT.Construct(e.Host.RT.GetClass("flash.text.TextField"), Array.Empty<object>());
        e.Host.Set(field, "name", "m_clearTimeName");
        e.Host.Invoke(time, "addChild", field);
        Assert.That(e.C.SetClearTimeName(time, "Clear time"), Is.True);
        Assert.That(Plain(Rt.ToString(e.Host.Get(field, "htmlText"))), Is.EqualTo("Clear time"));
    }

    static string Plain(string html) => System.Text.RegularExpressions.Regex.Replace(html ?? "", "<[^>]*>", "").Trim();

    static object TextNode(Env e, object clip) => e.Host.Has(clip, "htmlText") ? clip : e.Host.Child("textField", clip);

    static string RewardFrame(Env e) =>
        Rt.ToString(e.Host.Get(e.Host.Child("m_rewardInfo", e.Host.Child("m_rewardAni")), "currentLabel"));

    [Test]
    [GameData]
    public void ARoundOfStageOneShowsTheMinigameFrameAndAnotherStageTheStageFrame()
    {
        Info0(out var none);
        var first = Open(Mode(1, w => { w.WriteInt(1); w.WriteInt(1); Info(w, none.a, none.b); }));
        Assert.That(first.C.Type, Is.EqualTo(2));
        Assert.That(RewardFrame(first), Is.EqualTo("_minigame"));
        var later = Open(Mode(1, w => { w.WriteInt(3); w.WriteInt(2); Info(w, none.a, none.b); }));
        Assert.That((later.C.Round, later.C.Stage), Is.EqualTo((3, 2)));
        Assert.That(RewardFrame(later), Is.EqualTo("_minigame_stage"));
    }

    static void ClassesUnder(AsDisplayObject d, List<string> into)
    {
        into.Add(d.Class?.Name ?? "");
        if (d is AsContainer c) foreach (var ch in c.Children) ClassesUnder(ch, into);
    }

    /// <summary>
    /// setRound(round, stages) builds one box per stage under m_clearStage.m_round, and each box's ImageTextField draws its number with
    /// massive_common_fontimage clips. That class is only in uimassiveevent, which the client has loaded beside the dialog
    /// (<see cref="DungeonRewardDialogController.Libraries"/>); without it createFont gives null and the boxes stay empty.
    /// </summary>
    [Test]
    [GameData]
    public void TheRoundBoxesDrawTheirNumbersWithTheMassiveEventImageFont()
    {
        Info0(out var none);
        var e = Open(Mode(1, w => { w.WriteInt(3); w.WriteInt(5); Info(w, none.a, none.b); }));
        Assert.That(RewardFrame(e), Is.EqualTo("_minigame_stage"));
        var info = e.Host.Child("m_rewardInfo", e.Host.Child("m_rewardAni"));
        var round = e.Host.Child("m_round", e.Host.Child("m_clearStage", info)) as AsContainer;
        Assert.That(round, Is.Not.Null, "setRound's row");
        var boxes = round.Children.Where(ch => e.Host.Has(ch, "num")).ToList();
        Assert.That(boxes.Select(b => ((AsMovieClip)b).currentLabel), Is.EqualTo(new[] { "deselect", "deselect", "select", "disable", "disable" }));
        foreach (var b in boxes)
        {
            var classes = new List<string>();
            ClassesUnder(b, classes);
            Assert.That(classes.Count(n => n == "massive_common_fontimage"), Is.EqualTo(1), "one digit clip in each box");
        }
        Assert.That(e.Player.RT.Missing.Keys, Has.None.Contains("massive_common_fontimage"));
        Assert.That(e.Player.RT.Errors, Has.None.Contains("ImageTextField"));
    }

    sealed class PaneRig
    {
        public MassiveEventController C;
        public UiHost H;
    }

    static PaneRig Pane()
    {
        var g = new PaneRig { C = new MassiveEventController() };
        var (rt, p) = src.Open(g.C.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1920; p.StageH = 1080;
        g.H = new UiHost(p, g.C, new UiModel(Tables()));
        Assert.That(g.H.Load(), Is.True, g.C.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        g.C.Layout(1920, 1080);
        return g;
    }

    static bool PaneShown(PaneRig g) => Rt.ToBoolean(g.H.Get(g.H.Entity, "visible"));

    /// <summary>
    /// OnLoadComplete (:334-335): the massive event pane that shows a stage (its own rounds row) is hidden while the result window is
    /// open; vfunc_67 (:339-342) shows it again at the close while it still has a stage, and runs its HidePanel.
    /// </summary>
    [Test]
    [GameData]
    public void TheMassiveEventPaneWithAStageIsHiddenWhileTheWindowIsOpenAndShownAtItsClose()
    {
        Info0(out var none);
        Tables();
        var pane = Pane();
        pane.C.SetStage(5, 5, 0, 0);
        Assert.That((pane.C.StageShown, PaneShown(pane)), Is.EqualTo((true, true)));
        var e = Open(Mode(1, w => { w.WriteInt(5); w.WriteInt(5); Info(w, none.a, none.b); }), setup: c => c.MassiveEvent = () => pane.C);
        Assert.That(PaneShown(pane), Is.False, "hidden while the result window is open");
        Assert.That(e.C.RestoreMassiveEvent, Is.True);
        e.C.Close();
        Assert.That(PaneShown(pane), Is.True, "shown again at the close");
        Assert.That(e.C.RestoreMassiveEvent, Is.False);
    }

    /// <summary>vfunc_67 ends with CQuestManager::MarkField180 (uidungeonrewarddialog.cpp:342): the result window's close marks the dungeon
    /// clear once, and an open window has not marked it.</summary>
    [Test]
    [GameData]
    public void TheCloseOfTheResultWindowMarksTheDungeonClear()
    {
        Info0(out var none);
        Tables();
        var mark = new DungeonClearMark();
        var e = Open(Mode(1, w => { w.WriteInt(5); w.WriteInt(5); Info(w, none.a, none.b); }), setup: c => c.MarkDungeonClear = mark.Mark);
        Assert.That(mark.Marked, Is.False, "open");
        e.C.Close();
        Assert.That(mark.Marked, Is.True, "closed");
        mark.ClearAtFieldFadeIn();
        Assert.That(mark.Marked, Is.False);
    }

    /// <summary>
    /// A field move with the result open: UISceneGamePlay::vfunc_56 clears the stage, then closes the dialogs, so vfunc_67 finds no stage
    /// and leaves the pane hidden; the pane's unload and reload at the move (FUN_141adad20, FUN_141ada6f0, vfunc_43) shows it again.
    /// </summary>
    [Test]
    [GameData]
    public void AFieldMoveWithTheWindowOpenDoesNotLeaveTheMassiveEventPaneHidden()
    {
        Info0(out var none);
        Tables();
        var pane = Pane();
        pane.C.SetStage(5, 5, 0, 0);
        var e = Open(Mode(1, w => { w.WriteInt(5); w.WriteInt(5); Info(w, none.a, none.b); }), setup: c => c.MassiveEvent = () => pane.C);
        Assert.That(PaneShown(pane), Is.False);
        pane.C.ClearStage();
        e.C.CloseAtSceneLeave();
        Assert.That(PaneShown(pane), Is.False, "the close finds no stage and does not restore it (vfunc_67)");
        pane.C.FieldReloaded();
        Assert.That(PaneShown(pane), Is.True, "the reloaded pane is shown");
    }

    [Test]
    [GameData]
    public void TheMassiveEventPaneWithoutAStageIsLeftAlone()
    {
        Info0(out var none);
        Tables();
        var pane = Pane();
        Assert.That(pane.C.StageShown, Is.False);
        var e = Open(Mode(1, w => { w.WriteInt(1); w.WriteInt(1); Info(w, none.a, none.b); }), setup: c => c.MassiveEvent = () => pane.C);
        Assert.That(PaneShown(pane), Is.True);
        Assert.That(e.C.RestoreMassiveEvent, Is.False);
    }

    [Test]
    [GameData]
    public void TheMinigameEndShowsTheMinigameFrameWithTheWin()
    {
        Info0(out var none);
        foreach (bool win in new[] { true, false })
        {
            var e = Open(Mode(3, w => { w.WriteBool(win); Info(w, new (byte, int)[] { (1, 70) }, none.b); }));
            Assert.That((e.C.Type, e.C.Win), Is.EqualTo((4, win)));
            Assert.That(RewardFrame(e), Is.EqualTo("_minigame"));
            Assert.That(Text(e, "m_mesoText"), Does.Contain("70"));
        }
    }

    [Test]
    [GameData]
    public void TipLineOneNeedsTheRoomAndFallsThroughToLineTwoWithout()
    {
        var room = RoomOf(r => r.GroupType > 0 && r.RewardRoomId != 0, "a room with a reward room");
        Info0(out var none);
        string C(string key) => Tables().Common(key) ?? "";
        var without = new DungeonRewardDialogController { PreloadTables = Tables() };
        Assert.That(without.Room, Is.Null);
        Assert.That(without.TipLine(1), Is.EqualTo(without.TipLine(2)));
        Assert.That(without.TipLine(1), Is.EqualTo(C("s_dungeon_reward_bonus_event")));
        var book = new DungeonRecordBook { ServerTime = () => 1_000_000, Rooms = Tables().DungeonRooms };
        var with = new DungeonRewardDialogController { PreloadTables = Tables(), Records = book };
        with.OnPacket(Result((int)room.Id, true, false, 1, 0b10, none.a, none.b, none.a, none.b));
        Assert.That(with.Room?.Id, Is.EqualTo(room.Id));
        string expect = ClientFormat.Format(C("s_dungeon_reward_dungeon_reward_count"),
            book.WeeklyRewardCountText(room.RewardRoomId, C("s_dungeonRoom_event_reward_count")));
        Assert.That(with.TipLine(1), Is.EqualTo(expect));
        Assert.That(with.Tip, Is.EqualTo(expect), "bit 1 of the packet adds the line");
    }

    [Test]
    [GameData]
    public void EveryTextKeyTheDungeonDialogsReadResolvesOnTheData()
    {
        var t = Tables();
        var keys = new List<string>
        {
            "s_dungeon_reward_title_success", "s_dungeon_reward_title_fail", "s_dungeon_reward_clear_time", "s_dungeon_reward_fail_time",
            "s_dungeon_reward_bonus_event", "s_dungeon_reward_dungeon_reward_count", "s_dungeon_reward_mission_rank", "s_dungeon_reward_dungeon_helper",
            "s_dungeon_reward_dungeon_helper_event", "s_dungeon_reward_mentor", "s_dungeon_reward_mentee", "s_dungeon_reward_mentee_party_gift",
            "s_dungeon_reward_united_weekly", "s_dungeonRoom_event_reward_count", "s_format_exp", "s_dungeonLobby_title", "s_dungeonLobby_subTitle",
        };
        var missing = keys.Where(k => string.IsNullOrEmpty(t.Common(k))).ToList();
        Assert.That(missing, Is.Empty, "keys without a text: " + string.Join(", ", missing));
        Assert.That(t.Common(0x97e), Is.Not.Empty, "string 0x97e (the clear time)");
    }

    [Test]
    [GameData]
    public void EveryRoomGroupTheLobbyNamesHasAGroupName()
    {
        var t = Tables();
        var groups = t.DungeonRooms.RoomList.Select(r => r.GroupType).Distinct().Where(g => g > 0).OrderBy(g => g).ToList();
        if (groups.Count == 0) Assert.Ignore("the data has no dungeon room table");
        var bad = groups.Where(g => g >= AchieveController.DungeonGroupKeys.Length || string.IsNullOrEmpty(t.Common("s_enum_dungeon_group_" + AchieveController.DungeonGroupKeys[g]))).ToList();
        Assert.That(bad, Is.Empty, "group types without a name: " + string.Join(", ", bad));
    }

    [Test]
    [GameData]
    public void TheScenesLeaveClosesAnOpenWindowOnce()
    {
        var room = RoomOf(r => r.GroupType > 0, "a dungeon room");
        Info0(out var none);
        var e = Open(Result((int)room.Id, true, false, 1, 0, none.a, none.b, none.a, none.b));
        Assert.That(e.C.IsClosed, Is.False);
        Assert.That(e.C.KeptAtSceneLeave, Is.False, "only the DPS dialog sets flag 2");
        Assert.That(e.C.CloseAtSceneLeave(), Is.True);
        for (int i = 0; i < 200 && !e.C.IsClosed; i++) e.Player.Tick();
        Assert.That(e.C.IsClosed, Is.True);
        Assert.That(e.Sent, Is.Empty, "vfunc_68 sends nothing (RequestClose is the button's)");
        Assert.That(e.C.CloseAtSceneLeave(), Is.False, "a closed dialog is skipped");
        Assert.That(new DungeonRewardDialogController().CloseAtSceneLeave(), Is.False, "never opened");
    }

    [Test]
    [GameData]
    public void ThePartyLeaveButtonIsShownOnlyForAPartyResult()
    {
        var room = RoomOf(r => r.GroupType > 0, "a dungeon room");
        Info0(out var none);
        var solo = Open(Result((int)room.Id, true, false, 1, 0, none.a, none.b, none.a, none.b));
        Assert.That(Visible(solo, "m_partyLeaveButton"), Is.False);
        var party = Open(Result((int)room.Id, true, true, 1, 0, none.a, none.b, none.a, none.b));
        Assert.That(Visible(party, "m_partyLeaveButton"), Is.True);
    }

    static void Info0(out ((byte, int)[] a, (int, int, int)[] b) none) => none = (new (byte, int)[0], new (int, int, int)[0]);

    [Test]
    [GameData]
    public void TheGuildBlockShowsOnlyForAGuildRaid()
    {
        Info0(out var none);
        var guild = RoomOf(r => r.GroupType == DungeonRewardDialogController.GuildRaidGroup, "a guild raid room");
        var g = Open(Result((int)guild.Id, true, false, 1, 0, new (byte, int)[] { (4, 77), (5, 66) }, none.b, none.a, none.b));
        Assert.That(Visible(g, "m_rewardGuild"), Is.True);
        Assert.That(Text(g, "m_guildFund"), Is.EqualTo("77"));
        Assert.That(Text(g, "m_guildExp"), Is.EqualTo("66"));
        var big = Open(Result((int)guild.Id, true, false, 1, 0, new (byte, int)[] { (4, 1234567), (5, 76543) }, none.b, none.a, none.b));
        Assert.That(Text(big, "m_guildFund"), Is.EqualTo(NumberText.Group("1234567")), "FUN_1409eb450: digits grouped");
        Assert.That(Text(big, "m_guildFund"), Is.Not.EqualTo("1234567"));
        Assert.That(Text(big, "m_guildExp"), Is.EqualTo(NumberText.Group("76543")));
        var other = RoomOf(r => r.GroupType > 0 && r.GroupType != DungeonRewardDialogController.GuildRaidGroup, "another room");
        var o = Open(Result((int)other.Id, true, false, 1, 0, none.a, none.b, none.a, none.b));
        Assert.That(Visible(o, "m_rewardGuild"), Is.False);
    }

    [Test]
    [GameData]
    public void TheBonusJoinsTheTotalsAfterTheTwoTimers()
    {
        var room = RoomOf(r => r.GroupType > 0, "a dungeon room");
        Info0(out var none);
        var e = Open(Result((int)room.Id, true, false, 1, 0, new (byte, int)[] { (1, 100), (2, 10) }, none.b, new (byte, int)[] { (1, 50), (2, 5) }, none.b));
        string before = Text(e, "m_mesoText");
        Assert.That(before, Does.Contain("100"));
        e.C.Tick();
        e.Now += DungeonRewardDialogController.BonusDelayMs - 1;
        e.C.Tick();
        Assert.That(Text(e, "m_mesoText"), Is.EqualTo(before), "the first timer has not run out");
        e.Now += 1;
        e.C.Tick();                                                       // the first timer starts the second
        e.Now += DungeonRewardDialogController.TotalsDelayMs - 1;
        e.C.Tick();
        Assert.That(Text(e, "m_mesoText"), Is.EqualTo(before), "the second timer has not run out");
        e.Now += 1;
        e.C.Tick();
        Assert.That(Text(e, "m_mesoText"), Does.Contain("150"));
        Assert.That(Text(e, "m_expText"), Does.Contain("15"));
        Assert.That(Visible(e, "m_mesoEffect"), Is.True);
    }

    /// <summary>vfunc_72 (@0x140e21bd0, :349-351): when the first timer runs out the massive event pane takes panel 3 (no text, 1000 ms),
    /// 500 ms after the result and 1000 ms before the totals; a result without a bonus never sets it.</summary>
    [Test]
    [GameData]
    public void TheBonusRevealSetsMassiveEventPanel3BeforeTheTotals()
    {
        var room = RoomOf(r => r.GroupType > 0, "a dungeon room");
        Info0(out var none);
        var pane = Pane();
        int Sub() => (int)Rt.ToNumber(pane.H.Get(pane.H.Entity, "m_subType"));
        int Ms() => (int)Rt.ToNumber(pane.H.Get(pane.H.Entity, "m_duration"));
        var e = Open(Result((int)room.Id, true, false, 1, 0, new (byte, int)[] { (1, 100), (2, 10) }, none.b, new (byte, int)[] { (1, 50), (2, 5) }, none.b),
            setup: c => c.MassiveEvent = () => pane.C);
        string before = Text(e, "m_mesoText");
        e.C.Tick();
        e.Now += DungeonRewardDialogController.BonusDelayMs - 1;
        e.C.Tick();
        Assert.That(Sub(), Is.Not.EqualTo(DungeonRewardDialogController.BonusPanel), "the first timer has not run out");
        e.Now += 1;
        e.C.Tick();
        Assert.That((Sub(), Ms()), Is.EqualTo((3, DungeonRewardDialogController.TotalsDelayMs)), "panel 3 at +500 ms");
        Assert.That(Text(e, "m_mesoText"), Is.EqualTo(before), "the totals come with the second timer");
        e.Now += DungeonRewardDialogController.TotalsDelayMs;
        e.C.Tick();
        Assert.That(Text(e, "m_mesoText"), Does.Contain("150"), "the totals at +1500 ms");

        var plain = Pane();
        var f = Open(Result((int)room.Id, true, false, 1, 0, new (byte, int)[] { (1, 100) }, none.b, none.a, none.b), setup: c => c.MassiveEvent = () => plain.C);
        for (int i = 0; i < 4; i++) { f.Now += 600; f.C.Tick(); }
        Assert.That(Rt.ToNumber(plain.H.Get(plain.H.Entity, "m_subType")), Is.Not.EqualTo(3), "no bonus: no panel");
    }

    [Test]
    [GameData]
    public void AResultWithoutABonusStartsNoTimer()
    {
        var room = RoomOf(r => r.GroupType > 0, "a dungeon room");
        Info0(out var none);
        var e = Open(Result((int)room.Id, true, false, 1, 0, new (byte, int)[] { (1, 100) }, none.b, none.a, none.b));
        string before = Text(e, "m_mesoText");
        e.Now += 10_000;
        e.C.Tick(); e.C.Tick();
        Assert.That(Text(e, "m_mesoText"), Is.EqualTo(before));
        Assert.That(Visible(e, "m_mesoEffect"), Is.False);
    }

    [Test]
    [GameData]
    public void TheBagHoldsTheMainItemsAndTheBonusItemsJoinAfterTheTimers()
    {
        var room = RoomOf(r => r.GroupType > 0, "a dungeon room");
        int id = AnItemId();
        Info0(out var none);
        var e = Open(Result((int)room.Id, true, false, 1, 0, none.a, new[] { (id, 2, 1) }, none.a, new[] { (id, 1, 1), (id, 3, 1) }));
        Assert.That(e.C.GetBagSlotBindings(DungeonRewardDialogController.BagId).Count(), Is.EqualTo(1));
        e.Now += DungeonRewardDialogController.BonusDelayMs; e.C.Tick();
        e.Now += DungeonRewardDialogController.TotalsDelayMs; e.C.Tick();
        Assert.That(e.C.GetBagSlotBindings(DungeonRewardDialogController.BagId).Count(), Is.EqualTo(3));
        e.C.Close();
        Assert.That(e.C.GetBagSlotBindings(DungeonRewardDialogController.BagId).Count(), Is.EqualTo(0));
        Assert.That(e.Model.ItemSlots.Keys.Any(k => k.StartsWith(DungeonRewardDialogController.BagId)), Is.False);
    }

    [Test]
    [GameData]
    public void TheCloseSendsOnlyForARoomThatLeavesAfterTheReward()
    {
        Info0(out var none);
        var leaves = RoomOf(r => r.GroupType > 0 && r.IsLeaveAfterCloseReward, "a room that leaves after the reward");
        var e = Open(Result((int)leaves.Id, true, false, 1, 0, none.a, none.b, none.a, none.b));
        e.C.OnCloseButton();
        Assert.That(e.Sent.Select(p => p.GetType()), Is.EqualTo(new[] { typeof(DungeonRewardCloseRequest) }));
        var stays = RoomOf(r => r.GroupType > 0 && !r.IsLeaveAfterCloseReward, "a room that stays");
        var s = Open(Result((int)stays.Id, true, false, 1, 0, none.a, none.b, none.a, none.b));
        s.C.OnCloseButton();
        Assert.That(s.Sent, Is.Empty, "the movie's close runs, nothing is sent");
    }

    [Test]
    [GameData]
    public void ThePartyLeaveSendsThePartyLeaveThenTheClose()
    {
        Info0(out var none);
        var room = RoomOf(r => r.GroupType > 0, "a dungeon room");
        var e = Open(Result((int)room.Id, true, true, 1, 0, none.a, none.b, none.a, none.b));
        e.C.OnPartyLeaveButton();
        Assert.That(e.Sent.Select(p => p.GetType()), Is.EqualTo(new[] { typeof(PartyLeaveRequest), typeof(DungeonRewardCloseRequest) }));
        var solo = Open(Result((int)room.Id, true, false, 1, 0, none.a, none.b, none.a, none.b));
        solo.C.OnPartyLeaveButton();
        Assert.That(solo.Sent, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheTipHasALinePerSetFlagAndNothingForFlagZero()
    {
        Info0(out var none);
        var room = RoomOf(r => r.GroupType > 0, "a dungeon room");
        var none0 = Open(Result((int)room.Id, true, false, 1, 0b0000_0001, none.a, none.b, none.a, none.b), load: false);
        Assert.That(none0.C.Tip, Is.EqualTo(""));
        var two = Open(Result((int)room.Id, true, false, 1, 0b0000_1100, none.a, none.b, none.a, none.b), load: false);
        Assert.That(two.C.Tip.Split('\n').Length, Is.EqualTo(2));
        Assert.That(two.C.Tip, Is.EqualTo(two.C.TipLine(2) + "\n" + two.C.TipLine(3)));
        Assert.That(two.C.TipLine(10), Is.EqualTo(""));
    }

    [Test]
    [GameData]
    public void TheCloseButtonOfARoomThatLeavesAfterTheRewardIsRelabeled()
    {
        Info0(out var none);
        var leaves = RoomOf(r => r.GroupType > 0 && r.IsLeaveAfterCloseReward, "a room that leaves after the reward");
        var stays = RoomOf(r => r.GroupType > 0 && !r.IsLeaveAfterCloseReward, "a room that stays");
        string Label(DungeonRoomData r)
        {
            var e = Open(Result((int)r.Id, true, false, 1, 0, none.a, none.b, none.a, none.b));
            return Rt.ToString(e.Host.Get(e.Host.FindNamed("m_closeButton", null), "label"));
        }
        Assert.That(Label(leaves), Is.Not.EqualTo(Label(stays)));
    }

    [Test]
    [GameData]
    public void TheWeeklyRewardCountTextIsEmptyWithoutARecordAndCountsWithOne()
    {
        var room = RoomOf(r => r.GroupType > 0 && r.RewardCount > 0 && r.UnionRewardId == 0, "a weekly reward room");
        var book = new DungeonRecordBook { ServerTime = () => 1_000_000, Rooms = Tables().DungeonRooms };
        Assert.That(book.WeeklyRewardCountText(room.Id, "{0}/{1}"), Is.EqualTo(""));
        book.Apply(new RoomDungeonReply(RoomDungeonKind.AddRecord, 6, Array.Empty<DungeonRoomRecord>(),
            new DungeonRoomRecord(room.Id, 0, 0, 0, 0, 0, 0, 0, 0, -1, 0, -1, 0) { Key = room.Id }, 0, 0, 0,
            Array.Empty<ClosingPhotoEntry>(), 0, 0, Array.Empty<DungeonRankRewardEntry>(), null, 0, 0));
        Assert.That(book.WeeklyRewardCountText(room.Id, "{0}/{1}"), Does.Contain(" / "));
    }

    // ---- the character's render target (GitHub issue #53) ----

    /// <summary>FUN_140e226b0's minigame end (mode 3): the win flag and an empty reward.</summary>
    static DungeonRewardPacket MinigameEnd(bool win) => Mode(3, w => { w.WriteBool(win); Info(w, new (byte, int)[0], new (int, int, int)[0]); });

    /// <summary>The DungeonAvatar's m_characterInfo.m_renderTarget, the clip the movie's loader goes into (Common.loadRenderTarget).</summary>
    static object RenderTarget(Env e)
    {
        var info = e.Host.Child("m_characterInfo", e.Host.Child("m_rewardAvatar"));
        Assert.That(info, Is.Not.Null, "m_rewardAvatar.m_characterInfo");
        var target = e.Host.Child("m_renderTarget", info);
        Assert.That(target, Is.Not.Null, "m_characterInfo.m_renderTarget");
        return target;
    }

    static int AvatarUrls(Env e, List<string> urls) =>
        urls.Count(u => System.Text.RegularExpressions.Regex.IsMatch(u, $@"^img://{e.Host.Id}:avatar/[1-9]\d*/[1-9]\d*$"));

    /// <summary>OnLoadComplete's CreateAvatar (@0x140e25420) and the shown window's LoadRenderTarget (@0x140e25540, vfunc_17): m_rewardAvatar
    /// asks for its "avatar" render target once and the loader sits in its render target clip, for the result and for the minigame end.</summary>
    [Test, GameData]
    public void TheOpenedWindowLoadsTheAvatarRenderTarget()
    {
        var room = RoomOf(r => r.GroupType > 0, "a dungeon room");
        Info0(out var none);
        foreach (var packet in new[] { MinigameEnd(true), MinigameEnd(false), Result((int)room.Id, true, false, 1, 0, none.a, none.b, none.a, none.b) })
        {
            var urls = new List<string>();
            var e = Open(packet, player: p => p.ImageSize = url => { urls.Add(url); return url.Contains(":avatar/") ? (10, 10) : null; });
            TestContext.WriteLine($"mode {packet.Mode}: {string.Join(", ", urls)}");
            Assert.That(AvatarUrls(e, urls), Is.EqualTo(1), "mode " + packet.Mode + ": one avatar render target");
            Assert.That(Rt.ToNumber(e.Host.Get(RenderTarget(e), "numChildren")), Is.EqualTo(1), "mode " + packet.Mode + ": the loader in m_renderTarget");
        }
    }

    /// <summary>The avatar is a copy of the local player facing as the field's copy does (FUN_1418b9e40: 270), made only with a local player.</summary>
    [Test, GameData]
    public void TheAvatarIsMadeOnlyWithALocalPlayer()
    {
        var e = Open(MinigameEnd(true));
        Assert.That(e.C.Avatar, Is.Not.Null);
        Assert.That(e.C.Avatar.Angle, Is.EqualTo((0f, 0f, AvatarControl.PlayerStartZ)));
        var urls = new List<string>();
        var none = Open(MinigameEnd(true), setup: c => c.HasLocalPlayer = () => false,
            player: p => p.ImageSize = url => { urls.Add(url); return url.Contains(":avatar/") ? (10, 10) : null; });
        Assert.That(none.C.Avatar, Is.Null);
        Assert.That(AvatarUrls(none, urls), Is.EqualTo(1), "the movie still loads; the host has no avatar to draw");
    }

    /// <summary>vfunc_26's ResetState (@0x140e25610): the avatar dropped and m_rewardAvatar's unloadRenderTarget, so the host frees its view.</summary>
    [Test, GameData]
    public void TheCloseDropsTheAvatarAndUnloadsTheRenderTarget()
    {
        var e = Open(MinigameEnd(true), player: p => p.ImageSize = url => url.Contains(":avatar/") ? (10, 10) : null);
        var target = RenderTarget(e);
        Assert.That(Rt.ToNumber(e.Host.Get(target, "numChildren")), Is.EqualTo(1));
        e.C.Close();
        Assert.That(e.C.Avatar, Is.Null);
        Assert.That(e.C.AvatarLoaded, Is.False);
        Assert.That(Rt.ToNumber(e.Host.Get(target, "numChildren")), Is.EqualTo(0), "Common.unloadLoader took the loader out");
    }

    /// <summary>vfunc_25 (@0x140e21dc0) for types 1 and 4: a loss plays the DungeonRewardFailEmotions entry GetRandomRange picks, once per
    /// render image; a win (the weapon stance) and a round (type 2) play no emotion.</summary>
    [Test, GameData]
    public void ALostMinigameEndPlaysOneOfTheFailEmotionsOnce()
    {
        var list = Tables().DungeonRewardFailEmotions;
        Assert.That(list, Is.Not.Empty, "Constants DungeonRewardFailEmotions");
        Ms2.Ui.Skills.SkillData Played(DungeonRewardPacket packet, int pick, out int calls)
        {
            Ms2.Ui.Skills.SkillData row = null;
            int n = 0;
            var e = Open(packet, setup: c => { c.RandomRange = max => { Assert.That(max, Is.EqualTo(list.Count)); return pick; }; c.PlayEmotion = r => { row = r; n++; }; });
            e.C.AvatarReady();
            e.C.AvatarReady();
            calls = n;
            return row;
        }
        for (int i = 0; i < list.Count; i++)
        {
            var row = Played(MinigameEnd(false), i, out int calls);
            Assert.That(row?.Id, Is.EqualTo((uint)list[i]), "pick " + i);
            Assert.That(calls, Is.EqualTo(1), "once per render image");
        }
        Assert.That(Played(MinigameEnd(true), 0, out _), Is.Null, "a win plays no emotion");
        Assert.That(Played(Mode(1, w => { w.WriteInt(1); w.WriteInt(2); Info(w, new (byte, int)[0], new (int, int, int)[0]); }), 0, out _), Is.Null, "a round");
    }

    /// <summary>vfunc_25 (@0x140e21dc0, :369-370) for types 1 and 4: a win takes the weapon-stance pose FUN_1418bc790(14, 85) once per render
    /// image and no fail emotion; a loss and a round (type 2) take no win pose.</summary>
    [Test, GameData]
    public void AWonResultAndMinigameEndTakeTheWinPoseOnce()
    {
        var room = RoomOf(r => r.GroupType > 0, "a dungeon room");
        Info0(out var none);
        (int poses, int emotions) Played(DungeonRewardPacket packet)
        {
            int poses = 0, emotions = 0;
            var e = Open(packet, setup: c => { c.PlayWinPose = () => poses++; c.PlayEmotion = _ => emotions++; });
            e.C.AvatarReady();
            e.C.AvatarReady();
            return (poses, emotions);
        }
        Assert.That(Played(MinigameEnd(true)), Is.EqualTo((1, 0)), "a won minigame end");
        Assert.That(Played(Result((int)room.Id, true, false, 1, 0, none.a, none.b, none.a, none.b)), Is.EqualTo((1, 0)), "a won result");
        Assert.That(Played(MinigameEnd(false)).poses, Is.EqualTo(0), "a lost minigame end");
        Assert.That(Played(Result((int)room.Id, false, false, 1, 0, none.a, none.b, none.a, none.b)).poses, Is.EqualTo(0), "a lost result");
        Assert.That(Played(Mode(1, w => { w.WriteInt(1); w.WriteInt(2); Info(w, new (byte, int)[0], new (int, int, int)[0]); })).poses, Is.EqualTo(0), "a round");
    }

    /// <summary>Constants DungeonRewardFailEmotions (clientconstants.h:833, constantsblocks.cpp:1567): each entry is an emotion skill.</summary>
    [Test, GameData]
    public void TheFailEmotionsAreEmotionSkills()
    {
        var list = Tables().DungeonRewardFailEmotions;
        Assert.That(list, Is.Not.Empty);
        foreach (int id in list)
            Assert.That(Tables().Skills.GetSkillData((uint)id)?.IsEmotion, Is.True, id.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>OnRewardPacket (uidungeonrewarddialog.cpp:577): a won result plays the win sound once; a lost result, a round and the minigame end play none.</summary>
    [Test, GameData]
    public void AWonResultPlaysTheWinSoundOnce()
    {
        var room = RoomOf(r => r.GroupType > 0, "a dungeon room");
        Info0(out var none);
        var sounds = new List<string>();
        var won = new DungeonRewardDialogController { PreloadTables = Tables(), SystemSound = sounds.Add };
        Assert.That(won.OnPacket(Result((int)room.Id, true, false, 1, 0, none.a, none.b, none.a, none.b)), Is.True);
        Assert.That(sounds, Is.EqualTo(new[] { DungeonRewardDialogController.WinSound }));
        Assert.That(DungeonRewardDialogController.WinSound, Is.EqualTo("BattleField_Win"));
        sounds.Clear();
        new DungeonRewardDialogController { PreloadTables = Tables(), SystemSound = sounds.Add }
            .OnPacket(Result((int)room.Id, false, false, 1, 0, none.a, none.b, none.a, none.b));
        Assert.That(sounds, Is.Empty, "a lost result");
        new DungeonRewardDialogController { PreloadTables = Tables(), SystemSound = sounds.Add }.OnPacket(MinigameEnd(true));
        new DungeonRewardDialogController { PreloadTables = Tables(), SystemSound = sounds.Add }
            .OnPacket(Mode(1, w => { w.WriteInt(1); w.WriteInt(2); Info(w, none.a, none.b); }));
        Assert.That(sounds, Is.Empty, "the minigame end and a round are other modes");
    }

    /// <summary>Every dungeon room of the data: its won result plays the win sound, and the sound key is a row of the system sound table with a sound.</summary>
    [Test, GameData]
    public void EveryRoomsWonResultPlaysAWinSoundTheSystemTableHas()
    {
        var list = Tables().DungeonRooms.RoomList;
        if (list.Count == 0) Assert.Ignore("the data has no dungeon room table");
        var table = Ms2.Audio.SystemSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/systemsound.xml")));
        Assert.That(table.Rows.TryGetValue(DungeonRewardDialogController.WinSound, out var row), Is.True, "systemSound.xml has the key");
        Assert.That(row.SoundName(0, 1, false), Is.Not.Empty);
        Info0(out var none);
        int played = 0;
        foreach (var room in list)
        {
            var sounds = new List<string>();
            var c = new DungeonRewardDialogController { PreloadTables = Tables(), SystemSound = sounds.Add };
            c.OnPacket(Result((int)room.Id, true, false, 1, 0, none.a, none.b, none.a, none.b));
            Assert.That(sounds, Is.EqualTo(new[] { DungeonRewardDialogController.WinSound }), "room " + room.Id);
            played++;
        }
        TestContext.WriteLine($"dungeon rooms with a won result sound: {played}");
    }
}
