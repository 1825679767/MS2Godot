namespace Ms2.Net.Replay;

/// <summary>
/// StateWalkNPC (statewalk.cpp:428-475), the walk state (2) of a CNpc and so of a CPet: its entry (vfunc_4 @0x141800c50) sets the
/// rate pair it keeps (+0x40, +0x44) to 1 and 1; each of its ticks (vfunc_9 @0x141800cb0) compares the npc's move-speed rate
/// (PCBase::vfunc_96, pcbase.cpp:2269-2275) and its scale rate (vfunc_97, <see cref="NpcScaleRate"/>) with the pair, and when
/// either differs it keeps them and plays the current sequence again from its start (bForce) at m_f938
/// (<see cref="ReplaySpeed"/>). CNpc overrides neither rate (its vftable 0x142ea8b58 holds PCBase's 0x141671680 and 0x141671720
/// at slots 96 and 97); a CPet overrides the scale rate (CPet::vfunc_97, <see cref="NpcScaleRate.Pet"/>). The state's own rate (State::vfunc_4, state.cpp:599-610) is not set for a CNpc: the DynamicCast to CNpc
/// there (FUN_1417b8480) takes the branch that only reads vfunc_95, so m_f938 stays 1 (the PCBase ctor, pcbase.cpp:787).
/// An npc's move-speed stat (0xe) is 0 until a Stat packet sets it (FieldAddNpc's rows set only 4 and 0xd, CNpc::vfunc_90
/// unit_14108e1e0_npcactorandvibrate.cpp:2253-2273), so its rate is calc_msiR(0) = 0.07 (<see cref="MoveSpeedRate"/>) and the
/// first tick after each entry plays the sequence again at 1: the block's Run_ speed (the row's anispeed times the scale
/// rate) holds only for a Run_ that starts while the npc already walks. A later change of the scale rate (a scale buff on or
/// off) plays it again at 1 as well. The same state again is no entry (State::vfunc_25 returns true, state.cpp:751-756,
/// so CStateManager::ChangeState keeps the state, statemanager.cpp:297).
/// </summary>
public struct NpcWalkRate
{
    /// <summary>The walk state's id.</summary>
    public const byte State = 2;
    /// <summary>m_f938 of a CNpc: the speed of the walk state's play.</summary>
    public const float ReplaySpeed = 1f;

    /// <summary>The kept move-speed rate (+0x40) and scale rate (+0x44).</summary>
    public float Move, Scale;

    /// <summary>vfunc_4: the pair the entry keeps.</summary>
    public static NpcWalkRate Enter() => new() { Move = 1f, Scale = 1f };

    /// <summary>The state change: the pair is set anew only when the npc enters the walk state from another state.</summary>
    public static bool Enters(byte from, byte to) => to == State && from != State;

    /// <summary>vfunc_9: true when the current sequence plays again (at <see cref="ReplaySpeed"/>, from its start); the
    /// rates are kept then.</summary>
    public bool Tick(float move, float scale)
    {
        if (move == Move && scale == Scale) return false;
        Move = move;
        Scale = scale;
        return true;
    }
}
