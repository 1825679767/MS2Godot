using System.Buffers;
using Maple2.PacketLib.Crypto;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;

namespace Ms2.Net.Wire;

/// <summary>One decrypted packet: opcode and the body after it.</summary>
public readonly record struct RawPacket(ushort Opcode, byte[] Body) {
    public ByteReader Reader() => new ByteReader(Body);
}

public interface IOutPacket {
    Outbound Op { get; }
    void Write(ByteWriter w);
}

/// <summary>An outbound packet whose layout depends on the protocol profile; the channel writes it with its own profile.</summary>
public interface IProfileOutPacket : IOutPacket {
    void Write(ByteWriter w, ProtocolProfile profile);
    /// <summary>False when the profile's client has no such send: the channel then sends nothing.</summary>
    bool SentOn(ProtocolProfile profile) => true;
}

/// <summary>
/// Frames and ciphers over any Stream (a socket stream in the game, a memory pipe in tests). It never opens a connection.
/// Frame = u16 seqbase + i32 len + len encrypted bytes; the opcode is inside the encrypted part.
/// Unknown opcodes are returned like any other, so the caller can count and skip them.
/// </summary>
public sealed class MapleChannel {
    readonly Stream stream;
    MapleCipher.Encryptor enc;
    MapleCipher.Decryptor dec;
    byte[] buf = new byte[8192];
    int have;
    readonly SemaphoreSlim sendLock = new(1, 1);

    public Handshake Hello { get; private set; }
    public bool Ready => dec != null;

    public MapleChannel(Stream stream, OutPacketBuffer carry = null) { this.stream = stream; if (carry != null) Out = carry; }

    /// <summary>True while the packets held during a resume must wait (<see cref="OutPacketBuffer.PushPending"/>): the server drops everything
    /// before it has taken the session back, so they go with the first packet after its answer. Null: the original client's order, with
    /// the next packet whatever it is.</summary>
    public Func<bool> KeepPending { get; set; }

    volatile bool retired;

    /// <summary>
    /// Ends the sends of a connection a resume replaces, before the next channel takes <see cref="Out"/>: a send already in its round
    /// finishes it (its numbers are taken and its copies kept, so the resume sends them again), a later one fails without a number.
    /// Without this a late one would take a number the server never sees. False when the round did not end in <paramref name="waitMs"/>.
    /// </summary>
    public bool Retire(int waitMs) {
        retired = true;
        if (!sendLock.Wait(waitMs)) return false;
        sendLock.Release();
        return true;
    }

    /// <summary>CGameSocket::m_out: numbers what is sent and keeps the copies a reconnect resends (OutPacketBuffer).</summary>
    public OutPacketBuffer Out { get; } = new();   // a reconnect's new socket carries the old one (CGameSocket keeps m_out across ConnectTo)
    /// <summary>The server's ReconnectionOptions (the reconnection manager's GetOptions) as the next ResponseKey's reset reads them.</summary>
    public ReconnectionOptions ReconnectOptions { get; } = new();

    /// <summary>
    /// CNetworkService::OnGvg kind 43 (networkservice.cpp:820-827): SetOptions, then the capture follows the enabled flag with the limit.
    /// </summary>
    public void SetReconnectOptions(ReconnectionOptions o) {
        ReconnectOptions.Assign(o);
        bool enabled = o[ReconnectionOptions.Enabled] == 1;
        if (enabled) Out.SetLimit(o[ReconnectionOptions.BufferLimit]);
        Out.SetCaptureEnabled(enabled);
    }

    /// <summary>Reads the plain handshake frame and sets up both ciphers.</summary>
    public async Task<Handshake> ReadHandshakeAsync(CancellationToken ct = default) {
        while (true) {
            if (Handshake.TryParse(buf.AsSpan(0, have), out var hs, out int used, Profile)) {
                Consume(used);
                Hello = hs;
                if (!profilePinned) profile = (ProtocolProfile.ForVersion(hs.Version)
                    ?? throw new InvalidDataException($"server version {hs.Version} is not supported (known: {ProtocolProfile.KnownVersions})"))
                    .WithDialect(Dialect ?? ServerDialects.Current);
                (enc, dec) = hs.CreateCiphers();
                return hs;
            }
            await FillAsync(ct);
        }
    }

    /// <summary>For callers that already hold the keys (tests).</summary>
    public void SetCiphers(MapleCipher.Encryptor e, MapleCipher.Decryptor d) { enc = e; dec = d; }

    public async Task<RawPacket> ReadPacketAsync(CancellationToken ct = default) {
        while (true) {
            if (TryRead(out var pkt)) return pkt;
            await FillAsync(ct);
        }
    }

    PacketInflater inflater;
    readonly Queue<RawPacket> unpacked = new();

    /// <summary>
    /// The connection agreed on the extension PacketCompression: a frame with the command Compressed is read as the packets in it, one by
    /// one and in their order among the plain ones. Off (every stock server), such a frame is a packet like any other. Set by the read
    /// loop, and off again when it ends.
    /// </summary>
    public bool Unpacks {
        get => inflater != null;
        set {
            if (value == Unpacks) return;
            inflater?.Dispose();
            inflater = value ? new PacketInflater() : null;
        }
    }

    /// <summary>A compressed frame did not read: this connection cannot go on, and the next one of the session does not ask for them.</summary>
    public bool StreamBroke { get; private set; }

    /// <summary>The next packet of what is buffered: one of an unpacked frame, else one decrypted frame, if it is complete.</summary>
    public bool TryRead(out RawPacket pkt) {
        while (true) {
            if (unpacked.TryDequeue(out pkt)) return true;
            if (!TryReadFrame(out pkt, out bool compressed)) return false;
            if (!compressed) return true;
        }
    }

    // compressed: the frame's packets are in unpacked. They are read out of the decrypted frame itself, so a packet costs its own body alone.
    bool TryReadFrame(out RawPacket pkt, out bool compressed) {
        pkt = default; compressed = false;
        if (dec == null) throw new InvalidOperationException("handshake not read");
        int n = dec.TryDecrypt(new ReadOnlySequence<byte>(buf, 0, have), out var reader);
        if (n == 0) return false;
        using (reader) {
            if (reader.Length < 2) throw new InvalidDataException("frame without opcode");
            ushort op = (ushort) reader.ReadShort();
            if (inflater != null && reader.Available > 0 && reader.Peek<byte>() == (byte) ExtensionCommand.Compressed && op == Profile.Number(Inbound.Extension)) {
                compressed = true;
                try { inflater.Unpack(reader.Buffer.AsSpan(reader.Position + 1, reader.Available - 1), unpacked); }
                catch { StreamBroke = true; throw; }
            } else pkt = new RawPacket(op, reader.ReadBytes(reader.Length - 2));
        }
        Consume(n);
        return true;
    }

    public void Feed(ReadOnlySpan<byte> data) {
        if (have + data.Length > buf.Length) Array.Resize(ref buf, Math.Max(buf.Length * 2, have + data.Length));
        data.CopyTo(buf.AsSpan(have));
        have += data.Length;
    }

    async Task FillAsync(CancellationToken ct) {
        if (have == buf.Length) Array.Resize(ref buf, buf.Length * 2);
        int n = await stream.ReadAsync(buf.AsMemory(have), ct);
        if (n == 0) throw new EndOfStreamException("connection closed");
        have += n;
    }

    void Consume(int n) { Buffer.BlockCopy(buf, n, buf, 0, have - n); have -= n; }

    ProtocolProfile profile = ProtocolProfile.Default;
    bool profilePinned;

    /// <summary>
    /// The opcode numbers this channel speaks. Until the hello is read it is the default; ReadHandshakeAsync then takes the profile of the
    /// hello's version (a version no profile knows is refused). Setting it pins the profile: the hello no longer changes it.
    /// </summary>
    public ProtocolProfile Profile { get => profile; set { profile = value; profilePinned = true; } }

    /// <summary>The server dialect the hello's profile is read in; null takes <see cref="ServerDialects.Current"/> (the login server's).</summary>
    public ServerDialect? Dialect { get; set; }

    /// <summary>CGameSocket::FUN_1412672d0 (@0x1412672d0, gamesocket.cpp:405-412): raised when ResponseKey resets m_sequence and m_out.</summary>
    public event Action SequenceReset;

    /// <summary>
    /// Encrypts and sends one packet. Callable from several threads: the iv advances per frame, so encrypt and write stay in order.
    /// A write that fails does not end the round: COutPacketBuffer::FUN_140208960 (clientreconnectionstructs.cpp:71-87) numbers and
    /// copies every held packet and then this one, whatever the socket's send did, so the reconnect resends them all. The error is
    /// thrown once they are kept; nothing more is written to the dead socket.
    /// </summary>
    public async Task SendAsync(Outbound op, Action<ByteWriter> body = null, CancellationToken ct = default) {
        var w = new ByteWriter();
        ushort type = (ushort) Profile.Number(op);
        w.WriteShort((short) type);
        body?.Invoke(w);
        await sendLock.WaitAsync(ct);
        System.Runtime.ExceptionServices.ExceptionDispatchInfo lost = null;
        try {
            if (retired) throw new IOException("the connection was replaced");
            if (KeepPending?.Invoke() != true) foreach (var (pt, pb) in Out.TakePending()) {   // FUN_140208960: the packets held while the socket was down go first, each numbered and copied as it is sent
                var pw = new ByteWriter();
                pw.WriteShort((short) pt);
                pw.WriteBytes(pb);
                Out.Capture(pt, pb);
                if (lost != null) continue;
                try {
                    var pe = enc.Encrypt(pw);
                    await stream.WriteAsync(pe.Buffer.AsMemory(0, pe.Length), ct);
                } catch (Exception x) { lost = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(x); }
            }
            Out.Capture(type, w.Buffer.AsSpan(2, w.Length - 2));   // numbered and copied (only when kept) as it is sent
            lost?.Throw();
            var e = enc.Encrypt(w);
            await stream.WriteAsync(e.Buffer.AsMemory(0, e.Length), ct);
            await stream.FlushAsync(ct);
            if (op == Outbound.ResponseKey) { Out.Reset(); Out.Configure(ReconnectOptions); SequenceReset?.Invoke(); }   // FUN_1412672d0 runs after the ResponseKey is sent (networkservice.cpp:865)
        } finally { sendLock.Release(); }
    }

    /// <summary>
    /// CNetworkService::OnRetransmitRequest (networkservice.cpp:884-889): COutPacketBuffer::RetransmitClientPackets(socket, sequence): ReconnectUnk, the kept
    /// packets after <paramref name="sequence"/> in order, FinalizeReconnect; all written under the send lock, so no new packet lands between them.
    /// </summary>
    public async Task RetransmitAsync(int sequence, CancellationToken ct = default) {
        await sendLock.WaitAsync(ct);
        try {
            var frames = new List<(ushort Type, byte[] Body)>();
            Out.Retransmit(sequence, (t, b) => frames.Add((t, b)), Profile);
            foreach (var (t, b) in frames) {
                var w = new ByteWriter();
                w.WriteShort((short) t);
                w.WriteBytes(b);
                var e = enc.Encrypt(w);
                await stream.WriteAsync(e.Buffer.AsMemory(0, e.Length), ct);
            }
            await stream.FlushAsync(ct);
        } finally { sendLock.Release(); }
    }

    public Task SendAsync(IOutPacket packet, CancellationToken ct = default) =>
        packet is not IProfileOutPacket pp ? SendAsync(packet.Op, packet.Write, ct)
        : pp.SentOn(Profile) ? SendAsync(packet.Op, w => pp.Write(w, Profile), ct) : Task.CompletedTask;
}
