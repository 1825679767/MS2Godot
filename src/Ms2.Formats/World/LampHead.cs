using System;
using System.Collections.Generic;
using System.Numerics;
using Ms2.Formats.Model;

namespace Ms2.Formats.World;

/// <summary>
/// Where a lamp's light comes from: the centre of the brightest part of what its lit parts emit on their surface, each
/// triangle sampled on its texture's emission map (GlowTexels.Map: where the night glow's mask is on, as the field shader
/// draws it, and how bright the texel is) and weighted by its area. A lamp painted in one piece (a street lamp whose post,
/// panes and trim are one mesh) has its mask on its pale trim as well as on its glass, but the glass is painted brightest;
/// its light leaves from there, not from the middle of the mesh's bound (the whole post) nor from the middle of all it
/// lights (the trim down the post pulls that below the glass): each sample weighs its area times its brightness against the
/// brightest found raised to <see cref="Sharp"/>, so the glass (0.96 linear on the Tria street lamp) counts and its pale
/// trim (0.6 to 0.8) barely does, with no cut a texel's small change could move the head across.
/// <see cref="Size"/> is the reach around that centre holding most of that light (<see cref="Share"/>), the light's flat core.
/// </summary>
public sealed class LampHead
{
    /// <summary>The share of the emitted light <see cref="Size"/> holds around the head.</summary>
    public const float Share = 0.9f;
    /// <summary>How sharply the source favours the brightest texels: a sample weighs (brightness / brightest)^Sharp, half at
    /// 92% of the brightest, a seventh at 78%.</summary>
    public const int Sharp = 8;
    /// <summary>Samples a triangle side: a triangle is read at the centres of its n(n+1)/2 upright sub-triangles.</summary>
    const int Steps = 4;

    // every emitting sample: where, its area and its texel's brightness
    readonly List<(Vector3 P, double Area, float E)> samples = new();
    float brightest;
    // the weighted sum, settled when first read after an Add
    bool settled;
    double sw;
    Vector3d sum;

    /// <summary>How much light the source holds (the samples' weights, area times brightness, model units squared, each
    /// scaled as <see cref="Sharp"/> says); 0 when no sampled texel emits.</summary>
    public double Weight { get { Settle(); return sw; } }

    /// <summary>Adds a part: its triangles (positions xyz, uv pairs, triangle list) placed by <paramref name="place"/>, read on
    /// its emission map (<paramref name="map"/>, <paramref name="w"/> by <paramref name="h"/> cells, uv wrapping as the
    /// texture repeats). A part without uvs or a map adds nothing.</summary>
    public void Add(float[] positions, float[] uvs, int[] indices, Func<Vector3, Vector3> place, float[] map, int w, int h)
    {
        if (positions == null || uvs == null || indices == null || map == null || w <= 0 || h <= 0) return;
        Span<Vector3> p = stackalloc Vector3[3];
        Span<Vector2> t = stackalloc Vector2[3];
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            for (int c = 0; c < 3; c++)
            {
                int k = indices[i + c];
                if (k * 3 + 2 >= positions.Length || k * 2 + 1 >= uvs.Length) goto next;
                p[c] = place(new Vector3(positions[k * 3], positions[k * 3 + 1], positions[k * 3 + 2]));
                t[c] = new Vector2(uvs[k * 2], uvs[k * 2 + 1]);
            }
            double area = 0.5 * Vector3.Cross(p[1] - p[0], p[2] - p[0]).Length();
            if (area <= 0) continue;
            double each = area / (Steps * (Steps + 1) / 2);
            for (int a = 0; a < Steps; a++)
                for (int b = 0; a + b < Steps; b++)
                {
                    float u = (a + 1f / 3f) / Steps, v = (b + 1f / 3f) / Steps, s = 1f - u - v;
                    var uv = s * t[0] + u * t[1] + v * t[2];
                    float e = map[Cell(uv.Y, h) * w + Cell(uv.X, w)];
                    if (e <= 0) continue;
                    samples.Add((s * p[0] + u * p[1] + v * p[2], each, e));
                    brightest = MathF.Max(brightest, e);
                    settled = false;
                }
            next:;
        }
    }

    /// <summary>A lamp model's head and the size of its light (model units), from its lit parts (<paramref name="parts"/>: each
    /// mesh and where it places a vertex in the model; <paramref name="lit"/> picks the lit ones): the centre of the brightest
    /// of what they emit on their surface (<see cref="Sharp"/>), each read on the texture the field shader lights at night (a self-lit part's glow map or additive
    /// texture, <see cref="NightGlow.LightTexture"/>; a night glow part's masked base texture, <see cref="NightGlow.Param"/>),
    /// and the reach holding <see cref="Share"/> of that. <paramref name="map"/> gives a texture's emission map
    /// (GlowTexels.Map: name, alpha, strength, low, high), null when not found. When nothing emits on any read texel, the
    /// centre of the lit parts' bounds and their furthest reach from it. <c>Light</c> holds what was read (its
    /// <see cref="Weight"/> 0 when the bounds gave the head).</summary>
    public static (Vector3 Head, float Size, LampHead Light) Of(IEnumerable<(ModelMesh Mesh, Func<Vector3, Vector3> Place)> parts, Func<ModelMesh, bool> lit,
        Func<string, bool, float, float, float, (float[] Map, int W, int H)?> map)
    {
        var light = new LampHead();
        var bounds = new List<(Vector3 C, float R)>();
        foreach (var (m, place) in parts)
        {
            if (m.Bound == null || !lit(m)) continue;
            var c = place(new Vector3(m.Bound[0], m.Bound[1], m.Bound[2]));
            bounds.Add((c, Vector3.Distance(place(new Vector3(m.Bound[0] + m.Bound[3], m.Bound[1], m.Bound[2])), c)));
            if (m.Uvs == null) continue;
            if (NightGlow.LightTexture(m) is { } lt && map(lt.Texture, lt.Alpha, 1f, -1f, 0f) is { } g)
                light.Add(m.Positions, m.Uvs, m.Indices, place, g.Map, g.W, g.H);
            if (m.NightGlow != NightGlowForm.None && m.Textures.TryGetValue("base", out var bt) && !string.IsNullOrEmpty(bt))
            {
                var (k, lo, hi) = NightGlow.Param(m.NightGlow, m.NightGlowTop);
                if (map(bt, m.Blend != BlendForm.Opaque, k, lo, hi) is { } b)
                    light.Add(m.Positions, m.Uvs, m.Indices, place, b.Map, b.W, b.H);
            }
        }
        if (light.Centre is { } head) return (head, light.Size, light);
        if (bounds.Count == 0) return (default, 0, light);
        var mean = Vector3.Zero;
        foreach (var (c, _) in bounds) mean += c;
        mean /= bounds.Count;
        float size = 0;
        foreach (var (c, r) in bounds) size = MathF.Max(size, Vector3.Distance(c, mean) + r);
        return (mean, size, light);
    }

    /// <summary>The centre of the light's source, or null when no light was found (<see cref="Weight"/> 0).</summary>
    public Vector3? Centre => Weight > 0 ? (sum / sw).ToVector3() : null;

    double WeightOf(double area, float e) => area * e * Math.Pow(e / brightest, Sharp);

    void Settle()
    {
        if (settled) return;
        sw = 0;
        sum = default;
        foreach (var (p, area, e) in samples)
        {
            double wt = WeightOf(area, e);
            sum += new Vector3d(p) * wt;
            sw += wt;
        }
        settled = true;
    }

    /// <summary>The distance from <see cref="Centre"/> within which <see cref="Share"/> of the source's light lies (0 when
    /// none).</summary>
    public float Size
    {
        get
        {
            if (Centre is not { } c) return 0;
            var d = new List<(float D, double W)>(samples.Count);
            foreach (var (p, area, e) in samples)
                d.Add((Vector3.Distance(p, c), WeightOf(area, e)));
            d.Sort((x, y) => x.D.CompareTo(y.D));
            double acc = 0;
            foreach (var (dist, wt) in d)
                if ((acc += wt) >= Share * sw) return dist;
            return d[^1].D;
        }
    }

    /// <summary>The share of the source's light that faces <paramref name="dir"/> (a flat direction): the samples whose flat
    /// offset from <see cref="Centre"/> lies within 45 degrees of it, the quarter of the ground around the lamp that way. 0
    /// when none was found; a lamp glowing through four panes has about a quarter each way.</summary>
    public double Toward(Vector3 dir)
    {
        if (Centre is not { } c) return 0;
        var flat = Vector3.Normalize(new Vector3(dir.X, dir.Y, 0));
        double on = 0;
        foreach (var (p, area, e) in samples)
        {
            var off = new Vector3(p.X - c.X, p.Y - c.Y, 0);
            if (off.LengthSquared() > 0 && Vector3.Dot(Vector3.Normalize(off), flat) > MathF.Sqrt(0.5f)) on += WeightOf(area, e);
        }
        return on / sw;
    }

    /// <summary>Up to <paramref name="k"/> places on the source standing for its light, each holding an equal share of it: the
    /// samples at the middles of k equal steps of the running weight (in the order they were added, a part's triangles in
    /// turn). LampGrid.Sight looks out from these, each way from those on that side of the head. Empty when none was found.</summary>
    public List<Vector3> Points(int k)
    {
        var at = new List<Vector3>(k);
        if (Weight <= 0 || k <= 0) return at;
        double acc = 0, step = sw / k, next = step / 2;
        foreach (var (p, area, e) in samples)
        {
            acc += WeightOf(area, e);
            while (acc >= next && at.Count < k)
            {
                at.Add(p);
                next += step;
            }
        }
        return at;
    }

    static int Cell(float x, int n)
    {
        x -= MathF.Floor(x);
        return Math.Min((int)(x * n), n - 1);
    }

    // a double-precision sum, so many small weights keep their share
    readonly struct Vector3d
    {
        readonly double x, y, z;
        Vector3d(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
        public Vector3d(Vector3 v) : this(v.X, v.Y, v.Z) { }
        public static Vector3d operator +(Vector3d a, Vector3d b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3d operator *(Vector3d a, double k) => new(a.x * k, a.y * k, a.z * k);
        public static Vector3d operator /(Vector3d a, double k) => new(a.x / k, a.y / k, a.z / k);
        public Vector3 ToVector3() => new((float)x, (float)y, (float)z);
    }
}
