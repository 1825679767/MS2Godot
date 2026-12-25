using System.Diagnostics;
using System.Runtime.CompilerServices;
using Godot;
using Ms2.Formats.Model;
using Ms2Godot.Net;
using N = System.Numerics;

namespace Ms2Godot;

/// <summary>
/// GameObject::vfunc_38 @0x14123d250 (gameobject.cpp:800-836) on an actor's drawn model: the client picks the object's scene
/// root along the direction from the point less the direction times the range (PerformPick, front faces only, every record,
/// app-culled nodes left out) and keeps the record nearest the point among those within the range of that start, else the
/// first; with no record (or no direction) the point itself.
/// <para>
/// The pick reads what PickService's SimpleSkin policy reads (NiPick.cpp:97-118, NiCollisionTraversals.cpp:2248-2393) over
/// the meshes drawn now: a rigid mesh with a CPU-readable POSITION stream by its front triangles at its drawn transform
/// (<see cref="ModelPick.Triangles"/>), a skinned mesh (none has such a stream) by its skin's bone bounds at the bones' drawn
/// pose, one record per mesh at the nearest sphere. A baked instance's bones come from its bake at the clock
/// (<see cref="BakedPlayer.BoneGlobal"/>), the pose its meshes are drawn at; a bone-hung rigid mesh is placed by its bone's
/// pose that way too, not through its attachment node (which follows the skeleton only when the skeleton is posed).
/// </para>
/// <para>
/// Left out, as the client draws or picks them: hidden nodes, glow and shadow-only twins (copies of a drawn mesh), effects
/// on the actor (their own scene roots in the client, not under the actor's). A mount is its own object: a rider's pick
/// reads the rider's nodes only (Ridee::AttachSeatNodes maps the seat nodes without moving them, ridee.cpp:640-665).
/// </para>
/// Each drawn mesh's pick data (its model mesh, the bone indices of its bone bounds on its skeleton) is made once per mesh
/// node and mesh, each skeleton's bone pose cache once per skeleton; a pick allocates nothing. The bones' world transforms
/// are made once a frame per skeleton (hits on one actor in a frame share them), a large mesh's triangles are read only in
/// the runs the ray meets (<see cref="ModelPick.ChunksOf"/>). The pick runs in Godot's frame (client (x, y, z) is (x, z, -y), the same
/// scale), so distances are the client's.
/// <para>
/// Cost (ours, not the client's): on a baked skeleton with no fade a bound whose box over the clip (its bone's
/// <see cref="AnimBake.PickBounds"/> grown by the bound's reach) the ray misses is not posed, and a mesh whose union of those
/// boxes the ray misses reads no bone (the same records: the boxes hold every pose of the clip). A bound whose box the ray
/// meets is posed only when the ray also passes the ball that holds it between the two rows drawn now (<see cref="BoundBall"/>,
/// from the bake's rows decoded once and kept across frames and actors), and a rigid mesh's triangles are read only when the
/// ray meets its own box. Each actor root's drawn meshes and skeletons are kept from pick to pick (<see cref="Plans"/>; made
/// again after a node under it is added, removed, hidden or shown, or a mesh set). A frame's picks share a time
/// budget (<see cref="FrameBudgetMs"/>): a record past it waits for a later frame's budget (<see cref="PickCarry{T}"/>), and
/// only one that waited <see cref="PickCarry{T}.MaxFrames"/> frames takes where the ray enters the actor's box from its last
/// full pick (<see cref="BoxPoint"/>): a point on the box's front face, ahead of the body by at most the clip's swing. Picks
/// in one frame on the same actor from the same point (within <see cref="ShareUnits"/>) and range along the same direction
/// (within <see cref="ShareDegrees"/>) share the first one's result.
/// </para>
/// </summary>
public static class ActorPick
{
    /// <summary>The model mesh of each mesh a bake made (AnimBake, RemoteBakes): the built mesh's own source registry
    /// (<see cref="ModelBuilder.SourceOf"/>) covers only the meshes it made itself.</summary>
    static readonly ConditionalWeakTable<Mesh, ModelMesh> bakedSources = new();

    /// <summary>Notes the model mesh <paramref name="mesh"/>, a baked copy, was made from.</summary>
    public static void Register(Mesh mesh, ModelMesh source)
    {
        if (mesh != null && source != null) bakedSources.AddOrUpdate(mesh, source);
    }

    /// <summary>The model mesh <paramref name="mesh"/> came from, by either registry.</summary>
    public static bool SourceOf(Mesh mesh, out ModelMesh m)
    {
        if (mesh is ArrayMesh am && ModelBuilder.SourceOf(am, out m)) return true;
        return bakedSources.TryGetValue(mesh, out m);
    }

    sealed class Part
    {
        public Mesh Mesh;
        public Skeleton3D Skel;
        public ModelMesh Source;      // null: a mesh the pick never reads
        public int[] Bones;           // skinned: each bone bound's bone on Skel, -1 for none
        public N.Vector3[] Centres;
        public float[] Radii;
        // the bake the cull's reach was made for: each bound's entry and its reach from the entry's origin (per unit of the
        // entry's scale: |inverse bind * centre| + the inverse bind's scale * radius)
        public AnimBake Bake;
        public int[] Entries;
        public float[] Reach;
        // per bound its centre under its entry (inverse bind * centre) and radius per unit of the entry's scale (the
        // inverse bind's scale * radius)
        public Vector3[] Under;
        public float[] UnderRadii;
        // skinned: the clip the part's box (the union of its bounds' boxes over that clip) was made for; rigid: the mesh's
        // own box (HasBox once made)
        public AnimBake.Clip BoxClip;
        public bool HasBox;
        public Vector3 BoxLo, BoxHi;
    }

    static readonly ConditionalWeakTable<MeshInstance3D, Part> parts = new();

    /// <summary>A skeleton's bone poses (skeleton space) drawn this frame, each made on its first read (hits on one actor in
    /// a frame share them).</summary>
    sealed class Poses
    {
        public double Now = double.NaN;
        public ulong Frame;
        public int Gen = 1;
        public int[] Stamp;
        public Transform3D[] Pose;
    }

    /// <summary>A bake's entries at its rows as the texture holds them (decoded once, kept across frames and shared by every
    /// actor drawn from the bake: a row's values never change): <see cref="Slots"/> rows at most, the oldest dropped.</summary>
    sealed class Rows
    {
        public const int Slots = 96;
        public readonly int Entries;
        public readonly int[] SlotOf;           // per row its slot, or -1
        public readonly int[] RowOf = new int[Slots];
        public readonly Transform3D[] Entry;    // per slot and entry
        public readonly float[] Scale;
        public readonly bool[] Read;
        int next;

        public Rows(AnimBake bake)
        {
            Entries = bake.Entries.Count;
            SlotOf = new int[Math.Max(1, bake.Rows)];
            Array.Fill(SlotOf, -1);
            Array.Fill(RowOf, -1);
            Entry = new Transform3D[Slots * Entries];
            Scale = new float[Slots * Entries];
            Read = new bool[Slots * Entries];
        }

        /// <summary>The row's slot, taken (from the oldest row other than <paramref name="keep"/>'s slot) if it has none.</summary>
        public int Of(int row, int keep)
        {
            if ((uint)row >= (uint)SlotOf.Length) return -1;
            int s = SlotOf[row];
            if (s >= 0) return s;
            s = next;
            if (s == keep) s = (s + 1) % Slots;
            next = (s + 1) % Slots;
            if (RowOf[s] >= 0) SlotOf[RowOf[s]] = -1;
            RowOf[s] = row;
            SlotOf[row] = s;
            Array.Clear(Read, s * Entries, Entries);
            return s;
        }

        /// <summary>The entry at the slot's row (and its scale), decoded on first use.</summary>
        public ref readonly Transform3D At(AnimBake bake, int slot, int e, out float scale)
        {
            int i = slot * Entries + e;
            if (!Read[i])
            {
                Entry[i] = bake.EntryFromTexture(RowOf[slot], e);
                Scale[i] = Entry[i].Basis.Column0.Length();
                Read[i] = true;
            }
            scale = Scale[i];
            return ref Entry[i];
        }
    }

    static readonly ConditionalWeakTable<AnimBake, Rows> rows = new();

    static readonly ConditionalWeakTable<Skeleton3D, Poses> poses = new();

    /// <summary>Pick data made (for the checks: it is made once per mesh node and mesh).</summary>
    public static long PartsMade;
    /// <summary>Meshes tested and records taken by the last <see cref="Trace"/> (for the checks).</summary>
    public static int LastMeshes, LastRecords;
    /// <summary>Bone poses made and bone bounds tested by the picks since the last <see cref="ResetCounts"/> (for the checks);
    /// of the bounds culled, RowCulled passed the clip's box but not the ball between the rows drawn now; RigidCulled counts
    /// rigid meshes whose own box the ray misses.</summary>
    public static long NodesVisited, Decodes, BoundsTested, BoundsCulled, RowCulled, RigidCulled, Boxed, Shared, Full;
    public static void ResetCounts() => NodesVisited = Decodes = BoundsTested = BoundsCulled = RowCulled = RigidCulled = Boxed = Shared = Full = 0;
    /// <summary>Off: every bound's bone is posed and tested (the checks compare the picks with the cull and without).</summary>
    public static bool Cull = true;

    /// <summary>
    /// vfunc_38 on <paramref name="root"/> in client space: the drawn model's pick record for <paramref name="pos"/> along
    /// <paramref name="dir"/> within <paramref name="range"/>, else <paramref name="pos"/> itself (no root, no direction, no
    /// record; a freed root or one not drawn: not inside the tree, or hidden there by itself or a parent).
    /// </summary>
    public static N.Vector3 Trace(Node3D root, N.Vector3 dir, N.Vector3 pos, float range)
    {
        LastMeshes = LastRecords = 0;
        LastBoxed = LastShared = false;
        if (!GodotObject.IsInstanceValid(root) || dir == N.Vector3.Zero || !root.IsInsideTree() || !root.IsVisibleInTree()) return pos;
        var p = ToGodot(pos);
        var d = ToGodot(dir);
        var ray = N.Vector3.Normalize(d);
        var start = p - d * range;
        ulong frame = Engine.GetProcessFrames();
        NewFrame(frame);
        if (Share && FindShared(root, p, range, ray, out var sharedHit)) return sharedHit;
        if (BoxOnly) return BoxPoint(root, start, ray, pos);
        long q0 = Stopwatch.GetTimestamp();
        Full++;
        var choice = new PickChoice(start, p, range);
        var ctx = new Walk { Start = start, Dir = ray, Now = AnimClock.Now, Frame = frame };
        var rootGlobal = root.GlobalTransform;
        boxInv = rootGlobal.AffineInverse();
        boxLo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        boxHi = -boxLo;
        if (Plans) RunPlan(PlanOf(root), ref ctx, ref choice);
        else Visit(root, ref ctx, ref choice);
        FlushGrow();
        if (boxLo.X <= boxHi.X)
        {
            if (!boxes.TryGetValue(root, out var box)) { box = new RootBox(); boxes.AddOrUpdate(root, box); }
            box.Lo = boxLo; box.Hi = boxHi;
        }
        LastRecords = choice.Count;
        var result = choice.Result(out var hit) ? FromGodot(hit) : pos;
        if (Share && sharedCount < shared.Length)
            shared[sharedCount++] = new SharedEntry { Root = root, Point = p, Range = range, Ray = ray, Result = result, Records = LastRecords };
        spent += Stopwatch.GetTimestamp() - q0;
        return result;
    }

    /// <summary>The full picks' time a frame (ms): past it, <see cref="OverBudget"/> (the checks that compare picks set it
    /// to infinity).</summary>
    public static double FrameBudgetMs = DefaultBudgetMs;
    public const double DefaultBudgetMs = 0.16;
    /// <summary>This frame's full picks took the budget: a record's pick waits (<see cref="PickCarry{T}"/>).</summary>
    public static bool OverBudget
    {
        get
        {
            NewFrame(Engine.GetProcessFrames());
            return spent >= FrameBudgetMs * Stopwatch.Frequency / 1000.0;
        }
    }
    /// <summary>On: a pick no other pick this frame shares takes <see cref="BoxPoint"/> (a record that waited its last frame
    /// while the budget is spent).</summary>
    public static bool BoxOnly;
    /// <summary>The last <see cref="Trace"/> took the box point / another pick's result.</summary>
    public static bool LastBoxed, LastShared;
    static ulong spentFrame = ulong.MaxValue;
    static long spent;

    /// <summary>How near two picks' points (units) and directions (degrees) are to share one result (the same range).</summary>
    public const float ShareUnits = 1f, ShareDegrees = 1f;
    /// <summary>Off: every pick is made (the checks that compare picks).</summary>
    public static bool Share = true;
    static readonly float shareCos = MathF.Cos(ShareDegrees * MathF.PI / 180f);

    /// <summary>A full pick this frame (Godot space but the client-space result).</summary>
    struct SharedEntry
    {
        public Node3D Root;
        public N.Vector3 Point, Ray, Result;
        public float Range;
        public int Records;
    }

    static readonly SharedEntry[] shared = new SharedEntry[64];
    static int sharedCount;

    static void NewFrame(ulong frame)
    {
        if (frame == spentFrame) return;
        spentFrame = frame;
        spent = 0;
        Array.Clear(shared, 0, sharedCount);
        sharedCount = 0;
    }

    /// <summary>A full pick this frame on <paramref name="root"/> from the same point and range along the same direction.</summary>
    static bool FindShared(Node3D root, N.Vector3 p, float range, N.Vector3 ray, out N.Vector3 result)
    {
        for (int i = 0; i < sharedCount; i++)
        {
            ref var e = ref shared[i];
            if (e.Root != root || e.Range != range || N.Vector3.DistanceSquared(e.Point, p) > ShareUnits * ShareUnits
                || N.Vector3.Dot(e.Ray, ray) < shareCos) continue;
            Shared++;
            LastShared = true;
            LastRecords = e.Records;
            result = e.Result;
            return true;
        }
        result = default;
        return false;
    }

    /// <summary>An actor's box (root space) over what its last full pick read: the parts' boxes over their clips, the
    /// rigid meshes' boxes, the bone bounds tested.</summary>
    sealed class RootBox
    {
        public Vector3 Lo, Hi;
    }

    static readonly ConditionalWeakTable<Node3D, RootBox> boxes = new();
    // the box the walk grows (one pick at a time, on the main thread) and the root's inverse it is in
    static Transform3D boxInv;
    static Vector3 boxLo, boxHi;

    /// <summary>Past the budget: where the ray enters the actor's box from its last full pick (a point in front of the body
    /// by at most the clip's swing, at the ray's height), else <paramref name="pos"/> (never fully picked, the ray starts
    /// inside the box or misses it).</summary>
    static N.Vector3 BoxPoint(Node3D root, N.Vector3 start, N.Vector3 ray, N.Vector3 pos)
    {
        Boxed++;
        LastBoxed = true;
        if (!boxes.TryGetValue(root, out var box)) return pos;
        var inv = root.GlobalTransform.AffineInverse();
        var o = inv * new Vector3(start.X, start.Y, start.Z);
        var dl = inv.Basis * new Vector3(ray.X, ray.Y, ray.Z);
        float t0 = 0f, t1 = float.MaxValue;
        for (int a = 0; a < 3; a++)
        {
            float oa = o[a], da = dl[a];
            if (MathF.Abs(da) < 1e-12f)
            {
                if (oa < box.Lo[a] || oa > box.Hi[a]) return pos;
                continue;
            }
            float ta = (box.Lo[a] - oa) / da, tb = (box.Hi[a] - oa) / da;
            if (ta > tb) (ta, tb) = (tb, ta);
            if (ta > t0) t0 = ta;
            if (tb < t1) t1 = tb;
            if (t0 > t1) return pos;
        }
        if (t0 <= 0f) return pos;
        LastRecords = 1;
        return FromGodot(start + ray * t0);
    }

    /// <summary>Grows the walk's box by the box <paramref name="lo"/>..<paramref name="hi"/> at <paramref name="t"/>.</summary>
    static void Grow(in Transform3D t, Vector3 lo, Vector3 hi)
    {
        var m = boxInv * t;
        for (int k = 0; k < 8; k++)
        {
            var c = m * new Vector3((k & 1) != 0 ? hi.X : lo.X, (k & 2) != 0 ? hi.Y : lo.Y, (k & 4) != 0 ? hi.Z : lo.Z);
            boxLo = boxLo.Min(c);
            boxHi = boxHi.Max(c);
        }
    }

    // a skeleton's parts' boxes (its space), grown into the walk's box once per skeleton (FlushGrow)
    static Skeleton3D growSkel;
    static Transform3D growAt;
    static Vector3 growLo, growHi;

    /// <summary>Takes the box <paramref name="lo"/>..<paramref name="hi"/> in skeleton <paramref name="sk"/>'s space (at
    /// <paramref name="t"/>) into the skeleton's pending box.</summary>
    static void GrowSkel(Skeleton3D sk, in Transform3D t, Vector3 lo, Vector3 hi)
    {
        if (ReferenceEquals(growSkel, sk) && growAt == t) { growLo = growLo.Min(lo); growHi = growHi.Max(hi); return; }
        FlushGrow();
        growSkel = sk; growAt = t; growLo = lo; growHi = hi;
    }

    /// <summary>Grows the walk's box by the pending skeleton box.</summary>
    static void FlushGrow()
    {
        if (growSkel == null) return;
        Grow(growAt, growLo, growHi);
        growSkel = null;
    }

    /// <summary>A rigid part's own box from its mesh's positions (made once per part).</summary>
    static void MeshBox(Part p, ModelMesh m)
    {
        var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var hi = -lo;
        var v = m.Positions;
        for (int i = 0; i + 2 < v.Length; i += 3)
        {
            var c = new Vector3(v[i], v[i + 1], v[i + 2]);
            lo = lo.Min(c);
            hi = hi.Max(c);
        }
        p.BoxLo = lo; p.BoxHi = hi; p.HasBox = true;
    }

    struct Walk
    {
        public N.Vector3 Start, Dir;
        public double Now;
        public ulong Frame;
        public Skeleton3D Skel;
        public Poses Poses;
        public BakedPlayer Baked;
        public Transform3D SkelGlobal;
        // a baked skeleton's clip with no fade (else null: nothing is culled), the ray in the skeleton's space
        public AnimBake.Clip Clip;
        public Vector3 SkelStart, SkelDir, SkelInvDir;
        // with Clip: the rows drawn now and the fraction between them (BakedPlayer.FramesAt)
        public int RowA, RowB;
        public float RowF;
        // with Clip: the bake's decoded rows
        public Rows Rows;
        public bool InBone;           // under a bone attachment: Bone is its bone, Local the chain below it
        public int Bone;
        public Transform3D Local;
    }

    static void Visit(Node n, ref Walk w, ref PickChoice into)
    {
        int count = n.GetChildCount();
        for (int i = 0; i < count; i++)
        {
            NodesVisited++;
            if (n.GetChild(i) is not Node3D c || !c.Visible || IsEffect(c)) continue;
            var saved = w;
            if (c is Skeleton3D sk) Enter(ref w, sk, sk.GetBoneCount());
            else if (c is BoneAttachment3D att && w.Skel != null && ReferenceEquals(att.GetParent(), w.Skel))
            {
                int b = att.BoneIdx;
                if (b >= 0) { w.InBone = true; w.Bone = b; w.Local = Transform3D.Identity; }
            }
            else if (w.InBone) w.Local *= c.Transform;
            if (c is MeshInstance3D mi && Drawn(mi)) Test(mi, mi.Mesh, ref w, ref into);
            if (c.GetChildCount() > 0) Visit(c, ref w, ref into);
            w = saved;
        }
    }

    /// <summary>A mesh node the pick reads: not a shadow-only twin, nor a glow, outline or shimmer pass twin (the layers
    /// NpcLayer.CollectMeshes leaves out too).</summary>
    static bool Drawn(MeshInstance3D mi) =>
        mi.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly
        && (mi.Layers & (GlowPass.Bit | OutlinePass.Bit | Field.ShimmerLayer)) == 0;

    /// <summary>Off: every pick walks the root's nodes (the checks compare the picks with the plan and without).</summary>
    public static bool Plans = true;
    /// <summary>Plans made (a root's first pick, and its first pick after a change under it).</summary>
    public static long PlansMade;
    /// <summary>Counts meshes set on existing nodes under actors (AnimBake.Apply swaps a node's mesh for its baked copy,
    /// RemoteBakes swaps another player's meshes for the bake's and back): a plan made before the last such set reads its
    /// nodes' meshes again.</summary>
    public static int MeshesSet;
    /// <summary>Counts bone attachments under actors pointed at another bone (EquipApplier.WeaponRig moves a drawn or
    /// sheathed weapon's attachment; no signal tells it): a plan made before the last such change is made again.</summary>
    public static int AttachmentsChanged;

    /// <summary>
    /// What a pick on a root reads, kept from pick to pick (only the poses and transforms change): the mesh nodes
    /// <see cref="Visit"/> would test, in its order, each with its skeleton, its bone attachment's bone and the nodes below the
    /// attachment, and the skeletons. A node added under or removed from a node of the plan (effects aside, which the pick
    /// leaves out), a change of a node's visibility or of a skeleton's bones marks it stale, and the next pick makes it again;
    /// the nodes' meshes are kept too and read again after any mesh swap (<see cref="MeshesSet"/>), an attachment moved to
    /// another bone makes it again (<see cref="AttachmentsChanged"/>); the transforms are read at each pick.
    /// </summary>
    sealed class Plan
    {
        public bool Stale = true;
        public int MeshesAt;           // MeshesSet when the meshes were read
        public int AttachmentsAt;      // AttachmentsChanged when the plan was made
        public Item[] Items = new Item[8];
        public int Count;
        public Skel[] Skels = new Skel[2];
        public int SkelCount;
        public Node3D[] Chain = new Node3D[8];
        public int ChainCount;
        public readonly Callable OnChild, OnVisibility;

        public Plan()
        {
            OnChild = Callable.From<Node>(n => { if (n is Node3D c && !IsEffect(c)) Stale = true; });
            OnVisibility = Callable.From(() => Stale = true);
        }
    }

    struct Item
    {
        public MeshInstance3D Mesh;
        public Mesh Drawn;            // its mesh when the plan read it
        public Part Part;             // its part, read at its first pick
        public int Skel;              // index in the plan's skeletons, -1 for none
        public int Bone;              // under a bone attachment: its bone, else -1
        public int ChainStart, ChainLength;   // the nodes from below the attachment down to the mesh node
    }

    struct Skel
    {
        public Skeleton3D Node;
        public int Bones;
    }

    static readonly ConditionalWeakTable<Node3D, Plan> plans = new();
    static Walk[] skelWalks = new Walk[4];

    static Plan PlanOf(Node3D root)
    {
        if (!plans.TryGetValue(root, out var plan)) { plan = new Plan(); plans.AddOrUpdate(root, plan); }
        if (plan.AttachmentsAt != AttachmentsChanged) plan.Stale = true;
        if (!plan.Stale)
        {
            if (plan.MeshesAt != MeshesSet)
            {
                plan.MeshesAt = MeshesSet;
                for (int i = 0; i < plan.Count; i++)
                {
                    plan.Items[i].Drawn = plan.Items[i].Mesh.Mesh;
                    plan.Items[i].Part = null;
                }
            }
            return plan;
        }
        plan.Stale = false;
        PlansMade++;
        Array.Clear(plan.Items, 0, plan.Count);
        Array.Clear(plan.Skels, 0, plan.SkelCount);
        Array.Clear(plan.Chain, 0, plan.ChainCount);
        plan.Count = plan.SkelCount = plan.ChainCount = 0;
        Watch(plan, root);
        plan.MeshesAt = MeshesSet;
        plan.AttachmentsAt = AttachmentsChanged;
        Build(plan, root, -1, null, -1, 0);
        Array.Clear(path);
        return plan;
    }

    /// <summary>Marks the plan stale on a node added under or removed from <paramref name="n"/>, a change of its visibility,
    /// or (a skeleton) a change of its bones.</summary>
    static void Watch(Plan plan, Node3D n)
    {
        if (!n.IsConnected(Node.SignalName.ChildEnteredTree, plan.OnChild)) n.Connect(Node.SignalName.ChildEnteredTree, plan.OnChild);
        if (!n.IsConnected(Node.SignalName.ChildExitingTree, plan.OnChild)) n.Connect(Node.SignalName.ChildExitingTree, plan.OnChild);
        if (!n.IsConnected(Node3D.SignalName.VisibilityChanged, plan.OnVisibility)) n.Connect(Node3D.SignalName.VisibilityChanged, plan.OnVisibility);
        if (n is Skeleton3D && !n.IsConnected(Skeleton3D.SignalName.BoneListChanged, plan.OnVisibility))
            n.Connect(Skeleton3D.SignalName.BoneListChanged, plan.OnVisibility);
    }

    // the nodes below the bone attachment on the branch being built
    static Node3D[] path = new Node3D[8];

    /// <summary><see cref="Visit"/>'s walk, noting the meshes instead of testing them.</summary>
    static void Build(Plan plan, Node n, int skel, Skeleton3D skelNode, int bone, int pathLength)
    {
        int count = n.GetChildCount();
        for (int i = 0; i < count; i++)
        {
            NodesVisited++;
            if (n.GetChild(i) is not Node3D c || IsEffect(c)) continue;
            Watch(plan, c);
            if (!c.Visible) continue;
            int s = skel, b = bone, pl = pathLength;
            var sn = skelNode;
            if (c is Skeleton3D sk)
            {
                if (plan.SkelCount == plan.Skels.Length) Array.Resize(ref plan.Skels, plan.SkelCount * 2);
                plan.Skels[plan.SkelCount] = new Skel { Node = sk, Bones = sk.GetBoneCount() };
                s = plan.SkelCount++;
                sn = sk;
                b = -1;
                pl = 0;
            }
            else if (c is BoneAttachment3D att && sn != null && ReferenceEquals(att.GetParent(), sn))
            {
                int ab = att.BoneIdx;
                if (ab >= 0) { b = ab; pl = 0; }
            }
            else if (b >= 0)
            {
                if (pl == path.Length) Array.Resize(ref path, pl * 2);
                path[pl++] = c;
            }
            if (c is MeshInstance3D mi && Drawn(mi))
            {
                if (plan.Count == plan.Items.Length) Array.Resize(ref plan.Items, plan.Count * 2);
                int len = b >= 0 ? pl : 0;
                while (plan.ChainCount + len > plan.Chain.Length) Array.Resize(ref plan.Chain, plan.Chain.Length * 2);
                Array.Copy(path, 0, plan.Chain, plan.ChainCount, len);
                plan.Items[plan.Count++] = new Item { Mesh = mi, Drawn = mi.Mesh, Skel = s, Bone = b, ChainStart = plan.ChainCount, ChainLength = len };
                plan.ChainCount += len;
            }
            if (c.GetChildCount() > 0) Build(plan, c, s, sn, b, pl);
        }
    }

    /// <summary>The plan's picks: each skeleton's pose and ray once, then each mesh as <see cref="Visit"/> tests it.</summary>
    static void RunPlan(Plan plan, ref Walk w, ref PickChoice into)
    {
        if (skelWalks.Length < plan.SkelCount) skelWalks = new Walk[Math.Max(plan.SkelCount, skelWalks.Length * 2)];
        for (int k = 0; k < plan.SkelCount; k++)
        {
            ref var sw = ref skelWalks[k];
            sw = w;
            Enter(ref sw, plan.Skels[k].Node, plan.Skels[k].Bones);
        }
        for (int i = 0; i < plan.Count; i++)
        {
            ref var it = ref plan.Items[i];
            if (it.Skel < 0)
            {
                if (it.Drawn != null) Test(it.Mesh, it.Part ??= PartOf(it.Mesh, it.Drawn, w.Skel), ref w, ref into);
                continue;
            }
            ref var sw = ref skelWalks[it.Skel];
            sw.InBone = it.Bone >= 0;
            sw.Bone = it.Bone;
            sw.Local = Transform3D.Identity;
            if (sw.InBone)
                for (int k = 0; k < it.ChainLength; k++) sw.Local *= plan.Chain[it.ChainStart + k].Transform;
            if (it.Drawn != null) Test(it.Mesh, it.Part ??= PartOf(it.Mesh, it.Drawn, sw.Skel), ref sw, ref into);
        }
        for (int k = 0; k < plan.SkelCount; k++) skelWalks[k] = default;
    }

    /// <summary>The walk enters skeleton <paramref name="sk"/> (<paramref name="bones"/> bones): its transform, its bake
    /// and the ray in its space.</summary>
    static void Enter(ref Walk w, Skeleton3D sk, int bones)
    {
        w.Skel = sk;
        w.Baked = BakedPlayer.Of(sk);
        w.SkelGlobal = sk.GlobalTransform;
        w.Poses = PosesOf(sk, bones, w.Now, w.Frame);
        w.InBone = false;
        w.Clip = null;
        // a bake with bones of the nif's own controllers draws rows of two clips at once: each bone is posed on its own (BoneGlobal)
        if (Cull && w.Baked != null && w.Baked.Current != null && !w.Baked.Live && w.Baked.Bake.FreeBone == null && !w.Baked.Fading(w.Now))
        {
            var inv = w.SkelGlobal.AffineInverse();
            w.SkelStart = inv * new Vector3(w.Start.X, w.Start.Y, w.Start.Z);
            var d = inv.Basis * new Vector3(w.Dir.X, w.Dir.Y, w.Dir.Z);
            w.SkelDir = d;
            w.SkelInvDir = new Vector3(1f / d.X, 1f / d.Y, 1f / d.Z);
            w.Clip = w.Baked.Current;
            (w.RowA, w.RowB, w.RowF) = w.Baked.FramesAt(w.Now);
            w.Rows = rows.GetValue(w.Baked.Bake, static b => new Rows(b));
        }
    }

    static bool IsEffect(Node3D c) =>
        c is EffectInstance or EffectObjectNode or EffectDummyNode3D or ChaosLightEffect or TextureOverrideEffect;

    static void Test(MeshInstance3D mi, Mesh mesh, ref Walk w, ref PickChoice into)
    {
        if (mesh == null) return;
        Test(mi, PartOf(mi, mesh, w.Skel), ref w, ref into);
    }

    static void Test(MeshInstance3D mi, Part part, ref Walk w, ref PickChoice into)
    {
        var m = part.Source;
        if (m == null) return;
        LastMeshes++;
        if (part.Bones != null)
        {
            if (w.Skel == null) return;
            // FindIntersectionsSkinnedMeshBounds: each bone bound at its bone's world transform; one record, the nearest.
            // On a baked skeleton a bound whose box over the clip the ray misses cannot be hit now: its bone is not posed.
            float[] reach = null;
            // the actor's box (the budget's box point) takes the part's box over the current clip, faded into or not
            var clip = w.Baked is { Live: false } ? w.Baked.Current : null;   // a live one has no rows to bound: its bones are posed in the engine
            if (clip != null)
            {
                var r = CullData(part, w.Baked.Bake);
                if (!ReferenceEquals(part.BoxClip, clip)) PartBox(part, w.Baked.Bake.PickBounds(clip), clip);
                if (part.BoxLo.X > -float.MaxValue && part.BoxLo.X <= part.BoxHi.X) GrowSkel(w.Skel, w.SkelGlobal, part.BoxLo, part.BoxHi);
                if (w.Clip != null)
                {
                    reach = r;
                    if (!RayBox(w.SkelStart, w.SkelInvDir, part.BoxLo, part.BoxHi)) { BoundsCulled += part.Bones.Length; return; }
                }
            }
            bool bounded = reach != null && part.BoxLo.X > -float.MaxValue;
            float best = float.MaxValue;
            var bones = part.Bones;
            if (reach != null)
            {
                // this part's two rows (another actor's pick may have taken their slots since the last part)
                var rc = w.Rows;
                int sa = rc.Of(w.RowA, -1), sb = rc.Of(w.RowB, sa);
                if (sa >= 0 && sb >= 0)
                {
                    var cb = w.Clip.PickBound;
                    var entries = part.Entries;
                    var under = part.Under;
                    var underRadii = part.UnderRadii;
                    var bake = w.Baked.Bake;
                    Vector3 o = w.SkelStart, oi = w.SkelInvDir;
                    for (int k = 0; k < bones.Length; k++)
                    {
                        int b = bones[k], e = entries[k];
                        if (b < 0) continue;
                        if (e >= 0)
                        {
                            int at = e * AnimBake.PickBoundStride;
                            float g = cb[at + 6] * reach[k];
                            if (!RayBox(o, oi, new Vector3(cb[at] - g, cb[at + 1] - g, cb[at + 2] - g),
                                    new Vector3(cb[at + 3] + g, cb[at + 4] + g, cb[at + 5] + g))) { BoundsCulled++; continue; }
                            // where the bound can be between the two rows drawn now: its bone is posed only when the ray meets that
                            if (!RayBall(o, w.SkelDir, BoundBall(rc, bake, sa, sb, e, under[k], underRadii[k], out float br), br))
                            { BoundsCulled++; RowCulled++; continue; }
                        }
                        TestBound(part, k, b, bounded, ref w, ref best);
                    }
                    if (best < float.MaxValue) into.Add(w.Start + w.Dir * best, best);
                    return;
                }
            }
            for (int k = 0; k < bones.Length; k++)
                if (bones[k] >= 0) TestBound(part, k, bones[k], bounded, ref w, ref best);
            if (best < float.MaxValue) into.Add(w.Start + w.Dir * best, best);
            return;
        }
        if (!m.PositionReadable) return;
        Transform3D world;
        if (BakedPlayer.Owners.TryGetValue(mi, out _))
            // a baked rigid mesh is drawn at its bone's baked pose times its local (AnimBake.Palette's entry), its node at identity
            world = (m.ParentBone >= 0 ? BoneWorld(ref w, m.ParentBone) : w.SkelGlobal) * ModelBuilder.ToGodot(m.Local);
        else if (w.InBone) world = BoneWorld(ref w, w.Bone) * w.Local;
        else world = mi.GlobalTransform;
        if (!part.HasBox) MeshBox(part, m);
        if (part.BoxLo.X > part.BoxHi.X) return;
        Grow(world, part.BoxLo, part.BoxHi);
        // the ray in the mesh's space must meet the mesh's own box (grown by a hair) before its triangles are read
        var inv = world.AffineInverse();
        var ld = inv.Basis * new Vector3(w.Dir.X, w.Dir.Y, w.Dir.Z);
        var pad = (part.BoxHi - part.BoxLo) * 1e-3f + new Vector3(1e-3f, 1e-3f, 1e-3f);
        if (!RayBox(inv * new Vector3(w.Start.X, w.Start.Y, w.Start.Z), new Vector3(1f / ld.X, 1f / ld.Y, 1f / ld.Z),
                part.BoxLo - pad, part.BoxHi + pad))
        {
            RigidCulled++;
            return;
        }
        ModelPick.Triangles(m, ToMatrix(world), world.Basis.Scale.X, w.Start, w.Dir, ref into);
    }

    /// <summary>
    /// Where a bound (a ball of radius <paramref name="radius"/> per unit of the entry's scale about point <paramref name="u"/>
    /// under entry <paramref name="e"/>) can be at any fraction between the two rows drawn now: within <paramref name="reach"/>
    /// of the returned point, in the skeleton's space. The blend (AnimBake.Blend) moves a point under the entry on a screw (a
    /// helix about one axis, under half a turn: off its chord by at most half the chord) with the scale linear: about the
    /// middle of the two rows' points, the chord, three times the scale's change times |u| (the scale's share of the chord
    /// and of the middle, and its move off the screw), the larger scale times the radius, and the decoding's rounding.
    /// </summary>
    static Vector3 BoundBall(Rows rc, AnimBake bake, int slotA, int slotB, int e, Vector3 u, float radius, out float reach)
    {
        var pa = rc.At(bake, slotA, e, out float sa) * u;
        float sb = sa;
        var pb = slotB == slotA ? pa : rc.At(bake, slotB, e, out sb) * u;
        var mid = (pa + pb) * 0.5f;
        float ds = Math.Abs(sb - sa);
        reach = pa.DistanceTo(pb) + (ds > 0f ? 3f * ds * u.Length() : 0f) + Math.Max(sa, sb) * radius + 1e-2f + 1e-4f * mid.Length();
        return mid;
    }

    /// <summary>Bound <paramref name="k"/> of a skinned part at its bone's pose drawn now: the nearest hit so far in
    /// <paramref name="best"/>; an unbounded part's box grows by the sphere.</summary>
    static void TestBound(Part part, int k, int b, bool bounded, ref Walk w, ref float best)
    {
        BoundsTested++;
        var bone = BoneWorld(ref w, b);
        var c = bone * new Vector3(part.Centres[k].X, part.Centres[k].Y, part.Centres[k].Z);
        float rad = bone.Basis.Scale.X * part.Radii[k];
        // a bounded part's box over the clip holds its spheres (grown above)
        if (!bounded)
        {
            var cr = boxInv * c;
            boxLo = boxLo.Min(cr - new Vector3(rad, rad, rad));
            boxHi = boxHi.Max(cr + new Vector3(rad, rad, rad));
        }
        if (ModelPick.Sphere(w.Start, w.Dir, new N.Vector3(c.X, c.Y, c.Z), rad, out float t) && t < best) best = t;
    }

    /// <summary>The bone's world transform drawn now: the skeleton's times the bone's pose, the bake's at the clock for a
    /// baked instance (before its first clip, the skeleton's), else the skeleton's. The pose is made once a frame (the
    /// skeleton's transform is read per pick, so an actor moved within the frame is picked where it stands).</summary>
    static Transform3D BoneWorld(ref Walk w, int bone)
    {
        var p = w.Poses;
        if ((uint)bone >= (uint)p.Stamp.Length) return w.SkelGlobal;
        if (p.Stamp[bone] != p.Gen)
        {
            Decodes++;
            // with no fade the rows drawn now were read once for the skeleton (BoneGlobal's value, its fade test and frame
            // pair not made per bone)
            p.Pose[bone] = w.Clip != null && bone < w.Baked.Bake.BoneEntry.Length ? w.Baked.Bake.BoneAt(bone, w.RowA, w.RowB, w.RowF)
                : w.Baked != null && w.Baked.CanPoseBone(bone) ? w.Baked.BoneGlobal(bone, w.Now) : w.Skel.GetBoneGlobalPose(bone);
            p.Stamp[bone] = p.Gen;
        }
        return w.SkelGlobal * p.Pose[bone];
    }

    /// <summary>The skeleton's pose cache for this frame and clock (a new frame or clock empties it).</summary>
    static Poses PosesOf(Skeleton3D sk, int n, double now, ulong frame)
    {
        if (!poses.TryGetValue(sk, out var p) || p.Stamp.Length != n)
        {
            p = new Poses { Stamp = new int[n], Pose = new Transform3D[n] };
            PartsMade++;
            poses.AddOrUpdate(sk, p);
        }
        if (p.Now != now || p.Frame != frame) { p.Now = now; p.Frame = frame; p.Gen++; }
        return p;
    }

    static Part PartOf(MeshInstance3D mi, Mesh mesh, Skeleton3D skel)
    {
        if (parts.TryGetValue(mi, out var p) && ReferenceEquals(p.Mesh, mesh) && ReferenceEquals(p.Skel, skel)) return p;
        p = new Part { Mesh = mesh, Skel = skel };
        PartsMade++;
        if (SourceOf(mesh, out var m) && (m.Skinned ? m.BoneBounds is { Count: > 0 } : m.PositionReadable))
        {
            p.Source = m;
            if (m.Skinned)
            {
                if (skel == null) p.Source = null;
                else
                {
                    var bb = m.BoneBounds;
                    p.Bones = new int[bb.Count];
                    p.Centres = new N.Vector3[bb.Count];
                    p.Radii = new float[bb.Count];
                    // a model's own mesh is on its own skeleton (the model's bones, in order); a worn item's skin binds the
                    // wearer's bones of the same names (FUN_141421f30, itemugcmesh.cpp:271-290)
                    bool own = mi.HasMeta(ModelBuilder.MeshIndexMeta);
                    int nb = skel.GetBoneCount();
                    for (int k = 0; k < bb.Count; k++)
                    {
                        int b = own ? bb[k].Bone : ModelBuilder.FindBone(skel, m.BoneBoundNames[k]);
                        // a zero radius bound is met only by a ray through its very centre: never read its bone's pose
                        p.Bones[k] = b >= 0 && b < nb && bb[k].Bound[3] > 0f ? b : -1;
                        p.Centres[k] = new N.Vector3(bb[k].Bound[0], bb[k].Bound[1], bb[k].Bound[2]);
                        p.Radii[k] = bb[k].Bound[3];
                    }
                }
            }
        }
        parts.AddOrUpdate(mi, p);
        return p;
    }

    /// <summary>The part's cull data for <paramref name="bake"/> (made once per part and bake): per bound its entry (-1:
    /// never culled) and reach.</summary>
    static float[] CullData(Part p, AnimBake bake)
    {
        if (ReferenceEquals(p.Bake, bake)) return p.Reach;
        int n = p.Bones.Length;
        p.Entries ??= new int[n];
        p.Reach ??= new float[n];
        p.Under ??= new Vector3[n];
        p.UnderRadii ??= new float[n];
        for (int k = 0; k < n; k++)
        {
            int b = p.Bones[k];
            if (b < 0 || b >= bake.BoneEntry.Length) { p.Entries[k] = -1; continue; }
            // a bone of the nif's own controllers on a bone the sequences move is where neither clip's rows have it
            if (bake.FreeUnder != null && bake.FreeUnder[b] >= 0) { p.Entries[k] = -1; continue; }
            int e = bake.BoneEntry[b];
            var ib = bake.InverseBindOf(e);
            var u = ib * new Vector3(p.Centres[k].X, p.Centres[k].Y, p.Centres[k].Z);
            float s = Math.Max(ib.Basis.X.Length(), Math.Max(ib.Basis.Y.Length(), ib.Basis.Z.Length()));
            p.Entries[k] = e;
            p.Reach[k] = u.Length() + s * p.Radii[k] + 1e-3f;
            p.Under[k] = u;
            p.UnderRadii[k] = s * p.Radii[k];
        }
        p.Bake = bake;
        p.BoxClip = null;
        return p.Reach;
    }

    /// <summary>The part's box over <paramref name="clip"/>: the union of its bounds' boxes (unbounded when a bound is never
    /// culled).</summary>
    static void PartBox(Part p, float[] cb, AnimBake.Clip clip)
    {
        var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var hi = -lo;
        for (int k = 0; k < p.Bones.Length; k++)
        {
            if (p.Bones[k] < 0) continue;
            if (p.Entries[k] < 0) { lo = -new Vector3(float.MaxValue, float.MaxValue, float.MaxValue); hi = -lo; break; }
            int at = p.Entries[k] * AnimBake.PickBoundStride;
            float g = cb[at + 6] * p.Reach[k];
            lo = lo.Min(new Vector3(cb[at] - g, cb[at + 1] - g, cb[at + 2] - g));
            hi = hi.Max(new Vector3(cb[at + 3] + g, cb[at + 4] + g, cb[at + 5] + g));
        }
        p.BoxLo = lo; p.BoxHi = hi; p.BoxClip = clip;
    }

    /// <summary>The ray from <paramref name="o"/> along <paramref name="d"/> (any length) passes within <paramref name="r"/>
    /// of <paramref name="c"/> at a parameter &gt;= 0.</summary>
    static bool RayBall(Vector3 o, Vector3 d, Vector3 c, float r)
    {
        var oc = c - o;
        float t = Math.Max(0f, oc.Dot(d) / d.Dot(d));
        return (oc - d * t).LengthSquared() <= r * r;
    }

    /// <summary>The ray from <paramref name="o"/> (direction given by its reciprocal) meets the box at a parameter &gt;= 0
    /// (its origin inside counts).</summary>
    static bool RayBox(Vector3 o, Vector3 inv, Vector3 lo, Vector3 hi)
    {
        float t0 = 0f, t1 = float.MaxValue;
        for (int a = 0; a < 3; a++)
        {
            float oa = o[a], ia = inv[a];
            if (float.IsInfinity(ia) || float.IsNaN(ia))
            {
                if (oa < lo[a] || oa > hi[a]) return false;
                continue;
            }
            float ta = (lo[a] - oa) * ia, tb = (hi[a] - oa) * ia;
            if (ta > tb) (ta, tb) = (tb, ta);
            if (ta > t0) t0 = ta;
            if (tb < t1) t1 = tb;
            if (t0 > t1) return false;
        }
        return true;
    }

    static N.Matrix4x4 ToMatrix(in Transform3D t) => new(
        t.Basis.X.X, t.Basis.X.Y, t.Basis.X.Z, 0,
        t.Basis.Y.X, t.Basis.Y.Y, t.Basis.Y.Z, 0,
        t.Basis.Z.X, t.Basis.Z.Y, t.Basis.Z.Z, 0,
        t.Origin.X, t.Origin.Y, t.Origin.Z, 1);

    /// <summary>Client (x, y, z), z up, to Godot's (x, z, -y).</summary>
    public static N.Vector3 ToGodot(N.Vector3 v) => new(v.X, v.Z, -v.Y);
    /// <summary>Godot's (x, y, z) to the client's (x, -z, y).</summary>
    public static N.Vector3 FromGodot(N.Vector3 v) => new(v.X, -v.Z, v.Y);
}
