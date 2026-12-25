using Godot;
using Ms2Godot.Movement;
using Act = Ms2Godot.Movement.ActionAnims.Act;

namespace Ms2Godot;

/// <summary>
/// StateDash (state 0x14): a 20 m/s rush along the facing that falls with gravity and ends in a skid. No key
/// starts it in the client: the server's state sync or a skill puts the actor in it, so <see cref="StartDash"/> is
/// the entry point here.
/// </summary>
public partial class Player
{
    // StateDash m_n10: 0x1d rushing, 0x1e past the dash distance, 0x1f landing skid
    enum DashSub { Rush = 0x1d, Far = 0x1e, Skid = 0x1f }
    DashSub dsub;
    Vector3 dashFrom;
    float dashT, dashStop;                // the time to the speed's fall (below 0: at full speed till then), and how long it falls (0: never)
    bool dashSkidding, dashGround;
    const float DashFrame = 1f / FrameRate.Reference;

    /// <summary>The dash stands: its speed fell to 0. StateDash::vfunc_3 moves by vfunc_68 only until the stop timer is out
    /// (state.cpp:1837-1846), so no gravity either: over an edge the body hangs until the sequence ends.</summary>
    bool DashStands => State == MoveState.Dash && dsub == DashSub.Skid && dashStop > 0 && dashT >= dashStop - DashFrame / 2;

    /// <summary>The time at full speed that covers what the dash covers from <paramref name="t"/> on in <paramref name="dt"/>. Once
    /// the timer runs, the original sets 20 * (1 - ratio) before each move (state.cpp:1842), so its path at 60 frames a second is
    /// a stair; this is the parabola through its frames, the same at every frame rate.</summary>
    float DashWay(float t, float dt)
    {
        if (dashStop <= 0) return dt;                                           // no stop key: full speed to the end (:1838-1840)
        float Fallen(float at)
        {
            at = Mathf.Clamp(at, 0, dashStop - DashFrame / 2);
            return at - at * (at + DashFrame) / (2 * dashStop);
        }
        return Mathf.Max(Mathf.Min(t + dt, 0) - Mathf.Min(t, 0), 0) + Fallen(t + dt) - Fallen(t);
    }

    /// <summary>StateDash::vfunc_4: the dash speed along the facing; any jump stops.</summary>
    public void StartDash()
    {
        if (RideeRefuses(0x14) || State is MoveState.Ladder or MoveState.Rope or MoveState.Climb or MoveState.Hold) return;   // riding: no 0x14 in the ridee; StateHold::vfunc_8 takes only the jump key
        jumping = false;
        Enter(MoveState.Dash);
        baseSpeed = MoveConfig.DashSpeed;
        dsub = DashSub.Rush;
        dashFrom = GlobalPosition;
        dashSkidding = false;
        // started on the ground it skids after its first step (vfunc_3 comes before vfunc_9, so the rush sequence never shows): that
        // step, the skid sequence's blend and the frame the timer starts in are at full speed
        dashGround = Grounded;
        float stop = Anims?.TextKey(Anims.Name(Act.JumpDashLand), "stop") ?? -1;
        dashStop = stop > DashFrame ? stop : 0;
        dashT = dashGround ? -(2 * DashFrame + SkidBlend()) : 0;
        kVel = Forward * RatedSpeed(baseSpeed);
    }

    void DashUpdate(Vector2 input, bool upPressed, float dt)
    {
        // StateDash::vfunc_8: in the rush a held up key takes a ladder, a pressed one a rope (kind 0)
        if (dsub == DashSub.Rush && input.Y > 0 && (TryLadder(3) || (upPressed && TryRope(1)))) return;
        // every sub moves by vfunc_95 (state.cpp:1815, :1833, :1839, :1843)
        kVel = Forward * RatedSpeed(MoveConfig.DashSpeed);
        if (dt > 0 && (dsub == DashSub.Skid || dsub == DashSub.Rush && dashGround)) kVel *= DashWay(dashT, dt) / dt;
    }

    /// <summary>The blend into the skid's sequence from the one that plays.</summary>
    float SkidBlend()
    {
        string land = Anims?.Name(Act.JumpDashLand);
        if (land == null) return 0;
        var tr = Anims.Transition(CurrentAnim, land) ?? Anims.DefaultTransition;
        return tr is { Type: Ms2.Formats.Model.KfmFile.TransitionType.Blend } ? tr.Duration : 0;
    }

    /// <summary>StateDash::vfunc_3 after the move: the stop checks and the skid's falling speed.</summary>
    void DashAfterMove(Vector3 before, float dt)
    {
        var moved = GlobalPosition - before;
        moved.Y = 0;
        switch (dsub)
        {
            case DashSub.Rush:
                // the client's stop test is 2 units per frame at its 60 fps (a blocked rush): kept per 60 fps frame of dt
                if (moved.Length() < MoveConfig.DashMinStep * FrameRate.Frames(dt)) { Enter(MoveState.Idle); return; }
                if (dashGround) dashT += dt;
                if (Grounded) { DashSkid(); return; }                         // FUN_141671a30, IsOnGround
                dashGround = false;                                             // over an edge in its first step: a dash in the air
                var d = GlobalPosition - dashFrom;
                d.Y = 0;
                if (d.Length() >= MoveConfig.DashDistance) dsub = DashSub.Far;
                break;
            case DashSub.Far:
                if (Grounded) DashSkid();
                break;
            case DashSub.Skid:
                // the stop timer runs to the sequence's "stop" key; the fall timer goes on while the body hangs
                if (DashStands && fallTimerRunning) airTime += dt;
                dashT += dt;
                if (CurrentAnim != Anims?.Name(Act.JumpDashLand) || SequenceEnded(dt)) Enter(MoveState.Idle);
                break;
        }
    }

    /// <summary>
    /// The skid (m_n10 = 0x1f). StateDash::vfunc_9 (0x1417c0180, state.cpp:1855-1861) on the first frame animation 7 is not
    /// current: PlayAnimationById(7), vfunc_93(true) (the ground material refresh, with no StateLand ray) and PlayEffects
    /// "land". A transition that runs is not cut short by the next one (NiActorManager.cpp:452-775), so the stop timer, armed when
    /// the sequence is activated (StateDash::AnimActivated), waits for the rest of the rush sequence's blend. The frame it is
    /// armed in is at full speed too.
    /// The original keeps the last dash's timer until then (only its start sets it), so there every dash after the first stands still
    /// during the blend; ours goes on, as the first one does.
    /// </summary>
    void DashSkid()
    {
        dsub = DashSub.Skid;
        dashSkidding = true;
        ground.Refresh(OnOrAboveGround);
        Landed?.Invoke();
        if (!dashGround)
            dashT = -(DashFrame + (CurrentAnim != null && CurrentAnim == Anims?.Name(Act.JumpDashDown) ? Mathf.Max(blendHold, 0f) : 0f));
        PlayAct(Act.JumpDashLand, restart: true);
    }

    void DashAnimation()
    {
        if (dsub != DashSub.Skid) PlayAct(Act.JumpDashDown);
    }

    /// <summary>StateDash::vfunc_5: back to the run speed.</summary>
    void DashExit()
    {
        baseSpeed = MoveConfig.RunSpeed;
        kVel = Vector3.Zero;
        dashSkidding = false;
    }
}
