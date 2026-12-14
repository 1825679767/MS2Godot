using Godot;
using Ms2.Ui;

namespace Ms2Godot.Net;

/// <summary>
/// The sight range's war fog mesh (CWarFogEffect, warfogeffect.cpp): <see cref="WarFogRing"/>'s 192 vertices and 252
/// triangles as one surface. BuildMesh (:136-192) makes it black with the vertex alpha (NiVertexColorProperty SOURCE_EMISSIVE,
/// LIGHTING_E: the vertex color is the whole color), alpha blended without the alpha test, and without the depth test or
/// write unless the ring is fitted (a NiZBufferProperty only then, :169-174; the effect root has none, so a fitted ring keeps
/// Gamebryo's default test and write). The client's triangles wind counter-clockwise seen from above, the side its default
/// cull draws; Godot draws the clockwise side, so each triangle is laid reversed and the back is culled the same way.
/// The surface is made once per build; a refit writes the positions in place (one vertex region update and the box), so
/// a frame costs the translation only, and a fitted ring's refit costs 64 rays and two engine calls.
/// </summary>
public sealed partial class WarFog : MeshInstance3D
{
    static readonly StringName NodeName = "WarFog";
    readonly ArrayMesh mesh = new();
    readonly StandardMaterial3D material = new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        VertexColorUseAsAlbedo = true,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        CullMode = BaseMaterial3D.CullModeEnum.Back,
        AlbedoColor = Colors.White,
    };
    readonly WarFogRing ring = new();
    readonly Vector3[] at = new Vector3[WarFogRing.VertexCount];
    readonly Color[] colors = new Color[WarFogRing.VertexCount];
    readonly int[] tri = new int[WarFogRing.TriangleCount * 3];
    byte[] vertices;
    int vertexStride;

    /// <summary>Surfaces made (one per build) and refits laid; for the tests.</summary>
    public int Built { get; private set; }
    public int Refits { get; private set; }
    public WarFogRing Ring => ring;

    public WarFog()
    {
        Name = NodeName;
        TopLevel = true;
        CastShadow = ShadowCastingSetting.Off;
        Mesh = mesh;
        var t = WarFogRing.Triangles;
        for (int i = 0; i < t.Length; i += 3)
        {
            tri[i] = t[i]; tri[i + 1] = t[i + 2]; tri[i + 2] = t[i + 1];   // reversed: godot's front is clockwise
        }
    }

    /// <summary>
    /// FUN_141bd6810's two calls (worldservice_1.cpp:7814-7816): FUN_141b73530 with the property and the viewer point
    /// <paramref name="viewer"/> (client space), then SetVisible(<paramref name="closeEnough"/>) (SetAppCulled(!b), :67-74).
    /// </summary>
    public void Update(float range, bool flag24, byte alphaPercent, bool fitted, System.Numerics.Vector3 viewer, bool closeEnough,
        uint now, WarFogRing.RayCast ray)
    {
        int changed = ring.Update(range, flag24, alphaPercent * 0.01f, fitted, viewer, now, ray);
        if (changed == 2) Make();
        else if (changed == 1) Lay();
        var c = ring.Center;
        Position = new Vector3(c.X, c.Z, -c.Y);
        Visible = closeEnough;
    }

    /// <summary>BuildMesh: a new surface at the ring's range and alpha, and the depth state of its flag.</summary>
    void Make()
    {
        for (int i = 0; i < at.Length; i++)
        {
            var p = ring.Positions[i];
            at[i] = new Vector3(p.X, p.Z, -p.Y);
            colors[i] = new Color(0f, 0f, 0f, ring.Alphas[i]);
        }
        mesh.ClearSurfaces();
        using (var arrays = new Godot.Collections.Array())
        {
            arrays.Resize((int)Godot.Mesh.ArrayType.Max);
            arrays[(int)Godot.Mesh.ArrayType.Vertex] = at;
            arrays[(int)Godot.Mesh.ArrayType.Color] = colors;
            arrays[(int)Godot.Mesh.ArrayType.Index] = tri;
            mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
        }
        var format = (RenderingServer.ArrayFormat)mesh.SurfaceGetFormat(0);
        vertexStride = (int)RenderingServer.MeshSurfaceGetFormatVertexStride(format, WarFogRing.VertexCount);
        vertices ??= new byte[WarFogRing.VertexCount * vertexStride];
        material.NoDepthTest = !ring.Fitted;
        material.DepthDrawMode = ring.Fitted ? BaseMaterial3D.DepthDrawModeEnum.Always : BaseMaterial3D.DepthDrawModeEnum.Disabled;
        mesh.SurfaceSetMaterial(0, material);
        Bound();
        Built++;
    }

    /// <summary>The refit's inner and outer positions written in place, then UpdateBound (:111).</summary>
    void Lay()
    {
        if (vertices == null) return;
        var f = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(vertices.AsSpan()); // perf-ok: MemoryMarshal.Cast is a span view, not LINQ
        int step = vertexStride / 4;
        for (int i = 0, o = 0; i < WarFogRing.VertexCount; i++, o += step)
        {
            var p = ring.Positions[i];
            f[o] = p.X; f[o + 1] = p.Z; f[o + 2] = -p.Y;
        }
        mesh.SurfaceUpdateVertexRegion(0, 0, vertices);
        Bound();
        Refits++;
    }

    /// <summary>CMesh::UpdateBound (mesh.cpp:204-216): the box of every vertex, in godot space.</summary>
    void Bound()
    {
        var lo = ring.Positions[0];
        var up = lo;
        for (int i = 1; i < WarFogRing.VertexCount; i++)
        {
            lo = System.Numerics.Vector3.Min(lo, ring.Positions[i]); // perf-ok: System.Numerics.Vector3.Min/Max, not LINQ
            up = System.Numerics.Vector3.Max(up, ring.Positions[i]); // perf-ok: as above
        }
        mesh.CustomAabb = new Aabb(new Vector3(lo.X, lo.Z, -up.Y), new Vector3(up.X - lo.X, up.Z - lo.Z, up.Y - lo.Y));
    }
}
