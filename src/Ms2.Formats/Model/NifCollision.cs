using Ms2.Formats.Nif;

namespace Ms2.Formats.Model;

/// <summary>
/// The scene tree of an item nif with its NiCollisionData, and the test with which the client hides a pony tail that touches
/// the cap: CEquipment::FUN_1411ed270 (equipment.cpp:2534-2622) puts the cap's collision objects and the tail's into an
/// NiCollisionGroup and asks TestCollisions(0). The volumes say little by themselves: which pair is asked, in which order and
/// what ends the walk follow the engine (NiCollisionGroup.cpp:160-235, NiCollisionTraversals.cpp:270-957), quirks included.
/// The tree is read once and never changes; what the engine adds during a test (data for bare meshes, boxes) lives in the test.
/// </summary>
public sealed class NifCollision
{
    // NiCollisionData::CollisionMode as the engine keeps it: the kinds of a pair are the two values or-ed
    public const int NoTest = 0, UseObb = 1, UseTri = 2, UseAbv = 4, UseNiBound = 8;
    public enum Spread { OnSuccess = 0, OnFailure = 1, Always = 2, Never = 3 }

    public sealed class Node
    {
        public string Name = "";
        public Xform Local = Xform.Identity;
        /// <summary>The child objects in the file's order; an empty slot is null.</summary>
        public Node[] Children = Array.Empty<Node>();
        public bool IsMesh;
        /// <summary>The NiSwitchNode's index, else -1.</summary>
        public int Switch = -1;

        /// <summary>The object has an NiCollisionData.</summary>
        public bool HasData;
        public int Mode = NoTest;
        public Spread Propagation = Spread.Always;
        /// <summary>The data's own volume in the object's space, or null.</summary>
        public CollisionShape Volume;

        /// <summary>Every data stream of the mesh can be read by the CPU (FUN_141b701f0, util.cpp:871-890).</summary>
        public bool Readable = true;
        public int VertexCount;
        /// <summary>The POSITION stream (x, y, z) and the triangles; kept only for a mesh whose test needs them.</summary>
        public float[] Positions = Array.Empty<float>();
        public int[] Triangles = Array.Empty<int>();
        /// <summary>Each submesh's part of the POSITION stream.</summary>
        public (int Start, int Count)[] Regions = Array.Empty<(int, int)>();
        MeshBoxTree tree;
        /// <summary>Made at the first test that asks for it; two threads at worst make the same one twice.</summary>
        internal MeshBoxTree Tree => tree ??= MeshBoxTree.Of(Positions, Triangles);

        public IEnumerable<Node> Below()
        {
            yield return this;
            foreach (var c in Children) if (c != null) foreach (var n in c.Below()) yield return n;
        }
    }

    /// <summary>An object of a tree at its place in the world (any space both sides of a test share).</summary>
    public readonly record struct Placed(Node Node, Xform World);

    /// <summary>One model of the worn cap: its attached self nodes, and whether it is a kfm model. <paramref name="Tree"/> is
    /// null for a nif without collision data; <paramref name="NamesCap"/> then says whether an attached node is called CP or
    /// CPA.</summary>
    public sealed record CapModel(NifCollision Tree, bool IsKfm, IReadOnlyList<Placed> Attached, bool NamesCap = false);

    public Node[] Roots { get; private init; } = Array.Empty<Node>();
    /// <summary>Volumes of a kind that is not tested (a half space). None of the hats and tails has one.</summary>
    public int UnreadVolumes { get; private set; }

    public static NifCollision Of(params Node[] roots) => new() { Roots = roots };

    public static bool HasData(NifFile nif)
    {
        foreach (var b in nif.Blocks) if (b.Type == "NiCollisionData") return true;
        return false;
    }

    /// <summary>The tree of a parsed nif, with or without collision data in it.</summary>
    public static NifCollision Read(NifFile nif)
    {
        int unread = 0;
        var roots = nif.Roots.Where(r => (uint)r < (uint)nif.Blocks.Count).Select(r => Object(r, 0)).Where(n => n != null).ToArray();
        return new NifCollision { Roots = roots, UnreadVolumes = unread };

        Node Object(int i, int depth)
        {
            if ((uint)i >= (uint)nif.Blocks.Count || depth > 256) return null;
            var b = nif.Blocks[i];
            if (!b.Has("Translation")) return null;
            var o = new Node { Name = nif.Name(i) ?? "", Local = XformOf(b), IsMesh = b.Has("Datastreams") };
            if (b.Has("Children")) o.Children = b.Ints("Children").Select(c => Object((int)c, depth + 1)).ToArray();
            if (b.Type is "NiSwitchNode" or "NiLODNode") o.Switch = (int)b.IntOr("Index", -1);
            long at = b.IntOr("Collision Object", -1);
            if (at >= 0 && at < nif.Blocks.Count && nif.Blocks[(int)at] is { Type: "NiCollisionData" } d)
            {
                o.HasData = true;
                long spread = d.Int("Propagation Mode"), mode = d.Int("Collision Mode");
                o.Propagation = (Spread)spread;
                // the files before 20.3.0.5 count the modes, later ones store the bits (NiCollisionData::LoadBinary)
                o.Mode = nif.Version < 0x14030005u
                    ? mode switch { 0 => UseObb, 1 => UseTri, 2 => UseAbv, 4 => UseNiBound, _ => NoTest }
                    : (int)mode;
                if (d.IntOr("Use ABV", 0) == 1 && (o.Volume = CollisionShape.Read(d.Struct("Bounding Volume"))) == null) unread++;
            }
            if (o.IsMesh) Mesh(o, i, b);
            return o;
        }

        void Mesh(Node o, int i, NifStruct b)
        {
            foreach (var r in b.Structs("Datastreams"))
            {
                long s = r.IntOr("Stream", -1);
                var parts = s >= 0 && s < nif.BlockTypes.Count ? nif.BlockTypes[(int)s].Split('\x01') : Array.Empty<string>();
                if (parts.Length < 3 || !int.TryParse(parts[2], out int access) || (access & 1) == 0) o.Readable = false;
            }
            if (b.Structs("Datastreams").Length == 0) o.Readable = false;
            // a mesh that is only a volume, or is never asked, needs no geometry
            if (o.HasData && (o.Mode & (UseObb | UseTri)) == 0) return;
            if (!ModelData.PositionReadable(nif, i)) return;
            var streams = ModelData.MeshStreams(nif, i);
            if (!streams.TryGetValue("POSITION", out var pos) || pos.n != 3) return;
            int submeshes = (int)b.IntOr("Num Submeshes", 1), count = pos.v.Length / 3;
            var regions = ModelData.SubmeshRegions(nif, i, "POSITION", submeshes, count);
            o.Positions = Array.ConvertAll(pos.v, v => (float)v);
            o.Regions = regions ?? new[] { (0, count) };
            o.VertexCount = o.Regions.Distinct().Sum(r => r.Count);   // NiMesh::GetVertexCount: a shared region once
            long primitive = b.IntOr("Primitive Type", 0);
            if (primitive > 1 || !streams.TryGetValue("INDEX", out var index)) return;
            o.Triangles = ModelData.SubmeshIndices(index.v, ModelData.SubmeshRegions(nif, i, "INDEX", submeshes, index.v.Length), regions, primitive == 1);
            int top = 0;
            foreach (int t in o.Triangles) top = t < 0 ? int.MaxValue : Math.Max(top, t);
            if (top >= count) o.Triangles = Array.Empty<int>();
        }
    }

    /// <summary>The outermost objects whose name starts with <paramref name="selfNode"/>: what the item model hangs on the body
    /// (CNifModel / CKfmModel::vfunc_12).</summary>
    public IEnumerable<Node> SelfNodes(string selfNode)
    {
        return Roots.SelectMany(Under);
        IEnumerable<Node> Under(Node n) => n.Name.StartsWith(selfNode, StringComparison.Ordinal)
            ? new[] { n } : n.Children.Where(c => c != null).SelectMany(Under);
    }

    /// <summary>
    /// Whether the client hides the tail <paramref name="pony"/> (its first attached node) under the cap. Without a node called
    /// CP or CPA in the cap nothing is hidden. When that node has collision data it is the only collider; otherwise every
    /// object with data in the attached nodes of every cap model is one, but for meshes the CPU cannot read.
    /// </summary>
    public static bool Touches(IReadOnlyList<CapModel> cap, Placed pony) => Touches(cap, pony, out _);

    /// <param name="unported">How many pairs asked for a test this port leaves out (a world bound, a half space): 0 for all
    /// hats and tails.</param>
    public static bool Touches(IReadOnlyList<CapModel> cap, Placed pony, out int unported)
    {
        unported = 0;
        var bodies = cap.Select(m => m.Attached.Select(a => new Body(a.Node, a.World)).ToArray()).ToArray();
        if (!CapNode(cap, bodies, out var capNode)) return false;
        var test = new Test();
        if (capNode is { HasData: true }) test.AddCollider(capNode);
        else foreach (var model in bodies) foreach (var b in model) Walk(b);
        if (test.Colliders.Count == 0) return false;
        test.AddCollidee(new Body(pony.Node, pony.World));
        bool hit = test.Run();
        unported = test.Unported;
        return hit;

        void Walk(Body b)
        {
            if (b.HasData && (!b.Node.IsMesh || b.Node.Readable)) test.AddCollider(b);
            foreach (var k in b.Kids) if (k != null) Walk(k);
        }
    }

    /// <summary>
    /// The cap's "CP" node, else its "CPA" node, of the first model that has one (FUN_1411673f0,
    /// unit_1411673f0_equipmodelpartscenehelpers.cpp:70-103): a nif model looks in its attached nodes; a kfm model looks in its
    /// scene first and answers with the scene's root when there is none. <paramref name="node"/> is null for one outside the
    /// attached nodes: it is not on the body, and only its being there counts.
    /// </summary>
    static bool CapNode(IReadOnlyList<CapModel> cap, Body[][] bodies, out Body node)
    {
        node = null;
        for (int m = 0; m < cap.Count; m++)
        {
            if (cap[m].Tree == null)
            {
                if (cap[m].IsKfm || cap[m].NamesCap) return true;
                continue;
            }
            foreach (var name in CapNames)
            {
                foreach (var b in bodies[m]) if ((node = b.Find(name)) != null) return true;
                if (cap[m].IsKfm) return true;
            }
        }
        return false;
    }

    static readonly string[] CapNames = { "CP", "CPA" };

    /// <summary>One object during a test.</summary>
    sealed class Body
    {
        public readonly Node Node;
        public readonly Body[] Kids;
        public readonly Xform World;
        public bool HasData;
        public int Mode;
        public Spread Propagation;
        public CollisionShape Volume;      // model space
        CollisionShape worldVolume;
        Vec3[] points;
        MeshBoxTree.Placed boxes;

        public Body(Node n, Xform world)
        {
            Node = n; World = world;
            HasData = n.HasData; Mode = n.Mode; Propagation = n.Propagation; Volume = n.Volume;
            Kids = Array.ConvertAll(n.Children, c => c == null ? null : new Body(c, world.Compose(c.Local)));
        }

        public CollisionShape WorldVolume => worldVolume ??= Volume.In(World);

        /// <summary>Null for a mesh without triangles.</summary>
        public MeshBoxTree.Placed Boxes => boxes ??= Node.Tree is { } t ? new MeshBoxTree.Placed(t, World) : null;

        /// <summary>The raw vertices through the mesh's world transform; the skin plays no part (NiCollisionData's
        /// TransformPoints).</summary>
        public Vec3[] Points
        {
            get
            {
                if (points != null) return points;
                var p = Node.Positions;
                points = new Vec3[p.Length / 3];
                for (int i = 0; i < points.Length; i++) points[i] = World.Apply(new Vec3(p[i * 3], p[i * 3 + 1], p[i * 3 + 2]));
                return points;
            }
        }

        public Body Find(string name)
        {
            if (Node.Name == name) return this;
            foreach (var k in Kids) if (k?.Find(name) is { } f) return f;
            return null;
        }
    }

    sealed class Test
    {
        const bool Stop = true, Go = false;     // the engine's TERMINATE and CONTINUE

        public readonly List<Body> Colliders = new();
        readonly List<Body> collidees = new();
        public int Unported;

        public void AddCollider(Body b) { Create(b); Colliders.Add(b); }
        public void AddCollidee(Body b) { Create(b); collidees.Add(b); }

        /// <summary>CreateCollisionData (NiCollisionTraversals.cpp:1855-1887): every mesh below without data gets the box
        /// tree and no propagation. Nodes get nothing.</summary>
        static void Create(Body b)
        {
            if (b.Node.IsMesh)
            {
                if (b.HasData) return;
                b.HasData = true; b.Mode = UseObb; b.Propagation = Spread.Never; b.Volume = null;
                return;
            }
            foreach (var k in b.Kids) if (k != null) Create(k);
        }

        /// <summary>NiCollisionGroup::TestCollisions: each collider against the later colliders as well, so a cap whose own
        /// parts touch each other hides every tail.</summary>
        public bool Run()
        {
            for (int i = 0; i < Colliders.Count; i++)
            {
                if (Mute(Colliders[i])) continue;
                for (int j = i + 1; j < Colliders.Count; j++) if (!Mute(Colliders[j]) && Pair(Colliders[i], Colliders[j])) return true;
                foreach (var c in collidees) if (!Mute(c) && Pair(Colliders[i], c)) return true;
            }
            return false;
        }

        static bool Mute(Body b) => b.HasData && b.Mode == NoTest && b.Propagation != Spread.Always;

        bool Pair(Body a, Body b) { bool hit = false; Collide(a, false, b, ref hit); return hit; }

        /// <summary>TestCollisions of two records (:455-503). <paramref name="hit"/> is one value through the whole walk: the
        /// last pair that was asked decides, not any. <paramref name="held"/>: the first object is not opened further.</summary>
        bool Collide(Body a, bool held, Body b, ref bool hit)
        {
            if (!a.HasData || !b.HasData)
            {
                if (!a.HasData && !a.Node.IsMesh)
                {
                    foreach (var k in Shown(a)) if (k != null && Collide(k, false, b, ref hit) == Stop) return Stop;
                }
                else if (!b.HasData && !b.Node.IsMesh)
                {
                    foreach (var k in Shown(b)) if (k != null && Collide(a, held, k, ref hit) == Stop) return Stop;
                }
                return Go;
            }
            hit = false;
            if (a.Mode == NoTest || b.Mode == NoTest) hit = true;       // the engine's: an untested pair opens as if it had hit
            else if (Ask(a, b, ref hit) == Stop) return Stop;
            return Propagate(a, held, b, ref hit);
        }

        /// <summary>A switch node hands out its children up to the active one.</summary>
        static ArraySegment<Body> Shown(Body b) => b.Node.Switch >= 0 && b.Node.Switch + 1 < b.Kids.Length
            ? new ArraySegment<Body>(b.Kids, 0, b.Node.Switch + 1) : new ArraySegment<Body>(b.Kids);

        /// <summary>TestPropagateCollisions (:811-957).</summary>
        bool Propagate(Body a, bool held, Body b, ref bool hit)
        {
            if (held)
            {
                if (Opens(b, hit)) foreach (var k in b.Kids) if (k != null && Collide(a, true, k, ref hit) == Stop) return Stop;
                return Go;
            }
            if (a.HasData && (a.Propagation == Spread.OnSuccess && hit || a.Propagation == Spread.OnFailure && !hit))
            {
                foreach (var k in a.Kids) if (k != null && Collide(k, false, b, ref hit) == Stop) return Stop;
                return Go;
            }
            if (Propagate(a, true, b, ref hit) == Stop) return Stop;
            if (Opens(a, hit)) foreach (var k in a.Kids) if (k != null && Collide(k, false, b, ref hit) == Stop) return Stop;
            return Go;
        }

        static bool Opens(Body b, bool hit) => !b.HasData || (b.Mode == NoTest ? b.Propagation == Spread.Always : b.Propagation switch
        {
            Spread.Always => true, Spread.OnSuccess => hit, Spread.OnFailure => !hit, _ => false,
        });

        /// <summary>TestHandleCollisions (:1171-1240) behind BoundsTestCheck.</summary>
        bool Ask(Body a, Body b, ref bool hit)
        {
            if (!BoundsTouch(a, b)) return Go;
            switch (a.Mode | b.Mode)
            {
                case UseObb: case UseObb | UseTri:
                    hit = a.Boxes is { } x && b.Boxes is { } y && x.Touches(y);
                    return Stop;                                       // also without a hit
                case UseTri:
                    hit = TrianglesTouch(a, b);
                    break;
                case UseObb | UseAbv: case UseTri | UseAbv:
                {
                    var (mesh, bv) = (a.Mode & (UseObb | UseTri)) != 0 ? (a, b) : (b, a);
                    hit = bv.Volume != null && MeshTouches(mesh, bv.WorldVolume);
                    break;
                }
                case UseAbv:
                    hit = VolumesTouch(a, b);
                    break;
                default:
                    Unported++;
                    break;
            }
            return hit ? a.Propagation > Spread.OnFailure && b.Propagation > Spread.OnFailure : Go;     // TestCollisionProcessing
        }

        bool VolumesTouch(Body a, Body b)
        {
            if (a.Volume != null && b.Volume != null) return CollisionShape.Touch(a.WorldVolume, b.WorldVolume);
            Unported++;                                                // the world bound stands in for a missing volume
            return false;
        }

        /// <summary>BoundsTestCheck (:270-450): a pair that asks for triangles is looked at only when the volumes of the two
        /// touch, if both have one. A mesh of more than 25 vertices gets a box for it. A miss here goes on with the walk,
        /// unlike a miss of the triangles.</summary>
        bool BoundsTouch(Body a, Body b)
        {
            if ((a.Mode | b.Mode) == UseAbv) return true;
            return !Has(a) || !Has(b) || CollisionShape.Touch(a.WorldVolume, b.WorldVolume);

            static bool Has(Body o)
            {
                if (o.Volume != null) return true;
                if ((o.Mode & (UseObb | UseTri)) == 0 || !o.Node.IsMesh || o.Node.VertexCount <= 25) return false;
                o.Volume = MeshBox.Of(o.Node.Positions, o.Node.Regions);
                return true;
            }
        }

        static bool MeshTouches(Body mesh, CollisionShape volume)
        {
            var p = mesh.Points; var t = mesh.Node.Triangles;
            for (int i = 0; i + 2 < t.Length; i += 3)
                if (Solid(t, i) && volume.Touches(p[t[i]], p[t[i + 1]], p[t[i + 2]])) return true;
            return false;
        }

        /// <summary>A triangle that names a vertex twice is left out by the engine.</summary>
        static bool Solid(int[] t, int i) => t[i] != t[i + 1] && t[i] != t[i + 2] && t[i + 1] != t[i + 2];

        /// <summary>Test_TRIvsTRI: any triangle of one mesh against any of the other. The triangles whose axis-aligned boxes touch
        /// are found by a sweep along z.</summary>
        static bool TrianglesTouch(Body a, Body b)
        {
            Tri[] x = Tris(a), y = Tris(b);
            if (x.Length == 0 || y.Length == 0) return false;
            x = Near(x, y);
            if (x.Length == 0) return false;
            y = Near(y, x);
            if (y.Length == 0) return false;
            Array.Sort(x, ByLow); Array.Sort(y, ByLow);
            int from = 0;
            double tall = 0;
            foreach (var t in y) tall = Math.Max(tall, t.Hi.Z - t.Lo.Z);
            foreach (var t in x)
            {
                while (from < y.Length && y[from].Lo.Z < t.Lo.Z - tall) from++;
                for (int j = from; j < y.Length && y[j].Lo.Z <= t.Hi.Z; j++)
                    if (Boxes(t, y[j]) && CollisionShape.TrianglesTouch(t.P0, t.P1, t.P2, y[j].P0, y[j].P1, y[j].P2)) return true;
            }
            return false;
        }

        readonly record struct Tri(Vec3 P0, Vec3 P1, Vec3 P2, Vec3 Lo, Vec3 Hi);

        static readonly Comparison<Tri> ByLow = (s, t) => s.Lo.Z.CompareTo(t.Lo.Z);

        static Tri[] Tris(Body m)
        {
            var p = m.Points; var t = m.Node.Triangles;
            var o = new List<Tri>(t.Length / 3);
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                if (!Solid(t, i)) continue;
                Vec3 a = p[t[i]], b = p[t[i + 1]], c = p[t[i + 2]];
                o.Add(new Tri(a, b, c, Low(a, Low(b, c)), High(a, High(b, c))));
            }
            return o.ToArray();
        }

        static Tri[] Near(Tri[] of, Tri[] to)
        {
            Vec3 lo = to[0].Lo, hi = to[0].Hi;
            foreach (var t in to) { lo = Low(lo, t.Lo); hi = High(hi, t.Hi); }
            var all = new Tri(lo, lo, lo, lo, hi);
            return Array.FindAll(of, t => Boxes(t, all));
        }

        static bool Boxes(in Tri a, in Tri b) => a.Lo.X <= b.Hi.X && b.Lo.X <= a.Hi.X && a.Lo.Y <= b.Hi.Y && b.Lo.Y <= a.Hi.Y
            && a.Lo.Z <= b.Hi.Z && b.Lo.Z <= a.Hi.Z;
        static Vec3 Low(Vec3 a, Vec3 b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
        static Vec3 High(Vec3 a, Vec3 b) => new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));
    }

    /// <summary>An NiAVObject's own transform.</summary>
    static Xform XformOf(NifStruct b)
    {
        var t = b.Struct("Translation");
        var r = b.Struct("Rotation").Values.Select(v => (double)(float)v).ToArray();   // row-major for column vectors
        return new Xform(new Vec3(t.Float("x"), t.Float("y"), t.Float("z")), r, b.Float("Scale"));
    }
}
