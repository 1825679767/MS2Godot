using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;
using static Ms2.Formats.Model.NifCollision;

namespace Ms2.Formats.Tests;

/// <summary>
/// The collision test that hides a pony tail under a full hat (<see cref="NifCollision"/>; CEquipment::FUN_1411ed270,
/// equipment.cpp:2534-2622, over the engine's NiCollisionGroup): the shapes, the walk's rules one by one on small made-up trees,
/// and every hat and tail of the item data.
/// </summary>
[TestFixture]
public class NifCollisionTests
{
    static readonly Vec3[] Upright = { new(1, 0, 0), new(0, 1, 0), new(0, 0, 1) };
    static CollisionShape Ball(double x, double r = 1) => CollisionShape.Sphere(new Vec3(x, 0, 0), r);
    static Xform At(double x, double scale = 1) => new(new Vec3(x, 0, 0), new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, scale);

    static Node Volume(string name, CollisionShape shape, Spread spread = Spread.Always, params Node[] children) =>
        new() { Name = name, HasData = true, Mode = UseAbv, Propagation = spread, Volume = shape, Children = children };
    static Node Plain(string name, params Node[] children) => new() { Name = name, Children = children };

    /// <summary>A flat square of side 2 in the plane x = <paramref name="x"/>.</summary>
    static Node Sheet(string name, double x, int mode = 0, bool readable = true) => new()
    {
        Name = name, IsMesh = true, Readable = readable, HasData = mode != 0, Mode = mode, VertexCount = 4, Regions = new[] { (0, 4) },
        Positions = new[] { (float)x, -1, -1, (float)x, 1, -1, (float)x, 1, 1, (float)x, -1, 1 }, Triangles = new[] { 0, 1, 2, 0, 2, 3 },
    };

    /// <summary>A flat square of side 2 in the plane z = 0 around <paramref name="x"/>: it cuts a <see cref="Sheet"/> there.</summary>
    static Node Floor(string name, double x, int mode = 0) => new()
    {
        Name = name, IsMesh = true, HasData = mode != 0, Mode = mode, VertexCount = 4, Regions = new[] { (0, 4) },
        Positions = new[] { (float)x - 1, -1, 0, (float)x + 1, -1, 0, (float)x + 1, 1, 0, (float)x - 1, 1, 0 }, Triangles = new[] { 0, 1, 2, 0, 2, 3 },
    };

    static CapModel Cap(params Node[] attached) =>
        new(Of(attached), false, attached.Select(n => new Placed(n, Xform.Identity)).ToArray());
    static bool Hides(Node cap, Node tail, double at = 0) => Touches(new[] { Cap(cap) }, new Placed(tail, At(at)));

    [Test]
    public void TheShapesTouchUpToTheirSurface()
    {
        var box = CollisionShape.Box(new Vec3(0, 0, 0), Upright, new double[] { 1, 2, 3 });
        var pill = CollisionShape.Capsule(new Vec3(0, 0, 0), new Vec3(0, 0, 1), 2, 1);     // the segment runs z -2 .. 2
        bool T(CollisionShape a, CollisionShape b) { Assert.That(CollisionShape.Touch(b, a), Is.EqualTo(CollisionShape.Touch(a, b)), "the order of a pair"); return CollisionShape.Touch(a, b); }
        Assert.Multiple(() =>
        {
            Assert.That(T(Ball(0), Ball(1.9)), Is.True);
            Assert.That(T(Ball(0), Ball(2.1)), Is.False);
            Assert.That(T(box, Ball(1.9)), Is.True);
            Assert.That(T(box, Ball(2.1)), Is.False);
            Assert.That(T(box, CollisionShape.Sphere(new Vec3(0, 0, 3.9), 1)), Is.True);
            Assert.That(T(box, CollisionShape.Sphere(new Vec3(1.8, 2.8, 0), 1)), Is.False, "beside the box's edge");
            Assert.That(T(pill, Ball(1.9)), Is.True);
            Assert.That(T(pill, Ball(2.1)), Is.False);
            Assert.That(T(pill, CollisionShape.Sphere(new Vec3(0, 0, 3.9), 1)), Is.True, "the round end");
            Assert.That(T(pill, CollisionShape.Sphere(new Vec3(0, 0, 4.1), 1)), Is.False);
            Assert.That(T(pill, box.In(At(1.9))), Is.True);
            Assert.That(T(pill, box.In(At(2.1))), Is.False);
            Assert.That(T(pill, pill.In(At(1.9))), Is.True);
            Assert.That(T(pill, pill.In(At(2.1))), Is.False);
            Assert.That(T(box, box.In(At(1.9))), Is.True);
            Assert.That(T(box, box.In(At(2.1))), Is.False);
            Assert.That(T(CollisionShape.Union(Ball(9), Ball(0)), Ball(1.9)), Is.True, "a union by any member");
            Assert.That(T(CollisionShape.Union(), Ball(0)), Is.False);
            Assert.That(T(Ball(0).In(At(0, 3)), Ball(3.9)), Is.True, "the size takes the scale");
        });
    }

    [Test]
    public void TheShapesTouchATriangle()
    {
        Vec3 a = new(0, -5, -5), b = new(0, 5, -5), c = new(0, 0, 5);
        var box = CollisionShape.Box(new Vec3(0, 0, 0), Upright, new double[] { 1, 1, 1 });
        var pill = CollisionShape.Capsule(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 2, 1);
        var standing = CollisionShape.Capsule(new Vec3(0, 0, 0), new Vec3(0, 0, 1), 0.5, 1);
        Assert.Multiple(() =>
        {
            Assert.That(Ball(0.9).Touches(a, b, c), Is.True);
            Assert.That(Ball(1.1).Touches(a, b, c), Is.False);
            Assert.That(box.In(At(0.9)).Touches(a, b, c), Is.True);
            Assert.That(box.In(At(1.1)).Touches(a, b, c), Is.False);
            Assert.That(pill.In(At(1.9)).Touches(a, b, c), Is.True);
            Assert.That(pill.In(At(2.1)).Touches(a, b, c), Is.False, "the engine's quick out: the round end counts only up to the longer size");
            Assert.That(standing.In(At(0.9)).Touches(a, b, c), Is.True);
            Assert.That(standing.In(At(1.1)).Touches(a, b, c), Is.False);
            Assert.That(CollisionShape.TrianglesTouch(a, b, c, new(-1, 0, 0), new(1, 0, 0), new(1, 1, 0)), Is.True);
            Assert.That(CollisionShape.TrianglesTouch(a, b, c, new(1, 0, 0), new(2, 0, 0), new(2, 1, 0)), Is.False);
        });
    }

    [Test]
    public void ATailInTheCapIsHiddenAndOneBesideItIsNot()
    {
        var cap = Volume("CP", Ball(0));
        var tail = Volume("HR0", Ball(0));
        Assert.That(Hides(cap, tail, 1.9), Is.True);
        Assert.That(Hides(cap, tail, 2.1), Is.False);
    }

    /// <summary>No node called CP or CPA: nothing is tested. The volume of the CP node is then the only one, else every volume of
    /// every cap model counts.</summary>
    [Test]
    public void OnlyACapWithItsNodeHides()
    {
        var tail = Volume("HR0", Ball(0));
        Assert.Multiple(() =>
        {
            Assert.That(Hides(Volume("Hat", Ball(0)), tail), Is.False, "no CP");
            Assert.That(Hides(Volume("CPA", Ball(0)), tail), Is.True);
            Assert.That(Hides(Plain("CP", Volume("Brim", Ball(0))), tail), Is.True, "a volume below a bare CP");
            Assert.That(Hides(Volume("CP", Ball(50), Spread.Never, Volume("Brim", Ball(0))), tail), Is.False, "CP's own volume stands alone");
            Assert.That(Hides(Plain("CP"), tail), Is.False, "no volume at all");
            Assert.That(Touches(new[] { Cap(Plain("CP")), Cap(Volume("Hat", Ball(0))) }, new Placed(tail, At(0))), Is.True, "the volume of a second model");
            Assert.That(Touches(new[] { new CapModel(Of(Volume("Hat", Ball(0))), true, new[] { new Placed(Volume("Hat", Ball(0)), At(0)) }) }, new Placed(tail, At(0))),
                Is.True, "a kfm model without the node answers with its scene root");
            Assert.That(Touches(Array.Empty<CapModel>(), new Placed(tail, At(0))), Is.False);
        });
    }

    [Test]
    public void TheWalkFollowsThePropagationModes()
    {
        var tail = Volume("HR0", Ball(0));
        Node Cp(CollisionShape own, Spread spread) => Volume("CP", own, spread, Volume("Inner", Ball(0)));
        Assert.Multiple(() =>
        {
            Assert.That(Hides(Cp(Ball(50), Spread.Always), tail), Is.True, "always: the child is asked after a miss");
            Assert.That(Hides(Cp(Ball(50), Spread.OnFailure), tail), Is.True);
            Assert.That(Hides(Cp(Ball(50), Spread.OnSuccess), tail), Is.False);
            Assert.That(Hides(Cp(Ball(50), Spread.Never), tail), Is.False);
            Assert.That(Hides(Cp(Ball(0), Spread.OnSuccess), tail), Is.True);
            // the last pair asked decides: the outer volume hits, its child misses
            Assert.That(Hides(Volume("CP", Ball(0), Spread.OnSuccess, Volume("Inner", Ball(50))), tail), Is.False);
            // an untested node opens only when it always propagates
            Node Untested(Spread s) => new() { Name = "CP", HasData = true, Mode = NoTest, Propagation = s, Children = new[] { Volume("Inner", Ball(0)) } };
            Assert.That(Hides(Untested(Spread.Always), tail), Is.True);
            Assert.That(Hides(Untested(Spread.OnSuccess), tail), Is.False);
        });
    }

    /// <summary>A mesh without data in the tail gets a box tree for the test, and is asked against volumes and meshes by its
    /// triangles; a cap mesh the CPU cannot read is no collider.</summary>
    [Test]
    public void BareMeshesAreTestedByTheirTriangles()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Hides(Volume("CP", Ball(0)), Plain("HR0", Sheet("Hair", 0.9))), Is.True);
            Assert.That(Hides(Volume("CP", Ball(0)), Plain("HR0", Sheet("Hair", 1.1))), Is.False);
            Assert.That(Hides(Sheet("CP", 0, UseTri), Floor("HR0", 0.5, UseTri)), Is.True);
            Assert.That(Hides(Sheet("CP", 0, UseTri), Floor("HR0", 1.5, UseTri)), Is.False);
            Assert.That(Hides(Sheet("CP", 0, UseObb), Plain("HR0", Floor("Hair", 0.5))), Is.True);
            Assert.That(Hides(Sheet("CP", 0, UseObb), Plain("HR0", Floor("Hair", 1.5))), Is.True,
                "by boxes: the rectangle around the half square's long side stands out by 1, where the triangles themselves miss");
            Assert.That(Hides(Sheet("CP", 0, UseObb), Plain("HR0", Floor("Hair", 2.5))), Is.False);
            Assert.That(Hides(Plain("CP", Sheet("Hat", 0, UseTri)), Floor("HR0", 0.5, UseTri)), Is.True);
            Assert.That(Hides(Plain("CP", Sheet("Hat", 0, UseTri, readable: false)), Floor("HR0", 0.5, UseTri)), Is.False);
        });
    }

    /// <summary>The group tests its colliders against each other too (NiCollisionGroup.cpp:160-235).</summary>
    [Test]
    public void ACapThatTouchesItselfHidesEveryTail()
    {
        var far = Volume("HR0", Ball(0));
        Assert.That(Hides(Plain("CP", Volume("A", Ball(0)), Volume("B", Ball(1))), far, 100), Is.True);
        Assert.That(Hides(Plain("CP", Volume("A", Ball(0)), Volume("B", Ball(9))), far, 100), Is.False);
    }

    [Test]
    public void ATestLeavesTheTreesAsTheyWere()
    {
        var tail = Plain("HR0", Sheet("Hair", 0.9));
        var cap = Volume("CP", Ball(0));
        for (int i = 0; i < 3; i++)
        {
            Assert.That(Hides(cap, tail), Is.True);
            Assert.That(Hides(cap, tail, 100), Is.False);
        }
        Assert.That(tail.Children[0].HasData, Is.False);
    }
}

/// <summary>Every tail and every hat of the item data through the reader and the test, both data sets.</summary>
[DataFixture]
public class PonyCapCollisionSweepTests
{
    /// <summary>All files read, no volume or pair is of a kind the port leaves out, most hats and tails carry volumes, and a
    /// tail that sits inside a hat's volumes is found. Each pair is put on one spot, where the walk gets furthest; the real
    /// places are the pony census's (res://tests/pony_census.tscn).</summary>
    [Test, GameData]
    public void EveryHatAndTailIsReadAndTested()
    {
        using var packs = new PackSet(DataSets.Dir());
        var spec = new NifSpec(NifEnv.NifXml());
        var items = new EffectAttachSweepTests.ItemModels(packs, spec);
        const string archive = "Resource/Model/Item";
        var trees = new Dictionary<string, NifCollision>(StringComparer.Ordinal);

        List<(NifCollision Tree, bool Kfm, string Self)> Files(int prefix, string slot, Func<XElement, bool> want)
        {
            var doc = packs.Exists("Xml", $"itemmodel/{prefix}.xml") ? PackXml.Parse(packs.Read("Xml", $"itemmodel/{prefix}.xml")) : PerFileTable.ItemModels(packs, prefix);
            var found = new Dictionary<(string, string), (NifCollision, bool, string)>();
            foreach (var a in doc.Descendants("ItemModel").SelectMany(m => m.Descendants("slot")).Where(s => (string)s.Attribute("name") == slot)
                         .SelectMany(s => s.Elements("asset")).Where(want))
            {
                string name = (string)a.Attribute("name") ?? "", self = (string)a.Attribute("selfnode");
                if (items.Entry(name) is not { } entry || !packs.Exists(archive, entry) || string.IsNullOrEmpty(self)) continue;
                if (!trees.TryGetValue(entry, out var tree))
                    trees[entry] = tree = items.Unread.Read(entry, () => NifCollision.Read(NifFile.Load(spec, packs.Read(archive, entry))));
                if (tree != null) found[(entry, self)] = (tree, !name.Trim().EndsWith(".nif", StringComparison.OrdinalIgnoreCase), self);
            }
            return found.Values.ToList();
        }

        var tails = Files(102, "HR", a => (string)a.Attribute("pony") is { } p && p != "0");
        var caps = Files(113, "CP", _ => true);
        items.Unread.Check();
        static bool Any(NifCollision t) => t.Roots.SelectMany(r => r.Below()).Any(n => n.HasData);
        int withData = caps.Count(c => Any(c.Tree)), tailsWithData = tails.Count(t => Any(t.Tree)), unported = 0, pairs = 0, hits = 0;
        foreach (var c in caps.Where(c => Any(c.Tree)))
        {
            var cap = new[] { new CapModel(c.Tree, c.Kfm, c.Tree.SelfNodes(c.Self).Select(n => new Placed(n, Xform.Identity)).ToArray()) };
            foreach (var t in tails)
            {
                if (t.Tree.SelfNodes(t.Self).FirstOrDefault() is not { } first) continue;
                pairs++;
                if (Touches(cap, new Placed(first, Xform.Identity), out int left)) hits++;
                unported += left;
            }
        }
        TestContext.Out.WriteLine($"{tails.Count} tails, {tailsWithData} with collision data; {caps.Count} hats, {withData} with; {pairs} pairs on one spot, {hits} touch");
        Assert.Multiple(() =>
        {
            Assert.That(trees.Values.Sum(t => t?.UnreadVolumes ?? 0), Is.Zero, "volumes of a kind that is not read");
            Assert.That(unported, Is.Zero, "pairs that ask for a test the port leaves out");
            Assert.That(tailsWithData, Is.GreaterThan(tails.Count * 9 / 10));
            Assert.That(withData, Is.GreaterThan(caps.Count / 3));
            Assert.That(hits, Is.GreaterThan(pairs / 10));
            Assert.That(hits, Is.LessThan(pairs));
        });
    }
}
