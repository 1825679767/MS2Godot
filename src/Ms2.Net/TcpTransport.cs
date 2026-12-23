using System.Collections.Concurrent;
using System.Net.Sockets;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Net;

/// <summary>
/// One TCP connection to a login or game server: connects, wraps the stream in a <see cref="MapleChannel"/> and runs a
/// <see cref="ClientSession"/> on a background task. Packets other than the keepalives (which the session answers on the
/// network thread) are queued in <see cref="Incoming"/> for the owner to drain on its own thread (the game's frame update).
/// No engine types here. A new instance per connection (the login to game hop opens a second one).
/// </summary>
public sealed class TcpTransport : IDisposable {
    TcpClient tcp = new() { NoDelay = true };
    readonly CancellationTokenSource cts = new();
    ClientSession session;
    Task run;
    int closed, disposed;
    OutPacketBuffer carry;
    string lastHost = ""; int lastPort;
    volatile bool wantAttempt, connected;
    readonly SoloLoop driver;
    volatile bool held;      // the resume keys were exchanged on this transport: the server holds the character when the connection breaks
    Timer silence;           // made with the first key, so a server without the extension costs nothing
    ClientSession watched; int watchedFrames, quietSeconds;

    /// <summary>The reconnection manager this connection reports to (TSingleton CReconnectionManagerCli): the server's options and context land here, a dropped game connection is taken back through it.</summary>
    public ReconnectionManager Reconnection { get; }
    /// <summary>The scene is the game scene (IReconnectHost.InGame): a reconnect only starts there. The owner sets it once the field was entered.</summary>
    public Func<bool> InGame { get; set; } = () => false;
    /// <summary>UIReconnectTopLayerNotify (0x4f78): attempt and attempts while a reconnect runs; <see cref="ReconnectProgressHidden"/> when it ends.</summary>
    public event Action<int, int> ReconnectProgress;
    public event Action ReconnectProgressHidden;
    /// <summary>OnReconnectPacket kind 3 in game: the server ended the session (SendRequestQuitAndDisconnect, scene 0x6200009 and the 0x20f box in the client).</summary>
    public event Action SessionEnded;
    /// <summary>WindowService uMsg 0x465 when reconnect gave up (windowservice.cpp:482-555): the error code for the disconnect box and return to scene 0x6200009.</summary>
    public event Action<int> ReconnectGaveUp;

    public TcpTransport() : this(lossTimer: true) { }

    /// <param name="lossTimer">false: <see cref="Loss"/> has no 1 s timer, the caller feeds <see cref="TcpLossMonitor.SampleNow"/> (tests).</param>
    public TcpTransport(bool lossTimer) {
        Reconnection = new ReconnectionManager(new ReconnectHost(this));
        driver = new SoloLoop(() => Volatile.Read(ref disposed) == 0 && Volatile.Read(ref closed) == 0 && Reconnection.IsReconnecting, DriveAsync);
        Loss = new TcpLossMonitor(() => Volatile.Read(ref tcp)?.Client, lossTimer);
    }

    /// <summary>The share of retransmitted TCP traffic over the last 10 s, read from the socket's own counters (see <see cref="TcpLossMonitor"/>); off until <see cref="TcpLossMonitor.Sampling"/> is set.</summary>
    public TcpLossMonitor Loss { get; }

    /// <summary>Received packets in arrival order; TryDequeue from the consumer thread.</summary>
    public ConcurrentQueue<RawPacket> Incoming { get; } = new();

    /// <summary>The warnings of the packets dropped before the owner saw them (<see cref="ClientSession.PacketFault"/>, the entry's own
    /// reads), for the owner to print; no more than <see cref="MaxFaults"/> wait, <see cref="LastFault"/> is always the newest.</summary>
    public ConcurrentQueue<string> Faults { get; } = new();
    public const int MaxFaults = 32;
    public string LastFault { get; private set; }

    internal void NoteFault(RawPacket p, Exception e) {
        Note(InboundFault.Describe(p, Profile, e));
    }

    void Note(string fault) {
        LastFault = fault;
        if (Faults.Count < MaxFaults) Faults.Enqueue(LastFault);
    }

    /// <summary>The next received packet. <paramref name="ended"/>: there is none and none will come. The connection's end is looked at
    /// before the queue: the read loop queues its last packet and then closes, so a queue looked at first could be empty and the
    /// connection closed right after with that packet unread.</summary>
    public bool TryNext(out RawPacket p, out bool ended) => TryTake(Incoming, () => IsClosed, out p, out ended);

    public static bool TryTake<T>(ConcurrentQueue<T> queue, Func<bool> closed, out T item, out bool ended) {
        bool last = closed();
        bool any = queue.TryDequeue(out item);
        ended = last && !any;
        return any;
    }

    /// <summary>The read loop's error when it ended on its own (stream closed by the peer, socket error, bad frame); null while open, after a
    /// clean Dispose, and when Dispose raced the error (the loop then ends by cancellation or a disposed socket, which is not a failure).
    /// <see cref="IsClosed"/> is true after either, and as soon as Dispose is called.</summary>
    public Exception Failure { get; private set; }
    public bool IsClosed => Volatile.Read(ref closed) != 0;
    /// <summary>Closed, with every packet and every warning taken: the owner has nothing left to handle before the close. The end is
    /// looked at first, as in <see cref="TryNext"/>.</summary>
    public bool IsDrained => IsClosed && Incoming.IsEmpty && Faults.IsEmpty;
    /// <summary>The connection closed because a reconnect gave up (<see cref="ReconnectGaveUp"/> already carried its 0x465 code).</summary>
    public bool ReconnectEnded { get; private set; }
    public event Action Closed;

    int clientClosing;
    /// <summary>g_socketClosing: the client is closing on the server's word (ShutdownNotice). A drop after it starts no reconnect
    /// (ShouldReconnect, reconnectionmanagercli.cpp:63), it is only the end.</summary>
    public bool ClientClosing { get => Volatile.Read(ref clientClosing) != 0; set => Volatile.Write(ref clientClosing, value ? 1 : 0); }

    /// <summary>The opcode numbers this connection speaks (the channel's profile).</summary>
    public ProtocolProfile Profile => session?.Channel.Profile ?? ProtocolProfile.Default;
    /// <summary>The named inbound op of a packet under this connection's profile; null for a number the profile does not know.</summary>
    public Inbound? OpOf(RawPacket p) => Profile.TryInbound(p.Opcode, out var op) ? op : null;
    public bool Is(RawPacket p, Inbound op) => Profile.Is(p.Opcode, op);

    /// <summary>The connected socket's local IPv4 as 4 bytes in network order; null when not connected or not IPv4.</summary>
    public byte[] LocalIPv4 => (tcp.Client?.LocalEndPoint as System.Net.IPEndPoint)?.Address is { } a && a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? a.GetAddressBytes()
        : (tcp.Client?.LocalEndPoint as System.Net.IPEndPoint)?.Address is { IsIPv4MappedToIPv6: true } m ? m.MapToIPv4().GetAddressBytes() : null;

    public ClientSession Session => session;
    public MapleChannel Channel => session?.Channel;

    /// <summary>Connects and starts the read loop. The hello is answered by the session; after it, <see cref="Send"/> works.</summary>
    public async Task ConnectAsync(string host, int port, CancellationToken ct = default) {
        await tcp.ConnectAsync(host, port, ct);
        lastHost = host; lastPort = port;
        Attach(new MapleChannel(tcp.GetStream()));
    }

    void Attach(MapleChannel channel) {
        var last = session;
        bool broke = last?.Channel.StreamBroke == true;
        var next = new ClientSession(channel) { Manager = Reconnection, Without = broke ? ExtensionSet.Of(ServerExtension.PacketCompression) : last?.Without ?? default };
        if (broke) Note($"a compressed packet of the server did not read ({Failure?.Message}): the session goes on without compression");
        if (last != null) { next.ContinueFrom(last); Failure = null; }   // a reconnect: the drop it recovers from is no failure of the new connection
        channel.KeepPending = () => Resuming;
        next.ResumeReady += OnResumeReady;
        session = next;
        session.Sender = SendAsync;   // the heartbeat, tick sync and time sync answers go through SendPacket's hold path (networkservice.cpp:746/753/796)
        carry = channel.Out;
        connected = true;
        Loss.Reset();   // a new socket: its counters start from zero
        session.PacketReceived += Incoming.Enqueue;
        session.PacketFault += NoteFault;
        var mine = session;
        run = Task.Run(() => RunAsync(mine));
    }

    async Task RunAsync(ClientSession mine) {
        try { await mine.RunAsync(cts.Token); }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (!cts.IsCancellationRequested && Volatile.Read(ref disposed) == 0) Failure = e; }   // after Dispose the socket error is expected: swallowed here, so the task never faults
        if (mine != session) return;   // a connection a reconnect already replaced
        connected = false;             // CGameSocket::m_state is no longer Connected: sends are held until the next connection
        if (Volatile.Read(ref disposed) == 0 && ReconnectAfterDrop()) return;
        Volatile.Write(ref closed, 1);
        try { Closed?.Invoke(); } catch { }
    }

    /// <summary>
    /// The read loop ended on a connection the client did not close. While a reconnect runs it is a failed attempt (OnReconnectFailed with the socket-closed code);
    /// else ShouldReconnect (reconnectionmanagercli.cpp @0x140aacf50) decides, and BeginReconnect starts the clock. True: the connection is not reported closed.
    /// </summary>
    bool ReconnectAfterDrop() {
        var m = Reconnection;
        if (m.IsReconnecting) { m.OnFailed(ReconnectionManager.ErrorSocketClosed); return m.IsReconnecting; }
        if (!m.ShouldReconnect(ReconnectionManager.ErrorSocketClosed)) return false;
        m.Begin(ReconnectionManager.ErrorSocketClosed);
        if (!m.IsReconnecting) return false;
        driver.Start();
        return true;
    }

    /// <summary>The main loop's part: the once-a-second Tick and the 0x46b attempt message (windowservice.cpp:558-578).</summary>
    async Task DriveAsync() {
        Reconnection.Tick();
        if (wantAttempt) {
            wantAttempt = false;
            if (!CanReconnect) Reconnection.OnFailed(ReconnectionManager.ErrorNotInGame);
            else if (!Reconnection.TryConnect() && Reconnection.IsReconnecting) Reconnection.OnFailed(ReconnectionManager.ErrorConnectFailed);
        }
        await Task.Delay(100);
    }

    /// <summary>In the game scene, or anywhere in the game while the server holds the character (a map change goes on after the resume).</summary>
    bool CanReconnect => InGame() || Reconnection.Resumable;

    /// <summary>The connection is lost and the server holds the character: until it has taken the player back, nothing the player asks for is
    /// kept or sent (<see cref="KeptWhileResuming"/>).</summary>
    public bool Resuming => Reconnection.Resumable && (!connected || Reconnection.IsReconnecting);

    /// <summary>
    /// What a resume may send late: the answers of the field load, which the server waits for whatever the time is, and the fall that ended
    /// during the gap, so a pulled plug saves nobody from it. The exit of a cut scene movie too: the client sends it once, at the skip or at a
    /// swf movie's last frame, and only the server's stop takes that frame, a black one, off the screen; late it does what it did at its time. Everything else is a request or a state of its moment. It is dropped, never
    /// queued: a purchase or a trade step made while the notice is up must not happen a minute later, or twice.
    /// </summary>
    public static bool KeptWhileResuming(IOutPacket packet) =>
        packet is ResponseFieldEnter or RequestLoadUgcMap or UgcLoadBannersRequest or CutSceneExitTrigger || packet.Op == Outbound.StateFallDamage;

    /// <summary>Seconds without one packet after which a connection counts as dead: a server that holds sessions
    /// sends something at least every 5 s, so a live one is never this quiet, and a socket whose network went away may not say so for minutes.
    /// Shorter during a resume's attempt.</summary>
    public const int SilentSeconds = 10, SilentAttemptSeconds = 5;

    void OnResumeReady() {
        held = true;
        if (Volatile.Read(ref silence) != null || Volatile.Read(ref disposed) != 0) return;
        var timer = new Timer(_ => WatchSilence(), null, 1000, 1000);
        Volatile.Write(ref silence, timer);
        if (Volatile.Read(ref disposed) != 0) timer.Dispose();   // Dispose ran before it could see the timer
    }

    /// <summary>
    /// Once a second: closes the socket of a connection that has been silent too long, and the reconnect starts as for any loss. It counts its
    /// own rounds and not the time that passed, so a machine that slept or stood still does not lose a live connection. Internal for tests.
    /// </summary>
    internal void WatchSilence() {
        var s = session;
        int frames = s.FramesRead;
        if (s != watched || frames != watchedFrames || !connected || !Reconnection.Resumable) { watched = s; watchedFrames = frames; quietSeconds = 0; return; }
        if (++quietSeconds < (Reconnection.IsReconnecting ? SilentAttemptSeconds : SilentSeconds)) return;
        quietSeconds = 0;
        try { Volatile.Read(ref tcp).Dispose(); } catch { }
    }

    int gaveUp;
    /// <summary>The reconnect gave up (window message 0x465): the connection is closed for the owner now.</summary>
    void GaveUp(int code) {
        if (Interlocked.Exchange(ref gaveUp, 1) != 0) return;   // the time ran out on an open attempt: closing its socket fails that attempt too
        ReconnectEnded = true;
        Failure ??= new IOException($"reconnect gave up (code {code})");
        Volatile.Write(ref closed, 1);
        try { ReconnectGaveUp?.Invoke(code); } catch { }
        try { Closed?.Invoke(); } catch { }
    }

    sealed class ReconnectHost(TcpTransport t) : IReconnectHost {
        public uint Now => unchecked((uint) Environment.TickCount64);
        public bool InGame => t.CanReconnect;
        public bool HasConnection => t.session != null;
        public bool HasNetworkService => true;
        public bool SocketDisconnected => Volatile.Read(ref t.disposed) != 0;
        public bool Closing => t.ClientClosing || Volatile.Read(ref t.disposed) != 0;   // g_socketClosing, or the owner is closing the socket (the client's shutdown flag)
        public string SocketHost => t.lastHost;
        public int SocketPort => t.lastPort;
        public int SocketSequence => t.session?.ReceivedCount ?? 0;   // CNetworkService::GetSocketSequence -> CGameSocket::GetSequence (@0x1412673f0, gamesocket.cpp:418)
        public bool IsConnected => t.tcp.Connected;
        public bool Connect(string host, int port) {
            try {
                var next = new TcpClient { NoDelay = true };
                using var wait = new CancellationTokenSource(GameClient.MoveConnectWaitMs);
                try { next.ConnectAsync(host, port, wait.Token).AsTask().GetAwaiter().GetResult(); }
                catch { next.Dispose(); throw; }
                var old = t.tcp;
                Volatile.Write(ref t.tcp, next);
                try {
                    // Dispose sets the flag before it closes tcp: it either closes this socket or is seen here
                    if (Volatile.Read(ref t.disposed) != 0) { next.Dispose(); return false; }
                    if (t.Reconnection.Resumable && t.Channel is { } last && !last.Retire(500)) {
                        old.Dispose();   // a send stuck on the dead socket: closing it ends the send
                        if (!last.Retire(500)) { next.Dispose(); return false; }
                    }
                    t.Attach(new MapleChannel(next.GetStream(), t.carry));
                    return true;
                } finally { try { old.Dispose(); } catch { } }   // after the attach: the old read loop then ends as a replaced one, not as a failed attempt
            } catch (Exception) { return false; }
        }
        public void Close() { try { t.tcp.Dispose(); } catch { } }
        public void SendReconnectRequest(ReconnectRequest request) {
            t.SendAsync(request).ContinueWith(x => { if (x.Exception != null) Console.Error.WriteLine($"net: ReconnectRequest not sent: {x.Exception.GetBaseException().Message}"); }, TaskScheduler.Default);
        }
        public void ShowProgress(int attempt, int attempts) => t.ReconnectProgress?.Invoke(attempt, attempts);
        public void HideProgress() => t.ReconnectProgressHidden?.Invoke();
        public void Notice(string text) { }
        public void PostAttempt(int code) => t.wantAttempt = true;
        public void PostGaveUp(int code) => t.GaveUp(code);
        public void EndSession() => t.SessionEnded?.Invoke();
    }

    /// <summary>
    /// CGameSocket::SendPacket (gamesocket.cpp:279-290). Not connected: dropped when the server's HoldSends option is 1, else held (PushPendingPacket).
    /// Connected during a reconnect: only types 1, 5, 6, 7 and 8 go out, everything else is held. Held packets are sent, numbered, ahead of the next
    /// packet the channel writes (FUN_140208960), so a reconnect's retransmit and the held ones never overlap.
    /// While the server holds the character (<see cref="Resuming"/>) only <see cref="KeptWhileResuming"/> is held, the rest is dropped.
    /// </summary>
    public Task SendAsync(IOutPacket packet, CancellationToken ct = default) {
        var ch = Channel;
        if (ch == null) return Channel.SendAsync(packet, ct);   // never connected: the caller's error as before
        bool defer = Reconnection.IsReconnecting;
        if (connected && !defer) return ch.SendAsync(packet, ct);
        if (!Profile.Has(packet.Op)) return Task.FromException(new KeyNotFoundException($"{Profile.Name}: no outbound number for {packet.Op}"));   // a faulted task, never a throw into the caller
        ushort type = (ushort) Profile.Number(packet.Op);
        if (connected && type is 1 or 5 or 6 or 7 or 8) return ch.SendAsync(packet, ct);
        if (Resuming) {
            if (!KeptWhileResuming(packet)) return Task.CompletedTask;
        } else if (!connected && Reconnection.Options[ReconnectionOptions.HoldSends] == 1) return Task.CompletedTask;
        carry.PushPending(type, HeldBody(packet, Profile));
        return Task.CompletedTask;
    }

    /// <summary>The body a held packet is queued with: written in the connection's profile form, as the channel writes it, so a packet held during a reconnect goes out as it would have live.</summary>
    public static byte[] HeldBody(IOutPacket packet, ProtocolProfile profile) {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        if (packet is IProfileOutPacket pp) pp.Write(w, profile); else packet.Write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    /// <summary>Cancels the read loop and closes the socket without waiting for the read task (safe on the main thread). Safe to call twice.</summary>
    public void Dispose() {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        Volatile.Write(ref closed, 1);   // closed for the caller now; the read task ends on its own
        Volatile.Read(ref silence)?.Dispose();
        var leaving = held && connected ? SendLeave() : Task.CompletedTask;
        cts.Cancel();
        Loss.Dispose();
        if (leaving.IsCompleted) CloseSocket();   // unblocks a pending read
        else _ = Task.WhenAny(leaving, Task.Delay(LeaveWaitMs)).ContinueWith(_ => CloseSocket(), TaskScheduler.Default);
        // no wait: the read task ends by itself (its socket is closed) and releases the token source then
        if (run == null || run.IsCompleted) cts.Dispose();
        else run.ContinueWith(t => { _ = t.Exception; cts.Dispose(); }, TaskScheduler.Default);   // reads t.Exception: RunAsync swallows its errors, but an unobserved one must never reach UnobservedTaskException
    }

    const int LeaveWaitMs = 500;

    /// <summary>Tells the server that this end is wanted, so it does not hold the character (<see cref="SessionLeave"/>). Normally written before it
    /// returns; a lost one only means that the server holds the character until its time is over.</summary>
    async Task SendLeave() {
        try { await Channel.SendAsync(new SessionLeave()).ConfigureAwait(false); } catch { }
    }

    void CloseSocket() {
        if (held) { try { tcp.Client?.Shutdown(SocketShutdown.Send); } catch { } }   // the leave's bytes go before the close
        tcp.Dispose();
    }
}
