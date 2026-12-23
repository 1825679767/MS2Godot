using Godot;
using Ms2.Net;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// The rest of the client's session packets on the game connection: each is read whole (its layout checked) and does what
/// the client's handler does where that is ported; the others print one not-ported line.
/// VersionResult (<see cref="Ms2.Ui.SessionBoxes.ShowVersionResult"/>, box 0x214 tagged "forcelogin", networkservice.cpp:854),
/// WaitingTicketUpdate (<see cref="Ms2.Ui.SessionBoxes.ShowWaitingTicketUpdate"/>, scenestatemulti.cpp:733-763, cancel sends
/// <see cref="WaitingTicketCancelRequest"/>), and RelocateWorld mode 2 error (<see cref="Ms2.Ui.SessionBoxes.ShowRelocateWorldError"/>,
/// box 0x227) are handled on both login and game connections.
/// STILL-OPEN: DataPatch (COnlinePatchManagerCli, onlinepatchmanagercli.cpp:110), RelocateWorld's live world transfer
/// (CSceneStateRelocateWorld 0x6200042 and RequestKey RelocateWorld 5, networkservice.cpp:861-868; no retail recording has a
/// RelocateWorld packet and the Maple2 server never writes one: mode 0 is read and dropped, modes 2 (result 0) and 4 are logged once), and BypassKey's value
/// in ResponseLogin. The idle timer (<see cref="IdleTimer"/>) is ported
/// with its four callers, and WorldService::OnGameStart (@0x141bcf9f0, worldservice_1.cpp:5774-5781) sends Attendance mode 1
/// before ResetIdleTimer; STILL-OPEN there: the start's skip while the sub scene is 0x620001b (:823), and the other Unk_PCMove::IsActionKeyDown users
/// (the get key 0x493e3 mypc.cpp:4740, the ride attack 0x49401 ridee.cpp:719, the zoom actions 300008/300009 of the console and RPG camera modes, consolecameramode.cpp:142 and rpgcameramode.cpp:145-147; the target and home modes' are polled by HudScene.TickCameraZoomKeys).
/// </summary>
public partial class LiveSession
{
    WorldIdleTimer idleTimer;

    /// <summary>CNetworkService::OnTimeSyncResponse case 4 (networkservice.cpp:783-787): (serverTime, bonus) for UIUpperHudDialog::SetVersionText.</summary>
    public event Action<long, long> VersionTimeReceived;

    /// <summary>WorldService's idle timer (m_a70/m_a74/m_a78): the clock is GetTickCountMs2, the send is SendSyncWorld.</summary>
    internal WorldIdleTimer IdleTimer => idleTimer ??= new WorldIdleTimer(WorldIdleTimer.SystemTick, idle =>
    {
        if (LiveCheck) GD.Print($"live: SyncWorld sent, idle {idle}");
        Send(new SyncWorldRequest(idle));
    });

    /// <summary>WorldService::FUN_141bca1e0 (@0x141bca1e0, worldservice_1.cpp:794-800), from UIServerListDialog::EnterGame
    /// (uiserverlistdialog.cpp:634): the next world update with the own pc in runs OnGameStart.</summary>
    bool gameStartPending;

    /// <summary>WorldService::FUN_141bca240 (@0x141bca240, worldservice_1.cpp:817-834) up to its OnGameStart branch: with the own pc
    /// in and a start pending, OnGameStart (@0x141bcf9f0, :5774-5782) sends Attendance mode 1 and resets the idle timer, once per EnterGame.</summary>
    internal void TickGameStart()
    {
        if (!gameStartPending || player == null || !IsInstanceValid(player) || !player.Live) return;
        gameStartPending = false;
        for (int n = Ms2.Ui.ReturnUserBuffNotice.Lines(ItemBuffs.All, UserValues); n > 0; n--)     // NotifyGameStart (:5777)
            Ui.HudScene.ChatLog.AddSystemLine(Ms2.Ui.Hud.MessageBoxData.CommonByKey(Ms2.Ui.ReturnUserBuffNotice.TextKey), Ms2.Ui.Hud.TalkKind.SystemNotice);
        Send(new AttendanceInitRequest());
        IdleTimer.ResetIdleTimer();
    }

    bool HandleSessionPacket(Ms2.Net.Wire.RawPacket p)
    {
        if (game.Is(p, Inbound.AaErr))
        {
            AaErr.Read(p.Reader());
            // CNetworkService::OnAaErr @0x14153e150 (networkservice.cpp:1080): FUN_141275260(0xc07, 1, 1), a common system notice
            string text = Ms2.Ui.Hud.MessageBoxData.Common(AaErr.NoticeStringId);
            if (!string.IsNullOrEmpty(text)) SystemNoticeSink?.Invoke(text);
            if (LiveCheck) GD.Print("live: AaErr notice 0xc07");
            return true;
        }
        if (game.Is(p, Inbound.VersionResult))
        {
            VersionResult.Read(p.Reader());
            ShowVersionResultBox();
            return true;
        }
        if (game.Is(p, Inbound.DataPatch)) { NotApplied.Print("live: DataPatch not ported (onlinepatchmanagercli.cpp:110)"); return true; }
        if (game.Is(p, Inbound.BypassKey)) { BypassKey.Read(p.Reader()); NotApplied.Print("live: BypassKey not ported (networkservice.cpp:891)"); return true; }
        if (game.Is(p, Inbound.RelocateWorld))
        {
            var reloc = RelocateWorldMessage.Read(p.Reader());
            if (reloc is RelocateWorldMessage.Transfer { Result: not 0 } err)
                Ms2.Ui.SessionBoxes.ShowRelocateWorldError(err.Result);
            else if (reloc is not RelocateWorldMessage.WorldList)
                NotApplied.Print("live: RelocateWorld transfer not ported (CSceneStateRelocateWorld, networkservice.cpp:957)");
            return true;
        }
        if (game.Is(p, Inbound.WaitingTicketUpdate))
        {
            var w = WaitingTicketUpdate.Read(p.Reader());
            ShowWaitingTicketBox(w.WaitingCount, game);
            return true;
        }
        if (game.Is(p, Inbound.WorldTimeSync))
        {
            // CNetworkService::OnWorldTimeSync @0x14153a8a0 (networkservice.cpp:806-809): WorldService::SetIdleInterval(i32)
            var sync = WorldTimeSync.Read(p.Reader());
            IdleTimer.SetIdleInterval(sync.IdleIntervalMs);
            if (LiveCheck) GD.Print($"live: WorldTimeSync idle interval {sync.IdleIntervalMs} ms");
            return true;
        }
        if (game.Is(p, Inbound.ResponseTimeSync))
        {
            // UIDTAttendPopup::OnPacket @0x140c04640 (uidtattendpopup.cpp:85): its handler of opcode 0x11 reads the command byte; command 3
            // (the time CMainSystem keeps, applied by the session) makes the popup read its visibility again. Packets arriving before the
            // HUD builds the popup are queued via QueueDtTimeSync so WatchDtAttend replays them.
            // Command 4 calls UIUpperHudDialog::SetVersionText(GetServerTime(), time) (networkservice.cpp:783-787).
            var r = p.Reader();
            byte cmd = r.ReadByte();
            if (dtAttendPopup != null) dtAttendPopup.OnTimeSync(cmd);
            else if (cmd == Ms2.Ui.DtAttendPopupState.TimeSyncCommand) pendingDtTimeSync = true;
            if (cmd == 4 && r.Available >= 8)
                VersionTimeReceived?.Invoke(ServerTime, r.ReadLong());
            return true;
        }
        // CNetworkService::OnPacket case RecvOp::Ah (networkservice.cpp:689) -> IClientPlatform::vfunc_32
        // (ms2clientplatformbase.cpp:301; antihackmanager.cpp:79): leaves the body unread and sends no reply.
        if (game.Is(p, Inbound.Ah)) { AhMessage.Read(p.Reader()); return true; }
        // CNetworkService::OnNpsInfo (networkservice.cpp:1075) feeds CNPSMan, the publisher's analytics; CSceneStateMulti::OnServerTimePacket
        // (scenestatemulti.cpp:766) only stores the time for the character select scene. Neither shows anything.
        if (game.Is(p, Inbound.NpsInfo)) { NpsInfo.Read(p.Reader()); return true; }
        if (game.Is(p, Inbound.SyncWorld)) { SyncWorldMessage.Read(p.Reader()); return true; }
        if (game.Is(p, Inbound.CharacterList)) { OnFieldCharacterList(FieldCharacterList.Read(p.Reader())); return true; }
        return false;
    }

    /// <summary>CNetworkService::OnVersionResult (networkservice.cpp:854-857): hides loading (0x3ed) when set.</summary>
    public System.Action HideLoadingForVersionResult;

    /// <summary>UIServerListDialog::FUN_141ad3260 (uiserverlistdialog.cpp:720-734): waiting ticket box cancelled.</summary>
    public System.Action WaitingTicketCancelled;

    /// <summary>CNetworkService::OnVersionResult @0x14153af70 (networkservice.cpp:854-857): hide loading and open box 0x214 tagged "forcelogin".</summary>
    void ShowVersionResultBox()
    {
        if (LiveCheck) GD.Print("live: VersionResult -> box 0x214 forcelogin");
        Ui.MessageBoxLayer.Ensure(this);
        Ms2.Ui.SessionBoxes.ShowVersionResult(() => HideLoadingForVersionResult?.Invoke());
    }

    /// <summary>CSceneStateMulti::OnWaitingTicketUpdate @0x14174f8d0 (scenestatemulti.cpp:733-763): show or update the login queue box.</summary>
    void ShowWaitingTicketBox(int waitingCount, TcpTransport transport)
    {
        if (LiveCheck) GD.Print($"live: WaitingTicketUpdate count {waitingCount}");
        Ui.MessageBoxLayer.Ensure(this);
        Ms2.Ui.SessionBoxes.ShowWaitingTicketUpdate(
            waitingCount,
            (button, box) =>
            {
                if (button == 0)
                {
                    LastWaitingTicketCancelled = true;
                    CancelWaitingTicketTransport(transport);
                    WaitingTicketCancelled?.Invoke();
                }
                return true;
            },
            text => Ui.MessageBoxLayer.Instance?.Controller?.UpdateMessage(text));
    }

    static async void CancelWaitingTicketTransport(TcpTransport transport)
    {
        if (transport == null || transport.IsClosed) return;
        try { await transport.SendAsync(new WaitingTicketCancelRequest()); }
        catch (System.Exception) { }
        try { transport.Dispose(); }
        catch (System.Exception) { }
    }

    /// <summary>CSceneStateGame::OnCharacterList @0x141731b20 (scenestategame.cpp:6509-6529), the name change item's answer in a
    /// field: mode 7 result 1 sends RequestQuitAndDisconnect, goes to the login scene (0x6200009) and shows common string 0x27
    /// tagged "startbypass" (<see cref="Ms2.Ui.FieldRenameQuit"/>); every other mode and result does nothing.</summary>
    void OnFieldCharacterList(FieldCharacterList m)
    {
        if (!Ms2.Ui.FieldRenameQuit.Quits(m.Mode, m.Result))
        {
            if (LiveCheck) GD.Print($"live: field CharacterList mode {m.Mode} result {m.Result}: nothing to do");
            return;
        }
        GD.Print("live: field CharacterList 7 result 1: the name changed, back to the login scene");
        _ = SendRequestQuitAndDisconnect();
        ReturnToLoginScene();
        Ms2.Ui.Hud.MessageBoxQueue.ShowCommon(Ms2.Ui.FieldRenameQuit.NoticeStringId, 0, null, Ms2.Ui.FieldRenameQuit.Tag);
    }
}
