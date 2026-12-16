using System.Text.Json;

namespace Ms2.Net.Discord;

/// <summary>
/// Non-blocking Discord Rich Presence client speaking the local Discord IPC socket directly.
/// All public methods take a short lock and return immediately without I/O so the main thread never blocks.
/// No worker thread is started while disabled or without a valid application ID; when Discord is not running,
/// the worker silently waits and reconnects when Discord starts later. On shutdown or disable, sends a clear
/// <c>SET_ACTIVITY</c> frame before closing the socket.
/// </summary>
public sealed class DiscordPresenceClient : IDisposable
{
    readonly Func<string, IDiscordIpcTransport> connector;
    readonly Func<long> clock;
    readonly Func<int> pidProvider;
    readonly Action<string> log;
    readonly int reconnectInitialMs;
    readonly int reconnectMaxMs;
    readonly int ioTimeoutMs;
    readonly int idlePollMs;

    readonly object gate = new();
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

    static IDiscordIpcTransport DefaultConnect(string overridePath) =>
        LocalDiscordIpcTransport.TryConnect(overridePath, 500, out var t) ? t : null;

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
    /// Applies opt-in toggle, application ID, and optional test IPC socket path.
    /// With no valid application ID the feature stays off and logs why once.
    /// </summary>
    public void Configure(bool wantEnabled, string rawAppId, string ipcPathOverride = null)
    {
        string logMsg = null;
        lock (gate)
        {
            if (stopping || disposed) return;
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
        if (logMsg != null) log?.Invoke(logMsg);
    }

    /// <summary>
    /// Updates the presence on a field or menu transition. Preserves the per-map start timestamp when the
    /// location key (kind, map ID, dungeon room ID) has not changed; skips redundant IPC frames when the
    /// formatted activity is unchanged.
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
            if (stopping || disposed || !hasInput) return;
            if (lastInput.HideMap == hideMap) return;
            lastInput = lastInput with { HideMap = hideMap };
            var next = DiscordPresenceFormatter.Format(in lastInput, locationStartUnix);
            if (Equals(next, desiredActivity)) return;
            desiredActivity = next;
            desiredGen++;
            if (worker != null) Monitor.Pulse(gate);
        }
    }

    /// <summary>Clears any active presence, closes the IPC socket, and stops the worker thread.</summary>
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
        if (toJoin != null && toJoin != Thread.CurrentThread)
            toJoin.Join(joinTimeoutMs);
    }

    public void Dispose()
    {
        Shutdown();
        lock (gate) disposed = true;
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

                // Disabled or target changed: clear/drop existing connection
                if (!curEnabled || curAppId == null)
                {
                    if (transport != null)
                    {
                        TryClearAndClose(transport);
                        transport = null;
                        sentGen = -1;
                    }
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
                }

                // Connect and handshake when disconnected
                if (transport == null)
                {
                    if (TryConnectAndHandshake(curAppId, curOverride, out transport))
                    {
                        backoff = reconnectInitialMs;
                        sentGen = -1;
                        continue;
                    }

                    // Discord not running: silently wait with backoff, waking early on state change or shutdown
                    lock (gate)
                    {
                        if (!stopping && enabled && desiredGen == curGen && !reconnectRequested)
                            Monitor.Wait(gate, backoff);
                    }
                    backoff = Math.Min(reconnectMaxMs, backoff * 2);
                    continue;
                }

                // Connected: push pending activity change
                if (curActivity != null && sentGen != curGen)
                {
                    if (TrySendActivity(transport, curActivity))
                    {
                        sentGen = curGen;
                    }
                    else
                    {
                        DisposeQuiet(transport);
                        transport = null;
                        sentGen = -1;
                        backoff = reconnectInitialMs;
                    }
                    continue;
                }

                // Connected and up to date: check for peer close/ping without blocking, then sleep
                if (transport.PollReadable())
                {
                    if (!HandleIncoming(transport))
                    {
                        DisposeQuiet(transport);
                        transport = null;
                        sentGen = -1;
                        backoff = reconnectInitialMs;
                        continue;
                    }
                }

                lock (gate)
                {
                    if (!stopping && enabled && !reconnectRequested && desiredGen == curGen)
                        Monitor.Wait(gate, idlePollMs);
                }
            }
        }
        finally
        {
            DisposeQuiet(transport);
        }
    }

    bool TryConnectAndHandshake(string clientId, string ipcOverride, out IDiscordIpcTransport transport)
    {
        transport = null;
        try
        {
            transport = connector(ipcOverride);
            if (transport == null) return false;
            transport.SetTimeouts(ioTimeoutMs, ioTimeoutMs);
            DiscordIpcCodec.WriteFrame(transport.Stream, DiscordIpcOp.Handshake, DiscordIpcCodec.BuildHandshake(clientId));
            while (DiscordIpcCodec.TryReadFrame(transport.Stream, out var reply))
            {
                if (reply.Op == DiscordIpcOp.Ping)
                {
                    DiscordIpcCodec.WriteFrame(transport.Stream, DiscordIpcOp.Pong, System.Text.Encoding.UTF8.GetBytes(reply.Json));
                    continue;
                }
                if (reply.Op == DiscordIpcOp.Close)
                {
                    DisposeQuiet(transport);
                    transport = null;
                    return false;
                }
                if (reply.Op == DiscordIpcOp.Frame && IsReadyReply(reply.Json))
                    return true;
                // Any non-error frame reply from a minimal IPC server accepts handshake
                if (reply.Op == DiscordIpcOp.Frame)
                    return !IsErrorReply(reply.Json);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or System.Net.Sockets.SocketException)
        {
            // Silent when Discord is unavailable or closes mid-handshake
        }
        DisposeQuiet(transport);
        transport = null;
        return false;
    }

    bool TrySendActivity(IDiscordIpcTransport transport, DiscordActivity activity)
    {
        try
        {
            string nonce = Interlocked.Increment(ref nonceSeq).ToString(System.Globalization.CultureInfo.InvariantCulture);
            byte[] payload = DiscordIpcCodec.BuildSetActivity(pidProvider(), activity, nonce);
            DiscordIpcCodec.WriteFrame(transport.Stream, DiscordIpcOp.Frame, payload);
            while (DiscordIpcCodec.TryReadFrame(transport.Stream, out var reply))
            {
                if (reply.Op == DiscordIpcOp.Ping)
                {
                    DiscordIpcCodec.WriteFrame(transport.Stream, DiscordIpcOp.Pong, System.Text.Encoding.UTF8.GetBytes(reply.Json));
                    continue;
                }
                if (reply.Op == DiscordIpcOp.Close) return false;
                if (reply.Op == DiscordIpcOp.Frame) return true;
            }
            return false;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or System.Net.Sockets.SocketException)
        {
            return false;
        }
    }

    bool HandleIncoming(IDiscordIpcTransport transport)
    {
        try
        {
            if (!DiscordIpcCodec.TryReadFrame(transport.Stream, out var frame))
                return false;
            if (frame.Op == DiscordIpcOp.Close) return false;
            if (frame.Op == DiscordIpcOp.Ping)
                DiscordIpcCodec.WriteFrame(transport.Stream, DiscordIpcOp.Pong, System.Text.Encoding.UTF8.GetBytes(frame.Json));
            return true;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or System.Net.Sockets.SocketException)
        {
            return false;
        }
    }

    void TryClearAndClose(IDiscordIpcTransport transport)
    {
        try
        {
            transport.SetTimeouts(Math.Min(ioTimeoutMs, 300), Math.Min(ioTimeoutMs, 300));
            string nonce = Interlocked.Increment(ref nonceSeq).ToString(System.Globalization.CultureInfo.InvariantCulture);
            DiscordIpcCodec.WriteFrame(transport.Stream, DiscordIpcOp.Frame, DiscordIpcCodec.BuildSetActivity(pidProvider(), null, nonce));
            // Wait briefly for the server to acknowledge the clear frame before closing
            DiscordIpcCodec.TryReadFrame(transport.Stream, out _);
            DiscordIpcCodec.WriteFrame(transport.Stream, DiscordIpcOp.Close, DiscordIpcCodec.BuildClose());
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or System.Net.Sockets.SocketException)
        {
            // Best-effort on shutdown
        }
        finally
        {
            DisposeQuiet(transport);
        }
    }

    static bool IsReadyReply(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("evt", out var evt)
                && string.Equals(evt.GetString(), "READY", StringComparison.Ordinal);
        }
        catch (JsonException) { return false; }
    }

    static bool IsErrorReply(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("evt", out var evt)
                && string.Equals(evt.GetString(), "ERROR", StringComparison.Ordinal);
        }
        catch (JsonException) { return false; }
    }

    static void DisposeQuiet(IDiscordIpcTransport transport)
    {
        if (transport == null) return;
        try { transport.Dispose(); }
        catch { }
    }
}
