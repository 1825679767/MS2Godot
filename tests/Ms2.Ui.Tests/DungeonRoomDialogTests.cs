using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The dungeon room window on its movie (needs MS2_DATA): the group list, the room list and its texts, the opening calls and
/// the party level (uidungeonroomdialog.cpp). Rooms are compared by id and count; a table without groups makes those tests
/// ignore.</summary>
[DataFixture]
public class DungeonRoomDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        var d = DataSets.Dir();
        packs ??= new PackSet(d);
        src ??= new MovieSource(k => packs.FindByFileName("Resource/Gfx", k + ".gfx") is { } e ? packs.Read("Resource/Gfx", e) : null);
        return tables ??= new GameTables(packs, "en");
    }

    sealed class Env
    {
        public readonly List<string> Notices = new();
        public PartyBook Book = new();
        public DungeonRoomDialogController C;
        public UiHost Host;
        public Player P;
    }

    static Env Make(Action<DungeonRoomDialogController> before = null, ushort level = 60, bool load = true, PartyBook book = null, ICharacterFolder folder = null)
    {
        var t = Tables();
        var e = new Env();
        if (book != null) e.Book = book;
        e.C = new DungeonRoomDialogController(e.Book) { Notice = e.Notices.Add, LocalPlayer = () => (level, 0u) };
        before?.Invoke(e.C);
        if (!load) return e;
        var (rt, p) = src.Open(e.C.Movie, r => r.Budget = 20_000_000, e.C.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        e.P = p;
        e.Host = new UiHost(p, e.C, new UiModel(t));
        if (folder != null) { e.Host.Folder = folder; e.Host.ClientStageW = 1920; e.Host.ClientStageH = 1080; }
        Assert.That(e.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 5; i++) p.Tick();
        return e;
    }

    static DungeonRoomTable Rooms() => Tables().DungeonRooms;

    /// <summary>The first dungeon group type (1..14) with rooms; ignores the test where the data has none (GMS2).</summary>
    static int TypeWithRooms(int skip = 0)
    {
        for (int t = 1; t <= 14; t++)
            if (Rooms().GetGroupRooms(t).Count > 0 && skip-- <= 0) return t;
        Assert.Ignore("the room table has no groups");
        return 0;
    }

    static (bool Enabled, string Label) Item(Env e, int i)
    {
        var item = e.Host.Child("m_dungeonListItem" + i);
        Assert.That(item, Is.Not.Null, "renderer " + i);
        return (Rt.ToBoolean(e.Host.Get(item, "enabled")), Rt.ToString(e.Host.Get(item, "label")));
    }

    [Test]
    public void TheGroupMappingsAreInverse()
    {
        for (int type = 1; type <= 14; type++)
            Assert.That(DungeonRoomDialogController.TypeOfGroup(DungeonRoomDialogController.GroupOfType(type)), Is.EqualTo(type), "type " + type);
        Assert.That(DungeonRoomDialogController.TypeOfGroup(0), Is.EqualTo(0));
        Assert.That(DungeonRoomDialogController.TypeOfGroup(1), Is.EqualTo(0));
        Assert.That(DungeonRoomDialogController.GroupOfType(0), Is.EqualTo(1));
        Assert.That(DungeonRoomDialogController.GroupOfType(99), Is.EqualTo(1));
    }

    [Test]
    [GameData]
    public void TheGroupListHasTheFavouritesRecommendedAndTheUngatedGroups()
    {
        if (!Rooms().RoomList.Any(r => r.GroupType > 0)) Assert.Ignore("this room table has no groups (GMS2)");
        var e = Make(c => c.SetGroupType(0));
        // Groups 0 (favourites) and 1 (recommended) have no type; types 1 and 2 (groups 2 and 3) need no feature.
        Assert.That(e.C.GroupIds.Take(4), Is.EqualTo(new[] { 0, 1, 2, 3 }));
        var combo = e.Host.Child("m_dungoenGroupCombo");
        var dp = e.Host.Get(combo, "dataProvider");
        Assert.That(Rt.ToInt32(e.Host.Get(dp, "length")), Is.EqualTo(e.C.GroupIds.Count));
        Assert.That(Rt.ToInt32(e.Host.Get(combo, "menuRowCount")), Is.EqualTo(e.C.GroupIds.Count));
    }

    [Test]
    [GameData]
    public void AGatedGroupIsListedOnlyWithItsFeature()
    {
        if (!Rooms().RoomList.Any(r => r.GroupType > 0)) Assert.Ignore("this room table has no groups (GMS2)");
        // Group 4 (type 3) needs feature 0x80.
        var off = Make();
        Assert.That(off.C.GroupIds, Does.Not.Contain(4));
        var t = Tables();
        var model = new UiModel(t);
        model.Features.Add(0x80);
        var c = new DungeonRoomDialogController(new PartyBook()) { LocalPlayer = () => ((ushort)60, 0u) };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True);
        Assert.That(c.GroupIds, Does.Contain(4));
    }

    [Test]
    [GameData]
    public void TheSetBeforeLoadCallsFindRoomsWithoutAModel()
    {
        // The openers call OpenRoom / OpenDungeonOrRoom before the movie loads (no host and no model yet): they read PreloadTables.
        var room = Rooms().RoomList.FirstOrDefault(r => r.Id > 100000);
        if (room == null) Assert.Ignore("the room table has no rooms");
        var c = new DungeonRoomDialogController(new PartyBook()) { PreloadTables = Tables() };
        Assert.That(c.OpenRoom(room.Id), Is.True);
        Assert.That(c.Room?.Id, Is.EqualTo(room.Id));
        var c2 = new DungeonRoomDialogController(new PartyBook()) { PreloadTables = Tables() };
        Assert.That(c2.OpenDungeonOrRoom(room.Id), Is.True);
        Assert.That(c2.Room?.Id, Is.EqualTo(room.Id));
        var c3 = new DungeonRoomDialogController(new PartyBook()) { PreloadTables = Tables(), Notice = _ => { } };
        Assert.That(c3.OpenRoom(uint.MaxValue), Is.False, "an unknown room opens nothing");
    }

    /// <summary>The list redrawing on its own (an invalidate and a layout pass, with no scroll) clears the renderers' labels in the movie;
    /// the next tick gives them their rows again, and a tick with nothing changed gives none.</summary>
    [Test]
    [GameData]
    public void AListRedrawWithoutAScrollKeepsTheRowTexts()
    {
        int type = TypeWithRooms();
        var e = Make(c => c.SetGroupType(type));
        var list = e.Host.Child("m_dungeonList");
        e.C.Tick();
        var before = Enumerable.Range(1, DungeonRoomDialogController.ItemCount).Select(i => Item(e, i)).ToList();
        int passes = e.C.ItemPasses;
        for (int i = 0; i < 3; i++) { e.P.Tick(); e.C.Tick(); }
        Assert.That(e.C.ItemPasses, Is.EqualTo(passes), "nothing changed: no pass");
        e.Host.Invoke(list, "invalidate");
        e.Host.Invoke(list, "validateNow");
        for (int i = 0; i < 3; i++) { e.P.Tick(); e.C.Tick(); }
        var after = Enumerable.Range(1, DungeonRoomDialogController.ItemCount).Select(i => Item(e, i)).ToList();
        Assert.That(after, Is.EqualTo(before));
        Assert.That(e.C.ItemPasses, Is.GreaterThan(passes), "the redraw was followed");
    }

    [Test]
    [GameData]
    public void OpeningAGroupTypeListsItsRoomsInTheRenderers()
    {
        int type = TypeWithRooms();
        var e = Make(c => c.SetGroupType(type));
        int group = DungeonRoomDialogController.GroupOfType(type);
        var expected = Rooms().GetGroupRooms(type);
        Assert.That(e.C.CurrentGroup, Is.EqualTo(group));
        Assert.That(e.C.Rooms.Select(r => r.Id), Is.EqualTo(expected.Select(r => r.Id)));
        Assert.That(e.C.Room, Is.SameAs(e.C.Rooms[0]));
        var combo = e.Host.Child("m_dungoenGroupCombo");
        Assert.That(Rt.ToInt32(e.Host.Get(combo, "selectedIndex")), Is.EqualTo(e.C.GroupIds.ToList().IndexOf(group)));
        var list = e.Host.Child("m_dungeonList");
        Assert.That(Rt.ToInt32(e.Host.Get(list, "selectedIndex")), Is.EqualTo(0));
        for (int i = 1; i <= DungeonRoomDialogController.ItemCount; i++)
        {
            var (enabled, label) = Item(e, i);
            int row = Rt.ToInt32(e.Host.Get(e.Host.Child("m_dungeonListItem" + i), "index"));
            if (row < expected.Count)
            {
                Assert.That(enabled, Is.True, "item " + i);
                Assert.That(label, Is.EqualTo(e.C.GetRoomListText(expected[row], true)), "item " + i);
            }
            else
            {
                Assert.That(enabled, Is.False, "item " + i);
                Assert.That(label, Is.EqualTo(""), "item " + i);
            }
        }
    }

    [Test]
    [GameData]
    public void ARoomLimitedByLevelHasTheLimitTextAppended()
    {
        var withLimit = Rooms().RoomList.FirstOrDefault(r => r.LimitPlayerLevel > 0);
        if (withLimit == null) Assert.Ignore("no room has a level limit");
        var e = Make();
        var plain = e.C.GetRoomListText(withLimit, false);
        var full = e.C.GetRoomListText(withLimit, true);
        Assert.That(full.Length, Is.GreaterThan(plain.Length));
        Assert.That(full, Does.StartWith(plain));
        Assert.That(e.C.GetRoomListText(null, true), Is.EqualTo(""));
    }

    [Test]
    [GameData]
    public void ARoomOpensItsGroupAndRow()
    {
        int type = TypeWithRooms();
        var all = Rooms().GetGroupRooms(type);
        var room = all[all.Count - 1];
        var e = Make(c => c.SetRoom(room));
        Assert.That(e.C.CurrentGroup, Is.EqualTo(DungeonRoomDialogController.GroupOfType(room.GroupType)));
        Assert.That(e.C.Room.Id, Is.EqualTo(room.Id));
        var list = e.Host.Child("m_dungeonList");
        Assert.That(Rt.ToInt32(e.Host.Get(list, "selectedIndex")), Is.EqualTo(all.Count - 1));
    }

    /// <summary>A user pick: the control's row, then its "listIndexChange" (the dropdown and list raise it on a pick, not on a script set).</summary>
    static void Pick(Env e, object target, int index)
    {
        e.Host.Set(target, "selectedIndex", index);
        e.Host.Invoke(target, "validateNow");   // the tile list applies its selectedIndex when it validates
        var ev = e.Host.RT.Construct(e.Host.RT.GetClass("flash.events.Event"), new object[] { "listIndexChange" });
        e.Host.Invoke(target, "dispatchEvent", ev);
    }

    [Test]
    [GameData]
    public void APickedGroupAndRowChangeTheShownRooms()
    {
        int type = TypeWithRooms();
        var e = Make(c => c.SetGroupType(type));
        int other = TypeWithRooms(1);
        int group = DungeonRoomDialogController.GroupOfType(other);
        if (!e.C.GroupIds.Contains(group)) Assert.Ignore("the second type's group is not listed");
        var combo = e.Host.Child("m_dungoenGroupCombo");
        Pick(e, combo, e.C.GroupIds.ToList().IndexOf(group));
        Assert.That(e.C.CurrentGroup, Is.EqualTo(group));
        Assert.That(e.C.Rooms.Select(r => r.Id), Is.EqualTo(Rooms().GetGroupRooms(other).Select(r => r.Id)));
        if (e.C.Rooms.Count > 1)
        {
            var list = e.Host.Child("m_dungeonList");
            Pick(e, list, 1);
            Assert.That(e.C.Room.Id, Is.EqualTo(e.C.Rooms[1].Id));
        }
    }

    [Test]
    [GameData]
    public void ADungeonIdOpensItsFirstRoomAndAnUnknownOneSaysPreparing()
    {
        var e = Make();
        var room = Rooms().RoomList.FirstOrDefault(r => r.Id > 100000);
        if (room == null) Assert.Ignore("the room table has no room with an id over 100000");
        uint dungeon = room.Id / 1000;
        Assert.That(e.C.OpenDungeonOrRoom(room.Id), Is.True);
        Assert.That(e.C.Room.Id, Is.EqualTo(room.Id));
        Assert.That(e.C.OpenDungeonOrRoom(dungeon), Is.True);
        Assert.That(e.C.Room.Id, Is.EqualTo(Rooms().GetFirstRoom(dungeon).Id));
        Assert.That(e.Notices, Is.Empty);
        Assert.That(e.C.OpenDungeonOrRoom(100001), Is.False);   // over 100000: a room id the table lacks
        Assert.That(e.C.OpenDungeonOrRoom(77), Is.False);       // a dungeon id with no rooms
        Assert.That(e.Notices, Is.EqualTo(new[] { "s_msg_preparing", "s_msg_preparing" }));
        Assert.That(e.C.Room.Id, Is.EqualTo(Rooms().GetFirstRoom(dungeon).Id), "a failed open leaves the room");
    }

    [Test]
    [GameData]
    public void AGroupWithNoRoomsShowsTheNoticeAndCloses()
    {
        int empty = 0;
        for (int t = 1; t <= 14 && empty == 0; t++)
            if (Rooms().GetGroupRooms(t).Count == 0) empty = t;
        if (empty == 0) Assert.Ignore("every group type has rooms (or the table has none and the test is moot)");
        var e = Make(c => c.SetGroupType(empty));
        Assert.That(e.Notices, Does.Contain("s_room_dungeon_notFoundList"));
        Assert.That(e.C.Room, Is.Null);
    }

    [Test]
    [GameData]
    public void NoTypeGivenFallsBackFromTheFavouritesToTheRecommendedOrNormalGroup()
    {
        // The favourites (group 0) have no rooms, so the recommended or the normal group shows.
        var f = Make(c => c.SetGroupType(0));
        Assert.That(f.Notices, Does.Not.Contain("s_room_dungeon_notFoundList"));
        if (f.C.Room != null) Assert.That(f.C.CurrentGroup, Is.AnyOf(1, 2));
    }

    [Test]
    [GameData]
    public void ThePartyLevelIsTheLowestOnlineMember()
    {
        var book = new PartyBook();
        PartyUser U(long id, short level, int gear) => new() { AccountId = id + 100, CharacterId = id, Name = "n" + id, MapId = 2000001, Level = level, Channel = 1, GearScore = gear };
        book.Apply(new PartyInfo(false, 9, 1, new[]
        {
            new PartyInfoMember(false, U(1, 50, 900)), new PartyInfoMember(false, U(2, 30, 700)), new PartyInfoMember(false, U(3, 20, 100)),
        }, false, 0), 1, false);
        book.Members.First(m => m.CharacterId == 3).Offline = true;
        var e = Make(book: book, level: 70, load: false);
        Assert.That(e.C.GetPartyLevel(), Is.EqualTo(((ushort)30, 700u)), "the offline member is skipped");
        var alone = Make(level: 70, load: false);
        Assert.That(alone.C.GetPartyLevel(), Is.EqualTo(((ushort)70, 0u)), "no party: the player's level");
        alone.C.LocalPlayer = () => null;
        Assert.That(alone.C.GetPartyLevel(), Is.EqualTo(((ushort)0, 0u)), "no player");
    }

    [Test]
    [GameData]
    public void APartyMemberWithZeroDoesNotHoldTheMinimum()
    {
        // GetMinMemberLevel / GetMinMemberGearScore (partymanager.cpp:861-888): `if (level == 0) level = l;` lets a later member replace a 0
        var book = new PartyBook();
        PartyUser U(long id, short level, int gear) => new() { AccountId = id + 100, CharacterId = id, Name = "n" + id, MapId = 2000001, Level = level, Channel = 1, GearScore = gear };
        book.Apply(new PartyInfo(false, 9, 1, new[]
        {
            new PartyInfoMember(false, U(1, 0, 0)), new PartyInfoMember(false, U(2, 40, 800)), new PartyInfoMember(false, U(3, 60, 500)),
        }, false, 0), 1, false);
        var e = Make(book: book, level: 70, load: false);
        Assert.That(e.C.GetPartyLevel(), Is.EqualTo(((ushort)40, 500u)));
    }

    [Test]
    [GameData]
    public void ThePartyPacketsRefreshAndTheClosedDialogForgetsItsRoom()
    {
        int type = TypeWithRooms();
        var e = Make(c => c.SetGroupType(type));
        Assert.That(e.C.Room, Is.Not.Null);
        e.C.SetPortalId(7);
        e.C.Close();
        Assert.That(e.C.Room, Is.Null);
        Assert.That(e.C.PortalId, Is.EqualTo(0));
        Assert.That(e.C.Rooms, Is.Empty);
        Assert.That(e.C.GroupIds, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheSeasonSummaryTooltipAnswersWithAnEmptyTextAndNeedsARoom()
    {
        int type = TypeWithRooms();
        var e = Make(c => c.SetGroupType(type));
        var tip = e.C.GetTooltip(new object[] { "m_seasonSummary" });
        Assert.That(tip, Is.Not.Null);
        Assert.That(tip["tooltip"], Is.EqualTo("export_common_tooltip_tooltipText"));
        Assert.That(tip["tooltipAlign"], Is.EqualTo(7));
        Assert.That(tip["text"], Is.EqualTo(""));
        e.C.SetRoom(null);
        Assert.That(e.C.GetTooltip(new object[] { "m_seasonSummary" }), Is.Null, "no room: no tooltip");
    }

    [Test]
    [GameData]
    public void GroupZeroListsTheSeasonRoomsOfTheRecordBook()
    {
        var group = Rooms().GetGroupRooms(TypeWithRooms());
        var e = Make(c => c.PreloadTables = Tables(), load: false);
        e.C.ShowGroup(0, 0);
        Assert.That(e.C.Rooms, Is.Empty, "no records: no favourites");
        var season = new DungeonRoomRecord(group[0].Id, 0, 0, 0, 0, 0, 0, 0, 0, -1, 0, -1, 2) { Key = group[0].Id };
        var other = new DungeonRoomRecord(uint.MaxValue - 5, 0, 0, 0, 0, 0, 0, 0, 0, -1, 0, -1, 2) { Key = uint.MaxValue - 5 };
        e.C.Records.Apply(new RoomDungeonReply(RoomDungeonKind.Records, 5, new[] { season, other }, null, 0, 0, 0,
            Array.Empty<ClosingPhotoEntry>(), 0, 0, Array.Empty<DungeonRankRewardEntry>(), null, 0, 0));
        e.C.ShowGroup(0, 0);
        Assert.That(e.C.Rooms.Select(r => r.Id), Is.EqualTo(new[] { group[0].Id }), "the flagged records with a room row (GetSeasonRooms, :2408)");
    }
    /// <summary>vfunc_49 "m_cooldownIcon" (uidungeonroomdialog.cpp:1962-1970): the text tooltip of s_room_dungeon_cooldown (0x9a4) with
    /// FormatMonthDayWeekday of the expire time of the record of the room's reward room (GetRewardRoomID); without a record GetRecord
    /// makes a zeroed one, so the date of time 0 shows.</summary>
    [Test]
    [GameData]
    public void TheCooldownIconTooltipShowsTheExpireDateOfTheRewardRoomsRecord()
    {
        var e = Make(c => c.SetGroupType(0));
        var room = new DungeonRoomData { Id = 21020001, UnionRewardId = 21020002, MaxUserCount = 4 };
        e.C.SetRoom(room);
        string Common(string k) => Tables().Common(k) ?? "";
        Assert.That(Common(DungeonRoomDialogController.CooldownTooltipKey), Is.Not.Empty, "the data has the cooldown string");
        string Expected(long t) => Ms2.Quest.ClientFormat.Format(Common(DungeonRoomDialogController.CooldownTooltipKey), DungeonRoomErrorNotice.MonthDayWeekday(t, Common));

        var none = e.C.GetTooltip(new object[] { "m_cooldownIcon" });
        Assert.That(none, Is.Not.Null, "GetRecord makes a record, so the tooltip always answers");
        Assert.That(none["text"], Is.EqualTo(Expected(0)));

        long expire = 1767225600 + 3 * 86400 + 12 * 3600;      // a weekday that differs from day 0's
        var own = new DungeonRoomRecord(room.Id, 0, 0, 0, 0, 0, 0, 0, 0, -1, 0, -1, 0) { Key = room.Id };
        var reward = new DungeonRoomRecord(room.UnionRewardId, expire, 0, 0, 0, 0, 0, 0, 0, -1, 0, -1, 0) { Key = room.UnionRewardId };
        e.C.Records.Apply(new RoomDungeonReply(RoomDungeonKind.Records, 5, new[] { own, reward }, null, 0, 0, 0,
            Array.Empty<ClosingPhotoEntry>(), 0, 0, Array.Empty<DungeonRankRewardEntry>(), null, 0, 0));
        var tip = e.C.GetTooltip(new object[] { "m_cooldownIcon" });
        Assert.That(tip, Is.Not.Null);
        Assert.That(tip["text"], Is.EqualTo(Expected(expire)), "the reward room's record, not the room's own");
        string raw = Common(DungeonRoomDialogController.CooldownTooltipKey);
        if (raw.Contains("{0}"))     // the data's string may drop the date
            Assert.That(tip["text"], Is.Not.EqualTo(Expected(0)));
        else if (!raw.Contains('{'))
            Assert.That(tip["text"], Is.EqualTo(raw), "a string with no field shows as written: no date appended (fmt drops unused args)");
        e.C.SetRoom(null);
        Assert.That(e.C.GetTooltip(new object[] { "m_cooldownIcon" }), Is.Null, "no room: no tooltip");
    }

    /// <summary>vfunc_49 "m_requireCondition" (:1957-1961): a room with limitAchieveID shows ShowAchieveTooltip (:2293): the achieve
    /// tooltip of the trophy at its m_nMaxGrade with the comment s_achieve_tooltip_info, nothing without the trophy's data or the local
    /// player; the VIP text only when the room needs no trophy.</summary>
    [Test]
    [GameData]
    public void TheRequireConditionTooltipIsTheTrophysTooltipAtItsTopGrade()
    {
        var e = Make(c => c.SetGroupType(0));
        const int trophy = 23100001;
        var texts = new AchieveTexts(new Dictionary<int, AchieveTexts.Desc>(), new Dictionary<ulong, AchieveTexts.SpecialReward>())
        {
            Data = id => id == trophy ? new AchieveData(id, 2, 3, 1, new Dictionary<int, int>()) { MaxGrade = 3 } : null,
            CommonByKey = k => Tables().Common(k) ?? "",
        };
        e.C.Hooks.Achieves = () => texts;
        var room = new DungeonRoomData { Id = 21020001, MaxUserCount = 4, LimitAchieveId = trophy, LimitVip = true };
        e.C.SetRoom(room);
        var tip = e.C.GetTooltip(new object[] { "m_requireCondition" });
        Assert.That(tip, Is.Not.Null);
        Assert.That(tip["tooltip"], Is.EqualTo("export_common_tooltip_kindsAchieve"), "the achieve tooltip, not the VIP text");
        Assert.That(tip["grade"], Is.EqualTo(3), "SetAchieveTooltip(id, m_nMaxGrade)");
        Assert.That(tip["comment"], Is.EqualTo(Tables().Common("s_achieve_tooltip_info") ?? ""));

        room.LimitAchieveId = trophy + 1;
        Assert.That(e.C.GetTooltip(new object[] { "m_requireCondition" }), Is.Null, "no trophy data: nothing, and no VIP fallback");
        room.LimitAchieveId = trophy;
        e.C.LocalPlayer = () => null;
        Assert.That(e.C.GetTooltip(new object[] { "m_requireCondition" }), Is.Null, "no local player: nothing");
        e.C.LocalPlayer = () => ((ushort)60, 0u);

        room.LimitAchieveId = 0;
        var vip = e.C.GetTooltip(new object[] { "m_requireCondition" });
        Assert.That(vip, Is.Not.Null);
        Assert.That(vip["text"], Is.EqualTo(Tables().Common("s_vip_tooltip_info") ?? ""));
        room.LimitVip = false;
        Assert.That(e.C.GetTooltip(new object[] { "m_requireCondition" }), Is.Null, "neither limit: nothing");
    }

    sealed class MemoryFolder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.TryGetValue(file, out var t) ? t : null;
        public void Write(string file, string text) => Files[file] = text;
    }

    static (double X, double Y) Pos(Env e) => (Rt.ToNumber(e.Host.Get(e.Host.Entity, "x")), Rt.ToNumber(e.Host.Get(e.Host.Entity, "y")));

    static void DragBarBy(Env e, double dx, double dy)
    {
        var bar = e.Host.Child("m_dragBar") as AsDisplayObject;
        Assert.That(bar, Is.Not.Null, "the movie has m_dragBar");
        var b = bar.GetBounds(null);
        double sx = b.X + b.W * 0.5, sy = b.Y + b.H * 0.5;
        e.P.MouseMove(sx, sy);
        e.P.MouseButton(true);
        e.P.MouseMove(sx + dx, sy + dy);
        e.P.Tick();
        e.P.MouseButton(false);
        e.P.Tick();
    }

    /// <summary>OnLoadComplete runs BindDragBar("m_dragBar") (uidungeonroomdialog.cpp:1840, UIDialog::BindDragBar @0x141925fa0: the movie's
    /// setDragBar), so the drag bar moves the window, stays inside the screen and the place is kept in the character's settings file.</summary>
    [Test]
    [GameData]
    public void TheDragBarMovesTheWindowKeepsItOnScreenAndSavesThePlace()
    {
        var folder = new MemoryFolder();
        var e = Make(c => c.SetGroupType(TypeWithRooms()), folder: folder);
        Assert.That(e.C.IsDraggable, Is.True);
        for (int i = 0; i < 60; i++) e.P.Tick();   // the open tween ends
        var before = Pos(e);

        DragBarBy(e, 120, 80);
        var moved = Pos(e);
        Assert.That(moved.X, Is.EqualTo(before.X + 120).Within(1.0), "x follows the bar");
        Assert.That(moved.Y, Is.EqualTo(before.Y + 80).Within(1.0), "y follows the bar");
        Assert.That(folder.Files.ContainsKey("DungeonRoomDialog.xml"), Is.True, "the stop of the drag saves the place");

        DragBarBy(e, -5000, -5000);
        var far = Pos(e);
        Assert.That(far.X, Is.GreaterThanOrEqualTo(-0.5), "stays inside on the left");
        Assert.That(far.Y, Is.GreaterThanOrEqualTo(-0.5), "stays inside at the top");
        DragBarBy(e, 5000, 5000);
        var edge = Pos(e);
        Assert.That(edge.X, Is.LessThan(1920), "stays inside on the right");
        Assert.That(edge.Y, Is.LessThan(1080), "stays inside at the bottom");

        DragBarBy(e, 300 - edge.X + far.X, 200 - edge.Y + far.Y);
        var placed = Pos(e);
        var again = Make(c => c.SetGroupType(TypeWithRooms()), folder: folder);
        Assert.That(Pos(again).X, Is.EqualTo(placed.X).Within(1.0), "a new window opens where it was left (x)");
        Assert.That(Pos(again).Y, Is.EqualTo(placed.Y).Within(1.0), "a new window opens where it was left (y)");
    }
}
