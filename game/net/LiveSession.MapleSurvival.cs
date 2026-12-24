using System;
using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Skills;

namespace Ms2Godot.Net;

/// <summary>
/// The Survival packet (Mushking Royale) taken by <see cref="MapleSurvivalManager"/> (the restored client's
/// CMapleSurvivalManager::OnPacket, maplesurvival.cpp:520-716); the lobby, result, kill log and observer windows follow its events
/// from the HUD.
/// </summary>
public partial class LiveSession
{
    MapleSurvivalManager mapleSurvival;
    /// <summary>CMapleSurvivalManager: the queue state, the season, the level and the game's events.</summary>
    public MapleSurvivalManager MapleSurvival => mapleSurvival ??= NewMapleSurvival();
    /// <summary>s_passBundle: the running GameEventMapleSurvivalPassBundle's prices and bonus item, kept across fields.</summary>
    public readonly Ms2.Ui.MapleSurvivalPassBundle MapleSurvivalPassBundle = new();

    /// <summary>Each Survival packet after the manager took it (live checks).</summary>
    public event Action<SurvivalPacket> SurvivalReceived;

    MapleSurvivalManager NewMapleSurvival() => new()
    {
        Send = Send,
        Gms2 = () => GameProfile?.IsGms2 == true,
        LocalCharacterId = () => Me.User?.CharacterId ?? 0,
        OwnStateId = () => Me.User != null && selfObject >= 0 && player != null ? OwnCurStateIdNow : null,
        SetSymbol = SetSurvivalSymbol,
    };

    /// <summary>Mode 0x24: FindPCById, then the symbol set with the PC's shown flag kept (the own PC through its info).</summary>
    void SetSurvivalSymbol(int objectId, ushort symbol)
    {
        bool own = Me.Apply(new Nametag(objectId, symbol, Me.InsigniaShown));
        bool tagged = !own && remote != null && remote.SetSymbolKeepShown(objectId, symbol);
        if (LiveCheck) GD.Print($"live: survival name symbol {symbol} on {objectId}{(own ? " (own)" : tagged ? "" : " (not here)")}");
    }

    void OnSurvival(RawPacket p)
    {
        var s = SurvivalPacket.Read(p.Reader());
        MapleSurvival.Apply(s);
        if (LiveCheck) GD.Print($"live: survival mode 0x{s.Mode:x2} state {MapleSurvival.State}");
        SurvivalReceived?.Invoke(s);
    }

    /// <summary>SurvivalEvent: the storm zones and lines (CSurvivalStormManager::OnPacket, maplesurvival.cpp:687-760).</summary>
    void OnSurvivalEvent(RawPacket p)
    {
        var s = SurvivalEventPacket.Read(p.Reader());
        MapleSurvival.Storm.Apply(s);
        if (LiveCheck) GD.Print($"live: survival storm mode {s.Mode} zones {MapleSurvival.Storm.Zones.Count}");
    }
}
