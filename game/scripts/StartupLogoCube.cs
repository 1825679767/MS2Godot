using System;
using Godot;
using Ms2.Formats.World;

namespace Ms2Godot;

/// <summary>
/// 3D orthographic true-isometric MS2 logo cube rendered in an isolated transparent SubViewport over
/// the nocube cover backdrop. At t=0 it matches the flat splash cube's exact position, scale, and face
/// orientation (M left, S right, 2 top), then plays a gentle bob and yaw sway with zero per-frame
/// allocation. Releases its SubViewport, World3D, mesh, materials, and texture references on tree exit.
/// </summary>
public sealed partial class StartupLogoCube : Control
{
    public const string LeftFacePath = "res://branding/ms2-cube-left-m.png";
    public const string RightFacePath = "res://branding/ms2-cube-right-s.png";
    public const string TopFacePath = "res://branding/ms2-cube-top-2.png";

    const float Bevel = 0.012f;
    const int MinViewportPx = 256;
    const int MaxViewportPx = 1440;

    static WeakReference<Texture2D> cachedLeft, cachedRight, cachedTop;

    SubViewport viewport;
    TextureRect viewRect;
    Camera3D camera;
    Node3D pivot;
    MeshInstance3D meshNode;
    StandardMaterial3D leftMat, rightMat, topMat, bevelMat;
    ArrayMesh cubeMesh;

    double elapsed;
    bool disposed;
    Vector2 lastControlSize;
    float lastScale = -1f;

    public double ElapsedSeconds => elapsed;
    internal SubViewport ViewportNode => viewport;
    internal MeshInstance3D CubeMeshNode => meshNode;
    internal TextureRect DisplayRect => viewRect;

    public StartupLogoCube(double initialElapsed = 0.0)
    {
        Name = nameof(StartupLogoCube);
        elapsed = initialElapsed;
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        viewport = new SubViewport
        {
            Name = "CubeViewport",
            TransparentBg = true,
            OwnWorld3D = true,
            HandleInputLocally = false,
            GuiDisableInput = true,
            AudioListenerEnable2D = false,
            AudioListenerEnable3D = false,
            Msaa3D = Viewport.Msaa.Msaa4X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            Size = new Vector2I(512, 512),
        };
        AddChild(viewport);
        AlphaSortGuard.Attach(viewport);

        camera = new Camera3D
        {
            Name = "IsoCamera",
            Projection = Camera3D.ProjectionType.Orthogonal,
            Size = (float)StartupCubePose.OrthoSize,
            Near = 0.1f,
            Far = 20f,
            Current = true,
        };
        // StandardMaterial3D (Unshaded) already renders sRGB PNG textures in linear space for Godot's linear -> sRGB output;
        // exempt from GammaGuard (which only applies to field/character shaders that emit gamma values directly).
        camera.AddToGroup(GammaGuard.Exempt);
        viewport.AddChild(camera);
        camera.LookAtFromPosition(new Vector3(1f, 1f, 1f).Normalized() * 6f, Vector3.Zero, Vector3.Up);

        pivot = new Node3D { Name = "CubePivot" };
        viewport.AddChild(pivot);

        leftMat = MakeFaceMaterial(StartupBackdrop.LoadBrandingTexture(LeftFacePath, ref cachedLeft));
        rightMat = MakeFaceMaterial(StartupBackdrop.LoadBrandingTexture(RightFacePath, ref cachedRight));
        topMat = MakeFaceMaterial(StartupBackdrop.LoadBrandingTexture(TopFacePath, ref cachedTop));
        bevelMat = MakeBevelMaterial();

        cubeMesh = BuildCubeMesh(leftMat, rightMat, topMat, bevelMat);
        meshNode = new MeshInstance3D
        {
            Name = "LogoCubeMesh",
            Mesh = cubeMesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        pivot.AddChild(meshNode);

        viewRect = new TextureRect
        {
            Name = "CubeDisplay",
            Texture = viewport.GetTexture(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(viewRect);

        ApplyMotion(elapsed);
    }

    public override void _Ready()
    {
        UpdateLayoutIfNeeded();
        ApplyMotion(elapsed);
        SetProcess(true);
    }

    public override void _Notification(int what)
    {
        if (what == (int)NotificationResized || what == (int)NotificationVisibilityChanged)
            UpdateLayoutIfNeeded();
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        UpdateLayoutIfNeeded();
        elapsed += delta;
        StartupBackdrop.NoteCubeElapsed(elapsed);
        ApplyMotion(elapsed);
    }

    public override void _ExitTree()
    {
        ReleaseResources();
        base._ExitTree();
    }

    /// <summary>Sets the animation clock explicitly (for deterministic rest-pose diff and motion sequence tests).</summary>
    public void SetElapsed(double timeSeconds)
    {
        elapsed = timeSeconds;
        StartupBackdrop.NoteCubeElapsed(elapsed);
        ApplyMotion(elapsed);
    }

    internal void ReleaseResources()
    {
        if (disposed) return;
        disposed = true;
        SetProcess(false);
        if (viewRect != null && GodotObject.IsInstanceValid(viewRect))
            viewRect.Texture = null;
        if (meshNode != null && GodotObject.IsInstanceValid(meshNode))
            meshNode.Mesh = null;
        if (leftMat != null && GodotObject.IsInstanceValid(leftMat)) leftMat.AlbedoTexture = null;
        if (rightMat != null && GodotObject.IsInstanceValid(rightMat)) rightMat.AlbedoTexture = null;
        if (topMat != null && GodotObject.IsInstanceValid(topMat)) topMat.AlbedoTexture = null;
        if (viewport != null && GodotObject.IsInstanceValid(viewport))
        {
            viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            viewport.World3D = null;
        }
        cubeMesh?.Dispose();
        leftMat?.Dispose();
        rightMat?.Dispose();
        topMat?.Dispose();
        bevelMat?.Dispose();
        cubeMesh = null;
        leftMat = null;
        rightMat = null;
        topMat = null;
        bevelMat = null;
    }

    void ApplyMotion(double t)
    {
        var sample = StartupCubePose.SampleMotion(t);
        pivot.Position = new Vector3(0f, sample.BobY, 0f);
        pivot.Rotation = new Vector3(sample.PitchDeltaRadians, sample.YawDeltaRadians, 0f);
    }

    internal void UpdateLayoutIfNeeded()
    {
        var sz = Size;
        if (sz.X <= 0f || sz.Y <= 0f) return;

        float scale = 1f;
        var rootVp = GetViewport();
        if (rootVp != null)
        {
            var xf = rootVp.GetFinalTransform();
            scale = MathF.Max(xf.X.Length(), xf.Y.Length());
            scale *= GetGlobalTransform().Scale.X;   // StartupBackdrop.FitTo
            if (scale <= 0f) scale = 1f;
        }

        if (sz == lastControlSize && MathF.Abs(scale - lastScale) < 0.001f)
            return;

        lastControlSize = sz;
        lastScale = scale;

        var box = StartupCubePose.ComputeBox(sz.X, sz.Y);
        viewRect.Position = new Vector2(box.X, box.Y);
        viewRect.Size = new Vector2(box.Size, box.Size);

        int px = Math.Clamp((int)MathF.Round(box.Size * scale), MinViewportPx, MaxViewportPx);
        if (viewport.Size.X != px || viewport.Size.Y != px)
            viewport.Size = new Vector2I(px, px);
    }

    static StandardMaterial3D MakeFaceMaterial(Texture2D texture) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        AlbedoTexture = texture,
        TextureRepeat = false,
        TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        CullMode = BaseMaterial3D.CullModeEnum.Back,
    };

    static StandardMaterial3D MakeBevelMaterial() => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        VertexColorUseAsAlbedo = true,
        CullMode = BaseMaterial3D.CullModeEnum.Back,
    };

    /// <summary>
    /// Builds one single bevelled unit cube ArrayMesh spanning [-0.5, +0.5]^3 with 4 surfaces:
    /// 0 = left/back M (+Z, -Z), 1 = right/back S (+X, -X), 2 = top/bottom 2 (+Y, -Y), 3 = micro-bevel edges/corners.
    /// Winding is clockwise when viewed from outside (Godot front-face convention).
    /// </summary>
    static ArrayMesh BuildCubeMesh(Material mLeft, Material mRight, Material mTop, Material mBevel)
    {
        const float h = 0.5f;
        const float i = h - Bevel;

        var mesh = new ArrayMesh();

        // Surface 0: Left face (+Z, M) and opposite back face (-Z)
        AddFaceSurface(mesh, mLeft,
            // +Z (left visible face in isometric view)
            new Vector3(-i, +i, +h), new Vector3(+i, +i, +h), new Vector3(+i, -i, +h), new Vector3(-i, -i, +h), Vector3.Back,
            // -Z (back face)
            new Vector3(+i, +i, -h), new Vector3(-i, +i, -h), new Vector3(-i, -i, -h), new Vector3(+i, -i, -h), Vector3.Forward);

        // Surface 1: Right face (+X, S) and opposite back face (-X)
        AddFaceSurface(mesh, mRight,
            // +X (right visible face in isometric view)
            new Vector3(+h, +i, +i), new Vector3(+h, +i, -i), new Vector3(+h, -i, -i), new Vector3(+h, -i, +i), Vector3.Right,
            // -X (back face)
            new Vector3(-h, +i, -i), new Vector3(-h, +i, +i), new Vector3(-h, -i, +i), new Vector3(-h, -i, -i), Vector3.Left);

        // Surface 2: Top face (+Y, 2 oriented per ms2-cover.svg) and bottom face (-Y)
        AddFaceSurface(mesh, mTop,
            // +Y (top visible face: UV(0,0)->(-i,+h,+i) left-top, UV(1,0)->(-i,+h,-i) top, UV(1,1)->(+i,+h,-i) right-top, UV(0,1)->(+i,+h,+i) center)
            new Vector3(-i, +h, +i), new Vector3(-i, +h, -i), new Vector3(+i, +h, -i), new Vector3(+i, +h, +i), Vector3.Up,
            // -Y (bottom face)
            new Vector3(-i, -h, -i), new Vector3(-i, -h, +i), new Vector3(+i, -h, +i), new Vector3(+i, -h, -i), Vector3.Down);

        // Surface 3: Subtle chamfered edges and corners matching the splash's white top-front ridge and warm brown rim
        AddBevelSurface(mesh, mBevel, h, i);

        return mesh;
    }

    static void AddFaceSurface(
        ArrayMesh mesh, Material mat,
        Vector3 a0, Vector3 a1, Vector3 a2, Vector3 a3, Vector3 nA,
        Vector3 b0, Vector3 b1, Vector3 b2, Vector3 b3, Vector3 nB)
    {
        var verts = new[] { a0, a1, a2, a0, a2, a3, b0, b1, b2, b0, b2, b3 };
        var norms = new[] { nA, nA, nA, nA, nA, nA, nB, nB, nB, nB, nB, nB };
        var uv0 = new Vector2(0f, 0f);
        var uv1 = new Vector2(1f, 0f);
        var uv2 = new Vector2(1f, 1f);
        var uv3 = new Vector2(0f, 1f);
        var uvs = new[] { uv0, uv1, uv2, uv0, uv2, uv3, uv0, uv1, uv2, uv0, uv2, uv3 };

        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = norms;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;

        int idx = mesh.GetSurfaceCount();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(idx, mat);
    }

    static void AddBevelSurface(ArrayMesh mesh, Material mat, float h, float i)
    {
        var verts = new Vector3[12 * 6 + 8 * 3];
        var norms = new Vector3[verts.Length];
        var cols = new Color[verts.Length];
        int k = 0;

        void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 n, Color c)
        {
            verts[k] = p0; norms[k] = n; cols[k] = c; k++;
            verts[k] = p1; norms[k] = n; cols[k] = c; k++;
            verts[k] = p2; norms[k] = n; cols[k] = c; k++;
            verts[k] = p0; norms[k] = n; cols[k] = c; k++;
            verts[k] = p2; norms[k] = n; cols[k] = c; k++;
            verts[k] = p3; norms[k] = n; cols[k] = c; k++;
        }

        void Tri(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 n, Color c)
        {
            verts[k] = p0; norms[k] = n; cols[k] = c; k++;
            verts[k] = p1; norms[k] = n; cols[k] = c; k++;
            verts[k] = p2; norms[k] = n; cols[k] = c; k++;
        }

        // Colors tuned to match ms2-cover.svg strokes: white front-top ridges, soft seam between M and S, warm dark rim
        var topFrontRidge = new Color(1.00f, 0.98f, 0.96f, 1f);
        var topOuterRim = new Color(0.75f, 0.45f, 0.28f, 1f);
        var frontVerticalSeam = new Color(0.87f, 0.67f, 0.51f, 1f);
        var sideOuterRim = new Color(0.72f, 0.39f, 0.22f, 1f);
        var bottomRim = new Color(0.65f, 0.33f, 0.17f, 1f);

        // 4 top edges (clockwise viewed from outside)
        Quad(new(-i, +h, +i), new(+i, +h, +i), new(+i, +i, +h), new(-i, +i, +h), new Vector3(0, 1, 1).Normalized(), topFrontRidge);   // +Y/+Z (front-left ridge)
        Quad(new(+i, +h, +i), new(+i, +h, -i), new(+h, +i, -i), new(+h, +i, +i), new Vector3(1, 1, 0).Normalized(), topFrontRidge);   // +Y/+X (front-right ridge)
        Quad(new(+i, +h, -i), new(-i, +h, -i), new(-i, +i, -h), new(+i, +i, -h), new Vector3(0, 1, -1).Normalized(), topOuterRim);    // +Y/-Z (back-right outer)
        Quad(new(-i, +h, -i), new(-i, +h, +i), new(-h, +i, +i), new(-h, +i, -i), new Vector3(-1, 1, 0).Normalized(), topOuterRim);    // +Y/-X (back-left outer)

        // 4 vertical edges
        Quad(new(+i, +i, +h), new(+h, +i, +i), new(+h, -i, +i), new(+i, -i, +h), new Vector3(1, 0, 1).Normalized(), frontVerticalSeam); // +Z/+X (center vertical)
        Quad(new(+h, +i, -i), new(+i, +i, -h), new(+i, -i, -h), new(+h, -i, -i), new Vector3(1, 0, -1).Normalized(), sideOuterRim);     // +X/-Z (right outer)
        Quad(new(-i, +i, -h), new(-h, +i, -i), new(-h, -i, -i), new(-i, -i, -h), new Vector3(-1, 0, -1).Normalized(), sideOuterRim);    // -Z/-X (back)
        Quad(new(-h, +i, +i), new(-i, +i, +h), new(-i, -i, +h), new(-h, -i, +i), new Vector3(-1, 0, 1).Normalized(), sideOuterRim);     // -X/+Z (left outer)

        // 4 bottom edges
        Quad(new(-i, -i, +h), new(+i, -i, +h), new(+i, -h, +i), new(-i, -h, +i), new Vector3(0, -1, 1).Normalized(), bottomRim);      // -Y/+Z (front-left bottom)
        Quad(new(+h, -i, +i), new(+h, -i, -i), new(+i, -h, -i), new(+i, -h, +i), new Vector3(1, -1, 0).Normalized(), bottomRim);      // -Y/+X (front-right bottom)
        Quad(new(+i, -i, -h), new(-i, -i, -h), new(-i, -h, -i), new(+i, -h, -i), new Vector3(0, -1, -1).Normalized(), bottomRim);     // -Y/-Z
        Quad(new(-h, -i, -i), new(-h, -i, +i), new(-i, -h, +i), new(-i, -h, -i), new Vector3(-1, -1, 0).Normalized(), bottomRim);     // -Y/-X

        // 8 corners
        Tri(new(+i, +h, +i), new(+h, +i, +i), new(+i, +i, +h), new Vector3(1, 1, 1).Normalized(), topFrontRidge);
        Tri(new(+i, +h, -i), new(+i, +i, -h), new(+h, +i, -i), new Vector3(1, 1, -1).Normalized(), topOuterRim);
        Tri(new(-i, +h, -i), new(-h, +i, -i), new(-i, +i, -h), new Vector3(-1, 1, -1).Normalized(), topOuterRim);
        Tri(new(-i, +h, +i), new(-i, +i, +h), new(-h, +i, +i), new Vector3(-1, 1, 1).Normalized(), topOuterRim);

        Tri(new(+i, -h, +i), new(+i, -i, +h), new(+h, -i, +i), new Vector3(1, -1, 1).Normalized(), bottomRim);
        Tri(new(+i, -h, -i), new(+h, -i, -i), new(+i, -i, -h), new Vector3(1, -1, -1).Normalized(), bottomRim);
        Tri(new(-i, -h, -i), new(-i, -i, -h), new(-h, -i, -i), new Vector3(-1, -1, -1).Normalized(), bottomRim);
        Tri(new(-i, -h, +i), new(-h, -i, +i), new(-i, -i, +h), new Vector3(-1, -1, 1).Normalized(), bottomRim);

        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = norms;
        arrays[(int)Mesh.ArrayType.Color] = cols;

        int idx = mesh.GetSurfaceCount();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(idx, mat);
    }
}
