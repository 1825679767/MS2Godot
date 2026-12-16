using System;

namespace Ms2Godot;

/// <summary>
/// The path traced frame's camera: a fixed exposure per field and a filmic tonemap, Godot's AgX (the engine's tonemap.glsl
/// tonemap_agx with the allenwp curve, its parameters as RendererEnvironmentStorage::environment_get_tonemap_parameters
/// works them out). The traced light has no upper bound (a lamp a metre off lights a wall many times the client's white),
/// where the raster frame is the client's 8-bit target; the curve rolls the highlights off to white instead of clipping
/// them, and the exposure places the field's sunlit ground where the raster frame has it. Raster frames never use it.
/// PtEncode applies both to the traced light before the sRGB encode and the fog (<see cref="Glsl"/> is its curve); this
/// class is the one place the rule and the curve's settings live.
/// </summary>
public static class PtTone
{
    /// <summary>The curve's contrast (Environment.TonemapAgxContrast; Godot's default 1.25, Blender's look,
    /// scene/resources/environment.h:120 at the 4.8 tag): at 1 the toe lifts each colour's dim channels and pales the
    /// palette (frames lose 6 to 20% of their saturation, hair turns pastel); 1.15 keeps the client palette's saturation
    /// within a few percent of the raster frame.</summary>
    public const float Contrast = 1.15f;

    /// <summary>The linear value the curve takes to white (Environment.TonemapAgxWhite; Godot's default 16.29, Blender's
    /// white, scene/resources/environment.h:119 at the 4.8 tag): a traced value of 16.29 after the exposure encodes to 1.
    /// The engine's own value: a lower white (12) changes no measured frame, since the curves part by under 0.01 below 4
    /// and few traced values reach past that.</summary>
    public const float White = 16.29f;

    /// <summary>The albedo of the surface the exposure keeps: a mid grey texture (0.18 linear) on the field's lit floor
    /// shows the raster value. A brighter key pushes the exposure to its bound on sunlit fields and washes the frame out.</summary>
    public const float KeyAlbedo = 0.18f;

    /// <summary>The exposure's bounds (a field with no light at all, or a white-hot one, keeps a usable camera).</summary>
    public const float MinExposure = 0.5f, MaxExposure = 4f;

    // the curve's crossover (the engine's awp_crossover_point) and the output's white (SDR: 1); the shader below writes
    // the shoulder's span, output white less the crossover, as its literal 0.82
    const float Crossover = 0.18f, OutputMax = 1f;

    /// <summary>
    /// The curve as PtEncode's shader runs it: Godot's tonemap_agx and allenwp_curve (tonemap.glsl at the 4.8 tag, SDR:
    /// output white 1), the same matrices and constants, the curve's four parameters passed in (<see cref="Curve()"/>).
    /// The inset takes Rec. 709 to Rec. 2020 with the AgX inset, the curve runs per channel, the outset goes back to
    /// Rec. 709. The engine clamps negative input before the call; this does it first thing.
    /// </summary>
    public const string Glsl = @"
// Godot's AgX (tonemap.glsl tonemap_agx, allenwp_curve; SDR, output white 1): Rec. 709 to Rec. 2020 with the AgX inset,
// the curve per channel (contrast, toe_a, slope, w: PtTone.Curve), the outset back to Rec. 709
vec3 agx(vec3 x, float contrast, float toe_a, float slope, float w) {
	const mat3 inset = mat3(
			0.544814746488245, 0.140416948464053, 0.0888104196149096,
			0.373787398372697, 0.754137554567394, 0.178871756420858,
			0.0813978551390581, 0.105445496968552, 0.732317823964232);
	const mat3 outset = mat3(
			1.96488741169489, -0.299313364904742, -0.164352742528393,
			-0.855988495690215, 1.32639796461980, -0.238183969428088,
			-0.108898916004672, -0.0270845997150571, 1.40253671195648);
	x = inset * max(x, vec3(0.0));
	vec3 s = x - 0.18;
	vec3 ss = slope * s;
	s = ss * (1.0 + s / w) / (1.0 + ss / 0.82) + 0.18;
	vec3 t = pow(x, vec3(contrast));
	t = t / (t + toe_a);
	return outset * min(mix(s, t, lessThan(x, vec3(0.18))), vec3(1.0));
}
";

    /// <summary>
    /// <see cref="Glsl"/>'s agx run backwards, for Ms2Bloom under path tracing: the bloom is added to the traced value before
    /// the curve, so a lamp's glow rolls off under the shoulder as its light does, where an add after the curve clips the
    /// core to white. The outset matrix is undone (its inverse, worked out in double precision), the curve is solved per
    /// channel (the toe y = t / (t + toe_a) with t = x^contrast, the shoulder's quadratic in s = x - 0.18; <see
    /// cref="Uncurve"/> is the same on a grey value), then the inset is undone. Values the outset takes past the curve's
    /// range (below 0, at or above white) clamp to it.
    /// </summary>
    public const string InverseGlsl = @"
// agx backwards (PtTone.InverseGlsl): the outset's inverse, the curve solved per channel (PtTone.Uncurve), the inset's inverse
vec3 agx_inverse(vec3 y, float contrast, float toe_a, float slope, float w) {
	const mat3 outset_inv = mat3(
			0.5707745178532908, 0.1306190070366902, 0.08906698119795099,
			0.3776159222958601, 0.8429606366341003, 0.18740466521564192,
			0.051609559850847045, 0.026420356329208382, 0.7235283535864075);
	const mat3 inset_inv = mat3(
			2.11447339468633, -0.3705042684740934, -0.1659313978259856,
			-1.0273784699880248, 1.5529261843707014, -0.2547155279624588,
			-0.08709492469830649, -0.18242191589660633, 1.4206469257884449);
	y = clamp(outset_inv * y, vec3(0.0), vec3(0.999999));
	vec3 t = pow(toe_a * y / (1.0 - y), vec3(1.0 / contrast));
	vec3 u = y - 0.18;
	vec3 q = slope * (1.0 - u / 0.82);
	vec3 s = 2.0 * u / (q + sqrt(q * q + 4.0 * slope * u / w)) + 0.18;
	return inset_inv * mix(s, t, lessThan(y, vec3(0.18)));
}
";

    /// <summary>The HDR form of <see cref="InverseGlsl"/> for Ms2Bloom under path tracing when <c>out_max &gt; 1.0</c>.</summary>
    public const string InverseHdrGlsl = @"
vec3 agx_inverse_hdr(vec3 y, float contrast, float toe_a, float slope, float w, float out_max) {
	const mat3 outset_inv = mat3(
			0.5707745178532908, 0.1306190070366902, 0.08906698119795099,
			0.3776159222958601, 0.8429606366341003, 0.18740466521564192,
			0.051609559850847045, 0.026420356329208382, 0.7235283535864075);
	const mat3 inset_inv = mat3(
			2.11447339468633, -0.3705042684740934, -0.1659313978259856,
			-1.0273784699880248, 1.5529261843707014, -0.2547155279624588,
			-0.08709492469830649, -0.18242191589660633, 1.4206469257884449);
	float smax = max(out_max, 1.0) - 0.18;
	y = clamp(outset_inv * y, vec3(0.0), vec3(max(out_max, 1.0) * 0.999999));
	vec3 t = pow(toe_a * y / max(1.0 - y, vec3(1e-6)), vec3(1.0 / contrast));
	vec3 u = y - 0.18;
	vec3 q = slope * (1.0 - u / smax);
	vec3 s = 2.0 * u / (q + sqrt(q * q + 4.0 * slope * u / w)) + 0.18;
	return inset_inv * mix(s, t, lessThan(y, vec3(0.18)));
}
";

    /// <summary>
    /// Ms2Bloom's final add (MODE 2, after <see cref="Glsl"/>, <see cref="HdrGlsl"/>, <see cref="InverseGlsl"/> and
    /// <see cref="InverseHdrGlsl"/>; it uses that pass's to_linear and push constants): on a raster frame the client's
    /// add in the 8-bit target, on a path traced frame (pc.traced) the add before the camera's curve, as
    /// <see cref="AddBeforeCurve"/> does on a grey value.
    /// </summary>
    public const string AddGlsl = @"
vec3 to_srgb(vec3 c) { c = max(c, vec3(0.0)); return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c)); }
vec3 curve_srgb(vec3 e) { return to_srgb(agx(to_linear(e), PT_CURVE)); }
vec3 curve_srgb_hdr(vec3 e) { return to_srgb(agx_hdr(to_linear(e), PT_CURVE_3, pc.pt_w, pc.hdr_max)); }
// the bloom on the scene: the client's add in the 8-bit target, or under path tracing (pc.traced) the add before the
// camera's curve (PtTone.AddBeforeCurve): the traced value found under the curve, the bloom added to its encode, the
// curve's change kept (a colour the curve cannot give back exactly, fog or a blended surface over it, keeps its own value
// where the bloom is 0)
vec3 add_bloom(vec3 s, vec3 b) {
	if (pc.traced < 0.5) return s + b;
	if (pc.hdr_max > 1.0) {
		vec3 e = to_srgb(agx_inverse_hdr(to_linear(s), PT_CURVE_3, pc.pt_w, pc.hdr_max));
		return s + curve_srgb_hdr(e + b) - curve_srgb_hdr(e);
	}
	vec3 e = to_srgb(agx_inverse(to_linear(s), PT_CURVE));
	return s + curve_srgb(e + b) - curve_srgb(e);
}
";

    /// <summary>The curve's parameters at <see cref="Contrast"/> and <see cref="White"/>: (contrast, toe_a, slope, w), the
    /// engine's tonemapper_params.</summary>
    public static (float Contrast, float ToeA, float Slope, float W) Curve() => Params;

    // Curve() worked out once: Grey and Uncurve take it on every call
    static readonly (float Contrast, float ToeA, float Slope, float W) Params = Curve(Contrast, White);

    /// <summary>The HDR form of <see cref="Glsl"/> with a configurable linear output ceiling <c>out_max</c> (&gt;= 1.0):
    /// matches <see cref="Glsl"/> identically when <c>out_max == 1.0</c>, and extends the shoulder into [1.0, out_max] when
    /// HDR display output is active (matching Godot 4.8's AgX HDR output scaling).</summary>
    public const string HdrGlsl = @"
vec3 agx_hdr(vec3 x, float contrast, float toe_a, float slope, float w, float out_max) {
	if (out_max <= 1.0) return agx(x, contrast, toe_a, slope, w);
	const mat3 inset = mat3(
			0.544814746488245, 0.140416948464053, 0.0888104196149096,
			0.373787398372697, 0.754137554567394, 0.178871756420858,
			0.0813978551390581, 0.105445496968552, 0.732317823964232);
	const mat3 outset = mat3(
			1.96488741169489, -0.299313364904742, -0.164352742528393,
			-0.855988495690215, 1.32639796461980, -0.238183969428088,
			-0.108898916004672, -0.0270845997150571, 1.40253671195648);
	x = inset * max(x, vec3(0.0));
	vec3 s = x - 0.18;
	vec3 ss = slope * s;
	s = ss * (1.0 + s / w) / (1.0 + ss / (out_max - 0.18)) + 0.18;
	vec3 t = pow(x, vec3(contrast));
	t = t / (t + toe_a);
	return outset * min(mix(s, t, lessThan(x, vec3(0.18))), vec3(out_max));
}
";

    /// <summary>The curve's parameters at any contrast, white and output maximum (SDR uses outputMax = 1).</summary>
    public static (float Contrast, float ToeA, float Slope, float W) Curve(float contrast, float white, float outputMax)
    {
        float c = contrast, shoulderMax = MathF.Max(outputMax, 1f) - Crossover;
        float toeA = (1f / Crossover - 1f) * MathF.Pow(Crossover, c);
        float denom = MathF.Pow(Crossover, c) + toeA;
        float slope = c * MathF.Pow(Crossover, c - 1f) * toeA / (denom * denom);
        float w = (white - Crossover) * (white - Crossover) / shoulderMax * slope;
        return (c, toeA, slope, w);
    }

    /// <summary>The curve's parameters at any contrast and white, as environment_get_tonemap_parameters works them out:
    /// toe_a puts the toe through the crossover, slope is the toe's derivative there, w sets where the shoulder reaches
    /// white.</summary>
    public static (float Contrast, float ToeA, float Slope, float W) Curve(float contrast, float white) =>
        Curve(contrast, white, OutputMax);

    /// <summary>The curve on a grey value: AgX's inset and outset matrices keep grey grey (their rows sum to 1), so a grey
    /// input goes through the curve alone.</summary>
    public static float Grey(float x) => Grey(x, Params);

    /// <summary>The curve on a grey value at any contrast, white and output maximum (SDR uses outputMax = 1).</summary>
    public static float Grey(float x, float contrast, float white, float outputMax) =>
        Grey(x, Curve(contrast, white, outputMax), MathF.Max(outputMax, 1f));

    /// <summary>The curve on a grey value at any contrast and white (allenwp_curve with the output clamp).</summary>
    public static float Grey(float x, float contrast, float white) => Grey(x, Curve(contrast, white), OutputMax);

    static float Grey(float x, (float Contrast, float ToeA, float Slope, float W) curve, float outputMax = OutputMax)
    {
        var (c, toeA, slope, w) = curve;
        x = MathF.Max(x, 0f);
        if (x < Crossover)
        {
            float t = MathF.Pow(x, c);
            return t / (t + toeA);
        }
        float s = x - Crossover, ss = slope * s;
        return MathF.Min(ss * (1f + s / w) / (1f + ss / (outputMax - Crossover)) + Crossover, outputMax);
    }

    /// <summary>The curve solved for its input at output maximum <paramref name="outputMax"/> (SDR uses 1).</summary>
    public static float Uncurve(float y, float outputMax)
    {
        float outMax = MathF.Max(outputMax, 1f);
        var (c, toeA, slope, w) = outMax > 1f ? Curve(Contrast, White * outMax, outMax) : Params;
        y = Math.Clamp(y, 0f, outMax * 0.999999f);
        if (y < Crossover) return MathF.Pow(toeA * y / (1f - y), 1f / c);
        float u = y - Crossover, q = slope * (1f - u / (outMax - Crossover));
        return 2f * u / (q + MathF.Sqrt(q * q + 4f * slope * u / w)) + Crossover;
    }

    /// <summary>The curve solved for its input, as <see cref="InverseGlsl"/> does per channel: the toe's t = toe_a y / (1 - y)
    /// raised to 1 / contrast, the shoulder's quadratic (slope / w) s^2 + slope (1 - u / 0.82) s - u = 0 with u = y - 0.18
    /// (its root written without the cancelling difference). Outputs at or past white clamp to just under it.</summary>
    public static float Uncurve(float y) => Uncurve(y, OutputMax);

    /// <summary>Ms2Bloom's add under path tracing on a grey value at output maximum <paramref name="outputMax"/>.</summary>
    public static float AddBeforeCurve(float encoded, float bloom, float outputMax)
    {
        float outMax = MathF.Max(outputMax, 1f);
        var curve = outMax > 1f ? Curve(Contrast, White * outMax, outMax) : Params;
        float e = Encode(Uncurve(Decode(encoded), outMax));
        return encoded + Encode(Grey(Decode(e + bloom), curve, outMax)) - Encode(Grey(Decode(e), curve, outMax));
    }

    /// <summary>Ms2Bloom's add under path tracing on a grey value: <paramref name="encoded"/> is the frame's sRGB value (the
    /// curve's output after the encode), <paramref name="bloom"/> the bloom it adds (the raster frame adds it to the
    /// encoded value and clips at 1). The traced value is found under the curve, the bloom added to its encoded form, and
    /// the sum goes back through the curve and the encode; the curve's change is what is added (a colour the curve cannot
    /// give back exactly keeps its value where the bloom is 0).</summary>
    public static float AddBeforeCurve(float encoded, float bloom) => AddBeforeCurve(encoded, bloom, OutputMax);

    /// <summary>The sRGB encode and decode the shaders use (Ms2Bloom's to_linear and to_srgb), unbounded above.</summary>
    public static float Encode(float x) => x < 0.0031308f ? MathF.Max(x, 0f) * 12.92f : 1.055f * MathF.Pow(x, 1f / 2.4f) - 0.055f;
    public static float Decode(float c) => c < 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    /// <summary>The grey input the curve takes to <paramref name="y"/> (bisection; the curve rises everywhere).</summary>
    public static float GreyInverse(float y)
    {
        if (y <= 0f) return 0f;
        float lo = 0f, hi = White;
        if (Grey(hi) <= y) return hi;
        for (int i = 0; i < 40; i++)
        {
            float m = 0.5f * (lo + hi);
            if (Grey(m) < y) lo = m; else hi = m;
        }
        return 0.5f * (lo + hi);
    }

    /// <summary>
    /// The field's exposure from its light (the values Field.PtLight fits the traced sun to): <paramref name="floorLin"/>
    /// is the client's lit floor in linear light (ambient + sun on an up-facing face, or the ambient alone at night), so a
    /// surface of <see cref="KeyAlbedo"/> there leaves the curve at its raster value. The rule takes the field's sun and
    /// ambient only, so a later per-field term (a dark map's own key) goes here.
    /// </summary>
    public static float Exposure(float floorLin)
    {
        float key = KeyAlbedo * floorLin;
        if (!(key > 1e-5f)) return 1f;
        return Math.Clamp(GreyInverse(MathF.Min(key, 0.95f * OutputMax)) / key, MinExposure, MaxExposure);
    }
}
