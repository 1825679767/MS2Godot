using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/model_map_clamp_check.tscn, game data) of the model shaders' map clamp modes
/// (ModelBuilder.UvClamp, field_uv's map_sample, ms2_map_tex): the staff enchant glow's electric planes
/// (item/enchant/eff_staffenchant_type1_level2.nif, the +12..+14 staff glow) draw a clamp-addressed ring map that their
/// transform and uv controller scale 2-3 times about its centre. The client sets the map's clamp mode on its texture stage
/// (MS2FragmentShader::PrepareTextureStage, ms2fragmentshader.cpp:462, :681-682), so the ring's edge texels fill the rest
/// of the plane and the plane shows one ring; a wrapped sample tiles the ring over the whole plane, a square.
/// Each plane's material carries its base map's clamp bits, and the plane drawn alone (scene time 0.05, the scale near 3)
/// shows the ring in its middle; where the same material with uv_clamp 0 (the wrapped sample) lights the corners (the
/// planes whose scale at that time takes the map past 0..1 there, at least one), the clamped one leaves them dark.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class ModelMapClampCheck : Node
{
    const string Archive = "Resource/Model/Effect", Nif = "item/enchant/eff_staffenchant_type1_level2.nif", Ring = "electric_circle";
    const int Size = 128, Frames = 8;
    const float SceneTime = 0.05f;
    static readonly StringName SceneTimeParam = "ms2_scene_time";
    readonly List<string> fails = new();
    readonly List<(string name, SubViewport clamped, SubViewport wrapped)> views = new();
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
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        if (!packs.Exists(Archive, Nif)) { fails.Add($"{Nif}: not in this data"); return; }
        var md = ModelData.Load(NifFile.Load(ModelBuilder.SharedSpec(Settings.NifXml), packs.Read(Archive, Nif)));
        var root = builder.BuildEffect(md, "Glow", Nif);
        AddChild(root);
        root.Visible = false;
        foreach (var m in md.Meshes)
        {
            if (!m.Textures.TryGetValue("base", out var tex) || !tex.Contains(Ring, StringComparison.OrdinalIgnoreCase)) continue;
            if (!m.Maps.TryGetValue("base", out var map) || !(map.ClampS && map.ClampT)) continue;
            var mi = root.FindChildren(ModelBuilder.MeshNodeName(m), nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().FirstOrDefault();
            if (mi?.Mesh == null) { fails.Add($"{m.Name}: no mesh built"); continue; }
            if (mi.GetActiveMaterial(0) is not ShaderMaterial mat) { fails.Add($"{m.Name}: no shader material"); continue; }
            int bits = mat.GetShaderParameter(ShaderParam.UvClamp).AsInt32();
            if ((bits & 3) != 3) fails.Add($"{m.Name}: base map clamped on both axes, uv_clamp {bits} (want bits 0-1 set)");
            var wrapped = (ShaderMaterial)mat.Duplicate();
            wrapped.SetShaderParameter(ShaderParam.UvClamp, 0);
            views.Add((m.Name, View(mi.Mesh, mat), View(mi.Mesh, wrapped)));
        }
        if (views.Count == 0) fails.Add($"{Nif}: no plane with a clamped {Ring} base map");
    }

    // the mesh alone in its own world, drawn on black by an orthographic camera looking down -z at its local box
    SubViewport View(Mesh mesh, Material mat)
    {
        var vp = new SubViewport { Size = new Vector2I(Size, Size), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Disabled, TransparentBg = false };
        vp.AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black } });
        vp.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = mat });
        var box = mesh.GetAabb();
        var c = box.GetCenter();
        var cam = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = Mathf.Max(box.Size.X, box.Size.Y), Near = 1, Far = 1000, Current = true, Compositor = Ms2Bloom.GammaOut() };
        vp.AddChild(cam);
        cam.Position = new Vector3(c.X, c.Y, c.Z + 100);
        AddChild(vp);
        return vp;
    }

    public override void _Process(double delta)
    {
        // after the scene clock's own write (FrameRateClock is an autoload, processed first): the controllers' start
        RenderingServer.GlobalShaderParameterSet(SceneTimeParam, SceneTime);
        if (++frames < Frames) return;
        int told = 0;
        foreach (var (name, clamped, wrapped) in views)
        {
            var (cCorner, cMid) = Lit(clamped);
            var (wCorner, wMid) = Lit(wrapped);
            GD.Print($"model map clamp: {name} corner lit {cCorner}/{wCorner} (clamped/wrapped), middle lit {cMid}/{wMid}");
            if (cMid == 0) fails.Add($"{name}: the ring draws nothing in the middle");
            // a plane whose map the scale at this time keeps off the corners draws them dark either way
            if (wCorner == 0) continue;
            told++;
            if (cCorner * 10 > wCorner) fails.Add($"{name}: corners lit {cCorner} with the clamp, {wCorner} wrapped: the ring tiles over the plane");
        }
        if (told == 0) fails.Add("no plane lights its corners with the wrapped sample: the views cannot tell the modes apart");
        Finish();
    }

    // lit pixels (any channel over 8/255) in the view's four corner squares (the outer eighth on both axes, where the
    // ring's map scaled 2-3 times about the centre leaves 0..1) and in its middle quarter
    static (int corner, int mid) Lit(SubViewport vp)
    {
        var img = vp.GetTexture().GetImage();
        int edge = Size / 8, corner = 0, mid = 0;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                var p = img.GetPixel(x, y);
                if (MathF.Max(p.R, MathF.Max(p.G, p.B)) <= 8f / 255f) continue;
                bool ex = x < edge || x >= Size - edge, ey = y < edge || y >= Size - edge;
                if (ex && ey) corner++;
                if (Math.Abs(x - Size / 2) < Size / 4 && Math.Abs(y - Size / 2) < Size / 4) mid++;
            }
        return (corner, mid);
    }

    void Finish()
    {
        foreach (var f in fails) GD.PrintErr("model map clamp: FAIL " + f);
        GD.Print(fails.Count == 0 ? $"model map clamp: PASS ({views.Count} planes)" : $"model map clamp: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
