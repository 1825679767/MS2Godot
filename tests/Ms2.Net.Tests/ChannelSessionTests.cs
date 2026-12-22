using System.Net;
using System.Net.Sockets;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// DynamicChannel 0xA7 (CNetworkService::OnDynamicChannel @0x14153c4b0, networkservice.cpp:977-989) and channel-move
/// endpoint entry (GameClient.EnterEndpointAsync for RestoreServerAddress, networkservice.cpp:582).
/// </summary>
public class ChannelSessionTests {
    static byte[] Body(Action<ByteWriter> write) {
        var w = new ByteWriter();
        write(w);
        return w.Buffer[..w.Length];
    }

    static async Task<(ushort op, byte[] body)> ReadFrame(NetworkStream s, FakeServer srv) {
        var head = new byte[6];
        await s.ReadExactlyAsync(head);
        var frame = new byte[6 + BitConverter.ToInt32(head, 2)];
        head.CopyTo(frame, 0);
        await s.ReadExactlyAsync(frame.AsMemory(6));
        return srv.Read(frame);
    }

    [Test] public void DynamicChannelMode1RejectsTrailingBytes() {
        var raw = Body(w => { w.WriteByte(1); w.WriteShort(2); w.WriteShort(1); w.WriteShort(2); w.WriteByte(0xFF); });
        Assert.Throws<PacketLayoutException>(() => DynamicChannelMessage.Read(new ByteReader(raw)));
    }

    [Test] public void DynamicChannelMode0RejectsTrailingBytes() {
        var raw = Body(w => { w.WriteByte(0); for (int i = 0; i < 8; i++) w.WriteShort((short) i); w.WriteByte(0xFF); });
        Assert.Throws<PacketLayoutException>(() => DynamicChannelMessage.Read(new ByteReader(raw)));
    }

    [Test] public async Task EnterEndpointAsyncConnectsToRestoredServerAddressWithMoveTokens() {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint) listener.LocalEndpoint).Port;
        var srv = new FakeServer(5, 6);
        var accept = listener.AcceptTcpClientAsync();
        var machine = Enumerable.Range(1, 16).Select(i => (byte) i).ToArray();
        var enter = GameClient.EnterEndpointAsync("127.0.0.1", (ushort) port, 0x0506070801020304UL, 42, machine);
        var s = (await accept).GetStream();
        await s.WriteAsync(srv.HelloFrame);
        await ReadFrame(s, srv);   // ResponseVersion
        await s.WriteAsync(srv.Frame(Inbound.RequestKey));
        var (op, body) = await ReadFrame(s, srv);
        Assert.That(op, Is.EqualTo((ushort) Outbound.ResponseKey));
        var key = ResponseKey.Read(new ByteReader(body));
        Assert.That((key.AccountId, key.Token), Is.EqualTo((42L, 0x0506070801020304UL)));
        await s.WriteAsync(srv.Frame(Inbound.MoveResult, w => w.WriteByte(0)));
        await s.WriteAsync(srv.Frame(Inbound.ServerEnter, OwnEnter));
        await s.WriteAsync(srv.Frame(Inbound.RequestFieldEnter, w => {
            w.WriteByte(0); w.WriteInt(2000001); w.WriteByte(0); w.WriteByte(0); w.WriteInt(0); w.WriteInt(0);
            w.WriteFloat(0); w.WriteFloat(0); w.WriteFloat(0); w.WriteFloat(0); w.WriteFloat(0); w.WriteFloat(0); w.WriteInt(0);
        }));
        var (e, game) = await enter.WaitAsync(TimeSpan.FromSeconds(10));
        using (game) Assert.That(e.Field.MapId, Is.EqualTo(2000001));
        listener.Stop();
    }

    static void FieldEnter(ByteWriter w) {
        w.WriteByte(0); w.WriteInt(2000001); w.WriteByte(0); w.WriteByte(0); w.WriteInt(0); w.WriteInt(0);
        for (int i = 0; i < 6; i++) w.WriteFloat(0);
        w.WriteInt(0);
    }

    static void OwnEnter(ByteWriter w) {
        w.WriteInt(7); w.WriteLong(20000000000); w.WriteShort(1); w.WriteLong(100); w.WriteLong(50); w.WriteLong(9);
        for (int i = 0; i < 14; i++) w.WriteLong(i);
        w.WriteUnicodeString("pic"); w.WriteByte(0);
        w.WriteShort(1); w.WriteInt(2000001); w.WriteShort(0);
        w.WriteLong(0); w.WriteUnicodeString(""); w.WriteUnicodeString("u1"); w.WriteUnicodeString("u2"); w.WriteUnicodeString("u3");
    }

    /// <summary>An entry against a server that sends these frames after the MoveResult.</summary>
    static async Task<(GameEntry Entry, string LastFault)> Enter(int timeoutMs, Func<FakeServer, byte[][]> frames) {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try {
            var srv = new FakeServer(5, 6);
            var accept = listener.AcceptTcpClientAsync();
            var enter = GameClient.EnterEndpointAsync("127.0.0.1", (ushort) ((IPEndPoint) listener.LocalEndpoint).Port, 7, 42, new byte[16], timeoutMs: timeoutMs);
            using var client = await accept;
            var s = client.GetStream();
            await s.WriteAsync(srv.HelloFrame);
            await ReadFrame(s, srv);   // ResponseVersion
            await s.WriteAsync(srv.Frame(Inbound.RequestKey));
            await ReadFrame(s, srv);   // ResponseKey
            await s.WriteAsync(srv.Frame(Inbound.MoveResult, w => w.WriteByte(0)));
            foreach (var f in frames(srv)) await s.WriteAsync(f);
            var (e, game) = await enter.WaitAsync(TimeSpan.FromSeconds(10));
            using (game) return (e, game.LastFault);
        } finally { listener.Stop(); }
    }

    [Test] public async Task ABadPacketDuringTheEntryDoesNotEndIt() {
        var (entry, fault) = await Enter(8000, srv => new[] {
            srv.Frame(Inbound.SyncNumber, w => w.WriteByte(1)),
            srv.Frame(Inbound.ServerEnter, OwnEnter),
            srv.Frame(Inbound.RequestFieldEnter, w => w.WriteByte(0)),
            srv.Frame(Inbound.RequestFieldEnter, FieldEnter),
        });
        Assert.That(entry.Field.MapId, Is.EqualTo(2000001));
        Assert.That(fault, Does.Contain(nameof(Inbound.RequestFieldEnter)));
    }

    /// <summary>The own object and character ids are ServerEnter's: without one that read, the entry fails and names the packet; it
    /// does not hand over a field with no own player.</summary>
    [Test] public void AnEntryWhoseServerEnterDoesNotReadFails() {
        var e = Assert.ThrowsAsync<IOException>(() => Enter(8000, srv => new[] {
            srv.Frame(Inbound.ServerEnter, w => w.WriteByte(1)),
            srv.Frame(Inbound.RequestFieldEnter, FieldEnter),
        }));
        Assert.That(e.Message, Does.Contain("a packet was dropped").And.Contain(nameof(Inbound.ServerEnter)));
    }

    [Test] public void AnEntryThatFailsNamesThePacketItDropped() {
        var e = Assert.ThrowsAsync<TimeoutException>(() => Enter(400, srv => new[] { srv.Frame(Inbound.RequestFieldEnter, w => w.WriteByte(0)) }));
        Assert.That(e.Message, Does.Contain("a packet was dropped").And.Contain(nameof(Inbound.RequestFieldEnter)));
    }

    /// <summary>A packet that did not read, and then the connection's end: the owner still has the packet's warning to take before it
    /// handles the close.</summary>
    [Test] public async Task TheWarningOfABadLastPacketIsTakenBeforeTheClose() {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try {
            var srv = new FakeServer(5, 6);
            var accept = listener.AcceptTcpClientAsync();
            using var game = new TcpTransport();
            var closed = new TaskCompletionSource();
            game.Closed += () => closed.TrySetResult();
            await game.ConnectAsync("127.0.0.1", ((IPEndPoint) listener.LocalEndpoint).Port);
            using (var client = await accept) {
                var s = client.GetStream();
                await s.WriteAsync(srv.HelloFrame);
                await ReadFrame(s, srv);   // ResponseVersion
                await s.WriteAsync(srv.Frame(Inbound.RequestHeartbeat));   // no body
            }
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            while (game.Incoming.TryDequeue(out _)) { }
            Assert.That((game.IsClosed, game.IsDrained), Is.EqualTo((true, false)));
            Assert.That(game.Faults.TryDequeue(out var fault), Is.True);
            Assert.That(fault, Does.Contain(nameof(Inbound.RequestHeartbeat)));
            Assert.That(game.IsDrained, Is.True);
        } finally { listener.Stop(); }
    }
}
