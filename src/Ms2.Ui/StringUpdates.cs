using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The string update events (GameEventUpdateStringCli::OnStart @0x140ce4a20, client/ms2/gameeventcli.cpp:798): each started event writes
/// its rows over the string tables (<see cref="GameTables.TakeStringUpdate"/>). Its vfunc_6 is empty, so the rows stay after the event
/// ends. The HUD attaches the tables; events that started before are applied then. A session that ends takes its rows out, as the
/// tables outlive it here.
/// </summary>
public sealed class StringUpdates
{
    public readonly HeldEventContexts<UpdateStringEvent> Held = new(e => e.Id);
    readonly List<string> taken = new();
    GameTables tables;

    public StringUpdates() => Held.Started += e =>
    {
        taken.Add(e.Xml);
        tables?.TakeStringUpdate(e.Xml);
    };

    public void Attach(GameTables t)
    {
        tables?.ClearStringUpdates();
        tables = t;
        tables.ClearStringUpdates();
        foreach (var xml in taken) tables.TakeStringUpdate(xml);
    }

    public void Apply(GameEventMessage m) => Held.Apply(m);

    public void Clear()
    {
        tables?.ClearStringUpdates();
        taken.Clear();
        Held.Clear();
    }
}
