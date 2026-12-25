using Godot;
using Ms2Godot.Movement;
using Act = Ms2Godot.Movement.ActionAnims.Act;

namespace Ms2Godot;

/// <summary>StateRope (state 9): hanging on a rope segment, climbing it and turning around it.</summary>
public partial class Player
{
    // StateRope m_n10: 0x33 idle, 0x34 up, 0x35 down, 0x36 cycle ended, 0x37 turn, 0x38 take hold, 0x39 let go
    enum RopeSub { Idle = 0x33, Up = 0x34, Down = 0x35, Ended = 0x36, Turn = 0x37, Take = 0x38, Drop = 0x39 }
    RopeSub rsub;
    Climbables.Climb rope;
    Vector3 ropeBase;                     // m_pos54, Godot space
    Vector3 ropeFrom;                     // m_pos48
    float ropeAngle;                      // m_fAngle (radians, the client's negated yaw)
    float ropeTake, ropeTakeDur, ropeKeyT, ropeTurnT = -1;
    float ropeStepT = -1, ropeStepDur, ropeStepPrev;   // m_timerA0
    bool ropeEndDone;                     // this playback's EndOfSequence has run
    bool ropeUpLatch;                     // responsive rope: set on the rope; a held Up takes none until it is let go off it

    /// <summary>MyPC::TryUseChairOrBed (@0x1415248d0, mypc.cpp:1734-1759): takes a ladder (0xbadf0a13) or rope (0xc13e30c8),
    /// or either when type is 0 (called from MyPC::vfunc_121 case 6 RideOffActionTakeLR, mypc.cpp:3439-3445).</summary>
    public bool TryTakeLadderOrRope(int side, int type)
    {
        if (type == Ms2.Ui.RideOff.LadderType || type == 0)
            if (TryLadder(side)) return true;
        if (type == Ms2.Ui.RideOff.RopeType || type == 0)
            if (TryRope(side)) return true;
        return false;
    }

    /// <summary>MyPC::TryUseChairOrBed for the rope (side 2 never takes one).</summary>
    bool TryRope(int side)
    {
        // FUN_141659b80: none in cube mode; dead: the vfunc_59(StateRope) is refused (pc.cpp:1189-1205), so no input or move first
        if (DeadFlag || side == 2 || Mount != null || Craft.InCubeMode) return false;
        var r = Climbs.FindRope(GlobalPosition, side);
        if (r == null) return false;
        if (side == 1) Input2 = Vector2.Zero;
        Enter(MoveState.Rope);
        RopeEnter(r);
        return true;
    }

    void RopeEnter(Climbables.Climb r)
    {
        // StateRope::vfunc_4
        jumping = false;
        kVel = Vector3.Zero;
        Velocity = Vector3.Zero;
        rope = r;
        rsub = RopeSub.Take;
        ropeTake = 0;
        ropeTakeDur = MoveConfig.RopeTakeTime;
        ropeKeyT = 0;
        ropeTurnT = -1;
        ropeStepT = -1;
        ropeFrom = GlobalPosition;
        ropeBase = r.Position;
        // the rope in front of the facing plane: keep the facing; behind: turn to it
        var toRope = ropeBase - GlobalPosition;
        toRope.Y = 0;
        if (Forward.Dot(toRope) >= 0) ropeAngle = -Mathf.DegToRad(yawDeg);
        else
        {
            float yaw = Mathf.RadToDeg(Mathf.Atan2(toRope.X, toRope.Z));
            ropeAngle = -Mathf.DegToRad(yaw);
            yawDeg = FixRotZ(targetYawDeg = yaw);   // vfunc_21 (statemanager.cpp:1255)
        }
    }

    /// <summary>The hold point: 20 from the rope axis at the angle (x = sin, y = cos in MS2 axes), the given height.</summary>
    Vector3 RopePoint(float y)
    {
        var o = FieldBuilder.ToGodotPoint(new Ms2.Formats.Model.Vec3(MoveConfig.RopeRadius * Math.Sin(ropeAngle), MoveConfig.RopeRadius * Math.Cos(ropeAngle), 0));
        return new Vector3(ropeBase.X + o.X, y, ropeBase.Z + o.Z);
    }

    /// <summary>How long a side key is held before the rope turn starts: the client's 500 ms (StateRope::vfunc_8
    /// m_timerD8, statemanager.cpp:1360), none with the responsive rope option. The jump key is read before the turn,
    /// so a jump on the press frame leaves the rope as before.</summary>
    internal static float TurnDelay(bool responsive) => responsive ? 0f : MoveConfig.RopeTurnDelay;

    void RopeUpdate(Vector2 rawInput, bool jumpPressed, float dt)
    {
        // StateRope::vfunc_8: up / down after 100 ms; left / right once held 500 ms since the press
        var input = Vector2.Zero;
        ropeKeyT += dt;
        ropeCycleT += dt;
        if (ropeKeyT >= MoveConfig.RopeKeyDelay) input.Y = rawInput.Y > 0 ? 1 : rawInput.Y < 0 ? -1 : 0;
        bool sidePressed = rawInput.X != 0 && prevRawInput.X != rawInput.X;
        if (sidePressed) ropeTurnT = 0;
        if (ropeTurnT >= 0) ropeTurnT += dt;
        // no turn while the take moves the body onto the rope (0.2 s, under the client's 0.5 s hold): the turn snaps onto the rope
        if (rsub != RopeSub.Take && ropeTurnT >= TurnDelay(Settings.ResponsiveRope)) input.X = rawInput.X < 0 ? -1 : rawInput.X > 0 ? 1 : 0;
        // m_pos98 on a rope is this gated key input itself, x -1 = left (StateRope::vfunc_8), not the camera move buffer's
        // x +1 = left: another client's rope state turns and climbs by it (statemanager.cpp:1297-1340)
        moveDir = new Vector3(input.X, input.Y, 0f);
        if (jumpPressed)
        {
            var d = WorldDir(rawInput);
            if (rawInput.X == 0 && rawInput.Y > 0) d = Vector3.Zero;
            moveDir = d == Vector3.Zero ? Vector3.Zero : MoveInputDir(rawInput);
            StartJump(d, d != Vector3.Zero, 0);
            return;
        }

        // StateRope::vfunc_3
        if (rsub == RopeSub.Take)
        {
            ropeTake += dt;
            float r = Mathf.Min(ropeTake / ropeTakeDur, 1f);
            var top = RopePoint(ropeBase.Y + MoveConfig.RopeGrip);
            var target = ropeFrom + (top - ropeFrom) * r;
            if (!Overlaps(target)) GlobalPosition = target;
            yawDeg = FixRotZ(targetYawDeg = -Mathf.RadToDeg(ropeAngle));   // vfunc_21 (statemanager.cpp:1299, :1507)
            if (r >= 1f) rsub = RopeSub.Idle;
        }
        else
        {
            if (input.Y > 0) { if (rsub is RopeSub.Ended or RopeSub.Idle) rsub = RopeSub.Up; }
            else if (input.Y < 0) rsub = RopeSub.Down;
            if (input.X != 0)
            {
                ropeAngle += (input.X < 0 ? 1 : -1) * MoveConfig.RopeTurnRate * dt;
                if (input.Y == 0) { rsub = RopeSub.Turn; ropeStepT = -1; }
            }
            if (rsub == RopeSub.Ended && rawInput == Vector2.Zero && ropeStepT < 0) rsub = RopeSub.Idle;
        }
        if (State != MoveState.Rope) return;
        RopeMove(RopeStep(dt), input.X);
        if (State == MoveState.Rope) RopeSequenceEvents();
    }

    /// <summary>
    /// StateRope::FUN_1417e1e60: this frame's climb step; the next segment or the end of the rope. With the rope's Climbable
    /// flag (0x4df0c0de) off, a ground hit below the feet lets go (sub 0x39, statemanager.cpp:1438-1446): a ground ray cast
    /// there and then (CPhysXHelper::GetGroundDistance, length 0 = unlimited), not the cached PCBase::vfunc_93 value, which
    /// stays 0 from the ground the pc left.
    /// </summary>
    float RopeStep(float dt)
    {
        var pos = GlobalPosition;
        float step = 0;
        if (!rope.Usable)
        {
            if (RayDown(pos, 0f, GroundGroups) != null) rsub = RopeSub.Drop;
            return 0;
        }
        if (rsub is RopeSub.Up or RopeSub.Down && ropeStepT >= 0)
        {
            ropeStepT += dt;
            float r = Mathf.Min(ropeStepT / ropeStepDur, 1f);
            step = MoveConfig.RopeStep * (r - ropeStepPrev);
            ropeStepPrev = r;
            if (r >= 1f) ropeStepT = -1;
        }
        if (rsub == RopeSub.Up)
        {
            var next = Climbs.FindRope(pos, 1, MoveConfig.RopeNextUp);
            if (next == null)
            {
                if (pos.Y + step > ropeBase.Y + MoveConfig.RopeGrip) { rsub = RopeSub.Idle; ropeStepT = -1; }
            }
            else SetRope(next);
        }
        else if (rsub == RopeSub.Down)
        {
            var next = Climbs.FindRope(pos, 2, MoveConfig.RopeNextDown);
            if (next == null)
            {
                if (pos.Y - step < ropeBase.Y) { Enter(MoveState.Fall); return 0; }
            }
            else SetRope(next);
        }
        return step;
    }

    void SetRope(Climbables.Climb r)
    {
        if (r == null || r == rope) return;
        rope = r;
        ropeBase = r.Position;
    }

    /// <summary>StateRope::MoveAlongRope.</summary>
    void RopeMove(float dz, float turn)
    {
        var target = GlobalPosition;
        if (rsub == RopeSub.Up) target.Y += dz;
        else if (rsub == RopeSub.Down) target.Y -= dz;
        else if (rsub == RopeSub.Drop)
        {
            target.Y -= dz;
            Enter(MoveState.Fall);
        }
        if (turn != 0)
        {
            var p = RopePoint(target.Y);
            target.X = p.X;
            target.Z = p.Z;
            yawDeg = FixRotZ(targetYawDeg = -Mathf.RadToDeg(ropeAngle));   // vfunc_21 (statemanager.cpp:1299, :1507)
        }
        if (target != GlobalPosition && !Overlaps(target)) GlobalPosition = target;
    }

    /// <summary>EndOfSequence of the turn and the take: back to the idle hands. A climb cycle's own end is <see cref="RopeCycleStopped"/>.</summary>
    void RopeSequenceEvents()
    {
        if (ropeEndDone || !ropePass.Ended(Anim)) return;
        if (CurrentAnim != Anims?.Name(Act.PoleTurn) && CurrentAnim != Anims?.Name(Act.PoleTake)) return;
        ropeEndDone = true;
        rsub = RopeSub.Idle;
    }

    /// <summary>The rope sequence's EndOfSequence: a clamp's end, a loop's first pass (Pole_Turn_A is a LOOP kf, and the
    /// turn still returns to the idle at its first end).</summary>
    SequencePass ropePass;
    float ropeCycleT, ropeCycleLen;   // the climb cycle's time, and when the next may start

    /// <summary>EndOfSequence of a climb cycle (sub 0x36, StopAnimation) and vfunc_3's next one with the key still held, two of the
    /// original's frames later as on the ladder (<see cref="MoveConfig.LadderCycleGap"/>): 150 units in 0.433 s.</summary>
    /// <returns>whether the hands' sequence is a stopped climb cycle</returns>
    bool RopeCycleStopped()
    {
        if (CurrentAnim != Anims?.Name(Act.PoleUp) && CurrentAnim != Anims?.Name(Act.PoleDown)) return false;
        if (ropeEndDone) return true;
        if (rsub is not (RopeSub.Up or RopeSub.Down) || ropeCycleT < ropeCycleLen - 1e-4f) return false;
        rsub = moveDir.Y > 0 ? RopeSub.Up : moveDir.Y < 0 ? RopeSub.Down : RopeSub.Ended;
        return ropeEndDone = true;
    }

    void RopeAnimation()
    {
        bool ended = ropeEndDone, stopped = RopeCycleStopped();
        // what a frame ran past the cycle's end belongs to the next cycle
        float over = stopped && !ended ? Mathf.Max(ropeCycleT - ropeCycleLen, 0) : 0;
        // StateRope::vfunc_9
        Act? a = rsub switch
        {
            RopeSub.Idle => Act.PoleIdle,
            RopeSub.Up => Act.PoleUp,
            RopeSub.Down => Act.PoleDown,
            RopeSub.Turn => Act.PoleTurn,
            RopeSub.Take => Act.PoleTake,
            _ => null,
        };
        if (a == null) return;
        string name = Anims?.Name(a.Value);
        if (name == null || (name == CurrentAnim && !stopped)) return;
        // NiActorManager::Update plays a running transition to its end before the next sequence starts (NiActorManager.cpp:452-775):
        // the first pull waits for the hands' blend into the idle
        if (blendHold >= 0 && !stopped) return;
        if (SkillSequencePlaying() || !Anim.HasAnimation(name)) return;
        PlaySequence(name, 1f, restart: stopped, forced: stopped);   // a stopped sequence leaves nothing to blend from
        ropeEndDone = false;
        ropePass.Start();
        if (a is not (Act.PoleUp or Act.PoleDown)) return;
        // TextKeyEvent: the "begin" key of a climb cycle, at its first frame, starts the 400 ms step also while the blend holds that frame
        ropeCycleT = ropeStepT = over;
        ropeStepPrev = 0;
        ropeStepDur = MoveConfig.RopeStepTime;
        ropeCycleLen = Mathf.Max(blendHold, 0) + (float)Anim.CurrentAnimationLength + MoveConfig.LadderCycleGap;
    }
}
