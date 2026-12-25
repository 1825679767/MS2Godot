using Godot;
using Ms2.Net.Replay;
using Ms2Godot.Movement;
using Act = Ms2Godot.Movement.ActionAnims.Act;

namespace Ms2Godot.Net;

/// <summary>
/// Another player's body, driven by its own state machine (<see cref="RemotePcStates"/>) as the client's remote PC is:
/// its controller (GameObjectController::CreateController, the capsule and NxCharacter sweep of the local player,
/// <see cref="NxController"/>) moves and collides, its hit report keeps the touched entity (water, ground material), and its
/// animation's "run*" / "walk*" text keys play steps (PCBase::TextKeyEvent, pcbase.cpp:997-1008) and its "emo_" keys its face
/// (RemotePcFace.cs).
/// The moving platform carry of PCBase::vfunc_68 (pcbase.cpp:1797-1817) runs here as in the local player (<see cref="Ms2.Ui.PlatformCarry"/>): every PCBase rides.
/// The force zones of WorldService::FUN_141bc8420 push it in its move (<see cref="Move"/>), as they push the local player.
/// The world box of PCBase::vfunc_68 (WorldService::FUN_141bd36f0) slides its move back as the local player's (<see cref="WorldBox"/>).
/// A KFM BLEND holds its destination's first frame while the source eases out, as the local player's PlaySequence
/// (<see cref="PlayBlended"/>).
/// A hit's StateHit, lift and push are (RemotePcHit).
/// </summary>
public sealed partial class RemotePc : IRemotePc
{
    /// <summary>The PC's root: the controller body, the visual under it; the name tags and bars hang on it.</summary>
    public readonly CharacterBody3D Body;
    public readonly Node3D Visual;
    public readonly AnimationPlayer Anim;
    public readonly ActionAnims Anims;
    /// <summary>The mount this body is (a Ridee, <see cref="CreateRidee"/>), whose actions and speeds are the riding row's;
    /// null for a PC.</summary>
    public readonly Mount Mount;
    public readonly RemotePcStates States;
    readonly NxController nx;
    readonly GroundMaterialSnapshot ground = new();
    readonly RayQuery rayQ = RayQuery.CastRay();

    /// <summary>Multi-slot dye colour cycles on this remote PC's worn equips (PC::vfunc_53 -> CEquipment::FUN_1411e76c0 -> CEquipModel::FUN_1411ffee0).</summary>
    public EquipApplier.DyeCycleRig DyeCycles;

    /// <summary>The job group (PC::GetJobGroupId) and battle stance (vfunc_65, m_unk_160) PlayEffects reads.</summary>
    public int JobGroup;
    /// <summary>The battle stance (vfunc_65, m_unk_160). A change is PCBase::SetEmotion's (pcbase.cpp:1268-1273): PC::vfunc_66
    /// switches the face's rest face (<see cref="Ms2.Ui.FaceEmotion.SetBattle"/>).</summary>
    public bool BattleStance
    {
        get => battleStance;
        set
        {
            if (battleStance == value) return;
            battleStance = value;
            FaceEmotion?.SetBattle(value, FaceMs);
        }
    }
    bool battleStance;
    /// <summary>In cube mode with the craft's carried model built (IsInCubeMode, HasGuide2): the craft walk, jump and land
    /// sequences.</summary>
    public bool CarriesGuide2 { get; set; }
    /// <summary>The pc's craft state (PC m_nCubeModeFFC and the craft), for IsInCubeMode.</summary>
    public Ms2.Ui.CubeCraftState CubeState;
    public bool InCubeMode => CubeState?.InCubeMode == true;
    /// <summary>PC::GetSwimGem's data for this pc (feature, worn usable gem of type 6, its swim table row): the gem's kf,
    /// null without one (LiveSession.SwimGemOf).</summary>
    public System.Func<string> SwimKfOf;
    public string SwimKf => SwimKfOf?.Invoke();
    /// <summary>A step's or landing's ground effects that passed PlayEffects' tests: action, ground material, feet (Godot)
    /// and facing (radians about up).</summary>
    public Action<string, string, Vector3, float> Effects;
    /// <summary>COptimizer::IsUpdateEnabled for the ground effects (<see cref="PlayEffects"/>); null is on.</summary>
    public Func<bool> OptimizerUpdate;

    // GameObjectController
    float gravity;
    Vector3 kVel;                          // m_kVelocity (Godot axes)
    float airTime; bool fallTimerRunning;  // m_kFallTimer
    bool jumping; float jumpV0, jumpApex, jumpTime, jumpH;
    NxController.Hit nxHit; bool moveShapeHit;
    float groundDistance = float.MaxValue;
    // GameObjectControllerHitReport
    int hitGroup = -1; ulong hitOwner; int hitSub = -1;
    string hitBreakable;                   // that owner's breakable marker (FindMarkerByEntity), null: none
    readonly Ms2.Ui.PlatformCarry carry = new();
    /// <summary>This body's marker carry (PCBase m_unk_ae0 / m_posAE8), which the own pc on its seat copies (FUN_14166ebf0).</summary>
    public Ms2.Ui.PlatformCarry Carry => carry;
    /// <summary>The session's breakable markers, for the platform carry (a PC's and a ridee's: Ridee is a PCBase, ridee.h:39); null: none.</summary>
    public Ms2.Ui.BreakableObjects Platforms;

    /// <summary>WorldService::FindMarkerByName (worldservice_1.cpp:4321-4327) over <see cref="Platforms"/>: the marker's
    /// position (m_ptPos, field axes).</summary>
    public bool FindMarker(string name, out System.Numerics.Vector3 position)
    {
        var m = Platforms?.Find(name);
        position = m != null ? new((float)m.Position.X, (float)m.Position.Y, (float)m.Position.Z) : default;
        return m != null;
    }

    /// <summary>PCBase::FUN_141678290 (pcbase.cpp:3453-3457): a record's marker becomes this body's carry anchor.</summary>
    public void AnchorMarker(string name, System.Numerics.Vector3 position)
    {
        // put on another object than the one last touched: its next move looks for what it stands on, else a standing body
        // skips the move (Move's still frame) and the marker leaves without it
        if (!string.Equals(hitBreakable, name, StringComparison.OrdinalIgnoreCase)) ClearHits();
        carry.Anchor(Platforms?.Find(name)?.Name ?? name, new Ms2.Formats.Model.Vec3(position.X, position.Y, position.Z));
    }

    /// <summary>The viewer's camera gate on the turn toward the target yaw (PCBase::vfunc_68, pcbase.cpp:1864-1869); null:
    /// always turns. Set by the active field (<see cref="Field.RemoteCameraLetsTurn"/>).</summary>
    public static System.Func<RemotePc, bool> CameraTurnGate;
    public bool CameraLetsTurn => CameraTurnGate?.Invoke(this) ?? true;

    /// <summary>The buff list whose fixed Z rotation every rotation of this body takes (PCBase::vfunc_21, pcbase.cpp:930-936:
    /// the PC's own; Ridee::vfunc_21, ridee.cpp:575-584: the rider's); null: none.</summary>
    public Ms2.Ui.Skills.AdditionalBuffList FixedZBuffs;
    // the sequence the states asked for
    int currentAct = -1; string currentName; bool currentSetFirst;

    /// <summary>GameObject m_unk_108 of this PC: the playing sequence's height off the ground (vfunc_43 from AnimationManager's
    /// play, animationmanager.cpp:267-269, <see cref="Ms2.Ui.Skills.SkillHit.HeightFromGround"/>), 0 with none; a ridee's is
    /// its mount's (<see cref="Mount.SequenceLift"/>). Read once per sequence.</summary>
    public float SequenceLift
    {
        get
        {
            if (Mount != null) return Mount.SequenceLift(currentName);
            if (!ReferenceEquals(currentName, liftName))
            {
                liftName = currentName;
                seqLift = currentName != null && Anims != null && Anims.Kf.TryGetValue(currentName, out var kf)
                    ? Ms2.Ui.Skills.SkillHit.HeightFromGround(kf.TextKeys) : 0f;
            }
            return seqLift;
        }
    }
    string liftName;
    float seqLift;
    readonly TextKeyReader textKeys = new();   // the keys of the playing sequence read so far (one pass for every body, TextKeyPass)

    RemotePc(CharacterBody3D body, Node3D visual, AnimationPlayer anim, ActionAnims anims, Mount mount, float gravity, NxController.FaceGrids faces)
    {
        Body = body; Visual = visual; Anim = anim; Anims = anims; Mount = mount; this.gravity = gravity;
        if (mount == null) body.SetMeta(EffectAttach.PcMeta, true);    // a PC owner for the effects on it (a mount is a Ridee)
        if (mount == null) EffectObjectOwners.Register(body, this);     // and of the effect objects its effects make
        var collision = body.GetNode<CollisionShape3D>("Collision");
        nx = new NxController(body, collision, faces) { ShapeHit = NoteHit };
        States = new RemotePcStates(this, (int)body.GetInstanceId(), mount != null);
        States.ShadowVisible = shown => FieldShadows.SetShadowVisible(body, shown);
        States.HideReason = SetHideReason;
        States.BodyShown = SetBodyShown;
        States.BodyIsShown = () => Visual.Visible;
        States.ShadowEnabled = on => FieldShadows.SetShadowEnabled(body, on);
        InitStats();
        WireEffectObjects();
        anim.AnimationFinished += OnAnimationFinished;
        WireHit();
    }

    /// <summary>
    /// A remote PC at <paramref name="feet"/> (Godot axes). PC::vfunc_10 (pc.cpp:804-805): collision group 2 and the 0x399
    /// sweep, the capsule of GameObjectController::CreateController (the local player's, Player.Create); then the pending
    /// StateFall (pcbase.cpp:792, :924). <paramref name="faces"/> is the field's mesh face cache (Field.FaceGrids), shared
    /// with the player's and the other remote PCs' controllers.
    /// </summary>
    public static RemotePc Create(string name, Node3D visual, AnimationPlayer anim, ActionAnims anims, float gravity, Vector3 feet, float rotZ, NxController.FaceGrids faces) =>
        Create(name, visual, anim, anims, null, gravity, feet, rotZ, faces);

    /// <summary>
    /// Another player's mount at <paramref name="feet"/>: Ridee::FUN_1417043a0 (@0x1417043a0) gives it the PC's model size
    /// (25, 105) and Ridee::vfunc_10 (@0x141704750) the PC's collision group 2 and 0x399 sweep, so it is a PC body with the
    /// mount's model. Ridee::vfunc_123 plays idleXMotion / runXMotion for actions 0x1e / 0x1f and the action table's
    /// sequence otherwise; its walk, run and swim speeds are the row's (m_unk_180).
    /// Its run speed is Ridee::GetRunSpeed's (<see cref="RunSpeed"/>); a remote ridee never has the RunX flag, so
    /// GetRideSpeed's runXSpeed is not used. Ridee::vfunc_10 ends with MakeNxBoxController (ridee.cpp:487), so a row with
    /// physic set gives another player's mount the same kinematic box as the own (<see cref="RideBox"/>).
    /// </summary>
    public static RemotePc CreateRidee(string name, Mount mount, float gravity, Vector3 feet, float rotZ, NxController.FaceGrids faces) =>
        Create(name, mount.Visual, mount.Anim, null, mount, gravity, feet, rotZ, faces);

    static RemotePc Create(string name, Node3D visual, AnimationPlayer anim, ActionAnims anims, Mount mount, float gravity, Vector3 feet, float rotZ, NxController.FaceGrids faces)
    {
        var body = new CharacterBody3D { Name = name, CollisionLayer = MoveConfig.PcLayer, CollisionMask = MoveConfig.PcGroups };
        body.AddChild(new CollisionShape3D
        {
            Name = "Collision",
            Shape = new CapsuleShape3D { Radius = MoveConfig.Radius, Height = MoveConfig.Height },
            Position = new Vector3(0, MoveConfig.Height / 2, 0),
        });
        body.AddChild(visual);
        body.Position = feet;
        var pc = new RemotePc(body, visual, anim, anims, mount, gravity, faces) { RotationZ = rotZ };
        pc.States.TargetYaw = rotZ;
        if (mount?.Data?.Physic == true) pc.MakeRideBox();
        return pc;
    }

    /// <summary>Starts the state machine once the body is in the tree (its first move needs the space).</summary>
    public void Spawn() => States.Spawn();

    /// <summary>One drawn frame: PCBase::vfunc_53 (pcbase.cpp:3728-3743): the states, then the push (:3737); then the
    /// frame's text keys.</summary>
    public void Tick(float dt)
    {
        gameTime += dt;
        DyeCycles?.Tick(Time.GetTicksMsec());         // PC::vfunc_53 -> CEquipment::FUN_1411e76c0 -> CEquipModel::FUN_1411ffee0
        TickFace();                                   // the face first (FUN_14166f940, pcbase.cpp:3729)
        // PC::vfunc_53's first call (pc.cpp:4433; Ridee::vfunc_53 ridee.cpp:1148): a platform that rises into the body takes it up
        if (PlatformRiseRay.Step(Platforms, Body, rayQ, MoveConfig.DownRayGroups, hitOwner, hitSub, out var riseCollider, out int riseShape)) SetHitEntity(riseCollider, riseShape);
        ProbeGround();
        TickBlendHold(dt);
        SequencePassTick();
        States.Update(dt);
        if (FishingModels.Active) FishingModels.SyncRod(States.FishingRodId);   // StateFishing::vfunc_3 (:268-273): gem slot 8 override
        DrawOffset();
        flash.Tick(gameTime);                         // UpdateBoosts (pcbase.cpp:3733)
        Push.Tick(dt, this);
        TextKeys();
        PoseRideBox();
    }

    bool offsetShown;

    /// <summary>The states' drawn offset (a corrected step drawn away over a few frames, playout only) on the visual; a
    /// rider's visual sits on the seat instead (TickRide), so it is left alone there.</summary>
    void DrawOffset()
    {
        var off = States.DrawOffset;
        if (off == System.Numerics.Vector3.Zero && !offsetShown) return;
        offsetShown = off != System.Numerics.Vector3.Zero;
        if (States.Ridee == null) Visual.Position = G(off);
    }

    /// <summary>The kinematic box of Ridee::MakeNxBoxController (ridee.cpp:1184-1231) for a row with physic set; null otherwise.</summary>
    public AnimatableBody3D RideBox { get; private set; }

    /// <summary>Ridee::MakeNxBoxController: one box of the row's width, height and depth, which other actors meet; the
    /// ridee's own sweeps pass through it, as they start inside it (<see cref="NxController.IgnoreBody"/>).</summary>
    void MakeRideBox()
    {
        var d = Mount.Data;
        RideBox = new AnimatableBody3D { Name = "RideBox", TopLevel = true, SyncToPhysics = false };
        RideBox.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(d.Width, d.Height, d.Depth) } });
        Body.AddChild(RideBox);
        PoseRideBox();
        nx.IgnoreBody = RideBox.GetRid();
    }

    /// <summary>Ridee::vfunc_53's box pose (ridee.cpp:1166-1180): at the ridee's position with its centre half the row's
    /// height plus 0.2 m up, turned by the ridee's Z rotation. <see cref="Free"/> releases it.</summary>
    void PoseRideBox()
    {
        if (RideBox == null) return;
        RideBox.GlobalTransform = new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(rotZ)),
            (Body.IsInsideTree() ? Body.GlobalPosition : Body.Position) + Vector3.Up * (Mount.Data.Height / 2 + 20f));
    }

    static Vector3 G(System.Numerics.Vector3 p) => new(p.X, p.Z, -p.Y);
    static System.Numerics.Vector3 M(Vector3 g) => new(g.X, -g.Z, g.Y);

    // ---- IRemotePc ---------------------------------------------------------------------------------------------------

    public System.Numerics.Vector3 Position
    {
        get => M(Body.Position);
        set { Body.Position = G(value); }        // vfunc_19 -> FUN_14166d260: SetFeetPosition
    }

    float rotZ;
    public float RotationZ
    {
        get => rotZ;
        set
        {
            if (FixedZBuffs != null) value = FixedZBuffs.FixRotationZ(value);   // vfunc_21: TryGetFixedZRotation
            rotZ = value; Visual.Rotation = new Vector3(0, Mathf.DegToRad(value), 0);
            if (FishingModels.Active) FishingModels.SetYaw(value);
        }
    }

    /// <summary>GameObject::vfunc_21 with all three angles (gameobject.cpp:417-426): the body takes
    /// FromEulerAnglesXYZ(angles / -57.2957764), the MS2 rotation in Godot axes (as the own Player's HoldPlace), and keeps
    /// the z angle as its yaw; the next <see cref="RotationZ"/> turns it upright again. PCBase::vfunc_21's fixed Z rotation
    /// (pcbase.cpp:930-936) replaces z first, x and y kept.</summary>
    public void SetRotation(System.Numerics.Vector3 angles)
    {
        if (FixedZBuffs != null) angles.Z = FixedZBuffs.FixRotationZ(angles.Z);
        if (Ms2Godot.Net.LiveSession.LiveCheck && (angles.X != 0f || angles.Y != 0f))
            GD.Print($"remote pc turn: x {angles.X:0.0} y {angles.Y:0.0} z {angles.Z:0.0}");
        rotZ = angles.Z;
        if (FishingModels.Active) FishingModels.SetYaw(angles.Z);
        var (r0, r1, r2) = RemotePcStates.FromEulerXYZ(angles * (1f / -57.2957764f));
        var m = new Basis(new Vector3(r0.X, r1.X, r2.X), new Vector3(r0.Y, r1.Y, r2.Y), new Vector3(r0.Z, r1.Z, r2.Z));
        Visual.Quaternion = (Ms2ToGodot * m * GodotToMs2).Orthonormalized().GetRotationQuaternion();
    }

    static readonly Basis GodotToMs2 = new(new Vector3(1, 0, 0), new Vector3(0, 0, 1), new Vector3(0, -1, 0));   // (x, y, z) -> (x, -z, y)
    static readonly Basis Ms2ToGodot = GodotToMs2.Transposed();

    /// <summary>GameObjectController::IsOnGround (gameobjectcontrollerphysxhelpers.cpp:487-490): the last move touched down
    /// and the controller is neither jumping nor lifted.</summary>
    public bool OnGround => (nxHit & NxController.Hit.Down) != 0 && !jumping && !lift.Active;
    /// <summary>The ridee this PC rides (PCBase::GetRidee), set at the ride on and cleared at the ride off; null for a ridee.</summary>
    public RemotePc Ridee { get; set; }
    /// <summary>The swim exit's water test of FUN_141675ed0 (pcbase.cpp:4328-4345): a mounted PC answers with its ridee's test,
    /// else the PC's own ground hit.</summary>
    public bool OnWater => Ridee is { } r ? r.OnWater : hitGroup == MoveConfig.WaterGroup;
    /// <summary>PCBase::vfunc_99 as the local player has it: the fall timer past the delay (0 is 100 ms), more than 0.3 m above the ground
    /// (the down ray) and not touching down.</summary>
    public bool InAirFor(int ms) => fallTimerRunning && Ms2.Net.Replay.FallDelay.PassedMs(airTime, ms) && groundDistance > MoveConfig.FallMinHeight && !OnGround;
    public bool Jumping => jumping;
    public bool Rising => jumping && jumpTime < jumpApex;
    public float JumpApexTime => jumpApex;
    public int FallTimeMs => (int)(airTime * 1000f);

    /// <summary>GameObjectController::StopJump (@0x141240730): the jump ends, the velocity and fall timer are reset.</summary>
    public void StopJump()
    {
        jumping = false;
        kVel = Vector3.Zero;
        airTime = 0;
        fallTimerRunning = false;
    }

    /// <summary>GameObjectController::StartJump(h): v0 = sqrt(2 * 2h * -g), apex time v0 / -g; m_kVelocity = the direction
    /// times the speed (gameobjectcontrollerphysxhelpers.cpp:315), replaced by StateJump::vfunc_3 before the move.</summary>
    public void StartJump(float height, System.Numerics.Vector3 dir, float speed)
    {
        jumpV0 = Mathf.Sqrt(2f * (2f * height) * -gravity);
        jumpApex = jumpV0 / -gravity;
        jumpTime = 0; jumpH = 0;
        jumping = true;
        kVel = G(dir * speed);
    }

    /// <summary>The jump's and the fall's clocks <paramref name="s"/> seconds earlier, at most at their start.</summary>
    public void RewindAir(float s)
    {
        airTime = MathF.Max(0f, airTime - s);
        if (!jumping) return;
        jumpTime = MathF.Max(0f, jumpTime - s);
        jumpH = jumpV0 * jumpTime + 0.5f * gravity * jumpTime * jumpTime;
    }

    public void SetVelocity(System.Numerics.Vector3 v) => kVel = G(v);

    /// <summary>The field's region skill objects, the force zones WorldService::FUN_141bc8420 reads first; null without them.
    /// Set by the layer each frame, the same for every PC.</summary>
    public Ms2.Formats.World.RegionSkillObjects ForceRegions;
    /// <summary>The npc force zones FUN_141bc8420 reads next (NpcLayer.ForceSources), the layer's one list for every PC.</summary>
    public System.Collections.Generic.IReadOnlyList<Ms2.Formats.World.ForceZone.Source> ForceNpcs;

    /// <summary>FUN_141bc8420 for this PC (pcbase.cpp:1771-1775): the frame's push in Godot axes, zero without a zone or
    /// when it is dead (PCBase::IsDead); <paramref name="lifted"/> is bNoVelocity set by a rising zone.</summary>
    Vector3 ForcePush(float dt, out bool lifted)
    {
        lifted = false;
        if ((ForceRegions == null || ForceRegions.Objects.Count == 0) && (ForceNpcs == null || ForceNpcs.Count == 0)) return Vector3.Zero;
        var g = Body.IsInsideTree() ? Body.GlobalPosition : Body.Position;
        if (!Ms2.Formats.World.ForceZone.Step(M(g), States.Dead, dt, ForceRegions, ForceNpcs, out var f, out lifted)) return Vector3.Zero;
        return G(f);
    }

    /// <summary>
    /// PCBase::vfunc_68 (@0x14166e100, pcbase.cpp:1763-1823): first the force zone's push (FUN_141bc8420, :1771-1775), whose
    /// rising zone sets bNoVelocity; standing still on an entity with no fall time (a state move of zero, the push not
    /// counted) takes no velocity either; else GameObjectController's velocity part (the jump curve, or gravity g t dt + g dt^2 / 2 with the
    /// horizontal velocity only when the fall timer runs and the state's move is zero, the local player's Integrate),
    /// with the horizontal part dropped unless <paramref name="keepDrift"/> (RemotePcStates.KeepsDrift); then the
    /// controller's move without the groups of <paramref name="exclude"/> (nFlags, the skill motion's
    /// ignoreCollisionGroups). <paramref name="skipVelocity"/> is the caller's bNoVelocity (an arc skill motion), which
    /// the zone and the still frame's test (:1778-1780) can only add to. The zone's push joins the move after the velocity
    /// (:1793). PCBase::vfunc_110 for a pushed PC does nothing (pcbase.cpp:2264), so another PC's next UserSync record
    /// corrects the body as it does without a zone (it is not the push control's Pushed).
    /// </summary>
    public void Move(System.Numerics.Vector3 moveMs2, float dt, bool keepDrift, bool skipVelocity, uint exclude)
    {
        var move = G(moveMs2);
        bool zero = move == Vector3.Zero;
        var push = ForcePush(dt, out bool lifted);
        // :1778-1780: no collider change this world update (FUN_141bc9a80) either, the same flag the own player reads
        bool noVelocity = skipVelocity || lifted || OnGround && !fallTimerRunning && !SceneChange.Read() && hitOwner != 0 && zero;
        var disp = move;
        if (!noVelocity)
        {
            var v = Vector3.Zero;
            if (!jumping && lift.Active) v.Y = LiftStep(dt);   // FUN_1412407f0's lift branch: the step only
            else if (jumping)
            {
                jumpTime += dt;
                float h = jumpV0 * jumpTime + 0.5f * gravity * jumpTime * jumpTime;
                v.Y = h - jumpH;
                jumpH = h;
                v.X = kVel.X * dt; v.Z = kVel.Z * dt;
            }
            else
            {
                v.Y = (gravity * airTime + 0.5f * gravity * dt) * dt;
                if (InAirFor(0) && zero) { v.X = kVel.X * dt; v.Z = kVel.Z * dt; }
            }
            if (!keepDrift) { v.X = 0; v.Z = 0; }
            disp += v;
        }
        disp += push;
        // the ride (:1797-1817): the stood-by marker's move joins the frame's move, or an upward one is set at once
        if (carry.Step(Platforms, hitBreakable, out var c))
        {
            var g = new Vector3((float)c.X, (float)c.Z, (float)-c.Y);   // field (x, y, z) to Godot (x, z, -y)
            if (Ms2.Ui.PlatformCarry.SetsAtOnce(c)) Body.GlobalPosition += g;
            else disp += g;
        }
        if (disp != Vector3.Zero) MoveInBox(disp, dt, exclude);
    }

    /// <summary>WorldService's world box (m_boundsMin / m_boundsMax, field axes x, y, z up) every PC's move reads; null:
    /// none (a PC made outside a layer).</summary>
    public Func<(Vector3 Min, Vector3 Max)> WorldBox;

    /// <summary>
    /// PCBase::vfunc_68 (@0x14166e100, pcbase.cpp:1820-1866), as the local player's MoveStep: the controller's move, then the
    /// world box. Feet left outside the box's x or y sides, or above its top, take the frame's move back on those axes
    /// (WorldService::FUN_141bd36f0 @0x141bd36f0, worldservice_1.cpp:7072-7083: no test against the floor; the up/down part
    /// is dropped while the move goes down) with one more controller move. Both moves leave out <paramref name="exclude"/>.
    /// A ridee is a PCBase (ridee.h:39) and slides the same.
    /// </summary>
    void MoveInBox(Vector3 delta, float dt, uint exclude)
    {
        ControllerMove(delta, dt, exclude);
        if (WorldBox == null) return;
        var (min, max) = WorldBox();
        var p = Body.GlobalPosition;                                                // field axes: x, -z, y
        float fx = p.X, fy = -p.Z, fz = p.Y;
        var mask = Vector3.Zero;
        if (fx < min.X || !(fx <= max.X)) mask.X = 1;
        if (fy < min.Y || !(fy <= max.Y)) mask.Z = 1;
        if (!(fz <= max.Z)) mask.Y = 1;
        if (mask.Y != 0 && delta.Y < 0) mask.Y = 0;
        if (mask == Vector3.Zero) return;
        var slide = -delta * mask;
        if (slide != Vector3.Zero) ControllerMove(slide, 0, exclude);
    }

    /// <summary>
    /// GameObjectController::Move (@0x14123ff80, gameobjectcontrollerphysxhelpers.cpp:213-292), as the local player's
    /// ControllerMove: an up-only move or a landing on another controller leaves group 4 out of the next moves; a landing
    /// stops the jump and the fall timer unless that ignore holds; a move with no down part starts the fall timer.
    /// </summary>
    /// <param name="exclude">Move's nExcludeGroups (:220): groups left out of this move only.</param>
    void ControllerMove(Vector3 delta, float dt, uint exclude = 0)
    {
        moveShapeHit = false;
        nxHit = nx.Move(delta, exclude);
        bool other = nx.HitController;
        if (nxHit == NxController.Hit.Up) nx.IgnoreGroups = MoveConfig.ControllerHitIgnore;
        if (nxHit == NxController.Hit.Down && other) nx.IgnoreGroups = MoveConfig.ControllerHitIgnore;
        bool stop = false;
        if ((nxHit & NxController.Hit.Down) != 0)
        {
            bool onController = false;
            if ((nxHit & NxController.Hit.Sides) != 0 && other)
            {
                onController = true;
                if (moveShapeHit) stop = true;
            }
            if (nx.IgnoreGroups != 0 && !other)
            {
                if (nx.Overlaps()) stop = true;
                else nx.IgnoreGroups = 0;
            }
            if (nx.IgnoreGroups == 0 && !onController) stop = true;
        }
        else fallTimerRunning = true;
        if (stop)
        {
            airTime = 0;
            fallTimerRunning = false;
            if (lift.Falling) EndLift();                       // :245-246, 269-270, 281-282: a falling lift ends on landing
            if (jumping && jumpTime > dt) jumping = false;     // StopJump; StateJump::vfunc_3 then lands
        }
        else if (fallTimerRunning) airTime += dt;
    }

    /// <summary>The ground ray of PCBase::vfunc_93 (the local player's ProbeGround): 0 on the ground, else the unlimited
    /// down ray on groups 0x389, FLT_MAX with no hit.</summary>
    void ProbeGround()
    {
        if (OnGround) { groundDistance = 0; return; }
        groundDistance = Ray(Body.GlobalPosition, 0f) is var (p, _, _) ? Body.GlobalPosition.Y - p.Y : float.MaxValue;
    }

    /// <summary>CPhysXHelper::GetGroundDistance(feet, &amp;d, probe) (StateGlide::vfunc_3, stateglide.cpp:173-176): the down ray
    /// on groups 0x389 within <paramref name="probe"/>; the distance, null with no hit.</summary>
    public float? GroundDistanceWithin(float probe) =>
        Ray(Body.GlobalPosition, probe) is var (p, _, _) ? Body.GlobalPosition.Y - p.Y : null;

    /// <summary>The nearest hit straight down from <paramref name="from"/> on groups 0x389 (CPhysXHelper's default down
    /// groups), <paramref name="len"/> 0 = unlimited: its point, collider and shape.</summary>
    (Vector3 pos, ulong colId, int shape)? Ray(Vector3 from, float len) =>
        rayQ.NearestDown(Body.GetWorld3D().DirectSpaceState, from, len, Body.GetRid(), MoveConfig.DownRayGroups) is { } hit
            ? (hit.Position, hit.ColliderId, hit.Shape) : null;

    /// <summary>The nearest hit from <paramref name="from"/> along the unit <paramref name="dir"/> on groups 0x389
    /// (CPhysXHelper::RayCastFromPoint's default groups), <paramref name="len"/> 0 = unlimited.</summary>
    (Vector3 pos, ulong colId, int shape)? Ray(Vector3 from, Vector3 dir, float len)
    {
        var h = rayQ.Nearest(Body.GetWorld3D().DirectSpaceState, from, from + dir * (len > 0 ? len : MoveConfig.UnlimitedRay), Body.GetRid(), MoveConfig.DownRayGroups);
        return h is { } hit ? (hit.Position, hit.ColliderId, hit.Shape) : null;
    }

    /// <summary>
    /// PCBase::FUN_1416725c0 (@0x1416725c0, pcbase.cpp:4006-4033) for the skill controllers: no hit along the direction
    /// nor along its flat part (RayCastFromPoint, groups 0x389), and no ground (GetGroundDistance, a down ray of
    /// 10 + height + 1) under the end point raised by 10, nor under it moved by (0.1, 0.05): the move ends over a ledge.
    /// The flat direction (length cos tilt) is made unit length here with the same distance, as CPhysXHelper::CastRay
    /// normalizes the ray's direction and keeps m_maxDist (physxhelper.cpp:198-207); a vertical move casts no flat ray
    /// (CastRay returns on a zero direction).
    /// The up to 4 casts per moving remote PC per frame allocate nothing on the 4.8 SDK the game builds with: RayQuery.Cast
    /// takes IntersectRayInto into its one shared result (GODOT4_8_OR_GREATER); only the 4.7.2 fallback build gets a
    /// Dictionary per cast, disposed at once.
    /// </summary>
    public bool LedgeAhead(System.Numerics.Vector3 dir, float dist, float height, float up) =>
        LedgeAhead(Body.GlobalPosition, dir, dist, height, up, blocked ??= Blocked);

    System.Func<Vector3, Vector3, float, bool> blocked;
    bool Blocked(Vector3 from, Vector3 dir, float len) => Ray(from, dir, len) != null;

    /// <summary><see cref="LedgeAhead(System.Numerics.Vector3, float, float, float)"/> for any PC's feet (Godot axes):
    /// <paramref name="blocked"/>(from, unit dir, len) is the PC's RayCastFromPoint on groups 0x389 (len &gt; 0). The own
    /// player's skill motion asks it too (Player.LedgeAhead).</summary>
    public static bool LedgeAhead(Vector3 feet, System.Numerics.Vector3 dir, float dist, float height, float up,
        System.Func<Vector3, Vector3, float, bool> blocked)
    {
        float l = dir.Length();
        if (l <= 1e-6f) return false;
        dir /= l;
        if (dist < 0f) { dir = -dir; dist = -dist; }
        var from = feet + Vector3.Up * up;
        var d = G(dir);
        if (blocked(from, d, dist)) return false;
        var flat = new Vector3(d.X, 0f, d.Z);
        float fl = flat.Length();
        if (fl > 1e-6f && blocked(from, flat / fl, dist)) return false;
        var end = from + d * dist + Vector3.Up * 10f;
        float len = 10f + height + 1f;
        if (blocked(end, Vector3.Down, len)) return false;
        end += G(new System.Numerics.Vector3(0.1f, 0.05f, 0f));
        return !blocked(end, Vector3.Down, len);
    }

    /// <summary>onShapeHit (0x140cfade0): a touched shape's entity goes into the report (another controller's touch goes to
    /// onControllerHit and leaves it).</summary>
    void NoteHit(GodotObject collider, int shape)
    {
        if (collider is CharacterBody3D || collider is Node c && c.HasMeta(MoveConfig.ControllerMeta)) return;
        moveShapeHit = true;
        SetHitEntity(collider, shape);
    }

    void SetHitEntity(GodotObject collider, int shape)
    {
        bool owned = ColliderTags.Owner(collider, shape, out ulong id, out int sub);
        if (owned && id == hitOwner && sub == hitSub) return;
        hitOwner = id; hitSub = sub;
        var tag = owned ? ColliderTags.Of(collider, shape) : new ShapeTag(null);
        hitGroup = ColliderTags.EntityGroup(collider, tag);
        hitBreakable = tag.Breakable;
        ground.Entity = tag.Ground;
        ground.EntityKind = hitGroup;
    }

    /// <summary>GameObjectControllerHitReport::FUN_140cfaf30 (gameobjectcontrollerhitreport.cpp:88-92) and
    /// GameObjectController::ClearCollisionFlags: no touched entity and no collision flags until the next move.</summary>
    public void ClearHits()
    {
        hitOwner = 0; hitSub = -1; hitGroup = -1; hitBreakable = null;
        nxHit = default;
    }

    /// <summary>PCBase::vfunc_121's report copy (pcbase.cpp:3364-3366): the ridee's touched entity, when it has one, goes
    /// into the rider's report.</summary>
    public void TakeHitReport(RemotePc ridee)
    {
        if (ridee.hitOwner == 0) return;
        hitOwner = ridee.hitOwner;
        hitSub = ridee.hitSub;
        hitGroup = ridee.hitGroup;
        hitBreakable = ridee.hitBreakable;
        ground.Entity = ridee.ground.Entity;
        ground.EntityKind = ridee.ground.EntityKind;
    }

    /// <summary>PCBase::vfunc_121's field object anchor (pcbase.cpp:3367-3376), after <see cref="TakeHitReport"/>: when the
    /// ridee's touched entity is a field object's marker (FindMarkerByEntity), the rider goes to the marker's top + 10 if
    /// the ridee <paramref name="rideeOnGround"/> and takes the ridee's moving platform anchor. False when it is no marker.</summary>
    public bool TakeMarkerAnchor(RemotePc ridee, bool rideeOnGround)
    {
        var marker = ridee.hitBreakable != null ? ridee.Platforms?.Find(ridee.hitBreakable) : null;
        if (marker == null) return false;
        if (rideeOnGround)
        {
            var p = Body.Position;
            Body.Position = new Vector3(p.X, (float)(marker.Position.Z + marker.Size.Z) + 10f, p.Z);   // field z is Godot y
        }
        carry.Take(ridee.carry);
        return true;
    }

    bool OnOrAboveGround => OnGround || groundDistance < float.MaxValue;

    /// <summary>StateLand::vfunc_4 (stateland.cpp:83-93): RayCastFixedDirection from 30 above the feet, length 50; a hit
    /// entity other than the report's goes into the report; then vfunc_93(true).</summary>
    public void LandRefresh()
    {
        if (Ray(Body.GlobalPosition + Vector3.Up * 30f, 50f) is var (_, colId, shape))
        {
            var col = GodotObject.InstanceFromId(colId);
            if (ColliderTags.Of(col, shape).Ground != null) SetHitEntity(col, shape);
        }
        ground.Refresh(OnOrAboveGround);
    }

    public void RefreshGround() => ground.Refresh(OnOrAboveGround);

    /// <summary>m_str958, the stored ground material.</summary>
    public string GroundMaterial => Ms2.Ui.Items.EquipmentSetName.GroundFor(ground.Material, SetGround, ground.Kind, SetNameShowsEffect, WeaponActionHeld);

    /// <summary>The worn sets' ground attribute (PCBase m_str960), whether the set name shows its effect (IsHasSetName) and
    /// whether a weapon action is held (m_nD80 with m_spWeaponActionD70): what PCBase::FUN_141671480 reads
    /// (<see cref="Ms2.Ui.Items.EquipmentSetName.GroundFor"/>).</summary>
    public string SetGround = "";
    public bool SetNameShowsEffect, WeaponActionHeld;

    /// <summary>
    /// CGroundEffectDataManager::PlayEffects (groundeffectdata.cpp:275-305) for this PC: its tests
    /// (<see cref="GroundEffectGate.Allows"/>; this PC is not MyPC, not flagged by vfunc_23), then the effect files.
    /// COptimizer::IsUpdateEnabled (groundeffectdata.cpp:287) is <see cref="OptimizerUpdate"/> (the field's
    /// <c>Ms2.Ui.Hud.OptimizerUpdate</c>; null is on).
    /// </summary>
    public void PlayEffects(string action)
    {
        string g = GroundMaterial;
        if (!GroundEffectGate.Allows(true, JobGroup, BattleStance, action, g, false, OptimizerUpdate?.Invoke() ?? true, false)) return;
        Effects?.Invoke(action, g, Body.GlobalPosition, Visual.Rotation.Y);
    }

    /// <summary>GameObject::FUN_14123d7a0("stun", 1 / 0) (gameobject.cpp:902-909): the body's animation paused while StateStun
    /// runs sub 0x41, and played on when it leaves it.</summary>
    public void SetStunPaused(bool paused)
    {
        if (paused == StunPausedNow || Anim == null) return;
        StunPausedNow = paused;
        if (paused) { Anim.Pause(); EndBlendHold(); }   // the resume plays on at its own speed
        else Anim.Play();
    }
    public bool StunPausedNow { get; private set; }

    /// <summary>PCBase::FUN_14166e0a0 (pcbase.cpp:1875-1878), m_spAnimMgr-&gt;StopAnimation: the sequence held where it is (the
    /// pose kept); the next play of it starts it from 0 (<see cref="PlayAction"/>).</summary>
    public void StopAnimation()
    {
        if (Anim == null || currentName == null) return;
        Anim.Pause();
        EndBlendHold();                          // held where it is, also a held destination
        stoppedSequence = true;
    }
    bool stoppedSequence;

    /// <summary>GameObjectController::IsCapsuleOverlapping (gameobjectcontrollerphysxhelpers.cpp:538-558): the capsule at
    /// <paramref name="feet"/> against groups 0x389, as the own player's rope and ladder test it.</summary>
    public bool CapsuleOverlapsAt(System.Numerics.Vector3 feet)
    {
        if (!Body.IsInsideTree()) return false;
        var at = Body.GlobalPosition + (G(feet) - Body.Position) + new Vector3(0, 2, 0);
        return nx.OverlapsAt(new Transform3D(Basis.Identity, at), CapsuleOverlapGroups);
    }
    const uint CapsuleOverlapGroups = 0x389;

    public System.Numerics.Vector3? CastDown(System.Numerics.Vector3 from, uint groups)
    {
        if (!Body.IsInsideTree()) return null;
        var at = Body.GlobalPosition + (G(from) - Body.Position);
        var h = rayQ.NearestDown(Body.GetWorld3D().DirectSpaceState, at, 0f, Body.GetRid(), groups);
        return h is { } hit ? M(hit.Position - Body.GlobalPosition + Body.Position) : null;
    }

    public float ClimbSpeedV => MoveConfig.ClimbVelocityV * 100f;
    public float ClimbSpeedH => MoveConfig.ClimbVelocityH * 100f;

    /// <summary>The climb's wall tests on this body's rays and the field's cubes (the own player's grid).</summary>
    ClimbProbe Probe => new(rayQ, Body.GetWorld3D().DirectSpaceState, Body.GetRid(), LiveSession.Instance?.OwnPlayer?.Cubes, OnSurvivalField);
    static bool OnSurvivalField => LiveSession.Instance is { GlobalSurvivalKind: not 0 };
    Vector3 WorldOf(System.Numerics.Vector3 feet) => Body.GlobalPosition + (G(feet) - Body.Position);
    static Vector3 GodotForward(float rotZ)
    {
        float a = Mathf.DegToRad(rotZ);
        return new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a));
    }
    // the Z rotation whose forward is the Godot direction (SetLookDirection, the height left out); a vertical one keeps it
    static float RotZOf(Vector3 dir, float keep) =>
        dir.X * dir.X + dir.Z * dir.Z < 1e-6f ? keep : Mathf.RadToDeg(Mathf.Atan2(dir.X, dir.Z));

    public (System.Numerics.Vector3 Feet, float RotZ)? ClimbWallAhead(System.Numerics.Vector3 feet, float rotZ)
    {
        if (!Body.IsInsideTree()) return null;
        var probe = Probe;
        var w = WorldOf(feet);
        var f = GodotForward(rotZ);
        for (int i = 0; i < ClimbProbe.WallAheadTries; i++)
        {
            if (probe.WallAhead(w, f, rotZ, i) is not var (t, n)) continue;
            if (nx.OverlapsAt(new Transform3D(Basis.Identity, t + new Vector3(0, 2, 0)), CapsuleOverlapGroups)) continue;
            return (M(t - Body.GlobalPosition + Body.Position), RotZOf(-n, rotZ));
        }
        return null;
    }

    public bool ClimbWallInFront(System.Numerics.Vector3 feet, float rotZ) =>
        Body.IsInsideTree() && Probe.WallInFront(WorldOf(feet), GodotForward(rotZ));

    public bool ClimbSideCube(System.Numerics.Vector3 feet, float rotZ, bool left)
    {
        if (!Body.IsInsideTree()) return false;
        var f = GodotForward(rotZ);
        var right = new Vector3(-f.Z, 0, f.X);   // facing x up (MS2 UnitCross with +Z)
        return Probe.SideCube(WorldOf(feet), f, left ? -right : right);
    }

    public bool ClimbableWallAhead(System.Numerics.Vector3 feet, float rotZ) =>
        Body.IsInsideTree() && Probe.HasClimbableWallAhead(WorldOf(feet), GodotForward(rotZ));

    public bool ClimbTopClear(System.Numerics.Vector3 feet, float rotZ) =>
        Body.IsInsideTree() && Probe.TopClear(WorldOf(feet), GodotForward(rotZ));

    public float? ClimbWallFacing(System.Numerics.Vector3 feet, float rotZ) =>
        Body.IsInsideTree() && Probe.WallNormal(WorldOf(feet), GodotForward(rotZ)) is { } n ? RotZOf(-n, rotZ) : null;

    /// <summary>StateClimb::FUN_1417bd6c0's ray (state.cpp:1305-1316): the hit's owner other than the hit report's
    /// (<see cref="SetHitEntity"/>) and its marker among <see cref="Platforms"/>.</summary>
    public bool ClimbMarkerRay(System.Numerics.Vector3 from, bool up, out float velocityZ, out float dist)
    {
        velocityZ = dist = 0f;
        if (Platforms == null || !Body.IsInsideTree()) return false;
        var w = WorldOf(from);
        var to = w + (up ? Vector3.Up : Vector3.Down) * 50f;
        if (rayQ.Nearest(Body.GetWorld3D().DirectSpaceState, w, to, Body.GetRid(), ClimbProbe.GroupsOn(OnSurvivalField)) is not { } h) return false;
        var collider = GodotObject.InstanceFromId(h.ColliderId);
        if (!ColliderTags.Owner(collider, h.Shape, out ulong id, out int sub) || (id == hitOwner && sub == hitSub)) return false;
        var marker = Platforms.Find(ColliderTags.Of(collider, h.Shape).Breakable);
        if (marker == null) return false;
        velocityZ = (float)marker.Velocity.Z;
        dist = w.DistanceTo(h.Position);
        return true;
    }

    public bool IsAction(int action) => currentAct == action && Anim.IsPlaying();
    /// <summary>ActionAnims names an action only once its sequence is in the (shared) library, so no per-call name lookup
    /// on the player (a string to StringName conversion each call).</summary>
    public bool HasAction(int action) => ActionKey(action) != null;

    string ActionKey(int action, bool setNameFirst = false) => Mount == null
        ? (setNameFirst ? Anims?.NameWithSet((Act)action, WeaponPrefix, SetName) : Anims?.Name((Act)action, WeaponPrefix))
        : action switch
    {
        0x1e => Mount.SequenceKey(Mount.Data.IdleXMotion),
        0x1f => Mount.SequenceKey(Mount.Data.RunXMotion),
        _ => Mount.Key(ActionAnims.TypeName(action)),
    };

    /// <summary>The blend into <paramref name="to"/>: NiActorManager's KFM transition from the current sequence (the local
    /// player's PlaySequence), or a mount's 0.15 s (<see cref="Mount.Play"/>).</summary>
    double Blend(string to, out bool holdsDest)
    {
        holdsDest = false;
        if (currentName == null || to == currentName) return 0;
        if (Anims == null) return MountBlend;
        var tr = Anims.Transition(currentName, to) ?? Anims.DefaultTransition;
        holdsDest = tr?.Type == Ms2.Formats.Model.KfmFile.TransitionType.Blend;
        return tr?.Duration ?? 0;
    }
    const double MountBlend = 0.15;

    /// <summary>PC::vfunc_60 (@0x141658a30, pc.cpp:1737-1749): the weapon action's prefix while weapons are held, else the
    /// worn equipment's set name (<see cref="SetName"/>), "" with neither. Every action resolves through it
    /// (CAnimationManager::PlayAnimation, animationmanager.cpp:248-265).</summary>
    public string WeaponPrefix { get; private set; } = "";

    /// <summary>The worn equipment's set name (CEquipment::GetSetName, @0x1411eabd0, equipment.cpp:2074), "" with none.
    /// The fall states read it by themselves (StateFall::vfunc_4, statefall.cpp:93-130; StateFallDamage::vfunc_4,
    /// statefalldamage.cpp:51-70), see <see cref="PlayAction"/>.</summary>
    public string SetName { get; private set; } = "";

    /// <summary>The prefix (vfunc_60's result) or the set name changed (weapons drawn or sheathed, a set put on or taken off):
    /// the running action switches to its prefixed or plain sequence.</summary>
    public void SetWeaponPrefix(string prefix, string setName = "")
    {
        prefix ??= ""; setName ??= "";
        if (prefix == WeaponPrefix && setName == SetName) return;
        WeaponPrefix = prefix; SetName = setName;
        if (currentAct >= 0) PlayAction(currentAct, (float)Anim.SpeedScale, false, currentSetFirst);
    }

#if MS2_TESTHOOKS
    /// <summary>Harness count: the casts this PC played (<see cref="PlaySkill"/>).</summary>
    public int SkillPlays { get; private set; }
#endif

    /// <summary>
    /// A cast's motion sequence outside the action table (RemoteLayer.Casts.cs): the PC enters StateSkill
    /// (<see cref="RemotePcStates.Cast"/>, which first flushes the queued records), then StateSkill::vfunc_4 plays the
    /// sequence at the record's speed. Its end (<see cref="OnAnimationFinished"/>) is StateSkill::EndOfSequence
    /// (<see cref="RemotePcStates.CastSequenceEnded"/>): the last motion (<paramref name="motion"/> + 1 &gt;= <paramref name="motionCount"/>)
    /// leaves the state, an earlier one waits in it; the next state plays its own action with the default transition from the cast.
    /// A riding PC's cast is played on its <see cref="CastBody"/>, the ridee (a mount's kfm sequence key).
    /// </summary>
    public void PlaySkill(string name, float speed, int skillId, bool chargingSkill, System.Numerics.Vector3 pos, float rotZ,
        int holdId = 0, string holdNode = "", int motion = 0, int motionCount = 1, int loopCount = 0,
        IReadOnlyList<string> attackPoints = null, CastMove move = default, IReadOnlyDictionary<string, string> tagEffects = null,
        bool notKeepEffect = false, Ms2.Net.Replay.SkillTagEffects.MotionEffects effects = default, string weaponSequence = "",
        Ms2.Formats.World.SkillMotion castMotion = null, bool immediateActive = false)
    {
        States.Cast(skillId, chargingSkill, pos, rotZ, holdId, holdNode, motion, motionCount, speed, loopCount, attackPoints, move,
            tagEffects, notKeepEffect, effects);
#if MS2_TESTHOOKS
        SkillPlays++;
#endif
        bool again = name == currentName;
        // FUN_1417f0940 (stateskill.cpp:2241-2250) on this body's own StateSkill (a PC's, pc.cpp:682, or a ridee's,
        // ridee.cpp:370): bNoBlend cuts with no crossfade
        double blend = Ms2.Formats.Model.SequenceStart.RemoteCast(currentName, name,
            lastCastSequence.Start(castMotion, castMotion?.SequenceName ?? name, immediateActive));
        Anim.Play(name, blend, speed);
        EndBlendHold();
        playedBlend = (float)blend;
        if (again) Anim.Seek(0, true);           // the same sequence again (a forced re-entry): Play alone would go on
        Anim.SpeedScale = 1f;
        currentAct = -1; currentName = name; castSpeed = speed;
        SequenceBegun();
        FollowEquipment(name, speed, weaponSequence);
        textKeys.Restart();                      // an activated sequence throws its keys from 0 (m_bNeedFirstTextKey)
    }

    // the cast's play speed (SeekCast plays it again at it)
    float castSpeed = 1f;
    // this body's StateSkill m_strSequence (stateskill.cpp:2241, :2249)
    readonly Ms2.Formats.World.CastSequenceMemory lastCastSequence = new();

    public float CastKeyTime(string key) => Mount != null ? Mount.TextKeyTime(currentAct < 0 ? currentName : null, key)
        : Anims?.TextKey(currentAct < 0 ? currentName : null, key) ?? -1f;

    /// <summary>The cast sequence's length (NiSequenceData::GetDuration), -1 without one (<see cref="IRemotePc.CastLength"/>).</summary>
    public float CastLength => currentAct >= 0 || currentName == null ? -1f
        : Mount != null ? (Mount.Length(currentName) is var l && l > 0 ? (float)l : -1f)
        : Anims != null && Anims.Kf.TryGetValue(currentName, out var kf) ? (float)kf.Duration : -1f;

    /// <summary>The body a cast of this PC plays on (<see cref="RemotePcStates.CastOwner"/>): its ridee while it rides, else
    /// itself. <see cref="PlaySkill"/> is called on it, with a sequence key of its own model.</summary>
    public RemotePc CastBody => Ridee != null && States.CastOwner == Ridee.States ? Ridee : this;

    /// <summary>
    /// StateSkill's SetTargetAnimation(seq, m_fSpeed, true) + SetOffset(time): the cast's sequence again (played anew when
    /// it already ended) from <paramref name="time"/>; the forced restart reactivates it, so the next frame throws the keys
    /// from 0 to the new time ("loopstart" again).
    /// </summary>
    public void SeekCast(float time)
    {
        if (currentAct >= 0 || currentName == null) return;
        if (!Anim.IsPlaying() || Anim.CurrentAnimation != currentName) Anim.Play(currentName, 0, castSpeed);
        EndBlendHold();
        Anim.Seek(Math.Max(time, 0f), true);
        textKeys.Restart();                      // the throw of this frame's pass is taken; the next frame throws from 0
        SequenceBegun();
    }

    /// <summary>The playing action's sequence is the one a set-name-first play found and not the action's name under
    /// vfunc_60's prefix (the weapon prefix, else the set name), so FUN_14166de90 does not match its end
    /// (<see cref="RemotePcStates.SequenceEnded"/>). Kept with the action: a sequence played outside the action table
    /// never reaches SequenceEnded.</summary>
    public bool PlayingSetSequence { get; private set; }

    /// <summary><paramref name="setNameFirst"/>: the fall state's name rule, the set name + the action's name before the weapon
    /// prefix (<see cref="ActionAnims.NameWithSet"/>); it is kept with the action for the replay when the prefix changes.</summary>
    public bool PlayAction(int action, float rate, bool restart, bool setNameFirst = false)
    {
        var name = ActionKey(action, setNameFirst);
        if (name == null) return false;
        currentSetFirst = setNameFirst;
        PlayingSetSequence = setNameFirst && name != ActionKey(action);
        bool wasPlaying = Anim.IsPlaying();
        if (name == currentName && !restart && wasPlaying) { Anim.SpeedScale = rate; currentAct = action; return true; }
        bool stopped = stoppedSequence && name == currentName;
        stoppedSequence = false;
        PlayBlended(name, rate);
        if (restart && name == currentName && wasPlaying) Anim.Seek(0, true);   // a forced play of the playing sequence reactivates it from 0 (animationmanager.cpp:274-284)
        else if (stopped) Anim.Seek(0, true);     // a stopped sequence (StopAnimation) plays again from 0, not from where it was held
        Anim.SpeedScale = rate;
        currentAct = action; currentName = name; textKeys.Restart();
        SequenceBegun();
        FollowEquipment(name, rate, "");
        return true;
    }

    readonly EquipFollow equipFollow = new();

    /// <summary>The worn kfm models follow the body's sequence (<see cref="EquipFollow"/>), with <paramref name="weaponSequence"/>
    /// the skill motion's weaponSequenceName in the skill state. A mount body wears no equipment and owns no effect objects
    /// (only a PC body is registered as their owner).</summary>
    void FollowEquipment(string key, float speed, string weaponSequence)
    {
        if (Mount != null) return;
        equipFollow.Follow(Anim, Anims, key, speed, weaponSequence, WeaponPrefix);
        AskedSequence = equipFollow.Asked;
    }

    /// <summary>
    /// A body sequence by name outside the action table (StateHold::vfunc_9's PlayAnimationByName, looping): the default
    /// transition from the current sequence; nothing when it is already playing or the body has none.
    /// </summary>
    public bool PlaySequence(string name, float rate)
    {
        if (!ReferenceEquals(name, seqName)) { seqName = name; seqKey = Anims?.Sequence(name); }
        return PlayKey(seqKey, rate);
    }
    string seqName, seqKey;

    /// <summary>PCBase::PlayAnimation by name through CAnimationManager::PlayAnimation (animationmanager.cpp:248-265): the
    /// weapon prefix in front when the body has that sequence (<see cref="ActionAnims.Played"/>, remembered per prefix and
    /// name), else the name.</summary>
    public bool PlayNamed(string name, float rate) => Mount == null ? PlayKey(Anims?.Played(name, WeaponPrefix), rate) : PlaySequence(name, rate);
    /// <summary>PCBase::FUN_14166f8f0(0, 1) (StateWaitingSelect's idle pose): the face rests.</summary>
    public void RestFace() => FaceEmotion?.ToRest(true, FaceMs);
    /// <summary>FUN_141679170(action, index) played by name (StatePvPWinLose::vfunc_4): the action table's entry through
    /// <see cref="PlayNamed"/>; false past the list's end.</summary>
    public bool PlayActionEntry(int action, int index, float rate)
    {
        string name = Anims?.EntryName((Act)action, index);
        return name != null && PlayNamed(name, rate);
    }
    /// <summary>The body's clock (s), the <see cref="Tick"/> time.</summary>
    public double Clock => gameTime;
    /// <summary>The transition the last started sequence took from the one before (s), 0 with none.</summary>
    public double StartedBlend => startedBlend;
    /// <summary>A BLEND's held destination still waits for the blend's end.</summary>
    public bool BlendHolds => blendHold >= 0;
    /// <summary>The playing sequence's own kf name (NiActorManager's AnimActivated name), null on a mount or before the
    /// first.</summary>
    public string PlayingSequenceName => Mount == null && currentName != null ? Anims?.SequenceName(currentName) : null;
    /// <summary>
    /// CAnimationManager::SetAnimationOffset (animationmanager.cpp:310-319) from StateUseFurniture::vfunc_3's sync
    /// (stateusefurnituredata.cpp:212-229): the playing sequence's time becomes <paramref name="seconds"/>, wrapped for a
    /// looping kf, clamped for a clamped one. Under a BLEND's held destination nothing changes: the blend's end sets the
    /// offset again from its first frame (NiControllerSequence.cpp:398-406, <see cref="TickBlendHold"/>). On a mount the
    /// rider's body is not the sequence played. No allocation beyond the clip's wrapper.
    /// </summary>
    public void SyncSequenceTime(double seconds)
    {
        if (Mount != null || blendHold >= 0 || Anim == null || currentName == null || Anim.CurrentAnimation != currentName) return;
        double len = Anim.CurrentAnimationLength;
        bool loop = len > 0 && Anim.GetAnimation(currentName) is { } a && a.LoopMode != Godot.Animation.LoopModeEnum.None;
        Anim.Seek(Ms2.Ui.UseFurnitureState.SequenceTimeAt(seconds, len, loop), true);
    }
    /// <summary>The sequence playing is the one <see cref="PlayNamed"/> plays for <paramref name="name"/>.</summary>
    public bool IsNamed(string name) => currentName != null && Mount == null && Anims?.Played(name, WeaponPrefix) == currentName;
    /// <summary>FUN_14166de90(action, current): the sequence playing is the action's, or one of its names under the weapon
    /// prefix played by name (<see cref="ActionAnims.IsActionSequence"/>).</summary>
    public bool SequenceOfAction(int action) => currentName != null && (currentAct == action
        || Mount == null && Anims != null && Anims.IsActionSequence((Act)action, currentName, WeaponPrefix));
    /// <summary>The text key's time in the sequence playing (s, unscaled), -1 without one.</summary>
    public float PlayingKeyTime(string key) => Mount != null ? Mount.TextKeyTime(currentName, key) : Anims?.TextKey(currentName, key) ?? -1f;
    /// <summary>PC::GetGender: the user block's gender (0 male, 1 female).</summary>
    public int Gender { get; set; }

    /// <summary>A loaded sequence by its AnimationPlayer key, outside the action table: the default transition from the
    /// current sequence; nothing when it is already playing or the body lacks it.</summary>
    bool PlayKey(string key, float rate)
    {
        if (key == null) return false;      // a key from ActionAnims is a loaded sequence
        if (key == currentName && Anim.IsPlaying()) { Anim.SpeedScale = rate; return true; }
        PlayBlended(key, rate);
        Anim.SpeedScale = rate;
        currentAct = -1; currentName = key; textKeys.Restart();
        SequenceBegun();
        FollowEquipment(key, rate, "");
        return true;
    }

    /// <summary>
    /// StateDead::vfunc_4's body part (statedead.cpp:107-146) for another PC: the revive in place (<paramref name="inPlace"/>)
    /// shows the body (vfunc_23(0)) and plays MODEPVP_DEAD (0x40) entry <paramref name="reviveAnim"/> once (PlayAnimation
    /// with rate 1); the normal death hides the body (vfunc_23(1): the entity's IsVisible cleared) and plays DEAD (0x34,
    /// vfunc_123); both then turn the shadow off (vfunc_31(false)). vfunc_23's tail loop runs through <see cref="BodyShownSet"/>.
    /// </summary>
    public void EnterDead(bool inPlace, int reviveAnim)
    {
        SetBodyShown(inPlace);
        if (inPlace) PlayKey(Anims?.NameAt(Act.ModePvpDead, reviveAnim), 1f);
        else PlayAction((int)Act.Dead, 1f, false);
        FieldShadows.SetShadowEnabled(Body, false);
    }

    /// <summary>StateDead::vfunc_5 (statedead.cpp:177-185): the body shown (vfunc_23(0)) and the shadow on (vfunc_31(true);
    /// the state is still StateDead there, CStateManager::ChangeState statemanager.cpp:301-310, so PC::vfunc_31's state 0x3f
    /// case does not apply).</summary>
    public void LeaveDead()
    {
        SetBodyShown(true);
        FieldShadows.SetShadowEnabled(Body, true);
    }

    /// <summary>PC::vfunc_23(!shown): the character root hidden or shown (StateDead::vfunc_5 shows it, statedead.cpp:181).
    /// GameObject::vfunc_23 (gameobject.cpp:531-544) keeps m_unk_b0 and leaves the model hidden while the optimizer hides it
    /// in mode 0 (<see cref="ApplyOptimal"/>). PCBase::vfunc_23 (pcbase.cpp:1052-1057) passes it on to the ridee.</summary>
    public void SetBodyShown(bool shown)
    {
        bodyShown = shown;
        SetModelShown(shown && !(OptimalHidden && optimalModel));
        BodyShownSet?.Invoke(shown);
        Ridee?.SetBodyShown(shown);
    }

    /// <summary>GameObject::FUN_14123c660, negated: the last vfunc_23 showed the body, whatever the optimizer does to the model.</summary>
    public bool BodyShown => bodyShown;

    /// <summary>The model's shown state as the equipment tags leave it: CEquipment::FUN_1411e8eb0 / FUN_1411e9020
    /// (equipment.cpp:1865-1896) tag the shown items for vfunc_23's hide (s_strDefault, pc.cpp:4637-4639) and for the
    /// optimizer's (DAT_143ae2de8, pc.cpp:2742/2751), and a model with any tag is hidden (CEquipModel::vfunc_17/vfunc_20,
    /// equipmodel.cpp:434-441, :1452-1455). The item effects follow through <see cref="ItemEffectsShown"/>.</summary>
    void SetModelShown(bool visible)
    {
        if (Visual.Visible == visible) return;
        Visual.Visible = visible;
        if (FishingModels.Active) FishingModels.SyncHidden(!visible);
        ItemEffectsShown?.Invoke(visible);
    }

    /// <summary>CEquipModel::vfunc_17 on a tag change (equipmodel.cpp:434-441): a tagged model stops its effects
    /// (FUN_1412034e0, :1232-1239) and an untagged one starts them again (FUN_141202bd0, :1113-1131), then
    /// CEquipItem::FUN_1411dd280 hangs the enchant glow again (equipitem.cpp:499-518). Wired to
    /// <see cref="EquipApplier.SetItemEffectsShown"/>.</summary>
    public System.Action<bool> ItemEffectsShown;

    // GameObject m_unk_b0 (the last vfunc_23, negated) and PC::vfunc_24's mode 0
    bool bodyShown = true, optimalModel;
    /// <summary>GameObject m_unk_40: the "optimalHide" option hides this PC (COptimizer, <see cref="Ms2.Ui.Hud.PlayerOptimizer"/>).</summary>
    public bool OptimalHidden { get; private set; }
    /// <summary>The hide reached the model (<see cref="OptimalHidden"/> in mode 0, COptimizer::FUN_140ddcc90() == 0): what
    /// CFishingGuideObject::vfunc_24 (cubecraft_1.cpp:1125-1160) reads back through the owner's vfunc_25 for its float.</summary>
    public bool OptimalModelHidden => OptimalHidden && optimalModel;

    /// <summary>PC::vfunc_24's end (pc.cpp:2734-2752): m_unk_40 set; only in mode 0 (<paramref name="model"/>) the model
    /// follows: a hidden PC's goes, a shown one's comes back unless the PC hides itself (m_unk_b0); the equipment is tagged
    /// with the optimizer's reason (FUN_1411e8eb0) or untagged (FUN_1411e9020) with it, so its effects stop and start again
    /// (<see cref="SetModelShown"/>). In the other modes neither the model nor the equipment changes. Of a ridee it is
    /// Ridee::vfunc_24 (@0x141705270, ridee.cpp:549-573): its rider's hide, the model the same way.</summary>
    public void ApplyOptimal(bool hidden, bool model)
    {
        OptimalHidden = hidden;
        optimalModel = model;
        if (!model) return;
        SetModelShown(bodyShown && !hidden);
    }

    /// <summary>StateNurturing's m_spTarget: the nurturing cube whose pet the PC is tending, null outside the state.</summary>
    public Ms2.Ui.FunctionCubes.Cube NurturingTarget;
    /// <summary>StateTaxiCall's phases while this player calls a taxi (<see cref="LiveSession.RemoteTaxiCall"/>).</summary>
    public Ms2.Ui.TaxiCallState TaxiCall;
    /// <summary>StateCashCall's phases while this player calls an air taxi or a cash vehicle (<see cref="LiveSession.RemoteCashCall"/>).</summary>
    public Ms2.Ui.CashCallState CashCall;

    /// <summary>The rest of PC::vfunc_23(!shown) (pc.cpp:4640-4653): the tails shown or hidden.</summary>
    public System.Action<bool> BodyShownSet;

    /// <summary>PCBase m_unk_c08, the hide reasons (bit 2: a hideRider mount).</summary>
    int hideReasons;
    public bool IsHidden => hideReasons != 0;
    /// <summary>PCBase::FUN_14166cb00: the hide reason's bit is set.</summary>
    public bool HasHideReason(int reason) => (hideReasons & (1 << reason)) != 0;
    /// <summary>GameObject::FUN_14123c660 as UIHudEntity::Entity::vfunc_8 reads it for the head bar (uihudentity.cpp:200-209):
    /// culled while any hide reason is set; a rider counts as culled only when its ridee is too, which PCBase::vfunc_23 passes
    /// on (pcbase.cpp:1052-1057) and ApplyHideReasons shows again when reason 2 is the only one (:1193-1196).</summary>
    public bool BarCulled => hideReasons != 0 && !(Ridee != null && hideReasons == 1 << HideReasonRide);

    /// <summary>PCBase::AddHideReason (@0x14166ca20) / RemoveHideReason (@0x14166ca80): nothing when the bit already has that
    /// value, else ApplyHideReasons (@0x14166cb30): vfunc_23(1) while any reason is set, vfunc_23(0) when none is, the ridee
    /// with it (<see cref="SetBodyShown"/>) unless reason 2 is the only one (<see cref="HideRidee"/>). The simple shadow
    /// follows: SetShadowVisible(false) while hidden, (true) when shown (pcbase.cpp:1188-1203).</summary>
    public void SetHideReason(int reason, bool on)
    {
        int bit = 1 << reason;
        if (((hideReasons & bit) != 0) == on) return;
        hideReasons = on ? hideReasons | bit : hideReasons & ~bit;
        SetBodyShown(hideReasons == 0);
        FieldShadows.SetShadowVisible(Body, hideReasons == 0);
        HideRidee();
        HideChanged?.Invoke();
    }

    /// <summary>The ridee hidden while its rider has a hide reason other than the hideRider mount's own (ApplyHideReasons,
    /// pcbase.cpp:1193-1196), so a player in a bush or in stealth is not given away by its mount. Two things are not the
    /// original's: it leaves the ridee's simple shadow on the ground, and shows the mount of a player that gets on while it is
    /// hidden already (RemoteLayer's ride on calls this too).</summary>
    public void HideRidee()
    {
        if (Ridee == null) return;
        bool shown = (hideReasons & ~(1 << HideReasonRide)) == 0;
        Ridee.SetBodyShown(shown);
        FieldShadows.SetShadowVisible(Ridee.Body, shown);
    }

    /// <summary>Called when the hide reasons changed (<see cref="IsHidden"/>, <see cref="BarCulled"/>): the HUD entity parts'
    /// hidden test and anchor (uihudentity.cpp:200-209, :223-250).</summary>
    public Action HideChanged;

    /// <summary>The hide reason of a hideRider mount (pcbase.cpp:3331-3333).</summary>
    public const int HideReasonRide = 2;

    // PCBase m_unk_1c0: the stats by kind (0 total, 1 base, 2 current) and id
    readonly long[][] stats = { new long[Ms2.Net.Replay.MoveSpeedRate.StatCount], new long[Ms2.Net.Replay.MoveSpeedRate.StatCount],
        new long[Ms2.Net.Replay.MoveSpeedRate.StatCount] };

    /// <summary>A body whose stat rows have not come jumps the plain height, not 0.</summary>
    void InitStats()
    {
        foreach (var row in stats) row[Ms2.Net.Replay.MoveSpeedRate.JumpHeightStat] = 100;
    }

    /// <summary>PCBase::GetStat: kind 0 total, 1 base, 2 current.</summary>
    public long Stat(int kind, int stat) => (uint)kind < 3 && (uint)stat < (uint)stats[0].Length ? stats[kind][stat] : 0;

    /// <summary>PCBase::SetStat (@0x141670540): the total as given (FUN_1416708a0), the base (FUN_1416705c0) and the current
    /// (SetCurrentStat) held to 0 below and the total above. Each also goes on to the PC's ridee (m_spB10); RemoteLayer
    /// passes it on (<see cref="RemoteLayer"/>'s SetStat).</summary>
    public void SetStat(int kind, int stat, long value)
    {
        if ((uint)kind >= 3 || (uint)stat >= (uint)stats[0].Length) return;
        if (kind != 0)
        {
            if (value < 0) value = 0;
            if (value > stats[0][stat]) value = stats[0][stat];
        }
        stats[kind][stat] = value;
    }

    /// <summary>The held actor's lookup (RemoteLayer: FUN_141bd1200 and FUN_1416757c0 over the field's users and npcs).</summary>
    public Func<int, string, HoldTarget> HoldLookup;
    public HoldTarget FindHoldTarget(int id, string node) => HoldLookup?.Invoke(id, node) ?? default;
    /// <summary>The layer's grabber lookup (RemoteLayer.FindGrabTarget) for StateGrabTarget.</summary>
    public Func<int, string, HoldTarget> GrabLookup;
    public HoldTarget FindGrabTarget(int id, string node) => GrabLookup?.Invoke(id, node) ?? default;

    public float Gait(float speed, float run, float walk, out bool isRun) => ActionAnims.GaitRate(speed, run, walk, ScaleAnimRate, out isRun);

    // a mount's are its row's, in units/s (row * 100; Ridee::FUN_1417043a0's m_unk_180 y / z / w)
    public float WalkSpeed => Mount == null ? MoveConfig.WalkSpeed : Mount.Data.WalkSpeed * 100f;
    /// <summary>A mount's is Ridee::GetRunSpeed @0x1417071d0 (ridee.cpp:1028-1037): the row's run speed times 1 + the rider's
    /// GetAbilityRate(0xae) (<see cref="RiderAbilityRate"/>), with FUN_1411f0e30's rounding.</summary>
    public float RunSpeed => Mount == null ? MoveConfig.RunSpeed
        : (float)((double)Mount.Data.RunSpeed * (double)(1.0f + (RiderAbilityRate?.Invoke(Player.RunXSameSpeedAbility) ?? 0f)) + 0.000001) * 100f;
    public float SwimSpeed => Mount == null ? MoveConfig.SwimSpeed : Mount.Data.SwimSpeed * 100f;
    /// <summary>Client::Constants SwimDashSpeed (table/constants.xml), StateSwimDash's speed (stateswimdash.cpp:124).</summary>
    public float SwimDashSpeed => MoveConfig.SwimDashSpeed * 100f;
    /// <summary>The row's run speed with no ability rate (m_unk_180.m_z, ridee.cpp:431), StateSwim sub 0x84's.</summary>
    public float RowRunSpeed => Mount == null ? MoveConfig.RunSpeed : Mount.Data.RunSpeed * 100f;
    /// <summary>Ridee::GetRideSpeed @0x1417070a0 (ridee.cpp:1014-1025): the row's runXSpeed times 1 + the rider's
    /// GetAbilityRate, of special ability 0xae when the row's runSpeed is nearly its runXSpeed (IsNearlyEqual, 1e-6), else of
    /// 0xa5, with FUN_1411f0e30's rounding (<see cref="RunSpeed"/>'s); a PC's is its run speed.</summary>
    public float RunXSpeed
    {
        get
        {
            if (Mount == null) return MoveConfig.RunSpeed;
            var d = Mount.Data;
            int type = MathF.Abs(d.RunSpeed - d.RunXSpeed) < 1e-6f ? Player.RunXSameSpeedAbility : Player.RunXSpeedAbility;
            return (float)((double)d.RunXSpeed * (double)(1.0f + (RiderAbilityRate?.Invoke(type) ?? 0f)) + 0.000001) * 100f;
        }
    }
    /// <summary>Ridee::FUN_1417075e0 (ridee.cpp:1091-1103): a riding type 1 or 2, or the rider's enabled buff of
    /// eventBuffType 3 (<see cref="RiderEventBuff"/>, which a global survival field does not count); false for a PC.</summary>
    public bool WaterRunner => Mount != null && (Mount.Data.Type is 1 or 2 || RiderEventBuff?.Invoke(3) == true);
    /// <summary>A ridee's rider's CEquipment::GetAbilityRate of a special ability; null reads 0.</summary>
    public Func<int, float> RiderAbilityRate;
    /// <summary>A ridee's rider's HasEnabledWithEventBuffType; null reads false.</summary>
    public Func<int, bool> RiderEventBuff;
    /// <summary>PCBase::vfunc_96: a ridee's CalcRmsiR of its current mount speed, a PC's CalcMsiR of its current movement
    /// speed (<see cref="Ms2.Net.Replay.MoveSpeedRate"/>).</summary>
    public float MoveSpeedRate => Mount != null
        ? Ms2.Net.Replay.MoveSpeedRate.Ridee(stats[2][Ms2.Net.Replay.MoveSpeedRate.MountSpeedStat])
        : Ms2.Net.Replay.MoveSpeedRate.Pc(stats[2][Ms2.Net.Replay.MoveSpeedRate.MovementSpeedStat]);
    /// <summary>The buff list's scale multiplier (m_fScaleA8, set from AdditionalCliList::GetScaleMultiplier each frame); a PC's m_fScaleAC is 1.</summary>
    public float ScaleA8 = 1f;
    /// <summary>GetScale / GetScaleAC: the ratio easing to <see cref="ScaleA8"/> (PC::vfunc_52, pc.cpp:1121), a PC's GetScale.</summary>
    public float BuffRatio = 1f;
    /// <summary>PCBase::vfunc_97 (pcbase.cpp:2504-2519): the Run_ rate from the scale target over the model scale.</summary>
    public float ScaleAnimRate => Ms2.Net.Replay.RemotePcStates.ScaleRate(ScaleA8, 1f);
    public float AnimSpeed { get; set; } = 1f;
    /// <summary>The scene gravity (units/s^2) its controller reads (GameObjectController::GetGravity(false)); a field property
    /// of kind 1 sets it for every controller of the field.</summary>
    public float Gravity { get => gravity; set => gravity = value; }
    /// <summary>The field's data is the global client's, whose attack speed has a cap of its own by the map type
    /// (<see cref="Ms2.Net.Replay.AttackSpeedRate.PcCap"/>).</summary>
    public bool Gms2Data;
    /// <summary>PCBase::FUN_14166da60 (pcbase.cpp:1475), what StateJump::vfunc_4 jumps to: the jump constant times the current
    /// jump height stat / 100. A ridee has its rider's stats.</summary>
    public float JumpHeight => MoveConfig.JumpParam * Ms2.Net.Replay.MoveSpeedRate.Jump(stats[2][Ms2.Net.Replay.MoveSpeedRate.JumpHeightStat]);
    public float AirSpeedScale => MoveConfig.FallMoveSpeed;
    public float TurnSpeed => MoveConfig.TurnSpeedDeg;

    // ---- animation events ----------------------------------------------------------------------------------------------

    /// <summary>NiActorManager's end of a sequence that does not loop: the state's EndOfSequence (a cast's sequence, played
    /// outside the action table, is StateSkill::EndOfSequence).</summary>
    void OnAnimationFinished(StringName name)
    {
        if (name != currentName) return;
        SequenceEnd();
    }

    void SequenceEnd()
    {
        SequenceEnds++;
        if (currentAct >= 0) States.SequenceEnded(currentAct);
        else if (States.Cur == RemotePcStates.StateSkill) States.CastSequenceEnded();
        else States.NamedSequenceEnded();
    }

    /// <summary>The current sequence's pass (<see cref="SequencePass"/>), restarted at each play and seek.</summary>
    SequencePass pass;
    /// <summary>The current sequence, a looping one, went into its next pass since it was played.</summary>
    bool sequenceWrapped;
    /// <summary>The EndOfSequence calls the current sequences threw, and whether the current one went into its next pass, for the checks.</summary>
    public int SequenceEnds { get; private set; }
    public bool SequenceWrapped => sequenceWrapped;

    void SequenceBegun()
    {
        BodyEndClock();
        pass.Start(); sequenceWrapped = false;
        Baked?.Begun(currentName, playedBlend);
        playedBlend = 0;
    }

    /// <summary>The "end" key of the sequence just played or gone on with, for the running state
    /// (<see cref="RemotePcStates.BodySequenceBegun"/>): from its time 0 after a BLEND's held first frame, else from its
    /// position, at its playing speed (the SpeedScale times the play's custom speed; the hold plays at custom speed 0). A
    /// mount body has no StateStun (ridee.cpp:365-374) and a sequence without a kf has no "end" key: no throw to come.</summary>
    void BodyEndClock()
    {
        if (Mount == null && Anims != null && currentName != null && Anims.Kf.TryGetValue(currentName, out var kf))
        {
            double rate = blendHold >= 0 ? Anim.SpeedScale : Anim.GetPlayingSpeed();
            if (rate > 0)
            {
                double delay = blendHold >= 0 ? blendHold / rate : -Anim.CurrentAnimationPosition / rate;
                States.BodySequenceBegun(delay, SequenceEndClock.EndKey(kf.TextKeys), kf.Duration, kf.Cycle == 0, rate);
                return;
            }
        }
        States.BodySequenceBegun(0, -1, 0, false, 1);
    }

    /// <summary>The body on the baked pose route (<see cref="RemoteBakes"/>), null on the skeleton's.</summary>
    internal RemoteBakes.Slot Baked;
    // the blend of the last play, for the baked route's follow of it (SequenceBegun)
    float playedBlend;
    // the same blend kept past SequenceBegun, for StateUseFurniture's activation time (StartedBlend)
    float startedBlend;

    /// <summary>
    /// Plays <paramref name="key"/> with the transition from the current sequence (<see cref="Blend"/>). A BLEND holds the
    /// destination on its first frame while the source eases out (NiControllerSequence::StartBlend, NiControllerSequence.cpp:1096-1117:
    /// TRANSDEST, m_bHoldDestFrame); it starts from that frame when the blend ends (NiControllerSequence.cpp:389-406,
    /// <see cref="TickBlendHold"/>), as the local player's PlaySequence. The play speed is the SpeedScale's (custom speed 1).
    /// The blend lasts the KFM's seconds of real time at any <paramref name="rate"/>: the rate is only the sequence's frequency
    /// (the actor manager's value times the data's, NiControllerSequence.cpp:747; PCBase::PlayAnimation to
    /// NiActorManager::SetTargetAnimation), while the TRANSDEST blend and the source's ease-out run on the manager's
    /// unscaled update time against start + the transition's duration (NiActorManager.cpp:710-724,
    /// NiControllerSequence.cpp:339-406). The AnimationPlayer's blend clock runs at its SpeedScale (the rate), so the blend
    /// and the hold are given as that duration times |rate|.
    /// </summary>
    void PlayBlended(string key, float rate)
    {
        double b = Blend(key, out bool hold);
        hold &= b > 0;
        b *= rate != 0 ? Math.Abs(rate) : 1f;
        Anim.Play(key, b, hold ? 0f : 1f);
        blendHold = hold ? (float)b : -1f;
        playedBlend = (float)b;
        startedBlend = (float)b;
    }

    // a BLEND's held destination: the blend time left on the SpeedScale's time (the AnimationPlayer's blend clock), -1 with none.
    float blendHold = -1f;

    /// <summary>The end of a BLEND: the held destination starts from its first frame.</summary>
    void TickBlendHold(float dt)
    {
        if (blendHold < 0 || StunPausedNow) return;
        blendHold -= dt * Math.Abs((float)Anim.SpeedScale);
        if (blendHold > 0) return;
        blendHold = -1f;
        Anim.Play(currentName, 0, 1f);
        Anim.Seek(0, true);
    }

    /// <summary>A play or stop outside <see cref="PlayBlended"/> ends the hold (its own speed replaces it).</summary>
    void EndBlendHold() => blendHold = -1f;

    /// <summary>A looping kf throws its "end" key once per pass (NiControllerSequence.cpp:542-589) and never finishes, so its
    /// EndOfSequence is read here, when its position wraps; a clamped one ends by <see cref="OnAnimationFinished"/>.</summary>
    void SequencePassTick()
    {
        // a body paused by the stun (gameobject.cpp:902-909) is not at its end: its time does not advance, so it throws no
        // "end" key; read here it would latch the pass as ended and end the sequence at the first frame after the resume
        if (StunPausedNow) return;
        if (currentName == null || Anim == null || !pass.Ended(Anim) || !Anim.IsPlaying()) return;
        sequenceWrapped = true;
        pass.Start();
        SequenceEnd();
    }

    /// <summary>
    /// The text keys the current sequence passed this frame (NiActorManager's text key callbacks -> PCBase::TextKeyEvent,
    /// pcbase.cpp:997-1008): a "run*" or "walk*" key, not in StateNone and not class 0x6200028, plays that key's ground
    /// effects. A sequence without such keys plays no steps.
    /// </summary>
    /// A cast's sequence (played outside the action table) also hands each key to StateSkill::TextKeyEvent
    /// (<see cref="RemotePcStates.CastTextKey"/>); a key that takes the sequence back (<see cref="SeekCast"/>) lets the
    /// frame's later keys go on (the throw's range is already taken) and the next frame throw from the sequence start.
    void TextKeys()
    {
        if (currentName == null) return;
        if (effectKeySequence != currentName) { effectKeySequence = currentName; EffectKeys.Activated(currentName); }   // PCBase::AnimActivated
        bool cast = currentAct < 0 && States.Cur == RemotePcStates.StateSkill;
        // a ridee's cast reads its keys in time order, as a PC body's (Mount.CastKeys)
        var keys = Mount != null ? cast ? Mount.CastKeys(currentName) : Mount.TextKeys(currentName)
            : Anims != null && Anims.Kf.TryGetValue(currentName, out var kf) ? kf.TextKeys : null;
        double pos = Anim.CurrentAnimationPosition;
        bool wrap = textKeys.Backwards(pos) && Anim.GetAnimation(currentName)?.LoopMode == Godot.Animation.LoopModeEnum.Linear;
        var sink = new KeySink { Pc = this, Cast = cast };
        textKeys.Advance(keys, pos, wrap, ref sink);
    }

    /// <summary>The body's effect_ and ani_eff_ keys (PCBase::TextKeyEvent, pcbase.cpp:1009-1031), played on this PC with its
    /// object kind 3; set by the remote layer. A ridee plays its mount sequence's keys the same way: Ridee (ridee.h:39) keeps
    /// PCBase::TextKeyEvent in its CallbackObject slot (vftable 0x142f5bb20 slot 4 = 0x14166bf40), Unk_AnimTable::FUN_140996bc0
    /// (animationcallbackmanager.cpp:121-173) registers every key of every sequence of an object's actor with the object as
    /// the callback, and the insert's actor is the ridee with the rider's kind (Ridee::vfunc_58, ridee.cpp:539-545).</summary>
    public readonly PcEffectKeys EffectKeys = new();
    string effectKeySequence;

    /// <summary>A key of the pass: the ground effects of a step key, an effect key, the face's emo_ key, a cast's StateSkill key.</summary>
    struct KeySink : ITextKeySink
    {
        public RemotePc Pc;
        public bool Cast;
        public bool Key(double time, string key)
        {
            var pc = Pc;
            if (GroundEffectGate.StepKey(key, pc.States.Cur, ClassPc)) pc.PlayEffects(key);
            pc.EffectKeys.Key(key, pc.currentName);   // effect_ / ani_eff_ (pcbase.cpp:1009-1031), a ridee's too
            pc.FaceTextKey(key);                      // the emo_ keys of the target sequence (pcbase.cpp:1032-1039)
            if (Cast) pc.States.CastTextKey(key, (float)time);
            else pc.States.StateTextKey(key);         // the state's TextKeyEvent (StateCrawl::TextKeyEvent)
            return true;                              // a key that took the sequence back restarted the reader; the rest go on
        }
    }

    /// <summary>PC's class id (efd::DynamicCast&lt;PC&gt;, class 0x6200003, worldservice_1.cpp:6149).</summary>
    const int ClassPc = 0x6200003;

    /// <summary>Stops listening before the body is freed. The ride box leaves the physics space at once, as the client
    /// releases its actor (FUN_1417082c0, ridee.cpp:407), so a sweep later in the same frame does not meet it.</summary>
    public void Free()
    {
        States.SwimTubes.Free();                      // ~StateSwim, ~StateIdle, ~StateSwimDash: the kept swim effects stop
        States.FreeStateEffects();                    // ~State (state.h:104): the kept state effects stop
        FreeFace();                                   // ~PCBase: ClearEffects (pcbase.cpp:830)
        InstrumentFx.Drop();                          // ~StatePlayInstrument: the kept instrument effects stop
        InstrumentModels.Drop();                      // its models and held item too (the body goes)
        FishingModels.Drop();                         // ~StateFishing: held rod and chair go with the body
        EffectKeys.Clear();                           // ~PCBase: FUN_141679e90 (pcbase.cpp:831)
        DyeCycles = null;
        Anim.AnimationFinished -= OnAnimationFinished;
        if (RideBox != null)
        {
            nx.IgnoreBody = default;
            Body.RemoveChild(RideBox);
            RideBox.QueueFree();
            RideBox = null;
        }
        Body.QueueFree();
    }
}
