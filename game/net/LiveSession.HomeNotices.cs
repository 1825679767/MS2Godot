using System;
using Godot;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// HomeInvite (CSceneStateGame::OnHomeInvite @0x14173a990), PlayerHost (FUN_14173b5a0) and HomeAction
/// (OnHomeAction @0x141738b40): read here, applied by the HUD's <see cref="Ms2.Ui.Hud.HomeNotices"/>.
/// </summary>
public partial class LiveSession
{
    public event Action<HomeInvitePacket> HomeInviteReceived;
    public event Action<PlayerHostPacket> PlayerHostReceived;
    public event Action<HomeActionPacket> HomeActionReceived;
    /// <summary>HomeAction kind 7 (<see cref="UgcBallMessage"/>, ugcballobject.cpp:317): CUGCBallObject spawn/remove/sync/hit.</summary>
    public event Action<UgcBallMessage> UgcBallReceived;
    /// <summary>After <see cref="HomeBlocks"/> took a HomeBlock packet: the open dialogs' vfunc_79 (CNetworkService runs the
    /// scene's OnHomeBlock first).</summary>
    public event Action<HomeBlockPacket> HomeBlockPacketReceived;

    Ms2.Ui.HomeBlockBook homeBlocks;
    /// <summary>TSingleton&lt;HomeBlockManager&gt;: the home blocks from the HomeBlock packets; its sends (0xC1) go out while the
    /// game connection is up.</summary>
    public Ms2.Ui.HomeBlockBook HomeBlocks => homeBlocks ??= new Ms2.Ui.HomeBlockBook { Send = Send };

    /// <summary>CSceneStateGame::OnHomeBlock @0x14173fc00 (scenestategame.cpp:5437): HomeBlockManager::OnPacket.</summary>
    void OnHomeBlock(HomeBlockPacket packet)
    {
        GD.Print($"live: home block {packet} ({HomeBlocks.Count} entries before)");
        HomeBlocks.Apply(packet);
        HomeBlockPacketReceived?.Invoke(packet);
    }

    void OnHomeInvite(HomeInvitePacket packet)
    {
        GD.Print($"live: home invite {packet}");
        HomeInviteReceived?.Invoke(packet);
    }

    void OnPlayerHost(PlayerHostPacket packet)
    {
        GD.Print($"live: player host {packet}");
        PlayerHostReceived?.Invoke(packet);
    }

    void OnHomeAction(HomeActionPacket packet)
    {
        if (packet is HomeActionPacket.UgcOx ox) { OnHomeAction(ox.Event); return; }   // the OX quiz's own handler (LiveSession.Pvp.cs)
        if (packet is HomeActionPacket.UgcPvp pvp) { OnHomeAction(pvp.Control); return; }   // the UGC PvP control panel (LiveSession.Pvp.cs)
        if (packet is HomeActionPacket.Survey sv) { OnHomeAction(sv.Message); return; }   // the survey dialog (LiveSession.Pvp.cs)
        if (packet is HomeActionPacket.Ball ball) { UgcBallReceived?.Invoke(ball.Message); return; }   // CUGCBallObject (ugcballobject.cpp:317)
        // Kind 12 sub 0 (scenestategame.cpp:8360-8373): the notice cube's text on its placed cube, then RemoveFunctionCubeObject
        // so its shown popup is hidden and shows the new text at the next frame (CubeNotices). The home's texts come before the
        // own FieldAddUser, and the client asks only the cube service, so they go to the built field's cube map.
        if (packet is HomeActionPacket.CubeNotice n)
        {
            bool set = FieldCubeCells()?.SetNotice(n.CubeKey, n.Text, n.Type) ?? false;
            GD.Print($"live: home action {packet} -> {(set ? "set" : "no cube at the key")}");
        }
        // The notice and portal edit boxes (12/1, 6/0) open in the HUD; the other UGC map event kinds (PvP control's
        // other sub types) have no port and are logged only.
        if (packet is HomeActionPacket.Other) GD.Print($"live: home action not handled {packet}");
        HomeActionReceived?.Invoke(packet);
    }

    /// <summary>A HomeAction send from the UGC cube edit boxes (FUN_140710590). False offline.</summary>
    public bool SendHomeAction(Ms2.Net.Wire.IOutPacket p)
    {
        if (game == null) return false;
        Send(p);
        if (p is not HomeActionBallSyncRequest) GD.Print($"live: home action sent, {p}");   // the ball's sync goes every 100 ms
        return true;
    }
}
