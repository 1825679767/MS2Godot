using Ms2.Net.Wire;

namespace Ms2.Net;

/// <summary>
/// The new channel's packets around a field entry on a field that stayed (docs/server-extensions.md, bit 7). From the client's
/// ResponseFieldEnter on they wait for the character's own FieldAddUser, so when that one is late and the field is loaded after all
/// nothing of the new channel's field was spent on the field that goes: the packets wait on for the loaded field and are handled there
/// in arrival order. Not the original client's: its field is always loaded before it answers, so nothing has to wait.
/// </summary>
public sealed class ChannelEntryHold
{
    enum Phase { Off, OwnPc, Load, Done }

    readonly Queue<RawPacket> held = new();
    Phase phase;

    /// <summary>Packets are kept instead of handled.</summary>
    public bool Holds => phase is Phase.OwnPc or Phase.Load;
    /// <summary>The kept packets are due, before any newer one.</summary>
    public bool Due => phase == Phase.Done;
    /// <summary>How many packets wait.</summary>
    public int Count => held.Count;

    /// <summary>The entry was answered: the packets wait for the own FieldAddUser.</summary>
    public void Answered() { Clear(); phase = Phase.OwnPc; }

    /// <summary>The field is loaded after all: the packets wait for it. The kept ones <paramref name="askedAgain"/> names go, the
    /// loaded field asks the server for them once more.</summary>
    public void Loads(Func<RawPacket, bool> askedAgain)
    {
        phase = Phase.Load;
        for (int n = held.Count; n > 0; n--)
            if (held.Dequeue() is var p && !askedAgain(p)) held.Enqueue(p);
    }

    /// <summary>The field that was waited for is loaded. Nothing without <see cref="Loads"/> before it.</summary>
    public void Loaded() { if (phase == Phase.Load) phase = Phase.Done; }

    /// <summary>A packet that came while <see cref="Holds"/>. It is the last to wait when it is the own FieldAddUser
    /// (<paramref name="ownPc"/>) the body on screen waits for, or a move to another field or server (<paramref name="move"/>).
    /// <paramref name="askedAgain"/>: one the loading field asks for again, not kept.</summary>
    public void Keep(RawPacket p, bool ownPc, bool move, bool askedAgain)
    {
        if (phase == Phase.Load && askedAgain) return;
        held.Enqueue(p);
        if (move || ownPc && phase == Phase.OwnPc) phase = Phase.Done;
    }

    /// <summary>The connection ended: what came before its end is due.</summary>
    public void Ended() { if (Holds) phase = Phase.Done; }

    /// <summary>The next due packet; false when none is left, and packets are handled as they come again.</summary>
    public bool TryTake(out RawPacket p)
    {
        p = default;
        if (!Due) return false;
        if (held.TryDequeue(out p)) return true;
        phase = Phase.Off;
        return false;
    }

    /// <summary>Nothing waits (another move, the session's end).</summary>
    public void Clear() { held.Clear(); phase = Phase.Off; }
}
