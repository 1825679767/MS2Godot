using System;
using Godot;
using Ms2.Ui;

namespace Ms2Godot;

/// <summary>
/// The local player's StateHomemade (PC state 0x37, client/ms2/statehomemade.cpp:151-399):
/// plays Object_React_C (0x8f) / Breed_End_A (0x90) / Breed_End_B (0x91) / Breed_Idle_A (other), starts casting bar
/// 0x4e72 with MasteryReduce.Apply(HarvestDuration) and s_action_harvesting on sub 0x8f, sends FunctionCube mode 4
/// on enter and mode 5 on casting completion (GMS2: one mode 4 per cube on enter, none on end), cancels on movement
/// (vfunc_8 -> Walk), hit (vfunc_7 -> vfunc_5), death, field change or relogin, and ends on animation end for
/// sub != 0x8f (EndOfSequence).
/// </summary>
public partial class Player
{
    public readonly HomemadeState Homemade = new();

    /// <summary>Raised on entering StateHomemade (vfunc_4): starts casting bar and sends mode 4 for sub 0x8f.</summary>
    public event Action<int> HomemadeEntered;
    /// <summary>Raised when casting completes (vfunc_3 m_n48 != 0): cancels bar and sends mode 5 before returning to Idle.</summary>
    public event Action HomemadeCompleted;
    /// <summary>Raised on any exit from StateHomemade (vfunc_5): cancels casting bar and clears state.</summary>
    public event Action HomemadeExited;

    /// <summary>CHomemadeCubeObject::vfunc_8 (@0x141228810) and CFunctionCubeService::FUN_14122f270 cases 9/10:
    /// enters StateHomemade (0x37) with sub 0x8e (feed), 0x8f (harvest), 0x90 (success), or 0x91 (fail).</summary>
    public bool EnterHomemade(int sub)
    {
        if (DeadFlag || RideeRefuses(HomemadeState.StateId)) return false;
        if (State == MoveState.Homemade && sub == HomemadeState.SubHarvest && Homemade.Sub == HomemadeState.SubHarvest) return false;
        CancelSkillSequence();
        StopInteractAnim();
        HeldStateEntered?.Invoke(HeldItemState.Homemade);        // StateHomemade::vfunc_4 (statehomemade.cpp:157-159)
        Enter(MoveState.Homemade);
        emotionLeft = -1;
        PlayEmotion(HomemadeState.ActionAnimation(sub), true);
        HomemadeEntered?.Invoke(sub);
        if (Net.LiveSession.LiveCheck) GD.Print($"homemade: enter sub 0x{sub:x} anim {HomemadeState.ActionAnimation(sub)}");
        return true;
    }

    /// <summary>Leaves StateHomemade to Idle (vfunc_59(1, 0, 0, 0)).</summary>
    public void LeaveHomemade()
    {
        if (State == MoveState.Homemade) Enter(MoveState.Idle);
    }

    /// <summary>StateHomemade::vfunc_5 (@0x140ca4930): cancels casting bar and resets state.</summary>
    void HomemadeExit()
    {
        emotionLeft = -1;
        HomemadeExited?.Invoke();
    }

    /// <summary>
    /// StateHomemade::vfunc_3 (@0x140ca49d0), vfunc_8 (@0x140ca4ad0), and EndOfSequence (@0x140ca4d50):
    /// zero velocity; on casting finished, raises HomemadeCompleted and enters Idle; on cast cancel, enters Idle;
    /// on move input, enters Walk; when a non-0x8f sequence (0x90/0x91 finish anim) is absent or ends, enters Idle
    /// (STILL-OPEN: slot-9 auto-harvest badge -> 0x92).
    /// </summary>
    void HomemadeUpdate(bool hasInput, float dt)
    {
        kVel = Vector3.Zero;
        if (Homemade.CastFinished)
        {
            HomemadeCompleted?.Invoke();
            Enter(MoveState.Idle);
            return;
        }
        if (Homemade.CastCancelled)
        {
            Enter(MoveState.Idle);
            return;
        }
        if (hasInput)
        {
            Enter(MoveState.Walk);
            return;
        }
        if (Homemade.Sub != HomemadeState.SubHarvest && (emotionLeft < 0 || EmotionSequenceEnded(dt)))
            Enter(MoveState.Idle);
    }
}
