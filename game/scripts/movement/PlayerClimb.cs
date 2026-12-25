using System;
using Godot;
using Ms2.Ui.Skills;
using Ms2Godot.Movement;
using Act = Ms2Godot.Movement.ActionAnims.Act;

namespace Ms2Godot;

/// <summary>
/// StateClimb (state 0x1d): climbing a wall of cubes. The client enters it through skill 20000011
/// (PCBase::FUN_1416788d0), cast when a jump or a fall runs into a cube wall while descending in a field whose
/// fielddata checkClimb is not 0.
/// </summary>
public partial class Player
{
    // StateClimb m_n10
    enum ClimbSub
    {
        Hang = 0x56, Up = 0x57, UpLeft = 0x58, UpRight = 0x59, Down = 0x5a, DownLeft = 0x5b, DownRight = 0x5c,
        Left = 0x5d, Right = 0x5e, OverTop = 0x5f, TakeUp = 0x60, TakeDown = 0x61, DownLand = 0x62,
    }
    ClimbSub csub;
    /// <summary>The climb skill PCBase::FUN_1416788d0 casts (0x1312d0b, pcbase.cpp:4107).</summary>
    public const int ClimbSkillId = 20000011;
    int climbSkill = ClimbSkillId;   // StateMoveSkill m_spData->m_nSkill
    short climbLevel = 1;            // m_spData->m_nLevel; an auto climb is level 1
    long climbEp;                    // m_spRec->m_nEp (FUN_1417df430); 0 for the climb skill's level 1 in the data
    Func<bool> ownClimbUsableFn;     // OwnClimbUsable once, so a frame allocates no delegate
    bool OwnClimbUsable() => OwnSkillUse(climbSkill);
    bool climbAltUp, climbAltSide, climbUpLanded;
    float climbInputT, climbHangT, climbDownTime;
    Vector2 climbInput;

    /// <summary>The own climbing is learnt (SkillCast.StateSkillLearnt: the GMS2 client's MyPC::FUN_141527650, mypc.cpp:2488-2491,
    /// before its wall test, so before the snap); null = always.</summary>
    public Func<bool> ClimbLearnt;

    /// <summary>PCBase::FUN_141678820 and PC::FUN_14165b500(1): a cube wall hit in the air, then the snap onto it.</summary>
    bool TryClimb()
    {
        // dead: StateFall::vfunc_8 runs no climb (FUN_1416788d0 refuses while IsDead, statefall.cpp:188), and the snap must not move the body
        if (DeadFlag || !CheckClimb || !wallHit || Mount != null || ClimbLearnt?.Invoke() == false || !SnapToWall()) return false;
        climbSkill = ClimbSkillId; climbLevel = 1; climbEp = 0;
        Enter(MoveState.Climb);
        ClimbEnter(ClimbSub.TakeUp);
        return true;
    }

    /// <summary>
    /// StateJump::vfunc_8 (statejump.cpp:257-261) and StateFall::vfunc_8 (statefall.cpp:180-184) while mounted:
    /// on a cube wall hit with FUN_14165b500(1) finding a wall ahead, send RequestRide mode 1 with
    /// RideOffActionAutoClimb(1) (offline: dismount and climb directly).
    /// </summary>
    bool TryRideOffForAutoClimb()
    {
        if (Mount == null || !CheckClimb || !wallHit || !ClimbWallAhead(false)) return false;
        if (RideOffClimbCooling) return false;
        if (RequestRideOffAutoClimb != null)
        {
            rideOffClimbTriedAt = gameTime;
            return RequestRideOffAutoClimb();
        }
        RideOff();
        return TryAutoClimbAfterRideOff();
    }

    /// <summary>
    /// MyPC::vfunc_121 case 0x12 (@0x14152c670, mypc.cpp:3522-3528): RideOffActionAutoClimb follow-up after
    /// ResponseRide mode 1: if FUN_14165b500(1) finds a climbable cube wall ahead, snap onto it and enter StateClimb.
    /// Dead: PCBase::FUN_1416788d0 (pcbase.cpp:4095-4114) reaches vfunc_102, which refuses while IsDead, so no StateClimb;
    /// ours refuses before the snap so the body keeps its place, yaw, velocity and state.
    /// </summary>
    public bool TryAutoClimbAfterRideOff()
    {
        if (DeadFlag || !CheckClimb || Mount != null || ClimbLearnt?.Invoke() == false || !SnapToWall()) return false;
        climbSkill = ClimbSkillId; climbLevel = 1; climbEp = 0;
        CancelSkillSequence();   // vfunc_59 leaves a running StateSkill (its vfunc_5, stateskill.cpp:502-571)
        Enter(MoveState.Climb);
        ClimbEnter(ClimbSub.TakeUp);
        return true;
    }

    /// <summary>
    /// PC::FUN_14165b500(1): a ray 90 above the feet along +Y then +X (MS2 axes; +X first when the yaw is under 135)
    /// up to 58; its normal's reverse is cast again, and a cube there puts the feet 28 off the wall, facing it.
    /// </summary>
    bool SnapToWall() => ClimbWallAhead(true);

    /// <summary>
    /// PC::FUN_14165b500(1) as MyPC::FUN_141527650's climb skill gate reads it (mypc.cpp:1936): a cube wall to climb ahead.
    /// The client's test also snaps the feet onto the wall; this one does not (the snap is <see cref="StartClimbSkill"/>'s).
    /// </summary>
    public bool ClimbTargetAhead => ClimbWallAhead(false);

    /// <summary>
    /// The climb skill (action 0x1d) after its gate passed: StateSkill::UseStateSkill's else-branch (stateskill.cpp:2055-2059)
    /// enters the state (vfunc_59) before the 0x21 send. The snap is the gate's own: PC::FUN_14165b500(1) puts the feet 28 off
    /// the wall facing it (pc.cpp:3874-3877), else PC::FUN_14165b500(2) puts them at the edge hit plus 28 along its normal and
    /// 105 up, facing the face (pc.cpp:3946-3952); MyPC::FUN_141527650 (mypc.cpp:1936) runs (2) only when (1) fails. Then
    /// StateClimb::vfunc_4 (state.cpp:1029-1056): StateMoveSkill::vfunc_4, the alt flags and the 100 ms timers, the shadow
    /// off, and m_n10 = FUN_14165b500(1) ? TakeUp (0x60) : TakeDown (0x61) (state.cpp:1048-1051; (1) snaps again on a pass),
    /// then StopJump. TakeDown moves down 170/s until ClimbDownTake ends, then Hang (state.cpp:1160-1186).
    /// The client snaps inside the gate, before MyPC::FUN_141527650 reads the field's checkClimb (mypc.cpp:1940-1941), so in a field
    /// with checkClimb 0 a refused cast still moves the pc (on an edge: off the cube top, then a fall). Ours snaps only once the
    /// whole gate passed (the caller's <c>StateSkillAllowed</c>); a refused cast leaves the pc where it was.
    /// Dead: the state entry refuses while IsDead (PC::vfunc_124 in PC::vfunc_59, pc.cpp:1189-1205), so ours refuses before the snap.
    /// </summary>
    /// <returns>false (nothing changed) when dead or when neither test passes here.</returns>
    public bool StartClimbSkill(int skill = ClimbSkillId, long ep = 0, short level = 1)
    {
        if (DeadFlag || (!ClimbWallAhead(true) && !ClimbDownEdge(true))) return false;
        climbSkill = skill; climbLevel = level; climbEp = ep;
        CancelSkillSequence();   // vfunc_59 leaves a running StateSkill (its vfunc_5, stateskill.cpp:502-571)
        Enter(MoveState.Climb);
        ClimbEnter(ClimbWallAhead(true) ? ClimbSub.TakeUp : ClimbSub.TakeDown);
        return true;
    }

    /// <summary>
    /// MyPC::FUN_141527650's climb skill test (mypc.cpp:1931-1972): PC::FUN_14165b500(1) || PC::FUN_14165b500(2), a wall to
    /// climb ahead or a cube edge under the feet to climb down.
    /// </summary>
    public bool ClimbSkillTarget => ClimbWallAhead(false) || ClimbDownEdge();

    /// <summary>
    /// PC::FUN_14165b500(2) (@0x14165b500, pc.cpp:3884-3955): the cube under the feet (GetCubeByRaycast, retried 25 off
    /// along +Y, +X, -Y, -X), then for its -Y face and its -X face in that order: no cube in the next cell that way, a ray
    /// 25 outside the face and 91 below the feet runs 50 back along +Y / +X into this cube, and a ray down 90 from 25
    /// outside at the feet finds nothing (groups 0x301). The target is that hit plus 28 along its normal and 105 up, and
    /// it must pass PC::FUN_14165c090 (a wall at +54 along the current facing, room for the body), else the test fails.
    /// The client's test then puts the feet there facing the face (pc.cpp:3950-3951); this one does that only with
    /// <paramref name="snap"/> (<see cref="StartClimbSkill"/>).
    /// </summary>
    public bool ClimbDownEdge() => ClimbDownEdge(false);

    // the climb tests' fixed directions, made once (the tests run in each airborne frame)
    static readonly Vector3 PlusY = FieldBuilder.ToGodotPoint(new Ms2.Formats.Model.Vec3(0, 1, 0));
    static readonly Vector3[] EdgeOut = { PlusY, Vector3.Right, -PlusY, Vector3.Left };
    static readonly (Vector3 Dir, int Dx, int Dy)[] EdgeFaces = { (PlusY, 0, -1), (Vector3.Right, -1, 0) };

    bool ClimbDownEdge(bool snap)
    {
        if (Cubes == null) return false;
        var feet = GlobalPosition;
        // GetCubeByRaycast (cubemapinformationservice_3.cpp:699): 20 above the feet, 150 down on 0x389
        var under = CubeUnder(feet);
        foreach (var o in EdgeOut)
        {
            if (under != null) break;
            under = CubeUnder(feet + o * MoveConfig.ClimbEdgeOut);
        }
        if (under is not { } cube) return false;
        uint climbGroups = ClimbProbe.GroupsOn(OnSurvivalGround);
        foreach (var (dir, dx, dy) in EdgeFaces)
        {
            if (Cubes.Neighbour(cube, dx, dy, 0) != null) continue;
            var outside = feet - dir * MoveConfig.ClimbEdgeOut;
            if (Ray(outside - new Vector3(0, MoveConfig.ClimbEdgeDown, 0), dir, MoveConfig.ClimbRay, climbGroups) is not var (p, n)) continue;
            if (Cubes.CubeAt(p - n) != cube) continue;
            if (Ray(outside, Vector3.Down, MoveConfig.ClimbHigh, climbGroups | 0x100) != null) continue;
            var target = p + n * MoveConfig.ClimbSnapGap + new Vector3(0, MoveConfig.ClimbEdgeUp, 0);
            // PC::FUN_14165c090 (pc.cpp:2991): failing it ends the test
            if (Ray(target + new Vector3(0, MoveConfig.ClimbLow, 0), Forward, MoveConfig.ClimbRay, climbGroups) == null || Overlaps(target)) return false;
            if (!snap) return true;
            // vfunc_19(kTarget); SetLookDirection(-m_hitNormal, 1, 1) (pc.cpp:3950-3951)
            GlobalPosition = target;
            FaceNow(-n);
            return true;
        }
        return false;
    }

    (int X, int Y, int Z)? CubeUnder(Vector3 at) =>
        Ray(at + new Vector3(0, MoveConfig.ClimbEdgeAbove, 0), Vector3.Down, MoveConfig.CubeSize, GroundGroups) is var (p, n) ? Cubes.CubeAt(p - n) : null;

    bool ClimbWallAhead(bool snap)
    {
        var probe = Probe;
        for (int i = 0; i < ClimbProbe.WallAheadTries; i++)
        {
            // PC::FUN_14165c090's room for the body last
            if (probe.WallAhead(GlobalPosition, Forward, yawDeg, i) is not var (target, n2) || Overlaps(target)) continue;
            if (!snap) return true;
            GlobalPosition = target;
            FaceNow(-n2);
            return true;
        }
        return false;
    }

    void FaceNow(Vector3 dir)
    {
        dir.Y = 0;
        if (dir.LengthSquared() < 1e-6f) return;
        yawDeg = FixRotZ(targetYawDeg = Mathf.RadToDeg(Mathf.Atan2(dir.X, dir.Z)));   // vfunc_21 (pc.cpp:3877)
    }

    void ClimbEnter(ClimbSub sub)
    {
        // StateClimb::vfunc_4
        jumping = false;
        kVel = Vector3.Zero;
        Velocity = Vector3.Zero;
        csub = sub;
        climbAltUp = climbAltSide = false;
        climbInputT = 0;
        climbHangT = 0;
        climbUpLanded = false;
        // TakeDown goes down until its sequence has ended: the blend, the sequence and three of the original's frames (the start, the
        // end seen in the next frame, the state's one), 104.8 units. Kept as that way whatever the frame rate: it decides whether the
        // hands stay under the top (90 over the feet) or over it, where the hang finds no wall and lets go
        string down = Anims?.Name(Act.ClimbDownTake);
        climbDownTime = 0.1f + (down != null && Anim.HasAnimation(down) ? (float)Anim.GetAnimation(down).Length : 0) + 3f / FrameRate.Reference;
        moveCheck.Init();   // StateMoveSkill::vfunc_4's m_tick.Init (statemanager.cpp:676)
    }

    /// <summary>The longest part of a frame the climb moves before it checks the wall again (10 up at 300/s).</summary>
    const float ClimbPartDt = 1f / 30;

    const uint GroundGroups = ClimbProbe.GroundGroups;
    bool OnSurvivalGround => SurvivalGround?.Invoke() == true;

    /// <summary>The climb's wall tests on this body's rays and the field's cubes.</summary>
    ClimbProbe Probe => new(rayQ, GetWorld3D().DirectSpaceState, GetRid(), Cubes, OnSurvivalGround);

    /// <summary>The nearest hit of a ray on a collider whose PropCollisionGroup bit is in <paramref name="groups"/>
    /// (a collider without one is group 0); the client's CastRay passes the groups to raycastAllShapes. A direction that
    /// normalizes to zero casts nothing (CastRay returns false for it, physxhelper.cpp:207-209).</summary>
    readonly RayQuery rayQ = RayQuery.CastRay();

    (Vector3 pos, Vector3 normal)? Ray(Vector3 from, Vector3 dir, float len, uint groups)
    {
        var d = dir.Normalized();
        if (d == Vector3.Zero) return null;
        return rayQ.Nearest(GetWorld3D().DirectSpaceState, from, from + d * len, GetRid(), groups) is { } hit
            ? (hit.Position, hit.Normal) : null;
    }

    /// <summary><see cref="Ray"/> straight down for <paramref name="len"/> (0 = unlimited) through
    /// <see cref="RayQuery.NearestDown"/>: it also hits a mesh face within the engine's near-origin blind zone, which the
    /// client's CastRay hits (physxhelper.cpp:187-234).</summary>
    (Vector3 pos, Vector3 normal)? RayDown(Vector3 from, float len, uint groups) =>
        rayQ.NearestDown(GetWorld3D().DirectSpaceState, from, len, GetRid(), groups) is { } hit ? (hit.Position, hit.Normal) : null;

    /// <summary><see cref="Ray"/>'s nearest hit as the collider and its shape index (Unk_RayCastInfo's entity comes from it).</summary>
    (GodotObject collider, int shape)? RayHit(Vector3 from, Vector3 dir, float len, uint groups)
    {
        var d = dir.Normalized();
        if (d == Vector3.Zero) return null;
        return rayQ.Nearest(GetWorld3D().DirectSpaceState, from, from + d * len, GetRid(), groups) is { } hit
            ? (GodotObject.InstanceFromId(hit.ColliderId), hit.Shape) : null;
    }

    // the facing as the client compares it: exactly +-1 on an axis after the snap (MS2 axes)
    bool FacingNegYOrNegX()
    {
        var f = CubeGrid.Ms2(Forward);
        return f.Y < -0.999f || f.X < -0.999f;
    }

    Vector3 Right3 => new Vector3(-Forward.Z, 0, Forward.X);   // facing x up (MS2 UnitCross with +Z, MoveRight's kRight)

    void ClimbUpdate(Vector2 rawInput, bool jumpPressed, float dt)
    {
        // StateClimb::vfunc_8: no input for the first 100 ms; facing -Y or -X ignores the down key
        climbInputT += dt;
        // GetFallTime is the m_kFallTimer's wall clock (PCBase::vfunc_99, pcbase.cpp:2544-2556): it started on the first
        // climb move with no down hit (GameObjectController::Move, gameobjectcontrollerphysxhelpers.cpp:287-288) and runs on
        // while the body hangs, until a StopJump (the climb's exit, state.cpp:1059-1064). The climb's moves pass no dt
        if (fallTimerRunning) airTime += dt;
        var input = climbInputT >= MoveConfig.ClimbInputDelay ? rawInput : Vector2.Zero;
        if (FacingNegYOrNegX() && input.Y < 0) input.Y = 0;
        climbInput = input;
        if (jumpPressed)
        {
            var d = WorldDir(rawInput);
            if (rawInput.X == 0 && rawInput.Y > 0) d = Vector3.Zero;
            StartJump(d, d != Vector3.Zero, 0x25);
            return;
        }

        // vfunc_3 (state.cpp:1068-1072): StateMoveSkill::FUN_1417df6a0 first (MoveSkillCheck: the EP each second, the own pc's
        // skill use check each frame); a refusal goes to the fallback, StateIdle (m_nFallbackState 1, :1008), with no notice
        if (moveCheck.Update(dt, climbEp, CurrentEpOrHud, OwnSkillUse == null ? null : ownClimbUsableFn ??= OwnClimbUsable) != MoveSkillCheck.Result.Continue)
        {
            Enter(MoveState.Idle);
            return;
        }
        // then UpdatePhaseFromInput, MoveByPhase, FUN_1417bda60
        UpdateClimbPhase(input);
        // One move and one check a frame in the client (state.cpp:1068-1077): from the last frame with the hands under a wall's
        // top, a frame longer than 120 ms (300/s, the check's ray 36 under the hands' one) puts that ray over the top too, so no
        // wall is found and the pc drops off the edge. Ours moves and checks a long frame in parts, so the top is met on the way.
        for (float left = dt; ;)
        {
            float part = Mathf.Min(left, ClimbPartDt);
            ClimbMoveByPhase(part);
            if (State == MoveState.Climb) ClimbCheck();
            left -= part;
            if (left <= 0 || State != MoveState.Climb) break;
        }
        // vfunc_3 ends with GetHitReport()->FUN_140cfaf30() (state.cpp:1078-1079), also when MoveByPhase or the check left the state:
        // the climb's moves leave no report
        if (State == MoveState.Climb && ClimbMarkerEnds()) Enter(MoveState.Idle);   // state.cpp:1076-1077
        ClearHitReport();
        if (State != MoveState.Climb) return;
        ClimbSequenceEvents(dt);
    }

    /// <summary>StateClimb::FUN_1417bd6c0 (state.cpp:1303-1335): a moving block that comes up within 50 under the feet, or one that
    /// comes down on the hands (90 up, 50 more), ends the climb; not the one touched last.</summary>
    bool ClimbMarkerEnds()
    {
        var feet = GlobalPosition;
        return MarkerRay(feet, false) is > 0f || MarkerRay(feet + new Vector3(0f, 90f, 0f), true) is < 0f;
    }

    float? MarkerRay(Vector3 from, bool up) => ClimbProbe.MarkerRay(rayQ, this, from, up, OnSurvivalGround, Platforms, hitOwner, hitSub)?.VelocityZ;

    void UpdateClimbPhase(Vector2 input)
    {
        if (csub is ClimbSub.TakeUp or ClimbSub.OverTop or ClimbSub.TakeDown or ClimbSub.DownLand) return;
        // the client's move input (GameObject::FUN_14123c360) has x +1 for the left key, ours -1 (MoveInput): its sign first
        input.X = -input.X;
        if (FacingNegYOrNegX()) input.X = -input.X;
        if (input == Vector2.Zero) csub = ClimbSub.Hang;
        else if (input.X == 0) csub = input.Y > 0 ? ClimbSub.Up : ClimbSub.Down;
        else if (input.Y == 0) csub = input.X > 0 ? ClimbSub.Left : ClimbSub.Right;
        else if (input.Y > 0) csub = input.X > 0 ? ClimbSub.UpLeft : ClimbSub.UpRight;
        else csub = input.X > 0 ? ClimbSub.DownLeft : ClimbSub.DownRight;
    }

    void ClimbMoveByPhase(float dt)
    {
        float v = MoveConfig.ClimbVelocityV * 100f, h = MoveConfig.ClimbVelocityH * 100f;
        // m_timerHang is started at the state's entry (state.cpp:1037) and runs through every phase: a Hang reached after a
        // TakeUp or TakeDown longer than 100 ms checks the wall on its first frame (:1480)
        climbHangT += dt;
        switch (csub)
        {
            case ClimbSub.Up: ClimbUp(v, dt); break;
            case ClimbSub.Down: ClimbMove(Vector3.Down * v * dt, dt); break;
            case ClimbSub.Left: ClimbSideways(true, h, dt); break;
            case ClimbSub.Right: ClimbSideways(false, h, dt); break;
            case ClimbSub.UpLeft: ClimbUp(v, dt); ClimbSideways(true, h, dt); break;
            case ClimbSub.UpRight: ClimbUp(v, dt); ClimbSideways(false, h, dt); break;
            case ClimbSub.DownLeft: ClimbMove(Vector3.Down * v * dt, dt); ClimbSideways(true, h, dt); break;
            case ClimbSub.DownRight: ClimbMove(Vector3.Down * v * dt, dt); ClimbSideways(false, h, dt); break;
            case ClimbSub.OverTop: ClimbMove((Vector3.Up * MoveConfig.ClimbOverUp + Forward * MoveConfig.ClimbOverFwd) * dt, dt); break;
            case ClimbSub.TakeDown:
                float down = Mathf.Clamp(climbDownTime - climbHangT + dt, 0, dt);
                ClimbMove(Vector3.Down * MoveConfig.ClimbOverUp * down, down);
                break;
            case ClimbSub.Hang:
                if (climbHangT >= MoveConfig.ClimbHangCheck)
                {
                    climbHangT = 0;
                    if (!IsWallInFront()) Enter(MoveState.Idle);
                }
                break;
        }
    }

    void ClimbUp(float v, float dt)
    {
        if (IsWallInFront()) ClimbMove(Vector3.Up * v * dt, dt);
    }

    /// <summary>MoveLeft / MoveRight: only along a cube found 30 to that side.</summary>
    void ClimbSideways(bool left, float h, float dt)
    {
        var side = left ? -Right3 : Right3;
        if (!Probe.SideCube(GlobalPosition, Forward, side)) return;
        ClimbMove(side * h * dt, dt);
    }

    /// <summary>
    /// vfunc_68 with no gravity (the last argument 1): the force zone's push joins the move (pcbase.cpp:1771-1775, :1793), then the
    /// controller moves the body, sliding along what it hits: of a push at the wall only the part along it is left, and one off the
    /// wall ends the climb at the next check (<see cref="ClimbCheck"/>). One push a call, so a diagonal, which is two calls
    /// (state.cpp:1470-1492), takes it twice; hanging and the take-up make no call and take none. A pushed move forces a sync record
    /// (vfunc_110, :1820-1823). A rising zone's bNoVelocity adds nothing here: it is set already.
    /// </summary>
    /// <param name="dt">The call's time; the controller gets none, so the fall time stands.</param>
    void ClimbMove(Vector3 delta, float dt)
    {
        delta += ForcePush(dt, out _, out bool pushed);
        if (delta == Vector3.Zero) return;
        MoveStep(delta);
        if (pushed) syncPushed = true;
    }

    bool IsWallInFront() => Probe.WallInFront(GlobalPosition, Forward);

    /// <summary>StateClimb::FUN_1417bda60: the bottom, the top of the wall, or still a wall ahead.</summary>
    void ClimbCheck()
    {
        var feet = GlobalPosition;
        var probe = Probe;
        switch (csub)
        {
            case ClimbSub.Down or ClimbSub.DownLeft or ClimbSub.DownRight:
                if (probe.GroundWithin5(feet)) { csub = ClimbSub.DownLand; return; }
                break;
            case ClimbSub.Up or ClimbSub.UpLeft or ClimbSub.UpRight:
                if (probe.HasClimbableWallAhead(feet, Forward))
                {
                    // more group-0 wall at the top rays: keep climbing
                    if (!probe.TopClear(feet, Forward)) return;
                    csub = ClimbSub.OverTop;
                    return;
                }
                break;
            case ClimbSub.Hang or ClimbSub.OverTop or ClimbSub.TakeUp or ClimbSub.TakeDown:
                return;
        }
        // FUN_1417bd310: a wall at +54 keeps the climb (facing its normal); none drops into StateFall
        if (probe.WallNormal(feet, Forward) is { } n) FaceNow(-n);
        else Enter(MoveState.Fall);
    }

    /// <summary>TextKeyEvent ("upLanding") and EndOfSequence of the climb sequences.</summary>
    void ClimbSequenceEvents(float dt)
    {
        if (csub == ClimbSub.OverTop && !climbUpLanded && CurrentAnim == Anims?.Name(Act.ClimbUpLand))
        {
            float k = Anims.TextKey(CurrentAnim, "upLanding");
            if (k >= 0 && Anim.CurrentAnimationPosition >= k) { climbUpLanded = true; ClimbMove(Forward * 2f, dt); }
        }
        if (Anims == null || Anim.IsPlaying()) { endedT = 0; return; }
        string cur = CurrentAnim;
        if (cur == Anims.Name(Act.ClimbLUp) || cur == Anims.Name(Act.ClimbRUp))
        {
            climbAltUp = !climbAltUp;
            climbRestart = climbInput.Y != 0;
        }
        else if (cur == Anims.Name(Act.ClimbLDown) || cur == Anims.Name(Act.ClimbRDown))
        {
            climbAltSide = !climbAltSide;
            climbRestart = climbInput.Y != 0;
        }
        else if (cur == Anims.Name(Act.ClimbLCenter) || cur == Anims.Name(Act.ClimbRCenter)) climbRestart = climbInput.X != 0;
        else if (!SequenceEnded(dt)) return;   // the takes and the landings, which no key holds on
        else if (cur == Anims.Name(Act.ClimbUpLand) && csub == ClimbSub.OverTop) ClimbOverTop();
        else if (cur == Anims.Name(Act.ClimbUpTake) && csub == ClimbSub.TakeUp) csub = ClimbSub.Hang;
        else if (cur == Anims.Name(Act.ClimbDownTake) && csub == ClimbSub.TakeDown) csub = ClimbSub.Hang;
        else if (cur == Anims.Name(Act.ClimbDownLand) && csub == ClimbSub.DownLand) Enter(MoveState.Idle);
    }
    bool climbRestart;

    /// <summary>ClimbOverTop (<see cref="ClimbProbe.OverTopY"/>), then StateIdle.</summary>
    void ClimbOverTop()
    {
        var pos = GlobalPosition;
        GlobalPosition = new Vector3(pos.X, Probe.OverTopY(pos, Forward), pos.Z);
        Enter(MoveState.Idle);
    }

    void ClimbAnimation()
    {
        // StateClimb::vfunc_9
        Act a;
        switch (csub)
        {
            case ClimbSub.Hang: a = Act.ClimbIdle; climbAltSide = climbAltUp = false; break;
            case ClimbSub.Up or ClimbSub.UpLeft or ClimbSub.UpRight: a = climbAltUp ? Act.ClimbLUp : Act.ClimbRUp; break;
            case ClimbSub.Down or ClimbSub.DownLeft or ClimbSub.DownRight: a = climbAltSide ? Act.ClimbLDown : Act.ClimbRDown; break;
            case ClimbSub.Left: a = Act.ClimbLCenter; break;
            case ClimbSub.Right: a = Act.ClimbRCenter; break;
            case ClimbSub.OverTop: a = Act.ClimbUpLand; break;
            case ClimbSub.TakeUp: a = Act.ClimbUpTake; break;
            case ClimbSub.TakeDown: a = Act.ClimbDownTake; break;
            default: a = Act.ClimbDownLand; break;
        }
        bool restart = climbRestart && Anims?.Name(a) == CurrentAnim;
        climbRestart = false;
        PlayAct(a, restart: restart);
    }
}
