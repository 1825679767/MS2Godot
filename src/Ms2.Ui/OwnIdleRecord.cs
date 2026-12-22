namespace Ms2.Ui;

/// <summary>
/// The sync record's state fields of an own state that runs on the standing body: <see cref="Id"/> is the record's state,
/// <see cref="Sub"/> its m_n10, <see cref="Data"/> and <see cref="Text"/> the m_n64 and m_str70 the state data's vfunc_1 writes.
/// MyPC::FUN_141524a80 (mypc.cpp:2308-2334) takes GetCurStateId() for every state, so the other players see the cast; the
/// states here have their own class in the client and no body of their own in ours. Id 0: none runs.
/// </summary>
public readonly record struct OwnIdleRecord(byte Id, byte Sub, int Data, string Text)
{
    const int StateStun = 0x12, StateTalk = 0x16;

    /// <summary>
    /// The state that runs, in the order the own state id is read (LiveSession.InteractPlayerStateId). StateReactData::vfunc_1
    /// writes the reactor id and the animation, StateTreeWateringData::vfunc_1 the animation; StateRecall, StateAutoInteraction,
    /// StateSummon, StateInteractionNpc, StateTalk and StateStun have no data to write, only their sub (the summon 0x82 ride or
    /// 0x83 pet, the talk 0x47 to 0x4b, the stun 0x3d to 0x46). No allocation.
    /// </summary>
    /// <param name="ownState">The own state the server or the talk set, 0x16 with <paramref name="talkPhase"/> and 0x12 with
    /// <paramref name="stunSub"/>.</param>
    public static OwnIdleRecord Of(RecallCast recall, AutoInteractionState auto, TreeWateringState tree, SummonCast summon,
        ReactState react, LiveInteractNpc npcs, int ownState, int talkPhase, int stunSub)
    {
        if (recall is { IsCasting: true }) return new(RecallChecks.StateRecall, 0, 0, null);
        if (auto is { IsCasting: true }) return new(AutoInteractionState.StateId, 0, 0, null);
        if (tree is { Running: true }) return new(TreeWateringAction.StateId, (byte)tree.Kind, 0, tree.Animation);
        if (summon is { IsCasting: true }) return new(InteractKey.StateSummon, (byte)summon.Kind, 0, null);
        if (react is { Active: true }) return new(ReactState.StateId, (byte)react.Kind, react.ReactorId, react.Anim);
        if (npcs is { IsCasting: true }) return new(InteractKey.StateInteractionNpc, 0, 0, null);
        if (ownState == StateTalk) return new(StateTalk, (byte)talkPhase, 0, null);
        if (ownState == StateStun) return new(StateStun, (byte)stunSub, 0, null);
        return default;
    }
}
