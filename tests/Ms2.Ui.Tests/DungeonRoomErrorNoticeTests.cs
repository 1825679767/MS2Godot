using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;
using static Ms2.Ui.Hud.RoomErrorKind;

namespace Ms2.Ui.Tests;

/// <summary>DungeonRecordManagerCli::OnError (dungeonrecordcli.cpp:323-441): every error code of the room dungeon packet shows its notice.</summary>
[DataFixture]
public class DungeonRoomErrorNoticeTests
{
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables() => tables ??= new GameTables(new PackSet(DataSets.Dir()), "en");

    static RoomErrorNotice Of(int code, int arg = 0, long? expire = null)
    {
        var t = Tables();
        return DungeonRoomErrorNotice.Of(code, arg, k => t.Common(k) ?? "", _ => expire);
    }

    // The plain boxes (FUN_140d73ff0(key)): the key, a box, and a text both data sets carry.
    [TestCase(1, "s_room_party_err_not_chief")]
    [TestCase(2, "s_room_party_err_full_room")]
    [TestCase(3, "s_room_dungeon_error_invalidPartyOID")]
    [TestCase(5, "s_room_dungeon_reward_CantUseExtraReward")]
    [TestCase(7, "s_room_dungeon_max_reward_count")]
    [TestCase(8, "s_room_dungeon_expired")]
    [TestCase(9, "s_room_dungeon_commingSoon")]
    [TestCase(0xa, "s_room_dungeon_canEnterOnDungeonMatch")]
    [TestCase(0xb, "s_room_dungeon_canEnterTutorialField")]
    [TestCase(0xc, "s_room_dungeon_canEnterDayOfWeeks")]
    [TestCase(0xd, "s_room_dungeon_AlreadyChaosHall")]
    [TestCase(0xe, "s_room_dungeon_AlreadyLapentaHall")]
    [TestCase(0xf, "s_room_dungeon_AlreadyColosseumHall")]
    [TestCase(0x10, "s_room_dungeon_CantEnterInDungeon")]
    [TestCase(0x14, "s_room_dungeon_HasNotLimitItem")]
    [TestCase(0x15, "s_room_dungeon_NotAllowTime")]
    [TestCase(0x16, "s_room_dungeon_CantUseAtDungeonRoom")]
    [TestCase(0x17, "s_room_dungeon_notOpenTimeDungeon")]
    [TestCase(0x18, "s_room_dungeon_cannot_giveup_yet")]
    [TestCase(0x19, "s_room_dungeon_require_guild_partry")]
    [TestCase(0x1a, "s_room_dungeon_require_guild_join_date")]
    [TestCase(0x1b, "s_room_dungeon_shutdown_find_dungeon_helper")]
    [TestCase(0x1c, "s_room_dungeon_is_not_open_period_date")]
    [TestCase(0x1d, "s_room_dungeon_is_not_open_period")]
    [TestCase(0x1e, "s_room_dungeon_cant_enter_in_partymember")]
    [GameData]
    public void ACodeOfThePlainListShowsItsKeysTextInABox(int code, string key)
    {
        var n = Of(code, 5);
        Assert.That(n.Kind, Is.EqualTo(Box));
        Assert.That(n.Key, Is.EqualTo(key));
        Assert.That(n.Text, Is.Not.Empty, "the text of " + key);
        Assert.That(n.Text, Is.EqualTo(Tables().Common(key)));
    }

    // 0x11 and 0x12 format the room's user count into a box with a callback.
    [TestCase(0x11, "s_room_dungeon_OverMaxUserCount")]
    [TestCase(0x12, "s_room_dungeon_UnderMinUserCount")]
    [GameData]
    public void TheUserCountCodesFormatTheCountIntoTheirBox(int code, string key)
    {
        var n = Of(code, 4);
        Assert.That(n.Kind, Is.EqualTo(CallbackBox));
        Assert.That(n.Key, Is.EqualTo(key));
        Assert.That(Tables().Common(key), Does.Contain("{0}"), "the format of " + key);
        Assert.That(n.Text, Does.Contain("4").And.Not.Contain("{0}"));
    }

    // 0x13 is a notice line (FUN_1412752d0(key, 1)).
    [Test]
    [GameData]
    public void TheNoRewardDayCodeIsANotice()
    {
        var n = Of(0x13);
        Assert.That(n.Kind, Is.EqualTo(Notice));
        Assert.That(n.Key, Is.EqualTo("s_room_dungeon_noRewardDayOfWeeks"));
        Assert.That(n.Text, Is.Not.Empty);
    }

    // 4 shows the record's expire date in common string 0x9a2.
    [Test]
    [GameData]
    public void TheCooldownCodeShowsTheRecordsExpireDateAndWeekday()
    {
        // Tuesday 2023-11-14 in the local time (UTC until the server sends a zone).
        var n = Of(4, 5, 1_700_000_000);
        Assert.That(n.Kind, Is.EqualTo(DateBox));
        Assert.That(n.Key, Is.EqualTo("s_room_party_err_cooldown"));
        Assert.That(n.Text, Is.Not.Empty.And.Not.Contain("{"));
        // The date text itself: month, day and the Tuesday name.
        var date = DungeonRoomErrorNotice.MonthDayWeekday(1_700_000_000, k => Tables().Common(k) ?? "");
        Assert.That(date, Does.Contain("11").And.Contain("14").And.Contain(Tables().Common("s_word_week_tue2")));
        Assert.That(Tables().Common("s_word_week_tue2"), Is.Not.Empty);
    }

    [Test]
    [GameData]
    public void TheCooldownCodeOfARoomTheTableLacksShowsFallbackSystemNotice()
    {
        var t = Tables();
        var n = DungeonRoomErrorNotice.Of(4, 99999999, k => t.Common(k) ?? "", _ => null);
        Assert.That(n.Kind, Is.EqualTo(SystemNotice));
        Assert.That(n.Text, Is.EqualTo("Cannot enter dungeon (error 4)."));
    }

    // 6 is the extra ticket purchase prompt (ShowLackExtraTicket, tested below).
    [Test]
    [GameData]
    public void TheLackExtraTicketCodeIsAPurchasePrompt()
    {
        Assert.That(Of(6, 30000001).Kind, Is.EqualTo(Purchase));
    }

    [TestCase(0x1f, "s_room_dungeon_error_used_reset_united_reward")]
    [TestCase(0x20, "s_room_dungeon_error_still_have_united_reawrd")]
    [TestCase(0x21, "s_room_dungeon_error_shutdown_united_reawrd_reset")]
    [GameData]
    public void TheUnitedRewardCodesAreSystemNotices(int code, string key)
    {
        var n = Of(code);
        Assert.That(n.Kind, Is.EqualTo(SystemNotice));
        Assert.That(n.Text, Is.EqualTo(Tables().Common(key) ?? ""));   // a data set without the key shows an empty line
    }

    [TestCase(0)]
    [TestCase(0x22)]
    [TestCase(99)]
    [TestCase(-1)]
    [GameData]
    public void ACodeTheClientsSwitchDoesNotListShowsFallbackSystemNotice(int code)
    {
        var n = Of(code);
        Assert.That(n.Kind, Is.EqualTo(SystemNotice));
        Assert.That(n.Key, Is.Null);
        Assert.That(n.Text, Is.EqualTo($"Cannot enter dungeon (error {code})."));
        var notices = new List<string>();
        var p = new PartyNotices { Tables = Tables(), Notice = notices.Add };
        p.OnRoomDungeonError(code, 0);
        Assert.That(notices, Is.EqualTo(new[] { $"Cannot enter dungeon (error {code})." }));
    }

    // The party notices show each kind the way the client does.
    [TestCase(1, "box")]
    [TestCase(0x11, "box")]
    [TestCase(0x13, "notice")]
    [TestCase(4, "box")]
    [TestCase(6, "")]    // room 3 is not in the room table: nothing
    [GameData]
    public void ThePartyNoticesRouteEachKind(int code, string where)
    {
        var shown = new List<string>(); var notices = new List<string>();
        var n = new PartyNotices { Tables = Tables(), ShowBox = b => shown.Add(b.Msg), Notice = notices.Add, RoomExpire = _ => 1_700_000_000 };
        n.OnRoomDungeonError(code, 3);
        Assert.That(shown.Count, Is.EqualTo(where == "box" ? 1 : 0));
        Assert.That(notices.Count, Is.EqualTo(where == "notice" ? 1 : 0));
        if (where == "box") Assert.That(shown[0], Is.Not.Empty);
    }

    // FUN_1412752d0 (@0x1412752d0) shows nothing for a key with no text; the system notice codes pass their text on as they are.
    [Test]
    public void ANoticeByKeyWithNoTextShowsNothing()
    {
        var notices = new List<string>();
        var n = new PartyNotices { Notice = notices.Add };            // no tables: every key has no text
        n.OnRoomDungeonError(0x13, 3);
        Assert.That(notices, Is.Empty);
    }

    // OnRewardNotice (dungeonrecordcli.cpp:263): kinds 1-3 are a key, kind 4 names the room, any other kind shows nothing.
    [Test]
    [GameData]
    public void TheRewardNoticeKindsAreKeysAndTheExpertChangeNamesTheRoom()
    {
        var t = Tables();
        string C(string k) => t.Common(k) ?? "";
        string Name(int id) => "room" + id;
        Assert.That(DungeonRoomErrorNotice.RewardNoticeText(1, 0, C, Name), Is.EqualTo(C("s_room_dungeon_give_reward")));
        Assert.That(DungeonRoomErrorNotice.RewardNoticeText(2, 0, C, Name), Is.EqualTo(C("s_room_dungeon_give_dungeonHelperReward")));
        Assert.That(DungeonRoomErrorNotice.RewardNoticeText(3, 0, C, Name), Is.EqualTo(C("s_room_dungeon_reward_addExtraCount")));
        var four = DungeonRoomErrorNotice.RewardNoticeText(4, 20000001, C, Name);
        Assert.That(four, Is.Not.Null);
        Assert.That(four, Does.Contain("room20000001"));          // the formatted name, not the raw template
        Assert.That(four, Is.Not.EqualTo(C("s_room_dungeon_record_notify_change_expert")));
        Assert.That(DungeonRoomErrorNotice.RewardNoticeText(0, 0, C, Name), Is.Null);
        Assert.That(DungeonRoomErrorNotice.RewardNoticeText(5, 0, C, Name), Is.Null);
    }

    // ShowLackExtraTicket (dungeonrecordcli.cpp:665): every room of the table, by its coupon.
    [Test]
    [GameData]
    public void TheLackExtraTicketOfEveryRoomIsTheNoticeOrTheTicketBox()
    {
        var t = Tables();
        var rooms = t.DungeonRooms.GetRoomsForLevel(120, uint.MaxValue);
        Assert.That(rooms, Is.Not.Empty);
        int box = 0, notice = 0;
        foreach (var room in rooms)
        {
            var shown = new List<MessageBoxData>(); var notices = new List<string>();
            var n = new PartyNotices { Tables = t, ShowBox = shown.Add, Notice = notices.Add };
            n.OnRoomDungeonError(6, (int)room.Id);
            if (t.DungeonRooms.CanBuyCouponInMeratMarket(room))
            {
                box++;
                Assert.That(notices, Is.Empty, $"room {room.Id}");
                Assert.That(shown.Count, Is.EqualTo(1), $"room {room.Id}");
                Assert.That(shown[0].Type, Is.EqualTo(1));
                string item = t.ItemName((int)t.DungeonRooms.CouponBaseItemId(room));
                Assert.That(shown[0].Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(t.Common("s_dungeonRoom_lack_extra_ticket") ?? "", item)));
            }
            else
            {
                notice++;
                Assert.That(shown, Is.Empty, $"room {room.Id}");
                Assert.That(notices, Is.EqualTo(new[] { t.Common(0x31) }), $"room {room.Id}");
            }
        }
        TestContext.Out.WriteLine($"rooms {rooms.Count}: ticket box {box}, notice {notice}");
    }

    [Test]
    [GameData]
    public void TheLackExtraTicketOfAnUnknownRoomShowsNothing()
    {
        var shown = new List<MessageBoxData>(); var notices = new List<string>();
        var n = new PartyNotices { Tables = Tables(), ShowBox = shown.Add, Notice = notices.Add };
        n.OnRoomDungeonError(6, 99999999);
        Assert.That(shown, Is.Empty);
        Assert.That(notices, Is.Empty);
    }

    // The box's yes (CUIService::FUN_141add880, uiservice.cpp:1437-1451 -> UIMeratMarketDialog::SearchByText / RunQuery,
    // uimeratmarketdialog.cpp:5216-5231, 6551-6560): searches for the item name (opening 0x4ec1 on tab 8 even when closed); no does nothing.
    [Test]
    [GameData]
    public void TheTicketBoxYesSearchesMarketEvenWhenClosedAndNoDoesNothing()
    {
        var t = Tables();
        var room = t.DungeonRooms.GetRoomsForLevel(120, uint.MaxValue).FirstOrDefault(r => t.DungeonRooms.CanBuyCouponInMeratMarket(r));
        if (room == null) Assert.Ignore("no room with a coupon bought in the merat market");
        var searched = new List<string>(); int opened = 0; MessageBoxData shown = null;
        var n = new PartyNotices { Tables = t, ShowBox = b => shown = b, OpenMeratMarket = () => opened++, SearchMeratMarket = searched.Add };
        n.OnRoomDungeonError(6, (int)room.Id);
        Assert.That(shown.Callback(1, shown), Is.True);
        Assert.That(searched, Is.Empty);
        Assert.That(opened, Is.EqualTo(0));
        Assert.That(shown.Callback(0, shown), Is.True);
        Assert.That(searched, Is.EqualTo(new[] { t.ItemName((int)t.DungeonRooms.CouponBaseItemId(room)) }));
        Assert.That(opened, Is.EqualTo(0));
    }
}
