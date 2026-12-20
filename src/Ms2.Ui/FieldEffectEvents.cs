using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The running field effect events (GameEventFieldEffect, commonfiles/gameevent.cpp:6240-6300) and the one context the event value
/// holds (CGameEventValueFieldEffect, gameeventvalue.cpp:1561-1570, a single slot): OnStart (@0x1403d37f0, :6262) sets the slot and,
/// when the event dresses the current field (FieldEffectContext::HasField), swaps the field's area effect to the event's
/// (CEffectService::SetAreaEffectName @0x1411a7e00, effectservice.cpp:1922); vfunc_6 (@0x1403d3920, :6274) empties the slot and the
/// area effect. On field enter (CEffectService::vfunc_1 @0x1411a8070, effectservice.cpp:1971-1987) the area effect is the field's
/// <c>mapEffectId</c>, replaced by the held event's effect when the event dresses that field.
/// </summary>
/// <remarks>
/// Deviation from retail: vfunc_6 calls SetAreaEffectName("") whatever the field, so the end of an event clears the map effect of
/// every field, also one the event never dressed (a snowing field stops snowing until the next field enter). Here an ending event
/// restores the field's own map effect instead (<see cref="EndedAreaEffect"/>); retail data and the wire are unchanged.
/// </remarks>
public sealed class FieldEffectEvents
{
    public readonly HeldEventContexts<FieldEffectEvent> Held = new(e => e.Id);

    /// <summary>CGameEventValueFieldEffect's slot: the context of the last OnStart, null after any vfunc_6 (also one of another event).</summary>
    public FieldEffectEvent Current { get; private set; }

    /// <summary>Raised from OnStart with the started context (after the slot is set).</summary>
    public event Action<FieldEffectEvent> Started;
    /// <summary>Raised from vfunc_6 (after the slot is emptied).</summary>
    public event Action Ended;

    public FieldEffectEvents()
    {
        Held.Started += e => { Current = e; Started?.Invoke(e); };
        Held.Ended += _ => { Current = null; Ended?.Invoke(); };
    }

    public void Apply(GameEventMessage m) => Held.Apply(m);

    public void Clear()
    {
        Held.Clear();
        Current = null;
    }

    /// <summary>CEffectService::vfunc_1 on field enter: the held event's effect when it dresses the field, else the field's map effect.</summary>
    public string AreaEffect(int fieldId, string mapEffectId) => Current is { } e && e.HasField(fieldId) ? e.Effect : mapEffectId;

    /// <summary>OnStart's swap: the started event's effect when it dresses the current field, null when the area effect stays.</summary>
    public static string StartedAreaEffect(FieldEffectEvent e, int fieldId) => e != null && e.HasField(fieldId) ? e.Effect : null;

    /// <summary>vfunc_6's area effect with the deviation above: the field's own map effect (retail: "").</summary>
    public static string EndedAreaEffect(string mapEffectId) => mapEffectId;
}
