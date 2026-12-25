using System;
using System.Collections.Generic;
using Godot;
using Ms2.Ui.Skills;
using Ms2Godot.Movement;
using Act = Ms2Godot.Movement.ActionAnims.Act;

namespace Ms2Godot;

// The own PC's hit reaction state (StateHit 0xd) and its push (PCBase::m_pushControl).
public partial class Player : IHitBody, IPushBody
{
    /// <summary>PCBase m_pushControl: the push a hit started (<see cref="PushControl.Start"/>), moved each frame by
    /// <see cref="PushControl.Tick"/> after the state's move (PCBase::vfunc_53, pcbase.cpp:3737). Entering StateIdle
    /// (StateIdle::vfunc_4, stateidle.cpp:187-189) or StateDead (statedead.cpp:150-153) resets it on the own PC.</summary>
    public PushControl Push { get; } = new();

    /// <summary>PCBase m_colorBoost: the flash a hit adds (<see cref="HitFlash"/>), run by <see cref="HitFlashTick"/>.</summary>
    readonly PcColorBoost flash = new();
    /// <summary>The draw of the hit action's name (PCActionList::RandomIndex's rand()).</summary>
    readonly Random hitRand = new();

    /// <summary>StateHit's fields (statehit.cpp:62-80), its end time and the sequence it picked.</summary>
    readonly StateHitTimeline hit = new();
    /// <summary>GameObjectController's lift, which StateHit starts on a lifting hit (statehit.cpp:88-92).</summary>
    readonly LiftArc lift = new();
    /// <summary>StateHit m_strAnim: the body's key of the sequence it plays; empty when the body has none.</summary>
    string hitAnim = "";
    /// <summary>The client's name of the sequence playing (EndOfSequence compares names); its end is the kf's "end" key,
    /// once per play of a clamped kf and once per pass of a looping one (<see cref="StateHitTimeline.Played"/>).</summary>
    string hitPlaying = "";
    /// <summary>The game time StateHit reads (CMainSystem::GetGameTime): the frames' scaled deltas, seconds.</summary>
    double gameTime;
    /// <summary>The previous move state, for GetPrevState (the push tick's StateHold test).</summary>
    MoveState prevState;
    Predicate<string> hasSequence;
    Func<int> hitDraw;
    /// <summary>The rand() the HIT action's name is drawn with (PCActionList::RandomIndex); the checks set it to walk each name.</summary>
    internal Func<int> HitDraw { set => hitDraw = value; }
    /// <summary>StateHit m_strAnim: the body's key of the sequence the hit plays; empty when the body has none.</summary>
    public string HitAnim => hitAnim;

    /// <summary>Client::Constants EscapeHitMethod* (constantsblocks.cpp:803-806), read once like StateHit::vfunc_8's
    /// statics (statehit.cpp:184-187); the field loads them from table/constants.xml.</summary>
    public static EscapeHitMethods EscapeHit = new();

    /// <summary>The id of the state the server put the own pc into while it runs here (Me.State under OwnStateExit.Runs),
    /// else 0; null off the live session.</summary>
    public Func<int> ServerState;

    /// <summary>The client state the own PC is in for a hit's tests: StateSkill (0x10) while the own cast's sequence holds the
    /// body, else the move state's id.</summary>
    public int ClientStateId => skillSequence != null ? HitReaction.StateSkill : StateId(State);

    /// <summary>
    /// OnSkillUseFailed mode 6 (scenestategame.cpp:3440-3447) for the own pc: a refused state that is the current one
    /// (<see cref="ClientStateId"/>) gets State::vfunc_7(1). For the swim dash, climb and hold that is StateMoveSkill::vfunc_7
    /// (statemanager.cpp:690), for the glide StateGlide::vfunc_7 (stateglide.cpp:210-213), both vfunc_59(1): StateIdle
    /// (<see cref="SkillCast.RefusalEndsState"/>; Enter runs the glide's exit). Another state id, or the
    /// state already left, changes nothing. True when the state was ended. The skill state (0x10) is the caller's.
    /// </summary>
    public bool CancelRefusedState(int state)
    {
        if (state != ClientStateId || !SkillCast.RefusalEndsState(state)) return false;
        Enter(MoveState.Idle);
        return true;
    }

    /// <summary>PCBase::IsRiding: the own PC rides a mount.</summary>
    public bool Riding => Mount != null;

    /// <summary>
    /// State::vfunc_14 (m_n14, 1 from State's ctor, state.cpp:569) of the current state: StateSkill's is whether the push
    /// runs with a speed above 0 (stateskill.cpp:1300); StateIdle's is 0 on water (m_n10 7, stateidle.cpp:493), but not under a call state (StateCashCall, StateTaxiCall keep 1); StateWalk
    /// and StateHit keep 1, StateHold sets 1 (stateholddata.cpp:148) and StateTriggerEmotion's, StateEmotion's and
    /// StateEmotionIdle's ctors leave it (stateemotionidle.cpp:369-375, :197-200, :647-649), as StateCoupleEmotion's does (statecoupleemotion.cpp:400-405) and StateMicroGameRps's (@0x140b866d0); jump, fall, land, swim, ladder, rope, climb, dash, dead and revival set 0 in their ctors.
    /// </summary>
    /// A state the server put the own pc into and that runs here (<see cref="ServerState"/>) answers with its own m_n14
    /// (<see cref="Ms2.Ui.OwnStateExit.TakesHits"/>): StateStun keeps the body's Idle but takes no hit but a push.
    public bool StateTakesHits => skillSequence != null ? Push.Speed > 0f
        : ServerState?.Invoke() is int server && server != 0 ? Ms2.Ui.OwnStateExit.TakesHits(server)
        : State switch
    {
        MoveState.Idle => Ms2.Ui.OwnCallHits.TakesHits(OnWater, CallRuns?.Invoke() == true),   // a call state keeps m_n14 = 1 on water
        MoveState.Walk or MoveState.Hit or MoveState.Hold or MoveState.TriggerEmotion or MoveState.Emotion or MoveState.EmotionIdle or MoveState.CoupleEmotion or MoveState.Banner or MoveState.MicroGameRps or MoveState.PlayInstrument or MoveState.Homemade or MoveState.Nurturing or MoveState.MicroGameCoupleDance => true,
        _ => false,
    };

    /// <summary>StateHit::HasHitDuration (statehit.cpp:239) of the current state; false outside StateHit.</summary>
    public bool HitHasDuration => State == MoveState.Hit && !HitReaction.NearlyZero(hit.Data.Duration);
    /// <summary>StateHit::GetPushPriority (statehit.cpp:245) of the current state; 0 outside StateHit.</summary>
    public int HitPushPriority => State == MoveState.Hit ? hit.Data.Priority : 0;

    /// <summary>The current StateHit's data (a copy of what entered it).</summary>
    public StateHitData HitState => hit.Data;

    /// <summary>PC::vfunc_33 / vfunc_35 (pc.cpp:953-954, :1074-1075): AddColorBoost on a hit of damage or push, on the body and the
    /// mount (<see cref="PcColorBoost"/>). <see cref="PcHitFeedback.Flashes"/> says when; <paramref name="strength"/> is 1 but
    /// for a dot (<see cref="PcHitFeedback.DotFlashStrength"/>), and nothing starts at 0.</summary>
    public void HitFlash(float strength = 1f)
    {
        if (strength > 0f) flash.Hit(gameTime, Visual, Mount?.Visual, strength);
    }

    /// <summary>PCBase::AddColorBoost (pcbase.cpp:2947-2955) for another source than a hit (the exp orb's arrival, getexp.cpp:377):
    /// the same m_colorBoost as the hit's flash, on the body and the mount.</summary>
    public void AddColorBoost(float scale, float duration, float accumRatio) =>
        flash.Add(gameTime, scale, duration, accumRatio, Visual, Mount?.Visual);

    /// <summary>The colour boost now written to the body, the hits' and the exp orbs' (1 with none).</summary>
    public float HitFlashScale => flash.Scale;

    /// <summary>The materials the flash writes to (empty with none running).</summary>
    public IReadOnlyList<ShaderMaterial> HitFlashMaterials => flash.Materials;

    void HitFlashTick() => flash.Tick(gameTime);

    /// <summary>
    /// PC::vfunc_59(0xd, data) from the hit reaction (pc.cpp:943; vfunc_34's dot passes no data, :978) -> StateHit::vfunc_4
    /// (@0x1417ca370, statehit.cpp:62-110): the fields are cleared, then copied from the data with the body's z; a lifting
    /// hit ends any lift and starts its own (EndLift, StartLift(duration, lift, owner z); a started lift ends the jump),
    /// then the sequence: Jump_FlyDamg_A with the lift, else the body's hit action, replaced by the data's animation when
    /// the body has it; it plays at the data's speed from its start. The vfunc_59 leaves StateSkill (State::vfunc_5), so
    /// the own cast's sequence ends.
    /// The body's hit action is vfunc_123(0x35), the action table's HIT (Damg_A or Damg_B, drawn at random), with the weapon prefix.
    /// The 70% timer (m_timer, statehit.cpp:108) is not run: only vfunc_36 (@0x1417cb120, :205-211) reads it, and nothing
    /// calls that slot on a StateHit (slot 36 of its vtable @0x142f6eb98 is past the 36 State slots; the one call of slot 36
    /// on a state the getters give is StateWalk's, CStateManager::Update, statemanager.cpp:223-262). What the hit lets the
    /// own PC do is vfunc_8's (<see cref="HitUpdate"/>, <see cref="PollsSkills"/>, <see cref="PollsSequenceSkills"/>), the
    /// same from its start to its end.
    /// </summary>
    /// <param name="force">vfunc_59's bForce: vfunc_33 passes the data's duration above 0.</param>
    public void EnterHit(StateHitData data, bool force)
    {
        if (DeadFlag) return;   // PC::vfunc_124 (pc.cpp:1199); its HP-0 refusal (pc.cpp:1201) is open, as the Player holds no HP
        if (RideeRefuses(0xd)) return;   // riding: the ridee does not register StateHit (pcbase.cpp:1107-1110, ridee.cpp:365-374)
        if (StateKept(MoveState.Hit, force)) return;
        CancelSkillSequence();
        StopInteractAnim();
        Enter(MoveState.Hit);
        hitOver = false;
        hit.Enter(data, gameTime, FieldPosition.Z);
        if (hit.Lifts)
        {
            EndLift();
            if (lift.Start(hit.Data.Duration, hit.Data.UpDistance, hit.OwnerZ)) jumping = false;
        }
        hasSequence ??= s => Anims?.Played(s, "") != null;
        // vfunc_123(0x35), HIT: the action's names are drawn at random (Damg_A or Damg_B)
        hitDraw ??= () => hitRand.Next(0x8000);
        string seq = hit.PickSequence(Anims?.RandomName(Act.Hit, WeaponPrefix, hitDraw), hasSequence);
        PlayHitSequence(seq, true, hit.Speed);
    }

    /// <summary>Three frames of the original's 60 a second: a hit's sequence starts in the frame after the one that asked for it, its end
    /// comes a frame later as every end does (<see cref="MoveConfig.LadderCycleGap"/>), and the state reads it in the one after that.</summary>
    const float HitGap = 3f / FrameRate.Reference - 1e-4f;
    // the end time is reached: StateHit::vfunc_3 (statehit.cpp:116-130) moves the body once more and then leaves
    bool hitOver;

    /// <summary>StateHit::vfunc_3 after the move.</summary>
    void HitAfterMove()
    {
        if (!hitOver) return;
        hitOver = false;
        Enter(MoveState.Idle);
    }

    /// <summary>
    /// m_pOwner->PlayAnimation(m_strAnim, ...) (statehit.cpp:106): CAnimationManager::PlayAnimation (animationmanager.cpp:248-265)
    /// puts the weapon prefix on every name it plays, the data's animation, the fly sequence and Damg_C as well as the HIT
    /// action's (<see cref="Ms2.Ui.SequenceResolve"/>). <see cref="hitPlaying"/> keeps the asked name: EndOfSequence and the
    /// down step compare the bare names.
    /// </summary>
    void PlayHitSequence(string seq, bool restart, float speed)
    {
        string key = Anims?.Played(seq, WeaponPrefix);
        hitAnim = key ?? "";
        hitPlaying = key != null ? seq : "";
        if (key == null) { hit.Played(gameTime, -1, 0, false, 0); return; }
        // the same sequence asked again without restart plays on (Damg_C over itself): its end key stays where it was
        bool playsOn = !restart && key == CurrentAnim && Anim.IsPlaying();
        PlaySequence(key, speed, restart, forced: restart);   // bForce (statehit.cpp:106, :171): no blend; Damg_C has none and blends
        if (playsOn) return;
        // the end key runs from the clip's start, after a blend's held start frame (PlaySequence's blendHold)
        var cycle = KeyCycle(key);
        // and the original starts it in the frame after the one that asked for it (NiActorManager::Update)
        hit.Played(gameTime + HitGap + Math.Max(blendHold, 0), cycle.EndKey, cycle.Length, cycle.Loops, speed);
    }

    /// <summary>PC::vfunc_59(1) from the hit reaction (pc.cpp:946-950): a push the PC does not react to, or a skill hit in
    /// state 0x2f, puts it in StateIdle; StateSkill's exit ends the own cast's sequence.</summary>
    public void ReactIdle()
    {
        if (DeadFlag) return;   // PC::vfunc_124 (pc.cpp:1199); its HP-0 refusal (pc.cpp:1201) is open, as the Player holds no HP
        if (StateKept(MoveState.Idle, false)) return;
        CancelSkillSequence();
        StopInteractAnim();
        Enter(MoveState.Idle);
    }

    /// <summary>CStateManager::ChangeState (statemanager.cpp:297): a change to the current state without bForce stays in it
    /// (State::vfunc_25 with no sub state returns true, state.cpp:751; StateIdle and StateHit keep it).</summary>
    bool StateKept(MoveState s, bool force) => !force && skillSequence == null && State == s;

    /// <summary>
    /// StateHit's frame. EndOfSequence (@0x1417caaf0, statehit.cpp:155-175) when its sequence ends: on to StateIdle, or the
    /// fly sequence again from its start; vfunc_3 (@0x1417ca8a0, :116-130) after the move: at the end time Damg_C plays
    /// when the data has down (no restart; a body without it stays in the state), else StateIdle; vfunc_8 (@0x1417cad10,
    /// :179-199) the escape by the client's constants; vfunc_9 (:148-152) StateIdle with no sequence.
    /// </summary>
    /// <param name="held">the held keys' move (Unk_PCMove::GetMoveDirection).</param>
    /// <param name="pressed">the keys pressed this frame (GetPressedMoveDirection).</param>
    void HitUpdate(Vector2 held, Vector2 pressed, bool jumpPressed)
    {
        kVel = Vector3.Zero;   // vfunc_3: vfunc_68(ZERO)
        // EndOfSequence comes from the kf's "end" key (NiActorManager, once per pass of a loop), not from the clip stopping:
        // the fly sequence's kf loops, so a lifting hit waited for an end that never came and the body flew on in the air
        if (hit.SequenceEnded(gameTime) && hitAnim.Length > 0 && CurrentAnim == hitAnim)
        {
            var end = hit.EndOfSequence(hitPlaying);
            if (end == HitStep.Idle) { Enter(MoveState.Idle); return; }
            if (end == HitStep.ReplayFly) PlayHitSequence(hitPlaying, true, 1f);   // PlayAnimation("Jump_FlyDamg_A", 1.0f, true): not the data's speed
        }
        var step = hit.Update(gameTime);
        if (step == HitStep.Idle) { hitOver = true; return; }
        if (step == HitStep.Down && hitPlaying != StateHitTimeline.DownSequence)
        {
            // PlayAnimation("Damg_C", 1, false): the speed is 1, not the data's; a body without it stays in the state
            if (Anims?.Played(StateHitTimeline.DownSequence, WeaponPrefix) != null) PlayHitSequence(StateHitTimeline.DownSequence, false, 1f);
        }
        // vfunc_8 (statehit.cpp:188): no escape while vfunc_63 is 0, the PC holding state flags (m_unk_158)
        if (CanAct)
        {
            var move = EscapeHit.MoveKeyIsDown != 0 ? held : pressed;
            var dir = WorldDir(move);
            hitMoving = dir != Vector3.Zero;
            hitJumpPressed = jumpPressed;
            switch (EscapeHit.Escape(lift.Active, lift.Falling, true, dir != Vector3.Zero, InAirFor(0f), jumpPressed))
            {
                case HitEscape.Walk: Enter(MoveState.Walk); return;
                case HitEscape.Jump: StartJump(dir, dir != Vector3.Zero, 0); return;   // vfunc_59(6) without data: StateJump sub 0x21
                // State::FUN_1417b9460: the cast keys' poll with m_b38 true (HitCastPoll), which the cast request reads
                case HitEscape.Skill: break;
            }
        }
        if (hitAnim.Length == 0) Enter(MoveState.Idle);
    }

    // the last frame's escape input (the move direction and the jump key), which the cast keys' poll reads
    bool hitMoving, hitJumpPressed;

    /// <summary>How the hit state polls the cast keys (<see cref="EscapeHitMethods.SkillPoll"/>, statehit.cpp:179-198): none
    /// while a lift rises, else the skills without a sequence, and the sequence skills too with the skill escape.</summary>
    public HitSkillPoll HitCastPoll =>
        EscapeHit.SkillPoll(lift.Active, lift.Falling, CanAct, hitMoving, InAirFor(0f), hitJumpPressed);

    /// <summary>StateHit::vfunc_5 (@0x1417caa10, statehit.cpp:135-145): leaving the state ends the lift.</summary>
    void LeaveHit() => EndLift();

    /// <summary>GameObjectController::EndLift (@0x141240d70): the lift ends and the fall timer is reset.</summary>
    void EndLift()
    {
        lift.End();
        airTime = 0;
        fallTimerRunning = false;
    }

    /// <summary>FUN_1412407f0's lift branch in the frame's move: the step up or down in field units (no horizontal part),
    /// 0 when it is not finite (Move's Unk_IsFinite). The first fall marks the fall start (MyPC::FUN_141676060).</summary>
    float LiftStep(float dt)
    {
        float step = lift.Step(dt, out bool startedFalling);
        if (startedFalling && float.IsNaN(fallStartY)) fallStartY = GlobalPosition.Y;
        return float.IsFinite(step) ? step : 0f;
    }

    /// <summary>StateHit's hold on the fall damage (PCBase::SendFallDamage, pcbase.cpp:4360, FUN_1417cb160).</summary>
    bool FallDamageHeld => State == MoveState.Hit && !hit.FallDamageAllowed(gameTime);

    /// <summary>The own PC's position in the client's z-up field coordinates (vfunc_18).</summary>
    public System.Numerics.Vector3 FieldPosition => new(GlobalPosition.X, -GlobalPosition.Z, GlobalPosition.Y);

    static Vector3 ToGodot(System.Numerics.Vector3 v) => new(v.X, v.Z, -v.Y);

    public int PrevStateId => StateId(prevState);

    public bool RayHits(System.Numerics.Vector3 from, System.Numerics.Vector3 dir, float len) =>
        Ray(ToGodot(from), ToGodot(dir), len, GroundGroups) != null;

    public bool GroundBelow(System.Numerics.Vector3 from, float len, out float hitZ)
    {
        hitZ = 0f;
        if (RayDown(ToGodot(from), len, GroundGroups) is not var (p, _)) return false;
        hitZ = p.Y;
        return true;
    }

    /// <summary>PCBase::vfunc_106 (@0x141674750, pcbase.cpp:4188-4209): the controller's move without the npc group (the
    /// push's flags 0x10, GameObjectController::Move's nExcludeGroups), then the body faces against the move
    /// (kRot.z = -heading).</summary>
    public void PushMove(System.Numerics.Vector3 move, double dt)
    {
        var m = ToGodot(move);
        ControllerMove(m, 0f, MoveConfig.ControllerHitIgnore);
        Face(new Vector3(-m.X, 0, -m.Z));
    }
}
