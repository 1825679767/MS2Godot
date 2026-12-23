using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// Server extensions (docs/server-extensions.md): the offer block after the hello's 19 bytes, the request block after ResponseVersion
/// only when offered, the agreed set per connection, and the ChannelLoad command. A stock server's connection must stay byte for
/// byte as before.
/// </summary>
public class ServerExtensionTests {
    static byte[] Block(ushort version, ushort n, params byte[] tail) {
        var w = new ByteWriter();
        w.WriteInt((int) ExtensionBlock.Magic); w.WriteShort((short) version); w.WriteShort((short) n); w.WriteBytes(tail);
        return w.ToArray();
    }

    [Test] public void TheBlockRoundTrips() {
        var w = new ByteWriter();
        ExtensionBlock.Write(w, ExtensionSet.Of(ServerExtension.ChannelLoad));
        var bytes = w.ToArray();
        Assert.That(bytes, Is.EqualTo(Block(1, 1, 0x01)));
        Assert.That(ExtensionBlock.TryRead(bytes, out var set, out int used), Is.True);
        Assert.That(set.Has(ServerExtension.ChannelLoad), Is.True);
        Assert.That(used, Is.EqualTo(9));
    }

    [Test] public void ABlockThatIsNotOneMeansNoExtensions() {
        Assert.That(ExtensionBlock.TryRead(ReadOnlySpan<byte>.Empty, out var set, out _), Is.False, "nothing after the hello");
        Assert.That(set.IsEmpty);
        Assert.That(ExtensionBlock.TryRead(Block(1, 1, 0x01).AsSpan(0, 7), out set, out _), Is.False, "shorter than the header");
        Assert.That(set.IsEmpty);
        var other = Block(1, 1, 0x01); other[0] ^= 0xFF;
        Assert.That(ExtensionBlock.TryRead(other, out set, out _), Is.False, "another magic");
        Assert.That(ExtensionBlock.TryRead(Block(0, 1, 0x01), out set, out _), Is.False, "block version 0");
        Assert.That(ExtensionBlock.TryRead(Block(1, 3, 0x01), out set, out _), Is.False, "bits past the end");
        Assert.That(set.IsEmpty);
    }

    [Test] public void UnknownBitsALongerArrayAndALaterVersionRead() {
        // bits 0, 15 and 70: 70 is past what this build keeps, 15 is not defined; a later version adds 3 bytes after the bits
        var bytes = Block(2, 10, 0x01, 0x80, 0, 0, 0, 0, 0, 0, 0x40, 0, 0xAA, 0xBB, 0xCC);
        Assert.That(ExtensionBlock.TryRead(bytes, out var set, out int used), Is.True);
        Assert.That(used, Is.EqualTo(18), "header and bits; the later fields are skipped");
        Assert.That(set.Has(ServerExtension.ChannelLoad), Is.True);
        Assert.That(set.Intersect(ExtensionSet.Implemented), Is.EqualTo(ExtensionSet.Of(ServerExtension.ChannelLoad)), "unknown bits are never agreed");
    }

    [Test] public void AStockHelloOffersNothing() {
        var srv = new FakeServer(1, 2);
        Assert.That(Handshake.TryParse(srv.HelloFrame, out var hs, out int consumed), Is.True);
        Assert.That(hs.Offer.IsEmpty);
        Assert.That(consumed, Is.EqualTo(25));
    }

    [Test] public void AnOfferedHelloKeepsItsNineteenBytes() {
        var plain = new FakeServer(1, 2);
        var offered = new FakeServer(1, 2, offer: ExtensionSet.Of(ServerExtension.ChannelLoad));
        Assert.That(Handshake.TryParse(offered.HelloFrame, out var hs, out int consumed), Is.True);
        Assert.That(hs.Offer.Has(ServerExtension.ChannelLoad), Is.True);
        Assert.That(consumed, Is.EqualTo(34));
        Handshake.TryParse(plain.HelloFrame, out var stock, out _);
        Assert.That(hs with { Offer = ExtensionSet.Empty }, Is.EqualTo(stock), "the retail fields read the same");
        // the original client frames by the header length and reads its 17 bytes after the opcode (gamesocket.cpp:319)
        Assert.That(offered.HelloFrame.AsSpan(6, 19).ToArray(), Is.EqualTo(plain.HelloFrame.AsSpan(6, 19).ToArray()));
    }

    [Test] public void ResponseVersionWithoutAnOfferIsTheEightBytes() {
        var plain = ResponseVersion.For(ProtocolProfile.Kms2525);
        Assert.That(ClientSession.Answer(plain, ExtensionSet.Empty), Is.SameAs(plain));
        var w = new ByteWriter();
        ClientSession.Answer(plain, ExtensionSet.Empty).Write(w, ProtocolProfile.Kms2525);
        Assert.That(w.ToArray().Length, Is.EqualTo(8));
        var gms = new ByteWriter();
        ClientSession.Answer(ResponseVersion.For(ProtocolProfile.Gms2), ExtensionSet.Empty).Write(gms, ProtocolProfile.Gms2);
        Assert.That(gms.ToArray().Length, Is.EqualTo(7));
    }

    [Test] public void ResponseVersionToAnOfferCarriesTheRequest() {
        var answer = ClientSession.Answer(ResponseVersion.For(ProtocolProfile.Kms2525), ExtensionSet.Of(ServerExtension.ChannelLoad));
        var w = new ByteWriter();
        answer.Write(w, ProtocolProfile.Kms2525);
        var bytes = w.ToArray();
        Assert.That(bytes.Length, Is.EqualTo(18), "the request is what this client has: ChannelLoad, RemoteMotion, SessionResume, PacketCompression, SeamlessChannel, BalanceTables, WebLogin and DesignLabScript, two bit bytes");
        Assert.That(bytes.AsSpan(8).ToArray(), Is.EqualTo(Block(1, 2, 0xE5, 0x07)));
        Assert.That(ResponseVersion.Read(new ByteReader(bytes), ProtocolProfile.Kms2525), Is.EqualTo(answer));
        var garbage = bytes.Concat(new byte[] { 0 }).ToArray();
        Assert.Throws<InvalidDataException>(() => ResponseVersion.Read(new ByteReader(garbage), ProtocolProfile.Kms2525));
    }

    [Test] public void TheChannelLoadCommandReadsAndWrites() {
        var w = new ByteWriter();
        new ChannelLoadRequest().Write(w);
        Assert.That(w.ToArray(), Is.EqualTo(new byte[] { 1 }));
        var a = new ByteWriter();
        a.WriteByte(1); a.WriteShort(3); a.WriteShort(1); a.WriteByte(10); a.WriteShort(2); a.WriteByte(50); a.WriteShort(3); a.WriteByte(250);
        var load = ChannelLoadAnswer.Read(new ByteReader(a.ToArray()));
        Assert.That(load.Percent, Is.EqualTo(new Dictionary<int, int> { [1] = 10, [2] = 50, [3] = 100 }), "past 100 reads as full");
        var back = new ByteWriter();
        new ChannelLoadAnswer(new Dictionary<int, int> { [1] = 10 }).Write(back);
        Assert.That(ChannelLoadAnswer.Read(new ByteReader(back.ToArray())).Percent[1], Is.EqualTo(10));
        Assert.Throws<InvalidDataException>(() => ChannelLoadAnswer.Read(new ByteReader(new byte[] { 2, 0, 0 })), "another command");
    }

    // A ChannelLoad answer is taken only on a connection that agreed on ChannelLoad: a stray one on a connection that did not
    // (a stock server, or one whose offer the client did not take) is dropped unread, and so is another command.
    [Test] public void AStrayAnswerOnAConnectionThatDidNotAgreeIsNotTaken() {
        var a = new ByteWriter();
        a.WriteByte(1); a.WriteShort(1); a.WriteShort(1); a.WriteByte(90);
        var load = new RawPacket(0x7E00, a.ToArray());
        Assert.That(ChannelLoadAnswer.Accept(ExtensionSet.Empty, load), Is.Null, "not agreed");
        Assert.That(ChannelLoadAnswer.Accept(new ExtensionSet(2), load), Is.Null, "agreed on another bit only");
        Assert.That(ChannelLoadAnswer.Accept(ExtensionSet.Of(ServerExtension.ChannelLoad), load)?.Percent,
            Is.EqualTo(new Dictionary<int, int> { [1] = 90 }));
        Assert.That(ChannelLoadAnswer.Accept(ExtensionSet.Of(ServerExtension.ChannelLoad), new RawPacket(0x7E00, new byte[] { 0xEE, 0, 0 })), Is.Null, "another command");
        Assert.Catch(() => ChannelLoadAnswer.Accept(ExtensionSet.Of(ServerExtension.ChannelLoad), new RawPacket(0x7E00, new byte[] { 1, 0, 0, 9 })), "bytes past the answer");
    }

    [Test] public void TheDesignLabScriptCommandReadsAndWrites() {
        var bytes = new byte[] { 3, 7, 0, 0, 0, 0, 0, 0, 0, 2, 0, 0, 0, 4, 0, (byte) 'a', (byte) '\n', 0xC3, 0xA9 };
        var m = DesignLabScriptMessage.Read(new ByteReader(bytes));
        Assert.That(m, Is.EqualTo(new DesignLabScriptMessage(7, 2, "a\n\u00e9")));
        var w = new ByteWriter();
        m.Write(w);
        Assert.That(w.ToArray(), Is.EqualTo(bytes));
        var full = new DesignLabScriptMessage(long.MaxValue, 1, new string('x', ushort.MaxValue));
        var big = new ByteWriter();
        full.Write(big);
        Assert.That(DesignLabScriptMessage.Read(new ByteReader(big.ToArray())), Is.EqualTo(full), "the longest script a project holds");
        Assert.Throws<InvalidOperationException>(() => new DesignLabScriptMessage(7, 1, new string('x', ushort.MaxValue + 1)).Write(new ByteWriter()));
        Assert.That(DesignLabScriptMessage.Read(new ByteReader(new byte[] { 3, 7, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0 })).Script, Is.Empty);
    }

    // A project's script is taken only on a connection that agreed on the bit; a broken one throws (the session logs and drops it).
    [Test] public void AStrayOrBrokenDesignLabScriptIsNotTaken() {
        Assert.That((int) ServerExtension.DesignLabScript, Is.EqualTo(10), "bit 9 is the balance tables'");
        var w = new ByteWriter();
        new DesignLabScriptMessage(7, 2, "a()").Write(w);
        var body = w.ToArray();
        var agreed = ExtensionSet.Of(ServerExtension.DesignLabScript);
        Assert.That(DesignLabScriptMessage.Accept(ExtensionSet.Empty, new RawPacket(0x7E00, body)), Is.Null, "not agreed");
        Assert.That(DesignLabScriptMessage.Accept(ExtensionSet.Of(ServerExtension.ChannelLoad), new RawPacket(0x7E00, body)), Is.Null, "another bit only");
        Assert.That(DesignLabScriptMessage.Accept(agreed, new RawPacket(0x7E00, body))?.Script, Is.EqualTo("a()"));
        Assert.That(DesignLabScriptMessage.Accept(agreed, new RawPacket(0x7E00, new byte[] { 1, 0, 0 })), Is.Null, "another command");
        Assert.That(DesignLabScriptMessage.Accept(agreed, new RawPacket(0x7E00, System.Array.Empty<byte>())), Is.Null, "no command");
        Assert.Catch(() => DesignLabScriptMessage.Accept(agreed, new RawPacket(0x7E00, body.Append((byte) 0).ToArray())), "bytes past the script");
        Assert.Catch(() => DesignLabScriptMessage.Accept(agreed, new RawPacket(0x7E00, body[..^1])), "a script cut short");
        body[1] = 0;
        Assert.Catch(() => DesignLabScriptMessage.Accept(agreed, new RawPacket(0x7E00, body)), "no project");
    }

    // The login flow to the server list on loopback: hello, ResponseVersion, RequestLogin, ResponseLogin, LoginResult, ServerList.
    static async Task<(ServerListAnswer answer, byte[] responseVersion, long ms, ExtensionSet agreed)> ServerListFrom(FakeServer srv, Action<NetworkStream> afterList) {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        try {
            var accept = l.AcceptTcpClientAsync();
            using var t = new TcpTransport();
            var listing = new LoginClient(t).ServerListAsync("127.0.0.1", ((IPEndPoint) l.LocalEndpoint).Port, "userKR", "pw");
            using var client = await accept;
            var s = client.GetStream();
            await s.WriteAsync(srv.HelloFrame);
            var (_, version) = await ReadFrame(s, srv);
            await s.WriteAsync(srv.Frame(Inbound.RequestLogin));
            await ReadFrame(s, srv);
            await s.WriteAsync(srv.Frame(Inbound.LoginResult, w => {
                w.WriteByte(0); w.WriteInt(0); w.WriteUnicodeString(""); w.WriteLong(42); w.WriteLong(0); w.WriteInt(0); w.WriteByte(0); w.WriteByte(0);
            }));
            var clock = Stopwatch.StartNew();
            await s.WriteAsync(srv.Frame(Inbound.ServerList, w => { w.WriteString("live"); w.WriteByte(0); }));
            afterList(s);
            var answer = await listing.WaitAsync(TimeSpan.FromSeconds(10));
            return (answer, version, clock.ElapsedMilliseconds, t.Session.Extensions);
        } finally { l.Stop(); }
    }

    static async Task<(ushort op, byte[] body)> ReadFrame(NetworkStream s, FakeServer srv) {
        var head = new byte[6]; await s.ReadExactlyAsync(head);
        var frame = new byte[6 + BitConverter.ToInt32(head, 2)]; head.CopyTo(frame, 0);
        await s.ReadExactlyAsync(frame.AsMemory(6));
        return srv.Read(frame);
    }

    static byte[] LoadFrame(FakeServer srv) => srv.Frame(Inbound.Extension, w => { w.WriteByte(1); w.WriteShort(2); w.WriteShort(1); w.WriteByte(80); w.WriteShort(2); w.WriteByte(5); });

    [Test] public async Task AStockServerGetsTheOldLoginAndTheListComesAtOnce() {
        var srv = new FakeServer(1, 2);
        var (answer, version, ms, agreed) = await ServerListFrom(srv, _ => { });
        Assert.That(version.Length, Is.EqualTo(8), "ResponseVersion as before");
        Assert.That(agreed.IsEmpty);
        Assert.That(answer.ChannelLoad, Is.Null);
        Assert.That(ms, Is.LessThan(LoginClient.ChannelLoadWaitMs / 2), "no wait for a load a stock server never sends");
    }

    [Test] public async Task AStockServersStrayExtensionOpcodeIsNotRead() {
        var srv = new FakeServer(1, 2);
        var (answer, _, _, _) = await ServerListFrom(srv, s => s.Write(LoadFrame(srv)));
        Assert.That(answer.ChannelLoad, Is.Null, "the client did not agree on the load, so it does not take one");
    }

    [Test] public async Task AnOfferingServersLoadComesWithTheList() {
        var srv = new FakeServer(1, 2, offer: ExtensionSet.Of(ServerExtension.ChannelLoad));
        var (answer, version, _, agreed) = await ServerListFrom(srv, s => s.Write(LoadFrame(srv)));
        Assert.That(version.Length, Is.EqualTo(18), "ResponseVersion and the request block (two bit bytes: ChannelLoad and WebLogin)");
        Assert.That(agreed.Has(ServerExtension.ChannelLoad), Is.True);
        Assert.That(answer.ChannelLoad, Is.EqualTo(new Dictionary<int, int> { [1] = 80, [2] = 5 }));
    }

    [Test] public async Task AnOfferingServerThatSendsNoLoadStillGivesTheList() {
        var srv = new FakeServer(1, 2, offer: ExtensionSet.Of(ServerExtension.ChannelLoad));
        var (answer, _, ms, _) = await ServerListFrom(srv, _ => { });
        Assert.That(answer.List, Is.Not.Null);
        Assert.That(answer.ChannelLoad, Is.Null);
        Assert.That(ms, Is.LessThan(LoginClient.ChannelLoadWaitMs + 2000), "the wait is bounded");
    }

    [Test] public async Task AnOfferOfOnlyUnknownBitsAgreesOnNothing() {
        var srv = new FakeServer(1, 2, offer: new ExtensionSet(1UL << 40));
        var (answer, version, _, agreed) = await ServerListFrom(srv, s => s.Write(LoadFrame(srv)));
        Assert.That(version.Length, Is.EqualTo(18), "the client still says what it has");
        Assert.That(agreed.IsEmpty);
        Assert.That(answer.ChannelLoad, Is.Null);
    }

    [Test]
    public void EveryExtensionCommandHasItsOwnNumber() {
        var names = Enum.GetNames<ExtensionCommand>();
        var numbers = names.Select(n => (byte) Enum.Parse<ExtensionCommand>(n)).ToArray();
        Assert.That(numbers, Is.Unique, "two features on one command number read each other's packets");
        Assert.That(ExtensionCommand.DesignLabScript, Is.EqualTo((ExtensionCommand) 3));
        Assert.That(ExtensionCommand.RemoteMotion, Is.EqualTo((ExtensionCommand) 4));
    }
}
