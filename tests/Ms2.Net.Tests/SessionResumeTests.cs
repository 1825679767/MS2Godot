using System.Net;
using System.Net.Sockets;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The SessionResume extension (docs/server-extensions.md, bit 5): a lost connection resumes with the server's token, what the player asks for in
/// the gap is dropped, and without the bit nothing changes. The server side of each test is scripted on a loopback socket.
/// </summary>
public class SessionResumeTests {
    static readonly ExtensionSet Bit = ExtensionSet.Of(ServerExtension.SessionResume);
    static byte[] Token(byte seed) => Enumerable.Range(0, 32).Select(i => (byte) (seed + i)).ToArray();

    /// <summary>One client and the server's end of its current connection.</summary>
    sealed class Rig : IDisposable {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        ExtensionSet? offer;
        readonly bool gms2;
        Task<TcpClient> accept;
        TcpClient end;
        public FakeServer Srv;
        public NetworkStream S;
        public readonly TcpTransport T;
        public bool InGame = true;
        public int Ended, Shown, Hidden, GaveUp;
        public int Port => ((IPEndPoint) listener.LocalEndpoint).Port;

        public Rig(ExtensionSet? offer, bool gms2 = false) {
            this.offer = offer; this.gms2 = gms2;
            listener.Start();
            T = new TcpTransport { InGame = () => InGame };
            T.Reconnection.SetIdentity(11, 22, "machine");
            T.SessionEnded += () => Interlocked.Increment(ref Ended);
            T.ReconnectProgress += (_, _) => Interlocked.Increment(ref Shown);
            T.ReconnectProgressHidden += () => Interlocked.Increment(ref Hidden);
            T.ReconnectGaveUp += _ => Interlocked.Increment(ref GaveUp);
            Next();
        }

        void Next() => accept = listener.AcceptTcpClientAsync();

        /// <summary>Takes the client's next connection and shakes hands; returns the ResponseVersion body.</summary>
        public async Task<byte[]> Accept() {
            end = await accept.WaitAsync(TimeSpan.FromSeconds(10));
            Next();
            S = end.GetStream();
            Srv = new FakeServer(5, 6, gms2, offer);
            await S.WriteAsync(Srv.HelloFrame);
            return (await Read()).body;
        }

        public Task Send(Inbound op, Action<ByteWriter> body = null) => S.WriteAsync(Srv.Frame(op, body)).AsTask();

        public async Task<(ushort op, byte[] body)> Read() {
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var head = new byte[6];
            await S.ReadExactlyAsync(head, wait.Token);
            var frame = new byte[6 + BitConverter.ToInt32(head, 2)];
            head.CopyTo(frame, 0);
            await S.ReadExactlyAsync(frame.AsMemory(6), wait.Token);
            return Srv.Read(frame);
        }

        /// <summary>The first connection up to a session in the field: the key answered, then the resume's options, context and token.</summary>
        public async Task Enter(byte[] token, int seconds = 30) {
            await T.ConnectAsync("127.0.0.1", Port);
            await Accept();
            await Send(Inbound.RequestKey);
            await WaitFor(() => T.Session.FramesRead == 1);
            await T.SendAsync(new ResponseKey(11, 22, new byte[16]));
            await Read();
            int seen = T.Session.FramesRead;
            await Send(Inbound.Gvg, w => {
                w.WriteInt(1); w.WriteInt(43);
                var o = new int[ReconnectionOptions.Count];
                o[ReconnectionOptions.Enabled] = 1; o[ReconnectionOptions.BufferLimit] = 1 << 20; o[ReconnectionOptions.GiveUpSeconds] = seconds;
                o[ReconnectionOptions.MaxAttempts] = seconds; o[ReconnectionOptions.RetryDelaySeconds] = 1;
                foreach (int v in o) w.WriteInt(v);
            });
            await Send(Inbound.Reconnect, w => { w.WriteByte(ReconnectNotice.KindContext); w.WriteInt(1); w.WriteString("127.0.0.1"); w.WriteInt(Port); });
            if (token != null) await SendToken(token);
            await WaitFor(() => T.Reconnection.Context.Mode == 1 && T.Session.FramesRead == seen + (token == null ? 2 : 3));
        }

        public Task SendToken(byte[] token) => Send(Inbound.Extension, w => { w.WriteByte(5); w.WriteBytes(token); });

        public void Cut() => end.Close();

        public void StopOffering() => offer = null;

        /// <summary>The next connection up to the client's reconnect request, whose body it returns.</summary>
        public async Task<byte[]> Resume() {
            await Accept();
            await Send(Inbound.RequestKey);
            var (op, body) = await Read();
            Assert.That(op, Is.EqualTo((ushort) Outbound.Reconnect));
            return body;
        }

        /// <summary>The server takes the player back: a new token, its counts, the result.</summary>
        public async Task Take(byte[] token, int sequence, int received) {
            await SendToken(token);
            await Send(Inbound.FinalizeReconnect, w => { w.WriteInt(sequence); w.WriteInt(received); });
            await Send(Inbound.Reconnect, w => { w.WriteByte(ReconnectNotice.KindResult); w.WriteInt(1); });
        }

        public void Dispose() { T.Dispose(); end?.Dispose(); listener.Stop(); }
    }

    static async Task WaitFor(Func<bool> done) {
        for (int i = 0; i < 400 && !done(); i++) await Task.Delay(10);
        Assert.That(done(), Is.True, "timed out");
    }

    static byte[] TokenOf(byte[] request) {
        var r = new ByteReader(request);
        r.ReadByte(); r.ReadLong(); r.ReadLong(); r.ReadInt(); r.ReadInt(); r.ReadUnicodeString(); r.ReadInt(); r.ReadString(); r.ReadInt();
        return r.ReadBytes(r.Available);
    }

    [Test] public async Task TheTokenIsKeptAndNobodyElseSeesIt() {
        using var rig = new Rig(Bit);
        await rig.Enter(Token(1));
        Assert.That(rig.T.Reconnection.ResumeToken, Is.EqualTo(Token(1)));
        Assert.That(rig.T.Incoming.Any(p => rig.T.Is(p, Inbound.Extension)), Is.False, "a secret does not reach the owner's queue");
        Assert.That(rig.T.Faults, Is.Empty);
    }

    [Test] public async Task ATokenWithoutTheAgreedBitIsNotTaken() {
        using var rig = new Rig(ExtensionSet.Of(ServerExtension.ChannelLoad));
        await rig.Enter(Token(1));
        Assert.That(rig.T.Reconnection.ResumeToken, Is.Null);
        Assert.That(rig.T.Reconnection.Resumable, Is.False);
    }

    [Test] public async Task ATokenOfAnotherSizeIsAFaultAndNotTaken() {
        using var rig = new Rig(Bit);
        await rig.Enter(Token(1)[..31]);
        await WaitFor(() => !rig.T.Faults.IsEmpty);
        Assert.That(rig.T.Reconnection.ResumeToken, Is.Null);
        Assert.That(string.Join("\n", rig.T.Faults), Does.Not.Contain("01 02 03").And.Not.Contain("010203"), "the fault prints no bytes of it");
    }

    [Test] public async Task TheRequestCarriesTheTokenAndTheNextOneAfterAResume() {
        using var rig = new Rig(Bit);
        await rig.Enter(Token(1));
        int received = rig.T.Session.ReceivedCount;
        rig.Cut();
        Assert.That(TokenOf(await rig.Resume()), Is.EqualTo(Token(1)));
        await rig.Take(Token(100), received, 0);
        await WaitFor(() => rig.Hidden == 1);
        Assert.That(rig.T.Reconnection.IsReconnecting, Is.False);
        Assert.That(rig.T.IsClosed, Is.False);
        rig.Cut();
        Assert.That(TokenOf(await rig.Resume()), Is.EqualTo(Token(100)), "each resume renews it");
    }

    /// <summary>A server with the client's own reconnect but without the extension: the request ends at the port, as the original writes it.</summary>
    [Test] public async Task WithoutTheBitTheRequestHasNoToken() {
        using var rig = new Rig(null);
        await rig.Enter(null);
        rig.Cut();
        Assert.That(TokenOf(await rig.Resume()), Is.Empty);
    }

    /// <summary>The server came back without the extension during the gap: it gets no secret it did not agree to.</summary>
    [Test] public async Task TheTokenGoesOnlyToAConnectionThatAgreed() {
        using var rig = new Rig(Bit);
        await rig.Enter(Token(1));
        rig.StopOffering();
        rig.Cut();
        Assert.That(TokenOf(await rig.Resume()), Is.Empty);
    }

    [Test] public void TheTokenIsTheOnlyChangeToTheRequest() {
        var w = new ByteWriter();
        new ReconnectRequest(11, 22, 1, 3, "m", new ReconnectionContext(1, "h", 5)).Write(w);
        var with = new ByteWriter();
        new ReconnectRequest(11, 22, 1, 3, "m", new ReconnectionContext(1, "h", 5), Token(1)).Write(with);
        Assert.That(with.ToArray(), Is.EqualTo(w.ToArray().Concat(Token(1)).ToArray()));
    }

    /// <summary>What the player asks for while the notice is up is refused here: it is neither sent late nor sent twice. The packets sent before the
    /// cut go out again by number, then the field load's answer that the server waits for.</summary>
    [Test] public async Task RequestsMadeInTheGapAreDroppedAndUnackedOnesGoOutOnce() {
        using var rig = new Rig(Bit);
        await rig.Enter(Token(1));
        await rig.T.SendAsync(new RequestQuit(1)); await rig.Read();   // number 1: the server saw it
        await rig.T.SendAsync(new RequestQuit(2)); await rig.Read();   // number 2: lost with the connection, as the server tells it below
        int received = rig.T.Session.ReceivedCount;
        rig.Cut();
        await WaitFor(() => rig.Shown > 0);
        await rig.T.SendAsync(new RequestQuit(9));                     // a request in the gap
        await rig.T.SendAsync(new ResponseFieldEnter(77));
        await rig.Resume();
        await rig.T.SendAsync(new RequestQuit(8));                     // connected again, not taken back yet
        await rig.Take(Token(2), received, 1);
        await WaitFor(() => rig.Hidden == 1);
        await rig.T.SendAsync(new RequestQuit(3));

        var got = new List<(ushort op, byte[] body)>();
        for (int i = 0; i < 5; i++) got.Add(await rig.Read());
        Assert.That(got.Select(g => g.op), Is.EqualTo(new[] {
            (ushort) Outbound.ReconnectUnk, (ushort) Outbound.RequestQuit, (ushort) Outbound.FinalizeReconnect,
            (ushort) Outbound.ResponseFieldEnter, (ushort) Outbound.RequestQuit }));
        Assert.That(got[1].body, Is.EqualTo(new byte[] { 2 }));
        Assert.That(got[4].body, Is.EqualTo(new byte[] { 3 }));
    }

    /// <summary>The kept field answer must not overtake the server's result: it is numbered after the retransmit.</summary>
    [Test] public async Task AKeptPacketWaitsForTheServersResult() {
        using var rig = new Rig(Bit);
        await rig.Enter(Token(1));
        int received = rig.T.Session.ReceivedCount;
        rig.Cut();
        await WaitFor(() => rig.Shown > 0);
        await rig.T.SendAsync(new ResponseFieldEnter(77));
        await rig.Resume();
        await rig.Send(Inbound.Ping, w => w.WriteInt(0));   // answered with a control packet, which flushes held ones without the resume's guard
        var (op, _) = await rig.Read();
        Assert.That(op, Is.EqualTo((ushort) Outbound.Pong));
        await rig.Take(Token(2), received, 0);
        Assert.That((await rig.Read()).op, Is.EqualTo((ushort) Outbound.ReconnectUnk));
    }

    [Test] public async Task OutsideTheGameSceneAMapChangeResumesToo() {
        using var rig = new Rig(Bit);
        await rig.Enter(Token(1));
        rig.InGame = false;   // the loading screen
        int received = rig.T.Session.ReceivedCount;
        rig.Cut();
        await rig.Resume();
        await rig.Take(Token(2), received, 0);
        await WaitFor(() => rig.Hidden == 1);
        Assert.That(rig.T.IsClosed, Is.False);
    }

    [Test] public async Task ARefusalDuringAMapChangeEndsTheSession() {
        using var rig = new Rig(Bit);
        await rig.Enter(Token(1));
        rig.InGame = false;
        rig.Cut();
        await rig.Resume();
        await rig.Send(Inbound.Reconnect, w => w.WriteByte(ReconnectNotice.KindEnded));
        await WaitFor(() => rig.Ended == 1);
        Assert.That(rig.T.Reconnection.ResumeToken, Is.Null, "a refused token is not tried again");
    }

    /// <summary>The server sends the move and closes. That close is the move's, not a loss: no notice, no attempt.</summary>
    [Test] public async Task AServerMoveStartsNoReconnect([Values(Inbound.GameToGame, Inbound.GameToLogin)] Inbound op) {
        using var rig = new Rig(Bit);
        await rig.Enter(Token(1));
        await rig.Send(op, w => {
            w.WriteByte(0);
            if (op == Inbound.GameToGame) { w.WriteInt(1); w.WriteInt(2); w.WriteBytes(new byte[4]); w.WriteShort(5); w.WriteInt(2000001); w.WriteByte(0); }
            else { w.WriteBytes(new byte[4]); w.WriteShort(5); w.WriteInt(1); w.WriteInt(2); }
        });
        rig.Cut();
        await WaitFor(() => rig.T.IsClosed);
        Assert.That(rig.Shown, Is.Zero);
        Assert.That(rig.T.Incoming.Any(p => rig.T.Is(p, op)), Is.True, "the owner still gets the move");
    }

    [Test] public async Task ARefusedMoveKeepsTheToken() {
        using var rig = new Rig(Bit);
        await rig.Enter(Token(1));
        int seen = rig.T.Session.FramesRead;
        await rig.Send(Inbound.GameToGame, w => w.WriteByte(3));
        await WaitFor(() => rig.T.Session.FramesRead > seen);
        await rig.Send(Inbound.SyncNumber, w => w.WriteByte(1));
        await WaitFor(() => rig.T.Session.FramesRead > seen + 1);
        Assert.That(rig.T.Reconnection.Resumable, Is.True);
    }

    [Test] public async Task TheClocksGoOnAfterAResume() {
        using var rig = new Rig(Bit);
        await rig.Enter(Token(1));
        var before = rig.T.Session;
        int received = before.ReceivedCount;
        await Task.Delay(300);
        rig.Cut();
        await rig.Resume();
        await rig.Take(Token(2), received, 0);
        await WaitFor(() => rig.Hidden == 1);
        Assert.That(rig.T.Session, Is.Not.SameAs(before));
        Assert.That(rig.T.Session.Latency, Is.SameAs(before.Latency));
        Assert.That(rig.T.Session.ElapsedMs, Is.GreaterThanOrEqualTo(300));
    }

    /// <summary>A socket whose network went away says nothing: after ten silent seconds it is closed and the resume starts.</summary>
    [Test] public async Task ASilentConnectionIsGivenUpAndResumes() {
        using var rig = new Rig(Bit);
        await rig.Enter(Token(1));
        // the timer runs its own rounds beside these: at least nine calls short of the limit, one frame resets the count
        for (int i = 0; i < TcpTransport.SilentSeconds - 3; i++) rig.T.WatchSilence();
        Assert.That(rig.Shown, Is.Zero);
        int seen = rig.T.Session.FramesRead;
        await rig.Send(Inbound.SyncNumber, w => w.WriteByte(1));
        await WaitFor(() => rig.T.Session.FramesRead > seen);
        for (int i = 0; i < TcpTransport.SilentSeconds - 3; i++) rig.T.WatchSilence();
        Assert.That(rig.Shown, Is.Zero, "a packet starts the count again");
        for (int i = 0; i < 4; i++) rig.T.WatchSilence();
        Assert.That(TokenOf(await rig.Resume()), Is.EqualTo(Token(1)));
    }

    [Test] public async Task WithoutTheBitASilentConnectionStays() {
        using var rig = new Rig(null);
        await rig.Enter(null);
        for (int i = 0; i < 3 * TcpTransport.SilentSeconds; i++) rig.T.WatchSilence();
        await rig.T.SendAsync(new RequestQuit(1));
        Assert.That((await rig.Read()).op, Is.EqualTo((ushort) Outbound.RequestQuit));
        Assert.That(rig.Shown, Is.Zero);
    }

    [Test] public async Task ClosingTellsTheServerNotToHold() {
        using var rig = new Rig(Bit);
        await rig.Enter(Token(1));
        rig.T.Dispose();
        var (op, body) = await rig.Read();
        Assert.That(op, Is.EqualTo((ushort) Outbound.Extension));
        Assert.That(body, Is.EqualTo(new byte[] { 5 }));
        Assert.That(await rig.S.ReadAsync(new byte[1]), Is.Zero, "then the connection closes");
    }

    [Test] public async Task WithoutTheBitNothingExtraIsSent([Values] bool gms2) {
        using var rig = new Rig(null, gms2);
        await rig.T.ConnectAsync("127.0.0.1", rig.Port);
        byte[] version = await rig.Accept();
        Assert.That(version, Has.Length.EqualTo(gms2 ? 7 : 8), "the answer to the hello");
        await rig.T.SendAsync(new RequestQuit(1));
        await rig.Read();
        rig.T.Dispose();
        int read;
        try { read = await rig.S.ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(5)); } catch (IOException) { read = 0; }
        Assert.That(read, Is.Zero, "the close is the only thing after the last packet");
    }

    [Test] public void OnlyTheFieldLoadAndTheFallAreKeptInTheGap() {
        Assert.That(TcpTransport.KeptWhileResuming(new ResponseFieldEnter(1)));
        Assert.That(TcpTransport.KeptWhileResuming(new RequestLoadUgcMap(1)));
        Assert.That(TcpTransport.KeptWhileResuming(new UgcLoadBannersRequest(1)));
        Assert.That(TcpTransport.KeptWhileResuming(new StateFallDamageRequest(900)));
        Assert.That(TcpTransport.KeptWhileResuming(new RequestQuit(1)), Is.False);
    }

    /// <summary>A send that raced the reconnect does not take a number on the replaced connection: the numbers belong to the new one.</summary>
    [Test] public async Task ARetiredChannelWritesNothing() {
        using var stream = new MemoryStream();
        var ch = new MapleChannel(stream);
        Assert.That(ch.Retire(100), Is.True);
        int before = ch.Out.Sequence;
        Assert.ThrowsAsync<IOException>(() => ch.SendAsync(new RequestQuit(1)));
        Assert.That(ch.Out.Sequence, Is.EqualTo(before));
        Assert.That(stream.Length, Is.Zero);
        await Task.CompletedTask;
    }

    /// <summary>The hold ends before the client gets through: the client gives up with the socket's code, as for any lost connection.</summary>
    [Test] public async Task WhenTheTimeIsOverItGivesUp() {
        using var rig = new Rig(Bit);
        await rig.Enter(Token(1), seconds: 2);
        rig.Cut();
        await rig.Accept();   // reaches a server that never answers further
        await WaitFor(() => rig.T.IsClosed);
        await Task.Delay(300);   // the attempt's own socket closes with it, which must not be told a second time
        Assert.That(rig.GaveUp, Is.EqualTo(1));
        Assert.That(rig.T.Failure, Is.Not.Null);
    }
}
