using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// Npcs and mobs of a replayed field. A FieldAddNpc names an npc id; the npc row (Xml pack npcdata) names the model (kfm), the model folder in the
/// Npc pack (NN/NN/NNNNNNNN/) holds the kfm (sequence ids -> kf files), the nif and the kf animations. NpcControl blocks then move the body and
/// say which sequence id plays. Idle, walk and run style sequences loop, a talk sequence runs by its kf's cycle type; the others play once
/// and fall back to idle.
/// </summary>
public sealed partial class NpcLayer
{
    public const string NpcArchive = "Resource/Model/Npc";

    sealed class Model
    {
        public ModelData Data; public KfmFile Kfm; public string Folder; public NpcRow Row;
        public string KfmEntry;                   // the kfm's pack entry (its companion xml's name, KfCompanionKeys)
        public readonly Dictionary<int, Godot.Animation> Anims = new();
        /// <summary>The baked route's copies of <see cref="Anims"/> with no bone track (<see cref="Clip"/>): the player stays
        /// the clock, its alpha and other tracks run, the bake draws the pose.</summary>
        public readonly Dictionary<int, Godot.Animation> PoseFree = new();
        public readonly Dictionary<int, float> Reach = new();   // the off-screen gate's reach under each sequence (OffscreenAnimation.Reach)
        /// <summary>The meshes the model's bodies draw, built by the first (<see cref="BuildBody"/>).</summary>
        public readonly Dictionary<ModelMesh, Godot.ArrayMesh> Meshes = new();
        /// <summary>The sequence ids that hold their last frame when over rather than going on to Idle_A (a clamped talk
        /// sequence, NpcTalkFacing.TalkRun).</summary>
        public readonly HashSet<int> HoldsLast = new();
        /// <summary>Each loaded sequence's "end" text key (the EndOfSequence callback's, negative none), its kf duration and
        /// whether its kf loops (cycle 0), by sequence id: what <see cref="Ms2.Net.Replay.SequenceEndClock"/> times.</summary>
        public readonly Dictionary<int, (double EndKey, double Duration, bool Loops)> Ends = new();
        /// <summary>Each loaded sequence's text keys by sequence id, the kf's and the kfm's companion xml's
        /// (<see cref="KfCompanionKeys"/>) in time order: the attack points a cast fires at.</summary>
        public readonly Dictionary<int, List<(double time, string text)>> Keys = new();
        /// <summary>The sequence ids whose <see cref="Keys"/> hold an "effect_" or "ani_eff_" key (<see cref="StepNpcKeys"/>).</summary>
        public readonly HashSet<int> EffectKeySeqs = new();
        /// <summary>Each loaded sequence's "loopstart" and "loopend" text keys (StateSkill's loop, below 0 none), by sequence id.</summary>
        public readonly Dictionary<int, (float Start, float End)> LoopKeys = new();
        /// <summary>Each loaded sequence's height off the ground (its "HeightFromGround_" text key, GameObject m_unk_108,
        /// <see cref="Ms2.Ui.Skills.SkillHit.HeightFromGround"/>), by sequence id; a sequence without one is not kept.</summary>
        public readonly Dictionary<int, float> Lift = new();
        /// <summary>The kfm's Damg_C sequence id (the hit state's get-up), -1 for none, -2 until looked up.</summary>
        public int GetUpId = -2;
        /// <summary>The clips a worker read for the model (<see cref="ClipData"/>, null for a sequence whose kf is not in the
        /// pack), kept for the model's life: a clip made for one route (baked or not) still has its read for the other;
        /// null when the model was read on the main thread.</summary>
        public Dictionary<int, ClipData> Clips;   // the clips the model prep's workers read (null for a kf it lacks)
        /// <summary>For a model read on the main thread (a row no prep had, spawned in play): its clips read by a worker from
        /// the spawn on (<see cref="ReadClips"/>), taken as <see cref="Clips"/> by the first clip made once it is done; until
        /// then a first play reads its clip in its frame as before.</summary>
        public Task<ClipSet> ClipRead;
        /// <summary>The nif's own controllers that go on beside the sequences (<see cref="FreeControllers"/>; the ghost stump's
        /// bats), null for none; read with <see cref="Clips"/>.</summary>
        public KfAnimation Free;
        /// <summary>The model in the engine's pose player (<see cref="NativePoses"/>), its clips added as their kfs are read; null
        /// when that route is off.</summary>
        public AnimBake Live;
        /// <summary>The off-screen gate's reach under <see cref="Free"/>.</summary>
        public float FreeReach;
        /// <summary><see cref="Free"/> as the clip every body's second player plays, made by the first.</summary>
        public Godot.Animation FreeClip;
    }

    /// <summary>The model's get-up sequence (Damg_C) id, -1 when the kfm has none; looked up once per model.</summary>
    static int GetUpId(Model m)
    {
        if (m.GetUpId == -2) m.GetUpId = m.Kfm.ByName(Ms2.Net.Replay.NpcHitState.GetUpSequence)?.Id ?? -1;
        return m.GetUpId;
    }

    static ulong lastEntityId;     // the last body's entity id (Inst.EntityId)

    sealed class Inst
    {
        public Node3D Root, Visual; public AnimationPlayer Player; public Model Model;
        public int NpcId, Life, Moves;
        /// <summary>GameObject::GetEntityID (@0x14123c460): the body's own entity id, given at its creation and never taken by
        /// another body. The boss music tracker is keyed by it (CNpc::vfunc_10, unit_14108e1e0_npcactorandvibrate.cpp:534), so a
        /// removed body still on its stay and a new npc of the same object id are two entries.</summary>
        public ulong EntityId = ++lastEntityId;
        /// <summary>The sight band's last result for the npc (PCBase m_unk_c0c) and the alpha it set (1 when it set none).</summary>
        public readonly Ms2.Ui.SightMemo Sight = new();
        public readonly List<MeshInstance3D> SightMeshes = new();   // the meshes the edge fade sets (NodeFade.SetCached)
        /// <summary>GameObject m_fScaleAC, the scale GameObject::vfunc_9 sets the made actor to (gameobject.cpp:240): the row's
        /// m_model.m_fScale, or a FieldAddPet's scale when it is not 1 (SetScaleAC, scenestategame.cpp:9701-9702).</summary>
        public float ScaleAc = 1f;
        /// <summary>The npc row's model scale (m_spNpcData's m_model.m_fScale), the base of a pet's scale rate (<see cref="ScaleRateOf"/>).</summary>
        public float RowScale = 1f;
        public Godot.Vector3 Target; public float TargetYaw; public float Yaw;   // Yaw: vfunc_20's z, turning toward TargetYaw (SetYaw)
        public int Sequence = -1; public string Playing = "";
        public short AnimKey;                     // m_nDE8: the last sync block's sequence key, 0 until one came (CNpc ctor, :509)
        public string OwnerEffect = "";           // m_strEC8: the owner effect (NpcNotice mode 1)
        public int OwnerActor, OwnerEffectId;     // m_nEC0: the pc the effect sits on (a boss block's owner actor); m_nEC4: the kept effect
        public Node3D OwnerNode;                  // the pc node the kept effect hangs on
        public int KeepEffectId;                  // m_nE54: the row's keep effect, kept from CNpc::vfunc_10 until death or removal
        public Node3D ModelNode;                  // the body's Model node (the hp bar's Eff_UI anchor), null on a placeholder
        public StaticBody3D TerrainBox;           // CNpc m_pD68: the terrain_physx body box, released at the death and the removal
        public StaticBody3D Capsule;              // m_unk_150: the controller capsule, group 4 alive, 5 dead or capsule-ignored
        public int CapsuleGroup = -1;             // the capsule's group as vfunc_126 last set it (Ms2.Ui.NpcControllerGroup)
        public bool CapsuleIgnore;                // the row's capsule ignore, a solid prop or a pet: vfunc_126 never gives group 4
        public string Kfm;                        // m_strED8: the kfm the actor loads (the row's, or NpcNotice mode 2's)
        public int RideOwner;                     // m_nF20: the actor the npc rides on (NpcRide mode 1, a boss's FieldAddNpc), 0 for none
        public long AccumDamage;                  // m_nEE0: the accumulated damage (NpcRide mode 0, FieldAddNpc's damaged hp bar tag)
        public Godot.Vector3 Velocity;            // m_posD40: the last block's velocity, added to the position every frame (CNpc::vfunc_53)
        public Ms2.Net.Replay.NpcStepGround Step; // the ground under a climbing or falling block's line, made at the first such block
        public float Lifted;                      // how far the root is drawn over the block's line (Step), 0 on the line
        public Godot.Vector3 LiftedAt;            // the root's point when Lifted was set: a root moved by anything else is back on its line
        public Ms2.Net.Replay.SmoothOffset Smooth; // a block's small step drawn away over a tenth of a second (NpcPlayout), client space
        public bool Eases;                        // a dead body: eased toward the block position, no velocity
        public bool HeldForTalk;                  // the own pc asked this npc to talk: no walk until the next block (NpcTalkRange.Step)
        public readonly Ms2.Net.Replay.NpcJumpArc Arc = new();   // m_unkDB0: the jump arc a -2/-3 block starts
        public readonly Ms2.Ui.Skills.NpcSpawnState Spawn = new();   // StateSpawn (0x11): the hide, the spawn point's sequence, then idle
        public Func<string, float> SequenceLength;                   // GetAnimationDuration on this body, made on the first spawn
        public float RowAniSpeed = 1f, BuffA8 = 1f, BuffRatio = 1f;   // the row's anispeed; the buff list's scale multiplier (m_fScaleA8) and the eased scale ratio
        public readonly Ms2.Ui.Skills.NpcRegenState Regen = new();   // StateRegen (0x17): the hide, Regen_A, the regen effect and line, then idle
        public float AniSpeed = 1f, TurnCap;      // the Run_ speed (the row's anispeed times ScaleRateOf) and rotationSpeed (the turn cap, degrees per second)
        public bool Placeholder, Dead;
        /// <summary>In play, a row with no model yet: its prep's workers read and decode the model while the npc waits hidden
        /// (<see cref="BodyLoadingHideReason"/>) with an empty stand-in body; <see cref="ArrivedBodies"/> builds the body.</summary>
        public ModelPrep Pending;
        /// <summary>The last named play asked while the body was pending (a spawn point's, a regen or a cast sequence), played
        /// when the body comes.</summary>
        public string PendingPlay;
        public float PendingSpeed = 1f;
        public bool PendingForce;
        /// <summary>When the npc's add came (timestamp and the layer's frame), for the wait's measure.</summary>
        public long PendingSince, PendingFrame;
        /// <summary>When its model was ready and the body began to wait for its spawn effects (0: it did not).</summary>
        public long SpawnWaitSince, SpawnWaitFrame;
        /// <summary>The row's keep and create effects, started with the body rather than on the hidden stand-in.</summary>
        public bool PendingRowEffects;
        /// <summary>A death shown while the body was pending (<see cref="Die"/>): its dead effect and sound come with the body,
        /// on the model's Scene Root as on a built body, not on the hidden stand-in.</summary>
        public bool PendingDeathShow;
        public bool QuestMasked;                  // m_nEB8: the field's quest mask table has a mask for the npc (CNpc init, :2106)
        public bool OptionHidden;                 // CPet::vfunc_53 (:293-297): FUN_140b10150 held at the last once-a-second check (the pet options)
        public double NextOptionCheck;            // CPet m_timer1030 (:291): the next check, in Now seconds
        public int HideReasons;                   // PCBase m_unk_c08: the hide reasons the npc root's visibility follows (bit 5: the quest mask)
        public CameraExtraSources.Source CameraSource;   // the row's pull on the own player's camera (checkCameraDistance); null for none
        public NpcRow BossRow;                    // a boss's row (CNpcData::IsBoss), whose distances drive the field's boss music; null otherwise
        public string DeadAction;                 // m_strED0: the death sequence picked at spawn (CNpc init, :539), or again by the death push
        public Ms2.Ui.Skills.SkillPush? PushSkill;   // m_spSkillRow: the last cast's or splash's record below 0 (its level's push), null for none
        public int PushDirection = 3;             // m_nD80: that record's attack direction (3 in the CNpc ctor)
        public System.Numerics.Vector3 PushRight = System.Numerics.Vector3.UnitX, PushForward = System.Numerics.Vector3.UnitY;   // m_unkD88: the last cast's hit basis
        public Rid PushBody;                      // m_pD60: the death push's box while it flies (NpcDeathPush), released once it rests
        public bool Pushed;                       // m_pD60 set: the body follows its push box, not the moves, until it goes
        public float PushHalfHeight;              // half the collision height: the box centre is that far over the npc's point
        public long PushMade, PushSlowSince = -1; // the throw's time and the time it went slow (ms, NowMs)
        public float PushGravity;                 // the field's gravity down at the throw (units/s²)
        public bool PushBouncy;                   // the push box's bounce is on (it may close on a contact at the bounce threshold)
        public PhysicsDirectBodyState3D PushState;   // the push box's direct state, read each frame it flies
        public string DeadAnim;                   // StateDeadNPC m_strAnim: the death sequence the dead state plays
        public SequencePass DeadPass;             // the death sequence's first pass: its EndOfSequence sets m_bFinished once
        public bool DeadPassing;                  // the death sequence plays and its first pass is not over
        public bool LiftDropped;                  // the dead state played a sequence the model lacks: m_unk_108 went to 0
        public bool DeadFinished;                 // StateDeadNPC m_bFinished: the death sequence reached its end
        public int CorpseEffectId;                // StateDeadNPC m_nEffect: the row's corpseEffect kept in the dead state
        public long Exp;                          // m_nE60: the exp the own PC got for this npc, shown when its death sequence ends
        public float Height = 150;                // the top of the body over the root: HeightBase over the buff's scale ratio
        public float HeightBase = 150;            // the row's capsule height over the model scale, before the buff
        public long HpCur, HpMax;                 // the npc's stat pair (FieldAddNpc, then the Stat packets)
        /// <summary>CNpc::vfunc_78 (@0x14108fdc0, unit_14108e1e0_npcactorandvibrate.cpp:675): FieldAddNpc's level (m_nE58,
        /// FUN_14174a580, scenestategame.cpp:3562) as an unsigned short, the row's level when that is 0.</summary>
        public int Level;
        public long HpPrev;                       // the HP stat's current before its last change (FUN_141670a60(4), m_unk_508): 0 at spawn (pcbase.cpp:799)
        public long AttackSpeed;                  // the attack speed stat's current value (FUN_141670a00(0xd)): FieldAddNpc's, then the Stat packets'
        public float MoveRate = Ms2.Net.Replay.MoveSpeedRate.Pc(0);   // PCBase::vfunc_96: calc_msiR of the movement speed stat (0xe), 0 until a Stat packet sets it
        public Ms2.Net.Replay.NpcWalkRate Walk;   // the walk state's kept rate pair (StateWalkNPC +0x40/+0x44)
        public string LastCastSequence;           // StateSkill m_strSequence: the last cast's sequence name (FUN_1417f0940 :2246)
        public float CastSpeed = 1f;              // StateSkill m_fSpeed: the cast's motion speed (GetMotionSpeedScale)
        public readonly Ms2.Ui.Skills.NpcCastLoop CastLoop = new();   // StateSkill m_nRepeat and the loop keys of the cast sequence
        public Ms2.Net.Replay.AlphaFade? Fade;    // the running spawn or removal fade (GameObject::vfunc_40), null for none
        public List<MeshInstance3D> FadeMeshes;   // the body's marked meshes the fade sets, collected at its start
        public double RemovedAt;                  // the layer time OnFieldRemoveNpc took it out of the field
        public int RemovedId;                     // the object id it had in the field
        public bool Battle;                       // PCBase m_unk_160 (vfunc_65): the battle emotion (SetEmotion)
        public ShaderMaterial HpMat;                 // a replay's stand-in quad
        public Node3D HpBarNode;                     // that quad's node (CombatLayer.HpBar), kept so a buff scale moves it without a lookup
        public World.NpcHpBar Bar;                  // a live field's movie bar
        public World.FieldNpcs.Placed Talk;   // the npc as the talk finds it (WorldService::FindNpcById by object id)
        public Func<Godot.Vector3> Anchor;        // the Eff_UI point (vfunc_10), in world space
        public readonly Ms2.Ui.Skills.NpcVibrate Vibrate = new();   // m_vibrate (+0xe18)
        public Godot.Vector3 VisualBase;          // the body's place under the root, which the shake moves off and back to
        public readonly Ms2.Ui.Skills.ColorBoost Boost = new();   // PCBase m_colorBoost
        public Ms2.Ui.FaceEmotion Face;           // PCBase's face emotion (m_spD10, m_sp638) on the body, null on a placeholder
        public readonly Ms2.Net.Replay.TextKeyReader FaceKeys = new(); // PCBase::TextKeyEvent emo_ cursor on the npc's active sequence
        public int FaceKeySeq = -1;               // sequence id FaceKeys is tracking (-1: none)
        public Ms2.Net.Replay.PcEffectKeys EffectKeys; // PCBase::TextKeyEvent effect_ / ani_eff_ keys (m_vecD28), made by the first one
        public List<ShaderMaterial> BoostMaterials;                // the body's character-shader materials, gathered on the first boost
        public readonly BoostMaterials.Watch BoostWatch = new();   // swaps under the body (and unattributed ones)
        public int BoostSwaps;                    // BoostWatch.Stamp when BoostMaterials was gathered (a later swap gathers again)
        public int[] AnchorBones;                 // the skeleton's bone per <nodeCollisions> row (-1: none), found on the first hit
        public Ms2.Ui.Skills.HitBox[] PartBoxes;  // the <nodeCollisions> rows' posed boxes for the area pick (CNpc m_arrE68)
        public Ms2.Net.Replay.NpcGroundPoint GroundPoint; // PCBase::FUN_141678710 (m_pos9ac): the ground under the npc, read again when it moves
        public ulong PartsFrame = ulong.MaxValue; // the process frame PartBoxes were posed in (the picks of one frame share it)
        public int PartsCount;                    // PoseParts's result in that frame
        byte state;
        /// <summary>
        /// GetCurStateId(): the sync blocks' state (ApplySyncBlock), 0x10 on a cast, 0xc dead. A change to another state leaves
        /// StateSummonRevive in the call, as CStateManager::ChangeState runs the old state's vfunc_5 before the new one's vfunc_4
        /// (statemanager.cpp:301, :311), so a 0x30 control later in the same frame enters it anew (<see cref="PetReviveStep"/>).
        /// </summary>
        public byte State
        {
            get => state;
            set
            {
                if (value != Ms2.Net.Replay.PetReviveState.StateId) Revive.LeaveNow();
                if (value != Ms2.Net.Replay.PetExpireState.StateId) Expire.LeaveNow();
                state = value;
            }
        }
        /// <summary>A pet (FieldAddPet, a CPet): it also has StateSummonRevive (<see cref="Ms2.Net.Replay.NpcStates.BlockEntersPet"/>).</summary>
        public bool Pet;
        /// <summary>The pet's owner pc (FieldAddPet's owner id).</summary>
        public int PetOwner;
        /// <summary>CPet::GetKind (m_nKind): the object id of the pc taming the pet, 0 for none (<see cref="SetPetKind"/>).</summary>
        public int PetKind;
        public Ms2.Net.Packets.FieldAddPet PetAdd;   // the FieldAddPet this pet was made from (its name, for the tag)
        public bool TamingMax;                       // CPet IsTamingPointMax: the tag carries the tamed prefix
        /// <summary>The pet's StateSummonRevive timer, and whether the state was entered (<see cref="PetReviveStep"/>).</summary>
        public readonly Ms2.Net.Replay.PetReviveState Revive = new();
        /// <summary>The pet's StateSummonExpire timer (<see cref="PetExpireStep"/>).</summary>
        public readonly Ms2.Net.Replay.PetExpireState Expire = new();
        /// <summary>StateSummonRevive::vfunc_9's sequences, found on its first frame: Tired_A's id (-1: none) and the IDLE action's
        /// (vfunc_123(0)'s names, FUN_14166de90's key 0 list).</summary>
        public int ReviveTiredSeq = -2;
        public int[] ReviveIdleSeqs;
        /// <summary>StateIdlePet's sub-state m_n10 (1, 0x10 after a skill use, 0x11 after the tomb hit).</summary>
        public int PetSub = 1;
        /// <summary>A pet voice line was given (its state is kept by <see cref="World.NpcEmoticons.PetVoiceLine"/>).</summary>
        public bool PetVoiced;
        /// <summary>The body's sequence ids of the SKILL action (0x43), read at the first skill sub-state.</summary>
        public int[] PetSkillSeqs;
        public Ms2.Net.Replay.StunState Stun;     // StateStun (0x12), made at the first stun buff entry; kept across entries as the client's is
        public string StunAnimation;              // the list's m_motion.m_strStunAnimation (additionalcli_2.cpp:830), StateStun sub 0x46's
        public bool StunPaused;                   // GameObject::FUN_14123d7a0("stun", 1): the body's animation paused (sub 0x41)
        public double PausedAt;                   // the layer time the sequence's clock stands at while StunPaused (ShiftClock)
        public bool PausedPlaying;                // the pause stopped a playing player: the resume plays it on
        public int StunPlays;                     // the StateStun plays already put on the body
        public Ms2.Net.Replay.SequenceEndClock SeqEnd;   // the played sequence's "end" key on the layer time (EndOfSequence), from Play
        public ushort Serial;                     // m_nDAC: the last block's state serial (0 at spawn, CNpc init :473)
        public readonly Ms2.Net.Replay.NpcHitState Hit = new();   // StateHitNPC (0xd): the lift arc, the stay and the get-up
        public byte TalkPhase;                    // StateTalkNpc's phase (m_n10) while State is the talk state: 0x48 talking, 0x49 not
        public Ms2.Formats.World.SkillMotion Cast; // the head of PCBase m_unk_8e8: the cast record's motion (GetMotionData)
        public long CastUid; public int CastMotion = -1;   // the record's cast uid and motion index, as FUN_141673bf0 finds it
        public int CastSeq = -1;                  // the cast's sequence id as played here; -1 when the body has none
        public bool CastLast;                     // CSkillRecord::FUN_141759e40: the record's motion is the level's last
        public double CastEnded = -1;             // StateSkill m_fStartTime once the sequence ended (EndOfSequence); -1 while it plays
        public double PlayEnds;                   // the layer time the sequence Play last started ends its first pass
        public bool PlayLoops;                    // that sequence's kf loops (it plays on past PlayEnds)
        public double PlayedAt;                   // the layer time the player last started or sought a sequence, at PlaySpeed
        public float PlaySpeed = 1f;
        public Skeleton3D Skel;                   // the body's skeleton, and its child count when built (the gate's MayStop)
        public int SkelChildren;
        public BakedPlayer Baked;                 // the body on the baked route (Settings.BakedNpcAnimation), null on the skeleton's
        public double ChangedAt;                  // the layer time its player last played, sought or changed sequence (SyncBaked)
        public bool PoseFreeDone;                 // PoseFreeAhead found every clip of its player copied, and none has changed since (SyncBaked clears it)
        public Ms2Godot.Look.FaceTexture FaceTex; // the face's texture layer on the body (moved to the bake's materials with it)
        public long ResyncAt = -1;                // the layer frame its player is read again at (SyncBaked), -1 when none is due
        public Func<bool> MayStop;                // made once per npc: MayStop(this)
        public Node3D EffectUi;                   // PCBase m_spC40: the trigger's effect nif on the Eff_UI node (FUN_141678ad0)
        public TriggerEffectNif EffectUiOf;       // its packet entry (scale, z rotation)
        public Transform3D EffectUiAt;            // the model's global transform it was placed for
        public Xform EffectUiRoot;                // the nif root's own transform, whose rotation and scale the attach replaces
    }

    /// <summary>
    /// WorldService::FUN_141bcfff0 (worldservice_1.cpp:5872): the spawn state's sequence for a spawn id, from the field's
    /// spawn points (<see cref="Ms2.Formats.World.FieldSpawnPoints.Find"/>); null when the field has no such point.
    /// </summary>
    public Func<int, string> SpawnAnimation = _ => null;

    /// <summary>The CRT rand() the death pick draws from (0..0x7fff).</summary>
    public Random Rand = new();
    readonly Func<int> crtRand;
    /// <summary>s_random's Tausworthe stream for the hit sound table's pick (HitSoundTable.Get); the field's tombs draw from
    /// it too (<see cref="RemoteLayer.HitSoundRand"/>), as the client has one s_random.</summary>
    readonly Func<uint> hitSoundRand;
    internal Func<uint> HitSoundRand => hitSoundRand;
    /// <summary>The game time (CMainSystem::GetGameTime) the npcs' shakes run on, in seconds: <see cref="Process"/>'s sum.</summary>
    public float Now;

    readonly PackSet packs; readonly ModelBuilder mb; readonly NpcTable table; readonly Node3D parent;
    EmotionTable emotions;                  // CEmotionManager::GetNpcTable (CNpc::vfunc_70), read on the first body
    Dictionary<string, string[]> actions;   // table/pcactiondata.xml group 0 (an npc's vfunc_57), read on the first talk
    readonly Dictionary<int, Model> models = new();
    readonly Dictionary<(int, string), Model> changedModels = new();   // NpcNotice mode 2's kfm models, by row id and kfm
    readonly Dictionary<int, Inst> inst = new();

    /// <summary>UserMaid mode 4 for this npc: its name tag is dirty (UIHudEntity::Entity::FUN_140f48d80, maidmanager.cpp:171-177).</summary>
    public void MarkTagDirty(int objectId)
    {
        if (inst.TryGetValue(objectId, out var i) && i.Root != null) Tags?.MarkNpcDirty(i.Root);
    }
    readonly Dictionary<int, int> lives = new();
    public int Spawned, NoRow, NoModel, SequencesPlayed, SequencesMissing, WalkReplays;
    public readonly HashSet<string> MissingModels = new();
    public int Count => inst.Count;
    /// <summary>Whether an npc of the object id is in the field.</summary>
    public bool Contains(int id) => inst.ContainsKey(id);
    public CombatLayer Combat;
    /// <summary>The npcs' name tags (the movie tag); none when null.</summary>
    public LiveNameTags Tags;
    /// <summary>The live field's head bars (the uihpbar movie); null in a replay, whose bars stay the stand-in quads.</summary>
    public LiveHpBars Bars;
    public int Deaths, NoDeathSequence;
    /// <summary>
    /// StateDeadNPC::EndOfSequence (@0x1417c3140, statedead.cpp:291): the death sequence of an npc that holds exp
    /// (FUN_141094e20 > 0) ended; MyPC::FUN_1415294f0 (mypc.cpp:2858) sets the npc's exp and FlushDamageText (@0x141093910)
    /// shows it on the npc (FUN_141912a80 type 0) and zeroes it. The npc and its exp.
    /// The exp orb (CGetExp::AddEffect) follows from this callback (ExpOrbLayer). CDPSMeterSystem::AddExp has nothing to
    /// port: it returns unless that log records (IsRecording, dpsmetersystem.cpp:1216), and only the developer DPS dialog
    /// starts it (StartRecord, UIDPSDialog, uidpsdialog.cpp:146). Both are developer-only (the dialog's movie ships only in
    /// GfxDebug.m2d, not in the retail KMS2 or GMS2 data; the log writes Win32 tool files); the retail damage meters
    /// (individual 0x4edf, party 0x4e8c, chaos 0x4f23) are ported over the battle record manager.
    /// </summary>
    public Action<World.FieldNpcs.Placed, long> ExpShown;

    /// <summary>OnFieldAddNpc's CQuestNavigator::NotifyAddNpc (the npc made) and OnFieldRemoveNpc's NotifyRemoveNpc (its
    /// object id, before the npc is freed).</summary>
    public Action<World.FieldNpcs.Placed> Added;
    /// <summary>The field's skill effect preload, which takes each added npc's skills (<see cref="EffectPreload.AddNpc"/>).</summary>
    public EffectPreload Preload;
    /// <summary>The field's COptimizer update switch: boss npcs enter and leave its suppressor set (CNpc::vfunc_10 / vfunc_14).</summary>
    public Ms2.Ui.Hud.OptimizerUpdate Optimizer;
    public Action<int> Removed;

    /// <summary>The npcs of the field as the talk finds them, dead or not.</summary>
    public IEnumerable<World.FieldNpcs.Placed> All => inst.Values.Where(x => x.Talk != null).Select(x => x.Talk);

    /// <summary>OnExpUp with this npc's object id: CNpc::FUN_141094df0 (@0x141094df0) adds the gain to the npc, dead or
    /// not; false when there is no npc of the id (WorldService::FindNpcById null), and the own PC shows it.</summary>
    public bool AddExp(int id, long exp)
    {
        if (!inst.TryGetValue(id, out var i)) return false;
        i.Exp += exp;
        return true;
    }

    // kfm name (lower case) -> its entry in the Npc pack; the folder layout differs by id range (NN/NN/NNNNNNNN or NN/NNNNNNNN)
    readonly Dictionary<string, string> kfmEntries = new();

    public NpcLayer(PackSet packs, ModelBuilder mb, NpcTable table, Node3D parent)
    {
        this.packs = packs; this.mb = mb; this.table = table; this.parent = parent;
        crtRand = () => Rand.Next(0x8000);
        hitSoundRand = new Ms2.Quest.QuestRandom(unchecked((int)System.Environment.TickCount64 + Random.Shared.Next(0x8000))).Next;
        foreach (var e in packs.List(NpcArchive))
            if (e.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)) kfmEntries[Path.GetFileNameWithoutExtension(e).ToLowerInvariant()] = e;
        if (!mb.TextureArchives.Contains(NpcArchive)) mb.TextureArchives = mb.TextureArchives.Prepend(NpcArchive).ToArray();
    }

    static Godot.Vector3 G(System.Numerics.Vector3 p) => new(p.X, p.Z, -p.Y);
    static System.Numerics.Vector3 P(Godot.Vector3 g) => new(g.X, -g.Z, g.Y);

    /// <summary>The field's npc ground (<see cref="NpcGroundSpace"/>: the server's colliders and placed cubes, fluids left
    /// out) as <see cref="Ms2.Net.Replay.NpcStepGround"/> reads it, client space; the space is looked up again when the field's
    /// is gone.</summary>
    sealed class StepProbe : Ms2.Net.Replay.INpcGroundProbe
    {
        readonly Node3D parent;
        NpcGroundSpace space;
        public StepProbe(Node3D parent) => this.parent = parent;

        public bool Down(float x, float y, float top, float bottom, out float z)
        {
            z = 0f;
            if (space == null || !GodotObject.IsInstanceValid(space)) space = NpcGroundSpace.Of(parent.GetWorld3D());
            if (space == null) return false;
            var xf = parent.GlobalTransform;
            if (space.Hit(xf * new Godot.Vector3(x, top, -y), xf * new Godot.Vector3(x, bottom, -y)) is not { } at) return false;
            z = (xf.AffineInverse() * at).Y;
            return true;
        }
    }
    StepProbe stepProbe;

    /// <summary>The npc's point on its block's line: the root less the step lift drawn over it.</summary>
    static Godot.Vector3 OnLine(Inst i)
    {
        var at = Base(i);
        return i.Lifted != 0f && at == i.LiftedAt ? at - new Godot.Vector3(0, i.Lifted, 0) : at;
    }

    /// <summary>The npc's own point: the root less the step drawn away (<see cref="Inst.Smooth"/>).</summary>
    static Godot.Vector3 Base(Inst i) => i.Smooth.Offset == System.Numerics.Vector3.Zero ? i.Root.Position : i.Root.Position - G(i.Smooth.Offset);

    /// <summary>A placing block's step is drawn away while the playout runs, for a block that only moves the npc.</summary>
    bool Smooths(Inst i, Ms2.Net.Packets.NpcSync b) => playout != null && playout.Clock.Delay > 0 && PlayoutEligible(i, b);

    /// <summary>
    /// Where the client puts an npc from a packet position: CSceneStateGame::OnFieldAddNpc (@0x141718cf0) and
    /// CNpc::ApplySyncBlock (@0x1410918e0) both raise the packet z by <see cref="World.FieldNpcs.PacketLift"/> before placing it.
    /// </summary>
    static Godot.Vector3 Placed(System.Numerics.Vector3 p) => G(p) + new Godot.Vector3(0, World.FieldNpcs.PacketLift, 0);

    Model ModelFor(NpcRow row)
    {
        if (row == null) return null;
        if (models.TryGetValue(row.Id, out var m)) return m;
        // a field row spawned before its prep's turn: the prep's model and pixels (the spawn's build takes them)
        if (prepByRow.TryGetValue(row.Id, out var p)) { PrepTakenBySpawn++; return TakePrep(p, false); }
        MainThreadModelReads++;
        return models[row.Id] = LoadModel(row, row.Kfm);
    }

    /// <summary>The model of a kfm other than the row's (NpcNotice mode 2), with the row's dummies; null when the kfm is not in
    /// the npc models.</summary>
    Model ModelFor(NpcRow row, string kfm)
    {
        if (row == null) return null;
        if (string.Equals(kfm, row.Kfm, StringComparison.OrdinalIgnoreCase)) return ModelFor(row);
        var key = (row.Id, kfm.ToLowerInvariant());
        if (changedModels.TryGetValue(key, out var m)) return m;
        MainThreadModelReads++;
        return changedModels[key] = LoadModel(row, kfm);
    }

    Model LoadModel(NpcRow row, string kfmName)
    {
        Model m = null;
        try
        {
            string kfmEntry = kfmName != null && kfmEntries.TryGetValue(kfmName.ToLowerInvariant(), out var ke) ? ke : null;
            if (kfmEntry != null)
            {
                string folder = kfmEntry[..kfmEntry.LastIndexOf('/')];
                var kfm = KfmFile.Load(packs, NpcArchive, kfmEntry);
                string nif = KfmFile.Resolve(kfmEntry, kfm.Nif);
                if (packs.Exists(NpcArchive, nif))
                {
                    m = new Model { Data = mb.LoadModel(NpcArchive, nif), Kfm = kfm, Folder = folder, Row = row, KfmEntry = kfmEntry };
                    // its clips are read by a worker from here, not in the frame of each sequence's first play (a first cast)
                    var md = m.Data;
                    var live = m.Live = NativePoses.On ? AnimBake.MakeLive(md, kfm.Root) : null;
                    companionKeys.TryGetValue(KfCompanionKeys.XmlEntry(kfmEntry), out var companion);
                    m.ClipRead = Task.Run(() =>
                    {
#if MS2_TESTHOOKS
                        SpawnClipHold.Wait();
#endif
                        var set = ReadClips(kfmEntry, folder, md, kfm, companion, live);
                        Interlocked.Increment(ref spawnClipReadsDone);
                        return set;
                    });
                }
            }
        }
        catch (Exception ex) { GD.PushWarning($"npc {row.Id} {kfmName}: {ex.Message}"); }
        if (m == null) MissingModels.Add(kfmName ?? "?");
        return m;
    }

    readonly Dictionary<string, Dictionary<string, List<(double time, string text)>>> companionKeys = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The model's kfm companion xml keys by kf name (<see cref="KfCompanionKeys"/>), read once per kfm; null for none.</summary>
    Dictionary<string, List<(double time, string text)>> CompanionKeys(Model m)
    {
        if (m.KfmEntry == null) return null;
        string x = KfCompanionKeys.XmlEntry(m.KfmEntry);
        if (companionKeys.TryGetValue(x, out var map)) return map;
        map = null;
        try { if (packs.Exists(NpcArchive, x)) map = KfCompanionKeys.Parse(Ms2.Formats.Text.PackXml.Parse(packs.Read(NpcArchive, x))); }
        catch (Exception ex) { GD.PushWarning($"npc keys {x}: {ex.Message}"); }
        return companionKeys[x] = map;
    }

    /// <summary>The model's clip of <paramref name="seqId"/>, built once from its kf with the sequence's end, keys, loop keys
    /// and reach; null when the model lacks it. <paramref name="baked"/>: for a body on the baked route, the clip with no bone
    /// track (<see cref="PoseFree"/>); while the model has no full clip of it, only that one is built and no bone is sampled
    /// (the bake draws the pose).</summary>
    Godot.Animation Anim(Model m, int seqId, bool baked = false)
    {
        if (m.Anims.TryGetValue(seqId, out var a)) return baked && a != null ? PoseFree(m, seqId, a) : a;
        if (baked && m.PoseFree.TryGetValue(seqId, out var c)) return c;
        a = BuildAnim(m, seqId, !baked);
        if (!baked || a == null) return m.Anims[seqId] = a;
        return m.PoseFree[seqId] = a;
    }

    /// <summary>Clips built with their bone tracks (for checks: a baked body builds none).</summary>
    public static int BoneClipsBuilt;
    /// <summary>Clips made (for checks: a clip made in a covered frame is not made again at its first play).</summary>
    public static int ClipsMade;
    /// <summary>Clips whose kf the main thread read (none the model prep read first).</summary>
    public static int MainThreadClipReads;

    /// <summary>A sequence's clip as read from its kf, without an engine object (a worker may read it,
    /// <see cref="ReadClip"/>): the kf, the off-screen reach under it, its end and text keys (the kfm's companion xml's
    /// joined), its loop keys, and whether it holds its last frame.</summary>
    sealed class ClipData
    {
        public KfAnimation Kf;
        public float Reach;
        public (double EndKey, double Duration, bool Loops) Ends;
        public List<(double time, string text)> Keys;
        public (float Start, float End) LoopKeys;
        public float Lift;
        public bool HoldsLast;
    }

    Godot.Animation BuildAnim(Model m, int seqId, bool bones)
    {
        ClipData c;
        if (m.ClipRead is { IsCompleted: true }) TakeClipRead(m);
        // a prepped model's clips were read by a worker (NpcLayer.Prep): the clip is made from that read
        if (m.Clips != null && m.Clips.TryGetValue(seqId, out c)) return MakeClip(m, seqId, c, bones);
        var seq = m.Kfm.ById(seqId);
        if (seq == null) return null;
        MainThreadClipReads++;
        try { c = ReadClip(packs, mb.Spec, m.Folder, m.Data, m.Kfm.Root, seq, CompanionKeys(m), m.Live, fill: true); }
        catch (Exception ex) { GD.PushWarning($"kf {ClipEntry(m.Folder, seq)}: {ex.Message}"); return null; }
        return MakeClip(m, seqId, c, bones);
    }

    /// <summary>Clip reads a worker finished for models read on the main thread (<see cref="Model.ClipRead"/>; for checks).</summary>
    public static int SpawnClipReadsDone => Volatile.Read(ref spawnClipReadsDone);
    static int spawnClipReadsDone;
#if MS2_TESTHOOKS
    /// <summary>For checks: a spawn's worker clip read (<see cref="Model.ClipRead"/>) waits on this before it reads. Set (the
    /// default) it reads at once; a check resets it to fix the order of a first play and the worker's read, and sets it again.</summary>
    internal static readonly System.Threading.ManualResetEventSlim SpawnClipHold = new(true);

    /// <summary>For checks: whether the npc's model has its clips from a worker read (the spawn's, done or taken, or the prep's).</summary>
    internal bool WorkerClipsDone(int id) =>
        inst.TryGetValue(id, out var i) && i.Model is { } m && (m.ClipRead?.IsCompleted ?? m.Clips != null);
#endif

    /// <summary>The model's finished worker clip read (<see cref="Model.ClipRead"/>) as its <see cref="Model.Clips"/>, its
    /// warnings pushed; a clip read on the main thread meanwhile stays made.</summary>
    void TakeClipRead(Model m)
    {
        var t = m.ClipRead;
        m.ClipRead = null;
        if (!t.IsCompletedSuccessfully) { GD.PushWarning($"npc {m.Row?.Id} clips: {t.Exception?.InnerException?.Message}"); return; }
        var set = t.Result;
        foreach (var w in set.Warnings) GD.PushWarning(w);
        if (set.Companion != null) companionKeys.TryAdd(set.CompanionEntry, set.Companion);
        m.Clips = set.Clips;
        m.Free = set.Free;
        m.FreeReach = set.FreeReach;
        ListKeyEffects(m);
    }

    static string ClipEntry(string folder, KfmFile.Sequence seq) => KfmFile.ResolveIn(folder, seq.KfPath);

    /// <summary>The sequence's clip data from its kf (null when the kf is not in the pack), moving what lies under the kfm's model
    /// root <paramref name="root"/> only (<see cref="KfAnimation.On"/>); no engine call, so a worker may read it. Throws what the kf's load throws.</summary>
    /// <param name="live">the model in the engine's pose player, which takes the clip too (<see cref="AnimBake.AddClip"/>); null for none</param>
    static ClipData ReadClip(PackSet packs, NifSpec spec, string folder, ModelData md, string root, KfmFile.Sequence seq,
        Dictionary<string, List<(double time, string text)>> companion, AnimBake live = null, bool fill = false)
    {
        string entry = ClipEntry(folder, seq);
        if (!packs.Exists(NpcArchive, entry)) return null;
        var bytes = packs.Read(NpcArchive, entry);
        var kf = KfAnimation.Read(spec, bytes, seq.Name).On(md, root);
        live?.AddClip(seq.Id, bytes, seq.Name, fill);
        var c = new ClipData { Kf = kf, Reach = World.OffscreenAnimation.Reach(md, kf) };
        // the kf's keys with the kfm's companion xml's (NiTextKeyExtraData::LoadBinary): its "end" key may be there,
        // the first one in that order; then in time order once, as the sequence throws them, so a cast walks them
        // without sorting
        var keys = KfCompanionKeys.Join(kf.TextKeys, seq.KfPath, companion);
        c.Ends = (Ms2.Net.Replay.SequenceEndClock.EndKey(keys), kf.Duration, kf.Cycle == 0);
        c.Keys = Ms2.Net.Replay.CastAttackKeys.SortByTime(keys);
        // StateSkill's loop keys, from the same joined keys: most looping npc cast motions keep theirs in the companion xml
        c.LoopKeys = (Ms2.Ui.Skills.NpcCastLoop.KeyTime(keys, Ms2.Ui.Skills.NpcCastLoop.LoopStartKey),
            Ms2.Ui.Skills.NpcCastLoop.KeyTime(keys, Ms2.Ui.Skills.NpcCastLoop.LoopEndKey));
        // the sequence's height off the ground (AnimationCallbackManager's item text, in the same key order)
        c.Lift = Ms2.Ui.Skills.SkillHit.HeightFromGround(keys);
        // the clip runs by the kf's cycle type (ClipCache); a talk sequence clamped on its last key holds it for the whole
        // talk rather than fall back to idle, and so does a StateStun phase sequence (PCBase::PlayAnimation,
        // statestun.cpp:105-110, 154-155, 184-185)
        string n = seq.Name;
        if (Ms2.Net.Replay.NpcTalkFacing.IsTalkSequence(n) || Ms2.Net.Replay.StunState.IsSetSequence(n))
            c.HoldsLast = Ms2.Net.Replay.NpcTalkFacing.TalkRun(kf.Cycle) == Ms2.Net.Replay.NpcTalkFacing.Run.HoldLast;
        return c;
    }

    /// <summary>The clip of <paramref name="c"/> (null for none), its keys, ends and reach kept on the model.</summary>
    Godot.Animation MakeClip(Model m, int seqId, ClipData c, bool bones)
    {
        if (c == null) return null;
        ClipsMade++;
        var a = ClipCache.Build(c.Kf, m.Data, bones);
        if (bones) BoneClipsBuilt++;
        if (Gate() != null) m.Reach[seqId] = c.Reach;
        m.Ends[seqId] = c.Ends;
        m.Keys[seqId] = c.Keys;
        if (HasEffectKey(c.Keys)) m.EffectKeySeqs.Add(seqId);
        m.LoopKeys[seqId] = c.LoopKeys;
        if (c.Lift != 0) m.Lift[seqId] = c.Lift;
        if (c.HoldsLast) m.HoldsLast.Add(seqId);
        return a;
    }

    public void Add(Ms2.Net.Replay.NpcAddedEvent e)
    {
        playout?.Forget(e.Npc.ObjectId);   // a new npc on the id: the old one's waiting blocks are not its
        var n = e.Npc;
        // OnFieldAddNpc for a present object id: WorldService::OnObjectCreated only SetAt's the id maps over the old
        // object (@0x141718cf0); here the old npc is freed, so its id is dropped first like OnFieldRemoveNpc's
        // NotifyRemoveNpc, or a marker keyed by it outlives the npc
        if (inst.TryGetValue(n.ObjectId, out var old)) { inst.Remove(n.ObjectId); CameraSources.Remove(old.CameraSource); ReleasePushBody(old); ReleaseOwnerEffect(old); StopKeepEffect(old); old.EffectKeys?.Clear(); StopCorpseEffect(old); ReleaseTerrainBox(old); BossGone(n.ObjectId, old); if (old.BossRow != null) Optimizer?.BossRemoved(Ms2.Ui.Hud.OptimizerUpdate.EntityKey(n.ObjectId, old.Life)); TargetBar?.Invoke()?.Untrack(n.ObjectId); Removed?.Invoke(n.ObjectId); Tags?.Remove(old.Root); Bars?.Remove(old.Root); old.Baked?.Rest(); old.Root.QueueFree(); }
        var row = table.Find(n.NpcId);
        if (LiveSession.LiveCheck) Godot.GD.Print($"live: npc add object {n.ObjectId} npc {n.NpcId} row {(row == null ? "no" : "yes")}");
        if (row == null) { NoRow++; return; }
        string kfm = n.ModelKfm(row.Kfm);           // a boss's model name from the packet over the row's kfm
        // in play, a row no prep had (an npc the field's list does not name: a summon, a script's spawn) or whose workers
        // still run: the workers read and decode its model and the body comes when they are done (ArrivedBodies)
        Preload?.AddNpc(n.NpcId);                 // an npc the field's list did not name: its skill effects build a few ms per frame (its spawn's first, which the body waits for)
        var pending = ArrivalPrep(row, kfm);
        var model = pending == null ? ModelFor(row, kfm) : null;
        var root = new Node3D { Name = $"Npc{n.ObjectId}" };
        float scaleAc = e.Pet?.ScaleAc(row.Scale) ?? row.Scale;
        var i = new Inst { Root = root, Model = model, Kfm = kfm, NpcId = n.NpcId, Target = Placed(n.Position), TargetYaw = n.Rotation.Z, Yaw = n.Rotation.Z, RowAniSpeed = row.AniSpeed, TurnCap = row.RotationSpeed, ScaleAc = scaleAc, RowScale = row.Scale, Pet = e.Pet != null, PetOwner = e.Pet?.OwnerId ?? 0, PetAdd = e.Pet };
        i.AniSpeed = row.AniSpeed * ScaleRateOf(i, 1f);
        i.DeadAction = row.RandomDeadDefaultAction(crtRand);
        i.Level = n.Level == 0 ? row.Level : (ushort)n.Level;
        if (model != null)
        {
            int decodes0 = mb.Decodes;
            BuildBody(i, model, row);
            SpawnDecodes += mb.Decodes - decodes0;
            ReleaseStaged();                       // a prep's pixels the build did not take
            FieldShadows.Character(root, i.Visual, FieldShadows.NpcKind(row), row.ShadowScale, 1f);
            var idle = model.Kfm.ByName("Idle_A");
            if (idle != null) Play(i, idle.Id);
            // a player added this frame first processes in the next one: posed now, the body is never drawn in its rest pose
            if (i.Player.IsPlaying()) i.Player.Advance(0);
        }
        else if (pending != null)
        {
            // an empty stand-in until the body comes: what attaches to the body meanwhile moves over to it
            i.Placeholder = true; i.Pending = pending; i.PendingSince = System.Diagnostics.Stopwatch.GetTimestamp(); i.PendingFrame = frame; BodiesDeferred++;
            i.Visual = new Node3D { Name = "Pending" };
            root.AddChild(i.Visual);
            pendingBodies.Add((n.ObjectId, i));
        }
        else
        {
            // no model in the local data: a marker the size of the npc's capsule
            i.Placeholder = true; NoModel++;
            i.Visual = new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 30, Height = 120 }, Position = new Godot.Vector3(0, 60, 0) };
            root.AddChild(i.Visual);
        }
        i.VisualBase = i.Visual.Position;
        i.HeightBase = row.CapsuleHeight * i.ScaleAc;
        i.Height = i.HeightBase * i.BuffRatio;
        // CNpc's load makes the controller (PCBase::vfunc_10, pcbase.cpp:914-917) and keeps whether the field's quest mask
        // table has the npc (m_nEB8, unit_14108e1e0_npcactorandvibrate.cpp:2106); the spawn's vfunc_126(m_unk_15c == 0, 0)
        // (:541) puts it in group 4, or 5 with the row's capsule ignore, and returns first for a masked npc, whose group
        // UpdateQuestVisibility (:542) sets right after it (Ms2.Ui.NpcControllerGroup). The PC's sweep (0x399) stops at
        // group 4 unless the move leaves it out (a skill motion's ignoreCollisionGroups).
        i.QuestMasked = QuestMasks?.Invoke() is { } qm && qm.HasMask(n.NpcId);
        // a pet's vfunc_126 (CPet, unit_140b0f4c0_petactor.cpp:250-253) always sets group 5
        i.CapsuleIgnore = i.Pet || World.NpcPresence.ControllerGroup(true, row) != World.NpcPresence.NpcGroup;
        i.CapsuleGroup = Ms2.Ui.NpcControllerGroup.Spawn(i.QuestMasked, i.CapsuleIgnore) ?? World.NpcPresence.NpcGroup;
        i.Capsule = World.NpcPresence.CapsuleBody(row, i.CapsuleGroup);
        root.AddChild(i.Capsule);
        parent.AddChild(root);
        root.Position = i.Target;
        Tags?.AddNpc(root, i.Placeholder ? null : i.Visual, row, e.Pet, false, n.MaidUid);
        if (i.Pending != null) SetHideReason(i, BodyLoadingHideReason, true);   // root, name tag and shadow until the body comes
        UpdateQuestVisibility(i);
        SetYaw(i, i.TargetYaw);
        // CNpc::BuildCollision ends with NxTerrainPhsyx (:1688): the spawn's pose, in the field beside the npc
        if (World.NpcPresence.TerrainBody(row, i.Target, Mathf.DegToRad(i.TargetYaw)) is { } terrain) { i.TerrainBox = terrain; parent.AddChild(terrain); }
        // CNpc::vfunc_12 (unit_14108e1e0_npcactorandvibrate.cpp:593-597): the spawn fade unless the row turns it off
        if (!i.Placeholder && Ms2.Net.Replay.NpcSpawnFade.Fades(row.SpawnAlphaAnimation)) StartFade(i, Ms2.Net.Replay.AlphaFade.In(Now));
        i.Talk = new World.FieldNpcs.Placed { Row = row, Root = root, Body = i.Visual, Height = i.Height, ObjectId = n.ObjectId, MaidUid = n.MaidUid };
        // the actor's vfunc_10 anchor, its Eff_UI dummy (the hp bar's and the buff balloon's): the point is memoized per model
        // while the npc stands still (DummyMemo, as the name tag's anchor); the body's Model node is read at each call, so a
        // body NpcNotice mode 2 changed anchors it too
        Func<Godot.Vector3> anchor = i.Anchor = () => i.ModelNode != null
            ? World.DummyAnchor.Point(row.EffectDummies, "Eff_UI", i.ModelNode, "Scene Root") ?? root.GlobalPosition
            : World.NpcPresence.Dummy(i.Talk, "Eff_UI") ?? root.GlobalPosition;
        if (Bars != null)
        {
            // CNpc::vfunc_80: the row's hpBar flag makes the entity (hidden until active and shown); CNpc::vfunc_12's
            // property tag 2 row is shown and filled from the spawn stat
            i.Bar = Bars.AddNpc(i.Talk, anchor, n.Stats[2].Health, n.Stats[0].Health);
        }
        else if (Combat != null && Ms2.Ui.Hud.NpcHpBarRules.StandInBar(false, row) && n.Stats[0].Health > 0 && n.Stats[2].Health < n.Stats[0].Health)
        {
            // the replay (no uihpbar layer): the stand-in quad in place of the head bar, for a row with hpBar only
            StandInBar(i);
            i.HpMat.SetShaderParameter(ShaderParam.Fill, (float)n.Stats[2].Health / n.Stats[0].Health);
        }
        // CNpc::vfunc_90 (unit_14108e1e0_npcactorandvibrate.cpp:2253) sets each kind through SetStat; the current goes through
        // PCBase::SetCurrentStat (pcbase.cpp:2375), which saves the new npc's 0 as m_unk_508 (HpPrev stays 0)
        i.HpCur = n.Stats[2].Health; i.HpMax = n.Stats[0].Health;
        if (row.IsBoss)
        {
            // OnFieldAddNpc (scenestategame.cpp:3564): CNpc::SetOwnerEffect with the boss block's effect; the new npc has no
            // owner actor yet (m_nEC0 0), so AttachOwnerEffect keeps the name and attaches nothing until SetOwnerEffectActor
            i.OwnerEffect = n.BossEffect ?? "";
            ReleaseOwnerEffect(i);
            AttachOwnerEffect(i);
        }
        i.AttackSpeed = n.Stats[2].Spirit;         // CNpc::vfunc_90's second value of each row is stat 0xd
        if (n.OneStat == Ms2.Net.Replay.MoveSpeedRate.MovementSpeedStat) i.MoveRate = Ms2.Net.Replay.MoveSpeedRate.Pc(n.OneStatValues[2]);
        i.RideOwner = n.BossValue;                 // OnFieldAddNpc (scenestategame.cpp:3574): FUN_141095290, 0 for a non-boss npc
        i.AccumDamage = n.AccumulatedDamage;       // :3577, FUN_141095240, 0 without the tag
        i.Life = lives[n.ObjectId] = lives.GetValueOrDefault(n.ObjectId, -1) + 1;
        inst[n.ObjectId] = i;
        if (!i.Pet) i.CameraSource = CameraSources.Add(row.ExtraCameraDistance, row.CheckCameraDistance, i.Target.X, i.Target.Z);
        if (row.IsBoss)
        {
            // CNpc::vfunc_10 (unit_14108e1e0_npcactorandvibrate.cpp:527-537): :529-533 the boss camera, :534 AddCombatBgmTracker,
            // :535-537 COptimizer AddSuppressor and, for class 3/4, the update switch off
            i.BossRow = row; BossTrackerAdd(i.EntityId); ShimmerPass.BossAdded(n.ObjectId, i.Root); BossTargeted?.Invoke(n.ObjectId);
            Optimizer?.BossAdded(Ms2.Ui.Hud.OptimizerUpdate.EntityKey(n.ObjectId, i.Life), row.Class);
        }
        ActorAdded?.Invoke(n.ObjectId);            // WorldService::OnActorAdded: the field's effect nif of this id (m_848)
        Spawned++;
        FieldAudio.Instance?.PredecodeNpcSounds(Preload);   // and its effects' sounds decode ahead on the pool threads
        FieldAudio.Instance?.PredecodeHitSounds(Preload);   // and the hit sounds of its attacks and of the own PC's on it
        Added?.Invoke(i.Talk);
        TrackForTargetBar(n.ObjectId, i, row);
        // CNpc::vfunc_10 at OnObjectCreated, after the packet's vfunc_125(0): a hidden (dead) npc gets neither row effect
        // (a pending body's start with it: the spawn's effects play on the body, not hidden on its stand-in)
        if (!n.Hidden) { if (i.Pending != null) i.PendingRowEffects = true; else StartRowEffects(i, row); }
        if (n.Hidden) Die(n.ObjectId, false);      // OnFieldAddNpc (scenestategame.cpp:3556-3558): vfunc_125(0)
        TargetBar?.Invoke()?.Spawned(n.ObjectId);  // CNpc init (unit_14108e1e0_npcactorandvibrate.cpp:578-580): a living tag-4 npc's bar
    }

    // bodies on the skeleton route whose model's clip read, which finds the nif's own controllers, is not done yet
    readonly List<Inst> pendingFree = new();

    /// <summary>The body's own controllers on its skeleton (<see cref="FreeControllers.Play"/>), when its model has any; false while
    /// the model's worker read (<see cref="Model.ClipRead"/>) is not done.</summary>
    bool PlayFree(Inst i)
    {
        var m = i.Model;
        if (m.ClipRead is { } read)
        {
            if (!read.IsCompleted) return false;
            TakeClipRead(m);
        }
        if (m.Free == null || i.ModelNode == null || i.Skel == null) return true;
        var player = FreeControllers.Play(i.ModelNode, m.FreeClip ??= ClipCache.Build(m.Free, m.Data));
        Gate()?.AddLive(player, i.ModelNode, m.FreeReach, FreeControllers.MayStop);
        return true;
    }

    /// <summary>The bodies built before their model's clip read was done get their own controllers once it is.</summary>
    void PlayPendingFree()
    {
        for (int k = pendingFree.Count - 1; k >= 0; k--)
        {
            var i = pendingFree[k];
            bool gone = i.Root == null || !GodotObject.IsInstanceValid(i.Root) || !GodotObject.IsInstanceValid(i.ModelNode) || i.Baked != null;
            if (gone || PlayFree(i)) pendingFree.RemoveAt(k);
        }
    }

    /// <summary>The body's bake draws its own controllers from here on, from where their player was.</summary>
    void FreeToBake(Inst i)
    {
        if (FreeControllers.Of(i.ModelNode) is not { } player) return;
        gate?.Settle(player);
        i.Baked.FreeFrom(player.CurrentAnimationPosition);
        gate?.Remove(player);
        i.ModelNode.RemoveChild(player);
        player.QueueFree();
    }

    static readonly NodePath ModelPath = "Model";
    static readonly NodePath HpBarPath = "HpBar";   // CombatLayer.HpBar's fallback bar under the root

    /// <summary>A replay's stand-in hp bar over the npc (CombatLayer.HpBar) at its height; its node is kept for the buff scale.</summary>
    void StandInBar(Inst i)
    {
        i.HpMat = Combat.HpBar(i.Root, i.Height);
        i.HpBarNode = i.Root.GetNodeOrNull<Node3D>(HpBarPath);
    }

    /// <summary>The npc's body of a model under its root: the row's dummies and scale, its animation player.</summary>
    void BuildBody(Inst i, Model model, NpcRow row)
    {
        // a body the engine poses hangs up its model's stand-ins: the skeleton's form of those meshes is never drawn
        var live = NativePoses.On && model.Live is { } own && own.FinishLive(mb) ? own : null;
        var place = live == null ? null : NativePoses.Slot.Of(live.Live);
        i.Visual = mb.Build(model.Data, i.Kfm, place != null ? live.StandIns : model.Meshes);
        EffectAttach.SetDummies(i.Visual, row.EffectDummies);
        i.Visual.Scale = Godot.Vector3.One * (i.ScaleAc * i.BuffRatio);   // a body made anew (a model swap) keeps the buff scale it had
        i.Player = i.Visual.GetNode<AnimationPlayer>("Model/AnimationPlayer");
        // the idle queued after a one-shot (Play) starts at speed 1, not the block's: the client's speed is per sequence, and
        // PlayAnimationById passes m_f938 (pcbase.cpp:1533), 1.0 from the PCBase ctor (:787) and never set for a CNpc
        var player = i.Player;
        player.AnimationChanged += (_, _) => { player.SpeedScale = 1f; SyncBaked(i, 0f); };
        i.Root.AddChild(i.Visual);
        i.ModelNode = i.Visual.GetNodeOrNull<Node3D>(ModelPath);
        i.Skel = i.Visual.GetNodeOrNull<Skeleton3D>(HoldSkeletonPath);
        i.Baked?.Rest();
        i.Baked = null;
        i.PoseFreeDone = false;   // a new player and model (ChangeModel): its clips are scanned again
        // the baked route (Settings.BakedNpcAnimation): once the model's bake is there, the body draws its clips from it and the
        // player keeps only the clock and the tracks that move no bone; until then (the bake runs on a worker) the skeleton's
        // (<see cref="MoveToBake"/> moves it over once the bake is there)
        if (NativePoses.On)
        {
            // the engine plays the model's own keys from the first frame on; a model it has no form of stays on the skeleton
            if (place != null)
            {
                i.Baked = live.Apply(i.Visual, false, place);
                i.Baked.Bind(i.Skel);
                BakedBodies++;
            }
        }
        else if (Settings.BakedNpcAnimation && i.Skel != null)
        {
            if (Bakes().Get(model.KfmEntry, model.Data, model.Kfm, model.Folder, mb) is { } bake)
            {
                i.Baked = bake.Apply(i.Visual);
                i.Baked.Bind(i.Skel);
                BakedBodies++;
            }
            else if (!Bakes().Settled(model.KfmEntry) && !pendingBake.Contains(i))
            {
                pendingBake.Add(i);
                AnimBake.WantForms(i.Visual);   // its bake's shader forms compile with the load, not in the frame it moves over
            }
        }
        if (Gate() is { } gate && i.ModelNode != null)
        {
            i.SkelChildren = i.Skel?.GetChildCount() ?? 0;
            i.MayStop ??= () => MayStop(i);
            gate.AddLive(i.Player, i.ModelNode, gate.ReachOf(model.Data, null), i.MayStop, poseFree: i.Baked != null);
        }
        if (i.Baked == null && model.Data.Controlled.Count > 0 && !PlayFree(i) && !pendingFree.Contains(i)) pendingFree.Add(i);
        // PCBase::vfunc_10 (pcbase.cpp:919) from CNpc::vfunc_10 (unit_14108e1e0_npcactorandvibrate.cpp:526): the face's group is
        // the Npc library's group of the row's emotion id. An npc is no MyPC, so its frames wait for their textures
        // (CTextureAnimation state 1). A rebuilt body (NpcNotice mode 2) gets a new face on the new body.
        emotions ??= new EmotionTable(packs, EmotionTable.Npc);
        i.FaceTex = new Ms2Godot.Look.FaceTexture(i.Visual, mb);
        i.Face = new Ms2.Ui.FaceEmotion(i.FaceTex, own: false);
        i.Face.UseGroup(emotions.Group((uint)row.EmotionGroupId));
    }

    /// <summary>
    /// The trigger's Ui sub 9 on an npc (CTriggerService::FUN_1418641e0 @0x1418641e0, triggerservice.cpp:1052-1068): the object
    /// of the id (WorldService::FUN_141bd1200) as a PCBase; a name turns its text keys off and plays it, an empty one rests the
    /// face (<see cref="Ms2.Ui.FaceEmotion.Trigger"/>). False when there is no npc of the id; a placeholder body (no face)
    /// takes it and shows nothing.
    /// </summary>
    public bool TriggerFace(int objectId, string name)
    {
        if (!inst.TryGetValue(objectId, out var i)) return false;
        i.Face?.Trigger(name, NowMs);
        return true;
    }

    /// <summary>The npc's face emotion, null when there is no npc of the id or it has no body (a check's view).</summary>
    public Ms2.Ui.FaceEmotion Face(int objectId) => inst.TryGetValue(objectId, out var i) ? i.Face : null;

    /// <summary>A key of the npc's pass: an effect key (<see cref="Ms2.Net.Replay.PcEffectKeys"/>), else the face's emo_ key.</summary>
    struct NpcKeySink : Ms2.Net.Replay.ITextKeySink
    {
        public Ms2.Ui.FaceEmotion Face;           // null when the face takes no text keys
        public Ms2.Net.Replay.PcEffectKeys Effects; // null when the sequence has no effect key
        public string Sequence;
        public long NowMs;
        public bool Key(double time, string key)
        {
            if (Effects != null && Effects.Key(key, Sequence)) return true;
            Face?.TextKey(key, NowMs);
            return true;
        }
    }

    /// <summary>Whether a sequence's keys hold an "effect_" or "ani_eff_" key.</summary>
    static bool HasEffectKey(List<(double time, string text)> keys)
    {
        if (keys == null) return false;
        foreach (var (_, text) in keys)
            if (text != null && (text.StartsWith(Ms2.Net.Replay.PcEffectKeys.EffectPrefix, StringComparison.Ordinal)
                || text.StartsWith(Ms2.Net.Replay.PcEffectKeys.KeptPrefix, StringComparison.Ordinal)))
                return true;
        return false;
    }

    /// <summary>The npc's effect keys, on the npc's body with its object kind (<see cref="CasterKind(Inst)"/>, CNpc::vfunc_58)
    /// as PCBase::TextKeyEvent's insert (pcbase.cpp:1009-1018, SetActor of the npc) and kept spawn (:1019-1031).</summary>
    Ms2.Net.Replay.PcEffectKeys NpcEffectKeys(Inst i) => new()
    {
        Insert = fx =>
        {
            var actor = EffectActor(i);
            if (actor == null) return;
            EffectPlayed?.Invoke(i.NpcId, fx);
            InsertOn(fx, actor, CasterKind(i));
        },
        Spawn = fx => EffectActor(i) is { } actor ? SpawnKept(fx, actor, CasterKind(i)) : 0,
        Remove = id => StopKept(id),
    };

    /// <summary>
    /// PCBase::TextKeyEvent (@0x14166bf40, pcbase.cpp:997-1041) on an npc body (CNpc keeps PCBase's): the active sequence's
    /// text keys passed this frame, 0 B/frame. An "effect_&lt;xml&gt;" key inserts that effect on the npc, an "ani_eff_&lt;xml&gt;"
    /// key keeps one until another sequence starts (PCBase::AnimActivated, :988-995) or the npc goes (~PCBase, :831), an
    /// emo_ key sets the face. 1100 of the 2304 anikeyinfo files carry 3564 effect keys (the griffon's Regen_A light pillar,
    /// body and eye effects, wing and step sounds, dead effects); the 24 ani_eff_ keys are on PC bodies and one mount.
    /// The "run*" / "walk*" keys' ground effects (:1001-1008) skip class id 0x6200028, CNpc, so an npc plays none. The
    /// insert's m_bEmotion (state 0x35) stays open as in <see cref="Ms2.Net.Replay.PcEffectKeys"/>.
    /// </summary>
    void StepNpcKeys(Inst i, long nowMs)
    {
        if (i.Model == null || i.Sequence < 0) return;
        if (i.FaceKeySeq != i.Sequence)
        {
            i.FaceKeySeq = i.Sequence;
            i.FaceKeys.Restart();
            i.EffectKeys?.Activated(i.Playing);      // PCBase::AnimActivated: another sequence removes the kept ones
        }
        if (i.StunPaused) return;   // a paused NiActorManager's Update returns at once: no key until it goes on
        bool face = i.Face != null && i.Face.TextKeys;
        bool effects = i.Model.EffectKeySeqs.Contains(i.Sequence);
        if (!face && !effects) return;
        if (!i.Model.Keys.TryGetValue(i.Sequence, out var keys) || keys == null || keys.Count == 0) return;
        double pos;
        if (i.Baked != null)
        {
            double elapsed = Math.Max(0.0, (Now - i.PlayedAt) * Math.Max(i.PlaySpeed, 0.01f));
            double dur = i.Model.Ends.TryGetValue(i.Sequence, out var e) ? e.Duration : 0.0;
            pos = i.PlayLoops && dur > 0.0 ? elapsed % dur : elapsed;
        }
        else if (i.Player != null && i.Player.IsPlaying())
        {
            pos = i.Player.CurrentAnimationPosition;
        }
        else return;
        if (effects) i.EffectKeys ??= NpcEffectKeys(i);
        bool wrap = i.PlayLoops && i.FaceKeys.Backwards(pos);
        var sink = new NpcKeySink { Face = face ? i.Face : null, Effects = effects ? i.EffectKeys : null, Sequence = i.Playing, NowMs = nowMs };
        i.FaceKeys.Advance(keys, pos, wrap, ref sink);
    }

    long NowMs => (long)(Now * 1000.0);

    /// <summary>
    /// NpcNotice mode 2 (CSceneStateGame::OnNpcNotice, scenestategame.cpp:9167-9172): FindNpcById, then CNpc::FUN_1410951d0
    /// (@0x1410951d0, unit_14108e1e0_npcactorandvibrate.cpp:1608-1613): m_strED8 set to the kfm, then GameObject::ChangeModel
    /// ("urn:gamebryo-animation:" + kfm, gameobject.cpp:331-345), which swaps the actor's asset; an empty name changes nothing
    /// there (m_strED8 is still set). The body is built again from the kfm's model with the row's dummies and scale, in place of
    /// the old one (a placeholder too), turned as it was; the name tag, the hp bar's anchor, the talk body, the Eff_UI effect
    /// nif and the shadow casters follow it. False when there is no npc of the id.
    /// The new actor starts with the old one's sequence id when the new kfm has it, nothing when it does not, and Idle_A
    /// when nothing played (<see cref="Ms2.Formats.Model.NpcModelSwap"/>, Gamebryo AnimationService.cpp:1322-1406).
    /// A kfm the packs lack: the client's ReplaceAsset (AnimationService.cpp:1368-1388) removes the old actor first and the
    /// failed load (OnAssetLoadFailure :1826-1841, MS2AnimationService::OnAssetLoadFailure ms2animationservice.cpp:319-322)
    /// leaves the npc with no body. Here the old body stays and the name is counted in MissingModels: a null model here also
    /// covers a kfm the client loads that this loader cannot build, where hiding the npc would lose a body the client shows.
    /// </summary>
    public bool ChangeModel(int id, string kfm)
    {
        if (!inst.TryGetValue(id, out var i)) return false;
        i.Kfm = kfm ?? "";
        if (i.Kfm.Length == 0) return true;
        if (i.Pending != null) return true;   // the body that comes is built from i.Kfm (ArrivedBodies)
        var row = i.Talk?.Row ?? i.Model?.Row;
        var model = ModelFor(row, i.Kfm);
        if (model == null) return true;
        var old = i.Visual;
        int playing = i.Sequence;   // the target sequence id UnsetActorManager keeps (AnimationService.cpp:1333-1337)
        bool shadow = i.Root.GetNodeOrNull(FieldShadows.ShadowNode) != null;
        if (old != null) { i.Root.RemoveChild(old); old.QueueFree(); }
        i.Model = model;
        i.Placeholder = false;
        i.AnchorBones = null; i.PartBoxes = null; i.PartsFrame = ulong.MaxValue; i.BoostMaterials = null;
        i.Sequence = -1; i.Playing = "";
        BuildBody(i, model, row);
        ReleaseStaged();
        SetYaw(i, i.Yaw);
        i.VisualBase = i.Visual.Position;
        if (shadow) FieldShadows.ModelCasters(i.Visual, FieldShadows.NpcKind(row));
        else FieldShadows.Character(i.Root, i.Visual, FieldShadows.NpcKind(row), row.ShadowScale, 1f);
        if (i.Talk != null) i.Talk.Body = i.Visual;
        if (i.EffectUi != null) { i.EffectUi.GetParent()?.RemoveChild(i.EffectUi); i.Visual.AddChild(i.EffectUi); i.EffectUiAt = default; }
        if (i.KeepEffectId != 0 && row != null)
        {
            // the client's kept effect names the actor by object id, so it stays on the new actor; here it hung on the old body
            StopKeepEffect(i);
            i.KeepEffectId = SpawnKept(row.KeepEffect, i.Visual, row.IsBoss ? Ms2.Audio.SoundMusicEffectState.CasterBoss : Ms2.Audio.SoundMusicEffectState.CasterNpc);
        }
        if (i.CorpseEffectId != 0 && row != null) { StopCorpseEffect(i); StartCorpseEffect(i, row); }   // the same for the corpse effect
        if (Tags != null) { Tags.AddNpc(i.Root, i.Visual, row, i.PetAdd, i.TamingMax, i.Talk?.MaidUid ?? 0); if (i.Dead) Tags.Died(i.Root); }
        int start = Ms2.Formats.Model.NpcModelSwap.StartSequence(model.Kfm, playing);
        if (start >= 0) Play(i, start);
        return true;
    }

    /// <summary>The kfm an npc's actor loads (m_strED8), its body, and the folder of the model its sequences come from; null
    /// when there is no npc of the id.</summary>
    public (string Kfm, Node3D Body, bool Placeholder, string Folder)? ModelOf(int id) =>
        inst.TryGetValue(id, out var i) ? (i.Kfm, i.Visual, i.Placeholder, i.Model?.Folder) : null;

    /// <summary>
    /// The own pc asked the npc to talk (the key press, and again when the server opens the talk): it stands where it is drawn
    /// until its next block, instead of walking on the last block's velocity (<see cref="Ms2.Net.Replay.NpcTalkRange.Step"/>).
    /// </summary>
    public void HoldForTalk(int objectId)
    {
        FlushMoves(objectId);
        if (inst.TryGetValue(objectId, out var i)) i.HeldForTalk = true;
    }

    /// <summary>
    /// OnFieldRemoveNpc (scenestategame.cpp:3587-3600) drops the npc from the field at once; its body fades out
    /// (<see cref="Ms2.Net.Replay.NpcSpawnFade"/>, unless the row turns the fade off) with its shadow casting off, and is
    /// freed once 0.5 s have passed (<see cref="Leave"/>). OnFieldDeadNpc (<paramref name="dead"/>, @0x1417197c0) is
    /// <see cref="Die"/>(1), the body stays until it is removed.
    /// The removal (WorldService::FUN_141bbb7f0, worldservice_1.cpp:3202-3244) takes the npc out of the object maps, so the
    /// frame's actor loop (:9692-9704, GameObject::FUN_14123bb30 to vfunc_53) no longer moves it or ticks its states; its
    /// entity lives on until the timed list lets go of it (GameObject::vfunc_14 destroys it, gameobject.cpp:278-291), so the
    /// animation service keeps playing its current sequence while it stays. Its controller (m_unk_150) stays in the physics
    /// scene at the last place and group until ~PCBase deletes it (pcbase.cpp:825-829; ~GameObjectController releases the
    /// NxController, unit_14123f5b0_gameobjectcontrollerphysxhelpers.cpp:55-71): a live npc's capsule still stops the player for
    /// the stay, and goes with the body (<see cref="Leave"/>).
    /// </summary>
    public void Remove(int id, bool dead)
    {
        if (!dead) playout?.Forget(id);
        if (dead) { Die(id, true); return; }
        if (!inst.Remove(id, out var i)) return;
        CameraSources.Remove(i.CameraSource);       // its proxy leaves with it, before the body's stay ends
        if (i.Pending != null) DropArrivalPrep(i);
        if (i.Vibrate.Active)
        {
            i.Vibrate.Active = false;
            if (i.Visual != null && GodotObject.IsInstanceValid(i.Visual)) i.Visual.Position = i.VisualBase;
        }
        // the client keeps the push box until the timed release (vfunc_14, :616) but the removed body is no longer moved here:
        // it stays where it is
        ReleasePushBody(i);
        // CNpc::~CNpc's effect stops (ReleaseOwnerEffect, m_nE54: unit_14108e1e0_npcactorandvibrate.cpp:516-521) wait for the
        // end of the stay (Leave): the world's timed list holds the body, so the destructor runs when it lets go of it.
        // CNpc::vfunc_14 (RemoveCombatBgmTracker, the terrain box) waits too: WorldService::FUN_141bbb7f0 runs it at once only for a
        // removal that is not timed; the timed list's expiry calls it (vtable +0x70, worldservice_1.cpp:9740-9750). The removal's
        // vfunc_15 (PCBase::vfunc_15: m_unk_748.ClearAll) ends the buffs and their keep effects at once (RemoteLayer.DropNpcBuffs).
        TargetBar?.Invoke()?.Untrack(id);           // UIUpperHpBar::vfunc_o70_2 (uiupperhpbar.cpp:221): the shown npc's bar goes
        Removed?.Invoke(id);
        Tags?.Remove(i.Root);
        Bars?.Remove(i.Root);
        var row = i.Talk?.Row ?? i.Model?.Row;
        if (!i.Placeholder && row != null && Ms2.Net.Replay.NpcSpawnFade.Fades(row.SpawnAlphaAnimation)) StartFade(i, Ms2.Net.Replay.AlphaFade.Out(Now));
        if (!i.Placeholder) FieldShadows.CastersOff(i.Visual);   // FUN_1410932c0(false)
        // the capsule stays with the body until its release: ~PCBase deletes the controller (pcbase.cpp:825-829)
        i.Root.Name = RemovedName;                  // a new npc of the id takes its name
        i.RemovedAt = Now;
        i.RemovedId = id;
        leaving.Add(i);
        if (LiveSession.LiveCheck) GD.Print($"live: npc {id} removed at {Now:0.000}, {(i.Fade != null ? "fading out" : "no fade")}");
    }

    static readonly StringName RemovedName = "RemovedNpc";

    /// <summary>The removed npcs whose bodies stay (WorldService m_178), oldest first.</summary>
    readonly List<Inst> leaving = new();
    readonly List<Inst> pendingBake = new();     // bodies on the skeleton route whose model's bake is still being read or made
    readonly List<Inst> resync = new();          // baked bodies whose player is read again (SyncBaked)
    long frame;                                  // the layer's frames (Process calls)

    /// <summary>The removed npcs' fades, and WorldService's timed list (worldservice_1.cpp:9740-9750): the first body past its
    /// stay is freed, one a frame. A body whose fade-out is over may wait many frames in a removal burst (<see cref="Faded"/>);
    /// at its release CNpc::vfunc_14 and ~CNpc run (the boss music tracker, the terrain box, the effects kept on it).</summary>
    void Leave()
    {
        for (int k = 0; k < leaving.Count; k++)
        {
            var l = leaving[k];
            if (l.Fade == null) continue;
            FadeStep(l);
            if (l.Fade == null) Faded(l);
        }
        for (int k = 0; k < leaving.Count; k++)
        {
            var l = leaving[k];
            if (!Ms2.Net.Replay.NpcSpawnFade.Expired(l.RemovedAt, Now)) continue;
            leaving.RemoveAt(k);
            if (LiveSession.LiveCheck) GD.Print($"live: npc {l.NpcId} body freed {Now - l.RemovedAt:0.000} s after its removal");
            // CNpc::vfunc_14 (unit_14108e1e0_npcactorandvibrate.cpp:613-622), the timed list's expiry: the body's music tracker
            // goes (its own entity id: a new boss of the object id keeps its entry), then the terrain box
            BossGone(l.RemovedId, l);
            // :614 COptimizer::RemoveSuppressor: keyed by the entity, so this body's own key whatever is in the field now
            if (l.BossRow != null) Optimizer?.BossRemoved(Ms2.Ui.Hud.OptimizerUpdate.EntityKey(l.RemovedId, l.Life));
            ReleaseTerrainBox(l);
            ReleaseOwnerEffect(l);                  // CNpc::~CNpc (:519-521), with the body gone
            StopKeepEffect(l);                      // CNpc::~CNpc (:518-519): m_nE54
            l.EffectKeys?.Clear();                  // ~PCBase (pcbase.cpp:831): FUN_141679e90, the kept key effects
            StopCorpseEffect(l);                    // ~StateDeadNPC with the npc's states: m_nEffect
            l.Baked?.Rest();
            if (GodotObject.IsInstanceValid(l.Root)) l.Root.QueueFree();
            break;
        }
    }

    /// <summary>A removed body at the end of its fade-out: its faded meshes (at 0, drawing nothing) are hidden and its animation
    /// stops (Active, which the off-screen gate does not turn back on). The rest of its tree, the effects hung on it, keeps
    /// drawing and running until the body is freed, as on the client's body until its release.</summary>
    static void Faded(Inst l)
    {
        if (l.FadeMeshes != null)
            foreach (var m in l.FadeMeshes) if (GodotObject.IsInstanceValid(m)) m.Visible = false;
        if (l.Player != null && GodotObject.IsInstanceValid(l.Player)) l.Player.Active = false;
    }

    /// <summary>The removed npcs whose bodies still stay (for checks).</summary>
    public int Leaving => leaving.Count;

    /// <summary>StartAlphaAnimation on the npc's body: its marked meshes are collected once and set to the fade's first value.
    /// The fade's start and end change the materials the body draws (NodeFade's blended copies go on and off): the hit
    /// flash's list is gathered again at its next write (SetColorScale writes the render objects of the moment).</summary>
    void StartFade(Inst i, Ms2.Net.Replay.AlphaFade fade)
    {
        if (i.Visual == null) return;
        i.FadeMeshes ??= new List<MeshInstance3D>();
        NodeFade.Collect(i.Visual, i.FadeMeshes);
        i.Fade = fade;
        NodeFade.Set(i.FadeMeshes, fade.Alpha(Now));
        i.BoostMaterials = null;
    }

    /// <summary>A frame of the npc's fade; past its end the last value is set and the fade is over.</summary>
    void FadeStep(Inst i)
    {
        var f = i.Fade.Value;
        bool over = f.Over(Now);
        NodeFade.Set(i.FadeMeshes, over ? f.To : f.Alpha(Now));
        if (over) { i.Fade = null; i.BoostMaterials = null; }
    }

    /// <summary>CEffectService::RemoveTracked on a live npc (effectservice.cpp:1688-1701): its spawn fade (the tracked
    /// CAlphaAnimation) is dropped, its meshes left at the value they have (~CAlphaAnimation's last update, alphaanimation.cpp:329).</summary>
    public void StopFade(int id)
    {
        if (inst.TryGetValue(id, out var i)) i.Fade = null;
    }

    /// <summary>The npc's fade alpha now, null when it has none running (for checks).</summary>
    public float? FadeAlpha(int id)
    {
        if (inst.TryGetValue(id, out var i)) return i.Fade?.Alpha(Now);
        return null;
    }

    /// <summary>The target HP bar (UIUpperHpBar, 0x4e3d) the npcs feed, null when the HUD has none.</summary>
    public Func<Ms2.Ui.Hud.UpperHpBarController> TargetBar;

    /// <summary>The npc as the target bar reads it (PCBase / CNpc / CNpcData): made at add from the row
    /// (<see cref="Ms2.Ui.Hud.UpperHpBarController.Actor.FromRow"/>), then kept in step with the stat, death, ride and
    /// stance events (<see cref="SyncTargetBar"/>).</summary>
    void TrackForTargetBar(int id, Inst i, NpcRow row)
    {
        if (TargetBar?.Invoke() is not { } bar) return;
        bar.Track(id).FromRow(row);
        SyncTargetBar(id, i);
    }

    /// <summary>The tracked npc's HP stat (current, total max and the current before its last change), death, accumulated damage and the m_delayHide case
    /// (CNpc IsClass4Or6 &amp;&amp; vfunc_65 = the battle emotion, uiupperhpbar.cpp UpdateHp).</summary>
    void SyncTargetBar(int id, Inst i)
    {
        if (TargetBar?.Invoke()?.Tracked(id) is not { } a) return;
        a.Hp = i.HpCur; a.MaxHp = i.HpMax; a.PrevHp = i.HpPrev; a.Dead = i.Dead; a.AccumDamage = i.AccumDamage;
        a.DelayHide = a.NpcClass is 4 or 6 && i.Battle;
    }

    /// <summary>WorldService::FUN_141bd1200 for an npc: the npc of that id is in the field (an npc here is loaded once added).</summary>
    public bool Has(int objectId) => inst.ContainsKey(objectId);

    /// <summary>The npc duel bar's view of an npc (WorldService::FindNpcById by object id): its npc id and the stat pair
    /// (FieldAddNpc, then the Stat packets); null when the field has no npc of that id.</summary>
    public (int NpcId, long Hp, long MaxHp)? HpOf(int objectId) => inst.TryGetValue(objectId, out var i) ? (i.NpcId, i.HpCur, i.HpMax) : null;

    /// <summary>WorldService::OnActorAdded (@0x141bbfb50): an npc was added, with its object id (FieldEffectNifs.ActorAdded).</summary>
    public Action<int> ActorAdded;
    /// <summary>CBossTargetCamera::FUN_140a38550 (m_108 = id): a boss npc was added (CNpc::vfunc_10, unit_14108e1e0 :529-533) or
    /// hit by a cast, dot or splash of the own player (vfunc_33/34/35, :1853, :1919, :1971: IsBoss and
    /// FUN_141bd19d0(owner) == 1, the owner's object kind, which is 1 for MyPC only); the field's boss camera, when it runs,
    /// looks at it.</summary>
    public Action<int> BossTargeted;

    /// <summary>The Model pack an effect nif's path names: "Model/" + the path (JoinPath("Model", name)), its first folder the pack.</summary>
    const string ModelRoot = "Resource/Model/";
    readonly Dictionary<string, ModelData> effectNifs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// CNifLoadingService::Load(JoinPath("Model", name)) of PCBase::FUN_141678ad0: the nif in the Model pack of the path's
    /// first folder ("Map/Royalcity/Indoor/x.nif" is Resource/Model/Map's royalcity/indoor/x.nif). Null when it is not there.
    /// </summary>
    ModelData EffectNif(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (effectNifs.TryGetValue(path, out var md)) return md;
        md = null;
        string p = path.Replace('\\', '/').TrimStart('/');
        int slash = p.IndexOf('/');
        if (slash > 0)
        {
            string archive = ModelRoot + p[..slash], entry = p[(slash + 1)..].ToLowerInvariant();
            try
            {
                if (packs.Exists(archive, entry))
                {
                    if (!mb.TextureArchives.Contains(archive)) mb.TextureArchives = mb.TextureArchives.Prepend(archive).ToArray();
                    md = mb.LoadModel(archive, entry);
                }
            }
            catch (Exception ex) { GD.PushWarning($"effect nif {path}: {ex.Message}"); }
        }
        if (md == null) NotApplied.Print($"live: effect nif {path} is not in the data");
        return effectNifs[path] = md;
    }

    static readonly NodePath EffUiName = "Eff_UI";
    const string SceneRoot = "Scene Root";

    /// <summary>
    /// PCBase::FUN_141678ad0 (@0x141678ad0, pcbase.cpp:4278): with no effect on the npc yet (m_spC40) and an Eff_UI node, the
    /// nif under Model/ loaded, scaled when the scale is not 1, turned about z by the degrees when they are not 0, and attached
    /// to the Eff_UI node. The npc's Eff_UI node is its row's dummy (DummyWorld), so the nif is placed at the dummy each time the
    /// model moves (<see cref="PlaceEffectUi"/>), under the body, so it hides with it.
    /// The outline (bOutline: FUN_141b70cb0 on every render object, width 3, colour (1, 0.95, 0.5058)) is a back-face copy of each
    /// mesh pushed out in clip space (<see cref="AddOutline"/>, npc_outline.gdshader).
    /// STILL-OPEN: a pc's Eff_UI (the server names npcs only) is not looked up.
    /// </summary>
    public void AttachEffectNif(int objectId, TriggerEffectNif e)
    {
        if (!inst.TryGetValue(objectId, out var i) || i.EffectUi != null || i.Placeholder) return;
        var modelNode = i.Visual?.GetNodeOrNull<Node3D>(ModelPath);
        if (modelNode == null || EffectDummyTable.Find(i.Model?.Row?.EffectDummies, EffUiName.ToString()) == null) return;   // FUN_141675150("Eff_UI") finds none
        var md = EffectNif(e.NifPath);
        if (md == null) return;
        var node = mb.Build(md, "EffectUi");
        // the nif root's own transform goes into the place (SetScale / SetRotate replace its scale and rotation), so the Model
        // node keeps only the turn to y-up
        node.GetNode<Node3D>(ModelPath).Transform = ClientToGodot;
        if (e.Outline) AddOutline(node);
        i.Visual.AddChild(node);
        i.EffectUi = node; i.EffectUiOf = e; i.EffectUiAt = default; i.EffectUiRoot = md.RootLocal;
        PlaceEffectUi(i);
    }

    static Shader outlineShader;
    static ShaderMaterial outlineMaterial, outlineMaterialNoHeightFog;

    /// <summary>
    /// The outline of an effect nif (<see cref="NpcEffectOutline"/>): each mesh under <paramref name="root"/> gets a child copy of
    /// the same mesh and skin drawn with npc_outline.gdshader (MS2RenderListProcessor::RenderOutlines draws the back faces first).
    /// Each surface takes the outline material its own material calls for (the client's OutlineMaterial builds its descriptor
    /// per render object, as every MS2StandardMaterial): one shared material for the surfaces without an alpha test, one
    /// shared for those whose material has the height fog off (<see cref="ModelBuilder.HeightFogged"/>), built once; a surface
    /// whose material tests alpha gets its own copy carrying that test, its base map and its height fog switch (the client's
    /// OutlineMaterial alpha tests and fogs as every material does). The copies are made when the nif is attached.
    /// </summary>
    internal static void AddOutline(Node root)
    {
        if (outlineMaterial == null)
        {
            outlineShader ??= GD.Load<Shader>("res://shaders/npc_outline.gdshader");
            outlineMaterial = new ShaderMaterial { Shader = outlineShader };
            outlineMaterial.SetShaderParameter(ShaderParam.OutlineWidth, Ms2.Ui.NpcEffectOutline.Width);
            outlineMaterial.SetShaderParameter(ShaderParam.OutlineColour, new Godot.Vector3(Ms2.Ui.NpcEffectOutline.Red, Ms2.Ui.NpcEffectOutline.Green, Ms2.Ui.NpcEffectOutline.Blue));
            outlineMaterialNoHeightFog = MaterialCopy.Of(outlineMaterial);
            outlineMaterialNoHeightFog.SetShaderParameter(ShaderParam.HeightFog, false);
        }
        var found = new List<MeshInstance3D>();
        CollectMeshes(root, found);
        foreach (var mi in found)
        {
            var copy = new MeshInstance3D { Name = "Outline", Mesh = mi.Mesh, Skin = mi.Skin, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            for (int s = 0, n = mi.Mesh.GetSurfaceCount(); s < n; s++) copy.SetSurfaceOverrideMaterial(s, OutlineMaterialFor(mi.GetActiveMaterial(s)));
            mi.AddChild(copy);
            if (mi.Skin != null && mi.GetNodeOrNull(mi.Skeleton) is Node skel) copy.Skeleton = copy.GetPathTo(skel);
        }
    }

    /// <summary>The outline material of a surface drawn with <paramref name="surface"/>: a shared one (with or without the height
    /// fog) when it does not test alpha, else one with its alpha test.</summary>
    static ShaderMaterial OutlineMaterialFor(Material surface)
    {
        bool fogged = ModelBuilder.HeightFogged(surface);
        if (surface is not ShaderMaterial src || !AlphaTested(src)) return fogged ? outlineMaterial : outlineMaterialNoHeightFog;
        var m = MaterialCopy.Of(outlineMaterial);   // not Duplicate(): its parameter reads wait for the render thread
        m.SetShaderParameter(ShaderParam.AlphaTest, true);
        if (!fogged) m.SetShaderParameter(ShaderParam.HeightFog, false);
        CopyParam(src, m, ShaderParam.AlphaRef);
        CopyParam(src, m, ShaderParam.AlphaClip);
        CopyParam(src, m, ShaderParam.MatAlpha);
        CopyParam(src, m, ShaderParam.HasTex);
        CopyParam(src, m, ShaderParam.BaseTex);
        return m;
    }

    /// <summary>One parameter of the mesh's own material onto the outline's (the Variant is disposed: a texture's registers with the tracker).</summary>
    static void CopyParam(ShaderMaterial from, ShaderMaterial to, StringName name)
    {
        using var v = from.GetShaderParameter(name);
        if (v.VariantType != Variant.Type.Nil) to.SetShaderParameter(name, v);
    }

    /// <summary>The material's alpha_test, false when it has none set.</summary>
    static bool AlphaTested(ShaderMaterial m)
    {
        using var v = m.GetShaderParameter(ShaderParam.AlphaTest);
        return v.VariantType == Variant.Type.Bool && v.AsBool();
    }

    static void CollectMeshes(Node n, List<MeshInstance3D> found)
    {
        if (n is MeshInstance3D mi && mi.Mesh != null && mi.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly
            && (mi.Layers & (GlowPass.Bit | OutlinePass.Bit | Field.ShimmerLayer)) == 0) found.Add(mi);   // the glow and shimmer twins are not drawn meshes
        for (int i = 0, count = n.GetChildCount(); i < count; i++) CollectMeshes(n.GetChild(i), found);
    }

    /// <summary>PCBase::DetachEffectUiNode (@0x141678f50, pcbase.cpp:4317): the npc's effect nif taken off, m_spC40 cleared.</summary>
    public void DetachEffectNif(int objectId)
    {
        if (!inst.TryGetValue(objectId, out var i) || i.EffectUi == null) return;
        i.EffectUi.QueueFree();
        i.EffectUi = null; i.EffectUiOf = null;
    }

    /// <summary>Client z-up to Godot y-up, (x, y, z) to (x, z, -y): the Model node's turn (ModelBuilder.Build), written out.</summary>
    static readonly Transform3D ClientToGodot = new(new Basis(new Godot.Vector3(1, 0, 0), new Godot.Vector3(0, 0, -1), new Godot.Vector3(0, 1, 0)), Godot.Vector3.Zero);

    /// <summary>
    /// The effect nif's place: the Eff_UI dummy's client world transform (DummyWorld.Find under the model root) times the nif
    /// root's local transform, whose scale is the effect's when it is not 1 (SetScale) and whose rotation the z turn when the
    /// degrees are not 0 (SetRotate of FromEulerAnglesXYZ(0, 0, degrees * pi / 180)), in the body's frame. Done again only
    /// when the model's global transform changed.
    /// </summary>
    void PlaceEffectUi(Inst i)
    {
        var modelNode = i.Visual.GetNodeOrNull<Node3D>(ModelPath);
        if (modelNode == null || !modelNode.IsInsideTree()) return;
        var g = modelNode.GlobalTransform;
        if (g == i.EffectUiAt) return;
        i.EffectUiAt = g;
        var e = i.EffectUiOf;
        if (DummyWorld.Find(i.Model.Row.EffectDummies, EffUiName.ToString(), World.DummyAnchor.ClientWorld(modelNode), SceneRoot) is not { } w) { i.EffectUi.Visible = false; return; }
        var r = i.EffectUiRoot;
        var own = new Xform(r.T, e.RotateZ != 0 ? DummyWorld.EulerXyz(0, 0, e.RotateZ) : r.R, e.Scale != 1f ? e.Scale : r.S);
        var world = ClientToGodot * ModelBuilder.ToGodot(w.Compose(own)) * ClientToGodot.AffineInverse();
        i.EffectUi.Visible = true;
        i.EffectUi.Transform = i.Visual.GlobalTransform.AffineInverse() * world;
    }

    /// <summary>The field's off-screen animation gate (<see cref="World.OffscreenAnimation"/>), null without one: a live npc's
    /// player stops while it cannot be seen and <see cref="MayStop"/> holds.</summary>
    public Func<World.OffscreenAnimation> GateOf = () => null;
    World.OffscreenAnimation gate;
    World.OffscreenAnimation Gate()
    {
        if (gate != null && !GodotObject.IsInstanceValid(gate)) gate = null;
        return gate ??= GateOf();
    }

    NpcBakes bakes;
    NpcBakes Bakes() => bakes ??= NpcBakes.Of(packs, mb);
    /// <summary>A bake set of the layer's own (the checks: <see cref="NpcBakes.Fresh"/>).</summary>
    internal NpcBakes BakeSet { set => bakes = value; }
    /// <summary>The read or bake of the npc's model has finished (the checks).</summary>
    internal bool BakeReadDone(int id) => inst.TryGetValue(id, out var i) && i.Model != null && Bakes().Done(i.Model.KfmEntry);

    /// <summary>The field is left: its npc bakes' textures and meshes go (<see cref="NpcBakes.Drop"/>), and the engine poses its bodies no more.</summary>
    public void DropBakes()
    {
        bakes?.Drop(mb);
        foreach (var i in inst.Values) i.Baked?.Rest();   // posed in the engine no more: the field's bodies are collected only some time later
        foreach (var i in leaving) i.Baked?.Rest();
        foreach (var m in models.Values) m?.Live?.Release();
        foreach (var m in changedModels.Values) m?.Live?.Release();
    }

    /// <summary>Bodies put on the baked route (for logs and checks).</summary>
    public static int BakedBodies;

    /// <summary>The clip the npc's player holds for <paramref name="a"/>: <paramref name="a"/> itself on the skeleton route,
    /// on the baked route its copy with no bone track (the bake draws the pose), its loop mode kept the same.</summary>
    static Godot.Animation Clip(Inst i, int seqId, Godot.Animation a)
    {
        if (i.Baked == null || a == null) return a;
        return PoseFree(i.Model, seqId, a);
    }

    /// <summary>The model's copy of <paramref name="a"/> with no bone track, made once.</summary>
    static Godot.Animation PoseFree(Model m, int seqId, Godot.Animation a)
    {
        if (m.PoseFree.TryGetValue(seqId, out var c)) return c;
        c = (Godot.Animation)a.Duplicate();
        for (int t = c.GetTrackCount() - 1; t >= 0; t--)
            if (c.TrackGetType(t) is Godot.Animation.TrackType.Position3D or Godot.Animation.TrackType.Rotation3D or Godot.Animation.TrackType.Scale3D)
                c.RemoveTrack(t);
        m.PoseFree[seqId] = c;
        return c;
    }

    /// <summary>While an npc waits for its bake (or for a quiet moment to move over), one of its player's clips a frame gets
    /// its copy with no bone track, so the move's frame (<see cref="MoveToBake"/>) makes none: a boss holds a dozen clips at
    /// up to about a millisecond each.</summary>
    void PoseFreeAhead(Inst i)
    {
        if (i.PoseFreeDone) return;
        var lib = i.Player.GetAnimationLibrary(DefaultLibrary);
        foreach (var name in lib.GetAnimationList())
        {
            string n = name;
            if (n.Length < 2 || n[0] != 's' || !int.TryParse(n.AsSpan(1), out int seq) || i.Model.PoseFree.ContainsKey(seq)) continue;
            PoseFree(i.Model, seq, lib.GetAnimation(name));
            return;
        }
        i.PoseFreeDone = true;
    }

    /// <summary>
    /// The baked route: the bake's instance state takes the player's (its clip, position, speed, whether it plays), the clip
    /// it changed from fading out over <paramref name="fade"/> seconds. After each play, seek, speed change, pause and resume
    /// of the player, and its queued sequence's start. A player does not move at its first process after a play or a queued
    /// start (which may come in the next frame): the body holds there until its player is read once more two layer frames
    /// on (<see cref="Resync"/>), one read per change.
    /// </summary>
    void SyncBaked(Inst i, float fade)
    {
        i.ChangedAt = Now;
        i.PoseFreeDone = false;
        if (!Mirror(i, fade, AnimClock.Now, hold: true)) return;
        if (i.ResyncAt < 0) resync.Add(i);
        i.ResyncAt = frame + 2;
    }

    /// <summary>At the start of the layer's frame, before the clock's tick: the bodies whose players have run since the change
    /// <see cref="SyncBaked"/> held them at. The players are under the layer and run after it, so their positions are the
    /// last frame's, at the clock before this tick.</summary>
    void Resync()
    {
        for (int k = resync.Count - 1; k >= 0; k--)
        {
            var i = resync[k];
            if (i.ResyncAt > frame) continue;
            i.ResyncAt = -1;
            resync.RemoveAt(k);
            if (gate != null && i.Player != null) gate.Settle(i.Player);   // stopped meanwhile: it pays what it owes first
            Mirror(i, 0f, AnimClock.Now, hold: false);
        }
    }

    /// <summary>The skeleton player's crossfade (Play's 0.12 s) is over this long after a change: a body moves to the bake
    /// only then, so the pose it takes is its player's one clip at its position.</summary>
    const double BakeSwapQuiet = 0.15;

    /// <summary>The main thread time a frame gives <see cref="MoveToBake"/>: once it is spent no other body moves (or model
    /// is settled) until the next frame.</summary>
    const double BakeSwapBudgetMs = 2.0;
    /// <summary>The same while the loading screen still covers the field (no frame of play is drawn).</summary>
    const double BakeSwapCoveredMs = 10.0;

    /// <summary>Bodies on the skeleton route waiting for their model's bake (the loading screen waits for them to move over).</summary>
    public int PendingBakes => pendingBake.Count;

    /// <summary>Bodies moved to the baked route after their build (their model's bake was read or made meanwhile).</summary>
    public static int SwappedBodies;

    /// <summary>
    /// At the start of the layer's frame (before the clock's tick, as <see cref="Resync"/>): the bodies built while their
    /// model's bake was being read or made move to the baked route once it is there, each when its player has not changed for
    /// <see cref="BakeSwapQuiet"/> and no spawn or removal fade runs. The player keeps its clip, position, speed and queue;
    /// its clips are replaced by their copies with no bone track (an AnimationLibrary entry replaced under a playing player
    /// is played on from the same position) and the bake takes its state with no fade: the pose is the same clip at the
    /// same time on both routes. A model whose bake was refused or failed keeps its bodies on the skeleton route.
    /// </summary>
    void MoveToBake()
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        // under the loading screen the field's bodies move over before it fades: a bigger share, and no wait for a quiet
        // moment (the pose a move may change is not seen)
        bool covered = NpcBakes.Covered();
        double budget = covered ? BakeSwapCoveredMs : BakeSwapBudgetMs;
        for (int k = pendingBake.Count - 1; k >= 0; k--)
        {
            // at least one move a frame, then the rest wait for the next frames once this frame has spent its share
            if (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds > budget) break;
            var i = pendingBake[k];
            var p = i.Player;
            if (i.Root == null || !GodotObject.IsInstanceValid(i.Root) || p == null || !GodotObject.IsInstanceValid(p) || i.Baked != null || i.Skel == null)
            { pendingBake.RemoveAt(k); continue; }
            var model = i.Model;
            var bake = Bakes().Get(model.KfmEntry, model.Data, model.Kfm, model.Folder, mb);
            if (bake == null)
            {
                if (Bakes().Settled(model.KfmEntry)) pendingBake.RemoveAt(k);
                else PoseFreeAhead(i);
                continue;
            }
            // under the loading screen a spawn fade is not seen either: it ends here (its last value) rather than hold the move
            if (covered && i.Fade is { To: >= 1f }) { NodeFade.Set(i.FadeMeshes, 1f); i.Fade = null; }
            if ((!covered && Now - i.ChangedAt < BakeSwapQuiet) || i.Fade != null) { PoseFreeAhead(i); continue; }
            // this frame's Get may already have spent the share on a bake's texture or meshes (NpcBakes, about 1 ms a
            // frame): the move then waits for the next frame rather than adding its cost to this one
            if (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds > budget) break;
            pendingBake.RemoveAt(k);
            if (gate != null) gate.Settle(p);   // stopped off screen: it pays what it owes first
            i.FaceTex?.Release();
            i.Baked = bake.Apply(i.Visual);
            i.Baked.Bind(i.Skel);
            FreeToBake(i);
            var lib = p.GetAnimationLibrary(DefaultLibrary);
            foreach (var name in lib.GetAnimationList())
            {
                string n = name;
                if (n.Length < 2 || n[0] != 's' || !int.TryParse(n.AsSpan(1), out int seq)) continue;
                var clip = Clip(i, seq, lib.GetAnimation(name));
                if (clip != null) lib.AddAnimation(name, clip);
            }
            gate?.SetPoseFree(p);
            Mirror(i, 0f, AnimClock.Now, hold: false);
            i.FaceTex?.Restore();
            // the boost's materials gathered before the move are the ones Apply replaced: gather the baked body's and give
            // them the scale last written (SetColorScale, util.cpp:717, writes every render object the actor draws). After the
            // face's restore: an emotion layer it puts back is the material the face draws, and the one the boost must track
            if (i.BoostMaterials != null)
            {
                i.BoostMaterials.Clear();
                GatherBoostMaterials(i.Visual, i.BoostMaterials);
                BoostMaterials.Add(i.BoostWatch, i.Visual);
                i.BoostSwaps = i.BoostWatch.Stamp;
                foreach (var m in i.BoostMaterials) m.SetShaderParameter(ShaderParam.ColorBoost, i.Boost.Scale);
            }
            BakedBodies++;
            SwappedBodies++;
        }
    }

    /// <summary>The players' one animation library, and each sequence's animation name on it ("s" and the sequence id) as text
    /// and as its StringName, made once: a play hands the player the kept name rather than a new StringName a call (each new
    /// one is a tracked object the finalizer frees after it outlived a collection).</summary>
    static readonly StringName DefaultLibrary = "";
    static readonly Dictionary<int, (string Text, StringName Key)> seqNames = new();
    static readonly Dictionary<StringName, int> seqOfKey = new();

    static (string Text, StringName Key) SeqName(int seqId)
    {
        if (!seqNames.TryGetValue(seqId, out var n))
        {
            string text = $"s{seqId}";
            seqNames[seqId] = n = (text, new StringName(text));
            seqOfKey[n.Key] = seqId;
        }
        return n;
    }

    /// <summary>The sequence id of an animation name on a player; a name made elsewhere is read from its text.</summary>
    static bool SeqOf(StringName key, out int seq)
    {
        if (seqOfKey.TryGetValue(key, out seq)) return true;
        string cur = key;
        return !string.IsNullOrEmpty(cur) && cur[0] == 's' && int.TryParse(cur.AsSpan(1), out seq);
    }

    /// <summary>The player is on <paramref name="key"/>; the name it hands out is freed here rather than by the finalizer.</summary>
    static bool OnAnimation(AnimationPlayer p, StringName key)
    {
        using var cur = p.CurrentAnimation;
        return cur == key;
    }

    static bool Mirror(Inst i, float fade, double now, bool hold)
    {
        var p = i.Player;
        if (i.Baked == null || p == null || !GodotObject.IsInstanceValid(p)) return false;
        using var cur = p.AssignedAnimation;
        if (!SeqOf(cur, out int seq)) return false;
        var anim = p.GetAnimation(cur);
        int loop = anim == null ? AnimBake.LoopHold : anim.LoopMode switch
        {
            Godot.Animation.LoopModeEnum.Linear => AnimBake.LoopRepeat,
            Godot.Animation.LoopModeEnum.Pingpong => AnimBake.LoopPingPong,
            _ => AnimBake.LoopHold,
        };
        i.Baked.Mirror(seq, p.CurrentAnimationPosition, (float)p.SpeedScale, p.IsPlaying() && !hold, now, fade, loop);
        return true;
    }

    /// <summary>The gate's reach for <paramref name="seqId"/> now that the player holds <paramref name="a"/>; a sequence whose
    /// reach was not taken (its clip was built before the gate was there) keeps the player seen everywhere.</summary>
    void Widen(Inst i, int seqId, Godot.Animation a)
    {
        if (gate == null) return;
        gate.Widen(i.Player, i.Model.Reach.TryGetValue(seqId, out float reach) ? reach : float.PositiveInfinity, a);
    }

    /// <summary>Before the npc's player is read: the time it owes while stopped off screen is paid first.</summary>
    AnimationPlayer Settle(Inst i)
    {
        if (gate != null && i.Player != null) gate.Settle(i.Player);
        if (i.Baked != null) BakedPlayer.Pose(i.Skel);   // the bones a read takes: the bake's at the clock
        return i.Player;
    }

    /// <summary>Before the npc's player plays, seeks, pauses or resumes: it pays what it owes and runs from this frame.</summary>
    void Wake(Inst i)
    {
        if (gate != null && i.Player != null) gate.Wake(i.Player);
    }

    /// <summary>How long after a start or seek the gate leaves a player running, in its own time: past the 0.12 s cross-fade
    /// of a play (and a queued sequence's start) with room to spare.</summary>
    const double FadeSettle = 0.25;

    /// <summary>
    /// Whether only the drawn pose depends on the npc's player clock until the next play, seek or read (each settles it):
    /// - playing (a stopped player costs nothing, and its next Play starts a frame later than a running one's);
    /// - alive (a death sequence's finish shows its exp), not stun-paused, not in a cast's loop (its steps seek the player);
    /// - on a looping sequence past its cross-fade, or past a one-shot's end and the start of the idle it queued, so nothing
    ///   is queued and no AnimationChanged comes;
    /// - nothing hung under the skeleton (<see cref="Hung"/>: an effect on a bone or dummy follows the pose).
    /// </summary>
    bool MayStop(Inst i)
    {
        if (i.Dead || i.StunPaused || i.PlaySpeed <= 0 || i.Player == null || !i.Player.IsPlaying()) return false;
        if (i.CastEnded < 0 && i.CastSeq >= 0 && i.Sequence == i.CastSeq) return false;
        double settled = i.PlayLoops ? i.PlayedAt + FadeSettle / i.PlaySpeed : i.PlayEnds + FadeSettle;
        if (Now < settled) return false;
        return i.Skel == null || !Hung(i);
    }

    /// <summary>
    /// Whether something added under the skeleton since the body was built follows the pose: an effect's bone node or dummy
    /// with a part on it or a sound following it (EffectBoneNode3D.Idle, EffectDummyNode3D.Asleep), or any other node (a held
    /// node). The effect nodes are shared and stay once made, so an empty one left by an ended effect is no reason to pose.
    /// The added nodes come after the build's (AddChild appends); a build child gone shifts the range onto a build node,
    /// which counts as hung (the pose goes on, as before).
    /// </summary>
    static bool Hung(Inst i)
    {
        var sk = i.Skel;
        int n = sk.GetChildCount();
        if (n == i.SkelChildren) return false;
        ulong frame = Engine.GetProcessFrames();
        for (int k = System.Math.Max(0, i.SkelChildren); k < n; k++)
        {
            var c = sk.GetChild(k);
            if (c is EffectBoneNode3D b ? !b.Idle(frame) : c is not EffectDummyNode3D d || !d.Asleep) return true;
        }
        return false;
    }

    /// <summary>CAnimationManager::PlayAnimation (animationmanager.cpp:238-290): <paramref name="force"/> (bForce) plays the sequence
    /// from its start even when it is the one playing; without it a Play of the playing sequence goes on where it is. A start
    /// times the sequence's "end" key from now by its kf's own cycle (<see cref="Inst.SeqEnd"/>), whatever state played it:
    /// the key's EndOfSequence goes to the running state (CStateManager::OnEndOfSequence, statemanager.cpp:510-514).
    /// The clip runs by its kf's cycle (<see cref="ClipCache"/>); a sequence that does not loop has Idle_A queued after it, a
    /// play option of this port's: with <paramref name="hold"/> it holds its last frame instead, as the dead state's do.</summary>
    void Play(Inst i, int seqId, float speed = 1f, bool force = false, bool hold = false)
    {
        var a = Anim(i.Model, seqId, i.Baked != null);
        // the play sets the height off the ground from the name first (animationmanager.cpp:266-271), 0 for one the body lacks
        i.LiftDropped = a == null;
        if (a == null) { SequencesMissing++; LiftSet(i); return; }
        var (name, key) = SeqName(seqId);
        if (i.StunPaused) ShiftClock(i, Now);   // a play in a pause: the new sequence stands at its start until the resume
        if (force || i.Playing != name)
            i.SeqEnd = i.Model.Ends.TryGetValue(seqId, out var end)
                ? Ms2.Net.Replay.SequenceEndClock.Start(Now, end.EndKey, end.Duration, end.Loops, Math.Max(speed, 0.01f))
                : Ms2.Net.Replay.SequenceEndClock.None;
        Wake(i);
        var lib = i.Player.GetAnimationLibrary(DefaultLibrary);
        if (!lib.HasAnimation(key)) lib.AddAnimation(key, Clip(i, seqId, a));
        bool again = force && (OnAnimation(i.Player, key) || i.StunPaused && i.Playing == name);   // a paused player names no current animation
        i.Player.Play(key, 0.12);
        if (again) i.Player.Seek(0, true);
        if (again || (force && i.FaceKeySeq == seqId)) i.FaceKeys.Restart();
        i.Player.SpeedScale = speed;
        SyncBaked(i, 0.12f);
        Widen(i, seqId, a);
        i.Playing = name; i.Sequence = seqId; SequencesPlayed++;
        LiftSet(i);
        StartClock(i, a, speed);
        if (!i.PlayLoops)
        {
            var idle = hold || i.Model.HoldsLast.Contains(seqId) ? null : i.Model.Kfm.ByName("Idle_A");
            if (idle != null && idle.Id != seqId)
            {
                var ia = Anim(i.Model, idle.Id, i.Baked != null);
                if (ia != null)
                {
                    var ikey = SeqName(idle.Id).Key;
                    if (!lib.HasAnimation(ikey)) lib.AddAnimation(ikey, Clip(i, idle.Id, ia));
                    i.Player.Queue(ikey);
                    Widen(i, idle.Id, ia);   // the queued idle plays with no Play call of its own
                }
            }
        }
    }

    /// <summary>
    /// The layer's clock of the sequence the player was just told to play: when it started, its speed, whether its kf loops
    /// and when its first pass ends. Every play sets all four: a baked body's text keys are read by them (<see cref="StepNpcKeys"/>),
    /// so a play that left the last sequence's there threw its keys at that one's time and once per pass of that one's loop.
    /// Kept once per play, so the skill state's end (SkillEnd) reads no animation state each frame; from the player's
    /// position, since a Play of the animation already playing goes on from where it is rather than from its start.
    /// A looping kf's "end" key is thrown once per pass (NiControllerSequence.cpp:542-589), so its first pass ends there too.
    /// </summary>
    void StartClock(Inst i, Godot.Animation a, float speed)
    {
        double rate = Math.Max(speed, 0.01f), at = i.Player.CurrentAnimationPosition;
        i.PlayedAt = Now - at / rate; i.PlaySpeed = speed;
        i.PlayEnds = Now + Math.Max(i.Player.CurrentAnimationLength - at, 0) / rate;
        i.PlayLoops = a.LoopMode != Godot.Animation.LoopModeEnum.None;
    }

    /// <summary>The time the sequence stood still, from <see cref="Inst.PausedAt"/> to <paramref name="at"/>, taken out of its
    /// clock: its keys, its "end" key and the end of its first pass come as much later. The client's goes on from where it stood
    /// (NiActorManager::SetPaused; NiControllerManager::Update unpauses each sequence at the resume, NiControllerManager.cpp:175-196).</summary>
    static void ShiftClock(Inst i, double at)
    {
        double held = at - i.PausedAt;
        i.PlayedAt += held;
        i.PlayEnds += held;
        i.SeqEnd = i.SeqEnd.Resumed(i.PausedAt, at);
        i.PausedAt = at;
    }

    /// <summary>A live npc by object id (WorldService::FindObjectById), dead or not; null when there is none.</summary>
    public World.FieldNpcs.Placed Placed(int id) => inst.TryGetValue(id, out var i) ? i.Talk : null;

    /// <summary>A live npc's position in client space (z up, vfunc_18), dead or not; null when it is not here.</summary>
    public System.Numerics.Vector3? ClientPosition(int id)
    {
        if (!inst.TryGetValue(id, out var i) || i.Root == null || !GodotObject.IsInstanceValid(i.Root)) return null;
        var g = i.Root.GlobalPosition;
        return new System.Numerics.Vector3(g.X, -g.Z, g.Y);
    }

    /// <summary>The centre of the npc's body box (CNpc::GetCollision's CBoxCollision, dropitem.cpp:503-513) in client space; null for an
    /// npc that is not here or whose row has no box.</summary>
    public System.Numerics.Vector3? BoxCentre(int id)
    {
        if (ClientPosition(id) is not { } p || !inst.TryGetValue(id, out var i) || (i.Talk?.Row ?? i.Model?.Row) is not { CollisionShape: "box" } row) return null;
        System.Numerics.Vector3? bound = i.RideOwner != 0 && ActorPosOf(i.RideOwner) is { } owner ? owner - p : null;
        return Ms2.Ui.Skills.SkillHit.NpcBody(row, p, i.Yaw, i.ScaleAc * i.BuffRatio, bound, SequenceLift(i)).Center;
    }

    /// <summary>
    /// The live npcs' body boxes for an own attack's area pick, in client space (z up): CNpc::BuildCollision
    /// (unit_14108e1e0_npcactorandvibrate.cpp:1648) gives a box only to an npc whose collision shape is "box". The box stands
    /// at the npc's collision offset (or at the owner it is bound to), lifted with its sequence and at the body's scale.
    /// Dead npcs stay in (hp 0, the corpse's hitAble) for <see cref="Ms2.Ui.Skills.SkillHit.FilterTarget"/>: team is the row's
    /// friendly (CNpc::vfunc_116; a pet's is always 1, CPet::vfunc_116), the class its npc class.
    /// Hidden is FilterTarget's untargetable test (basecollision.cpp:797-805): the npc's buff list hides it
    /// (AdditionalCliList::IsHidden, additionalcli_2.cpp:536, <see cref="BuffHidden"/>) or it has the hide reason 6 or 7.
    /// Dead is PCBase::IsDead (CNpc::vfunc_125 sets it at the death), which the auto target keeps apart.
    /// Parts is whether the npc has node collision boxes (m_arrE68, one per &lt;nodeCollisions&gt; row); on a model with a
    /// skeleton they are posed at their nodes (CNpc::vfunc_50 @0x141095bd0, <see cref="Ms2.Ui.Skills.SkillHit.NodeBox"/>) and
    /// the pick tests them instead of the body box (<see cref="Ms2.Ui.Skills.HitCandidate.PartsPosed"/>).
    /// On a placeholder or a model without a skeleton the parts cannot be posed: the client keeps such a box unposed at its
    /// origin and still tests it (CNpc::vfunc_50 :2163-2172 poses only a box whose root and node are found;
    /// CBaseCollision::Detect, basecollision.cpp:259-284), so the npc could not be hit at all; the body box stands for them
    /// here (a placeholder is ours alone). The server boxes (m_arrE88, the all-anchors pick) are reached only by a magic with
    /// m_n534, which no area pick here makes (<see cref="Ms2.Ui.Skills.SkillHit"/>'s pick notes; link magics carry their own
    /// m_n534 note in <see cref="Ms2.Ui.Hud.LinkMagics"/>).
    /// Ground is the npc's ground point (PCBase::FUN_141678710, <see cref="Ms2.Net.Replay.NpcGroundPoint"/>), the one a
    /// cube-path magic aims at.
    /// A dead npc in its dead state 0xc whose row has &lt;corpse hitAble&gt; (FUN_1410930a0) is hit by its corpse box
    /// (<see cref="CorpseBox"/>) in place of its body box.
    /// </summary>
    public void HitCandidates(List<Ms2.Ui.Skills.HitCandidate> into)
    {
        foreach (var (id, i) in inst)
        {
            var row = i.Talk?.Row ?? i.Model?.Row;
            if (row == null || row.CollisionShape != "box" || i.Root == null) continue;
            var g = i.Root.GlobalPosition;
            var p = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
            int parts = PoseParts(i, row.NodeCollisions);
            bool corpse = i.Dead && row.CorpseHitAble && i.State == 0xc;
            Ms2.Ui.Skills.HitBox corpseBox = default;
            if (corpse && !CorpseBox(row, i, p, out corpseBox)) continue;   // vfunc_50 places no corpse box: nothing to hit
            System.Numerics.Vector3? bound = i.RideOwner != 0 && ActorPosOf(i.RideOwner) is { } owner ? owner - p : null;
            float lift = SequenceLift(i);
            into.Add(new Ms2.Ui.Skills.HitCandidate
            {
                PartsPosed = parts >= 0, PartBoxes = parts > 0 ? i.PartBoxes.AsMemory(0, parts) : default,
                Id = id, Position = p, RotZ = i.Yaw,
                Body = corpse ? corpseBox : Ms2.Ui.Skills.SkillHit.NpcBody(row, p, i.Yaw, i.ScaleAc * i.BuffRatio, bound, lift),
                Kind = i.Pet ? Ms2.Ui.Skills.HitKind.Pet : Ms2.Ui.Skills.HitKind.Npc, PetOwned = i.Pet && i.PetOwner != 0, PetOfSelf = i.Pet && i.PetOwner != 0 && i.PetOwner == SelfObjectId(), Team = Ms2.Ui.Items.PetActor.TeamOf(i.Pet, row.Friendly), Hp = i.Dead ? 0 : i.HpCur, HpMax = i.HpMax, NpcClass = row.Class,
                CorpseHit = corpse, Dead = i.Dead, DefenceMaterial = row.DefenceMaterial, Boss = row.IsBoss, FixedBig = row.FixedBigMonster,
                CollisionOffset = Ms2.Ui.Skills.SkillHit.CollisionOffset(row), BoundOffset = bound, Lift = lift,
                Parts = row.NodeCollisions.Length != 0,
                Ground = i.GroundPoint.Under(p, stepProbe ??= new StepProbe(parent)),
                Hidden = BuffHidden(id) || HasHideReason(i, Ms2.Ui.AutoHideZones.HideReason) || HasHideReason(i, Ms2.Ui.FieldSightBand.HideReason),
            });
        }
    }

    /// <summary>GameObject m_unk_108 of the npc: the playing sequence's height off the ground (vfunc_43 from
    /// AnimationManager's play, animationmanager.cpp:267-269), 0 while the last sequence asked for is missing from the model;
    /// the next play of one it has sets it again (a revived npc whose death sequence was missing gets its height back).</summary>
    static float SequenceLift(Inst i) =>
        !i.LiftDropped && i.Model != null && i.Model.Lift.TryGetValue(i.Sequence, out var l) ? l : 0;

    /// <summary>
    /// The box a hittable corpse is hit by (CNpc::vfunc_125 :2136-2143 puts it in place of the body box; CNpc::vfunc_50
    /// :2183-2208 poses it at the npc's place lifted by the playing sequence's height off the ground, pos + (0, 0, m_unk_108),
    /// the facing turned by the corpse rotation of the dead state's sequence, <see cref="Ms2.Ui.Skills.SkillHit.CorpseRotation"/>).
    /// False when the rotation list is empty: vfunc_50 returns before placing it, so the new box is not at the npc and
    /// nothing hits the corpse here (its body box was already replaced by vfunc_125).
    /// </summary>
    static bool CorpseBox(NpcRow row, Inst i, System.Numerics.Vector3 p, out Ms2.Ui.Skills.HitBox box)
    {
        var placed = Ms2.Ui.Skills.SkillHit.CorpsePlaced(row, i.DeadAnim, p, i.Yaw, SequenceLift(i));
        box = placed.GetValueOrDefault();
        return placed.HasValue;
    }

    /// <summary>The npc's buff list hides it (AdditionalCliList::IsHidden, its motion's hide); the remote layer keeps the npc lists.</summary>
    public Func<int, bool> BuffHidden = _ => false;

    /// <summary>PCBase::FUN_14166cb00: the hide reason's bit is set.</summary>
    static bool HasHideReason(Inst i, int reason) => (i.HideReasons & (1 << reason)) != 0;

    /// <summary>The npc's buff list alpha (AdditionalCliList::ComputeAlphaBlending), 1 without a list; the remote layer keeps the lists.</summary>
    public Func<int, float> BuffAlpha = _ => 1f;

    /// <summary>
    /// WorldService::UpdateNpcVisibility (@0x141bd6c40, worldservice_1.cpp:7839-7945) on every npc: the hide reason 7 by the
    /// field's sight band from <paramref name="viewer"/> (<see cref="Ms2.Ui.FieldSightBand"/>), and the body alpha: in the
    /// edge band min(buff alpha, fade) on every frame, inside it min(buff alpha, 1) on the way in
    /// (<see cref="Ms2.Ui.FieldSightBand.Alpha"/>). A dead npc is in the state 0xc, which the client leaves alone; as an npc it
    /// stays shown inside the band. The alpha is walked over the model only when its value changed (the client's SetAlpha is
    /// per frame; the buff list's own alpha change in the same frame is read here, so the value is the same).
    /// The name highlight (SetEntityHighlight, :7889-7892, :7931-7932) is dead in the client: it needs WorldService m_a98, which
    /// only FUN_141bd7350 sets and that has no caller in the recovered source (m_a98 is cleared at :7790 and :10138); it is the
    /// model outline material, not drawn here.
    /// </summary>
    public void ApplySightBand(System.Numerics.Vector3 viewer, float sight, float up, float down, float edge)
    {
        foreach (var (id, i) in inst)
        {
            if (i.Root == null || !GodotObject.IsInstanceValid(i.Root)) continue;
            var g = i.Root.GlobalPosition;
            int state = Ms2.Ui.FieldSightBand.State(viewer, new System.Numerics.Vector3(g.X, -g.Z, g.Y), sight, up, down, edge, out float fade);
            int objState = i.Dead ? Ms2.Ui.FieldSightBand.StateDead : 0;
            bool special = objState is Ms2.Ui.FieldSightBand.StateDead or Ms2.Ui.FieldSightBand.StateObserver;
            bool had = HasHideReason(i, Ms2.Ui.FieldSightBand.HideReason);
            SetHideReason(i, Ms2.Ui.FieldSightBand.HideReason, Ms2.Ui.FieldSightBand.HidesObject(state, objState, true));
            // the buff lists are kept by object id (id), not by the template id (i.NpcId)
            if (Ms2.Ui.SightFade.Step(BuffAlpha, id, i.Sight, state, had, special, fade, out float alpha)) NodeFade.SetCached(i.Root, i.SightMeshes, alpha);
        }
    }

    /// <summary>The hide reason 7 off every npc, when the field's sight band is gone. The client leaves it set
    /// (FUN_141bd6810 returns without a property, worldservice_1.cpp:7786-7792); here the npcs are shown again.</summary>
    public void ClearSightBand()
    {
        foreach (var (id, i) in inst)
        {
            if (i.Root == null || !GodotObject.IsInstanceValid(i.Root)) continue;
            SetHideReason(i, Ms2.Ui.FieldSightBand.HideReason, false);
            if (Ms2.Ui.SightFade.End(BuffAlpha, id, i.Sight, out float alpha)) NodeFade.SetCached(i.Root, i.SightMeshes, alpha);   // the edge fade ends with the band
        }
    }

    /// <summary>WorldService::FindNearestNpc for the talk key's poll (<see cref="World.NpcTalk.NearerTalkNpc"/>) over the live
    /// npcs, without an allocation. A dead npc still in the field is a candidate (the search never looks at death,
    /// worldservice_1.cpp:6438-6480; <see cref="Ms2.Quest.TalkGate"/>).</summary>
    public World.FieldNpcs.Placed NearestTalkable(int friendly, Vector3 me, Vector3 face, float range, bool frontOnly)
    {
        World.FieldNpcs.Placed best = null;
        float bestD = float.MaxValue;
        foreach (var i in inst.Values)
            if (i.Talk != null) World.NpcTalk.NearerTalkNpc(i.Talk, friendly, me, face, range, frontOnly, ref best, ref bestD);
        return best;
    }

    /// <summary>The live npcs, for the talk (a dead one included, <see cref="NearestTalkable"/>).</summary>
    public IEnumerable<World.FieldNpcs.Placed> Talkable => inst.Values.Where(x => x.Talk != null).Select(x => x.Talk);

    /// <summary>The npc's object kind for its effects (CNpc::vfunc_58): 6 for a boss, else 5; a pet's CPet::vfunc_58, 2 when
    /// its owner is the local player (<see cref="SelfObjectId"/>), else 4; 0 for no such npc.</summary>
    public int CasterKind(int id) => !inst.TryGetValue(id, out var i) ? 0 : CasterKind(i);

    int CasterKind(Inst i) =>
        i.Pet ? Ms2.Audio.SoundMusicEffectState.CasterKindForPet(i.PetOwner != 0 && i.PetOwner == SelfObjectId())
        : table.Find(i.NpcId)?.IsBoss == true ? Ms2.Audio.SoundMusicEffectState.CasterBoss : Ms2.Audio.SoundMusicEffectState.CasterNpc;

    /// <summary>Whether the npc of <paramref name="id"/> is hostile (CNpc::vfunc_116 / Friendly == 0, not a pet).
    /// Friendly town NPCs, quest allies, story companions (Friendly &gt; 0) and pets return false even though
    /// <see cref="CasterKind(int)"/> returns 5 for all non-boss NPCs.</summary>
    public bool IsHostileNpc(int id) => inst.TryGetValue(id, out var i) && IsHostileNpc(i);

    bool IsHostileNpc(Inst i) =>
        !i.Pet && (i.Talk?.Row ?? i.Model?.Row ?? table.Find(i.NpcId)) is { } row
        && Ms2.Formats.Options.ReadabilityOptions.IsHostileNpc(row.Friendly, false);

    /// <summary>The local player's object id (a pet's owner test), 0 without one.</summary>
    public Func<int> SelfObjectId = () => 0;

    public (Node3D root, float height, float yaw)? Info(int id) =>
        inst.TryGetValue(id, out var i) ? (i.Root, i.Height, i.Placeholder ? 0 : i.Visual.Rotation.Y) : null;

    /// <summary>The npc of the object id as StateHold reads it: its npc id, whether it is dead and its visual.</summary>
    public bool HoldInfo(int id, out int npcId, out bool dead, out Node3D visual)
    {
        if (!inst.TryGetValue(id, out var i)) { npcId = 0; dead = false; visual = null; return false; }
        npcId = i.NpcId; dead = i.Dead; visual = i.Placeholder ? null : i.Visual;
        return true;
    }

    /// <summary>vfunc_116 of the npc of the object id: CNpc's is its row's friendly (0 without a row or for an unknown id), CPet's
    /// always 1 (<see cref="Ms2.Ui.Items.PetActor.TeamOf"/>).</summary>
    public int TeamOf(int id) => inst.TryGetValue(id, out var i) ? Ms2.Ui.Items.PetActor.TeamOf(i.Pet, (i.Talk?.Row ?? i.Model?.Row)?.Friendly ?? 0) : 0;

    static readonly NodePath HoldSkeletonPath = "Model/" + ModelBuilder.SkeletonName;

    /// <summary>The npcs <see cref="NearestHold"/> settled and posed, since the start (each has a hold node).</summary>
    public static int HoldSettles;

    /// <summary>
    /// WorldService::FindNearestActor (@0x141bc9830, worldservice_1.cpp:5143) over the field's npcs: m_0e8 holds every
    /// object OnObjectCreated registers (worldservice_1.cpp:3149), and CNpc keeps PCBase::vfunc_119, so its body's
    /// Hold_PointNN nodes count as a PC's do. Each npc not dead whose nearest node lies within <paramref name="maxDist"/>
    /// and is <see cref="RemoteLayer.Nearer"/> than the pick (<paramref name="best"/>, <paramref name="id"/>,
    /// <paramref name="node"/>) replaces it; true when the pick changed. A placeholder has no skeleton.
    /// </summary>
    public bool NearestHold(Godot.Vector3 from, float maxDist, ref float best, ref int id, ref string node)
    {
        bool changed = false;
        foreach (var (objectId, i) in inst)
        {
            if (i.Dead || i.Placeholder || i.Visual == null || !GodotObject.IsInstanceValid(i.Visual)) continue;
            // a body without a hold node has no distance (float.MaxValue): it is passed before its owed time is paid
            // (Settle advances a player the off-screen gate stopped) and before its bake is posed
            var sk = i.Visual.GetNodeOrNull<Skeleton3D>(HoldSkeletonPath);
            if (!RemoteLayer.HasHoldPoints(sk)) continue;
            HoldSettles++;
            Settle(i);
            float d = RemoteLayer.NearestHoldNode(sk, null, from, out string n);
            if (d > maxDist || !RemoteLayer.Nearer(d, objectId, best, id)) continue;
            best = d;
            id = objectId;
            node = n;
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// The <see cref="Ms2.Ui.Hud.DamageHitAnchors"/> of an npc: false unless its row has property tag 0x1d
    /// "collision_position" (CNpcData::HasPropertyTag, npcdata.cpp:1387). The client's anchors (CNpc::BuildCollision,
    /// m_arrE68) are one box per &lt;nodeCollisions&gt; row whatever the model has, so whether a mode 5 packet ends
    /// (scenestategame.cpp:7802, an empty array) follows the rows only:
    /// - a tagged row without rows: true with <paramref name="into"/> empty, placeholder or not;
    /// - else <paramref name="into"/> (cleared first) gets in client space the center of each box whose node the skeleton
    ///   has, at the node's world transform, rotation only (vfunc_50, <see cref="Ms2.Ui.Hud.DamageHitEffects.NodeBoxCenter"/>);
    /// - a tagged row with rows on a placeholder, a model without a skeleton, or a skeleton with none of the nodes: false
    ///   (the target's position), since the client's boxes are there but this port cannot place them.
    /// STILL-OPEN: a row whose node the model lacks keeps its box in the client, unplaced by vfunc_50 (:2169), so its
    /// center is the NxBox center never set; here that row is left out of the nearest pick.
    /// </summary>
    public bool CollisionAnchors(int id, List<System.Numerics.Vector3> into)
    {
        if (!inst.TryGetValue(id, out var i)) return false;
        var row = i.Talk?.Row ?? i.Model?.Row;
        if (row == null || !row.CollisionPosition) return false;
        into.Clear();
        var rows = row.NodeCollisions;
        if (rows.Length == 0) return true;
        var sk = NodeSkeleton(i, rows);
        if (sk == null) return false;
        var skWorld = sk.GlobalTransform;
        for (int k = 0; k < rows.Length; k++)
        {
            if (!NodeWorld(i, sk, skWorld, k, out var w)) continue;
            var q = w.Basis.Orthonormalized().GetRotationQuaternion();
            into.Add(Ms2.Ui.Hud.DamageHitEffects.NodeBoxCenter(rows[k].Volume, rows[k].Offset,
                new System.Numerics.Quaternion(q.X, q.Y, q.Z, q.W), new System.Numerics.Vector3(w.Origin.X, w.Origin.Y, w.Origin.Z)));
        }
        return into.Count != 0;
    }

    /// <summary>The npc's skeleton the &lt;nodeCollisions&gt; rows' nodes are looked up on (their bones found once), settled to
    /// the clock; null with no rows, on a placeholder or a model without a skeleton in the tree.</summary>
    Skeleton3D NodeSkeleton(Inst i, Ms2.Formats.World.NpcNodeCollision[] rows)
    {
        if (rows.Length == 0 || i.Placeholder || i.Visual == null || !GodotObject.IsInstanceValid(i.Visual)) return null;
        var sk = i.Visual.GetNodeOrNull<Skeleton3D>(HoldSkeletonPath);
        if (sk == null || !sk.IsInsideTree()) return null;
        Settle(i);
        if (i.AnchorBones == null)
        {
            i.AnchorBones = new int[rows.Length];
            for (int k = 0; k < rows.Length; k++) i.AnchorBones[k] = ModelBuilder.FindBone(sk, rows[k].TargetNode);
        }
        return sk;
    }

    /// <summary>Row <paramref name="k"/>'s node's world transform in client space (GetWorldTranslate / GetWorldRotate,
    /// vfunc_50 :2169); false when the skeleton lacks the node.</summary>
    static bool NodeWorld(Inst i, Skeleton3D sk, Transform3D skWorld, int k, out Transform3D w)
    {
        int b = i.AnchorBones[k];
        w = b < 0 ? default : RemoteLayer.ToClient * (skWorld * sk.GetBoneGlobalPose(b));
        return b >= 0;
    }

    /// <summary>
    /// CNpc::vfunc_50 @0x141095bd0 (unit_14108e1e0_npcactorandvibrate.cpp:2163-2172) for the area pick: each
    /// &lt;nodeCollisions&gt; row's box posed at its node (<see cref="Ms2.Ui.Skills.SkillHit.NodeBox"/>, the node's rotation
    /// orthonormalized) into <see cref="Inst.PartBoxes"/>. The count posed, the rows whose node the model lacks left out; -1
    /// when they cannot be posed (<see cref="NodeSkeleton"/>), so the body box stands for them. The client poses them once a
    /// frame (GameObject::vfunc_53 calls vfunc_50); here the first pick of a frame poses them and the frame's other picks
    /// (each magic's tick, a hit packet's, the own attack's) read those boxes.
    /// </summary>
    int PoseParts(Inst i, Ms2.Formats.World.NpcNodeCollision[] rows)
    {
        ulong frame = Engine.GetProcessFrames();
        if (i.PartsFrame == frame) return i.PartsCount;
        i.PartsFrame = frame;
        return i.PartsCount = PosePartsNow(i, rows);
    }

    int PosePartsNow(Inst i, Ms2.Formats.World.NpcNodeCollision[] rows)
    {
        var sk = NodeSkeleton(i, rows);
        if (sk == null) return -1;
        if (i.PartBoxes == null || i.PartBoxes.Length != rows.Length) i.PartBoxes = new Ms2.Ui.Skills.HitBox[rows.Length];
        var skWorld = sk.GlobalTransform;
        int n = 0;
        for (int k = 0; k < rows.Length; k++)
        {
            if (!NodeWorld(i, sk, skWorld, k, out var w)) continue;
            var m = w.Basis.Orthonormalized();
            i.PartBoxes[n++] = Ms2.Ui.Skills.SkillHit.NodeBox(rows[k].Volume, rows[k].Offset,
                new System.Numerics.Vector3(w.Origin.X, w.Origin.Y, w.Origin.Z),
                new System.Numerics.Vector3(m.Column0.X, m.Column0.Y, m.Column0.Z),
                new System.Numerics.Vector3(m.Column1.X, m.Column1.Y, m.Column1.Z),
                new System.Numerics.Vector3(m.Column2.X, m.Column2.Y, m.Column2.Z));
        }
        return n;
    }

    /// <summary>Plays a named kfm sequence on an npc at 1, without the cast's rules (<see cref="PlayCastSequence"/>).
    /// Returns the animation's name on the body, null when it did not play.</summary>
    public string PlaySequence(int id, string name)
    {
        FlushMoves(id);   // the blocks sent before this play first
        if (!inst.TryGetValue(id, out var i) || i.Dead) return null;
        if (i.Pending != null) { PendPlay(i, name, 1f, false); return null; }
        if (i.Model == null) return null;
        var seq = i.Model.Kfm.ByName(name);
        if (seq == null) { i.LiftDropped = true; LiftSet(i); return null; }   // animationmanager.cpp:266-271: the height is 0 first
        Play(i, seq.Id);
        return i.Sequence == seq.Id ? i.Playing : null;
    }

    /// <summary>
    /// StateSkill::FUN_1417f0940 (@0x1417f0940, stateskill.cpp:2206-2251)'s play of a cast's <paramref name="motion"/> on an npc:
    /// at GetMotionSpeedScale (<see cref="Ms2.Net.Replay.AttackSpeedRate.NpcMotion"/>: CalcNpcAsiR of the npc's attack speed and
    /// the motion's sequenceSpeed, or the sequence speed as is for move type 3), forced from its start (bNoBlend, PlayAnimation's
    /// third argument) when it is the npc's last cast sequence again (m_strSequence), the
    /// motion has a startNoneBlendDelay, does not play idle on the skill's end, or the skill is immediateActive
    /// (<paramref name="immediateActive"/>). Returns the animation's name on the body, null when it did not play.
    /// The client stores FUN_14166dbf0's name (pcbase.cpp:1507, CAnimationManager::ResolveAnimationName,
    /// animationmanager.cpp:209-238): for an npc the name itself when the body has it, "" when not (the prefix is only for
    /// an owner of class 0x6200003, FUN_14099eef0 :382). Keeping the name instead compares the same: a later motion
    /// that plays is on the body, so it equals a stored name only when that name was its own, which was on the body too.
    /// </summary>
    public string PlayCastSequence(int id, Ms2.Formats.World.SkillMotion motion, bool immediateActive)
    {
        FlushMoves(id);   // the blocks sent before this play first
        if (!inst.TryGetValue(id, out var i) || i.Dead || motion == null) return null;
        if (i.Pending != null)
        {
            PendPlay(i, motion.SequenceName, Ms2.Net.Replay.AttackSpeedRate.NpcMotion(i.AttackSpeed, motion.SequenceSpeed, motion.MoveType), true);
            return null;
        }
        if (i.Model == null) return null;
        string name = motion.SequenceName;
        bool force = motion.StartsForced(i.LastCastSequence, immediateActive);
        i.CastSpeed = Ms2.Net.Replay.AttackSpeedRate.NpcMotion(i.AttackSpeed, motion.SequenceSpeed, motion.MoveType);
        i.LastCastSequence = name;
        var seq = i.Model.Kfm.ByName(name);
        if (seq == null) { i.LiftDropped = true; LiftSet(i); return null; }   // animationmanager.cpp:266-271: the height is 0 first
        Play(i, seq.Id, i.CastSpeed, force);
        if (LiveSession.LiveCheck) GD.Print($"live: npc {id} cast {name} at speed {i.CastSpeed:0.###} (attack speed {i.AttackSpeed}, sequenceSpeed {motion.SequenceSpeed}){(force ? ", from its start" : "")}");
        return i.Sequence == seq.Id ? i.Playing : null;
    }

    /// <summary>FUN_141673ce0's test (PlayCastStartEffect, stateskill.cpp:1825-1827): the npc's record list already holds the cast
    /// <paramref name="castUid"/> at <paramref name="motionIndex"/>, so no skill state is entered and its sequence does not play
    /// again (the play is StateSkill's entry, FUN_1417f0940).</summary>
    public bool CastRecorded(int id, long castUid, int motionIndex) => inst.TryGetValue(id, out var i) && HasCast(i, castUid, motionIndex);

    static bool HasCast(Inst i, long castUid, int motionIndex) => i.Cast != null && i.CastUid == castUid && i.CastMotion == motionIndex;

    /// <summary>A Stat packet's attack speed (stat 0xd) for the npc <paramref name="id"/> (CNpc::vfunc_90's SetStat).</summary>
    public void SetAttackSpeed(int id, long current)
    {
        if (inst.TryGetValue(id, out var i)) i.AttackSpeed = current;
    }

    /// <summary>A Stat packet's movement speed (stat 0xe) for the npc <paramref name="id"/> (CNpc::vfunc_90's SetStat): its
    /// move-speed rate (PCBase::vfunc_96, calc_msiR), which the walk state compares each tick (<see cref="WalkStep"/>).</summary>
    public void SetMoveSpeed(int id, long current)
    {
        if (inst.TryGetValue(id, out var i)) i.MoveRate = Ms2.Net.Replay.MoveSpeedRate.Pc(current);
    }

    /// <summary>StateWalkNPC::vfunc_9 (@0x141800cb0, statewalk.cpp:451-463), each frame in the walk state: when the npc's
    /// move-speed rate or scale rate (<see cref="ScaleRate"/> of the buff list's multiplier) is not the pair the state keeps, it keeps
    /// them and plays the current sequence again from its start at m_f938, 1 for a CNpc (<see cref="Ms2.Net.Replay.NpcWalkRate"/>).
    /// The entry sets the pair to 1 and 1 and an npc's move-speed rate is 0.07 without a movement speed stat, so the first frame
    /// in the state plays the block's sequence again at 1.</summary>
    void WalkStep(Inst i)
    {
        if (!i.Walk.Tick(i.MoveRate, ScaleRateOf(i, i.BuffA8)) || i.Model == null || i.Sequence < 0) return;
        Play(i, i.Sequence, Ms2.Net.Replay.NpcWalkRate.ReplaySpeed, true);
        WalkReplays++;
        if (LiveSession.LiveCheck) GD.Print($"live: npc {i.Talk.ObjectId} walk replay {i.Playing} at {Ms2.Net.Replay.NpcWalkRate.ReplaySpeed} (move rate {i.MoveRate:0.###}, scale rate {i.Walk.Scale:0.###})");
    }

    /// <summary>PCBase::vfunc_112 on an npc (CNpc::vfunc_112 @0x141090740 returns early for a dead npc whose corpse is
    /// hittable): a hit sets the shown flag only while it is off, and only for the local player's. A dead npc's bar never
    /// draws either way.</summary>
    public void Damaged(int id, bool byLocalPlayer)
    {
        if (inst.TryGetValue(id, out var i) && !i.Dead && i.Bar is { Shown: false }) i.Bar.Shown = byLocalPlayer;
    }

    /// <summary>
    /// A hit record on the npc (<paramref name="kind"/>): CNpc::vfunc_33 for a cast's (@0x141097c40,
    /// unit_14108e1e0_npcactorandvibrate.cpp:1840), vfunc_34 for a dot's (@0x141098390) and vfunc_35 for a splash's
    /// (@0x141098940, :1957).
    /// - A cast's or a splash's total below 0 plays the npc's damage effect first (FUN_141098fb0(1), :1858 and :1976;
    ///   <see cref="PlayNpcEffect"/>). The dot plays none.
    /// - A cast's total below 0 by the own player arms the npc's shake (<see cref="Ms2.Ui.Skills.NpcVibrate.OnHit"/>,
    ///   :1869); <see cref="Process"/> moves the body with it. The dot and the splash do not shake.
    /// - A cast's total below 0 by the own player also adds the npc's colour boost (AddColorBoost(damagedColorScale, 0.1, 0.1),
    ///   DAT_1439f6ff4 and DAT_1439f6ff8, :1862-1865, before the shake); <see cref="Process"/> runs it.
    /// - A cast's total below 0 whose owner is not the own player (:1874-1880), and any splash's total below 0 (:1979-1982),
    ///   plays the hit sound of the attack's material on the npc's defenceMaterial at the npc's place
    ///   (<see cref="PlayHitSound"/>), after the shake.
    /// - Then, all three: a living npc whose current hp stat is 0 (FUN_141670a00(4), PCBase m_unk_1c0[2][4], pcbase.cpp:1967)
    ///   dies with its dead sound (vfunc_125(1), :1890-1892), whatever the hit's total.
    /// True when the shake armed.
    /// - A boss the own player's cast took health from goes in MyPC's set (FUN_14152e240, :1871), and the killing record
    ///   plays the boss's kill voice (:1889-1902, <see cref="PlayBossDeathVoice"/>); a dot's hit sound (vfunc_34, :1927-1935)
    ///   is RemoteLayer's (PlayRecordSounds).
    /// - The buffs' invoke effects of a cast's or a splash's record (PlayInvokeEffectsByEvent(1) unless the attack's
    ///   invokeEffectDisable, 0x141098aa1 in vfunc_35) play in the remote layer (RemoteLayer.PlayHitInvokeEffects); the boss
    ///   camera is <see cref="BossTargeted"/> above.
    /// - The death push (<see cref="DeathPush"/>): a cast's or a splash's record below 0 keeps its skill row and attack direction
    ///   (:1873-1874, :1983-1984), every cast keeps its hit basis (:1882-1890), and the killing cast or splash throws the body
    ///   (MakeDeadPhysXActor, :1892, :1987) before the death. A dot (vfunc_34) never throws it.
    /// - vfunc_113 (CNpc @0x141090820 -> PCBase::vfunc_113, pcbase.cpp:2733) is CBattleRecordManager::RecordDamage, fed per
    ///   packet by BattleRecordManager.Record in LiveSession; nothing more here.
    /// - The retail damage meters (individual 0x4edf, party 0x4e8c, chaos 0x4f23) are ported over the battle record manager
    ///   (vfunc_113 above). CDPSMeterSystem::OnDamage is developer-only and has nothing to port: it returns unless that log
    ///   records (IsRecording), and only the developer DPS dialog starts it (StartRecord, UIDPSDialog, uidpsdialog.cpp:146;
    ///   opened by a debug hotkey, UISceneGamePlay::HandleDebugHotkeys, uiscenegame.cpp:1262), whose movie ships only in
    ///   GfxDebug.m2d, not in the retail KMS2 or GMS2 data; the GMS2 x64 client has neither class.
    /// </summary>
    public bool Hit(int id, NpcHitKind kind, long totalDamage, bool byLocalPlayer, Ms2.Ui.Skills.HitOwner owner,
        Ms2.Ui.Skills.SkillAttackDamage attack, in Ms2.Ui.Skills.NpcHitPush push = default, bool ownerBoss = false, int ownerWeapon = -1,
        bool predicted = false)
    {
        FlushMoves(id);   // the blocks sent before this play first
        if (!inst.TryGetValue(id, out var i)) return false;
        var row = table.Find(i.NpcId);
        bool cast = kind == NpcHitKind.Cast;
        // nOwnerRel 1 (FUN_141bd19d0, :1846): the own PC's hit or the own ridee's (Ridee::vfunc_58 takes its rider's kind)
        bool ownRel = Ms2.Ui.Skills.CombatVoice.ObjectKind(owner, byLocalPlayer, ownerBoss) == 1;
        if (row != null && row.IsBoss && ownRel) BossTargeted?.Invoke(id);   // vfunc_33/34/35 (:1851, :1919, :1971)
        // predicted: the own hit's effect, flash and shake played at its hit check (PredictHit); the reply keeps the rest
        if (kind != NpcHitKind.Dot && totalDamage < 0) { if (!predicted) PlayNpcEffect(i, row, row?.DamageEffect); CorpseHitSequence(i, row); }
        if (cast && row != null && totalDamage < 0 && ownRel && !predicted)
        {
            i.Boost.Add(Now, row.DamagedColorScale, DamagedBoostDuration, DamagedBoostAccumRatio);
            if (byLocalPlayer) HitLatencyTrace.Row("flash", 0, 0, id);
        }
        if (cast && row != null && totalDamage < 0 && ownRel && row.IsBoss) bossHits.Add(id);   // MyPC::FUN_14152e240 (:1871)
        bool armed = cast && row != null && !predicted
            && i.Vibrate.OnHit(Now, totalDamage, ownRel, row.DamagedVibrateDuration, row.DamagedVibrateAmp, attack);
        if (row != null && totalDamage < 0 && (kind == NpcHitKind.Splash || (cast && !byLocalPlayer)))
        {
            PlayHitSound(i, row, byLocalPlayer, owner, attack, ownerBoss, ownerWeapon);
            if (byLocalPlayer) HitLatencyTrace.Row("rsound", 0, 0, id);
        }
        if (kind != NpcHitKind.Dot && totalDamage < 0)
        {
            i.PushSkill = push.Skill;
            if (push.Direction is { } direction) i.PushDirection = direction;
        }
        if (cast) Ms2.Ui.Skills.NpcDeathPush.Basis(push.Hit, out i.PushRight, out i.PushForward);
        if (!i.Dead && i.HpCur == 0)
        {
            if (kind != NpcHitKind.Dot) DeathPush(i, row);
            Die(id, true);
        }
        if (i.HpCur == 0) PlayBossDeathVoice(id, i, row, owner, byLocalPlayer);
        return armed;
    }

    /// <summary>
    /// The own cast's hit feedback on a living npc at the local hit check ("Instant hit feedback", not in the original client):
    /// the part of <see cref="Hit"/> a cast record of the own PC below 0 plays on its target (the damageEffect, the damaged
    /// colour flash, the shake from the row and <paramref name="attack"/>), before the server's SkillDamage; that record then
    /// comes with <c>predicted</c> and plays the rest (boss set, push, death, sounds). False when the npc is not here or dead.
    /// </summary>
    public bool PredictHit(int id, Ms2.Ui.Skills.SkillAttackDamage attack)
    {
        if (!inst.TryGetValue(id, out var i) || i.Dead || i.HpCur == 0) return false;
        var row = table.Find(i.NpcId);
        if (row == null) return false;
        PlayNpcEffect(i, row, row.DamageEffect);
        i.Boost.Add(Now, row.DamagedColorScale, DamagedBoostDuration, DamagedBoostAccumRatio);
        i.Vibrate.OnHit(Now, -1, true, row.DamagedVibrateDuration, row.DamagedVibrateAmp, attack);
        return true;
    }

    /// <summary>
    /// The current state's vfunc_6 on a cast's or a splash's hit below 0 (CNpc::vfunc_33 :1859, vfunc_35 :1977) when the state
    /// is the dead one: StateDeadNPC::vfunc_6 (@0x1417c2fa0, statedead.cpp:261-288). Once the death sequence has ended
    /// (m_bFinished), a corpse whose row has &lt;corpse hitAble&gt; plays Dead_Damg_A after Dead_A or Dead_Idle_A, Dead_Damg_B
    /// after Dead_B, from its start at 1 (PlayAnimation(kAnim, 1.0, true, false)); any other death sequence plays nothing.
    /// The sequence runs by its kf's cycle with no Idle_A after it, as the death sequence does.
    /// </summary>
    void CorpseHitSequence(Inst i, NpcRow row)
    {
        if (!i.Dead || i.State != 0xc || !i.DeadFinished || row == null || !row.CorpseHitAble || i.Model == null) return;
        var name = Ms2.Ui.Skills.SkillHit.CorpseHitSequence(i.DeadAnim);
        if (name == null) return;
        var seq = i.Model.Kfm.ByName(name);
        // PlayAnimation of a sequence the model lacks plays nothing, but it has set the height off the ground for that name
        // first (animationmanager.cpp:267-271: GetHeightFromGround of a name with no item is 0)
        if (seq == null) { i.LiftDropped = true; LiftSet(i); return; }
        var a = Anim(i.Model, seq.Id, i.Baked != null);
        if (a == null) { SequencesMissing++; i.LiftDropped = true; LiftSet(i); return; }
        Play(i, seq.Id, 1f, force: true, hold: true);
        i.LiftDropped = false;
        CorpseHits++;
    }

    /// <summary>The corpse damage sequences played (<see cref="CorpseHitSequence"/>), for the checks.</summary>
    public int CorpseHits { get; private set; }

    /// <summary>
    /// CNpc::FUN_141098fb0 (@0x141098fb0, :2006): a non-empty effect of the row (deadEffect for 0, damageEffect for 1) goes to
    /// InsertEffect with the npc as its actor and object kind 6 for a boss, else 5 (which only the soundMusic parts test).
    /// The target has no transform of its own (SetActor only), so the parts are placed on the npc's body by their attach type:
    /// the data's one deadEffect (BG/Common/Eff_Monster_Death.xml, 105 KMS rows and 136 GMS2 rows) hangs its three nifs on
    /// the model's "Scene Root" (type 1) and follows the body as it falls, as the npc's createEffect does
    /// (<see cref="InsertOn"/>, <see cref="StartRowEffects"/>). No row of either data set has a damageEffect.
    /// The dead kind's stop of the npc's kept effect (m_nE54, FUN_1411a6060) is <see cref="StopKeepEffect"/>, at the caller.
    /// </summary>
    void PlayNpcEffect(Inst i, NpcRow row, string effect)
    {
        if (string.IsNullOrEmpty(effect)) return;
        var actor = EffectActor(i);
        if (actor == null) return;
        EffectPlayed?.Invoke(i.NpcId, effect);
        InsertOn(effect, actor, row.IsBoss ? Ms2.Audio.SoundMusicEffectState.CasterBoss : Ms2.Audio.SoundMusicEffectState.CasterNpc);
    }

    /// <summary>The node an effect with the npc as its actor (SetActor) hangs on: its body, else its root.</summary>
    static Node3D EffectActor(Inst i) => i.Visual != null && GodotObject.IsInstanceValid(i.Visual) ? i.Visual : i.Root;

    /// <summary>
    /// The hit sound of a record on the npc: CEffectService::PlayHitSound(GetAttackMaterial(), m_nDefenceMaterial, the owner's
    /// object kind, vfunc_18(), the relation's volume) (:1876-1879, :1979-1982; <see cref="Ms2.Ui.Skills.NpcHitSound"/>).
    /// Nothing plays when the attack's material cannot be told (<see cref="Ms2.Ui.Skills.NpcHitSound.AttackMaterial"/>).
    /// A boss owner's kind is 6 (CNpc::vfunc_58, unit_14108e1e0_npcactorandvibrate.cpp:655), another npc's 5.
    /// </summary>
    void PlayHitSound(Inst i, NpcRow row, bool byLocalPlayer, Ms2.Ui.Skills.HitOwner owner, Ms2.Ui.Skills.SkillAttackDamage attack,
        bool ownerBoss, int ownerWeapon)
    {
        int material = Ms2.Ui.Skills.NpcHitSound.AttackMaterial(owner, attack, ownerWeapon);
        if (material < 0 || i.Root == null) return;
        int relation = Ms2.Ui.Skills.NpcHitSound.Relation(owner, byLocalPlayer, ownerBoss);
        constants ??= Ms2Godot.World.FieldContents.Constants(packs);
        float volume = Ms2.Ui.Skills.NpcHitSound.Volume(relation, constants);
        HitSoundPlayed?.Invoke(i.NpcId, material, row.DefenceMaterial, relation, volume);
        FieldAudio.Instance?.PlayHitSound(material, row.DefenceMaterial, relation, i.Root.GlobalPosition, volume, Viewer?.Invoke(), hitSoundRand);
    }

    Ms2.Formats.World.ClientConstants constants;

    /// <summary>The bosses the own PC's cast hit took health from (MyPC m_set15f8), for <see cref="PlayBossDeathVoice"/>.</summary>
    readonly Ms2.Ui.Skills.BossHits bossHits = new();

    /// <summary>The npc's row, null for no such npc or an id the table lacks.</summary>
    public NpcRow RowOf(int id) => inst.TryGetValue(id, out var i) ? table.Find(i.NpcId) : null;

    /// <summary>CPet::SetTamingPoint (@0x140b10a10) reaching or leaving TamingPetMaxPoint: FUN_140b10c80 builds the pet's tag
    /// again, with the tamed prefix while the point is at the maximum. Nothing for an id that is not a pet here.</summary>
    public void RetagPet(int id, bool tamingMax)
    {
        if (!inst.TryGetValue(id, out var i) || i.PetAdd == null || i.Root == null || !GodotObject.IsInstanceValid(i.Root)) return;
        i.TamingMax = tamingMax;
        if (Tags == null) return;
        Tags.AddNpc(i.Root, i.Placeholder ? null : i.Visual, table.Find(i.NpcId), i.PetAdd, tamingMax, i.Talk?.MaidUid ?? 0);
        if (i.Dead) Tags.Died(i.Root);
    }

    /// <summary>CPetManager::OnPetRenamed's first part (@0x140c8a140, petmanager.cpp:873-880): the owner's pet takes the name
    /// (CPet::vfunc_76) and its tag is built again with it; an empty name shows the pet name table's
    /// (<see cref="Ms2.Ui.Items.PetActor.TagText"/>). False when the owner has no pet here.</summary>
    public bool RenamePet(int ownerObjectId, string name)
    {
        if (ownerObjectId == 0) return false;
        foreach (var (id, i) in inst)
        {
            if (!i.Pet || i.PetOwner != ownerObjectId || i.PetAdd == null) continue;
            i.PetAdd = i.PetAdd with { Name = name ?? "" };
            RetagPet(id, i.TamingMax);
            return true;
        }
        return false;
    }

    /// <summary>The FieldAddPet an id's pet was made from; null for none.</summary>
    public Ms2.Net.Packets.FieldAddPet PetAddOf(int id) => inst.TryGetValue(id, out var i) ? i.PetAdd : null;

    /// <summary>WorldService::FindPetById(id)->GetOwnerId: the owner of a pet of the field, 0 for a wild pet (no owner), -1 for
    /// an id that is no pet (FindPetById null).</summary>
    public int PetOwnerOrNone(int id) => inst.TryGetValue(id, out var i) && i.Pet ? i.PetOwner : -1;

    /// <summary>
    /// The voice of a boss's death by a record, played for the own PC (CNpc::vfunc_33 :1889-1902, the same in vfunc_34 and
    /// vfunc_35; <see cref="Ms2.Ui.Skills.CombatVoice.BossDeathVoice"/>): Boss_EndKill for the own PC's record, else Boss_Kill
    /// when the own PC is alive, within BossKillSoundRange of the boss and hit it before. The distance is the own player's
    /// place to the boss's (the boss's focus distance, GameObject m_unk_bc). It runs for the first record that finds the hp at
    /// 0 (<see cref="Ms2.Ui.Skills.BossHits.FirstKill"/>), as an hp 0 stat packet may have run <see cref="Die"/> before it.
    /// </summary>
    void PlayBossDeathVoice(int id, Inst i, NpcRow row, Ms2.Ui.Skills.HitOwner owner, bool byLocalPlayer)
    {
        var live = LiveSession.Instance;
        if (row == null || !row.IsBoss || live == null || i.Root == null || Viewer?.Invoke() is not { } player || !bossHits.FirstKill(id)) return;
        constants ??= Ms2Godot.World.FieldContents.Constants(packs);
        int type = Ms2.Ui.Skills.CombatVoice.BossDeathVoice(true, Ms2.Ui.Skills.CombatVoice.ObjectKind(owner, byLocalPlayer, false),
            !live.Me.Dead, player.DistanceTo(i.Root.GlobalPosition), Ms2.Ui.Skills.CombatVoice.BossKillRange(constants), bossHits.Contains(id));
        if (LiveSession.LiveCheck) GD.Print($"audio: boss death voice {id}: type {type}, hit by the own PC {bossHits.Contains(id)}");
        if (type != 0)
            FieldAudio.Instance?.PlayEventVoice(type, live.Me.User.Gender, live.Me.User.JobCode, true,
                Ms2.Audio.SoundMusicEffectState.CasterMyPc, player, player, live.OwnBuffList?.SoundPitch ?? 0);
    }

    /// <summary>The own player's place, FUN_1411a5110's view distance origin for the hit sound; none when null.</summary>
    public Func<Vector3?> Viewer;

    /// <summary>The field camera's eye, null with no camera (for the boss music's camera point).</summary>
    public Func<Vector3?> CameraEye;

    /// <summary>The camera's target (CameraMgr::FUN_140a38d60: the own player, or the pc the party spectate watches), null
    /// without one; unset, the own player (<see cref="Viewer"/>) stands in for it.</summary>
    public Func<Vector3?> CameraTarget;

    Vector3 MusicPoint()
    {
        static System.Numerics.Vector3? N(Vector3? v) => v is { } x ? new(x.X, x.Y, x.Z) : null;
        var target = CameraTarget != null ? CameraTarget() : Viewer?.Invoke();
        var p = Ms2.Audio.BossBgmTracker.MusicPoint(N(target), N(CameraEye?.Invoke()));
        return new Vector3(p.X, p.Y, p.Z);
    }

    /// <summary>The npc id, attack material, defence material, relation and volume of each hit sound asked for (for the checks).</summary>
    public Action<int, int, int, int, float> HitSoundPlayed;

    /// <summary>The npc id and effect xml of each damage or dead effect played (for the checks).</summary>
    public Action<int, string> EffectPlayed;

    // DAT_1439f6ff4, DAT_1439f6ff8: the hit boost's CColorBoostData duration and accumulation ratio
    const float DamagedBoostDuration = 0.1f, DamagedBoostAccumRatio = 0.1f;

    /// <summary>The colour boost last written to the npc's body (1 before any); null when there is no npc of the id.</summary>
    public float? ColorBoostOf(int id) => inst.TryGetValue(id, out var i) ? i.Boost.Scale : null;

    /// <summary>The npc's face texture layer (the one its face emotion shows through); null when there is no npc of the id.</summary>
    public Ms2Godot.Look.FaceTexture FaceTextureOf(int id) => inst.TryGetValue(id, out var i) ? i.FaceTex : null;

    /// <summary>The npc's character-shader materials the boost writes to (gathered on the first boost); null before it.</summary>
    public IReadOnlyList<ShaderMaterial> BoostMaterialsOf(int id) => inst.TryGetValue(id, out var i) ? i.BoostMaterials : null;

    /// <summary>The scratch list <see cref="BoostMaterials.Refresh"/> takes the npcs' old boost materials into.</summary>
    readonly List<ShaderMaterial> boostLeft = new();

    /// <summary>
    /// SetColorScale (util.cpp:717): the scale goes to the "ColorBoost" float of every render object under the actor, the
    /// character shader's color_boost here, in place of the nif's own value. The shadow-only twins draw no colour. A surface
    /// drawn with its mesh's own material takes a copy of it (and of its passes) as its surface override first: the mesh and
    /// its materials are shared by every body of the model (<see cref="ModelBuilder.Build(ModelData, string, Dictionary{ModelMesh, ArrayMesh})"/>).
    /// </summary>
    internal static void GatherBoostMaterials(Node n, List<ShaderMaterial> into)
    {
        if (n is GeometryInstance3D g && g.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly)
        {
            if (g.MaterialOverride is ShaderMaterial o) AddPasses(o, into);
            else if (g is MeshInstance3D mi && mi.Mesh != null)
                for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
                {
                    var sm = mi.GetSurfaceOverrideMaterial(s) as ShaderMaterial;
                    if (sm == null && mi.Mesh.SurfaceGetMaterial(s) is ShaderMaterial shared && HasCharacterPass(shared))
                        mi.SetSurfaceOverrideMaterial(s, sm = OwnCopy(shared));
                    if (sm != null) AddPasses(sm, into);
                }
        }
        for (int c = 0; c < n.GetChildCount(); c++) GatherBoostMaterials(n.GetChild(c), into);

        static void AddPasses(ShaderMaterial m, List<ShaderMaterial> into)
        {
            for (var p = m; p != null; p = p.NextPass as ShaderMaterial)
                if (ModelBuilder.IsCharacterShader(p.Shader) && !into.Contains(p)) into.Add(p);
        }

        static bool HasCharacterPass(ShaderMaterial m)
        {
            for (var p = m; p != null; p = p.NextPass as ShaderMaterial)
                if (ModelBuilder.IsCharacterShader(p.Shader)) return true;
            return false;
        }

        static ShaderMaterial OwnCopy(ShaderMaterial m)
        {
            var c = MaterialCopy.Of(m);
            if (m.NextPass is ShaderMaterial next) c.NextPass = OwnCopy(next);
            return c;
        }
    }

    /// <summary>The npc's body offset from its root by the shake (zero when none runs); null when there is no npc of the id.</summary>
    public Godot.Vector3? ShakeOf(int id) => inst.TryGetValue(id, out var i) && i.Visual != null ? i.Visual.Position - i.VisualBase : null;

    /// <summary>The stance event of a sync block's emotion bit (<see cref="SetEmotion"/>); nothing for an npc not here.</summary>
    public void Stance(int id, bool battle)
    {
        if (inst.TryGetValue(id, out var i)) SetEmotion(id, i, battle);
    }

    /// <summary>
    /// PCBase::SetEmotion (@0x14166ce70, pcbase.cpp:1268-1274): a value that is m_unk_160 already changes nothing; otherwise it is
    /// kept and CNpc::vfunc_66 (@0x1410935b0) runs: the emotion changed to battle, so a living npc's bar is made active with
    /// its current stat pair (UpdateHpBar = FUN_141992180); a living-out change does nothing to it. The target bar reads the
    /// kept value (m_delayHide, <see cref="SyncTargetBar"/>).
    /// An npc's emotion comes from two places: every sync block's emotion bit (CNpc::ApplySyncBlock :960, <see cref="Move"/>)
    /// and StateSkill's entry for a skill whose stateAttr battle is set (stateskill.cpp:431-432, <see cref="BeginCast"/>). The
    /// idle states' SetEmotion(0) (stateidle.cpp:386-410) is in StateIdle modes 0xa, 0xb and 0x16 only (a fitting doll's,
    /// the 0x3d sequence's and the music start's), which no npc state enters.
    /// </summary>
    void SetEmotion(int id, Inst i, bool battle)
    {
        if (i.Battle == battle) return;
        i.Battle = battle;
        SyncTargetBar(id, i);
        if (!battle || i.Dead || i.Bar == null) return;
        i.Bar.Activate(i.HpCur, i.HpMax);
    }

    /// <summary>The npc's battle emotion (vfunc_65), null when there is no npc of the id.</summary>
    public bool? EmotionOf(int id) => inst.TryGetValue(id, out var i) ? i.Battle : null;

    /// <summary>An hp update (OnStat, FUN_141992230): the bar is filled, never activated; at 0 the npc stays standing until
    /// a hit record, FieldDeadNpc or a removal comes. PCBase::SetCurrentStat (@0x141670700, pcbase.cpp:2375-2380): a changed
    /// current saves the old one (FUN_141670920 -> m_unk_508, read back by FUN_141670a60).</summary>
    public void SetHp(int id, long cur, long max)
    {
        if (!inst.TryGetValue(id, out var i) || max <= 0) return;
        if (cur != i.HpCur) i.HpPrev = i.HpCur;
        i.HpCur = cur; i.HpMax = max;
        SyncTargetBar(id, i);
        if (i.Bar != null) i.Bar.Stat(cur, max);
        // the stand-in quad replaces the head bar only in the replay, and only for a row the client gives a head bar
        // (CNpc::vfunc_80): on the live field a row without hpBar (most bosses) shows the top target bar alone
        else if (i.HpMat == null && Combat != null && Ms2.Ui.Hud.NpcHpBarRules.StandInBar(Bars != null, i.Talk?.Row) && cur < max && cur > 0) StandInBar(i);
        i.HpMat?.SetShaderParameter(ShaderParam.Fill, Mathf.Clamp((float)cur / max, 0f, 1f));
        // The client's OnStat (scenestategame.cpp:9424-9442) only sets the stats (CNpc::vfunc_90) and fills the bar
        // (PCBase::vfunc_74); the npc dies only in CNpc::vfunc_125: the add packet's flag (OnFieldAddNpc :3558, Die),
        // FieldDeadNpc (:3610) or a hit record that finds the hp stat at 0 (CNpc::vfunc_33/34/35 :1891/1936/1986, Hit),
        // and OnSkillDamage runs those on the packet. In the retail recordings (NpcStatDeathCensusTests) every hp 0 stat
        // on a living npc is followed by its killing record, but for 5 KMS2 ones whose npc FieldRemoveNpc takes away
        // standing.
    }

    /// <summary>
    /// What UIKillCount::OnNpcKilled (@0x1419df2a0, uikillcount.cpp:105) reads of a hit target, which PCBase::vfunc_112 hands
    /// it before the hit's death block (CNpc::vfunc_33 @0x141097c40, unit_14108e1e0_npcactorandvibrate.cpp:1843 then
    /// :1890): the HP stat's current before its last change and its current (FUN_141670a60(4) m_unk_508 / FUN_141670a00(4)),
    /// IsDead and vfunc_78. Both servers send
    /// the killing hp stat before the damage packet, and <see cref="SetHp"/> leaves the npc standing for the record, as the
    /// client's is. False when there is no npc of the id (not a CNpc: DynamicCast&lt;CNpc&gt; fails).
    /// </summary>
    public bool KillTarget(int id, out long prevHp, out long curHp, out bool dead, out int level)
    {
        if (!inst.TryGetValue(id, out var i)) { prevHp = curHp = 0; dead = false; level = 0; return false; }
        prevHp = i.HpPrev; curHp = i.HpCur; dead = i.Dead; level = i.Level;
        return true;
    }

    /// <summary>Whether the npc of the object id is dead (PCBase::IsDead, m_unk_15c); false when there is none.</summary>
    /// <summary>The id of the npc model's sequence of that name, -1 when the npc or the sequence is missing.</summary>
    /// <summary>The sequence id the npc's body plays last (-1 when none or no npc of the id).</summary>
    public int PlayingSequence(int id) => inst.TryGetValue(id, out var i) ? i.Sequence : -1;

    public int SequenceId(int id, string name) => inst.TryGetValue(id, out var i) ? i.Model?.Kfm.ByName(name)?.Id ?? -1 : -1;

    /// <summary>The id of the npc model's first sequence whose name <paramref name="pick"/> takes, -1 when there is none.</summary>
    public int SequenceId(int id, Func<string, bool> pick) =>
        inst.TryGetValue(id, out var i) ? i.Model?.Kfm.Sequences.FirstOrDefault(q => pick(q.Name))?.Id ?? -1 : -1;

    /// <summary>The animation the npc's player is on (a queued one once it started), null when the npc or its model is missing.</summary>
    public string CurrentAnimation(int id) => inst.TryGetValue(id, out var i) && i.Player != null ? Settle(i).CurrentAnimation : null;

    /// <summary>The npc's state and the name of the sequence its player is on (a live check's log line); (0, null) without the npc.</summary>
    public (byte State, string Sequence) Motion(int id)
    {
        if (!inst.TryGetValue(id, out var i)) return (0, null);
        string cur = i.Player == null ? null : Settle(i).CurrentAnimation;
        if (cur is { Length: > 1 } && cur[0] == 's' && int.TryParse(cur.AsSpan(1), out int sid))
            cur = i.Model?.Kfm.ById(sid)?.Name ?? cur;
        return (i.State, cur);
    }

    /// <summary>The speed the npc's animation plays at, 0 when the npc or its model is missing.</summary>
    /// <summary>Whether the npc's body is shown (the spawn state's hide reason off).</summary>
    public bool BodyShown(int id) => inst.TryGetValue(id, out var i) && i.Visual != null && (i.HideReasons & (1 << Ms2.Ui.OwnStateExit.SpawnHideReason)) == 0;
    public float AnimSpeed(int id) => inst.TryGetValue(id, out var i) && i.Player != null ? (float)i.Player.SpeedScale : 0;

    public bool IsDead(int id) => inst.TryGetValue(id, out var i) && i.Dead;
    /// <summary>The npc's emotion is battle (<see cref="Stance"/>, PCBase m_unk_160 that vfunc_65 returns).</summary>
    public bool InBattle(int id) => inst.TryGetValue(id, out var i) && i.Battle;

    /// <summary>
    /// PCBase::vfunc_52 for a CNpc (pcbase.cpp:1064-1081): the buff list's scale multiplier <paramref name="a8"/> (m_fScaleA8) is the
    /// target the body's scale eases to (3 per second, over the model scale), and the Run_ speed follows it (vfunc_97, <see cref="ScaleRate"/>).
    /// CPet::vfunc_52 (unit_140b0f4c0_petactor.cpp:346-351) doubles the multiplier while a pc tames the pet. A npc whose body is
    /// not here yet keeps the ratio for its hit box and for the body that comes (<see cref="BuildBody"/>).
    /// </summary>
    public void SetBuffScale(int id, float a8, float dt)
    {
        if (!inst.TryGetValue(id, out var i) || i.Visual == null) return;
        if (i.Pet && i.PetKind != 0) a8 *= 2f;
        if (a8 != i.BuffA8) { i.BuffA8 = a8; i.AniSpeed = i.RowAniSpeed * ScaleRateOf(i, a8); }
        if (i.BuffRatio == a8) return;
        i.BuffRatio = Ms2.Ui.Skills.BuffScale.Ease(i.BuffRatio, a8, dt);
        if (!i.Placeholder) i.Visual.Scale = Godot.Vector3.One * (i.ScaleAc * i.BuffRatio);
        // the hp bar, the buff and chat balloons and the quest arrow hang on the Eff_UI node under the scaled body (uihudentity.cpp:42,
        // :146, uipartydialog.cpp:2051, uiquestnavigation.cpp:299), so the height they read scales with it; the physics capsule does not
        i.Height = i.HeightBase * i.BuffRatio;
        if (i.Talk != null) i.Talk.Height = i.Height;
        if (i.HpBarNode != null) i.HpBarNode.Position = new Godot.Vector3(0, i.Height + 55, 0);   // the fallback bar (CombatLayer.HpBar)
    }

    /// <summary>CPet::SetKind (@0x140b107f0) of OnSyncPetTamingPoint (scenestategame.cpp:4070-4080): the pc that tames the
    /// pet, 0 for none. Nothing for an id that is no pet of the field (FindPetById).</summary>
    public void SetPetKind(int id, int kind)
    {
        if (inst.TryGetValue(id, out var i) && i.Pet) i.PetKind = kind;
    }

    /// <summary>The npc body's scale ratio over its model scale (GetScale / GetScaleAC); 1 without an npc.</summary>
    public float BuffRatioOf(int id) => inst.TryGetValue(id, out var i) ? i.BuffRatio : 1f;

    /// <summary>The npc's vf36_GetNodePosition in client space (z up): its row's effect dummy of that name under the body
    /// (the Eff_UI anchor's way), else the root's position; null when there is no npc of the id.</summary>
    public System.Numerics.Vector3? NodePosition(int id, string node)
    {
        if (!inst.TryGetValue(id, out var i) || i.Root == null || !GodotObject.IsInstanceValid(i.Root)) return null;
        var row = i.Talk?.Row;
        var at = string.IsNullOrEmpty(node) || i.ModelNode == null || row == null ? i.Root.GlobalPosition
            : World.DummyAnchor.Point(row.EffectDummies, node, i.ModelNode, "Scene Root") ?? i.Root.GlobalPosition;
        return new System.Numerics.Vector3(at.X, -at.Z, at.Y);
    }

    /// <summary>The npc's Eff_UI anchor (vfunc_10) as the hp bar reads it; null when there is no npc of the id.</summary>
    public Func<Godot.Vector3> AnchorOf(int id) => inst.TryGetValue(id, out var i) ? i.Anchor : null;

    /// <summary>The npc's root node, dead or not; null when there is no npc of the id.</summary>
    public Node3D RootOf(int id) => inst.TryGetValue(id, out var i) && i.Root != null && GodotObject.IsInstanceValid(i.Root) ? i.Root : null;

    /// <summary>The pet whose controller capsule is <paramref name="colliderId"/> (a picked CPet): its object id, owner pc's
    /// object id, FieldAddPet and position (vfunc_18, z-up); null when the collider is no pet's.</summary>
    public (int ObjectId, int OwnerObjectId, Ms2.Net.Packets.FieldAddPet Add, System.Numerics.Vector3 Pos)? PetOfCollider(ulong colliderId)
    {
        foreach (var (id, i) in inst)
        {
            if (!i.Pet || i.Capsule == null || !GodotObject.IsInstanceValid(i.Capsule) || i.Capsule.GetInstanceId() != colliderId) continue;
            return PoseOf(id) is { } p ? (id, i.PetOwner, i.PetAdd, p.Pos) : null;
        }
        return null;
    }

    /// <summary>The npc's position in the client's z-up coordinates (vfunc_18) and its rotation z in degrees (vfunc_20, the
    /// one it has now, not the target it still turns to); null when there is no npc of the id.</summary>
    public (System.Numerics.Vector3 Pos, float RotZ)? PoseOf(int id)
    {
        if (!inst.TryGetValue(id, out var i) || i.Root == null || !GodotObject.IsInstanceValid(i.Root)) return null;
        var g = i.Root.GlobalPosition;
        return (new System.Numerics.Vector3(g.X, -g.Z, g.Y), i.Yaw);
    }

    /// <summary>The pc of an object id an owner effect is kept on (WorldService::FindPCById: the own pc or another player's
    /// body); null when none is here.</summary>
    public Func<int, Node3D> FindPc = _ => null;
    /// <summary>CEffectService::FUN_1411a49c0 with an actor target: the kept effect's id, 0 when it did not spawn.</summary>
    public Func<string, Node3D, int, int> SpawnKept = (_, _, _) => 0;
    /// <summary>CEffectService::FUN_1411a6060: a kept effect stops at once.</summary>
    public Action<int> StopKept = _ => { };
    /// <summary>CEffectService::InsertEffect with an actor target: a one shot effect on the actor (its own life, no id kept).</summary>
    public Action<string, Node3D, int> InsertOn = (_, _, _) => { };

    /// <summary>
    /// CNpc::vfunc_10 (@0x14108f0a0, unit_14108e1e0_npcactorandvibrate.cpp:545-560) for a living npc: the row's keepEffect
    /// (<see cref="NpcRow.KeepEffect"/>) kept on the npc (FUN_1411a49c0, m_nE54), then its createEffect
    /// (<see cref="NpcRow.CreateEffect"/>) once (InsertEffect), both with the npc as the actor and object kind 6 for a boss,
    /// else 5. The keep effect stops when the npc dies with its dead effect (<see cref="Die"/>) or goes (<see cref="Remove"/>).
    /// </summary>
    void StartRowEffects(Inst i, NpcRow row)
    {
        var actor = EffectActor(i);
        if (actor == null) return;
        int kind = row.IsBoss ? Ms2.Audio.SoundMusicEffectState.CasterBoss : Ms2.Audio.SoundMusicEffectState.CasterNpc;
        if (!string.IsNullOrEmpty(row.KeepEffect)) i.KeepEffectId = SpawnKept(row.KeepEffect, actor, kind);
        if (!string.IsNullOrEmpty(row.CreateEffect)) InsertOn(row.CreateEffect, actor, kind);
    }

    /// <summary>CNpc::FUN_141099ab0 (unit_14108e1e0_npcactorandvibrate.cpp:2335): releases the terrain_physx box actor.</summary>
    static void ReleaseTerrainBox(Inst i)
    {
        if (i.TerrainBox != null && GodotObject.IsInstanceValid(i.TerrainBox)) { i.TerrainBox.GetParent()?.RemoveChild(i.TerrainBox); i.TerrainBox.QueueFree(); }
        i.TerrainBox = null;
    }

    /// <summary>The field's physics scene gravity in units/s² (z, below 0), null when the field has no physics scene
    /// (CPhysXHelper::GetNxScene null, <see cref="Field.Vibrates"/>).</summary>
    public Func<float?> SceneGravity = () => null;

    /// <summary>The death pushes thrown (with a body or not), the push bodies alive now, and the throws past
    /// <see cref="Ms2.Ui.Skills.NpcDeathPush.MaxBodies"/> that made no body; for the checks.</summary>
    public int PushDeaths, PushBodies, PushBodiesCapped;

    /// <summary>The push box's layer, its group 6 (<see cref="Ms2.Ui.Skills.NpcDeathPush.BoxGroup"/>). Its mask is every group
    /// (<see cref="Ms2.Ui.Skills.NpcDeathPush.BoxMask"/>: the PhysX scene's default filter lets every pair collide), so the boxes
    /// bump each other and the pc's and npcs' capsules push them; those capsules' own sweeps leave group 6 out (one way).</summary>
    const uint PushLayer = 1u << Ms2.Ui.Skills.NpcDeathPush.BoxGroup;

    static readonly Func<Model, string, bool> ModelHasSequence = static (m, name) => m != null && m.Kfm.ByName(name) != null;
    /// <summary>One box shape per collision size, shared by the push bodies (read-only once made), freed with the layer.</summary>
    readonly Dictionary<Godot.Vector3, Rid> pushShapes = new();

    /// <summary>
    /// CNpc::MakeDeadPhysXActor (@0x141096f00, :1695-1789) for the killing cast or splash (<see cref="Hit"/>): the launch
    /// (<see cref="Ms2.Ui.Skills.NpcDeathPush.Make"/>) from the kept skill row, attack direction and hit basis, the npc's
    /// point, rotation z and collision box, under the field's gravity. A rigid box goes into the field's physics space with its
    /// turn locked (NX_BF_FROZEN_ROT), no damping, the ground's friction and bounce (as the field's debris); the npc follows
    /// it each frame (<see cref="PushStep"/>). Then the dead action is picked again (<see cref="Ms2.Ui.Skills.NpcDeathPush.PickDeadAction"/>),
    /// which <see cref="Die"/> plays. The bounce is on only while the box may close on a contact at the client's bounce threshold
    /// (<see cref="Ms2.Ui.PhysXScene.MayBounce"/>, as the debris). A push both of whose values are nearly 0, or a field without a physics scene, ends
    /// before the box and the pick; the spawn pick stays.
    /// The box's turn is the drawn one (vfunc_20, :1769), not the yaw it still turns to.
    /// The server is not told: the client sends no npc position, so loot, the corpse's hits and the next moves are the
    /// server's own point; only the drawn body and its corpse box (<see cref="HitCandidates"/>) are at the landing.
    /// </summary>
    void DeathPush(Inst i, NpcRow row)
    {
        if (row == null) return;
        var p = i.Root.Position;
        float? gravity = SceneGravity();
        var launch = Ms2.Ui.Skills.NpcDeathPush.Make(i.PushSkill, row.PushUp, row.PushBack, i.PushDirection, i.PushRight,
            i.PushForward, new System.Numerics.Vector3(p.X, -p.Z, p.Y), i.Yaw,
            new System.Numerics.Vector3(row.CollisionWidth, row.CollisionDepth, row.CollisionHeight), gravity, crtRand);
        if (launch is not { } l) return;
        ReleasePushBody(i);
        PushDeaths++;
        if (l.HasBody && gravity is { } g)
        {
            if (PushBodies < Ms2.Ui.Skills.NpcDeathPush.MaxBodies) MakePushBody(i, l, g);
            else PushBodiesCapped++;
        }
        i.DeadAction = Ms2.Ui.Skills.NpcDeathPush.PickDeadAction(row, l.PushUp, i.Model, ModelHasSequence, crtRand);
        if (LiveSession.LiveCheck)
            GD.Print($"live: npc {i.Talk?.ObjectId ?? 0} death push up {l.PushUp:0.###} velocity {l.Velocity.X:0},{l.Velocity.Y:0},{l.Velocity.Z:0} body {i.PushBody.IsValid} action {i.DeadAction} skill push {i.PushSkill} npc ({row.PushUp}, {row.PushBack}) direction {i.PushDirection}");
    }

    void MakePushBody(Inst i, in Ms2.Ui.Skills.NpcPushLaunch l, float gravity)
    {
        if (!parent.IsInsideTree()) return;
        var space = parent.GetWorld3D().Space;
        var half = new Godot.Vector3(l.HalfExtents.X, l.HalfExtents.Z, l.HalfExtents.Y);
        if (!pushShapes.TryGetValue(half, out var shape))
        {
            shape = PhysicsServer3D.BoxShapeCreate();
            using (var data = Variant.From(half)) PhysicsServer3D.ShapeSetData(shape, data);
            pushShapes[half] = shape;
        }
        var body = PhysicsServer3D.BodyCreate();
        PhysicsServer3D.BodySetMode(body, PhysicsServer3D.BodyMode.Rigid);
        PhysicsServer3D.BodyAddShape(body, shape);
        PhysicsServer3D.BodySetCollisionLayer(body, PushLayer);
        PhysicsServer3D.BodySetCollisionMask(body, Ms2.Ui.Skills.NpcDeathPush.BoxMask);
        PhysicsServer3D.BodySetAxisLock(body, PhysicsServer3D.BodyAxis.AngularX, true);
        PhysicsServer3D.BodySetAxisLock(body, PhysicsServer3D.BodyAxis.AngularY, true);
        PhysicsServer3D.BodySetAxisLock(body, PhysicsServer3D.BodyAxis.AngularZ, true);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.Friction, 0.15f);
        // its turn is locked: no spin, so no reach
        bool bouncy = Ms2.Ui.PhysXScene.MayBounce(l.Velocity.Length(), 0f, 0f,
            Ms2.Ui.PhysXScene.GravityGain(-gravity, Engine.MaxPhysicsStepsPerFrame, Engine.PhysicsTicksPerSecond));
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.Bounce, bouncy ? PushBounce : 0f);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.LinearDampMode, (int)PhysicsServer3D.BodyDampMode.Replace);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.AngularDampMode, (int)PhysicsServer3D.BodyDampMode.Replace);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.LinearDamp, 0f);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.AngularDamp, 0f);
        float spaceGravity;
        using (var sg = PhysicsServer3D.AreaGetParam(space, PhysicsServer3D.AreaParameter.Gravity)) spaceGravity = sg.AsSingle();
        if (spaceGravity > 0) PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.GravityScale, -gravity / spaceGravity);
        var c = l.Centre;
        using (var start = Variant.From(new Transform3D(new Basis(Godot.Vector3.Up, l.TurnZ), new Godot.Vector3(c.X, c.Z, -c.Y))))
            PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.Transform, start);
        using (var velocity = Variant.From(new Godot.Vector3(l.Velocity.X, l.Velocity.Z, -l.Velocity.Y)))
            PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.LinearVelocity, velocity);
        PhysicsServer3D.BodySetSpace(body, space);
        i.PushBody = body;
        i.Pushed = true;
        // the npc's controller stays where it died: FUN_141097a30 (:1807) places the npc by GameObject::vfunc_19, not
        // PCBase::vfunc_19's controller sync (FUN_14166d260), so other boxes meet it there. The box starts inside it (the
        // controller's proxy capsule, 0.8 of its size); how PhysX 2.8 parts that start overlap is not read, so this one pair
        // is left out and the throw keeps its launch (INFERRED)
        if (i.Capsule != null && GodotObject.IsInstanceValid(i.Capsule))
        {
            i.Capsule.TopLevel = true;
            PhysicsServer3D.BodyAddCollisionException(body, i.Capsule.GetRid());
        }
        i.PushHalfHeight = l.HalfExtents.Z;
        i.PushMade = NowMs;
        i.PushSlowSince = -1;
        i.PushGravity = -gravity;
        i.PushBouncy = bouncy;
        i.PushState = null;
        PushBodies++;
    }

    /// <summary>
    /// FUN_141097a30 (@0x141097a30, :1807) each frame while the box flies: the npc's point is the box centre less half the
    /// collision height (the box keeps its turn). The box goes once it rests (<see cref="Ms2.Ui.Skills.NpcDeathPush.Landed"/>);
    /// the npc stays at the last point and the moves do not place it again (<see cref="Inst.Pushed"/>).
    /// </summary>
    Godot.Vector3 PushStep(Inst i, long nowMs, float dt)
    {
        // the body's direct state reads the transform without a Variant (BodyGetState's Transform3D Variant is a managed
        // disposer per call: 147 B per body per frame)
        if (i.PushState == null || !GodotObject.IsInstanceValid(i.PushState)) i.PushState = PhysicsServer3D.BodyGetDirectState(i.PushBody);
        if (i.PushState == null) { ReleasePushBody(i); return i.Root.Position; }
        var at = i.PushState.Transform.Origin;
        at.Y -= i.PushHalfHeight;
        // the bounce for the steps to the next read (its turn is locked: no spin)
        bool bouncy = Ms2.Ui.PhysXScene.MayBounce(i.PushState.LinearVelocity.Length(), 0f, 0f,
            Ms2.Ui.PhysXScene.GravityGain(i.PushGravity, Engine.MaxPhysicsStepsPerFrame, Engine.PhysicsTicksPerSecond));
        if (bouncy != i.PushBouncy) PhysicsServer3D.BodySetParam(i.PushBody, PhysicsServer3D.BodyParameter.Bounce, bouncy ? PushBounce : 0f);
        i.PushBouncy = bouncy;
        // the speed is the frame's move, not the body's velocity. With the [physics] values (skin width 2.5 units) a settled
        // box moves at most 0.11 units a step (6.4 units/s, under the sleep speed), but in the two or three steps after it hits
        // the floor the solver lifts it out of the skin at up to 118 units/s (measured on the death push scene's floor); a
        // vertical move within 2 g dt² a step (133 units/s at 60 Hz) is that lift, not a flight
        var moved = dt > 0f ? (at - i.Root.Position) / dt : Godot.Vector3.Zero;
        if (Mathf.Abs(moved.Y) <= 2f * i.PushGravity * dt) moved.Y = 0f;
        if (Ms2.Ui.Skills.NpcDeathPush.Landed(new System.Numerics.Vector3(moved.X, -moved.Z, moved.Y), nowMs, i.PushMade, ref i.PushSlowSince))
        {
            ReleasePushBody(i);
            if (LiveSession.LiveCheck)
                GD.Print($"live: npc {i.Talk?.ObjectId ?? 0} death push landed at {at.X:0},{at.Y:0},{at.Z:0} after {nowMs - i.PushMade} ms, "
                    + $"{at.DistanceTo(i.Target):0} from the server's point {i.Target.X:0},{i.Target.Y:0},{i.Target.Z:0}");
        }
        return at;
    }

    /// <summary>The push box's restitution against the map's shapes while it may bounce (PhysX's average of 0 and 0.5).</summary>
    const float PushBounce = 0.25f;

    /// <summary>CNpc::ReleaseDeadPhysXActor (@0x1410979a0, :1792): the push box goes (its shared shape stays).</summary>
    void ReleasePushBody(Inst i)
    {
        if (!i.PushBody.IsValid) return;
        i.PushState = null;                      // the body's own state object: freed with the body, its wrapper with it
        PhysicsServer3D.FreeRid(i.PushBody);
        i.PushBody = default;
        PushBodies--;
    }

    /// <summary>The layer leaves the tree: every push box and the shared shapes go.</summary>
    public void DropPushBodies()
    {
        foreach (var i in inst.Values) ReleasePushBody(i);
        for (int k = 0; k < leaving.Count; k++) ReleasePushBody(leaving[k]);
        foreach (var shape in pushShapes.Values) PhysicsServer3D.FreeRid(shape);
        pushShapes.Clear();
    }

    /// <summary>CEffectService::FUN_1411a6060 on m_nE54 (:518-519, :2020-2023): the npc's keep effect stops at once.</summary>
    void StopKeepEffect(Inst i)
    {
        if (i.KeepEffectId != 0) StopKept(i.KeepEffectId);
        i.KeepEffectId = 0;
    }

    /// <summary>
    /// StateDeadNPC::vfunc_4 (@0x1417c2c30, statedead.cpp): a non-empty &lt;corpse corpseEffect&gt; is kept on the npc
    /// (FUN_1411a49c0, SetActor, the npc's object kind) as m_nEffect; the state's exit and its destructor stop it
    /// (<see cref="StopCorpseEffect"/>). No row of either data set names one.
    /// </summary>
    void StartCorpseEffect(Inst i, NpcRow row)
    {
        if (string.IsNullOrEmpty(row.CorpseEffect) || i.CorpseEffectId != 0) return;
        var actor = EffectActor(i);
        if (actor != null) i.CorpseEffectId = SpawnKept(row.CorpseEffect, actor, CasterKind(i));
    }

    /// <summary>StateDeadNPC::vfunc_5 and its destructor (statedead.cpp): m_nEffect stops (FUN_1411a6060).</summary>
    void StopCorpseEffect(Inst i)
    {
        if (i.CorpseEffectId != 0) StopKept(i.CorpseEffectId);
        i.CorpseEffectId = 0;
    }

    /// <summary>The dead state's sequence (StateDeadNPC m_strAnim) and whether it has ended (m_bFinished); null for a living
    /// npc or none of the id (for the checks).</summary>
    public (string Anim, bool Finished)? DeadStateOf(int id) =>
        inst.TryGetValue(id, out var i) && i.Dead ? (i.DeadAnim, i.DeadFinished) : null;

    /// <summary>The npc's model has the named sequence (for the checks).</summary>
    public bool HasSequence(int id, string name) => inst.TryGetValue(id, out var i) && i.Model?.Kfm.ByName(name) != null;

    /// <summary>The npc's corpse effect id (StateDeadNPC m_nEffect), 0 when none is kept (for the checks).</summary>
    public int CorpseEffectOf(int id) => inst.TryGetValue(id, out var i) ? i.CorpseEffectId : 0;

    /// <summary>The npc's keep effect id (m_nE54), 0 when none is kept (for the checks).</summary>
    public int KeepEffectOf(int id) => inst.TryGetValue(id, out var i) ? i.KeepEffectId : 0;
    /// <summary>The NoticeMessage object kind AttachOwnerEffect passes (m_nObject = 6, the boss npc's kind).</summary>
    public const int OwnerEffectKind = 6;

    /// <summary>
    /// NpcNotice mode 1 (CSceneStateGame::OnNpcNotice, scenestategame.cpp:9158-9166): FindNpcById, then CNpc::SetOwnerEffect
    /// (@0x141094fa0, unit_14108e1e0_npcactorandvibrate.cpp:1559-1564): the name kept, the old effect released and the new one
    /// attached. False when there is no npc of the id.
    /// </summary>
    public bool SetOwnerEffect(int id, string effect)
    {
        if (!inst.TryGetValue(id, out var i)) return false;
        i.OwnerEffect = effect ?? "";
        ReleaseOwnerEffect(i);
        AttachOwnerEffect(i);
        return true;
    }

    /// <summary>Whether the npc's head HP bar is active (CNpc::vfunc_66 makes it so on the battle emotion); null without an npc or
    /// a head bar of that id.</summary>
    public bool? HeadBarActive(int id) => inst.TryGetValue(id, out var i) && i.Bar != null ? i.Bar.Active : null;

    /// <summary>Whether the npc has the replay's stand-in head bar (<see cref="StandInBar"/>); null when there is no npc of the id.</summary>
    public bool? HasStandInBar(int id) => inst.TryGetValue(id, out var i) ? i.HpMat != null : null;

    /// <summary>Whether the npc has a uihpbar head bar entity (CNpc::vfunc_80); null when there is no npc of the id.</summary>
    public bool? HasHeadBar(int id) => inst.TryGetValue(id, out var i) ? i.Bar != null : null;

    /// <summary>The owner effect an npc keeps (the name, the pc it sits on, the kept id); null when there is no npc of the id.</summary>
    public (string Effect, int Actor, int Kept)? OwnerEffectOf(int id) =>
        inst.TryGetValue(id, out var i) ? (i.OwnerEffect, i.OwnerActor, i.OwnerEffectId) : null;

    /// <summary>
    /// CNpc::SetOwnerEffectActor (@0x141094ff0, :1567-1575): a new actor moves the effect to it; the same actor keeps it. The
    /// client's kept effect names its actor by object id (NoticeMessage::SetActor in AttachOwnerEffect), so an owner that left
    /// and came back with the same id has it again; here the effect hangs on the pc's node, so the same actor with a new node
    /// (it left and was added again) attaches it again on that node.
    /// </summary>
    void SetOwnerEffectActor(Inst i, int actor)
    {
        int old = i.OwnerActor;
        i.OwnerActor = actor;
        if (actor == old && (i.OwnerEffect.Length < 1 || FindPc(actor) is not { } pc || !GodotObject.IsInstanceValid(pc) || pc == i.OwnerNode)) return;
        ReleaseOwnerEffect(i);
        AttachOwnerEffect(i);
    }

    /// <summary>CNpc::AttachOwnerEffect (@0x141095050, :1579-1592): with the actor a pc here and a name set, the effect is kept
    /// on that pc (SetActor, object kind 6, m_bFlag31).</summary>
    void AttachOwnerEffect(Inst i)
    {
        if (FindPc(i.OwnerActor) is not { } pc || !GodotObject.IsInstanceValid(pc)) return;
        if (i.OwnerEffect.Length < 1) return;
        i.OwnerEffectId = SpawnKept(i.OwnerEffect, pc, OwnerEffectKind);
        i.OwnerNode = pc;
    }

    /// <summary>CNpc::ReleaseOwnerEffect (@0x141095140, :1595-1600): the kept effect stopped at once.</summary>
    void ReleaseOwnerEffect(Inst i)
    {
        if (i.OwnerEffectId != 0) StopKept(i.OwnerEffectId);
        i.OwnerEffectId = 0;
        i.OwnerNode = null;
    }

    /// <summary>
    /// The world point of an actor's Ride_A node (PCBase::FUN_141675930, m_spBE8, which PCBase::vfunc_119 finds by name on the
    /// actor's model root, pcbase.cpp:3039-3041/3065-3067) for the actor of an object id of any kind (WorldService::FUN_141bd1200);
    /// null when no such actor is here or its model has no such node. Only npc models have one in the data (the vehicle npcs
    /// and the mount models); a pc body has none.
    /// </summary>
    public Func<int, Godot.Vector3?> RideNodeOf = _ => null;
    /// <summary>The position (vfunc_18, client space) of the actor of an object id of any kind (WorldService::FUN_141bd1200);
    /// null when none is here. CNpc::vfunc_51 of a bound npc reads its owner's.</summary>
    public Func<int, System.Numerics.Vector3?> ActorPosOf = _ => null;

    /// <summary>
    /// NpcRide after OnNpcRide's FindNpcById (scenestategame.cpp:4871-4877): CNpc::FUN_141092c50 (@0x141092c50,
    /// unit_14108e1e0_npcactorandvibrate.cpp:1036-1046), mode 0 the accumulated damage (FUN_141095240, m_nEE0), mode 1 the
    /// owner actor (m_nF20), mode 2 none; another mode changes nothing. False when there is no npc of the id.
    /// </summary>
    public bool Ride(Ms2.Net.Packets.NpcRide p)
    {
        if (!inst.TryGetValue(p.ObjectId, out var i)) return false;
        switch (p.Mode)
        {
            case Ms2.Net.Packets.NpcRide.Damage: i.AccumDamage = p.AccumulatedDamage; SyncTargetBar(p.ObjectId, i); break;
            case Ms2.Net.Packets.NpcRide.Ride: i.RideOwner = p.Owner; break;      // placed by the next frame's update
            case Ms2.Net.Packets.NpcRide.RideEnd: i.RideOwner = 0; break;
        }
        return true;
    }

    /// <summary>An npc's ride state (m_nF20, m_nEE0) and where its root is; null when there is no npc of the id.</summary>
    public (int Owner, long AccumDamage, Godot.Vector3 At)? RideOf(int id) =>
        inst.TryGetValue(id, out var i) ? (i.RideOwner, i.AccumDamage, i.Root.GlobalPosition) : null;

    /// <summary>
    /// CNpc::FUN_141093eb0 (@0x141093eb0, :1295-1307): with an owner, the npc's position (vfunc_19) is the world point of the
    /// owner's Ride_A node; an owner that is not here or has no such node leaves the npc where it is. The next frame's move
    /// starts from there, as the client's does.
    /// </summary>
    void RideStep(Inst i)
    {
        if (i.RideOwner == 0 || RideNodeOf(i.RideOwner) is not { } at) return;
        i.Root.GlobalPosition = at;
    }

    /// <summary>The npc a followed pc copies (StateTriggerFollowNpc::vfunc_3, stateemotionidle.cpp:521-562): <see cref="PoseOf"/>
    /// and its sync sequence key (CNpc::FUN_141093510, m_nDE8); null when there is no npc of the id.</summary>
    public (System.Numerics.Vector3 Pos, float RotZ, short AnimKey)? FollowPoseOf(int id) =>
        PoseOf(id) is { } p && inst.TryGetValue(id, out var i) ? (p.Pos, p.RotZ, i.AnimKey) : null;

    /// <summary>
    /// CNpc::vfunc_125 (@0x141091210): the npc dies (m_unk_15c = 1) and enters StateDeadNPC (0xc), which plays its
    /// death sequence; <paramref name="show"/> (OnFieldDeadNpc passes 1, OnFieldAddNpc's dead flag 0,
    /// scenestategame.cpp:3556-3558/3610) plays its dead sound (m_strSoundDead) too.
    /// StateDeadNPC::vfunc_4 (statedead.cpp:224) plays <see cref="NpcRow.DeadSequence"/> by name; a model without that
    /// sequence plays nothing (PlayAnimation finds no sequence) and counts in <see cref="NoDeathSequence"/>.
    /// With <paramref name="show"/> the npc's dead effect plays before the sound (FUN_141098fb0(0), :2134; <see cref="PlayNpcEffect"/>).
    /// A boss leaves the field's boss music tracker (:2150, RemoveCombatBgmTracker).
    /// The npc's controller goes to group 5 (StateDeadNPC::vfunc_4, statedead.cpp:248), out of the PC's sweep.
    /// FUN_141099ab0 releases the terrain box (<see cref="ReleaseTerrainBox"/>). A row with &lt;corpse hitAble&gt; is hit by its
    /// corpse box from here on (:2136-2143, <see cref="HitCandidates"/>), and its corpseEffect is kept on the npc while it is
    /// dead (<see cref="StartCorpseEffect"/>). The end of the death sequence sets m_bFinished (StateDeadNPC::EndOfSequence), after
    /// which a hit plays the corpse's damage sequence (<see cref="CorpseHitSequence"/>).
    /// </summary>
    public void Die(int id, bool show)
    {
        FlushMoves(id);   // the blocks sent before this play first
        if (!inst.TryGetValue(id, out var i) || i.Dead) return;
        i.Dead = true; Deaths++;
        SyncTargetBar(id, i);
        i.State = 0xc;                 // StateDeadNPC
        Tags?.Died(i.Root);
        if (i.Bar != null) { i.Bar.Dead = true; Bars?.Remove(i.Root); }      // vfunc_8: a dead npc's bar drops for good; its entry and clip go back to the pool
        var row = table.Find(i.NpcId);
        if (show) { if (i.Pending != null) i.PendingDeathShow = true; else ShowDeath(i, row); }
        BossGone(id, i);
        if (i.HpMat != null) { i.HpBarNode?.QueueFree(); i.HpMat = null; i.HpBarNode = null; }
        SetCapsuleGroup(i, World.NpcPresence.DeadGroup);   // StateDeadNPC::vfunc_4 (statedead.cpp:248)
        ReleaseTerrainBox(i);                       // CNpc::vfunc_125 (:2126): FUN_141099ab0
        i.DeadAnim = row?.DeadSequence(show, i.DeadAction);   // StateDeadNPC::vfunc_4: m_strAnim
        i.DeadFinished = false;
        if (row != null) StartCorpseEffect(i, row);
        PlayDeadSequence(i, row);
    }

    /// <summary>CNpc::vfunc_125(1)'s show (:2123): the dead effect (FUN_141098fb0(0)), m_nE54 stops, the dead sound.</summary>
    void ShowDeath(Inst i, NpcRow row)
    {
        PlayNpcEffect(i, row, row?.DeadEffect);
        StopKeepEffect(i);
        var dead = row?.SoundDead;
        if (!string.IsNullOrEmpty(dead)) FieldAudio.Instance?.PlayEventAt(dead, i.Root.GlobalPosition);
    }

    /// <summary>
    /// StateDeadNPC::vfunc_4's sequence: <see cref="Inst.DeadAnim"/> on the model once, at speed 1, and the exp number at its
    /// end (m_bFinished). Its text keys, a stump's death sound among them, are thrown once a pass from its own start, so once
    /// for a kf that clamps, whatever the npc played before.
    /// </summary>
    void PlayDeadSequence(Inst i, NpcRow row)
    {
        if (i.Model == null) return;
        i.DeadPassing = false;
        var seq = row == null ? null : i.Model.Kfm.ByName(i.DeadAnim);
        var a = seq == null ? null : Anim(i.Model, seq.Id, i.Baked != null);
        i.LiftDropped = a == null;   // its PlayAnimation sets the death sequence's height, 0 (as here) for one the model lacks
        if (a == null) { NoDeathSequence++; return; }
        var (name, key) = SeqName(seq.Id);
        if (i.StunPaused) ShiftClock(i, Now);   // StateStun::vfunc_5 lets the body go on before this state's play
        Wake(i);
        var lib = i.Player.GetAnimationLibrary(DefaultLibrary);
        var clip = Clip(i, seq.Id, a);
        if (!lib.HasAnimation(key)) lib.AddAnimation(key, clip);
        i.Player.Play(key, 0.1);
        i.Player.SpeedScale = 1f;      // StateDeadNPC::vfunc_4 plays it at 1.0 (statedead.cpp:250), whatever the last block's speed
        SyncBaked(i, 0.1f);
        i.Playing = name; i.Sequence = seq.Id;
        StartClock(i, a, 1f);
        LiftSet(i);
        // EndOfSequence of the death sequence (statedead.cpp:291-309) at the end of its first pass, looping kf or not
        // (DeadStep); a body without a death sequence never gets there
        i.DeadPass.Start();
        i.DeadPassing = true;
    }

    /// <summary>
    /// StateDeadNPC::EndOfSequence (@0x1417c3140, statedead.cpp:291-309) once the death sequence's first pass is over
    /// (<see cref="SequencePass"/>: the clip stopped, or its position wrapped on a looping kf): m_bFinished is set and the exp
    /// the own pc got shows. The sequence plays on by its kf's cycle, as vfunc_4's PlayAnimation(m_strAnim, 1.0, false, false)
    /// (:249) leaves it; nothing here freezes it.
    /// </summary>
    void DeadStep(Inst i)
    {
        if (!i.DeadPassing || !i.DeadPass.Ended(i.Player)) return;
        i.DeadPassing = false;
        i.DeadFinished = true;
        if (i.Exp <= 0) return;
        long exp = i.Exp;
        i.Exp = 0;
        ExpShown?.Invoke(i.Talk, exp);
    }

    /// <summary>
    /// A sync block as CNpc::ApplySyncBlock (@0x1410918e0) applies it: the npc is put at the block position, its target yaw is the block's
    /// (snapped when the rotate flag is set), and the block velocity moves it until the next block (<see cref="Process"/>). On a Run_ sequence
    /// an npc more than 30 off the block position does not jump to it: when the point 0.3 s ahead on the velocity is up to twice as far from the npc
    /// as from the block position, the ratio clamped to 0.8 - 1.2 scales the velocity so the npc catches up, unless that is within 3 % of 1.
    /// The animation plays at the block's speed, unclamped (CAnimationManager::PlayAnimation passes fScale through); a Run_ sequence at the
    /// row's anispeed times PCBase::vfunc_97 (<see cref="ScaleRate"/>), times the unclamped ratio while it catches up. As in
    /// CAnimationManager::PlayAnimation the speed only takes when the sequence changes. A block that enters the walk state (2) has
    /// its sequence played again at 1 on the state's first frame (<see cref="WalkStep"/>), so the Run_ speed holds only for a Run_
    /// that starts while the npc already walks.
    /// STILL-OPEN: a block speed of 0 is no clean freeze in either client: Godot scales the cross-fade by SpeedScale too, and the
    /// client's frequency 0 gives a NaN or infinite sequence time (NiControllerSequence.cpp:755).
    /// A jump block (-2/-3) starts the arc mover m_unkDB0 (<see cref="Ms2.Net.Replay.NpcJumpArc"/>, :916-929). One without the arc data
    /// plays its Jump_A / Jump_B from its start at the block speed (:928); one with it plays nothing here, and entering the jump state
    /// (6) plays the arc's sequence at 1 (StateJumpNpc::vfunc_4, stateidle.cpp:1014-1021). While the arc runs a block neither places
    /// nor turns the npc (:961) and <see cref="Process"/> moves it along the arc; the block velocity is kept either way (:972) and
    /// moves the npc once the arc ended.
    /// A block of state 0x11 (spawn) plays no sequence of its own (:953). With a new serial, while the npc is not in the spawn
    /// state, it enters StateSpawn (:975-984) with the sequence of the field's spawn point that its spawn id names
    /// (<see cref="SpawnAnimation"/>), or with none when the id is 0 or names no point (the plain change, :1027); see
    /// <see cref="EnterSpawn"/>. A block of the spawn state while the npc is in it changes nothing (State::vfunc_25,
    /// statemanager.cpp:297).
    /// In the hit state (0xd) the npc keeps its own height (:962-963), and a block of state 0xd with a new serial plays its sequence
    /// again from its start at the block speed (:1022), after the plain play of the block's sequence (:955), and enters
    /// StateHitNPC with the block's fields (:1014-1023, <see cref="Ms2.Net.Packets.NpcSync.HitData"/>) at the height the block
    /// left the npc at; <see cref="HitStep"/> runs the state until it ends by itself.
    /// While the npc's buffs stun it (AdditionalCliList::FUN_1409709b0, :953, <see cref="BuffStunned"/>) the block's own sequence
    /// does not play (<see cref="Ms2.Net.Replay.NpcStates.BlockPlays"/>): the stun sequence its StateStun plays stays
    /// (<see cref="BuffStun"/>). The block still places, turns and moves it.
    /// </summary>
    public void Move(Ms2.Net.Replay.NpcMovedEvent e)
    {
        var b = e.Sync;
        if (!inst.TryGetValue(b.ObjectId, out var i)) return;
        if (LiveSession.NoPlayout) { MoveNow(e, 0f); return; }   // a live run's before: each block as it is read
        playout ??= new(PlayBlock);
        playout.Push(b.ObjectId, e, b.Position.ToVector3(), b.Velocity.ToVector3(), PlayoutEligible(i, b), Now);
    }

    /// <summary>
    /// The playout of the npc blocks (<see cref="Ms2.Net.Replay.NpcPlayout{T}"/>): a block that only moves a standing or walking
    /// npc waits out the connection's measured jitter; anything else plays at once after the npc's waiting blocks. A deliberate
    /// departure from the client, which plays each block as it is read (CNpc::ApplySyncBlock): on a steady connection the
    /// delay is 0 and every block still plays at once.
    /// </summary>
    Ms2.Net.Replay.NpcPlayout<Ms2.Net.Replay.NpcMovedEvent> playout;

    /// <summary>The playout's delay now, in seconds (0 on a steady connection).</summary>
    public double PlayoutDelay => playout?.Clock.Delay ?? 0;

    /// <summary>Npc blocks played after a wait, and npc steps drawn away instead of snapped (counts).</summary>
    public long PlayoutHeld => playout?.Held ?? 0;
    public long SmoothedSteps { get; private set; }

    /// <summary>A block that only moves a standing or walking npc (<see cref="Ms2.Net.Replay.NpcBlockPlayout.Eligible"/>).</summary>
    static bool PlayoutEligible(Inst i, Ms2.Net.Packets.NpcSync b) =>
        Ms2.Net.Replay.NpcBlockPlayout.Eligible(b.State, b.Sequence, i.State, i.Dead, i.Pushed, i.Arc.Moving, i.Eases, i.RideOwner);

    void PlayBlock(Ms2.Net.Replay.NpcMovedEvent e, float late) => MoveNow(e, late);

    /// <summary>Plays the npc's waiting blocks now: another event about it came (a hit, a cast, a death).</summary>
    void FlushMoves(int id) => playout?.Flush(id);

    void MoveNow(Ms2.Net.Replay.NpcMovedEvent e, float late)
    {
        var b = e.Sync;
        if (!inst.TryGetValue(b.ObjectId, out var i)) return;
        i.Target = Placed(b.Position.ToVector3());
        i.Moves++;
        i.AnimKey = b.Sequence;                     // CNpc::ApplySyncBlock (:899): m_nDE8, read whatever the state
        SetOwnerEffectActor(i, b.OwnerActor);       // :959, the block's owner actor (0 for a non-boss block)
        if (!i.Dead && i.BossRow != null && b.OwnerActor != 0) LiveSession.Instance?.NoteBossAggro(b.OwnerActor);
        SetEmotion(b.ObjectId, i, b.Emotion);       // :960, the block's emotion bit, whatever the state
        bool hitHeld = i.State == 0xd;              // GetCurStateId() before the block's own state is entered (:962)
        bool fresh = b.Serial != i.Serial;
        byte before = i.State;
        bool stunned = BuffStunned(b.ObjectId);     // AdditionalCliList::FUN_1409709b0 (:953, :1025)
        var talk = SyncState(i, b.State, b.Serial, stunned);
        if (fresh && b.State == 0x11 && i.State == 0x11 && before != 0x11) EnterSpawn(i, b);
        if (fresh && b.State == Ms2.Ui.Skills.NpcRegenState.State && i.State == b.State && before != b.State) EnterRegen(i, b.ObjectId);
        if (i.Dead) { i.Velocity = default; i.Eases = true; i.Step?.End(); return; }       // a dead body keeps its last frame
        i.Eases = false;
        i.HeldForTalk = false;
        var vel = G(b.Velocity.ToVector3());
        bool place = true;
        float speed = b.AnimSpeed;
        var at = b.Position.ToVector3() + new System.Numerics.Vector3(0, 0, World.FieldNpcs.PacketLift);
        if (i.Arc.Begin(b, at))
        {
            i.Step?.End();
            if (!b.JumpAbsolute) PlayNamed(i, i.Arc.Name, speed, true);
        }
        else
        {
            string name = b.Sequence >= 0 ? i.Model?.Kfm.ById(b.Sequence)?.Name : null;
            if (name != null && name.StartsWith("Run_", System.StringComparison.Ordinal))
            {
                speed = i.AniSpeed;
                var own = OnLine(i);
                if (own.DistanceTo(i.Target) > 30f)
                {
                    var ahead = i.Target + vel * 0.3f;
                    float ratio = (ahead - own).Length() / (ahead - i.Target).Length();
                    if (ratio < 2f)
                    {
                        float scale = Mathf.Clamp(ratio, 0.8f, 1.2f);
                        if (scale > 1.03f || scale < 0.97f) { speed *= ratio; vel *= scale; place = false; }
                    }
                }
            }
            if (i.Model != null && name != null && b.Sequence != i.Sequence)
            {
                if (Ms2.Net.Replay.NpcStates.BlockPlays(b.State, stunned)) Play(i, b.Sequence, speed);
                else if (stunned) StunBlockedPlays++;
            }
            if (i.Model != null && name != null && fresh && b.State == 0xd) Play(i, b.Sequence, speed, true);
        }
        // StateJumpNpc::vfunc_4 (stateidle.cpp:1014-1021) runs only when the block changes the npc into the state: not when it is
        // stunned or dead (i.State stays) and not when it was jumping already (the unforced same-state change is refused)
        if (fresh && b.State == 6 && i.State == 6 && Ms2.Net.Replay.NpcStates.EntryRuns(6, before)
            && talk == Ms2.Net.Replay.NpcTalkFacing.Step.Enter && i.Arc.Moving) PlayNamed(i, i.Arc.Name, 1f, false);
        // vfunc_59(0x16) after the block's own sequence (:955, :1006): StateTalkNpc::vfunc_4 plays its talk or idle sequence
        if (fresh && talk == Ms2.Net.Replay.NpcTalkFacing.Step.Enter && b.State == Ms2.Net.Replay.NpcTalkFacing.TalkState
            && i.State == Ms2.Net.Replay.NpcTalkFacing.TalkState) EnterTalk(i);
        if (!i.Arc.Moving)
        {
            if (hitHeld) i.Target.Y = Base(i).Y;
            if (place)
            {
                // the playout's late block is drawn as far along its velocity as it is late; while the playout runs (a jittery
                // connection) a small step is drawn away over SmoothOffset.Tau instead of in one frame
                var to = late > 0f ? i.Target + vel * late : i.Target;
                if (Smooths(i, b) && i.Smooth.Place(P(i.Root.Position), P(to))) { SmoothedSteps++; i.Root.Position = to + G(i.Smooth.Offset); }
                else { i.Smooth.Clear(); i.Root.Position = to; }
                i.Lifted = 0f;
            }
            // a deliberate departure from the client (no ground resolve between blocks, PCBase::vfunc_19, pcbase.cpp:1344): the
            // line this block draws along, from the block's point (or, catching up, the npc's own point on its line), gets the
            // ground under it so the npc is drawn on stair steps, not through them (Ms2.Net.Replay.NpcStepGround)
            if (i.Step != null || vel.Y != 0f)
            {
                var line = place ? i.Target : OnLine(i);
                (i.Step ??= new Ms2.Net.Replay.NpcStepGround()).Begin(P(line), P(vel));
            }
            i.TargetYaw = b.RotationZ;
            if (b.Rotates) SetYaw(i, b.RotationZ);
        }
        // vfunc_59(0xd, StateHitData, 0, 1) after the place (:1014-1023): forced, so a hit while in the state enters it anew
        if (fresh && b.State == 0xd && i.State == 0xd)
        {
            i.Hit.Enter(b.HitData, Now, Base(i).Y);
            if (LiveSession.LiveCheck) GD.Print($"live: npc {b.ObjectId} hit state, stay {i.Hit.Data.Delay}, push {i.Hit.Data.PushTime}, lift {i.Hit.Data.Lift}, down {i.Hit.Data.Down}");
        }
        // the talk branch's LookAtPoint(local player, 0) comes after the block's SetTargetYaw (:966, :1003): the npc turns
        // to the own PC at its rotation speed, no snap
        if (talk == Ms2.Net.Replay.NpcTalkFacing.Step.LookAtPlayer && OwnPosition() is { } me)
            i.TargetYaw = Ms2.Net.Replay.NpcTalkFacing.LookYaw(new System.Numerics.Vector3(i.Root.Position.X, -i.Root.Position.Z, i.Root.Position.Y), me);
        // the quest's portal summon request makes the npc look at the portal instead (:989-995 of an idle talk state, :1007-1014 of state 0x38)
        if ((talk == Ms2.Net.Replay.NpcTalkFacing.Step.LookAtPortal
                || (fresh && Ms2.Net.Replay.NpcTalkFacing.LooksAtPortalOnSummonState(b.State, (i.Talk?.Row ?? i.Model?.Row)?.LookAtMyPcWhenTalking ?? true, true)))
            && PortalSummonTarget() is { } portal)
            i.TargetYaw = Ms2.Net.Replay.NpcTalkFacing.LookYaw(new System.Numerics.Vector3(i.Root.Position.X, -i.Root.Position.Z, i.Root.Position.Y), portal);
        i.Velocity = vel;
    }

    /// <summary>
    /// The spawn branch of ApplySyncBlock (:975-984) and StateSpawn::vfunc_4 (statespawn.cpp:65-77): the npc and its shadow are
    /// hidden (AddHideReason(10), SetShadowVisible(false)) for the delay its object id draws, with the sequence of the point the
    /// block's spawn id names. <see cref="Process"/> runs the state (<see cref="SpawnStep"/>).
    /// </summary>
    void EnterSpawn(Inst i, Ms2.Net.Packets.NpcSync b)
    {
        int id = b.SpawnId;
        i.Spawn.Enter(b.ObjectId, id != 0 ? SpawnAnimation(id) : null, Now * 1000.0);
        // GetAnimationDuration (0x14099eb30): the sequence's length, 0 for one the body lacks
        i.SequenceLength ??= name => i.Model?.Kfm.ByName(name) is { } seq ? (float)(Anim(i.Model, seq.Id, i.Baked != null)?.Length ?? 0) : 0f;
        SpawnHidden(i, true);
        if (LiveSession.LiveCheck) GD.Print($"live: npc {b.ObjectId} spawn state, point {id}, sequence {i.Spawn.Animation ?? "none"}, hidden {i.Spawn.Delay} ms");
    }

    /// <summary>The current field's live npc quest masks (<see cref="Ms2.Ui.NpcQuestVisibility"/>); null or a null answer:
    /// no masks.</summary>
    public Func<Ms2.Ui.NpcQuestVisibility> QuestMasks;

    /// <summary>CNpc::UpdateQuestVisibility (@0x141094e60, unit_14108e1e0_npcactorandvibrate.cpp:1528-1538): an npc the
    /// table has a mask for is hidden with reason 5 while the mask fails and shown again when it passes.</summary>
    void UpdateQuestVisibility(Inst i)
    {
        if (!i.QuestMasked || QuestMasks?.Invoke() is not { } qm) return;
        bool shows = qm.Shows(i.NpcId);
        SetHideReason(i, Ms2.Ui.NpcQuestVisibility.HideReasonQuest, !shows);
        SetCapsuleGroup(i, Ms2.Ui.NpcControllerGroup.Quest(true, shows, i.Dead, i.CapsuleIgnore));
    }

    /// <summary>CNpc::vfunc_43 (@0x1410945c0, unit_14108e1e0_npcactorandvibrate.cpp:1414-1423) after a PlayAnimation set the
    /// height off the ground (<see cref="SequenceLift"/>): the controller leaves group 4 while the sequence lifts the npc
    /// (<see cref="Ms2.Ui.NpcControllerGroup.Lift"/>); a masked npc keeps its group.</summary>
    void LiftSet(Inst i) => SetCapsuleGroup(i, Ms2.Ui.NpcControllerGroup.Lift(i.QuestMasked, SequenceLift(i), i.Dead, i.CapsuleIgnore));

    /// <summary>GameObjectController::SetCollisionGroup on the npc's capsule; nothing for vfunc_126's early return (null)
    /// or the group it already has.</summary>
    void SetCapsuleGroup(Inst i, int? group)
    {
        if (group is not { } g || g == i.CapsuleGroup) return;
        i.CapsuleGroup = g;
        if (i.Capsule != null) World.NpcPresence.SetGroup(i.Capsule, g);
        if (LiveSession.LiveCheck) GD.Print($"live: npc {i.NpcId} controller group {g}");
    }

    /// <summary>WorldService::FUN_141bd3ae0 (worldservice_1.cpp:7152-7158): every npc's quest mask again, on the quest
    /// manager's dirty flag.</summary>
    public void UpdateQuestVisibility()
    {
        foreach (var i in inst.Values) UpdateQuestVisibility(i);
    }

    /// <summary>PCBase::AddHideReason / RemoveHideReason, then ApplyHideReasons (<see cref="Ms2.Ui.ActorHideReasons"/>,
    /// pcbase.cpp:1155-1203): vfunc_23 sets the hidden flag (m_unk_b0) and the entity's visible property, here the root's
    /// Visible, which takes the body, the simple shadow and the root's effects with it; SetShadowVisible goes with it. The talk
    /// (actionkeyobject.cpp:1385), the click and the minimap read it, and the name tag hides with it (UIHudEntity::Entity::vfunc_8,
    /// uihudentity.cpp:200).</summary>
    void SetHideReason(Inst i, int reason, bool on)
    {
        var view = new HideView(this, i);
        if (!Ms2.Ui.ActorHideReasons.Apply(ref i.HideReasons, reason, on, ref view)) return;
        if (LiveSession.LiveCheck) GD.Print($"live: npc {i.NpcId} hide reason {reason} {(on ? "on" : "off")}, {(i.HideReasons == 0 ? "shown" : "hidden")}");
    }

    /// <summary>The npc's root, name tag and simple shadow as ApplyHideReasons sets them.</summary>
    readonly struct HideView : Ms2.Ui.IHideReasonView
    {
        readonly NpcLayer layer; readonly Inst i;
        public HideView(NpcLayer layer, Inst i) { this.layer = layer; this.i = i; }
        public void SetShown(bool shown) => i.Root.Visible = shown && !i.OptionHidden;
        public void SetTagHidden(bool hidden) => layer.Tags?.SetHidden(i.Root, hidden || i.OptionHidden);
        public void SetShadowVisible(bool visible) => FieldShadows.SetShadowVisible(i.Root, visible && !i.OptionHidden);
    }

    /// <summary>StateSpawn::vfunc_4 / vfunc_5 (statespawn.cpp:72-73, :88-89): SetShadowVisible(false) then AddHideReason(10);
    /// RemoveHideReason(10) then SetShadowVisible(true). The reason goes through the one apply, so the spawn hides the root
    /// (body, shadow, effects and name tag), as the other reasons do.</summary>
    void SpawnHidden(Inst i, bool hidden)
    {
        if (hidden) { FieldShadows.SetShadowVisible(i.Root, false); SetHideReason(i, Ms2.Ui.OwnStateExit.SpawnHideReason, true); }
        else { SetHideReason(i, Ms2.Ui.OwnStateExit.SpawnHideReason, false); FieldShadows.SetShadowVisible(i.Root, true); }
    }

    /// <summary>AddHideReason(<paramref name="reason"/>) / RemoveHideReason on the object <paramref name="id"/>; false when it is not here.</summary>
    public bool SetHideReason(int id, int reason, bool on)
    {
        if (!inst.TryGetValue(id, out var i)) return false;
        SetHideReason(i, reason, on);
        return true;
    }

    /// <summary>The pet's owner id as the pet options see it: true when FUN_140b10150 holds for the pet (<see cref="Ms2.Ui.Items.PetActor.Hidden"/>),
    /// its own hide reasons passed as <paramref name="hideReasons"/>. Set by the live session; null shows every pet.</summary>
    public Func<int, bool, bool> PetOptionHides;

    /// <summary>
    /// CPet::vfunc_53 (unit_140b0f4c0_petactor.cpp:289-299), the 1000 ms timer m_timer1030: when the hidden flag differs from
    /// FUN_140b10150, vfunc_23 sets it and the shadow follows (SetShadowVisible). The flag is the pet options' alone: the hide
    /// reasons keep their own bits (FUN_140b10150 reads them through IsHidden), and the root shows only with none of them.
    /// </summary>
    void PetOptionStep(Inst i)
    {
        if (Now < i.NextOptionCheck) return;
        i.NextOptionCheck = Now + 1.0;
        bool hide = PetOptionHides?.Invoke(i.PetOwner, i.HideReasons != 0) ?? i.HideReasons != 0;
        bool optionHide = hide && i.HideReasons == 0;
        if (i.OptionHidden == optionHide) return;
        i.OptionHidden = optionHide;
        bool shown = i.HideReasons == 0 && !optionHide;
        i.Root.Visible = shown;
        Tags?.SetHidden(i.Root, !shown);
        FieldShadows.SetShadowVisible(i.Root, shown);
        if (LiveSession.LiveCheck) GD.Print($"live: pet {i.Talk.ObjectId} {(shown ? "shown" : "hidden")} by the pet options");
    }

    /// <summary>PCBase::IsHidden @0x14166cad0 (pcbase.cpp:1175): any hide reason (1, 5 or 10) is set on the object <paramref name="id"/>.</summary>
    public bool IsHidden(int id) => inst.TryGetValue(id, out var i) && i.HideReasons != 0;
    /// <summary><see cref="IsHidden"/> by a reason of the client's: not by <see cref="BodyLoadingHideReason"/>, this layer's own
    /// while the body still loads, where the client's object has its body as it is made.</summary>
    public bool IsHiddenInClient(int id) => inst.TryGetValue(id, out var i) && (i.HideReasons & ~(1 << BodyLoadingHideReason)) != 0;

    /// <summary>
    /// StateSpawn::vfunc_3 (statespawn.cpp:94-130) for one frame, and vfunc_5 (:80-92) once the npc left the state some other
    /// way (a block of another state, a death, a cast): shown again. At the delay's end the npc is shown and the point's
    /// sequence plays forced at speed 1 and the npc data's regenEffect plays at its place; at its length the npc goes to the idle
    /// state (vfunc_59(1)).
    /// </summary>
    void SpawnStep(Inst i, float dt)
    {
        if (i.State != 0x11) { i.Spawn.Leave(); SpawnHidden(i, false); return; }
        var step = i.Spawn.Update(dt, Now * 1000.0, i.SequenceLength);
        if (step is Ms2.Ui.Skills.NpcSpawnState.Step.Show or Ms2.Ui.Skills.NpcSpawnState.Step.ShowAndIdle)
        {
            SpawnHidden(i, false);
            if (!string.IsNullOrEmpty(i.Spawn.Animation)) PlayNamed(i, i.Spawn.Animation, 1f, true);
            PlayRegenEffect(i);      // :114-127
        }
        if (step is Ms2.Ui.Skills.NpcSpawnState.Step.Idle or Ms2.Ui.Skills.NpcSpawnState.Step.ShowAndIdle) i.State = 1;
    }

    /// <summary>
    /// StateRegen::vfunc_4 (statemanager.cpp:949-982), entered by a block of the regen state with a new serial (the plain
    /// change, :1028-1032, after the block's own sequence played): the shadow off (SetShadowVisible(false)); a body without
    /// Regen_A goes to idle at once (vfunc_59(1)), its shadow left off as the client leaves it; else hide reason 9 for the delay
    /// the object id draws. A maid npc's record sets the variants (<see cref="Ms2.Ui.Skills.NpcRegenState.MaidInfo"/>, :962-982).
    /// <see cref="Process"/> runs the state (<see cref="RegenStep"/>).
    /// </summary>
    void EnterRegen(Inst i, int objectId)
    {
        FieldShadows.SetShadowVisible(i.Root, false);
        bool has = i.Model?.Kfm.ByName(Ms2.Ui.Skills.NpcRegenState.Sequence) != null;
        bool hasB = i.Model?.Kfm.ByName(Ms2.Ui.Skills.NpcRegenState.SequenceB) != null;
        var maid = i.Talk?.MaidUid > 0 ? MaidOf(i.Talk.MaidUid) : null;
        if (i.Regen.Enter(objectId, has, Now * 1000.0, maid, hasB) == Ms2.Ui.Skills.NpcRegenState.Entry.Idle) { i.State = 1; return; }
        SetHideReason(i, Ms2.Ui.Skills.NpcRegenState.HideReason, true);
        if (LiveSession.LiveCheck) GD.Print($"live: npc {objectId} regen state, hidden {i.Regen.Delay} ms");
    }

    /// <summary>
    /// StateRegen::vfunc_9 (statemanager.cpp:1003-1048) for one frame, its EndOfSequence (:1052-1056) and vfunc_5 (:984-998)
    /// once the npc left the state (a block of another state, a death): at the delay's end Regen_A plays forced at 1, hide
    /// reason 9 goes, the npc data's regenEffect plays at the npc's place (no actor, object kind 0) and the npc says its line of
    /// popup state 2 (<see cref="ScriptLine"/>); the "end" key of a REGEN sequence (the block's own play included, which may end
    /// while the npc is still hidden) sends it to the idle state.
    /// </summary>
    void RegenStep(Inst i, float dt)
    {
        if (i.State != Ms2.Ui.Skills.NpcRegenState.State) { RegenLeft(i); return; }
        if (i.Regen.Update(Now * 1000.0) == Ms2.Ui.Skills.NpcRegenState.Step.Show)
        {
            PlayNamed(i, i.Regen.ShowSequence, 1f, true);
            SetHideReason(i, Ms2.Ui.Skills.NpcRegenState.HideReason, false);
            PlayRegenEffect(i);      // :1016-1025
            if (i.Regen.ShowLineKind is > 0 and var kind) ScriptLine?.Invoke(i.Regen.ObjectId, kind);
            RegenShows++;
            if (LiveSession.LiveCheck) GD.Print($"live: npc {i.Regen.ObjectId} regen shown at {Now:0.000}, {i.Regen.ShowSequence}, line {i.Regen.ShowLineKind}, effect {table.Find(i.NpcId)?.RegenEffect ?? "none"}");
            return;
        }
        if (!i.SeqEnd.Thrown(Now - dt, Now) || i.Model == null) return;
        if (Ms2.Ui.Skills.NpcRegenState.EndsState(i.Model.Kfm.ById(i.Sequence)?.Name, RegenNames()))
        {
            i.State = 1; RegenLeft(i);
            if (LiveSession.LiveCheck) GD.Print($"live: npc {i.Regen.ObjectId} regen over at {Now:0.000}");
        }
    }

    /// <summary>The npc data's regenEffect (NpcDataCli m_strRegenEffect) inserted at the npc's place with an identity rotation, no
    /// actor and object kind 0: StateSpawn's show (statespawn.cpp:114-127) and StateRegen's (statemanager.cpp:1016-1025).</summary>
    void PlayRegenEffect(Inst i)
    {
        if (i.Root == null || table.Find(i.NpcId)?.RegenEffect is not { Length: > 0 } regen) return;
        EffectPlayed?.Invoke(i.NpcId, regen);
        Combat?.PlayEffect(regen, i.Root.GlobalPosition, Basis.Identity, Ms2.Audio.SoundMusicEffectState.CasterSystem);
    }

    /// <summary>StateRegen::vfunc_5: RemoveHideReason(9).</summary>
    void RegenLeft(Inst i)
    {
        i.Regen.Leave();
        SetHideReason(i, Ms2.Ui.Skills.NpcRegenState.HideReason, false);
    }

    /// <summary>The REGEN action's names in group 0 of table/pcactiondata.xml (FUN_14166de90(0x2c)'s list for an npc).</summary>
    string[] RegenNames()
    {
        return Actions().TryGetValue(Movement.ActionAnims.TypeName(Ms2.Ui.Skills.NpcRegenState.RegenAction) ?? "", out var names) ? names : Array.Empty<string>();
    }

    /// <summary>CNpc::GetMaid for a maid uid, as StateRegen reads it at its entry (:962-982); null for no record.</summary>
    public Func<long, Ms2.Ui.Skills.NpcRegenState.MaidInfo?> MaidOf = uid =>
        LiveSession.Instance is { } s && s.Maids.Find(uid) is { } m
            ? new Ms2.Ui.Skills.NpcRegenState.MaidInfo(m.IsExpired(s.ServerTime), m.Mode, m.Value28 == s.OwnAccountId) : null;

    /// <summary>FUN_1410943b0(npc, kind): the npc's script line (<see cref="World.NpcEmoticons.ScriptLine"/>), by object id.</summary>
    public Action<int, int> ScriptLine = (id, kind) => World.NpcEmoticons.Live?.ScriptLine(id, kind);
    /// <summary>StateIdlePet::PlayPetVoice(kind) on the pet of this object id (<see cref="World.NpcEmoticons.PetVoiceLine"/>): the
    /// text the balloon shows, null for none.</summary>
    public Func<int, int, string> PetVoiceLine = (id, kind) => World.NpcEmoticons.Live?.PetVoiceLine(id, kind);
    /// <summary>CPet::FUN_140b114e0(kind) on the pet of this object id (<see cref="World.NpcEmoticons.PetSayLine"/>), the call
    /// StateSummonExpire makes: the text the balloon shows, null for none.</summary>
    public Func<int, int, string> PetSayLine = (id, kind) => World.NpcEmoticons.Live?.PetSayLine(id, kind);
    /// <summary>PetTiredTime in ms (<see cref="World.NpcEmoticons.PetTiredTimeMs"/>).</summary>
    public Func<uint> PetTiredTimeMs = () => World.NpcEmoticons.Live?.PetTiredTimeMs ?? Ms2.Net.Replay.PetExpireState.DefaultTiredTimeMs;
    /// <summary>StateIdlePet::EndOfSequence's voice part on the pet of this object id (<see cref="World.NpcEmoticons.PetSequenceEnded"/>):
    /// true when m_nVoiced was set and no balloon shows (the sub-state goes back to 1).</summary>
    public Func<int, bool> PetSequenceEnded = id => World.NpcEmoticons.Live?.PetSequenceEnded(id) ?? true;
    /// <summary>The pet voice lines given (kind, text or null), for the checks.</summary>
    public Action<int, int, string> PetVoiceGiven;
    /// <summary>The regen shows (StateRegen's delay over), for the checks.</summary>
    public int RegenShows { get; private set; }

    /// <summary>PlayAnimation by name (PCBase::PlayAnimation): nothing when the body has no such sequence; without
    /// <paramref name="force"/> nothing when it is the sequence playing.</summary>
    bool PlayNamed(Inst i, string name, float speed, bool force)
    {
        if (i.Pending != null) { PendPlay(i, name, speed, force); return false; }
        var seq = i.Model?.Kfm.ByName(name);
        if (seq == null) { i.LiftDropped = i.Model != null; LiftSet(i); return false; }   // animationmanager.cpp:266-271: the height is 0 first
        if (!force && seq.Id == i.Sequence) return false;
        int before = SequencesPlayed;
        Play(i, seq.Id, speed, force);
        return SequencesPlayed != before;
    }

    /// <summary>The npc's buffs stun it (AdditionalCliList::FUN_1409709b0, the latch RemoteLayer keeps per npc list).</summary>
    public Func<int, bool> BuffStunned = _ => false;

    /// <summary>The live run's count of StateStun entries by a stun buff on an npc, and of sync blocks whose sequence or state
    /// a stunned npc did not take (ApplySyncBlock :953, :1025).</summary>
    public int StunEntries { get; private set; }
    public int StunBlockedPlays { get; private set; }
    public int StunBlockedStates { get; private set; }
    /// <summary>A live check's view of an npc: its state, the kfm name of the sequence it plays, its StateStun sub and where its
    /// root stands; null when the field has none.</summary>
    public (byte State, string Playing, int Sub, Godot.Vector3 At)? StunViewOf(int id) =>
        inst.TryGetValue(id, out var i) ? (i.State, (i.Sequence < 0 ? null : i.Model?.Kfm.ById(i.Sequence)?.Name) ?? i.Playing, i.Stun?.Sub ?? 0,
            i.Root != null && GodotObject.IsInstanceValid(i.Root) ? i.Root.GlobalPosition : default) : null;

    /// <summary>
    /// The stun buff's entry on an npc this frame (AdditionalCliList::FUN_1409713b0, additionalcli_2.cpp:829-831, from the npc
    /// list's Update, <see cref="RemoteLayer"/>): the stun animation kept (:830), then vfunc_59(0x12, StateStunData(stun), sub, 0)
    /// through PCBase::vfunc_59 and CStateManager::ChangeState (statemanager.cpp:291-316): a running StateStun only takes the
    /// sub; else the sub, then StateStun::vfunc_4 (statestun.cpp:77-113, <see cref="Ms2.Net.Replay.StunState.BuffEnter"/>): the
    /// set by the sub (an npc's stun of 2 or 6 is the plain "Stun_A" set, :806-815), the phase played at 1 without force, the
    /// pause for 0x41, the buff's animation for 0x46, then the "Stun" face (FUN_14166ef10("Stun", 1, 0, false), :112).
    /// The state left ends by its own polls (<see cref="RemoteLayer"/>'s skill effects, <see cref="SpawnStep"/>).
    /// </summary>
    public bool BuffStun(int id, int stun, int sub, string animation)
    {
        FlushMoves(id);   // the blocks sent before this play first
        if (!inst.TryGetValue(id, out var i) || i.Dead) return false;
        i.StunAnimation = animation;
        var s = i.Stun ??= new Ms2.Net.Replay.StunState { Rand = crtRand };
        bool entered = s.BuffEnter(i.State == 0x12, stun, sub, animation);
        if (entered)
        {
            i.State = 0x12;
            StunEntries++;
            i.Face?.Play(Ms2.Net.Replay.StunState.Face, false, NowMs);
            if (LiveSession.LiveCheck) GD.Print($"npc stun: {id} enters StateStun, stun {stun}, sub 0x{sub:x}, plays {s.Played ?? "nothing"}{(s.Paused ? ", paused" : "")}");
        }
        StunShow(i);
        return entered;
    }

    /// <summary>What StateStun asked of the body since the last call: a new PlayAnimation(name, 1, bForce, false) (its "end" key
    /// is the EndOfSequence <see cref="StunStep"/> takes), and the pause while sub 0x41 runs.</summary>
    void StunShow(Inst i)
    {
        var s = i.Stun;
        if (s.Plays != i.StunPlays)
        {
            i.StunPlays = s.Plays;
            if (!string.IsNullOrEmpty(s.Played) && i.Model != null) PlayNamed(i, s.Played, 1f, s.Force);
        }
        StunHold(i, Now);
    }

    /// <summary>
    /// The body stands still from <paramref name="at"/> on while StateStun pauses it, or goes on from where it stood
    /// (GameObject::FUN_14123d7a0("stun", ...), gameobject.cpp:902-909): the player and the sequence's clock both. A play in
    /// the pause starts the player, which is stopped again here. A player that was at its end at the pause stays there: a
    /// play would start it over.
    /// </summary>
    void StunHold(Inst i, double at)
    {
        if (i.Player == null) return;
        bool paused = i.State == 0x12 && i.Stun.Paused;
        if (paused)
        {
            if (!i.StunPaused) { i.StunPaused = true; i.PausedAt = at; i.PausedPlaying = false; }
            if (!i.Player.IsPlaying()) return;
            i.PausedPlaying = true;
            Wake(i);
            i.Player.Pause();
            SyncBaked(i, 0f);
        }
        else if (i.StunPaused)
        {
            i.StunPaused = false;
            ShiftClock(i, at);
            if (!i.PausedPlaying || i.Player.IsPlaying()) return;   // the state entered since has played its own
            Wake(i);
            i.Player.Play();
            SyncBaked(i, 0f);
        }
    }

    /// <summary>
    /// StateStun's frame on an npc (StateStun::vfunc_3, statestun.cpp:123-159; its zero move does nothing on an npc, CNpc::vfunc_68
    /// returns 0): nothing while the npc's buffs stun it; else the plain and the other one-shot subs enter StateIdleNPC (vfunc_59(1);
    /// StateIdleNPC::vfunc_4, stateidle.cpp:762-773, plays nothing: the next sync block's sequence plays), 0x41 lets the body play
    /// on first, and a lie sub stands up once (0x3f). Then the "end" key the body's played sequence threw in this frame
    /// (<see cref="Inst.SeqEnd"/>: each pass of a looping kf, once for a clamped one), StateStun::EndOfSequence (:162-195):
    /// <see cref="Ms2.Net.Replay.StunState.Step"/>. The sequence is the body's, whoever played it: a stun phase the model lacks
    /// (no npc model has Snare_A or Vomit_A) plays nothing, and the sequence playing on ends the state as the client's does.
    /// </summary>
    void StunStep(Inst i, int id, float dt)
    {
        var step = i.Stun.Step(BuffStunned(id), i.SeqEnd, Now - dt, Now, i.StunAnimation);
        if (step == Ms2.Net.Replay.StunState.StepResult.Leaves) StunLeft(i, id);
        else if (step == Ms2.Net.Replay.StunState.StepResult.Plays) StunShow(i);
    }

    void StunLeft(Inst i, int id)
    {
        i.State = 1;
        StunShow(i);
        if (LiveSession.LiveCheck) GD.Print($"npc stun: {id} leaves StateStun for StateIdleNPC");
    }

    /// <summary>
    /// StateTalkNpc::vfunc_4 (statetalk.cpp:265-283) on an npc that has just entered the talk state: its talk sequence (TALK_IDLE)
    /// while a talk is open, else its idle one, at speed 1 without force (<see cref="Ms2.Net.Replay.NpcTalkFacing.EnterSequence"/>).
    /// A walking npc's walk sequence stops there; the block's velocity (0 for a talk block) stops its motion, since the state's own
    /// per-frame move (vfunc_68 with a zero vector, :285-291) does nothing on an npc (CNpc::vfunc_68 returns 0).
    /// </summary>
    void EnterTalk(Inst i)
    {
        if (i.Model == null) return;
        string name = Ms2.Net.Replay.NpcTalkFacing.EnterSequence(i.TalkPhase == Ms2.Net.Replay.NpcTalkFacing.Talking, ActionName,
            n => i.Model.Kfm.ByName(n) != null);
        if (!string.IsNullOrEmpty(name)) PlayNamed(i, name, 1f, false);
    }

    /// <summary>
    /// PCBase::vfunc_123 (pcbase.cpp:3494) on an npc: the action's name in its action group, group 0 of table/pcactiondata.xml
    /// (InitActionData's Find(vfunc_57()), :3573; an npc's vfunc_57 is 0, :1086); a type with several names draws one,
    /// rand() % count (PCActionList::RandomIndex, actioncontainer.cpp:146). Empty for a type the group lacks.
    /// </summary>
    string ActionName(int action)
    {
        string type = Movement.ActionAnims.TypeName(action);
        if (type == null || !Actions().TryGetValue(type, out var names) || names.Length == 0) return "";
        return names[crtRand() % names.Length];
    }

    /// <summary>table/pcactiondata.xml group 0 (an npc's vfunc_57): the names of each action type, read on the first use.</summary>
    Dictionary<string, string[]> Actions()
    {
        if (actions == null)
        {
            actions = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            var x = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", "table/pcactiondata.xml"));
            foreach (var g in x.Root?.Elements("group") ?? Enumerable.Empty<System.Xml.Linq.XElement>())
            {
                if ((string)g.Attribute("groupID") != "0") continue;
                foreach (var v in g.Elements("v"))
                    actions[(string)v.Attribute("type") ?? ""] = Array.ConvertAll(((string)v.Attribute("names") ?? "").Split(','), n => n.Trim());
                break;
            }
        }
        return actions;
    }

    /// <summary>
    /// The state part of CNpc::ApplySyncBlock (unit_14108e1e0_npcactorandvibrate.cpp:973-1032): a block whose serial is the last one
    /// (m_nDAC) changes nothing; otherwise the serial is kept and the block's state entered (vfunc_59), except 0x12, gosNone (0) and a
    /// state the npc does not have (<see cref="Ms2.Net.Replay.NpcStates.BlockEnters"/>).
    /// The spawn (0x11), talk (0x16) and hit (0xd) branches enter their state too, with their data.
    /// The talk branch (:986-1006, <see cref="Ms2.Net.Replay.NpcTalkFacing.OnBlock"/>) keeps the state or looks at the own PC
    /// (the step is returned; <see cref="Move"/> turns the npc after the block's yaw); entering the talk state sets its phase
    /// from <see cref="Talking"/> (StateTalkNpc::vfunc_4).
    /// A stunned npc (AdditionalCliList::FUN_1409709b0, :1025) takes no other state than those four branches'
    /// (<see cref="Ms2.Net.Replay.NpcStates.BlockEnters(byte, bool)"/>).
    /// The same state again is entered only when forced (talk, hit); otherwise the current state refuses it (State::vfunc_25,
    /// statemanager.cpp:297, <see cref="Ms2.Net.Replay.NpcStates.EntryRuns"/>) and no entry runs: the walk entry
    /// (<see cref="Ms2.Net.Replay.NpcWalkRate.Enters"/>), the spawn and regen entries and the jump play in <see cref="Move"/>
    /// test the state before the block.
    /// Entering the talk state plays its sequence in <see cref="Move"/> after the block's own (<see cref="EnterTalk"/>).
    /// </summary>
    Ms2.Net.Replay.NpcTalkFacing.Step SyncState(Inst i, byte state, ushort serial, bool stunned)
    {
        if (serial == i.Serial) return Ms2.Net.Replay.NpcTalkFacing.Step.Keep;
        i.Serial = serial;
        bool talking = Talking();
        var row = i.Talk?.Row ?? i.Model?.Row;
        var step = Ms2.Net.Replay.NpcTalkFacing.OnBlock(state, i.State, i.TalkPhase, talking, row?.LookAtMyPcWhenTalking ?? true, PortalSummonTarget() != null);
        if (step != Ms2.Net.Replay.NpcTalkFacing.Step.Enter) return step;
        if (stunned && Ms2.Net.Replay.NpcStates.BlockEnters(state) && !Ms2.Net.Replay.NpcStates.BlockEnters(state, true)) StunBlockedStates++;
        if ((i.Pet ? Ms2.Net.Replay.NpcStates.BlockEntersPet(state, stunned) : Ms2.Net.Replay.NpcStates.BlockEnters(state, stunned)) && !i.Dead)
        {
            if (Ms2.Net.Replay.NpcWalkRate.Enters(i.State, state)) i.Walk = Ms2.Net.Replay.NpcWalkRate.Enter();   // StateWalkNPC::vfunc_4
            i.State = state;
            if (state == Ms2.Net.Replay.NpcTalkFacing.TalkState) i.TalkPhase = Ms2.Net.Replay.NpcTalkFacing.EnterPhase(talking);
        }
        return step;
    }

    /// <summary>UITalkManager::GetTalking() != 0: a talk with an npc is open (the talk branch's test, :987 and :998).</summary>
    public Func<bool> Talking = () => false;
    /// <summary>The local player's position in client space (the talk look's target, :1003); null without one.</summary>
    public Func<System.Numerics.Vector3?> OwnPosition = () => null;
    /// <summary>The target portal's client position while a quest portal summon request is active
    /// (<see cref="Ms2.Net.Replay.PortalSummonRequest"/>, CQuestManager::GetTargetObjectPosition); null when none, no such portal or a zero position.</summary>
    public Func<System.Numerics.Vector3?> PortalSummonTarget = () => null;

    /// <summary>The npc's state (GetCurStateId), 0 when there is no npc of the id.</summary>
    public byte StateOf(int id) => inst.TryGetValue(id, out var i) ? i.State : (byte)0;

    /// <summary>The pet's idle sub-state (StateIdlePet m_n10), whether it spoke in it (m_nVoiced), and whether the sequence playing
    /// is the SKILL action's (for the checks).</summary>
    public (int Sub, bool Voiced, bool SkillSeq, int SkillSeqs) PetSubOf(int id) =>
        inst.TryGetValue(id, out var i) ? (i.PetSub, i.PetVoiced, i.PetSkillSeqs != null && Array.IndexOf(i.PetSkillSeqs, i.Sequence) >= 0, i.PetSkillSeqs?.Length ?? -1) : default;

    /// <summary>AdditionalCliList::FUN_1409713b0's owner checks (additionalcli_2.cpp:788-794) for an npc: its current health
    /// (FUN_141670a00(4)) and its state's vfunc_17 (<see cref="Ms2.Net.Replay.StunState.BuffMayEnter"/>; the riding holder test is a
    /// PC's only, :795-797). False for no npc of the id.</summary>
    public bool BuffStunMayEnter(int id) =>
        inst.TryGetValue(id, out var i) && Ms2.Net.Replay.StunState.BuffMayEnter(i.HpCur, i.State, false);

    /// <summary>
    /// StateSkill::PlayCastStartEffect (@0x1417ea750, stateskill.cpp:1820-1829) on an npc: a motion with a sequence goes to
    /// PCBase::FUN_141673ce0, which replaces the record list (m_unk_8e8) unless it holds the uid and motion already, and a new
    /// record enters StateSkill (0x10). False for a dead npc, a motion without a sequence or the record already there.
    /// <paramref name="anim"/> is the sequence as played on the body by <see cref="PlayCastSequence"/> just before (null when the
    /// body lacks it); <paramref name="last"/> is whether the motion is the level's last (<see cref="Process"/> ends the state
    /// on it).
    /// StateSkill's entry (stateskill.cpp:446-447) faces a non-player owner at once to the record rotation
    /// <paramref name="rotZ"/> (the cast packet's rotation z, degrees): SetTargetYaw then vfunc_21, the same snap a rotating
    /// sync block takes (<see cref="Move"/>), so the npc does not turn toward it at its rotationSpeed (<see cref="Turn"/>)
    /// during the wind-up. Null leaves the facing as it is (checks that drive the state without a record rotation).
    /// A rotation of exactly zero snaps to the current target yaw (the latest sync block's) instead: some servers leave the npc
    /// cast rotation unset. In the retail recordings (bosses included) a zero cast whose previous sync yaw was more than 1 degree
    /// off 0 is 1 of 10748 npc casts (KMS2) and 24 of 65562 (GMS2), as NpcCastRotationCensusTests asserts, so a zero there means
    /// "unset", not a turn to yaw 0.
    /// <paramref name="battle"/> is the skill's stateAttr battle (SkillData m_bBattle, <see cref="Ms2.Formats.World.SkillTable.Battle"/>):
    /// the entry sets the npc's battle emotion (<see cref="SetEmotion"/>).
    /// </summary>
    public bool BeginCast(int id, long castUid, int motionIndex, bool last, Ms2.Formats.World.SkillMotion motion, string anim,
        float? rotZ = null, bool chargingSkill = false, bool battle = false)
    {
        FlushMoves(id);   // the blocks sent before this play first
        if (!inst.TryGetValue(id, out var i) || i.Dead || motion == null || string.IsNullOrEmpty(motion.SequenceName)) return false;
        if (HasCast(i, castUid, motionIndex)) return false;
        i.Cast = motion; i.CastUid = castUid; i.CastMotion = motionIndex; i.CastSeq = anim != null ? i.Sequence : -1; i.CastLast = last; i.CastEnded = -1;
        i.State = 0x10;
        if (battle) SetEmotion(id, i, true);   // StateSkill::vfunc_4 (stateskill.cpp:431-432): the skill's stateAttr battle
        // the motion's repeats and the cast sequence's loop keys from where it plays now
        // and its text keys through TextKeyEvent for the motion's tag, loop and loop keep effects and its attacks (CastKeySink)
        Wake(i);
        if (i.CastSeq >= 0 && i.Model.LoopKeys.TryGetValue(i.CastSeq, out var keys))
            i.CastLoop.Begin(motion.LoopCount, chargingSkill, Now, (float)i.Player.CurrentAnimationPosition, (float)i.Player.SpeedScale,
                keys.Start, keys.End, i.Model.Keys.GetValueOrDefault(i.CastSeq),
                i.Model.Ends.TryGetValue(i.CastSeq, out var seqEnd) ? seqEnd.Duration : double.PositiveInfinity, motion.TagEffects,
                motion.AttackPoints, CastKeySink, id);
        else i.CastLoop.Begin(motion.LoopCount, chargingSkill);
        if (rotZ is float r)
        {
            float yaw = r == 0f ? i.TargetYaw : r;
            i.TargetYaw = yaw;
            SetYaw(i, yaw);
        }
        return true;
    }

    /// <summary>
    /// CSceneStateGame::OnSkillCancel (@0x141718680, scenestategame.cpp:3409-3420) on an npc: its cast record of
    /// <paramref name="castUid"/> in StateSkill (0x10) leaves the state through vfunc_7(1) (stateskill.cpp:576-592) for
    /// StateIdleNPC, which plays nothing (the next sync block's sequence plays): no force zone, no further loop rounds or keys
    /// (the record's effects end with the state, RemoteLayer.EndNpcSkill). False when the npc is not in the state or its record
    /// has another uid.
    /// </summary>
    public bool CancelCast(int id, long castUid)
    {
        FlushMoves(id);   // the blocks sent before this play first
        if (!inst.TryGetValue(id, out var i) || i.State != 0x10 || i.Cast == null || i.CastUid != castUid) return false;
        i.CastEnded = Now;   // no CastLoopStep round from here
        i.CastLoop.Loop.Reset();
        i.State = 1;
        return true;
    }

    /// <summary>
    /// The npcs WorldService::FUN_141bc8420 takes as force zones (worldservice_1.cpp:5535-5570, the state test at :5542): in
    /// StateSkill (0x10) with a cast record whose motion has a push cylinder, centred at the npc's position (client axes, z
    /// up). Fills <paramref name="into"/> after clearing it.
    /// </summary>
    public void ForceSources(List<Ms2.Formats.World.ForceZone.Source> into)
    {
        into.Clear();
        foreach (var i in inst.Values)
        {
            if (i.State != 0x10 || i.Cast?.PushCylinder is not { } cyl || i.Root == null) continue;
            if (cyl.VelH == 0f && cyl.VelV == 0f) continue;   // a motion without a push cylinder: ForceZone skips it anyway
            var g = i.Root.GlobalPosition;
            into.Add(new Ms2.Formats.World.ForceZone.Source(new System.Numerics.Vector3(g.X, -g.Z, g.Y), cyl));
        }
    }

    /// <summary>The effects an npc's cast sequence's text keys start and stop (<see cref="Ms2.Ui.Skills.NpcCastLoop.IKeys"/>),
    /// handed each cast at its entry (<see cref="BeginCast"/>); null plays none.</summary>
    public Ms2.Ui.Skills.NpcCastLoop.IKeys CastKeySink { get; init; }

    /// <summary>
    /// StateSkill's "loopstart" and "loopend" text keys on the cast sequence (<see cref="Ms2.Ui.Skills.NpcCastLoop"/>): a loopend
    /// with a repeat left takes the sequence back to loopstart plus the charge tick, at the cast's speed, and the times its end
    /// is read from (<see cref="Inst.PlayEnds"/>, <see cref="Inst.SeqEnd"/>) follow. Nothing once the sequence is over or another
    /// sequence took the body. Every other key the sequence passes goes through the cast's TextKeyEvent too (its effects to
    /// <see cref="CastKeySink"/>).
    /// </summary>
    void CastLoopStep(Inst i)
    {
        if (i.CastEnded >= 0 || i.CastSeq < 0 || i.Sequence != i.CastSeq) return;
        // a next round reads GetMotionSpeedScale again (stateskill.cpp:902): the attack speed may have changed since the entry
        float rate = i.Cast != null ? Ms2.Net.Replay.AttackSpeedRate.NpcMotion(i.AttackSpeed, i.Cast.SequenceSpeed, i.Cast.MoveType) : 0f;
        float to = i.CastLoop.Step(Now, (uint)(long)(Now * 1000.0), rate);
        if (to < 0f) return;
        float speed = i.CastLoop.Speed;   // m_fSpeed
        i.CastSpeed = speed;
        Wake(i);
        var key = SeqName(i.Sequence).Key;
        if (!OnAnimation(i.Player, key)) i.Player.Play(key, 0);
        i.Player.Seek(to, true);
        i.Player.SpeedScale = speed;
        SyncBaked(i, 0f);
        i.PlayedAt = Now; i.PlaySpeed = speed;
        i.PlayEnds = Now + Math.Max(i.Player.CurrentAnimationLength - to, 0) / speed;
        i.SeqEnd = i.Model.Ends.TryGetValue(i.CastSeq, out var end)
            ? Ms2.Net.Replay.SequenceEndClock.Start(Now - to / speed, end.EndKey, end.Duration, end.Loops, speed)
            : Ms2.Net.Replay.SequenceEndClock.None;
    }

    /// <summary>
    /// StateSkill's own end for an npc (not the own pc, no rider), FUN_1417ee120 (stateskill.cpp:2885-2992):
    /// - it returns while the cast's sequence plays (!m_b48, :2889-2893); EndOfSequence (:1054-1070) sets m_b48 and keeps the
    ///   sequence's event time in m_fStartTime. Here the sequence is over when the time its Play kept has passed or another
    ///   sequence took the body, and the time kept is the layer's at the first frame that sees it, not the animation's event
    ///   time: the two are taken as one clock (inferred);
    /// - the record's motions over (CSkillRecord::FUN_141759e40, skillrecord.cpp:315) go to StateIdle through vfunc_59(1)
    ///   (:2951-2958) when the record's motion (GetMotionData) has doesPlayIdleOnSkillEnd set, its default
    ///   (skillleveldata.cpp:1017, :1203); a motion that clears it keeps the state, its last frame held;
    /// - otherwise, 5 s after m_fStartTime (:2990), FUN_1417f0070 goes to StateIdle.
    /// A cast whose sequence did not play here (a placeholder body without a model, or a model without the sequence) counts as
    /// over at its start, so those two rules end it. The client has no such case for a placeholder, and for a model without
    /// the sequence it waits for EndOfSequence; a bound of the port, so a push cylinder does not act without end.
    /// A repeat left (the motion's loopCount, 0x14 more for a charging skill; <see cref="CastLoopStep"/>) holds the sequence's end:
    /// a motion whose sequence lacks the loop keys never uses them, and the state holds until another state's entry, as the
    /// client's does.
    /// FUN_1417f0070's way back to StateHold (0x20) needs a record attached to an actor (m_nB0), which only the own pc's hold
    /// attack makes (StateHold::FUN_1417cce10, StateSkill::FUN_1417f0230); an npc's record has none, so it never applies here.
    /// </summary>
    void SkillEnd(Inst i)
    {
        if (i.CastEnded < 0)
        {
            if (i.CastSeq >= 0 && i.Sequence == i.CastSeq && Now < i.PlayEnds) return;
            if (!i.CastLoop.EndOfSequence()) return;   // EndOfSequence returns while a repeat is left (:1056-1060)
            i.CastEnded = Now;
        }
        if (i.CastLast && i.Cast.DoesPlayIdleOnSkillEnd || Now > i.CastEnded + 5.0) i.State = 1;
    }

    /// <summary>
    /// StateHitNPC::vfunc_3 (@0x1417cb4c0, statehit.cpp:281-298) after the height, and its EndOfSequence (@0x1417cb5d0, :300-312)
    /// when the playing sequence throws its "end" key this frame (<see cref="Inst.SeqEnd"/>): at the end time the npc goes to the
    /// idle state (vfunc_59(1)), or with down set plays Damg_C at 1 (a plain play, which goes on when it plays already), whose own
    /// end then goes to idle. A body without Damg_C stays in the state, as the client's does, until a block enters another.
    /// </summary>
    void HitStep(Inst i, float dt)
    {
        var step = i.Hit.Update(Now);
        if (step == Ms2.Net.Replay.NpcHitState.Step.Idle) { HitLeft(i); return; }
        int up = i.Model != null ? GetUpId(i.Model) : -1;
        if (step == Ms2.Net.Replay.NpcHitState.Step.GetUp && up >= 0 && up != i.Sequence) Play(i, up, 1f);
        if (!i.SeqEnd.Thrown(Now - dt, Now)) return;
        bool getUp = up >= 0 && i.Sequence == up;
        if (i.Hit.OnSequenceEnd(getUp)) HitLeft(i);
    }

    /// <summary>The hit state's vfunc_59(1): StateIdleNPC.</summary>
    void HitLeft(Inst i)
    {
        i.State = 1;
        if (LiveSession.LiveCheck) GD.Print($"live: npc {i.Talk?.ObjectId} hit state over at {Now:0.000}, height {i.Root.Position.Y:0.0}");
    }

    /// <summary>
    /// The npcs in the field whose row pulls the own player's camera back while the player is near them (checkCameraDistance and
    /// extraCameraDistance, worldservice_1.cpp:9690-9780). The client walks its npc proxies, which come and go with the npcs
    /// and hold no pets (FUN_1416c2090): a dead npc still counts until it is removed.
    /// </summary>
    public readonly CameraExtraSources CameraSources = new();

    /// <summary>Where the busiest npc is (the one that has had the most sync blocks), for a camera that follows the action.</summary>
    public Godot.Vector3? ActivePosition() => inst.Count == 0 ? null : inst.Values.MaxBy(i => i.Moves).Root.Position;

    /// <summary>A boss npc's RemoveCombatBgmTracker by its entity id (its death, removal or replacement); nothing for another
    /// npc. The shimmer pass's boss goes by the object id, so not while a new npc holds the id.</summary>
    void BossGone(int id, Inst i)
    {
        if (i.BossRow == null) return;
        BossTrackerRemove(i.EntityId);
        if (!(inst.TryGetValue(id, out var now) && now != i)) ShimmerPass.BossGone(id);
    }

    /// <summary>WorldService's boss music tracker (AddCombatBgmTracker @0x141bc7ec0, RemoveCombatBgmTracker @0x141bc7f10,
    /// worldservice_1.cpp:4899-4918; CNpc::vfunc_53's distance, :2354-2359), keyed by the body's entity id
    /// (<see cref="Inst.EntityId"/>). The field's music by default; a check sets its own.</summary>
    public Action<ulong> BossTrackerAdd = id => FieldAudio.Instance?.BossAdded(id);
    public Action<ulong> BossTrackerRemove = id => FieldAudio.Instance?.BossRemoved(id);
    public Action BossTrackerTick = () => FieldAudio.Instance?.BossTick();
    public Action<ulong, float, float, float> BossTrackerDistance = (id, d, start, end) => FieldAudio.Instance?.BossDistance(id, d, start, end);

    /// <summary>The pet's owner pc: whether it is dead and whether its revival is blocked (PC::IsDead, PC::IsRevivalBlocked,
    /// pc.cpp:2009), by the owner's object id. Only the local pc's are known: another owner reads as not dead.</summary>
    public Func<int, (bool Dead, bool Blocked)> PetOwnerState = _ => (false, false);
    /// <summary>Sends the Revival mode 3 packet for a pet object id (<see cref="Ms2.Net.Packets.PetRevivalRequest"/>).</summary>
    public Action<int> PetReviveSend = _ => { };
    /// <summary>
    /// A pet's frame in StateSummonItemPick (0x32): StateSummonItemPick::vfunc_3 (statesummon.cpp:893-912) asks for a drop; the callee
    /// tests that the pet is the local player's. Called with the pet's object id and its owner's.
    /// </summary>
    public Action<int, int> PetItemPickFrame = (_, _) => { };

    /// <summary>
    /// A pet in StateSummonRevive (0x30), once a frame: the state's enter and exit around its timer (vfunc_4, vfunc_5), its update
    /// (vfunc_3 @0x1417f95c0, statesummon.cpp:800-815: <see cref="Ms2.Net.Replay.PetReviveState.Update"/>, then the send) and its
    /// animation (vfunc_9 @0x1417f9700, :828-845): "Tired_A" while the owner is dead with the revival blocked, else the IDLE action
    /// (PlayAnimationById(0): vfunc_123(0), one of the action's names drawn) unless one of the IDLE action's sequences plays
    /// (FUN_14166de90(0, the playing sequence), pcbase.cpp:3515-3534). Both play at FUN_1416713c0 (1 for an npc) without a restart.
    /// The pet's own tomb hit puts it out of the state (<see cref="PetTombHit"/>).
    /// </summary>
    void PetReviveStep(Inst i, long nowMs)
    {
        bool in0x30 = i.State == Ms2.Net.Replay.PetReviveState.StateId && !i.Dead;
        if (!i.Revive.Sync(in0x30, nowMs)) return;
        var (dead, blocked) = PetOwnerState(i.PetOwner);
        if (i.Revive.Update(nowMs, dead, blocked)) PetReviveSend(i.Talk.ObjectId);
        if (i.Model == null || i.Placeholder) return;
        if (dead && blocked)
        {
            if (i.ReviveTiredSeq == -2) i.ReviveTiredSeq = i.Model.Kfm.ByName("Tired_A")?.Id ?? -1;
            if (i.ReviveTiredSeq >= 0 && i.Sequence != i.ReviveTiredSeq) Play(i, i.ReviveTiredSeq);
            return;
        }
        i.ReviveIdleSeqs ??= IdleSequences(i);
        if (i.ReviveIdleSeqs.Length == 0 || Array.IndexOf(i.ReviveIdleSeqs, i.Sequence) >= 0) return;
        string idle = ActionName(0);
        if (idle.Length > 0) PlayNamed(i, idle, 1f, false);
    }

    /// <summary>The body's sequence ids of the IDLE action's names (FUN_14166de90's key 0 list: the names the body has).</summary>
    int[] IdleSequences(Inst i) => ActionSequences(i, 0);

    /// <summary>The body's sequence ids of the action's names (FUN_14166de90's list of the action: the names the body has).</summary>
    int[] ActionSequences(Inst i, int action)
    {
        if (Movement.ActionAnims.TypeName(action) is not { } type || !Actions().TryGetValue(type, out var names)) return Array.Empty<int>();
        var ids = new List<int>(names.Length);
        foreach (var n in names)
            if (i.Model.Kfm.ByName(n) is { } seq) ids.Add(seq.Id);
        return ids.ToArray();
    }

    /// <summary>
    /// CPetManager::OnPetLevelUp's effect (@0x140c8a940, petmanager.cpp:985-996): when the owner's summoned pet item
    /// (FUN_1416769f0) is <paramref name="uid"/>, its pet (GetPlayerPet) gets <paramref name="effect"/> by InsertEffect with the
    /// pet's object kind. The owner's summoned uid is the pet's FieldAddPet item uid here (SetMaidUid, the same item). False
    /// when the owner has no pet or another one.
    /// </summary>
    public bool PetLevelUpEffect(int ownerObjectId, long uid, string effect)
    {
        if (ownerObjectId == 0 || string.IsNullOrEmpty(effect)) return false;
        foreach (var i in inst.Values)
        {
            if (!i.Pet || i.PetOwner != ownerObjectId) continue;
            if (i.PetAdd == null || i.PetAdd.PetUid != uid) return false;
            var actor = EffectActor(i);
            if (actor == null) return false;
            EffectPlayed?.Invoke(i.NpcId, effect);
            InsertOn(effect, actor, CasterKind(i));
            return true;
        }
        return false;
    }

    /// <summary>StateIdlePet sub 0x10's action (stateidle.cpp:963, vfunc_123(0x43)): "SKILL" in pcactiondata.</summary>
    const int PetSkillAction = 0x43;
    /// <summary>The own pet's SKILL sequences <see cref="PetSkillSub"/> started, for the checks.</summary>
    public int PetSkillReactions { get; private set; }

    /// <summary>
    /// OnTombstone's pet part (@0x1417215a0, scenestategame.cpp:9655-9659): a Tombstone packet with the pet flag puts the pc's pet
    /// (PC::FUN_141676a10) in state 1 with sub 0x11 (vfunc_59(1, 0, 0x11, 0)), which leaves StateSummonRevive (its vfunc_5 resets
    /// the timer): only a new 0x30 sync block enters it again and sends again (<see cref="PetReviveStep"/>). Returns the pet's object
    /// id (0: the pc has no pet here), for the pet's tomb sound (<see cref="Ms2.Ui.Items.PetActor.TombSoundPlays"/>).
    /// The idle sub 0x11 plays <see cref="Ms2.Ui.Items.PetActor.ReviveSequence"/> once (StateIdlePet::vfunc_9 case 0x11,
    /// stateidle.cpp:865-867, without a restart); the sequence's end queues Idle_A (<see cref="Play"/>). Its voice is the pet
    /// voice 0x60 (StateIdlePet::PlayReviveAnimation @0x1417d03b0, stateidle.cpp:971-980: PlayPetVoice, once per sub-state).
    /// Only for the own PC's pet: vfunc_9 (:832-838) returns before its sub-state switch unless CPet::FUN_140b10360
    /// (unit_140b0f4c0_petactor.cpp:436) finds the owner is the own PC, so another PC's pet takes the state but plays and
    /// says nothing (its sub-state stays 1 here: nothing reads it).
    /// </summary>
    public int PetTombHit(int ownerObjectId)
    {
        if (ownerObjectId == 0) return 0;
        bool own = ownerObjectId == SelfObjectId();
        int found = 0;
        foreach (var i in inst.Values)
            if (i.Pet && i.PetOwner == ownerObjectId && !i.Dead)
            {
                i.State = 1;   // leaves StateSummonRevive in the call (Inst.State)
                found = i.Talk.ObjectId;
                if (!own) continue;
                PlayNamed(i, Ms2.Ui.Items.PetActor.ReviveSequence, 1f, false);
                i.PetSub = 0x11;
                PetVoice(i, Ms2.Ui.Items.PetVoice.Revive);
            }
        return found;
    }

    /// <summary>
    /// The pet's FUN_14166cc40(0x10) after OnSkillUse's PetEffectSkill (scenestategame.cpp:3343-3347): PCBase::FUN_14166cc40 (pcbase.cpp:1207-1210)
    /// gives the sub-state to the state the pet is in (CStateManager::FUN_1417db230, State::vfunc_2 sets m_n10, state.cpp:580-583); only
    /// the idle pet acts on it. StateIdlePet::vfunc_9 case 0x10 (stateidle.cpp:862-863) runs FUN_1417d02e0 (@0x1417d02e0, :960-969) each
    /// frame: the SKILL action (0x43, vfunc_123) when the sequence playing is not one of its, and the pet voice 0x5e once
    /// (PlayPetVoice). vfunc_9 (:832-873) runs the switch only when CPet::FUN_140b10360 (unit_140b0f4c0_petactor.cpp:436,
    /// DynamicCast&lt;MyPC&gt; of the owner) finds the owner is the own PC: another PC's pet acts on nothing. False when the
    /// object is no own pet in idle here. The owner dead with revival blocked plays Tired_A instead (:840-844); the own PC
    /// casts no skill then.
    /// </summary>
    public bool PetSkillSub(int petObjectId)
    {
        if (!inst.TryGetValue(petObjectId, out var i) || !i.Pet || i.Dead || i.State != 1) return false;
        if (i.PetOwner == 0 || i.PetOwner != SelfObjectId()) return false;
        i.PetSub = 0x10;
        PetSkillStep(i);
        PetVoice(i, Ms2.Ui.Items.PetVoice.Skill);
        return true;
    }

    /// <summary>FUN_1417d02e0's action: the SKILL action's sequence when the one playing is not of it (no work for a body without one).</summary>
    void PetSkillStep(Inst i)
    {
        if (i.Model == null || i.Placeholder) return;
        i.PetSkillSeqs ??= ActionSequences(i, PetSkillAction);
        if (i.PetSkillSeqs.Length == 0 || Array.IndexOf(i.PetSkillSeqs, i.Sequence) >= 0) return;
        string name = ActionName(PetSkillAction);
        if (name.Length > 0 && PlayNamed(i, name, 1f, false)) PetSkillReactions++;
    }

    /// <summary>
    /// A pet in StateSummonExpire (0x31), once a frame: the entry sets the timer anew (vfunc_4 @0x1417f98c0) and the update
    /// (vfunc_3 @0x1417f9900, statesummon.cpp:862-875) of a pet with its pet row says the tired line (CPet::FUN_140b114e0(0x5b),
    /// <see cref="PetSayLine"/>) at once and then each PetTiredTime (<see cref="Ms2.Net.Replay.PetExpireState.Update"/>).
    /// The state plays no sequence of its own.
    /// </summary>
    void PetExpireStep(Inst i, long nowMs)
    {
        if (!i.Expire.Sync(i.State == Ms2.Net.Replay.PetExpireState.StateId && !i.Dead) || i.PetAdd == null) return;
        if (!i.Expire.Update(nowMs, PetTiredTimeMs())) return;
        int kind = Ms2.Net.Replay.PetExpireState.TiredVoice;
        string text = PetSayLine?.Invoke(i.Talk.ObjectId, kind);
        PetVoiceGiven?.Invoke(kind, i.NpcId, text);
        if (LiveSession.LiveCheck) GD.Print($"live: pet voice 0x{kind:x} pet {i.Talk.ObjectId} npc {i.NpcId}: {(text != null ? "\"" + text + "\"" : "no line")}");
    }

    /// <summary>StateIdlePet::PlayPetVoice(kind) for the pet (<see cref="PetVoiceLine"/>): once per sub-state (m_nVoiced, stateidle.cpp:996-1002).</summary>
    void PetVoice(Inst i, int kind)
    {
        if (i.PetVoiced) return;
        i.PetVoiced = true;
        string text = PetVoiceLine?.Invoke(i.Talk.ObjectId, kind);
        PetVoiceGiven?.Invoke(kind, i.NpcId, text);
        if (LiveSession.LiveCheck) GD.Print($"live: pet voice 0x{kind:x} pet {i.Talk.ObjectId} npc {i.NpcId}: {(text != null ? "\"" + text + "\"" : "no line")}");
    }

    /// <summary>
    /// The idle pet's frame: the sub-state 0x10's action (<see cref="PetSkillStep"/>); at a sequence's end StateIdlePet::EndOfSequence
    /// (@0x1417cfd60, stateidle.cpp:876-901): with no balloon shown m_nVoiced goes back to 0, and the sub-state to 1 when it was set
    /// (<see cref="PetSequenceEnded"/>); the end of the revive sequence (action 0x44) ends the sub-state 0x11.
    /// </summary>
    void PetIdleStep(Inst i, float dt)
    {
        if (i.State != 1 || i.Dead) { i.PetSub = 1; return; }
        if (i.PetSub == 0x10) PetSkillStep(i);
        if (!i.PetVoiced && i.PetSub == 1 || !i.SeqEnd.Thrown(Now - dt, Now)) return;
        int sub = i.PetSub;
        if (i.PetVoiced && PetSequenceEnded(i.Talk.ObjectId)) { i.PetSub = 1; i.PetVoiced = false; }
        if (i.PetSub == 0x11) i.PetSub = 1;
        if (sub != 1 && i.PetSub == 1) PetIdleAgain(i);
    }

    /// <summary>
    /// The sub-state 1's frame after a sub-state ended, StateIdlePet::FUN_1417cfea0 (@0x1417cfea0, stateidle.cpp:931-935): the
    /// IDLE action (vfunc_123(0)) when the sequence playing is not one of its. A clamped Revive_A or SKILL sequence ends
    /// into it, so the idle's own ends keep reaching EndOfSequence (and clear m_nVoiced once the balloon is gone). The own
    /// pet's only: the sub-state leaves 1 for the own pet alone (vfunc_9, :832-838).
    /// </summary>
    void PetIdleAgain(Inst i)
    {
        if (i.Model == null || i.Placeholder) return;
        i.ReviveIdleSeqs ??= IdleSequences(i);
        if (i.ReviveIdleSeqs.Length == 0 || Array.IndexOf(i.ReviveIdleSeqs, i.Sequence) >= 0) return;
        string idle = ActionName(0);
        if (idle.Length > 0) PlayNamed(i, idle, 1f, false);
    }

    public void Process(float dt)
    {
        frame++;
        PrepFrame();
        SpawnCost.Enter(SpawnCost.Part.Pet);
        ArrivedBodies();
        SpawnCost.Leave();
        if (resync.Count > 0) Resync();
        if (pendingBake.Count > 0) MoveToBake();
        Now += dt;
        playout?.Update(Now, dt);
        AnimClock.Tick(dt);
        if (NativePoses.On) NativePoses.View(parent.IsInsideTree() ? parent.GetViewport().GetCamera3D() : null);
        // after the clock's step: a player made here takes its first own step next frame
        if (pendingFree.Count > 0) PlayPendingFree();
        long nowMs = NowMs;
        Vector3? me = null; bool viewerRead = false;
        if (leaving.Count > 0) Leave();
        foreach (var i in inst.Values)
        {
            if (i.Fade != null) FadeStep(i);
            // StateStun left for another state since the last frame (vfunc_5, statestun.cpp:116-120), or a body made or played
            // in the pause: from this frame's start, before its keys are read
            if (i.Stun != null && (i.StunPaused || i.Stun.Paused)) StunHold(i, Now - dt);
            if (i.Baked != null)
            {
                i.Baked.Update(AnimClock.Now);
                if (i.Baked.Live) i.Baked.Place(i.Root.Position, i.ScaleAc * i.BuffRatio);
                // something hung on a bone (an effect, a held node) follows the pose: the bake's, each frame while it is there
                if (i.Baked.Bake.PosesSkeleton || Hung(i)) BakedPlayer.Pose(i.Skel);
            }
            StepNpcKeys(i, nowMs);                            // PCBase::TextKeyEvent (pcbase.cpp:997-1041): effect_ / ani_eff_ / emo_ keys
            i.Face?.Tick(nowMs);                              // PCBase::vfunc_53 (pcbase.cpp:3729): the face first (FUN_14166f940)
            // CNpc::vfunc_53 (:2354-2359): a live boss's distance from the camera point (GameObject m_unk_c4,
            // Ms2.Audio.BossBgmTracker.MusicPoint) against its bossSoundDistance / bossSoundEndDistance, measured from the
            // camera's target (the own player or the watched pc, Field.CameraTarget); without one, the camera's eye.
            if (i.BossRow != null && !i.Dead)
            {
                if (!viewerRead) { me = MusicPoint(); viewerRead = true; }
                if (me is { } at)
                    BossTrackerDistance(i.EntityId, i.Root.GlobalPosition.DistanceTo(at), i.BossRow.BossSoundDistance, i.BossRow.BossSoundEndDistance);
            }
            // the root is written only when the point changes: each write moves the capsule body in the physics server and
            // every model node under it, and a standing npc's point (velocity 0, or a corpse eased onto its block) stays
            if (i.Smooth.Offset != System.Numerics.Vector3.Zero && (i.Pushed || i.Eases || i.Arc.Moving || i.RideOwner != 0))
            {
                i.Root.Position = Base(i);                    // a push, a body, an arc or a ride places the npc itself
                i.Smooth.Clear();
            }
            var pos = Base(i);
            if (i.Lifted != 0f && pos != i.LiftedAt) i.Lifted = 0f;   // moved by something else (a ride, a pull): on its line again
            Godot.Vector3 next;
            if (i.Pushed)                                     // CNpc::vfunc_53 (:2360-2373): no move of its own, the push box places it
            {
                next = i.PushBody.IsValid ? PushStep(i, nowMs, dt) : pos;
                i.Lifted = 0f;
            }
            else if (i.Eases)
            {
                var d = i.Target - pos;
                next = d.Length() > 600 ? i.Target : pos + d * Mathf.Min(1f, dt * 10f);
                i.Lifted = 0f;
            }
            else if (i.Arc.Moving)                            // CNpc::vfunc_53 (:2360-2366): the arc's point and yaw target
            {
                float yaw = i.TargetYaw;
                next = G(i.Arc.Advance(dt, ref yaw));
                i.TargetYaw = yaw;
                i.Lifted = 0f;
            }
            else
            {
                next = pos + i.Velocity * Ms2.Net.Replay.NpcTalkRange.WalkTime(dt, i.HeldForTalk);   // CNpc::vfunc_53 (@0x1410952f0): pos += m_posD40 * time
                if (i.Step is { Active: true } step && i.RideOwner == 0)   // a riding npc is placed at its owner (RideStep)
                {
                    // on the block's line, drawn over it where the line is under the field's ground (NpcStepGround)
                    next.Y -= i.Lifted;
                    float lift = step.Lift(P(next), stepProbe ??= new StepProbe(parent));
                    next.Y += lift;
                    i.Lifted = lift;
                    i.LiftedAt = next;
                }
                else if (i.Lifted != 0f) { next.Y -= i.Lifted; i.Lifted = 0f; }
            }
            // StateHitNPC::FUN_1417cb7b0 (statehit.cpp:330-343): the state sets the height, the lift arc or the entry's
            if (i.State == 0xd && !i.Eases) { next.Y = i.Hit.Height(Now); i.Lifted = 0f; }
            if (i.Smooth.Offset != System.Numerics.Vector3.Zero)
            {
                var drawn = next + G(i.Smooth.Step(dt));
                if (drawn != i.Root.Position) i.Root.Position = drawn;
            }
            else if (next != pos) i.Root.Position = next;
            i.CameraSource?.Move(next.X, next.Z);
            Turn(i, dt);
            if (i.EffectUi != null) PlaceEffectUi(i);
            if (i.State == 0x10) { CastLoopStep(i); SkillEnd(i); }
            else if (i.State == 0xd) HitStep(i, dt);
            else if (i.State == Ms2.Net.Replay.NpcWalkRate.State) WalkStep(i);
            if (i.DeadPassing) DeadStep(i);
            if (i.Pet)
            {
                PetReviveStep(i, nowMs); PetExpireStep(i, nowMs); PetOptionStep(i); PetIdleStep(i, dt);
                if (i.State == Ms2.Net.Replay.NpcStates.PetItemPickState && !i.Dead) PetItemPickFrame(i.Talk.ObjectId, i.PetOwner);
            }
            if (i.Stun != null && i.State == 0x12) StunStep(i, i.Talk.ObjectId, dt);
            if (i.Spawn.Active) SpawnStep(i, dt);
            if (i.Regen.Active) RegenStep(i, dt);
            // the CNpc update's shake (:2419-2424): the drawn point is the npc's own plus the offset, each frame anew
            if (i.Vibrate.Active)
            {
                var off = System.Numerics.Vector3.Zero;
                i.Visual.Position = i.Vibrate.Update(Now, ref off, Rand, Settings.OriginalHitShake) ? i.VisualBase + G(off) : i.VisualBase;
            }
            // the CNpc update's ride (:2425): at the owner's Ride_A node each frame, after the shake
            if (i.RideOwner != 0) RideStep(i);
            // PCBase::vfunc_53 (pcbase.cpp:3733): UpdateBoosts, which writes the scale only when it changed
            // (SetColorScale walks the body at each write: a list gathered before a material swap or free is gathered again)
            if (i.Boost.Count > 0 && (i.Boost.Update(Now) | (i.BoostMaterials != null && i.BoostSwaps != i.BoostWatch.Stamp)) && i.Visual != null)
            {
                if (i.BoostMaterials == null)
                {
                    BoostMaterials.Add(i.BoostWatch, i.Visual);   // the first write of a boost: swaps under the body count from here
                    GatherBoostMaterials(i.Visual, i.BoostMaterials = new List<ShaderMaterial>());
                }
                else if (i.BoostSwaps != i.BoostWatch.Stamp) BoostMaterials.Refresh(i.BoostMaterials, boostLeft, i.Visual, null);
                i.BoostSwaps = i.BoostWatch.Stamp;
                foreach (var m in i.BoostMaterials) m.SetShaderParameter(ShaderParam.ColorBoost, i.Boost.Scale);
            }
        }
        // the world update after the actors' (worldservice_1.cpp:9717-9731): the field's music again once no boss is in range
        BossTrackerTick();
        if (pathTraceOn && LivePathTrace.On) TracePaths();
    }

    static readonly bool pathTraceOn = !string.IsNullOrEmpty(TestHooks.Env(Hook.LIVE_PATH_TRACE));
    /// <summary>MS2_LIVE_PATH_TRACE: every npc as drawn this frame (<see cref="LivePathTrace"/>).</summary>
    void TracePaths()
    {
        LivePathTrace.Frame();
        foreach (var (id, i) in inst)
            if (i.Root != null && GodotObject.IsInstanceValid(i.Root) && !i.Dead) LivePathTrace.Row(2, id, i.Root.GlobalPosition, Mathf.DegToRad(i.Yaw));
    }

    /// <summary>
    /// PCBase::vfunc_97 (@0x141671720, pcbase.cpp:2503-2518), which CNpc does not override: the Run_ speed factor from the buff scale
    /// multiplier <paramref name="buff"/> (m_fScaleA8) against the row's model scale <paramref name="model"/> (m_fScaleAC, set from
    /// m_model.m_fScale when the npc is made). 1 when they are equal; 1.5 below half the model scale, 2 - buff/model up to it,
    /// 1 - (buff - model)/(2 model) up to twice it, 0.5 above.
    /// The buff multiplier is the npc's own (<see cref="SetBuffScale"/>, each frame from AdditionalCliList::GetScaleMultiplier); the
    /// Run_ play reads it (:932, <see cref="Move"/>), the walk state compares it each frame (<see cref="WalkStep"/>), and CNpc::vfunc_115
    /// (:790-806), its other reader, is reached only through a state's vfunc_10 (StateWalkNPC::vfunc_10, statewalk.cpp:466-469), which
    /// State::vfunc_4 does not call for a CNpc (state.cpp:603-608) and nothing else calls for one.
    /// </summary>
    public static float ScaleRate(float buff, float model) => Ms2.Net.Replay.NpcScaleRate.Pc(buff, model);

    /// <summary>
    /// The npc's vfunc_97 at the buff multiplier <paramref name="a8"/>: PCBase's (<see cref="ScaleRate"/>) for an npc, CPet's
    /// (@0x140b0f9d0, unit_140b0f4c0_petactor.cpp:263-284, <see cref="Ms2.Net.Replay.NpcScaleRate.Pet"/>) for a pet, whose base is
    /// its row's model scale and whose current scale is its own unless a scale buff is on.
    /// </summary>
    static float ScaleRateOf(Inst i, float a8) =>
        i.Pet ? Ms2.Net.Replay.NpcScaleRate.Pet(a8, i.ScaleAc, i.RowScale) : Ms2.Net.Replay.NpcScaleRate.Pc(a8, i.ScaleAc);

    /// <summary>
    /// CNpc::TurnTowardTargetYaw (@0x141099170): the yaw turns toward the target at the rate that would close the gap in 0.1 s, capped by the
    /// row's rotationSpeed (an npc without one does not turn), and lands on the target when the step would pass it.
    /// STILL-OPEN: the optimizer's early out (COptimizer FUN_14109a9d0) is taken as off.
    /// </summary>
    static void Turn(Inst i, float dt)
    {
        float cur = i.Yaw;
        float delta = Mathf.Wrap(i.TargetYaw - cur, -180f, 180f);
        if (delta == 0 || i.TurnCap <= 0) return;
        float step = Mathf.Sign(delta) * Mathf.Min(Mathf.Abs(delta) / 0.1f, i.TurnCap) * dt;
        cur = Mathf.Abs(delta) < Mathf.Abs(step) ? i.TargetYaw : cur + step;
        SetYaw(i, Mathf.Wrap(cur, -180f, 180f));
    }

    /// <summary>vfunc_21 with a z rotation: the npc's yaw now (vfunc_20), kept here so that its readers (the hit box, the poses)
    /// make no engine call, and its body's. A placeholder's body does not turn; the one that comes is put at the yaw.</summary>
    static void SetYaw(Inst i, float yaw)
    {
        i.Yaw = yaw;
        if (!i.Placeholder) i.Visual.Rotation = new Godot.Vector3(0, Mathf.DegToRad(yaw), 0);
    }

    /// <summary>Check: each npc's applied position is the recorded one after the same number of blocks.</summary>
    public (int n, int bad) Verify(Dictionary<int, List<List<System.Numerics.Vector3>>> truth, Action<string> log)
    {
        int n = 0, bad = 0;
        foreach (var (id, i) in inst)
        {
            if (!truth.TryGetValue(id, out var lifeList) || i.Life >= lifeList.Count) { bad++; continue; }
            var list = lifeList[i.Life]; n++;
            var expect = Placed(list[Math.Min(i.Moves, list.Count - 1)]);
            if ((expect - i.Target).Length() > 0.01f) { bad++; log($"MISMATCH npc {id}: expected {expect} got {i.Target} after {i.Moves} blocks"); }
        }
        return (n, bad);
    }
}

/// <summary>The kind of a hit record on an npc: a cast's (SkillDamage mode 1, CNpc::vfunc_33), a dot's (mode 3, vfunc_34) or a
/// splash's (modes 5 and 6, vfunc_35).</summary>
public enum NpcHitKind { Cast, Dot, Splash }
