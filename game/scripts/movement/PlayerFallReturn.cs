using System;
using Godot;
using Ms2Godot.Movement;

namespace Ms2Godot;

/// <summary>
/// Falling out of the field. The client has no floor of its own: the world box (MoveStep) walls the sides and the top, and
/// MyPC::FUN_141524a80 (@0x141524a80, mypc.cpp:2286-2370) only forces one state sync once the feet go below the box floor.
/// The return is the server's answer to the state syncs. Offline this file stands in for that server with the restored-
/// client reference (Maple2 fork kms2525): FieldPlayer.OnStateSync keeps the last "ground" position and
/// FieldManager.EnsurePlayerPosition sends the player back there when a sync lies outside the map's bounding prism.
/// </summary>
public partial class Player
{
    /// <summary>
    /// The server's bounding prism (kms2525 MapEntityStorage.cs:105-113): the box spanned by the first two MS2Bounding
    /// entities' x/y, from the lower z up by the z distance. Without two of them it is LargeBoundingBox, +-127 cubes on
    /// every axis (MapEntityStorage.cs:13-17). Field units and axes (Z up).
    /// </summary>
    public Vector3 PrismMin = new(-PrismLimit, -PrismLimit, -PrismLimit), PrismMax = new(PrismLimit, PrismLimit, PrismLimit);
    public const float PrismLimit = sbyte.MaxValue * 150f;

    /// <summary>
    /// The server's position test for a return (kms2525 FieldManager.ValidPosition): the field's navmesh has a polygon near
    /// the point (field units). Null or false = no polygon, and the return is not sent.
    /// </summary>
    public Func<Vector3, bool> ValidPosition;

    /// <summary>
    /// CTrafficOptimizer::GetTrafficLimit (@0x14087d2f0, trafficoptimizer.cpp:33-63): the ms a state record waits before
    /// it is sent. The parts come from the TrafficOptimizer game event (GameEventTrafficOptimizerCli::OnStart,
    /// gameeventcli.cpp:674-679), which is server data; without it every part is 0 and the limit is MIN_TRAFFIC, 100.
    /// Set each sync step from <see cref="Ms2.Ui.TrafficOptimizerEvents"/> while a live session runs.
    /// </summary>
    public int TrafficLimitMs = 100;

    /// <summary>
    /// GMS2 client: a walk makes a record when the current one is TrafficLimitMs old, not on every frame. Recorded walking, KMS2 client: a record every
    /// frame (median gap 0 ms, record time 8 ms, 108851 packets); recorded GMS2 client: an unchanged walk record goes out at about 100 ms (TrafficLimit),
    /// while direction, yaw and state changes go at once (100929 walk packets).
    /// Records of a few ms make the receivers' queue (RemotePcStates.Push keeps 100 ms) play each for one frame, and the server's relay jumps.
    /// </summary>
    public bool WalkRecordByAge;

    /// <summary>GMS2 client: StatePlayInstrumentData carries the instrument id, written with "%d" into the record's string (bit 3),
    /// not the KMS item id in m_n64 (GMS2 x64 vfunc_1 @0x1407555f0, <see cref="Ms2.Net.Replay.SyncRecord.InstrumentId"/>).</summary>
    public bool Gms2InstrumentRecord;

    /// <summary>The server processed a state sync: the synced position and whether it carried a cube (SyncNumber).</summary>
    public event Action<Vector3, bool> ServerSynced;

    /// <summary>
    /// A synced position lay outside the prism: the return's target (Align(LastGroundPosition) + 150) and whether the
    /// server sent it (ValidPosition passed). The warp itself happens at the next physics frame.
    /// </summary>
    public event Action<Vector3, Vector3, bool> BoundsReturn;

    /// <summary>One StateSyncObject: the synced fields this model needs, its age and whether it went out.</summary>
    sealed class SyncRecord
    {
        public Vector3 Pos; public bool Marked; public MoveState State; public Vector3 Dir; public float Yaw, BodyYaw; public Vector3 CamEuler;
        public byte Sub; public int Tick;
        public byte CamMode;                         // m_n54: CameraMgr::GetModeType when the record is made (mypc.cpp:2331)
        public bool Skill;                           // made in the own cast's skill state (0x10, PlayerSkill)
        public int HoldId; public string HoldNode;   // StateHoldData::vfunc_1: m_n90 and m_str98
        public string MarkerName; public Vector3 MarkerOffset;   // m_str88 / m_pos78: the marker the feet stand by and the offset from it
        public int GrabId; public string GrabNode;   // StateDataGrabTarget::vfunc_1: m_n64 and m_str70; StateFishingData::vfunc_1: m_str70 = rod id
        public int MoveSkill, GlideId; public short MoveSkillLevel;   // StateSkillData::vfunc_1: m_n64 and m_n6c; StateGlideData::vfunc_1 adds m_n68
        public int Emotion;                          // StateEmotionData / StateEmotionIdleData::vfunc_1: m_n64
        public byte[] CoupleTail; public int CoupleAni;   // StateSyncObjectCoupleEmotion / RpsSyncTail / StateSyncObjectWeddingEmotion tail
        public bool WeddingUseTable; public uint WeddingCode;   // StateWeddingEmotion::vfunc_22: m_bB8 and m_nC0
        public string WeddingAnim;                        // StateWeddingEmotionData::vfunc_1: m_strAnim when !m_b18
        public string FurnitureKey;                       // StateUseFurnitureData::vfunc_1: m_str70 taken when queued (stateusefurnituredata.cpp:140-143)
        public string BannerAnim;                         // StateBannerData::vfunc_1 (@0x140b7ee80): m_str70 = banner id text
        public bool HasRps; public Ms2.Net.Packets.RpsSyncTail Rps;   // state 0x3c's fields as sent, for vfunc_22 without reading the tail back
        public long ObserverTarget;                  // StateObserverData::vfunc_1 (stateobserver.cpp:240-244): m_str70 as target id
        public bool HasDance; public Ms2.Net.Packets.CoupleDanceSyncTail Dance;   // state 0x45's fields as sent, for vfunc_22 without reading the tail back
        public double Made; public float Time; public bool Sent; public int Cell = int.MaxValue;
        public bool InQueue;              // in the queued list until the next Flush
        public bool Early;                // its early copy went out, or it needs none (SendEarly)
        public IdleStateRecord Idle;      // the session's state on the idle body when the record was made (Id 0: none)
    }

    /// <summary>A state the own move model keeps on the idle body while the session runs it: StateInteraction (0x19), StateCashCall
    /// (0x2a), StateHomeConvenient (0x36), StateTaxiCall (0x25) or one of <see cref="Ms2.Ui.OwnIdleRecord"/>. <see cref="Id"/> is the record's state, <see cref="Sub"/> its m_n10, <see cref="Data"/> and
    /// <see cref="Text"/> the record's m_n64 and m_str70 as the state data's vfunc_1 writes them (StateInteractData @0x1417d0cb0: the
    /// row and the animation; StateCashCallData @0x141022aa0 / StateHomeConvenientData @0x140ddcf90: the kind as text). Id 0: none.</summary>
    public struct IdleStateRecord
    {
        public byte Id, Sub;
        public int Data;
        public string Text;

        public static IdleStateRecord Of(in Ms2.Ui.OwnIdleRecord r) => new() { Id = r.Id, Sub = r.Sub, Data = r.Data, Text = r.Text };
    }

    /// <summary>The session's state on the idle body (<see cref="IdleStateRecord"/>), set every frame; read when a record is made,
    /// so its id counts as the record's state in the new-record test (spCur-&gt;m_nState != GetCurStateId(), mypc.cpp:2308).</summary>
    public IdleStateRecord IdleState;

    // a walking frame makes a record every drawn frame (StateVfunc22): records are reused, so the sync allocates nothing per frame
    readonly System.Collections.Generic.Stack<SyncRecord> freeRecords = new();
    readonly System.Collections.Generic.List<(Ms2.Net.Packets.StateSync, int)> liveOut = new();

    SyncRecord RentRecord()
    {
        var r = freeRecords.Count > 0 ? freeRecords.Pop() : new SyncRecord();
        r.Time = 0; r.Sent = false; r.InQueue = false; r.Early = false;
        return r;
    }

    int hitFallReturn = -1;               // the hit report's entity when it is a fall-return cube (FieldBuilder.FallReturnMeta), else -1
    bool fallMarked;                      // MyPC m_b15d6: the below-the-box-floor sync was forced
    bool syncPushed;                      // MyPC m_b15d5: a push moved the PC, the next state-sync record is forced
    bool ridePushed;                      // Ridee m_bDF8 (ridee.h:113): the mount's own move was pushed, its next record is forced
    SyncRecord current;                   // StatePcGuideObjectController m_spCurrent
    readonly System.Collections.Generic.List<SyncRecord> queued = new();   // m_records: the next packet's records
    double syncClock;
    Vector3 moveDir;                      // GameObject m_pos98: the move buffer's input (x +1 left, y +1 forward, z 0), not a world direction

    /// <summary>
    /// Unk_PCMove::GetMoveDirection (@0x141683290, unit_141682f80.cpp:313-383): x +1 / -1 and y +1 (forward) / -1, or the mouse
    /// move when no key is held. The receiver turns it by the sender's camera (PCBase::CalcMoveDirection, pcbase.cpp:2828-2840:
    /// y times vfunc_67's camera forward plus x times its side, side = -(forward x UP), so +x is left; vfunc_67 builds them from
    /// m_posBF4, pcbase.cpp:1310-1340). Our input has x to the right, so x flips. The input comes in already turned around by
    /// the reversed controls (bFlipped, AdditionalCliList FUN_140970a40, unit_141682f80.cpp:342-381: Player.Step through
    /// Ms2.Ui.ConfusionMove), and the gamepad stick is one of its sources (MoveInput.ReadPad).
    /// </summary>
    static Vector3 MoveInputDir(Vector2 input) => new(-input.X, input.Y, 0f);
    Vector3 lastGround;                   // kms2525 FieldPlayer.LastGroundPosition: default (0, 0, 0) until a marked sync
    Vector3? portal;                      // the server's MoveByPortal, delivered at the next frame like a packet
    float portalRot;                      // its rotation z (degrees)

    /// <summary>Live mode (opt-in, Ms2.Net session): the records and state changes go out as real packets and the kms2525 emulation
    /// (ServerStateSync) stays off; the server's MoveByPortal and SyncNumber arrive through ServerMoveByPortal / OnSyncNumber.</summary>
    public bool Live;
    /// <summary>The queued records of one StateLocalController::vfunc_0 packet, in order (live only).</summary>
    public event Action<System.Collections.Generic.List<(Ms2.Net.Packets.StateSync Record, int Tick)>> StateSyncOut;
    /// <summary>The same while riding: the mount's controller's packet (StateRideeController::vfunc_0, RideSync).</summary>
    public event Action<System.Collections.Generic.List<(Ms2.Net.Packets.StateSync Record, int Tick)>> RideSyncOut;
    /// <summary>A record's early copy (not in the original; docs/server-extensions.md, RemoteMotion): the record as it stands on the
    /// frame after it was made, its tick, and whether it is the mount's. The record itself still goes out later, unchanged.</summary>
    public event Action<Ms2.Net.Packets.StateSync, int, bool> EarlySyncOut;
    /// <summary>Whether this connection takes early copies (the agreed extension); null or false: none are made.</summary>
    public Func<bool> EarlySync;
    /// <summary>GetServerTick (live): stamps each record when it is queued (m_nAC = nTick, mypc.cpp:2332).</summary>
    public Func<int> ServerTick;
    /// <summary>CameraMgr::GetModeType (camera.cpp:780-783), the sync record's Unknown1: 2 for the follow mode, 17 in the home mode.</summary>
    public Func<int> CameraModeType;
    /// <summary>When true and already idle, suppresses the 1-second idle StateSync heartbeat (used by client-only Photo Mode so
    /// the server sees no new movement packets while Photo Mode is active).</summary>
    public Func<bool> SuppressIdleSync;
    /// <summary>MyPC::SendStateChange (mypc.cpp:3655-3666): mode, argument and the feet position in field units (live only).</summary>
    public event Action<byte, byte, Vector3> StateChangeOut;
    /// <summary>The body entered another move state: its client state id (<see cref="StateId"/>). CStateManager::ChangeState
    /// (statemanager.cpp:291) replaces whatever state the server put the player into (<see cref="Ms2.Net.Packets.MyCharacter.LeaveForBodyState"/>).</summary>
    public event Action<int> MoveStateEntered;
    /// <summary>A state whose vfunc_4 starts with PC::SendRequestCube was entered (<see cref="Ms2.Ui.HeldItem.EnterState"/>).</summary>
    public event Action<Ms2.Ui.HeldItemState> HeldStateEntered;

    /// <summary>The client's state id (gostate.h) of a move state, for the sync record's first byte.</summary>
    internal static byte StateId(MoveState s) => s switch
    {
        MoveState.Idle => 1, MoveState.Walk => 2, MoveState.Land => 4, MoveState.Fall => 5, MoveState.Jump => 6,
        MoveState.Ladder => 8, MoveState.Rope => 9, MoveState.Dead => 0xc, MoveState.Hit => 0xd, MoveState.Revival => 0x18, MoveState.Dash => 20, MoveState.Swim => 27, MoveState.SwimDash => 0x1c, MoveState.Climb => 29, MoveState.Hold => 0x20, MoveState.FallDamage => 0x1f, MoveState.TriggerEmotion => 0x35,
        MoveState.Emotion => 0xb, MoveState.EmotionIdle => 0xf, MoveState.CoupleEmotion => 0x3a, MoveState.TriggerFollowNpc => 0x46, MoveState.Grab => 0x2b, MoveState.Glide => 0x1e, MoveState.Banner => 0x3b, MoveState.MicroGameRps => 0x3c, MoveState.WeddingEmotion => 0x47, MoveState.Observer => 0x3f, MoveState.PlayInstrument => 0x2f, MoveState.Fishing => 0x2d, MoveState.UseFurniture => 0x29, MoveState.Homemade => 0x37, MoveState.Nurturing => 0x40, MoveState.MicroGameCoupleDance => 0x45, MoveState.WaitingSelect => 0xe, MoveState.Crawl => 3, _ => 1,
    };

    /// <summary>The state's own sub id (FUN_14166cc80, mypc.cpp:2323): Walk 0x18 (statewalk.cpp:86; the gamepad 0x19 is not modelled), Swim 0x84,
    /// Jump the Player's jumpSub 0x21-0x24, Land 0x86, Idle 1 (7 on water), or a mount's RunX ids (boredom variants 2-5 not modelled), Ladder/Rope/Climb/Dash/Crawl their m_n10; Fall 0.</summary>
    byte SubOf(MoveState s)
    {
        // The mount's RunX ids (the flag m_unk_b80, FUN_141676b70, which Ridee::UpdateRunEffects sets): Walk 0x17, Swim 0x85,
        // Jump 0x27 (in jumpSub), Land 0x87, Idle 0xc (PlayerRide.UpdateRunXSubs).
        // Rope 0x33-0x39 (statemanager.cpp:1226-1414), climb 0x56-0x62 (state.cpp:1049-1051, 1177), dash 0x1d-0x1f
        // (state.cpp:1812-1920) and ladder 0x2a-0x31 (stateladder.cpp:237-462) are the states' own m_n10, which the controller keeps.
        // Fall has no sub id (0).
        return s switch
        {
            MoveState.Walk => walkRunX ? (byte)0x17 : (byte)0x18,
            MoveState.Swim => SwimRunX ? (byte)0x85 : (byte)0x84,
            MoveState.Jump => (byte)jumpSub,
            MoveState.Land => landRunX ? (byte)0x87 : (byte)0x86,
            // the bore subs 2-5 and the equip poses last past the frame (PlayerIdle); 7 on water (StateIdle::vfunc_9's MyPC branch, stateidle.cpp:300-318), 9 / 8 in a craft
            MoveState.Idle => HeldIdleSub >= 0 ? (byte)HeldIdleSub : (byte)Ms2.Ui.OwnPcState.IdleSub(RunX, OnWater, WaterRunner, Craft.CubeMode1, Craft.HoldsLift),
            MoveState.Ladder => (byte)lsub,
            MoveState.Rope => (byte)rsub,
            MoveState.Crawl => (byte)crawlSub,   // StateCrawl m_n10: 0x1c crawling, 0x1b still (state.cpp:1689-1692)
            MoveState.Climb => (byte)csub,
            MoveState.Dash => (byte)dsub,
            MoveState.EmotionIdle => EmotionIdleSubId,          // StateEmotionIdle m_n10 (0x6f, 0x70-0x72); StateEmotion's is 0
            MoveState.CoupleEmotion => (byte)Couple.Sub,        // StateCoupleEmotion m_n10 (0x93-0x96)
            MoveState.Banner => (byte)Banner.Sub,               // StateBanner m_n10 (0x97 show, 0x98 hide)
            MoveState.MicroGameRps => (byte)Rps.Sub,            // StateMicroGameRps m_n10 (0x99-0x9d)
            MoveState.PlayInstrument => (byte)PlayInstrument.Sub, // StatePlayInstrument m_n10 (0x7d-0x81)
            MoveState.Fishing => (byte)FishingSub,              // StateFishing m_n10 (0x75-0x79)
            MoveState.Glide => (byte)glideWant,                 // StateGlide m_n10 (99 idle, 100 run: vfunc_8, stateglide.cpp:216-226)
            MoveState.Homemade => (byte)Homemade.Sub,           // StateHomemade m_n10 (0x8e-0x92)
            MoveState.Nurturing => (byte)Nurturing.Sub,         // StateNurturing m_n10 (0xa5-0xa7)
            MoveState.MicroGameCoupleDance => (byte)Dance.Sub,  // StateMicroGameCoupleDance m_n10 (0xa9-0xb1)
            MoveState.WaitingSelect => (byte)WaitingSelect.Sub, // StateWaitingSelect m_n10 (0x4c-0x55)
            _ => 0,
        };
    }

    /// <summary>The last MoveByPortal's IsPortal: the client's bFlyCamera (mypc.cpp:2773-2788 plays the camera fly-by to the
    /// new position when the camera is in mode 2 and it is set). Cleared when UserMoveByPortal consumes it.</summary>
    public bool PortalFlyCamera { get; private set; }
    /// <summary>MyPC::FUN_141528e50 (@0x141528e50, mypc.cpp:2773-2788): called with (oldPosMs2, newPosMs2) when a
    /// same-field portal warp runs with <see cref="PortalFlyCamera"/> set, so the field starts the linear camera fly-by.</summary>
    public Action<Vector3, Vector3> PortalCameraFlyBy;

    /// <summary>The field's follow camera option blends stop (Field.ResetCameraBlend, not in the original): a same-field
    /// warp, death and revival are cuts the smooth_camera_cuts blend and the mount_glide_camera ease do not carry over.</summary>
    public Action CameraSnap;
    /// <summary>The server's MoveByPortal (live): the warp runs at the next frame through UserMoveByPortal.</summary>
    public void ServerMoveByPortal(Vector3 pos, float rotZ, bool isPortal = false) { portal = pos; portalRot = rotZ; PortalFlyCamera = isPortal; }

    /// <summary>CNetworkService::OnSyncNumber: the local controller's records are cleared (the number itself lives in the session).
    /// It is MyPC's own controller (MyPC::GetStateController, mypc.cpp:1628, not virtual; networkservice.cpp:803): while riding
    /// that is the rider's, empty since the ride on cleared it (MyPC::vfunc_120), and the mount's records stay.</summary>
    public void OnSyncNumber()
    {
        if (Mount == null) { current = null; queued.Clear(); }
    }

    /// <summary>The server's last ground position (field units), for probes.</summary>
    public Vector3 LastGround => lastGround;

    /// <summary>Raised at every warp (UserMoveByPortal), for the void fall fade (<see cref="Ms2.Ui.VoidFallFade"/>).</summary>
    public int PortalWarps { get; private set; }

    /// <summary>The void fall fade's test: the body is in the air on foot and not held there (by water, a ladder, a rope, a
    /// wall, a glide, a grab or a hold) or kept still (dead, reviving, an emotion, a follow, a furniture seat: no fall) and the ground below it (ProbeGround's ray, none = FLT_MAX) lies under the world
    /// box's floor, so the fall ends in the return warp. Any other state counts: a warp over the void can leave the body
    /// falling in the state it had (Land, Idle) until the air timer moves it to StateFall.</summary>
    public bool FallsOverVoid => Mount == null && !Grounded
        && State is not (MoveState.Swim or MoveState.SwimDash or MoveState.Ladder or MoveState.Rope or MoveState.Climb
            or MoveState.Glide or MoveState.Grab or MoveState.Hold or MoveState.Observer
            or MoveState.Dead or MoveState.Revival or MoveState.TriggerEmotion or MoveState.CoupleEmotion
            or MoveState.TriggerFollowNpc or MoveState.WeddingEmotion or MoveState.UseFurniture)
        && FieldPosition.Z - GroundDistance < BoundsMin.Z;

    void ClearHitReport()
    {
        hitGroup = -1;
        hitFallReturn = -1;
        hitOwner = 0;
        hitSub = -1;
        hitBreakable = null;
        hitCell = ShapeTag.NoCell;
        ground.Entity = null;
    }

    /// <summary>
    /// MyPC::FUN_141524a80 (mypc.cpp:2286-2370) with the client's default -optimizeUserSync 1 (unit_1406aee80
    /// launchoptions: m_bOptimizeUserSync = 1). The current record ages by the frame and goes out once it is
    /// TrafficLimitMs old (IsRecordDue, state.cpp:411-423). A new record is made when the feet first go below the world
    /// box's floor (forced), when there is none, or when the state, the move direction (m_pos98) or the target yaw changed or a second
    /// passed since the current one; an unsent current record goes out first, except that a walk record left for another
    /// state goes out in one packet with the new record. The state's own test (vfunc_22, StateVfunc22) also makes one: a
    /// walk makes a record every frame (KMS; GMS2: see WalkRecordByAge). m_b15d5 (<see cref="syncPushed"/>, set by MyPC::vfunc_110, mypc.cpp:1054) forces a
    /// record and is cleared when one is made (:2308-2314). Its setters: the push control after the state's update
    /// (PCBase::vfunc_53, pcbase.cpp:3737-3741) and PCBase::vfunc_68's move with a force zone or a moving platform's carry
    /// (pcbase.cpp:1772-1775, 1797-1823), both in Player (IntegrateStep: a pushed frame that moves).
    /// </summary>
    /// <summary>MyPC::FUN_141524a80(true) / Ridee::FUN_141706650(true) (mypc.cpp:1221-1226, ridee.cpp:906-960):
    /// forces an immediate state sync record before firing the first attack of a skill without a sequence. Zero allocations.</summary>
    public void ForceSyncStep() => StateSync(0f, force: true);

    void StateSync(float dt, bool force = false)
    {
        if (portal is { } to)                                                       // CSceneStateGame::OnUserMoveByPortal
        {
            portal = null;
            UserMoveByPortal(to, portalRot); portalRot = 0f;
            // MyPC::FUN_141528e50 (mypc.cpp:2772) clears the portal latch in the call that moves the body, so the next poll
            // sees the new point with no latch; cleared at the packet, a poll before this frame would find the body still in
            // the box it used and send that portal again
            Net.LiveSession.Instance?.PortalAction.MovedByPortal();
        }
        syncClock += dt;
        if (current != null) current.Time += dt;                                    // FUN_1417b76b0
        // GetTrafficLimit of the record's owner: MyPC's (FUN_14087d410) on foot, the Ridee's (FUN_14087d540) on a mount; both
        // read the owner's current state id (the Ridee's states use the same ids, ridee.cpp:925-934)
        if (Net.LiveSession.Instance is { } traffic)
            TrafficLimitMs = Mount == null ? traffic.TrafficOptimizer.PcLimit(traffic.FieldId ?? 0, StateId(State))
                : traffic.TrafficOptimizer.RideLimit(StateId(State));
        if (current != null && !current.Sent && (int)(current.Time * 1000f) >= TrafficLimitMs) Flush();
        var g = GlobalPosition;                                                      // the feet (vfunc_18)
        var feet = new Vector3(g.X, -g.Z, g.Y);
        if (!fallMarked && feet.Z < BoundsMin.Z)
        {
            fallMarked = true;
            force = true;
        }
        // the mount's test (Ridee::FUN_141706650, ridee.cpp:924) has no one-second and no target-yaw term, and it reads its own
        // pushed flag m_bDF8 (ridePushed), not MyPC's m_b15d5 (syncPushed); each test clears only
        // its own (ridee.cpp:930, mypc.cpp:2314), so a hit's push while riding (m_b15d5 only) forces the rider's first record
        // after the ride off
        bool onFoot = Mount == null;
        // the own cast's skill state is the state manager's current state while it plays (StateSkill, 0x10): its records name
        // it whatever move state the body had, and its vfunc_22 is m_bMoved (stateskill.cpp:596-601), the frame's motion or
        // controller step moved the body (FUN_1417edc20 :2859-2873; PCBase::vfunc_68's bMoved, pcbase.cpp:1863-1870)
        bool skillNow = SkillSequencePlaying();
        var idle = onFoot && !skillNow && State == MoveState.Idle ? IdleState : default;
        bool idleSuppressed = SuppressIdleSync?.Invoke() == true && State == MoveState.Idle && current != null && current.State == MoveState.Idle && moveDir == Vector3.Zero;
        if (!(force || (onFoot ? syncPushed : ridePushed) || current == null || State != current.State || idle.Id != current.Idle.Id || skillNow != current.Skill || moveDir != current.Dir
              || (!idleSuppressed && onFoot && (syncClock - current.Made >= 1.0 || targetYawDeg != current.Yaw)) || (skillNow ? skillMoved : StateVfunc22())))
        {
            SendEarly();
            return;
        }
        if (onFoot) syncPushed = false;
        else ridePushed = false;
        bool flushAfter = false;
        if (current != null)
        {
            if (current.State == MoveState.Walk && !current.Skill && (State != MoveState.Walk || skillNow)) flushAfter = true;   // gosWalk (2) left
            else Flush();
        }
        // mypc.cpp:2353-2366: m_nA0, the record's last int, is the cube's cell when the hit report's entity is a MS2CubeProp
        // with IsFallReturn and PropCollisionGroup 9 or 8, the PC is not falling (vfunc_99(0) == 0), and a ray straight
        // down from the feet (CPhysXHelper::FUN_14168a9b0, groups 0x389) hits that entity first; else 0x7fffffff
        bool marked = hitFallReturn >= 0 && !InAirFor(MoveConfig.IdleFallDelay) && GroundFallReturnEntity() == hitFallReturn;
        int cell = hitCell;
        if (SurvivalGround?.Invoke() == true)
        {
            // the global client on a Mushking Royale field (@gms mypc.cpp:2987, :3000-3007, ridee.cpp:1156-1163): on foot every entity the
            // body stands on marks the record, with the cell 150 below the feet; the mount's cube gives the cell 150 below its own.
            // STILL-OPEN: the mount's test for a cube in that lower cell (GetCubeAtPoint)
            if (onFoot)
            {
                marked = hitOwner != 0 && ground.Entity != null && !InAirFor(MoveConfig.IdleFallDelay) && GroundIsHitEntity();
                cell = ShapeTag.CellOf(feet.X, feet.Y, feet.Z - Ms2.Ui.CubeCell.Size);
            }
            else if (marked)
            {
                var c = Ms2.Ui.CubeCell.Unpack(hitCell);
                cell = Ms2.Ui.CubeCell.Key(c.X, c.Y, c.Z - 1);
            }
        }
        var rec = RentRecord();
        rec.Idle = idle;
        {
            // StateSyncObject::FUN_1408356c0 writes the position as three int16 (CByteBuffer::WriteVector3Short, stream.cpp:127)
            rec.Pos = new Vector3((short)feet.X, (short)feet.Y, (short)(feet.Z + 0.0001f)); rec.Marked = marked;
            rec.Cell = marked ? cell : int.MaxValue;   // :2364, FUN_1408a13d0 of the hit cube's Position (the report's cell)
            // on the mount the camera field is the Ridee's m_posBF4, which Ridee::vfunc_67 (ridee.cpp:819-823) takes from the
            // camera whenever the mount's move direction or look yaw is worked out (PCBase::CalcMoveDirection, pcbase.cpp:2834;
            // UpdateTargetYawFromLook, :1424); ours reads the camera when the record is made, mounted or not
            rec.State = State; rec.Dir = moveDir; rec.Yaw = targetYawDeg; rec.BodyYaw = yawDeg; rec.CamEuler = CameraEuler;
            rec.Skill = skillNow; rec.Sub = skillNow ? (byte)SkillSubState : SubOf(State);
            rec.Tick = ServerTick?.Invoke() ?? 0; rec.Made = syncClock;
            rec.CamMode = (byte)(CameraModeType?.Invoke() ?? 2);
            // State::vfunc_26 after the fields above (mypc.cpp:2333-2334): StateHoldData::vfunc_1 (stateholddata.cpp:113-127)
            // adds the target and node, and with the held PC's ridee its feet z replaces the position's
            rec.HoldId = 0; rec.HoldNode = null;
            // StateSkill::vfunc_26 (stateskill.cpp:1078-1090): in the 0x3b sub state (a cast attached to an actor) the record
            // carries the record's m_nB0 / m_strB8 as m_n90 / m_str98, the hold's fields
            if (skillNow && rec.Sub == 0x3b) { rec.HoldId = skillAttachId; rec.HoldNode = skillAttachNode; }
            rec.GrabId = 0; rec.GrabNode = null;
            // StateMoveSkill::vfunc_27 (@0x1417beea0, state.cpp:1604-1608) has the state data write the record: StateSkillData::vfunc_1
            // (@0x1417c1040, :2058-2063) the skill and its level for a climb and a swim dash, StateGlideData::vfunc_1 (:2082-2086)
            // the glide id too
            rec.MoveSkill = 0; rec.GlideId = 0; rec.MoveSkillLevel = 0;
            if (!skillNow)
            {
                if (State == MoveState.Glide) { rec.MoveSkill = GlideSkill; rec.GlideId = GlideRowId; rec.MoveSkillLevel = GlideLevel; }
                else if (State == MoveState.Climb) { rec.MoveSkill = climbSkill; rec.MoveSkillLevel = climbLevel; }
                else if (State == MoveState.SwimDash) { rec.MoveSkill = swimDashSkill; rec.MoveSkillLevel = swimDashLevel; }
            }
            // StateDataGrabTarget::vfunc_1 (statedatagrabtarget.cpp:54-59): m_n64 the grabber, m_str70 its node
            if (!skillNow && State == MoveState.Grab) { rec.GrabId = grabTargetId; rec.GrabNode = grabNode; }
            // StateFishingData::vfunc_1 (@0x140dda310, statefishingdata.cpp:167-171): m_str70 is the rod item id
            if (!skillNow && State == MoveState.Fishing) { rec.GrabNode = FishingRodSyncText; }
            // StateSkill takes no state data (PlayCastStartEffect's vfunc_59(0x10, NULL, 0, 1), State::vfunc_4 / vfunc_26,
            // state.cpp:600-602, 760-764): no skill id or level in its records; the 0x3b state's attached actor is above
            rec.Emotion = skillNow ? 0 : EmotionId;   // StateEmotionData::vfunc_1 (stateemotionidle.cpp:181-185), StateEmotionIdleData's the same (:631-635)
            // StateCoupleEmotionData::vfunc_1 (statecoupleemotion.cpp:174-186): m_n64 the emotion, and the couple fields
            rec.CoupleTail = null; rec.WeddingAnim = null; rec.FurnitureKey = null; rec.BannerAnim = null; rec.WeddingUseTable = false; rec.WeddingCode = 0; rec.HasRps = false; rec.Rps = default; rec.HasDance = false; rec.Dance = default;
            if (!skillNow && State == MoveState.CoupleEmotion && Couple.Active) { rec.Emotion = (int)Couple.Emotion; rec.CoupleTail = Couple.SyncTail(); rec.CoupleAni = Couple.Ani; }
            // StateBannerData::vfunc_1 (@0x140b7ee80, statebannerdata.cpp:64-68): m_str70 = FUN_1405a7e80(m_nBanner)
            if (!skillNow && State == MoveState.Banner && Banner.Active) rec.BannerAnim = Banner.SyncAnimation;
            // StateMicroGameRpsData::vfunc_1 (@0x1417c1590, state.cpp:2171-2179): the partner, card, mode and action
            if (!skillNow && State == MoveState.MicroGameRps && Rps.Active) { rec.Rps = Rps.Tail; rec.HasRps = true; rec.CoupleTail = rec.Rps.ToBytes(); }
            // StateUseFurnitureData::vfunc_1 (@0x141282b10, stateusefurnituredata.cpp:140-143): m_str70 = m_strKey
            if (!skillNow && State == MoveState.UseFurniture) rec.FurnitureKey = Furniture.FurnitureKey;
            // StateWeddingEmotionData::vfunc_1 (@0x140ac64d0, stateweddingemotiondata.cpp:60-77)
            if (!skillNow && State == MoveState.WeddingEmotion) { rec.CoupleTail = weddingEmotionTail; rec.WeddingAnim = weddingEmotionAnim; rec.WeddingUseTable = weddingEmotionUseTable; rec.WeddingCode = weddingEmotionCode; }
            // StateObserverData::vfunc_1 (@0x140ac3b90, stateobserver.cpp:240-244): m_str70 carries the observed character id
            rec.ObserverTarget = !skillNow && State == MoveState.Observer ? ObserverTargetId : 0;
            // StatePlayInstrumentData::vfunc_1 (@0x140dde130, stateplayinstrumentdata.cpp:186-190): item id into m_n64 (Flag1Value)
            // (KMS); GMS2 vfunc_1 (@0x1407555f0): the instrument id as the record's string
            if (!skillNow && State == MoveState.PlayInstrument && PlayInstrument.Active)
            {
                if (Gms2InstrumentRecord) { rec.Emotion = 0; rec.GrabNode = PlayInstrument.InstrumentIdText; }
                else rec.Emotion = PlayInstrument.ItemId;
            }
            // StateMicroGameCoupleDanceData::vfunc_1 (@0x1417c1890, state.cpp:2217-2225): partner, good flag and action
            if (!skillNow && State == MoveState.MicroGameCoupleDance && Dance.Active) { rec.Dance = Dance.Tail; rec.HasDance = true; rec.CoupleTail = rec.Dance.ToBytes(); }
            if (!skillNow && State == MoveState.TriggerFollowNpc) rec.Emotion = followNpc;   // StateDataTriggerFollowNpc::vfunc_1 (stateemotionidle.cpp:473-476): the npc id
            if (!skillNow && State == MoveState.Hold)
            {
                rec.HoldId = holdTargetId; rec.HoldNode = holdNode;
                if (HoldLookup?.Invoke(holdTargetId, holdNode) is { HasRidee: true } held) rec.Pos.Z = (short)held.RideeZ;
            }
            // mypc.cpp:2336-2351, after vfunc_26: with a marker of its own (m_unk_ae0) that the field still finds by its
            // lowercased name, the record carries the name (m_str88) and the feet less the marker's Position (m_pos78)
            rec.MarkerName = carry.RecordMarker(Platforms, new Ms2.Formats.Model.Vec3(feet.X, feet.Y, feet.Z), out var markerName, out var markerOffset) ? markerName : null;
            rec.MarkerOffset = new Vector3((float)markerOffset.X, (float)markerOffset.Y, (float)markerOffset.Z);
        }
        QueueCurrent();                                                              // FUN_1417b7670
        if (current != null && !current.InQueue) freeRecords.Push(current);         // sent in an earlier packet: no longer held
        current = rec;
        if (flushAfter) Flush();
    }

    double swimRideTick;                  // StateSwim m_nMode: the tick of its last new record, set on entering (stateswim.cpp:92)

    /// <summary>
    /// The current state's vfunc_22(spCur), the last test of the new-record condition (mypc.cpp:2311). State::vfunc_22 is 0
    /// (state.cpp:732). StateWalk's is always 1 (statewalk.cpp:392-395), so every walking frame makes a record and the
    /// unsent one before it goes out (KMS; GMS2: see WalkRecordByAge). StateSwim's is 1 once a second while riding (stateswim.cpp:273-288); its other test,
    /// and those of StateIdle (stateidle.cpp:510) and StateJump (statejump.cpp:346), compare the record's sub-state, which
    /// this model's states do not change, so they are 0.
    /// </summary>
    bool StateVfunc22()
    {
        switch (State)
        {
            case MoveState.Grab:
                return true;                     // StateGrabTarget::vfunc_22 (statedatagrabtarget.cpp:157-161)
            case MoveState.Glide:
                return true;                     // StateGlide::vfunc_22 (@0x1417c9710, stateglide.cpp:276-279)
            case MoveState.Walk:
                return !WalkRecordByAge || current == null || (syncClock - current.Made) * 1000.0 >= TrafficLimitMs;
            case MoveState.Emotion:
                // StateEmotion::vfunc_22 (stateemotionidle.cpp:255-262): another emotion than the record's m_n64
                return current != null && current.Emotion != EmotionId;
            case MoveState.EmotionIdle:
                // StateEmotionIdle::vfunc_22 (:843-850): another sub state than the record's (a bore animation picked or ended)
                return current != null && current.Sub != EmotionIdleSubId;
            case MoveState.CoupleEmotion:
                // StateCoupleEmotion::vfunc_22 (statecoupleemotion.cpp:733-753): another sub than the record's, or in 0x96
                // another animation index
                return current != null && (current.Sub != (byte)Couple.Sub || Couple.Sub == Ms2.Ui.Skills.CoupleEmotionState.Playing && current.CoupleAni != Couple.Ani);
            case MoveState.MicroGameRps:
                // StateMicroGameRps::vfunc_22 (@0x140b869c0): another sub than the record's, or other data (FUN_140b87210)
                return current != null && (!current.HasRps || Rps.RecordDiffers(current.Sub, current.Rps));
            case MoveState.WeddingEmotion:
                // StateWeddingEmotion::vfunc_22 (@0x140ac7090, stateweddingemotiondata.cpp:233-253)
                return current != null && weddingEmotion != null
                    && weddingEmotion.RecordDiffers(current.WeddingUseTable, current.WeddingCode, current.WeddingAnim);
            case MoveState.Observer:
                // StateObserver::vfunc_22 (@0x140ac4040, stateobserver.cpp:326-334): observed target changed
                return current != null && current.ObserverTarget != ObserverTargetId;
            case MoveState.PlayInstrument:
                // StatePlayInstrument::vfunc_22 (@0x140ddfb10, stateplayinstrumentdata.cpp:464-471): another sub than the record's
                return current != null && PlayInstrument.RecordDiffers(current.Sub);
            case MoveState.Crawl:
                // StateCrawl::vfunc_22 (@0x1417bf7f0, state.cpp:1747-1755): another sub than the record's (0x1c <-> 0x1b)
                return current != null && current.Sub != (byte)crawlSub;
            case MoveState.Fishing:
                // StateFishing::vfunc_22 (@0x140ddb4e0, statefishingdata.cpp:418-425): sub state changed
                return current != null && current.Sub != (byte)FishingSub;
            case MoveState.MicroGameCoupleDance:
                // StateMicroGameCoupleDance::vfunc_22 (@0x140b88e20): another sub than the record's, or other action (FUN_140b89410)
                return current != null && (!current.HasDance || Dance.RecordDiffers(current.Sub, current.Dance));
            case MoveState.Swim:
                if (Mount != null && syncClock - swimRideTick >= 1.0)
                {
                    swimRideTick = syncClock;
                    return true;
                }
                return false;
            default:
                return false;
        }
    }

    /// <summary>FUN_1417b7720 (optimize mode): an unsent current record joins the packet and stays current.</summary>
    void QueueCurrent()
    {
        if (current == null || current.Sent) return;
        queued.Add(current);
        current.Sent = true;
        current.InQueue = true;
    }

    /// <summary>
    /// The current record's early copy. A record is fixed when it is made but goes out when the next one replaces it or at
    /// TrafficLimitMs, so a jump, a fall or a turn in the air reaches the others 100 ms late. With the extension its copy goes
    /// out on the first frame that made no new record: a state with a record every frame (Walk, Glide, Grab, a push) has none,
    /// as its records already go out a frame after they are made. A body standing idle has none either: nothing moves.
    /// </summary>
    void SendEarly()
    {
        if (current is not { Sent: false, Early: false } || !Live || EarlySync?.Invoke() != true) return;
        current.Early = true;
        if (current.State == MoveState.Idle && !current.Skill && current.Idle.Id == 0 && current.Dir == Vector3.Zero) return;
        EarlySyncOut?.Invoke(LiveRecord(current), current.Tick, Mount != null);
    }

    /// <summary>MyPC::FUN_14152e0c0 (@0x14152e0c0, mypc.cpp:3641): flushes queued state sync records before sending a mode change.</summary>
    public void FlushStateSync() => Flush();

    /// <summary>
    /// StateLocalController::vfunc_0 (state.cpp:483-505): the queued records go out in one packet. The server reads only
    /// the packet's last record (kms2525 UserSyncHandler.cs:49, session.Player.OnStateSync(stateSyncs[^1])).
    /// </summary>
    void Flush()
    {
        QueueCurrent();
        if (queued.Count == 0) return;
        if (Live)
        {
            liveOut.Clear();   // the handler copies the records into its packet before it returns
            foreach (var q in queued) liveOut.Add((LiveRecord(q), q.Tick));
            ReleaseQueued();
            (Mount != null ? RideSyncOut : StateSyncOut)?.Invoke(liveOut);
            return;
        }
        var last = queued[^1];
        var (pos, marked) = (last.Pos, last.Marked);
        ReleaseQueued();
        ServerStateSync(pos, marked);
    }

    /// <summary>The flushed records go back to the pool, except the current one (it stays until the next record replaces it).</summary>
    void ReleaseQueued()
    {
        foreach (var q in queued)
        {
            q.InQueue = false;
            if (q != current) freeRecords.Push(q);
        }
        queued.Clear();
    }

    /// <summary>
    /// The wire record of a sync (StateSyncObject::vfunc_1, statesyncobject.cpp:113-146), filled as MyPC builds it (mypc.cpp:2324-2332):
    /// SubState = FUN_14166cc80 (the state's own sub id, mypc.cpp:2323: SubOf); Rotation = m_dir2c.z (vfunc_20, the body's direction); Animation = m_nDirFlags, from m_vel3c = m_pos98, the move
    /// direction, packed by FUN_140836250 (statesyncobject.cpp:202-220: x -1/0/1 = 0/1/2, y -1/0/1 = +4/+8/+12, else 0x80 and the two
    /// floats follow); Speed = m_pos48 = m_posBF4 = the camera mode's Euler rotation m_setting.m_18 in degrees as int16 (FUN_140afdd40 over the eye and look, ported in Ms2.Net CameraMath; cameramode.cpp:316-331,
    /// targetcameramode.cpp:302,872). It is refreshed with every record while CameraMgr::m_1b0 != 0, which is set at field camera setup (camera.cpp:803 via 1847) and cleared only at teardown (camera.cpp:855; mypc.cpp:2291, 1256),
    /// so it follows the camera; Unknown1 = m_n54 = CameraMgr::GetModeType() when the record is made (mypc.cpp:2331; ridee.cpp:947), 2 for the field's CTargetCameraMode (camera.cpp:780-783, 2020). 17 is CHomeCameraMode
    /// (homecameramode.h:57), housing only (camera.cpp:1938-1941); Unknown1 is <see cref="CameraModeType"/>, 17 once the home option's camera is applied (Field.ApplyHomeCamera); read when the record is made (SyncRecord.CamMode), as mypc.cpp:2331 does, so a record queued before a mode switch keeps the old id. Sniff check (kms2-sniffs, builds 2493-2549): Unknown1 = 17 appears only on map 62000000 (housing, builds 2495-2511 incl. the 2525 era files), every other map carries 2. Rotation2 = m_f58 = GetTargetYaw, x10; Unknown3 = m_fTime x1000 (the record's age, ms).
    /// m_vel3c is the move buffer's input (MoveInputDir), sent as it is: the receiver rotates it by the record's camera.
    /// </summary>
    Ms2.Net.Packets.StateSync LiveRecord(SyncRecord q)
    {
        float vx = q.Dir.X, vy = q.Dir.Y;
        var rec = new Ms2.Net.Packets.StateSync
        {
            State = q.Skill ? (byte)Ms2.Net.Replay.ActorCast.SkillState : StateId(q.State), SubState = q.Sub,
            Position = new Ms2.Net.Packets.Vector3S((short)q.Pos.X, (short)q.Pos.Y, (short)q.Pos.Z),
            Rotation = (short)(q.BodyYaw * 10f), Rotation2 = (short)(q.Yaw * 10f), SyncNumber = q.Cell,
            Speed = new Ms2.Net.Packets.Vector3S((short)q.CamEuler.X, (short)q.CamEuler.Y, (short)q.CamEuler.Z), /* camera field: see LiveRecord doc */ Unknown1 = q.CamMode,
            Unknown3 = (short)(q.Time * 1000f),   // WriteShortDivScaled(m_fTime, 1000), the record's age in ms (statesyncobject.cpp:126)
        };
        if (!q.Skill && q.State == MoveState.Hold)
        {
            // StateSkillData::vfunc_1 (state.cpp:2058-2063) with StateHoldData's skill 20000031 level 1 (stateholddata.cpp:106-110):
            // m_n64 and m_n6c; m_n90 / m_str98 the target and node. FUN_140836250 sets each optional bit for a non-zero value.
            rec.Flags = Ms2.Net.Packets.StateSync.Flag.Flag1 | Ms2.Net.Packets.StateSync.Flag.Flag3;
            rec.Flag1Value = HoldSkillId; rec.Flag3Value = 1;
            if (q.HoldId != 0) { rec.Flags |= Ms2.Net.Packets.StateSync.Flag.Flag6; rec.Flag6Value = q.HoldId; rec.Flag6Text = q.HoldNode ?? ""; }
        }
        // StateSkill::vfunc_26 for sub state 0x3b (stateskill.cpp:1080-1090, feature 0xae): m_n90 / m_str98 the attached actor and node
        if (q.Skill && q.Sub == 0x3b && q.HoldId != 0)
        {
            rec.Flags |= Ms2.Net.Packets.StateSync.Flag.Flag6; rec.Flag6Value = q.HoldId; rec.Flag6Text = q.HoldNode ?? "";
        }
        if (!q.Skill && q.State == MoveState.Grab)
        {
            // FUN_140836250 sets bit 0 for a non-zero m_n64 and the animation bit for a non-empty m_str70
            if (q.GrabId != 0) { rec.Flags |= Ms2.Net.Packets.StateSync.Flag.Flag1; rec.Flag1Value = q.GrabId; }
            if (!string.IsNullOrEmpty(q.GrabNode)) { rec.Flags |= Ms2.Net.Packets.StateSync.Flag.Animation; rec.AnimationName = q.GrabNode; }
        }
        // the rod id (StateFishingData::vfunc_1), or on GMS2 the instrument id (StatePlayInstrumentData::vfunc_1 @0x1407555f0)
        if (!q.Skill && q.State is MoveState.Fishing or MoveState.PlayInstrument && !string.IsNullOrEmpty(q.GrabNode))
        {
            rec.Flags |= Ms2.Net.Packets.StateSync.Flag.Animation;
            rec.AnimationName = q.GrabNode;
        }
        if (!q.Skill && q.State == MoveState.UseFurniture && !string.IsNullOrEmpty(q.FurnitureKey))
        {
            // StateUseFurnitureData::vfunc_1 (@0x141282b10, stateusefurnituredata.cpp:140-143): m_str70 = m_strKey, as queued
            rec.Flags |= Ms2.Net.Packets.StateSync.Flag.Animation;
            rec.AnimationName = q.FurnitureKey;
        }
        if (!q.Skill && q.State == MoveState.Banner && !string.IsNullOrEmpty(q.BannerAnim))
        {
            // StateBannerData::vfunc_1 (@0x140b7ee80, statebannerdata.cpp:64-68): m_str70 = FUN_1405a7e80(m_nBanner)
            rec.Flags |= Ms2.Net.Packets.StateSync.Flag.Animation;
            rec.AnimationName = q.BannerAnim;
        }
        if (!q.Skill && q.State is MoveState.Glide or MoveState.Climb or MoveState.SwimDash)
        {
            // FUN_140836250: bit 0 for m_n64 (the skill), bit 1 for m_n68 (the glide id), bit 2 for m_n6c (the level), each non-zero
            if (q.MoveSkill != 0) { rec.Flags |= Ms2.Net.Packets.StateSync.Flag.Flag1; rec.Flag1Value = q.MoveSkill; }
            if (q.GlideId != 0) { rec.Flags |= Ms2.Net.Packets.StateSync.Flag.Flag2; rec.Flag2Value = q.GlideId; }
            if (q.MoveSkillLevel != 0) { rec.Flags |= Ms2.Net.Packets.StateSync.Flag.Flag3; rec.Flag3Value = q.MoveSkillLevel; }
        }
        if (!q.Skill && q.State == MoveState.Observer && q.ObserverTarget != 0)
        {
            // StateObserverData::vfunc_1 (@0x140ac3b90, stateobserver.cpp:240-244): m_str70 as target id string
            rec.Flags |= Ms2.Net.Packets.StateSync.Flag.Animation;
            rec.AnimationName = q.ObserverTarget.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        if (q.CoupleTail != null) rec.SpecialTail = q.CoupleTail;
        if (!string.IsNullOrEmpty(q.WeddingAnim))
        {
            rec.Flags |= Ms2.Net.Packets.StateSync.Flag.Animation;
            rec.AnimationName = q.WeddingAnim;
        }
        if (q.Emotion != 0)
        {
            // FUN_140836250 sets bit 0 for a non-zero m_n64: the emotion id
            rec.Flags |= Ms2.Net.Packets.StateSync.Flag.Flag1;
            rec.Flag1Value = q.Emotion;
        }
        if (q.Idle.Id != 0)
        {
            // the state's own id and m_n10; FUN_140836250 sets bit 0 for a non-zero m_n64 and the animation bit for a non-empty m_str70
            rec.State = q.Idle.Id; rec.SubState = q.Idle.Sub;
            if (q.Idle.Data != 0) { rec.Flags |= Ms2.Net.Packets.StateSync.Flag.Flag1; rec.Flag1Value = q.Idle.Data; }
            if (!string.IsNullOrEmpty(q.Idle.Text)) { rec.Flags |= Ms2.Net.Packets.StateSync.Flag.Animation; rec.AnimationName = q.Idle.Text; }
        }
        // StateSyncObject::FUN_140836250 (statesyncobject.cpp:197) sets bit 4 for an m_str88 longer than one character;
        // FUN_1408356c0 then writes m_pos78 and m_str88 (:137-140)
        if (q.MarkerName is { Length: > 1 })
        {
            rec.Flags |= Ms2.Net.Packets.StateSync.Flag.Flag5;
            rec.Flag5Vec = new System.Numerics.Vector3(q.MarkerOffset.X, q.MarkerOffset.Y, q.MarkerOffset.Z);
            rec.Flag5Text = q.MarkerName;
        }
        rec.Animation = Ms2.Net.Replay.SyncRecord.PackMove(vx, vy, out float f1, out float f2);
        if (rec.Animation == 0x80) { rec.Float1 = f1; rec.Float2 = f2; }
        return rec;
    }

    /// <summary>Whether the field is a global session's Mushking Royale one, for the record's ground cell, the climb's rays and the end
    /// of a hold; null or false: the Korean rule.</summary>
    public Func<bool> SurvivalGround;

    /// <summary>CPhysXHelper::FUN_14168a9b0: the first shape straight below the feet on groups 0x389 is the hit report's.</summary>
    bool GroundIsHitEntity() =>
        rayQ.NearestDown(GetWorld3D().DirectSpaceState, GlobalPosition, 0f, GetRid(), GroundGroups) is { } hit
        && ColliderTags.Owner(GodotObject.InstanceFromId(hit.ColliderId), hit.Shape, out ulong id, out int sub) && id == hitOwner && sub == hitSub;

    /// <summary>The fall-return entity of the first shape straight below the feet on groups 0x389, or -1.</summary>
    int GroundFallReturnEntity()
    {
        var from = GlobalPosition;
        return rayQ.NearestDown(GetWorld3D().DirectSpaceState, from, 0f, GetRid(), GroundGroups) is { } hit
            ? ColliderTags.Of(GodotObject.InstanceFromId(hit.ColliderId), hit.Shape).FallReturn : -1;
    }

    /// <summary>
    /// The server's handling of one state sync (kms2525): FieldPlayer.OnStateSync (FieldPlayer.cs:248-266) keeps the
    /// position as LastGroundPosition when SyncNumber (m_nA0) is not int.MaxValue, then EnsurePlayerPosition
    /// (FieldManager.cs:364-371, called at FieldPlayer.cs:356): a position outside the prism (x/y within 0.001, z within
    /// [base, top]; Prism.Contains, BoundingBox.Contains) takes FallDamage(Constants.FallBoundingAddedDistance) and
    /// MoveToPosition(LastGroundPosition.Align() + (0, 0, 150)). MoveToPosition (FieldPlayer.cs:585-591) sends
    /// PortalPacket.MoveByPortal only when Field.ValidPosition passes. Not done offline: the fall damage (no HP;
    /// FallBoundingAddedDistance is in the server's constants.xml, not the client's).
    /// </summary>
    void ServerStateSync(Vector3 pos, bool marked)
    {
        if (marked) lastGround = pos;
        ServerSynced?.Invoke(pos, marked);
        const float eps = 0.001f;
        if (PrismMin.Z <= pos.Z && pos.Z <= PrismMax.Z
            && PrismMin.X - eps <= pos.X && pos.X <= PrismMax.X + eps && PrismMin.Y - eps <= pos.Y && pos.Y <= PrismMax.Y + eps)
            return;
        var to = Align(lastGround) + new Vector3(0, 0, 150);
        bool valid = ValidPosition?.Invoke(to) ?? false;
        BoundsReturn?.Invoke(pos, to, valid);
        if (!valid) return;
        // PortalPacket.MoveByPortal(actor, position, rotation) (PortalPacket.cs:88-96): the position goes out raised by 25,
        // rotation default (0, 0, 0)
        portal = to + new Vector3(0, 0, 25);
    }

    /// <summary>kms2525 VectorExtensions.Align: x and y to the nearest 150 (MathF.Round, half to even), z floored to 150.</summary>
    public static Vector3 Align(Vector3 p) => new(
        MathF.Round(p.X / 150f) * 150f,
        MathF.Round(p.Y / 150f) * 150f,
        MathF.Floor(MathF.Round(p.Z) / 150f) * 150f);

    /// <summary>
    /// CSceneStateGame::OnUserMoveByPortal (scenestategame.cpp:5775-5786) -> MyPC::FUN_141528e50 (@0x141528e50,
    /// mypc.cpp:2738-2791), the warp: the state records go, the below-the-floor latch is cleared, a living PC not riding and
    /// not in the couple emotion (0x3a, mypc.cpp:2747) goes to StateFall (5) while a ridee goes to StateIdle (1), the fall
    /// start is cleared, the position and facing are set, StopJump (no jump, no controller velocity, fall timer reset), the
    /// hit report is cleared and the push is reset (mypc.cpp:2758). Field units; the facing is the MS2 Z rotation in degrees.
    /// </summary>
    void UserMoveByPortal(Vector3 pos, float rotZ)
    {
        var oldGodot = GlobalPosition;
        var oldMs2 = new Vector3(oldGodot.X, -oldGodot.Z, oldGodot.Y);               // kOldPos (mypc.cpp:2741, :2779)
        PortalWarps++;
        ropeUpLatch = false;                                                        // the held-Up rope option: no latch across a warp
        bool flyCamera = PortalFlyCamera;
        PortalFlyCamera = false;
        current = null; queued.Clear();                                             // ClearRecords / Ridee::ResetStateController
        fallMarked = false;                                                         // m_b15d6 = false / the ridee's m_nDE0 = 0
        footFallMarked = false;                                                     // m_b15d6 = false also while riding (mypc.cpp:2745)
        // FUN_141676060(ZERO) (mypc.cpp:2749, pcbase.cpp:3644-3653) clears the fall start (forwarded to a ridee) before the
        // ridee's vfunc_59(1) (mypc.cpp:2774), so a mount's Idle sends no fall damage (SendFallDamage bails on ZERO,
        // pcbase.cpp:4352); on foot StateFall::vfunc_4 sets the fall start on entry, and the clear comes after it
        if (Mount != null)
        {
            fallStartY = float.NaN;
            CancelSkillSequence();                                                  // which leaves the ridee's StateSkill (State::vfunc_5)
            Enter(MoveState.Idle);                                                  // spRidee->vfunc_59(1)
        }
        else
        {
            // vfunc_59(5) when not dead (Enter refuses with the dead flag) and not in StateCoupleEmotion (mypc.cpp:2747)
            if (State != MoveState.CoupleEmotion)
            {
                if (!DeadFlag) CancelSkillSequence();                               // it leaves StateSkill (State::vfunc_5): the own cast ends
                Enter(MoveState.Fall);
            }
            fallStartY = float.NaN;                                                 // FUN_141676060(ZERO): m_posC10 = ZERO
        }
        GlobalPosition = new Vector3(pos.X, pos.Z, -pos.Y);                         // field (x, y, z) -> Godot (x, z, -y)
        ClearStairSmooth();                                                         // ours: no drawn stair offset carried over a warp
        float r = Mathf.DegToRad(rotZ);
        Face(new Vector3(Mathf.Sin(r), 0, Mathf.Cos(r)));                           // forward (sin z, -cos z) in MS2 axes
        jumping = false;                                                            // StopJump (@0x141240730)
        lift.End();
        kVel = Vector3.Zero;
        airTime = 0;
        fallTimerRunning = false;
        nxHit = 0;                                                                  // Step tests StateFall -> Land before Integrate; clear pre-warp NXCC_COLLISION_DOWN so a warp into air falls on frame 1 (client runs StateFall::vfunc_3 -> Move before vfunc_9, statefall.cpp:159, 196)
        ClearHitReport();                                                           // GetHitReport()->FUN_140cfaf30()
        carry.Anchor(null, default);
        Push.Reset();                                                               // m_pushControl.Reset() (mypc.cpp:2758)
        CameraSnap?.Invoke();                                                       // not in the original (option blends)
        if (flyCamera) PortalCameraFlyBy?.Invoke(oldMs2, pos);                      // mypc.cpp:2773-2788
        CoupleTeleport();                                                           // FUN_14166ccb0()->vfunc_24() (mypc.cpp:2789-2790)
        // CSceneStateGame::OnUserMoveByPortal (@0x141721a30, scenestategame.cpp:5789-5794) ->
        // UISceneGameBeautyShop::FUN_141ac9270 (@0x141ac9270, uiscenegame.cpp:690-696):
        // a portal warp inside the BeautyShop sub-scene (0x620001f) re-enters StateWaitingSelect (0xe).
        if (Ui.MovieLayerHost.Layers.CurrentSubScene == Ms2.Ui.SubSceneId.BeautyShop && State != MoveState.WaitingSelect)
            EnterWaitingSelect();
    }
}
