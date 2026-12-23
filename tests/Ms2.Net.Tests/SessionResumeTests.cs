using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The SessionResume extension (docs/server-extensions.md, bit 5): a lost connection resumes with a proof from a key exchange, what the player asks for in
/// the gap is dropped, and without the bit nothing changes. The server side of each test is scripted on a loopback socket.
/// </summary>
public class SessionResumeTests {
    static readonly ExtensionSet Bit = ExtensionSet.Of(ServerExtension.SessionResume);

    static byte[] Bytes(int first, int count) => Enumerable.Range(first, count).Select(i => (byte) i).ToArray();

    static byte[] KeyOf(ECDiffieHellman own) { var q = own.ExportParameters(false).Q; return [.. q.X, .. q.Y]; }

    /// <summary>A P-256 key with this private part.</summary>
    static ECDiffieHellman Private(byte[] d) => ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = d });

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
        /// <summary>The server's key for the session, and the client's answer to it.</summary>
        public readonly ECDiffieHellman Own = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        public byte[] ClientKey;
        uint hello;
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
            Srv = new FakeServer(5 + 2 * hello, 6 + 2 * hello, gms2, offer);   // each connection has its own numbers
            hello++;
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

        /// <summary>The first connection up to a session in the field: the key answered, then the resume's options, context and key, which the client answers with its own.</summary>
        public async Task Enter(bool exchange = true, int seconds = 30) {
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
            if (exchange) {
                await SendKey(KeyOf(Own));
                var (op, body) = await Read();
                Assert.That(op, Is.EqualTo((ushort) Outbound.Extension));
                Assert.That(body, Has.Length.EqualTo(65));
                Assert.That(body[0], Is.EqualTo(5));
                ClientKey = body[1..];
            }
            await WaitFor(() => T.Reconnection.Context.Mode == 1 && T.Session.FramesRead == seen + (exchange ? 3 : 2));
        }

        public Task SendKey(byte[] key) => Send(Inbound.Extension, w => { w.WriteByte(5); w.WriteBytes(key); });

        /// <summary>The code the server expects at the end of this request on its current connection, from its own half of the exchange.</summary>
        public byte[] Expected(byte[] request) {
            using var peer = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = ClientKey[..32], Y = ClientKey[32..] } });
            byte[] secret = Own.DeriveKeyFromHash(peer.PublicKey, HashAlgorithmName.SHA256, "M2EX resume secret"u8.ToArray(), [.. KeyOf(Own), .. ClientKey]);
            uint n = 2 * (hello - 1);
            // the request: a byte, the two ids, the attempt, then the packet sequence
            byte[] text = [.. "M2EX resume request"u8, .. BitConverter.GetBytes(6 + n), .. BitConverter.GetBytes(5 + n), .. request[1..17], .. request[21..25]];
            return HMACSHA256.HashData(secret, text);
        }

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

        /// <summary>The server takes the player back: its counts, the result.</summary>
        public async Task Take(int sequence, int received) {
            await Send(Inbound.FinalizeReconnect, w => { w.WriteInt(sequence); w.WriteInt(received); });
            await Send(Inbound.Reconnect, w => { w.WriteByte(ReconnectNotice.KindResult); w.WriteInt(1); });
        }

        public void Dispose() { T.Dispose(); Own.Dispose(); end?.Dispose(); listener.Stop(); }
    }

    static async Task WaitFor(Func<bool> done) {
        for (int i = 0; i < 400 && !done(); i++) await Task.Delay(10);
        Assert.That(done(), Is.True, "timed out");
    }

    static byte[] CodeOf(byte[] request) {
        var r = new ByteReader(request);
        r.ReadByte(); r.ReadLong(); r.ReadLong(); r.ReadInt(); r.ReadInt(); r.ReadUnicodeString(); r.ReadInt(); r.ReadString(); r.ReadInt();
        return r.ReadBytes(r.Available);
    }

    /// <summary>Keys, secret and code made once outside this code; the server's tests hold the same values.</summary>
    [Test] public void TheSecretAndTheCodeAreTheServersOwn() {
        using var server = Private(Bytes(1, 32));
        using var client = Private(Bytes(33, 32));
        Assert.That(Convert.ToHexString(KeyOf(server)), Is.EqualTo("515C3D6EB9E396B904D3FECA7F54FDCD0CC1E997BF375DCA515AD0A6C3B4035F4536BE3A50F318FBF9A5475902A221502BEF0D57E08C53B2CC0A56F17D9F9354"));
        var secret = ResumeSecret.With(client, KeyOf(server));
        Assert.That(Convert.ToHexString(secret.ClientKey), Is.EqualTo("1F140146BFB1B251F84F4DDBE0D4CDCFD77AFD984A9520E35794021F8312BB9EEC995A08B1FA7704DF3DCC0B50A9665263FB7711F95F9F8A449C5096E47C892B"));
        Assert.That(Convert.ToHexString(secret.Code(new Handshake(2525, 0x11223344, 0x55667788, 1, 0), 11, 22, 33)),
            Is.EqualTo("0D421F4D79C47834B511A729C677C510339CFA8001B90D1AE3C63EA86DC33B73"));
    }

    [Test] public void EverySessionHasItsOwnKey() {
        using var server = Private(Bytes(1, 32));
        Assert.That(ResumeSecret.With(KeyOf(server)).ClientKey, Is.Not.EqualTo(ResumeSecret.With(KeyOf(server)).ClientKey));
    }

    [Test] public async Task TheExchangeMakesTheSessionResumable() {
        using var rig = new Rig(Bit);
        await rig.Enter();
        Assert.That(rig.T.Reconnection.Resumable, Is.True);
        Assert.That(rig.T.Incoming.Any(p => rig.T.Is(p, Inbound.Extension)), Is.False, "the key does not reach the owner's queue");
        Assert.That(rig.T.Faults, Is.Empty);
    }

    /// <summary>The server takes a client's first key only, so a second one would leave the two with different secrets.</summary>
    [Test] public async Task TheSameKeyAgainIsNotAnsweredAgain() {
        using var rig = new Rig(Bit);
        await rig.Enter();
        var secret = rig.T.Reconnection.Secret;
        int seen = rig.T.Session.FramesRead;
        await rig.SendKey(KeyOf(rig.Own));
        await WaitFor(() => rig.T.Session.FramesRead > seen);
        await rig.T.SendAsync(new RequestQuit(1));
        Assert.That((await rig.Read()).op, Is.EqualTo((ushort) Outbound.RequestQuit), "no second answer before it");
        Assert.That(rig.T.Reconnection.Secret, Is.SameAs(secret));
    }

    [Test] public async Task AKeyWithoutTheAgreedBitIsNotTaken() {
        using var rig = new Rig(ExtensionSet.Of(ServerExtension.ChannelLoad));
        await rig.Enter(exchange: false);
        int seen = rig.T.Session.FramesRead;
        await rig.SendKey(KeyOf(rig.Own));
        await WaitFor(() => rig.T.Session.FramesRead > seen);
        await rig.T.SendAsync(new RequestQuit(1));
        Assert.That((await rig.Read()).op, Is.EqualTo((ushort) Outbound.RequestQuit), "no answer before it");
        Assert.That(rig.T.Reconnection.Resumable, Is.False);
    }

    /// <summary>A short key and 64 bytes that are no point of the curve: a fault, no answer, and the session goes on without the resume.</summary>
    [Test] public async Task AKeyThatDoesNotWorkIsAFaultAndNotTaken([Values(63, 64)] int size) {
        using var rig = new Rig(Bit);
        await rig.Enter(exchange: false);
        await rig.SendKey(Bytes(1, size));
        await WaitFor(() => !rig.T.Faults.IsEmpty);
        await rig.T.SendAsync(new RequestQuit(1));
        Assert.That((await rig.Read()).op, Is.EqualTo((ushort) Outbound.RequestQuit), "no answer before it");
        Assert.That(rig.T.Reconnection.Resumable, Is.False);
        Assert.That(rig.T.IsClosed, Is.False);
    }

    /// <summary>Each request has the code of its own connection, so one read on the way is of no use on another.</summary>
    [Test] public async Task EveryRequestProvesTheClientForItsOwnConnection() {
        using var rig = new Rig(Bit);
        await rig.Enter();
        int received = rig.T.Session.ReceivedCount;
        rig.Cut();
        byte[] first = await rig.Resume();
        Assert.That(CodeOf(first), Is.EqualTo(rig.Expected(first)));
        await rig.Take(received, 1);
        await WaitFor(() => rig.Hidden == 1);
        Assert.That(rig.T.Reconnection.IsReconnecting, Is.False);
        Assert.That(rig.T.IsClosed, Is.False);
        rig.Cut();
        byte[] second = await rig.Resume();
        Assert.That(CodeOf(second), Is.EqualTo(rig.Expected(second)));
        Assert.That(CodeOf(second), Is.Not.EqualTo(CodeOf(first)));
    }

    /// <summary>A server with the client's own reconnect but without the extension: the request ends at the port, as the original writes it.</summary>
    [Test] public async Task WithoutTheBitTheRequestHasNoCode() {
        using var rig = new Rig(null);
        await rig.Enter(exchange: false);
        rig.Cut();
        Assert.That(CodeOf(await rig.Resume()), Is.Empty);
    }

    /// <summary>The server came back without the extension during the gap: it gets nothing it did not agree to.</summary>
    [Test] public async Task TheCodeGoesOnlyToAConnectionThatAgreed() {
        using var rig = new Rig(Bit);
        await rig.Enter();
        rig.StopOffering();
        rig.Cut();
        Assert.That(CodeOf(await rig.Resume()), Is.Empty);
    }

    [Test] public void TheCodeIsTheOnlyChangeToTheRequest() {
        var w = new ByteWriter();
        new ReconnectRequest(11, 22, 1, 3, "m", new ReconnectionContext(1, "h", 5)).Write(w);
        var with = new ByteWriter();
        new ReconnectRequest(11, 22, 1, 3, "m", new ReconnectionContext(1, "h", 5), Bytes(1, 32)).Write(with);
        Assert.That(with.ToArray(), Is.EqualTo(w.ToArray().Concat(Bytes(1, 32)).ToArray()));
    }

    /// <summary>What the player asks for while the notice is up is refused here: it is neither sent late nor sent twice. The packets sent before the
    /// cut go out again by number, then the field load's answer that the server waits for.</summary>
    [Test] public async Task RequestsMadeInTheGapAreDroppedAndUnackedOnesGoOutOnce() {
        using var rig = new Rig(Bit);
        await rig.Enter();
        await rig.T.SendAsync(new RequestQuit(1)); await rig.Read();   // the server saw it, as the key before it
        await rig.T.SendAsync(new RequestQuit(2)); await rig.Read();   // lost with the connection, as the server tells it below
        int received = rig.T.Session.ReceivedCount;
        rig.Cut();
        await WaitFor(() => rig.Shown > 0);
        await rig.T.SendAsync(new RequestQuit(9));                     // a request in the gap
        await rig.T.SendAsync(new ResponseFieldEnter(77));
        await rig.Resume();
        await rig.T.SendAsync(new RequestQuit(8));                     // connected again, not taken back yet
        await rig.Take(received, 2);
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

    /// <summary>With compressed packets (bit 6) the client counts the packets in a frame, and the next connection's frames are a new stream.</summary>
    [Test] public async Task CompressedPacketsAreCountedOneByOneAndTheNextConnectionStartsAStream() {
        using var rig = new Rig(ExtensionSet.Of(ServerExtension.SessionResume, ServerExtension.PacketCompression));
        int[] Notices() => rig.T.Incoming.Where(p => p.Opcode == (ushort) Inbound.Notice).Select(p => BitConverter.ToInt32(p.Body)).ToArray();
        await rig.Enter();
        (Inbound, byte[]) Numbered(int n) => (Inbound.Notice, [.. BitConverter.GetBytes(n), .. new byte[40]]);
        Task Compressed(PacketCompressionTests.Packer packer, params (Inbound, byte[])[] packets) => rig.Send(Inbound.Extension, w => w.WriteBytes(packer.Pack(packets)));
        int before = rig.T.Session.ReceivedCount;
        var first = new PacketCompressionTests.Packer();
        await Compressed(first, Numbered(1), Numbered(2), Numbered(3));
        await Compressed(first, Numbered(4));
        await WaitFor(() => rig.T.Session.ReceivedCount == before + 4);
        rig.Cut();
        await WaitFor(() => rig.Shown > 0);
        var request = await rig.Resume();
        Assert.That(BitConverter.ToInt32(request, 21), Is.EqualTo(before + 4), "the request's sequence");
        var second = new PacketCompressionTests.Packer();
        await Compressed(second, (Inbound.FinalizeReconnect, [.. BitConverter.GetBytes(before + 4), .. BitConverter.GetBytes(1)]),
            (Inbound.Reconnect, [ReconnectNotice.KindResult, 1, 0, 0, 0]), Numbered(5));
        await Compressed(second, Numbered(6));
        await WaitFor(() => Notices().Length == 6);
        Assert.That(Notices(), Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6 }));
        Assert.That((rig.Hidden, rig.Ended), Is.EqualTo((1, 0)));
    }

    /// <summary>A frame that does not read ends the connection. The resume brings the same packets again, so the session comes back without
    /// compression, and stays without: a stream that breaks on one of them would break for ever.</summary>
    [Test] public async Task ABrokenFrameComesBackWithoutCompression() {
        using var rig = new Rig(ExtensionSet.Of(ServerExtension.SessionResume, ServerExtension.PacketCompression));
        await rig.Enter();
        Assert.That(rig.T.Session.Extensions.Has(ServerExtension.PacketCompression), Is.True);
        int before = rig.T.Session.ReceivedCount;
        await rig.Send(Inbound.Extension, w => w.WriteBytes([(byte) ExtensionCommand.Compressed, 4, 0xFF, 0xFF, 0xFF, 0xFF]));
        await WaitFor(() => rig.Shown > 0);
        for (int i = 0; i < 2; i++) {
            var request = await rig.Resume();
            Assert.That(BitConverter.ToInt32(request, 21), Is.EqualTo(before), "the frame's packets are asked for again");
            Assert.That(rig.T.Session.Extensions.Bits, Is.EqualTo(ExtensionSet.Of(ServerExtension.SessionResume).Bits));
            await rig.Take(before, 1);
            await WaitFor(() => rig.Hidden == i + 1);
            before = rig.T.Session.ReceivedCount;
            if (i == 0) rig.Cut();
        }
        Assert.That(rig.T.LastFault, Does.Contain("compress"));
        Assert.That(rig.T.IsClosed, Is.False);
    }

    /// <summary>The kept field answer must not overtake the server's result: it is numbered after the retransmit.</summary>
    [Test] public async Task AKeptPacketWaitsForTheServersResult() {
        using var rig = new Rig(Bit);
        await rig.Enter();
        int received = rig.T.Session.ReceivedCount;
        rig.Cut();
        await WaitFor(() => rig.Shown > 0);
        await rig.T.SendAsync(new ResponseFieldEnter(77));
        await rig.Resume();
        await rig.Send(Inbound.Ping, w => w.WriteInt(0));   // answered with a control packet, which flushes held ones without the resume's guard
        var (op, _) = await rig.Read();
        Assert.That(op, Is.EqualTo((ushort) Outbound.Pong));
        await rig.Take(received, 1);
        Assert.That((await rig.Read()).op, Is.EqualTo((ushort) Outbound.ReconnectUnk));
    }

    [Test] public async Task OutsideTheGameSceneAMapChangeResumesToo() {
        using var rig = new Rig(Bit);
        await rig.Enter();
        rig.InGame = false;   // the loading screen
        int received = rig.T.Session.ReceivedCount;
        rig.Cut();
        await rig.Resume();
        await rig.Take(received, 1);
        await WaitFor(() => rig.Hidden == 1);
        Assert.That(rig.T.IsClosed, Is.False);
    }

    [Test] public async Task ARefusalDuringAMapChangeEndsTheSession() {
        using var rig = new Rig(Bit);
        await rig.Enter();
        rig.InGame = false;
        rig.Cut();
        await rig.Resume();
        await rig.Send(Inbound.Reconnect, w => w.WriteByte(ReconnectNotice.KindEnded));
        await WaitFor(() => rig.Ended == 1);
        Assert.That(rig.T.Reconnection.Resumable, Is.False, "a refused session is not tried again");
    }

    /// <summary>The server sends the move and closes. That close is the move's, not a loss: no notice, no attempt.</summary>
    [Test] public async Task AServerMoveStartsNoReconnect([Values(Inbound.GameToGame, Inbound.GameToLogin)] Inbound op) {
        using var rig = new Rig(Bit);
        await rig.Enter();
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

    [Test] public async Task ARefusedMoveKeepsTheSecret() {
        using var rig = new Rig(Bit);
        await rig.Enter();
        int seen = rig.T.Session.FramesRead;
        await rig.Send(Inbound.GameToGame, w => w.WriteByte(3));
        await WaitFor(() => rig.T.Session.FramesRead > seen);
        await rig.Send(Inbound.SyncNumber, w => w.WriteByte(1));
        await WaitFor(() => rig.T.Session.FramesRead > seen + 1);
        Assert.That(rig.T.Reconnection.Resumable, Is.True);
    }

    [Test] public async Task TheClocksGoOnAfterAResume() {
        using var rig = new Rig(Bit);
        await rig.Enter();
        var before = rig.T.Session;
        int received = before.ReceivedCount;
        await Task.Delay(300);
        rig.Cut();
        await rig.Resume();
        await rig.Take(received, 1);
        await WaitFor(() => rig.Hidden == 1);
        Assert.That(rig.T.Session, Is.Not.SameAs(before));
        Assert.That(rig.T.Session.Latency, Is.SameAs(before.Latency));
        Assert.That(rig.T.Session.ElapsedMs, Is.GreaterThanOrEqualTo(300));
    }

    /// <summary>A socket whose network went away says nothing: after ten silent seconds it is closed and the resume starts.</summary>
    [Test] public async Task ASilentConnectionIsGivenUpAndResumes() {
        using var rig = new Rig(Bit);
        await rig.Enter();
        // the timer runs its own rounds beside these: at least nine calls short of the limit, one frame resets the count
        for (int i = 0; i < TcpTransport.SilentSeconds - 3; i++) rig.T.WatchSilence();
        Assert.That(rig.Shown, Is.Zero);
        int seen = rig.T.Session.FramesRead;
        await rig.Send(Inbound.SyncNumber, w => w.WriteByte(1));
        await WaitFor(() => rig.T.Session.FramesRead > seen);
        for (int i = 0; i < TcpTransport.SilentSeconds - 3; i++) rig.T.WatchSilence();
        Assert.That(rig.Shown, Is.Zero, "a packet starts the count again");
        for (int i = 0; i < 4; i++) rig.T.WatchSilence();
        byte[] request = await rig.Resume();
        Assert.That(CodeOf(request), Is.EqualTo(rig.Expected(request)));
    }

    [Test] public async Task WithoutTheBitASilentConnectionStays() {
        using var rig = new Rig(null);
        await rig.Enter(exchange: false);
        for (int i = 0; i < 3 * TcpTransport.SilentSeconds; i++) rig.T.WatchSilence();
        await rig.T.SendAsync(new RequestQuit(1));
        Assert.That((await rig.Read()).op, Is.EqualTo((ushort) Outbound.RequestQuit));
        Assert.That(rig.Shown, Is.Zero);
    }

    [Test] public async Task ClosingTellsTheServerNotToHold() {
        using var rig = new Rig(Bit);
        await rig.Enter();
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

    [Test] public void OnlyTheFieldLoadTheFallAndAMoviesExitAreKeptInTheGap() {
        Assert.That(TcpTransport.KeptWhileResuming(new ResponseFieldEnter(1)));
        Assert.That(TcpTransport.KeptWhileResuming(new RequestLoadUgcMap(1)));
        Assert.That(TcpTransport.KeptWhileResuming(new UgcLoadBannersRequest(1)));
        Assert.That(TcpTransport.KeptWhileResuming(new StateFallDamageRequest(900)));
        Assert.That(TcpTransport.KeptWhileResuming(new CutSceneExitTrigger(1)), "the movie stands on its last frame until the server's stop");
        Assert.That(TcpTransport.KeptWhileResuming(new GuideServerTriggerEvent(1)), Is.False, "another Trigger request");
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
        await rig.Enter(seconds: 2);
        rig.Cut();
        await rig.Accept();   // reaches a server that never answers further
        await WaitFor(() => rig.T.IsClosed);
        await Task.Delay(300);   // the attempt's own socket closes with it, which must not be told a second time
        Assert.That(rig.GaveUp, Is.EqualTo(1));
        Assert.That(rig.T.Failure, Is.Not.Null);
    }
}
