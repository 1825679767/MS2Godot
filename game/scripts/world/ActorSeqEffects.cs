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
/// <item>evaluates <see cref="KfAnimation.TextureTransforms"/> per instance into <c>SEQ_UV</c> shader parameters (composing
/// with <c>MAP_UV</c> via <c>seq_uv_mask</c>) without copying materials per frame; mesh and glow materials stay shared across
/// instances until an instance actually diverges from its static transform;</item>
/// <item>hooks <see cref="AnimationMixer.AnimationStarted"/> only while a KFM chain transition is queued so
/// <see cref="OffscreenAnimation"/> continues to pause off-screen actors, and culls <see cref="_Process"/> work against
/// per-frame cached camera frustum planes (syncing sequence time on re-entry to avoid backlog bursts);</item>
/// <item>disables <see cref="_Process"/> (caching state to avoid per-frame interop) whenever idle, and disposes copied
/// <see cref="ShaderMaterial"/> wrappers on <see cref="GodotObject.NotificationPredelete"/>.</item>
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
    static readonly int[] MeshMaskBit = { 1, 2, 4, 8, 16 };
    static readonly int[] GlowMaskBit = { 1, 2, 0, 0, 4 };

    // Per-frame cached camera frustum side planes (normalized: n.p + d >= -reach) of one viewport, shared across its
    // instances so GetCamera3D() + Projection runs once per frame rather than once per actor; an actor in a window's model
    // view goes by that view's camera.
    static ulong viewFrame = ulong.MaxValue;
    static Viewport viewOf;
    Viewport viewport;
    static bool viewHasCam;
    static Vector4 frustumL, frustumR, frustumB, frustumT;

    /// <summary>Invalidates the cached per-frame frustum planes (tests that move a camera within a single frame).</summary>
    internal static void InvalidateViewCache() => viewFrame = ulong.MaxValue;

    static Vector4 NormalizePlane(Vector4 p)
    {
        float l = MathF.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z);
        return l > 1e-12f ? new Vector4(p.X / l, p.Y / l, p.Z / l, p.W / l) : new Vector4(0, 0, 0, 1e9f);
    }

    bool InView()
    {
        ulong f = Engine.GetProcessFrames();
        viewport ??= GetViewport();
        if (f != viewFrame || viewOf != viewport)
        {
            viewFrame = f;
            viewOf = viewport;
            var cam = viewport?.GetCamera3D();
            viewHasCam = cam != null;
            if (viewHasCam)
            {
                var m = cam.GetCameraProjection() * new Projection(cam.GlobalTransform.AffineInverse());
                var r0 = new Vector4(m.X.X, m.Y.X, m.Z.X, m.W.X);
                var r1 = new Vector4(m.X.Y, m.Y.Y, m.Z.Y, m.W.Y);
                var r3 = new Vector4(m.X.W, m.Y.W, m.Z.W, m.W.W);
                frustumL = NormalizePlane(r3 + r0);
                frustumR = NormalizePlane(r3 - r0);
                frustumB = NormalizePlane(r3 + r1);
                frustumT = NormalizePlane(r3 - r1);
            }
        }
        if (!viewHasCam || actorRoot == null) return true;
        var c = actorRoot.GlobalPosition;
        float r = cullReach;
        return frustumL.X * c.X + frustumL.Y * c.Y + frustumL.Z * c.Z + frustumL.W >= -r
            && frustumR.X * c.X + frustumR.Y * c.Y + frustumR.Z * c.Z + frustumR.W >= -r
            && frustumB.X * c.X + frustumB.Y * c.Y + frustumB.Z * c.Z + frustumB.W >= -r
            && frustumT.X * c.X + frustumT.Y * c.Y + frustumT.Z * c.Z + frustumT.W >= -r;
    }

    sealed class UvMeshSlot
    {
        public ModelMesh ModelMesh;
        public MeshInstance3D Mesh;
        public MeshInstance3D GlowMesh;
        public ShaderMaterial OwnMat;
        public ShaderMaterial OwnGlowMat;
        // what each own copy was made from (the surface override, null for the mesh's own material; the twin's glow
        // material outside a fade), put back by Release
        public Material MeshSrc;
        public ShaderMaterial GlowSrc;
        // the fade's copy of OwnGlowMat the twin draws while its mesh fades (NodeFade.GlowFadeCopy): the rows go on it too
        public ShaderMaterial FadeGlow;
        public readonly TexTransform[] Transforms = new TexTransform[5];
        public readonly Vector3[] LastR0 = { IdR0, IdR0, IdR0, IdR0, IdR0 };
        public readonly Vector3[] LastR1 = { IdR1, IdR1, IdR1, IdR1, IdR1 };
        public int DirtyMask;
        public int MeshMask;
        public int GlowMask;
    }

    struct BoundUvOp
    {
        public UvMeshSlot Slot;
        public TexTransform Transform;
        public int CompactMap;
        public int Operation;
        public bool Constant;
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
    float baseReach;
    float cullReach;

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
    bool processing;
    bool wasOffscreen;
    bool wasPlayerPaused;
    bool hooked;
    int chainPending;

    /// <summary>The actor's particle effect instance once created, or null while idle with no free-running emitters.</summary>
    public EffectInstance Particles => fx;

    /// <summary>True when at least one particle is currently live on this actor.</summary>
    public bool HasLiveParticles => fx != null && fx.HasLiveParticles;

    /// <summary>Number of per-instance material copies created for animated KF texture transforms on this actor.</summary>
    public int MaterialCopies { get; private set; }

    /// <summary>True when this actor skipped its last <see cref="_Process"/> tick because its bounding sphere was outside the camera frustum.</summary>
    public bool WasOffscreen => wasOffscreen;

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
        float s = MathF.Max(MathF.Abs(body.Scale.X), 1f);
        baseReach = OffscreenAnimation.Reach(md, null) * s + OffscreenAnimation.Margin + 150f;
        cullReach = baseReach;

        // Do NOT hook AnimationStarted here so OffscreenAnimation.PoseOnly(player) accepts this actor and pauses its
        // AnimationPlayer/Skeleton3D while off-screen; AnimationStarted is hooked only while a KFM chain is queued.
        processing = false;
        SetProcess(false);

        if (EffectInstance.SceneHasFreeRunning(particleScene))
        {
            EnsureParticles();
            fx.BindSequence(null, 0, forceRestart: true);
            SetProcessing(true);
        }
    }

    void HookChain(int pending)
    {
        chainPending = pending;
        if (pending > 0)
        {
            if (!hooked && player != null) { player.AnimationStarted += OnAnimationStarted; hooked = true; }
        }
        else Unhook();
    }

    void Unhook()
    {
        chainPending = 0;
        if (hooked && player != null && GodotObject.IsInstanceValid(player))
        {
            player.AnimationStarted -= OnAnimationStarted;
        }
        hooked = false;
    }

    /// <summary>Associates an <see cref="AnimationPlayer"/> library clip name with its source <see cref="KfAnimation"/>
    /// (only non-null when the KF carries particle or texture-transform evaluators).</summary>
    public void Register(StringName animName, KfAnimation kf)
    {
        if (kf != null) seqs[animName] = kf;
        else seqs.Remove(animName);
    }

    /// <summary>Called by <see cref="FieldNpcs"/> immediately after <c>player.Play</c> / <c>Seek</c> so initial plays and
    /// forced restarts (<c>bForce = true</c>) bind directly without requiring a permanent <c>AnimationStarted</c> listener.
    /// When <paramref name="chainPending"/> &gt; 0, hooks <c>AnimationStarted</c> only until the queued chain clips finish.</summary>
    public void NotifyPlay(StringName animName, bool forceRestart, int chainPending = 0)
    {
        HookChain(chainPending);
        seqs.TryGetValue(animName, out var kf);
        Bind(kf, 0.0, forceRestart);
    }

    void OnAnimationStarted(StringName animName)
    {
        if (chainPending > 0 && --chainPending == 0) Unhook();
        seqs.TryGetValue(animName, out var kf);
        Bind(kf, 0.0, forceRestart: false);
    }

    void Bind(KfAnimation kf, double time, bool forceRestart)
    {
        curSeqDuration = kf != null ? kf.Duration : 0.0;
        lastSeqPos = time;
        wasPlaying = true;
        clampedEnded = false;
        wasOffscreen = false;
        wasPlayerPaused = false;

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
        float s = MathF.Max(MathF.Abs(body.Scale.X), 1f);
        // keep expanding mesh/quad particles visible until their full travel radius leaves the frustum
        cullReach = MathF.Max(baseReach, MathF.Max(fx.SystemsReach(), 300f) * s + OffscreenAnimation.Margin);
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
            var slot = new UvMeshSlot { ModelMesh = m, Mesh = mi, GlowMesh = glow };
            // Initialize LastR0/LastR1 from the static transform already drawn by MAP_UV / field_glow so:
            // (a) a constant sequence matching the static transform creates 0 material copies, and
            // (b) a sequence resetting a statically transformed map back to identity still sets seq_uv_mask.
            bool mapUv = ModelBuilder.MapUv(m);
            for (int cm = 0; cm < 5; cm++)
            {
                if (cm is 2 or 3) continue; // normal / gloss have no static transform in MAP_UV or field_glow
                if (!mapUv && glow == null) continue;
                string key = MapSlotNames[cm];
                var drawn = m.DrawnTransform(key, m.UvAnims.Exists(u => u.Slot == key));
                if (drawn == null) continue;
                drawn.Rows(matBuf);
                slot.LastR0[cm] = new Vector3(matBuf[0], matBuf[1], matBuf[2]);
                slot.LastR1[cm] = new Vector3(matBuf[3], matBuf[4], matBuf[5]);
            }
            list.Add(slot);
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
                activeUvOps.Add(new BoundUvOp { Slot = slot, Transform = tr, CompactMap = cm, Operation = tt.Operation, Constant = tt.Constant, Curve = tt.Curve });
                if (!tt.Constant) uvAnimating = true;
                if (!activeUvMeshes.Contains(slot)) activeUvMeshes.Add(slot);
            }
        }
        if (activeUvOps.Count == 0) return;

        // apply initial pose immediately so frame 0 (and constant-only sequences) match before any tick
        StepUv(time);
        if (curSeqDuration <= 1e-6) uvAnimating = false;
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
                var mat = EnsureMeshMat(slot);
                if (mat != null)
                {
                    mat.SetShaderParameter(ParamR0[cm], r0);
                    mat.SetShaderParameter(ParamR1[cm], r1);
                    int mbit = MeshMaskBit[cm];
                    if ((slot.MeshMask & mbit) == 0)
                    {
                        slot.MeshMask |= mbit;
                        mat.SetShaderParameter(ShaderParam.SeqUvMask, slot.MeshMask);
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
                        var fade = slot.FadeGlow;
                        fade?.SetShaderParameter(ParamR0[cm], r0);
                        fade?.SetShaderParameter(ParamR1[cm], r1);
                        if ((slot.GlowMask & gbit) == 0)
                        {
                            slot.GlowMask |= gbit;
                            gmat.SetShaderParameter(ShaderParam.SeqUvMask, slot.GlowMask);
                            fade?.SetShaderParameter(ShaderParam.SeqUvMask, slot.GlowMask);
                        }
                    }
                }
            }
        }
    }

    static int PreserveSeqUvMask(ShaderMaterial copy, UvMeshSlot slot, int prevMask, int[] maskBits)
    {
        if (prevMask == 0) return 0;
        using var mv = copy.GetShaderParameter(ShaderParam.SeqUvMask);
        int copiedMask = mv.VariantType == Variant.Type.Int ? mv.AsInt32() : 0;
        int merged = prevMask | copiedMask;
        if ((prevMask & ~copiedMask) != 0)
        {
            for (int cm = 0; cm < 5; cm++)
            {
                int bit = maskBits[cm];
                if (bit == 0 || (prevMask & bit) == 0) continue;
                copy.SetShaderParameter(ParamR0[cm], slot.LastR0[cm]);
                copy.SetShaderParameter(ParamR1[cm], slot.LastR1[cm]);
            }
            copy.SetShaderParameter(ShaderParam.SeqUvMask, merged);
        }
        return merged;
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
        slot.MeshSrc = cur;
        int prevMask = slot.OwnMat != null ? slot.MeshMask : 0;
        if (slot.OwnMat != null) slot.OwnMat.Dispose();
        slot.OwnMat = copy;
        BoostMaterials.Swapped(slot.Mesh);   // a colour boost that gathered the old material gathers the copy
        slot.MeshMask = PreserveSeqUvMask(copy, slot, prevMask, MeshMaskBit);
        MaterialCopies++;
        return copy;
    }

    /// <summary>The twin's SEQ_UV copy of its glow material outside a fade (NodeFade.GlowBase): under its mesh's fade the
    /// twin draws the fade's copy of it (<see cref="UvMeshSlot.FadeGlow"/>, kept in the slot so a frame reads no meta), and a
    /// new copy goes on through NodeFade.SetGlowBase, so the fade's restore puts the SEQ_UV copy back, not a blended one.</summary>
    ShaderMaterial EnsureGlowMat(UvMeshSlot slot)
    {
        var g = slot.GlowMesh;
        if (g == null || !IsInstanceValid(g)) return null;
        var drawn = g.MaterialOverride;
        if (drawn != null && ReferenceEquals(drawn, slot.OwnGlowMat)) { slot.FadeGlow = null; return slot.OwnGlowMat; }
        if (drawn != null && ReferenceEquals(drawn, slot.FadeGlow)) return slot.OwnGlowMat;
        // a fade put its copy on or took it off, or another writer replaced the material
        var cur = NodeFade.GlowBase(g);
        if (cur != null && ReferenceEquals(cur, slot.OwnGlowMat)) { slot.FadeGlow = NodeFade.GlowFadeCopy(g); return cur; }
        if (cur == null) return null;
        var form = ModelBuilder.SeqUvForm(cur.Shader);
        if (form == null) return null;
        var copy = MaterialCopy.Of(cur);
        copy.Shader = form;
        int prevMask = slot.OwnGlowMat != null ? slot.GlowMask : 0;
        slot.GlowMask = PreserveSeqUvMask(copy, slot, prevMask, GlowMaskBit);
        NodeFade.SetGlowBase(g, copy);
        slot.FadeGlow = NodeFade.GlowFadeCopy(g);
        slot.GlowSrc = cur;
        if (slot.OwnGlowMat != null) slot.OwnGlowMat.Dispose();
        slot.OwnGlowMat = copy;
        BoostMaterials.Swapped(g);
        MaterialCopies++;
        return copy;
    }

    bool held;

    /// <summary>The actor stands still at <paramref name="time"/> of the sequence just bound (<see cref="FieldNpcs"/>'s paused
    /// actors): its texture transforms are set once for that time, and its particle systems run on at that time's rates, as
    /// the client's scene updates go on while the actor manager is paused (NiActorManager.cpp:452-461).</summary>
    internal void Hold(double time)
    {
        held = true;
        wasPlaying = false;
        clampedEnded = false;
        lastSeqPos = time;
        fx?.SyncSequenceTime(time);
        if (uvAnimating) StepUv(time);
        UpdateProcess();
    }

    void SetProcessing(bool want)
    {
        if (want == processing) return;
        processing = want;
        SetProcess(want);
    }

    void UpdateProcess()
    {
        bool needFx = fx != null && (fx.HasLiveParticles || fx.HasFreeRunningEmitters || (fx.HasActiveEmission && !clampedEnded));
        bool needUv = uvAnimating && !clampedEnded && !held;
        SetProcessing(needFx || needUv);
    }

    public override void _Process(double delta)
    {
        if (actorRoot != null && !actorRoot.IsVisibleInTree()) return;
        if (!InView())
        {
            wasOffscreen = true;
            return;
        }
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

        bool paused = player != null && player.ProcessMode == ProcessModeEnum.Disabled;
        if (paused) wasPlayerPaused = true;

        if (wasOffscreen || (!paused && wasPlayerPaused))
        {
            wasOffscreen = false;
            if (!paused) wasPlayerPaused = false;
            fx?.SyncSequenceTime(pos);
        }

        if (fx != null) fx.StepSequence((float)delta, pos);
        if (uvAnimating && !held) StepUv(pos);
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
        viewport = null;
        Unhook();
    }

    public override void _Notification(int what)
    {
        if (what == (int)NotificationPredelete) Release();
    }

    /// <summary>The boost of the actor these slots' meshes are on gathers again (the node is being freed: its meshes say which
    /// actor; none left means no one knows, every boost gathers).</summary>
    void SwappedUnder()
    {
        foreach (var s in uvSlots)
            if (s.Mesh != null && IsInstanceValid(s.Mesh)) { BoostMaterials.Swapped(s.Mesh); return; }
        BoostMaterials.Swapped();
    }

    void Release()
    {
        Unhook();
        if (uvSlots != null)
        {
            SwappedUnder();   // the copies below are freed: a colour boost that gathered them gathers again
            for (int i = 0; i < uvSlots.Length; i++)
            {
                var s = uvSlots[i];
                if (s.OwnMat != null)
                {
                    // back to what the copy was made from (a dye's or decal's override), not to the mesh's own material
                    // (a source its writer disposed meanwhile goes back to the mesh's own material)
                    if (s.Mesh != null && IsInstanceValid(s.Mesh) && ReferenceEquals(s.Mesh.GetSurfaceOverrideMaterial(0), s.OwnMat))
                        s.Mesh.SetSurfaceOverrideMaterial(0, IsInstanceValid(s.MeshSrc) ? s.MeshSrc : null);
                    s.OwnMat.Dispose();
                    s.OwnMat = null;
                }
                if (s.OwnGlowMat != null)
                {
                    // back to the glow material the copy was made from (the build's): a twin without its override draws the
                    // mesh's own material in the glow pass; under a fade it is kept for the restore (NodeFade.SetGlowBase)
                    if (s.GlowMesh != null && IsInstanceValid(s.GlowMesh) && ReferenceEquals(NodeFade.GlowBase(s.GlowMesh), s.OwnGlowMat))
                        NodeFade.SetGlowBase(s.GlowMesh, IsInstanceValid(s.GlowSrc) ? s.GlowSrc : null);
                    s.FadeGlow = null;
                    s.OwnGlowMat.Dispose();
                    s.OwnGlowMat = null;
                }
            }
            uvSlots = null;
        }
        activeUvOps.Clear();
        activeUvMeshes.Clear();
    }
}
