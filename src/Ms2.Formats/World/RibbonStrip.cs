using System.Numerics;

namespace Ms2.Formats.World;

/// <summary>
/// The strip of a ribbon part (CRibbonEffect, ribboneffectparam.cpp:120-460; type 0xd), without the engine: at each update
/// (<see cref="Rebuild"/>) a Catmull-Rom curve through the target's point list (CRibbonEffect::UpdateMesh @0x141702d00) and its
/// two edge rows. All points are world points, client space. The rows are made once for the largest list the caller
/// passes (<see cref="MaxPoints"/>) at the param's quality, so a rebuild allocates nothing.
/// <list type="bullet">
/// <item>A list of fewer than 4 points lays nothing (the mesh keeps no triangles).</item>
/// <item>The curve has (n - 3) segments of <c>quality</c> samples: segment i is the Catmull-Rom between p[i+1] and p[i+2] at
/// t = j / quality, with p[i] and p[i+3] as the outer control points, so it starts at p[1] and stops short of p[n-2].</item>
/// <item>The direction at a sample is the next minus it at the first, it minus the previous at the last, the next minus the
/// previous between, unitized; side = direction x camera (not unitized, so the strip narrows as the curve turns toward
/// the camera). The first row (<see cref="Minus"/>) is the sample minus half the width times side, the second row
/// (<see cref="Plus"/>) the sample plus it.</item>
/// <item>The uv of sample j is (j / (n - 1), 0) in the first row and (j / (n - 1), 1) in the second; the triangles are
/// (i, i + n, i + 1) and (i + 1, i + n, i + 1 + n).</item>
/// </list>
/// </summary>
public sealed class RibbonStrip
{
    /// <summary>The curve samples a rebuild of <paramref name="points"/> control points makes at <paramref name="quality"/>: 0 for
    /// fewer than 4 points or a quality below 1.</summary>
    public static int Samples(int points, int quality) => points >= 4 && quality >= 1 ? (points - 3) * quality : 0;

    readonly EffectStripParam param;
    readonly Vector3[] curve, minus, plus;

    public RibbonStrip(EffectStripParam param, int maxPoints)
    {
        this.param = param;
        MaxPoints = maxPoints;
        int n = Samples(maxPoints, param.Quality);
        curve = new Vector3[n];
        minus = new Vector3[n];
        plus = new Vector3[n];
    }

    /// <summary>The longest control point list this strip was made for.</summary>
    public int MaxPoints { get; }

    /// <summary>The samples in each edge row after the last rebuild (0 before one, or after a list of fewer than 4 points).</summary>
    public int Count { get; private set; }
    public ReadOnlySpan<Vector3> Minus => minus.AsSpan(0, Count);
    public ReadOnlySpan<Vector3> Plus => plus.AsSpan(0, Count);

    /// <summary>
    /// CRibbonEffect::UpdateMesh @0x141702d00 for <paramref name="points"/> and the camera's world direction
    /// <paramref name="camera"/> (CameraMgr::FUN_140af0250, client space). Fewer than 4 points empty the strip
    /// (<see cref="Count"/> 0); a list past <see cref="MaxPoints"/> is cut to it.
    /// </summary>
    public void Rebuild(ReadOnlySpan<Vector3> points, Vector3 camera)
    {
        int count = Math.Min(points.Length, MaxPoints);
        int n = Samples(count, param.Quality);
        if (n < 2) { Count = 0; return; }
        int q = param.Quality;
        for (int s = 0; s < count - 3; s++)
            Segment(curve.AsSpan(s * q, q), points[s], points[s + 1], points[s + 2], points[s + 3]);
        float half = 0.5f * param.Width;
        for (int i = 0; i < n; i++)
        {
            Vector3 dir = i == 0 ? curve[1] - curve[0] : i == n - 1 ? curve[i] - curve[i - 1] : curve[i + 1] - curve[i - 1];
            dir = Unitize(dir);
            var side = Vector3.Cross(dir, camera);
            minus[i] = curve[i] - half * side;
            plus[i] = curve[i] + half * side;
        }
        Count = n;
    }

    /// <summary>The Catmull-Rom between <paramref name="v1"/> and <paramref name="v2"/> at t = j / count for each sample j
    /// (D3DXVec3CatmullRom's 0.5 * (a + b t + c t^2 + d t^3)).</summary>
    static void Segment(Span<Vector3> into, Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3)
    {
        Vector3 a = 2f * v1, b = v2 - v0, c = 2f * v0 - 5f * v1 + 4f * v2 - v3, d = 3f * v1 - v0 - 3f * v2 + v3;
        int q = into.Length;
        for (int j = 0; j < q; j++)
        {
            float t = (float)j / q, t2 = t * t, t3 = t2 * t;
            into[j] = 0.5f * (a + b * t + c * t2 + d * t3);
        }
    }

    /// <summary>efd::Point3::Unitize: a length below 1e-6 gives zero.</summary>
    static Vector3 Unitize(Vector3 v)
    {
        float l = v.Length();
        return l > 1e-6f ? v / l : Vector3.Zero;
    }
}
