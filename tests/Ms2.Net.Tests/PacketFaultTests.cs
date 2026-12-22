using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ms2.Net;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// ProcessReceivedPackets @0x141538f80 (networkservice.cpp:557) drops a packet it cannot read and goes on with the next one: a
/// keepalive or reconnect packet the session cannot read costs only itself.
/// </summary>
public class PacketFaultTests {
    /// <summary>Reads the server's frames from the input, keeps what the client writes.</summary>
    sealed class Wire : Stream {
        readonly Stream input;
        public readonly MemoryStream Written = new();
        public Wire(Stream input) { this.input = input; }
        public override int Read(byte[] b, int o, int c) => input.Read(b, o, c);
        public override void Write(byte[] b, int o, int c) => Written.Write(b, o, c);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
    }

    static readonly Inbound[] Read = {
        Inbound.Ping, Inbound.ReconnectUnk, Inbound.FinalizeReconnect, Inbound.RequestHeartbeat, Inbound.RequestClientTickSync, Inbound.ResponseTimeSync,
    };

    [Test]
    public void APacketTheSessionCannotReadCostsOnlyItself([ValueSource(nameof(Read))] Inbound bad) {
        var srv = new FakeServer(0x0A0B0C0D, 0x01020304);
        var inbound = new MemoryStream();
        inbound.Write(srv.HelloFrame);
        inbound.Write(srv.Frame(bad));   // no body
        inbound.Write(srv.Frame(Inbound.RequestHeartbeat, w => w.WriteInt(5)));
        inbound.Position = 0;
        var wire = new Wire(inbound);
        var session = new ClientSession(new MapleChannel(wire));
        var faults = new List<(ushort Op, Exception Error)>();
        var received = new List<ushort>();
        session.PacketFault += (p, e) => faults.Add((p.Opcode, e));
        session.PacketReceived += p => received.Add(p.Opcode);
        Assert.ThrowsAsync<EndOfStreamException>(() => session.RunAsync(), "the read goes on to the end of the stream");
        Assert.That(faults.Select(f => f.Op), Is.EqualTo(new[] { (ushort) bad }));
        Assert.That(received, Is.EqualTo(new[] { (ushort) bad, (ushort) Inbound.RequestHeartbeat }), "the owner still gets both");
        Assert.That(wire.Written.Length, Is.GreaterThan(0));
    }
}
