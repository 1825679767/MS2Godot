using System.Net;
using System.Net.Sockets;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>A server's notice while the client is on its way in (CSceneStateMulti::OnNotice @0x14174f4c0, scenestatemulti.cpp:689):
/// at character select, on a map change (the same entry) and on the return to character select, in both servers' packet numbers.</summary>
[TestFixture(false)]
[TestFixture(true)]
public class EntryNoticeTests(bool gms2) {
    static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    /// <summary>The notice's bytes are the same for both: kind, flags, a plain text; a kind 4 with flags 0x10 has a time behind it.</summary>
    byte[] Notice(FakeServer srv, byte kind, ushort flags, string text) => srv.Frame(Inbound.Notice, w => {
        w.WriteByte(kind); w.WriteShort((short) flags); w.WriteBool(false); w.WriteInt(1); w.WriteUnicodeString(text);
    });

    /// <summary>An entry against a server that sends <paramref name="frames"/> after its hello, then closes or stays.</summary>
    async Task<Task<(GameEntry entry, TcpTransport game)>> Enter(Func<FakeServer, IEnumerable<byte[]>> frames, bool close) {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        var srv = new FakeServer(5, 6, gms2: gms2);
        var accept = l.AcceptTcpClientAsync();
        var go = new LoginToGame(0, new byte[] { 127, 0, 0, 1 }, (ushort) ((IPEndPoint) l.LocalEndpoint).Port, 1, 1, "");
        var enter = GameClient.EnterAsync(go, 1, new byte[16]);
        var c = await accept; var s = c.GetStream();
        await s.WriteAsync(srv.HelloFrame);
        foreach (var f in frames(srv)) await s.WriteAsync(f);
        if (close) c.Client.Shutdown(SocketShutdown.Send);   // the client reads all of it, then the end
        l.Stop();
        return enter;
    }

    [TestCase((ushort) 0x40)]
    [TestCase((ushort) 4)]
    public async Task AKindFiveNoticeEndsTheEntryWithItsText(int flags) {
        var enter = await Enter(srv => [Notice(srv, 5, (ushort) flags, "sold out")], close: false);
        var e = Assert.ThrowsAsync<EntryNoticeException>(async () => await enter.WaitAsync(Wait));
        Assert.That((e!.Notice.Kind, e.Notice.Text.Text, e.Gms2), Is.EqualTo(((byte) 5, "sold out", gms2)));
    }

    [Test] public async Task AMessageBoxNoticeIsTheReasonOfTheCloseBehindIt() {
        var enter = await Enter(srv => [Notice(srv, 4, 0x40, "first"), Notice(srv, 4, 0x40, "last"), Notice(srv, 4, 1, "a chat line")], close: true);
        var e = Assert.ThrowsAsync<EntryNoticeException>(async () => await enter.WaitAsync(Wait));
        Assert.That(e!.Notice.Text.Text, Is.EqualTo("last"));
        Assert.That(e.InnerException, Is.InstanceOf<IOException>());
    }

    [Test] public async Task AMessageBoxNoticeIsTheReasonOfTheRefusedKeyBehindIt() {
        var enter = await Enter(srv => [Notice(srv, 4, 0x40, "why"), srv.Frame(Inbound.MoveResult, w => w.WriteByte(3))], close: false);
        var e = Assert.ThrowsAsync<EntryNoticeException>(async () => await enter.WaitAsync(Wait));
        Assert.That(e!.Notice.Text.Text, Is.EqualTo("why"));
        Assert.That((e.InnerException as MoveRefusedException)?.Error, Is.EqualTo(3));
    }

    /// <summary>A server that says nothing, or only a line no message box is for: the failure is as it was.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task WithoutAMessageBoxNoticeTheFailureIsAsBefore(bool chatLine) {
        var enter = await Enter(srv => chatLine ? [Notice(srv, 4, 1, "a chat line")] : [], close: true);
        var e = Assert.CatchAsync<IOException>(async () => await enter.WaitAsync(Wait));
        Assert.That(e, Is.Not.InstanceOf<EntryNoticeException>());
        Assert.That(e!.Message, Does.StartWith("game connection closed"));
    }

    /// <summary>A notice whose bytes end too early is left out, as every other packet of the entry is.</summary>
    [Test] public async Task ABrokenNoticeDoesNotEndTheEntry() {
        var enter = await Enter(srv => [srv.Frame(Inbound.Notice, w => { w.WriteByte(5); w.WriteShort(0x40); }), srv.Frame(Inbound.MoveResult, w => w.WriteByte(3))], close: false);
        var e = Assert.ThrowsAsync<MoveRefusedException>(async () => await enter.WaitAsync(Wait));
        Assert.That(e!.Error, Is.EqualTo(3));
    }

    /// <summary>An entry that goes well keeps the message box notices for the game: the one from before the key, which was lost, and the later ones in their order.</summary>
    [Test] public async Task AGoodEntryReplaysTheNotices() {
        var enter = await Enter(srv => [
            Notice(srv, 4, 0x40, "before"), Notice(srv, 4, 1, "a chat line"),
            srv.Frame(Inbound.MoveResult, w => w.WriteByte(0)),
            Notice(srv, 4, 0x40, "after"), Notice(srv, 5, 4, "not an end in the game state"),
            srv.Frame(Inbound.ServerEnter, srv.OwnEnter),
            srv.Frame(Inbound.RequestFieldEnter, w => {
                w.WriteByte(0); w.WriteInt(2000001); w.WriteByte(0); w.WriteByte(0); w.WriteInt(0); w.WriteInt(0);
                for (int i = 0; i < 6; i++) w.WriteFloat(0);
                w.WriteInt(55);
            }),
        ], close: false);
        var (entry, game) = await enter.WaitAsync(Wait);
        using (game)
            Assert.That(entry.Early.Where(p => game.Is(p, Inbound.Notice)).Select(p => NoticeMessage.Read(p.Reader()).Text.Text),
                Is.EqualTo(new[] { "before", "after", "not an end in the game state" }));
    }

    [Test] public async Task ANoticeAfterTheKeyEndsTheEntryToo() {
        var enter = await Enter(srv => [srv.Frame(Inbound.MoveResult, w => w.WriteByte(0)), Notice(srv, 5, 0x40, "closed")], close: true);
        var e = Assert.ThrowsAsync<EntryNoticeException>(async () => await enter.WaitAsync(Wait));
        Assert.That(e!.Notice.Text.Text, Is.EqualTo("closed"));
    }

    async Task<Task<LoginOutcome>> Return(TcpTransport t, Func<FakeServer, IEnumerable<byte[]>> frames, bool close) {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        var srv = new FakeServer(5, 6, gms2: gms2);
        var accept = l.AcceptTcpClientAsync();
        var ret = new LoginClient(t).ReturnAsync("127.0.0.1", (ushort) ((IPEndPoint) l.LocalEndpoint).Port, 1, 1, null);
        var c = await accept; var s = c.GetStream();
        await s.WriteAsync(srv.HelloFrame);
        foreach (var f in frames(srv)) await s.WriteAsync(f);
        if (close) c.Client.Shutdown(SocketShutdown.Send);
        l.Stop();
        return ret;
    }

    [TestCase((byte) 5, false)]
    [TestCase((byte) 4, true)]
    public async Task TheReturnToCharacterSelectEndsWithTheText(byte kind, bool close) {
        using var t = new TcpTransport();
        var ret = await Return(t, srv => [Notice(srv, kind, 0x40, "why")], close);
        var e = Assert.ThrowsAsync<EntryNoticeException>(async () => await ret.WaitAsync(Wait));
        Assert.That((e!.Notice.Text.Text, e.Gms2), Is.EqualTo(("why", gms2)));
    }

    [Test] public async Task AReturnWithoutANoticeFailsAsBefore() {
        using var t = new TcpTransport();
        var ret = await Return(t, _ => [], close: true);
        Assert.That(Assert.CatchAsync(async () => await ret.WaitAsync(Wait)), Is.Not.InstanceOf<EntryNoticeException>().And.Not.InstanceOf<TimeoutException>());
    }

    [Test] public async Task AGoodReturnKeepsTheNotice() {
        using var t = new TcpTransport();
        var ret = await Return(t, srv => [
            Notice(srv, 4, 0x40, "welcome back"), srv.Frame(Inbound.MoveResult, w => w.WriteByte(0)),
            srv.Frame(Inbound.CharacterList, w => w.WriteByte((byte) CharacterListCommand.StartList)),
            srv.Frame(Inbound.CharacterList, w => { w.WriteByte((byte) CharacterListCommand.EndList); w.WriteByte(0); }),
        ], close: false);
        Assert.That((await ret.WaitAsync(Wait)).Notice?.Text.Text, Is.EqualTo("welcome back"));
    }
}
