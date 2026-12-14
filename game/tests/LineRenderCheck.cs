using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Render check (res://tests/line_render.tscn, no game data; needs a GPU, not headless): a line list mesh
/// (ModelBuilder.BuildLineMesh) draws the colour the client's NiStandardMaterial gives a mesh with no normals, in the field's
/// gamma space: the emissive plus, under LIGHTING_E_A_D, the material ambient times the scene ambient (ms2_ambient); under
/// LIGHTING_E the ambient term is off. Each case draws horizontal lines over black in a SubViewport of its own, converted
/// through Ms2Bloom.GammaOut() as the game's views without bloom, and compares the brightest pixel of the centre column with
/// the centre of a reference quad that writes the expected gamma value unlit (as field_lit's ALBEDO). Quits with 0 when all hold, else 1.
/// </summary>
public partial class LineRenderCheck : Node
{
    const int Size = 32;
    readonly List<(string Name, SubViewport Vp, SubViewport Ref)> cases = new();
    readonly List<string> fails = new();

    /// <summary>Horizontal lines half a unit apart over the camera's view (about two pixels apart: never two in one pixel row,
    /// so a blended line is read over black alone).</summary>
    static ModelMesh Lines(float[] emissive, float[] ambient, int vertexColorFlags, int alphaFlags = -1, float alpha = 1f)
    {
        var pos = new List<float>();
        var idx = new List<int>();
        for (int i = 0; i <= 12; i++)
        {
            float y = -3f + i * 0.5f;
            idx.Add(pos.Count / 3); pos.AddRange(new[] { -6f, y, 0f });
            idx.Add(pos.Count / 3); pos.AddRange(new[] { 6f, y, 0f });
        }
        return new ModelMesh
        {
            Name = "lines", FileName = "lines", Lines = true, Positions = pos.ToArray(), Indices = idx.ToArray(),
            Ambient = ambient, Diffuse = new float[] { 1, 1, 1 }, Emissive = emissive, VertexColorFlags = vertexColorFlags,
            AlphaFlags = alphaFlags, MaterialAlpha = alpha,
        };
    }

    SubViewport View()
    {
        var vp = new SubViewport { Size = new Vector2I(Size, Size), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Disabled };
        vp.AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black } });
        AddChild(vp);
        vp.AddChild(new Camera3D { Name = "Cam", Current = true, Fov = 40, Position = new Vector3(0, 0, 10), Compositor = Ms2Bloom.GammaOut() });
        return vp;
    }

    static Shader refShader;

    /// <summary>A view of a quad that writes <paramref name="c"/> unlit in gamma space (the value expected of the lines).</summary>
    SubViewport Reference(float c)
    {
        refShader ??= new Shader { Code = "shader_type spatial;\nrender_mode unshaded;\nuniform vec3 c;\nvoid fragment() { ALBEDO = c; }\n" };
        var mat = new ShaderMaterial { Shader = refShader };
        mat.SetShaderParameter("c", new Vector3(c, c, c));
        var vp = View();
        vp.AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(12, 6), Material = mat } });
        return vp;
    }

    void Case(string name, ModelMesh m, float expect)
    {
        var vp = View();
        vp.AddChild(new MeshInstance3D { Mesh = ModelBuilder.BuildLineMesh(m) });
        cases.Add((name, vp, Reference(expect)));
    }

    public override async void _Ready()
    {
        RenderingServer.GlobalShaderParameterSet("ms2_ambient", new Vector3(1, 1, 1));
        var dark = new float[] { 0, 0, 0 };
        var half = new float[] { 0.5f, 0.5f, 0.5f };
        // emissive alone: the gamma value, not converted as an sRGB albedo
        Case("emissive 0.5", Lines(half, dark, -1), 0.5f);
        // no vertex colour property: LIGHTING_E_A_D, the ambient times ms2_ambient (1) adds
        Case("ambient 0.5, E_A_D (no property)", Lines(dark, half, -1), 0.5f);
        // the property with the lighting bit set: LIGHTING_E_A_D
        Case("ambient 0.5, E_A_D (flags 8)", Lines(dark, half, 8), 0.5f);
        // the property with the lighting bit clear: LIGHTING_E, emissive only
        Case("ambient 0.5, E (flags 0)", Lines(dark, half, 0), 0f);
        // both terms add
        Case("emissive 0.25 + ambient 0.25", Lines(new float[] { 0.25f, 0.25f, 0.25f }, new float[] { 0.25f, 0.25f, 0.25f }, -1), 0.5f);
        // blended at material alpha 0.5 over black: half the colour
        Case("emissive 1, alpha 0.5", Lines(new float[] { 1, 1, 1 }, dark, -1, 0xED, 0.5f), 0.5f);

        for (int i = 0; i < 4; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        foreach (var (name, vp, rf) in cases)
        {
            var got = Brightest(vp);
            var want = Px(rf);
            bool ok = Mathf.Abs(got.R - want.R) <= 0.02f && Mathf.Abs(got.G - want.G) <= 0.02f && Mathf.Abs(got.B - want.B) <= 0.02f;
            GD.Print($"line_render: {name}: {got.R:F3} want {want.R:F3} {(ok ? "ok" : "FAIL")}");
            if (!ok) fails.Add($"{name}: {got.R:F3} want {want.R:F3}");
        }
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "line_render: ALL OK" : $"line_render: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>The brightest pixel of the view's centre column (a line's row).</summary>
    static Color Brightest(SubViewport vp)
    {
        var img = vp.GetTexture().GetImage();
        var best = Colors.Black;
        for (int y = 0; y < vp.Size.Y; y++)
        {
            var c = img.GetPixel(vp.Size.X / 2, y);
            if (c.R + c.G + c.B > best.R + best.G + best.B) best = c;
        }
        return best;
    }

    static Color Px(SubViewport vp) => vp.GetTexture().GetImage().GetPixel(vp.Size.X / 2, vp.Size.Y / 2);
}
