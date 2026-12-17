using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// The own character's dungeon enter states (CMyCharacter::m_states): FieldEntrance result 0 stores each (room id, state) pair
/// (OnDungeonEnterStatePacket @0x140d9f710, notifydebugstate.cpp:244-254), then posts NotifyDungeonEnterState, which the open
/// dungeon room window (UIDungeonRoomDialog::OnNotifyEnterState @0x1412b9820, uidungeonroomdialog.cpp:2212-2215: Refresh) and the guide
/// manager listen to. <see cref="Changed"/> is that post.
/// </summary>
public sealed class DungeonEnterStates
{
    readonly Dictionary<int, byte> states = new();

    /// <summary>True once a packet arrived; before it the table is not known (a server that never sends it).</summary>
    public bool Known { get; private set; }

    /// <summary>NotifyDungeonEnterState: raised after each packet's pairs are stored.</summary>
    public event Action Changed;

    /// <summary>GetDungeonEnterState (@0x140d9f880): the stored state, 0 for an id no packet named.</summary>
    public int StateOf(int dungeonId) => states.TryGetValue(dungeonId, out var s) ? s : 0;

    /// <summary>The packet: <c>m_states[key] = state</c> for each pair (ids the packet does not name keep theirs), then the notice.</summary>
    public void Apply(IReadOnlyList<DungeonEnterEntry> entries)
    {
        foreach (var e in entries) states[e.DungeonId] = e.State;
        Known = true;
        Changed?.Invoke();
    }

    /// <summary>Clears stored dungeon enter states and resets <see cref="Known"/> (used on disconnect / return to login).</summary>
    public void Clear()
    {
        states.Clear();
        Known = false;
    }
}
