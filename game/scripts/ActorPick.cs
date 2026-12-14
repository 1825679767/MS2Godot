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
/// boxes the ray misses reads no bone (the same records: the boxes hold every pose of the clip). A frame's picks share a time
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

    static readonly ConditionalWeakTable<Skeleton3D, Poses> poses = new();

    /// <summary>Pick data made (for the checks: it is made once per mesh node and mesh).</summary>
    public static long PartsMade;
    /// <summary>Meshes tested and records taken by the last <see cref="Trace"/> (for the checks).</summary>
    public static int LastMeshes, LastRecords;
    /// <summary>Bone poses made and bone bounds tested by the picks since the last <see cref="ResetCounts"/> (for the checks).</summary>
    public static long NodesVisited, Decodes, BoundsTested, BoundsCulled, Boxed, Shared, Full;
    public static void ResetCounts() => NodesVisited = Decodes = BoundsTested = BoundsCulled = Boxed = Shared = Full = 0;
    /// <summary>Off: every bound's bone is posed and tested (the checks compare the picks with the cull and without).</summary>
    public static bool Cull = true;

    /// <summary>
    /// vfunc_38 on <paramref name="root"/> in client space: the drawn model's pick record for <paramref name="pos"/> along
    /// <paramref name="dir"/> within <paramref name="range"/>, else <paramref name="pos"/> itself (no root, no direction, no
    /// record).
    /// </summary>
    public static N.Vector3 Trace(Node3D root, N.Vector3 dir, N.Vector3 pos, float range)
    {
        LastMeshes = LastRecords = 0;
        LastBoxed = LastShared = false;
        if (root == null || dir == N.Vector3.Zero || !root.IsInsideTree() || !root.Visible) return pos;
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
        Visit(root, ref ctx, ref choice);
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
    public const double DefaultBudgetMs = 0.12;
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
        public Vector3 SkelStart, SkelInvDir;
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
            if (c is Skeleton3D sk)
            {
                w.Skel = sk;
                w.Baked = BakedPlayer.Of(sk);
                w.SkelGlobal = sk.GlobalTransform;
                w.Poses = PosesOf(sk, w.Now, w.Frame);
                w.InBone = false;
                w.Clip = null;
                if (Cull && w.Baked != null && w.Baked.Current != null && !w.Baked.Fading(w.Now))
                {
                    var inv = w.SkelGlobal.AffineInverse();
                    w.SkelStart = inv * new Vector3(w.Start.X, w.Start.Y, w.Start.Z);
                    var d = inv.Basis * new Vector3(w.Dir.X, w.Dir.Y, w.Dir.Z);
                    w.SkelInvDir = new Vector3(1f / d.X, 1f / d.Y, 1f / d.Z);
                    w.Clip = w.Baked.Current;
                }
            }
            else if (c is BoneAttachment3D att && w.Skel != null && ReferenceEquals(att.GetParent(), w.Skel))
            {
                int b = att.BoneIdx;
                if (b >= 0) { w.InBone = true; w.Bone = b; w.Local = Transform3D.Identity; }
            }
            else if (w.InBone) w.Local *= c.Transform;
            if (c is MeshInstance3D mi) Test(mi, ref w, ref into);
            if (c.GetChildCount() > 0) Visit(c, ref w, ref into);
            w = saved;
        }
    }

    static bool IsEffect(Node3D c) =>
        c is EffectInstance or EffectObjectNode or EffectDummyNode3D or ChaosLightEffect or TextureOverrideEffect;

    static void Test(MeshInstance3D mi, ref Walk w, ref PickChoice into)
    {
        if (mi.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly || mi.Layers == GlowPass.Bit) return;
        var mesh = mi.Mesh;
        if (mesh == null) return;
        var part = PartOf(mi, mesh, w.Skel);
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
            var clip = w.Baked?.Current;
            if (clip != null)
            {
                var r = CullData(part, w.Baked.Bake);
                if (!ReferenceEquals(part.BoxClip, clip)) PartBox(part, w.Baked.Bake.PickBounds(clip), clip);
                if (part.BoxLo.X > -float.MaxValue && part.BoxLo.X <= part.BoxHi.X) Grow(w.SkelGlobal, part.BoxLo, part.BoxHi);
                if (w.Clip != null)
                {
                    reach = r;
                    if (!RayBox(w.SkelStart, w.SkelInvDir, part.BoxLo, part.BoxHi)) { BoundsCulled += part.Bones.Length; return; }
                }
            }
            var cb = reach != null ? w.Clip.PickBound : null;
            float best = float.MaxValue;
            for (int k = 0; k < part.Bones.Length; k++)
            {
                int b = part.Bones[k];
                if (b < 0) continue;
                if (reach != null && part.Entries[k] >= 0)
                {
                    int at = part.Entries[k] * AnimBake.PickBoundStride;
                    float g = cb[at + 6] * reach[k];
                    if (!RayBox(w.SkelStart, w.SkelInvDir, new Vector3(cb[at] - g, cb[at + 1] - g, cb[at + 2] - g),
                            new Vector3(cb[at + 3] + g, cb[at + 4] + g, cb[at + 5] + g))) { BoundsCulled++; continue; }
                }
                BoundsTested++;
                var bone = BoneWorld(ref w, b);
                var c = bone * new Vector3(part.Centres[k].X, part.Centres[k].Y, part.Centres[k].Z);
                float rad = bone.Basis.Scale.X * part.Radii[k];
                var cr = boxInv * c;
                boxLo = boxLo.Min(cr - new Vector3(rad, rad, rad));
                boxHi = boxHi.Max(cr + new Vector3(rad, rad, rad));
                if (ModelPick.Sphere(w.Start, w.Dir, new N.Vector3(c.X, c.Y, c.Z), rad, out float t) && t < best) best = t;
            }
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
        ModelPick.Triangles(m, ToMatrix(world), world.Basis.Scale.X, w.Start, w.Dir, ref into);
        if (!part.HasBox) MeshBox(part, m);
        if (part.BoxLo.X <= part.BoxHi.X) Grow(world, part.BoxLo, part.BoxHi);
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
            p.Pose[bone] = w.Baked != null && w.Baked.CanPoseBone(bone) ? w.Baked.BoneGlobal(bone, w.Now) : w.Skel.GetBoneGlobalPose(bone);
            p.Stamp[bone] = p.Gen;
        }
        return w.SkelGlobal * p.Pose[bone];
    }

    /// <summary>The skeleton's pose cache for this frame and clock (a new frame or clock empties it).</summary>
    static Poses PosesOf(Skeleton3D sk, double now, ulong frame)
    {
        int n = sk.GetBoneCount();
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
        for (int k = 0; k < n; k++)
        {
            int b = p.Bones[k];
            if (b < 0 || b >= bake.BoneEntry.Length) { p.Entries[k] = -1; continue; }
            int e = bake.BoneEntry[b];
            var ib = bake.InverseBindOf(e);
            var u = ib * new Vector3(p.Centres[k].X, p.Centres[k].Y, p.Centres[k].Z);
            float s = Math.Max(ib.Basis.X.Length(), Math.Max(ib.Basis.Y.Length(), ib.Basis.Z.Length()));
            p.Entries[k] = e;
            p.Reach[k] = u.Length() + s * p.Radii[k] + 1e-3f;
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
