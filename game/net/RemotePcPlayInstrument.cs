using System;
using Ms2.Net.Replay;
using Ms2.Ui;

namespace Ms2Godot.Net;

/// <summary>
/// StatePlayInstrument (state 0x2f, client/ms2/stateplayinstrumentdata.cpp:210-690) on a remote PC, driven by its
/// StateSync records (<see cref="RemotePcStates.PlayInstrumentEntered"/>, <see cref="RemotePcStates.PlayInstrumentSubChanged"/>,
/// <see cref="RemotePcStates.PlayInstrumentLeft"/>, <see cref="RemotePcStates.PlayInstrumentFrame"/>) and by
/// CInstrumentManager::PlayEvents tempo / motion level events.
/// The state's effects (FUN_140ddfc00 @0x140ddfc00: the START_MUSIC / STOP_MUSIC one-shots and the per-sub state and row effects,
/// <see cref="PlayInstrumentState.StateEffectKey"/>) are <see cref="InstrumentFx"/>, the same class the own PC and the item preview
/// avatar use; the field layer gives it the PC's effect hooks (object kind 3).
/// </summary>
public sealed partial class RemotePc
{
    public Func<int, InstrumentTable.Instrument?> PlayInstrumentLookup;
    /// <summary>The instrument row by its id: a GMS2 record names the instrument, not the item
    /// (<see cref="RemotePcStates.PlayInstrumentId"/>; GMS2 StatePlayInstrument::vfunc_4 @0x1407558f0 looks the row up by it).</summary>
    public Func<int, InstrumentTable.Instrument?> PlayInstrumentById;
    public readonly PlayInstrumentState PlayInstrument = new();
    /// <summary>The state's START_MUSIC / STOP_MUSIC and per-sub kept effects on this PC (kind 3).</summary>
    public readonly PlayInstrumentEffects InstrumentFx = new();
    /// <summary>The state's models on this PC: the row's model, its kfm entity and the preset item held (vfunc_4 / vfunc_5).</summary>
    public readonly PlayInstrumentModels InstrumentModels = new();
    /// <summary>StateFishing's held rod model on this PC (StateFishing::EquipRod @0x140ddb740 / vfunc_5 @0x140dda770).</summary>
    public readonly FishingModels FishingModels = new();

    static readonly Func<int, int, int> RemoteInstrumentRandom = (range, @base) =>
        @base + (range <= 0 ? 0 : Random.Shared.Next(range));

    /// <summary>Hooks StatePlayInstrument lifecycle onto this remote PC's state machine.</summary>
    public void HookPlayInstrument()
    {
        States.PlayInstrumentEntered = OnPlayInstrumentEnter;
        States.PlayInstrumentSubChanged = OnPlayInstrumentSubChanged;
        States.PlayInstrumentLeft = OnPlayInstrumentExit;
        States.PlayInstrumentFrame = OnPlayInstrumentFrame;
    }

    void OnPlayInstrumentEnter(int itemId, int sub)
    {
        int instrumentId = States.PlayInstrumentId;
        var inst = instrumentId > 0 ? PlayInstrumentById?.Invoke(instrumentId) : PlayInstrumentLookup?.Invoke(itemId);
        var anims = inst is { } d
            ? new InstrumentAnimations(d.AnimationReady, d.AnimationPlayIdle, d.AnimationPlayLevel1, d.AnimationPlayLevel2, d.AnimationPlayLevel3, d.AnimationPlayLevel4)
            : default;
        string first = PlayInstrument.Enter(itemId, inst?.Id ?? 0, anims, Position);
        InstrumentModels.Enter(itemId, instrumentId);   // vfunc_4's models before START_MUSIC (stateplayinstrumentdata.cpp:247-316)
        InstrumentFx.Enter(inst is { } row ? new InstrumentEffectRow(row.IsExpensive, row.ReadyEffect, row.PlayEffect) : null);
        if (sub != 0 && sub != PlayInstrumentState.SubIdle)
        {
            string subAnim = PlayInstrument.SetSub(sub);
            InstrumentFx.SubChanged(sub);
            if (!string.IsNullOrEmpty(subAnim)) first = subAnim;
        }
        ApplyRemoteInstrumentAnim(first);
    }

    void OnPlayInstrumentSubChanged(int sub)
    {
        string anim = PlayInstrument.SetSub(sub);
        InstrumentFx.SubChanged(sub);
        if (!string.IsNullOrEmpty(anim)) ApplyRemoteInstrumentAnim(anim);
    }

    /// <summary>StatePlayInstrument::EndOfSequence (stateplayinstrumentdata.cpp:457-461) runs once per pass of the playing
    /// sequence, as every EndOfSequence (the "end" key, NiControllerSequence.cpp:542-589): a clamped one that stopped, or a
    /// looping one that went into its next pass (<see cref="SequencePassTick"/>), as the local twin reads it.</summary>
    void OnPlayInstrumentFrame(float dt)
    {
        if (!PlayInstrument.Active || Anim == null) return;
        if (!Anim.IsPlaying() || sequenceWrapped)
        {
            sequenceWrapped = false;   // a play of the same sequence does not restart it, so the pass is taken here
            InstrumentSequenceEnds++;
            string next = PlayInstrument.OnEndOfSequence(1, RemoteInstrumentRandom);
            if (!string.IsNullOrEmpty(next)) ApplyRemoteInstrumentAnim(next);
        }
    }

    /// <summary>The EndOfSequence calls the instrument state took, for the checks.</summary>
    public int InstrumentSequenceEnds { get; private set; }

    void OnPlayInstrumentExit()
    {
        PlayInstrument.Exit();
        InstrumentModels.Exit();   // vfunc_5: the models go before the kept effects and STOP_MUSIC (:337-369)
        InstrumentFx.Exit();
        AnimSpeed = 1f;
        if (Anim != null) Anim.SpeedScale = 1f;
    }

    /// <summary>CInstrumentManager::PlayEvents tempo event (instrumentmanager.cpp:1388) and OnPerformEnd reset (:1012).</summary>
    public void SetPlayInstrumentAnimSpeed(float speed)
    {
        float clamped = PlayInstrument.SetTempoSpeed(speed);
        AnimSpeed = clamped;
        if (States.Cur == RemotePcStates.StatePlayInstrument && Anim != null) Anim.SpeedScale = clamped;
    }

    /// <summary>StatePlayInstrument::FUN_140de0410 (stateplayinstrumentdata.cpp:591): remote score motion level event.</summary>
    public void OnPlayInstrumentMotionLevel(int level)
    {
        if (States.Cur != RemotePcStates.StatePlayInstrument || !PlayInstrument.Active) return;
        string anim = PlayInstrument.OnScoreMotionEvent(level, 1);
        if (!string.IsNullOrEmpty(anim)) ApplyRemoteInstrumentAnim(anim);
    }

    void ApplyRemoteInstrumentAnim(string name)
    {
        if (string.IsNullOrEmpty(name)) return;
        InstrumentModels.Anim(name, PlayInstrument.AnimSpeed);   // FUN_140de0780: the same name on the kfm entity (:668-669)
        PlaySequence(name, PlayInstrument.AnimSpeed);
    }
}
