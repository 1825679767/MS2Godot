using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The rock paper scissors event window, UIRpsEventDialog (0x4f5f, movie uirpseventdialog) as <see cref="RpsEventDialogController"/> over the
/// session's <see cref="RpsBoard"/> (the held Rps event and the user values 0x708 / 0x709). The game menu's rps entry opens it
/// (FUN_14193d250 @0x14193d250, uigamemenudialog.cpp: no event shows the s_rpsevent_invalid_event notice, else ToggleDialog(0x4f5f)); its count
/// is the unreceived rewards the plays reach (FUN_140e841a0). The daily reset packet refreshes an open window, the event's end closes it, and
/// the tick (RefreshBannerButton) tells the movie when the banner's open state changed.
/// </summary>
public partial class HudScene
{
    RpsEventDialogController rps;
    MovieDialog rpsMovie;
    Action unwatchRps;

    bool RpsOpen => rps != null && !rps.IsClosed && rpsMovie != null;
    /// <summary>Scripted runs: whether the rock paper scissors window is up.</summary>
    public bool RpsOpenScripted => RpsOpen;

    /// <summary>The menu's rps count: FUN_140e841a0.</summary>
    int RpsNotifyCount() => Ms2Godot.Net.LiveSession.Instance?.RpsBoard.ClaimableCount() ?? 0;

    /// <summary>Once per scene: the event's end closes the window and drops the menu's count.</summary>
    void WatchRps()
    {
        if (unwatchRps != null || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        Action changed = () =>
        {
            if (live.Rps.Current == null)
            {
                if (RpsOpen) rps.Close();       // GameEventRpsCli::vfunc_6 (@0x140ce5990): the event's end
                microgame?.OnRpsEventEnded();
            }
            gameMenu?.UpdateNotifyCount(RpsEventDialogController.UiId);
        };
        live.Rps.Changed += changed;
        unwatchRps = () =>
        {
            live.Rps.Changed -= changed;
            if (rps != null && rpsMovie != null) rps.CloseAtOnce();     // CloseClosableDialogs at the scene's leave: the listeners and the daily hook come off
            if (rpsMovie != null) { rpsMovie.Host.Unload(); rpsMovie.QueueFree(); rpsMovie = null; }
            rps = null;
            unwatchRps = null;
        };
    }

    /// <summary>FUN_14193d250: no event shows the notice, else the dialog is toggled.</summary>
    void RpsMenu()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (live.Rps.Current == null) { SystemNotice("s_rpsevent_invalid_event"); return; }
        if (RpsOpen) { if (!rps.RequestClose()) rps.Close(); return; }       // vfunc_71: the ask close box while the banner is open
        OpenRps();
    }

    void OpenRps()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || RpsOpen) return;
        if (GuideRefusesOpen("RpsEventDialog")) return;
        WatchRps();
        if (rpsMovie != null) { rpsMovie.Host.Unload(); rpsMovie.QueueFree(); rpsMovie = null; }
        live.RpsBoard.BannerOpen = () => microgame?.State == MicrogameManager.StateBanner && microgame.BannerId == MicrogameManager.BannerRps;
        live.RpsBoard.MinigameAvailable = live.RpsTicket;
        live.RpsBoard.PlayerMayStart = () => player != null && IsInstanceValid(player)
            && BannerState.CanJoinMicroGame(player.ClientStateId, player.Craft.CubeMode1, player.OnWater, MovieLayerHost.Layers.CurrentSubScene == Ms2.Ui.SubSceneId.BeautyShop);
        live.RpsBoard.InReadyState = NoCurrentAction;
        var c = new RpsEventDialogController(live.RpsBoard)
        {
            Notice = SystemNoticeText,
            CloseInBannerState = () => { if (microgame?.State == MicrogameManager.StateBanner && microgame.BannerId == MicrogameManager.BannerRps) microgame.ToIdle(); },
            CloseBannerBox = () => ShowMicrogameBox(new MicrogameBox(MicrogameManager.BannerCloseTag, hudModel.Tables?.Common(RpsEventDialogController.BannerCloseText) ?? "", "", 0, 0L, 0, 0)),
        };
        live.DailyReset += c.OnDailyReset;                  // OnPacketRefresh (@0x140e84380)
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            live.DailyReset -= c.OnDailyReset;
            m.Host.Unload();
            m.QueueFree();
            if (rpsMovie == m) { rpsMovie = null; rps = null; }
            gameMenu?.OnDialogClosed(0x4f5f);
        };
        rps = c; rpsMovie = m;
        GD.Print($"rps event: load={m.Loaded}");
        uiRoot.AddChild(m);
        gameMenu?.OnDialogOpened(0x4f5f);
    }

    /// <summary>The own player's action key has no current action (Unk_ActionKeyManager::GetCur() == 0x1e): both event windows' open banner
    /// check (uirpseventdialog.cpp:232, uicoupledanceeventdialog.cpp:246).</summary>
    bool NoCurrentAction() => GetTree().GetFirstNodeInGroup(World.FieldContents.Group) is not World.FieldContents fc
        || fc.CurrentAction == ActionKeyTarget.None;

    /// <summary>The window's tick: RefreshBannerButton (@0x140e83e40).</summary>
    void TickRps()
    {
        if (RpsOpen) rps.RefreshBannerButton();
    }

    /// <summary>Scripted runs: the state of the window, for the log.</summary>
    public string RpsText() =>
        $"rps open={RpsOpen} event={Ms2Godot.Net.LiveSession.Instance?.Rps.Current?.Id} plays={Ms2Godot.Net.LiveSession.Instance?.RpsBoard.PlayCount()} banner={rps?.IsBannerOpen}";
}
