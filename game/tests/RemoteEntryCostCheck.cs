using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;
using V3 = System.Numerics.Vector3;

namespace Ms2Godot.Tests;

/// <summary>
/// The main thread's cost of other players coming into view (res://tests/remote_entry_cost.tscn): 1, 5, 15 and 30 players in
/// mixed gear, every fifth on a mount and every third with a pet, are added in one burst, leave, and come back. For each
/// group and pass it prints the time and managed bytes by part (<see cref="SpawnCost"/>), the worst frame's sum of them,
/// the baked route's swaps, and the frames until every player is shown. Each group wears gear no earlier group wore, so its
/// first entry reads and builds everything. Run it in a window: a headless run has no texture or mesh upload.
/// MS2_ENTRY_SHOT=file.png: a picture of the largest group, still, after each pass (file.first.png, file.back.png).
/// MS2_ENTRY_LOOPS=n: then n more comes and goes of the group of five, and the engine objects and memory they leave.
/// Quits with 0 when every player of every pass was shown with its gear, none is left at the end and the loops leak nothing.
/// </summary>
public partial class RemoteEntryCostCheck : Node3D
{
    static readonly int[] Groups = { 1, 5, 15, 30 };
    /// <summary>The rules of the entry instead of its cost (res://tests/remote_entry.tscn, <see cref="Rules"/>).</summary>
    [Export] public bool Watch;
    /// <summary>What a standing crowd costs per frame instead of its entry (res://tests/pose_cost_players.tscn, <see cref="Crowds"/>).</summary>
    [Export] public bool Crowd;
    const int Self = 1, Settle = 90;
    /// <summary>A frame over this is listed with what it did.</summary>
    const double LongMs = 25;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    PackSet packs;
    RemoteLayer layer;
    int nextId = 100;
    readonly Dictionary<int, List<int>> pools = new();
    readonly Dictionary<int, int> used = new();
    readonly List<int> rides = new(), pets = new();

    /// <summary>The worn slots and the item id prefixes their models come from.</summary>
    static readonly (EquipSlot Slot, int[] Prefixes)[] Slots =
    {
        (EquipSlot.HR, new[] { 102 }), (EquipSlot.FA, new[] { 103 }), (EquipSlot.CP, new[] { 113 }), (EquipSlot.CL, new[] { 114 }),
        (EquipSlot.PA, new[] { 115 }), (EquipSlot.GL, new[] { 116 }), (EquipSlot.SH, new[] { 117 }), (EquipSlot.MT, new[] { 118 }),
        (EquipSlot.RH, new[] { 130, 150, 151, 152, 153 }),
    };

    public override void _Ready() => _ = Guarded();

    async System.Threading.Tasks.Task Guarded()
    {
        try { SetUp(); if (Watch) await Rules(); else if (Crowd) await Crowds(); else await Run(); }
        catch (Exception ex) { fails.Add($"run: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); }
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        string what = Watch ? "remote entry" : "remote entry cost";
        GD.Print(fails.Count == 0 ? $"{what}: ALL OK" : $"{what}: {fails.Count} failed");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void SetUp()
    {
        packs = PackSet.Shared(Settings.DataDir);
        var ground = new StaticBody3D { CollisionLayer = 1 };
        var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(20000, 100, 20000) }, Position = new Vector3(0, -50, 0) };
        FieldBuilder.TagGround(shape, "stone");
        ground.AddChild(shape);
        AddChild(ground);
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 30, 0) });
        var cam = new Camera3D { Position = new Vector3(750, 900, 1500), Far = 20000, Fov = 26, Compositor = Ms2Bloom.GammaOut() };
        AddChild(cam);
        cam.LookAt(new Vector3(750, 60, -300));
        cam.Current = true;
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        layer = new RemoteLayer(field, mb, Self) { ItemExists = _ => true };
        layer.Tracker.Entered(Self);
        layer.Numbered = (_, _, _) => { };
        layer.OwnPosition = () => V3.Zero;
        // as in a live session: an npc's model is read on the workers
        var npcLayer = (NpcLayer)typeof(RemoteLayer).GetField("npcs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(layer);
        npcLayer.BodiesOnWorkers = () => true;
        foreach (int id in Enumerable.Range(0, 400).Select(i => 50600001 + i).Concat(Enumerable.Range(0, 200).Select(i => 50500001 + i)))
        {
            try { if (Movement.RideData.Load(packs, id) != null) rides.Add(id); } catch (Exception) { }
            if (rides.Count == 6) break;
        }
        var npcs = new NpcTable(packs);
        for (int id = 61000001; id < 61000200 && pets.Count < 8; id++) if (npcs.Find(id) != null) pets.Add(id);
    }

    /// <summary>The items of a prefix with a model for a gender, by id.</summary>
    List<int> Pool(int prefix, int gender)
    {
        int key = prefix * 2 + gender;
        if (pools.TryGetValue(key, out var l)) return l;
        string entry = $"itemmodel/{prefix}.xml";
        var doc = packs.Exists("Xml", entry) ? PackXml.Parse(packs.Read("Xml", entry)) : PerFileTable.ItemModels(packs, prefix);
        l = new List<int>();
        foreach (var e in doc?.Descendants("ItemModel") ?? Enumerable.Empty<XElement>())
            if (int.TryParse((string)e.Attribute("id"), out int id)
                && e.Descendants("asset").Any(a => AssetGender.Matches((string)a.Attribute("gender"), gender) && ((string)a.Attribute("name") ?? "").EndsWith(".nif", StringComparison.Ordinal)))
                l.Add(id);
        l.Sort();
        return pools[key] = l;
    }

    /// <summary>A player's gear: per slot the next item of its pool; a third of a group wears the gear of the one before it
    /// (a crowd shares some looks).</summary>
    List<EquipItem> Gear(int id, int gender, List<EquipItem> same)
    {
        var worn = new List<EquipItem>();
        if (same != null)
        {
            foreach (var e in same) worn.Add(new EquipItem { Id = e.Id, Slot = e.Slot, Uid = id * 100L + worn.Count, Rarity = 1, Color = e.Color, Appearance = e.Appearance });
            return worn;
        }
        foreach (var (slot, prefixes) in Slots)
        {
            int prefix = prefixes[id % prefixes.Length];
            var pool = Pool(prefix, gender);
            if (pool.Count == 0) continue;
            int key = prefix * 2 + gender, n = used.GetValueOrDefault(key);
            used[key] = n + 1;
            byte c = (byte)(id * 37);
            var dye = new EquipColor(new Rgba(c, 120, 200, 255), new Rgba(200, c, 90, 255), new Rgba(90, 90, c, 255), 1, 0);
            worn.Add(new EquipItem { Id = pool[(int)((long)n * 7919 % pool.Count)], Slot = slot, Uid = id * 100L + worn.Count, Rarity = 1, Color = dye });
        }
        return worn;
    }

    sealed record Pc(FieldAddUser User, FieldAddPet Pet);

    List<Pc> Group(int n)
    {
        var l = new List<Pc>();
        List<EquipItem> last = null;
        for (int i = 0; i < n; i++)
        {
            int id = nextId++, gender = i / 3 % 2;
            var at = new V3(i % 10 * 150, i / 10 * 250, 0);
            var u = new FieldAddUser
            {
                ObjectId = id, Position = at, Title = 0, Skin = new SkinColor(new Rgba(190, 215, 250, 255), new Rgba(150, 180, 230, 255)),
                User = new UserBlock { Name = "Player" + id, CharacterId = 100000 + id, Gender = (byte)gender, Job = 10, JobCode = 10, Level = 50, GuildName = i % 2 == 0 ? "Guild" + i % 4 : "", Motto = "", Picture = "" },
            };
            for (int k = 0; k < 3; k++) u.Stats[k] = (1000, 100, 100, 100, 100);
            u.Equips.AddRange(last = Gear(id, gender, i % 3 == 2 ? last : null));
            if (i % 5 == 4 && rides.Count > 0) u.Ride = new RideOnAction(0, rides[i / 5 % rides.Count], id + 100000, false, 0, 0, 0, 0);
            FieldAddPet pet = null;
            if (i % 3 == 1 && pets.Count > 0) pet = new FieldAddPet(id + 200000, pets[i / 3 % pets.Count], pets[i / 3 % pets.Count], at + new V3(60, 0, 0), V3.Zero, 1f, id) { Name = "Pet" + id };
            l.Add(new Pc(u, pet));
        }
        return l;
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    void Send(Pc p)
    {
        layer.Tracker.AddUser(new UserAddedEvent(0, p.User, false));
        if (p.Pet != null) layer.Tracker.Events.Enqueue(new NpcAddedEvent(0, p.Pet.AsNpc()) { Pet = p.Pet });
    }

    async System.Threading.Tasks.Task Leave(List<Pc> group, bool print, string name)
    {
        await Pass(name, group, () =>
        {
            foreach (var p in group)
            {
                layer.Tracker.Events.Enqueue(new UserRemovedEvent(0, p.User.ObjectId));
                if (p.Pet != null) layer.Tracker.Events.Enqueue(new NpcRemovedEvent(0, p.Pet.ObjectId, false) { Pet = true });
            }
        }, print, false);
    }

    [System.Runtime.InteropServices.DllImport("libc")]
    static extern int getrusage(int who, long[] usage);

    /// <summary>The calling thread's page faults that read the disk and its waits (a lock, a worker, the disk) so far (Linux only).</summary>
    static (long DiskFaults, long Waits) ThreadWaits()
    {
        var u = new long[18];      // two times of two fields, then the counters: 5 is the major faults, 12 the voluntary switches
        return OperatingSystem.IsLinux() && getrusage(1 /* this thread */, u) == 0 ? (u[4 + 5], u[4 + 12]) : (0, 0);
    }

    /// <summary>Runs a pass: the events, then the frames until all are taken and <see cref="Settle"/> more (the baked swaps).</summary>
    async System.Threading.Tasks.Task Pass(string name, List<Pc> group, Action send, bool print, bool shown)
    {
        await Frame();
        var ticks = new long[SpawnCost.Parts]; var bytes = new long[SpawnCost.Parts]; var calls = new long[SpawnCost.Parts];
        int late0 = RemoteLayer.GearHoldTimeouts;
        double cpu = 0, worst = 0, wall = 0, worstWall = 0, swap0 = RemoteBakes.SwapMs; int frames = 0, shownAt = -1, firstAt = -1;
        var order = new List<int>();
        var longFrames = new List<string>();
        RemoteLayer.DressedAtOnce = 0;
        var clock = Stopwatch.StartNew();
        double shownMs = 0;
        var pause0 = GC.GetTotalPauseDuration();
        long made0 = GC.GetTotalAllocatedBytes(); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        var waits0 = ThreadWaits();
        SpawnCost.Reset(); SpawnCost.On = true;
        send();   // the packets: the adds start their preps as they are read
        for (int tail = 0; tail < Settle && frames < 1500; frames++)
        {
            if (frames > 0) { SpawnCost.Reset(); SpawnCost.On = true; }
            long from = Stopwatch.GetTimestamp();
            var pauseAt = GC.GetTotalPauseDuration();
            await Frame();
            double whole = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
            if (shownAt < 0) { wall += whole; worstWall = Math.Max(worstWall, whole); }
            SpawnCost.On = false;
            double ms = 0;
            for (int p = 0; p < SpawnCost.Parts; p++) { ticks[p] += SpawnCost.Ticks[p]; bytes[p] += SpawnCost.Bytes[p]; calls[p] += SpawnCost.Calls[p]; ms += SpawnCost.Ticks[p] * 1000.0 / Stopwatch.Frequency; }
            cpu += SpawnCost.CpuMs;
            worst = Math.Max(worst, ms);
            if (print && shownAt < 0 && whole > LongMs) longFrames.Add(string.Create(CultureInfo.InvariantCulture, $"frame {frames} {whole:0} ms (parts {ms:0}, cpu {SpawnCost.CpuMs:0}, collector {(GC.GetTotalPauseDuration() - pauseAt).TotalMilliseconds:0}): {SpawnCost.Longest(2)}"));
            int here = 0;
            foreach (var p in group) if (layer.HasUser(p.User.ObjectId)) { here++; if (shown && !order.Contains(p.User.ObjectId)) order.Add(p.User.ObjectId); }
            if (here > 0 && firstAt < 0) firstAt = frames;
            bool all = shown ? here == group.Count : here == 0;
            if (all && layer.Tracker.Events.IsEmpty && layer.HeldUsers == 0) { if (shownAt < 0) { shownAt = frames; shownMs = clock.Elapsed.TotalMilliseconds; } tail++; }
        }
        var pause = GC.GetTotalPauseDuration() - pause0;
        var waits = ThreadWaits();
        Check(shownAt >= 0, $"{name}: not all {group.Count} players {(shown ? "shown" : "gone")}");
        if (!print) return;
        var ci = CultureInfo.InvariantCulture;
        double sum = ticks.Sum() * 1000.0 / Stopwatch.Frequency;
        var parts = Enumerable.Range(0, SpawnCost.Parts).Where(p => calls[p] > 0).OrderByDescending(p => ticks[p])
            .Select(p => string.Create(ci, $"{(SpawnCost.Part)p} {ticks[p] * 1000.0 / Stopwatch.Frequency:0.00}ms/{bytes[p] / 1024.0:0}K/{calls[p]}"));
        GD.Print(string.Create(ci, $"entry cost [{group.Count} {name}] sum {sum:0.00} ms (cpu {cpu:0.00}), {bytes.Sum() / 1024.0:0} KB, worst frame {worst:0.00} ms, whole frames until shown {wall:0} ms, longest {worstWall:0.0} ms, bake swaps {RemoteBakes.SwapMs - swap0:0.00} ms, {RemoteLayer.GearHoldTimeouts - late0} past the hold, gc pause {pause.TotalMilliseconds:0.0} ms ({GC.CollectionCount(0) - g0} gen 0, {GC.CollectionCount(1) - g1} gen 1, {GC.CollectionCount(2) - g2} gen 2, {(GC.GetTotalAllocatedBytes() - made0) / 1048576.0:0} MB made on all threads), {waits.DiskFaults - waits0.DiskFaults} disk faults, {waits.Waits - waits0.Waits} waits, most at once {RemoteLayer.DressedAtOnce}, first at frame {firstAt}, all at frame {shownAt} ({shownMs:0} ms): {string.Join(", ", parts)}"));
        foreach (var l in longFrames) GD.Print($"entry cost [{group.Count} {name}] {l}");
    }

    async System.Threading.Tasks.Task Shot(string file)
    {
        if (string.IsNullOrEmpty(file)) return;
        // still: every animation at its start, nothing stepping
        layer.ProcessMode = ProcessModeEnum.Disabled;
        foreach (var a in layer.FindChildren("*", "AnimationPlayer", true, false).Cast<AnimationPlayer>())
            if (a.CurrentAnimation != "") { a.Seek(0, true); a.Pause(); }
        for (int i = 0; i < 5; i++) await Frame();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var img = GetViewport().GetTexture().GetImage();
        img.SavePng(file);
        layer.ProcessMode = ProcessModeEnum.Inherit;
    }

    async System.Threading.Tasks.Task Run()
    {
        layer.PetAdded = _ => { };
        for (int i = 0; i < 30; i++) await Frame();
        string shot = System.Environment.GetEnvironmentVariable("MS2_ENTRY_SHOT");
        GD.Print($"entry cost: {rides.Count} mounts, {pets.Count} pets");
        // the bodies' action sequences and shaders, which the first player of a session pays: not a part of a crowd's cost
        var warm = Group(3);
        await Pass("warm up", warm, () => warm.ForEach(Send), true, true);
        await Leave(warm, false, "warm up gone");
        List<Pc> five = null;
        foreach (int n in Groups)
        {
            var g = Group(n);
            if (n == 5) five = g;
            await Pass("first", g, () => g.ForEach(Send), true, true);
            if (n == Groups[^1] && shot != null) await Shot(shot.Replace(".png", ".first.png"));
            await Leave(g, true, "gone");
            await Pass("back", g, () => g.ForEach(Send), true, true);
            if (n == Groups[^1] && shot != null) await Shot(shot.Replace(".png", ".back.png"));
            await Leave(g, false, "gone");
        }
        if (NativeMeshes.On) GD.Print($"entry cost: {NativeMeshes.MadeAhead} meshes made by the workers, {NativeMeshes.TakenAhead} of them taken");
        await FirstCasts();
        Check(layer.UserCount == 0, $"{layer.UserCount} players left");
        if (int.TryParse(System.Environment.GetEnvironmentVariable("MS2_ENTRY_LOOPS"), out int loops) && loops > 0) await Loops(five, loops);
    }

    /// <summary>The engine objects and memory after n comes and goes against those after the first ten.</summary>
    async System.Threading.Tasks.Task Loops(List<Pc> g, int loops)
    {
        double objects0 = 0, video0 = 0; long managed0 = 0;
        for (int i = 0; i <= loops; i++)
        {
            g.ForEach(Send);
            for (int f = 0; f < 200 && !(layer.Tracker.Events.IsEmpty && layer.HeldUsers == 0 && layer.UserCount == g.Count); f++) await Frame();
            for (int f = 0; f < i % 4 * 5; f++) await Frame();   // some leave before their swap, some after
            foreach (var p in g)
            {
                layer.Tracker.Events.Enqueue(new UserRemovedEvent(0, p.User.ObjectId));
                if (p.Pet != null) layer.Tracker.Events.Enqueue(new NpcRemovedEvent(0, p.Pet.ObjectId, false) { Pet = true });
            }
            for (int f = 0; f < 3; f++) await Frame();
            if (i != 10 && i != loops) continue;
            for (int f = 0; f < 60; f++) await Frame();
            for (int c = 0; c < 3; c++) { GC.Collect(); GC.WaitForPendingFinalizers(); await Frame(); }
            double objects = Performance.GetMonitor(Performance.Monitor.ObjectCount), video = Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed);
            long managed = GC.GetTotalMemory(true);
            if (i == 10) { objects0 = objects; video0 = video; managed0 = managed; }
            else
            {
                GD.Print(string.Create(CultureInfo.InvariantCulture, $"entry cost: comes and goes 10 -> {loops}: objects {objects0} -> {objects}, video {video0 / 1048576:0.0} -> {video / 1048576:0.0} MB, managed {managed0 / 1048576.0:0.0} -> {managed / 1048576.0:0.0} MB"));
                Check(objects - objects0 < 50, $"{objects - objects0} engine objects left by {loops - 10} comes and goes");
                Check(video - video0 < 2 * 1048576, $"{(video - video0) / 1048576:0.0} MB of video memory left by {loops - 10} comes and goes");
            }
        }
    }
}
