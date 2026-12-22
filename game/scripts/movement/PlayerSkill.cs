using Godot;
using Ms2.Net.Replay;
using Ms2Godot.Movement;

namespace Ms2Godot;

// The own cast's motion on the body.
public partial class Player : ISkillMotionOwner
{
    string skillSequence;   // the own cast's sequence while it plays; null otherwise
    Ms2.Ui.Skills.SkillData castSkill;   // the skill row of the record that played it (m_spSkill), null for none
    // the record's motion data and move time, the move phases and the motion controller (the remote PCs' code), and the
    // sequence time its move keys were read up to
    readonly SkillMotion skillMotion = new();

    /// <summary>
    /// The cast's part of AdditionalCliList::GetSuperArmor (additionalcli_2.cpp:601-611): in StateSkill (the own cast's sequence
    /// holds the body, <see cref="ClientStateId"/> 0x10), the record's CSkillRecord::GetSuperArmor (skillrecord.cpp:410-415,
    /// <see cref="Ms2.Ui.Skills.SkillData.CastSuperArmor"/>); 0 in any other state, with no row, and while riding: the
    /// skill state is the mount's then (PCBase::vfunc_59, pcbase.cpp:1107-1110) and the PC's own state is not 0x10.
    /// A level with a sequence the body lacks would enter StateSkill in the client (mypc.cpp:1213-1216) and play nothing; no
    /// job skill level of either data set names one, nor any non-job super armor level with a sequence on a PC body
    /// (SkillSequenceSweepTests: both "missing" counts are 0), so every cast that enters StateSkill has its sequence here.
    /// </summary>
    public uint CastSuperArmor(bool mapType9) =>
        skillSequence != null && Mount == null && castSkill != null ? castSkill.CastSuperArmor(mapType9) : 0;

    /// <summary>
    /// Whether the move state polls the sequence skills of the cast keys. The ladder (StateLadder::vfunc_8, stateladder.cpp:246-248),
    /// the rope (statemanager.cpp:1342-1344) and the climb wall (state.cpp:1084-1086) call only State::vfunc_8, which asks
    /// MyPC::vfunc_104(false, ...): the request's m_b38 is false, and CSkillSystem::FUN_141769b70 (skillslot.cpp:3011-3012) refuses
    /// every skill whose level has a sequence name with reason 1, silently; the pc stays on the ladder, the rope or the wall.
    /// StateCrawl::vfunc_8 (@0x1417bf2a0, state.cpp:1678-1693) is the same: State::vfunc_8 only, so the crawl casts no
    /// sequence skill until the crawl key is let go. The walking,
    /// standing, jumping and swimming states also call State::FUN_1417b9460 (state.cpp:984-991), which asks with m_b38 true.
    /// StateHit::vfunc_8 (statehit.cpp:178-198) calls State::vfunc_8 (m_b38 false) each frame, and FUN_1417b9460 only when its
    /// escape order reaches the skill entry (EscapeHitMethodSkill set, vfunc_63 not 0, move and jump not taken first:
    /// <see cref="HitCastPoll"/>; the data sets all hold 0), so a hit refuses the sequence skills from its start to its end:
    /// its 70% timer (statehit.cpp:108) has no reader (<see cref="EnterHit"/>).
    /// </summary>
    /// <summary>StateBanner::vfunc_8 (@0x140b7f230), StateMicroGameRps::vfunc_8 (statemicrogame.cpp:279-292),
    /// StateMicroGameCoupleDance::vfunc_8 (:786-799) and StateGrabTarget::vfunc_8 (@0x141024940, statedatagrabtarget.cpp:147,
    /// empty) do not poll skills (State::vfunc_8 is skipped): no cast and no quick slot icon tween.</summary>
    bool InNoSkillPollState => State is MoveState.Banner or MoveState.MicroGameRps or MoveState.MicroGameCoupleDance or MoveState.Grab;

    public bool PollsSequenceSkills => !InClimbState && State != MoveState.Crawl && State != MoveState.Homemade && !InNoSkillPollState && (!InHitState || HitCastPoll == Ms2.Ui.Skills.HitSkillPoll.Sequence);

    /// <summary>Whether the move state asks for a cast at all (State::vfunc_8): StateHit::vfunc_8 returns before it while the
    /// hit's lift rises (statehit.cpp:180-181), and banner / microgame / grab target states have empty or idle-only vfunc_8.</summary>
    public bool PollsSkills => !InNoSkillPollState && (!InHitState || HitCastPoll != Ms2.Ui.Skills.HitSkillPoll.None);

    /// <summary>StateHit (0xd) is the client state: the hit move state with no own cast's sequence holding the body.</summary>
    bool InHitState => ClientStateId == Ms2.Ui.Skills.HitReaction.StateHit;

    /// <summary>The ladder, rope or climb wall state (ids 8, 9, 0x1d).</summary>
    public bool InClimbState => State is MoveState.Ladder or MoveState.Rope or MoveState.Climb;

    /// <summary>The skill state's sub id (its m_n10, PCBase::FUN_14166cc80): StateSkill::vfunc_4 (stateskill.cpp:491-497)
    /// sets 0x3b for a cast attached to an actor (the record's m_nB0), else 0x3c when the skill's magic control is enabled,
    /// else 0. The attach is the record's (<see cref="Ms2.Ui.Skills.CastRecord.AttachId"/>, a hold attack), passed to
    /// <see cref="PlaySkillSequence"/>.</summary>
    public int SkillSubState => !SkillSequencePlaying() ? 0 : skillAttachId != 0 ? 0x3b : skillMotion.NoMove ? 0x3c : 0;

    int skillAttachId;                     // the running record's m_nB0 / m_strB8: the actor and node the cast is attached to
    string skillAttachNode = "";

    /// <summary>The actor the running own cast is attached to (its record's m_nB0), 0 for none or with no sequence playing.</summary>
    public int SkillAttachId => SkillSequencePlaying() ? skillAttachId : 0;

    /// <summary>
    /// StateSkill::FUN_1417efbe0 (@0x1417efbe0, stateskill.cpp:3189-3215) from vfunc_3 for a cast attached to an actor: the
    /// body takes the node's world position and, when its Euler angles are unique, its Z rotation, in place of the cast's
    /// move (FUN_1417edc20 is skipped); a lost node, a gone, dead or non-npc actor leaves for StateJump sub 0x22
    /// (vfunc_59(6, 0, 0x22, 0)), the skill state's exit cancelling the sequence. False (the cast moves as usual) for a cast
    /// not attached. The feature 0xae test is the attach's own: no record is attached with it off.
    /// </summary>
    bool SkillAttachPlace()
    {
        if (skillAttachId == 0) return false;
        var t = HoldLookup?.Invoke(skillAttachId, skillAttachNode) ?? default;
        kVel = Vector3.Zero;
        if (Ms2.Ui.Skills.HoldAttack.Place(t.Kind == Ms2.Net.Replay.HoldKind.Npc, t.HasNode, t.Dead) == Ms2.Ui.Skills.HoldAttack.Placement.Fall)
        {
            CancelSkillSequence();
            StartJump(Vector3.Zero, false, 0x22);
            return true;
        }
        HoldPlaceOnNode(t);     // stateskill.cpp:3204-3209: the node's whole rotation when its angles are unique
        return true;
    }

    /// <summary>
    /// The own cast's motion (StateSkill plays the record's motion sequence at its sequenceSpeed): the body's &lt;name&gt;.kf, the
    /// same file the other players' casts play (ReplayField.SkillAnim). False when the body has no such sequence.
    /// <paramref name="move"/> is what the motion controller reads and <paramref name="rotZ"/> the record's rotation z
    /// (m_kRot.z): the state's entry (vfunc_4, stateskill.cpp:457-480) starts the controller of the motion's movetype on a
    /// new record (m_fDuration = m_fElapsed = 0), with no held actor.
    /// Riding, the skill state is the mount's (MyPC in StateRide passes vfunc_59(0x10) to its ridee, PCBase::vfunc_59,
    /// pcbase.cpp:1107-1110; the record stays the rider's, Ridee::vfunc_103, ridee.cpp:1000-1006): the sequence is the
    /// mount kfm's of that name, played on the mount (StateSkill::FUN_1417f0940, stateskill.cpp:2206-2251), and the rider
    /// keeps its seat sequence (StateRide::vfunc_9, <see cref="RideAnimation"/>). False when that body has no such sequence.
    /// </summary>
    /// <param name="skill">The record's skill row (CSkillRecord m_spSkill), whose stateAttr super armor the state holds
    /// (<see cref="CastSuperArmor"/>); null for none.</param>
    /// <param name="weaponSequence">The motion's weaponSequenceName (SkillMotion.WeaponSequenceName), the first name the worn kfm
    /// models try (<see cref="FollowEquipment"/>).</param>
    /// <param name="attachId">The record's attached actor (m_nB0, a hold attack: <see cref="Ms2.Ui.Skills.HoldAttack"/>), 0 for
    /// none; <paramref name="attachNode"/> its node (m_strB8).</param>
    /// <param name="motion">The record's motion row, whose bNoBlend inputs (<see cref="Ms2.Formats.World.SkillMotion.StartsForced"/>,
    /// with the skill's immediateActive) start the sequence with no blend from what the body played; null leaves only the
    /// same sequence again forced.</param>
    public bool PlaySkillSequence(string sequenceName, float speed, CastMove move, float rotZ, Ms2.Ui.Skills.SkillData skill = null,
        string weaponSequence = "", int attachId = 0, string attachNode = null, Ms2.Formats.World.SkillMotion motion = null)
    {
        var key = Mount != null ? Mount.SequenceKey(sequenceName) : Anims?.Sequence(sequenceName);
        if (key == null || CastAnim == null) return false;
        // vfunc_59(0x10) leaves StateEmotion / StateEmotionIdle with their vfunc_5 (the face and the name tag offsets); the
        // skill state's end then goes to StateIdle
        if (State is MoveState.Emotion or MoveState.EmotionIdle) Enter(MoveState.Idle);
        // a sequence that does start on a ladder, a rope or a climb wall leaves it: the cast keys there are refused before this
        // (PollsSequenceSkills), but a bag item's skill asks with m_b38 from its row (Unk_Inventory::FUN_140a635f0,
        // inventory.cpp:1393) and the own skill sync plays its motion; vfunc_59(0x10) (mypc.cpp:1213-1216) runs the old state's
        // vfunc_5 (stateladder.cpp:206-216, statemanager.cpp:1266-1275, state.cpp:1059-1064) and the body falls under the skill
        else if (InClimbState) Enter(MoveState.Idle);
        // in the glide the same vfunc_59(0x10) runs StateGlide::vfunc_5 (stateglide.cpp:188-207): the glide ends (its effect,
        // row and name tag offsets) and the body falls under the skill, as a sequence cast in its first 100 ms or low over
        // the ground passes FUN_141769b70
        else if (State == MoveState.Glide) Enter(MoveState.Idle);
        // a sequence started in StateHit (the server's own cast, a bag item's skill) leaves it: vfunc_59(0x10) runs
        // StateHit::vfunc_5 (statehit.cpp:135-145), which ends the lift, and the hit's frame no longer runs under the cast
        else if (State == MoveState.Hit) Enter(MoveState.Idle);
        // the hold attack's cast (StateHold::FUN_1417cce10 → vfunc_102 → vfunc_59(0x10)) leaves the hold with StateHold::vfunc_5
        // (stateholddata.cpp:188-201: the entry direction back, no mode 4 on an npc); its end goes back (FUN_1417f0070)
        else if (State == MoveState.Hold) Enter(MoveState.Idle);
        // a skill key in StateFishing (its vfunc_8's FUN_1417b9460, statefishingdata.cpp:381 → vfunc_102 → vfunc_59(0x10)) leaves
        // it with StateFishing::vfunc_5 (:225-246): the rod off, mode 1 sent while fishing, the cast bar and the float dialog closed
        else if (State == MoveState.Fishing) Enter(MoveState.Idle);
        // the seated cast (StateUseFurniture::vfunc_8 -> vfunc_102 -> vfunc_59(0x10), stateusefurnituredata.cpp:307-313) leaves
        // the furniture with StateUseFurniture::vfunc_5 (:318-358: the end effect, mode 5, the saved position)
        else if (State == MoveState.UseFurniture) Enter(MoveState.Idle);
        // a forced/item cast in StateBanner runs StateBanner::vfunc_5 (@0x140b7f150), taking the banner down
        else if (State == MoveState.Banner) Enter(MoveState.Idle);
        // a skill/item cast in StateHomemade runs StateHomemade::vfunc_5 (@0x140ca4930), cancelling the harvest bar and state
        else if (State == MoveState.Homemade) Enter(MoveState.Idle);
        // a bag item's or the server's cast while crawling runs StateCrawl::vfunc_5 (@0x1417bf020, state.cpp:1650-1656): the
        // crawl sub and the run speed back
        else if (State == MoveState.Crawl) Enter(MoveState.Idle);
        // FUN_1417f0940 (stateskill.cpp:2241-2250): bNoBlend from the state's last sequence (m_strSequence), then m_strSequence
        // takes this one; a forced play has no transition (SetTargetAnimation's Reset), so the motion's keys and its end come
        // from the start, not a blend's hold later (GitHub issue #143: an immediate dash's end 0.1 s late, so fewer dashes).
        // A cast while riding runs the ridee's StateSkill (ridee.cpp:370), whose m_strSequence is not the PC's (pc.cpp:682).
        bool forced = Ms2.Formats.World.CastSequenceMemory.Owner(lastCastSequence, Mount?.LastCastSequence)
            .Start(motion, sequenceName, skill is { ImmediateActive: not 0 });
        if (Mount != null) Mount.PlayCast(key, speed, forced);
        else
        {
            followWeaponSequence = weaponSequence ?? "";
            PlaySequence(key, speed, true, forced);
            followWeaponSequence = "";
        }
        skillSequence = key;
        skillPass.Start();
        skillAttachId = attachId;
        skillAttachNode = attachNode ?? "";
        castSkill = skill;
        skillSpeed = speed;
        skillHeld = false;
        skillMoveEnter = true;
        // the state's enter, vfunc_4 (stateskill.cpp:438-449): the move direction (m_pos98) is cleared (skillMoveEnter: the
        // next step zeroes it, so this frame's jump steer still reads the last one, unless a sync set it first), not the controller's
        // velocity, so a jump's drift goes on (Integrate keeps it while the body is jumping, PCBase::vfunc_68); the body
        // takes the record's rotation at once, its target yaw and its facing (SetTargetYaw, vfunc_21; camera mode 10's aim
        // is not ported), not at the turn rate
        FaceRotZ(rotZ);
        // and its effect objects take the rotation with no test (PC::FUN_141663d00, stateskill.cpp:449-450)
        Ms2.Formats.World.EffectObjectWorld.Shared.Turn(this, Ms2.Formats.World.EffectObjectWorld.Yaw(rotZ));
        skillMotion.Record(move, speed, rotZ);
        skillMotion.Enter(this, false);
        return true;
    }

    /// <summary>The groups the skill state's moves leave out: the record's motion m_nIgnoreCollisionGroups, which
    /// FUN_1417edc20 hands both of its vfunc_68 calls (stateskill.cpp:2862-2874); 20 (groups 2 and 4) lets a rush pass
    /// the PCs and the npcs. 0 with magicControl (m_n10 0x3c), where the state makes no move.</summary>
    uint SkillIgnoreGroups => SkillSequencePlaying() && !skillMotion.NoMove ? skillMotion.Move.IgnoreCollisionGroups : 0;

    /// <summary>
    /// The move input a cast aims by (PCBase::vfunc_100, pcbase.cpp:2569: Unk_PCMove::FUN_141683900, unit_141682f80.cpp:426-436)
    /// as a godot world direction (CalcMoveDirection, pcbase.cpp:2828-2839: camera relative, unit length), zero with none.
    /// It reads the keys at the moment it is asked, not the frame's stored move: MyPC::vfunc_53 (mypc.cpp:2942-2966) runs the
    /// state's update (vfunc_3) before its input step (vfunc_8), which casts, so a key pressed on the cast's frame aims the
    /// cast while the jump still moves by the last frame's input. Nothing while the keys are held back (FUN_141683ef0, here
    /// <see cref="MoveInput.Read"/> and the field move's cover); with no direction key down (FUN_1416839b0) while a
    /// diagonal is held (UpdateMoveDirection's 50 ms timer or m_moving), the held diagonal (m_dir); else GetMoveDirection: the
    /// keys, else the click move. Both are turned around while the own buffs confuse (m_dir at :486-488, GetMoveDirection at
    /// :380-381; <see cref="Ms2.Ui.ConfusionMove"/>).
    /// </summary>
    public Vector3 CastAimDirection() => CastAimDirection(Vector2.Zero);

    /// <summary><see cref="CastAimDirection()"/>, with <paramref name="drag"/> (x right, y forward; not in the client) in the place
    /// of the move keys when it is not zero: a skill button dragged on the touch screen aims its cast while the stick walks on.</summary>
    public Vector3 CastAimDirection(Vector2 drag)
    {
        if (Ms2.Ui.InputBlock.SceneHeld) return Vector3.Zero;
        bool dragged = drag != Vector2.Zero;
        var keys = dragged ? drag : ScriptDriven ? scriptKeys : MoveInput.Read().Move;
        // the client's UpdateMoveDirection runs first in the cast's frame (unit_141682f80.cpp:454-490): a diagonal let go
        // on this frame is held (m_moving) while its timer still runs at this frame's time, so the hold left after the
        // last step less the coming frame's delta (the last step's, as the frames are paced; the cast comes from an
        // input event, before the frame's step). A hold of last frame cleared by a released key reads 0 here.
        // the held diagonal is the one the step took from the turned input (Ms2.Ui.ConfusionMove.AimInput)
        var aim = Ms2.Ui.ConfusionMove.AimInput(new(keys.X, keys.Y), !dragged && diagHold - lastStepDt > 0, new(diagDir.X, diagDir.Y),
                                                new(MouseInput.X, MouseInput.Y), Ms2.Ui.ConfusionMove.Own());
        return WorldDir(new Vector2(aim.X, aim.Y));
    }

    /// <summary>The own cast's skill state holds the walk, jump and click-move input: the state moves by its motion and, for a
    /// moveType 2 / 3 skill, the input it reads itself (<see cref="SkillMotionMove"/>, stateskill.cpp:2855-2874). Asked
    /// each frame, so the sequence's end (<see cref="SkillSequenceEnding"/>) is seen in the frame it comes.</summary>
    bool SkillHoldsMove() => SkillSequencePlaying();

    /// <summary>The frame's motion controller vfunc_5 result (<see cref="SkillMotion.Step"/>), m_bMoved's first term
    /// (stateskill.cpp:2859); false on a frame that took no controller step.</summary>
    bool skillMotionMoved;
    /// <summary>The frame's second vfunc_68 of a moveType 2 / 3 skill (stateskill.cpp:2866-2874): it runs whenever the
    /// skill takes input, a zero step (no key held) included, as the client calls it with kDir * speed * dt either way.</summary>
    bool skillInputMoves;
    /// <summary>That second move's step: the held move input at the rated speed (vfunc_95, :2870).</summary>
    Vector3 skillInputStep;
    /// <summary>The first move of such a frame put the fall time back for the second (one timer read a frame); the second
    /// lets the frame's time run even when it does not move.</summary>
    bool skillFallHeld;

    /// <summary>No second move pending: the cast's end, a teleport and the ride off leave none for a later frame.</summary>
    void ClearSkillInputMove() { skillInputMoves = false; skillInputStep = Vector3.Zero; skillFallHeld = false; }

    /// <summary>Whether a moveType 2 / 3 second move or its fall-time hold is pending (the headless checks).</summary>
    public bool SkillInputMovePending => skillInputMoves || skillFallHeld || skillInputStep != Vector3.Zero;

    /// <summary>The own cast's motion for this frame (StateSkill::FUN_1417edc20, stateskill.cpp:2844-2878), in Godot units:
    /// the sequence's move keys passed since the last read (TextKeyEvent :958-977), then the controller's step and, for a
    /// moveType 2 / 3 skill with move time left, <paramref name="rawInput"/> (the held move or click input, as the walk
    /// state reads it) at the owner's speed. Zero without a playing cast or with magicControl (m_n10 0x3c).
    /// The client hands the two moves to vfunc_68 one after the other (:2862-2865, then :2866-2874), each with its own
    /// controller step and collision: the result here is the motion's move and the input's step is left in
    /// <see cref="skillInputStep"/> for the second <see cref="Integrate"/> (<see cref="skillInputMoves"/>). With feature 0xca
    /// the running hit pause holds the move (<see cref="SkillPauseHoldsMotion"/>, FUN_1417edc20 :2846-2853).</summary>
    Vector3 SkillMotionMove(Vector2 rawInput, float dt)
    {
        skillMotionMoved = false;
        skillInputMoves = false;
        if (!SkillSequencePlaying()) return Vector3.Zero;
        // the frame's text keys come before the state's move step (PCBase::vfunc_53, pcbase.cpp:3730-3732: the actor
        // update throws them, then m_spStateMgr->Update runs StateSkill::vfunc_3's FUN_1417edc20), so an attack point
        // at a move key fills where the body stood before the move (Knight_ShieldRush_A's p0 and move0 at 0.1)
        if (SkillKeysBeforeMove != null)
        {
            SkillKeysBeforeMove();
            if (!SkillSequencePlaying()) return Vector3.Zero;
        }
        SkillMotionKeys();
        // the hit pause comes before the magicControl test (stateskill.cpp:2849-2855): its air time grows either way
        if (SkillPauseHoldsMotion) { skillMotion.HitPauseStep(this, dt); return Vector3.Zero; }
        if (skillMotion.NoMove) return Vector3.Zero;
        bool input = skillMotion.TakesInput;
        var dir = WorldDir(rawInput);
        skillMotionMoved = skillMotion.Step(this, dt, Ms2N(dir));
        var d = FromMs2(skillMotion.Displacement);
        // vfunc_95 (stateskill.cpp:2870, RatedSpeed): the speed the last state set (m_unk_190.z; StateSkill sets none, so the
        // walk, run, ride or swim speed it came from) times vfunc_96 and m_f92c
        if (input)
        {
            skillInputMoves = true;
            skillInputStep = dir * (RatedSpeed(baseSpeed) * dt);
        }
        return d;
    }

    /// <summary>StateSkill::vfunc_3 @0x1417e6820 (stateskill.cpp:605-614), first in the skill state's update, before the attach
    /// step (FUN_1417efbe0) and the motion step (FUN_1417edc20): a body whose hit report is a water entity
    /// (PCBase::FUN_141675ed0, pcbase.cpp:4328-4346: kind 8, the ridee's own when riding) sends SendSkillMode4 and leaves the
    /// skill state for StateSwim (vfunc_7(0x1b)). The frame's text keys come first (pcbase.cpp:3730-3732). The HUD's
    /// <see cref="SkillLeavesForWater"/> sends the mode 4 and ends its state; then the sequence stops and the body swims. True
    /// when the state was left.</summary>
    bool SkillWaterExit()
    {
        if (!OnWater) return false;
        SkillKeysBeforeMove?.Invoke();
        if (!SkillSequencePlaying()) return false;
        SkillLeavesForWater?.Invoke();
        CancelSkillSequence();
        Enter(MoveState.Swim);
        return true;
    }

    /// <summary>The HUD's part of <see cref="SkillWaterExit"/>: SendSkillMode4 of the running own cast and the skill state's
    /// exit (vfunc_7(0x1b), stateskill.cpp:576-591, then vfunc_5).</summary>
    public System.Action SkillLeavesForWater;

    /// <summary>StateSkill::TextKeyEvent's other keys (the HUD's attack points, combo and tag keys) for the sequence time
    /// the move keys are about to be read up to, asked in each physics step before <see cref="SkillMotionKeys"/> and the
    /// motion's step (the client throws a frame's keys before the state's move, pcbase.cpp:3730-3732).</summary>
    public System.Action SkillKeysBeforeMove;

    /// <summary>StateSkill::TextKeyEvent's move keys for the keys the own sequence passed since the last read.</summary>
    void SkillMotionKeys()
    {
        double pos = SkillSequencePosition;
        if (pos < 0 || SkillSequenceKeys(skillSequence) is not { } keys) return;
        skillMotion.ReadKeys(this, keys, pos);
    }

    /// <summary>FUN_1417edc20 (stateskill.cpp:2846-2853): with feature 0xca and the skill state's hit pause running, the
    /// motion does not move (its air time still adds to the record's m_f80, SkillMotion.HitPauseStep) (set by the HUD where the pause starts or stops and each frame).</summary>
    public bool SkillPauseHoldsMotion;

    AnimationPlayer skillPausedAnim;   // the cast's AnimationPlayer held by the hit pause
    float skillPausedScale;            // its speed scale before

    /// <summary>The owner's "skill" pause key (GameObject::FUN_14123d7a0("skill", 1), gameobject.cpp:902-910) the hit pause
    /// (Unk_SkillPauseEvent) sets and clears: the cast's sequence holds its frame. Its speed scale goes to 0 rather than
    /// AnimationPlayer.Pause, so the sequence still counts as playing (<see cref="SkillSequenceRuns"/>).</summary>
    public void SetSkillPaused(bool paused)
    {
        if (paused == (skillPausedAnim != null)) return;
        if (paused)
        {
            if (skillSequence == null) return;   // no cast left to hold (the state's exit stopped the pause, stateskill.cpp:512)
            var a = CastAnim;
            if (a == null) return;
            skillPausedAnim = a;
            skillPausedScale = a.SpeedScale;
            a.SpeedScale = 0f;
            return;
        }
        if (IsInstanceValid(skillPausedAnim)) skillPausedAnim.SpeedScale = skillPausedScale;
        skillPausedAnim = null;
    }

    /// <summary>The AnimationPlayer the skill state's sequence runs on: the mount's while riding (the ridee's StateSkill),
    /// else the player's.</summary>
    AnimationPlayer CastAnim => Mount?.Anim ?? Anim;

    /// <summary>The key the skill state's body plays: the mount's current sequence while riding, else the player's.</summary>
    string CastCurrent => Mount != null ? Mount.Current : CurrentAnim;

    /// <summary>The node the skill state's owner is (the effects' actor, SetActor(m_pOwner)): the mount while riding, else the
    /// player's visual.</summary>
    public Node3D CasterVisual => Mount?.Visual ?? Visual;

    /// <summary>A cast sequence's text keys in time order on the body that plays it (the mount's kfm while riding, else the
    /// player's body), null for none.</summary>
    public System.Collections.Generic.List<(double time, string text)> SkillSequenceKeys(string key)
    {
        if (key == null) return null;
        if (Mount != null) return Mount.CastKeys(key);
        return Anims != null && Anims.Kf.TryGetValue(key, out var kf) ? kf.TextKeys : null;
    }

    /// <summary>The time of a cast sequence's key named <paramref name="text"/> on the body that plays it, -1 for none.</summary>
    public float SkillSequenceKeyTime(string key, string text) =>
        Mount != null ? Mount.TextKeyTime(key, text) : Anims?.TextKey(key, text) ?? -1f;

    /// <summary>A cast sequence's length in seconds on the body that plays it, 0 for none.</summary>
    public double SkillSequenceLength(string key) =>
        Mount != null ? Mount.Length(key) : Anims != null && key != null && Anims.Kf.TryGetValue(key, out var kf) ? kf.Duration : 0;

    // ---- ISkillMotionOwner (MS2 axes) --------------------------------------------------------------------------------

    static System.Numerics.Vector3 Ms2N(Vector3 g) => new(g.X, -g.Z, g.Y);
    static Vector3 FromMs2(System.Numerics.Vector3 p) => new(p.X, p.Z, -p.Y);

    System.Numerics.Vector3 ISkillMotionOwner.Position => Ms2N(GlobalPosition);
    bool ISkillMotionOwner.InAirFor(int ms) => fallTimerRunning && InAirFor(ms * 0.001f);
    bool ISkillMotionOwner.Jumping => jumping;
    float ISkillMotionOwner.CastKeyTime(string key) => skillSequence != null ? SkillSequenceKeyTime(skillSequence, key) : -1f;
    bool ISkillMotionOwner.LedgeAhead(System.Numerics.Vector3 dir, float dist, float height, float up) =>
        Net.RemotePc.LedgeAhead(GlobalPosition, dir, dist, height, up, skillBlocked ??= SkillBlocked);

    System.Func<Vector3, Vector3, float, bool> skillBlocked;
    bool SkillBlocked(Vector3 from, Vector3 dir, float len) => Ray(from, dir, len, MoveConfig.DownRayGroups) != null;

    /// <summary>The own cast's sequence while it plays, else null.</summary>
    public string SkillSequence => skillSequence;

    /// <summary>
    /// The body's move vector (GameObject m_pos98, FUN_14123c360, gameobject.cpp:467-469): the move input, x +1 left,
    /// y +1 forward, z 0. The skill state's sync sends it as its fourth vector (StateSkill::SendChargeState,
    /// stateskill.cpp:1275-1291).
    /// </summary>
    public Vector3 MoveVector => moveDir;

    /// <summary>
    /// MyPC::vfunc_22 @0x1415213b0 (mypc.cpp:987-994, GameObject::vfunc_22 gameobject.cpp:474-477): the move vector set, here
    /// from the server's sync of the own running cast (OnSkillSync, scenestategame.cpp:3397). The skill state keeps it until
    /// its update writes the move input again, which only a stateAttr moveType 2 / 3 skill does (vfunc_8,
    /// stateskill.cpp:642-647). The moving flag MyPC keeps beside it (m_n15d8) has no reader.
    /// </summary>
    public void SetMoveVector(Vector3 move) { moveDir = move; skillMoveEnter = false; }

    /// <summary>A skill state was entered (PlaySkillSequence) and its vfunc_4's zero move vector (stateskill.cpp:438) is not
    /// applied yet: the next step applies it, unless a move vector was set (<see cref="SetMoveVector"/>) after the enter.</summary>
    bool skillMoveEnter;

    /// <summary>The own cast's sequence time in seconds (the kf's time, the one its text keys use), or -1 when it does not play.</summary>
    public double SkillSequencePosition =>
        skillSequence != null && (object)CastCurrent == skillSequence && CastAnim != null ? CastAnim.CurrentAnimationPosition : -1;

    /// <summary>The own cast's sequence moved to <paramref name="time"/> seconds of the kf (a continue round's
    /// m_pSequence->SetOffset after the forced SetTargetAnimation, stateskill.cpp:932-937 and :710-714); nothing when it
    /// does not play. The next frame reads the move keys from 0 (<see cref="SkillMotion.Restarted"/>);
    /// <paramref name="loopRestart"/>: the loop's next round, which arms the loop's move phases again (FUN_1417f1a90).</summary>
    public void SeekSkillSequence(double time, bool loopRestart)
    {
        if (SkillSequencePosition < 0) return;
        if (skillHeld)
        {
            // the held end (EndOfSequence while charging or with a repeat left): the forced SetTargetAnimation plays it again
            skillHeld = false;
            CastAnim.Play(skillSequence, 0, skillSpeed);
        }
        CastAnim.Seek(time, true);
        skillPass.Start();
        skillMotion.Restarted(this, loopRestart);
    }

    /// <summary>
    /// The skill state's end step (StateSkill::FUN_1417ee120, stateskill.cpp:2885-2992), asked once when the own cast's
    /// sequence reaches its end, while the state still holds the body: true keeps the state (the HUD's next cast, or
    /// <see cref="HoldSkillSequence"/>); a new sequence it plays takes over at once, so no movement frame plays between.
    /// </summary>
    public System.Func<bool> SkillSequenceEnding;
    bool skillHeld;         // the ended sequence's last frame held: the skill state lasts past its sequence (HoldSkillSequence)
    bool skillEnding;       // SkillSequenceEnding runs
    float skillSpeed;       // the own cast's sequenceSpeed (PlaySkillSequence), for the held end's restart
    // the PC's StateSkill m_strSequence (pc.cpp:682): the last cast's sequence name, kept past the state (PlaySkillSequence)
    readonly Ms2.Formats.World.CastSequenceMemory lastCastSequence = new();
    SequencePass skillPass; // the own cast's EndOfSequence: a clamped motion's end, a looping one's first pass

    /// <summary>The skill state stays after its sequence ended (a cooling next cast queued, FUN_1417ee120's per-frame poll):
    /// the body keeps the last frame and the movement input stays held until <see cref="CancelSkillSequence"/>.</summary>
    public void HoldSkillSequence() { if (skillSequence != null) skillHeld = true; }

    /// <summary>True while the own cast's sequence ended and the skill state holds on (<see cref="HoldSkillSequence"/>).</summary>
    public bool SkillSequenceHeld => skillHeld && skillSequence != null;

    bool SkillSequenceRuns() =>
        skillSequence != null && (object)CastCurrent == skillSequence && (skillHeld || Mount == null && blendHold >= 0 || !skillPass.Ended(CastAnim));

    /// <summary>True while the own cast's sequence plays (PlayAct leaves the body to it); at its end the HUD's end step
    /// (<see cref="SkillSequenceEnding"/>) runs first, then it clears itself unless that kept the state.</summary>
    bool SkillSequencePlaying()
    {
        if (skillSequence == null) return false;
        if (SkillSequenceRuns()) return true;
        if ((object)CastCurrent == skillSequence && !skillEnding && SkillSequenceEnding != null)
        {
            skillEnding = true;
            try { if (SkillSequenceEnding() && SkillSequenceRuns()) return true; }
            finally { skillEnding = false; }
            if (SkillSequenceRuns()) return true;   // the end step played the next cast's sequence
        }
        skillSequence = null;
        skillHeld = false;
        skillAttachId = 0;
        nodeTurn = false;
        SetSkillPaused(false);   // every exit of the skill state stops its pause (StateSkill::vfunc_5, stateskill.cpp:512)
        return false;
    }
    /// <summary>The own cast's sequence is cancelled (State::vfunc_7(1)): the movement animations take the body back. The
    /// skill state's vfunc_5 stops its pause there (StopPause, stateskill.cpp:512), so the speed scale comes back at once.</summary>
    public void CancelSkillSequence()
    {
        skillSequence = null; skillHeld = false; skillAttachId = 0; nodeTurn = false;
        ClearSkillInputMove();
        SetSkillPaused(false);
    }

    /// <summary>Client::Constants CancelSwing_KeyIsDown (constantsblocks.cpp:859, defined 0; 1 in the KMS and the GMS2
    /// table/constants.xml): the swing cancel keeps the held move direction, else only a pressed one.</summary>
    public static int CancelSwingKeyIsDown;

    // the swing cancel's input (StateSkill::FUN_1417ed7f0, stateskill.cpp:1519-1532), read while the skill holds the move
    Vector2 swingHeld, swingPressed, swingPrevMove;
    bool swingJumpPressed, swingPrevJump;
    bool swingJump;          // the HUD's swing cancel left the skill for the jump: it starts in the next movement frame
    Vector2 swingJumpPush;
    ulong swingJumpFrame;    // the movement frame count when it was asked: it is dropped after the next movement frame

    /// <summary>Unk_PCMove::GetMoveDirection while the skill state holds the move: the held move input (x left / right,
    /// y forward / back), zero outside the skill state.</summary>
    public Vector2 SwingHeld => swingHeld;

    /// <summary>Unk_PCMove::GetPressedMoveDirection since the last call (the axes whose key went down), then cleared.</summary>
    public Vector2 TakeSwingPressed() { var p = swingPressed; swingPressed = Vector2.Zero; return p; }

    /// <summary>IsActionKeyPressed(0x493e1) since the last call: the jump key went down in the skill state, then cleared.</summary>
    public bool TakeSwingJumpPressed() { bool j = swingJumpPressed; swingJumpPressed = false; return j; }

    /// <summary>vfunc_99(0) (pcbase.cpp:2544): the body falls, in the air for over 100 ms.</summary>
    public bool SwingFalling => fallTimerRunning && InAirFor(0.1f);

    void ReadSwingInput(bool skill, Vector2 move, bool jump)
    {
        if (!skill) { swingHeld = swingPressed = Vector2.Zero; swingJumpPressed = false; swingPrevMove = Vector2.Zero; swingPrevJump = jump; return; }
        swingHeld = move;
        var pressed = new Vector2(move.X != swingPrevMove.X ? move.X : 0, move.Y != swingPrevMove.Y ? move.Y : 0);
        if (pressed != Vector2.Zero) swingPressed = pressed;
        if (jump && !swingPrevJump) swingJumpPressed = true;
        swingPrevMove = move;
        swingPrevJump = jump;
    }

    /// <summary>The swing cancel leaves the skill state (StateSkill::FUN_1417ed7f0 :1550-1560, after SendSkillMode4) with the
    /// push <paramref name="push"/> (vfunc_22): for the walk (vfunc_7(2)) the held input then moves the body; for the jump
    /// (vfunc_7(6) without data: StateJump sub 0x21) the jump starts in the next movement frame the push's way.</summary>
    public void LeaveSkill(bool jump, Vector2 push)
    {
        CancelSkillSequence();
        swingJump = jump;
        swingJumpPush = push;
        swingJumpFrame = Engine.GetProcessFrames();
    }

    /// <summary>The kept swing jump, once, in the idle or walk state's frame after the skill let go.</summary>
    bool SwingJump(bool skill)
    {
        if (!swingJump) return false;
        swingJump = false;
        if (skill || Engine.GetProcessFrames() > swingJumpFrame + 1) return false;
        prevJump = JumpHeld;
        StartJump(WorldDir(swingJumpPush), swingJumpPush != Vector2.Zero, 0);
        return true;
    }
}
