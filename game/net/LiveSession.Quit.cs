using Godot;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2Godot.Flow;

namespace Ms2Godot.Net;

/// <summary>
/// The way back to character select: the system menu's OnSelectCharacter sends RequestQuit (SendRequestQuit) and the menu stays; the server
/// answers GameToLogin 0x0F, which this part turns into the login server's character list.
/// </summary>
public partial class LiveSession
{
    /// <summary>OnMoveResult 0 for the login target (networkservice.cpp:899-901): the client switches the scene to character select (FUN_1417e25a0(0x620000d))
    /// at once, before ServerEnter and the list. The list is empty until <see cref="CharacterListReturned"/>.</summary>
    public event Action ReturnedToCharacterSelect;

    /// <summary>The login server's character list arrived after the switch (the client's RefreshLobby on the list messages).</summary>
    public event Action CharacterListReturned;

    /// <summary>
    /// CNetworkService::OnGameToLogin @0x14153bc00 (networkservice.cpp:928). An error shows GetFieldMoveErrorMessage's box and
    /// changes nothing. On 0 the client tears the field down at once (WorldService FUN_141bbc580(0, 2): every object and the own
    /// MyPC go, and the loading screen starts for map 2, <see cref="World.FieldContents.LeaveForLogin"/>), keeps the address, port and tokens (DAT_143ab2a48/2848/284c/2850), sets DAT_1439f4a78 to 1 (the login server is the
    /// target) and connects there (CSceneStateGame OnUpdate, scenestategame.cpp:1327: a 10 s timer, five ConnectTo calls; after the
    /// fifth timer the 0x20f / 7 box and the process ends, <see cref="GiveUp"/>). The good MoveResult switches to character select at
    /// once (<see cref="ReturnedToCharacterSelect"/>), then ServerEnter and the list follow (<see cref="LoginClient.ReturnWithRetriesAsync"/>).
    /// Each retry after the first connect puts s_reconnect_to_server with the retry count on the loading screen
    /// (scenestategame.cpp:1336-1342; <see cref="RetryLine"/>). MyPC::FUN_1415308d0 (mypc.cpp:4528) resets five debug switches,
    /// none of which this client has: DAT_143ae0fb0 the SetDebugMode key's mode, DAT_143ae0fb8 the world map's show-all key
    /// (uiscenegame.cpp:1215-1226), DAT_143ae0fb4 the god mode the housing and god mode tooltips read, DAT_143ae0fbc the user
    /// command that skips skill cooldowns (usercommandcli.cpp:2110, mypc.cpp:2543), g_nDebugUI the UI debug info
    /// (uiobject.cpp:202); so nothing is reset here.
    /// The field's nodes stay under the loading screen, out of input, until the scene switch frees them; the client's objects go at once.
    /// </summary>
    void OnGameToLogin(GameToLogin m)
    {
        if (!m.Ok)
        {
            GD.Print($"live: GameToLogin error {m.Error}");
            Ms2.Ui.Hud.MessageBoxQueue.ShowMessageBox(Ms2.Ui.FieldMoveError.TextWithHint(m.Error, Ms2.Ui.Hud.MessageBoxData.CommonByKey), 0, null, "");
            return;
        }
        NoteServer(m.Address?.ToString());
        GD.Print($"live: GameToLogin to {m.Address}:{m.Port}");
        LeaveGame();
        int ticket = NextMove(out var moveCt);   // a move under way is given up first: the return's screen is the one that stays
        World.FieldContents.LeaveForLogin(GetTree(), LoginProgressMap);
        ResetReconnect();
        var old = game;
        game = null;
        gameGeneration++;
        old?.Dispose();
        _ = ReturnAsync(m, ticket, moveCt);
    }

    /// <summary>The return as move <paramref name="ticket"/> (<see cref="NextMove"/>): once given up (the login scene, the
    /// session's exit, another move) it switches, fills and shows nothing, and a late connection goes.</summary>
    async System.Threading.Tasks.Task ReturnAsync(GameToLogin m, int ticket, System.Threading.CancellationToken ct)
    {
        bool Stale() => ct.IsCancellationRequested || ticket != moveTicket;
        try
        {
            // the packet's endpoint, as OnGameToLogin stores it (networkservice.cpp:928-937); the launch host only for 0.0.0.0
            string to = GameClient.HostOf(m.Address, host);
            NoteServer(to);
            GD.Print($"live: return connects to {GameClient.EndpointText(to, m.Port)}");
            var (o, next) = await LoginClient.ReturnWithRetriesAsync(to, m.Port, m.Token, accountId, machine,
                onMoveResult: () => Callable.From(() => { if (!Stale()) { Session.Characters = new(); World.FieldContents.LeaveEnded(); Ms2.Ui.FieldMoveCover.Lower(); ReturnedToCharacterSelect?.Invoke(); } }).CallDeferred(),
                ct: ct,
                onAttempt: n =>
                {
                    if (n < 2) return;   // the first connect is vfunc_4's (scenestategame.cpp:2023), which sets no text
                    string line = RetryLine(n - 1);
                    GD.Print($"live: return attempt {n}: {line}");
                    Callable.From(() => { if (!Stale()) World.FieldContents.MoveChannelMessage(line); }).CallDeferred();
                });
            if (Stale()) { next.Dispose(); return; }
            login?.Dispose();
            UseLogin(next);
            // deferred like the scene switch, so it runs after it: the switch empties the list, this fills it
            Callable.From(() =>
            {
                if (Stale()) return;
                Session.Characters = System.Linq.Enumerable.ToList(o.Characters);
                if (o.CharacterLimit > 0) CharacterLimit = o.CharacterLimit;
                if (o.CharacterRows > 0) CharacterRows = o.CharacterRows;
                CheckNames = o.CheckNames;
                LoginNotice.Clear();
                foreach (var ge in o.GameEvents) LoginNotice.Apply(ge);
                LobbyMap.Clear();
                foreach (var ge in o.GameEvents) LobbyMap.Apply(ge);
                CharacterCount.Clear();
                foreach (var ge in o.GameEvents) CharacterCount.Apply(ge);
                ApplyLobbyBurning(o);
                GD.Print($"live: back at character select, {o.Characters.Count} character(s)");
                CharacterListReturned?.Invoke();
                if (o.Notice is { } n && EntryNoticeBox(n, next.Profile.IsGms2, chosen) is { } said) Ms2.Ui.Hud.MessageBoxQueue.Show(said);
            }).CallDeferred();
        }
        catch (MoveRefusedException e)
        {
            if (Stale()) return;
            // the client's box over a login loading screen with no connection is a soft-lock (as MigrateAsync): the login scene
            ReturnToLoginScene();
            Ms2.Ui.Hud.MessageBoxQueue.ShowMessageBox(Ms2.Ui.FieldMoveError.TextWithHint(e.Error, Ms2.Ui.Hud.MessageBoxData.CommonByKey), 0, null, "");
        }
        catch (EntryNoticeException e) when (EntryNoticeBox(e.Notice, e.Gms2, chosen) is Ms2.Ui.Hud.MessageBoxData said)
        {
            if (Stale()) return;
            GD.PushWarning($"live: return to character select failed: {e.Message}");
            ReturnToLoginScene();
            Ms2.Ui.Hud.MessageBoxQueue.Show(said);   // after the return's reset, which closes the open boxes
        }
        catch (ReconnectGaveUpException)
        {
            if (!Stale()) GiveUp();
        }
        catch (System.OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (System.Exception e)
        {
            if (Stale()) return;   // the session's teardown (a disposed socket) or a later move: not this session's disconnect
            GD.PushWarning($"live: return to character select failed: {e.Message}");
            ShowDisconnect(DisconnectCode(e));
        }
    }

    /// <summary>
    /// The code of the disconnect box for a move that failed after its connect: the socket's error (WSA numbering, as
    /// CGameSocket::OnClose's nError), WSAETIMEDOUT for our entry's own time bound, else 0.
    /// </summary>
    static int DisconnectCode(System.Exception e)
    {
        for (var x = e; x != null; x = x.InnerException)
        {
            if (x is System.Net.Sockets.SocketException se) return (int)se.SocketErrorCode;
            if (x is System.TimeoutException) return (int)System.Net.Sockets.SocketError.TimedOut;
        }
        return 0;
    }

    /// <summary>The server move in progress (OnGameToGame, OnGameToLogin); a return to the login scene abandons it (FieldContents.ServerMove).</summary>
    int moveTicket;
    /// <summary>Cancels the move in progress's connect and entry (linked to the session's exit).</summary>
    System.Threading.CancellationTokenSource moveCts;

    /// <summary>A new server move: the one in progress is given up (its connect cancelled, its ticket stale).</summary>
    int NextMove(out System.Threading.CancellationToken ct)
    {
        CancelPendingMove();
        moveCts = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(exitCts.Token);
        ct = moveCts.Token;
        return moveTicket;
    }

    /// <summary>The server move in progress, if any, is given up: nothing it waits on loads over what comes next.</summary>
    void CancelPendingMove()
    {
        moveTicket++;
        moveCts?.Cancel();
        moveCts?.Dispose();
        moveCts = null;
        keptMap = 0;
        channelBody = null;
        entryHold.Clear();
        seamless.Clear();
        World.FieldContents.LeaveEnded();
    }

    /// <summary>
    /// The game state's leave, the same on every way out of it (CSceneStateGame::OnLeave @0x14170bfd0, scenestategame.cpp:1309-1323,
    /// runs whatever the next scene is): the time scale and blink end on the own PC first, the character goes
    /// (<see cref="LeaveCharacter"/>), the game scene's services shut down (CubeMapInformationService::OnShutdown @0x1410cef40 ->
    /// FUN_1410d0310, cubemapinformationservice_3.cpp:1107, 5455-5475) and no portal stays chosen. It runs once per game state
    /// (<see cref="gameLeft"/>): a return to character select that fails after its leave reaches the login scene with no second one.
    /// </summary>
    void LeaveGame()
    {
        if (gameLeft) return;
        gameLeft = true;
        ProfileImageService.CancelUploads();
        StopCombatEffects();
        LeaveCharacter();
        ResetCubeService();
        PortalAction.Current = null;
        ClearUgcBanners();
        FieldRewards.Clear();
        pendingDtTimeSync = false;     // a time sync queued for this game state's popup does not reach the next character's
        attendDialog?.DropPending();   // nor an attendance open or notice queued for its HUD
    }

    /// <summary>
    /// Scene 0x6200009, the login scene, from the game state without a GameToLogin (WindowService uMsg 0x465, windowservice.cpp:482-553;
    /// the reconnect's session end, reconnectionmanagercli.cpp:317-325; the name change's quit, scenestategame.cpp:6509-6529; the
    /// notice's forced quit): the game state's leave (<see cref="LeaveGame"/>), the central session reset
    /// (<see cref="ResetSessionCaches"/>, which cancels pending moves, clears timers/sockets/caches/UI locks),
    /// and no move cover left up, then the scene switch.
    /// </summary>
    public void ReturnToLoginScene()
    {
        CancelPendingMove();   // abandon any server move before LeaveGame tears down the field
        Migrating = false;
        LeaveGame();
        ResetSessionCaches();
        Ms2.Ui.FieldMoveCover.Lower();
        GameFlow.ReturnToLogin();
        World.FieldContents.DropCarriedCover();   // after the flow's own abandoned load released the cover it started
    }

    /// <summary>
    /// What goes with the character at the return to character select, so the next character entered starts from nothing of
    /// this one's. FUN_141bbc580(0, 2) drops every field object and the own MyPC (SetMyPC(0), worldservice_1.cpp:10098; ~MyPC,
    /// mypc.cpp:897-904): <see cref="DropOwnPc"/>, and a new <see cref="Me"/> (the own PC's user block, look, stats, titles and
    /// revival state; the next one comes from the next entry's own FieldAddUser) with its skill system's cooldowns
    /// (CSkillSystem is the MyPC's, MyPC::GetSkillSystem); the region skill objects (:10029-10056, 10073), the field properties
    /// (ClearFieldProperties, :10104) and the current map (m_284 / m_290, :10123-10126), which is <see cref="entry"/>: with
    /// none, the character select's fields build no game layers (<see cref="OnFieldBuilt"/>). The game UI scene's leave
    /// (UISceneGame::vfunc_49, uiscenegame.cpp:209-216) clears the party and its listing (CPartyManager::ClearPartyAndRecruitment,
    /// partymanager.cpp:425-441, with the battle records' party groups), the guild (CGuildManager::FUN_1413b5f90,
    /// guildmanager.cpp:236-255), the group chats (CGroupChatManager::FUN_14137e190, groupchatmanager.cpp:388) and the clubs and
    /// club invites (CClubClientManager::ClearClubsAndInvites @0x140b14c50, uiscenegame.cpp:216) and personal rankings
    /// (CGameRankingCli::ClearPersonal, uiscenegame.cpp:215). It also closes the open dialogs (CUIService::FUN_141ada610,
    /// uiservice.cpp:1142 → CloseClosableDialogs, :1496), and each dialog's close drops what its manager holds for it: the trade
    /// partner (UITradeDialogEx::vfunc_67, uitradedialogex.cpp:150-165), the item lock, break, enchant and scroll dialogs' items and
    /// the guild search. Ours close with the HUD's scene leave, which comes after this, so <see cref="DropDialogState"/> does that here.
    /// It resets the closet dialog's tabs (UISceneGame::vfunc_49 @0x141ac74f0, uiscenegame.cpp:230-231 → UIClosetDialog::ResetTabs
    /// @0x140be18a0, uiclosetdialog.cpp:1608-1613): the server sends only the tabs a character has, so another's would stay. The skin
    /// items go with the PCs that wear them. The summoned pet's uid is the own PC's: the next own PC's FieldAddUser sets it again, to
    /// 0 without a pet (CSceneStateGame, scenestategame.cpp:11295 → SetSummonUid). Until that one the client reads the old uid;
    /// ours is dropped with the PC. STILL-OPEN: the uid in our own FieldAddUser is not read, the summon's own packet sets it.
    /// The client keeps the rest
    /// (the item, quest, key table, trophy and other managers): the next entry's load packets replace them.
    /// </summary>
    void LeaveCharacter()
    {
        FishingFieldLeft();   // OnGameToLogin's FUN_141bbc580 (networkservice.cpp:935) → CFishingManager::FUN_140cdac20
        DropOwnPc();
        Me = new MyCharacter();
        WireMe();
        cooltimes = null;
        triggerField = null;
        homeUgcMap = 0; homeUgcGroup = 0; cubeLocksTriedThisField = false;
        regionSkills.Clear(); RegionSkillLog.Clear(); ClearFieldEffects(); FieldProperties.Clear(); HitEffects.Clear();
        RandomTargetEffects.Stop(0); randomTargetHost?.Clear(); randomTargetHost = null; RandomTargetEffects.Host = null;
        Cinematic.ClearTalks();   // FUN_141bbc580 (worldservice_1.cpp:10019) -> CUIService::FUN_141adb900 (uiservice.cpp:1327-1329), as at a field move
        Cinematic.FieldUnloaded(); Movie.Stop(hasLocalPlayer: false);   // the pc's cutscene key layers (0x4e58, 0x4e7e) go with the character
        TriggerEditor.Reset();   // the trigger editor's dialog goes with the character's UI
        entry = null;
        fieldEntry.TornDown();   // OnGameToLogin runs FUN_141bbc580 too: WorldService's field id is 0 until the next entry
        chosen = null;
        Party.ClearPartyAndRecruitment();
        Guilds.LeaveGame();
        DropDialogState();
        ClosetTabs.Clear();
        SkinItems.Clear();
        Pets.Reset();
        GroupChats.Clear();
        clubs?.Clear();
        gameRanking?.ClearPersonal();
        Furnishing.Clear();
        StoredFurnishing.Clear();
        Mastery.Clear();   // resets g_143ab3150 + Loaded in-place so the next character reloads mastery exp and counts
    }

    /// <summary>
    /// What the open dialogs' closes clear in the session's books. Nothing is sent: the closes' packets (trade mode 7, the lock and
    /// break resets) are for a game session that has ended or is ending, and the server drops its side with it.
    /// </summary>
    void DropDialogState()
    {
        trades?.Reset();
        LockBook.Clear();
        BreakManager.Clear();
        EnchantBook.Clear();
        ScrollBook.Clear();
        Guilds.ClearSearchResults();
    }

    /// <summary>The map OnGameToLogin's FUN_141bbc580 starts the loading screen for (networkservice.cpp:935).</summary>
    public const int LoginProgressMap = 2;

    /// <summary>The loading screen's line at retry <paramref name="retry"/> (m_nRetry after its increment, 1 to 5):
    /// FUN_14028dfa0(L"s_reconnect_to_server", m_nRetry), the common string formatted with the count.</summary>
    public static string RetryLine(int retry) =>
        Ms2.Quest.ClientFormat.Format(Ms2.Ui.Hud.MessageBoxData.CommonByKey("s_reconnect_to_server") ?? "", retry);

    /// <summary>
    /// Reconnect retry exhaustion (CSceneStateGame::OnUpdate, scenestategame.cpp:1348-1357 and CSceneStateMove):
    /// instead of forcing TerminateProcess, cleanly tears down the session to the Login screen and shows a two-button
    /// disconnect box ("Return to Login" / "Exit Game") with a readable hint.
    /// </summary>
    void GiveUp()
    {
        GD.PushWarning("live: no connection after the last attempt: returning to login");
        ReturnToLoginScene();
        string text = Ms2.Ui.DisconnectNotice.FormatGiveUpWithHint(Ms2.Ui.Hud.MessageBoxData.Common);
        Ms2.Ui.Hud.MessageBoxQueue.Show(Ms2.Ui.DisconnectNotice.BuildDisconnectBox(text, null, GameFlow.ExitGame));
    }
}
