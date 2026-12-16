using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2Godot.Net;

namespace Ms2Godot.World;

/// <summary>
/// Drives sequence-controlled particle systems and KF texture transforms on a KFM actor placed by <see cref="FieldNpcs"/>.
/// Matches the client's <c>MS2ActorManager</c> / <c>NiControllerManager</c> pose-handler binding
/// (<c>NiMultiTargetPoseHandler::FillInfo</c>, NiMultiTargetPoseHandler.cpp:1093-1220;
/// <c>NiPSEmitParticlesCtlr::UpdateValue</c>, NiPSEmitParticlesCtlr.cpp:95-137;
/// <c>NiPSForceBoolCtlr::UpdateValue</c>, NiPSForceBoolCtlr.cpp:69-105;
/// <c>NiTextureTransformController::UpdateValue</c>, NiTextureTransformController.cpp:146-162):
/// <list type="bullet">
/// <item>reuses <see cref="EffectInstance"/> for <c>NiPSParticleSystem</c> and <c>NiPSMeshParticleSystem</c>, bound to
/// the actor's <see cref="Skeleton3D"/> so bone-attached systems, emitters and forces follow the live pose;</item>
/// <item>evaluates <see cref="KfAnimation.TextureTransforms"/> per instance into <c>SEQ_UV</c> shader parameters without
/// copying materials per frame; mesh and glow materials stay shared across instances until an instance actually animates;</item>
/// <item>listens to <see cref="AnimationMixer.AnimationStarted"/> (plus direct <see cref="NotifyPlay"/> on forced
/// restarts) so chain transitions rebind automatically with 0 B/frame allocation in <see cref="_Process"/>;</item>
/// <item>disables <see cref="_Process"/> whenever no particles are alive, no emitter can emit, and no UV curve is moving
/// (0 ms/frame idle).</item>
/// </list>
/// </summary>
public sealed partial class ActorSeqEffects : Node
{
    static readonly NodePath ModelPath = "Model";
    static readonly NodePath SkeletonPath = "Model/" + ModelBuilder.SkeletonName;
    static readonly Vector3 IdR0 = new(1f, 0f, 0f);
    static readonly Vector3 IdR1 = new(0f, 1f, 0f);
    // compact slot order: 0 base (map 0), 1 glow (map 4), 2 normal (map 6), 3 gloss (map 3), 4 detail (map 2)
    static readonly string[] MapSlotNames = { "base", "glow", "normal", "gloss", "detail" };
    static readonly StringName[] ParamR0 = { ShaderParam.SeqBaseR0, ShaderParam.SeqGlowR0, ShaderParam.SeqNormalR0, ShaderParam.SeqGlossR0, ShaderParam.SeqDetailR0 };
    static readonly StringName[] ParamR1 = { ShaderParam.SeqBaseR1, ShaderParam.SeqGlowR1, ShaderParam.SeqNormalR1, ShaderParam.SeqGlossR1, ShaderParam.SeqDetailR1 };
    static readonly int[] GlowMaskBit = { 1, 2, 0, 0, 4 };

    sealed class UvMeshSlot
    {
        public ModelMesh ModelMesh;
        public MeshInstance3D Mesh;
        public MeshInstance3D GlowMesh;
        public ShaderMaterial OwnMat;
        public ShaderMaterial OwnGlowMat;
        public readonly TexTransform[] Transforms = new TexTransform[5];
        public readonly Vector3[] LastR0 = { IdR0, IdR0, IdR0, IdR0, IdR0 };
        public readonly Vector3[] LastR1 = { IdR1, IdR1, IdR1, IdR1, IdR1 };
        public int DirtyMask;
        public int GlowMask;
    }

    struct BoundUvOp
    {
        public UvMeshSlot Slot;
        public TexTransform Transform;
        public int CompactMap;
        public int Operation;
        public Func<double, double> Curve;
    }

    /// <summary>Optional per-frame profiler hook (perf checks): sums managed bytes, wall ticks, and active actor ticks.</summary>
    public static bool Count;
    public static long CountBytes, CountTicks, CountInstances;

    Node3D actorRoot;
    Node3D body;
    ModelData md;
    Skeleton3D skel;
    AnimationPlayer player;
    EffectScene particleScene;
    ModelBuilder builder;
    int seed;

    EffectInstance fx;
    readonly Dictionary<StringName, KfAnimation> seqs = new();
    UvMeshSlot[] uvSlots;
    readonly List<BoundUvOp> activeUvOps = new();
    readonly List<UvMeshSlot> activeUvMeshes = new();
    readonly float[] matBuf = new float[6];
    bool uvAnimating;

    double curSeqDuration;
    double lastSeqPos;
    bool wasPlaying;
    bool clampedEnded;
    bool hooked;

    /// <summary>The actor's particle effect instance once created, or null while idle with no free-running emitters.</summary>
    public EffectInstance Particles => fx;

    /// <summary>True when at least one particle is currently live on this actor.</summary>
    public bool HasLiveParticles => fx != null && fx.HasLiveParticles;

    /// <summary>Number of per-instance material copies created for animated KF texture transforms on this actor.</summary>
    public int MaterialCopies { get; private set; }

    public ActorSeqEffects()
    {
        Name = "ActorSeqEffects";
        // run after AnimationPlayer (priority 0) has updated CurrentAnimationPosition and Skeleton3D bone poses
        ProcessPriority = 1;
    }

    internal void Init(Node3D actorRoot, Node3D body, ModelData md, AnimationPlayer player, EffectScene particles, ModelBuilder builder, int seed)
    {
        this.actorRoot = actorRoot;
        this.body = body;
        this.md = md;
        this.player = player;
        particleScene = particles;
        this.builder = builder;
        this.seed = seed;
        skel = body.GetNodeOrNull<Skeleton3D>(SkeletonPath);

        if (player != null)
        {
            player.AnimationStarted += OnAnimationStarted;
            hooked = true;
        }

        if (EffectInstance.SceneHasFreeRunning(particleScene))
        {
            EnsureParticles();
            fx.BindSequence(null, 0, forceRestart: true);
            SetProcess(true);
        }
        else
        {
            SetProcess(false);
        }
    }

    /// <summary>Associates an <see cref="AnimationPlayer"/> library clip name with its source <see cref="KfAnimation"/>
    /// (only non-null when the KF carries particle or texture-transform evaluators).</summary>
    public void Register(StringName animName, KfAnimation kf)
    {
        if (kf != null) seqs[animName] = kf;
        else seqs.Remove(animName);
    }

    /// <summary>Called by <see cref="FieldNpcs"/> immediately after <c>player.Play</c> / <c>Seek</c> so initial plays and
    /// forced restarts (<c>bForce = true</c>) bind even when Godot does not re-emit <c>AnimationStarted</c>.</summary>
    public void NotifyPlay(StringName animName, bool forceRestart)
    {
        seqs.TryGetValue(animName, out var kf);
        Bind(kf, 0.0, forceRestart);
    }

    void OnAnimationStarted(StringName animName)
    {
        seqs.TryGetValue(animName, out var kf);
        Bind(kf, 0.0, forceRestart: false);
    }

    void Bind(KfAnimation kf, double time, bool forceRestart)
    {
        curSeqDuration = kf != null ? kf.Duration : 0.0;
        lastSeqPos = time;
        wasPlaying = true;
        clampedEnded = false;

        if (particleScene != null)
        {
            if (fx != null || SequenceCanEmit(kf))
            {
                EnsureParticles();
                fx.BindSequence(kf, time, forceRestart);
            }
        }

        BindUv(kf, time);
        UpdateProcess();
    }

    static bool SequenceCanEmit(KfAnimation kf)
    {
        if (kf == null) return false;
        var list = kf.ParticleEmits;
        for (int i = 0; i < list.Count; i++)
            if (list[i].CanEmit) return true;
        return false;
    }

    void EnsureParticles()
    {
        if (fx != null || particleScene == null) return;
        fx = new EffectInstance(particleScene, builder, 1e7f, seed, cycleLit: true)
        {
            Name = "ActorParticles",
            ProcessMode = ProcessModeEnum.Disabled,
        };
        body.AddChild(fx);
        if (skel != null) fx.SetSkeleton(skel, md);
    }

    static int CompactMapOf(int nifMap) => nifMap switch
    {
        0 => 0,   // base
        4 => 1,   // glow
        6 => 2,   // normal
        3 => 3,   // gloss
        2 => 4,   // detail
        _ => -1,
    };

    void EnsureUvSlots()
    {
        if (uvSlots != null || md == null) return;
        var model = body?.GetNodeOrNull<Node3D>(ModelPath);
        if (model == null) { uvSlots = Array.Empty<UvMeshSlot>(); return; }
        var list = new List<UvMeshSlot>();
        for (int i = 0; i < md.Meshes.Count; i++)
        {
            var m = md.Meshes[i];
            if (!m.HasSeqUv) continue;
            string path = ModelBuilder.MeshNodePath(md, m);
            var mi = model.GetNodeOrNull<MeshInstance3D>(path);
            if (mi == null) continue;
            var glow = model.GetNodeOrNull<MeshInstance3D>(path + ModelBuilder.GlowSuffix);
            list.Add(new UvMeshSlot { ModelMesh = m, Mesh = mi, GlowMesh = glow });
        }
        uvSlots = list.Count > 0 ? list.ToArray() : Array.Empty<UvMeshSlot>();
    }

    void BindUv(KfAnimation kf, double time)
    {
        activeUvOps.Clear();
        activeUvMeshes.Clear();
        uvAnimating = false;
        if (kf == null || kf.TextureTransforms.Count == 0) return;

        EnsureUvSlots();
        if (uvSlots == null || uvSlots.Length == 0) return;

        var tts = kf.TextureTransforms;
        for (int i = 0; i < tts.Count; i++)
        {
            var tt = tts[i];
            if (tt.ShaderMap) continue;
            int cm = CompactMapOf(tt.Map);
            if (cm < 0) continue;
            for (int si = 0; si < uvSlots.Length; si++)
            {
                var slot = uvSlots[si];
                if (slot.ModelMesh.Name != tt.Node) continue;
                var tr = slot.Transforms[cm];
                if (tr == null)
                {
                    var key = MapSlotNames[cm];
                    var src = slot.ModelMesh.Maps.TryGetValue(key, out var tm) ? tm.Transform : null;
                    tr = new TexTransform();
                    if (src != null) tr.CopyFrom(src);
                    slot.Transforms[cm] = tr;
                }
                activeUvOps.Add(new BoundUvOp { Slot = slot, Transform = tr, CompactMap = cm, Operation = tt.Operation, Curve = tt.Curve });
                if (!activeUvMeshes.Contains(slot)) activeUvMeshes.Add(slot);
            }
        }
        if (activeUvOps.Count == 0) return;

        // apply initial pose immediately so frame 0 (and constant-only sequences) match before any tick
        StepUv(time);

        if (curSeqDuration > 1e-6)
        {
            for (int i = 0; i < activeUvOps.Count; i++)
            {
                var curve = activeUvOps[i].Curve;
                double v0 = curve(0.0);
                for (int k = 1; k <= 16; k++)
                {
                    if (Math.Abs(curve(curSeqDuration * k / 16.0) - v0) > 1e-6) { uvAnimating = true; break; }
                }
                if (uvAnimating) break;
            }
        }
    }

    void StepUv(double time)
    {
        int n = activeUvOps.Count;
        for (int i = 0; i < n; i++)
        {
            var op = activeUvOps[i];
            op.Transform.Set(op.Operation, (float)op.Curve(time));
            op.Slot.DirtyMask |= 1 << op.CompactMap;
        }
        int m = activeUvMeshes.Count;
        for (int i = 0; i < m; i++)
        {
            var slot = activeUvMeshes[i];
            int dirty = slot.DirtyMask;
            if (dirty == 0) continue;
            slot.DirtyMask = 0;
            for (int cm = 0; cm < 5; cm++)
            {
                if ((dirty & (1 << cm)) == 0) continue;
                slot.Transforms[cm].Rows(matBuf);
                var r0 = new Vector3(matBuf[0], matBuf[1], matBuf[2]);
                var r1 = new Vector3(matBuf[3], matBuf[4], matBuf[5]);
                if (r0 == slot.LastR0[cm] && r1 == slot.LastR1[cm]) continue;
                slot.LastR0[cm] = r0;
                slot.LastR1[cm] = r1;
                if (cm < 4)
                {
                    var mat = EnsureMeshMat(slot);
                    if (mat != null)
                    {
                        mat.SetShaderParameter(ParamR0[cm], r0);
                        mat.SetShaderParameter(ParamR1[cm], r1);
                    }
                }
                int gbit = GlowMaskBit[cm];
                if (gbit != 0 && slot.GlowMesh != null)
                {
                    var gmat = EnsureGlowMat(slot);
                    if (gmat != null)
                    {
                        gmat.SetShaderParameter(ParamR0[cm], r0);
                        gmat.SetShaderParameter(ParamR1[cm], r1);
                        if ((slot.GlowMask & gbit) == 0)
                        {
                            slot.GlowMask |= gbit;
                            gmat.SetShaderParameter(ShaderParam.SeqUvMask, slot.GlowMask);
                        }
                    }
                }
            }
        }
    }

    ShaderMaterial EnsureMeshMat(UvMeshSlot slot)
    {
        if (slot.Mesh == null || !IsInstanceValid(slot.Mesh)) return null;
        var cur = slot.Mesh.GetSurfaceOverrideMaterial(0) as ShaderMaterial;
        if (cur != null && ReferenceEquals(cur, slot.OwnMat)) return cur;
        var src = cur ?? slot.Mesh.Mesh?.SurfaceGetMaterial(0) as ShaderMaterial;
        if (src == null) return null;
        var form = ModelBuilder.SeqUvForm(src.Shader);
        if (form == null) return null;
        var copy = MaterialCopy.Of(src);
        copy.Shader = form;
        slot.Mesh.SetSurfaceOverrideMaterial(0, copy);
        slot.OwnMat = copy;
        MaterialCopies++;
        return copy;
    }

    ShaderMaterial EnsureGlowMat(UvMeshSlot slot)
    {
        if (slot.GlowMesh == null || !IsInstanceValid(slot.GlowMesh)) return null;
        var cur = slot.GlowMesh.MaterialOverride as ShaderMaterial;
        if (cur != null && ReferenceEquals(cur, slot.OwnGlowMat)) return cur;
        if (cur == null) return null;
        var form = ModelBuilder.SeqUvForm(cur.Shader);
        if (form == null) return null;
        var copy = MaterialCopy.Of(cur);
        copy.Shader = form;
        slot.GlowMesh.MaterialOverride = copy;
        slot.OwnGlowMat = copy;
        MaterialCopies++;
        return copy;
    }

    void UpdateProcess()
    {
        bool needFx = fx != null && (fx.HasLiveParticles || fx.HasFreeRunningEmitters || (fx.HasActiveEmission && !clampedEnded));
        bool needUv = uvAnimating && !clampedEnded;
        SetProcess(needFx || needUv);
    }

    public override void _Process(double delta)
    {
        if (actorRoot != null && !actorRoot.IsVisibleInTree()) return;
        long b0 = Count ? GC.GetAllocatedBytesForCurrentThread() : 0;
        long s0 = Count ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;

        double pos = lastSeqPos;
        if (player != null)
        {
            if (player.IsPlaying())
            {
                pos = player.CurrentAnimationPosition;
                lastSeqPos = pos;
                wasPlaying = true;
                clampedEnded = false;
            }
            else if (wasPlaying)
            {
                // clamped sequence finished on this frame: advance to its end once so final-frame births and UVs still apply
                wasPlaying = false;
                clampedEnded = true;
                if (curSeqDuration > lastSeqPos) pos = lastSeqPos = curSeqDuration;
            }
        }

        if (fx != null) fx.StepSequence((float)delta, pos);
        if (uvAnimating) StepUv(pos);
        UpdateProcess();

        if (Count)
        {
            CountTicks += System.Diagnostics.Stopwatch.GetTimestamp() - s0;
            CountBytes += GC.GetAllocatedBytesForCurrentThread() - b0;
            CountInstances++;
        }
    }

    public override void _ExitTree()
    {
        if (hooked && player != null && GodotObject.IsInstanceValid(player))
        {
            player.AnimationStarted -= OnAnimationStarted;
            hooked = false;
        }
    }
}
