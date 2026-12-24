using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/field_fade.tscn) of the camera fade (world/FieldFade, BGTransparencyMgr):
/// <list type="bullet">
/// <item>the fades run on a clock that moves at most 250 ms a frame, as the client's game clock (GameTimeClock's
/// m_maxDelta): a fade whose first frame comes 400 ms after its Apply is stepped 250 ms, to 5/6, so it reaches the 0.3
/// floor, and a second such frame leaves it there, on the 02000110_bf fade targets; a fade stepped 100 ms and then 400 ms
/// stays at 1 - 1/3, its last running frame's value (UpdateFadeOut skips an element whose timer has run out);</item>
/// <item>only a mesh whose active material is an MS2StandardMaterial is faded (bgtransparencymgr.cpp:517-520): the
/// ke_fi_prop_light_a01 glass on 61000031_me keeps its own draw;</item>
/// <item>the animated models world/FieldProps draws are faded too, skinned (the he_fi_nature_reed_a02 reeds on 52000094_qd)
/// and rigid (the clockwork on 02000161_bf): the 300 ms test with a camera and feet on either side of one takes it, its
/// meshes draw the fade material at the floor, and a test that misses it fades it back in and gives each mesh its own
/// material again;</item>
/// <item>a faded part draws as the client's capture of the 02000110 tree shows (captures/02000110_450_1650_4350_treefade):
/// a depth-only pass first (AlphaShellComposite::MarkScene, ModelBuilder.FadeShell) with the fade material as its next pass,
/// each held entity in its own pair of render priorities, the farther one first;</item>
/// <item>the fade back in, its first frame 400 ms after it starts, is at 250 / 300 = 5/6, the 0.8333 of the capture's
/// fade-in frame (UpdateFadeIn, Timer::GetRatio), and still held; the next frame ends it;</item>
/// <item>the fade passes are warmed at the load, as Field does: the draws' (Warm) and, once the props are built, the
/// animated props' (WarmProps); the props' tests then build no more copies, and no warm copy carries "fade" in its name
/// (the name the live copies' counts look for);</item>
/// <item>the camera option's background transparency off (SetUserFlags 0) sends a fading-out target back to fade-in and
/// stops the test; on again, the test fades;</item>
/// <item>the smooth camera collision option looks through a point in a target (FieldFade.Holds) only while the flags are on
/// and the target's Transparency is on now;</item>
/// <item>a new fade reads the entity's Transparency as set now (bgtransparencymgr.cpp:498-500): off (a broken vibrate
/// object), the aimed target is not faded; a fade already running goes on;</item>
/// <item>the same through the session's vibrate objects (Ms2.Ui.FieldVibrates.TransparencyOf): on the first of a few small
/// fields with a breakable Transparency vibrate object that is a fade target with a return, the camera aimed at it fades it at
/// rest, not once a cast breaks it (entityvibrator.cpp:168-171), and again after its return (:262-264);</item>
/// <item>a prop target with a mesh out of the tree when it is taken builds its outer sphere once, not on every test, and
/// again once the mesh is back.</item>
/// <item>each object fades to its own TransparencyFadeOutAlpha: on 02000355_bf the ones at 0 and on 52000138_qd the ones at
/// 0.0001 are not drawn at the floor, their shadow copies still are, and they come back; on 82000006_survival the ones at 0.7
/// stay drawn at 0.7;</item>
/// <item>two hundred fades, overlapping and turned back, leave no node, no material and no changed batch;</item>
/// <item>a trigger that hides a prop the camera fade holds takes the held shadow with it;</item>
/// <item>the triangles the fade tests are made from the model meshes (ModelBuilder.Faces), not read back from the renderer
/// (Mesh.GetFaces waits on the render thread): on 02000110_bf, 52000094_qd and 02000161_bf every fade draw's mesh and every
/// prop target's mesh gives GetFaces' triangles, value for value, with no mesh read back.</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class FieldFadeCheck : Node
{
    const double Past = 400;   // a frame longer than the 300 ms timer (the clock moves 250 ms of it)

    ModelBuilder builder;
    PackSet packs;
    readonly List<string> fails = new();
    bool done;

    Camera3D cam;
    Vector3? feet;

    sealed class Built
    {
        public FieldMap Map;
        public FieldBuilder Fb;
        public FieldFade Fade;
        public FieldProps Props;
        public Node Root;
        public int PropsWarmed;
    }

    /// <summary>A field as Field builds it for the fade: the animated props taken by world/FieldProps, the fade given them.</summary>
    Built BuildField(string xblock, Action<Built> beforePropWarm = null)
    {
        var b = new Built { Map = FieldMap.Load(packs, new FlatLibrary(packs), xblock), Root = new Node3D { Name = xblock } };
        AddChild(b.Root);
        b.Props = new FieldProps(builder);
        b.Props.Clock = () => 0;
        b.Fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { DrawsInstance = b.Props.TakesModel };
        foreach (var _ in b.Fb.BuildSteps(b.Map)) { }
        b.Root.AddChild(b.Fb.World);
        b.Fade = new FieldFade(b.Fb.FadeDraws, () => feet, () => cam);
        b.Root.AddChild(b.Fade);
        b.Fade.UseProps(b.Props, b.Fb.DrawnElsewhere, b.Fb.ReactableElsewhere);
        // the fade passes warmed as Field does at load; a second call builds no more copies
        b.Fade.Warm();
        int warmed = b.Fade.Warmed;
        b.Fade.Warm();
        if (b.Fade.Warmed != warmed) fails.Add($"warm: {xblock}: a second Warm built {b.Fade.Warmed - warmed} more copies");
        b.Props.Entities.AddRange(b.Fb.DrawnElsewhere);
        b.Props.NotReceiving.UnionWith(b.Fb.NotReceivingElsewhere);
        foreach (var (e, off) in b.Fb.LightOffElsewhere) b.Props.LightOff[e] = off;
        b.Root.AddChild(b.Props.Build());
        beforePropWarm?.Invoke(b);
        // the props' passes warmed once they are built, as Field does after FieldContents.Start
        int drawsWarmed = b.Fade.Warmed;
        b.Fade.WarmProps();
        b.PropsWarmed = b.Fade.Warmed - drawsWarmed;
        int named = 0;
        void Walk(Node n)
        {
            for (int i = 0; i < n.GetChildCount(); i++)
            {
                var c = n.GetChild(i);
                if (c is GeometryInstance3D g && !g.Visible && g.Name.ToString().Contains("fade")) named++;
                Walk(c);
            }
        }
        Walk(b.Root);
        if (named > 0) fails.Add($"warm: {xblock}: {named} hidden warm copies named with \"fade\"");
        return b;
    }

    static float Alpha(ShaderMaterial m) => m.GetShaderParameter(ShaderParam.FadeAlpha).AsSingle();

    /// <summary>Every part of the entity's fade at the floor (its material alpha times the entity's own TransparencyFadeOutAlpha).</summary>
    void AtFloor(Built b, FieldEntity e, string what)
    {
        foreach (var (mat, mesh) in b.Fade.FadeMaterials(e))
            if (Math.Abs(Alpha(mat) - mesh.MaterialAlpha * e.FadeOutAlpha) > 1e-4f)
            {
                fails.Add($"{what}: a faded part is at {Alpha(mat):0.###}, not the floor {mesh.MaterialAlpha * e.FadeOutAlpha:0.###}");
                return;
            }
    }

    /// <summary>Every part of the entity's fade drawn as a depth pass with its fade material next, above the plain transparent draws.</summary>
    void TwoPass(Built b, FieldEntity e, string what)
    {
        foreach (var (drawn, fade) in b.Fade.FadePasses(e))
        {
            if (drawn is not ShaderMaterial shell || shell == fade || !shell.Shader.Code.Contains("#define SHELL\n"))
            { fails.Add($"{what}: a faded part draws {(drawn == fade ? "its fade material" : drawn?.GetType().Name ?? "nothing")} without a depth pass first"); return; }
            if (shell.NextPass != fade) { fails.Add($"{what}: a faded part's depth pass is not followed by its fade material"); return; }
            if (!(0 < shell.RenderPriority && shell.RenderPriority < fade.RenderPriority))
            { fails.Add($"{what}: a faded part's passes draw at priorities {shell.RenderPriority} / {fade.RenderPriority}, not after the transparent draws, depth first"); return; }
        }
    }

    /// <summary>The far entity's colour pass draws before the near one's depth pass.</summary>
    void Order(Built b, FieldEntity far, FieldEntity near)
    {
        var f = b.Fade.FadePasses(far); var n = b.Fade.FadePasses(near);
        if (f.Count == 0 || n.Count == 0) { fails.Add("order: an entity of the pair is not held"); return; }
        int fMax = f.Max(x => x.Fade.RenderPriority), nMin = n.Min(x => x.Drawn.RenderPriority);
        if (fMax >= nMin) fails.Add($"order: {far.Name} (deeper) draws its colour at {fMax}, not before {near.Name} (nearer) from {nMin}");
    }

    /// <summary>The mean of the entity's drawn standard-material draws' box centres, as the fade's Apply holds them: the
    /// centres Sort keys by.</summary>
    static Vector3? DrawCentre(Built b, FieldEntity e)
    {
        Vector3 sum = Vector3.Zero; int n = 0;
        foreach (var d in b.Fb.FadeDraws[e])
        {
            var xf = InstanceRows.Transform(d.Mm, d.Index);
            if (TriggerFade.Hidden(d.Mm, d.Index) || xf.Basis.Determinant() == 0 || !ModelData.IsStandardMaterial(d.Mesh.ActiveMaterial)) continue;
            sum += (d.Parent.GlobalTransform * xf * d.Mm.Mesh.GetAabb()).GetCenter(); n++;
        }
        return n == 0 ? null : sum / n;
    }

    /// <summary>The least distance between a pair's draw centres: the depth pair's camera stands s from one of them.</summary>
    const float MinApart = 1f;

    /// <summary>The first two targets (none in <paramref name="skip"/>) whose draw centres are <see cref="MinApart"/> or more
    /// apart, in the field's target order; null when there are none.</summary>
    static List<FieldEntity> Apart(List<(FieldEntity E, Vector3 C)> cands, List<FieldEntity> skip)
    {
        for (int i = 0; i < cands.Count; i++)
        {
            if (skip != null && skip.Contains(cands[i].E)) continue;
            for (int j = i + 1; j < cands.Count; j++)
                if ((skip == null || !skip.Contains(cands[j].E)) && cands[i].C.DistanceTo(cands[j].C) >= MinApart)
                    return new List<FieldEntity> { cands[i].E, cands[j].E };
        }
        return null;
    }

    void Look(Vector3 from, Vector3 dir) => cam.LookAtFromPosition(from, from + dir, Math.Abs(dir.Normalized().Y) > 0.99f ? Vector3.Forward : Vector3.Up);

    void Settle()
    {
        var b = BuildField("02000110_bf");
        if (b.Fade.Warmed == 0) fails.Add("warm: 02000110_bf: no hidden copies of the fade passes");
        Cost(b, "02000110_bf");
        UserFlags(b);
        PullThrough(b);
        int n = 0;
        foreach (var (e, draws) in b.Fb.FadeDraws)
        {
            if (!draws.Any(d => ModelData.IsStandardMaterial(d.Mesh.ActiveMaterial))) continue;
            b.Fade.FadeOutNow(e);
            if (b.Fade.FadeMaterials(e).Count == 0) { fails.Add($"settle: {e.Name} was not faded"); continue; }
            // the first frame after the Apply comes 400 ms later: the clock moves 250 ms, 5/6 of the way, past the floor
            b.Fade.StepFrame(Past);
            AtFloor(b, e, $"settle: {e.Name} first stepped 400 ms after its Apply");
            b.Fade.StepFrame(Past);
            AtFloor(b, e, $"settle: {e.Name} stepped again after its timer ran out");
            TwoPass(b, e, $"settle: {e.Name}");
            if (++n == 40) break;
        }
        // two held at once (the second's Apply sends the first back in): each in its own priorities, the deeper along the
        // view first (AlphaShellComposite::Update's key, CompareAlpha's largest first)
        // each pair is two targets whose draw centres are apart: two at one centre give no camera direction (a NaN camera)
        // and no order to check. The draws' transforms are the rows kept as written (InstanceRows), the ones the fade reads,
        // so they are the placed ones under --headless too (whose renderer keeps no MultiMesh instance data).
        var cands = b.Fb.FadeDraws.Keys.Where(e => !b.Fade.Holds(e)).Select(e => (E: e, C: DrawCentre(b, e)))
            .Where(x => x.C != null).Select(x => (x.E, C: x.C.Value)).ToList();
        var two = Apart(cands, null);
        var depth = Apart(cands, two);
        var four = two != null && depth != null ? new List<FieldEntity> { two[0], two[1], depth[0], depth[1] } : null;
        if (two == null) fails.Add($"order: no two of the {cands.Count} fade targets not held have draw centres {MinApart} or more apart (the 'two' pair)");
        else if (depth == null) fails.Add($"order: no two more of the {cands.Count} fade targets not held have draw centres {MinApart} or more apart (the depth pair)");
        if (four != null)
        {
            // the pair where depth and distance disagree: the camera looks along D, at 0.29 s more depth for four[3], so
            // four[3] draws first though four[2] is the farther from the eye (1.19 s against s)
            Vector3 m2 = DrawCentre(b, four[2]).Value, m3 = DrawCentre(b, four[3]).Value;
            float s = m2.DistanceTo(m3);
            var u = (m3 - m2) / s;
            var p = u.Cross(Math.Abs(u.Y) < 0.9f ? Vector3.Up : Vector3.Right).Normalized();
            var dir = (p + 0.3f * u).Normalized();
            var eye = m3 - dir * s;
            Look(eye, dir);
            b.Fade.FadeOutNow(four[2]);
            b.Fade.FadeOutNow(four[3]);
            if (b.Fade.FadingProps(four[2]).Count + b.Fade.FadingProps(four[3]).Count > 0) fails.Add("order: the depth pair holds prop parts");
            else if (!(eye.DistanceTo(m2) > eye.DistanceTo(m3) && (m3 - eye).Dot(dir) > (m2 - eye).Dot(dir))) fails.Add("order: the depth pair's camera is not placed as meant");
            Order(b, four[3], four[2]);
            // the camera turned round, and one 16 ms frame with no test (no feet): the order is keyed again in the frame,
            // four[2] now the deeper (PreRenderProcessList updates every group each frame)
            feet = null;
            Look(m2 + dir * (2 * s), -dir);
            b.Fade.StepFrame(16);
            Order(b, four[2], four[3]);
        }
        if (two != null)
        {
            Vector3 c0 = DrawCentre(b, two[0]).Value, c1 = DrawCentre(b, two[1]).Value;
            Look(c1 + (c1 - c0).Normalized() * 500f, c0 - c1);   // two[0] the deeper
            b.Fade.FadeOutNow(two[0]);
            b.Fade.FadeOutNow(two[1]);
            Order(b, two[0], two[1]);
            TwoPass(b, two[0], $"order: {two[0].Name} fading back in");
            // the fade back in, its first frame 400 ms on: the clock moves 250 ms, 5/6, and the fade is still held
            if (b.Fade.StartOf(two[0]) is { } start && start == b.Fade.Now)
            {
                b.Fade.StepFrame(Past);
                if (!b.Fade.Holds(two[0])) fails.Add($"fade-in: {two[0].Name} released at its first frame, 400 ms on");
                foreach (var (mat, mesh) in b.Fade.FadeMaterials(two[0]))
                    if (Math.Abs(Alpha(mat) - mesh.MaterialAlpha * 5f / 6f) > 1e-4f)
                    { fails.Add($"fade-in: {two[0].Name} at {Alpha(mat):0.####} at its first frame, 400 ms on, not 5/6"); break; }
                // a 16 ms frame: 266 ms on the clock, still running; then a 400 ms frame ends it
                b.Fade.StepFrame(16);
                if (!b.Fade.Holds(two[0])) fails.Add($"fade-in: {two[0].Name} released at 266 ms on the clock");
                b.Fade.StepFrame(Past);
                if (b.Fade.Holds(two[0])) fails.Add($"fade-in: {two[0].Name} still held after its timer ran out");
            }
            else fails.Add($"fade-in: {two[0].Name} is not held from the next fade's Apply");
            cam.Transform = Transform3D.Identity;
        }
        // a fade stepped 100 ms, then a 400 ms frame: its timer runs out in that frame, which ends it at its floor (the
        // original skips that frame and keeps the 1 - 1/3 of the one before, UpdateFadeOut, Timer::IsRunning)
        var late = b.Fb.FadeDraws.Where(kv => kv.Value.Any(d => ModelData.IsStandardMaterial(d.Mesh.ActiveMaterial)) && !b.Fade.Holds(kv.Key)).Select(kv => kv.Key).FirstOrDefault();
        if (late != null)
        {
            b.Fade.FadeOutNow(late);
            b.Fade.StepFrame(100);
            b.Fade.StepFrame(Past);
            var mats = b.Fade.FadeMaterials(late);
            if (mats.Count == 0) fails.Add($"late: {late.Name} was not faded");
            foreach (var (mat, mesh) in mats)
            {
                float want = mesh.MaterialAlpha * late.FadeOutAlpha;
                if (Math.Abs(Alpha(mat) - want) > 1e-4f) { fails.Add($"late: {late.Name} at {Alpha(mat):0.####} after 100 ms and a 400 ms frame, not {want:0.####}"); break; }
            }
        }
        else fails.Add("late: no fade target left that is not held");
        GD.Print($"field fade check: settle {n} fade targets on 02000110_bf");
        if (n == 0) fails.Add("settle: no fade target with a standard material on 02000110_bf");
        QuickFade(b);
        Cells(b, "02000110_bf");
        Drop(b);
    }

    /// <summary>An opaque static mesh's copies are drawn in compact groups: every fade target's opaque draw points at a
    /// MultiMesh drawn by an opaque colour node (no alpha sort entry, shimmer or glow layer, shadow twin or material override),
    /// and a MultiMesh that draws more than one fade target holds fewer than <see cref="FieldBuilder.DrawSplit"/> triangles of
    /// them, with the copies counted from the fade targets.</summary>
    void Cells(Built b, string xblock)
    {
        var sorted = b.Fb.AlphaEntries.Select(x => x.Node).ToHashSet();
        var opaque = new HashSet<MultiMesh>();
        void Walk(Node n)
        {
            for (int i = 0; i < n.GetChildCount(); i++)
            {
                var c = n.GetChild(i);
                if (c is MultiMeshInstance3D mmi && mmi.Multimesh is { } mm && mmi.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off
                    && mmi.MaterialOverride == null && (mmi.Layers & (Field.ShimmerLayer | GlowPass.Bit)) == 0 && !sorted.Contains(mmi))
                    opaque.Add(mm);
                Walk(c);
            }
        }
        Walk(b.Fb.World);
        var groups = new Dictionary<MultiMesh, (string Mesh, long Tris, int Copies)>();
        int targets = 0;
        foreach (var (e, draws) in b.Fb.FadeDraws)
            foreach (var d in draws)
            {
                if (d.Mesh.AlphaBlendOn) continue;
                targets++;
                if (!opaque.Contains(d.Mm)) { fails.Add($"cells: {xblock}: {e.Name} {d.Mesh.Name}: its fade draw's MultiMesh is not an opaque colour draw"); continue; }
                groups.TryGetValue(d.Mm, out var at);
                groups[d.Mm] = (d.Mesh.Name, (d.Mesh.Indices?.Length ?? 0) / 3, at.Copies + 1);
            }
        int big = 0;
        foreach (var (mesh, tris, copies) in groups.Values)
            if (copies > 1 && tris * copies >= FieldBuilder.DrawSplit && big++ < 5)
                fails.Add($"cells: {xblock}: {mesh}: one MultiMesh draws {copies} fade targets of {tris} triangles");
        GD.Print($"field fade check: cells {targets} opaque fade draws in {groups.Count} MultiMeshes ({big} over the split), {b.Fb.DrawCells} opaque static groups on {xblock}");
        int split = groups.Values.GroupBy(x => x.Mesh).Count(m => m.Count() > 1 && m.Sum(x => x.Tris * x.Copies) >= FieldBuilder.DrawSplit);
        GD.Print($"field fade check: cells {split} meshes split over more than one MultiMesh");
        if (targets == 0 || split < 2) fails.Add($"cells: {xblock}: too few split meshes to tell");
    }

    /// <summary>The objects of one strength on a field: at the floor, drawn or not, and back.</summary>
    void Strength(string xblock, float strength)
    {
        var b = BuildField(xblock);
        b.Fade.ApplyNone();
        int n = 0, parts = 0;
        // every MultiMesh that casts: a fade leaves its rows alone
        var casters = new List<MultiMesh>();
        void Walk(Node at)
        {
            for (int i = 0; i < at.GetChildCount(); i++)
            {
                var c = at.GetChild(i);
                if (c is MultiMeshInstance3D { Multimesh: { } mm } m && m.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off) casters.Add(mm);
                Walk(c);
            }
        }
        Walk(b.Fb.World);
        int Folded() => casters.Sum(mm => Enumerable.Range(0, mm.InstanceCount).Count(i => InstanceRows.Transform(mm, i).Basis.Determinant() == 0));
        int foldedBefore = Folded();
        foreach (var (e, draws) in b.Fb.FadeDraws)
        {
            if (e.FadeOutAlpha != strength || !draws.Any(d => ModelData.IsStandardMaterial(d.Mesh.ActiveMaterial))) continue;
            b.Fade.FadeOutNow(e);
            b.Fade.StepFrame(150);
            if (b.Fade.DrawnParts(e) == 0) fails.Add($"strength: {xblock} {e.Name}: not drawn half way");
            // the timer runs out between two frames: the last running one is above the floor
            b.Fade.StepFrame(Past);
            b.Fade.StepFrame(16);
            AtFloor(b, e, $"strength: {xblock} {e.Name}");
            int drawn = b.Fade.DrawnParts(e), all = b.Fade.FadeMaterials(e).Count;
            if (drawn != (strength < 0.001f ? 0 : all)) fails.Add($"strength: {xblock} {e.Name} at {strength}: {drawn} of its {all} parts drawn");
            parts += all;
            if (n == 0 && Folded() != foldedBefore) fails.Add($"strength: {xblock} {e.Name}: its fade took {Folded() - foldedBefore} shadow copies away");
            b.Fade.ApplyNone();   // back in
            b.Fade.StepFrame(150);
            if (b.Fade.Holds(e) && b.Fade.DrawnParts(e) == 0) fails.Add($"strength: {xblock} {e.Name}: not drawn half way back");
            b.Fade.StepFrame(Past);
            b.Fade.StepFrame(Past);
            if (b.Fade.Holds(e)) fails.Add($"strength: {xblock} {e.Name}: still held after the fade back in");
            if (++n == 40) break;
        }
        GD.Print($"field fade check: strength {strength}: {n} objects of {xblock}, {parts} parts, {casters.Count} shadow batches");
        if (n == 0) fails.Add($"strength: no object at {strength} on {xblock}");
        Drop(b);
    }

    /// <summary>Two hundred fades of a street's objects: two that overlap, turned back in the middle, with short and long
    /// frames, the original's timing and the quick one's. The nodes, the materials and the batches are as before, at once
    /// (nothing left to the collector), and a field left in the middle of a fade takes its copies with it.</summary>
    void NothingLeft(string xblock)
    {
        var b = BuildField(xblock);
        b.Fade.ApplyNone();
        var some = b.Fb.FadeDraws.Where(k => k.Value.Any(d => ModelData.IsStandardMaterial(d.Mesh.ActiveMaterial))).Select(k => k.Key).Take(12).ToList();
        some.AddRange(b.Fb.DrawnElsewhere.Where(b.Fade.IsTarget).Take(4));
        if (some.Count < 2) { fails.Add($"left: {xblock}: {some.Count} objects to fade"); Drop(b); return; }
        var mms = some.SelectMany(e => b.Fb.FadeDraws.TryGetValue(e, out var l) ? l : new List<FieldBuilder.FadeDraw>()).Select(d => d.Mm).Distinct().ToList();
        List<Transform3D> Rows() => mms.SelectMany(mm => Enumerable.Range(0, mm.InstanceCount).Select(i => InstanceRows.Transform(mm, i))).ToList();
        void Flush() { foreach (var n in b.Root.FindChildren("*", "", true, false).ToList()) if (GodotObject.IsInstanceValid(n) && n.IsQueuedForDeletion()) n.Free(); }
        void Run(int i)
        {
            b.Fade.QuickOn = i % 2 == 0 ? null : static () => true;
            var (one, two) = (some[i % some.Count], some[(i + 1) % some.Count]);
            b.Fade.FadeOutNow(one);
            b.Fade.StepFrame(i % 5 == 0 ? 400 : 16);
            b.Fade.FadeOutNow(two);   // the first one turns back in the middle of its fade
            b.Fade.StepFrame(100);
            if (i % 3 == 0) { b.Fade.FadeOutNow(one); b.Fade.StepFrame(33); }
            b.Fade.ApplyNone();
            for (int k = 0; k < 4; k++) b.Fade.StepFrame(200);
            if (b.Fade.Faded > 0 || b.Fade.Holds(one) || b.Fade.Holds(two)) fails.Add($"left: {xblock}: fade {i} still held");
        }
        for (int i = 0; i < some.Count; i++) Run(i);   // what the first use of each makes and keeps
        Flush();
        for (int i = 0; i < 2; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        static (int Nodes, int Resources) Counts() =>
            ((int)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount), (int)Performance.GetMonitor(Performance.Monitor.ObjectResourceCount));
        // its materials go as the fade ends, not at some later collection
        foreach (var e in new[] { some[0], some[^1] })
        {
            b.Fade.QuickOn = null;
            b.Fade.FadeOutNow(e);
            b.Fade.StepFrame(100);
            var mats = b.Fade.FadeMaterials(e).Select(m => m.Material.GetInstanceId()).ToList();
            b.Fade.ApplyNone();
            for (int k = 0; k < 4; k++) b.Fade.StepFrame(200);
            Flush();
            int alive = mats.Count(GodotObject.IsInstanceIdValid);
            if (mats.Count == 0 || alive > 0) fails.Add($"left: {xblock} {e.Name}: {alive} of {mats.Count} fade materials alive after its fade");
        }
        var rows = Rows();
        var before = Counts();
        for (int i = 0; i < 200; i++) Run(i);
        Flush();
        var after = Counts();
        GD.Print($"field fade check: left: {xblock}: {some.Count} objects, {before} before 200 fades, {after} after");
        if (after.Nodes != before.Nodes || after.Resources > before.Resources) fails.Add($"left: {xblock}: {before} before 200 fades, {after} after");
        if (!Rows().SequenceEqual(rows)) fails.Add($"left: {xblock}: a batch is not as before the fades");
        foreach (var e in b.Fb.DrawnElsewhere)
            foreach (var pm in b.Props.MeshesOf(e)) if (pm.Node.MaterialOverride != null) { fails.Add($"left: {xblock} {e.Name}: a fade material left on"); break; }
        // the field left in the middle of a fade
        b.Fade.FadeOutNow(some[0]);
        b.Fade.StepFrame(100);
        Drop(b);
    }

    /// <summary>A trigger hides a prop the camera fade holds: its shadow goes as the trigger's fade starts, and comes back with
    /// the prop.</summary>
    void HeldShadowOfAHidden(string xblock)
    {
        var b = BuildField(xblock);
        b.Fade.ApplyNone();
        b.Props.ApplyShadowLevel(true);   // the shadows of map objects on, whatever the machine's setting
        var e = b.Fb.DrawnElsewhere.FirstOrDefault(x => b.Fade.IsTarget(x)
            && b.Props.MeshesOf(x).Any(m => m.Node.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off && ModelData.IsStandardMaterial(m.Mesh.ActiveMaterial)));
        if (e == null) { fails.Add($"held shadow: {xblock}: no casting prop target"); Drop(b); return; }
        b.Fade.FadeOutNow(e);
        b.Fade.StepFrame(150);
        int held = b.Fade.HeldShadows(e).Count;
        if (held == 0) fails.Add($"held shadow: {xblock} {e.Name}: its fade holds no shadow");
        var fader = new TriggerFade();
        b.Root.AddChild(fader);
        var target = new TriggerFade.Target { Props = b.Props, PropEntity = e };
        fader.FadeEntity(1, target, false, 1f);
        fader._Process(0.5);
        int during = b.Fade.HeldShadows(e).Count;
        if (during > 0) fails.Add($"held shadow: {xblock} {e.Name}: {during} shadows of a prop a trigger hides");
        fader._Process(0.6);
        fader.FadeEntity(1, target, true, 1f);
        fader._Process(1.1);
        if (b.Fade.HeldShadows(e).Count != held) fails.Add($"held shadow: {xblock} {e.Name}: {b.Fade.HeldShadows(e).Count} shadows once it is back, {held} before");
        GD.Print($"field fade check: held shadow: {xblock} {e.Name}: {held} before, {during} while a trigger hides it, {b.Fade.HeldShadows(e).Count} once back");
        Drop(b);
    }

    void Gate()
    {
        var b = BuildField("61000031_me");
        int glass = 0, kept = 0;
        foreach (var (e, draws) in b.Fb.FadeDraws)
        {
            var others = draws.Where(d => !ModelData.IsStandardMaterial(d.Mesh.ActiveMaterial)).ToList();
            if (others.Count == 0) continue;
            var before = others.Select(d => InstanceRows.Transform(d.Mm, d.Index)).ToList();
            b.Fade.FadeOutNow(e);
            glass += others.Count;
            var fading = b.Fade.Fading(e);
            for (int i = 0; i < others.Count; i++)
            {
                if (fading.Contains(others[i])) { fails.Add($"gate: {e.Name} {others[i].Mesh.ActiveMaterial ?? "(no material)"} mesh was faded"); continue; }
                if (InstanceRows.Transform(others[i].Mm, others[i].Index) != before[i]) { fails.Add($"gate: {e.Name} {others[i].Mesh.ActiveMaterial} mesh's own draw was hidden"); continue; }
                kept++;
            }
            if (fading.Count != draws.Count - others.Count) fails.Add($"gate: {e.Name} fades {fading.Count} of its {draws.Count - others.Count} standard meshes");
        }
        GD.Print($"field fade check: gate {glass} non-standard meshes of fade targets on 61000031_me, {kept} kept their draw");
        if (glass == 0) fails.Add("gate: no fade target with a non-standard mesh on 61000031_me");
        Drop(b);
    }

    void Props(string xblock, string model, string kind)
    {
        var b = BuildField(xblock);
        int warmedAtLoad = b.Fade.Warmed;   // before TargetBound, which takes a target's props when the load has not
        var ents = b.Fb.DrawnElsewhere.Where(e => b.Fade.TargetBound(e) != null && (e.Get("NifAsset") ?? "") != "").ToList();
        if (b.PropsWarmed == 0) fails.Add($"warm: {xblock}: WarmProps built no copy of the props' fade passes");
        int taken = 0, tried = 0;
        Cost(b, xblock);
        foreach (var e in ents)
        {
            var bound = b.Fade.TargetBound(e);
            if (bound is not { } bd || bd.Radius < 0) continue;
            var nodes = b.Props.MeshesOf(e);
            if (nodes.Count == 0) continue;
            if (!nodes.Any(m => m.Mesh.Skinned == (kind == "skinned"))) continue;
            tried++;
            // the camera on one side of the prop, the feet on the other, the first ray (feet + RayLow) through its centre
            var dir = new Vector3(0.6f, 0.3f, 0.74f).Normalized();
            var eye = bd.Centre + dir * (bd.Radius + 600);
            feet = bd.Centre - dir * (bd.Radius + 150) - Vector3.Up * 20f;
            cam.Position = eye;
            cam.LookAtFromPosition(eye, bd.Centre, Vector3.Up);
            b.Fade.TestNow();
            var fading = b.Fade.FadingProps(e);
            if (fading.Count == 0) { fails.Add($"{kind}: {xblock} {e.Name}: the test between camera and feet did not take it"); feet = null; break; }
            foreach (var (node, mat) in fading)
                if (node.MaterialOverride != mat) fails.Add($"{kind}: {e.Name}: a faded mesh does not draw its faded passes");
            b.Fade.StepFrame(Past);
            AtFloor(b, e, $"{kind}: {e.Name}");
            TwoPass(b, e, $"{kind}: {e.Name}");
            // the camera turned away: the next test takes nothing, the fade goes back in and ends
            feet = bd.Centre + Vector3.Up * 100000f;
            cam.LookAtFromPosition(eye + Vector3.Up * 200000f, eye + Vector3.Up * 300000f, Vector3.Forward);
            b.Fade.TestNow();
            b.Fade.StepFrame(Past);   // 5/6 back in
            b.Fade.StepFrame(Past);   // over
            if (b.Fade.Holds(e)) fails.Add($"{kind}: {e.Name}: still held after the fade back in");
            foreach (var (node, _) in fading)
                if (GodotObject.IsInstanceValid(node) && node.MaterialOverride != null) fails.Add($"{kind}: {e.Name}: a mesh kept the fade material after the fade back in");
            taken++;
            if (taken == 5) break;
        }
        if (b.Fade.Warmed != warmedAtLoad) fails.Add($"warm: {xblock}: the props' tests built {b.Fade.Warmed - warmedAtLoad} copies the load had not");
        GD.Print($"field fade check: {kind} props on {xblock} ({model}): {ents.Count} targets, {taken} of {tried} tried faded and back, {b.PropsWarmed} prop warm copies at load");
        if (tried == 0) fails.Add($"{kind}: no {kind} animated fade target drawn on {xblock}");
        feet = null;
        Drop(b);
    }

    /// <summary>The camera option's background transparency (BGTransparencyMgr::SetUserFlags @0x140a0d0c0,
    /// bgtransparencymgr.cpp:242-249): off sends a fading-out target back to fade-in at once and the 300 ms test fades
    /// nothing (vfunc_1 returns at flags 0, :380); on again, the test fades as before.</summary>
    /// <summary>The quick fade (the [camera] quick_prop_fade option; PropFadeTiming): out over 150 ms, a turn back in goes on
    /// from the alpha shown (the original's fade-in restarts at the floor), a target fading in turns back out from its alpha
    /// (the original skips it), and the test runs 80 ms after the last while the feet move, 300 ms while still.</summary>
    void QuickFade(Built b)
    {
        b.Fade.ApplyNone();
        b.Fade.StepFrame(Past);
        b.Fade.StepFrame(Past);
        var e = b.Fb.FadeDraws.Where(kv => kv.Value.Any(d => ModelData.IsStandardMaterial(d.Mesh.ActiveMaterial)) && !b.Fade.Holds(kv.Key)).Select(kv => kv.Key).FirstOrDefault();
        if (e == null) { fails.Add("quick: no fade target left that is not held"); return; }
        b.Fade.QuickOn = static () => true;
        try
        {
            feet = null;
            b.Fade.FadeOutNow(e);
            b.Fade.StepFrame(50);
            QuickAt(b, e, 1f - 50f / 150f, "50 ms into its fade-out");
            b.Fade.ApplyNone();
            b.Fade.StepFrame(0);
            QuickAt(b, e, 1f - 50f / 150f, "turned back in after 50 ms out");
            b.Fade.StepFrame(50);
            QuickAt(b, e, 1f - 50f / 150f + 50f / 250f, "50 ms into its turn back in");
            b.Fade.FadeOutNow(e);
            if (b.Fade.Faded != 1) fails.Add($"quick: {e.Name} hit while fading in is not fading out ({b.Fade.Faded} fading out)");
            b.Fade.StepFrame(15);
            QuickAt(b, e, 1f - 50f / 150f + 50f / 250f - 15f / 150f, "15 ms into its turn back out");
            b.Fade.ApplyNone();
            b.Fade.StepFrame(Past);
            b.Fade.StepFrame(Past);
            if (b.Fade.Holds(e)) fails.Add($"quick: {e.Name} still held after its fade back in");
            // a hitch right after the start (one clock step of 250 ms, past the 150 ms timer before any frame showed it) ends
            // at the floor, not opaque
            b.Fade.FadeOutNow(e);
            b.Fade.StepFrame(Past);
            QuickAt(b, e, 0.3f, "a 400 ms frame right after its fade-out started");
            b.Fade.ApplyNone();
            b.Fade.StepFrame(Past);
            b.Fade.StepFrame(Past);

            // the test's timing in 16 ms frames: the feet 3 units on each frame, then still
            var c = DrawCentre(b, e) ?? Vector3.Zero;
            cam.LookAtFromPosition(c + new Vector3(0, 900, 900), c, Vector3.Up);
            feet = c;
            b.Fade.TickFrame(16);
            double t0 = b.Fade.LastTest, walked = double.NaN, still = double.NaN;
            for (int i = 1; i <= 30 && double.IsNaN(walked); i++)
            {
                feet = c + Vector3.Right * (3f * i);
                b.Fade.TickFrame(16);
                if (b.Fade.LastTest > t0) walked = b.Fade.LastTest - t0;
            }
            t0 = b.Fade.LastTest;
            for (int i = 1; i <= 30 && double.IsNaN(still); i++)
            {
                b.Fade.TickFrame(16);
                if (b.Fade.LastTest > t0) still = b.Fade.LastTest - t0;
            }
            GD.Print($"field fade check: quick: next test {walked} ms on while walking, {still} ms while still");
            if (!(walked >= PropFadeTiming.QuickTestMs && walked <= PropFadeTiming.QuickTestMs + 16)) fails.Add($"quick: the test ran {walked} ms after the last while the feet moved, want 80-96");
            if (!(still >= PropFadeTiming.TestMs && still <= PropFadeTiming.TestMs + 16)) fails.Add($"quick: the test ran {still} ms after the last with the view still, want 300-316");
            // flags 0 (the test does nothing): no quick test while the feet move, the 300 ms one keeps its time
            b.Fade.SetUserFlags(0);
            if (b.Fade.Flags == 0)
            {
                t0 = b.Fade.LastTest; double off = double.NaN;
                for (int i = 1; i <= 30 && double.IsNaN(off); i++)
                {
                    feet = c + Vector3.Right * (90f + 3f * i);
                    b.Fade.TickFrame(16);
                    if (b.Fade.LastTest > t0) off = b.Fade.LastTest - t0;
                }
                GD.Print($"field fade check: quick: flags 0: next test {off} ms on while walking");
                if (!(off >= PropFadeTiming.TestMs && off <= PropFadeTiming.TestMs + 16)) fails.Add($"quick: flags 0: the test ran {off} ms after the last while the feet moved, want 300-316");
            }
            b.Fade.SetUserFlags(1);
        }
        finally
        {
            b.Fade.QuickOn = null;
            feet = null;
            b.Fade.ApplyNone();
            b.Fade.StepFrame(Past);
            b.Fade.StepFrame(Past);
            cam.Transform = Transform3D.Identity;
        }
    }

    void QuickAt(Built b, FieldEntity e, float want, string when)
    {
        var mats = b.Fade.FadeMaterials(e);
        if (mats.Count == 0) { fails.Add($"quick: {e.Name} not held {when}"); return; }
        foreach (var (mat, mesh) in mats)
            if (Math.Abs(Alpha(mat) - mesh.MaterialAlpha * want) > 1e-4f)
            { fails.Add($"quick: {e.Name} at {Alpha(mat):0.####} {when}, not {mesh.MaterialAlpha * want:0.####}"); return; }
    }

    /// <summary>The smooth camera collision option's casts go on through a point <see cref="FieldFade.Holds(Vector3)"/> takes:
    /// a target's draw centre is held with the flags on, not with them off (nothing fades then) nor while the target's
    /// Transparency is off now (a broken vibrate object stays solid).</summary>
    void PullThrough(Built b)
    {
        b.Fade.SetUserFlags(1);
        Vector3? at = null;
        foreach (var e in b.Fb.FadeDraws.Keys)
            if (DrawCentre(b, e) is { } c && b.Fade.Holds(c)) { at = c; break; }
        if (at is not { } p) { fails.Add("pull through: no fade target's draw centre is held on 02000110_bf"); return; }
        b.Fade.SetUserFlags(0);
        if (b.Fade.Holds(p)) fails.Add("pull through: a point is held with the background transparency off");
        b.Fade.SetUserFlags(1);
        var live = b.Fade.LiveTransparency;
        b.Fade.LiveTransparency = _ => false;
        if (b.Fade.Holds(p)) fails.Add("pull through: a point is held in targets whose Transparency is off");
        b.Fade.LiveTransparency = live;
        if (!b.Fade.Holds(p)) fails.Add("pull through: the point is not held again with the flags on");
    }

    void UserFlags(Built b)
    {
        var std = b.Fb.FadeDraws.Where(kv => kv.Value.Any(d => ModelData.IsStandardMaterial(d.Mesh.ActiveMaterial))).Select(kv => kv.Key).ToList();
        var e0 = std.FirstOrDefault();
        if (e0 == null) { fails.Add("user flags: no fade target on 02000110_bf"); return; }
        b.Fade.FadeOutNow(e0);
        int before = b.Fade.Faded;
        b.Fade.SetUserFlags(0);
        if (before == 0 || b.Fade.Faded != 0 || b.Fade.Flags != 0) fails.Add($"user flags: off left {b.Fade.Faded} of {before} fading out (flags {b.Fade.Flags})");
        b.Fade.StepFrame(Past);
        b.Fade.StepFrame(Past);
        // the low ray (feet + RayLow up, towards the eye) through a target's draw centre, the camera beyond it looking at
        // that centre: the test finds the target between them. A box centre can be hollow (an arch), so the first few
        // targets are tried until one is hit with the flags on; with them off, none may be.
        var up = new Vector3(0, 1, 1).Normalized();
        int off = 0, on = 0, tried = 0;
        FieldEntity aimed = null;
        foreach (var e in std)
        {
            if (DrawCentre(b, e) is not { } c || b.Fade.TargetBound(e) is not { Radius: >= 0 } bound) continue;
            if (++tried > 20) break;
            var low = c - up * (bound.Radius + 50);
            feet = low - Vector3.Up * FieldFade.RayLow;
            cam.LookAtFromPosition(c + up * (bound.Radius + 900), c, Vector3.Up);
            b.Fade.SetUserFlags(0);
            b.Fade.TestNow();
            off += b.Fade.Faded;
            b.Fade.SetUserFlags(1);
            b.Fade.TestNow();
            on = b.Fade.Faded;
            if (on > 0) { aimed = b.Fade.Holds(e) ? e : null; break; }
        }
        GD.Print($"field fade check: user flags: off {off} fading, on {on} fading ({tried} targets aimed at)");
        if (off != 0 || on == 0) fails.Add($"user flags: the test faded {off} with the flags off and {on} with them on ({tried} targets aimed at)");
        Live(b, aimed);
        GuideRays(b, aimed);
        feet = null;
        b.Fade.SetUserFlags(0);   // all back in and over, so the settle cases start from nothing held
        b.Fade.StepFrame(Past);
        b.Fade.StepFrame(Past);
        b.Fade.SetUserFlags(1);
    }

    /// <summary>The live Transparency (bgtransparencymgr.cpp:498-500): with the aimed target's flag off a test starts no fade
    /// of it, with no live value (the map's) it fades, and a fade already running goes on when the flag goes off.</summary>
    void Live(Built b, FieldEntity aimed)
    {
        if (aimed == null) { fails.Add("live: the aimed target was not the one faded"); return; }
        void AllBack()
        {
            b.Fade.SetUserFlags(0);
            b.Fade.StepFrame(Past);
            b.Fade.StepFrame(Past);
            b.Fade.SetUserFlags(1);
        }
        AllBack();
        b.Fade.LiveTransparency = e => e == aimed ? false : null;
        b.Fade.TestNow();
        bool offHeld = b.Fade.Holds(aimed);
        b.Fade.LiveTransparency = null;
        b.Fade.TestNow();
        bool mapHeld = b.Fade.Holds(aimed);
        b.Fade.LiveTransparency = e => e == aimed ? false : null;
        b.Fade.TestNow();
        bool runningHeld = b.Fade.Holds(aimed) && b.Fade.FadeMaterials(aimed).Count > 0;
        b.Fade.LiveTransparency = null;
        GD.Print($"field fade check: live: {aimed.Name} flag off {offHeld}, map value {mapHeld}, running then off {runningHeld}");
        if (offHeld || !mapHeld || !runningHeld)
            fails.Add($"live: {aimed.Name}: held with the flag off {offHeld} (want False), with the map value {mapHeld} (want True), a running fade after the flag went off {runningHeld} (want True)");
        AllBack();
    }

    /// <summary>The own construction guide's rays (m_set20 holds it beside the player, cubecraft_1.cpp:787-790): with the
    /// feet moved aside the aimed target is not faded; the shown guide fades it where either of its rays (20 below and 50 above
    /// it, cubecraft_1.cpp:515-516) starts at the feet's low ray; a hidden guide (null) does not.</summary>
    void GuideRays(Built b, FieldEntity aimed)
    {
        var (gl, gh) = FieldFade.GuideRayStarts(Vector3.Zero);
        if (gl != new Vector3(0, -20, 0) || gh != new Vector3(0, 50, 0))
            fails.Add($"guide: its rays start at {gl.Y} and {gh.Y} above it (want -20 and 50)");
        if (aimed == null || feet is not { } at || b.Fade.TargetBound(aimed) is not { Radius: >= 0 } bound) { fails.Add("guide: no aimed target"); return; }
        void AllBack()
        {
            b.Fade.SetUserFlags(0);
            b.Fade.StepFrame(Past);
            b.Fade.StepFrame(Past);
            b.Fade.SetUserFlags(1);
        }
        AllBack();
        feet = at + Vector3.Right * (bound.Radius + 3000);
        b.Fade.Guide = null;
        b.Fade.TestNow();
        bool aside = b.Fade.Holds(aimed);
        AllBack();
        // the guide where its low ray, then its high ray, starts at the feet's low ray (the ray aimed at the target)
        var lowAt = at + Vector3.Up * (FieldFade.RayLow - FieldFade.GuideRayLow);
        var highAt = at + Vector3.Up * (FieldFade.RayLow - FieldFade.GuideRayHigh);
        b.Fade.Guide = () => lowAt;
        b.Fade.TestNow();
        bool shown = b.Fade.Holds(aimed);
        AllBack();
        b.Fade.Guide = () => highAt;
        b.Fade.TestNow();
        shown &= b.Fade.Holds(aimed);
        AllBack();
        b.Fade.Guide = () => null;
        b.Fade.TestNow();
        bool hidden = b.Fade.Holds(aimed);
        b.Fade.Guide = null;
        feet = at;
        GD.Print($"field fade check: guide: {aimed.Name} feet aside {aside}, guide shown {shown}, guide hidden {hidden}");
        if (aside || !shown || hidden)
            fails.Add($"guide: {aimed.Name}: held with the feet aside {aside} (want False), with the shown guide's low or high ray on the feet's low ray {shown} (want True), with the guide hidden {hidden} (want False)");
        AllBack();
    }

    /// <summary>Aims the camera so the low ray meets the entity's draw centre (as <see cref="UserFlags"/>); false: it has no
    /// drawn standard mesh or bound.</summary>
    bool Aim(Built b, FieldEntity e)
    {
        if (DrawCentre(b, e) is not { } c || b.Fade.TargetBound(e) is not { Radius: >= 0 } bound) return false;
        var up = new Vector3(0, 1, 1).Normalized();
        var low = c - up * (bound.Radius + 50);
        feet = low - Vector3.Up * FieldFade.RayLow;
        cam.LookAtFromPosition(c + up * (bound.Radius + 900), c, Vector3.Up);
        return true;
    }

    /// <summary>The live Transparency from the session's vibrate objects: a break clears it (no new fade of the object), the
    /// return sets it again (it fades again).</summary>
    void VibrateLive()
    {
        foreach (var xblock in new[] { "02000027_in", "02000034_in", "02000016_bf", "02000029_bf" })
        {
            var b = BuildField(xblock);
            var v = new Ms2.Ui.FieldVibrates { SceneGravity = () => null, Random01 = () => 0.5f, RandomBit = () => 1 };
            v.AttachField(b.Map.Entities, 0);
            b.Fade.LiveTransparency = v.TransparencyOf;
            void AllBack()
            {
                b.Fade.SetUserFlags(0);
                b.Fade.StepFrame(Past);
                b.Fade.StepFrame(Past);
                b.Fade.SetUserFlags(1);
            }
            foreach (var e in b.Fb.FadeDraws.Keys.ToList())
            {
                if (!e.Bool("Transparency") || e.Number("resetTimer") <= 0 || v.Find(e.Raw?.Id?.ToLowerInvariant()) == null || !Aim(b, e)) continue;
                AllBack();
                b.Fade.TestNow();
                bool rest = b.Fade.Holds(e);
                if (!rest) continue;
                AllBack();
                var p = e.Position;
                var cast = new Ms2.Net.Packets.Vibrate(0, e.Raw.Id.ToLowerInvariant(), 1, 70000065, 1, 0, 0,
                    new Ms2.Net.Packets.Vector3S((short)(p.X + 100), (short)p.Y, (short)p.Z), 1, "", "", 0);
                var outcome = v.Apply(cast, 1_000_000, 1000);
                b.Fade.TestNow();
                bool broken = b.Fade.Holds(e);
                AllBack();
                uint end = 1000 + (uint)e.Number("brokenTick") + (uint)e.Number("resetTimer") + 2000;
                for (uint t = 1000; t <= end; t += 100) v.Update(t);
                b.Fade.TestNow();
                bool back = b.Fade.Holds(e);
                b.Fade.LiveTransparency = null;
                GD.Print($"field fade check: vibrate live: {xblock} {e.Raw.Id}: {outcome}, held at rest {rest}, broken {broken}, returned {back}");
                if (outcome != Ms2.Ui.FieldVibrates.Outcome.Broke || broken || !back)
                    fails.Add($"vibrate live: {xblock} {e.Raw.Id}: cast {outcome} (want Broke), held broken {broken} (want False), after the return {back} (want True)");
                feet = null;
                Drop(b);
                return;
            }
            feet = null;
            Drop(b);
        }
        fails.Add("vibrate live: no field had a breakable Transparency vibrate fade target the camera fades");
    }

    /// <summary>The 300 ms test's cost on the field (printed, MS2_FADE_COST=1): the camera over the field's middle, the feet below it.</summary>
    void Cost(Built b, string xblock)
    {
        if (System.Environment.GetEnvironmentVariable("MS2_FADE_COST") != "1") return;
        var all = b.Fb.FadeDraws.Keys.Concat(b.Fb.DrawnElsewhere).Select(e => b.Fade.TargetBound(e)).Where(x => x is { Radius: >= 0 }).Select(x => x.Value.Centre).ToList();
        if (all.Count == 0) return;
        var mid = all.Aggregate(Vector3.Zero, (s, c) => s + c) / all.Count;
        feet = mid;
        cam.LookAtFromPosition(mid + new Vector3(0, 900, 900), mid, Vector3.Up);
        for (int i = 0; i < 20; i++) b.Fade.TestNow();
        const int n = 300;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < n; i++) b.Fade.TestNow();
        sw.Stop();
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        GD.Print($"field fade check: cost {xblock}: test {sw.Elapsed.TotalMilliseconds * 1000 / n:0.0} us, {bytes / n} B per test, {b.Fade.Faded} fading");
        // with the own construction guide shown beside the feet: its two rays per target on top
        var guideAt = mid + Vector3.Right * 300f;
        b.Fade.Guide = () => guideAt;
        for (int i = 0; i < 20; i++) b.Fade.TestNow();
        bytes = GC.GetAllocatedBytesForCurrentThread();
        sw.Restart();
        for (int i = 0; i < n; i++) b.Fade.TestNow();
        sw.Stop();
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        b.Fade.Guide = null;
        GD.Print($"field fade check: cost {xblock} with a guide: test {sw.Elapsed.TotalMilliseconds * 1000 / n:0.0} us, {bytes / n} B per test, {b.Fade.Faded} fading");
        b.Fade.Release(null);
        feet = null;
    }

    /// <summary>A reed target on 52000094_qd with one mesh taken out of the tree before the props are warmed: its outer
    /// sphere is not built on each test (the bones would be read there and again in Refresh), and is built once the mesh is back.</summary>
    void OutOfTree()
    {
        Node3D taken = null; Node parent = null;
        var b = BuildField("52000094_qd", x =>
        {
            foreach (var e in x.Fb.DrawnElsewhere)
            {
                if (!x.Fade.IsTarget(e)) continue;
                var nodes = x.Props.MeshesOf(e);
                if (nodes.Count == 0 || !GodotObject.IsInstanceValid(nodes[0].Node)) continue;
                taken = nodes[0].Node; parent = taken.GetParent();
                parent.RemoveChild(taken);
                return;
            }
        });
        if (taken == null) { fails.Add("tree: no prop target on 52000094_qd"); Drop(b); return; }
        cam.LookAtFromPosition(new Vector3(0, 0, 1000), Vector3.Zero, Vector3.Up);
        feet = Vector3.Zero;
        int built = b.Fade.OuterBuilds;
        for (int i = 0; i < 3; i++) b.Fade.TestNow();
        if (b.Fade.OuterBuilds != built) fails.Add($"tree: {b.Fade.OuterBuilds - built} outer spheres built in 3 tests with a mesh out of the tree, want 0");
        parent.AddChild(taken);
        b.Fade.TestNow();
        b.Fade.TestNow();
        if (b.Fade.OuterBuilds != built + 1) fails.Add($"tree: {b.Fade.OuterBuilds - built} outer spheres built once the mesh is back, want 1");
        GD.Print($"field fade check: tree: outer spheres {built} at load, {b.Fade.OuterBuilds - built} after the mesh came back");
        feet = null;
        Drop(b);
    }

    /// <summary>The fade's triangles of every fade draw's and prop target's mesh against Mesh.GetFaces (a headless mesh keeps
    /// its arrays), with no read back by ModelBuilder.Faces.</summary>
    void FacesFromModel(string xblock)
    {
        var b = BuildField(xblock);
        var meshes = new HashSet<Mesh>();
        foreach (var (_, draws) in b.Fb.FadeDraws)
            foreach (var d in draws) if (d.Mm.Mesh != null) meshes.Add(d.Mm.Mesh);
        int props = 0;
        foreach (var e in b.Fb.DrawnElsewhere)
            if (b.Fade.IsTarget(e))
                foreach (var pm in b.Props.MeshesOf(e))
                    if (GodotObject.IsInstanceValid(pm.Node) && pm.Node.Mesh != null && meshes.Add(pm.Node.Mesh)) props++;
        int readBack = ModelBuilder.FacesReadBack, tris = 0, bad = 0;
        foreach (var mesh in meshes)
        {
            var mine = ModelBuilder.Faces(mesh);
            var theirs = mesh.GetFaces();
            tris += mine.Length / 3;
            if (mine.Length != theirs.Length) { if (bad++ == 0) fails.Add($"faces: {xblock}: a mesh gives {mine.Length} vertices, GetFaces {theirs.Length}"); continue; }
            for (int i = 0; i < mine.Length; i++)
                if (mine[i] != theirs[i]) { if (bad++ == 0) fails.Add($"faces: {xblock}: vertex {i} is {mine[i]}, GetFaces {theirs[i]}"); break; }
        }
        if (bad > 1) fails.Add($"faces: {xblock}: {bad} of {meshes.Count} meshes differ from GetFaces");
        if (ModelBuilder.FacesReadBack != readBack) fails.Add($"faces: {xblock}: {ModelBuilder.FacesReadBack - readBack} of {meshes.Count} meshes read back");
        if (meshes.Count == 0 || xblock != "02000110_bf" && props == 0) fails.Add($"faces: {xblock}: {meshes.Count} meshes, {props} of prop targets");
        GD.Print($"field fade check: faces: {xblock}: {meshes.Count} meshes ({props} of prop targets), {tris} triangles, as GetFaces");
        Drop(b);
    }

    void Drop(Built b)
    {
        RemoveChild(b.Root);
        b.Root.QueueFree();
    }

    public override void _Ready()
    {
        try
        {
            packs = PackSet.Shared(Settings.DataDir);
            builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
            cam = new Camera3D { Far = 1000000f, Near = 1f };
            AddChild(cam);
            cam.MakeCurrent();
        }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    public override void _Process(double delta)
    {
        if (done) return;
        done = true;
        if (fails.Count == 0)
            foreach (var step in new Action[] { () => Strength("02000355_bf", 0f), () => Strength("52000138_qd", 0.0001f), () => Strength("82000006_survival", 0.7f),
                () => NothingLeft("02000161_bf"), () => HeldShadowOfAHidden("52000094_qd"), Settle, Gate, VibrateLive,
                () => Props("52000094_qd", "he_fi_nature_reed_a02", "skinned"),
                () => Props("02000161_bf", "clockwork", "rigid"), OutOfTree,
                () => FacesFromModel("02000110_bf"), () => FacesFromModel("52000094_qd"), () => FacesFromModel("02000161_bf") })
                try { step(); }
                catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"field fade check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
