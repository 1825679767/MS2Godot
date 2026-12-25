using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// What the npcs animation routes cost side by side (res://tests/pose_cost.tscn, in a window: a headless run draws nothing):
/// for each crowd (MS2_POSE_COUNTS, default 30,100,300 mobs of 20 models; b1 and b10 are 1 and 10 of the Black Bean boss) and
/// each route (MS2_POSE_ROUTES, default skeleton,baked) a fresh layer with every npc in view of a camera and a sun with
/// shadows, each playing its idle and, every 90 frames on its own offset, an attack. Prints <see cref="ThreadCost"/> over
/// MS2_POSE_SECONDS (default 4), the draw calls and the memory over the empty scene. Then the first use of a model: 20
/// models added one by one, each until its body is on its final route: the main thread and worker CPU time over the
/// standing frames cost, the longest frame, and the time until then. MS2_POSE_STORE=folder: the bake files are kept there
/// instead of the per-install folder (with MS2_POSE_COUNTS=none a new folder shows the first use without a bake file, a
/// second run with it the first use with one).
/// Route native: the engine's own evaluation of the kf keys (<see cref="NativePoses"/>), in an engine that has the module.
/// The first use runs twice: the first round of a process also pays for the compiling of the code it runs.
/// Quits with 0 when every crowd was drawn on its route.
/// </summary>
public partial class PoseCostCheck : Node3D
{
    const int BlackBean = 23000101, Models = 20;
    readonly List<string> fails = new();
    PackSet packs;
    NpcTable table;
    readonly List<int> mobs = new();
    NpcLayer layer;
    OffscreenAnimation gate;
    // the scene is drawn into a viewport of the measured size, the window stays small: showing a window costs what the display costs
    SubViewport screen;
    Node3D stage;
    Rid view;
    int[] playing = Array.Empty<int>();
    readonly Dictionary<int, string> attack = new();
    int tick;
    Vector3 middle;

    public override void _Ready() => _ = Guarded();

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "pose cost: ALL OK" : $"pose cost: {fails.Count} failed");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static string Env(string name, string or) => System.Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : or;
    /// <summary>The next frame, drawn without being shown: a virtual display's present spins on the render thread and would count as its work.</summary>
    async Task Frame()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        RenderingServer.ForceSync();
        RenderingServer.ForceDraw(false, GetProcessDeltaTime());
    }

    async Task Run()
    {
        AddChild(screen = new SubViewport { Size = new Vector2I(1920, 1080), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always });
        view = screen.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(view, true);
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        ThreadCost.FindRenderThread();
        RenderingServer.RenderLoopEnabled = false;
        packs = PackSet.Shared(Settings.DataDir);
        if (Env("MS2_POSE_STORE", "") is { Length: > 0 } dir) { System.IO.Directory.CreateDirectory(dir); NpcBakes.StoreDir = dir; }
        table = new NpcTable(packs);
        screen.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 30, 0), ShadowEnabled = true, DirectionalShadowMaxDistance = 12000 });
        var cam = new Camera3D { Far = 20000, Fov = 40, Compositor = Ms2Bloom.GammaOut() };
        screen.AddChild(cam);
        cam.Position = new Vector3(0, 2600, 3600);
        cam.LookAt(Vector3.Zero);
        cam.Current = true;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int id = 21000001; id < 21000900 && mobs.Count < Models; id++)
            if (table.Find(id) is { Kfm: { Length: > 0 } kfm } && seen.Add(kfm)) mobs.Add(id);
        GD.Print($"pose cost: {mobs.Count} mob models");
        double seconds = double.Parse(Env("MS2_POSE_SECONDS", "4"), CultureInfo.InvariantCulture);
        var routes = Env("MS2_POSE_ROUTES", "skeleton,baked").Split(',', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < 120; i++) await Frame();
        foreach (var count in Env("MS2_POSE_COUNTS", "30,100,300,b1,b10").Split(',', StringSplitOptions.RemoveEmptyEntries).Where(c => c != "none"))
            foreach (var route in routes) await Crowd(route, count, seconds);
        if (Env("MS2_POSE_FIRST", "1") == "1")
            for (int round = 1; round <= 2; round++)
                foreach (var route in routes) await First(route, round);
    }

    void Begin(string route, bool blocking)
    {
        Settings.BakedNpcAnimation = route == "baked";
        Settings.NativeNpcPoses = route is "native" or "engine";
        if (route == "engine") { if (!NativeMeshes.Use(true)) fails.Add("this engine has no MS2NifServer"); }
        else if (NativeMeshes.On) NativeMeshes.Use(false);
        NpcBakes.Blocking = blocking;
        screen.AddChild(stage = new Node3D { Name = "Stage" });
        gate = new OffscreenAnimation();
        var g = gate;
        layer = new NpcLayer(packs, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs), table, stage) { GateOf = () => g, Rand = new Random(1) };
        stage.AddChild(gate);
        attack.Clear();
        tick = 0;
    }

    async Task Finish()
    {
        playing = Array.Empty<int>();
        layer.DropBakes();
        layer = null;
        stage.QueueFree();
        for (int i = 0; i < 3; i++) { await Frame(); GC.Collect(); GC.WaitForPendingFinalizers(); }
        for (int i = 0; i < 10; i++) await Frame();
    }

    void Add(int id, int npc, Vector3 at)
    {
        layer.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = id, NpcId = npc, Position = new System.Numerics.Vector3(at.X, -at.Z, at.Y) }));
        string found = null;
        layer.SequenceId(id, n => { if (found == null && n.StartsWith("Attack_", StringComparison.OrdinalIgnoreCase)) found = n; return found != null; });
        attack[id] = found;
    }

    public override void _Process(double delta)
    {
        if (layer == null) return;
        tick++;
        for (int i = 0; i < playing.Length; i++)
            if ((tick + i * 7) % 90 == 0 && attack.GetValueOrDefault(playing[i]) is { } a) layer.PlaySequence(playing[i], a);
        layer.Process((float)delta);
    }

    async Task Crowd(string route, string what, double seconds)
    {
        bool boss = what[0] == 'b';
        int n = int.Parse(boss ? what[1..] : what, CultureInfo.InvariantCulture);
        string empty = ThreadCost.Memory();
        Begin(route, true);
        int across = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(n * 1.6))), down = (n + across - 1) / across;
        float step = boss ? 900 : Math.Min(260f, 3600f / across);
        for (int i = 0; i < n; i++)
            Add(100 + i, boss ? BlackBean : mobs[i % mobs.Count], new Vector3((i % across - (across - 1) * 0.5f) * step, 0, (i / across - (down - 1) * 0.5f) * step));
        playing = Enumerable.Range(100, n).ToArray();
        for (int i = 0; i < 150; i++) await Frame();
        int on = playing.Count(id => layer.RootOf(id)?.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().Any(s => BakedPlayer.Of(s) != null) == true);
        var c = new ThreadCost();
        c.Begin();
        double draws = 0, prims = 0;
        // for a picture the same number of frames on each route (with --fixed-fps: the same moment of every clip)
        bool counted = Env("MS2_POSE_SHOT", "") != "";
        for (int frame = 0; counted ? frame < seconds * 60 : c.Elapsed < seconds; frame++)
        {
            await Frame();
            c.Frame(view);
            draws += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
            prims += Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
        }
        c.End();
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"pose cost [{what} {route}] {c}, {draws / c.Frames:F0} draws, {prims / c.Frames / 1000:F0}k primitives, {on} of {n} on the bake"));
        GD.Print($"pose cost [{what} {route}] memory: {ThreadCost.Memory()} (empty scene: {empty})");
        if (Settings.NativeNpcPoses && NativePoses.Stats() is { Length: 6 } st)
            GD.Print(string.Create(CultureInfo.InvariantCulture, $"pose cost [{what} {route}] {st[0]:F0} of {st[1]:F0} bodies posed, {st[2] / 1000:F3} ms on the pose tasks, texture {st[4]:F0}x{st[5]:F0}, {st[3] / 1048576:F2} MB"));
        if (Env("MS2_POSE_SHOT", "") is { Length: > 0 } shot)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var img = screen.GetTexture().GetImage();
            img.SavePng($"{shot}-{what}-{route}.png");
        }
        if (route == "skeleton" ? on != 0 : on == 0) fails.Add($"{what} {route}: {on} of {n} npcs on the bake");
        await Finish();
    }

    async Task First(string route, int round)
    {
        Begin(route, false);
        double main = 0, other = 0, worst = 0, until = 0, longest = 0;
        int done = 0;
        var idle = new ThreadCost();
        for (int k = 0; k < mobs.Count; k++)
        {
            // what the scene costs with the npcs already there, the frames after a settled model
            idle.Begin();
            for (int i = 0; i < 40; i++) { await Frame(); idle.Frame(view); }
            idle.End();
            var c = new ThreadCost();
            c.Begin();
            long t0 = Stopwatch.GetTimestamp();
            Add(1000 + k, mobs[k], new Vector3((k % 5 - 2) * 300, 0, (k / 5 - 2) * 300));
            double settled = 0;
            for (int i = 0; i < 600; i++)
            {
                await Frame();
                c.Frame(view);
                if (settled == 0 && layer.PendingBakes == 0) settled = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                if (settled > 0 && i >= 20) break;
            }
            c.End();
            main += c.MainTotal - idle.MainMs * c.Frames;
            other += c.OtherTotal - idle.OtherMs * c.Frames;
            worst += c.WorstWall; longest = Math.Max(longest, c.WorstWall);
            until += settled;
            done++;
        }
        playing = Enumerable.Range(1000, done).ToArray();
        GD.Print(string.Create(CultureInfo.InvariantCulture,
            $"pose cost [first use {route}, round {round}] {done} models, each: main {main / done:F2} ms, workers {other / done:F2} ms, longest frame {worst / done:F2} (worst {longest:F2}) ms, on its route after {until / done:F0} ms"));
        await Finish();
    }
}
