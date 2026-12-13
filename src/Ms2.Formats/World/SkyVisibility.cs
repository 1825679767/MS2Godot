using System;
using System.Threading;
using System.Threading.Tasks;

namespace Ms2.Formats.World;

/// <summary>
/// How much of the sky each point of a field sees, for the raster's night ambient (field_lit.gdshader): a grid of probes
/// over the field's shadow casters, each tracing <see cref="Rays"/> directions spread evenly over the sphere out to
/// <see cref="Reach"/> against the casters (<see cref="TriangleBvh"/>), kept as its constant and linear terms (L1, as
/// <see cref="LampGrid.Sight"/>): (V0, Vx, Vy, Vz) with V0 the open share and (Vx, Vy, Vz) three times the mean open
/// direction. A surface facing n sees a + 2/3 (b . n) of the sky over its cosine-weighted hemisphere (<see cref="Facing"/>).
/// <para>Not the client's (it has no night): the path tracer's night ambient comes from the sky, so a street between houses
/// or under a canopy gets only the share of the sky it sees, and the raster's ambient had no such term (its whole night
/// ambient lit every surface as an open field). By day the client's look stays: the shader takes it at the night share
/// only.</para>
/// <para>With the casters' albedo the bake takes one bounce, as the path tracer's rays bounce: a ray that meets a caster sees
/// the sky light the caster reflects, its albedo times the sky the caster's face sees (the first pass's probes there, as the
/// shader reads them), where without it the ray sees nothing. A street between lit walls then keeps the share of its night
/// ambient the walls give back.</para>
/// <para>The probes stand on <see cref="Cell"/> (grown when a field is too big for <see cref="MaxProbes"/>), probe
/// (i, j, k) at <see cref="X0"/> + (i + 0.5) cell, and so on, the field's y-up.</para>
/// </summary>
public sealed class SkyVisibility
{
    /// <summary>The directions each probe traces.</summary>
    public const int Rays = 64;
    /// <summary>How far a probe's ray looks for a caster (field units): what the ray traced ambient occlusion matched the
    /// path tracer's night with.</summary>
    public const float Reach = 3000f;
    /// <summary>The probe spacing (field units) a field starts with.</summary>
    public const float Cell = 100f;
    /// <summary>The most probes a field takes; a bigger field spaces them wider.</summary>
    public const int MaxProbes = 1 << 20;

    public readonly int Nx, Ny, Nz;
    public readonly float X0, Y0, Z0, Step;
    /// <summary>Four floats a probe (V0, Vx, Vy, Vz), x fastest, then z, then y (one image per height).</summary>
    public readonly float[] Probes;

    SkyVisibility(int nx, int ny, int nz, float x0, float y0, float z0, float step)
    {
        Nx = nx; Ny = ny; Nz = nz; X0 = x0; Y0 = y0; Z0 = z0; Step = step;
        Probes = new float[nx * ny * nz * 4];
    }

    /// <summary>The share of the sky a surface facing (<paramref name="nx"/>, <paramref name="ny"/>, <paramref name="nz"/>)
    /// sees by its cosine-weighted hemisphere, from a probe's (V0, Vx, Vy, Vz): what field_lit.gdshader evaluates.</summary>
    public static float Facing(float v0, float vx, float vy, float vz, float nx, float ny, float nz) =>
        Math.Clamp(v0 + 2f / 3f * (vx * nx + vy * ny + vz * nz), 0f, 1f);

    /// <summary>A channel of the client's gamma colour <paramref name="c"/> after the sky term takes <paramref name="lose"/>
    /// (the night share times the share of the sky not seen) of its ambient, whose gamma share of <paramref name="c"/> is
    /// <paramref name="ambient"/>: taken in linear light, of the linear step the ambient adds to the rest of the colour, as
    /// the path tracer's sky light adds (what field_lit.gdshader evaluates).</summary>
    public static float Seen(float c, float ambient, float lose)
    {
        float l = Linear(c), r = Linear(c - ambient);
        return Gamma(l - lose * (l - r));
    }

    // the sRGB decode and encode of the shader's ms2_lamp_lin and ms2_lamp_gamma
    static float Linear(float c)
    {
        c = MathF.Max(c, 0f);
        return c < 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
    }

    static float Gamma(float c)
    {
        c = MathF.Max(c, 0f);
        return c < 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
    }

    /// <summary>The <paramref name="i"/>th of <see cref="Rays"/> directions spread evenly over the sphere.</summary>
    public static (float X, float Y, float Z) Direction(int i)
    {
        double golden = Math.PI * (3 - Math.Sqrt(5));
        double y = 1 - (2.0 * i + 1) / Rays, r = Math.Sqrt(1 - y * y), phi = golden * i;
        return ((float)(r * Math.Cos(phi)), (float)y, (float)(r * Math.Sin(phi)));
    }

    /// <summary>A probe grid's (V0, Vx, Vy, Vz) at (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>),
    /// trilinear between the probes and clamped at the grid's edge, as the shader's linear filter reads the texture.</summary>
    public (float V0, float Vx, float Vy, float Vz) Sample(float x, float y, float z) => Sample(Probes, x, y, z);

    (float, float, float, float) Sample(float[] probes, float x, float y, float z)
    {
        float gx = Math.Clamp((x - X0) / Step - 0.5f, 0f, Nx - 1), gy = Math.Clamp((y - Y0) / Step - 0.5f, 0f, Ny - 1), gz = Math.Clamp((z - Z0) / Step - 0.5f, 0f, Nz - 1);
        int i0 = (int)gx, j0 = (int)gy, k0 = (int)gz;
        int i1 = Math.Min(i0 + 1, Nx - 1), j1 = Math.Min(j0 + 1, Ny - 1), k1 = Math.Min(k0 + 1, Nz - 1);
        float fx = gx - i0, fy = gy - j0, fz = gz - k0;
        float a = 0, b = 0, c = 0, d = 0;
        for (int q = 0; q < 8; q++)
        {
            int i = (q & 1) == 0 ? i0 : i1, j = (q & 2) == 0 ? j0 : j1, k = (q & 4) == 0 ? k0 : k1;
            float w = ((q & 1) == 0 ? 1 - fx : fx) * ((q & 2) == 0 ? 1 - fy : fy) * ((q & 4) == 0 ? 1 - fz : fz);
            int o = ((j * Nz + k) * Nx + i) * 4;
            a += probes[o] * w; b += probes[o + 1] * w; c += probes[o + 2] * w; d += probes[o + 3] * w;
        }
        return (a, b, c, d);
    }

    /// <summary>Bakes the probes over <paramref name="triangles"/> (nine floats each, the field's y-up), the cutout ones
    /// alpha tested by <paramref name="cuts"/> (as the ray traced structure tests them), with one bounce off them when
    /// <paramref name="albedo"/> (one a triangle, 0..1) is given. Null with no triangles. Runs on <paramref name="scheduler"/>'s
    /// threads (the game's: <see cref="LowPriorityThreads.Shared"/>), else the thread pool's, <paramref name="threads"/> of
    /// them, else half the cores (the game's frames go on beside it); <paramref name="cancel"/> stops it (then it throws).</summary>
    public static SkyVisibility Bake(float[] triangles, CutoutMaps cuts = null, CancellationToken cancel = default, int threads = 0, float[] albedo = null,
        TaskScheduler scheduler = null)
    {
        if (triangles == null || triangles.Length < 9) return null;
        float lx = float.MaxValue, ly = float.MaxValue, lz = float.MaxValue, hx = float.MinValue, hy = float.MinValue, hz = float.MinValue;
        for (int i = 0; i + 2 < triangles.Length; i += 3)
        {
            lx = MathF.Min(lx, triangles[i]); ly = MathF.Min(ly, triangles[i + 1]); lz = MathF.Min(lz, triangles[i + 2]);
            hx = MathF.Max(hx, triangles[i]); hy = MathF.Max(hy, triangles[i + 1]); hz = MathF.Max(hz, triangles[i + 2]);
        }
        float step = Cell;
        int nx, ny, nz;
        while (true)
        {
            nx = Math.Max(1, (int)MathF.Ceiling((hx - lx) / step));
            ny = Math.Max(1, (int)MathF.Ceiling((hy - ly) / step) + 1);
            nz = Math.Max(1, (int)MathF.Ceiling((hz - lz) / step));
            if ((long)nx * ny * nz <= MaxProbes) break;
            step *= 1.25f;
        }
        var sky = new SkyVisibility(nx, ny, nz, lx, ly, lz, step);
        var bvh = new TriangleBvh(triangles);
        var dirs = new float[Rays * 3];
        for (int i = 0; i < Rays; i++) { var (x, y, z) = Direction(i); dirs[i * 3] = x; dirs[i * 3 + 1] = y; dirs[i * 3 + 2] = z; }
        var opt = new ParallelOptions
        {
            CancellationToken = cancel,
            MaxDegreeOfParallelism = threads > 0 ? threads : Math.Max(1, Environment.ProcessorCount / 2),   // half the cores: the game's frames keep the rest
            TaskScheduler = scheduler ?? TaskScheduler.Default,
        };
        Parallel.For(0, ny * nz, opt, row =>
        {
            int j = row / nz, k = row % nz;
            float py = ly + (j + 0.5f) * step, pz = lz + (k + 0.5f) * step;
            for (int i = 0; i < nx; i++)
            {
                float px = lx + (i + 0.5f) * step;
                float v0 = 0, vx = 0, vy = 0, vz = 0;
                for (int r = 0; r < Rays; r++)
                {
                    float dx = dirs[r * 3], dy = dirs[r * 3 + 1], dz = dirs[r * 3 + 2];
                    if (bvh.Occluded(px, py, pz, dx, dy, dz, 0f, Reach, cuts)) continue;
                    v0 += 1; vx += dx; vy += dy; vz += dz;
                }
                int o = ((j * nz + k) * nx + i) * 4;
                float s = 3f / Rays;
                sky.Probes[o] = v0 / Rays;
                sky.Probes[o + 1] = vx * s;
                sky.Probes[o + 2] = vy * s;
                sky.Probes[o + 3] = vz * s;
            }
        });
        if (albedo == null) return sky;

        // the bounce: each ray's nearest caster gives back its albedo times the first pass's sky at its face
        var first = (float[])sky.Probes.Clone();
        Parallel.For(0, ny * nz, opt, row =>
        {
            int j = row / nz, k = row % nz;
            float py = ly + (j + 0.5f) * step, pz = lz + (k + 0.5f) * step;
            for (int i = 0; i < nx; i++)
            {
                float px = lx + (i + 0.5f) * step;
                float v0 = 0, vx = 0, vy = 0, vz = 0;
                for (int r = 0; r < Rays; r++)
                {
                    float dx = dirs[r * 3], dy = dirs[r * 3 + 1], dz = dirs[r * 3 + 2];
                    float w = 1f;
                    int hit = bvh.Closest(px, py, pz, dx, dy, dz, 0f, Reach, cuts, out float t, out float hx2, out float hy2, out float hz2);
                    if (hit >= 0)
                    {
                        float len = MathF.Sqrt(hx2 * hx2 + hy2 * hy2 + hz2 * hz2);
                        if (len <= 0f) continue;
                        float fn = hx2 * dx + hy2 * dy + hz2 * dz > 0f ? -1f / len : 1f / len;   // the face the ray meets
                        float fx = hx2 * fn, fy = hy2 * fn, fz = hz2 * fn;
                        var (a, b, c, d) = sky.Sample(first, px + dx * t + fx * step, py + dy * t + fy * step, pz + dz * t + fz * step);
                        w = albedo[hit] * Facing(a, b, c, d, fx, fy, fz);
                    }
                    v0 += w; vx += w * dx; vy += w * dy; vz += w * dz;
                }
                int o = ((j * nz + k) * nx + i) * 4;
                float s = 3f / Rays;
                sky.Probes[o] = v0 / Rays;
                sky.Probes[o + 1] = vx * s;
                sky.Probes[o + 2] = vy * s;
                sky.Probes[o + 3] = vz * s;
            }
        });
        return sky;
    }
}
