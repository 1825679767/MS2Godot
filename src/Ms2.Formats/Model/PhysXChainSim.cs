using System.Numerics;

namespace Ms2.Formats.Model;

/// <summary>
/// One worn model's <see cref="PhysXChain"/> in motion, in world space. It stands in for the PhysX scene the client adds the
/// prop to; it is not PhysX. Each dynamic body is a segment from its pivot to its tip. The pivot rides on the parent: the D6
/// joint's X/Y/Z motion is locked. The tip moves as a damped point mass under gravity and wind. The segment keeps its length and
/// stays inside the joint's elliptical swing cone. Twist is locked: a body turns with its parent plus the shortest arc to its
/// segment. A joint's limited twist (some cape joints allow up to 0.21 rad) is not modelled. Children do not pull back on
/// their parent.
/// Damping follows PhysX's per-step velocity scale, clamp(1 - damping * h, 0, 1). Angular Damping scales the tip's velocity
/// relative to its pivot, and Linear Damping scales the whole velocity.
/// No allocation after construction.
/// </summary>
public sealed class PhysXChainSim
{
    /// <summary>The longest substep (s): the client's PhysX scene steps at 1/60.</summary>
    public const float MaxStep = 1f / 60;
    /// <summary>Substeps per call at most; a longer frame is cut to this many steps (a hitch does not explode the chain).</summary>
    public const int MaxSteps = 4;
    /// <summary>A kinematic body that moves farther than this in one call (model units, scaled) teleported: the chain snaps to rest.</summary>
    public const float TeleportDistance = 300f;

    readonly PhysXChainBody[] b;
    readonly Vector3[] pivot, tip, vel, kinPos, kinPrevPos, tipDir;
    readonly Quaternion[] rot, kinRot, kinPrevRot;
    readonly float[] length;
    float scale = 1;
    bool primed, kinSet;

    public PhysXChainSim(PhysXChain chain)
    {
        b = chain.Bodies;
        int n = b.Length;
        pivot = new Vector3[n]; tip = new Vector3[n]; vel = new Vector3[n];
        kinPos = new Vector3[n]; kinPrevPos = new Vector3[n]; tipDir = new Vector3[n];
        rot = new Quaternion[n]; kinRot = new Quaternion[n]; kinPrevRot = new Quaternion[n];
        length = new float[n];
        for (int i = 0; i < n; i++)
        {
            length[i] = b[i].Tip.Length();
            tipDir[i] = length[i] > 1e-6f ? b[i].Tip / length[i] : Vector3.UnitX;
            rot[i] = kinRot[i] = kinPrevRot[i] = Quaternion.Identity;
        }
    }

    public int Count => b.Length;
    public PhysXChainBody Body(int i) => b[i];

    /// <summary>The wearer's scale (world units per model unit), applied to every anchor and length.</summary>
    public float Scale { get => scale; set => scale = value; }

    /// <summary>A kinematic body's node this frame: its world origin and rotation.</summary>
    public void SetKinematic(int i, Vector3 origin, Quaternion rotation)
    {
        kinPos[i] = origin; kinRot[i] = rotation; kinSet = true;
    }

    /// <summary>Every body at rest on the kinematic nodes last set, at rest velocity.</summary>
    public void Reset()
    {
        for (int i = 0; i < b.Length; i++)
        {
            if (b[i].Kinematic)
            {
                pivot[i] = kinPrevPos[i] = kinPos[i];
                rot[i] = kinPrevRot[i] = kinRot[i];
                continue;
            }
            int p = b[i].Parent;
            rot[i] = Quaternion.Normalize(rot[p] * b[i].RestLocal);
            pivot[i] = pivot[p] + Vector3.Transform(b[i].Anchor * scale, rot[p]);
            tip[i] = pivot[i] + Vector3.Transform(b[i].Tip * scale, rot[i]);
            vel[i] = Vector3.Zero;
        }
        primed = kinSet;
    }

    /// <summary>
    /// Advances <paramref name="dt"/> seconds in substeps of at most <see cref="MaxStep"/>, the kinematic nodes going from
    /// last call's to this call's. <paramref name="gravity"/> is an acceleration (units/s²); <paramref name="wind"/> a force
    /// (kg·units/s²) each dynamic body takes divided by its mass.
    /// </summary>
    public void Simulate(float dt, Vector3 gravity, Vector3 wind)
    {
        if (!primed) { Reset(); return; }
        if (!(dt > 0)) return;
        for (int i = 0; i < b.Length; i++)
            if (b[i].Kinematic && Vector3.DistanceSquared(kinPos[i], kinPrevPos[i]) > TeleportDistance * TeleportDistance * scale * scale)
            {
                Reset();
                return;
            }
        int steps = (int)MathF.Ceiling(dt / MaxStep);
        if (steps > MaxSteps) { steps = MaxSteps; dt = MaxSteps * MaxStep; }
        float h = dt / steps;
        for (int s = 1; s <= steps; s++)
        {
            float f = (float)s / steps;
            for (int i = 0; i < b.Length; i++)
            {
                var body = b[i];
                if (body.Kinematic)
                {
                    pivot[i] = Vector3.Lerp(kinPrevPos[i], kinPos[i], f);
                    rot[i] = Quaternion.Slerp(kinPrevRot[i], kinRot[i], f);
                    continue;
                }
                Step(i, body, h, gravity, wind);
            }
        }
        for (int i = 0; i < b.Length; i++)
            if (b[i].Kinematic) { kinPrevPos[i] = kinPos[i]; kinPrevRot[i] = kinRot[i]; }
    }

    void Step(int i, PhysXChainBody body, float h, Vector3 gravity, Vector3 wind)
    {
        int p = body.Parent;
        var rp = rot[p];
        var np = pivot[p] + Vector3.Transform(body.Anchor * scale, rp);
        var pivotVel = (np - pivot[i]) / h;
        pivot[i] = np;

        var v = vel[i];
        float ad = Math.Clamp(1 - body.AngularDamping * h, 0, 1);
        float ld = Math.Clamp(1 - body.LinearDamping * h, 0, 1);
        v = (pivotVel + (v - pivotVel) * ad) * ld;
        v += gravity * h;
        if (body.Mass > 0) v += wind * (h / body.Mass);
        var pred = tip[i] + v * h;

        var d = pred - np;
        float len = d.Length();
        var pre = Quaternion.Normalize(rp * body.RestLocal);
        var dir = len > 1e-6f ? d / len : Vector3.Transform(tipDir[i], pre);
        dir = Clamp(dir, Quaternion.Normalize(rp * body.SwingFrame), body.Swing1, body.Swing2);

        var nt = np + dir * (length[i] * scale);
        vel[i] = (nt - tip[i]) / h;
        tip[i] = nt;
        rot[i] = Quaternion.Normalize(Arc(Vector3.Transform(tipDir[i], pre), dir) * pre);
    }

    /// <summary>
    /// <paramref name="dir"/> held inside the elliptical swing cone around the frame's x axis: a turn of θ toward the frame's
    /// z is swing 1 (about y), toward y is swing 2 (about z); the limit is (θz/s1)² + (θy/s2)² ≤ 1. A locked swing (limit 0)
    /// keeps the axis on the other swing's plane, held by that swing's limit alone: the maid tails' last joint, swing 1 free
    /// and swing 2 locked, swings freely toward z. Before, the least rounding toward the locked side made the ellipse's bound
    /// 0 and pulled the segment back to the frame's x every step.
    /// </summary>
    public static Vector3 Clamp(Vector3 dir, Quaternion frame, float s1, float s2)
    {
        if (s1 >= MathF.PI && s2 >= MathF.PI) return dir;
        var l = Vector3.Transform(dir, Quaternion.Conjugate(frame));
        float r = MathF.Sqrt(l.Y * l.Y + l.Z * l.Z);
        float theta = MathF.Atan2(r, l.X);
        if (theta < 1e-6f) return dir;
        bool lock1 = s1 <= 1e-6f, lock2 = s2 <= 1e-6f;
        if (lock1 || lock2)
        {
            if (lock1 && lock2) return Vector3.Transform(Vector3.UnitX, frame);
            // one swing locked: the axis stays on the other swing's plane, held by that swing's limit alone
            float side = lock2 ? l.Z : l.Y, lim = lock2 ? s1 : s2;
            float turn = Math.Clamp(MathF.Atan2(side, l.X), -lim, lim);
            var (st, ct) = MathF.SinCos(turn);
            return Vector3.Transform(lock2 ? new Vector3(ct, 0, st) : new Vector3(ct, st, 0), frame);
        }
        float cy = l.Y / r, cz = l.Z / r;
        float a = cz / s1, c = cy / s2;
        float max = 1 / MathF.Sqrt(a * a + c * c);
        if (theta <= max) return dir;
        var (sin, cos) = MathF.SinCos(max);
        return Vector3.Transform(new Vector3(cos, sin * cy, sin * cz), frame);
    }

    /// <summary>The shortest rotation taking unit <paramref name="from"/> to unit <paramref name="to"/>.</summary>
    public static Quaternion Arc(Vector3 from, Vector3 to)
    {
        float d = Vector3.Dot(from, to);
        if (d < -0.999999f)
        {
            var axis = Vector3.Cross(Vector3.UnitX, from);
            if (axis.LengthSquared() < 1e-6f) axis = Vector3.Cross(Vector3.UnitY, from);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }
        var c = Vector3.Cross(from, to);
        return Quaternion.Normalize(new Quaternion(c.X, c.Y, c.Z, 1 + d));
    }

    /// <summary>Body <paramref name="i"/>'s node this step: world origin (pivot plus the rotated <see cref="PhysXChainBody.Origin"/>) and rotation.</summary>
    public Vector3 NodeOrigin(int i) => pivot[i] + Vector3.Transform(b[i].Origin * scale, rot[i]);
    public Quaternion NodeRotation(int i) => rot[i];
    public Vector3 Tip(int i) => tip[i];
    public Vector3 Pivot(int i) => pivot[i];
}
