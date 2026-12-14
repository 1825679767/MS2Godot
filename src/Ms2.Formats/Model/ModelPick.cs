using System.Numerics;
using System.Runtime.CompilerServices;

namespace Ms2.Formats.Model;

/// <summary>
/// The ray tests of the client's model pick (PerformPick with front-only triangles, NiPick and its SimpleSkin policy,
/// PickService.cpp:95-117, NiPick.cpp:97-118) over a <see cref="ModelMesh"/>'s own arrays, with no engine object. A mesh
/// with a CPU-readable POSITION stream (<see cref="ModelMesh.PositionReadable"/>) is tested triangle by triangle at its
/// world transform (FindIntersectionsMeshPosition, NiCollisionTraversals.cpp:2248-2330): one record per front triangle hit.
/// Only when that gives none, a skin's bone bounds at its bones' world transforms are tested (FindIntersectionsSkinnedMeshBounds,
/// :2332-2393): one record per mesh, at the nearest bone sphere. Nothing here allocates.
/// </summary>
public static class ModelPick
{
    /// <summary>
    /// NiCollisionUtils::IntersectTriangle (NiCollisionUtils.inl:73-155) with bCull true: the ray <paramref name="o"/> +
    /// r * <paramref name="d"/> meets the triangle's front side (the determinant edge1 . (d x edge2) at least 1e-5) at
    /// <paramref name="r"/> &gt;= 0 (to -1e-10).
    /// </summary>
    public static bool FrontTriangle(Vector3 o, Vector3 d, Vector3 v1, Vector3 v2, Vector3 v3, out float r)
    {
        const float tolerance = 1e-05f, epsilon = 1e-10f;
        r = 0;
        var e1 = v2 - v1;
        var e2 = v3 - v1;
        var pt = Vector3.Cross(d, e2);
        float det = Vector3.Dot(e1, pt);
        if (det < tolerance) return false;   // parallel or culled
        var ks = o - v1;
        float s = Vector3.Dot(ks, pt);
        if (s < -epsilon || s > det) return false;
        var q = Vector3.Cross(ks, e1);
        float t = Vector3.Dot(d, q);
        if (t < -epsilon || s + t > det) return false;
        float rr = Vector3.Dot(e2, q);
        if (rr < -epsilon) return false;
        r = rr * (1.0f / det);
        return true;
    }

    /// <summary>
    /// NiCollisionUtils::FindBoundIntersect (NiCollisionUtils.inl:24-49): the ray meets the sphere (its origin inside counts).
    /// The discriminant is taken as a r^2 - |d x diff|^2, as in <see cref="Sphere"/>: the client's b^2 - a c at range 2000
    /// differs two terms of about 4e6, and a small chunk sphere the ray runs through dead centre read as missed.
    /// </summary>
    public static bool Bound(Vector3 o, Vector3 d, Vector3 center, float radius)
    {
        var diff = o - center;
        float c = Vector3.Dot(diff, diff) - radius * radius;
        if (c <= 0f) return true;
        float b = Vector3.Dot(d, diff);
        if (b >= 0f) return false;
        return Vector3.Dot(d, d) * radius * radius >= Vector3.Cross(d, diff).LengthSquared();
    }

    /// <summary>
    /// NiCollisionUtils::FindRaySphereIntersectHelper (NiCollisionUtils.cpp:96-165): the ray's first point on the sphere at
    /// o + <paramref name="t"/> * d; an origin inside the sphere is the hit itself (t 0). False when the sphere is behind the
    /// origin or the ray passes it. The discriminant is taken as a r^2 - |d x diff|^2 (the client's b^2 - a c, its two
    /// terms each about |diff|^2: far down the ray, a few thousand units, their float difference is off by about one, a
    /// small sphere a unit off the ray read as hit).
    /// </summary>
    public static bool Sphere(Vector3 o, Vector3 d, Vector3 center, float radius, out float t)
    {
        t = 0;
        var diff = o - center;
        float c = Vector3.Dot(diff, diff) - radius * radius;
        if (c <= 0f) return true;
        float b = Vector3.Dot(diff, d);
        if (b >= 0f) return false;
        float a = Vector3.Dot(d, d);
        float discr = a * radius * radius - Vector3.Cross(d, diff).LengthSquared();
        if (discr < 0f) return false;
        t = (-b - MathF.Sqrt(discr)) / a;
        if (t < 0f) t = 0f;
        return true;
    }

    /// <summary>The triangles (in index order) each <see cref="ChunksOf"/> sphere holds.</summary>
    public const int ChunkTriangles = 32;

    static readonly ConditionalWeakTable<ModelMesh, float[]> chunks = new();

    /// <summary>
    /// The mesh-space bounding sphere (centre xyz, radius) of each run of <see cref="ChunkTriangles"/> triangles of
    /// <paramref name="m"/>, made once per mesh: <see cref="Triangles"/> tests a run's triangles only when the ray meets its
    /// sphere, so a pick reads few of a large mesh's triangles (the hits are the same).
    /// </summary>
    public static float[] ChunksOf(ModelMesh m) => chunks.GetValue(m, MakeChunks);

    static float[] MakeChunks(ModelMesh m)
    {
        var p = m.Positions;
        var ix = m.Indices;
        if (p == null || ix == null) return Array.Empty<float>();
        int tris = ix.Length / 3, n = (tris + ChunkTriangles - 1) / ChunkTriangles;
        var r = new float[n * 4];
        for (int c = 0; c < n; c++)
        {
            int k0 = c * ChunkTriangles * 3, k1 = Math.Min(ix.Length - ix.Length % 3, k0 + ChunkTriangles * 3);
            var lo = new Vector3(float.MaxValue);
            var hi = new Vector3(float.MinValue);
            for (int k = k0; k < k1; k++)
            {
                int a = ix[k] * 3;
                if ((uint)(a + 2) >= (uint)p.Length) continue;
                var v = new Vector3(p[a], p[a + 1], p[a + 2]);
                lo = Vector3.Min(lo, v);
                hi = Vector3.Max(hi, v);
            }
            var centre = lo.X <= hi.X ? (lo + hi) * 0.5f : Vector3.Zero;
            float rr = 0;
            for (int k = k0; k < k1; k++)
            {
                int a = ix[k] * 3;
                if ((uint)(a + 2) >= (uint)p.Length) continue;
                rr = MathF.Max(rr, Vector3.DistanceSquared(centre, new Vector3(p[a], p[a + 1], p[a + 2])));
            }
            r[c * 4] = centre.X; r[c * 4 + 1] = centre.Y; r[c * 4 + 2] = centre.Z;
            r[c * 4 + 3] = MathF.Sqrt(rr) * 1.0001f + 1e-4f;
        }
        return r;
    }

    /// <summary>
    /// The front triangle hits of <paramref name="m"/> placed at <paramref name="world"/> (a rotation, a uniform
    /// <paramref name="scale"/> and a move) into <paramref name="into"/>: the ray goes to the mesh's space as
    /// ConvertRayFromWorldToModel does (origin by the inverse, direction by the rotation alone), each hit's point back to
    /// world and its distance the model ray's parameter times the scale. Returns the number of hits; 0 when the mesh has no
    /// readable POSITION or the ray misses its world bound (FindIntersectionsRenderObject's early out). A run of triangles
    /// whose <see cref="ChunksOf"/> sphere the ray misses is skipped (none of them could be hit).
    /// </summary>
    public static int Triangles(ModelMesh m, in Matrix4x4 world, float scale, Vector3 o, Vector3 d, ref PickChoice into)
    {
        if (!m.PositionReadable || m.Positions == null || m.Indices == null || scale <= 0f) return 0;
        if (m.Bound is { Length: 4 } b
            && !Bound(o, d, Vector3.Transform(new Vector3(b[0], b[1], b[2]), world), b[3] * scale)) return 0;
        if (!Matrix4x4.Invert(world, out var inv)) return 0;
        var om = Vector3.Transform(o, inv);
        var dm = Vector3.TransformNormal(d, inv) * scale;
        var p = m.Positions;
        var ix = m.Indices;
        var ch = ChunksOf(m);
        int hits = 0;
        for (int k = 0; k + 2 < ix.Length; k += 3)
        {
            if (k % (ChunkTriangles * 3) == 0)
            {
                int q = k / (ChunkTriangles * 3) * 4;
                if (!Bound(om, dm, new Vector3(ch[q], ch[q + 1], ch[q + 2]), ch[q + 3])) { k += ChunkTriangles * 3 - 3; continue; }
            }
            int a = ix[k] * 3, c = ix[k + 1] * 3, e = ix[k + 2] * 3;
            if ((uint)(a + 2) >= (uint)p.Length || (uint)(c + 2) >= (uint)p.Length || (uint)(e + 2) >= (uint)p.Length) continue;
            if (!FrontTriangle(om, dm, new Vector3(p[a], p[a + 1], p[a + 2]), new Vector3(p[c], p[c + 1], p[c + 2]),
                    new Vector3(p[e], p[e + 1], p[e + 2]), out float r)) continue;
            into.Add(Vector3.Transform(om + r * dm, world), r * scale);
            hits++;
        }
        return hits;
    }
}

/// <summary>
/// GameObject::vfunc_38's choice over a pick's records (gameobject.cpp:800-836) without sorting them: the pick ran from
/// <see cref="Start"/> (the point less the direction times the range) and its records come sorted by distance. The result
/// starts as the first (nearest) record; among the records within <see cref="Range"/> of the start, the one nearest
/// <see cref="Point"/> replaces it (strictly nearer: of equals the earlier, the nearer to the start). With no record the
/// point stays. Range 0 thus takes the first record.
/// </summary>
public struct PickChoice
{
    public Vector3 Start, Point;
    public float Range;
    Vector3 first, best;
    float firstDistance, bestKey, bestDistance;
    bool any, inRange;

    public PickChoice(Vector3 start, Vector3 point, float range)
    {
        Start = start; Point = point; Range = range;
        first = best = default;
        firstDistance = bestKey = bestDistance = 0;
        any = inRange = false;
    }

    /// <summary>The records added so far.</summary>
    public int Count { get; private set; }

    /// <summary>One pick record: its point and its distance along the ray.</summary>
    public void Add(Vector3 point, float distance)
    {
        Count++;
        if (!any || distance < firstDistance) { first = point; firstDistance = distance; any = true; }
        if ((Start - point).Length() > Range) return;
        float key = (Point - point).Length();
        if (!inRange || key < bestKey || (key == bestKey && distance < bestDistance))
        {
            best = point; bestKey = key; bestDistance = distance; inRange = true;
        }
    }

    /// <summary>vfunc_38's return: true with the chosen record's point, false (the point itself) without a record.</summary>
    public readonly bool Result(out Vector3 point)
    {
        point = inRange ? best : any ? first : Point;
        return any;
    }
}
