using System;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Act = Ms2Godot.Movement.ActionAnims.Act;

namespace Ms2Godot;

/// <summary>
/// The own pc's StateMicroGameCoupleDance (0x45, client/ms2/statemicrogame.cpp:707-1215):
/// entered by MicrogameManager with the partner's object id (sub 0xa9 waiting); DanceStartMessage drives
/// sub 0xaa -> 0xab -> 0xac (picker), DanceAnswerMessage drives 0xad -> 0xae -> 0xaf (stage result) -> next stage or
/// 0xb0 (finish) -> 0xb1 (done, opens event dialog and leaves to Idle). Each frame faces the partner, checks partner
/// state (FUN_140b89ed0), advances deadlines, plays the step's sequence or idle, and leaves cleanly on exit, hit (vfunc_6),
/// death, field change, or move in sub 0xb1 (vfunc_8).
/// </summary>
public partial class Player
{
    /// <summary>The state's data and stage machine (StateMicroGameCoupleDanceData and m_n10).</summary>
    public readonly MicroGameCoupleDanceState Dance = new();

    /// <summary>CGameEventValueCoupleDance::Get(): the running couple dance event context, null without one.</summary>
    public Func<CoupleDanceEvent> DanceEvent;
    /// <summary>Raised when a dance transition wants a HUD update (ShowMessage, ShowStageMessage, ShowPicker, HidePicker, OpenEventDialog).</summary>
    public event Action<DanceStepUi> DanceUi;
    /// <summary>StateMicroGameCoupleDance::vfunc_5 (@0x140b88c50): state exited (picker hidden, manager back to idle).</summary>
    public event Action DanceLeft;

    /// <summary>vfunc_59(0x45, new StateMicroGameCoupleDanceData(partner), sub, 0), then vfunc_4 (@0x140b88bb0).</summary>
    public void EnterDance(int partnerObjectId, int sub)
    {
        if (DeadFlag || RideeRefuses(MicroGameCoupleDanceState.StateId)) return;
        CancelSkillSequence();
        StopInteractAnim();
        Enter(MoveState.MicroGameCoupleDance);
        Dance.Enter(partnerObjectId, sub);
        if (Net.LiveSession.LiveCheck) GD.Print($"dance: enter partner {partnerObjectId} sub 0x{sub:x}");
    }

    /// <summary>StateMicroGameCoupleDance::FUN_140b89510 (@0x140b89510): start the dance stage machine.</summary>
    public void StartDance(IReadOnlyList<ushort> stages)
    {
        if (State != MoveState.MicroGameCoupleDance || !Dance.Active) return;
        if (!Dance.Start(stages, DanceEvent?.Invoke(), (uint)Time.GetTicksMsec(), out var ui))
        {
            LeaveDance();
            return;
        }
        if (ui.Kind != DanceUiKind.None) DanceUi?.Invoke(ui);
    }

    /// <summary>StateMicroGameCoupleDance::FUN_140b89880 (@0x140b89880): apply server answer for the current stage.</summary>
    public void AnswerDance(int stage, bool good, int dance, int partnerDance)
    {
        if (State != MoveState.MicroGameCoupleDance || !Dance.Active) return;
        if (!Dance.Answer(stage, good, dance, partnerDance, DanceEvent?.Invoke(), (uint)Time.GetTicksMsec(), out var ui))
        {
            LeaveDance();
            return;
        }
        if (ui.Kind != DanceUiKind.None) DanceUi?.Invoke(ui);
    }

    /// <summary>Leaves StateMicroGameCoupleDance to StateIdle (vfunc_59(1, 0, 0, 0)).</summary>
    public void LeaveDance()
    {
        if (State != MoveState.MicroGameCoupleDance) return;
        Enter(MoveState.Idle);
    }

    /// <summary>StateMicroGameCoupleDance::vfunc_5 (@0x140b88c50).</summary>
    void DanceExit()
    {
        Dance.Exit();
        DanceLeft?.Invoke();
    }

    /// <summary>
    /// StateMicroGameCoupleDance::vfunc_3 (@0x140b88c90), vfunc_8 (@0x140b89040), vfunc_9 (@0x140b89160),
    /// and EndOfSequence (@0x140b88f30).
    /// </summary>
    void DanceUpdate(bool hasInput, float dt)
    {
        kVel = Vector3.Zero;
        if (Dance.Sub == MicroGameCoupleDanceState.SubDone && hasInput)
        {
            Enter(MoveState.Walk);
            return;
        }
        var partner = CouplePartner?.Invoke(Dance.Partner);
        if (!Dance.PartnerValid(partner?.StateId))
        {
            LeaveDance();
            return;
        }
        if (partner is { } p)
        {
            var feet = new System.Numerics.Vector3(GlobalPosition.X, -GlobalPosition.Z, GlobalPosition.Y);
            targetYawDeg = Ms2.Net.Replay.RemotePcStates.RpsFacing(feet, p.Position);
        }
        bool leave = Dance.Tick((uint)Time.GetTicksMsec(), DanceEvent?.Invoke(), out var ui);
        if (ui.Kind != DanceUiKind.None) DanceUi?.Invoke(ui);
        if (leave)
        {
            LeaveDance();
            return;
        }
        if (string.IsNullOrEmpty(Dance.Action))
        {
            if (PlayAct(InBattle ? Act.BattleIdle : Act.Idle)) RestFace();
            return;
        }
        // the event's names are the body's sequence names: PlayAnimation(m_str) with no emotion table (:811)
        PlayEmotion(Dance.Action, false);
        if (EmotionSequenceEnded(dt) && Anims?.Sequence(Dance.Action) == CurrentAnim)
            Dance.OnSequenceEnded(Dance.Action);
    }
}
