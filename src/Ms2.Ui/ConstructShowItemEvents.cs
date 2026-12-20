using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2.Ui;

/// <summary>
/// GameEventConstructShowItem (gameevent.cpp:3709-3787): a box menu in the cube palette that lists the event's items.
/// <para>OnStart (@0x1403c9050, :3770-3781) adds the box: AddBoxById(m_d0, m_e0) when the name m_d8 is empty, else
/// AddBoxByName(m_d8, m_e0) (ugccubepalette.cpp:729-744: a new menu in UGCCubeCategoryTable and an empty box under its filter),
/// then FUN_140df1f40 (AddTail) for each item id. vfunc_6 (@0x1403c9160, :3785) is RemoveBox(m_108): the menu and the box go.
/// Every event keeps its own box (m_108).</para>
/// </summary>
public sealed class ConstructShowItemEvents
{
    /// <summary>The name of the event class (gameevent.cpp:3711).</summary>
    public const string Name = "ConstructShowItem";

    /// <summary>The event id to its box (m_108), in start order.</summary>
    readonly Dictionary<int, int> held = new();

    /// <summary>UGCCubeCategoryTable, the palette's menus. Set once.</summary>
    public Func<CubeCategoryTable> Table;
    /// <summary>s_mapBoxes, the session's boxes.</summary>
    public CubeBoxes Boxes = new();

    /// <summary>A box was added or removed: the menus of an open palette change.</summary>
    public event Action Changed;

    /// <summary>The boxes the events hold, by event id.</summary>
    public IReadOnlyDictionary<int, int> Held => held;

    /// <summary>One GameEvent message, as <see cref="TrafficOptimizerEvents.Apply"/>: kinds 0 and 1 start an event the manager
    /// does not hold yet, kind 2 stops a held one by id, kind 3 stops the event of the id and starts the new one
    /// (GameEventManagerCli::Update, gameeventmanagercli.cpp:238).</summary>
    public void Apply(GameEventMessage m)
    {
        bool changed = false;
        switch (m.Kind)
        {
            case 0:
            case 1:
                foreach (var (id, name) in m.Names)
                    if (GameEventMessage.BodyName(name) == Name && !held.ContainsKey(id)) changed |= Start(m, id);
                break;
            case 2:
                foreach (int id in m.RemovedIds)
                    changed |= Stop(id);
                break;
            case 3:
                foreach (var (id, name) in m.Names)
                {
                    changed |= Stop(id);
                    if (GameEventMessage.BodyName(name) == Name) changed |= Start(m, id);
                }
                break;
        }
        if (changed) Changed?.Invoke();
    }

    bool Start(GameEventMessage m, int id)
    {
        if (Table?.Invoke() is not { } table) return false;
        foreach (var o in m.EventContexts)
            if (o is ConstructShowItemEvent e && e.Id == id)
            {
                int box = string.IsNullOrEmpty(e.Name) ? Boxes.AddBoxById(table, e.NameId, e.Order) : Boxes.AddBoxByName(table, e.Name, e.Order);
                foreach (int item in e.Items) Boxes.AddTail(box, item);
                held[id] = box;
                return true;
            }
        return false;
    }

    bool Stop(int id)
    {
        if (!held.Remove(id, out int box)) return false;
        Boxes.RemoveBox(Table?.Invoke(), box);
        return true;
    }

    /// <summary>A new login: the boxes of the old connection's events go (their menus too, the table is shared).</summary>
    public void Clear()
    {
        if (held.Count == 0) return;
        foreach (int id in held.Keys.ToList()) Stop(id);
        Changed?.Invoke();
    }
}
