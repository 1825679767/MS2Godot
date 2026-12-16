using System;
using Ms2.Quest;
using Ms2.Net;

namespace Ms2.Ui.Hud;

/// <summary>How a room dungeon error is shown.</summary>
public enum RoomErrorKind
{
    /// <summary>Nothing is shown (a code the client's switch does not list asserts there; code 4 for a room the table lacks).</summary>
    None,
    /// <summary>FUN_140d73ff0(key): a plain message box of the common string by key.</summary>
    Box,
    /// <summary>ShowMessageBoxWithCallback(text, 0, callback): the box of a formatted text.</summary>
    CallbackBox,
    /// <summary>ShowMessageBox(text, 0, 0, ""): the box of a formatted text with the record's expire date.</summary>
    DateBox,
    /// <summary>FUN_1412752d0(key, 1) (@0x1412752d0): the text of the string key; with none it shows nothing, else ShowSystemNotice(text, 1, 1)
    /// (the centre notice and its chat copy).</summary>
    Notice,
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    SystemNotice,
    /// <summary>ShowLackExtraTicket(arg): a purchase prompt of the cash shop, handled by <see cref="PartyNotices.ShowLackExtraTicket"/>.</summary>
    Purchase,
}

/// <summary>The notice of a room dungeon error: its kind, the common string key (null for code 4) and the text.</summary>
public sealed record RoomErrorNotice(RoomErrorKind Kind, string Key, string Text);

/// <summary>
/// DungeonRecordManagerCli::OnError (@0x140b21310, dungeonrecordcli.cpp:323-441): the error code and its argument of the room
/// dungeon packet (0x1A, mode 0x12) to the notice the client shows. An unlisted code asserts in the client (:438) and shows nothing.
/// </summary>
public static class DungeonRoomErrorNotice
{
    /// <summary>The common string key of the plain-box codes and the codes that show a key's text, null for the rest.</summary>
    public static string KeyOf(int code) => code switch
    {
        1 => "s_room_party_err_not_chief",
        2 => "s_room_party_err_full_room",
        3 => "s_room_dungeon_error_invalidPartyOID",
        5 => "s_room_dungeon_reward_CantUseExtraReward",
        7 => "s_room_dungeon_max_reward_count",
        8 => "s_room_dungeon_expired",
        9 => "s_room_dungeon_commingSoon",
        0xa => "s_room_dungeon_canEnterOnDungeonMatch",
        0xb => "s_room_dungeon_canEnterTutorialField",
        0xc => "s_room_dungeon_canEnterDayOfWeeks",
        0xd => "s_room_dungeon_AlreadyChaosHall",
        0xe => "s_room_dungeon_AlreadyLapentaHall",
        0xf => "s_room_dungeon_AlreadyColosseumHall",
        0x10 => "s_room_dungeon_CantEnterInDungeon",
        0x11 => "s_room_dungeon_OverMaxUserCount",
        0x12 => "s_room_dungeon_UnderMinUserCount",
        0x13 => "s_room_dungeon_noRewardDayOfWeeks",
        0x14 => "s_room_dungeon_HasNotLimitItem",
        0x15 => "s_room_dungeon_NotAllowTime",
        0x16 => "s_room_dungeon_CantUseAtDungeonRoom",
        0x17 => "s_room_dungeon_notOpenTimeDungeon",
        0x18 => "s_room_dungeon_cannot_giveup_yet",
        0x19 => "s_room_dungeon_require_guild_partry",
        0x1a => "s_room_dungeon_require_guild_join_date",
        0x1b => "s_room_dungeon_shutdown_find_dungeon_helper",
        0x1c => "s_room_dungeon_is_not_open_period_date",
        0x1d => "s_room_dungeon_is_not_open_period",
        0x1e => "s_room_dungeon_cant_enter_in_partymember",
        0x1f => "s_room_dungeon_error_used_reset_united_reward",
        0x20 => "s_room_dungeon_error_still_have_united_reawrd",
        0x21 => "s_room_dungeon_error_shutdown_united_reawrd_reset",
        _ => null,
    };

    /// <summary>The kind of a code (<see cref="RoomErrorKind.None"/> for an unlisted one); code 4 is a date box when its room is known.</summary>
    public static RoomErrorKind KindOf(int code) => code switch
    {
        4 => RoomErrorKind.DateBox,
        6 => RoomErrorKind.Purchase,
        0x11 or 0x12 => RoomErrorKind.CallbackBox,
        0x13 => RoomErrorKind.Notice,
        0x1f or 0x20 or 0x21 => RoomErrorKind.SystemNotice,
        >= 1 and <= 0x1e => RoomErrorKind.Box,
        _ => RoomErrorKind.None,
    };

    /// <summary>Fallback plain-English notice shown for unlisted room dungeon error codes (or missing cooldown rows) instead of failing silently.</summary>
    public static string FallbackText(int code) =>
        $"Cannot enter dungeon (error {code.ToString(System.Globalization.CultureInfo.InvariantCulture)}).";

    /// <summary>
    /// The notice of an error. <paramref name="commonByKey"/> is GetStringCommonByKey (the ids of the client's compiled
    /// table are keys here: the two data sets number their common strings differently); <paramref name="expireOf"/> gives the expire date of the record of a room (DungeonRecordCli::GetExpire), null when the room
    /// table has no room of that id. Unlisted codes (dungeonrecordcli.cpp:438) and missing cooldown rooms return a fallback
    /// <see cref="RoomErrorKind.SystemNotice"/> (<see cref="FallbackText"/>) instead of failing silently.
    /// </summary>
    public static RoomErrorNotice Of(int code, int arg, Func<string, string> commonByKey, Func<uint, long?> expireOf)
    {
        var kind = KindOf(code);
        string key = KeyOf(code);
        switch (kind)
        {
            case RoomErrorKind.None:
                return new RoomErrorNotice(RoomErrorKind.SystemNotice, null, FallbackText(code));
            case RoomErrorKind.DateBox:
            {
                if (expireOf((uint)arg) is not { } expire)
                    return new RoomErrorNotice(RoomErrorKind.SystemNotice, null, FallbackText(code));
                // FormatStringId(0x9a2 = s_room_party_err_cooldown, FormatMonthDayWeekday(expire)).
                return new RoomErrorNotice(kind, CooldownKey, ClientFormat.Format(commonByKey(CooldownKey) ?? "", MonthDayWeekday(expire, commonByKey)));
            }
            case RoomErrorKind.Purchase:
                return new RoomErrorNotice(kind, null, null);
            case RoomErrorKind.CallbackBox:
                return new RoomErrorNotice(kind, key, ClientFormat.Format(commonByKey(key) ?? "", arg));
            default:
                return new RoomErrorNotice(kind, key, commonByKey(key) ?? "");
        }
    }

    /// <summary>
    /// DungeonRecordManagerCli::OnRewardNotice (@0x140b20e80, dungeonrecordcli.cpp:263-282): the system notice line of a kind, null for a
    /// kind the switch does not list. Kinds 1-3 are a common string by key; kind 4 formats
    /// s_room_dungeon_record_notify_change_expert with CStringTable::FUN_141811980(0x14, value), the dungeon room's name.
    /// </summary>
    public static string RewardNoticeText(int kind, int value, Func<string, string> commonByKey, Func<int, string> roomName) => kind switch
    {
        1 => commonByKey("s_room_dungeon_give_reward") ?? "",
        2 => commonByKey("s_room_dungeon_give_dungeonHelperReward") ?? "",
        3 => commonByKey("s_room_dungeon_reward_addExtraCount") ?? "",
        4 => ClientFormat.Format(commonByKey("s_room_dungeon_record_notify_change_expert") ?? "", roomName(value) ?? ""),
        _ => null,
    };

    /// <summary>Common string 0x9a2.</summary>
    public const string CooldownKey = "s_room_party_err_cooldown";

    static readonly string[] ShortWeekdayKeys =
    {
        "s_word_week_sun2", "s_word_week_mon2", "s_word_week_tue2", "s_word_week_wed2", "s_word_week_thu2", "s_word_week_fri2", "s_word_week_sat2",
    };

    /// <summary>
    /// FormatMonthDayWeekday (@0x140b8e9a0): FormatStringId(0x981 = s_common_date_week, month, day, the short weekday name), local time.
    /// The name is GetShortDayOfWeekName(CMsTime::GetDayOfWeek = tm_wday + 1), common strings 0x563..0x569 for Sunday..Saturday.
    /// </summary>
    public static string MonthDayWeekday(long time, Func<string, string> commonByKey)
    {
        var t = MsTime.LocalTm(time);
        string weekday = commonByKey(ShortWeekdayKeys[(int)t.DayOfWeek]) ?? "";
        return ClientFormat.Format(commonByKey("s_common_date_week") ?? "", t.Month, t.Day, weekday);
    }
}
