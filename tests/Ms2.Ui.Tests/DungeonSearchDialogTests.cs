using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The finder's old window UIDungeonSearchDialog (0x4f1c, uidungeonsearchdialog.cpp) on its movie (needs MS2_DATA): the pages'
/// titles and buttons, the start rules, the packets it sends, the sub panel and the two packet handlers. No test asserts a
/// language-specific string.</summary>
[DataFixture]
public class DungeonSearchDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    const long Now = 1_000_000;

    static GameTables Tables()
    {
        var d = DataSets.Dir();
        packs ??= new PackSet(d);
        src ??= new MovieSource(k => packs.FindByFileName("Resource/Gfx", k + ".gfx") is { } e ? packs.Read("Resource/Gfx", e) : null);
        return tables ??= GameTables.Shared(packs, "en");
    }

    static byte[] Bytes(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    sealed class Env
    {
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<(string Text, int Kind)> Chat = new();
        public readonly List<(int Page, uint[] Offered, uint[] Picked)> Selects = new();
        public readonly List<int> Groups = new();
        public int PartySearchToggles;
        public PartyBook Book = new();
        public DungeonRecordBook Records;
        public DungeonSearchRooms Rooms = new();
        public DungeonSearchController C;
        public UiHost Host;
        public UiModel Model;
        public Player P;
    }

    static RoomDungeonReply Wire(Action<BinaryWriter> body)
    {
        var ms = new MemoryStream();
        body(new BinaryWriter(ms));
        return RoomDungeonReply.Read(new ByteReader(ms.ToArray()), ProtocolProfile.Kms2525);
    }

    /// <summary>The weekly record (room 0x3ee) with <paramref name="weekly"/> united clears, not yet expired.</summary>
    static void SetWeekly(DungeonRecordBook book, int weekly)
    {
        var r = new DungeonRoomRecord(DungeonUnitedReward.WeeklyRecordRoom, Now + 100000, (byte)weekly, 0, Now + 100000, 0, 0, 0, 0, -1, 0, -1, 0)
        { Key = DungeonUnitedReward.WeeklyRecordRoom };
        book.Apply(Wire(w => { w.Write((byte)6); w.Write(r.RoomId); w.Write(r.UnionCooldown); w.Write(r.UnionClears); w.Write(r.UnionSubClears); w.Write(r.UnionSubCooldown);
            w.Write(r.ExtraSubClears); w.Write(r.ExtraClears); w.Write(r.ClearTime); w.Write(r.TotalClears); w.Write(r.LifetimeRecord);
            w.Write(r.Cooldown); w.Write(r.CurrentRecord); w.Write(r.Flags); }));
    }

    static Env Make(ushort level = 90, Func<int, bool> features = null, int weekly = 0, bool player = true, PartyBook book = null, bool load = true)
    {
        var t = Tables();
        var e = new Env();
        if (book != null) e.Book = book;
        e.Records = new DungeonRecordBook { ServerTime = () => Now, CharacterId = () => 77, Rooms = t.DungeonRooms };
        SetWeekly(e.Records, weekly);
        var env = new DungeonRewardEnv
        {
            Records = e.Records,
            LocalLevel = () => level,
            ServerTime = () => Now,
            Send = e.Sent.Add,
            ShowBox = e.Boxes.Add,
            ChatLine = (text, kind) => e.Chat.Add((text, kind)),
        };
        e.C = new DungeonSearchController(e.Book, env, e.Rooms)
        {
            LocalPlayer = () => player ? (level, 0u) : null,
            SelfCharacterId = () => 1,
            OpenSelect = (n, offered, picked) => e.Selects.Add((n, offered.ToArray(), picked.ToArray())),
            OpenRoomGroup = e.Groups.Add,
            TogglePartySearch = () => e.PartySearchToggles++,
        };
        if (!load) return e;
        var (rt, p) = src.Open(e.C.Movie, r => r.Budget = 20_000_000, e.C.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        e.P = p;
        e.Model = new UiModel(t);
        if (features != null) for (int f = 0; f < 0x200; f++) if (features(f)) e.Model.Features.Add(f);
        e.Host = new UiHost(p, e.C, e.Model);
        Assert.That(e.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 5; i++) p.Tick();
        return e;
    }

    static PartyBook SearchingBook(int bits)
    {
        var book = new PartyBook();
        book.Apply(new PartyDungeonMatchRegister(1, true, false, bits), 1, true);
        return book;
    }

    static object Page(Env e, int n) => e.Host.Child("m_mainPage" + (n - 1));
    static bool Visible(Env e, object o) => Rt.ToBoolean(e.Host.Get(o, "visible"));
    static bool Enabled(Env e, object o) => Rt.ToBoolean(e.Host.Get(o, "enabled"));
    static object In(Env e, int page, string name) => e.Host.Child(name, Page(e, page));
    static string Title(Env e, int page) => Rt.ToString(e.Host.Get(In(e, page, "m_title"), "htmlText"));
    static string Common(string key) => Tables().Common(key) ?? "";

    static void Click(Env e, object target)
    {
        e.Host.Invoke(target, "dispatchEvent", e.Host.RT.Construct(e.Host.RT.GetClass("flash.events.Event"), new object[] { "buttonClick" }));
        for (int i = 0; i < 3; i++) e.P.Tick();
    }

    // ---- the ids and the packets ----

    [Test]
    public void TheDialogIsUiId4f1cAndTheSubButtonMapsAreTheClients()
    {
        Assert.That(DungeonSearchController.UiId, Is.EqualTo(0x4f1c));
        Assert.That(DungeonSearchController.UiId, Is.EqualTo(DungeonControlCenterController.SearchDialogUiId));
        Assert.That(DungeonSearchController.ResetChatKind, Is.EqualTo(0x14));
        Assert.That(Enumerable.Range(0, 12).Select(DungeonSearchController.GroupOfSubButton), Is.EqualTo(new[] { 8, 7, 0, -1, -1, 10, 11, 9, -1, 12, -1, -1 }));
        Assert.That(Enumerable.Range(0, 12).Select(DungeonSearchController.LobbyOfSubButton), Is.EqualTo(new[] { -1, -1, -1, -1, 4, -1, -1, -1, 0xc, -1, 0xe, 0xd }));
        Assert.That(Enumerable.Range(0, 12).Select(DungeonSearchController.FeatureOfSubButton), Is.EqualTo(new[] { 0xaa, 5, -1, -1, 0x80, 0x4b, 0x55, 0x4c, 0x76, 0xab, 0xcb, 0xf0 }));
    }

    [Test]
    public void TheMatchRequestCarriesTheStartFlagAndTheCancelIsParty22()
    {
        var ids = new uint[] { 11000001, 11000002 };
        Assert.That(Bytes(new PartyDungeonMatchRequest(ids, true)), Is.EqualTo(new byte[] { 0x20, 1, 2, 0, 0, 0, 0xc1, 0xd8, 0xa7, 0, 0xc2, 0xd8, 0xa7, 0, 1 }));
        Assert.That(Bytes(new PartyDungeonMatchRequest(ids, false)), Is.EqualTo(new byte[] { 0x20, 1, 2, 0, 0, 0, 0xc1, 0xd8, 0xa7, 0, 0xc2, 0xd8, 0xa7, 0, 0 }));
        Assert.That(Bytes(new PartyDungeonMatchRequest(ids)), Is.EqualTo(Bytes(new PartyDungeonMatchRequest(ids, false))), "the control center's body is unchanged");
        Assert.That(Bytes(new PartyDungeonMatchRequest(Array.Empty<uint>(), true)), Is.EqualTo(new byte[] { 0x20, 1, 0, 0, 0, 0, 1 }));
        Assert.That(Bytes(new PartyDungeonMatchCancelRequest()), Is.EqualTo(new byte[] { 0x22, 1 }));
    }

    [Test]
    public void ThePageRoomSetsAreSortedAndPageOneIsTheCustomOne()
    {
        var r = new DungeonSearchRooms();
        Assert.That(r.Of(1), Is.SameAs(r.Custom));
        Assert.That(r.Of(2), Is.SameAs(r.Random));
        Assert.That(r.Of(0), Is.SameAs(r.Random), "GetPage: anything but 1 is the random page");
        r.Custom.Add(30); r.Custom.Add(10); r.Random.Add(5);
        Assert.That(r.Custom, Is.EqualTo(new uint[] { 10, 30 }));
        r.Clear();
        Assert.That(r.Custom, Is.Empty);
        Assert.That(r.Random, Is.Empty);
    }

    [Test]
    public void ANewGameStartClearsBothPagesAndTheSameStartKeepsThem()
    {
        var r = new DungeonSearchRooms();
        r.GameStart(1);
        r.Custom.Add(10); r.Random.Add(5);
        r.GameStart(1);
        Assert.That(r.Custom, Is.EqualTo(new uint[] { 10 }), "a field change is not a game start");
        Assert.That(r.Random, Is.EqualTo(new uint[] { 5 }));
        r.GameStart(2);
        Assert.That(r.Custom, Is.Empty, "RefreshPages: ClearRooms on both pages");
        Assert.That(r.Random, Is.Empty);
    }

    // ---- the movie ----

    [Test]
    [GameData]
    public void TheMovieLoadsWithBothPagesTheRewardPanelAndTheTwelveSubButtons()
    {
        var e = Make();
        Assert.That(e.C.Reward, Is.Not.Null);
        for (int n = 1; n <= 2; n++)
            foreach (var name in new[] { "m_settingButton", "m_findButton", "m_cancelButton", "m_title" })
                Assert.That(In(e, n, name), Is.Not.Null, $"page {n} {name}");
        var panel = e.Host.Child("m_subPanel");
        Assert.That(panel, Is.Not.Null);
        for (int i = 0; i < 12; i++)
        {
            Assert.That(e.Host.Child("m_subButton" + i, panel), Is.Not.Null, "button " + i);
            Assert.That(e.Host.Child("m_subLabel" + i, panel), Is.Not.Null, "label " + i);
        }
        Assert.That(Visible(e, e.Host.Child("m_webGuideButton")), Is.False, "FUN_1419260d0 hides it");
        // SetChildTextAutoSize(page, "m_title", 2): TextFieldEx.setTextAutoSize(title, "shrink"); the 2 is the movie id
        for (int n = 1; n <= 2; n++)
            Assert.That(((AsTextField)In(e, n, "m_title")).TextAutoSize, Is.EqualTo("shrink"), $"page {n} title");
    }

    [Test]
    [GameData]
    public void ThePageDecidesTheTitleAndItFollowsItsRoomSet()
    {
        var e = Make();
        string random = Title(e, 1), randomOther = Title(e, 2);
        Assert.That(e.C.SetPageRooms(1, new uint[] { 11000001 }), Is.True);
        Assert.That(e.Rooms.Custom, Is.EqualTo(new uint[] { 11000001 }));
        string custom = Title(e, 1);
        Assert.That(custom, Is.Not.EqualTo(random), "a picked set switches the page to the custom title");
        Assert.That(Title(e, 2), Is.EqualTo(randomOther), "the other page is untouched");
        e.C.SetPageRooms(1, Array.Empty<uint>());
        Assert.That(Title(e, 1), Is.EqualTo(random));
        var key = Common("s_dungeonSearch_title_custom");
        if (key.Length > 0 && !key.Contains('{')) Assert.That(custom, Does.Contain(key));
    }

    [Test]
    [GameData]
    public void TheFindAndCancelButtonsFollowTheMatchSearchState()
    {
        var idle = Make();
        for (int n = 1; n <= 2; n++)
        {
            Assert.That(Visible(idle, In(idle, n, "m_findButton")), Is.True);
            Assert.That(Visible(idle, In(idle, n, "m_cancelButton")), Is.False);
            Assert.That(Visible(idle, In(idle, n, "m_progressIcon")), Is.False);
            Assert.That(Visible(idle, In(idle, n, "m_progressBg")), Is.False);
        }
        var busy = Make(book: SearchingBook(0x02));
        for (int n = 1; n <= 2; n++)
        {
            Assert.That(Visible(busy, In(busy, n, "m_findButton")), Is.False);
            Assert.That(Visible(busy, In(busy, n, "m_cancelButton")), Is.True);
            Assert.That(Visible(busy, In(busy, n, "m_progressIcon")), Is.True);
            Assert.That(Visible(busy, In(busy, n, "m_progressBg")), Is.True);
        }
        var other = Make(book: SearchingBook(0x04));
        Assert.That(Visible(other, In(other, 1, "m_findButton")), Is.True, "only the search bit 1 counts");
    }

    [Test]
    [GameData]
    public void InAPartyOnlyTheLeaderMaySearchAndTheDungeonFieldBlocksIt()
    {
        var book = new PartyBook();
        PartyUser U(long id) => new() { AccountId = 100 + id, CharacterId = id, Name = "n" + id, MapId = 2000001, Level = 90, Channel = 1, GearScore = 900 };
        book.Apply(new PartyInfo(false, 9, 2, new[] { new PartyInfoMember(false, U(1)), new PartyInfoMember(false, U(2)) }, false, 0), 1, false);
        var member = Make(book: book);
        Assert.That(member.C.FindEnabled(), Is.False, "character 1 is not the leader (2)");
        Assert.That(Enabled(member, In(member, 1, "m_findButton")), Is.False);
        Assert.That(Enabled(member, In(member, 1, "m_cancelButton")), Is.False);
        Assert.That(Enabled(member, In(member, 1, "m_settingButton")), Is.False);
        var solo = Make();
        Assert.That(solo.C.FindEnabled(), Is.True);
        Assert.That(Enabled(solo, In(solo, 2, "m_findButton")), Is.True);
        solo.C.SessionBlocksDungeon = () => true;
        Assert.That(solo.C.FindEnabled(), Is.False);
        solo.C.UpdateButtons(1);
        Assert.That(Enabled(solo, In(solo, 1, "m_findButton")), Is.False);
    }

    // ---- the start rules ----

    [Test]
    [GameData]
    public void FindWithPickedRoomsSendsTheirSetWithStartTrue()
    {
        var e = Make();
        e.C.SetPageRooms(1, new uint[] { 11000003, 11000001 });
        Click(e, In(e, 1, "m_findButton"));
        Assert.That(e.Boxes, Is.Empty);
        Assert.That(e.Sent, Has.Count.EqualTo(1));
        Assert.That(e.Sent[0], Is.InstanceOf<PartyDungeonMatchRequest>());
        Assert.That(Bytes(e.Sent[0]), Is.EqualTo(Bytes(new PartyDungeonMatchRequest(new uint[] { 11000001, 11000003 }, true))), "ascending, start true");
    }

    [Test]
    [GameData]
    public void FindWithNoPickedRoomsAndNothingAvailableAsksTheNotFoundBox()
    {
        var e = Make(player: false);
        Assert.That(e.C.GetAvailableRooms(), Is.Empty, "no local player, no rooms");
        Click(e, In(e, 2, "m_findButton"));
        Assert.That(e.Sent, Is.Empty);
        Assert.That(e.Boxes, Has.Count.EqualTo(1));
        Assert.That(e.Boxes[0].Msg, Is.EqualTo(Common("s_dungeonMatch_error_notFoundDungeon")));
        Assert.That(e.Boxes[0].Callback, Is.Null, "a plain box");
    }

    [Test]
    [GameData]
    public void FindOnTheRandomPageSendsAnEmptySetWhileTheWeeklyRewardCanBeEntered()
    {
        var e = Make(weekly: 0);
        e.C.ClearState = _ => 0;
        Assume.That(e.C.GetAvailableRooms(), Is.Not.Empty);
        Assume.That(e.Records.CanEnter(DungeonUnitedReward.WeeklyRecordRoom), Is.True);
        Click(e, In(e, 2, "m_findButton"));
        Assert.That(e.Boxes, Is.Empty);
        Assert.That(e.Sent.Select(Bytes), Is.EqualTo(new[] { new byte[] { 0x20, 1, 0, 0, 0, 0, 1 } }));
    }

    [Test]
    [GameData]
    public void WithTheWeeklyRewardUsedUpFindAsksTheYesNoBoxAndYesSendsWithoutStart()
    {
        var e = Make(weekly: 255);
        e.C.ClearState = _ => 0;
        Assume.That(e.C.GetAvailableRooms(), Is.Not.Empty);
        Assume.That(e.Records.CanEnter(DungeonUnitedReward.WeeklyRecordRoom), Is.False);
        Click(e, In(e, 1, "m_findButton"));
        Assert.That(e.Sent, Is.Empty, "nothing goes out before the answer");
        Assert.That(e.Boxes, Has.Count.EqualTo(1));
        Assert.That(e.Boxes[0].Msg, Is.EqualTo(Common("s_dungeonSearch_no_more_reward_dungeon")));
        e.Boxes[0].Callback(1, e.Boxes[0]);
        Assert.That(e.Sent, Is.Empty, "no sends nothing");
        e.Boxes[0].Callback(0, e.Boxes[0]);
        Assert.That(e.Sent.Select(Bytes), Is.EqualTo(new[] { new byte[] { 0x20, 1, 0, 0, 0, 0, 0 } }), "yes: the match without start");
    }

    [Test]
    [GameData]
    public void CancelSendsParty22WithoutAskingAndTheAvailableRoomsFollowTheClearState()
    {
        var e = Make(book: SearchingBook(0x02));
        Click(e, In(e, 1, "m_cancelButton"));
        Assert.That(e.Boxes, Is.Empty);
        Assert.That(e.Sent.Select(Bytes), Is.EqualTo(new[] { new byte[] { 0x22, 1 } }));
        e.C.ClearState = _ => 0;
        var open = e.C.GetAvailableRooms().Select(r => r.Id).ToList();
        Assume.That(open, Is.Not.Empty);
        Assert.That(open, Is.All.Matches<uint>(id => e.C.CanEnterDungeonRoom(id)));
        Assert.That(e.C.GetAvailableRooms().All(r => !r.IsDisableRandomMatch), Is.True);
        uint blocked = open[0];
        e.C.ClearState = id => id == blocked ? 10 : 0;
        Assert.That(e.C.GetAvailableRooms().Select(r => r.Id), Does.Not.Contain(blocked));
    }

    [Test]
    [GameData]
    public void TheSettingButtonOpensThePickerWithTheAvailableIdsAndThePagesPickedRooms()
    {
        var e = Make();
        e.C.ClearState = _ => 0;
        var available = e.C.GetAvailableRooms().Select(r => r.Id).Distinct().OrderBy(x => x).ToArray();
        Assume.That(available, Is.Not.Empty);
        e.C.SetPageRooms(1, new[] { available[0] });
        Click(e, In(e, 1, "m_settingButton"));
        Assert.That(e.Selects, Has.Count.EqualTo(1));
        Assert.That(e.Selects[0].Page, Is.EqualTo(1));
        Assert.That(e.Selects[0].Offered, Is.EqualTo(available), "not filtered by the page");
        Assert.That(e.Selects[0].Picked, Is.EqualTo(new[] { available[0] }));
        Click(e, In(e, 2, "m_settingButton"));
        Assert.That(e.Selects[1].Page, Is.EqualTo(2));
        Assert.That(e.Selects[1].Picked, Is.Empty);
    }

    // ---- the sub panel ----

    [Test]
    [GameData]
    public void EverySubButtonDoesWhatTheClientDoes()
    {
        var e = Make(features: _ => true);
        var panel = e.Host.Child("m_subPanel");
        for (int i = 0; i < 12; i++)
        {
            e.Sent.Clear(); e.Groups.Clear(); e.PartySearchToggles = 0;
            Click(e, e.Host.Child("m_subButton" + i, panel));
            int group = DungeonSearchController.GroupOfSubButton(i), lobby = DungeonSearchController.LobbyOfSubButton(i);
            if (group >= 0) { Assert.That(e.Groups, Is.EqualTo(new[] { group }), "button " + i); Assert.That(e.Sent, Is.Empty); }
            else if (lobby >= 0)
            {
                Assert.That(e.Sent.Select(Bytes), Is.EqualTo(new[] { new[] { (byte)lobby } }), "button " + i);
                Assert.That(e.Sent[0].Op, Is.EqualTo(Outbound.RoomDungeon));
                Assert.That(e.Groups, Is.Empty);
            }
            else
            {
                Assert.That(i, Is.EqualTo(3));
                Assert.That(e.PartySearchToggles, Is.EqualTo(1));
                Assert.That(e.Sent, Is.Empty);
            }
        }
    }

    [Test]
    [GameData]
    public void EachSubButtonAndItsLabelShowWhileItsFeatureIsOnAndFeatureF0HidesButton8()
    {
        for (int i = 0; i < 12; i++)
        {
            int feature = DungeonSearchController.FeatureOfSubButton(i);
            if (feature < 0) continue;
            var on = Make(features: f => f == feature);
            var panel = on.Host.Child("m_subPanel");
            for (int j = 0; j < 12; j++)
            {
                bool expect = j == i;
                if (DungeonSearchController.FeatureOfSubButton(j) < 0) continue;
                Assert.That(Visible(on, on.Host.Child("m_subButton" + j, panel)), Is.EqualTo(expect), $"feature of {i}: button {j}");
                Assert.That(Visible(on, on.Host.Child("m_subLabel" + j, panel)), Is.EqualTo(expect), $"feature of {i}: label {j}");
            }
        }
        var all = Make(features: _ => true);
        var p = all.Host.Child("m_subPanel");
        Assert.That(Visible(all, all.Host.Child("m_subButton8", p)), Is.False, "feature 0xf0 hides button 8");
        Assert.That(Visible(all, all.Host.Child("m_subLabel8", p)), Is.False);
        Assert.That(Visible(all, all.Host.Child("m_subButton11", p)), Is.True);
        var no0xf0 = Make(features: f => f != 0xf0);
        Assert.That(Visible(no0xf0, no0xf0.Host.Child("m_subButton8", no0xf0.Host.Child("m_subPanel"))), Is.True);
    }

    // ---- the packet handlers ----

    [Test]
    [GameData]
    public void PartyModes2_3_7_8_9And1eRefreshTheTitlesAndOthersDoNot()
    {
        foreach (int mode in new[] { 2, 3, 7, 8, 9, 0x1e, 0x19 })
        {
            var e = Make();
            e.Rooms.Custom.Add(11000001);                       // behind the dialog's back: the title only follows a refresh
            string before = Title(e, 1);
            e.C.OnPartyApplied(new PartyOtherMode(mode));
            bool refreshes = mode is 2 or 3 or 7 or 8 or 9 or 0x1e;
            Assert.That(Title(e, 1) != before, Is.EqualTo(refreshes), "mode " + mode);
        }
    }

    [Test]
    [GameData]
    public void RoomDungeonCommand17WritesTheResetLineAndRefreshesTheReward()
    {
        var e = Make(weekly: 1);
        e.C.OnRewardPacket(0x16);
        Assert.That(e.Chat, Is.Empty, "other commands do nothing");
        e.C.OnRewardPacket(0x17);
        Assert.That(e.Chat, Is.EqualTo(new[] { (Common("s_dungeonSearch_success_united_reward_reset"), 0x14) }));
    }

    [Test]
    [GameData]
    public void ClosingReleasesThePagesButTheRoomSetsStayForTheNextOpen()
    {
        var e = Make();
        e.C.SetPageRooms(2, new uint[] { 11000002 });
        e.C.Close();
        for (int i = 0; i < 40; i++) e.P.Tick();
        Assert.That(e.C.Reward, Is.Null);
        Assert.That(e.Rooms.Random, Is.EqualTo(new uint[] { 11000002 }), "the dialog object keeps them until the game starts");
        var again = Make();
        again.Rooms.Random.Add(11000002);
        again.C.RefreshTitle(2);
        Assert.That(Title(again, 2), Is.Not.EqualTo(Title(Make(), 2)));
    }
}
