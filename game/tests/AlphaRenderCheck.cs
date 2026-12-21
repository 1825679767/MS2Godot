using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Render check (res://tests/alpha_render.tscn, no game data; needs a GPU, not headless): the opacity a character mesh and
/// the glow pass test and blend, read back as pixels. Each case builds synthetic quads through ModelBuilder.Build (the
/// character path, with its glow twin and its Attached step) or GlowMaterial (the field glow), draws them in a SubViewport
/// of its own over black, and compares the centre pixel with the value the client's opacity gives:
/// the NiAlphaController alpha, the vertex alpha (EMISSIVE + LIGHTING_E, AMB_DIFF + E_A_D), the test on the opacity, ONE / ONE
/// unweighted, the z write of a blended mesh, DRAW_BOTH, the blink's node alpha (NodeFade), MS2AlphaBoostMaterial's saturated output, the glow pass's opacity, the closest-point alpha sort, an
/// effect mesh's unsaturated colour (EffectInstance), and an effect map's filter mode (mip levels or the top level) and an effect mesh's dark and decal maps. Each view converts through Ms2Bloom.GammaOut(), as the game's views without
/// bloom do.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class AlphaRenderCheck : Node
{
    const int Size = 32;
    readonly List<(string Name, SubViewport Vp, Func<Color, string> Check)> cases = new();
    readonly List<string> fails = new();
    ModelBuilder mb;
    ImageTexture white;

    /// <summary>A quad of half size <paramref name="h"/> at file z <paramref name="z"/>, facing +z (file winding CCW from +z),
    /// or facing away with <paramref name="back"/>.</summary>
    static ModelMesh Quad(string name, float z, float h = 1f, bool back = false, float vertexAlpha = -1f, float[] extra = null)
    {
        var pos = new List<float> { -h, -h, z, h, -h, z, h, h, z, -h, h, z };
        var idx = new List<int> { 0, 1, 2, 0, 2, 3 };
        if (back) idx = new List<int> { 0, 2, 1, 0, 3, 2 };
        if (extra != null)
        {
            // a far tiny triangle off screen: moves the mesh's AABB centre (Godot's own sort key) without drawing anything seen
            int b = pos.Count / 3;
            pos.AddRange(extra);
            idx.AddRange(new[] { b, b + 1, b + 2 });
        }
        int nv = pos.Count / 3;
        var nrm = new float[nv * 3];
        for (int i = 0; i < nv; i++) nrm[i * 3 + 2] = back ? -1 : 1;
        var m = new ModelMesh
        {
            Name = name, FileName = name, Positions = pos.ToArray(), Normals = nrm, Indices = idx.ToArray(),
            Ambient = new float[] { 0, 0, 0 }, Diffuse = new float[] { 0, 0, 0 }, Emissive = new float[] { 1, 1, 1 },
        };
        if (vertexAlpha >= 0)
        {
            m.Colors = new float[nv * 4];
            for (int i = 0; i < nv; i++) { m.Colors[i * 4] = m.Colors[i * 4 + 1] = m.Colors[i * 4 + 2] = 1; m.Colors[i * 4 + 3] = vertexAlpha; }
        }
        return m;
    }

    static ModelMesh Emit(ModelMesh m, float r, float g, float b) { m.Emissive = new[] { r, g, b }; return m; }

    /// <summary>The quad cut to its file -x half (x from -h to 0): an edge down the middle of the view.</summary>
    static ModelMesh LeftHalf(ModelMesh m) { m.Positions[3] = m.Positions[6] = 0; return m; }

    /// <summary>The quad cut to its file +x half (x from 0 to h).</summary>
    static ModelMesh RightHalf(ModelMesh m) { m.Positions[0] = m.Positions[9] = 0; return m; }

    /// <summary>The mesh with a second copy of its triangles <paramref name="dz"/> nearer: two layers over the same pixels, as
    /// the front and back faces of a two-sided haze box.</summary>
    static ModelMesh Layered(ModelMesh m, float dz)
    {
        int nv = m.Positions.Length / 3;
        var pos = new float[nv * 6];
        m.Positions.CopyTo(pos, 0);
        m.Positions.CopyTo(pos, nv * 3);
        for (int i = nv; i < nv * 2; i++) pos[i * 3 + 2] += dz;
        var nrm = new float[nv * 6];
        m.Normals.CopyTo(nrm, 0);
        m.Normals.CopyTo(nrm, nv * 3);
        var idx = new int[m.Indices.Length * 2];
        m.Indices.CopyTo(idx, 0);
        for (int i = 0; i < m.Indices.Length; i++) idx[m.Indices.Length + i] = m.Indices[i] + nv;
        m.Positions = pos; m.Normals = nrm; m.Indices = idx;
        return m;
    }

    /// <summary>A shimmer mesh (ModelMesh.Shimmer): blended 0xED at material alpha <paramref name="alpha"/>, diffuse and emissive
    /// <paramref name="c"/> (the field's shimmer colour is the diffuse times the base map, the effect's the emissive tint).</summary>
    static ModelMesh Haze(ModelMesh m, float c, float alpha)
    {
        m.Shimmer = true; m.AlphaFlags = 0xED; m.MaterialAlpha = alpha;
        m.Diffuse = new[] { c, c, c }; m.Emissive = new[] { c, c, c };
        return m;
    }

    /// <summary>The quad with uvs 0..1 and mips.dds as its base map through <paramref name="filter"/> and
    /// <paramref name="clamp"/> (TexMap).</summary>
    static ModelMesh Mapped(ModelMesh m, int filter, int clamp)
    {
        m.Uvs = new float[] { 0, 0, 1, 0, 1, 1, 0, 1 };
        m.Textures["base"] = "mips.dds";
        m.Maps["base"] = new TexMap { File = "mips.dds", Filter = filter, Clamp = clamp };
        return m;
    }

    /// <summary>The particle system's texture mips.dds, its particle size 2 (a few pixels: several mip levels down).</summary>
    static void SmallMapped(ParticleSystemDef d) { d.Texture = "mips.dds"; d.Emitters[0].Size = 2; }

    /// <summary>A 4 x 4 texture of one colour.</summary>
    static ImageTexture Solid(Color c)
    {
        var img = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
        img.Fill(c);
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>A 256 x 256 texture with its mip levels: the top level white, every other level 0.5 grey, all opaque.</summary>
    static ImageTexture MipTexture()
    {
        int n = 0;
        for (int w = 256; w >= 1; w >>= 1) n += w * w * 4;
        var data = new byte[n];
        for (int i = 0; i < n; i += 4) data[i] = data[i + 1] = data[i + 2] = i < 256 * 256 * 4 ? (byte)255 : (byte)128;
        for (int i = 3; i < n; i += 4) data[i] = 255;
        return ImageTexture.CreateFromImage(Image.CreateFromData(256, 256, true, Image.Format.Rgba8, data));
    }

    /// <summary>The size of a shimmer view: the composite's offset of 0.01 of the view is 2.56 pixels here, so the scene it reads
    /// (point sampled, as the client's BasePointClampSampler) lies whole pixels away from the centre.</summary>
    const int ShimmerSize = 256;
    /// <summary>While set, <see cref="View"/> builds a shimmer view: <see cref="ShimmerSize"/> pixels, the shimmer drawn
    /// (true) or the shimmer option off (false).</summary>
    bool? shimmerView;
    bool shimmerOccluded;   // the views made now run the fastshimmer mode 0 (ShimmerPass.Occlude)
    Viewport.Msaa viewMsaa = Viewport.Msaa.Disabled;   // the views made now multisample (the antialiasing option's 3D msaa)
    readonly List<SubViewport> shimmerViews = new();

    SubViewport View(uint mask)
    {
        int size = shimmerView == null ? Size : ShimmerSize;
        var vp = new SubViewport { Size = new Vector2I(size, size), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = viewMsaa };
        vp.AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black } });
        AddChild(vp);
        var cam = new Camera3D { Name = "Cam", CullMask = mask, Current = true, Fov = 40, Compositor = Ms2Bloom.GammaOut() };   // the game's gamma conversion for views without bloom
        vp.AddChild(cam);
        if (shimmerView is bool on)
        {
            // as the field: the shimmer viewport draws the hazes, the bloom's final pass bends the frame with it (bloom
            // scale 0: the scene alone); the option off, the viewport is never drawn
            shimmerViews.Add(vp);
            var pass = ShimmerPass.Attach(vp, cam);
            pass.Occlude = shimmerOccluded;
            pass.Enabled = on;
            cam.Compositor = new Compositor { CompositorEffects = new Godot.Collections.Array<CompositorEffect> { new Ms2Bloom { BloomScale = 0, Shimmer = pass } } };
        }
        return vp;
    }

    /// <summary>Builds the meshes as one model (ModelBuilder.Build) in a new viewport; the camera sits at file (0,0,10)
    /// looking down file -z.</summary>
    Node3D Model(string name, uint mask, Func<Color, string> check, params ModelMesh[] meshes)
    {
        var md = new ModelData { RootLocal = Xform.Identity };
        md.Meshes.AddRange(meshes);
        var vp = View(mask);
        var root = mb.Build(md, name);
        vp.AddChild(root);
        var model = root.GetNode<Node3D>("Model");
        vp.GetNode<Camera3D>("Cam").GlobalTransform = model.GlobalTransform * new Transform3D(Basis.Identity, new Vector3(0, 0, 10));
        cases.Add((name, vp, check));
        return root;
    }

    /// <summary>The meshes as field statics (BuildMesh with the instance colour: field_lit), one MultiMesh instance each
    /// with no MaterialColor (FieldBuilder.InstanceColor: alpha 0, the material's own ambient and diffuse), in a new
    /// viewport; the camera sits at (0,0,10) looking down -z.</summary>
    void Field(string name, Func<Color, string> check, params ModelMesh[] meshes) => Field(name, 1u, check, meshes);

    void Field(string name, uint mask, Func<Color, string> check, params ModelMesh[] meshes)
    {
        var vp = View(mask);
        foreach (var m in meshes)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mb.BuildMesh(m, skin: false, instanceColor: true), InstanceCount = 1 };
            mm.SetInstanceTransform(0, Transform3D.Identity);
            mm.SetInstanceColor(0, new Color(0, 0, 0, 0));
            var mi = new MultiMeshInstance3D { Multimesh = mm };
            vp.AddChild(mi);
            if (m.Shimmer)
            {
                mi.Layers = Ms2Godot.Field.ShimmerLayer;   // as FieldBuilder's shimmer draws
                ShimmerPass.Watch(mi, mm.GetAabb());
            }
        }
        vp.GetNode<Camera3D>("Cam").Position = new Vector3(0, 0, 10);
        cases.Add((name, vp, check));
    }

    /// <summary>One mesh played by the effect runtime (EffectInstance), blended (<paramref name="alphaFlags"/>, 0xED) at the
    /// material alpha, in a new viewport drawing the layers <paramref name="mask"/>; the camera sits at file (0,0,10) looking
    /// down file -z.</summary>
    void Effect(string name, Func<Color, string> check, ModelMesh m, float alpha, uint mask = 1u, int alphaFlags = 0xED, bool detailOpacity = false, ModelMesh background = null, Action<EffectMesh> setup = null)
    {
        m.AlphaFlags = alphaFlags; m.MaterialAlpha = alpha;
        var sc = new EffectScene { Duration = 10 };
        sc.Nodes.Add(new EffectNode { Name = "n" });
        if (detailOpacity) m.Material = "MS2StandardMaterial";   // the material whose detail alpha is the opacity (EffectMesh.DetailOpacity)
        var em = new EffectMesh { Mesh = m, Node = 0 };
        setup?.Invoke(em);
        sc.Meshes.Add(em);
        var vp = View(mask);
        var fx = new EffectInstance(sc, mb, 10, 1) { Name = name };
        vp.AddChild(fx);
        fx.FileSpace = Transform3D.Identity;
        var at = fx.GetChild<Node3D>(0).GlobalTransform;
        vp.GetNode<Camera3D>("Cam").GlobalTransform = at * new Transform3D(Basis.Identity, new Vector3(0, 0, 10));
        if (background != null)
        {
            // an opaque field static in the effect node's frame, behind the effect mesh
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mb.BuildMesh(background, skin: false, instanceColor: true), InstanceCount = 1 };
            mm.SetInstanceTransform(0, at);
            mm.SetInstanceColor(0, new Color(0, 0, 0, 0));
            vp.AddChild(new MultiMeshInstance3D { Multimesh = mm });
        }
        cases.Add((name, vp, check));
    }

    /// <summary>Several meshes played by one effect (each with its own blend, opacity and depth flags already set), in a new
    /// viewport on layer 1; the camera as in <see cref="Effect"/>.</summary>
    void EffectStack(string name, Func<Color, string> check, params ModelMesh[] meshes) => EffectStack(name, check, true, meshes);

    void EffectStack(string name, Func<Color, string> check, bool saturate, params ModelMesh[] meshes)
    {
        var sc = new EffectScene { Duration = 10 };
        sc.Nodes.Add(new EffectNode { Name = "n" });
        foreach (var m in meshes) sc.Meshes.Add(new EffectMesh { Mesh = m, Node = 0 });
        var vp = View(1u);
        if (!saturate) RendererSettings.SetSaturateEachBlend(vp.GetViewportRid(), false);
        var fx = new EffectInstance(sc, mb, 10, 1) { Name = name };
        vp.AddChild(fx);
        fx.FileSpace = Transform3D.Identity;
        vp.GetNode<Camera3D>("Cam").GlobalTransform = fx.GetChild<Node3D>(0).GlobalTransform * new Transform3D(Basis.Identity, new Vector3(0, 0, 10));
        cases.Add((name, vp, check));
    }

    /// <summary>One still particle at the effect's origin, shaded by <paramref name="m"/> as the system's material (blended
    /// 0xED at the material alpha), in a new viewport; the camera as in <see cref="Effect"/>.</summary>
    void Particle(string name, Func<Color, string> check, ModelMesh m, float alpha, uint mask = 1u, Action<ParticleSystemDef> setup = null, bool mirrored = false)
    {
        m.AlphaFlags = 0xED; m.MaterialAlpha = alpha;
        var sc = new EffectScene { Duration = 10 };
        sc.Nodes.Add(new EffectNode { Name = "n" });
        var sys = new ParticleSystemDef { Node = 0, Name = "p", AlphaFlags = 0xED, MaxParticles = 1, Material = new EffectMesh { Mesh = m, Node = 0 } };
        sys.Emitters.Add(new EmitterDef { Kind = EmitterKind.Box, Name = "e", Node = 0, Size = 20, Lifespan = 100, Rate = _ => 100, RateCtl = new TimeCtl() });
        setup?.Invoke(sys);
        sc.Systems.Add(sys);
        var vp = View(mask);
        var fx = new EffectInstance(sc, mb, 10, 1) { Name = name };
        // a mirrored placement (an x-mirrored basis) is set before the effect enters the tree, as callers do
        if (mirrored) fx.Transform = new Transform3D(new Basis(new Vector3(-1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1)), Vector3.Zero);
        fx.FileSpace = Transform3D.Identity;
        vp.AddChild(fx);
        // the camera at file (0,0,10) looking at the origin, file +y up, with an unmirrored basis of its own
        var z = fx.GetChild<Node3D>(0).GlobalTransform;
        vp.GetNode<Camera3D>("Cam").LookAtFromPosition(z * new Vector3(0, 0, 10), z * Vector3.Zero, z.Basis * Vector3.Up);
        cases.Add((name, vp, check));
    }

    /// <summary>The system's quads as NiPSAlignedQuadGenerator draws them with a fixed normal and up (LOCAL_FIXED, file
    /// space): normal (0,0,<paramref name="nz"/>), up (0,1,0).</summary>
    static Action<ParticleSystemDef> FixedNormal(float nz) => d =>
    {
        d.Aligned = true; d.NormalMethod = AlignedQuad.LocalFixed; d.UpMethod = AlignedQuad.LocalFixed;
        d.NormalDirection = new Vec3(0, 0, nz); d.UpDirection = new Vec3(0, 1, 0);
        d.ScaleLimitU = d.ScaleLimitV = 10000; d.ScaleRestU = d.ScaleRestV = 1;
    };

    // the read-back value in the space the blend runs in (calibrated: an opaque emissive 0.5 quad)
    bool srgbReadback;
    float Lin(float v) => srgbReadback ? (v <= 0.04045f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f)) : v;
    Vector3 L(Color c) => new(Lin(c.R), Lin(c.G), Lin(c.B));

    static string Near(Vector3 got, Vector3 want, string what) =>
        (got - want).Abs() is var d && Mathf.Max(d.X, Mathf.Max(d.Y, d.Z)) <= 0.04f ? null : $"{what}: got {got}, want {want}";

    Func<Color, string> Grey(float want, string what) => c => Near(L(c), new Vector3(want, want, want), what);
    Func<Color, string> Rgb(float r, float g, float b, string what) => c => Near(L(c), new Vector3(r, g, b), what);

    public override async void _Ready()
    {
        mb = new ModelBuilder(null, null);
        var img = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
        img.Fill(Colors.White);
        white = ImageTexture.CreateFromImage(img);
        // ModelBuilder reads textures from the packs; the glow cases preload theirs into its cache (no game data here)
        var cache = (Dictionary<string, Texture2D>)typeof(ModelBuilder).GetField("textures", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(mb);
        cache["glow.dds"] = white;
        var halfImg = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
        halfImg.Fill(new Color(1, 1, 1, 128 / 255f));
        cache["half.dds"] = ImageTexture.CreateFromImage(halfImg);
        GlowPass.Wanted = true;
        RenderingServer.GlobalShaderParameterSet("ms2_hfog", Vector3.Zero);

        const uint main = 1u, glow = GlowPass.Bit;

        // calibration: opaque emissive 0.5 and 1 (the readback's space), and the opaque glow
        Model("calib_half", main, null, Emit(Quad("q", 0), 0.5f, 0.5f, 0.5f));
        Model("calib_full", main, Grey(1, "opaque emissive 1"), Quad("q", 0));

        // BLOCKER 2: the NiAlphaController drives the opacity (constant 0.5 here) over a material alpha of 0
        var anim = Quad("q", 0);
        anim.AlphaFlags = 0xED; anim.MaterialAlpha = 0;
        anim.AlphaAnim = new AlphaAnim { Start = 0, Stop = 1, KeyType = 1, Times = new[] { 0f, 1f }, Values = new[] { 0.5f, 0.5f } };
        Model("anim_alpha", main, Grey(0.5f, "alpha controller 0.5 over material alpha 0"), anim);

        // BLOCKER 3: EMISSIVE + LIGHTING_E (vcf 16), additive SRCALPHA / ONE (0x100D): the vertex alpha 0.25 is the opacity
        var emi = Quad("q", 0, vertexAlpha: 0.25f);
        emi.AlphaFlags = 0x100D; emi.VertexColorFlags = 0x10;
        Model("vc_emissive_e", main, Grey(0.25f, "EMISSIVE + LIGHTING_E vertex alpha 0.25, additive"), emi);

        // BLOCKER 3: AMB_DIFF + E_A_D (vcf 40), SRCALPHA / INVSRCALPHA: the vertex alpha 0.25 is the opacity
        var ad = Quad("q", 0, vertexAlpha: 0.25f);
        ad.AlphaFlags = 0xED; ad.VertexColorFlags = 0x28;
        // a type 1 name keeps it on the character light, which saturates its output before the blend as the client's
        // 8-bit scene target does, so the lit colour over 1 blends as 1; a mesh with no name draws with
        // NiStandardMaterial (ModelData.LightForm), unsaturated, so its lit vertex colour sums above 1
        ad.Material = "MS2CharacterMaterial";
        Model("vc_ambdiff_ead", main, Grey(0.25f, "AMB_DIFF + E_A_D vertex alpha 0.25"), ad);

        // MINOR 2: the test runs on the opacity: material alpha 0.4 is not GREATER than 128/255, so the pixel is clipped
        var cut = Quad("q", 0);
        cut.AlphaFlags = 0x200 | 4 << 10; cut.AlphaThreshold = 128; cut.MaterialAlpha = 0.4f;
        Model("test_opacity", main, Grey(0, "GREATER 128 on material alpha 0.4 clips"), cut);

        // BLOCKER 6: ONE / ONE adds the colour unweighted (emissive 0.5 at material alpha 0.3 adds 0.5, not 0.15)
        var one = Emit(Quad("q", 0), 0.5f, 0.5f, 0.5f);
        one.AlphaFlags = 1; one.ZFlags = 1; one.MaterialAlpha = 0.3f;
        Model("one_one", main, Grey(0.5f, "ONE / ONE emissive 0.5 at alpha 0.3"), one);

        // BLOCKER 4: a blended mesh with the z write bit writes depth. The near half-alpha white quad draws first (its AABB
        // centre is far behind, and no model bound keeps it out of the alpha sort); the far red quad behind it then fails the
        // depth test: half white over black, no red
        var near = Quad("near", 5, extra: new float[] { 30, 30, -45, 30.1f, 30, -45, 30, 30.1f, -45 });
        near.AlphaFlags = 0xED; near.MaterialAlpha = 0.5f;
        var far = Emit(Quad("far", 0), 1, 0, 0);
        far.AlphaFlags = 0xED; far.ZFlags = 1;
        Model("zwrite", main, Rgb(0.5f, 0.5f, 0.5f, "blended z write occludes the later far quad"), near, far);

        // MINOR 1: DRAW_BOTH (draw mode 3) draws a blended mesh's back faces
        var both = Quad("q", 0, back: true);
        both.AlphaFlags = 0xED; both.DrawMode = 3;
        Model("draw_both", main, Grey(1, "DRAW_BOTH back face drawn"), both);

        // the invincible blink (NodeFade, SetNodeAlpha alphaanimation.cpp:478-545): an opaque white quad at factor 0.5 blends
        // half over black; 1 forced restores it opaque; the alpha test is left as it is, so GREATER 128 at 0.4 clips
        NodeFade.Set(Model("blink_half", main, Grey(0.5f, "opaque mesh at node alpha 0.5"), Quad("q", 0)), 0.5f, false);
        var restored = Model("blink_restored", main, Grey(1, "node alpha restored to 1"), Quad("q", 0));
        NodeFade.Set(restored, 0.5f, false);
        NodeFade.Set(restored, 1f, true);
        var fcut = Quad("q", 0);
        fcut.AlphaFlags = 0x200 | 4 << 10; fcut.AlphaThreshold = 128;
        NodeFade.Set(Model("blink_test", main, Grey(0, "GREATER 128 on node alpha 0.4 clips"), fcut), 0.4f, false);

        // BLOCKER 1: the glow pass tests the colour pass's opacity: climbpc's 0x12ED (GREATER 0) at material alpha 0 is clipped
        var gcut = Quad("q", 0);
        gcut.AlphaFlags = 0x12ED; gcut.MaterialAlpha = 0; gcut.Textures["glow"] = "glow.dds";
        Model("glow_test", glow, Grey(0, "glow of a mesh clipped by its opacity"), gcut);

        // BLOCKER 1: and blends with it (SRCALPHA / INVSRCALPHA, material alpha 0.5)
        var gblend = Quad("q", 0);
        gblend.AlphaFlags = 0xED; gblend.MaterialAlpha = 0.5f; gblend.Textures["glow"] = "glow.dds";
        Model("glow_blend", glow, Grey(0.5f, "glow blended at material alpha 0.5"), gblend);

        // the blink on a glow-mapped opaque mesh: its glow twin fades with it (SetNodeAlpha's walk sets the glow pass's draw of
        // the mesh too, NodeFade.ApplyGlow): the white glow map at node alpha 0.5 reads half its full-alpha glow
        foreach (var (name, alpha) in new[] { ("glow_fade_full", 1f), ("glow_fade_half", 0.5f) })
        {
            var gf = Quad("q", 0);
            gf.Textures["glow"] = "glow.dds";
            var fading = Model(name, glow, Grey(alpha, $"opaque mesh's glow at node alpha {alpha}"), gf);
            if (alpha < 1f) NodeFade.Set(fading, alpha, false);
        }

        // BLOCKER 1: a field mesh's glow takes field_lit's opacity: the AMB_DIFF + E_A_D vertex alpha 0.25
        {
            var fm = Quad("q", 0, vertexAlpha: 0.25f);
            fm.AlphaFlags = 0xED; fm.VertexColorFlags = 0x28; fm.Textures["glow"] = "glow.dds";
            var vp = View(main);
            vp.AddChild(new MeshInstance3D { Mesh = mb.BuildMesh(fm, instanceColor: true), MaterialOverride = mb.GlowMaterial(fm, false) });
            vp.GetNode<Camera3D>("Cam").Position = new Vector3(0, 0, 10);
            cases.Add(("field_glow_vc", vp, Grey(0.25f, "field glow at vertex alpha 0.25")));
        }

        // MINOR 5: the field glow runs field_lit's alpha test (MS2GlowMaterial ends in HandleMS2FinalPixelOutputs ->
        // HandleAlphaTest, ms2standardmaterial.cpp:786): GREATER 128 passes material alpha 0.6 (opaque, no blend bit) and clips 0.4
        foreach (var (name, ma, want) in new[] { ("field_glow_test_pass", 0.6f, 1f), ("field_glow_test_clip", 0.4f, 0f) })
        {
            var fm = Quad("q", 0);
            fm.AlphaFlags = 0x200 | 4 << 10; fm.AlphaThreshold = 128; fm.MaterialAlpha = ma; fm.Textures["glow"] = "glow.dds";
            var vp = View(main);
            vp.AddChild(new MeshInstance3D { Mesh = mb.BuildMesh(fm, instanceColor: true), MaterialOverride = mb.GlowMaterial(fm, false) });
            vp.GetNode<Camera3D>("Cam").Position = new Vector3(0, 0, 10);
            cases.Add((name, vp, Grey(want, $"field glow, GREATER 128 at material alpha {ma}")));
        }

        // a static entity's glow holds its alpha controller at the entity's add time, as field_lit does (frozen_time):
        // the keys give 0.25 only in a 0.02 s spike at t = 1 of a 2 s loop, so the scene time reads 1 almost always
        {
            var fm = Quad("q", 0);
            fm.AlphaFlags = 0xED; fm.MaterialAlpha = 0; fm.Textures["glow"] = "glow.dds";
            fm.AlphaAnim = new AlphaAnim { Start = 0, Stop = 2, Frequency = 1, Phase = 0, KeyType = 1,
                Times = new[] { 0f, 0.99f, 1f, 1.01f, 2f }, Values = new[] { 1f, 1f, 0.25f, 1f, 1f } };
            var vp = View(main);
            vp.AddChild(new MeshInstance3D { Mesh = mb.BuildMesh(fm, instanceColor: true), MaterialOverride = mb.GlowMaterial(fm, false, frozenAt: 1f) });
            vp.GetNode<Camera3D>("Cam").Position = new Vector3(0, 0, 10);
            cases.Add(("field_glow_frozen", vp, Grey(0.25f, "field glow alpha held at its frozen time")));
        }

        // BLOCKER 5: the closest-point key (centre . view - radius). The big-bound red quad (bound radius 8 at distance 10:
        // key 2) draws after the small-bound green quad (radius 0.5 at distance 5: key 4.5), so red shows on top; Godot's
        // own key (AABB centre distance 10 against 5) draws green last
        var big = Emit(Quad("big", 0), 1, 0, 0);
        big.AlphaFlags = 0xED; big.ZFlags = 1; big.Bound = new float[] { 0, 0, 0, 8 };
        var small = Emit(Quad("small", 5), 0, 1, 0);
        small.AlphaFlags = 0xED; small.ZFlags = 1; small.Bound = new float[] { 0, 0, 5, 0.5f };
        Model("sort_closest", main, Rgb(1, 0, 0, "closest-point sort draws the big-bound quad last"), big, small);

        // the client draws the scene into an 8-bit target (A8R8G8B8), so the effect mesh's colour is saturated before the blend:
        // emissive (1.6, 1, 2) at material alpha 0.5, SRCALPHA / INVSRCALPHA over black, gives the even 0.5 grey, not the
        // hue (0.8, 0.5, 1) an unclamped colour keeps (the light pillars' blue veils and hard quad edges)
        Effect("fx_saturated", Grey(0.5f, "effect emissive (1.6, 1, 2) at alpha 0.5"), Emit(Quad("q", 0), 1.6f, 1f, 2f), 0.5f);
        // the effect mesh's coefficient reaches the shader as it is: emissive 0.5 at alpha 1 reads 0.5, as the field mesh's
        // calib_half does (set as a Color, Godot decoded it from sRGB to 0.21)
        Effect("fx_tint_gamma", Grey(0.5f, "effect emissive 0.5 at alpha 1"), Emit(Quad("q", 0), 0.5f, 0.5f, 0.5f), 1f);
        // so is the opacity the blend takes: material alpha 1.5 (the crystal ring's controller peak) gives emissive
        // (0.4, 0.2, 0.3) over black as it is, not weighed by 1.5 to (0.6, 0.3, 0.45)
        Effect("fx_opacity_saturated", Rgb(0.4f, 0.2f, 0.3f, "effect emissive (0.4, 0.2, 0.3) at alpha 1.5"), Emit(Quad("q", 0), 0.4f, 0.2f, 0.3f), 1.5f);
        // the client's 8-bit target also saturates each blend's result, which the transparent pass keeps by blending in an 8-bit
        // target (rendering/transparency/saturate_each_blend): two additive layers of 0.8 and then a black SRCALPHA / INVSRCALPHA
        // layer at 0.5 give min(1.6, 1) = 1, then 1 * 0.5 = 0.5; a float target keeps 1.6, then 0.8 (the flames' white cores
        // under their smoke). Each blend the effects use reaches above 1 here: SRCALPHA / ONE (blend_add) and ONE / ONE
        // (unweighted, blend_premul_alpha), then a SRCALPHA / INVSRCALPHA layer (blend_mix); a coloured last layer checks
        // the channels saturate one by one: (1, 1, 1) under red at 0.5 is (1, 0.5, 0.5), a float target gives (1, 0.8, 0.8)
        foreach (var (name, flags, what) in new[] { ("fx_stack_saturated", 0x100D, "SRCALPHA / ONE"), ("fx_stack_saturated_one", 0x1001, "ONE / ONE") })
        {
            var add1 = Emit(Quad("add1", 0), 0.8f, 0.8f, 0.8f); add1.AlphaFlags = flags; add1.ZFlags = 1; add1.MaterialAlpha = 1f;
            var add2 = Emit(Quad("add2", 0.5f), 0.8f, 0.8f, 0.8f); add2.AlphaFlags = flags; add2.ZFlags = 1; add2.MaterialAlpha = 1f;
            var black = Emit(Quad("black", 1f), 0, 0, 0); black.AlphaFlags = 0xED; black.ZFlags = 1; black.MaterialAlpha = 0.5f;
            EffectStack(name, Grey(0.5f, $"two {what} 0.8 layers under a black layer at alpha 0.5"), add1, add2, black);
        }
        {
            var add1 = Emit(Quad("add1", 0), 0.8f, 0.8f, 0.8f); add1.AlphaFlags = 0x100D; add1.ZFlags = 1; add1.MaterialAlpha = 1f;
            var add2 = Emit(Quad("add2", 0.5f), 0.8f, 0.8f, 0.8f); add2.AlphaFlags = 0x100D; add2.ZFlags = 1; add2.MaterialAlpha = 1f;
            var red = Emit(Quad("red", 1f), 1, 0, 0); red.AlphaFlags = 0xED; red.ZFlags = 1; red.MaterialAlpha = 0.5f;
            EffectStack("fx_stack_saturated_hue", Rgb(1f, 0.5f, 0.5f, "two SRCALPHA / ONE 0.8 layers under a red layer at alpha 0.5"), add1, add2, red);
        }
        {
            // a viewport that turns the pass off (HDR output, the glow and shimmer targets) keeps the float blend
            var add1 = Emit(Quad("add1", 0), 0.8f, 0.8f, 0.8f); add1.AlphaFlags = 0x100D; add1.ZFlags = 1; add1.MaterialAlpha = 1f;
            var add2 = Emit(Quad("add2", 0.5f), 0.8f, 0.8f, 0.8f); add2.AlphaFlags = 0x100D; add2.ZFlags = 1; add2.MaterialAlpha = 1f;
            var black = Emit(Quad("black", 1f), 0, 0, 0); black.AlphaFlags = 0xED; black.ZFlags = 1; black.MaterialAlpha = 0.5f;
            EffectStack("fx_stack_viewport_off", Grey(0.8f, "the same stack in a viewport with the pass off"), false, add1, add2, black);
        }
        // MINOR 4: the particle quads draw through the same standard material (SoftParticlesMaterial) into the same target
        Particle("fx_part_saturated", Grey(0.5f, "particle emissive (1.6, 1, 2) at alpha 0.5"), Emit(Quad("q", 0), 1.6f, 1f, 2f), 0.5f);
        Particle("fx_part_opacity_saturated", Rgb(0.4f, 0.2f, 0.3f, "particle emissive (0.4, 0.2, 0.3) at alpha 1.5"), Emit(Quad("q", 0), 0.4f, 0.2f, 0.3f), 1.5f);
        // the quads cull their back faces as a mesh does (the default stencil draw mode, DRAW_CCW_OR_BOTH; the client draws
        // the healing pillar's fixed-normal quads with D3DCULL_CW and their back to the camera, and they change no pixel):
        // a fixed-normal quad facing the camera draws, one facing away does not; a facing quad always faces the camera
        Particle("fx_part_fixed_front", Grey(0.5f, "fixed-normal quad facing the camera"), Emit(Quad("q", 0), 0.5f, 0.5f, 0.5f), 1f, setup: FixedNormal(1));
        Particle("fx_part_fixed_back", Grey(0f, "fixed-normal quad with its back to the camera is culled"), Emit(Quad("q", 0), 0.5f, 0.5f, 0.5f), 1f, setup: FixedNormal(-1));
        // under an x-mirrored placement D3D9 still culls by the screen winding, so the sides swap; a facing quad still draws
        Particle("fx_part_fixed_front_mirrored", Grey(0f, "mirrored fixed-normal quad is culled"), Emit(Quad("q", 0), 0.5f, 0.5f, 0.5f), 1f, setup: FixedNormal(1), mirrored: true);
        Particle("fx_part_fixed_back_mirrored", Grey(0.5f, "mirrored fixed-normal quad with the normal away draws"), Emit(Quad("q", 0), 0.5f, 0.5f, 0.5f), 1f, setup: FixedNormal(-1), mirrored: true);
        Particle("fx_part_facing_mirrored", Grey(0.5f, "mirrored facing quad draws"), Emit(Quad("q", 0), 0.5f, 0.5f, 0.5f), 1f, mirrored: true);

        // An effect map's filter mode (TexMap.Filter): a 256 texture whose top level is white and whose other mip levels
        // are 0.5, drawn over a few pixels (at least 3 levels down): TRILERP reads the lower levels, wrapped or clamped;
        // BILERP and NEAREST read the top level only
        cache["mips.dds"] = MipTexture();
        Effect("fx_map_trilerp", Grey(0.5f, "trilerp map reads its mip levels"), Mapped(Quad("q", 0), 2, 3), 1f);
        Effect("fx_map_trilerp_clamped", Grey(0.5f, "clamped trilerp map reads its mip levels"), Mapped(Quad("q", 0), 2, 0), 1f);
        Effect("fx_map_bilerp", Grey(1f, "bilerp map reads the top level"), Mapped(Quad("q", 0), 1, 3), 1f);
        Effect("fx_map_nearest", Grey(1f, "nearest map reads the top level"), Mapped(Quad("q", 0), 0, 3), 1f);
        // An effect mesh with a glow map draws its glow mask into the glow target as the field's meshes do (MS2GlowMaterial):
        // rgb the glow map's alpha times the detail map's alpha, alpha the base (here none) times the material alpha.
        ModelMesh Glowing(ModelMesh q, string detail = null)
        {
            q.Textures["glow"] = "glow.dds";
            if (detail != null) q.Textures["detail"] = detail;
            return q;
        }
        Effect("fx_glow_mask", Grey(0.5f, "effect glow mask at material alpha 0.5"), Glowing(Quad("q", 0)), 0.5f, glow);
        Effect("fx_glow_mask_opaque", Grey(1f, "unblended effect glow mask"), Glowing(Quad("q", 0)), 0.25f, glow, alphaFlags: 0);
        // the detail map's alpha 0.5 scales the mask's colour, not its opacity as it does the colour pass's (0.25 if both)
        Effect("fx_glow_mask_detail", Grey(0.5f, "effect glow mask times the detail alpha 0.5"), Glowing(Quad("q", 0), "half.dds"), 1f, glow, detailOpacity: true);
        // an additive (SRCALPHA / ONE) mesh is not a glow-click mesh: nothing in the glow target
        Effect("fx_glow_mask_additive", Grey(0f, "additive effect mesh adds no glow mask"), Glowing(Quad("q", 0)), 1f, glow, alphaFlags: 0x100D);
        Particle("fx_part_map_trilerp", Grey(0.5f, "particle trilerp map reads its mip levels"), Mapped(Quad("q", 0), 2, 3), 1f, setup: SmallMapped);
        Particle("fx_part_map_bilerp", Grey(1f, "particle bilerp map reads the top level"), Mapped(Quad("q", 0), 1, 0), 1f, setup: SmallMapped);

        // An effect mesh's dark and decal maps build the texture colour in the client's order (NiStandardMaterial::
        // HandlePreLightTextureApplication, NiStandardMaterial.cpp:5469-5560): the dark map's colour times the base map's
        // (HandleDarkMap :4592-4600, HandleBaseMap :4501-4527), then the decal map's colour by its alpha (HandleDecalMap
        // :4959-4967). Base (1, 0.5, 1), dark (0.5, 1, 0.5), decal (0, 0, 1) at alpha 0.5: (0.5, 0.5, 0.5) lerped half way to
        // blue, (0.25, 0.25, 0.75). The ice sphere cast's ground ring (GitHub issue #38) draws its gold noise ring as a decal
        // over a snowflake dark map; without them the base map's bright blue showed alone.
        cache["solid_base.dds"] = Solid(new Color(1, 0.5f, 1, 1));
        cache["solid_dark.dds"] = Solid(new Color(0.5f, 1, 0.5f, 1));
        cache["solid_decal.dds"] = Solid(new Color(0, 0, 1, 0.5f));
        {
            var q = Quad("q", 0);
            q.Uvs = new float[] { 0, 0, 1, 0, 1, 1, 0, 1 };
            foreach (var (slot, file) in new[] { ("base", "solid_base.dds"), ("dark", "solid_dark.dds"), ("decal0", "solid_decal.dds") })
            {
                q.Textures[slot] = file;
                q.Maps[slot] = new TexMap { File = file, Filter = 1, Clamp = 3 };
            }
            Effect("fx_dark_decal", Rgb(0.25f, 0.25f, 0.75f, "effect base x dark, then the decal by its alpha"), q, 1f);
        }
        // a particle system's quads go through the same material (the skill cast effects draw such systems: EffectDarkDecalCensusTests)
        {
            var q = Quad("q", 0);
            q.Uvs = new float[] { 0, 0, 1, 0, 1, 1, 0, 1 };
            foreach (var (slot, file) in new[] { ("base", "solid_base.dds"), ("dark", "solid_dark.dds"), ("decal0", "solid_decal.dds") })
            {
                q.Textures[slot] = file;
                q.Maps[slot] = new TexMap { File = file, Filter = 1, Clamp = 3 };
            }
            Particle("fx_part_dark_decal", Rgb(0.25f, 0.25f, 0.75f, "particle base x dark, then the decal by its alpha"), q, 1f, setup: d => d.Texture = "solid_base.dds");
        }
        // A flip controller replaces the texture of the map its "Texture Slot" names (NiFlipController::UpdateValue,
        // NiFlipController.cpp:167-210), here the decal map (the assassin spread star cast's Plane13 flips its decal):
        // frame 1, a red decal at alpha 0.5, over the base (1, 0.5, 1) gives (1, 0.25, 0.5). Written to the base map, the
        // frame drew the red decal as the base (0.5 alpha) under the static blue decal.
        cache["solid_decal_red.dds"] = Solid(new Color(1, 0, 0, 0.5f));
        {
            var q = Quad("q", 0);
            q.Uvs = new float[] { 0, 0, 1, 0, 1, 1, 0, 1 };
            foreach (var (slot, file) in new[] { ("base", "solid_base.dds"), ("decal0", "solid_decal.dds") })
            {
                q.Textures[slot] = file;
                q.Maps[slot] = new TexMap { File = file, Filter = 1, Clamp = 3 };
            }
            Effect("fx_flip_decal", Rgb(1f, 0.25f, 0.5f, "effect decal map flipped to its red frame over the base"), q, 1f,
                setup: em => em.Flips.Add(new FlipAnim { Slot = "decal0", Sources = new[] { "solid_decal.dds", "solid_decal_red.dds" }, Curve = _ => 1, Ctl = new TimeCtl() }));
        }
        // A texture transform controller on a particle system's map moves it as on a mesh (NiTextureTransformController::
        // SetInternalMap, NiTextureTransformController.inl:37-62: the property's map at its slot, whatever geometry owns it).
        // The dark map's four columns are white, green-ish (0.5, 1, 0.5), green-ish, white, point-sampled and wrapped: the
        // quad's centre reads the middle columns (base x dark = (0.5, 0.5, 0.5)); a u offset of 0.5 moves the white columns
        // there (base (1, 0.5, 1) alone).
        {
            var cols = Image.CreateEmpty(4, 1, false, Image.Format.Rgba8);
            cols.Fill(Colors.White);
            cols.SetPixel(1, 0, new Color(0.5f, 1, 0.5f)); cols.SetPixel(2, 0, new Color(0.5f, 1, 0.5f));
            cache["cols_dark.dds"] = ImageTexture.CreateFromImage(cols);
            var q = Quad("q", 0);
            q.Uvs = new float[] { 0, 0, 1, 0, 1, 1, 0, 1 };
            q.Textures["base"] = "solid_base.dds"; q.Maps["base"] = new TexMap { File = "solid_base.dds", Filter = 1, Clamp = 3 };
            q.Textures["dark"] = "cols_dark.dds"; q.Maps["dark"] = new TexMap { File = "cols_dark.dds", Filter = 0, Clamp = 3 };
            Particle("fx_part_uv_dark", Rgb(1f, 0.5f, 1f, "particle dark map moved by its uv controller"), q, 1f, setup: d =>
            {
                d.Texture = "solid_base.dds";
                d.Material.Uv.Add(new UvOp { Operation = 0, Slot = "dark", Curve = _ => 0.5, Ctl = new TimeCtl() });
            });
        }

        // MS2AlphaBoostMaterial (rgb *= opacity where it is above 1, HandleMS2FinalPixelOutputs ms2standardmaterial.cpp:774-790)
        // into the client's A8R8G8B8 scene target (CreateRenderTargetSurface @0x1416a3cd0): the boosted output saturates
        // before the blend, so an opacity of 1.5 blends as 1 and a boosted colour above 1 stores 1 (captures/02000299_-450_0_1800_f299,
        // the dome glass). Character path (ModelBuilder.Build, character_lit) and field path (BuildMesh instanceColor, field_lit):
        // emissive 0.2 at 1.5 over an opaque white quad replaces it with 0.3 (unsaturated: 0.3 * 1.5 - 0.5 * 1 = 0); emissive 0.8
        // at 1.5 over black stores 1, and a black layer at alpha 0.5 over it leaves 0.5 (unsaturated: 1.8 * 0.5 = 0.9)
        ModelMesh Boosted(string name, float z, float e, float[] bound)
        {
            var m = Emit(Quad(name, z), e, e, e);
            m.AlphaFlags = 0xED; m.ZFlags = 1; m.MaterialAlpha = 1.5f; m.AlphaBoost = true; m.Bound = bound;
            return m;
        }
        ModelMesh Layer()
        {
            var m = Emit(Quad("layer", 1), 0, 0, 0);
            m.AlphaFlags = 0xED; m.ZFlags = 1; m.MaterialAlpha = 0.5f; m.Bound = new float[] { 0, 0, 1, 1.5f };
            return m;
        }
        Model("boost_alpha_sat", main, Grey(0.3f, "boosted opacity 1.5 blends as 1"),
            Quad("bg", 0, 2), Boosted("q", 0.5f, 0.2f, new float[] { 0, 0, 0.5f, 1.5f }));
        Model("boost_rgb_sat", main, Grey(0.5f, "boosted colour 1.2 stores 1 under a half black layer"),
            Boosted("q", 0, 0.8f, new float[] { 0, 0, 0, 1.5f }), Layer());
        Field("field_boost_alpha_sat", Grey(0.3f, "field: boosted opacity 1.5 blends as 1"),
            Quad("bg", 0, 2), Boosted("q", 0.5f, 0.2f, null));
        Field("field_boost_rgb_sat", Grey(0.5f, "field: boosted colour 1.2 stores 1 under a half black layer"),
            Boosted("q", 0, 0.8f, null), Layer());

        // the client's fog-off subtrees (ModelMesh.NoFog, FUN_141567b60 @0x141567b60): the depth fog at its full share (near 0,
        // far 1, the quad 10 away) to black, through a camera that fogs (Field.FogLayer, 1 << 20); a NoFog mesh keeps its
        // emissive 1. Character path and field path. The other cases' cameras carry no fog layer.
        RenderingServer.GlobalShaderParameterSet("ms2_fog", new Vector4(0, 1, 0, 0));
        RenderingServer.GlobalShaderParameterSet("ms2_fog_color", Vector3.Zero);
        const uint fogged = main | 1u << 20;
        static ModelMesh NoFog(ModelMesh m) { m.NoFog = true; return m; }
        Model("fog_on", fogged, Grey(0, "full depth fog to black"), Quad("q", 0));
        Model("fog_off", fogged, Grey(1, "a NoFog mesh draws without the depth fog"), NoFog(Quad("q", 0)));
        Field("field_fog_on", fogged, Grey(0, "field: full depth fog to black"), Quad("q", 0));
        Field("field_fog_off", fogged, Grey(1, "field: a NoFog mesh draws without the depth fog"), NoFog(Quad("q", 0)));
        // the effect runtime: PrepareLoadedNif runs the same walk on effect nifs, so an effect mesh or a particle system's
        // material in a fog-off subtree draws without the depth fog too (blended at alpha 1 over black)
        Effect("fx_fog_on", Grey(0, "effect: full depth fog to black"), Emit(Quad("q", 0), 1, 1, 1), 1f, fogged);
        Effect("fx_fog_off", Grey(1, "effect: a NoFog mesh draws without the depth fog"), NoFog(Emit(Quad("q", 0), 1, 1, 1)), 1f, fogged);
        Particle("fx_part_fog_on", Grey(0, "particle: full depth fog to black"), Emit(Quad("q", 0), 1, 1, 1), 1f, fogged);
        Particle("fx_part_fog_off", Grey(1, "particle: a NoFog system material draws without the depth fog"), NoFog(Emit(Quad("q", 0), 1, 1, 1)), 1f, fogged);
        // The heat shimmer (ms2_shimmer.gdshaderinc, ShimmerPass, Ms2Bloom; GitHub issue #16). Each case draws a 256-pixel view
        // (ShimmerSize): a white background on the left half, the centre pixel just right of its edge (black). The client
        // draws the hazes into its shimmer target (cleared to (0.5, 0.5, 0)) with their own blend, SRCALPHA / INVSRCALPHA, and
        // its final pass reads it (postprocessing.fxo, the bloom final pixel shader):
        //   s = shimmer(uv); uv2 = uv + (2 s.rg - 1) * 0.01; t = shimmer(uv2)
        //   bent = s and t both off neutral (|x - 0.5| > 0.03 in r or g)
        //   out = (scene + 2 bloom)(bent ? uv2 : uv) * (1 + s.b)
        // with the scene read point sampled. A black haze at opacity 1 stores (0, 0, 0): the pass reads the scene 2.56 pixels
        // up and left, in the white. A white haze at opacity 0.5 stores (0.75, 0.75, 0.5): it reads down and right, in the
        // black, and adds no colour of its own (the client never draws a shimmer mesh as colour). Two black hazes blend into
        // the same (0, 0, 0): bent once. The pass runs after the transparent objects, so a blended background is bent as an
        // opaque one. Where uv2 falls outside the haze (t neutral) the pixel is kept. Two different hazes blend into one value
        // before the offset: a black one at opacity 1 under a white one at 0.5 gives (0.5, 0.5, 0.5), no offset and the scene
        // (a grey 0.5 behind the white half) times 1.5. The bloom at the offset uv is not read here (bloom scale 0).
        // These run in the fastshimmer mode 2 (every haze, no occluders); the occluders (mode 0) run alone afterwards (ShimmerOccluded).
        RenderingServer.GlobalShaderParameterSet("ms2_shimmer", new Vector4(2, 600, 450, 0));
        shimmerView = true;
        Field("field_shimmer_bent", main, Grey(1, "field: a black haze bends the scene up and left"),
            LeftHalf(Quad("bg", 0, 4)), Haze(Quad("h", 0.5f, 4), 0, 1));
        Field("field_shimmer_no_colour", main, Grey(0, "field: a white haze adds no colour"),
            LeftHalf(Quad("bg", 0, 4)), Haze(Quad("h", 0.5f, 4), 1, 0.5f));
        Field("field_shimmer_overlap", main, Grey(1, "field: two black hazes over the same pixels bend the scene once"),
            LeftHalf(Quad("bg", 0, 4)), Haze(Quad("h", 0.5f, 4), 0, 1), Haze(Quad("h2", 0.6f, 4), 0, 1));
        Field("field_shimmer_transparent_behind", main, Grey(1, "field: a blended background behind the haze is bent"),
            Mesh(LeftHalf(Quad("bg", 0, 4)), 0xED), Haze(Quad("h", 0.5f, 4), 0, 1));
        Field("field_shimmer_outside_kept", main, Grey(0, "field: a pixel whose offset lands outside the haze is kept"),
            LeftHalf(Quad("bg", 0, 4)), Haze(RightHalf(Quad("h", 0.5f, 4)), 0, 1));
        Field("field_shimmer_overlap_blend", main, Grey(0.75f, "field: two different hazes blend before the offset"),
            Emit(Quad("grey", -0.1f, 4), 0.5f, 0.5f, 0.5f), LeftHalf(Quad("bg", 0, 4)), Haze(Quad("h", 0.5f, 4), 0, 1), Haze(Quad("h2", 0.6f, 4), 1, 0.5f));
        Effect("fx_shimmer_bent", Grey(1, "effect: a black haze bends the scene up and left"),
            Haze(Quad("h", 0.5f, 4), 0, 1), 1f, main, background: LeftHalf(Quad("bg", 0, 4)));
        Effect("fx_shimmer_no_colour", Grey(0, "effect: a white haze adds no colour"),
            Haze(Quad("h", 0.5f, 4), 1, 0.5f), 0.5f, main, background: LeftHalf(Quad("bg", 0, 4)));
        Effect("fx_shimmer_overlap", Grey(1, "effect: a haze's two layers over the same pixels bend the scene once"),
            Haze(Layered(Quad("h", 0.5f, 4), 0.1f), 0, 1), 1f, main, background: LeftHalf(Quad("bg", 0, 4)));
        Effect("fx_shimmer_transparent_behind", Grey(1, "effect: a blended background behind the haze is bent"),
            Haze(Quad("h", 0.5f, 4), 0, 1), 1f, main, background: Mesh(LeftHalf(Quad("bg", 0, 4)), 0xED));
        Particle("fx_part_shimmer_no_colour", Grey(0, "particle: a white shimmer system adds no colour"),
            Haze(Emit(Quad("q", 0), 1, 1, 1), 1, 1), 1f, main);
        shimmerView = false;
        Effect("fx_shimmer_option_off", Grey(0, "effect: the shimmer option off draws nothing"),
            Haze(Quad("h", 0.5f, 4), 0, 1), 1f, main, background: LeftHalf(Quad("bg", 0, 4)));
        shimmerView = null;

        // A shimmer mesh with a glow map draws its glow mask into the glow target as any mesh does (GitHub issue #191): the
        // glow click's swap processor runs with SetUseMS2List(0) (CreateGlowClick @0x1416a92e0, postprocessingservice.cpp:2834),
        // so it walks the visible array through NiShaderSortProcessor (MS2MaterialSwapProcessor::PreRenderProcessList
        // @0x1414cfc00, ms2materialswapprocessor.cpp:79-90) and only MS2RenderListProcessor skips shimmer objects
        // (ms2renderlistprocessor.cpp:198, :693). The capture: Magic Armor's Sphere02 (shimmer, 10.dds glow) drawn into the
        // glow target at call 2468207. Whatever the shimmer option: SetShimmer only switches click 6 and step 12
        // (gameoptionstruct.cpp:2095-2108). A white glow map at material alpha 0.5 over the black glow target: 0.5.
        {
            var gh = Haze(Quad("q", 0), 0, 0.5f);
            gh.Textures["glow"] = "glow.dds";
            Effect("fx_shimmer_glow", Grey(0.5f, "effect: a shimmer mesh's glow map in the glow pass"), gh, 0.5f, glow);
            var fh = Haze(Quad("q", 0), 0, 0.5f);
            fh.Textures["glow"] = "glow.dds";
            if (!ModelBuilder.HasGlowTwin(fh)) fails.Add("field: a shimmer mesh with a glow map gets no glow twin");
            // and only through a glow map: a shimmer lamp part gets no night-glow twin (night glow is ours, the glow click needs a map)
            var nh = Haze(Quad("q", 0), 0, 0.5f);
            nh.NightGlow = Ms2.Formats.World.NightGlowForm.Whole;
            if (ModelBuilder.HasGlowTwin(nh)) fails.Add("field: a shimmer mesh without a glow map gets a night-glow twin");
        }

        // fog, then saturate, then blend (PS 0x42a9d9d0's depth-fog mad before the A8R8G8B8 write): a blended type-0 quad
        // 0.5 from the camera (a share of 0.5 under the same fog), emissive 3 at alpha 0.5 over black stores sat(1.5) * 0.5
        // = 0.5; the fog after the saturate, or none, gives 0.75
        var hot = Mesh(Emit(Quad("q", 9.5f, 0.1f), 3, 3, 3), 0xED);
        hot.Material = "MS2StandardMaterial"; hot.MaterialAlpha = 0.5f;
        Model("fog_saturate_blend", fogged, Grey(0.5f, "a blended colour fogged before it saturates"), hot);

        // the shadow of a blended mesh, with or without the z write: it stops casting and a shadow-only twin with the opaque form casts in its place
        var castRoot = Model("caster", main, null, Mesh(Quad("blend_zw", 0), 0xED), Mesh(Quad("blend_nozw", 0, 0.5f), 0xED, 1));
        var skel = castRoot.GetNode("Model/" + ModelBuilder.SkeletonName);
        var zw = skel.GetNode<MeshInstance3D>("blend_zw");
        var tw = zw.GetNodeOrNull<MeshInstance3D>("blend_zw_shadow");
        if (zw.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off) fails.Add("blended z-write mesh still casts from its transparent material");
        if (tw == null || tw.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly || tw.Mesh != zw.Mesh
            || tw.MaterialOverride is not ShaderMaterial tm || tm.Shader.Code.Contains("#define BLEND") || !tm.Shader.Code.Contains("render_mode cull_back;"))
            fails.Add("no opaque shadow-only twin of the blended z-write mesh");
        // the shadow write ignores the z-write bit (SetShadowCaster @0x141567330 marks every render object): the mesh without it casts the same way
        var nz = skel.GetNode<MeshInstance3D>("blend_nozw");
        var tn = nz.GetNodeOrNull<MeshInstance3D>("blend_nozw_shadow");
        if (nz.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off || tn == null || tn.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly
            || tn.Mesh != nz.Mesh || tn.MaterialOverride is not ShaderMaterial tnm || tnm.Shader.Code.Contains("#define BLEND"))
            fails.Add("no opaque shadow-only twin of the blended mesh without the z write");

        // ShadowCullingProcess (@0x141753590) drops a blended mesh whose material alpha is not 1: at material alpha 0.3 it
        // casts nothing, no twin
        var faint = Mesh(Quad("blend_faint", 0), 0xED);
        faint.MaterialAlpha = 0.3f;
        var fr = Model("caster_faint", main, null, faint);
        var fmi = fr.GetNode("Model/" + ModelBuilder.SkeletonName).GetNode<MeshInstance3D>("blend_faint");
        if (fmi.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off || fmi.GetNodeOrNull("blend_faint_shadow") != null)
            fails.Add("the blended mesh at material alpha 0.3 still casts");
        // the twin's opacity is the base map's alpha alone (NiDirectionalShadowWriteMaterial.cpp:192-229): a blended mesh at
        // material alpha 1, faint through its alpha controller and vertex alpha, casts a full shadow, cut only by the base map
        var dim = Mesh(Quad("blend_dim", 0, vertexAlpha: 0.3f), 0xED);
        dim.VertexColorFlags = 0x28;
        dim.AlphaAnim = new AlphaAnim { Start = 0, Stop = 1, KeyType = 1, Times = new[] { 0f, 1f }, Values = new[] { 0.3f, 0.3f } };
        var dr = Model("caster_dim", main, null, dim);
        var dmi = dr.GetNode("Model/" + ModelBuilder.SkeletonName).GetNode<MeshInstance3D>("blend_dim");
        var dt = dmi.GetNodeOrNull<MeshInstance3D>("blend_dim_shadow");
        if (dmi.Mesh?.SurfaceGetMaterial(0) is not ShaderMaterial dsm || dsm.GetShaderParameter(ShaderParam.AlphaAnimCount).AsInt32() != 2
            || !dsm.GetShaderParameter(ShaderParam.VcOpacity).AsBool())
            fails.Add("the dim blended mesh's colour pass lacks its alpha controller or vertex alpha");
        if (dt?.MaterialOverride is not ShaderMaterial dtm) fails.Add("no shadow twin of the dim blended mesh");
        else if (dtm.GetShaderParameter(ShaderParam.MatAlpha).AsSingle() != 1f || dtm.GetShaderParameter(ShaderParam.AlphaAnimCount).AsInt32() != 0
                 || dtm.GetShaderParameter(ShaderParam.VcOpacity).AsBool())
            fails.Add($"shadow twin keeps the colour pass's opacity terms (alpha anim keys {dtm.GetShaderParameter(ShaderParam.AlphaAnimCount)})");

        for (int i = 0; i < 4; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        float half = Px(cases[0].Vp).R;
        srgbReadback = Mathf.Abs(half - 0.5f) > 0.05f;
        GD.Print($"alpha_render: calibration emissive 0.5 reads {half:F3} ({(srgbReadback ? "sRGB" : "linear")} readback)");
        CheckCases(0);
        await FxStackToggle();
        await ShimmerOccluded();
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "alpha_render: ALL OK" : $"alpha_render: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static Color Px(SubViewport vp) => vp.GetTexture().GetImage().GetPixel(vp.Size.X / 2, vp.Size.Y / 2);

    /// <summary>Reads the cases from index <paramref name="from"/> on, and checks that each view converts through the game's
    /// Ms2Bloom (GammaOut or its bloom), not GammaGuard's environment fallback (an error per view).</summary>
    void CheckCases(int from)
    {
        for (int i = from; i < cases.Count; i++)
        {
            var (name, vp, check) = cases[i];
            if (check == null) continue;
            var c = Px(vp);
            var err = check(c);
            GD.Print($"alpha_render: {name} {L(c)} {(err == null ? "ok" : "FAIL")}");
            if (err != null) fails.Add($"{name}: {err}");
        }
        for (int i = from; i < cases.Count; i++)
        {
            var (name, vp, _) = cases[i];
            var cam = vp.GetNodeOrNull<Camera3D>("Cam");
            bool own = false;
            if (cam?.Compositor?.CompositorEffects is { } effects)
                foreach (var e in effects) own |= e is Ms2Bloom { Ready: true, Failed: false };
            if (!own) fails.Add($"{name}: the view has no working Ms2Bloom conversion (GammaGuard falls back)");
        }
    }

    /// <summary>The 8-bit pass switched off and on again at runtime on a view that already drew with it (HDR output does
    /// this on the root viewport): off blends in float again (the engine frees its 8-bit targets), on again saturates.</summary>
    async System.Threading.Tasks.Task FxStackToggle()
    {
        int at = cases.FindIndex(c => c.Name == "fx_stack_saturated");
        if (at < 0) { fails.Add("fx_stack_toggle: no fx_stack_saturated view"); return; }
        var vp = cases[at].Vp;
        int from = cases.Count;
        RendererSettings.SetSaturateEachBlend(vp.GetViewportRid(), false);
        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        cases.Add(("fx_stack_toggle_off", vp, Grey(0.8f, "the saturated stack after the pass was turned off")));
        CheckCases(from);
        from = cases.Count;
        RendererSettings.SetSaturateEachBlend(vp.GetViewportRid(), true);
        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        cases.Add(("fx_stack_toggle_on", vp, Grey(0.5f, "the same stack after the pass was turned on again")));
        CheckCases(from);
    }

    /// <summary>The fastshimmer mode 0 (Lavaworks), alone once the other shimmer views are gone: the scene's other objects draw
    /// into the client's shimmer target as occluders (MS2DefaultShimmerValueMaterial, neutral with the z write), so an opaque
    /// quad in front of the haze keeps its own 0.5.</summary>
    async System.Threading.Tasks.Task ShimmerOccluded()
    {
        // without and with multisampling, one at a time (mode 0's depth texture is one for the process): with it the depth the
        // occluder pass reads is only filled by Godot's resolve, which the view's Ms2Bloom asks for (Ms2Bloom.SyncDepth)
        foreach (var (msaa, name) in new[] { (Viewport.Msaa.Disabled, "field_shimmer_occluded"), (Viewport.Msaa.Msaa4X, "field_shimmer_occluded_msaa4x") })
        {
            foreach (var vp in shimmerViews) vp.QueueFree();
            shimmerViews.Clear();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            RenderingServer.GlobalShaderParameterSet("ms2_shimmer", new Vector4(0, 600, 450, 0));
            int from = cases.Count;
            shimmerView = true;
            shimmerOccluded = true;
            viewMsaa = msaa;
            Field(name, 1u, Grey(0.5f, "field: the scene in front of the haze is not bent"),
                LeftHalf(Quad("bg", 0, 4)), Haze(Quad("h", 0.5f, 4), 0, 1), RightHalf(Emit(Quad("o", 1f, 4), 0.5f, 0.5f, 0.5f)));
            shimmerView = null;
            shimmerOccluded = false;
            viewMsaa = Viewport.Msaa.Disabled;
            for (int i = 0; i < 6; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            CheckCases(from);
        }
    }

    static ModelMesh Mesh(ModelMesh m, int alphaFlags, int zFlags = 15) { m.AlphaFlags = alphaFlags; m.ZFlags = zFlags; return m; }
}
