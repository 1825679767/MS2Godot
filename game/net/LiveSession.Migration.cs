using Godot;
using Ms2.Net;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// The move to another game server (a dungeon room, a channel change): GameToGame 0x10, then the next server's key check and
/// field entry. The client's path: CNetworkService::OnGameToGame stores the address and tokens, tears the field down and goes
/// to CSceneStateMove; its OnUpdate connects to the stored address; OnRequestKey answers with the tokens (ResponseKey);
/// OnMoveResult 0 goes back to the game state (DAT_1439f4a78 is 2: state 0x620000c, no SendServerEnter); the next server's
/// RequestFieldEnter loads the field there.
/// </summary>
public partial class LiveSession
{
    /// <summary>A GameToGame is in progress: the old connection is gone and the next server's entry has not come yet.</summary>
    public bool Migrating { get; private set; }
    bool leftExtendedServer;   // the server a move leaves was an extended one (ExtendedServer)
    /// <summary>
    /// WorldService's field id (GetFieldId, m_284): every field entry's map (<see cref="Ms2.Net.FieldEntry.WorldFieldId"/>, set by the
    /// login's and the next server's entry too), except from a GameToGame until the next field entry, where FUN_141bbc580(0, field)
    /// has set it to 0 (worldservice_1.cpp:10120) before the state change closes the dialogs. The dungeon closing photo's close
    /// compares it with its field (uidungeonclosingphotodialog.cpp:224), so a server move opens no reward window.
    /// </summary>
    public int WorldFieldId => fieldEntry.WorldFieldId;
    /// <summary>The GameToGame moves the next server took (a scripted run counts them).</summary>
    public int Migrations { get; private set; }

    /// <summary>CSceneStateMove's reconnect timer (m_timer.Start(10000), GameClient.MoveConnectWaitMs) and its retry limit (m_nRetry &lt; 5).</summary>
    const int ReconnectWaitMs = GameClient.MoveConnectWaitMs, ReconnectRetries = 5;

    /// <summary>Cancelled when the session leaves the tree (_ExitTree): a move still connecting stops and leaves nothing behind.</summary>
    readonly System.Threading.CancellationTokenSource exitCts = new();

    /// <summary>UISystemMenuDialog::vfunc_79 (@0x141b13570, uisystemmenudialog.cpp:282) and UIMinimapDialog::vfunc_79 (@0x141a37080, uiminimapentity.cpp:1385): raised when GameToGame returned an error so the channel dropdowns restore the current channel.</summary>
    public event Action<byte> GameToGameFailed;

    /// <summary>A GameToGame let the old server's connection go: what that server was asked is not answered any more.</summary>
    public event Action ServerLeft;

    /// <summary>
    /// CNetworkService::OnGameToGame @0x14153be30 (networkservice.cpp:942). An error shows GetFieldMoveErrorMessage's box and
    /// resets any open channel dropdowns. On 0: the address, port, tokens, field (DAT_143ab2890) and kind (DAT_143ab284a) are kept;
    /// WorldService FUN_141bbc580(0, field) tears the field down (every object and the own MyPC go, the loading screen starts
    /// for <c>field</c>); CStateService FUN_1417e25a0(0x620003b) goes to CSceneStateMove; MyPC::FUN_1415308d0 resets the
    /// debug switches (none is ported). Here the teardown is the field move FieldContents.ServerMove starts (its loading
    /// screen), held until the next server's entry came; the old connection is let go (the server closes it after the
    /// packet, and the client's ConnectTo replaces its socket).
    /// </summary>
    void OnGameToGame(GameToGame m)
    {
        if (!m.Ok)
        {
            GD.Print($"live: GameToGame error {m.Error}");
            seamless.Clear();
            GameToGameFailed?.Invoke(m.Error);
            Ms2.Ui.Hud.MessageBoxQueue.ShowMessageBox(Ms2.Ui.FieldMoveError.TextWithHint(m.Error, Ms2.Ui.Hud.MessageBoxData.CommonByKey), 0, null, "");
            return;
        }
        NoteServer(m.Address?.ToString());
        GD.Print($"live: GameToGame to {m.Address}:{m.Port} field {m.FieldId} kind {m.Kind}");
        int keep = TakeKeptField(m);   // both servers' word on it: the field stays until the next one's entry
        if (keep == 0) TearDownForMove();
        moveClock.Restart();
        ResetReconnect();
        FieldRewards.Clear();    // they are the old server's; the next one sends its own
        leftExtendedServer = ExtendedServer;
        var old = game;
        game = null;
        gameGeneration++;   // the old transport's late events are not this move's
        old?.Dispose();
        Migrating = true;
        ServerLeft?.Invoke();
        int ticket = NextMove(out var moveCt);
        keptMap = keep;
        if (keep == 0) Ms2Godot.World.FieldContents.ServerMove(GetTree(), m.FieldId, () => !Migrating, () => ticket != moveTicket);
        else LimitKeptMove(m.FieldId, ticket);
        _ = MigrateAsync(m, ticket, moveCt);
    }

    /// <summary>
    /// CSceneStateMove::OnUpdate @0x14174cb70 (scenestatemove.cpp:79): ConnectTo the stored address, a 10 s timer; when it runs
    /// out unconnected, m_nRetry goes up and the next update connects again (the connect at the top runs whatever m_nRetry
    /// is, so the fifth failure still makes a sixth attempt, given up when its timer runs out). Each connect here is bounded by
    /// that 10 s (a connect not made by then is a failed attempt). The address is the packet's (DAT_143ab2a48,
    /// networkservice.cpp:951), except that the command line's --ip host, when set, replaces it (<c>host</c>: a test setup whose
    /// servers announce an address this machine cannot reach). Connected, the key check and the entry run as at login (GameClient.EnterAsync:
    /// OnRequestKey's ResponseKey with the GameToGame tokens, OnMoveResult, then the packets up to RequestFieldEnter).
    /// A MoveResult error shows GetFieldMoveErrorMessage's box (OnMoveResult, networkservice.cpp:905). In the client the state
    /// stays: CSceneStateMove takes nothing down (scenestatemove.cpp) and its loading screen stays up over the box with no
    /// connection left, for good. That soft-lock is not kept: the move goes back to the login scene (<see cref="ReturnToLoginScene"/>)
    /// and the box shows there. A failure after the connect was made (the connection closed in the entry, our entry's own time
    /// bound) is the client's CGameSocket::OnClose -> uMsg 0x465 (gamesocket.cpp:219-230): the login scene and the disconnect box
    /// (<see cref="ShowDisconnect"/>); the client retries only a connect not made (scenestatemove.cpp:79-93).
    /// A server that ends the entry with a notice (<see cref="EntryNoticeException"/>) has its text in the box instead, also over the login scene.
    /// STILL-OPEN: the first attempt's chat line (Unk_SSGFormatMsg 0x2dd with the address and port) and the retry text on the
    /// loading screen (UILoadingProgress::SetMoveChannelMessage, "s_reconnect_to_server" with the attempt number and
    /// "s_reconnect_to_server_fail" on kind 0x11 restore). After the sixth attempt, kind 0x11 restores the saved server address
    /// once via <see cref="savedAddress"/> before giving up with the 0x20f/7 box (<see cref="GiveUp"/>).
    /// The move is <paramref name="ticket"/>: a return to the login scene, the session's exit or the next move cancels
    /// <paramref name="ct"/> and takes the next ticket, and from then this move takes nothing, loads nothing and shows nothing
    /// (a late entry's connection goes, a late failure is not this session's).
    /// </summary>
    async Task MigrateAsync(GameToGame m, int ticket, System.Threading.CancellationToken ct)
    {
        bool Stale() => ct.IsCancellationRequested || ticket != moveTicket;
        string targetHost = GameClient.HostOf(m.Address, host);
        ushort targetPort = m.Port;
        NoteServer(targetHost);
        bool restored = false;
        for (int attempt = 0; ; attempt++)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                GD.Print($"live: GameToGame connects to {ShownEndpoint(targetHost, targetPort)} (attempt {attempt + 1})");
                var (e, t) = await GameClient.EnterEndpointAsync(targetHost, targetPort, m.Token, accountId, machine, ct: ct, requestGlobalFactor: !Factors.Applied, banWordVersion: BanWords.Version);
                // the move was given up while the entry ran: nothing is taken, the connection goes
                if (Stale()) { t.Dispose(); return; }
                bool swap = keptMap != 0 && SeamlessChannelMove.Kept(e, keptMap) && KeepableMap() == keptMap;
                if (!swap) DropKeptField(m.FieldId, ticket);
                (entry, game) = (e, t);
                NoteGameEndpoint(targetHost, targetPort);
                AttachGameReconnect(game);
                Migrations++;
                GD.Print($"live: GameToGame entry after {moveClock.ElapsedMilliseconds} ms ({attempt + 1} attempt(s)){(swap ? ", the field stays" : "")}");
                if (swap) { SwapChannel(); return; }
                TakeEntry();
                // the loading screen was for the GameToGame's field (DAT_143ab2890); the field built is the entry's
                if (entry.Field.MapId != m.FieldId) Ms2Godot.World.FieldContents.ServerMove(GetTree(), entry.Field.MapId, abandoned: () => ticket != moveTicket);
                FieldMoveStarted?.Invoke(entry.Field);
                Migrating = false;
                return;
            }
            catch (MoveRefusedException e)
            {
                if (Stale()) return;
                DropKeptField(m.FieldId, ticket);
                GD.Print($"live: GameToGame key refused, move error {e.Error}");
                ReturnToLoginScene();
                Ms2.Ui.Hud.MessageBoxQueue.ShowMessageBox(Ms2.Ui.FieldMoveError.TextWithHint(e.Error, Ms2.Ui.Hud.MessageBoxData.CommonByKey), 0, null, "");
                return;
            }
            catch (EntryNoticeException e) when (EntryNoticeBox(e.Notice, e.Gms2, chosen) is Ms2.Ui.Hud.MessageBoxData said)
            {
                if (Stale()) return;
                DropKeptField(m.FieldId, ticket);
                GD.PushWarning($"live: GameToGame entry failed: {e.Message}");
                ReturnToLoginScene();
                Ms2.Ui.Hud.MessageBoxQueue.Show(said);   // after the return's reset, which closes the open boxes
                return;
            }
            catch (System.Net.Sockets.SocketException e) when (attempt < ReconnectRetries)
            {
                if (Stale()) return;
                DropKeptField(m.FieldId, ticket);
                GD.PushWarning($"live: GameToGame connect attempt {attempt + 1} failed: {e.Message}");
                int left = ReconnectWaitMs - (int)clock.ElapsedMilliseconds;
                try { if (left > 0) await Task.Delay(left, ct); }
                catch (OperationCanceledException) { return; }
                if (Stale()) return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (System.Net.Sockets.SocketException e)
            {
                if (Stale()) return;
                DropKeptField(m.FieldId, ticket);
                GD.PushWarning($"live: GameToGame connect attempt {attempt + 1} failed: {e.Message}");
                // CSceneStateMove::OnUpdate (scenestatemove.cpp:95-110): kind 0x11 restores the saved server address once before giving up
                if (savedAddress.TryRestore(m.Kind, ref restored, out targetHost, out targetPort))
                {
                    NoteServer(targetHost);
                    GD.Print($"live: GameToGame restores saved server address {ShownEndpoint(targetHost, targetPort)}");
                    attempt = -1;
                    continue;
                }
                // the run out of attempts: the 0x20f / 7 box, then the process ends (scenestategame.cpp:1348-1357 and its CSceneStateMove twin)
                GiveUp();
                return;
            }
            catch (Exception e)
            {
                if (Stale()) return;   // the session's teardown (a disposed socket) or a later move: not this session's disconnect
                DropKeptField(m.FieldId, ticket);
                GD.PushWarning($"live: GameToGame failed: {e.Message}");
                ShowDisconnect(DisconnectCode(e));
                return;
            }
        }
    }
}
