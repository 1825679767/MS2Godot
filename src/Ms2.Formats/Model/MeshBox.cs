namespace Ms2.Formats.Model;

/// <summary>
/// The box the engine makes around a mesh for its first look: NiBox::CreateFromData(NiMesh*) (NiBox.cpp:60-281) in the
/// client's single precision. It is not a tight box: the centre counts the first vertex twice, and the sizes start from
/// that vertex's plain coordinates instead of its place on the axes, so the box can be too big. A box that is too big only
/// costs a look at the box trees, but in the client's walk that look also ends the search, so the box is kept as it is.
/// </summary>
public static class MeshBox
{
    public static CollisionShape Of(float[] p, (int Start, int Count)[] submeshes)
    {
        int first = submeshes[0].Start * 3, total = 0;
        foreach (var s in submeshes) total += s.Count;
        Span<float> c = stackalloc float[3], lo = stackalloc float[3], hi = stackalloc float[3];
        for (int k = 0; k < 3; k++) c[k] = lo[k] = hi[k] = p[first + k];
        foreach (var (start, count) in submeshes)
        {
            for (int v = start; v < start + count; v++)
                for (int k = 0; k < 3; k++)
                {
                    float x = p[v * 3 + k];
                    c[k] += x;
                    if (x < lo[k]) lo[k] = x; else if (x > hi[k]) hi[k] = x;
                }
            for (int k = 0; k < 3; k++) c[k] /= total;
        }

        if (lo[0] == hi[0] || lo[1] == hi[1] || lo[2] == hi[2])        // flat: the plain box, around the mean
        {
            var half = new double[3];
            for (int k = 0; k < 3; k++) { half[k] = (hi[k] - lo[k]) * 0.5f; if (half[k] <= 0) half[k] = 0.1f; }
            return CollisionShape.Box(new Vec3(c[0], c[1], c[2]), new Vec3[] { new(1, 0, 0), new(0, 1, 0), new(0, 0, 1) }, half);
        }

        // the "covariance" is built from the centre alone
        var m = new float[3, 3];
        foreach (var (_, count) in submeshes)
            for (int r = 0; r < 3; r++) for (int k = r; k < 3; k++) m[r, k] += count * (c[r] * c[k]);
        m[1, 0] = m[0, 1]; m[2, 0] = m[0, 2]; m[2, 1] = m[1, 2];
        var axes = EigenVectors(m);

        Span<float> min = stackalloc float[3], max = stackalloc float[3];
        for (int k = 0; k < 3; k++) min[k] = max[k] = p[first + k] - c[k];
        foreach (var (start, count) in submeshes)
            for (int v = start; v < start + count; v++)
            {
                float x = p[v * 3] - c[0], y = p[v * 3 + 1] - c[1], z = p[v * 3 + 2] - c[2];
                for (int k = 0; k < 3; k++)
                {
                    float d = x * axes[k, 0] + y * axes[k, 1] + z * axes[k, 2];
                    if (d < min[k]) min[k] = d; else if (d > max[k]) max[k] = d;
                }
            }
        var ext = new double[3];
        for (int k = 0; k < 3; k++)
        {
            float mid = 0.5f * (max[k] + min[k]);
            for (int i = 0; i < 3; i++) c[i] += mid * axes[k, i];
            ext[k] = 0.5f * (max[k] - min[k]);
        }
        return CollisionShape.Box(new Vec3(c[0], c[1], c[2]),
            new Vec3[] { new(axes[0, 0], axes[0, 1], axes[0, 2]), new(axes[1, 0], axes[1, 1], axes[1, 2]), new(axes[2, 0], axes[2, 1], axes[2, 2]) }, ext);
    }

    /// <summary>Matrix3::EigenSolveSymmetric (Matrix3_Win32.cpp:618-935): the eigenvectors, one per row, by a reduction to
    /// three diagonals and the implicit QL steps. The order and the signs come from the method, so it is followed step by step.</summary>
    internal static float[,] EigenVectors(float[,] a)
    {
        Span<float> d = stackalloc float[3], s = stackalloc float[2];
        var m = new float[3, 3];
        bool mirrored = Tridiagonal(a, m, d, s);
        for (int i = 0; i < 32 && !Step(m, d, s); i++) { }
        var o = new float[3, 3];
        for (int k = 0; k < 3; k++) for (int r = 0; r < 3; r++) o[k, r] = k == 2 && mirrored ? -m[r, k] : m[r, k];
        return o;
    }

    static bool Tridiagonal(float[,] a, float[,] m, Span<float> d, Span<float> s)
    {
        float m00 = a[0, 0], m01 = a[0, 1], m02 = a[0, 2], m11 = a[1, 1], m12 = a[1, 2], m22 = a[2, 2];
        d[0] = m00;
        m[0, 0] = 1;
        if (MathF.Abs(m02) >= 1e-08f)
        {
            s[0] = MathF.Sqrt(m01 * m01 + m02 * m02);
            float inv = 1 / s[0];
            m01 *= inv; m02 *= inv;
            float t = 2 * m01 * m12 + m02 * (m22 - m11);
            d[1] = m11 + m02 * t; d[2] = m22 - m02 * t;
            s[1] = m12 - m01 * t;
            m[1, 1] = m01; m[1, 2] = m02; m[2, 1] = m02; m[2, 2] = -m01;
            return true;
        }
        d[1] = m11; d[2] = m22; s[0] = m01; s[1] = m12;
        m[1, 1] = 1; m[2, 2] = 1;
        return false;
    }

    /// <summary>One step of QLAlgorithm; true when the matrix is diagonal.</summary>
    static bool Step(float[,] m, Span<float> d, Span<float> s)
    {
        float sum = MathF.Abs(d[0]) + MathF.Abs(d[1]), cos, sin, t;
        if (MathF.Abs(s[0]) + sum == sum)
        {
            s[0] = 0;
            sum = MathF.Abs(d[1]) + MathF.Abs(d[2]);
            if (MathF.Abs(s[1]) + sum == sum) { s[1] = 0; return true; }
            Last(m, d, ref s[1], 1);
            return true;
        }
        sum = MathF.Abs(d[1]) + MathF.Abs(d[2]);
        if (MathF.Abs(s[1]) + sum == sum)
        {
            s[1] = 0;
            Last(m, d, ref s[0], 0);
            return true;
        }

        float ratio = (d[1] - d[0]) / (2 * s[0]), root = MathF.Sqrt(1 + ratio * ratio);
        float b = s[1], a = d[2] - d[0] + s[0] / (ratio >= 0 ? ratio + root : ratio - root);
        if (MathF.Abs(b) >= MathF.Abs(a)) { ratio = a / b; sin = 1 / MathF.Sqrt(1 + ratio * ratio); cos = ratio * sin; }
        else { ratio = b / a; cos = 1 / MathF.Sqrt(1 + ratio * ratio); sin = ratio * cos; }
        Turn(m, 1, cos, sin);
        float t0 = (d[1] - d[2]) * sin + 2 * s[1] * cos, t1 = cos * s[0];
        b = sin * s[0];
        a = cos * t0 - s[1];
        t0 *= sin;
        if (MathF.Abs(b) >= MathF.Abs(a))
        {
            ratio = a / b; root = MathF.Sqrt(1 + ratio * ratio); s[1] = b * root; sin = 1 / root; cos = ratio * sin;
        }
        else
        {
            ratio = b / a; root = MathF.Sqrt(1 + ratio * ratio); s[1] = a * root; cos = 1 / root; sin = ratio * cos;
        }
        Turn(m, 0, cos, sin);
        t = d[1] - t0;
        d[2] += t0;
        t0 = (d[0] - t) * sin + 2 * t1 * cos;
        s[0] = cos * t0 - t1;
        t0 *= sin;
        d[1] = t + t0;
        d[0] -= t0;
        return false;
    }

    /// <summary>The 2x2 block at <paramref name="k"/> solved directly.</summary>
    static void Last(float[,] m, Span<float> d, ref float s, int k)
    {
        float sum = d[k] + d[k + 1], diff = d[k] - d[k + 1], root = MathF.Sqrt(diff * diff + 4 * s * s);
        float e0 = 0.5f * (sum - root), e1 = 0.5f * (sum + root), cos, sin;
        if (diff >= 0) { cos = s; sin = d[k] - e0; } else { cos = d[k + 1] - e0; sin = s; }
        float t = 1 / MathF.Sqrt(cos * cos + sin * sin);
        Turn(m, k, cos * t, sin * t);
        d[k] = e0; d[k + 1] = e1; s = 0;
    }

    static void Turn(float[,] m, int k, float cos, float sin)
    {
        for (int r = 0; r < 3; r++)
        {
            float t = m[r, k + 1];
            m[r, k + 1] = sin * m[r, k] + cos * t;
            m[r, k] = cos * m[r, k] - sin * t;
        }
    }
}
