using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Options;
using Ms2.Formats.World;

namespace Ms2Godot.Net;

/// <summary>The control point list a ribbon part reads every update (the request's m_p28, CFishingGuideObject::m_line,
/// cubecraft_1.cpp:1034-1056): world points, client space. The holder writes them each frame; the part only reads them. A
/// holder with no line sets <see cref="Count"/> 0 and the part lays nothing.</summary>
public sealed class RibbonPoints
{
    /// <summary>The most points a list holds (the fishing line's four, cubecraft_1.cpp:1206-1233).</summary>
    public const int Capacity = 4;
    public readonly System.Numerics.Vector3[] Points = new System.Numerics.Vector3[Capacity];
    public int Count;

    /// <summary>The four points of the fishing line (FishingState.BuildLineControlPoints) in place.</summary>
    public void Set(System.Numerics.Vector3 p0, System.Numerics.Vector3 p1, System.Numerics.Vector3 p2, System.Numerics.Vector3 p3)
    {
        Points[0] = p0; Points[1] = p1; Points[2] = p2; Points[3] = p3;
        Count = 4;
    }

    public System.ReadOnlySpan<System.Numerics.Vector3> Span => Points.AsSpan(0, Count);
}

/// <summary>
/// A ribbon part (CRibbonEffect, ribboneffectparam.cpp:120-460; type 0xd): a strip along a Catmull-Rom curve through its
/// target's control points (<see cref="RibbonPoints"/>), laid again at each update (<see cref="RibbonStrip"/>,
/// CRibbonEffect::UpdateMesh @0x141702d00).
/// - Made only with a point list (the request's m_p28) and an actor to hang under; a param with neither nif nor texture still
///   makes a strip with no map.
/// - Its vertices are world points, so the node here is top level at the identity.
/// - The material is the param's nif's first mesh (the same walk a swoosh makes, swoosheffectparam.cpp:353-366): its base map
///   blended by the nif's alpha property, with the nif's texturing controllers running (the multi-map form,
///   <see cref="SwooshEffect.MultiMap"/>); without a nif the param's texturePath blended by alphaMode. Both sides draw, no z write.
/// - vfunc_9: an app-culled root lays nothing.
/// - Colour: CRibbonEffect drops the nif's own vertex colour property and attaches AMB_DIFF / E_A_D with black vertex colours
///   (ribbon.cpp:95-180), so the strip is always the material's emissive times the maps (the shader's emissive_tint, left at one
///   when the material has no emissive), and the detail map's alpha is part of the opacity (MS2StandardMaterial::HandleDetailMap).
/// </summary>
public sealed partial class RibbonEffect : MeshInstance3D
{
    static readonly StringName NodeName = "Ribbon";
    readonly RibbonStrip strip;
    readonly RibbonPoints points;
    // one surface of the strip's pairs with fixed triangles and uv; each update rewrites the pairs in place
    readonly ArrayMesh mesh = new();
    readonly byte[] vertices;
    readonly int vertexStride, pairs;
    Material laidMaterial;
    Material material;
    readonly Texture2D matTex;
    readonly int matAlphaMode;
    readonly float matAlpha;
    readonly bool matDanger;
    EffectOpacityGroup opacityGroup;
    SwooshEffect.MultiMap multi;
    float delay, life;
    bool emptyLaid, everLaid;
    public static int Made, Laid;

    /// <summary>The multi-map material form, for the checks (null for a single-map strip).</summary>
    internal SwooshEffect.MultiMap MultiForm => multi;

    /// <summary>The opacity group currently bound to this ribbon's shared material.</summary>
    public EffectOpacityGroup Group => opacityGroup;
    /// <summary>Rebinds this ribbon to the shared cached material for <paramref name="group"/> (0 material duplication).</summary>
    public void SetOpacityGroup(EffectOpacityGroup group)
    {
        if (opacityGroup == group) return;
        opacityGroup = group;
        if (multi is { Shared: false }) multi.Mat.SetShaderParameter(OpacityGroupName, (int)group);
        else if (multi != null) material = (multi = SwooshEffect.MultiMap.Of(multi.Mesh, multi.Builder, matTex, matAlphaMode, matAlpha, matDanger, group, true)).Mat;
        else material = SwooshEffect.MaterialFor(matTex, matAlphaMode, matAlpha, matDanger, group);
        laidMaterial = null;
    }
    static readonly StringName OpacityGroupName = "fx_opacity_group";

    RibbonEffect(RibbonStrip strip, RibbonPoints points, Material material, Texture2D matTex, int matAlphaMode, float matAlpha,
        bool matDanger, EffectOpacityGroup opacityGroup, SwooshEffect.MultiMap multi, int pairs, float delay, float life)
    {
        this.strip = strip; this.points = points; this.material = material; this.matTex = matTex; this.matAlphaMode = matAlphaMode;
        this.matAlpha = matAlpha; this.matDanger = matDanger; this.opacityGroup = opacityGroup; this.multi = multi;
        this.pairs = pairs; this.delay = delay; this.life = life;
        Name = NodeName;
        TopLevel = true;
        int n = pairs;
        var at = new Vector3[n * 2];
        var uv = new Vector2[n * 2];
        var tri = new int[(n - 1) * 6];
        float div = n - 1;
        for (int j = 0; j < n; j++)
        {
            // UpdateMesh: uv (j / (n - 1), 0) on the first row, 1 on the second; they never change with the points
            uv[2 * j] = new Vector2(j / div, 0);
            uv[2 * j + 1] = new Vector2(j / div, 1);
        }
        for (int i = 0; i < n - 1; i++)
        {
            // pair i is vertices 2i (first row) and 2i + 1 (second): the client's (i, i + n, i + 1), (i + 1, i + n, i + 1 + n)
            int a0 = 2 * i, b0 = a0 + 1, a1 = a0 + 2, b1 = a0 + 3;
            tri[6 * i] = a0; tri[6 * i + 1] = b0; tri[6 * i + 2] = a1;
            tri[6 * i + 3] = a1; tri[6 * i + 4] = b0; tri[6 * i + 5] = b1;
        }
        using (var arrays = new Godot.Collections.Array())
        {
            arrays.Resize((int)Godot.Mesh.ArrayType.Max);
            arrays[(int)Godot.Mesh.ArrayType.Vertex] = at;
            arrays[(int)Godot.Mesh.ArrayType.TexUV] = uv;
            arrays[(int)Godot.Mesh.ArrayType.Index] = tri;
            mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
        }
        var format = (RenderingServer.ArrayFormat)mesh.SurfaceGetFormat(0);
        vertexStride = (int)RenderingServer.MeshSurfaceGetFormatVertexStride(format, n * 2);
        vertices = new byte[n * 2 * vertexStride];
        Mesh = mesh;
        CastShadow = ShadowCastingSetting.Off;
    }

    /// <summary>Whether <paramref name="part"/> makes a ribbon on <paramref name="points"/>: a ribbon param the service makes
    /// (<see cref="EffectRandom.ParamMade"/>), a point list and a curve of at least two samples.</summary>
    public static bool Makes(IReadOnlyList<EffectPart> parts, EffectPart part, RibbonPoints points) =>
        points != null && part.TypeId == EffectSkipTable.TypeRibbon && part.Strip is { } p
        && RibbonStrip.Samples(RibbonPoints.Capacity, p.Quality) >= 2 && EffectRandom.ParamMade(parts, part);

    /// <summary>The ribbon of <paramref name="part"/> on <paramref name="points"/>, null when the client makes none
    /// (<see cref="Makes"/>, or a nif with no mesh). A loop part lives until its effect is stopped.</summary>
    public static RibbonEffect Make(IReadOnlyList<EffectPart> parts, EffectPart part, RibbonPoints points, ModelBuilder mb,
        System.Func<string, EffectScene> scene, bool danger = false, EffectOpacityGroup opacityGroup = EffectOpacityGroup.Full)
    {
        if (!Makes(parts, part, points)) return null;
        var p = part.Strip;
        Material mat;
        Texture2D matTex;
        int matAlphaMode;
        float matAlpha;
        SwooshEffect.MultiMap multi = null;
        if (p.NifPath.Length > 0)
        {
            // the first NiMesh of the nif (RibbonEffect copies its properties, ribboneffectparam.cpp), none: no ribbon
            if (scene(p.NifPath)?.WalkedMesh is not { } m) return null;
            string tex = m.Textures.TryGetValue("base", out var b) ? b : null;
            matTex = tex != null ? mb.Texture(tex) : null;
            matAlphaMode = m.Blend switch
            {
                BlendForm.Mix => EffectStripParam.AlphaStandard,
                BlendForm.AddUnweighted => EffectStripParam.AlphaAdd,
                BlendForm.Opaque => -1,
                _ => EffectStripParam.AlphaSwoosh,
            };
            matAlpha = m.MaterialAlpha;
            multi = SwooshEffect.MultiMap.Of(m, mb, matTex, matAlphaMode, matAlpha, danger, opacityGroup, true);
            mat = multi?.Mat ?? SwooshEffect.MaterialFor(matTex, matAlphaMode, matAlpha, danger, opacityGroup);
        }
        else
        {
            matTex = mb.TextureEntry(CombatLayer.EffectArchive, EffectStripParam.TextureEntry(p.TexturePath));
            matAlphaMode = p.AlphaMode;
            matAlpha = 1f;
            mat = SwooshEffect.MaterialFor(matTex, matAlphaMode, matAlpha, danger, opacityGroup);
        }
        Made++;
        int n = RibbonStrip.Samples(RibbonPoints.Capacity, p.Quality);
        return ScriptKeep.Hold(new RibbonEffect(new RibbonStrip(p, RibbonPoints.Capacity), points, mat, matTex, matAlphaMode, matAlpha,
            danger, opacityGroup, multi, n, part.StartDelay, part.Loop ? float.MaxValue : part.Duration));
    }

    Viewport viewport;   // the one it is drawn in, while in the tree
    public override void _ExitTree() => viewport = null;

    public override void _Process(double delta)
    {
        if (delay > 0)
        {
            delay -= (float)delta;
            if (delay > 0) return;
        }
        life -= (float)delta;
        if (life <= 0) { QueueFree(); return; }
        if (!Visible) return;   // an app-culled root lays nothing (vfunc_9)
        multi?.Animate(Time.GetTicksUsec() * 1e-6);   // the nif's texturing controllers
        // UpdateMesh returns at once with fewer than 4 points and keeps the strip it laid (@0x141702d00); a strip not yet laid is
        // all zero vertices, one empty lay
        if (points.Count < 4) { if (!everLaid) LayEmpty(); return; }
        var cam = EffectInstance.FrameCamera(viewport ??= GetViewport());   // one fetch a frame for all the field's effects
        // CameraMgr::FUN_140af0250: the camera's world direction (the view axis), zero without a camera
        var look = cam != null ? -cam.GlobalBasis.Z : Vector3.Zero;
        strip.Rebuild(points.Span, new System.Numerics.Vector3(look.X, -look.Z, look.Y));
        Lay();
    }

    /// <summary>The strip (UpdateMesh): the first row then the second, as pairs in a surface made once at the fixed count; an
    /// update writes the pairs in place (one vertex region update and the box).</summary>
    internal void Lay()
    {
        var l = strip.Minus;
        var r = strip.Plus;
        if (l.Length != pairs) return;
        emptyLaid = false;
        everLaid = true;
        var f = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(vertices.AsSpan()); // perf-ok: MemoryMarshal.Cast is a span view, not LINQ
        int step = vertexStride / 4;
        var lo = System.Numerics.Vector3.Min(l[0], r[0]); // perf-ok: System.Numerics.Vector3.Min/Max, not LINQ
        var up = System.Numerics.Vector3.Max(l[0], r[0]); // perf-ok: as above
        for (int j = 0, o = 0; j < pairs; j++, o += 2 * step)
        {
            var a = l[j]; var c = r[j];
            f[o] = a.X; f[o + 1] = a.Z; f[o + 2] = -a.Y;
            f[o + step] = c.X; f[o + step + 1] = c.Z; f[o + step + 2] = -c.Y;
            lo = System.Numerics.Vector3.Min(lo, System.Numerics.Vector3.Min(a, c)); // perf-ok: as above
            up = System.Numerics.Vector3.Max(up, System.Numerics.Vector3.Max(a, c)); // perf-ok: as above
        }
        mesh.SurfaceUpdateVertexRegion(0, 0, vertices);
        // client (x, y, z) to godot (x, z, -y)
        mesh.CustomAabb = new Aabb(new Vector3(lo.X, lo.Z, -up.Y), new Vector3(up.X - lo.X, up.Z - lo.Z, up.Y - lo.Y));
        if (!ReferenceEquals(material, laidMaterial)) { mesh.SurfaceSetMaterial(0, material); laidMaterial = material; }
        Laid++;
    }

    /// <summary>A strip not laid yet with fewer than 4 points lays nothing: every pair collapses to one point, once. After a lay the
    /// strip is kept (UpdateMesh @0x141702d00 returns without touching it).</summary>
    void LayEmpty()
    {
        if (emptyLaid) return;
        emptyLaid = true;
        System.Array.Clear(vertices);
        mesh.SurfaceUpdateVertexRegion(0, 0, vertices);
        mesh.CustomAabb = new Aabb();
    }

    /// <summary>The pairs the surface holds.</summary>
    public int Pairs => pairs;

    /// <summary>Whether the strip lays nothing now (no strip laid yet and fewer than 4 points).</summary>
    public bool IsEmpty => emptyLaid;

    /// <summary>Vertex <paramref name="vertex"/> as the last lay handed it to the surface (pair i: 2i first row, 2i + 1 second).
    /// For the checks: the headless renderer keeps no region updates.</summary>
    internal Vector3 LaidVertex(int vertex)
    {
        var at = vertices.AsSpan(vertex * vertexStride);
        return new(System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(at),
            System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(at[4..]),
            System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(at[8..]));
    }
}
