using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The bingo event window, UIBingoEventDialog (0x4f83, movie uibingoeventdialog) as <see cref="BingoEventDialogController"/> over the session's
/// <see cref="BingoBoard"/>. The game menu's entry 61 (bingoevent) has no action, so CUIService::ToggleDialog(0x4f83) opens it; the open sends
/// EventReward 0x14 and the server's state (0x14 / 0x15) fills it (vfunc_79 @0x140baf3a0). The grant packet's mode 0x17 answers a reward
/// receive: its item list is shown as reward notices while the window is up. Each frame runs its 100 ms step tick (vfunc_72 @0x140bafbc0).
/// </summary>
public partial class HudScene
{
    BingoEventDialogController bingo;
    MovieDialog bingoMovie;
    Action unwatchBingo;

    bool BingoOpen => bingo != null && !bingo.IsClosed && bingoMovie != null;
    /// <summary>Scripted runs: whether the bingo window is up.</summary>
    public bool BingoOpenScripted => BingoOpen;

    /// <summary>ToggleDialog(0x4f83): an open window closes, else it opens.</summary>
    void BingoMenu()
    {
        if (BingoOpen) { bingo.Close(); return; }
        OpenBingo();
    }

    void OpenBingo()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || BingoOpen) return;
        if (GuideRefusesOpen("BingoEventDialog")) return;
        if (bingoMovie != null) { bingoMovie.Host.Unload(); bingoMovie.QueueFree(); bingoMovie = null; }
        var c = new BingoEventDialogController(live.BingoBoard);
        c.PlaySound = name => FieldAudio.Instance?.PlayUi(name);
        // UIBingoEventDialog (@0x140bb4150, uibingoeventdialog.cpp:1169, :1180): ShowSystemNotice(..., 3, 1)
        c.SystemNotice = text => SystemNoticeText(text, SystemTextController.Info);
        Action<BingoStateMessage> state = c.OnState;
        Action<EventRewardGrant> granted = g =>
        {
            if (g.Mode != 0x17 || c.IsClosed) return;
            foreach (var (itemId, value) in g.Items) EnsureRewardNotify().ShowItemReward(itemId, value);
        };
        live.BingoStateReceived += state;
        live.EventRewardGranted += granted;
        unwatchBingo = () =>
        {
            unwatchBingo = null;
            live.BingoStateReceived -= state;
            live.EventRewardGranted -= granted;
            if (bingo == c && bingoMovie != null) c.CloseAtOnce();     // CloseClosableDialogs at the scene's leave
        };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            unwatchBingo?.Invoke();
            m.Host.Unload();
            m.QueueFree();
            if (bingoMovie == m) { bingoMovie = null; bingo = null; }
        };
        bingo = c; bingoMovie = m;
        c.Open();                                                    // vfunc_65: EventReward 0x14
        GD.Print($"bingo event: load={m.Loaded}");
        uiRoot.AddChild(m);
    }

    /// <summary>vfunc_72 while the window is up.</summary>
    void TickBingo()
    {
        if (BingoOpen) bingo.Tick((long)Time.GetTicksMsec());
    }

    /// <summary>Scripted runs: the state of the window, for the log.</summary>
    public string BingoText() =>
        $"bingo open={BingoOpen} stage={bingo?.Stage} checked={bingo?.Checked.Count} received={bingo?.Received.Count} called={bingo?.Called.Count} state={bingo?.State}";
}
