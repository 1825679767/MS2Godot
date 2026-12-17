using System.Numerics;

namespace Ms2.Formats.Model;

/// <summary>
/// One worn model's <see cref="PhysXChain"/> in motion, in world space: a small rigid-body solver standing in for the PhysX 2.8
/// item scene the client adds the prop to. Each dynamic body is a rigid body (its mass, its centre and inertia from its hulls,
/// <see cref="PhysXChainBody.Com"/>) hung on its parent by the D6 joint: a ball joint (X/Y/Z motion locked) with the swing
/// cone (<see cref="PhysXChainBody.Swing1"/>) and the twist range, all hard (every worn limit's Spring is 0, so its Damping does nothing:
/// NxJointLimitSoftDesc). A substep, in PhysX's order:
/// <list type="number">
/// <item>gravity and the wind's force (addForce, no torque) on every awake body, then PhysX's damping, the velocity times
/// clamp(1 - damping * h, 0, 1) (INFERRED from the SDK 2.8.4: a damped body's speed over steps measured against it, no
/// source line), on the centre's velocity (Linear Damping) and the spin (Angular Damping); the spin is held
/// to the SDK's NX_MAX_ANGULAR_VELOCITY 7 rad/s (every worn body's Max Angular Velocity is -1, the default; the client sets
/// only NX_BOUNCE_THRESHOLD, ms2.cpp:1077);</item>
/// <item>the joints solved by sequential impulses, <see cref="PhysXChainBody.SolverIterations"/> passes (4): the joint point
/// as one 3x3 block, the swing limit, the twist range and any locked swing as angular rows. Impulses act on both sides, so a
/// child's momentum and load pull on its parent, and a heavy upper body carries a light hem. A kinematic parent is not moved;
/// its velocity is its node's over the substep;</item>
/// <item>the poses moved by the velocities, then each joint projected parent first with its own mode, distance and angle
/// (<see cref="Project"/>; every worn joint is NX_JPM_POINT_MINDIST). Most joints carry 0 / 0, which puts the child's pivot
/// on its parent's anchor and its turn inside the limits, whatever the error (most capes). Hair, tail and a few back items
/// carry thresholds (KMS 257 of 869 worn joints, GMS2 245 of 857, most 2 units / 0.02), under which a smaller error is
/// left for the next substep's point block to pull back (<see cref="PointBias"/>) and the angular rows to turn back
/// (<see cref="LimitBias"/>).</item>
/// </list>
/// A body's Angular Damping kills its spin about its own centre; the joint then turns the body with the swing its moving
/// centre carries: the king mantle's hem bodies, Angular Damping 200 and 300, still sway in the gusts.
/// A chain whose bodies stay slow sleeps as PhysX's do (<see cref="Sleep"/>). Fed the same root poses, frame times and
/// forces, it follows the SDK 2.8.4 within a few percent: a cape's hem sway, a pony tail's trail and decay after a run.
/// No allocation after construction.
/// </summary>
public sealed class PhysXChainSim
{
    /// <summary>The substep (s): the client's PhysX scene steps a fixed 1/60 (NX_TIMESTEP_FIXED), the frame's leftover
    /// carried to the next frame.</summary>
    public const float MaxStep = 1f / 60;
    /// <summary>Substeps per call at most; a longer frame is cut to this many steps (a hitch does not explode the chain). The
    /// client's item scene takes MaxSubSteps 8 (flat ms2physxsceneforitem; PhysXSceneData::Simulate truncates past it).</summary>
    public const int MaxSteps = 8;
    /// <summary>
    /// CEquipModel::FUN_141201780 (@0x141201780, equipmodel.cpp:852-872): own PC and mannequins/avatars always get
    /// PhysXProp (MS2EquipItem / MS2MannequinEquipItem); other PCs get MS2EquipItem only when GameOption.Optimizer.ShowPhysx
    /// (+0x11, default false) is enabled, otherwise MS2EquipItemNoPhysX (no PhysXProp). Checked at CEquipModel entity
    /// creation (kfmmodel.cpp:917; FUN_14125ef90, gameoptionstruct.cpp:2361-2381 does not push ShowPhysx to COptimizer).
    /// </summary>
    public static bool AllowChain(bool isOtherPc, bool showPhysx) => !isOtherPc || showPhysx;

    /// <summary>The item scene's gravity (units/s²) where a field sets none: MS2PhysXSceneForItem Gravity (0, 0, -9.8) m/s²
    /// (flat ms2physxsceneforitem), at the PhysX to world scale 100.</summary>
    public const float ItemSceneGravity = -980f;
    /// <summary>The SDK's NX_MAX_ANGULAR_VELOCITY default (rad/s), Nxp.h: every worn body leaves its own at -1.</summary>
    public const float MaxAngularVelocity = 7f;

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

    /// <summary>The mass-normalised kinetic energy (units²/s²) under which a body may sleep: the SDK's default sleep energy
    /// 0.005 m²/s² (every worn body's Sleep Energy Threshold is -1, the default), at the PhysX to world scale 100.</summary>
    public const float SleepEnergy = 0.005f * 100 * 100;
    /// <summary>The time (s) a body stays below <see cref="SleepEnergy"/> before it sleeps: every worn body's Wake Up Counter.</summary>
    public const float WakeUpCounter = 0.4f;

    /// <summary>
    /// The cape wind's gust force this frame, in the PhysX units of the client's strength constant: strength × frame time × (cos(2π·elapsed/period − π) + 1) (EquipModelWindApplier::OnTick @0x141209940,
    /// equipmodelforceapplier.cpp:182), added once a frame (addForce, :218) and kept until a substep runs
    /// (<see cref="Simulate"/>). The frame time is in it, so at 28 fps each 1/60 substep is pushed 60/28 times harder than at
    /// 60 fps; above 60 fps the frames without a substep add up, and the push per substep stays about strength/60.
    /// Not the client's: the frame time counts only up to the <see cref="MaxSteps"/> substeps the scene steps (8/60 s, so
    /// 7.5 fps and up are untouched), and one that is not a positive number pushes nothing. The client multiplies a whole
    /// hitch in while PhysXSceneData::Simulate drops the time past its eight substeps, so a 10 s hitch put a 75-times gust
    /// on those substeps and threw the cape about.
    /// </summary>
    public static float WindGust(float strength, float dt, float elapsed, float period)
    {
        if (!(dt > 0)) return 0;
        return strength * MathF.Min(dt, MaxSteps * MaxStep) * (1 - MathF.Cos(elapsed / period * 2 * MathF.PI));
    }

    /// <summary>A kinematic body that moves farther than this in one call (model units, scaled) teleported: the chain snaps to
    /// rest. INFERRED: no client counterpart (the client's chains ride a scene that a map change rebuilds); 3 m, past any
    /// run or dash in a frame.</summary>
    public const float TeleportDistance = 300f;

    /// <summary>A limit row joins the solve this close to its limit (radians), so a fast swing stops on it. INFERRED: the
    /// shipped core starts the cone row 0.025005 short in tan(θ/4) (about 0.1 rad, PhysXCore64.dll @0x1800830af); 0.2 holds
    /// a fast swing on the limit within the 4 velocity passes without the SDK's position correction.</summary>
    const float LimitMargin = 0.2f;

    /// <summary>A symmetric 3x3 matrix.</summary>
    struct Sym3
    {
        public float XX, YY, ZZ, XY, XZ, YZ;
        public readonly Vector3 Mul(Vector3 v) => new(XX * v.X + XY * v.Y + XZ * v.Z, XY * v.X + YY * v.Y + YZ * v.Z, XZ * v.X + YZ * v.Y + ZZ * v.Z);
        public readonly float Quad(Vector3 v) => Vector3.Dot(v, Mul(v));
        public readonly Sym3 Inverse()
        {
            float c00 = YY * ZZ - YZ * YZ, c01 = XZ * YZ - XY * ZZ, c02 = XY * YZ - XZ * YY;
            float det = XX * c00 + XY * c01 + XZ * c02;
            if (!(MathF.Abs(det) > 1e-30f)) return default;
            float id = 1 / det;
            return new Sym3
            {
                XX = c00 * id, XY = c01 * id, XZ = c02 * id,
                YY = (XX * ZZ - XZ * XZ) * id, YZ = (XY * XZ - XX * YZ) * id, ZZ = (XX * YY - XY * XY) * id,
            };
        }
        /// <summary>R M Rᵀ for the rotation <paramref name="q"/>.</summary>
        public readonly Sym3 Rotated(Quaternion q)
        {
            var c0 = Vector3.Transform(Vector3.UnitX, q);
            var c1 = Vector3.Transform(Vector3.UnitY, q);
            var c2 = Vector3.Transform(Vector3.UnitZ, q);
            // columns of M Rᵀ...: R M Rᵀ = Σ M_ij c_i c_jᵀ
            var a = c0 * XX + c1 * XY + c2 * XZ;   // R M e_x
            var b = c0 * XY + c1 * YY + c2 * YZ;   // R M e_y
            var c = c0 * XZ + c1 * YZ + c2 * ZZ;   // R M e_z
            // (R M Rᵀ) = [a b c] Rᵀ: entry (i, j) = a_i c0_j + b_i c1_j + c_i c2_j
            return new Sym3
            {
                XX = a.X * c0.X + b.X * c1.X + c.X * c2.X,
                YY = a.Y * c0.Y + b.Y * c1.Y + c.Y * c2.Y,
                ZZ = a.Z * c0.Z + b.Z * c1.Z + c.Z * c2.Z,
                XY = a.X * c0.Y + b.X * c1.Y + c.X * c2.Y,
                XZ = a.X * c0.Z + b.X * c1.Z + c.X * c2.Z,
                YZ = a.Y * c0.Z + b.Y * c1.Z + c.Y * c2.Z,
            };
        }
        /// <summary>This plus -[r]x M [r]x for a symmetric M: the turn an impulse at r makes at r.</summary>
        public readonly Sym3 PlusArm(Sym3 m, Vector3 r)
        {
            var x = Vector3.Cross(m.Mul(Vector3.Cross(r, Vector3.UnitX)), r);
            var y = Vector3.Cross(m.Mul(Vector3.Cross(r, Vector3.UnitY)), r);
            var z = Vector3.Cross(m.Mul(Vector3.Cross(r, Vector3.UnitZ)), r);
            return new Sym3 { XX = XX + x.X, YY = YY + y.Y, ZZ = ZZ + z.Z, XY = XY + y.X, XZ = XZ + z.X, YZ = YZ + z.Y };
        }
    }

    readonly PhysXChainBody[] b;
    // perr: the joint point's error left by the last projection, as the point block's bias velocity (error * PointBias / MaxStep)
    readonly Vector3[] pivot, tip, com, vel, ang, kinPos, kinPrevPos, rc, rp, perr;
    readonly Quaternion[] rot, kinRot, kinPrevRot;
    readonly float[] invMass;
    readonly Sym3[] invInertiaBody, invInertia, kInv;
    readonly Sym3[] inertiaPerKg;
    // up to 3 angular rows per joint: world axis, the axis through each side's inverse inertia, effective mass, bias (rad/s),
    // impulse bounds, accumulated impulse
    readonly Vector3[] rowAxis, rowChild, rowParent;
    readonly float[] rowMass, rowBias, rowLo, rowHi, rowAcc;
    readonly int[] rowCount;
    readonly int iterations;
    readonly float[] tan1, tan2;   // tan(limit/4) of each swing, the form the cone is bounded in
    float wakeLeft = WakeUpCounter;
    bool asleep;
    float scale = 1;
    float carry;
    Vector3 force;   // the forces added since the last substep (PhysX keeps an actor's added force until a step uses it)
    bool primed, kinSet;
    // each body's kinematic ancestor (itself when kinematic): between steps the chain rides it
    readonly int[] root;

    public PhysXChainSim(PhysXChain chain)
    {
        b = chain.Bodies;
        int n = b.Length;
        pivot = new Vector3[n]; tip = new Vector3[n]; com = new Vector3[n]; vel = new Vector3[n]; ang = new Vector3[n];
        kinPos = new Vector3[n]; kinPrevPos = new Vector3[n]; rc = new Vector3[n]; rp = new Vector3[n]; perr = new Vector3[n];
        rot = new Quaternion[n]; kinRot = new Quaternion[n]; kinPrevRot = new Quaternion[n];
        invMass = new float[n];
        invInertiaBody = new Sym3[n]; invInertia = new Sym3[n]; kInv = new Sym3[n]; inertiaPerKg = new Sym3[n];
        rowAxis = new Vector3[3 * n]; rowChild = new Vector3[3 * n]; rowParent = new Vector3[3 * n]; rowMass = new float[3 * n]; rowBias = new float[3 * n];
        rowLo = new float[3 * n]; rowHi = new float[3 * n]; rowAcc = new float[3 * n]; rowCount = new int[n];
        root = new int[n];
        tan1 = new float[n]; tan2 = new float[n];
        for (int i = 0; i < n; i++) root[i] = b[i].Kinematic || b[i].Parent < 0 ? i : root[b[i].Parent];
        int iters = 0;
        for (int i = 0; i < n; i++)
        {
            rot[i] = kinRot[i] = kinPrevRot[i] = Quaternion.Identity;
            var body = b[i];
            if (body.Kinematic) continue;
            tan1[i] = MathF.Tan(MathF.Min(body.Swing1, MathF.PI) / 4);
            tan2[i] = MathF.Tan(MathF.Min(body.Swing2, MathF.PI) / 4);
            iters = Math.Max(iters, body.SolverIterations);
            float m = body.Mass > 0 ? body.Mass : 1;
            invMass[i] = 1 / m;
            Vector3 d = body.InertiaDiag, o = body.InertiaOff;
            if (d == Vector3.Zero)
            {
                // no hull: a thin rod from the pivot to the tip, m l²/12 across it (and a little along it, so it inverts).
                // INFERRED: no worn item reaches this (every dynamic body has a hull); it keeps hand-made chains solvable
                float l2 = body.Tip.LengthSquared();
                var u = l2 > 1e-12f ? body.Tip / MathF.Sqrt(l2) : Vector3.UnitX;
                float k = MathF.Max(l2, 1e-4f) / 12;
                d = new Vector3(k * (1 - u.X * u.X), k * (1 - u.Y * u.Y), k * (1 - u.Z * u.Z)) + new Vector3(k * 0.01f);
                o = new Vector3(-k * u.X * u.Y, -k * u.X * u.Z, -k * u.Y * u.Z);
                comLocal ??= new Vector3[n];
                comLocal[i] = body.Tip * 0.5f;
            }
            else
            {
                comLocal ??= new Vector3[n];
                comLocal[i] = body.Com;
            }
            inertiaPerKg[i] = new Sym3 { XX = d.X, YY = d.Y, ZZ = d.Z, XY = o.X, XZ = o.Y, YZ = o.Z };
            invInertiaBody[i] = inertiaPerKg[i].Inverse();   // per kg, unscaled: divided by m scale² when used
        }
        comLocal ??= new Vector3[n];
        iterations = iters > 0 ? iters : 4;
    }

    Vector3[] comLocal;

    public int Count => b.Length;
    public PhysXChainBody Body(int i) => b[i];

    /// <summary>The wearer's scale (world units per model unit), applied to every anchor, length and inertia.</summary>
    public float Scale { get => scale; set { if (value > 0 && float.IsFinite(value)) scale = value; } }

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
                vel[i] = ang[i] = Vector3.Zero;
                continue;
            }
            int p = b[i].Parent;
            rot[i] = Quaternion.Normalize(rot[p] * b[i].RestLocal);
            pivot[i] = pivot[p] + Vector3.Transform(b[i].Anchor * scale, rot[p]);
            Place(i);
            vel[i] = ang[i] = perr[i] = Vector3.Zero;
        }
        primed = kinSet;
        carry = 0; force = Vector3.Zero;
        asleep = false; wakeLeft = WakeUpCounter;
    }

    /// <summary>Body <paramref name="i"/>'s centre and tip from its pivot and rotation.</summary>
    void Place(int i)
    {
        com[i] = pivot[i] + Vector3.Transform(comLocal[i] * scale, rot[i]);
        tip[i] = pivot[i] + Vector3.Transform(b[i].Tip * scale, rot[i]);
    }

    /// <summary>
    /// Advances <paramref name="dt"/> seconds in whole <see cref="MaxStep"/> substeps as the client's fixed-step scene does,
    /// the leftover carried to the next call; the kinematic nodes go from their pose at the last substep to this call's over
    /// the substeps. A call too short for a substep moves nothing: the bodies read back riding their kinematic ancestor
    /// (<see cref="Pivot"/>). <paramref name="gravity"/> is an acceleration (units/s²); <paramref name="wind"/> a force
    /// (kg·units/s²) on every dynamic body (the joints carry it up the chain). As PhysX's addForce, a force stays on the
    /// bodies until a substep runs and then acts on every substep of that call: the forces of calls too short for a substep
    /// add up, so a constant per-frame force acts harder above the step rate (the cape's gust carries the frame time, which
    /// evens that out: <see cref="WindGust"/>).
    /// The kinematic drive is the client's: every worn chain's sources are NiPhysXDynamicSrc with Interpolate 0 (KMS 317,
    /// GMS2 313), whose UpdateToActors gives a kinematic actor moveGlobalPose to the latest sampled pose
    /// (NiPhysXDynamicSrc.cpp:50-80; setGlobalPose only after a forced update, ours <see cref="Reset"/>), once before
    /// NiPhysXScene::Simulate's fixed substeps (NiPhysXScene.cpp:307-360, the item scene stepped by PropService
    /// HandleStartingSimulationMessage, PropService.cpp:577/667, synchronous: ms2.cpp:1010-1015); the SDK carries the body
    /// from its last pose to that target across the substeps, a velocity of the move over each one.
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
        carry += dt;
        force += wind;
        int steps = (int)((carry + 1e-5f) / MaxStep);
        if (steps > MaxSteps) { steps = MaxSteps; carry = 0; }
        else carry = MathF.Max(carry - steps * MaxStep, 0);
        if (steps == 0) return;
        bool moved = false;
        for (int i = 0; i < b.Length; i++)
            if (b[i].Kinematic && (kinPos[i] != kinPrevPos[i] || kinRot[i] != kinPrevRot[i])) moved = true;
        if (moved || force != Vector3.Zero) asleep = false;   // addForce wakes the body before the step (:218); Sleep restarts its count
        const float h = MaxStep;
        for (int s = 1; s <= steps; s++)
        {
            float f = (float)s / steps;
            for (int i = 0; i < b.Length; i++)
            {
                if (!b[i].Kinematic) continue;
                var np = s == steps ? kinPos[i] : Vector3.Lerp(kinPrevPos[i], kinPos[i], f);
                var nr = s == steps ? kinRot[i] : Quaternion.Slerp(kinPrevRot[i], kinRot[i], f);
                vel[i] = (np - pivot[i]) / h;
                ang[i] = Spin(rot[i], nr, h);
                pivot[i] = np; rot[i] = nr;
            }
            if (!asleep) Step(h, gravity, force);
            Sleep(h, force, moved);
        }
        force = Vector3.Zero;
        for (int i = 0; i < b.Length; i++)
            if (b[i].Kinematic) { kinPrevPos[i] = kinPos[i]; kinPrevRot[i] = kinRot[i]; }
    }

    /// <summary>The angular velocity turning <paramref name="from"/> into <paramref name="to"/> over <paramref name="h"/>.</summary>
    static Vector3 Spin(Quaternion from, Quaternion to, float h)
    {
        var d = to * Quaternion.Conjugate(from);
        if (d.W < 0) d = -d;
        var v = new Vector3(d.X, d.Y, d.Z);
        float sin = v.Length();
        if (sin < 1e-9f) return Vector3.Zero;
        float angle = 2 * MathF.Atan2(sin, d.W);
        return v * (angle / (sin * h));
    }

    void Step(float h, Vector3 gravity, Vector3 wind)
    {
        float s2 = scale * scale;
        // 1. forces, damping, the spin cap
        for (int i = 0; i < b.Length; i++)
        {
            var body = b[i];
            if (body.Kinematic) continue;
            var v = vel[i] + (gravity + wind * invMass[i]) * h;
            vel[i] = v * Math.Clamp(1 - body.LinearDamping * h, 0, 1);
            var w = ang[i] * Math.Clamp(1 - body.AngularDamping * h, 0, 1);
            float wl = w.LengthSquared();
            if (wl > MaxAngularVelocity * MaxAngularVelocity) w *= MaxAngularVelocity / MathF.Sqrt(wl);
            ang[i] = w;
            var ib = invInertiaBody[i];
            float k = invMass[i] / s2;
            ib.XX *= k; ib.YY *= k; ib.ZZ *= k; ib.XY *= k; ib.XZ *= k; ib.YZ *= k;
            invInertia[i] = ib.Rotated(rot[i]);
        }
        // 2. the joints' rows
        for (int i = 0; i < b.Length; i++)
        {
            var body = b[i];
            if (body.Kinematic) continue;
            int p = body.Parent;
            bool pd = !b[p].Kinematic;
            var anchor = pivot[i];
            rc[i] = anchor - com[i];
            // a kinematic parent's arm is its anchor on its pose this substep: its pivot and turn are already the new ones
            rp[i] = pd ? anchor - com[p] : Vector3.Transform(body.Anchor * scale, rot[p]);
            var k = new Sym3 { XX = invMass[i], YY = invMass[i], ZZ = invMass[i] }.PlusArm(invInertia[i], rc[i]);
            if (pd)
            {
                k.XX += invMass[p]; k.YY += invMass[p]; k.ZZ += invMass[p];
                k = k.PlusArm(invInertia[p], rp[i]);
            }
            kInv[i] = k.Inverse();
            Rows(i, p, pd, h);
        }
        // 3. sequential impulses
        for (int it = 0; it < iterations; it++)
            for (int i = 0; i < b.Length; i++)
            {
                if (b[i].Kinematic) continue;
                int p = b[i].Parent;
                bool pd = !b[p].Kinematic;
                var dv = vel[i] + Vector3.Cross(ang[i], rc[i]) - vel[p] - Vector3.Cross(ang[p], rp[i]) + perr[i];
                var imp = -kInv[i].Mul(dv);
                vel[i] += imp * invMass[i];
                ang[i] += invInertia[i].Mul(Vector3.Cross(rc[i], imp));
                if (pd)
                {
                    vel[p] -= imp * invMass[p];
                    ang[p] -= invInertia[p].Mul(Vector3.Cross(rp[i], imp));
                }
                for (int r = 3 * i, end = 3 * i + rowCount[i]; r < end; r++)
                {
                    float jv = Vector3.Dot(ang[i] - ang[p], rowAxis[r]);
                    float acc = rowAcc[r];
                    float nacc = Math.Clamp(acc + rowMass[r] * (rowBias[r] - jv), rowLo[r], rowHi[r]);
                    float l = nacc - acc;
                    rowAcc[r] = nacc;
                    ang[i] += rowChild[r] * l;
                    if (pd) ang[p] -= rowParent[r] * l;
                }
            }
        // 4. move, then project each joint, parent first
        for (int i = 0; i < b.Length; i++)
        {
            if (b[i].Kinematic) continue;
            com[i] += vel[i] * h;
            var w = ang[i] * (0.5f * h);
            var q = rot[i];
            rot[i] = Quaternion.Normalize(q + new Quaternion(w, 0) * q);
        }
        for (int i = 0; i < b.Length; i++)
        {
            if (b[i].Kinematic) continue;
            Project(i);
        }
    }

    /// <summary>The joint's swing and twist: the child frame's turn against the parent's, split into the swing (its y and z
    /// as tan(angle/4) times the axis, the form PhysX bounds) and the twist angle about x.</summary>
    void Relative(int i, out Quaternion frame, out float ty, out float tz, out float twist)
    {
        var body = b[i];
        frame = Quaternion.Normalize(rot[body.Parent] * body.SwingFrame);
        var q = Quaternion.Conjugate(frame) * Quaternion.Normalize(rot[i] * body.ChildFrame);
        if (q.W < 0) q = -q;
        float tl = MathF.Sqrt(q.X * q.X + q.W * q.W);
        Quaternion tw = tl > 1e-9f ? new Quaternion(q.X / tl, 0, 0, q.W / tl) : Quaternion.Identity;
        var sw = q * Quaternion.Conjugate(tw);
        if (sw.W < 0) sw = -sw;
        ty = sw.Y / (1 + sw.W);
        tz = sw.Z / (1 + sw.W);
        twist = 2 * MathF.Atan2(tw.X, tw.W);
    }

    /// <summary>The swing cone's bound (in tan(angle/4)) along the swing's own direction: 1 / (cos²/t1 + sin²/t2) of the swing
    /// direction's angle from y, the cone the client's PhysX holds a two-limit swing in.</summary>
    static float ConeRadius(float ty, float tz, float tl, float t1, float t2) => tl * tl / (ty * ty / t1 + tz * tz / t2);

    void AddRow(int i, ref int r, Vector3 axis, float bias, float lo, float hi, int p, bool pd)
    {
        var jc = invInertia[i].Mul(axis);
        var jp = pd ? invInertia[p].Mul(axis) : Vector3.Zero;
        float m = Vector3.Dot(axis, jc + jp);
        if (!(m > 1e-20f)) return;
        rowAxis[r] = axis; rowChild[r] = jc; rowParent[r] = jp; rowMass[r] = 1 / m; rowBias[r] = bias; rowLo[r] = lo; rowHi[r] = hi; rowAcc[r] = 0;
        r++;
    }

    /// <summary>The turn rate a limit row lets through toward its bound <paramref name="room"/> away: all of the room; once
    /// past it, a push back of <paramref name="back"/> (per second) times the overshoot.</summary>
    static float Bias(float room, float h, float back) => room > 0 ? room / h : room * back;

    /// <summary>The share of an angular error past a limit (<see cref="LimitBias"/>) or off a locked axis (<see cref="LockBias"/>)
    /// that a joint's rows turn back each substep, as a velocity bias error * share / h. Only on a joint whose angle projection
    /// leaves an error (ProjectionAngle above 0, or a mode other than point min-dist, which cuts no angle): with a 0 threshold
    /// the point projection cuts every overshoot, so the rows see none and a push back would only add energy at every hit.
    /// INFERRED from the SDK 2.8.4 (no source line): five KMS and GMS2 hairs author ProjectionAngle 5 rad, past any limit, so
    /// their angles are held by the solver alone; replayed on the same kinematic paths under the SDK and under ours, these two
    /// shares give the SDK's swing past the cone and twist off a locked axis on the short pigtail and the warrior hair
    /// (PhysXChainTests.AnUnprojectedJointTurnsBackAsTheSdks).</summary>
    const float LimitBias = 0.1f, LockBias = 0.7f;

    /// <summary>The joint's angular rows this substep: a locked swing or twist holds still; a limit near or past its bound
    /// stops a turn past it. Where the projection leaves an angle error, both turn it back.</summary>
    void Rows(int i, int p, bool pd, float h)
    {
        var body = b[i];
        int r = 3 * i;
        Relative(i, out var frame, out float ty, out float tz, out float twist);
        var fy = Vector3.Transform(Vector3.UnitY, frame);
        var fz = Vector3.Transform(Vector3.UnitZ, frame);
        bool lock1 = body.Swing1 <= 1e-6f, lock2 = body.Swing2 <= 1e-6f;
        // the angle projection (point mode only) leaves an error with a threshold above 0, and every error in the other modes
        bool angErr = body.ProjectionMode != 1 || body.ProjectionAngle > 0;
        float back = angErr ? LimitBias / h : 0, hold = angErr ? LockBias / h : 0;
        bool free1 = body.Swing1 >= MathF.PI, free2 = body.Swing2 >= MathF.PI;
        if (lock1) AddRow(i, ref r, fy, -4 * MathF.Atan(ty) * hold, float.NegativeInfinity, float.PositiveInfinity, p, pd);
        if (lock2) AddRow(i, ref r, fz, -4 * MathF.Atan(tz) * hold, float.NegativeInfinity, float.PositiveInfinity, p, pd);
        if (lock1 != lock2)
        {
            // one swing locked: the other turns alone, up to its limit
            float t = lock1 ? tz : ty, lim = lock1 ? body.Swing2 : body.Swing1;
            if (lim < MathF.PI)
            {
                float a = 4 * MathF.Atan(MathF.Abs(t)), err = a - lim;
                if (err > -LimitMargin)
                    AddRow(i, ref r, (lock1 ? fz : fy) * MathF.Sign(t), Bias(-err, h, back), float.NegativeInfinity, 0, p, pd);
            }
        }
        else if (!lock1 && !(free1 && free2))
        {
            float tl = MathF.Sqrt(ty * ty + tz * tz);
            if (tl > 1e-9f)
            {
                float lim = ConeRadius(ty, tz, tl, tan1[i], tan2[i]);
                float err = 4 * (MathF.Atan(tl) - MathF.Atan(lim));
                if (err > -LimitMargin)
                    AddRow(i, ref r, Vector3.Normalize(fy * ty + fz * tz), Bias(-err, h, back), float.NegativeInfinity, 0, p, pd);
            }
        }
        // twist about the child frame's x
        if (body.TwistHigh - body.TwistLow < 2 * MathF.PI - 1e-3f)
        {
            var ax = Vector3.Transform(Vector3.UnitX, Quaternion.Normalize(rot[i] * body.ChildFrame));
            if (body.TwistHigh - body.TwistLow <= 1e-6f)
                AddRow(i, ref r, ax, (0.5f * (body.TwistLow + body.TwistHigh) - twist) * hold, float.NegativeInfinity, float.PositiveInfinity, p, pd);
            else
            {
                if (twist > body.TwistHigh - LimitMargin)
                    AddRow(i, ref r, ax, Bias(body.TwistHigh - twist, h, back), float.NegativeInfinity, 0, p, pd);
                else if (twist < body.TwistLow + LimitMargin)
                    AddRow(i, ref r, ax, -Bias(twist - body.TwistLow, h, back), 0, float.PositiveInfinity, p, pd);
            }
        }
        rowCount[i] = r - 3 * i;
    }

    /// <summary>The share of the joint point's error left after projection that the next substep's point block pulls back,
    /// as a velocity bias error * PointBias / h. INFERRED from the SDK 2.8.4 (no source line): a 1 m test chain with a
    /// projection distance left the same linear joint error under the SDK as under ours with 0.35, and the KMS hair and tail
    /// chains that carry a distance (pony, twin tail, maid tail) swing as wide as under the SDK with it (PhysXChainTests).
    /// Without a threshold the projection leaves no error, so it changes nothing there.</summary>
    const float PointBias = 0.35f;

    /// <summary>The joint's projection (NxD6JointDesc projectionMode, PhysX 2.8.4 NxD6JointDesc.h:287-334): with
    /// NX_JPM_POINT_MINDIST (1, every worn joint of both data sets) the child's turn outside the swing limit or the twist
    /// range is cut back per degree of freedom until it is <see cref="PhysXChainBody.ProjectionAngle"/> outside (the turn
    /// about the body's centre), then its pivot pulled to <see cref="PhysXChainBody.ProjectionDistance"/> of its parent's
    /// anchor; a smaller error is left to the solver. NX_JPM_LINEAR_MINDIST (2) does the distance only, NX_JPM_NONE (0)
    /// nothing. The per-degree cut matches the SDK's (a 1.146 degree twist overshoot at every percentile for an angle of
    /// 0.02); one slerp of the whole turn does not.</summary>
    void Project(int i)
    {
        var body = b[i];
        int mode = body.ProjectionMode;
        int p = body.Parent;
        var anchor = pivot[p] + Vector3.Transform(body.Anchor * scale, rot[p]);
        if (mode != 1 && mode != 2)
        {
            pivot[i] = com[i] - Vector3.Transform(comLocal[i] * scale, rot[i]);
            perr[i] = (pivot[i] - anchor) * (PointBias / MaxStep);
            Place(i);
            return;
        }
        if (mode == 1)
        {
            Relative(i, out var frame, out float ty, out float tz, out float twist);
            float ty0 = ty, tz0 = tz, tw0 = twist;
            bool changed = false;
            if (body.Swing1 <= 1e-6f) { changed |= ty != 0; ty = 0; }
            if (body.Swing2 <= 1e-6f) { changed |= tz != 0; tz = 0; }
            float t1 = tan1[i], t2 = tan2[i];
            if (body.Swing1 > 1e-6f && body.Swing2 > 1e-6f)
            {
                float tl = MathF.Sqrt(ty * ty + tz * tz);
                if (tl > 1e-9f)
                {
                    float lim = ConeRadius(ty, tz, tl, t1, t2);
                    if (tl > lim) { float k = lim / tl; ty *= k; tz *= k; changed = true; }
                }
            }
            else if (body.Swing1 > 1e-6f && MathF.Abs(ty) > t1) { ty = MathF.CopySign(t1, ty); changed = true; }
            else if (body.Swing2 > 1e-6f && MathF.Abs(tz) > t2) { tz = MathF.CopySign(t2, tz); changed = true; }
            if (body.TwistHigh - body.TwistLow < 2 * MathF.PI - 1e-3f)
            {
                float c = Math.Clamp(twist, body.TwistLow, body.TwistHigh);
                if (c != twist) { twist = c; changed = true; }
            }
            if (changed)
            {
                float a = body.ProjectionAngle;
                if (a > 0)   // with 0 (most joints; a negative or NaN angle counts as 0) the turn stays on the limits
                {
                    // each degree of freedom's excess cut back to the angle: a cone's swing along its own direction, a
                    // locked swing axis and the twist each on their own
                    if (body.Swing1 > 1e-6f && body.Swing2 > 1e-6f)
                    {
                        float sl0 = MathF.Sqrt(ty0 * ty0 + tz0 * tz0), sl = MathF.Sqrt(ty * ty + tz * tz);
                        float th0 = 4 * MathF.Atan(sl0), th = 4 * MathF.Atan(sl);
                        if (th0 - th > a && sl0 > 1e-9f) { float k = MathF.Tan((th + a) / 4) / sl0; ty = ty0 * k; tz = tz0 * k; }
                        else { ty = ty0; tz = tz0; }
                    }
                    else
                    {
                        ty = Cut(ty0, ty, a);
                        tz = Cut(tz0, tz, a);
                    }
                    if (MathF.Abs(tw0 - twist) > a) twist += MathF.CopySign(a, tw0 - twist); else twist = tw0;
                }
                var rel = Rel(ty, tz, twist);
                rot[i] = Quaternion.Normalize(frame * rel * Quaternion.Conjugate(body.ChildFrame));
            }
        }
        float d = body.ProjectionDistance;
        if (!(d > 0))
        {
            // 0 (most joints; a negative or NaN distance counts as 0): the pivot sits on the anchor, no error is left
            pivot[i] = anchor;
            perr[i] = Vector3.Zero;
            Place(i);
            return;
        }
        pivot[i] = com[i] - Vector3.Transform(comLocal[i] * scale, rot[i]);
        var e = pivot[i] - anchor;
        float el = e.Length();
        d *= scale;
        if (el > d) pivot[i] = anchor + e * (d / el);
        perr[i] = (pivot[i] - anchor) * (PointBias / MaxStep);   // the point block's bias velocity, the same every iteration
        Place(i);
    }

    /// <summary>One swing axis's quarter-angle tangent <paramref name="t0"/> with its excess over the limited
    /// <paramref name="t"/> cut to the angle <paramref name="a"/>.</summary>
    static float Cut(float t0, float t, float a)
    {
        float th0 = 4 * MathF.Atan(t0), th = 4 * MathF.Atan(t);
        return MathF.Abs(th0 - th) > a ? MathF.Tan((th + MathF.CopySign(a, th0 - th)) / 4) : t0;
    }

    static Quaternion Rel(float ty, float tz, float twist)
    {
        // the swing back from its modified Rodrigues form: w = (1 - |t|²) / (1 + |t|²), (x, y, z) = 2 t / (1 + |t|²)
        float m = ty * ty + tz * tz, d = 1 / (1 + m);
        var sw = new Quaternion(0, 2 * ty * d, 2 * tz * d, (1 - m) * d);
        var (sin, cos) = MathF.SinCos(twist / 2);
        return sw * new Quaternion(sin, 0, 0, cos);
    }

    /// <summary>
    /// PhysX's energy sleep (every worn body has NX_BF_ENERGY_SLEEP_TEST, flags 0x900), for the chain as one island: once no
    /// body's mass-normalised kinetic energy (½v² of its centre plus ½ωᵀIω/m) is over <see cref="SleepEnergy"/> for
    /// <see cref="WakeUpCounter"/> seconds, the chain sleeps and its slow creep stops. A force wakes it: the cape wind's
    /// addForce passes wakeup true (equipmodelforceapplier.cpp:218), so a cape in the wind never sleeps. A sleeping body
    /// stays where it is, and a kinematic move (<paramref name="moved"/>, PhysX's moveGlobalPose) keeps the chain awake
    /// without restarting its count: in the SDK 2.8.4 a rod on a root that creeps 0.001 units a frame stays awake through
    /// the creep and sleeps the frame it stops. A worn chain's root is an animated bone, so a worn chain sleeps only on a
    /// root that holds still.
    /// </summary>
    void Sleep(float h, Vector3 wind, bool moved)
    {
        float e = 0, s2 = scale * scale;
        for (int i = 0; i < b.Length; i++)
        {
            if (b[i].Kinematic) continue;
            var wb = Vector3.Transform(ang[i], Quaternion.Conjugate(rot[i]));
            e = MathF.Max(e, 0.5f * vel[i].LengthSquared() + 0.5f * inertiaPerKg[i].Quad(wb) * s2);
        }
        if (wind != Vector3.Zero || e > SleepEnergy)
        {
            asleep = false;
            wakeLeft = WakeUpCounter;
            return;
        }
        if (asleep) return;
        wakeLeft -= h;
        if (wakeLeft > 0 || moved) return;
        asleep = true;
        for (int i = 0; i < b.Length; i++)
            if (!b[i].Kinematic) vel[i] = ang[i] = Vector3.Zero;
    }

    /// <summary>
    /// How far (radians) the swing turning the frame's x onto <paramref name="dir"/> lies past the joint's swing limits, 0
    /// inside: the cone <see cref="Rows"/> holds (<see cref="ConeRadius"/> in tan(angle/4)); a locked swing allows no turn
    /// toward its side, and with the other swing locked or free each side is bounded alone.
    /// </summary>
    public static float SwingOver(Vector3 dir, Quaternion frame, float s1, float s2)
    {
        var l = Vector3.Normalize(Vector3.Transform(dir, Quaternion.Conjugate(frame)));
        float r = MathF.Sqrt(l.Y * l.Y + l.Z * l.Z);
        if (r < 1e-7f) return l.X > 0 ? 0 : MathF.PI;
        float tl = MathF.Tan(MathF.Atan2(r, l.X) / 4);
        float ty = -l.Z / r * tl, tz = l.Y / r * tl;   // the swing's y and z in tan(angle/4): a turn toward z is about -y
        bool lock1 = s1 <= 1e-6f, lock2 = s2 <= 1e-6f;
        if (lock1 || lock2 || (s1 >= MathF.PI) != (s2 >= MathF.PI))
        {
            static float Side(float t, float lim, bool locked) => MathF.Max(0, 4 * MathF.Atan(MathF.Abs(t)) - (locked ? 0 : lim));
            return MathF.Max(Side(ty, s1, lock1), Side(tz, s2, lock2));
        }
        if (s1 >= MathF.PI) return 0;
        float lim = ConeRadius(ty, tz, tl, MathF.Tan(s1 / 4), MathF.Tan(s2 / 4));
        return MathF.Max(0, 4 * (MathF.Atan(tl) - MathF.Atan(lim)));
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
    public Vector3 NodeOrigin(int i) => Pivot(i) + Vector3.Transform(b[i].Origin * scale, NodeRotation(i));
    /// <summary>Body <paramref name="i"/>'s rotation, carried by its kinematic ancestor's turn since the last substep.</summary>
    public Quaternion NodeRotation(int i)
    {
        int r = root[i];
        return !b[r].Kinematic || kinRot[r] == rot[r] ? rot[i] : Quaternion.Normalize(kinRot[r] * Quaternion.Conjugate(rot[r]) * rot[i]);
    }
    public Vector3 Tip(int i) => Carried(i, tip[i]);
    /// <summary>Body <paramref name="i"/>'s pivot, carried by its kinematic ancestor's move since the last substep.</summary>
    public Vector3 Pivot(int i) => Carried(i, pivot[i]);

    /// <summary>A point of body <paramref name="i"/> at the last substep, moved as its kinematic ancestor has moved since.</summary>
    Vector3 Carried(int i, Vector3 x)
    {
        int r = root[i];
        if (!b[r].Kinematic || kinPos[r] == pivot[r] && kinRot[r] == rot[r]) return x;
        return kinPos[r] + Vector3.Transform(x - pivot[r], kinRot[r] * Quaternion.Conjugate(rot[r]));
    }
    /// <summary>Whether the chain sleeps (<see cref="Sleep"/>).</summary>
    public bool Asleep => asleep;
}
