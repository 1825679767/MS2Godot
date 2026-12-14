using System.Numerics;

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
    /// </summary>
    public static bool Bound(Vector3 o, Vector3 d, Vector3 center, float radius)
    {
        var diff = o - center;
        float c = Vector3.Dot(diff, diff) - radius * radius;
        if (c <= 0f) return true;
        float b = Vector3.Dot(d, diff);
        if (b >= 0f) return false;
        return b * b >= Vector3.Dot(d, d) * c;
    }

    /// <summary>
    /// NiCollisionUtils::FindRaySphereIntersectHelper (NiCollisionUtils.cpp:96-165): the ray's first point on the sphere at
    /// o + <paramref name="t"/> * d; an origin inside the sphere is the hit itself (t 0). False when the sphere is behind the
    /// origin or the ray passes it.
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
        float discr = b * b - c * a;
        if (discr < 0f) return false;
        t = (-b - MathF.Sqrt(discr)) / a;
        if (t < 0f) t = 0f;
        return true;
    }

    /// <summary>
    /// The front triangle hits of <paramref name="m"/> placed at <paramref name="world"/> (a rotation, a uniform
    /// <paramref name="scale"/> and a move) into <paramref name="into"/>: the ray goes to the mesh's space as
    /// ConvertRayFromWorldToModel does (origin by the inverse, direction by the rotation alone), each hit's point back to
    /// world and its distance the model ray's parameter times the scale. Returns the number of hits; 0 when the mesh has no
    /// readable POSITION or the ray misses its world bound (FindIntersectionsRenderObject's early out).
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
        int hits = 0;
        for (int k = 0; k + 2 < ix.Length; k += 3)
        {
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
