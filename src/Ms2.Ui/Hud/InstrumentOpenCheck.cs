using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// The checks of the item function OpenInstrument (@0x140d23c50, unit_140d1ae30_itemfunctiondispatch.cpp:1872-1960) in the client's
/// order, before the play instrument state and the use request. Every refusal is ShowSystemNotice(text, 1, 1); the house check also
/// plays the not-this-place sound. The host fills <see cref="Facts"/>; <see cref="Decide"/> names the first refusal.
/// STILL-OPEN: the breakable object under the player
/// (s_play_instrument_invalid_position: the physics hit report is not ported).
/// </summary>
public static class InstrumentOpenCheck
{
    public const string InvalidState = "s_play_instrument_invalid_state";
    public const string InvalidMap = "s_play_instrument_invalid_map";
    public const string WhileWriteMusic = "s_play_instrument_cant_while_write_music";
    public const string WhilePreListening = "s_play_instrument_cant_while_pre_listening";
    public const string NotRegistered = "s_play_instrument_cant_doesnt_register";
    /// <summary>BlockFormat(0x62): the house permission 3 refusal.</summary>
    public const int HouseBlockId = 0x62;

    /// <summary>The state the checks read. <see cref="SubState"/> -1: the port does not know the state's sub (no refusal on it).</summary>
    public struct Facts
    {
        public bool FeatureOn;          // CFeatureManager::IsFeatureEnabled(10)
        public bool ShutDown;           // CContentShutdown::Get(5) (:1877)
        public bool HasPlayer;          // pPlayer
        public bool Dead;               // PCBase::IsDead
        public int StateId;             // PCBase::GetCurStateId, 1 the move state
        public int SubState;            // FUN_14166cc80, 1..5 the standing and moving subs
        public bool HoldsItem;          // PC::GetHeldItem
        public bool ActionBlocked;      // CBlockManager::FindBlockedAction(0xf) (:1918)
        public bool HasFieldData;       // WorldService::GetFieldData
        public bool LimitContent8;      // m_nLimitContent & 8
        public bool WriteMusicOpen;     // IsDialogOpen(0x4eed)
        public bool PreListening;       // CInstrumentManager::HasOtherFlags(0)
        public bool PlayDialogOpen;     // IsDialogOpen(0x4eec)
        public bool HouseForbids;       // WorldService::FUN_141bdb660(3)
        public bool ConcertAllows;      // WorldService::FUN_141bcada0(own character id): <see cref="ConcertRegistered"/>
    }

    /// <summary>The result: <see cref="Open"/> or the refusal's notice (none when the client refuses silently);
    /// <see cref="Blocked"/>: the block's box instead (FUN_140a30ad0(block, 0xf, 0)).</summary>
    public readonly record struct Result(bool Open, CastNotice.Notice Notice, bool Blocked = false);

    /// <summary>The blocked action of OpenInstrument (:1918).</summary>
    public const int BlockedAction = 0xf;

    static Result Refuse(string key) => new(false, new CastNotice.Notice(0, key, null));
    static readonly Result Silent = new(false, default);

    public static Result Decide(in Facts f)
    {
        if (!f.FeatureOn) return Silent;
        if (f.ShutDown) return new(false, new CastNotice.Notice(ContentShutdownState.ShutdownNotice, null, null));
        if (!f.HasPlayer) return Silent;
        if (f.Dead) return Refuse(InvalidState);
        if (f.StateId != 1) return Refuse(InvalidState);
        if (f.SubState >= 0 && (f.SubState < 1 || f.SubState > 5)) return Refuse(InvalidState);
        if (f.HoldsItem) return Refuse(InvalidState);
        if (f.ActionBlocked) return new(false, default, true);
        if (!f.HasFieldData) return Silent;
        if (f.LimitContent8) return Refuse(InvalidMap);
        if (f.WriteMusicOpen) return Refuse(WhileWriteMusic);
        if (f.PreListening) return Refuse(WhilePreListening);
        if (f.PlayDialogOpen) return Refuse(InvalidState);
        if (f.HouseForbids) return new(false, new CastNotice.Notice(HouseBlockId, null, CastNotice.NotThisPlaceSound));
        if (!f.ConcertAllows) return Refuse(NotRegistered);
        return new(true, default);
    }

    /// <summary>
    /// WorldService::FUN_141bcada0 (@0x141bcada0, worldservice_1.cpp:5406-5428) for the own pc: outside the concert field
    /// (FUN_141bcb150: map 0x1e84c0 with feature 0x60) always; else not past the concert start (unsigned server tick against m_2d0),
    /// the pc in the field and inside the field's concert trigger box (CFieldData::FUN_140375740, 0x65 on the concert map), and either
    /// the concert owner (m_2c8) or in the owner's party (PC::FUN_141661bc0 nonzero and the same; the owner in the field).
    /// </summary>
    public static bool ConcertRegistered(bool concertField, uint serverTick, int start, bool pcInField, bool inBox,
        bool isOwner, bool ownerInField, bool ownPartyId, bool ownerInOwnParty)
    {
        if (!concertField) return true;
        if (serverTick > (uint)start) return false;
        if (!pcInField || !inBox) return false;
        if (isOwner) return true;
        if (!ownerInField) return false;
        return ownPartyId && ownerInOwnParty;
    }
}
