using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The roulette dialog, UIRouletteDialog (0x4e6d, movie uiroulettedialog, uirewardnotify.cpp:857-1112) as <see cref="RouletteDialogController"/> over the
/// session's <see cref="RouletteBoard"/>. The talk action RouletteDialog sends BonusGame 0 (uitalkcinematic.cpp:1133); the server's mode 1 opens the
/// dialog through the talk's OpenOrQueueDialog (queued behind the talk window), its mode 2 starts the spins on the open dialog.
/// </summary>
public partial class HudScene
{
    RouletteDialogController roulette;
    MovieDialog rouletteMovie;

    bool RouletteOpen => roulette != null && !roulette.IsClosed && rouletteMovie != null;
    /// <summary>Scripted runs: whether the roulette dialog is up.</summary>
    public bool RouletteOpenScripted => RouletteOpen;

    /// <summary>The talk action RouletteDialog: BonusGame 0 with the argument as an atoi.</summary>
    void StartRoulette(string argument) => Ms2Godot.Net.LiveSession.Instance?.Roulette.SendStart(argument);

    /// <summary>The packet's effect on the dialog after the board took it (OnRoulettePacket): mode 1 queues the dialog, mode 2 starts its spins.</summary>
    void OnRoulettePacket(RouletteMessage m, bool applied)
    {
        if (!applied || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (m.Mode == RouletteMessage.Open) live.TalkDialogs.OpenOrQueue(RouletteDialogController.Name, "");
        else if (RouletteOpen) roulette.StartSpins();
    }

    /// <summary>UIDialog::vfunc_65 through OpenOrQueueDialog: a dialog that is closed opens.</summary>
    void OpenRoulette()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || RouletteOpen) return;
        if (rouletteMovie != null) { rouletteMovie.Host.Unload(); rouletteMovie.QueueFree(); rouletteMovie = null; }
        var c = new RouletteDialogController(live.Roulette)
        {
            PlaySound = name => FieldAudio.Instance?.PlayUi(name),
            PlayHandleSound = name => FieldAudio.Instance?.PlayUiHandle(name) ?? 0,
            StopSound = handle => FieldAudio.Instance?.StopUi(handle),
            RewardNotice = (id, rank) => EnsureRewardNotify().ShowItemReward(id, rank),
            SendTalkEnd = live.EndTalkMode0,
            LowerCutGlobalY = () => World.NpcTalk.Current?.LowerCutGlobalY ?? -1,
            TalkStageH = () => World.NpcTalk.Current?.StageH ?? 0,
            CurrentPageName = () => World.NpcTalk.Current?.CurrentPageName ?? "",
            ReplaceWords = ReplaceWords,
            ShowSpinPage = (item, title, page) =>
            {
                if (World.NpcTalk.Current?.Cinematic is not { } talk) return;
                if (item != null) talk.ShowRewardPage(new[] { item }, title, 0, 0, 0);
                talk.ModifyScript(page, "");
            },
        };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (rouletteMovie == m) { rouletteMovie = null; roulette = null; }
        };
        roulette = c; rouletteMovie = m;
        GD.Print($"roulette: load={m.Loaded}");
        uiRoot.AddChild(m);
    }

    /// <summary>Scripted runs: the state of the dialog, for the log.</summary>
    public string RouletteText() =>
        $"roulette open={RouletteOpen} slots={roulette?.Binds.Count} spins={roulette?.Board.Spins.Count} index={roulette?.Board.SpinIndex}";
}
