using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/preview_furniture_light.tscn) of the light on a furnishing shown in a window (the item preview, the Merat
/// market: <see cref="Ui.CubeAvatarView"/>). A model view attaches its own white directional and ambient light, dimmer 0.9,
/// and no field light (UIModelView::vfunc_14 @0x140e67f80, uimodelview.cpp:292-316). On the house map, for preset items that
/// cover every form of the field shader the presets draw in, and an actor preset:
/// - the picture does not change with the field's light (a bright day; a dark night with height fog, night glow and tone);
/// - it is the picture the field's own form gives in a world with that pair as its sun and ambient;
/// - no mesh preset's window compiles a shader form: the field load's warm-up made them all.
/// Needs a display, MS2_DATA and MS2_NIFXML. PREVIEW_OUT: a folder for the pictures. Quits with 0 when every check holds, else 1.
/// </summary>
public partial class PreviewFurnitureLightCheck : Node3D
{
    const string MapName = "62000000_UGC";
    const int Px = 300;
    /// <summary>The largest mean difference over the model's pixels (of 1).</summary>
    const float Same = 2f / 255f;
    static readonly int[] ActorItems = { 50400040 };
    static readonly Regex Defines = new(@"#define (BLEND|ADD|SHELL|SHIMMER|FADE|CULL_NONE|CULL_FRONT)\b");
    readonly List<string> fails = new();

    static void Set(string name, Variant v) => RenderingServer.GlobalShaderParameterSet(name, v);

    static void FieldLight(Vector3 ambient, Vector3 sun, Vector3 dir, float shadow, Vector3 hfog, float nightGlow, Vector3 tone)
    {
        Set("ms2_ambient", ambient);
        Set("ms2_sun_color", sun);
        Set("ms2_sun_ambient", Vector3.Zero);
        Set("ms2_sun_specular", sun);
        Set("ms2_sun_dir", dir.Normalized());
        Set("ms2_sun_shadow", shadow);
        Set("ms2_hfog", hfog);
        Set("ms2_hfog_color", new Vector3(0.1f, 0.2f, 0.9f));
        Set("ms2_night_glow", nightGlow);
        Set("ms2_env_tone", tone);
    }

    /// <summary>The first define lines of a field material's shader (its form), null for another shader.</summary>
    static string FormOf(Material m)
    {
        if (m is not ShaderMaterial { Shader: { } sh }) return null;
        var code = sh.Code;
        if (!code.Contains("ms2_receive")) return null;
        int at = code.IndexOf('\n', code.IndexOf("shader_type", StringComparison.Ordinal)) + 1;
        return string.Join(" ", Defines.Matches(code[at..code.IndexOf("#include", at, StringComparison.Ordinal)]).Select(x => x.Groups[1].Value).OrderBy(x => x));
    }

    /// <summary>What sets a preset's draws apart: each material's form and the maps that take part in the lighting.</summary>
    static HashSet<string> Traits(Node3D model)
    {
        var set = new HashSet<string>();
        foreach (var n in model.FindChildren("*", "MultiMeshInstance3D", true, false))
        {
            if (n is not MultiMeshInstance3D { MaterialOverride: null, Multimesh.Mesh: { } mesh }) continue;
            if (mesh.GetSurfaceCount() != 1) set.Add($"{mesh.GetSurfaceCount()} surfaces");
            for (var m = mesh.SurfaceGetMaterial(0) as ShaderMaterial; m != null; m = m.NextPass as ShaderMaterial)
            {
                if (FormOf(m) is not { } form) { set.Add("another shader"); continue; }
                set.Add("form [" + form + "]");
                foreach (var flag in new[] { "has_env", "has_glow", "glass", "pixel_lit", "alpha_boost" })
                    if (m.GetShaderParameter(flag).AsBool()) set.Add(flag);
                if (m.GetShaderParameter("night_glow").AsVector4().X > 0f) set.Add("night_glow");
            }
        }
        return set;
    }

    sealed class Case
    {
        public int Item;
        public string What;
        public SubViewport Shown, Wanted;
        public Image Day, Night, Ref;
    }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception ex) { fails.Add(ex.ToString()); }
        GD.Print($"preview furniture light: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var flats = new FlatLibrary(packs);
        var map = FieldMap.Load(packs, flats, MapName);
        var assets = AssetIndex.For(packs);
        var fb = new FieldBuilder(packs, assets, builder) { IndexCubes = true };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        fb.World.Visible = false;
        var cells = Movement.CubeGrid.From(map).Cells;
        cells.InstallObjectOf = Net.LiveSession.InstallObjectOf;
        var cubes = new FieldCubes(fb, cells, flats, Net.LiveSession.ItemDataOf);
        AddChild(cubes);
        var people = new Node3D { Name = "Characters" };
        AddChild(people);
        cubes.BindSpawner(new FieldNpcs(packs, assets, builder), people);

        // the items: the first of each trait
        var t0 = Time.GetTicksMsec();
        var count = new SortedDictionary<string, int>();
        var cases = new List<Case>();
        int walked = 0;
        for (int id = 50100000; id < 50500000; id++)
        {
            var d = Net.LiveSession.ItemDataOf(id);
            if (d == null || string.IsNullOrEmpty(d.InstallPreset) || flats.Get(d.InstallPreset) is not { } flat || flat.Mixins.Contains("Actor")) continue;
            if (cubes.PresetGuideModel(id) is not { } model) continue;
            walked++;
            var traits = Traits(model);
            var fresh = traits.Where(t => !count.ContainsKey(t)).OrderBy(t => t, StringComparer.Ordinal).ToArray();
            foreach (var t in traits) count[t] = count.GetValueOrDefault(t) + 1;
            model.Free();
            if (fresh.Length > 0) cases.Add(new Case { Item = id, What = string.Join(", ", fresh) });
        }
        foreach (var id in ActorItems) cases.Add(new Case { Item = id, What = "actor" });
        GD.Print($"preview furniture light: {walked} mesh presets walked in {Time.GetTicksMsec() - t0} ms, {cases.Count} items shown");
        foreach (var (t, n) in count) GD.Print($"preview furniture light:   {t}: {n} items");
        if (cases.Count < 4) fails.Add($"{cases.Count} items found");

        var limit = global::Ms2.Ui.Hud.AvatarRotateLimit.FromConstants(packs);
        var cubeCamera = global::Ms2.Ui.Hud.ItemPreviewCamera.Cube(global::Ms2.Ui.GameTables.Shared(packs, "en"));
        ModelBuilder.WarmInstanceForms();   // as the field load does
        int cold = ModelBuilder.ColdInstanceForms;
        foreach (var c in cases)
        {
            var view = Ui.CubeAvatarView.Create(packs, Settings.NifXml, Net.LiveSession.ItemDataOf(c.Item), new global::Ms2.Ui.Hud.AvatarControl(limit, 0, 0, 0), new Vector2I(Px, Px), cubeCamera, cubes.PresetGuideModel);
            if (view == null) { fails.Add($"{c.Item}: no view"); continue; }
            AddChild(view);
            c.Shown = view.GetChildren().OfType<SubViewport>().First();
            // (an actor's model is built as its window opens, its character forms with it)
            if (c.What != "actor" && ModelBuilder.ColdInstanceForms != cold) fails.Add($"{c.Item} ({c.What}): compiled a shader form as its window opened");
            cold = ModelBuilder.ColdInstanceForms;
            if (c.What == "actor") continue;   // its meshes draw in the character shader: only the change with the field is checked
            c.Wanted = Reference(c.Shown, cubes.PresetGuideModel(c.Item));
        }
        // two field lights far apart; the clocks stand still, so the animated textures do not differ between the pictures
        FieldLight(Vector3.One * 0.45f, Vector3.One * 0.9f, new Vector3(-0.4f, -0.8f, -0.4f), 1f, Vector3.Zero, 0f, Vector3.One);
        Engine.TimeScale = 0;
        await Frames(60);
        foreach (var c in cases) c.Day = Shot(c.Shown, c, "day");
        FieldLight(new Vector3(0.1f, 0.1f, 0.2f), Vector3.One * 0.05f, new Vector3(0.6f, -0.3f, 0.7f), 0f, new Vector3(400f, -400f, 0.8f), 1f, Vector3.One * 0.3f);
        await Frames(4);
        foreach (var c in cases) c.Night = Shot(c.Shown, c, "night");
        // the model view's own pair as the field's light
        const float dim = 0.9f;
        FieldLight(Vector3.One * dim, Vector3.One * dim, Ui.PortraitView.ModelViewLightDir, 0f, Vector3.Zero, 0f, Vector3.One);
        await Frames(4);
        foreach (var c in cases) c.Ref = c.Wanted == null ? null : Shot(c.Wanted, c, "want");

        foreach (var c in cases)
        {
            if (c.Shown == null) continue;
            var (field, n) = Diff(c.Day, c.Night);
            var (want, _) = c.Ref == null ? (0f, 0) : Diff(c.Day, c.Ref);
            GD.Print($"preview furniture light:   {c.Item} ({c.What}): {n} px, luminance day {Mean(c.Day):F3} night {Mean(c.Night):F3} want {(c.Ref == null ? "-" : Mean(c.Ref).ToString("F3"))}, day to night {field:F4}, to want {want:F4}");
            if (n < 200) fails.Add($"{c.Item}: draws {n} pixels");
            if (field > Same) fails.Add($"{c.Item} ({c.What}): the picture changes with the field's light by {field:F3}");
            if (want > Same) fails.Add($"{c.Item} ({c.What}): not lit by the view's own lights, off by {want:F3}");
        }
    }

    /// <summary>The same model in the field's own form, seen by the same camera, with a sun for its light().</summary>
    SubViewport Reference(SubViewport shown, Node3D model)
    {
        var cam = shown.GetChildren().OfType<Camera3D>().First();
        var turn = shown.GetChildren().OfType<Node3D>().First(n => n is not Camera3D);
        var v = new SubViewport { Size = shown.Size, TransparentBg = true, OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        AddChild(v);
        var t = new Node3D { Transform = turn.Transform };
        t.AddChild(model);
        v.AddChild(t);
        var sun = new DirectionalLight3D();
        v.AddChild(sun);
        sun.LookAtFromPosition(Vector3.Zero, Ui.PortraitView.ModelViewLightDir, Vector3.Right);
        v.AddChild(new Camera3D
        {
            Fov = cam.Fov, Near = cam.Near, Far = cam.Far, KeepAspect = cam.KeepAspect, Current = true, Compositor = Ms2Bloom.GammaOut(),
            CullMask = cam.CullMask, Transform = cam.Transform,
        });
        return v;
    }

    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    static Image Shot(SubViewport v, Case c, string tag)
    {
        if (v == null) return null;
        var img = v.GetTexture().GetImage();
        img.Convert(Image.Format.Rgba8);
        if (OS.GetEnvironment("PREVIEW_OUT") is { Length: > 0 } dir) img.SavePng($"{dir}/{c.Item}_{tag}.png");
        return img;
    }

    static float Mean(Image a)
    {
        double s = 0;
        int n = 0;
        for (int y = 0; y < a.GetHeight(); y++)
            for (int x = 0; x < a.GetWidth(); x++)
                if (a.GetPixel(x, y) is { A: > 0.9f } p) { s += p.Luminance; n++; }
        return n == 0 ? 0f : (float)(s / n);
    }

    /// <summary>The mean of the largest channel difference over the pixels either picture draws, and their number.</summary>
    static (float, int) Diff(Image a, Image b)
    {
        double s = 0;
        int n = 0;
        for (int y = 0; y < a.GetHeight(); y++)
            for (int x = 0; x < a.GetWidth(); x++)
            {
                var p = a.GetPixel(x, y);
                var q = b.GetPixel(x, y);
                if (p.A < 0.02f && q.A < 0.02f && p.Luminance < 0.02f && q.Luminance < 0.02f) continue;
                s += Mathf.Max(Mathf.Abs(p.R - q.R), Mathf.Max(Mathf.Abs(p.G - q.G), Mathf.Abs(p.B - q.B)));
                n++;
            }
        return (n == 0 ? 0f : (float)(s / n), n);
    }
}
