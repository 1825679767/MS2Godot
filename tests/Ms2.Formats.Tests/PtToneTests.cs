using System;
using Ms2Godot;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The path traced frame's camera (game/scripts/PtTone.cs): Godot's AgX curve on grey values, as the engine's
/// tonemap.glsl and environment_get_tonemap_parameters work it out, and the per-field exposure that keeps a mid grey surface
/// on the sunlit floor at its raster value.</summary>
public class PtToneTests
{
    [Test]
    public void CurveKeepsMidGreyAndReachesWhiteAtWhite()
    {
        Assert.That(PtTone.Grey(0.18f), Is.EqualTo(0.18f).Within(1e-4f), "the crossover maps to itself");
        Assert.That(PtTone.Grey(PtTone.White), Is.EqualTo(1f).Within(1e-4f), "white maps to the output's white");
        Assert.That(PtTone.Grey(PtTone.White * 4), Is.EqualTo(1f), "above white stays white, never past it");
        Assert.That(PtTone.Grey(0f), Is.EqualTo(0f));
    }

    [Test]
    public void CurveRisesEverywhereAndRollsOffHighlights()
    {
        float last = -1f;
        for (float x = 0f; x <= PtTone.White; x += 0.01f)
        {
            float y = PtTone.Grey(x);
            Assert.That(y, Is.GreaterThanOrEqualTo(last), $"rises at {x}");
            last = y;
        }
        // a value the raster frame clips (linear 1 and 4 both show white there) keeps headroom under the curve
        Assert.That(PtTone.Grey(1f), Is.LessThan(0.65f));
        Assert.That(PtTone.Grey(4f), Is.GreaterThan(PtTone.Grey(1f)) & Is.LessThan(1f));
    }

    /// <summary>environment_get_tonemap_parameters (environment_storage.cpp at the 4.8 tag) worked out in double precision
    /// by hand: Godot's defaults (contrast 1.25, white 16.29), this camera's contrast with that white, and with white 12.</summary>
    [TestCase(1.25f, 16.29f, 0.534112f, 1.025000f, 324.4151f)]
    [TestCase(1.15f, 16.29f, 0.634023f, 0.943000f, 298.4619f)]
    [TestCase(1.15f, 12f, 0.634023f, 0.943000f, 160.6693f)]
    public void CurveParametersAreTheEngineValues(float contrast, float white, float toeA, float slope, float w)
    {
        var p = PtTone.Curve(contrast, white);
        Assert.That(p.Contrast, Is.EqualTo(contrast));
        Assert.That(p.ToeA, Is.EqualTo(toeA).Within(1e-5f), "toe_a");
        Assert.That(p.Slope, Is.EqualTo(slope).Within(1e-5f), "slope");
        Assert.That(p.W, Is.EqualTo(w).Within(1e-2f), "w");
    }

    /// <summary>allenwp_curve (tonemap.glsl at the 4.8 tag) on grey inputs, worked out in double precision by hand: the toe
    /// (0.05), the shoulder (0.5, 1, 4) and the white end.</summary>
    [TestCase(1.25f, 16.29f, 0.05f, 0.04239f)]
    [TestCase(1.25f, 16.29f, 0.5f, 0.41452f)]
    [TestCase(1.25f, 16.29f, 1f, 0.59611f)]
    [TestCase(1.25f, 16.29f, 4f, 0.86599f)]
    [TestCase(1.25f, 16.29f, 12f, 0.97600f)]
    [TestCase(1.15f, 16.29f, 1f, 0.57907f)]
    [TestCase(1.15f, 16.29f, 4f, 0.85650f)]
    [TestCase(1.15f, 12f, 0.05f, 0.04791f)]
    [TestCase(1.15f, 12f, 0.5f, 0.40102f)]
    [TestCase(1.15f, 12f, 1f, 0.58000f)]
    [TestCase(1.15f, 12f, 4f, 0.86383f)]
    public void CurveMatchesTheEngine(float contrast, float white, float x, float y)
    {
        Assert.That(PtTone.Grey(x, contrast, white), Is.EqualTo(y).Within(2e-4f));
    }

    [Test]
    public void CameraUsesItsOwnSettings()
    {
        Assert.That(PtTone.Curve(), Is.EqualTo(PtTone.Curve(PtTone.Contrast, PtTone.White)));
        Assert.That(PtTone.Grey(2f), Is.EqualTo(PtTone.Grey(2f, PtTone.Contrast, PtTone.White)));
    }

    /// <summary>The shader PtEncode runs is the engine's tonemap_agx (tonemap.glsl at the 4.8 tag): its inset and outset
    /// matrices digit for digit and in order, the 0.18 crossover, the 0.82 shoulder (SDR white less the crossover), the
    /// clamp to white before the outset.</summary>
    [Test]
    public void ShaderIsTheEngineAgx()
    {
        string[] inset =
        {
            "0.544814746488245", "0.140416948464053", "0.0888104196149096",
            "0.373787398372697", "0.754137554567394", "0.178871756420858",
            "0.0813978551390581", "0.105445496968552", "0.732317823964232",
        };
        string[] outset =
        {
            "1.96488741169489", "-0.299313364904742", "-0.164352742528393",
            "-0.855988495690215", "1.32639796461980", "-0.238183969428088",
            "-0.108898916004672", "-0.0270845997150571", "1.40253671195648",
        };
        string g = PtTone.Glsl;
        int at = g.IndexOf("const mat3 inset = mat3(", StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), "the inset matrix");
        foreach (string v in inset) at = Next(g, v + (v == inset[^1] ? ")" : ","), at);
        at = g.IndexOf("const mat3 outset = mat3(", at, StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), "the outset matrix after the inset");
        foreach (string v in outset) at = Next(g, v + (v == outset[^1] ? ")" : ","), at);
        Assert.That(g, Does.Contain("x = inset * max(x, vec3(0.0));"));
        Assert.That(g, Does.Contain("vec3 s = x - 0.18;"), "the crossover");
        Assert.That(g, Does.Contain("s = ss * (1.0 + s / w) / (1.0 + ss / 0.82) + 0.18;"), "the shoulder, 0.82 = 1 - 0.18");
        Assert.That(g, Does.Contain("t = t / (t + toe_a);"), "the toe");
        Assert.That(g, Does.Contain("lessThan(x, vec3(0.18))"), "toe below the crossover");
        Assert.That(g, Does.Contain("return outset * min(mix(s, t, lessThan(x, vec3(0.18))), vec3(1.0));"), "white clamp, then the outset");

        static int Next(string g, string v, int from)
        {
            int i = g.IndexOf(v, from, StringComparison.Ordinal);
            Assert.That(i, Is.GreaterThan(from), $"{v} in order");
            return i + v.Length;
        }
    }

    [TestCase(0.05f)]
    [TestCase(0.18f)]
    [TestCase(0.5f)]
    [TestCase(0.9f)]
    public void InverseUndoesTheCurve(float y)
    {
        Assert.That(PtTone.Grey(PtTone.GreyInverse(y)), Is.EqualTo(y).Within(1e-4f));
    }

    /// <summary>Tria's night (ambient 0.934, sun 0.525 on an up face: the client's lit floor 1.89 times the linear
    /// albedo), a noon field and a dim one: a key albedo surface on the floor shows its raster value.</summary>
    [TestCase(1.8927f)]
    [TestCase(1.0f)]
    [TestCase(0.6f)]
    public void ExposureKeepsTheKeySurfaceAtItsRasterValue(float floorLin)
    {
        float e = PtTone.Exposure(floorLin), key = PtTone.KeyAlbedo * floorLin;
        Assert.That(e, Is.InRange(PtTone.MinExposure, PtTone.MaxExposure));
        Assert.That(PtTone.Grey(key * e), Is.EqualTo(key).Within(1e-3f), "the raster frame shows albedo times floor light");
    }

    [Test]
    public void ExposureStaysUsableWithoutLight()
    {
        Assert.That(PtTone.Exposure(0f), Is.EqualTo(1f), "no light: the plain camera");
        Assert.That(PtTone.Exposure(float.NaN), Is.EqualTo(1f));
        Assert.That(PtTone.Exposure(1e-3f), Is.InRange(PtTone.MinExposure, PtTone.MaxExposure), "a near black field: the toe's own slope");
    }

    /// <summary>The curve solved for its input (the bloom's add under path tracing finds the traced value with it): worked
    /// out in double precision from the curve's own parameters, and the curve takes each answer back.</summary>
    [TestCase(0.05f, 0.0519945f)]
    [TestCase(0.18f, 0.18f)]
    [TestCase(0.5f, 0.734830f)]
    [TestCase(0.9f, 5.62601f)]
    [TestCase(0.99f, 14.4747f)]
    public void UncurveSolvesTheCurve(float y, float x)
    {
        Assert.That(PtTone.Uncurve(y), Is.EqualTo(x).Within(x * 2e-4f));
        Assert.That(PtTone.Grey(PtTone.Uncurve(y)), Is.EqualTo(y).Within(1e-5f));
        Assert.That(PtTone.Uncurve(1f), Is.LessThan(PtTone.White * 1.01f), "white clamps to just under the curve's white");
    }

    /// <summary>The bloom added before the curve on a grey value, worked out in double precision: a lamp core at 0.9 with
    /// 0.3 of bloom rolls off to 0.933 under the shoulder (the raster add clips it to 1), a mid value gains less than the
    /// raster's plain add, and no bloom leaves the value.</summary>
    [TestCase(0.9f, 0.3f, 0.933060f)]
    [TestCase(0.97f, 0.5f, 0.988327f)]
    [TestCase(0.5f, 0.1f, 0.580208f)]
    [TestCase(0.2f, 0.05f, 0.253818f)]
    [TestCase(0.6f, 0f, 0.6f)]
    public void BloomBeforeTheCurveRollsOff(float encoded, float bloom, float expected)
    {
        Assert.That(PtTone.AddBeforeCurve(encoded, bloom), Is.EqualTo(expected).Within(2e-4f));
    }

    /// <summary>The shader's inverse matrices undo Godot's AgX inset and outset (tonemap.glsl at the 4.8 tag, the
    /// values in <see cref="PtTone.Glsl"/>), column by column as GLSL reads them.</summary>
    [Test]
    public void InverseMatricesUndoTheInsetAndOutset()
    {
        double[] inset = { 0.544814746488245, 0.140416948464053, 0.0888104196149096, 0.373787398372697, 0.754137554567394,
            0.178871756420858, 0.0813978551390581, 0.105445496968552, 0.732317823964232 };
        double[] outset = { 1.96488741169489, -0.299313364904742, -0.164352742528393, -0.855988495690215, 1.32639796461980,
            -0.238183969428088, -0.108898916004672, -0.0270845997150571, 1.40253671195648 };
        double[] insetInv = { 2.11447339468633, -0.3705042684740934, -0.1659313978259856, -1.0273784699880248,
            1.5529261843707014, -0.2547155279624588, -0.08709492469830649, -0.18242191589660633, 1.4206469257884449 };
        double[] outsetInv = { 0.5707745178532908, 0.1306190070366902, 0.08906698119795099, 0.3776159222958601,
            0.8429606366341003, 0.18740466521564192, 0.051609559850847045, 0.026420356329208382, 0.7235283535864075 };
        foreach (var (m, inv) in new[] { (inset, insetInv), (outset, outsetInv) })
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                {
                    double v = 0;
                    for (int k = 0; k < 3; k++) v += m[k * 3 + r] * inv[c * 3 + k];   // column-major: m[col * 3 + row]
                    Assert.That(v, Is.EqualTo(r == c ? 1.0 : 0.0).Within(1e-9), $"({r}, {c})");
                }
        foreach (var v in insetInv) Assert.That(PtTone.InverseGlsl, Does.Contain(v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
        foreach (var v in outsetInv) Assert.That(PtTone.InverseGlsl, Does.Contain(v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
        Assert.That(PtTone.Glsl, Does.Contain("0.544814746488245").And.Contain("1.96488741169489"));
    }

    /// <summary>The shader's inverse solves the curve as <see cref="PtTone.Uncurve"/> does, and Ms2Bloom's add is
    /// <see cref="PtTone.AddBeforeCurve"/> on traced frames and the client's add otherwise (the GLSL the C# mirrors
    /// stand for).</summary>
    [Test]
    public void ShaderIsTheUncurveAndTheAdd()
    {
        string i = PtTone.InverseGlsl;
        Assert.That(i, Does.Contain("y = clamp(outset_inv * y, vec3(0.0), vec3(0.999999));"), "outset undone, clamped under white");
        Assert.That(i, Does.Contain("vec3 t = pow(toe_a * y / (1.0 - y), vec3(1.0 / contrast));"), "the toe solved");
        Assert.That(i, Does.Contain("vec3 u = y - 0.18;"), "the crossover");
        Assert.That(i, Does.Contain("vec3 q = slope * (1.0 - u / 0.82);"), "the shoulder's linear term");
        Assert.That(i, Does.Contain("vec3 s = 2.0 * u / (q + sqrt(q * q + 4.0 * slope * u / w)) + 0.18;"), "the shoulder's root");
        Assert.That(i, Does.Contain("return inset_inv * mix(s, t, lessThan(y, vec3(0.18)));"), "toe below the crossover, inset undone");
        string a = PtTone.AddGlsl;
        Assert.That(a, Does.Contain("vec3 curve_srgb(vec3 e) { return to_srgb(agx(to_linear(e), PT_CURVE)); }"), "the camera's curve on an encode");
        Assert.That(a, Does.Contain("if (pc.traced < 0.5) return s + b;"), "the raster add");
        Assert.That(a, Does.Contain("vec3 e = to_srgb(agx_inverse(to_linear(s), PT_CURVE));"), "the traced value under the curve");
        Assert.That(a, Does.Contain("return s + curve_srgb(e + b) - curve_srgb(e);"), "the curve's change kept");
        Assert.That(a, Does.Contain("agx_inverse_hdr(to_linear(s), PT_CURVE_3, pc.pt_w, pc.hdr_max)"), "HDR path-traced bloom inverse");
    }

    /// <summary>Path tracing in HDR: agx_hdr reaches outMax without clipping at 1.0, Uncurve inverts it across
    /// [0, outMax), and AddBeforeCurve adds positive bloom on HDR highlights above 1.0.</summary>
    [Test]
    public void HdrAgxReachesHeadroomAndInverseAddWorkAboveOne()
    {
        const float outMax = 5f;
        float whiteHdr = PtTone.White * outMax;
        // Toe below crossover matches SDR identically
        Assert.That(PtTone.Grey(0.08f, PtTone.Contrast, whiteHdr, outMax), Is.EqualTo(PtTone.Grey(0.08f)).Within(1e-6f));
        // Bright traced radiance reaches outMax (5.0), not capped at SDR 1.0 or double-compressed to 3.0
        Assert.That(PtTone.Grey(whiteHdr, PtTone.Contrast, whiteHdr, outMax), Is.EqualTo(outMax).Within(1e-4f));

        // Uncurve inverts Grey across SDR and HDR outputs
        foreach (float y in new[] { 0.05f, 0.18f, 0.5f, 1.0f, 2.5f, 4.5f })
        {
            float x = PtTone.Uncurve(y, outMax);
            float back = PtTone.Grey(x, PtTone.Contrast, whiteHdr, outMax);
            Assert.That(back, Is.EqualTo(y).Within(1e-4f), $"HDR roundtrip at y={y}");
        }

        // Bloom on an HDR highlight (linear 2.5) adds strictly positive bloom (does not collapse to 0 as SDR clamp did)
        float enc = PtTone.Encode(2.5f);
        float withBloom = PtTone.AddBeforeCurve(enc, 0.25f, outMax);
        Assert.That(withBloom, Is.GreaterThan(enc + 0.01f), "HDR traced bloom stays visible above 1.0");
        Assert.That(PtTone.Decode(withBloom), Is.LessThanOrEqualTo(outMax + 1e-4f));
    }
}
