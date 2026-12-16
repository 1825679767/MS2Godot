using System;
using Godot;
using Ms2.Net.Replay;

namespace Ms2Godot;

/// <summary>
/// The own PC's StatePlayInstrument (state 0x2f, client/ms2/stateplayinstrumentdata.cpp:210-690): plays the instrument's
/// ready / play idle / level 1..4 animations gated by instrument mastery grade, applies MML score tempo speed
/// (instrumentmanager.cpp:1388) and motion events (stateplayinstrumentdata.cpp:591), and exits cleanly on close, fall,
/// displacement &gt; 50 units, hit, death, field change, relogin, or server state change — always restoring animation
/// speed to 1.0 and invoking <see cref="PlayInstrumentLeft"/> (StatePlayInstrument::vfunc_5 -> CInstrumentManager::Stop).
/// The state's effects (FUN_140ddfc00 @0x140ddfc00: the START_MUSIC / STOP_MUSIC one-shots and the per-sub state and row effects,
/// <see cref="PlayInstrumentState.StateEffectKey"/>) are <see cref="PlayInstrumentFx"/>, the class the remote PCs and the item
/// preview avatar share; the live session gives it the own PC's effect hooks (object kind 1).
/// </summary>
public partial class Player
{
    public readonly PlayInstrumentState PlayInstrument = new();
    /// <summary>The state's START_MUSIC / STOP_MUSIC and per-sub kept effects on the own PC; set by the live session.</summary>
    public readonly PlayInstrumentEffects PlayInstrumentFx = new();
    /// <summary>The state's own models on the own PC (the held instrument item, the row's hung model or kfm entity); its hooks
    /// are set by the live session.</summary>
    public readonly PlayInstrumentModels InstrumentModels = new();

    /// <summary>PC::GetMasteryGrade(2) for the own PC (stateplayinstrumentdata.cpp:641).</summary>
    public Func<int> InstrumentMasteryGrade = () => 1;

    /// <summary>StatePlayInstrument::vfunc_5 (@0x140ddf110, stateplayinstrumentdata.cpp:380-381): calls CInstrumentManager::Stop().</summary>
    public event Action PlayInstrumentLeft;

    static readonly Func<int, int, int> InstrumentRandom = (range, @base) =>
        @base + (range <= 0 ? 0 : Random.Shared.Next(range));

    /// <summary>StatePlayInstrument::vfunc_4 (@0x140dde460, stateplayinstrumentdata.cpp:227-330): enters state 0x2f at sub 0x7d.</summary>
    public bool EnterPlayInstrument(int itemId, int instrumentId, InstrumentAnimations anims, InstrumentEffectRow? effects = null)
    {
        if (DeadFlag || RideeRefuses(PlayInstrumentState.StateId)) return false;
        CancelSkillSequence();
        StopInteractAnim();
        Enter(MoveState.PlayInstrument);
        var feet = new System.Numerics.Vector3(GlobalPosition.X, -GlobalPosition.Z, GlobalPosition.Y);
        string first = PlayInstrument.Enter(itemId, instrumentId, anims, feet);
        InstrumentModels.Enter(itemId);   // vfunc_4's models before START_MUSIC (stateplayinstrumentdata.cpp:247-316)
        PlayInstrumentFx.Enter(effects);
        ApplyPlayInstrumentAnim(first, restart: true);
        if (Net.LiveSession.LiveCheck) GD.Print($"instrument: state enter item={itemId} inst={instrumentId} anim='{first}'");
        return true;
    }

    /// <summary>StatePlayInstrument::vfunc_2 (@0x140ddf9e0, stateplayinstrumentdata.cpp:436-454): updates sub-state 0x7d..0x81.</summary>
    public void SetPlayInstrumentSub(int sub)
    {
        if (State != MoveState.PlayInstrument || !PlayInstrument.Active) return;
        string anim = PlayInstrument.SetSub(sub);
        PlayInstrumentFx.SubChanged(sub);
        if (anim != null) ApplyPlayInstrumentAnim(anim, restart: true);
    }

    /// <summary>CInstrumentManager::PlayEvents tempo event (instrumentmanager.cpp:1388) and OnPerformEnd reset (:1012).</summary>
    public void SetPlayInstrumentAnimSpeed(float speed)
    {
        float clamped = PlayInstrument.SetTempoSpeed(speed);
        if (State == MoveState.PlayInstrument && Anim != null) Anim.SpeedScale = clamped;
    }

    /// <summary>StatePlayInstrument::FUN_140de0410 (@0x140de0410, stateplayinstrumentdata.cpp:591-602): score motion event.</summary>
    public void OnPlayInstrumentMotionLevel(int level)
    {
        if (State != MoveState.PlayInstrument || !PlayInstrument.Active) return;
        string anim = PlayInstrument.OnScoreMotionEvent(level, InstrumentMasteryGrade());
        if (anim != null) ApplyPlayInstrumentAnim(anim, restart: true);
    }

    /// <summary>UIPlayInstrumentDialog::vfunc_67 (@0x14100ad90, uiplayinstrumentdialog.cpp:489-490): leaves state 0x2f to StateIdle.</summary>
    public void LeavePlayInstrument()
    {
        if (State == MoveState.PlayInstrument && PlayInstrument.Active) Enter(MoveState.Idle);
    }

    /// <summary>StatePlayInstrument::vfunc_5 (@0x140ddf110, stateplayinstrumentdata.cpp:333-382): cleans up state, restores
    /// Anim.SpeedScale to 1.0f, and notifies <see cref="PlayInstrumentLeft"/>.</summary>
    void PlayInstrumentExit()
    {
        if (!PlayInstrument.Active) return;
        if (Anim != null) Anim.SpeedScale = 1f;
        PlayInstrument.Exit();
        InstrumentModels.Exit();   // vfunc_5: the models go before the kept effects and STOP_MUSIC (:337-369)
        PlayInstrumentFx.Exit();
        PlayInstrumentLeft?.Invoke();
    }

    /// <summary>StatePlayInstrument::vfunc_3 (@0x140ddf4b0, stateplayinstrumentdata.cpp:386-433) and EndOfSequence (:457-461).</summary>
    void PlayInstrumentUpdate(float dt)
    {
        kVel = Vector3.Zero;
        if (!PlayInstrument.Active) { Enter(MoveState.Idle); return; }
        var feet = new System.Numerics.Vector3(GlobalPosition.X, -GlobalPosition.Z, GlobalPosition.Y);
        bool falling = !OnWater && InAirFor(0);
        switch (PlayInstrument.CheckOwnTick(feet, falling))
        {
            case PlayInstrumentState.OwnExit.Fall:
                Enter(MoveState.Fall);
                return;
            case PlayInstrumentState.OwnExit.Idle:
                Enter(MoveState.Idle);
                return;
        }
        if (Anim != null && instrumentPass.Ended(Anim))
        {
            string next = PlayInstrument.OnEndOfSequence(InstrumentMasteryGrade(), InstrumentRandom);
            if (!string.IsNullOrEmpty(next)) ApplyPlayInstrumentAnim(next, restart: true);
        }
    }

    void ApplyPlayInstrumentAnim(string name, bool restart)
    {
        InstrumentModels.Anim(name, PlayInstrument.AnimSpeed);   // FUN_140de0780: the same name on the kfm entity (:668-669)
        if (string.IsNullOrEmpty(name) || Anims == null || Anim == null) return;
        string key = Anims.Sequence(name);
        if (key == null || !Anim.HasAnimation(key)) return;
        if (restart || key != CurrentAnim) instrumentPass.Start();
        PlaySequence(key, PlayInstrument.AnimSpeed, restart: restart);
    }

    /// <summary>The instrument sequence's EndOfSequence (a looping kf's each pass, a clamped one's end).</summary>
    SequencePass instrumentPass;
}
