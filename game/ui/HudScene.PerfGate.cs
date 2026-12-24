using System.Text.Json.Nodes;
using Godot;
using Ms2Godot.Net;

namespace Ms2Godot.Ui;

/// <summary>
/// MS2_PERF_GATE=&lt;file.json&gt;: one session of the perf regression gate (tools/perfgate/run.sh). After the field is
/// loaded, on a fixed frame schedule (run with --fixed-fps, so every frame's delta is the same whatever its wall time):
/// <list type="bullet">
/// <item>the field load: wall time, bytes allocated (all threads), collections, engine object count and JIT-compiled
/// methods, from process start;</item>
/// <item>the field idle (no dialog open) and the HUD with three dialogs open: bytes (main thread and all threads) and
/// collections per frame, and the field effects' bytes per effect frame (<see cref="EffectInstance.Count"/>);</item>
/// <item>each of <see cref="GateDialogs"/>: the first open this session, then <see cref="GateRepeats"/> repeat opens; each
/// open's bytes, collections, JIT-compiled methods and time from just before its toggle to the end of the <see cref="GateOpenFrames"/>th
/// frame after it, the engine objects it added, and the objects still there 35 frames after its close, read once the
/// closed dialog's nodes are all freed (<see cref="SpreadFree"/>, up to its <see cref="SpreadFree.MaxFrames"/> frames after
/// the release): the gate holds its frame until then.</item>
/// </list>
/// MS2_PERF_GATE_CASE names the session ("install": the first after setup; "session": a later one; "gpu": the windowed
/// session run.sh runs on its own display). MS2_PERF_GATE_GPU=1 (the gpu session) adds each window's render rows
/// (<see cref="RenderProbe"/>: GPU and render CPU ms, draw calls, primitives, objects drawn, video memory) as its "gpu"
/// object, and each dialog's first open's, over its open frames <see cref="GateGpuOpenFrom"/> to 49. The file is written
/// and the scene quits at the end.
/// </summary>
public partial class HudScene
{
    static readonly string GatePath = TestHooks.Env(Hook.PERF_GATE) is { Length: > 0 } g ? g : null;
    static readonly string[] GateDialogs = { "inventory", "myinfo", "skill", "quest", "worldmap", "shop", "options" };
    const int GateGpuOpenFrom = 10;   // an open's GPU rows start here: the open's own frames and the measured time's 2-frame lag are past
    const int GateRepeats = 3, GateOpenFrames = 3, GateSettle = 300, GateIdle = 300, GateQuiet = 15, GatePer = 100 + GateRepeats * 100;

    /// <summary>
    /// The upper HUD's clock in a gate session: a fixed time, as offline it is the local time and its once-a-minute redraw
    /// would land in whichever window the wall clock reaches the minute in.
    /// </summary>
    static readonly DateTime GateClock = new(2026, 1, 1, 12, 0, 0);

    /// <summary>
    /// The HUD entity timers' and the NIF cache's clock in a gate session (null outside one), in ms: 0 while the field
    /// loads, then <see cref="GateLoadSkipMs"/> plus the gate's frames at its fixed 60 fps. The wall clock, or a count of
    /// every frame, would end a chat balloon's 5 s (and its close animation, which rebuilds its text every frame) in
    /// whichever window the load's length puts it; this one ends every timer started during the load at gate frame 0,
    /// in the settle, and every later one at the same gate frame each session.
    /// </summary>
    public static readonly Func<long> GateTickMs = GatePath == null ? null : () => gateClockMs;
    static long gateClockMs;
    const long GateLoadSkipMs = 10000;      // past the longest load-started timer: a chat balloon's ChatBalloonDuration (5 s)

    /// <summary>
    /// AS3 getTimer in a gate session: each movie's frame clock (<see cref="Ms2.Avm2.Runtime.TimerMs"/>, 1000/60 ms a frame
    /// at the gate's fixed rate), as getTimer read before it took real time. On real time a dialog's close tween (CLIK's
    /// tweens time themselves by getTimer) ends after ~100-390 ms of wall time, so it ended at a different frame each run:
    /// a quest open's dialog was freed anywhere from 3 to 34 frames after its close, and when the 35 frames to the
    /// kept-object read ran faster than the tween, the whole dialog was still there and counted as kept (408 objects, 1475
    /// for a shop open), its free then landing in the next open's window. On the frame clock every close ends on the same
    /// frame each run. Set before the scene makes its first movie; outside a gate session nothing changes.
    /// </summary>
    static void GateFrameClock()
    {
        if (GatePath != null) Ms2.Avm2.Flash.Player.TestClock = p => () => p.RT.TimerMs;
        if (GatePath != null) GateDumpInit();
    }

    int gateFrame = -1;
    int gateCloseHeld;                       // the frames the kept-object read waited for the release queue
    const int GateCloseHoldMax = 600;
    readonly JsonObject gateOut = new();
    readonly JsonArray gateOpens = new();
    GateMark gateOpen, gateIdle;
    string gateIdleName;
    readonly List<double> gateFrameMs = new();
    long gateLastTick;
    RenderProbe gateRender;

    /// <summary>The counters a measured window starts from.</summary>
    readonly record struct GateMark(long Main, long Total, int Gc0, int Gc1, int Gc2, double Objects, double Nodes, long Ticks,
        long FxBytes, long FxInstances, long FxTicks, long Jit, long JitTicks, long JitAll, long WrapGodot, long WrapOther, int AtlasMainReads, int AtlasMainUnnamed, int CacheParses)
    {
        public static GateMark Now() => new(GC.GetAllocatedBytesForCurrentThread(), GC.GetTotalAllocatedBytes(true),
            GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2),
            Performance.GetMonitor(Performance.Monitor.ObjectCount), Performance.GetMonitor(Performance.Monitor.ObjectNodeCount),
            System.Diagnostics.Stopwatch.GetTimestamp(), EffectInstance.CountBytes, EffectInstance.CountInstances, EffectInstance.CountTicks,
            System.Runtime.JitInfo.GetCompiledMethodCount(true), System.Runtime.JitInfo.GetCompilationTime(true).Ticks,
            System.Runtime.JitInfo.GetCompiledMethodCount(false), GateWrap(0), GateWrap(1), UiAssets.AtlasMainReads, UiAssets.AtlasMainUnnamed,
            Ms2.Formats.Cache.CacheStore.FirstUseBuilds);

        public static double Ms(long from, long to) => (to - from) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }

    /// <summary>The names of the tables parsed on first use since a mark (<see cref="Ms2.Formats.Cache.CacheStore.FirstUsePieces"/>), "" for none.</summary>
    static string FirstUseNames(GateMark from) =>
        Ms2.Formats.Cache.CacheStore.FirstUsePieces(from.CacheParses) is { Length: > 0 } p ? ": " + string.Join(", ", p) : "";

    static JsonObject GateDelta(GateMark a, GateMark b) => new()
    {
        ["main_bytes"] = b.Main - a.Main,
        // the atlases the main thread read itself (no reader had got to a named one, or none was named): a broken read-ahead shows here
        ["atlas_main_reads"] = b.AtlasMainReads - a.AtlasMainReads,
        ["atlas_main_unnamed"] = b.AtlasMainUnnamed - a.AtlasMainUnnamed,
        // the tables parsed and written on first use, on any thread: the setup step builds them all, so the gate allows none
        ["cache_parses"] = b.CacheParses - a.CacheParses,
        ["total_bytes"] = b.Total - a.Total,
        ["gc0"] = b.Gc0 - a.Gc0, ["gc1"] = b.Gc1 - a.Gc1, ["gc2"] = b.Gc2 - a.Gc2,
        ["objects"] = (long)(b.Objects - a.Objects),
        ["nodes"] = (long)(b.Nodes - a.Nodes),
        // methods the main thread compiled (the ones its frames waited for), and every thread's (tier-up included)
        ["jit_methods"] = b.Jit - a.Jit,
        ["jit_all_methods"] = b.JitAll - a.JitAll,
        ["jit_ms"] = Math.Round(TimeSpan.FromTicks(b.JitTicks - a.JitTicks).TotalMilliseconds, 3),
        ["ms"] = Math.Round(GateMark.Ms(a.Ticks, b.Ticks), 3),
        // wrappers the window left registered in the DisposablesTracker (Variant disposers, Godot.Collections, GodotObjects):
        // created and not yet finalized or disposed by its end; GateFinalized adds what the closing collection frees
        ["wrappers"] = b.WrapGodot + b.WrapOther - a.WrapGodot - a.WrapOther,
    };

    /// <summary>
    /// After a window's closing GateCollect: the wrappers it finalized (the tracker's entries lost since the window's end
    /// mark), by kind: GodotObjects, and the rest (Variant disposers, StringName, NodePath, Godot.Collections).
    /// Undisposed wrappers are exactly these: each one costs a finalizer run.
    /// </summary>
    static void GateFinalized(JsonObject o, GateMark end)
    {
        var after = GateMark.Now();
        o["finalized_godot"] = end.WrapGodot - after.WrapGodot;
        o["finalized_other"] = end.WrapOther - after.WrapOther;
    }

    /// <summary>The tracker's registered wrappers by type, for the window's per-type growth (a diagnostic, not checked).</summary>
    static Dictionary<Type, int> GateCensus()
    {
        var r = new Dictionary<Type, int>();
        if (gateTrackers[0] is System.Collections.Concurrent.ConcurrentDictionary<WeakReference<GodotObject>, byte> g)
            foreach (var kv in g) if (kv.Key.TryGetTarget(out var t)) r[t.GetType()] = r.GetValueOrDefault(t.GetType()) + 1;
        if (gateTrackers[1] is System.Collections.Concurrent.ConcurrentDictionary<WeakReference<IDisposable>, byte> d)
            foreach (var kv in d) if (kv.Key.TryGetTarget(out var t)) r[t.GetType()] = r.GetValueOrDefault(t.GetType()) + 1;
        return r;
    }

    static JsonObject GateGrowth(Dictionary<Type, int> a, Dictionary<Type, int> b)
    {
        var o = new JsonObject();
        foreach (var (ty, n) in b.Select(kv => (kv.Key, kv.Value - a.GetValueOrDefault(kv.Key))).Where(x => x.Item2 > 0).OrderByDescending(x => x.Item2).Take(12))
            o[ty.FullName] = n;
        return o;
    }

    long gateCloseTicks;
    int gateCloseFrames;
    double gateCloseMs;

    /// <summary>
    /// Each frame between a dialog's close and its kept-objects read until it is seen: the frame its nodes are gone in
    /// (fewer than half of what its open added left), and the wall ms since the close.
    /// </summary>
    void GateCloseWatch(int frame)
    {
        long openNodes = gateOpens[^1]["nodes"].GetValue<long>();
        if (Performance.GetMonitor(Performance.Monitor.ObjectNodeCount) - gateOpen.Nodes >= openNodes / 2.0) return;
        gateCloseFrames = frame;
        gateCloseMs = GateMark.Ms(gateCloseTicks, System.Diagnostics.Stopwatch.GetTimestamp());
    }

    static readonly System.Collections.ICollection[] gateTrackers = new System.Collections.ICollection[2];
    internal static long GateWrapTotal() => GateWrap(0) + GateWrap(1);
    static long GateWrap(int slot) => gateTrackers[slot]?.Count ?? 0;

    // what each native art took on its worker so far, in the session's log
    static void GateArts(string when)
    {
        foreach (var (movie, pictures, bytes, ms) in Native.NativeWindowArt.Work)
            GD.Print($"perf gate: {when}: native art {movie}: {pictures} pictures, {bytes / 1024} KB, {ms:0.0} ms on a worker");
    }

    void GateStep()
    {
        gateFrame++;
        if (gateFrame == GateSettle / 2) GateArts("settled");
        gateClockMs = GateLoadSkipMs + gateFrame * 1000L / 60;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (gateIdleName != null && gateLastTick != 0) gateFrameMs.Add(GateMark.Ms(gateLastTick, now));
        gateLastTick = now;
        if (gateIdleName != null && gateFrameMs.Count == 1) StallRecorder.Step = gateIdleName;   // from the window's first timed frame
        if (gateIdleName != null) gateRender?.Sample();
        if (gateRemoteChurn) GateRemotesTick();
        if (gateChurn) GateChurn();
        // a guide arrow at the open inventory (its dialog and movie root every frame): idle_3_open has the inventory open
        else if (gateIdleName == "idle_3_open" && FindGuideDialogOf(0x4e2d)?.Root == null) GD.PushError("perf gate: the open inventory does not answer the guide");
        if (gateFrame == 0)
        {
            EffectInstance.Count = true;
            var m = GateMark.Now();
            gateOut["case"] = TestHooks.Env(Hook.PERF_GATE_CASE) ?? "session";
            gateOut["field"] = new JsonObject
            {
                ["map"] = "02000001_tw_tria",   // the offline field hud.tscn loads without --field
                ["ms"] = Math.Round((DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds, 1),
                ["total_bytes"] = m.Total,
                ["gc0"] = m.Gc0, ["gc1"] = m.Gc1, ["gc2"] = m.Gc2,
                ["objects"] = (long)m.Objects,
                ["nodes"] = (long)m.Nodes,
                ["jit_methods"] = m.Jit,
                ["jit_all_methods"] = m.JitAll,
                ["jit_ms"] = Math.Round(TimeSpan.FromTicks(m.JitTicks).TotalMilliseconds, 3),
                ["window_arts"] = Native.NativeWindowArt.WindowsStarted,
            };
            GateArts("field load");
            // the inputs' fingerprint (run.sh's MS2_PERF_GATE_INPUTS): compare refuses a run whose inputs are not the baseline's
            gateOut["inputs"] = TestHooks.Env(Hook.PERF_GATE_INPUTS) is { Length: > 0 } inputs ? JsonNode.Parse(inputs) : null;
            if (TestHooks.Env(Hook.PERF_GATE_GPU) == "1")
            {
                gateRender = new RenderProbe(GetViewport(), true);
                gateOut["device"] = RenderProbe.Device();
                gateOut["window"] = $"{GetViewport().GetVisibleRect().Size.X}x{GetViewport().GetVisibleRect().Size.Y}";
            }
            // after the field's numbers: they stay the player's. Without it the tracker's growth lands in a window, so the
            // session fails rather than measure that (no result file: run.sh exits 2)
            if (!GatePregrowTrackers()) { GD.PushError("perf gate: the DisposablesTracker pre-grow failed"); GetTree().Quit(2); }
            // the field music's segment switches follow the audio clock (wall time), so they would land in whichever
            // window is running then: the gate holds the playing segment (FieldAudio.GateHoldMusic)
            FieldAudio.Instance?.GateHoldMusic();
            // MS2_PERF_GATE_TOUCH=1 (off by default, not for baselines): the on-screen touch controls are on in every window
            if (TestHooks.Env(Hook.PERF_GATE_TOUCH) == "1") Settings.TouchMode = Ms2.Formats.Options.TouchOptions.Mode.On;
            return;
        }
        // the NIF cache's sweep (its minute timer is off in a gate session): once, here in the settle, so its one-time
        // cost (the first pass compiles it) and what it frees land outside every window, whatever the branch adds before
        if (gateFrame == 1) NifCache.Sweep(NifCache.Clock());
        int t = gateFrame - GateSettle;
        if (t == -GateQuiet) GateCollect();
        if (t < 0) return;
        if (t == 0) { GateIdleStart("idle"); if (TestHooks.Env(Hook.PERF_GATE_ATTRIB) == "1") WrapperAttrib.Install(GetTree().Root); }
        if (t == 0) gateOut["touch"] = touchView is { Visible: true };
        if (t == GateIdle) GateIdleEnd();   // its collection is also the first open's (GateQuiet frames before it)
        t -= GateIdle + GateQuiet;
        if (t < 0) return;
        int i = t / GatePer, s = t % GatePer;
        if (i < GateDialogs.Length)
        {
            string d = GateDialogs[i];
            int k = s / 100, r = s % 100;   // k = 0: the first open; 1..GateRepeats: repeats; each 100 frames: open, close at 50
            // each open starts GateQuiet frames after a collection (the previous open's kept-objects one, or the idle's):
            // the engine objects that collection's finalizers queued are freed by then, outside the window
            if (r == 0) { GateDumpOpen(); gateOpen = GateMark.Now(); PerfToggle(d, true); }
            else if (r == GateOpenFrames)
            {
                var end = GateMark.Now();
                var o = GateDelta(gateOpen, end);
                GateDumpOpened(o, d);
                if (FirstUseNames(gateOpen) is { Length: > 0 } parsed) GD.Print($"perf gate: {d}: tables parsed on first use{parsed}");
                // the engine objects the open left alive: counted after a collection, so the wrappers a collection in
                // the window happened to finalize (or not) do not move the count
                GateCollect();
                GateFinalized(o, end);
                o["objects"] = (long)(Performance.GetMonitor(Performance.Monitor.ObjectCount) - gateOpen.Objects);
                o["nodes"] = (long)(Performance.GetMonitor(Performance.Monitor.ObjectNodeCount) - gateOpen.Nodes);
                o["dialog"] = d;
                o["kind"] = k == 0 ? "first" : "repeat";
                gateOpens.Add(o);
            }
            else if (gateRender != null && k == 0 && r >= GateGpuOpenFrom && r < 50)
            {
                if (r == GateGpuOpenFrom) gateRender.Reset();
                gateRender.Sample();
                if (r == 49) gateOpens[^1]["gpu"] = GateGpu();
            }
            if (r == 50) { PerfToggle(d, false); gateCloseTicks = System.Diagnostics.Stopwatch.GetTimestamp(); gateCloseFrames = -1; gateCloseMs = -1; gateCloseHeld = 0; }
            else if (r > 50 && r < 100 - GateQuiet) { if (gateCloseFrames < 0) GateCloseWatch(r - 50); }
            else if (r == 100 - GateQuiet)
            {
                // the closed dialog's nodes still in the release queue would count as kept: the gate stays on this frame
                // until they are freed (held_frames; the close window's wall time includes the wait)
                if (SpreadFree.Pending > 0 && gateCloseHeld < GateCloseHoldMax) { gateCloseHeld++; gateFrame--; return; }
                double closeWallMs = GateMark.Ms(gateCloseTicks, System.Diagnostics.Stopwatch.GetTimestamp());
                GateCollect();
                var o = (JsonObject)gateOpens[^1];
                o["kept_objects"] = (long)(Performance.GetMonitor(Performance.Monitor.ObjectCount) - gateOpen.Objects);
                // a diagnostic, not checked (an object, so PerfGate's metrics skip it): the frame (after the close) the
                // open's nodes were gone in (-1: still there at the kept read), the wall ms to it, the wall ms of the
                // frames up to the kept read, and the nodes still there at the read
                o["close"] = new JsonObject
                {
                    ["frames"] = gateCloseFrames,
                    ["wall_ms"] = Math.Round(gateCloseMs, 1),
                    ["window_wall_ms"] = Math.Round(closeWallMs, 1),
                    ["kept_nodes"] = (long)(Performance.GetMonitor(Performance.Monitor.ObjectNodeCount) - gateOpen.Nodes),
                    ["held_frames"] = gateCloseHeld,
                };
            }
            return;
        }
        t -= GateDialogs.Length * GatePer;
        if (t == 0) { ToggleInventory(); ToggleMyInfo(); ToggleSkillBook(); }
        else if (t == 100 - GateQuiet)
        {
            // the window's guide arrow lookups (GateStep) run once before it, so their first JIT is not counted as idle cost
            FindGuideDialogOf(0x4e2d);
            GateCollect();
        }
        else if (t == 100)
        {
            GateIdleStart("idle_3_open");
            // the window's own attrib numbers: Install resets them (the idle window before it, and each dialog open, added theirs)
            if (TestHooks.Env(Hook.PERF_GATE_ATTRIB) == "1") WrapperAttrib.Install(GetTree().Root);
        }
        else if (t == 100 + GateIdle) { GateIdleEnd(); CloseAllDialogs(); skillBook?.Close(); }
        // the live field: the per-frame HUD parts a connected field runs (damage numbers, npc HP bars, chat lines), standing
        // (idle_live) and then walking a fixed loop (move). Each window starts GateQuiet frames after a collection.
        else if (t == 100 + GateIdle + 30) GateCollect();
        else if (t == 100 + GateIdle + 30 + GateQuiet) GateLiveStart("idle_live", false);
        else if (t == 100 + GateIdle + 30 + GateQuiet + GateIdle) { GateLiveEnd(); GateIdleEnd(); }
        else if (t == 100 + GateIdle + 30 + GateQuiet + GateIdle + GateQuiet) GateLiveStart("move", true);
        else if (t == 100 + GateIdle + 30 + GateQuiet + GateIdle + GateQuiet + GateIdle) { GateLiveEnd(); GateIdleEnd(); }
        // the other players (HudScene.PerfGateRemotes.cs): their spawn, then the remotes window GateQuiet frames after a collection
        // once the spawn's own work is done (GateRemotesSettled)
        else if (t == GateRemotesAt) GateRemotesSpawn();
        else if (!gateSpawnDone && t >= GateRemotesAt + 10 && GateRemotesShown(t)) GateRemotesSpawnEnd(t);
        else if (gateSpawnDone && gateRemoteStartAt == null && t >= GateRemotesAt + GateRemoteSettle - GateQuiet && GateRemotesSettled(t)) { GateCollect(); gateRemoteStartAt = t + GateQuiet; }
        else if (t == gateRemoteStartAt) GateRemotesStart();
        else if (t == gateRemoteStartAt + GateIdle) GateRemotesEnd();
        else if (t == gateRemoteStartAt + GateIdle + 30 - GateQuiet) gateHoverAt = t + GateQuiet;
        // the item tooltips (HudScene.PerfGateHover.cs)
        if (gateSkillAt == null && gateHoverAt is { } hoverAt && t >= hoverAt - GateQuiet && GateHoverStep(t - hoverAt)) gateSkillAt = t + GateQuiet;
        // the skill window in use (HudScene.PerfGateSkill.cs)
        if (gateCharAt == null && gateSkillAt is { } skillAt && t >= skillAt && GateSkillStep(t - skillAt)) gateCharAt = t + GateQuiet;
        // the character window in use (HudScene.PerfGateCharacter.cs)
        if (gateBuffsAt == null && gateCharAt is { } charAt && t >= charAt && GateCharacterStep(t - charAt)) gateBuffsAt = t + GateQuiet;
        // the own buffs of a fight (HudScene.PerfGateBuffs.cs)
        if (gateTargetAt == null && gateBuffsAt is { } buffsAt && t >= buffsAt && GateBuffStep(t - buffsAt)) gateTargetAt = t + GateQuiet;
        // the target bar of a fight (HudScene.PerfGateTarget.cs)
        if (gateKillCastAt == null && gateTargetAt is { } targetAt && t >= targetAt && GateTargetStep(t - targetAt)) gateKillCastAt = t + GateQuiet;
        // the kill counter and the cast bar of a fight (HudScene.PerfGateKillCast.cs), the last window: those before it keep their numbers
        if (gateKillCastAt is { } killCastAt && t >= killCastAt && GateKillCastStep(t - killCastAt))
        {
            GateDumpFinish();
            gateOut["opens"] = gateOpens;
            System.IO.File.WriteAllText(GatePath, gateOut.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            GD.Print($"perf gate: {GatePath}");
            GetTree().Quit(0);
        }
    }

    /// <summary>
    /// GodotSharp's DisposablesTracker holds every wrapper in a ConcurrentDictionary, whose growth rebuilds every entry
    /// (some 3 MB at the field's ~60000 wrappers). The count crosses the growth point once a session, in whichever of
    /// the first few opens it reaches it. The gate grows both tables up front, past twice their count (they never
    /// shrink), so that one-time engine cost lands outside every measured window.
    /// </summary>
    static bool GatePregrowTrackers()
    {
        var t = typeof(GodotObject).Assembly.GetType("Godot.DisposablesTracker");
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        bool Grow<T>(string name, int slot) where T : class
        {
            if (t?.GetProperty(name, F)?.GetValue(null) is not System.Collections.Concurrent.ConcurrentDictionary<WeakReference<T>, byte> d)
            {
                GD.PushError($"perf gate: no DisposablesTracker.{name}");
                return false;
            }
            var keys = new WeakReference<T>[d.Count + 1024];
            for (int i = 0; i < keys.Length; i++) d.TryAdd(keys[i] = new WeakReference<T>(null), 0);
            foreach (var k in keys) d.TryRemove(k, out _);
            gateTrackers[slot] = d;
            return true;
        }
        return Grow<GodotObject>("GodotObjectInstances", 0) & Grow<IDisposable>("OtherInstances", 1);
    }

    void GateIdleStart(string name)
    {
        gateIdleName = name;
        StallRecorder.Step = "start " + name;   // the start frame (census, forced collections) is the harness's, not the window's
        gateCensus = GateCensus();   // before the mark: its allocation is not the window's
        GateDumpStart();
        gateIdle = GateMark.Now();
        gateFrameMs.Clear();
        gateRender?.Reset();
        // the window's first frame is timed from here: the census and the full collections its start ran (GateLiveStart,
        // GateRemotesStart) are the harness's, and were that frame's worst time in every window (idle 13-20 ms, the live,
        // move and remotes windows 300-1000 ms)
        gateLastTick = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    /// <summary>The window's render rows (the gpu session): times (names ending in ms, recorded only) and counts, the
    /// counts at the window's worst frame and the memory at its end.</summary>
    JsonObject GateGpu() => new()
    {
        ["frames"] = gateRender.Frames,
        ["gpu_avg_ms"] = Math.Round(gateRender.GpuAvg, 3), ["gpu_max_ms"] = Math.Round(gateRender.GpuMax, 3),
        ["render_cpu_avg_ms"] = Math.Round(gateRender.CpuAvg, 3), ["render_cpu_max_ms"] = Math.Round(gateRender.CpuMax, 3),
        ["draw_calls"] = gateRender.DrawsMax, ["primitives"] = gateRender.PrimsMax, ["objects_drawn"] = gateRender.ObjsMax,
        ["video_mem_mb"] = Math.Round(RenderProbe.VideoMem / 1048576.0, 1),
        ["texture_mem_mb"] = Math.Round(RenderProbe.TextureMem / 1048576.0, 1),
        ["buffer_mem_mb"] = Math.Round(RenderProbe.BufferMem / 1048576.0, 1),
    };

    Dictionary<Type, int> gateCensus;
    bool gateChurn, gateMove, gateTurn;
    int gateChurnFrame;
    Player gatePlayer;
    World.NpcPresence gatePresence;
    List<World.FieldNpcs.Placed> gateNear;
    static readonly string[] GateChat = { "Welcome to the field.", "Anyone up for a dungeon run?", "Selling gemstones, whisper me.", "Party at the plaza in five minutes!" };

    /// <summary>
    /// A window with the live field's per-frame parts on: a chat line every 30 frames from a fixed list, a damage number and an
    /// HP bar change on one of the 4 nearest npcs every 20, a hit on the own PC every 45 (the name tags are always on), and
    /// every frame a guide arrow's lookups of the closed inventory (by id and by name). With
    /// <paramref name="move"/> the player also walks a fixed loop (a second a side, scripted input: with --fixed-fps the
    /// path is the same every run). MS2_PERF_GATE_TURN=1 (off by default, not for baselines) also turns the camera once round
    /// the player in it, so the objects in front of the camera fade out and back all the time.
    /// </summary>
    void GateLiveStart(string name, bool move)
    {
        GateCollect();   // what the closed dialogs and the quiet frames left (their nodes free a frame late) is not the window's
        gatePlayer ??= FindPlayer(this);
        gatePresence ??= GetTree().Root.FindChild("NpcPresence", true, false) as World.NpcPresence;
        if (gatePresence != null && gatePlayer != null)
        {
            gateNear = gatePresence.Npcs.OrderBy(n => n.Root.GlobalPosition.DistanceTo(gatePlayer.GlobalPosition)).Take(4).ToList();
            foreach (var n in gateNear) gatePresence.Stance(n, true, 1000, 1000);
        }
        gateNear ??= new();
        gateMove = move;
        gateTurn = move && TestHooks.Env(Hook.PERF_GATE_TURN) == "1";
        gateChurnFrame = 0;
        if (move && gatePlayer != null) gatePlayer.ScriptDriven = true;
        GateCollect();   // the setup's own wrappers (FindPlayer, FindChild, the sort, Stance) are not the window's
        GateIdleStart(name);
        gateChurn = true;
        if (TestHooks.Env(Hook.PERF_GATE_ATTRIB) == "1") WrapperAttrib.Install(GetTree().Root);
    }

    void GateLiveEnd()
    {
        gateChurn = false;
        if (gatePlayer != null) { gatePlayer.Input2 = Vector2.Zero; gatePlayer.ScriptDriven = false; }
    }

    void GateChurn()
    {
        int f = gateChurnFrame++;
        if (gateMove && gatePlayer != null && f % 6 == 0)
        {
            var g = gatePlayer.GlobalPosition;
            gatePath.Add(new System.Numerics.Vector3(g.X, -g.Z, g.Y));
        }
        if (gateMove && gatePlayer != null)
            gatePlayer.Input2 = (f / 60 % 4) switch { 0 => new Vector2(0, 1), 1 => new Vector2(1, 0), 2 => new Vector2(0, -1), _ => new Vector2(-1, 0) };
        if (gateTurn) Field.Active?.TurnCamera(Mathf.Tau / 300);
        if (f % 30 == 0) ChatLog.AddSystemLine(GateChat[f / 30 % GateChat.Length], Ms2.Ui.Hud.TalkKind.SystemNotice);
        if (f % 20 == 5 && gateNear.Count > 0 && gatePresence != null)
        {
            var n = gateNear[f / 20 % gateNear.Count];
            gatePresence.Damaged(n, true);
            gatePresence.Stat(n, 1000 - f % 900, 1000);
            damageText.OnNpc(n, 100 + f, 0);
        }
        if (f % 45 == 10) damageText.OnPlayer(50 + f, 0);
        // a guide arrow at the inventory left up after its close (a live guide event's dialog arrow, which asks its
        // dialog every frame until the event lets it go): the window runs after the inventory's opens and closes
        if (FindGuideDialogOf(0x4e2d) != null || FindGuideDialog("InventoryDialog") != null) GD.PushError("perf gate: the closed inventory answers the guide");
    }

    /// <summary>
    /// A full collection with the finalizers run: every measured window starts from no garbage (so its collections are
    /// its own allocation's, not the ones before it), and the object counts are of live objects.
    /// </summary>
    static void GateCollect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    void GateIdleEnd()
    {
        StallRecorder.Step = "";   // the closing census and collection are the harness's
        var m = GateMark.Now();
        var dumpTo = GateDumpMark();
        var o = GateDelta(gateIdle, m);
        if (TestHooks.Env(Hook.PERF_GATE_ATTRIB) == "1")
        {
            o["attrib"] = WrapperAttrib.Result();
            o["attrib_us"] = WrapperAttrib.ResultUs();
            o["attrib_bytes"] = WrapperAttrib.ResultBytes();
            o["attrib_markers"] = WrapperAttrib.ResultMarkers();
        }
        o["wrapper_types"] = GateGrowth(gateCensus, GateCensus());   // after the mark; the collection below follows
        GateCollect();
        GateFinalized(o, m);
        o["objects"] = (long)(Performance.GetMonitor(Performance.Monitor.ObjectCount) - gateIdle.Objects);
        o["nodes"] = (long)(Performance.GetMonitor(Performance.Monitor.ObjectNodeCount) - gateIdle.Nodes);
        GateDumpEnd(o, gateIdleName, dumpTo);
        o["frames"] = GateIdle;
        long fxInst = m.FxInstances - gateIdle.FxInstances;
        o["fx_effect_frames"] = fxInst;
        o["fx_bytes"] = m.FxBytes - gateIdle.FxBytes;
        o["fx_us_per_effect"] = fxInst == 0 ? 0 : Math.Round(GateMark.Ms(gateIdle.FxTicks, m.FxTicks) * 1000 / fxInst, 3);
        gateFrameMs.Sort();
        o["frame_ms_median"] = gateFrameMs.Count == 0 ? 0 : Math.Round(gateFrameMs[gateFrameMs.Count / 2], 3);
        o["frame_ms_worst"] = gateFrameMs.Count == 0 ? 0 : Math.Round(gateFrameMs[^1], 3);
        // nearest rank: of 300 frames, the 4th worst
        o["frame_ms_p99"] = gateFrameMs.Count == 0 ? 0 : Math.Round(gateFrameMs[(int)Math.Ceiling(gateFrameMs.Count * 0.99) - 1], 3);
        if (gateRender != null) o["gpu"] = GateGpu();
        gateOut[gateIdleName] = o;
        gateIdleName = null;
    }
}
