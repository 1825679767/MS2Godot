using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>SyncValue (@gms 0x140c2bd20): the survival skins of a player.</summary>
public class SyncValuePacketTests {
    static ByteReader R(Action<ByteWriter> f) { var w = new ByteWriter(); f(w); return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()); }

    [Test]
    public void TheOpsAreTheClientsRecvOps() {
        Assert.That((ushort)Inbound.SyncValue, Is.EqualTo(0x120));
        Assert.That(RcLane.Gms2Inbound(Inbound.SyncValue), Is.EqualTo(0x122));
    }

    [Test]
    public void ModeZeroIsOneValue() {
        var m = SyncValueMessage.Read(R(w => { w.WriteByte(0); w.WriteInt(77); w.WriteInt(1); w.WriteString("50600213"); }));
        Assert.That((m.Mode, m.ObjectId), Is.EqualTo(((byte)0, 77)));
        Assert.That(m.Values, Is.EqualTo(new[] { (1, "50600213") }));
    }

    [Test]
    public void ModeOneIsTheTable() {
        var m = SyncValueMessage.Read(R(w => {
            w.WriteByte(1); w.WriteInt(77); w.WriteInt(2);
            w.WriteInt(0); w.WriteString("105"); w.WriteInt(2); w.WriteString("40400068");
        }));
        Assert.That(m.Values, Is.EqualTo(new[] { (0, "105"), (2, "40400068") }));
        Assert.That(SyncValueMessage.Read(R(w => { w.WriteByte(1); w.WriteInt(77); w.WriteInt(0); })).Values, Is.Empty);
    }

    [Test]
    public void AnotherModeReadsNothingMore() =>
        Assert.That(SyncValueMessage.Read(R(w => { w.WriteByte(2); w.WriteInt(5); })).Values, Is.Empty);

    [Test]
    public void ALongerBodyIsRefused() =>
        Assert.That(() => SyncValueMessage.Read(R(w => { w.WriteByte(1); w.WriteInt(77); w.WriteInt(0); w.WriteByte(1); })), Throws.Exception);
}
