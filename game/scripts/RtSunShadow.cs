using System;
using System.Collections.Generic;
using Godot;
using Godot.Collections;
using Ms2.Formats.Model;

namespace Ms2Godot;

/// <summary>
/// The ray traced sun shadow (the "RT shadows" option, <see cref="Settings.RtShadows"/>, off by default) for the field's
/// static casters. The copies of <see cref="RtCasterSet"/> (FieldBuilder gives them no shadow map rows then) are bottom-level
/// structures built once at load under one top-level structure (<see cref="RtStructure"/>, shared with the ray traced
/// ambient occlusion). Each frame, after the depth prepass, <see cref="RtSunPass"/> traces one ray per pixel from the depth
/// buffer toward the sun, out to the sun's shadow distance with the map's fade, and writes the visibility (0 blocked, 1 lit)
/// into a screen-sized texture that field_lit's light() reads (global ms2_sun_vis, switched by ms2_sun_rt). The sun keeps
/// its shadow map for everything that moves (characters, props, actors, and static copies a runtime state hides or moves);
/// field_lit takes the darker of the two terms. With the option off, or on a device without ray queries, none of this is
/// made and the field draws as before.
/// </summary>
public partial class RtSunShadow : Node
{
    /// <summary>The field's shadow while one runs (main thread).</summary>
    public static RtSunShadow Current { get; private set; }

    /// <summary>The device's state, shared by every field's pass.</summary>
    internal static readonly RtDevice Device = new();

    /// <summary>The rendering device can trace rays from a compute shader (VK_KHR_ray_query) and the pass has not failed to
    /// start on it (<see cref="RtDevice"/>); the option itself is read at each field load (Field).</summary>
    public static bool DeviceHasRayQuery() => Device.Usable(AskDevice);

    static bool AskDevice() =>
        RenderingServer.GetRenderingDevice() is { } rd && rd.HasFeature(RenderingDevice.Features.RayQuery);

    public RtSunPass Pass { get; private set; }
    public Texture2Drd Visibility { get; } = new();
    readonly DirectionalLight3D sun;
    readonly float far, fadeStart;
    Rid shown;
    bool live;
    bool enabled = true;

    public RtSunShadow() { }

    /// <summary>The shadow of a built field: its static casters in <paramref name="structure"/> (RtStructure.ForField), the
    /// sun's direction and shadow distance from <paramref name="sun"/> (the field sets the distance once, before this).</summary>
    public RtSunShadow(RtStructure structure, DirectionalLight3D sun)
    {
        Name = "RtSunShadow";
        this.sun = sun;
        far = sun.DirectionalShadowMaxDistance;
        fadeStart = sun.DirectionalShadowFadeStart;
        Pass = new RtSunPass();
        Pass.Start(structure, structure.ScreenSize);
        Current = this;
    }

    public override void _Process(double delta)
    {
        if (Pass == null || !enabled) return;
        var vis = Pass.Visibility;
        if (vis.IsValid && vis != shown)
        {
            var old = shown;
            Visibility.TextureRdRid = vis;   // replaced on the render thread
            shown = vis;
            if (old.IsValid) Pass.Retire(old);   // queued after the replace
            if (!live) RenderingServer.GlobalShaderParameterSet("ms2_sun_vis", Visibility);
        }
        if (!live && shown.IsValid && Pass.Frames > 0)
        {
            live = true;
            RenderingServer.GlobalShaderParameterSet("ms2_sun_rt", 1f);
        }
        // Godot's directional shadow ends at the light's distance or the camera's far plane, the nearer
        float maxDist = Far;
        float zFar = GetViewport()?.GetCamera3D() is { } cam ? cam.Far : maxDist;
        Pass.SetSun(ToSun, Math.Min(maxDist, zFar), fadeStart);
    }

    /// <summary>Enables or pauses the traced sun shadow live when the shadow option changes.</summary>
    public void SetEnabled(bool on)
    {
        if (enabled == on) return;
        enabled = on;
        if (Pass != null) Pass.Enabled = on;
        if (!on)
        {
            live = false;
            RenderingServer.GlobalShaderParameterSet("ms2_sun_rt", 0f);
        }
    }

    /// <summary>The direction toward the sun (the light shines along its -Z).</summary>
    public Vector3 ToSun => sun != null && IsInstanceValid(sun) ? sun.GlobalBasis.Z.Normalized() : Vector3.Up;

    /// <summary>The sun's shadow distance: follows <see cref="DirectionalLight3D.DirectionalShadowMaxDistance"/> live so
    /// view-distance changes update traced sun shadows immediately.</summary>
    public float Far => sun != null && IsInstanceValid(sun) ? sun.DirectionalShadowMaxDistance : far;

    /// <summary>Stops the shadow: field_lit reads the shadow map's term alone again and the pass frees its device objects.</summary>
    public void Release()
    {
        if (Current == this) Current = null;
        RenderingServer.GlobalShaderParameterSet("ms2_sun_rt", 0f);
        live = false;
        // the global keeps the texture resource: it holds a placeholder from here (queued on the render thread before the
        // free below), so no material is left bound to the freed image
        if (shown.IsValid) Visibility.TextureRdRid = default;
        shown = default;
        Pass?.Release();
        Pass = null;
    }

    public override void _ExitTree()
    {
        if (Current == this) Release();
    }
}

/// <summary>The static part of the ray traced scene, prepared on the main thread: one vertex buffer of every caster mesh
/// (float xyz), one index buffer (indices rebased to that buffer), each mesh's ranges, the instances in Godot world space,
/// and the cutouts' records (their uvs, mesh-local indices and base maps).</summary>
public sealed class RtScene
{
    public byte[] Vertices, Indices, Cuts, CutUvs, CutIndices;
    public int VertexCount;
    public int[] MeshIndexOffset, MeshIndexCount;
    public bool[] MeshCutout;
    public int[] InstanceMesh, InstanceCut;
    public Transform3D[] InstanceTransforms;
    public Rid[] CutTextures;
    public long Triangles;
    public double PrepMs;

    public const uint NoCut = 0xFFFFFF;

    public static RtScene Build(RtCasterSet set, Transform3D world, Func<ModelMesh, Rid> baseTexture)
    {
        var s = new RtScene();
        int meshes = set.Meshes.Count;
        long verts = 0, idx = 0;
        foreach (var m in set.Meshes) { verts += m.Positions.Length / 3; idx += m.Indices.Length - m.Indices.Length % 3; }
        s.VertexCount = (int)verts;
        s.Vertices = new byte[verts * 12];
        s.Indices = new byte[idx * 4];
        s.MeshIndexOffset = new int[meshes];
        s.MeshIndexCount = new int[meshes];
        s.MeshCutout = new bool[meshes];
        var meshCut = new int[meshes];
        var cuts = new List<uint>();
        var uvs = new List<float>();
        var cutIdx = new List<uint>();
        var textures = new List<Rid>();
        var texIndex = new System.Collections.Generic.Dictionary<Rid, int>();
        int vbase = 0, ibase = 0;
        for (int mi = 0; mi < meshes; mi++)
        {
            var m = set.Meshes[mi];
            int nv = m.Positions.Length / 3, ni = m.Indices.Length - m.Indices.Length % 3;
            Buffer.BlockCopy(m.Positions, 0, s.Vertices, vbase * 12, nv * 12);
            for (int i = 0; i < ni; i++)
            {
                int v = Math.Clamp(m.Indices[i], 0, nv - 1);
                BitConverter.TryWriteBytes(s.Indices.AsSpan((ibase + i) * 4), (uint)(v + vbase));
            }
            s.MeshIndexOffset[mi] = ibase;
            s.MeshIndexCount[mi] = ni;
            meshCut[mi] = (int)NoCut;
            if (RtCasterSet.Cutout(m) && m.Uvs.Length >= nv * 2 && baseTexture(m) is { IsValid: true } tex)
            {
                if (!texIndex.TryGetValue(tex, out int ti)) { ti = textures.Count; texIndex[tex] = ti; textures.Add(tex); }
                var (above, below, equal) = m.AlphaTestClip;
                uint clip = (above ? 1u : 0) | (below ? 2u : 0) | (equal ? 4u : 0);
                meshCut[mi] = cuts.Count / 8;
                cuts.Add((uint)(uvs.Count / 2)); cuts.Add((uint)cutIdx.Count); cuts.Add((uint)ti | clip << 24); cuts.Add(BitConverter.SingleToUInt32Bits(m.AlphaTestRef));
                cuts.Add(BitConverter.SingleToUInt32Bits(m.MaterialAlpha)); cuts.Add(0); cuts.Add(0); cuts.Add(0);
                for (int i = 0; i < nv * 2; i++) uvs.Add(m.Uvs[i]);
                for (int i = 0; i < ni; i++) cutIdx.Add((uint)Math.Clamp(m.Indices[i], 0, nv - 1));
                s.MeshCutout[mi] = true;
            }
            vbase += nv;
            ibase += ni;
        }
        int n = set.Instances.Count;
        s.InstanceMesh = new int[n];
        s.InstanceCut = new int[n];
        s.InstanceTransforms = new Transform3D[n];
        for (int i = 0; i < n; i++)
        {
            var inst = set.Instances[i];
            var a = inst.Transform;
            var local = new Transform3D(new Basis(new Vector3(a.Xx, a.Yx, a.Zx), new Vector3(a.Xy, a.Yy, a.Zy), new Vector3(a.Xz, a.Yz, a.Zz)), new Vector3(a.Xt, a.Yt, a.Zt));
            s.InstanceMesh[i] = inst.Mesh;
            s.InstanceCut[i] = meshCut[inst.Mesh];
            s.InstanceTransforms[i] = world * local;
        }
        s.Triangles = set.Triangles;
        if (cuts.Count == 0) { cuts.AddRange(new uint[8]); uvs.AddRange(new float[2]); cutIdx.AddRange(new uint[3]); }
        s.Cuts = new byte[cuts.Count * 4];
        Buffer.BlockCopy(cuts.ToArray(), 0, s.Cuts, 0, s.Cuts.Length);
        s.CutUvs = new byte[uvs.Count * 4];
        Buffer.BlockCopy(uvs.ToArray(), 0, s.CutUvs, 0, s.CutUvs.Length);
        s.CutIndices = new byte[cutIdx.Count * 4];
        Buffer.BlockCopy(cutIdx.ToArray(), 0, s.CutIndices, 0, s.CutIndices.Length);
        s.CutTextures = textures.ToArray();
        return s;
    }
}

/// <summary>
/// The ray traced sun visibility pass (a compositor effect on the field camera, after the depth prepass), tracing the
/// field's <see cref="RtStructure"/>. Render thread, except <see cref="Start"/>, <see cref="SetSun"/>, <see cref="Retire"/>,
/// <see cref="Release"/> and the checks' <see cref="Probe"/> / <see cref="Pick"/> / <see cref="ReadVisibility"/>, which hand
/// their work over under a lock or queue it there.
/// </summary>
public partial class RtSunPass : CompositorEffect
{
    const string FrameBlock = @"
layout(set = 0, binding = 4, std140) uniform Frame { mat4 inv_proj; mat4 cam; vec4 to_sun; vec4 params; } f;
// to_sun.w: the shadow's fade start (a share of the distance); params: xy the view size, z the shadow distance, w the
// probe's or pick's record count
";

    const string Screen = FrameBlock + @"
layout(local_size_x = 8, local_size_y = 8, local_size_z = 1) in;
layout(set = 0, binding = 2) uniform sampler2D depth_tex;
layout(set = 0, binding = 3, r8) uniform restrict writeonly image2D vis;

vec3 view_pos(ivec2 p) {
	float d = texelFetch(depth_tex, p, 0).r;
	vec2 ndc = (vec2(p) + 0.5) / f.params.xy * 2.0 - 1.0;
	vec4 v = f.inv_proj * vec4(ndc, d, 1.0);
	return v.xyz / v.w;
}

// the neighbour on the same surface: of the two sides, the one nearer in depth
vec3 side(ivec2 p, ivec2 step, vec3 c, ivec2 size) {
	vec3 a = view_pos(clamp(p + step, ivec2(0), size - 1)) - c;
	vec3 b = c - view_pos(clamp(p - step, ivec2(0), size - 1));
	return abs(a.z) < abs(b.z) ? a : b;
}

void main() {
	ivec2 p = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = ivec2(f.params.xy);
	// the image is smaller than the view for the one frame after the view grows (field_lit reads past it as lit)
	if (any(greaterThanEqual(p, min(size, imageSize(vis))))) return;
	float d = texelFetch(depth_tex, p, 0).r;
	if (d <= 0.0) { imageStore(vis, p, vec4(1.0)); return; }   // the sky
	vec3 v = view_pos(p);
	// the sun's map ends at its shadow distance in view depth, faded in from the fade start (Godot's directional fade,
	// smoothstep on the view z); nothing past it is traced
	float depth = -v.z, far = f.params.z;
	if (depth >= far) { imageStore(vis, p, vec4(1.0)); return; }
	vec3 n = cross(side(p, ivec2(1, 0), v, size), side(p, ivec2(0, 1), v, size));
	n = dot(n, n) > 0.0 ? normalize(n) : vec3(0.0, 0.0, 1.0);
	if (dot(n, v) > 0.0) n = -n;   // toward the camera
	vec3 wp = (f.cam * vec4(v, 1.0)).xyz;
	vec3 wn = normalize(mat3(f.cam) * n);
	vec3 o = wp + wn * max(2.0, 0.003 * length(v));
	float t = blocked(o, f.to_sun.xyz, 1.0e5) ? 0.0 : 1.0;
	imageStore(vis, p, vec4(mix(t, 1.0, smoothstep(f.to_sun.w * far, far, depth))));
}
";

    const string ProbeCode = FrameBlock + @"
layout(local_size_x = 64, local_size_y = 1, local_size_z = 1) in;
// two records a ray: its origin, then its direction and reach (reach 0: toward the sun, unbounded)
layout(set = 0, binding = 9, std430) restrict readonly buffer Points { vec4 point[]; };
layout(set = 0, binding = 10, std430) restrict writeonly buffer Hits { uint hit[]; };

void main() {
	uint i = gl_GlobalInvocationID.x;
	if (i >= uint(f.params.w)) return;
	vec4 d = point[i * 2u + 1u];
	hit[i] = (d.w > 0.0 ? blocked(point[i * 2u].xyz, d.xyz, d.w) : blocked(point[i * 2u].xyz, f.to_sun.xyz, 1.0e5)) ? 1u : 0u;
}
";

    const string PickCode = FrameBlock + @"
layout(local_size_x = 64, local_size_y = 1, local_size_z = 1) in;
layout(set = 0, binding = 2) uniform sampler2D depth_tex;
// a pixel a record (xy); out: the world position of the surface drawn there (w 1), or w 0 for the sky
layout(set = 0, binding = 9, std430) restrict readonly buffer Pixels { vec4 pixel[]; };
layout(set = 0, binding = 10, std430) restrict writeonly buffer Drawn { vec4 drawn[]; };

void main() {
	uint i = gl_GlobalInvocationID.x;
	if (i >= uint(f.params.w)) return;
	ivec2 p = ivec2(pixel[i].xy);
	float d = texelFetch(depth_tex, p, 0).r;
	vec2 ndc = (vec2(p) + 0.5) / f.params.xy * 2.0 - 1.0;
	vec4 v = f.inv_proj * vec4(ndc, d, 1.0);
	drawn[i] = d <= 0.0 ? vec4(0.0) : vec4((f.cam * vec4(v.xyz / v.w, 1.0)).xyz, 1.0);
}
";

    readonly object gate = new();
    Vector3 sunDir = Vector3.Up;
    float sunFar = 4000f, sunFade = 0.8f;

    /// <summary>Main thread: the direction toward the sun, its shadow distance and fade start, for the next frames.</summary>
    public void SetSun(Vector3 toSun, float far, float fadeStart)
    {
        lock (gate)
        {
            sunDir = toSun;
            sunFar = far;
            sunFade = fadeStart;
        }
    }

    RenderingDevice rd;
    RtStructure st;
    Vector2I visSize;
    volatile int setup;   // 0 waiting, 1 ready, -1 failed
    Rid shader, pipe, probeShader, probePipe, pickShader, pickPipe, ubo, vis;
    Vector3 toSun = Vector3.Up;
    float far = 4000f, fade = 0.8f;
    Rid set, setDepth, setVis;
    readonly byte[] uboBytes = new byte[160];
    readonly float[] uboFloats = new float[40];

    // volatile: written on the render thread, read on the main thread
    volatile int frames;
    Rid visOut;
    public int Frames => frames;
    /// <summary>The visibility texture the pass writes (main thread reads it to bind ms2_sun_vis).</summary>
    public Rid Visibility { get { lock (gate) return visOut; } }

    /// <summary>The structure's load figures (<see cref="RtStructure"/>, set on the render thread once it is built).</summary>
    public double BuildGpuMs => st?.BuildGpuMs ?? 0;
    public double PrepMs => st?.PrepMs ?? 0;
    public double VramMb => st?.VramMb ?? 0;
    /// <summary>The structure build's CPU time on the render thread (the GPU time follows in <see cref="BuildGpuMs"/>).</summary>
    public double BuildCpuMs => st?.BuildCpuMs ?? 0;
    public int BlasCount => st?.BlasCount ?? 0;
    public int InstanceCount => st?.InstanceCount ?? 0;
    public long TriangleCount => st?.TriangleCount ?? 0;
    /// <summary>Per-frame GPU time sum (ms) and frame count of the visibility pass.</summary>
    public double PassGpuMs;
    public int PassFrames;
    // the GPU times are taken over the first frames alone: the device reports a frame's timestamps a few frames later
    const int TimedFrames = 240, ReadLag = 8;
    int readsLeft = TimedFrames + ReadLag;
    ulong readFrame = ulong.MaxValue;

    public RtSunPass()
    {
        EffectCallbackType = EffectCallbackTypeEnum.PreOpaque;
        AccessResolvedDepth = true;   // with multisampling the pass reads the resolved depth
    }

    /// <summary>Main thread: the pass traces <paramref name="s"/>, which it holds until <see cref="Release"/>; the structures
    /// are built on the render thread in the first callback that needs them.</summary>
    public void Start(RtStructure s, Vector2I size)
    {
        st = s;
        s.Acquire();
        visSize = size;
    }

    void Init()
    {
        if (setup != 0 || st == null) return;
        if (!st.Ready()) { if (st.Failed) setup = -1; return; }
        rd = st.Device;
        if (!st.Compile(Screen, out shader, out pipe)) { Fail("shader"); return; }
        ubo = rd.UniformBufferCreate((uint)uboBytes.Length, uboBytes);
        NewVis(visSize);
        setup = 1;
    }

    void Fail(string why)
    {
        setup = -1;
        // later fields build the full shadow map rows; this one keeps the map's moving casters only
        RtStructure.PassFailed("rt shadow: " + why);
    }

    void NewVis(Vector2I size)
    {
        var t = rd.TextureCreate(new RDTextureFormat
        {
            Format = RenderingDevice.DataFormat.R8Unorm, Width = (uint)size.X, Height = (uint)size.Y,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanCopyFromBit,
        }, new RDTextureView());
        visSize = size;
        vis = t;
        lock (gate) visOut = t;
    }

    /// <summary>Main thread: frees a visibility texture the field shaders no longer read (queued after its replacement).</summary>
    public void Retire(Rid old) => RenderingServer.CallOnRenderThread(Callable.From(() => { if (rd != null && old.IsValid && old != vis) rd.FreeRid(old); }));

    /// <summary>Last frame's timestamps (the device reports a frame's once it has finished).</summary>
    void ReadTimes()
    {
        ulong at = rd.GetCapturedTimestampsFrame();
        if (at == readFrame) return;   // another view's callback in the same frame
        readFrame = at;
        uint count = rd.GetCapturedTimestampsCount();
        ulong passStart = 0;
        for (uint i = 0; i < count; i++)
        {
            string name = rd.GetCapturedTimestampName(i);
            ulong t = rd.GetCapturedTimestampGpuTime(i);
            switch (name)
            {
                case "rt shadow pass start": passStart = t; break;
                case "rt shadow pass end": if (passStart > 0) { PassGpuMs += (t - passStart) / 1e6; PassFrames++; } break;
                default: st.Timestamp(name, t); break;
            }
        }
    }

    public override void _RenderCallback(int effectCallbackType, RenderData renderData)
    {
        using var data = renderData;
        if (effectCallbackType != (int)EffectCallbackTypeEnum.PreOpaque) return;
        if (setup == 0) { Init(); return; }
        if (setup != 1) return;
        using var sceneBuffers = renderData.GetRenderSceneBuffers();
        if (sceneBuffers is not RenderSceneBuffersRD buffers) return;
        var size = buffers.GetInternalSize();
        if (size.X < 1 || size.Y < 1) return;
        if (readsLeft > 0) { readsLeft--; ReadTimes(); }
        // this frame's target: the texture field_lit reads now
        var target = vis;
        if (size.X > visSize.X || size.Y > visSize.Y)
        {
            // a bigger view: a new texture the main thread binds for the next frame (the old one is freed once it no longer
            // reads it); this frame still traces into the bound one, as far as it reaches (field_lit reads past it as lit)
            NewVis(new Vector2I(Math.Max(size.X, visSize.X), Math.Max(size.Y, visSize.Y)));
        }
        lock (gate)
        {
            toSun = sunDir;
            far = sunFar;
            fade = sunFade;
        }
        using var sd = renderData.GetRenderSceneData();
        if (sd == null) return;
        var invProj = sd.GetCamProjection().Inverse();
        var cam = sd.GetCamTransform();
        var u = uboFloats;
        for (int c = 0; c < 4; c++)
        {
            var col = invProj[c];
            u[c * 4] = col.X; u[c * 4 + 1] = col.Y; u[c * 4 + 2] = col.Z; u[c * 4 + 3] = col.W;
        }
        Col(u, 16, cam.Basis.Column0, 0); Col(u, 20, cam.Basis.Column1, 0); Col(u, 24, cam.Basis.Column2, 0); Col(u, 28, cam.Origin, 1);
        Col(u, 32, toSun.Normalized(), Math.Clamp(fade, 0f, 0.999f));   // Godot's directional fade takes at most 0.999
        u[36] = size.X; u[37] = size.Y; u[38] = Math.Max(far, 1f); u[39] = 0;
        Buffer.BlockCopy(u, 0, uboBytes, 0, uboBytes.Length);
        rd.BufferUpdate(ubo, 0, (uint)uboBytes.Length, uboBytes);
        var depth = buffers.GetDepthLayer(0, false);
        if (!set.IsValid || !rd.UniformSetIsValid(set) || depth != setDepth || target != setVis)
        {
            set = Uniforms(shader, depth, target, default, default);
            setDepth = depth;
            setVis = target;
        }
        bool timed = frames < TimedFrames;
        if (timed) rd.CaptureTimestamp("rt shadow pass start");
        long list = rd.ComputeListBegin();
        rd.ComputeListBindComputePipeline(list, pipe);
        rd.ComputeListBindUniformSet(list, set, 0);
        rd.ComputeListDispatch(list, (uint)(size.X + 7) / 8, (uint)(size.Y + 7) / 8, 1);
        rd.ComputeListEnd();
        if (timed) rd.CaptureTimestamp("rt shadow pass end");
        frames++;
        if (pickPixels != null) RunPick(depth);
    }

    Vector2I[] pickPixels;
    Action<Vector3?[]> pickDone;

    /// <summary>Check helper (main thread): the world position of the surface the next frame draws at each pixel (from its
    /// depth buffer), null where it draws the sky, answered on the main thread by <paramref name="done"/>.</summary>
    public void Pick(Vector2I[] pixels, Action<Vector3?[]> done) => RenderingServer.CallOnRenderThread(Callable.From(() =>
    {
        if (setup != 1 || pixels.Length == 0) { Callable.From(() => done(null)).CallDeferred(); return; }
        pickPixels = pixels;
        pickDone = done;
    }));

    void RunPick(Rid depth)
    {
        var pixels = pickPixels;
        var done = pickDone;
        pickPixels = null;
        pickDone = null;
        if (!pickPipe.IsValid && !st.Compile(PickCode, out pickShader, out pickPipe)) { Callable.From(() => done(null)).CallDeferred(); return; }
        var pf = new float[pixels.Length * 4];
        for (int i = 0; i < pixels.Length; i++) { pf[i * 4] = pixels[i].X; pf[i * 4 + 1] = pixels[i].Y; }
        var pb = new byte[pf.Length * 4];
        Buffer.BlockCopy(pf, 0, pb, 0, pb.Length);
        var pbuf = rd.StorageBufferCreate((uint)pb.Length, pb);
        var obuf = rd.StorageBufferCreate((uint)pb.Length, new byte[pb.Length]);
        uboFloats[39] = pixels.Length;
        Buffer.BlockCopy(uboFloats, 0, uboBytes, 0, uboBytes.Length);
        rd.BufferUpdate(ubo, 0, (uint)uboBytes.Length, uboBytes);
        var s = Uniforms(pickShader, depth, default, pbuf, obuf);
        long list = rd.ComputeListBegin();
        rd.ComputeListBindComputePipeline(list, pickPipe);
        rd.ComputeListBindUniformSet(list, s, 0);
        rd.ComputeListDispatch(list, (uint)(pixels.Length + 63) / 64, 1, 1);
        rd.ComputeListEnd();
        var raw = rd.BufferGetData(obuf, 0, (uint)pb.Length);
        rd.FreeRid(pbuf);
        rd.FreeRid(obuf);
        var outF = new float[pf.Length];
        Buffer.BlockCopy(raw, 0, outF, 0, raw.Length);
        var at = new Vector3?[pixels.Length];
        for (int i = 0; i < at.Length; i++)
            if (outF[i * 4 + 3] > 0.5f) at[i] = new Vector3(outF[i * 4], outF[i * 4 + 1], outF[i * 4 + 2]);
        Callable.From(() => done(at)).CallDeferred();
    }

    static void Col(float[] u, int at, Vector3 v, float w) { u[at] = v.X; u[at + 1] = v.Y; u[at + 2] = v.Z; u[at + 3] = w; }

    /// <summary>The uniform set of the screen pass (depth and vis) or the probe (points and hits).</summary>
    Rid Uniforms(Rid sh, Rid depth, Rid visTex, Rid points, Rid hits)
    {
        var list = new Array<RDUniform>();   // perf-ok: on a new view size, a probe or a pick, not per frame
        st.AddTrace(list);
        if (depth.IsValid) RtStructure.Add(list, RenderingDevice.UniformType.SamplerWithTexture, 2, st.Sampler, depth);
        if (visTex.IsValid) RtStructure.Add(list, RenderingDevice.UniformType.Image, 3, visTex);
        RtStructure.Add(list, RenderingDevice.UniformType.UniformBuffer, 4, ubo);
        if (points.IsValid) RtStructure.Add(list, RenderingDevice.UniformType.StorageBuffer, 9, points);
        if (hits.IsValid) RtStructure.Add(list, RenderingDevice.UniformType.StorageBuffer, 10, hits);
        var s = rd.UniformSetCreate(list, sh, 0);
        foreach (var r in list) r.Dispose();
        return s;
    }

    /// <summary>Check helper (main thread): whether a ray from each world point is blocked by the same structures, answered
    /// on the main thread by <paramref name="done"/> (true = blocked). Point i's ray runs along <paramref name="dirs"/>[i] for
    /// <paramref name="reach"/>[i] units, or toward the sun without end where the reach is 0 (or the arrays are null).</summary>
    public void Probe(Vector3[] points, Vector3[] dirs, float[] reach, Action<bool[]> done) => RenderingServer.CallOnRenderThread(Callable.From(() =>
    {
        if (setup != 1 || points.Length == 0) { Callable.From(() => done(null)).CallDeferred(); return; }
        if (!probePipe.IsValid && !st.Compile(ProbeCode, out probeShader, out probePipe)) { Callable.From(() => done(null)).CallDeferred(); return; }
        var pb = new byte[points.Length * 32];
        var pf = new float[points.Length * 8];
        for (int i = 0; i < points.Length; i++)
        {
            Col(pf, i * 8, points[i], 0);
            if (dirs != null && reach != null && reach[i] > 0) Col(pf, i * 8 + 4, dirs[i].Normalized(), reach[i]);
        }
        Buffer.BlockCopy(pf, 0, pb, 0, pb.Length);
        var pbuf = rd.StorageBufferCreate((uint)pb.Length, pb);
        var hbuf = rd.StorageBufferCreate((uint)(points.Length * 4), new byte[points.Length * 4]);
        // the frame block with the point count; the screen pass writes it again next frame
        uboFloats[39] = points.Length;
        Col(uboFloats, 32, toSun.Normalized(), Math.Clamp(fade, 0f, 0.999f));
        Buffer.BlockCopy(uboFloats, 0, uboBytes, 0, uboBytes.Length);
        rd.BufferUpdate(ubo, 0, (uint)uboBytes.Length, uboBytes);
        var s = Uniforms(probeShader, default, default, pbuf, hbuf);
        long list = rd.ComputeListBegin();
        rd.ComputeListBindComputePipeline(list, probePipe);
        rd.ComputeListBindUniformSet(list, s, 0);
        rd.ComputeListDispatch(list, (uint)(points.Length + 63) / 64, 1, 1);
        rd.ComputeListEnd();
        var raw = rd.BufferGetData(hbuf, 0, (uint)(points.Length * 4));
        rd.FreeRid(pbuf);
        rd.FreeRid(hbuf);
        var hit = new bool[points.Length];
        for (int i = 0; i < hit.Length; i++) hit[i] = BitConverter.ToUInt32(raw, i * 4) != 0;
        Callable.From(() => done(hit)).CallDeferred();
    }));

    /// <summary>Check helper (main thread): the visibility texture's pixels (row length = its width) and its size.</summary>
    public void ReadVisibility(Action<byte[], Vector2I> done) => RenderingServer.CallOnRenderThread(Callable.From(() =>
    {
        if (setup != 1) { Callable.From(() => done(null, default)).CallDeferred(); return; }
        var px = rd.TextureGetData(vis, 0);
        var size = visSize;
        Callable.From(() => done(px, size)).CallDeferred();
    }));

    /// <summary>Main thread: frees the device objects on the render thread after the frames already queued.</summary>
    public void Release() => RenderingServer.CallOnRenderThread(Callable.From(FreeRids));

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) FreeRids();
    }

    void FreeRids()
    {
        setup = -1;
        var s = st;
        st = null;
        if (rd != null)
        {
            void Free(ref Rid r) { if (r.IsValid) rd.FreeRid(r); r = default; }
            Free(ref ubo); Free(ref vis);
            Free(ref pickShader); Free(ref probeShader); Free(ref shader);   // frees the pipelines too
            pickPipe = probePipe = pipe = set = default;
            rd = null;
        }
        s?.Drop();   // the structure goes with the last pass that holds it
    }
}
