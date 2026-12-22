using System;
using Godot;

namespace Ms2Godot;

/// <summary>
/// The path traced field back into the form the rest of the frame expects. The field and character shaders' traced forms
/// output linear albedo and emission (their raster forms output the client's gamma values), so the traced colour buffer is
/// linear light with no upper bound. Right after the trace (post opaque) this pass puts it through the field's camera
/// (<see cref="PtTone"/>: a fixed exposure, then Godot's AgX curve, which rolls the highlights off to white), turns that
/// into gamma values (the sRGB encode, the inverse of the shaders' decode), and then applies what the traced forms leave
/// out, in gamma as the raster frame does: the client's height fog and depth fog (ms2_fog.gdshaderinc, field_lit.gdshader),
/// from the depth buffer. The buffer then holds what the raster frame's does, the client's 8-bit range, so the bloom keeps
/// the client's threshold. A pixel no camera ray hit (depth at the far plane) gets the background back: the clear colour,
/// or in canvas mode (the field backdrop, FieldBackdrop) the colour buffer as it stood before the trace, copied pre opaque.
/// The blended meshes, effects and particles then draw rasterized over it in gamma, and the bloom, glow, outline and
/// shimmer passes run as without tracing. Made only while path tracing is on (Field.Pt.cs). The engine rasterizes
/// a frame when too many of its surfaces wait for their traced pipeline or none can be built; the pass runs on the traced
/// frames only (<see cref="Traced"/>).
/// </summary>
public partial class PtEncode : CompositorEffect
{
    const string Code = @"
layout(local_size_x = 8, local_size_y = 8) in;
layout(rgba16f, set = 0, binding = 0) uniform restrict image2D scene;
layout(rgba16f, set = 0, binding = 2) uniform restrict image2D back;
#if MODE == 1
layout(set = 0, binding = 1) uniform sampler2D depth_tex;
// inv_proj: this frame's; cam: view to world; prev_vp: last frame's world to clip; prev_eye: last frame's camera position;
// fog: near, far, bias, off; fog_color; hfog: upper, lower, density; hfog_color; bg: the clear colour (linear), w 1 for the
// canvas copy; acc: x 1 to start the history again, y the most frames it averages, z the brightest a new sample counts,
// w the most frames a moving surface point averages (0: no motion vectors, the camera's motion alone); tone: the field's
// exposure (0: none, the encode alone), then the AgX curve's contrast, toe_a and slope; tone_w: the curve's w (PtTone)
layout(set = 0, binding = 3, std140) uniform Frame { mat4 inv_proj; mat4 cam; mat4 prev_vp; vec4 prev_eye; vec4 fog; vec4 fog_color;
	vec4 hfog; vec4 hfog_color; vec4 bg; vec4 acc; vec4 tone; vec4 tone_w; } f;
layout(rgba16f, set = 0, binding = 4) uniform restrict readonly image2D hist_in;
layout(r32f, set = 0, binding = 5) uniform restrict readonly image2D dist_in;
layout(rgba16f, set = 0, binding = 6) uniform restrict writeonly image2D hist_out;
layout(r32f, set = 0, binding = 7) uniform restrict writeonly image2D dist_out;
// the tracer's motion vectors (last frame's uv minus this one's, the surface's own motion: moving and skinned meshes too)
layout(set = 0, binding = 8) uniform sampler2D velocity_tex;

vec3 encode(vec3 c) {
	c = max(c, vec3(0.0));
	return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c));
}

" + PtTone.Glsl + PtTone.HdrGlsl + @"
#endif

void main() {
	ivec2 p = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(scene);
	if (any(greaterThanEqual(p, size))) return;
#if MODE == 0
	imageStore(back, p, imageLoad(scene, p));
#else
	float d = texelFetch(depth_tex, p, 0).r;
	if (d <= 0.0) {
		imageStore(hist_out, p, vec4(0.0));
		imageStore(dist_out, p, vec4(-1.0));
		imageStore(scene, p, f.bg.w > 0.5 ? imageLoad(back, p) : vec4(f.bg.rgb, 1.0));
		return;
	}
	vec4 c = imageLoad(scene, p);
	vec2 ndc = (vec2(p) + 0.5) / vec2(size) * 2.0 - 1.0;
	vec4 v = f.inv_proj * vec4(ndc, d, 1.0);
	v.xyz /= v.w;
	vec3 w = (f.cam * vec4(v.xyz, 1.0)).xyz;
	// the running average of the traced light at this surface point: last frame's pixel where the point was, kept when
	// that pixel saw the same distance (else the surface moved or was hidden there and the average starts again)
	vec3 lin = min(c.rgb, vec3(f.acc.z));
	float n = 0.0;
	vec3 sum = vec3(0.0);
	if (f.acc.x < 0.5) {
		vec4 pc = f.prev_vp * vec4(w, 1.0);
		if (pc.w > 0.0) {
			vec2 at = (pc.xy / pc.w * 0.5 + 0.5) * vec2(size);
			float most = f.acc.y;
			if (f.acc.w > 0.0) {
				// where the point itself was: a moving or animated surface keeps its own history (not the pixel's), and a
				// short one, its light changes as it moves
				vec2 own = ((vec2(p) + 0.5) / vec2(size) + texelFetch(velocity_tex, p, 0).xy) * vec2(size);
				if (distance(own, at) > 0.5) most = f.acc.w;
				at = own;
			}
			ivec2 q = ivec2(floor(at));
			if (all(greaterThanEqual(q, ivec2(0))) && all(lessThan(q, size))) {
				float was = imageLoad(dist_in, q).r, now = distance(w, f.prev_eye.xyz);
				if (was > 0.0 && abs(was - now) < now * 0.01 + 1.0) {
					vec4 h = imageLoad(hist_in, q);
					n = min(h.a, most - 1.0);
					sum = h.rgb;
				}
			}
		}
	}
	vec3 avg = mix(sum, lin, 1.0 / (n + 1.0));
	imageStore(hist_out, p, vec4(avg, n + 1.0));
	imageStore(dist_out, p, vec4(length(v.xyz)));
	// the camera (exposure, then the filmic curve) on the linear light; the fog after it, in gamma
	vec3 g = encode(f.tone.x > 0.0 ? agx_hdr(avg * f.tone.x, f.tone.y, f.tone.z, f.tone.w, f.tone_w.x, f.tone_w.y) : avg);
	if (f.hfog.z > 0.0) {
		float hf = f.hfog.z;
		if (w.y > f.hfog.x) {
			hf = 0.0;
		} else if (w.y > f.hfog.y) {
			hf = f.hfog.z * (1.0 - (w.y - f.hfog.y) / (f.hfog.x - f.hfog.y));
		}
		g = mix(g, f.hfog_color.rgb, hf);
	}
	if (f.fog.w == 0.0) {
		float range = f.fog.y - f.fog.x, left = f.fog.y + f.fog.z + v.z;
		float share = range == 0.0 ? (left >= 0.0 ? 0.0 : 1.0) : 1.0 - clamp(left / range, 0.0, 1.0);
		g = mix(g, f.fog_color.rgb, share);
	}
	imageStore(scene, p, vec4(g, c.a));
#endif
}
";

    /// <summary>Whether the engine traced the last drawn frame: its own per-viewport counter
    /// (<see cref="PathTracer.Counter.Traced"/>, set by the trace, cleared when the viewport's draw starts), read on the render
    /// thread between the trace and this pass, so it is this frame's there. Read from the main thread it costs no wait.</summary>
    public bool Traced => traced;
    volatile bool traced;
    readonly Rid viewport;

    /// <summary>The most frames the running average of a still surface point holds (1 spp, no denoiser), and the brightest
    /// linear value a new sample counts with (a lone bright path, a firefly, would stay in the average for many frames).
    /// STILL-OPEN: the average is not rejected when a light changes, so a signal lamp's lit ground follows its lens by up to
    /// <see cref="MaxFrames"/> frames. Shortening the history on each cycling lamp's jump was tried and left the history
    /// short most of the time on fields with pulsing glows (many grainy frames); a clamp to this frame's 3x3 neighbourhood
    /// in the history shader is the general fix.</summary>
    const float MaxFrames = 16, Brightest = 16;

    /// <summary>Encode passes holding their GPU resources (the render thread's Init adds one, Free takes it off), the
    /// frames the history started again on and the frames encoded: counts for the field check (tests/PtFieldCheck.cs).</summary>
    public static int Live, Restarts, Encoded;

    /// <summary>The most frames a moving surface point (the tracer's motion vector differs from the camera's) averages.</summary>
    const float MovingFrames = 4;

    const int Floats = 16 * 3 + 4 * 9;
    RenderingDevice rd;
    readonly Rid[] shaders = new Rid[2], pipes = new Rid[2], hist = new Rid[2], dist = new Rid[2];
    Rid ubo, back;
    Vector2I backSize;
    int setup, ping;
    // set by Release on the main thread: an Init that runs after it (a turn off before the render thread's setup) makes nothing
    volatile bool released;
    // restart: the textures were made again at a new size (in either callback; the post opaque one starts the history again)
    bool wasActive, havePrev, restart;
    readonly object gate = new();
    // the frame values: 3 matrices then 7 vectors (the Frame block); the main thread's part (Set) in fogIn
    readonly float[] frame = new float[Floats];
    readonly byte[] frameBytes = new byte[Floats * 4];
    readonly float[] fogIn = new float[4 * 5];
    float exposureIn;
    // the tonemap curve's parameters (PtTone: constants)
    static readonly (float, float, float, float) curve = PtTone.Curve();
    Projection prevVp;
    Vector3 prevEye;
    readonly System.Collections.Generic.Dictionary<(int, Rid, Rid, Rid, int), Rid> sets = new();

    /// <summary>The pre opaque half (an effect has one callback point): the canvas copy, into this pass's texture.</summary>
    public readonly CompositorEffect Before;

    public PtEncode() { }

    /// <summary>The pass of the camera drawn in <paramref name="viewport"/>.</summary>
    public PtEncode(Rid viewport)
    {
        this.viewport = viewport;
        EffectCallbackType = EffectCallbackTypeEnum.PostOpaque;
        Before = new Copy(this);
        RenderingServer.CallOnRenderThread(Callable.From(Init));
    }

    partial class Copy : CompositorEffect
    {
        readonly PtEncode owner;

        public Copy() { }

        public Copy(PtEncode owner)
        {
            this.owner = owner;
            EffectCallbackType = EffectCallbackTypeEnum.PreOpaque;
        }

        public override void _RenderCallback(int effectCallbackType, RenderData renderData)
        {
            using var owned = renderData;
            owner?.Render(effectCallbackType, owned);
        }
    }

    void Init()
    {
        if (released) { setup = -1; return; }
        rd = RenderingServer.GetRenderingDevice();
        if (rd == null) { setup = -1; return; }
        for (int m = 0; m < 2; m++)
        {
            var spirv = rd.ShaderCompileSpirVFromSource(new RDShaderSource
            {
                Language = RenderingDevice.ShaderLanguage.Glsl,
                SourceCompute = "#version 450\n" + $"#define MODE {m}\n" + Code,
            });
            if (!string.IsNullOrEmpty(spirv.CompileErrorCompute))
            {
                GD.PushError("path tracing encode shader: " + spirv.CompileErrorCompute);
                setup = -1;
                return;
            }
            shaders[m] = rd.ShaderCreateFromSpirV(spirv);
            pipes[m] = rd.ComputePipelineCreate(shaders[m]);
        }
        ubo = rd.UniformBufferCreate((uint)frameBytes.Length, frameBytes);
        setup = 1;
        System.Threading.Interlocked.Increment(ref Live);
    }

    /// <summary>Frees the pass's buffers (path tracing turned off); the effect does nothing after, also when the render
    /// thread had not set it up yet.</summary>
    public void Release()
    {
        released = true;
        RenderingServer.CallOnRenderThread(Callable.From(Free));
    }

    void Free()
    {
        bool held = setup == 1;
        setup = -1;
        if (!held) return;
        Textures(default);
        foreach (var r in pipes) if (r.IsValid) rd.FreeRid(r);
        foreach (var r in shaders) if (r.IsValid) rd.FreeRid(r);
        if (ubo.IsValid) rd.FreeRid(ubo);
        System.Threading.Interlocked.Decrement(ref Live);
    }

    /// <summary>Main thread, each frame while tracing: the fog and background values (the field's globals as last set).</summary>
    public void Set(Vector4 fog, Vector3 fogColour, Vector3 hfog, Vector3 hfogColour, Color background, bool canvas, float exposure)
    {
        lock (gate)
        {
            exposureIn = exposure;
            var u = fogIn;
            u[0] = fog.X; u[1] = fog.Y; u[2] = fog.Z; u[3] = fog.W;
            u[4] = fogColour.X; u[5] = fogColour.Y; u[6] = fogColour.Z; u[7] = 0;
            u[8] = hfog.X; u[9] = hfog.Y; u[10] = hfog.Z; u[11] = 0;
            u[12] = hfogColour.X; u[13] = hfogColour.Y; u[14] = hfogColour.Z; u[15] = 0;
            u[16] = background.R; u[17] = background.G; u[18] = background.B; u[19] = canvas ? 1 : 0;
        }
    }

    Rid UniformSet(int mode, Rid scene, Rid depth, Rid velocity = default)
    {
        var key = (mode, scene, depth, velocity, ping);
        if (sets.TryGetValue(key, out var known) && rd.UniformSetIsValid(known)) return known;
        if (sets.Count >= 32) sets.Clear();
        using var raw = new Godot.Collections.Array();
        void Add(RenderingDevice.UniformType t, int binding, Rid a, Rid b = default)
        {
            using var r = new RDUniform { UniformType = t, Binding = binding };
            if (b.IsValid) r.AddId(b);
            r.AddId(a);
            using var v = Variant.From(r);
            raw.Add(v);
        }
        Add(RenderingDevice.UniformType.Image, 0, scene);
        Add(RenderingDevice.UniformType.Image, 2, back);
        if (mode == 1)
        {
            Add(RenderingDevice.UniformType.SamplerWithTexture, 1, depth, sampler);
            Add(RenderingDevice.UniformType.UniformBuffer, 3, ubo);
            Add(RenderingDevice.UniformType.Image, 4, hist[ping ^ 1]);
            Add(RenderingDevice.UniformType.Image, 5, dist[ping ^ 1]);
            Add(RenderingDevice.UniformType.Image, 6, hist[ping]);
            Add(RenderingDevice.UniformType.Image, 7, dist[ping]);
            Add(RenderingDevice.UniformType.SamplerWithTexture, 8, velocity.IsValid ? velocity : depth, sampler);
        }
        var set = UniformSetCacheRD.GetCache(shaders[mode], 0, new Godot.Collections.Array<RDUniform>(raw));
        sets[key] = set;
        return set;
    }

    Rid sampler;

    /// <summary>The pass's own textures at <paramref name="size"/> (none at size 0): the canvas copy and the two histories.
    /// New ones at a new size set <see cref="restart"/>: the pre opaque callback, which runs first, makes them.</summary>
    void Textures(Vector2I size)
    {
        if (back.IsValid && backSize == size) return;
        sets.Clear();
        foreach (var r in new[] { back, hist[0], hist[1], dist[0], dist[1], sampler }) if (r.IsValid) rd.FreeRid(r);
        back = hist[0] = hist[1] = dist[0] = dist[1] = sampler = default;
        backSize = size;
        if (size.X < 1) return;
        restart = true;
        Rid Make(RenderingDevice.DataFormat format) => rd.TextureCreate(new RDTextureFormat
        {
            Format = format, Width = (uint)size.X, Height = (uint)size.Y,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit,
        }, new RDTextureView());
        back = Make(RenderingDevice.DataFormat.R16G16B16A16Sfloat);
        for (int i = 0; i < 2; i++)
        {
            hist[i] = Make(RenderingDevice.DataFormat.R16G16B16A16Sfloat);
            dist[i] = Make(RenderingDevice.DataFormat.R32Sfloat);
        }
        sampler = rd.SamplerCreate(new RDSamplerState());   // nearest, clamped: the shader fetches texels
    }

    void Run(int mode, Vector2I size, Rid set)
    {
        long list = rd.ComputeListBegin();
        rd.ComputeListBindComputePipeline(list, pipes[mode]);
        rd.ComputeListBindUniformSet(list, set, 0);
        rd.ComputeListDispatch(list, (uint)(size.X + 7) / 8, (uint)(size.Y + 7) / 8, 1);
        rd.ComputeListEnd();
    }

    static void Mat(float[] u, int o, Projection m)
    {
        for (int c = 0; c < 4; c++) { var col = m[c]; u[o + c * 4] = col.X; u[o + c * 4 + 1] = col.Y; u[o + c * 4 + 2] = col.Z; u[o + c * 4 + 3] = col.W; }
    }

    public override void _RenderCallback(int effectCallbackType, RenderData renderData)
    {
        using var owned = renderData;
        Render(effectCallbackType, owned);
    }

    /// <summary>Both callback points (the caller owns <paramref name="renderData"/>).</summary>
    void Render(int effectCallbackType, RenderData renderData)
    {
        bool post = effectCallbackType == (int)EffectCallbackTypeEnum.PostOpaque;
        if (post) traced = PathTracer.Read(viewport, PathTracer.Counter.Traced) == 1;
        // pre opaque the frame's answer is not known yet: the canvas is copied either way
        if (setup != 1 || post && !traced) { wasActive = false; return; }
        using var sceneBuffers = renderData.GetRenderSceneBuffers();
        if (sceneBuffers is not RenderSceneBuffersRD buffers) return;
        var size = buffers.GetInternalSize();
        if (size.X < 1 || size.Y < 1) return;
        var color = buffers.GetColorLayer(0, false);
        bool canvas;
        lock (gate)
        {
            Array.Copy(fogIn, 0, frame, 52, fogIn.Length);
            canvas = fogIn[19] > 0.5f;
            frame[76] = exposureIn;
        }
        Textures(size);
        if (effectCallbackType == (int)EffectCallbackTypeEnum.PreOpaque)
        {
            if (canvas) Run(0, size, UniformSet(0, color, default));
            return;
        }
        if (!post) return;
        using var sd = renderData.GetRenderSceneData();
        if (sd == null) return;
        var proj = sd.GetCamProjection();
        var cam = sd.GetCamTransform();
        var b = cam.Basis;
        Mat(frame, 0, proj.Inverse());
        Mat(frame, 16, new Projection(new Vector4(b.Column0.X, b.Column0.Y, b.Column0.Z, 0), new Vector4(b.Column1.X, b.Column1.Y, b.Column1.Z, 0),
            new Vector4(b.Column2.X, b.Column2.Y, b.Column2.Z, 0), new Vector4(cam.Origin.X, cam.Origin.Y, cam.Origin.Z, 1)));
        Mat(frame, 32, prevVp);
        frame[48] = prevEye.X; frame[49] = prevEye.Y; frame[50] = prevEye.Z; frame[51] = 0;
        // a new start (tracing just began, the size changed, no last frame) averages from this frame
        frame[72] = restart || !wasActive || !havePrev ? 1 : 0;
        restart = false;
        if (frame[72] > 0) System.Threading.Interlocked.Increment(ref Restarts);
        frame[73] = MaxFrames;
        frame[74] = Brightest;
        // the tracer makes the buffer (it writes it each traced frame)
        var velocity = buffers.GetVelocityTexture(false);
        frame[75] = velocity.IsValid ? MovingFrames : 0;
        float hdrMax = HdrOutput.MaxLinear;
        if (hdrMax > 1f)
            (frame[77], frame[78], frame[79], frame[80]) = PtTone.Curve(PtTone.Contrast, PtTone.White * hdrMax, hdrMax);
        else
            (frame[77], frame[78], frame[79], frame[80]) = curve;
        frame[81] = hdrMax;
        Buffer.BlockCopy(frame, 0, frameBytes, 0, frameBytes.Length);
        rd.BufferUpdate(ubo, 0, (uint)frameBytes.Length, frameBytes);
        Run(1, size, UniformSet(1, color, buffers.GetDepthLayer(0, false), velocity));
        prevVp = proj * new Projection(cam.AffineInverse());
        prevEye = cam.Origin;
        havePrev = true;
        wasActive = true;
        ping ^= 1;
        System.Threading.Interlocked.Increment(ref Encoded);
    }
}
