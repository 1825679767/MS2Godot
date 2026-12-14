using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/effect_alpha_sort.tscn, headless or on a display, game data) that every draw an effect makes with alpha
/// sorts on the client's alpha key (EffectInstance.AlphaKeys: ComputeDepth = WorldBound.Center . dir - WorldBound.Radius,
/// CompareAlpha @0x1414DEE00), the key the field's blended meshes and the characters' sort on (AlphaSort). Effects of every
/// form play turned, scaled and moved, in a view whose camera moves:
/// <list type="bullet">
/// <item>rigid meshes (the jump dust), master meshes' particle clones (the water jump), skinned meshes keyed on their bones'
/// bounds (the water splash, the smoke haze), quad systems with a bound updater in local and world space, and quads keyed
/// on the file's bound (no updater): each one drawn is keyed;</item>
/// <item>after each update, each keyed draw's SortingOffset makes Godot's depth (|camera - sort point| - offset) the key of
/// its world bound for the viewport's camera;</item>
/// <item>the bounds are the client's, read back from what is drawn: a rigid mesh's model bound at its node's world, a
/// facing quad system's box of its drawn quads (each one's centre +- its size) in world axes (NiPSBoundUpdater); the sort
/// point is the centre of the node's own box, the one Godot sorts on (a skin's box is the engine's, not checked);</item>
/// <item>SORTING_OFF quads are not keyed and draw before the sorted ones (EffectInstance.NoSortPriority, the client's no-sort
/// list), the fluid's depth and colour passes (ModelBuilder.MakeFluidShell) included;</item>
/// <item>an update allocates nothing.</item>
/// </list>
/// Needs MS2_DATA (KMS or GMS2 data) and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class EffectAlphaSortCheck : Node3D
{
    const string Archive = "Resource/Model/Effect";
    static readonly string[] Effects =
    {
        "eff_jump_default.nif", "eff_jump_water.nif", "eff_com_water_splash.nif", "eff_co_smoke_haze_01.nif",
        "eff_additional_burn_keep_01.nif", "eff_additional_poison_keep_01.nif", "eff_additional_burn_invoke_01.nif",
        "eff_blueluke_attack_d_charge.nif",
    };
    static readonly string[] Forms = { "mesh", "clone", "skin", "local quads", "world quads", "world quads stored bound" };
    /// <summary>Effects only the KMS data holds, each with the forms only it supplies: GMS2 data has no quad system keyed on
    /// its file's bound (no bound updater; EffectAlphaSortCensusTests). On GMS2 data these are skipped, not failed; any
    /// other missing effect still fails.</summary>
    static readonly Dictionary<string, string[]> KmsOnly = new() { ["eff_blueluke_attack_d_charge.nif"] = new[] { "world quads stored bound" } };

    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"effect alpha sort: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        if (System.Environment.GetEnvironmentVariable("MS2_EAS_SHOT") is { Length: > 0 } shots) { await Shots(fails, shots); return; }
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        var builder = new ModelBuilder(spec, packs) { TextureArchives = new[] { ModelBuilder.TextureArchive, Archive } };
        var camera = new Camera3D { Position = new Vector3(40f, 260f, 420f), Far = 20000f };
        AddChild(camera);
        camera.LookAt(Vector3.Zero, Vector3.Up);
        camera.MakeCurrent();

        var fxs = new List<EffectInstance>();
        var skippedForms = new HashSet<string>();
        for (int k = 0; k < Effects.Length; k++)
        {
            string entry = EntryOf(packs, Effects[k]);
            if (entry == null && KmsOnly.TryGetValue(Effects[k], out var only))
            {
                GD.Print($"effect alpha sort: {Effects[k]} not in this data set, skipped (forms {string.Join(", ", only)})");
                skippedForms.UnionWith(only);
                continue;
            }
            if (entry == null) { fails.Add($"{Effects[k]}: not in {Archive}"); continue; }
            var fx = new EffectInstance(EffectScene.Load(NifFile.Load(spec, packs.Read(Archive, entry))), builder, 30, 1 + k)
            {
                Name = Effects[k].Replace(".nif", ""),
                Position = new Vector3((k % 4 - 1.5f) * 90f, 0, (k / 4 - 0.5f) * 120f),
                RotationDegrees = new Vector3(0, 35f * k, k % 3 == 1 ? 20f : 0),
                Scale = Vector3.One * (k % 2 == 0 ? 1f : 1.5f),
            };
            AddChild(fx);
            fxs.Add(fx);
        }
        if (fails.Count > 0) return;
        await Frames(10);   // the systems emit, the master meshes' clones are born
        EffectInstance.AlphaKeys();   // the first update makes its once-only wrappers (1.4 KB); the ones checked below follow it

        var draws = new List<(GeometryInstance3D node, Vector3 c, float r, Vector3 sortAt, string kind, float[] bound)>();
        var seen = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int offsets = 0, rigid = 0, quadBoxes = 0, sortPoints = 0, noSort = 0;
        long writes0 = EffectInstance.KeyWrites, bytes = 0;
        for (int f = 0; f < 16; f++)
        {
            if (f % 4 != 3)   // the camera moves on three frames of four and holds on the fourth
            {
                camera.Position += new Vector3(-23f, -9f, -17f);
                camera.LookAt(new Vector3(f * 3f, 10f, 0), Vector3.Up);
            }
            await Frames(1);
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            EffectInstance.AlphaKeys();      // the update the frame's draw runs (FramePreDraw), here after the camera moved
            long b1 = GC.GetAllocatedBytesForCurrentThread() - a0;
            bytes += b1;
            var cx = camera.GlobalTransform;
            Vector3 eye = cx.Origin, fwd = -cx.Basis.Z.Normalized();
            foreach (var fx in fxs)
            {
                draws.Clear();
                fx.KeyedDraws(draws);
                foreach (var (node, c, r, sortAt, kind, bound) in draws)
                {
                    seen[kind] = seen.GetValueOrDefault(kind) + 1;
                    string at = $"frame {f}: {fx.Name} {node.Name} ({kind})";
                    // Godot's depth for this draw is the client's key of its bound
                    float want = eye.DistanceTo(sortAt) - ((c - eye).Dot(fwd) - r), got = node.SortingOffset;
                    offsets++;
                    if (!(MathF.Abs(got - want) <= 1e-3f * MathF.Max(1f, MathF.Abs(want))))
                        fails.Add($"{at}: offset {got}, the key gives {want}");
                    // the sort point is the centre of the box Godot sorts the node on (a skin's box is the engine's)
                    if (kind != "skin")
                    {
                        // (a multimesh's box is its custom box: the engine's box of its instances is not kept headless)
                        var box = node.GlobalTransform * (node is MultiMeshInstance3D q ? q.Multimesh.CustomAabb : node.GetAabb()).GetCenter();
                        sortPoints++;
                        if (!Near(box, sortAt, 1e-3f)) fails.Add($"{at}: sort point {sortAt}, the node's box centre {box}");
                    }
                    // a rigid mesh's bound: its model bound at its node's world (the client's WorldBound)
                    if (kind is "mesh" or "clone" && bound != null)
                    {
                        var gx = node.GlobalTransform;
                        var bc = gx * new Vector3(bound[0], bound[1], bound[2]);
                        float br = gx.Basis.Column0.Length() * bound[3];
                        rigid++;
                        if (!Near(bc, c, 1e-3f) || MathF.Abs(br - r) > 1e-3f * MathF.Max(1f, br))
                            fails.Add($"{at}: bound {c} r {r}, the model bound at the node gives {bc} r {br}");
                    }
                    // a facing quad system's bound: its drawn quads' box in world axes (NiPSBoundUpdater), read off the buffer
                    if (node is MultiMeshInstance3D mmi && !kind.Contains("aligned") && !kind.Contains("stored"))
                    {
                        var (qc, qr, n) = QuadBox(mmi, kind.StartsWith("world", StringComparison.Ordinal));
                        if (n == 0) continue;
                        quadBoxes++;
                        if (!Near(qc, c, 1e-2f) || MathF.Abs(qr - r) > 1e-2f * MathF.Max(1f, qr))
                            fails.Add($"{at}: bound {c} r {r}, its {n} drawn quads give {qc} r {qr}");
                    }
                }
                foreach (var (node, keyed, isNoSort, priority) in fx.QuadSystems())
                {
                    if (!isNoSort) continue;
                    noSort++;
                    if (keyed || priority != EffectInstance.NoSortPriority) fails.Add($"frame {f}: {fx.Name} {node.Name}: SORTING_OFF quads keyed {keyed}, priority {priority}");
                }
            }
        }
        long writes = EffectInstance.KeyWrites - writes0;
        // the client's no-sort list draws before the whole alpha list, the biased fluid composites included: a SORTING_OFF
        // draw goes ahead of a fluid's depth pass and its colour pass
        var fluid = FluidShell();
        if (fluid.shell == null) fails.Add("the fluid shell was not made");
        else if (!(EffectInstance.NoSortPriority < fluid.shell.RenderPriority && EffectInstance.NoSortPriority < fluid.colour.RenderPriority))
            fails.Add($"SORTING_OFF priority {EffectInstance.NoSortPriority} does not draw before the fluid's depth pass "
                      + $"{fluid.shell.RenderPriority} and colour pass {fluid.colour.RenderPriority}");
        GD.Print($"effect alpha sort: {offsets} offsets checked ({string.Join(", ", seen.Select(kv => $"{kv.Key} {kv.Value}"))}); "
                 + $"{rigid} rigid bounds, {quadBoxes} quad boxes, {sortPoints} sort points, {noSort} SORTING_OFF systems; "
                 + $"{writes} offsets written, {bytes} bytes allocated by 16 updates");
        foreach (var form in Forms)
            if (seen.GetValueOrDefault(form) == 0 && !skippedForms.Contains(form)) fails.Add($"no keyed {form} drawn: that form is not checked");
        if (rigid == 0 || quadBoxes == 0 || noSort == 0) fails.Add("a bound check did not run");
        if (bytes != 0) fails.Add($"the updates allocated {bytes} bytes");
        if (int.TryParse(System.Environment.GetEnvironmentVariable("MS2_EAS_PERF"), out var copies) && copies > 0)
            await Perf(fails, builder, spec, packs, camera, copies);
    }

    /// <summary>MS2_EAS_SHOT=DIR: same-camera pairs of a player look with an effect on it (on a display): the effect built
    /// with the keys paused (Godot's own order: box centre distances), shot, then the keys on, shot again. Writes
    /// DIR/eas_{effect}_{view}_{before,after}.png and prints the changed pixels per pair.</summary>
    async System.Threading.Tasks.Task Shots(List<string> fails, string dir)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        var builder = new ModelBuilder(spec, packs) { TextureArchives = new[] { ModelBuilder.TextureArchive, Archive } };
        var (visual, _, md, bodyDir) = Look.PlayerLook.Build(builder, packs);
        AddChild(visual);
        var player = visual.GetNode<AnimationPlayer>("Model/AnimationPlayer");
        player.GetAnimationLibrary("").AddAnimation("idle", ModelBuilder.BuildAnimation(builder.LoadKf($"{bodyDir}/idle_a.kf"), md));
        player.Play("idle"); player.Seek(0.3, true); player.Pause();
        var camera = new Camera3D { Far = 5000f };
        AddChild(camera);
        camera.MakeCurrent();
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 30, 0) });
        var views = new (string name, Vector3 eye, Vector3 at)[]
        {
            ("front", new Vector3(0, 110, 170), new Vector3(0, 80, 0)),
            ("side", new Vector3(160, 100, 40), new Vector3(0, 80, 0)),
            ("back", new Vector3(-30, 120, -170), new Vector3(0, 80, 0)),
        };
        int shotFrames = int.TryParse(System.Environment.GetEnvironmentVariable("MS2_EAS_SHOT_FRAMES"), out int sf) ? sf : 40;
        string[] list = (System.Environment.GetEnvironmentVariable("MS2_EAS_SHOT_FX") ?? string.Join(",", Effects)).Split(',');
        foreach (var name in list)
        {
            string entry = EntryOf(packs, name);
            if (entry == null && KmsOnly.ContainsKey(name)) { GD.Print($"effect alpha sort shot: {name} not in this data set, skipped"); continue; }
            if (entry == null) { fails.Add($"{name}: not in {Archive}"); continue; }
            var sc = EffectScene.Load(NifFile.Load(spec, packs.Read(Archive, entry)));
            foreach (var (view, eye, at) in views)
            {
                camera.Position = eye; camera.LookAt(at, Vector3.Up);
                var imgs = new Image[2];
                for (int pass = 0; pass < 2; pass++)
                {
                    EffectInstance.KeysPaused = pass == 0;
                    var fx = new EffectInstance(sc, builder, 1000, 5) { Position = new Vector3(0, 0, 0) };
                    AddChild(fx);
                    await Frames(shotFrames);   // run with --fixed-fps: both passes reach the same particles
                    imgs[pass] = GetViewport().GetTexture().GetImage();
                    fx.QueueFree();
                    await Frames(2);
                }
                EffectInstance.KeysPaused = false;
                int changed = 0;
                for (int y = 0; y < imgs[0].GetHeight(); y += 1)
                    for (int x = 0; x < imgs[0].GetWidth(); x += 1)
                    {
                        Color a = imgs[0].GetPixel(x, y), b = imgs[1].GetPixel(x, y);
                        if (MathF.Abs(a.R - b.R) + MathF.Abs(a.G - b.G) + MathF.Abs(a.B - b.B) > 0.06f) changed++;
                    }
                string stem = $"{dir}/eas_{name.Replace(".nif", "")}_{view}";
                imgs[0].SavePng(stem + "_before.png"); imgs[1].SavePng(stem + "_after.png");
                GD.Print($"effect alpha sort shot: {name} {view}: {changed} pixels changed");
            }
        }
    }

    /// <summary>MS2_EAS_PERF=N: the cost of the keys. N copies of each effect on a grid, the camera circling; windows of 600
    /// frames with the keys on and paused (EffectInstance.KeysPaused: no key made in the steps, no AlphaKeys), on, paused, on.
    /// Per window: the effects' _Process time per frame (EffectInstance.Count, the steps with their bound loops), AlphaKeys'
    /// time per frame and offsets written per frame, main-thread bytes per frame.</summary>
    async System.Threading.Tasks.Task Perf(List<string> fails, ModelBuilder builder, NifSpec spec, PackSet packs, Camera3D camera, int copies)
    {
        var scenes = Effects.Select(e => EntryOf(packs, e)).Where(e => e != null)
            .Select(e => EffectScene.Load(NifFile.Load(spec, packs.Read(Archive, e)))).ToArray();
        var fxs = new List<EffectInstance>();
        int side = (int)MathF.Ceiling(MathF.Sqrt(copies * scenes.Length));
        for (int c = 0; c < copies; c++)
            for (int k = 0; k < scenes.Length; k++)
            {
                int i = c * scenes.Length + k;
                var fx = new EffectInstance(scenes[k], builder, 1000, 7 + i)
                {
                    Position = new Vector3((i % side - side / 2f) * 60f, 0, (i / side - side / 2f) * 60f),
                    RotationDegrees = new Vector3(0, 35f * i, 0),
                };
                AddChild(fx);
                fxs.Add(fx);
            }
        float angle = 0, reach = side * 40f;
        void Orbit()
        {
            angle += 0.01f;
            camera.Position = new Vector3(MathF.Cos(angle) * reach, reach * 0.5f, MathF.Sin(angle) * reach);
            camera.LookAt(Vector3.Zero, Vector3.Up);
        }
        for (int f = 0; f < 300; f++) { Orbit(); await Frames(1); }
        var lines = new List<string>();
        foreach (bool paused in new[] { false, true, false, true, false })
        {
            EffectInstance.KeysPaused = paused;
            for (int f = 0; f < 60; f++) { Orbit(); await Frames(1); }
            EffectInstance.Count = true;
            long t0 = EffectInstance.CountTicks, k0 = EffectInstance.KeyTicks, w0 = EffectInstance.KeyWrites, b0 = GC.GetAllocatedBytesForCurrentThread();
            int live = 0;
            for (int f = 0; f < 600; f++)
            {
                Orbit(); await Frames(1);
                if (f == 0) foreach (var fx in fxs) if (!fx.Finished) live++;
            }
            EffectInstance.Count = false;
            double ms(long t) => t * 1000.0 / System.Diagnostics.Stopwatch.Frequency / 600;
            lines.Add($"keys {(paused ? "paused" : "on")}: {live} effects live, steps {ms(EffectInstance.CountTicks - t0):0.000} ms/frame, "
                      + $"AlphaKeys {ms(EffectInstance.KeyTicks - k0):0.000} ms/frame, {(EffectInstance.KeyWrites - w0) / 600.0:0} offsets/frame, "
                      + $"{(GC.GetAllocatedBytesForCurrentThread() - b0) / 600} B/frame");
        }
        EffectInstance.KeysPaused = false;
        foreach (var l in lines) GD.Print($"effect alpha sort perf: {copies} x {scenes.Length} effects, {l}");
    }

    /// <summary>The client's bound of a facing quad system read off its drawn buffer: the box of each quad's centre +- its size
    /// (the length of its x axis, the camera's right times the size) in the system's axes, world ones for a world-space
    /// system, its middle and half its diagonal, in world space. The local systems here are not turned under the effect.</summary>
    static (Vector3 c, float r, int n) QuadBox(MultiMeshInstance3D mmi, bool world)
    {
        var mm = mmi.Multimesh;
        int n = mm.VisibleInstanceCount >= 0 ? mm.VisibleInstanceCount : mm.InstanceCount;
        if (n == 0) return (default, 0, 0);
        var gx = mmi.GlobalTransform;
        var axes = world ? gx.Basis.Orthonormalized() : Basis.Identity;
        float scale = gx.Basis.Column0.Length();
        var buf = mm.Buffer;
        int stride = buf.Length / mm.InstanceCount;
        Vector3 k0 = default, k1 = default;
        for (int i = 0; i < n; i++)
        {
            int o = i * stride;
            var p = axes * new Vector3(buf[o + 3], buf[o + 7], buf[o + 11]);
            float size = new Vector3(buf[o], buf[o + 4], buf[o + 8]).Length();
            if (i == 0) k0 = k1 = p;
            k0 = new Vector3(MathF.Min(k0.X, p.X - size), MathF.Min(k0.Y, p.Y - size), MathF.Min(k0.Z, p.Z - size));
            k1 = new Vector3(MathF.Max(k1.X, p.X + size), MathF.Max(k1.Y, p.Y + size), MathF.Max(k1.Z, p.Z + size));
        }
        var mid = axes.Transposed() * ((k0 + k1) * 0.5f);
        return (gx * mid, (k1 - k0).Length() * 0.5f * scale, n);
    }

    /// <summary>A fluid mesh as the field makes it (ModelBuilder.MakeFluidShell): its depth pass and its colour pass.</summary>
    static (Material shell, Material colour) FluidShell()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.AddVertex(Vector3.Zero); st.AddVertex(Vector3.Right); st.AddVertex(Vector3.Forward);
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, new ShaderMaterial());
        ModelBuilder.MakeFluidShell(mesh);
        var shell = mesh.SurfaceGetMaterial(0);
        return shell is ShaderMaterial { NextPass: { } colour } ? (shell, colour) : (null, null);
    }

    static bool Near(Vector3 a, Vector3 b, float rel) => (a - b).Length() <= rel * MathF.Max(1f, MathF.Max(a.Length(), b.Length()));

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    static string EntryOf(PackSet packs, string file)
    {
        foreach (var e in packs.List(Archive))
            if (e.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase)) return e;
        return null;
    }
}
