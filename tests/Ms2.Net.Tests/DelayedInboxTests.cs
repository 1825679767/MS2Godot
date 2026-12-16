using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The test-only latency hook's queue: packets come out in order once due, and only from the connection they came on.</summary>
public class DelayedInboxTests
{
    [Test]
    public void PacketsComeOutInOrderOnceDue()
    {
        var game = new object();
        var q = new DelayedInbox<int>();
        q.Add(game, 1, now: 1000, delayMs: 300);
        q.Add(game, 2, now: 1100, delayMs: 300);
        Assert.That(q.TryTakeDue(game, 1299, out _), Is.False, "not due yet");
        Assert.That(q.TryTakeDue(game, 1300, out int a), Is.True);
        Assert.That(a, Is.EqualTo(1));
        Assert.That(q.TryTakeDue(game, 1300, out _), Is.False, "the second is due 100 ms later");
        Assert.That(q.TryTakeDue(game, 1400, out int b), Is.True);
        Assert.That(b, Is.EqualTo(2));
        Assert.That(q.Count, Is.Zero);
    }

    /// <summary>
    /// A packet of the old game connection still waiting when the game server changes (channel change, field server move) is
    /// dropped, not handled on the new connection after its first packets; with no connection nothing comes out.
    /// </summary>
    [Test]
    public void AConnectionChangeDropsTheWaitingPackets()
    {
        object old = new(), next = new();
        var q = new DelayedInbox<string>();
        q.Add(old, "old field", now: 0, delayMs: 300);
        Assert.That(q.TryTakeDue(null, 1000, out _), Is.False, "no connection: nothing is handled");
        Assert.That(q.Count, Is.Zero, "and the old connection's packets are gone");

        q.Add(old, "old field", now: 0, delayMs: 300);
        q.Add(next, "new field", now: 100, delayMs: 300);
        Assert.That(q.TryTakeDue(next, 1000, out string s), Is.True);
        Assert.That(s, Is.EqualTo("new field"), "the new connection's first packet, not the old one's");
        Assert.That(q.TryTakeDue(next, 1000, out _), Is.False);
    }
}
