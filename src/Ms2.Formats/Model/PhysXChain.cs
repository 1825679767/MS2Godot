using System.Numerics;
using Maple2.File.IO.Nif;
using Ms2.Formats.Nif;

namespace Ms2.Formats.Model;

/// <summary>
/// One rigid body of an item's NiPhysX chain (<see cref="PhysXChain"/>), in the frame of the node it drives or follows.
/// Positions are relative to the body's pivot (the joint point to its parent) and in model units (the PhysX metres times the
/// prop's PhysX to World Scale), unscaled by the wearer.
/// </summary>
public sealed class PhysXChainBody
{
    /// <summary>The node, an index into <see cref="ModelData.Bones"/>: the NiPhysXDynamicSrc source of a kinematic body (the
    /// animation moves the actor), the NiPhysXTransformDest target of a dynamic one (the actor moves the node).</summary>
    public int Bone;
    /// <summary>Body Desc flags bit 0x80 (NX_BF_KINEMATIC): the body follows its node and is not simulated.</summary>
    public bool Kinematic;
    /// <summary>The body the joint hangs this one on (the D6 joint's actor 0), an index into <see cref="PhysXChain.Bodies"/>;
    /// -1 for a kinematic body.</summary>
    public int Parent = -1;
    /// <summary>Body Desc Mass (kg), Linear Damping and Angular Damping (per second).</summary>
    public float Mass, LinearDamping, AngularDamping;
    /// <summary>This body's pivot in its parent's frame, relative to the parent's pivot (the joint's actor 0 Local Anchor).</summary>
    public Vector3 Anchor;
    /// <summary>The node's origin relative to the pivot, in this body's frame (minus the joint's actor 1 Local Anchor).</summary>
    public Vector3 Origin;
    /// <summary>This body's rest rotation in its parent's frame (the snapshot's actor poses).</summary>
    public Quaternion RestLocal;
    /// <summary>The body's far end relative to the pivot, in its own frame: its first child's pivot, else the far point of its
    /// collision hull along the joint's twist axis. The solver swings the pivot-to-tip segment.</summary>
    public Vector3 Tip;
    /// <summary>The joint's frame on the parent (actor 0 Local Axis = x, the twist axis; Local Normal = y), in the parent's frame.</summary>
    public Quaternion SwingFrame;
    /// <summary>The joint's swing limits (radians): swing 1 turns about the frame's y (the Local Normal), so it bounds a turn of
    /// the twist axis toward z; swing 2 turns about z and bounds a turn toward y. Motion 0 (locked) = 0, motion 2 (free) = pi.
    /// PhysX 2.8.4 as the client ships it (PhysXCore64.dll): D6Joint::getLocalFrameQuat (CHECKED build @0x180088b80) maps
    /// x/y/z to Local Axis, Local Normal and their cross product; PxsD6Joint::updateDerived (@0x180285afb) keeps tan(s1/4) and
    /// tan(s2/4); PxsD6Joint::generateConstraints (@0x18028a94a, the cone @0x18028b1b6, release @0x18008302d) bounds the
    /// swing, as tan(angle/4) times its axis, by the cone 1 / (cos²α/tan(s1/4) + sin²α/tan(s2/4)) along its own direction α,
    /// one row pushing straight back to the axis. Measured on the SDK 2.8.4: a rod on a 10°/5° cone with gravity between the
    /// axes rests 8.002°, 6.668° and 5.715° off the axis at 30°, 45° and 60° (PhysXChainTests).</summary>
    public float Swing1, Swing2;
    /// <summary>The joint's swing motions are limited (motion 1), the ones a limit value moves (<see cref="PhysXChain.WithPonyJoints"/>).</summary>
    public bool Swing1Limited, Swing2Limited;
    /// <summary>The joint's frame on this body (actor 1 Local Axis = x, the twist axis; Local Normal = y), in this body's frame.
    /// At rest it lies on <see cref="SwingFrame"/>; the joint's swing and twist are this frame's turn against that one.</summary>
    public Quaternion ChildFrame = Quaternion.Identity;
    /// <summary>The joint's twist range (radians) about <see cref="ChildFrame"/>'s x: Twist Low and High Limit when the Twist
    /// Motion is limited, 0..0 when locked, -pi..pi when free.</summary>
    public float TwistLow, TwistHigh;
    /// <summary>The twist motion is limited (motion 1), the one a pony row's limit value moves.</summary>
    public bool TwistLimited;
    /// <summary>The body's centre of mass relative to its pivot, in its frame (model units): PhysX takes it from the shapes
    /// when the Body Desc gives none (every worn body's Mass Local Pose is identity and its Space Inertia zero).</summary>
    public Vector3 Com;
    /// <summary>The body's inertia about <see cref="Com"/> per kg, in its frame (model units²): the diagonal (xx, yy, zz) and
    /// the products (xy, xz, yz). From the convex hulls at uniform density, as PhysX computes it for a body with a mass and
    /// no Space Inertia; zero when no hull reads (<see cref="PhysXChainSim"/> then takes a thin rod from the pivot to
    /// <see cref="Tip"/>).</summary>
    public Vector3 InertiaDiag, InertiaOff;
    /// <summary>The D6 joint's Projection Mode (NxJointProjectionMode: 0 none, 1 point min-dist, 2 linear min-dist), Projection
    /// Distance (model units, the desc's PhysX metres times the prop's scale) and Projection Angle (radians), as NiPhysX
    /// stores the NxD6JointDesc (nif.xml NiPhysXD6JointDesc). Every worn joint of both data sets is mode 1; most carry 0 / 0
    /// (most capes), hair, tail and a few back items a threshold (<see cref="PhysXChainSim"/>). A hand-made chain keeps mode 1
    /// with 0 / 0.</summary>
    public int ProjectionMode = 1;
    public float ProjectionDistance, ProjectionAngle;
    /// <summary>Body Desc Solver Iteration Count (4 on every worn body).</summary>
    public int SolverIterations = 4;
    /// <summary>The D6 joint's Joint Name (UConstraint01 on the pony hairs), null for a kinematic body.</summary>
    public string JointName;
    /// <summary>The parent actor's frame in its node's frame (identity on every shipped chain): a joint frame given in the
    /// actor's frame maps through it.</summary>
    public Quaternion ParentActorFrame = Quaternion.Identity;

    internal PhysXChainBody Copy() => (PhysXChainBody)MemberwiseClone();
}

/// <summary>
/// One &lt;jointangle name soft posz zero negz/&gt; row of a pony hair asset (ModelPart::Load, itemdatastruct.cpp:363-376,
/// at most 4 rows; the ModelNamedColor defaults of itemdatastruct.cpp:270-276: soft 0.01, the angles 0, an empty or absent
/// attribute keeps its default). <see cref="Soft"/> is the joint's limit (radians), the angles are degrees of an Euler XYZ turn.
/// </summary>
public readonly record struct PonyJoint(string Name, float Soft, float X, float Y, float Z)
{
    public const int MaxRows = 4;

    /// <summary>The asset element's jointangle rows, in order, the first <see cref="MaxRows"/>.</summary>
    public static List<PonyJoint> Read(System.Xml.Linq.XElement asset)
    {
        var rows = new List<PonyJoint>();
        if (asset == null) return rows;
        foreach (var j in asset.Elements("jointangle"))
        {
            if (rows.Count == MaxRows) break;
            static float F(System.Xml.Linq.XElement e, string a, float d) =>
                float.TryParse((string)e.Attribute(a), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : d;
            rows.Add(new PonyJoint((string)j.Attribute("name") ?? "", F(j, "soft", 0.01f), F(j, "posz", 0), F(j, "zero", 0), F(j, "negz", 0)));
        }
        return rows;
    }
}

/// <summary>
/// The PhysX rigid-body chains of an item model (a cape, a pony tail, a tail): the NIF's NiPhysXProp snapshot
/// (NiPhysXPropDesc actors, body descs and D6 joint descs) with each actor's NiPhysXDynamicSrc / NiPhysXTransformDest node.
/// The client adds the prop to the field's PhysX scene once the kfm model loads (CKfmModel::vfunc_33, kfmmodel.cpp:430); the
/// kinematic actors follow their animated nodes and the dynamic ones, hung on them by D6 joints (X/Y/Z motion locked = a
/// ball joint, swing limited, twist locked or limited), write their poses back to their nodes.
/// </summary>
public sealed class PhysXChain
{
    /// <summary>Kinematic bodies and the dynamic bodies hung on them, every parent before its children.</summary>
    public PhysXChainBody[] Bodies = [];
    /// <summary>Dynamic actors left out: no joint, a joint to the world, or a parent left out.</summary>
    public int Skipped;

    const long KinematicFlag = 0x80;   // NX_BF_KINEMATIC

    /// <summary>
    /// The chain with a pony hair's joint rows written over its joints, as CPonyTailPhysXHelper::UpdateModelPhysXValues
    /// (@0x1416962d0, ponytailphysxhelper.cpp:1069-1180) does to the live D6 joints: each joint whose name is a row's
    /// (the first row of that name of the 4) takes
    /// <list type="bullet">
    /// <item>the row's soft as every limit value (SetD6JointLimits @0x141696ea0: linear, swing 1, swing 2, twist low and
    /// high); the motions stay, so only a limited swing or twist moves (linear is locked on every worn joint);</item>
    /// <item>actor 0's Local Axis = M (0,0,1) and Local Normal = M (1,0,0), M = NiMatrix3::FromEulerAnglesXYZ of the row's
    /// angles in radians (copied entry for entry to the NxMat33, FUN_141696f40);</item>
    /// <item>the anchors from the model root's NiFloatsExtraData "&lt;joint name&gt;0" / "1" times the model scale, else the
    /// joint's own anchors times it (the extra data is then made from them). No pony hair nif of either data set carries
    /// that extra data (PhysXChainTests), so the anchors stay the nif's and the model scale is the sim's scale
    /// (<see cref="PhysXChainSim.Scale"/>).</item>
    /// </list>
    /// A row with a non-finite axis is skipped, as the client logs and skips it. Returns this chain when no joint matches,
    /// else a copy: the cached chain stays the nif's.
    /// </summary>
    public PhysXChain WithPonyJoints(IReadOnlyList<PonyJoint> rows)
    {
        if (rows == null || rows.Count == 0) return this;
        PhysXChainBody[] bodies = null;
        for (int i = 0; i < Bodies.Length; i++)
        {
            var b = Bodies[i];
            if (b.Kinematic || b.JointName == null) continue;
            int k = -1;
            for (int r = 0; r < rows.Count && r < PonyJoint.MaxRows; r++)
                if (rows[r].Name == b.JointName) { k = r; break; }
            if (k < 0) continue;
            var row = rows[k];
            var m = DummyWorld.EulerXyz(row.X, row.Y, row.Z);
            var axis = Vector3.Transform(new Vector3((float)m[2], (float)m[5], (float)m[8]), b.ParentActorFrame);
            var normal = Vector3.Transform(new Vector3((float)m[0], (float)m[3], (float)m[6]), b.ParentActorFrame);
            if (!float.IsFinite(axis.X + axis.Y + axis.Z + normal.X + normal.Y + normal.Z + row.Soft) || axis.LengthSquared() < 1e-12f) continue;
            bodies ??= (PhysXChainBody[])Bodies.Clone();
            var c = bodies[i] = b.Copy();
            if (c.Swing1Limited) c.Swing1 = row.Soft;
            if (c.Swing2Limited) c.Swing2 = row.Soft;
            if (c.TwistLimited) c.TwistLow = c.TwistHigh = row.Soft;
            axis = Vector3.Normalize(axis);
            normal = Vector3.Normalize(normal - axis * Vector3.Dot(normal, axis));
            c.SwingFrame = Frame(axis, normal);
        }
        return bodies == null ? this : new PhysXChain { Bodies = bodies, Skipped = Skipped };
    }

    /// <summary>The model's chains, or null when it has no NiPhysXProp with a jointed dynamic body.</summary>
    public static PhysXChain Read(NifFile nif, ModelData md)
    {
        var B = nif.Blocks;
        var prop = B.FirstOrDefault(b => b.Type == "NiPhysXProp");
        if (prop == null) return null;
        long snap = prop.Int("Snapshot");
        if (snap < 0) return null;
        float scale = prop.Float("PhysX to World Scale");
        var boneOf = new Dictionary<int, int>();
        for (int i = 0; i < md.Bones.Count; i++) boneOf[md.Bones[i].Block] = i;
        // a bone's rest rotation and position relative to the model's root node's parent (the PhysX scene's frame)
        Xform World(int bone) => md.RootLocal.Compose(md.Bones[bone].World);

        var actors = new Dictionary<int, (int Bone, bool Kin, NifStruct Body, Xform Pose)>();
        foreach (var ai in B[(int)snap].Ints("Actors"))
        {
            if (ai < 0) continue;
            var a = B[(int)ai];
            long bi = a.Int("Body Desc");
            if (bi < 0) continue;   // a static actor
            var body = B[(int)bi];
            bool kin = (body.Int("Flags") & KinematicFlag) != 0;
            long link = kin ? a.Int("Source") : a.Int("Dest");
            int node = link < 0 ? -1 : (int)B[(int)link].Int(kin ? "Source" : "Target");
            if (node < 0 || !boneOf.TryGetValue(node, out int bone)) continue;
            var poses = a.Structs("Poses");
            var pose = poses.Length > 0 ? PhysXCollision.Matrix34(poses[0]) : Xform.Identity;
            actors[(int)ai] = (bone, kin, body, new Xform(pose.T * scale, pose.R, 1));
        }
        if (!actors.Values.Any(a => !a.Kin)) return null;

        // the joints, by actor: most hang actor 1 on actor 0, some list the child first (jujuwave hair); the side already
        // placed is the parent
        var joints = B.Where(b => b.Type == "NiPhysXD6JointDesc" && b.Structs("Actors").Length >= 2).ToList();

        // the actor frame in its node's frame (identity on every shipped chain; kept so a node authored off its actor still works)
        Quaternion ActorInBone(int ai) => Q(World(actors[ai].Bone).Rotation.Conjugate() * actors[ai].Pose.Rotation);
        Vector3 ActorVec(int ai, NifStruct v) => Vector3.Transform(V(v), ActorInBone(ai));

        var order = new List<int>();
        var index = new Dictionary<int, int>();
        foreach (var (ai, a) in actors) if (a.Kin) { index[ai] = order.Count; order.Add(ai); }
        var pending = actors.Keys.Where(ai => !actors[ai].Kin).ToList();
        var chain = new PhysXChain();
        // each dynamic actor's joint and the index of the joint's parent side (0 or 1)
        var hang = new Dictionary<int, (NifStruct Joint, int Side)>();
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach (var ai in pending.ToArray())
                foreach (var j in joints)
                {
                    var ja = j.Structs("Actors");
                    int a0 = (int)ja[0].Int("Actor"), a1 = (int)ja[1].Int("Actor");
                    int side = a1 == ai && index.ContainsKey(a0) ? 0 : a0 == ai && index.ContainsKey(a1) ? 1 : -1;
                    if (side < 0) continue;
                    hang[ai] = (j, side);
                    index[ai] = order.Count; order.Add(ai); pending.Remove(ai); grew = true;
                    break;
                }
        }
        chain.Skipped = pending.Count;

        var bodies = new PhysXChainBody[order.Count];
        for (int k = 0; k < order.Count; k++)
        {
            int ai = order[k];
            var a = actors[ai];
            var pb = new PhysXChainBody
            {
                Bone = a.Bone, Kinematic = a.Kin, Mass = a.Body.Float("Mass"),
                LinearDamping = a.Body.Float("Linear Damping"), AngularDamping = a.Body.Float("Angular Damping"),
                RestLocal = Quaternion.Identity, SwingFrame = Quaternion.Identity,
            };
            if (!a.Kin)
            {
                var (j, side) = hang[ai];
                var ja = j.Structs("Actors");
                var (jp, jc) = (ja[side], ja[1 - side]);
                int pa = (int)jp.Int("Actor");
                var p = bodies[index[pa]];
                pb.Parent = index[pa];
                // anchors are PhysX metres in each actor's frame
                var anchor0 = ActorVec(pa, jp.Struct("Local Anchor")) * scale;
                var anchor1 = ActorVec(ai, jc.Struct("Local Anchor")) * scale;
                pb.Anchor = anchor0 + p.Origin;    // relative to the parent's pivot (the parent's origin is its pivot + Origin)
                pb.Origin = -anchor1;
                pb.RestLocal = Quaternion.Normalize(Q(World(actors[pa].Bone).Rotation.Conjugate() * World(a.Bone).Rotation));
                var axis = Vector3.Normalize(ActorVec(pa, jp.Struct("Local Axis")));
                var normal = ActorVec(pa, jp.Struct("Local Normal"));
                normal = Vector3.Normalize(normal - axis * Vector3.Dot(normal, axis));
                pb.SwingFrame = Frame(axis, normal);
                pb.Swing1 = Limit(j.Int("Swing 1 Motion"), j.Struct("Swing 1 Limit"));
                pb.Swing2 = Limit(j.Int("Swing 2 Motion"), j.Struct("Swing 2 Limit"));
                pb.Swing1Limited = j.Int("Swing 1 Motion") == 1;
                pb.Swing2Limited = j.Int("Swing 2 Motion") == 1;
                pb.JointName = nif.StrField(j, "Joint Name");
                var caxis = Vector3.Normalize(ActorVec(ai, jc.Struct("Local Axis")));
                var cnormal = ActorVec(ai, jc.Struct("Local Normal"));
                cnormal = Vector3.Normalize(cnormal - caxis * Vector3.Dot(cnormal, caxis));
                pb.ChildFrame = Frame(caxis, cnormal);
                long tm = j.Int("Twist Motion");
                (pb.TwistLow, pb.TwistHigh) = tm switch
                {
                    0 => (0f, 0f),
                    1 => (j.Struct("Twist Low Limit").Float("Value"), j.Struct("Twist High Limit").Float("Value")),
                    _ => (-MathF.PI, MathF.PI),
                };
                pb.TwistLimited = tm == 1;
                pb.SolverIterations = (int)a.Body.Int("Solver Iteration Count");
                pb.ProjectionMode = (int)j.Int("Projection Mode");
                pb.ProjectionDistance = j.Float("Projection Distance") * scale;
                pb.ProjectionAngle = j.Float("Projection Angle");
                pb.ParentActorFrame = ActorInBone(pa);
                // the leaf's tip: the far hull point along its twist axis (the child side's Local Axis)
                var twist = Vector3.Normalize(ActorVec(ai, jc.Struct("Local Axis")));
                float reach = HullReach(B, B[ai], twist, ActorInBone(ai), scale, anchor1);
                pb.Tip = twist * (reach > 0 ? reach : Vector3.Distance(Vector3.Zero, p.Tip) * 0.5f);
                MassProps(B, B[ai], ActorInBone(ai), scale, anchor1, pb);
            }
            bodies[k] = pb;
        }
        // a body with children ends at its first child's pivot
        for (int k = 0; k < bodies.Length; k++)
            if (bodies[k].Parent >= 0 && !bodies[bodies[k].Parent].Kinematic && FirstChild(bodies, bodies[k].Parent) == k)
                bodies[bodies[k].Parent].Tip = bodies[k].Anchor;
        chain.Bodies = bodies;
        return chain;
    }

    static int FirstChild(PhysXChainBody[] bodies, int parent)
    {
        for (int k = 0; k < bodies.Length; k++) if (bodies[k].Parent == parent) return k;
        return -1;
    }

    /// <summary>D6 motion 0 = locked, 1 = limited (the limit's Value), 2 = free.</summary>
    static float Limit(long motion, NifStruct limit) => motion switch { 0 => 0f, 1 => limit.Float("Value"), _ => MathF.PI };

    /// <summary>The farthest hull vertex along <paramref name="axis"/> from the pivot (model units, the body's frame), 0 if none reads.</summary>
    static float HullReach(List<NifStruct> B, NifStruct actor, Vector3 axis, Quaternion actorInBone, float scale, Vector3 pivot)
    {
        float best = 0;
        foreach (var si in actor.Ints("Shape Descriptions"))
        {
            if (si < 0) continue;
            var sh = B[(int)si];
            long mi = sh.Int("Mesh");
            if (mi < 0) continue;
            PhysXMesh px;
            try { px = new PhysXMesh(B[(int)mi].Struct("Mesh Data").Bytes("Data")); }
            catch { continue; }
            var local = PhysXCollision.Matrix34(sh.Struct("Local Pose"));
            foreach (var v in px.Vertices)
            {
                var p = local.Apply(new Vec3(v.X, v.Y, v.Z));
                var q = Vector3.Transform(new Vector3((float)p.X, (float)p.Y, (float)p.Z), actorInBone) * scale;
                best = MathF.Max(best, Vector3.Dot(q - pivot, axis));
            }
        }
        return best;
    }

    /// <summary>
    /// The body's centre of mass and inertia per kg from its convex hulls (closed triangle meshes) at uniform density, about
    /// the centre, in its frame relative to the pivot (model units). Leaves the body untouched when no hull reads or the hulls
    /// hold no volume.
    /// </summary>
    static void MassProps(List<NifStruct> B, NifStruct actor, Quaternion actorInBone, float scale, Vector3 pivot, PhysXChainBody body)
    {
        var hulls = new List<(Vector3[] Points, int[] Triangles)>();
        foreach (var si in actor.Ints("Shape Descriptions"))
        {
            if (si < 0) continue;
            var sh = B[(int)si];
            long mi = sh.Int("Mesh");
            if (mi < 0) continue;
            PhysXMesh px;
            try { px = new PhysXMesh(B[(int)mi].Struct("Mesh Data").Bytes("Data")); }
            catch { continue; }
            if (px.Vertices.Count < 4 || px.Faces == null) continue;
            var local = PhysXCollision.Matrix34(sh.Struct("Local Pose"));
            var pts = new Vector3[px.Vertices.Count];
            for (int k = 0; k < pts.Length; k++)
            {
                var v = px.Vertices[k];
                var p = local.Apply(new Vec3(v.X, v.Y, v.Z));
                pts[k] = Vector3.Transform(new Vector3((float)p.X, (float)p.Y, (float)p.Z), actorInBone) * scale - pivot;
            }
            var tris = new int[px.Faces.Count * 3];
            for (int k = 0; k < px.Faces.Count; k++)
            {
                tris[k * 3] = (int)px.Faces[k].Vert0; tris[k * 3 + 1] = (int)px.Faces[k].Vert1; tris[k * 3 + 2] = (int)px.Faces[k].Vert2;
            }
            hulls.Add((pts, tris));
        }
        if (!HullMass(hulls, out var com, out var diag, out var off)) return;
        body.Com = com;
        body.InertiaDiag = diag;
        body.InertiaOff = off;
    }

    /// <summary>
    /// The centre of mass and the inertia per unit mass about it (diagonal; off-diagonal xy, xz, yz) of closed triangle meshes
    /// of one uniform density: the volume integrals over the tetrahedra each face makes with the hull's first vertex, each
    /// hull's taken positive whichever way its faces wind. False when the hulls hold no volume.
    /// </summary>
    public static bool HullMass(IReadOnlyList<(Vector3[] Points, int[] Triangles)> hulls, out Vector3 com, out Vector3 inertiaDiag, out Vector3 inertiaOff)
    {
        double vol = 0;
        double cx = 0, cy = 0, cz = 0;
        double xx = 0, yy = 0, zz = 0, xy = 0, xz = 0, yz = 0;   // second moments ∫ x x dV
        foreach (var (pts, tris) in hulls)
        {
            double hv = 0, hcx = 0, hcy = 0, hcz = 0, hxx = 0, hyy = 0, hzz = 0, hxy = 0, hxz = 0, hyz = 0;
            var o = pts[0];
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                Vector3 a = pts[tris[t]] - o, b = pts[tris[t + 1]] - o, c = pts[tris[t + 2]] - o;
                double d = Vector3.Dot(a, Vector3.Cross(b, c)) / 6.0;   // signed volume of (o, a, b, c)
                hv += d;
                var s = a + b + c;
                hcx += d * (s.X / 4 + o.X); hcy += d * (s.Y / 4 + o.Y); hcz += d * (s.Z / 4 + o.Z);
                // ∫ x_i x_j over a tetrahedron with one vertex at 0: V/20 (Σ v_i v_j + s_i s_j), then shifted by o
                double Mom(float a1, float b1, float c1, float a2, float b2, float c2, float s1, float s2) =>
                    d / 20 * (a1 * a2 + b1 * b2 + c1 * c2 + s1 * s2);
                double mxx = Mom(a.X, b.X, c.X, a.X, b.X, c.X, s.X, s.X), myy = Mom(a.Y, b.Y, c.Y, a.Y, b.Y, c.Y, s.Y, s.Y);
                double mzz = Mom(a.Z, b.Z, c.Z, a.Z, b.Z, c.Z, s.Z, s.Z), mxy = Mom(a.X, b.X, c.X, a.Y, b.Y, c.Y, s.X, s.Y);
                double mxz = Mom(a.X, b.X, c.X, a.Z, b.Z, c.Z, s.X, s.Z), myz = Mom(a.Y, b.Y, c.Y, a.Z, b.Z, c.Z, s.Y, s.Z);
                // shift: ∫ (x + o)(y + o) = ∫ x y + o_y ∫ x + o_x ∫ y + o_x o_y V, ∫ x = d s / 4
                hxx += mxx + 2 * o.X * d * s.X / 4 + o.X * o.X * d;
                hyy += myy + 2 * o.Y * d * s.Y / 4 + o.Y * o.Y * d;
                hzz += mzz + 2 * o.Z * d * s.Z / 4 + o.Z * o.Z * d;
                hxy += mxy + o.Y * d * s.X / 4 + o.X * d * s.Y / 4 + o.X * o.Y * d;
                hxz += mxz + o.Z * d * s.X / 4 + o.X * d * s.Z / 4 + o.X * o.Z * d;
                hyz += myz + o.Z * d * s.Y / 4 + o.Y * d * s.Z / 4 + o.Y * o.Z * d;
            }
            double w = hv < 0 ? -1 : 1;   // a hull wound inward has every integral negated
            vol += w * hv; cx += w * hcx; cy += w * hcy; cz += w * hcz;
            xx += w * hxx; yy += w * hyy; zz += w * hzz; xy += w * hxy; xz += w * hxz; yz += w * hyz;
        }
        com = inertiaDiag = inertiaOff = default;
        if (Math.Abs(vol) < 1e-9) return false;
        // per unit volume, then about the centre
        cx /= vol; cy /= vol; cz /= vol;
        xx = xx / vol - cx * cx; yy = yy / vol - cy * cy; zz = zz / vol - cz * cz;
        xy = xy / vol - cx * cy; xz = xz / vol - cx * cz; yz = yz / vol - cy * cz;
        com = new Vector3((float)cx, (float)cy, (float)cz);
        inertiaDiag = new Vector3((float)(yy + zz), (float)(xx + zz), (float)(xx + yy));
        inertiaOff = new Vector3((float)-xy, (float)-xz, (float)-yz);
        return true;
    }

    static Vector3 V(NifStruct v) => new(v.Float("x"), v.Float("y"), v.Float("z"));
    static Quaternion Q(Quat q) => new((float)q.X, (float)q.Y, (float)q.Z, (float)q.W);

    /// <summary>The rotation taking x to <paramref name="x"/> and y to <paramref name="y"/> (both unit, orthogonal).</summary>
    public static Quaternion Frame(Vector3 x, Vector3 y)
    {
        var z = Vector3.Cross(x, y);
        var m = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);   // rows = images of the axes
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }
}
