using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Pixels;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Where a night lamp's light comes from (<see cref="LampHead"/>): the centre of what its lit parts emit on their
/// texture, not the middle of their bounds.</summary>
[DataFixture]
public class LampHeadTests
{
    // a 2 by 2 emission map: the top row (uv v 0..0.5) lit, the bottom one dark
    static readonly float[] TopLit = { 1f, 1f, 0f, 0f };

    // a quad standing in x-z from z 0 to 100, its uv v running 1 at the bottom to 0 at the top (as textures map a post)
    static readonly float[] Post = { -10, 0, 0, 10, 0, 0, 10, 0, 100, -10, 0, 100 };
    static readonly float[] PostUv = { 0, 1, 1, 1, 1, 0, 0, 0 };
    static readonly int[] Quad = { 0, 1, 2, 0, 2, 3 };

    [Test]
    public void HeadIsWhereTheTextureEmits()
    {
        var light = new LampHead();
        light.Add(Post, PostUv, Quad, v => v, TopLit, 2, 2);
        Assert.That(light.Centre, Is.Not.Null);
        Assert.That(light.Centre!.Value.Z, Is.InRange(70f, 80f));   // the lit top half's middle, not the quad's (50)
        Assert.That(Math.Abs(light.Centre.Value.X), Is.LessThan(2f));
        Assert.That(light.Size, Is.LessThan(30f));
    }

    // a 2 by 4 map down a post: a white pane on top, pale trim lit by the same mask under it, two dark rows
    static readonly float[] PaneOverTrim = { 0.95f, 0.95f, 0.55f, 0.55f, 0f, 0f, 0f, 0f };

    [Test]
    public void HeadIsWhereTheLightIsBrightest()
    {
        var light = new LampHead();
        light.Add(Post, PostUv, Quad, v => v, PaneOverTrim, 2, 4);
        // each texel weighs what it emits: the pane (z 75 to 100) 0.95, the trim (z 50 to 75) 0.55, so the centre is at
        // (87.5 x 0.95 + 62.5 x 0.55) / 1.5 = 78.3, above the lit half's middle (75)
        Assert.That(light.Centre!.Value.Z, Is.InRange(77f, 80f));
        Assert.That(light.Size, Is.LessThan(30f));
    }

    // a lamp standing on the ground: a wide plinth face (z 0 to 4, 60 across) and its glass (z 90 to 100, 20 across), both
    // fully lit on their texture
    static readonly float[] PlinthAndGlass = { -30, 0, 0, 30, 0, 0, 30, 0, 4, -30, 0, 4, -10, 0, 90, 10, 0, 90, 10, 0, 100, -10, 0, 100 };
    static readonly float[] PlinthAndGlassUv = { 0, 1, 1, 1, 1, 0, 0, 0, 0, 1, 1, 1, 1, 0, 0, 0 };
    static readonly int[] TwoQuads = { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 };

    /// <summary>A standing lamp does not light from its foot: a lit plinth rim in the lowest <see cref="LampHead.Foot"/> of
    /// its height drew the head down to z 44 (its wide face outweighed the glass); left out, the head is the glass's middle.
    /// A lamp lit only at its foot keeps it.</summary>
    [Test]
    public void AStandingLampsFootIsNoSource()
    {
        var m = new ModelMesh { Positions = PlinthAndGlass, Uvs = PlinthAndGlassUv, Indices = TwoQuads, Bound = new[] { 0f, 0f, 50f, 51f } };
        m.Textures["glow"] = "lit.dds";
        var parts = new[] { (m, (Func<Vector3, Vector3>)(v => v)) };
        var (head, size, _) = LampHead.Of(parts, _ => true, (_, _, _, _, _) => (new[] { 1f }, 1, 1));
        Assert.That(head.Z, Is.EqualTo(95f).Within(1f));
        Assert.That(size, Is.GreaterThanOrEqualTo(LampHead.MinSize));
        Assert.That(size, Is.GreaterThanOrEqualTo(LampHead.LitShare * 51f - 1e-3f), "at least a share of the lit reach");
        var only = new ModelMesh { Positions = PlinthAndGlass[..12], Uvs = PlinthAndGlassUv[..8], Indices = Quad, Bound = new[] { 0f, 0f, 2f, 30f } };
        only.Textures["glow"] = "lit.dds";
        var (foot, _, light) = LampHead.Of(new[] { (only, (Func<Vector3, Vector3>)(v => v)) }, _ => true, (_, _, _, _, _) => (new[] { 1f }, 1, 1));
        Assert.That(light.Weight, Is.GreaterThan(0));
        Assert.That(foot.Z, Is.EqualTo(2f).Within(0.5f));
    }

    /// <summary>A part that lights itself (a glow map) outshines night glow on the same lamp: only its light counts.</summary>
    [Test]
    public void ASelfLitPartOutshinesNightGlow()
    {
        var glass = new ModelMesh { Positions = PlinthAndGlass[12..], Uvs = PlinthAndGlassUv[8..], Indices = Quad, Bound = new[] { 0f, 0f, 95f, 15f } };
        glass.Textures["glow"] = "lit.dds";
        var body = new ModelMesh { Positions = Post, Uvs = PostUv, Indices = Quad, Bound = new[] { 0f, 0f, 50f, 51f }, NightGlow = NightGlowForm.Bright };
        body.Textures["base"] = "body.dds";
        var parts = new[] { (glass, (Func<Vector3, Vector3>)(v => v)), (body, (Func<Vector3, Vector3>)(v => v)) };
        var (head, _, light) = LampHead.Of(parts, _ => true, (_, _, _, _, _) => (new[] { 1f }, 1, 1));
        Assert.That(head.Z, Is.EqualTo(95f).Within(1f));
    }

    [Test]
    public void NothingEmittingKeepsTheBounds()
    {
        var m = new ModelMesh { Positions = Post, Uvs = PostUv, Indices = Quad, Bound = new[] { 0f, 0f, 50f, 51f } };
        m.Textures["glow"] = "dark.dds";
        var (head, size, light) = LampHead.Of(new[] { (m, (Func<Vector3, Vector3>)(v => v)) }, _ => true,
            (_, _, _, _, _) => (new float[4], 2, 2));
        Assert.That(light.Weight, Is.Zero);
        Assert.That(head, Is.EqualTo(new Vector3(0, 0, 50)));
        Assert.That(size, Is.EqualTo(51f).Within(1e-3f));
    }

    // a lamp model's parts placed in the model (as the field places a mesh: the root's transform over its bone's)
    internal static List<(ModelMesh Mesh, Func<Vector3, Vector3> Place)> Parts(ModelData md)
    {
        var parts = new List<(ModelMesh, Func<Vector3, Vector3>)>();
        foreach (var m in md.Meshes)
        {
            var world = m.Skinned ? Xform.Identity : (m.ParentBone >= 0 ? md.Bones[m.ParentBone].World : Xform.Identity).Compose(m.Local);
            var loc = md.RootLocal.Compose(world);
            parts.Add((m, v => { var r = loc.Apply(new Vec3(v.X, v.Y, v.Z)); return new((float)r.X, (float)r.Y, (float)r.Z); }));
        }
        return parts;
    }

    internal static bool Lit(ModelMesh m) => m.NightGlow != NightGlowForm.None || NightGlow.SelfLit(m);

    // the field's texture archives, in its order (FieldBuilder: the map's own, the models', the effects')
    static readonly string[] TextureArchives = { NightGlow.Archive, "Resource/Model/Textures", "Resource/Model/Effect" };

    internal static Func<string, bool, float, float, float, (float[], int, int)?> Maps(PackSet packs) => (name, alpha, k, lo, hi) =>
    {
        foreach (var n in new[] { name, Path.ChangeExtension(name, ".dds") })
            foreach (var a in TextureArchives)
                if (packs.FindByFileName(a, n) is { } e)
                    return GlowTexels.Map(packs.Read(a, e), alpha, k, lo, hi, out int w, out int h) is { } map ? (map, w, h) : null;
        return null;
    };

    // a texture's brightness grid (GlowTexels.Brightness), found as the field finds it (FieldBuilder.GlowBrightness)
    internal static Func<string, (float[], int, int)?> Brightness(PackSet packs) => name =>
    {
        foreach (var n in new[] { name, Path.ChangeExtension(name, ".dds") })
            foreach (var a in TextureArchives)
                if (packs.FindByFileName(a, n) is { } e)
                    return GlowTexels.Brightness(packs.Read(a, e), out int w, out int h) is { } map ? (map, w, h) : null;
        return null;
    };

    internal static ModelData Lamp(NifSpec spec, PackSet packs, string entry)
    {
        var md = ModelData.Load(NifFile.Load(spec, packs.Read(NightGlow.Archive, entry)));
        NightGlow.Mark(NightGlow.Archive, entry, md, true, Brightness(packs));
        return md;
    }

    // the lit parts' bounds' middle: where the head stood before it was read on the texture
    internal static Vector3 BoundsMiddle(List<(ModelMesh Mesh, Func<Vector3, Vector3> Place)> parts)
    {
        var sum = Vector3.Zero;
        int n = 0;
        foreach (var (m, place) in parts)
            if (m.Bound != null && Lit(m)) { sum += place(new Vector3(m.Bound[0], m.Bound[1], m.Bound[2])); n++; }
        return n > 0 ? sum / n : sum;
    }

    // the share of a lamp's light a sight (V0, V, y-up) lets out toward z-up direction (x, y, z), as the field shader reads it
    static float SeenToward(float[] s, float x, float y, float z)
    {
        if (s == null) return 1f;
        float n = MathF.Sqrt(x * x + y * y + z * z);
        return Math.Clamp(s[0] + (s[1] * x + s[2] * z - s[3] * y) / n, 0f, 1f);
    }

    // the least share a sight lets out at or below level: straight down, and 16 ways level and 45 degrees down
    internal static float Below(float[] s)
    {
        float least = SeenToward(s, 0, 0, -1);
        for (int i = 0; i < 16; i++)
        {
            float a = i * MathF.PI / 8, x = MathF.Cos(a), y = MathF.Sin(a);
            least = MathF.Min(least, MathF.Min(SeenToward(s, x, y, 0), SeenToward(s, x, y, -1)));
        }
        return least;
    }

    // the share a sight lets out straight up
    internal static float Up(float[] s) => SeenToward(s, 0, 0, 1);

    // the lamp's raster sight (LampGrid.HeadSight, as FieldBuilder.LampCentre gives it: its canopy over its head cuts its
    // light going up, its floor plate and post the light going steeply down) past its own solid parts and the solid faces
    // of its lit parts that do not glow (LampHead.Dark), looked out from the source's places
    internal static float[] SightOf(List<(ModelMesh Mesh, Func<Vector3, Vector3> Place)> parts, Vector3 head, LampHead light) =>
        LampGrid.HeadSight(new Vec3(head.X, head.Y, head.Z), V(light.Points(8)), V(light.Points(LampGrid.PlatePoints)),
            [.. Solid(parts), .. light.Dark]);

    static List<Vec3> V(IEnumerable<Vector3> ps) => ps.Select(p => new Vec3(p.X, p.Y, p.Z)).ToList();

    // the lamp's whole sight past its own solid parts (LampGrid.Sight: every way shut where its model stands, the raster's
    // lamp light before the canopy), looked out from the places
    internal static float[] WholeSightOf(List<(ModelMesh Mesh, Func<Vector3, Vector3> Place)> parts, Vector3 head, IEnumerable<Vector3> from) =>
        LampGrid.Sight(new Vec3(head.X, head.Y, head.Z), from.Select(p => new Vec3(p.X, p.Y, p.Z)).ToList(), Solid(parts));

    // the lamp's solid parts (its opaque unlit meshes, as FieldBuilder.Occluders gives them), nine floats a triangle
    static float[] Solid(List<(ModelMesh Mesh, Func<Vector3, Vector3> Place)> parts)
    {
        var tri = new List<float>();
        foreach (var (m, place) in parts)
        {
            if (m.Skinned || m.Blend != BlendForm.Opaque || m.Positions == null || m.Indices == null || Lit(m)) continue;
            foreach (int k in m.Indices)
            {
                var v = place(new Vector3(m.Positions[k * 3], m.Positions[k * 3 + 1], m.Positions[k * 3 + 2]));
                tri.Add(v.X); tri.Add(v.Y); tri.Add(v.Z);
            }
        }
        return tri.ToArray();
    }

    // the places the field looks out from: the source's (LampHead.Points, as FieldBuilder.LampCentre); none: the head
    static List<Vector3> From(LampHead light, Vector3 head) => light.Points(8);

    // the furthest reach of the lit parts' bounds from their middle (LampHead.Of's, the size's floor reads a share of it)
    internal static float Reach(List<(ModelMesh Mesh, Func<Vector3, Vector3> Place)> parts)
    {
        var mid = BoundsMiddle(parts);
        float r = 0;
        foreach (var (m, place) in parts)
            if (m.Bound != null && Lit(m))
            {
                var c = place(new Vector3(m.Bound[0], m.Bound[1], m.Bound[2]));
                r = MathF.Max(r, Vector3.Distance(c, mid) + Vector3.Distance(place(new Vector3(m.Bound[0] + m.Bound[3], m.Bound[1], m.Bound[2])), c));
            }
        return r;
    }

    /// <summary>The raster lights the ground around the Tria street lamp as a lantern does: its light leaves through the
    /// side panes, and the floor plate under them (LampHead.Dark: the painted mesh's faces that do not glow) shuts every
    /// way steeper than the plate's rim, so the ground under the head is a dark disc and the light a ring starting out from
    /// the post. The plate measured on the mesh: its rim's half-width w and its top's depth d under the head, the cut's
    /// sharp edge at r0 = h w / d from the post (h the head's height over the ground). Along two lines through the head's
    /// ground point (the x axis and a diagonal, 3 heights each way) the light a floor facing up takes from the lamp grid
    /// (<see cref="LampGrid.Shown"/>, the field shader's): none at the post's foot, its peak a ring past r0's soft edge (the
    /// source's size, LampGrid.PlateCut's fit), and past the edge the bare point's E(r) = I h / (h^2 + r^2)^1.5 within 5% of its
    /// peak. The post below the head takes none of its light, a wall facing away none; the canopy's cut of the light going up
    /// stays as it was.</summary>
    [Test]
    [GameData]
    public void GroundIsARingOutOfTheHeadsShadow()
    {
        var (packs, spec) = NifEnv.Open();
        string entry = packs.FindByFileName(NightGlow.Archive, "fa_fi_prop_light_a01.nif");
        Assert.That(entry, Is.Not.Null);
        var parts = Parts(Lamp(spec, packs, entry));
        var (head, size, light) = LampHead.Of(parts, Lit, Maps(packs));
        var sight = SightOf(parts, head, light);
        Assert.That(sight, Has.Length.EqualTo(8), "the floor plate shuts the light going steeply down");
        // the plate on the mesh: the solid faces that do not glow within 15 under the head, their top and their reach
        var dark = light.Dark;
        double top = double.MinValue, w = 0;
        for (int i = 0; i + 2 < dark.Length; i += 3)
            if (dark[i + 2] < head.Z && dark[i + 2] > head.Z - 15)
            {
                top = Math.Max(top, dark[i + 2]);
                w = Math.Max(w, Math.Max(Math.Abs(dark[i] - head.X), Math.Abs(dark[i + 1] - head.Y)));
            }
        double d = head.Z - top, h = head.Z;
        double f0 = sight[4], fy = sight[6];
        // the floor's ramp on the sine under level: open at (F0 - 1) / Fy, shut at F0 / Fy; as ground radii at this h
        double sOpen = (f0 - 1) / fy, sShut = f0 / fy;
        double Radius(double sn) => sn >= 1 ? 0 : h * Math.Sqrt(1 - sn * sn) / sn;
        double rOpen = Radius(sOpen), rShut = Radius(sShut), r0 = h * w / d;
        TestContext.Progress.WriteLine($"{DataSets.Var}: head z {h:F1} size {size:F1}; plate top z {top:F1} (d {d:F1}), rim half-width w {w:F1}: "
            + $"sharp edge r0 = h w / d = {r0:F1} ({w / d:F3} h, {Math.Atan2(d, w) * 180 / Math.PI:F1} deg under level); "
            + $"fit: shut past {Math.Asin(Math.Min(sShut, 1)) * 180 / Math.PI:F1} deg (r {rShut:F1}, {rShut / h:F3} h), "
            + $"open from {Math.Asin(Math.Clamp(sOpen, -1, 1)) * 180 / Math.PI:F1} deg (r {rOpen:F1}, {rOpen / h:F3} h); "
            + $"sight {string.Join(" ", sight.Select(v => v.ToString("F3")))}");
        var po = LampGrid.PlateOpen(new Vec3(head.X, head.Y, head.Z), V(light.Points(LampGrid.PlatePoints)), [.. Solid(parts), .. dark]);
        Assert.That(po, Is.Not.Null);
        TestContext.Progress.WriteLine($"{DataSets.Var}: open by angle under level (deg:share): " + string.Join(" ",
            Enumerable.Range(0, LampGrid.PlateRays).Where(i => i % 4 == 0).Select(i =>
                $"{Math.Asin(po.Value.Sin[i]) * 180 / Math.PI:F0}:{po.Value.Open[i]:F2}")));
        Assert.That(w, Is.InRange(10.0, 16.0), "the plate's rim");
        Assert.That(d, Is.InRange(5.0, 15.0), "the plate's depth under the head");
        Assert.That(rShut, Is.LessThan(r0).And.GreaterThan(0.5 * r0), "fully dark inside the sharp edge");
        Assert.That(rOpen, Is.GreaterThan(r0).And.LessThan(2.5 * r0), "fully open past the soft edge");
        Assert.That(Up(sight), Is.EqualTo(Up(sight[..4])), "the canopy's cut stays");
        var ring = Ring(head, size, sight);
        TestContext.Progress.WriteLine($"{DataSets.Var}: ground at the post's foot {ring.AtFoot:P2} of the point's peak; dark (< 1%) out to "
            + $"{ring.DarkTo:F1} ({ring.DarkTo / h:F3} h); half the ring's peak at {ring.HalfIn:F1} ({ring.HalfIn / h:F3} h); ring peak "
            + $"{ring.Peak:P1} of the point's at r {ring.PeakAt:F1} ({ring.PeakAt / h:F3} h); past {rOpen / h:F2} h off the point law by at "
            + $"most {ring.OffPast(rOpen):P1}; {ring.Rows}");
        Assert.That(ring.AtFoot, Is.LessThan(0.01));
        Assert.That(ring.PeakAt, Is.GreaterThan(r0 * 0.9));
        Assert.That(ring.OffPast(rOpen * 1.05), Is.LessThan(0.05));
        // the post below the head: under the plate, no direct light at any height; a wall facing away from the lamp
        var g = LampGrid.Build(new List<NightLamps.Lamp> { RingLamp(head, size, sight) });
        var l = g.Lights[0];
        double post = 0;
        for (double z = 5; z < top; z += 5)
            for (int i = 0; i < 16; i++)
            {
                double a = i * Math.PI / 8, x = Math.Cos(a), y = Math.Sin(a);
                foreach (double r in new[] { PostRadius, 12.0 })
                    post = Math.Max(post, LampGrid.At(l, LampGrid.YUp(new Vec3(head.X + x * r, head.Y + y * r, z)), LampGrid.YUp(new Vec3(x, y, 0.3))).R);
            }
        TestContext.Progress.WriteLine($"{DataSets.Var}: the post and its collar under the plate take at most {post / (l.R / (h * h)):P3} of the point's peak");
        Assert.That(post, Is.Zero);
        Assert.That(LampGrid.At(l, LampGrid.YUp(new Vec3(100, 0, 20)), new Vec3(1, 0, 0)).R, Is.Zero);
    }

    static NightLamps.Lamp RingLamp(Vector3 head, float size, float[] sight) =>
        new NightLamps.Lamp(new Vec3(head.X, head.Y, head.Z), NightLamps.RangeFor(head.Z), Size: size,
            Emit: new[] { 0.5f, 0.5f, 0.5f }, Sight: sight) with { Drop = head.Z };

    // one lamp at the head over a ground at z 0 in a lamp grid: the light a floor facing up takes along the x axis and the
    // diagonal, out to 3 heights each way, as shares of the bare point's peak I / h^2
    static (double AtFoot, double DarkTo, double HalfIn, double Peak, double PeakAt, Func<double, double> OffPast, string Rows) Ring(
        Vector3 head, float size, float[] sight)
    {
        double h = head.Z;
        var g = LampGrid.Build(new List<NightLamps.Lamp> { RingLamp(head, size, sight) });
        double I = g.Lights[0].R, e0 = I / (h * h);
        var up = new Vec3(0, 1, 0);
        int n = 600;
        var samples = new List<(double R, double E, double Want)>();
        foreach (var (ux, uy) in new[] { (1.0, 0.0), (-1.0, 0.0), (Math.Sqrt(0.5), Math.Sqrt(0.5)), (-Math.Sqrt(0.5), -Math.Sqrt(0.5)) })
            for (int k = 0; k <= n; k++)
            {
                double t = k * 3 * h / n;
                var p = LampGrid.YUp(new Vec3(head.X + t * ux, head.Y + t * uy, 0));
                int cx = Math.Clamp((int)Math.Floor((p.X - g.X0) / g.Cell), 0, g.Nx - 1), cz = Math.Clamp((int)Math.Floor((p.Z - g.Z0) / g.Cell), 0, g.Nz - 1);
                samples.Add((t, g.Shown(cx, cz, p, up).R / e0, 1 / Math.Pow(1 + t * t / (h * h), 1.5)));
            }
        double foot = samples.Where(s => s.R == 0).Max(s => s.E);
        var peak = samples.MaxBy(s => s.E);
        double darkTo = samples.Where(s => s.E >= 0.01).Min(s => s.R);
        double halfIn = samples.Where(s => s.E >= peak.E / 2).Min(s => s.R);
        var rows = string.Join(" ", new[] { 0, 0.25, 0.5, 0.75, 1, 1.25, 1.5, 2, 2.5 }.Select(r =>
        {
            var at = samples.Where(s => Math.Abs(s.R - r * h) < 1.5 * h / n).ToList();
            return $"{r}h {at.Average(s => s.E):F3}/{1 / Math.Pow(1 + r * r, 1.5):F3}";
        }));
        return (foot, darkTo, halfIn, peak.E, peak.R, from => samples.Where(s => s.R >= from).Select(s => Math.Abs(s.E - s.Want)).DefaultIfEmpty(0).Max(), rows);
    }

    // a radius past the Tria lamp's post (its column is under 6 from its axis)
    const double PostRadius = 7;

    /// <summary>The Tria street lamp (fa_fi_prop_light_a01) is one painted mesh, post, panes and trim. Its night mask is on
    /// its four white glass panes (placed z 99 to 123 of the 150 high lamp, 13 to 15 out from the post's axis) and on pale
    /// trim down the post (a ledge ring at z 45); its light leaves from between the panes, a quarter through each, and the
    /// floor gets it on every side. The middle of its bound stood at half its height (z 75), the middle of all its mask
    /// lights at z 88.</summary>
    [Test]
    [GameData]
    public void TriaLampLightsFromItsPanes()
    {
        var (packs, spec) = NifEnv.Open();
        string entry = packs.FindByFileName(NightGlow.Archive, "fa_fi_prop_light_a01.nif");
        Assert.That(entry, Is.Not.Null);
        var md = Lamp(spec, packs, entry);
        var parts = Parts(md);
        var (head, size, light) = LampHead.Of(parts, Lit, Maps(packs));
        var before = BoundsMiddle(parts);
        TestContext.Progress.WriteLine($"{DataSets.Var}: head ({head.X:F1}, {head.Y:F1}, {head.Z:F1}) size {size:F1}, bounds' middle "
            + $"({before.X:F1}, {before.Y:F1}, {before.Z:F1}); sides +x {light.Toward(Vector3.UnitX):P0} -x {light.Toward(-Vector3.UnitX):P0} "
            + $"+y {light.Toward(Vector3.UnitY):P0} -y {light.Toward(-Vector3.UnitY):P0}");
        Assert.That(light.Weight, Is.GreaterThan(0));
        Assert.That(head.Z, Is.InRange(99f, 123f));   // between the panes' bottom and top
        Assert.That(new Vector2(head.X, head.Y).Length(), Is.LessThan(3f));
        Assert.That(size, Is.InRange(LampHead.MinSize, 20f));
        Assert.That(size, Is.GreaterThanOrEqualTo(LampHead.LitShare * Reach(parts) - 1e-3f));
        foreach (var side in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY })
            Assert.That(light.Toward(side), Is.InRange(0.15, 0.35), $"light toward {side}");
        // the canopy (the sight's first four) cuts no way level or down: only its cap over the panes may cut the light going
        // up (the floor plate's cut of the light going steeply down: GroundIsARingOutOfTheHeadsShadow)
        var sight = SightOf(parts, head, light);
        TestContext.Progress.WriteLine($"{DataSets.Var}: raster sight {(sight == null ? "open" : string.Join(" ", sight.Select(v => v.ToString("F2"))))}, "
            + $"least at or below level {Below(sight):F2}, straight up {Up(sight):F2}; the whole sight's least below level {Below(WholeSightOf(parts, head, From(light, head))):F2}");
        Assert.That(Below(sight), Is.EqualTo(1f));
    }

    /// <summary>The head of the lamp models a hand read placed it on: the glass, shade or flame each lights from, as model
    /// heights (z, read off the models' meshes): the Tria lantern's panes, the Kerning quest street lamp's globe, the Royal
    /// lamp's lantern, the Kerning hall lamp's shade, the horn lamp's lantern panes and the hall's wall lamp's shade. Each head
    /// read on the texture lies in its box; the bounds' middle missed most of them. The Henesys table lamp's paint shares the
    /// side table's texture, whose brightest paint the mask finds is its base disc (head z 15 under a shade at 40 to 63): no
    /// field places it, and it is held to its box once one does.</summary>
    [Test]
    [GameData]
    public void HeadsSitInTheirHeads()
    {
        var (packs, spec) = NifEnv.Open();
        var maps = Maps(packs);
        var boxes = new (string Name, float Low, float High)[]
        {
            ("fa_fi_prop_light_a01", 99, 123), ("ks_quest_streetlamp_a01", 110, 185), ("ry_fi_prop_light_a01", 108, 133),
            ("ke_in_prop_lamp_a04", 120, 155), ("pr_fi_prop_hornlamp_a01", 10, 35), ("he_in_prop_lamp_a02", 40, 63),
        };
        var unplaced = new[] { "he_in_prop_lamp_a02" };
        var placed = Placed(packs);
        int found = 0;
        var off = new List<string>();
        foreach (var (name, low, high) in boxes)
        {
            string entry = packs.FindByFileName(NightGlow.Archive, name + ".nif");
            if (entry == null) continue;
            found++;
            if (unplaced.Contains(name) && !placed.Keys.Any(k => Path.GetFileNameWithoutExtension(k).Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                TestContext.Progress.WriteLine($"{DataSets.Var}: {name}: placed by no field, box not held");
                continue;
            }
            var parts = Parts(Lamp(spec, packs, entry));
            var (head, size, light) = LampHead.Of(parts, Lit, maps);
            TestContext.Progress.WriteLine($"{DataSets.Var}: {name}: head ({head.X:F1}, {head.Y:F1}, {head.Z:F1}) size {size:F1}, box z {low} to {high}, "
                + $"bounds' middle z {BoundsMiddle(parts).Z:F1}");
            if (head.Z < low || head.Z > high) off.Add($"{name} z {head.Z:F1}");
        }
        foreach (var name in new[] { "ke_fi_light_b01", "ry_functobj_light_a01", "ks_fi_prop_light_b01" })
        {
            string entry = packs.FindByFileName(NightGlow.Archive, name + ".nif");
            if (entry == null) continue;
            var parts = Parts(Lamp(spec, packs, entry));
            var (head, size, _) = LampHead.Of(parts, Lit, maps);
            var (zlo, zhi) = Heights(parts);
            TestContext.Progress.WriteLine($"{DataSets.Var}: {name}: head ({head.X:F1}, {head.Y:F1}, {head.Z:F1}) size {size:F1}, model z {zlo:F1} to {zhi:F1}");
        }
        Assert.That(found, Is.GreaterThanOrEqualTo(4));
        Assert.That(off, Is.Empty, "heads outside their box");
    }

    /// <summary>Every lamp model the fields place (<see cref="NightGlow.LampModel"/>): its head read on its texture against the
    /// middle of its lit bounds, and its raster sight (<see cref="LampGrid.HeadSight"/>, from the source's places). No lamp's
    /// canopy cuts any way level with its head or below it, and no lamp's floor any way level or up (the ground and walls
    /// round the lamp past its floor's edge get the bare point's light); how much of the light going straight up its canopy
    /// lets out, and the angles its floor shuts, are logged, with the counts per model (fields, placed, cycle fields) and the
    /// moves.</summary>
    [Test]
    [GameData]
    public void EveryLampModelsHead()
    {
        var (packs, spec) = NifEnv.Open();
        var placed = Placed(packs);
        var maps = Maps(packs);
        int read = 0, moved = 0, capped = 0;
        var log = new List<string>();
        var cut = new List<string>();
        var low = new List<string>();
        var small = new List<string>();
        var dimLevel = new List<string>();
        int floored = 0;
        foreach (var (en, n) in placed.OrderByDescending(p => p.Value.Placed))
        {
            ModelData md;
            try { md = Lamp(spec, packs, en); }
            catch (Exception) { continue; }
            var parts = Parts(md);
            if (!parts.Any(p => p.Mesh.Bound != null && Lit(p.Mesh))) continue;
            var (head, size, light) = LampHead.Of(parts, Lit, maps);
            var before = BoundsMiddle(parts);
            var sight = SightOf(parts, head, light);
            string name = Path.GetFileNameWithoutExtension(en);
            if (Below(sight) < 1f) cut.Add($"{name} {Below(sight):F2}");
            if (sight != null && Up(sight) < 1f) capped++;
            string under = "";
            if (sight is { Length: 8 })
            {
                floored++;
                // the floor's ramp on the sine under level: open down to (F0 - 1) / Fy, shut past F0 / Fy; open at level
                double sOpen = (sight[4] - 1) / sight[6], sShut = sight[4] / sight[6];
                if (sOpen < 0 || sight[5] != 0 || sight[7] != 0) dimLevel.Add($"{name} open to {sOpen:F3}");
                under = $", floor shut past {Math.Asin(Math.Min(sShut, 1)) * 180 / Math.PI:F0} deg under level (open to "
                    + $"{Math.Asin(Math.Clamp(sOpen, -1, 1)) * 180 / Math.PI:F0} deg)";
            }
            if (light.Weight > 0)
            {
                read++;
                // the head stays up with the light: not in the lamp's lowest third while three quarters of what it emits is
                // above that; and the light's size is at least its floor
                var (zlo, zhi) = Heights(parts);
                var pts = light.Points(100);
                double above = pts.Count(p => p.Z > head.Z) / (double)Math.Max(pts.Count, 1);
                if (head.Z < zlo + (zhi - zlo) / 3 && above > 0.75) low.Add($"{name} z {head.Z:F1} of {zlo:F0}..{zhi:F0}, {above:P0} above");
                if (size < LampHead.MinSize - 1e-3f || size < LampHead.LitShare * Reach(parts) - 1e-3f) small.Add($"{name} size {size:F1}");
            }
            float off = Vector3.Distance(head, before);
            if (off > 5) moved++;
            log.Add($"  {name}: fields {n.Fields}, placed {n.Placed} ({n.Cycle} in cycle fields); "
                + $"head moved {off:F1} (z {before.Z:F1} -> {head.Z:F1}), size {size:F1}, straight up open {Up(sight):F2}{under}"
                + (light.Weight > 0 ? "" : " (bounds)"));
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {placed.Count} lamp models placed ({placed.Values.Sum(v => v.Placed)} lamps, "
            + $"{placed.Values.Sum(v => v.Cycle)} in cycle fields); {read} heads read on the texture, {moved} moved over 5 units, "
            + $"{capped} with a canopy cutting light going up, {floored} with a floor cutting light going steeply down");
        foreach (var line in log) TestContext.Progress.WriteLine(line);
        Assert.That(read, Is.GreaterThan(placed.Count / 2));
        Assert.That(cut, Is.Empty, "lamp canopies cutting a way level or down");
        Assert.That(dimLevel, Is.Empty, "lamp floors cutting a way level or up");
        Assert.That(low, Is.Empty, "heads low on a lamp whose light is above them");
        Assert.That(small, Is.Empty, "light sizes under their floor");
    }

    // every lamp model the fields place, by entry: the fields it stands in, how many times it is placed, and how many of
    // those are in fields the day and night cycle runs in
    internal static Dictionary<string, (int Fields, int Placed, int Cycle)> Placed(PackSet packs)
    {
        var flats = new FlatLibrary(packs);
        var idx = AssetIndex.For(packs);
        var placed = new Dictionary<string, (int Fields, int Placed, int Cycle)>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in FieldData.Document(packs).Root!.Elements("fieldData"))
        {
            var fd = FieldData.FromEntry(packs, x);
            if (fd?.XBlock == null) continue;
            string bg;
            FieldMap map;
            try
            {
                bg = (string)MapXBlock.Load(packs, fd.XBlock)?.Root?.Element("clientProperty")?.Attribute("bgDay");
                map = FieldMap.Load(packs, flats, fd.XBlock);
            }
            catch (Exception) { continue; }
            bool cycle = DayNightFields.Applies(fd, bg);
            var here = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in map.Entities)
            {
                var llid = e.Get("NifAsset");
                if (llid == null || !llid.StartsWith("urn:llid:", StringComparison.Ordinal)) continue;
                var (a, en) = idx.Resolve(llid);
                if (en == null || !NightGlow.LampModel(a, en)) continue;
                var v = placed.GetValueOrDefault(en);
                placed[en] = (v.Fields + (here.Add(en) ? 1 : 0), v.Placed + 1, v.Cycle + (cycle ? 1 : 0));
            }
        }
        return placed;
    }

    // a painted lamp's night glow over its surface (each Bright part's texture's emission map, GlowTexels.Map, under its mask
    // (k, low, high) sampled at ten points a triangle, times the triangle's area): all of it, and the part below the given
    // height
    static (double All, double Below) Glow(List<(ModelMesh Mesh, Func<Vector3, Vector3> Place)> parts,
        Func<string, bool, float, float, float, (float[], int, int)?> maps, Func<ModelMesh, (float, float, float)> mask, float below)
    {
        double all = 0, low = 0;
        foreach (var (m, place) in parts)
        {
            if (m.NightGlow != NightGlowForm.Bright || m.Uvs == null || m.Positions == null || m.Indices == null
                || !m.Textures.TryGetValue("base", out var bt) || string.IsNullOrEmpty(bt)) continue;
            var (k, lo, hi) = mask(m);
            if (maps(bt, false, k, lo, hi) is not var (map, w, h)) continue;
            for (int i = 0; i + 2 < m.Indices.Length; i += 3)
            {
                Vector3 a = At(m.Indices[i]), b = At(m.Indices[i + 1]), c = At(m.Indices[i + 2]);
                double area = Vector3.Cross(b - a, c - a).Length() / 2 / 10;
                for (int u0 = 0; u0 < 4; u0++)
                    for (int v0 = 0; u0 + v0 < 4; v0++)
                    {
                        float u = (u0 + 1f / 3f) / 4, v = (v0 + 1f / 3f) / 4, r = 1 - u - v;
                        var uv = r * Uv(m.Indices[i]) + u * Uv(m.Indices[i + 1]) + v * Uv(m.Indices[i + 2]);
                        float x = uv.X - MathF.Floor(uv.X), y = uv.Y - MathF.Floor(uv.Y);
                        double e = area * map[Math.Min((int)(y * h), h - 1) * w + Math.Min((int)(x * w), w - 1)];
                        all += e;
                        if ((r * a + u * b + v * c).Z < below) low += e;
                    }
            }

            Vector3 At(int q) => place(new Vector3(m.Positions[q * 3], m.Positions[q * 3 + 1], m.Positions[q * 3 + 2]));
            Vector2 Uv(int q) => new(m.Uvs[q * 2], m.Uvs[q * 2 + 1]);
        }
        return (all, low);
    }

    static (float Low, float High) Heights(List<(ModelMesh Mesh, Func<Vector3, Vector3> Place)> parts)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (var (m, place) in parts)
            if (m.Positions != null)
                for (int q = 0; q + 2 < m.Positions.Length; q += 3)
                {
                    float z = place(new Vector3(m.Positions[q], m.Positions[q + 1], m.Positions[q + 2])).Z;
                    lo = MathF.Min(lo, z); hi = MathF.Max(hi, z);
                }
        return (lo, hi);
    }

    // the mask fixed at NightGlow.BrightLow to BrightHigh, as before the top brightness counted
    static (float, float, float) FixedMask(ModelMesh m) => NightGlow.Param(m.NightGlow);
    static (float, float, float) TopMask(ModelMesh m) => NightGlow.Param(m.NightGlow, m.NightGlowTop);

    /// <summary>The Tria street lamp's night glow is on its glass, not its plinth: its texture's panes are painted near white
    /// (0.95 and up), its trim, plinth and post caps 0.5 to 0.9. A mask fixed at 0.5 to 0.8 lit them as fully as the panes: a
    /// third of the lamp's glow lay below half its height (the plinth's top ring at z 40 to 50 alone a fifth), and the
    /// lamp's light, its power read from that glow, came out too strong and read as coming from the base. Relative to the
    /// texture's top brightness the mask keeps the panes (z 99 to 123) and leaves the plinth and post dark.</summary>
    [Test]
    [GameData]
    public void TriaLampGlowsOnItsGlassNotItsPlinth()
    {
        var (packs, spec) = NifEnv.Open();
        string entry = packs.FindByFileName(NightGlow.Archive, "fa_fi_prop_light_a01.nif");
        Assert.That(entry, Is.Not.Null);
        var parts = Parts(Lamp(spec, packs, entry));
        var maps = Maps(packs);
        var (zlo, zhi) = Heights(parts);
        float half = zlo + (zhi - zlo) / 2;
        var before = Glow(parts, maps, FixedMask, half);
        var after = Glow(parts, maps, TopMask, half);
        var panes = Glow(parts, maps, TopMask, 124f).Below - Glow(parts, maps, TopMask, 98f).Below;
        var top = parts.First(p => p.Mesh.NightGlow == NightGlowForm.Bright).Mesh.NightGlowTop;
        TestContext.Progress.WriteLine($"{DataSets.Var}: top {top:F3}, mask {TopMask(parts[0].Mesh)}; glow {before.All:F0} -> {after.All:F0}, "
            + $"below half its height {before.Below / before.All:P0} -> {after.Below / after.All:P0}, on the panes {panes / after.All:P0}");
        Assert.That(top, Is.GreaterThan(0.9f));
        Assert.That(before.Below / before.All, Is.GreaterThan(0.25), "the fixed mask's glow low on the lamp");
        Assert.That(after.Below / after.All, Is.LessThan(0.12), "glow below half the lamp's height");
        Assert.That(panes / after.All, Is.GreaterThan(0.6), "glow on the panes");
        Assert.That(after.All, Is.LessThan(before.All * 0.6));
    }

    /// <summary>Every painted lamp (<see cref="NightGlowForm.Bright"/>) the fields place: its glow under the mask relative to
    /// its texture's top brightness against the fixed one, with the share below half its height, logged per model. The
    /// relative mask is never wider than the fixed one (its ends at or above it), so no texel glows more; no lamp may go dark
    /// (its brightest texels still glow), and the lamps in the cycle's fields in all glow lower on their bodies no more than
    /// before.</summary>
    [Test]
    [GameData]
    public void EveryPaintedLampGlowsOnItsBrightest()
    {
        var (packs, spec) = NifEnv.Open();
        var maps = Maps(packs);
        var dark = new List<string>();
        int painted = 0;
        double lowBefore = 0, lowAfter = 0, allBefore = 0, allAfter = 0;
        foreach (var (en, n) in Placed(packs).OrderByDescending(p => p.Value.Placed))
        {
            ModelData md;
            try { md = Lamp(spec, packs, en); }
            catch (Exception) { continue; }
            var parts = Parts(md);
            if (!parts.Any(p => p.Mesh.NightGlow == NightGlowForm.Bright)) continue;
            painted++;
            foreach (var (m, _) in parts)
                if (m.NightGlow == NightGlowForm.Bright)
                {
                    var (k0, lo0, hi0) = FixedMask(m);
                    var (k1, lo1, hi1) = TopMask(m);
                    Assert.That(k1, Is.EqualTo(k0));
                    Assert.That(lo1, Is.GreaterThanOrEqualTo(lo0).And.LessThan(hi1));
                    Assert.That(hi1, Is.GreaterThanOrEqualTo(hi0));
                }
            var (zlo, zhi) = Heights(parts);
            float half = zlo + (zhi - zlo) / 2;
            var before = Glow(parts, maps, FixedMask, half);
            var after = Glow(parts, maps, TopMask, half);
            if (before.All > 0 && after.All <= before.All * 1e-3) dark.Add(Path.GetFileNameWithoutExtension(en));
            if (n.Cycle > 0)
            {
                lowBefore += before.Below * n.Cycle; allBefore += before.All * n.Cycle;
                lowAfter += after.Below * n.Cycle; allAfter += after.All * n.Cycle;
            }
            var tops = string.Join(" ", parts.Where(p => p.Mesh.NightGlow == NightGlowForm.Bright).Select(p => p.Mesh.NightGlowTop.ToString("F2")).Distinct());
            TestContext.Progress.WriteLine($"  {Path.GetFileNameWithoutExtension(en)}: placed {n.Placed} ({n.Cycle} in cycle fields), top {tops}; "
                + $"glow {before.All:F0} -> {after.All:F0}, below half its height {Share(before):P0} -> {Share(after):P0}");
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {painted} painted lamp models; in the cycle's fields, by placings: glow below half "
            + $"the height {lowBefore / Math.Max(allBefore, 1e-9):P0} -> {lowAfter / Math.Max(allAfter, 1e-9):P0}; dark now: {string.Join(", ", dark)}");
        Assert.That(painted, Is.GreaterThan(5));
        Assert.That(dark, Is.Empty, "painted lamps whose glow the relative mask puts out");
        Assert.That(lowAfter / allAfter, Is.LessThanOrEqualTo(lowBefore / allBefore));

        static double Share((double All, double Below) g) => g.All > 0 ? g.Below / g.All : 0;
    }

    /// <summary>No cell edge of the lamp grid shows with the heads and sights the lamps now get: crowds of real lamp models
    /// (the Tria street lamp and the field lights, whose floor plates cut the light going down, and lamps whose canopies cut
    /// the light going up), each at its head's height and reach, close enough that the cells leave lamps out, step under a
    /// display step at every edge (<see cref="LampGrid.Seams"/>); in a crowd of the field lights alone, every lamp keeps a
    /// slot in its own cell.</summary>
    [Test]
    [GameData]
    public void RealLampSightsShowNoSeam()
    {
        var (packs, spec) = NifEnv.Open();
        var maps = Maps(packs);
        var kinds = new List<(string Name, Vector3 Head, float Size, float[] Sight)>();
        foreach (var name in new[] { "fa_fi_prop_light_a01", "ry_fi_prop_light_b01", "co_fi_prop_light_b01", "ca_fi_prop_lamp_a02", "sf_quest_light_a01" })
        {
            string entry = packs.FindByFileName(NightGlow.Archive, name + ".nif");
            if (entry == null) continue;
            var parts = Parts(Lamp(spec, packs, entry));
            var (head, size, light) = LampHead.Of(parts, Lit, maps);
            kinds.Add((name, head, size, SightOf(parts, head, light)));
        }
        Assert.That(kinds, Has.Count.GreaterThanOrEqualTo(4));
        Assert.That(kinds.Count(k => k.Sight != null), Is.GreaterThanOrEqualTo(1), "lamps whose own model cuts their light");
        Assert.That(kinds.Any(k => k.Sight is { Length: 8 }), "a lamp whose floor plate cuts the light going down (LampGrid.PlateCut)");
        LampGrid Crowd(IReadOnlyList<(string Name, Vector3 Head, float Size, float[] Sight)> of, int gap) => LampGrid.Build(
            Enumerable.Range(0, 30).Select(i =>
            {
                var k = of[i % of.Count];
                double drop = Math.Max(k.Head.Z, 20);
                return new NightLamps.Lamp(new Vec3(i % 6 * gap + k.Head.X, i / 6 * gap + k.Head.Y, drop), NightLamps.RangeFor((float)drop),
                    Size: k.Size, Emit: new[] { 0.02f, 0.02f, 0.02f }, Sight: k.Sight) with { Drop = (float)drop };
            }).ToList());
        static List<int> LeftOutOfOwnCell(LampGrid g) =>
            Enumerable.Range(0, g.Lights.Count).Where(i => !g.CellAt(g.Lights[i].At.X, g.Lights[i].At.Z).Contains(i)).ToList();
        var plated = kinds.Where(k => k.Sight is { Length: 8 }).ToList();
        foreach (var gap in new[] { 70, 40 })
        {
            var g = Crowd(kinds, gap);
            var now = g.Seams();
            TestContext.Progress.WriteLine($"{DataSets.Var}: {gap} apart: cell {g.Cell} {g.Nx}x{g.Nz} overflow {g.Overflow}; now {now}; "
                + $"lamps left out of their own cell {LeftOutOfOwnCell(g).Count} of {g.Lights.Count}");
            Assert.That(g.Overflow, Is.GreaterThan(0), $"{gap} apart: the case needs cells that leave lamps out");
            Assert.That(now.Edges, Is.GreaterThan(20));
            Assert.That(now.Seams, Is.Zero, $"{gap} apart: {now}");
            Assert.That(now.Worst, Is.LessThan(0.05f), $"{gap} apart: the worst edge step, in display steps");
            // a crowd of lamps whose floor plates leave the ground round their own feet dark: each still keeps a slot in the
            // cell its foot stands in, its light at the head's height (walls, characters, its own head) exact beside it
            var p = Crowd(plated, gap);
            var left = LeftOutOfOwnCell(p);
            var seams = p.Seams();
            TestContext.Progress.WriteLine($"{DataSets.Var}: {gap} apart, floor plates: overflow {p.Overflow}; now {seams}; "
                + $"lamps left out of their own cell {left.Count} of {p.Lights.Count}");
            Assert.That(p.Overflow, Is.GreaterThan(0), $"{gap} apart, floor plates: the case needs cells that leave lamps out");
            Assert.That(left, Is.Empty, $"{gap} apart, floor plates: lamps left out of the cell under their own head");
            Assert.That(seams.Seams, Is.Zero, $"{gap} apart, floor plates: {seams}");
        }
    }
}
