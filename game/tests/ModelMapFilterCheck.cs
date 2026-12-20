using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/model_map_filter_check.tscn, game data, needs a renderer: it reads its draws back, so not
/// --headless) of the model shaders' map filter modes
/// (ModelBuilder.UvFilter, field_uv's uv_filter, ms2_map_tex): the bow, knuckle and throwing star enchant glows
/// (item/enchant, the +12..+15 weapon glow) draw their sparks' base and glow maps NEAREST. The client sets the map's filter
/// mode on its texture stage (MS2FragmentShader::PrepareTextureStage, ms2fragmentshader.cpp:463, :682;
/// NiD3DTextureStage::SetFilterMode, NiD3DTextureStage.cpp:200-209): POINT min and mag filters, no mip filter
/// (ms_akD3DFilterMapping, NiDX9Renderer.cpp:2197-2262), so a spark drawn larger than its map shows the map's texels as
/// hard-edged squares. Each such mesh's material carries its NEAREST maps' filter bits, and the mesh drawn alone and
/// magnified shows more equal neighbouring pixels than the same material read with uv_filter 0 (the trilinear sample,
/// which blends the texels into a smooth gradient), and the two draws differ.
/// The hair items' BILERP colour override and hair tangent maps (character_lit's custom maps) carry their filter mode too.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class ModelMapFilterCheck : Node
{
    const string Archive = "Resource/Model/Effect";
    static readonly string[] Nifs =
    {
        "item/enchant/eff_bowenchant_type1_level1.nif",
        "item/enchant/eff_knuckleenchant_level1_type1.nif",
        "item/enchant/eff_starenchant_type1_level1.nif",
    };
    // the maps field_uv's uv_filter orders (ModelBuilder.UvFilter): base 0, glow 2
    static readonly (string slot, int index)[] Maps = { ("base", 0), ("glow", 2) };
    // character_lit's custom maps (uv_filter maps 7 and 8, ModelBuilder.CtrlMap and HairMap): hair items whose colour
    // override or hair tangent map is BILERP in the file
    const string ItemArchive = "Resource/Model/Item";
    static readonly string[] CustomNifs = { "0/02/10200095_f_livelytwintail_a.nif", "0/02/10200042_f_wonderbanny_a.nif" };
    const int Size = 256, Frames = 8;
    const float SceneTime = 0.05f;
    static readonly StringName SceneTimeParam = "ms2_scene_time";
    readonly List<string> fails = new();
    readonly List<(string name, SubViewport nearest, SubViewport trilerp)> views = new();
    int frames;

    public override void _Ready()
    {
        try { Build(); }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        if (fails.Count > 0 || views.Count == 0) Finish();
    }

    void Build()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        var builder = new ModelBuilder(spec, packs);
        foreach (var nif in Nifs)
        {
            if (!packs.Exists(Archive, nif)) { fails.Add($"{nif}: not in this data"); continue; }
            var md = ModelData.Load(NifFile.Load(spec, packs.Read(Archive, nif)));
            var root = builder.BuildEffect(md, "Glow", nif);
            AddChild(root);
            root.Visible = false;
            int seen = 0;
            foreach (var m in md.Meshes)
            {
                int want = 0;
                foreach (var (slot, index) in Maps)
                    if (m.Maps.TryGetValue(slot, out var tm) && tm.Filter == TexMap.FilterNearest) want |= 1 << (2 * index);
                if (want == 0) continue;
                var mi = root.FindChildren(ModelBuilder.MeshNodeName(m), nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().FirstOrDefault();
                if (mi?.Mesh == null) { fails.Add($"{nif} {m.Name}: no mesh built"); continue; }
                if (mi.GetActiveMaterial(0) is not ShaderMaterial mat) { fails.Add($"{nif} {m.Name}: no shader material"); continue; }
                var v = mat.GetShaderParameter(ShaderParam.UvFilter);
                int bits = v.VariantType == Variant.Type.Int ? v.AsInt32() : 0;
                GD.Print($"model map filter: {nif} {m.Name} uv_filter {bits} (want bits {want})");
                if ((bits & 0x33) != want) fails.Add($"{nif} {m.Name}: NEAREST maps, uv_filter {bits} (want bits {want} for base/glow)");
                seen++;
                if (seen > 1) continue;
                var trilerp = (ShaderMaterial)mat.Duplicate();
                trilerp.SetShaderParameter(ShaderParam.UvFilter, 0);
                views.Add(($"{nif} {m.Name}", View(mi.Mesh, mat), View(mi.Mesh, trilerp)));
            }
            if (seen == 0) fails.Add($"{nif}: no mesh with a NEAREST base or glow map");
        }
        CustomMaps(packs, spec);
    }

    // each mesh's colour override (map 7) and hair (map 8) maps carry their filter mode in uv_filter, as every other map's
    // (GetShaderMap, ms2fragmentshader.cpp:455, then :463, :682), and such a mesh draws in character_lit's MAP_UV form, which
    // samples by uv_filter
    void CustomMaps(PackSet packs, NifSpec spec)
    {
        int ctrl = 0, hair = 0;
        foreach (var nif in CustomNifs)
        {
            if (!packs.Exists(ItemArchive, nif)) { fails.Add($"{nif}: not in this data"); continue; }
            var md = ModelData.Load(NifFile.Load(spec, packs.Read(ItemArchive, nif)));
            foreach (var m in md.Meshes)
                foreach (var (key, map) in new[] { (ModelBuilder.CtrlMap(m), 7), (ModelBuilder.HairMap(m), 8) })
                {
                    if (key == null || !m.Maps.TryGetValue(key, out var tm) || tm.Filter is not (TexMap.FilterNearest or TexMap.FilterBilerp)) continue;
                    int bits = ModelBuilder.UvFilter(m) >> (2 * map) & 3;
                    GD.Print($"model map filter: {nif} {m.Name} {key} (map {map}) filter {tm.Filter}, uv_filter bits {bits}, map uv {ModelBuilder.MapUv(m)}");
                    if (bits != tm.Filter + 1) fails.Add($"{nif} {m.Name}: {key} filter {tm.Filter}, uv_filter map {map} bits {bits} (want {tm.Filter + 1})");
                    if (!ModelBuilder.MapUv(m)) fails.Add($"{nif} {m.Name}: {key} filter {tm.Filter}, drawn in the plain form");
                    if (map == 7) ctrl++; else hair++;
                }
        }
        if (ctrl == 0) fails.Add("no colour override map with a NEAREST or BILERP filter");
        if (hair == 0) fails.Add("no hair map with a NEAREST or BILERP filter");
    }

    // the mesh alone in its own world, drawn on black by an orthographic camera looking down -z at the middle quarter of
    // its local box (the map magnified)
    SubViewport View(Mesh mesh, Material mat)
    {
        var vp = new SubViewport { Size = new Vector2I(Size, Size), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Disabled, TransparentBg = false };
        vp.AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black } });
        vp.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = mat });
        var box = mesh.GetAabb();
        var c = box.GetCenter();
        var cam = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = Mathf.Max(box.Size.X, box.Size.Y) / 4, Near = 1, Far = 1000, Current = true, Compositor = Ms2Bloom.GammaOut() };
        vp.AddChild(cam);
        cam.Position = new Vector3(c.X, c.Y, c.Z + 100);
        AddChild(vp);
        return vp;
    }

    public override void _Process(double delta)
    {
        RenderingServer.GlobalShaderParameterSet(SceneTimeParam, SceneTime);
        if (++frames < Frames) return;
        foreach (var (name, nearest, trilerp) in views)
        {
            var a = nearest.GetTexture().GetImage();
            var b = trilerp.GetTexture().GetImage();
            if (a == null || b == null) { fails.Add($"{name}: no image read back (no renderer, e.g. --headless)"); continue; }
            var (nLit, nEqual) = Flat(a);
            var (tLit, tEqual) = Flat(b);
            int differ = Differ(a, b);
            GD.Print($"model map filter: {name} lit {nLit}/{tLit}, equal neighbours {nEqual}/{tEqual} (nearest/trilerp), {differ} pixels differ");
            if (nLit == 0) { fails.Add($"{name}: draws nothing"); continue; }
            if (differ == 0) fails.Add($"{name}: the NEAREST draw is the trilinear one");
            if (nEqual * 4 < tEqual * 5) fails.Add($"{name}: equal neighbours {nEqual} NEAREST, {tEqual} trilinear: the texels do not draw as hard squares");
        }
        Finish();
    }

    // lit pixels (any channel over 8/255) and the lit pixels whose right neighbour has the same colour
    static (int lit, int equal) Flat(Image img)
    {
        int lit = 0, equal = 0;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                var p = img.GetPixel(x, y);
                if (MathF.Max(p.R, MathF.Max(p.G, p.B)) <= 8f / 255f) continue;
                lit++;
                if (x + 1 < Size && img.GetPixel(x + 1, y) == p) equal++;
            }
        return (lit, equal);
    }

    static int Differ(Image a, Image b)
    {
        int n = 0;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
                if (a.GetPixel(x, y) != b.GetPixel(x, y)) n++;
        return n;
    }

    void Finish()
    {
        foreach (var f in fails) GD.PrintErr("model map filter: FAIL " + f);
        GD.Print(fails.Count == 0 ? $"model map filter: PASS ({views.Count} meshes)" : $"model map filter: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
