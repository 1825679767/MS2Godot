using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2Godot.Net;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/preview_window_light.tscn) of the light on everything a window shows by itself: the paper doll and the
/// fitting avatar (dressed, playing an instrument, holding a fishing rod, as a tomb, riding, gliding, and dressed back), the
/// pet, the mount portrait, the furnishing (a model of its own, a mesh preset, an actor preset), the user portrait and the
/// design editor's models. Each view attaches its own pair of lights and no field light (UIModelView::vfunc_14 @0x140e67f80,
/// uimodelview.cpp:292-316; UIPortrait::vfunc_14, uiportrait.cpp:129-142). So in every state:
/// - no mesh the view's camera draws takes the field's light (its shader reads the field's globals and the own lights are off);
/// - the picture is the same under a bright day and a dark, foggy, tinted night;
/// - an effect's lit mesh in the view takes the view's own directional light from the direction the model takes it from.
/// Needs a display, MS2_DATA and MS2_NIFXML. PREVIEW_OUT: a folder for the pictures. Quits with 0 when every check holds, else 1.
/// </summary>
public partial class PreviewWindowLightCheck : Node3D
{
    const string MapName = "62000000_UGC";
    static readonly Vector2I Size = new(300, 300);
    const float Same = 2f / 255f;
    readonly List<string> fails = new();
    int views, meshes;

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception ex) { fails.Add(ex.ToString()); }
        GD.Print($"preview window light: {views} views, {meshes} lit meshes: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var tables = GameTables.Shared(packs, "en");
        var cubeCamera = ItemPreviewCamera.Cube(tables);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var flats = new FlatLibrary(packs);
        var map = FieldMap.Load(packs, flats, MapName);
        var assets = AssetIndex.For(packs);
        var fb = new FieldBuilder(packs, assets, builder) { IndexCubes = true };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        fb.World.Visible = false;
        var cells = Movement.CubeGrid.From(map).Cells;
        cells.InstallObjectOf = LiveSession.InstallObjectOf;
        var cubes = new FieldCubes(fb, cells, flats, LiveSession.ItemDataOf);
        AddChild(cubes);
        var people = new Node3D { Name = "Characters" };
        AddChild(people);
        cubes.BindSpawner(new FieldNpcs(packs, assets, builder), people);

        // one item of each kind the windows show
        ItemPreviewAction held = null, rod = null, tomb = null, ride = null, glide = null;
        ItemData asset = null, preset = null, actor = null;
        foreach (int id in AvatarInstrumentModelCheck.ItemIds(packs))
        {
            if (held != null && rod != null && tomb != null && ride != null && glide != null && asset != null && preset != null && actor != null) break;
            if (tables.Items.Get(id) is not { } d) continue;
            if (!string.IsNullOrEmpty(d.InstallPreset))
            {
                if (flats.Get(d.InstallPreset) is not { } flat) continue;
                if (flat.Mixins.Contains("Actor")) actor ??= d; else preset ??= d;
                continue;
            }
            if (asset == null && ItemData.ModelPackEntry(d.InstallAsset) is var (pack, file) && packs.FindByFileName(pack, System.IO.Path.GetFileName(file)) != null) asset = d;
            var a = d.IsGemItem ? ItemPreviewAction.For(Item.Create(tables.Items, id, 1), tables) : ItemPreviewAction.IsAction(d) ? ItemPreviewAction.For(d, tables) : null;
            if (a == null) continue;
            if (a.GemKind == TombGems.GemType) tomb ??= a;
            else if (a.GemKind == FishingRods.GemType) rod ??= a;
            else if (a.RideItemId != 0) ride ??= a;
            else if (a.Glide) glide ??= a;
            else if (a.Instrument is { } r && HeldTool.Instrument(tables, a.InstrumentItemId, r.EquipItemId).Id != 0) held ??= a;
        }
        foreach (var (what, there) in new[] { ("held instrument", held != null), ("rod", rod != null), ("tomb", tomb != null), ("ride", ride != null),
                     ("glide", glide != null), ("cube asset", asset != null), ("mesh preset", preset != null), ("actor preset", actor != null) })
            if (!there) fails.Add($"the data has no {what}");
        if (fails.Count > 0) return;

        var control = new AvatarControl(new AvatarRotateLimit(0, 360), 0, 0, AvatarControl.PlayerStartZ);
        var skin = new SkinColor(new Rgba(0xC8, 0xD2, 0xE6, 0xFF), new Rgba(0xC8, 0xD2, 0xE6, 0xFF));
        var (items, _) = Look.StarterLook.Build(packs, 0, 10, new Dictionary<string, int>(), 0);
        for (int i = 0; i < items.Count; i++) if (items[i].Uid == 0) items[i].Uid = 2001 + i;
        var look = new CharacterLook(3, "preview", 0, 0, items, skin);
        AvatarView Doll() => AvatarView.Create(packs, Settings.NifXml, Size, control, other: look);
        void Play(AvatarView v) => v.PlayInstrument(held.InstrumentItemId, held.Instrument, tables.CommonResource);
        void Gem(AvatarView v, ItemPreviewAction g) => v.PlayGem(g.GemKind, g.GemItemId, g.GemDataId);

        await Shown("doll", Doll());
        await Shown("doll_instrument", Doll(), ("", v => Play((AvatarView)v)), ("_off", v => ((AvatarView)v).SetPose(0)));
        await Shown("doll_rod", Doll(), ("", v => Gem((AvatarView)v, rod)), ("_off", v => ((AvatarView)v).SetPose(0)));
        await Shown("doll_tomb", Doll(), ("", v => Gem((AvatarView)v, tomb)));
        await Shown("doll_ride", Doll(), ("", v => ((AvatarView)v).PreviewSkinRide(ride.RideItemId, true, ride.RideId)));
        await Shown("doll_glide", Doll(), ("", v => ((AvatarView)v).PreviewSkinGlide(Ms2.Ui.Skills.GlideDataTable.Shared(packs).Find(glide.GlideItemId))));
        await Shown("pet", PetAvatarView.Create(packs, Settings.NifXml, tables, new PetPreviewAvatar(tables.Pets.Find(tables.Pets.Ids.Min())), Size));
        await Shown("mount", RideeAvatarView.Create(packs, Settings.NifXml, Movement.RideData.Load(packs, ride.RideId)?.UiRow, Size));
        await Shown("cube_asset", CubeAvatarView.Create(packs, Settings.NifXml, asset, control, Size, cubeCamera));
        await Shown("cube_preset", CubeAvatarView.Create(packs, Settings.NifXml, preset, control, Size, cubeCamera, cubes.PresetGuideModel));
        await Shown("cube_actor", CubeAvatarView.Create(packs, Settings.NifXml, actor, control, Size, cubeCamera, cubes.PresetGuideModel));
        await Shown("portrait", PortraitView.Create(packs, Settings.NifXml));
        var editor = new UgcItemEditDialogController(null) { Gender = () => 0 };
        void Design(int id) => typeof(UgcItemEditDialogController).GetProperty("ItemId")!.SetValue(editor, id);
        await Shown("design", UgcItemEditPreview.Create(packs, Settings.NifXml, tables, Size, editor), ("_own", v => ((UgcItemEditPreview)v).ShowModel(1)),
            ("_cube", v => { Design(asset.Id); ((UgcItemEditPreview)v).ShowModel(3); }), ("_mount", v => { Design(ride.RideItemId); ((UgcItemEditPreview)v).ShowModel(4); }));
    }

    /// <summary>A view as its window opens it, then in each state after one another.</summary>
    async Task Shown(string name, Node view, params (string Tag, Action<Node> Enter)[] states)
    {
        if (view == null) { fails.Add($"{name}: no view"); return; }
        FieldLight(true);
        AddChild(view);
        views++;
        await Frames(3);
        if (states.Length == 0) states = new (string, Action<Node>)[] { ("", _ => { }) };
        foreach (var (tag, enter) in states)
        {
            enter(view);
            await Frames(12);
            await Judge(name + tag, view);
        }
        await EffectLight(name, view, view is PortraitView ? PortraitView.PortraitLightDir : PortraitView.ModelViewLightDir);
        view.QueueFree();
        await Frames(1);
    }

    /// <summary>Six squares in an effect mesh's shader, each with a normal along one world axis and a diffuse term only, held
    /// before the view's own camera: each shows the view's directional light (0.9) by its N.L. A seventh takes no light and
    /// tells how the picture stores a known 0.5.</summary>
    async Task EffectLight(string name, Node view, Vector3 dir)
    {
        var port = view.FindChildren("*", "SubViewport", true, false).OfType<SubViewport>().First();
        var cam = port.GetCamera3D();
        view.ProcessMode = ProcessModeEnum.Disabled;
        var shader = new Shader { Code = EffectInstance.ShaderForms().First(f => f.Name.StartsWith("effect mesh [") && f.Name.Contains("cull_disabled") && f.Name.EndsWith("mix morph0")).Code };
        var normals = new[] { Vector3.Right, Vector3.Left, Vector3.Up, Vector3.Down, Vector3.Back, Vector3.Forward, Vector3.Zero };
        var root = new Node3D { TopLevel = true };
        port.AddChild(root);
        const float step = 20f, half = 8f;
        float depth = cam.Near * 1.5f;
        Vector2 At(int i) => new(step * (i % 4 + 1), step * (i / 4 + 1));
        for (int i = 0; i < normals.Length; i++)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            Vector3 P(float x, float y) => cam.ProjectPosition(At(i) + new Vector2(x, y) * half, depth);
            arrays[(int)Mesh.ArrayType.Vertex] = new[] { P(-1, -1), P(1, -1), P(1, 1), P(-1, -1), P(1, 1), P(-1, 1) };
            var n = normals[i] == Vector3.Zero ? Vector3.Up : normals[i];
            arrays[(int)Mesh.ArrayType.Normal] = new[] { n, n, n, n, n, n };
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            var m = new ShaderMaterial { Shader = shader, RenderPriority = 127 };
            m.SetShaderParameter("has_tex", false);
            m.SetShaderParameter("no_fog", true);
            m.SetShaderParameter("light_form", normals[i] == Vector3.Zero ? 0 : 1);
            m.SetShaderParameter("tint", normals[i] == Vector3.Zero ? new Vector4(0.5f, 0.5f, 0.5f, 1f) : new Vector4(0f, 0f, 0f, 1f));
            root.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = m });
        }
        await Frames(3);
        var img = Shot(port, name, "effect");
        float Read(int i) => img.GetPixelv((Vector2I)At(i)).G;
        float known = Read(6);
        bool srgb = Mathf.Abs(known - 0.735f) < 0.02f;
        if (!srgb && Mathf.Abs(known - 0.5f) > 0.02f) fails.Add($"{name}: an unlit 0.5 in an effect's shader reads {known:F3}");
        var got = new float[6];
        for (int i = 0; i < 6; i++)
        {
            float v = Read(i), want = 0.9f * Mathf.Max(normals[i].Dot(-dir), 0f);
            got[i] = !srgb ? v : v <= 0.04045f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f);
            if (Mathf.Abs(got[i] - want) > 0.03f) fails.Add($"{name}: an effect's face towards {normals[i]} takes {got[i]:F3} of the window's light, expected {want:F3}");
        }
        GD.Print($"preview window light:   {name}: effect faces +x -x +y -y +z -z {string.Join(" ", got.Select(v => v.ToString("F3")))}");
        root.QueueFree();
        view.ProcessMode = ProcessModeEnum.Inherit;
    }

    async Task Judge(string name, Node view)
    {
        var port = view.FindChildren("*", "SubViewport", true, false).OfType<SubViewport>().First();
        uint mask = port.GetCamera3D()?.CullMask ?? uint.MaxValue;
        int lit = 0;
        foreach (var g in port.FindChildren("*", "GeometryInstance3D", true, false).OfType<GeometryInstance3D>())
        {
            if (!g.IsVisibleInTree() || (g.Layers & mask) == 0 || g.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly) continue;
            foreach (var m in Materials(g))
            {
                string code = m.Shader?.Code ?? "";
                bool character = ModelBuilder.IsCharacterShader(m.Shader), field = code.Contains("ms2_receive"), line = code.Contains("line_lit.gdshaderinc");
                if (!character && !field && !line) continue;
                lit++;
                if (character ? g.GetInstanceShaderParameter("own_lights").AsSingle() > 0.5f : field ? code.Contains("#define OWN_LIGHTS") : (mask & AvatarView.WindowLayer) != 0) continue;
                fails.Add($"{name}: {port.GetPathTo(g)} draws in the field's light ({(character ? "character" : field ? "field" : "line")} shader)");
            }
        }
        if (lit == 0) fails.Add($"{name}: no lit mesh drawn");
        meshes += lit;
        // the same picture under two field lights far apart, with the clocks and the view's own work standing still
        Engine.TimeScale = 0;
        view.ProcessMode = ProcessModeEnum.Disabled;
        await Frames(3);
        var day = Shot(port, name, "day");
        FieldLight(false);
        await Frames(3);
        var night = Shot(port, name, "night");
        FieldLight(true);
        view.ProcessMode = ProcessModeEnum.Inherit;
        Engine.TimeScale = 1;
        var (diff, n) = Diff(day, night);
        GD.Print($"preview window light:   {name}: {lit} lit meshes, {n} px, day to night {diff:F4}");
        if (n < 200) fails.Add($"{name}: draws {n} pixels");
        if (diff > Same) fails.Add($"{name}: the picture changes with the field's light by {diff:F3}");
    }

    static IEnumerable<ShaderMaterial> Materials(GeometryInstance3D g)
    {
        var own = new List<Material>();
        if (g.MaterialOverride != null) own.Add(g.MaterialOverride);
        else if (g is MeshInstance3D { Mesh: { } mesh } mi)
            for (int i = 0; i < mesh.GetSurfaceCount(); i++) own.Add(mi.GetSurfaceOverrideMaterial(i) ?? mesh.SurfaceGetMaterial(i));
        else if (g is MultiMeshInstance3D { Multimesh.Mesh: { } shared })
            for (int i = 0; i < shared.GetSurfaceCount(); i++) own.Add(shared.SurfaceGetMaterial(i));
        foreach (var first in own)
            for (var m = first as ShaderMaterial; m != null; m = m.NextPass as ShaderMaterial) yield return m;
    }

    static void FieldLight(bool day)
    {
        void Set(string name, Variant v) => RenderingServer.GlobalShaderParameterSet(name, v);
        var sun = Vector3.One * (day ? 0.9f : 0.05f);
        Set("ms2_ambient", day ? Vector3.One * 0.45f : new Vector3(0.1f, 0.1f, 0.2f));
        Set("ms2_sun_color", sun);
        Set("ms2_sun_ambient", Vector3.Zero);
        Set("ms2_sun_specular", sun);
        Set("ms2_sun_dir", (day ? new Vector3(-0.4f, -0.8f, -0.4f) : new Vector3(0.6f, -0.3f, 0.7f)).Normalized());
        Set("ms2_sun_shadow", day ? 1f : 0f);
        Set("ms2_hfog", day ? Vector3.Zero : new Vector3(400f, -400f, 0.8f));
        Set("ms2_hfog_color", new Vector3(0.1f, 0.2f, 0.9f));
        Set("ms2_night_glow", day ? 0f : 1f);
        Set("ms2_env_tone", Vector3.One * (day ? 1f : 0.3f));
    }

    /// <summary>Waits for <paramref name="n"/> frames drawn, each of a process frame of its own.</summary>
    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++)
        {
            ulong f = Engine.GetProcessFrames();
            do await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            while (Engine.GetProcessFrames() == f);
        }
    }

    static Image Shot(SubViewport v, string name, string tag)
    {
        var img = v.GetTexture().GetImage();
        img.Convert(Image.Format.Rgba8);
        if (OS.GetEnvironment("PREVIEW_OUT") is { Length: > 0 } dir) img.SavePng($"{dir}/{name}_{tag}.png");
        return img;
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
