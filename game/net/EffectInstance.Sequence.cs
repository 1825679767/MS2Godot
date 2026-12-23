using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;

namespace Ms2Godot.Net;

public sealed partial class EffectInstance
{
    // ---- KFM actor skeleton binding and sequence-driven particle control ----
    Skeleton3D actorSkel;
    Transform3D actorRootLocal = Transform3D.Identity;
    int[] nodeBone;
    KfAnimation activeSeq;
    bool seqBound;
    double seqTime, seqLastTime = double.NegativeInfinity;

    /// <summary>
    /// Binds this particle effect to a KFM actor's animated <see cref="Skeleton3D"/> so particle systems, emitters and
    /// forces attached to animated bones follow the actor's live pose (<c>NiNode</c> world transforms in the same scene graph,
    /// <c>MS2ActorManager::Clone</c>, ms2actormanager.cpp:167-209). Call once after construction before stepping.
    /// </summary>
    public void SetSkeleton(Skeleton3D skel, ModelData md)
    {
        if (skel == null || md == null) return;
        actorSkel = skel;
        actorRootLocal = ModelBuilder.ToGodot(md.RootLocal);
        int nc = scene.Nodes.Count;
        nodeBone = new int[nc];
        Array.Fill(nodeBone, -1);
        var byBlock = new Dictionary<int, int>(md.Bones.Count);
        for (int b = 0; b < md.Bones.Count; b++) byBlock[md.Bones[b].Block] = b;
        for (int i = 0; i < nc; i++)
            if (byBlock.TryGetValue(scene.Nodes[i].Block, out int bone)) nodeBone[i] = bone;
        // any node mapped to a bone or descending from one moves with the skeleton
        var dyn = new bool?[nc];
        bool Dyn(int i) => i >= 0 && (dyn[i] ??= nodeBone[i] >= 0 || scene.Nodes[i].Anim != null || scene.Nodes[i].Billboard || Dyn(scene.Nodes[i].Parent));
        int count = 0;
        for (int i = 0; i < nc; i++) if (Dyn(i)) count++;
        dynNodes = new int[count];
        for (int i = 0, k = 0; i < nc; i++) if (Dyn(i)) dynNodes[k++] = i;
        foreach (var ps in systems)
            if (!ps.Def.WorldSpace && Dyn(ps.Def.Node)) { ps.FollowNode = true; ps.HaveSys = false; }
    }

    /// <summary>
    /// Binds a playing KF sequence's particle evaluators (<see cref="KfAnimation.ParticleEmits"/>,
    /// <see cref="KfAnimation.ParticleForceActives"/>, <see cref="KfAnimation.ParticleEmitterFloats"/>, and quad-system
    /// <see cref="KfAnimation.TextureTransforms"/>) to this effect's systems, matching
    /// <c>NiMultiTargetPoseHandler::FillInfo</c> (NiMultiTargetPoseHandler.cpp:1093-1220) and
    /// <c>NiPSEmitParticlesCtlr::UpdateValue</c> (NiPSEmitParticlesCtlr.cpp:95-137, :675-692): on a sequence change or
    /// forced restart, records <paramref name="time"/> as the last scaled time so emission begins on the next step.
    /// </summary>
    public void BindSequence(KfAnimation kf, double time, bool forceRestart = false)
    {
        if (seqBound && !forceRestart && ReferenceEquals(kf, activeSeq)) return;
        activeSeq = kf;
        seqBound = true;
        seqTime = time;
        seqLastTime = time;
        bool anyEmit = false, anyFree = false;
        for (int si = 0; si < systems.Count; si++)
        {
            var ps = systems[si];
            var d = ps.Def;
            ps.SeqEmits ??= new KfParticleEmit[d.Emitters.Count];
            Array.Clear(ps.SeqEmits);
            Array.Clear(ps.Accum);
            if (d.Forces.Count > 0)
            {
                if (ps.SeqForces == null)
                {
                    ps.SeqForces = new KfForceActive[d.Forces.Count];
                    ps.SeqForceState = new bool[d.Forces.Count];
                    for (int fi = 0; fi < d.Forces.Count; fi++) ps.SeqForceState[fi] = d.Forces[fi].Active;
                }
                else
                {
                    // flush previous sequence's last active state before clearing so persistence holds even if count was 0
                    for (int fi = 0; fi < d.Forces.Count; fi++)
                        if (ps.SeqForces[fi] is { } prev) ps.SeqForceState[fi] = prev.Active.At(seqTime);
                    Array.Clear(ps.SeqForces);
                }
            }
            if (ps.SeqEmitFloats != null)
                for (int ei = 0; ei < ps.SeqEmitFloats.Length; ei++)
                    if (ps.SeqEmitFloats[ei] != null) Array.Clear(ps.SeqEmitFloats[ei]);
            ps.SeqSystemUv?.Clear();

            if (kf != null)
            {
                for (int i = 0; i < kf.ParticleEmits.Count; i++)
                {
                    var pe = kf.ParticleEmits[i];
                    if (pe.System != d.Name) continue;
                    for (int ei = 0; ei < d.Emitters.Count; ei++)
                        if (d.Emitters[ei].Name == pe.Emitter) { ps.SeqEmits[ei] = pe; break; }
                }
                for (int i = 0; i < kf.ParticleForceActives.Count; i++)
                {
                    var fa = kf.ParticleForceActives[i];
                    if (fa.System != d.Name) continue;
                    for (int fi = 0; fi < d.Forces.Count; fi++)
                        if (d.Forces[fi].Name == fa.Force) { ps.SeqForces[fi] = fa; break; }
                }
                for (int i = 0; i < kf.ParticleEmitterFloats.Count; i++)
                {
                    var ef = kf.ParticleEmitterFloats[i];
                    if (ef.System != d.Name) continue;
                    for (int ei = 0; ei < d.Emitters.Count; ei++)
                        if (d.Emitters[ei].Name == ef.Emitter)
                        {
                            ps.SeqEmitFloats ??= new Func<double, double>[d.Emitters.Count][];
                            ps.SeqEmitFloats[ei] ??= new Func<double, double>[Enum.GetValues<EmitterField>().Length];
                            ps.SeqEmitFloats[ei][(int)ef.Field] = ef.Curve;
                            break;
                        }
                }
                if (ps.Shading != null && kf.TextureTransforms.Count > 0)
                {
                    for (int i = 0; i < kf.TextureTransforms.Count; i++)
                    {
                        var tt = kf.TextureTransforms[i];
                        if (tt.Node == d.Name) (ps.SeqSystemUv ??= new List<KfTextureTransform>()).Add(tt);
                    }
                }
            }

            for (int ei = 0; ei < d.Emitters.Count; ei++)
            {
                if (ps.SeqEmits[ei] is { } se) anyEmit |= se.CanEmit;
                else if (!d.Emitters[ei].ManagerControlled && d.Emitters[ei].Rate != null) { anyEmit = true; anyFree = true; }
            }
        }
        HasActiveEmission = anyEmit;
        HasFreeRunningEmitters = anyFree;
    }

    /// <summary>True when any emitter in <paramref name="scene"/> is not controlled by a controller manager and has a birth rate.</summary>
    public static bool SceneHasFreeRunning(EffectScene scene)
    {
        if (scene == null) return false;
        for (int si = 0; si < scene.Systems.Count; si++)
        {
            var ems = scene.Systems[si].Emitters;
            for (int ei = 0; ei < ems.Count; ei++)
                if (!ems[ei].ManagerControlled && ems[ei].Rate != null) return true;
        }
        return false;
    }

    /// <summary>True when any emitter in the currently bound sequence (or any free-running NIF emitter) can emit particles.</summary>
    public bool HasActiveEmission { get; private set; }

    /// <summary>True when any emitter in this effect is free-running (not manager-controlled) and can emit regardless of sequence playback.</summary>
    public bool HasFreeRunningEmitters { get; private set; }

    /// <summary>True when at least one particle is currently alive in any system of this effect.</summary>
    public bool HasLiveParticles
    {
        get
        {
            for (int i = 0; i < systems.Count; i++) if (systems[i].Count > 0) return true;
            return false;
        }
    }

    /// <summary>Total currently live particles across all systems of this effect.</summary>
    public int LiveParticleCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < systems.Count; i++) n += systems[i].Count;
            return n;
        }
    }

    /// <summary>Total visible mesh-particle clones currently drawn across all systems of this effect.</summary>
    public int VisibleCloneCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < systems.Count; i++)
            {
                var clones = systems[i].Clones;
                if (clones == null) continue;
                for (int c = 0; c < clones.Length; c++)
                    if (clones[c] is { Shown: true }) n++;
            }
            return n;
        }
    }

    /// <summary>Updates the stored sequence clock without emitting particles (called when returning from off-screen
    /// culling so panning back into view does not dump a backlog burst).</summary>
    public void SyncSequenceTime(double newSeqTime)
    {
        seqTime = newSeqTime;
        seqLastTime = newSeqTime;
    }

    /// <summary>Steps a sequence-bound KFM actor particle effect by <paramref name="dt"/> seconds at sequence time
    /// <paramref name="newSeqTime"/> (0 B/frame once pooled clones are built).</summary>
    public void StepSequence(float dt, double newSeqTime)
    {
        seqTime = newSeqTime;
        if (!ProbeOn && !Count)
        {
            Tick(dt);
        }
        else
        {
            long b0 = GC.GetAllocatedBytesForCurrentThread(), s0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Tick(dt);
            long ticks = System.Diagnostics.Stopwatch.GetTimestamp() - s0, bytes = GC.GetAllocatedBytesForCurrentThread() - b0;
            if (Count) { CountBytes += bytes; CountTicks += ticks; CountInstances++; }
            if (ProbeOn) Probe(ticks, bytes);
        }
        seqLastTime = newSeqTime;
    }

    bool ForceActive(PSys ps, int fi, ForceDef f)
    {
        if (ps.SeqForces != null && ps.SeqForces[fi] is { } sfa)
        {
            bool on = sfa.Active.At(seqTime);
            ps.SeqForceState[fi] = on;
            return on;
        }
        if (f.ManagerControlled && ps.SeqForceState != null) return ps.SeqForceState[fi];
        return f.On != null ? f.On(f.OnCtl.Local(t)) > 0.5 : f.Active;
    }

    bool StepEmitter(PSys ps, int ei, EmitterDef e, float dt)
    {
        if (ps.SeqEmits != null && ps.SeqEmits[ei] is { } se)
        {
            if (se.Active == null || se.Rate == null || double.IsNegativeInfinity(seqLastTime)) return false;
            int born = se.Active.Times.Length > 0
                ? EmitterDef.Births(se.Active, se.Rate, seqLastTime, seqTime)
                : (se.Active.Pose ? EmitterDef.PosedBirths(se.Rate, se.RatePosed, se.RateBegin, se.RateEnd, seqLastTime, seqTime) : 0);
            if (born <= 0) return false;
            ps.Accum[ei] += born;
            return true;
        }
        if (e.ManagerControlled) return false;
        if (e.OnKeys != null)
        {
            int born = e.Births(e.OnCtl.Local(stepFrom), e.OnCtl.Local(t));
            if (born <= 0) return false;
            ps.Accum[ei] += born;
            return true;
        }
        double rate = e.Rate != null ? e.Rate(e.RateCtl.Local(t)) : 0;
        bool on = e.On == null || e.On(e.OnCtl.Local(t)) > 0.5;
        if (!on || rate <= 0) return false;
        ps.Accum[ei] += rate * dt;
        return true;
    }

    EmitterValues EmitterValuesAt(PSys ps, int ei, EmitterDef e)
    {
        var ev = e.At(t);
        if (ps.SeqEmitFloats == null || ps.SeqEmitFloats[ei] is not { } ov) return ev;
        for (int i = 0; i < ov.Length; i++)
        {
            if (ov[i] == null) continue;
            double x = ov[i](seqTime);
            switch ((EmitterField)i)
            {
                case EmitterField.Speed: ev.Speed = x; break;
                case EmitterField.SpeedVar: ev.SpeedVar = x; break;
                case EmitterField.SpeedFlipRatio: ev.SpeedFlipRatio = x; break;
                case EmitterField.Declination: ev.Declination = x; break;
                case EmitterField.DeclinationVar: ev.DeclinationVar = x; break;
                case EmitterField.PlanarAngle: ev.PlanarAngle = x; break;
                case EmitterField.PlanarAngleVar: ev.PlanarAngleVar = x; break;
                case EmitterField.Size: ev.Size = x; break;
                case EmitterField.SizeVar: ev.SizeVar = x; break;
                case EmitterField.Lifespan: ev.Lifespan = x; break;
                case EmitterField.LifespanVar: ev.LifespanVar = x; break;
                case EmitterField.RotAngle: ev.RotAngle = x; break;
                case EmitterField.RotAngleVar: ev.RotAngleVar = x; break;
                case EmitterField.RotSpeed: ev.RotSpeed = x; break;
                default: ev.RotSpeedVar = x; break;
            }
        }
        return ev;
    }

    static readonly string[] SeqMapKeys = { "base", "dark", "detail", "gloss", "glow", "bump", "normal", "parallax", "decal0" };

    void AnimateSeqSystemUv(PSys ps)
    {
        var ms = ps.Shading;
        var ops = ps.SeqSystemUv;
        bool baseOn = false, glowOn = false, detailOn = false, normalOn = false, darkOn = false, decalOn = false;
        for (int i = 0; i < ops.Count; i++)
        {
            var op = ops[i];
            if (op.ShaderMap || op.Map < 0 || op.Map >= SeqMapKeys.Length) continue;
            string slot = SeqMapKeys[op.Map];
            TexTransform w;
            if (slot == ms.BaseKey && ms.BaseMap != null) { if (!baseOn) { ms.BaseT.CopyFrom(ms.BaseMap.Transform ?? NoTransform); baseOn = true; } w = ms.BaseT; }
            else if (slot == "glow" && ms.GlowMap != null) { if (!glowOn) { ms.GlowT.CopyFrom(ms.GlowMap.Transform ?? NoTransform); glowOn = true; } w = ms.GlowT; }
            else if (slot == "detail" && ms.DetailMap != null) { if (!detailOn) { ms.DetailT.CopyFrom(ms.DetailMap.Transform ?? NoTransform); detailOn = true; } w = ms.DetailT; }
            else if (slot == "normal" && ms.NormalMap != null) { if (!normalOn) { ms.NormalT.CopyFrom(ms.NormalMap.Transform ?? NoTransform); normalOn = true; } w = ms.NormalT; }
            else if (slot == "dark" && ms.DarkMap != null) { if (!darkOn) { ms.DarkT.CopyFrom(ms.DarkMap.Transform ?? NoTransform); darkOn = true; } w = ms.DarkT; }
            else if (slot == "decal0" && ms.DecalMap != null) { if (!decalOn) { ms.DecalT.CopyFrom(ms.DecalMap.Transform ?? NoTransform); decalOn = true; } w = ms.DecalT; }
            else continue;
            w.Set(op.Operation, (float)op.Curve(seqTime));
        }
        if (baseOn) SetRows(ms, ms.BaseT, 0, false);
        if (glowOn) SetRows(ms, ms.GlowT, 1, false);
        if (detailOn) SetRows(ms, ms.DetailT, 2, false);
        if (normalOn) SetRows(ms, ms.NormalT, 3, false);
        if (darkOn) SetRows(ms, ms.DarkT, 4, false);
        if (decalOn) SetRows(ms, ms.DecalT, 5, false);
    }
}
