using System;
using Godot;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// The minigame windows' packets: PlayArcade (in 0xD8, out 0x84), Mapleopoly (in 0xE5, out 0x8D), CardReverseGame (in 0xDA, out 0x86),
/// SpectateMushtopia (in 0x11A, out 0xAB), BonusGame (out 0x43), Ugd (out 0xAE) and the UGC PvP control's HomeAction send.
/// </summary>
public partial class LiveSession
{
    /// <summary>CNetworkService::OnPlayArcade (@0x141734e00, scenestategame.cpp:8208): each read message.</summary>
    public event Action<PlayArcadeMessage> PlayArcadeReceived;
    /// <summary>UIBlueMarbleGameDialog::vfunc_79: each read Mapleopoly message.</summary>
    public event Action<MapleopolyMessage> MapleopolyReceived;
    /// <summary>UICardReverseGameDialog::vfunc_79: each read CardReverseGame message.</summary>
    public event Action<CardReverseMessage> CardReverseReceived;
    /// <summary>CNetworkService::OnSpectateMushtopia (@0x14173d180): each read message.</summary>
    public event Action<SpectateMushtopiaMessage> SpectateMushtopiaReceived;
    /// <summary>Our Design Lab project answer (Ugd 0x11D): each read reply, for the maker console.</summary>
    public event Action<UgdReply> UgdReceived;

    /// <summary>The last minigame packet received and sent (for the live checks): the packet is kept, its text built only when read.</summary>
    object lastMinigameIn, lastMinigameOut;
    public string LastMinigameIn => lastMinigameIn?.ToString() ?? "";
    public string LastMinigameOut => lastMinigameOut?.ToString() ?? "";
    public int MinigamePacketsSent { get; private set; }

    void NoteMinigameIn(object m)
    {
        lastMinigameIn = m;
        if (LogPackets || LiveCheck) GD.Print($"live: minigame received, {m}");
    }

    void OnPlayArcade(PlayArcadeMessage m) { NoteMinigameIn(m); PlayArcadeReceived?.Invoke(m); }
    void OnMapleopoly(MapleopolyMessage m) { NoteMinigameIn(m); MapleopolyReceived?.Invoke(m); }
    void OnCardReverseGame(CardReverseMessage m) { NoteMinigameIn(m); CardReverseReceived?.Invoke(m); }
    void OnSpectateMushtopia(SpectateMushtopiaMessage m) { NoteMinigameIn(m); SpectateMushtopiaReceived?.Invoke(m); }
    void OnUgd(UgdReply m) { NoteMinigameIn(m); UgdReceived?.Invoke(m); }

    /// <summary>An own minigame send (FUN_140710590). False offline.</summary>
    public bool SendMinigame(Ms2.Net.Wire.IOutPacket p)
    {
        if (game == null) return false;
        Send(p);
        lastMinigameOut = p;
        MinigamePacketsSent++;
        if (LogPackets || LiveCheck) GD.Print($"live: minigame sent, {p}");
        return true;
    }
}
