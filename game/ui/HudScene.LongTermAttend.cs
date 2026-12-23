using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The long term attendance gift window, UILongTermAttendGiftDialog (0x4f98, movie uilongtermattendgiftdialog) as
/// <see cref="LongTermAttendDialogController"/> over a <see cref="LongTermAttendState"/> of the session's held event. The game menu's
/// entry 64 opens it (UIGameMenuDialog::OpenLongTermAttendGiftDialog @0x14193c660, uigamemenudialog.cpp:2003: the
/// s_longtermattendgift_dialog_invalid_event notice without an event, else ToggleDialog(0x4f98)). Once per game start, in a field without
/// a tutorial and with an event, the client opens it and sends EventReward mode 0x1b (SendEventRewardMode27 @0x140c6ba20); the server's
/// modes 0x19-0x1b (FUN_140c6bac0) open a closed window or update the open one. An event that starts sends 0x1b (the session's hook) and one
/// that ends closes the window (GameEventLongTermAttendGiftCli, gameeventcli.cpp:1191-1204).
/// </summary>
public partial class HudScene
{
    LongTermAttendDialogController longTermAttend;
    MovieDialog longTermAttendMovie;
    Action unwatchLongTermAttend;
    static int longTermAttendGameStart = -1;        // the game start whose sync was tried (static: the HUD is made again per field)

    bool LongTermAttendOpen => longTermAttend != null && !longTermAttend.IsClosed && longTermAttendMovie != null;
    /// <summary>Scripted runs: whether the window is up.</summary>
    public bool LongTermAttendOpenScripted => LongTermAttendOpen;

    /// <summary>Once per scene: the grant packet's modes 0x19-0x1b.</summary>
    void WatchLongTermAttend()
    {
        if (unwatchLongTermAttend != null || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        Action<Ms2.Net.Packets.EventRewardGrant> granted = g =>
        {
            if (g.Mode is not (0x19 or 0x1a or 0x1b)) return;
            if (!LongTermAttendOpen) { OpenLongTermAttend(); return; }        // FUN_140c6bac0: a closed window opens (FUN_141924680)
            longTermAttend.OnRecv(g.Mode);
        };
        live.EventRewardGranted += granted;
        Action<Ms2.Net.Packets.LongTermAttendEvent> ended = _ => { if (LongTermAttendOpen) longTermAttend.Close(); };   // vfunc_6: CloseDialog(0x4f98) (gameeventcli.cpp:1203)
        live.LongTermAttends.Ended += ended;
        unwatchLongTermAttend = () =>
        {
            live.EventRewardGranted -= granted;
            live.LongTermAttends.Ended -= ended;
            if (longTermAttend != null && longTermAttendMovie != null) longTermAttend.CloseAtOnce();     // CloseClosableDialogs at the scene's leave
            if (longTermAttendMovie != null) { longTermAttendMovie.Host.Unload(); longTermAttendMovie.QueueFree(); longTermAttendMovie = null; }
            longTermAttend = null;
            unwatchLongTermAttend = null;
        };
    }

    Ms2.Ui.LongTermAttendState LongTermAttendStateOf(Ms2Godot.Net.LiveSession live) => new(
        () => live.LongTermAttends.Current, live.UserValues, () => live.ServerTime, id => hudModel.Tables.Items.Get(id)?.IconPath);

    /// <summary>OpenLongTermAttendGiftDialog (@0x14193c660): the notice without an event, else ToggleDialog(0x4f98).</summary>
    void LongTermAttendMenu()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (live.LongTermAttends.Current == null) { SystemNotice("s_longtermattendgift_dialog_invalid_event"); return; }
        if (LongTermAttendOpen) { longTermAttend.Close(); return; }
        OpenLongTermAttend();
    }

    void OpenLongTermAttend()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || LongTermAttendOpen) return;
        if (GuideRefusesOpen("LongTermAttendGiftDialog")) return;
        WatchLongTermAttend();
        if (longTermAttendMovie != null) { longTermAttendMovie.Host.Unload(); longTermAttendMovie.QueueFree(); longTermAttendMovie = null; }
        var c = new LongTermAttendDialogController(LongTermAttendStateOf(live))
        {
            Send = live.SendEventBox,
            LackMeratAsk = () => SmartPushNotices.ShowLackMeratAsk(),
            Language = ClientLanguageIndex(),
        };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (longTermAttendMovie == m) { longTermAttendMovie = null; longTermAttend = null; }
        };
        longTermAttend = c; longTermAttendMovie = m;
        GD.Print($"long term attend: load={m.Loaded}");
        uiRoot.AddChild(m);
    }

    /// <summary>NotifyGameStart (SendEventRewardMode27 @0x140c6ba20): once per game start, with an event and in a field without a tutorial,
    /// the window opens when closed and EventReward mode 0x1b asks the server for the state.</summary>
    void LongTermAttendFrame()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        int start = Ms2Godot.Flow.Session.GameStarts;
        if (longTermAttendGameStart == start || !hudModel.HasLocalPlayer || !MovieLayerHost.Layers.InFieldSubScene) return;
        longTermAttendGameStart = start;
        if (live.LongTermAttends.Current == null || FieldHasTutorial()) return;
        WatchLongTermAttend();
        if (!LongTermAttendOpen) OpenLongTermAttend();
        live.SendEventBox(new Ms2.Net.Packets.LongTermAttendSyncRequest());
    }

    /// <summary>Scripted runs: the state of the window, for the log.</summary>
    public string LongTermAttendText()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        var e = live?.LongTermAttends.Current;
        return $"long term attend open={LongTermAttendOpen} event={e?.Id} rewards={e?.Rewards.Count} max={e?.MaxAttendance}";
    }
}
