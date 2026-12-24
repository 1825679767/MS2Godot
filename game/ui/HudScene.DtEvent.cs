using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The timed event reward list, UIDTEventDialog (0x4f01, movie uidteventdialog) as <see cref="DtEventDialogController"/> over the session's
/// <see cref="DtEventBoard"/> (the held DTReward events and their user values). The game scene opens it when an event's level is reached
/// (UIService.cpp:755 HasDTReward(level) adds 0x4f01 to the list the game scene opens); the dialog also opens when an event arrives or the
/// player reaches its level while the HUD is up. An event that starts is added to the open list, one that ends is removed and closes the
/// list without a reward left (GameEventDTRewardCli::OnStart / vfunc_6, gameeventcli.cpp:306-339). Each frame runs its 1 s tick (vfunc_72).
/// </summary>
public partial class HudScene
{
    DtEventDialogController dtEvent;
    MovieDialog dtEventMovie;
    Action unwatchDtEvent;
    Action dtEventChanged;
    int dtEventLevelChecked = -1;

    bool DtEventOpen => dtEvent != null && !dtEvent.IsClosed && dtEventMovie != null;
    /// <summary>Scripted runs: whether the list is up.</summary>
    public bool DtEventOpenScripted => DtEventOpen;

    /// <summary>Once per scene: the board's level, the event changes and the opening of the game scene.</summary>
    void WatchDtEvent()
    {
        if (unwatchDtEvent != null || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        var board = live.DtEventBoard;
        board.Level = () => PlayerLevel;
        dtEventChanged = () => { if (!DtEventOpen && board.HasReward(PlayerLevel)) OpenDtEvent(); };
        live.DtRewards.Changed += dtEventChanged;
        Action<Ms2.Net.Packets.DtRewardEvent> started = e => { if (DtEventOpen) dtEvent.OnEventStarted(e); };   // OnStart: CreateRewardItem on the open dialog
        Action<Ms2.Net.Packets.DtRewardEvent> ended = e =>                                                      // vfunc_6
        {
            if (dtEvent == null) return;
            dtEvent.RemoveEvent(e.Id);
            if (DtEventOpen && !board.HasReward(PlayerLevel)) dtEvent.Close();
        };
        live.DtRewards.Started += started;
        live.DtRewards.Ended += ended;
        unwatchDtEvent = () =>
        {
            live.DtRewards.Changed -= dtEventChanged;
            live.DtRewards.Started -= started;
            live.DtRewards.Ended -= ended;
            if (dtEvent != null && dtEventMovie != null) dtEvent.CloseAtOnce();     // CloseClosableDialogs at the scene's leave
            if (dtEventMovie != null) { dtEventMovie.Host.Unload(); dtEventMovie.QueueFree(); dtEventMovie = null; }
            dtEvent = null;
            unwatchDtEvent = null;
        };
        dtEventChanged();                                           // the list opened with the game scene (uiservice.cpp:755)
    }

    /// <summary>The field entry (uiservice.cpp:755): the unload closed the list with the other dialogs, and with the event's level reached it opens again.</summary>
    void OpenDtEventOnEntry()
    {
        if (Ms2Godot.Net.LiveSession.Instance is { } live && live.DtEventBoard.HasReward(PlayerLevel)) OpenDtEvent();
    }

    /// <summary>FUN_141924680 (uidialog.cpp:445): the movie made when it is not up.</summary>
    void OpenDtEvent()
    {
        if (DtEventOpen || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (dtEventMovie != null) { dtEventMovie.Host.Unload(); dtEventMovie.QueueFree(); dtEventMovie = null; }
        var c = new DtEventDialogController(live.DtEventBoard) { Minimap = EventFieldMinimap };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (dtEventMovie == m) { dtEventMovie = null; dtEvent = null; }
        };
        dtEvent = c; dtEventMovie = m;
        GD.Print($"dt event: load={m.Loaded} active={c.ActiveCount}");
        uiRoot.AddChild(m);
    }

    /// <summary>vfunc_72, once per 1000 ms while the list is up; a level up that reaches an event's level opens a closed list.</summary>
    void TickDtEvent()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (DtEventOpen) { dtEvent.Tick((long)Time.GetTicksMsec()); return; }
        int level = PlayerLevel;
        if (level != dtEventLevelChecked) { dtEventLevelChecked = level; if (live.DtEventBoard.HasReward(level)) OpenDtEvent(); }
    }

    /// <summary>Scripted runs: the state of the list, for the log.</summary>
    public string DtEventText() =>
        $"dt event open={DtEventOpen} events={Ms2Godot.Net.LiveSession.Instance?.DtRewards.Count} active={dtEvent?.ActiveCount} pending={dtEvent?.PendingCount} waiting={dtEvent?.WaitingCount}";
}
