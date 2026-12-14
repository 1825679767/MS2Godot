using System;
using System.Collections.Generic;
using System.Numerics;
using Ms2.Formats.Model;

namespace Ms2.Formats.World;

/// <summary>
/// Where a lamp's light comes from: the centre of what its lit parts emit on their surface, each triangle sampled on its
/// texture's emission map (GlowTexels.Map: what the field shader emits there at night, linear) and weighted by its area times
/// that emission, so a texel counts as much as it shines and no cut a texel's small change could move the head across.
/// <see cref="Of"/> reads a lamp model and keeps only the samples its light leaves from:
/// <list type="bullet">
/// <item>a part that lights itself (a glow map or an additive card, <see cref="NightGlow.LightTexture"/>) outshines a part
/// the night glow lights: when the model has one, only those count;</item>
/// <item>a lamp standing on the ground (its lowest point at the model's origin or above), or hanging under a beam (more below
/// the origin than above it), does not light from its foot: the samples in the lowest <see cref="Foot"/> of its height
/// above the ground are left out, when any are left (a plinth's painted rim is no source).</item>
/// </list>
/// <see cref="Size"/> is the reach around that centre holding most of that light (<see cref="Share"/>), the light's flat
/// core.
/// </summary>
public sealed class LampHead
{
    /// <summary>The share of the emitted light <see cref="Size"/> holds around the head.</summary>
    public const float Share = 0.9f;
    /// <summary>The least light size (model units) <see cref="Of"/> gives, and its least share of the lit parts' reach: a source
    /// read on a few bright texels is no point, and a point under the lamp's head made a hot spot on the floor straight under
    /// it.</summary>
    public const float MinSize = 8f, LitShare = 0.25f;
    /// <summary>The share of a lamp's height above the ground whose samples <see cref="Of"/> leaves out as its foot.</summary>
    public const float Foot = 0.05f;
    /// <summary>Samples a triangle side: a triangle is read at the centres of its n x n equal sub-triangles.</summary>
    const int Steps = 4;

    // every emitting sample: where, its area, its emission, and whether from a part lighting itself
    readonly record struct Sample(Vector3 P, double Area, float E, bool Glow);
    readonly List<Sample> samples = new();
    // the solid triangles of its lit parts that emit on none of their samples (nine floats each, placed): a lamp painted in
    // one mesh holds its plate, post and roof in the same part as its panes
    readonly List<float> dark = new();
    // the weighted sum, settled when first read after a change
    bool settled;
    double sw;
    Vector3d sum;

    /// <summary>How much light the source holds (the samples' area times emission, model units squared); 0 when no sampled
    /// texel emits.</summary>
    public double Weight { get { Settle(); return sw; } }

    /// <summary>Adds a part: its triangles (positions xyz, uv pairs, triangle list) placed by <paramref name="place"/>, read on
    /// its emission map (<paramref name="map"/>, <paramref name="w"/> by <paramref name="h"/> cells, uv wrapping as the
    /// texture repeats). <paramref name="glow"/>: the part lights itself. A part without uvs or a map adds nothing.</summary>
    public void Add(float[] positions, float[] uvs, int[] indices, Func<Vector3, Vector3> place, float[] map, int w, int h,
        bool glow = false) => Add(positions, uvs, indices, place, map, w, h, glow, false);

    /// <summary><see cref="Add(float[], float[], int[], Func{Vector3, Vector3}, float[], int, int, bool)"/>; <paramref name="solid"/>:
    /// the part stands solid (opaque, unskinned), so its triangles that emit on none of their samples shut light in
    /// (<see cref="Dark"/>).</summary>
    public void Add(float[] positions, float[] uvs, int[] indices, Func<Vector3, Vector3> place, float[] map, int w, int h,
        bool glow, bool solid)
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
            var cross = Vector3.Cross(p[1] - p[0], p[2] - p[0]);
            double area = 0.5 * cross.Length();
            if (area <= 0) continue;
            double each = area / (Steps * Steps);
            int before = samples.Count;
            // the upright sub-triangles (a + b < Steps) at a third, the turned ones between them (a + b < Steps - 1) at two thirds
            for (int turned = 0; turned < 2; turned++)
            {
                float o = turned == 0 ? 1f / 3f : 2f / 3f;
                for (int a = 0; a < Steps; a++)
                    for (int b = 0; a + b < Steps - turned; b++)
                    {
                        float u = (a + o) / Steps, v = (b + o) / Steps, s = 1f - u - v;
                        var uv = s * t[0] + u * t[1] + v * t[2];
                        float e = map[Cell(uv.Y, h) * w + Cell(uv.X, w)];
                        if (e <= 0) continue;
                        samples.Add(new Sample(s * p[0] + u * p[1] + v * p[2], each, e, glow));
                        settled = false;
                    }
            }
            if (solid && samples.Count == before)
                for (int c = 0; c < 3; c++) { dark.Add(p[c].X); dark.Add(p[c].Y); dark.Add(p[c].Z); }
            next:;
        }
    }

    /// <summary>A lamp model's head and the size of its light (model units), from its parts (<paramref name="parts"/>: each
    /// mesh and where it places a vertex in the model; <paramref name="lit"/> picks the lit ones): the centre of what the lit
    /// ones emit on their surface, each read on the texture the field shader lights at night (a self-lit part's glow map or
    /// additive texture, <see cref="NightGlow.LightTexture"/>; a night glow part's masked base texture,
    /// <see cref="NightGlow.Param"/>), kept as the class says (the model's height from every part), and the reach holding
    /// <see cref="Share"/> of that, at least <see cref="MinSize"/> and <see cref="LitShare"/> of the lit parts' reach.
    /// <paramref name="map"/> gives a texture's emission map (GlowTexels.Map: name, alpha, strength, low, high), null when not
    /// found. When nothing emits on any read texel, the centre of the lit parts' bounds and their furthest reach from it.
    /// <c>Light</c> holds what was kept (its <see cref="Weight"/> 0 when the bounds gave the head).</summary>
    public static (Vector3 Head, float Size, LampHead Light) Of(IEnumerable<(ModelMesh Mesh, Func<Vector3, Vector3> Place)> parts, Func<ModelMesh, bool> lit,
        Func<string, bool, float, float, float, (float[] Map, int W, int H)?> map)
    {
        var light = new LampHead();
        var bounds = new List<(Vector3 C, float R)>();
        float zmin = float.MaxValue, zmax = float.MinValue;
        foreach (var (m, place) in parts)
        {
            if (m.Positions is { } pos)
                for (int k = 0; k + 2 < pos.Length; k += 3)
                {
                    float z = place(new Vector3(pos[k], pos[k + 1], pos[k + 2])).Z;
                    zmin = MathF.Min(zmin, z);
                    zmax = MathF.Max(zmax, z);
                }
            if (m.Bound == null || !lit(m)) continue;
            var c = place(new Vector3(m.Bound[0], m.Bound[1], m.Bound[2]));
            bounds.Add((c, Vector3.Distance(place(new Vector3(m.Bound[0] + m.Bound[3], m.Bound[1], m.Bound[2])), c)));
            if (m.Uvs == null) continue;
            // a part read on two maps leaves its dark triangles out: dark on one, it may emit on the other
            bool solid = m.Blend == BlendForm.Opaque && !m.Skinned;
            var self = NightGlow.LightTexture(m);
            if (self is { } lt && map(lt.Texture, lt.Alpha, 1f, -1f, 0f) is { } g)
                light.Add(m.Positions, m.Uvs, m.Indices, place, g.Map, g.W, g.H, true, solid && m.NightGlow == NightGlowForm.None);
            if (m.NightGlow != NightGlowForm.None && m.Textures.TryGetValue("base", out var bt) && !string.IsNullOrEmpty(bt))
            {
                var (k, lo, hi) = NightGlow.Param(m.NightGlow, m.NightGlowTop);
                if (map(bt, m.Blend != BlendForm.Opaque, k, lo, hi) is { } b)
                    light.Add(m.Positions, m.Uvs, m.Indices, place, b.Map, b.W, b.H, false, solid && self == null);
            }
        }
        if (bounds.Count == 0) return (default, 0, light);
        var mean = Vector3.Zero;
        foreach (var (c, _) in bounds) mean += c;
        mean /= bounds.Count;
        float reach = 0;
        foreach (var (c, r) in bounds) reach = MathF.Max(reach, Vector3.Distance(c, mean) + r);
        if (zmin <= zmax) light.Keep(zmin, zmax);
        if (light.Centre is { } head) return (head, MathF.Max(light.Size, MathF.Max(MinSize, LitShare * reach)), light);
        return (mean, reach, light);
    }

    // keeps the samples the light leaves from (the class): a self-lit part's when any, then off a standing or hanging lamp's
    // foot (zmin, zmax: the model's height, every part)
    void Keep(float zmin, float zmax)
    {
        if (samples.Exists(s => s.Glow)) samples.RemoveAll(s => !s.Glow);
        if (zmin >= -1f || zmax > 0.2f * (zmax - zmin) && -zmin > zmax)
        {
            float ground = MathF.Max(zmin, 0f), cut = ground + Foot * (zmax - ground);
            if (samples.Exists(s => s.P.Z > cut)) samples.RemoveAll(s => s.P.Z <= cut);
        }
        settled = false;
    }

    /// <summary>The solid triangles of the lit parts that emit nowhere they were read (nine floats each, as placed): with the
    /// parts that do not light, what shuts the light in where the lamp is painted in one mesh (its plate under the panes).
    /// Read from every part, kept or not.</summary>
    public float[] Dark => dark.ToArray();

    /// <summary>The centre of the light's source, or null when no light was found (<see cref="Weight"/> 0).</summary>
    public Vector3? Centre => Weight > 0 ? (sum / sw).ToVector3() : null;

    static double WeightOf(in Sample s) => s.Area * s.E;

    void Settle()
    {
        if (settled) return;
        sw = 0;
        sum = default;
        foreach (var s in samples)
        {
            double wt = WeightOf(s);
            sum += new Vector3d(s.P) * wt;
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
            foreach (var s in samples)
                d.Add((Vector3.Distance(s.P, c), WeightOf(s)));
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
        foreach (var s in samples)
        {
            var off = new Vector3(s.P.X - c.X, s.P.Y - c.Y, 0);
            if (off.LengthSquared() > 0 && Vector3.Dot(Vector3.Normalize(off), flat) > MathF.Sqrt(0.5f)) on += WeightOf(s);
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
        foreach (var s in samples)
        {
            acc += WeightOf(s);
            while (acc >= next && at.Count < k)
            {
                at.Add(s.P);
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
