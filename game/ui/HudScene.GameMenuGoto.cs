using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The game menu entries that go somewhere or restart something (UIGameMenuDialog, uigamemenudialog.cpp): the three beauty entries
/// (FUN_14193e2e0 @0x14193e2e0), the epic restart entry (FUN_14193c000 @0x14193c000) and the sky fortress entry (FUN_14193d030
/// @0x14193d030). The decisions are <see cref="GameMenuGoto"/>; this shows the notices and boxes and sends the packets.
/// </summary>
public partial class HudScene
{
    bool HasLocalPlayerNode => GetTree().GetFirstNodeInGroup(Player.Group) is Player;

    /// <summary>FUN_1418fe060 (uicommon.cpp:666), read by the beauty list and the arcade window: the player may leave this map without the warning.</summary>
    bool MayMoveFromHere()
    {
        var l = Ms2Godot.Net.LiveSession.Instance;
        if (l?.FieldId is not int id) return false;
        // STILL-OPEN: the account session state (DAT_143ab2878) is not kept; 0 is the normal state
        return BeautyListDialogController.CanMove(l.CurrentChannel, HomeOptionHost.FieldIsHome(assets.Packs, id),
            l.CubeMap.Owner == l.OwnAccountId && l.OwnAccountId != 0, 0);
    }

    /// <summary>A beauty entry's click (FUN_14193e2e0): the goto-beauty-map box of the map type, whose answer 0 sends Beauty mode 10 (SendBeauty @0x14193d900).</summary>
    void BeautyGotoMenu(int mapType)
    {
        if (!HasLocalPlayerNode) return;   // FUN_14193e2e0: no local player, nothing
        int field = Ms2Godot.Net.LiveSession.Instance?.FieldId ?? 0;
        bool salon = BeautyListDialogController.IsSalonMap(hudModel.Tables, field);   // FUN_14193e940
        string key = GameMenuGoto.BeautyBoxKey(MayMoveFromHere(), salon, mapType);
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"live: beauty goto entry: map type {mapType} box {key}");
        var box = MessageBoxQueue.CreateWithCallback(hudModel.Tables.Common(key) ?? "", 1, (answer, data) =>
        {
            var live = Ms2Godot.Net.LiveSession.Instance;
            // MyPC::FUN_141529ae0(0, 0, 0, 0): the portal lock test, then the guide states flush
            var send = GameMenuGoto.BeautyAnswer(answer, HasLocalPlayerNode, answer != 0 || live?.PortalAction.MayStartMove() != false, data.ArgInt(0, mapType));
            if (send == null) return true;
            if (live != null) live.SendBeauty(send);
            else GD.Print("beauty goto: Beauty mode 10 not sent (offline)");
            return true;
        });
        box.Append(mapType);
        MessageBoxQueue.Show(box);
    }

    /// <summary>The epic restart entry's click (FUN_14193c000).</summary>
    void EpicRestartMenu()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        var step = GameMenuGoto.EpicRestartStep(live?.EpicRestarts.Current, live?.UserValues, live?.FieldId ?? 0);
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"live: epic restart entry: {step}");
        if (GameMenuGoto.EpicNoticeKey(step) is { } key) { SystemNoticeText(hudModel.Tables.Common(key)); return; }
        var box = MessageBoxQueue.CreateWithCallback(hudModel.Tables.Common("s_quest_epic_restart_warning") ?? "", 1, (answer, _) =>
        {
            if (GameMenuGoto.EpicAnswer(answer) is { } send) Ms2Godot.Net.LiveSession.Instance?.SendTalk(send);   // SendQuest @0x14193da30
            return true;
        });
        MessageBoxQueue.Show(box);
    }

    /// <summary>CQuestManager::CanEnterSkyFortress (@0x1416d09d0) over the live state: the notice it shows, null when the player may enter.</summary>
    string SkyFortressWarning()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null) return null;
        int target = Ms2.Ui.FeatureElements.Constants(assets.Packs).Int("FameContentsSkyFortressGotoMapID", 62000000);
        int reqQuest = FameTextsNow().Table.GetSeasonRequireQuest(1);
        bool reqDone = reqQuest == 0 || live.Quests.Get(reqQuest)?.State == 2;
        string reqName = SessionQuestTable().QuestName(reqQuest) ?? "";
        var qi = QuestInputs();
        bool canLeave = qi.Flag1439f4a7c && qi.ServiceType == 0 && qi.LocalPlayerAlive && qi.HasFieldData;   // FUN_1409312f0
        return GameMenuGoto.SkyFortressWarning(reqDone, reqName, live.FieldId ?? 0, target, canLeave, hudModel.Tables.Common);
    }

    /// <summary>UIGameMenuDialog::FUN_141938100 (@0x141938100, uigamemenudialog.cpp:1179-1187) over the live state.</summary>
    bool SkyFortressMenuEnabled()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null) return true;
        int target = Ms2.Ui.FeatureElements.Constants(assets.Packs).Int("FameContentsSkyFortressGotoMapID", 62000000);
        var qi = QuestInputs();
        bool canLeave = qi.Flag1439f4a7c && qi.ServiceType == 0 && qi.LocalPlayerAlive && qi.HasFieldData;   // FUN_1409312f0
        return GameMenuGoto.SkyFortressMenuEnabled(live.FieldId ?? 0, target, canLeave);
    }

    /// <summary>The sky fortress entry's click (FUN_14193d030): the box "s_sky_fortress_goto_map" once the player may enter; its answer 0 checks again and sends Quest mode 0xe (FUN_14193dab0).</summary>
    void SkyFortressMenu()
    {
        if (Ms2Godot.Net.LiveSession.Instance == null) return;
        if (SkyFortressWarning() is { } warning)
        {
            if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"live: sky fortress entry: notice {warning}");
            SystemNoticeText(warning);   // CanEnterSkyFortress(…, 1) shows it, the entry then returns
            return;
        }
        var box = MessageBoxQueue.CreateWithCallback(hudModel.Tables.Common("s_sky_fortress_goto_map") ?? "", 1, (answer, _) =>
        {
            if (answer != 0 || Ms2Godot.Net.LiveSession.Instance is not { } live) return true;
            var warn = SkyFortressWarning();   // SendQuestMode14 checks again with the notice
            if (warn != null) SystemNoticeText(warn);
            if (GameMenuGoto.SkyFortressAnswer(answer, warn == null) is { } send) live.SendTalk(send);
            return true;
        });
        MessageBoxQueue.Show(box);
    }
}
