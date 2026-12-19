using System;
using System.Collections.Generic;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/map_clamp_graze_check.tscn) that a clamped map read through <c>map_tex</c> (ms2_map_tex.gdshaderinc) on a
/// wrapping sampler draws what the same sampler with native CLAMP addressing (<c>repeat_disable</c>) draws, both clamped, the
/// mode the client sets on most clamped maps. A 256x256 mipmapped noise texture with coloured edge texels is drawn centred on
/// its (1, 1) corner, native and emulated side by side:
/// <list type="bullet">
/// <item>flat views from a 0.5 to a 48 texel span per pixel (every mip level), on the effect shaders' trilinear sampler
/// (<c>map_tex</c> fl 2) and on the model shaders' anisotropic one (fl 3) at anisotropy off, 4x and 16x: no pixel more than
/// 2/255 off;</item>
/// <item>a plane at a grazing angle running along U and one along V (the far rows read a footprint 40 and more times longer
/// than it is wide): fl 2 on the trilinear sampler no pixel more than 2/255 off; fl 3 on the anisotropic one at most 1% of
/// the pixels more than 2/255 off and none more than 32/255. Its taps near the edge are the sampler's own count along the
/// footprint but not the hardware's own positions and weights, so the far rows by the edge differ a little (70-585 of 65536
/// pixels, at most 25/255, where the trilinear read on an anisotropic sampler, fl 2, was 417-4350 pixels and 49-129/255 off:
/// one sharp tap for the long footprint, aliasing in the distance).</item>
/// <item>the same on layer 1 of a texture array (<c>map_tex_layer</c>, a flipbook's frame on a clamped map), anisotropy off and
/// 16x, flat and grazing, with the fl 3 limits.</item>
/// </list>
/// The fl 3 and layer views read through field_uv.gdshaderinc's own <c>map_sample</c> / <c>flip_sample</c> (map 0, uv_clamp 3),
/// the functions the model shaders call, so a field_uv read on another fl fails here.
/// Needs no game data. Quits with 0 when it holds, else 1.
/// </summary>
public partial class MapClampGrazeCheck : Node
{
    const int Px = 256;
    const float Off = 2f / 255f;
    const float GrazeShare = 0.01f, GrazeMax = 32f / 255f;
    static readonly float[] Spans = { 0.5f, 3f, 12f, 48f };

    readonly record struct Case(string Name, SubViewport Native, SubViewport Emul, bool Graze, bool Strict, bool Report);
    readonly List<Case> cases = new();
    int frames;

    public override void _Ready()
    {
        var img = Image.CreateEmpty(256, 256, false, Image.Format.Rgba8);
        var rng = new Random(7);
        for (int y = 0; y < 256; y++)
            for (int x = 0; x < 256; x++)
            {
                float n = (float)rng.NextDouble();
                var c = x == 0 ? new Color(1, 0, 0) : x == 255 ? new Color(0, 1, 0) : y == 0 ? new Color(0, 0, 1) : y == 255 ? new Color(1, 1, 0)
                    : (((x >> 5) + (y >> 5)) & 1) == 0 ? new Color(n, 0.5f * n, 1 - n) : new Color(1 - n, n, 0.3f);
                img.SetPixel(x, y, c);
            }
        img.GenerateMipmaps();
        var tex = ImageTexture.CreateFromImage(img);

        Add("trilinear fl2", tex, false, Viewport.AnisotropicFiltering.Disabled, 2, true, false);
        foreach (var level in new[] { Viewport.AnisotropicFiltering.Disabled, Viewport.AnisotropicFiltering.Anisotropy4X, Viewport.AnisotropicFiltering.Anisotropy16X })
            Add($"aniso {level} fl3", tex, true, level, 3, false, false);
        // the trilinear read on an anisotropic sampler, for the numbers only
        foreach (var level in new[] { Viewport.AnisotropicFiltering.Anisotropy4X, Viewport.AnisotropicFiltering.Anisotropy16X })
            Add($"aniso {level} fl2 (trilinear read, not checked)", tex, true, level, 2, false, true);
        // a flipbook frame: the same image as layer 1 of an array whose layer 0 is another one (map_tex_layer)
        var other = (Image)img.Duplicate();
        other.ClearMipmaps(); other.FlipX(); other.FlipY(); other.GenerateMipmaps();
        var frames = new Texture2DArray();
        frames.CreateFromImages(new Godot.Collections.Array<Image> { other, img });
        foreach (var level in new[] { Viewport.AnisotropicFiltering.Disabled, Viewport.AnisotropicFiltering.Anisotropy16X })
            Add($"layer aniso {level}", frames, true, level, -1, false, false);
    }

    /// <summary>The native and emulated views of one sampler; fl -1 reads layer 1 of a texture array (map_tex_layer).</summary>
    void Add(string name, Texture tex, bool aniso, Viewport.AnisotropicFiltering level, int fl, bool strictGraze, bool report)
    {
        bool layer = fl < 0;
        var native = Code(aniso, layer ? "texture(chk_t, vec3(o, 1.0))" : "texture(chk_t, o)", true, layer, false);
        // the model shaders' read (fl 3, and a flipbook's layer) goes through field_uv's own map_sample / flip_sample on map 0
        // with uv_clamp 3, so a change to the route those take (its fl, its clamp bits) shows here
        bool field = fl == 3 || layer;
        var emul = Code(aniso, layer ? "flip_sample(chk_t, 0, vec3(o, 1.0))" : field ? "map_sample(chk_t, 0, o)" : $"map_tex(chk_t, o, 3, {fl})", false, layer, field);
        if (!report)
            foreach (var s in Spans) cases.Add(new($"{name} flat {s}", Flat(native, tex, s, level), Flat(emul, tex, s, level), false, true, false));
        cases.Add(new($"{name} grazing U", Grazing(native, tex, false, level), Grazing(emul, tex, false, level), true, strictGraze, report));
        cases.Add(new($"{name} grazing V", Grazing(native, tex, true, level), Grazing(emul, tex, true, level), true, strictGraze, report));
    }

    static Shader Code(bool aniso, string expr, bool native, bool layer, bool field)
    {
        string inc = field ? "res://shaders/field_uv.gdshaderinc" : "res://shaders/ms2_map_tex.gdshaderinc";
        string hint = (aniso ? "filter_linear_mipmap_anisotropic" : "filter_linear_mipmap") + (native ? ", repeat_disable" : ", repeat_enable");
        return new Shader
        {
            Code = "shader_type spatial;\nrender_mode unshaded, cull_disabled;\nuniform " + (layer ? "sampler2DArray" : "sampler2D") + " chk_t : " + hint + ";\nuniform float chk_span = 1.0;\n"
                + "uniform vec2 chk_vs = vec2(1.0);\nuniform vec2 chk_vo = vec2(0.0);\n#include \"" + inc + "\"\n"
                + "void fragment() { vec2 o = (UV - 0.5) * chk_span * chk_vs + vec2(1.0) + chk_vo; ALBEDO = " + expr + ".rgb; }\n",
        };
    }

    Node View(Viewport.AnisotropicFiltering level)
    {
        var vp = new SubViewport
        {
            Size = new Vector2I(Px, Px), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            Msaa3D = Viewport.Msaa.Disabled, AnisotropicFilteringLevel = level,
        };
        vp.AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black, TonemapMode = Godot.Environment.ToneMapper.Linear } });
        AddChild(vp);
        return vp;
    }

    SubViewport Flat(Shader sh, Texture tex, float span, Viewport.AnisotropicFiltering level)
    {
        var vp = View(level);
        var mat = new ShaderMaterial { Shader = sh };
        mat.SetShaderParameter("chk_t", tex); mat.SetShaderParameter("chk_span", span); mat.SetShaderParameter("uv_clamp", 3);
        vp.AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(2, 2) }, MaterialOverride = mat });
        var cam = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 2, Near = 0.1f, Far = 10, Current = true, Compositor = Ms2Bloom.GammaOut() };
        vp.AddChild(cam); cam.Position = new Vector3(0, 0, 2);
        return (SubViewport)vp;
    }

    SubViewport Grazing(Shader sh, Texture tex, bool alongV, Viewport.AnisotropicFiltering level)
    {
        var vp = View(level);
        var mat = new ShaderMaterial { Shader = sh };
        mat.SetShaderParameter("chk_t", tex); mat.SetShaderParameter("uv_clamp", 3);
        mat.SetShaderParameter("chk_vs", alongV ? new Vector2(0.96f, 1.5f) : new Vector2(1.5f, 0.96f));
        mat.SetShaderParameter("chk_vo", alongV ? new Vector2(-0.5f, 0f) : new Vector2(0f, -0.5f));
        vp.AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(2, 60) }, MaterialOverride = mat, Position = new Vector3(0, 0, -29) });
        var cam = new Camera3D { Fov = 60, Near = 0.05f, Far = 100, Current = true, Compositor = Ms2Bloom.GammaOut() };
        vp.AddChild(cam); cam.Position = new Vector3(0, 0.25f, 1.2f); cam.RotationDegrees = new Vector3(-6, 0, 0);
        return (SubViewport)vp;
    }

    public override void _Process(double delta)
    {
        if (++frames < 10) return;
        var fails = new List<string>();
        var outDir = System.Environment.GetEnvironmentVariable("MS2_SHOT_DIR");
        foreach (var c in cases)
        {
            var ia = c.Native.GetTexture().GetImage(); var ib = c.Emul.GetTexture().GetImage();
            int off = 0, lit = 0; float max = 0;
            for (int y = 0; y < Px; y++)
                for (int x = 0; x < Px; x++)
                {
                    var pa = ia.GetPixel(x, y); var pb = ib.GetPixel(x, y);
                    float d = MathF.Max(MathF.Abs(pa.R - pb.R), MathF.Max(MathF.Abs(pa.G - pb.G), MathF.Abs(pa.B - pb.B)));
                    max = MathF.Max(max, d);
                    if (d > Off) off++;
                    if (pa.R + pa.G + pa.B > 0.05f) lit++;
                }
            bool ok = c.Report || (c.Strict ? off == 0 : off <= GrazeShare * Px * Px && max <= GrazeMax);
            GD.Print($"map clamp graze: {c.Name}: {off} px > 2/255, max {max * 255:0}/255, native lit {lit} px{(ok ? "" : "  FAIL")}");
            if (lit < Px * Px / 4) fails.Add($"{c.Name}: the native view draws {lit} px (no plane in view)");
            if (!ok) fails.Add($"{c.Name}: {off} px > 2/255, max {max * 255:0}/255");
            if (!string.IsNullOrEmpty(outDir) && c.Graze)
            {
                string tag = c.Name.Replace(' ', '_').Replace("(", "").Replace(")", "").Replace(",", "");
                ia.SavePng($"{outDir}/{tag}_native.png"); ib.SavePng($"{outDir}/{tag}_emul.png");
            }
        }
        GD.Print($"map clamp graze: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
