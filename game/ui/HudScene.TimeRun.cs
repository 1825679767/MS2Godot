using Godot;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The time run event board, UITimeRunEventDialog (0x4f43, movie uitimeruneventdialog) as <see cref="TimeRunEventDialogController"/> over a
/// <see cref="TimeRunBoard"/>. The game menu's timerun entry opens it (FUN_14193c800 @0x14193c800, uigamemenudialog.cpp:2005: no event
/// returns, FUN_140ee3290 false shows the s_event_mission_timerun_invalid notice, else ToggleDialog(0x4f43)). The EventReward packet's modes 3
/// and 4 show the reward notice, read the reward row again (OpenRewardDialog) and the menu's count; a type 5 quest of event mission kind 3
/// refreshes the list and the counts; the dialog's tick (1000 ms) reads the remaining time.
/// STILL-OPEN: the content shutdown check of the menu's opener (content 0x3c, notice 0x2f7) has no counterpart, as with the payback entry.
/// </summary>
public partial class HudScene
{
    TimeRunEventDialogController timeRun;
    MovieDialog timeRunMovie;
    Action unwatchTimeRun;
    TimeRunBoard timeRunBoard;

    bool TimeRunOpen => timeRun != null && !timeRun.IsClosed && timeRunMovie != null;
    /// <summary>Scripted runs: whether the time run board is up.</summary>
    public bool TimeRunOpenScripted => TimeRunOpen;

    QuestTable TimeRunQuestTable() => World.NpcTalk.ClientQuests(assets.Packs);

    TimeRunBoard TimeRunBoardOf(Ms2Godot.Net.LiveSession live)
    {
        if (timeRunBoard != null) return timeRunBoard;
        Ms2Godot.Net.LiveQuestState state = null;
        Ms2Godot.Net.LiveQuestState State() => state ??= new Ms2Godot.Net.LiveQuestState(live.Quests, TimeRunQuestTable(), live.GameSession, live.CharacterId,
            PlayerLevel, live.FieldId, null) { LevelSource = () => PlayerLevel, JobSource = () => live.Me.User?.JobCode, SubJobSource = () => live.Me.User?.Job };
        return timeRunBoard = new TimeRunBoard
        {
            Event = () => live.TimeRuns.Current,
            Quest = id => State().Get(id),
            Values = live.UserValues,
            ServerTime = () => live.ServerTime,
            QuestEnd = id => TimeRunQuestTable().Quest(id) is { } d && State().Get(id) is { } r ? QuestCommon.EndTime(d, r, State()) ?? 0 : 0,
            Send = live.SendEventBox,
        };
    }

    bool TimeRunClaimable() => Ms2Godot.Net.LiveSession.Instance is { } live && TimeRunBoardOf(live).Claimable();

    /// <summary>The menu's time run count: GetClaimableCount (@0x140ee45c0).</summary>
    int TimeRunNotifyCount() => Ms2Godot.Net.LiveSession.Instance is { } live ? TimeRunBoardOf(live).ClaimableCount() : 0;

    /// <summary>Once per scene: the grant packet's notices (modes 3 and 4) and the type 5 quest hook.</summary>
    void WatchTimeRun()
    {
        if (unwatchTimeRun != null || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        TimeRunBoardOf(live);
        Action<Ms2.Net.Packets.EventRewardGrant> granted = g =>
        {
            if (g.Mode is not (3 or 4)) return;
            foreach (var (itemId, value) in g.Items) EnsureRewardNotify().ShowItemReward(itemId, value);   // FUN_141abf6e0
            if (TimeRunOpen) timeRun.Refresh();                                                              // OpenRewardDialog
            gameMenu?.UpdateNotifyCount(TimeRunEventDialogController.UiId);                                 // FUN_141938ae0(0x4f43, 0)
        };
        live.EventRewardGranted += granted;
        Action<int> type5 = id => { if (TimeRunOpen) timeRun.OnQuestEvent(id); };
        questListeners.Type5 += type5;
        unwatchTimeRun = () =>
        {
            live.EventRewardGranted -= granted;
            questListeners.Type5 -= type5;
            if (timeRun != null && timeRunMovie != null) timeRun.CloseAtOnce();     // CloseClosableDialogs at the scene's leave: the binders come off
            if (timeRunMovie != null) { timeRunMovie.Host.Unload(); timeRunMovie.QueueFree(); timeRunMovie = null; }
            timeRun = null;
            unwatchTimeRun = null;
        };
    }

    /// <summary>FUN_14193c800: no event returns, an event that cannot be claimed shows the notice, else the dialog is toggled.</summary>
    void TimeRunMenu()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || live.TimeRuns.Current == null) return;
        if (!TimeRunBoardOf(live).Claimable()) { SystemNotice("s_event_mission_timerun_invalid"); return; }
        if (TimeRunOpen) { timeRun.Close(); return; }
        OpenTimeRun();
    }

    void OpenTimeRun()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || TimeRunOpen) return;
        if (GuideRefusesOpen("TimeRunEventDialog")) return;
        WatchTimeRun();
        if (timeRunMovie != null) { timeRunMovie.Host.Unload(); timeRunMovie.QueueFree(); timeRunMovie = null; }
        var table = TimeRunQuestTable();
        var state = new Ms2Godot.Net.LiveQuestState(live.Quests, table, live.GameSession, live.CharacterId, PlayerLevel, live.FieldId, null)
        { LevelSource = () => PlayerLevel, JobSource = () => live.Me.User?.JobCode, SubJobSource = () => live.Me.User?.Job };
        var c = new TimeRunEventDialogController(TimeRunBoardOf(live)) { Table = table, State = state };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (timeRunMovie == m) { timeRunMovie = null; timeRun = null; }
            gameMenu?.OnDialogClosed(0x4f43);
        };
        timeRun = c; timeRunMovie = m;
        GD.Print($"time run event: load={m.Loaded}");
        uiRoot.AddChild(m);
        gameMenu?.OnDialogOpened(0x4f43);
    }

    /// <summary>vfunc_15, once per 1000 ms: the remaining time (and a close without an event).</summary>
    void TimeRunTick()
    {
        if (TimeRunOpen) timeRun.Tick((long)Time.GetTicksMsec());
    }

    /// <summary>Scripted runs: the state of the board, for the log.</summary>
    public string TimeRunText() =>
        $"time run open={TimeRunOpen} event={Ms2Godot.Net.LiveSession.Instance?.TimeRuns.Current?.Id} remain={timeRun?.RemainText} day={timeRun?.SelectedDay}";
}
