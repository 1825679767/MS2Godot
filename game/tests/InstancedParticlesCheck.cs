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
/// <item>with the camera turned away, switches do not step it either;</item>
/// <item>each system drawn at the copies is keyed, as one draw for every copy, on its bound at the first copy merged with it at
/// each later copy (NiBound::Merge), and its written offset gives that key;</item>
/// <item>every quad drawn at the copies is inside the bound the instancing is culled on (the copies' origins grown by the
/// systems' reach);</item>
/// <item>with the camera moved until the copies' origins are outside its view by half the beams' measured reach (their
/// particles still in it), a hide steps the instancing and the hidden copy is dropped;</item>
/// <item>with every copy hidden, nothing is drawn and no system keeps a copies key or writes an offset;</item>
/// <item>every culling box written at the copies changes the system's box (a step that leaves it as it was writes none).</item>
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
/// MS2_IPC_SHOT_DIST units from the copies' centre (default as the perf windows), or from footprint n with MS2_IPC_SHOT_AT=n, or from an exact camera with MS2_IPC_CAM=&lt;eye x,y,z,forward x,y,z,up x,y,z,fov&gt; (Godot
/// axes, for example a client frame's view), and with MS2_IPC_ORDER=early|late the copies' particle systems drawn first or last, or =bound the same paused frame shot
/// in the shared key's order, first, last, split per copy (each copy's systems as draws of their own on their own keys; the
/// alpha-sorted multimesh planes so; both, the client's form) and the key's again (ForceOrder). Before the shot the switching stops, the
/// footprint last hidden is shown again and the fades are left to end, so every switched mesh is shown in both modes.
/// </para>
/// </summary>
public partial class InstancedParticlesCheck : Node
{
    const int Window = 300, Warmup = 60;
    const double SettleSeconds = 3;   // longer than the switches' fades
    static readonly string Perf = System.Environment.GetEnvironmentVariable("MS2_IPC_PERF") ?? "";
    static readonly bool Off = System.Environment.GetEnvironmentVariable("MS2_IPC_OFF") == "1";
    static readonly string Shot = System.Environment.GetEnvironmentVariable("MS2_IPC_SHOT") ?? "";
    static readonly int[] Orders = System.Environment.GetEnvironmentVariable("MS2_IPC_ORDER") switch
    {
        "early" => new[] { -1 }, "late" => new[] { 1 }, "bound" => new[] { 0, -1, 1, PerCopySystems, PerCopyPlanes, PerCopy, 0 }, _ => new[] { 0 },
    };
    // ForceOrder: each copy's systems and planes as draws of their own, each on its own key; or the systems only, or the
    // planes only, the others drawn as now (one draw each, on the shared key)
    const int PerCopy = 2, PerCopySystems = 3, PerCopyPlanes = 4;
    int orderAt, orderFrames;
    int OrderFrames => Orders.Length > 1 ? 10 + Measured : 3;
    const int Measured = 120;
    double renderCpu, renderGpu, frameSum; long draws;
    readonly List<(GeometryInstance3D source, List<MultiMeshInstance3D> parts)> split = new();
    readonly Dictionary<MultiMeshInstance3D, Material> overrides = new();
    static readonly int FieldId = Perf.Length > 0 ? int.Parse(Perf.Split(':')[0]) : 2000331;
    static readonly string Model = Perf.Length > 0 ? Perf.Split(':')[1] : "eff_light_footprint";
    readonly Dictionary<int, (byte[] show, byte[] hide)> packets = new();
    readonly List<FieldInstancedParticles> perfBatches = new();
    readonly float[] frameMs = new float[Window];
    float shotDist;
    Vector3 shotAt;
    long bytesAt, ticksAt, drawsSum, primsSum; int stepsAt;

    FieldTriggers triggers;
    Camera3D cam;
    Node3D particlesRoot;
    List<AlphaSort.Entry> alphaEntries; Node3D fieldWorld;
    readonly List<int> ids = new();
    readonly List<FieldEntity> prints = new();
    readonly List<string> fails = new();
    readonly Random rng = new(331);
    Dictionary<FieldEntity, (FieldInstancedParticles batch, int copy)> copies;
    Vector3 centre;
    float spread;
    double clock, nextSwitch, settleUntil = -1;
    int hiddenId = -1, phase, phaseFrames, switches;
    int stepsAtQuiet, stepsAtAway, drawnPeak, drawnCopies, multipleOk, copyKeys;
    int stepsAtEdge, drawnAtEdge, edgeHidden = -1;
    float edgeReach; double edgeAt;
    long boxWrites0 = -1, boxChanges; int boxSteps0;
    readonly Dictionary<MultiMeshInstance3D, Aabb> lastBoxes = new();
    readonly List<(MultiMeshInstance3D node, float offset)> offsets = new();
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
        alphaEntries = fb.AlphaEntries; fieldWorld = fb.World;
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
        shotAt = int.TryParse(System.Environment.GetEnvironmentVariable("MS2_IPC_SHOT_AT"), out var at) && at >= 0 && at < prints.Count
            ? FieldBuilder.ToGodotPoint(prints[at].Position) : centre;
        foreach (int id in ids) packets[id] = (Packet(id, true), Packet(id, false));
        cam = new Camera3D { Far = 10000f };
        AddChild(cam);
        Look(true);
        cam.MakeCurrent();
    }

    // the camera above the footprints, looking down at them, or away from them, outside their bound
    void Look(bool at)
    {
        if (at && System.Environment.GetEnvironmentVariable("MS2_IPC_CAM") is { Length: > 0 } cs)
        {
            var v = Array.ConvertAll(cs.Split(','), x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture));
            var from = new Vector3(v[0], v[1], v[2]);
            cam.Fov = v[9];
            cam.LookAtFromPosition(from, from + new Vector3(v[3], v[4], v[5]), new Vector3(v[6], v[7], v[8]));
            return;
        }
        if (at && shotDist > 0) { cam.LookAtFromPosition(shotAt + new Vector3(0, shotDist * 0.45f, shotDist * 0.9f), shotAt, Vector3.Up); return; }
        if (at) { cam.LookAtFromPosition(centre + new Vector3(0, spread * 0.5f, spread * 0.5f), centre, Vector3.Up); return; }
        // past every instancing's culling bound (its copies' origins grown by the systems' reach)
        var eye = centre + new Vector3(0, 10, spread + 50 + Batches().Select(b => b.BoundRadius).DefaultIfEmpty(0).Max());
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
        TrackBoxes(batches);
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
                    CheckCopyKeys(batches);
                    Report(batches);
                    edgeReach = CheckReach(batches);
                    if (fails.Count > 0) { Done(); return; }
                    EdgeLook(batches.First(b => b.Effect != null), edgeReach);
                    NextPhase();
                    edgeAt = clock;
                }
                break;
            case 4:   // camera at the edge: the fades end (SettleSeconds), then one footprint is hidden
            {
                var b = batches.First(x => x.Effect != null);
                if (edgeHidden < 0 && clock - edgeAt >= SettleSeconds)
                {
                    stepsAtEdge = b.Steps; drawnAtEdge = b.Drawn;
                    edgeHidden = ids.First(id => id != hiddenId && triggers.MeshShown(id) == true && copies.ContainsKey(prints[ids.IndexOf(id)]));
                    triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(packets[edgeHidden].hide));
                    phaseFrames = 0;
                }
                else if (edgeHidden >= 0 && phaseFrames >= 3)
                {
                    if (b.Steps <= stepsAtEdge)
                        fails.Add($"edge: a hide with the copies' origins {edgeReach * 0.5f:0.#} past the view and their beams in it did not step the instancing");
                    if (b.Drawn != drawnAtEdge - 1) fails.Add($"edge: {b.Drawn} copies drawn after a hide, {drawnAtEdge} before");
                    GD.Print($"instanced particles check: edge: origins' sphere r {b.OriginsRadius:0.#} out of view by {EdgeDistance(b):0.#}, " +
                             $"beams' measured reach {edgeReach:0.#}, culling bound r {b.BoundRadius:0.#}; steps {stepsAtEdge} -> {b.Steps}, drawn {drawnAtEdge} -> {b.Drawn}");
                    Look(true);
                    foreach (int id in ids)
                        if (triggers.MeshShown(id) != false) triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(packets[id].hide));
                    NextPhase();
                }
                break;
            }
            case 5:   // every footprint hidden: nothing drawn, no copies key, no offset written for the systems
                if (phaseFrames == 3)
                {
                    var b = batches.First(x => x.Effect != null);
                    if (b.Drawn != 0) fails.Add($"all hidden: {b.Drawn} copies drawn");
                    offsets.Clear();
                    foreach (var (node, _, _, _) in b.Effect.QuadSystems()) offsets.Add((node, node.SortingOffset));
                }
                else if (phaseFrames == 4)
                {
                    // a camera move: a system still keyed would take a new offset
                    var b = batches.First(x => x.Effect != null);
                    cam.GlobalPosition += new Vector3(spread * 0.1f, spread * 0.05f, 0);
                    EffectInstance.AlphaKeys();
                    var parts = new List<(GeometryInstance3D node, Vector3 c, float r, List<(Vector3 c, float r)> copies)>();
                    b.Effect.CopyKeyParts(parts);
                    if (parts.Count > 0) fails.Add($"all hidden: {parts.Count} systems still keyed at the copies");
                    var keyed = new List<(GeometryInstance3D node, Vector3 c, float r, Vector3 sortAt, string kind, float[] bound)>();
                    b.Effect.KeyedDraws(keyed);
                    if (keyed.Count(k => k.node is MultiMeshInstance3D) > 0) fails.Add($"all hidden: {keyed.Count(k => k.node is MultiMeshInstance3D)} systems still keyed");
                    foreach (var (node, before) in offsets)
                        if (node.SortingOffset != before) fails.Add($"all hidden: {node.Name} offset written ({before} -> {node.SortingOffset})");
                    int hiddenQuads = 0;
                    foreach (var (node, _, _, _) in b.Effect.QuadSystems())
                        if (node.Multimesh is { } mm) hiddenQuads += mm.VisibleInstanceCount >= 0 ? Math.Min(mm.VisibleInstanceCount, mm.InstanceCount) : mm.InstanceCount;
                    if (hiddenQuads != 0) fails.Add($"all hidden: {hiddenQuads} quads drawn");
                    GD.Print($"instanced particles check: all hidden: {b.Drawn} copies, {hiddenQuads} quads, {parts.Count} copies keys, {offsets.Count} systems' offsets kept");
                    long boxWrites = EffectInstance.CopyBoxWrites - boxWrites0;
                    if (boxWrites != boxChanges) fails.Add($"{boxWrites} culling box writes at the copies, {boxChanges} changed a box");
                    GD.Print($"instanced particles check: culling boxes: {boxWrites} writes, {boxChanges} changes, {batches.Sum(x => x.Steps) - boxSteps0} steps");
                    Done();
                }
                break;
        }
    }

    // each system's culling box at the copies as last seen: a write that changes none is a write the step did not need
    void TrackBoxes(List<FieldInstancedParticles> batches)
    {
        if (boxWrites0 < 0) { boxWrites0 = EffectInstance.CopyBoxWrites; boxSteps0 = batches.Sum(x => x.Steps); }
        foreach (var b in batches)
        {
            if (b.Effect == null) continue;
            foreach (var (node, _, _, _) in b.Effect.QuadSystems())
            {
                if (node.Multimesh is not { } mm) continue;
                var box = mm.CustomAabb;
                if (lastBoxes.TryGetValue(node, out var was) && was != box) boxChanges++;
                lastBoxes[node] = box;
            }
        }
    }

    // every quad drawn at the copies (its mesh's box at its instance transform) against the instancing's culling bound, and
    // each quad corner's distance from the nearest copy's origin (the beams' measured reach) against the bound's reach
    float CheckReach(List<FieldInstancedParticles> batches)
    {
        float measured = 0;
        foreach (var b in batches)
        {
            if (b.Effect == null) continue;
            var origins = copies.Where(kv => kv.Value.batch == b).Select(kv => FieldBuilder.ToGodotPoint(kv.Key.Position)).ToArray();
            var c = b.BoundCentre;
            float far = 0, near = 0;
            foreach (var (node, _, _, _) in b.Effect.QuadSystems())
            {
                if (node.Multimesh is not { Mesh: { } mesh } mm) continue;
                int n = mm.VisibleInstanceCount >= 0 ? Math.Min(mm.VisibleInstanceCount, mm.InstanceCount) : mm.InstanceCount;
                // the instance transforms from the buffer (12 floats of rows, then colour and custom data: 20 a quad)
                var box = mesh.GetAabb(); var g = node.GlobalTransform; var buf = mm.Buffer;
                for (int i = 0; i < n && i * 20 + 11 < buf.Length; i++)
                {
                    int q = i * 20;
                    var t = g * new Transform3D(new Vector3(buf[q], buf[q + 4], buf[q + 8]), new Vector3(buf[q + 1], buf[q + 5], buf[q + 9]),
                                                new Vector3(buf[q + 2], buf[q + 6], buf[q + 10]), new Vector3(buf[q + 3], buf[q + 7], buf[q + 11]));
                    for (int k = 0; k < 8; k++)
                    {
                        var p = t * box.GetEndpoint(k);
                        far = MathF.Max(far, (p - c).Length());
                        float d = float.MaxValue;
                        foreach (var o in origins) d = MathF.Min(d, (p - o).LengthSquared());
                        near = MathF.Max(near, MathF.Sqrt(d));
                    }
                }
            }
            float boundReach = b.BoundRadius - b.OriginsRadius;
            if (far > b.BoundRadius * (1 + 1e-4f))
                fails.Add($"{b.Name}: a quad {far:0.#} from the copies' centre, culling bound radius {b.BoundRadius:0.#}");
            if (near > boundReach * (1 + 1e-4f))
                fails.Add($"{b.Name}: a quad {near:0.#} from its copy's origin, culling bound reach {boundReach:0.#}");
            GD.Print($"instanced particles check: reach: quads up to {near:0.#} from a copy's origin, bound reach {boundReach:0.#}; " +
                     $"farthest quad {far:0.#} from the centre, bound radius {b.BoundRadius:0.#}");
            measured = MathF.Max(measured, near);
        }
        return measured;
    }

    // the camera as Look(true), moved along its right axis until the copies' origins (their bounding sphere) are outside its
    // left plane by half the beams' reach past them: the copies' particles can be in view, their origins are not
    void EdgeLook(FieldInstancedParticles b, float reach)
    {
        Look(true);
        if (reach <= 1f) { fails.Add($"edge: beams' measured reach {reach:0.##}"); return; }
        var right = cam.GlobalBasis.X.Normalized();
        for (int it = 0; it < 2; it++)
        {
            var (n, d) = LeftPlane(b.BoundCentre);
            float target = -(b.OriginsRadius + reach * 0.5f);
            cam.GlobalPosition += right * ((d - target) / n.Dot(right));
        }
    }

    // how far the copies' origins' sphere is outside the camera's left plane
    float EdgeDistance(FieldInstancedParticles b) => -LeftPlane(b.BoundCentre).d - b.OriginsRadius;

    (Vector3 n, float d) LeftPlane(Vector3 c)
    {
        var m = cam.GetCameraProjection() * new Projection(cam.GlobalTransform.AffineInverse());
        var p = new Vector4(m.X.W, m.Y.W, m.Z.W, m.W.W) + new Vector4(m.X.X, m.Y.X, m.Z.X, m.W.X);
        var n = new Vector3(p.X, p.Y, p.Z); float l = n.Length();
        return (n / l, (n.Dot(c) + p.W) / l);
    }

    void NextPhase() { phase++; phaseFrames = 0; }

    // perf mode: warm-up (switching, camera on), then the "on", "away" and "quiet" windows
    void PerfStep(double delta)
    {
        clock += delta;
        if (settleUntil >= 0)
        {   // shot: no switch while the last fades end, so an off and an on run are shot in the same trigger state
            if (clock < settleUntil) return;
            if (Orders.Length > 1) { GetTree().Paused = true; ProcessMode = ProcessModeEnum.Always; }   // every shot of the same frame
            if (orderFrames < OrderFrames)
            {   // drawn in that order before the shot; with more than one order, its render cost measured over the last frames
                if (orderFrames == 0)
                {
                    if (orderAt == 0) PerCopyOrder();
                    ForceOrder(Orders[orderAt]);
                    if (Orders.Length > 1) RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
                    renderCpu = renderGpu = frameSum = 0; draws = 0;
                }
                else if (Orders.Length > 1 && orderFrames >= OrderFrames - Measured)
                {
                    var vp = GetViewport().GetViewportRid();
                    renderCpu += RenderingServer.ViewportGetMeasuredRenderTimeCpu(vp);
                    renderGpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(vp);
                    frameSum += delta * 1000;
                    draws += (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
                }
                orderFrames++;
                return;
            }
            if (Orders.Length > 1)
                GD.Print($"instanced particles order cost: {OrderName(Orders[orderAt])}: {draws / Measured} draw calls, render {renderCpu / Measured:0.000} ms cpu " +
                         $"{renderGpu / Measured:0.000} ms gpu, frame {frameSum / Measured:0.00} ms (mean of {Measured} frames)");
            GetViewport().GetTexture().GetImage().SavePng(Orders.Length > 1 ? Shot.Replace(".png", $"-{orderAt}{OrderName(Orders[orderAt])}.png") : Shot);
            orderFrames = 0;
            if (++orderAt < Orders.Length) return;
            ForceOrder(0); GetTree().Paused = false;
            settleUntil = -1; phase = 1; phaseFrames = 0; Look(false);
            return;
        }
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
        if (phase == 0 && Shot.Length > 0)
        {   // the switched footprint shown again: every trigger mesh shown, as in the load state, then settled (above)
            if (hiddenId >= 0) triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(packets[hiddenId].show));
            hiddenId = -1;
            settleUntil = clock + SettleSeconds;
            return;
        }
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

    // the copies' keys: the merged bound, restated here from NiBound::Update and NiBound::Merge (NiBound_Win32.cpp:26-67), and
    // the offset the frame's key update writes for it
    void CheckCopyKeys(List<FieldInstancedParticles> batches)
    {
        EffectInstance.AlphaKeys();
        var x = cam.GlobalTransform; var eye = x.Origin; var fwd = -x.Basis.Z.Normalized();
        var parts = new List<(GeometryInstance3D node, Vector3 c, float r, List<(Vector3 c, float r)> copies)>();
        foreach (var b in batches) b.Effect?.CopyKeyParts(parts);
        if (parts.Count == 0) { fails.Add("no keyed system drawn at the copies"); return; }
        foreach (var (node, c, r, each) in parts)
        {
            Vector3 mc = each[0].c; float mr = each[0].r;
            for (int i = 1; i < each.Count; i++)
            {
                var (bc, br) = each[i];
                if (br == 0) continue;
                var d = mc - bc; float l2 = d.Dot(d), dr = br - mr;
                if (dr * dr >= l2) { if (dr >= 0) { mc = bc; mr = br; } continue; }
                float l = MathF.Sqrt(l2);
                if (l > 1e-6f) mc = bc + (l - dr) / (2 * l) * d;
                mr = 0.5f * (br + l + mr);
            }
            float tol = 1e-3f * Math.Max(1f, mr);
            if (c.DistanceTo(mc) > tol || Math.Abs(r - mr) > tol)
                fails.Add($"{node.Name}: copies key bound {c} r {r:0.###}, merged bound of its {each.Count} copies {mc} r {mr:0.###}");
            float key = (mc - eye).Dot(fwd) - mr;
            var sortAt = node.GlobalTransform * ((MultiMeshInstance3D)node).Multimesh.CustomAabb.GetCenter();
            float depth = eye.DistanceTo(sortAt) - node.SortingOffset;
            if (Math.Abs(depth - key) > 1e-2f * Math.Max(1f, Math.Abs(key)))
                fails.Add($"{node.Name}: sort depth {depth:0.###} for key {key:0.###}");
            copyKeys++;
        }
    }

    // MS2_IPC_ORDER=early|late: every particle system drawn at the copies is drawn before (or after) every other transparent
    // draw, the copies' meshes (the footprint planes) and the field's alike, by its own material's render priority, which
    // Godot's transparent sort takes before the depth: the two shots bound what any per-copy order of the systems could change
    // in the shot. "bound" shoots the same paused frame in the shared key's order, early, late and the shared key's again (the
    // last pair = the shot noise).
    // MS2_IPC_ORDER: the client draws each copy's systems and planes as draws of their own, each keyed on its own bound (frame
    // 3888 of the client's footprint frames); here each system is one draw over every copy, keyed on the copies' merged bound. For each
    // system and each blended plane of the same model, at every copy: whether the client's keys of the two at that copy put the
    // system after the plane, against the order the shared keys give now (larger key first, as Godot's depth)
    void PerCopyOrder()
    {
        EffectInstance.AlphaKeys();
        var x = cam.GlobalTransform; var eye = x.Origin; var fwd = -x.Basis.Z.Normalized();
        var parts = new List<(GeometryInstance3D node, Vector3 c, float r, List<(Vector3 c, float r)> copies)>();
        foreach (var b in perfBatches) b.Effect?.CopyKeyParts(parts);
        foreach (var e in alphaEntries)
        {
            if (e.Bound == null || e.Node is not MultiMeshInstance3D mmi || mmi.Multimesh is not { } mm || !mmi.IsVisibleInTree()) continue;
            var g = mmi.GlobalTransform; var c0 = new Vector3(e.Bound[0], e.Bound[1], e.Bound[2]);
            var at = new List<(Vector3 c, float r)>();
            int n = mm.VisibleInstanceCount < 0 ? mm.InstanceCount : mm.VisibleInstanceCount;
            for (int i = 0; i < n; i++) { var t = g * mm.GetInstanceTransform(i); at.Add((t * c0, t.Basis.Scale.X * e.Bound[3])); }
            if (at.Count == 0) continue;
            var (wc, wr) = AlphaSort.WorldBound(e.Bound, Enumerable.Range(0, n).Select(i => g * mm.GetInstanceTransform(i)));
            float planeShared = (wc - eye).Dot(fwd) - wr;
            foreach (var (node, sc, sr, each) in parts)
            {
                // the plane instance of each copy: the nearest one, within the two bounds
                int after = 0, pairs = 0;
                foreach (var (bc, br) in each)
                {
                    int best = -1; float bd = float.MaxValue;
                    for (int i = 0; i < at.Count; i++) { float d = at[i].c.DistanceTo(bc); if (d < bd) { bd = d; best = i; } }
                    if (best < 0 || bd > br + at[best].r) continue;
                    pairs++;
                    if ((bc - eye).Dot(fwd) - br < (at[best].c - eye).Dot(fwd) - at[best].r) after++;
                }
                if (pairs == 0) continue;
                bool sharedAfter = (sc - eye).Dot(fwd) - sr < planeShared;
                // every other copy's plane: drawn on the other side of the system by the two copies' own keys than by the
                // shared keys, with the two bounds' screen circles overlapping (a bound for where the order shows)
                int crossed = 0, overlap = 0;
                foreach (var (bc, br) in each)
                {
                    float kb = (bc - eye).Dot(fwd) - br;
                    var (sb, pb) = ScreenCircle(bc, br);
                    foreach (var (pc, pr) in at)
                    {
                        if ((kb < (pc - eye).Dot(fwd) - pr) == sharedAfter) continue;
                        crossed++;
                        var (sp, pp) = ScreenCircle(pc, pr);
                        if (sb.DistanceTo(sp) < pb + pp) overlap++;
                    }
                }
                GD.Print($"instanced particles per-copy order: {node.Name} after {mmi.Name} at {after} of {pairs} copies by their own keys; " +
                         $"shared keys: {(sharedAfter ? "after" : "before")}; {crossed} copy pairs ordered the other way, {overlap} of them " +
                         $"overlapping on screen (plane bound check {wc.DistanceTo(fieldWorld.GlobalTransform * e.Center):0.###})");
            }
        }
    }

    // a bound sphere's screen circle: its centre's projection and a radius that holds the sphere's projection
    (Vector2 at, float r) ScreenCircle(Vector3 c, float r)
    {
        float d = (c - cam.GlobalPosition).Dot(-cam.GlobalBasis.Z.Normalized());
        if (d <= r) return (Vector2.Zero, float.MaxValue);   // reaches the eye: overlaps everything
        float f = GetViewport().GetVisibleRect().Size.Y * 0.5f / MathF.Tan(Mathf.DegToRad(cam.Fov) * 0.5f);
        return (cam.UnprojectPosition(c), f * r / MathF.Sqrt(d * d - r * r));
    }

    static string OrderName(int order) => order == PerCopy ? "percopy" : order == PerCopySystems ? "percopysys" : order == PerCopyPlanes ? "percopyplanes" : order < 0 ? "early" : order > 0 ? "late" : "key";

    void ForceOrder(int order)
    {
        Unsplit();
        if (order >= PerCopy) { ForceOrder(0); SplitPerCopy(order != PerCopyPlanes, order != PerCopySystems); return; }   // the systems' own materials, split
        int n = 0;
        var nodes = new List<MultiMeshInstance3D>();
        foreach (var b in perfBatches)
            if (b.Effect != null)
                foreach (var (node, _, _, _) in b.Effect.QuadSystems()) nodes.Add(node);
        foreach (var mi in nodes)
        {
            if (!overrides.TryGetValue(mi, out var own)) overrides[mi] = own = mi.MaterialOverride;
            if (order == 0) { mi.MaterialOverride = own; continue; }
            var mat = own ?? (mi.Multimesh?.Mesh as PrimitiveMesh)?.Material;
            if (mat == null) continue;
            var forced = (Material)mat.Duplicate();   // this node's draw only: the material may be shared
            forced.RenderPriority = order;
            mi.MaterialOverride = forced; n++;
        }
        GD.Print($"instanced particles order: {n} of {nodes.Count} systems drawn {OrderName(order)}");
    }

    // The client's form (the client's frame 3888 of the footprints: each copy's systems and planes drawn as draws of their own, each
    // alpha-sorted on its own bound), drawn here for the shot only: every system at the copies and every alpha-sorted multimesh
    // plane split into one node per copy, its sorting offset giving that copy's own key, the shared draws hidden.
    void SplitPerCopy(bool systems, bool planes)
    {
        EffectInstance.AlphaKeys();
        var x = cam.GlobalTransform; var eye = x.Origin; var fwd = -x.Basis.Z.Normalized();
        var parts = new List<(GeometryInstance3D node, Vector3 c, float r, List<(Vector3 c, float r)> copies)>();
        foreach (var b in perfBatches) b.Effect?.CopyKeyParts(parts);
        int nodes = 0;
        foreach (var (node, _, _, each) in systems ? parts : new())
        {
            if (node is not MultiMeshInstance3D mmi || mmi.Multimesh is not { } mm || !mmi.IsVisibleInTree() || each.Count == 0) continue;
            int shown = mm.VisibleInstanceCount < 0 ? mm.InstanceCount : mm.VisibleInstanceCount, n = shown / each.Count;
            if (n == 0) continue;
            var list = new List<MultiMeshInstance3D>();
            for (int k = 0; k < each.Count; k++) list.Add(Part(mmi, k * n, n, each[k].c, each[k].r, eye, fwd));
            split.Add((mmi, list)); nodes += list.Count;
        }
        foreach (var e in planes ? alphaEntries : new())
        {
            if (e.Bound == null || e.Node is not MultiMeshInstance3D mmi || mmi.Multimesh is not { } mm || !mmi.IsVisibleInTree()) continue;
            var g = mmi.GlobalTransform; var c0 = new Vector3(e.Bound[0], e.Bound[1], e.Bound[2]);
            int n = mm.VisibleInstanceCount < 0 ? mm.InstanceCount : mm.VisibleInstanceCount;
            var list = new List<MultiMeshInstance3D>();
            for (int i = 0; i < n; i++)
            {
                var t = g * mm.GetInstanceTransform(i);
                list.Add(Part(mmi, i, 1, t * c0, t.Basis.Scale.X * e.Bound[3], eye, fwd));
            }
            split.Add((mmi, list)); nodes += list.Count;
        }
        foreach (var (source, _) in split) source.Visible = false;
        GD.Print($"instanced particles order: {split.Count} shared draws split into {nodes} per-copy draws");
    }

    // instances [from, from + count) of a multimesh node as a node of their own, sorted on the bound sphere (c, r) in world space
    MultiMeshInstance3D Part(MultiMeshInstance3D source, int from, int count, Vector3 c, float r, Vector3 eye, Vector3 fwd)
    {
        var mm = source.Multimesh;
        float[] buf = mm.Buffer;
        int stride = buf.Length / mm.InstanceCount;
        var part = new MultiMesh
        {
            TransformFormat = mm.TransformFormat, UseColors = mm.UseColors, UseCustomData = mm.UseCustomData, Mesh = mm.Mesh, InstanceCount = count,
        };
        part.Buffer = buf[(from * stride)..((from + count) * stride)];
        var node = new MultiMeshInstance3D
        {
            Multimesh = part, MaterialOverride = source.MaterialOverride, MaterialOverlay = source.MaterialOverlay, CastShadow = source.CastShadow,
            Layers = source.Layers, Transparency = source.Transparency,
        };
        source.GetParent().AddChild(node);
        node.GlobalTransform = source.GlobalTransform;
        foreach (var p in source.GetPropertyList())
        {
            var name = (string)p["name"];
            if (name.StartsWith("instance_shader_parameters/")) node.Set(name, source.Get(name));
        }
        // culled by a box holding the sphere, sorted at its centre with the offset that makes the depth the sphere's key
        var inv = node.GlobalTransform.AffineInverse();
        float scale = node.GlobalTransform.Basis.Scale.X, half = scale > 0 ? r / scale : r;
        node.CustomAabb = new Aabb(inv * c - new Vector3(half, half, half), new Vector3(2 * half, 2 * half, 2 * half));
        node.SortingOffset = eye.DistanceTo(c) - ((c - eye).Dot(fwd) - r);
        return node;
    }

    void Unsplit()
    {
        foreach (var (source, parts) in split)
        {
            source.Visible = true;
            foreach (var part in parts) { part.GetParent().RemoveChild(part); part.QueueFree(); }
        }
        split.Clear();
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
                 $"{multipleOk} frames one set per copy; {copies.Count} copies; {copyKeys} copies keys checked; footprint spread {spread:0.#}");
    }

    void Done()
    {
        if (done) return;
        done = true;
        GD.Print($"instanced particles check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
