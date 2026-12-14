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

    /// <summary>
    /// vfunc_38 on <paramref name="root"/> in client space: the drawn model's pick record for <paramref name="pos"/> along
    /// <paramref name="dir"/> within <paramref name="range"/>, else <paramref name="pos"/> itself (no root, no direction, no
    /// record).
    /// </summary>
    public static N.Vector3 Trace(Node3D root, N.Vector3 dir, N.Vector3 pos, float range)
    {
        LastMeshes = LastRecords = 0;
        if (root == null || dir == N.Vector3.Zero || !root.IsInsideTree() || !root.Visible) return pos;
        var p = ToGodot(pos);
        var d = ToGodot(dir);
        var ray = N.Vector3.Normalize(d);
        var start = p - d * range;
        var choice = new PickChoice(start, p, range);
        var ctx = new Walk { Start = start, Dir = ray, Now = AnimClock.Now, Frame = Engine.GetProcessFrames() };
        Visit(root, ref ctx, ref choice);
        LastRecords = choice.Count;
        return choice.Result(out var hit) ? FromGodot(hit) : pos;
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
        public bool InBone;           // under a bone attachment: Bone is its bone, Local the chain below it
        public int Bone;
        public Transform3D Local;
    }

    static void Visit(Node n, ref Walk w, ref PickChoice into)
    {
        int count = n.GetChildCount();
        for (int i = 0; i < count; i++)
        {
            var ch = n.GetChild(i);
            if (ch is not Node3D c || !c.Visible || IsEffect(c)) continue;
            var saved = w;
            if (c is Skeleton3D sk)
            {
                w.Skel = sk;
                w.Baked = BakedPlayer.Of(sk);
                w.SkelGlobal = sk.GlobalTransform;
                w.Poses = PosesOf(sk, w.Now, w.Frame);
                w.InBone = false;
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
            // FindIntersectionsSkinnedMeshBounds: each bone bound at its bone's world transform; one record, the nearest
            float best = float.MaxValue;
            for (int k = 0; k < part.Bones.Length; k++)
            {
                int b = part.Bones[k];
                if (b < 0) continue;
                var bone = BoneWorld(ref w, b);
                var c = bone * new Vector3(part.Centres[k].X, part.Centres[k].Y, part.Centres[k].Z);
                if (ModelPick.Sphere(w.Start, w.Dir, new N.Vector3(c.X, c.Y, c.Z), bone.Basis.Scale.X * part.Radii[k], out float t)
                    && t < best) best = t;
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
