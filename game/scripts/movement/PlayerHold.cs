using System;
using Godot;
using Ms2.Net.Replay;
using Act = Ms2Godot.Movement.ActionAnims.Act;

namespace Ms2Godot;

/// <summary>
/// The own pc's StateHold (0x20, stateholddata.cpp:146-501) with its StateHoldData: ResponseRide mode 3 puts the own pc on
/// another player's mount seat (target = the owner, node = the seat's rideBone). Other players' holds are
/// <see cref="RemotePcStates"/>.
/// The hold attack (feature 0xae) from a hold on an npc is <see cref="Ms2.Ui.Skills.HoldAttack"/> (the press in the HUD,
/// the attached skill state in PlayerSkill.cs).
/// A hold entered without data (StateHold::vfunc_4's vfunc_59(1), stateholddata.cpp:165-168) has no port: the four
/// vfunc_59(0x20) calls in the client each pass a new StateHoldData (mypc.cpp:3448/:3463, actionkeyobject.cpp:2273/:2276,
/// scenestategame.cpp:12083/:12086, stateskill.cpp:2815/:2818), so the branch is never reached.
/// </summary>
public partial class Player
{
    /// <summary>The held actor of the field by object id and node name (WorldService::FUN_141bd1200, FUN_1416757c0).</summary>
    public Func<int, string, HoldTarget> HoldLookup;

    /// <summary>A PC's ridee's marker carry by the PC's object id (GetRidee's PCBase m_unk_ae0 / m_posAE8), null without a
    /// ridee: what StateHold::vfunc_3 copies to the own pc on a seat (FUN_14166ebf0).</summary>
    public Func<int, Ms2.Ui.PlatformCarry> HoldRideeCarry;

    /// <summary>StateHold::FUN_1417ccd50 (@0x1417ccd50, stateholddata.cpp:399-414) at entry on a PC with a ridee:
    /// CameraMgr::SetTarget(the ridee, 1). The argument is the PC's object id.</summary>
    public event Action<int> HoldCameraOnRidee;

    /// <summary>CameraMgr::SetTarget(the own pc, 1): MyPC::SendRequestRideMode4 (mypc.cpp:3621-3626) as the hold is left with
    /// the camera on the ridee, and ResponseRide modes 4 / 5 for the held owner (scenestategame.cpp:12096-12112).</summary>
    public event Action HoldCameraOwn;

    /// <summary>StateHold::vfunc_5 left the hold while the camera was on the ridee: SendRequestRideMode4.</summary>
    public event Action HoldLeft;

    /// <summary>The global client's use of the glider item as the hold on this npc ends (true: by the state itself, not the action
    /// key): true when the item was used, no jump then.</summary>
    public Func<int, bool, bool> HoldItemUse;

    bool HoldItemUsed(in HoldTarget t, bool ownExit) =>
        t.Kind == HoldKind.Npc && HoldItemUse != null && HoldItemUse(t.NpcId, ownExit);

    /// <summary>StateHoldData's skill (0x1312d1f, stateholddata.cpp:108).</summary>
    public const int HoldSkillId = 20000031;

    int holdTargetId;
    string holdNode = "";
    float holdEntryYaw;                   // StateHold m_kDir (vfunc_20 at entry)
    bool holdCameraOnRidee;               // the camera target is not the own pc (m_bRiding set at entry, until modes 4 / 5)

    /// <summary>MyPC::FUN_14152e060: the held actor's id while in the hold, else 0.</summary>
    public int HoldTargetId => State == MoveState.Hold ? holdTargetId : 0;

    /// <summary>The held node's name while in the hold (StateHoldData m_strTargetName), else null.</summary>
    public string HoldNode => State == MoveState.Hold ? holdNode : null;

    /// <summary>
    /// ResponseRide mode 3 for the own pc (scenestategame.cpp:12073-12087): vfunc_59(0x20) with StateHoldData{owner, the
    /// seat's rideBone}. StateHold::vfunc_4 (@0x1417cbcb0, stateholddata.cpp:161-185): StopJump; m_bRiding = the target
    /// has a ridee (FUN_1417ccd50, which also moves the camera there); SendRequestCube with a held item; the entry
    /// position and direction kept; the hit report and collision flags cleared.
    /// </summary>
    public void HoldOn(int targetId, string node)
    {
        if (DeadFlag) return;                               // PC::vfunc_124 (pc.cpp:1199): only Dead / Revival
        if (RideeRefuses(0x20)) return;                     // riding: the ridee has no StateHold (pcbase.cpp:1107-1110)
        CancelSkillSequence();                              // the vfunc_59 leaves StateSkill (State::vfunc_5): the own cast ends
        holdTargetId = targetId;
        holdNode = node ?? "";
        Enter(MoveState.Hold);
        StopJump();
        Velocity = Vector3.Zero;
        var t = HoldLookup?.Invoke(targetId, holdNode) ?? default;
        holdCameraOnRidee = t.Kind == HoldKind.Pc && t.HasRidee;
        if (holdCameraOnRidee) HoldCameraOnRidee?.Invoke(targetId);
        FieldShadows.SetShadowEnabled(this, false);         // vfunc_31(false)
        HeldStateEntered?.Invoke(Ms2.Ui.HeldItemState.Hold);
        holdEntryYaw = yawDeg;
        ClearHitReport();
    }

    /// <summary>HoldAction::vfunc_2 in StateHold (actionkeyobject.cpp:2263-2264): vfunc_59(6, 0, 0, 0), StateJump sub 0 with no
    /// move direction.</summary>
    public void HoldLetGo()
    {
        if (State != MoveState.Hold) return;
        if (HoldItemUsed(HoldLookup?.Invoke(holdTargetId, holdNode) ?? default, false)) return;
        StartJump(Vector3.Zero, false, 0);
    }

    /// <summary>ReleasePCAction::vfunc_2 with a player kept (actionkeyobject.cpp:2439-2442): MyPC::SendRequestRideMode4
    /// (mypc.cpp:3621-3627), CameraMgr::SetTarget(the own pc, 1) then RequestRide mode 4; the camera is back, so the hold's
    /// exit sends no second one.</summary>
    public void HoldRideLeave()
    {
        if (State != MoveState.Hold) return;
        holdCameraOnRidee = false;
        HoldCameraOwn?.Invoke();
        HoldLeft?.Invoke();
    }

    /// <summary>ResponseRide modes 4 / 5 for the hold's owner (scenestategame.cpp:12099-12112): SetTarget(the own pc, 1) while
    /// the own pc holds on to that owner (MyPC::FUN_14152e060), so leaving the hold sends no mode 4.</summary>
    public void HoldCameraBack(int ownerId)
    {
        if (ownerId == 0 || HoldTargetId != ownerId) return;
        holdCameraOnRidee = false;
        HoldCameraOwn?.Invoke();
    }

    /// <summary>
    /// StateHold::vfunc_5 (@0x1417cbe70, stateholddata.cpp:188-201): StopJump, the entry direction back (vfunc_21(m_kDir)),
    /// FUN_141676060(pos) (the fall start when none is kept), and SendRequestRideMode4 while the camera is not on the own
    /// pc. The global client is done after the direction on a Mushking Royale field (IsSurvivalField): no fall start, and the
    /// camera stays where it is without a mode 4.
    /// </summary>
    void HoldExit()
    {
        StopJump();
        FieldShadows.SetShadowEnabled(this, true);          // vfunc_31(true)
        yawDeg = FixRotZ(targetYawDeg = holdEntryYaw);   // vfunc_21 (stateholddata.cpp:193)
        if (OnSurvivalGround) return;
        if (float.IsNaN(fallStartY)) fallStartY = GlobalPosition.Y;
        // the request is not sent by the load's entry (LoadEnter): the old body is dropped without this vfunc_5
        if (holdCameraOnRidee) { holdCameraOnRidee = false; HoldCameraOwn?.Invoke(); if (!loadEntry) HoldLeft?.Invoke(); }
    }

    /// <summary>
    /// StateHold::vfunc_8 (@0x1417cc440, stateholddata.cpp:251-274), then vfunc_3 (@0x1417cbfa0, :204-248). The input: no
    /// velocity; the jump key (0x493e1) pressed leaves for StateJump sub 0 with the move direction, unless the held PC has
    /// a ridee (MyPC::FUN_141527960). The placement: a lost node or target, or a dead target, falls back to StateJump sub
    /// 0x22 (m_nFallbackState 6, m_nFallbackSub); a PC target puts the pc on its ridee's seat (Ridee::FUN_1417083a0) and
    /// stays put without one; a ridee target leaves it; any other actor puts it on the node (its rotation only when the
    /// Euler angles are unique).
    /// </summary>
    void HoldUpdate(Vector3 dir, bool hasInput, bool jumpPressed)
    {
        kVel = Vector3.Zero;
        var t = HoldLookup?.Invoke(holdTargetId, holdNode) ?? default;
        if (jumpPressed && !(t.Kind == HoldKind.Pc && t.HasRidee))
        {
            if (HoldItemUsed(t, true)) return;
            StartJump(dir, hasInput, 0);
            return;
        }
        if (!t.HasNode || t.Kind == HoldKind.None || t.Dead)
        {
            if (HoldItemUsed(t, true)) return;
            StartJump(Vector3.Zero, false, 0x22);
            return;
        }
        if (t.Kind == HoldKind.Pc)
        {
            if (!t.HasSeat) return;
            if (!RemotePcStates.EulerZ(t.SeatRow0, out float z)) z = 0f;     // the non-unique branch sets z to 0
            HoldPlace(t.SeatPosition, z * -57.2957764f, t.SeatRow0, t.SeatRow1, t.SeatRow2);   // vfunc_21(kAngles) either way
            // FUN_14166ebf0: the ridee's place on what it stands on; the global client's hold (@gms 0x140c697e0) does not copy it
            if (!Gms2Data && HoldRideeCarry?.Invoke(holdTargetId) is { } rideeCarry) carry.CopyFrom(rideeCarry, Platforms);
            return;
        }
        if (t.Kind == HoldKind.Ridee) return;
        HoldPlaceOnNode(t);
    }

    /// <summary>vfunc_19(the node's world translation), and vfunc_21(ToEulerAnglesXYZ of its world rotation times
    /// -57.2957764) only when the angles are unique, else the body keeps its rotation (StateGrabTarget::vfunc_3,
    /// statedatagrabtarget.cpp:134-141; StateHold::vfunc_3, stateholddata.cpp:233-238; the attached cast,
    /// stateskill.cpp:3204-3209).</summary>
    void HoldPlaceOnNode(in HoldTarget t)
    {
        if (RemotePcStates.EulerZ(t.NodeRow0, out float z)) HoldPlace(t.NodePosition, z * -57.2957764f, t.NodeRow0, t.NodeRow1, t.NodeRow2);
        else { GlobalPosition = new Vector3(t.NodePosition.X, t.NodePosition.Z, -t.NodePosition.Y); targetYawDeg = yawDeg; }
    }

    /// <summary>
    /// vfunc_19 (the feet, MS2 axes) and vfunc_21 with the rotation's Euler angles: the yaw is the Z angle
    /// (<paramref name="rotZ"/>, degrees) and the body takes the whole rotation (rows <paramref name="r0"/> to
    /// <paramref name="r2"/>, MS2 axes), the x and y angles too, until the next state (GameObject::vfunc_21 sets all three
    /// of m_pos34, gameobject.cpp:417). The body's Godot rotation is the MS2 one in Godot axes (as the furniture's).
    /// </summary>
    void HoldPlace(System.Numerics.Vector3 feet, float rotZ, System.Numerics.Vector3 r0, System.Numerics.Vector3 r1, System.Numerics.Vector3 r2)
    {
        GlobalPosition = new Vector3(feet.X, feet.Z, -feet.Y);
        yawDeg = FixRotZ(targetYawDeg = rotZ);   // PCBase::vfunc_21 (pcbase.cpp:930-936): a fixed Z replaces kAngles.z
        if (yawDeg != rotZ)
        {
            RemotePcStates.EulerXYZ(r0, r1, r2, out var angles);
            angles.Z = yawDeg / -57.2957764f;
            (r0, r1, r2) = RemotePcStates.FromEulerXYZ(angles);
        }
        var m = new Basis(new Vector3(r0.X, r1.X, r2.X), new Vector3(r0.Y, r1.Y, r2.Y), new Vector3(r0.Z, r1.Z, r2.Z));
        nodeTurnRotation = (Ms2ToGodot * m * GodotToMs2).Orthonormalized().GetRotationQuaternion();
        nodeTurn = true;
    }

    bool nodeTurn;                        // the body has a node's whole rotation (HoldPlace), not only its yaw
    Quaternion nodeTurnRotation;
    static readonly Basis GodotToMs2 = new(new Vector3(1, 0, 0), new Vector3(0, 0, 1), new Vector3(0, -1, 0));   // (x, y, z) -> (x, -z, y)
    static readonly Basis Ms2ToGodot = GodotToMs2.Transposed();

    /// <summary>StateHold::vfunc_9 (@0x1417cc5a0, stateholddata.cpp:277-374): the held npc 0xa7e02a plays "Ride_Idle_U",
    /// the npcs 0xadf341 / 0xadf342 "Idle_A", a PC target its mount's passenger sequence at the ridee's speed, any other
    /// actor HOLD_IDLE (0x3e).</summary>
    void HoldAnimation()
    {
        var t = HoldLookup?.Invoke(holdTargetId, holdNode) ?? default;
        if (t.Kind == HoldKind.None) return;
        if (t.Kind == HoldKind.Npc)
        {
            if (t.NpcId == 0xa7e02a) { HoldSequence("Ride_Idle_U", 1f); return; }
            if (t.NpcId == 0xadf341 || t.NpcId == 0xadf342) { HoldSequence("Idle_A", 1f); return; }
        }
        else if (t.Kind == HoldKind.Pc)
        {
            if (t.HasSeat) HoldSequence(StateRideAnim.ForPassenger(t.RideeState, t.RideeSub, t.RideeSpIdle, t.Seat), t.RideeAnimSpeed);
            return;
        }
        PlayAct(Act.HoldIdle);
    }

    void HoldSequence(string name, float speed)
    {
        var key = Anims?.Sequence(name);
        if (key != null && key != CurrentAnim) PlaySequence(key, speed, false);
    }
}
