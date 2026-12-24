using System.Numerics;
using Ms2.Net.Packets;

namespace Ms2.Net.Replay;

/// <summary>
/// The body side of a remote PC that its state machine drives (PCBase / GameObjectController, MS2 axes, game units: 1 =
/// 1 cm; the client's PhysX speeds are metres per second, x100 here).
/// </summary>
public interface IRemotePc : ISkillMotionOwner
{
    /// <summary>vfunc_18 / vfunc_19: the feet position.</summary>
    new Vector3 Position { get; set; }
    /// <summary>vfunc_20().z / vfunc_21: the body's Z rotation in degrees; setting it turns the body upright by that yaw
    /// (the x and y angles 0).</summary>
    float RotationZ { get; set; }
    /// <summary>GameObject::vfunc_21 (@0x14123c1f0, gameobject.cpp:417-426) with all three angles of m_pos34 (degrees, MS2
    /// axes, the node rotation's ToEulerAnglesXYZ times -57.2957764): the body takes the rotation
    /// <see cref="RemotePcStates.FromEulerXYZ"/> of the angles over -57.2957764, and <see cref="RotationZ"/> the z
    /// angle. The default keeps the z angle only.</summary>
    void SetRotation(Vector3 angles) => RotationZ = angles.Z;
    /// <summary>FUN_141671a30: the controller stands on something (its last move touched down).</summary>
    bool OnGround { get; }
    /// <summary>FUN_141675ed0: the entity in the controller's hit report is water (kind 8).</summary>
    bool OnWater { get; }
    /// <summary>GameObjectController::IsRising / GetJumpApexTime (s) / GetFallTime (ms); vfunc_99 and IsJumping are
    /// <see cref="ISkillMotionOwner"/>'s.</summary>
    bool Rising { get; }
    float JumpApexTime { get; }
    int FallTimeMs { get; }
    /// <summary>GameObjectController::StopJump and StartJump(height, direction, speed).</summary>
    void StopJump();
    /// <summary>GameObjectControllerHitReport::FUN_140cfaf30 (@0x140cfaf30, gameobjectcontrollerhitreport.cpp:88-92: the
    /// touched entity and the hit flag cleared) then GameObjectController::ClearCollisionFlags (the last move's collision
    /// flags): until the next move the body touches nothing, so it is not on the ground.</summary>
    void ClearHits();
    void StartJump(float height, Vector3 dir, float speed);
    /// <summary>The running jump's and fall's clocks go back by <paramref name="s"/> seconds (at most to their start), so the
    /// next move takes that time again (<see cref="RemotePcStates.Sparse"/>'s records). Not the client's: its records are never
    /// taken to be old.</summary>
    void RewindAir(float s) { }
    /// <summary>GameObjectController::SetKVelocity (units/s).</summary>
    void SetVelocity(Vector3 v);
    /// <summary>PCBase::vfunc_68's controller part (pcbase.cpp:1763-1862): gravity, the move and the world box, by
    /// <paramref name="move"/> (units) over <paramref name="dt"/> seconds; the turn toward the target yaw is
    /// <see cref="RemotePcStates"/>'s. <paramref name="keepDrift"/> keeps the velocity's horizontal part
    /// (<see cref="RemotePcStates.KeepsDrift"/>); <paramref name="noVelocity"/> skips the velocity step
    /// (FUN_1412407f0) for the move alone (bNoVelocity, an arc skill motion); the groups of <paramref name="exclude"/>
    /// (nFlags, :1820 and :1853) are left out of the controller's moves.</summary>
    void Move(Vector3 move, float dt, bool keepDrift, bool noVelocity, uint exclude);
    /// <summary>StateLand::vfunc_4 (stateland.cpp:83-93): the ray from 30 above the feet, 50 down, puts a hit entity in the
    /// hit report, then vfunc_93(true) refreshes the stored ground material.</summary>
    void LandRefresh();
    /// <summary>vfunc_93(true) (PCBase, pcbase.cpp:2458-2483): the stored ground material (m_str958) from the hit report's
    /// entity. PC::vfunc_53 calls it every 200 ms (pc.cpp:4441-4445); vfunc_93(false) leaves it.</summary>
    void RefreshGround();
    /// <summary>CGroundEffectDataManager::PlayEffects(this, action) after its gates (<see cref="GroundEffectGate"/>).</summary>
    void PlayEffects(string action);
    /// <summary>FUN_14166de90(action, current): the current sequence is the action's.</summary>
    bool IsAction(int action);
    /// <summary>HasAnimSequence(vfunc_123(action)): the body has the action's sequence.</summary>
    bool HasAction(int action);
    /// <summary>PlayAnimation(vfunc_123(action), rate, restart): false when the body has no such sequence.
    /// <paramref name="setNameFirst"/>: the fall state's name, the worn set's name + the action's name tried before the weapon
    /// prefix (StateFall::vfunc_4, statefall.cpp:93-130).</summary>
    bool PlayAction(int action, float rate, bool restart, bool setNameFirst = false);
    /// <summary>The sequence playing is the worn set's name + the action's name, which a set-name-first
    /// <see cref="PlayAction"/> found, and not the action's name under vfunc_60's prefix: FUN_14166de90
    /// (pcbase.cpp:3515-3534) matches only the action's names with that prefix (FUN_141679270; the weapon prefix while the
    /// weapons are held, else the set name), so then its end is not the action's end.</summary>
    bool PlayingSetSequence => false;
    /// <summary>PC::vfunc_115 through StateWalk::vfunc_10 (statewalk.cpp:387-390): the gait rate of
    /// <paramref name="speed"/> and whether it is the run (m_n48).</summary>
    float Gait(float speed, float run, float walk, out bool isRun);
    /// <summary>FUN_141671920's speeds (m_unk_180): y walk, z run, w swim (units/s).</summary>
    float WalkSpeed { get; }
    float RunSpeed { get; }
    float SwimSpeed { get; }
    /// <summary>Client::Constants SwimDashSpeed (+0x56a8, constantsblocks.cpp:982; table/constants.xml), units/s.</summary>
    float SwimDashSpeed => 640f;
    /// <summary>StateSwim::FUN_1417fb370 (stateswim.cpp:304-310): a ridee that runs on water (Ridee::FUN_1417075e0), which
    /// swims at its row's run speed (sub 0x84); false for a PC.</summary>
    bool WaterRunner { get; }
    /// <summary>The row's run speed m_unk_180.m_z (ridee.cpp:431) without GetRunSpeed's ability rate: sub 0x84 swims at it
    /// (stateswim.cpp:147-153); a PC's is its run speed.</summary>
    float RowRunSpeed { get; }
    /// <summary>Ridee::GetRideSpeed (@0x1417070a0, ridee.cpp:1014-1025): the row's runXSpeed times 1 + the rider's
    /// GetAbilityRate (0xae when the row's runSpeed nearly equals its runXSpeed, else 0xa5), in units/s: a ridee's walk sub
    /// 0x17 speed (statewalk.cpp:124-149, 178-203). A PC's is its run speed.</summary>
    float RunXSpeed { get; }
    /// <summary>PCBase::vfunc_96 (@0x141671680, pcbase.cpp:2269-2275): move-speed stat rate (CalcMsiR, 1 at base).</summary>
    float MoveSpeedRate { get; }
    /// <summary>PCBase::vfunc_97 (@0x141671720, pcbase.cpp:2504-2519): scale animation rate (m_fScaleA8 / m_fScaleAC, 1 when equal).</summary>
    float ScaleAnimRate { get; }
    /// <summary>PCBase::m_f938: read by FUN_1416713c0 (@0x1416713c0, pcbase.cpp:2037-2041) and set by FUN_141670d80
    /// (@0x141670d80, pcbase.cpp:1995-1999); starts at 1f (pcbase.cpp:787) and is updated by State::vfunc_10.</summary>
    float AnimSpeed { get; set; }
    /// <summary>GameObjectController::GetGravity(true) (units/s^2, negative).</summary>
    float Gravity { get; }
    /// <summary>FUN_14166da60: the jump height (units).</summary>
    float JumpHeight { get; }
    /// <summary>The constant StateFall / StateJump scale the air velocity by (Client::Constants, statefall.cpp:155,
    /// statejump.cpp:205).</summary>
    float AirSpeedScale { get; }
    /// <summary>PCBase::GetTurnSpeed (degrees/s).</summary>
    float TurnSpeed { get; }
    /// <summary>vfunc_65 (m_unk_160): the battle stance.</summary>
    bool BattleStance { get; }
    /// <summary>IsInCubeMode() and the cube craft's HasGuide2 (a carried model is built): the craft sequences of
    /// StateWalk (statewalk.cpp:344-353), StateJump (statejump.cpp:294-299) and StateLand (stateland.cpp:138-143).</summary>
    bool CarriesGuide2 { get; }
    /// <summary>What StateHold reads of the held actor: WorldService::FUN_141bd1200(<paramref name="id"/>) and, on it,
    /// FUN_1416757c0(<paramref name="node"/>) (the node by name in its model).</summary>
    HoldTarget FindHoldTarget(int id, string node);
    /// <summary>What StateGrabTarget::vfunc_3 (@0x141024680, statedatagrabtarget.cpp:118-144) reads of the grabber:
    /// WorldService::FUN_141bd1200(<paramref name="id"/>), its IsDead, its buffs' FUN_1409709b0 (m_motion.m_nStun,
    /// <see cref="HoldTarget.Stunned"/>) and PCBase::FUN_1416758a0(<paramref name="node"/>) (pcbase.cpp:3006: the node by
    /// name in m_unk_bb8, the grab nodes "Head00".."Hold_Point29" of FUN_141675980, pcbase.cpp:3075-3121).</summary>
    HoldTarget FindGrabTarget(int id, string node);
    /// <summary>PlayAnimation(name, rate, false, false): a sequence by its name; nothing when the sequence is playing or the
    /// body has no such sequence (false).</summary>
    bool PlaySequence(string name, float rate);
    /// <summary>PCBase::PlayAnimation(name, rate, false, false) through CAnimationManager::PlayAnimation
    /// (animationmanager.cpp:248-265): the weapon prefix (PC::vfunc_60) in front of <paramref name="name"/> when the body
    /// has that sequence, else the name; nothing when it is playing already (false when the body has neither).</summary>
    bool PlayNamed(string name, float rate) => PlaySequence(name, rate);
    /// <summary>FUN_14166dc50 compared with <paramref name="name"/>: the sequence playing is the one
    /// <see cref="PlayNamed"/> plays for the name.</summary>
    bool IsNamed(string name) => false;
    /// <summary>FUN_14166de90(<paramref name="action"/>, current) for a sequence played by name too: the sequence playing
    /// is one of the action's names under the vfunc_60 prefix (pcbase.cpp:3515-3534).</summary>
    bool SequenceOfAction(int action) => IsAction(action);
    /// <summary>The time (s, unscaled) of the text key <paramref name="key"/> in the sequence playing, -1 without one.</summary>
    float PlayingKeyTime(string key) => -1f;
    /// <summary>PC::GetGender (pc.cpp): 0 male, 1 female.</summary>
    int Gender => 0;
    /// <summary>SetTargetAnimation(seq, speed, true) (a forced restart: NiActorManager::Reset first), Update and
    /// SetOffset: the cast's sequence again from <paramref name="time"/> (s); the next frame throws its text keys from 0
    /// to the new time.</summary>
    void SeekCast(float time);
    /// <summary>The cast sequence's length (s, NiSequenceData::GetDuration), -1 without a sequence: what FUN_141b6fe90 gives
    /// for a key the sequence lacks (FUN_141b6fee0, util.cpp:806-807); see <see cref="RemotePcStates.CastKeyOrLength"/>.</summary>
    float CastLength => -1f;
    /// <summary>GetPushControl()-&gt;m_pos18 != ZERO (FUN_1417dc4c0, statemanager.cpp:600): a push moves the PC, so a record
    /// does not correct its position.</summary>
    bool Pushed { get; }
    /// <summary>WorldService::FindMarkerByName (worldservice_1.cpp:4321-4327): the field marker of that name and its position
    /// (GetPtPos); false when the field has none.</summary>
    bool FindMarker(string name, out Vector3 position) { position = default; return false; }
    /// <summary>PCBase::FUN_141678290 (pcbase.cpp:3453-3457): the marker becomes the body's (m_unk_ae0) at
    /// <paramref name="position"/> (m_posAE8), so the body's own carry takes the marker's move from there.</summary>
    void AnchorMarker(string name, Vector3 position) { }
    /// <summary>PCBase::vfunc_68's turn gate (pcbase.cpp:1864-1869): false while the viewer's camera is in the local
    /// target mode (CameraMgr::IsLocalTargetMode) and this body is not its target, or the mode keeps its target still
    /// (FUN_140aed3e0); see <see cref="RemotePcStates.CameraLetsTurn"/>.</summary>
    bool CameraLetsTurn => true;
    /// <summary>PC::IsInCubeMode (@0x1416595d0, pc.cpp:1845): m_nCubeModeFFC, which PC::vfunc_135 (pc.cpp:3068-3082) sets for
    /// any pc from OnSetCraftMode (scenestategame.cpp:7827-7844) and OnAddUser (:11189-11192).</summary>
    bool InCubeMode => false;
    /// <summary>PC::GetSwimGem (pc.cpp:3015-3025) with its data: the worn swim gem's "kf" (CGemSwimData m_strKf), null
    /// without a swim gem.</summary>
    string SwimKf => null;
    /// <summary>GameObjectController::IsCapsuleOverlapping(<paramref name="feet"/>, extent.y * 0.5) (StateRope::vfunc_3 and MoveAlongRope,
    /// statemanager.cpp:1297, :1512): the body's capsule at the feet position would overlap the world.</summary>
    bool CapsuleOverlapsAt(Vector3 feet) => false;
    /// <summary>PCBase::FUN_14166e0a0 (pcbase.cpp:1875-1878): m_spAnimMgr-&gt;StopAnimation, the sequence held where it is, so
    /// the next play of it starts it from 0.</summary>
    void StopAnimation() { }
    /// <summary>PlayAnimation(FUN_141679170(<paramref name="action"/>, <paramref name="index"/>), rate, false, false): the
    /// action's <paramref name="index"/>-th sequence name played by name (<see cref="PlayNamed"/>); nothing (false) past the
    /// list's end or when the body lacks it.</summary>
    bool PlayActionEntry(int action, int index, float rate) => false;
    /// <summary>PCBase::FUN_14166f8f0(0, 1): the face goes to its rest face.</summary>
    void RestFace() { }
    /// <summary>CPhysXHelper::CastRay straight down from <paramref name="from"/> with no length limit (m_maxDist 0) on
    /// <paramref name="groups"/>, the PC left out (StateLadder::FUN_1417d99e0, stateladder.cpp:580-597): the hit point,
    /// null for none.</summary>
    Vector3? CastDown(Vector3 from, uint groups) => null;
    /// <summary>Client::Constants climbSpeedV and climbSpeedH (StateClimb::vfunc_4, state.cpp:1034-1035), units per second.</summary>
    float ClimbSpeedV => 300f;
    float ClimbSpeedH => 100f;
    /// <summary>PC::FUN_14165b500(1) (pc.cpp:3839-3880) from <paramref name="feet"/> facing <paramref name="rotZ"/>: a cube
    /// wall 58 around the hands with room for the body; the feet 28 off it and the Z rotation facing it, else null.</summary>
    (Vector3 Feet, float RotZ)? ClimbWallAhead(Vector3 feet, float rotZ) => null;
    /// <summary>StateClimb::IsWallInFront: a wall within 50 ahead of the hands (feet + 90), groups 0x201.</summary>
    bool ClimbWallInFront(Vector3 feet, float rotZ) => false;
    /// <summary>StateClimb::FUN_1417bd030: a cube within 50 ahead from 30 to the <paramref name="left"/> (else right) and 54 up.</summary>
    bool ClimbSideCube(Vector3 feet, float rotZ, bool left) => false;
    /// <summary>StateClimb::HasClimbableWallAhead (with FUN_1417bd420): a cube ahead at +54 with none on it, whose top the
    /// hands reach.</summary>
    bool ClimbableWallAhead(Vector3 feet, float rotZ) => false;
    /// <summary>StateClimb::FUN_1417bda60's top rays: no group-0 wall ahead at +99 (and 5 to either side along x).</summary>
    bool ClimbTopClear(Vector3 feet, float rotZ) => false;
    /// <summary>StateClimb::FUN_1417bd310 (state.cpp:1254-1266): the Z rotation facing a wall within 50 ahead at +54
    /// (SetLookDirection(-normal)), else null.</summary>
    float? ClimbWallFacing(Vector3 feet, float rotZ) => null;
    /// <summary>StateClimb::FUN_1417bd6c0's rays (state.cpp:1305-1316, 1320-1331): 50 from <paramref name="from"/> down (or
    /// <paramref name="up"/>), groups 0x201 (FUN_1417bc010); true when the hit has an entity other than the hit report's and
    /// WorldService::FindMarkerByEntity finds its marker, with that marker's GetPtVelocity z and the hit distance.</summary>
    bool ClimbMarkerRay(Vector3 from, bool up, out float velocityZ, out float dist) { velocityZ = dist = 0f; return false; }
}

/// <summary>The field's ladder (model 0xbadf0a13) and rope (model 0xc13e30c8) entities a climbing state reads, by index.</summary>
public interface IRemoteClimbs
{
    /// <summary>PC::FUN_141659b80 (@0x141659b80, pc.cpp:3168-3214) from <paramref name="feet"/>: kind 2 probes 75 under the feet
    /// with a 70 reach, any other kind <paramref name="height"/> over them with a 50 reach; the entity of the model
    /// (<paramref name="rope"/>: the rope, else the ladder) whose base the probe is within 150 over, usable. -1 for none.</summary>
    int Find(Vector3 feet, int kind, bool rope, float height);
    /// <summary>The entity's position (property 0xfd95ca52).</summary>
    Vector3 Position(int climb);
    /// <summary>The entity's climbable flag (property 0x4df0c0de).</summary>
    bool Usable(int climb);
    /// <summary>The entity's Z rotation in degrees (property 0x68c7c29d).</summary>
    float Yaw(int climb);
    /// <summary>The entity's ExtrudeOffset (property 0xf8b99313).</summary>
    float Extrude(int climb);
}

/// <summary>
/// What the motion controller of a cast reads: the motion's SkillMotionData (movetype m_eMoveType, keyMove m_fAC,
/// movedistance m_fB8, moveangle), the skill's stateAttr moveType (m_nMoveType) and movingInMovekey, magicControl's
/// enable != 0, and the record's m_kStart (the SkillUse / SkillSync packet's direction, MS2 axes).
/// <see cref="IgnoreCollisionGroups"/> is the motion's m_nIgnoreCollisionGroups, the groups StateSkill::FUN_1417edc20
/// (stateskill.cpp:2862-2874) leaves out of both of its controller moves (vfunc_68's nFlags).
/// <see cref="TargetDistance"/> is the record's +0x74 (m_fCooldown / m_fSpeedScale): on the own cast the auto target's distance,
/// which the SkillUse request carries; on another actor's the inbound SkillUse speed (a short / 10, scenestategame.cpp:3339) or
/// SkillSync speed (a float, :3391) that the server sends back. An npc's record carries it as well, but its controller step
/// goes to CNpc::vfunc_68 (@0x141092d20, unit_14108e1e0_npcactorandvibrate.cpp:1050-1053), which moves nothing, so npc casts
/// build no CastMove.
/// </summary>
public readonly record struct CastMove(int MotionMoveType, float KeyMove, float MoveDistance, float MoveAngle,
    int SkillMoveType, bool MovingInMovekey, bool MagicControl, Vector3 Direction, uint IgnoreCollisionGroups = 0,
    float TargetDistance = 0);

/// <summary>The held actor's class as StateHold tests it (GetClassID).</summary>
public enum HoldKind
{
    /// <summary>No actor of the id.</summary>
    None,
    /// <summary>A PC (0x6200003 / 0x6200004): the hold is a seat on its mount.</summary>
    Pc,
    /// <summary>An npc (0x6200028).</summary>
    Npc,
    /// <summary>A ridee (0x6200045).</summary>
    Ridee,
    /// <summary>Any other actor.</summary>
    Other,
}

/// <summary>The held actor and its node (<see cref="IRemotePc.FindHoldTarget"/>).</summary>
public struct HoldTarget
{
    public HoldKind Kind;
    /// <summary>CNpc::GetNpcId of an npc.</summary>
    public int NpcId;
    /// <summary>IsDead.</summary>
    public bool Dead;
    /// <summary>The actor's vfunc_116 (its team): an npc's row friendly (CNpc::vfunc_116), which the hold attack's
    /// PCBase::vfunc_122 compares with the own PC's (StateHold::FUN_1417cce10). 0 for other kinds.</summary>
    public int Team;
    /// <summary>AdditionalCliList::FUN_1409709b0 of the actor's buffs (m_motion.m_nStun, additionalcli_2.cpp:543): read by
    /// <see cref="IRemotePc.FindGrabTarget"/> only.</summary>
    public bool Stunned;
    /// <summary>The actor has the node.</summary>
    public bool HasNode;
    /// <summary>The node's world translation, MS2 axes.</summary>
    public Vector3 NodePosition;
    /// <summary>The node's world rotation as rows 0 of its matrix (m[0][0], m[0][1], m[0][2]), MS2 axes: what
    /// NiMatrix3::ToEulerAnglesXYZ reads for the y and z angles.</summary>
    public Vector3 NodeRow0;
    /// <summary>Rows 1 and 2 of the node's world rotation (m[1][*], m[2][*]), MS2 axes: with <see cref="NodeRow0"/> the
    /// whole rotation the own pc's vfunc_21 takes as Euler angles (the x angle too, statedatagrabtarget.cpp:134-139).</summary>
    public Vector3 NodeRow1, NodeRow2;
    /// <summary>A PC target has a ridee (GetRidee, StateHold::FUN_1417cd060).</summary>
    public bool HasRidee;
    /// <summary>With <see cref="HasRidee"/>: the ridee's feet z (vfunc_18().z), MS2 axes.</summary>
    public float RideeZ;
    /// <summary>A PC target's ridee has the asker's seat: GetRidee, its CRideeData, and GetPassenger(FUN_141676790(the asker's
    /// object id)) all set.</summary>
    public bool HasSeat;
    /// <summary>With <see cref="HasSeat"/> and <see cref="HasNode"/>: Ridee::FUN_1417083a0's position for the asker on the
    /// node with the seat's translation, MS2 axes.</summary>
    public Vector3 SeatPosition;
    /// <summary>With <see cref="HasSeat"/> and <see cref="HasNode"/>: row 0 of the node's world rotation times the seat's
    /// EulerToMatrix(rotation), MS2 axes (what FUN_140a0b1f0 reads for the y and z angles).</summary>
    public Vector3 SeatRow0;
    /// <summary>Rows 1 and 2 of that seat rotation, MS2 axes: with <see cref="SeatRow0"/> the whole rotation the own pc's
    /// vfunc_21(kAngles) takes (ridee.cpp:1276-1291).</summary>
    public Vector3 SeatRow1, SeatRow2;
    /// <summary>With <see cref="HasSeat"/>: the ridee's GetCurStateId, FUN_14166cc80 (its sub), FUN_1416713c0 (its animation
    /// speed) and FUN_141676b70 (m_unk_b80 set, which only the own ridee's UpdateRunEffects sets, so false for a remote
    /// ridee: see RemoteLayer.Ride).</summary>
    public int RideeState, RideeSub;
    public float RideeAnimSpeed;
    public bool RideeSpIdle;
    /// <summary>With <see cref="HasSeat"/>: the seat's rider sequences.</summary>
    public RiderSequences Seat;
}

/// <summary>
/// A remote PC's CStateManager (statemanager.cpp) with the states that move it: the queue of sync records
/// (FUN_1417db2e0, FUN_1417dc230), the record's application (FUN_1417db550, FUN_1417dc4c0, FUN_1417dbd00), ChangeState
/// and, per frame, Update (statemanager.cpp:220-276) running the current state's vfunc_3 (move) and vfunc_9 (animation
/// and the transitions the PC takes by itself: a fall, a landing, the end of the landing). The input states' vfunc_8
/// runs for MyPC only (mypc.cpp:2966), so a remote PC changes state by its records and by its own vfunc_9 tests.
/// Ported states: StateIdle (1), StateWalk (2), StateLand (4), StateFall (5), StateJump (6), StateSwim (0x1b), StateFallDamage (0x1f), and StateSkill
/// (0x10) as far as the queue and the next state go (<see cref="Cast"/>, <see cref="CastSequenceEnded"/>, <see cref="EndSkill"/>), StateHold (0x20, on
/// the held actor's node: <see cref="Hold"/>), StateGrabTarget (0x2b, on the grabber's node: <see cref="Release"/>), and
/// StateEmotion (0xb) and StateEmotionIdle (0xf) on <see cref="Emotion"/>, and StateGlide (0x1e) on <see cref="Glide"/>,
/// StateCrawl (3, state.cpp:1640-1745) and StateDash (0x14, state.cpp:1782-1945): <see cref="CrawlFrame"/>, <see cref="DashMove"/>,
/// StateSwimDash (0x1c, stateswimdash.cpp): <see cref="SwimDashEnter"/>, StateRope (9, statemanager.cpp:1222-1530):
/// <see cref="RopeEnter"/>, StateLadder (8, stateladder.cpp:140-597): <see cref="LadderEnter"/>, StateJumpTo (7,
/// statejumpto.cpp:52-117: without its data it goes to Idle at the first move), StatePush (0x15, statemanager.cpp:869-890:
/// KNOCK_BACK), StateRevival (0x18, statedead.cpp:324-336: REVIVAL, its end to Idle), StateTalk (0x16,
/// statetalk.cpp:101-247: IDLE held, the enchant result effect of subs 0x4a / 0x4b), StateSpawn (0x11, statespawn.cpp:65-135:
/// hidden for the seeded 100-399 ms, then Idle), StateTransform (0x22, statetransform.cpp:54-86: the fitting doll effect
/// and Equip_Change_Mantle_A, its end to Idle), StateSummon (0x26, statesummon.cpp:199-395: the pet-on effect, Object_React_A
/// or Emotion_Pet_A), StateRecall (0x2c, statesummon.cpp:489-531: Object_React_A), StateTreeWatering (0x3e,
/// unit_140ad5280_statetreewateringcontext.cpp:96-226: the record's sequence), StatePvPWinLose (0x28,
/// statepvpwinlose.cpp:37-70: the team's MODEPVP_WIN / MODEPVP_DEAD entry, its end to Idle), StateWaitingSelect (0xe,
/// statewaitingselect.cpp:62-240: the Equip_Change poses, back to the idle pose at their end; sub 0x54's normal attack
/// preview cannot reach another player, see <see cref="WaitingSelectSub"/>), StateReact (0x3d, statereact.cpp:135-190, 276-355: the record's
/// reactor animation, each record entering it again, and a zero move; the cast, its end and the target checks are MyPC's),
/// StateClimb (0x1d, state.cpp:1029-1593: the take, hanging, up, down, sideways, over the top and the landing on the
/// wall rays of <see cref="IRemotePc.ClimbWallAhead"/> and the rest), StateWeddingEmotion (0x47,
/// stateweddingemotiondata.cpp:116-253: the table row's animations in turn or the record's own, looped for the record's
/// duration, then Idle), StateTriggerEmotion (0x35, stateemotionidle.cpp:384-461: a record carries no emotions, so the
/// playing sequence goes on and its end goes to Idle), StateTriggerFollowNpc (0x46, :497-583: the npc's position,
/// rotation and sequence each frame), StateObserver (0x3f, stateobserver.cpp:268-317: the body and its shadow hidden,
/// no move, shown again on the way out), StateNurturing (0x40, statenurturing.cpp:171-308: the sub's sequence, again at
/// each end, no move, the nearest nurturing cube's pet interacting until the state ends), StateTaxiCall (0x25,
/// statetaxicalldata.cpp:167-379: the call sequence, then the call, arrive and leave effects with the body hidden between,
/// no move, Idle at the end; <see cref="TaxiCallEntered"/>), StateInteraction (0x19, stateinteractdata.cpp:244-319: the
/// record's animation or the row's react / success / fail animation, <see cref="InteractAnimation"/>), StateInteractionNpc
/// (0x1a, :576-616: Object_React_A), StateAutoInteraction (0x39, :684-704: Object_React_C and the held item let go),
/// StateCashCall (0x2a, statecashcalldata.cpp:156-480: the call's sequence and effects, <see cref="CashCallEntered"/>),
/// StateHomeConvenient (0x36, statehomeconvenient.cpp:128-346) and StateHomemade (0x37, statehomemade.cpp:151-190). Every
/// state pc.cpp:668-721 registers has its entry here; the parts each one leaves to MyPC (FUN_1417b84b0 / FUN_1417b8560:
/// the bars, requests and notices) are named at its case. A record's StateData (FUN_1417dc9a0 / vfunc_27, read by its
/// vfunc_2) is read for StateHold, StateGrabTarget, StateGlide, StateSwimDash, StateTriggerFollowNpc, the two emotion
/// states and the states above that carry an id or a name in it. A pushed pc is not corrected (m_pushControl,
/// statemanager.cpp:591; <see cref="IRemotePc.Pushed"/>). The marker the sender stood by (m_str88 and m_pos78,
/// statemanager.cpp:610-620) puts the body at the marker plus the offset and anchors its carry there, pushed or not
/// (<see cref="IRemotePc.FindMarker"/>, <see cref="IRemotePc.AnchorMarker"/>). The fixed Z rotation of PCBase::vfunc_21
/// (AdditionalCliList::TryGetFixedZRotation, pcbase.cpp:930-936; the rider's buffs on a ridee, ridee.cpp:575-584) is the
/// body's own rotation setter. The node and seat placements give vfunc_21 all three angles (<see cref="TurnByNode"/>,
/// <see cref="IRemotePc.SetRotation"/>). FUN_141676b70 (m_unk_b80, the ride/stunt idle and walk subs 0xc / 0x17 / 0x27 / 0x87) is 0
/// on every remote pc: only Ridee::UpdateRunEffects sets it (ridee.cpp:717-734), from StateRide::vfunc_8
/// (statemanager.cpp:1108-1116), and State::vfunc_8 runs only from the own MyPC's update (mypc.cpp:2966) and the own ridee
/// (ridee.cpp:712); the PC constructor sets 0 (pcbase.cpp:791). The viewer's camera local-target mode
/// (CameraMgr::IsLocalTargetMode, pcbase.cpp:1864-1869) skips TurnTowardTargetYaw for a pc that is not the mode's
/// target, or is and the mode does not let it move (<see cref="CameraLetsTurn(int, bool, bool)"/>).
/// </summary>
public sealed class RemotePcStates
{
    public const int StateNone = 0, StateIdle = 1, StateWalk = 2, StateLand = 4, StateFall = 5, StateJump = 6,
        StateSkill = 0x10, StateHold = 0x20, StateRide = 0x21, StateSwim = 0x1b, StateDead = 0xc, StateHit = 0xd,
        StateStun = 0x12, StateEmotion = 0xb, StateEmotionIdle = 0xf, StateCoupleEmotion = 0x3a, StateGrabTarget = 0x2b,
        StateFallDamage = 0x1f, StateUseFurniture = 0x29, StatePlayInstrument = 0x2f, StateBanner = 0x3b, StateMicroGameRps = 0x3c, StateFishing = 0x2d, StateMicroGameCoupleDance = 0x45, StateGlide = 0x1e,
        StateCrawl = 3, StateDash = 0x14, StateSwimDash = 0x1c, StateRope = 9, StateLadder = 8, StateJumpTo = 7,
        StatePush = 0x15, StateRevival = 0x18, StateTalk = 0x16,
        StateSpawn = 0x11, StateTransform = 0x22, StateSummon = 0x26, StateRecall = 0x2c, StateTreeWatering = 0x3e,
        StatePvpWinLose = 0x28, StateWaitingSelect = 0xe, StateReact = 0x3d, StateClimb = 0x1d,
        StateWeddingEmotion = 0x47, StateTriggerEmotion = 0x35, StateTriggerFollowNpc = 0x46,
        StateObserver = 0x3f, StateNurturing = 0x40, StateTaxiCall = 0x25,
        StateInteraction = 0x19, StateInteractionNpc = 0x1a, StateCashCall = 0x2a, StateHomeConvenient = 0x36,
        StateHomemade = 0x37, StateAutoInteraction = 0x39;
    /// <summary>StateInteraction's subs (m_n10, stateinteractdata.cpp:256-426): the react, the success and fail results,
    /// and the Auto-Gathering Badge respawn wait (0x8d).</summary>
    public const int SubInteractReact = 0x8a, SubInteractSuccess = 0x8b, SubInteractFail = 0x8c, SubInteractWait = 0x8d;
    /// <summary>StateHomeConvenient's subs (statehomeconvenient.cpp:252, Finish's 0x89).</summary>
    public const int SubHomeCall = 0x88, SubHomeDone = 0x89;
    /// <summary>StateHomemade's subs (statehomemade.cpp:296-305): feed/try (0x8e), harvest (0x8f), the two breed ends
    /// (0x90/0x91), and the Auto-Gathering Badge wait (0x92).</summary>
    public const int SubHomemadeTry = 0x8e, SubHomemadeHarvest = 0x8f, SubHomemadeEndA = 0x90, SubHomemadeEndB = 0x91, SubHomemadeWait = 0x92;
    /// <summary>StateTalk's subs (m_n10, statetalk.cpp:101-247): no talk (another PC's enter), the enchant success and
    /// fail results (SelectDialogueBranch 1 and 2-3).</summary>
    public const int SubTalkNone = 0x49, SubTalkSuccess = 0x4a, SubTalkFail = 0x4b;
    /// <summary>StateSummon's subs (m_n10, statesummon.cpp:199-395): a ridee, a pet.</summary>
    public const int SubSummonRide = 0x82, SubSummonPet = 0x83;
    /// <summary>StateTreeWatering's subs (m_n10, unit_140ad5280_statetreewateringcontext.cpp:96-226): watering, the
    /// watering emotion.</summary>
    public const int SubTreeWater = 0xa0, SubTreeEmotion = 0xa1;
    /// <summary>StatePvPWinLose's subs (m_n10, statepvpwinlose.cpp:46-53): the win, the loss.</summary>
    public const int SubPvpWin = 0x73, SubPvpLose = 0x74;
    /// <summary>StateWaitingSelect's subs (m_n10, statewaitingselect.cpp:66-162): the Equip_Change poses (cap, idle, body,
    /// head, hair, glove, mantle, shoes), the normal attack preview and the battle idle.</summary>
    public const int SubEquipCap = 0x4c, SubEquipIdle = 0x4d, SubEquipShoes = 0x53, SubEquipAttack = 0x54, SubEquipWeapon = 0x55;
    /// <summary>StateRope's subs (m_n10, statemanager.cpp:1222-1530): idle, up, down, the end of a climb cycle, turning,
    /// taking hold, letting go.</summary>
    public const int SubRopeIdle = 0x33, SubRopeUp = 0x34, SubRopeDown = 0x35, SubRopeCycleEnd = 0x36, SubRopeTurn = 0x37,
        SubRopeTake = 0x38, SubRopeLetGo = 0x39;
    /// <summary>StateLadder's subs (m_n10, stateladder.cpp:140-597): holding on, up, down, landing at the top, landing at
    /// the bottom, the takes from below, from the top and from the air, letting go.</summary>
    public const int SubLadderIdle = 0x2a, SubLadderUp = 0x2b, SubLadderDown = 0x2c, SubLadderUpLand = 0x2d,
        SubLadderDownLand = 0x2e, SubLadderTakeUp = 0x2f, SubLadderTakeDown = 0x30, SubLadderTakeAir = 0x31,
        SubLadderLetGo = 0x32;
    /// <summary>StateClimb's subs (m_n10, state.cpp:1029-1593): hanging, up (straight, left, right), down (straight, left,
    /// right), left, right, over the top, the takes from below and from the top, landing at the bottom.</summary>
    public const int SubClimbHang = 0x56, SubClimbUp = 0x57, SubClimbUpLeft = 0x58, SubClimbUpRight = 0x59,
        SubClimbDown = 0x5a, SubClimbDownLeft = 0x5b, SubClimbDownRight = 0x5c, SubClimbLeft = 0x5d, SubClimbRight = 0x5e,
        SubClimbOverTop = 0x5f, SubClimbTakeUp = 0x60, SubClimbTakeDown = 0x61, SubClimbDownLand = 0x62;
    /// <summary>StateFishing sub-states (statefishingdata.cpp:205,314,370,406,410).</summary>
    public const int SubFishingStart = 0x75, SubFishingIdle = 0x76, SubFishingBore = 0x77, SubFishingReelIn = 0x78, SubFishingEnd = 0x79;
    /// <summary>StateBanner::vfunc_2's subs (@0x140b7eff0): 0x97 shows the banner, 0x98 takes it down.</summary>
    public const int SubBannerShow = 0x97, SubBannerHide = 0x98;

    /// <summary>StateFishing's rod item id (StateFishingData::vfunc_2 @0x140dda390, statefishingdata.cpp:174-178: m_nRod from m_str70).</summary>
    public int FishingRodId { get; private set; }
    int pendingFishingRod;
    /// <summary>StateFishing::vfunc_4 / vfunc_5 (@0x140dda570 / @0x140dda770): equip and unequip rod on remote PC.</summary>
    public Action<int> FishingEntered;
    public Action FishingLeft;

    /// <summary>
    /// OnStateFishingData (scenestategame.cpp:8510-8520) on a remote pc: vfunc_59(state, new StateFishingData(rod), sub), so the
    /// fishing state's vfunc_4 reads <paramref name="rodItemId"/> (StateFishingData m_str70) as a StateSync's would.
    /// </summary>
    public void EnterFishingFromPacket(int state, int sub, int rodItemId)
    {
        FlushHeld();                             // the held records came before this packet (playout)
        if (state == StateFishing) pendingFishingRod = rodItemId;
        ChangeState(state, sub, force: true);
    }

    /// <summary>The last StateMicroGameRps record's StateSyncObjectMicroGameRps fields (<see cref="RpsSyncTail"/>: the
    /// partner's object id, the card, the mode and the action), raw; kept until the next such record.</summary>
    public byte[] RpsTail
    {
        get => rpsTail;
        private set { rpsTail = value; rpsRead = RpsSyncTail.TryRead(value, out rps); }
    }
    byte[] rpsTail = Array.Empty<byte>();
    // RpsTail's fields, read once when a record sets it (the frame and the record checks read these, not the bytes)
    RpsSyncTail rps;
    bool rpsRead;
    /// <summary>GetRpsResult (statemicrogame.cpp): -1 unless the PC is in StateMicroGameRps, else its played card
    /// (GetPlayedCard @0x140b871c0, m_n1c).</summary>
    public int RpsCard => Cur == StateMicroGameRps && rpsRead ? rps.Card : -1;

    /// <summary>The last StateMicroGameCoupleDance record's StateSyncObjectMicroGameCoupleDance fields
    /// (<see cref="CoupleDanceSyncTail"/>: partner, good flag, action name), raw; kept until the next such record.</summary>
    public byte[] CoupleDanceTail
    {
        get => coupleDanceTail;
        private set { coupleDanceTail = value; coupleDanceRead = CoupleDanceSyncTail.TryRead(value, out coupleDance); }
    }
    byte[] coupleDanceTail = Array.Empty<byte>();
    CoupleDanceSyncTail coupleDance;
    bool coupleDanceRead;
    /// <summary>StateMicroGameCoupleDance::GetPartnerActorId (@0x140b894c0): partner actor id while in 0x45, else 0.</summary>
    public int CoupleDancePartner => Cur == StateMicroGameCoupleDance && coupleDanceRead ? coupleDance.Partner : 0;
    /// <summary>A field PC's position by object id (GetRpsPC's lookup of m_n18), null when it is not in the field.</summary>
    public Func<int, Vector3?> ActorPosition;

    /// <summary>The last StateCoupleEmotion record's emotion (m_n64) and its raw StateSyncObjectCoupleEmotion fields
    /// (Ms2.Ui's CoupleEmotionState.ReadTail reads them); kept until the next such record.</summary>
    public int CoupleEmotion { get; private set; }
    public byte[] CoupleTail { get; private set; } = Array.Empty<byte>();
    /// <summary>The couple state's m_nAni: the body's (<see cref="CoupleAniOf"/>) while it plays one, else the record
    /// tail's u8 after the two ids; -1 without either.</summary>
    public int CoupleAni => CoupleAniOf?.Invoke() is int a and >= 0 ? a : CoupleTail.Length > 8 ? CoupleTail[8] : -1;
    /// <summary>The game's StateCoupleEmotion body (statecoupleemotion.cpp, which needs the path nif): vfunc_4 at the entry,
    /// vfunc_5 at the exit, vfunc_3 and vfunc_9 each frame (with the frame's seconds), and its m_nAni (-1 for none).</summary>
    public Action CoupleEntered, CoupleLeft;
    public Action<float> CoupleFrame;
    public Func<int> CoupleAniOf;

    /// <summary>The last StatePlayInstrument (0x2f) record's instrument item id (StatePlayInstrumentData::vfunc_2 m_n64,
    /// stateplayinstrumentdata.cpp:193-197) and lifecycle callbacks (vfunc_4 enter, vfunc_2 sub change, vfunc_5 leave, frame).</summary>
    public int PlayInstrumentItemId { get; private set; }
    /// <summary>The last StatePlayInstrument record's instrument id on GMS2 (<see cref="SyncRecord.InstrumentId"/>: that client's
    /// state data carries the instrument row id, not the item), 0 on KMS.</summary>
    public int PlayInstrumentId { get; private set; }
    public Action<int, int> PlayInstrumentEntered;
    public Action<int> PlayInstrumentSubChanged;
    public Action PlayInstrumentLeft;
    public Action<float> PlayInstrumentFrame;

    /// <summary>
    /// PCBase::FUN_1416700b0 (@0x1416700b0, pcbase.cpp:2285) as StateBanner (statebannerdata.cpp, state 0x3b) calls it: the
    /// banner type to show over the PC (UIBanner), 0 to take it down. Entering (vfunc_4 @0x140b7f080) gives the record's
    /// banner id, sub 0x97 gives it again and 0x98 gives 0 (vfunc_2 @0x140b7eff0, on a changed sub only), leaving (vfunc_5
    /// @0x140b7f150) gives 0.
    /// </summary>
    public Action<int> BannerChanged;
    /// <summary>StateUseFurniture (0x29, stateusefurnituredata.cpp:167, 318): fired on enter with the furniture key and on exit.</summary>
    public Action<string> FurnitureEntered;
    public Action FurnitureLeft;
    /// <summary>StateUseFurniture::vfunc_3 (@0x141283340, stateusefurnituredata.cpp:207-284), each frame after the record's
    /// correction: the pose on the cube's bone, or StateIdle once the cube is gone (:278-283).</summary>
    public Action FurnitureFrame;
    /// <summary>StateUseFurnitureData::m_strKey (GetFurnitureKey @0x141284620).</summary>
    public string FurnitureKey { get; private set; } = "";
    string pendingFurnitureKey = "";
    /// <summary>StateBanner's m_spBannerData->m_nBanner (GetBannerId @0x140b7f3b0) and m_n10.</summary>
    public int BannerId { get; private set; }
    int bannerSub;
    long observed;
    /// <summary>The character this player watches in the observer state, 0 in any other state.</summary>
    public long ObservedCharacterId => Cur == StateObserver ? observed : 0;

    int pendingBanner;                     // the next entry's StateBannerData m_nBanner

    /// <summary>StateBannerData::vfunc_2 (@0x140b7ef00): m_nBanner = atoi of the record's animation string (m_str70).</summary>
    public static int ParseBannerId(string animation)
    {
        if (string.IsNullOrEmpty(animation)) return 0;
        int i = 0, sign = 1, v = 0;
        while (i < animation.Length && animation[i] is ' ' or '\t' or '\n' or '\v' or '\f' or '\r') i++;
        if (i < animation.Length && animation[i] is '-' or '+') { if (animation[i] == '-') sign = -1; i++; }
        for (; i < animation.Length && animation[i] >= '0' && animation[i] <= '9'; i++) v = unchecked(v * 10 + (animation[i] - '0'));
        return sign * v;
    }

    /// <summary>StateBanner::vfunc_2 (@0x140b7eff0): a changed sub; 0x97 shows the banner id, 0x98 takes it down.</summary>
    void BannerSub(int sub)
    {
        if (bannerSub == sub) return;
        bannerSub = sub;
        if (sub == SubBannerShow) BannerChanged?.Invoke(BannerId);
        else if (sub == SubBannerHide) BannerChanged?.Invoke(0);
    }

    /// <summary>FUN_14166cc40 on the couple state (vfunc_3's 0x95 to 0x96): the sub, and true when it changed (the caller runs
    /// StateCoupleEmotion::vfunc_2's first animation).</summary>
    public bool SetCoupleSub(int sub)
    {
        if (Cur != StateCoupleEmotion || subs[Cur] == sub) return false;
        subs[Cur] = sub;
        NotifyWeaponKey();
        return true;
    }

    // action ids (ActionType, actioncontainer.cpp) the ported states play through vfunc_123
    public const int ActIdle = 0, ActBattleIdle = 1, ActJumpDown = 2, ActJumpLand = 3, ActJumpUp = 4, ActJumpFall = 5,
        ActRun = 0x1c, ActWalk = 0x1d, ActRunX = 0x1f, ActTalkIdle = 0x2e, ActSpecialJumpUp = 0x2a, ActSpecialJumpDown = 0x2b,
        ActWaterIdle = 0x30, ActWaterSwim = 0x31, ActHoldIdle = 0x3e, ActStun = 0x28, ActFallDamage = 0x3f,
        ActUgcCraftIdle = 0x36, ActCraftIdle = 0x37, ActCraftRun = 0x38, ActCraftWalk = 0x39, ActCraftJumpUp = 0x3a,
        ActCraftJumpDown = 0x3b, ActCraftJumpLand = 0x3c, ActJumpDashDown = 6, ActJumpDashLand = 7, ActCrawlIdle = 0x20,
        ActCrawlCrawling = 0x21, ActHit = 0x35, ActWaterDash = 0x32, ActPoleUp = 0x22, ActPoleDown = 0x23, ActPoleIdle = 0x24,
        ActPoleTurn = 0x25, ActPoleTake = 0x26, ActLadderLDown = 8, ActLadderRDown = 9, ActLadderDownLand = 10,
        ActLadderDownTake = 0xb, ActLadderIdle = 0xc, ActLadderLUp = 0xd, ActLadderRUp = 0xe, ActLadderUpLand = 0xf,
        ActLadderUpTake = 0x10, ActKnockBack = 0x29, ActRevival = 0x33,
        ActModePvpDead = 0x40, ActModePvpWin = 0x41, ActClimbIdle = 0x11, ActClimbLUp = 0x12, ActClimbLCenter = 0x13,
        ActClimbLDown = 0x14, ActClimbRUp = 0x15, ActClimbRCenter = 0x16, ActClimbRDown = 0x17, ActClimbUpLand = 0x18,
        ActClimbUpTake = 0x19, ActClimbDownLand = 0x1a, ActClimbDownTake = 0x1b, ActStuntIdle = 0x1e, ActBore = 0x27,
        ActFittingIdle = 0x3d, ActCharacterSelectBore = 0x49, ActCharacterSelectBoreIdle = 0x4a,
        ActStuntJumpUp = 0x46, ActStuntJumpDown = 0x47;

    /// <summary>The ids PC::vfunc_10's RegisterState calls name (pc.cpp:668-721) and StateNone (statemanager.cpp:197):
    /// ChangeState returns on any other (statemanager.cpp:304).</summary>
    static readonly bool[] Registered = MakeRegistered(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 0xb, 0xc, 0xd, 0xe, 0xf, 0x10, 0x11, 0x12, 0x14,
        0x15, 0x16, 0x18, 0x19, 0x1a, 0x1b, 0x1c, 0x1d, 0x1e, 0x1f, 0x20, 0x21, 0x22, 0x25, 0x26, 0x28, 0x29, 0x2a, 0x2b, 0x2c,
        0x2d, 0x2f, 0x35, 0x36, 0x37, 0x39, 0x3a, 0x3b, 0x3c, 0x3d, 0x3e, 0x3f, 0x40, 0x45, 0x46, 0x47);
    /// <summary>The ids Ridee's constructor registers (ridee.cpp:365-374: 1, 2, 4, 5, 6, 0x10, 0x1b, 0x16, 0x35, 0x46) and
    /// StateNone: the mount's own manager takes no other state (statemanager.cpp:295).</summary>
    public static IReadOnlyList<int> RideeStates => RideeState.Ids;
    static readonly bool[] RideeRegistered = MakeRegistered(RideeState.Ids.ToArray());
    static bool[] MakeRegistered(params int[] ids)
    {
        var r = new bool[256];
        foreach (int id in ids) r[id] = true;
        return r;
    }

    readonly IRemotePc pc;
    readonly bool[] registered;                   // the ids this manager registered (a PC's, or a Ridee's)
    readonly bool isRidee;                        // the owner is a Ridee (GetClassID() == 0x6200045)
    readonly SyncRecordQueue requests = new();   // m_requests
    readonly int[] subs = new int[256];           // each State object's m_n10, kept across entries as the client's are
    readonly Random rng;

    /// <summary>m_nCur / m_nPrev.</summary>
    public int Cur { get; private set; }
    public int Prev { get; private set; }
    /// <summary>The current state's m_n10.</summary>
    public int Sub => Cur == StateStun ? Stun.Sub : subs[Cur];
    /// <summary>StateSwim m_nEffect and StateIdle m_nSoundIdle, the kept swim effects (SwimEffects).</summary>
    public SwimEffects SwimTubes { get; }
    /// <summary>GameObject m_pos98: the move buffer direction (x left, y forward).</summary>
    public Vector2 MoveInput { get; private set; }
    /// <summary>PCBase m_posBF4 / m_unk_c00: the sender's camera Euler rotation and camera mode, for vfunc_67.</summary>
    public Vector3 CameraEuler { get; private set; }
    public int CameraMode { get; private set; }
    /// <summary>PCBase m_f934 (SetTargetYaw).</summary>
    public float TargetYaw { get; set; }

    /// <summary>GameObject::vfunc_21 then PCBase::SetTargetYaw with the same z: the facing and the yaw to turn to at once, as a
    /// local trigger camera turns its pc target (localtargetcameramode.cpp:267-269, 291-293), here a watched pc.</summary>
    public void SetRotationAndTargetYaw(float rotZ)
    {
        Turn(rotZ);
        TargetYaw = rotZ;
    }

    /// <summary>PCBase::FUN_1416781a0 (pcbase.cpp:2163) from CameraMgr::SetTarget (camera.cpp:889-897): the viewer's camera
    /// mode type on the pc it targets (0 when it stops being the target). The next sync record's mode replaces it
    /// (<see cref="Apply"/>).</summary>
    public void SetCameraMode(int mode) => CameraMode = mode;
    /// <summary>m_unk_190.m_z (FUN_141671960 / vfunc_95): the move speed the states set (units/s).</summary>
    public float Speed { get; private set; }
    /// <summary>Called with each state entered, before its vfunc_4 (which may enter another in the same frame).</summary>
    public Action<int> StateChanged;
    /// <summary>m_n48 (StateWalk's run flag, set by vfunc_4 and vfunc_9).</summary>
    public bool WalkRun => walkRun != 0;
    /// <summary>Called when the state, its sub state or the walk's run flag changed: the three inputs of State::vfunc_15 (the
    /// weapon-hold answer; WeaponStance.StateHoldsWeapons in Ms2.Ui). Not per frame.</summary>
    public Action WeaponKeyChanged;
    (int cur, int sub, bool run, bool riding) weaponKey;

    /// <summary>StateDead::vfunc_4 past State::vfunc_4 (statedead.cpp:107-146; FUN_1417b8370, DynamicCast&lt;PC&gt;, holds for
    /// any PC): the branch test (a PvP point, or the field's HasAutoRevivalType1: the revive in place) and the body part:
    /// the revive in place shows the body (vfunc_23(0)) and plays MODEPVP_DEAD's entry, the normal death hides it
    /// (vfunc_23(1)), plays DEAD (0x34) and builds the tomb (PC::FUN_14165cac0). The own-player part (FUN_1417b84b0 is MyPC
    /// only: the cube request, the push reset, the death or revive effect, the guide trigger) is not run for this PC.</summary>
    public Action DeadEntered;
    /// <summary>StateDead::vfunc_5 (@0x1417c29b0, statedead.cpp:177-186): the body shown again (vfunc_23(0)) and the shadow
    /// back on (vfunc_31(true)).</summary>
    public Action DeadLeft;
    /// <summary>GameObject::SetShadowVisible: StateRide::vfunc_4 turns the PC's simple shadow off and vfunc_5 back on
    /// (statemanager.cpp:1095, :1103).</summary>
    public Action<bool> ShadowVisible;
    /// <summary>PC::vfunc_23 (GameObject::vfunc_23, gameobject.cpp:532): the body shown (true) or hidden; StateObserver
    /// hides it.</summary>
    public Action<bool> BodyShown;
    /// <summary>GameObject::FUN_14123c660: whether the body is shown (m_unk_b0 clear); StateObserver::vfunc_3 hides it
    /// again when something showed it.</summary>
    public Func<bool> BodyIsShown;
    /// <summary>PC::vfunc_31 (GameObject::vfunc_31, gameobject.cpp:638): the shadow enabled or not.</summary>
    public Action<bool> ShadowEnabled;
    /// <summary>StateNurturing::GetActionAnimation (@0x140ac13a0, statenurturing.cpp:314-324): the sequence name of the
    /// nurturing sub (m_n10: gift, feed, play, else Object_React_C).</summary>
    public Func<int, string> NurturingAnimation;
    /// <summary>StateNurturing::vfunc_4's cube part (statenurturing.cpp:190-226) for the sub and the PC's position: the
    /// nearest nurturing cube within MasteryObjectInteractionDistance on the PC's layer (FUN_1408a1360) is the target, its
    /// pet takes state 0x19 with the sub (vfunc_59(0x19, 0, m_n10)).</summary>
    public Action<int, Vector3> NurturingEntered;
    /// <summary>StateNurturing::vfunc_5's target pet back to its idle (vfunc_59(1, 0, 0xa2), statenurturing.cpp:255-264).</summary>
    public Action NurturingExited;
    /// <summary>StateTaxiCall::vfunc_4 (@0x1417fd1d0, statetaxicalldata.cpp:167-215) on another PC: a record always carries a
    /// StateTaxiCallData (vfunc_27), so phase 0x65 starts for the owner's level's duration with Object_React_B; the bar, the
    /// voice and the held item's cube request are MyPC's (FUN_1417b8560 / FUN_1417b84b0).</summary>
    public Action TaxiCallEntered;
    /// <summary>StateTaxiCall::vfunc_3 (@0x1417fd690, :239-300) with the frame's seconds: the phases 0x65-0x6a (the call, arrive
    /// and leave effects, the body hidden at 0x67, Idle after 0x6a); RequestTaxi at 0x69 is MyPC's.</summary>
    public Action<float> TaxiCallFrame;
    /// <summary>StateTaxiCall::vfunc_5 (@0x1417fd600, :222-233): the body shown (vfunc_23(0)); the bar is MyPC's.</summary>
    public Action TaxiCallLeft;
    /// <summary>StateTaxiCall::vfunc_6 (@0x1417fdae0, statetaxicalldata.cpp:319-326), the hit reaction: true when the owner's
    /// call goes back to Idle (vfunc_59(1)) with its body shown (vfunc_23(0), which <see cref="TaxiCallLeft"/> does on the way
    /// out), i.e. while a call runs outside phase 0x69.</summary>
    public Func<bool> TaxiCallHurt;
    /// <summary>StateCashCall::vfunc_4 (@0x141022c50, statecashcalldata.cpp:148-180) on another PC with the record's call kind
    /// (StateCashCallData::vfunc_2 @0x141022b20: m_nCallType = atoi of m_str70): the kind's animation for GetDuration's time
    /// (200 ms less for a PC that is not MyPC, no +100); the held item's cube request and the bar are MyPC's.</summary>
    public Action<int> CashCallEntered;
    /// <summary>StateCashCall::vfunc_3 (@0x141023110, :236-257) with the frame's seconds, after its zero move: the phases 0x6b-0x6e
    /// (the station effect, the body hidden for the air taxis, Idle after 0x6e); the request and notices are MyPC's.</summary>
    public Action<float> CashCallFrame;
    /// <summary>StateCashCall::vfunc_5 (@0x141022f60): the body shown (vfunc_23(0)); the notice and the bar are MyPC's.</summary>
    public Action CashCallLeft;
    /// <summary>StateInteraction's row reads (CInteractObjectData::Get(m_nObjectId), stateinteractdata.cpp:256-319) for the row and
    /// sub: 0x8a a random ReactAnis name (SiRowNames->GetRandomName, FUN_1417d25e0 @0x1417d25e0), 0x8b the row's SuccessAni
    /// (SiRowAnimA), 0x8c its FailAni (SiRowAnimB); "" for an empty entry, null for an unknown row.</summary>
    public Func<int, int, string> InteractAnimation;
    /// <summary>PC::SendRequestCube (pc.cpp:1929-1937) that StateAutoInteraction / StateHomeConvenient / StateHomemade::vfunc_4
    /// run for any PC (FUN_1417b8370) holding an item: the held item is let go (FUN_14165f1f0(0, 0)). The RequestCube 0x12
    /// the client sends after it from a viewer carries no target, so the server would release the viewer's own item: a
    /// visible bug, not sent here.</summary>
    public Action HeldItemDropped;
    /// <summary>StateHomeConvenient::GetAnimation (@0x140ddd870) and GetDuration (@0x140ddd740) for the kind.</summary>
    public Func<int, string> HomeConvenientAnimation;
    public Func<int, int> HomeConvenientDuration;
    /// <summary>StateInteractData m_strAnim as StateInteraction played it on 0x8a, "" when it played none.</summary>
    public string InteractAnim { get; private set; } = "";
    int pendingInteractRow;
    string pendingInteractAnim = "";
    int pendingCashKind, pendingHomeKind, homeKind;
    long homeElapsed, homeEnd;      // StateHomeConvenient m_n44, m_n48 as offsets from the start (ms)
    /// <summary>StateSkill::vfunc_4's m_spRecord: called as the skill state is entered, before its entry runs.</summary>
    public Action SkillEntered;
    /// <summary>StateSkill::SendSkillMode4 (@0x1417f4e10, stateskill.cpp:1691) from vfunc_3 (:613): a cast that meets water
    /// sends skill mode 4 with its record's cast id through the plain send (FUN_140710590), for any PC's skill state, not
    /// only the own one. The server finds no such cast of the sender's and drops it.</summary>
    public Action SkillStopSent;
    /// <summary>Whether the running cast steers a shot by the global client's rule (EndOfSequence @gms 0x140c7db50, a magic control
    /// skill with its guide in the caster's slot): its sequence plays again at its end. Null is no.</summary>
    public Func<bool> CastControlled;
    /// <summary>StateSkill::vfunc_5 (stateskill.cpp:512-535): called as the skill state is left, before its exit runs.</summary>
    public Action SkillExited;
    /// <summary>PC::FUN_141663d00(m_ptRot) (pc.cpp:2389-2403) from StateSkill::vfunc_4 (stateskill.cpp:449-450): the PC's
    /// effect objects take the record's rotation z (degrees).</summary>
    public Action<float> EffectObjectTurn;
    /// <summary>PC::FUN_141663be0(sequence name, m_fSpeed, "loopstart") (pc.cpp:2373-2387): the PC's effect objects play
    /// the cast's sequence at the speed from its loop start, after the loop seeks of the "loopend" key
    /// (stateskill.cpp:937-939) and of the charge sync (:1452-1453).</summary>
    public Action<float> EffectObjectSeek;
    /// <summary>Whether the PC is in StateSkill (0x10), with StateSkill::GetSpeed (the record's m_fSpeed) and the skill's
    /// stateAttr moveType, which the PC's effect objects read (CEffectObject::vfunc_53, vfunc_21).</summary>
    public bool InSkillState(out float speed, out int moveType)
    {
        bool on = Cur == StateSkill;
        speed = on ? castSpeed : 1f;
        moveType = on ? skillMotion.Move.SkillMoveType : 0;
        return on;
    }
    /// <summary>AdditionalCliList::IsStunned (@0x1409709d0) of the PC's buffs: the stun its list keeps (the layer's
    /// AdditionalBuffList.UpdateStun each frame); false by default.</summary>
    public Func<bool> Stunned = static () => false;
    /// <summary>TSingleton&lt;CMouseController&gt;::HasMove (@0x140ad21f0) of the viewer: the own click-to-move has a move
    /// (StateClimb::FUN_1417be990); null is none.</summary>
    public Func<bool> ViewerClickMoves;
    /// <summary>GameObject::FUN_14123d7a0("stun", 1 / 0) (gameobject.cpp:902-909): the body's animation paused while
    /// StateStun runs sub 0x41 (statestun.cpp:99-102, :118, :140, :206-207).</summary>
    public Action<bool> StunPaused;
    /// <summary>StateStun (statestun.cpp) of this PC: the one state object its manager keeps, so its sub, kind and lie set
    /// stay from one entry to the next.</summary>
    public readonly StunState Stun;
    /// <summary>The stun animation the stun buff's entry kept (AdditionalCliList m_motion.m_strStunAnimation, :830), which
    /// StateStun sub 0x46 plays (GetStunAnimation @0x1409716a0).</summary>
    public string StunAnimation { get; private set; }
    int? pendingStunKind;                         // the StateStunData of the entry being made (m_n18), null for none
    bool stunPausedShown;
    SequenceEndClock stunEnd;                     // the "end" key (EndOfSequence) of the sequence StateStun last played on the body
    double bodyTime;                              // the sum of the frame times, the clock's time
    /// <summary>FUN_1417ecce0 for each attack FireAttacksAtPoint fires (the attack's index in the motion).</summary>
    public Action<int> AttackFired;
    /// <summary>A tag effect of the cast's motion plays on the caster (StateSkill::TextKeyEvent, stateskill.cpp:792-834): the
    /// key and the effect xml (<see cref="CastTextKey"/>); the kept effect's id (CEffectService::FUN_1411a49c0), 0 for none.</summary>
    public Func<string, string, int> TagEffect;
    /// <summary>StateGlide's row and move (null: no glide table, vfunc_38 fails and the PC falls back to StateIdle).</summary>
    public IRemoteGlide Glide;
    /// <summary>StateGlide's effect (vfunc_4 / vfunc_9, stateglide.cpp:142-148, :236-244, :250-258): the row's effectIdle or
    /// effectRun kept on the PC at object kind 0 with SetActor and flag31 (CEffectService::FUN_1411a49c0); the kept effect's
    /// id, 0 for none. Stopped by <see cref="StopEffect"/> in the field it was kept in (<see cref="StateEffectScope"/>).</summary>
    public Func<string, int> GlideEffect;
    /// <summary>CPhysXHelper::GetGroundDistance(vfunc_18, &amp;d, probe) (stateglide.cpp:173-176): the ground's distance under
    /// the PC within the probe, null when no ground is hit.</summary>
    public Func<float, float?> GroundDistance;
    /// <summary>AdditionalCliList::FUN_140970a00 (stateglide.cpp:182): a buff that forbids the glide is on the PC.</summary>
    public Func<bool> GlideNoFly;
    /// <summary>PCBase m_unk_af4 (FUN_1416782e0): the cube cell the PC stood on last, set by the FieldAddUser's int
    /// (<see cref="SetStandCell"/>) and by each record's cell (CStateManager::FUN_1417dc4c0 statemanager.cpp:622-623 ->
    /// FUN_141678300, pcbase.cpp:2177); 0x7fffffff unset. The ride end's copy of the ridee's (PCBase::vfunc_121,
    /// pcbase.cpp:3361) is the ridee's own stand on an entity (pcbase.cpp:1801), which a remote ridee's records do not carry:
    /// the PC's next record with a cell sets it again.</summary>
    public int StandCell { get; private set; } = 0x7fffffff;

    /// <summary>OnAddUser's FUN_141678300(packet int) (scenestategame.cpp:11288).</summary>
    public void SetStandCell(int cell) => StandCell = cell;
    int pendingGlideSkill, pendingGlideLevel, pendingGlideId;
    int pendingMoveSkill, pendingMoveLevel;
    /// <summary>StateMoveSkill::vfunc_38 (statemanager.cpp:745-754): SkillDataTableCli::GetSkillLevelData of the record's
    /// skill and level is found. Null: found.</summary>
    public Func<int, int, bool> HasSkillLevel;
    int glideAnim = 99, glideEffect;
    object glideEffectScope;
    /// <summary>An effect of the cast's motion kept on the caster (CEffectService::FUN_1411a49c0 with SetActor): the motion
    /// effect (StateSkill::AnimActivated, stateskill.cpp:750-761, at the sequence's start, <see cref="Cast"/>), the loop
    /// effect ("loopstart", :851-859) and the loop keep effect (StartLoopEffect, :2358-2372); the effect xml, the kept
    /// effect's id, 0 for none (the caller's sight test, FUN_1417f4bc0, gives 0).</summary>
    public Func<string, int> KeepEffect;
    /// <summary>An effect of the cast's motion inserted on the caster and kept by nothing (CEffectService::InsertEffect with
    /// SetActor): the loop end effect ("endLoopKeepEffect", PlayLoopEndEffect :2376-2388) and the end effect (the state's
    /// exit, :536-545); the effect xml.</summary>
    public Action<string> InsertEffect;
    /// <summary>The m_b31 of the effect request that <see cref="KeepEffect"/>, <see cref="InsertEffect"/> or
    /// <see cref="TagEffect"/> is called for: true when it also shows on a player the optimizer hides
    /// (<see cref="SkillTagEffects.MotionEffects.IgnoreHide"/>). False for every request that does not set it: the loop and
    /// tag effects, the dash (StateDash::vfunc_4, state.cpp:1791-1795) and the summoned pet's.</summary>
    public bool EffectIgnoresHide { get; private set; }
    /// <summary>GetCommonResource()-&gt;m_strDashEffect (+0x270, commonresource.cpp:156: the common resource key
    /// "jump_Dash"), the effect StateDash::vfunc_4 inserts on the PC (<see cref="InsertEffect"/>); empty for none.</summary>
    public string DashEffect = "";
    /// <summary>GetCommonResource()-&gt;+0x290 and +0x298 (the common resource keys "enchant_Success" and "enchant_Fail"),
    /// the effects StateTalk::vfunc_9 keeps on the PC for subs 0x4a and 0x4b (<see cref="KeepEffect"/>); empty for none.</summary>
    public string TalkSuccessEffect = "", TalkFailEffect = "";
    int talkShown, talkEffect;   // StateTalk m_n40 (the sub the frame last showed), m_n44 (its kept effect)
    object talkEffectScope;
    /// <summary>An effect a state keeps on the PC itself (CEffectService::FUN_1411a49c0 with SetActor, no sight test):
    /// the effect xml and the query's object kind (m_nObject: 0 none, else the PC's, WorldService::GetObjectKind); the kept
    /// effect's id, 0 for none. StateTalk (kind 0) and StateTransform (the PC's kind).</summary>
    public Func<string, int, int> ActorEffect;
    /// <summary>GameObject::GetObjectId: the PC's object id, StateSpawn's random seed (statespawn.cpp:72).</summary>
    public int ObjectId;
    /// <summary>PCBase::AddHideReason / RemoveHideReason (pcbase.cpp): the reason bit set (true) or cleared.</summary>
    public Action<int, bool> HideReason;
    /// <summary>StateSpawn's hide reason (statespawn.cpp:71).</summary>
    public const int HideReasonSpawn = 10;
    float spawnWait, spawnElapsed;   // StateSpawn m_timer (s left), m_fElapsed
    /// <summary>StateTransform::vfunc_4 (statetransform.cpp:56-63): the effect and the sequence by name.</summary>
    public const string TransformEffect = "CH/Common/Eff_FittingDoll.xml", TransformSequence = "Equip_Change_Mantle_A";
    int transformEffect;   // StateTransform m_nEffect
    /// <summary>StateSummon::vfunc_4 (statesummon.cpp:241-255): the effect inserted on the PC for a pet.</summary>
    public const string SummonPetEffect = "CH/Common/Eff_PetOn.xml";
    /// <summary>CGameOption status +0x12 (DisplayShowOnlyMyPet): another PC's pet-on effect is not shown while it is on.</summary>
    public Func<bool> ShowOnlyMyPet;
    /// <summary>StateTreeWateringData m_strAnim (the record's m_str70): the sequence StateTreeWatering::vfunc_9 plays.</summary>
    public string WateringAnim { get; private set; } = "";
    string pendingWateringAnim = "";
    /// <summary>PCBase::SetEmotion (pcbase.cpp:1268-1273) with PC::vfunc_66 (pc.cpp:1236-1260): the battle stance, the
    /// weapons in the hands, the hp bar, as the remote's battle packet sets them.</summary>
    public Action<int> SetEmotion;
    /// <summary>The PC's CPvPInfo m_nTeam (PC::GetPvPInfo): the MODEPVP entry StatePvPWinLose::vfunc_4 plays.</summary>
    public Func<int> PvpTeam;
    /// <summary>CReactorDataTable::GetReactorData(id) with ReactorData::GetCreateAnimation (sub 0x9e) / GetReactAnimation
    /// (0x9f) (reactordata.cpp:223-238): a random entry of the sub's list, "" for any other sub or an empty list, null for
    /// an unknown reactor.</summary>
    public Func<int, int, string> ReactorAnimation;
    /// <summary>StateReactData m_strAnim as StateReact::FUN_140b8e030 played it, "" when it played none.</summary>
    public string ReactAnim { get; private set; } = "";
    int pendingReactId;
    string pendingReactAnim = "";
    /// <summary>WeddingEmotionTable::FindByCode(code)'s animation list (GetWeddingEmotionTable, weddingemotiondata.cpp:110),
    /// null for an unknown code.</summary>
    public Func<int, IReadOnlyList<string>> WeddingEmotionNames;
    /// <summary>The sequence StateWeddingEmotion played last, "" before any.</summary>
    public string WeddingAnim { get; private set; } = "";
    WeddingEmotionSyncTail wedding, pendingWedding;
    string weddingRecordAnim = "", pendingWeddingAnim = "";
    IReadOnlyList<string> weddingNames;
    int weddingIndex;
    double weddingStart;
    /// <summary>StateTriggerFollowNpc's npc (WorldService::FindNpcById): its position (vfunc_18, client z-up), its Z rotation
    /// in degrees (vfunc_20) and its sync sequence key (CNpc::FUN_141093510); null when no npc of the id is in the field.</summary>
    public Func<int, (Vector3 Pos, float RotZ, short AnimKey)?> FollowNpcPose;
    /// <summary>NiActorManager::GetSequenceData(key)'s name on StateTriggerFollowNpc::vfunc_3's actor (the rider for a ridee,
    /// FUN_141468360 / GetRider, stateemotionidle.cpp:525-527, 541-549); null when its kfm has no sequence of the key.</summary>
    public Func<short, string> FollowSequenceName;
    /// <summary>The npc StateTriggerFollowNpc follows (m_spData2->m_nNpc), 0 outside the state.</summary>
    public int FollowedNpc => Cur == StateTriggerFollowNpc ? followNpc : 0;
    int followNpc, pendingFollowNpc;
    short followAnim;                             // m_nAnim: the last npc sequence key played
    object transformEffectScope;
    /// <summary>A key of the cast's sequence containing "EventSound" (TextKeyEvent :834-841, <see cref="CastTextKey"/>): the
    /// key, for the PC's event voice (CEffectService::PlayEventVoice, Ms2.Audio.EventSoundTable).</summary>
    public Action<string> EventSound;
    /// <summary>CEffectService::FUN_1411a6060: a kept effect stops at once (the cast's tag effects at a hard exit).</summary>
    public Action<int> StopEffect;
    /// <summary>CEffectService::FUN_1411a69e0: a kept effect is released (the cast's tag effects at the skill state's exit).</summary>
    public Action<int> ReleaseEffect;
    /// <summary>StateHit::vfunc_4 past State::vfunc_4 (@0x1417ca370, statehit.cpp:65-114): the hit's data, the lift and the
    /// sequence (the host's StateHit body, which keeps the data the reaction handed it).</summary>
    public Action HitEntered;
    /// <summary>StateHit::vfunc_3 (@0x1417ca8a0, statehit.cpp:116-130) after its vfunc_68(ZERO): the end time's down sequence
    /// or StateIdle, with the frame's seconds.</summary>
    public Action<float> HitUpdate;
    /// <summary>StateHit::vfunc_9 (@0x1417caa80, statehit.cpp:148-152): StateIdle when the state plays no sequence.</summary>
    public Action HitFrame;
    /// <summary>StateHit::vfunc_5 (@0x1417caa10, statehit.cpp:135-145): the lift ends.</summary>
    public Action HitLeft;
    /// <summary>StateHit m_bC8: false from the end of vfunc_4 (statehit.cpp:114) until vfunc_5 sets it (:144).</summary>
    bool hitTakesRecords = true;

    /// <summary>
    /// The current state's vfunc_32, whether it takes a record's state (FUN_1417dc4c0, statemanager.cpp:622): State's is
    /// true (state.h:97), StateStun's false (statestun.h:29), StateHit's its m_bC8 (@0x1417cb980, statehit.cpp:349), so a
    /// PC reacting to a hit keeps its own StateHit until that ends, or until <see cref="SetTakesRecords"/>.
    /// </summary>
    public bool TakesRecords => Cur == StateHit ? hitTakesRecords : Cur != StateStun;

    /// <summary>The current state's vfunc_33 (CSceneStateGame::OnStateSkill's type 6, scenestategame.cpp:3476-3496):
    /// only StateHit overrides it (statehit.cpp:350, its m_bC8), so a PC in a hit takes records again.</summary>
    public void SetTakesRecords(bool on)
    {
        if (Cur == StateHit) hitTakesRecords = on;
    }

    void NotifyWeaponKey()
    {
        var key = (Cur, Sub, WalkRun, Cur == StateHold && HoldRiding);
        if (key == weaponKey) return;
        weaponKey = key;
        WeaponKeyChanged?.Invoke();
    }
    /// <summary>The queued records (for tests).</summary>
    public int Queued => requests.Count;

    // ---- StateEmotion / StateEmotionIdle -------------------------------------------------------------------------------

    /// <summary>The body side of the two emotion states; null plays nothing (no row: StateEmotion has no loop and goes to
    /// StateIdle).</summary>
    public IEmotionBody Emotion;
    /// <summary>StateEmotionIdle's m_n10 for the idle animation (kind 1); 0x70-0x72 are the bore animations (kinds 2-4).</summary>
    public const int EmotionIdleSub = 0x6f;
    int pendingEmotion;                    // the next entry's StateEmotionData / StateEmotionIdleData m_nEmotion
    bool emotionData, idleData;            // each state's m_spData2 is set
    int emotionId, idleId;                 // their m_nEmotion
    string emotionAnim = "", idleAnim = "";  // each state's m_strAnim
    string emotionLoop;                    // StateEmotion's m_strLoop (kept from an earlier entry when a row has no anim)
    double emotionLeft = -1, emotionPeriod = -1;   // the played sequence's EndOfSequence: seconds to it, a loop's period

    /// <summary>The emotion skill id of the emotion state the PC is in (each state's StateEmotionData / StateEmotionIdleData
    /// m_nEmotion: StateEmotion::FUN_1417c4320, StateEmotionIdle::FUN_1417c6a30), else 0.</summary>
    public int EmotionId => Cur == StateEmotion && emotionData ? emotionId : Cur == StateEmotionIdle && idleData ? idleId : 0;
    /// <summary>The cast's record (PCBase::vfunc_103, the CSkillRecord): its skill id (GetSkillId) and its skill's
    /// m_blockA4.m_bChargingSkill, which <see cref="Apply"/> tests in StateSkill. StateSkill's m_b111 is the same flag
    /// (stateskill.cpp:766, m_spSkill->m_blockA4): it belongs to the skill, not to a level, as the table's flag does.
    public int SkillId { get; private set; }
    public bool ChargingSkill { get; private set; }
    Vector3 castPos;
    // the record's rotation z (m_kRot.z) and speed (m_fSpeed) live in the motion
    float castRotZ { get => skillMotion.RotZ; set => skillMotion.RotZ = value; }
    float castSpeed => skillMotion.Speed;
    // the cast record's m_nB0 / m_strB8 (the SkillUse packet's extra): the actor it holds after the cast
    int castHoldId; string castHoldNode = "";
    // the record's m_nMotion and its level's motion count (CSkillRecord::FUN_141759e40), and the time since
    // EndOfSequence marked an earlier motion's end (m_b48, m_fStartTime), -1 while it has not
    int castMotion, castMotionCount = 1; float castEndAge = -1f;
    // the loop of a motion (StateSkill m_nRepeat, m_bCharging, m_bLoop, m_nAttack, m_fLoopStart, m_fChargeTime != 0,
    // m_fSpeed) and the time since its "loopstart" (GetTickCountMs2() - m_n138, ms); the motion's loopCount and attack points
    int castRepeat, castAttack, castLoopCount; bool castCharging, castLoop, castLoopEnded;
    bool castInLoop;   // m_b117: inside the loop (a "loopstart" passed, no "loopend" since or a next round's)
    IReadOnlyDictionary<string, string> castTags;   // the motion's m_mapTagEffects
    readonly SkillTagEffects.Handles castTagIds = new();   // the record's m_map138
    object castEffectScope;                                 // the effect layer they were kept in (StateEffectScope)
    void CastEffectKept() => castEffectScope = StateEffectScope?.Invoke();
    bool castNotKeepEffect, nextNotKeepEffect;   // the running record's skill's notKeepEffect; the next cast's
    SkillTagEffects.MotionEffects castEffects, nextEffects;   // the running record's motion's effect files; the next cast's
    float castLoopStart; double castLoopMs;
    IReadOnlyList<string> castPoints = System.Array.Empty<string>();
    // the record's motion data and move time, the move phases and the motion controller (shared with the own PC)
    readonly SkillMotion skillMotion = new();
    /// <summary>StateSkill::m_nRepeat (for tests): the loops left before the "loopend" key stops repeating.</summary>
    public int CastRepeat => castRepeat;

    /// <summary>StateHold's StateHoldData (m_spHold): m_nTargetId and m_strTargetName, the held actor and its node.</summary>
    public int HoldTargetId { get; private set; }
    public string HoldNode { get; private set; } = "";
    // the data the next entry of StateHold takes (vfunc_59's pData), and StateHold::m_kDir (the rotation before the hold)
    int pendingHoldId; string pendingHoldNode = ""; float holdDir;
    /// <summary>StateGrabTarget's StateDataGrabTarget (m_spGrab): m_nTarget and m_strNode, the grabber and its node.</summary>
    public int GrabTargetId { get; private set; }
    public string GrabNode { get; private set; } = "";
    // the record's StateDataGrabTarget the next entry takes, and StateGrabTarget::m_kDir (the rotation before the grab)
    bool pendingGrab; int pendingGrabId; string pendingGrabNode = ""; float grabDir;
    /// <summary>StateCoupleEmotion's m_posSaved (vfunc_4 @0x140b808a0, statecoupleemotion.cpp:428; EndOfSequence :647): kept
    /// over the state's exits, as the client's state object keeps it.</summary>
    float coupleSavedRotZ;

    /// <summary>StateCoupleEmotion::EndOfSequence @0x140b81670 (:645-649): the last animation's end saves the angles of now
    /// (then Stop, which is MyPC's).</summary>
    public void SaveCoupleAngles() => coupleSavedRotZ = pc.RotationZ;

    // StateWalk (statewalk.h:29-33: m_fSpeed1/m_fSpeed2 store vfunc_96/vfunc_97; m_n50 is only set by MyPC's vfunc_8)
    float walkSpeed1, walkSpeed2; int walkRun = 1; readonly int walkChanged = 0;
    bool crawling;                                // StateCrawl m_bCrawling
    float dashDist;                               // StateDash m_fDist
    Vector3 dashLast, dashDir;                    // StateDash m_posLast, m_dir
    float dashStopDuration = -1f, dashStopElapsed; // StateDash m_timerStop (s; unarmed below 0)
    // StateJump
    Vector3 jumpDir; int jumpFirstSteer; float jumpSavedSpeed; bool jumpHadInput; static int jumpToggle;
    static readonly int[] JumpSubs = { 0x21, 0x23, 0x22, 0x24 };   // m_aSub (@0x1417d5160, statejump.cpp:82-85): {0x21, 0x23}, +2 {0x22, 0x24}

    /// <param name="ridee">The manager of a mount (Ridee, ridee.cpp:365-374), which has its own, smaller set of states.</param>
    public RemotePcStates(IRemotePc owner, int seed = 0, bool ridee = false)
    {
        pc = owner;
        registered = ridee ? RideeRegistered : Registered;
        isRidee = ridee;
        SwimTubes = new SwimEffects { OwnerIsPc = !ridee };   // a Ridee's states start no swim effect (state.cpp:789-792)
        rng = new Random(seed);
        Speed = owner.RunSpeed;                      // PCBase::vfunc_10: FUN_141671960(m_unk_180.m_z) (pcbase.cpp:916)
        TargetYaw = owner.RotationZ;                 // and SetTargetYaw(vfunc_20().z) (pcbase.cpp:915)
        subs[StateWalk] = 0x18;
        subs[StateGlide] = 99;                       // StateGlide's ctor: m_n10 = 99 (stateglide.cpp:93-97)
        Stun = new StunState { Rand = () => rng.Next(0x8000) };
    }

    /// <summary>
    /// The first state: PCBase's ctor leaves StateFall (5) pending in m_unk_c48 (pcbase.cpp:792) and PCBase::vfunc_10
    /// applies it through FUN_1416795e0 (pcbase.cpp:924, :3557-3569), so a PC added to the field falls and lands.
    /// </summary>
    public void Spawn() => ChangeState(StateFall);

    // ---- the dead flag -----------------------------------------------------------------------------------------------

    /// <summary>
    /// PCBase m_unk_15c: PCBase::IsDead (@0x14166ce30, pcbase.cpp:1256), set by FUN_14166ce50 (pcbase.cpp:1262).
    /// StateSkill::PlayCastStartEffect returns at once for a dead owner (stateskill.cpp:1822).
    /// </summary>
    public bool Dead
    {
        get => dead;
        private set { if (dead == value) return; dead = value; DeadChanged?.Invoke(); }
    }
    bool dead;
    /// <summary>Called when <see cref="Dead"/> changed (the HUD entity parts' n, uihudentity.cpp:185-214). Not per frame.</summary>
    public Action DeadChanged;

    /// <summary>
    /// OnAddUser (scenestategame.cpp:11185-11186): after the stats (vfunc_91), a PC with no current health
    /// (FUN_141670a00(4) == 0) takes FUN_14166ce50(1); OnRevival (scenestategame.cpp:7398) clears it for any actor.
    /// </summary>
    public void SetDead(bool dead) => Dead = dead;

    /// <summary>PCBase m_spB10: the state machine of the ridee this PC rides (set by PCBase::vfunc_120, cleared by
    /// vfunc_121 before its state change), null when not riding.</summary>
    public RemotePcStates Ridee { get; private set; }

    /// <summary>
    /// PC::vfunc_124 (@0x141653840, pc.cpp:1198-1205): a state goes through when the PC is not dead and has health
    /// <paramref name="hp"/> (or no max health <paramref name="hpMax"/>, FUN_141670a30(4)), or for the death 0xc, revival
    /// 0x18 and observer 0x3f states.
    /// </summary>
    public bool Allows(int state, long hp, long hpMax) =>
        (!Dead && (hpMax <= 0 || hp != 0)) || state == 0xc || state == 0x18 || state == 0x3f;

    /// <summary>
    /// PC::vfunc_59 (@0x1416537d0, pc.cpp:1189-1194): <see cref="Allows"/> (PC::vfunc_124), then PCBase::vfunc_59
    /// (pcbase.cpp:1097-1111): a PC in StateRide (0x21) with a ridee (m_spB10) passes the state to the ridee's vfunc_59 and
    /// keeps its own; else ChangeState. The PC is taken as loaded (m_unk_b4).
    /// </summary>
    public void ServerState(int state, long hp, long hpMax)
    {
        FlushHeld();                             // the held records came before this packet (playout)
        if (!Allows(state, hp, hpMax)) return;
        if (Cur == StateRide && Ridee != null) Ridee.ChangeState(state);
        else ChangeState(state);
    }

    /// <summary>
    /// The state machine a cast of this PC enters StateSkill on: PlayCastStartEffect's vfunc_59(0x10) (stateskill.cpp:1825-1827)
    /// is PCBase::vfunc_59 (pcbase.cpp:1107-1110), which a PC in StateRide (0x21) with a ridee passes to the ridee, so a cast
    /// while riding runs on the mount (whose manager registers 0x10, ridee.cpp:365-374) and the rider keeps StateRide;
    /// else this PC's own. The record stays the rider's (Ridee::vfunc_103, ridee.cpp:1000-1006).
    /// </summary>
    public RemotePcStates CastOwner => Cur == StateRide && Ridee != null ? Ridee : this;

    /// <summary>PCBase::vfunc_120 (pcbase.cpp:3289-3343): m_spB10 = the ridee, then Ridee::vfunc_10 (ridee.cpp:461) runs the
    /// rider's vfunc_59(0x21) (<see cref="ServerState"/>), which a dead or 0-health PC refuses.</summary>
    public void RideOn(RemotePcStates ridee, long hp, long hpMax)
    {
        FlushHeld();                             // the held records came before this packet (playout)
        smooth.Clear();                              // the rider is drawn on the seat
        early = null;                                // its record comes as the mount's, if at all
        Ridee = ridee;
        ServerState(StateRide, hp, hpMax);
    }

    /// <summary>PCBase::vfunc_121 (pcbase.cpp:3405-3415): m_spB10 = 0, then vfunc_59(1) when the ridee stood on the ground,
    /// else vfunc_59(5) (<see cref="ServerState"/>).</summary>
    public void RideOff(bool ground, long hp, long hpMax)
    {
        FlushHeld();                             // the held records came before this packet (playout)
        Ridee = null;
        early = null;
        ServerState(ground ? StateIdle : StateFall, hp, hpMax);
    }

    /// <summary>
    /// CSceneStateGame::OnUserState (@0x141721940, scenestategame.cpp:5759-5771): vfunc_59(state); then state 12 runs
    /// vfunc_137 (<see cref="Die"/>) and any other state runs vfunc_59(state) again. A PC that took state 12 is already
    /// in it when vfunc_137 runs, so its dead flag is not set by it. Returns whether the dead flag was set.
    /// </summary>
    public bool UserState(int state, long hp, long hpMax)
    {
        FlushHeld();                             // the held records came before this packet (playout)
        ServerState(state, hp, hpMax);
        if (state == 12) return Die(hp);
        ServerState(state, hp, hpMax);
        return false;
    }

    /// <summary>
    /// PC::vfunc_137 (pc.cpp:4593-4607; OnUserState state 12 and OnDeadUser, scenestategame.cpp:6533-6544): not in the
    /// death state (0xc) and with no current health <paramref name="hp"/>: FUN_14166ce50(1). Returns whether it ran.
    /// m_nFF4 and m_n10f0 (set when a confirm count is kept) are the owner's (RemoteDeath.Died), and so is the PvP slow
    /// motion of a PC in mode 1 or 10 (Ms2.Ui's TimeScaleRamp.PcDied, from RemoteLayer.PcDied).
    /// </summary>
    public bool Die(long hp)
    {
        FlushHeld();                             // the held records came before this packet (playout)
        if (Cur == 0xc || hp != 0) return false;
        Dead = true;
        return true;
    }

    // ---- the queue -------------------------------------------------------------------------------------------------

    /// <summary>The client's queue takes the record (<see cref="SyncRecordQueue.Push"/>).</summary>
    public void Push(SyncRecord r) => requests.Push(r);

    // ---- the playout (a deliberate departure from the client) ------------------------------------------------------

    /// <summary>
    /// The connection's playout clock (shared by the field's PCs and ticked once a frame by the caller), or null for the
    /// client's queue alone. The client pushes a record the moment it is read (FUN_1417db2e0 above) and plays the queue at
    /// the frame rate (FUN_1417dc230): records that come unevenly leave the queue dry (the PC goes on by the last record's
    /// input, statemanager.cpp:539-547) and then too full (the 100 ms trim drops records), and the PC drifts off the
    /// sender's path until <see cref="Correct"/> snaps it at 100 units. With a playout clock each record is stamped from the
    /// record times before it (the sender's own clock: a record lasts its m_fTime) and held until its stamp plus the delay,
    /// so the queue gets the records at the pace they were sent; with the delay at 0 a record is pushed as it is read.
    /// </summary>
    public PlayoutClock Playout;

    struct HeldRecord { public SyncRecord R; public double S; }
    HeldRecord[] held;
    int heldCount;
    double lastStamp = double.NegativeInfinity; float lastRecordTime, lastDt;
    int entries;                                  // the states entered so far (ChangeState)
    bool catching;                                // a record's age is being caught up: Correct puts the PC on the record
    bool lastTiles;                               // the last record is followed at once by the next one (Tiles)
    double lateMin, latePrevMin, lateBin;         // the chain's least lateness this half second and the last, the half second's start
    Vector3 shownAt;                              // the position at the end of the last frame
    SmoothOffset smooth;

    /// <summary>The offset the PC is drawn at from its position (client units): a corrected step being drawn away (<see cref="Correct"/>).</summary>
    public Vector3 DrawOffset => smooth.Offset;

    /// <summary>Records waiting for their play time.</summary>
    public int HeldCount => heldCount;

    /// <summary>How many corrections were drawn over a few frames instead of snapped (<see cref="Correct"/> with a delay).</summary>
    public int Smoothed { get; private set; }

    /// <summary>
    /// Whether the sender made its next record the moment this one ended, so the next one's stamp is this one's plus its
    /// time. MyPC::FUN_141524a80 (mypc.cpp:2286-2370) flushes a record once it is 100 ms old (CTrafficOptimizer,
    /// trafficoptimizer.cpp:33-63) and makes a new one on a change of state, move or target yaw, after a second, or when
    /// the state's vfunc_22 asks: Walk and Glide ask every frame (statewalk.cpp:393, stateglide.cpp:276), Grab too
    /// (statedatagrabtarget.cpp:157-161), so their moving records follow one another. Swim asks only on a sub change
    /// (stateswim.cpp:273-288) and a standing PC sends nothing new for a second: their 100 ms record is followed by a gap
    /// of up to 0.9 s, which is not lateness. A record cut short of the 100 ms by a new one tiles in any state.
    /// </summary>
    static bool Tiles(SyncRecord r)
    {
        if (r.Move == Vector2.Zero || r.Time < 0f) return false;   // a negative time (a short off the wire) is no duration
        if (r.Time == 0f && Sparse(r.State)) return false;   // sent as it was made (mypc.cpp:2340-2350, Walk left): the next one comes on a change
        if (r.Time < 0.095f) return true;   // cut short by the next record
        return r.State is StateWalk or StateGlide or StateGrabTarget;
    }

    /// <summary>
    /// The states that move the PC and still send a record only on a change (State::vfunc_22 is 0, state.cpp:732, or asks on a
    /// change of sub): crawl, fall, jump, ladder, rope, dash, swim, swim dash, climb. The sender fixes such a record's position
    /// as it makes it and sends it when it is 100 ms old or replaced (trafficoptimizer.cpp:33-63), so its m_fTime is also how
    /// old it is when it goes out. The client puts the PC on that old position as it reads it (<see cref="Correct"/>), a step
    /// back along a jump of up to 100 ms; with a playout clock that age is caught up (<see cref="CatchUp"/>).
    /// </summary>
    public static bool Sparse(int state) => state is StateCrawl or StateFall or StateJump or StateLadder or StateRope or StateDash
        or StateSwim or StateSwimDash or StateClimb;

    /// <summary>The longest age a record is caught up by, in seconds.</summary>
    public const double MaxCatchUp = 0.25;

    /// <summary>
    /// A record read from the wire: through the playout when there is a clock (<see cref="Playout"/>), else straight to
    /// the client's queue (<see cref="Push"/>). The stamp is the last record's stamp plus its time when that is no more than
    /// <see cref="NpcPlayout{T}.MaxLateness"/> ago and the sender made this record as the last one ended
    /// (<see cref="Tiles"/>; the gap is the record's lateness, a sample for the clock), else the record is taken to be as late as
    /// records typically are (the sender stood and sent nothing). A stamp is never after the record is read, nor before
    /// the last record's stamp plus its time (the sender makes a record when the last one ends or later), so the records
    /// play in order and each for its time.
    /// </summary>
    public void Receive(SyncRecord r)
    {
        ReadRideWalk(r);
        if (early != null)
        {
            var copy = early;
            early = null;
            if (!copy.Refused && copy.SameButTime(r))
            {
                // played already: only the time it lasted on the sender's side is new
                lastRecordTime = Math.Max(0f, r.Time);
                lastTiles = Tiles(r);
                return;
            }
        }
        Take(r);
    }

    /// <summary>
    /// The early copy of a record (not in the original; docs/server-extensions.md, RemoteMotion): the record as the sender
    /// made it, before the up to 100 ms it is kept. It plays like any record; the record itself comes after it on the same
    /// connection and is then only read for its time (<see cref="Receive"/>), unless the PC's state refused the copy.
    /// </summary>
    public void ReceiveEarly(SyncRecord r)
    {
        ReadRideWalk(r);
        early = r;
        Take(r);
    }

    /// <summary>
    /// Not in the original: a server may write a mount's walk record (2) as the rider's own state (0x21) before it passes it
    /// on; the published Maple2 server does. A mount's manager takes no 0x21 (<see cref="RideeStates"/>), so the mount would
    /// stand and jump from record to record. Everything else in the record is still the walk's, so it is read as the walk.
    /// </summary>
    void ReadRideWalk(SyncRecord r)
    {
        if (isRidee && r.State == StateRide) r.State = StateWalk;
    }

    SyncRecord early;                             // the last early copy whose record has not come yet

    void Take(SyncRecord r)
    {
        if (Playout == null) { Push(r); return; }
        double now = bodyTime;
        // how long the sender kept the record before it went out: known for the states that send on a change (Sparse)
        double kept = Sparse(r.State) ? Math.Clamp(r.Time, 0, NpcPlayout<int>.MaxLateness) : 0;
        double s = lastStamp + lastRecordTime;
        bool chained = lastTiles && s >= now - NpcPlayout<int>.MaxLateness;
        if (!chained)
        {
            s = now - Playout.Typical - kept;
            // a new chain: the drift is judged after a whole half second of it (latePrevMin 0 moves nothing until then)
            lateMin = double.PositiveInfinity; latePrevMin = 0; lateBin = now;
        }
        if (lastStamp > double.NegativeInfinity) s = Math.Max(s, lastStamp + lastRecordTime);
        s = Math.Clamp(s, now - NpcPlayout<int>.MaxLateness, now);
        if (chained)
        {
            // The sender writes m_fTime in whole ms cut down (statesyncobject.cpp:127 WriteShortDivScaled(m_fTime, 1000),
            // packet.h:112 (short)(value * scale)): a walk record a frame loses half a ms on average, so the summed times
            // fall 10-30 ms a second behind the reads. That is the sender's clock, not lateness: when no record of the last
            // half second to second came on time, the chain moves up to the earliest of them.
            double late = now - s - kept;
            if (now - lateBin >= 0.5) { latePrevMin = lateMin; lateMin = double.PositiveInfinity; lateBin = now; }
            lateMin = Math.Min(lateMin, late);
            double behind = Math.Min(lateMin, latePrevMin);
            if (behind > 0) { s += behind; late -= behind; lateMin -= behind; latePrevMin -= behind; }
            Playout.Sample(Math.Max(0, late - lastDt));   // read at the frame after it came: up to a frame is not lateness
        }
        lastStamp = s;
        lastRecordTime = Math.Max(0f, r.Time);
        lastTiles = Tiles(r);
        r.Stamp = s;
        if (heldCount == 0 && s + Playout.Delay <= now) { Push(r); return; }
        if (held == null) held = new HeldRecord[4];
        else if (heldCount == held.Length)
        {
            var grown = new HeldRecord[held.Length * 2];
            Array.Copy(held, grown, heldCount);
            held = grown;
        }
        held[heldCount++] = new HeldRecord { R = r, S = s };
    }

    /// <summary>The held records whose play time has come go to the client's queue, in order.</summary>
    void Release()
    {
        if (heldCount == 0) return;
        double due = bodyTime - (Playout?.Delay ?? 0);
        int n = 0;
        while (n < heldCount && held[n].S <= due) Push(held[n++].R);
        if (n > 0)
        {
            int rem = heldCount - n;
            if (rem > 0) Array.Copy(held, n, held, 0, rem);
            Array.Clear(held, rem, n);
            heldCount = rem;
        }
    }

    /// <summary>Every held record goes to the client's queue now: another packet about this PC came after them.</summary>
    public void FlushHeld()
    {
        if (heldCount == 0) return;
        for (int i = 0; i < heldCount; i++) Push(held[i].R);
        Array.Clear(held, 0, heldCount);
        heldCount = 0;
    }

    /// <summary>The PC moved by other means (a warp, a seat): the drawn offset goes.</summary>
    public void ClearDrawOffset() => smooth.Clear();

    /// <summary>CStateManager::FlushRequests (@0x1417dc110, statemanager.cpp:504-515): every queued record is applied
    /// and the state run for its time.</summary>
    void FlushRequests()
    {
        foreach (var r in requests.TakeAll())
        {
            Apply(r);
            StateMove(r.Time);
            StateFrame(r.Time);
        }
    }

    // ---- the frame -------------------------------------------------------------------------------------------------

    /// <summary>
    /// PCBase::vfunc_53 (pcbase.cpp:3728-3743) / CStateManager::Update (@0x1417daaa0, statemanager.cpp:220-276): the
    /// queue's record is applied, then the state's vfunc_3 and vfunc_9 run with the frame time (the MyPC-only key and
    /// position checks are skipped: the owner is not class 0x6200004). Then PC::vfunc_53's 200 ms ground refresh
    /// (pc.cpp:4441-4445) runs through <see cref="IRemotePc.RefreshGround"/>.
    /// </summary>
    public void Update(float dt)
    {
        // the PC was put elsewhere between frames (a warp, a seat, a grab) or is pushed (a knockback places it itself): a
        // true snap, no drawn step
        if (pc.Pushed || Vector3.DistanceSquared(pc.Position, shownAt) > 1f) smooth.Clear();
        Frame(dt);
        shownAt = pc.Position;
    }

    void Frame(float dt)
    {
        bodyTime += dt;
        lastDt = dt;
        smooth.Step(dt);
        Release();
        var r = requests.Next(dt);
        if (r != null)
        {
            if (Playout != null && Sparse(r.State) && !double.IsNaN(r.Stamp) && !pc.Pushed && CorrectionAllowed(Cur)
                && TakesRecords && Cur != StateSkill && Cur != StateRide) CatchUp(r, dt);
            else Apply(r);
        }
        StateMove(dt);
        StateFrame(dt);
        // PC::vfunc_53: m_timer970 expired (elapsed >= 200 ms, timer.cpp:167) or not yet started -> Start(200), vfunc_93(true)
        groundMs += dt * 1000.0;
        if (!groundStarted || groundMs >= GroundRefreshMs)
        {
            groundStarted = true;
            groundMs = 0;
            pc.RefreshGround();
        }
    }

    /// <summary>
    /// A <see cref="Sparse"/> record played later than its stamp plus the delay (a departure from the client, which has no
    /// stamp): the PC is put where the sender was as the record was made, the state then runs for the time since, as
    /// FlushRequests runs a queued record's time (statemanager.cpp:504-515), and what is left between that place and the drawn
    /// one is drawn away (<see cref="SmoothOffset"/>; a step of its Max or more snaps). A state the PC is already in has its
    /// clocks set back by the same time first, so a jump's arc and a fall's speed stay the sender's.
    /// </summary>
    void CatchUp(SyncRecord r, float dt)
    {
        float late = (float)Math.Clamp(bodyTime - dt - (Playout.Delay + r.Stamp), 0, MaxCatchUp);
        var drawn = pc.Position + smooth.Offset;
        int before = entries, was = Cur;
        float gone = EffectiveSpeed * late;
        bodyTime -= late;                            // the timers the record starts began when it was made
        catching = true;
        Apply(r);
        catching = false;
        bool entered = entries != before;
        if (!entered && late > 0f)
        {
            pc.RewindAir(late);
            if (Cur == StateDash)
            {
                dashLast = pc.Position;
                dashDist = MathF.Max(0f, dashDist - gone);
                dashStopElapsed = MathF.Max(0f, dashStopElapsed - late);
            }
        }
        if (late > 0f && Cur is StateLadder or StateRope) StateMove(0f);   // starts the step's timer
        bodyTime += late;
        r.Time = MathF.Max(0f, r.Time - late);       // the time it has left in the queue
        if (late > 0f)
        {
            StateMove(late);
            StateFrame(late);
        }
        // a ladder, rope or wall takes the PC to itself as it is entered; every other step is drawn away
        bool places = entered && r.State is StateLadder or StateRope or StateClimb && was != r.State;
        float step = Vector3.Distance(drawn, pc.Position);
        if (step == 0f) smooth.Clear();
        else if (!places && (late > 0f || Playout.Delay > 0) && smooth.Place(drawn, pc.Position)) Smoothed++;
        else
        {
            smooth.Clear();
            Snaps++;
            LastSnap = step;
        }
    }

    /// <summary>m_timer970's period: Timer::Start(200) in PC::vfunc_53 (pc.cpp:4443).</summary>
    public const double GroundRefreshMs = 200;
    double groundMs; bool groundStarted;

    /// <summary>
    /// CStateManager::FUN_1417db550 (@0x1417db550, statemanager.cpp:390-436), the PC branch: the move direction, the
    /// camera rotation and mode, m_f92c = 1, then the record is applied unless the PC or the record is in StateSkill
    /// (0x10) or the record is StateLand (4): the remote PC's landing is its own. A Ridee's own branch (@0x1417db550,
    /// statemanager.cpp:433-451) skips only StateSkill: the record's StateLand is applied (RideSync gives the records to the
    /// ridee, scenestategame.cpp:2472-2482, ridee.cpp:898-903).
    /// In StateSkill (statemanager.cpp:403-421) the record is applied only when it names another skill (m_n64 not 0 and
    /// not the cast's id) or when it is not a skill record and the cast's skill is a charging skill; else it is dropped.
    /// The ridee's branch has no such exception (statemanager.cpp:438): a ridee in StateSkill drops every record.
    /// </summary>
    void Apply(SyncRecord r)
    {
        MoveInput = r.Move;                          // vfunc_22(m_vel3c)
        CameraEuler = r.CameraEuler;                 // FUN_141678160(m_pos48)
        CameraMode = r.CameraMode;                   // FUN_1416781a0(m_n54)
        bool apply = Cur != StateSkill && r.State != StateSkill && (isRidee || r.State != StateLand);
        if (!apply && Cur == StateSkill && !isRidee)
        {
            if (r.SkillId != 0 && r.SkillId != SkillId) apply = true;
            if (r.State != StateSkill && ChargingSkill) apply = true;
        }
        if (apply) ApplyPc(r);
    }

    // ---- the skill state ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A cast with a sequence: OnSkillUse's record (CSkillRecord::Init, PCBase::vfunc_100 makes it vfunc_103's) then
    /// StateSkill::PlayCastStartEffect (@0x1417ea750, stateskill.cpp:1820-1828) enters StateSkill forced
    /// (vfunc_59(0x10, NULL, 0, 1)): ChangeState flushes the queue (its records tested against the new record when the PC
    /// is already in StateSkill), and a cast in the state leaves and enters it again. <paramref name="pos"/> (MS2 axes)
    /// and <paramref name="rotZ"/> (degrees) are the record's m_ptPos and m_ptRot.z, which StateSkill::vfunc_4 takes.
    /// </summary>
    /// <paramref name="holdId"/> and <paramref name="holdNode"/> are the record's m_nB0 / m_strB8 (OnSkillUse,
    /// scenestategame.cpp:3333-3340, from the packet's extra): the actor and node the cast's end holds.
    /// <paramref name="motion"/> and <paramref name="motionCount"/> are the record's m_nMotion and its level's
    /// GetMotionCount, which <see cref="CastSequenceEnded"/> compares.
    /// <paramref name="speed"/> is GetMotionSpeedScale (the record's speed, StateSkill::m_fSpeed); <paramref name="loopCount"/>
    /// and <paramref name="attackPoints"/> are the motion's SkillMotionData::m_nLoopCount and its attacks' m_strPoint.
    /// <paramref name="move"/> is what the motion controller reads (<see cref="CastMove"/>); <paramref name="tagEffects"/> the
    /// motion's tag effects (<see cref="CastTextKey"/>), <paramref name="notKeepEffect"/> its skill's stateAttr notKeepEffect
    /// (skilloverlapcompare.cpp:861), read as the state ends. The new record
    /// (CSkillRecord's constructor, skillrecord.cpp:164) starts at m_fDuration = m_fElapsed = 0.
    /// <paramref name="effects"/> are the motion's effect files: StateSkill::AnimActivated (stateskill.cpp:750-761) keeps
    /// the motion effect on the caster as the state's sequence starts, in the new record (<see cref="KeepEffect"/>); the
    /// sequence's keys play the loop and loop keep effects (<see cref="CastTextKey"/>); the state's exit ends them with the
    /// tag effects and inserts the end effect (<see cref="ChangeState"/>).
    /// A PC in StateRide with a ridee passes it to the ridee's (<see cref="CastOwner"/>).
    public void Cast(int skillId, bool chargingSkill, Vector3 pos, float rotZ, int holdId = 0, string holdNode = "",
        int motion = 0, int motionCount = 1, float speed = 1f, int loopCount = 0, IReadOnlyList<string> attackPoints = null,
        CastMove move = default, IReadOnlyDictionary<string, string> tagEffects = null, bool notKeepEffect = false,
        SkillTagEffects.MotionEffects effects = default)
    {
        FlushHeld();                             // the held records came before this packet (playout)
        if (CastOwner != this)
        {
            // PCBase::vfunc_59: riding, the skill state goes to the ridee (CastOwner)
            Ridee.Cast(skillId, chargingSkill, pos, rotZ, holdId, holdNode, motion, motionCount, speed, loopCount, attackPoints, move,
                tagEffects, notKeepEffect, effects);
            return;
        }
        skillMotion.Record(move, speed, rotZ);
        castTags = tagEffects;
        nextNotKeepEffect = notKeepEffect;   // the running record's effects end with its own flag (ChangeState)
        nextEffects = effects;
        castInLoop = false;   // vfunc_4 (stateskill.cpp:411) and the sequence start (FUN_1417f0940 :2223)
        castLoopCount = loopCount;
        castPoints = attackPoints ?? System.Array.Empty<string>();
        castMotion = motion;
        castMotionCount = motionCount;
        SkillId = skillId;
        ChargingSkill = chargingSkill;
        castPos = pos;
        castRotZ = rotZ;
        castHoldId = holdId;
        castHoldNode = holdNode ?? "";
        ChangeState(StateSkill, 0, true);
        // AnimActivated (:750-761) once the new record's sequence is the target: m_n84 is 0 for a new record
        if (Cur == StateSkill && castTagIds.Motion == 0 && !string.IsNullOrEmpty(castEffects.Motion))
        {
            EffectIgnoresHide = castEffects.IgnoreHide;   // :759
            castTagIds.Motion = KeepEffect?.Invoke(castEffects.Motion) ?? 0;
            EffectIgnoresHide = false;
            CastEffectKept();
        }
    }

    /// <summary>
    /// The cast's sequence ended: StateSkill::EndOfSequence (@0x1417e9130, stateskill.cpp:1054-1072) sets m_b48 and
    /// m_fStartTime, and the next StateSkill::vfunc_3 runs FUN_1417ee120 (@0x1417ee120, stateskill.cpp:2885-2994). For a
    /// PC that is neither MyPC nor an npc, it ends the state (<see cref="EndSkill"/>) only when CSkillRecord::FUN_141759e40
    /// (skillrecord.cpp:315-323, m_nAttack 1) holds: the motion is the level's last (m_nMotion + 1 &gt;= GetMotionCount).
    /// After an earlier motion the PC stays in StateSkill, dropping the walk records (<see cref="Apply"/>), until the next
    /// motion's cast enters it again or, 5 s after the sequence end (m_fStartTime + 5 &lt; GetGameTime), EndSkill.
    /// Nothing when the PC has left StateSkill already. EndOfSequence returns first while the cast charges (m_bCharging)
    /// or has loops left (m_nRepeat &gt; 0): the "loopend" key (<see cref="CastTextKey"/>) takes the sequence back.
    /// </summary>
    public void CastSequenceEnded()
    {
        if (Cur != StateSkill) return;
        if (castCharging || castRepeat > 0) return;
        if (CastControlled?.Invoke() == true) { pc.SeekCast(0f); return; }
        castLoop = true;
        castAttack = 0;
        if (castMotion + 1 >= castMotionCount) EndSkill();
        else castEndAge = 0f;
    }

    /// <summary>
    /// StateSkill::TextKeyEvent (@0x1417e7660, stateskill.cpp:778-1051) for a key of the cast's sequence at
    /// <paramref name="time"/> (s), what a PC that is neither MyPC nor an npc does of it (its record's m_n9c stays 0):
    /// "loopstart" (:844-867, m_b117 set) outside the loop marks the loop's start (m_fLoopStart, m_fChargeTime = 0,
    /// m_n138); "loopend" (:868-947) marks the charge time and, while the cast charges or has loops left, takes a loop
    /// off, turns the PC to the record's rotation (SetTargetYaw, vfunc_21) and plays the sequence again from the loop
    /// start plus the time it overran the loop by (ClampedElapsedAfter16ms of the time since "loopstart" past the loop's
    /// length at m_fSpeed, at most the length - 5 ms); the current attack's point and "charging_attack" (:980-998) end a
    /// charging skill's loop once no loop is left (m_bLoop), the point also takes the attacks of that point
    /// (FireAttacksAtPoint, @0x1417f0f10, stateskill.cpp:2272-2292, m_nAttack). Nothing outside StateSkill.
    /// First of all a key the motion's tag effects name (m_mapTagEffects, :792-834) plays its effect on the caster
    /// (<see cref="TagEffect"/>) unless <see cref="SkillTagEffects.Plays"/> says no; m_b117 follows the keys ("loopstart" on,
    /// "loopend" off then on again for a next round, a charging skill's "charging_attack" off).
    /// The effect's id is kept by its key (m_map138) for the state's exit (<see cref="ChangeState"/>). A key containing
    /// "EventSound" (:834-841) then goes to <see cref="EventSound"/>. The record's loop effect (m_n88) is kept at "loopstart"
    /// outside the ended charge loop and stopped at "loopend"; "startLoopKeepEffect" / "endLoopKeepEffect" (:1039-1045) keep
    /// and end the state's loop keep effect (<see cref="SkillTagEffects.Handles"/>). Each effect goes through the
    /// callbacks, which run the sight test (FUN_1417f4bc0, object kind 3) for this PC.
    /// FireCurrentAttack (@0x1417f0d60, :2255-2268) for this PC is the attack's tick (FUN_1417ecce0, :1326-1330, whose
    /// targets and hits are MyPC's: vfunc_108 is 0 for another PC), SetTargetStartTicks and StopCastingBar, which
    /// <see cref="AttackFired"/> carries; its FUN_1417f2cb0 (:2523-2557) draws the attack's range only with the debug
    /// flags DAT_143ae95e0 / e1 on, so it is left out.
    /// The loop's seek then takes the PC's effect objects with it (PC::FUN_141663be0, :937-939, <see cref="EffectObjectSeek"/>).
    /// </summary>
    public void CastTextKey(string key, float time)
    {
        if (Cur != StateSkill) return;
        if (castTags != null && castTags.TryGetValue(key, out var fx) && SkillTagEffects.Plays(pc.CastKeyTime(key), castInLoop,
                false, castLoop, CastKeyOrLength("loopstart"), CastKeyOrLength("loopend"), CastKeyOrLength("charging_attack")))
        {
            castTagIds.Set(key, TagEffect?.Invoke(key, fx) ?? 0);   // the record's m_n9c stays 0 for this PC
            CastEffectKept();
        }
        if (SkillTagEffects.IsEventSoundKey(key)) EventSound?.Invoke(key);   // :834-841, the PC's event voice
        if (key == "loopstart") castInLoop = true;   // :844, before the m_bLoop test
        if (key == "loopstart" && !castLoop)
        {
            castTagIds.LoopStart(castEffects.Loop, KeepEffect, StopEffect);   // :846-859, the record's loop effect
            CastEffectKept();
            castLoopStart = time;
            castLoopEnded = false;
            castLoopMs = 0;
        }
        if (key == "loopend")
        {
            castTagIds.LoopEnd(StopEffect);   // :867-873
            castLoopEnded = true;
            castInLoop = false;   // :875
            if (castCharging || castRepeat > 0)
            {
                if (castRepeat > 0) castRepeat--;
                castInLoop = true;   // :905
                TargetYaw = castRotZ;
                Turn(castRotZ);
                castAttack = 0;
                castCharging = false;
                // m_n134 = FUN_14028d260((m_fLoopEnd - m_fLoopStart) / m_fSpeed), m_nChargeTick (:907-912)
                uint loopMs = (uint)(long)((time - castLoopStart) / castSpeed * 1000f);
                uint tick = ClampedElapsedAfter16ms((uint)castLoopMs, loopMs);
                if (loopMs - 5u < tick) tick = loopMs - 5u;
                // m_n9c == 0: SetTargetAnimation(m_nLoopSequenceId, m_fSpeed, true), SetOffset(m_fLoopStart + tick * 0.001f)
                pc.SeekCast(castLoopStart + tick * 0.001f);
                EffectObjectSeek?.Invoke(castSpeed);
                skillMotion.ArmMovePhases(pc);
            }
        }
        // :958-977: the move phases' keys start the record's move time
        if (skillMotion.TextKey(pc, key)) return;
        // GetAttackDataAt(m_nAttack): null past the last attack. TextKeyEvent takes it before the key tests (:790), this
        // after the loopend reset above; the two differ only for an attack whose point is "loopend" (or "loopstart"),
        // and no skill of the client data has one (0 of the KMS2 and KMS2_DEV skills).
        string point = castAttack < castPoints.Count ? castPoints[castAttack] : null;
        if (point != null && key == point)
        {
            if (ChargingSkill && !castLoop && castRepeat == 0) castLoop = true;
            // FireAttacksAtPoint: the attacks from m_nAttack on with that same non-empty point
            string first = null;
            while (castAttack < castPoints.Count && castPoints[castAttack].Length > 0
                && (first == null || first == castPoints[castAttack]))
            {
                first = castPoints[castAttack];
                AttackFired?.Invoke(castAttack);
                castAttack++;
            }
            return;
        }
        if (key == "charging_attack" && ChargingSkill && !castLoop && castRepeat == 0)
        {
            castLoop = true;
            castInLoop = false;   // :996
        }
        EffectIgnoresHide = castEffects.IgnoreHide;   // :2369, :2385
        switch (SkillTagEffects.LoopKeepKey(key))   // :1039-1045
        {
            case 1: castTagIds.StartLoopKeep(castEffects.LoopKeep, KeepEffect); CastEffectKept(); break;
            case 2: castTagIds.EndLoopKeep(castEffects.LoopEnd, StopEffect, InsertEffect); break;
        }
        EffectIgnoresHide = false;
    }

    /// <summary>ClampedElapsedAfter16ms (stateskill.cpp): the time <paramref name="now"/> is past <paramref name="start"/>,
    /// less 16 ms and at most 50 ms; 0 within 16 ms.</summary>
    static uint ClampedElapsedAfter16ms(uint now, uint start)
    {
        uint e = now > start ? now - start : 0;
        return e > 16 ? System.Math.Min(e - 16, 50u) : 0;
    }

    /// <summary>
    /// OnSkillSync's update of the running cast (scenestategame.cpp:3395-3402): the record's rotation (m_kRot,
    /// <paramref name="rotZ"/>), PCBase::vfunc_22(<paramref name="move"/>), then in StateSkill FUN_1417ec630
    /// (@0x1417ec630, stateskill.cpp:1419-1488) with the packet's two flags: <paramref name="charge"/> is m_bCharging;
    /// charging after a "loopend" (m_fChargeTime != 0) turns the PC to the rotation and plays the sequence again from the
    /// loop start; not charging, <paramref name="start"/> outside the loop plays it from its "charging_attack" key and
    /// ends the loop (m_bLoop, m_nRepeat = 0, m_fLoopStart at that key). The charge's seek takes the PC's effect objects
    /// with it (PC::FUN_141663be0, :1452-1453, <see cref="EffectObjectSeek"/>).
    /// </summary>
    public void SkillSync(float rotZ, Vector2 move, bool charge, bool start)
    {
        FlushHeld();                             // the held records came before this packet (playout)
        castRotZ = rotZ;
        MoveInput = move;
        if (Cur != StateSkill) return;
        castCharging = charge;
        if (castCharging)
        {
            if (!castLoopEnded) return;
            TargetYaw = castRotZ;
            Turn(castRotZ);
            castAttack = 0;
            castLoopEnded = false;
            castCharging = false;
            castInLoop = true;   // :1445
            pc.SeekCast(castLoopStart);
            EffectObjectSeek?.Invoke(castSpeed);
            skillMotion.ArmMovePhases(pc);
        }
        else if (!castLoop && start)
        {
            // FUN_141b6fe90: the key's time, the sequence's length without the key (util.cpp:806-807); below 0 only
            // without a sequence, where the client returns before (GetActiveSequence null, :1467-1469)
            float at = CastKeyOrLength("charging_attack");
            if (at < 0) return;
            pc.SeekCast(at);
            castLoop = true;
            castCharging = false;
            castRepeat = 0;
            castLoopStart = at;
        }
    }

    /// <summary>FUN_141b6fe90(m_pSequence, <paramref name="key"/>, 1.0f) (@0x141b6fe90, util.cpp:793-808): the key's time
    /// in the cast's sequence, else FUN_141b6fee0's GetDuration (:806-807), so a missing key is the sequence's end; -1 (the
    /// client's -FLT_MAX) only without a sequence.</summary>
    float CastKeyOrLength(string key)
    {
        float t = pc.CastKeyTime(key);
        return t >= 0f ? t : pc.CastLength;
    }

    /// <summary>
    /// StateSkill's end, FUN_1417f0070 (@0x1417f0070, stateskill.cpp:2810-2822): a record holding an actor (m_nB0) enters
    /// StateHold (0x20) with a StateHoldData of m_nB0 and m_strB8, any other StateIdle. Nothing when the PC has left
    /// StateSkill already.
    /// </summary>
    public void EndSkill()
    {
        FlushHeld();                             // the held records came before this packet (playout)
        if (Cur != StateSkill) return;
        if (castHoldId != 0) Hold(castHoldId, castHoldNode);
        else ChangeState(StateIdle);
    }

    /// <summary>OnSkillCancel (State::vfunc_7(1) -> StateSkill::vfunc_7, stateskill.cpp:576-592: vfunc_59(1)): StateSkill
    /// leaves for StateIdle. Nothing when the PC has left StateSkill already.</summary>
    public void CancelSkill()
    {
        FlushHeld();                             // the held records came before this packet (playout)
        if (Cur == StateSkill) ChangeState(StateIdle);
    }

    /// <summary>vfunc_59(0x20, StateHoldData) unforced: StateHold holding <paramref name="targetId"/> by its node
    /// <paramref name="node"/>.</summary>
    public void Hold(int targetId, string node)
    {
        FlushHeld();                             // the held records came before this packet (playout)
        pendingHoldId = targetId;
        pendingHoldNode = node ?? "";
        // a new StateHoldData (stateskill.cpp:2815): its ctor's skill 0x1312d1f level 1 (stateholddata.cpp:106-110)
        pendingMoveSkill = HoldSkill; pendingMoveLevel = 1;
        ChangeState(StateHold);
    }

    /// <summary>
    /// CStateManager::FUN_1417dc4c0 (@0x1417dc4c0, statemanager.cpp:597-637): with no push and the current state allowing
    /// it (IsPositionCorrectionAllowed), the position correction, the body rotation and the target yaw; then, unless the
    /// state refuses records (vfunc_32, <see cref="TakesRecords"/>) or the record is StateHit (0xd) or StateStun (0x12),
    /// the record's state through vfunc_59, forced when the state asks for it (vfunc_28).
    /// </summary>
    void ApplyPc(SyncRecord r)
    {
        if (!pc.Pushed && CorrectionAllowed(Cur))
        {
            Correct(r);
            Turn(r.RotationZ);              // vfunc_21(m_dir2c)
            TargetYaw = r.TargetYaw;                 // SetTargetYaw(m_f58)
        }
        // statemanager.cpp:610-620: the marker the sender stood by (m_str88), pushed or not: the marker's position plus the
        // offset (vfunc_19), and the PC's carry anchored there (FUN_141678290)
        if (!string.IsNullOrEmpty(r.MarkerName) && pc.FindMarker(r.MarkerName, out var marker))
        {
            pc.Position = marker + r.MarkerOffset;
            pc.AnchorMarker(r.MarkerName, marker);
            smooth.Clear();                          // put on the marker, not drawn there
        }
        if (r.CubeCell != 0x7fffffff) StandCell = r.CubeCell;   // FUN_141678300(m_nA0) (statemanager.cpp:622-623)
        if (!TakesRecords) { r.Refused = true; return; }
        if (r.State == StateHit || r.State == StateStun) return;
        bool force = Cur == r.State && StateForces(r);
        // FUN_1417dc9a0 (vfunc_27) then StateData::vfunc_2: StateHoldData::vfunc_2 (@0x1417cbaf0) reads m_n90 / m_str98
        if (r.State == StateHold) { pendingHoldId = r.HoldTargetId; pendingHoldNode = r.HoldNode; }
        // StateDataGrabTarget::vfunc_2 (@0x141024300): m_nTarget = m_n64, m_strNode = m_str70
        if (r.State == StateGrabTarget) { pendingGrab = true; pendingGrabId = r.SkillId; pendingGrabNode = r.GrabNode; }
        // StateEmotionData::vfunc_2 (@0x1417c3850) / StateEmotionIdleData::vfunc_2 (@0x1417c5bb0): m_nEmotion = m_n64
        if (r.State is StateEmotion or StateEmotionIdle) pendingEmotion = r.SkillId;
        // StateBannerData::vfunc_2 (@0x140b7ef00): m_nBanner = atoi(m_str70)
        if (r.State == StateBanner) pendingBanner = ParseBannerId(r.GrabNode);
        // the observer state's data keeps the watched character's id as text in the same string
        if (r.State == StateObserver) observed = long.TryParse(r.GrabNode, out long target) ? target : 0;
        // StateFishingData::vfunc_2 (@0x140dda390, statefishingdata.cpp:174-178): m_nRod = ParseUInt(m_str70)
        if (r.State == StateFishing) pendingFishingRod = ParseBannerId(r.GrabNode);
        // StateGlideData::vfunc_2 (@0x1417c1160, state.cpp:2089-2093): StateSkillData's skill (m_n64) and level (m_n6c),
        // then m_n20 = m_n68, the glide id
        if (r.State == StateGlide) { pendingGlideSkill = r.SkillId; pendingGlideLevel = r.Level; pendingGlideId = r.GlideId; }
        // StateMoveSkill::vfunc_27 is a StateSkillData (state.cpp:1604-1608), whose vfunc_2 reads the skill and level
        // (state.cpp:2067)
        if (r.State is StateSwimDash or StateClimb or StateHold) { pendingMoveSkill = r.SkillId; pendingMoveLevel = r.Level; }
        // StateUseFurnitureData::vfunc_2 (@0x141282b60, stateusefurnituredata.cpp:147): m_strKey = m_str70
        if (r.State == StateUseFurniture) pendingFurnitureKey = r.GrabNode ?? "";
        // StateTreeWateringData::vfunc_2 (@0x140ad5380): m_strAnim = m_str70
        if (r.State == StateTreeWatering) pendingWateringAnim = r.GrabNode ?? "";
        // StateReactData::vfunc_2 (@0x140b8d540, statereact.cpp:115-120): m_nId = m_n64, m_strAnim = m_str70
        if (r.State == StateReact) { pendingReactId = r.SkillId; pendingReactAnim = r.GrabNode ?? ""; }
        // StateInteractData::vfunc_2 (@0x1417d0d10, stateinteractdata.cpp:228-233): m_nObjectId = m_n64, m_strAnim = m_str70
        if (r.State == StateInteraction) { pendingInteractRow = r.SkillId; pendingInteractAnim = r.GrabNode ?? ""; }
        // StateCashCallData::vfunc_2 (@0x141022b20) / StateHomeConvenientData::vfunc_2 (@0x140ddd010, statehomeconvenient.cpp:120-124): the kind
        // is FUN_140718170 (atoi) of m_str70
        if (r.State == StateCashCall) pendingCashKind = ParseBannerId(r.GrabNode);
        if (r.State == StateHomeConvenient) pendingHomeKind = ParseBannerId(r.GrabNode);
        // StateDataTriggerFollowNpc::vfunc_2 (@0x1417c4a60, stateemotionidle.cpp:479-482): m_nNpc = m_n64. StateTriggerEmotion's
        // StateTriggerEmotionData (vfunc_27, :587-591) has no vfunc_1 / vfunc_2 of its own, so a record carries no emotions
        if (r.State == StateTriggerFollowNpc) pendingFollowNpc = r.SkillId;
        // StateWeddingEmotionData::vfunc_2 (@0x140ac65d0, stateweddingemotiondata.cpp:81-98): the tail's flags, duration,
        // code and keep flag, the record's m_str70 without the table
        if (r.State == StateWeddingEmotion)
        {
            WeddingEmotionSyncTail.TryRead(r.SpecialTail, out pendingWedding);
            pendingWeddingAnim = pendingWedding.UseTable ? "" : r.GrabNode ?? "";
        }
        // StateCoupleEmotionData::vfunc_2 (@0x140b7fbe0, statecoupleemotion.cpp:190-205): the emotion (m_n64) and the
        // StateSyncObjectCoupleEmotion fields (requester, partner, animation, end angles, start)
        if (r.State == StateCoupleEmotion) { CoupleEmotion = r.SkillId; CoupleTail = r.SpecialTail; }
        // StateMicroGameRpsData::vfunc_2 (@0x1417c1620, state.cpp:2181-2189): the partner, card, mode and action
        if (r.State == StateMicroGameRps) RpsTail = r.SpecialTail;
        // StatePlayInstrumentData::vfunc_2 (@0x140dde180, stateplayinstrumentdata.cpp:193-197): item id in m_n64 (Flag1Value)
        // (KMS); GMS2 StatePlayInstrumentData::vfunc_2 (@0x140755650): the instrument id from the record's string (SyncRecord.InstrumentId)
        if (r.State == StatePlayInstrument) { PlayInstrumentItemId = r.SkillId; PlayInstrumentId = r.InstrumentId; }
        // StateMicroGameCoupleDanceData::vfunc_2 (@0x1417c1910, state.cpp:2228-2236): the partner, good flag and action
        if (r.State == StateMicroGameCoupleDance) CoupleDanceTail = r.SpecialTail;
        // pActor->vfunc_59 (statemanager.cpp:637) -> PCBase::vfunc_59 (pcbase.cpp:1098-1112), the PC taken as ready (m_unk_b4):
        // in StateRide with a ridee (m_spB10) the record's state goes to the ridee's vfunc_59 and the rider keeps its own
        // (the ridee's manager takes only the ids it registered, ridee.cpp:365-374)
        if (Cur == StateRide && Ridee != null)
        {
            // the ridee's manager runs its own ChangeState on the record's data: its running state decides the re-enter
            Ridee.pendingFollowNpc = pendingFollowNpc;
            Ridee.ChangeState(r.State, r.Sub, Ridee.Cur == r.State && Ridee.StateForces(r));
        }
        else ChangeState(r.State, r.Sub, force);
        pendingGrab = false;                         // the record's StateData goes with the vfunc_59 call that made it
    }

    /// <summary>CStateManager::IsPositionCorrectionAllowed (@0x1417dc070, statemanager.cpp:482-496).</summary>
    public static bool CorrectionAllowed(int state) => state is not (0xe or 0x20 or 0x2b or 0x3a or 0x3b or 0x3c or 0x45);

    /// <summary>The moving states of CStateManager::FUN_1417dbd00 (statemanager.cpp:440-460), whose records are not put
    /// on the PC less than 100 away: 2, 0x1b, 0x1c, 0x1e, 5, 3, 1, 0xd, 0x41, 0x46. Every other state's record snaps.</summary>
    public static bool Continuous(int state) => state is 1 or 2 or 3 or 5 or 0xd or 0x1b or 0x1c or 0x1e or 0x41 or 0x46;

    /// <summary>The states a drawn step goes on through: the moving ones, and a jump, its landing and a dash.</summary>
    static bool Blends(int state) => Continuous(state) || state is StateLand or StateJump or StateDash;

    /// <summary>
    /// CStateManager::FUN_1417dbd00 (@0x1417dbd00, statemanager.cpp:440-460): the PC is put on the record's position
    /// unless the record is a moving state (<see cref="Continuous"/>) less than 100 away on the ground plane; a height
    /// difference over 200 (400 for StateGlide 0x1e) or a glide record for a PC not gliding puts it there in any case.
    /// </summary>
    void Correct(SyncRecord r)
    {
        if (catching) { pc.Position = r.Position; return; }   // CatchUp moves on from there and draws the step
        bool snap = true;
        var d = pc.Position - r.Position;
        float dz = d.Z;
        float dist = MathF.Sqrt(d.X * d.X + d.Y * d.Y);
        int s = r.State;
        if (Continuous(s) && dist < 100f) snap = false;
        float limit = s == StateGlide ? 400f : 200f;
        bool hard = MathF.Abs(dz) > limit || (s == StateGlide && Cur != StateGlide);
        if (hard) snap = true;
        // the playout's departure: a moving record's step under SmoothOffset.Max, for a PC in a moving state, is drawn
        // away (its ground-plane drift is corrected too, the height stays the PC's own but for a glide's); a larger one (a
        // warp), any other state's record (a seat, a hold, a knockback, a revive, a dash) and the client's own hard cases
        // snap as in the client
        if (Playout != null && Playout.Delay > 0 && !hard && Continuous(s) && Blends(Cur))
        {
            var drawn = pc.Position + smooth.Offset;
            var to = snap ? r.Position : new Vector3(r.Position.X, r.Position.Y, pc.Position.Z);
            if (to == pc.Position) return;
            if (smooth.Place(drawn, to)) { Smoothed++; pc.Position = to; if (s == StateGlide) GlideHeight(r); return; }
        }
        else if (Playout != null && !snap && s == StateGlide) { GlideHeight(r); return; }
        if (snap && (d.X != 0 || d.Y != 0 || dz != 0))
        {
            Snaps++;
            LastSnap = MathF.Sqrt(dist * dist + dz * dz);
        }
        if (snap) { pc.Position = r.Position; smooth.Clear(); }
    }

    /// <summary>
    /// A glide's height from its record (a departure from the client, which leaves a height up to 400 off alone). Both sides
    /// run the climb and the sway on their own clock from the enter (<see cref="GlideEnter"/>). When the first records come
    /// late, as after a pause of the server, the watcher's clock stays that much behind and the glider is drawn up to a few
    /// hundred units off until it lands. A glide has a record every frame, so the height follows them; the step is drawn
    /// away, a large one over a few records.
    /// </summary>
    void GlideHeight(SyncRecord r)
    {
        var at = pc.Position;
        var drawn = at + smooth.Offset;
        float z = Math.Clamp(r.Position.Z, drawn.Z - GlideHeightStep, drawn.Z + GlideHeightStep);
        if (z == at.Z) return;
        var to = new Vector3(at.X, at.Y, z);
        if (smooth.Place(drawn, to)) { Smoothed++; pc.Position = to; }
    }

    /// <summary>The farthest a glide's record puts the height from the drawn one: under <see cref="SmoothOffset.Max"/>.</summary>
    const float GlideHeightStep = 100f;

    /// <summary>How many records moved the PC by putting it on the record's position (<see cref="Correct"/>), and how far
    /// the last one moved it: the live log's measure of a remote PC that jumps instead of walking.</summary>
    public int Snaps { get; private set; }
    public float LastSnap { get; private set; }

    /// <summary>vfunc_28 of the current state (State::vfunc_28 is false; StateJump's and StateCoupleEmotion's are m_n10 !=
    /// the record's sub, statejump.cpp:342-345, statecoupleemotion.cpp:756-759; StateEmotion's (@0x1417c4270, stateemotionidle.cpp:339-344) no data or another emotion than
    /// the record's m_n64).</summary>
    bool StateForces(SyncRecord r) => Cur == StateJump ? subs[StateJump] != r.Sub
        : Cur == StateCoupleEmotion ? subs[StateCoupleEmotion] != r.Sub    // StateCoupleEmotion::vfunc_28 @0x140b81f70
        : Cur == StateFishing ? subs[StateFishing] != r.Sub                // StateFishing::vfunc_22 @0x140ddb4e0 (statefishingdata.cpp:418-425)
        : Cur == StateGlide ? Glide == null || Glide.RowId == 0 || Glide.RowId != r.GlideId   // StateGlide::vfunc_28 @0x1417c9660 (stateglide.cpp:268-273)
        : Cur == StateMicroGameRps ? subs[StateMicroGameRps] != r.Sub || !RpsSame(r.SpecialTail)   // StateMicroGameRps::vfunc_28 @0x140b87100
        : Cur == StateMicroGameCoupleDance ? subs[StateMicroGameCoupleDance] != r.Sub || !CoupleDanceSame(r.SpecialTail)   // StateMicroGameCoupleDance::vfunc_28 @0x140b89350
        : Cur == StateWeddingEmotion ? WeddingDiffers(r)
        : Cur == StateTriggerFollowNpc ? followNpc != r.SkillId           // StateTriggerFollowNpc::vfunc_25 @0x1417c4fe0 (:568-578)
        : Cur == StateEmotion && (!emotionData || emotionId != r.SkillId);

    /// <summary>FUN_140b87210 -> StateMicroGameRpsData::FUN_1417c16b0: the kept data's card, mode and action are the record's
    /// (false without data).</summary>
    bool RpsSame(byte[] tail) =>
        rpsRead && RpsSyncTail.TryRead(tail, out var b)
        && rps.Card == b.Card && rps.Mode == b.Mode && rps.Action == b.Action;

    /// <summary>FUN_140b89410 -> StateMicroGameCoupleDanceData::FUN_1417c1990 (state.cpp:2239): compares m_str.</summary>
    bool CoupleDanceSame(byte[] tail) =>
        coupleDanceRead && CoupleDanceSyncTail.TryRead(tail, out var b) && coupleDance.Action == b.Action;

    /// <summary>StateWeddingEmotion::vfunc_22 (@0x140ac7090, stateweddingemotiondata.cpp:233-253): the record wants another
    /// animation: the table flag differs, or with the table another code, else another m_str70.</summary>
    bool WeddingDiffers(SyncRecord r)
    {
        WeddingEmotionSyncTail.TryRead(r.SpecialTail, out var t);
        if (wedding.UseTable != t.UseTable) return true;
        return wedding.UseTable ? wedding.Code != t.Code : !string.Equals(weddingRecordAnim, r.GrabNode ?? "", StringComparison.Ordinal);
    }

    /// <summary>A swim gem put on this PC: the current state's vfunc_29 (SwimEffects.SwimGemEquipped).</summary>
    public void SwimGemEquipped() => SwimTubes.SwimGemEquipped(Cur, subs[Cur]);

    /// <summary>
    /// CStateManager::ChangeState (@0x1417dafa0, statemanager.cpp:300-325): an unregistered id is ignored; the same state
    /// unforced only takes the sub (State::vfunc_25: if (n) vfunc_2(n)); else the old state's vfunc_5, the sub, then the new
    /// state's vfunc_4. StateSkill first flushes the queue.
    /// </summary>
    public void ChangeState(int state, int sub = 0, bool force = false)
    {
        if (state < 0 || state > 255 || !registered[state]) return;
        // StateReact / StateInteraction / StateHomemade::vfunc_25 return false (statereact.cpp:276-280,
        // stateinteractdata.cpp:429, statehomemade.cpp:284): the same state enters again
        if (state == Cur && !force && Cur is not (StateReact or StateInteraction or StateHomemade))
        {
            if (sub != 0 && Cur == StateWaitingSelect) { WaitingSelectSub(sub); NotifyWeaponKey(); return; }   // State::vfunc_25 -> vfunc_2
            if (sub != 0) subs[Cur] = sub;
            if (sub != 0 && Cur == StateStun) { Stun.SetSub(sub); StunShow(); }   // StateStun::vfunc_2 (statestun.cpp:202-210)
            if (sub != 0 && Cur == StateBanner) BannerSub(sub);                  // StateBanner::vfunc_2 (@0x140b7eff0)
            if (sub != 0 && Cur == StatePlayInstrument) PlayInstrumentSubChanged?.Invoke(sub);   // StatePlayInstrument::vfunc_2 (@0x140ddf9e0)
            NotifyWeaponKey();
            return;
        }
        if (state == StateSkill) FlushRequests();
        if (Cur == StateSkill)
        {
            // StateSkill::vfunc_5(n) (stateskill.cpp:515-567): the record's effects stop at once when the owner is dead or
            // stunned, the next state is StateHit (0xd) or the skill keeps no effect, else they are released; then the end
            // effect, then the loop keep effect stops. Stunned: AdditionalCliList::IsStunned is m_motion.m_nStun, which
            // AdditionalCliList::FUN_1409713b0 (additionalcli_2.cpp:786-830) sets and ResetSums clears at the next sum of a
            // changed list (<see cref="Stunned"/>), whatever state is entered.
            EffectIgnoresHide = castEffects.EndIgnoreHide;   // :543
            castTagIds.End(SkillTagEffects.ExitStops(Dead, Stunned(), state, castNotKeepEffect), StopEffect, ReleaseEffect,
                castEffects.End, InsertEffect);
            EffectIgnoresHide = false;
            SkillExited?.Invoke();
        }
        Exit(Cur, state);
        StopStateEffects();                               // State::vfunc_5's FUN_1417b9310 (state.cpp:614-619)
        Prev = Cur;
        if (sub != 0) subs[state] = sub;
        if (sub != 0 && state == StateStun) Stun.SetSub(sub);
        Cur = state;
        entries++;
        if (!Blends(state)) smooth.Clear();   // a seat, hold, grab, skill, ladder or knockback places the PC itself
        StateChanged?.Invoke(state);
        if (state == StateSkill)
        {
            castNotKeepEffect = nextNotKeepEffect;
            castEffects = nextEffects;
            SkillEntered?.Invoke();
        }
        StopStateEffects();                               // State::vfunc_4's FUN_1417b9310 (state.cpp:601-611)
        Enter(state);
        NotifyWeaponKey();
    }

    // ---- the state effects (StateEffectMgr) ----------------------------------------------------------------------------

    /// <summary>StateEffectMgr::GetEffects (@0x140c9fa00, stateeffectmgr.cpp:116-146) for this PC: the state type, the PC's
    /// emotion (PCBase::FUN_14166f6d0, <see cref="EmotionId"/>) and the list each kept effect's nonzero id is added to (the
    /// effects kept on the PC, FUN_1411a49c0 with SetActor and its object kind).</summary>
    public System.Action<int, int, System.Collections.Generic.List<int>> StateEffects;
    readonly System.Collections.Generic.List<int> stateEffectIds = new();
    /// <summary>The ids of the state effects kept now (State m_ids; for tests).</summary>
    public System.Collections.Generic.IReadOnlyList<int> StateEffectIds => stateEffectIds;
    /// <summary>The field's effect layer now (null without one): the layer numbers its kept ids again in each field, so the
    /// ids are stopped only in the layer they were kept in (the scope check of <see cref="SwimEffects"/> and the face's
    /// FieldScopedEffects).</summary>
    public System.Func<object> StateEffectScope;
    object stateEffectScope;

    /// <summary>State::FUN_1417b9310 (@0x1417b9310, state.cpp:942-949): each kept state effect stops at once
    /// (CEffectService::FUN_1411a6060), the list cleared. Each state keeps its own list, which its entry and exit clear, so
    /// only the current state's can hold ids and one list does for all.</summary>
    void StopStateEffects()
    {
        if (stateEffectIds.Count == 0) return;
        if (ReferenceEquals(stateEffectScope, StateEffectScope?.Invoke()))
            foreach (int id in stateEffectIds) StopEffect?.Invoke(id);
        stateEffectIds.Clear();
        stateEffectScope = null;
    }

    /// <summary>The PC's teardown: State's destructor (state.h:104, the dtor beside slots 4/5) runs FUN_1417b9310, so the
    /// kept state effects of a PC that leaves the field (or is added again) in an emotion state stop with it; and
    /// StateGlide's (stateglide.cpp:99-106) stops its m_nEffect when set, so a PC freed mid-glide stops its glide effect.
    /// StateSkill's (~StateSkill @0x1417e5210, stateskill.cpp:354-367) runs StopRecordEffects (@0x1417f1060, :2296-2310): a PC
    /// (or ridee) freed in a cast stops the record's motion, loop and tag effects at once, with no end effect and nothing
    /// released. Its loop keep effect, which only the state's exit stops (:567), goes with them here: it is kept on the body
    /// that is freed.</summary>
    public void FreeStateEffects() { StopStateEffects(); StopGlideEffect(); FreeCastEffects(); }

    void FreeCastEffects()
    {
        if (castTagIds.Count == 0) return;
        bool here = ReferenceEquals(castEffectScope, StateEffectScope?.Invoke());
        castTagIds.End(true, here ? StopEffect : null, null);
        castEffectScope = null;
    }

    /// <summary>State::FUN_1417b92a0 (@0x1417b92a0, state.cpp:934-939): the kept state effects stop, then the current state's
    /// (vfunc_1) effects of StateEffectMgr are kept.</summary>
    void StartStateEffects()
    {
        StopStateEffects();
        StateEffects?.Invoke(Cur, EmotionId, stateEffectIds);
        if (stateEffectIds.Count != 0) stateEffectScope = StateEffectScope?.Invoke();
    }

    // ---- the emotion states ------------------------------------------------------------------------------------------

    /// <summary>
    /// StateEmotion::vfunc_4 @0x1417c3990 (stateemotionidle.cpp:208-241) past State::vfunc_4, for another PC (the held item's
    /// SendRequestCube is MyPC's): the record's StateEmotionData; a skill without a row or that is no main type 0xe keeps the
    /// state with nothing played; else m_strAnim = paramStr, the name tag offsets (offsetNameTag), the face
    /// (FUN_14166ef10(anim, 1, 0, false)), the state effects (State::FUN_1417b92a0, <see cref="StartStateEffects"/>), and
    /// the emotion's anim (kind 0) played from its start into m_strLoop.
    /// </summary>
    void EmotionEnter()
    {
        emotionData = true;
        emotionId = pendingEmotion;
        emotionLeft = -1;
        var row = Emotion?.Row(emotionId);
        if (row == null || row.MainType != 0xe) return;
        emotionAnim = row.ParamStr ?? "";
        Emotion.Offsets(row.OffsetNameTag, row.OffsetHpBar);
        Emotion.Face(emotionAnim);
        StartStateEffects();
        emotionLoop = Emotion.Animation(emotionAnim, 0);
        if (emotionLoop != null) EmotionPlay(emotionLoop, true);
    }

    /// <summary>
    /// StateEmotionIdle::vfunc_4 @0x1417c5d10 (:657-688): the timer reset, m_n10 = 0x6f, the StateEmotionIdleData; a skill
    /// without a row or that is no main type 0xe goes to StateIdle; else m_strAnim, the face, the name tag offsets and the
    /// idleAnim (kind 1) played from its start, then the state effects (FUN_1417b92a0, <see cref="StartStateEffects"/>).
    /// </summary>
    void EmotionIdleEnter()
    {
        subs[StateEmotionIdle] = EmotionIdleSub;
        idleData = true;
        idleId = pendingEmotion;
        emotionLeft = -1;
        var row = Emotion?.Row(idleId);
        if (row == null || row.MainType != 0xe) { ChangeState(StateIdle); return; }
        idleAnim = row.ParamStr ?? "";
        Emotion.Face(idleAnim);
        Emotion.Offsets(row.OffsetNameTag, row.OffsetHpBar);
        if (Emotion.Animation(idleAnim, 1) is { } idle) EmotionPlay(idle, true);
        StartStateEffects();
    }

    /// <summary>PlayAnimation(name, 1, bForce, false) and its EndOfSequence: at a clamped sequence's end and, INFERRED
    /// (NiActorManager's END_OF_SEQUENCE is engine code, not in the decomp), at the end of each pass of a looped one: all
    /// 126 KMS emotions whose anim loops have an idleAnim, which StateEmotion reaches only from its EndOfSequence.</summary>
    void EmotionPlay(string sequence, bool force)
    {
        var p = Emotion.Play(sequence, force);
        if (!p.Played) return;
        emotionLeft = p.Length > 0 ? p.Length : -1;
        emotionPeriod = p.Loops && p.Length > 0 ? p.Length : -1;
    }

    /// <summary>The played sequence's EndOfSequence came this frame, once (a loop's again each pass).</summary>
    bool EmotionSequenceEnded(float dt)
    {
        if (emotionLeft < 0) return false;
        emotionLeft -= dt;
        if (emotionLeft > 0) return false;
        emotionLeft = emotionPeriod > 0 ? Math.Max(emotionLeft + emotionPeriod, 1e-3) : -1;
        return true;
    }

    /// <summary>StateEmotion::EndOfSequence @0x1417c4150 (:325-336): with an idleAnim (into m_strLoop) on to
    /// StateEmotionIdle with the emotion, else StateIdle.</summary>
    void EmotionEndOfSequence()
    {
        if (Emotion?.Animation(emotionAnim, 1) is { } idle)
        {
            emotionLoop = idle;
            pendingEmotion = emotionId;
            ChangeState(StateEmotionIdle);
        }
        else ChangeState(StateIdle);
    }

    /// <summary>
    /// StateEmotionIdle's frame for another PC: its EndOfSequence (@0x1417c6940, :832-840) puts a bore sub back to 0x6f;
    /// vfunc_9 (@0x1417c6810, :806-829) plays the sub's kind (0x6f idleAnim, 0x70-0x72 the bore kinds 2-4) without bForce.
    /// The bore pick (vfunc_8's timer) is MyPC's input: another PC's sub comes from its records (ChangeState's sub).
    /// </summary>
    void EmotionIdleFrame(float dt)
    {
        if (EmotionSequenceEnded(dt) && subs[StateEmotionIdle] != EmotionIdleSub) subs[StateEmotionIdle] = EmotionIdleSub;
        int kind = subs[StateEmotionIdle] switch { 0x70 => 2, 0x71 => 3, 0x72 => 4, _ => 1 };
        if (Emotion?.Animation(idleAnim, kind) is { } next) EmotionPlay(next, false);
    }

    // ---- StateStun ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// The stun buff's entry this frame (AdditionalCliList::FUN_1409713b0 @0x1409713b0, additionalcli_2.cpp:829-831, from
    /// AdditionalCliList::Update after the PC's state frame): the stun animation kept (:830), then
    /// vfunc_59(0x12, StateStunData(stun), sub, 0) through PC::vfunc_59 (<see cref="Allows"/>) and CStateManager::ChangeState
    /// (statemanager.cpp:291-316): a running StateStun only takes the sub (State::vfunc_25 -> StateStun::vfunc_2); else the old
    /// state's exit, the sub, then StateStun::vfunc_4 with the stun as the kind. Returns true when StateStun was entered now.
    /// A riding PC passes the state to its ridee (PCBase::vfunc_59, pcbase.cpp:1107-1110), whose manager has no StateStun
    /// (Ridee's constructor registers 1, 2, 4, 5, 6, 0x10, 0x1b, 0x16, 0x35 and 0x46, ridee.cpp:365-374), so ChangeState
    /// returns at its lookup (statemanager.cpp:295): neither the rider nor the mount changes state.
    /// </summary>
    public bool BuffStun(int stun, int sub, string animation, long hp, long hpMax)
    {
        FlushHeld();                             // the held records came before this packet (playout)
        StunAnimation = animation;
        if (!Allows(StateStun, hp, hpMax)) return false;
        if (Cur == StateRide && Ridee != null) return false;
        bool running = Cur == StateStun;
        pendingStunKind = stun;
        ChangeState(StateStun, sub);
        pendingStunKind = null;
        return !running && Cur == StateStun;
    }

    /// <summary>
    /// StateStun::vfunc_3 (statestun.cpp:127-158) after its zero move: nothing while the PC's buffs stun it
    /// (<see cref="Stunned"/>, FUN_1409709b0); else the plain, snare, vomit, frozen, stuck and own-animation subs enter
    /// StateIdle (vfunc_59(1)), 0x41 lets the body play on first, and the lie subs stand up once (0x3f). Then the played
    /// sequence's end, StateStun::EndOfSequence (:162-195, <see cref="Ms2.Net.Replay.StunState.SequenceEnd"/>), at each throw
    /// of its "end" key (once per pass of a looping kf, once for a clamped one, <see cref="SequenceEndClock"/>): 0x3f, 0x42
    /// and 0x43 enter StateIdle, 0x3d lies on (0x3e), 0x44 and 0x45 play their phase again, 0x46 its animation from the start.
    /// The clock is the body's sequence's: it runs on across StateStun's exit and entry, so a snare the buff enters again in
    /// the frame its end left (its body still on Snare_A, which the entry's play without force leaves going) ends again a
    /// pass later.
    /// Every play of the body sets the clock (<see cref="BodySequenceBegun"/>), so a stun phase the body lacks (its play starts
    /// nothing) takes the "end" key of the sequence the body plays on, whichever state played it.
    /// </summary>
    void StunFrame(float dt)
    {
        var step = Stun.Step(Stunned(), stunEnd, bodyTime - dt, bodyTime, StunAnimation);
        if (step == StunState.StepResult.Leaves) ChangeState(StateIdle);
        else if (step == StunState.StepResult.Plays) StunShow();   // a sequence started this frame runs from the next
    }

    int stunPlaysShown;

    /// <summary>What StateStun asked of the body since the last call: a new PlayAnimation(name, 1, bForce, false) (the kf's
    /// own cycle), whose "end" key times its EndOfSequence from now; a play the body does not start (the one playing without
    /// force, or a name it lacks) keeps the clock it had. Then the pause.</summary>
    void StunShow()
    {
        if (Stun.Plays != stunPlaysShown)
        {
            stunPlaysShown = Stun.Plays;
            if (!string.IsNullOrEmpty(Stun.Played) && Emotion != null)
            {
                int before = bodyPlays;
                var p = Emotion.Play(Stun.Played, Stun.Force);
                // a body that reports its plays set the clock already (with its blend's held start)
                if (p.Played && bodyPlays == before) stunEnd = SequenceEndClock.Start(bodyTime, p.EndKey, p.Length, p.Loops);
            }
        }
        bool paused = Cur == StateStun && Stun.Paused;
        if (paused == stunPausedShown) return;
        stunPausedShown = paused;
        StunPaused?.Invoke(paused);
    }

    int bodyPlays;

    /// <summary>
    /// The body began a sequence, or went on with the one playing (every play: an action's, a named one, a cast's, a hit's, an
    /// emotion's, StateStun's own). The "end" key it throws is the EndOfSequence of whichever state runs (NiActorManager's
    /// callback for every sequence, animationcallbackmanager.cpp:163-164, through PCBase::EndOfSequence pcbase.cpp:1045-1048
    /// to CStateManager::OnEndOfSequence statemanager.cpp:510-514), so it is the clock StateStun reads (<see cref="StunFrame"/>).
    /// <paramref name="delay"/>: seconds from now to the sequence's time 0 (a BLEND's held first frame; negative for a
    /// sequence already that far in); <paramref name="endKey"/> negative when it has no "end" key (it never throws one).
    /// </summary>
    public void BodySequenceBegun(double delay, double endKey, double duration, bool loops, double speed)
    {
        bodyPlays++;
        stunEnd = SequenceEndClock.Start(bodyTime + delay, endKey, duration, loops, speed);
    }

    // ---- StateHold ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// StateHold::vfunc_4 (@0x1417cbcb0, stateholddata.cpp:178-202): StateMoveSkill::vfunc_4 (State::vfunc_4 -> State::vfunc_10
    /// sets m_f938 = 1f; without a level row of the data's skill, vfunc_38 (statemanager.cpp:745-754), the fallback StateJump
    /// sub 0x22, stateholddata.cpp:146-153), StopJump, the StateHoldData taken, FUN_1417ccd50's m_bRiding (the held PC has a
    /// ridee: <see cref="HoldRiding"/>), the shadow off (vfunc_31(false)), the rotation kept (m_kDir) for vfunc_5, and the
    /// hit report reset (FUN_140cfaf30) with ClearCollisionFlags. Every StateHoldData the client makes (the hold action,
    /// actionkeyobject.cpp:2273, MyPC's, mypc.cpp:3448, the ride passenger's, scenestategame.cpp:12083, the cast's end,
    /// stateskill.cpp:2815) keeps its ctor's skill 0x1312d1f level 1, which the skill table has (the data test
    /// HoldSkillLevelRowIsInTheSkillTable), so a retail record never meets the fallback.
    /// </summary>
    void HoldEnter()
    {
        pc.AnimSpeed = 1f;
        // Deviation: the client's StateMoveSkill::vfunc_4 sends the PC to its fallback and then runs the rest of this enter
        // (the shadow off, the hit reset); the port stops here, as StateClimb's enter does. No retail record reaches it.
        if (HasSkillLevel != null && !HasSkillLevel(pendingMoveSkill, pendingMoveLevel)) { ChangeState(StateJump, 0x22); return; }
        pc.StopJump();
        HoldTargetId = pendingHoldId;
        HoldNode = pendingHoldNode;
        // FUN_1417ccd50 (stateholddata.cpp:222-237): WorldService::FindPCById of the target, riding when it has a ridee
        var t = pc.FindHoldTarget(HoldTargetId, HoldNode);
        HoldRiding = t.Kind == HoldKind.Pc && t.HasRidee;
        ShadowVisible?.Invoke(false);
        holdDir = pc.RotationZ;
        pc.ClearHits();
    }

    /// <summary>StateHoldData's ctor skill (0x1312d1f, stateholddata.cpp:106-110).</summary>
    public const int HoldSkill = 0x1312d1f;
    /// <summary>StateHold::m_bRiding (FUN_1417ccd50): the held PC has a ridee (a ride passenger). StateHold::vfunc_15 and
    /// vfunc_16 (stateholddata.cpp:383-396) answer 0 while it is set (WeaponStance.StateHoldsWeapons / StateForces).</summary>
    public bool HoldRiding { get; private set; }

    /// <summary>
    /// StateHold::vfunc_3 (@0x1417cbfa0, stateholddata.cpp:204-248): with the held actor alive and its node found, an npc
    /// or any actor but a PC or a ridee puts the PC on the node's world translation turned by its world rotation
    /// (ToEulerAnglesXYZ times -57.2957764 through vfunc_21, only when the angles are unique); a PC target with the asker's
    /// seat on its ridee puts the PC on the seat (Ridee::FUN_1417083a0: vfunc_19 and vfunc_21 of FUN_140a0b1f0's angles,
    /// unique or not), a PC target without one leaves it; else the fallback state (StateMoveSkill m_nFallbackState 6,
    /// m_nFallbackSub 0x22: StateJump). No vfunc_68 runs: no gravity, no turn. vfunc_21 gets all three angles
    /// (<see cref="TurnByNode"/>; ridee.cpp:1275-1290 for the seat, FUN_140a0b1f0 beameffect.cpp:223-229).
    /// </summary>
    void HoldMove()
    {
        var t = pc.FindHoldTarget(HoldTargetId, HoldNode);
        if (!t.HasNode || t.Kind == HoldKind.None || t.Dead)
        {
            ChangeState(StateJump, 0x22);            // StateHold::ChangeState: vfunc_59(m_nFallbackState, 0, m_nFallbackSub, 0)
            return;
        }
        if (t.Kind == HoldKind.Pc)
        {
            if (!t.HasSeat) return;
            EulerXYZ(t.SeatRow0, t.SeatRow1, t.SeatRow2, out var seat);   // FUN_140a0b1f0, unique or not (z 0 when not)
            pc.Position = t.SeatPosition;
            Turn(seat * -57.295776f);
            return;
        }
        if (t.Kind == HoldKind.Ridee) return;
        TurnByNode(t);
        pc.Position = t.NodePosition;
    }

    /// <summary>PCBase::vfunc_21 (@0x14166bb60, pcbase.cpp:930-936) with the z angle alone: the body upright. The fixed Z
    /// rotation (TryGetFixedZRotation) is the body's own setter.</summary>
    void Turn(float z) => pc.RotationZ = z;

    /// <summary>PCBase::vfunc_21 (@0x14166bb60, pcbase.cpp:930-936) with all three angles (degrees), then
    /// GameObject::vfunc_21 (<see cref="IRemotePc.SetRotation"/>; the body's setter replaces z by the fixed Z rotation).</summary>
    void Turn(Vector3 angles) => pc.SetRotation(angles);

    /// <summary>The node placements' turn (StateGrabTarget::vfunc_3 statedatagrabtarget.cpp:134-139, StateHold::vfunc_3
    /// stateholddata.cpp:233-238, StateSkill::FUN_1417efbe0 stateskill.cpp:3203-3209): ToEulerAnglesXYZ of the node's world
    /// rotation and, only when it is unique, vfunc_21(angles * -57.2957764), all three angles.</summary>
    void TurnByNode(in HoldTarget t)
    {
        if (EulerXYZ(t.NodeRow0, t.NodeRow1, t.NodeRow2, out var a)) Turn(a * -57.2957764f);
    }

    /// <summary>efd::Matrix3::ToEulerAnglesXYZ (Matrix3_Win32.cpp:938-973), radians: y = -asin(m[0][2]); inside
    /// (-pi/2, pi/2) by EE_RIGHT_ANGLE_EPSILON x = FastATan2(m[1][2], m[2][2]), z = FastATan2(m[0][1], m[0][0]) and true;
    /// past +pi/2 x = FastATan2(m[1][0], m[1][1]), past -pi/2 x = -FastATan2(m[1][0], m[1][1]), z = 0 and false (not
    /// unique). <see cref="FastAtan2"/>.</summary>
    public static bool EulerXYZ(Vector3 row0, Vector3 row1, Vector3 row2, out Vector3 angles)
    {
        float y = -MathF.Asin(Math.Clamp(row0.Z, -1f, 1f));
        const float Edge = MathF.PI / 2 - 1e-3f;     // EE_HALF_PI - EE_RIGHT_ANGLE_EPSILON
        if (y < Edge && y > -Edge)
        {
            angles = new Vector3(FastAtan2(row1.Z, row2.Z), y, FastAtan2(row0.Y, row0.X));
            return true;
        }
        float x = FastAtan2(row1.X, row1.Y);
        angles = new Vector3(y > -Edge ? x : -x, y, 0f);   // +x past +pi/2, -x past -pi/2
        return false;
    }

    /// <summary>efd::Matrix3::FromEulerAnglesXYZ (Matrix3_Win32.cpp:1146-1154), radians: MakeXRotation(x) *
    /// (MakeYRotation(y) * MakeZRotation(z)), returned as its rows; the body's rotation for vfunc_21's angles over
    /// -57.2957764 (<see cref="IRemotePc.SetRotation"/>).</summary>
    public static (Vector3 Row0, Vector3 Row1, Vector3 Row2) FromEulerXYZ(Vector3 radians)
    {
        float sx = MathF.Sin(radians.X), cx = MathF.Cos(radians.X);
        float sy = MathF.Sin(radians.Y), cy = MathF.Cos(radians.Y);
        float sz = MathF.Sin(radians.Z), cz = MathF.Cos(radians.Z);
        // Y * Z: rows (cy cz, cy sz, -sy), (-sz, cz, 0), (sy cz, sy sz, cy); X rows (1,0,0), (0,cx,sx), (0,-sx,cx)
        var yz0 = new Vector3(cy * cz, cy * sz, -sy);
        var yz1 = new Vector3(-sz, cz, 0f);
        var yz2 = new Vector3(sy * cz, sy * sz, cy);
        return (yz0, cx * yz1 + sx * yz2, -sx * yz1 + cx * yz2);
    }

    /// <summary>efd::Matrix3::ToEulerAnglesXYZ (Matrix3_Win32.cpp:938-951) from row 0: y = -asin(m[0][2]), and when y is
    /// inside (-pi/2, pi/2) by EE_RIGHT_ANGLE_EPSILON, z = FastATan2(m[0][1], m[0][0]) and true.</summary>
    public static bool EulerZ(Vector3 row0, out float z)
    {
        float y = -MathF.Asin(Math.Clamp(row0.Z, -1f, 1f));
        const float Edge = MathF.PI / 2 - 1e-3f;     // EE_HALF_PI - EE_RIGHT_ANGLE_EPSILON
        bool unique = y < Edge && y > -Edge;
        z = unique ? FastAtan2(row0.Y, row0.X) : 0f;
        return unique;
    }

    /// <summary>efd::FastATan2 (EEMath.cpp:20-87): the degree 9 polynomial (within 1e-5 of atan) on |z| &lt;= 1, the 1/z
    /// identity past it, and the quadrant fix; (0, 0) gives 0, (0, x &lt; 0) gives +pi.</summary>
    public static float FastAtan2(float y, float x)
    {
        if (x == 0f && y == 0f) return 0f;
        float offset = 0f, z;
        if (MathF.Abs(y) > MathF.Abs(x))
        {
            z = x / y;
            if (z > 0f) offset = MathF.PI / 2;
            else if (z < 0f) offset = -MathF.PI / 2;
            else return y > 0f ? MathF.PI / 2 : -MathF.PI / 2;
        }
        else
        {
            z = y / x;
            if (z == 0f) return x > 0f ? 0f : MathF.PI;
        }
        float z2 = z * z;
        float r = 0.0208351f;
        r *= z2; r -= 0.0851330f;
        r *= z2; r += 0.1801410f;
        r *= z2; r -= 0.3302995f;
        r *= z2; r += 0.9998660f;
        r *= z;
        if (offset != 0f) r = offset - r;
        if (y < 0f && x < 0f) r -= MathF.PI;
        if (y > 0f && x < 0f) r += MathF.PI;
        return r;
    }

    /// <summary>
    /// StateHold::vfunc_9 (@0x1417cc5a0, stateholddata.cpp:277-374): the held npc 0xa7e02a plays "Ride_Idle_U", the npcs
    /// 0xadf341 / 0xadf342 "Idle_A", a PC target its mount's passenger sequence, and any other actor HOLD_IDLE (0x3e,
    /// PlayAnimationById); all at FUN_1416713c0() without a restart.
    /// </summary>
    void HoldFrame()
    {
        var t = pc.FindHoldTarget(HoldTargetId, HoldNode);
        if (t.Kind == HoldKind.None) return;
        if (t.Kind == HoldKind.Npc)
        {
            if (t.NpcId == 0xa7e02a) { pc.PlaySequence("Ride_Idle_U", pc.AnimSpeed); return; }
            if (t.NpcId == 0xadf341 || t.NpcId == 0xadf342) { pc.PlaySequence("Idle_A", pc.AnimSpeed); return; }
        }
        else if (t.Kind == HoldKind.Pc)
        {
            if (t.HasSeat) pc.PlaySequence(StateRideAnim.ForPassenger(t.RideeState, t.RideeSub, t.RideeSpIdle, t.Seat), t.RideeAnimSpeed);
            return;
        }
        if (!pc.IsAction(ActHoldIdle)) pc.PlayAction(ActHoldIdle, pc.AnimSpeed, false);
    }

    // ---- StateGrabTarget ---------------------------------------------------------------------------------------------

    /// <summary>
    /// StateGrabTarget::vfunc_4 (@0x141024430, statedatagrabtarget.cpp:83-106) past State::vfunc_4 (State::vfunc_10 sets
    /// m_f938 = 1f): no StateDataGrabTarget goes to StateIdle (vfunc_59(1)); else StopJump, the shadow off (vfunc_31(false)),
    /// the position and rotation kept (m_kPos, m_kDir), then the hit report reset and the collision flags cleared
    /// (<see cref="IRemotePc.ClearHits"/>): a release in the air falls instead of landing at once. The held item's
    /// SendRequestCube is MyPC's (FUN_1417b84b0).
    /// </summary>
    void GrabEnter()
    {
        pc.AnimSpeed = 1f;
        if (!pendingGrab) { ChangeState(StateIdle); return; }
        pendingGrab = false;
        GrabTargetId = pendingGrabId;
        GrabNode = pendingGrabNode;
        pc.StopJump();
        ShadowVisible?.Invoke(false);
        grabDir = pc.RotationZ;
        pc.ClearHits();
    }

    /// <summary>
    /// StateGrabTarget::vfunc_3 (@0x141024680, statedatagrabtarget.cpp:118-144): a grabber that is gone, dead or stunned
    /// (FUN_1409709b0) drops the PC into StateFall (vfunc_59(5)); with its node found the PC is turned by the node's world
    /// rotation (ToEulerAnglesXYZ times -57.2957764 through vfunc_21, only when the angles are unique), put on the node's
    /// world translation (vfunc_19) and plays STUN (0x28, PlayAnimationById: FUN_1416713c0's rate, no restart); without the
    /// node it stays as it is. No vfunc_68 runs: no gravity, no turn. vfunc_8 (no input) is empty. vfunc_21 gets all three
    /// angles (<see cref="TurnByNode"/>).
    /// </summary>
    void GrabMove()
    {
        var t = pc.FindGrabTarget(GrabTargetId, GrabNode);
        if (t.Kind == HoldKind.None || t.Dead || t.Stunned)
        {
            ChangeState(StateFall);
            return;
        }
        if (!t.HasNode) return;
        TurnByNode(t);
        pc.Position = t.NodePosition;
        if (!pc.IsAction(ActStun)) pc.PlayAction(ActStun, pc.AnimSpeed, false);
    }

    /// <summary>
    /// PC::FUN_1416538d0 (@0x1416538d0, pc.cpp:2786-2835) past its gates: vfunc_59(0x2b, StateDataGrabTarget{m_nTarget =
    /// <paramref name="grabberId"/>, m_strNode = <paramref name="node"/>}) unforced, a hit grabbing this PC.
    /// </summary>
    public void Grab(int grabberId, string node)
    {
        FlushHeld();                             // the held records came before this packet (playout)
        pendingGrab = true;
        pendingGrabId = grabberId;
        pendingGrabNode = node ?? "";
        ChangeState(StateGrabTarget);
        pendingGrab = false;
    }

    /// <summary>
    /// CSceneStateGame::FUN_14171e860 (@0x14171e860, scenestategame.cpp:7127-7143), SkillDamage mode 7 (GrabRelease) for
    /// this PC: in StateGrabTarget held by <paramref name="grabberId"/> (StateGrabTarget::FUN_141024a30, m_nTarget ==
    /// the id), vfunc_59(1): StateIdle. True when it let go.
    /// </summary>
    public bool Release(int grabberId)
    {
        FlushHeld();                             // the held records came before this packet (playout)
        if (Cur != StateGrabTarget || GrabTargetId != grabberId) return false;
        ChangeState(StateIdle);
        return true;
    }

    // ---- the states ------------------------------------------------------------------------------------------------

    void Enter(int s)
    {
        switch (s)
        {
            case StatePush:
                // StatePush::vfunc_4 (@0x1417dfbe0, statemanager.cpp:880-885): PlayAnimationById(0x29), KNOCK_BACK; the state
                // has no move or frame of its own (State::vfunc_3 is empty, state.cpp:594-596), so the body holds the
                // sequence until the next record
                pc.PlayAction(ActKnockBack, pc.AnimSpeed, false);
                break;
            case StateRevival:
                // StateRevival::vfunc_4 (@0x1417c32a0, statedead.cpp:324-329): PlayAnimation(vfunc_123(0x33), 1, false),
                // REVIVAL at rate 1
                pc.PlayAction(ActRevival, 1f, false);
                break;
            case StateSpawn:
                // StateSpawn::vfunc_4 (@0x1417f6140, statespawn.cpp:65-76): the shadow off, hide reason 10, and the timer
                // at Unk_Random(GetObjectId()).FUN_1407684c0() % 300 + 100 ms; a record carries no StateSpawnData
                spawnElapsed = 0;
                ShadowVisible?.Invoke(false);
                HideReason?.Invoke(HideReasonSpawn, true);
                spawnWait = (SeededNext(ObjectId) % 300 + 100) / 1000f;
                break;
            case StateTransform:
                // StateTransform::vfunc_4 (@0x1417fe4d0, statetransform.cpp:54-64): the fitting doll effect kept on the PC
                // (its object kind, SetActor), then PlayAnimation("Equip_Change_Mantle_A", 1, false, false); the id before
                // is overwritten, not stopped
                transformEffect = ActorEffect?.Invoke(TransformEffect, 1) ?? 0;
                transformEffectScope = transformEffect != 0 ? StateEffectScope?.Invoke() : null;
                pc.PlayNamed(TransformSequence, 1f);
                break;
            case StateSummon:
                // StateSummon::vfunc_4 (@0x1417f7630, statesummon.cpp:199-272): a record carries no StateSummonData
                // (StateSummon has no vfunc_27), so the item tests do nothing and m_n10 stays the record's sub; for 0x83 the
                // pet-on effect is inserted on the PC (its object kind, SetActor), for another PC only while
                // DisplayShowOnlyMyPet is off; the casting bar is MyPC's
                pc.AnimSpeed = 1f;                            // State::vfunc_4 -> State::vfunc_10
                if (subs[s] == SubSummonPet && ShowOnlyMyPet?.Invoke() != true) InsertEffect?.Invoke(SummonPetEffect);
                break;
            case StateRecall:
                // StateRecall::vfunc_4 (@0x1417f86a0, statesummon.cpp:489-517): PlayAnimation("Object_React_A", 1, false,
                // false); the cube request and the casting bar are MyPC's
                pc.PlayNamed("Object_React_A", 1f);
                break;
            case StateTreeWatering:
                // StateTreeWatering::vfunc_4 (@0x140ad5510): m_spWatering from the record's data; the casting bar is MyPC's
                pc.AnimSpeed = 1f;                            // State::vfunc_4 -> State::vfunc_10
                WateringAnim = pendingWateringAnim;
                break;
            case StateWaitingSelect:
            {
                // CStateManager::ChangeState (statemanager.cpp:306-312) runs vfunc_2(sub) before StateWaitingSelect::vfunc_4
                // (@0x1417ff2e0, statewaitingselect.cpp:166-172): flag 0x10, vfunc_22(ZERO), vfunc_2(0x4d)
                int first = subs[s];
                subs[s] = 0;
                if (first != 0) WaitingSelectSub(first);
                WaitingSelectSub(SubEquipIdle);
                break;
            }
            case StateReact:
            {
                // StateReact::vfunc_4 (@0x140b8d680, statereact.cpp:135-171) -> FUN_140b8e030 (@0x140b8e030,
                // statereact.cpp:320-355): with the reactor's data (else nothing), the data's m_strAnim, else the sub's
                // pick (0x9e create, 0x9f react), through PlayAnimation(name, 1, false, false); the 0x9f cast after it is
                // MyPC's (FUN_1417b84b0)
                string pick = ReactorAnimation?.Invoke(pendingReactId, pendingReactAnim.Length > 0 ? 0 : subs[s]);
                ReactAnim = pick == null ? "" : pendingReactAnim.Length > 0 ? pendingReactAnim : pick;
                if (ReactAnim.Length != 0) pc.PlayNamed(ReactAnim, 1f);
                break;
            }
            case StateWeddingEmotion:
                WeddingEnter();
                break;
            case StateTriggerFollowNpc:
                // StateTriggerFollowNpc::vfunc_4 (@0x1417c4b40, stateemotionidle.cpp:497-519): the record's data (vfunc_27
                // always makes one, :593-597), m_nAnim 0, Idle when no npc of the id is here; the cube request is MyPC's
                followNpc = pendingFollowNpc;
                followAnim = 0;
                if (FollowNpcPose?.Invoke(followNpc) == null) ChangeState(StateIdle);
                break;
            case StateNurturing:
                // StateNurturing::vfunc_4 (@0x140ac09e0, statenurturing.cpp:171-232): PlayAnimation(GetActionAnimation(), 1,
                // false, false), then the nearest cube's pet; the casting bar, the held item's cube request, the feed-item
                // test (FUN_14122bda0) and SendFunctionCubeMode4 are MyPC's (FUN_1417b84b0). The cubes' usable flag
                // (FUN_1412277d0) the client sets from any PC's distance is not set for another PC: it is the own action
                // key's state.
                if (NurturingAnimation?.Invoke(subs[s]) is { Length: > 0 } nurture) pc.PlayNamed(nurture, 1f);
                NurturingEntered?.Invoke(subs[s], pc.Position);
                break;
            case StateTaxiCall:
                pc.AnimSpeed = 1f;                            // State::vfunc_4 -> State::vfunc_10 (statetaxicalldata.cpp:170)
                TaxiCallEntered?.Invoke();
                break;
            case StateInteraction:
                pc.AnimSpeed = 1f;                            // State::vfunc_4 -> State::vfunc_10
                InteractEnter(subs[s]);
                break;
            case StateInteractionNpc:
                // StateInteractionNpc::vfunc_4 (@0x1417d2b30, stateinteractdata.cpp:576-616): a record carries no
                // StateInteractNpcData (the state has no vfunc_27), so the npc's casting animation is never read and
                // "Object_React_A" plays; the held item's cube request and the bar are MyPC's (FUN_1417b84b0). No vfunc_3 of
                // its own: State's (empty), no move
                pc.AnimSpeed = 1f;
                pc.PlayNamed("Object_React_A", 1f);
                break;
            case StateAutoInteraction:
                // StateAutoInteraction::vfunc_4 (@0x1417d3220, stateinteractdata.cpp:684-704): FUN_1417d36b0's
                // "Object_React_C", the held item's cube request for any PC (FUN_1417b8370), the bar MyPC's (FUN_1417b8560).
                // vfunc_3 (@0x1417d3440) runs only m_n48's end, set by MyPC's bar: no move
                pc.AnimSpeed = 1f;
                pc.PlayNamed("Object_React_C", 1f);
                HeldItemDropped?.Invoke();
                break;
            case StateCashCall:
                pc.AnimSpeed = 1f;                            // State::vfunc_4 -> State::vfunc_10 (statecashcalldata.cpp:150)
                CashCallEntered?.Invoke(pendingCashKind);
                break;
            case StateHomeConvenient:
                HomeConvenientEnter();
                break;
            case StateHomemade:
                // StateHomemade::vfunc_4 (@0x140ca4460, statehomemade.cpp:151-190): GetActionAnimation by the sub, the held
                // item's cube request for any PC (FUN_1417b8370); the bar and the cube search are MyPC's (FUN_1417b84b0)
                pc.AnimSpeed = 1f;
                pc.PlayNamed(HomemadeAnimation(subs[s]), 1f);
                HeldItemDropped?.Invoke();
                break;
            case StateObserver:
                // StateObserver::vfunc_4 (@0x140ac3d60, stateobserver.cpp:268-291): the observed target (the record's
                // m_str70) is for MyPC's follow and camera (FUN_140ac45e0, FUN_140ac48e0, FUN_140ac4c00); the head bar
                // goes (the HUD culls state 0x3f), vfunc_23(1) hides the body and vfunc_31(false) turns its shadow off
                BodyShown?.Invoke(false);
                ShadowEnabled?.Invoke(false);
                break;
            case StateTriggerEmotion:
                // StateTriggerEmotion::vfunc_4 (@0x1417c4500, stateemotionidle.cpp:384-415) on the record's default data: no
                // emotion names, mode 0, flag 0, so nothing plays and the sequence playing goes on; vfunc_3 is State's (no
                // move); the cube request is MyPC's
                break;
            case StatePvpWinLose:
            {
                // StatePvPWinLose::vfunc_4 (@0x1412824c0, statepvpwinlose.cpp:37-54): the owner's PvP team picks the entry of
                // MODEPVP_WIN (0x41, sub 0x73) or MODEPVP_DEAD (0x40, sub 0x74), PlayAnimation(FUN_141679170(type, team),
                // 1, false, false); any other sub plays nothing
                int team = PvpTeam?.Invoke() ?? 0;
                if (subs[s] == SubPvpWin) pc.PlayActionEntry(ActModePvpWin, team, 1f);
                else if (subs[s] == SubPvpLose) pc.PlayActionEntry(ActModePvpDead, team, 1f);
                break;
            }
            case StateTalk:
                // StateTalk::vfunc_4 (@0x1417fc0a0, statetalk.cpp:101-136): the talk anims are MyPC's (FUN_1417b8560), so
                // another PC takes sub 0x49 whatever the record's and plays IDLE (vfunc_123(0)) at rate 1 unforced; m_n40
                // is the sub, so a record's 0x4a / 0x4b shows only when it comes after the enter
                subs[s] = SubTalkNone;
                pc.PlayAction(ActIdle, 1f, false);
                talkShown = SubTalkNone;
                break;
            case StateCrawl:
                // StateCrawl::vfunc_4 (@0x1417befc0, state.cpp:1640-1646): the crawl sub whatever the record's, not
                // crawling, the face rests; State::vfunc_4 first sets the rate to 1 (State::vfunc_10)
                pc.AnimSpeed = 1f;
                subs[s] = 0x1c;
                crawling = false;
                Emotion?.FaceRest();                          // FUN_14166f8f0(0, 1)
                break;
            case StateDash:
                DashEnter();
                break;
            case StateSwimDash:
                SwimDashEnter();
                break;
            case StateRope:
                RopeEnter();
                break;
            case StateLadder:
                LadderEnter();
                break;
            case StateClimb:
                ClimbEnter();
                break;
            case StateSkill:
                // StateSkill::vfunc_4 (stateskill.cpp:390-500): vfunc_22(ZERO), vfunc_19(m_ptPos), and, for a PC whose
                // FUN_141489940 is not 10, SetTargetYaw(m_ptRot.z) and vfunc_21(m_ptRot); the motion's start
                // (FUN_1417f0940, stateskill.cpp:2206-2212) clears m_b48
                castEndAge = -1f;
                // vfunc_4 (stateskill.cpp:398-402): m_bCharging, m_fChargeTime, m_fLoopStart cleared; FUN_1417f0940:
                // m_bLoop cleared, m_nRepeat = the motion's loop count, 20 more for another player's charging skill
                castCharging = castLoop = castLoopEnded = false;
                castLoopStart = 0f; castLoopMs = 0; castAttack = 0;
                castRepeat = castLoopCount + (ChargingSkill ? 0x14 : 0);
                MoveInput = Vector2.Zero;
                pc.Position = castPos;
                TargetYaw = castRotZ;
                Turn(castRotZ);
                EffectObjectTurn?.Invoke(castRotZ);   // FUN_141663d00(m_ptRot) (:449-450)
                // vfunc_4 (stateskill.cpp:457-480): the move phases armed, the controller by the motion's movetype
                skillMotion.Enter(pc, castHoldId != 0);
                break;
            case StateHold:
                HoldEnter();
                break;
            case StateGrabTarget:
                GrabEnter();
                break;
            case StateStun:
                // StateStun::vfunc_4 (statestun.cpp:77-113) after ChangeState's vfunc_2(sub): the kind from the data, the
                // set by the sub, the pause (0x41), the buff's animation (0x46) or the phase, then the "Stun" face
                Stun.Enter(pendingStunKind, StunAnimation);
                StunShow();
                Emotion?.Face(StunState.Face);
                break;
            case StateIdle:
                // StateIdle::vfunc_4 (stateidle.cpp:167-191): State::vfunc_4 -> State::vfunc_10 sets m_f938 = 1f;
                // sub 1 (0xc riding a stunt), 7 on water
                pc.AnimSpeed = 1f;
                subs[s] = 1;
                if (pc.OnWater) subs[s] = 7;
                SwimTubes.IdleEntered(pc.OnWater);            // stateidle.cpp:177-183
                Emotion?.FaceRest();                          // FUN_14166f8f0(0, 1), the last line (stateidle.cpp:190)
                break;
            case StateWalk:
                // StateWalk::vfunc_4 (@0x1417ff800, statewalk.cpp:101-154)
                walkSpeed1 = pc.MoveSpeedRate;                // vfunc_96 (statewalk.cpp:103)
                walkSpeed2 = pc.ScaleAnimRate;                // vfunc_97 (statewalk.cpp:104)
                if (pc.OnWater) { ChangeState(StateSwim); return; }
                WalkSpeedBySub();
                WalkGait();                                   // State::vfunc_4 -> StateWalk::vfunc_10 sets m_n48 and m_f938
                break;
            case StateLand:
                // StateLand::vfunc_4 (stateland.cpp:74-101): State::vfunc_4 resets m_f938 = 1f, sub 0x86, the ground
                // ray and refresh, "land", then on water straight to StateIdle
                pc.AnimSpeed = 1f;
                subs[s] = 0x86;
                pc.LandRefresh();
                pc.PlayEffects("land");
                if (pc.OnWater) ChangeState(StateIdle);
                break;
            case StateFall:
                // StateFall::vfunc_4 (@0x1417c6ef0, statefall.cpp:93-130): State::vfunc_4 (@0x1417b7e80, state.cpp:600-610)
                // calls State::vfunc_10 (@0x1417b8090, state.cpp:649-652) -> FUN_141670d80(1f); on water and on the ground
                // it lands at once, else plays the fall sequence at FUN_1416713c0() (statefall.cpp:128).
                // The sequence is the worn set's name + JUMP_FALL when the body has it (CEquipment::GetSetName, statefall.cpp:100-125).
                pc.AnimSpeed = 1f;
                if (pc.OnWater && pc.OnGround) { ChangeState(StateLand); return; }
                pc.PlayAction(ActJumpFall, pc.AnimSpeed, false, setNameFirst: true);
                break;
            case StateFallDamage:
                // StateFallDamage::vfunc_4 (@0x1417c7c90, statefalldamage.cpp:51-70): State::vfunc_4 resets m_f938 = 1f, then
                // FALL_DAMAGE (vfunc_123(0x3f)), the worn set's name + it first, once at FUN_1416713c0(). Another PC enters
                // it only by its records: OnStateFallDamage (scenestategame.cpp:5815-5842) acts on the own PC alone.
                pc.AnimSpeed = 1f;
                pc.PlayAction(ActFallDamage, pc.AnimSpeed, false, setNameFirst: true);
                break;
            case StateJump:
                pc.AnimSpeed = 1f;                            // State::vfunc_4 -> State::vfunc_10
                JumpEnter();
                break;
            case StateRide:
                ShadowVisible?.Invoke(false);                 // StateRide::vfunc_4 (statemanager.cpp:1095)
                Emotion?.FaceRest(false);                     // FUN_14166f8f0(0, 0) (statemanager.cpp:1097)
                break;
            case StateDead:
                // StateDead::vfunc_4 (@0x1417c2530, statedead.cpp:104-171): State::vfunc_4 -> State::vfunc_10 sets m_f938
                pc.AnimSpeed = 1f;
                DeadEntered?.Invoke();
                break;
            case StateHit:
                // StateHit::vfunc_4: State::vfunc_4 -> State::vfunc_10 sets m_f938; m_bC8 cleared last (nothing between
                // reads it)
                pc.AnimSpeed = 1f;
                hitTakesRecords = false;
                HitEntered?.Invoke();
                break;
            case StateSwim:
                // StateSwim::vfunc_4 (stateswim.cpp:89-129): State::vfunc_4 -> StateSwim::vfunc_10 sets m_f938; sub 0x84
                // (a remote ridee never has the RunX flag for 0x85) at the row's raw run speed m_z for a ridee that runs
                // on water (FUN_1417fb370), else at the swim speed
                pc.AnimSpeed = pc.Gait(EffectiveSpeed, pc.RunSpeed, pc.WalkSpeed, out _);
                subs[s] = 0x84;
                Speed = pc.WaterRunner ? pc.RowRunSpeed : pc.SwimSpeed;
                SwimTubes.SwimEntered();                      // stateswim.cpp:93
                break;
            case StateEmotion:
                pc.AnimSpeed = 1f;                            // State::vfunc_4 -> State::vfunc_10
                EmotionEnter();
                break;
            case StateBanner:
                // StateBanner::vfunc_4 (@0x140b7f080): the record's data kept (a record always makes one, vfunc_27) and its
                // banner shown; the entry's sub went through vfunc_2 first (ChangeState), which shows the same id
                BannerId = pendingBanner;
                bannerSub = subs[s];
                BannerChanged?.Invoke(BannerId);
                break;
            case StateUseFurniture:
                // StateUseFurniture::vfunc_4 (@0x141282ca0, stateusefurnituredata.cpp:167-204)
                FurnitureKey = pendingFurnitureKey ?? "";
                pc.AnimSpeed = 1f;                            // State::vfunc_4 -> State::vfunc_10
                FurnitureEntered?.Invoke(FurnitureKey);
                break;
            case StateEmotionIdle:
                pc.AnimSpeed = 1f;
                EmotionIdleEnter();
                break;
            case StateCoupleEmotion:
                // vfunc_4 saves the angles once the record has its data (:428); one without goes to StateIdle at once
                // (:422-427), whose exit never restores them, so saving them first changes nothing
                pc.AnimSpeed = 1f;
                coupleSavedRotZ = pc.RotationZ;
                CoupleEntered?.Invoke();
                break;
            case StatePlayInstrument:
                // StatePlayInstrument::vfunc_4 (@0x140dde460, stateplayinstrumentdata.cpp:227-330): enters at sub 0x7d (or record sub)
                pc.AnimSpeed = 1f;
                if (subs[StatePlayInstrument] == 0) subs[StatePlayInstrument] = PlayInstrumentState.SubIdle;
                PlayInstrumentEntered?.Invoke(PlayInstrumentItemId, subs[StatePlayInstrument]);
                break;
            case StateFishing:
                // StateFishing::vfunc_4 (@0x140dda570, statefishingdata.cpp:201-222): rod from m_str70, sub 0x75 when unset
                pc.AnimSpeed = 1f;
                if (subs[StateFishing] == 0) subs[StateFishing] = SubFishingStart;
                FishingRodId = pendingFishingRod;
                FishingEntered?.Invoke(FishingRodId);
                break;
            case StateGlide:
                GlideEnter();
                break;
        }
    }

    void Exit(int s, int next)
    {
        switch (s)
        {
            case StateNurturing:
                // StateNurturing::vfunc_5 (@0x140ac0f80, statenurturing.cpp:245-265): the casting bar is MyPC's; vfunc_23(0)
                // shows the body, the target pet goes back to idle
                BodyShown?.Invoke(true);
                NurturingExited?.Invoke();
                break;
            case StateTaxiCall:
                TaxiCallLeft?.Invoke();
                break;
            case StateCashCall:
                CashCallLeft?.Invoke();
                break;
            case StateHomeConvenient:
            case StateHomemade:
                // StateHomeConvenient::vfunc_5 (@0x140ddd420, statehomeconvenient.cpp:287-301) / StateHomemade::vfunc_5
                // (@0x140ca4930, statehomemade.cpp:205-218): the bar is MyPC's; any PC (FUN_1417b8370) is shown (vfunc_23(0))
                BodyShown?.Invoke(true);
                break;
            case StateObserver:
                // StateObserver::vfunc_5 (@0x140ac3ed0, stateobserver.cpp:293-302): for another state the body is shown
                // (vfunc_23(0)) and vfunc_31(true) asked; PC::vfunc_31 (pc.cpp:1160-1169) forces false while the
                // current state is 0x3f, and ChangeState runs vfunc_5 before m_nCur changes (statemanager.cpp:295-310),
                // so the client leaves the shadow off until something else enables it. A visible bug: here it comes back.
                if (next != StateObserver)
                {
                    BodyShown?.Invoke(true);
                    ShadowEnabled?.Invoke(true);
                }
                break;
            case StateCrawl:
                // StateCrawl::vfunc_5 (@0x1417bf020, state.cpp:1650-1656): the crawl sub, the row's run speed
                subs[s] = 0x1c;
                Speed = pc.RunSpeed;
                break;
            case StateSpawn:
                // StateSpawn::vfunc_5 (@0x1417f6260, statespawn.cpp:79-90): hide reason 10 off, the shadow on (the mount id
                // it reads is unused); StateTransform::vfunc_5 does nothing of its own, its effect runs on
                HideReason?.Invoke(HideReasonSpawn, false);
                ShadowVisible?.Invoke(true);
                spawnElapsed = 0;
                break;
            case StateSummon:
            case StateRecall:
            case StateTreeWatering:
                // StateSummon / StateRecall / StateTreeWatering::vfunc_5 (@0x1417f7af0, @0x1417f88b0, @0x140ad5830):
                // FUN_14166e0a0, the sequence held where it is (the casting bar is MyPC's)
                pc.StopAnimation();
                break;
            case StateTalk:
                // StateTalk::vfunc_5 (@0x1417fc460, statetalk.cpp:140-147): the kept effect stops (the talk mode packet is
                // MyPC's)
                StopTalkEffect();
                break;
            case StateDash:
                Speed = pc.RunSpeed;                          // StateDash::vfunc_5 (@0x1417bfb70, state.cpp:1799-1804)
                break;
            case StateSwimDash:
                // StateSwimDash::vfunc_5 (@0x1417fb6d0, stateswimdash.cpp:102-108): StateMoveSkill::vfunc_5, the run speed
                // (m_z), StopEffect
                Speed = pc.RunSpeed;
                SwimTubes.StopDash();
                break;
            case StateWalk:
                // StateWalk::vfunc_5 (statewalk.cpp:157-163)
                subs[s] = 0x18;
                Speed = pc.RunSpeed;
                break;
            case StateJump:
                Speed = jumpSavedSpeed;                       // StateJump::vfunc_5 (statejump.cpp:148-158)
                break;
            case StateSwim:
                Speed = pc.RunSpeed;                          // StateSwim::vfunc_5 (stateswim.cpp:132-138)
                SwimTubes.SwimLeft();
                break;
            case StateIdle:
                SwimTubes.IdleLeft();                         // StateIdle::vfunc_5 (stateidle.cpp:202)
                break;
            case StateDead:
                DeadLeft?.Invoke();                           // StateDead::vfunc_5
                break;
            case StateRide:
                ShadowVisible?.Invoke(true);                  // StateRide::vfunc_5 (statemanager.cpp:1103)
                break;
            case StateHit:
                HitLeft?.Invoke();                            // StateHit::vfunc_5: EndLift, then m_bC8 set
                hitTakesRecords = true;
                break;
            case StateBanner:
                // StateBanner::vfunc_5 (@0x140b7f150): m_n10 = 0 and the banner taken down
                bannerSub = 0;
                subs[s] = 0;
                BannerChanged?.Invoke(0);
                break;
            case StateUseFurniture:
                // StateUseFurniture::vfunc_5 (@0x141284050, stateusefurnituredata.cpp:318-358)
                FurnitureKey = "";
                subs[s] = 0;
                FurnitureLeft?.Invoke();
                break;
            case StateEmotion:
                // StateEmotion::vfunc_5 (@0x1417c3cb0, stateemotionidle.cpp:244-252): m_n10 0, the offsets 0 and, unless the
                // next state is StateEmotionIdle, the face rests
                subs[s] = 0;
                emotionLeft = -1;
                Emotion?.Offsets(0, 0);
                if (next != StateEmotionIdle) Emotion?.FaceRest();
                break;
            case StateEmotionIdle:
                // StateEmotionIdle::vfunc_5 (@0x1417c61a0, :709-717): the data and anim cleared, the face rests, the offsets 0
                idleData = false; idleId = 0;
                idleAnim = "";
                emotionLeft = -1;
                Emotion?.FaceRest();
                Emotion?.Offsets(0, 0);
                break;
            case StateCoupleEmotion:
                // StateCoupleEmotion::vfunc_5(n) @0x140b80d10: the saved angles only when n is 0x3a again (a forced
                // record, :474-478, SetRotationAndTargetYaw); into any other state the PC keeps its facing
                CoupleLeft?.Invoke();
                if (next == StateCoupleEmotion) { Turn(coupleSavedRotZ); TargetYaw = coupleSavedRotZ; }
                break;
            case StatePlayInstrument:
                // StatePlayInstrument::vfunc_5 (@0x140ddf110, stateplayinstrumentdata.cpp:333-382): cleans up and resets anim speed
                subs[s] = 0;
                pc.AnimSpeed = 1f;
                PlayInstrumentLeft?.Invoke();
                break;
            case StateStun:
                // StateStun::vfunc_5 (statestun.cpp:116-120): FUN_14123d7a0("stun", 0), the body plays on
                Stun.Leave();
                StunShow();
                break;
            case StateHold:
                // StateHold::vfunc_5 (@0x1417cbe70, stateholddata.cpp:188-201): StopJump, the shadow back on
                // (vfunc_31(true)), the rotation from before the hold (vfunc_21(m_kDir)); the rest is MyPC's
                pc.StopJump();
                ShadowVisible?.Invoke(true);
                Turn(holdDir);
                break;
            case StateGrabTarget:
                // StateGrabTarget::vfunc_5 (@0x1410245e0, statedatagrabtarget.cpp:109-115): StopJump, the shadow back on,
                // vfunc_21(m_kDir)
                pc.StopJump();
                ShadowVisible?.Invoke(true);
                Turn(grabDir);
                break;
            case StateFishing:
                // StateFishing::vfunc_5 (@0x140dda770, statefishingdata.cpp:225-259): unequip rod and clear sub
                FishingRodId = 0;
                subs[StateFishing] = 0;
                FishingLeft?.Invoke();
                break;
            case StateGlide:
                GlideExit();
                break;
            case StateRope:
                // StateRope::vfunc_5 (@0x1417e1330, statemanager.cpp:1266-1275): the shadow back on, the target yaw the Z
                // rotation. PC::SetEntityId (@0x141658fc0, pc.cpp:1833) is not ported: it only stores PC m_entityDB0,
                // whose one reader, PC::FUN_1416599b0 (pc.cpp:3136-3151, from the update at :4449), only clears it again
                // more than 70 units away; no other code of the exe reads +0xdb0 of a PC.
                ShadowVisible?.Invoke(true);
                TargetYaw = pc.RotationZ;
                break;
            case StateLadder:
                // StateLadder::vfunc_5 (@0x1417d82a0, stateladder.cpp:206-216): the target yaw the Z rotation, StopJump,
                // the shadow back on, holding on as the sub, no touched entity, no ladder
                TargetYaw = pc.RotationZ;
                pc.StopJump();
                ShadowVisible?.Invoke(true);
                subs[StateLadder] = SubLadderIdle;
                pc.ClearHits();
                ladder = -1;
                break;
            case StateClimb:
                // StateClimb::vfunc_5 (@0x1417bc340, state.cpp:1059-1064): StateMoveSkill::vfunc_5 (statemanager.cpp:678-686,
                // FUN_141671960 of the row's run speed m_n8, as the dash and swim exits), StopJump, the shadow back on
                Speed = pc.RunSpeed;
                pc.StopJump();
                ShadowVisible?.Invoke(true);
                break;
        }
    }

    /// <summary>The current state's vfunc_3, then PCBase::vfunc_68's turn toward the target yaw for the states that move.</summary>
    void StateMove(float dt)
    {
        switch (Cur)
        {
            case StateCrawl: CrawlMove(dt); break;
            case StateDash: DashMove(dt); break;
            case StateSwimDash: SwimDashMove(dt); break;
            case StateRope: RopeMove(dt); break;
            case StateLadder: LadderMove(); break;
            case StateClimb: ClimbMove(dt); break;
            case StateSpawn: SpawnMove(dt); break;
            case StateTriggerFollowNpc: FollowNpcMove(); break;
            case StateTaxiCall:
                // StateTaxiCall::vfunc_3 (@0x1417fd690): State::vfunc_3 (empty, state.cpp:594-596) and the phases; no
                // vfunc_68, so no move; vfunc_8's move input is MyPC's (FUN_1417b84b0)
                TaxiCallFrame?.Invoke(dt);
                break;
            case StateCashCall:
                // StateCashCall::vfunc_3 (@0x141023110, statecashcalldata.cpp:236-257): vfunc_68 with a zero move, then the
                // phases; vfunc_8's move input is MyPC's
                MoveBy(Vector3.Zero, dt);
                CashCallFrame?.Invoke(dt);
                break;
            case StateHomeConvenient:
                HomeConvenientMove(dt);
                break;
            case StateObserver:
                // StateObserver::vfunc_3 (@0x140ac3f50, stateobserver.cpp:304-317): no move (State::vfunc_3 is empty,
                // state.cpp:594-596); a body shown again (FUN_14123c660() == 0) is hidden and its shadow turned off; the
                // target follow and the camera are MyPC's
                if (BodyIsShown?.Invoke() == true)
                {
                    BodyShown?.Invoke(false);
                    ShadowEnabled?.Invoke(false);
                }
                break;
            case StateJumpTo:
                // StateJumpTo::vfunc_3 (@0x1417d7090, statejumpto.cpp:99-117) with m_n10 0x29: a record carries no
                // StateJumpToData (StateJumpTo has no vfunc_27, statejumpto.h:21-25; State::vfunc_27 returns null,
                // state.cpp:767-770, so FUN_1417dc9a0 passes none, statemanager.cpp:641-651), so vfunc_4 starts no arc
                // (statejumpto.cpp:52-80) and the first move goes to Idle (vfunc_59(1)). vfunc_9 does nothing for 0x29 and
                // vfunc_5 nothing without the data.
                ChangeState(StateIdle);
                break;
            case StateIdle:
            case StateLand:
            case StateDead:
            case StateFallDamage:
            case StatePlayInstrument:
            case StateFishing:
            case StateTalk:
            case StateSummon:
            case StateTreeWatering:
            case StatePvpWinLose:
            case StateWaitingSelect:
            case StateReact:
            case StateNurturing:
            case StateInteraction:
            case StateHomemade:
                // StateIdle / StateLand / StateDead / StateFallDamage / StatePlayInstrument / StateFishing / StateTalk /
                // StateSummon / StateTreeWatering / StatePvPWinLose / StateWaitingSelect / StateReact / StateNurturing::vfunc_3
                // (@0x140ac10c0, statenurturing.cpp:269-286: the casting finish m_n48 is MyPC's bar), StateInteraction::vfunc_3
                // (@0x1417d1700, stateinteractdata.cpp:322-327), StateHomemade::vfunc_3 (@0x140ca49d0, statehomemade.cpp:222-240:
                // m_n48 is set by MyPC's bar only)
                // (stateplayinstrumentdata.cpp:421-422, statefishingdata.cpp:300, statetalk.cpp:151-156,
                // statesummon.cpp:274-280, @0x140ad57b0, statepvpwinlose.cpp:57-62, statewaitingselect.cpp:183-188,
                // @0x140b8d900 statereact.cpp:174-190): vfunc_68 with a zero move (StateReact's 0x9f target check is
                // MyPC's)
                MoveBy(Vector3.Zero, dt);
                break;
            case StateMicroGameRps:
                // StateMicroGameRps::vfunc_3 (@0x140b86860): (FUN_140b88290 is MyPC's) with the partner found, SetTargetYaw
                // toward it (FUN_140a0b080(partner, actor, +Z)'s z: atan2(dy, dx) + 90 degrees), then vfunc_68 with a zero move
                if (rpsRead && ActorPosition?.Invoke(rps.Partner) is { } at)
                {
                    TargetYaw = RpsFacing(pc.Position, at);
                    MoveBy(Vector3.Zero, dt);
                }
                break;
            case StateMicroGameCoupleDance:
                // StateMicroGameCoupleDance::vfunc_3 (@0x140b88c90, statemicrogame.cpp:740-757): face partner, zero move
                if (coupleDanceRead && ActorPosition?.Invoke(coupleDance.Partner) is { } danceAt)
                {
                    TargetYaw = RpsFacing(pc.Position, danceAt);
                    MoveBy(Vector3.Zero, dt);
                }
                break;
            case StateEmotion:
                // StateEmotion::vfunc_3 (@0x1417c3fe0, stateemotionidle.cpp:300-322): no data does nothing; the learned
                // test is MyPC's (FUN_1417b84b0); no loop goes to StateIdle, else a zero move
                if (!emotionData) break;
                if (string.IsNullOrEmpty(emotionLoop)) ChangeState(StateIdle);
                else MoveBy(Vector3.Zero, dt);
                break;
            case StateEmotionIdle:
                // StateEmotionIdle::vfunc_3 (@0x1417c6070, :691-706): a zero move (the learned test is MyPC's)
                if (idleData) MoveBy(Vector3.Zero, dt);
                break;
            case StateWalk:
            {
                // StateWalk::vfunc_3 (statewalk.cpp:166-211): m_unk_158 is 0 (vfunc_63), the speed by the sub, then
                // the direction times vfunc_95() as the controller's velocity and the frame's move
                WalkSpeedBySub();
                var v = MoveDirection() * EffectiveSpeed;
                pc.SetVelocity(v);
                MoveBy(v * dt, dt);
                break;
            }
            case StateSwim:
            {
                // StateSwim::vfunc_3 (stateswim.cpp:141-174): sub 0x84's speed as at the enter
                Speed = pc.WaterRunner ? pc.RowRunSpeed : pc.SwimSpeed;
                var v = MoveDirection() * EffectiveSpeed;
                pc.SetVelocity(v);
                MoveBy(v * dt, dt);
                break;
            }
            case StateFall:
            {
                // StateFall::vfunc_3 (statefall.cpp:147-160): an air velocity while there is a direction, a zero move
                var d = MoveDirection();
                if (d != Vector3.Zero) pc.SetVelocity(d * (EffectiveSpeed * pc.AirSpeedScale));
                MoveBy(Vector3.Zero, dt);
                break;
            }
            case StateJump:
                JumpMove(dt);
                break;
            case StateGlide:
                GlideMove(dt);
                break;
            case StateHold:
                HoldMove();
                break;
            case StateGrabTarget:
                GrabMove();
                break;
            case StateHit:
                MoveBy(Vector3.Zero, dt);                     // StateHit::vfunc_3: vfunc_68(ZERO)
                HitUpdate?.Invoke(dt);
                break;
            case StateStun:
                MoveBy(Vector3.Zero, dt);                     // StateStun::vfunc_3 (statestun.cpp:126): vfunc_68(ZERO)
                StunFrame(dt);
                break;
            case StateSkill:
                // StateSkill::vfunc_3 (@0x1417e6820, stateskill.cpp:605-631): on water (FUN_141675ed0) SendSkillMode4 and
                // the cast gives way to StateSwim (vfunc_7(0x1b)); else a record attached to an actor stands on its node
                // (FUN_1417efbe0), any other moves by FUN_1417edc20
                if (pc.OnWater) { SkillStopSent?.Invoke(); ChangeState(StateSwim); break; }
                if (!CastAttachPlace()) SkillMotion(dt);
                else if (Cur != StateSkill) break;
                castLoopMs += dt * 1000.0;
                // FUN_1417ee120's tail: 5 s after an earlier motion's sequence end the state ends
                if (castEndAge >= 0f && (castEndAge += dt) > 5f) EndSkill();
                break;
        }
    }

    /// <summary>
    /// StateSkill::FUN_1417efbe0 (@0x1417efbe0, stateskill.cpp:3189-3215) for a record attached to an actor (m_nB0 /
    /// m_strB8, the SkillUse extra the client reads only with feature 0xae on, which every record attached here had): with
    /// the node found on the actor, the actor alive and a CNpc (0x6200028) the PC takes the node's world translation
    /// (vfunc_19) and, when its Euler angles are unique, its rotation turned by -57.2957764 (vfunc_21 with all three angles,
    /// <see cref="TurnByNode"/>); else it leaves for StateJump sub 0x22 (vfunc_59(6, 0, 0x22, 0)).
    /// FUN_1417edc20 is skipped either way. False (the cast moves) for a record not attached.
    /// </summary>
    bool CastAttachPlace()
    {
        if (castHoldId == 0) return false;
        var t = pc.FindHoldTarget(castHoldId, castHoldNode);
        if (t.Kind != HoldKind.Npc || !t.HasNode || t.Dead)
        {
            ChangeState(StateJump, 0x22);
            return true;
        }
        TurnByNode(t);
        pc.Position = t.NodePosition;
        return true;
    }

    /// <summary>
    /// StateSkill::FUN_1417edc20 (@0x1417edc20, stateskill.cpp:2844-2878): nothing while m_n10 is 0x3c (magicControl
    /// without a held actor); else the motion controller's step (vfunc_5) and its displacement through vfunc_68, then for
    /// a skill of stateAttr moveType 2 or 3 the move input at the PC's speed through vfunc_68 again, unless a
    /// movingInMovekey skill's record has no time left. The controller's displacement is in meters (PhysX units); here
    /// in units (x100), as the walk moves.
    /// Both moves leave out the motion's ignoreCollisionGroups (nIgnoreGroups, :2862-2865).
    /// The hit pause (feature 0xca: m_f80 grows and nothing moves) never runs here: only SkillTargetRecord::FUN_1417591b0
    /// (skillrecord.cpp:143-156) arms it, for MyPC in StateSkill, so another PC's cast neither holds nor shakes.
    /// The controller's vfunc_6 handed to vfunc_68 is its m_nType (motioncontroller.cpp:168-171), bNoVelocity
    /// (<see cref="SkillMotion.NoVelocity"/>); the IsLift term of the linear and move controllers' blocked test is never
    /// set inside StateSkill (StateHit alone lifts and its exit ends the lift, statehit.cpp:87-92, 136-145; see
    /// SkillMotion's LinearStep).
    /// </summary>
    void SkillMotion(float dt)
    {
        if (skillMotion.NoMove) return;
        bool input = skillMotion.TakesInput;
        skillMotion.Step(pc, dt, MoveDirection());
        uint ignore = skillMotion.Move.IgnoreCollisionGroups;
        MoveBy(skillMotion.Displacement, dt, ignore, skillMotion.NoVelocity);
        // CalcMoveDirectionNoYaw after the controller's vfunc_68 (stateskill.cpp:2866-2869), whose turn toward the target
        // yaw a camera mode 0xe direction reads
        if (input) MoveBy(MoveDirection() * (EffectiveSpeed * dt), dt, ignore);
    }

    /// <summary>The cast's move time (m_fDuration, m_fElapsed, for tests).</summary>
    public float CastDuration => skillMotion.Duration;
    public float CastElapsed => skillMotion.Elapsed;

    /// <summary>
    /// PCBase::vfunc_68 (pcbase.cpp:1783-1788): the velocity's horizontal part stays in StateWalk, StateFall and StateJump,
    /// and in StateSkill while the controller is jumping (a cast in the air keeps the jump's momentum); any other state
    /// drops it.
    /// </summary>
    public static bool KeepsDrift(int state, bool jumping) =>
        state is StateWalk or StateFall or StateJump || state == StateSkill && jumping;

    void MoveBy(Vector3 move, float dt, uint exclude = 0, bool noVelocity = false)
    {
        pc.Move(move, dt, KeepsDrift(Cur, pc.Jumping), noVelocity, exclude);
        // PCBase::vfunc_68 (@0x14166e100, pcbase.cpp:1864-1869): the turn, gated by the viewer's camera
        if (pc.CameraLetsTurn) TurnTowardTargetYaw(dt);
    }

    /// <summary>
    /// PCBase::vfunc_68's turn gate (pcbase.cpp:1864-1869): in the local target camera mode (GetModeType 0x10,
    /// camera.cpp:1362-1365) TurnTowardTargetYaw runs only for the camera's target (FUN_140a38d60) and only when the mode
    /// lets it (FUN_140aed3e0, camera.cpp:1369-1374: CLocalTargetCameraMode::vfunc_34, the setup's m_59,
    /// localtargetcameramode.h:54); in any other mode it always runs.
    /// </summary>
    public static bool CameraLetsTurn(int cameraMode, bool isCameraTarget, bool modeLetsTargetMove) =>
        cameraMode != LocalTargetCameraMode || isCameraTarget && modeLetsTargetMove;

    /// <summary>CLocalTargetCameraMode's type (vfunc_1, GetModeType): 0x10.</summary>
    public const int LocalTargetCameraMode = 0x10;

    /// <summary>The current state's vfunc_9.</summary>
    void StateFrame(float dt)
    {
        switch (Cur)
        {
            case StateIdle: IdleFrame(); break;
            case StateGlide: GlideFrame(); break;
            case StateFishing:
            {
                // StateFishing::vfunc_9 (@0x140ddb010, statefishingdata.cpp:385-415)
                string seq = Sub switch
                {
                    SubFishingStart => "Fishing_Start_A",
                    SubFishingIdle => "Fishing_Idle_A",
                    SubFishingBore => "Fishing_Bore_A",
                    SubFishingReelIn => "Fishing_Reel_In_A",
                    SubFishingEnd => "Fishing_End_A",
                    _ => "",
                };
                if (seq.Length != 0) pc.PlaySequence(seq, pc.AnimSpeed);
                break;
            }
            case StateWalk: WalkFrame(); break;
            case StateCrawl: CrawlFrame(); break;
            case StateTalk: TalkFrame(); break;
            case StateSummon:
                // StateSummon::vfunc_9 (@0x1417f8060, statesummon.cpp:374-387): each frame by the sub, at FUN_1416713c0
                if (Sub == SubSummonRide) pc.PlayNamed("Object_React_A", pc.AnimSpeed);
                else if (Sub == SubSummonPet) pc.PlayNamed("Emotion_Pet_A", pc.AnimSpeed);
                break;
            case StateTreeWatering:
                // StateTreeWatering::vfunc_9 (@0x140ad5a80): subs 0xa0 / 0xa1 play m_strAnim at FUN_1416713c0
                if ((Sub == SubTreeWater || Sub == SubTreeEmotion) && WateringAnim.Length != 0) pc.PlayNamed(WateringAnim, pc.AnimSpeed);
                break;
            case StateDash: DashFrame(); break;
            case StateSwimDash: SwimDashFrame(); break;
            case StateRope: RopeFrame(); break;
            case StateLadder: LadderFrame(); break;
            case StateClimb: ClimbFrame(); break;
            case StateLand: LandFrame(); break;
            case StateFall:
                // StateFall::vfunc_9 (statefall.cpp:193-226): touching down lands (the chair test is MyPC's)
                if (pc.OnGround) ChangeState(StateLand);
                break;
            case StateJump: JumpFrame(); break;
            case StateHold: HoldFrame(); break;
            case StateHit: HitFrame?.Invoke(); break;
            case StateEmotion:
                if (EmotionSequenceEnded(dt)) EmotionEndOfSequence();
                break;
            case StateEmotionIdle: EmotionIdleFrame(dt); break;
            case StateCoupleEmotion: CoupleFrame?.Invoke(dt); break;
            case StateUseFurniture: FurnitureFrame?.Invoke(); break;
            case StateMicroGameRps: RpsFrame(); break;
            case StatePlayInstrument: PlayInstrumentFrame?.Invoke(dt); break;
            case StateMicroGameCoupleDance: CoupleDanceFrame(); break;
            case StateSwim:
                // StateSwim::vfunc_9 (@0x1417fac90, stateswim.cpp:228-263), no ridee: StateSwim::vfunc_10
                // (@0x1417fafb0, stateswim.cpp:266-270) sets m_f938 and PlayAnimation passes FUN_1416713c0().
                // A swim gem's name (PC::GetSwimAnimName(0x31), :247) is played by name every frame, which starts it only
                // when it is not playing; without one WATER_SWIM unless it is playing (:250-251). A sequence started
                // again restarts the run effect (stateswim.cpp:259-260) on that path only.
                if (SwimSequence(ActWaterSwim) is { } swimName)
                {
                    pc.AnimSpeed = pc.Gait(EffectiveSpeed, pc.SwimSpeed, pc.WalkSpeed, out _);
                    if (!pc.IsNamed(swimName) && pc.PlayNamed(swimName, pc.AnimSpeed) && !pc.WaterRunner) SwimTubes.SwimPlayed(true);
                }
                else if (!pc.IsAction(ActWaterSwim))
                {
                    pc.AnimSpeed = pc.Gait(EffectiveSpeed, pc.SwimSpeed, pc.WalkSpeed, out _);
                    pc.PlayAction(ActWaterSwim, pc.AnimSpeed, false);
                    if (!pc.WaterRunner) SwimTubes.SwimPlayed(true);
                }
                break;
        }
    }

    /// <summary>The yaw StateMicroGameRps::vfunc_3 turns a PC at <paramref name="actor"/> to, to face <paramref name="partner"/>
    /// (FUN_140a0b080(partner, actor, +Z), ToEulerAnglesXYZ's z: atan2(dy, dx) in degrees plus 90).</summary>
    public static float RpsFacing(Vector3 actor, Vector3 partner) =>
        MathF.Atan2(partner.Y - actor.Y, partner.X - actor.X) * 180f / MathF.PI + 90f;

    /// <summary>
    /// StateMicroGameRps::vfunc_9 (@0x140b86ea0): in subs 0x99 / 0x9a FUN_140b87a40 plays the stand (the battle idle in the
    /// battle stance) when it is not the one playing, then the face rests; in the others the action's emotion animation
    /// (GetEmotionAnimation(m_str, 0)) through PlayAnimation(name, 1, false). Its EndOfSequence and FUN_140b87cc0 are MyPC's.
    /// </summary>
    void RpsFrame()
    {
        int sub = subs[StateMicroGameRps];
        if (sub is 0x99 or 0x9a)
        {
            int key = pc.BattleStance ? ActBattleIdle : ActIdle;
            if (!pc.IsAction(key)) { pc.PlayAction(key, pc.AnimSpeed, false); Emotion?.FaceRest(); }
            return;
        }
        if (Emotion == null || !rpsRead || string.IsNullOrEmpty(rps.Action)) return;
        if (Emotion.Animation(rps.Action, 0) is { } anim) Emotion.Play(anim, false);
    }

    /// <summary>
    /// StateMicroGameCoupleDance::vfunc_9 (@0x140b89160, statemicrogame.cpp:810-820): empty m_str plays idle
    /// (FUN_140b89e40: ActBattleIdle/ActIdle + FaceRest); non-empty plays m_str itself unforced
    /// (PlayAnimation(m_str, 1, false), :811): the event's names are the body's sequence names, not emotion names as
    /// rock-paper-scissors' are.
    /// </summary>
    void CoupleDanceFrame()
    {
        if (!coupleDanceRead || string.IsNullOrEmpty(coupleDance.Action))
        {
            int key = pc.BattleStance ? ActBattleIdle : ActIdle;
            if (!pc.IsAction(key)) { pc.PlayAction(key, pc.AnimSpeed, false); Emotion?.FaceRest(); }
            return;
        }
        Emotion?.Play(coupleDance.Action, false);
    }

    /// <summary>
    /// StateIdle::vfunc_9 (stateidle.cpp:294-455): a PC not on water whose fall timer runs falls; the water sub is set by
    /// MyPC's branch only, so a remote keeps the sub it entered with or a record gave. Sub 1 plays the stand (the battle
    /// idle in the battle stance), 7 the water idle, 6 the talk idle, 8 the held lift's idle (0x37, FUN_1417ceca0,
    /// stateidle.cpp:600-608) and 9 the cube mode idle (0x36, FUN_1417ced70, :610-618).
    /// The rest of the switch (:351-454): 0xc STUNT_IDLE (vfunc_123(0x1e), a ridee's IdleXMotion, at rate 1); 2-5 a BORE
    /// entry (FUN_1417ce820, :533-543): unless a BORE sequence plays, FUN_141679170(0x27, sub - 2), entry 0 when the body
    /// lacks it; 0xa FITTING_IDLE (0x3d), 0xb "FittingDoll_Idle_A" and 0x16 "Emotion_MusicStart_A", each after
    /// SetEmotion(0) in the battle stance (vfunc_65), the face resting when it starts; 0x14 CHARACTER_SELECT_BORE (0x49,
    /// FUN_1417cee40, :620-624) and 0x15 CHARACTER_SELECT_BORE_IDLE (0x4a, FUN_1417cee90, :626-634) unless playing; the
    /// equip poses 0x4c, 0x4e, 0x51-0x53 their "Equip_Change_*_A" at rate 1. 0xd and 0xe play 0x49 only on MyPC
    /// (FUN_1417ce970 / FUN_1417ce9b0, :545-553: FUN_1417b84b0), nothing on a remote PC. The ends are
    /// <see cref="IdleEndOfSequence"/>.
    /// Who sends which: MyPC's UpdateIdleTimers (@0x1417cef60) sets the bore subs and UIInventoryDialog::vfunc_26
    /// (uiinventorydialog.cpp:662-686) the equip poses on a standing PC, so other players see both through the record's
    /// sub; 0xd / 0xe come from the character list (uicharacterlistdialog.cpp:1693-1700) and 0xa only on an AvatarPC
    /// (avatarpc.cpp:800, uiavatarbase.cpp:1416-1430); no client code sets 0xb, 0x14 or 0x16 on a PC (every
    /// FUN_14166cc40 / FUN_1417db230 caller), so a retail record never carries them.
    /// </summary>
    void IdleFrame()
    {
        if (!pc.OnWater && pc.InAirFor(0)) { ChangeState(StateFall); return; }
        if (SwimTubes.IdleSubLeft(subs[StateIdle])) return;          // stateidle.cpp:344-348
        switch (subs[StateIdle])
        {
            case 1:
            {
                // PlayStandAnimation (@0x1417ce6f0, stateidle.cpp:518-531): the stand sequence when it is not the one playing, then the
                // face rests (FUN_14166f8f0(0, 1), :529)
                int key = pc.BattleStance ? ActBattleIdle : ActIdle;
                if (!pc.IsAction(key)) { pc.PlayAction(key, pc.AnimSpeed, false); Emotion?.FaceRest(); }
                break;
            }
            case 7:
                // PlayBoreWaitAnimation (stateidle.cpp:573-597): a swim gem's name (PC::GetSwimAnimName(0x30), :587) by
                // name, started only when it is not playing; without one WATER_IDLE unless it is playing (:589-590)
            {
                bool played;
                if (SwimSequence(ActWaterIdle) is { } idleName) played = !pc.IsNamed(idleName) && pc.PlayNamed(idleName, pc.AnimSpeed);
                else
                {
                    played = !pc.IsAction(ActWaterIdle);
                    if (played) pc.PlayAction(ActWaterIdle, pc.AnimSpeed, false);
                }
                SwimTubes.WaterIdlePlayed(played);                       // stateidle.cpp:592-596
                break;
            }
            case 6:
                if (!pc.IsAction(ActTalkIdle)) pc.PlayAction(ActTalkIdle, pc.AnimSpeed, false);   // FUN_1417ce9f0 (stateidle.cpp:555-561)
                break;
            case 8:
                if (!pc.IsAction(ActCraftIdle)) pc.PlayAction(ActCraftIdle, pc.AnimSpeed, false);
                break;
            case 9:
                if (!pc.IsAction(ActUgcCraftIdle)) pc.PlayAction(ActUgcCraftIdle, pc.AnimSpeed, false);
                break;
            case 0xc:
                if (!pc.IsAction(ActStuntIdle)) pc.PlayAction(ActStuntIdle, 1f, false);
                break;
            case 2: case 3: case 4: case 5:
                if (!pc.SequenceOfAction(ActBore) && !pc.PlayActionEntry(ActBore, subs[StateIdle] - 2, pc.AnimSpeed))
                    pc.PlayActionEntry(ActBore, 0, pc.AnimSpeed);
                break;
            case 0xa:
                if (pc.BattleStance) SetEmotion?.Invoke(0);
                // PlayAnimationById (pcbase.cpp:1531-1534) at FUN_1416713c0; PlayAnimation is false when the sequence plays already
                // (animationmanager.cpp:273-274), so the face rests once, as it starts
                if (!pc.IsAction(ActFittingIdle) && pc.PlayAction(ActFittingIdle, pc.AnimSpeed, false)) Emotion?.FaceRest();
                break;
            case 0xb:
            case 0x16:
            {
                if (pc.BattleStance) SetEmotion?.Invoke(0);
                string name = subs[StateIdle] == 0xb ? "FittingDoll_Idle_A" : "Emotion_MusicStart_A";
                if (!pc.IsNamed(name) && pc.PlayNamed(name, 1f)) Emotion?.FaceRest();
                break;
            }
            case 0x14:
                if (!pc.SequenceOfAction(ActCharacterSelectBore)) pc.PlayAction(ActCharacterSelectBore, pc.AnimSpeed, false);
                break;
            case 0x15:
                if (!pc.SequenceOfAction(ActCharacterSelectBoreIdle)) pc.PlayAction(ActCharacterSelectBoreIdle, pc.AnimSpeed, false);
                break;
            case SubEquipCap: case 0x4e: case 0x51: case 0x52: case SubEquipShoes:
                pc.PlayNamed(IdleEquipPose(subs[StateIdle]), 1f);
                break;
        }
    }

    /// <summary>StateIdle::vfunc_9's equip poses (stateidle.cpp:432-453); 0x4f and 0x50 have none here.</summary>
    static string IdleEquipPose(int sub) => sub switch
    {
        SubEquipCap => "Equip_Change_Cap_A",
        0x4e => "Equip_Change_Body_A",
        0x51 => "Equip_Change_Glove_A",
        0x52 => "Equip_Change_Mantle_A",
        _ => "Equip_Change_Shoes_A",
    };

    /// <summary>
    /// StateIdle::EndOfSequence (@0x1417ce460, stateidle.cpp:458-482), with the ended sequence still the current one: a BORE
    /// sequence's end is sub 1 and the stand (PlayStandAnimation); CHARACTER_SELECT_BORE's is sub 0x15 and its idle
    /// (FUN_1417cee90). Then an equip pose's sub goes to 1 and 0xd / 0xe to 0x15. The job sound FUN_1417cf360 plays at
    /// CHARACTER_SELECT_BORE's end is not played: that sequence plays only in sub 0x14 and MyPC's 0xd / 0xe, and no client
    /// code sets 0x14 on a PC (see <see cref="IdleFrame"/>), so a remote PC never ends one from a retail record.
    /// </summary>
    void IdleEndOfSequence()
    {
        if (pc.SequenceOfAction(ActBore))
        {
            subs[StateIdle] = 1;
            int key = pc.BattleStance ? ActBattleIdle : ActIdle;
            if (!pc.IsAction(key)) { pc.PlayAction(key, pc.AnimSpeed, false); Emotion?.FaceRest(); }
        }
        else if (pc.SequenceOfAction(ActCharacterSelectBore))
        {
            subs[StateIdle] = 0x15;
            pc.PlayAction(ActCharacterSelectBoreIdle, pc.AnimSpeed, false);
        }
        int sub = subs[StateIdle];
        if (sub is SubEquipCap or 0x4e or 0x51 or 0x52 or SubEquipShoes) subs[StateIdle] = 1;
        else if (sub is 0xd or 0xe) subs[StateIdle] = 0x15;
    }

    /// <summary>StateWalk's speed by its sub (statewalk.cpp:171-204): 0x19 walk, 0x18 run (a ridee's GetRunSpeed), 0x17 the
    /// run (a ridee's GetRideSpeed), 0x1a 15 m/s.</summary>
    void WalkSpeedBySub()
    {
        switch (subs[StateWalk])
        {
            case 0x19: Speed = pc.WalkSpeed; break;
            case 0x18: Speed = pc.RunSpeed; break;
            case 0x17: Speed = isRidee ? pc.RunXSpeed : pc.RunSpeed; break;   // GetRideSpeed (statewalk.cpp:178-190)
            case 0x1a: Speed = 1500f; break;
        }
    }

    /// <summary>PCBase::vfunc_95 (@0x141671620, pcbase.cpp:2238-2243): FUN_141671940() * vfunc_96() * m_f92c (m_f92c is 1).</summary>
    float EffectiveSpeed => Speed * pc.MoveSpeedRate;

    /// <summary>PCBase::vfunc_97 (@0x141671720, pcbase.cpp:2504-2519): animation rate from current vs base scale.</summary>
    public static float ScaleRate(float cur, float baseScale)
    {
        float rate = 1f;
        if (cur != baseScale)
        {
            if (baseScale / 2f > cur) rate = 1.5f;
            else if (baseScale / 2f <= cur && cur < baseScale) rate = 2f - cur / baseScale;
            else if (cur > baseScale && baseScale * 2f >= cur) rate = 1f - (cur - baseScale) / (baseScale * 2f);
            else if (baseScale * 2f < cur) rate = 0.5f;
        }
        return rate;
    }

    /// <summary>PC::vfunc_115 (pc.cpp:4362, 4379, 4388, 4405): _finite(fRate) ? fRate : 1.0f.</summary>
    static float FiniteOrOne(float r) => float.IsFinite(r) ? r : 1f;

    /// <summary>
    /// PC::vfunc_115 (pc.cpp:4347): the walk / run animation rate for a speed a, run speed b and walk speed c, times
    /// <paramref name="scale"/> = vfunc_97 (the scale rate): every branch multiplies by it for nFlag 0, which is the only
    /// value the gait writers pass (StateWalk statewalk.cpp:367, StateSwim stateswim.cpp:238/:257, StateSwimDash
    /// stateswimdash.cpp:184, the enter's State::vfunc_4 state.cpp:607). isRun is the RUN (1) or WALK (0) sequence choice.
    /// </summary>
    public static float GaitRate(float a, float b, float c, float scale, out bool isRun)
    {
        isRun = true;
        if (a <= c / 3f) { isRun = false; return 0.2f * scale; }
        if (a < c) { isRun = false; return FiniteOrOne(1f - (c - a) / (c * 0.85f)) * scale; }
        if (a == c) { isRun = false; return scale; }
        if (a < (c + b) / 2.5f) { isRun = false; return FiniteOrOne(1f - (c - a) / (c * 1.35f)) * scale; }
        if (a < b) return FiniteOrOne(1f - (b - a) / (b * 1.65f)) * scale;
        if (a == b) return scale;
        if (a < 2f * b) return FiniteOrOne(1f - (b - a) / (b * 1.25f)) * scale;
        return 1.8f * scale;
    }

    void WalkGait()
    {
        pc.AnimSpeed = pc.Gait(EffectiveSpeed, pc.RunSpeed, pc.WalkSpeed, out bool run);
        walkRun = run ? 1 : 0;
        NotifyWeaponKey();
    }

    /// <summary>
    /// StateWalk::vfunc_9 (@0x141800580, statewalk.cpp:322-373): water goes to StateSwim; a fall timer past sqrt(3 / |g|) s
    /// falls; else the run (0x1c) or, at the walk sub or a walking gait, the walk (0x1d) sequence, restarting when vfunc_96
    /// (MoveSpeedRate) or vfunc_97 (ScaleAnimRate) changed; carrying a model in cube mode the craft run (0x38) and walk
    /// (0x39) instead (statewalk.cpp:344-353).
    /// A ridee in the RunX sub (0x17) plays 0x1f, Ridee::vfunc_123's runXMotion (ridee.cpp:614-629).
    /// </summary>
    void WalkFrame()
    {
        if (pc.OnWater) { ChangeState(StateSwim); return; }
        int delay = Ms(MathF.Sqrt(3f / MathF.Abs(pc.Gravity / 100f)));
        if (pc.InAirFor(delay)) { ChangeState(StateFall); return; }
        if (subs[StateWalk] == 0x19 && walkRun != 0) { walkRun = 0; NotifyWeaponKey(); }
        int key = walkRun == 0 ? ActWalk : ActRun;
        if (pc.CarriesGuide2) key = key == ActRun ? ActCraftRun : ActCraftWalk;
        if (isRidee && subs[StateWalk] == 0x17) key = ActRunX;          // statewalk.cpp:355-356: the row's runXMotion
        bool changed = !(pc.MoveSpeedRate == walkSpeed1 && pc.ScaleAnimRate == walkSpeed2 && walkChanged == 0);
        if (!pc.IsAction(key) || changed)
        {
            pc.AnimSpeed = pc.Gait(EffectiveSpeed, pc.RunSpeed, pc.WalkSpeed, out bool run);
            walkRun = run ? 1 : 0;
            NotifyWeaponKey();
            walkSpeed1 = pc.MoveSpeedRate;
            walkSpeed2 = pc.ScaleAnimRate;
            pc.PlayAction(key, pc.AnimSpeed, changed);
        }
    }

    /// <summary>
    /// StateLand::vfunc_9 (stateland.cpp:127-162): the landing sequence (JUMP_LAND), or StateIdle when the body has none;
    /// StateLand::EndOfSequence (stateland.cpp:165-186) goes to StateIdle when it ends (<see cref="SequenceEnded"/>).
    /// Carrying a model in cube mode it is the craft landing (0x3c, stateland.cpp:138-143).
    /// StateLandData's own sequence name (stateland.cpp:131-135, :170-172) never reaches another PC: its one maker is
    /// StateJumpTo::vfunc_9 at an arc's landing ("Jump_Land_A", statejumpto.cpp:136-141), and a remote StateJumpTo has no
    /// arc (no StateJumpToData, see the StateJumpTo enter); StateLand has no vfunc_27 (stateland.h:13-24), so a record
    /// carries no StateLandData either.
    /// </summary>
    void LandFrame()
    {
        int key = pc.CarriesGuide2 ? ActCraftJumpLand : ActJumpLand;
        if (!pc.HasAction(key)) { ChangeState(StateIdle); return; }
        if (!pc.IsAction(key)) pc.PlayAction(key, 1f, false);
    }

    // ---- StateRope (9) -----------------------------------------------------------------------------------------------

    /// <summary>The field's ladders and ropes (null: none, so StateRope finds none and goes to StateIdle).</summary>
    public IRemoteClimbs Climbs;
    // m_pRope (-1 none), m_pos54 (the rope entity's position), m_pos48 (the position at the take), m_fAngle
    int rope = -1;
    Vector3 ropeBase, ropeFrom;
    float ropeAngle;
    // m_timer68 (the take) and m_timerA0 (a climb cycle's step), on the body clock
    ClientTimer ropeTake, ropeStep;

    /// <summary>Timer (timer.cpp:39-175) on <see cref="bodyTime"/>: Start, Reset, GetRatio, GetRatioDelta, IsRunning,
    /// IsExpired. A reset timer is neither running nor expired, its ratio 0.</summary>
    struct ClientTimer
    {
        double start;
        int period;
        float last;
        public void Start(double now, int ms) { period = ms; last = 0f; start = now; }
        public void Reset() { period = 0; last = 0f; }
        readonly double Elapsed(double now) => period == 0 ? 0 : (now - start) * 1000.0;
        public readonly bool Expired(double now) => period != 0 && Elapsed(now) >= period;
        public readonly bool Running(double now) => period != 0 && Elapsed(now) < period;
        public readonly float Ratio(double now) => Expired(now) ? 1f : (float)(Elapsed(now) / (period == 0 ? 1 : period));
        public float RatioDelta(double now) { float d = Ratio(now) - last; last += d; return d; }
    }

    /// <summary>GameObject::GetForwardDirection (gameobject.cpp:662-676): -UNIT_Y turned by the Z rotation.</summary>
    static Vector3 ForwardOf(float rotZ)
    {
        float a = rotZ * MathF.PI / 180f;
        return new Vector3(MathF.Sin(a), -MathF.Cos(a), 0f);
    }

    /// <summary>The point 20 out from the rope at m_fAngle (FUN_1409f25a0 = sin for x, FUN_1409f2310 = cos for y,
    /// autofindtaxistation.cpp:166-168), at <paramref name="z"/>.</summary>
    Vector3 RopeGrip(float z) =>
        new(20f * MathF.Sin(ropeAngle) + ropeBase.X, 20f * MathF.Cos(ropeAngle) + ropeBase.Y, z);

    /// <summary>
    /// StateRope::vfunc_4 (@0x1417e1170, statemanager.cpp:1222-1263): State::vfunc_4, StopJump, the take sub (0x38), the
    /// step timer reset, the take timer 200 ms over the animation speed, the position kept, then the rope by
    /// FUN_141659af0(3) (pc.cpp:3154-3165: a ladder, else a rope, 90 over the feet; none in cube mode). With one, its
    /// position; a rope before the facing plane keeps the facing as the angle, one behind it turns the PC to it. Without
    /// one, StateIdle. The shadow goes off (the input key timer m_time110 and the cube request are MyPC's vfunc_8).
    /// The client turns the shadow off after the move to StateIdle too, so a PC that finds no rope stands in StateIdle
    /// without a shadow until a state's exit shows it; here only a PC still on the rope hides it.
    /// </summary>
    void RopeEnter()
    {
        pc.AnimSpeed = 1f;                                // State::vfunc_4 -> State::vfunc_10
        pc.StopJump();
        subs[StateRope] = SubRopeTake;
        ropeStep.Reset();
        ropeTake.Start(bodyTime, (int)(200f / pc.AnimSpeed));
        ropeFrom = pc.Position;
        ropeBase = Vector3.Zero;
        rope = -1;
        if (Climbs != null)
        {
            rope = FindClimb(pc.Position, 3, false, 90f);
            if (rope < 0) rope = FindClimb(pc.Position, 3, true, 90f);
        }
        if (rope < 0) { ChangeState(StateIdle); return; }
        ropeBase = Climbs.Position(rope);
        var forward = ForwardOf(pc.RotationZ);
        // NiPlane(forward, pos).Distance(m_pos54) >= 0
        if (Vector3.Dot(forward, ropeBase - pc.Position) >= 0f)
            ropeAngle = -(pc.RotationZ * MathF.PI / 180f);    // DirectionToNegYawRadians(forward)
        else
        {
            float yaw = RpsFacing(pc.Position, ropeBase);     // DirectionToYawDegrees(m_pos54 - pos)
            ropeAngle = -(yaw * MathF.PI / 180f);
            Turn(yaw);
        }
        ShadowVisible?.Invoke(false);
    }

    /// <summary>
    /// StateRope::vfunc_3 (@0x1417e1400, statemanager.cpp:1278-1339), on the record's move (vfunc_22): no rope does nothing.
    /// The take moves from the kept position to 50 over the rope's base, 20 out at the angle, by the take timer's ratio
    /// where the capsule fits, faces the rope and, at the timer's end, holds on (0x33). Holding on, up starts a climb up
    /// from the idle or a cycle's end, down a climb down; a side input turns the angle 2 rad/s (left adds) and, with no
    /// up or down, turns (0x37) with the step reset; a cycle's end with no input and no step left is the idle. Then the
    /// step (<see cref="RopeStepLength"/>) along the rope (<see cref="RopeAlong"/>).
    /// </summary>
    void RopeMove(float dt)
    {
        if (rope < 0) return;
        var input = MoveInput;
        ref int sub = ref subs[StateRope];
        if (sub == SubRopeTake)
        {
            var target = ropeFrom + (RopeGrip(ropeBase.Z + 50f) - ropeFrom) * ropeTake.Ratio(bodyTime);
            if (!pc.CapsuleOverlapsAt(target)) pc.Position = target;
            Turn(-(ropeAngle * 180f / MathF.PI));
            if (ropeTake.Expired(bodyTime)) { ropeTake.Reset(); sub = SubRopeIdle; }
        }
        else
        {
            if (input.Y > 0f) { if (sub is SubRopeCycleEnd or SubRopeIdle) sub = SubRopeUp; }
            else if (input.Y < 0f) sub = SubRopeDown;
            if (input.X != 0f)
            {
                ropeAngle += input.X < 0f ? 2f * dt : -2f * dt;
                if (MathF.Abs(input.Y) < 1e-6f) { sub = SubRopeTurn; ropeStep.Reset(); }   // IsNearlyEqual(y, 0)
            }
            if (sub == SubRopeCycleEnd && input == Vector2.Zero && !ropeStep.Running(bodyTime)) sub = SubRopeIdle;
        }
        RopeAlong(RopeStepLength(), input.X);
    }

    /// <summary>
    /// StateRope::FUN_1417e1e60 (@0x1417e1e60, statemanager.cpp:1431-1482): a rope no longer climbable lets go (0x39) over
    /// ground (GetGroundDistance unlimited). Climbing up, the step is 150 times the step timer's ratio since the last
    /// frame; the next rope 150 over the feet is taken (SetRope: another one, its position), and without one the top
    /// (50 over the base) ends the climb at the idle. Climbing down, the same with the rope 75 under the feet, and
    /// without one the base drops the PC into StateFall.
    /// </summary>
    float RopeStepLength()
    {
        var pos = pc.Position;
        ref int sub = ref subs[StateRope];
        float step = 0f;
        if (!Climbs.Usable(rope))
        {
            if (GroundDistance?.Invoke(0f) is float g && g != float.MaxValue) sub = SubRopeLetGo;
        }
        else if (sub == SubRopeUp)
        {
            step = 150f * ropeStep.RatioDelta(bodyTime);
            int next = FindClimb(pos, 1, true, 150f);
            if (next < 0)
            {
                if (pos.Z + step > ropeBase.Z + 50f) { sub = SubRopeIdle; ropeStep.Reset(); }
            }
            else SetRope(next);
        }
        else if (sub == SubRopeDown)
        {
            step = 150f * ropeStep.RatioDelta(bodyTime);
            int next = FindClimb(pos, 2, true, 90f);
            if (next < 0)
            {
                if (pos.Z - step < ropeBase.Z) { ChangeState(StateFall); return 0f; }
            }
            else SetRope(next);
        }
        return step;
    }

    /// <summary>StateRope::SetRope (@0x1417e1df0, statemanager.cpp:1419-1428): another rope than the held one, and its position.</summary>
    void SetRope(int next)
    {
        if (rope >= 0 && rope != next) { rope = next; ropeBase = Climbs.Position(next); }
    }

    /// <summary>
    /// StateRope::MoveAlongRope (@0x1417e20d0, statemanager.cpp:1485-1515): the step up or down; letting go steps down and
    /// goes to StateFall; a side input puts the PC 20 out at the angle, facing the rope; the PC goes to the target where
    /// the capsule fits.
    /// </summary>
    void RopeAlong(float dz, float turn)
    {
        var target = pc.Position;
        int sub = subs[StateRope];
        if (sub == SubRopeUp && dz != 0f) target.Z += dz;
        else if (sub == SubRopeDown && dz != 0f) target.Z -= dz;
        else if (sub == SubRopeLetGo)
        {
            target.Z -= dz;
            ChangeState(StateFall);
        }
        if (turn != 0f)
        {
            var grip = RopeGrip(target.Z);
            target.X = grip.X;
            target.Y = grip.Y;
            Turn(-(ropeAngle * 180f / MathF.PI));
        }
        if (pc.Position != target && !pc.CapsuleOverlapsAt(target)) pc.Position = target;
    }

    /// <summary>StateRope::vfunc_9 (@0x1417e1ba0, statemanager.cpp:1374-1385): PlayAnimationById of the sub's action: the
    /// idle POLE_IDLE, up POLE_UP, down POLE_DOWN, the turn POLE_TURN, the take POLE_TAKE; a cycle's end and letting go
    /// play nothing.</summary>
    void RopeFrame()
    {
        int act = subs[StateRope] switch
        {
            SubRopeIdle => ActPoleIdle,
            SubRopeUp => ActPoleUp,
            SubRopeDown => ActPoleDown,
            SubRopeTurn => ActPoleTurn,
            SubRopeTake => ActPoleTake,
            _ => -1,
        };
        if (act >= 0 && !pc.IsAction(act)) pc.PlayAction(act, pc.AnimSpeed, false);
    }

    /// <summary>StateRope::TextKeyEvent (@0x1417e1c70, statemanager.cpp:1388-1396): the "begin" key of POLE_UP or POLE_DOWN
    /// starts the step timer, 400 ms over the animation speed (FUN_1417e23c0, :1518-1521).</summary>
    void RopeTextKey(string key)
    {
        if (key == "begin" && (pc.SequenceOfAction(ActPoleUp) || pc.SequenceOfAction(ActPoleDown)))
            ropeStep.Start(bodyTime, (int)(400f / pc.AnimSpeed));
    }

    /// <summary>StateRope::EndOfSequence (@0x1417e1d00, statemanager.cpp:1399-1416): the end of a climb cycle (POLE_UP or
    /// POLE_DOWN) is the cycle's end with the animation stopped (FUN_14166e0a0), so the next cycle starts from 0; the end
    /// of the turn or the take is the idle.</summary>
    void RopeEndOfSequence(int action)
    {
        if (action is ActPoleUp or ActPoleDown)
        {
            subs[StateRope] = SubRopeCycleEnd;
            pc.StopAnimation();
        }
        else if (action is ActPoleTurn or ActPoleTake) subs[StateRope] = SubRopeIdle;
    }

    // ---- StateLadder (8) ---------------------------------------------------------------------------------------------

    // m_pLadder (-1 none), m_timerUp / m_timerDown (a climb cycle's step up / down), m_bUpFlip / m_bDownFlip (which
    // hand leads the next cycle)
    int ladder = -1;
    ClientTimer ladderUp, ladderDown;
    bool ladderUpFlip, ladderDownFlip;
    // m_step0 (the take from below), m_step1 (the take from the top), m_step2 (the take from the air), m_step3 (the
    // landing at the top)
    LadderStep ladderTakeUp, ladderTakeDown, ladderTakeAir, ladderLand;

    /// <summary>Unk_LadderStep (stateladder.cpp:96-123): three points and a timer; FUN_1417d79e0 sets the points with the
    /// timer reset, FUN_1417d7a60 clears them, FUN_1417d7ad0 starts the timer, FUN_1417d7b00 is its ratio.</summary>
    struct LadderStep
    {
        public Vector3 A, B, C;
        public ClientTimer Timer;
        public void Set(Vector3 a, Vector3 b, Vector3 c) { Timer.Reset(); A = a; B = b; C = c; }
        public void Clear() => Set(Vector3.Zero, Vector3.Zero, Vector3.Zero);
    }

    /// <summary>
    /// StateLadder::vfunc_4 (@0x1417d7ce0, stateladder.cpp:140-203): State::vfunc_4, StopJump, both step timers reset, the
    /// four steps cleared, the hands back. The take sub picks the side (from below 0x2f: 1, from the top 0x30: 2, else 3)
    /// for FUN_141659af0 (a ladder, else a rope, 90 over the feet). With one the PC faces it (its Z rotation + 180 in whole
    /// degrees, as the rotation and the target yaw), its base is the entity's position less the new facing times
    /// its extrude offset at the rung height (<see cref="LadderRung"/>), and the take starts: from below a straight
    /// 150 ms move to the base, from the top a 200 ms move over the base at the feet' height then down to it, from the
    /// air (any other sub, which becomes 0x31) a straight 100 ms move. Without one, StateIdle. The shadow goes off.
    /// The client turns the shadow off after the move to StateIdle too (as <see cref="RopeEnter"/>); here only a PC
    /// on the ladder hides it. MyPC's input timer (m_timerPos) and the cube request are not another player's.
    /// </summary>
    void LadderEnter()
    {
        pc.AnimSpeed = 1f;                                // State::vfunc_4 -> State::vfunc_10
        pc.StopJump();
        ladderUp.Reset();
        ladderDown.Reset();
        ladderTakeUp.Clear();
        ladderTakeDown.Clear();
        ladderTakeAir.Clear();
        ladderLand.Clear();
        ladderUpFlip = ladderDownFlip = false;
        ref int sub = ref subs[StateLadder];
        int side = sub == SubLadderTakeUp ? 1 : sub == SubLadderTakeDown ? 2 : 3;
        ladder = -1;
        if (Climbs != null)
        {
            ladder = FindClimb(pc.Position, side, false, 90f);
            if (ladder < 0) ladder = FindClimb(pc.Position, side, true, 90f);
        }
        if (ladder < 0) { ChangeState(StateIdle); return; }
        float rot = WholeDegrees(Climbs.Yaw(ladder) + 180f);  // FUN_140291bc0 (commonutil.cpp:1527-1533)
        SetRotationAndTargetYaw(rot);
        var basePos = Climbs.Position(ladder) - ForwardOf(rot) * Climbs.Extrude(ladder);
        basePos.Z = LadderRung(ladder);
        var pos = pc.Position;
        var mid = new Vector3(basePos.X, basePos.Y, pos.Z);
        ladderTakeUp.Set(pos, Vector3.Zero, basePos);
        ladderLand.Set(pos, mid, basePos);
        ladderTakeDown.Set(pos, mid, basePos);
        ladderTakeAir.Set(pos, Vector3.Zero, basePos);
        if (sub == SubLadderTakeUp) ladderTakeUp.Timer.Start(bodyTime, 150);
        else if (sub == SubLadderTakeDown) ladderTakeDown.Timer.Start(bodyTime, 200);
        else
        {
            sub = SubLadderTakeAir;
            ladderTakeAir.Timer.Start(bodyTime, 100);
        }
        ShadowVisible?.Invoke(false);
    }

    /// <summary>NormalizeDegrees (@0x140291b70, commonutil.cpp:1518-1525) as FUN_140291bc0 applies it: the whole degrees
    /// (truncated) into [0, 360).</summary>
    static float WholeDegrees(float deg)
    {
        int n = (int)deg % 360;
        if (n < 0) n += 360;
        return n;
    }

    /// <summary>StateLadder::FUN_1417d9880 (@0x1417d9880, stateladder.cpp:563-577): of the rungs 56 and 131 over the
    /// entity's position, the one whose offset from the hands (90 over the feet) is the smaller, less 5.</summary>
    float LadderRung(int climb)
    {
        float above = pc.Position.Z + 90f, at = Climbs.Position(climb).Z;
        float near = MathF.Abs(above - at + 56f), far = MathF.Abs(above - at + 131f);
        return (near < far ? at + 56f : at + 131f) - 5f;
    }

    /// <summary>
    /// StateLadder::vfunc_3 (@0x1417d8370, stateladder.cpp:219-243), on the record's move (vfunc_22): no ladder does
    /// nothing. A climb cycle whose step is over puts the PC where it is and holds on (0x2a); holding on, up climbs up and
    /// down climbs down; then the step (<see cref="LadderClimb"/>) places the PC (<see cref="LadderPlace"/>).
    /// </summary>
    void LadderMove()
    {
        if (ladder < 0) return;
        ref int sub = ref subs[StateLadder];
        if (sub == SubLadderUp && !ladderUp.Running(bodyTime)) { LadderPlace(0f); sub = SubLadderIdle; }
        if (sub == SubLadderDown && !ladderDown.Running(bodyTime)) { LadderPlace(0f); sub = SubLadderIdle; }
        if (sub == SubLadderIdle)
        {
            float y = MoveInput.Y;
            if (y > 0f) sub = SubLadderUp;
            else if (y < 0f) sub = SubLadderDown;
        }
        LadderPlace(LadderClimb());
    }

    /// <summary>PC::FUN_141659b80 (@0x141659b80, pc.cpp:3167-3214), which FUN_141659af0 (:3153-3165) runs too: nothing
    /// (-1) in cube mode (IsInCubeMode, :3170 and :3156), else the field's climb.</summary>
    int FindClimb(Vector3 feet, int kind, bool rope, float height) => pc.InCubeMode ? -1 : Climbs.Find(feet, kind, rope, height);

    string swimKf, swimIdleName, swimRunName, swimDashName;

    /// <summary>
    /// PC::GetSwimAnimName (@0x14165e2a0, pc.cpp:3509-3527), which StateIdle's water idle, StateSwim and StateSwimDash ask of
    /// any PC (FUN_1417b8370): with a swim gem (<see cref="IRemotePc.SwimKf"/>) its CGemSwimData name, GetIdleAnimName
    /// "SwimIdle_{kf}" for 0x30, GetDashAnimName "SwimDash_{kf}" for 0x32, GetRunAnimName "SwimRun_{kf}" for any other
    /// (itemgempropertytable.cpp:193-209); null without one. The names are built once per gem.
    /// </summary>
    internal string SwimSequence(int action)
    {
        string kf = pc.SwimKf;
        if (kf == null) return null;
        if (!ReferenceEquals(kf, swimKf))
        {
            swimKf = kf;
            swimIdleName = "SwimIdle_" + kf;
            swimRunName = "SwimRun_" + kf;
            swimDashName = "SwimDash_" + kf;
        }
        return action == ActWaterIdle ? swimIdleName : action == ActWaterDash ? swimDashName : swimRunName;
    }

    /// <summary>StateLadder::FUN_1417d8b20 (@0x1417d8b20, stateladder.cpp:347-367): the ladder 90 over (side 1) or 75 under
    /// (side 2) the feet, -1 for none or for another one turned otherwise than the held one.</summary>
    int NextLadder(int side)
    {
        int found = FindClimb(pc.Position, side, false, 90f);
        if (found < 0) return -1;
        if (found != ladder && Climbs.Yaw(found) != Climbs.Yaw(ladder)) return -1;
        return found;
    }

    /// <summary>
    /// StateLadder::UpdateClimb (@0x1417d8c00, stateladder.cpp:370-470): a ladder no longer climbable lets go (0x32) over
    /// ground (GetGroundDistance unlimited). Climbing up, the step is 75 times the up timer's ratio since the last frame;
    /// the next ladder up is taken, and without one the top (<see cref="LadderTop"/>, 5 over the hit, none: no step)
    /// within 150 of the stepped feet where the capsule fits starts the 200 ms landing over it (0x2d), else the PC holds
    /// on. Climbing down, the same with the down timer and the next ladder down; without one, ground under the feet
    /// that the step reaches lands at the bottom (0x2e, the PC lifted 1 over it when below), else a step under the
    /// ladder's position drops the PC into StateFall; with no ground at all the bottom is the ladder's position.
    /// </summary>
    float LadderClimb()
    {
        ref int sub = ref subs[StateLadder];
        float move = 0f;
        if (!Climbs.Usable(ladder))
        {
            if (GroundDistance?.Invoke(0f) is float g && g != float.MaxValue) sub = SubLadderLetGo;
        }
        else if (sub == SubLadderUp)
        {
            move = 75f * ladderUp.RatioDelta(bodyTime);
            int next = NextLadder(1);
            if (next < 0)
            {
                if (LadderTop() is not Vector3 top) return 0f;
                top.Z += 5f;
                var pos = pc.Position;
                pos.Z += move;
                if (Vector3.Distance(pos, top) > 150f) sub = SubLadderIdle;
                else if (!pc.CapsuleOverlapsAt(top))
                {
                    ladderLand.Set(pos, new Vector3(pos.X, pos.Y, top.Z), top);
                    ladderLand.Timer.Start(bodyTime, 200);
                    sub = SubLadderUpLand;
                }
                else sub = SubLadderIdle;
            }
            else if (next != ladder) ladder = next;
        }
        else if (sub == SubLadderDown)
        {
            move = 75f * ladderDown.RatioDelta(bodyTime);
            int next = NextLadder(2);
            if (next < 0)
            {
                var pos = pc.Position;
                float at = Climbs.Position(ladder).Z;
                if (GroundDistance?.Invoke(0f) is float g)
                {
                    float hit = pos.Z - g;
                    if (pos.Z - move <= hit && g != float.MaxValue)
                    {
                        sub = SubLadderDownLand;
                        if (pos.Z < hit) pc.Position = new Vector3(pos.X, pos.Y, hit + 1f);
                    }
                    else if (pos.Z - move <= at) ChangeState(StateFall);
                }
                else if (MathF.Abs(pos.Z - at) <= 1e-6f) sub = SubLadderDownLand;   // IsNearlyEqual
            }
            else if (next != ladder) ladder = next;
        }
        return move;
    }

    /// <summary>StateLadder::FUN_1417d99e0 (@0x1417d99e0, stateladder.cpp:580-597): the hit of an unlimited ray straight
    /// down from 75 ahead of the feet and 500 over them, on groups 0x201 with the PC left out; null for none (ZERO).</summary>
    Vector3? LadderTop()
    {
        var from = pc.Position + ForwardOf(pc.RotationZ) * 75f;
        from.Z += 500f;
        return pc.CastDown(from, 0x201) is Vector3 hit && hit != Vector3.Zero ? hit : null;
    }

    /// <summary>
    /// StateLadder::FUN_1417d9240 (@0x1417d9240, stateladder.cpp:473-560): climbing up or down steps the feet; letting go
    /// steps down and goes to StateFall; the landing at the top goes to the point over the top in the first half of its
    /// timer, to the top in the second, and at the end stands there in StateIdle; the takes from below and from the air
    /// move straight to the base, the take from the top over it then down, and at the end hold on (0x2a). Any other sub
    /// leaves the PC where it is. The position is set without a capsule test (vfunc_19).
    /// </summary>
    void LadderPlace(float dist)
    {
        var pos = pc.Position;
        ref int sub = ref subs[StateLadder];
        switch (sub)
        {
            case SubLadderUp: pos.Z += dist; break;
            case SubLadderDown: pos.Z -= dist; break;
            case SubLadderLetGo:
                pos.Z -= dist;
                ChangeState(StateFall);
                break;
            case SubLadderUpLand:
            {
                float r = ladderLand.Timer.Ratio(bodyTime);
                if (r <= 0.5f) pos = ladderLand.A + (ladderLand.B - ladderLand.A) * (r * 2f);
                else if (r < 1f) pos = ladderLand.B + (ladderLand.C - ladderLand.B) * ((r - 0.5f) * 2f);
                else if (r == 1f)
                {
                    pos = ladderLand.C;
                    ChangeState(StateIdle);
                }
                break;
            }
            case SubLadderTakeUp:
            {
                float r = ladderTakeUp.Timer.Ratio(bodyTime);
                if (r == 1f) { pos = ladderTakeUp.C; sub = SubLadderIdle; }
                else pos = ladderTakeUp.A + (ladderTakeUp.C - ladderTakeUp.A) * r;
                break;
            }
            case SubLadderTakeDown:
            {
                float r = ladderTakeDown.Timer.Ratio(bodyTime);
                if (r <= 0.5f) pos = ladderTakeDown.A + (ladderTakeDown.B - ladderTakeDown.A) * (r * 2f);
                else if (r < 1f) pos = ladderTakeDown.B + (ladderTakeDown.C - ladderTakeDown.B) * ((r - 0.5f) * 2f);
                else if (r == 1f) { pos = ladderTakeDown.C; sub = SubLadderIdle; }
                break;
            }
            case SubLadderTakeAir:
            {
                float r = ladderTakeAir.Timer.Ratio(bodyTime);
                if (r == 1f) { pos = ladderTakeAir.C; sub = SubLadderIdle; }
                else pos = ladderTakeAir.A + (ladderTakeAir.C - ladderTakeAir.A) * r;
                break;
            }
            default:
                return;
        }
        pc.Position = pos;
    }

    /// <summary>StateLadder::vfunc_9 (@0x1417d86d0, stateladder.cpp:266-308): PlayAnimationById of the sub's action: holding
    /// on LADDER_IDLE with the hands back; up LADDER_L_UP or LADDER_R_UP and down LADDER_L_DOWN or LADDER_R_DOWN by the
    /// leading hand; the landings LADDER_UP_LAND and LADDER_DOWN_LAND; the takes from the top LADDER_DOWN_TAKE and from
    /// below LADDER_UP_TAKE; the take from the air and letting go play nothing.</summary>
    void LadderFrame()
    {
        int act;
        switch (subs[StateLadder])
        {
            case SubLadderIdle: act = ActLadderIdle; ladderUpFlip = ladderDownFlip = false; break;
            case SubLadderUp: act = ladderUpFlip ? ActLadderLUp : ActLadderRUp; break;
            case SubLadderDown: act = ladderDownFlip ? ActLadderLDown : ActLadderRDown; break;
            case SubLadderUpLand: act = ActLadderUpLand; break;
            case SubLadderDownLand: act = ActLadderDownLand; break;
            case SubLadderTakeDown: act = ActLadderDownTake; break;
            case SubLadderTakeUp: act = ActLadderUpTake; break;
            default: return;
        }
        if (!pc.IsAction(act)) pc.PlayAction(act, pc.AnimSpeed, false);
    }

    /// <summary>StateLadder::TextKeyEvent (@0x1417d8840, stateladder.cpp:311-324): the "begin" key of a climb up starts the
    /// up timer, of a climb down the down timer, 200 ms over the animation speed.</summary>
    void LadderTextKey(string key)
    {
        if (key != "begin") return;
        if (pc.SequenceOfAction(ActLadderLUp) || pc.SequenceOfAction(ActLadderRUp))
            ladderUp.Start(bodyTime, (int)(200f / pc.AnimSpeed));
        else if (pc.SequenceOfAction(ActLadderLDown) || pc.SequenceOfAction(ActLadderRDown))
            ladderDown.Start(bodyTime, (int)(200f / pc.AnimSpeed));
    }

    /// <summary>StateLadder::EndOfSequence (@0x1417d8980, stateladder.cpp:327-344): the end of a climb cycle with the move
    /// still up or down stops the animation (FUN_14166e0a0), so the next cycle starts from 0, and the other hand leads
    /// it; the end of LADDER_DOWN_LAND is StateIdle.</summary>
    void LadderEndOfSequence(int action)
    {
        if (action is ActLadderLUp or ActLadderRUp)
        {
            if (MoveInput.Y != 0f) pc.StopAnimation();
            ladderUpFlip = !ladderUpFlip;
        }
        else if (action is ActLadderLDown or ActLadderRDown)
        {
            if (MoveInput.Y != 0f) pc.StopAnimation();
            ladderDownFlip = !ladderDownFlip;
        }
        else if (action == ActLadderDownLand) ChangeState(StateIdle);
    }

    // ---- StateClimb (0x1d) -------------------------------------------------------------------------------------------

    bool climbAltUp, climbAltSide;
    float climbHang;   // m_timerHang's run since its last start (100 ms)
    float climbDt;     // the last frame's time (CMainSystem::GetLastGameTimeDelta for the text key's move)

    /// <summary>
    /// StateClimb::vfunc_4 (@0x1417bc180, state.cpp:1029-1056): StateMoveSkill::vfunc_4 (State::vfunc_4, then without a
    /// level row of the record's skill the fallback, StateIdle, state.cpp:1008), the alt flags and the hang timer reset, the
    /// shadow off, the sub the take from below (0x60) when PC::FUN_14165b500(1) finds a wall ahead (which puts the feet
    /// 28 off it facing it, pc.cpp:3874-3877) and the take from the top (0x61) otherwise, then StopJump. The record's sub
    /// gives way to it, as in the client.
    /// </summary>
    void ClimbEnter()
    {
        pc.AnimSpeed = 1f;                                // State::vfunc_4 -> State::vfunc_10
        // Deviation: the client's StateMoveSkill::vfunc_4 sends the PC to its fallback (StateIdle) and then runs the rest of
        // this enter, so that PC idles with its shadow off; the port stops here and keeps the shadow on
        if (HasSkillLevel != null && !HasSkillLevel(pendingMoveSkill, pendingMoveLevel)) { ChangeState(StateIdle); return; }
        climbAltUp = climbAltSide = false;
        climbHang = 0f;
        ShadowVisible?.Invoke(false);
        if (pc.ClimbWallAhead(pc.Position, pc.RotationZ) is var (feet, rot))
        {
            pc.Position = feet;
            SetRotationAndTargetYaw(rot);
            subs[StateClimb] = SubClimbTakeUp;
        }
        else subs[StateClimb] = SubClimbTakeDown;
        pc.StopJump();
    }

    /// <summary>
    /// StateClimb::vfunc_3 (@0x1417bc390, state.cpp:1068-1081): StateMoveSkill::FUN_1417df6a0 (the EP and skill use checks)
    /// is MyPC's and true for another PC (statemanager.cpp:782), so UpdatePhaseFromInput, MoveByPhase and FUN_1417bda60 run
    /// on the record's move; MoveByPhase's first test, FUN_1417be990 (state.cpp:1541-1567), is <see cref="ClimbByInput"/>.
    /// FUN_1417bd6c0 (a marker moving onto the climber ends the climb) is <see cref="ClimbMarkerEnds"/>. The frame ends with the
    /// hit report cleared (GetHitReport()->FUN_140cfaf30, :1078-1079, gameobjectcontrollerhitreport.cpp:88-92), so the marker
    /// test only skips a marker touched in that frame's move and no marker hit before the climb carries the climber.
    /// </summary>
    void ClimbMove(float dt)
    {
        climbDt = dt;
        ClimbPhaseFromInput();
        ClimbByPhase(dt);
        if (Cur == StateClimb) ClimbCheck();
        if (ClimbMarkerEnds()) ChangeState(StateIdle);
        pc.ClearHits();
    }

    /// <summary>StateClimb::FUN_1417bd6c0 (@0x1417bd6c0, state.cpp:1303-1335), which vfunc_3 runs after FUN_1417bda60 and
    /// on true goes to Idle (vfunc_59(1), :1076-1077): a marker moving up within 50 below the feet, or one moving down above
    /// the hands (feet + 90, the ray 50 long, the test 140), ends the climb.</summary>
    bool ClimbMarkerEnds()
    {
        var feet = pc.Position;
        if (pc.ClimbMarkerRay(feet, false, out float vz, out float d) && vz > 0f && d <= 50f) return true;
        return pc.ClimbMarkerRay(feet + new Vector3(0f, 0f, 90f), true, out vz, out d) && vz < 0f && d <= 140f;
    }

    /// <summary>StateClimb::UpdatePhaseFromInput (@0x1417bdee0, state.cpp:1392-1430): the takes, over the top and the landing
    /// keep their sub; otherwise the move input (x left, y up; x reversed when facing -Y or -X) picks hanging, up, down,
    /// left, right or a diagonal.</summary>
    void ClimbPhaseFromInput()
    {
        ref int sub = ref subs[StateClimb];
        if (sub is SubClimbTakeUp or SubClimbOverTop or SubClimbTakeDown or SubClimbDownLand) return;
        var input = MoveInput;
        var f = ForwardOf(pc.RotationZ);
        if (f.Y < -0.999f || f.X < -0.999f) input.X = -input.X;
        if (input == Vector2.Zero) sub = SubClimbHang;
        else if (input.X == 0f) { if (input.Y > 0f) sub = SubClimbUp; else if (input.Y < 0f) sub = SubClimbDown; }
        else if (input.Y == 0f) { if (input.X > 0f) sub = SubClimbLeft; else if (input.X < 0f) sub = SubClimbRight; }
        else if (input.Y > 0f) sub = input.X > 0f ? SubClimbUpLeft : SubClimbUpRight;
        else sub = input.X > 0f ? SubClimbDownLeft : SubClimbDownRight;
    }

    /// <summary>
    /// StateClimb::MoveByPhase (@0x1417be120, state.cpp:1433-1492) with MoveUp / MoveDown / MoveLeft / MoveRight
    /// (state.cpp:1497-1529): up at climbSpeedV while a wall is in front of the hands, down at climbSpeedV, sideways at
    /// climbSpeedH while a cube is 30 to that side; over the top 170 up and 105 forward per second, the take from the top
    /// 170 down per second; hanging, each 100 ms with no wall in front goes to StateIdle. All move by vfunc_68 with no
    /// gravity (the last argument 1).
    /// </summary>
    void ClimbByPhase(float dt)
    {
        if (ClimbByInput(dt)) return;
        climbHang += dt;
        float v = pc.ClimbSpeedV, h = pc.ClimbSpeedH;
        switch (subs[StateClimb])
        {
            case SubClimbUp: ClimbUp(v, dt); break;
            case SubClimbDown: ClimbStep(new Vector3(0, 0, -v * dt), dt); break;
            case SubClimbLeft: ClimbSide(true, h, dt); break;
            case SubClimbRight: ClimbSide(false, h, dt); break;
            case SubClimbUpLeft: ClimbUp(v, dt); ClimbSide(true, h, dt); break;
            case SubClimbUpRight: ClimbUp(v, dt); ClimbSide(false, h, dt); break;
            case SubClimbDownLeft: ClimbStep(new Vector3(0, 0, -v * dt), dt); ClimbSide(true, h, dt); break;
            case SubClimbDownRight: ClimbStep(new Vector3(0, 0, -v * dt), dt); ClimbSide(false, h, dt); break;
            case SubClimbOverTop: ClimbStep((new Vector3(0, 0, 170f) + ForwardOf(pc.RotationZ) * 105f) * dt, dt); break;
            case SubClimbTakeDown: ClimbStep(new Vector3(0, 0, -170f * dt), dt); break;
            case SubClimbHang:
                if (climbHang >= 0.1f)
                {
                    climbHang = 0f;
                    if (!pc.ClimbWallInFront(pc.Position, pc.RotationZ)) ChangeState(StateIdle);
                }
                break;
        }
    }

    void ClimbUp(float v, float dt)
    {
        if (pc.ClimbWallInFront(pc.Position, pc.RotationZ)) ClimbStep(new Vector3(0, 0, v * dt), dt);
    }

    /// <summary>
    /// StateClimb::FUN_1417be990 (@0x1417be990, state.cpp:1541-1567), MoveByPhase's first test: while the viewer's own
    /// CMouseController has a move (HasMove, unit_140ad1860_mousecontroller.cpp:433-437: m_vMove not zero) and the sub is a
    /// climb (0x57-0x5e), the PC moves by its move buffer (m_pos98) instead: x to the side (-facing x Z) at climbSpeedH and
    /// y up at climbSpeedV, by vfunc_68 with no gravity, with no wall or cube test; true then, and the phase moves skip.
    /// </summary>
    bool ClimbByInput(float dt)
    {
        int sub = subs[StateClimb];
        if (sub < SubClimbUp || sub > SubClimbRight || ViewerClickMoves?.Invoke() != true) return false;
        var f = ForwardOf(pc.RotationZ);
        var side = new Vector3(-f.Y, f.X, 0f);                  // -(facing x Z)
        var input = MoveInput;
        ClimbStep(side * (input.X * dt * pc.ClimbSpeedH) + new Vector3(0, 0, input.Y * dt * pc.ClimbSpeedV), dt);
        return true;
    }

    // kLeft = -facing x Z, kRight = facing x Z
    void ClimbSide(bool left, float h, float dt)
    {
        if (!pc.ClimbSideCube(pc.Position, pc.RotationZ, left)) return;
        var f = ForwardOf(pc.RotationZ);
        var right = new Vector3(f.Y, -f.X, 0f);
        ClimbStep((left ? -right : right) * h * dt, dt);
    }

    void ClimbStep(Vector3 move, float dt) => MoveBy(move, dt, noVelocity: true);

    /// <summary>
    /// StateClimb::FUN_1417bda60 (@0x1417bda60, state.cpp:1340-1390): climbing down, ground within 5 lands (0x62); climbing
    /// up, a climbable wall ahead keeps the climb, or goes over the top (0x5f) when the top rays find no more wall; hanging,
    /// over the top and the takes stop here. Otherwise FUN_1417bd310: a wall at +54 turns the PC to face it, none lets go
    /// (StopJump, StateFall).
    /// </summary>
    void ClimbCheck()
    {
        ref int sub = ref subs[StateClimb];
        var feet = pc.Position;
        float rot = pc.RotationZ;
        switch (sub)
        {
            case SubClimbDown or SubClimbDownLeft or SubClimbDownRight:
                if (GroundDistance?.Invoke(5f) != null) { sub = SubClimbDownLand; return; }
                break;
            case SubClimbUp or SubClimbUpLeft or SubClimbUpRight:
                if (pc.ClimbableWallAhead(feet, rot))
                {
                    if (pc.ClimbTopClear(feet, rot)) sub = SubClimbOverTop;
                    return;
                }
                break;
            case SubClimbHang or SubClimbOverTop or SubClimbTakeUp or SubClimbTakeDown:
                return;
        }
        if (pc.ClimbWallFacing(feet, rot) is float face) SetRotationAndTargetYaw(face);
        else
        {
            pc.StopJump();
            ChangeState(StateFall);
        }
    }

    /// <summary>StateClimb::vfunc_9 (@0x1417bc6e0, state.cpp:1106-1145): PlayAnimationById of the sub's action: hanging
    /// CLIMB_IDLE with the alt flags reset; up CLIMB_L_UP or CLIMB_R_UP and down CLIMB_L_DOWN or CLIMB_R_DOWN by the alt
    /// flags; left CLIMB_L_CENTER, right CLIMB_R_CENTER; over the top CLIMB_UP_LAND, the takes CLIMB_UP_TAKE and
    /// CLIMB_DOWN_TAKE, the landing CLIMB_DOWN_LAND.</summary>
    void ClimbFrame()
    {
        int act;
        switch (subs[StateClimb])
        {
            case SubClimbHang: act = ActClimbIdle; climbAltUp = climbAltSide = false; break;
            case SubClimbUp or SubClimbUpLeft or SubClimbUpRight: act = climbAltUp ? ActClimbLUp : ActClimbRUp; break;
            case SubClimbDown or SubClimbDownLeft or SubClimbDownRight: act = climbAltSide ? ActClimbLDown : ActClimbRDown; break;
            case SubClimbLeft: act = ActClimbLCenter; break;
            case SubClimbRight: act = ActClimbRCenter; break;
            case SubClimbOverTop: act = ActClimbUpLand; break;
            case SubClimbTakeUp: act = ActClimbUpTake; break;
            case SubClimbTakeDown: act = ActClimbDownTake; break;
            case SubClimbDownLand: act = ActClimbDownLand; break;
            default: return;
        }
        if (!pc.IsAction(act)) pc.PlayAction(act, pc.AnimSpeed, false);
    }

    /// <summary>StateClimb::TextKeyEvent (@0x1417bc8a0, state.cpp:1148-1157): "upLanding" in CLIMB_UP_LAND moves the PC 2
    /// along its facing (vfunc_68 with no gravity).</summary>
    void ClimbTextKey(string key)
    {
        if (key == "upLanding" && pc.SequenceOfAction(ActClimbUpLand)) MoveBy(ForwardOf(pc.RotationZ) * 2f, climbDt, noVelocity: true);
    }

    /// <summary>StateClimb::EndOfSequence (@0x1417bc9b0, state.cpp:1160-1186): the end of a climb up or down cycle with the
    /// move still up or down stops the animation (FUN_14166e0a0), so the next cycle starts from 0, and the other hand
    /// leads it; a sideways cycle with the move still sideways stops too; CLIMB_UP_LAND's end climbs over the top, the
    /// takes' end hangs, CLIMB_DOWN_LAND's end is StateIdle.</summary>
    void ClimbEndOfSequence(int action)
    {
        ref int sub = ref subs[StateClimb];
        if (action is ActClimbLUp or ActClimbRUp)
        {
            if (MoveInput.Y != 0f) pc.StopAnimation();
            climbAltUp = !climbAltUp;
        }
        else if (action is ActClimbLDown or ActClimbRDown)
        {
            if (MoveInput.Y != 0f) pc.StopAnimation();
            climbAltSide = !climbAltSide;
        }
        else if (action is ActClimbLCenter or ActClimbRCenter) { if (MoveInput.X != 0f) pc.StopAnimation(); }
        else if (action == ActClimbUpLand) ClimbOverTop();
        else if (action is ActClimbUpTake or ActClimbDownTake) sub = SubClimbHang;
        else if (action == ActClimbDownLand) ChangeState(StateIdle);
    }

    /// <summary>StateClimb::ClimbOverTop (@0x1417beb40, state.cpp:1571-1593): the ground GetGroundDistance finds within 150
    /// under a point 90 + 1 + 2 above the feet and 52 ahead (less the 2 margin; none: that point's height) at the feet's
    /// x and y, then StateIdle. The camera shake is MyPC's (FUN_1417b84b0).</summary>
    void ClimbOverTop()
    {
        var pos = pc.Position;
        var probe = pos + new Vector3(0, 0, 90f + 1f + 2f) + ForwardOf(pc.RotationZ) * 52f;
        float dist = 0f;
        if (pc.CastDown(probe, 0x389) is Vector3 hit && probe.Z - hit.Z <= 150f) dist = probe.Z - hit.Z - 2f;
        pc.Position = new Vector3(pos.X, pos.Y, probe.Z - dist);
        ChangeState(StateIdle);
    }

    // ---- StateCrawl (3) and StateDash (0x14) ---------------------------------------------------------------------------

    /// <summary>
    /// StateSwimDash::vfunc_4 (@0x1417fb670, stateswimdash.cpp:92-99): StateMoveSkill::vfunc_4 (statemanager.cpp:670-690):
    /// State::vfunc_4, then, when vfunc_38 finds no level row of the record's skill and level (FUN_1417df370), the fallback
    /// StateSwim (m_nFallbackState 0x1b, stateswimdash.cpp:82) at once; then FUN_1417fbec0 starts the dash effect, on the
    /// fallback's path too, where it stays kept on the left state until its next exit or the PC is freed. SendRequestCube is
    /// MyPC's (FUN_1417b84b0).
    /// </summary>
    void SwimDashEnter()
    {
        pc.AnimSpeed = 1f;                                // State::vfunc_4 -> State::vfunc_10
        if (HasSkillLevel != null && !HasSkillLevel(pendingMoveSkill, pendingMoveLevel))
            ChangeState(StateSwim);                       // FUN_1417df370: vfunc_59(m_nFallbackState)
        SwimTubes.StartDash();
    }

    /// <summary>
    /// StateSwimDash::vfunc_3 (@0x1417fb730, stateswimdash.cpp:111-127): FUN_1417df6a0 (the EP and skill use checks) is
    /// MyPC's and true for another PC, vfunc_63 is 1 for it (pcbase.cpp:1248); the move direction (CalcMoveDirectionNoYaw)
    /// at the speed it has now (vfunc_95), then the speed set to Client::Constants SwimDashSpeed, so the first frame moves
    /// at the speed the left state's exit set; the controller's velocity and the frame's move.
    /// </summary>
    void SwimDashMove(float dt)
    {
        var v = MoveDirection() * EffectiveSpeed;
        Speed = pc.SwimDashSpeed;
        pc.SetVelocity(v);
        MoveBy(v * dt, dt);
    }

    /// <summary>
    /// StateSwimDash::vfunc_9 (@0x1417fbb50, stateswimdash.cpp:167-189): unless the sequence playing is of WATER_DASH (0x32,
    /// FUN_14166de90), WATER_DASH at the rate of vfunc_10(vfunc_95, swim speed m_w, walk speed m_y) (:184); a start of it
    /// (PlayAnimation true) starts the dash effect again (FUN_1417fbec0). With a swim gem its name (PC::GetSwimAnimName(0x32),
    /// :174) is played by name every frame instead, which starts it only when it is not playing.
    /// </summary>
    void SwimDashFrame()
    {
        string dashName = SwimSequence(ActWaterDash);
        if (dashName == null && pc.SequenceOfAction(ActWaterDash)) return;
        pc.AnimSpeed = pc.Gait(EffectiveSpeed, pc.SwimSpeed, pc.WalkSpeed, out _);
        bool played = dashName != null ? !pc.IsNamed(dashName) && pc.PlayNamed(dashName, pc.AnimSpeed) : pc.PlayAction(ActWaterDash, pc.AnimSpeed, false);
        if (played) SwimTubes.StartDash();
    }

    /// <summary>
    /// StateCrawl::vfunc_3 (@0x1417bf080, state.cpp:1660-1674): vfunc_63 is 1 for a PC that is not MyPC
    /// (pcbase.cpp:1248, m_unk_158 0). In the crawl sub (0x1c) the move direction (CalcMoveDirectionNoYaw) at vfunc_95
    /// while the sequence is between its begin_crawling and end_crawling keys, else at 0.0001 m/s, as the controller's
    /// velocity and the frame's move; the still sub (0x1b) moves by zero.
    /// </summary>
    void CrawlMove(float dt)
    {
        var move = Vector3.Zero;
        if (subs[StateCrawl] == 0x1c)
        {
            var dir = MoveDirection();
            float speed = crawling ? EffectiveSpeed : 0.01f;   // 0.0001 m/s in units
            pc.SetVelocity(dir * speed);
            move = dir * (speed * dt);
        }
        MoveBy(move, dt);
    }

    /// <summary>
    /// StateCrawl::vfunc_9 (@0x1417bf3f0, state.cpp:1697-1731): on water StateSwim, in the air past the fall delay
    /// StateFall; the still sub (0x1b) plays CRAWL_IDLE (0x20), the crawl sub plays Prostrate_Crawl_A, or
    /// Prostrate_Crawl_B for a female PC (GetGender 1), by name, setting the speed to 0.807 or 0.84 m/s when the name is
    /// not the one playing (FUN_14166dc50). The input test of vfunc_8 that changes the sub is MyPC's (mypc.cpp:2966): a
    /// remote PC's sub comes from its records.
    /// </summary>
    void CrawlFrame()
    {
        if (pc.OnWater) { ChangeState(StateSwim); return; }
        int delay = Ms(MathF.Sqrt(3f / MathF.Abs(pc.Gravity / 100f)));
        if (pc.InAirFor(delay)) { ChangeState(StateFall); return; }
        switch (subs[StateCrawl])
        {
            case 0x1b:
                if (!pc.IsAction(ActCrawlIdle)) pc.PlayAction(ActCrawlIdle, pc.AnimSpeed, false);
                break;
            case 0x1c:
            {
                string name = pc.Gender == 1 ? CrawlFemale : CrawlMale;
                if (!pc.IsNamed(name))
                {
                    Speed = name == CrawlMale ? 80.7f : 84f;
                    pc.PlayNamed(name, pc.AnimSpeed);
                }
                break;
            }
        }
    }
    const string CrawlMale = "Prostrate_Crawl_A", CrawlFemale = "Prostrate_Crawl_B";

    /// <summary>
    /// A text key of the body's sequence: StateCrawl::TextKeyEvent (@0x1417bf760, state.cpp:1734-1743), in a sequence of
    /// CRAWL_CRAWLING (0x21, FUN_14166de90) begin_crawling starts the crawl's move and end_crawling stops it.
    /// </summary>
    public void StateTextKey(string key)
    {
        if (Cur == StateRope) { RopeTextKey(key); return; }
        if (Cur == StateLadder) { LadderTextKey(key); return; }
        if (Cur == StateClimb) { ClimbTextKey(key); return; }
        if (Cur != StateCrawl || !pc.SequenceOfAction(ActCrawlCrawling)) return;
        if (key == "begin_crawling") crawling = true;
        else if (key == "end_crawling") crawling = false;
    }

    /// <summary>
    /// StateDash::vfunc_4 (@0x1417bf9f0, state.cpp:1782-1797): the distance cleared, the position and the facing
    /// (GetForwardDirection: -UNIT_Y turned by the Z rotation) kept, the speed 20 m/s, the jump stopped, the stop timer
    /// disarmed, then the dash effect (GetCommonResource()-&gt;m_strDashEffect) inserted on the PC.
    /// </summary>
    void DashEnter()
    {
        pc.AnimSpeed = 1f;                                    // State::vfunc_4 -> State::vfunc_10 (state.cpp:1784)
        dashDist = 0f;
        dashLast = pc.Position;
        float z = pc.RotationZ * 3.1415927f / 180f;
        dashDir = new Vector3(MathF.Sin(z), -MathF.Cos(z), 0);
        Speed = 2000f;
        pc.StopJump();
        dashStopDuration = -1f;
        if (DashEffect.Length != 0) InsertEffect?.Invoke(DashEffect);
    }

    /// <summary>
    /// StateDash::vfunc_3 (@0x1417bfbd0, state.cpp:1807-1848): in the rush (0x1d) and the hit rush (0x20) the facing at
    /// vfunc_95; a step under 2 units (a frame at the client's 60 fps) is blocked and goes to StateIdle, touching the
    /// ground starts the skid (0x1f), 600 units past the start goes on (0x1e) until the ground. The skid moves at full
    /// speed until the stop timer is armed, then at 20 m/s times (1 - its ratio), and not at all once it ran out.
    /// </summary>
    void DashMove(float dt)
    {
        int sub = subs[StateDash];
        switch (sub)
        {
            case 0x1d:
            case 0x20:
            {
                MoveBy(dashDir * (EffectiveSpeed * dt), dt);
                var p = pc.Position;
                float step = MathF.Sqrt((p.X - dashLast.X) * (p.X - dashLast.X) + (p.Y - dashLast.Y) * (p.Y - dashLast.Y));
                dashDist += step;
                dashLast = p;
                if (step < DashMinStep * dt * 60f) ChangeState(StateIdle);
                else if (pc.OnGround) subs[StateDash] = 0x1f;
                else if (dashDist >= 600f) subs[StateDash] = 0x1e;
                break;
            }
            case 0x1e:
                if (pc.OnGround) subs[StateDash] = 0x1f;
                else MoveBy(dashDir * (EffectiveSpeed * dt), dt);
                break;
            case 0x1f:
                if (dashStopDuration < 0f) MoveBy(dashDir * (EffectiveSpeed * dt), dt);
                else if (dashStopElapsed < dashStopDuration)
                {
                    dashStopElapsed += dt;
                    Speed = 2000f * (1f - MathF.Min(dashStopElapsed / dashStopDuration, 1f));
                    MoveBy(dashDir * (EffectiveSpeed * dt), dt);
                }
                break;
        }
    }
    /// <summary>StateDash::vfunc_3's blocked step (units per client frame).</summary>
    const float DashMinStep = 2f;

    /// <summary>
    /// StateDash::vfunc_9 (@0x1417c0180, state.cpp:1852-1868): the skid plays JUMP_DASH_LAND (7) when it is not playing,
    /// refreshes the ground material (vfunc_93(true)) and plays the ground's "land" effects; the rush plays
    /// JUMP_DASH_DOWN (6). StateDash::AnimActivated (@0x1417c0320, :1878-1888) arms the stop timer at the start of 7 to
    /// its "stop" key (the time left at the played rate).
    /// </summary>
    void DashFrame()
    {
        switch (subs[StateDash])
        {
            case 0x1f:
                if (!pc.IsAction(ActJumpDashLand))
                {
                    if (pc.PlayAction(ActJumpDashLand, pc.AnimSpeed, false))
                    {
                        float stop = pc.PlayingKeyTime("stop");
                        if (stop >= 0f) { dashStopDuration = stop / MathF.Max(pc.AnimSpeed, 1e-6f); dashStopElapsed = 0f; }
                    }
                    pc.RefreshGround();
                    pc.PlayEffects("land");
                }
                break;
            case 0x1d:
                if (!pc.IsAction(ActJumpDashDown)) pc.PlayAction(ActJumpDashDown, pc.AnimSpeed, false);
                break;
        }
    }

    /// <summary>
    /// The current state's vfunc_6, which PC::vfunc_33 / vfunc_35 call after a hit of damage that changed no state
    /// (pc.cpp:925-952, :1048-1075: pState is the state before the reaction then). StateDash::vfunc_6 (@0x1417c0470,
    /// state.cpp:1900-1909): in the rush the PC goes on hit (0x20) and plays HIT (0x35). StateTaxiCall::vfunc_6
    /// (@0x1417fdae0, statetaxicalldata.cpp:319-326): outside phase 0x69 the call goes to Idle (<see cref="TaxiCallHurt"/>).
    /// State::vfunc_6 does nothing.
    /// </summary>
    public void Hurt()
    {
        if (Cur == StateTaxiCall)
        {
            if (TaxiCallHurt?.Invoke() == true) ChangeState(StateIdle);
            return;
        }
        if (Cur is StateCashCall or StateHomeConvenient)
        {
            // StateCashCall::vfunc_6 (@0x141023330, statecashcalldata.cpp:274-278; it never sets phase 0x69) and
            // StateHomeConvenient::vfunc_6 (@0x140ddd6b0, statehomeconvenient.cpp:342-345): any PC goes to vfunc_7(1), the
            // body shown (vfunc_23(0), as the exit does too) and Idle
            BodyShown?.Invoke(true);
            ChangeState(StateIdle);
            return;
        }
        if (Cur != StateDash || subs[StateDash] != 0x1d) return;
        subs[StateDash] = 0x20;
        if (!pc.IsAction(ActHit)) pc.PlayAction(ActHit, pc.AnimSpeed, false);
    }

    /// <summary>StateTalk::vfunc_9 (@0x1417fc560, statetalk.cpp:160-197), another PC's part (the talk anims are MyPC's): a sub
    /// changed since the last frame stops the kept effect (FUN_1411a6060), then 0x4a keeps the enchant success effect and
    /// 0x4b the fail effect on the PC (FUN_1411a49c0, object 0, SetActor).</summary>
    void TalkFrame()
    {
        int sub = subs[StateTalk];
        if (talkShown == sub) return;
        StopTalkEffect();
        string fx = sub == SubTalkSuccess ? TalkSuccessEffect : sub == SubTalkFail ? TalkFailEffect : "";
        if (fx.Length != 0)
        {
            talkEffect = ActorEffect?.Invoke(fx, 0) ?? 0;
            talkEffectScope = talkEffect != 0 ? StateEffectScope?.Invoke() : null;
        }
        talkShown = sub;
    }

    /// <summary>StateSpawn::vfunc_3 (@0x1417f62f0, statespawn.cpp:93-128): nothing while the timer runs; at the first move
    /// after it hide reason 10 comes off (a record has no StateSpawnData, so no sequence and m_fDuration 0; the mount effect
    /// is a CNpc owner's, FUN_1417b8480), then m_fElapsed += dt reaches the duration and the PC goes to Idle.</summary>
    void SpawnMove(float dt)
    {
        if (spawnWait > 0) { spawnWait -= dt; if (spawnWait > 0) return; }
        if (MathF.Abs(spawnElapsed) < 1e-6f) HideReason?.Invoke(HideReasonSpawn, false);
        spawnElapsed += dt;
        if (spawnElapsed >= 0) ChangeState(StateIdle);
    }

    /// <summary>Unk_Random(int nSeed) (@0x140768210, questmasktable.cpp:400-407) and its first FUN_1407684c0
    /// (:451-460): three steps of the LCG x * 0x343fd + 0x269ec3 as the state (each or'ed with 0x100000, 0x1000, 0x10),
    /// then one step of the three-part xorshift. The same generator as the drop motion's (Ms2.Formats has it; Ms2.Net does
    /// not reference it).</summary>
    static uint SeededNext(int seed)
    {
        uint a = unchecked((uint)seed); seed = unchecked(seed * 0x343fd + 0x269ec3);
        uint b = unchecked((uint)seed); seed = unchecked(seed * 0x343fd + 0x269ec3);
        uint c = unchecked((uint)seed);
        uint s1 = a | 0x100000, s2 = b | 0x1000, s3 = c | 0x10;
        s1 = (s1 & 0xfffffffe) << 12 ^ (s1 << 13 ^ s1) >> 19;
        s2 = (s2 & 0xfffffff8) << 4 ^ (s2 << 2 ^ s2) >> 25;
        s3 = (s3 & 0xfffffff0) << 17 ^ (s3 << 3 ^ s3) >> 11;
        return s1 ^ s2 ^ s3;
    }

    /// <summary>StateWaitingSelect::vfunc_2 (@0x1417feae0, statewaitingselect.cpp:63-163; FUN_1417b8370 is the owner as
    /// a PC). 0x4d: SetEmotion(0), "Equip_Change_Idle_A", the rest face (FUN_14166f8f0(0, 1)). A pose (0x4c, 0x4e..0x53)
    /// other than the current sub: SetEmotion(0), its "Equip_Change_*_A" (played again when it is the playing one, the
    /// FUN_14166dc50 compare; PlayPartChangeAnimation for the hair). 0x55: SetEmotion(1), UpdateWeaponAction,
    /// PlayAnimationById(BATTLE_IDLE). 0x54 (statewaitingselect.cpp:109-126): SetEmotion(1) here; its normal attack record
    /// (CSkillRecord of the weapon's m_nNormalAttack, vfunc_102) cannot reach another player: the only caller that sets 0x54
    /// is UICharacterCreateDialog::vfunc_26 (@0x1418e3280, uicameraeditdialog.cpp:1500-1517), on the character-create
    /// preview of the select scene (CSceneStateMulti), before any field, so no state record carries it. The other
    /// FUN_14166cc40 callers with a variable sub set the fishing subs (fishingmanager.cpp:1243), the instrument subs in
    /// state 0x2f only (instrumentmanager.cpp:551-558) or an AvatarPC's (uiavatarbase.cpp:1369).</summary>
    void WaitingSelectSub(int n)
    {
        string pose = n switch
        {
            SubEquipCap => "Equip_Change_Cap_A",
            0x4e => "Equip_Change_Body_A",
            0x4f => "Equip_Change_Head_A",
            0x50 => "Equip_Change_Hair_A",
            0x51 => "Equip_Change_Glove_A",
            0x52 => "Equip_Change_Mantle_A",
            SubEquipShoes => "Equip_Change_Shoes_A",
            _ => null,
        };
        if (n == SubEquipIdle)
        {
            subs[StateWaitingSelect] = n;
            SetEmotion?.Invoke(0);
            pc.PlayNamed("Equip_Change_Idle_A", 1f);
            pc.RestFace();
        }
        else if (pose != null)
        {
            if (subs[StateWaitingSelect] == n) return;
            subs[StateWaitingSelect] = n;
            SetEmotion?.Invoke(0);
            if (pc.IsNamed(pose)) pc.StopAnimation();   // bRestart: the playing pose plays from its start
            pc.PlayNamed(pose, 1f);
        }
        else if (n == SubEquipWeapon || n == SubEquipAttack)
        {
            subs[StateWaitingSelect] = n;
            SetEmotion?.Invoke(1);
            if (n == SubEquipWeapon) pc.PlayAction(ActBattleIdle, 1f, false);
        }
    }

    /// <summary>The end of a sequence played by name (outside the action table and the cast): StateTransform::EndOfSequence
    /// (@0x1417fe670, statetransform.cpp:78-86) stops its effect (FUN_1411a6060) and goes to Idle;
    /// StatePvPWinLose::EndOfSequence (@0x1412826f0, statepvpwinlose.cpp:64-70) goes to Idle when the sequence is one of
    /// MODEPVP_WIN's or MODEPVP_DEAD's (FUN_14166de90); StateIdle's is <see cref="IdleEndOfSequence"/>.</summary>
    public void NamedSequenceEnded()
    {
        if (Cur == StateIdle)
        {
            IdleEndOfSequence();
            return;
        }
        // StateWaitingSelect::EndOfSequence (@0x1417ff470, statewaitingselect.cpp:191-208): a pose's end (0x4c, 0x4e..0x53)
        // goes back to the idle pose
        if (Cur == StateWaitingSelect)
        {
            int n = subs[StateWaitingSelect];
            if (n == SubEquipCap || n > SubEquipIdle && n <= SubEquipShoes) WaitingSelectSub(SubEquipIdle);
            return;
        }
        if (Cur == StateWeddingEmotion)
        {
            WeddingEndOfSequence();
            return;
        }
        if (Cur == StateTriggerEmotion)
        {
            ChangeState(StateIdle);
            return;
        }
        if (Cur == StateNurturing)
        {
            // StateNurturing::EndOfSequence (@0x140ac12c0, statenurturing.cpp:301-308): the action's sequence again
            if (NurturingAnimation?.Invoke(subs[StateNurturing]) is not { Length: > 0 } nurture) return;
            if (pc.IsNamed(nurture)) pc.StopAnimation();
            pc.PlayNamed(nurture, 1f);
            return;
        }
        if (Cur == StatePvpWinLose)
        {
            if (pc.SequenceOfAction(ActModePvpWin) || pc.SequenceOfAction(ActModePvpDead)) ChangeState(StateIdle);
            return;
        }
        if (Cur == StateHomemade)
        {
            // StateHomemade::EndOfSequence (@0x140ca4d50, statehomemade.cpp:268-280; GMS2 @0x1406b9370): for any sub
            // other than harvest (0x8f) — including breed ends (0x90/0x91) and the Auto-Gathering Badge wait (0x92) —
            // HasCubeInReach(0) (@0x140ca4fd0, :318-346) checks State::FUN_1417b84b0() (@0x1417b84b0, state.cpp:824-832),
            // which dynamic_casts m_pOwner to MyPC and is always null on another PC, so another PC always goes to Idle.
            // A remote PC wearing the badge instead drives sub 0x92 via its sync records (vfunc_4 plays "Breed_Idle_A").
            if (subs[StateHomemade] != SubHomemadeHarvest) ChangeState(StateIdle);
            return;
        }
        if (Cur != StateTransform) return;
        if (transformEffect != 0 && ReferenceEquals(transformEffectScope, StateEffectScope?.Invoke())) StopEffect?.Invoke(transformEffect);
        transformEffect = 0;
        transformEffectScope = null;
        ChangeState(StateIdle);
    }

    /// <summary>
    /// StateInteraction::vfunc_4 (@0x1417d0e70, stateinteractdata.cpp:244-319) on another PC: a record always carries a
    /// StateInteractData (vfunc_27), so the row is the record's m_nObjectId. 0x8a: CreateReactionEffect and everything after
    /// FUN_1417d25e0 are MyPC's (FUN_1417b84b0); FUN_1417d25e0 (@0x1417d25e0, :518-541) plays the data's m_strAnim, else with
    /// the row a random ReactAnis name (kept as m_strAnim; an empty pick plays nothing), else "Object_React_A". 0x8b / 0x8c:
    /// the row's SuccessAni / FailAni when not empty.
    /// </summary>
    void InteractEnter(int sub)
    {
        InteractAnim = "";
        if (sub == SubInteractReact)
        {
            if (pendingInteractAnim.Length > 0) InteractAnim = pendingInteractAnim;
            else
            {
                string pick = InteractAnimation?.Invoke(pendingInteractRow, sub);
                if (pick == null) { pc.PlayNamed("Object_React_A", 1f); return; }
                InteractAnim = pick;
            }
            if (InteractAnim.Length > 0) pc.PlayNamed(InteractAnim, 1f);
            return;
        }
        if (sub is SubInteractSuccess or SubInteractFail && InteractAnimation?.Invoke(pendingInteractRow, sub) is { Length: > 0 } result)
            pc.PlayNamed(result, 1f);
    }

    /// <summary>StateHomemade::GetActionAnimation (@0x140ca4e50, statehomemade.cpp:296-305).</summary>
    public static string HomemadeAnimation(int sub) => sub switch
    {
        SubHomemadeHarvest => "Object_React_C",
        SubHomemadeEndA => "Breed_End_A",
        SubHomemadeEndB => "Breed_End_B",
        _ => "Breed_Idle_A",
    };

    /// <summary>
    /// StateHomeConvenient::vfunc_4 (@0x140ddd120, statehomeconvenient.cpp:242-273) on another PC: a record always carries the
    /// data (vfunc_27, :349), so sub 0x88 plays GetAnimation for the call's GetDuration plus the 100 ms any PC (FUN_1417b8370)
    /// adds, and a held item goes with the cube request; the bar is MyPC's (FUN_1417b8560).
    /// </summary>
    void HomeConvenientEnter()
    {
        pc.AnimSpeed = 1f;                                    // State::vfunc_4 -> State::vfunc_10
        homeKind = pendingHomeKind;
        subs[StateHomeConvenient] = SubHomeCall;
        pc.PlayNamed(HomeConvenientAnimation?.Invoke(homeKind) ?? "Object_React_A", 1f);
        homeElapsed = 0;
        homeEnd = (HomeConvenientDuration?.Invoke(homeKind) ?? 1000) + 100;
        HeldItemDropped?.Invoke();
    }

    /// <summary>
    /// StateHomeConvenient::vfunc_3 (@0x140ddd4c0, statehomeconvenient.cpp:305-322): vfunc_68 with a zero move, then at the end
    /// sub 0x88 runs Finish (@0x140ddd950, :187-232: PlayAnimationById(0); the bank request, the doctor's talk and the bar are
    /// MyPC's; SetSub(0x89) for kinds 1-3 adds no time), and any other sub vfunc_7(1): the body shown and Idle.
    /// </summary>
    void HomeConvenientMove(float dt)
    {
        MoveBy(Vector3.Zero, dt);
        homeElapsed += (int)(dt * 1000.0f);
        if (homeElapsed < homeEnd) return;
        if (subs[StateHomeConvenient] == SubHomeCall)
        {
            // Finish sets 0x89 for kinds 1-3 only; another kind runs Finish again each frame, its idle already playing
            if (!pc.IsAction(ActIdle)) pc.PlayAction(ActIdle, 1f, false);
            if (homeKind is 1 or 2 or 3) subs[StateHomeConvenient] = SubHomeDone;
            return;
        }
        BodyShown?.Invoke(true);
        ChangeState(StateIdle);
    }

    /// <summary>
    /// StateWeddingEmotion::vfunc_4 (@0x140ac67e0, stateweddingemotiondata.cpp:116-151): the record's data, the start
    /// (m_n50), then with the table the row's first animation, else the record's own, at FUN_1416713c0's rate without a
    /// restart; no row, an empty row or no animation goes to Idle. The held item's cube request (SendRequestCube) is
    /// MyPC's (FUN_1417b84b0). vfunc_3 is State's (no move) and vfunc_5 State's.
    /// </summary>
    void WeddingEnter()
    {
        pc.AnimSpeed = 1f;                                    // State::vfunc_4 -> State::vfunc_10 (stateweddingemotiondata.cpp:118)
        wedding = pendingWedding;
        weddingRecordAnim = pendingWeddingAnim;
        weddingStart = bodyTime;
        weddingNames = null;
        if (wedding.UseTable)
        {
            weddingNames = WeddingEmotionNames?.Invoke(wedding.Code);
            if (weddingNames is { Count: > 0 })
            {
                weddingIndex = 0;
                WeddingAnim = weddingNames[0];
                pc.PlayNamed(WeddingAnim, pc.AnimSpeed);
                return;
            }
        }
        else if (weddingRecordAnim.Length != 0)
        {
            WeddingAnim = weddingRecordAnim;
            pc.PlayNamed(WeddingAnim, pc.AnimSpeed);
            return;
        }
        ChangeState(StateIdle);
    }

    /// <summary>
    /// StateWeddingEmotion::EndOfSequence (@0x140ac6d10, stateweddingemotiondata.cpp:192-228): a loop past its duration
    /// goes to Idle; with the table the row's next animation from its start at rate 1, Idle after the last one unless it
    /// loops (no row: Idle); without it a loop plays the record's animation again from its start, else Idle.
    /// </summary>
    void WeddingEndOfSequence()
    {
        if (wedding.Loop && weddingStart + wedding.DurationMs / 1000.0 < bodyTime)
        {
            ChangeState(StateIdle);
            return;
        }
        if (wedding.UseTable)
        {
            if (weddingNames is not { Count: > 0 })
            {
                ChangeState(StateIdle);
                return;
            }
            int next = (weddingIndex + 1) % weddingNames.Count;
            if (!wedding.Loop && next <= weddingIndex)
            {
                ChangeState(StateIdle);
                return;
            }
            weddingIndex = next;
            WeddingRestart(weddingNames[next]);
            return;
        }
        if (wedding.Loop)
        {
            WeddingRestart(weddingRecordAnim);
            return;
        }
        ChangeState(StateIdle);
    }

    /// <summary>
    /// StateTriggerFollowNpc::vfunc_3 (@0x1417c4c90, stateemotionidle.cpp:521-562): with the npc gone, StateIdle; else the PC
    /// stands at the npc's position (vfunc_19), takes its rotation at once (SetRotationAndTargetYaw), and when the npc's
    /// sequence key is set and differs from the last one plays Jump_Down_A for the jump keys (-2, -3), else the actor's own
    /// sequence of that key, by name at rate 1 without a restart (PlayAnimation(name, 1, false, false)). No vfunc_68 runs.
    /// </summary>
    void FollowNpcMove()
    {
        if (FollowNpcPose?.Invoke(followNpc) is not { } npc)
        {
            ChangeState(StateIdle);
            return;
        }
        pc.Position = npc.Pos;
        Turn(TargetYaw = npc.RotZ);
        short key = npc.AnimKey;
        if (key == 0 || key == followAnim) return;
        followAnim = key;
        string name = key is -2 or -3 ? "Jump_Down_A" : FollowSequenceName?.Invoke(key);
        if (!string.IsNullOrEmpty(name)) pc.PlayNamed(name, 1f);
    }

    /// <summary>PlayAnimation(name, 1, true, ...): the sequence from its start even when it is playing.</summary>
    void WeddingRestart(string name)
    {
        WeddingAnim = name;
        if (pc.IsNamed(name)) pc.StopAnimation();
        pc.PlayNamed(name, 1f);
    }

    /// <summary>FUN_1411a6060(m_n44): the talk's kept effect stops, in the field it was kept in.</summary>
    void StopTalkEffect()
    {
        if (talkEffect != 0 && ReferenceEquals(talkEffectScope, StateEffectScope?.Invoke())) StopEffect?.Invoke(talkEffect);
        talkEffect = 0;
        talkEffectScope = null;
    }

    /// <summary>NiActorManager's end of sequence (PCBase -> CStateManager::OnEndOfSequence -> the state's EndOfSequence).</summary>
    public void SequenceEnded(int action)
    {
        // StateDash::EndOfSequence (@0x1417c0400, state.cpp:1891-1896): the end of JUMP_DASH_LAND goes to StateIdle
        if (Cur == StateDash && action == ActJumpDashLand) ChangeState(StateIdle);
        // StateRevival::EndOfSequence (@0x1417c3350, statedead.cpp:332-337): REVIVAL's end goes to StateIdle
        if (Cur == StateRevival && action == ActRevival) ChangeState(StateIdle);
        if (Cur == StateRope) RopeEndOfSequence(action);
        if (Cur == StateLadder) LadderEndOfSequence(action);
        if (Cur == StateClimb) ClimbEndOfSequence(action);
        // StateTriggerEmotion::EndOfSequence (@0x1417c47d0, stateemotionidle.cpp:431-461): mode 0 steps past the record's
        // empty list, so the end of the sequence that was playing goes to StateIdle
        if (Cur == StateTriggerEmotion) ChangeState(StateIdle);
        if (Cur == StateLand && action is ActJumpLand or ActCraftJumpLand) ChangeState(StateIdle);   // stateland.cpp:165-186
        // StateFallDamage::EndOfSequence (@0x1417c8150, statefalldamage.cpp:105-110): FALL_DAMAGE's end goes to StateIdle; a
        // set sequence played with the weapons held is not one of the action's names under vfunc_60's prefix
        // (FUN_14166de90), so then the PC stays until a record moves it
        if (Cur == StateFallDamage && action == ActFallDamage && !pc.PlayingSetSequence) ChangeState(StateIdle);
        if (Cur == StateIdle) IdleEndOfSequence();
    }

    /// <summary>
    /// StateJump::vfunc_4 (statejump.cpp:95-130): the sub (0x21 when none, a random variant of 0x25), the move direction,
    /// the speed it restores on exit, whether there was a direction (FUN_1416749c0), then StopJump and StartJump.
    /// </summary>
    void JumpEnter()
    {
        int sub = subs[StateJump];
        if (sub == 0) sub = 0x21;
        else if (sub == 0x25)
        {
            jumpToggle = (jumpToggle + 1) % 2;
            sub = rng.Next(2) != 0 ? JumpSubs[2 + jumpToggle] : JumpSubs[jumpToggle];
        }
        subs[StateJump] = sub;
        jumpDir = MoveDirection();
        jumpFirstSteer = 1;
        jumpSavedSpeed = Speed;
        jumpHadInput = MoveInput != Vector2.Zero;
        pc.StopJump();
        pc.StartJump(pc.JumpHeight, jumpDir, EffectiveSpeed);
    }

    /// <summary>
    /// StateJump::vfunc_3 (statejump.cpp:175-214): while the controller jumps, a first direction after a jump from standing
    /// sets the speed to 1 m/s; the air velocity is the direction times the speed and the scale; once the jump has ended
    /// the PC lands. The jump-to target branch (statejump.cpp:182-191: steer toward FUN_14166dbb0's m_pos920 when it is not
    /// zero) never runs: m_pos920 is ZERO from the PCBase constructor (pcbase.cpp:786) and its only setter,
    /// PCBase::FUN_14166d9d0 (@0x14166d9d0, pcbase.cpp:1455-1458), has no call or pointer in the exe (a rel32 call/jmp and
    /// absolute-address scan of .text finds none; the getter's two calls are this vfunc_3's).
    /// </summary>
    void JumpMove(float dt)
    {
        if (!pc.Jumping) { ChangeState(StateLand); return; }
        var world = MoveDirection();
        if (!jumpHadInput && jumpFirstSteer != 0 && world != Vector3.Zero)
        {
            jumpDir = world;
            jumpFirstSteer = 0;
            Speed = 100f;                            // FUN_141671960(1.0f)
        }
        else if (world != Vector3.Zero) jumpDir = world;
        pc.SetVelocity(jumpDir * EffectiveSpeed * pc.AirSpeedScale);
        MoveBy(Vector3.Zero, dt);
    }

    /// <summary>
    /// StateJump::vfunc_9 (statejump.cpp:273-341): on the ground it lands; past sqrt(12 / |g|) s plus the apex time of
    /// falling the fall sequence; else rising the jump up (the special one for subs 0x22 / 0x24 when the body has it) and
    /// coming down the jump down; carrying a model in cube mode the craft jump up (0x3a) and down (0x3b) (statejump.cpp:
    /// 292-299). Sub 0x27, the stunt jump, plays STUNT_JUMP_UP (0x46) rising and STUNT_JUMP_DOWN (0x47) coming down
    /// (statejump.cpp:310-336); vfunc_4 / vfunc_8 (:99-102, :223-224) set it from FUN_141676b70, the run flag that
    /// Ridee::UpdateRunEffects (@0x141705b60, ridee.cpp:717-779) raises while the ridee's run key is held, so it comes in
    /// the record of a mounted player, whose mount's action table (Ridee::vfunc_123 falls back to PCBase's, ridee.cpp:614-627)
    /// names the two.
    /// </summary>
    void JumpFrame()
    {
        int limit = Ms(MathF.Sqrt(12f / MathF.Abs(pc.Gravity / 100f))) + Ms(pc.JumpApexTime);
        if (pc.OnGround) { ChangeState(StateLand); return; }
        if (limit <= pc.FallTimeMs) { pc.PlayAction(ActJumpFall, pc.AnimSpeed, false); return; }
        int sub = subs[StateJump];
        if (sub is not (0x21 or 0x22 or 0x23 or 0x24 or 0x27)) return;
        bool special = sub is 0x22 or 0x24, stunt = sub == 0x27;
        int anim = pc.CarriesGuide2 ? (pc.Rising ? ActCraftJumpUp : ActCraftJumpDown) : pc.Rising
            ? (special && pc.HasAction(ActSpecialJumpUp) ? ActSpecialJumpUp : stunt ? ActStuntJumpUp : ActJumpUp)
            : (special && pc.HasAction(ActSpecialJumpDown) ? ActSpecialJumpDown : stunt ? ActStuntJumpDown : ActJumpDown);
        if (!pc.IsAction(anim)) pc.PlayAction(anim, 1f, false);
    }

    /// <summary>FUN_14028d260: seconds to whole milliseconds (truncated).</summary>
    static int Ms(float s) => (int)(s * 1000f);

    // ---- StateGlide (0x1e) ------------------------------------------------------------------------------------------

    /// <summary>
    /// StateGlide::vfunc_4 (@0x1417c8a60, stateglide.cpp:109-155). StateMoveSkill::vfunc_4 (statemanager.cpp:670-676):
    /// State::vfunc_4, then without vfunc_38's rows (<see cref="IRemoteGlide.Load"/>) FUN_1417df370 enters the fallback
    /// StateFall (5); StateGlide then finds no row and enters StateIdle. With the rows: the clock and start height from the
    /// stand cell, StopJump, the idle effect kept on the PC, the name tag and hp bar offsets, AniIdle at the anim rate
    /// (FUN_1416713c0). The MyPC block (the capsule overlap, SendRequestCube, the push reset, :134-139) is the own PC's.
    /// vfunc_47(false) (GameObject::vfunc_47 @0x14123db10, gameobject.cpp:968-973) switches the body's mesh update gate off
    /// (CMeshUpdateGate, unit_14176f2a0: FUN_14176f680 puts the entity back in the per-frame scene graph update, and
    /// vfunc_55 / vfunc_56 stop throttling it to the client constant's update rate while m_bUnk138 is 0); MyPC::vfunc_47
    /// only clears m_bUnk138, as the own PC is never throttled. A remote body here is updated every frame and has no
    /// such gate, which is the state the glide asks for, so there is nothing to port.
    /// </summary>
    void GlideEnter()
    {
        pc.AnimSpeed = 1f;                                // State::vfunc_4 -> State::vfunc_10
        glideAnim = 99;
        if (Glide == null || !Glide.Load(pendingGlideSkill, pendingGlideLevel, pendingGlideId))
        {
            ChangeState(StateFall);                       // StateMoveSkill::FUN_1417df370: vfunc_59(m_nFallbackState 5)
            ChangeState(StateIdle);                       // m_spRow == 0: vfunc_59(1) (stateglide.cpp:112-116)
            return;
        }
        Glide.Start(StandCell, Prev == StateGlide, pc.Position.Z);
        pc.StopJump();
        glideEffect = GlideEffect?.Invoke(Glide.EffectIdle) ?? 0;
        glideEffectScope = glideEffect != 0 ? StateEffectScope?.Invoke() : null;
        Emotion?.Offsets(Glide.NameTagOffset, Glide.HpBarOffset);   // FUN_141670330 / FUN_141670360
        pc.PlaySequence(Glide.AniIdle, pc.AnimSpeed);
    }

    /// <summary>
    /// StateGlide::vfunc_3 (@0x1417c8f60, stateglide.cpp:158-185): the hit report cleared, UpdateGlide (:304-311: the speed
    /// set to the row's horizontal velocity, SetKVelocity of the horizontal move, vfunc_68 of the frame's move with
    /// bNoVelocity and group 0x10 left out); then with onGroundDisable the ground under the feet (FUN_141671a30, or
    /// GetGroundDistance within 200 under 100) lands, and a landing or the no-fly buff (FUN_140970a00) enters StateIdle.
    /// The vertical velocity takes the PC's FUN_141662930(0x73) bonus and the class 0x6200044 (AvatarPC) no-land test is
    /// never met by another PC (see Ms2.Ui's RemoteGlide).
    /// </summary>
    void GlideMove(float dt)
    {
        pc.ClearHits();
        if (Glide == null || Glide.RowId == 0) return;
        var move = Glide.Step(dt, MoveDirection(), pc.Position.Z, out var vel);
        Speed = Glide.HorizontalVelocity * 100f;      // FUN_141671960(GetHorizontalVelocity())
        pc.SetVelocity(vel * 100f);
        MoveBy(move, dt, 0x10, noVelocity: true);
        bool land = Glide.OnGroundDisable
            && (pc.OnGround || GroundDistance?.Invoke(200f) is float d && d < 100f);
        if (GlideNoFly?.Invoke() == true || land) ChangeState(StateIdle);
    }

    /// <summary>
    /// StateGlide::vfunc_9 (@0x1417c9360, stateglide.cpp:229-265): when the sub (m_n10, the record's 99 idle / 100 run; the
    /// own PC's vfunc_8 sets it) differs from the one shown, the kept effect (if any) is swapped for the row's run or idle
    /// effect and the run or idle sequence plays.
    /// </summary>
    void GlideFrame()
    {
        int want = subs[StateGlide];
        if (glideAnim == want || Glide == null || Glide.RowId == 0) return;
        bool run = glideAnim == 99;
        if (glideEffect != 0)
        {
            StopGlideEffect();
            glideEffect = GlideEffect?.Invoke(run ? Glide.EffectRun : Glide.EffectIdle) ?? 0;
            glideEffectScope = glideEffect != 0 ? StateEffectScope?.Invoke() : null;
        }
        pc.PlaySequence(run ? Glide.AniRun : Glide.AniIdle, pc.AnimSpeed);
        glideAnim = want;
    }

    /// <summary>
    /// StateGlide::vfunc_5 (@0x1417c9110, stateglide.cpp:188-207): StateMoveSkill::vfunc_5 (the speed back to the run
    /// speed), StopJump, the offsets 0, the kept effect stopped (FUN_1411a6060), the row cleared, the rest face
    /// (FUN_14166f8f0(0, 1)). The MyPC FUN_141676060 is the own PC's. vfunc_47(true) lets the mesh update gate throttle the
    /// body again (see <see cref="GlideEnter"/>); the remote body has no gate, so it stays updated every frame.
    /// </summary>
    void GlideExit()
    {
        Speed = pc.RunSpeed;
        pc.StopJump();
        Emotion?.Offsets(0, 0);
        StopGlideEffect();
        glideAnim = 99;
        Glide?.Clear();
        Emotion?.FaceRest();
    }

    void StopGlideEffect()
    {
        if (glideEffect != 0 && ReferenceEquals(glideEffectScope, StateEffectScope?.Invoke())) StopEffect?.Invoke(glideEffect);
        glideEffect = 0;
        glideEffectScope = null;
    }

    /// <summary>The kept glide effect's id now, 0 for none (tests).</summary>
    public int GlideEffectId => glideEffect;

    // ---- direction and turn ----------------------------------------------------------------------------------------

    /// <summary>
    /// PCBase::CalcMoveDirection(m_pos98) (@0x141674a10, pcbase.cpp:2828-2840) with the axes of PCBase::vfunc_67
    /// (@0x14166cf40, pcbase.cpp:1310-1340): camera mode 0xe takes the body's facing; else column 0 of
    /// FromEulerAnglesXYZ(the sender's camera rotation), flattened (components under 0.001 dropped) and unit length; the
    /// second axis is -(first x Z); the result is y times the first plus x times the second, unit length.
    /// Camera mode 0x11 (the home camera) with the viewer's camera up axis exactly UNIT_Y (CameraMgr FUN_140af0210, camera.cpp:1449-1455,
    /// the m_d4 that UgcHomeOptionData::ApplyCamera sets, ugchomebgdata.cpp:166-172) fixes the axes to (0, 1, 0) and (-1, 0, 0)
    /// (pcbase.cpp:1335-1339): <see cref="CameraUpIsY"/>.
    /// </summary>
    public Vector3 MoveDirection() => MoveDirection(MoveInput);

    /// <summary>The same for another input with this PC's axes: its construction guide's (CConstructionGuideObject::vfunc_67
    /// @0x1410a3a60, cubecraft_1.cpp:848-862, asks the owner's vfunc_67).</summary>
    public Vector3 MoveDirection(Vector2 input)
    {
        if (input == Vector2.Zero) return Vector3.Zero;
        Vector3 a;
        if (CameraMode == 0xe)
        {
            // -UNIT_Y * MakeZRotation(z): the row vector times Gamebryo's (transposed) rotation, (sin z, -cos z, 0)
            float z = pc.RotationZ * 3.1415927f / 180f;
            a = new Vector3(MathF.Sin(z), -MathF.Cos(z), 0);
        }
        else
        {
            a = CameraForward(CameraEuler);
        }
        var b = -Vector3.Cross(a, Vector3.UnitZ);
        if (CameraMode == 0x11 && CameraUpIsY?.Invoke() == true)
        {
            a = new Vector3(0, 1, 0);
            b = new Vector3(-1, 0, 0);
        }
        return Unit(input.Y * a + input.X * b);
    }

    /// <summary>PCBase::vfunc_67's general branch (pcbase.cpp:1310-1334) for a camera euler in degrees: the forward axis on the
    /// ground, column 0 of MakeXRotation(x) * MakeYRotation(y) * MakeZRotation(z) (Gamebryo's transposed rotations).</summary>
    static Vector3 CameraForward(Vector3 euler)
    {
        const float r = 3.1415927f / 180f;
        float cx = MathF.Cos(euler.X * r), sx = MathF.Sin(euler.X * r);
        float cy = MathF.Cos(euler.Y * r), sy = MathF.Sin(euler.Y * r);
        float cz = MathF.Cos(euler.Z * r), sz = MathF.Sin(euler.Z * r);
        var a = new Vector3(cy * cz, sx * sy * cz - cx * sz, 0);
        if (MathF.Abs(a.X) < 0.001f) a.X = 0;
        if (MathF.Abs(a.Y) < 0.001f) a.Y = 0;
        return Unit(a);
    }

    /// <summary>The same function for a PCBase that keeps its own camera euler and no camera mode of its own (a skill magic
    /// guide, cubecraft_1.cpp:356-380): the unit world direction of a move input, zero for none.</summary>
    public static Vector3 MoveDirection(Vector2 input, Vector3 cameraEuler)
    {
        if (input == Vector2.Zero) return Vector3.Zero;
        var a = CameraForward(cameraEuler);
        return Unit(input.Y * a + input.X * -Vector3.Cross(a, Vector3.UnitZ));
    }

    /// <summary>
    /// The viewer's CameraMgr camera up axis is exactly UNIT_Y (FUN_140af0210, camera.cpp:1449-1455): m_d4 is ZERO from the constructor
    /// (camera.cpp:753) and only UgcHomeOptionData::ApplyCamera writes it, with the home camera row's up axis (ugchomebgdata.cpp:166-172).
    /// It is the local camera's, not the sender's; null = never applied.
    /// </summary>
    public Func<bool> CameraUpIsY;

    static Vector3 Unit(Vector3 v)
    {
        float l = v.Length();
        return l > 1e-6f ? v / l : Vector3.Zero;    // efd::Point3::Unitize leaves a zero vector at zero
    }

    /// <summary>
    /// PCBase::TurnTowardTargetYaw (@0x14166d630, pcbase.cpp:1390-1414): the body turns toward the target yaw at the turn
    /// speed, the short way, and stops on it. NormalizeDegrees (@0x140291b70, commonutil.cpp:1518-1525) cuts m_f934 to
    /// whole degrees in place (:1395), so the turn ends on the whole degree (<see cref="WholeDegrees"/>): a fractional
    /// target only stays when the facing already equals it (the early return, :1393, as SetRotationAndTargetYaw leaves it).
    /// FUN_140291bc0 (:1412) also cuts each frame's facing to whole degrees; that cut is left out on purpose. At
    /// 60 fps and the turn speeds here a frame's step is several degrees and the cut changes the facing by less than a
    /// degree on the way. At a high frame rate a step under one degree is cut back to the facing it started from on the
    /// increasing side, so the turn stops short of its target. The end facing is the same either way.
    /// </summary>
    void TurnTowardTargetYaw(float dt)
    {
        float z = pc.RotationZ;
        if (z == TargetYaw) return;
        float target = WholeDegrees(TargetYaw);
        TargetYaw = target;
        float step = pc.TurnSpeed * dt;
        if (z < target)
        {
            if (target - z > 180f) z -= step; else z += step;
            if (z > target) z = target;
        }
        else if (z > target)
        {
            if (z - target > 180f) z += step; else z -= step;
            if (z < target) z = target;
        }
        Turn(Normalize(z));
    }

    /// <summary>Into [0, 360), keeping the fraction (the turn's frame facing, <see cref="TurnTowardTargetYaw"/>).</summary>
    static float Normalize(float d)
    {
        while (d < 0f) d += 360f;
        while (d >= 360f) d -= 360f;
        return d;
    }
}
