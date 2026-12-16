// The census's player-enter mode: other players entering and leaving a crowded field one at a time, each through the real
// receive path's spawn (RemoteLayer.Drain -> Spawn), from recorded FieldAddUser bodies.
//   MS2_CENSUS_ENTER=file          the players: a file of u32 length + FieldAddUser body records (no opcode)
//   MS2_CENSUS_ENTER_PROFILE=kms   the bodies' protocol (default gms2)
//   MS2_CENSUS_ENTER_CROWD=n       players already here before measuring (default 25)
//   MS2_CENSUS_ENTER_EVERY=frames  frames between two events (default 90); each event's window is these frames
//   MS2_CENSUS_ENTER_LEAVE=n       after every player entered, the last n leave one at a time, then enter again (default 6)
//   MS2_CENSUS_ENTER_PREP=0        the dress reads its gear on the main thread (RemoteLayer.GearPrepOff, the shape before)
//   MS2_CENSUS_ENTER_TSV=file      every measured frame: index, ms, the event that fired on it, players spawned, gen0 GCs and
//                                  the main thread's KB allocated on it
// Prints "census-enter <kind> <i> max_ms .. over50 .. gc0 .. gc1 .. gc2 .. pause_ms .. alloc_mb .. main_mb .." per event (and
// "idle" windows before the first), then "census-enter-summary ..." per kind, then quits.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

public sealed partial class GpuCensus
{
    List<FieldAddUser> enterUsers;
    readonly List<(string Kind, int User)> enterEvents = new();
    int enterEvery, enterFrame, enterIdle = 3;
    long enterLast;
    // the window's frames and the counters at its start
    double winMax; int winOver50, winFrames;
    int wg0, wg1, wg2; TimeSpan wPause; long wAlloc, wMain;
    readonly Dictionary<string, List<(double Max, double Pause, double Mb)>> enterStats = new();
    System.IO.StreamWriter enterTsv;
    string enterMark;
    // the counters at the last tsv row
    int rowSpawned, rowGc0; long rowMain;

    bool EnterMode => enterUsers != null;

    static List<FieldAddUser> ReadEnterUsers(string path, ProtocolProfile profile)
    {
        var list = new List<FieldAddUser>();
        var bytes = System.IO.File.ReadAllBytes(path);
        for (int o = 0; o + 4 <= bytes.Length;)
        {
            int n = BitConverter.ToInt32(bytes, o); o += 4;
            var body = new byte[n];
            Array.Copy(bytes, o, body, 0, n); o += n;
            try { list.Add(FieldAddUser.Read(new Maple2.PacketLib.Tools.ByteReader(body), profile)); }
            catch (Exception ex) { GD.Print($"census-enter skip record {list.Count}: {ex.Message}"); }
        }
        return list;
    }

    void SpawnEnter(ModelBuilder builder, Vector3 at)
    {
        var profile = Env("MS2_CENSUS_ENTER_PROFILE", "gms2") == "kms" ? ProtocolProfile.Kms2525 : ProtocolProfile.Gms2;
        enterUsers = ReadEnterUsers(Env("MS2_CENSUS_ENTER"), profile);
        int crowdN = Math.Min(EnvI("MS2_CENSUS_ENTER_CROWD", 25), enterUsers.Count);
        int leave = Math.Min(EnvI("MS2_CENSUS_ENTER_LEAVE", 6), enterUsers.Count - crowdN);
        enterEvery = EnvI("MS2_CENSUS_ENTER_EVERY", 90);
        var p = player;
        remotes = new RemoteLayer(field, builder, -1) { Viewer = () => p?.GlobalPosition ?? at };
        remotes.Tracker.Profile = profile;
        remoteHome = new System.Numerics.Vector3(at.X, -at.Z, at.Y);
        var space = field.GetWorld3D().DirectSpaceState;
        var ray = RayQuery.CastRay();
        int count = enterUsers.Count;
        for (int i = 0; i < count; i++)
        {
            var u = enterUsers[i];
            u.ObjectId = RemoteBase + i;
            u.Passengers = Array.Empty<(int, byte)>();
            var f = Flat(i, count, 0);
            var hit = ray.Nearest(space, new Vector3(f.X, at.Y + 200, -f.Y), new Vector3(f.X, at.Y - 2000, -f.Y), default, uint.MaxValue);
            u.Position = hit is { } h ? new System.Numerics.Vector3(f.X, f.Y, h.Position.Y) : f;
        }
        // set before the crowd is queued, so the crowd loads the same way the measured enters do
        RemoteLayer.GearPrepOff = Env("MS2_CENSUS_ENTER_PREP") == "0";
        for (int i = 0; i < crowdN; i++) remotes.Tracker.AddUser(new UserAddedEvent(0, enterUsers[i], false));
        for (int i = crowdN; i < count; i++) enterEvents.Add(("enter", i));
        for (int i = count - leave; i < count; i++) enterEvents.Add(("leave", i));
        for (int i = count - leave; i < count; i++) enterEvents.Add(("reenter", i));
        if (Env("MS2_CENSUS_ENTER_TSV") is { Length: > 0 } tsv) { enterTsv = new System.IO.StreamWriter(tsv); enterTsv.WriteLine("frame\tms\tevent\tspawned\tgc0\tmain_kb"); }
        GD.Print($"census-enter {name}: {count} players read, crowd {crowdN}, {enterEvents.Count} events every {enterEvery} frames, gc {GCSettings()}");
    }

    static string GCSettings() => $"server={System.Runtime.GCSettings.IsServerGC} latency={System.Runtime.GCSettings.LatencyMode} name={System.Environment.GetEnvironmentVariable("DOTNET_GCName") ?? "-"}";

    void WindowStart()
    {
        winMax = 0; winOver50 = 0; winFrames = 0;
        wg0 = GC.CollectionCount(0); wg1 = GC.CollectionCount(1); wg2 = GC.CollectionCount(2);
        wPause = GC.GetTotalPauseDuration(); wAlloc = GC.GetTotalAllocatedBytes(); wMain = GC.GetAllocatedBytesForCurrentThread();
    }

    void WindowEnd(string kind, int user)
    {
        double pause = (GC.GetTotalPauseDuration() - wPause).TotalMilliseconds, mb = (GC.GetTotalAllocatedBytes() - wAlloc) / 1048576.0;
        double mainMb = (GC.GetAllocatedBytesForCurrentThread() - wMain) / 1048576.0;
        GD.Print($"census-enter {kind} {user} max_ms {winMax:F1} over50 {winOver50} gc0 {GC.CollectionCount(0) - wg0} gc1 {GC.CollectionCount(1) - wg1} gc2 {GC.CollectionCount(2) - wg2} pause_ms {pause:F1} alloc_mb {mb:F2} main_mb {mainMb:F2} users {remotes.UserCount}");
        if (!enterStats.TryGetValue(kind, out var l)) enterStats[kind] = l = new();
        l.Add((winMax, pause, mb));
    }

    /// <summary>Runs every frame from the spawn on: the crowd loads in the warm-up, then idle windows, then one event a window.</summary>
    void TickEnter()
    {
        long now = Stopwatch.GetTimestamp();
        double dt = enterLast == 0 ? 0 : (now - enterLast) * 1000.0 / Stopwatch.Frequency;
        enterLast = now;
        int n = frame - SpawnAt - warm;
        if (n < 0) { rowSpawned = remotes.UsersSpawned; rowGc0 = GC.CollectionCount(0); rowMain = GC.GetAllocatedBytesForCurrentThread(); RemoteLayer.GearHoldTimeouts = 0;
            // the gear counters count the measured events only, not the crowd, the own player or the portrait
            EquipApplier.GearReadOff = EquipApplier.GearDecodedOff = EquipApplier.GearMainReads = 0; RemoteLayer.GearForcedTakes = 0;
            return; }
        if (n > 0)
        {
            winFrames++;
            if (dt > winMax) winMax = dt;
            if (dt > 50) winOver50++;
            int tg = GC.CollectionCount(0); long tb = GC.GetAllocatedBytesForCurrentThread();
            enterTsv?.WriteLine($"{n}\t{dt:F2}\t{enterMark}\t{remotes.UsersSpawned - rowSpawned}\t{tg - rowGc0}\t{(tb - rowMain) / 1024}");
            rowSpawned = remotes.UsersSpawned; rowGc0 = tg; rowMain = tb;
            enterMark = null;
        }
        if (n % enterEvery != 0) return;
        int w = n / enterEvery;   // the window that ends here
        if (w > 0)
        {
            if (w <= enterIdle) WindowEnd("idle", w);
            else WindowEnd(enterEvents[w - enterIdle - 1].Kind, enterEvents[w - enterIdle - 1].User);
        }
        if (w >= enterIdle + enterEvents.Count)
        {
            foreach (var (kind, l) in enterStats)
            {
                var max = l.Select(x => x.Max).OrderBy(x => x).ToArray();
                GD.Print($"census-enter-summary {kind} n {l.Count} max_ms_median {max[max.Length / 2]:F1} max_ms_worst {max[^1]:F1} pause_ms_mean {l.Average(x => x.Pause):F1} pause_ms_worst {l.Max(x => x.Pause):F1} alloc_mb_mean {l.Average(x => x.Mb):F2}");
            }
            GD.Print($"census-enter-gear read_off {EquipApplier.GearReadOff} decoded_off {EquipApplier.GearDecodedOff} main_reads {EquipApplier.GearMainReads} hold_timeouts {RemoteLayer.GearHoldTimeouts} forced_takes {RemoteLayer.GearForcedTakes} held {remotes.HeldUsers} prep_off {RemoteLayer.GearPrepOff}");
            enterTsv?.Dispose();
            GetTree().Quit(0);
            return;
        }
        WindowStart();
        if (w < enterIdle) return;
        var (k, i) = enterEvents[w - enterIdle];
        enterMark = k + i;
        if (k == "leave") remotes.Tracker.Events.Enqueue(new UserRemovedEvent(0, enterUsers[i].ObjectId));
        else remotes.Tracker.AddUser(new UserAddedEvent(0, enterUsers[i], false));
    }
}
