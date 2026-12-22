using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// A connection lost in the middle of a send round (COutPacketBuffer::FUN_140208960, clientreconnectionstructs.cpp:71-87): every held
/// packet and the current one are numbered and copied, so the reconnect's retransmit has them.
/// </summary>
public class LostSendTests {
    /// <summary>A stream whose write number <paramref name="failAt"/> and every later one fail, as a reset socket's do.</summary>
    sealed class DyingStream(int failAt) : MemoryStream {
        public int Writes;
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default) =>
            ++Writes >= failAt ? ValueTask.FromException(new IOException("connection reset")) : ValueTask.CompletedTask;
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    public void EveryPacketOfARoundTheConnectionDiesInIsKeptForTheResend(int failAt) {
        var stream = new DyingStream(failAt);
        var ch = new MapleChannel(stream);
        ch.SetCiphers(new Maple2.PacketLib.Crypto.MapleCipher.Encryptor(FakeServer.Version, 5, FakeServer.Block), null);
        var o = new ReconnectionOptions();
        o[ReconnectionOptions.Enabled] = 1; o[ReconnectionOptions.BufferLimit] = 100_000;
        ch.SetReconnectOptions(o);
        for (byte i = 1; i <= 3; i++) ch.Out.PushPending((ushort) (0x20 + i), new[] { i });

        Assert.ThrowsAsync<IOException>(async () => await ch.SendAsync(new RequestQuit(4)));

        Assert.That(stream.Writes, Is.EqualTo(failAt), "nothing more is written to the dead connection");
        Assert.That(ch.Out.PendingCount, Is.Zero);
        Assert.That(ch.Out.Sequence, Is.EqualTo(4));
        var resent = new List<int>();
        ch.Out.Retransmit(0, (type, _) => resent.Add(type), ch.Profile);
        Assert.That(resent.Skip(1).SkipLast(1), Is.EqualTo(new[] { 0x21, 0x22, 0x23, ch.Profile.Number(Outbound.RequestQuit) }));
    }
}
