using System.Collections.Generic;
using System.Linq;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// CGameEventValueSaleItemsRestricted: the item ids no shop buys while a GameEventSaleItemsRestricted runs (uishopdialog.cpp:2109-2112,
/// notice 0x30b). One set for all events: OnStart (@0x1403c9690, commonfiles/gameevent.cpp:3881) replaces it with the event's ids unless
/// the event has none, SetItems (@0x1404249f0) leaves out id 0, and the end of any such event (vfunc_6 @0x1403c96f0) empties it.
/// </summary>
public sealed class SaleItemsRestricted
{
    readonly HashSet<int> held = new(), items = new();

    /// <summary>IsRestricted (@0x140424940).</summary>
    public bool IsRestricted(int itemId) => items.Contains(itemId);

    /// <summary>GameEventManagerCli::Dispatch for one GameEvent message (the kinds as in <see cref="ShutdownItems.Apply"/>).</summary>
    public void Apply(GameEventMessage m)
    {
        if (m.Kind == 2)
        {
            foreach (int id in m.RemovedIds)
                if (held.Remove(id)) items.Clear();
            return;
        }
        if (m.Kind is not (0 or 1 or 3)) return;
        foreach (var e in m.EventContexts.OfType<SaleItemsRestrictedEvent>())
        {
            if (m.Kind == 3 && held.Remove(e.Id)) items.Clear();
            if (held.Add(e.Id)) Start(e);
        }
    }

    /// <summary>GameEventManagerCli::Clear (@0x140ceac00): every event ends.</summary>
    public void Clear()
    {
        held.Clear();
        items.Clear();
    }

    void Start(SaleItemsRestrictedEvent e)
    {
        if (e.ItemIds.Count == 0) return;
        items.Clear();
        foreach (int id in e.ItemIds)
            if (id != 0) items.Add(id);
    }
}
