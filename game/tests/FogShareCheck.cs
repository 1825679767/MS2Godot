using System;
using System.Collections.Generic;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Depth and height fog check (res://tests/fog_share.tscn, needs a display):
/// 1) The field shaders' depth fog share (ms2_fog.gdshaderinc ms2_fog_share) against the client's vertex fog,
///    1 - saturate((far + bias - z) / (far - near)) (CalculateBiasedFog, ms2materialnodelibrary.cpp:957-1075), for the
///    mapxblock ranges the data has under the field camera (CameraFrustum.ShaderFogRange).
/// 2) The real field shader's (field_lit.gdshader) height fog share against the client's CalculateHeightFog
///    (NiStandardMaterialNodeLibrary, MS2 v2525; D3D9 capture VS 0x3c8d0960), including normal bands, inverted mapxblock
///    ranges (02000103_bf -4000/-798, 02000176_bf_02 2761/5600) both raw and through FieldFog.HeightFogGlobal, equal
///    heights (0/0), off, and seam boundaries right around upper.
/// Each case sets the globals and draws quads at set depths/heights through a fog-layer camera against a constant expected
/// reference quad, so both pass through the same output and are compared as drawn. Quits with 0 when every pair agrees
/// within 2/255, else 1.
/// </summary>
public partial class FogShareCheck : Node
{
    const int Cell = 16;
    const uint FogLayer = 1u << 20;   // Field.FogLayer

    record Case(string Name, float Near, float Far, float Bias, bool Off, float[] Depths);
    record HeightSample(string Name, float Upper, float Lower, float Density, bool Raw, float Y);

    static readonly Case[] Cases =
    {
        new("02000110_bf", 3190, 10000, 1100, false, new[] { 2000f, 4290, 7000, 11000, 12000 }),
        new("near == far", 3590, 3590, 1100, false, new[] { 4000f, 6000, 30000, 60000, 90000, 110000 }),
        new("63000041_cs", 11000, 10000, 1100, false, new[] { 5000f, 11000, 11600, 13000, 60000, 110000 }),
        new("near past the camera's far", 150000, 200000, 1100, false, new[] { 4000f, 100000, 101099, 101101, 110000 }),
        new("off", 3190, 10000, 1100, true, new[] { 2000f, 7000, 12000 }),
    };

    static readonly HeightSample[] HeightSamples =
    {
        // Normal linear band
        new("hfog normal", 800, -200, 0.8f, false, -300f),
        new("hfog normal", 800, -200, 0.8f, false, 300f),
        new("hfog normal", 800, -200, 0.8f, false, 900f),
        // Inverted 02000103_bf (Baum Tree): step at upper = -4000, seam around -4000, player height 3289.4
        new("hfog 02000103_bf global", -4000, -798, 1.0f, false, -4002f),
        new("hfog 02000103_bf global", -4000, -798, 1.0f, false, -3998f),
        new("hfog 02000103_bf global", -4000, -798, 1.0f, false, -798f),
        new("hfog 02000103_bf global", -4000, -798, 1.0f, false, 3289.4f),
        new("hfog 02000103_bf raw", -4000, -798, 1.0f, true, -4002f),
        new("hfog 02000103_bf raw", -4000, -798, 1.0f, true, -3998f),
        new("hfog 02000103_bf raw", -4000, -798, 1.0f, true, 3289.4f),
        // Inverted 02000176_bf_02: step at upper = 2761, seam around 2761
        new("hfog 02000176_bf_02 raw", 2761, 5600, 0.62f, true, 2759f),
        new("hfog 02000176_bf_02 raw", 2761, 5600, 0.62f, true, 2763f),
        new("hfog 02000176_bf_02 raw", 2761, 5600, 0.62f, true, 6000f),
        // Equal heights (0/0) seam and zero global
        new("hfog equal 0/0", 0, 0, 0.5f, false, -2f),
        new("hfog equal 0/0", 0, 0, 0.5f, false, 2f),
        new("hfog zero global", 0, 0, 0.0f, true, 0f),
    };

    /// <summary>The range the shaders get for a case's block range under the field camera.</summary>
    static (float Near, float Far) Shader(Case c) => Ms2.Formats.World.CameraFrustum.GameplayDefault.ShaderFogRange(c.Near, c.Far);

    /// <summary>The client's fogged share at view depth z (D3D9 float division; 0/0 at the step taken as no fog).</summary>
    static float Expected(Case c, float z)
    {
        if (c.Off) return 0f;
        var (near, far) = Shader(c);
        float f = (far + c.Bias - z) / (far - near);
        if (float.IsNaN(f)) f = 1f;
        return 1f - Math.Clamp(f, 0f, 1f);
    }

    static float ExpectedHeight(HeightSample s) =>
        s.Y > s.Upper ? 0f : s.Y > s.Lower ? s.Density * (1f - (s.Y - s.Lower) / (s.Upper - s.Lower)) : s.Density;

    SubViewport vp;
    Camera3D cam;
    Node3D quads;
    ShaderMaterial probe, fieldProbe, constProbe;
    int cols, index = -1, wait;
    readonly List<string> fails = new();

    public override void _Ready()
    {
        cols = 2;
        foreach (var c in Cases) cols = Math.Max(cols, c.Depths.Length);
        vp = new SubViewport { Size = new Vector2I(cols * Cell, Cell), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        AddChild(vp);
        cam = new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal, Size = Cell, KeepAspect = Camera3D.KeepAspectEnum.Height,
            Near = 1, Far = 120000, CullMask = 0xFFFFF | FogLayer, Position = new Vector3(cols * Cell / 2f, 0, 0), Current = true,
            Compositor = Ms2Bloom.GammaOut(),   // the game's gamma conversion for views without bloom
        };
        vp.AddChild(cam);
        var shader = new Shader
        {
            Code = @"shader_type spatial;
render_mode unshaded, cull_disabled, fog_disabled;
#include ""res://shaders/ms2_fog.gdshaderinc""
uniform float expected;
void vertex() {
	fog_share = ms2_fog_share(VIEW_MATRIX, (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz, CAMERA_VISIBLE_LAYERS);
}
void fragment() {
	ALBEDO = vec3(UV.y > 0.5 ? expected : fog_share);
}"
        };
        var constShader = new Shader
        {
            Code = @"shader_type spatial;
render_mode unshaded, cull_disabled, fog_disabled;
uniform float expected;
void fragment() {
	ALBEDO = vec3(expected);
}"
        };
        probe = new ShaderMaterial { Shader = shader };
        constProbe = new ShaderMaterial { Shader = constShader };
        fieldProbe = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/field_lit.gdshader") };
        quads = new Node3D();
        vp.AddChild(quads);
        Next();
    }

    int TotalCases => Cases.Length + HeightSamples.Length;

    void Next()
    {
        index++;
        foreach (var n in quads.GetChildren()) { quads.RemoveChild(n); n.QueueFree(); }
        if (index >= TotalCases)
        {
            GD.Print(fails.Count == 0 ? "fog share: ok" : "fog share: FAIL " + string.Join("; ", fails));
            GetTree().Quit(fails.Count == 0 ? 0 : 1);
            return;
        }
        if (index < Cases.Length)
        {
            var c = Cases[index];
            cam.Position = new Vector3(cols * Cell / 2f, 0, 0);
            var (sn, sf) = Shader(c);
            RenderingServer.GlobalShaderParameterSet("ms2_fog", new Vector4(sn, sf, c.Bias, c.Off ? 1f : 0f));
            for (int i = 0; i < c.Depths.Length; i++)
            {
                var m = (ShaderMaterial)probe.Duplicate();
                m.SetShaderParameter("expected", Expected(c, c.Depths[i]));
                quads.AddChild(new MeshInstance3D
                {
                    Mesh = new QuadMesh { Size = new Vector2(Cell, Cell) }, MaterialOverride = m,
                    Position = new Vector3(i * Cell + Cell / 2f, 0, -c.Depths[i]),
                });
            }
        }
        else
        {
            var s = HeightSamples[index - Cases.Length];
            // Unlit black field_lit surface with white height fog so its output is directly the height fog share
            RenderingServer.GlobalShaderParameterSet("ms2_ambient", Vector3.Zero);
            RenderingServer.GlobalShaderParameterSet("ms2_sun_color", Vector3.Zero);
            RenderingServer.GlobalShaderParameterSet("ms2_sun_ambient", Vector3.Zero);
            RenderingServer.GlobalShaderParameterSet("ms2_sun_shadow", 0f);
            RenderingServer.GlobalShaderParameterSet("ms2_light_count", 0f);
            RenderingServer.GlobalShaderParameterSet("ms2_sun_rt", 0f);
            RenderingServer.GlobalShaderParameterSet("ms2_ao_rt", 0f);
            RenderingServer.GlobalShaderParameterSet("ms2_sky_night", 0f);
            RenderingServer.GlobalShaderParameterSet("ms2_lamp_dim", 0f);
            RenderingServer.GlobalShaderParameterSet("ms2_night_glow", 0f);
            RenderingServer.GlobalShaderParameterSet("ms2_env_tone", Vector3.One);
            RenderingServer.GlobalShaderParameterSet("ms2_fog", new Vector4(0, 100000, 0, 1f));
            RenderingServer.GlobalShaderParameterSet("ms2_hfog_color", Vector3.One);
            var g = s.Raw
                ? new Vector3(s.Upper, s.Lower, s.Density)
                : Ms2.Ui.FieldFog.HeightFogGlobal(true, s.Upper, s.Lower, s.Density * 100f) is var h ? new Vector3(h.Upper, h.Lower, h.Density) : Vector3.Zero;
            RenderingServer.GlobalShaderParameterSet("ms2_hfog", g);
            cam.Position = new Vector3(cols * Cell / 2f, s.Y, 0);
            // 2-unit-tall quad centered at s.Y (covers the center pixel while staying strictly on one side of +-2 seams)
            quads.AddChild(new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = new Vector2(Cell, 2f) }, MaterialOverride = fieldProbe,
                Position = new Vector3(Cell / 2f, s.Y, -100f),
            });
            var refMat = (ShaderMaterial)constProbe.Duplicate();
            refMat.SetShaderParameter("expected", ExpectedHeight(s));
            quads.AddChild(new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = new Vector2(Cell, Cell) }, MaterialOverride = refMat,
                Position = new Vector3(Cell + Cell / 2f, s.Y, -100f),
            });
        }
        wait = 3;
    }

    public override void _Process(double delta)
    {
        if (index >= TotalCases || --wait > 0) return;
        var img = vp.GetTexture().GetImage();
        if (index < Cases.Length)
        {
            var c = Cases[index];
            for (int i = 0; i < c.Depths.Length; i++)
            {
                int x = i * Cell + Cell / 2;
                float top = img.GetPixel(x, Cell / 4).R, bottom = img.GetPixel(x, Cell * 3 / 4).R;
                GD.Print($"fog share {c.Name} z {c.Depths[i]}: drawn {top:0.000} expected {bottom:0.000} ({Expected(c, c.Depths[i]):0.000})");
                if (MathF.Abs(top - bottom) > 2f / 255f) fails.Add($"{c.Name} z {c.Depths[i]}: {top:0.000} not {bottom:0.000}");
            }
        }
        else
        {
            var s = HeightSamples[index - Cases.Length];
            float drawn = img.GetPixel(Cell / 2, Cell / 2).R, expected = img.GetPixel(Cell + Cell / 2, Cell / 2).R;
            GD.Print($"hfog share {s.Name} y {s.Y}: drawn {drawn:0.000} expected {expected:0.000} ({ExpectedHeight(s):0.000})");
            if (MathF.Abs(drawn - expected) > 2f / 255f) fails.Add($"{s.Name} y {s.Y}: {drawn:0.000} not {expected:0.000}");
        }
        Next();
    }
}
