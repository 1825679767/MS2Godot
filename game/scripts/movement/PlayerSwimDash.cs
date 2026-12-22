using System;
using Godot;
using Ms2.Ui.Skills;
using Ms2Godot.Movement;
using Act = Ms2Godot.Movement.ActionAnims.Act;

namespace Ms2Godot;

/// <summary>
/// StateSwimDash (state 0x1c, stateswimdash.cpp:242, a StateMoveSkill with fallback StateSwim 0x1b): the own pc's swim sprint,
/// which StateSkill::UseStateSkill (stateskill.cpp:2059) enters with the cast's StateSkillData when the attack key in
/// water gives the swim dash skill (CKeyTable::GetSkillIdByKey, keytable.cpp:1460). <see cref="StartSwimDash"/> is that entry.
/// The state's check each frame is <see cref="MoveSkillCheck"/>
/// (StateMoveSkill::FUN_1417df6a0, statemanager.cpp:782-803). Ladder and rope grabs (stateswimdash.cpp:143-150,
/// TryUseChairOrBed) are checked before jump and idle. The speed is vfunc_95's (<see cref="RatedSpeed"/>).
/// </summary>
public partial class Player
{
    int swimDashSkill;        // StateMoveSkill m_spData->m_nSkill
    short swimDashLevel = 1;  // m_spData->m_nLevel, the cast's skill level
    long swimDashEp;          // m_spRec->m_nEp, the level's EP (FUN_1417df430)
    MoveSkillCheck moveCheck; // m_tick and FUN_1417df6a0
    static readonly Func<long> hudEp = () => Ui.StubHudData.Instance.EpCurrent;
    Func<long> CurrentEpOrHud => CurrentEp ?? hudEp;
    Func<bool> ownSkillUsableFn;   // OwnSkillUsable once, so a frame allocates no delegate

    /// <summary>CKeyTable::IsSkillKeyDown of a skill id (StateSwimDash::vfunc_36, stateswimdash.cpp:199-208), the HUD's key
    /// table; null reads none.</summary>
    public Func<int, bool> SkillKeyHeld;
    /// <summary>CSkillSystem::FUN_141769440 with a reason (stateswimdash.cpp:116: 7, the EP notice 0x48 and its sound), the
    /// HUD's notice; null shows none.</summary>
    public Action<int> SkillRefused;
    /// <summary>CSkillSystem::FUN_141765b80 (<see cref="MoveSkillCheck.OwnUse"/>) of the dash skill, the HUD's; null for a body that
    /// is not the player's own (the client asks only MyPC).</summary>
    public Func<int, bool> OwnSkillUse;
    bool OwnSkillUsable() => OwnSkillUse(swimDashSkill);
    /// <summary>StateSwimDash::FUN_1417fbec0 (stateswimdash.cpp:221-233): the dash effect (PC::GetSwimEffectName(0x32)) started,
    /// the last one stopped first.</summary>
    public event Action SwimDashEffectStart;
    /// <summary>StateSwimDash::StopEffect (stateswimdash.cpp:211-218), from its vfunc_5.</summary>
    public event Action SwimDashEffectStop;

    /// <summary>
    /// CStateManager::ChangeState(0x1c, StateSkillData) from UseStateSkill: StateMoveSkill::vfunc_4 (statemanager.cpp:670-676:
    /// the data, m_tick.Init), the dash effect (FUN_1417fbec0) and SendRequestCube (stateswimdash.cpp:92-99). The caller has
    /// passed MyPC::FUN_141527650's 0x1c gate (in StateSwim, mypc.cpp:1946-1948).
    /// </summary>
    public void StartSwimDash(int skill, long ep, short level = 1)
    {
        Enter(MoveState.SwimDash);
        swimDashSkill = skill;
        swimDashLevel = level;
        swimDashEp = ep;
        moveCheck.Init();
        SwimDashEffectStart?.Invoke();
        HeldStateEntered?.Invoke(Ms2.Ui.HeldItemState.SwimDash);
    }

    /// <summary>
    /// One frame of StateSwimDash: vfunc_8's tests first (stateswimdash.cpp:130-163), as the other move states here, then
    /// vfunc_3's EP check and move (:111-127). True when the state was left.
    /// </summary>
    bool SwimDashUpdate(Vector3 dir, Vector2 input, bool upPressed, bool downPressed, bool ropeHeld, bool hasInput, bool grounded, float dt)
    {
        // StateMoveSkill::vfunc_8 (statemanager.cpp:696-713) in mode 0: the attack key (0x49401) or the skill's key held
        // (StateSwimDash::vfunc_36), else the fallback StateSwim; StateSwimDash::vfunc_8 goes on with its own tests after it
        if (!SwimDashHeld()) Enter(MoveState.Swim);
        if (OnWater)
        {
            if (input.Y > 0 && upPressed && (TryLadder(1) || TryRope(1))) return true;                    // :143-146
            if (input.Y < 0 && downPressed && TryLadder(2)) return true;                                  // :147-150
            if (grounded && JumpHeld) { StartJump(dir, hasInput, 0x25, dir * RatedSpeed(baseSpeed)); return true; }   // :151-153
            if (ropeHeld && TryRope(1)) return true;                                                      // the held-Up rope option
            if (!hasInput) { Enter(MoveState.Idle); return true; }                                        // :155-157
        }
        else { Enter(MoveState.Idle); return true; }                                                        // :160-162
        if (State != MoveState.SwimDash) return true;
        // StateMoveSkill::FUN_1417df6a0 (statemanager.cpp:782-803, MoveSkillCheck): each second the EP (stat 10) under the level's EP
        // goes to the fallback, and vfunc_3 shows reason 7 (stateswimdash.cpp:114-118); the own pc's skill use check does too
        var check = moveCheck.Update(dt, swimDashEp, CurrentEpOrHud, OwnSkillUse == null ? null : ownSkillUsableFn ??= OwnSkillUsable);
        if (check != MoveSkillCheck.Result.Continue)
        {
            Enter(MoveState.Swim);
            SkillRefused?.Invoke(7);
            return true;
        }
        // vfunc_3 (stateswimdash.cpp:111-127): kVel = dir * vfunc_95(), the speed the owner has now, then FUN_141671960 of
        // Client::Constants SwimDashSpeed; so the first frame moves at the owner's current speed and the later frames at
        // the swim dash speed set below (MoveConfig.SwimDashSpeed: the Define default 6.4 until table/constants.xml's 5.4
        // is loaded)
        kVel = dir * RatedSpeed(baseSpeed);     // stateswimdash.cpp:122
        baseSpeed = MoveConfig.SwimDashSpeed * 100f;
        return false;
    }

    /// <summary>StateSwimDash::vfunc_36 (stateswimdash.cpp:199-208): the attack key, else the skill's own key.</summary>
    bool SwimDashHeld() =>
        (AttackKeyDown?.Invoke() ?? (MoveInput.IsAppActive && Input.IsPhysicalKeyPressed(Key.X))) && !Ms2.Ui.InputBlock.OwnKeysBlocked
        || (SkillKeyHeld?.Invoke(swimDashSkill) ?? false);

    /// <summary>StateSwimDash::vfunc_9 (stateswimdash.cpp:167-189): action 0x32 (WATER_DASH) at the rate vfunc_10(vfunc_95, swim
    /// speed, walk speed) (:184) times the scale rate vfunc_97 (vfunc_115, nFlag 0), taken when the sequence starts; a start of it
    /// starts the dash effect again (FUN_1417fbec0).</summary>
    void SwimDashAnimation()
    {
        if (PlayAct(Act.WaterDash, speed: ActionAnims.GaitRate(RatedSpeed(baseSpeed), MoveConfig.SwimSpeed, MoveConfig.WalkSpeed,
            Ms2.Net.Replay.RemotePcStates.ScaleRate(BuffScaleA8, 1f), out _)))
            SwimDashEffectStart?.Invoke();
    }

    /// <summary>StateSwimDash::vfunc_5 (stateswimdash.cpp:102-108) after StateMoveSkill::vfunc_5: the run speed back and the
    /// effect stopped.</summary>
    void SwimDashExit()
    {
        baseSpeed = MoveConfig.SwimSpeed;
        swimDashSkill = 0;
        swimDashEp = 0;
        SwimDashEffectStop?.Invoke();
    }
}
