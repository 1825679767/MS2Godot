using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Ms2.Net.Discord;

/// <summary>
/// Non-blocking Discord Rich Presence client speaking the local Discord IPC socket directly.
/// All public methods take a short lock and return immediately without I/O so the main thread never blocks.
/// No worker thread is started while disabled or without a valid application ID; when Discord is not running,
/// the worker silently waits and reconnects with exponential backoff when Discord starts later. On shutdown or
/// disable, sends a clear <c>SET_ACTIVITY</c> frame with a bounded timeout before closing the socket.
/// Any unexpected exception inside the worker loop is caught, logged, and retried after backoff so the worker
/// thread can never terminate the game process.
/// </summary>
public sealed class DiscordPresenceClient : IDisposable
{
    public const int MaxConsecutivePings = 8;

    /// <summary>
    /// Built-in default Discord application ID (empty until filled in for a release). Used when
    /// <c>[discord] app_id</c> / <c>MS2_DISCORD_APP_ID</c> is unset; a configured setting always overrides it.
    /// </summary>
    public const string DefaultAppId = "";

    /// <summary>Resolves the effective application ID: configured setting when non-empty, else <paramref name="defaultAppId"/>.</summary>
    public static string ResolveAppId(string configuredAppId, string defaultAppId = DefaultAppId) =>
        !string.IsNullOrWhiteSpace(configuredAppId) ? configuredAppId.Trim() : (defaultAppId ?? "").Trim();

    readonly Func<string, CancellationToken, IDiscordIpcTransport> connector;
    readonly Func<long> clock;
    readonly Func<int> pidProvider;
    readonly Action<string> log;
    readonly int reconnectInitialMs;
    readonly int reconnectMaxMs;
    readonly int ioTimeoutMs;
    readonly int idlePollMs;

    readonly object gate = new();
    readonly CancellationTokenSource ioCts = new();
    Thread worker;
    bool stopping;
    bool disposed;

    bool enabled;
    string appId;
    string overrideIpcPath;
    bool missingAppIdLogged;
    bool reconnectRequested;

    bool hasInput;
    DiscordPresenceInput lastInput;
    (DiscordPresenceKind Kind, int MapId, int DungeonRoomId) locationKey;
    long locationStartUnix;

    DiscordActivity desiredActivity;
    long desiredGen;
    long sentGen = -1;
    long nonceSeq;

    public DiscordPresenceClient(
        Func<string, IDiscordIpcTransport> connector = null,
        Func<long> clock = null,
        Func<int> pidProvider = null,
        Action<string> log = null,
        int reconnectInitialMs = 2000,
        int reconnectMaxMs = 10000,
        int ioTimeoutMs = 1500,
        int idlePollMs = 1000)
        : this(
            connector != null ? (path, _) => connector(path) : null,
            clock, pidProvider, log, reconnectInitialMs, reconnectMaxMs, ioTimeoutMs, idlePollMs)
    { }

    public DiscordPresenceClient(
        Func<string, CancellationToken, IDiscordIpcTransport> connector,
        Func<long> clock = null,
        Func<int> pidProvider = null,
        Action<string> log = null,
        int reconnectInitialMs = 2000,
        int reconnectMaxMs = 10000,
        int ioTimeoutMs = 1500,
        int idlePollMs = 1000)
    {
        this.connector = connector ?? DefaultConnect;
        this.clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        this.pidProvider = pidProvider ?? (() => Environment.ProcessId);
        this.log = log;
        this.reconnectInitialMs = Math.Max(10, reconnectInitialMs);
        this.reconnectMaxMs = Math.Max(this.reconnectInitialMs, reconnectMaxMs);
        this.ioTimeoutMs = Math.Max(50, ioTimeoutMs);
        this.idlePollMs = Math.Max(20, idlePollMs);
    }

    static IDiscordIpcTransport DefaultConnect(string overridePath, CancellationToken ct) =>
        LocalDiscordIpcTransport.TryConnect(overridePath, 500, out var t, ct) ? t : null;

    /// <summary>True when Discord Rich Presence is enabled with a valid application ID.</summary>
    public bool Active
    {
        get { lock (gate) return enabled && appId != null && !stopping; }
    }

    /// <summary>True when a background worker thread has been started.</summary>
    public bool WorkerStarted
    {
        get { lock (gate) return worker != null; }
    }

    /// <summary>The most recently formatted activity (for diagnostics and tests).</summary>
    public DiscordActivity CurrentActivity
    {
        get { lock (gate) return desiredActivity; }
    }

    /// <summary>
    /// Applies opt-in toggle, application ID, and optional test IPC socket path without changing <c>HideMap</c>.
    /// With no valid application ID the feature stays off and logs why once.
    /// </summary>
    public void Configure(bool wantEnabled, string rawAppId, string ipcPathOverride = null) =>
        ConfigureCore(wantEnabled, rawAppId, null, ipcPathOverride);

    /// <summary>
    /// Atomically applies <paramref name="hideMap"/> alongside opt-in toggle, application ID, and optional test IPC
    /// socket path under the same lock so enabling Rich Presence and Hide-map together never sends an unhidden map name.
    /// </summary>
    public void Configure(bool wantEnabled, string rawAppId, bool hideMap, string ipcPathOverride = null) =>
        ConfigureCore(wantEnabled, rawAppId, hideMap, ipcPathOverride);

    void ConfigureCore(bool wantEnabled, string rawAppId, bool? hideMap, string ipcPathOverride)
    {
        string logMsg = null;
        lock (gate)
        {
            if (stopping || disposed) return;
            if (hideMap is bool hm) ApplyHideMapLocked(hm);

            string normalized = DiscordIpcCodec.NormalizeAppId(rawAppId);
            if (wantEnabled && normalized == null)
            {
                if (!missingAppIdLogged)
                {
                    missingAppIdLogged = true;
                    logMsg = "discord: Rich Presence stayed off (no [discord] app_id in settings.cfg or MS2_DISCORD_APP_ID)";
                }
                if (enabled)
                {
                    enabled = false;
                    Monitor.Pulse(gate);
                }
            }
            else if (!wantEnabled)
            {
                missingAppIdLogged = false;
                if (enabled)
                {
                    enabled = false;
                    Monitor.Pulse(gate);
                }
            }
            else
            {
                missingAppIdLogged = false;
                bool targetChanged = !string.Equals(appId, normalized, StringComparison.Ordinal)
                    || !string.Equals(overrideIpcPath, ipcPathOverride, StringComparison.Ordinal);
                appId = normalized;
                overrideIpcPath = ipcPathOverride;
                enabled = true;
                if (targetChanged) reconnectRequested = true;
                EnsureWorkerLocked();
                Monitor.Pulse(gate);
            }
        }
        if (logMsg != null) SafeLog(logMsg);
    }

    /// <summary>
    /// Updates the presence on a field or menu transition. Preserves the per-map start timestamp when the
    /// location key (kind, map ID, dungeon room ID) has not changed; skips redundant IPC frames with zero
    /// allocations when the input is unchanged.
    /// </summary>
    public void SetPresence(in DiscordPresenceInput input)
    {
        lock (gate)
        {
            if (stopping || disposed) return;
            if (hasInput && input.SameAs(in lastInput)) return;
            var key = (input.Kind, input.MapId, input.DungeonRoomId);
            if (!hasInput || key != locationKey)
            {
                locationKey = key;
                locationStartUnix = clock();
            }
            hasInput = true;
            lastInput = input;
            var next = DiscordPresenceFormatter.Format(in input, locationStartUnix);
            if (Equals(next, desiredActivity)) return;
            desiredActivity = next;
            desiredGen++;
            if (worker != null) Monitor.Pulse(gate);
        }
    }

    /// <summary>Updates the "hide map" sub-toggle immediately while keeping the current map's start timestamp.</summary>
    public void SetHideMap(bool hideMap)
    {
        lock (gate)
        {
            if (stopping || disposed) return;
            if (ApplyHideMapLocked(hideMap) && worker != null)
                Monitor.Pulse(gate);
        }
    }

    bool ApplyHideMapLocked(bool hideMap)
    {
        if (!hasInput || lastInput.HideMap == hideMap) return false;
        lastInput = lastInput with { HideMap = hideMap };
        var next = DiscordPresenceFormatter.Format(in lastInput, locationStartUnix);
        if (Equals(next, desiredActivity)) return false;
        desiredActivity = next;
        desiredGen++;
        return true;
    }

    /// <summary>Clears any active presence, cancels pending I/O, closes the IPC socket, and stops the worker thread.</summary>
    public void Shutdown(int joinTimeoutMs = 1000)
    {
        Thread toJoin;
        lock (gate)
        {
            if (stopping) return;
            stopping = true;
            toJoin = worker;
            Monitor.PulseAll(gate);
        }
        try { ioCts.Cancel(); } catch (ObjectDisposedException) { }
        if (toJoin != null && toJoin != Thread.CurrentThread)
            toJoin.Join(joinTimeoutMs);
    }

    public void Dispose()
    {
        Shutdown();
        lock (gate) disposed = true;
        try { ioCts.Dispose(); } catch { }
    }

    bool IsStopping()
    {
        lock (gate) return stopping;
    }

    void EnsureWorkerLocked()
    {
        if (worker != null) return;
        worker = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "DiscordPresence",
        };
        worker.Start();
    }

    void WorkerLoop()
    {
        IDiscordIpcTransport transport = null;
        int backoff = reconnectInitialMs;
        try
        {
            while (true)
            {
                try
                {
                    bool curEnabled;
                    bool curStopping;
                    bool curReconnect;
                    string curAppId;
                    string curOverride;
                    DiscordActivity curActivity;
                    long curGen;

                    lock (gate)
                    {
                        curEnabled = enabled;
                        curStopping = stopping;
                        curReconnect = reconnectRequested;
                        curAppId = appId;
                        curOverride = overrideIpcPath;
                        curActivity = desiredActivity;
                        curGen = desiredGen;
                        if (curReconnect) reconnectRequested = false;
                    }

                    // Exit: clear presence if connected and leave loop
                    if (curStopping)
                    {
                        if (transport != null)
                        {
                            TryClearAndClose(transport);
                            transport = null;
                        }
                        return;
                    }

                    // Disabled or target missing: clear/drop existing connection
                    if (!curEnabled || curAppId == null)
                    {
                        if (transport != null)
                        {
                            TryClearAndClose(transport);
                            transport = null;
                            sentGen = -1;
                        }
                        backoff = reconnectInitialMs;
                        lock (gate)
                        {
                            if (!stopping && (!enabled || appId == null))
                                Monitor.Wait(gate);
                        }
                        continue;
                    }

                    if (curReconnect && transport != null)
                    {
                        TryClearAndClose(transport);
                        transport = null;
                        sentGen = -1;
                        backoff = reconnectInitialMs;
                    }

                    // Connect and handshake when disconnected
                    if (transport == null)
                    {
                        if (TryConnectAndHandshake(curAppId, curOverride, ioCts.Token, out transport))
                        {
                            // Keep backoff until a SET_ACTIVITY succeeds so a peer that drops immediately
                            // after handshake cannot trigger a tight 100%-CPU reconnect spin.
                            sentGen = -1;
                            continue;
                        }

                        // Discord not running or handshake rejected: silently wait with exponential backoff
                        WaitBackoff(ref backoff, curGen, wakeOnActivityChange: true);
                        continue;
                    }

                    // Connected: push pending activity change
                    if (curActivity != null && sentGen != curGen)
                    {
                        if (TrySendActivity(transport, curActivity, ioCts.Token))
                        {
                            sentGen = curGen;
                            backoff = reconnectInitialMs;
                        }
                        else
                        {
                            if (IsStopping()) continue;
                            DisposeQuiet(transport);
                            transport = null;
                            sentGen = -1;
                            WaitBackoff(ref backoff, curGen, wakeOnActivityChange: false);
                        }
                        continue;
                    }

                    // Connected and up to date: check for peer close/ping without blocking, then sleep
                    if (transport.PollReadable())
                    {
                        if (!HandleIncoming(transport, ioCts.Token))
                        {
                            if (IsStopping()) continue;
                            DisposeQuiet(transport);
                            transport = null;
                            sentGen = -1;
                            WaitBackoff(ref backoff, curGen, wakeOnActivityChange: false);
                            continue;
                        }
                    }

                    lock (gate)
                    {
                        if (!stopping && enabled && !reconnectRequested && desiredGen == curGen)
                            Monitor.Wait(gate, idlePollMs);
                    }
                }
                catch (Exception ex)
                {
                    // Catch-all guard: a worker thread exception must never abort the game process.
                    DisposeQuiet(transport);
                    transport = null;
                    sentGen = -1;
                    if (IsStopping()) return;
                    SafeLog($"discord: worker error ({ex.GetType().Name}): {ex.Message}");
                    WaitBackoff(ref backoff, -1, wakeOnActivityChange: false);
                }
            }
        }
        finally
        {
            DisposeQuiet(transport);
        }
    }

    void WaitBackoff(ref int backoff, long curGen, bool wakeOnActivityChange)
    {
        int waitMs = backoff;
        backoff = Math.Min(reconnectMaxMs, backoff * 2);
        lock (gate)
        {
            if (stopping || !enabled || reconnectRequested) return;
            if (wakeOnActivityChange && curGen >= 0 && desiredGen != curGen) return;
            Monitor.Wait(gate, waitMs);
        }
    }

    bool TryConnectAndHandshake(string clientId, string ipcOverride, CancellationToken ct, out IDiscordIpcTransport transport)
    {
        transport = null;
        IDiscordIpcTransport candidate = null;
        try
        {
            candidate = connector(ipcOverride, ct);
            if (candidate == null || ct.IsCancellationRequested) return false;
            candidate.SetTimeouts(ioTimeoutMs, ioTimeoutMs);
            DiscordIpcCodec.WriteFrame(candidate.Stream, DiscordIpcOp.Handshake, DiscordIpcCodec.BuildHandshake(clientId), ioTimeoutMs, ct);

            int pings = 0;
            while (!ct.IsCancellationRequested && !IsStopping())
            {
                if (!DiscordIpcCodec.TryReadFrame(candidate.Stream, out var reply, ioTimeoutMs, ct))
                    return false;
                if (reply.Op == DiscordIpcOp.Ping)
                {
                    if (++pings > MaxConsecutivePings) return false;
                    DiscordIpcCodec.WriteFrame(candidate.Stream, DiscordIpcOp.Pong, Encoding.UTF8.GetBytes(reply.Json), ioTimeoutMs, ct);
                    continue;
                }
                if (reply.Op == DiscordIpcOp.Frame && IsAcceptedHandshakeReply(reply.Json))
                {
                    transport = candidate;
                    candidate = null;
                    return true;
                }
                // Close, unknown opcode, ERROR dispatch, or malformed JSON all reject the handshake
                return false;
            }
            return false;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException or OperationCanceledException)
        {
            // Silent when Discord is unavailable, times out, or closes mid-handshake
            return false;
        }
        finally
        {
            DisposeQuiet(candidate);
        }
    }

    bool TrySendActivity(IDiscordIpcTransport transport, DiscordActivity activity, CancellationToken ct)
    {
        try
        {
            string nonce = Interlocked.Increment(ref nonceSeq).ToString(System.Globalization.CultureInfo.InvariantCulture);
            byte[] payload = DiscordIpcCodec.BuildSetActivity(pidProvider(), activity, nonce);
            DiscordIpcCodec.WriteFrame(transport.Stream, DiscordIpcOp.Frame, payload, ioTimeoutMs, ct);

            int pings = 0;
            while (!ct.IsCancellationRequested && !IsStopping())
            {
                if (!DiscordIpcCodec.TryReadFrame(transport.Stream, out var reply, ioTimeoutMs, ct))
                    return false;
                if (reply.Op == DiscordIpcOp.Ping)
                {
                    if (++pings > MaxConsecutivePings) return false;
                    DiscordIpcCodec.WriteFrame(transport.Stream, DiscordIpcOp.Pong, Encoding.UTF8.GetBytes(reply.Json), ioTimeoutMs, ct);
                    continue;
                }
                return reply.Op == DiscordIpcOp.Frame;
            }
            return false;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException or OperationCanceledException)
        {
            return false;
        }
    }

    bool HandleIncoming(IDiscordIpcTransport transport, CancellationToken ct)
    {
        try
        {
            if (!DiscordIpcCodec.TryReadFrame(transport.Stream, out var frame, ioTimeoutMs, ct))
                return false;
            if (frame.Op == DiscordIpcOp.Ping)
            {
                DiscordIpcCodec.WriteFrame(transport.Stream, DiscordIpcOp.Pong, Encoding.UTF8.GetBytes(frame.Json), ioTimeoutMs, ct);
                return true;
            }
            return frame.Op == DiscordIpcOp.Frame;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException or OperationCanceledException)
        {
            return false;
        }
    }

    void TryClearAndClose(IDiscordIpcTransport transport)
    {
        try
        {
            int clearTimeout = Math.Min(ioTimeoutMs, 300);
            transport.SetTimeouts(clearTimeout, clearTimeout);
            string nonce = Interlocked.Increment(ref nonceSeq).ToString(System.Globalization.CultureInfo.InvariantCulture);
            // Fresh CancellationToken.None so shutdown can still flush the clear frame within clearTimeout ms
            DiscordIpcCodec.WriteFrame(transport.Stream, DiscordIpcOp.Frame, DiscordIpcCodec.BuildSetActivity(pidProvider(), null, nonce), clearTimeout, CancellationToken.None);
            DiscordIpcCodec.TryReadFrame(transport.Stream, out _, clearTimeout, CancellationToken.None);
            DiscordIpcCodec.WriteFrame(transport.Stream, DiscordIpcOp.Close, DiscordIpcCodec.BuildClose(), clearTimeout, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException or OperationCanceledException)
        {
            // Best-effort on shutdown
        }
        finally
        {
            DisposeQuiet(transport);
        }
    }

    /// <summary>
    /// Validates a handshake reply JSON payload: must be a JSON object with string property <c>"evt":"READY"</c>.
    /// Non-object JSON (<c>null</c>, <c>[]</c>, numbers), non-string <c>evt</c>, invalid JSON, and <c>ERROR</c>
    /// replies all return false without throwing.
    /// </summary>
    internal static bool IsAcceptedHandshakeReply(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            if (!doc.RootElement.TryGetProperty("evt", out var evt)) return false;
            return evt.ValueKind == JsonValueKind.String
                && string.Equals(evt.GetString(), "READY", StringComparison.Ordinal);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    void SafeLog(string message)
    {
        try { log?.Invoke(message); }
        catch { }
    }

    static void DisposeQuiet(IDiscordIpcTransport transport)
    {
        if (transport == null) return;
        try { transport.Dispose(); }
        catch { }
    }
}
