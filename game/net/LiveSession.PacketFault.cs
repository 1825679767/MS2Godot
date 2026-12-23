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
        while (game != null && game.Faults.TryDequeue(out var fault)) PacketFault(fault);
        if (entryHold.Holds || entryHold.Due) TakeHeldPackets();   // a channel change on a kept field (LiveSession.Seamless.cs)
        if (NetDelayMs > 0 || NetJitterMs > 0) { DrainGameDelayed(); return; }
        while (game != null && game.Incoming.TryDequeue(out var p))
        {
            if (p.Opcode == (ushort)Inbound.SkillDamage) HitLatencyTrace.Row("recv", 0, 0, p.Body.Length);
            TakePacket(p);
        }
    }

    /// <summary>A test run's added latency (MS2_LIVE_NET_DELAY_MS, milliseconds): every game packet is handled that long after
    /// the frame that took it off the connection, in arrival order, so a request's answer comes one added delay later (a
    /// high-ping run on a local server). 0 (unset, and always in the release export) handles them at once.</summary>
    static readonly int NetDelayMs = int.TryParse(TestHooks.Env(Hook.LIVE_NET_DELAY_MS), out var d) && d > 0 ? d : 0;

    /// <summary>A test run's jitter on top of <see cref="NetDelayMs"/> (MS2_LIVE_NET_JITTER_MS): each packet is that many
    /// milliseconds more or less late (uniform), never before the packet that came before it; and the share of packets
    /// (MS2_LIVE_NET_BUNCH_PCT, percent) held until the next one is due, so the two are handled in one frame.</summary>
    static readonly int NetJitterMs = int.TryParse(TestHooks.Env(Hook.LIVE_NET_JITTER_MS), out var j) && j > 0 ? j : 0;
    static readonly int NetBunchPct = int.TryParse(TestHooks.Env(Hook.LIVE_NET_BUNCH_PCT), out var b) && b > 0 ? b : 0;

    /// <summary>A test run without the playout of the other actors' sync (MS2_LIVE_NET_NO_PLAYOUT=1): every npc block and PC
    /// record plays as it is read, as in the client (the before of a high-ping comparison).</summary>
    public static readonly bool NoPlayout = TestHooks.Env(Hook.LIVE_NET_NO_PLAYOUT) == "1";

    /// <summary>The packets taken off the connection and not yet due (<see cref="NetDelayMs"/>), each with whether it waits
    /// for the next one (<see cref="NetBunchPct"/>); a connection change drops them.</summary>
    readonly Ms2.Net.Wire.DelayedInbox<(RawPacket Packet, bool Bunched)> delayed = new();
    readonly System.Random netRandom = new(1);
    ulong lastDue;
    /// <summary>A bunched packet that came due, handled with the next one; it belongs to <see cref="heldFrom"/>.</summary>
    RawPacket held;
    bool hasHeld;
    object heldFrom;

    /// <summary><see cref="DrainGame"/> under <see cref="NetDelayMs"/>: the new packets are queued with their due tick, then
    /// every due packet is handled in order (a bunched one with the packet after it).</summary>
    void DrainGameDelayed()
    {
        ulong now = Time.GetTicksMsec();
        if (!ReferenceEquals(heldFrom, game)) { hasHeld = false; held = default; heldFrom = game; lastDue = 0; }
        while (game != null && game.Incoming.TryDequeue(out var p))
        {
            if (p.Opcode == (ushort)Inbound.SkillDamage) HitLatencyTrace.Row("recv", 0, 0, p.Body.Length);
            long jitter = NetJitterMs > 0 ? netRandom.Next(-NetJitterMs, NetJitterMs + 1) : 0;
            ulong due = (ulong)System.Math.Max((long)now, (long)now + NetDelayMs + jitter);
            lastDue = due = System.Math.Max(due, lastDue);
            delayed.Add(game, (p, NetBunchPct > 0 && netRandom.Next(100) < NetBunchPct), due, 0);
        }
        while (game != null && delayed.TryTakeDue(game, now, out var e))
        {
            if (e.Bunched && !hasHeld) { held = e.Packet; hasHeld = true; continue; }
            if (hasHeld) { var h = held; hasHeld = false; held = default; TakePacket(h); }
            if (!ReferenceEquals(game, heldFrom)) break;   // the held packet ended or changed the connection
            TakePacket(e.Packet);
        }
    }

    /// <summary>Handle's catch: the packet's warning (its handling stopped at the throw; the session goes on).</summary>
    void PacketFault(RawPacket p, ProtocolProfile profile, System.Exception ex) => PacketFault(InboundFault.Describe(p, profile, ex));

    void PacketFault(string text)
    {
        PacketFaults++;
        LastPacketFault = "live: " + text;
        GD.PushWarning(LastPacketFault);
    }
}
