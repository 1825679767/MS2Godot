using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The stamp board, UIStampEventDialog (0x4f33, movie uistampeventdialog) as <see cref="StampEventDialogController"/> over a
/// <see cref="StampBoard"/>. The game menu's stamp entry opens it (UIGameMenuDialog::OpenStampEventDialog @0x14193c550,
/// uigamemenudialog.cpp:1986: the s_stampevent_invalid_event notice without a stamp event, else ToggleDialog(0x4f33)); the client also
/// opens it once per game start in a field without a tutorial when the event's key is set (NotifyGameStart, FUN_140ed7f90). The
/// EventReward packet's modes 0 and 1 show the reward notices and read the dialog and the menu's count again
/// (CSceneStateGame::OnEventReward @0x141735dd0); a type 5 quest's event (<see cref="QuestEventListeners.Type5"/>) reads the stamp of
/// the quest.
/// </summary>
public partial class HudScene
{
    StampEventDialogController stampEvent;
    MovieDialog stampEventMovie;
    Action unwatchStampEvent;
    StampBoard stampBoard;
    static int stampAutoGameStart = -1;        // the game start whose auto open was tried (static: the HUD is made again per field)

    bool StampEventOpen => stampEvent != null && !stampEvent.IsClosed && stampEventMovie != null;
    /// <summary>Scripted runs: whether the stamp board is up.</summary>
    public bool StampEventOpenScripted => StampEventOpen;

    StampBoard StampBoardOf(Ms2Godot.Net.LiveSession live) => stampBoard ??= new StampBoard
    {
        Event = live.StampEvent,
        IsRewarded = id => live.Quests.Get(id)?.State == 2,
        Values = live.UserValues,
        Send = live.SendEventBox,
    };

    /// <summary>Once per scene: the grant packet's notices and refresh, and the type 5 quest hook.</summary>
    void WatchStampEvent()
    {
        if (unwatchStampEvent != null || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        StampBoardOf(live);
        Action<Ms2.Net.Packets.EventRewardGrant> granted = g =>
        {
            if (g.Mode is not (0 or 1)) return;
            foreach (var (itemId, value) in g.Items) EnsureRewardNotify().ShowItemReward(itemId, value);   // FUN_141abf6e0
            if (StampEventOpen) stampEvent.Refresh();                                                       // FUN_140ed7ea0
            gameMenu?.UpdateNotifyCount(StampEventDialogController.UiId);                                   // FUN_141938ae0(0x4f33, 0)
        };
        live.EventRewardGranted += granted;
        Action<int> type5 = id => { if (StampEventOpen) stampEvent.OnQuestEvent(id); };
        questListeners.Type5 += type5;
        unwatchStampEvent = () =>
        {
            live.EventRewardGranted -= granted;
            questListeners.Type5 -= type5;
            if (stampEvent != null && stampEventMovie != null) stampEvent.CloseAtOnce();     // CloseClosableDialogs at the scene's leave
            if (stampEventMovie != null) { stampEventMovie.Host.Unload(); stampEventMovie.QueueFree(); stampEventMovie = null; }
            stampEvent = null;
            unwatchStampEvent = null;
        };
    }

    /// <summary>The menu's stamp count: GetClaimableRewardCount (@0x140ed8040).</summary>
    int StampNotifyCount() => Ms2Godot.Net.LiveSession.Instance is { } live ? StampBoardOf(live).ClaimableCount() : 0;

    /// <summary>OpenStampEventDialog (@0x14193c550): the notice without an event, else ToggleDialog(0x4f33).</summary>
    void StampEventMenu()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (live.StampEvent() == null) { SystemNotice("s_stampevent_invalid_event"); return; }
        ToggleStampEvent();
    }

    void ToggleStampEvent()
    {
        if (StampEventOpen) { stampEvent.Close(); return; }
        OpenStampEvent();
    }

    void OpenStampEvent()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || StampEventOpen) return;
        if (GuideRefusesOpen("StampEventDialog")) return;
        WatchStampEvent();
        if (stampEventMovie != null) { stampEventMovie.Host.Unload(); stampEventMovie.QueueFree(); stampEventMovie = null; }
        var table = World.NpcTalk.ClientQuests(assets.Packs);
        var state = new Ms2Godot.Net.LiveQuestState(live.Quests, table, live.GameSession, live.CharacterId, PlayerLevel, live.FieldId, null)
        { LevelSource = () => PlayerLevel, JobSource = () => live.Me.User?.JobCode, SubJobSource = () => live.Me.User?.Job, StampSource = live.HasStamp };
        var c = new StampEventDialogController(StampBoardOf(live))
        {
            IsActive = id => live.Quests.Get(id)?.State == 1,
            QuestName = table.QuestName,
            ConditionLines = id => table.ConditionLines(id, state),
            EventMission = id => table.Quest(id)?.EventMission,
            QuestState = id => live.Quests.Get(id)?.State ?? 0,
        };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (stampEventMovie == m) { stampEventMovie = null; stampEvent = null; }
            gameMenu?.OnDialogClosed(StampEventDialogController.UiId);
        };
        stampEvent = c; stampEventMovie = m;
        GD.Print($"stamp event: load={m.Loaded}");
        uiRoot.AddChild(m);
        gameMenu?.OnDialogOpened(StampEventDialogController.UiId);
    }

    /// <summary>NotifyGameStart (FUN_140ed7f90): once per game start, in a field without a tutorial, an event with its key set opens the board.</summary>
    void StampEventFrame()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        int start = Ms2Godot.Flow.Session.GameStarts;
        if (stampAutoGameStart == start || !hudModel.HasLocalPlayer || !MovieLayerHost.Layers.InFieldSubScene) return;
        stampAutoGameStart = start;
        if (FieldHasTutorial() || live.StampEvent() is not { Key: not 0 }) return;
        OpenStampEvent();
    }

    /// <summary>Scripted runs: the state of the board, for the log.</summary>
    public string StampEventText() =>
        $"stamp event open={StampEventOpen} event={Ms2Godot.Net.LiveSession.Instance?.StampEvent()?.Id} count={stampEvent?.CountText}";
}
