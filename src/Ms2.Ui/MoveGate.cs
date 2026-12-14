namespace Ms2.Ui;

/// <summary>
/// Unk_PCMove::FUN_141683ef0 (@0x141683ef0, unit_141682f80.cpp:495-518), the own pc's move gate: the move and action key
/// reads (IsKeyDown, IsActionKeyDown) and the action key's polls (TaxiStationAction, HoldAction, HoldPCAction,
/// ReleasePCAction and TreeWateringAction vfunc_1, actionkeyobject.cpp:776, 2211, 2257, 2315) go through it. For the own pc
/// it fails when:
/// <list type="bullet">
/// <item>the pc is dead (IsDead);</item>
/// <item>CInputKeyHandler::FUN_14116d7a0(0xf) holds (a focused text field, a field move's loading screen);</item>
/// <item>vfunc_63 (the slot at 0x1f8) is 0: the pc holds state flags (PCBase m_unk_158, AddStateFlags);</item>
/// <item>with m_ready 0, the additional list stuns (AdditionalCliList::FUN_1409709b0, m_motion.m_nStun);</item>
/// <item>the pc is in cube mode 1 (PC::FUN_1416596d0, m_nCubeModeFFC == 1);</item>
/// <item>the camera mode refuses (CameraMgr::FUN_140aed3e0, the mode's vfunc_34; only the local camera mode overrides it,
/// localtargetcameramode.h:54, with its setup's m_59: <see cref="LocalTargetCamera.AllowsMove"/>, <see cref="InputBlock.OwnCameraAllowsMove"/>).</item>
/// </list>
/// m_ready is Unk_PCMove +0x50 (PCBase m_unk_6d8 at +0x6d8, accessor PCBase::FUN_14166d240, pcbase.cpp:1304), read at
/// 0x141683ff6. The client writes it in two places only: the constructor stores 0 (0x141682ef8, unit_141682f80.cpp:141), and
/// the setter @0x1416840a0 (mov [rcx+0x50], edx) has no caller, no jump to it and no pointer to it anywhere in the exe. So
/// m_ready is always 0 in retail and a stun always closes the gate.
/// </summary>
public static class MoveGate
{
    /// <summary>
    /// PCBase::vfunc_63 (@0x14166ce00, pcbase.cpp:1248; MyPC::vfunc_63 @0x141521670, mypc.cpp:1043, is the same): the pc can
    /// act while it holds no state flag. Every own key read asks it (FUN_141683ef0 above), so a held flag refuses a skill
    /// press in every state. The states also ask it before their own step, the press poll (State::FUN_1417b9460, MyPC::
    /// vfunc_104 then vfunc_102) included: StateIdle::vfunc_8 (stateidle.cpp:231, poll :287), StateWalk::vfunc_8 (statewalk.cpp
    /// :218, back to idle; poll :291), StateHit::vfunc_8 (statehit.cpp:188, poll :200), StateFallDamage::vfunc_8
    /// (statefalldamage.cpp:93, poll :100), StateEmotionIdle::vfunc_8 (stateemotionidle.cpp:726, poll :773), StateSwim
    /// (stateswim.cpp:183, poll :187); the move steps of StateWalk / StateCrawl / StateFloat / StateSwim / StateSwimDash /
    /// StateRide / StateSkillMagicControl / StateFishingFloat (statewalk.cpp:169, state.cpp:1663, statefloat.cpp:77 and :92,
    /// stateswim.cpp:144, stateswimdash.cpp:119 and :136, statemanager.cpp:1113, stateskillmagiccontrol.cpp:88 and :108,
    /// statefishingdata.cpp:586 and :600), and the own skill state's swing cancel (StateSkill::FUN_1417ed7f0,
    /// stateskill.cpp:1515), which with a flag held keeps neither the move nor the jump and does not leave.
    /// </summary>
    public static bool CanAct(uint stateFlags) => stateFlags == 0;

    /// <summary>FUN_141683ef0 for the own pc, in the client's order.</summary>
    public static bool Passes(bool dead, bool inputBlocked, uint stateFlags, bool stunned, int cubeMode, bool cameraAllowsMove = true)
    {
        if (dead) return false;
        if (inputBlocked) return false;
        if (!CanAct(stateFlags)) return false;
        if (stunned) return false;                  // m_ready 0
        if (cubeMode == 1) return false;
        return cameraAllowsMove;
    }
}
