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
    public void HeadIsAtTheBrightestOfWhatEmits()
    {
        var light = new LampHead();
        light.Add(Post, PostUv, Quad, v => v, PaneOverTrim, 2, 4);
        Assert.That(light.Centre!.Value.Z, Is.InRange(85f, 90f));   // the pane's middle (87.5), not the lit half's (75)
        Assert.That(light.Size, Is.LessThan(15f));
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

    internal static ModelData Lamp(NifSpec spec, PackSet packs, string entry)
    {
        var md = ModelData.Load(NifFile.Load(spec, packs.Read(NightGlow.Archive, entry)));
        NightGlow.Mark(NightGlow.Archive, entry, md, true);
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

    // how much of the lamp's light the floor gets each of the four ways down (+x, -x, +y, -y, 45 degrees down) past its own
    // solid parts, looked out from the places (LampGrid.Sight, as the field shader reads it: V0 + V.d, d the direction y-up)
    internal static float[] Seen(List<(ModelMesh Mesh, Func<Vector3, Vector3> Place)> parts, Vector3 head, IEnumerable<Vector3> from)
    {
        var s = SightOf(parts, head, from);
        var seen = new float[4];
        float h = MathF.Sqrt(0.5f);
        int i = 0;
        foreach (var (x, y) in new[] { (1f, 0f), (-1f, 0f), (0f, 1f), (0f, -1f) })
        {
            var d = new Vector3(x * h, -h, -y * h);   // z-up (x, y, -h) as y-up
            seen[i++] = s == null ? 1f : Math.Clamp(s[0] + s[1] * d.X + s[2] * d.Y + s[3] * d.Z, 0f, 1f);
        }
        return seen;
    }

    // the lamp's sight past its own solid parts (its opaque unlit meshes, as FieldBuilder.Occluders gives them), looked out
    // from the places
    internal static float[] SightOf(List<(ModelMesh Mesh, Func<Vector3, Vector3> Place)> parts, Vector3 head, IEnumerable<Vector3> from)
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
        return LampGrid.Sight(new Vec3(head.X, head.Y, head.Z), from.Select(p => new Vec3(p.X, p.Y, p.Z)).ToList(), tri.ToArray());
    }

    // the places the field looks out from: the source's (LampHead.Points, as FieldBuilder.LampCentre); none: the head
    static List<Vector3> From(LampHead light, Vector3 head) => light.Points(8);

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
            + $"+y {light.Toward(Vector3.UnitY):P0} -y {light.Toward(-Vector3.UnitY):P0}; floor sees {string.Join(" ", Seen(parts, head, From(light, head)).Select(v => v.ToString("F2")))}");
        Assert.That(light.Weight, Is.GreaterThan(0));
        Assert.That(head.Z, Is.InRange(99f, 123f));   // between the panes' bottom and top
        Assert.That(new Vector2(head.X, head.Y).Length(), Is.LessThan(3f));
        Assert.That(size, Is.LessThan(20f));
        foreach (var side in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY })
            Assert.That(light.Toward(side), Is.InRange(0.15, 0.35), $"light toward {side}");
        Assert.That(Seen(parts, head, From(light, head)), Has.All.GreaterThanOrEqualTo(0.5f));
    }

    /// <summary>Every lamp model the fields place (<see cref="NightGlow.LampModel"/>): its head read on its texture against the
    /// middle of its lit bounds, and how much of its light the floor gets each of four ways past its own parts from each (the
    /// bounds' middle, the source's places). No side the floor saw at least half the light on may fall below half; sides
    /// darker by over a tenth are logged (a head moved off a point in the air onto its lamp sees that lamp's housing), with
    /// the counts per model (fields, placed, cycle fields) and the moves.</summary>
    [Test]
    [GameData]
    public void EveryLampModelsHead()
    {
        var (packs, spec) = NifEnv.Open();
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
        var maps = Maps(packs);
        int read = 0, moved = 0, lost = 0, gained = 0;
        var log = new List<string>();
        var shut = new List<string>();
        var darker = new List<string>();
        foreach (var (en, n) in placed.OrderByDescending(p => p.Value.Placed))
        {
            ModelData md;
            try { md = Lamp(spec, packs, en); }
            catch (Exception) { continue; }
            var parts = Parts(md);
            if (!parts.Any(p => p.Mesh.Bound != null && Lit(p.Mesh))) continue;
            var (head, size, light) = LampHead.Of(parts, Lit, maps);
            var before = BoundsMiddle(parts);
            float[] seenBefore = Seen(parts, before, Array.Empty<Vector3>()), seenAfter = Seen(parts, head, From(light, head));
            int openBefore = seenBefore.Count(v => v >= 0.5f), openAfter = seenAfter.Count(v => v >= 0.5f);
            if (seenAfter.Zip(seenBefore, (x, y) => x < y - 0.1f).Any(d => d)) darker.Add(Path.GetFileNameWithoutExtension(en));
            if (light.Weight > 0) read++;
            float off = Vector3.Distance(head, before);
            if (off > 5) moved++;
            if (openAfter < openBefore) lost++;
            if (openAfter > openBefore) gained++;
            log.Add($"  {Path.GetFileNameWithoutExtension(en)}: fields {n.Fields}, placed {n.Placed} ({n.Cycle} in cycle fields); "
                + $"head moved {off:F1} (z {before.Z:F1} -> {head.Z:F1}), size {size:F1}, open sides {openBefore} -> {openAfter}, "
                + $"floor sees {string.Join(" ", seenBefore.Select(v => v.ToString("F2")))} -> {string.Join(" ", seenAfter.Select(v => v.ToString("F2")))}"
                + (light.Weight > 0 ? "" : " (bounds)"));
            if (seenAfter.Zip(seenBefore, (x, y) => y >= 0.5f && x < 0.5f).Any(d => d)) shut.Add(Path.GetFileNameWithoutExtension(en));
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {placed.Count} lamp models placed ({placed.Values.Sum(v => v.Placed)} lamps, "
            + $"{placed.Values.Sum(v => v.Cycle)} in cycle fields); {read} heads read on the texture, {moved} moved over 5 units, "
            + $"open sides lost {lost}, gained {gained}");
        foreach (var line in log) TestContext.Progress.WriteLine(line);
        TestContext.Progress.WriteLine($"{DataSets.Var}: a side darker by over a tenth: {string.Join(", ", darker)}");
        Assert.That(read, Is.GreaterThan(placed.Count / 2));
        Assert.That(shut, Is.Empty, "models with a side the new head shuts");
    }

    /// <summary>No cell edge of the lamp grid shows with the heads and sights the lamps now get: crowds of real lamp models
    /// (the Tria street lamp, open all round, and lamps their own housings or plates shut in on some sides, whose sights the
    /// source's places now give in part), each at its head's height and reach, close enough that the cells leave lamps out,
    /// step under a display step at every edge (<see cref="LampGrid.Seams"/>).</summary>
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
            kinds.Add((name, head, size, SightOf(parts, head, From(light, head))));
        }
        Assert.That(kinds, Has.Count.GreaterThanOrEqualTo(4));
        Assert.That(kinds.Count(k => k.Sight != null), Is.GreaterThanOrEqualTo(2), "lamps shut in on some side");
        foreach (var gap in new[] { 70, 40 })
        {
            var lamps = Enumerable.Range(0, 30).Select(i =>
            {
                var k = kinds[i % kinds.Count];
                double drop = Math.Max(k.Head.Z, 20);
                return new NightLamps.Lamp(new Vec3(i % 6 * gap + k.Head.X, i / 6 * gap + k.Head.Y, drop), NightLamps.RangeFor((float)drop),
                    Size: k.Size, Emit: new[] { 0.02f, 0.02f, 0.02f }, Sight: k.Sight) with { Drop = (float)drop };
            }).ToList();
            var g = LampGrid.Build(lamps);
            var now = g.Seams();
            TestContext.Progress.WriteLine($"{DataSets.Var}: {gap} apart: cell {g.Cell} {g.Nx}x{g.Nz} overflow {g.Overflow}; now {now}");
            Assert.That(g.Overflow, Is.GreaterThan(0), $"{gap} apart: the case needs cells that leave lamps out");
            Assert.That(now.Edges, Is.GreaterThan(20));
            Assert.That(now.Seams, Is.Zero, $"{gap} apart: {now}");
        }
    }
}
