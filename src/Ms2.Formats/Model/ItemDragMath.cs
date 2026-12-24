namespace Ms2.Formats.Model;

/// <summary>
/// The maths of the item controllers' drags on the avatar (CCapRotationController, caprotationcontroller.cpp;
/// CItemCustomizeController, itemcustomizecontroller_1.cpp). Everything here is in the body skeleton's space (file axes, z up,
/// the body not turned): the client works in the world and turns the directions back by the player's yaw
/// (MakeZRotation(yaw) * v, caprotationcontroller.cpp:236-246), which gives the same vectors.
/// </summary>
public static class ItemDragMath
{
    const double Pi = 3.1415927f;

    public static double Length(Vec3 v) => Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);

    /// <summary>NiPoint3::Unitize: a vector shorter than 1e-6 becomes zero.</summary>
    public static Vec3 Unit(Vec3 v)
    {
        double n = Length(v);
        return n > 1e-6 ? v * (1 / n) : default;
    }

    public static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    public static Vec3 Cross(Vec3 a, Vec3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    static double[] Mul(double[] a, double[] b)
    {
        var o = new double[9];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                o[i * 3 + j] = a[i * 3] * b[j] + a[i * 3 + 1] * b[3 + j] + a[i * 3 + 2] * b[6 + j];
        return o;
    }

    static double[] Columns(Vec3 a, Vec3 b, Vec3 c) => new[] { a.X, b.X, c.X, a.Y, b.Y, c.Y, a.Z, b.Z, c.Z };

    /// <summary>
    /// Matrix3::ToEulerAnglesXYZ (Matrix3_Win32.cpp:938-971) in degrees, the angles <see cref="DummyWorld.EulerXyz"/> takes
    /// back: the inverse of FromEulerAnglesXYZ, with z 0 within 1e-3 rad of a quarter turn about y.
    /// </summary>
    public static (float X, float Y, float Z) ToEulerXyz(double[] m)
    {
        const double eps = 1e-3;
        double x, z, y = -Math.Asin(Math.Clamp(m[2], -1, 1));
        if (y < Math.PI / 2 - eps)
        {
            if (y > -Math.PI / 2 + eps) { x = Math.Atan2(m[5], m[8]); z = Math.Atan2(m[1], m[0]); }
            else { x = -Math.Atan2(m[3], m[4]); z = 0; }
        }
        else { x = Math.Atan2(m[3], m[4]); z = 0; }
        const double k = 180.0 / Pi;
        return ((float)(x * k), (float)(y * k), (float)(z * k));
    }

    /// <summary>CCapRotationController::WrapAngle (@0x140b02730, caprotationcontroller.cpp:544-551): one turn back into
    /// [-180, 180], then clamped to the model's limits.</summary>
    public static float WrapAngle(float degrees, float min, float max)
    {
        if (degrees < -180f) degrees += 360f;
        else if (degrees > 180f) degrees -= 360f;
        return degrees < min ? min : degrees > max ? max : degrees;   // efd::Clamp: no throw for a min over max
    }

    /// <summary>
    /// IntersectRaySphere (@0x14147a2a0, unit_14147a2a0.cpp:154): where the ray meets the sphere; a ray that passes beside it
    /// gives the sphere's point nearest to the ray, so a drag goes on past the hat's edge. False for a sphere behind the
    /// origin (the client then leaves the hit unset).
    /// </summary>
    public static bool RaySphere(Vec3 origin, Vec3 dir, Vec3 centre, double radius, out Vec3 hit)
    {
        hit = default;
        dir = Unit(dir);
        var to = centre - origin;
        double proj = Dot(to, dir), dist2 = Dot(to, to), r2 = radius * radius;
        if (proj < 0 && dist2 > r2) return false;
        double perp2 = dist2 - proj * proj;
        if (perp2 > r2)
        {
            var near = origin + dir * proj;
            hit = near + Unit(centre - near) * (Math.Sqrt(perp2) - radius);
            return true;
        }
        double half = Math.Sqrt(Math.Max(0, r2 - perp2));
        hit = origin + dir * (dist2 > r2 ? proj - half : proj + half);
        return true;
    }

    /// <summary>
    /// Where a ray meets a triangle whose drawn faces are the ones <paramref name="cull"/> leaves: the length along the ray and the
    /// corner weights of b and c. The corners run counter-clockwise seen from the front, as the files' do; with
    /// <see cref="FaceCull.Back"/> a triangle seen from behind is not met, as a pick render of the mesh leaves it out.
    /// </summary>
    public static bool RayTriangle(Vec3 origin, Vec3 dir, Vec3 a, Vec3 b, Vec3 c, FaceCull cull, out double t, out double u, out double v)
    {
        t = u = v = 0;
        Vec3 ab = b - a, ac = c - a, pt = Cross(dir, ac);
        double det = Dot(ab, pt);   // positive where the ray comes from the front
        if (Math.Abs(det) < 1e-9 || cull == FaceCull.Back && det < 0 || cull == FaceCull.Front && det > 0) return false;
        double inv = 1 / det;
        var s = origin - a;
        u = Dot(s, pt) * inv;
        if (u < 0 || u > 1) return false;
        var q = Cross(s, ab);
        v = Dot(dir, q) * inv;
        if (v < 0 || u + v > 1) return false;
        t = Dot(ac, q) * inv;
        return t > 0;
    }

    /// <summary>
    /// CCapRotationController::vfunc_31 (@0x140b00f20, :277-317), the free turn: the turn that takes the picked direction to the
    /// direction under the cursor, before the rotation the hat had, read back as x and y angles within the model's limits.
    /// The z angle stays (<paramref name="current"/>'s): the sideways drag of the right button turns it.
    /// </summary>
    public static (float X, float Y, float Z) FreeTurn(Vec3 picked, Vec3 now, double[] startRotation,
        (float X, float Y, float Z) current, (float X, float Y, float Z) min, (float X, float Y, float Z) max)
    {
        var axis = Unit(Cross(picked, now));
        double angle = Math.Acos(Math.Clamp(Dot(picked, now), -1, 1));   // SafeAcos (:554)
        double c = Math.Cos(angle / 2), s = Math.Sin(angle / 2);
        // no axis (the same direction): the client's quaternion (cos, 0, 0, 0) is the identity there too
        var turn = axis == default ? new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 } : new Quat(c, axis.X * s, axis.Y * s, axis.Z * s).ToMatrix();
        var e = ToEulerXyz(Mul(turn, startRotation));
        return (WrapAngle(e.X, min.X, max.X), WrapAngle(e.Y, min.Y, max.Y), current.Z);
    }

    /// <summary>
    /// CCapRotationController::vfunc_32 (@0x140b01310, :320-384), the free place of a hat that sits on the hair: its z axis along
    /// the surface's normal, x up the surface and the root at the picked point. The matrix is (normal, side, up) times
    /// FromEulerAnglesYXZ(pi/2, pi, 0), which is (up, -side, normal). Null for a point straight above or below, where the
    /// normal gives no side (the client writes a matrix with zero columns there).
    /// </summary>
    public static Xform? PlaceOnSurface(Vec3 hit, Vec3 normal)
    {
        var n = Unit(normal);
        var side = Unit(Cross(n, new Vec3(0, 0, 1))) * -1;
        if (n == default || side == default) return null;
        var up = Unit(Cross(n, side));
        return new Xform(hit, Columns(up, side * -1, n), 1);
    }

    /// <summary>
    /// CPonyTailController::vfunc_32 (@0x141693210, ponytailphysxhelper.cpp:582-703), a pony part put at a point of the hair by its
    /// zalign: 1 looks along the normal (<see cref="LookAt"/> and a quarter turn more); any other stands on the surface with x
    /// along the normal, y across it and z up, and 2 with <paramref name="turned"/> is that half a turn about its z. Null where the
    /// normal points straight up or down and gives no side (the client writes a matrix with zero columns there).
    /// </summary>
    public static Xform? PlacePony(Vec3 hit, Vec3 normal, int zalign, bool turned)
    {
        if (zalign == 1)
        {
            var e = LookAt(hit, hit + normal * 10);
            return new Xform(hit, DummyWorld.EulerXyz(e.X, e.Y, e.Z + 90f), 1);
        }
        var n = Unit(normal);
        var side = Unit(Cross(n, new Vec3(0, 0, 1))) * -1;
        if (n == default || side == default) return null;
        var up = Unit(Cross(n, side));
        return zalign == 2 && turned ? new Xform(hit, Columns(n * -1, side * -1, up), 1) : new Xform(hit, Columns(n, side, up), 1);
    }

    /// <summary>FUN_140a0b080 (@0x140a0b080, beameffect.cpp:208-220): the Euler angles, in degrees, of the matrix whose columns are
    /// the way from <paramref name="start"/> to <paramref name="end"/>, its cross with the up axis and the up axis (none of them
    /// made a unit vector), with a quarter turn on z.</summary>
    public static (float X, float Y, float Z) LookAt(Vec3 end, Vec3 start)
    {
        var up = new Vec3(0, 0, 1);
        var forward = end - start;
        var e = ToEulerXyz(Columns(forward, Cross(forward, up), up));
        return (e.X, e.Y, e.Z + 90f);
    }

    /// <summary>CPonyTailController::MirrorPoint (@0x141695bc0) across the plane through the middle of the body: the body looks along
    /// y in its skeleton's space, so the side is x.</summary>
    public static Vec3 Mirror(Vec3 p) => new(-p.X, p.Y, p.Z);
}
