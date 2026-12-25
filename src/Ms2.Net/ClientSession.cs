using Maple2.PacketLib.Tools;
using System.Diagnostics;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Net;

/// <summary>
/// Read loop over a MapleChannel. It answers the keepalive packets itself (ping 0x06, heartbeat 0x12 and client tick sync 0x13), on the
/// network thread, so a slow main thread or a long scene load cannot get the session cut. Everything else is handed to
/// <see cref="PacketReceived"/> in order; unknown opcodes come through too, counted in <see cref="OpcodeCounts"/>.
/// It does not open sockets: pass it a channel over any stream.
/// </summary>
public sealed class ClientSession {
    readonly MapleChannel channel;
    Stopwatch clock = Stopwatch.StartNew();
    public readonly Dictionary<ushort, int> OpcodeCounts = new();

    /// <summary>Runs on the read loop's thread. Marshal to the game thread there (a ConcurrentQueue drained in the frame update).</summary>
    public event Action<RawPacket> PacketReceived;

    /// <summary>Frames read on this connection: it only grows, unlike <see cref="ReceivedCount"/>. The resume's silence watch compares it.</summary>
    public int FramesRead => Volatile.Read(ref framesRead);
    int framesRead;

    /// <summary>The keys of the SessionResume extension are exchanged (<see cref="SessionResumeKey"/>): from now on the server holds the
    /// character when this connection breaks. Raised on the network thread.</summary>
    public event Action ResumeReady;

    /// <summary>Frames received on this connection, the handshake included: what the client answers to a Ping (CGameSocket m_sequence).</summary>
    public int ReceivedCount { get; private set; }

    public MapleChannel Channel => channel;
    /// <summary>Where the answers the client sends through SendPacket go (FUN_140710590): the transport's hold path, so they are held during a reconnect. Null = straight to the channel (Pong and ResponseVersion always are).</summary>
    public Func<IOutPacket, CancellationToken, Task> Sender { get; set; }
    Task Send(IOutPacket p, CancellationToken ct) => Sender != null ? Sender(p, ct) : channel.SendAsync(p, ct);
    /// <summary>The reconnection manager (TSingleton CReconnectionManagerCli) this connection reports to; null where no reconnect is wanted (login connections, tests).</summary>
    public ReconnectionManager Manager { get; set; }
    /// <summary>CMainSystem::GetElapsedTime: milliseconds since this client started (the second tick of UserSync).</summary>
    public int ElapsedMs => (int) (Clock != null ? Clock() : clock.ElapsedMilliseconds);

    /// <summary>The millisecond clock <see cref="ElapsedMs"/> reads; null (the default) is the time since this session was made.
    /// Tests set their own so a round trip or a tick does not depend on how long the machine took.</summary>
    public Func<long> Clock { get; init; }

    /// <summary>time(): the local clock in seconds since 1970 the server time is kept against; null (the default) is the system
    /// clock.</summary>
    public Func<long> UnixClock { get; init; }

    long UnixNow => UnixClock != null ? UnixClock() : DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    int serverTickOffset, timeSyncSeq;   // offset = m_iServerTickBase - m_dwLocalTickBase, one word: the game thread reads it while the net thread sets the next
    /// <summary>True once the server has sent a time sync (SetServerTickBase has been called).</summary>
    volatile bool hasServerTick;   // written last by the net thread, after the offset
    public bool HasServerTick => hasServerTick;

    /// <summary>
    /// CMainSystem::GetServerTick (mainsystem.cpp:312): local tick - m_dwLocalTickBase + m_iServerTickBase. The base is set by
    /// OnTimeSyncResponse (networkservice.cpp, SetServerTickBase mainsystem.cpp:350) from the tick the server sends
    /// (kms2525 TimeSyncPacket.cs writes Environment.TickCount). Before the first sync it is the elapsed time.
    /// </summary>
    public int ServerTick => HasServerTick ? unchecked(ElapsedMs + serverTickOffset) : ElapsedMs;

    /// <summary>m_tServerTimeBase - m_tLocalTimeBase: both are time() in the CMainSystem ctor (mainsystem.cpp:167-170), so 0 until a sync.</summary>
    long serverTimeOffset;

    /// <summary>
    /// CMainSystem::GetServerTime (mainsystem.cpp:390): time() - m_tLocalTimeBase + m_tServerTimeBase, the server's clock in
    /// seconds since 1970. SyncServerTime (mainsystem.cpp:398) sets the bases from the server time of a time sync of kind 0
    /// or 1 and the local time() then (networkservice.cpp:767, 777). Quest periods, schedules and resets read it.
    /// </summary>
    public long ServerTime => UnixNow + Interlocked.Read(ref serverTimeOffset);

    /// <summary>
    /// m_tA0 (CMainSystem::FUN_141473530, mainsystem.cpp:360): the time a command 3 time sync sets. CMainSystem::FUN_141473560 counts down
    /// from it to the next day start. 0 until the server sends one.
    /// </summary>
    public long SetTime => Interlocked.Read(ref setTime);
    long setTime;

    /// <summary>
    /// The version time a command 4 time sync carried (UIUpperHudDialog::SetVersionText, networkservice.cpp:783). 0 until one arrives.
    /// </summary>
    public long VersionTime => Interlocked.Read(ref versionTime);
    long versionTime;

    /// <summary>Raised on the network reader thread when a command 4 time sync arrives with (ServerTime, bonus) for
    /// UIUpperHudDialog::SetVersionText (networkservice.cpp:783-787). UI code should subscribe to LiveSession.VersionTimeReceived,
    /// which dispatches packet 0x11 command 4 on the Godot main thread.</summary>
    public event Action<long, long> VersionTimeReceived;

    /// <summary>
    /// CNetworkService::m_latency: the time sync round trips. Its average is the m_i74 that SetServerTickBase keeps
    /// (CMainSystem::FUN_141473460), the frame rate dialog's number in parentheses; 0 before the first answer.
    /// </summary>
    public TimeSyncLatency Latency { get; private set; } = new();

    /// <summary>SendTimeSyncRequest (networkservice.cpp:750): the next sequence, noted in m_latency.Sent, then RequestTimeSync.</summary>
    public RequestTimeSync NextTimeSyncRequest() {
        int seq = Interlocked.Increment(ref timeSyncSeq);   // the receive loop asks and the main thread does
        Latency.Sent((uint)seq, (uint)ElapsedMs);
        return new RequestTimeSync(seq);
    }

    /// <summary>
    /// Applies a time sync command (ResponseTimeSync body, CNetworkService::OnTimeSyncResponse @0x14153a380, networkservice.cpp:756);
    /// returns true when the client must answer with a RequestTimeSync. The wire is the same on KMS and GMS2.
    /// Command 0: i32 tick, i64 server time, i32 zone, u8 flag, i32 latency sequence; sets the bases, no answer.
    /// Command 1: the same without the sequence; sets the bases and answers. Command 2: reads nothing (the GMS2 server appends a
    /// 17-byte body the client ignores) and answers. Commands 3 and 4: an i64 time.
    /// Command 0 adds the answered request's round trip to <see cref="Latency"/> (m_latency.Received); command 1 resets it.
    /// </summary>
    public bool ApplyTimeSync(ByteReader r) {
        byte cmd = r.ReadByte();
        switch (cmd) {
            case 0:
            case 1: {
                int time = r.ReadInt();
                long serverTime = r.ReadLong();
                int zone = r.ReadInt(); byte flag = r.ReadByte();
                if (cmd == 0) Latency.Received((uint)r.ReadInt(), (uint)ElapsedMs);   // the request this answers: its round trip
                else Latency.Reset();                     // SetServerTickBase(time, 0, 0, 0)
                Interlocked.Exchange(ref serverTimeOffset, serverTime - UnixNow);   // SyncServerTime
                MsTime.SetTimeZone(zone, flag);           // CMsTime::SetTimeZone(zone, flag) (networkservice.cpp:756-779)
                serverTickOffset = unchecked(time - ElapsedMs); hasServerTick = true;   // volatile write publishes the first offset
                return cmd == 1;
            }
            case 2:
                r.ReadBytes(r.Available);                 // the client reads nothing here; the appended body is dropped
                return true;
            case 3:
                Interlocked.Exchange(ref setTime, r.ReadLong());
                return false;
            case 4: {
                long bonus = r.ReadLong();
                Interlocked.Exchange(ref versionTime, bonus);
                VersionTimeReceived?.Invoke(ServerTime, bonus);
                return false;
            }
            default:
                return false;
        }
    }

    /// <summary>
    /// The clocks of the connection this one replaces after a reconnect go on: CMainSystem and m_latency belong to the client, not to the
    /// socket, so the elapsed time, the server tick and time, the day start and the time sync numbers do not jump. Before the first read.
    /// </summary>
    public void ContinueFrom(ClientSession old) {
        clock = old.clock; Latency = old.Latency;
        serverTickOffset = old.serverTickOffset; timeSyncSeq = old.timeSyncSeq;
        serverTimeOffset = Interlocked.Read(ref old.serverTimeOffset);
        setTime = old.SetTime; versionTime = old.VersionTime;
        VersionTimeReceived = old.VersionTimeReceived;
        hasServerTick = old.hasServerTick;   // last: it publishes the offset
    }

    public ClientSession(MapleChannel channel) {
        this.channel = channel;
        channel.SequenceReset += () => ReceivedCount = 0;   // CGameSocket::FUN_1412672d0 (gamesocket.cpp:406): m_sequence = 0
    }

    /// <summary>
    /// The extensions this connection agreed on: what the server's hello offered and this client asked for in its ResponseVersion
    /// (docs/server-extensions.md). Empty on a stock server, before the hello and on a connection that has none; each connection
    /// (login, every game server, every reconnect) agrees again with its own hello. Features read it before sending or expecting
    /// anything new.
    /// </summary>
    public ExtensionSet Extensions => new((ulong) Interlocked.Read(ref extensionBits));   // set on the network thread, read on the game thread
    long extensionBits;

    /// <summary>What the server's hello offered (all its bits, known or not); empty on a stock server. For logs and checks.</summary>
    public ExtensionSet Offered => new((ulong) Interlocked.Read(ref offeredBits));
    long offeredBits;

    /// <summary>
    /// The ResponseVersion answering <paramref name="offer"/>: the plain one when the hello offered nothing (a stock server gets the
    /// retail bytes), else the same with the extensions this build has, asked for in a block after it.
    /// </summary>
    public static ResponseVersion Answer(ResponseVersion plain, ExtensionSet offer, ExtensionSet without = default) =>
        offer.IsEmpty ? plain : plain with { Request = ExtensionSet.Implemented.Without(without) };

    /// <summary>What this connection does not ask for: a session whose compressed stream broke comes back without it. The resume sends the
    /// same packets again, so a stream that breaks on one of them would break on every connection.</summary>
    public ExtensionSet Without { get; init; }

    /// <summary>A keepalive or reconnect packet this session could not read: it is dropped and the connection goes on. Raised on the
    /// network thread; <see cref="PacketReceived"/> still gets the packet, whose owner reads it on its own.</summary>
    public event Action<RawPacket, Exception> PacketFault;

    /// <summary>One packet's read on its own: ProcessReceivedPackets @0x141538f80 (networkservice.cpp:557) drops the packet it cannot
    /// read and goes on with the next. Only the read is in here: a send that fails still ends the connection.</summary>
    bool TryRead<T>(RawPacket p, Func<ByteReader, T> read, out T value) {
        try { value = read(p.Reader()); return true; }
        catch (Exception e) { value = default; PacketFault?.Invoke(p, e); return false; }
    }

    /// <summary>Reads the server hello, answers it with ResponseVersion, then loops until the stream ends or the token is cancelled.</summary>
    public async Task RunAsync(CancellationToken ct = default, ResponseVersion hello = null) {
        var hs = await channel.ReadHandshakeAsync(ct);
        ReceivedCount = 1;
        var answer = Answer(hello ?? ResponseVersion.For(channel.Profile), hs.Offer, Without);
        await channel.SendAsync(answer, ct);
        Interlocked.Exchange(ref offeredBits, (long) hs.Offer.Bits);
        Interlocked.Exchange(ref extensionBits, (long) hs.Offer.Intersect(answer.Request).Bits);
        channel.Unpacks = Extensions.Has(ServerExtension.PacketCompression);
        try { await ReadLoop(hs, ct); }
        finally { channel.Unpacks = false; }
    }

    async Task ReadLoop(Handshake hs, CancellationToken ct) {
        while (!ct.IsCancellationRequested) {
            var p = await channel.ReadPacketAsync(ct);
            ReceivedCount++;
            Interlocked.Increment(ref framesRead);
            bool answered = false;   // a RequestKey the reconnect request answered does not reach the owner, nor does a resume key
            lock (OpcodeCounts) OpcodeCounts[p.Opcode] = OpcodeCounts.GetValueOrDefault(p.Opcode) + 1;
            if (channel.Profile.TryInbound(p.Opcode, out var op)) switch (op) {
                case Inbound.Ping:
                    if (TryRead(p, Ping.Read, out var ping)) channel.Out.DiscardAcked(ping.Sequence);   // OnPingRequest (networkservice.cpp:876): the acked copies go
                    await channel.SendAsync(new Pong(ReceivedCount), ct);
                    break;
                case Inbound.ReconnectUnk:
                    if (TryRead(p, ReconnectUnk.Read, out var unk)) ReceivedCount = unk.ServerSequence;   // CGameSocket::ProcessPacket (gamesocket.cpp:320): m_sequence = ReadInt32()
                    break;
                case Inbound.FinalizeReconnect: {
                    if (!TryRead(p, RetransmitRequest.Read, out var rr)) break;
                    ReceivedCount = rr.ServerSequence;                              // CGameSocket::ProcessPacket (gamesocket.cpp:321): m_sequence = first i32
                    await channel.RetransmitAsync(rr.Sequence, ct);                 // OnRetransmitRequest (networkservice.cpp:884)
                    break;
                }
                case Inbound.Gvg:
                    if (TryRead(p, GvgOptions.FindReconnection, out var ro) && ro != null) { Manager?.SetOptions(ro); channel.SetReconnectOptions(ro); }   // OnGvg kind 43 (:820)
                    break;
                case Inbound.Reconnect:
                    if (Manager != null && TryRead(p, ReconnectNotice.Read, out var notice)) Manager.OnPacket(notice);   // OnReconnect (networkservice.cpp:871) -> OnReconnectPacket
                    break;
                case Inbound.RequestKey:
                    // OnRequestKey (networkservice.cpp:859): while reconnecting the answer is the reconnect request, not a ResponseKey
                    if (Manager is { IsReconnecting: true }) { Manager.SendRequest(Extensions.Has(ServerExtension.SessionResume) ? hs : null); answered = true; }
                    break;
                case Inbound.GameToGame:
                case Inbound.GameToLogin:
                    // the server let this session go: it closes the connection next, and that is no loss to resume from
                    if (Manager is { Secret: not null } && p.Body is [0, ..]) Manager.Reset();
                    break;
                case Inbound.Extension:
                    if (Manager == null || !SessionResumeKey.Is(Extensions, p)) break;
                    answered = true;
                    // the same key again changes nothing: the server took the first answer. One that does not work (or a system without
                    // the curve) is a packet that does not read: no answer, and a loss ends as on a server without the extension
                    if (!TryRead(p, SessionResumeKey.Read, out byte[] key) || Manager.Secret?.ServerKey.AsSpan().SequenceEqual(key) == true
                        || !TryRead(p, _ => ResumeSecret.With(key), out var secret)) break;
                    Manager.Secret = secret;
                    await Send(new SessionResumeKey(secret.ClientKey), ct);
                    ResumeReady?.Invoke();
                    break;
                case Inbound.RequestHeartbeat:
                    if (TryRead(p, TickRequest.Read, out var beat)) await Send(new ResponseHeartbeat(beat.Tick, ElapsedMs), ct);
                    break;
                case Inbound.RequestClientTickSync:
                    if (TryRead(p, TickRequest.Read, out var sync)) await Send(new ResponseClientTickSync(sync.Tick, ElapsedMs), ct);
                    break;
                case Inbound.ResponseTimeSync:
                    if (TryRead(p, ApplyTimeSync, out bool again) && again) await Send(NextTimeSyncRequest(), ct);
                    break;
            }
            if (!answered) PacketReceived?.Invoke(p);
        }
    }
}
