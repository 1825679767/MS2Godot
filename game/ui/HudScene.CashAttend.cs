using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The cash attendance window, UICashAttendDialog (0x4eb9, movie uicashattendgiftdialog) as <see cref="CashAttendDialogController"/> over
/// the session's <see cref="CashAttendState"/> (the client keeps one dialog that every started cash attendance event tells, open or not;
/// the movie is made on each open). Openers: the game menu entry "cashAttend" (id 53, FUN_14193d560, ToggleDialog(0x4eb9)), shown by the
/// cashAttend filter (the dialog has active events), whose badge is GetTotalUsablePoints (uigamemenudialog.cpp), and the Attendance
/// packet's "select event" kind (the state's Open).
/// </summary>
public partial class HudScene
{
    CashAttendDialogController cashAttend;
    MovieDialog cashAttendMovie;
    bool cashAttendWatched;
    Action unwatchCashAttend;

    bool CashAttendOpen => cashAttend != null && !cashAttend.IsClosed && cashAttendMovie != null;
    /// <summary>Whether the window is up (the live run's check).</summary>
    public bool CashAttendOpenScripted => CashAttendOpen;

    /// <summary>Once per scene: the state's notice and open hooks, and the game menu's refresh when the held events change.</summary>
    void WatchCashAttend()
    {
        if (cashAttendWatched || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        cashAttendWatched = true;
        var state = live.CashAttendDialog;
        state.SystemNotice = key => SystemNoticeText(hudModel.Tables.Common(key) ?? "");
        state.Open = () => OpenCashAttend();
        Action dirty = () => gameMenu?.MarkDirty();
        live.CashAttends.Changed += dirty;
        unwatchCashAttend = () =>
        {
            live.CashAttends.Changed -= dirty;
            state.Open = () => { };
            state.SystemNotice = _ => { };
            if (cashAttend != null && cashAttendMovie != null) cashAttend.CloseAtOnce();     // CloseClosableDialogs at the scene's leave
            if (cashAttendMovie != null) { cashAttendMovie.Host.Unload(); cashAttendMovie.QueueFree(); cashAttendMovie = null; }
            cashAttend = null;
            cashAttendWatched = false;
            unwatchCashAttend = null;
        };
    }

    /// <summary>FUN_14193d560 / ToggleDialog(0x4eb9): an open window closes (vfunc_67), a closed one opens.</summary>
    void ToggleCashAttend()
    {
        if (CashAttendOpen) { cashAttend.Close(); return; }
        OpenCashAttend();
    }

    void OpenCashAttend()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (GuideRefusesOpen("CashAttendGiftDialog")) return;
        WatchCashAttend();
        if (CashAttendOpen) return;
        if (cashAttendMovie != null) { cashAttendMovie.Host.Unload(); cashAttendMovie.QueueFree(); cashAttendMovie = null; }
        var c = new CashAttendDialogController(live.CashAttendDialog)
        {
            Send = live.SendAttendance,
            Language = ClientLanguageIndex,
        };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (cashAttendMovie == m) { cashAttendMovie = null; cashAttend = null; }
            gameMenu?.OnDialogClosed(0x4eb9);
        };
        cashAttend = c; cashAttendMovie = m;
        GD.Print($"cash attend: load={m.Loaded}");
        uiRoot.AddChild(m);
        gameMenu?.OnDialogOpened(0x4eb9);
    }

    /// <summary>UICashAttendDialog::vfunc_15 (the per frame scroll check of the rows).</summary>
    void CashAttendTick()
    {
        if (CashAttendOpen) cashAttend.Tick();
    }

    /// <summary>Scripted runs: the state of the window, for the log.</summary>
    public string CashAttendText()
    {
        var s = Ms2Godot.Net.LiveSession.Instance?.CashAttendDialog;
        return !CashAttendOpen
            ? $"closed events={s?.Events.Count} active={s?.ActiveEvents.Count}"
            : $"open load={cashAttendMovie?.Loaded} events={s.Events.Count} active={s.ActiveEvents.Count} selected={s.Selected?.Id} points={s.GetTotalUsablePoints()}";
    }
}
