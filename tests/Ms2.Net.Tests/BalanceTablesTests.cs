using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The packets of the server extension BalanceTables (docs/server-extensions.md): command 6, bit 9.</summary>
public class BalanceTablesTests {
    static readonly ExtensionSet Agreed = ExtensionSet.Of(ServerExtension.BalanceTables);
    static readonly byte[] Hash = Enumerable.Range(1, 32).Select(i => (byte) i).ToArray();

    static RawPacket Packet(params byte[] body) => new(ProtocolProfile.Kms2525.Number(Inbound.Extension), body);
    static byte[] HashBody => new byte[] { 6, 0 }.Concat(Hash).ToArray();
    static readonly byte[] SetBody = { 6, 1, 5, 0, 0, 0, 3, 0, 0, 0, 0xA, 0xB, 0xC };

    [Test] public void TheClientAsksForTheExtension() {
        Assert.That(ExtensionSet.Implemented.Has(ServerExtension.BalanceTables));
        Assert.That((int) ServerExtension.BalanceTables, Is.EqualTo(9));
    }

    [Test] public void TheHashAndTheSetRead() {
        var hash = BalanceTablesMessage.Accept(Agreed, Packet(HashBody));
        Assert.That(hash.Hash, Is.EqualTo(Hash));
        Assert.That(hash.Deflated, Is.Null);
        var set = BalanceTablesMessage.Accept(Agreed, Packet(SetBody));
        Assert.That(set.Hash, Is.Null);
        Assert.That(set.RawSize, Is.EqualTo(5));
        Assert.That(set.Deflated, Is.EqualTo(new byte[] { 0xA, 0xB, 0xC }));
    }

    [Test] public void TheAskIsTheCommandAlone() {
        var w = new ByteWriter();
        new BalanceTablesAsk().Write(w);
        Assert.That(w.ToArray(), Is.EqualTo(new byte[] { 6 }));
        Assert.That(new BalanceTablesAsk().Op, Is.EqualTo(Outbound.Extension));
    }

    [Test] public void OnlyAnAgreedConnectionTakesOne() {
        Assert.That(BalanceTablesMessage.Accept(ExtensionSet.Empty, Packet(HashBody)), Is.Null);
        Assert.That(BalanceTablesMessage.Accept(ExtensionSet.Of(ServerExtension.ChannelLoad), Packet(HashBody)), Is.Null);
        Assert.That(BalanceTablesMessage.Accept(Agreed, Packet(5, 0)), Is.Null, "another command");
    }

    [Test] public void ACutLongOrUnknownOneDoesNotRead() {
        Assert.That(() => BalanceTablesMessage.Accept(Agreed, Packet(HashBody[..^1])), Throws.Exception, "a short hash");
        Assert.That(() => BalanceTablesMessage.Accept(Agreed, Packet(SetBody[..^1])), Throws.Exception, "fewer bytes than it says");
        Assert.That(() => BalanceTablesMessage.Accept(Agreed, Packet(SetBody.Append((byte) 0).ToArray())), Throws.Exception, "bytes after the set");
        Assert.That(() => BalanceTablesMessage.Accept(Agreed, Packet(6, 1, 5, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF)), Throws.Exception, "a size below 0");
        Assert.That(() => BalanceTablesMessage.Accept(Agreed, Packet(6, 2)), Throws.Exception, "kind 2");
    }
}
