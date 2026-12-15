using System.Numerics;

namespace Ms2.Formats.Model;

/// <summary>
/// One worn model's <see cref="PhysXChain"/> in motion, in world space. It stands in for the PhysX scene the client adds the
/// prop to; it is not PhysX. Each dynamic body is a segment from its pivot to its tip. The pivot rides on the parent: the D6
/// joint's X/Y/Z motion is locked. The tip moves as a damped point mass under gravity and wind. The segment keeps its length and
/// stays inside the joint's elliptical swing cone. Twist is locked: a body turns with its parent plus the shortest arc to its
/// segment. A joint's limited twist (some cape joints allow up to 0.21 rad) is not modelled. A child's inertia does not pull
/// back on its parent. Its wind does: the joints carry every dynamic body's force up the chain, so a body takes the wind
/// of itself and the dynamic bodies below it over their total mass. A steady wind leans each segment like a hanging chain,
/// at atan(wind on it and below / weight on it and below). Gravity gives every mass the same pull, so this changes
/// nothing without wind.
/// Damping follows PhysX's per-step velocity scale k = clamp(1 - damping * h, 0, 1). Linear Damping scales the whole velocity.
/// Angular Damping scales a body's spin about its centre of mass only. The pinned joint then hands back the part of the
/// swing that the moving centre carries, so a rod pinned at one end (centre halfway, a quarter of its pivot inertia about
/// the centre) keeps 1 - (1 - k)/4 of its swing rate relative to its pivot. The king mantle's hem bodies take Angular Damping
/// 200 and 300 (k = 0) and still sway in the gusts.
/// A chain whose bodies stay slow sleeps as PhysX's do (<see cref="Sleep"/>).
/// No allocation after construction.
/// </summary>
public sealed class PhysXChainSim
{
    /// <summary>The longest substep (s): the client's PhysX scene steps at 1/60.</summary>
    public const float MaxStep = 1f / 60;
    /// <summary>Substeps per call at most; a longer frame is cut to this many steps (a hitch does not explode the chain). The
    /// client's item scene takes MaxSubSteps 8 (flat ms2physxsceneforitem; PhysXSceneData::Simulate truncates past it).</summary>
    public const int MaxSteps = 8;
    /// <summary>The item scene's gravity (units/s²) where a field sets none: MS2PhysXSceneForItem Gravity (0, 0, -9.8) m/s²
    /// (flat ms2physxsceneforitem), at the PhysX to world scale 100.</summary>
    public const float ItemSceneGravity = -980f;

    /// <summary>
    /// The gravity (units/s², negative) of <paramref name="map"/>'s item PhysX scene, the one every worn item's prop is added
    /// to (MS2EquipItem's SceneName is PhysXItemSceneName, the MS2PhysXSceneForItem entity's), apart from the field's
    /// MS2PhysXScene (-40 m/s²). Most fields keep -9.8; a few set -7 or -4. The field property of kind 1 never changes it:
    /// WorldService::SetGravity skips the entity holding this model, 0x7b4582d6 (worldservice_1.cpp:5268-5289).
    /// </summary>
    public static float ItemGravity(World.FieldMap map)
    {
        var scene = map.OfModel("MS2PhysXSceneForItem").FirstOrDefault();
        double z = scene?.Vector("Gravity").Z ?? 0;
        return z < 0 ? (float)(z * 100) : ItemSceneGravity;
    }

    /// <summary>A rod's inertia about its centre over its inertia about the pinned end (mL²/12 over mL²/3): the share of the
    /// swing that the body's spin about its centre makes up, the only part Angular Damping takes. INFERRED: a uniform-rod
    /// model of each body, not a client or PhysX constant (PhysX takes each actor's inertia tensor from its shapes).</summary>
    const float RodSpinShare = 0.25f;

    /// <summary>The mass-normalised kinetic energy (units²/s²) under which a body may sleep: the SDK's default sleep energy
    /// 0.005 m²/s² (every worn body's Sleep Energy Threshold is -1, the default), at the PhysX to world scale 100.</summary>
    public const float SleepEnergy = 0.005f * 100 * 100;
    /// <summary>The time (s) a body stays below <see cref="SleepEnergy"/> before it sleeps: every worn body's Wake Up Counter.</summary>
    public const float WakeUpCounter = 0.4f;

    /// <summary>A kinematic body that moves farther than this in one call (model units, scaled) teleported: the chain snaps to rest.</summary>
    public const float TeleportDistance = 300f;

    readonly PhysXChainBody[] b;
    readonly Vector3[] pivot, tip, vel, pivotVel, kinPos, kinPrevPos, tipDir;
    readonly Quaternion[] rot, kinRot, kinPrevRot, sleepLocal;
    float wakeLeft = WakeUpCounter;
    bool asleep;
    readonly float[] length, windShare;
    float scale = 1;
    bool primed, kinSet;

    public PhysXChainSim(PhysXChain chain)
    {
        b = chain.Bodies;
        int n = b.Length;
        pivot = new Vector3[n]; tip = new Vector3[n]; vel = new Vector3[n]; pivotVel = new Vector3[n]; sleepLocal = new Quaternion[n];
        kinPos = new Vector3[n]; kinPrevPos = new Vector3[n]; tipDir = new Vector3[n];
        rot = new Quaternion[n]; kinRot = new Quaternion[n]; kinPrevRot = new Quaternion[n];
        length = new float[n]; windShare = new float[n];   // a body's wind per unit force: its subtree's body count over its mass
        var subMass = new float[n]; var subCount = new int[n];
        for (int i = n - 1; i >= 0; i--)
        {
            if (b[i].Kinematic || !(b[i].Mass > 0)) continue;
            subMass[i] += b[i].Mass; subCount[i]++;
            windShare[i] = subCount[i] / subMass[i];
            int p = b[i].Parent;
            if (p >= 0 && !b[p].Kinematic) { subMass[p] += subMass[i]; subCount[p] += subCount[i]; }
        }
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
            vel[i] = pivotVel[i] = Vector3.Zero;
        }
        primed = kinSet;
        asleep = false; wakeLeft = WakeUpCounter;
    }

    /// <summary>
    /// Advances <paramref name="dt"/> seconds in substeps of at most <see cref="MaxStep"/>, the kinematic nodes going from
    /// last call's to this call's. <paramref name="gravity"/> is an acceleration (units/s²); <paramref name="wind"/> a force
    /// (kg·units/s²) on every dynamic body, carried up the chain (see the class notes).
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
        if (dt > MaxSteps * MaxStep) dt = MaxSteps * MaxStep;
        int steps = Math.Clamp((int)MathF.Ceiling(dt / MaxStep), 1, MaxSteps);
        // wake before the step, as PhysX does: the wind's addForce wakes (wakeup true), and so does moving a kinematic actor
        // (moveGlobalPose wakes the actors jointed to it), so a sleeping chain takes this frame's move as an awake one
        if (asleep && (wind != Vector3.Zero || KinematicMoved())) { asleep = false; wakeLeft = WakeUpCounter; }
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
                if (asleep) Follow(i, body, h);
                else Step(i, body, h, gravity, wind);
            }
            Sleep(h, wind);
        }
        for (int i = 0; i < b.Length; i++)
            if (b[i].Kinematic) { kinPrevPos[i] = kinPos[i]; kinPrevRot[i] = kinRot[i]; }
    }

    /// <summary>Whether a kinematic body moves or turns this frame (past float noise).</summary>
    bool KinematicMoved()
    {
        float eps = 1e-3f * scale;
        for (int i = 0; i < b.Length; i++)
            if (b[i].Kinematic && (Vector3.DistanceSquared(kinPos[i], kinPrevPos[i]) > eps * eps
                || MathF.Abs(Quaternion.Dot(kinRot[i], kinPrevRot[i])) < 1 - 1e-7f))
                return true;
        return false;
    }

    void Step(int i, PhysXChainBody body, float h, Vector3 gravity, Vector3 wind)
    {
        int p = body.Parent;
        var rp = rot[p];
        var np = pivot[p] + Vector3.Transform(body.Anchor * scale, rp);
        var pivotVel = this.pivotVel[i] = (np - pivot[i]) / h;
        pivot[i] = np;

        var v = vel[i];
        float ad = 1 - (1 - Math.Clamp(1 - body.AngularDamping * h, 0, 1)) * RodSpinShare;
        float ld = Math.Clamp(1 - body.LinearDamping * h, 0, 1);
        v = (pivotVel + (v - pivotVel) * ad) * ld;
        v += gravity * h;
        v += wind * (h * windShare[i]);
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

    /// <summary>A sleeping body rides its parent with the turn it fell asleep in.</summary>
    void Follow(int i, PhysXChainBody body, float h)
    {
        int p = body.Parent;
        var np = pivot[p] + Vector3.Transform(body.Anchor * scale, rot[p]);
        pivotVel[i] = (np - pivot[i]) / h;
        pivot[i] = np;
        rot[i] = Quaternion.Normalize(rot[p] * sleepLocal[i]);
        var nt = np + Vector3.Transform(tipDir[i] * (length[i] * scale), rot[i]);
        vel[i] = (nt - tip[i]) / h;
        tip[i] = nt;
    }

    /// <summary>
    /// PhysX's energy sleep (every worn body has NX_BF_ENERGY_SLEEP_TEST, flags 0x900), for the chain as one island: once no
    /// body's mass-normalised kinetic energy (its centre's ½v² plus the spin's ½ω²L²/12) is over <see cref="SleepEnergy"/>
    /// for <see cref="WakeUpCounter"/> seconds, the chain sleeps and its slow creep stops. A force wakes it: the cape wind's
    /// addForce passes wakeup true (equipmodelforceapplier.cpp:217), so a cape in the wind never sleeps. PhysX leaves a
    /// sleeping body where it is; here it rides its parent (<see cref="Follow"/>) while the kinematic bodies stand still,
    /// and a kinematic body's move wakes it before the step (<see cref="Simulate"/>).
    /// </summary>
    void Sleep(float h, Vector3 wind)
    {
        float e = 0;
        for (int i = 0; i < b.Length; i++)
        {
            if (b[i].Kinematic) continue;
            var centre = (vel[i] + pivotVel[i]) * 0.5f;
            var spin = vel[i] - pivotVel[i];
            e = MathF.Max(e, 0.5f * centre.LengthSquared() + spin.LengthSquared() / 24);
        }
        if (wind != Vector3.Zero || e > SleepEnergy)
        {
            asleep = false;
            wakeLeft = WakeUpCounter;
            return;
        }
        if (asleep || (wakeLeft -= h) > 0) return;
        asleep = true;
        for (int i = 0; i < b.Length; i++)
            if (!b[i].Kinematic) sleepLocal[i] = Quaternion.Normalize(Quaternion.Conjugate(rot[b[i].Parent]) * rot[i]);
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
    /// <summary>Whether the chain sleeps (<see cref="Sleep"/>).</summary>
    public bool Asleep => asleep;
}
