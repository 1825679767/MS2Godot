using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2Godot.Net;

namespace Ms2Godot.World;

/// <summary>
/// Drives sequence-controlled particle systems (and, when present, KF texture transforms) on a KFM actor placed by
/// <see cref="FieldNpcs"/>. Matches the client's <c>MS2ActorManager</c> / <c>NiControllerManager</c> pose-handler
/// binding (<c>NiMultiTargetPoseHandler::FillInfo</c>, NiMultiTargetPoseHandler.cpp:1093-1220;
/// <c>NiPSEmitParticlesCtlr::UpdateValue</c>, NiPSEmitParticlesCtlr.cpp:95-137;
/// <c>NiPSForceBoolCtlr::UpdateValue</c>, NiPSForceBoolCtlr.cpp:69-105):
/// <list type="bullet">
/// <item>reuses <see cref="EffectInstance"/> for <c>NiPSParticleSystem</c> and <c>NiPSMeshParticleSystem</c>, bound to
/// the actor's <see cref="Skeleton3D"/> so bone-attached systems, emitters and forces follow the live pose;</item>
/// <item>listens to <see cref="AnimationMixer.AnimationStarted"/> (plus direct <see cref="NotifyPlay"/> on forced
/// restarts) so chain transitions rebind automatically with 0 B/frame allocation in <see cref="_Process"/>;</item>
/// <item>disables <see cref="_Process"/> whenever no particles are alive and no emitter can emit (0 ms/frame idle).</item>
/// </list>
/// </summary>
public sealed partial class ActorSeqEffects : Node
{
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
    double curSeqDuration;
    double lastSeqPos;
    bool wasPlaying;
    bool clampedEnded;
    bool hooked;

    /// <summary>The actor's particle effect instance once created, or null while idle with no free-running emitters.</summary>
    public EffectInstance Particles => fx;

    /// <summary>True when at least one particle is currently live on this actor.</summary>
    public bool HasLiveParticles => fx != null && fx.HasLiveParticles;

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
        skel = body.GetNodeOrNull<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);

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

    void UpdateProcess()
    {
        bool needFx = fx != null && (fx.HasLiveParticles || fx.HasFreeRunningEmitters || (fx.HasActiveEmission && !clampedEnded));
        SetProcess(needFx);
    }

    public override void _Process(double delta)
    {
        if (actorRoot != null && !actorRoot.IsVisibleInTree()) return;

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
                // clamped sequence finished on this frame: advance to its end once so final-frame births still fire
                wasPlaying = false;
                clampedEnded = true;
                if (curSeqDuration > lastSeqPos) pos = lastSeqPos = curSeqDuration;
            }
        }

        if (fx != null) fx.StepSequence((float)delta, pos);
        UpdateProcess();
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
