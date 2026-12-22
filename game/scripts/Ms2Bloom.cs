using System;
using Godot;
using Godot.Collections;

namespace Ms2Godot;

/// <summary>
/// The client's HDR bloom, as a compositor effect after transparents. The client's chain (BloomRenderStep and the final
/// scene pass) works on its gamma-space HDR scene target:
///  1. average each 4x4 block into a quarter-size target;
///  2. bright pass: x = max(c - threshold, 0), keep x / (x + offset) + glow.r * c * glowscale in an 8-bit target (glow: the
///     GlowPass target; postprocessing.fxo HDRRenderStep_BrightPassFilter: mul r0.xyz, glow.x, scene; mul r0.xyz, r0, gfGlowScale;
///     mad x, 1 / (x + gfBrightPassOffset), r0), so a glow-mapped object blooms in its own colour;
///  3. two 15-tap Gaussian blurs (deviation 3, every weight doubled), horizontal then vertical, point sampled, 8-bit targets; both
///     step by 1 / quarter width, so the vertical step is a fraction of a texel on a wide screen;
///  4. final: scene + bloomscale * bloom; on a path traced frame (<see cref="TracedBy"/>) the sum is taken before the camera's
///     curve (<see cref="PtTone.AddBeforeCurve"/>, <see cref="PtTone.AddGlsl"/>): the bright pass still reads the curved
///     frame, so the threshold works on display values as the client's does, and the bloom goes under the curve where it
///     is added.
/// The doubled weights make each blur pass gain about 2, so a lit floor gains ~15-20% overall.
/// The field's colour buffer holds gamma values as the client's target does (field_lit.gdshader), so the passes read it
/// as it is, and the final pass converts the sum to linear once, for Godot's linear -> sRGB output. Threshold, offset and
/// bloomscale come from the field's &lt;hdr&gt; entry (client defaults 0.27, 30, 2).
/// A 3D view without the bloom (UI character views) still needs that conversion: <see cref="GammaOut"/> runs only it.
/// <see cref="GammaGuard"/> catches a view without either, or a failed setup, and converts through the camera's environment instead.
/// The colour buffer is read as GetColorLayer(view, false): the one-argument GetColorLayer is Godot's compatibility binding
/// of the older method, which returns the multisampled buffer when the antialiasing option is on (<see cref="RendererSettings"/>),
/// and that buffer is not a storage image, so the passes failed and the frame came out unconverted (washed out).
/// The outline step (OutlineRenderStep, step 0x11, outlinerenderstep.cpp:19-77) runs after the bloom on the 8-bit scene, so here
/// it comes after the bloom sum and before the conversion, with the bloom (mode 5) or without it (mode 6), only while
/// <see cref="Outline"/> draws something.
/// The depth of field (DepthOfFieldRenderStep, step 4, <see cref="Ms2.Formats.Options.DepthOfField"/>) runs between the two when
/// <see cref="Dof"/> is on (the graphic option advancedEffect): the bloom sum (mode 7) or the HDR-off scene stays gamma in the
/// colour buffer, the scene goes to quarter size and is blurred (8, 9), the depth buffer makes the blur mask (10) that is spread
/// across and down (11), and the last pass (12, or 13 with the outline) mixes scene and blur by the mask and converts. Off, it
/// runs no pass, holds no target and compiles none of its passes.
/// The heat shimmer (click 6) is read by the bloom's final pass (modes 14-16 for 2, 5 and 7) while <see cref="Shimmer"/>
/// draws a shimmer mesh: the scene copied first (17), so a pixel can read the scene at its offset, and in fastshimmer mode 0
/// the view depth written for the next frame's occluder test (18). Those passes compile the first frame that draws one.
/// </summary>
public partial class Ms2Bloom : CompositorEffect
{
    public GlowPass Glow;
    /// <summary>The outline mask (texture 10); set once by the field, read once a frame on the render thread.</summary>
    public OutlinePass Outline;
    /// <summary>The shimmer target (texture 6); set once by the field, read once a frame on the render thread. Setting it
    /// makes the pass's <see cref="ShimmerPass.ActiveChanged"/> ask for the depth mode 0 reads (<see cref="SyncDepth"/>).</summary>
    public ShimmerPass Shimmer
    {
        get => shimmerPass;
        set
        {
            shimmerPass = value;
            if (value != null) value.ActiveChanged = _ => SyncDepth();
            SyncDepth();
        }
    }
    ShimmerPass shimmerPass;

    /// <summary>Main thread: asks Godot for the resolved depth (CompositorEffect.access_resolved_depth) while a pass reads the
    /// depth: the depth of field's mask (<see cref="Dof"/>), or fastshimmer mode 0's view depth while the shimmer target is
    /// drawn. With multisampling the depth the passes read (the depth layer without msaa) is filled only by that resolve, so
    /// without it mode 0 tests every haze against an empty depth and the scene hides none; without multisampling it is the
    /// depth drawn and costs nothing. The resolve costs every frame, so it is asked for only then. Called again by the field
    /// after it sets <see cref="Dof"/>.</summary>
    public void SyncDepth() => AccessResolvedDepth = Dof || shimmerPass is { Active: true, Occlude: true };
    public float Threshold = 0.27f, Offset = 30f, BloomScale = 2f, GlowScale = 0.1f;
    /// <summary>Only the gamma -> linear conversion, no bloom (BloomRenderStep, step 3, inactive: applyeffect.cpp:488). Read on
    /// the render thread; the option dialog's HDR switch (Field.ApplyHdr) changes it while the field runs.</summary>
    public volatile bool ConvertOnly;
    /// <summary>The frame is path traced (PtEncode ran the camera's curve on it): the final pass adds the bloom before that
    /// curve (PtTone.AddBeforeCurve) instead of to the 8-bit scene. The encode pass, which runs earlier in the same frame,
    /// answers it; set by the path tracing driver (Field.Pt.cs) on the main thread, read on the render thread.</summary>
    public volatile PtEncode TracedBy;
    /// <summary>Every frame counts as path traced (a check without a tracer).</summary>
    public bool Traced;
    /// <summary>The depth of field step (advancedEffect); set by the field when it sets up, read on the render thread.</summary>
    public volatile bool Dof;
    /// <summary>The camera's effect state: its DofNear / DofFar are the range the step reads (gfRange, gfNearZ).</summary>
    public Ms2.Ui.CameraEffectState DofRange;
    /// <summary>Optional per-effect HDR headroom ceiling override (&gt; 0 overrides <see cref="HdrOutput.MaxLinear"/>;
    /// 0 follows <see cref="HdrOutput.MaxLinear"/>). Used by HDR SubViewport verification scenes.</summary>
    public volatile float HdrMaxLinearOverride;

    /// <summary>A compositor for a 3D view that draws the gamma-valued shaders without the bloom. One for every such view:
    /// the conversion holds no per-view state (no target, no outline, no depth of field; its uniform sets are keyed by the
    /// view's colour buffer) and the render thread runs the views' callbacks one at a time, so the views share its passes.
    /// A new effect per view compiled the 7 passes again on each open and kept their device ids to the quit: the C# side of
    /// a compositor effect the GC frees never sees its predelete, so nothing freed them (22 views: 154 shaders, 154
    /// pipelines, 44 samplers and 22 textures reported at the quit). Main thread only.</summary>
    public static Compositor GammaOut() => gammaOut ??= new() { CompositorEffects = new Array<CompositorEffect> { new Ms2Bloom { ConvertOnly = true, HdrMaxLinearOverride = 1f } } };

    static Compositor gammaOut;

    /// <summary>Frees the shared conversion's device ids (<see cref="QuitFinalizers"/>, at the quit).</summary>
    public static void ReleaseGammaOut()
    {
        if (gammaOut == null) return;
        foreach (var effect in gammaOut.CompositorEffects)
            if (effect is Ms2Bloom b) b.Release();
        gammaOut = null;
    }

    /// <summary>Frees this effect's passes, samplers and targets on the render thread, after every frame already queued; the
    /// effect draws nothing afterwards. Its owner calls it when it is done with it (<see cref="Field"/>'s exit, the quit):
    /// the predelete notification does not reach the C# side of a compositor effect that the GC frees.</summary>
    public void Release() => RenderingServer.CallOnRenderThread(Callable.From(FreeRids));

    /// <summary>The Mobile renderer runs: its colour buffer is no storage image, so no compute pass can write the picture and
    /// none is made. <see cref="GammaGuard"/> then converts through the camera's environment.</summary>
    public static readonly bool NoPasses = RenderingServer.GetCurrentRenderingMethod() == "mobile";

    /// <summary>Set on the render thread: 0 until the passes are set up, 1 when they are, -1 when they could not be (GammaGuard then falls back).</summary>
    volatile int setup;
    public bool Ready => setup != 0;
    public bool Failed => setup < 0;

    RenderingDevice rd;
    // 5 and 6: the final pass with the bloom (2) or without it (3), and the outline; 7: the bloom sum kept gamma for the depth
    // of field; 8-12 its passes, 13 its last pass with the outline; 14-16: 2, 5 and 7 with the shimmer, 17 the scene copy it
    // reads, 18 the view depth of fastshimmer mode 0
    static readonly string[] ModeDefines =
    {
        "0", "1", "2", "3", "4", "2\n#define OUTLINE", "3\n#define OUTLINE", "2\n#define DOF_OUT", "8", "9", "10", "11", "12",
        "12\n#define OUTLINE", "2\n#define SHIMMER", "2\n#define OUTLINE\n#define SHIMMER", "2\n#define DOF_OUT\n#define SHIMMER",
        "17", "18",
    };
    static readonly int Modes = ModeDefines.Length;
    /// <summary>The first depth of field mode: 7 to 13 are compiled on the first frame that draws it (<see cref="DofReady"/>).</summary>
    const int FirstDofMode = 7;
    /// <summary>The first shimmer mode: 14 to 18 are compiled on the first frame that draws a shimmer mesh (<see cref="ShimmerReady"/>).</summary>
    const int FirstShimmerMode = 14;
    /// <summary>Render thread: 0 the depth of field's shaders not compiled yet, 1 compiled, -1 they failed (it stays off).</summary>
    int dofShaders;
    /// <summary>Render thread: as dofShaders, for the shimmer's passes.</summary>
    int shimmerShaders;
    readonly Rid[] shaders = new Rid[ModeDefines.Length], pipes = new Rid[ModeDefines.Length];
    Rid sampler, point, bright, blurH, blurV, black, outlineV, dofA, dofB, dofMaskA, dofMaskB, sceneCopy;
    Vector2I quarter, outlineSize, dofSize, copySize;
    // the push constants, filled per pass on the render thread: step_uv, threshold, offset, scale, glow_scale, then the depth
    // of field's near, far and the camera's z planes and orthogonal flag, then 1 on a path traced frame (Traced), then the
    // HDR headroom ceiling (1.0 in SDR / fallback, > 1.0 in HDR; padded to 64 bytes)
    readonly float[] pcValues = new float[16];
    readonly byte[] pcBytes = new byte[64];
    float dofNear, dofFar, zNear, zFar, ortho;

    /// <summary>The camera's curve parameters (PtTone.Curve) for the final pass under path tracing.</summary>
    static readonly string CurveDefine = CurveDefines();
    static string CurveDefines()
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var (contrast, toeA, slope, w) = PtTone.Curve();
        string c3 = $"{contrast.ToString("R", c)}, {toeA.ToString("R", c)}, {slope.ToString("R", c)}";
        return $"#define PT_CURVE {c3}, {w.ToString("R", c)}\n#define PT_CURVE_3 {c3}\n";
    }

    /// <summary>The DoF weights and constants for the shaders, from <see cref="Ms2.Formats.Options.DepthOfField"/>.</summary>
    static string DofDefines()
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var w = string.Join(", ", System.Linq.Enumerable.Select(Ms2.Formats.Options.DepthOfField.BlurWeights, f => f.ToString("R", c)));
        return $"#define DOF_W float[8]({w})\n" +
            $"#define DOF_FORE {Ms2.Formats.Options.DepthOfField.ForeScale.ToString("R", c)}\n" +
            $"#define DOF_STRENGTH {Ms2.Formats.Options.DepthOfField.Strength.ToString("0.0###", c)}\n" +
            $"#define DOF_FADE {Ms2.Formats.Options.DepthOfField.FarFade.ToString("0.0###", c)}\n";
    }

    const string Code = @"
layout(local_size_x = 8, local_size_y = 8) in;
layout(push_constant, std430) uniform Params { vec2 step_uv; float threshold; float offset; float scale; float glow_scale;
	float dof_near; float dof_far; float z_near; float z_far; float ortho; float traced;
	float hdr_max; float pt_w; float _pad1; float _pad2; } pc;

vec3 to_linear(vec3 c) { return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c)); }
// In SDR (hdr_max <= 1.0): exact to_linear(g), unchanged from the client's 8-bit target path.
// In HDR (hdr_max > 1.0): on path-traced frames (traced > 0.5), PtEncode already tone-mapped to [0, hdr_max] via agx_hdr,
// so no second compression is applied; on raster frames, values in [0, 1] linear (paper white) stay identical to SDR while
// highlights and bloom above 1.0 roll smoothly into (1.0, hdr_max) with a C1 shoulder (HdrDisplay.ExtendHighlightLinear).
vec3 hdr_finish(vec3 g) {
	if (pc.hdr_max <= 1.0) return to_linear(g);
	vec3 lin = to_linear(max(g, vec3(0.0)));
	if (pc.traced > 0.5) return min(lin, vec3(pc.hdr_max));
	float head = pc.hdr_max - 1.0;
	vec3 ex = max(lin - vec3(1.0), vec3(0.0));
	return min(lin, vec3(1.0)) + head * ex / (ex + vec3(head));
}

// The client's scene target is 8-bit (A8R8G8B8: CreateRenderTargetSurface @0x1416a3cd0, postprocessingservice.cpp:1519-1556),
// and the steps read their copy of it (CopyTargetToTexture @0x1416abb30), so the scene they read is at most 1
#if MODE == 0
layout(rgba16f, set = 0, binding = 0) uniform restrict readonly image2D scene;
layout(rgba8, set = 0, binding = 1) uniform restrict writeonly image2D dst;
layout(set = 0, binding = 2) uniform sampler2D glow;
void main() {
	ivec2 q = ivec2(gl_GlobalInvocationID.xy);
	if (any(greaterThanEqual(q, imageSize(dst)))) return;
	ivec2 last = imageSize(scene) - 1;
	vec3 s = vec3(0.0);
	for (int y = 0; y < 4; y++)
		for (int x = 0; x < 4; x++)
			s += min(imageLoad(scene, min(q * 4 + ivec2(x, y), last)).rgb, vec3(1.0));
	s /= 16.0;
	vec3 b = max(s - pc.threshold, vec3(0.0));
	// the glow target (GlowPass, full size): its red channel scales the scene colour. Read with Shader0LinearClampSampler at
	// the quarter texel's centre, so the middle 2x2 of each 4x4 block (HDRRenderStep_BrightPassFilter ps)
	float g = texture(glow, (vec2(q) + 0.5) / vec2(imageSize(dst))).r;
	imageStore(dst, q, vec4(min(b / (b + pc.offset) + g * s * pc.glow_scale, vec3(1.0)), 1.0));
}
#elif MODE == 1
layout(set = 0, binding = 0) uniform sampler2D src;
layout(rgba8, set = 0, binding = 1) uniform restrict writeonly image2D dst;
void main() {
	ivec2 q = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(dst);
	if (any(greaterThanEqual(q, size))) return;
	vec2 uv = (vec2(q) + 0.5) / vec2(size);
	const float rho = 3.0;
	vec3 s = vec3(0.0);
	for (int i = -7; i <= 7; i++) {
		float w = 2.0 * exp(-float(i * i) / (2.0 * rho * rho)) / sqrt(2.0 * 3.14159265 * rho * rho);
		s += w * texture(src, uv + float(i) * pc.step_uv).rgb;
	}
	imageStore(dst, q, vec4(s, 1.0));
}
#elif MODE == 4
// the outline blur's stepping pass (OuterBlur_V, or OuterBlur_H in a window taller than wide; OuterGaussianBlur ps in
// postprocessing.fxo): 9 point-sampled taps at (i - 4) * step_uv from the texel centre, full size, 8-bit; the other pass is
// a copy and is not run (Ms2.Formats.Options.OutlineBlur)
layout(set = 0, binding = 0) uniform sampler2D src;
layout(rgba8, set = 0, binding = 1) uniform restrict writeonly image2D dst;
void main() {
	ivec2 q = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(dst);
	if (any(greaterThanEqual(q, size))) return;
	vec2 uv = (vec2(q) + 0.5) / vec2(size);
	const float w[9] = float[](0.05, 0.09, 0.13, 0.15, 0.16, 0.15, 0.13, 0.09, 0.05);
	vec3 s = vec3(0.0);
	for (int i = 0; i < 9; i++) s += w[i] * texture(src, uv + float(i - 4) * pc.step_uv).rgb;
	imageStore(dst, q, vec4(min(s, vec3(1.0)), 1.0));
}
#elif MODE == 8
// Dof_DownSample: one linear tap of the 8-bit scene at the quarter texel's centre, the middle 2x2 of its 4x4 block
layout(rgba16f, set = 0, binding = 0) uniform restrict readonly image2D scene;
layout(rgba8, set = 0, binding = 1) uniform restrict writeonly image2D dst;
void main() {
	ivec2 q = ivec2(gl_GlobalInvocationID.xy);
	if (any(greaterThanEqual(q, imageSize(dst)))) return;
	ivec2 last = imageSize(scene) - 1;
	vec3 s = vec3(0.0);
	for (int y = 1; y < 3; y++)
		for (int x = 1; x < 3; x++)
			s += min(imageLoad(scene, min(q * 4 + ivec2(x, y), last)).rgb, vec3(1.0));
	imageStore(dst, q, vec4(s * 0.25, 1.0));
}
#elif MODE == 9
// Dof_HorzBlur / Dof_VertBlur: 15 linear taps at 0, +-0.5 .. +-3.5 texels (dsx / dsy of the quarter target)
layout(set = 0, binding = 0) uniform sampler2D src;
layout(rgba8, set = 0, binding = 1) uniform restrict writeonly image2D dst;
void main() {
	ivec2 q = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(dst);
	if (any(greaterThanEqual(q, size))) return;
	vec2 uv = (vec2(q) + 0.5) / vec2(size);
	const float w[8] = DOF_W;
	vec3 s = w[0] * texture(src, uv).rgb;
	for (int i = 1; i < 8; i++) {
		vec2 o = float(i) * 0.5 * pc.step_uv;
		s += w[i] * (texture(src, uv + o).rgb + texture(src, uv - o).rgb);
	}
	imageStore(dst, q, vec4(min(s, vec3(1.0)), 1.0));
}
#elif MODE == 10
// Dof_DepthBlurMask: the client's depth texture holds z before the divide, (view depth - zn) * zf / (zf - zn); Godot's
// depth is reversed (1 at the near plane, 0 where nothing was drawn, which the client's ps kills: the click's black stays).
// The view depth from it: perspective n f / (raw (f - n) + n), orthogonal (linear) f - raw (f - n). The client's own
// orthogonal z would be 0..1 and put every pixel inside gfNearZ (all blurred); its field camera is never orthogonal, so the
// orthogonal view depth goes through the same conversion as the perspective one
layout(set = 0, binding = 0) uniform sampler2D depth;
layout(rgba8, set = 0, binding = 1) uniform restrict writeonly image2D dst;
void main() {
	ivec2 q = ivec2(gl_GlobalInvocationID.xy);
	if (any(greaterThanEqual(q, imageSize(dst)))) return;
	float raw = texelFetch(depth, q, 0).r;
	float m = 0.0;
	if (raw > 0.0) {
		float zr = pc.z_far - pc.z_near;
		float vd = pc.ortho > 0.5 ? pc.z_far - raw * zr : pc.z_near * pc.z_far / (raw * zr + pc.z_near);
		float d = (vd - pc.z_near) * pc.z_far / zr;
		if (d <= pc.dof_near) m += (1.0 - d / pc.dof_near) * DOF_STRENGTH;
		if (d >= pc.dof_far && d <= pc.dof_far + DOF_FADE) m += clamp((d - pc.dof_far) / DOF_FADE, 0.0, 1.0) * DOF_STRENGTH;
		if (d >= pc.dof_far + DOF_FADE) m += DOF_STRENGTH;
	}
	imageStore(dst, q, vec4(clamp(m, 0.0, 1.0), 0.0, 0.0, 1.0));
}
#elif MODE == 11
// Dof_DepthBlurHorzFore / VertFore: the largest weighted mask tap of -7 .. 7 point-sampled texels, times 1 / w[0]
layout(set = 0, binding = 0) uniform sampler2D src;
layout(rgba8, set = 0, binding = 1) uniform restrict writeonly image2D dst;
void main() {
	ivec2 q = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(dst);
	if (any(greaterThanEqual(q, size))) return;
	vec2 uv = (vec2(q) + 0.5) / vec2(size);
	const float w[8] = DOF_W;
	float m = 0.0;
	for (int i = -7; i <= 7; i++) m = max(m, texture(src, uv + float(i) * pc.step_uv).x * w[abs(i)]);
	imageStore(dst, q, vec4(min(m * DOF_FORE, 1.0), texture(src, uv).y, 0.0, 1.0));
}
#elif MODE == 17
// the scene the shimmer's final pass reads at a pixel's offset (it writes the scene in place)
layout(rgba16f, set = 0, binding = 0) uniform restrict readonly image2D scene;
layout(rgba16f, set = 0, binding = 1) uniform restrict writeonly image2D dst;
void main() {
	ivec2 p = ivec2(gl_GlobalInvocationID.xy);
	if (any(greaterThanEqual(p, imageSize(dst)))) return;
	imageStore(dst, p, imageLoad(scene, p));
}
#elif MODE == 18
// fastshimmer mode 0: the view depth (as mode 10) for the next frame's shimmer meshes, 1e30 where nothing was drawn
layout(set = 0, binding = 0) uniform sampler2D depth;
layout(r32f, set = 0, binding = 1) uniform restrict writeonly image2D dst;
void main() {
	ivec2 q = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(dst);
	if (any(greaterThanEqual(q, size))) return;
	float raw = texture(depth, (vec2(q) + 0.5) / vec2(size)).r;
	float zr = pc.z_far - pc.z_near;
	float vd = raw > 0.0 ? pc.z_near * pc.z_far / (raw * zr + pc.z_near) : 1e30;
	imageStore(dst, q, vec4(vd, 0.0, 0.0, 1.0));
}
#else
#ifdef OUTLINE
layout(set = 0, binding = 2) uniform sampler2D omask;
layout(set = 0, binding = 3) uniform sampler2D oblur;
// OutlineTechnique ps (outline.fxo): inside an outlined object (its mask channel full) the scene stays; around it the blurred
// mask's larger channel blends in that channel's colour, g_kOutlineColors c0 / c1 = outlineColor0 0xf0b266 / outlineColor1
// 0xb2f066 times outlineBoost 3 (MS2OutlinePreProcessor ctor, ms2outlinepreprocessor.cpp:83-101), into the 8-bit scene
vec3 outline(vec3 s, vec2 uv) {
	const vec3 c0 = vec3(240.0, 178.0, 102.0) / 255.0 * 3.0;
	const vec3 c1 = vec3(178.0, 240.0, 102.0) / 255.0 * 3.0;
	vec2 b = texture(oblur, uv).xy;
	vec2 m = texture(omask, uv).xy;
	bool first = b.x - b.y >= 0.0;
	float a = clamp((first ? m.x : m.y) >= 1.0 ? 0.0 : max(b.x, b.y), 0.0, 1.0);
	vec3 oc = first ? c0 : c1;
	if (pc.hdr_max > 1.0) {
		vec3 sdr = min(mix(min(s, vec3(1.0)), oc, a), vec3(1.0));
		return sdr + max(s - vec3(1.0), vec3(0.0)) * (1.0 - a);
	}
	return min(mix(s, oc, a), vec3(1.0));
}
#endif
#if MODE == 2
layout(rgba16f, set = 0, binding = 0) uniform restrict image2D scene;
layout(set = 0, binding = 1) uniform sampler2D bloom;
" + PtTone.Glsl + PtTone.HdrGlsl + PtTone.InverseGlsl + PtTone.InverseHdrGlsl + PtTone.AddGlsl + @"#ifdef SHIMMER
// The bloom final pixel shader with the shimmer (the client's final ps, postprocessing.fxo HeatShimmer): s0 the scene and
// s2 texture 6 point-sampled, s1 the bloom linear; g_fPerturbationMultiplier 0.01, g_fShimmerBrightness 1:
//   s = s2(uv); uv2 = uv + (2 s.rg - 1) * 0.01; bent = s and s2(uv2) both off (0.5, 0.5) by more than 0.03 in r or g
//   out = (s0(bent ? uv2 : uv) + bloomscale s1(same uv)) * (1 + s.b)
// texture 6 is 8-bit (A8R8G8B8), so its values are read at that precision
layout(rgba16f, set = 0, binding = 5) uniform restrict readonly image2D scopy;
layout(set = 0, binding = 6) uniform sampler2D shimmer;
vec3 q8(vec3 x) { return floor(clamp(x, 0.0, 1.0) * 255.0 + 0.5) / 255.0; }
bool moved(vec3 s) { return abs(s.r - 0.5) > 0.03 || abs(s.g - 0.5) > 0.03; }
#endif
void main() {
	ivec2 p = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(scene);
	if (any(greaterThanEqual(p, size))) return;
	vec4 c = imageLoad(scene, p);
	vec2 uv = (vec2(p) + 0.5) / vec2(size);
#ifdef SHIMMER
	vec3 s = q8(texture(shimmer, uv).rgb);
	vec2 uv2 = uv + (2.0 * s.rg - 1.0) * 0.01;
	bool bent = moved(s) && moved(q8(texture(shimmer, uv2).rgb));
	vec2 bu = bent ? uv2 : uv;
	vec3 base = bent ? imageLoad(scopy, clamp(ivec2(floor(bu * vec2(size))), ivec2(0), size - 1)).rgb : c.rgb;
	vec3 base_in = pc.hdr_max > 1.0 ? max(base, vec3(0.0)) : min(base, vec3(1.0));
	vec3 g = add_bloom(base_in, pc.scale * texture(bloom, bu).rgb) * (1.0 + s.b);
#else
	vec3 base_in = pc.hdr_max > 1.0 ? max(c.rgb, vec3(0.0)) : min(c.rgb, vec3(1.0));
	vec3 g = add_bloom(base_in, pc.scale * texture(bloom, uv).rgb);
#endif
#ifdef DOF_OUT
	imageStore(scene, p, vec4(pc.hdr_max > 1.0 ? g : min(g, vec3(1.0)), c.a));   // the 8-bit scene the depth of field reads (unclamped in HDR)
#else
#ifdef OUTLINE
	g = outline(pc.hdr_max > 1.0 ? g : min(g, vec3(1.0)), uv);
#endif
	imageStore(scene, p, vec4(hdr_finish(g), c.a));
#endif
}
#elif MODE == 12
// Dof_DepthOfField: s0 the blurred quarter scene (linear), s1 the scene, s2 the mask (point): lerp(scene, blur, mask.x)
layout(rgba16f, set = 0, binding = 0) uniform restrict image2D scene;
layout(set = 0, binding = 1) uniform sampler2D blur;
layout(set = 0, binding = 4) uniform sampler2D dmask;
void main() {
	ivec2 p = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(scene);
	if (any(greaterThanEqual(p, size))) return;
	vec4 c = imageLoad(scene, p);
	vec2 uv = (vec2(p) + 0.5) / vec2(size);
	vec3 base_in = pc.hdr_max > 1.0 ? max(c.rgb, vec3(0.0)) : min(c.rgb, vec3(1.0));
	vec3 g = mix(base_in, texture(blur, uv).rgb, texelFetch(dmask, p, 0).x);
#ifdef OUTLINE
	g = outline(g, uv);
#endif
	imageStore(scene, p, vec4(hdr_finish(g), c.a));
}
#else
layout(rgba16f, set = 0, binding = 0) uniform restrict image2D scene;
void main() {
	ivec2 p = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(scene);
	if (any(greaterThanEqual(p, size))) return;
	vec4 c = imageLoad(scene, p);
	vec3 g = c.rgb;
#ifdef OUTLINE
	g = outline(pc.hdr_max > 1.0 ? max(g, vec3(0.0)) : min(g, vec3(1.0)), (vec2(p) + 0.5) / vec2(size));
#endif
	imageStore(scene, p, vec4(hdr_finish(g), c.a));
}
#endif
#endif
";

    public Ms2Bloom()
    {
        EffectCallbackType = EffectCallbackTypeEnum.PostTransparent;
        // with multisampling on the passes read and write the resolved colour buffer (the tonemapper's input): this asks
        // Godot to resolve it before the effect runs (CompositorEffect.access_resolved_color); no cost without multisampling
        AccessResolvedColor = true;
        RenderingServer.CallOnRenderThread(Callable.From(Init));
    }

    void Init()
    {
        if (NoPasses)
        {
            setup = -1;
            return;
        }
        rd = RenderingServer.GetRenderingDevice();
        if (rd == null)
        {
            GD.PushError("bloom: no RenderingDevice");
            setup = -1;
            return;
        }
        var dof = DofDefines();
        for (int m = 0; m < FirstDofMode; m++)
            if (!Compile(m, dof))
            {
                rd = null;
                setup = -1;
                return;
            }
        black = rd.TextureCreate(new RDTextureFormat { Format = RenderingDevice.DataFormat.R8G8B8A8Unorm, Width = 1, Height = 1, UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanUpdateBit }, new RDTextureView(), new Array<byte[]> { new byte[4] });
        sampler = rd.SamplerCreate(new RDSamplerState
        {
            MinFilter = RenderingDevice.SamplerFilter.Linear,
            MagFilter = RenderingDevice.SamplerFilter.Linear,
            RepeatU = RenderingDevice.SamplerRepeatMode.ClampToEdge,
            RepeatV = RenderingDevice.SamplerRepeatMode.ClampToEdge,
        });
        // the blur samples with BasePointClampSampler (postprocessing.fxo, HDRRenderStep_Bloom ps): its vertical step of
        // 1 / width is a fraction of a texel, so the client's taps snap to rows
        point = rd.SamplerCreate(new RDSamplerState
        {
            MinFilter = RenderingDevice.SamplerFilter.Nearest,
            MagFilter = RenderingDevice.SamplerFilter.Nearest,
            RepeatU = RenderingDevice.SamplerRepeatMode.ClampToEdge,
            RepeatV = RenderingDevice.SamplerRepeatMode.ClampToEdge,
        });
        setup = 1;
    }

    /// <summary>Compiles one mode's pass; false (and the error logged) when the shader does not compile.</summary>
    bool Compile(int m, string dof)
    {
        var spirv = rd.ShaderCompileSpirVFromSource(new RDShaderSource
        {
            Language = RenderingDevice.ShaderLanguage.Glsl,
            SourceCompute = "#version 450\n" + $"#define MODE {ModeDefines[m]}\n" + dof + CurveDefine + Code,
        });
        if (!string.IsNullOrEmpty(spirv.CompileErrorCompute))
        {
            GD.PushError("bloom shader: " + spirv.CompileErrorCompute);
            return false;
        }
        shaders[m] = rd.ShaderCreateFromSpirV(spirv);
        pipes[m] = rd.ComputePipelineCreate(shaders[m]);
        return true;
    }

    /// <summary>The depth of field's passes (modes 7-13), compiled on the render thread the first frame that draws it, so
    /// with advancedEffect off (the default) and in the gamma-only views no time goes to them. A failed compile leaves the
    /// depth of field off; the bloom and the conversion keep running.</summary>
    bool DofReady()
    {
        if (dofShaders == 0)
        {
            dofShaders = 1;
            var dof = DofDefines();
            for (int m = FirstDofMode; m < FirstShimmerMode; m++)
                if (!Compile(m, dof))
                {
                    dofShaders = -1;
                    break;
                }
        }
        return dofShaders > 0;
    }

    /// <summary>The shimmer's passes (modes 14-18), compiled on the render thread the first frame that draws a shimmer mesh;
    /// a failed compile leaves the shimmer off (its meshes bend nothing).</summary>
    bool ShimmerReady()
    {
        if (shimmerShaders == 0)
        {
            shimmerShaders = 1;
            var dof = DofDefines();
            for (int m = FirstShimmerMode; m < Modes; m++)
                if (!Compile(m, dof))
                {
                    shimmerShaders = -1;
                    break;
                }
        }
        return shimmerShaders > 0;
    }

    /// <summary>The passes compiled so far (a check reads it once the effect has drawn).</summary>
    public int CompiledPasses
    {
        get
        {
            int n = 0;
            for (int m = 0; m < Modes; m++)
                if (shaders[m].IsValid) n++;
            return n;
        }
    }

    Rid Target(Vector2I size, RenderingDevice.DataFormat format = RenderingDevice.DataFormat.R8G8B8A8Unorm) => rd.TextureCreate(new RDTextureFormat
    {
        Format = format,
        Width = (uint)size.X,
        Height = (uint)size.Y,
        UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.StorageBit,
    }, new RDTextureView());

    void FreeTargets()
    {
        foreach (var t in new[] { bright, blurH, blurV })
            if (t.IsValid) rd.FreeRid(t);
        bright = blurH = blurV = default;
    }

    /// <summary>The depth of field's targets (DepthOfFieldRenderStep m_b0 / m_b8 at quarter size, m_a0 / m_a8 full size).</summary>
    void FreeDofTargets()
    {
        foreach (var t in new[] { dofA, dofB, dofMaskA, dofMaskB })
            if (t.IsValid) rd.FreeRid(t);
        dofA = dofB = dofMaskA = dofMaskB = default;
    }

    /// <summary>DepthOfFieldRenderStep (postprocessingservice.cpp:548-628) on the gamma scene in <paramref name="color"/>,
    /// then the outline (step 0x11) and the conversion.</summary>
    void RunDof(Vector2I size, Vector2I window, Rid color, Rid depth, Rid mask)
    {
        var q = size / 4;
        var wq = window / 4;   // the blur steps are fractions of the window, so the effect keeps its width in window pixels when FSR draws smaller
        if (size != dofSize || !dofA.IsValid)
        {
            FreeDofTargets();
            dofSize = size;
            dofA = Target(q);
            dofB = Target(q);
            dofMaskA = Target(size);
            dofMaskB = Target(size);
        }
        Run(8, q, Vector2.Zero, Image(0, color), Image(1, dofA));
        Run(9, q, new Vector2(1f / wq.X, 0), Sampled(0, dofA), Image(1, dofB));
        Run(9, q, new Vector2(0, 1f / wq.Y), Sampled(0, dofB), Image(1, dofA));
        Run(10, size, Vector2.Zero, Sampled(0, depth, true), Image(1, dofMaskA));
        Run(11, size, new Vector2(1f / window.X, 0), Sampled(0, dofMaskA, true), Image(1, dofMaskB));
        Run(11, size, new Vector2(0, 1f / window.Y), Sampled(0, dofMaskB, true), Image(1, dofMaskA));
        if (mask.IsValid)
        {
            Run(4, size, OutlineStep(window), Sampled(0, mask, true), Image(1, outlineV));
            Run(13, size, Vector2.Zero, Image(0, color), Sampled(1, dofA), Sampled(2, mask, true), Sampled(3, outlineV, true), Sampled(4, dofMaskA, true));
        }
        else Run(12, size, Vector2.Zero, Image(0, color), Sampled(1, dofA), Sampled(4, dofMaskA, true));
    }

    /// <summary>The scene copy the shimmer's final pass reads (held only while a shimmer mesh is drawn).</summary>
    void FreeShimmerTargets()
    {
        if (sceneCopy.IsValid) rd.FreeRid(sceneCopy);
        sceneCopy = default;
    }

    /// <summary>The shimmer target when a shimmer mesh is drawn this frame, else an invalid id (and the copy goes).</summary>
    Rid ShimmerTarget(Vector2I size, RenderData renderData)
    {
        var pass = Shimmer;   // read once: the main thread owns the field
        var tex = pass != null && pass.Drawn && IsInstanceValid(pass) && ShimmerReady() ? pass.Texture() : default;
        if (!tex.IsValid)
        {
            if (sceneCopy.IsValid) FreeShimmerTargets();
            return default;
        }
        if (size != copySize || !sceneCopy.IsValid)
        {
            FreeShimmerTargets();
            copySize = size;
            sceneCopy = Target(size, RenderingDevice.DataFormat.R16G16B16A16Sfloat);
        }
        // fastshimmer mode 0: this frame's view depth for the next frame's occluder test (ShimmerPass.DepthTarget)
        occludeDepth = pass.Occlude ? ShimmerPass.DepthTarget(out occludeSize) : default;
        if (occludeDepth.IsValid && (occludeSize.X < 2 || !Planes(renderData) || ortho > 0.5f)) occludeDepth = default;
        return tex;
    }

    Rid occludeDepth;
    Vector2I occludeSize;

    /// <summary>The outline blur's full-size target (OutlineRenderStep m_c0), held only while something is outlined. A second
    /// target (m_b8) is not needed: one of the two passes is always a copy.</summary>
    void FreeOutlineTargets()
    {
        if (outlineV.IsValid) rd.FreeRid(outlineV);
        outlineV = default;
    }

    /// <summary>The outline mask when it is drawn this frame, else an invalid id (and the blur targets go).</summary>
    Rid OutlineMask(Vector2I size)
    {
        var pass = Outline;   // read once: the main thread owns the field
        var mask = pass != null && pass.Drawn && IsInstanceValid(pass) ? pass.Texture() : default;
        if (!mask.IsValid)
        {
            if (outlineV.IsValid) FreeOutlineTargets();
            return default;
        }
        if (size != outlineSize || !outlineV.IsValid)
        {
            FreeOutlineTargets();
            outlineSize = size;
            outlineV = Target(size);
        }
        return mask;
    }

    /// <summary>The stepping pass's step: one texel of the window's longer side, along its shorter side (in v when at least
    /// as wide as tall, else in u), as the client's OuterBlur_V / OuterBlur_H registers hold it.</summary>
    static Vector2 OutlineStep(Vector2I size)
    {
        var (across, down) = Ms2.Formats.Options.OutlineBlur.Steps(size.X, size.Y);
        return new(across, down);
    }

    /// <summary>OutlineRenderStep (outlinerenderstep.cpp:19-77): the mask blurred along the window's shorter side (the other
    /// pass reads zero offsets, so it is a copy and is skipped), then composited. In a landscape window the client's ring is
    /// thin and only above and below the mask's edges.</summary>
    void RunOutline(int mode, Vector2I size, Vector2I window, Rid color, Rid mask, Uniform bloom, Uniform f = default, Uniform g = default)
    {
        Run(4, size, OutlineStep(window), Sampled(0, mask, true), Image(1, outlineV));
        if (bloom.Tex.IsValid) Run(mode, size, Vector2.Zero, Image(0, color), bloom, Sampled(2, mask, true), Sampled(3, outlineV, true), default, f, g);
        else Run(mode, size, Vector2.Zero, Image(0, color), Sampled(2, mask, true), Sampled(3, outlineV, true));
    }

    /// <summary>One binding of a pass's uniform set: an image, or a texture with its sampler. A value, so a frame's passes
    /// make no RDUniform wrapper once their set is known.</summary>
    readonly record struct Uniform(RenderingDevice.UniformType Type, int Binding, Rid Sampler, Rid Tex);

    /// <summary>A pass's whole uniform set by what is in it (unused slots default).</summary>
    readonly record struct SetKey(int Mode, Uniform A, Uniform B, Uniform C, Uniform D, Uniform E, Uniform F, Uniform G);

    static Uniform Image(int binding, Rid tex) => new(RenderingDevice.UniformType.Image, binding, default, tex);

    Uniform Sampled(int binding, Rid tex, bool nearest = false) =>
        new(RenderingDevice.UniformType.SamplerWithTexture, binding, nearest ? point : sampler, tex);

    // The uniform sets by their contents, render thread only. UniformSetCacheRD frees a set when a texture in it is freed
    // (a resize, an outline that ends), so a remembered set is used only while the device still holds it; a freed texture's
    // id is never handed out again, so a stale entry is never matched by new textures, and the map is cleared when it grows.
    readonly System.Collections.Generic.Dictionary<SetKey, Rid> sets = new();

    Rid UniformSet(SetKey key)
    {
        if (sets.TryGetValue(key, out var known) && rd.UniformSetIsValid(known)) return known;
        if (sets.Count >= 64) sets.Clear();
        // the cache copies the uniforms into its own set, so the wrappers are disposed here (they ran at ~9 a frame
        // and sat in the SDK's disposables tracker until a GC finalized them)
        // an Array<T> only wraps a non-generic Array, and that one is what the tracker holds: build it under `using`
        // Add(u) converts each uniform to a Variant that holds a reference to the native RDUniform; that Variant is
        // disposable too, and left alone it kept every uniform alive (ObjectCount and the tracker's Variant entries
        // grew by ~9 a frame until a GC): convert under `using`, the array keeps its own copy
        using var raw = new Godot.Collections.Array();
        Add(raw, key.A); Add(raw, key.B); Add(raw, key.C); Add(raw, key.D); Add(raw, key.E); Add(raw, key.F); Add(raw, key.G);
        var set = UniformSetCacheRD.GetCache(shaders[key.Mode], 0, new Array<RDUniform>(raw));
        sets[key] = set;
        return set;
    }

    static void Add(Godot.Collections.Array raw, Uniform u)
    {
        if (!u.Tex.IsValid) return;
        using var r = new RDUniform { UniformType = u.Type, Binding = u.Binding };
        if (u.Sampler.IsValid) r.AddId(u.Sampler);
        r.AddId(u.Tex);
        using var v = Variant.From(r);
        raw.Add(v);
    }

    void Run(int mode, Vector2I size, Vector2 step, Uniform a, Uniform b = default, Uniform c = default, Uniform d = default,
        Uniform e = default, Uniform f = default, Uniform g = default)
    {
        var set = UniformSet(new SetKey(mode, a, b, c, d, e, f, g));
        var pc = pcValues;   // render thread only: reused, no array a pass
        pc[0] = step.X; pc[1] = step.Y; pc[2] = Threshold; pc[3] = Offset; pc[4] = BloomScale; pc[5] = GlowScale;
        pc[6] = dofNear; pc[7] = dofFar; pc[8] = zNear; pc[9] = zFar; pc[10] = ortho; pc[11] = TracedBy?.Traced ?? Traced ? 1f : 0f;
        float ov = HdrMaxLinearOverride;
        float hdrMax = ov > 0f ? ov : HdrOutput.MaxLinear;
        pc[12] = hdrMax;
        pc[13] = hdrMax > 1f ? PtTone.Curve(PtTone.Contrast, PtTone.White * hdrMax, hdrMax).W : PtTone.Curve().W;
        pc[14] = 0f; pc[15] = 0f;
        var bytes = pcBytes;
        Buffer.BlockCopy(pc, 0, bytes, 0, bytes.Length);
        long list = rd.ComputeListBegin();
        rd.ComputeListBindComputePipeline(list, pipes[mode]);
        rd.ComputeListBindUniformSet(list, set, 0);
        rd.ComputeListSetPushConstant(list, bytes, (uint)bytes.Length);
        rd.ComputeListDispatch(list, (uint)(size.X + 7) / 8, (uint)(size.Y + 7) / 8, 1);
        rd.ComputeListEnd();
    }

    public override void _RenderCallback(int effectCallbackType, RenderData renderData)
    {
        if (rd == null || effectCallbackType != (int)EffectCallbackTypeEnum.PostTransparent) return;
        // disposed here, on the render thread: a wrapper left to the GC finalizer can hold the last reference to a freed
        // viewport's buffers (the character list's capture), and their textures then fail to free off the render thread
        using var data = renderData;   // the callback's wrapper is new each frame; left alone it stays tracked until a GC
        using var sceneBuffers = renderData.GetRenderSceneBuffers();
        if (sceneBuffers is not RenderSceneBuffersRD buffers) return;
        var size = buffers.GetInternalSize();
        var window = buffers.GetTargetSize();   // the window; larger than size while FSR draws the world smaller
        // in layout units while the UI is drawn at the screen's pixels (the root's target is the screen's then, ScreenMode)
        var stretched = ScreenMode.StretchedTarget;
        var (bw, bh) = Ms2.Formats.Options.UiRaster.BlurWindow(window.X, window.Y, stretched.X, stretched.Y, ScreenMode.ContentRatio);
        window = new Vector2I(bw, bh);
        if (window.X < size.X || window.Y < size.Y) window = size;
        var mask = size.X > 0 && size.Y > 0 ? OutlineMask(size) : default;
        bool dof = Dof && size.X >= 4 && size.Y >= 4 && DofReady() && DofSetup(renderData);
        if (!dof && dofA.IsValid) FreeDofTargets();
        if (ConvertOnly)
        {
            if (sceneCopy.IsValid) FreeShimmerTargets();   // HDR off: no bloom final, no shimmer (ShimmerPass is off too)
            for (uint view = 0; view < buffers.GetViewCount(); view++)
            {
                var c = buffers.GetColorLayer(view, false);
                if (dof) RunDof(size, window, c, buffers.GetDepthLayer(view, false), mask);
                else if (mask.IsValid) RunOutline(6, size, window, c, mask, default);
                else Run(3, size, Vector2.Zero, Image(0, c));
            }
            return;
        }
        if (size.X < 4 || size.Y < 4) return;
        var q = size / 4;
        if (q != quarter || !bright.IsValid)
        {
            FreeTargets();
            quarter = q;
            bright = Target(q);
            blurH = Target(q);
            blurV = Target(q);
        }
        var texel = 1f / (window.X / 4);   // the client steps both blur passes by 1 / width
        var shimmer = ShimmerTarget(size, renderData);
        Uniform copy = shimmer.IsValid ? Image(5, sceneCopy) : default, bent = shimmer.IsValid ? Sampled(6, shimmer, true) : default;
        for (uint view = 0; view < buffers.GetViewCount(); view++)
        {
            var color = buffers.GetColorLayer(view, false);
            var glowPass = Glow;   // read once: the main thread owns the field
            var glowTex = glowPass != null && IsInstanceValid(glowPass) ? glowPass.Texture() : default;
            Run(0, q, Vector2.Zero, Image(0, color), Image(1, bright), Sampled(2, glowTex.IsValid ? glowTex : black));
            Run(1, q, new Vector2(texel, 0), Sampled(0, bright, true), Image(1, blurH));
            Run(1, q, new Vector2(0, texel), Sampled(0, blurH, true), Image(1, blurV));
            if (shimmer.IsValid)
            {
                if (view == 0 && occludeDepth.IsValid) Run(18, occludeSize, Vector2.Zero, Sampled(0, buffers.GetDepthLayer(view, false), true), Image(1, occludeDepth));
                Run(17, size, Vector2.Zero, Image(0, color), Image(1, sceneCopy));
            }
            if (dof)
            {
                if (shimmer.IsValid) Run(16, size, Vector2.Zero, Image(0, color), Sampled(1, blurV), default, default, default, copy, bent);
                else Run(7, size, Vector2.Zero, Image(0, color), Sampled(1, blurV));
                RunDof(size, window, color, buffers.GetDepthLayer(view, false), mask);
            }
            else if (mask.IsValid) RunOutline(shimmer.IsValid ? 15 : 5, size, window, color, mask, Sampled(1, blurV), copy, bent);
            else if (shimmer.IsValid) Run(14, size, Vector2.Zero, Image(0, color), Sampled(1, blurV), default, default, default, copy, bent);
            else Run(2, size, Vector2.Zero, Image(0, color), Sampled(1, blurV));
        }
    }

    /// <summary>The frame's depth of field range (gfRange, gfNearZ) and the camera's z planes for the depth conversion.</summary>
    bool DofSetup(RenderData renderData)
    {
        var range = DofRange;   // read once: the main thread owns the camera
        dofNear = range?.DofNear ?? Ms2.Formats.Options.DepthOfField.DefaultNear;
        dofFar = range?.DofFar ?? Ms2.Formats.Options.DepthOfField.DefaultFar;
        if (dofNear <= 0) return false;   // the mask divides by gfNearZ
        return Planes(renderData);
    }

    /// <summary>The camera's z planes and orthogonal flag of the frame, for the depth conversions (modes 10 and 18).</summary>
    bool Planes(RenderData renderData)
    {
        using var scene = renderData.GetRenderSceneData();
        if (scene == null) return false;
        var proj = scene.GetCamProjection();
        bool orthogonal = proj.IsOrthogonal();
        ortho = orthogonal ? 1f : 0f;
        // the scene data's projection is the one the frame drew with: reversed z in 0..1, which GetZNear / GetZFar (GL's
        // -1..1) do not read; the planes from its z terms. Perspective: depth = c32 / view depth - c22 with c22 = n / (f - n),
        // c32 = n f / (f - n); orthogonal: depth = c32 - c22 view depth with c22 = 1 / (f - n), c32 = f / (f - n)
        float c22 = proj.Z.Z, c32 = proj.W.Z;
        if (c22 == 0) return false;
        zNear = orthogonal ? (c32 - 1f) / c22 : c32 / (1f + c22);
        zFar = c32 / c22;
        return zFar > zNear;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) FreeRids();
    }

    /// <summary>Render thread (or the predelete of an effect nobody released). Once: the callback returns while rd is null.</summary>
    void FreeRids()
    {
        if (rd != null)
        {
            FreeTargets();
            FreeOutlineTargets();
            FreeDofTargets();
            FreeShimmerTargets();
            for (int m = 0; m < Modes; m++)
                if (shaders[m].IsValid) rd.FreeRid(shaders[m]);   // frees the pipeline too
            if (sampler.IsValid) rd.FreeRid(sampler);
            if (point.IsValid) rd.FreeRid(point);
            if (black.IsValid) rd.FreeRid(black);
            sets.Clear();
            rd = null;
        }
    }
}
