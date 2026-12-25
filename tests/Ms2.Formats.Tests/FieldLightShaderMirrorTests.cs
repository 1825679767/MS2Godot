using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// A C# mirror of the field light terms in game/shaders/ms2_lights.gdshaderinc (ms2_light_atten, ms2_point_lights), pinned against
/// values worked out from the client's formulas (ms2materialnodelibrary.cpp MS2Light), and a text check that the shader still
/// holds the lines the mirror copies: change one without the other and a test fails.
/// </summary>
public class FieldLightShaderMirrorTests
{
    /// <summary>Attenuate = 1 / max(1, C + L d + Q d^2); a spot multiplies saturate((cos a - cos outer) / (cos inner - cos outer))
    /// raised to the exponent, 0 where that is 0. HLSL's saturate of x / 0 is 1 for x &gt; 0, else 0.</summary>
    static float Atten(float c, float l, float q, float d, bool spot, float ca, float cosOuter, float cosInner, float exponent)
    {
        float att = 1f / MathF.Max(1f, c + l * d + q * d * d);
        if (spot)
        {
            float diff = cosInner - cosOuter;
            float t = diff != 0f ? Math.Clamp((ca - cosOuter) / diff, 0f, 1f) : (ca > cosOuter ? 1f : 0f);
            att *= t <= 0f ? 0f : MathF.Pow(t, exponent);
        }
        return att;
    }

    /// <summary>One light's share of the diffuse accumulator: diffuse * max(0, N.L) * Attenuate + ambient * (1 - max(0, N.L)).</summary>
    static float Share(float diffuse, float ambient, float ndl, float att)
    {
        ndl = MathF.Max(ndl, 0f);
        return diffuse * (ndl * att) + ambient * (1f - ndl);
    }

    [Test]
    public void AttenuateIsOneOverTheClampedPolynomial()
    {
        Assert.That(Atten(1, 0, 0, 100, false, 0, 0, 0, 1), Is.EqualTo(1f));
        Assert.That(Atten(0.5f, 0.01f, 0, 100, false, 0, 0, 0, 1), Is.EqualTo(1f / 1.5f).Within(1e-6), "0.5 + 1 = 1.5");
        Assert.That(Atten(0, 0, 0.0001f, 100, false, 0, 0, 0, 1), Is.EqualTo(1f).Within(1e-6), "0.0001 * 1e4 = 1: 1/1");
        Assert.That(Atten(0, 0, 0.0002f, 100, false, 0, 0, 0, 1), Is.EqualTo(0.5f).Within(1e-6), "2 -> 1/2");
        Assert.That(Atten(0.05f, 0, 0, 10, false, 0, 0, 0, 1), Is.EqualTo(1f), "a sum under 1 never boosts");
    }

    [Test]
    public void SpotTermUsesTheAngleBandAndExponent()
    {
        float outer = MathF.Cos(30 * MathF.PI / 180), inner = MathF.Cos(20 * MathF.PI / 180);
        Assert.That(Atten(1, 0, 0, 0, true, 1f, outer, inner, 2), Is.EqualTo(1f).Within(1e-6), "inside the inner cone");
        Assert.That(Atten(1, 0, 0, 0, true, outer - 0.01f, outer, inner, 2), Is.EqualTo(0f), "outside the outer cone");
        float mid = (outer + inner) / 2;
        Assert.That(Atten(1, 0, 0, 0, true, mid, outer, inner, 2), Is.EqualTo(0.25f).Within(1e-6), "t = 0.5, exponent 2");
        // diff = 0 guard: a zero-width band is a step at the outer cosine
        Assert.That(Atten(1, 0, 0, 0, true, 0.9f, 0.8f, 0.8f, 3), Is.EqualTo(1f));
        Assert.That(Atten(1, 0, 0, 0, true, 0.7f, 0.8f, 0.8f, 3), Is.EqualTo(0f));
        Assert.That(Atten(1, 0, 0, 0, true, 0.8f, 0.8f, 0.8f, 3), Is.EqualTo(0f), "ca == outer is not above it");
    }

    [Test]
    public void AmbientTakesTheShareNdlLeavesAndIsNotAttenuated()
    {
        Assert.That(Share(2f, 0.5f, 1f, 0.5f), Is.EqualTo(1f), "facing: diffuse * att");
        Assert.That(Share(2f, 0.5f, 0f, 0.5f), Is.EqualTo(0.5f), "edge-on: all ambient");
        Assert.That(Share(2f, 0.5f, -1f, 0.1f), Is.EqualTo(0.5f), "facing away clamps N.L to 0");
        Assert.That(Share(2f, 0.5f, 0.5f, 0.5f), Is.EqualTo(0.5f + 0.25f), "2 * 0.25 + 0.5 * 0.5");
    }

    static string Include() => GameFile("shaders", "ms2_lights.gdshaderinc");

    internal static string GameFile(params string[] parts)
    {
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(new[] { dir.FullName, "game" }.Concat(parts).ToArray());
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        Assert.Fail($"game/{string.Join('/', parts)} not found above the test directory");
        return null!;
    }

    const int MaxLights = 24, Rows = 6;

    /// <summary>Global uniforms cannot be arrays, so each light row is its own vec4 global (FieldLights.Publish sets them) and
    /// ms2_point_lights is written out per light: every row must be declared in the include and in project.godot, and every
    /// light read, in order, behind its mask bit and the count.</summary>
    [Test]
    public void EveryLightRowIsAGlobalAndEveryLightIsRead()
    {
        string inc = Flat(Include()), project = GameFile("project.godot");
        for (int i = 0; i < MaxLights; i++)
        {
            for (int r = 0; r < Rows; r++)
            {
                Assert.That(inc, Does.Contain($"global uniform vec4 ms2_l{i}_{r};"), $"light {i} row {r} declared");
                Assert.That(project, Does.Contain($"\nms2_l{i}_{r}={{"), $"light {i} row {r} in project.godot");
            }
            string args = string.Join(", ", Enumerable.Range(0, Rows).Select(r => $"ms2_l{i}_{r}"));
            Assert.That(inc, Does.Contain(Flat($"if (count < {i + 1}) {{ return sum; }} if ((off & {1 << i}) == 0) {{ sum += ms2_point_light(p, n, {args}); }}")), $"light {i} read");
        }
    }

    /// <summary>The character materials' two light loops are written out the same way: every light read with its own six rows,
    /// in order, each behind the count. ms2_char_lights serves npcs (which take every light, mask 0) and placed models, so it
    /// takes the mask of the lights the client does not affect with the mesh; ms2_std_lights is character_lit's alone and
    /// has none.</summary>
    [TestCase("ms2_char_light.gdshaderinc", "ms2_char_lights", "if ((off & {1}) == 0) {{ ms2_char_light(p, n, v, ht, rim, {0}, diffuse, spec_light); }}")]
    [TestCase("character_lit.gdshader", "ms2_std_lights", "ms2_std_light(p, n, v, nis, {0}, diffuse, ambient, spec_light);")]
    public void CharacterLoopsReadEveryLight(string file, string loop, string call)
    {
        string src = Flat(GameFile("shaders", file));
        int start = src.IndexOf($"void {loop}(", StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThanOrEqualTo(0), $"{loop} not found");
        int end = src.IndexOf(" void ", start + 1, StringComparison.Ordinal);   // the next function
        string body = end < 0 ? src[start..] : src[start..end];
        var expect = new System.Text.StringBuilder();
        for (int i = 0; i < MaxLights; i++)
        {
            string args = string.Join(", ", Enumerable.Range(0, Rows).Select(r => $"ms2_l{i}_{r}"));
            expect.Append($"if (count < {i + 1}) {{ return; }} ").Append(string.Format(call, args, 1 << i)).Append(' ');
        }
        Assert.That(body, Does.Contain(Flat(expect.ToString())), $"{loop}: every light 0-{MaxLights - 1} in order, each behind the count");
    }

    /// <summary>A placed model with a character material (type 1-3) takes the character light in field_lit, from the one include
    /// the npc's shader reads (the client picks the light by the material's type, MS2StandardMaterial::Init @0x142754010).
    /// The pixels are compared in game/tests/LightFormRenderCheck.cs (a scene that needs a display).</summary>
    [Test]
    public void PlacedModelsAndNpcsReadOneCharacterLight()
    {
        string builder = Flat(GameFile("scripts", "ModelBuilder.cs"));
        foreach (string shader in new[] { "field_lit.gdshader", "character_lit.gdshader" })
        {
            string src = Flat(GameFile("shaders", shader));
            Assert.That(src, Does.Contain("ms2_char_light.gdshaderinc"), shader);
            Assert.That(src, Does.Contain("ms2_char_sun("), shader);
            Assert.That(src, Does.Contain("ms2_char_lights("), shader);
        }
        Assert.That(builder, Does.Contain("if (m.TakesCharacterLight()) SetCharacterLight(sm, m);"), "the field material's own values");
        Assert.That(builder, Does.Contain(Flat("static string CharacterDefines(ModelMesh m) => !m.TakesCharacterLight() ? \"\"")), "the field shader's form");
    }

    /// <summary>The glow map joins the diffuse accumulator (HandleMS2PostLightTextureApplication, ms2standardmaterial.cpp:1541-1556)
    /// before HandleColorBoost scales it (:652-662), so every glow sample of a type 1-3 material takes ColorBoost: the flash of
    /// a hit brightens the glow with the body. The pixels are in game/tests/LightFormRenderCheck.cs (type1_glow_boost).</summary>
    [Test]
    public void ColorBoostScalesTheGlowOfACharacterMaterial()
    {
        var glows = GameFile("shaders", "character_lit.gdshader").Split('\n').Where(l => l.Contains("map_sample(glow_tex")).ToArray();
        Assert.That(glows, Has.Length.EqualTo(3), "raster, flip book, path traced");
        Assert.That(glows, Has.All.Contains("* (glow_scale * boost);"));
        string field = Flat(GameFile("shaders", "field_lit.gdshader"));
        Assert.That(field, Does.Contain("extra += map_sample(glow_tex, 2, glow_uv).rgb * color_boost;"), "path traced");
        Assert.That(field, Does.Contain("vec3 g = map_sample(glow_tex, 2, glow_uv).rgb; #ifdef CHAR_LIGHT g *= color_boost; #endif c += g; c0 += g;"), "raster");
    }

    /// <summary>The field's glow map follows the one rule (<see cref="MeshDye.AddedGlow"/>): a chaos material adds none.</summary>
    [Test]
    public void TheFieldMaterialAddsTheGlowByTheSameRule() =>
        Assert.That(Flat(GameFile("scripts", "ModelBuilder.cs")), Does.Contain("var glow = m.AddedGlow() != null ? Texture(m.Textures[\"glow\"]) : null;"));

    /// <summary>Under the path tracer the traced sun leaves out what carries <c>Field.KeyLitLayer</c>, since the character light
    /// is that mesh's sun. A copy of a placed draw (a camera or trigger fade, a housing guide) carries it as the draw does,
    /// else it is lit twice while it shows.</summary>
    [TestCase("FieldFade.cs", "Name = \"fade\", Multimesh = one, Layers = 1u | Field.KeyLit(d.Mesh)")]
    [TestCase("TriggerFade.cs", "Name = CopyName, Multimesh = one, Layers = 1u | Field.KeyLit(d.Mesh)")]
    [TestCase("FieldCubes.Plan.cs", "Multimesh = mm, Layers = 1u | Field.KeyLit(mesh)")]
    [TestCase("PlotBuildGuideDraws.cs", "Multimesh = mm, Layers = 1u | Field.KeyLit(mesh)")]
    public void TheCopiesOfAPlacedDrawKeepItsKeyLight(string file, string node) =>
        Assert.That(Flat(GameFile("scripts", "world", file)), Does.Contain(node));

    internal static string Flat(string s) => string.Join(" ", s.Split((char[])null!, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The shader lines each mirror above copies, whitespace-flattened. Edit the shader and these, and the mirror.</summary>
    [TestCase("float att = 1.0 / max(1.0, r1.w + r2.w * d + r3.w * d * d);")]
    [TestCase("float diff = r5.x - r4.w;")]
    [TestCase("float t = diff != 0.0 ? clamp((ca - r4.w) / diff, 0.0, 1.0) : (ca > r4.w ? 1.0 : 0.0);")]
    [TestCase("att *= t <= 0.0 ? 0.0 : pow(t, r5.y);")]
    [TestCase("float ndl = max(dot(l, n), 0.0);")]
    [TestCase("vec3 sum = r1.rgb * (ndl * ms2_light_atten(r0, r1, r2, r3, r4, r5, l, d));")]
    [TestCase("sum += r2.rgb * (1.0 - ndl);")]
    public void ShaderStillHoldsTheMirroredLine(string line)
    {
        Assert.That(Flat(Include()), Does.Contain(Flat(line)), "the shader formula changed: update the C# mirror in this file with it");
    }
}
