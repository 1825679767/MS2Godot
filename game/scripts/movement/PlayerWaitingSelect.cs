using System;
using Godot;
using Ms2.Ui.Hud;
using Act = Ms2Godot.Movement.ActionAnims.Act;

namespace Ms2Godot;

/// <summary>
/// The local player's StateWaitingSelect (state 0xe, client/ms2/statewaitingselect.cpp:52-238, registered at pc.cpp:680):
/// entered by UISceneGameBeautyShop::RestoreFollowCamera (@0x141ac8660, uiscenegame.cpp:538-545) and by Dye Workshop
/// poses (UIItemColoringDialog::PlayDyePose / PreviewItem / FUN_1419af750, uiitemcoloringdialog.cpp:636-664, 820-833,
/// 978-984). Sets state flag 0x10 on enter, plays Equip_Change_Idle_A (0x4d) or a one-shot Equip_Change_*_A sub
/// (0x4c, 0x4e..0x53) returning to 0x4d on EndOfSequence, or weapon stance BATTLE_IDLE (0x55), and clears flag 0x10 on
/// any exit (close, forced close, field change, death).
/// </summary>
public partial class Player
{
    public readonly WaitingSelectState WaitingSelect = new();

    /// <summary>StateWaitingSelect::vfunc_4 (@0x1417ff2e0, statewaitingselect.cpp:166-172): enters state 0xe at sub 0x4d.</summary>
    public bool EnterWaitingSelect()
    {
        if (DeadFlag || RideeRefuses(WaitingSelectState.StateId)) return false;
        if (State == MoveState.WaitingSelect && WaitingSelect.Active) return true;
        CancelSkillSequence();
        StopInteractAnim();
        Enter(MoveState.WaitingSelect);
        AddStateFlags(WaitingSelectState.StateFlag);
        ZeroMotion();
        ApplyWaitingSelectSub(WaitingSelect.Enter());
        return true;
    }

    /// <summary>StateWaitingSelect::vfunc_2 (@0x1417feae0, statewaitingselect.cpp:63-163): switches sub-state while in state 0xe.</summary>
    public bool SetWaitingSelectSub(int sub)
    {
        if (State != MoveState.WaitingSelect || !WaitingSelect.Active) return false;
        var res = WaitingSelect.SetSub(sub, CurrentAnim);
        if (!res.Changed) return false;
        ApplyWaitingSelectSub(res);
        return true;
    }

    /// <summary>Client pattern (uiitemcoloringdialog.cpp:658-660, 824-826, 979-981): enter state 0xe if not already in it, then set sub.</summary>
    public bool EnsureWaitingSelectAndSub(int sub)
    {
        if (State != MoveState.WaitingSelect && !EnterWaitingSelect()) return false;
        return SetWaitingSelectSub(sub);
    }

    /// <summary>UISceneGameBeautyShop::FUN_141ac8710 (@0x141ac8710, uiscenegame.cpp:549-557): sets sub 0x4d (clears battle stance, rests face) and returns to StateIdle.</summary>
    public void LeaveWaitingSelect()
    {
        if (State != MoveState.WaitingSelect) return;
        SetWaitingSelectSub(WaitingSelectState.SubIdle);
        Enter(MoveState.Idle);
    }

    /// <summary>StateWaitingSelect::vfunc_5 (@0x1417ff370, statewaitingselect.cpp:175-180): removes flag 0x10 and zeroes motion.</summary>
    void WaitingSelectExit()
    {
        RemoveStateFlags(WaitingSelectState.StateFlag);
        ZeroMotion();
        WaitingSelect.Exit();
    }

    /// <summary>StateWaitingSelect::vfunc_3 (@0x1417ff3f0, :183-188) and EndOfSequence (@0x1417ff470, :191-208).</summary>
    void WaitingSelectUpdate()
    {
        kVel = Vector3.Zero;
        if (!WaitingSelect.Active) { Enter(MoveState.Idle); return; }
        if (WaitingSelectState.ReturnsToIdleOnEnd(WaitingSelect.Sub) && Anim != null && waitingSelectPass.Ended(Anim))
        {
            var next = WaitingSelect.OnEndOfSequence();
            if (next.Changed) ApplyWaitingSelectSub(next);
        }
    }

    SequencePass waitingSelectPass;

    void ApplyWaitingSelectSub(WaitingSelectState.SubResult r)
    {
        if (!r.Changed) return;
        SetBattleStance(r.BattleStance);
        if (r.Sub == WaitingSelectState.SubWeapon)
        {
            // StateWaitingSelect::vfunc_2(0x55) (statewaitingselect.cpp:127-131): SetEmotion(1), UpdateWeaponAction,
            // PlayAnimationById(1). PC::UpdateWeaponAction (pc.cpp:2838-2874) finds the action of the hands (layer 5, else
            // layer 0) and preloads its combo skill when it changes (PreloadComboSkill, a load only). The own rig already
            // re-resolves that action at every hands change (put-on, put-off, held item: FUN_141656710's UpdateWeaponAction
            // points), so at 0x55 it is the same action and BattleIdle plays from it; nothing else is to port here.
            PlayAct(Act.BattleIdle, restart: false);
            return;
        }
        if (!string.IsNullOrEmpty(r.AnimName) && Anims != null && Anim != null)
        {
            // by the kf's own cycle: Equip_Change_Idle_A loops (Cycle 0), Equip_Change_<Part>_A is clamped (Cycle 2), and its
            // end (EndOfSequence, waitingSelectPass) returns to the idle
            string key = Anims.Sequence(r.AnimName);
            if (key != null && Anim.HasAnimation(key))
            {
                if (r.RestartIfSame || key != CurrentAnim) waitingSelectPass.Start();
                PlaySequence(key, 1f, restart: r.RestartIfSame);
            }
        }
        if (r.RestFace) RestFace();
    }
}
