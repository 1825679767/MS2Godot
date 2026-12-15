namespace Ms2.Net.Replay;

/// <summary>The instrument row's effect fields StatePlayInstrument reads (m_bExpensive, m_strReadyEffect, m_strPlayEffect).</summary>
public readonly record struct InstrumentEffectRow(bool Expensive, string ReadyEffect, string PlayEffect);

/// <summary>
/// The effects of StatePlayInstrument (state 0x2f), shared by the field's own PC, a remote PC and the item preview avatar.
/// Enter (StatePlayInstrument::vfunc_4 @0x140dde460, stateplayinstrumentdata.cpp:227-330): the START_MUSIC one-shot is inserted
/// on the owner (CommonResource +0x588, CEffectService::InsertEffect, nothing keeps it), then FUN_140ddfc00 runs for the idle sub.
/// Each sub change (vfunc_2 @0x140ddf9e0, :436-454, and CInstrumentManager's buddy updates @0x140d06030 / @0x140d06130) runs
/// FUN_140ddfc00 again (@0x140ddfc00, :481-587): the kept state effect (m_nEffect68, <see cref="PlayInstrumentState.StateEffectKey"/>,
/// the MUTE_ variants for a blocked buddy) and the row's ready or play effect (m_nEffect6c, <see cref="PlayInstrumentState.RowEffect"/>)
/// are removed first (CEffectService::FUN_1411a6060) and started again. Exit (vfunc_5 @0x140ddf110, :333-382): both kept effects are
/// removed, then the STOP_MUSIC one-shot (+0x590) is inserted. Without an instrument row (vfunc_4 returned before) nothing starts and
/// FUN_140ddfc00 does nothing; vfunc_5 still inserts STOP_MUSIC.
/// The owner decides the effects' object kind (1 for the own PC, 3 for another) in the delegates it sets.
/// The kept ids are numbered again in each field's effect layer, so each is removed only in the layer it spawned in
/// (<see cref="PcEffectKeys"/>).
/// </summary>
public sealed class PlayInstrumentEffects
{
    /// <summary>The commonResource.xml value (an effect xml path) of a CommonResource key; null or empty when none.</summary>
    public Func<string, string> CommonResource;
    /// <summary>InsertEffect on the owner: an effect that nothing keeps.</summary>
    public Action<string> Insert;
    /// <summary>FUN_1411a49c0 on the owner: the kept effect's id, 0 when nothing spawned.</summary>
    public Func<string, int> Spawn;
    /// <summary>FUN_1411a6060: a kept effect stops at once.</summary>
    public Action<int> Remove;
    /// <summary>The field's effect layer now (null without one).</summary>
    public Func<object> Layer;
    /// <summary>CBuddyManager::FindByAccount(owner)->FUN_1401cc5b0 (the owner is on the own PC's block list): the MUTE_ variants.</summary>
    public Func<bool> Muted;

    InstrumentEffectRow row;
    bool hasRow;
    int stateEffect, rowEffect, startEffect;           // m_nEffect68, m_nEffect6c; the preview's one-shot
    object stateLayer, rowLayer, startLayer;
    int sub;

    /// <summary>The state is on (an Enter without an Exit).</summary>
    public bool Active { get; private set; }

    /// <summary>START_MUSIC inserted (or, <paramref name="keepStart"/>, spawned kept as the preview does), then FUN_140ddfc00 for sub 0x7d.</summary>
    public void Enter(InstrumentEffectRow? instrument, bool keepStart = false)
    {
        Release(true);
        Active = true;
        hasRow = instrument != null;
        if (!hasRow) return;
        row = instrument.Value;
        sub = PlayInstrumentState.SubIdle;
        string start = Path(PlayInstrumentState.StartMusicKey);
        if (!string.IsNullOrEmpty(start))
        {
            if (keepStart) { startEffect = Spawn?.Invoke(start) ?? 0; startLayer = startEffect != 0 ? Layer?.Invoke() : null; }
            else Insert?.Invoke(start);
        }
        Run();
    }

    /// <summary>vfunc_2 for a new sub: FUN_140ddfc00 (nothing when the state has no row, or the sub did not change).</summary>
    public void SubChanged(int newSub)
    {
        if (!Active || !hasRow || newSub == sub) return;
        sub = newSub;
        Run();
    }

    /// <summary>CInstrumentManager::vfunc_buddy_4 / vfunc_buddy_7: FUN_140ddfc00 again for the current sub (the block list changed).</summary>
    public void Refresh()
    {
        if (Active && hasRow) Run();
    }

    /// <summary>vfunc_5: the kept effects go, then STOP_MUSIC is inserted (<paramref name="stopMusic"/>; not for a preview avatar leaving the tree).</summary>
    public void Exit(bool stopMusic = true)
    {
        if (!Active) return;
        Release(true);
        Active = false;
        hasRow = false;
        if (!stopMusic) return;
        string stop = Path(PlayInstrumentState.StopMusicKey);
        if (!string.IsNullOrEmpty(stop)) Insert?.Invoke(stop);
    }

    /// <summary>The owner left (a despawn, a map change): the kept effects go and nothing is inserted.</summary>
    public void Drop()
    {
        Release(true);
        Active = false;
        hasRow = false;
    }

    /// <summary>The kept effects the state holds now (state effect, row effect, start effect), for the checks.</summary>
    public (int State, int Row, int Start) Handles => (stateEffect, rowEffect, startEffect);

    /// <summary>FUN_140ddfc00: the old pair is removed, the pair of the current sub starts.</summary>
    void Run()
    {
        Release(false);
        if (PlayInstrumentState.StateEffectKey(sub, row.Expensive, Muted?.Invoke() ?? false) is { } key && Path(key) is { Length: > 0 } statePath)
        {
            stateEffect = Spawn?.Invoke(statePath) ?? 0;
            stateLayer = stateEffect != 0 ? Layer?.Invoke() : null;
        }
        string own = PlayInstrumentState.RowEffect(sub, row.ReadyEffect, row.PlayEffect);
        if (own.Length > 0)
        {
            rowEffect = Spawn?.Invoke(own) ?? 0;
            rowLayer = rowEffect != 0 ? Layer?.Invoke() : null;
        }
    }

    string Path(string key) => CommonResource?.Invoke(key);

    void Release(bool withStart)
    {
        object now = Layer?.Invoke();
        if (stateEffect != 0 && ReferenceEquals(stateLayer, now)) Remove?.Invoke(stateEffect);
        if (rowEffect != 0 && ReferenceEquals(rowLayer, now)) Remove?.Invoke(rowEffect);
        stateEffect = rowEffect = 0;
        stateLayer = rowLayer = null;
        if (!withStart) return;
        if (startEffect != 0 && ReferenceEquals(startLayer, now)) Remove?.Invoke(startEffect);
        startEffect = 0;
        startLayer = null;
    }
}
