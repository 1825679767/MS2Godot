using Godot;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2Godot.Flow;

namespace Ms2Godot.Net;

/// <summary>
/// Reconnect wiring on the live game connection (CReconnectionManagerCli, reconnectionmanagercli.cpp @0x140aace60-0x140aadd70;
/// WindowService uMsg 0x465, windowservice.cpp:482-555; CSceneStateGame::OnLeave, scenestategame.cpp:1312).
/// </summary>
public partial class LiveSession
{
    /// <summary>UIReconnectTopLayerNotify (0x4f78): raised on the main thread with (attempt, maxAttempts) while reconnecting.</summary>
    public event Action<int, int> ReconnectProgress;
    /// <summary>UIReconnectTopLayerNotify (0x4f78): raised on the main thread when the reconnect notice hides.</summary>
    public event Action ReconnectProgressHidden;

    /// <summary>
    /// The game session's generation: a new game connection (<see cref="AttachGameReconnect"/>) and every way out of it (the
    /// server moves, the return to the login scene, the quit's disconnect) take the next one. A transport's deferred events act
    /// only while their generation is current. The give-up and the session end are not tied to <c>game</c> still being the
    /// transport: _Process lets a closed transport go (game = null) in the same frame, before those deferred calls run, and
    /// leaves the box and the login scene to them (OnGameConnectionLost returns on code 0).
    /// </summary>
    int gameGeneration;

    /// <summary>Binds a newly opened game transport's reconnection identity and main-thread UI/scene callbacks.</summary>
    void AttachGameReconnect(TcpTransport g)
    {
        if (g == null) return;
        int gen = ++gameGeneration;
        BalanceConnected(g);
        UpdateReconnectIdentity(g);
        g.ClientClosing = ShutdownNotices.Closing;   // g_socketClosing outlives a server move
        g.ReconnectProgress += (attempt, max) =>
        {
            Callable.From(() =>
            {
                if (exitCts.IsCancellationRequested || gen != gameGeneration || game != g) return;
                if (LiveCheck) GD.Print($"live: reconnect progress {attempt}/{max}");
                ReconnectProgress?.Invoke(attempt, max);
            }).CallDeferred();
        };
        g.ReconnectProgressHidden += () =>
        {
            Callable.From(() =>
            {
                if (exitCts.IsCancellationRequested || gen != gameGeneration || game != g) return;
                ReconnectProgressHidden?.Invoke();
            }).CallDeferred();
        };
        g.SessionEnded += () =>
        {
            Callable.From(() =>
            {
                if (exitCts.IsCancellationRequested || gen != gameGeneration) return;
                OnReconnectSessionEnded();
            }).CallDeferred();
        };
        g.ReconnectGaveUp += code =>
        {
            Callable.From(() =>
            {
                if (exitCts.IsCancellationRequested || gen != gameGeneration) return;
                OnReconnectGaveUp(code);
            }).CallDeferred();
        };
    }

    /// <summary>Sets accountId (DAT_143ab2820), characterId (DAT_143ab2828, OnServerEnter) and dashed machine id on the reconnection manager.</summary>
    void UpdateReconnectIdentity(TcpTransport g = null)
    {
        var target = g ?? game;
        if (target == null) return;
        target.Reconnection.SetIdentity(accountId, entry?.Enter?.CharacterId ?? 0, MachineIdText.Format(machine));
    }

    /// <summary>CSceneStateGame::OnLeave (@0x14170bfd0, scenestategame.cpp:1312): resets CReconnectionManagerCli and hides any progress notice.</summary>
    void ResetReconnect()
    {
        game?.Reconnection.Reset();
        ReconnectProgressHidden?.Invoke();
    }

    /// <summary>UIReconnectTopLayerNotify "onCancel" (@0x140e7ffa0, uireconnecttoplayernotify.cpp:67-72): DisableReconnect.</summary>
    public void CancelReconnect()
    {
        if (LiveCheck) GD.Print("live: reconnect cancelled");
        game?.Reconnection.Disable();
        ReconnectProgressHidden?.Invoke();
    }

    /// <summary>CReconnectionManagerCli::OnReconnectPacket kind 3 in game (reconnectionmanagercli.cpp:317-325): SendRequestQuitAndDisconnect, scene 0x6200009, disconnect box with Return to Login / Exit Game.</summary>
    void OnReconnectSessionEnded()
    {
        GD.PushWarning("live: reconnect session ended (kind 3)");
        _ = SendRequestQuitAndDisconnect();   // the progress notice hides in ReturnToLoginScene's ResetReconnect
        ReturnToLoginScene();
        string text = Ms2.Ui.DisconnectNotice.FormatSessionEndedWithHint(Ms2.Ui.Hud.MessageBoxData.Common);
        if (!string.IsNullOrEmpty(text))
            Ms2.Ui.Hud.MessageBoxQueue.Show(Ms2.Ui.DisconnectNotice.BuildDisconnectBox(text, null, GameFlow.ExitGame));
    }

    /// <summary>WindowService uMsg 0x465 when reconnect gave up (windowservice.cpp:482-555): scene 0x6200009 and the 0x20f / 0xc69 disconnect box.</summary>
    void OnReconnectGaveUp(int code)
    {
        GD.PushWarning($"live: reconnect gave up, code {code}");
        ShowDisconnect(code);
    }

    /// <summary>
    /// CGameSocket::OnClose (@0x1412651a0, gamesocket.cpp:219-230): a game socket closed with an error the client did not cause posts
    /// uMsg 0x465 with the error; a close with error 0 posts nothing. When no reconnect takes it (ShouldReconnect false, which is
    /// the case whenever the server never sent its reconnect context; a reconnect in progress keeps the transport open), WindowService
    /// goes to scene 0x6200009 and shows the 0x20f / 0xc69 disconnect box with the reason and the code (windowservice.cpp:453-553).
    /// </summary>
    void OnGameConnectionLost(int code)
    {
        if (code == 0) return;
        if (ShutdownNotices.Closing) return;   // g_socketClosing (:228): the shutdown's own box stays
        GD.PushWarning($"live: game connection lost, socket error {code}");
        ShowDisconnect(code);
    }

    /// <summary>WindowService uMsg 0x465's unhandled branch (windowservice.cpp:482-553): scene 0x6200009, then the disconnect box with Return to Login / Exit Game.</summary>
    internal void ShowDisconnect(int code)
    {
        ReturnToLoginScene();   // resets all session state, sockets, and progress notice
        string text = Ms2.Ui.DisconnectNotice.FormatDisconnectWithHint(code, Ms2.Ui.Hud.MessageBoxData.Common);
        if (!string.IsNullOrEmpty(text))
            Ms2.Ui.Hud.MessageBoxQueue.Show(Ms2.Ui.DisconnectNotice.BuildDisconnectBox(text, null, GameFlow.ExitGame));
    }

    /// <summary>OnGvg kind 7 (CContentShutdownManager::FUN_140cca720, networkservice.cpp:817): server content shutdown flags.</summary>
    public readonly Ms2.Ui.ContentShutdownState ContentShutdown = new();

    /// <summary>OnGvg kind 34's third value (DAT_143ab2974, networkservice.cpp:829): the blueprint market's preview cool-down in
    /// seconds (UIBlueprintMarketDialog::Preview @0x140bbc870 waits it times 1000 ms); 0 until the server sends it.</summary>
    public int BlueprintPreviewCooldownSeconds { get; private set; }

    /// <summary>OnGvg kind 34's first value (DAT_143ab2964, networkservice.cpp:829): the max character level FUN_1409313b0
    /// (unit_14092f420_accountsessionstate.cpp:989-1000) asks of a billboard install; 0 until the server sends it.</summary>
    public int SpammerMinLevel { get; private set; }

    /// <summary>OnGvg kind 34's second value (DAT_143ab2970, networkservice.cpp:829): the adventure level FUN_1409313b0 asks of a
    /// billboard install; 0 until the server sends it.</summary>
    public int SpammerMinAdventureLevel { get; private set; }

    /// <summary>CNetworkService::OnGvg (@0x14153a8f0, networkservice.cpp:811-832): ClientSession already applied kind 43 to the socket;
    /// kind 7 updates <see cref="ContentShutdown"/> (:817); kind 42 sets the dungeon record's rates (OnRates, :819); kind 34 keeps
    /// its values (DAT_143ab2964 / 2970 / 2974, :829); the rest is decoded for the live check log only.</summary>
    void OnGvg(Ms2.Net.Wire.RawPacket p)
    {
        if (GvgOptions.FindContentShutdown(p.Reader()) is { } shutdown) ContentShutdown.Apply(shutdown.DisabledContents, GameProfile?.IsGms2 == true);
        if (GvgOptions.FindDungeonRates(p.Reader()) is { } rates) DungeonRecords.OnRates(rates.RateA, rates.RateB);
        if (GvgOptions.FindGroupState(p.Reader()) is { } group)
        {
            SpammerMinLevel = (ushort)group.Value0;
            SpammerMinAdventureLevel = group.Value1;
            BlueprintPreviewCooldownSeconds = group.Value2;
        }
        if (!LiveCheck) return;
        var entries = GvgOptions.ReadAll(p.Reader());
        GD.Print($"live: Gvg ({entries.Count} group(s): {string.Join(", ", entries.Select(e => e.Kind))})");
    }
}
