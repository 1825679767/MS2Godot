using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Render check (res://tests/light_form_render.tscn, no game data; needs a GPU, not headless): the light form a character
/// mesh draws with (character_lit's light_form, from the mesh's active material), read back as pixels. Each case builds one
/// synthetic quad through ModelBuilder.Build, draws it in a SubViewport of its own over black, and compares the centre pixel
/// with the value the client's form gives under one field light:
/// <list type="bullet">
/// <item>type 0 (MS2StandardMaterial): HandleMS2Light's MS2Light, N.L with the light's ambient by 1 - N.L, not clamped;</item>
/// <item>no material: the renderer's default NiStandardMaterial, the light's ambient into the ambient accumulator times the
/// material ambient, not clamped;</item>
/// <item>types 1-3 (MS2CharacterMaterial): the character light from the camera (SetSunDirection's light and rim directions,
/// also from a camera looking down), ColorBoost on the whole composite, not clamped;</item>
/// <item>MS2AlphaBoostMaterial (the swap of a blended mesh at an opacity above 1): MS2Light, the colour times the opacity;</item>
/// <item>an own light pair (PortraitView.OwnLights): type 0 takes the pair's direction, not the field's;</item>
/// <item>through a field camera (Field.FogLayer) with the Godot environment fog on: the depth fog applied by the shader once,
/// before the saturate, and no environment fog on top;</item>
/// <item>the same mesh placed in a field (ModelBuilder.BuildMesh with the instance colour, field_lit): a type 1-3 material
/// reads the npc's own pixel (the character light, its rim, ColorBoost, specular with the gloss map, skin band, normal map,
/// environment map), since the client picks the light by the material alone; type 0 still reads MS2Light.</item>
/// </list>
/// The quad faces Godot +z (file -y) at the origin; the camera looks at it from +z, so the view vector is the normal.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class LightFormRenderCheck : Node
{
    const int Size = 32;
    const float Fov = 40;
    readonly List<(string Name, SubViewport Vp, Func<Color, string> Check)> cases = new();
    readonly List<string> fails = new();
    ModelBuilder mb;

    // one field light: the sun at N.L = 0.5 on the quad, diffuse 0.6, ambient 0.4, no scene ambient, no specular, no point lights
    const float SunColor = 0.6f, SunAmbient = 0.4f, Ndl = 0.5f, SunSpecular = 0.5f;
    // the character light from a level camera: the camera direction tilted 30 degrees down, N.L = cos 30 on the quad
    static readonly float HalfLambert = Mathf.Pow(0.5f * Mathf.Cos(Mathf.DegToRad(30)) + 0.5f, 2f);

    /// <summary>A quad of half size 1 in the file's x-z plane, facing file -y (Godot +z).</summary>
    static ModelMesh Quad(string material, float ambient = 1f, float emissive = 0f, string tex = null)
    {
        var m = new ModelMesh
        {
            Name = "q", FileName = "q", Material = material,
            Positions = new float[] { -1, 0, -1, 1, 0, -1, 1, 0, 1, -1, 0, 1 },
            Normals = new float[] { 0, -1, 0, 0, -1, 0, 0, -1, 0, 0, -1, 0 },
            Indices = new[] { 0, 1, 2, 0, 2, 3 },
            Uvs = new float[] { 0, 0, 1, 0, 1, 1, 0, 1 },
            Ambient = new[] { ambient, ambient, ambient }, Diffuse = new float[] { 1, 1, 1 }, Emissive = new[] { emissive, emissive, emissive },
        };
        if (tex != null) m.Textures["base"] = tex;
        return m;
    }

    /// <summary>Builds the mesh as one model in a new viewport over black, the camera 10 in front of the quad. With
    /// <paramref name="fog"/> the camera carries the field's fog layer (1 << 20) and the environment has a dense white fog.
    /// <paramref name="at"/> moves the model and the camera together.</summary>
    Node3D Model(string name, Func<Color, string> check, ModelMesh mesh, Vector3? camPos = null, bool fog = false, Vector3 at = default)
    {
        var md = new ModelData { RootLocal = Xform.Identity };
        md.Meshes.Add(mesh);
        var vp = new SubViewport { Size = new Vector2I(Size, Size), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Disabled };
        var env = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black };
        // FogSkyAffect 0 keeps the background black, so an additive case reads only its own colour
        if (fog) { env.FogEnabled = true; env.FogLightColor = Colors.White; env.FogDensity = 1f; env.FogSkyAffect = 0f; }
        vp.AddChild(new WorldEnvironment { Environment = env });
        AddChild(vp);
        var cam = new Camera3D { Name = "Cam", Current = true, Fov = Fov, Compositor = Ms2Bloom.GammaOut() };   // the game's gamma conversion for views without bloom
        if (fog) cam.CullMask |= 1u << 20;
        vp.AddChild(cam);
        var root = mb.Build(md, name);
        vp.AddChild(root);
        root.Position = at;
        cam.LookAtFromPosition(at + (camPos ?? new Vector3(0, 0, 10)), at, Vector3.Up);
        cases.Add((name, vp, check));
        return root;
    }

    // a mesh as an npc's and as a placed model's, drawn from the same camera under the same fog: the two views must match
    readonly List<(string Name, float Apart)> pairs = new();

    /// <summary>Two views of a mesh made by <paramref name="make"/>: through the npc build and through the field build, both by
    /// a field camera. <paramref name="apart"/>: the least green difference from the type 0 pixel, so that a pair both of
    /// whose sides fell back to MS2Light fails too.</summary>
    void Pair(string name, Func<ModelMesh> make, Vector3? camPos = null, Vector3 turn = default, float apart = 0.02f)
    {
        void Turn(Node3D n) => n.RotationDegrees = turn;
        Turn(Model(name + "_npc", null, make(), camPos, fog: true));
        foreach (var (tag, material) in new[] { ("_placed", (string)null), ("_type0", "MS2StandardMaterial") })
        {
            var m = make();
            if (material != null) m.Material = material;
            var holder = Model(name + tag, null, m, camPos, fog: true);
            // the field's own build in the place of the npc's: no MaterialColor (alpha 0), the file's axes turned as the field's root does
            foreach (var c in holder.GetChildren()) { holder.RemoveChild(c); c.QueueFree(); }
            holder.AddChild(new MeshInstance3D { Mesh = mb.BuildMesh(m, skin: false, instanceColor: true, fieldColor: new Color(1, 1, 1, 0)), RotationDegrees = new Vector3(-90, 0, 0) });
            Turn(holder);
            // field_lit adds the sun's share in light(), by the field sun's shadow: a sun without a shadow map
            holder.GetParent().AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 30, 0) });
        }
        pairs.Add((name, apart));
    }

    /// <summary>
    /// SetSunDirection @0x14107b050 (unit_14107ac30_tcreatecharinfo.cpp:262-281) step by step, for a camera direction
    /// <paramref name="dir"/> in Godot's frame: in Gamebryo's (x, y, z) = Godot's (x, -z, y), the flat direction and the
    /// direction both turned by Matrix3::MakeRotation(-30 degrees, (0, 0, 1) x dir) (Foundation/efd/Win32/Matrix3_Win32.cpp:127-152,
    /// the axis not unitised), times the point as rows; yaw 0. Returns the character light and the rim direction in Godot's frame.
    /// </summary>
    static (Vector3 Light, Vector3 Rim) SunDirection(Vector3 dir)
    {
        var d = new Vector3(dir.X, -dir.Z, dir.Y);
        var flat = new Vector3(d.X, d.Y, 0).Normalized();
        var axis = new Vector3(0, 0, 1).Cross(d);
        float angle = -Mathf.DegToRad(30), sn = Mathf.Sin(angle), cs = Mathf.Cos(angle), omcs = 1 - cs;
        float x = axis.X, y = axis.Y, z = axis.Z;
        var r0 = new Vector3(x * x * omcs + cs, x * y * omcs + z * sn, x * z * omcs - y * sn);
        var r1 = new Vector3(x * y * omcs - z * sn, y * y * omcs + cs, y * z * omcs + x * sn);
        var r2 = new Vector3(x * z * omcs + y * sn, y * z * omcs - x * sn, z * z * omcs + cs);
        Vector3 Rot(Vector3 p) => new(r0.Dot(p), r1.Dot(p), r2.Dot(p));
        Vector3 G(Vector3 p) => new(p.X, p.Z, -p.Y);
        return (G(Rot(flat)), G(Rot(d)));
    }

    // the read-back value in the space the shader writes (calibrated: an emissive 0.5 quad with no light)
    bool srgbReadback;
    float Lin(float v) => srgbReadback ? (v <= 0.04045f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f)) : v;
    float G(Color c) => Lin(c.G);

    Func<Color, string> Grey(float want, string what) => c =>
        Mathf.Abs(Lin(c.R) - want) <= 0.03f && Mathf.Abs(Lin(c.G) - want) <= 0.03f && Mathf.Abs(Lin(c.B) - want) <= 0.03f
            ? null : $"{what}: got ({Lin(c.R):F3}, {Lin(c.G):F3}, {Lin(c.B):F3}), want {want:F3}";

    public override async void _Ready()
    {
        mb = new ModelBuilder(null, null);
        // ModelBuilder reads textures from the packs; the textured cases preload a 0.5 grey into its cache (no game data here)
        var img = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
        img.Fill(new Color(0.5f, 0.5f, 0.5f));
        var cache = (Dictionary<string, Texture2D>)typeof(ModelBuilder).GetField("textures", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(mb);
        cache["half.dds"] = ImageTexture.CreateFromImage(img);
        float tex = img.GetPixel(0, 0).R;   // 128 / 255
        ImageTexture SolidTex(Color c) { var im = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8); im.Fill(c); return ImageTexture.CreateFromImage(im); }
        var lowAlphaBase = SolidTex(new Color(0.8f, 0.8f, 0.8f, 0.1f));
        var zeroAlphaBase = SolidTex(new Color(0.8f, 0.8f, 0.8f, 0f));
        var envGrey = SolidTex(new Color(0.6f, 0.6f, 0.6f, 1f));
        // 4x4 quadrant env texture: top-left red, top-right green, bottom-left blue, bottom-right yellow
        var quadImg = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
                quadImg.SetPixel(x, y, y < 2 ? (x < 2 ? Colors.Red : Colors.Green) : (x < 2 ? Colors.Blue : Colors.Yellow));
        cache["low_alpha.dds"] = lowAlphaBase;
        cache["zero_alpha.dds"] = zeroAlphaBase;
        cache["env60.dds"] = envGrey;
        cache["env_quad.dds"] = ImageTexture.CreateFromImage(quadImg);
        float baseRgb = lowAlphaBase.GetImage().GetPixel(0, 0).R;
        float baseA = lowAlphaBase.GetImage().GetPixel(0, 0).A;
        float envV = envGrey.GetImage().GetPixel(0, 0).R;

        // the field light travels down and back onto the quad: l = -dir = 0.5 * n + 0.866 * up
        var n = new Vector3(0, 0, 1);
        var sunDir = -(n * Ndl + Vector3.Up * Mathf.Sqrt(1 - Ndl * Ndl));
        RenderingServer.GlobalShaderParameterSet("ms2_sun_dir", sunDir);
        RenderingServer.GlobalShaderParameterSet("ms2_sun_color", new Vector3(SunColor, SunColor, SunColor));
        RenderingServer.GlobalShaderParameterSet("ms2_sun_ambient", new Vector3(SunAmbient, SunAmbient, SunAmbient));
        // the sun's specular reaches only the specular cases (the others have no enabled specular property)
        RenderingServer.GlobalShaderParameterSet("ms2_sun_specular", new Vector3(SunSpecular, SunSpecular, SunSpecular));
        RenderingServer.GlobalShaderParameterSet("ms2_ambient", Vector3.Zero);
        RenderingServer.GlobalShaderParameterSet("ms2_light_count", 0f);
        // the height fog: white, full below y = -101 and none above -100, so only the height fog cases (at y = -200) take it
        RenderingServer.GlobalShaderParameterSet("ms2_hfog", new Vector3(-100, -101, 1));
        RenderingServer.GlobalShaderParameterSet("ms2_hfog_color", Vector3.One);
        // the depth fog for the fog-layer cases: near 0, far 20, the quad 10 away, so a share of 0.5 to black
        RenderingServer.GlobalShaderParameterSet("ms2_fog", new Vector4(0, 20, 0, 0));
        RenderingServer.GlobalShaderParameterSet("ms2_fog_color", Vector3.Zero);
        RenderingServer.GlobalShaderParameterSet("ms2_env_tone", Vector3.One);

        // calibration: emissive 0.5 with no material ambient or diffuse, so no light term
        var calib = Quad("MS2CharacterMaterial", ambient: 0, emissive: 0.5f);
        calib.Diffuse = new float[] { 0, 0, 0 };
        Model("calib_half", null, calib);

        // MS2Light (type 0): 0.6 * 0.5 + 0.4 * (1 - 0.5)
        float ms2 = SunColor * Ndl + SunAmbient * (1 - Ndl);
        Model("type0_ms2light", Grey(ms2, "type 0 under MS2Light"), Quad("MS2StandardMaterial"));
        // MS2GlassMaterial (ms2glassmaterial.cpp:21-24 passes kTypeName "MS2StandardMaterial" -> m_eMaterialType = 0):
        // lights under MS2Light, adds gloss * env reflection (untinted by sun_specular without a normal map), and raises
        // opacity by spec average via CalculateDiffuseOnlyAlpha before the alpha test (captures/02000002_-300_-150_1650_dropcube).
        Model("glass_ms2light", Grey(ms2, "MS2GlassMaterial under MS2Light"), Quad("MS2GlassMaterial"));
        var glassEnv = Quad("MS2GlassMaterial", tex: "low_alpha.dds");
        glassEnv.AlphaFlags = 0x12ED;   // Mix + alpha test GREATER 0 (as Item_Box_A01)
        glassEnv.EnvMap = "env60.dds";
        glassEnv.EnvU = new float[] { 1, 0, 0 };
        glassEnv.EnvV = new float[] { 0, 0, 1 };
        glassEnv.Textures["gloss"] = "half.dds";
        float glassSpec = envV * tex;
        float glassRgb = Mathf.Min(ms2 * baseRgb + glassSpec, 1f);
        float glassA = Mathf.Min(baseA + glassSpec, 1f);
        Model("glass_env_opacity", Grey(glassRgb * glassA, "MS2GlassMaterial env reflection + CalculateDiffuseOnlyAlpha"), glassEnv);
        // base alpha 0 with alpha test GREATER 0: CalculateDiffuseOnlyAlpha raises opacity above 0 before the alpha test
        var glassZero = Quad("MS2GlassMaterial", ambient: 0, tex: "zero_alpha.dds");
        glassZero.Diffuse = new float[] { 0, 0, 0 };
        glassZero.AlphaFlags = 0x12ED;
        glassZero.EnvMap = "env60.dds";
        glassZero.EnvU = new float[] { 1, 0, 0 };
        glassZero.EnvV = new float[] { 0, 0, 1 };
        glassZero.Textures["gloss"] = "half.dds";
        Model("glass_alpha_test_after_spec", Grey(glassSpec * glassSpec, "MS2GlassMaterial alpha test runs after CalculateDiffuseOnlyAlpha"), glassZero);
        // character material (per-pixel lighting) tints spherical env reflection by sun_specular (ms2standardmaterial.cpp:1534-1538)
        var chrEnv = Quad("MS2CharacterMaterial", ambient: 0);
        chrEnv.Diffuse = new float[] { 0, 0, 0 };
        chrEnv.EnvMap = "env60.dds";
        chrEnv.EnvU = new float[] { 1, 0, 0 };
        chrEnv.EnvV = new float[] { 0, 0, 1 };
        chrEnv.Textures["gloss"] = "half.dds";
        Model("char_env_sun_tint", Grey(envV * tex * SunSpecular, "character material env reflection tinted by sun_specular"), chrEnv);
        // spherical env UV orientation check: off-axis camera at (+10, -10, +10) looking at a +Z quad with env_u=(1,0,0),
        // env_v=(0,0,1) (file Z -> Godot +Y). r = reflect(-v, +Z) = (-1, +1, +1)/sqrt(3) -> u = 0.211, v = 0.211 (top-left red).
        // A flipped reflect sign, inverted v sign, or swapped env_u/env_v lands on yellow or blue instead of red.
        var envQuad = Quad("MS2StandardMaterial", ambient: 0);
        envQuad.Diffuse = new float[] { 0, 0, 0 };
        envQuad.EnvMap = "env_quad.dds";
        envQuad.EnvU = new float[] { 1, 0, 0 };
        envQuad.EnvV = new float[] { 0, 0, 1 };
        Model("env_uv_quadrant", c => Lin(c.R) > 0.9f && Lin(c.G) < 0.1f && Lin(c.B) < 0.1f ? null
            : $"spherical env UV quadrant: got ({Lin(c.R):F3}, {Lin(c.G):F3}, {Lin(c.B):F3}), want red (1, 0, 0)",
            envQuad, new Vector3(10, -10, 10));
        // own-lights glass quad: untinted env_spec must ignore ms2_env_tone (portrait/UI copies skip the field day/night tone)
        var ownGlassEnv = Quad("MS2GlassMaterial", ambient: 0);
        ownGlassEnv.Diffuse = new float[] { 0, 0, 0 };
        ownGlassEnv.EnvMap = "env60.dds";
        ownGlassEnv.EnvU = new float[] { 1, 0, 0 };
        ownGlassEnv.EnvV = new float[] { 0, 0, 1 };
        ownGlassEnv.Textures["gloss"] = "half.dds";
        PortraitView.OwnLights(Model("own_glass_env", Grey(glassSpec, "own-lights glass env reflection"), ownGlassEnv), -n);
        // NiStandardMaterial (no material): 0.6 * 0.5 + material ambient 1 * the light's ambient 0.4
        float nis = SunColor * Ndl + SunAmbient;
        Model("none_nistandard", Grey(nis, "a mesh with no material under NiStandardMaterial's light"), Quad(null));
        // the character light (type 1): half-lambert at N.L = cos 30, no rim facing the camera
        float chr = SunColor * HalfLambert + SunAmbient * (1 - HalfLambert);
        Model("type1_character", Grey(chr, "type 1 under the character light"), Quad("MS2CharacterMaterial"));

        // not clamped: emissive 1 over a 0.5 base map; type 0 keeps (1 + 0.5) * 0.5, NiStandardMaterial (1 + 0.7) * 0.5, the
        // character light (1 + its light) * 0.5: nothing is saturated before the 8-bit write (captures/02000110_450_1650_4350_char)
        Model("type0_unclamped", Grey((1 + ms2) * tex, "type 0 lit above 1 is not clamped"), Quad("MS2StandardMaterial", emissive: 1, tex: "half.dds"));
        Model("none_unclamped", Grey((1 + nis) * tex, "NiStandardMaterial lit above 1 is not clamped"), Quad(null, emissive: 1, tex: "half.dds"));
        Model("type1_unclamped", Grey((1 + chr) * tex, "the character light lit above 1 is not clamped"), Quad("MS2CharacterMaterial", emissive: 1, tex: "half.dds"));
        // ColorBoost scales the emissive and ambient too, not only the diffuse (PS 0x42a9d9d0: c18.x * col * albedo): emissive
        // 0.25 with no material diffuse or ambient at ColorBoost 2
        var boosted = Quad("MS2CharacterMaterial", ambient: 0, emissive: 0.25f);
        boosted.Diffuse = new float[] { 0, 0, 0 };
        boosted.ExtraFloats["ColorBoost"] = 2;
        Model("type1_color_boost", Grey(0.5f, "ColorBoost scales the whole composite"), boosted);
        // the diffuse term is inside the boost and the specular outside it (mad r0.xyz, c18.x, r0.yzw, r1: the spec is r1).
        // Diffuse 0.25 alone at ColorBoost 2: 2 * 0.25 * (sun * half-lambert + the sun's ambient * (1 - half-lambert)); the sun's
        // ambient share sits in the diffuse light, times the material diffuse. The specular alone at ColorBoost 4 (colour 1,
        // glossiness 1): the sun's specular 0.5 times N.H, H between the character light and the view (the camera's axis), not
        // boosted.
        var difBoost = Quad("MS2CharacterMaterial", ambient: 0);
        difBoost.Diffuse = new float[] { 0.25f, 0.25f, 0.25f };
        difBoost.ExtraFloats["ColorBoost"] = 2;
        Model("type1_boost_diffuse", Grey(2 * 0.25f * chr, "ColorBoost scales the diffuse term"), difBoost);
        var specBoost = Quad("MS2CharacterMaterial", ambient: 0);
        specBoost.Diffuse = new float[] { 0, 0, 0 };
        specBoost.SpecularOn = true; specBoost.Specular = new float[] { 1, 1, 1 }; specBoost.Glossiness = 1;
        specBoost.ExtraFloats["ColorBoost"] = 4;
        var levelL = -SunDirection(new Vector3(0, 0, -1)).Light;
        float nh = n.Dot((levelL + n).Normalized());
        Model("type1_boost_spec", Grey(SunSpecular * nh, "ColorBoost leaves the specular out"), specBoost);

        // the glow map joins the diffuse accumulator before HandleColorBoost (ms2standardmaterial.cpp:1541-1556, :652-662): the
        // glow 0.2 alone at ColorBoost 2 reads 0.4; type 0 has no ColorBoost, so its glow stays 0.2
        cache["glow20.dds"] = SolidTex(new Color(0.2f, 0.2f, 0.2f));
        ModelMesh Glow(string material, float boost)
        {
            var m = Quad(material, ambient: 0);
            m.Diffuse = new float[] { 0, 0, 0 };
            m.Textures["glow"] = "glow20.dds";
            m.ExtraFloats["ColorBoost"] = boost;
            return m;
        }
        Model("type1_glow", Grey(0.2f, "the glow map of a character material"), Glow("MS2CharacterMaterial", 1));
        Model("type1_glow_boost", Grey(0.4f, "ColorBoost scales the glow map"), Glow("MS2CharacterMaterial", 2));
        Model("type0_glow_boost", Grey(0.2f, "type 0 has no ColorBoost"), Glow("MS2StandardMaterial", 2));
        Model("none_glow", Grey(0.2f, "NiStandardMaterial's glow map"), Glow(null, 1));
        Model("chaos_glow", Grey(0f, "a chaos material applies no glow map"), Glow("MS2ChaosMaterial", 1));

        // the depth fog before the saturate (PS 0x42a9d9d0: the height fog's lrp v5.x, then the depth fog's mad by v6.x, then
        // the A8R8G8B8 write): emissive 1.6 under a 0.5 share to black stores 0.8; a saturate before the fog gives 0.5, and
        // Godot's environment fog on top (white, dense) would push it toward 1
        var fogged = Quad("MS2CharacterMaterial", ambient: 0, emissive: 1.6f);
        fogged.Diffuse = new float[] { 0, 0, 0 };
        Model("type1_fog_then_saturate", Grey(0.8f, "the depth fog before the saturate, no environment fog"), fogged, fog: true);

        // the height fog before the depth fog, and none on a mesh whose own alpha property has dest blend ONE
        // (NiStandardMaterial::GenerateDescriptor, NiStandardMaterial.cpp:687-697: bAdditive reads the dest factor only, not
        // the blend bit). Emissive 0.5 quads in the full height fog through a field camera (the depth fog half to black):
        // the opaque one is white, then 0.5; SRCALPHA / ONE (flags 0xD) and an unblended alpha property with dest ONE (0xC)
        // keep their 0.5, then 0.25; a SRCALPHA / INVSRCALPHA one (0x10ED, dest 7) at alpha 1 keeps the height fog as the
        // opaque one does, so a rule on the alpha property alone fails it
        var below = new Vector3(0, -200, 0);
        ModelMesh HfogQuad(int alphaFlags)
        {
            var m = Quad("MS2CharacterMaterial", ambient: 0, emissive: 0.5f);
            m.Diffuse = new float[] { 0, 0, 0 };
            m.AlphaFlags = alphaFlags;
            return m;
        }
        Model("hfog_opaque", Grey(0.5f, "the height fog on an opaque character mesh"), HfogQuad(-1), fog: true, at: below);
        Model("hfog_add", Grey(0.25f, "no height fog on a SRCALPHA / ONE character mesh"), HfogQuad(0xD), fog: true, at: below);
        Model("hfog_dest_one_unblended", Grey(0.25f, "no height fog on an unblended dest-ONE alpha property"), HfogQuad(0xC), fog: true, at: below);
        Model("hfog_blend", Grey(0.5f, "the height fog on a SRCALPHA / INVSRCALPHA character mesh"), HfogQuad(0x10ED), fog: true, at: below);

        // MS2AlphaBoostMaterial: a blended MS2CharacterMaterial mesh at material alpha 1.5 draws as type 0 times 1.5, saturated
        // into the 8-bit target with its opacity (CreateRenderTargetSurface @0x1416a3cd0), so over black it reads type 0 * 1.5
        ModelMesh Blended(bool boost)
        {
            var m = Quad("MS2CharacterMaterial", tex: "half.dds");
            m.AlphaFlags = 0xED; m.MaterialAlpha = 1.5f; m.AlphaBoost = boost;
            return m;
        }
        Model("boost_off", null, Blended(false));
        Model("boost_on", null, Blended(true));

        // an own light pair: the pair's light straight onto the quad (N.L = 1), diffuse 0.9, ambient 0.9 (material ambient 0
        // here, so only the diffuse shows); type 0 follows the pair's direction, the character light still the camera's
        var ownDir = -n;
        PortraitView.OwnLights(Model("own_type0", Grey(0.9f, "type 0 under an own pair follows its direction"), Quad("MS2StandardMaterial", ambient: 0)), ownDir);
        PortraitView.OwnLights(Model("own_none", Grey(0.9f, "NiStandardMaterial under an own pair follows its direction"), Quad(null, ambient: 0)), ownDir);
        PortraitView.OwnLights(Model("own_type1", Grey(0.9f * HalfLambert, "type 1 under an own pair keeps the camera's light"), Quad("MS2CharacterMaterial", ambient: 0)), ownDir);

        // a camera looking 60 degrees down (h = 0.5): SetSunDirection's light is not unit length and its down part is
        // sin 30 * h, and the rim direction is the camera direction turned down (not the flat direction turned by pitch + 30).
        // Under an own pair (diffuse 0.9, no material ambient) the quad reads 0.9 * (half-lambert + rim).
        var camPos = new Vector3(0, Mathf.Sin(Mathf.DegToRad(60)), Mathf.Cos(Mathf.DegToRad(60))) * 10;
        var (charL, rimL) = SunDirection(-camPos.Normalized());
        float Hl(Vector3 nn) => Mathf.Pow(0.5f * (-charL).Dot(nn) + 0.5f, 2f);
        // the quad (facing Godot +z) turned 60 degrees about x to face the camera: N.V = 1 at the centre, so no rim
        var nFace = camPos.Normalized();
        var faced = Model("type1_pitched", Grey(0.9f * Hl(nFace), "the character light from a camera looking down"),
            Quad("MS2CharacterMaterial", ambient: 0), camPos);
        faced.RotationDegrees = new Vector3(-60, 0, 0);
        PortraitView.OwnLights(faced, ownDir);
        // the quad turned 90 degrees to face up: N.V about cos 30, the rim at FresnelBoost 5, FresnelExponent 1. V is taken
        // through the sampled pixel's centre (Size / 2 + 0.5, half a pixel off the axis), where N.V is sin 60.65, not sin 60.
        var rimQuad = Quad("MS2CharacterMaterial", ambient: 0);
        rimQuad.ExtraFloats["FresnelBoost"] = 5;
        rimQuad.ExtraFloats["FresnelExponent"] = 1;
        var fwd = -camPos.Normalized();
        var right = fwd.Cross(Vector3.Up).Normalized();
        var camUp = right.Cross(fwd);
        float t = Mathf.Tan(Mathf.DegToRad(Fov / 2)) / Size;
        var view = -(fwd + right * t - camUp * t).Normalized();
        float rim = Mathf.Max(0, -rimL.Dot(Vector3.Up)) * 5 * (1 - view.Dot(Vector3.Up));
        var up = Model("type1_pitched_rim", Grey(0.9f * (Hl(Vector3.Up) + rim), "the rim from a camera looking down"), rimQuad, camPos);
        up.RotationDegrees = new Vector3(-90, 0, 0);
        PortraitView.OwnLights(up, ownDir);

        // models placed in a field with a character material: the npc's light
        cache["tilt.dds"] = SolidTex(new Color(0.75f, 0.5f, 0.93f));   // a normal map leaning along the tangent
        ModelMesh Char(string material, Action<ModelMesh> more = null, string tex = "half.dds")
        {
            var m = Quad(material, ambient: 0.5f, emissive: 0.1f, tex: tex);
            m.Tangents = new float[] { 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0 };
            m.Binormals = new float[] { 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1 };
            more?.Invoke(m);
            return m;
        }
        void Shiny(ModelMesh m) { m.SpecularOn = true; m.Specular = new float[] { 1, 1, 1 }; m.Glossiness = 4; m.Textures["gloss"] = "half.dds"; }
        // no base map (white): the lights of the two materials are then far enough apart to tell
        Pair("pair_character", () => Char("MS2CharacterMaterial", tex: null));
        Pair("pair_skin", () => Char("MS2CharacterSkinMaterial", tex: null));
        Pair("pair_hair", () => Char("MS2CharacterHairMaterial", tex: null));
        Pair("pair_boost", () => Char("MS2CharacterMaterial", m => m.ExtraFloats["ColorBoost"] = 2));
        Pair("pair_glow_boost", () => Char("MS2CharacterMaterial", m => { m.ExtraFloats["ColorBoost"] = 2; m.Textures["glow"] = "glow20.dds"; }));
        Pair("pair_specular", () => Char("MS2CharacterMaterial", Shiny));
        Pair("pair_normal", () => Char("MS2CharacterMaterial", m => { Shiny(m); m.Textures["normal"] = "tilt.dds"; }));
        Pair("pair_env", () => Char("MS2CharacterMaterial", m => { m.EnvMap = "env60.dds"; m.EnvU = new float[] { 1, 0, 0 }; m.EnvV = new float[] { 0, 0, 1 }; m.Textures["gloss"] = "half.dds"; }));
        Pair("pair_rim", () => Char("MS2CharacterMaterial", m => { m.ExtraFloats["FresnelBoost"] = 5; m.ExtraFloats["FresnelExponent"] = 1; }), new Vector3(0, 5, 8.66f), new Vector3(-90, 0, 0), 0.05f);
        Pair("pair_blend", () => Char("MS2CharacterMaterial", m => { m.AlphaFlags = 0x10ED; }, tex: null));

        for (int i = 0; i < 4; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var px = new Dictionary<string, Color>();
        foreach (var (name, vp, _) in cases) px[name] = vp.GetTexture().GetImage().GetPixel(Size / 2, Size / 2);
        float half = px["calib_half"].R;
        srgbReadback = Mathf.Abs(half - 0.5f) > 0.05f;
        GD.Print($"light_form_render: calibration emissive 0.5 reads {half:F3} ({(srgbReadback ? "sRGB" : "linear")} readback)");
        if (Mathf.Abs(Lin(half) - 0.5f) > 0.03f) fails.Add($"calibration: emissive 0.5 reads {Lin(half):F3}");
        foreach (var (name, _, check) in cases)
        {
            if (check == null) continue;
            var err = check(px[name]);
            GD.Print($"light_form_render: {name} {G(px[name]):F3} {(err == null ? "ok" : "FAIL")}");
            if (err != null) fails.Add($"{name}: {err}");
        }
        foreach (var (name, apart) in pairs)
        {
            Color a = px[name + "_npc"], b = px[name + "_placed"], c = px[name + "_type0"];
            float d = Mathf.Max(Mathf.Abs(Lin(a.R) - Lin(b.R)), Mathf.Max(Mathf.Abs(Lin(a.G) - Lin(b.G)), Mathf.Abs(Lin(a.B) - Lin(b.B))));
            bool ok = d <= 0.008f && Mathf.Abs(G(a) - G(c)) >= apart;
            GD.Print($"light_form_render: {name} npc ({Lin(a.R):F3}, {G(a):F3}, {Lin(a.B):F3}) placed ({Lin(b.R):F3}, {G(b):F3}, {Lin(b.B):F3}) type 0 {G(c):F3} {(ok ? "ok" : "FAIL")}");
            if (!ok) fails.Add($"{name}: a placed model's pixel is {d:F3} from the npc's (type 0 reads {G(c):F3}, the npc {G(a):F3})");
        }
        float off = G(px["boost_off"]), on = G(px["boost_on"]);
        // without the swap the mesh is type 1 (the character light); with it MS2Light times the opacity, at an
        // opacity saturated to 1 (an unsaturated 1.5 would weigh it by 1.5 again)
        float want = Mathf.Min(ms2 * tex * 1.5f, 1f);
        GD.Print($"light_form_render: boost off {off:F3} on {on:F3} (want {want:F3})");
        if (Mathf.Abs(on - want) > 0.03f) fails.Add($"alpha boost: on {on:F3}, want {want:F3}");

        // Day/night ms2_env_tone (0.5): untinted field env_spec (glass_env_opacity) dims its colour after CalculateDiffuseOnlyAlpha
        // (opacity stays glassA), while sun_specular-tinted char_env_sun_tint and own-lights own_glass_env stay unchanged.
        RenderingServer.GlobalShaderParameterSet("ms2_env_tone", new Vector3(0.5f, 0.5f, 0.5f));
        for (int i = 0; i < 4; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Color NightPx(string key) => cases.Find(c => c.Name == key).Vp.GetTexture().GetImage().GetPixel(Size / 2, Size / 2);
        float nightGlass = G(NightPx("glass_env_opacity"));
        float wantNightGlass = Mathf.Min(ms2 * baseRgb + glassSpec * 0.5f, 1f) * glassA;
        GD.Print($"light_form_render: glass_env_tone_night {nightGlass:F3} (want {wantNightGlass:F3})");
        if (Mathf.Abs(nightGlass - wantNightGlass) > 0.03f) fails.Add($"glass_env_tone_night: got {nightGlass:F3}, want {wantNightGlass:F3}");
        float nightChar = G(NightPx("char_env_sun_tint"));
        float wantNightChar = envV * tex * SunSpecular;
        GD.Print($"light_form_render: char_env_tone_night {nightChar:F3} (want {wantNightChar:F3})");
        if (Mathf.Abs(nightChar - wantNightChar) > 0.03f) fails.Add($"char_env_tone_night: got {nightChar:F3}, want {wantNightChar:F3}");
        float nightOwn = G(NightPx("own_glass_env"));
        GD.Print($"light_form_render: own_glass_env_tone_night {nightOwn:F3} (want {glassSpec:F3})");
        if (Mathf.Abs(nightOwn - glassSpec) > 0.03f) fails.Add($"own_glass_env_tone_night: got {nightOwn:F3}, want {glassSpec:F3}");
        RenderingServer.GlobalShaderParameterSet("ms2_env_tone", Vector3.One);
        foreach (var (name, vp, _) in cases)
        {
            bool own = false;
            if (vp.GetNodeOrNull<Camera3D>("Cam")?.Compositor?.CompositorEffects is { } effects)
                foreach (var e in effects) own |= e is Ms2Bloom { Ready: true, Failed: false };
            if (!own) fails.Add($"{name}: the view has no working Ms2Bloom conversion");
        }
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "light_form_render: ALL OK" : $"light_form_render: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
