using Ms2.Formats.Nif;

namespace Ms2.Formats.Model;

/// <summary>
/// A bounding volume of a NiCollisionData, in the space of the object that carries it, or in the world after
/// <see cref="In"/>. The tests are the engine's for two objects that stand still: NiBoundingVolume::TestIntersect and
/// NiCollisionUtils::BoundingVolumeTestIntersect with both velocities 0 and time 0. Touching counts as a hit in all of them.
/// </summary>
public sealed class CollisionShape
{
    public enum Kind { Sphere = 0, Box = 1, Capsule = 2, Union = 4, HalfSpace = 5 }

    public Kind Type { get; private init; }
    public Vec3 Center { get; private init; }
    /// <summary>Sphere and capsule.</summary>
    public double Radius { get; private init; }
    /// <summary>The box's three axes; the capsule's axis is the first.</summary>
    public Vec3[] Axes { get; private init; } = Array.Empty<Vec3>();
    /// <summary>The box's half sizes; the capsule's half length is the first.</summary>
    public double[] Extents { get; private init; } = Array.Empty<double>();
    public CollisionShape[] Members { get; private init; } = Array.Empty<CollisionShape>();

    public static CollisionShape Sphere(Vec3 center, double radius) => new() { Type = Kind.Sphere, Center = center, Radius = radius };
    public static CollisionShape Box(Vec3 center, Vec3[] axes, double[] extents) => new() { Type = Kind.Box, Center = center, Axes = axes, Extents = extents };
    /// <summary>NiCapsuleBV::CalculateCapsule: the segment is center +- extent * axis.</summary>
    public static CollisionShape Capsule(Vec3 center, Vec3 axis, double extent, double radius) =>
        new() { Type = Kind.Capsule, Center = center, Axes = new[] { axis }, Extents = new[] { extent }, Radius = radius };
    public static CollisionShape Union(params CollisionShape[] members) => new() { Type = Kind.Union, Members = members };

    /// <summary>
    /// A nif "BoundingVolume", or null for a kind this class cannot test (a half space; none of the hats and tails has one).
    /// A union drops such members.
    /// </summary>
    public static CollisionShape Read(NifStruct bv)
    {
        switch ((Kind)bv.Int("Collision Type"))
        {
            case Kind.Sphere:
            {
                var s = bv.Struct("Sphere");
                return Sphere(V(s.Struct("Center")), s.Float("Radius"));
            }
            case Kind.Box:
            {
                var b = bv.Struct("Box");
                var e = V(b.Struct("Extent"));
                return Box(V(b.Struct("Center")), b.Structs("Axis").Select(V).ToArray(), new[] { e.X, e.Y, e.Z });
            }
            case Kind.Capsule:
            {
                // nif.xml calls the axis "Origin" (NiCapsuleBV::LoadBinary, NiCapsuleBV.cpp:492-501)
                var c = bv.Struct("Capsule");
                return Capsule(V(c.Struct("Center")), V(c.Struct("Origin")), c.Float("Extent"), c.Float("Radius"));
            }
            case Kind.Union:
                return Union(bv.Struct("Union BV").Structs("Bounding Volumes").Select(Read).Where(x => x != null).ToArray());
            default:
                return null;
        }
        static Vec3 V(NifStruct v) => new(v.Float("x"), v.Float("y"), v.Float("z"));
    }

    /// <summary>UpdateWorldData of each kind (NiBoxBV.cpp:60-77, NiCapsuleBV.cpp:80-95): the centre goes through the whole
    /// transform, the axes turn, the sizes scale.</summary>
    public CollisionShape In(Xform world)
    {
        if (Type == Kind.Union) return Union(Array.ConvertAll(Members, m => m.In(world)));
        return new()
        {
            Type = Type, Center = world.Apply(Center), Radius = Radius * world.S,
            Axes = Array.ConvertAll(Axes, a => Turn(world, a)), Extents = Array.ConvertAll(Extents, e => e * world.S),
        };
    }

    static Vec3 Turn(Xform w, Vec3 v) => new(
        w.R[0] * v.X + w.R[1] * v.Y + w.R[2] * v.Z,
        w.R[3] * v.X + w.R[4] * v.Y + w.R[5] * v.Z,
        w.R[6] * v.X + w.R[7] * v.Y + w.R[8] * v.Z);

    /// <summary>Two world volumes. A union hits when a member does (NiUnionBV), so an empty one never hits.</summary>
    public static bool Touch(CollisionShape a, CollisionShape b)
    {
        if (a.Type == Kind.Union) { foreach (var m in a.Members) if (Touch(m, b)) return true; return false; }
        if (b.Type == Kind.Union) { foreach (var m in b.Members) if (Touch(a, m)) return true; return false; }
        if (a.Type > b.Type) (a, b) = (b, a);
        double r = a.Radius + b.Radius;
        return (a.Type, b.Type) switch
        {
            (Kind.Sphere, Kind.Sphere) => Len2(a.Center - b.Center) <= r * r,
            (Kind.Sphere, Kind.Box) => PointBox2(a.Center, b) <= a.Radius * a.Radius,
            (Kind.Sphere, Kind.Capsule) => PointSegment2(a.Center, b.From, b.To) <= r * r,
            (Kind.Box, Kind.Box) => BoxBox(a, b),
            (Kind.Box, Kind.Capsule) => SegmentBox2(b.From, b.To, a) <= b.Radius * b.Radius,
            (Kind.Capsule, Kind.Capsule) => SegmentSegment2(a.From, a.To, b.From, b.To) <= r * r,
            _ => false,
        };
    }

    /// <summary>A world volume and a world triangle.</summary>
    public bool Touches(Vec3 p0, Vec3 p1, Vec3 p2)
    {
        switch (Type)
        {
            case Kind.Sphere: return PointTriangle2(Center, p0, p1, p2) <= Radius * Radius;
            case Kind.Box: return BoxTriangle(p0, p1, p2);
            case Kind.Capsule:
            {
                // the quick out of NiCapsuleBV's triangle test: the plane is further from the centre than the longer of the two
                // sizes. A capsule can reach further than that (extent + radius), so a tip through the triangle can be missed:
                // the engine's own shortcoming, kept.
                var n = Cross(p1 - p0, p2 - p0);
                double far = Math.Max(Extents[0], Radius), d = Dot(n, Center) - Dot(n, p0);
                if (d * d > Len2(n) * far * far) return false;
                return SegmentTriangle2(From, To, p0, p1, p2) <= Radius * Radius;
            }
            case Kind.Union:
                foreach (var m in Members) if (m.Touches(p0, p1, p2)) return true;
                return false;
            default: return false;
        }
    }

    Vec3 From => Center - Axes[0] * Extents[0];
    Vec3 To => Center + Axes[0] * Extents[0];

    // ---- separating axes: apart only when strictly apart

    static bool BoxBox(CollisionShape a, CollisionShape b)
    {
        var d = b.Center - a.Center;
        for (int i = 0; i < 3; i++) if (Apart(a.Axes[i]) || Apart(b.Axes[i])) return false;
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) if (Apart(Cross(a.Axes[i], b.Axes[j]))) return false;
        return true;
        bool Apart(Vec3 n) => Math.Abs(Dot(n, d)) > a.Reach(n) + b.Reach(n);
    }

    double Reach(Vec3 n)
    {
        double r = 0;
        for (int i = 0; i < 3; i++) r += Extents[i] * Math.Abs(Dot(Axes[i], n));
        return r;
    }

    bool BoxTriangle(Vec3 p0, Vec3 p1, Vec3 p2)
    {
        Vec3 d0 = p0 - Center, d1 = p1 - Center, d2 = p2 - Center, e0 = p1 - p0, e1 = p2 - p0, e2 = e1 - e0;
        if (Apart(Cross(e0, e1))) return false;
        for (int i = 0; i < 3; i++) if (Apart(Axes[i])) return false;
        for (int i = 0; i < 3; i++)
            if (Apart(Cross(Axes[i], e0)) || Apart(Cross(Axes[i], e1)) || Apart(Cross(Axes[i], e2))) return false;
        return true;
        bool Apart(Vec3 n)
        {
            double a = Dot(n, d0), b = Dot(n, d1), c = Dot(n, d2), r = Reach(n);
            return Math.Min(a, Math.Min(b, c)) > r || Math.Max(a, Math.Max(b, c)) < -r;
        }
    }

    /// <summary>NiTriIntersect::Test of two triangles that stand still (NiTriIntersect.cpp:51-101): both normals, then the nine
    /// edge pairs, or for (nearly) parallel ones each normal with the edges of its own triangle. "Parallel" is the engine's
    /// absolute limit on the unscaled cross product.</summary>
    public static bool TrianglesTouch(Vec3 p0, Vec3 p1, Vec3 p2, Vec3 q0, Vec3 q1, Vec3 q2)
    {
        Vec3 e0 = p1 - p0, e1 = p2 - p0, f0 = q1 - q0, f1 = q2 - q0;
        Vec3 n = Cross(e0, e1), m = Cross(f0, f1);
        if (Apart(n) || Apart(m)) return false;
        Vec3 e2 = e1 - e0, f2 = f1 - f0;
        if (Len2(Cross(n, m)) > 1e-05)
            return !(Apart(Cross(e0, f0)) || Apart(Cross(e0, f1)) || Apart(Cross(e0, f2))
                || Apart(Cross(e1, f0)) || Apart(Cross(e1, f1)) || Apart(Cross(e1, f2))
                || Apart(Cross(e2, f0)) || Apart(Cross(e2, f1)) || Apart(Cross(e2, f2)));
        return !(Apart(Cross(m, f0)) || Apart(Cross(m, f1)) || Apart(Cross(m, f2))
            || Apart(Cross(n, e0)) || Apart(Cross(n, e1)) || Apart(Cross(n, e2)));

        // relative to p0, so that a plane's own three points stay equal
        bool Apart(Vec3 a)
        {
            double u1 = Dot(a, e0), u2 = Dot(a, e1), v0 = Dot(a, q0 - p0), v1 = v0 + Dot(a, f0), v2 = v0 + Dot(a, f1);
            return Math.Max(0, Math.Max(u1, u2)) < Math.Min(v0, Math.Min(v1, v2))
                || Math.Max(v0, Math.Max(v1, v2)) < Math.Min(0, Math.Min(u1, u2));
        }
    }

    // ---- squared distances

    static double PointBox2(Vec3 p, CollisionShape box)
    {
        var d = p - box.Center;
        double o = 0;
        for (int i = 0; i < 3; i++)
        {
            double over = Math.Abs(Dot(d, box.Axes[i])) - box.Extents[i];
            if (over > 0) o += over * over;
        }
        return o;
    }

    static double PointSegment2(Vec3 p, Vec3 a, Vec3 b)
    {
        Vec3 d = b - a;
        double l = Len2(d), t = l > 0 ? Math.Clamp(Dot(p - a, d) / l, 0, 1) : 0;
        return Len2(p - (a + d * t));
    }

    static double SegmentSegment2(Vec3 a0, Vec3 a1, Vec3 b0, Vec3 b1)
    {
        double o = Math.Min(Math.Min(PointSegment2(a0, b0, b1), PointSegment2(a1, b0, b1)),
            Math.Min(PointSegment2(b0, a0, a1), PointSegment2(b1, a0, a1)));
        // the closest points of the two lines, when they lie inside both segments
        Vec3 u = a1 - a0, v = b1 - b0, w = a0 - b0;
        double a = Len2(u), b = Dot(u, v), c = Len2(v), d = Dot(u, w), e = Dot(v, w), det = a * c - b * b;
        if (det <= 1e-12 * a * c) return o;
        double s = (b * e - c * d) / det, t = (a * e - b * d) / det;
        return s is >= 0 and <= 1 && t is >= 0 and <= 1 ? Math.Min(o, Len2(w + u * s - v * t)) : o;
    }

    static double PointTriangle2(Vec3 p, Vec3 a, Vec3 b, Vec3 c)
    {
        double o = Math.Min(PointSegment2(p, a, b), Math.Min(PointSegment2(p, b, c), PointSegment2(p, c, a)));
        var n = Cross(b - a, c - a);
        double l = Len2(n);
        if (l <= 0 || !Over(p, a, b, c, n)) return o;
        double h = Dot(n, p - a);
        return Math.Min(o, h * h / l);
    }

    /// <summary>The point's foot on the triangle's plane lies in the triangle.</summary>
    static bool Over(Vec3 p, Vec3 a, Vec3 b, Vec3 c, Vec3 n) =>
        Dot(Cross(b - a, p - a), n) >= 0 && Dot(Cross(c - b, p - b), n) >= 0 && Dot(Cross(a - c, p - c), n) >= 0;

    static double SegmentTriangle2(Vec3 s0, Vec3 s1, Vec3 a, Vec3 b, Vec3 c)
    {
        var n = Cross(b - a, c - a);
        double h0 = Dot(n, s0 - a), h1 = Dot(n, s1 - a);
        if (h0 * h1 <= 0 && h0 != h1 && Over(s0 + (s1 - s0) * (h0 / (h0 - h1)), a, b, c, n)) return 0;
        double o = Math.Min(PointTriangle2(s0, a, b, c), PointTriangle2(s1, a, b, c));
        return Math.Min(o, Math.Min(SegmentSegment2(s0, s1, a, b), Math.Min(SegmentSegment2(s0, s1, b, c), SegmentSegment2(s0, s1, c, a))));
    }

    /// <summary>In the box's axes the distance is a sum of three convex pieces of the segment's parameter; it is a parabola
    /// between the parameters where an axis enters or leaves its slab.</summary>
    static double SegmentBox2(Vec3 s0, Vec3 s1, CollisionShape box)
    {
        Span<double> p = stackalloc double[3], d = stackalloc double[3], cut = stackalloc double[8];
        Vec3 o = s0 - box.Center, v = s1 - s0;
        int n = 0;
        cut[n++] = 0;
        for (int i = 0; i < 3; i++)
        {
            p[i] = Dot(o, box.Axes[i]);
            d[i] = Dot(v, box.Axes[i]);
            if (d[i] == 0) continue;
            double t0 = (-box.Extents[i] - p[i]) / d[i], t1 = (box.Extents[i] - p[i]) / d[i];
            if (t0 is > 0 and < 1) cut[n++] = t0;
            if (t1 is > 0 and < 1) cut[n++] = t1;
        }
        cut[n++] = 1;
        cut[..n].Sort();
        double best = double.MaxValue;
        for (int k = 0; k + 1 < n; k++)
        {
            double mid = (cut[k] + cut[k + 1]) / 2, a = 0, b = 0, c = 0;
            for (int i = 0; i < 3; i++)
            {
                double at = p[i] + d[i] * mid;
                if (Math.Abs(at) <= box.Extents[i]) continue;
                double q = p[i] - Math.CopySign(box.Extents[i], at);
                a += d[i] * d[i]; b += d[i] * q; c += q * q;
            }
            double t = a > 0 ? Math.Clamp(-b / a, cut[k], cut[k + 1]) : cut[k];
            best = Math.Min(best, a * t * t + 2 * b * t + c);
        }
        return best;
    }

    static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    static double Len2(Vec3 a) => Dot(a, a);
    static Vec3 Cross(Vec3 a, Vec3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
}
