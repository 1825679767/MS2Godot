using Godot;
using Ms2.Net;
using Ms2.Net.Wire;

namespace Ms2Godot.Net;

/// <summary>
/// The game connection's packets drained in the frame (_Process): each is handled on its own (<see cref="Handle"/>'s catch),
/// so a packet whose read or handler throws is warned with its opcode, size and reader (<see cref="InboundFault"/>) and the
/// next packet is handled in the same frame. The catch costs nothing on a packet that does not throw.
/// </summary>
public partial class LiveSession
{
    /// <summary>The packets whose handling threw (a check's count).</summary>
    public int PacketFaults { get; private set; }

    /// <summary>The last such packet's warning.</summary>
    public string LastPacketFault { get; private set; }

    /// <summary>The packets that came since the last frame, in arrival order.</summary>
    void DrainGame()
    {
        if (NetDelayMs > 0) { DrainGameDelayed(); return; }
        while (game != null && game.Incoming.TryDequeue(out var p)) { Handle(p); SyncDeadFlag(); }
    }

    /// <summary>A test run's added latency (MS2_LIVE_NET_DELAY_MS, milliseconds): every game packet is handled that long after
    /// the frame that took it off the connection, in arrival order, so a request's answer comes one added delay later (a
    /// high-ping run on a local server). 0 (unset, and always in the release export) handles them at once.</summary>
    static readonly int NetDelayMs = int.TryParse(TestHooks.Env(Hook.LIVE_NET_DELAY_MS), out var d) && d > 0 ? d : 0;

    /// <summary>The packets taken off the connection and not yet due (<see cref="NetDelayMs"/>), with the tick they are due at.</summary>
    readonly System.Collections.Generic.Queue<(ulong Due, RawPacket Packet)> delayed = new();

    /// <summary><see cref="DrainGame"/> under <see cref="NetDelayMs"/>: the new packets are queued with their due tick, then
    /// every due packet is handled in order.</summary>
    void DrainGameDelayed()
    {
        ulong now = Time.GetTicksMsec();
        while (game != null && game.Incoming.TryDequeue(out var p)) delayed.Enqueue((now + (ulong)NetDelayMs, p));
        while (game != null && delayed.Count > 0 && delayed.Peek().Due <= now) { Handle(delayed.Dequeue().Packet); SyncDeadFlag(); }
    }

    /// <summary>Handle's catch: the packet's warning (its handling stopped at the throw; the session goes on).</summary>
    void PacketFault(RawPacket p, ProtocolProfile profile, System.Exception ex)
    {
        PacketFaults++;
        LastPacketFault = "live: " + InboundFault.Describe(p, profile, ex);
        GD.PushWarning(LastPacketFault);
    }
}
