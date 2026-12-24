using Godot;
using Ms2.Formats.Model;
using N = System.Numerics;

namespace Ms2Godot.Look;

/// <summary>
/// A worn kfm model's NiPhysX chain (<see cref="PhysXChain"/>: a cape, a pony tail, a tail) swung on its skeleton after the
/// model's animation: the kinematic bodies read their animated bones, <see cref="PhysXChainSim"/> moves the dynamic ones in
/// world space, and their bones take the result. The client adds the prop to the field's item PhysX scene when the kfm model
/// loads (CKfmModel::vfunc_33, kfmmodel.cpp:430; MS2EquipItem's SceneName is PhysXItemSceneName, the MS2PhysXSceneForItem
/// entity's) and the PhysX dest writes the actors back to the nodes each frame.
/// <list type="bullet">
/// <item>Gravity is the item scene's (MS2PhysXSceneForItem Gravity, -9.8 m/s² on most fields, <see cref="SceneGravity"/>),
/// straight down, not the field's MS2PhysXScene -40.</item>
/// <item>A cape (an item of ModelGroup type 7, MT) takes the wind of EquipModelWindApplier::OnTick (@0x141209940,
/// equipmodelforceapplier.cpp:156-220): a gust s * dt * (1 - cos(2 pi e / period)) newtons, s 1500, a new period
/// 0.7 + 0.4 * (rand - 0.5) s each time one ends, along (-sin z, cos z, 0) of the wearer's rotation z (the body model's +y),
/// on every dynamic actor. The client's dt is the frame's game time (CMainSystem::GetLastGameTimeDelta, worldservice_1.cpp:9673,
/// down through PC::vfunc_53 and CEquipItem::Update to CKfmModel::vfunc_19, kfmmodel.cpp:660-667), and ours is too
/// (<see cref="PhysXChainSim.WindGust"/>): the force waits for the next 1/60 substep and adds up until one runs, so from 60 fps
/// up each substep is pushed about s/60, and below it harder: a client at 28 fps blows 60/28 times as hard. A
/// crawling wearer (GetCurStateId 3, :171) gets none and its gust clock stands (<see cref="WindGate"/>; a remote PC's
/// StateCrawl, the own PC's Player.MoveState.Crawl).</item>
/// <item>The client has no level of detail or off-screen skip for these; PhysX puts still bodies to sleep (wake 0.4).</item>
/// </list>
/// A pony hair's chain takes the hair's joint rows first (<see cref="PhysXChain.WithPonyJoints"/>, CKfmModel::vfunc_31
/// @0x14143fe10, kfmmodel.cpp:777-788, with the kfm config's physics flag at +0xb8) and the part's scale (partScale).
/// The swing does not collide with the wearer, as in the client: the item scene holds no shape of the wearer. A PC's
/// only PhysX shape is its character controller (collision group 2, groups 0x399, pc.cpp:804-805), which
/// GameObjectController::CreateController (@0x14123f5b0, gameobjectcontrollerphysxhelpers.cpp:110) makes in
/// CPhysXHelper::GetNxScene, cached scene 0, the field's PhysXDefaultSceneName (physxhelper.cpp:421-425,
/// ms2sceneservice.cpp:112-119); the worn prop is in scene 1, PhysXItemSceneName, and two PhysX scenes never touch.
/// A running wearer's cape trails as in the client. A capture of only the client's skinning palette for the Royal Cape
/// 11800018 in a run, with the client at its own frame rate (17-31 fps), gives the attach bone's pose per frame: its forward
/// lean (-14..-22° running, +6..+16° at rest), speed (about 290 u/s) and bob (about 30 units) are ours (-17.5°, 300-350 u/s,
/// 33), and the lean is what trails the cape (PhysXChainTests.ARunningWearersLeanIsWhatTrailsTheCape). In the run the
/// client's hem (L05 / R05) comes within 16 units below Bone01_ in 11% / 4% of the frames, mean -27 / -28 up; this chain on
/// the client's poses at 28 fps gives 10-14% / 7-14% over 20 gust seeds (mean -28), and ours live at 28 fps 13-14% / 6-8%
/// (mean -28). The gust takes the frame's game time in the client too (GetLastGameTimeDelta, worldservice_1.cpp:9673,
/// through PC::vfunc_53 to OnTick), so the hem streams level more often at a lower frame rate: a full D3D9 trace that slowed
/// the client to 10 fps showed it in 38-50% of the run's frames. An earlier screen clip's wider hem is not the chain's: on
/// the skinned vertices the client's run hem is ours.
/// STILL-OPEN:
/// <list type="bullet">
/// <item>the pony joint anchors from NiFloatsExtraData "&lt;joint&gt;0" / "1" are not read: no pony nif of either data set
/// carries them (PhysXChainTests), so the nif's anchors are the client's too.</item>
/// </list>
/// Chains in npc nifs (11000041_warrior, 4 bodies) get no swing, as in the client: only an entity whose flat model contains
/// PhysXProp gets its nif's PhysX prop (PropService::HandleSceneGraphAddedMessage), a field actor's model is "GameObject"
/// (WorldService::CreateObjectEntity @0x141bbaf00, worldservice_1.cpp:3042-3045; pcbase.cpp:795), which has none, and a worn
/// item's is MS2EquipItem (CEquipModel::FUN_141201780, equipmodel.cpp:852), which has it
/// (PhysXChainTests.OnlyWornItemModelsCarryThePhysXProp).
/// No allocation per frame: one skeleton transform read, a pose read per kinematic bone and a pose write per dynamic bone.
/// </summary>
public sealed partial class ChainSwing : SkeletonModifier3D
{
    /// <summary>The field's item scene gravity (units/s², negative), the MS2PhysXSceneForItem's; set by the field.</summary>
    public static float SceneGravity = PhysXChainSim.ItemSceneGravity;

    // client constants 0x2ff8 (strength), 0x2fa0 (base period), 0x2f48 (variance) (unit_1402ab440_constantsblocks.cpp:867-869)
    const float WindStrength = 1500f, WindPeriod = 0.7f, WindVariance = 0.4f;
    const float PhysXToWorld = 100f;   // NiPhysXProp PhysX to World Scale of every item prop

    readonly PhysXChain chain;
    readonly PhysXChainSim sim;
    readonly Skeleton3D skeleton;
    readonly Node3D windFrame;
    readonly WindGate gate;
    readonly float rootScale;
    float partScale;
    readonly float[] boneScale;
    float windElapsed, windPeriod;

    /// <summary>For the engine's script instancing only; a swing is made with its chain.</summary>
    public ChainSwing() { }

    /// <param name="skeleton">The worn model's skeleton (this node's parent).</param>
    /// <param name="windFrame">The wearer's body model node whose +y the wind blows along (a cape), else null.</param>
    /// <param name="partScale">A pony hair part's scale over its self node's rest scale (the hair data's a[0], which the part's
    /// self node takes, EquipApplier.AttachKfm), when every body of the chain hangs under that node; else 1. The client
    /// scales the joints' anchors by the model scale (CKfmModel::vfunc_21, ponytailphysxhelper.cpp:1131-1146), so the sim
    /// and the swung bones take it.</param>
    public ChainSwing(PhysXChain chain, ModelData md, Skeleton3D skeleton, Node3D windFrame, float partScale = 1, WindGate gate = null)
    {
        this.gate = gate;
        Name = "ChainSwing";
        this.chain = chain;
        this.skeleton = skeleton;
        this.windFrame = windFrame;
        sim = new PhysXChainSim(chain);
        // the PhysX scene is the model root's parent space; the skeleton is under the root (the Model node carries RootLocal)
        rootScale = (float)md.RootLocal.S;
        if (!(rootScale > 0)) rootScale = 1;
        boneScale = new float[chain.Bodies.Length];
        restScale = new float[chain.Bodies.Length];
        for (int i = 0; i < restScale.Length; i++)
        {
            float s = (float)md.Bones[chain.Bodies[i].Bone].World.S;
            restScale[i] = s > 0 ? s : 1;
        }
        SetPartScale(partScale);
    }

    readonly float[] restScale;

    /// <summary>The part's scale changed on the worn model (CPonyTailPhysXHelper::UpdateModelPhysXValues runs again). A part of
    /// size 0 (a hair whose data was never written) draws nothing and swings nothing: its bones have no turn to read.</summary>
    public void SetPartScale(float scale)
    {
        partScale = scale;
        for (int i = 0; i < boneScale.Length; i++) boneScale[i] = restScale[i] * partScale;
    }

    /// <summary>The simulation, for checks.</summary>
    public PhysXChainSim Sim => sim;

#if MS2_TESTHOOKS
    /// <summary>For the bench (ChainSwingCheck): the modifiers' runs, their time (Stopwatch ticks) and the managed bytes they
    /// allocated, every swing together, on the main thread.</summary>
    public static long Runs, Ticks, Bytes;
#endif

    public override void _ProcessModificationWithDelta(double delta)
    {
        if (sim == null) return;
#if MS2_TESTHOOKS
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp(), b0 = System.GC.GetAllocatedBytesForCurrentThread();
        Swing(delta);
        Bytes += System.GC.GetAllocatedBytesForCurrentThread() - b0;
        Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        Runs++;
#else
        Swing(delta);
#endif
    }

    void Swing(double delta)
    {
        if (!(partScale > 0)) return;
        var g = skeleton.GlobalTransform;
        float worldScale = g.Basis.X.Length();
        if (!(worldScale > 0)) return;
        sim.Scale = worldScale / rootScale * partScale;
        var gq = g.Basis.GetRotationQuaternion();
        var b = chain.Bodies;
        for (int i = 0; i < b.Length; i++)
        {
            if (!b[i].Kinematic) continue;
            var p = skeleton.GetBoneGlobalPose(b[i].Bone);
            sim.SetKinematic(i, V(g * p.Origin), Q(gq * p.Basis.GetRotationQuaternion()));
        }
        sim.Simulate((float)delta, new N.Vector3(0, SceneGravity, 0), Wind((float)delta));
        var gi = g.AffineInverse();
        var gqi = gq.Inverse();
        for (int i = 0; i < b.Length; i++)
        {
            if (b[i].Kinematic) continue;
            var rot = gqi * G(sim.NodeRotation(i));
            float s = boneScale[i];
            skeleton.SetBoneGlobalPose(b[i].Bone, new Transform3D(new Basis(rot).Scaled(new Vector3(s, s, s)), gi * G(sim.NodeOrigin(i))));
        }
    }

    /// <summary>The cape wind's force this frame (kg·units/s²), zero without a wind frame.</summary>
    N.Vector3 Wind(float dt)
    {
        if (windFrame == null) return N.Vector3.Zero;
        if (gate?.Still?.Invoke() == true) return N.Vector3.Zero;   // a crawling wearer: no gust, the clock stands (OnTick returns first)
        if (!(windElapsed < windPeriod))
        {
            windPeriod = WindPeriod + WindVariance * (GD.Randf() - 0.5f);
            windElapsed = 0;
        }
        float gust = PhysXChainSim.WindGust(WindStrength, dt, windElapsed, windPeriod);   // scales with the frame time, as the client's (a hitch cut to 8/60 s)
        if (dt > 0 && float.IsFinite(dt)) windElapsed += dt;
        var dir = windFrame.GlobalTransform.Basis.Y;
        dir.Y = 0;
        float len = dir.Length();
        return len > 1e-6f ? V(dir * (gust * PhysXToWorld / len)) : N.Vector3.Zero;
    }

    static N.Vector3 V(Vector3 v) => new(v.X, v.Y, v.Z);
    static N.Quaternion Q(Quaternion q) => new(q.X, q.Y, q.Z, q.W);
    static Vector3 G(N.Vector3 v) => new(v.X, v.Y, v.Z);
    static Quaternion G(N.Quaternion q) => new(q.X, q.Y, q.Z, q.W);
}

/// <summary>Whether a wearer's capes take no wind now (EquipModelWindApplier::OnTick returns on GetCurStateId 3, StateCrawl,
/// equipmodelforceapplier.cpp:171); one per look, set by the wearer's owner (EquipApplier.SetWindStill).</summary>
public sealed class WindGate
{
    public System.Func<bool> Still;
}
