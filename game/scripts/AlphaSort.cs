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
/// A cube placed in a home or on a plot joins and leaves while the field runs (<see cref="Add"/>, <see cref="Remove"/>): only its
/// own draws are keyed then, not the field's.
/// Only a draw whose bound reaches into the view takes a new key as the camera moves, as the client's list holds only what its
/// culling lets through; one that comes into view gets its key before that frame is drawn. A composite is always keyed (it has
/// no bound of its own).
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
        /// <summary>The bound is in the node's own space, so it goes with the node when that turns: a placed cube's draw.</summary>
        internal bool OnNode;
        internal Vector3 GodotCenter, KeyPoint;
        /// <summary>The radius around <see cref="KeyPoint"/> that holds both the client's bound and Godot's box.</summary>
        internal float Reach;
        internal bool Ready;
        // a placed cube's draw: its place in the placed list, and whether it waits in the fresh list
        internal int At = -1;
        internal bool Fresh;
    }

    public readonly List<Entry> Entries;
    /// <summary>The draws of the cubes placed while the field runs (<see cref="Add"/>), and those of them that wait for a key.</summary>
    readonly List<Entry> placed = new(), fresh = new();
    /// <summary>The placed cubes' draws that are sorted now, and the offsets written so far (checks).</summary>
    public int Placed => placed.Count;
    public int Writes { get; private set; }
    readonly Node3D space;
    Callable hook;
    Transform3D last;
    Projection lastView;
    bool any;
    // the view: the slope of its sides (x and y a unit ahead), the length of the sides' normals, its ends; false: all is in view
    float slopeX, slopeY, sideX, sideY, near, far;
    bool cull;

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

    /// <summary>
    /// Takes a draw that joined a running field: a placed cube's (CreateCube's entity is an alpha object as any other). The key
    /// comes with the next frame's draw, whether the camera moves or not.
    /// </summary>
    public void Add(Entry e)
    {
        if (e.At >= 0) return;
        e.At = placed.Count;
        placed.Add(e);
        Moved(e);
    }

    /// <summary>The draw is gone (its cube left): the last one of the list takes its place.</summary>
    public void Remove(Entry e)
    {
        if (e.At < 0) return;
        var last = placed[^1];
        placed[last.At = e.At] = last;
        placed.RemoveAt(placed.Count - 1);
        e.At = -1;
    }

    /// <summary>The draw's node turned: its key is taken anew at the next frame's draw.</summary>
    public void Moved(Entry e)
    {
        e.Ready = false;
        if (e.Fresh || e.At < 0) return;
        e.Fresh = true;
        fresh.Add(e);
    }

    internal void Update()
    {
        var camera = GetViewport()?.GetCamera3D();
        if (camera == null || !space.IsInsideTree()) return;
        var xf = camera.GlobalTransform;
        var proj = camera.GetCameraProjection();   // a zoom or a new window size shows other draws with the camera at rest
        bool still = any && xf.IsEqualApprox(last) && proj == lastView;
        if (still && fresh.Count == 0) return;
        if (!still)
        {
            last = xf; lastView = proj; any = true;
            SetView(proj);
        }
        var cam = last.Origin;
        var fwd = -last.Basis.Z.Normalized();
        if (!still)
        {
            KeyInView(Entries, cam, fwd);
            KeyInView(placed, cam, fwd);
        }
        foreach (var e in fresh)
        {
            e.Fresh = false;
            if (still && e.At >= 0) Key(e, cam, fwd);
        }
        fresh.Clear();
    }

    /// <summary>How much farther than its bound a draw counts as in view (a tenth of its reach and this much).</summary>
    const float ViewMargin = 10f;

    void SetView(Projection p)
    {
        // a view with parallel sides or an axis off its middle is not the play camera's: everything counts as in view
        cull = p.W.W == 0f && p.Z.X == 0f && p.Z.Y == 0f && p.X.X > 0f && p.Y.Y > 0f;
        if (!cull) return;
        slopeX = 1f / p.X.X; slopeY = 1f / p.Y.Y;
        sideX = Mathf.Sqrt(1f + slopeX * slopeX); sideY = Mathf.Sqrt(1f + slopeY * slopeY);
        near = p.GetZNear(); far = p.GetZFar();
    }

    /// <summary>Keys the draws whose reach goes into the view. Plain numbers and no vectors: a full home has thousands of draws.</summary>
    void KeyInView(List<Entry> list, Vector3 cam, Vector3 fwd)
    {
        var right = last.Basis.X.Normalized();
        var up = last.Basis.Y.Normalized();
        for (int i = 0, n = list.Count; i < n; i++)
        {
            var e = list[i];
            if (!e.Ready) Place(e);
            if (cull && !e.Composite)
            {
                float x = e.KeyPoint.X - cam.X, y = e.KeyPoint.Y - cam.Y, z = e.KeyPoint.Z - cam.Z;
                float ahead = x * fwd.X + y * fwd.Y + z * fwd.Z, reach = e.Reach * 1.1f + ViewMargin;
                if (ahead + reach < near || ahead - reach > far) continue;
                float side = x * right.X + y * right.Y + z * right.Z;
                if ((side < 0f ? -side : side) - ahead * slopeX > reach * sideX) continue;
                side = x * up.X + y * up.Y + z * up.Z;
                if ((side < 0f ? -side : side) - ahead * slopeY > reach * sideY) continue;
            }
            Key(e, cam, fwd);
        }
    }

    void Place(Entry e)
    {
        // Godot measures to the centre of the instance's transformed AABB (render_forward_clustered.cpp, _fill_render_list)
        // (the custom box when one is set: an own composite's shared box)
        var box = e.Node.CustomAabb.Size != Vector3.Zero ? e.Node.CustomAabb : e.Node.GetAabb();
        var at = e.Node.GlobalTransform;
        box = at * box;
        e.GodotCenter = box.GetCenter();
        e.KeyPoint = e.Composite ? e.GodotCenter : (e.OnNode ? at : space.GlobalTransform) * e.Center;
        e.Reach = Mathf.Max(e.Radius, e.KeyPoint.DistanceTo(e.GodotCenter) + box.Size.Length() * 0.5f);
        e.Ready = true;
    }

    void Key(Entry e, Vector3 cam, Vector3 fwd)
    {
        if (!e.Ready) Place(e);
        float key = (e.KeyPoint - cam).Dot(fwd) - e.Radius;
        e.Node.SortingOffset = Finite(cam.DistanceTo(e.GodotCenter) - key + e.Extra, e.Node);
        Writes++;
    }

    /// <summary>The offset, or 0 when it is not a number (a broken bound or transform): the engine's sort takes no NaN
    /// (<see cref="AlphaSortGuard"/>). The log names the first such mesh of each name.</summary>
    internal static float Finite(float offset, GeometryInstance3D node)
    {
        if (float.IsFinite(offset)) return offset;
        EngineCalls.WarnOnce("alpha sort " + node.Name, $"alpha sort: {node.GetPath()} has no finite distance ({offset}); its transform is {node.GlobalTransform}");
        return 0f;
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
/// <item>rigid: the model bound at the mesh's own world transform (NiBound::Update); on the baked route, where AnimBake.Apply
/// takes a rigid mesh off its bone attachment and the bake moves its vertices, at the bone's pose times the mesh's transform
/// under the attachment (<see cref="Rebox(MeshInstance3D, Skeleton3D, int, Transform3D)"/>), as the attachment put it.</item>
/// </list>
/// Godot sorts by |camera - AABB centre| - sorting_offset, so the offset is that distance minus the key (AlphaSort); the
/// box is the instance's custom one when set (a baked mesh's bake bound, AnimBake.Apply, RemoteBakes), else for a skinned mesh
/// the box the skeleton's pose gives (<see cref="SkinBox"/>, MeshStorage::mesh_get_aabb), else its mesh's (<see cref="GodotBox"/>),
/// read again when a bake sets or clears the custom one (<see cref="Rebox(MeshInstance3D)"/>).
/// An opaque mesh is an alpha object only while SetNodeAlpha (alphaanimation.cpp:478-545) has turned its blending on: one
/// NodeFade swaps into the blended form (ModelBuilder.Attached marks it) is kept aside at <see cref="Register"/> and sorted
/// from the fade's start to its restore (<see cref="Join"/>, <see cref="Leave"/>), so the faded parts of a model get their
/// own keys rather than Godot's tie (a baked model's parts share one box and offset 0: drawn in any order, with depth
/// written, they hid one another by turns).
/// A worn item's mesh node transform is its own file's, under the body's skeleton.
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
        public int Bone = -1;             // a baked rigid mesh taken off its bone attachment: the bone the bake moves it with
        public Transform3D Local;         // and its transform under that attachment
        public ModelMesh Model;           // skinned: the vertices of Godot's per-bind boxes (SkinBox)
        public Poses Poses;               // skinned or on a bone: the skeleton's poses read this frame, shared by its meshes
        public Aabb Box;                  // the box Godot sorts by (GodotBox): read when listed and when a bake sets it (Rebox)
        public SkinBox Skin;              // skinned with no custom box: Godot's box follows the pose (Box when null)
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
                // the skeleton of a body drawn without one is not posed each frame: the bone comes from the drawn pose at the clock,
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

    /// <summary>
    /// The box Godot gives a skinned instance with no custom box (MeshStorage::mesh_get_aabb, mesh_storage.cpp:709-826): each
    /// skin bind's vertex box (the surface's bone_aabbs, rendering_server.cpp:928-982: the vertices weighted to the bind, with
    /// a weight not 0) moved by the skeleton's matrix for that bind, the bone's global pose times the bind pose
    /// (Skeleton3D::_update_skins, skeleton_3d.cpp:405), and merged in bind order; the mesh's own box when no bind moves a
    /// vertex. MS2 character meshes have one surface and no mesh_to_skeleton_xform.
    /// </summary>
    sealed class SkinBox
    {
        public int[] Bones;               // per bind with a box: its skeleton bone
        public Transform3D[] Binds;       // its bind pose
        public Aabb[] Boxes;              // its vertex box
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

    /// <summary>The skeleton bones registered mesh <paramref name="i"/>'s Godot box reads (a skinned mesh's <see cref="SkinBox"/>;
    /// null when its box does not follow the pose) and the bone a baked rigid mesh follows (-1 when none) (checks).</summary>
    internal static (int[] boxBones, int bone) BoxOf(int i) => (items[i].Skin?.Bones, items[i].Bone);

    /// <summary>The box (in mesh space) the last <see cref="Update"/> took for registered mesh <paramref name="i"/>'s Godot sort
    /// point, at the poses that update read (checks).</summary>
    internal static Aabb SortBox(int i) => items[i] is { Skin: { } sb, Poses: { } p } it ? PosedBox(sb, p, it.Box) : items[i].Box;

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
            Transform3D x;
            if (it.Bone >= 0) { BakedPlayer.Pose(it.Skel); x = it.Skel.GlobalTransform * it.Skel.GetBoneGlobalPose(it.Bone) * it.Local; }
            else x = it.Skel != null ? it.Skel.GlobalTransform * it.ToSkel : it.Node.GlobalTransform;
            (c, r) = (x * it.Center, x.Basis.Scale.X * it.Radius);
        }
        var box = GodotBox(it.Node);
        if (it.Node.CustomAabb.Size == Vector3.Zero && it.Model != null && SkinBoxOf(it.Node, it.Model, it.Skel, VertexBoxes(it.Model)) is { } sb)
        {
            BakedPlayer.Pose(it.Skel);
            box = PosedBox(sb, b => it.Skel.GetBoneGlobalPose(b), box);
        }
        var godotCenter = (it.Node.GlobalTransform * box).GetCenter();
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
            it.Model = m;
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
        SharePoses(it);
        ReadBox(it);
        it.Listed = true;
        items.Add(it);
        if (!hooked) { RenderingServer.FramePreDraw += Update; hooked = true; }
    }

    /// <summary>A listed skinned or bone-moved mesh's poses: its skeleton's, shared with the listed meshes of that skeleton.
    /// Made again for a skeleton that is not the one cached (a bake moved a rigid mesh onto its skeleton).</summary>
    static void SharePoses(Item it)
    {
        if (it.Skel == null) { it.Poses = null; return; }
        if (it.Poses != null && it.Poses.Skel == it.Skel) return;
        it.Poses = null;
        int boneCount = it.Skel.GetBoneCount();
        for (int i = items.Count - 1; i >= 0 && it.Poses == null; i--)
            if (items[i].Skel == it.Skel && items[i].Poses?.Skel == it.Skel && items[i].Poses.Pose.Length == boneCount) it.Poses = items[i].Poses;
        it.Poses ??= new Poses(it.Skel);
    }

    /// <summary>The box Godot sorts a listed mesh by, read now: its custom one, a skinned mesh's posed box, or its mesh's.</summary>
    static void ReadBox(Item it)
    {
        it.Box = GodotBox(it.Node);
        it.Skin = it.Node.CustomAabb.Size == Vector3.Zero && it.Model != null ? SkinBoxOf(it.Node, it.Model, it.Skel, BoxesOf(it.Model)) : null;
        it.Offset = float.NaN;
    }

    // each skinned model mesh's per-bind vertex boxes, made at its first listing (the arrays BuildMesh gives Godot)
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ModelMesh, Aabb[]> vertexBoxes = new();
    static Aabb[] BoxesOf(ModelMesh m) => vertexBoxes.GetValue(m, VertexBoxes);

    /// <summary>
    /// Each skin bind's box of the vertices weighted to it (a weight not 0), as Godot makes the surface's bone_aabbs from
    /// the arrays BuildMesh gives it (rendering_server.cpp:928-982: the first vertex at the 1e-5 box, the rest expand it; an
    /// unused bind's size -1); null when the mesh gives Godot no bone arrays.
    /// </summary>
    static Aabb[] VertexBoxes(ModelMesh m)
    {
        if (NativeMeshes.BindBoxes(m, out var read)) return read;
        var joints = ModelBuilder.JointMap(m)?.Compact ?? m.Joints;
        var w = m.Weights;
        var p = m.Positions;
        if (joints == null || w == null || p == null) return null;
        int nv = p.Length / 3;
        if (nv == 0 || joints.Length != nv * 4 || w.Length != joints.Length) return null;
        int max = -1;
        for (int k = 0; k < joints.Length; k++) if (joints[k] > max) max = joints[k];
        if (max < 0) return null;
        var boxes = new Aabb[max + 1];
        var unused = new Vector3(-1, -1, -1);
        for (int b = 0; b <= max; b++) boxes[b].Size = unused;
        bool any = false;
        for (int v = 0; v < nv; v++)
        {
            var pos = new Vector3(p[v * 3], p[v * 3 + 1], p[v * 3 + 2]);
            for (int j = 0; j < 4; j++)
            {
                if (w[v * 4 + j] == 0) continue;
                int b = joints[v * 4 + j];
                if (boxes[b].Size.X < 0) { boxes[b] = new Aabb(pos, new Vector3(1e-5f, 1e-5f, 1e-5f)); any = true; }
                else boxes[b] = boxes[b].Expand(pos);
            }
        }
        return any ? boxes : null;
    }

    /// <summary>A skinned mesh's <see cref="SkinBox"/> on <paramref name="skel"/> with its skin's binds read now; null when Godot
    /// keeps the mesh's own box (no skin or bone boxes, a mesh custom box, not one surface, a skin on another skeleton, more
    /// bone boxes than binds).</summary>
    static SkinBox SkinBoxOf(MeshInstance3D mi, ModelMesh m, Skeleton3D skel, Aabb[] boxes)
    {
        if (boxes == null || skel == null || mi.Skin is not { } skin || mi.Mesh is not ArrayMesh mesh) return null;
        if (mesh.CustomAabb != default || mesh.GetSurfaceCount() != 1) return null;
        if (mi.GetNodeOrNull<Skeleton3D>(mi.Skeleton) != skel) return null;
        // more bone boxes than binds: Godot reports an error and skips the surface (mesh_storage.cpp:733, ERR_CONTINUE);
        // BuildMesh's bone indices are the skin's binds (ModelBuilder.JointMap), so it does not come up
        int binds = skin.GetBindCount();
        if (boxes.Length > binds) return null;
        int used = 0;
        for (int k = 0; k < boxes.Length; k++) if (boxes[k].Size != new Vector3(-1, -1, -1)) used++;
        var sb = new SkinBox { Bones = new int[used], Binds = new Transform3D[used], Boxes = new Aabb[used] };
        int boneCount = skel.GetBoneCount();
        for (int k = 0, u = 0; k < boxes.Length; k++)
        {
            if (boxes[k].Size == new Vector3(-1, -1, -1)) continue;
            // Skeleton3D::_update_skins (skeleton_3d.cpp:366-395): a named bind finds its bone by name (bone 0 when none has
            // it), else its bone index; out of range is bone 0 too
            StringName name = skin.GetBindName(k);
            int bone = !string.IsNullOrEmpty(name) ? skel.FindBone(name) : skin.GetBindBone(k);
            sb.Bones[u] = (uint)bone < (uint)boneCount ? bone : 0;
            sb.Binds[u] = skin.GetBindPose(k);
            sb.Boxes[u] = boxes[k];
            u++;
        }
        return sb;
    }

    /// <summary><paramref name="sb"/>'s box at the bone poses <paramref name="pose"/> gives; <paramref name="own"/> when it is empty.</summary>
    static Aabb PosedBox(SkinBox sb, System.Func<int, Transform3D> pose, Aabb own)
    {
        Vector3 min = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity), max = -min;
        for (int k = 0; k < sb.Bones.Length; k++) Grow(pose(sb.Bones[k]) * sb.Binds[k], sb.Boxes[k], ref min, ref max);
        return Merged(min, max, own);
    }

    /// <summary><see cref="PosedBox"/> with the poses read once per frame (no delegate in the frame's path).</summary>
    static Aabb PosedBox(SkinBox sb, Poses poses, Aabb own)
    {
        Vector3 min = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity), max = -min;
        for (int k = 0; k < sb.Bones.Length; k++) Grow(poses.BonePose(sb.Bones[k]) * sb.Binds[k], sb.Boxes[k], ref min, ref max);
        return Merged(min, max, own);
    }

    // m * box merged into [min, max]: the box Transform3D * Aabb gives (per axis the origin plus each basis term's smaller
    // and larger end), as its centre moved by m and its half size by m's basis taken absolute, without the indexers
    static void Grow(in Transform3D m, in Aabb box, ref Vector3 min, ref Vector3 max)
    {
        Vector3 h = box.Size * 0.5f, c = m * (box.Position + h);
        Vector3 bx = m.Basis.X, by = m.Basis.Y, bz = m.Basis.Z;
        float ex = Mathf.Abs(bx.X) * h.X + Mathf.Abs(by.X) * h.Y + Mathf.Abs(bz.X) * h.Z;
        float ey = Mathf.Abs(bx.Y) * h.X + Mathf.Abs(by.Y) * h.Y + Mathf.Abs(bz.Y) * h.Z;
        float ez = Mathf.Abs(bx.Z) * h.X + Mathf.Abs(by.Z) * h.Y + Mathf.Abs(bz.Z) * h.Z;
        min = new Vector3(Mathf.Min(min.X, c.X - ex), Mathf.Min(min.Y, c.Y - ey), Mathf.Min(min.Z, c.Z - ez));
        max = new Vector3(Mathf.Max(max.X, c.X + ex), Mathf.Max(max.Y, c.Y + ey), Mathf.Max(max.Z, c.Z + ez));
    }

    // the merged box; own when no bind moved a vertex (an empty merge, as MeshStorage::mesh_get_aabb falls back)
    static Aabb Merged(Vector3 min, Vector3 max, Aabb own) => min.X > max.X || max - min == Vector3.Zero ? own : new Aabb(min, max - min);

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
        it.Poses = null;   // shared with the listed meshes of its skeleton: a rejoin takes theirs then, or reads its own
        mi.SortingOffset = 0f;
    }

    /// <summary>A bake has set or given back <paramref name="mi"/>'s custom box (AnimBake.Apply, RemoteBakes): the box Godot
    /// sorts it by is read again.</summary>
    public static void Rebox(MeshInstance3D mi)
    {
        if (byNode.TryGetValue(mi, out var it) && it.Listed) ReadBox(it);
    }

    /// <summary>
    /// <see cref="Rebox(MeshInstance3D)"/> for a rigid mesh AnimBake.Apply has taken off its bone attachment: the bake now moves
    /// its vertices by <paramref name="bone"/> of <paramref name="skel"/> times <paramref name="local"/> (its transform under
    /// the attachment, the bake's entry for it), so its bound follows that bone rather than the plain node left in place.
    /// </summary>
    public static void Rebox(MeshInstance3D mi, Skeleton3D skel, int bone, Transform3D local)
    {
        if (!byNode.TryGetValue(mi, out var it) || it.Bones != null || it.Model != null || skel == null || bone < 0) return;
        it.Skel = skel;
        it.Bone = bone;
        it.Local = local;
        if (it.Listed) { SharePoses(it); ReadBox(it); }
    }

    /// <summary>The world bound (Godot space) of a registered mesh now.</summary>
    static (Vector3 c, float r) WorldBound(Item it)
    {
        if (it.Bones != null) return SkinnedBound(it.Poses, it.ToSkel, it.Bones, it.BoneCenters, it.BoneRadii);
        var x = it.Bone >= 0 ? it.Poses.SkelGlobal() * it.Poses.BonePose(it.Bone) * it.Local
            : it.Skel != null ? it.Poses.SkelGlobal() * it.ToSkel : it.Node.GlobalTransform;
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
                it.Listed = false;
                it.Poses = null;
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
            var box = it.Skin != null ? PosedBox(it.Skin, it.Poses, it.Box) : it.Box;
            var godotCenter = (it.Node.GlobalTransform * box).GetCenter();
            float offset = AlphaSort.Finite(cam.DistanceTo(godotCenter) - ((c - cam).Dot(fwd) - r), it.Node);
            if (offset != it.Offset) { it.Node.SortingOffset = offset; it.Offset = offset; OffsetWrites++; }
        }
        cameraViewport = null; camera = null;
    }
}
