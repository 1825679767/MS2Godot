using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
/// the field's own light does not; its boost of the field's own lamps (flag 8, ms2_fx_lamp) reaches the placed one alone;
/// and through a window's camera no field light arrives.
/// The lit surface form (EffectMesh.Surface) the same way against the model: each material with a specular, with a normal map,
/// a gloss map and a specular, and with an environment map, the glass, the hair's tangent map and the dye of a colour control
/// map. A character material's particle quad takes a near light per pixel as the model does, and a SoftParticlesMaterial
/// system fades in front of a wall by the share of its depth, with the option on alone.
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
    // a surface's maps and numbers on a quad, and the material kinds it is drawn with
    static readonly (string Name, string[] Materials, Action<ModelMesh> Set)[] Surfaces =
    {
        ("specular", new[] { null, "MS2StandardMaterial", "MS2CharacterMaterial", "MS2CharacterSkinMaterial", "MS2GlassMaterial" }, Specular),
        ("normal, gloss and specular", new[] { null, "MS2StandardMaterial", "MS2CharacterMaterial" }, m => { Specular(m); Frame(m); m.Textures["normal"] = "bump"; m.Textures["gloss"] = "gloss"; }),
        ("environment", new[] { null, "MS2StandardMaterial", "MS2CharacterMaterial", "MS2GlassMaterial" }, m => { m.EnvMap = "env"; m.EnvU = new[] { 1f, 0, 0 }; m.EnvV = new[] { 0f, 0, 1 }; m.Textures["gloss"] = "gloss"; }),
        ("hair", new[] { "MS2CharacterHairMaterial" }, m => { Specular(m); Frame(m); m.Textures["shader1"] = "bump"; }),
        ("dye", new[] { "MS2CharacterMaterial" }, m => { m.Textures["shader0"] = "dye"; m.ExtraColors["OverrideColor0"] = new[] { 0.9f, 0.2f, 0.1f, 1f }; m.ExtraColors["OverrideColor1"] = new[] { 0.1f, 0.7f, 0.3f, 1f }; m.ExtraColors["OverrideColor2"] = new[] { 0.2f, 0.3f, 0.9f, 1f }; }),
    };
    static void Specular(ModelMesh m) { m.SpecularOn = true; m.Specular = new[] { 0.35f, 0.3f, 0.25f }; m.Glossiness = 6; }
    static void Frame(ModelMesh m)
    {
        m.Tangents = new float[] { 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0 };
        m.Binormals = new float[] { 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1 };
        m.Uvs = new float[] { 0, 1, 1, 1, 1, 0, 0, 0 };
    }
    readonly List<string> fails = new();
    ModelBuilder mb;

    public override async void _Ready()
    {
        mb = new ModelBuilder(null, null);
        var cache = (Dictionary<string, Texture2D>)typeof(ModelBuilder).GetField("textures", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(mb);
        foreach (var (n, c) in new[] { ("bump", new Color(0.65f, 0.4f, 0.93f)), ("gloss", new Color(0.7f, 0.5f, 0.9f)), ("env", new Color(0.2f, 0.15f, 0.25f)), ("dye", new Color(0.6f, 0.3f, 0, 0.7f)) })
        {
            var im = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8); im.Fill(c);
            cache[n] = ImageTexture.CreateFromImage(im);
        }
        Globals();
        var pairs = new List<(string Name, SubViewport Fx, SubViewport Model)>();
        foreach (var (kn, mat) in Kinds)
            foreach (var (vn, cam) in Views)
                pairs.Add(($"{kn}, {vn}", Fx(mat, cam, false), Model(mat, cam)));
        int plain = pairs.Count;
        foreach (var (sn, mats, set) in Surfaces)
            foreach (var mat in mats)
                foreach (var (vn, cam) in Views)
                    pairs.Add(($"{mat ?? "no material"} with {sn}, {vn}", Fx(mat, cam, false, set: set), Model(mat, cam, set)));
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
                // what the surface adds must be there: the plain quad's pixel is not it (from the front, where a specular shows)
                if (count == 0 && name.EndsWith(", front", StringComparison.Ordinal) && pairs.FindIndex(p => p.Name == name) >= plain && Kinds.Any(k => name.StartsWith((k.Material ?? "no material") + " with") && Near(a, none[$"{k.Name}, {name[(name.LastIndexOf(", ") + 2)..]}"], 0.004f)))
                    fails.Add($"{at}: the surface adds nothing {Str(a)}");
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
        // the field's own lamp (flag 8), by day and then with the hour's boost of 2.5 in its rows
        RenderingServer.GlobalShaderParameterSet("ms2_fx_lamp", 1f);
        Light(0, new(3, 5, 12), 8, new(0.2f, 0.12f, 0.04f), Vector3.Zero, 0.4f, 0.09f);
        await Frames();
        Color day = Px(skill), placedDay = Px(placed);
        RenderingServer.GlobalShaderParameterSet("ms2_fx_lamp", 0.4f);
        Light(0, new(3, 5, 12), 8, new(0.5f, 0.3f, 0.1f), Vector3.Zero, 0.4f, 0.09f);
        await Frames();
        GD.Print($"effect field light check: own lamp by day {Str(day)}, boosted {Str(Px(skill))}; placed {Str(placedDay)}, {Str(Px(placed))}");
        if (!Near(day, Px(skill), 0.008f)) fails.Add("a skill effect takes the hour's boost of the field's lamps");
        if (Px(placed).R < placedDay.R + 0.02f) fails.Add("a field-placed effect does not take the hour's boost of the field's lamps");
        RenderingServer.GlobalShaderParameterSet("ms2_fx_lamp", 1f);
        RenderingServer.GlobalShaderParameterSet("ms2_fx_own", 0f);
        await Quads();
        foreach (var f in fails) GD.Print("effect field light check: FAIL " + f);
        GD.Print($"effect field light check: {pairs.Count} pairs, {(fails.Count == 0 ? "OK" : "FAIL")}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>The particle quads' two forms: a character material's near light per pixel (a quad 40 wide with a light 6 in
    /// front of its middle, whose corners it hardly reaches), and the soft fade.</summary>
    async System.Threading.Tasks.Task Quads()
    {
        Light(0, new(0, 0, 6), 0, new(0.5f, 0.3f, 0.1f), Vector3.Zero, 0.4f, 0.2f);
        RenderingServer.GlobalShaderParameterSet("ms2_light_count", 1f);
        SubViewport quad = System("MS2CharacterMaterial", null, null), mesh = Model("MS2CharacterMaterial", new(0, 0, 100), m => { for (int i = 0; i < m.Positions.Length; i++) m.Positions[i] *= 50; });
        await Frames();
        GD.Print($"effect field light check: character quad {Str(Px(quad))} model {Str(Px(mesh))}");
        if (!Near(Px(quad), Px(mesh))) fails.Add($"a character material's quad draws {Str(Px(quad))}, the model {Str(Px(mesh))}");
        RenderingServer.GlobalShaderParameterSet("ms2_light_count", 0f);
        var soft = new List<(string Name, float Share, SubViewport Vp)>();
        foreach (bool on in new[] { true, false })
        {
            EffectInstance.SoftParticles = on;
            soft.Add(($"option {on}, a wall 100 behind", on ? 0.25f : 1f, System("SoftParticlesMaterial", null, 100)));
            soft.Add(($"option {on}, a wall 100 behind, SoftDepth 200", on ? 0.5f : 1f, System("SoftParticlesMaterial", 200, 100)));
            soft.Add(($"option {on}, nothing behind", 1f, System("SoftParticlesMaterial", null, null)));
            soft.Add(($"option {on}, no soft material", 1f, System(null, null, 100)));
        }
        EffectInstance.SoftParticles = false;
        await Frames();
        Color whole = Px(soft[^1].Vp);
        if (whole.R < 0.1f) fails.Add($"the soft case draws nothing {Str(whole)}");
        foreach (var (name, share, vp) in soft)
        {
            GD.Print($"effect field light check: soft particles, {name}: {Str(Px(vp))} of {Str(whole)}");
            if (!Near(Px(vp), whole * share)) fails.Add($"soft particles, {name}: {Str(Px(vp))}, want {share} of {Str(whole)}");
        }
    }

    /// <summary>One quad of a particle system 40 wide at the origin facing the camera 100 away, a black wall
    /// <paramref name="wall"/> behind it.</summary>
    SubViewport System(string material, float? softDepth, float? wall)
    {
        var m = Quad(material);
        if (softDepth is { } sd) m.ExtraFloats["SoftDepth"] = sd;
        var sys = new ParticleSystemDef { Node = 0, Name = "p", AlphaFlags = 0xED, MaxParticles = 1, Material = new EffectMesh { Mesh = m, Node = 0 } };
        sys.Emitters.Add(new EmitterDef { Kind = EmitterKind.Box, Name = "e", Node = 0, Size = 20, Lifespan = 100, Rate = _ => 100, RateCtl = new TimeCtl() });
        var sc = new EffectScene { Duration = 10 };
        sc.Nodes.Add(new EffectNode { Name = "n" });
        sc.Systems.Add(sys);
        var vp = View(new(0, 0, 100));
        vp.AddChild(new EffectInstance(sc, mb, 10, 1));
        if (wall is { } d)
            vp.AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = new(100, 100) }, Position = new(0, 0, -d), MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colors.Black } });
        return vp;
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
        Set("ms2_sun_specular", new Vector3(0.3f, 0.25f, 0.2f));
        Set("ms2_fx_sun_specular", new Vector3(0.3f, 0.25f, 0.2f));
        Set("ms2_env_tone", new Vector3(0.7f, 0.8f, 0.9f));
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
        Row(0, pos, flags); Row(1, dif, constant); Row(2, amb, linear); Row(3, dif * 0.6f, 0.001f);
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

    SubViewport Fx(string material, Vector3 at, bool cycleLit, uint layers = 0, float dim = 1, Action<ModelMesh> set = null)
    {
        var quad = Quad(material);
        set?.Invoke(quad);
        for (int i = 0; i < 3; i++) { quad.Ambient[i] *= dim; quad.Diffuse[i] *= dim; }
        var sc = new EffectScene { Duration = 10 };
        sc.Nodes.Add(new EffectNode { Name = "n" });
        sc.Meshes.Add(new EffectMesh { Mesh = quad, Node = 0 });
        var vp = View(at, layers);
        vp.AddChild(new EffectInstance(sc, mb, 10, 1, cycleLit: cycleLit));
        return vp;
    }

    SubViewport Model(string material, Vector3 at, Action<ModelMesh> set = null)
    {
        var md = new ModelData { RootLocal = Xform.Identity };
        var quad = Quad(material);
        set?.Invoke(quad);
        md.Meshes.Add(quad);
        var vp = View(at);
        vp.AddChild(mb.Build(md, "m"));
        return vp;
    }

    static Color Px(SubViewport vp) => vp.GetTexture().GetImage().GetPixel(Size / 2, Size / 2);
    static bool Near(Color a, Color b, float e = 0.012f) => Mathf.Abs(a.R - b.R) <= e && Mathf.Abs(a.G - b.G) <= e && Mathf.Abs(a.B - b.B) <= e;
    static string Str(Color c) => $"({c.R:F3} {c.G:F3} {c.B:F3})";
}
