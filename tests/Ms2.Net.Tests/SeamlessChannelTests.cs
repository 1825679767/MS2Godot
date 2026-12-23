using System.Net;
using System.Net.Sockets;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The channel change that keeps the field (docs/server-extensions.md, bit 7): the wire format, and that the field is
/// kept only with the ask and both servers' words for one map.</summary>
public class SeamlessChannelTests {
    const int Map = 2000001;
    static readonly ExtensionSet Bit = ExtensionSet.Of(ServerExtension.SeamlessChannel);

    static byte[] Body(Action<ByteWriter> write) {
        var w = new ByteWriter();
        write(w);
        return w.Buffer[..w.Length];
    }

    static RawPacket Word(params byte[] body) => new(0x7E00, body);
    static GameToGame Move(int map = Map, byte error = 0) => new(error, 1, 2, [127, 0, 0, 1], 1, map, 0x11);
    static RequestFieldEnter Entry(int map = Map, byte type = 0, byte instance = 0, int dungeon = 0) => new(0, map, type, instance, 0, dungeon, default, default, 0);

    [Test] public void TheAskIsTheCommandTheChannelAndTheMap() =>
        Assert.That(Body(new SeamlessChannelAsk(3, Map).Write), Is.EqualTo(new byte[] { 7, 3, 0, 0x81, 0x84, 0x1E, 0 }));

    [Test] public void TheClientAsksServersForTheBit() => Assert.That(ExtensionSet.Implemented.Has(ServerExtension.SeamlessChannel), Is.True);

    [Test] public void TheWordIsReadOnlyOnAnAgreedConnection() {
        var p = Word(7, 0x81, 0x84, 0x1E, 0);
        Assert.That(SeamlessChannelKept.Accept(Bit, p), Is.EqualTo(new SeamlessChannelKept(Map)));
        Assert.That(SeamlessChannelKept.Accept(ExtensionSet.Empty, p), Is.Null);
        Assert.That(SeamlessChannelKept.Accept(Bit, Word(1, 0, 0)), Is.Null, "another command");
        Assert.Catch(() => SeamlessChannelKept.Accept(Bit, Word(7, 1, 2)), "too short");
        Assert.Catch(() => SeamlessChannelKept.Accept(Bit, Word(7, 1, 2, 3, 4, 5)), "too long");
    }

    [Test] public void NothingIsAskedWithoutTheBitOrAFieldThatCanStay() {
        var move = new SeamlessChannelMove();
        Assert.That(move.Ask(ExtensionSet.Empty, 2, Map), Is.Null, "a stock server gets the retail bytes");
        Assert.That(move.Ask(Bit, 2, 0), Is.Null);
        Assert.That(move.Ask(Bit, 2, Map), Is.EqualTo(new SeamlessChannelAsk(2, Map)));
    }

    [Test] public void AMoveKeepsTheFieldOnlyWithTheAskAndTheWord() {
        var move = new SeamlessChannelMove();
        move.Granted(new SeamlessChannelKept(Map));
        Assert.That(move.Take(Move(), Map), Is.Zero, "a word nobody asked for");
        move.Ask(Bit, 2, Map);
        Assert.That(move.Take(Move(), Map), Is.Zero, "no word: a server that says no, or knows nothing of it");
        move.Ask(Bit, 2, Map); move.Granted(new SeamlessChannelKept(Map + 1));
        Assert.That(move.Take(Move(), Map), Is.Zero, "a word for another map");
        move.Ask(Bit, 2, Map); move.Granted(new SeamlessChannelKept(Map));
        Assert.That(move.Take(Move(), Map), Is.EqualTo(Map));
        Assert.That(move.Take(Move(), Map), Is.Zero, "used up by the move before");
    }

    [Test] public void AMoveElsewhereAnErrorOrAFieldThatChangedMeanwhileLoads() {
        var move = new SeamlessChannelMove();
        void Asked() { move.Ask(Bit, 2, Map); move.Granted(new SeamlessChannelKept(Map)); }
        Asked(); Assert.That(move.Take(Move(Map + 1), Map), Is.Zero, "the move names another field");
        Asked(); Assert.That(move.Take(Move(error: 3), Map), Is.Zero);
        Assert.That(move.Take(Move(), Map), Is.Zero, "the refused change used the ask up");
        Asked(); Assert.That(move.Take(Move(), 0), Is.Zero, "the field cannot stay any more");
        Asked(); move.Clear(); Assert.That(move.Take(Move(), Map), Is.Zero);
        Asked(); move.Ask(Bit, 3, 0); Assert.That(move.Take(Move(), Map), Is.Zero, "a new change without an ask");
    }

    [Test] public void TheEntryKeepsTheFieldOnlyAsTheSameOpenMap() {
        static GameEntry With(RequestFieldEnter f, int kept) => new(null, null, f) { KeptMap = kept };
        Assert.That(SeamlessChannelMove.Kept(With(Entry(), Map), Map), Is.True);
        Assert.That(SeamlessChannelMove.Kept(With(Entry(), 0), Map), Is.False, "the new server says nothing");
        Assert.That(SeamlessChannelMove.Kept(With(Entry(), Map), 0), Is.False, "the move did not keep it");
        Assert.That(SeamlessChannelMove.Kept(With(Entry(Map + 1), Map), Map), Is.False, "another map");
        Assert.That(SeamlessChannelMove.Kept(With(Entry(type: 2), Map), Map), Is.False);
        Assert.That(SeamlessChannelMove.Kept(With(Entry(instance: 8), Map), Map), Is.False);
        Assert.That(SeamlessChannelMove.Kept(With(Entry(dungeon: 5), Map), Map), Is.False);
    }

    static async Task<(ushort op, byte[] body)> ReadFrame(NetworkStream s, FakeServer srv) {
        var head = new byte[6];
        await s.ReadExactlyAsync(head);
        var frame = new byte[6 + BitConverter.ToInt32(head, 2)];
        head.CopyTo(frame, 0);
        await s.ReadExactlyAsync(frame.AsMemory(6));
        return srv.Read(frame);
    }

    static async Task<GameEntry> EnterWith(ExtensionSet offer) {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try {
            int port = ((IPEndPoint) listener.LocalEndpoint).Port;
            var srv = new FakeServer(5, 6, offer: offer);
            var accept = listener.AcceptTcpClientAsync();
            var enter = GameClient.EnterEndpointAsync("127.0.0.1", (ushort) port, 1, 42, new byte[16]);
            using var peer = await accept;
            var s = peer.GetStream();
            await s.WriteAsync(srv.HelloFrame);
            await ReadFrame(s, srv);   // ResponseVersion
            await s.WriteAsync(srv.Frame(Inbound.RequestKey));
            await ReadFrame(s, srv);   // ResponseKey
            await s.WriteAsync(srv.Frame(Inbound.MoveResult, w => w.WriteByte(0)));
            await s.WriteAsync(srv.Frame(Inbound.ServerEnter, srv.OwnEnter));
            await s.WriteAsync(srv.Frame(Inbound.Extension, w => { w.WriteByte(7); w.WriteInt(Map); }));
            await s.WriteAsync(srv.Frame(Inbound.RequestFieldEnter, w => {
                w.WriteByte(0); w.WriteInt(Map); w.WriteByte(0); w.WriteByte(0); w.WriteInt(0); w.WriteInt(0);
                for (int i = 0; i < 6; i++) w.WriteFloat(0);
                w.WriteInt(0);
            }));
            var (entry, game) = await enter;
            game.Dispose();
            return entry;
        } finally { listener.Stop(); }
    }

    [Test] public async Task TheEntryCarriesTheNewServersWord() {
        Assert.That((await EnterWith(Bit)).KeptMap, Is.EqualTo(Map));
        Assert.That((await EnterWith(ExtensionSet.Empty)).KeptMap, Is.Zero, "a stray packet from a server that never offered it");
    }
}
