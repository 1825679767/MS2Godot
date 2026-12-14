using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/instanced_particles.tscn) of the beams over 02000331's footprints (GitHub issue #134). The
/// footprints (bg/common/eff_light_footprint.nif, particle systems PCloud01-08) are static UseInstancing trigger meshes. Every
/// copy in their instancing draws the instancing source's particle systems, and the source is updated while the field's
/// trigger keeps switching footprints (FieldBuilder.InstancedParticleBatches, world/FieldInstancedParticles). It builds the
/// field's draws, triggers and particles as Field's load does, then switches a footprint every 0.1 s as the field's trigger
/// does, with the camera on the footprints. It checks:
/// <list type="bullet">
/// <item>the footprints make one or more instancings of two or more copies;</item>
/// <item>beams are drawn, once at each shown footprint (a multiple of the copies drawn);</item>
/// <item>a hidden footprint leaves its instancing;</item>
/// <item>with no switch the source is not stepped;</item>
/// <item>with the camera turned away, switches do not step it either.</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// <para>
/// Perf mode, in a window (draw counts are 0 headless): MS2_IPC_PERF=&lt;field id&gt;:&lt;model name part&gt; (for example
/// 2200001:soulbead) builds that field and switches its trigger meshes of that model. It runs three windows of 300 frames
/// after a warm-up: "on" (camera on them, a switch every 0.1 s), "away" (camera turned away, the same switches) and "quiet"
/// (camera on them, no switch). Each window prints the median and 99th-percentile process ms, the mean draws and
/// primitives, main-thread bytes per frame, and the instancings' steps and step µs per frame. MS2_IPC_OFF=1 builds the
/// field without the instancings (every static particle entity not run, as before them), the baseline the "on" run is
/// compared with. MS2_IPC_SHOT=&lt;png path&gt; saves the view at the end of the "on" window, with the camera
/// MS2_IPC_SHOT_DIST units from the copies' centre (default as the perf windows).
/// </para>
/// </summary>
public partial class InstancedParticlesCheck : Node
{
    const int Window = 300, Warmup = 60;
    static readonly string Perf = System.Environment.GetEnvironmentVariable("MS2_IPC_PERF") ?? "";
    static readonly bool Off = System.Environment.GetEnvironmentVariable("MS2_IPC_OFF") == "1";
    static readonly string Shot = System.Environment.GetEnvironmentVariable("MS2_IPC_SHOT") ?? "";
    static readonly int FieldId = Perf.Length > 0 ? int.Parse(Perf.Split(':')[0]) : 2000331;
    static readonly string Model = Perf.Length > 0 ? Perf.Split(':')[1] : "eff_light_footprint";
    readonly Dictionary<int, (byte[] show, byte[] hide)> packets = new();
    readonly List<FieldInstancedParticles> perfBatches = new();
    readonly float[] frameMs = new float[Window];
    float shotDist;
    long bytesAt, ticksAt, drawsSum, primsSum; int stepsAt;

    FieldTriggers triggers;
    Camera3D cam;
    Node3D particlesRoot;
    readonly List<int> ids = new();
    readonly List<FieldEntity> prints = new();
    readonly List<string> fails = new();
    readonly Random rng = new(331);
    Dictionary<FieldEntity, (FieldInstancedParticles batch, int copy)> copies;
    Vector3 centre;
    float spread;
    double clock, nextSwitch;
    int hiddenId = -1, phase, phaseFrames, switches;
    int stepsAtQuiet, stepsAtAway, drawnPeak, drawnCopies, multipleOk;
    bool done;

    public override void _Ready()
    {
        try { Build(); }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    void Build()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var fd = FieldData.FindById(packs, FieldId) ?? throw new InvalidOperationException($"no field {FieldId}");
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { InstancingGrid = fd.InstancingGrid };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        triggers = new FieldTriggers(map.Entities, fb.TriggerMeshDraws, fb.TriggerColliders, fb.TriggerFadeDraws);
        AddChild(triggers.Fader);
        // as Field's load: the instanced particles, bound to the triggers, then the dynamic models' particles
        copies = new Dictionary<FieldEntity, (FieldInstancedParticles batch, int copy)>();
        particlesRoot = new Node3D { Name = "Particles" };
        AddChild(particlesRoot);
        var batches = fb.InstancedParticleBatches();
        if (Off) batches.Clear();
        particlesRoot.AddChild(FieldEffects.BuildInstancedParticles(builder, batches, copies));
        triggers.BindInstancedParticles(copies);
        particlesRoot.AddChild(FieldEffects.BuildParticles(builder, fb.ParticleEntities, fb.StaticParticleModelsNotIn(copies)));
        var assets = AssetIndex.For(packs);
        foreach (var e in map.Entities)
            if (TriggerObjects.KindOf(e.HasMixin) == TriggerObjectKind.Mesh && Ms2.Ui.FieldCollision.NifLlid(e) is { } llid
                && assets.Resolve(llid).entry?.Contains(Model, StringComparison.OrdinalIgnoreCase) == true)
            {
                ids.Add((int)e.Number("TriggerObjectID"));
                prints.Add(e);
            }
        if (prints.Count < 2) { fails.Add($"{prints.Count} footprint trigger meshes on {fd.XBlock}"); return; }
        var lo = FieldBuilder.ToGodotPoint(prints[0].Position); var hi = lo;
        foreach (var e in prints) { var p = FieldBuilder.ToGodotPoint(e.Position); lo = lo.Min(p); hi = hi.Max(p); }
        centre = (lo + hi) * 0.5f;
        spread = (hi - lo).Length();
        spread = Math.Max(spread, 600f);
        if (float.TryParse(System.Environment.GetEnvironmentVariable("MS2_IPC_SHOT_DIST"), System.Globalization.CultureInfo.InvariantCulture, out var dist)) shotDist = dist;
        foreach (int id in ids) packets[id] = (Packet(id, true), Packet(id, false));
        cam = new Camera3D { Far = 10000f };
        AddChild(cam);
        Look(true);
        cam.MakeCurrent();
    }

    // the camera above the footprints, looking down at them, or away from them, outside their bound
    void Look(bool at)
    {
        if (at && shotDist > 0) { cam.LookAtFromPosition(centre + new Vector3(0, shotDist * 0.45f, shotDist * 0.9f), centre, Vector3.Up); return; }
        if (at) { cam.LookAtFromPosition(centre + new Vector3(0, spread * 0.5f, spread * 0.5f), centre, Vector3.Up); return; }
        var eye = centre + new Vector3(0, 10, spread + 50);
        cam.LookAtFromPosition(eye, eye + new Vector3(0, 0, 100), Vector3.Up);
    }

    IEnumerable<FieldInstancedParticles> Batches() =>
        particlesRoot.FindChildren("*", "", true, false).OfType<FieldInstancedParticles>();

    // every particle quad drawn by an effect under the particle roots (the generic count, so the check runs the same with
    // or without the instancings)
    int DrawnQuads()
    {
        int n = 0;
        foreach (var node in particlesRoot.FindChildren("*", nameof(MultiMeshInstance3D), true, false))
            if (node is MultiMeshInstance3D { Visible: true, Multimesh: { } mm } mmi && mmi.IsVisibleInTree())
                n += mm.VisibleInstanceCount >= 0 ? Math.Min(mm.VisibleInstanceCount, mm.InstanceCount) : mm.InstanceCount;
        return n;
    }

    static byte[] Packet(int id, bool show)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(TriggerObjects.Update);
        w.Write(id); w.Write(show); w.Write((byte)0); w.Write(0); w.Write((short)0); w.Write(1f);
        return ms.ToArray();
    }

    void Switch()
    {
        // the field's trigger: one random footprint hidden, the one before shown again
        if (hiddenId >= 0) triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(packets[hiddenId].show));
        hiddenId = ids[rng.Next(ids.Count)];
        triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(packets[hiddenId].hide));
        switches++;
    }

    public override void _Process(double delta)
    {
        if (done) return;
        if (triggers == null || fails.Count > 0) { Done(); return; }
        try { if (Perf.Length > 0) PerfStep(delta); else Step(delta); }
        catch (Exception e) { fails.Add(e.ToString()); Done(); }
    }

    void Step(double delta)
    {
        clock += delta;
        phaseFrames++;
        var batches = Batches().ToList();
        switch (phase)
        {
            case 0:   // switching, camera on the footprints, 2 s
                if (clock >= nextSwitch) { Switch(); nextSwitch = clock + 0.1; }
                int quads = DrawnQuads();
                var fp = batches.Where(b => b.Effect != null).ToList();
                int copiesNow = fp.Sum(b => b.Drawn);
                if (quads > drawnPeak) { drawnPeak = quads; drawnCopies = copiesNow; }
                if (fp.Count == 1 && quads > 0 && copiesNow > 0 && quads % copiesNow == 0) multipleOk++;
                if (clock >= 2) NextPhase();
                break;
            case 1:   // no switch: after the step the last switch makes (and a fade's end), 10 frames not stepped
                if (phaseFrames == 5) stepsAtQuiet = batches.Sum(b => b.Steps);
                if (phaseFrames >= 15)
                {
                    int steps = batches.Sum(b => b.Steps);
                    if (steps != stepsAtQuiet) fails.Add($"quiet: stepped {steps - stepsAtQuiet} times with no switch");
                    Look(false);
                    NextPhase();
                    stepsAtAway = steps;
                }
                break;
            case 2:   // switching with the camera turned away, 10 frames: not stepped
                Switch();
                if (phaseFrames >= 10)
                {
                    int steps = batches.Sum(b => b.Steps);
                    if (steps != stepsAtAway) fails.Add($"camera away: stepped {steps - stepsAtAway} times");
                    Look(true);
                    NextPhase();
                    stepsAtAway = steps;
                }
                break;
            case 3:   // camera back: the pending switches step it
                if (phaseFrames >= 3)
                {
                    int steps = batches.Sum(b => b.Steps);
                    if (steps <= stepsAtAway) fails.Add("camera back: the switched instancing was not stepped");
                    Report(batches);
                    Done();
                }
                break;
        }
    }

    void NextPhase() { phase++; phaseFrames = 0; }

    // perf mode: warm-up (switching, camera on), then the "on", "away" and "quiet" windows
    void PerfStep(double delta)
    {
        clock += delta;
        if (phase == 0 && phaseFrames == 0)
            perfBatches.AddRange(particlesRoot.FindChildren("*", "", true, false).OfType<FieldInstancedParticles>());
        bool switching = phase <= 1;
        if (switching && clock >= nextSwitch) { Switch(); nextSwitch = clock + 0.1; }
        int f = phaseFrames - (phase == 0 ? Warmup : 0);
        phaseFrames++;
        if (f < 0) return;
        if (f == 0) WindowStart(phase == 0 ? "on" : phase == 1 ? "away" : "quiet");
        else if (f <= Window)
        {
            frameMs[f - 1] = (float)(Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000);
            drawsSum += (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
            primsSum += (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame);
        }
        if (f < Window) return;
        WindowEnd(phase == 0 ? "on" : phase == 1 ? "away" : "quiet");
        if (phase == 0 && Shot.Length > 0) GetViewport().GetTexture().GetImage().SavePng(Shot);
        phase++; phaseFrames = 0;
        if (phase == 1) Look(false);
        else if (phase == 2) Look(true);
        else Done();
    }

    void WindowStart(string name)
    {
        drawsSum = primsSum = 0;
        stepsAt = 0; ticksAt = 0;
        foreach (var b in perfBatches) { stepsAt += b.Steps; ticksAt += b.StepTicks; }
        bytesAt = GC.GetAllocatedBytesForCurrentThread();
    }

    void WindowEnd(string name)
    {
        long bytes = GC.GetAllocatedBytesForCurrentThread() - bytesAt;
        int steps = -stepsAt; long ticks = -ticksAt;
        foreach (var b in perfBatches) { steps += b.Steps; ticks += b.StepTicks; }
        var ms = (float[])frameMs.Clone();
        Array.Sort(ms);
        GD.Print($"instanced particles perf {FieldId} {Model} {(Off ? "off" : "on")}: {name}: process ms median {ms[Window / 2]:0.000} p99 {ms[Window - 4]:0.000}; " +
                 $"draws {drawsSum / (double)Window:0.0}, primitives {primsSum / (double)Window:0}; {bytes / (double)Window:0} B/frame main; " +
                 $"{perfBatches.Count} instancings ({string.Join(",", perfBatches.Select(b => b.Drawn))} copies), {steps} steps, " +
                 $"{ticks * 1e6 / System.Diagnostics.Stopwatch.Frequency / Window:0.0} µs/frame stepping ({(steps > 0 ? ticks * 1e6 / System.Diagnostics.Stopwatch.Frequency / steps : 0):0.0} µs/step); {switches} switches");
    }

    void Report(List<FieldInstancedParticles> batches)
    {
        int hiddenNow = ids.Count(id => triggers.MeshShown(id) == false);
        int drawnNow = batches.Sum(b => b.Drawn);
        if (batches.Count == 0) fails.Add("no instancing runs the footprints' particle systems");
        if (drawnPeak == 0) fails.Add($"no beams drawn at the footprints after {switches} switches");
        if (multipleOk == 0) fails.Add("the drawn quads were never one set per shown footprint");
        // the copies drawn: the instancing's members shown now (a footprint alone in its batch draws as its entity)
        int shownMembers = Enumerable.Range(0, prints.Count).Count(i => copies.ContainsKey(prints[i]) && triggers.MeshShown(ids[i]) != false);
        if (drawnNow != shownMembers) fails.Add($"{drawnNow} copies drawn, {shownMembers} instanced footprints shown");
        GD.Print($"instanced particles check: {prints.Count} footprints, {batches.Count} instancings ({string.Join(",", batches.Select(b => b.Drawn))} copies drawn, " +
                 $"{batches.Sum(b => b.Steps)} steps), {switches} switches, {hiddenNow} hidden now; peak {drawnPeak} quads at {drawnCopies} copies; " +
                 $"{multipleOk} frames one set per copy; {copies.Count} copies; footprint spread {spread:0.#}");
    }

    void Done()
    {
        if (done) return;
        done = true;
        GD.Print($"instanced particles check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
