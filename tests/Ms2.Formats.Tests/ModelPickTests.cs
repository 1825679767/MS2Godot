using System.Numerics;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The client's actor hit pick pieces (<see cref="ModelPick"/>, <see cref="PickChoice"/>): NiCollisionUtils' front-only
/// triangle and ray-sphere tests, GameObject::vfunc_38's choice of record, and which meshes the pick can read.
/// </summary>
[DataFixture]
public class ModelPickTests
{
    static readonly Vector3 A = new(0, 0, 0), B = new(1, 0, 0), C = new(0, 1, 0);

    /// <summary>IntersectTriangle with bCull: a ray meeting the front (counter-clockwise seen from the ray's side, the
    /// determinant positive) hits at its parameter; the back side, a parallel ray, a miss and a triangle behind give none.</summary>
    [Test]
    public void FrontTriangleTakesOnlyTheFront()
    {
        // the determinant is edge1 . (d x edge2): for d = -z and (A, B, C) counter-clockwise about +z it is 1
        Assert.That(ModelPick.FrontTriangle(new Vector3(0.25f, 0.25f, 5), -Vector3.UnitZ, A, B, C, out float r), Is.True);
        Assert.That(r, Is.EqualTo(5f).Within(1e-5f));
        Assert.That(ModelPick.FrontTriangle(new Vector3(0.25f, 0.25f, -5), Vector3.UnitZ, A, B, C, out _), Is.False, "back side");
        Assert.That(ModelPick.FrontTriangle(new Vector3(0.25f, 0.25f, 5), Vector3.UnitX, A, B, C, out _), Is.False, "parallel");
        Assert.That(ModelPick.FrontTriangle(new Vector3(0.75f, 0.75f, 5), -Vector3.UnitZ, A, B, C, out _), Is.False, "outside");
        Assert.That(ModelPick.FrontTriangle(new Vector3(0.25f, 0.25f, -5), -Vector3.UnitZ, A, B, C, out _), Is.False, "behind");
        // on an edge (s + t = det) still hits
        Assert.That(ModelPick.FrontTriangle(new Vector3(0.5f, 0.5f, 1), -Vector3.UnitZ, A, B, C, out r), Is.True);
        Assert.That(r, Is.EqualTo(1f).Within(1e-5f));
    }

    /// <summary>FindRaySphereIntersectHelper: the entry point; an origin inside is the hit (parameter 0); a sphere behind or
    /// beside the ray gives none.</summary>
    [Test]
    public void SphereEntryInsideAndBehind()
    {
        Assert.That(ModelPick.Sphere(new Vector3(0, 0, 10), -Vector3.UnitZ, Vector3.Zero, 2, out float t), Is.True);
        Assert.That(t, Is.EqualTo(8f).Within(1e-5f));
        Assert.That(ModelPick.Sphere(new Vector3(0, 0, 1), -Vector3.UnitZ, Vector3.Zero, 2, out t), Is.True);
        Assert.That(t, Is.EqualTo(0f));
        Assert.That(ModelPick.Sphere(new Vector3(0, 0, 10), Vector3.UnitZ, Vector3.Zero, 2, out _), Is.False, "behind");
        Assert.That(ModelPick.Sphere(new Vector3(3, 0, 10), -Vector3.UnitZ, Vector3.Zero, 2, out _), Is.False, "beside");
        Assert.That(ModelPick.Bound(new Vector3(3, 0, 10), -Vector3.UnitZ, Vector3.Zero, 2), Is.False);
        Assert.That(ModelPick.Bound(new Vector3(1, 0, 10), -Vector3.UnitZ, Vector3.Zero, 2), Is.True);
    }

    /// <summary>A sphere about two thousand units down the ray: one a few hundredths of a unit across and 0.65 off the ray
    /// is missed (a bone scaled to nothing: read as hit through b^2 - a c in floats), one of radius 0.7 is hit.</summary>
    [Test]
    public void SphereFarDownTheRay()
    {
        var o = new Vector3(-425.91714f, 1954.1224f, -299.9999f);
        var d = new Vector3(0.20882307f, -0.9580874f, 0.1961161f);
        var c = new Vector3(0.8490378f, -5.152642f, 101.64578f);
        float along = Vector3.Dot(c - o, d) / d.LengthSquared();
        double off = (c - (o + d * along)).Length();
        Assert.That(off, Is.EqualTo(0.649).Within(0.01));
        Assert.That(ModelPick.Sphere(o, d, c, 0.0018f, out _), Is.False);
        Assert.That(ModelPick.Sphere(o, d, c, 0.7f, out float t), Is.True);
        Assert.That(t, Is.EqualTo(along).Within(1f));
    }

    /// <summary>vfunc_38 (gameobject.cpp:800-836): no record leaves the point; the records within the range of the start pick
    /// the one nearest the point; with none within the range (range 0, the fixed big monster's), the first record by distance.</summary>
    [Test]
    public void ChoiceIsNearestThePointWithinRangeElseFirst()
    {
        var pos = new Vector3(0, 0, 100);
        var dir = Vector3.UnitX;
        var c = new PickChoice(pos - dir * 2000, pos, 2000);
        Assert.That(c.Result(out var p), Is.False);
        Assert.That(p, Is.EqualTo(pos));
        // two body hits: the entry at x -30 (distance 1970) and a far one at x 40 (2040, out of range)
        c.Add(new Vector3(40, 0, 100), 2040);
        c.Add(new Vector3(-30, 0, 100), 1970);
        c.Add(new Vector3(-60, 0, 100), 1940);
        Assert.That(c.Result(out p), Is.True);
        Assert.That(p, Is.EqualTo(new Vector3(-30, 0, 100)), "within range, nearest the point");

        var big = new PickChoice(pos, pos, 0);
        big.Add(new Vector3(30, 0, 100), 30);
        big.Add(new Vector3(10, 0, 100), 10);
        Assert.That(big.Result(out p), Is.True);
        Assert.That(p, Is.EqualTo(new Vector3(10, 0, 100)), "range 0: the first record by distance");
    }

    /// <summary>Triangles places the mesh by its transform (here scale 2, a quarter turn, a move) and gives the world point
    /// and the world distance; a ray missing the world bound gives none.</summary>
    [Test]
    public void TrianglesAtTheMeshTransform()
    {
        var m = new ModelMesh
        {
            PositionReadable = true, Positions = new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 }, Indices = new[] { 0, 1, 2 },
            Bound = new[] { 0.3f, 0.3f, 0f, 1f },
        };
        var world = Matrix4x4.CreateScale(2) * Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateTranslation(10, 0, 0);
        // the triangle now lies in the xz plane at y 0, its front facing -y; (0.25, 0.25) of it is (10.5, 0, 0.5)
        var o = new Vector3(10.5f, -7, 0.5f);
        var c = new PickChoice(o, o + Vector3.UnitY * 7, 7);
        Assert.That(ModelPick.Triangles(m, world, 2, o, Vector3.UnitY, ref c), Is.EqualTo(1));
        Assert.That(c.Result(out var p), Is.True);
        Assert.That(Vector3.Distance(p, new Vector3(10.5f, 0, 0.5f)), Is.LessThan(1e-4f));
        var miss = new PickChoice(o, o, 7);
        Assert.That(ModelPick.Triangles(m, world, 2, new Vector3(30, -7, 0), Vector3.UnitY, ref miss), Is.EqualTo(0));
        m.PositionReadable = false;
        Assert.That(ModelPick.Triangles(m, world, 2, o, Vector3.UnitY, ref miss), Is.EqualTo(0), "no readable POSITION");
    }

    /// <summary>The runs of triangles a pick skips by their spheres (<see cref="ModelPick.ChunksOf"/>) hold no hit: over a
    /// random mesh of 1000 triangles and 500 rays, the hits and their distances are each triangle's own.</summary>
    [Test]
    public void ChunksSkipNoHit()
    {
        var rng = new Random(7);
        float R(float a) => (float)(rng.NextDouble() * 2 - 1) * a;
        var pos = new float[3000 * 3];
        for (int i = 0; i < pos.Length; i++) pos[i] = R(100);
        var idx = new int[3000];
        for (int i = 0; i < idx.Length; i++) idx[i] = i;
        // small triangles: each vertex near its triangle's first
        for (int t = 0; t < 1000; t++)
            for (int j = 1; j < 3; j++)
                for (int c = 0; c < 3; c++) pos[(t * 3 + j) * 3 + c] = pos[t * 9 + c] + R(15);
        var m = new ModelMesh { PositionReadable = true, Positions = pos, Indices = idx };
        Assert.That(ModelPick.ChunksOf(m), Has.Length.EqualTo((1000 + ModelPick.ChunkTriangles - 1) / ModelPick.ChunkTriangles * 4));
        int total = 0;
        for (int i = 0; i < 500; i++)
        {
            var o = new Vector3(R(150), R(150), R(150));
            var d = Vector3.Normalize(new Vector3(R(1), R(1), R(1)));
            var c = new PickChoice(o, o + d * 300, 300);
            int hits = ModelPick.Triangles(m, Matrix4x4.Identity, 1, o, d, ref c);
            var all = new PickChoice(o, o + d * 300, 300);
            int brute = 0;
            for (int t = 0; t < 1000; t++)
            {
                Vector3 V(int k) => new(pos[k * 3], pos[k * 3 + 1], pos[k * 3 + 2]);
                if (!ModelPick.FrontTriangle(o, d, V(t * 3), V(t * 3 + 1), V(t * 3 + 2), out float r)) continue;
                all.Add(o + r * d, r);
                brute++;
            }
            Assert.That(hits, Is.EqualTo(brute), $"ray {i}");
            c.Result(out var p1);
            all.Result(out var p2);
            Assert.That(Vector3.Distance(p1, p2), Is.LessThan(1e-3f), $"ray {i}");
            total += hits;
        }
        Assert.That(total, Is.GreaterThan(20), "the rays hit some triangles");
    }

    /// <summary>A pick allocates nothing (it runs per hit record).</summary>
    [Test]
    public void PickAllocatesNothing()
    {
        var pos = new float[300 * 9];
        var idx = new int[300 * 3];
        for (int k = 0; k < 300; k++)
        {
            pos[k * 9 + 3] = 1; pos[k * 9 + 7] = 1;
            for (int j = 0; j < 3; j++) { pos[k * 9 + j * 3 + 2] = k; idx[k * 3 + j] = k * 3 + j; }
        }
        var m = new ModelMesh { PositionReadable = true, Positions = pos, Indices = idx, Bound = new[] { 0f, 0f, 150f, 400f } };
        var world = Matrix4x4.Identity;
        var o = new Vector3(0.2f, 0.2f, 1000);
        void Run()
        {
            var c = new PickChoice(o, o - Vector3.UnitZ * 500, 2000);
            ModelPick.Triangles(m, world, 1, o, -Vector3.UnitZ, ref c);
            ModelPick.Sphere(o, -Vector3.UnitZ, Vector3.Zero, 10, out _);
            c.Result(out _);
        }
        for (int i = 0; i < 100; i++) Run();
        // the least of a few passes: a tier-up of the loop while measuring is the runtime's, not the pick's
        long least = long.MaxValue;
        for (int pass = 0; pass < 5 && least != 0; pass++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) Run();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0));
    }

    /// <summary>
    /// Which meshes the pick reads, over the npc, item and character models: a rigid mesh is triangle picked only with an
    /// F_FLOAT32_3 POSITION stream of CPU_READ access (02010001_stan's are, 02010010_rollingthunder's 0x12 ones are not); a
    /// skinned mesh never (its skin draws from GPU streams) and it carries its bone bounds with their names. Each readable
    /// mesh's first whole triangle is hit at its centroid by a ray onto its front.
    /// </summary>
    [Test]
    [GameData]
    public void ReadableMeshesAndTheirTriangles()
    {
        var (packs, spec) = NifEnv.Open();
        ModelData Load(string arch, string path) => ModelData.Load(NifFile.Load(spec, packs.Read(arch, path)));
        var stan = Load("Resource/Model/Npc", "02/01/02010001/02010001_stan.nif");
        Assert.That(stan.Meshes.Any(m => !m.Skinned && m.PositionReadable), Is.True, "stan's rigid meshes are readable");
        var thunder = Load("Resource/Model/Npc", "02/01/02010010/02010010_rollingthunder.nif");
        Assert.That(thunder.Meshes.Where(m => !m.Skinned).All(m => !m.PositionReadable), Is.True, "access 0x12: not readable");

        int readable = 0, skinned = 0, models = 0;
        var faults = new List<string>();
        foreach (var arch in new[] { "Resource/Model/Npc", "Resource/Model/Item", "Resource/Model/Character" })
        {
            int n = 0;
            foreach (var e in packs.List(arch))
            {
                if (!e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase) || n++ >= 400) continue;
                ModelData md;
                try { md = Load(arch, e); } catch (Exception) { continue; }
                models++;
                foreach (var m in md.Meshes)
                {
                    if (m.Skinned)
                    {
                        skinned++;
                        if (m.PositionReadable) faults.Add($"{e} {m.Name}: skinned with a readable POSITION");
                        if (m.BoneBounds != null && m.BoneBoundNames?.Length != m.BoneBounds.Count)
                            faults.Add($"{e} {m.Name}: bone bound names");
                        continue;
                    }
                    if (!m.PositionReadable) continue;
                    readable++;
                    if (!FirstTriangleHit(m)) faults.Add($"{e} {m.Name}: no hit at its first triangle");
                }
            }
        }
        TestContext.Progress.WriteLine($"{models} models: {readable} readable rigid meshes, {skinned} skinned");
        Assert.That(readable, Is.GreaterThan(100));
        Assert.That(faults, Is.Empty, string.Join("\n", faults.Take(20)));
    }

    static bool FirstTriangleHit(ModelMesh m)
    {
        var p = m.Positions;
        for (int k = 0; k + 2 < m.Indices.Length; k += 3)
        {
            Vector3 V(int i) => new(p[i * 3], p[i * 3 + 1], p[i * 3 + 2]);
            var a = V(m.Indices[k]); var b = V(m.Indices[k + 1]); var c = V(m.Indices[k + 2]);
            var n = Vector3.Cross(b - a, c - a);
            if (n.Length() < 1e-3f) continue;
            n = Vector3.Normalize(n);
            var centroid = (a + b + c) / 3;
            var o = centroid + n * 50;
            var choice = new PickChoice(o, centroid, 100);   // past the centroid's 50: at 50 the float distance can fall out of range and leave the first record, a face stacked above
            // the mesh's own bound may leave out a vertex: test the triangles without it
            var bound = m.Bound;
            m.Bound = null;
            ModelPick.Triangles(m, Matrix4x4.Identity, 1, o, -n, ref choice);
            m.Bound = bound;
            return choice.Result(out var hit) && Vector3.Distance(hit, centroid) < 0.05f;
        }
        return true;
    }

    [Test]
    public void BoundAndChunkDoNotDropSmallTrianglesAtRange2000()
    {
        var rng = new Random(42);
        int dropped = 0;
        for (int i = 0; i < 200; i++)
        {
            var d = Vector3.Normalize(new Vector3((float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1)));
            var u = Vector3.Normalize(Vector3.Cross(d, MathF.Abs(d.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            var v = Vector3.Cross(d, u);
            var center = new Vector3((float)(rng.NextDouble() * 100 - 50), (float)(rng.NextDouble() * 100 - 50), (float)(rng.NextDouble() * 100 - 50));
            // a small front-facing triangle (radius about 0.25) around the centre, the ray through the centre from 2000 away
            var a = center - u * 0.25f - v * 0.25f;
            var b = center + u * 0.25f - v * 0.25f;
            var c = center + v * 0.25f;
            if (Vector3.Dot(b - a, Vector3.Cross(d, c - a)) < 0) (b, c) = (c, b);
            var m = new ModelMesh
            {
                PositionReadable = true,
                Positions = new[] { a.X, a.Y, a.Z, b.X, b.Y, b.Z, c.X, c.Y, c.Z },
                Indices = new[] { 0, 1, 2 },
                Bound = new[] { center.X, center.Y, center.Z, 0.36f },
            };
            var o = center - d * 2000f;
            var choice = new PickChoice(o, center, 2000f);
            if (ModelPick.Triangles(m, Matrix4x4.Identity, 1f, o, d, ref choice) == 0) dropped++;
        }
        Assert.That(dropped, Is.EqualTo(0), "small triangles at range 2000 must not be culled by Bound");
    }
}
