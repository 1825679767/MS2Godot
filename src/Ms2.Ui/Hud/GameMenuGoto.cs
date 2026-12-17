using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// The game menu entries that go somewhere or restart something, and the decisions of their clicks (UIGameMenuDialog,
/// client/ms2/uigamemenudialog.cpp): the three beauty entries (FUN_14193e2e0 @0x14193e2e0, :2399-2420), the epic restart entry
/// (FUN_14193c000 @0x14193c000, :1946-1966) and the sky fortress entry (FUN_14193d030 @0x14193d030, :2100-2110). The HUD shows the
/// notices and boxes and sends the packets (HudScene.GameMenuGoto); this holds what each click decides.
/// </summary>
public static class GameMenuGoto
{
    /// <summary>The map types the beauty entries pass: FUN_14193bf70 hair 1, FUN_14193bfa0 skin 3, FUN_14193bfd0 item 5 (the same kinds as the beauty list's
    /// hair, face and coloring buttons).</summary>
    public const int BeautyHair = 1, BeautySkin = 3, BeautyItem = 5;

    /// <summary>The map type of a beauty entry's handler, 0 for another action.</summary>
    public static int BeautyMapType(string action) => action switch
    {
        GameMenuActions.BeautyHair => BeautyHair,
        GameMenuActions.BeautySkin => BeautySkin,
        GameMenuActions.BeautyItem => BeautyItem,
        _ => 0,
    };

    /// <summary>
    /// FUN_14193e2e0's box text key: a player who may not move on the spot (FUN_1418fe060 false) and is not on one of the three salon maps
    /// (FUN_14193e940, <see cref="BeautyListDialogController.IsSalonMap"/>) gets "s_beauty_goto_map_return_warn"; the others
    /// "s_beauty_goto_map_beauty_{mapType}". Either box is type 1 and carries the map type for SendBeauty.
    /// </summary>
    public static string BeautyBoxKey(bool canMoveFromHere, bool salonMap, int mapType) =>
        !canMoveFromHere && !salonMap ? "s_beauty_goto_map_return_warn" : $"s_beauty_goto_map_beauty_{mapType}";

    /// <summary>SendBeauty (@0x14193d900, :2267): the answer 0 with a local player that may start the request
    /// (MyPC::FUN_141529ae0(0, 0, 0, 0)) sends Beauty mode 10 with the map type the box carries.</summary>
    public static BeautyListRequest BeautyAnswer(int answer, bool hasPlayer, bool mayRequest, int mapType) =>
        answer == 0 && hasPlayer && mayRequest ? new BeautyListRequest((short)mapType) : null;

    /// <summary>What the epic restart entry does (FUN_14193c000).</summary>
    public enum EpicStep
    {
        /// <summary>No epic restart event runs: the notice "s_quest_epic_restart_event_end".</summary>
        EventEnd,
        /// <summary>The user value (list 1, type <see cref="EpicRestartedValue"/>, key = the event id) is set: "s_quest_epic_restart_restarted".</summary>
        Restarted,
        /// <summary>The field is one the event excludes (CGameRule::FUN_14047c530): "s_quest_epic_restart_invalid_field".</summary>
        InvalidField,
        /// <summary>The box "s_quest_epic_restart_warning" (type 1); its answer 0 sends Quest mode 0x11.</summary>
        Confirm,
    }

    /// <summary>The user value type FUN_14193c000 reads from the attend table (DAT_143ab3010) with the event id as key: not 0 once the restart was done.</summary>
    public const int EpicRestartedValue = 0x44c;

    /// <summary>The notice keys of <see cref="EpicStep"/>.</summary>
    public static string EpicNoticeKey(EpicStep step) => step switch
    {
        EpicStep.EventEnd => "s_quest_epic_restart_event_end",
        EpicStep.Restarted => "s_quest_epic_restart_restarted",
        EpicStep.InvalidField => "s_quest_epic_restart_invalid_field",
        _ => null,
    };

    /// <summary>FUN_14193c000 in order: the running event (0 = none), the restart value of that event, the field check.</summary>
    public static EpicStep EpicRestartStep(EpicRestartEvent running, GameEventUserValues values, int fieldId)
    {
        if (running == null || running.Id == 0) return EpicStep.EventEnd;
        if (values != null && values.GetInt(1, EpicRestartedValue, running.Id) != 0) return EpicStep.Restarted;
        if (!running.FieldAllowed(fieldId)) return EpicStep.InvalidField;
        return EpicStep.Confirm;
    }

    /// <summary>SendQuest (@0x14193da30): the answer 0 sends Quest mode 0x11.</summary>
    public static QuestEpicRestartRequest EpicAnswer(int answer) => answer == 0 ? new QuestEpicRestartRequest() : null;

    /// <summary>
    /// CQuestManager::CanEnterSkyFortress (@0x1416d09d0, questmanager_2.cpp:1723-1745) with the notice it shows when asked to warn: the quest
    /// the fame table's season 1 requires must be rewarded ("s_sky_fortress_warn_quest" with the quest name), the field must not be the target, and
    /// outside the sky fortress map (62000000) the re-entry rule (FUN_1409312f0, <paramref name="canLeaveHere"/>) must hold ("s_sky_fortress_warn_field").
    /// Returns null when the player may enter.
    /// </summary>
    public static string SkyFortressWarning(bool requireQuestRewarded, string requireQuestName, int fieldId, int targetField, bool canLeaveHere,
        Func<string, string> common)
    {
        if (!requireQuestRewarded) return Ms2.Quest.ClientFormat.Format(common("s_sky_fortress_warn_quest") ?? "", requireQuestName ?? "");
        if (fieldId == targetField) return common("s_sky_fortress_warn_field") ?? "";
        if (fieldId != SkyFortressField && !canLeaveHere) return common("s_sky_fortress_warn_field") ?? "";
        return null;
    }

    /// <summary>The sky fortress map: CanEnterSkyFortress lets a player in it (62000000) go without the re-entry rule.</summary>
    public const int SkyFortressField = 62000000;

    /// <summary>UIGameMenuDialog::FUN_141938100 (@0x141938100, uigamemenudialog.cpp:1179-1187): menu 0x2e (skyFortress) is
    /// disabled in <paramref name="targetField"/> (FameContentsSkyFortressGotoMapID) and in any field other than
    /// <see cref="SkyFortressField"/> where <paramref name="canLeaveHere"/> (FUN_1409312f0) is false.</summary>
    public static bool SkyFortressMenuEnabled(int fieldId, int targetField, bool canLeaveHere)
    {
        if (fieldId == targetField) return false;
        if (fieldId != SkyFortressField && !canLeaveHere) return false;
        return true;
    }

    /// <summary>FUN_14193dab0 (@0x14193dab0) through CQuestManager::SendQuestMode14 (@0x1416d0c10): the answer 0 checks the entry again (with notices) and sends Quest mode 0xe.</summary>
    public static QuestSkyFortressRequest SkyFortressAnswer(int answer, bool mayEnter) => answer == 0 && mayEnter ? new QuestSkyFortressRequest() : null;
}
