using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The attendance gift window, UIAttendGiftDialog (0x4eb8, movie uiattendgiftdialog) as <see cref="AttendGiftDialogController"/> over the
/// session's <see cref="AttendGiftState"/> (the client keeps one DT dialog that every attendance event and packet tells, open or not;
/// the movie is made on each open). Openers: the game menu entry "attend" (id 38, ToggleDialog(0x4eb8)), whose visibility is
/// CGameMenuItem::IsVisible's attendGift filter (the dialog has active events, gameeventmanagercli.cpp:345-350) and whose badge is
/// GetTotalUsablePoints (uigamemenudialog.cpp:1359-1363); and the Attendance packet's "select event" kind (the state's Open).
/// Right-click item preview reads <see cref="itemPreviewHudOn"/> (ItemPreviewMgr::IsHudOn, uiattendgiftdialog.cpp:628).
/// Live badge updates come from the GameEventUserValueManager type-0x69 listener (FUN_14193b320, uigamemenudialog.cpp:1753-1757).
/// </summary>
public partial class HudScene
{
    AttendGiftDialogController attendGift;
    MovieDialog attendGiftMovie;
    bool attendWatched;
    Action unwatchAttend;             // WatchAttend's handlers, removed as the HUD leaves the tree

    bool AttendGiftOpen => attendGift != null && !attendGift.IsClosed;
    /// <summary>Whether the window is up (the live run's check).</summary>
    public bool AttendGiftOpenScripted => AttendGiftOpen;

    /// <summary>Once per scene: the event strings and the game menu's refresh when an attendance event starts or ends
    /// (CGameMenuItem::IsAffectedBy, "AttendGift"), and the state's notice and open hooks.</summary>
    void WatchAttend()
    {
        if (attendWatched || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        attendWatched = true;
        sinks.Own(v => Ms2Godot.Net.LiveSession.EventStringOf = v, () => Ms2Godot.Net.LiveSession.EventStringOf,
            key => hudModel.Tables.ServerText(hudModel.Tables.GameEventStrings, key, hudModel.ShownSelfName));
        var state = live.AttendDialog;
        state.AttachUi(() => OpenAttendGift(), key => SystemNoticeText(hudModel.Tables.Common(key) ?? ""));
        var attend = live.Attend;
        attend.Started += AttendMenuDirty;
        attend.Ended += AttendMenuDirty;
        Action<Ms2.Net.Packets.GameEventVariable> onAttendValue = _ => gameMenu?.OnAttendUserValueChanged();   // FUN_14193b320 (uigamemenudialog.cpp:795, 1753-1757)
        live.UserValues.RegisterListener(0x69, onAttendValue);
        unwatchAttend = () =>
        {
            attend.Started -= AttendMenuDirty;
            attend.Ended -= AttendMenuDirty;
            live.UserValues.UnregisterListener(0x69, onAttendValue);
            state.DetachUi();
            attendWatched = false;
        };
    }

    /// <summary>An attendance event's start or end: the game menu's attendGift entry reads again.</summary>
    void AttendMenuDirty(Ms2.Net.Packets.AttendGiftEvent _) => gameMenu?.MarkDirty();

    /// <summary>The game menu's filters (CGameMenuItem::IsVisible @0x140cf0bf0), for the bar and the gamepad menu: eventID and
    /// eventType follow the held game events; attendGift and cashAttend: the dialog has active events; season: the filter value's
    /// season type has a current season (gameeventmanagercli.cpp:357-360).</summary>
    bool GameMenuFilterPasses(GameMenuItem item) =>
        item.EventFilterPasses(Ms2Godot.Net.LiveSession.Instance?.EventStates)
        || item.FilterType == "attendGift" && Ms2Godot.Net.LiveSession.Instance?.AttendDialog.HasActiveEvents == true
        || item.FilterType == "cashAttend" && Ms2Godot.Net.LiveSession.Instance?.CashAttendDialog.HasActiveEvents == true
        || GameMenuController.SeasonFilterPasses(hudModel?.Tables, item, GuildServerTime(), Ms2.Net.MsTime.CalcZoneOffset);

    /// <summary>ToggleDialog(0x4eb8): an open window closes (vfunc_67), a closed one opens.</summary>
    void ToggleAttendGift()
    {
        if (AttendGiftOpen) { attendGift.Close(); return; }
        OpenAttendGift();
    }

    /// <summary>The talk's action on this window (<see cref="AttendGiftState.OpenFromTalk"/>).</summary>
    void OpenAttendGiftFromTalk(string argument)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        WatchAttend();
        live.AttendDialog.OpenFromTalk(argument, () => attendGift?.CloseAtOnce(),
            key => MessageBoxQueue.ShowMessageBox(hudModel.Tables.Common(key) ?? "", 0, null, ""), live.EndTalkMode0);
    }

    void OpenAttendGift()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (GuideRefusesOpen("AttendGiftDialog")) return;
        WatchAttend();
        if (AttendGiftOpen) return;
        if (attendGiftMovie != null) { attendGiftMovie.Host.Unload(); attendGiftMovie.QueueFree(); attendGiftMovie = null; }
        var tables = hudModel.Tables;
        var c = new AttendGiftDialogController(live.AttendDialog)
        {
            Send = live.SendAttendance,
            FindItemUid = live.FirstItemUid,
            Language = ClientLanguageIndex,
            ActionKeyDown = CompactActionDown,
            IsPreviewHudOn = () => itemPreviewHudOn,            // ItemPreviewMgr::IsHudOn (uiattendgiftdialog.cpp:628)
            PreviewItem = item => OpenItemPreview(item, 0),     // ItemPreviewMgr::OpenPreview(item, 0) (uiattendgiftdialog.cpp:628)
            ShowDetail = WebBrowser.Navigate,                   // FUN_1418fe220 (uiattendgiftdialog.cpp:294)
        };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (attendGiftMovie == m) attendGiftMovie = null;
            gameMenu?.OnDialogClosed(0x4eb8);
        };
        attendGift = c; attendGiftMovie = m;
        GD.Print($"attend gift: load={m.Loaded}");
        uiRoot.AddChild(m);
        gameMenu?.OnDialogOpened(0x4eb8);
    }

    /// <summary>Scripted runs: the state of the window, for the log.</summary>
    public string AttendGiftText()
    {
        var s = Ms2Godot.Net.LiveSession.Instance?.AttendDialog;
        return !AttendGiftOpen
            ? $"closed events={s?.Events.Count} active={s?.ActiveEvents.Count}"
            : $"open load={attendGiftMovie?.Loaded} events={s.Events.Count} active={s.ActiveEvents.Count} selected={s.Selected?.Id} points={s.GetTotalUsablePoints()}";
    }
}
