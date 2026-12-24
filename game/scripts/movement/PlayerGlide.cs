using System;
using Godot;
using Ms2.Ui.Skills;
using Ms2Godot.Movement;

namespace Ms2Godot;

/// <summary>
/// StateGlide (state 0x1e, stateglide.cpp, a StateMoveSkill in mode 1 with fallback StateFall 5): the own pc's glide, which
/// StateSkill::UseStateSkill (stateskill.cpp:2023-2052) enters with a StateGlideData {skill, level, the item's glide id} when
/// a glide item's skill is cast. <see cref="StartGlide"/> is that entry; the move is <see cref="GlideMotion"/>.
/// StateMoveSkill::vfunc_8's mode 1 exit on the skill key's press (vfunc_37) is the HUD's GlideKeyExit, ahead of the key
/// poll. The start height is the cell of the entity stood on last (<see cref="GlideStartZ"/>).
/// m_unk_af4's other writers: the field enter's int (scenestategame.cpp:11288, <see cref="SetStandCell"/>); a ride's end
/// copying the ridee's (pcbase.cpp:3361), which is the one body here: the stand report runs on it while riding; and a state
/// request's m_nA0 (statemanager.cpp:623), which reaches the own pc only through an own UserSync (scenestategame.cpp:2490-2502)
/// the server never sends (it relays a user's sync to the others only).
/// vfunc_47(false / true) (the owner's flag the enter clears and the exit sets) and the hit report's FUN_140cfaf30 are not
/// ported. The sequence rate FUN_1416713c0 (m_f938) is 1 here: the enter's State::vfunc_4 (through StateMoveSkill::vfunc_4)
/// calls vfunc_10(vfunc_95, ..., 1.0, 0) on an unmounted owner (state.cpp:600-608), and StateGlide keeps the base vfunc_10
/// that stores that 1.0 (:649-652); only StateWalk, StateSwim and StateSwimDash put the gait rate there.
/// </summary>
public partial class Player
{
    int glideSkill;          // StateMoveSkill m_spData->m_nSkill
    short glideLevel;        // m_spData->m_nLevel
    GlideData glideRow;      // StateGlide m_spRow
    long glideEp;            // the skill level's EP, for the GMS2 use check
    bool glideUseCheck;      // the GMS2 client's StateGlide runs FUN_1417df6a0, the KMS one does not
    Func<bool> ownGlideUsableFn;
    bool OwnGlideUsable() => OwnSkillUse(glideSkill);
    readonly GlideMotion glide = new();

    /// <summary>The special ability StateGlide::GetVerticalVelocity takes the pc's rate of (FUN_141662930(0x73),
    /// stateglide.cpp:331); another player's glide asks the same one.</summary>
    public const int GlideVerticalAbility = 0x73;
    int glideAnim = 99;      // m_nAnim: 99 idle, 100 run
    int glideWant = 99;      // m_n10
    int glideEffect;         // m_nEffect
    Vector3 glideMove;       // UpdateGlide's kMove of this frame (Godot axes, field units)
    /// <summary>UpdateGlide's vfunc_68 nFlags: collision group 0x10 left out (stateglide.cpp:311).</summary>
    const uint GlideIgnoreGroups = 0x10;

    /// <summary>CEffectService::FUN_1411a49c0 of the row's effect name on the own body (bFlag31, kept): the effect id, 0 for
    /// none (an empty name starts nothing). Null starts none.</summary>
    public Func<string, int> GlideEffectStart;
    /// <summary>CEffectService::FUN_1411a6060 of a kept effect id.</summary>
    public Action<int> GlideEffectStop;
    /// <summary>ShowSystemNotice(s_err_skill_maximum_Height, 1, 1) for the own pc (vfunc_108), stateglide.cpp:126-127, :362-363.</summary>
    public Action GlideHeightNotice;
    /// <summary>AdditionalCliList::FUN_140970a00 (the no-fly buff), which StateGlide::vfunc_3 leaves for StateIdle on.</summary>
    public Func<bool> GlideNoFly;

    /// <summary>The glide's skill, its row id (FUN_1417c9740) and whether it runs, for UseStateSkill's toggle.</summary>
    public bool IsGliding => State == MoveState.Glide && glideRow != null;
    public int GlideSkill => IsGliding ? glideSkill : 0;
    public int GlideRowId => glideRow?.Id ?? 0;
    public short GlideLevel => IsGliding ? glideLevel : (short)0;
    /// <summary>StateGlide::vfunc_4's m_fStartZ (stateglide.cpp:118-120): FUN_1408a15b0(FUN_1408a0400(PCBase::FUN_1416782e0())),
    /// the z of PCBase m_unk_af4's cell, each byte a signed cell times 150; -150 before any entity was stood on (0x7fffffff's
    /// z byte is -1).</summary>
    /// <summary>The own FieldAddUser's FUN_141678300(int) (scenestategame.cpp:11288): m_unk_af4 until the body stands on an
    /// entity.</summary>
    public void SetStandCell(int cell) => standCell = cell;

    public float GlideStartZ => Ms2.Ui.CubeCell.Unpack(standCell).Z * Ms2.Ui.CubeCell.Size;
    /// <summary>The glide's clock and flags, for the checks.</summary>
    public GlideMotion Glide => glide;

    /// <summary>
    /// UseStateSkill's 0x1e toggle (stateskill.cpp:2028-2037): in the glide (mode 1) of the same skill with the item's glide id,
    /// StateMoveSkill::FUN_1417df370 enters the fallback StateFall and nothing is sent. True when it did. GetMode() == 1 is
    /// <see cref="IsGliding"/>: StateGlide's constructor sets m_nMode 1 (stateglide.cpp:95) and nothing else writes it.
    /// </summary>
    public bool GlideToggles(int skill, int glideId)
    {
        if (!IsGliding || glideSkill != skill || glideRow.Id != glideId) return false;
        return GlideFallback();
    }

    /// <summary>StateMoveSkill::FUN_1417df370 (@0x1417df370) in the glide: vfunc_59(m_nFallbackState 5, 0, sub 0, 0), StateFall.
    /// True when the glide ran.</summary>
    public bool GlideFallback()
    {
        if (!IsGliding) return false;
        Enter(MoveState.Fall);
        return true;
    }

    /// <summary>
    /// vfunc_59(0x1e, StateGlideData, 0, 1) (bForce: a glide entered from a glide runs its exit, then the enter again), then
    /// StateGlide::vfunc_4 (stateglide.cpp:109-155). <paramref name="row"/> null is vfunc_38's failure (no row): StateIdle.
    /// The own body that overlaps where it stands goes to StateIdle before the held item goes. True when the glide runs.
    /// <paramref name="useCheck"/> is the GMS2 client's: its StateGlide::vfunc_3 asks StateMoveSkill's use check each frame
    /// (@gms 0x140c67490), with the skill level's EP <paramref name="ep"/>.
    /// </summary>
    public bool StartGlide(int skill, short level, GlideData row, long ep = 0, bool useCheck = false)
    {
        if (DeadFlag) return false;   // PC::vfunc_124 (pc.cpp:1199)
        bool fromGlide = State == MoveState.Glide;
        CancelSkillSequence();
        StopInteractAnim();
        if (fromGlide) GlideExit();
        if (row == null) { Enter(MoveState.Idle); return false; }
        Enter(MoveState.Glide);
        glideSkill = skill;
        glideLevel = level;
        glideRow = row;
        glideEp = ep;
        glideUseCheck = useCheck;
        // StateMoveSkill::vfunc_4's m_tick.Init (statemanager.cpp:670-676) and the glide's reset (:117-129)
        moveCheck.Init();
        var p = GlobalPosition;
        if (glide.Start(row, GlideStartZ, fromGlide, p.Y, BoundsMax.Z)) GlideHeightNotice?.Invoke();
        StopJump();
        // MyPC: CPhysXHelper::CheckCapsuleOverlap at the feet (stateglide.cpp:134-139, physxhelper.cpp:529-556: 0x289, no +2 offset), else SendRequestCube and CPushControl::Reset
        if (CheckCapsuleOverlap(p)) { Enter(MoveState.Idle); return false; }
        HeldStateEntered?.Invoke(Ms2.Ui.HeldItemState.Glide);
        Push.Reset();
        glideAnim = glideWant = 99;
        glideMove = Vector3.Zero;
        glideEffect = GlideEffectStart?.Invoke(row.EffectIdle) ?? 0;
        NameTagOffset = row.NameTagOffset; HpBarOffset = row.HpBarOffset;   // FUN_141670330 / FUN_141670360
        PlayGlideSequence(row.AniIdle);
        return true;
    }

    /// <summary>
    /// StateGlide::vfunc_3's UpdateGlide (stateglide.cpp:303-312): the speed set to the horizontal velocity
    /// (FUN_141671960), the controller velocity to the horizontal move (SetKVelocity), and the frame's move, which
    /// <see cref="Integrate"/> takes with bNoVelocity and group 0x10 left out. <paramref name="lastMoveDir"/> is m_pos98 as the
    /// last frame's vfunc_8 left it; then vfunc_8's m_n10 (stateglide.cpp:216-226): run while a move key is down.
    /// </summary>
    Vector3 GlideUpdate(Vector3 lastMoveDir, bool hasInput, float dt)
    {
        // the GMS2 client's use check (@gms 0x140c67490): too little EP on the second's tick or a skill that cannot be used
        // enters the fallback before the hit report is cleared, with no notice (only the swim dash shows one)
        if (glideUseCheck && glideRow != null
            && moveCheck.Update(dt, glideEp, CurrentEpOrHud, OwnSkillUse == null ? null : ownGlideUsableFn ??= OwnGlideUsable) != MoveSkillCheck.Result.Continue)
        {
            GlideFallback();
            return Vector3.Zero;
        }
        ClearHitReport();   // vfunc_3 clears the hit report before the row test and the move (stateglide.cpp:161-162)
        if (glideRow == null) return Vector3.Zero;
        // CalcMoveDirectionNoYaw(FUN_14123c360()) as the jump's steer (statejump.cpp:175-207)
        var d = WorldDir(new Vector2(-lastMoveDir.X, lastMoveDir.Y));
        var p = GlobalPosition;
        // field (x, y, z) is Godot (x, z, -y): the height tests read Godot y
        glide.VerticalBonus = RideAbilityRate?.Invoke(GlideVerticalAbility) ?? 0f;   // asked each frame: a buff or an item may change it
        var move = glide.Step(dt, new System.Numerics.Vector3(d.X, -d.Z, 0), p.Y, BoundsMax.Z, out var vel, out bool notice);
        if (notice) GlideHeightNotice?.Invoke();
        baseSpeed = glideRow.HorizontalVelocity * 100f;
        kVel = new Vector3(vel.X, vel.Z, -vel.Y) * 100f;
        glideWant = hasInput ? 100 : 99;
        return new Vector3(move.X, move.Z, -move.Y);
    }

    /// <summary>StateGlide::vfunc_3 after the move (stateglide.cpp:165-185): with onGroundDisable the ground under the feet
    /// (FUN_141671a30, or GetGroundDistance within 200 under 100) lands; the no-fly buff or a landing enters StateIdle. The
    /// class 0x6200044 test that never lands is not the pc's.</summary>
    void GlideAfterMove()
    {
        if (glideRow == null) return;
        bool land = false;
        if (glideRow.OnGroundDisable)
        {
            ProbeGround();
            land = Grounded || GroundDistance < 100f;
        }
        if ((GlideNoFly?.Invoke() ?? false) || land) Enter(MoveState.Idle);
    }

    /// <summary>StateGlide::vfunc_9 (stateglide.cpp:229-266): on a change of m_n10 the kept effect starts again as the run or idle
    /// one (only while one runs) and the run or idle sequence plays.</summary>
    void GlideAnimation()
    {
        if (glideRow == null || glideAnim == glideWant) return;
        bool run = glideAnim == 99;
        if (glideEffect != 0)
        {
            GlideEffectStop?.Invoke(glideEffect);
            glideEffect = GlideEffectStart?.Invoke(run ? glideRow.EffectRun : glideRow.EffectIdle) ?? 0;
        }
        PlayGlideSequence(run ? glideRow.AniRun : glideRow.AniIdle);
        glideAnim = glideWant;
    }

    /// <summary>PCBase::PlayAnimation(name, rate, false, false): the sequence with its kf's own cycle, not restarted while it
    /// plays; a name the body lacks plays nothing.</summary>
    void PlayGlideSequence(string name)
    {
        string key = Anims?.Sequence(name);
        if (key == null || Anim == null || !Anim.HasAnimation(key) || key == CurrentAnim) return;
        PlaySequence(key, 1f, restart: false);
    }

    /// <summary>StateGlide::vfunc_5 (stateglide.cpp:188-207): StateMoveSkill::vfunc_5's run speed (FUN_141671960(blk m_n8)) and
    /// tick, StopJump, the name tag offsets 0, the kept effect stopped, the row cleared, then MyPC's fall start cleared
    /// (FUN_141676060(ZERO)) and the rest face (FUN_14166f8f0(0, 1)).</summary>
    void GlideExit()
    {
        baseSpeed = MoveConfig.RunSpeed;
        moveCheck.Init();
        StopJump();
        NameTagOffset = HpBarOffset = 0;
        if (glideEffect != 0) { GlideEffectStop?.Invoke(glideEffect); glideEffect = 0; }
        glideAnim = 99;
        glideRow = null;
        glideSkill = 0;
        glideLevel = 0;
        fallStartY = float.NaN;
        RestFace();
    }
}
