using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The attendance countdown popup, UIDTAttendPopup (0x4eba, movie uidtattendpopup) as <see cref="DtAttendPopupController"/> over the
/// session's <see cref="DtAttendPopupState"/> (the entries every attendance event with a popup limit adds; the movie is made on each
/// open). The game scene opening is its NotifyOpenDialogByScene (kind 0x620001d), the time sync command 3 and a changed attended-days
/// value re-read its visibility, and each frame runs its 1 s tick (vfunc_72). A click on the clip opens the attendance dialog on
/// the event (<see cref="OpenAttendGift"/>).
/// </summary>
public partial class HudScene
{
    DtAttendPopupController dtAttend;
    MovieDialog dtAttendMovie;
    Action unwatchDtAttend;

    bool DtAttendOpen => dtAttend != null && !dtAttend.IsClosed && dtAttendMovie != null;

    /// <summary>Scripted runs: whether the popup is up.</summary>
    public bool DtAttendOpenScripted => DtAttendOpen;

    /// <summary>Once per scene: the popup's hooks (the movie's open, close and the attendance dialog's opener), then the game scene's notice.</summary>
    void WatchDtAttend()
    {
        if (unwatchDtAttend != null || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        WatchAttend();
        var state = live.DtAttendPopup;
        state.Open = OpenDtAttend;
        state.Send = live.SendAttendance;
        state.OpenAttendDialog = () => OpenAttendGift();
        unwatchDtAttend = () =>
        {
            state.Open = () => { };
            state.OpenAttendDialog = () => { };
            if (dtAttend != null && dtAttendMovie != null) dtAttend.CloseAtOnce();     // CloseClosableDialogs at the scene's leave
            if (dtAttendMovie != null) { dtAttendMovie.Host.Unload(); dtAttendMovie.QueueFree(); dtAttendMovie = null; }
            dtAttend = null;
            unwatchDtAttend = null;
        };
        state.OnNotify(DtAttendPopupState.GameSubScene);           // NotifyOpenDialogByScene: this HUD is the game scene
        if (live.ConsumePendingDtTimeSync()) state.OnTimeSync(DtAttendPopupState.TimeSyncCommand);
    }

    /// <summary>FUN_141924680 (uidialog.cpp:445): the movie made when it is not up.</summary>
    void OpenDtAttend()
    {
        if (DtAttendOpen || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (dtAttendMovie != null) { dtAttendMovie.Host.Unload(); dtAttendMovie.QueueFree(); dtAttendMovie = null; }
        var c = new DtAttendPopupController(live.DtAttendPopup);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (dtAttendMovie == m) { dtAttendMovie = null; dtAttend = null; }
        };
        dtAttend = c; dtAttendMovie = m;
        GD.Print($"dt attend popup: load={m.Loaded} entries={live.DtAttendPopup.Entries.Count}");
        uiRoot.AddChild(m);
    }

    /// <summary>vfunc_72, each frame while the HUD is up.</summary>
    void TickDtAttend() => Ms2Godot.Net.LiveSession.Instance?.DtAttendPopupIfMade?.Tick((uint)Time.GetTicksMsec());

    /// <summary>Scripted runs: the state of the popup, for the log.</summary>
    public string DtAttendText()
    {
        var s = Ms2Godot.Net.LiveSession.Instance?.DtAttendPopupIfMade;
        return $"dt attend popup open={DtAttendOpen} entries={s?.Entries.Count} current={s?.Current?.Id} time={dtAttend?.TimeText}";
    }
}
