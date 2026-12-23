using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The PacketCompression extension (docs/server-extensions.md, bit 6): the packets of a compressed frame come out one by one, in their
/// order among the plain ones, and count as if each had come alone. Without the agreement such a frame is a packet nobody reads.
/// </summary>
public class PacketCompressionTests {
    static readonly ExtensionSet Bit = ExtensionSet.Of(ServerExtension.PacketCompression);

    /// <summary>The server's side of the stream.</summary>
    internal sealed class Packer {
        readonly MemoryStream frame = new();
        readonly DeflateStream deflate;
        public Packer() => deflate = new DeflateStream(frame, CompressionLevel.Fastest, true);

        /// <summary>The body of the extension packet: the command, the plain size, the deflated bytes.</summary>
        public byte[] Pack(params (Inbound op, byte[] body)[] packets) => Pack(null, packets);

        public byte[] Pack(int? claim, params (Inbound op, byte[] body)[] packets) {
            var plain = new MemoryStream();
            foreach (var (op, body) in packets) {
                Varint(plain, body.Length + 2);
                plain.Write(BitConverter.GetBytes((ushort) op)); plain.Write(body);
            }
            return PackPlain(plain.ToArray(), claim);
        }

        public byte[] PackPlain(byte[] plain, int? claim = null) {
            frame.SetLength(0);
            deflate.Write(plain); deflate.Flush();
            var packed = frame.ToArray();
            Assert.That(packed[^4..], Is.EqualTo(new byte[] { 0, 0, 0xFF, 0xFF }));
            var body = new MemoryStream();
            body.WriteByte((byte) ExtensionCommand.Compressed);
            Varint(body, claim ?? plain.Length);
            body.Write(packed, 0, packed.Length - 4);
            return body.ToArray();
        }

        static void Varint(Stream to, int value) {
            for (; value > 127; value >>= 7) to.WriteByte((byte) (value | 128));
            to.WriteByte((byte) value);
        }
    }

    static byte[] Body(int length, int seed) { var b = new byte[length]; new Random(seed).NextBytes(b.AsSpan(0, Math.Min(length, 12))); return b; }

    static (MapleChannel ch, FakeServer srv) Channel(bool unpacks) {
        var srv = new FakeServer(5, 6);
        var ch = new MapleChannel(new MemoryStream(srv.HelloFrame));
        ch.ReadHandshakeAsync().GetAwaiter().GetResult();
        ch.Unpacks = unpacks;
        return (ch, srv);
    }

    static byte[] Compressed(FakeServer srv, byte[] body) => srv.Frame(Inbound.Extension, w => w.WriteBytes(body));

    [Test] public void AFramesPacketsComeOutInOrderAmongThePlainOnes() {
        var (ch, srv) = Channel(true);
        var packer = new Packer();
        var sent = new List<(Inbound op, byte[] body)>();
        for (int round = 0; round < 4; round++) {
            var a = (Inbound.UserSync, Body(40, 1)); var b = (Inbound.Stat, Body(0, 2)); var c = (Inbound.LoadCubes, Body(300_000, 3)); var d = (Inbound.GameToGame, Body(20, round));
            ch.Feed(Compressed(srv, packer.Pack(a, b, c)));
            ch.Feed(srv.Frame(d.Item1, w => w.WriteBytes(d.Item2)));
            ch.Feed(Compressed(srv, packer.Pack(a)));
            sent.AddRange([a, b, c, d, a]);
        }
        foreach (var (op, body) in sent) {
            Assert.That(ch.TryRead(out var p), Is.True);
            Assert.That(p.Opcode, Is.EqualTo((ushort) op));
            Assert.That(p.Body.AsSpan().SequenceEqual(body), Is.True, op.ToString());
        }
        Assert.That(ch.TryRead(out _), Is.False);
    }

    [Test] public void WithoutTheAgreementAFrameIsAPacketLikeAnyOther() {
        var (ch, srv) = Channel(false);
        var body = new Packer().Pack((Inbound.UserSync, Body(40, 1)));
        ch.Feed(Compressed(srv, body));
        Assert.That(ch.TryRead(out var p), Is.True);
        Assert.That((p.Opcode, p.Body), Is.EqualTo(((ushort) Inbound.Extension, body)));
    }

    [Test] public void OtherExtensionPacketsPassInAndOutOfAFrame() {
        var (ch, srv) = Channel(true);
        byte[] load = [(byte) ExtensionCommand.ChannelLoad, 0, 0];
        ch.Feed(Compressed(srv, load));
        ch.Feed(Compressed(srv, new Packer().Pack((Inbound.Extension, load))));
        for (int i = 0; i < 2; i++) {
            Assert.That(ch.TryRead(out var p), Is.True);
            Assert.That(p.Body, Is.EqualTo(load));
        }
    }

    // A frame that claims more than the limit is refused before a byte of it is unpacked, one that holds less than it claims or
    // whose lengths do not fit is refused too: the stream cannot go on after any of them.
    [Test] public void ABrokenFrameThrows() {
        void Refused(byte[] body, string why) {
            var (ch, srv) = Channel(true);
            ch.Feed(Compressed(srv, body));
            Assert.Throws<InvalidDataException>(() => ch.TryRead(out _), why);
        }
        var one = (Inbound.UserSync, Body(40, 1));
        Refused(new Packer().Pack(PacketInflater.MaxPlain + 1, one), "over the limit");
        Refused(new Packer().Pack(0, one), "nothing");
        Refused(new Packer().Pack(500, one), "less than it claims");
        Refused([(byte) ExtensionCommand.Compressed], "no size");
        Refused([(byte) ExtensionCommand.Compressed, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF], "a size without an end");
        Refused(new Packer().PackPlain([5, 0x1C, 0]), "a packet past the end");
        Refused(new Packer().PackPlain([1, 0x1C]), "a packet without an opcode");
        Refused([(byte) ExtensionCommand.Compressed, 4, 0xFF, 0xFF, 0xFF, 0xFF], "not deflated");
        Refused([.. new Packer().Pack(one), .. new byte[4096]], "far more behind the packets");
    }

    [Test] public void AFullFrameReads() {
        var (ch, srv) = Channel(true);
        var body = Body(PacketInflater.MaxPlain - 5, 1);
        ch.Feed(Compressed(srv, new Packer().Pack((Inbound.LoadCubes, body))));
        Assert.That(ch.TryRead(out var p), Is.True);
        Assert.That(p.Body.AsSpan().SequenceEqual(body), Is.True);
    }

    /// <summary>What does not compress grows a little: the limit on a frame's own bytes leaves room for it, at every size.</summary>
    [Test] public void WhatDoesNotCompressReads() {
        var (ch, srv) = Channel(true);
        var packer = new Packer();
        foreach (int length in new[] { 0, 1, 14, 100, 1000, 16_384, 70_000, 1_000_000 }) {
            var body = new byte[length]; new Random(length).NextBytes(body);
            ch.Feed(Compressed(srv, packer.Pack((Inbound.LoadCubes, body))));
            Assert.That(ch.TryRead(out var p), Is.True);
            Assert.That(p.Body.AsSpan().SequenceEqual(body), Is.True, $"{length}");
        }
    }

    /// <summary>A packet out of a frame costs no more than a plain one (its body, and its share of the decrypted frame).</summary>
    [Test] public void APacketOfAFrameAllocatesNoMoreThanAPlainOne() {
        long Bytes(bool compressed) {
            var (ch, srv) = Channel(true);
            var packer = new Packer();
            var packets = Enumerable.Range(0, 4).Select(i => (Inbound.UserSync, Body(60, i))).ToArray();
            void Round() {
                if (compressed) ch.Feed(Compressed(srv, packer.Pack(packets)));
                else foreach (var (op, body) in packets) ch.Feed(srv.Frame(op, w => w.WriteBytes(body)));
            }
            for (int i = 0; i < 200; i++) { Round(); while (ch.TryRead(out _)) { } }
            for (int i = 0; i < 20; i++) Round();
            long before = GC.GetAllocatedBytesForCurrentThread();
            int read = 0;
            while (ch.TryRead(out _)) read++;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(read, Is.EqualTo(80));
            TestContext.Out.WriteLine($"{(compressed ? "compressed" : "plain")}: {bytes / 80} bytes a packet");
            return bytes;
        }
        Assert.That(Bytes(true), Is.LessThanOrEqualTo(Bytes(false)));
    }

    // Over a socket: the client asks only when offered, and each packet of a frame counts, so its answer to a Ping is the count of a
    // server that sent them one by one (the resume needs both to agree).
    [TestCase(true)]
    [TestCase(false)]
    public async Task TheSessionCountsThePacketsNotTheFrames(bool offered) {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var t = new TcpTransport();
        await t.ConnectAsync("127.0.0.1", ((IPEndPoint) listener.LocalEndpoint).Port);
        using var end = await listener.AcceptTcpClientAsync();
        var s = end.GetStream(); s.ReadTimeout = 10000;
        var srv = new FakeServer(5, 6, offer: offered ? Bit : null);
        await s.WriteAsync(srv.HelloFrame);
        async Task<(ushort op, byte[] body)> Read() {
            using var wait = new CancellationTokenSource(10000);
            var head = new byte[6]; await s.ReadExactlyAsync(head, wait.Token);
            var frame = new byte[6 + BitConverter.ToInt32(head, 2)]; head.CopyTo(frame, 0);
            await s.ReadExactlyAsync(frame.AsMemory(6), wait.Token);
            return srv.Read(frame);
        }
        Assert.That((await Read()).body, Has.Length.EqualTo(offered ? 18 : 8));
        var ping = (Inbound.Ping, new byte[4]);
        (Inbound, byte[])[] packets = [(Inbound.UserSync, Body(40, 1)), (Inbound.UserSync, Body(40, 2)), ping];
        if (offered) await s.WriteAsync(Compressed(srv, new Packer().Pack(packets)));
        else foreach (var (op, body) in packets) await s.WriteAsync(srv.Frame(op, w => w.WriteBytes(body)));
        var (pong, count) = await Read();
        Assert.That(pong, Is.EqualTo((ushort) Outbound.Pong));
        Assert.That(BitConverter.ToInt32(count), Is.EqualTo(4), "the hello and three packets");
        Assert.That(t.Session.Extensions.Has(ServerExtension.PacketCompression), Is.EqualTo(offered));
    }
}
