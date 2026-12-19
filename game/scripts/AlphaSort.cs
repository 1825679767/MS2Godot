using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;

namespace Ms2Godot;

/// <summary>
/// Gives the field's blended draws the client's alpha key. The client sorts its alpha list with CompareAlpha
/// (MS2RenderListProcessor, GetAlpha() larger first) on one scalar per object:
/// <list type="bullet">
/// <item>a plain alpha object: ComputeDepth = WorldBound.Center . dir - WorldBound.Radius, because the processor's constructor
/// calls SetSortByClosestPoint(true);</item>
/// <item>a shell composite: AlphaShellComposite::Update = the mean of its shells' WorldBound.Center . dir, no radius.</item>
/// </list>
/// Godot 4 sorts perspective transparents by |camera - AABB centre| - sorting_offset, larger first within a priority. So once per
/// frame, after the camera has moved (FramePreDraw), each entry's SortingOffset is set to that distance minus the client key, and
/// Godot's depth becomes the key. The constant camera . dir term of the client's dot product drops out of every comparison.
/// </summary>
public partial class AlphaSort : Node
{
    public sealed class Entry
    {
        public GeometryInstance3D Node;
        /// <summary>The client's world bound in the field's local (Z-up) space; Radius 0 for a composite.</summary>
        public Vector3 Center;
        public float Radius;
        /// <summary>A composite's key point is its draw box centre (Godot's own sort point), so Center is ignored.</summary>
        public bool Composite;
        /// <summary>Kept on top of the key: an own-group shell twin sorts this far behind its colour.</summary>
        public float Extra;
        /// <summary>A plain entry's model bound (shared with the mesh), so its world bound can be rebuilt in another member order.</summary>
        internal float[] Bound;
        internal Vector3 GodotCenter, KeyPoint;
        internal bool Ready;
    }

    public readonly List<Entry> Entries;
    readonly Node3D space;
    Callable hook;
    Transform3D last;
    bool any;

    public AlphaSort(List<Entry> entries, Node3D space)
    {
        Entries = entries;
        this.space = space;
        Name = "AlphaSort";
    }

    public override void _EnterTree()
    {
        hook = Callable.From(Update);
        RenderingServer.Singleton.Connect(RenderingServer.SignalName.FramePreDraw, hook);
    }

    public override void _ExitTree() => RenderingServer.Singleton.Disconnect(RenderingServer.SignalName.FramePreDraw, hook);

    void Update()
    {
        var camera = GetViewport()?.GetCamera3D();
        if (camera == null || !space.IsInsideTree()) return;
        var xf = camera.GlobalTransform;
        if (any && xf.IsEqualApprox(last)) return;
        last = xf; any = true;
        var cam = xf.Origin;
        var fwd = -xf.Basis.Z.Normalized();
        foreach (var e in Entries)
        {
            if (!e.Ready)
            {
                // Godot measures to the centre of the instance's transformed AABB (render_forward_clustered.cpp, _fill_render_list)
                // (the custom box when one is set: an own composite's shared box)
                var box = e.Node.CustomAabb.Size != Vector3.Zero ? e.Node.CustomAabb : e.Node.GetAabb();
                e.GodotCenter = (e.Node.GlobalTransform * box).GetCenter();
                e.KeyPoint = e.Composite ? e.GodotCenter : space.GlobalTransform * e.Center;
                e.Ready = true;
            }
            float key = (e.KeyPoint - cam).Dot(fwd) - e.Radius;
            e.Node.SortingOffset = cam.DistanceTo(e.GodotCenter) - key + e.Extra;
        }
    }

    /// <summary>
    /// The client's world bound of one alpha object: the mesh's model bound (NiMesh "Bounding Sphere") moved by each member's
    /// world transform (NiBound::Update: c = s R c0 + T, r = s r0), then merged in member order with NiBound::Merge, skipping
    /// members of radius 0 after the first (NiInstancingMeshModifier::GatherInstanceNodeTransforms). One member is a plain
    /// entity's own NiMesh world bound.
    /// </summary>
    public static (Vector3 center, float radius) WorldBound(float[] bound, IEnumerable<Transform3D> members)
    {
        var c0 = new Vector3(bound[0], bound[1], bound[2]);
        bool first = true;
        Vector3 c = default; float r = 0;
        foreach (var w in members)
        {
            var bc = w * c0;
            float br = w.Basis.Scale.X * bound[3];
            if (first) { c = bc; r = br; first = false; continue; }
            if (br != 0) (c, r) = Merge(c, r, bc, br);
        }
        return (c, r);
    }

    /// <summary>NiBound::Merge (NiBound_Win32.cpp): this = (c, r), pBound = (bc, br).</summary>
    internal static (Vector3, float) Merge(Vector3 c, float r, Vector3 bc, float br)
    {
        var diff = c - bc;
        float lengthSqr = diff.Dot(diff);
        float deltaRad = br - r;
        float deltaRadSqr = deltaRad * deltaRad;
        if (deltaRad >= 0f)
        {
            if (deltaRadSqr >= lengthSqr) return (bc, br);
        }
        else if (deltaRadSqr >= lengthSqr) return (c, r);
        float length = Mathf.Sqrt(lengthSqr);
        if (length > 1e-6f) c = bc + (length - deltaRad) / (2f * length) * diff;
        return (c, 0.5f * (br + length + r));
    }
}

/// <summary>
/// The client's alpha key for blended character meshes (NPCs, the player, worn items), as AlphaSort gives the field's: the
/// render list processor sorts every alpha object on ComputeDepth = WorldBound.Center . dir - WorldBound.Radius
/// (MS2RenderListProcessor, SetSortByClosestPoint), characters and field alike. A character's world bound moves with it, so it
/// is rebuilt every frame before the draw (FramePreDraw), against the camera of the mesh's own viewport:
/// <list type="bullet">
/// <item>skinned with RECOMPUTE_BOUNDS (ModelMesh.BoneBounds): each skin bone's bound moved by the bone's pose and merged in
/// skin bone order (NiSkinningMeshModifier::UpdateModelBounds, NiSkinningMeshModifier.cpp:1036-1056; NiBound::Merge),
/// then placed by the mesh's transform (ModelMesh.BoneBoundsToRoot);</item>
/// <item>skinned without it: the mesh's model bound at the mesh node (ModelMesh.BoundToRoot) under the skeleton;</item>
/// <item>rigid: the model bound at the mesh's own world transform (NiBound::Update).</item>
/// </list>
/// Godot sorts by |camera - AABB centre| - sorting_offset, so the offset is that distance minus the key (AlphaSort); the
/// box is the instance's custom one when set (a baked mesh's bake bound, AnimBake.Apply, RemoteBakes), else its mesh's
/// (<see cref="GodotBox"/>), read again when a bake sets it (<see cref="Rebox"/>).
/// An opaque mesh is an alpha object only while SetNodeAlpha (alphaanimation.cpp:478-545) has turned its blending on: one
/// NodeFade swaps into the blended form (ModelBuilder.Attached marks it) is kept aside at <see cref="Register"/> and sorted
/// from the fade's start to its restore (<see cref="Join"/>, <see cref="Leave"/>), so the faded parts of a model get their
/// own keys rather than Godot's tie (a baked model's parts share one box and offset 0: drawn in any order, with depth
/// written, they hid one another by turns).
/// STILL-OPEN: Godot's sort point for a skinned mesh is its skeleton-updated box; the rest box under the mesh's transform
/// is used here. A worn item's mesh node transform is its own file's, under the body's skeleton.
/// </summary>
public static class CharacterAlphaSort
{
    sealed class Item
    {
        public MeshInstance3D Node;
        public Skeleton3D Skel;           // skinned only
        public Transform3D ToSkel;        // skinned: the bound's frame relative to the skeleton
        public Vector3 Center;            // the model bound
        public float Radius;
        public int[] Bones;               // RECOMPUTE_BOUNDS: the skeleton bone of each skin bone, in skin bone order
        public Vector3[] BoneCenters;
        public float[] BoneRadii;
        public Poses Poses;               // skinned: the skeleton's poses read this frame, shared by its meshes
        public Aabb Box;                  // the box Godot sorts by (GodotBox): read when listed and when a bake sets it (Rebox)
        public float Offset = float.NaN;  // the SortingOffset last written
        public bool Swapped;              // an opaque mesh NodeFade swaps: listed only while its fade is on
        public bool Listed;               // in the list Update walks
    }

    /// <summary>One skeleton's bone poses and transform as read in this <see cref="Update"/>: each read once per frame, however
    /// many of its meshes need it (nothing moves a bone between the reads of one Update).</summary>
    sealed class Poses
    {
        public readonly Skeleton3D Skel;
        public readonly Transform3D[] Pose;
        public readonly int[] Read;       // the frame each pose was read in
        public Transform3D Global;
        public int GlobalRead;
        public Poses(Skeleton3D skel)
        {
            Skel = skel;
            Pose = new Transform3D[skel.GetBoneCount()];
            Read = new int[Pose.Length];
        }
        BakedPlayer baked;
        int bakedRead;
        public Transform3D BonePose(int bone)
        {
            if ((uint)bone >= (uint)Pose.Length) return Transform3D.Identity;
            if (Read[bone] != frame)
            {
                // a baked npc's skeleton is not posed each frame: the bone comes from its bake at the clock (the drawn pose),
                // falling back to the skeleton's pose before the baked player has started a clip (BakedPlayer.Pose skips cur == null too)
                if (bakedRead != frame) { baked = BakedPlayer.Of(Skel); bakedRead = frame; }
                Pose[bone] = baked != null && baked.CanPoseBone(bone)
                    ? baked.BoneGlobal(bone, AnimClock.Now)
                    : Skel.GetBoneGlobalPose(bone);
                Read[bone] = frame; PoseReads++;
            }
            return Pose[bone];
        }
        public Transform3D SkelGlobal()
        {
            if (GlobalRead != frame) { Global = Skel.GlobalTransform; GlobalRead = frame; SkeletonReads++; }
            return Global;
        }
    }

    // the Update count (never 0, so a fresh Poses has read nothing yet), and the camera of the last viewport looked up in it
    static int frame;
    static Viewport cameraViewport;
    static Camera3D camera;
    static Transform3D cameraXf;

    /// <summary>What <see cref="Update"/> has read and written so far (checks): bone poses, skeleton transforms, viewport cameras
    /// looked up, and offsets written.</summary>
    public static int PoseReads, SkeletonReads, CameraReads, OffsetWrites;

    /// <summary>Registered mesh <paramref name="i"/> (in the list's order) and its skeleton with the bones its bound reads (checks).</summary>
    internal static (MeshInstance3D node, Skeleton3D skel, int[] bones) At(int i) => (items[i].Node, items[i].Skel, items[i].Bones);

    /// <summary>The offset of registered mesh <paramref name="i"/> with every input read anew: the camera of its viewport, each
    /// bone's pose, the skeleton's and the mesh's transforms and the mesh's box (checks: what <see cref="Update"/> must write).
    /// NaN without a camera.</summary>
    internal static float FreshOffset(int i)
    {
        var it = items[i];
        var cameraNow = it.Node.GetViewport()?.GetCamera3D();
        if (cameraNow == null) return float.NaN;
        var xf = cameraNow.GlobalTransform;
        var cam = xf.Origin;
        var fwd = -xf.Basis.Z.Normalized();
        Vector3 c; float r;
        if (it.Bones != null) (c, r) = SkinnedBound(it.Skel, it.ToSkel, it.Bones, it.BoneCenters, it.BoneRadii);
        else
        {
            var x = it.Skel != null ? it.Skel.GlobalTransform * it.ToSkel : it.Node.GlobalTransform;
            (c, r) = (x * it.Center, x.Basis.Scale.X * it.Radius);
        }
        var godotCenter = (it.Node.GlobalTransform * GodotBox(it.Node)).GetCenter();
        return cam.DistanceTo(godotCenter) - ((c - cam).Dot(fwd) - r);
    }

    /// <summary>The box Godot measures a mesh's depth to: the instance's custom box when one is set, else its mesh's
    /// (render_forward_clustered.cpp, _fill_render_list: the instance's transformed AABB; AlphaSort reads it the same way).</summary>
    static Aabb GodotBox(MeshInstance3D mi)
    {
        var custom = mi.CustomAabb;
        return custom.Size != Vector3.Zero ? custom : mi.GetAabb();
    }

    static readonly List<Item> items = new();
    // every registered mesh, listed or kept aside (a swapped opaque mesh with no fade on); an entry goes with its mesh
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MeshInstance3D, Item> byNode = new();
    static bool hooked;

    /// <summary>The meshes registered and still alive (tests).</summary>
    public static int Count => items.Count;

    /// <summary>Registers a character mesh that has a model bound: a blended one (ModelMesh.Blend not Opaque) is sorted from
    /// now on; an opaque one NodeFade swaps (<see cref="NodeFade.Swap"/>, set before this) is kept aside until its fade starts
    /// (<see cref="Join"/>).</summary>
    public static void Register(MeshInstance3D mi, ModelMesh m, Skeleton3D skel, System.Func<int, int> skelBone)
    {
        if (m.Bound == null) return;
        bool swapped = m.Blend == BlendForm.Opaque;
        if (swapped && !mi.HasMeta(NodeFade.Swap)) return;
        var it = new Item { Node = mi, Center = new Vector3(m.Bound[0], m.Bound[1], m.Bound[2]), Radius = m.Bound[3], Swapped = swapped };
        if (m.Skinned && skel != null)
        {
            it.Skel = skel;
            it.ToSkel = ModelBuilder.ToGodot(m.BoundToRoot);
            if (m.BoneBounds is { Count: > 0 } bb)
            {
                var bones = new int[bb.Count];
                int boneCount = skel.GetBoneCount();
                bool all = true;
                for (int i = 0; i < bb.Count && all; i++) all = (uint)(bones[i] = skelBone(bb[i].Bone)) < (uint)boneCount;
                if (all)
                {
                    it.Bones = bones;
                    it.BoneCenters = new Vector3[bb.Count];
                    it.BoneRadii = new float[bb.Count];
                    for (int i = 0; i < bb.Count; i++)
                    {
                        it.BoneCenters[i] = new Vector3(bb[i].Bound[0], bb[i].Bound[1], bb[i].Bound[2]);
                        it.BoneRadii[i] = bb[i].Bound[3];
                    }
                    it.ToSkel = ModelBuilder.ToGodot(m.BoneBoundsToRoot);
                }
            }
        }
        byNode.AddOrUpdate(mi, it);
        if (!swapped) List(it);
    }

    /// <summary>Puts a registered mesh in the list with its box read now; a skinned one shares its skeleton's poses with the
    /// meshes already listed.</summary>
    static void List(Item it)
    {
        if (it.Skel != null && it.Poses == null)
        {
            int boneCount = it.Skel.GetBoneCount();
            for (int i = items.Count - 1; i >= 0 && it.Poses == null; i--)
                if (items[i].Skel == it.Skel && items[i].Poses.Pose.Length == boneCount) it.Poses = items[i].Poses;
            it.Poses ??= new Poses(it.Skel);
        }
        it.Box = GodotBox(it.Node);
        it.Offset = float.NaN;
        it.Listed = true;
        items.Add(it);
        if (!hooked) { RenderingServer.FramePreDraw += Update; hooked = true; }
    }

    /// <summary>A swapped opaque mesh's fade has started (NodeFade.Apply put its blended override on): it is sorted until
    /// <see cref="Leave"/>.</summary>
    public static void Join(MeshInstance3D mi)
    {
        if (byNode.TryGetValue(mi, out var it) && it.Swapped && !it.Listed) List(it);
    }

    /// <summary>A swapped opaque mesh's fade has been restored (its own opaque material again): out of the list, with
    /// Godot's own depth back (offset 0).</summary>
    public static void Leave(MeshInstance3D mi)
    {
        if (!byNode.TryGetValue(mi, out var it) || !it.Swapped || !it.Listed) return;
        int i = items.IndexOf(it);
        if (i >= 0) { items[i] = items[^1]; items.RemoveAt(items.Count - 1); }
        it.Listed = false;
        it.Offset = float.NaN;
        mi.SortingOffset = 0f;
    }

    /// <summary>A bake has set or given back <paramref name="mi"/>'s custom box (AnimBake.Apply, RemoteBakes): the box Godot
    /// sorts it by is read again.</summary>
    public static void Rebox(MeshInstance3D mi)
    {
        if (byNode.TryGetValue(mi, out var it) && it.Listed) { it.Box = GodotBox(mi); it.Offset = float.NaN; }
    }

    /// <summary>The world bound (Godot space) of a registered mesh now.</summary>
    static (Vector3 c, float r) WorldBound(Item it)
    {
        if (it.Bones != null) return SkinnedBound(it.Poses, it.ToSkel, it.Bones, it.BoneCenters, it.BoneRadii);
        var x = it.Skel != null ? it.Poses.SkelGlobal() * it.ToSkel : it.Node.GlobalTransform;
        return (x * it.Center, x.Basis.Scale.X * it.Radius);
    }

    /// <summary><see cref="SkinnedBound(Skeleton3D, Transform3D, int[], Vector3[], float[])"/> with the poses read once per frame.</summary>
    static (Vector3 c, float r) SkinnedBound(Poses poses, Transform3D toSkel, int[] bones, Vector3[] centres, float[] radii)
    {
        Vector3 c = default; float r = 0;
        for (int i = 0; i < bones.Length; i++)
        {
            var pose = poses.BonePose(bones[i]);
            var bc = pose * centres[i];
            float br = pose.Basis.Scale.X * radii[i];
            if (i == 0) { c = bc; r = br; }
            else (c, r) = AlphaSort.Merge(c, r, bc, br);
        }
        var w = poses.SkelGlobal() * toSkel;
        return (w * c, w.Basis.Scale.X * r);
    }

    /// <summary>
    /// The world bound (Godot space) of a skinned mesh with RECOMPUTE_BOUNDS now: each skin bone's bound (in skin bone order,
    /// <paramref name="bones"/> the skeleton bone of each) moved by the bone's pose and merged (NiSkinningMeshModifier::
    /// UpdateModelBounds, NiSkinningMeshModifier.cpp:1036-1056), then placed by <paramref name="toSkel"/>
    /// (ModelMesh.BoneBoundsToRoot) under the skeleton.
    /// </summary>
    public static (Vector3 c, float r) SkinnedBound(Skeleton3D skel, Transform3D toSkel, int[] bones, Vector3[] centres, float[] radii)
    {
        Vector3 c = default; float r = 0;
        BakedPlayer.Pose(skel);
        for (int i = 0; i < bones.Length; i++)
        {
            var pose = skel.GetBoneGlobalPose(bones[i]);
            var bc = pose * centres[i];
            float br = pose.Basis.Scale.X * radii[i];
            if (i == 0) { c = bc; r = br; }
            else (c, r) = AlphaSort.Merge(c, r, bc, br);
        }
        var w = skel.GlobalTransform * toSkel;
        return (w * c, w.Basis.Scale.X * r);
    }

    /// <summary>Sets each live mesh's SortingOffset so Godot's depth is the client's key; drops freed meshes. Each viewport's
    /// camera and each skeleton's poses are read once per call, and an offset is written only when it changed.</summary>
    public static void Update()
    {
        if (++frame == 0) frame = 1;
        cameraViewport = null; camera = null;
        for (int i = items.Count - 1; i >= 0; i--)
        {
            var it = items[i];
            if (!GodotObject.IsInstanceValid(it.Node) || it.Skel != null && !GodotObject.IsInstanceValid(it.Skel))
            {
                items[i] = items[^1];
                items.RemoveAt(items.Count - 1);
                continue;
            }
            if (!it.Node.IsInsideTree()) continue;
            var vp = it.Node.GetViewport();
            if (vp != cameraViewport)
            {
                cameraViewport = vp;
                camera = vp?.GetCamera3D();
                if (camera != null) cameraXf = camera.GlobalTransform;
                CameraReads++;
            }
            if (camera == null) continue;
            var cam = cameraXf.Origin;
            var fwd = -cameraXf.Basis.Z.Normalized();
            var (c, r) = WorldBound(it);
            var godotCenter = (it.Node.GlobalTransform * it.Box).GetCenter();
            float offset = cam.DistanceTo(godotCenter) - ((c - cam).Dot(fwd) - r);
            if (offset != it.Offset) { it.Node.SortingOffset = offset; it.Offset = offset; OffsetWrites++; }
        }
        cameraViewport = null; camera = null;
    }
}
