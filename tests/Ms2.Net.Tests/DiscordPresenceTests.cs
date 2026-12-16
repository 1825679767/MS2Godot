using System.Net.Sockets;
using System.Text.Json;
using Ms2.Net.Discord;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// Tests for the opt-in local Discord IPC Rich Presence client (<see cref="DiscordPresenceClient"/>).
/// Uses a real Unix domain socket fake IPC server on Linux/macOS to record every wire frame:
/// handshake, activity updates per field change, dungeon party size, hide-map toggle, reconnect when
/// Discord starts later, and clear-on-exit.
/// </summary>
public class DiscordPresenceTests
{
    sealed class FakeDiscordIpcServer : IDisposable
    {
        readonly string socketPath;
        readonly Func<DiscordIpcFrame, NetworkStream, bool> customHandler;
        readonly List<DiscordIpcFrame> frames = new();
        readonly object gate = new();
        readonly ManualResetEventSlim frameAdded = new(false);

        Socket listener;
        Thread acceptThread;
        volatile bool stopped;
        readonly List<Socket> clients = new();
        int connections;

        public string SocketPath => socketPath;
        public int Connections => Volatile.Read(ref connections);

        public FakeDiscordIpcServer(string path = null, Func<DiscordIpcFrame, NetworkStream, bool> customHandler = null)
        {
            this.customHandler = customHandler;
            socketPath = path ?? Path.Combine(Path.GetTempPath(), $"ms2d-{Guid.NewGuid():N}"[..16] + ".sock");
            Start();
        }

        public void Start()
        {
            stopped = false;
            TryDeleteSocket();
            listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(socketPath));
            listener.Listen(4);
            acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "FakeDiscordIpcAccept" };
            acceptThread.Start();
        }

        public void StopKeepingPath()
        {
            stopped = true;
            try { listener?.Dispose(); } catch { }
            listener = null;
            lock (clients)
            {
                foreach (var c in clients)
                {
                    try { c.Shutdown(SocketShutdown.Both); } catch { }
                    try { c.Dispose(); } catch { }
                }
                clients.Clear();
            }
            acceptThread?.Join(1000);
            acceptThread = null;
            TryDeleteSocket();
        }

        public List<DiscordIpcFrame> Snapshot()
        {
            lock (gate) return new List<DiscordIpcFrame>(frames);
        }

        public bool WaitForCount(int count, int timeoutMs = 4000)
        {
            var deadline = Environment.TickCount64 + timeoutMs;
            while (true)
            {
                lock (gate)
                {
                    if (frames.Count >= count) return true;
                    frameAdded.Reset();
                }
                int remaining = (int)(deadline - Environment.TickCount64);
                if (remaining <= 0) return false;
                frameAdded.Wait(remaining);
            }
        }

        public bool WaitFor(Func<IReadOnlyList<DiscordIpcFrame>, bool> predicate, int timeoutMs = 4000)
        {
            var deadline = Environment.TickCount64 + timeoutMs;
            while (true)
            {
                lock (gate)
                {
                    if (predicate(frames)) return true;
                    frameAdded.Reset();
                }
                int remaining = (int)(deadline - Environment.TickCount64);
                if (remaining <= 0) return false;
                frameAdded.Wait(remaining);
            }
        }

        void AcceptLoop()
        {
            while (!stopped)
            {
                Socket client;
                try { client = listener.Accept(); }
                catch { break; }
                lock (clients) clients.Add(client);
                Interlocked.Increment(ref connections);
                var t = new Thread(() => ServeClient(client)) { IsBackground = true, Name = "FakeDiscordIpcClient" };
                t.Start();
            }
        }

        void ServeClient(Socket client)
        {
            try
            {
                using var stream = new NetworkStream(client, ownsSocket: true);
                while (!stopped && DiscordIpcCodec.TryReadFrame(stream, out var frame))
                {
                    lock (gate)
                    {
                        frames.Add(frame);
                        frameAdded.Set();
                    }

                    if (customHandler != null)
                    {
                        if (!customHandler(frame, stream)) break;
                        continue;
                    }

                    if (frame.Op == DiscordIpcOp.Handshake)
                    {
                        DiscordIpcCodec.WriteFrame(stream, DiscordIpcOp.Frame, "{\"cmd\":\"DISPATCH\",\"evt\":\"READY\",\"data\":{\"v\":1}}"u8);
                    }
                    else if (frame.Op == DiscordIpcOp.Frame)
                    {
                        DiscordIpcCodec.WriteFrame(stream, DiscordIpcOp.Frame, "{\"cmd\":\"SET_ACTIVITY\",\"data\":{},\"evt\":null}"u8);
                    }
                    else if (frame.Op == DiscordIpcOp.Close)
                    {
                        break;
                    }
                }
            }
            catch
            {
                // Client disconnected or server stopped
            }
        }

        void TryDeleteSocket()
        {
            try { if (File.Exists(socketPath)) File.Delete(socketPath); } catch { }
        }

        public void Dispose()
        {
            StopKeepingPath();
            frameAdded.Dispose();
        }
    }

    static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    static bool IsClearActivityFrame(DiscordIpcFrame f)
    {
        if (f.Op != DiscordIpcOp.Frame) return false;
        var root = Parse(f.Json);
        return root.GetProperty("cmd").GetString() == "SET_ACTIVITY"
            && root.GetProperty("args").GetProperty("activity").ValueKind == JsonValueKind.Null;
    }

    [Test]
    public void DefaultOffAndMissingAppIdStayOffAndExplainWhy()
    {
        var logs = new List<string>();
        int connectCalls = 0;
        using var client = new DiscordPresenceClient(
            connector: _ => { connectCalls++; return null; },
            log: logs.Add);

        // Default off: no worker, no connect, no log spam
        client.Configure(false, "");
        Assert.That(client.Active, Is.False);
        Assert.That(client.WorkerStarted, Is.False);
        Assert.That(connectCalls, Is.Zero);
        Assert.That(logs, Is.Empty);

        // Opt-in enabled with empty or invalid app_id: stays off and says why once
        client.Configure(true, "");
        client.Configure(true, "   ");
        client.Configure(true, "not-a-snowflake");
        Assert.That(client.Active, Is.False);
        Assert.That(client.WorkerStarted, Is.False);
        Assert.That(connectCalls, Is.Zero);
        Assert.That(logs, Has.Count.EqualTo(1));
        Assert.That(logs[0], Does.Contain("app_id"));
    }

    [Test]
    public void FakeIpcRecordsHandshakeMenusFieldsDungeonHideMapAndClearOnExit()
    {
        long now = 1_700_000_000;
        using var server = new FakeDiscordIpcServer();
        using var client = new DiscordPresenceClient(
            clock: () => now,
            pidProvider: () => 4242,
            reconnectInitialMs: 30,
            reconnectMaxMs: 100,
            ioTimeoutMs: 1000,
            idlePollMs: 50);

        client.Configure(true, "123456789012345678", server.SocketPath);
        client.SetPresence(new DiscordPresenceInput(DiscordPresenceKind.Menus));

        Assert.That(server.WaitForCount(2), Is.True, "handshake + menus activity");

        // Field 1: normal map
        now = 1_700_000_100;
        client.SetPresence(new DiscordPresenceInput(
            Kind: DiscordPresenceKind.Field,
            MapId: 2000001,
            MapName: "Tria",
            Level: 50,
            JobName: "Knight"));

        Assert.That(server.WaitForCount(3), Is.True, "field 1 activity");

        // Same field again with identical values: no duplicate frame
        now = 1_700_000_120;
        client.SetPresence(new DiscordPresenceInput(
            Kind: DiscordPresenceKind.Field,
            MapId: 2000001,
            MapName: "Tria",
            Level: 50,
            JobName: "Knight"));

        // Field 2: dungeon with party size
        now = 1_700_000_200;
        client.SetPresence(new DiscordPresenceInput(
            Kind: DiscordPresenceKind.Dungeon,
            MapId: 2000400,
            DungeonRoomId: 23000001,
            MapName: "Magma Gorge",
            DungeonName: "Fire Dragon",
            Level: 50,
            JobName: "Knight",
            PartySize: 2,
            PartyMax: 4));

        Assert.That(server.WaitForCount(4), Is.True, "dungeon activity");

        // Sub-toggle HideMap on while in dungeon: hides dungeon name, preserves start timestamp
        now = 1_700_000_250;
        client.SetHideMap(true);
        Assert.That(server.WaitForCount(5), Is.True, "hide-map dungeon update");

        // Field 3: normal map with HideMap still on: hides map name, new start timestamp
        now = 1_700_000_300;
        client.SetPresence(new DiscordPresenceInput(
            Kind: DiscordPresenceKind.Field,
            MapId: 2000023,
            MapName: "Henesys",
            Level: 51,
            JobName: "Knight",
            HideMap: true));

        Assert.That(server.WaitForCount(6), Is.True, "hide-map field update");

        // Exit: clears activity before closing socket
        client.Shutdown(2000);
        Assert.That(server.WaitFor(list => list.Any(IsClearActivityFrame)), Is.True, "clear activity on exit");

        var recorded = server.Snapshot();
        var setActivities = recorded.Where(f => f.Op == DiscordIpcOp.Frame).ToList();

        // 1. Handshake
        Assert.That(recorded[0].Op, Is.EqualTo(DiscordIpcOp.Handshake));
        var hs = Parse(recorded[0].Json);
        Assert.That(hs.GetProperty("v").GetInt32(), Is.EqualTo(1));
        Assert.That(hs.GetProperty("client_id").GetString(), Is.EqualTo("123456789012345678"));

        // 2. Menus
        var menusArgs = Parse(setActivities[0].Json).GetProperty("args");
        Assert.That(menusArgs.GetProperty("pid").GetInt32(), Is.EqualTo(4242));
        var menusAct = menusArgs.GetProperty("activity");
        Assert.That(menusAct.GetProperty("details").GetString(), Is.EqualTo("In menus"));
        Assert.That(menusAct.TryGetProperty("state", out _), Is.False);
        Assert.That(menusAct.GetProperty("timestamps").GetProperty("start").GetInt64(), Is.EqualTo(1_700_000_000));
        Assert.That(menusAct.TryGetProperty("party", out _), Is.False);

        // 3. Field 1: "In <map name>" + level/job, fresh timestamp
        var f1 = Parse(setActivities[1].Json).GetProperty("args").GetProperty("activity");
        Assert.That(f1.GetProperty("details").GetString(), Is.EqualTo("In Tria"));
        Assert.That(f1.GetProperty("state").GetString(), Is.EqualTo("Lv. 50 Knight"));
        Assert.That(f1.GetProperty("timestamps").GetProperty("start").GetInt64(), Is.EqualTo(1_700_000_100));
        Assert.That(f1.TryGetProperty("party", out _), Is.False);

        // 4. Field 2: "In dungeon <name>" + party size [2, 4], fresh timestamp
        var f2 = Parse(setActivities[2].Json).GetProperty("args").GetProperty("activity");
        Assert.That(f2.GetProperty("details").GetString(), Is.EqualTo("In dungeon Fire Dragon"));
        Assert.That(f2.GetProperty("state").GetString(), Is.EqualTo("Lv. 50 Knight"));
        Assert.That(f2.GetProperty("timestamps").GetProperty("start").GetInt64(), Is.EqualTo(1_700_000_200));
        var party = f2.GetProperty("party");
        Assert.That(party.GetProperty("id").GetString(), Is.Not.Empty);
        var size = party.GetProperty("size");
        Assert.That(size[0].GetInt32(), Is.EqualTo(2));
        Assert.That(size[1].GetInt32(), Is.EqualTo(4));

        // 5. HideMap toggled on in dungeon: dungeon name hidden, same start timestamp
        var f3 = Parse(setActivities[3].Json).GetProperty("args").GetProperty("activity");
        Assert.That(f3.GetProperty("details").GetString(), Is.EqualTo("In a dungeon"));
        Assert.That(f3.GetProperty("timestamps").GetProperty("start").GetInt64(), Is.EqualTo(1_700_000_200));

        // 6. Field 3 with HideMap: map name hidden, new start timestamp
        var f4 = Parse(setActivities[4].Json).GetProperty("args").GetProperty("activity");
        Assert.That(f4.GetProperty("details").GetString(), Is.EqualTo("In game"));
        Assert.That(f4.GetProperty("state").GetString(), Is.EqualTo("Lv. 51 Knight"));
        Assert.That(f4.GetProperty("timestamps").GetProperty("start").GetInt64(), Is.EqualTo(1_700_000_300));

        // 7. Clear on exit
        Assert.That(IsClearActivityFrame(setActivities[5]), Is.True);
    }

    [Test]
    public void SilentlyDoesNothingWhenDiscordNotRunningAndReconnectsLater()
    {
        string sockPath = Path.Combine(Path.GetTempPath(), $"ms2r-{Guid.NewGuid():N}"[..16] + ".sock");
        var logs = new List<string>();
        long now = 1_700_001_000;

        using var client = new DiscordPresenceClient(
            clock: () => now,
            log: logs.Add,
            reconnectInitialMs: 30,
            reconnectMaxMs: 60,
            ioTimeoutMs: 500,
            idlePollMs: 40);

        // Start with no IPC server running: must not throw, block, or log errors
        var sw = System.Diagnostics.Stopwatch.StartNew();
        client.Configure(true, "987654321098765432", sockPath);
        client.SetPresence(new DiscordPresenceInput(DiscordPresenceKind.Field, MapId: 2000001, MapName: "Tria", Level: 60, JobName: "Wizard"));
        sw.Stop();
        Assert.That(sw.ElapsedMilliseconds, Is.LessThan(200), "main-thread calls must never block");
        Thread.Sleep(120);
        Assert.That(logs, Is.Empty, "missing Discord is silent");

        // Discord starts later at the socket path: client reconnects automatically
        using var server = new FakeDiscordIpcServer(sockPath);
        Assert.That(server.WaitFor(list => list.Count >= 2), Is.True, "connects once Discord starts");
        var firstActivity = Parse(server.Snapshot().First(f => f.Op == DiscordIpcOp.Frame).Json).GetProperty("args").GetProperty("activity");
        Assert.That(firstActivity.GetProperty("details").GetString(), Is.EqualTo("In Tria"));

        // Discord exits and restarts later: client detects drop and reconnects cleanly
        server.StopKeepingPath();
        Thread.Sleep(120);
        server.Start();

        Assert.That(server.WaitFor(list => list.Count(f => f.Op == DiscordIpcOp.Handshake) >= 2 && list.Count(f => f.Op == DiscordIpcOp.Frame) >= 2),
            Is.True, "reconnects and re-sends activity after Discord restarts");

        client.Shutdown(2000);
        Assert.That(server.WaitFor(list => list.Any(IsClearActivityFrame)), Is.True, "clear sent on shutdown after reconnect");
    }

    [Test]
    public void ToggleOffClearsPresenceAndDisconnects()
    {
        using var server = new FakeDiscordIpcServer();
        using var client = new DiscordPresenceClient(
            clock: () => 1_700_002_000,
            reconnectInitialMs: 30,
            reconnectMaxMs: 80,
            ioTimeoutMs: 500,
            idlePollMs: 40);

        client.Configure(true, "111222333444555666", server.SocketPath);
        client.SetPresence(new DiscordPresenceInput(DiscordPresenceKind.Menus));
        Assert.That(server.WaitForCount(2), Is.True);

        // Toggle off: clears presence
        client.Configure(false, "111222333444555666", server.SocketPath);
        Assert.That(server.WaitFor(list => list.Any(IsClearActivityFrame)), Is.True, "turning off sends clear activity");

        // Toggle back on: reconnects and publishes again
        client.Configure(true, "111222333444555666", server.SocketPath);
        Assert.That(server.WaitFor(list => list.Count(f => f.Op == DiscordIpcOp.Handshake) >= 2), Is.True, "re-enabling reconnects");
    }

    [Test]
    public void PayloadSchemaNeverIncludesCharacterNameGuildOrServerAddress()
    {
        // Structural check: DiscordPresenceInput and DiscordActivity expose no character, guild, or server fields
        var inputProps = typeof(DiscordPresenceInput).GetProperties().Select(p => p.Name).ToArray();
        var actProps = typeof(DiscordActivity).GetProperties().Select(p => p.Name).ToArray();
        foreach (string forbidden in new[] { "Character", "CharName", "PlayerName", "Guild", "Server", "Host", "Port", "Address", "Channel", "Account" })
        {
            Assert.That(inputProps, Has.None.Contains(forbidden).IgnoreCase);
            Assert.That(actProps, Has.None.Contains(forbidden).IgnoreCase);
        }

        var activity = DiscordPresenceFormatter.Format(
            new DiscordPresenceInput(DiscordPresenceKind.Dungeon, MapId: 2000400, DungeonRoomId: 1, DungeonName: "Chaos Raid", Level: 70, JobName: "Priest", PartySize: 4, PartyMax: 10),
            1_700_003_000);
        string json = System.Text.Encoding.UTF8.GetString(DiscordIpcCodec.BuildSetActivity(123, activity, "1"));
        var actEl = Parse(json).GetProperty("args").GetProperty("activity");
        var keys = actEl.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(keys, Is.EquivalentTo(new[] { "details", "state", "timestamps", "party", "assets" }));
        var assetKeys = actEl.GetProperty("assets").EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(assetKeys, Is.EquivalentTo(new[] { "large_image", "large_text" }));
        Assert.That(actEl.GetProperty("assets").GetProperty("large_image").GetString(), Is.EqualTo("logo"));
        Assert.That(actEl.GetProperty("assets").GetProperty("large_text").GetString(), Is.EqualTo("MS2Godot"));

        var noImg = DiscordPresenceFormatter.Format(
            new DiscordPresenceInput(DiscordPresenceKind.Dungeon, MapId: 2000400, DungeonRoomId: 1, DungeonName: "Chaos Raid", Level: 70, JobName: "Priest", PartySize: 4, PartyMax: 10, LargeImage: ""),
            1_700_003_000);
        string noImgJson = System.Text.Encoding.UTF8.GetString(DiscordIpcCodec.BuildSetActivity(123, noImg, "2"));
        var noImgEl = Parse(noImgJson).GetProperty("args").GetProperty("activity");
        Assert.That(noImgEl.TryGetProperty("assets", out _), Is.False, "empty large_image omits assets object");
    }

    [Test]
    public void CandidatePathsCoverXdgRuntimeTmpSnapFlatpakAndWindowsPipes()
    {
        var env = new Dictionary<string, string>
        {
            ["XDG_RUNTIME_DIR"] = "/run/user/1000",
            ["TMPDIR"] = "/var/tmp",
        };
        var linux = DiscordIpcEndpoints.LinuxCandidatePaths(k => env.TryGetValue(k, out var v) ? v : null);
        Assert.That(linux, Does.Contain("/run/user/1000/discord-ipc-0"));
        Assert.That(linux, Does.Contain("/run/user/1000/discord-ipc-9"));
        Assert.That(linux, Does.Contain("/run/user/1000/app/com.discordapp.Discord/discord-ipc-0"));
        Assert.That(linux, Does.Contain("/run/user/1000/snap.discord/discord-ipc-0"));
        Assert.That(linux, Does.Contain("/var/tmp/discord-ipc-0"));
        Assert.That(linux, Does.Contain("/tmp/discord-ipc-0"));

        var win = DiscordIpcEndpoints.WindowsPipeNames();
        Assert.That(win, Has.Count.EqualTo(10));
        Assert.That(win[0], Is.EqualTo("discord-ipc-0"));
        Assert.That(win[9], Is.EqualTo("discord-ipc-9"));
    }

    [Test]
    public void DuplicateFieldUpdateDoesNotQueueWorkOrAllocateExcessively()
    {
        using var client = new DiscordPresenceClient(connector: _ => null, clock: () => 1_700_004_000);
        var input = new DiscordPresenceInput(DiscordPresenceKind.Field, MapId: 2000001, MapName: "Tria", Level: 50, JobName: "Knight");

        // Warm-up
        client.SetPresence(in input);
        client.SetPresence(in input);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
            client.SetPresence(in input);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        // No worker started, no IPC I/O, and zero allocations for redundant field calls
        Assert.That(client.WorkerStarted, Is.False);
        Assert.That(bytes, Is.Zero, "redundant field calls must allocate zero bytes");
    }

    [TestCase("null")]
    [TestCase("[]")]
    [TestCase("{\"evt\":123}")]
    [TestCase("{bad json")]
    [TestCase("{\"cmd\":\"DISPATCH\",\"evt\":\"ERROR\",\"data\":{\"code\":4000}}")]
    public void MalformedAndErrorHandshakesAreRejectedWithoutCrashOrSendingActivity(string badReply)
    {
        byte[] replyBytes = System.Text.Encoding.UTF8.GetBytes(badReply);
        using var server = new FakeDiscordIpcServer(customHandler: (frame, stream) =>
        {
            if (frame.Op == DiscordIpcOp.Handshake)
            {
                DiscordIpcCodec.WriteFrame(stream, DiscordIpcOp.Frame, replyBytes);
                return true;   // keep socket open on server side so a buggy client would keep using it
            }
            return false;
        });

        using var client = new DiscordPresenceClient(
            clock: () => 1_700_005_000,
            reconnectInitialMs: 80,
            reconnectMaxMs: 200,
            ioTimeoutMs: 500,
            idlePollMs: 40);

        client.Configure(true, "123456789012345678", server.SocketPath);
        client.SetPresence(new DiscordPresenceInput(DiscordPresenceKind.Field, MapId: 2000001, MapName: "Tria", Level: 50, JobName: "Knight"));

        Assert.That(server.WaitForCount(1), Is.True, "handshake sent");
        Thread.Sleep(200);
        client.Shutdown(2000);

        var recorded = server.Snapshot();
        Assert.That(recorded, Has.All.Matches<DiscordIpcFrame>(f => f.Op == DiscordIpcOp.Handshake),
            "rejected handshake must never proceed to SET_ACTIVITY on the socket");
    }

    [Test]
    public void UnexpectedWorkerExceptionIsCaughtLoggedAndBackedOff()
    {
        using var server = new FakeDiscordIpcServer();
        var logs = new List<string>();
        int attempts = 0;

        using var client = new DiscordPresenceClient(
            connector: (path, ct) =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                    throw new InvalidOperationException("simulated worker failure");
                return LocalDiscordIpcTransport.TryConnect(path, 500, out var t, ct) ? t : null;
            },
            clock: () => 1_700_005_100,
            log: msg => { lock (logs) logs.Add(msg); },
            reconnectInitialMs: 40,
            reconnectMaxMs: 120,
            ioTimeoutMs: 500,
            idlePollMs: 40);

        client.Configure(true, "123456789012345678", server.SocketPath);
        client.SetPresence(new DiscordPresenceInput(DiscordPresenceKind.Menus));

        Assert.That(server.WaitForCount(2), Is.True, "worker recovered after catching exception");
        lock (logs)
            Assert.That(logs.Any(l => l.Contains("worker error", StringComparison.Ordinal)), Is.True);
        client.Shutdown(2000);
    }

    [Test]
    public void DungeonPartySizeUpdatesPreserveStartTimestamp()
    {
        long now = 1_700_006_000;
        using var server = new FakeDiscordIpcServer();
        using var client = new DiscordPresenceClient(
            clock: () => now,
            reconnectInitialMs: 30,
            reconnectMaxMs: 100,
            ioTimeoutMs: 1000,
            idlePollMs: 40);

        client.Configure(true, "123456789012345678", server.SocketPath);

        // Enter dungeon with 2/4 party
        client.SetPresence(new DiscordPresenceInput(
            Kind: DiscordPresenceKind.Dungeon, MapId: 2000400, DungeonRoomId: 23000001,
            DungeonName: "Fire Dragon", Level: 50, JobName: "Knight", PartySize: 2, PartyMax: 4));
        Assert.That(server.WaitForCount(2), Is.True, "handshake + initial dungeon 2/4");

        // Member joins: 3/4 at later time (same dungeon -> preserve start timestamp)
        now = 1_700_006_050;
        client.SetPresence(new DiscordPresenceInput(
            Kind: DiscordPresenceKind.Dungeon, MapId: 2000400, DungeonRoomId: 23000001,
            DungeonName: "Fire Dragon", Level: 50, JobName: "Knight", PartySize: 3, PartyMax: 4));
        Assert.That(server.WaitForCount(3), Is.True, "party join 3/4");

        // Party disbands: 1/4 at later time (same dungeon -> preserve start timestamp)
        now = 1_700_006_120;
        client.SetPresence(new DiscordPresenceInput(
            Kind: DiscordPresenceKind.Dungeon, MapId: 2000400, DungeonRoomId: 23000001,
            DungeonName: "Fire Dragon", Level: 50, JobName: "Knight", PartySize: 1, PartyMax: 4));
        Assert.That(server.WaitForCount(4), Is.True, "party disband 1/4");

        client.Shutdown(2000);
        var acts = server.Snapshot()
            .Where(f => f.Op == DiscordIpcOp.Frame && !IsClearActivityFrame(f))
            .Select(f => Parse(f.Json).GetProperty("args").GetProperty("activity"))
            .ToList();

        Assert.That(acts, Has.Count.EqualTo(3));
        Assert.That(acts[0].GetProperty("party").GetProperty("size")[0].GetInt32(), Is.EqualTo(2));
        Assert.That(acts[1].GetProperty("party").GetProperty("size")[0].GetInt32(), Is.EqualTo(3));
        Assert.That(acts[2].GetProperty("party").GetProperty("size")[0].GetInt32(), Is.EqualTo(1));
        foreach (var a in acts)
            Assert.That(a.GetProperty("timestamps").GetProperty("start").GetInt64(), Is.EqualTo(1_700_006_000));
    }

    [Test]
    public void PostHandshakeDropBacksOffInsteadOfSpinning()
    {
        using var server = new FakeDiscordIpcServer(customHandler: (frame, stream) =>
        {
            if (frame.Op == DiscordIpcOp.Handshake)
            {
                DiscordIpcCodec.WriteFrame(stream, DiscordIpcOp.Frame, "{\"cmd\":\"DISPATCH\",\"evt\":\"READY\",\"data\":{\"v\":1}}"u8);
                return true;
            }
            // Drop immediately when SET_ACTIVITY arrives
            return false;
        });

        using var client = new DiscordPresenceClient(
            clock: () => 1_700_007_000,
            reconnectInitialMs: 60,
            reconnectMaxMs: 240,
            ioTimeoutMs: 500,
            idlePollMs: 40);

        client.Configure(true, "123456789012345678", server.SocketPath);
        client.SetPresence(new DiscordPresenceInput(DiscordPresenceKind.Menus));

        Thread.Sleep(280);
        int connects = server.Connections;
        client.Shutdown(2000);

        Assert.That(connects, Is.InRange(1, 5), $"expected backed-off reconnects, not a spin loop (saw {connects})");
    }

    [Test]
    public void PingFloodAndUnknownOpcodeAreRejected()
    {
        // 1. Unbounded Ping flood during handshake hits MaxConsecutivePings cap and drops
        int pongsSeen = 0;
        using (var pingServer = new FakeDiscordIpcServer(customHandler: (frame, stream) =>
        {
            if (frame.Op == DiscordIpcOp.Handshake)
            {
                DiscordIpcCodec.WriteFrame(stream, DiscordIpcOp.Ping, "{}"u8);
                return true;
            }
            if (frame.Op == DiscordIpcOp.Pong)
            {
                Interlocked.Increment(ref pongsSeen);
                DiscordIpcCodec.WriteFrame(stream, DiscordIpcOp.Ping, "{}"u8);
                return true;
            }
            return false;
        }))
        {
            using var client = new DiscordPresenceClient(
                clock: () => 1_700_008_000,
                reconnectInitialMs: 500,
                reconnectMaxMs: 1000,
                ioTimeoutMs: 500,
                idlePollMs: 40);

            client.SetPresence(new DiscordPresenceInput(DiscordPresenceKind.Menus));
            client.Configure(true, "123456789012345678", pingServer.SocketPath);
            Assert.That(pingServer.WaitFor(f => f.Count(x => x.Op == DiscordIpcOp.Pong) >= DiscordPresenceClient.MaxConsecutivePings), Is.True);
            Thread.Sleep(100);
            client.Shutdown(2000);

            Assert.That(pongsSeen, Is.EqualTo(pingServer.Connections * DiscordPresenceClient.MaxConsecutivePings));
            Assert.That(pingServer.Snapshot(), Has.None.Matches<DiscordIpcFrame>(f => f.Op == DiscordIpcOp.Frame));
        }

        // 2. Unknown opcode during handshake is rejected immediately
        using (var badOpServer = new FakeDiscordIpcServer(customHandler: (frame, stream) =>
        {
            if (frame.Op == DiscordIpcOp.Handshake)
            {
                DiscordIpcCodec.WriteFrame(stream, (DiscordIpcOp)99, "{}"u8);
                return true;
            }
            return false;
        }))
        {
            using var client = new DiscordPresenceClient(
                clock: () => 1_700_008_100,
                reconnectInitialMs: 500,
                reconnectMaxMs: 1000,
                ioTimeoutMs: 500,
                idlePollMs: 40);

            client.Configure(true, "123456789012345678", badOpServer.SocketPath);
            client.SetPresence(new DiscordPresenceInput(DiscordPresenceKind.Menus));
            Assert.That(badOpServer.WaitForCount(1), Is.True);
            Thread.Sleep(100);
            client.Shutdown(2000);

            Assert.That(badOpServer.Snapshot(), Has.None.Matches<DiscordIpcFrame>(f => f.Op == DiscordIpcOp.Frame));
        }
    }

    sealed class HungNonTimeoutStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override bool CanTimeout => false;
        public override long Length => 0;
        public override long Position { get => 0; set { } }
        public override void Flush() { }
        public override Task FlushAsync(CancellationToken ct) => Task.CompletedTask;
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("sync Read would block forever without timeout");
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            ct.Register(() => tcs.TrySetCanceled(ct));
            return new ValueTask<int>(tcs.Task);
        }
        public override void Write(byte[] buffer, int offset, int count) { }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => ValueTask.CompletedTask;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    sealed class HungNonTimeoutTransport : IDiscordIpcTransport
    {
        public Stream Stream { get; } = new HungNonTimeoutStream();
        public bool Disposed { get; private set; }
        public void SetTimeouts(int readTimeoutMs, int writeTimeoutMs) { }
        public bool PollReadable() => false;
        public void Dispose() { Disposed = true; Stream.Dispose(); }
    }

    [Test]
    public void HungNonTimeoutTransportTimesOutAndShutsDownPromptly()
    {
        var transports = new List<HungNonTimeoutTransport>();
        using var client = new DiscordPresenceClient(
            connector: (_, _) =>
            {
                var t = new HungNonTimeoutTransport();
                lock (transports) transports.Add(t);
                return t;
            },
            clock: () => 1_700_009_000,
            reconnectInitialMs: 40,
            reconnectMaxMs: 100,
            ioTimeoutMs: 120,
            idlePollMs: 40);

        client.Configure(true, "123456789012345678");
        client.SetPresence(new DiscordPresenceInput(DiscordPresenceKind.Menus));

        // Wait until first hung handshake times out and retries (proving ReadAsync timeout fired even with CanTimeout == false)
        var deadline = Environment.TickCount64 + 2000;
        while (Environment.TickCount64 < deadline)
        {
            lock (transports) if (transports.Count >= 2 && transports[0].Disposed) break;
            Thread.Sleep(20);
        }
        lock (transports)
        {
            Assert.That(transports.Count, Is.GreaterThanOrEqualTo(2), "hung CanTimeout==false transport must time out and retry");
            Assert.That(transports[0].Disposed, Is.True);
        }

        // Shutdown while blocked in the next hung read must complete rapidly via CancellationToken
        var sw = System.Diagnostics.Stopwatch.StartNew();
        client.Shutdown(2000);
        sw.Stop();
        Assert.That(sw.ElapsedMilliseconds, Is.LessThan(500), $"shutdown took {sw.ElapsedMilliseconds} ms on hung transport");
    }

    [Test]
    public void EnablingPresenceWithHideMapNeverLeaksMapName()
    {
        using var server = new FakeDiscordIpcServer();
        using var client = new DiscordPresenceClient(
            clock: () => 1_700_010_000,
            reconnectInitialMs: 30,
            reconnectMaxMs: 80,
            ioTimeoutMs: 1000,
            idlePollMs: 40);

        // Player is already on a field while Rich Presence and HideMap are both off
        client.SetPresence(new DiscordPresenceInput(
            Kind: DiscordPresenceKind.Field, MapId: 2000001, MapName: "Secret Map",
            Level: 60, JobName: "Wizard", HideMap: false));

        // Player enables both Discord Rich Presence and HideMap together and clicks OK
        client.Configure(true, "123456789012345678", hideMap: true, server.SocketPath);
        Assert.That(server.WaitForCount(2), Is.True, "handshake + first activity");
        client.Shutdown(2000);

        var recorded = server.Snapshot();
        var setActs = recorded.Where(f => f.Op == DiscordIpcOp.Frame && !IsClearActivityFrame(f)).ToList();
        Assert.That(setActs, Has.Count.EqualTo(1));
        Assert.That(Parse(setActs[0].Json).GetProperty("args").GetProperty("activity").GetProperty("details").GetString(),
            Is.EqualTo("In game"));
        foreach (var frame in recorded)
            Assert.That(frame.Json, Does.Not.Contain("Secret Map"), "map name must never appear in any frame");
    }

    [Test]
    public void TryReadFrameRejectsNegativeMaxBytes()
    {
        using var ms = new MemoryStream();
        DiscordIpcCodec.WriteFrame(ms, DiscordIpcOp.Frame, "{\"ok\":true}"u8);
        ms.Position = 0;
        Assert.That(DiscordIpcCodec.TryReadFrame(ms, out _, maxBytes: -1), Is.False);
        ms.Position = 0;
        Assert.That(DiscordIpcCodec.TryReadFrame(ms, out _, 500, CancellationToken.None, maxBytes: -1), Is.False);
    }

    [Test]
    public void ActivityAssetsIncludedWhenLargeImageSetAndOmittedWhenEmpty()
    {
        using var server = new FakeDiscordIpcServer();
        using var client = new DiscordPresenceClient(
            clock: () => 1_700_011_000,
            reconnectInitialMs: 30,
            reconnectMaxMs: 80,
            ioTimeoutMs: 1000,
            idlePollMs: 40);

        client.Configure(true, "123456789012345678", server.SocketPath);

        // 1. Default LargeImage ("logo")
        client.SetPresence(new DiscordPresenceInput(DiscordPresenceKind.Menus));
        Assert.That(server.WaitForCount(2), Is.True, "handshake + default logo menus");

        // 2. Custom LargeImage
        client.SetPresence(new DiscordPresenceInput(
            Kind: DiscordPresenceKind.Field, MapId: 2000001, MapName: "Tria",
            Level: 50, JobName: "Knight", LargeImage: "custom_icon"));
        Assert.That(server.WaitForCount(3), Is.True, "custom large_image field");

        // 3. Empty LargeImage omits assets completely
        client.SetPresence(new DiscordPresenceInput(
            Kind: DiscordPresenceKind.Field, MapId: 2000023, MapName: "Henesys",
            Level: 50, JobName: "Knight", LargeImage: ""));
        Assert.That(server.WaitForCount(4), Is.True, "empty large_image omits assets");

        client.Shutdown(2000);

        var acts = server.Snapshot()
            .Where(f => f.Op == DiscordIpcOp.Frame && !IsClearActivityFrame(f))
            .Select(f => Parse(f.Json).GetProperty("args").GetProperty("activity"))
            .ToList();
        Assert.That(acts, Has.Count.EqualTo(3));

        // 1. Default logo + MS2Godot, no small_image
        var a0 = acts[0].GetProperty("assets");
        Assert.That(a0.GetProperty("large_image").GetString(), Is.EqualTo("logo"));
        Assert.That(a0.GetProperty("large_text").GetString(), Is.EqualTo("MS2Godot"));
        Assert.That(a0.TryGetProperty("small_image", out _), Is.False);
        Assert.That(a0.TryGetProperty("small_text", out _), Is.False);

        // 2. Custom image key + MS2Godot
        var a1 = acts[1].GetProperty("assets");
        Assert.That(a1.GetProperty("large_image").GetString(), Is.EqualTo("custom_icon"));
        Assert.That(a1.GetProperty("large_text").GetString(), Is.EqualTo("MS2Godot"));
        Assert.That(a1.TryGetProperty("small_image", out _), Is.False);

        // 3. Empty image key omits assets object entirely
        Assert.That(acts[2].TryGetProperty("assets", out _), Is.False);
    }

    [Test]
    public void DefaultAppIdUsedWhenUnsetAndOverriddenBySettings()
    {
        const string expectedDefault = "1582581953952223424";
        const string userOverride = "999888777666555444";

        // Built-in default application ID is valid and used when settings leave app_id empty
        Assert.That(DiscordPresenceClient.DefaultAppId, Is.EqualTo(expectedDefault));
        Assert.That(DiscordIpcCodec.IsValidAppId(DiscordPresenceClient.DefaultAppId), Is.True);
        Assert.That(DiscordPresenceClient.ResolveAppId(null), Is.EqualTo(expectedDefault));
        Assert.That(DiscordPresenceClient.ResolveAppId(""), Is.EqualTo(expectedDefault));
        Assert.That(DiscordPresenceClient.ResolveAppId("   "), Is.EqualTo(expectedDefault));

        // Explicit settings.cfg / env app_id still overrides the built-in default
        Assert.That(DiscordPresenceClient.ResolveAppId(userOverride), Is.EqualTo(userOverride));

        // End-to-end handshake with resolved default ID + default "logo" / "MS2Godot" assets
        using var server = new FakeDiscordIpcServer();
        using var client = new DiscordPresenceClient(
            clock: () => 1_700_012_000,
            reconnectInitialMs: 30,
            reconnectMaxMs: 80,
            ioTimeoutMs: 1000,
            idlePollMs: 40);

        client.Configure(true, DiscordPresenceClient.ResolveAppId(""), server.SocketPath);
        client.SetPresence(new DiscordPresenceInput(DiscordPresenceKind.Field, MapId: 2000001, MapName: "Tria", Level: 50, JobName: "Knight"));
        Assert.That(server.WaitForCount(2), Is.True, "handshake + activity with built-in default ID");
        client.Shutdown(2000);

        var recorded = server.Snapshot();
        Assert.That(recorded[0].Op, Is.EqualTo(DiscordIpcOp.Handshake));
        Assert.That(Parse(recorded[0].Json).GetProperty("client_id").GetString(), Is.EqualTo(expectedDefault));
        var act = Parse(recorded[1].Json).GetProperty("args").GetProperty("activity");
        Assert.That(act.GetProperty("assets").GetProperty("large_image").GetString(), Is.EqualTo("logo"));
        Assert.That(act.GetProperty("assets").GetProperty("large_text").GetString(), Is.EqualTo("MS2Godot"));
    }
}
