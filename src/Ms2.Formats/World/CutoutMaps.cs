using System;
using System.Collections.Generic;

namespace Ms2.Formats.World;

/// <summary>
/// The alpha tests of a triangle soup's cutout triangles (leaves, canopies, fences), for <see cref="TriangleBvh.Occluded"/>:
/// a hit on a cutout triangle counts only where field_lit.gdshader's alpha test keeps the pixel, as the ray traced structure
/// (RtStructure's kept()) tests its cutout hits: the base map's alpha at the hit, bilinear with the map repeating (its
/// sampler), times the material's alpha, against the mesh's reference by its test function. Other triangles always count.
/// </summary>
public sealed class CutoutMaps
{
    readonly int[] triMap;
    readonly float[] triUv;
    readonly List<Map> maps = new();

    sealed class Map
    {
        public byte[] Alpha;
        public int W, H;
        public float MaterialAlpha, Reference;
        public bool Above, Below, Equal;
    }

    /// <summary>A soup of <paramref name="triangles"/> triangles, every one opaque until <see cref="Set"/>.</summary>
    public CutoutMaps(int triangles)
    {
        triMap = new int[triangles];
        Array.Fill(triMap, -1);
        triUv = new float[triangles * 6];
    }

    /// <summary>The triangles with a map.</summary>
    public int Cutouts { get; private set; }

    /// <summary>The maps' bytes.</summary>
    public long Bytes { get; private set; }

    /// <summary>Adds a base map's alpha (<paramref name="w"/> by <paramref name="h"/> bytes, rows top down) with its mesh's test:
    /// a pixel is discarded where the alpha (times <paramref name="materialAlpha"/>) is above, below or equal to
    /// <paramref name="reference"/> as the flags say (NifModel.AlphaTestClip). Returns the map's index.</summary>
    public int AddMap(byte[] alpha, int w, int h, float materialAlpha, float reference, bool above, bool below, bool equal)
    {
        if (alpha == null || w <= 0 || h <= 0 || alpha.Length < w * h) throw new ArgumentException("alpha map size");
        maps.Add(new Map { Alpha = alpha, W = w, H = h, MaterialAlpha = materialAlpha, Reference = reference, Above = above, Below = below, Equal = equal });
        Bytes += alpha.Length;
        return maps.Count - 1;
    }

    /// <summary>Gives triangle <paramref name="tri"/> map <paramref name="map"/> with its corners' texture coordinates.</summary>
    public void Set(int tri, int map, float u0, float v0, float u1, float v1, float u2, float v2)
    {
        if (triMap[tri] < 0) Cutouts++;
        triMap[tri] = map;
        int o = tri * 6;
        triUv[o] = u0; triUv[o + 1] = v0; triUv[o + 2] = u1; triUv[o + 3] = v1; triUv[o + 4] = u2; triUv[o + 5] = v2;
    }

    /// <summary>Whether a hit on triangle <paramref name="tri"/> at barycentrics (<paramref name="b1"/>, <paramref name="b2"/>)
    /// (the second and third corners' weights) counts.</summary>
    public bool Kept(int tri, float b1, float b2)
    {
        int mi = triMap[tri];
        if (mi < 0) return true;
        var m = maps[mi];
        int o = tri * 6;
        float b0 = 1f - b1 - b2;
        float u = triUv[o] * b0 + triUv[o + 2] * b1 + triUv[o + 4] * b2;
        float v = triUv[o + 1] * b0 + triUv[o + 3] * b1 + triUv[o + 5] * b2;
        float al = Sample(m, u, v) * m.MaterialAlpha;
        float r = m.Reference;
        return !(m.Above && al > r || m.Below && al < r || m.Equal && al == r);
    }

    // the map's alpha (0..1) at (u, v), bilinear between texel centres, repeating
    static float Sample(Map m, float u, float v)
    {
        u -= MathF.Floor(u);
        v -= MathF.Floor(v);
        float x = u * m.W - 0.5f, y = v * m.H - 0.5f;
        float fx = MathF.Floor(x), fy = MathF.Floor(y);
        float tx = x - fx, ty = y - fy;
        int x0 = Wrap((int)fx, m.W), y0 = Wrap((int)fy, m.H);
        int x1 = x0 + 1 == m.W ? 0 : x0 + 1, y1 = y0 + 1 == m.H ? 0 : y0 + 1;
        byte[] a = m.Alpha;
        float top = a[y0 * m.W + x0] + (a[y0 * m.W + x1] - a[y0 * m.W + x0]) * tx;
        float bottom = a[y1 * m.W + x0] + (a[y1 * m.W + x1] - a[y1 * m.W + x0]) * tx;
        return (top + (bottom - top) * ty) / 255f;
    }

    static int Wrap(int i, int n)
    {
        i %= n;
        return i < 0 ? i + n : i;
    }
}
