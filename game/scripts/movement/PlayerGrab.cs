using System;
using Godot;
using Ms2.Net.Replay;
using Act = Ms2Godot.Movement.ActionAnims.Act;

namespace Ms2Godot;

/// <summary>
/// The own pc's StateGrabTarget (0x2b, statedatagrabtarget.cpp:71-183) with its StateDataGrabTarget: a grabbing hit
/// (PC::FUN_1416538d0) holds the own pc on a grab node of the record's owner until SkillDamage mode 7 lets it go, or the
/// grabber is gone, dead or stunned. Other players' grabs are <see cref="RemotePcStates"/>.
/// </summary>
public partial class Player
{
    /// <summary>The grabber of the field by object id with its grab node (WorldService::FUN_141bd1200, FUN_1416758a0).</summary>
    public Func<int, string, HoldTarget> GrabLookup;

    int grabTargetId;
    string grabNode = "";
    float grabEntryYaw;                   // StateGrabTarget m_kDir (vfunc_20 at entry)
    bool grabPlaced;                      // this frame's vfunc_3 found the node (and so plays STUN)

    /// <summary>StateDataGrabTarget m_nTarget while in StateGrabTarget, else 0.</summary>
    public int GrabTargetId => State == MoveState.Grab ? grabTargetId : 0;

    /// <summary>
    /// PC::FUN_1416538d0's vfunc_59(0x2b, StateDataGrabTarget{<paramref name="grabberId"/>, <paramref name="node"/>}).
    /// StateGrabTarget::vfunc_4 (@0x141024430, statedatagrabtarget.cpp:83-106): StopJump, the shadow off (vfunc_31(false)),
    /// SendRequestCube with a held item, the entry position and direction kept, the hit report and collision flags
    /// cleared.
    /// </summary>
    public void GrabOn(int grabberId, string node)
    {
        if (DeadFlag) return;                               // PC::vfunc_124 (pc.cpp:1199): only Dead / Revival
        if (RideeRefuses(0x2b)) return;                     // riding: FUN_1416538d0 does not grab (IsRiding)
        CancelSkillSequence();                              // the vfunc_59 leaves StateSkill (State::vfunc_5): the own cast ends
        StopInteractAnim();
        grabTargetId = grabberId;
        grabNode = node ?? "";
        Enter(MoveState.Grab);
        StopJump();
        Velocity = Vector3.Zero;
        kVel = Vector3.Zero;
        FieldShadows.SetShadowVisible(this, false);
        HeldStateEntered?.Invoke(Ms2.Ui.HeldItemState.Grab);
        grabEntryYaw = yawDeg;
        ClearHitReport();
    }

    /// <summary>
    /// CSceneStateGame::FUN_14171e860 (@0x14171e860, scenestategame.cpp:7127-7143), SkillDamage mode 7 for the own pc: in
    /// StateGrabTarget held by <paramref name="grabberId"/> (StateGrabTarget::FUN_141024a30), vfunc_59(1): StateIdle.
    /// </summary>
    public bool GrabRelease(int grabberId)
    {
        if (GrabTargetId == 0 || grabTargetId != grabberId) return false;
        Enter(MoveState.Idle);
        return true;
    }

    /// <summary>StateGrabTarget::vfunc_5 (@0x1410245e0, statedatagrabtarget.cpp:109-115): StopJump, the shadow back on, the
    /// entry direction back (vfunc_21(m_kDir)).</summary>
    void GrabExit()
    {
        StopJump();
        FieldShadows.SetShadowVisible(this, true);
        yawDeg = FixRotZ(targetYawDeg = grabEntryYaw);   // vfunc_21 (statedatagrabtarget.cpp:114)
    }

    /// <summary>
    /// StateGrabTarget::vfunc_3 (@0x141024680, statedatagrabtarget.cpp:118-144); vfunc_8 (no input) is empty. A grabber that
    /// is gone, dead or stunned (FUN_1409709b0) drops the pc into StateFall (vfunc_59(5)); with its node found the pc is
    /// turned by the node's world rotation (ToEulerAnglesXYZ times -57.2957764, only when the angles are unique) and put on
    /// the node's world translation; without the node it stays as it is. No move runs: no gravity, no turn.
    /// </summary>
    void GrabUpdate()
    {
        kVel = Vector3.Zero;
        grabPlaced = false;
        var t = GrabLookup?.Invoke(grabTargetId, grabNode) ?? default;
        if (t.Kind == HoldKind.None || t.Dead || t.Stunned)
        {
            Enter(MoveState.Fall);
            return;
        }
        if (!t.HasNode) return;
        HoldPlaceOnNode(t);
        grabPlaced = true;
    }

    /// <summary>StateGrabTarget::vfunc_3's PlayAnimationById(0x28): STUN at the body's rate, not restarted.</summary>
    void GrabAnimation()
    {
        if (grabPlaced) PlayAct(Act.Stun);
    }
}
