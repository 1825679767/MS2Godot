using Godot;
using Ms2Godot.Movement;
using Act = Ms2Godot.Movement.ActionAnims.Act;

namespace Ms2Godot;

/// <summary>
/// The local player (CharacterBody3D, Y-up, game units). Movement follows the client's actor states (StateIdle,
/// StateWalk, StateJump, StateFall, StateLand, StateSwim, StateLadder) on top of the PhysX capsule controller
/// (GameObjectController); the numbers are in <see cref="MoveConfig"/>.
/// The body is the client's capsule, moved by the client's own controller sweep (<see cref="NxController"/>), not by
/// MoveAndSlide.
/// </summary>
public partial class Player : CharacterBody3D
{
    /// <summary>The scene-tree group every player joins, so the HUD finds one without walking the tree.</summary>
    public static readonly StringName Group = "player";   // one interned name: a string here made a new tracked StringName at each lookup
    public Player() { AddToGroup(Group); }

    public enum MoveState { Idle, Walk, Jump, Fall, Land, Swim, Ladder, Rope, Climb, Dash, Dead, Revival, Hit, Hold, FallDamage, TriggerEmotion, Emotion, EmotionIdle, CoupleEmotion, TriggerFollowNpc, SwimDash, Grab, Glide, Banner, MicroGameRps, WeddingEmotion, Observer, PlayInstrument, Fishing, UseFurniture, Homemade, Nurturing, MicroGameCoupleDance, WaitingSelect, Crawl }

    public Node3D Visual;                 // the character root (faces +Z)
    /// <summary>The body's gender (0 male, 1 female) and its model root node name, for the player's effect dummies.</summary>
    public int Gender = 1;
    public string RootName;
    public AnimationPlayer Anim;
    public ActionAnims Anims;
    /// <summary>The equipped weapons' sheathed / hand rig (PC::FUN_141659000 / FUN_141657c80).</summary>
    public Net.EquipApplier.WeaponRig Weapons;
    /// <summary>Multi-slot dye colour cycles on worn equips (CEquipModel::FUN_1411ffee0 @0x1411ffee0, equipmodel.cpp:444-453).</summary>
    public Net.EquipApplier.DyeCycleRig DyeCycles;
    /// <summary>PCBase m_unk_160 (vfunc_65 @0x14166ced0, SetEmotion @0x14166cee0, pcbase.cpp:1264-1285): battle stance flag.</summary>
    public bool InBattle { get; private set; }
    /// <summary>PC m_nD80: whether weapons are currently attached to Weapon_Hand_R/L_Point.</summary>
    public bool WeaponsHeld => Weapons?.WeaponsHeld ?? false;
    /// <summary>The worn equipment's set name (CEquipment::GetSetName @0x1411eabd0, m_strSetName); the host sets it from
    /// EquipmentSetName for the own player.</summary>
    public string SetName = "";
    /// <summary>CEquipment::IsHasSetName (m_bHasSetName): the set name's showEffectIfItsSetItemMotion.</summary>
    public bool SetNameShowsEffect;
    /// <summary>The worn sets' ground attribute (PCBase m_str960, set by FUN_141670e50): "" none.</summary>
    public string SetGround = "";
    /// <summary>PC::vfunc_60 (@0x141658a30, pc.cpp:1737-1749): the weapon action's prefix while weapons are held and there is
    /// an action (m_nD80 and m_spWeaponActionD70), else the set name (empty when there is none).</summary>
    public string WeaponPrefix => Weapons?.PrefixOr(SetName) ?? SetName;

    /// <summary>The PC's cube state as the move states read it (the host sets it on every craft change).</summary>
    public struct CraftStance
    {
        /// <summary>IsInCubeMode (pc.cpp:1845).</summary>
        public bool InCubeMode;
        /// <summary>IsCubeMode1 (pc.cpp:1848): building.</summary>
        public bool CubeMode1;
        /// <summary>PC::FUN_141659690 (pc.cpp:1854-1859): the craft holds a lift (craft mode 2).</summary>
        public bool HoldsLift;
        /// <summary>Unk_PCCubeCraft::HasGuide2 (cubecraft_2.cpp:583-586): the carried model was built.</summary>
        public bool HasGuide2;
        /// <summary>The carry gait (StateWalk, StateJump, StateLand): in cube mode with the carried model.</summary>
        public readonly bool Carries => InCubeMode && HasGuide2;
    }
    public CraftStance Craft;
    /// <summary>The house's jump restriction on the jump key and its notice (the live session sets it).</summary>
    public readonly Ms2.Ui.JumpLimit JumpLimit = new();
    float battleTimer = -1f;              // offline battle stance timeout (UserBattleDurationTick = 5000 ms); < 0 = indefinite
    bool prevAttackKey;
    public const float DefaultBattleStanceSeconds = 5f;

    /// <summary>
    /// PCBase::SetEmotion (@0x14166cee0, pcbase.cpp:1264-1279) + PC::FUN_141659000 (@0x141659000, pc.cpp:2491-2511):
    /// sets the battle stance flag and updates weapon attachment between sheathed and hand points.
    /// </summary>
    public void SetBattleStance(bool inBattle, float durationSeconds = -1f)
    {
        InBattle = inBattle;
        battleTimer = inBattle ? durationSeconds : -1f;
        UpdateWeaponStance();
        Net.EquipApplier.SetBattleStance(Visual, inBattle);   // the equip models' stance effects (CEquipment::FUN_1411e89d0, pc.cpp:1251)
        FaceEmotion?.SetBattle(inBattle, FaceMs);      // PC::vfunc_66: the rest face
    }

    /// <summary>The client state id (gostate.h) of the current move state (<see cref="StateId(MoveState)"/>).</summary>
    public int MoveStateId => StateId(State);
    /// <summary>The move state's m_n10 as FUN_14166cc80 reads it (<see cref="SubOf"/>; StateIdle's by
    /// <see cref="Ms2.Ui.OwnPcState.IdleSub"/>, 7 on water), the same id the own sync record carries.</summary>
    public int MoveSubStateId => SubOf(State);

    /// <summary>
    /// State::vfunc_15 (@0x1417b8150, state.cpp:684): whether the current movement state allows weapons to remain in
    /// the hand nodes during battle stance (StateIdle::vfunc_15 @0x1417cd740, stateidle.cpp:210: not in water idle;
    /// StateWalk::vfunc_15 @0x141800a90, statewalk.cpp:376: running only, slow walk returns 0; StateJump @0x1417d6ac0,
    /// StateFall @0x1417c7aa0, StateLand @0x1417da780: 1; hit, spawn, revival, swim dash, climb, glide, pvp win/lose: 1; swim, ladder, rope, dash, ride: 0). The table is WeaponStance.StateHoldsWeapons, shared
    /// with the remote characters; its STILL-OPEN lists the client states that also answer 1 and are not modelled.
    /// </summary>
    public bool StateAllowsWeapons =>
        Mount == null && Ms2.Ui.Items.WeaponStance.StateHoldsWeapons(StateId(State), State == MoveState.Idle && OnWater ? 7 : SubOf(State), !WalkMode);

    /// <summary>
    /// PC::FUN_141659000 on the own rig; in cube mode the weapons go to the sheath (pc.cpp:2494), run again by the mode change
    /// itself (PC::vfunc_135, pc.cpp:3080), here by the frame's call after <see cref="Craft"/> is set.
    /// STILL-OPEN, PC::FUN_141659000 and PlayAnimation steps not ported: the per-PlayAnimation re-apply of the sequence-filtered
    /// dummies (FUN_141659790, pc.cpp:2520-2555); State::vfunc_16 forcing weapons on (state.cpp:690) for the other states that answer it (StateHold, StateIdle; StateTriggerEmotion's is <see cref="TriggerEmotionWeapons"/>); StateIdle sub state 0xa calling
    /// SetEmotion(0) (stateidle.cpp:387).
    /// </summary>
    void UpdateWeaponStance() => Weapons?.SetState(InBattle, StateAllowsWeapons, stateForces: TriggerEmotionWeapons, inCubeMode: Craft.InCubeMode);

    /// <summary>
    /// The weapon rig of a rebuilt look (after a put-on or put-off, FUN_141656710's UpdateWeaponAction, pc.cpp:1454-1456). The
    /// client's held flag (m_nD80) stays on the PC across the change; here the rig is a new object, so the stance is put on it
    /// again (forced: its parts start in the sheath).
    /// </summary>
    public void SetWeapons(Net.EquipApplier.WeaponRig rig)
    {
        Weapons = rig;
        rig?.SetState(InBattle, StateAllowsWeapons, force: true, stateForces: TriggerEmotionWeapons, inCubeMode: Craft.InCubeMode);
    }
    public Climbables Climbs = new();
    public CubeGrid Cubes = new();
    /// <summary>fielddata checkClimb: wall climbing (skill 20000011) is allowed in this field.</summary>
    public bool CheckClimb = true;
    /// <summary>The field's data is the global (GMS2) client's: that client's jump takes the up key and a wall from its first
    /// frame on (StateJump::vfunc_8 @gms 0x140c71760), and its hold does not copy the carrier's mount's place on a platform
    /// (StateHold::vfunc_3 @gms 0x140c697e0).</summary>
    public bool Gms2Data;
    public Vector3 SpawnPoint;
    /// <summary>
    /// WorldService m_boundsMin / m_boundsMax (+0x820 / +0x82c): the box spanned by the field's MS2Bounding entities' positions
    /// (worldservice_1.cpp:10394-10405), in field units and axes (Z up). Before any MS2Bounding it is inverted, min FLT_MAX
    /// and max -FLT_MAX (worldservice_1.cpp:320-321, reset at 10125-10126), so the box test masks every axis.
    /// </summary>
    public Vector3 BoundsMin = new(float.MaxValue, float.MaxValue, float.MaxValue);
    public Vector3 BoundsMax = new(-float.MaxValue, -float.MaxValue, -float.MaxValue);
    public float Gravity = MoveConfig.SceneGravity;

    // input: x = right, y = forward (camera relative); set from the keyboard, or by a script when ScriptDriven
    /// <remarks>The skill state's hold (Step) clears the frame's copy only: <see cref="CastAimDirection"/> reads a script's key
    /// as the script last set it, as the keyboard path reads the live keys (PCBase::vfunc_100, pcbase.cpp:2561-2604).</remarks>
    public Vector2 Input2 { get => input2; set => input2 = scriptKeys = value; }
    Vector2 input2, scriptKeys;
    public Vector2 MouseInput;            // click to move (MouseMove), used while there is no other direction
    public bool WalkMode, JumpHeld, ScriptDriven;
    /// <summary>StateWalk m_n28 (statewalk.cpp:425), set by the click walk's forward probe on a cube: the next tick jumps (statewalk.cpp:267-271).</summary>
    public bool MouseJumpRequest;
    public Vector3 CameraEuler;           // the active camera mode's Euler rotation in degrees (MyPC::m_posBF4), for the live sync record
    public float CameraYaw;               // radians about +Y; camera forward = (-sin, 0, -cos)
    public bool CameraYawValid = true;    // false when PCBase::vfunc_67 (@0x14166cf40, pcbase.cpp:1326-1334) yields zero flat dir (straight-down camera)
    public string CurrentAnim = "";

    /// <summary>GameObject m_unk_108 of this PC: the playing sequence's height off the ground (vfunc_43 from AnimationManager's
    /// play, animationmanager.cpp:267-269, <see cref="Ms2.Ui.Skills.SkillHit.HeightFromGround"/>), 0 with none. Read once per sequence.</summary>
    public float SequenceLift
    {
        get
        {
            if (!ReferenceEquals(CurrentAnim, liftName))
            {
                liftName = CurrentAnim;
                seqLift = Anims != null && !string.IsNullOrEmpty(CurrentAnim) && Anims.Kf.TryGetValue(CurrentAnim, out var kf)
                    ? Ms2.Ui.Skills.SkillHit.HeightFromGround(kf.TextKeys) : 0f;
            }
            return seqLift;
        }
    }
    string liftName;
    float seqLift;

    public MoveState State { get; private set; } = MoveState.Idle;
    /// <summary>PCBase::FUN_141675ed0: the entity in the controller's hit report is water (kind 8).</summary>
    public bool OnWater => hitGroup == MoveConfig.WaterGroup;
    public float GroundDistance { get; private set; }
    /// <summary>
    /// PCBase::FUN_141671480 (pcbase.cpp:2488), read by CGroundEffectDataManager::PlayEffects (groundeffectdata.cpp:275):
    /// the stored m_str958 (<see cref="GroundMaterialSnapshot"/>), refreshed every 200 ms, on landing and on a dash skid, not the live hit
    /// report. "" plays nothing.
    /// The equipment's ground override (the worn sets' ground attribute, m_str960 set by the set refresh through FUN_141670e50,
    /// equipment.cpp:2790) replaces it as PCBase::FUN_141671480 says (<see cref="Ms2.Ui.Items.EquipmentSetName.GroundFor"/>).
    /// Other players do the same on their own: each remote PC replays its UserSync records through its own states and controller
    /// (Net.RemotePc, Ms2.Net.Replay.RemotePcStates; scenestategame.cpp:2509-2517), with PlayEffects' tests in
    /// Ms2.Net.Replay.GroundEffectGate (groundeffectdata.cpp:278-291) and the step keys of PCBase::TextKeyEvent.
    /// </summary>
    public string GroundMaterial => Ms2.Ui.Items.EquipmentSetName.GroundFor(ground.Material, SetGround, ground.Kind, SetNameShowsEffect,
        Weapons is { WeaponsHeld: true, HasAction: true });
    /// <summary>The last controller move touched something below (NXCC_COLLISION_DOWN).</summary>
    public bool Grounded => (nxHit & NxController.Hit.Down) != 0;

    // ---- the "smooth stair steps" option (Settings.StairSmooth, ours): the drawn model and the camera target over a step
    Ms2.Formats.World.StairSmooth stairSmooth;
    Node3D stairNode;
    float stairLastY, stairShown;
    bool stairWasGrounded;

    /// <summary>Where the own pc is drawn: the body's position raised by the stair smoothing's offset (Settings.StairSmooth,
    /// 0 when off); the follow camera looks here. The body, its collision and the position sent to the server stay at
    /// GlobalPosition.</summary>
    public Vector3 ShownPosition => GlobalPosition + new Vector3(0, stairShown, 0);

    /// <summary>The stair smoothing's height offset now (0 when off or settled).</summary>
    public float StairOffset => stairShown;

    /// <summary>The stair smoothing's frame, after the step's move: the body's height change feeds the filter when it walked
    /// or stood on the ground before and after the frame (<see cref="StairWalkGround"/>); its offset moves the drawn root (the
    /// mount's while riding) and nothing else. The root's local position is set only when the offset changed. With the
    /// option off nothing here touches the scene; dead, reviving or watching, the model is drawn at the body.</summary>
    void StairSmoothFrame(float dt)
    {
        if (!Settings.StairSmooth || State is MoveState.Dead or MoveState.Revival or MoveState.Observer)
        {
            if (stairNode != null || stairShown != 0f) ClearStairSmooth();
            return;
        }
        var node = Mount?.Visual ?? Visual;
        float y = GlobalPosition.Y;
        bool g = StairWalkGround();
        if (!ReferenceEquals(node, stairNode)) { stairSmooth.Reset(); stairNode = node; stairShown = float.NaN; }
        else stairSmooth.Step(y - stairLastY, dt, stairWasGrounded && g);
        stairLastY = y;
        stairWasGrounded = g;
        // a settled offset snaps to 0 so a flat walk sets nothing
        float off = Math.Abs(stairSmooth.Offset) < 0.01f ? 0 : stairSmooth.Offset;
        if (node == null) { stairShown = 0; return; }
        if (off == stairShown) return;
        stairShown = off;
        node.Position = new Vector3(0, off, 0);
    }

    /// <summary>A walk or a stand on the ground by the body's own move: the states that skip the controller move (ladder,
    /// rope, climb, hold, emotions, ...) keep the last move's ground contact and are left out, as are a jump, a lift and a
    /// skill's sequence (its move is the skill's, not a step).</summary>
    bool StairWalkGround() =>
        Grounded && State is (MoveState.Walk or MoveState.Idle or MoveState.Land) && !jumping && !lift.Active && skillSequence == null;

    /// <summary>The stair smoothing's offset goes at once: the drawn root back at the body (unless it is the rider's own node
    /// on a mount's seat, which the seat places), the camera target at the body, the filter empty. On a reset of the motion,
    /// a warp, death and revival, the ride on and off, and the option turned off.</summary>
    void ClearStairSmooth()
    {
        stairSmooth.Reset();
        stairShown = 0f;
        stairWasGrounded = false;
        if (stairNode != null && GodotObject.IsInstanceValid(stairNode) && !(ReferenceEquals(stairNode, Visual) && Mount != null))
            stairNode.Position = Vector3.Zero;
        stairNode = null;
    }
    /// <summary>The last landing's drop (the height the client sends in StateFallDamage; the server applies damage).</summary>
    public float LastFallHeight { get; private set; }
    public event Action<float> FallDamageHeight;
    /// <summary>StateLand::vfunc_4 (stateland.cpp:94): the landing plays the ground's "land" effects (CGroundEffectDataManager::PlayEffects).</summary>
    public event Action Landed;

    float stateTime, airTime, baseSpeed = MoveConfig.RunSpeed, yawDeg, targetYawDeg;
    Vector3 kVel;                         // GameObjectController m_kVelocity (horizontal)
    int hitGroup = -1;                    // GameObjectControllerHitReport m_entity: its collision group, -1 = none
    readonly GroundMaterialSnapshot ground = new();   // m_str958 and the hit report entity's MapAttribute
    ulong hitOwner;                       // the last touched shape's owner (ColliderTags.Owner; its entity's tag is read once)
    int hitSub = -1;                      // with the shape index for a field body's shape
    string hitBreakable;                  // that owner's breakable marker (FindMarkerByEntity on the report's entity), null: none
    int hitCell = ShapeTag.NoCell;        // the cell key of the report's entity's Position, NoCell: no entity
    int standCell = ShapeTag.NoCell;      // PCBase m_unk_af4: the last entity's cell, kept while the report has none
    readonly Ms2.Ui.PlatformCarry carry = new();   // PCBase m_unk_ae0 / m_posAE8: the marker stood by last frame and its position then
    /// <summary>The field's breakable markers (the session's, or the offline dev ones), for the platform carry.</summary>
    public Ms2.Ui.BreakableObjects Platforms;
    /// <summary>The report entity's breakable marker is live (CBreakableObject::FUN_140ae0700, m_nSyncA != 0): ItemChangeBeauty refuses on it.</summary>
    public bool StandsOnLiveBreakable => hitBreakable != null && Platforms?.Find(hitBreakable) is { SyncA: not 0 };
    NxController nx;
    NxController.Hit nxHit;               // GameObjectController m_nCollisionFlags of the last move
    bool fallTimerRunning;                // GameObjectController m_kFallTimer is running (airTime is its elapsed time)
    bool snapDown;                        // ours: this frame's first move may stick to the ground below (Settings.GroundSnap)
    bool moveShapeHit;                    // GameObjectControllerHitReport m_bHit: ClearHit before the move, set by onShapeHit
    float fallStartY = float.NaN;         // PCBase m_posC10
    Vector2 prevInput, prevRawInput;      // the direction the last step moved by; the last keys DiagonalHold compared
    Vector2 prevKeys;                     // the keys of the last step, held or not: a key's press is its change from here
    bool wallHit;                         // PCBase m_unk_c68: a side hit in the air while descending
    bool prevJump;
    float diagHold;
    Vector2 diagDir;
    float lastStepDt;                     // the last step's delta: the cast's stand-in for the coming frame's (CastAimDirection)

    // jump (GameObjectController + StateJump)
    bool jumping;
    float jumpTime, jumpV0, jumpApex, jumpH;
    /// <summary>
    /// Ours, not the client's: the time the jump curve skipped at a ceiling bump (<see cref="Settings.CeilingBump"/>). The curve
    /// and the up/down animation read <see cref="JumpCurveTime"/>; jumpTime itself keeps the client's clock for the ladder grab,
    /// the landing check and the held-zone stop, so the option gives no timing slack.
    /// </summary>
    float jumpSkip;
    float JumpCurveTime => jumpTime + jumpSkip;
    Vector3 jumpDir;
    bool jumpHadInput, jumpFirstSteer;
    bool skillHeldLastFrame;   // the last step ran in the own cast's skill state (StateSkill, not the jump, was the current state)
    float jumpSavedSpeed = MoveConfig.RunSpeed;
    int jumpSub;                          // 0x21 Jump, 0x22 JumpSpecial, 0x23 Jump2, 0x24 JumpSpecial2
    static int jumpToggle;
    // not readonly: the headless movement checks seed it, so both passes of a jump pick the same variant
    static Random rng = new();

    // ladder (StateLadder)
    enum Ladder { Idle = 0x2a, Up = 0x2b, Down = 0x2c, UpLand = 0x2d, DownLand = 0x2e, TakeUp = 0x2f, TakeDown = 0x30, TakeAir = 0x31 }
    Ladder lsub;
    Climbables.Climb ladder;
    bool upFlip, downFlip, stepRunning, stepBegan;
    float cycleT, cycleLen;   // the climb cycle's time, and when the next may start
    float stepT, stepDur, stepPrevRatio;
    Vector3 la, lb, lc;
    float lt, ldur;
    bool lthree;                          // lerp through the middle point

    /// <param name="faces">the field's mesh face cache (Field.FaceGrids)</param>
    public static Player Create(Node3D visual, AnimationPlayer anim, Movement.NxController.FaceGrids faces)
    {
        // PC::vfunc_10 (pc.cpp:804-805): SetCollisionGroup(2), the controller's own group, and SetGroups(0x399), the
        // groups its moves collide with
        var p = new Player { Name = "Player", Visual = visual, Anim = anim, CollisionLayer = MoveConfig.PcLayer, CollisionMask = MoveConfig.PcGroups };
        // GameObjectController::CreateController: radius 25 and a capsule part of the height less two radii; the feet
        // (GetFeetPosition) are the capsule's bottom, and the sweep keeps them one skin above what they stand on
        var collision = new CollisionShape3D
        {
            Name = "Collision",
            Shape = new CapsuleShape3D { Radius = MoveConfig.Radius, Height = MoveConfig.Height },
            Position = new Vector3(0, MoveConfig.Height / 2, 0),
        };
        p.AddChild(collision);
        p.nx = new NxController(p, collision, faces) { ShapeHit = p.NoteHit };
        p.AddChild(visual);
        return p;
    }

    /// <summary>The longest frame the body steps at once: a hitch keeps its time (a 200 ms frame moves 200 ms), only a
    /// field load's frame is cut.</summary>
    const double MaxStepDt = 0.25;

    public override void _Ready()
    {
        // PCBase::vfunc_53 (pcbase.cpp:3733): the client steps the PC once per drawn frame with that frame's time, so the
        // body moves in _Process, before the camera (Field, priority 0) and the name tags / bars that read its position
        ProcessPriority = -1;
        SetMeta(Ms2Godot.Net.EffectAttach.PcMeta, true);    // a PC owner for the effects on it
        MoveProof.Attach(this);
        AttachKeyInput();
    }

    /// <summary>Back to StateIdle with no motion or ground contact (after a teleport or OnAddUser placement;
    /// GameObjectController ctor @0x14123f2d0, unit_14123f5b0_gameobjectcontrollerphysxhelpers.cpp:31-52).</summary>
    public void ResetMotion()
    {
        jumping = false;
        lift.End();
        kVel = Vector3.Zero;
        Velocity = Vector3.Zero;
        airTime = 0;
        fallTimerRunning = false;
        wallHit = false;
        fallMarked = false;
        footFallMarked = false;
        ClearSkillInputMove();
        fallStartY = float.NaN;
        rideOffClimbTriedAt = double.NegativeInfinity;
        ropeUpLatch = false;
        nxHit = 0;                        // GameObjectController::ClearCollisionFlags (@0x141241070): no stale ground contact from before the move
        ClearHitReport();                 // FUN_1416629d0 clears the hit report after placing the PC
        carry.Anchor(null, default);      // PCBase m_unk_ae0 / m_posAE8: no moving-platform carry from before the move
        Push.Reset();
        if (nx != null) nx.IgnoreGroups = 0;
        Enter(MoveState.Idle);
        ClearStairSmooth();
    }

    /// <summary>PCBase::vfunc_59 (pcbase.cpp:1098) with state 1 (StateIdle) or, with <paramref name="fall"/>, 5 (StateFall),
    /// from outside the move states: CStateManager::ChangeState runs the old state's exit and enters the new one; the motion
    /// is kept.</summary>
    public void EnterIdleOrFall(bool fall) => Enter(fall ? MoveState.Fall : MoveState.Idle);

    /// <summary>
    /// PCBase::SetTargetYaw (pcbase.cpp:1431): only the yaw to turn to (m_f934); <see cref="TurnTowardTargetYaw"/> turns the
    /// facing there over the next frames. <see cref="Face"/> snaps.
    /// </summary>
    public void TurnTo(Vector3 dir)
    {
        if (dir.LengthSquared() < 1e-6f) return;
        targetYawDeg = Mathf.RadToDeg(Mathf.Atan2(dir.X, dir.Z));
    }

    /// <summary>PCBase::SetTargetYaw (pcbase.cpp:1431) with the yaw itself (MS2 Z rotation, degrees), as the trigger's turn
    /// (CTriggerService FUN_1418642e0, triggerservice.cpp:1072-1083) passes it.</summary>
    public void TurnToRotZ(float rotZ) => targetYawDeg = rotZ;

    /// <summary>
    /// PCBase::LookAtPoint (@0x14166d2d0, pcbase.cpp:1352-1388; CTriggerService::FUN_1418643c0, triggerservice.cpp:1086-1097):
    /// faces the player (or active mount) toward <paramref name="targetMs2"/> (MS2 z-up), zeroes horizontal motion tilt
    /// (vfunc_22(ZERO)), and snaps rotation immediately when <paramref name="immediate"/> is true.
    /// </summary>
    public void LookAtPointMs2(System.Numerics.Vector3 targetMs2, bool immediate)
    {
        var gp = GlobalPosition;
        var posMs2 = new System.Numerics.Vector3(gp.X, -gp.Z, gp.Y);
        if (Ms2.Ui.Guide.TriggerGuide.LookAtYawDeg(posMs2, targetMs2) is not { } yaw) return;
        ZeroMotion();
        if (immediate) FaceRotZ(yaw);
        else TurnToRotZ(yaw);
    }

    /// <summary>
    /// MyPC::vfunc_22(ZERO) (@0x1415213b0, mypc.cpp:987; UISceneGameCinematicCutScene::vfunc_48, uiscenegame.cpp:778):
    /// zeroes horizontal velocity without clearing an active click-walk destination (so held click-walk resumes after the cutscene).
    /// </summary>
    public void ZeroMotion()
    {
        kVel = Vector3.Zero;
        Velocity = new Vector3(0, Velocity.Y, 0);
    }

    /// <summary>GameObject::vfunc_21 then PCBase::SetTargetYaw with the same z (MS2 Z rotation, degrees), as the local camera
    /// mode turns its player target (localtargetcameramode.cpp:267-269, 291-293): the facing and the yaw to turn to at once.</summary>
    public void SetRotZ(float rotZ)
    {
        yawDeg = FixRotZ(targetYawDeg = rotZ);
        (Mount?.Visual ?? Visual).Rotation = new Vector3(0, Mathf.DegToRad(yawDeg), 0);
    }

    /// <summary>PCBase::vfunc_68 (pcbase.cpp:1864-1868): in the local camera mode the PC turns toward its target yaw only
    /// while it is the camera's target and the mode lets it (CameraMgr::FUN_140aed3e0, the setup's CharacterMovable);
    /// null or true: it turns.</summary>
    public System.Func<bool> TurnsTowardTargetYaw;

    /// <summary>PCBase::GetTargetYaw (m_f934, pcbase.cpp:1469): the yaw <see cref="TurnTo"/> set, in the
    /// <see cref="FacingRotZ"/> convention (MS2 Z rotation, degrees).</summary>
    public float TargetRotZ => targetYawDeg;

    /// <summary>CFeatureManager::IsFeatureEnabled(0xca) (JobChange_01) on the data's feature list, read once; set to fix it.</summary>
    public static bool? SkillFeature0xca;
    static bool Feature0xca => SkillFeature0xca ??= GameOptions.FeatureEnabled(0xca);

    /// <summary><see cref="Face"/> by an MS2 Z rotation in degrees (the <see cref="FacingRotZ"/> convention): PCBase's
    /// SetTargetYaw with vfunc_21, the facing and the target yaw at once.</summary>
    public void FaceRotZ(float rotZ)
    {
        yawDeg = FixRotZ(targetYawDeg = rotZ);
        (Mount?.Visual ?? Visual).Rotation = new Vector3(0, Mathf.DegToRad(yawDeg), 0);
    }

    /// <summary>
    /// PCBase::FUN_14166d8e0 (@0x14166d8e0, pcbase.cpp:1437-1444): the facing and the target yaw to <paramref name="dir"/> at once. The
    /// Korean client keeps the target yaw it had for a zero direction (UpdateTargetYawFromLook, pcbase.cpp:1418-1430); the global
    /// client takes the angle of the zero look too (UpdateTargetYaw, @gms pcbase.cpp:1651-1669), which is that of the forward
    /// input, so the pc faces away from the camera.
    /// </summary>
    public void Face(Vector3 dir)
    {
        if (dir.LengthSquared() < 1e-6f)
        {
            if (!Gms2Data) return;
            dir = WorldDir(new Vector2(0, 1));
        }
        yawDeg = FixRotZ(targetYawDeg = Mathf.RadToDeg(Mathf.Atan2(dir.X, dir.Z)));
        (Mount?.Visual ?? Visual).Rotation = new Vector3(0, Mathf.DegToRad(yawDeg), 0);
    }

    /// <summary>
    /// The own buff list's fixed Z rotation (AdditionalCliList::TryGetFixedZRotation @0x140970eb0, additionalcli_2.cpp:686-691:
    /// given only when not 0), set by the HUD that holds the list; 0 = none.
    /// </summary>
    public static System.Func<float> OwnFixedZRotation = () => 0f;

    /// <summary>
    /// PCBase::vfunc_21 (@0x14166bb60, pcbase.cpp:930-936; Ridee::vfunc_21, ridee.cpp:575-584, reads the rider's list): every
    /// facing the PC is given takes the own list's fixed Z rotation in place of its z; the target yaw (m_f934) keeps its own.
    /// </summary>
    float FixRotZ(float z) => OwnFixedZRotation() is var f && f != 0f ? f : z;

    /// <summary>
    /// PCBase::vfunc_20().z: the facing as an MS2 Z rotation in degrees (forward = (sin z, -cos z) in MS2 axes); while riding
    /// it is the ridee's (pcbase.cpp:952), whose visual takes the facing here.
    /// </summary>
    /// <summary>The facing as a godot direction (the ridee's when riding), as <see cref="FacingRotZ"/> reads it.</summary>
    public Vector3 FacingDirection => (Mount?.Visual ?? Visual)?.GlobalBasis.Z ?? Forward;

    public float FacingRotZ
    {
        get
        {
            if (nodeTurn) return yawDeg;   // a held rotation may be pitched or rolled: its Basis.Z is not horizontal, the stored Z angle is the facing
            var f = (Mount?.Visual ?? Visual)?.GlobalBasis.Z ?? Forward;     // godot forward; MS2 (x, -z)
            return Mathf.RadToDeg(Mathf.Atan2(f.X, f.Z));
        }
    }

    Vector3 Forward => new(Mathf.Sin(Mathf.DegToRad(yawDeg)), 0, Mathf.Cos(Mathf.DegToRad(yawDeg)));

    /// <summary>The move input the skill state holds this frame (zero outside a skill or while dead): what a magic control
    /// guide steers by (StateSkillMagicControl::vfunc_3 reads the move buffer while the pc's skill state keeps the body).</summary>
    public Vector2 SkillSteer { get; private set; }

    /// <summary>CalcMoveDirectionNoYaw of <paramref name="input"/> in the game's axes (x, y ground, z up), unit length or zero.</summary>
    public System.Numerics.Vector3 SteerDirection(Vector2 input)
    {
        var d = WorldDir(input);
        return new System.Numerics.Vector3(d.X, -d.Z, 0f);
    }

    /// <summary>PCBase::CalcMoveDirection (@0x141674a10, pcbase.cpp:2828-2840): input y along the camera's flat forward, x along its side, unit length (zero when PCBase::vfunc_67 gives a zero flat direction).</summary>
    public Vector3 WorldDir(Vector2 input)
    {
        if (input == Vector2.Zero || !CameraYawValid) return Vector3.Zero;
        var (x, z) = Ms2.Net.CameraMath.MoveWorldDir(CameraYaw, input.X, input.Y);
        return new Vector3(x, 0, z);
    }

    public override void _Process(double delta)
    {
        Step(delta);
        SeatOnMount();
    }

    /// <summary>The own taxi call (StateTaxiCall): asked each frame with whether a move input is down; true holds the move, jump and click-move input.</summary>
    public System.Func<bool, bool> TaxiHold;
    /// <summary>A call state (StateCashCall, StateTaxiCall) is the own state: the body stays idle under it, and it takes hits on water
    /// (<see cref="Ms2.Ui.OwnCallHits.TakesHits"/>).</summary>
    public System.Func<bool> CallRuns;
    /// <summary>StateInteraction (0x19) is active under MoveState.Idle (sub 0x8a/0x8b/0x8c/0x8d): StateInteraction::vfunc_8
    /// (@0x1417d18c0, stateinteractdata.cpp:353-402) polls move input and sequence skills only, never Jump/Crawl/Ladder/Rope/SwingJump.</summary>
    public System.Func<bool> InInteractionState;
    /// <summary>A state the server put the own pc into whose input step reads no move key (Ms2.Ui.OwnStateExit.HoldsBody:
    /// StateStun, StateSpawn, StateTransform, StatePvPWinLose): true holds the move, jump and click-move input.</summary>
    public System.Func<bool> ServerStateHold;

    /// <summary>The length in seconds of the body's sequence <paramref name="name"/>; null when the body has none.</summary>
    public double? SequenceSeconds(string name)
    {
        string key = Anims?.Sequence(name);
        return key == null || Anim == null || !Anim.HasAnimation(key) ? null : Anim.GetAnimation(key).Length;
    }

    /// <summary>A body sequence as PCBase::PlayAnimation plays StateStun's, by its kf's own cycle (every clip's,
    /// <see cref="ClipCache"/>): its length, whether it loops and its "end" key (EndOfSequence); not Played when the body has
    /// none.</summary>
    public Ms2.Net.Replay.EmotionPlay SequenceCycle(string name)
    {
        return KeyCycle(Anims?.Sequence(name));
    }

    /// <summary><see cref="SequenceCycle"/> of a body key already resolved (the weapon-prefixed name the hit state plays).</summary>
    public Ms2.Net.Replay.EmotionPlay KeyCycle(string key)
    {
        if (key == null || Anim == null || !Anim.HasAnimation(key)) return default;
        Anims.Kf.TryGetValue(key, out var kf);
        return new Ms2.Net.Replay.EmotionPlay(true, Anim.GetAnimation(key).Length, kf == null || kf.Cycle == 0,
            kf != null ? Ms2.Net.Replay.SequenceEndClock.EndKey(kf.TextKeys) : -1);
    }

    void Step(double delta)
    {
        // WorldService::OnTick (worldservice_1.cpp:9679-9703) passes the scheduler's game-time delta with no clamp in the
        // client source; only a frame longer than a quarter second (a field load) is cut to it
        float dt = (float)Math.Min(delta, MaxStepDt);
        gameTime += dt;
        lastStepDt = dt;
        DyeCycles?.Tick(Time.GetTicksMsec());   // PC::vfunc_53 -> CEquipment::FUN_1411e76c0 -> CEquipModel::FUN_1411ffee0
        BodyTextKeys();                // the body's step and emo_ keys (PCBase::TextKeyEvent)
        FaceEmotion?.Tick(FaceMs);     // PCBase::vfunc_53 ticks the face (FUN_14166f940) before the states
        if (!ScriptDriven)
        {
            var k = MoveInput.Read();
            Input2 = k.Move;
            WalkMode = k.Walk;
            CrawlHeld = k.Crawl;
            // the house's jump permission (Ms2.Ui.JumpLimit), on the click walk's jump too (FUN_140ad2830); the click walk's
            // jump comes from its walk, which has no direction while FUN_141683900's gate holds (unit_141682f80.cpp:428-430)
            JumpHeld = JumpLimit.Filter(k.Jump, Craft.HoldsLift, Craft.CubeMode1)
                || (!Ms2.Ui.InputBlock.ClickedMoveBlocked && JumpLimit.Mouse(MouseJumpRequest));
            MouseJumpRequest = false;
            // Offline attack key (defaultkey.xml keyAttack = X): StateSkill::vfunc_4 (@0x1417e5350, stateskill.cpp:432)
            // enters battle stance for UserBattleDurationTick (5 s); the key is read as MyPC reads it, not while
            // Unk_PCMove::FUN_141683ef0 holds input back (Ms2.Ui.InputBlock: a focused text field, the loading screen)
            bool attackKey = !Live && MoveInput.IsAppActive && !Ms2.Ui.InputBlock.OwnKeysBlocked && Input.IsPhysicalKeyPressed(Key.X);
            // in StateSwim / StateSwimDash the key gives the swim dash skill (keytable.cpp:1460), a state skill that never
            // enters StateSkill (stateskill.cpp:2071), so no stance
            if (attackKey && !prevAttackKey && State is not (MoveState.Swim or MoveState.SwimDash) && GetViewport()?.GuiGetFocusOwner() == null)
                SetBattleStance(true, DefaultBattleStanceSeconds);
            prevAttackKey = attackKey;
        }
        if (InBattle && battleTimer > 0)
        {
            battleTimer -= dt;
            if (battleTimer <= 0) SetBattleStance(false);
        }
        // under a field move's loading screen the client's MyPC is gone (Ms2.Ui.FieldMoveCover): no key, click or script moves it
        // nor while a lost connection is taken up again (InputBlock.ConnectionHeld)
        if (Ms2.Ui.InputBlock.SceneHeld) { Input2 = Vector2.Zero; MouseInput = Vector2.Zero; JumpHeld = false; CrawlHeld = false; }
        // the guide's PlayerControl / PlayerMove limit: Unk_PCMove::GetMoveDirection returns before the click move too (MoveInput.GuideHoldsMove)
        if (!ScriptDriven && MoveInput.GuideHoldsMove()) MouseInput = Vector2.Zero;
        // Unk_PCMove::FUN_141683ef0 (unit_141682f80.cpp:495-518): the move, jump and walk keys read nothing through MoveInput
        // while it says no (Ms2.Ui.InputBlock.OwnKeysBlocked, the mount's RideeKeysBlocked while riding: dead, held input, a state flag, a stun, cube mode 1 - the
        // construction guide's own move buffer reads the keys then, LiveSession.OwnGuideMove - or the camera), and
        // FUN_141683900 (:428-430) gives no direction through the same gate, the click move's included
        // (Ms2.Ui.InputBlock.ClickedMoveBlocked, which leaves out the text focus a click took; the mount's gate while riding)
        if (!ScriptDriven && Ms2.Ui.InputBlock.ClickedMoveBlocked) MouseInput = Vector2.Zero;
        bool skill = SkillHoldsMove();
        // the own buffs' confusion (Ms2.Ui.ConfusionMove): Unk_PCMove::GetMoveDirection turns the keys', the pad's or the click
        // move's direction around (unit_141682f80.cpp:380-381), so do the pressed axes and the held diagonal taken from it
        bool confused = Ms2.Ui.ConfusionMove.Own();
        var skillInput = skill && !DeathHoldsMove ? (Input2 != Vector2.Zero ? Input2 : MouseInput) : Vector2.Zero;
        if (confused) skillInput = -skillInput;
        SkillSteer = skillInput;
        ReadSwingInput(skill && !DeathHoldsMove, skillInput, JumpHeld);   // the swing cancel's input, before the skill holds it
        if (skill) { input2 = Vector2.Zero; MouseInput = Vector2.Zero; JumpHeld = false; CrawlHeld = false; }   // the skill state (PlayerSkill)
        if (DeathHoldsMove || State is MoveState.Observer or MoveState.WaitingSelect or MoveState.Banner) { Input2 = Vector2.Zero; MouseInput = Vector2.Zero; JumpHeld = false; CrawlHeld = false; }    // StateDead / StateRevival / StateObserver / StateWaitingSelect / StateBanner (vfunc_8 empty)
        // StateTaxiCall (0x25, statetaxicalldata.cpp:302-315): in phase 0x65 a move input leaves for the walk state, in the other phases the state holds the body
        // a click-move target (MouseMove) is kept: CMouseController::FUN_140ad23f0 sets it in any state and StateTaxiCall::vfunc_8 returns
        // before reading the move direction outside 0x65, so it neither reads nor clears it and it survives to idle
        if (TaxiHold != null && TaxiHold(Input2 != Vector2.Zero || MouseInput != Vector2.Zero)) { Input2 = Vector2.Zero; MouseInput = Vector2.Zero; JumpHeld = false; CrawlHeld = false; }
        if (ServerStateHold?.Invoke() == true) { Input2 = Vector2.Zero; MouseInput = Vector2.Zero; JumpHeld = false; CrawlHeld = false; }
        var rawInput = Input2 != Vector2.Zero ? Input2 : MouseInput;
        if (confused) rawInput = -rawInput;
        // the held diagonal is FUN_141683900's, which the walk, the swim and the other moves on the ground read; StateIdle,
        // StateJump, StateFall and StateLand take GetMoveDirection, the keys as they are (stateidle.cpp:235, statejump.cpp:222,
        // statefall.cpp:170, stateland.cpp:115)
        var held = DiagonalHold(rawInput, dt);
        var input = State is MoveState.Idle or MoveState.Jump or MoveState.Fall or MoveState.Land ? rawInput : held;
        bool jumpPressed = JumpHeld && !prevJump;
        // a pressed key is the key's own edge (IsActionKeyPressed), not one of the held diagonal
        bool upPressed = rawInput.Y > 0 && prevKeys.Y <= 0, downPressed = rawInput.Y < 0 && prevKeys.Y >= 0;
        // Responsive rope (Settings.ResponsiveRope, off = the client): a held Up key takes a rope where the client wants a
        // fresh press. The reach test stays FindRope's; after a rope the latch waits for Up to be let go, so jumping off
        // a rope with Up held never takes it again
        if (State == MoveState.Rope) ropeUpLatch = true;
        else if (input.Y <= 0) ropeUpLatch = false;
        bool ropeHeld = input.Y > 0 && !upPressed && !ropeUpLatch && Mount == null && Settings.ResponsiveRope;
        // Unk_PCMove::GetPressedMoveDirection: only the axes whose key went down this frame
        var pressedInput = new Vector2(rawInput.X != prevKeys.X ? rawInput.X : 0, rawInput.Y != prevKeys.Y ? rawInput.Y : 0);
        prevJump = JumpHeld;
        prevInput = input;
        prevKeys = rawInput;
        var dir = WorldDir(input);
        // GameObject m_pos98: each state stores its move buffer's GetMoveDirection (stateidle.cpp:235, statejump.cpp:222,
        // statefall.cpp:170), the camera-relative input (unit_141682f80.cpp:313-335: x +1 left, y +1 forward), not the world move
        var lastMoveDir = moveDir;     // m_pos98 as the last frame's vfunc_8 left it, what this frame's vfunc_3 moves by
        moveDir = MoveInputDir(input);
        // the skill state's m_pos98: zero from its enter (vfunc_4, stateskill.cpp:438; also a skill chained straight from
        // another), the move input for a stateAttr moveType 2 / 3 skill (vfunc_8, stateskill.cpp:642-647), so a remote sees
        // the cast's input move in the sync record; the other skills keep what is there, the server sync's move
        // (SetMoveVector) included, also one set between the enter and this first step
        if (skill)
        {
            moveDir = skillMotion.ReadsMoveDirection ? MoveInputDir(skillInput) : skillMoveEnter ? Vector3.Zero : lastMoveDir;
            skillMoveEnter = false;
            // MyPC::vfunc_53 (mypc.cpp:2955-2956) asks the state's vfunc_18 each frame and, when it says so, UpdateTargetYawFromLook
            // (pcbase.cpp:1418-1427) turns the target yaw to m_pos98 (FUN_14166dad0 against the camera's flat forward: the walk's
            // CalcMoveDirection yaw). StateSkill::vfunc_18 (stateskill.cpp:730-738) says no only for a moveType 2 skill with
            // feature 0xca, so a moveType 3 skill (and 2 without the feature) turns the body to the held keys; the record's
            // rotation, the cast's aim, stays (skillrecord.cpp:189)
            if (moveDir != Vector3.Zero && !(skillMotion.Move.SkillMoveType == 2 && Feature0xca))
            {
                var look = WorldDir(new Vector2(-moveDir.X, moveDir.Y));
                if (look != Vector3.Zero) targetYawDeg = Mathf.RadToDeg(Mathf.Atan2(look.X, look.Z));
            }
        }
        bool hasInput = dir != Vector3.Zero;
        bool grounded = Grounded;
        // PC::vfunc_53's first call (pc.cpp:4433): a platform that rises into the body takes it up
        if (PlatformRiseRay.Step(Platforms, this, rayQ, GroundGroups, hitOwner, hitSub, out var riseCollider, out int riseShape)) SetHitEntity(riseCollider, riseShape);
        ProbeGround();
        stateTime += dt;
        // Ridee::FUN_141705ac0: UpdateMoveDirection, then UpdateRunEffects, then the state's vfunc_8 (the subs it sets)
        if (waterRideOffDue) RideOffOnWater();
        if (Mount != null) { UpdateRunEffects(hasInput); UpdateRunXSubs(); }

        var stateBefore = State;
        switch (State)
        {
            case MoveState.Idle:
                // m_kVelocity stays (StateIdle::vfunc_3 passes a zero move, stateidle.cpp:194-199; only StopJump, the touch of
                // the ground, clears it): a walk let go past an edge falls straight for 100 ms, then drifts on in StateFall
                IdleTick();     // StateIdle::vfunc_8's subs and UpdateIdleTimers (stateidle.cpp:222-292)
                // StateInteraction::vfunc_8 (@0x1417d18c0, stateinteractdata.cpp:353-402): polls move input and
                // sequence skills only, never SwingJump, Ladder/Rope, Jump (0x493e1), or Crawl (0x493e5)
                bool inInteract = InInteractionState?.Invoke() == true;
                if (!inInteract)
                {
                    if (SwingJump(skill)) break;
                    if (input.Y > 0 && upPressed)
                    {
                        if (Mount != null)
                        {
                            int lrType = FindLadderOrRopeType(1);
                            if (lrType != 0 && TryRideOffForClimb(1, lrType, enterIdleOnSend: false)) break;   // stateidle.cpp:249-262
                        }
                        else if (TryLadder(1) || TryRope(1)) break;
                    }
                    if (input.Y < 0 && downPressed && TryLadder(2)) break;
                    if (grounded && JumpHeld) { StartJump(dir, hasInput, 0x25); break; }
                    if (ropeHeld && TryRope(1)) break;      // the held-Up rope option: after the client's own pressed keys and jump
                }
                if (hasInput) { Enter(OnWater ? MoveState.Swim : MoveState.Walk); break; }
                if (!inInteract && CrawlHeld && !OnWater && TakeCrawl()) break;   // stateidle.cpp:281-284 (nWater 0); refused on a mount
                if (!OnWater && InAirFor(MoveConfig.IdleFallDelay)) Enter(MoveState.Fall);
                break;

            case MoveState.Walk:
                // StateWalk::vfunc_3 sets the walk / run / ride speed before it moves (statewalk.cpp:171-201), and the
                // transitions come after it in the frame
                baseSpeed = Mount != null ? RideSpeed() : WalkMode ? MoveConfig.WalkSpeed : MoveConfig.RunSpeed;
                if (SwingJump(skill)) break;
                if (OnWater) { Enter(MoveState.Swim); break; }
                if (InAirFor(MoveConfig.WalkFallDelay)) { Enter(MoveState.Fall); break; }
                // StateWalk::vfunc_8 order: pressed up / down (ladder or rope), jump, then the held up / down key on a ladder
                if (input.Y > 0 && upPressed && (TryLadder(1) || TryRope(1))) break;
                if (input.Y < 0 && downPressed && TryLadder(2)) break;
                if (grounded && JumpHeld) { StartJump(dir, hasInput, 0x25, dir * RatedSpeed(baseSpeed)); break; }   // statejump.cpp:125
                if (CrawlHeld)
                {
                    // statewalk.cpp:273-277, after the jump: vfunc_59(3) then return. On a mount the ridee refuses it and the
                    // walk keeps the move its vfunc_3 set (statewalk.cpp:207)
                    if (!TakeCrawl()) kVel = dir * RatedSpeed(baseSpeed);
                    break;
                }
                if (input.Y > 0)
                {
                    if (Mount != null)
                    {
                        // StateWalk::vfunc_8 (statewalk.cpp:293-303): held up into a ladder sends RideOffActionTakeLR(1)
                        if (Climbs != null && !Craft.InCubeMode && Climbs.Find(GlobalPosition, 1) != null
                            && TryRideOffForClimb(1, Ms2.Ui.RideOff.LadderType, enterIdleOnSend: true)) break;
                    }
                    else if (TryLadder(1) || (ropeHeld && TryRope(1))) break;   // the held-Up rope option: a ladder first
                }
                if (input.Y < 0 && TryLadder(2)) break;
                if (!hasInput) { Enter(MoveState.Idle); break; }
                kVel = dir * RatedSpeed(baseSpeed);     // statewalk.cpp:207
                break;

            case MoveState.Swim:
                baseSpeed = Mount != null ? RideSpeed() : MoveConfig.SwimSpeed;      // StateSwim::vfunc_3 the same way (stateswim.cpp:141-166)
                if (!OnWater && grounded) { Enter(MoveState.Idle); break; }
                if (InAirFor(MoveConfig.IdleFallDelay)) { ClearHitReport(); Enter(MoveState.Idle); break; }   // StateSwim::vfunc_8 clears the report
                if (OnWater)
                {
                    if (input.Y > 0 && upPressed && (TryLadder(1) || TryRope(1))) break;       // stateswim.cpp:202-205
                    if (input.Y < 0 && downPressed && TryLadder(2)) break;                     // stateswim.cpp:206-209
                }
                if (grounded && JumpHeld) { StartJump(dir, hasInput, 0x25, dir * RatedSpeed(baseSpeed)); break; }
                if (OnWater && ropeHeld && TryRope(1)) break;   // the held-Up rope option: after the jump
                if (!hasInput) { Enter(MoveState.Idle); break; }
                kVel = dir * RatedSpeed(baseSpeed);     // stateswim.cpp:170
                break;

            case MoveState.Jump:
            {
                // StateJump::vfunc_3 (statejump.cpp:175-207): the launch direction, replaced by any direction in m_pos98; a
                // standing jump steers at 1 m/s. m_pos98 is the move buffer's direction StateJump::vfunc_8 stored last frame
                // (:217-222): MyPC::vfunc_53 runs the state's vfunc_3 (PCBase::vfunc_53 -> CStateManager::Update,
                // statemanager.cpp:224-231) before its vfunc_8 (mypc.cpp:2941-2966), so a key pressed mid-jump turns the drift
                // one frame later. Here the frame's keys come before its move and the jump rises in the frame that starts it, one
                // frame before the client's, so the drift takes this frame's direction: the same path from the same keys. The own
                // cast enters StateSkill in that vfunc_8, after this frame's steer; on our side it comes before the step, so the
                // cast's first frame still steers by the last direction, and the skill frames after it do not
                // (StateSkill::vfunc_3 sets no velocity, stateskill.cpp:605-629)
                var steerInput = skill ? lastMoveDir : moveDir;
                var steer = skill && skillHeldLastFrame ? Vector3.Zero : WorldDir(new Vector2(-steerInput.X, steerInput.Y));
                if (steer != Vector3.Zero)
                {
                    if (!jumpHadInput && jumpFirstSteer) { jumpFirstSteer = false; baseSpeed = MoveConfig.AirSteerSpeed; }
                    jumpDir = steer;
                }
                kVel = jumpDir * RatedSpeed(baseSpeed) * MoveConfig.FallMoveSpeed;   // statejump.cpp:206
                // StateJump::vfunc_8: nothing before IsJumpTimeElapsed (50 ms). A pressed up key takes a ladder or rope
                // (FUN_141659af0(1)), else a wall hit starts the climb. The global client's (@gms 0x140c71760) has no such wait.
                if (!Gms2Data && stateTime <= 0.05f) break;
                if (input.Y > 0 && upPressed)
                {
                    if (Mount != null)
                    {
                        // statejump.cpp:229-241: mounted up-press on ladder or rope sends RideOffActionTakeLR(1)
                        int lrType = FindLadderOrRopeType(1);
                        if (lrType != 0) TryRideOffForClimb(1, lrType, enterIdleOnSend: false);
                        break;
                    }
                    if (TryLadder(1) || TryRope(1)) break;
                    if (TryClimb()) break;
                    break;
                }
                // FUN_1417d6620: unless the jump had no input and is still rising, a ladder in reach with the up key
                // held (FUN_141659af0(0): IsActionKeyDown for the ladder, a rope needs the press) is taken from the air
                // (StateLadder sub 0); else a wall hit starts the climb. While the own cast's skill state plays the client is
                // in StateSkill, not StateJump: its vfunc_8 (stateskill.cpp) has no climb or ladder check (no FUN_141678820,
                // FUN_14165b500 or FUN_141659af0), so a jump cast drifting into a cube wall does not climb; the ladder
                // checks need a move key, which the skill holds back above
                if ((jumpHadInput || jumpTime >= jumpApex) && input.Y > 0)
                {
                    if (Mount != null)
                    {
                        // StateJump::FUN_1417d6620 (statejump.cpp:382-396) + PC::FUN_141659b80 (pc.cpp:3196-3203):
                        // side 0 takes ladders on held Up; ropes require a fresh Up press (handled above).
                        if (Climbs != null && !Craft.InCubeMode && Climbs.Find(GlobalPosition, 0) != null
                            && TryRideOffForClimb(0, Ms2.Ui.RideOff.LadderType, enterIdleOnSend: true)) break;
                    }
                    else if (TryLadder(3) || (ropeHeld && TryRope(1))) break;
                }
                if (!skill)
                {
                    if (Mount != null) { if (TryRideOffForAutoClimb()) break; }     // statejump.cpp:257-261
                    else if (TryClimb()) break;
                }
                break;
            }

            case MoveState.Fall:
                if (hasInput) kVel = dir * RatedSpeed(baseSpeed) * MoveConfig.FallMoveSpeed;   // statefall.cpp:154
                if (Mount != null)
                {
                    if (!skill)
                    {
                        // StateFall::vfunc_9 (statefall.cpp:196-215): landing beside a ladder sends RideOffActionTakeLR(1)
                        if (grounded && Climbs != null && !Craft.InCubeMode)
                        {
                            int nSide = FallTouchSide;
                            if (Climbs.Find(GlobalPosition, nSide) != null
                                && TryRideOffForClimb(nSide, Ms2.Ui.RideOff.LadderType, enterIdleOnSend: true)) break;
                        }
                        if (TryRideOffForAutoClimb()) break;                  // statefall.cpp:180-184
                    }
                }
                else
                {
                    if (input.Y > 0 && TryLadder(3)) break;
                    if (!skill && TryClimb()) break;     // StateSkill has no climb check, as the jump above
                    // StateFall::vfunc_9 (statefall.cpp:196-216): touching down with a ladder in reach takes it, with no key
                    // (TryUseChairOrBed(nSide, 0xbadf0a13): StateLadder sub 0x2a, or 0x30 for side 2); a rope there alone lands
                    if (!skill && grounded && Climbs != null && TryLadder(FallTouchSide)) break;
                }
                if (!grounded) break;
                // StateFall::vfunc_9 enters the land in the frame that touches down, and StateLand::vfunc_8 reads that frame's keys
                Enter(MoveState.Land);
                goto case MoveState.Land;

            case MoveState.Crawl:
                CrawlUpdate(dir, hasInput);
                break;

            case MoveState.Land:
                if (OnWater) { Enter(MoveState.Idle); break; }
                if (hasInput) { Enter(MoveState.Walk); break; }
                if (grounded && JumpHeld) { StartJump(dir, hasInput, 0x25); break; }
                // StateLand::EndOfSequence (or no landing sequence)
                if (stateTime > 0.05f && (!Anim.IsPlaying() || CurrentAnim != Anims?.Name(LandAct))) Enter(MoveState.Idle);
                break;

            case MoveState.Ladder:
                LadderUpdate(rawInput, jumpPressed, dt);
                break;

            case MoveState.Rope:
                RopeUpdate(rawInput, jumpPressed, dt);
                break;

            case MoveState.Climb:
                ClimbUpdate(rawInput, jumpPressed, dt);
                break;

            case MoveState.Dash:
                DashUpdate(input, upPressed || ropeHeld, dt);
                break;

            case MoveState.SwimDash:
                SwimDashUpdate(dir, input, upPressed, downPressed, ropeHeld, hasInput, grounded, dt);
                break;

            case MoveState.Glide:
                glideMove = GlideUpdate(lastMoveDir, hasInput, dt);
                break;

            case MoveState.Dead:
            case MoveState.Revival:
                DeathUpdate();
                break;

            case MoveState.Hit:
                HitUpdate(input, pressedInput, jumpPressed);
                break;

            case MoveState.Hold:
                HoldUpdate(dir, hasInput, jumpPressed);
                break;

            case MoveState.Grab:
                GrabUpdate();
                break;

            case MoveState.FallDamage:
                FallDamageUpdate(hasInput);
                break;

            case MoveState.TriggerEmotion:
                TriggerEmotionUpdate(dt);
                break;

            case MoveState.TriggerFollowNpc:
                TriggerFollowNpcUpdate();
                break;

            case MoveState.Emotion:
                EmotionUpdate(input, upPressed, downPressed, dir, hasInput, dt);
                break;

            case MoveState.EmotionIdle:
                EmotionIdleUpdate(input, upPressed, downPressed, dir, hasInput, dt);
                break;

            case MoveState.CoupleEmotion:
                CoupleUpdate(hasInput, dt);
                break;

            case MoveState.Banner:
                BannerUpdate();
                break;

            case MoveState.MicroGameRps:
                RpsUpdate(dt);
                break;

            case MoveState.WeddingEmotion:
                WeddingEmotionUpdate(dt);
                break;
            case MoveState.Observer:
                ObserverUpdate();
                break;

            case MoveState.PlayInstrument:
                PlayInstrumentUpdate(dt);
                break;
            case MoveState.Fishing:
                FishingUpdate(input, dt);
                break;

            case MoveState.UseFurniture:
                UseFurnitureUpdate(input, upPressed, downPressed, dir, hasInput);
                break;

            case MoveState.Homemade:
                HomemadeUpdate(hasInput, dt);
                break;

            case MoveState.Nurturing:
                NurturingUpdate(hasInput, dt);
                break;

            case MoveState.MicroGameCoupleDance:
                DanceUpdate(hasInput, dt);
                break;

            case MoveState.WaitingSelect:
                WaitingSelectUpdate();
                break;
        }
        // The client moves a state in the frame after the one whose keys entered it (vfunc_3 before vfunc_8), and once more in the
        // frame whose keys leave it: a walk of n key frames is n moves. Here the keys come before the move, so the walk (and the
        // swim) moves in the frame that enters it; without this each walk start and each landing with a key held lost a move
        if (hasInput && State != stateBefore && State is (MoveState.Walk or MoveState.Swim))
        {
            baseSpeed = Mount != null ? RideSpeed() : State == MoveState.Swim ? MoveConfig.SwimSpeed : WalkMode ? MoveConfig.WalkSpeed : MoveConfig.RunSpeed;
            kVel = dir * RatedSpeed(baseSpeed);
        }
        prevRawInput = rawInput;
        skillHeldLastFrame = skill;

        // StateSkill::vfunc_3 tests water before the attach and motion steps (stateskill.cpp:605-614, PlayerSkill.SkillWaterExit)
        if (skill && SkillWaterExit()) skill = false;
        // a cast attached to an actor (a hold attack) stands on the actor's node instead of moving (StateSkill::FUN_1417efbe0)
        if (skill && SkillAttachPlace()) wallHit = false;
        else if (!skill && DashStands) { wallHit = false; DashAfterMove(GlobalPosition, dt); }
        // the couple state places the body itself (SyncWithPartner) and stands still otherwise; the follow npc state stands where its npc is;
        // StateObserver (0x3f) moves the owner position via StateObserverController.FollowTarget without physics integration
        else if (State is not (MoveState.Ladder or MoveState.Rope or MoveState.Climb or MoveState.Revival or MoveState.Hold or MoveState.TriggerEmotion or MoveState.CoupleEmotion
                          or MoveState.TriggerFollowNpc or MoveState.Grab or MoveState.WeddingEmotion or MoveState.Observer or MoveState.UseFurniture))
        {
            // StateBanner / StateMicroGameRps / StateMicroGameCoupleDance / StatePlayInstrument take no move yaw input (vfunc_8; the dance faces the partner); StateFishing faces its guide
            if (hasInput && State is not (MoveState.Dash or MoveState.Banner or MoveState.MicroGameRps or MoveState.MicroGameCoupleDance or MoveState.PlayInstrument or MoveState.Fishing)) targetYawDeg = Mathf.RadToDeg(Mathf.Atan2(dir.X, dir.Z));
            var before = GlobalPosition;
            // StateGlide's UpdateGlide: vfunc_68(kMove, dt, 0, 0x10, 1) (stateglide.cpp:311)
            bool glideMoves = State == MoveState.Glide && !skill;
            Integrate(dt, skill ? SkillMotionMove(skillInput, dt) : glideMoves ? glideMove : Vector3.Zero,
                skill ? SkillIgnoreGroups : glideMoves ? GlideIgnoreGroups : 0);
            // a moveType 2 / 3 skill's input move is a second vfunc_68 (stateskill.cpp:2866-2874, bNoVelocity 0)
            if (skill && skillInputMoves) IntegrateStep(dt, skillInputStep, SkillIgnoreGroups, inputPass: true);
            if (State == MoveState.Dash) DashAfterMove(before, dt);
            else if (State == MoveState.Hit) HitAfterMove();
            else if (glideMoves) GlideAfterMove();
        }
        else wallHit = false;
        HitFlashTick();                // PCBase::vfunc_53's UpdateBoosts (pcbase.cpp:3733), after the states
        // PCBase::vfunc_53 (pcbase.cpp:3737-3741): the push moves the body after the state's update, in every state; a
        // push that ran calls vfunc_110, MyPC's m_b15d5 (mypc.cpp:1054), which forces the next state-sync record. A mounted
        // PC's push moves the ridee (pcbase.cpp:3736-3739), here the one body, and still calls the rider's vfunc_110: the
        // mount's records do not read m_b15d5 (ridee.cpp:924), so it waits for the rider's own after the ride off
        if (Push.Tick(dt, this)) syncPushed = true;
        // MyPC::vfunc_53 (mypc.cpp:2946-2950) calls PCBase::SendFallDamage every frame after PC::vfunc_53, in any state: it
        // sends once the body is on the ground (FUN_141671a30, IsOnGround: Down, not jumping, not on a lift) with a fall
        // start set (pcbase.cpp:4350-4373); StateHit holds it until a lifting hit's arrive time (pcbase.cpp:4360)
        if (Grounded && !jumping && !lift.Active && !FallDamageHeld && State != MoveState.Observer) SendFallDamage();
        // PC::vfunc_53 (pc.cpp:4436-4445) runs PCBase::vfunc_53 first, whose state update (pcbase.cpp:3732) moves the
        // controller; only then does it test m_timer970 and call vfunc_93(bExpired), whose down ray (pcbase.cpp:2466-2474)
        // runs every frame. So the 200 ms refresh reads the hit report and the ground left by this frame's move.
        ProbeGround();
        ground.Frame(dt, OnOrAboveGround);
        TurnTowardTargetYaw(dt);
        TickBlendHold(dt);
        UpdateWeaponStance();
        UpdateAnimation();
        SwimEffectsFrame();                              // StateSwim's and StateIdle's kept swim effects (PlayerSwimEffects)

        StateSync(dt);                                   // the state sync and, offline, the server's out-of-bounds return
        PoseRideBox();
        StairSmoothFrame(dt);
    }

    /// <summary>Unk_PCMove::UpdateMoveDirection (<see cref="Ms2.Ui.DiagonalHold"/>): releasing one key of a diagonal keeps the
    /// diagonal for 50 ms. The crisp diagonal release option (<see cref="Settings.CrispDiagonalRelease"/>, not in the original)
    /// never starts the hold, so the remaining key's direction moves at once; a hold already running when it is turned on runs
    /// out. The one more diagonal frame when the second key goes is left out: the step's input is also zero when a state or the
    /// move gate holds the pc, which then has no direction at all (FUN_141683900, unit_141682f80.cpp:428-430).</summary>
    Vector2 DiagonalHold(Vector2 input, float dt)
    {
        var hold = new Ms2.Ui.DiagonalHold { Left = diagHold, Dir = new(diagDir.X, diagDir.Y) };
        var d = hold.Step(new(prevRawInput.X, prevRawInput.Y), new(input.X, input.Y), dt, Settings.CrispDiagonalRelease, lastFrame: false);
        diagHold = hold.Left;
        diagDir = new Vector2(hold.Dir.X, hold.Dir.Y);
        return new Vector2(d.X, d.Y);
    }

    void Enter(MoveState s)
    {
        if (DeadFlag && !loadEntry && s is not (MoveState.Dead or MoveState.Revival or MoveState.Observer)) return;   // PC::vfunc_124 (pc.cpp:1199-1202), PlayerDeath; its HP-0 refusal (pc.cpp:1201) is open, as the Player holds no HP
        var old = State;
        nodeTurn = false;      // every state after a node placement turns the body by its yaw again
        // the fall start (FUN_141676060(ZERO) clears it, pcbase.cpp:3644-3653): StateJump::vfunc_5 clears it unless the next
        // state is the fall, the land or the skill state (statejump.cpp:153-154; the skill is no MoveState here), and
        // StateFall::vfunc_5 unless it is the land (statefall.cpp:133-143)
        if ((old == MoveState.Jump && s is not (MoveState.Fall or MoveState.Land)) || (old == MoveState.Fall && s != MoveState.Land))
            fallStartY = float.NaN;
        // StateJump::vfunc_5 (statejump.cpp:157: SendStateChange(1, 6)); the load's entry sends nothing (LoadEnter)
        // It does not stop the jump (:148-160): the ladder, rope, climb, dash, glide, hold and grab states do as they are entered
        // (StopJump), a lift that starts, a placement and a landing. Every other state goes on along the jump's arc, straight up or
        // down: a body hit, killed or put to idle in the air, and one a cut scene held there, once that ends. Cut here, the fall
        // would start with the time since the take-off and throw the body down
        if (old == MoveState.Jump) { baseSpeed = jumpSavedSpeed; if (!loadEntry) StateChangeOut?.Invoke(1, 6, new Vector3(GlobalPosition.X, -GlobalPosition.Z, GlobalPosition.Y)); }
        // StateWalk::vfunc_5 (statewalk.cpp:157-163; the swim's, stateswim.cpp:132-138): the running speed again, so a jump or a fall out
        // of a slow walk drifts as one out of a run, and one off a sprinting mount by its plain run speed
        if (old is MoveState.Walk or MoveState.Swim && s != old) baseSpeed = Mount != null ? Mount.Data.RunSpeed * 100f : MoveConfig.RunSpeed;
        if (old == MoveState.Ladder) { ladder = null; ClearHitReport(); }   // StateLadder::vfunc_5 clears the hit report
        if (old == MoveState.Rope) rope = null;
        if (old == MoveState.Dash && s != MoveState.Dash) DashExit();
        if (old == MoveState.SwimDash && s != MoveState.SwimDash) SwimDashExit();
        if (old == MoveState.Glide && s != MoveState.Glide) GlideExit();
        if (old == MoveState.Hold && s != MoveState.Hold) HoldExit();
        if (old == MoveState.Grab && s != MoveState.Grab) GrabExit();
        if (old is MoveState.Ladder or MoveState.Climb) StopJump();                // StateLadder / StateClimb::vfunc_5
        if (old == MoveState.Hit) LeaveHit();
        if (old == MoveState.TriggerEmotion) TriggerEmotionExit();   // ChangeState runs vfunc_5 also when 0x35 is entered again
        if (old == MoveState.TriggerFollowNpc) followNpc = 0;
        if (old is MoveState.Emotion or MoveState.EmotionIdle) EmotionExit(old, s);   // also when 0xb is entered again (bForce)
        if (old == MoveState.CoupleEmotion) CoupleExit(s);                     // StateCoupleEmotion::vfunc_5, also into 0x3a again
        if (old == MoveState.Banner) BannerExit();                            // StateBanner::vfunc_5 (@0x140b7f150)
        if (old == MoveState.MicroGameRps) RpsExit();                         // StateMicroGameRps::vfunc_5
        if (old == MoveState.WeddingEmotion) WeddingEmotionExit();            // StateWeddingEmotion::vfunc_5
        if (old == MoveState.Observer && s != MoveState.Observer) ObserverExit(s);   // StateObserver::vfunc_5 (stateobserver.cpp:293-301)
        if (old == MoveState.PlayInstrument) PlayInstrumentExit();            // StatePlayInstrument::vfunc_5
        if (old == MoveState.Fishing) FishingExit();                          // StateFishing::vfunc_5 (@0x140dda770)
        if (old == MoveState.UseFurniture) UseFurnitureExit();                // StateUseFurniture::vfunc_5
        if (old == MoveState.Homemade) HomemadeExit();                        // StateHomemade::vfunc_5
        if (old == MoveState.Nurturing) NurturingExit();                      // StateNurturing::vfunc_5
        if (old == MoveState.MicroGameCoupleDance) DanceExit();               // StateMicroGameCoupleDance::vfunc_5
        if (old == MoveState.WaitingSelect) WaitingSelectExit();              // StateWaitingSelect::vfunc_5 (@0x1417ff370)
        if (old == MoveState.Crawl && s != MoveState.Crawl) CrawlExit();      // StateCrawl::vfunc_5 (@0x1417bf020)
        // StateDead::vfunc_5 (statedead.cpp:181) on any exit: the body shown and the shadow on, also when the dead flag was
        // cleared without a revival (the live link off or lost) and the next state is an ordinary one
        if (old == MoveState.Dead && s != MoveState.Dead) { SetBodyShown(true); FieldShadows.SetShadowEnabled(this, true); DeadExit?.Invoke(); }
        // StateLadder / StateRope / StateClimb: vfunc_5 turns the simple shadow back on (stateladder.cpp:211,
        // statemanager.cpp:1269, state.cpp:1063), vfunc_4 off (stateladder.cpp:202, statemanager.cpp:1262, state.cpp:1038)
        if (old != s && old is MoveState.Ladder or MoveState.Rope or MoveState.Climb) FieldShadows.SetShadowVisible(this, true);
        if (old != s && s is MoveState.Ladder or MoveState.Rope or MoveState.Climb) FieldShadows.SetShadowVisible(this, false);
        prevState = old;
        State = s;
        stateTime = 0;
        if (old != s) MoveStateEntered?.Invoke(StateId(s));
        // StateWalk::vfunc_4 0x17 (statewalk.cpp:116-117), StateLand::vfunc_4 0x87 (stateland.cpp:78-79) with the RunX flag
        walkRunX = s == MoveState.Walk && RunX;
        if (s == MoveState.Walk)
        {
            walkSpeedRate = MoveSpeed.PcRate;   // StateWalk::vfunc_4's m_fSpeed1 (statewalk.cpp:103)
            walkScaleRate = Ms2.Net.Replay.RemotePcStates.ScaleRate(BuffScaleA8, 1f);   // m_fSpeed2 (:104)
        }
        landRunX = s == MoveState.Land && RunX;
        // StateIdle::vfunc_4 (stateidle.cpp:187-189) and StateDead::vfunc_4 (statedead.cpp:150-153) reset the own PC's push
        if (s is MoveState.Idle or MoveState.Dead) Push.Reset();
        if (s == MoveState.Crawl && old != s) CrawlEnter();   // StateCrawl::vfunc_4 (@0x1417befc0)
        if (s == MoveState.Idle && old != s) IdleEntered();   // StateIdle::vfunc_4's sub and timers (stateidle.cpp:166-186)
        // StateIdle::vfunc_4 ends with the rest face, FUN_14166f8f0(0, 1) (stateidle.cpp:190); ChangeState into the state the pc
        // is in already runs no vfunc_4 (statemanager.cpp:300-325). A mounted pc's idle and walk are the mount's: the rider
        // stays in StateRide (OwnPcState.CurStateId), so the mount's stop rests nothing. Inside a server state (StateStun's
        // entry, a land while stunned in the air or pushed) the client stays in that state: its own exit rests the face.
        if (s == MoveState.Idle && Ms2.Ui.OwnPcState.IdleEntryRestsFace(old == MoveState.Idle, Mount != null, ServerStateRuns?.Invoke() == true))
            RestFace();
        // StateLadder::vfunc_4 (stateladder.cpp:143), StateRope::vfunc_4 (statemanager.cpp:1225), StateClimb::vfunc_4
        // (state.cpp:1054), StateDash::vfunc_4 (state.cpp:1789)
        if (s is MoveState.Ladder or MoveState.Rope or MoveState.Climb or MoveState.Dash) StopJump();
        // StateLadder::vfunc_4 (stateladder.cpp:163-164), StateRope::vfunc_4 (statemanager.cpp:1238-1239), StateClimb::vfunc_4
        // (state.cpp:1040-1041): the held item goes, with RequestCube 0x12
        if (s == MoveState.Ladder) HeldStateEntered?.Invoke(Ms2.Ui.HeldItemState.Ladder);
        else if (s == MoveState.Rope) HeldStateEntered?.Invoke(Ms2.Ui.HeldItemState.Rope);
        else if (s == MoveState.Climb) HeldStateEntered?.Invoke(Ms2.Ui.HeldItemState.Climb);
        // the mount's StateIdle::vfunc_4 on water and StateSwim::vfunc_4 (stateidle.cpp:174-179, stateswim.cpp:96-98)
        if (old != s && Mount != null && (s == MoveState.Swim || (s == MoveState.Idle && OnWater))) waterRideOffDue = true;
        if (s == MoveState.Swim)
        {
            swimRideTick = syncClock;                   // StateSwim::vfunc_4: m_nMode = the server tick
            // StateSwim::vfunc_4 (stateswim.cpp:94-96): the own pc lets go of its held item, with RequestCube 0x12
            HeldStateEntered?.Invoke(Ms2.Ui.HeldItemState.Swim);
        }
        // StateFall::vfunc_4 (statefall.cpp:106) sets the fall start, which keeps one already set; the damage is sent by the
        // frame (Step), not here
        if (s == MoveState.Fall && float.IsNaN(fallStartY)) fallStartY = GlobalPosition.Y;
        if (s == MoveState.Land)
        {
            // StateLand::vfunc_4 (stateland.cpp:76-104): the entity under the feet goes into the hit report, the ground
            // material is refreshed (vfunc_93(true)), the ground's "land" effects play, then on water (the hit report's
            // entity is kind 8, PCBase::FUN_141675ed0) straight on to StateIdle
            LandRay();
            ground.Refresh(OnOrAboveGround);
            Landed?.Invoke();
            if (OnWater) Enter(MoveState.Idle);
        }
    }

    /// <summary>
    /// GameObjectController::StopJump (@0x141240730, gameobjectcontrollerphysxhelpers.cpp:331-336): no jump, no controller
    /// velocity, and the fall timer reset (Timer::Reset, period 0; the next move off the ground starts it again).
    /// </summary>
    void StopJump()
    {
        jumping = false;
        kVel = Vector3.Zero;
        airTime = 0;
        fallTimerRunning = false;
    }

    /// <summary>PCBase::vfunc_99: in the air for longer than the delay (<see cref="Ms2.Net.Replay.FallDelay"/>: 0 is 100 ms) and
    /// more than 0.3 m above the ground.</summary>
    bool InAirFor(float delay) => Ms2.Net.Replay.FallDelay.Passed(airTime, delay) && GroundDistance > MoveConfig.FallMinHeight && !Grounded;

    /// <summary>
    /// PCBase::vfunc_93, run each frame by PC::vfunc_53: 0 while the controller is on the ground; else
    /// RayCastFixedDirection from the feet (vfunc_18 = GameObjectController::GetFeetPosition) straight down with length 0,
    /// which CastRay makes unlimited, on the default groups 0x389; FLT_MAX when it hits nothing.
    /// </summary>
    void ProbeGround()
    {
        if (Grounded) { GroundDistance = 0; return; }
        GroundDistance = RayDown(GlobalPosition, 0f, GroundGroups) is var (p, _) ? GlobalPosition.Y - p.Y : float.MaxValue;
    }

    /// <summary>
    /// GameObjectControllerHitReport::onShapeHit keeps the entity of the last shape the controller touched; NxCharacter
    /// reports the hits of the side and down passes of a move (not the up pass of the auto-step), so after a move with
    /// a down part it is what the body stands on, else the last thing it ran into. It stays until cleared. Another
    /// controller goes to onControllerHit and leaves it alone.
    /// </summary>
    void NoteHit(GodotObject collider, int shape)
    {
        // onShapeHit (0x140cfade0) sets the entity of a touched shape, or clears it when the shape has no entity; a touched
        // controller goes to onControllerHit (0x140cfaec0), which only keeps the other controller (NxController.ShapeHit reports none)
        moveShapeHit = true;
        SetHitEntity(collider, shape);
    }

    /// <summary>The hit report's entity becomes the touched shape's (onShapeHit, SetEntity); the same owner as the last
    /// one keeps what was read from it.</summary>
    void SetHitEntity(GodotObject collider, int shape)
    {
        bool owned = ColliderTags.Owner(collider, shape, out ulong id, out int sub);
        if (owned && id == hitOwner && sub == hitSub) return;
        hitOwner = id; hitSub = sub;
        var tag = owned ? ColliderTags.Of(collider, shape) : new ShapeTag(null);
        // the entity's PropCollisionGroup: the shape's own when it differs from its body's (a GeneratePhysX cube box)
        hitGroup = ColliderTags.EntityGroup(collider, tag);
        hitFallReturn = tag.FallReturn;
        hitBreakable = tag.Breakable;
        hitCell = tag.Ground != null ? tag.Cell : ShapeTag.NoCell;
        ground.Entity = tag.Ground;
        ground.EntityKind = hitGroup;
    }

    /// <summary>m_unk_9a8 as vfunc_93 sets it: on the ground (FUN_141671a30), or the down ray from the feet hit something.</summary>
    bool OnOrAboveGround => Grounded || GroundDistance < float.MaxValue;

    /// <summary>
    /// StateLand::vfunc_4 (stateland.cpp:83-92): RayCastFixedDirection from 30 above the feet straight down, length 50, on
    /// the default groups; when it hits an entity other than the hit report's, GetHitReport()-&gt;SetEntity puts it there. So
    /// the landing's material and its water test name the entity under the feet even when the landing move touched only
    /// another controller or the report still held a wall.
    /// </summary>
    void LandRay()
    {
        if (RayHit(GlobalPosition + Vector3.Up * 30f, Vector3.Down, 50f, GroundGroups) is not var (col, shape)) return;
        if (ColliderTags.Of(col, shape).Ground == null) return;   // kRay.m_hitEntity == 0: the report stays
        SetHitEntity(col, shape);
    }

    // ---- GameObjectController: jump and fall integration -------------------------------------------------------------

    /// <param name="frameVel">the velocity the old state's update moves by this frame. The frame runs the state's vfunc_3
    /// in CStateManager::Update (PCBase::vfunc_53, pcbase.cpp:3732; StateWalk's sets m_kVelocity = direction * speed and
    /// moves, statewalk.cpp:205-209) before MyPC::vfunc_53 calls the state's vfunc_8, whose transitions start the jump
    /// (mypc.cpp:2966); GameObjectController::StartJump's m_kVelocity = m_vDir
    /// (gameobjectcontrollerphysxhelpers.cpp:315) is replaced by StateJump::vfunc_3's SetKVelocity (statejump.cpp:206)
    /// before the next move. Our frame takes the transition first, so the jump frame moves by this.</param>
    void StartJump(Vector3 dir, bool hasInput, int sub, Vector3 frameVel = default)
    {
        // the old state's vfunc_5 runs first, then StateJump::vfunc_4: StopJump, then StartJump (statejump.cpp:126-128)
        Enter(MoveState.Jump);
        StopJump();
        // StateJump::vfunc_4: the jump variant, the mount's RunX 0x27 first (statejump.cpp:99-116)
        if (RunX) jumpSub = 0x27;
        else if (sub == 0x25)
        {
            jumpToggle = (jumpToggle + 1) % 2;
            jumpSub = rng.Next(2) != 0 ? (jumpToggle == 0 ? 0x22 : 0x24) : (jumpToggle == 0 ? 0x21 : 0x23);
        }
        else jumpSub = sub == 0 ? 0x21 : sub;              // m_n10 0 becomes 0x21 (statejump.cpp:103-106); StateHold's 0x22 stays
        jumpDir = dir;
        jumpHadInput = hasInput;
        jumpFirstSteer = true;
        jumpSavedSpeed = baseSpeed;
        if (float.IsNaN(fallStartY)) fallStartY = GlobalPosition.Y;   // StateJump::vfunc_4 (statejump.cpp:133): a set start stays
        // GameObjectController::StartJump(h): v0 = sqrt(2 * 2h * -g), apex time = v0 / -g. h is the jump constant times
        // the current jump height stat / 100 as it stands when the jump starts (PCBase::FUN_14166da60, pcbase.cpp:1475)
        float height = MoveConfig.JumpParam * MoveSpeed.JumpRate;
        jumpV0 = Mathf.Sqrt(2f * (2f * height) * -Gravity);
        jumpApex = jumpV0 / -Gravity;
        jumpTime = 0;
        jumpH = 0;
        jumpSkip = 0;
        jumping = true;
        kVel = frameVel;
        StateChangeOut?.Invoke(0, 6, new Vector3(GlobalPosition.X, -GlobalPosition.Z, GlobalPosition.Y));   // StateJump::vfunc_4 (statejump.cpp:134: SendStateChange(0, 6) with the position)
    }

    /// <summary>StateSkill's m_bMoved (stateskill.h:166): written only by a skill frame that reaches FUN_1417edc20's move
    /// (stateskill.cpp:2859-2873) and by the constructor (:321, false); the state is made once per PC (pc.cpp:682), so a
    /// magicControl frame (:2854) and the frames between casts keep the last written value.</summary>
    bool skillMoved;

    /// <summary>The frame's controller move (PCBase::vfunc_68); <paramref name="skillMove"/> is the own cast's motion
    /// (<see cref="SkillMotionMove"/>), added to the sweep, and <paramref name="exclude"/> the groups the move leaves out
    /// (vfunc_68's nFlags: the skill motion's ignoreCollisionGroups, <see cref="SkillIgnoreGroups"/>). A moveType 2 / 3 skill's
    /// second call (stateskill.cpp:2866-2874) is <see cref="IntegrateStep"/> with inputPass; this three-argument form stays
    /// the one the headless checks bind by reflection.</summary>
    void Integrate(float dt, Vector3 skillMove, uint exclude = 0) => IntegrateStep(dt, skillMove, exclude, inputPass: false);

    /// <summary><see cref="Integrate"/>'s body; <paramref name="inputPass"/> is a moveType 2 / 3 skill's second vfunc_68
    /// (stateskill.cpp:2866-2874): bNoVelocity 0 whatever the motion's type, so it runs its own controller step (gravity,
    /// jump clock, drift in the air) and force push, and its bMoved joins the first's (m_bMoved |=, :2873).</summary>
    void IntegrateStep(float dt, Vector3 skillMove, uint exclude, bool inputPass)
    {
        var v = new Vector3(kVel.X, 0, kVel.Z);
        if (State is MoveState.Idle or MoveState.Land or MoveState.Dead or MoveState.Hit or MoveState.FallDamage or MoveState.WaitingSelect) v = Vector3.Zero;
        // PCBase::vfunc_68 (pcbase.cpp:1771-1775, 1780-1793): the force zone's move comes first; a rising zone sets
        // bNoVelocity, which skips the controller's own step (FUN_1412407f0) whole: no gravity, and the jump clock
        // (m_fJumpTime / m_fJumpHeight) and the lift's (m_fLiftTime / m_fLiftHeight, its falling switch) stand still. The fall
        // time is a timer (GetFallTime) and runs on. The push is in field units here, as the body moves; the client's 0.01 is
        // its PhysX scale.
        // In the jump and fall states (and a cast in the air) the horizontal move is that step's drift: StateJump and StateFall
        // set m_kVelocity and pass a ZERO move (statejump.cpp:205-208, statefall.cpp:150-159), so under a rising zone they
        // drift nothing; StateWalk's move is its own (statewalk.cpp:207-211) and stays.
        // the skill state (StateSkill::FUN_1417edc20, stateskill.cpp:2854-2865): vfunc_68 clears the controller step's x / y in
        // state 0x10 unless the body is jumping (pcbase.cpp:1783-1788; IsJumping holds from StartJump to the landing's
        // StopJump), so a cast in the air keeps the jump's drift and one on the ground or in a fall moves by its motion only;
        // the motion controller's vfunc_6 (m_nType, motioncontroller.cpp:168-171: 1 for CArcMotionController, 0 for the others)
        // is bNoVelocity, so an arc motion skips the controller step whole (no drift, gravity or jump clock); with
        // magicControl (m_n10 0x3c, :2854) the state calls no vfunc_68 at all.
        // So a magicControl frame returns here: no force push (FUN_141bc8420 is inside vfunc_68, pcbase.cpp:1773), no
        // controller step, no ride carry (the ride's m_posAE8 baseline stays where the last vfunc_68 left it, :1797-1817, so
        // the first frame after the cast catches the whole lift move up), and m_bMoved keeps its last value.
        // a moveType 2 / 3 skill's second vfunc_68 (:2866-2874, inputPass) runs the controller step a second time, as the client's
        bool skillCast = SkillSequencePlaying();
        // A frame of the running hit pause (feature 0xca, :2848-2853) returns before the move the same way: the body stays where it
        // is, also in the air, while the fall time, a timer, runs on
        if (skillCast && SkillPauseHoldsMotion)
        {
            Velocity = Vector3.Zero;
            if (fallTimerRunning) airTime += dt;
            return;
        }
        if (skillCast && skillMotion.NoMove) { Velocity = Vector3.Zero; return; }
        // a push after the last frame's state (Push.Tick, a controller move without a time of its own) took the body off its
        // ground and started the fall timer (:287-288): it has run for this frame by now
        if (!inputPass && fallTimerRunning && airTime == 0f) airTime = dt;
        if (skillCast && !jumping) { v.X = 0; v.Z = 0; }
        bool skillNoVelocity = skillCast && !inputPass && skillMotion.NoVelocity;
        var push = ForcePush(dt, out bool lifted, out bool pushed);
        // :1778-1780: on the ground (IsOnGround: Down, not jumping, not on a lift), the fall timer at 0, no collider change
        // this world update (FUN_141bc9a80), an entity in the hit report and no move of its own: the step is skipped, so a
        // body standing still makes no controller move at all and its flags stay as they were. It sets the same bNoVelocity
        // the skill state passes in (an arc motion, above), so either skips the step.
        bool changed = SceneChange.Read();
        bool still = !lifted && Grounded && !jumping && !lift.Active && airTime == 0f && !changed && hitOwner != 0
                     && v == Vector3.Zero && skillMove == Vector3.Zero;
        // StateGlide passes bNoVelocity (stateglide.cpp:311): its move only, no controller step
        if (skillNoVelocity || State == MoveState.Glide && !skillCast) v = Vector3.Zero;
        else if (still) { }
        else if (lifted)
        {
            if (State is MoveState.Fall or MoveState.Jump || skillCast) { v.X = 0; v.Z = 0; }
        }
        else if (!jumping && lift.Active) v.Y = LiftStep(dt) / dt;   // FUN_1412407f0's lift branch: the step only
        else if (jumping)
        {
            jumpTime += dt;
            float t = JumpCurveTime;
            float h = jumpV0 * t + 0.5f * Gravity * t * t;
            v.Y = (h - jumpH) / dt;
            jumpH = h;
        }
        else
        {
            // FUN_1412407f0: dz = g * fallTime * dt + g dt^2 / 2
            v.Y = Gravity * airTime + 0.5f * Gravity * dt;
            // and m_kVelocity * dt only when bMove = vfunc_99(0) && the state's move is ZERO (pcbase.cpp:1782): StateFall
            // moves by ZERO (statefall.cpp:158-159), so it drifts only after 100 ms of falling, more than 0.3 m above the
            // ground and not touching down (pcbase.cpp:2544-2556). StopJump's timer reset holds a warp's first frames.
            if (State == MoveState.Fall && !InAirFor(MoveConfig.IdleFallDelay)) { v.X = 0; v.Z = 0; }
        }
        var frameVelocity = skillMove == Vector3.Zero ? v : v + skillMove / dt;
        Velocity = inputPass ? Velocity + frameVelocity : frameVelocity;

        // GameObjectController::Move: the controller's up / side / down move by the frame's displacement
        var delta = v * dt + skillMove + push;
        // bMoved compares the end position with the one vfunc_68 started from (kOldPos, pcbase.cpp:1765, 1863), so the
        // ride's upward set (below) counts as a move
        var before = GlobalPosition;
        delta += Carry(ref pushed);
        // ours, not the client's (Settings.GroundSnap, "stick to stairs and slopes"): a walk on the ground that goes on down
        // stairs or a slope keeps its feet on them (NxController.SnapDown) instead of leaving the ground on most frames, so
        // the next frame's jump finds the ground. Only a walk that stood on the ground and moves along it by its own speed
        // takes it: no jump, lift, force zone, ride carry, skill move, mount or knockback push, and only the frame's first
        // move. A drop deeper than the step offset (the height a walk steps up) falls as before.
        snapDown = Settings.GroundSnap && Grounded && State == MoveState.Walk && Mount == null && !Push.Running
                   && !jumping && !lift.Active && !lifted && !pushed
                   && !skillCast && skillMove == Vector3.Zero && (v.X != 0 || v.Z != 0) && delta.Y <= 0;
        // :1822: the controller moves only when the frame's move is not ZERO; a still frame keeps the last move's flags
        float airBefore = airTime;
        if (!inputPass) skillFallHeld = false;
        var firstHit = delta == Vector3.Zero ? nxHit : MoveStep(delta, dt, exclude);
        snapDown = false;
        // the fall time is a timer (GetFallTime): both calls of a moveType 2 / 3 frame read the same time, so the first does not
        // advance it and the second advances it once (a landing in either still resets it). A second call that does not move
        // (:1822, a rising zone's zero push with no key held) still lets the frame's time run, as the timer does
        if (skillCast && !inputPass && skillInputMoves && airTime > airBefore) { airTime = airBefore; skillFallHeld = true; }
        if (inputPass)
        {
            if (skillFallHeld && delta == Vector3.Zero && fallTimerRunning) airTime += dt;
            skillFallHeld = false;
        }
        // StateSkill's m_bMoved = the motion controller's vfunc_5 | vfunc_68's bMoved (stateskill.cpp:2859-2865, pcbase.cpp:1863)
        if (skillCast) skillMoved = (inputPass ? skillMoved : skillMotionMoved) || GlobalPosition != before;
        // vfunc_68: a zone (or the ride's carry) that acted, on a frame that moves, calls vfunc_110 (pcbase.cpp:1772-1775,
        // 1820-1823) of the body that moved: on a mount that is the ridee's own move, Ridee::vfunc_110's m_bDF8 (ridee.cpp:633)
        if (pushed && delta != Vector3.Zero)
        {
            if (Mount != null) ridePushed = true;
            else syncPushed = true;
        }

        // m_unk_c68 is taken from the first move's flags, before the world box's slide (pcbase.cpp:1835-1840 vs 1844-1862);
        // FUN_1412412b0: a jump counts from its apex on, though that frame's own step may still go up, a fall while it falls
        wallHit = (firstHit & NxController.Hit.Sides) != 0 && (firstHit & NxController.Hit.Down) == 0
                  && (jumping ? JumpCurveTime >= jumpApex - 1e-5f : v.Y < 0);
        if ((nxHit & NxController.Hit.Up) != 0 && jumping && JumpCurveTime < jumpApex && !nx.UpHitController)
        {
            // the controller stays under the ceiling until the jump curve comes back down (the client's StateJump has no
            // ceiling case). Ours, option, off by default: the curve skips to its apex, so the fall starts on the next frame
            // instead of the body pressing on the ceiling for the rest of the rise; the apex is not raised and the clock
            // the ladder grab and landing read runs on unchanged
            if (Settings.CeilingBump)
            {
                jumpSkip = jumpApex - jumpTime;
                jumpH = 0.5f * jumpV0 * jumpApex;                                    // h(apex) = v0^2 / (2|g|) = v0 * apex / 2
            }
        }
    }

    /// <summary>
    /// PCBase::vfunc_68's ride (pcbase.cpp:1797-1817): when the hit report's entity is a field marker's
    /// (WorldService::FindMarkerByEntity) and the same one as last frame, its Position property's change since then carries
    /// the body: a change that is not upward joins the frame's move (in field units here; the client's 0.01 is its PhysX
    /// scale), an upward one puts the body there at once (vfunc_19, no sweep). Any change sets bPushed. The report keeps its
    /// entity until another shape is touched (ClearHit clears m_bHit only, gameobjectcontrollerhitreport.cpp:140), so a body
    /// that jumped off still follows the platform it last touched, as the client's does.
    /// A marker with a point velocity under the body is rebuilt there first (:1804-1805, CBreakableObject::UpdateTimeScale,
    /// breakableobject.cpp:645-653): its box made again at m_ptPos once per game time. Update already put the box there
    /// (setGlobalPosition, breakableobject.cpp:435-444), as FieldBreakables moves this one at once, so the rebuild moves nothing.
    /// The rebuild also turns the box to the marker's present rotation z (rotZ, :690), but a moving marker turns only by 180
    /// degrees about z (move mode 2's way back, :411, :419), which leaves a box centred on its pose as it was: nothing to port.
    /// </summary>
    Vector3 Carry(ref bool pushed)
    {
        // m_unk_af4 = FUN_1408a13d0(the entity's Position), :1801; a marker's Position is where it is now
        if (hitBreakable != null && Platforms?.Find(hitBreakable) is { } marker) standCell = ShapeTag.CellOf(marker.Position.X, marker.Position.Y, marker.Position.Z);
        else if (hitCell != ShapeTag.NoCell) standCell = hitCell;
        if (carry.Step(Platforms, hitBreakable, out var d)) pushed = true;
        var g = new Vector3((float)d.X, (float)d.Z, (float)-d.Y);   // field (x, y, z) to Godot (x, z, -y)
        if (!Ms2.Ui.PlatformCarry.SetsAtOnce(d)) return g;
        GlobalPosition += g;
        return Vector3.Zero;
    }

    /// <summary>The field's region skill objects, the force zones WorldService::FUN_141bc8420 reads first; null without them.</summary>
    public Ms2.Formats.World.RegionSkillObjects ForceRegions;
    /// <summary>The npc force zones FUN_141bc8420 reads next (npcs in the skill state with their cast's push cylinder), filled
    /// each frame by the live field's npcs (NpcLayer.ForceSources).</summary>
    public readonly List<Ms2.Formats.World.ForceZone.Source> ForceNpcs = new();

    /// <summary>WorldService::FUN_141bc8420 for the own player: the frame's push in Godot axes (Y up), zero without a zone.
    /// <paramref name="lifted"/> is vfunc_68's bNoVelocity set by a rising zone; <paramref name="pushed"/> is the routine's
    /// result (bPushed), true for a zone that acted even with a zero move (held at a lift's top, at the outer radius).
    /// Read once by each vfunc_68 of a state, so the states with such a move take it: Integrate's and the wall climb
    /// (<see cref="ClimbMove"/>). The ladder and the rope (vfunc_19 puts the body at its place, stateladder.cpp:559,
    /// statemanager.cpp:1278-1340), being held, a grab's target, the furniture, a couple's emotion and the revival make no such
    /// move and are not pushed.</summary>
    Vector3 ForcePush(float dt, out bool lifted, out bool pushed)
    {
        lifted = pushed = false;
        if ((ForceRegions == null || ForceRegions.Objects.Count == 0) && ForceNpcs.Count == 0) return Vector3.Zero;
        var g = GlobalPosition;
        pushed = Ms2.Formats.World.ForceZone.Step(new System.Numerics.Vector3(g.X, -g.Z, g.Y), DeadFlag, dt, ForceRegions, ForceNpcs, out var f, out lifted);
        if (!pushed) return Vector3.Zero;
        return new Vector3(f.X, f.Z, -f.Y);
    }

    /// <summary>
    /// PCBase::vfunc_68 (@0x14166e100, pcbase.cpp:1820-1866): the controller's move, then the world box. Feet left outside
    /// the box's x or y sides, or above its top, take the frame's move back on those axes (WorldService::FUN_141bd36f0
    /// @0x141bd36f0, worldservice_1.cpp:7072-7083: there is no test against the floor, and the up/down part is dropped while
    /// the move goes down) with one more controller move. A mount moves the same body, as the client's Ridee is a PCBase.
    /// Both moves leave out <paramref name="exclude"/> (nFlags, :1820 and :1853).
    /// nFlags also takes the buffs' groups (GetIgnoreCollisionGroups, AdditionalCliList, :1771); no effect of either data set
    /// names one (AdditionalControlFieldSweepTests.NoEffectTakesACollisionGroupOutOfTheMove).
    /// </summary>
    NxController.Hit MoveStep(Vector3 delta, float dt = 0, uint exclude = 0)
    {
        ControllerMove(delta, dt, exclude);
        var first = nxHit;
        var p = GlobalPosition;                                                     // field axes: x, -z, y
        float fx = p.X, fy = -p.Z, fz = p.Y;
        var mask = Vector3.Zero;
        if (fx < BoundsMin.X || !(fx <= BoundsMax.X)) mask.X = 1;
        if (fy < BoundsMin.Y || !(fy <= BoundsMax.Y)) mask.Z = 1;
        if (!(fz <= BoundsMax.Z)) mask.Y = 1;
        if (mask.Y != 0 && delta.Y < 0) mask.Y = 0;
        if (mask == Vector3.Zero) return first;
        var slide = -delta * mask;
        if (slide != Vector3.Zero) ControllerMove(slide, 0, exclude);
        return first;
    }

    /// <summary>
    /// GameObjectController::Move (@0x14123ff80, gameobjectcontrollerphysxhelpers.cpp:213-292): the controller's move by
    /// <paramref name="delta"/> without the ignored groups, then what it does with the result. A move that only hit
    /// something above, or only landed and touched another controller, leaves group 4 (the npcs) out of the next moves;
    /// a landing stops the jump and the fall timer unless that ignore is on (or the body stands against a controller),
    /// and the ignore ends on a landing clear of every shape. So a body landing on an npc keeps its fall and drops through
    /// it the next frame. The climb's moves (vfunc_68 with no gravity) pass <paramref name="dt"/> 0: they do not advance
    /// the fall time.
    /// </summary>
    /// <param name="exclude">Move's nExcludeGroups (:220): groups left out of this move only.</param>
    void ControllerMove(Vector3 delta, float dt = 0, uint exclude = 0)
    {
        moveShapeHit = false;                                                       // m_hitReport.ClearHit()
        nxHit = nx.Move(delta, exclude);
        if (snapDown)
        {
            snapDown = false;                                                       // the first move only, not the world box's slide
            if ((nxHit & NxController.Hit.Down) == 0 && nx.SnapDown(MoveConfig.StepOffset, FloorBelowFeet(MoveConfig.StepOffset), exclude))
                nxHit |= NxController.Hit.Down;
        }
        bool other = nx.HitController;
        if (nxHit == NxController.Hit.Up) nx.IgnoreGroups = MoveConfig.ControllerHitIgnore;                    // :231
        if (nxHit == NxController.Hit.Down && other) nx.IgnoreGroups = MoveConfig.ControllerHitIgnore;         // :233
        bool stop = false;
        if ((nxHit & NxController.Hit.Down) != 0)
        {
            bool onController = false;
            if ((nxHit & NxController.Hit.Sides) != 0 && other)
            {
                onController = true;                                                // :239-247
                if (moveShapeHit) stop = true;
            }
            if (nx.IgnoreGroups != 0 && !other)
            {
                if (nx.Overlaps()) stop = true;                                     // :249-276
                else nx.IgnoreGroups = 0;
            }
            if (nx.IgnoreGroups == 0 && !onController) stop = true;                 // :278-283
        }
        else fallTimerRunning = true;                                               // :287-288, StartInfinite if not running
        if (stop)
        {
            // StopJump (@0x141240730): the jump ends, m_kVelocity and the fall timer are cleared (StateJump then goes to StateLand)
            kVel = Vector3.Zero;
            airTime = 0;
            fallTimerRunning = false;
            if (lift.Falling) EndLift();                                            // :245-246, 269-270, 281-282
            // (the climb's moves leave the jump and the state to the climb states)
            if (dt > 0 && jumping && jumpTime > dt)
            {
                jumping = false;
                if (State == MoveState.Jump) Enter(MoveState.Land);                 // StateJump::vfunc_3: vfunc_59(4); a hit in the air stays the hit
            }
        }
        else if (fallTimerRunning) airTime += dt;
    }

    static readonly float SnapSlope = Mathf.Cos(Mathf.DegToRad(MoveConfig.SlopeLimitDeg));

    /// <summary>Ours (the ground snap's gate): the height of the floor straight under the feet' centre, when it is no steeper
    /// than the slope limit and within reach of a step down from the lowest edge the round bottom can still touch
    /// (<paramref name="maxDrop"/> plus the radius below the feet); NaN for none. <see cref="NxController.SnapDown"/> takes
    /// the body down only when that floor is no more than <paramref name="maxDrop"/> under the edge it lands on, so stairs
    /// whose treads are shorter than the capsule's radius keep it on them while a walk off a deeper ledge falls as before.</summary>
    float FloorBelowFeet(float maxDrop) =>
        Ray(GlobalPosition + Vector3.Up, Vector3.Down, maxDrop + MoveConfig.Radius + 1f + MoveConfig.SkinWidth, GroundGroups) is var (p, n) && n.Y >= SnapSlope
            ? p.Y : float.NaN;

    /// <summary>PCBase::SendFallDamage (pcbase.cpp:4350-4373), once on the ground: the height from the fall start to the
    /// landing, skipped on water or when not above 0; the start is cleared either way.</summary>
    void SendFallDamage()
    {
        if (float.IsNaN(fallStartY)) return;
        float h = fallStartY - GlobalPosition.Y;
        fallStartY = float.NaN;
        if (OnWater || h <= 0) return;
        LastFallHeight = h;
        FallDamageHeight?.Invoke(h);
    }

    void TurnTowardTargetYaw(float dt)
    {
        if (TurnsTowardTargetYaw != null && !TurnsTowardTargetYaw()) return;
        float diff = Mathf.Wrap(targetYawDeg - yawDeg, -180f, 180f);
        float step = MoveConfig.TurnSpeedDeg * dt;
        // PCBase::TurnTowardTargetYaw (@0x14166d630, pcbase.cpp:1390-1416) steps vfunc_20's z toward m_f934 and gives it to
        // vfunc_21 (the fixed Z rotation in place of it); a facing already at the target yaw returns before vfunc_21
        if (diff != 0f) yawDeg = FixRotZ(Mathf.Abs(diff) <= step ? targetYawDeg : yawDeg + Mathf.Sign(diff) * step);
        if (nodeTurn) (Mount?.Visual ?? Visual).Quaternion = nodeTurnRotation;    // HoldPlace's x / y angles
        else (Mount?.Visual ?? Visual).Rotation = new Vector3(0, Mathf.DegToRad(yawDeg), 0);
    }

    // ---- StateLadder ---------------------------------------------------------------------------------------------------

    /// <summary>StateFall::vfunc_9's side (statefall.cpp:201-203): 2 (the take down) when m_pos98's y is nearly -1 (the back
    /// key, with or without a side key: the direction is not normalized; IsNearlyEqual 1e-6), else 3 (the take from the air).</summary>
    int FallTouchSide => Mathf.Abs(moveDir.Y + 1f) < 1e-6f ? 2 : 3;

    bool TryLadder(int side)
    {
        // PC::FUN_141659b80 (pc.cpp:3170-3171) finds no ladder or rope in cube mode; a dead body takes none: the take's
        // vfunc_59(StateLadder) is refused by PC::vfunc_124 (pc.cpp:1189-1205), so nothing here may move or turn it first
        if (DeadFlag || Mount != null || Craft.InCubeMode) return false;
        var l = Climbs.Find(GlobalPosition, side);
        if (l == null) return false;
        Enter(MoveState.Ladder);
        jumping = false;
        kVel = Vector3.Zero;
        Velocity = Vector3.Zero;
        ladder = l;
        // face the ladder: rotation z + 180
        var faceDir = Climbables.Direction(l.YawDeg + 180f);
        yawDeg = FixRotZ(targetYawDeg = Mathf.RadToDeg(Mathf.Atan2(faceDir.X, faceDir.Z)));   // vfunc_21 (stateladder.cpp:178)
        var basePos = l.Position - faceDir * l.Extrude;
        basePos.Y = RungHeight(l);
        var pos = GlobalPosition;
        var mid = new Vector3(basePos.X, pos.Y, basePos.Z);
        upFlip = downFlip = false;
        stepRunning = false;
        if (side == 1) { lsub = Ladder.TakeUp; Lerp(pos, pos, basePos, MoveConfig.LadderTakeUpTime, false); }
        else if (side == 2) { lsub = Ladder.TakeDown; Lerp(pos, mid, basePos, MoveConfig.LadderTakeDownTime, true); }
        else { lsub = Ladder.TakeAir; Lerp(pos, pos, basePos, MoveConfig.LadderTakeAirTime, false); }
        return true;
    }

    /// <summary>StateLadder::FUN_1417d9880: the rung 56 or 131 above the ladder base nearest the hands (feet + 90), less 5.</summary>
    float RungHeight(Climbables.Climb l)
    {
        float above = GlobalPosition.Y + 90f;
        float near = Mathf.Abs(above - l.Position.Y + 56f), far = Mathf.Abs(above - l.Position.Y + 131f);
        return (near < far ? l.Position.Y + 56f : l.Position.Y + 131f) - 5f;
    }

    void Lerp(Vector3 a, Vector3 b, Vector3 c, float dur, bool three)
    {
        la = a; lb = b; lc = c; lt = 0; ldur = dur; lthree = three;
    }

    Vector3 LerpAt(float r)
    {
        if (!lthree) return la + (lc - la) * r;
        return r <= 0.5f ? la + (lb - la) * (r * 2f) : lb + (lc - lb) * ((r - 0.5f) * 2f);
    }

    float endedT;   // how long the playing sequence has been over

    /// <summary>EndOfSequence reaching the state: two of the original's frames after our player has stopped, one for the sequence that
    /// started a frame after it was asked for and one for the end that is seen in the frame after it (<see cref="MoveConfig.LadderCycleGap"/>).
    /// Asked on every frame of a state that waits for its sequence.</summary>
    bool SequenceEnded(float dt)
    {
        if (Anim.IsPlaying()) { endedT = 0; return false; }
        bool ended = endedT >= MoveConfig.LadderCycleGap - 1e-4f;
        endedT = ended ? 0 : endedT + dt;
        return ended;
    }

    /// <summary>
    /// StateLadder::UpdateClimb (@0x1417d8c00, stateladder.cpp:370-386), read on every update whatever the sub state: the
    /// ladder's Climbable flag (0x4df0c0de), which a rope / ladder trigger event can clear mid-climb (world/FieldTriggers).
    /// With it off, a ground hit below the feet (CPhysXHelper::GetGroundDistance cast there and then, length 0 = unlimited,
    /// not the cached PCBase::vfunc_93 value, which stays 0 from the ground the pc left; not FLT_MAX) sets sub 0x32 (:380-385),
    /// which FUN_1417d9240 (:480-484) turns into the fall state (vfunc_59(5)); without a hit the climb moves nothing and finds
    /// no top or base.
    /// </summary>
    bool LadderOff => ladder != null && !ladder.Usable;

    void LadderUpdate(Vector2 rawInput, bool jumpPressed, float dt)
    {
        if (jumpPressed)
        {
            // StateLadder::vfunc_8 (stateladder.cpp:253-262): jump off with the live key direction (GetMoveDirection, no
            // diagonal hold), cleared (m_pos98 too) when only the up key is down (FUN_1416749c0, neither side key, up down), as
            // the rope's and the climb's jump off (state.cpp:1097-1099). The jump is then one without input:
            // StateJump::FUN_1417d6620 takes no ladder from a held up key while it rises
            var d = WorldDir(rawInput);
            if (rawInput.X == 0 && rawInput.Y > 0) d = Vector3.Zero;
            moveDir = d == Vector3.Zero ? Vector3.Zero : MoveInputDir(rawInput);
            StartJump(d, d != Vector3.Zero, 0x21);
            return;
        }
        if (LadderOff && RayDown(GlobalPosition, 0f, GroundGroups) != null) { Enter(MoveState.Fall); return; }
        var pos = GlobalPosition;
        switch (lsub)
        {
            case Ladder.TakeUp or Ladder.TakeDown or Ladder.TakeAir or Ladder.UpLand:
            {
                lt += dt;
                float r = Mathf.Min(lt / ldur, 1f);
                GlobalPosition = LerpAt(r);
                if (r >= 1f)
                {
                    if (lsub == Ladder.UpLand) { Enter(MoveState.Idle); return; }
                    lsub = Ladder.Idle;
                }
                return;
            }
            case Ladder.DownLand:
                if (SequenceEnded(dt)) Enter(MoveState.Idle);
                return;
        }

        // the step's 200 ms are over: with its key held the cycle plays to its end (EndOfSequence, stateladder.cpp:321-343), then
        // the other hand's starts; released or turned round, the state is idle at once (vfunc_3, stateladder.cpp:226-239)
        float over = 0;
        if (lsub is Ladder.Up or Ladder.Down && !stepRunning && stepBegan)
        {
            if (lsub == Ladder.Up ? rawInput.Y <= 0 : rawInput.Y >= 0) lsub = Ladder.Idle;
            else if (cycleT >= cycleLen - 1e-4f)
            {
                if (lsub == Ladder.Up) upFlip = !upFlip; else downFlip = !downFlip;
                lsub = Ladder.Idle;
                over = Mathf.Min(cycleT - cycleLen, dt);
            }
        }
        // StateLadder::vfunc_3: a climb cycle per up / down key; 75 units over 200 ms from the sequence's "begin" key. The idle
        // comes in through a blend first (0.1 s), which NiActorManager::Update plays to its end before the next sequence starts
        // (NiActorManager.cpp:452-775): the hands rest that long after the take and after a step let go
        if (lsub == Ladder.Idle)
        {
            if (blendHold >= 0) return;
            if (rawInput.Y > 0)
            {
                // vfunc_3 sets 0x2b (stateladder.cpp:236-237) and UpdateClimb puts 0x2a back in the same update when the top
                // holds the pc (:404-405, :419), so vfunc_9 plays the idle (0xc), never a climb cycle. With the Climbable flag
                // off UpdateClimb never reaches the top (:376-386): 0x2b stands and the climb cycle plays in place
                if (!LadderOff && Climbs.Find(pos, 1, ladder) == null && TopHold(pos, 0, out _) == LadderTop.HoldIdle) return;
                lsub = Ladder.Up; stepRunning = false; stepBegan = false;
            }
            else if (rawInput.Y < 0) { lsub = Ladder.Down; stepRunning = false; stepBegan = false; }
            else return;
            PlayAct(lsub == Ladder.Up ? (upFlip ? Act.LadderLUp : Act.LadderRUp) : (downFlip ? Act.LadderLDown : Act.LadderRDown), restart: true);
            cycleT = over;
            cycleLen = Mathf.Max(blendHold, 0) + (Anim.IsPlaying() ? (float)Anim.CurrentAnimationLength : MoveConfig.LadderStepTime) + MoveConfig.LadderCycleGap;
        }
        cycleT += dt;

        float rate = 1f;
        if (!stepBegan)
        {
            float begin = Anims?.TextKey(CurrentAnim, "begin") ?? -1;
            if (begin < 0 || Anim.CurrentAnimationPosition >= begin)
            {
                stepBegan = stepRunning = true;
                stepT = over;
                stepPrevRatio = 0;
                stepDur = MoveConfig.LadderStepTime / rate;
            }
        }
        float move = 0;
        if (stepRunning)
        {
            stepT += dt;
            float r = Mathf.Min(stepT / stepDur, 1f);
            move = MoveConfig.LadderStep * (r - stepPrevRatio);
            stepPrevRatio = r;
            if (r >= 1f) stepRunning = false;
        }
        if (LadderOff) return;

        if (lsub == Ladder.Up)
        {
            var next = Climbs.Find(pos, 1, ladder);
            if (next == null)
            {
                // the top of the last segment: the climb only goes on into the landing; held anywhere else
                switch (TopHold(pos, move, out var tp))
                {
                    case LadderTop.Land:
                        var p2 = pos + new Vector3(0, move, 0);
                        lsub = Ladder.UpLand;
                        Lerp(p2, new Vector3(p2.X, tp.Y, p2.Z), tp, MoveConfig.LadderLandTime, true);
                        PlayAct(Act.LadderUpLand, restart: true);
                        GlobalPosition = p2;
                        return;
                    case LadderTop.HoldIdle:
                        lsub = Ladder.Idle;
                        return;
                    default:
                        return;
                }
            }
            ladder = next;
            GlobalPosition = pos + new Vector3(0, move, 0);
        }
        else if (lsub == Ladder.Down)
        {
            var next = Climbs.Find(pos, 2, ladder);
            if (next == null)
            {
                // stateladder.cpp:433-463: GetGroundDistance from the feet each frame (length 0 = unlimited, groups 0x389,
                // physxhelper.cpp:475-489). On a hit: the landing when this step reaches the hit, lifted to 1 above it only
                // if the feet are already below; else a fall once the step passes the ladder's base. No hit: the landing
                // only when the feet are at the base (IsNearlyEqual, 1e-6), and the climb goes on otherwise.
                if (RayDown(pos, 0f, GroundGroups) is var (hit, _))
                {
                    if (pos.Y - move <= hit.Y)
                    {
                        lsub = Ladder.DownLand;
                        if (pos.Y < hit.Y) GlobalPosition = new Vector3(pos.X, hit.Y + 1f, pos.Z);
                        PlayAct(Act.LadderDownLand, restart: true);
                        return;
                    }
                    if (pos.Y - move <= ladder.Position.Y) { Enter(MoveState.Fall); return; }
                }
                else if (Mathf.Abs(pos.Y - ladder.Position.Y) < 1e-6f)
                {
                    lsub = Ladder.DownLand;
                    PlayAct(Act.LadderDownLand, restart: true);
                    return;
                }
            }
            else ladder = next;
            GlobalPosition = pos - new Vector3(0, move, 0);
        }

    }

    // StateLadder::FUN_1417d99e0 (stateladder.cpp:580-597) casts on m_groups 0x201: groups 0 and 9
    const uint TopGroups = 0x201;
    readonly RayQuery topRay = RayQuery.CastRay(TopGroups);
    const uint CapsuleOverlapGroups = 0x389;

    /// <summary>What the top of the last segment does with the up key held (StateLadder::UpdateClimb, stateladder.cpp:389-423).</summary>
    enum LadderTop { HoldClimbing, HoldIdle, Land }

    /// <summary>
    /// StateLadder::UpdateClimb with the up key and no next segment (stateladder.cpp:389-423): FUN_1417d99e0 casts down from 75
    /// ahead of the feet and 500 above them. No hit: UpdateClimb returns 0 (:398-399), the sub stays 0x2b and nothing moves
    /// (the climb cycle plays in place). A hit, 5 above it, more than 150 from the feet after this step, or the
    /// capsule overlapping there (:404-405, :419): sub 0x2a, and FUN_1417d9240 moves nothing for it (:557-558). Else the landing
    /// (0x2d, :414-416). The step is never applied without the landing, so the pc cannot climb past the last segment.
    /// </summary>
    LadderTop TopHold(Vector3 pos, float move, out Vector3 landAt)
    {
        landAt = default;
        if (TopPoint(pos) is not Vector3 tp) return LadderTop.HoldClimbing;
        tp.Y += 5f;
        landAt = tp;
        var p2 = pos + new Vector3(0, move, 0);
        if ((p2 - tp).Length() > MoveConfig.LadderTopReach || Overlaps(tp)) return LadderTop.HoldIdle;
        return LadderTop.Land;
    }

    /// <summary>FUN_1417d99e0 (stateladder.cpp:580-597): m_maxDist 0, which CPhysXHelper::CastRay reads as FLT_MAX
    /// (physxhelper.cpp:200-201), so the ray has no length limit.</summary>
    Vector3? TopPoint(Vector3 feet)
    {
        var from = feet + Forward * MoveConfig.LadderTopProbe + new Vector3(0, 500, 0);
        return topRay.NearestDown(GetWorld3D().DirectSpaceState, from, 0f, GetRid(), TopGroups)?.Position;
    }

    bool Overlaps(Vector3 feet)
    {
        // GameObjectController::IsCapsuleOverlapping (gameobjectcontrollerphysxhelpers.cpp:538-558) is
        // checkOverlapCapsule(capsule, NX_ALL_SHAPES, 0x389), which has no sides: groups 0, 3, 7, 8 and 9, so neither an
        // npc capsule (group 4) nor a group 10/11 mesh stops it
        var t = new Transform3D(Basis.Identity, feet + new Vector3(0, 2, 0));
        return nx.OverlapsAt(t, CapsuleOverlapGroups);
    }

    /// <summary>CPhysXHelper::CheckCapsuleOverlap (@0x14168a770, physxhelper.cpp:529-556): PC capsule at feet (center
    /// feet + 52.5, no +2 offset) against 0x289 (groups 0, 3, 7 and 9, water group 8 excluded).</summary>
    bool CheckCapsuleOverlap(Vector3 feet) =>
        nx.OverlapsAt(new Transform3D(Basis.Identity, feet), MoveConfig.CheckCapsuleOverlapGroups);

    // ---- animation -----------------------------------------------------------------------------------------------------

    string interactAnim;
    SequencePass interactPass;
    bool interactLoop;

    /// <summary>A non-loop interact motion played to its end (the state's EndOfSequence): StateReact 0x9e returns to idle
    /// on it (statereact.cpp:263-275).</summary>
    public event System.Action InteractAnimEnded;

    /// <summary>
    /// StateInteraction::FUN_1417d25e0 / vfunc_4: plays a gather/use motion from the body's sequences. <paramref name="loop"/>
    /// false ends the state at the sequence's first EndOfSequence (0x8b / 0x8c, whose EndOfSequence leaves the state): a
    /// clamped kf's end, a looping kf's first pass (<see cref="SequencePass"/>). True is a casting-bar state's
    /// motion (0x8a, StateInteractionNpc, StateRecall, StateSummon, StateHomeConvenient, StateReact 0x9f): the kf's own cycle,
    /// and a clamped one holds its last key too, because those states' EndOfSequence does nothing while the bar runs
    /// (stateinteractdata.cpp:412-426); it holds until <see cref="StopInteractAnim"/> or the move state leaves idle.
    /// </summary>
    public void StartInteractAnim(string animName, bool loop)
    {
        if (string.IsNullOrEmpty(animName) || Anims == null || Anim == null)
        {
            if (!loop) InteractAnimEnded?.Invoke();
            return;
        }
        if (loop) { PlayStateAnimation(animName, holdsAtEnd: true); return; }
        string key = Anims.Sequence(animName);
        if (key == null)
        {
            InteractAnimEnded?.Invoke();
            return;
        }
        interactAnim = key;
        interactLoop = false;
        PlaySequence(key, 1f, restart: true);
        interactPass.Start();
    }

    /// <summary>
    /// A state's PlayAnimation(name, 1.0f, false, false) (PCBase::PlayAnimation @0x14166dd20, CAnimationManager::PlayAnimation,
    /// <see cref="Ms2.Ui.SequenceResolve"/>): the body's sequence with the weapon prefix first, else the bare name, played with
    /// its kf's own cycle. A looped one holds until the state plays another (<see cref="StopInteractAnim"/>) or the move state
    /// leaves idle. Null when the body lacks the name.
    /// </summary>
    public (string Key, bool Holds)? PlayStateAnimation(string name, bool holdsAtEnd = false)
    {
        if (Anims == null || Anim == null) return null;
        string seq = Ms2.Ui.SequenceResolve.Resolve(name, WeaponPrefix, n => Anims.Sequence(n) != null);
        string key = seq == null ? null : Anims.Sequence(seq);
        if (key == null) return null;
        bool holds = holdsAtEnd || !Anims.Kf.TryGetValue(key, out var kf) || Ms2.Ui.SequenceResolve.Holds(kf.Cycle);
        interactAnim = key;
        interactLoop = holds;
        PlaySequence(key, 1f, restart: true);
        return (key, holds);
    }

    public void StopInteractAnim()
    {
        interactAnim = null;
        interactLoop = false;
    }

    void UpdateAnimation()
    {
        if (Mount != null) { RideAnimation(); return; }
        if (Anims == null) return;
        if (StateSequenceHolds) return;   // a server-set state's own sequence (PlayerServerState)
        if (interactAnim != null)
        {
            if (State != MoveState.Idle || (!interactLoop && interactPass.Ended(Anim)))
            {
                bool ended = State == MoveState.Idle;
                interactAnim = null;
                interactLoop = false;
                if (ended) InteractAnimEnded?.Invoke();
            }
            else return;
        }
        switch (State)
        {
            case MoveState.Idle:
                if (IdleHeldAnimation()) break;   // the bore subs 2-5 and the equip poses (PlayerIdle)
                // StateIdle::PlayStandAnimation (@0x1417ce6f0, stateidle.cpp:518-531): BATTLE_IDLE (Attack_Idle_A) while
                // in battle stance on land, IDLE (Idle_A) otherwise
                // StateIdle::vfunc_9 (stateidle.cpp:320-334): on land, cube mode 1 takes substate 9 (UGC_CRAFT_IDLE,
                // FUN_1417ced70) and a held lift substate 8 (CRAFT_IDLE, FUN_1417ceca0), before the battle stance
                bool idlePlayed = PlayAct(OnWater ? Act.WaterIdle : Craft.CubeMode1 ? Act.UgcCraftIdle : Craft.HoldsLift ? Act.CraftIdle
                    : InBattle ? Act.BattleIdle : Act.Idle);
                swimActPlayed = idlePlayed && OnWater;
                break;
            case MoveState.Walk:
            {
                // StateWalk::vfunc_9 + PC::vfunc_115: walk or run sequence and its rate by vfunc_95, played again when vfunc_96
                // changed since the enter or the last gait (bChanged, statewalk.cpp:356-370)
                float scaleRate = Ms2.Net.Replay.RemotePcStates.ScaleRate(BuffScaleA8, 1f);   // vfunc_97
                float rate = ActionAnims.GaitRate(RatedSpeed(baseSpeed), MoveConfig.RunSpeed, MoveConfig.WalkSpeed, scaleRate, out bool run);
                // bChanged tests vfunc_96 and vfunc_97 (statewalk.cpp:356)
                bool rateChanged = MoveSpeed.PcRate != walkSpeedRate || scaleRate != walkScaleRate;
                // statewalk.cpp:344-353: in cube mode with the carried model, CRAFT_RUN / CRAFT_WALK
                if (PlayAct(Craft.Carries ? (run ? Act.CraftRun : Act.CraftWalk) : run ? Act.Run : Act.Walk, speed: rate, restart: rateChanged))
                {
                    walkSpeedRate = MoveSpeed.PcRate;
                    walkScaleRate = scaleRate;
                }
                break;
            }
            case MoveState.Crawl:
                CrawlAnimation();   // StateCrawl::vfunc_9's sequences (PlayerCrawl)
                break;
            case MoveState.Swim:
                // StateSwim::vfunc_9 (stateswim.cpp:255-257): the rate vfunc_10(vfunc_95, swim speed, walk speed), taken when
                // the sequence starts; vfunc_115 with nFlag 0 multiplies it by vfunc_97, the scale rate (pc.cpp:4354)
                swimActPlayed = PlayAct(Act.WaterSwim, speed: ActionAnims.GaitRate(RatedSpeed(baseSpeed), MoveConfig.SwimSpeed, MoveConfig.WalkSpeed,
                    Ms2.Net.Replay.RemotePcStates.ScaleRate(BuffScaleA8, 1f), out _));
                break;
            case MoveState.Jump:
            {
                // StateJump::vfunc_9: up while rising, down after the apex, the fall loop after 12/|g| s + apex
                bool special = jumpSub is 0x22 or 0x24;
                if (airTime >= MoveConfig.JumpFallAnimDelay + Mathf.Round(jumpApex * 1000f) / 1000f) PlayAct(Act.JumpFall);
                // statejump.cpp:290-298: in cube mode with the carried model, CRAFT_JUMP_UP while rising, else CRAFT_JUMP_DOWN
                else if (Craft.Carries) PlayAct(JumpCurveTime < jumpApex ? Act.CraftJumpUp : Act.CraftJumpDown);
                else if (JumpCurveTime < jumpApex) PlayAct(special && Anims.Has(Act.SpecialJumpUp) ? Act.SpecialJumpUp : Act.JumpUp);
                else PlayAct(special && Anims.Has(Act.SpecialJumpDown) ? Act.SpecialJumpDown : Act.JumpDown);
                break;
            }
            case MoveState.Fall:
                PlayAct(Act.JumpFall, setNameFirst: true);   // StateFall::vfunc_4 (statefall.cpp:93-130): the set name + JUMP_FALL first; StateJump's fall loop does not read it
                break;
            case MoveState.Land:
                if (stateTime < 0.05f) PlayAct(LandAct, restart: CurrentAnim != Anims.Name(LandAct, WeaponPrefix));
                break;
            case MoveState.Ladder:
                switch (lsub)
                {
                    // StateLadder::vfunc_9 at 0x2a (stateladder.cpp:271-274): the idle, and both hands start over. A held key
                    // never shows Idle here: the next cycle starts in the same update (:223-239)
                    case Ladder.Idle: PlayAct(Act.LadderIdle); upFlip = downFlip = false; break;
                    case Ladder.TakeUp: PlayAct(Act.LadderUpTake); break;
                    case Ladder.TakeDown: PlayAct(Act.LadderDownTake); break;
                }
                break;
            case MoveState.Rope:
                RopeAnimation();
                break;
            case MoveState.Climb:
                ClimbAnimation();
                break;
            case MoveState.SwimDash:
                SwimDashAnimation();
                break;
            case MoveState.Glide:
                GlideAnimation();
                break;
            case MoveState.Dash:
                DashAnimation();
                break;
            case MoveState.Hold:
                HoldAnimation();
                break;
            case MoveState.Grab:
                GrabAnimation();
                break;
        }
    }

    /// <summary>StateLand::vfunc_9 (stateland.cpp:137-147): CRAFT_JUMP_LAND in cube mode with the carried model, else JUMP_LAND.</summary>
    Act LandAct => Craft.Carries ? Act.CraftJumpLand : Act.JumpLand;

    /// <summary>Plays the action's sequence; true when it started (CAnimationManager::PlayAnimation's result: false for the
    /// sequence already playing, animationmanager.cpp:238-290).</summary>
    bool PlayAct(Act a, float speed = 1f, bool restart = false, bool setNameFirst = false)
    {
        if (SkillSequencePlaying()) return false;   // the own cast's motion plays to its end (PlayerSkill)
        // setNameFirst: the fall states' set name + action name, then the weapon prefix on it (ActionAnims.NameWithSet)
        var name = setNameFirst ? Anims?.NameWithSet(a, WeaponPrefix, SetName) : Anims?.Name(a, WeaponPrefix);
        if (name == null || (name == CurrentAnim && !restart)) return false;   // HasAnimation(string) makes a StringName per call: ask only on a change
        if (!Anim.HasAnimation(name)) return false;
        PlaySequence(name, speed, restart);
        return true;
    }

    // a BLEND transition's destination stays on its first frame until the blend ends: the time left, and the rate it then plays at
    float blendHold = -1, blendHoldSpeed = 1;

    /// <summary>
    /// Changes the body's sequence the way NiActorManager does when the target animation changes: it takes the KFM's
    /// transition from the current sequence to the new one (NiKFMTool::GetTransition, NiActorManager.cpp:624). A row with no
    /// transition of its own uses the file's DEFAULT_NONSYNC one (NiKFMTool::ReadBinary, NiKFMTool.cpp:1459-1466), BLEND 0.1
    /// in female.kfm and male.kfm; the jump's up to down and down to land rows are BLEND 0.00001, a cut.
    /// A BLEND with no blend pairs starts at once (NiActorManager.cpp:673-724, BlendFromSequence over the duration).
    /// NiControllerSequence::StartBlend (NiControllerSequence.cpp:1096-1117) activates the destination as a transition that
    /// holds its start frame (TRANSDEST, m_bHoldDestFrame) while the source plays on and eases out. When the blend ends the
    /// destination starts from that frame (NiControllerSequence.cpp:389-406). A CROSSFADE plays both. The same sequence
    /// again with restart, and the first sequence, start with no blend. <paramref name="forced"/> is PlayAnimation's bForce
    /// (NiActorManager::SetTargetAnimation's Reset, exe 0x1409a20a0): no transition, the sequence starts at once.
    /// </summary>
    public void PlaySequence(string name, float speed, bool restart, bool forced = false)
    {
        var tr = Ms2.Formats.Model.SequenceStart.Cuts(CurrentAnim, name, forced) ? null : Anims?.Transition(CurrentAnim, name) ?? Anims?.DefaultTransition;
        blendHold = -1;
        if (tr == null) Anim.Play(name, 0, speed);
        else if (tr.Type == Ms2.Formats.Model.KfmFile.TransitionType.Blend)
        {
            Anim.Play(name, tr.Duration, 0);
            blendHold = tr.Duration; blendHoldSpeed = speed;
        }
        else Anim.Play(name, tr.Duration, speed);
        if (restart) Anim.Seek(0, true);
        if (restart || name != CurrentAnim) FaceKeysRestart();
        CurrentAnim = name;
        FollowEquipment(name, speed);
    }

    /// <summary>The skill motion's weaponSequenceName while the own cast's sequence starts (PC::FUN_141658d20, pc.cpp:1779-1797:
    /// read in the skill state, whose body sequence is the motion's), "" otherwise.</summary>
    string followWeaponSequence = "";
    readonly Net.EquipFollow equipFollow = new();

    /// <summary>The worn kfm models follow the body's sequence (<see cref="Net.EquipFollow"/>).</summary>
    void FollowEquipment(string key, float speed)
    {
        equipFollow.Follow(Anim, Anims, key, speed, followWeaponSequence, WeaponPrefix);
        AskedSequence = equipFollow.Asked;
    }

    /// <summary>The end of a BLEND: the held destination starts from its first frame at its rate.</summary>
    void TickBlendHold(float dt)
    {
        if (blendHold < 0) return;
        blendHold -= dt;
        if (blendHold > 0) return;
        blendHold = -1;
        Anim.Play(CurrentAnim, 0, blendHoldSpeed);
        Anim.Seek(0, true);
    }
}
