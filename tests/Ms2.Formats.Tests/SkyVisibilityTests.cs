using System;
using System.Collections.Generic;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

[NonParallelizable]   // GC.GetAllocatedBytesForCurrentThread around the rays
public class SkyVisibilityTests
{
    // two triangles: the square from (x0, z0) to (x1, z1) at height y, the field's y-up
    static void Square(List<float> t, float x0, float z0, float x1, float z1, float y)
    {
        t.AddRange(new[] { x0, y, z0, x1, y, z0, x1, y, z1 });
        t.AddRange(new[] { x0, y, z0, x1, y, z1, x0, y, z1 });
    }

    // two triangles: the wall from (x0, z0) to (x1, z1) between heights y0 and y1
    static void Wall(List<float> t, float x0, float z0, float x1, float z1, float y0, float y1)
    {
        t.AddRange(new[] { x0, y0, z0, x1, y0, z1, x1, y1, z1 });
        t.AddRange(new[] { x0, y0, z0, x1, y1, z1, x0, y1, z0 });
    }

    // the probe holding (x, y, z): (V0, Vx, Vy, Vz)
    static (float V0, float Vx, float Vy, float Vz) At(SkyVisibility s, float x, float y, float z)
    {
        int i = (int)((x - s.X0) / s.Step), j = (int)((y - s.Y0) / s.Step), k = (int)((z - s.Z0) / s.Step);
        int o = ((j * s.Nz + k) * s.Nx + i) * 4;
        return (s.Probes[o], s.Probes[o + 1], s.Probes[o + 2], s.Probes[o + 3]);
    }

    [Test]
    public void TheDirectionsCoverTheSphereEvenly()
    {
        double sx = 0, sy = 0, sz = 0, up = 0;
        for (int i = 0; i < SkyVisibility.Rays; i++)
        {
            var (x, y, z) = SkyVisibility.Direction(i);
            Assert.That(x * x + y * y + z * z, Is.EqualTo(1f).Within(1e-5f), $"direction {i}");
            sx += x; sy += y; sz += z;
            if (y > 0) up++;
        }
        Assert.That(Math.Abs(sx) + Math.Abs(sy) + Math.Abs(sz), Is.LessThan(0.5), "the mean direction is about zero");
        Assert.That(up, Is.EqualTo(SkyVisibility.Rays / 2), "half look up");
    }

    /// <summary>A surface on open ground sees the whole sky facing up and none facing down; under a roof it sees none either
    /// way, and beside a wall facing it less than facing away.</summary>
    [Test]
    public void OpenGroundSeesTheSkyARoofHidesIt()
    {
        var t = new List<float>();
        Square(t, -12000, -5000, 14000, 5000, 0);         // the ground, past the reach around the open probe
        // a closed house: roof at 600, four walls from the ground, 4000 across about (10000, 0, 0)
        Square(t, 8000, -2000, 12000, 2000, 600);
        Wall(t, 8000, -2000, 12000, -2000, 0, 600);
        Wall(t, 8000, 2000, 12000, 2000, 0, 600);
        Wall(t, 8000, -2000, 8000, 2000, 0, 600);
        Wall(t, 12000, -2000, 12000, 2000, 0, 600);
        // a wall 4000 long and 2000 tall along z at x = 0
        Wall(t, 0, -2000, 0, 2000, 0, 2000);
        var sky = SkyVisibility.Bake(t.ToArray());
        Assert.That(sky, Is.Not.Null);
        Assert.That(sky.Step, Is.EqualTo(SkyVisibility.Cell));

        var open = At(sky, -7000, 50, 0);
        Assert.That(open.V0, Is.EqualTo(0.5f).Within(0.02f), "the ground hides the lower half");
        Assert.That(SkyVisibility.Facing(open.V0, open.Vx, open.Vy, open.Vz, 0, 1, 0), Is.GreaterThan(0.95f), "facing up");
        Assert.That(SkyVisibility.Facing(open.V0, open.Vx, open.Vy, open.Vz, 0, -1, 0), Is.LessThan(0.05f), "facing down");

        var inside = At(sky, 10000, 50, 0);
        Assert.That(inside.V0, Is.EqualTo(0f), "a closed house sees no sky");
        Assert.That(SkyVisibility.Facing(inside.V0, inside.Vx, inside.Vy, inside.Vz, 0, 1, 0), Is.EqualTo(0f));

        // just east of the wall: facing the wall (west) sees less than facing away (east)
        var beside = At(sky, 100, 50, 0);
        float west = SkyVisibility.Facing(beside.V0, beside.Vx, beside.Vy, beside.Vz, -1, 0, 0);
        float east = SkyVisibility.Facing(beside.V0, beside.Vx, beside.Vy, beside.Vz, 1, 0, 0);
        Assert.That(beside.V0, Is.LessThan(open.V0 - 0.05f), "the wall hides a share");
        Assert.That(west, Is.LessThan(east - 0.2f), $"west {west} east {east}");
    }

    [Test]
    public void AFieldTooBigSpacesItsProbesWider()
    {
        var t = new List<float>();
        Square(t, 0, 0, 30000, 30000, 0);
        Square(t, 0, 0, 1, 1, 2000);
        var sky = SkyVisibility.Bake(t.ToArray());
        Assert.That((long)sky.Nx * sky.Ny * sky.Nz, Is.LessThanOrEqualTo(SkyVisibility.MaxProbes));
        Assert.That(sky.Step, Is.GreaterThan(SkyVisibility.Cell));
        Assert.That(sky.Nx * sky.Step, Is.GreaterThanOrEqualTo(30000f), "the grid covers the field");
        Assert.That(SkyVisibility.Bake(new float[8]), Is.Null, "no triangle, no grid");
    }

    /// <summary>The hierarchy answers as testing every triangle does, for rays every way through a random soup.</summary>
    [Test]
    public void TheHierarchyAgreesWithEveryTriangle()
    {
        var rng = new Random(827);
        var t = new float[600 * 9];
        for (int i = 0; i < 600; i++)
        {
            float cx = rng.NextSingle() * 4000, cy = rng.NextSingle() * 1000, cz = rng.NextSingle() * 4000;
            for (int c = 0; c < 3; c++)
            {
                t[i * 9 + c * 3] = cx + (rng.NextSingle() - 0.5f) * 300;
                t[i * 9 + c * 3 + 1] = cy + (rng.NextSingle() - 0.5f) * 300;
                t[i * 9 + c * 3 + 2] = cz + (rng.NextSingle() - 0.5f) * 300;
            }
        }
        var bvh = new TriangleBvh(t);
        Assert.That(bvh.Triangles, Is.EqualTo(600));
        Assert.That(bvh.Nodes, Is.GreaterThan(1));
        int hits = 0;
        for (int r = 0; r < 2000; r++)
        {
            float ox = rng.NextSingle() * 4000, oy = rng.NextSingle() * 1000, oz = rng.NextSingle() * 4000;
            var (dx, dy, dz) = SkyVisibility.Direction(rng.Next(SkyVisibility.Rays));
            float reach = 200 + rng.NextSingle() * 2000;
            bool brute = false;
            for (int i = 0; i < 600 && !brute; i++) brute = Hit(t, i, ox, oy, oz, dx, dy, dz, reach);
            Assert.That(bvh.Occluded(ox, oy, oz, dx, dy, dz, 0f, reach), Is.EqualTo(brute), $"ray {r}");
            if (brute) hits++;
        }
        Assert.That(hits, Is.InRange(200, 1800), "the rays both meet and miss");
    }

    /// <summary>The nearest hit the hierarchy gives is the nearest of every triangle's, with that triangle's face.</summary>
    [Test]
    public void TheNearestHitIsTheNearestOfEveryTriangle()
    {
        var rng = new Random(827);
        var t = new float[600 * 9];
        for (int i = 0; i < 600; i++)
        {
            float cx = rng.NextSingle() * 4000, cy = rng.NextSingle() * 1000, cz = rng.NextSingle() * 4000;
            for (int c = 0; c < 3; c++)
            {
                t[i * 9 + c * 3] = cx + (rng.NextSingle() - 0.5f) * 300;
                t[i * 9 + c * 3 + 1] = cy + (rng.NextSingle() - 0.5f) * 300;
                t[i * 9 + c * 3 + 2] = cz + (rng.NextSingle() - 0.5f) * 300;
            }
        }
        var bvh = new TriangleBvh(t);
        int hits = 0;
        for (int r = 0; r < 2000; r++)
        {
            float ox = rng.NextSingle() * 4000, oy = rng.NextSingle() * 1000, oz = rng.NextSingle() * 4000;
            var (dx, dy, dz) = SkyVisibility.Direction(rng.Next(SkyVisibility.Rays));
            float reach = 200 + rng.NextSingle() * 2000;
            int best = -1;
            double near = reach;
            for (int i = 0; i < 600; i++)
                if (Hit(t, i, ox, oy, oz, dx, dy, dz, near, out double d)) { near = d; best = i; }
            int got = bvh.Closest(ox, oy, oz, dx, dy, dz, 0f, reach, null, out float tt, out float nx, out float ny, out float nz);
            if (best < 0) { Assert.That(got, Is.EqualTo(-1), $"ray {r} misses"); continue; }
            hits++;
            Assert.That(tt, Is.EqualTo((float)near).Within(0.05f), $"ray {r} distance");
            if (got != best) continue;   // two triangles at the same distance
            int o = best * 9;
            float e1x = t[o + 3] - t[o], e1y = t[o + 4] - t[o + 1], e1z = t[o + 5] - t[o + 2], e2x = t[o + 6] - t[o], e2y = t[o + 7] - t[o + 1], e2z = t[o + 8] - t[o + 2];
            float nl = MathF.Sqrt(nx * nx + ny * ny + nz * nz), l1 = MathF.Sqrt(e1x * e1x + e1y * e1y + e1z * e1z), l2 = MathF.Sqrt(e2x * e2x + e2y * e2y + e2z * e2z);
            Assert.That(nl, Is.GreaterThan(0f));
            Assert.That((nx * e1x + ny * e1y + nz * e1z) / (nl * l1), Is.EqualTo(0f).Within(1e-3f), $"ray {r} normal off the face");
            Assert.That((nx * e2x + ny * e2y + nz * e2z) / (nl * l2), Is.EqualTo(0f).Within(1e-3f), $"ray {r} normal off the face");
        }
        Assert.That(hits, Is.InRange(200, 1800), $"the rays both meet and miss ({hits})");
    }

    /// <summary>The bounce: a ray that meets a white wall sees what the wall's face sees of the sky, so a probe beside a lit
    /// wall sees more than the bare sky share; a black wall (albedo 0) gives the first pass's probes, and the bounce never
    /// gives more than the whole sky.</summary>
    [Test]
    public void ALitWallGivesBackTheSkyItSees()
    {
        var t = new List<float>();
        Square(t, -12000, -5000, 12000, 5000, 0);
        Wall(t, 0, -2000, 0, 2000, 0, 2000);
        var tris = t.ToArray();
        int n = tris.Length / 9;
        var bare = SkyVisibility.Bake(tris);
        var black = SkyVisibility.Bake(tris, albedo: new float[n]);
        var white = new float[n];
        Array.Fill(white, 1f);
        var lit = SkyVisibility.Bake(tris, albedo: white);
        var grey = new float[n];
        Array.Fill(grey, 0.5f);
        var half = SkyVisibility.Bake(tris, albedo: grey);
        Assert.That(black.Probes, Is.EqualTo(bare.Probes).Within(1e-6f), "albedo 0 adds nothing");

        var b = At(bare, 100, 50, 0);
        var w = At(lit, 100, 50, 0);
        var g = At(half, 100, 50, 0);
        float bareWest = SkyVisibility.Facing(b.V0, b.Vx, b.Vy, b.Vz, -1, 0, 0), litWest = SkyVisibility.Facing(w.V0, w.Vx, w.Vy, w.Vz, -1, 0, 0);
        float halfWest = SkyVisibility.Facing(g.V0, g.Vx, g.Vy, g.Vz, -1, 0, 0);
        Assert.That(litWest, Is.GreaterThan(bareWest + 0.1f), $"facing the white wall: {bareWest} -> {litWest}");
        Assert.That(halfWest, Is.InRange(bareWest + 0.02f, litWest - 0.02f), "a grey wall between");
        Assert.That(w.V0, Is.LessThanOrEqualTo(1f));
        // far from the wall the ground (albedo 1 too) gives back the open sky it sees: the lower half lights
        var openBare = At(bare, -7000, 50, 0);
        var openLit = At(lit, -7000, 50, 0);
        Assert.That(SkyVisibility.Facing(openBare.V0, openBare.Vx, openBare.Vy, openBare.Vz, 0, -1, 0), Is.LessThan(0.05f));
        Assert.That(SkyVisibility.Facing(openLit.V0, openLit.Vx, openLit.Vy, openLit.Vz, 0, -1, 0), Is.GreaterThan(0.8f), "facing a white open ground");
        Assert.That(SkyVisibility.Facing(openLit.V0, openLit.Vx, openLit.Vy, openLit.Vz, 0, 1, 0), Is.GreaterThan(0.95f), "facing up stays");
    }

    /// <summary>The CPU read of the probes is the texture's linear filter: at a probe's centre that probe, halfway between
    /// two the mean, clamped past the edge.</summary>
    [Test]
    public void TheProbeReadIsTrilinear()
    {
        var t = new List<float>();
        Square(t, -3000, -3000, 3000, 3000, 0);
        Wall(t, 0, -1000, 0, 1000, 0, 1000);
        var sky = SkyVisibility.Bake(t.ToArray());
        float cx = sky.X0 + 10.5f * sky.Step, cy = sky.Y0 + 2.5f * sky.Step, cz = sky.Z0 + 20.5f * sky.Step;
        var p = At(sky, cx, cy, cz);
        var q = At(sky, cx + sky.Step, cy, cz);
        var s = sky.Sample(cx, cy, cz);
        Assert.That(s.V0, Is.EqualTo(p.V0).Within(1e-5f));
        var m = sky.Sample(cx + sky.Step / 2, cy, cz);
        Assert.That(m.V0, Is.EqualTo((p.V0 + q.V0) / 2).Within(1e-5f));
        Assert.That(m.Vx, Is.EqualTo((p.Vx + q.Vx) / 2).Within(1e-5f));
        var e = sky.Sample(sky.X0 - 5000, sky.Y0 + 0.5f * sky.Step, sky.Z0 + 0.5f * sky.Step);
        Assert.That(e.V0, Is.EqualTo(At(sky, sky.X0, sky.Y0, sky.Z0).V0).Within(1e-5f), "clamped at the edge");
    }

    static bool Hit(float[] t, int i, double ox, double oy, double oz, double dx, double dy, double dz, double reach) =>
        Hit(t, i, ox, oy, oz, dx, dy, dz, reach, out _);

    // one triangle, either side, between 0 and reach (double precision)
    static bool Hit(float[] t, int i, double ox, double oy, double oz, double dx, double dy, double dz, double reach, out double d)
    {
        d = 0;
        int o = i * 9;
        double ax = t[o], ay = t[o + 1], az = t[o + 2];
        double e1x = t[o + 3] - ax, e1y = t[o + 4] - ay, e1z = t[o + 5] - az, e2x = t[o + 6] - ax, e2y = t[o + 7] - ay, e2z = t[o + 8] - az;
        double px = dy * e2z - dz * e2y, py = dz * e2x - dx * e2z, pz = dx * e2y - dy * e2x;
        double det = e1x * px + e1y * py + e1z * pz;
        if (Math.Abs(det) < 1e-9) return false;
        double sx = ox - ax, sy = oy - ay, sz = oz - az, u = (sx * px + sy * py + sz * pz) / det;
        if (u < 0 || u > 1) return false;
        double qx = sy * e1z - sz * e1y, qy = sz * e1x - sx * e1z, qz = sx * e1y - sy * e1x, v = (dx * qx + dy * qy + dz * qz) / det;
        if (v < 0 || u + v > 1) return false;
        d = (e2x * qx + e2y * qy + e2z * qz) / det;
        return d > 0 && d < reach;
    }

    [Test]
    public void ARayMeetsEitherSideWithinItsReach()
    {
        var t = new List<float>();
        Square(t, -100, -100, 100, 100, 500);
        var bvh = new TriangleBvh(t.ToArray());
        Assert.That(bvh.Occluded(0, 0, 0, 0, 1, 0, 0, 1000), Is.True, "from below");
        Assert.That(bvh.Occluded(0, 1000, 0, 0, -1, 0, 0, 1000), Is.True, "from above");
        Assert.That(bvh.Occluded(0, 0, 0, 0, 1, 0, 0, 400), Is.False, "short of it");
        Assert.That(bvh.Occluded(300, 0, 0, 0, 1, 0, 0, 1000), Is.False, "beside it");
        Assert.That(bvh.Occluded(0, 0, 0, 0, -1, 0, 0, 1000), Is.False, "away from it");
    }

    [Test]
    public void FacingClampsToTheWholeSky()
    {
        Assert.That(SkyVisibility.Facing(1, 0, 3, 0, 0, 1, 0), Is.EqualTo(1f));
        Assert.That(SkyVisibility.Facing(0, 0, 3, 0, 0, -1, 0), Is.EqualTo(0f));
        Assert.That(SkyVisibility.Facing(0.5f, 0, 0, 0, 0, 1, 0), Is.EqualTo(0.5f));
    }

    /// <summary>The shader evaluates a probe as <see cref="SkyVisibility.Facing"/> does, takes it at the night share only, and
    /// not where the ray traced occlusion already took the same ambient.</summary>
    [Test]
    public void TheShaderReadsTheProbesAtTheNightShare()
    {
        string shader = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("shaders", "field_lit.gdshader"));
        foreach (var line in new[]
        {
            "if (ms2_sky_night > 0.0) {",
            "vec4 sky_v = texture(ms2_sky_vis, sky_p.xzy);",
            "float sky_open = clamp(sky_v.x + (2.0 / 3.0) * dot(sky_v.yzw, sky_n), 0.0, 1.0);",
            "float sky_lose = ms2_sky_night * (1.0 - sky_open);",
            "vec3 sky_l = ms2_lamp_lin(c), sky_r = ms2_lamp_lin(c - sky_keep * (sky_amb - dif * ms2_sun_ambient * sky_ndl) * t.rgb);",
            "c = ms2_lamp_gamma(sky_l - sky_lose * (sky_l - sky_r));",
            "vec3 sky_l0 = ms2_lamp_lin(c0), sky_r0 = ms2_lamp_lin(c0 - sky_keep * sky_amb * t.rgb);",
            "c0 = ms2_lamp_gamma(sky_l0 - sky_lose * (sky_l0 - sky_r0));",
            "sky_keep = 1.0 - occ;",
        })
            Assert.That(shader, Does.Contain(FieldLightShaderMirrorTests.Flat(line)), line);
    }

    /// <summary>The share of the ambient the sky does not give is taken in linear light, as the path tracer's sky adds: a
    /// grey lit by its ambient alone, seeing half the sky, keeps half its light (taken off the gamma colour it kept a fifth);
    /// no loss or no ambient leaves the colour as it was, a whole loss leaves the rest of it.</summary>
    [Test]
    public void TheUnseenSkyIsTakenInLinearLight()
    {
        static double Lin(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        Assert.That(Lin(SkyVisibility.Seen(0.5f, 0.5f, 0.5f)), Is.EqualTo(0.5 * Lin(0.5)).Within(1e-4), "half the sky, all ambient");
        Assert.That(Lin(SkyVisibility.Seen(0.6f, 0.2f, 0.25f)), Is.EqualTo(Lin(0.6) - 0.25 * (Lin(0.6) - Lin(0.4))).Within(1e-4), "a quarter of the ambient's step");
        Assert.That(SkyVisibility.Seen(0.7f, 0.3f, 0f), Is.EqualTo(0.7f).Within(1e-4), "nothing lost");
        Assert.That(SkyVisibility.Seen(0.7f, 0f, 1f), Is.EqualTo(0.7f).Within(1e-4), "no ambient");
        Assert.That(SkyVisibility.Seen(0.7f, 0.3f, 1f), Is.EqualTo(0.4f).Within(1e-4), "all of it");
    }

    // an alpha map w by h: alpha 255 on the left half, 0 on the right
    static byte[] HalfMap(int w, int h)
    {
        var a = new byte[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w / 2; x++) a[y * w + x] = 255;
        return a;
    }

    /// <summary>A cutout triangle stops a ray where its map keeps the pixel and lets it through a hole, by the mesh's test
    /// function and reference against the alpha times the material's, the map repeating as its sampler.</summary>
    [Test]
    public void ACutoutHoleLetsTheSkyThrough()
    {
        var t = new List<float>();
        Square(t, -100, -100, 100, 100, 500);   // u along x (0 at -100, 1 at 100), v along z
        var bvh = new TriangleBvh(t.ToArray());
        var cuts = new CutoutMaps(2);
        // discard below 0.5 (the usual cutout): left half kept, right half a hole
        int m = cuts.AddMap(HalfMap(8, 8), 8, 8, 1f, 0.5f, false, true, false);
        for (int i = 0; i < 2; i++)
        {
            int o = i * 9;
            float U(int c) => (t[o + c * 3] + 100) / 200f;
            float V(int c) => (t[o + c * 3 + 2] + 100) / 200f;
            cuts.Set(i, m, U(0), V(0), U(1), V(1), U(2), V(2));
        }
        Assert.That(cuts.Cutouts, Is.EqualTo(2));
        Assert.That(bvh.Occluded(-60, 0, 0, 0, 1, 0, 0, 1000, cuts), Is.True, "the kept half blocks");
        Assert.That(bvh.Occluded(60, 0, 0, 0, 1, 0, 0, 1000, cuts), Is.False, "the hole lets it through");
        Assert.That(bvh.Occluded(60, 0, 0, 0, 1, 0, 0, 1000), Is.True, "without the maps the whole square blocks");

        // the material's alpha takes the kept half under the reference too
        var faded = new CutoutMaps(2);
        int f = faded.AddMap(HalfMap(8, 8), 8, 8, 0.4f, 0.5f, false, true, false);
        // the map repeating: u from 2 to 3 reads it as 0 to 1
        for (int i = 0; i < 2; i++) faded.Set(i, f, 2f, 0f, 3f, 0f, 3f, 1f);
        Assert.That(bvh.Occluded(-60, 0, 0, 0, 1, 0, 0, 1000, faded), Is.False, "0.4 of 1 is under 0.5");
        Assert.That(faded.Kept(0, 0.1f, 0f), Is.False);

        // the test the other way: discard above the reference keeps the hole and drops the solid half
        var above = new CutoutMaps(1);
        int a = above.AddMap(HalfMap(8, 8), 8, 8, 1f, 0.5f, true, false, false);
        above.Set(0, a, 2.1f, 0f, 2.6f, 0f, 2.6f, 1f);   // repeating: u 0.1 at the first corner, 0.6 at the others
        Assert.That(above.Kept(0, 0f, 0f), Is.False, "u 0.1 is solid, discarded above");
        Assert.That(above.Kept(0, 0.5f, 0.5f), Is.True, "u 0.6 is the hole, kept");
        Assert.That(new CutoutMaps(1).Kept(0, 0.3f, 0.3f), Is.True, "a triangle without a map is opaque");
    }

    /// <summary>The bake alpha tests the casters' cutouts: under a cutout roof whose map is all hole the probe sees the sky as
    /// in the open, under the same roof without its map none.</summary>
    [Test]
    public void TheBakeTracesThroughCutoutHoles()
    {
        var t = new List<float>();
        Square(t, -6000, -6000, 6000, 6000, 0);
        Square(t, -4000, -4000, 4000, 4000, 600);   // triangles 2 and 3: the canopy
        var cuts = new CutoutMaps(4);
        int hole = cuts.AddMap(new byte[4], 2, 2, 1f, 0.5f, false, true, false);
        cuts.Set(2, hole, 0, 0, 1, 0, 1, 1);
        cuts.Set(3, hole, 0, 0, 1, 1, 0, 1);
        var open = SkyVisibility.Bake(t.ToArray(), cuts);
        var closed = SkyVisibility.Bake(t.ToArray());
        var o = At(open, 0, 300, 0);
        var c = At(closed, 0, 300, 0);
        Assert.That(SkyVisibility.Facing(o.V0, o.Vx, o.Vy, o.Vz, 0, 1, 0), Is.GreaterThan(0.95f), "through the holes");
        Assert.That(SkyVisibility.Facing(c.V0, c.Vx, c.Vy, c.Vz, 0, 1, 0), Is.LessThan(0.3f), "under the solid canopy");
    }

    /// <summary>The bake takes the cutouts the ray traced structure takes (RtCasterSet.Cutout, not the opacity-map ones) and
    /// samples its texture as field_lit's base map does (the alpha channel of the base texture).</summary>
    [Test]
    public void TheBakeTakesTheTracedStructuresCutouts()
    {
        string sight = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "SkySight.cs"));
        foreach (var line in new[]
        {
            "bool cut = RtCasterSet.Cutout(m) && !RtCasterSet.OpacityNotBaseAlpha(m) && m.Uvs.Length >= m.Positions.Length / 3 * 2;",
            "meshAlbedo[mi] = map.Albedo;",
            "meshMap[mi] = cuts.AddMap(map.A, map.W, map.H, m.MaterialAlpha, m.AlphaTestRef, above, below, equal);",
            "var sky = SkyVisibility.Bake(tris, cuts, token, albedo: albedo, scheduler: LowPriorityThreads.Shared);",
            "albedo[tri] = al;",
        })
            Assert.That(sight, Does.Contain(FieldLightShaderMirrorTests.Flat(line)), line);
    }

    /// <summary>The bake waits for the dusk: the field holds its casters (gathered only with the night option on and the
    /// cycle running there) and starts the bake at the first night share over 0, the dusk beginning or an entry at night;
    /// by day the share is 0 all the way, so a day visit bakes nothing.</summary>
    [Test]
    public void TheBakeWaitsForTheDusk()
    {
        string sight = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "SkySight.cs"));
        foreach (var line in new[]
        {
            "internal static bool Bakes(float night) => night > 0f;",
            "SkySight(RtCasterSet casters, Func<string, Image> decode) { this.casters = casters; this.decode = decode; }",
            "if (casters != null && Bakes(share)) Begin();",
            "if (casters != null) return false;",
            "public void Release() { casters = null; decode = null; cancel.Cancel(); if (texture != null) {",
        })
            Assert.That(sight, Does.Contain(FieldLightShaderMirrorTests.Flat(line)), line);
        // the one task is Begin's, on the low priority threads, and the bake's parts run on them too
        int begin = sight.IndexOf("void Begin()", StringComparison.Ordinal);
        Assert.That(begin, Is.GreaterThan(0));
        Assert.That(sight, Does.Not.Contain("Task.Run("));
        Assert.That(sight.IndexOf("Task.Factory.StartNew(", StringComparison.Ordinal), Is.GreaterThan(begin));
        Assert.That(sight.IndexOf("Task.Factory.StartNew(", StringComparison.Ordinal), Is.EqualTo(sight.LastIndexOf("Task.Factory.StartNew(", StringComparison.Ordinal)));
        Assert.That(sight, Does.Contain("}, token, TaskCreationOptions.DenyChildAttach, LowPriorityThreads.Shared);"));
        string field = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "Field.cs"));
        Assert.That(field, Does.Contain("bool dayNightHere = Settings.DayNight && DayNightFields.Applies(fd, BgDay(dayNightXBlock));"));
        Assert.That(field, Does.Contain("fb.SkyCasters = skyCasters = dayNightHere ? new RtCasterSet() : null;"));
        string dn = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "Field.DayNight.cs"));
        Assert.That(dn, Does.Contain("skySight?.SetNight(pt == null ? s.Night : 0f);"));
        // the day: no night share from the morning to the evening; the dusk and the night: some
        for (double t = 0.31; t <= 0.69; t += 0.01)
            Assert.That(DayNight.At(t).Night, Is.Zero, $"time {t:0.00}");
        foreach (double t in new[] { 0.72, 0.75, 0.0, 0.25, 0.28 })
            Assert.That(DayNight.At(t).Night, Is.GreaterThan(0f), $"time {t:0.00}");
    }

    /// <summary>The texture's frame and the field's exit: the half float slices are built on the worker with the bake (the
    /// frame that makes the texture only wraps them), the slices' images are disposed once the texture holds its copy, and
    /// Release points the global at a 1x1x1 texture before it frees the field's, then lets the cancel source go once no
    /// bake can read its token. The bake takes half the cores.</summary>
    [Test]
    public void TheTextureFrameAndTheExitFreeWhatTheyHold()
    {
        string sight = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "SkySight.cs"));
        foreach (var line in new[]
        {
            "byte[][] halfSlices = sky == null ? null : HalfSlices(sky);",
            "return (sky, halfSlices);",
            "foreach (var bytes in halfSlices) slices.Add(Image.CreateFromData(sky.Nx, sky.Nz, false, Image.Format.Rgbah, bytes));",
            "texture.Create(Image.Format.Rgbah, sky.Nx, sky.Nz, sky.Ny, false, slices);",
            "foreach (var slice in slices) slice.Dispose();",
            "if (texture != null) { Publish(0f); RenderingServer.GlobalShaderParameterSet(VisName, Empty3D); texture.Dispose(); } texture = null;",
            "if (bake == null || bake.IsCompleted) cancel.Dispose(); else bake.ContinueWith(_ => cancel.Dispose());",
            "empty3D.Create(Image.Format.Rgbah, 1, 1, 1, false, new Godot.Collections.Array<Image> { empty });",
        })
            Assert.That(sight, Does.Contain(FieldLightShaderMirrorTests.Flat(line)), line);
        // Poll converts nothing itself: the one Half conversion is HalfSlices', on the worker
        int poll = sight.IndexOf("public bool Poll()", StringComparison.Ordinal);
        Assert.That(poll, Is.GreaterThan(0));
        Assert.That(sight.IndexOf("(Half)", poll, StringComparison.Ordinal), Is.LessThan(0));
        Assert.That(sight.IndexOf("(Half)", StringComparison.Ordinal), Is.GreaterThan(sight.IndexOf("static byte[][] HalfSlices(", StringComparison.Ordinal)));
        string bake = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("..", "src", "Ms2.Formats", "World", "SkyVisibility.cs"));
        Assert.That(bake, Does.Contain("MaxDegreeOfParallelism = threads > 0 ? threads : Math.Max(1, Environment.ProcessorCount / 2),"));
        Assert.That(bake, Does.Contain("TaskScheduler = scheduler ?? TaskScheduler.Default,"));
        // half floats hold the probes (0..1 shares and albedo) to 1e-3, so the slices lose nothing the shader shows
        var t = new List<float>();
        Square(t, -1000, -1000, 1000, 1000, 0);
        var sky = SkyVisibility.Bake(t.ToArray(), threads: 2);
        var probes = sky.Probes;
        for (int j = 0; j < sky.Ny; j++)
            for (int q = 0; q < sky.Nx * sky.Nz * 4; q += 7)
                Assert.That((float)(Half)probes[j * sky.Nx * sky.Nz * 4 + q], Is.EqualTo(probes[j * sky.Nx * sky.Nz * 4 + q]).Within(1e-3f));
    }

    [Test]
    public void ARayAllocatesNothing()
    {
        var t = new List<float>();
        Square(t, -1000, -1000, 1000, 1000, 0);
        Square(t, -100, -100, 100, 100, 500);
        var bvh = new TriangleBvh(t.ToArray());
        Rays(bvh, 200);
        long least = long.MaxValue;
        for (int pass = 0; pass < 5 && least != 0; pass++) least = Math.Min(least, Rays(bvh, 2000));
        Assert.That(least, Is.EqualTo(0));
    }

    static long Rays(TriangleBvh bvh, int count)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < count; i++)
        {
            var (x, y, z) = SkyVisibility.Direction(i % SkyVisibility.Rays);
            bvh.Occluded(i % 50, 50, 0, x, y, z, 0f, 3000f);
            bvh.Closest(i % 50, 50, 0, x, y, z, 0f, 3000f, null, out _, out _, out _, out _);
        }
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
