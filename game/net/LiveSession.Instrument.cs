using System;
using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2Godot.Net;

/// <summary>
/// PlayInstrument (in 0xC7; GMS2 0xC9; out 0x74 / 0x75): CInstrumentManager::OnPacket (@0x140d061b0, instrumentmanager.cpp) takes every mode.
/// </summary>
public partial class LiveSession
{
    /// <summary>A PlayInstrument packet of any mode, for the instrument manager (<see cref="Ms2.Ui.Hud.InstrumentManager.OnPacket"/>).</summary>
    public event Action<InstrumentMessage> InstrumentReceived;

    void OnPlayInstrument(RawPacket p)
    {
        var m = InstrumentMessage.Read(p.Reader());
        if (m is InstrumentMessage.Other o) { ReadNotApplied("PlayInstrument", o.Type); return; }
        if (m is InstrumentMessage.ScoreMade made)
        {
            // type 8 (instrumentmanager.cpp:446-455): the bag item reads the body, the item event redraws it, then the write dialog's OnScoreMade
            if (made.ReadItem(Items.Get, game.Profile) is not { } item) { if (LiveCheck) GD.Print($"live: score made uid {made.ItemUid} is not in the bag (the client skips it)"); return; }
            Items.Apply(new ItemMessage.Update(made.ItemUid, item));
        }
        if (InstrumentReceived == null) { ReadNotApplied("PlayInstrument", 0); return; }
        InstrumentReceived.Invoke(m);
    }

    /// <summary>The map id of the field the session is in (CFieldData::m_nFieldID), 0 before the first enter.</summary>
    public int CurrentMapId => fieldEntry.Current?.MapId ?? 0;

    /// <summary>The field data is loaded (WorldService::GetFieldData, OpenInstrument returns silently without it).</summary>
    public bool HasFieldData => CurrentFieldData() != null;

    /// <summary>WorldService::FUN_141bcada0 for the own pc (<see cref="Ms2.Ui.Hud.InstrumentOpenCheck.ConcertRegistered"/>): the concert
    /// field (map 0x1e84c0, feature 0x60 <paramref name="concertFeature"/>), the MusicConcert field property's owner and start
    /// (SetMusicConcert), the server tick, the own pc inside trigger box 0x65 (CFieldData::FUN_140375740), the owner in the field
    /// (FUN_141bd1530) and the party id of both (PC::FUN_141661bc0: the owner a member of the own party).</summary>
    public bool ConcertAllowsOwnPc(bool concertFeature)
    {
        bool concertField = Ms2.Formats.World.EffectPart.IsMusicConcert(CurrentMapId, concertFeature);
        if (!concertField) return true;
        var (owner, start) = FieldProperties.MusicConcert;
        bool pc = selfObject >= 0 && player != null && IsInstanceValid(player);
        bool inBox = false;
        if (pc && triggerField != null && IsInstanceValid(triggerField) && triggerField.Triggers is { } t)
        {
            var p = Ms2Godot.World.FieldPortals.ToMs2(player.GlobalPosition);
            inBox = t.Contains(0x65, new System.Numerics.Vector3((float)p.X, (float)p.Y, (float)p.Z));
        }
        long self = CharacterId;
        return Ms2.Ui.Hud.InstrumentOpenCheck.ConcertRegistered(true, unchecked((uint)ServerTick), start, pc, inBox,
            owner == self, owner == self || PcOfCharacter(owner) != null, Party.PartyId != 0, Party.Find(owner) != null);
    }

    /// <summary>GetTickCountMs2 of the client session: the clock the instrument manager's start ticks count against.</summary>
    public int ClientTick => game?.Session.ElapsedMs ?? 0;

    /// <summary>The own player's position in MS2 coordinates (pMe->vfunc_18(), instrumentmanager.cpp:624,1293).</summary>
    public System.Numerics.Vector3 OwnPositionMs2
    {
        get
        {
            if (player == null || !IsInstanceValid(player)) return default;
            var p = Ms2Godot.World.FieldPortals.ToMs2(player.GlobalPosition);
            return new System.Numerics.Vector3((float)p.X, (float)p.Y, (float)p.Z);
        }
    }

    /// <summary>True when a local player exists in the field (WorldService::GetLocalPlayer != null).</summary>
    public bool HasOwnPlayer => selfObject >= 0 && player != null && IsInstanceValid(player);

    /// <summary>CInstrumentManager::IsBlocked @0x140d09dd0 (instrumentmanager.cpp:1113): checks if actor <paramref name="objectId"/>
    /// is on the local player's buddy block list.</summary>
    public bool IsActorBlockedBuddy(int objectId)
    {
        if (objectId == 0 || objectId == selfObject || remote == null) return false;
        foreach (var pc in remote.Pcs)
            if (pc.ObjectId == objectId) return pc.CharacterId != 0 && Buddies.IsBlocked(pc.CharacterId);
        return false;
    }

    /// <summary>The buddy block list changed for this character (vfunc_buddy_4 / vfunc_buddy_7): the effects of a remote PC playing
    /// an instrument are chosen again.</summary>
    public void RefreshInstrumentEffectsByCharacter(long characterId) => remote?.RefreshInstrumentEffectsByCharacter(characterId);

    /// <summary>Enters StatePlayInstrument (0x2f) on the own PC (StatePlayInstrument::vfunc_4, stateplayinstrumentdata.cpp:227).</summary>
    public bool EnterOwnPlayInstrument(int itemId, int instrumentId, Ms2.Net.Replay.InstrumentAnimations anims, Action onExited, Ms2.Net.Replay.InstrumentEffectRow? effects = null)
    {
        if (!HasOwnPlayer) return false;
        player.InstrumentMasteryGrade = () => MasteryGradeOf(2);
        if (ownPlayInstrumentExitHook != null) player.PlayInstrumentLeft -= ownPlayInstrumentExitHook;
        ownPlayInstrumentExitHook = onExited;
        if (onExited != null) player.PlayInstrumentLeft += onExited;
        return player.EnterPlayInstrument(itemId, instrumentId, anims, effects);
    }

    Action ownPlayInstrumentExitHook;

    /// <summary>Updates sub-state (0x7d..0x81) on the own PC's StatePlayInstrument (stateplayinstrumentdata.cpp:436).</summary>
    public void SetOwnPlayInstrumentSub(int sub)
    {
        if (HasOwnPlayer) player.SetPlayInstrumentSub(sub);
    }

    /// <summary>Leaves StatePlayInstrument (0x2f) to StateIdle on the own PC (uiplayinstrumentdialog.cpp:489-490).</summary>
    public void LeaveOwnPlayInstrument()
    {
        if (HasOwnPlayer) player.LeavePlayInstrument();
    }

    /// <summary>The commonResource.xml key of CommonResource +0x598 (commonresource.cpp:250).</summary>
    public const string ConcertFireworkKey = "EFFECT_INSTRUMENT_CONCERT_FIREWORK";

    /// <summary>
    /// CInstrumentManager::OnPacket type 14 (instrumentmanager.cpp:481-495): the concert firework inserted with PC
    /// <paramref name="objectId"/> as its actor (FindPCById, not its ridee) and kind 1 for the own PC, 3 for another; nothing
    /// when that PC or the own PC is not here.
    /// </summary>
    public void PlayConcertFirework(int objectId)
    {
        if (!HasOwnPlayer) return;
        string path = CommonEffectPath(ConcertFireworkKey);
        if (objectId == selfObject)
        {
            if (LiveCheck) GD.Print($"live: concert firework on the own PC: {path}");
            PlayOwnEffect(path);
            return;
        }
        bool played = remote?.PlayActorEffect(objectId, path, onRidee: false) ?? false;
        if (LiveCheck) GD.Print($"live: concert firework on object {objectId}: {(played ? "played" : "no actor")}");
    }

    /// <summary>PlayEvents: returns true if actor <paramref name="objectId"/> exists in the field (WorldService::FindPCById).</summary>
    public bool InstrumentActorExists(int objectId) =>
        objectId == selfObject ? HasOwnPlayer : (remote?.HasUserOrHeld(objectId) ?? false);

    /// <summary>PlayEvents: returns true if actor <paramref name="objectId"/> is currently in state 0x2f (GetCurStateId() == 0x2f).</summary>
    public bool InstrumentActorInPlayState(int objectId) =>
        objectId == selfObject
            ? HasOwnPlayer && player.State == Player.MoveState.PlayInstrument
            : (remote?.IsUserPlayingInstrument(objectId) ?? false);

    /// <summary>PlayEvents tempo (instrumentmanager.cpp:1389) and OnPerformEnd reset to 1.0f (:1012): PC::FUN_14165ebb0(speed).</summary>
    public void SetInstrumentActorAnimSpeed(int objectId, float speed)
    {
        if (objectId == selfObject) { if (HasOwnPlayer) player.SetPlayInstrumentAnimSpeed(speed); return; }
        remote?.SetUserInstrumentAnimSpeed(objectId, speed);
    }

    /// <summary>PlayEvents motion level (instrumentmanager.cpp:1394): StatePlayInstrument::FUN_140de0410(level).</summary>
    public void SetInstrumentActorMotionLevel(int objectId, int level)
    {
        if (objectId == selfObject) { if (HasOwnPlayer) player.OnPlayInstrumentMotionLevel(level); return; }
        remote?.OnUserInstrumentMotionLevel(objectId, level);
    }

    /// <summary>SendOp::PlayInstrument (FUN_140710590).</summary>
    public void SendInstrument(IOutPacket packet) => Send(packet);
}
