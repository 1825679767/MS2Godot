using System.Collections.Concurrent;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The read loop queues its last packet and then closes: the reader never takes the connection as over with that packet unread.</summary>
public class TransportTakeTests {
    [Test] public void APacketQueuedJustBeforeTheCloseIsStillTaken() {
        var queue = new ConcurrentQueue<int>();
        // the worst moment: the packet and the close both come while the reader asks whether the connection is closed
        bool open = true;
        bool Closed() { if (open) { open = false; queue.Enqueue(7); } return true; }
        Assert.That(TcpTransport.TryTake(queue, Closed, out int p, out bool ended), Is.True);
        Assert.That((p, ended), Is.EqualTo((7, false)));
        Assert.That(TcpTransport.TryTake(queue, Closed, out _, out ended), Is.False);
        Assert.That(ended, Is.True, "closed and nothing left");
    }

    [Test] public void AnOpenEmptyConnectionIsNotOver() {
        Assert.That(TcpTransport.TryTake(new ConcurrentQueue<int>(), () => false, out _, out bool ended), Is.False);
        Assert.That(ended, Is.False);
    }
}
