namespace Ms2.Net.Replay;

/// <summary>
/// A pet's StateSummonExpire (state 0x31; registered by CPet's constructor, unit_140b0f4c0_petactor.cpp:226): the tired voice
/// every PetTiredTime. Entering the state sets its interval timer anew (vfunc_4 @0x1417f98c0, statesummon.cpp:854-858:
/// m_t40 = Unk_IntervalTimer(), whose constructor @0x140517b00 zeroes both fields). Each update (vfunc_3 @0x1417f9900, :862-875)
/// of a pet with its pet row calls CPet::FUN_140b114e0(0x5b) when Unk_IntervalTimer::Check(PetTiredTime) fires
/// (unit_140268010_sharedstatemap.cpp:180-190): at once on the first update, as m_nLast is 0, then each PetTiredTime ms. The
/// call is the pet's own voice line, not StateIdlePet::PlayPetVoice, so no m_nVoiced holds it. The state plays no sequence
/// (vfunc_4 calls only State::vfunc_4), and only a sync block enters it (<see cref="NpcStates.BlockEntersPet"/>).
/// </summary>
public sealed class PetExpireState
{
    /// <summary>The state's id.</summary>
    public const byte StateId = 0x31;
    /// <summary>The voice kind vfunc_3 gives (the popupState of the pet's monologue).</summary>
    public const int TiredVoice = 0x5b;
    /// <summary>PetTiredTime's default in ms (unit_1402ab440_constantsblocks.cpp:1092; clientconstants.h:498, +0x7e38).</summary>
    public const uint DefaultTiredTimeMs = 10000;

    long lastMs;
    bool fired;

    /// <summary>Whether the pet is in the state as the port last saw it (<see cref="Sync"/>).</summary>
    public bool Entered { get; private set; }

    /// <summary>The frame's check of the pet's current state id: an entry sets the timer anew. Returns whether the pet is in the state.</summary>
    public bool Sync(bool inState)
    {
        if (inState != Entered)
        {
            Entered = inState;
            if (inState) fired = false;
        }
        return inState;
    }

    /// <summary>
    /// The change to another state at once (CStateManager::ChangeState, statemanager.cpp:301): a 0x31 block that follows in the
    /// same frame enters the state anew, and its timer fires again at the next update.
    /// </summary>
    public void LeaveNow() => Entered = false;

    /// <summary>vfunc_3's Unk_IntervalTimer::Check(<paramref name="tiredTimeMs"/>): true when the tired voice is called now.
    /// Check takes the timer's own interval (0 here) for an interval of 0, so a PetTiredTime of 0 fires every update.</summary>
    public bool Update(long nowMs, uint tiredTimeMs)
    {
        if (!Entered) return false;
        if (fired && nowMs - lastMs < tiredTimeMs) return false;
        fired = true;
        lastMs = nowMs;
        return true;
    }
}
