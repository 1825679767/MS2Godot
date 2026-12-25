using Godot;

namespace Ms2Godot.Movement;

/// <summary>
/// The client's character controller move: NxCharacter 2.8.4 (NxCharacter64.dll 2.8.4.6; CharacterController.cpp is the
/// same in the 2.8.3 and 2.8.4 SDKs) as GameObjectController::CreateController sets it up (@0x14123f5b0: a capsule, skin
/// 0.01 m, slopeLimit cos 50 deg, stepOffset 0.3 m, CLIMB_EASY) and GameObjectController::Move calls it (@0x14123ff80:
/// minDist 1e-6 m, sharpness 1). Controller::move runs SweepTest::MoveCharacter, an up / side / down sweep of the body's
/// own shape, and when the down pass lands on a triangle steeper than the slope limit it runs the move again from the start
/// as the "walk experiment". Godot's motion test brackets the first contact by bisection (GodotPhysics3D: 8 steps), and the
/// capsule's gap to the touched point is then closed along the move to land on NxSweepCapsuleTriangles' analytic stop.
/// </summary>
public sealed class NxController
{
    /// <summary>NxControllerFlag: the passes that touched something in the last move.</summary>
    [System.Flags]
    public enum Hit { None = 0, Sides = 1, Up = 2, Down = 4 }

    const int MaxIter = 10;                     // MAX_ITER, mMaxIter (CharacterController.cpp:24, :645)
    const float MinDist = 1e-6f * 100f;         // GameObjectController::Move passes 1e-6 m
    const int RefineStages = 3;                 // the start-overlap path's casts: each bracket cast again

    readonly CharacterBody3D body;
    readonly Rid bodyRid;                       // the body's for its whole life (CollisionObject3D)
    readonly CollisionShape3D shapeNode;
    readonly float skin = MoveConfig.SkinWidth;
    readonly float slopeLimit = Mathf.Cos(Mathf.DegToRad(MoveConfig.SlopeLimitDeg));

    /// <summary>
    /// Bodies this controller's sweeps pass through: the body's own kinematic box (a mount's), which starts inside its capsule.
    /// SweepCapsuleBox reports no hit for an initial overlap (CharacterController.cpp:366-374, d == 0 returns false).
    /// </summary>
    public Rid IgnoreBody;

    // One query and one exclude list for this controller, reused: a new RefCounted query and Array per sweep is finalizable
    // garbage on every physics tick. Query() sets every field the callers vary (the rest stay at a fresh query's defaults),
    // so a cast gives the result a new query would.
    readonly PhysicsShapeQueryParameters3D shapeQuery = new();
    readonly Godot.Collections.Array<Rid> excludeList = new();

    PhysicsShapeQueryParameters3D Query(uint mask, bool ignoreBody)
    {
        excludeList.Clear();
        excludeList.Add(bodyRid);
        if (ignoreBody && IgnoreBody.IsValid) excludeList.Add(IgnoreBody);
        for (int i = 0; ignoreBody && i < startSkips; i++) excludeList.Add(startSkip[i]);
        var q = shapeQuery;
        q.Shape = shapeNode.Shape;
        q.CollisionMask = mask;
        q.Exclude = excludeList;
        q.Margin = 0;
        q.Motion = Vector3.Zero;
        return q;
    }

    /// <summary>ShapeHitCallback: a shape (not another controller) the side or down pass touched, in the order touched,
    /// as its body and the body's shape index.</summary>
    public System.Action<GodotObject, int> ShapeHit;

    /// <summary>Groups (collision layer bits) left out of the sweep: GameObjectController m_nIgnoreGroups, applied by the
    /// next <see cref="Move"/>.</summary>
    public uint IgnoreGroups { get; set; }

    /// <summary>The body mask writes so far. The sweeps' motion test reads the body's own mask, so a move's groups go on it;
    /// setting a body's mask moves every shape in the broadphase and wakes the body (GodotCollisionObject3D::_shape_changed),
    /// too slow to do per sweep, so a move writes it only when its groups differ from the last move's.</summary>
    public int MaskWrites { get; private set; }
    uint applied, groups;

    /// <summary>move(disp, m_nGroups & ~nExclude & ~m_nIgnoreGroups) (GameObjectController::Move, physxhelpers.cpp:213-220):
    /// the groups left out of this move on the body's mask, written only when they changed.</summary>
    void ApplyGroups(uint off)
    {
        if (off == applied) return;
        if (applied == 0) groups = body.CollisionMask;
        applied = off;
        body.CollisionMask = groups & ~off;
        MaskWrites++;
    }

    /// <summary>onControllerHit (0x140cfaec0) in the last move: the side or down pass touched another controller (the up
    /// pass runs with the callbacks off, :1036).</summary>
    public bool HitController { get; private set; }

    /// <summary>Ours: the last move's up pass touched another controller (its callbacks are off, so
    /// <see cref="HitController"/> leaves it out). A jump's rise under another character is no ceiling.</summary>
    public bool UpHitController { get; private set; }

    // the body's position through a move: read once, written once at its end. The motion tests take their start from the
    // sweep, not from the body, and no hit handler reads the body's position
    Vector3 position;

    // the body's shape as the sweeps use it, read when the controller is made (CreateController's capsule, never changed
    // afterwards): its transform in the body, and a capsule's half segment and radius
    readonly Transform3D shapeLocal;
    readonly Vector3 capHalf;
    readonly float capRadius;
    readonly bool isCapsule;

    // SweepTest state
    bool validateCallback, walkExperiment, normalizeResponse, hitNonWalkable, validTri;
    Vector3 touchedNormal;

    /// <param name="faces">the field's mesh face cache (<see cref="FaceGrids"/>), shared by every controller in the field;
    /// null gives this controller a cache of its own (a test's single body)</param>
    public NxController(CharacterBody3D body, CollisionShape3D shape, FaceGrids faces = null)
    {
        this.body = body;
        bodyRid = body.GetRid();
        shapeNode = shape;
        shapeLocal = shape.Transform;
        if (shape.Shape is CapsuleShape3D cap)
        {
            isCapsule = true;
            capRadius = cap.Radius;
            capHalf = shapeLocal.Basis.Y.Normalized() * (cap.Height / 2 - capRadius);
        }
        faceGrids = faces ?? new FaceGrids();
    }

    /// <summary>Controller::move (CharacterController.cpp:1205-1336): the body is moved by <paramref name="disp"/>, the
    /// groups in <see cref="IgnoreGroups"/> and <paramref name="exclude"/> (Move's nExcludeGroups, this move only) left out.</summary>
    public Hit Move(Vector3 disp, uint exclude = 0)
    {
        ApplyGroups(IgnoreGroups | exclude);
        var backup = position = body.GlobalPosition;
        HitController = false;
        UpHitController = false;
        walkExperiment = false;
        var flags = MoveCharacter(disp);
        if (hitNonWalkable)
        {
            // :1300-1312: "a bit slow, but everything else I tried was less convincing"
            walkExperiment = true;
            position = backup;
            flags = MoveCharacter(disp);
            walkExperiment = false;
        }
        if (disp != Vector3.Zero) body.GlobalPosition = position;               // no pass runs for a zero move
        return flags;
    }

    /// <summary>SweepTest::MoveCharacter (:956-1184); Y is the up direction.</summary>
    Hit MoveCharacter(Vector3 direction)
    {
        hitNonWalkable = false;
        var flags = Hit.None;
        float stepOffset = MoveConfig.StepOffset;
        float originalHeight = position.Y;
        if (direction.Y > 0) stepOffset = 0;                                    // :985-986

        var up = Vector3.Zero;
        var down = Vector3.Zero;
        if (direction.Y < 0) down.Y = direction.Y; else up.Y = direction.Y;   // :998
        var side = new Vector3(direction.X, 0, direction.Z);
        if (side != Vector3.Zero) up.Y += stepOffset;                         // :1005-1006

        // UP PASS (:1027-1062): no callbacks; skipped by the walk experiment
        validateCallback = false;
        int n;
        if (!walkExperiment && DoSweepTest(up, MaxIter, out n, false, MinDist, upPass: true) && n > 0)
        {
            flags |= Hit.Up;
            // clamp the step offset so the down pass doesn't undo more than was done
            float delta = position.Y - originalHeight;
            if (delta < stepOffset) stepOffset = delta;
        }

        // SIDE PASS (:1064-1081)
        validateCallback = true;
        if (DoSweepTest(side, MaxIter, out n, false, MinDist) && n > 0) flags |= Hit.Sides;

        // DOWN PASS (:1083-1179): one iteration, so no sliding
        if (side != Vector3.Zero) down.Y -= stepOffset;                       // :1092-1093, undo the artificial up motion
        if (DoSweepTest(down, 1, out n, true, MinDist) && n > 0)
            flags |= Hit.Down;                                                  // CLIMB_EASY: no constrainedClimbingMode test

        // the slope test on the touched triangle's own normal (USE_CONTACT_NORMAL_FOR_SLOPE_TEST is off)
        if (validTri && direction.Y < 0 && touchedNormal.Y >= 0 && touchedNormal.Y < slopeLimit)
        {
            hitNonWalkable = true;
            if (!walkExperiment) return flags;                                  // :1145, run again by Controller::move
            normalizeResponse = true;
            float pos = position.Y;
            float recover = (pos > originalHeight ? pos - originalHeight : 0) + Mathf.Abs(direction.Y);
            float md = recover < MinDist ? recover / MaxIter : MinDist;
            DoSweepTest(new Vector3(0, -recover, 0), MaxIter, out _, false, md);
            normalizeResponse = false;
        }
        return flags;
    }

    /// <summary>SweepTest::DoSweepTest (:822-952): true when the body moved at least once.</summary>
    bool DoSweepTest(Vector3 direction, int maxIter, out int nbCollisions, bool downPass, float minDist, bool upPass = false)
    {
        nbCollisions = 0;
        if (direction == Vector3.Zero) return false;
        bool hasMoved = false;
        validTri = false;
        var current = position;
        var target = current + direction;
        while (maxIter-- > 0)
        {
            var dir = target - current;
            float length = dir.Length();
            if (length < minDist) break;
            dir /= length;
            // From Quake2: "if velocity is against the original velocity, stop dead to avoid tiny oscillations in sloping corners"
            if (dir.Dot(direction) <= 0) break;
            hasMoved = true;

            // the closest contact within the move plus one skin
            var cc = Sweep(current, dir, length + skin);
            if (cc is { } g && (downPass || g.Distance <= skin) && Mathf.Abs(dir.Dot(g.Normal)) < 1e-4f && !IsController(g.Collider))
            {
                // A CastMargin grazing contact on a wall parallel to dir cannot block the move: CollisionResponse
                // leaves dir unchanged (stalling iterations when d <= skin, or burning downPass's single iteration
                // into a fake mid-air Hit.Down on a vertical seam). Only flip an inverted normal back to FaceNormal
                // on one-sided meshes (never two-sided back faces), guard the small outward offset with GrazeBlocked
                // (cast + SAT probe, 0 B) so tight corridors cannot clip an opposite wall, and reject the retry if its
                // unshifted destination would land inside a proud wall facing +outN.
                var outN = g.OneSided && g.Normal.Dot(g.FaceNormal) < 0 && Mathf.Abs(dir.Dot(g.FaceNormal)) < 1e-4f
                    ? g.FaceNormal : g.Normal;
                const float GrazeStep = 0.001f;
                if (!GrazeBlocked(current, outN, GrazeStep))
                {
                    var retry = Sweep(current + outN * GrazeStep, dir, length + skin);
                    var nextTarget = target;
                    float into = (nextTarget - current).Dot(outN);
                    if (into < 0) nextTarget -= outN * into;
                    var dest = retry is { } rc
                        ? (rc.Distance > skin ? current + dir * (rc.Distance - skin) : current)
                        : nextTarget;
                    if (dest == current || !GrazeOverlap(dest, -outN))
                    {
                        cc = retry;
                        target = nextTarget;
                    }
                }
            }
            if (cc is not { } c)
            {
                current = target;
                break;
            }
            bool controller = IsController(c.Collider);
            if (controller)
            {
                // another character controller: UserHitCallback, which leaves the shape hit report alone; a first down hit
                // on one gets more iterations so the body slides off it (:891-903)
                if (validateCallback) HitController = true;
                else if (upPass) UpHitController = true;
                if (downPass && nbCollisions == 0) maxIter += 9;
            }
            else
            {
                if (c.Mesh) { validTri = true; touchedNormal = c.FaceNormal; }
                if (validateCallback && c.Collider != null) ShapeHit?.Invoke(c.Collider, c.Shape);
            }
            nbCollisions++;
            if (c.Distance > skin)
            {
                current += dir * (c.Distance - skin);                           // :925-928, stop one skin short along the move
                // The client's stop leaves skin along the move, so skin x cos(angle between the move and the plane's normal) off the
                // plane: 0.03 for a move 88 degrees off the normal, as a jump grazing a wall that leans by 2 degrees makes. The
                // client's sweeps are exact and keep that gap; ours do not: from that close the next sweep starts inside the wall's
                // one-sided front and passes it (SweepFromInside). So the gap is raised to MinGap off the plane. This push is ours,
                // not the client's (DoSweepTest has none).
                float gap = skin * -dir.Dot(c.Normal);
                if (gap < MinGap && gap > 0 && !controller) current += c.Normal * (MinGap - gap);
            }

            var normal = c.Normal;
            if (walkExperiment)
            {
                // make sure the auto-step doesn't bypass this
                normal.Y = 0;
                normal = normal.Normalized();
            }
            CollisionResponse(ref target, current, dir, normal);
        }
        position = current;
        return hasMoved;
    }

    /// <summary>
    /// Ours, not NxCharacter's (the "stick to stairs and slopes" option): after a move whose down pass found nothing, one
    /// sweep straight down by up to <paramref name="maxDrop"/>. The down pass only takes back the step offset's lift and the
    /// frame's gravity, so a body walking down stairs or a slope leaves the ground on most frames. A floor within reach
    /// that the down pass itself would stand on takes the body down to it, one skin short, and is reported to
    /// <see cref="ShapeHit"/> as the down pass reports its hit: not another controller, not the face of a mesh triangle
    /// steeper than the slope limit (the triangle test of <see cref="MoveCharacter"/>), and only while the floor under the
    /// body's centre (<paramref name="floorY"/>, the caller's ray; NaN for none) lies no more than <paramref name="maxDrop"/>
    /// and <see cref="LedgeSlack"/> under the point the sweep touched. So a step's nose (the round bottom past it, the next
    /// tread one step below) holds the body, while a ledge's edge whose floor lies deeper does not: that walk falls as before.
    /// A graze on the side of the step just left goes on from there (<see cref="SideContact"/>).
    /// </summary>
    /// <returns>true when the body now stands on a floor</returns>
    public bool SnapDown(float maxDrop, float floorY, uint exclude = 0)
    {
        // standing on or under another character the moves pass through characters (IgnoreGroups, Move's :231/:233): the
        // snap never takes the body off one (a sweep through it would drop the body as deep as the floor under it)
        if (!(maxDrop > 0) || float.IsNaN(floorY) || IgnoreGroups != 0) return false;
        ApplyGroups(IgnoreGroups | exclude);
        var from = body.GlobalPosition;
        float reach = maxDrop + skin;
        if (Sweep(from, Vector3.Down, reach) is not { } c || IsController(c.Collider)) return false;
        float dist = c.Distance;
        bool side = false;
        var away = Vector3.Zero;
        if (c.Normal.Y <= SideContact)
        {
            // the round bottom grazing the riser of the step just left, a skin off its side: the floor is under that edge,
            // so the sweep goes on from the graze one skin off the riser
            away = new Vector3(c.Normal.X, 0, c.Normal.Z);
            if (away.LengthSquared() < 1e-6f) return false;
            away = away.Normalized() * skin;
            float d0 = Mathf.Max(dist - skin, 0);
            if (Sweep(from + Vector3.Down * d0 + away, Vector3.Down, reach - d0) is not { } next
                || IsController(next.Collider) || next.Normal.Y <= SideContact) return false;
            c = next;
            dist = d0 + next.Distance;
            side = true;
        }
        // a face contact on a triangle steeper than the slope limit is no floor; an edge contact (the round bottom on a step's
        // nose, whose triangle may be the riser) is, as the down pass stands on it
        if (c.Mesh && c.FaceNormal.Y < slopeLimit && c.Normal.Dot(c.FaceNormal) > FaceContact) return false;
        float drop = Mathf.Max(dist - skin, 0);
        float touchY = from.Y - drop + MoveConfig.Radius * (1 - c.Normal.Y);   // the round bottom's touched point
        if (floorY < touchY - maxDrop - LedgeSlack) return false;
        if (drop > 0) body.GlobalPosition = from + Vector3.Down * drop;
        // the body stays where the graze was, touching the riser it left; one skin off it must be clear (a real wall stays),
        // and so must the body itself where it now stands, but for the touch: a tenth of a skin off the riser (a riser
        // leaning out at its foot reaches under the graze and into the body)
        if (side && (OverlapsAt(new Transform3D(Basis.Identity, body.GlobalPosition + away), uint.MaxValue)
                     || OverlapsAt(new Transform3D(Basis.Identity, body.GlobalPosition + away * TouchSlack), body.CollisionMask)))
        {
            body.GlobalPosition = from;
            return false;
        }
        if (c.Collider != null) ShapeHit?.Invoke(c.Collider, c.Shape);
        return true;
    }

    /// <summary>A snap contact whose normal rises no more than this is a side graze, not a floor.</summary>
    const float SideContact = 0.05f;

    /// <summary>The share of a skin off a grazed riser at which the landed body must be clear: the graze leaves it touching
    /// the riser, which an overlap test counts; a riser that reaches into the body does not clear there.</summary>
    const float TouchSlack = 0.1f;

    /// <summary>The floor under the body may lie this much deeper than the step offset under the touched nose and still be a
    /// step: a step exactly the offset high (Tria's 30) with the skins and rounding. A ledge deeper than that falls.</summary>
    const float LedgeSlack = 2f;

    const float FaceContact = 0.999f;

    /// <summary>CollisionResponse (:28-53) with bump 0 and friction 1: what is left of the move, along the hit plane.</summary>
    void CollisionResponse(ref Vector3 target, Vector3 current, Vector3 dir, Vector3 normal)
    {
        var reflect = (dir - 2 * dir.Dot(normal) * normal).Normalized();
        var tangent = reflect - reflect.Dot(normal) * normal;
        float amplitude = target.DistanceTo(current);
        if (normalizeResponse) tangent = tangent.Normalized();
        target = current + tangent * amplitude;
    }

    /// <summary>
    /// GameObjectController::Move's checkOverlapCapsule(capsule, NX_ALL_SHAPES, 0xffffffff): the body's own shape where it
    /// stands, against every shape but its own (setCollision(false) around the test), with no skin. The test has no sides,
    /// so the field's one-sided mesh triangles count from behind too (<see cref="TwoSidedSpace"/>).
    /// </summary>
    public bool Overlaps()
    {
        var q = Query(uint.MaxValue, false);
        q.Transform = new Transform3D(Basis.Identity, body.GlobalPosition) * shapeNode.Transform;
        var world = body.GetWorld3D();
        return AnyShape(world, q) || TwoSidedSpace.Overlaps(world, shapeNode.Shape, q.Transform, uint.MaxValue);
    }

    /// <summary>The body's shape with the body at <paramref name="at"/> against every shape of a group in
    /// <paramref name="groups"/>, the field's mesh triangles from either side; the body's own shape is left out.</summary>
    public bool OverlapsAt(Transform3D at, uint groups)
    {
        var q = Query(groups, false);
        q.Transform = at * shapeNode.Transform;
        var world = body.GetWorld3D();
        return AnyShape(world, q) || TwoSidedSpace.Overlaps(world, shapeNode.Shape, q.Transform, groups);
    }

#if GODOT4_8_OR_GREATER
    // the non-allocating queries (Godot 4.8): one result object per kind of query, shared by every
    // controller and call site (overlapResult by Overlapping and SweptBisect); main thread only, and each caller reads it
    // out before its next query
    static readonly PhysicsIntersectShapeResult3D anyResult = new() { MaxIntersections = 1 };
    static readonly PhysicsIntersectShapeResult3D overlapResult = new() { MaxIntersections = OverlapResults };
    static readonly PhysicsCastMotionResult3D castResult = new();
    static readonly PhysicsGetRestInfoResult3D restResult = new();

    static bool AnyShape(World3D world, PhysicsShapeQueryParameters3D q) => world.DirectSpaceState.IntersectShapeInto(q, anyResult);
#else
    static bool AnyShape(World3D world, PhysicsShapeQueryParameters3D q)
    {
        using var found = (Godot.Collections.Array)world.DirectSpaceState.IntersectShape(q, 1);   // the underlying Array is tracked
        return found.Count > 0;
    }
#endif

    internal static bool IsController(GodotObject o) =>
        o is CharacterBody3D || o is Node n && n.HasMeta(MoveConfig.ControllerMeta);

    readonly struct Contact
    {
        public readonly float Distance;
        public readonly Vector3 Normal, FaceNormal;
        public readonly GodotObject Collider;
        public readonly bool Mesh, OneSided;
        public readonly int Shape;
        public Contact(float d, Vector3 n, GodotObject c, bool mesh, Vector3 face, int shape = -1, bool oneSided = false) { Distance = d; Normal = n; Collider = c; Mesh = mesh; FaceNormal = face; Shape = shape; OneSided = oneSided; }
    }

    // The sweeps' queries: PhysicsServer3D.BodyTestMotion on the body itself, with one parameter and one result object
    // reused. It is the one physics query whose result is not a new managed object (CastMotion returns a float[],
    // GetRestInfo a Dictionary), and it sweeps the body's own shapes against its own mask. Its first step frees a body that
    // starts inside something; the sweep reads that as a start overlap (see Sweep).
    readonly MotionTest cast = new(1);
    readonly MotionTest rest = new(1);          // the contact at a point: the motion objects differ in what each test keeps the same
    // the end test's probe (InsideSolid): up to 8 contacts, all read, so an end inside both a one-sided triangle from
    // behind and a solid shape is not decided by whichever is deepest
    readonly MotionTest endMotion = new(8);
    readonly PhysicsTestMotionResult3D motionResult = new();
    readonly Godot.Collections.Array<Rid> motionExclude = new();
    Rid motionExcluded;

    /// <summary>A motion test's parameters, each written only when it differs from the last test's: a write is an engine
    /// call, and a bisection's tests or a move's casts share all but the start.</summary>
    sealed class MotionTest
    {
        readonly PhysicsTestMotionParameters3D parameters;
        Vector3 motion;
        float margin;
        bool recoveryAsCollision;

        public MotionTest(int maxCollisions)
        {
            parameters = new() { MaxCollisions = maxCollisions };
            motion = parameters.Motion;
            margin = parameters.Margin;
            recoveryAsCollision = parameters.RecoveryAsCollision;
        }

        public Godot.Collections.Array<Rid> ExcludeBodies { set => parameters.ExcludeBodies = value; }

        public bool Run(Rid body, Vector3 at, Vector3 move, float freeMargin, bool restAtStart, PhysicsTestMotionResult3D result)
        {
            parameters.From = new Transform3D(Basis.Identity, at);
            if (move != motion) parameters.Motion = motion = move;
            if (freeMargin != margin) parameters.Margin = margin = freeMargin;
            if (restAtStart != recoveryAsCollision) parameters.RecoveryAsCollision = recoveryAsCollision = restAtStart;
            return PhysicsServer3D.BodyTestMotion(body, parameters, result);
        }
    }

    const float CastMargin = 1e-4f;             // test_body_motion's least margin (TEST_MOTION_MARGIN_MIN_VALUE)
    const float ProbeMotion = 1e-4f;            // a probe's own motion: test_body_motion divides by the motion's length
    const float OverlapTolerance = 1e-3f;       // a start or probe the test frees by more than this is inside a shape

    bool EndTest(Vector3 at, Vector3 move, float margin = CastMargin, bool restAtStart = true) =>
        endMotion.Run(bodyRid, at, move, margin, restAtStart, motionResult);

    /// <summary>True when stepping <paramref name="step"/> along <paramref name="outN"/> meets an opposing collider
    /// (normal opposing <paramref name="outN"/>, ignoring one-sided mesh back faces and start-touch contacts on the
    /// grazed surface we are stepping away from) or would leave the shifted origin overlapping one. Uses
    /// <see cref="endMotion"/> (up to 8 contacts, 0 B) so an opposite wall in a tight corridor is not hidden behind a
    /// start-touch on the grazed wall or a GJK box cast miss.</summary>
    bool GrazeBlocked(Vector3 at, Vector3 outN, float step)
    {
        if (EndTest(at, outN * step, restAtStart: false))
        {
            int n = motionResult.GetCollisionCount();
            if (n == 0) return true;
            for (int i = 0; i < n; i++)
            {
                if (motionResult.GetCollisionNormal(i).Dot(outN) >= 0) continue;
                var rid = motionResult.GetColliderRid(i);
                int shapeIdx = motionResult.GetColliderShape(i);
                var shape = PhysicsServer3D.BodyGetShape(rid, shapeIdx);
                if (IsMesh(shape) && !TwoSided(shape) &&
                    !(FaceNormal(rid, shapeIdx, motionResult.GetCollisionPoint(i), outN) is { } f && f.Dot(outN) < 0))
                    continue;
                return true;
            }
        }
        return GrazeOverlap(at + outN * step, outN);
    }

    /// <summary>0-B SAT overlap check at <paramref name="at"/> against any solid opposing <paramref name="pushDir"/>
    /// (ignoring one-sided mesh back faces and flush touches where neither total recovery nor residual contact depth
    /// exceeds tolerance).</summary>
    bool GrazeOverlap(Vector3 at, Vector3 pushDir)
    {
        var probe = pushDir * ProbeMotion;
        if (!StartedInside(EndTest(at, probe), probe, out float safeF)) return false;
        int n = motionResult.GetCollisionCount();
        if (n == 0) return true;
        var freed = motionResult.GetTravel() - probe * safeF;
        bool freedDeep = freed.LengthSquared() > OverlapTolerance * OverlapTolerance;
        for (int i = 0; i < n; i++)
        {
            if (!freedDeep && motionResult.GetCollisionDepth(i) < CastMargin) continue;
            if (motionResult.GetCollisionNormal(i).Dot(pushDir) >= 0) continue;
            var rid = motionResult.GetColliderRid(i);
            int shapeIdx = motionResult.GetColliderShape(i);
            var shape = PhysicsServer3D.BodyGetShape(rid, shapeIdx);
            if (IsMesh(shape) && !TwoSided(shape) &&
                !(FaceNormal(rid, shapeIdx, motionResult.GetCollisionPoint(i), pushDir) is { } f && f.Dot(pushDir) < 0))
                continue;
            return true;
        }
        return false;
    }

    /// <summary>The last test started inside a shape: its first step moved the body out, or it could not and the cast is
    /// stuck (safe and unsafe 0).</summary>
    bool StartedInside(bool collided, Vector3 move, out float safeF)
    {
        safeF = motionResult.GetCollisionSafeFraction();
        var freed = motionResult.GetTravel() - move * safeF;
        return freed.LengthSquared() > OverlapTolerance * OverlapTolerance ||
               collided && safeF <= 0 && motionResult.GetCollisionUnsafeFraction() <= 0;
    }

    /// <summary>The body's shape at <paramref name="at"/> is inside a shape the move from <paramref name="from"/> along
    /// <paramref name="dir"/> could not pass. The SAT test (the motion test's first step, which does not miss) tells whether it
    /// overlaps anything, and its contacts what: a shape that is not a mesh, a two-sided mesh, or a one-sided mesh triangle
    /// facing the move counts (the client's triangle sweeps cull back faces). This
    /// reads the probe's own result objects, so it allocates nothing. Where a contact is a one-sided triangle's back face
    /// the contacts cannot be used and the shape query decides (<see cref="EndSolid"/>, all the shapes there): the first
    /// step frees the shape from all it overlaps at once, so a shape in a one-sided wall from behind is pushed out of it,
    /// and down into the floor box it rests on, and the floor's contact is the one at that freed point, not at
    /// <paramref name="at"/>. The same when the test frees the shape but reports no contact (a capsule 0.02 into a mesh
    /// cube's top face, in SpawnCubeStands' bisection), or reports only contacts shallower than <see cref="CastMargin"/>.</summary>
    bool InsideSolid(Vector3 from, Vector3 at, Vector3 dir)
    {
        var probe = dir * ProbeMotion;
        if (!StartedInside(EndTest(at, probe), probe, out _)) return false;
        int n = motionResult.GetCollisionCount(), deep = 0;
        for (int i = 0; i < n; i++)
        {
            // a contact shallower than the cast's margin (a facing floor about 1e-6 deep under a shape freed from a wall
            // behind it) is the test's touch, not an overlap: alone it does not make the end solid
            if (motionResult.GetCollisionDepth(i) >= CastMargin) deep++;
            var rid = motionResult.GetColliderRid(i);
            int shapeIdx = motionResult.GetColliderShape(i);
            var shape = PhysicsServer3D.BodyGetShape(rid, shapeIdx);
            if (IsMesh(shape) && !TwoSided(shape) &&
                !(FaceNormal(rid, shapeIdx, motionResult.GetCollisionPoint(i), dir) is { } f && f.Dot(dir) < 0))
                return EndSolid(from, at, dir, out _, out _, out _);            // a back face: the contacts are the freed point's
        }
        return deep > 0 || EndSolid(from, at, dir, out _, out _, out _);
    }

    // the least gap a stop leaves off the plane it touched. Ours, not a client value (the client's minDist is the 1e-6 m least
    // move length, MinDist above); 0.1 is the value the house_wall_jump test passes with (0 fails it)
    const float MinGap = 0.1f;
    readonly System.Collections.Generic.Dictionary<Rid, bool> twoSided = new();
    Rid typeOf;                                 // the shape last asked for its type; a shape's type never changes
    bool typeIsMesh;

    bool IsMesh(Rid shape)
    {
        if (shape == typeOf) return typeIsMesh;
        typeOf = shape;
        return typeIsMesh = PhysicsServer3D.ShapeGetType(shape) == PhysicsServer3D.ShapeType.ConcavePolygon;
    }

    bool TwoSided(Rid shape)
    {
        if (twoSided.TryGetValue(shape, out bool two)) return two;
        // GodotConcavePolygonShape3D::get_data: { faces, backface_collision }
        using var data = (Godot.Collections.Dictionary)PhysicsServer3D.ShapeGetData(shape);   // perf-ok: once per shape, cached in twoSided
        two = (bool)data["backface_collision"];
        twoSided[shape] = two;
        return two;
    }

    /// <summary>
    /// NxSweepCapsuleTriangles and the other shape sweeps: the distance along <paramref name="dir"/> to the first contact of
    /// the body's shape, within <paramref name="length"/>: one motion test (PhysicsServer3D.BodyTestMotion, with its
    /// parameter and result objects kept, so a sweep allocates nothing), then the gap to the touched point is closed.
    /// A sweep that starts inside a shape passes through it, as SweepCapsuleBox's d == 0 does (CharacterController.cpp:366-374):
    /// <see cref="SweepFromInside"/>.
    /// <para>The test's cast is GodotPhysics3D's: a GJK distance test on the shape plus its motion, then a bisection. Against
    /// a large box (thousands of cm) the GJK test reports separation for a motion that passes through the box in 1-3% of
    /// casts, and the cast reports no hit: a body landing on such a floor fell through it. Every such miss found ends with
    /// the shape overlapping the box (up to 14% of casts that end near rest on a 20000 cm box), so a cast with no hit has
    /// its end tested with the SAT overlap test (the test's first step, which does not miss) and, where it overlaps
    /// something, the shape query's overlap (<see cref="InsideSolid"/>); an end inside a shape the move could not pass is
    /// bisected with the same test. A cast hit with no contact within its bracket (the GJK cast also reports a hit on a large
    /// box that is not there, and on a one-sided triangle's back face) is taken as a miss and has the same end test.
    /// STILL-OPEN: a missed cast that ends past the shape (a thin shape crossed whole) is still passed through.</para>
    /// </summary>
    Contact? Sweep(Vector3 from, Vector3 dir, float length)
    {
        if (motionExcluded != IgnoreBody)
        {
            motionExclude.Clear();
            if (IgnoreBody.IsValid) motionExclude.Add(IgnoreBody);
            cast.ExcludeBodies = motionExclude;
            rest.ExcludeBodies = motionExclude;
            endMotion.ExcludeBodies = motionExclude;
            motionExcluded = IgnoreBody;
        }
        return SweepTests(from, dir, length);
    }

    Contact? SweepTests(Vector3 from, Vector3 dir, float length)
    {
        float safe = 0, unsafeD = length;
        bool hit = false, have = false;
        Vector3 normal = default, point = default;
        Rid rid = default;
        int shapeIdx = -1;
        ulong colliderId = 0;
        if (length > 1e-7f)
        {
            var move = dir * length;
            bool collided = cast.Run(bodyRid, from, move, CastMargin, false, motionResult);
            if (StartedInside(collided, move, out float safeF))
                return PastStartControllers(from, dir, length, out var past) ? past : SweepFromInside(from, dir, length);
            if (collided && safeF < 1f)
            {
                hit = true;
                unsafeD = motionResult.GetCollisionUnsafeFraction() * length;
                safe = safeF * length;
                have = motionResult.GetCollisionCount() > 0;                    // the test's rest contact at the unsafe point
                if (have) ReadContact(0, out normal, out point, out rid, out shapeIdx, out colliderId);
            }
        }

        // the cast's miss: a move it lets through but that ends inside a solid shape (the SAT test, which does not miss),
        // bisected with the same test
        bool castHit = hit;
    endTest:
        if (!hit)
        {
            startCount = 0;                                                     // the move did not start inside a shape
            if (length <= 1e-7f || !InsideSolid(from, from + dir * length, dir)) return null;
            float lo = 0, hi = length;
            for (int i = 0; i < 16 && hi - lo > 1e-3f; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (InsideSolid(from, from + dir * mid, dir)) hi = mid; else lo = mid;
            }
            safe = lo;
            unsafeD = hi;
            hit = true;
        }

        // what is touched there, and the exact stop: the casts' collision test leaves up to ~1e-3 of the bracket, so the
        // capsule's own gap to the touched point, (segment end lowest along the contact normal) . n - radius, is closed
        // along the move (a plane closes at -dir . n per unit; an edge or vertex converges in a few steps). The rest test is
        // the test's own: its last step, the deepest contact within the margin (GetRestInfo's callback).
        float t1 = safe;
        bool found = false;
        for (int it = 0; it < 4; it++)
        {
            if (!have)
            {
                float margin = Mathf.Max(unsafeD - t1, 0) + 0.01f;
                if (rest.Run(bodyRid, from + dir * t1, dir * ProbeMotion, margin, true, motionResult) && motionResult.GetCollisionCount() > 0)
                    ReadContact(0, out normal, out point, out rid, out shapeIdx, out colliderId);
                else if (it > 0 || castHit || !TouchAt(from + dir * t1, dir, unsafeD - t1, out normal, out point, out rid, out shapeIdx, out colliderId)) break;
            }
            have = false;
            found = true;
            if (!isCapsule) break;
            var centre = from + dir * t1 + shapeLocal.Origin;
            float gap = Mathf.Min((centre + capHalf - point).Dot(normal), (centre - capHalf - point).Dot(normal)) - capRadius;
            float rate = -dir.Dot(normal);
            if (rate < 0.05f) break;
            float tn = Mathf.Clamp(t1 + gap / rate, 0, length);
            bool done = Mathf.Abs(tn - t1) < 1e-6f;
            t1 = tn;
            if (done) break;
        }
        if (!found)
        {
            if (castHit)
            {
                // a cast hit with nothing within its bracket (the GJK cast's false hit, as SweepFromInside's): its end test
                castHit = hit = have = false;
                goto endTest;
            }
            return new Contact(safe, -dir, null, false, Vector3.Zero);
        }
        return Touched(t1, normal, point, rid, shapeIdx, colliderId, dir);
    }

    /// <summary>
    /// What a capsule touches at <paramref name="at"/>, just short of an end known to be inside a solid shape (<see cref="InsideSolid"/>),
    /// where the rest test with the bracket's own margin reports nothing: the test's first step frees the shape from the margin
    /// and at map coordinates (float steps of 0.001) may free it whole, so no contact is left. A margin of one skin always
    /// leaves one. Of its contacts the nearest that opposes <paramref name="dir"/> and lies within the bracket
    /// (<paramref name="span"/>) is taken. Without it the sweep had no surface to slide along: a body sliding round the edge
    /// of a turned cube stopped there for good.
    /// </summary>
    bool TouchAt(Vector3 at, Vector3 dir, float span, out Vector3 normal, out Vector3 point, out Rid rid, out int shapeIdx, out ulong colliderId)
    {
        normal = point = default;
        rid = default;
        shapeIdx = -1;
        colliderId = 0;
        if (!isCapsule || !EndTest(at, dir * ProbeMotion, skin)) return false;
        var centre = at + shapeLocal.Origin;
        float least = Mathf.Max(span, 0) + 0.01f;
        int best = -1;
        for (int i = 0, n = motionResult.GetCollisionCount(); i < n; i++)
        {
            var nor = motionResult.GetCollisionNormal(i);
            if (nor.Dot(dir) > -1e-3f) continue;
            var pt = motionResult.GetCollisionPoint(i);
            float gap = Mathf.Abs(Mathf.Min((centre + capHalf - pt).Dot(nor), (centre - capHalf - pt).Dot(nor)) - capRadius);
            if (gap >= least) continue;
            least = gap;
            best = i;
        }
        if (best < 0) return false;
        ReadContact(best, out normal, out point, out rid, out shapeIdx, out colliderId);
        return true;
    }

    void ReadContact(int i, out Vector3 normal, out Vector3 point, out Rid rid, out int shapeIdx, out ulong colliderId)
    {
        normal = motionResult.GetCollisionNormal(i);
        point = motionResult.GetCollisionPoint(i);
        rid = motionResult.GetColliderRid(i);
        shapeIdx = motionResult.GetColliderShape(i);
        colliderId = motionResult.GetColliderId(i);
    }

    Contact Touched(float distance, Vector3 normal, Vector3 point, Rid rid, int shapeIdx, ulong colliderId, Vector3 dir)
    {
        var collider = GodotObject.InstanceFromId(colliderId);
        var shape = PhysicsServer3D.BodyGetShape(rid, shapeIdx);
        bool mesh = IsMesh(shape);
        var face = mesh ? FaceNormal(rid, shapeIdx, point, dir) ?? normal : normal;
        return new Contact(distance, normal, collider, mesh, face, shapeIdx, mesh && !TwoSided(shape));
    }

    // the other controllers' bodies a sweep started inside, left out of its tests while it runs (PastStartControllers)
    readonly Rid[] startSkip = new Rid[8];
    int startSkips;

    /// <summary>A sweep that starts inside other controllers' bodies only (an npc's capsule moved into the standing player,
    /// a mob pressing it in melee): the same sweep with those bodies left out of the motion tests and the shape query.
    /// SweepCapsuleBox's d == 0 reports no hit for a shape the sweep starts inside (CharacterController.cpp:366-374), and
    /// <see cref="SweepFromInside"/>'s cast leaves out the shapes it starts inside; a body of one shape left out is that
    /// shape left out, so the result is the same, from the motion test's own result objects: it allocates nothing, where
    /// SweepFromInside's cast and rest query allocate their results. The start contacts are the probe's (recovery as
    /// collision, as <see cref="InsideSolid"/>'s); false, with nothing changed, where one at least the cast's margin deep
    /// is not such a body (a mesh, a box, a controller of several shapes). A second run that still starts inside something
    /// takes SweepFromInside with them left out of its query.</summary>
    bool PastStartControllers(Vector3 from, Vector3 dir, float length, out Contact? contact)
    {
        contact = null;
        if (startSkips > 0) return false;                                       // already this sweep's second run
        EndTest(from, dir * ProbeMotion);
        int n = motionResult.GetCollisionCount(), k = 0;
        for (int i = 0; i < n; i++)
        {
            if (motionResult.GetCollisionDepth(i) < CastMargin) continue;      // a touch, not an overlap
            var rid = motionResult.GetColliderRid(i);
            if (PhysicsServer3D.BodyGetShapeCount(rid) != 1 || !IsController(GodotObject.InstanceFromId(motionResult.GetColliderId(i))))
                return false;
            bool seen = false;
            for (int j = 0; j < k && !seen; j++) seen = startSkip[j] == rid;
            if (seen) continue;
            if (k == startSkip.Length) return false;
            startSkip[k++] = rid;
        }
        if (k == 0) return false;
        for (int j = 0; j < k; j++) motionExclude.Add(startSkip[j]);
        cast.ExcludeBodies = motionExclude;
        rest.ExcludeBodies = motionExclude;
        endMotion.ExcludeBodies = motionExclude;
        startSkips = k;
        contact = SweepTests(from, dir, length);                                // inside something else too: SweepFromInside there
        for (int j = 0; j < k; j++) motionExclude.RemoveAt(motionExclude.Count - 1);
        cast.ExcludeBodies = motionExclude;
        rest.ExcludeBodies = motionExclude;
        endMotion.ExcludeBodies = motionExclude;
        startSkips = 0;
        return true;
    }

    /// <summary>
    /// A sweep that starts inside a shape: the shape query's cast, which leaves out the shapes it starts inside (GodotPhysics3D
    /// cast_motion skips a shape it overlaps at the start), as SweepCapsuleBox's d == 0 reports no hit. BodyTestMotion cannot
    /// leave out one shape of a body, only the whole body.
    /// A cast with no hit has its end tested as the normal path's is (<see cref="EndInside"/>), so the GJK cast's miss on a
    /// large box does not let the body through it.
    /// The controller keeps one skin off what it touches, so a move starts inside a shape after something moved into it,
    /// or after the body walked through a one-sided triangle's back face (the client's triangle sweeps cull back faces,
    /// so it is inside the triangle for a few moves).
    /// On stock 4.7.2 it allocates its results (a float[] and a Dictionary); a start inside other controllers only does not come here
    /// (<see cref="PastStartControllers"/>).
    /// STILL-OPEN, where the motion test differs from the shape query this controller used before: (1) on a one-sided mesh
    /// the motion test's first step pushes the shape out of a triangle it is behind, so a move that starts behind one is
    /// taken here, and the cast passes back faces as the client's triangle sweeps do, where the shape query's cast stopped
    /// on them; (2) on a box sloped 30 degrees a walking body crossing the crest stood up to 9 cm higher than with the
    /// shape query for 20 frames and lost its ground flag for one; which of the two the client matches is not known.
    /// </summary>
    Contact? SweepFromInside(Vector3 from, Vector3 dir, float length)
    {
        startCount = -1;
        var space = body.GetWorld3D().DirectSpaceState;
        var q = Query(body.CollisionMask, true);                                // already m_nGroups & ~m_nIgnoreGroups
        var local = shapeNode.Transform;
        float safe = 0, unsafeD = length;
        bool hit = false;
        for (int stage = 0; stage < RefineStages && unsafeD - safe > 1e-7f; stage++)
        {
            float span = unsafeD - safe;
            q.Transform = new Transform3D(Basis.Identity, from + dir * safe) * local;
            q.Motion = dir * span;
#if GODOT4_8_OR_GREATER
            if (!space.CastMotionInto(q, castResult)) break;                   // false: no hit or a safe fraction of 1
            hit = true;
            unsafeD = safe + castResult.UnsafeFraction * span;
            safe += castResult.SafeFraction * span;
#else
            var r = space.CastMotion(q);                                        // perf-ok: start-overlap path only
            if (r.Length < 2 || r[0] >= 1f) break;
            hit = true;
            unsafeD = safe + r[1] * span;
            safe += r[0] * span;
#endif
        }
        if (!hit) return EndInside(from, dir, length);
        float t = safe;
        bool touched = false;
        Vector3 normal = default, point = default;
        Rid rid = default;
        int shapeIdx = 0;
        ulong id = 0;
        for (int it = 0; it < 4; it++)
        {
            q.Transform = new Transform3D(Basis.Identity, from + dir * t) * local;
            q.Motion = Vector3.Zero;
            q.Margin = Mathf.Max(unsafeD - t, 0) + 0.01f;
            if (!RestInfo(space, q, ref normal, ref point, ref rid, ref shapeIdx, ref id)) break;
            // GetRestInfo returns the single deepest contact at the point, so a shape the sweep already started inside
            // (e.g. a ladder's own segment, 5 deep) masks the newly entered shape at unsafeD (~0.01 deep): drop it and
            // let EndInside locate the entered shape / triangle and compute its contact normal instead.
            if (StartedInShape(from, rid, shapeIdx)) { touched = false; break; }
            touched = true;
            if (shapeNode.Shape is not CapsuleShape3D cap) break;
            var n0 = normal;
            var p0 = point;
            var centre = from + dir * t + local.Origin;
            var half = local.Basis.Y.Normalized() * (cap.Height / 2 - cap.Radius);
            float gap = Mathf.Min((centre + half - p0).Dot(n0), (centre - half - p0).Dot(n0)) - cap.Radius;
            float rate = -dir.Dot(n0);
            if (rate < 0.05f) break;
            float tn = Mathf.Clamp(t + gap / rate, 0, length);
            bool done = Mathf.Abs(tn - t) < 1e-6f;
            t = tn;
            if (done) break;
        }
        if (!touched)
            // When RestInfo dropped a start-overlapping shape, check the cast's unsafeD first before the full move
            return EndInside(from, dir, Mathf.Min(unsafeD + 0.01f, length)) ?? EndInside(from, dir, length);
        if (EndInside(from, dir, t) is { } entered) return entered;
        return Touched(t, normal, point, rid, shapeIdx, id, dir);
    }

    /// <summary>get_rest_info's contact, its fields copied out; false, with nothing changed, where the shape touches nothing.</summary>
    static bool RestInfo(PhysicsDirectSpaceState3D space, PhysicsShapeQueryParameters3D q, ref Vector3 normal, ref Vector3 point,
        ref Rid rid, ref int shapeIdx, ref ulong id)
    {
#if GODOT4_8_OR_GREATER
        if (!space.GetRestInfoInto(q, restResult)) return false;
        normal = restResult.Normal;
        point = restResult.Point;
        rid = restResult.ColliderRid;
        shapeIdx = restResult.ColliderShape;
        id = restResult.ColliderId;
#else
        using var info = space.GetRestInfo(q);                                  // perf-ok: start-overlap path only
        if (info.Count == 0) return false;
        normal = (Vector3)info[PhysicsKeys.Normal];
        point = (Vector3)info[PhysicsKeys.Point];
        rid = (Rid)info[PhysicsKeys.Rid];
        shapeIdx = (int)info[PhysicsKeys.Shape];
        id = (ulong)info[PhysicsKeys.ColliderId];
#endif
        return true;
    }

    /// <summary>
    /// <see cref="SweepFromInside"/>'s cast reported no hit: its end tested as the normal path's is (<see cref="Sweep"/>),
    /// bisected with the same test. The motion test's probe cannot be used here: its first step frees the shape from the
    /// shape it starts inside as well, and a body deep in a one-sided wall is pushed out of a floor box it ends in too. So the
    /// shape query's overlap is taken (the shapes the body's shape overlaps there), as the cast sees them: a shape that is
    /// not a mesh counts unless the sweep started inside it (SweepCapsuleBox d == 0, CharacterController.cpp:366-374); a mesh
    /// counts by its triangles, one the capsule overlaps there that faces the move (either side on a two-sided mesh) and
    /// that it did not overlap at the start. The stop is the last free point of the bisection (within 1e-3).
    /// STILL-OPEN: a triangle facing the move that the sweep starts inside passes, as the cast's skip of the whole shape
    /// does; what NxSweepCapsuleTriangles reports there is not ported. A shape that is neither a mesh nor a box stops the
    /// move with the reversed move as its normal.
    /// </summary>
    Contact? EndInside(Vector3 from, Vector3 dir, float length)
    {
        if (length <= 1e-7f) return null;
        // startCount is reset by SweepFromInside (reused across RestInfo's start-overlap check and both EndInside calls
        // for the same from); each shape query makes an Array and a Dictionary per shape on stock 4.7.2, so the steps test
        // the shapes found over the whole move in managed code (SweptBisect) and the stop takes the engine's query once more
        if (!EndSolid(from, from + dir * length, dir, out int w, out var face, out int triIdx)) return null;
        float lo = 0, hi = length;
        Rid rid;
        int shapeIdx;
        ulong id;
        if (SweptBisect(from, dir, ref lo, ref hi) && (hi == length || EndSolid(from, from + dir * hi, dir, out w, out face, out triIdx)))
        {
            rid = endRid[w];
            shapeIdx = endShape[w];
            id = endId[w];
        }
        else
        {
            // a shape the managed steps do not test, or the query disagrees at the stop: a shape query per step
            lo = 0;
            hi = length;
            EndSolid(from, from + dir * length, dir, out w, out face, out triIdx);
            rid = endRid[w];
            shapeIdx = endShape[w];
            id = endId[w];
            for (int i = 0; i < 16 && hi - lo > 1e-3f; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (EndSolid(from, from + dir * mid, dir, out w, out var f, out int ti))
                {
                    hi = mid;
                    rid = endRid[w];
                    shapeIdx = endShape[w];
                    id = endId[w];
                    face = f;
                    triIdx = ti;
                }
                else lo = mid;
            }
        }
        var collider = GodotObject.InstanceFromId(id);
        var shape = PhysicsServer3D.BodyGetShape(rid, shapeIdx);
        bool mesh = IsMesh(shape);
        // Contact normal at the last free point lo (PhysX 2.8.4 NxSweepCapsuleTriangles / SweepCapsuleBox): points from the
        // closest point on the entered triangle or box to the capsule axis, so an edge hit deflects the capsule around the
        // edge (CollisionResponse, CharacterController.cpp:28-53) instead of stalling on the flat face normal. FaceNormal
        // keeps the triangle's geometric normal for the slope test (CharacterController.cpp:914).
        var normal = mesh ? TriangleContactNormal(rid, shapeIdx, triIdx, from + dir * lo, face)
                          : BoxContactNormal(rid, shapeIdx, from + dir * lo, from + dir * hi, dir);
        return new Contact(lo, normal, collider, mesh, mesh ? face : normal, shapeIdx, mesh && !TwoSided(shape));
    }

    const int OverlapResults = 16;
    readonly Rid[] startRid = new Rid[OverlapResults], endRid = new Rid[OverlapResults];
    readonly int[] startShape = new int[OverlapResults], endShape = new int[OverlapResults];
    readonly ulong[] endId = new ulong[OverlapResults];
    int startCount;

    /// <summary>The shapes the body's shape overlaps with the body at <paramref name="at"/> (the shape query, the sweep's
    /// groups), into the given arrays; the count.</summary>
    int Overlapping(Vector3 at, Rid[] rids, int[] shapes, ulong[] ids)
    {
        var q = Query(body.CollisionMask, true);
        q.Transform = new Transform3D(Basis.Identity, at) * shapeNode.Transform;
        // on stock 4.7.2 a new Array of Dictionaries per call: only on the start-overlap path (EndInside) and in InsideSolid when a probe
        // contact is a one-sided triangle's back face, or the probe frees the shape without a contact. The probe's own
        // contacts (16, recovery as collision) are not this set: they miss shapes the query finds and add shapes only
        // within the margin, and EndSolid decided on them differs from this in a third of its calls inside a wall on a
        // 53,248-triangle mesh and a fifth of movement_sync's
#if GODOT4_8_OR_GREATER
        body.GetWorld3D().DirectSpaceState.IntersectShapeInto(q, overlapResult);
        int n = overlapResult.GetIntersectionCount();
        for (int i = 0; i < n; i++)
        {
            rids[i] = overlapResult.GetColliderRid(i);
            shapes[i] = overlapResult.GetColliderShape(i);
            if (ids != null) ids[i] = overlapResult.GetColliderId(i);
        }
#else
        var found = body.GetWorld3D().DirectSpaceState.IntersectShape(q, OverlapResults);   // perf-ok: see above
        using var tracked = (Godot.Collections.Array)found;                    // the underlying Array is tracked
        int n = System.Math.Min(found.Count, OverlapResults);
        for (int i = 0; i < n; i++)
        {
            using var d = found[i];
            rids[i] = (Rid)d[PhysicsKeys.Rid];
            shapes[i] = (int)d[PhysicsKeys.Shape];
            if (ids != null) ids[i] = (ulong)d[PhysicsKeys.ColliderId];
        }
#endif
        return n;
    }

    bool StartedInShape(Vector3 from, Rid rid, int shapeIdx)
    {
        if (startCount < 0) startCount = Overlapping(from, startRid, startShape, null);
        for (int k = 0; k < startCount; k++)
            if (startRid[k] == rid && startShape[k] == shapeIdx) return true;
        return false;
    }

    /// <summary>See <see cref="EndInside"/>: the body at <paramref name="at"/> is in a shape the sweep from
    /// <paramref name="from"/> along <paramref name="dir"/> could not pass; <paramref name="which"/> is its overlap index,
    /// <paramref name="face"/> the counted triangle's normal facing the move, <paramref name="triIdx"/> its index in the
    /// shape's <see cref="FaceGrid"/> (-1 for a non-mesh).</summary>
    bool EndSolid(Vector3 from, Vector3 at, Vector3 dir, out int which, out Vector3 face, out int triIdx)
    {
        which = -1;
        face = default;
        triIdx = -1;
        int n = Overlapping(at, endRid, endShape, endId);
        for (int i = 0; i < n; i++)
        {
            var rid = endRid[i];
            int shapeIdx = endShape[i];
            var shape = PhysicsServer3D.BodyGetShape(rid, shapeIdx);
            if (!IsMesh(shape))
            {
                if (StartedInShape(from, rid, shapeIdx)) continue;
            }
            else if (!TriangleEntered(rid, shapeIdx, TwoSided(shape), from, at, dir, out face, out triIdx)) continue;
            which = i;
            return true;
        }
        return false;
    }

    readonly Rid[] sweptRid = new Rid[OverlapResults];
    readonly int[] sweptShape = new int[OverlapResults];
    readonly bool[] sweptMesh = new bool[OverlapResults], sweptTwoSided = new bool[OverlapResults];
    readonly Transform3D[] sweptBox = new Transform3D[OverlapResults];      // a box's world transform, as the query has it
    readonly Vector3[] sweptHalf = new Vector3[OverlapResults];
    readonly BoxShape3D sweptBounds = new();

    /// <summary>
    /// <see cref="EndInside"/>'s bisection of [<paramref name="lo"/>, <paramref name="hi"/>] with <see cref="EndSolid"/>'s
    /// test made in managed code: one shape query with a box over the capsule's whole move lists every shape it can
    /// overlap on the way, and each step tests those as EndSolid does with the same start set: a mesh by
    /// <see cref="TriangleEntered"/>, a box by the physics engine's own capsule test (<see cref="BoxCapsuleOverlap"/>).
    /// The caller takes the query again at the stop for the shape it reports first. False, with nothing changed, where a
    /// listed shape is neither a mesh nor a box, the list is full or the body's shape is not a capsule: the caller bisects
    /// with the query.
    /// </summary>
    bool SweptBisect(Vector3 from, Vector3 dir, ref float lo, ref float hi)
    {
        if (shapeNode.Shape is not CapsuleShape3D cap) return false;
        // the capsule's box (GodotCapsuleShape3D::get_aabb) at both ends of the move, as Overlapping places it
        var local = new Aabb(new Vector3(-cap.Radius, -cap.Height * 0.5f, -cap.Radius), new Vector3(cap.Radius * 2, cap.Height, cap.Radius * 2));
        var bounds = (new Transform3D(Basis.Identity, from) * shapeNode.Transform * local)
            .Merge(new Transform3D(Basis.Identity, from + dir * hi) * shapeNode.Transform * local).Grow(0.01f);
        sweptBounds.Size = bounds.Size;
        var q = Query(body.CollisionMask, true);
        q.Shape = sweptBounds;                                                  // Query() puts the body's shape back
        q.Transform = new Transform3D(Basis.Identity, bounds.GetCenter());
#if GODOT4_8_OR_GREATER
        body.GetWorld3D().DirectSpaceState.IntersectShapeInto(q, overlapResult);
        int n = overlapResult.GetIntersectionCount();
#else
        var found = body.GetWorld3D().DirectSpaceState.IntersectShape(q, OverlapResults);   // perf-ok: once per EndInside
        using var tracked = (Godot.Collections.Array)found;                    // the underlying Array is tracked
        int n = found.Count;
#endif
        if (n >= OverlapResults) return false;
        for (int i = 0; i < n; i++)
        {
#if GODOT4_8_OR_GREATER
            var rid = overlapResult.GetColliderRid(i);
            int shapeIdx = overlapResult.GetColliderShape(i);
#else
            using var d = found[i];
            var rid = (Rid)d[PhysicsKeys.Rid];
            int shapeIdx = (int)d[PhysicsKeys.Shape];
#endif
            var shape = PhysicsServer3D.BodyGetShape(rid, shapeIdx);
            sweptRid[i] = rid;
            sweptShape[i] = shapeIdx;
            sweptMesh[i] = IsMesh(shape);
            if (sweptMesh[i]) sweptTwoSided[i] = TwoSided(shape);
            else if (!BoxOf(rid, shapeIdx, out sweptBox[i], out sweptHalf[i])) return false;
        }
        for (int i = 0; i < 16 && hi - lo > 1e-3f; i++)
        {
            float mid = (lo + hi) * 0.5f;
            if (SweptSolid(from, from + dir * mid, dir, n, cap.Height, cap.Radius)) hi = mid;
            else lo = mid;
        }
        return true;
    }

    /// <summary><see cref="EndSolid"/>'s answer from <see cref="SweptBisect"/>'s list: the body at <paramref name="at"/> is
    /// in a listed shape the sweep from <paramref name="from"/> could not pass.</summary>
    bool SweptSolid(Vector3 from, Vector3 at, Vector3 dir, int n, float height, float radius)
    {
        var xf = new Transform3D(Basis.Identity, at) * shapeNode.Transform;    // Overlapping's query transform
        for (int i = 0; i < n; i++)
        {
            if (sweptMesh[i])
            {
                if (TriangleEntered(sweptRid[i], sweptShape[i], sweptTwoSided[i], from, at, dir, out _, out _)) return true;
                continue;
            }
            if (!BoxCapsuleOverlap(sweptBox[i], sweptHalf[i], xf, height, radius)) continue;
            if (!StartedInShape(from, sweptRid[i], sweptShape[i])) return true;
        }
        return false;
    }

    /// <summary>A box shape's world transform and half extents; false for another shape.</summary>
    static bool BoxOf(Rid rid, int shapeIdx, out Transform3D xf, out Vector3 half)
    {
        xf = default;
        half = default;
        var shape = PhysicsServer3D.BodyGetShape(rid, shapeIdx);
        if (PhysicsServer3D.ShapeGetType(shape) != PhysicsServer3D.ShapeType.Box) return false;
        half = (Vector3)PhysicsServer3D.ShapeGetData(shape);                    // GodotBoxShape3D::get_data: half extents
        using var state = PhysicsServer3D.BodyGetState(rid, PhysicsServer3D.BodyState.Transform);   // a tracked Variant
        xf = (Transform3D)state * PhysicsServer3D.BodyGetShapeTransform(rid, shapeIdx);
        return true;
    }

    /// <summary>
    /// The shape query's answer for a capsule against a box: GodotPhysics3D's separating axis test
    /// (godot_collision_solver_3d_sat.cpp _collision_box_capsule, no margin) with its axes, its float and double steps and
    /// its order. Its corner axes are taken from the world origin, not from the capsule's axis, so near a box's corner or
    /// edge it reports an overlap the shapes' distance does not have; an exact distance test differs from the query there.
    /// </summary>
    internal static bool BoxCapsuleOverlap(in Transform3D box, Vector3 half, in Transform3D capsule, float height, float radius)
    {
        var bb = box.Basis;
        for (int i = 0; i < 3; i++)
            if (!SatAxis(bb[i].Normalized(), box, half, capsule, height, radius)) return false;
        var cyl = capsule.Basis.Y.Normalized();
        for (int i = 0; i < 3; i++)
        {
            var axis = bb[i].Cross(cyl);
            if (ZeroApprox(axis.LengthSquared())) continue;
            if (!SatAxis(axis.Normalized(), box, half, capsule, height, radius)) return false;
        }
        for (int i = 0; i < 2; i++)
            for (int j = 0; j < 2; j++)
                for (int k = 0; k < 2; k++)
                {
                    var he = new Vector3(half.X * (i * 2 - 1), half.Y * (j * 2 - 1), half.Z * (k * 2 - 1));
                    var point = box.Origin;
                    for (int l = 0; l < 3; l++) point += bb[l] * he[l];
                    var axis = (point - cyl * cyl.Dot(point)).Normalized();     // Plane(cyl_axis).project(point)
                    if (!SatAxis(axis, box, half, capsule, height, radius)) return false;
                }
        var capsuleAxis = capsule.Basis.Y * (float)(height * 0.5 - radius);
        for (int i = 0; i < 2; i++)
        {
            var sphere = capsule.Origin + (i == 0 ? capsuleAxis : -capsuleAxis);
            var c = sphere * box;                                               // xform_inv
            var cpoint = box * new Vector3(c.X < 0 ? -half.X : half.X, c.Y < 0 ? -half.Y : half.Y, c.Z < 0 ? -half.Z : half.Z);
            var pointAxis = (sphere - cpoint).Normalized();
            if (!SatAxis(pointAxis, box, half, capsule, height, radius)) return false;
            for (int j = 0; j < 3; j++)
                if (!SatAxis(pointAxis.Cross(bb[j]).Cross(bb[j]).Normalized(), box, half, capsule, height, radius)) return false;
        }
        return true;
    }

    static bool ZeroApprox(float v) => Mathf.Abs(v) < (float)0.00001;  // Math::is_zero_approx, CMP_EPSILON

    /// <summary>SeparatorAxisTest::test_axis without margin: false where <paramref name="axis"/> separates the shapes.</summary>
    static bool SatAxis(Vector3 axis, in Transform3D box, Vector3 half, in Transform3D capsule, float height, float radius)
    {
        if (ZeroApprox(axis.X) && ZeroApprox(axis.Y) && ZeroApprox(axis.Z)) axis = new Vector3(0, 1, 0);
        // GodotBoxShape3D::project_range
        float length = (axis * box.Basis).Abs().Dot(half);
        float distance = axis.Dot(box.Origin);
        float minA = distance - length, maxA = distance + length;
        // GodotCapsuleShape3D::project_range
        var n = (axis * capsule.Basis).Normalized();
        float h = (float)(height * 0.5 - radius);
        n *= radius;
        n.Y += n.Y > 0 ? h : -h;
        float maxB = axis.Dot(capsule * n), minB = axis.Dot(capsule * -n);
        // the engine's 0.5 is a double
        minB = (float)(minB - (maxA - minA) * 0.5);
        maxB = (float)(maxB + (maxA - minA) * 0.5);
        minB = (float)(minB - (minA + maxA) * 0.5);
        maxB = (float)(maxB - (minA + maxA) * 0.5);
        return !(minB > 0 || maxB < 0);
    }

    /// <summary>A triangle of the mesh shape that the body's capsule overlaps at <paramref name="at"/> and not at
    /// <paramref name="from"/>, facing the move (or either side when <paramref name="twoSided"/>); its normal facing the
    /// move and its index in the shape's <see cref="FaceGrid"/>.</summary>
    bool TriangleEntered(Rid rid, int shapeIdx, bool twoSided, Vector3 from, Vector3 at, Vector3 dir, out Vector3 face, out int triIdx)
    {
        face = default;
        triIdx = -1;
        var local = shapeNode.Transform;
        float r = 0, halfLen = 0;
        if (shapeNode.Shape is CapsuleShape3D cap) { r = cap.Radius; halfLen = cap.Height / 2 - cap.Radius; }
        var axis = local.Basis.Y.Normalized() * halfLen;
        Vector3 e0 = at + local.Origin - axis, e1 = at + local.Origin + axis;
        Vector3 s0 = from + local.Origin - axis, s1 = from + local.Origin + axis;
        var lo = e0.Min(e1) - Vector3.One * r;
        var hi = e0.Max(e1) + Vector3.One * r;
        // the first such triangle in the shape's order: the cells' lists are in that order, a cell stops at the best so far
        var g = Faces(rid, shapeIdx);
        var faces = g.Faces;
        int bestT = int.MaxValue;
        g.Range(lo, hi, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1);
        for (int z = z0; z <= z1; z++)
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int cell = g.CellIndex(x, y, z);
                    for (int k = g.CellStart[cell], end = g.CellStart[cell + 1]; k < end; k++)
                    {
                        int t = g.Tris[k], f = t * 3;
                        if (t >= bestT) break;
                        Vector3 a = faces[f], b = faces[f + 1], c = faces[f + 2];
                        if (Mathf.Max(a.X, Mathf.Max(b.X, c.X)) < lo.X || Mathf.Min(a.X, Mathf.Min(b.X, c.X)) > hi.X ||
                            Mathf.Max(a.Y, Mathf.Max(b.Y, c.Y)) < lo.Y || Mathf.Min(a.Y, Mathf.Min(b.Y, c.Y)) > hi.Y ||
                            Mathf.Max(a.Z, Mathf.Max(b.Z, c.Z)) < lo.Z || Mathf.Min(a.Z, Mathf.Min(b.Z, c.Z)) > hi.Z)
                            continue;
                        var n = g.Normals[t];                                   // the shape holds (v0, v2, v1)
                        if (n == Vector3.Zero) continue;
                        if (n.Dot(dir) >= 0)
                        {
                            if (!twoSided) continue;
                            n = -n;
                        }
                        if (SegmentTriangleDistanceSq(e0, e1, a, b, c, n) >= r * r) continue;
                        if (SegmentTriangleDistanceSq(s0, s1, a, b, c, n) < r * r) continue;
                        bestT = t;
                        face = n;
                        break;
                    }
                }
        if (bestT == int.MaxValue) return false;
        triIdx = bestT;
        return true;
    }

    /// <summary>Contact normal from triangle <paramref name="triIdx"/> to the body's capsule at <paramref name="at"/>
    /// (the last free point before contact): points along the shortest segment from the triangle to the capsule axis,
    /// matching NxSweepCapsuleTriangles on edges and vertices; falls back to <paramref name="face"/> when degenerate.</summary>
    Vector3 TriangleContactNormal(Rid rid, int shapeIdx, int triIdx, Vector3 at, Vector3 face)
    {
        if (triIdx < 0 || shapeNode.Shape is not CapsuleShape3D cap) return face;
        var local = shapeNode.Transform;
        var axis = local.Basis.Y.Normalized() * (cap.Height / 2 - cap.Radius);
        Vector3 p = at + local.Origin - axis, q = at + local.Origin + axis;
        var faces = Faces(rid, shapeIdx).Faces;
        int f = triIdx * 3;
        SegmentTriangleClosest(p, q, faces[f], faces[f + 1], faces[f + 2], out var pSeg, out var pTri);
        var d = pSeg - pTri;
        return d.LengthSquared() > 1e-10f ? d.Normalized() : face;
    }

    /// <summary>Contact normal from a box shape to the body's capsule at <paramref name="at"/> (last free point);
    /// falls back to <see cref="BoxNormal"/> at <paramref name="hitAt"/> when overlapping or not a capsule/box.</summary>
    Vector3 BoxContactNormal(Rid rid, int shapeIdx, Vector3 at, Vector3 hitAt, Vector3 dir)
    {
        if (shapeNode.Shape is not CapsuleShape3D cap || !BoxOf(rid, shapeIdx, out var xf, out var he))
            return BoxNormal(rid, shapeIdx, hitAt + shapeNode.Transform.Origin, dir);
        var local = shapeNode.Transform;
        var axis = local.Basis.Y.Normalized() * (cap.Height / 2 - cap.Radius);
        var inv = xf.AffineInverse();
        Vector3 p0 = inv * (at + local.Origin - axis), p1 = inv * (at + local.Origin + axis);
        // Sample the capsule axis segment in box-local space to find the closest pair (convex on convex: 1D unimodal)
        float loT = 0, hiT = 1;
        for (int it = 0; it < 12; it++)
        {
            float m1 = loT + (hiT - loT) * (1f / 3f), m2 = hiT - (hiT - loT) * (1f / 3f);
            Vector3 q1 = p0.Lerp(p1, m1), q2 = p0.Lerp(p1, m2);
            if (q1.DistanceSquaredTo(q1.Clamp(-he, he)) < q2.DistanceSquaredTo(q2.Clamp(-he, he))) hiT = m2; else loT = m1;
        }
        Vector3 pBest = p0.Lerp(p1, (loT + hiT) * 0.5f);
        float dBest = pBest.DistanceSquaredTo(pBest.Clamp(-he, he));
        float d0 = p0.DistanceSquaredTo(p0.Clamp(-he, he));
        if (d0 <= dBest) { dBest = d0; pBest = p0; }
        float d1 = p1.DistanceSquaredTo(p1.Clamp(-he, he));
        if (d1 < dBest) pBest = p1;
        Vector3 diff = pBest - pBest.Clamp(-he, he);
        if (diff.LengthSquared() <= 1e-10f) return BoxNormal(rid, shapeIdx, hitAt + local.Origin, dir);
        return (xf.Basis * diff).Normalized();
    }

    static void SegmentTriangleClosest(Vector3 p, Vector3 q, Vector3 a, Vector3 b, Vector3 c, out Vector3 bestSeg, out Vector3 bestTri)
    {
        bestTri = ClosestOnTriangle(p, a, b, c);
        bestSeg = p;
        float bestD = p.DistanceSquaredTo(bestTri);

        var tq = ClosestOnTriangle(q, a, b, c);
        float dq = q.DistanceSquaredTo(tq);
        if (dq < bestD) { bestD = dq; bestSeg = q; bestTri = tq; }

        float de = SegmentSegmentClosest(p, q, a, b, out var s1, out var t1);
        if (de < bestD) { bestD = de; bestSeg = s1; bestTri = t1; }
        de = SegmentSegmentClosest(p, q, b, c, out s1, out t1);
        if (de < bestD) { bestD = de; bestSeg = s1; bestTri = t1; }
        de = SegmentSegmentClosest(p, q, c, a, out s1, out t1);
        if (de < bestD) { bestSeg = s1; bestTri = t1; }
    }

    static float SegmentSegmentClosest(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out Vector3 c1, out Vector3 c2)
    {
        Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
        float a = d1.Dot(d1), e = d2.Dot(d2), f = d2.Dot(r), s, t;
        if (a <= 1e-12f && e <= 1e-12f) { c1 = p1; c2 = p2; return r.Dot(r); }
        if (a <= 1e-12f) { s = 0; t = Mathf.Clamp(f / e, 0, 1); }
        else
        {
            float c = d1.Dot(r);
            if (e <= 1e-12f) { t = 0; s = Mathf.Clamp(-c / a, 0, 1); }
            else
            {
                float b = d1.Dot(d2), denom = a * e - b * b;
                s = denom != 0 ? Mathf.Clamp((b * f - c * e) / denom, 0, 1) : 0;
                t = (b * s + f) / e;
                if (t < 0) { t = 0; s = Mathf.Clamp(-c / a, 0, 1); }
                else if (t > 1) { t = 1; s = Mathf.Clamp((b - c) / a, 0, 1); }
            }
        }
        c1 = p1 + d1 * s;
        c2 = p2 + d2 * t;
        return c1.DistanceSquaredTo(c2);
    }

    /// <summary>The face normal of a box shape on the side of <paramref name="p"/>; the reversed move for another shape.</summary>
    static Vector3 BoxNormal(Rid rid, int shapeIdx, Vector3 p, Vector3 dir)
    {
        if (!BoxOf(rid, shapeIdx, out var xf, out var he)) return -dir;
        var l = xf.AffineInverse() * p;
        int k = 0;
        float best = -1;
        for (int i = 0; i < 3; i++)
        {
            float v = he[i] > 0 ? Mathf.Abs(l[i]) / he[i] : 0;
            if (v > best) { best = v; k = i; }
        }
        var axis = Vector3.Zero;
        axis[k] = l[k] < 0 ? -1 : 1;
        return (xf.Basis * axis).Normalized();
    }

    static float SegmentTriangleDistanceSq(Vector3 p, Vector3 q, Vector3 a, Vector3 b, Vector3 c, Vector3 n)
    {
        float dp = (p - a).Dot(n), dq = (q - a).Dot(n);
        if (dp * dq <= 0 && dp != dq)
        {
            var x = p + (q - p) * (dp / (dp - dq));
            if (ClosestOnTriangle(x, a, b, c).DistanceSquaredTo(x) < 1e-8f) return 0;
        }
        float best = Mathf.Min(ClosestOnTriangle(p, a, b, c).DistanceSquaredTo(p), ClosestOnTriangle(q, a, b, c).DistanceSquaredTo(q));
        best = Mathf.Min(best, SegmentSegmentDistanceSq(p, q, a, b));
        best = Mathf.Min(best, SegmentSegmentDistanceSq(p, q, b, c));
        return Mathf.Min(best, SegmentSegmentDistanceSq(p, q, c, a));
    }

    static float SegmentSegmentDistanceSq(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
    {
        // Ericson, Real-Time Collision Detection 5.1.9
        Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
        float a = d1.Dot(d1), e = d2.Dot(d2), f = d2.Dot(r), s, t;
        if (a <= 1e-12f && e <= 1e-12f) return r.Dot(r);
        if (a <= 1e-12f) { s = 0; t = Mathf.Clamp(f / e, 0, 1); }
        else
        {
            float c = d1.Dot(r);
            if (e <= 1e-12f) { t = 0; s = Mathf.Clamp(-c / a, 0, 1); }
            else
            {
                float b = d1.Dot(d2), denom = a * e - b * b;
                s = denom != 0 ? Mathf.Clamp((b * f - c * e) / denom, 0, 1) : 0;
                t = (b * s + f) / e;
                if (t < 0) { t = 0; s = Mathf.Clamp(-c / a, 0, 1); }
                else if (t > 1) { t = 1; s = Mathf.Clamp((b - c) / a, 0, 1); }
            }
        }
        return (p1 + d1 * s).DistanceSquaredTo(p2 + d2 * t);
    }

    /// <summary>
    /// mTouched.normal(): the touched triangle's own normal, (v1 - v0) x (v2 - v0). Where the contact is shared by several
    /// triangles (an edge or a vertex) the one most opposed to the sweep is taken. The candidates are the triangles of the
    /// point's cell in the shape's <see cref="FaceGrid"/>, in the shape's order, so the pick is the full scan's.
    /// </summary>
    Vector3? FaceNormal(Rid rid, int shapeIdx, Vector3 point, Vector3 dir)
    {
        var g = Faces(rid, shapeIdx);
        int cell = g.Cell(point);
        if (cell < 0) return null;
        var faces = g.Faces;
        Vector3? best = null;
        float bestDot = float.MaxValue;
        for (int k = g.CellStart[cell], end = g.CellStart[cell + 1]; k < end; k++)
        {
            int t = g.Tris[k], f = t * 3;
            Vector3 a = faces[f], b = faces[f + 1], c = faces[f + 2];
            if (point.X < Mathf.Min(a.X, Mathf.Min(b.X, c.X)) - FaceEps || point.X > Mathf.Max(a.X, Mathf.Max(b.X, c.X)) + FaceEps ||
                point.Y < Mathf.Min(a.Y, Mathf.Min(b.Y, c.Y)) - FaceEps || point.Y > Mathf.Max(a.Y, Mathf.Max(b.Y, c.Y)) + FaceEps ||
                point.Z < Mathf.Min(a.Z, Mathf.Min(b.Z, c.Z)) - FaceEps || point.Z > Mathf.Max(a.Z, Mathf.Max(b.Z, c.Z)) + FaceEps)
                continue;
            var n = g.Normals[t];
            if (n == Vector3.Zero) continue;
            if (ClosestOnTriangle(point, a, b, c).DistanceTo(point) > FaceEps) continue;
            float d = n.Dot(dir);
            if (d < bestDot) { bestDot = d; best = n; }
        }
        return best;
    }

    const float FaceEps = 0.01f;                // a contact point's distance to its triangle

    /// <summary>
    /// A mesh shape's triangles in world space with a uniform grid over them: each cell lists, in the shape's order, the
    /// triangles whose box grown by <see cref="FaceEps"/> meets it, so a contact point reads one cell and a capsule box the
    /// cells it meets instead of every face.
    /// </summary>
    internal sealed class FaceGrid
    {
        public Vector3[] Faces, Normals;        // three corners per triangle as the shape holds them (v0, v2, v1); its unit normal or zero
        public int[] CellStart, Tris;
        Vector3 min;
        float inv;
        int nx, ny, nz;

        public FaceGrid(Vector3[] faces)
        {
            Faces = faces;
            int tris = faces.Length / 3;
            Normals = new Vector3[tris];
            var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var hi = -lo;
            float size = 0;
            for (int t = 0; t < tris; t++)
            {
                Vector3 a = faces[t * 3], b = faces[t * 3 + 1], c = faces[t * 3 + 2];
                var n = (c - a).Cross(b - a);
                Normals[t] = n.LengthSquared() < 1e-12f ? Vector3.Zero : n.Normalized();
                var tl = a.Min(b).Min(c); var th = a.Max(b).Max(c);
                lo = lo.Min(tl); hi = hi.Max(th);
                var e = th - tl;
                size += Mathf.Max(e.X, Mathf.Max(e.Y, e.Z));
            }
            if (tris == 0) { lo = hi = Vector3.Zero; }
            min = lo - Vector3.One * FaceEps;
            var ext = hi + Vector3.One * FaceEps - min;
            // cells about twice a mean triangle's size, at most 4 cells per triangle
            float cell = Mathf.Max(2f * size / Mathf.Max(tris, 1), 1f);
            while (true)
            {
                nx = Math.Max(1, (int)Mathf.Ceil(ext.X / cell)); ny = Math.Max(1, (int)Mathf.Ceil(ext.Y / cell)); nz = Math.Max(1, (int)Mathf.Ceil(ext.Z / cell));
                if ((long)nx * ny * nz <= 4L * tris + 64) break;
                cell *= 1.25f;
            }
            inv = 1f / cell;
            CellStart = new int[nx * ny * nz + 1];
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 1)
                {
                    for (int i = 1; i < CellStart.Length; i++) CellStart[i] += CellStart[i - 1];
                    Tris = new int[CellStart[^1]];
                    for (int i = CellStart.Length - 1; i > 0; i--) CellStart[i] = CellStart[i - 1];
                    CellStart[0] = 0;
                }
                for (int t = 0; t < tris; t++)
                {
                    Vector3 a = faces[t * 3], b = faces[t * 3 + 1], c = faces[t * 3 + 2];
                    Index(a.Min(b).Min(c) - Vector3.One * FaceEps, out int x0, out int y0, out int z0);
                    Index(a.Max(b).Max(c) + Vector3.One * FaceEps, out int x1, out int y1, out int z1);
                    for (int z = z0; z <= z1; z++)
                        for (int y = y0; y <= y1; y++)
                            for (int x = x0; x <= x1; x++)
                            {
                                int i = (z * ny + y) * nx + x;
                                if (pass == 0) CellStart[i + 1]++;
                                else Tris[CellStart[i + 1]++] = t;
                            }
                }
            }
        }

        /// <summary>The cells a box meets, clamped to the grid (a triangle box meeting it is listed in one of them).</summary>
        public void Range(Vector3 lo, Vector3 hi, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1)
        {
            Index(lo, out x0, out y0, out z0);
            Index(hi, out x1, out y1, out z1);
        }

        public int CellIndex(int x, int y, int z) => (z * ny + y) * nx + x;

        void Index(Vector3 p, out int x, out int y, out int z)
        {
            var q = (p - min) * inv;
            x = Math.Clamp((int)q.X, 0, nx - 1); y = Math.Clamp((int)q.Y, 0, ny - 1); z = Math.Clamp((int)q.Z, 0, nz - 1);
        }

        /// <summary>The point's cell, -1 outside the grid (no triangle within <see cref="FaceEps"/>).</summary>
        public int Cell(Vector3 p)
        {
            var q = (p - min) * inv;
            if (q.X < 0 || q.Y < 0 || q.Z < 0) return -1;
            int x = (int)q.X, y = (int)q.Y, z = (int)q.Z;
            if (x > nx || y > ny || z > nz) return -1;
            return (Math.Min(z, nz - 1) * ny + Math.Min(y, ny - 1)) * nx + Math.Min(x, nx - 1);
        }
    }

    readonly FaceGrids faceGrids;
    FaceGrid Faces(Rid rid, int shapeIdx) => faceGrids.Get(rid, shapeIdx);

    /// <summary>
    /// The world-space faces of the field's mesh shapes and their grids (<see cref="FaceGrid"/>), built at a shape's first
    /// touch by any controller and kept by (body, shape): one per field (Field.FaceGrids), passed to the player's and every
    /// remote PC's controller, so N bodies on one large mesh build its grid once. The field clears it when it leaves the
    /// tree (a freed body's RID may be reused).
    /// STILL-OPEN: the faces and their grid are cached in world space at the first touch, so they would go stale on a mesh
    /// body that moves; no field mesh body moves (FieldBuilder's are static, the ride box is a box).
    /// </summary>
    public sealed class FaceGrids
    {
        readonly System.Collections.Generic.Dictionary<(Rid, int), FaceGrid> grids = new(128);   // room for a field's shapes, so it does not grow as the controllers walk

        public void Clear() => grids.Clear();

        internal FaceGrid Get(Rid rid, int shapeIdx)
        {
            if (grids.TryGetValue((rid, shapeIdx), out var g)) return g;
            var shape = PhysicsServer3D.BodyGetShape(rid, shapeIdx);
            // GodotConcavePolygonShape3D::get_data: { faces, backface_collision }
            var faces = (Vector3[])((Godot.Collections.Dictionary)PhysicsServer3D.ShapeGetData(shape))["faces"];   // perf-ok: once per shape, cached here
            using var state = PhysicsServer3D.BodyGetState(rid, PhysicsServer3D.BodyState.Transform);   // a tracked Variant
            var xf = (Transform3D)state * PhysicsServer3D.BodyGetShapeTransform(rid, shapeIdx);
            var w = new Vector3[faces.Length];
            for (int i = 0; i < faces.Length; i++) w[i] = xf * faces[i];
            g = new FaceGrid(w);
            grids[(rid, shapeIdx)] = g;
            return g;
        }
    }

    static Vector3 ClosestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        // Ericson, Real-Time Collision Detection 5.1.5
        Vector3 ab = b - a, ac = c - a, ap = p - a;
        float d1 = ab.Dot(ap), d2 = ac.Dot(ap);
        if (d1 <= 0 && d2 <= 0) return a;
        var bp = p - b;
        float d3 = ab.Dot(bp), d4 = ac.Dot(bp);
        if (d3 >= 0 && d4 <= d3) return b;
        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / (d1 - d3));
        var cp = p - c;
        float d5 = ab.Dot(cp), d6 = ac.Dot(cp);
        if (d6 >= 0 && d5 <= d6) return c;
        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / (d2 - d6));
        float va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return b + (c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6)));
        float denom = 1f / (va + vb + vc);
        return a + ab * (vb * denom) + ac * (vc * denom);
    }
}
