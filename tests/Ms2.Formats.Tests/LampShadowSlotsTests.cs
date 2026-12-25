using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Which raster night lamps cast a real shadow (<see cref="LampShadowSlots"/>): the ones lighting the focus most,
/// a slot changing hands only by fading out and then in, a near tie kept, nothing allocated per step.</summary>
public class LampShadowSlotsTests
{
    const float Dt = 1f / 60f;

    // a lamp 300 units up at x (y-up), lit parts 30 units round, reaching 400
    static LampGrid.Light Lamp(double x, double z = 0, float emit = 0.5f) =>
        new(new Vec3(x, 300, z), 400, emit, emit * 0.5f, 0f, 30);

    static Vec3 Ground(double x, double z = 0) => new(x, 0, z);

    static void Run(LampShadowSlots s, IReadOnlyList<LampGrid.Light> lights, Vec3 focus, int steps)
    {
        for (int i = 0; i < steps; i++) s.Step(lights, focus, Dt);
    }

    [Test]
    public void TakesTheLampsLightingTheFocusMost()
    {
        var lights = Enumerable.Range(0, 10).Select(i => Lamp(i * 100)).ToList();
        var s = new LampShadowSlots(3);
        Run(s, lights, Ground(420), 120);
        Assert.That(s.Lamp.OrderBy(i => i), Is.EqualTo(new[] { 3, 4, 5 }), "the three nearest to x 420");
        Assert.That(s.Fade, Is.All.EqualTo(1f));

        // a brighter lamp a little farther wins over a dim one nearer
        var mixed = new List<LampGrid.Light> { Lamp(0, emit: 0.05f), Lamp(150, emit: 2f) };
        var one = new LampShadowSlots(1);
        Run(one, mixed, Ground(0), 120);
        Assert.That(one.Lamp[0], Is.EqualTo(1));

        // nothing in reach: no slot taken
        var far = new LampShadowSlots(2);
        Run(far, lights, Ground(5000, 5000), 10);
        Assert.That(far.Lamp, Is.All.EqualTo(-1));
        Assert.That(new LampShadowSlots(0).Step(lights, Ground(0), Dt), Is.False, "no slots, nothing to do");
    }

    [Test]
    public void ASlotChangesHandsByFadingOutThenIn()
    {
        var lights = new List<LampGrid.Light> { Lamp(0), Lamp(1000) };
        var s = new LampShadowSlots(1);
        Run(s, lights, Ground(0), 60);
        Assert.That((s.Lamp[0], s.Fade[0]), Is.EqualTo((0, 1f)));

        // the focus jumps to the other lamp: the shadow of lamp 0 fades out over FadeSeconds, then lamp 1's fades in
        float max = Dt / LampShadowSlots.FadeSeconds + 1e-5f;
        int lamp = s.Lamp[0];
        float fade = s.Fade[0];
        int frames = 0;
        while (!(s.Lamp[0] == 1 && s.Fade[0] == 1f) && frames++ < 600)
        {
            s.Step(lights, Ground(1000), Dt);
            if (s.Lamp[0] != lamp)
            {
                Assert.That(fade, Is.LessThanOrEqualTo(max), $"frame {frames}: lamp {lamp} left its slot at fade {fade}");
                Assert.That(s.Fade[0], Is.LessThanOrEqualTo(max), $"frame {frames}: lamp {s.Lamp[0]} took the slot at fade {s.Fade[0]}");
            }
            else Assert.That(Math.Abs(s.Fade[0] - fade), Is.LessThanOrEqualTo(max), $"frame {frames}: lamp {lamp} jumped {fade} -> {s.Fade[0]}");
            lamp = s.Lamp[0];
            fade = s.Fade[0];
        }
        Assert.That((s.Lamp[0], s.Fade[0]), Is.EqualTo((1, 1f)));
        float fadeFrames = LampShadowSlots.FadeSeconds / Dt;
        Assert.That(frames, Is.InRange(2 * fadeFrames - 2, 2 * fadeFrames + 4), "out, then in, one fade each");
    }

    [Test]
    public void KeepsANearTieWithoutSwapping()
    {
        // two equal lamps, the focus wandering about the middle: the held one keeps its slot
        var lights = new List<LampGrid.Light> { Lamp(-100), Lamp(100) };
        var s = new LampShadowSlots(1);
        Run(s, lights, Ground(-10), 60);
        Assert.That(s.Lamp[0], Is.EqualTo(0));
        for (int i = 0; i < 600; i++)
        {
            s.Step(lights, Ground(15 * Math.Sin(i * 0.05)), Dt);
            Assert.That((s.Lamp[0], s.Fade[0]), Is.EqualTo((0, 1f)), $"frame {i}");
        }

        // well past the other lamp it does give the slot up
        Run(s, lights, Ground(160), 120);
        Assert.That((s.Lamp[0], s.Fade[0]), Is.EqualTo((1, 1f)));
    }

    [Test]
    public void AStepAllocatesNothing()
    {
        var rnd = new Random(7);
        var lights = Enumerable.Range(0, 200).Select(_ => Lamp(rnd.NextDouble() * 4000, rnd.NextDouble() * 4000)).ToList();
        IReadOnlyList<LampGrid.Light> view = lights;
        var s = new LampShadowSlots(8);
        for (int i = 0; i < 200; i++) s.Step(view, Ground(i * 10, i * 10), Dt);
        // the least of five runs: the thread's counter can jump once by a few bytes with nothing allocated by the code under
        // test (24 B in one Release run, as the loop tiered up); an allocation in Step is in every run
        long used = long.MaxValue;
        for (int r = 0; r < 5; r++)
        {
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 2000; i++) s.Step(view, Ground(2000 + 1500 * Math.Sin(i * 0.01), 2000 + 1500 * Math.Cos(i * 0.013)), Dt);
            used = Math.Min(used, GC.GetAllocatedBytesForCurrentThread() - b0);
        }
        Assert.That(used, Is.LessThanOrEqualTo(0), "2000 steps over 200 lamps");
    }

    [Test]
    public void TheLightsColourCodesItsLampAndShare()
    {
        foreach (int id in new[] { 0, 1, 127, LampGrid.MaxLamps - 1 })
            foreach (float fade in new[] { 0f, 0.25f, 1f })
                foreach (float energy in new[] { 0.05f, 1f, 7.3f })
                {
                    var (r, g, b) = LampShadowSlots.Code(id, fade);
                    var (got, share) = LampShadowSlots.Decode(r * energy, g * energy, b * energy);
                    Assert.That(got, Is.EqualTo(id), $"lamp {id} fade {fade} energy {energy}");
                    Assert.That(share, Is.EqualTo(fade).Within(1e-5f), $"lamp {id} fade {fade} energy {energy}");
                }
        Assert.That(LampShadowSlots.Decode(0f, 0f, 0f).Id, Is.EqualTo(-1), "no colour, no lamp");

        // light() decodes it as Decode does
        string shader = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("shaders", "field_lit.gdshader"));
        foreach (var line in new[] { "float rg = lc.r + lc.g;", "int id = rg > 0.0 ? int(lc.r / rg * 256.0) : -1;", "* (lc.b / rg) * taken);" })
            Assert.That(shader, Does.Contain(FieldLightShaderMirrorTests.Flat(line)), line);
    }

    // light()'s shadowed share of a lamp's grid light (field_lit.gdshader): seen (the grid's own-model shut-in) times the
    // omni window w^2 less the engine's ATTENUATION, w^2 times the map's shadow (1 open, 0 shadowed), never below 0
    static double Lost(double seen, double w, double shadow) => seen * Math.Max(w * w - w * w * shadow, 0);

    [Test]
    public void ALampsShadowTakesOnlyItsOwnGridLightAway()
    {
        string shader = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("shaders", "field_lit.gdshader"));
        string line = "* seen * max(w * w - ATTENUATION, 0.0) *";
        Assert.That(shader, Does.Contain(FieldLightShaderMirrorTests.Flat(line)), line);
        Assert.That(shader, Does.Contain(FieldLightShaderMirrorTests.Flat("max(lamp_add - lost, vec3(0.0))")));

        const double w = 0.8;
        // open both ways: nothing lost; behind a wall: all the grid gave
        Assert.That(Lost(1, w, 1), Is.EqualTo(0));
        Assert.That(Lost(1, w, 0), Is.EqualTo(w * w).Within(1e-12));
        // shut in by its own model (seen 0), which casts no map shadow (open): nothing taken and nothing given back, where
        // the map in place of the window (seen * w^2 - ATTENUATION) gave w^2 back and lit the surface past the grid
        Assert.That(Lost(0, w, 1), Is.EqualTo(0));
        Assert.That(0 * w * w - w * w * 1, Is.LessThan(0), "the unclamped form adds light");
        // half shut in and behind a wall: no more than the grid gave
        Assert.That(Lost(0.5, w, 0), Is.EqualTo(0.5 * w * w).Within(1e-12));
    }

    [Test]
    public void TheMapsPairOnlyWithTheFieldsStaticBatches()
    {
        // The engine marks an omni's shadow dirty in every frame a shadow caster its cull mask pairs with moves
        // (RendererSceneCull::_update_instance), and a dirty map redraws its six faces: with the default masks every
        // animated character, NPC and prop under a slot's lamp redrew the map each frame (night, 1920x1080, six slots:
        // 1.4-4.3 ms). The omnis light and take shadows from the static layer only, which only the static batches carry.
        string Flat(string s) => FieldLightShaderMirrorTests.Flat(s);
        string shadows = Flat(FieldLightShaderMirrorTests.GameFile("scripts", "LampShadows.cs"));
        string builder = Flat(FieldLightShaderMirrorTests.GameFile("scripts", "FieldBuilder.cs"));
        Assert.That(shadows, Does.Contain(Flat("LightCullMask = StaticLayer,")));
        Assert.That(shadows, Does.Contain(Flat("ShadowCasterMask = StaticLayer,")));
        Assert.That(shadows, Does.Contain(Flat("public const uint StaticLayers = 1u | StaticLayer;")));
        // the drawn copies (opaque cells, blended objects, their per-object form) and the casters carry it
        foreach (string line in new[]
        {
            "var node = new MultiMeshInstance3D { Name = $\"{name}_c{c}\", Multimesh = mm, Layers = LampShadows.StaticLayers | Field.KeyLit(mesh),",
            "var node = new MultiMeshInstance3D { Name = $\"{ents[0].ModelName}{mi++}\", Multimesh = mm, Layers = LampShadows.StaticLayers | Field.KeyLit(mesh),",
            "var on = new MultiMeshInstance3D { Name = $\"{ents[0].ModelName}{mi}_o{k}\", Multimesh = om, Layers = LampShadows.StaticLayers | Field.KeyLit(mesh),",
            "Layers = ownShadowFree ? 1u : LampShadows.StaticLayers,",
        })
            Assert.That(builder, Does.Contain(Flat(line)), line);
        // nothing else in the game takes the layer: a mover carrying it would pair again
        string scripts = null;
        for (var dir = new System.IO.DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null && scripts == null; dir = dir.Parent)
            if (System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "game", "scripts", "Field.cs"))) scripts = System.IO.Path.Combine(dir.FullName, "game", "scripts");
        Assert.That(scripts, Is.Not.Null, "game/scripts not found above the test directory");
        foreach (string file in System.IO.Directory.GetFiles(scripts, "*.cs", System.IO.SearchOption.AllDirectories))
        {
            string name = System.IO.Path.GetFileName(file);
            if (name is "LampShadows.cs" or "FieldBuilder.cs") continue;
            Assert.That(System.IO.File.ReadAllText(file), Does.Not.Contain("StaticLayer"), name);
        }
    }

    [Test]
    public void TheShadowAtlasHoldsEverySlotInOneSize()
    {
        // With the engine's default quadrants (4, 4, 16, 64 slots) only four omnis get the size their coverage asks for and
        // a fifth takes another's slots every 500 ms (LightStorage::shadow_atlas_update_light), redrawing both cube maps:
        // Ellinia's five slots drew 523 shadow draws a frame against 289 with the maps off, with no light moving.
        string Flat(string s) => FieldLightShaderMirrorTests.Flat(s);
        string shadows = Flat(FieldLightShaderMirrorTests.GameFile("scripts", "LampShadows.cs"));
        string settings = FieldLightShaderMirrorTests.GameFile("scripts", "Settings.cs");
        foreach (string line in new[]
        {
            "const Viewport.PositionalShadowAtlasQuadrantSubdiv AtlasQuadrant = Viewport.PositionalShadowAtlasQuadrantSubdiv.Subdiv4;",
            "public const int OmnisPerQuadrant = 2;",
            "for (int q = 0; q < 4; q++) vp.SetPositionalShadowAtlasQuadrantSubdiv(q, AtlasQuadrant);",
            "for (int q = 0; q < 4; q++) atlasOf.SetPositionalShadowAtlasQuadrantSubdiv(q, atlasBefore[q]);",
        })
            Assert.That(shadows, Does.Contain(Flat(line)), line);
        // four slots a quadrant: two omnis (two neighbouring slots each), four quadrants
        var max = System.Text.RegularExpressions.Regex.Match(settings, @"MaxLampShadows = (\d+)");
        Assert.That(max.Success, Is.True, "Settings.MaxLampShadows");
        Assert.That(4 * (4 / 2), Is.GreaterThanOrEqualTo(int.Parse(max.Groups[1].Value)));
    }

    [Test]
    public void TheGameLeavesTheLampsOwnModelsOutAndPaysNothingByDay()
    {
        string Flat(string s) => FieldLightShaderMirrorTests.Flat(s);
        string shadows = Flat(FieldLightShaderMirrorTests.GameFile("scripts", "LampShadows.cs"));
        string builder = Flat(FieldLightShaderMirrorTests.GameFile("scripts", "FieldBuilder.cs"));
        string field = Flat(FieldLightShaderMirrorTests.GameFile("scripts", "Field.cs"));
        foreach (var (text, line) in new[]
        {
            // the maps see every static caster but the lamps' own models, whose shut-in the grid light holds
            (builder, "Layers = ownShadowFree ? 1u : LampShadows.StaticLayers, MaterialOverride = caster,"),
            (builder, "if (!traced) foreach (var (m, _) in me.Meshes) OwnShadowFree.Add(m);"),
            // no light, no map: by day, under the path tracer, with no shadow casters built or the option off
            (shadows, "if (FieldLights.LampDim <= 0f && !Warm || field.PathTraced || focus is not Vector3 g)"),
            (field, "if (lampGrid != null && fb.CastsShadows && fb.RtCasters == null && Settings.LampShadows > 0)"),
        })
            Assert.That(text, Does.Contain(Flat(line)), line);
    }

    /// <summary>The lamp-shadow form's pipelines compile under the warm-up's cover: with a field with lamp shadows the
    /// warm-up settles a second time with every field material in that form and the omnis shown (LampShadows.Warm holds both
    /// by day), and every way it ends puts the form back to the lamps' own.</summary>
    [Test]
    public void TheWarmUpCompilesTheLampShadowForm()
    {
        string Flat(string s) => FieldLightShaderMirrorTests.Flat(s);
        string shadows = Flat(FieldLightShaderMirrorTests.GameFile("scripts", "LampShadows.cs"));
        string warm = Flat(FieldLightShaderMirrorTests.GameFile("scripts", "PipelineWarmup.cs"));
        foreach (var (text, line) in new[]
        {
            (shadows, "internal static bool Warm, InTree;"),
            (shadows, "bool lampForm = (FieldLights.LampDim > 0f || Warm) && !field.PathTraced;"),
            (shadows, "ModelBuilder.StepLampShadowForm(lampForm && (Warm || FieldLights.LampDim > FaintLamps) ? int.MaxValue : FormStep);"),
            (shadows, "if (FieldLights.LampDim <= 0f && !Warm || field.PathTraced || focus is not Vector3 g)"),
            (shadows, "InTree = true;"),
            (shadows, "InTree = false; ModelBuilder.LampShadowForm = false;"),
            (warm, "if (!lampPass && LampShadows.InTree) {"),
            (warm, "lampPass = true; firstCompiling = wait.Compiling; LampShadows.Warm = true; ModelBuilder.LampShadowForm = true; ModelBuilder.StepLampShadowForm(int.MaxValue); wait.Restart(); settleSince = System.Diagnostics.Stopwatch.GetTimestamp(); return; } settled = true;"),
            (warm, "void Finish(string note, bool stamp = true) { finished = true;"),
            (warm, "LampShadows.Warm = false; ModelBuilder.LampShadowForm = false; ModelBuilder.StepLampShadowForm(int.MaxValue);"),
        })
            Assert.That(text, Does.Contain(Flat(line)), line);
        // every way out goes through Finish (the one ChangeSceneToFile(next) is its)
        Assert.That(warm.IndexOf("ChangeSceneToFile(next)", StringComparison.Ordinal), Is.EqualTo(warm.LastIndexOf("ChangeSceneToFile(next)", StringComparison.Ordinal)));
        Assert.That(warm.IndexOf("ChangeSceneToFile(next)", StringComparison.Ordinal), Is.GreaterThan(warm.IndexOf("void Finish(", StringComparison.Ordinal)));
    }
}
