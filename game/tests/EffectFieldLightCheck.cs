using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Render check (res://tests/effect_field_light.tscn, no game data; needs a GPU, not headless): an effect mesh takes the
/// field's lights as a model with the same material does. The effect shader's LightDecl and character_lit.gdshader build the
/// same client fragments (Light, MS2Light, MS2CharacterLight; character_lit's are checked against the client's draws), so each
/// case draws one quad through both and compares the centre pixels: every material kind (none, MS2StandardMaterial,
/// MS2CharacterMaterial with a ColorBoost and its own Fresnel numbers, MS2CharacterSkinMaterial) facing the camera, tilted (the
/// rim) and from behind the sun, under the sun alone, with a point light, and with a spot light that has an ambient colour.
/// Then the day and night cycle's own lamp (flag 4 of a light's row 0): a field-placed effect takes it, a skill effect with
/// the field's own light does not; and through a window's camera no field light arrives.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class EffectFieldLightCheck : Node
{
    const int Size = 32;
    static readonly (string Name, string Material)[] Kinds =
    {
        ("no material", null), ("standard", "MS2StandardMaterial"), ("character", "MS2CharacterMaterial"), ("skin", "MS2CharacterSkinMaterial"),
    };
    static readonly (string Name, Vector3 Cam)[] Views =
    {
        ("front", new(0, 0, 10)), ("tilted", new(6.5f, 3, 4)), ("above", new(0, 8, 5)),
    };
    readonly List<string> fails = new();
    ModelBuilder mb;

    public override async void _Ready()
    {
        mb = new ModelBuilder(null, null);
        Globals();
        var pairs = new List<(string Name, SubViewport Fx, SubViewport Model)>();
        foreach (var (kn, mat) in Kinds)
            foreach (var (vn, cam) in Views)
                pairs.Add(($"{kn}, {vn}", Fx(mat, cam, false), Model(mat, cam)));
        var skill = Fx("MS2StandardMaterial", Views[0].Cam, false);
        var placed = Fx("MS2StandardMaterial", Views[0].Cam, true);
        var window = Fx("MS2CharacterMaterial", Views[0].Cam, false, 1u << 22, 0.4f);   // its own pair is bright
        var none = new Dictionary<string, Color>();
        foreach (var (ln, count, set) in new (string, int, Action)[]
        {
            ("sun alone", 0, () => { }),
            ("a point light", 1, () => Light(0, new(3, 5, 12), 0, new(0.5f, 0.3f, 0.1f), Vector3.Zero, 0.4f, 0.09f)),
            ("a spot light with an ambient colour", 2, () => Light(1, new(-4, 3, 14), 1 + 2, new(0.05f, 0.12f, 0.2f), new(0.06f, 0.03f, 0.05f), 0.5f, 0.03f)),
        })
        {
            set();
            RenderingServer.GlobalShaderParameterSet("ms2_light_count", (float)count);
            await Frames();
            foreach (var (name, fx, model) in pairs)
            {
                Color a = Px(fx), b = Px(model);
                string at = $"{name}, {ln}";
                if (!Near(a, b)) fails.Add($"{at}: the effect draws {Str(a)}, the model {Str(b)}");
                if (Math.Max(b.R, Math.Max(b.G, b.B)) > 0.98f || b.R < 0.02f) fails.Add($"{at}: the case is out of range {Str(b)}");
                if (count == 0) none[name] = a;
                else if (Near(a, none[name], 0.01f)) fails.Add($"{at}: the light changes nothing {Str(a)}");
                GD.Print($"effect field light check: {at}: effect {Str(a)} model {Str(b)}");
            }
        }
        // the window's own pair whatever the field's lights are
        Color win2 = Px(window);
        RenderingServer.GlobalShaderParameterSet("ms2_light_count", 0f);
        await Frames();
        if (win2.R > 0.95f || win2.R < 0.1f) fails.Add($"the window case is out of range {Str(win2)}");
        if (!Near(win2, Px(window), 0.004f)) fails.Add($"a window's effect takes the field's lights: {Str(win2)}, without {Str(Px(window))}");
        // the cycle's lamp: the first light flagged
        Color off = Px(skill);
        Light(0, new(3, 5, 12), 4, new(0.5f, 0.3f, 0.1f), Vector3.Zero, 0.4f, 0.09f);
        RenderingServer.GlobalShaderParameterSet("ms2_light_count", 1f);
        RenderingServer.GlobalShaderParameterSet("ms2_fx_own", 1f);
        await Frames();
        Color night = Px(skill), lamp = Px(placed);
        GD.Print($"effect field light check: lamp at night: skill effect {Str(night)} (day {Str(off)}), placed effect {Str(lamp)}; window {Str(win2)}");
        if (!Near(night, off, 0.004f)) fails.Add("a skill effect takes the cycle's lamp");
        if (lamp.R < off.R + 0.02f) fails.Add("a field-placed effect does not take the cycle's lamp");
        foreach (var f in fails) GD.Print("effect field light check: FAIL " + f);
        GD.Print($"effect field light check: {pairs.Count} pairs, {(fails.Count == 0 ? "OK" : "FAIL")}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Frames()
    {
        for (int i = 0; i < 4; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    static void Globals()
    {
        void Set(string n, Variant v) => RenderingServer.GlobalShaderParameterSet(n, v);
        Set("ms2_sun_dir", new Vector3(0.3f, -0.5f, -0.8f).Normalized());
        foreach (var p in new[] { "ms2_", "ms2_fx_" })
        {
            Set(p + "sun_color", new Vector3(0.35f, 0.3f, 0.25f));
            Set(p + "sun_ambient", new Vector3(0.05f, 0.08f, 0.12f));
            Set(p + "ambient", new Vector3(0.1f, 0.12f, 0.15f));
        }
        Set("ms2_sun_specular", Vector3.Zero);
        Set("ms2_fx_own", 0f);
        Set("ms2_light_count", 0f);
        Set("ms2_own_light", Vector4.Zero);
        Set("ms2_fog", new Vector4(0, 1, 0, 0));
        Set("ms2_fog_color", Vector3.Zero);
        Set("ms2_hfog", Vector3.Zero);
    }

    /// <summary>Light <paramref name="i"/>'s rows (ms2_lights.gdshaderinc): a spot points at the quad, 20 to 40 degrees.</summary>
    static void Light(int i, Vector3 pos, int flags, Vector3 dif, Vector3 amb, float constant, float linear)
    {
        void Row(int r, Vector3 v, float w) => RenderingServer.GlobalShaderParameterSet($"ms2_l{i}_{r}", new Vector4(v.X, v.Y, v.Z, w));
        Row(0, pos, flags); Row(1, dif, constant); Row(2, amb, linear); Row(3, Vector3.Zero, 0.001f);
        Row(4, (-pos).Normalized(), Mathf.Cos(Mathf.DegToRad(40))); Row(5, new(Mathf.Cos(Mathf.DegToRad(20)), 1, 0), 0);
    }

    /// <summary>A small quad facing file -y (Godot +z): small, so a light worked out at its corners reads as at its centre.</summary>
    static ModelMesh Quad(string material)
    {
        const float s = 0.4f;
        var m = new ModelMesh
        {
            Name = "q", FileName = "q", Material = material, Positions = new float[] { -s, 0, -s, s, 0, -s, s, 0, s, -s, 0, s },
            Normals = new float[] { 0, -1, 0, 0, -1, 0, 0, -1, 0, 0, -1, 0 }, Indices = new[] { 0, 1, 2, 0, 2, 3 },
            Ambient = new[] { 0.9f, 0.8f, 0.7f }, Diffuse = new[] { 0.8f, 0.9f, 1f }, Emissive = new[] { 0.05f, 0.04f, 0.03f },
        };
        if (material == "MS2CharacterMaterial") { m.ExtraFloats["ColorBoost"] = 1.2f; m.ExtraFloats["FresnelBoost"] = 3f; m.ExtraFloats["FresnelExponent"] = 2f; }
        return m;
    }

    SubViewport View(Vector3 at, uint layers = 0)
    {
        var vp = new SubViewport { Size = new Vector2I(Size, Size), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Disabled };
        vp.AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black } });
        AddChild(vp);
        var cam = new Camera3D { Name = "Cam", Current = true, Fov = 2, Compositor = Ms2Bloom.GammaOut() };
        cam.CullMask |= layers;
        vp.AddChild(cam);
        cam.LookAtFromPosition(at, Vector3.Zero, Vector3.Up);
        return vp;
    }

    SubViewport Fx(string material, Vector3 at, bool cycleLit, uint layers = 0, float dim = 1)
    {
        var quad = Quad(material);
        for (int i = 0; i < 3; i++) { quad.Ambient[i] *= dim; quad.Diffuse[i] *= dim; }
        var sc = new EffectScene { Duration = 10 };
        sc.Nodes.Add(new EffectNode { Name = "n" });
        sc.Meshes.Add(new EffectMesh { Mesh = quad, Node = 0 });
        var vp = View(at, layers);
        vp.AddChild(new EffectInstance(sc, mb, 10, 1, cycleLit: cycleLit));
        return vp;
    }

    SubViewport Model(string material, Vector3 at)
    {
        var md = new ModelData { RootLocal = Xform.Identity };
        md.Meshes.Add(Quad(material));
        var vp = View(at);
        vp.AddChild(mb.Build(md, "m"));
        return vp;
    }

    static Color Px(SubViewport vp) => vp.GetTexture().GetImage().GetPixel(Size / 2, Size / 2);
    static bool Near(Color a, Color b, float e = 0.012f) => Mathf.Abs(a.R - b.R) <= e && Mathf.Abs(a.G - b.G) <= e && Mathf.Abs(a.B - b.B) <= e;
    static string Str(Color c) => $"({c.R:F3} {c.G:F3} {c.B:F3})";
}
