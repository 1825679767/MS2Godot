using System;

namespace Ms2.Formats.World;

/// <summary>
/// A bounding volume hierarchy over a triangle soup (nine floats a triangle), built by binned surface area splits, for
/// occlusion rays on the CPU (<see cref="SkyVisibility"/>): whether a ray meets any triangle, either side, before a distance.
/// Flat arrays only; <see cref="Occluded"/> allocates nothing and may run on many threads at once.
/// </summary>
public sealed class TriangleBvh
{
    const int LeafSize = 4, Bins = 12, MaxDepth = 60;

    // the triangles in leaf order, nine floats each, and each one's index in the soup given
    readonly float[] tri;
    readonly int[] source;
    // per node: min xyz, max xyz
    readonly float[] box;
    // per node: inner: (right child, 0) with the left child the next node; leaf: (first triangle, count)
    readonly int[] link;
    int nodes;

    public int Triangles => tri.Length / 9;
    public int Nodes => nodes;

    public TriangleBvh(ReadOnlySpan<float> triangles)
    {
        int n = triangles.Length / 9;
        var order = new int[n];
        var cen = new float[n * 3];
        var tb = new float[n * 6];
        for (int i = 0; i < n; i++)
        {
            order[i] = i;
            var t = triangles.Slice(i * 9, 9);
            for (int a = 0; a < 3; a++)
            {
                float lo = MathF.Min(t[a], MathF.Min(t[3 + a], t[6 + a])), hi = MathF.Max(t[a], MathF.Max(t[3 + a], t[6 + a]));
                tb[i * 6 + a] = lo;
                tb[i * 6 + 3 + a] = hi;
                cen[i * 3 + a] = (lo + hi) * 0.5f;
            }
        }
        int cap = Math.Max(1, 2 * n);
        box = new float[cap * 6];
        link = new int[cap * 2];
        if (n > 0) Build(order, cen, tb, 0, n, 0);
        tri = new float[n * 9];
        for (int i = 0; i < n; i++) triangles.Slice(order[i] * 9, 9).CopyTo(tri.AsSpan(i * 9, 9));
        source = order;
    }

    int Build(int[] order, float[] cen, float[] tb, int start, int end, int depth)
    {
        int me = nodes++;
        float b0 = float.MaxValue, b1 = float.MaxValue, b2 = float.MaxValue, b3 = float.MinValue, b4 = float.MinValue, b5 = float.MinValue;
        float c0 = float.MaxValue, c1 = float.MaxValue, c2 = float.MaxValue, c3 = float.MinValue, c4 = float.MinValue, c5 = float.MinValue;
        for (int i = start; i < end; i++)
        {
            int k = order[i];
            b0 = MathF.Min(b0, tb[k * 6]); b1 = MathF.Min(b1, tb[k * 6 + 1]); b2 = MathF.Min(b2, tb[k * 6 + 2]);
            b3 = MathF.Max(b3, tb[k * 6 + 3]); b4 = MathF.Max(b4, tb[k * 6 + 4]); b5 = MathF.Max(b5, tb[k * 6 + 5]);
            c0 = MathF.Min(c0, cen[k * 3]); c1 = MathF.Min(c1, cen[k * 3 + 1]); c2 = MathF.Min(c2, cen[k * 3 + 2]);
            c3 = MathF.Max(c3, cen[k * 3]); c4 = MathF.Max(c4, cen[k * 3 + 1]); c5 = MathF.Max(c5, cen[k * 3 + 2]);
        }
        box[me * 6] = b0; box[me * 6 + 1] = b1; box[me * 6 + 2] = b2; box[me * 6 + 3] = b3; box[me * 6 + 4] = b4; box[me * 6 + 5] = b5;
        int count = end - start;
        float ex = c3 - c0, ey = c4 - c1, ez = c5 - c2;
        int axis = ex >= ey && ex >= ez ? 0 : (ey >= ez ? 1 : 2);
        float lo = axis == 0 ? c0 : axis == 1 ? c1 : c2, ext = axis == 0 ? ex : axis == 1 ? ey : ez;
        if (count <= LeafSize || depth >= MaxDepth || ext <= 0f) return Leaf(me, start, count);

        // binned surface area split along the widest centroid axis
        Span<int> bc = stackalloc int[Bins];
        Span<float> bb = stackalloc float[Bins * 6];
        for (int i = 0; i < Bins; i++) { bb[i * 6] = bb[i * 6 + 1] = bb[i * 6 + 2] = float.MaxValue; bb[i * 6 + 3] = bb[i * 6 + 4] = bb[i * 6 + 5] = float.MinValue; }
        float scale = Bins / ext;
        for (int i = start; i < end; i++)
        {
            int k = order[i];
            int bin = Math.Min(Bins - 1, (int)((cen[k * 3 + axis] - lo) * scale));
            bc[bin]++;
            for (int a = 0; a < 3; a++)
            {
                bb[bin * 6 + a] = MathF.Min(bb[bin * 6 + a], tb[k * 6 + a]);
                bb[bin * 6 + 3 + a] = MathF.Max(bb[bin * 6 + 3 + a], tb[k * 6 + 3 + a]);
            }
        }
        Span<float> leftArea = stackalloc float[Bins];
        Span<int> leftCount = stackalloc int[Bins];
        Span<float> acc = stackalloc float[6];
        Reset(acc);
        int run = 0;
        for (int i = 0; i < Bins - 1; i++)
        {
            Grow(acc, bb.Slice(i * 6, 6), bc[i] > 0);
            run += bc[i];
            leftCount[i] = run;
            leftArea[i] = Area(acc);
        }
        Reset(acc);
        run = 0;
        float bestCost = float.MaxValue;
        int bestSplit = -1;
        for (int i = Bins - 1; i > 0; i--)
        {
            Grow(acc, bb.Slice(i * 6, 6), bc[i] > 0);
            run += bc[i];
            int l = leftCount[i - 1];
            if (l == 0 || run == 0) continue;
            float cost = leftArea[i - 1] * l + Area(acc) * run;
            if (cost < bestCost) { bestCost = cost; bestSplit = i; }
        }
        int mid;
        if (bestSplit < 0) mid = start + count / 2;
        else
        {
            int i = start, j = end - 1;
            while (i <= j)
            {
                int k = order[i];
                int bin = Math.Min(Bins - 1, (int)((cen[k * 3 + axis] - lo) * scale));
                if (bin < bestSplit) i++;
                else { order[i] = order[j]; order[j] = k; j--; }
            }
            mid = i;
            if (mid == start || mid == end) mid = start + count / 2;
        }
        link[me * 2 + 1] = 0;
        Build(order, cen, tb, start, mid, depth + 1);
        link[me * 2] = Build(order, cen, tb, mid, end, depth + 1);
        return me;
    }

    int Leaf(int me, int start, int count)
    {
        link[me * 2] = start;
        link[me * 2 + 1] = count;
        return me;
    }

    static void Reset(Span<float> a)
    {
        a[0] = a[1] = a[2] = float.MaxValue;
        a[3] = a[4] = a[5] = float.MinValue;
    }

    static void Grow(Span<float> a, ReadOnlySpan<float> b, bool any)
    {
        if (!any) return;
        for (int k = 0; k < 3; k++) { a[k] = MathF.Min(a[k], b[k]); a[3 + k] = MathF.Max(a[3 + k], b[3 + k]); }
    }

    static float Area(ReadOnlySpan<float> a)
    {
        if (a[0] > a[3]) return 0f;
        float x = a[3] - a[0], y = a[4] - a[1], z = a[5] - a[2];
        return x * y + y * z + z * x;
    }

    /// <summary>Whether the ray from (<paramref name="ox"/>, <paramref name="oy"/>, <paramref name="oz"/>) along the unit
    /// direction (<paramref name="dx"/>, <paramref name="dy"/>, <paramref name="dz"/>) meets a triangle, either side, between
    /// <paramref name="tMin"/> and <paramref name="tMax"/>. With <paramref name="cuts"/> (indexed as the soup given), a hit on a
    /// cutout triangle counts only where its alpha test keeps the pixel.</summary>
    public bool Occluded(float ox, float oy, float oz, float dx, float dy, float dz, float tMin, float tMax, CutoutMaps cuts = null)
    {
        if (nodes == 0) return false;
        float ix = 1f / dx, iy = 1f / dy, iz = 1f / dz;
        Span<int> stack = stackalloc int[MaxDepth + 4];
        int sp = 0;
        stack[sp++] = 0;
        while (sp > 0)
        {
            int nd = stack[--sp];
            int o = nd * 6;
            float t0x = (box[o] - ox) * ix, t1x = (box[o + 3] - ox) * ix;
            float t0y = (box[o + 1] - oy) * iy, t1y = (box[o + 4] - oy) * iy;
            float t0z = (box[o + 2] - oz) * iz, t1z = (box[o + 5] - oz) * iz;
            float near = MathF.Max(MathF.Max(MathF.Min(t0x, t1x), MathF.Min(t0y, t1y)), MathF.Max(MathF.Min(t0z, t1z), tMin));
            float far = MathF.Min(MathF.Min(MathF.Max(t0x, t1x), MathF.Max(t0y, t1y)), MathF.Min(MathF.Max(t0z, t1z), tMax));
            if (!(near <= far)) continue;
            int count = link[nd * 2 + 1];
            if (count > 0)
            {
                int first = link[nd * 2];
                for (int i = first; i < first + count; i++)
                    if (Hits(i, ox, oy, oz, dx, dy, dz, tMin, tMax, out float u, out float v) && (cuts == null || cuts.Kept(source[i], u, v))) return true;
                continue;
            }
            stack[sp++] = link[nd * 2];
            stack[sp++] = nd + 1;
        }
        return false;
    }

    /// <summary>The nearest triangle the ray meets between <paramref name="tMin"/> and <paramref name="tMax"/> (cutout hits
    /// counted as <see cref="Occluded"/> counts them): its index in the soup given, its distance and its face normal (not unit
    /// length, either side); -1 when it meets none.</summary>
    public int Closest(float ox, float oy, float oz, float dx, float dy, float dz, float tMin, float tMax, CutoutMaps cuts,
        out float t, out float nx, out float ny, out float nz)
    {
        t = tMax; nx = ny = nz = 0f;
        if (nodes == 0) return -1;
        float ix = 1f / dx, iy = 1f / dy, iz = 1f / dz;
        Span<int> stack = stackalloc int[MaxDepth + 4];
        int sp = 0, best = -1;
        stack[sp++] = 0;
        while (sp > 0)
        {
            int nd = stack[--sp];
            int o = nd * 6;
            float t0x = (box[o] - ox) * ix, t1x = (box[o + 3] - ox) * ix;
            float t0y = (box[o + 1] - oy) * iy, t1y = (box[o + 4] - oy) * iy;
            float t0z = (box[o + 2] - oz) * iz, t1z = (box[o + 5] - oz) * iz;
            float near = MathF.Max(MathF.Max(MathF.Min(t0x, t1x), MathF.Min(t0y, t1y)), MathF.Max(MathF.Min(t0z, t1z), tMin));
            float far = MathF.Min(MathF.Min(MathF.Max(t0x, t1x), MathF.Max(t0y, t1y)), MathF.Min(MathF.Max(t0z, t1z), t));
            if (!(near <= far)) continue;
            int count = link[nd * 2 + 1];
            if (count > 0)
            {
                int first = link[nd * 2];
                for (int i = first; i < first + count; i++)
                    if (Hits(i, ox, oy, oz, dx, dy, dz, tMin, t, out float u, out float v, out float d) && (cuts == null || cuts.Kept(source[i], u, v)))
                    {
                        t = d;
                        best = i;
                    }
                continue;
            }
            stack[sp++] = link[nd * 2];
            stack[sp++] = nd + 1;
        }
        if (best < 0) return -1;
        int b = best * 9;
        float e1x = tri[b + 3] - tri[b], e1y = tri[b + 4] - tri[b + 1], e1z = tri[b + 5] - tri[b + 2];
        float e2x = tri[b + 6] - tri[b], e2y = tri[b + 7] - tri[b + 1], e2z = tri[b + 8] - tri[b + 2];
        nx = e1y * e2z - e1z * e2y; ny = e1z * e2x - e1x * e2z; nz = e1x * e2y - e1y * e2x;
        return source[best];
    }

    bool Hits(int i, float ox, float oy, float oz, float dx, float dy, float dz, float tMin, float tMax, out float u, out float v) =>
        Hits(i, ox, oy, oz, dx, dy, dz, tMin, tMax, out u, out v, out _);

    bool Hits(int i, float ox, float oy, float oz, float dx, float dy, float dz, float tMin, float tMax, out float u, out float v, out float t)
    {
        int o = i * 9;
        u = v = t = 0f;
        float ax = tri[o], ay = tri[o + 1], az = tri[o + 2];
        float e1x = tri[o + 3] - ax, e1y = tri[o + 4] - ay, e1z = tri[o + 5] - az;
        float e2x = tri[o + 6] - ax, e2y = tri[o + 7] - ay, e2z = tri[o + 8] - az;
        float px = dy * e2z - dz * e2y, py = dz * e2x - dx * e2z, pz = dx * e2y - dy * e2x;
        float det = e1x * px + e1y * py + e1z * pz;
        if (MathF.Abs(det) < 1e-9f) return false;
        float inv = 1f / det, sx = ox - ax, sy = oy - ay, sz = oz - az;
        u = (sx * px + sy * py + sz * pz) * inv;
        if (u < 0f || u > 1f) return false;
        float qx = sy * e1z - sz * e1y, qy = sz * e1x - sx * e1z, qz = sx * e1y - sy * e1x;
        v = (dx * qx + dy * qy + dz * qz) * inv;
        if (v < 0f || u + v > 1f) return false;
        t = (e2x * qx + e2y * qy + e2z * qz) * inv;
        return t > tMin && t < tMax;
    }
}
