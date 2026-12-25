using Ms2.Quest;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The dungeon room window's room panel (UIDungeonRoomInfo, uidungeonroomdialog.cpp:535-1827) on its movie (needs MS2_DATA): the
/// refreshed texts and positions, the limits, the party status, the enter buttons and what each click sends. Compared by ids, counts,
/// colours and positions, never by language text. GMS2's room table has no groups, so a window that cannot open the room ignores there.</summary>
[DataFixture]
public class DungeonRoomPanelTests
{
    // tests here write into the room rows, so the tables (and the pack set they are cached by) are the class's own; per calling fixture,
    // since another one opens the window through this class and would leave them in a static for the rest of the run
    static (PackSet Packs, GameTables Tables) Own => TestData.PerFixture(typeof(DungeonRoomPanelTests), () =>
    {
        var p = new PackSet(DataSets.Dir());
        return (p, new GameTables(p, "en"));
    });
    static PackSet packs => Own.Packs;
    static MovieSource src => TestData.Movies(TestData.Packs(DataSets.Dir()));

    internal static GameTables Tables() => Own.Tables;

    internal sealed class Env
    {
        public readonly List<string> Notices = new(), NoticeTexts = new();
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public PartyBook Book = new();
        public DungeonRoomDialogController C;
        public UiModel Model;
        public UiHost Host;
        public Player P;
        public DungeonRoomInfoPanel Panel => C.Panel;
    }

    internal static Env Make(DungeonRoomData room, ushort level = 60, uint gear = 0, PartyBook book = null, Action<Env> before = null, int portal = 0)
    {
        var t = Tables();
        var e = new Env();
        if (book != null) e.Book = book;
        e.C = new DungeonRoomDialogController(e.Book)
        {
            Notice = e.Notices.Add, NoticeText = e.NoticeTexts.Add, LocalPlayer = () => (level, gear),
            Send = e.Sent.Add, ShowBox = e.Boxes.Add,
        };
        e.C.Records.ServerTime = () => 1_000_000;
        e.C.Records.CharacterId = () => 1;
        e.C.SetPortalId(portal);
        e.C.SetRoom(room);
        e.Model = new UiModel(t);
        before?.Invoke(e);
        var (rt, p) = src.Open(e.C.Movie, r => r.Budget = 20_000_000, e.C.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        e.P = p;
        e.Host = new UiHost(p, e.C, e.Model);
        Assert.That(e.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 5; i++) p.Tick();
        if (e.C.Room == null || e.Panel == null) Assert.Ignore("the room table cannot open this room (no groups)");
        return e;
    }

    internal static DungeonRoomTable Rooms() => Tables().DungeonRooms;

    static DungeonRoomData Room(Func<DungeonRoomData, bool> pred, string what)
    {
        var r = Rooms().RoomList.FirstOrDefault(pred);
        if (r == null) Assert.Ignore("no room with " + what);
        return r;
    }

    static DungeonRoomData Any() => Room(r => r.GroupType > 0 && r.MaxUserCount > 0, "a group");

    static PartyUser U(long id, short level = 50) => new() { AccountId = id + 100, CharacterId = id, Name = "n" + id, MapId = 2000001, Level = level, Channel = 1, GearScore = 100 };

    static PartyBook PartyOf(long leader, int dungeon = 0, bool matchmaking = false, int bits = 0, params long[] ids)
    {
        var book = new PartyBook();
        if (ids.Length == 0) ids = new long[] { 1, 2, 3 };
        book.Apply(new PartyInfo(false, 9, leader, ids.Select(i => new PartyInfoMember(false, U(i))).ToArray(), matchmaking, dungeon) { SearchBits = bits }, 1, false);
        return book;
    }

    static void AddRecord(Env e, DungeonRoomRecord rec) =>
        e.C.Records.Apply(new RoomDungeonReply(RoomDungeonKind.AddRecord, 6, Array.Empty<DungeonRoomRecord>(), rec, 0, 0, 0,
            Array.Empty<ClosingPhotoEntry>(), 0, 0, Array.Empty<DungeonRankRewardEntry>(), null, 0, 0));

    static DungeonRoomRecord Rec(uint room, byte unionClears = 0, byte subClears = 0, long cooldown = 0) =>
        new(room, 0, unionClears, subClears, 0, 0, 0, 0, 0, -1, cooldown, -1, 0) { Key = room };

    static object Child(Env e, string name, object parent = null) => e.Host.Child(name, parent ?? e.Host.Child("m_dungeonInfo"));
    static object Sub(Env e, string name) => e.Host.Child(name, e.Host.Child("m_contents", e.Host.Child("m_dungeonScrollInfo", e.Host.Child("m_dungeonInfo"))));
    static string Text(Env e, object clip)
    {
        var f = e.Host.Has(clip, "htmlText") ? clip : e.Host.Child("textField", clip);
        return Rt.ToString(e.Host.Get(f, "text"));
    }
    static string Html(Env e, object clip)
    {
        var f = e.Host.Has(clip, "htmlText") ? clip : e.Host.Child("textField", clip);
        return Rt.ToString(e.Host.Get(f, "htmlText"));
    }
    static bool Visible(Env e, object o) => Rt.ToBoolean(e.Host.Get(o, "visible"));
    /// <summary>The text a component's tooltip shows: its _tooltipData.text when the component's enableTooltip() holds (the
    /// TooltipManager then shows that data without asking the dialog), else null.</summary>
    static string TooltipText(Env e, object c) =>
        Rt.ToBoolean(e.Host.Invoke(c, "enableTooltip")) ? Rt.ToString(e.Host.Get(e.Host.Get(c, "_tooltipData"), "text")) : null;
    static double X(Env e, object o) => Rt.ToNumber(e.Host.Get(o, "x"));
    static double Y(Env e, object o) => Rt.ToNumber(e.Host.Get(o, "y"));

    static void Click(Env e, object target)
    {
        var ev = e.Host.RT.Construct(e.Host.RT.GetClass("flash.events.Event"), new object[] { "buttonClick" });
        e.Host.Invoke(target, "dispatchEvent", ev);
    }

    // ---- construction and refresh ----

    [Test]
    [GameData]
    public void ThePanelIsBuiltOnTheMovieWithEveryChildItNames()
    {
        var e = Make(Any());
        Assert.That(e.Host.RT.Missing.Keys.Where(k => k.Contains("dungeon room panel")), Is.Empty);
        Assert.That(e.Panel.Room, Is.SameAs(e.C.Room));
        for (int i = 0; i < DungeonRoomInfoPanel.SubCount; i++)
        {
            Assert.That(Sub(e, "m_subTabButton" + i), Is.Not.Null, "tab " + i);
            Assert.That(Sub(e, "m_subPanel" + i), Is.Not.Null, "panel " + i);
        }
    }

    [Test]
    [GameData]
    public void TheTitleIsTheRoomsListText()
    {
        var e = Make(Any());
        Assert.That(Text(e, Child(e, "m_title")), Is.EqualTo(e.C.GetRoomListText(e.C.Room, false)));
    }

    [Test]
    [GameData]
    public void SetRoomReachesThePanelAndRefreshesItsTitle()
    {
        var a = Any();
        var b = Rooms().RoomList.FirstOrDefault(r => r.GroupType > 0 && r.Id != a.Id && e0Title(r) != e0Title(a));
        if (b == null) Assert.Ignore("one room only");
        var e = Make(a);
        e.C.SetRoom(b);
        e.C.Refresh();
        Assert.That(e.Panel.Room, Is.SameAs(b));
        Assert.That(Text(e, Child(e, "m_title")), Is.EqualTo(e.C.GetRoomListText(b, false)));
    }

    static string e0Title(DungeonRoomData r) => Tables().FieldEnteranceName((int) r.Id) ?? "";

    [Test]
    [GameData]
    public void ClosingTheDialogDropsThePanel()
    {
        var e = Make(Any());
        e.C.Close();
        Assert.That(e.C.Panel, Is.Null);
    }

    // ---- limits ----

    static string Colors(string html) => string.Concat(System.Text.RegularExpressions.Regex.Matches(html, "color=['\"]#([0-9a-fA-F]+)['\"]", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value.ToLowerInvariant() + ";"));

    [Test]
    [GameData]
    public void ALevelLimitIsRedBelowAndWhiteFromTheLevel()
    {
        var room = Room(r => r.GroupType > 0 && r.LimitPlayerLevel > 1 && r.GearScore == 0 && r.MinUserCount == 0 && r.LimitClearDungeon.Count == 0, "a level limit and no other counted limit");
        var below = Make(room, (ushort) (room.LimitPlayerLevel - 1));
        var at = Make(room, room.LimitPlayerLevel);
        var limit = Sub(below, "m_subPanel1");
        Assert.That(Colors(Html(below, Child(below, "m_limitText", limit))), Does.Contain("ff0000"));
        var met = Colors(Html(at, Child(at, "m_limitText", Sub(at, "m_subPanel1"))));
        Assert.That(met, Does.Contain("ffffff").And.Not.Contain("ff0000"));
    }

    [Test]
    [GameData]
    public void ARoomWithNoCountedLimitHasNoRedLine()
    {
        var plain = Room(r => r.GroupType > 0 && r.LimitPlayerLevel == 0 && r.GearScore == 0 && r.MinUserCount == 0 && r.LimitClearDungeon.Count == 0, "no counted limit");
        var e = Make(plain);
        Assert.That(Colors(Html(e, Child(e, "m_limitText", Sub(e, "m_subPanel1")))), Does.Not.Contain("ff0000"));
    }

    [Test]
    [GameData]
    public void AClearDungeonLimitIsWhiteOnceTheRecordHasProgress()
    {
        var room = Room(r => r.GroupType > 0 && r.LimitClearDungeon.Count == 1, "one clear dungeon limit");
        var e = Make(room);
        Assert.That(Colors(Html(e, Child(e, "m_limitText", Sub(e, "m_subPanel1")))), Does.Contain("ff0000"));
        AddRecord(e, Rec(room.LimitClearDungeon[0], unionClears: 1) with { TotalClears = 1 });
        e.C.Refresh();
        if (e.C.Records.HasProgress(room.LimitClearDungeon[0]))
            Assert.That(Colors(Html(e, Child(e, "m_limitText", Sub(e, "m_subPanel1")))), Does.Not.Contain("ff0000"));
    }

    [Test]
    [GameData]
    public void TheRequireConditionIsBelowTheLimitTextForAnAchievementOrVip()
    {
        var room = Room(r => r.GroupType > 0 && (r.LimitAchieveId != 0 || r.LimitVip), "an achievement or VIP limit");
        var e = Make(room);
        var req = Child(e, "m_requireCondition", Sub(e, "m_subPanel1"));
        Assert.That(Visible(e, req), Is.True);
        Assert.That(Y(e, req), Is.GreaterThan(0));
    }

    [Test]
    [GameData]
    public void ARoomWithNoAchievementOrVipHidesTheRequireCondition()
    {
        var room = Room(r => r.GroupType > 0 && r.LimitAchieveId == 0 && !r.LimitVip, "no achievement or VIP limit");
        var e = Make(room);
        Assert.That(Visible(e, Child(e, "m_requireCondition", Sub(e, "m_subPanel1"))), Is.False);
    }

    // a copy of a table room with some fields changed, for a limit no room of the data set carries (the panel reads only the room it is given)
    static DungeonRoomData With(DungeonRoomData r, Action<DungeonRoomData> set)
    {
        var c = (DungeonRoomData) typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(r, null);
        set(c);
        return c;
    }

    static string LimitText(Env e) => Text(e, Child(e, "m_limitText", Sub(e, "m_subPanel1")));
    // a UIDungeonRoomLimitLabel forwards htmlText to its textField, so the shown text is the field's
    static List<(string Text, string Colors)> LimitLabels(Env e) => e.Panel.Limits.Labels
        .Select(l => e.Host.Child("textField", l) ?? l)
        .Select(f => (Rt.ToString(e.Host.Get(f, "text")), Colors(Rt.ToString(e.Host.Get(f, "htmlText"))))).ToList();

    [Test]
    [GameData]
    public void TimeLimitRangesAreTheHoursAndMinutesOfTheirDaySeconds()
    {
        // RefreshLimits (uidungeonroomdialog.cpp:727-737): each range is "{0:02d}:{1:02d}~{2:02d}:{3:02d} " of Unk_DayTime's hour
        // (s / 3600) and minute (s % 3600 / 60, timeutil.cpp:251-253); no range at all is the cannot-enter line in red
        var room = With(Any(), r => r.IsLimitTime = true);
        var e = Make(room, before: x => x.C.Hooks.TimeLimitRanges = _ => new[] { (9 * 3600 + 5 * 60 + 59, 21 * 3600 + 30 * 60), (0, 86399) });
        Assert.That(LimitText(e), Does.Contain(e.Panel.F("s_dungeonRoom_limit_time", "09:05~21:30 00:00~23:59 ")));
        var none = Make(room, before: x => x.C.Hooks.TimeLimitRanges = _ => Array.Empty<(int, int)>());
        Assert.That(LimitText(none), Does.Contain(none.Panel.F("s_dungeonRoom_limit_cannot_enter")));
        Assert.That(Colors(Html(none, Child(none, "m_limitText", Sub(none, "m_subPanel1")))), Does.Contain("ff0000"));
    }

    [Test]
    [GameData]
    public void AMinimumUserCountIsRedForAPlayerWithNoParty()
    {
        // RefreshLimits (uidungeonroomdialog.cpp:700-705): CPartyManager::GetMemberCount, the party's member list (partymanager.cpp:605),
        // which is empty out of a party; the server refuses such a room to a player alone (UnderMinUserCount)
        var room = With(Any(), r => { r.LimitPlayerLevel = 0; r.GearScore = 0; r.MinUserCount = 1; r.LimitClearDungeon = new(); r.LimitRecommendWeapon = false; r.IsLimitTime = false; });
        var e = Make(room);
        Assert.That(LimitText(e), Does.Contain(e.Panel.F("s_dungeonRoom_limit_minUserCount", 1)));
        // the only limit line is the first colour (the text field's own empty last line follows it)
        Assert.That(Colors(Html(e, Child(e, "m_limitText", Sub(e, "m_subPanel1")))), Does.StartWith("ff0000;"));
    }

    [Test]
    [GameData]
    public void TheDayOfWeekLineListsTheSetDaysByTheirCommonNames()
    {
        // FormatDayOfWeekList (clientdatetimehelpers.cpp:195): days 1..7 of the set bits, GetDayOfWeekName (:169) common 0x55c..0x562
        var t = Tables();
        var room = Room(r => r.GroupType > 0 && r.LimitDayOfWeeks != 0, "a day of week limit");
        var e = Make(room);
        Assert.That(e.Panel.DayOfWeekList(0b1000_0011), Is.EqualTo(t.Common(0x55c) + ", " + t.Common(0x562)));
        Assert.That(e.Panel.DayOfWeekList(0), Is.Empty);
        Assert.That(e.Panel.DayOfWeekName(0), Is.Empty);
        Assert.That(e.Panel.DayOfWeekName(8), Is.Empty);
        var names = Enumerable.Range(1, 7).Where(i => (room.LimitDayOfWeeks & (1 << i)) != 0).Select(i => t.Common(0x55c + i - 1));
        // the Chinese text colours a part of the line; the field shows the words alone
        string line = System.Text.RegularExpressions.Regex.Replace(e.Panel.F("s_dungeonRoom_limit_DayOfWeeks", string.Join(", ", names)), "<[^>]*>", "");
        Assert.That(LimitText(e), Does.Contain(line));
    }

    [Test]
    [GameData]
    public void ADayOfWeekCooldownTooltipNamesItsDay()
    {
        // GetRewardCooldownTooltip (@0x140e15130): cooldown type 1 is common 0x9b2 of GetDayOfWeekName(cooldownValue)
        var t = Tables();
        var room = Room(r => r.GroupType > 0 && r.CooldownType == 1 && r.CooldownValue is >= 1 and <= 7, "a day of week cooldown");
        var e = Make(room);
        Assert.That(e.Panel.RewardCooldownTooltip(room.Id), Is.EqualTo(Ms2.Quest.ClientFormat.Format(t.Common(0x9b2), t.Common(0x55c + room.CooldownValue - 1))));
    }

    [Test]
    [GameData]
    public void AnOpenPeriodTagShowsItsDatesInWhiteOrTheClosedTextInRed()
    {
        // RefreshLimits (:757-768): GetPeriod found -> s_dungeonRoom_limit_open_period of the two dates (FUN_14083bab0 with "/") in
        // white; not found -> the closed text in red
        var room = With(Any(), r => { r.OpenPeriodTag = "test_period"; r.OpenPeriodDateLocal = 0; });
        long begin = 1_800_000_000, end = 1_800_600_000;
        var open = Make(room, before: x => x.C.Hooks.OpenPeriod = tag => tag == room.OpenPeriodTag ? (begin, end) : null);
        var last = LimitLabels(open).Last();
        Assert.That(last.Text, Is.EqualTo(open.Panel.F("s_dungeonRoom_limit_open_period", open.Panel.DateText(begin), open.Panel.DateText(end))));
        Assert.That(last.Colors, Does.Contain("ffffff").And.Not.Contain("ff0000"));
        var closed = Make(room, before: x => x.C.Hooks.OpenPeriod = _ => null);
        last = LimitLabels(closed).Last();
        Assert.That(last.Text, Is.EqualTo(closed.Panel.Text("s_dungeonRoom_limit_open_period_closed")));
        Assert.That(last.Colors, Does.Contain("ff0000"));
    }

    [Test]
    [GameData]
    public void AnUpcomingOpenDateShowsTheYearMonthDayHourTextInRed()
    {
        // RefreshLimits (:752-756): now before openPeriodDate -> s_dungeonRoom_limit_open_period_upcoming of FormatYearMonthDayHour
        var room = With(Any(), r => { r.OpenPeriodDateLocal = 1_800_000_000; r.OpenPeriodTag = ""; });
        var e = Make(room);
        var t = Ms2.Net.MsTime.LocalTm(room.OpenPeriodDateLocal);
        string when = Ms2.Quest.ClientFormat.Format(Tables().Common("s_common_year_month_day_hour"), t.Year, t.Month, t.Day, t.Hour);
        Assert.That(e.Panel.YearMonthDayHour(room.OpenPeriodDateLocal), Is.EqualTo(when));
        var last = LimitLabels(e).Last();
        Assert.That(last.Text, Is.EqualTo(e.Panel.F("s_dungeonRoom_limit_open_period_upcoming", when)));
        Assert.That(last.Colors, Does.Contain("ff0000"));
    }

    [Test]
    [GameData]
    public void AnAdditionalEffectLineIsTheLevelOneNameWithTheStringTableTooltip()
    {
        // RefreshLimits (:745-751): the colour is whether the player has the effect, the name FUN_141812290(id, 1, "name") and the
        // tooltip CStringTable 0x4c of the id
        var t = Tables();
        var room = Room(r => r.GroupType > 0 && r.LimitAdditionalEffects.Count > 0
            && !string.IsNullOrEmpty(t.AdditionalDescription(r.LimitAdditionalEffects[0], 1, "name")), "an additional effect limit");
        uint id = room.LimitAdditionalEffects[0];
        var has = Make(room, before: x => x.C.Hooks.AdditionalEffectActive = _ => true);
        var first = LimitLabels(has)[0];
        Assert.That(first.Text, Is.EqualTo(has.Panel.F("s_dungeonRoom_limit_additionalEffect", t.AdditionalDescription(id, 1, "name"))));
        Assert.That(first.Colors, Does.Contain("ffffff").And.Not.Contain("ff0000"));
        string tip = t.StringTableText(0x4c, id);
        // AddText (:512-513): a non-empty tooltip is the label's own SetTooltipText, which the movie's TooltipManager shows on hover
        if (!string.IsNullOrEmpty(tip)) Assert.That(TooltipText(has, has.Panel.Limits.Labels[0]), Is.EqualTo(tip));
        else Assert.That(Rt.IsNullish(has.Host.Get(has.Panel.Limits.Labels[0], "_tooltipData")), Is.True, "no tooltip, no tooltipData");
        var lacks = Make(room, before: x => x.C.Hooks.AdditionalEffectActive = _ => false);
        Assert.That(LimitLabels(lacks)[0].Colors, Does.Contain("ff0000"));
    }

    [Test]
    [GameData]
    public void TheBannerLoaderLoadsTheRoomsBannerIconUrl()
    {
        // ctor (:600-601): an ASLoader on m_dungeonBanner; Refresh (:629): FUN_140d011c0 loads GetIconUrl(dungeonBanner)
        var room = Room(r => r.GroupType > 0 && r.DungeonBanner != "", "a banner");
        var e = Make(room);
        var urls = new List<string>();
        e.P.LoadUrl = (l, u) => { if (l.Parent == e.Host.Child("m_dungeonBanner", e.Host.Child("m_dungeonInfo"))) urls.Add(u); };
        e.C.Refresh();
        for (int i = 0; i < 3; i++) e.P.Tick();
        Assert.That(urls, Does.Contain("img://icon:" + room.DungeonBanner));
    }

    [Test]
    [GameData]
    public void TheSeasonScoreIsTheRecordsTimedScoreWhileItHolds()
    {
        // RankPanel Refresh (:353-355): GetRoomScore68 as a short, FUN_140719b50 ("{0}") into seasonScore when it is not negative
        var room = Room(r => r.GroupType > 0 && r.HasMissions, "missions");
        long timed = 123 | (2_000_000L << 16);   // m_68: the score in the low 16 bits, its expiry above with m_70 as the top 16 (DungeonRecordBook.Raw68 / Expire68)
        var e = Make(room, before: x => { x.Model.Features.Add(0x71); AddRecord(x, Rec(room.Id) with { Cooldown = timed, CurrentRecord = 0 }); });
        var summary = e.Host.Child("m_summaryScore", Sub(e, "m_subPanel3"));
        Assert.That(Text(e, e.Host.Child("seasonScore", summary)), Is.EqualTo("123"));
    }

    // ---- party status ----

    [Test]
    [GameData]
    public void TheSoloStatusShowsOnlyTheFirstMemberWithItsStateColour()
    {
        var e = Make(Any(), before: x => x.C.Hooks.ClearState = _ => 1);
        var members = Child(e, "m_partyMembers");
        Assert.That(Visible(e, Child(e, "m_partyMember0", members)), Is.True);
        for (int i = 1; i < 10; i++) Assert.That(Visible(e, Child(e, "m_partyMember" + i, members)), Is.False, "member " + i);
        Assert.That(Rt.ToInt32(e.Host.Get(Child(e, "m_partyMember0", members), "currentFrame")), Is.GreaterThan(0));
    }

    [Test]
    [GameData]
    public void AnEnterStatePacketRefreshesTheOpenWindowsMemberState()
    {
        // OnDungeonEnterStatePacket (notifydebugstate.cpp:244-254) stores the pairs and posts NotifyDungeonEnterState; the window's
        // OnNotifyEnterState (uidungeonroomdialog.cpp:2212-2215) is Refresh: the member icon follows the new state
        var room = Any();
        var table = new DungeonEnterStates();
        var e = Make(room, before: x => x.C.Hooks.ClearState = id => table.StateOf((int)id));
        table.Changed += e.C.OnNotifyEnterState;
        var members = Child(e, "m_partyMembers");
        var icon = Child(e, "m_partyMember0", members);
        string Frame() => Rt.ToString(e.Host.Get(icon, "currentLabel"));
        Assert.That(Frame(), Is.EqualTo("green"), "no packet yet: state 0");

        table.Apply(new[] { new DungeonEnterEntry((int)room.Id, 12) });
        Assert.That(Frame(), Is.EqualTo("red"), "a level limit shows the red frame without reopening the window");
        Assert.That(table.Known, Is.True);

        table.Apply(new[] { new DungeonEnterEntry((int)room.Id, 1) });
        Assert.That(Frame(), Is.EqualTo("blue"));
    }

    [Test]
    public void TheEnterStateTableKeepsIdsAPacketDoesNotNameAndReadsZeroForUnknownOnes()
    {
        // m_states[key] = state per pair (notifydebugstate.cpp:249); GetDungeonEnterState (:257) returns 0 for an absent id
        var t = new DungeonEnterStates();
        Assert.That(t.Known, Is.False);
        Assert.That(t.StateOf(7), Is.EqualTo(0));
        int posts = 0; t.Changed += () => posts++;
        t.Apply(new[] { new DungeonEnterEntry(7, 15), new DungeonEnterEntry(8, 1) });
        t.Apply(new[] { new DungeonEnterEntry(8, 0) });
        Assert.That(t.StateOf(7), Is.EqualTo(15));
        Assert.That(t.StateOf(8), Is.EqualTo(0));
        Assert.That(t.Known, Is.True);
        Assert.That(posts, Is.EqualTo(2), "one NotifyDungeonEnterState per packet");
    }

    [Test]
    [GameData]
    public void WithoutAClearStateTheMemberIconsStayHiddenAndTheBannerEmpty()
    {
        var e = Make(Any());
        Assert.That(e.Panel.Banner, Is.EqualTo(""));
        Assert.That(Visible(e, Child(e, "m_partyMember0", Child(e, "m_partyMembers"))), Is.False);
    }

    [Test]
    [GameData]
    public void ThePartyStatusShowsAMemberIconPerMemberAndABannerLinePerMember()
    {
        var book = PartyOf(1);
        var e = Make(Any(), book: book, before: x => x.C.Hooks.MemberClearState = (_, _) => 0);
        var members = Child(e, "m_partyMembers");
        for (int i = 0; i < 10; i++) Assert.That(Visible(e, Child(e, "m_partyMember" + i, members)), Is.EqualTo(i < 3), "member " + i);
        Assert.That(e.Panel.Banner, Does.Contain("n1").And.Contain("n2").And.Contain("n3"));
    }

    [Test]
    public void TheCountColourNamesFollowTheState()
    {
        Assert.That(DungeonRoomInfoPanel.CountColor(0), Is.EqualTo("green"));
        Assert.That(DungeonRoomInfoPanel.CountColor(1), Is.EqualTo("blue"));
        Assert.That(DungeonRoomInfoPanel.CountColor(2), Is.EqualTo("red"));
        Assert.That(DungeonRoomInfoPanel.CountColor(11), Is.EqualTo("red"));
    }

    [Test]
    [GameData]
    public void ThePartyMembersTooltipIsTheBannerAndNothingWhenItIsEmpty()
    {
        var e = Make(Any(), before: x => x.C.Hooks.ClearState = _ => 11);
        var t = e.C.GetTooltip(new object[] { "m_partyMembers" });
        Assert.That(t, Is.Not.Null);
        Assert.That(t["text"], Is.EqualTo(e.Panel.Banner));
        var none = Make(Any());
        Assert.That(none.C.GetTooltip(new object[] { "m_partyMembers" }), Is.Null);
    }

    // ---- enter buttons ----

    [Test]
    [GameData]
    public void ASoloEnterSendsTheEntryOfTheRoomWithThePortal()
    {
        var room = Room(r => r.GroupType > 0 && r.MinUserCount == 0 && !r.IsPartyOnly && !r.HasExtraRewardTicket, "a solo room");
        var e = Make(room, portal: 77);
        Click(e, Child(e, "m_enterSoloButton"));
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { new RoomDungeonEntryRequest(room.Id, false, 77, false) }));
    }

    [Test]
    [GameData]
    public void APartyEnterByAMemberSendsNothingAndByTheLeaderSendsTheEntry()
    {
        var room = Room(r => r.GroupType > 0 && r.MaxUserCount > 1 && !r.HasExtraRewardTicket, "a party room");
        var member = Make(room, book: PartyOf(2));
        member.Panel.OnEnterParty();
        Assert.That(member.Sent, Is.Empty);
        var leader = Make(room, book: PartyOf(1), portal: 5);
        leader.Panel.OnEnterParty();
        Assert.That(leader.Sent, Is.EqualTo(new IOutPacket[] { new RoomDungeonEntryRequest(room.Id, true, 5, false) }));
    }

    [Test]
    [GameData]
    public void APartyEnterInAMatchmadeRunOfTheRoomSendsTheDungeonId()
    {
        var room = Room(r => r.GroupType > 0 && r.MaxUserCount > 1, "a party room");
        var e = Make(room, book: PartyOf(2, dungeon: (int) room.Id, matchmaking: true));
        e.Panel.OnEnterParty();
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { new RoomDungeonEnterRequest((int) room.DungeonId) }));
    }

    [Test]
    [GameData]
    public void TheVisibleEnterButtonsSitOnTheLeftCentreAndRightPlacesByCount()
    {
        var seen = new HashSet<int>();
        foreach (var room in Rooms().RoomList.Where(r => r.GroupType > 0))
        {
            bool solo = !room.IsPartyOnly && room.MinUserCount == 0;
            int count = (solo ? 1 : 0) + (room.IsUseRandomMatch ? 1 : 0) + 1;
            if (!seen.Add(count)) continue;
            var e = Make(room);
            var shown = new[] { "m_enterSoloButton", "m_partySearchButton", "m_enterPartyButton" }.Select(n => Child(e, n)).Where(c => Visible(e, c)).ToList();
            Assert.That(shown, Has.Count.EqualTo(count));
            var want = count switch { 1 => new[] { 126.0 }, 2 => new[] { 8.0, 252.0 }, _ => new[] { 8.0, 126.0, 252.0 } };
            Assert.That(shown.Select(c => X(e, c)), Is.EqualTo(want), "count " + count);
            Assert.That(shown.Select(c => Y(e, c)).Distinct().Count(), Is.EqualTo(1));
        }
        if (seen.Count == 0) Assert.Ignore("this room table has no groups (GMS2)");
    }

    [Test]
    [GameData]
    public void ThePartySearchSendsStartThenCancelWithTheGroupsClubBuffType()
    {
        var room = Room(r => r.GroupType > 0 && r.IsUseRandomMatch, "a random match room");
        var e = Make(room);
        Click(e, Child(e, "m_partySearchButton"));
        Assert.That(e.Sent.Last(), Is.EqualTo(new PartyDungeonSearchStartRequest(room.Id)));
        var on = Make(room, book: PartyOf(1, bits: 0xff & ~1));
        on.Panel.RefreshPartySearchButton();
        Assert.That(Rt.ToBoolean(on.Host.Get(Child(on, "m_partySearchButton"), "selected")), Is.EqualTo(on.Book.IsMatchSearching(Ms2.Quest.QuestCommon.ClubBuffTypeOf(room.GroupType))));
        if (on.Book.IsMatchSearching(Ms2.Quest.QuestCommon.ClubBuffTypeOf(room.GroupType)))
        {
            on.Panel.OnPartySearch();
            Assert.That(on.Sent.Last(), Is.EqualTo(new PartyDungeonSearchCancelRequest((byte) Ms2.Quest.QuestCommon.ClubBuffTypeOf(room.GroupType))));
        }
    }

    [Test]
    [GameData]
    public void TheSearchingIndicatorFollowsTheGroupsSearchBit()
    {
        var room = Room(r => r.GroupType > 0 && r.IsUseRandomMatch && Ms2.Quest.QuestCommon.ClubBuffTypeOf(r.GroupType) > 0, "a random match room of a searchable group");
        int bit = Ms2.Quest.QuestCommon.ClubBuffTypeOf(room.GroupType);
        var on = Make(room, book: PartyOf(1, bits: 1 << bit));
        Assert.That(Visible(on, Child(on, "m_dungeonSearching")), Is.True);
        var off = Make(room, book: PartyOf(1));
        Assert.That(Visible(off, Child(off, "m_dungeonSearching")), Is.False);
        off.C.OnRoomPacket53(2);
        Assert.That(Visible(off, Child(off, "m_dungeonSearching")), Is.False);
    }

    [Test]
    [GameData]
    public void TheFavouriteMarkSendsItsNewState()
    {
        var room = Any();
        var e = Make(room);
        var mark = Child(e, "m_favoriteMark");
        e.Host.Set(mark, "selected", true);
        Click(e, mark);
        Assert.That(e.Sent.Last(), Is.EqualTo(new RoomDungeonFavoriteRequest(room.Id, true)));
    }

    // ---- rewards ----

    [Test]
    [GameData]
    public void TheRewardTextCarriesTheRecordsCountOverItsMax()
    {
        var room = Room(r => r.GroupType > 0 && r.RewardCount > 0 && r.SubRewardCount == 0 && r.UnionRewardId == 0, "a weekly reward room");
        var e = Make(room);
        AddRecord(e, Rec(room.Id));
        e.C.Refresh();
        var r = e.C.Records.Peek(room.Id);
        Assert.That(Text(e, Child(e, "m_rewardText1")), Does.Contain($"{e.C.Records.BonusRewardCountNow(r)} / {e.C.Records.MaxCount(r)}"));
        Assert.That(Text(e, Child(e, "m_rewardText2")), Is.EqualTo(""));
        Assert.That(Visible(e, Child(e, "m_rewardIcon2")), Is.False);
    }

    /// <summary>GameEventDungeonExtraRewardCli::OnStart and vfunc_6 (gameeventcli.cpp:737-752) call the open window's RefreshReward: the
    /// reward text takes the extra reward event's count (GetWeeklyRewardCountText @0x140e14d70) when it starts and drops it when it ends.</summary>
    [Test]
    [GameData]
    public void AnExtraRewardEventStartingAndEndingRefreshesTheRewardText()
    {
        var room = Room(r => r.GroupType > 0 && r.RewardCount > 0 && r.SubRewardCount == 0 && r.UnionRewardId == 0, "a weekly reward room");
        var e = Make(room);
        AddRecord(e, Rec(room.Id));
        e.C.Refresh();
        var events = new DungeonExtraRewards();
        e.C.Records.ExtraRewardEventCount = events.CountOf;
        string plain = Text(e, Child(e, "m_rewardText1"));
        var start = new DungeonExtraRewardEvent(5, new[] { new DungeonExtraRewardCount(room.RewardRoomId, 5, 3) });
        events.Apply(new GameEventMessage(1, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { DungeonExtraRewardEvents = new[] { start } });
        Assert.That(Text(e, Child(e, "m_rewardText1")), Is.EqualTo(plain), "nothing refreshed yet");
        e.C.RefreshReward();
        string withEvent = Text(e, Child(e, "m_rewardText1"));
        Assert.That(withEvent, Does.StartWith(plain));
        Assert.That(withEvent.Length, Is.GreaterThan(plain.Length), "the event's count follows the record's");
        events.Apply(new GameEventMessage(2, Array.Empty<ShutdownInteractObjectEvent>(), new[] { 5 }, false));
        e.C.RefreshReward();
        Assert.That(Text(e, Child(e, "m_rewardText1")), Is.EqualTo(plain));
    }

    [Test]
    [GameData]
    public void ARoomWithASubRewardShowsTheSecondRewardRow()
    {
        var room = Room(r => r.GroupType > 0 && r.SubRewardCount > 0 && r.UnionRewardId == 0, "a daily and weekly reward room");
        var e = Make(room);
        AddRecord(e, Rec(room.Id, subClears: 1));
        e.C.Refresh();
        Assert.That(Visible(e, Child(e, "m_rewardIcon2")), Is.True);
        Assert.That(Text(e, Child(e, "m_rewardText2")), Does.Contain("/"));
    }

    // ---- tooltips ----

    /// <summary>The run's tooltip movie as a recorder: every "Tooltip" call a movie makes (createTooltip carries the copied data).</summary>
    sealed class RecordingTooltips : ITooltipMovie
    {
        public readonly List<(string Method, object[] Args)> Calls = new();
        public void Call(string method, object[] args) => Calls.Add((method, args));
    }

    /// <summary>Moves the mouse off the window and then onto a point of the component (as the HUD's mouse does) and returns the text
    /// of the tooltip the movie's TooltipManager created for it, null for none.</summary>
    static string Hover(Env e, RecordingTooltips tips, object target)
    {
        var d = target as AsDisplayObject;
        Assert.That(d, Is.Not.Null, "a display object to hover");
        e.P.MouseMove(1, 1);
        for (int i = 0; i < 3; i++) e.P.Tick();
        int from = tips.Calls.Count;
        var b = d.GetBounds(null);
        (double X, double Y)? pt = null;
        for (double y = b.Y + 1; y < b.Y + b.H && pt == null; y += 2)
            for (double x = b.X + 1; x < b.X + b.W && pt == null; x += 2)
                for (var t = (AsDisplayObject)e.P.MouseTarget(x, y); t != null; t = t.Parent)
                    if (t == d) { pt = (x, y); break; }
        Assert.That(pt, Is.Not.Null, "a point on the component");
        e.P.MouseMove(pt.Value.X, pt.Value.Y);
        for (int i = 0; i < 4; i++) e.P.Tick();
        for (int i = tips.Calls.Count - 1; i >= from; i--)
            if (tips.Calls[i] is ("createTooltip", { Length: > 1 } a) && a[1] is IDictionary<string, object> data)
                return data.TryGetValue("text", out var text) ? Rt.ToString(text) : null;
        return null;
    }

    /// <summary>
    /// RefreshNormalReward (@0x1412b0da0, uidungeonroomdialog.cpp:880-930): the daily reward icon's tooltip is common block 0x9b1, the
    /// weekly one GetRewardCooldownTooltip of the reward room, each set by ASUIComponent::SetTooltipText (asuicomponent.cpp:211) into
    /// the icon's _tooltipData. The movie authors both icons with a placeholder id ("toolTip", "tooltip"), so a text kept anywhere else
    /// leaves the placeholder to the TooltipManager's hover, which shows the component's own data without asking the dialog.
    /// </summary>
    [Test]
    [GameData]
    [NonParallelizable]   // UiHost.Tooltips is static
    public void HoveringTheRewardIconsShowsTheDailyAndWeeklyTextsNotTheMoviePlaceholders()
    {
        var room = Room(r => r.GroupType > 0 && r.SubRewardCount > 0 && r.UnionRewardId == 0, "a daily and weekly reward room");
        var e = Make(room);
        AddRecord(e, Rec(room.Id, subClears: 1));
        e.C.Refresh();
        string daily = Ms2.Quest.ClientFormat.Format(Tables().Common(0x9b1) ?? "");
        string weekly = e.Panel.RewardCooldownTooltip(room.RewardRoomId);
        Assert.That(daily, Is.Not.Empty, "common block 0x9b1");
        Assert.That(weekly, Is.Not.Empty, "the reward room's cooldown tooltip");
        var tips = new RecordingTooltips();
        UiHost.Tooltips = tips;
        try
        {
            Assert.That(Hover(e, tips, Child(e, "m_rewardIcon1")), Is.EqualTo(daily), "the daily reward icon");
            Assert.That(Hover(e, tips, Child(e, "m_rewardIcon2")), Is.EqualTo(weekly), "the weekly reward icon");
        }
        finally { UiHost.Tooltips = null; }
    }

    /// <summary>UIDungeonRoomLimitTextGroup::AddText (@0x1412a9630, uidungeonroomdialog.cpp:503-515): a line with a tooltip is the new
    /// label's SetTooltipText, shown by the movie on hover; a line without one leaves the label without tooltip data.</summary>
    [Test]
    [GameData]
    public void ALimitLineTooltipIsTheLabelsOwnTooltipData()
    {
        var e = Make(Any());
        e.Panel.Limits.Clear();
        e.Panel.Limits.AddText("a", 0xffffff, "b");
        e.Panel.Limits.AddText("c", 0xffffff, "");
        Assert.That(TooltipText(e, e.Panel.Limits.Labels[0]), Is.EqualTo("b"));
        Assert.That(Rt.IsNullish(e.Host.Get(e.Panel.Limits.Labels[1], "_tooltipData")), Is.True);
    }

    /// <summary>
    /// Every tooltip the room panel shows is a client text: the reward icons, the find buttons, the sub tab bars and the limit labels
    /// all take theirs through SetTooltipText (uidungeonroomdialog.cpp:513, :671, :832, :848, :894-917, :959, :1071). No shown,
    /// tooltip-enabled component of the panel may keep a movie placeholder id (a bare ASCII word; the client's texts are sentences
    /// or string keys; "null" and "#callback" hand the tooltip to the dialog or a tooltip function).
    /// </summary>
    [Test]
    [GameData]
    public void NoShownTooltipOfTheRoomPanelIsAMoviePlaceholder()
    {
        var rooms = new[]
        {
            Rooms().RoomList.FirstOrDefault(r => r.GroupType > 0 && r.SubRewardCount > 0 && r.UnionRewardId == 0),
            Rooms().RoomList.FirstOrDefault(r => r.GroupType > 0 && r.SubRewardCount == 0 && r.RewardCount > 0 && r.UnionRewardId == 0),
            Rooms().RoomList.FirstOrDefault(r => r.GroupType > 0 && r.SeasonRankRewardId != 0),
            Rooms().RoomList.FirstOrDefault(r => r.GroupType > 0 && r.HasMissions),
        }.Where(r => r != null).Distinct().ToList();
        if (rooms.Count == 0) Assert.Ignore("no group rooms");
        int shown = 0;
        foreach (var room in rooms)
        {
            var e = Make(room, before: x => { x.Model.Features.Add(0x71); x.Model.Features.Add(0x93); });
            AddRecord(e, Rec(room.Id, subClears: 1));
            e.C.Refresh();
            var info = e.Host.Child("m_dungeonInfo") as AsDisplayObject;
            var queue = new Queue<AsDisplayObject>();
            queue.Enqueue(info);
            while (queue.Count > 0)
            {
                var d = queue.Dequeue();
                if (!Visible(e, d)) continue;
                // "null" and "#callback" are the movie's own markers for a tooltip asked of the dialog or of a tooltip function
                // (the reward slots' ASItemSlot::SetTooltipFunction), not texts
                if (e.Host.Has(d, "enableTooltip") && TooltipText(e, d) is { } text && text != "null" && text != "#callback")
                {
                    shown++;
                    Assert.That(System.Text.RegularExpressions.Regex.IsMatch(text, "^[A-Za-z]+$"), Is.False,
                        $"room {room.Id}: {Rt.ToString(e.Host.Get(d, "name"))} shows the movie placeholder \"{text}\"");
                }
                if (d is AsContainer c) foreach (var k in c.Children) queue.Enqueue(k);
            }
        }
        Assert.That(shown, Is.GreaterThan(0), "tooltips were checked");
    }

    /// <summary>
    /// RefreshNormalReward / RefreshRoundReward (uidungeonroomdialog.cpp:892-893, :902-903, :915-916, :957-958): a room with a union
    /// reward adds s_dungeonRoom_unionRewardInfo with the union room's name, CStringTable::FUN_141811980(0x14, union id), which finds
    /// the row by the number its id parses to (union room 1006 is written "1006", not 8 digits). Every union reward room of the data
    /// set, one room per union id: the reward icon's tooltip names it.
    /// </summary>
    [Test]
    [GameData]
    public void EveryUnionRewardTooltipNamesTheUnionRoom()
    {
        var rooms = Rooms().RoomList.Where(r => r.GroupType > 0 && r.UnionRewardId != 0).GroupBy(r => r.UnionRewardId).Select(g => g.First()).ToList();
        var names = new GameStrings(packs, "en").SharedIds("stringfieldenterance");   // the client's numeric-id lookup (ReservedWords.Lookup)
        if (rooms.Count == 0) Assert.Ignore("no union reward rooms");
        var failed = new List<string>();
        foreach (var room in rooms)
        {
            string name = names.GetValueOrDefault((int)room.UnionRewardId, "");
            if (name.Length == 0) { failed.Add($"union {room.UnionRewardId}: no name row"); continue; }
            var e = Make(room);
            AddRecord(e, Rec(room.Id, subClears: 1));
            e.C.Refresh();
            string text = TooltipText(e, Child(e, "m_rewardIcon1")) ?? "";
            if (!text.Contains(name)) failed.Add($"room {room.Id} union {room.UnionRewardId}: \"{text}\" lacks \"{name}\"");
        }
        // CMS2's room 23120001 names a union row that its string table lacks (no KMS or GMS2 room uses that row)
        Assert.That(failed, DataSets.Name == "cms2" ? Is.EqualTo(new[] { "union 231200031: no name row" }) : Is.Empty, $"{failed.Count} of {rooms.Count} union reward rooms");
    }

    [Test]
    [GameData]
    public void TheExtraRewardButtonIsShownOnlyWithAnExtraRewardTicket()
    {
        var with = Room(r => r.GroupType > 0 && r.HasExtraRewardTicket && r.UnionRewardId == 0, "an extra reward ticket");
        var without = Room(r => r.GroupType > 0 && !r.HasExtraRewardTicket && r.UnionRewardId == 0 && !r.HasRoundGroup, "no extra reward ticket");
        Assert.That(Visible(Make(with), Child(Make(with), "m_addExtraRewardCount")), Is.True);
        var e = Make(without);
        Assert.That(Visible(e, Child(e, "m_addExtraRewardCount")), Is.False);
    }

    [Test]
    [GameData]
    public void TheExtraRewardButtonAsksBeforeSendingTheUse()
    {
        var room = Room(r => r.GroupType > 0 && r.HasExtraRewardTicket && r.UnionRewardId == 0 && Rooms().ExtraRewardTicketCost(r, 0) > 0, "an extra reward ticket with a cost");
        var e = Make(room);
        e.Panel.OnAddExtraRewardCount();
        Assert.That(e.Boxes, Has.Count.EqualTo(1));
        Assert.That(e.Sent, Is.Empty, "nothing is sent before the answer");
        e.Boxes[0].Callback(0, e.Boxes[0]);
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { new RoomDungeonUseExtraRewardRequest(room.Id) }));
    }

    /// <summary>GMS2 uidungeonroomdialog.cpp:1380-1430, 1553-1575: with a bag item of the coupon's ticket tag the global version's box has a
    /// checked check box, and the yes sends the item's uid; unchecked, or without the item, it sends 0. No sends nothing.</summary>
    [Test]
    [GameData]
    public void TheExtraRewardBoxOffersTheCouponOfTheBagInTheGlobalVersion()
    {
        var room = Room(r => r.GroupType > 0 && r.RewardRoomId == r.Id, "an own reward");
        var old = (room.CouponLink, room.ExtraRewardTicketTableId, room.ExtraRewardTicketBaseCount);
        // the coupon with id 2 (DungeonRewardTicketB) of both data sets; not every global table has rooms with one
        (room.CouponLink, room.ExtraRewardTicketTableId, room.ExtraRewardTicketBaseCount) = (Rooms().GetCoupon(2u), 2, 10);
        try
        {
            var tags = new List<int>();
            var e = Make(room);
            (long, string)? held = (0x1122334455667788, "ticket");
            e.C.Hooks.FindCoupon = tag => { tags.Add(tag); return held; };
            MessageBoxData Ask() { e.Boxes.Clear(); e.Sent.Clear(); e.Panel.OnAddExtraRewardCount(); return e.Boxes.Single(); }

            var box = Ask();
            Assert.That(tags, Is.EqualTo(new[] { Ms2.Ui.Items.ItemTags.ByName("DungeonRewardTicketB") }));
            Assert.That((MessageBoxData.BoxTypeName(box.Type), box.Check0Selected, box.Flags & 8), Is.EqualTo(("checkBox", true, 8)), "GMS2 type 0x18");
            box.Callback(1, box);
            Assert.That(e.Sent, Is.Empty, "no");
            box.Callback(0, box);
            Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { new RoomDungeonUseExtraRewardRequest(room.Id, 0x1122334455667788) }));

            box = Ask();
            box.Check0Selected = false;
            box.Callback(0, box);
            Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { new RoomDungeonUseExtraRewardRequest(room.Id, 0) }), "unchecked");

            held = null;
            box = Ask();
            Assert.That((box.Type, box.Flags & 8), Is.EqualTo((1, 0)), "no coupon in the bag: the plain box");
            box.Callback(0, box);
            Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { new RoomDungeonUseExtraRewardRequest(room.Id, 0) }));
        }
        finally { (room.CouponLink, room.ExtraRewardTicketTableId, room.ExtraRewardTicketBaseCount) = old; }
    }

    [Test]
    [GameData]
    public void ARoomWithoutAnExtraRewardTicketGivesThePlainBoxAndSendsNothing()
    {
        var room = Room(r => r.GroupType > 0 && !r.HasExtraRewardTicket && r.UnionRewardId == 0, "no extra reward ticket");
        var e = Make(room);
        e.Panel.OnAddExtraRewardCount();
        Assert.That(e.Boxes, Has.Count.EqualTo(1));
        Assert.That(e.Sent, Is.Empty);
    }

    // ---- helper ----

    [Test]
    [GameData]
    public void TheHelperWidgetsStayHiddenWithoutFeature0x93()
    {
        var e = Make(Any());
        foreach (var n in new[] { "m_findHelperButton", "m_findMemberButton", "m_helpCoinInfo", "m_changeExpertButton", "m_dungeonHelpEvent" })
            Assert.That(Visible(e, Child(e, n)), Is.False, n);
    }

    [Test]
    [GameData]
    public void TheHelpEventShowsForAnyNonZeroHelperBonus()
    {
        // RefreshFindHelper (uidungeonroomdialog.cpp:841): with the helper reward claimable, m_dungeonHelpEvent shows when
        // (unsigned)GetBonus() > 0, so a negative sum shows it too and only 0 hides it
        var room = Room(r => r.GroupType > 0 && r.DungeonHelperRequireClearCount > 0 && r.DungeonHelperRequireClearCount < 200, "a helper reward room");
        int need = room.DungeonHelperRequireClearCount;
        foreach (var (bonus, shown) in new[] { (5, true), (0, false), (-3, true) })
        {
            var e = Make(room, before: x =>
            {
                x.Model.Features.Add(0x93);
                AddRecord(x, Rec(room.Id) with { TotalClears = need, Flags = 1 });
                x.C.Hooks.HelperBonus = () => bonus;
            });
            Assert.That(Visible(e, Child(e, "m_helpCoinInfo")), Is.True, "the reward is claimable");
            Assert.That(Visible(e, Child(e, "m_dungeonHelpEvent")), Is.EqualTo(shown), "bonus " + bonus);
        }
    }

    [Test]
    [GameData]
    public void TheFindMemberButtonShowsOnlyWithTheHelperRewardClaimable()
    {
        // RefreshFindHelper (uidungeonroomdialog.cpp:838-860): the find member button and the helper reward count sit in the claimable
        // branch; a beginner (not claimable) gets the find helper button and no find member button. The global client asks for
        // isUseFindMember too (GMS2 @0x1409f8480), which none of its rooms has
        var room = Room(r => r.GroupType > 0 && r.DungeonHelperRequireClearCount > 0 && r.DungeonHelperRequireClearCount < 200, "a helper reward room");
        int need = room.DungeonHelperRequireClearCount;
        var beginner = Make(room, before: x => x.Model.Features.Add(0x93));
        Assert.That(Visible(beginner, Child(beginner, "m_findHelperButton")), Is.True, "the beginner branch ran");
        Assert.That(Visible(beginner, Child(beginner, "m_findMemberButton")), Is.False, "no find member for a beginner");
        var claimable = Make(room, before: x =>
        {
            x.Model.Features.Add(0x93);
            AddRecord(x, Rec(room.Id) with { TotalClears = need, Flags = 1 });
        });
        Assert.That(Visible(claimable, Child(claimable, "m_helpCoinInfo")), Is.True, "the reward is claimable");
        Assert.That(Visible(claimable, Child(claimable, "m_findMemberButton")), Is.EqualTo(!room.IsGlobal), "find member in the claimable branch");
    }

    /// <summary>RefreshFindHelper (@0x1412b0110, GMS2 @0x1409f8480) over every room of the data, for a beginner, a player with the clears
    /// and one with the clears and the flag: which of the helper widgets show, and the find helper button's tooltip.</summary>
    [Test]
    [GameData]
    public void TheHelperWidgetsOfEveryRoomFollowTheRoomsClient()
    {
        var first = Any();
        var e = Make(first, level: 49, before: x => { x.Model.Features.Add(0x93); x.C.Records.PlayerLevel = () => 49; });
        string Shown() => string.Concat(new[] { ("h", "m_findHelperButton"), ("m", "m_findMemberButton"), ("c", "m_helpCoinInfo"), ("x", "m_changeExpertButton") }
            .Where(w => Visible(e, Child(e, w.Item2))).Select(w => w.Item1));
        int seen = 0;
        Assert.Multiple(() =>
        {
            foreach (var room in Rooms().RoomList.Where(r => r.GroupType > 0))
            {
                int need = room.DungeonHelperRequireClearCount;
                string Look(int clears, byte flags)
                {
                    AddRecord(e, Rec(room.Id) with { TotalClears = clears, Flags = flags });
                    e.Panel.SetRoom(room);
                    e.Panel.Refresh();
                    return Shown();
                }
                string id = "room " + room.Id;
                if (need == 0) { Assert.That(Look(5, 1), Is.Empty, id + " has no helpers"); continue; }
                seen++;
                Assert.That(Look(0, 0), Is.EqualTo("h"), id + ": a beginner");
                Assert.That(Look(need, 0), Is.EqualTo(room.IsGlobal ? "c" : "hx"), id + ": the clears");
                Assert.That(Look(need, 1), Is.EqualTo(room.IsGlobal ? "c" : "mc"), id + ": the clears and the flag");
            }
        });
        Assert.That(seen, Is.GreaterThan(0));
        TestContext.Out.WriteLine(seen + " rooms with helpers");
        var asks = Room(r => r.GroupType > 0 && r.DungeonHelperRequireClearCount > 0, "a helper reward room");
        var one = Make(asks, before: x => x.Model.Features.Add(0x93));
        string tip = TooltipText(one, Child(one, "m_findHelperButton"));
        Assert.That(tip is null or "" or "null", Is.EqualTo(asks.IsGlobal), "only the Korean button has a tooltip: " + tip);
    }

    /// <summary>The two columns of the global rooms, set by hand as no row has them: the change button of a player with the clears, and the
    /// find member button with its look for room 1004.</summary>
    [Test]
    [GameData("gms2")]
    public void AGlobalRoomWithTheColumnsShowsTheChangeAndTheFindMemberButton()
    {
        var room = Room(r => r.GroupType > 0 && r.DungeonHelperRequireClearCount > 0, "a helper reward room");
        int need = room.DungeonHelperRequireClearCount;
        try
        {
            room.DungeonHelperManualChange = room.IsUseFindMember = true;
            Env With(int clears, byte flags) => Make(room, level: 49, before: x =>
            {
                x.Model.Features.Add(0x93);
                AddRecord(x, Rec(room.Id) with { TotalClears = clears, Flags = flags });
            });
            var few = With(need - 1, 0);
            var ready = With(need, 0);
            var expert = With(need, 1);
            Assert.That(Visible(few, Child(few, "m_changeExpertButton")), Is.False);
            Assert.That(Visible(ready, Child(ready, "m_changeExpertButton")), Is.True);
            Assert.That(Visible(expert, Child(expert, "m_changeExpertButton")), Is.False);
            Assert.That(Visible(expert, Child(expert, "m_findMemberButton")), Is.EqualTo(Rooms().GetRoom1004() != null));
        }
        finally { room.DungeonHelperManualChange = room.IsUseFindMember = false; }
    }

    [Test]
    [GameData]
    public void FindHelperNeedsTheLeaderAndRoomInThePartyAndSendsItsRoom()
    {
        var room = Room(r => r.GroupType > 0 && r.MaxUserCount > 1, "a party room");
        // The button is hidden without feature 0x93; a click on it still runs the handler, as the client's does.
        var member = Make(room, book: PartyOf(2), before: x => x.C.Hooks.ClearState = _ => 0);
        Click(member, Child(member, "m_findHelperButton"));
        Assert.That(member.Sent, Is.Empty);
        Assert.That(member.Notices, Does.Contain("s_party_err_not_chief"));
    }

    [Test]
    [GameData]
    public void ChangeExpertAsksFirstThenSendsTheRoom()
    {
        var room = Any();
        var e = Make(room);
        e.Panel.OnChangeExpert();
        Assert.That(e.Sent, Is.Empty);
        Assert.That(e.Boxes, Has.Count.EqualTo(1));
        e.Boxes[0].Callback(1, e.Boxes[0]);
        Assert.That(e.Sent, Is.Empty, "no sends the other button");
        e.Boxes[0].Callback(0, e.Boxes[0]);
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { new RoomDungeonChangeExpertRequest(room.Id) }));
    }

    // ---- sub tabs and layout ----

    [Test]
    [GameData]
    public void TheSubPanelsFollowTheirTabsTopToBottom()
    {
        var e = Make(Any());
        double y = 0;
        for (int i = 0; i < DungeonRoomInfoPanel.SubCount; i++)
        {
            var tab = Sub(e, "m_subTabButton" + i);
            Assert.That(Y(e, tab), Is.EqualTo(y), "tab " + i);
            y += 0x22;
            if (!Visible(e, tab)) continue;
            var panel = Sub(e, "m_subPanel" + i);
            if (Visible(e, panel)) { Assert.That(Y(e, panel), Is.EqualTo(y), "panel " + i); y += Math.Ceiling(Rt.ToNumber(e.Host.Get(panel, "height"))); }
        }
    }

    /// <summary>OnSubTab (@0x1412b4b40, :1389) flips the tab's selected state and lays the panels out again (:1599): a selected tab hides
    /// its panel and the tabs below move up by the panel's height; a second click shows it again.</summary>
    [Test]
    [GameData]
    public void AClickOnASubTabCollapsesAndExpandsItsPanel()
    {
        var e = Make(Any());
        int checkedTabs = 0;
        for (int i = 0; i < 3; i++)
        {
            var tab = Sub(e, "m_subTabButton" + i);
            var panel = Sub(e, "m_subPanel" + i);
            if (!Visible(e, tab) || !Visible(e, panel)) continue;
            checkedTabs++;
            var next = Sub(e, "m_subTabButton" + (i + 1));
            double nextY = Y(e, next), h = Math.Ceiling(Rt.ToNumber(e.Host.Get(panel, "height")));
            Assert.That(Rt.ToBoolean(e.Host.Get(tab, "selected")), Is.False, "tab " + i + " starts expanded");

            Click(e, tab);
            Assert.That(Rt.ToBoolean(e.Host.Get(tab, "selected")), Is.True, "tab " + i + " collapsed");
            Assert.That(Visible(e, panel), Is.False, "panel " + i + " hidden");
            Assert.That(Y(e, next), Is.EqualTo(nextY - h), "the tab below moves up by the panel height (tab " + i + ")");

            Click(e, tab);
            Assert.That(Rt.ToBoolean(e.Host.Get(tab, "selected")), Is.False, "tab " + i + " expanded again");
            Assert.That(Visible(e, panel), Is.True, "panel " + i + " shown");
            Assert.That(Y(e, next), Is.EqualTo(nextY), "the layout is back (tab " + i + ")");
        }
        Assert.That(checkedTabs, Is.GreaterThan(0), "at least one visible sub tab with a visible panel was clicked");
    }

    /// <summary>The mouse itself (not a dispatched event) hits the buttons of the window: a press and release at the centre of a sub tab
    /// flips it, the solo enter sends the entry, the close button closes the dialog.</summary>
    [Test]
    [GameData]
    public void TheButtonsAnswerARealMouseClick()
    {
        var room = Room(r => r.GroupType > 0 && r.MinUserCount == 0 && !r.IsPartyOnly && !r.HasExtraRewardTicket, "a solo room");
        var e = Make(room, portal: 77);
        for (int i = 0; i < 60; i++) e.P.Tick();   // the open tween ends
        void Mouse(object target)
        {
            var b = ((AsDisplayObject)target).GetBounds(null);
            double x = b.X + b.W * 0.5, y = b.Y + b.H * 0.5;
            e.P.MouseMove(x, y);
            e.P.MouseButton(true);
            e.P.Tick();
            e.P.MouseButton(false);
            e.P.Tick();
        }
        var tab = Sub(e, "m_subTabButton0");
        Assert.That(Rt.ToBoolean(e.Host.Get(tab, "selected")), Is.False);
        Mouse(tab);
        Assert.That(Rt.ToBoolean(e.Host.Get(tab, "selected")), Is.True, "a mouse click collapses the section");
        Mouse(tab);
        Assert.That(Rt.ToBoolean(e.Host.Get(tab, "selected")), Is.False, "and a second one expands it");

        Mouse(Child(e, "m_enterSoloButton"));
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { new RoomDungeonEntryRequest(room.Id, false, 77, false) }), "the solo enter button");

        Mouse(e.Host.Child("m_closeButton"));
        Assert.That(e.C.Panel, Is.Null, "the close button closes the dialog");
    }

    [Test]
    [GameData]
    public void TheMissionAndSeasonTabsAreVisibleOnlyForTheirRooms()
    {
        var e = Make(Any());
        e.C.Model.Features.Add(0x71);
        e.C.Refresh();
        var room = e.C.Room;
        Assert.That(Visible(e, Sub(e, "m_subTabButton3")), Is.EqualTo(room.HasMissions));
        Assert.That(Visible(e, Sub(e, "m_subTabButton4")), Is.EqualTo(room.SeasonRankRewardId != 0));
    }

    [Test]
    [GameData]
    public void TheMissionRankPanelHasALabelPerMissionAndTheSummaryBelowThem()
    {
        var room = Room(r => r.GroupType > 0 && r.HasMissions, "missions");
        var e = Make(room, before: x => x.Model.Features.Add(0x71));
        var panel = Sub(e, "m_subPanel3");
        var summary = Child(e, "m_summaryScore", panel);
        Assert.That(Y(e, summary), Is.EqualTo(room.Missions().Count * 0x18 + 5));
        Assert.That(X(e, summary), Is.EqualTo(0x88));
    }

    [Test]
    [GameData]
    public void EachMissionLabelShowsTheMissionsNameAndTopScoreFromTheTable()
    {
        // Refresh @0x1412a78a0: DungeonMissionDataTable.GetMission(id) names the label and gives its top score
        var room = Room(r => r.GroupType > 0 && r.HasMissions && r.Missions().All(id => Tables().DungeonMissions.GetMission(id) != null), "missions in the table");
        var e = Make(room, before: x => { x.Model.Features.Add(0x71); x.C.Hooks.Mission = Tables().DungeonMissionInfo; });
        var panel = Sub(e, "m_subPanel3");
        var ids = room.Missions();
        var shown = new List<(string, string)>();
        int n = (int)Rt.ToNumber(e.Host.Get(panel, "numChildren"));
        for (int i = 0; i < n; i++)
        {
            var ch = e.Host.Invoke(panel, "getChildAt", i);
            if (e.Host.Child("titleText", ch) != null && e.Host.Child("scoreText", ch) != null && Rt.ToBoolean(e.Host.Get(ch, "visible")))
                shown.Add((Text(e, e.Host.Child("titleText", ch)), Text(e, e.Host.Child("scoreText", ch))));
        }
        Assert.That(shown, Has.Count.EqualTo(ids.Count));
        var want = ids.Select(id => (Tables().DungeonMissionName(id), Tables().DungeonMissions.GetMission(id).MaxScore.ToString())).ToList();
        Assert.That(shown, Is.EqualTo(want));
    }

    [Test]
    [GameData]
    public void TheRankIconShowsTheGetRankNameFrameOfTheBestScore()
    {
        // Refresh @0x1412a78a0 (uidungeonroomdialog.cpp:350): m_missionRankIcon goes to GetRankName(GetRank(best)), and GetRankName
        // (@0x14031c9d0, dungeonroom.cpp:272) is "rank{n}" for n >= 0 and "rank_unknown" below 0; the movie's frames are rank0-rank5
        var room = Room(r => r.GroupType > 0 && r.HasMissions && Rooms().GetRankRequire(r) is { Count: > 1 }, "missions and a rank table");
        var rr = Rooms().GetRankRequire(room);
        var seen = new HashSet<string>();
        foreach (short best in new[] { (short)0, rr.Scores[0], rr.MaxScore })
        {
            var e = Make(room, before: x => { x.Model.Features.Add(0x71); x.C.Hooks.Mission = Tables().DungeonMissionInfo; AddRecord(x, Rec(room.Id) with { LifetimeRecord = best }); });
            var icon = e.Host.Child("m_missionRankIcon", Sub(e, "m_subPanel3"));
            int rank = Rooms().GetRank(room, best);
            Assert.That(Rt.ToString(e.Host.Get(icon, "currentLabel")), Is.EqualTo("rank" + rank), "best " + best);
            seen.Add("rank" + rank);
        }
        Assert.That(seen, Has.Count.GreaterThan(1));
    }

    [Test]
    [GameData]
    public void TheMissionInfoIsTheTablesNameAndMaxScoreAndNullForAnUnknownId()
    {
        var t = Tables();
        foreach (var m in t.DungeonMissions.All)
            Assert.That(t.DungeonMissionInfo(m.Id), Is.EqualTo((t.DungeonMissionName(m.Id), (int)m.MaxScore)), "mission " + m.Id);
        Assert.That(t.DungeonMissionInfo(uint.MaxValue), Is.Null);
    }

    [Test]
    [GameData]
    public void TheSeasonRewardClipsAreSpreadByTheirCountAndTheRestHidden()
    {
        var room = Room(r => r.GroupType > 0 && r.SeasonRankRewardId != 0 && Rooms().GetRankReward(r.SeasonRankRewardId) is { MaxRank: > 0 }, "a season rank reward");
        var e = Make(room, before: x => x.Model.Features.Add(0x71));
        int max = Rooms().GetRankReward(room.SeasonRankRewardId).MaxRank;
        int left = max < 5 ? 0x21 : 0x13, step = max < 5 ? 0x72 : 0x5f;
        var panel = Sub(e, "m_subPanel4");
        for (int i = 0; i < 5; i++)
        {
            var clip = Child(e, "m_seasonRankReward" + i, panel);
            Assert.That(Visible(e, clip), Is.EqualTo(i < max), "reward " + i);
            if (i < max) Assert.That(X(e, clip), Is.EqualTo(left + step * i), "x " + i);
        }
    }

    /// <summary>UIDungeonRoomSeasonRankReward::Refresh (@0x1412a8e20, uidungeonroomdialog.cpp:461-464): each shown slot is set with the
    /// reward table's item of its rank at the item's default rank; one room of every season rank reward in the table.</summary>
    [Test]
    [GameData]
    public void EachSeasonRewardSlotShowsTheRewardTablesItemOfItsRank()
    {
        var rooms = Rooms().RoomList.Where(r => r.GroupType > 0 && r.SeasonRankRewardId != 0 && Rooms().GetRankReward(r.SeasonRankRewardId) is { MaxRank: > 0 })
            .GroupBy(r => r.SeasonRankRewardId).Select(g => g.First()).ToList();
        if (rooms.Count == 0) Assert.Ignore("no room with a season rank reward");
        int slots = 0, withItem = 0;
        foreach (var room in rooms)
        {
            var reward = Rooms().GetRankReward(room.SeasonRankRewardId);
            var e = Make(room, before: x => x.Model.Features.Add(0x71));
            var panel = Sub(e, "m_subPanel4");
            for (int i = 0; i < Math.Min(5, reward.MaxRank); i++)
            {
                var slot = e.Host.Get(Child(e, "m_slot", Child(e, "m_seasonRankReward" + i, panel)), "data");   // setSlotData keeps the slot object as data
                int id = (int)reward.GetItemId(i + 1);
                Assert.That((uint)Rt.ToNumber(e.Host.Get(slot, "itemID")), Is.EqualTo((uint)id), $"reward {room.SeasonRankRewardId} rank {i + 1}: item id");
                slots++;
                if (e.Model.Tables.Items.Get(id) == null) continue;
                withItem++;
                Assert.That(Rt.ToInt32(e.Host.Get(slot, "itemGrade")), Is.EqualTo(Ms2.Ui.Items.ItemTooltip.ItemRank(e.Model.Tables.Items, id)), $"reward {room.SeasonRankRewardId} rank {i + 1}: rank");
            }
        }
        Assert.That(withItem, Is.GreaterThan(0), "at least one reward slot has an item with data");
        TestContext.Out.WriteLine($"season rank rewards {rooms.Count}, slots {slots}, with item data {withItem}");
    }

    /// <summary>The ASItemSlot ctor (@0x1409ba310) hooks OnGetTooltip (vfunc_25 @0x1409ba800) on each season rank slot: the hover
    /// (the slot's getTooltip) asks for the item tooltip of the slot's own item id at its rank; an id without data gives none.</summary>
    [Test]
    [GameData]
    public void EachSeasonRewardSlotsHoverShowsItsItemsTooltip()
    {
        var rooms = Rooms().RoomList.Where(r => r.GroupType > 0 && r.SeasonRankRewardId != 0 && Rooms().GetRankReward(r.SeasonRankRewardId) is { MaxRank: > 0 })
            .GroupBy(r => r.SeasonRankRewardId).Select(g => g.First()).ToList();
        if (rooms.Count == 0) Assert.Ignore("no room with a season rank reward");
        int tips = 0;
        foreach (var room in rooms)
        {
            var reward = Rooms().GetRankReward(room.SeasonRankRewardId);
            var e = Make(room, before: x => x.Model.Features.Add(0x71));
            var panel = Sub(e, "m_subPanel4");
            for (int i = 0; i < Math.Min(5, reward.MaxRank); i++)
            {
                var slot = Child(e, "m_slot", Child(e, "m_seasonRankReward" + i, panel));
                int id = (int)reward.GetItemId(i + 1);
                var tip = e.Host.Invoke(slot, "getTooltip");                                    // what the tooltip manager asks on hover
                string what = $"reward {room.SeasonRankRewardId} rank {i + 1} item {id}";
                if (e.Model.Tables.Items.Get(id) == null) { Assert.That(Rt.IsNullish(tip), Is.True, what + ": no data, no tooltip"); continue; }
                Assert.That(Rt.IsNullish(tip), Is.False, what + ": the hover has a tooltip");
                Assert.That(Rt.ToString(e.Host.Get(tip, "itemName")), Is.EqualTo(e.Model.Tables.ItemName(id)), what + ": its item");
                Assert.That(Rt.ToInt32(e.Host.Get(tip, "itemGrade")), Is.EqualTo(Ms2.Ui.Items.ItemTooltip.ItemRank(e.Model.Tables.Items, id)), what + ": its rank");
                tips++;
            }
        }
        Assert.That(tips, Is.GreaterThan(0), "at least one slot's hover has an item tooltip");
        TestContext.Out.WriteLine($"season rank rewards {rooms.Count}, slot tooltips {tips}");
    }

    // ---- the enter limit message ----

    [Test]
    [GameData]
    public void TheEnterLimitMessageIsTheNoticeOfItsReason()
    {
        var room = Room(r => r.GroupType > 0 && r.LimitPlayerLevel > 0, "a level limit");
        var e = Make(room);
        e.C.ShowEnterLimitMessage(room.Id, 12);
        e.C.ShowEnterLimitMessage(room.Id, 14);
        e.C.ShowEnterLimitMessage(room.Id, 99);
        e.C.ShowEnterLimitMessage(0xfffffff, 12);
        Assert.That(e.NoticeTexts, Has.Count.EqualTo(3), "an unknown reason shows nothing; no room shows the 0x99a text");
        Assert.That(e.NoticeTexts[0], Is.Not.EqualTo(e.NoticeTexts[1]));
    }

    [Test]
    [GameData]
    public void TheEffectLimitMessageNamesEachEffectByItsLevelOneName()
    {
        // case 17 (uidungeonroomdialog.cpp:2246-2257): "[FUN_141812290(id, 1, "name")] " per limit effect, not the tooltip table (0x4c)
        var limited = Room(r => r.LimitAdditionalEffects.Count > 0, "limit effects");
        var e = Make(Any());
        e.C.ShowEnterLimitMessage(limited.Id, 17);
        Assert.That(e.NoticeTexts, Has.Count.EqualTo(1));
        foreach (uint id in limited.LimitAdditionalEffects)
        {
            string name = Tables().AdditionalDescription(id, 1, "name");
            Assert.That(name, Is.Not.Null.And.Not.Empty, "the level 1 name of effect " + id);
            Assert.That(e.NoticeTexts[0], Does.Contain("[" + name + "] "), "effect " + id);
        }
    }

    [Test]
    [GameData]
    public void ARoomPacket53RefreshesOnlyForItsCommands()
    {
        var room = Room(r => r.GroupType > 0 && r.IsUseRandomMatch && Ms2.Quest.QuestCommon.ClubBuffTypeOf(r.GroupType) > 0, "a random match room of a searchable group");
        var book = PartyOf(1);
        var e = Make(room, book: book);
        var search = Child(e, "m_partySearchButton");
        Assert.That(Rt.ToBoolean(e.Host.Get(search, "selected")), Is.False);
        int bit = Ms2.Quest.QuestCommon.ClubBuffTypeOf(room.GroupType);
        book.Apply(new PartyDungeonMatchRegister(bit, true, false, 1 << bit), 1, false);
        e.C.OnRoomPacket53(5);
        Assert.That(Rt.ToBoolean(e.Host.Get(search, "selected")), Is.False, "command 5 does not refresh");
        e.C.OnRoomPacket53(9);
        Assert.That(Rt.ToBoolean(e.Host.Get(search, "selected")), Is.True);
    }

    // ---- reward preview and description ----

    internal static List<Ms2.Ui.Items.ItemInfoSlot> RewardSlots(Env e) =>
        e.Model.ItemSlots.Where(k => k.Key.StartsWith("DungeonRoomDialog_", StringComparison.Ordinal))
            .OrderBy(k => int.Parse(k.Key.Substring("DungeonRoomDialog_".Length))).Select(k => k.Value).ToList();

    [Test]
    [GameData]
    public void TheRewardGridListsTheRoomsItemsInTheClientsOrder()
    {
        var room = Room(r => r.GroupType > 0 && r.MaxUserCount > 0 && r.RewardDropBoxIds.Count > 0 &&
                             DungeonRoomInfoPanel.PreviewItems(Tables(), r, 0, 60).Count > 1, "reward items");
        var e = Make(room);
        var expected = DungeonRoomInfoPanel.PreviewItems(Tables(), room, 0, 60).Take(DungeonRoomInfoPanel.RewardItemCount).ToList();
        var slots = RewardSlots(e);
        Assert.That(slots.Select(s => s.Item.ItemId), Is.EqualTo(expected.Select(x => x.ItemId)));
        Assert.That(slots.All(s => s.IconType == 0x403), Is.True, "the binder's icon type (ctor :537)");
        var panel2 = Sub(e, "m_subPanel2");
        for (int i = 0; i < expected.Count; i++) Assert.That(Visible(e, Child(e, "m_rewardItem" + i, panel2)), Is.True, "slot " + i);
        // a second refresh unbinds the first one's slots before binding its own
        e.Panel.Refresh();
        Assert.That(RewardSlots(e).Select(s => s.Item.ItemId), Is.EqualTo(expected.Select(x => x.ItemId)));
    }

    /// <summary>
    /// The reward grid after a room with more items (riyukuro/MS2Godot#221): RefreshRewardPreview's binder clear
    /// (FUN_140d43990 -> DestroyItemInfoSlot -> Unk_NotifyContext::UnregisterBinding -> BindData::ClearBinding,
    /// notifycontext.cpp:83) calls each bound slot's setter with null, so a slot past the new list ("setData" "") holds no
    /// item; without it the slots past the list kept the room before's icons. Every room in turn, after the room with the
    /// most items: a slot holds an item exactly when the list reaches it.
    /// </summary>
    [Test]
    [GameData]
    public void ASlotPastTheListHoldsNoItemAfterARoomWithMoreItems()
    {
        var t = Tables();
        var rooms = Rooms().RoomList.Where(r => r.GroupType > 0 && r.MaxUserCount > 0).ToList();
        var big = rooms.OrderByDescending(r => DungeonRoomInfoPanel.PreviewItems(t, r, 0, 60).Count).FirstOrDefault();
        if (big == null) Assert.Ignore("no rooms");
        var e = Make(big);
        var panel2 = Sub(e, "m_subPanel2");
        object Data(int i) => e.Host.Get(Child(e, "m_rewardItem" + i, panel2), "data");
        int bigCount = Math.Min(DungeonRoomInfoPanel.PreviewItems(t, big, 0, 60).Count, DungeonRoomInfoPanel.RewardItemCount);
        Assert.That(bigCount, Is.GreaterThan(1));
        for (int i = 0; i < bigCount; i++) Assert.That(Rt.IsNullish(Data(i)), Is.False, $"room {big.Id} slot {i}");
        int checkedRooms = 0, emptied = 0;
        foreach (var r in rooms)
        {
            if (r == big) continue;
            e.Panel.SetRoom(big);
            e.Panel.Refresh();
            e.Panel.SetRoom(r);
            e.Panel.Refresh();
            int n = Math.Min(DungeonRoomInfoPanel.PreviewItems(t, r, 0, 60).Count, DungeonRoomInfoPanel.RewardItemCount);
            for (int i = 0; i < DungeonRoomInfoPanel.RewardItemCount; i++)
                Assert.That(Rt.IsNullish(Data(i)), Is.EqualTo(i >= n), $"room {r.Id} after room {big.Id}: slot {i} of {n} items");
            checkedRooms++;
            if (n < bigCount) emptied++;
        }
        TestContext.Out.WriteLine($"rooms={checkedRooms} with slots emptied={emptied} after room {big.Id} ({bigCount} items)");
        Assert.That(emptied, Is.GreaterThan(0));
    }

    /// <summary>The dialog's own item tooltip (NotifyDragSlot::GetSlotTooltip): every reward slot of every room answers with its item's lines, an empty slot with none.</summary>
    [Test]
    [GameData]
    public void EveryRewardSlotOfEveryRoomAnswersItsItemsTooltip()
    {
        var rooms = Rooms().RoomList.Where(r => r.GroupType > 0 && r.MaxUserCount > 0 && r.RewardDropBoxIds.Count > 0).ToList();
        if (rooms.Count == 0) Assert.Ignore("no rooms with reward boxes");
        var e = Make(rooms[0], before: x => x.Model.HasLocalPlayer = true);
        int checkedSlots = 0;
        foreach (var r in rooms)
        {
            e.Panel.SetRoom(r);
            e.Panel.Refresh();
            foreach (var kv in e.Model.ItemSlots.Where(k => k.Key.StartsWith("DungeonRoomDialog_", StringComparison.Ordinal)).ToList())
            {
                var tip = e.C.GetSlotTooltip(kv.Key);
                Assert.That(tip, Is.Not.Null, $"room {r.Id} {kv.Key}");
                Assert.That(tip.Count, Is.GreaterThan(0), $"room {r.Id} {kv.Key} item {kv.Value.Item?.ItemId}");
                checkedSlots++;
            }
        }
        Assert.That(checkedSlots, Is.GreaterThan(0));
        TestContext.Out.WriteLine($"{rooms.Count} rooms, {checkedSlots} reward slots answered");
    }

    [Test]
    [GameData]
    public void TheRewardGridFollowsTheRoomItIsRefreshedFor()
    {
        var rooms = Rooms().RoomList.Where(r => r.GroupType > 0 && r.MaxUserCount > 0 && r.RewardDropBoxIds.Count > 0).Take(40).ToList();
        if (rooms.Count < 2) Assert.Ignore("fewer than two rooms with reward boxes");
        var e = Make(rooms[0]);
        foreach (var r in rooms)
        {
            e.Panel.SetRoom(r);
            e.Panel.Refresh();
            var expected = DungeonRoomInfoPanel.PreviewItems(Tables(), r, 0, 60).Take(DungeonRoomInfoPanel.RewardItemCount).Select(x => x.ItemId);
            Assert.That(RewardSlots(e).Select(s => s.Item.ItemId), Is.EqualTo(expected), $"room {r.Id}");
        }
    }

    [Test]
    [GameData]
    public void TheDescriptionFieldHoldsTheFieldEntranceText()
    {
        var room = Room(r => r.GroupType > 0 && r.MaxUserCount > 0 && Tables().StringTableText(0x15, r.Id).Length > 0, "a description");
        var e = Make(room);
        var desc = Sub(e, "m_subPanel0") is { } sub ? Child(e, "m_dungeonDesc", sub) : null;
        Assert.That(desc, Is.Not.Null);
        // the field holds the table's text, not the movie's list index text: its first characters (tags and blanks dropped) lead the field
        static string Bare(string t) => new string(System.Text.RegularExpressions.Regex.Replace(t, "<[^>]*>", "").Where(c => !char.IsWhiteSpace(c)).ToArray());
        string table = Bare(Tables().StringTableText(0x15, room.Id)), shown = Bare(Text(e, desc));
        Assert.That(shown, Does.StartWith(table.Substring(0, Math.Min(table.Length, 6))), "not the list index text of the movie");
        Assert.That(Rt.ToNumber(e.Host.Get(desc, "height")), Is.GreaterThan(0x14));
    }

    /// <summary>
    /// OnLoadComplete (uidungeonroomdialog.cpp:564-590): SetChildTextAutoSize(m_rewardText1 / 2, 2) is TextFieldEx shrink (the 2 is the
    /// movie id), the extra reward button's SetVerticalAlign(2) sets its "valign" member to center, the require condition's text field
    /// is centered vertically; each new mission label's title shrinks too (:383).
    /// </summary>
    [Test]
    [GameData]
    public void TheRewardTextsShrinkAndTheExtraButtonAndRequireConditionAreCentered()
    {
        var room = Room(r => r.GroupType > 0 && r.HasMissions && r.Missions().All(id => Tables().DungeonMissions.GetMission(id) != null), "missions in the table");
        var e = Make(room, before: x => { x.Model.Features.Add(0x71); x.C.Hooks.Mission = Tables().DungeonMissionInfo; });
        foreach (var n in new[] { "m_rewardText1", "m_rewardText2" })
        {
            var f = Child(e, n);
            Assert.That(f, Is.Not.Null, n);
            Assert.That(((AsTextField)(e.Host.Has(f, "htmlText") ? f : e.Host.Child("textField", f))).TextAutoSize, Is.EqualTo("shrink"), n);
        }
        Assert.That(Rt.ToString(e.Host.Get(Child(e, "m_addExtraRewardCount"), "valign")), Is.EqualTo("center"));
        var require = Child(e, "m_requireCondition", Sub(e, "m_subPanel1"));
        Assert.That(((AsTextField)e.Host.Child("textField", require)).VerticalAlign, Is.EqualTo("center"));
        var panel = Sub(e, "m_subPanel3");
        int labels = 0, n2 = (int)Rt.ToNumber(e.Host.Get(panel, "numChildren"));
        for (int i = 0; i < n2; i++)
        {
            var ch = e.Host.Invoke(panel, "getChildAt", i);
            if (e.Host.Child("titleText", ch) is { } t && e.Host.Child("scoreText", ch) != null)
            {
                labels++;
                Assert.That(((AsTextField)(e.Host.Has(t, "htmlText") ? t : e.Host.Child("textField", t))).TextAutoSize, Is.EqualTo("shrink"), "mission label title");
            }
        }
        Assert.That(labels, Is.GreaterThan(0));
    }

    /// <summary>
    /// RefreshMissionRank (@0x1412b2e70, uidungeonroomdialog.cpp:1060-1071): the mission tab's tooltip, the header and one line per
    /// rank with its score, is set only when the room has a rank requirement (GetRankRequire != NULL). A mission room without one keeps
    /// the text the tab had, here the movie's own (the tab of a room without missions, which RefreshMissionRank leaves alone). Every
    /// group room with missions of the data set; the count without a requirement is printed.
    /// </summary>
    [Test]
    [GameData]
    public void TheMissionTabTooltipIsSetOnlyForARoomWithARankRequirement()
    {
        var plain = Room(r => r.GroupType > 0 && !r.HasMissions, "a group room without missions");
        var pe = Make(plain, before: x => x.Model.Features.Add(0x71));
        string movie = Rt.ToString(pe.Host.Get(pe.Host.Get(Sub(pe, "m_subTabButton3"), "_tooltipData"), "text"));

        var rooms = Rooms().RoomList.Where(r => r.GroupType > 0 && r.HasMissions).ToList();
        if (rooms.Count == 0) Assert.Ignore("no group room with missions");
        int with = 0, without = 0;
        foreach (var room in rooms)
        {
            var e = Make(room, before: x => x.Model.Features.Add(0x71));
            e.C.Refresh();
            var tab = Sub(e, "m_subTabButton3");
            string text = Rt.ToString(e.Host.Get(e.Host.Get(tab, "_tooltipData"), "text"));
            var req = Rooms().GetRankRequire(room);
            if (req == null)
            {
                without++;
                Assert.That(text, Is.EqualTo(movie), $"room {room.Id} (no rank requirement) keeps the tab's text");
                continue;
            }
            with++;
            Assert.That(text, Is.Not.EqualTo(movie), $"room {room.Id}");
            Assert.That(text, Does.StartWith(e.C.CommonText("s_dungeonRoom_missionBar_tooltip")), $"room {room.Id}");
            for (int i = 0; i < req.Count; i++)
                Assert.That(text, Does.Contain(e.Panel.RankName(i + 1)).And.Contain(((int) req.GetScore(i)).ToString()), $"room {room.Id} rank {i + 1}");
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {rooms.Count} group rooms with missions, {with} with a rank requirement, {without} without; movie text \"{movie}\"");
        Assert.That(with, Is.GreaterThan(0), "rooms with a rank requirement were checked");

        // neither data set has a mission room without a rank table, so one is made: a field copy of a mission room whose rankTableID
        // names no table (GetRankRequire null); its tab keeps the movie's text, no header-only tooltip
        var copy = new DungeonRoomData();
        foreach (var f in typeof(DungeonRoomData).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
            f.SetValue(copy, f.GetValue(rooms[0]));
        copy.RankTableIdRaw = uint.MaxValue;
        Assert.That(Rooms().GetRankRequire(copy), Is.Null);
        var ce = Make(copy, before: x => x.Model.Features.Add(0x71));
        ce.C.Refresh();
        Assert.That(Visible(ce, Sub(ce, "m_subTabButton3")), Is.True, "the mission tab is shown");
        Assert.That(Rt.ToString(ce.Host.Get(ce.Host.Get(Sub(ce, "m_subTabButton3"), "_tooltipData"), "text")), Is.EqualTo(movie),
            "a mission room without a rank requirement keeps the tab's text");
    }

    static Dictionary<string, string> Fields(Env e, object c)
    {
        var d = (AsObject) e.Host.Get(c, "_tooltipData");
        return d.DynamicKeys.Where(k => k != "text").ToDictionary(k => k, k => Rt.ToString(d.GetDynamic(k)));
    }

    /// <summary>
    /// ASUIComponent::SetTooltipText (asuicomponent.cpp:211-233) writes only the text of a component's existing _tooltipData: the data
    /// the movie built from the authored tooltipData (the tooltip class, align, delays, offsets) stays, the same object. The reward
    /// icons (:894-917) and the season rank tab (m_subTabButton4, :671) of a room with season rank and both reward icons shown.
    /// </summary>
    [Test]
    [GameData]
    public void SetTooltipTextKeepsTheMoviesTooltipData()
    {
        var room = Room(r => r.GroupType > 0 && r.SeasonRankRewardId != 0 && r.SubRewardCount > 0, "season rank and a weekly reward");
        var e = Make(room, before: x => { x.Model.Features.Add(0x71); x.Model.Features.Add(0x93); });
        var parts = new (string Name, object C)[] { ("m_rewardIcon1", Child(e, "m_rewardIcon1")), ("m_rewardIcon2", Child(e, "m_rewardIcon2")), ("m_subTabButton4", Sub(e, "m_subTabButton4")) };
        // the movie's own data, as the frame-script tooltipData setter left it before any client text
        var fresh = Make(Room(r => r.GroupType > 0 && r.SeasonRankRewardId == 0 && r.SubRewardCount == 0 && !r.HasMissions, "a plain group room"));
        var before = parts.Select(p => (Data: e.Host.Get(p.C, "_tooltipData"), Fields: Fields(e, p.C))).ToArray();
        AddRecord(e, Rec(room.Id, subClears: 1));
        e.C.Refresh();
        for (int i = 0; i < parts.Length; i++)
        {
            var (name, c) = parts[i];
            Assert.That(Visible(e, c), Is.True, name + " shown");
            Assert.That(e.Host.Get(c, "_tooltipData"), Is.SameAs(before[i].Data), name + ": the same _tooltipData object");
            Assert.That(Fields(e, c), Is.EquivalentTo(before[i].Fields), name + ": the movie's fields stay");
            Assert.That(TooltipText(e, c), Is.Not.Empty.And.Not.EqualTo("null"), name + ": the client's text");
            TestContext.Out.WriteLine($"{name}: {string.Join(", ", before[i].Fields.Select(kv => kv.Key + "=" + kv.Value))}; text \"{TooltipText(e, c)}\"");
        }
        Assert.That(TooltipText(e, parts[2].C), Is.EqualTo(e.C.CommonText("s_dungeonRoom_seasonRankBar_tooltip")));
        // the season tab's authored data (className export_common_tooltip_tooltipText, align topLeft, onDelay 300) as the movie stores it
        var tab = Fields(e, parts[2].C);
        Assert.That(tab["tooltip"], Is.EqualTo("export_common_tooltip_tooltipText"));
        Assert.That(tab["onDelay"], Is.EqualTo("300"));
        Assert.That(tab, Is.EquivalentTo(Fields(fresh, Sub(fresh, "m_subTabButton4"))), "the season tab's fields are the movie's own");
    }

    /// <summary>
    /// UiHost's tooltip calls against the movie's UIComponent: SetTooltipText on a component with no _tooltipData sets tooltipData =
    /// {id: text} (asuicomponent.cpp:222) and registers the component with the TooltipManager once (RegisterTooltip, m_bTooltip,
    /// :247); SetTooltipOffset changes nothing without data (:240) and sets offsetX/offsetY with it; a null component is ignored.
    /// </summary>
    [Test]
    [GameData]
    public void UiHostTooltipCallsFollowTheClientComponent()
    {
        var e = Make(Any());
        // a movie component with no tooltip data the movie never registered (no rollOver listener)
        AsDisplayObject c = null;
        var queue = new Queue<AsDisplayObject>();
        queue.Enqueue((AsDisplayObject) e.Host.Child("m_dungeonInfo"));
        while (queue.Count > 0 && c == null)
        {
            var d = queue.Dequeue();
            if (e.Host.Has(d, "enableTooltip") && Rt.IsNullish(e.Host.Get(d, "_tooltipData")) && !Rt.ToBoolean(e.Host.Invoke(d, "hasEventListener", "rollOver")))
                c = d;
            if (d is AsContainer k) foreach (var x in k.Children) queue.Enqueue(x);
        }
        Assert.That(c, Is.Not.Null, "a component without tooltip data");
        var tm = e.Host.RT.GetClass("scaleform.ms2.manager.TooltipManager");
        bool Listens() => Rt.ToBoolean(e.Host.Invoke(c, "hasEventListener", "rollOver"));

        e.Host.SetTooltipOffset(c, 7, 9);
        Assert.That(Rt.IsNullish(e.Host.Get(c, "_tooltipData")), Is.True, "no offset without data");

        e.Host.SetTooltipText(c, "first");
        var data = e.Host.Get(c, "_tooltipData");
        Assert.That(Rt.ToString(e.Host.Get(data, "text")), Is.EqualTo("first"), "tooltipData = {id: text}");
        Assert.That(Rt.ToString(e.Host.Get(data, "tooltip")), Is.EqualTo("export_common_tooltip_tooltipText"), "the movie's defaults for an {id} data");
        Assert.That(Listens(), Is.True, "registered with the TooltipManager");

        e.Host.Invoke(tm, "unregisterMouseEvent", c);
        Assert.That(Listens(), Is.False);
        e.Host.SetTooltipText(c, "second");
        Assert.That(e.Host.Get(c, "_tooltipData"), Is.SameAs(data), "the existing data takes the text");
        Assert.That(Rt.ToString(e.Host.Get(data, "text")), Is.EqualTo("second"));
        Assert.That(Listens(), Is.False, "RegisterTooltip runs once per component");

        e.Host.SetTooltipOffset(c, 7, 9);
        Assert.That(Rt.ToNumber(e.Host.Get(data, "offsetX")), Is.EqualTo(7));
        Assert.That(Rt.ToNumber(e.Host.Get(data, "offsetY")), Is.EqualTo(9));

        Assert.DoesNotThrow(() => { e.Host.SetTooltipText(null, "x"); e.Host.SetTooltipOffset(null, 1, 1); e.Host.RegisterTooltip(null); });
    }

    /// <summary>GMS2 uidungeonroomdialog.cpp:697-703: the global version's season rank tab names the week day of the current season and has
    /// no text outside a season; the KMS version (no season hook) shows the common text as it is.</summary>
    [Test]
    [GameData]
    public void TheSeasonRankTabNamesTheDayOfTheSeasonInTheGlobalVersion()
    {
        var room = Room(r => r.GroupType > 0 && r.SeasonRankRewardId != 0, "a season rank reward");
        string raw = Tables().Common("s_dungeonRoom_seasonRankBar_tooltip");
        string Shown(Func<DungeonSeasonData> season)
        {
            var e = Make(room, before: x => x.C.Hooks.CurrentSeason = season);
            return Rt.ToString(e.Host.Get(e.Host.Get(Sub(e, "m_subTabButton4"), "_tooltipData"), "text"));
        }
        Assert.That(Shown(null), Is.EqualTo(raw));
        Assert.That(Shown(() => null), Is.EqualTo(""), "outside a season");
        var days = new HashSet<string>();
        for (int n = 1; n <= 7; n++)
        {
            string day = Tables().Common(0x55c + n - 1);
            Assert.That(day, Is.Not.Empty.And.Not.Null, "day " + n);
            Assert.That(days.Add(day), Is.True, "day " + n + " has its own name");
            string text = Shown(() => new DungeonSeasonData { DayOfWeeks = n });
            Assert.That(text, Is.EqualTo(ClientFormat.Format(raw, day)));
            Assert.That(text, Does.Not.Contain("{0}"));
            if (raw.Contains("{0}")) Assert.That(text, Does.Contain(day), "the global text has the day in it");
        }
        Assert.That(Shown(() => new DungeonSeasonData { DayOfWeeks = 0 }), Is.EqualTo(ClientFormat.Format(raw, "")), "a season without a day");
    }
}
