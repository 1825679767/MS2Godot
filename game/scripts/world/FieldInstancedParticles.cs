using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2Godot.Net;

namespace Ms2Godot.World;

/// <summary>
/// The particle systems of one hardware instancing of static field models (FieldBuilder.InstancedParticleBatches).
/// <para>
/// A static entity is updated only when it enters the world and on a property change, and an emitter emits nothing on its
/// first update, so a static model's particle systems draw nothing of their own. One in an instancing (a batch of two or
/// more, HardwareInstancingService::BuildInstancings, hardwareinstancingservice.cpp:830-904) is drawn by the instancing.
/// Each copy's systems are swapped for an instance of the instancing source's (EntityInstancing::FUN_1411c58d0,
/// entityinstancing.cpp:226-262), so every copy in the instancing draws the source's particles at its own transform.
/// </para>
/// <para>
/// The source's meshes, the particle systems with them, are updated at the game time only when the instancing is dirty
/// and its bound is in the frustum: MeshInstancing::UpdateIfVisible and UpdateNodes, meshinstancing.cpp:114-142, run from
/// HardwareInstancingService::FUN_1413d47b0, hardwareinstancingservice.cpp:610-636. UseInstancingUpdate (flag26,
/// MeshInstancing::Init, meshinstancing.cpp:62) updates the root every frame, not the source's meshes, so it does not
/// run them.
/// </para>
/// <para>
/// A copy leaves the instancing and makes it dirty (EntityInstancing::HideEntity, entityinstancing.cpp:299-329) in these cases:
/// <list type="bullet">
/// <item>when a trigger fade starts to hide it (WorldService, worldservice_1.cpp:8377-8379);</item>
/// <item>on a switch (WorldService::HideEntities, worldservice_1.cpp:8726).</item>
/// </list>
/// It goes back, dirty again (EntityInstancing::ShowEntity, entityinstancing.cpp:331-366), when a fade that shows it ends
/// (CEntityShower::vfunc_2, alphaanimation.cpp:640).
/// </para>
/// <para>
/// So a trigger that keeps switching an instancing's copies (02000331's footprints, a random one every 100 ms) keeps its
/// shared beams running. An instancing nothing switches never updates and draws no particles.
/// </para>
/// <para>
/// Here the shared simulation is one EffectInstance at the first copy's place, drawn at each copy now in the instancing
/// (EffectInstance.SetCopies). It does not process: it is stepped by the game time since its last step, once a frame while
/// the batch is dirty and in view. Off screen, or with no change, it costs nothing per frame.
/// </para>
/// </summary>
public sealed partial class FieldInstancedParticles : Node3D
{
    readonly EffectInstance fx;
    readonly Transform3D[] delta;      // each copy's transform in the effect's z space (EffectInstance.CopyDelta)
    readonly bool[] inBatch;
    readonly Transform3D[] drawn;      // the copies now in the instancing, for SetCopies
    readonly Vector3 centre;           // the centre of the copies' origins here
    readonly float spread, scale;      // the radius of the copies' origins around it; the largest copy scale
    float reach;                       // how far the systems reach from a copy's origin here (SystemsReach at the largest scale)
    bool dirty, copiesChanged; ulong last;

    /// <summary>Steps taken (each one update of the instancing source), for the scene checks.</summary>
    public int Steps { get; private set; }
    /// <summary>Stopwatch ticks spent in the steps (Stopwatch.Frequency per second), for the perf check.</summary>
    public long StepTicks { get; private set; }
    /// <summary>The copies drawn, as of the last step.</summary>
    public int Drawn { get; private set; }
    public EffectInstance Effect => fx;
    /// <summary>The bound tested against the frustum, in world space: its centre, the radius of the copies' origins around
    /// it, and that grown by the systems' reach (checks).</summary>
    public Vector3 BoundCentre => GlobalTransform * centre;
    public float OriginsRadius => spread;
    public float BoundRadius => spread + reach;

    public FieldInstancedParticles(ModelBuilder builder, EffectScene scene, IReadOnlyList<FieldEntity> members, int seed)
    {
        int n = members.Count;
        var place = new Transform3D[n];
        for (int i = 0; i < n; i++) place[i] = EffectInstance.Placed(FieldBuilder.ToGodotPoint(members[i].Position), ModelBuilder.ToGodot(members[i].EffectSpace));
        delta = new Transform3D[n]; inBatch = new bool[n]; drawn = new Transform3D[n];
        var lo = place[0].Origin; var hi = lo;
        for (int i = 0; i < n; i++)
        {
            delta[i] = EffectInstance.CopyDelta(place[0], place[i]);
            inBatch[i] = true;
            lo = lo.Min(place[i].Origin); hi = hi.Max(place[i].Origin);
            var b = place[i].Basis;
            scale = MathF.Max(scale, MathF.Max(b.X.Length(), MathF.Max(b.Y.Length(), b.Z.Length())));
        }
        centre = (lo + hi) * 0.5f;
        spread = (hi - lo).Length() * 0.5f;
        fx = new EffectInstance(scene, builder, 1e7f, seed, cycleLit: true)
        {
            Name = "Particles",
            Position = FieldBuilder.ToGodotPoint(members[0].Position),
            FileSpace = ModelBuilder.ToGodot(members[0].EffectSpace),
            ProcessMode = ProcessModeEnum.Disabled,
        };
        AddChild(fx);
        reach = fx.SystemsReach() * scale;
        Copies();
        SetProcess(false);
    }

    /// <summary>Copy <paramref name="i"/> joins (a fade that shows it ended, or a switch) or leaves (a fade that hides it
    /// started, or a switch) the instancing: the batch is dirty, and the next step draws the copies now in it.</summary>
    public void Set(int i, bool shown)
    {
        if (inBatch[i] == shown) return;
        inBatch[i] = shown;
        copiesChanged = true;
        dirty = true;
        SetProcess(true);
    }

    void Copies()
    {
        copiesChanged = false;
        int k = 0;
        for (int i = 0; i < inBatch.Length; i++) if (inBatch[i]) drawn[k++] = delta[i];
        Drawn = k;
        fx.SetCopies(drawn, k);
    }

    public override void _EnterTree() => last = Time.GetTicksUsec();

    public override void _Process(double delta)
    {
        if (!dirty) { SetProcess(false); return; }
        if (!InView()) return;
        // the instancing source's meshes take the game time (UpdateNodes(dTime)): the time since its last update
        ulong now = Time.GetTicksUsec();
        float dt = (now - last) / 1e6f;
        last = now;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (copiesChanged) Copies();
        fx.StepBy(dt);
        reach = fx.SystemsReach() * scale;
        StepTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        Steps++;
        dirty = false;
        SetProcess(false);
    }

    /// <summary>The bounding sphere against the camera's four side planes (CameraMgr::IsSphereInFrustum on the root's world
    /// bound, meshinstancing.cpp:116). Those planes meet at the eye, so a sphere behind the camera fails them too. The
    /// root's bound merges each copy's world bound, its particle systems' with it (NiMeshHWInstance::UpdateWorldBound,
    /// NiMeshHWInstance.cpp:70-74): here the copies' origins grown by the systems' reach as of the last step, so a copy
    /// whose particles are in view while its origin is not still steps the instancing.</summary>
    bool InView()
    {
        var cam = GetViewport()?.GetCamera3D();
        if (cam == null) return true;
        var c = GlobalTransform * centre;
        var m = cam.GetCameraProjection() * new Projection(cam.GlobalTransform.AffineInverse());
        // rows of the combined matrix (Projection is column-major: X, Y, Z, W columns)
        var r0 = new Vector4(m.X.X, m.Y.X, m.Z.X, m.W.X);
        var r1 = new Vector4(m.X.Y, m.Y.Y, m.Z.Y, m.W.Y);
        var r3 = new Vector4(m.X.W, m.Y.W, m.Z.W, m.W.W);
        return Inside(r3 + r0, c) && Inside(r3 - r0, c) && Inside(r3 + r1, c) && Inside(r3 - r1, c);
    }

    bool Inside(Vector4 p, Vector3 c)
    {
        float l = new Vector3(p.X, p.Y, p.Z).Length();
        if (l < 1e-12f) return true;
        return (p.X * c.X + p.Y * c.Y + p.Z * c.Z + p.W) / l >= -(spread + reach);
    }
}
