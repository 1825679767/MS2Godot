using System;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// Daily mission: UIDailyMissionDialog (0x4f53, movie uidailymissiondialog) run by its own ActionScript, its C++ side as
/// <see cref="DailyMissionController"/>. The game menu entry and the "dailymission" open-window script open it; the client
/// also opens it once per game start in a field without a tutorial (OnGameStart @0x140bffee0, uidailymissiondialog.cpp:275,
/// again after NotifyChangeMyPC @0x140bfff70) and on the daily reset packet 0x10b outside a dungeon (@0x140bfff90).
/// </summary>
public partial class HudScene
{
    DailyMissionController dailyMission;    // its C++ side, kept between opens
    MovieDialog dailyMissionMovie;          // the movie, from open until the close's unload
    Action unwatchDailyMission;

    // m_1a8: the game start's auto open was done; the dialog lives for the whole session in the client, so this outlives
    // the field scenes. NotifyChangeMyPC clears it.
    static bool dailyAutoOpened;
    static int dailyAutoGameStart = -1;     // the game start whose auto open was tried
    static readonly bool dailyChangeMyPcHooked = HookDailyChangeMyPc();

    static bool HookDailyChangeMyPc()
    {
        NotifyChangeMyPc.Posted += () => dailyAutoOpened = false;      // OnChangeMyPC (@0x140bfff70)
        return true;
    }

    bool DailyMissionOpen => dailyMission != null && !dailyMission.IsClosed && dailyMissionMovie != null;

    void ToggleDailyMission()
    {
        if (DailyMissionOpen) dailyMission.Close();
        else OpenDailyMission();
    }

    /// <summary>vfunc_65 (@0x140bff6b0): without the feature or a leveled local player the s_daily_mission_lack_level_warn
    /// notice and no window; otherwise the window over the quest log's tables and state, the group back to 0.</summary>
    void OpenDailyMission()
    {
        if (!DailyMissionController.CanOpen(hudModel)) { SystemNotice("s_daily_mission_lack_level_warn"); return; }
        if (GuideRefusesOpen("DailyMissionDialog")) return;
        if (dailyMissionMovie != null) { dailyMissionMovie.Host.Unload(); dailyMissionMovie.QueueFree(); dailyMissionMovie = null; }
        var log = QuestLogSource();
        if (log == null) return;
        if (dailyMission == null)
        {
            dailyMission = new DailyMissionController();
            dailyMission.SendGuideReward += SendGuideReward;
            dailyMission.Unloaded += () =>
            {
                dailyMissionMovie?.Host.Unload();
                dailyMissionMovie?.QueueFree();
                dailyMissionMovie = null;
                gameMenu?.OnDialogClosed(0x4f53);
            };
        }
        dailyMission.Table = questTable;
        dailyMission.State = log.State;
        dailyMission.Opened();
        dailyMissionMovie = new MovieDialog(assets, dailyMission, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(dailyMissionMovie);
        gameMenu?.OnDialogOpened(0x4f53);
    }

    /// <summary>The daily reset packet (0x10b): the window opens when it is closed, the player is not in a dungeon and it
    /// may open (FUN_140bfff90 @0x140bfff90).</summary>
    void WatchDailyMission()
    {
        _ = dailyChangeMyPcHooked;
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        Action onReset = () =>
        {
            if (live.InDungeonField || !DailyMissionController.CanOpen(hudModel) || DailyMissionOpen) return;
            OpenDailyMission();
        };
        Action onMissionsReset = () => dailyMission?.OnMissionsReset();
        live.DailyReset += onReset;
        live.Quests.DailyMissionsReset += onMissionsReset;
        unwatchDailyMission = () =>
        {
            live.DailyReset -= onReset;
            live.Quests.DailyMissionsReset -= onMissionsReset;
        };
    }

    /// <summary>
    /// Per frame: the pending refresh (vfunc_72 @0x140bff8c0) of an open window, and the game start's auto open once the
    /// local player is in a field sub scene (OnGameStart @0x140bffee0: no tutorial, field sub scene 0x620001d, CanOpen, not
    /// done yet). The start is tried once per game start, as NotifyGameStart is posted once.
    /// </summary>
    void DailyMissionFrame()
    {
        if (DailyMissionOpen) dailyMission.Update();
        if (Ms2Godot.Net.LiveSession.Instance == null) return;     // NotifyGameStart comes with a game server only
        int start = Ms2Godot.Flow.Session.GameStarts;
        if (dailyAutoGameStart == start || !hudModel.HasLocalPlayer || !MovieLayerHost.Layers.InFieldSubScene) return;
        dailyAutoGameStart = start;
        if (FieldHasTutorial() || !DailyMissionController.CanOpen(hudModel) || dailyAutoOpened) return;
        if (!DailyMissionOpen) OpenDailyMission();
        dailyAutoOpened = true;
    }
}
