using System;
using Ms2.Net.Replay;

namespace Ms2Godot;

// The own pc's kept swim effects: StateSwim's run effect and StateIdle's water idle effect (Ms2.Net.Replay.SwimEffects), on the
// same entries, exits and frames as the client's states.
public partial class Player
{
    /// <summary>StateSwim m_nEffect and StateIdle m_nSoundIdle of the own pc; the live session sets its Start, Stop and Scope.</summary>
    public readonly SwimEffects SwimTubes = new();
    /// <summary>A state the server put the own pc into runs (Ms2.Ui.OwnStateExit.State): it replaced the client's StateIdle or
    /// StateSwim, whose vfunc_5 stopped their effects.</summary>
    public Func<bool> ServerStateRuns;

    int swimFxState;        // the client state the effects last saw entered (0: none of the body's)
    bool swimActPlayed;     // this frame's UpdateAnimation started the water idle or swim sequence again

    /// <summary>
    /// The state changes and frames of StateIdle and StateSwim for the effects, after <see cref="UpdateAnimation"/>:
    /// CStateManager::ChangeState's vfunc_5 then vfunc_4 (statemanager.cpp:300-325) on a change, then the frame's tests
    /// (StateSwim::vfunc_9, stateswim.cpp:259-260; StateIdle::vfunc_9, stateidle.cpp:344-348 and PlayBoreWaitAnimation,
    /// stateidle.cpp:592-596).
    /// On a mount none of them runs: the rider is in StateRide (MyPC::vfunc_120's ride on leaves StateIdle or StateSwim, their
    /// vfunc_5 stopping the effects; PCBase::vfunc_59 hands the rider's moves to the ridee in state 0x21, pcbase.cpp:1098-1112),
    /// and the ridee's own StateSwim and StateIdle start no effect: StateSwim::FUN_1417fb440 (stateswim.cpp) and
    /// StateIdle::StartIdleSound (stateidle.cpp:684-695) take their pc from FUN_1417b8370, DynamicCast&lt;PC&gt;(m_pOwner)
    /// (state.cpp:789-792), which a Ridee (PCBase only) is not.
    /// </summary>
    void SwimEffectsFrame()
    {
        int st = Mount != null || ServerStateRuns?.Invoke() == true ? 0 : ClientStateId;
        if (st != swimFxState)
        {
            SwimEffectsLeave(swimFxState);
            swimFxState = st;
            if (st == SwimEffects.StateSwim) SwimTubes.SwimEntered();
            else if (st == SwimEffects.StateIdle) SwimTubes.IdleEntered(OnWater);
        }
        bool played = swimActPlayed;
        swimActPlayed = false;
        if (st == SwimEffects.StateSwim) SwimTubes.SwimPlayed(played);
        else if (st == SwimEffects.StateIdle)
        {
            // MyPC's branch (stateidle.cpp:300-318): sub 7 on water (its water-running ridee test is the mount's, left above)
            int sub = OnWater ? SwimEffects.WaterIdleSub : 1;
            if (!SwimTubes.IdleSubLeft(sub) && sub == SwimEffects.WaterIdleSub) SwimTubes.WaterIdlePlayed(played);
        }
    }

    void SwimEffectsLeave(int st)
    {
        if (st == SwimEffects.StateSwim) SwimTubes.SwimLeft();
        else if (st == SwimEffects.StateIdle) SwimTubes.IdleLeft();
    }

    /// <summary>The server put the own pc into state <paramref name="state"/> (CStateManager::ChangeState from the state packet):
    /// the body's state is left (its vfunc_5), even when the server's state leaves at once to a fallback, whose entry the
    /// next frame takes (StateSwimDash with no data enters StateSwim again, stateswimdash.cpp:92-108).</summary>
    public void SwimEffectsServerState(int state)
    {
        if (state == swimFxState) return;
        SwimEffectsLeave(swimFxState);
        swimFxState = -1;
    }

    /// <summary>A swim gem put on the own pc: the current state's vfunc_29 (scenestategame.cpp:11026-11027).</summary>
    public void SwimGemEquipped()
    {
        int sub = OnWater && !WaterRunner ? SwimEffects.WaterIdleSub : 1;
        if (swimFxState is SwimEffects.StateSwim or SwimEffects.StateIdle) SwimTubes.SwimGemEquipped(swimFxState, sub);
    }

    /// <summary>The own pc leaves (a field change frees MyPC): ~StateSwim and ~StateIdle stop the effects.</summary>
    public void SwimEffectsFree()
    {
        SwimTubes.Free();
        swimFxState = 0;
    }
}
