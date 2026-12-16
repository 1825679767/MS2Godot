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
        readonly bool rejectHandshake;
        readonly List<DiscordIpcFrame> frames = new();
        readonly object gate = new();
        readonly ManualResetEventSlim frameAdded = new(false);

        Socket listener;
        Thread acceptThread;
        volatile bool stopped;
        readonly List<Socket> clients = new();

        public string SocketPath => socketPath;

        public FakeDiscordIpcServer(string path = null, bool rejectHandshake = false)
        {
            this.rejectHandshake = rejectHandshake;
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

                    if (frame.Op == DiscordIpcOp.Handshake)
                    {
                        if (rejectHandshake)
                        {
                            DiscordIpcCodec.WriteFrame(stream, DiscordIpcOp.Close, "{\"code\":4000,\"message\":\"Invalid Client ID\"}"u8);
                            break;
                        }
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
        Assert.That(keys, Is.EquivalentTo(new[] { "details", "state", "timestamps", "party" }));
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
}
