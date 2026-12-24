using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;

namespace Ms2Godot.Ui;

/// <summary>An effect xml's nif part as a model (CNifEffect).</summary>
public static class EffectNif
{
    public const string EffectArchive = "Resource/Model/Effect";

    /// <summary>The "Model" child ModelBuilder.Build puts under a built model's root.</summary>
    static readonly NodePath ModelPath = "Model";

    /// <summary>The turn from Gamebryo's Z-up file space to Godot's Y-up that a built model's root carries.</summary>
    public static readonly Transform3D ZUp = new(new Basis(Vector3.Right, -Mathf.Pi / 2), Vector3.Zero);

    /// <summary>
    /// CNifEffect::FUN_14154cf20 (nifeffectparam.cpp:1231-1257, called at :798) on a nif made as a plain model: every mesh with an "Eff_LOD=n" tag
    /// above the effect step (or under a node with one) is hidden, once here and again on a change of step for a part of duration
    /// 0 (:856-859; the nif's own controller time of any kind counts as a duration, EffectScene.ControllerTime, the value
    /// EffectInstance's recheck reads as scene.Duration). Nothing un-hides:
    /// the walk only sets the cull flag. No per-frame work. lodSkipLevel is the caller's (a part above the step is not made).
    /// </summary>
    static void AddLodCull(Node3D root, Parts model, Ms2.Formats.World.EffectPart part)
    {
        var tags = model.LodTags;
        if (tags == null) return;
        var md = model.Md;
        var parent = root.GetNode<Node3D>(ModelPath);
        var list = new List<(int Lod, Node3D[] Nodes)>();
        for (int i = 0; i < tags.Length; i++)
        {
            if (tags[i] <= 0) continue;
            var mi = parent.GetNodeOrNull<Node3D>(ModelBuilder.MeshNodePath(md, md.Meshes[i]));
            if (mi == null) continue;
            // the glow pass twin is a sibling; the shadow caster twin is a child, hidden with it
            var twin = mi.GetParent().GetNodeOrNull<Node3D>(mi.Name + ModelBuilder.GlowSuffix);
            list.Add((tags[i], twin == null ? new[] { mi } : new[] { mi, twin }));
        }
        if (list.Count == 0) return;
        var cull = new EffectLodCull(list.ToArray(), part.Duration <= 0 && !model.Timed) { Name = "EffectLodCull" };
        root.AddChild(cull);
        cull.Apply();
    }

    /// <summary>
    /// The parts of one effect nif entry that every instance shares and nothing writes after they are made: the parsed
    /// model, the nif's transform controllers and the clip built from them on that model, the meshes' Eff_LOD tags and
    /// whether the nif's controllers have a time. Each instance builds its own nodes from them. Kept in the process's model
    /// cache (<see cref="NifCache"/>, the client's CNifLoadingService, which hands the same loaded nif to every CNifEffect
    /// of the entry) under <see cref="ModelKey"/> at class 5 (DependTime): its minute sweep drops an entry unused for the
    /// lifetime and a field load drops one unused since the field before, so a run of field changes does not grow it. The
    /// clip is shared by every instance's player (as <see cref="ClipCache"/>'s clips are shared by every body): nothing
    /// writes it after it is built.
    /// </summary>
    sealed class Parts
    {
        public NifSpec Spec;
        public ModelData Md;
        public Animation Clip;
        /// <summary>Per mesh the highest Eff_LOD tag on it or above it (<see cref="ModelData.MeshEffLod"/>); null when none is above 0.</summary>
        public int[] LodTags;
        /// <summary>The nif's controllers of any kind have a time (<see cref="EffectScene.ControllerTime"/> above 0).</summary>
        public bool Timed;
        /// <summary>The meshes built from <see cref="Md"/> per builder (<see cref="MeshesFor"/>).</summary>
        public readonly System.Runtime.CompilerServices.ConditionalWeakTable<ModelBuilder, MeshTable> Meshes = new();
        /// <summary>The clips of the nif's controllers started again every so many seconds (<see cref="ClipOf"/>), by those
        /// seconds; an entry's rows name one or two.</summary>
        public readonly Dictionary<float, Animation> PeriodClips = new();
    }

    /// <summary>
    /// One builder's meshes of an entry, shared by every instance it builds (as <see cref="Net.EffectObjectModel"/>'s and the
    /// field npcs' tables): a mesh and its materials are built once, and a node that changes one (a fade, a texture override)
    /// copies it first (MaterialCopy). A mesh's materials take the builder's texture archives and day-night flag, so a table
    /// built under others is not reused (<see cref="MeshesFor"/>).
    /// </summary>
    sealed class MeshTable
    {
        public string[] Archives;
        public bool DayNight;
        public readonly Dictionary<ModelMesh, ArrayMesh> Meshes = new();
    }

    /// <summary>The shared mesh table of <paramref name="model"/> for <paramref name="builder"/>; a new one when the builder's
    /// texture archives (a new array: every change assigns one) or its day-night flag differ from the ones it was built under.</summary>
    static Dictionary<ModelMesh, ArrayMesh> MeshesFor(Parts model, ModelBuilder builder)
    {
        if (!model.Meshes.TryGetValue(builder, out var t) || t.Archives != builder.TextureArchives || t.DayNight != builder.DayNight)
        {
            t = new MeshTable { Archives = builder.TextureArchives, DayNight = builder.DayNight };
            model.Meshes.AddOrUpdate(builder, t);
        }
        return t.Meshes;
    }

    /// <summary>The <see cref="NifCache"/> key of an effect nif entry's shared model parts (<see cref="Parts"/>; its own prefix,
    /// as <see cref="ParticlesKey"/>).</summary>
    static string ModelKey(string entry) => "nifmodel:" + EffectArchive.ToLowerInvariant() + "/" + entry;

    /// <summary>Effect nif models read since start (a cache miss of <see cref="Build"/>); read by the checks.</summary>
    public static int ModelsRead;

    static Parts Read(NifSpec spec, string entry, NifFile nif)
    {
        ModelsRead++;
        var md = ModelBuilder.Read(nif, EffectArchive + "/" + entry, started: true);
        var kf = KfAnimation.FromControllers(nif, started: true);
        var tags = ModelData.MeshEffLod(nif, md);
        return new Parts
        {
            Spec = spec, Md = md,
            Clip = kf == null ? null : ClipCache.Build(kf, md),
            LodTags = tags.Any(t => t > 0) ? tags : null,
            Timed = EffectScene.ControllerTime(nif) > 1e-6,
        };
    }

    /// <summary>A part without useShadow casts none: SetShadowCaster(root, false) (nifeffectparam.cpp:804).</summary>
    static void NoShadows(Node n)
    {
        for (int i = n.GetChildCount() - 1; i >= 0; i--)
        {
            var c = n.GetChild(i);
            if (c is GeometryInstance3D { CastShadow: GeometryInstance3D.ShadowCastingSetting.ShadowsOnly }) { c.Free(); continue; }
            if (c is GeometryInstance3D g) g.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            NoShadows(c);
        }
    }

    /// <summary>The clip a part plays: the nif's own, or for a bipedLoop part one that starts every controller again each
    /// <see cref="Ms2.Formats.World.EffectPart.LoopPeriod"/> (KfAnimation.FromControllers with a period), built once per entry
    /// and period. Null when no controller moves a node.</summary>
    static Animation ClipOf(Parts model, float period, Func<NifFile> nif)
    {
        if (model.Clip == null || period <= 0) return model.Clip;
        lock (model.PeriodClips)
        {
            if (!model.PeriodClips.TryGetValue(period, out var clip))
                model.PeriodClips[period] = clip = ClipCache.Build(KfAnimation.FromControllers(nif(), period: period, started: true), model.Md);
            return clip;
        }
    }

    /// <summary>The emitting particle systems of one effect nif entry (<see cref="Scene"/> null: none), kept in the process's
    /// model cache (<see cref="NifCache"/>, the client's CNifLoadingService) under <see cref="ParticlesKey"/>, so an entry
    /// without systems is kept too and read once. The scene is shared by every instance (as the field shares a model's).</summary>
    sealed class ParticleScene { public EffectScene Scene; }
    static int particleSeed;

    /// <summary>The <see cref="NifCache"/> key of an effect nif entry's particle-only scene (its own prefix: the entry's full
    /// scene, CombatLayer.SceneKey, and its model are other kinds of data).</summary>
    static string ParticlesKey(string entry) => "particles:" + EffectArchive.ToLowerInvariant() + "/" + entry;

    /// <summary>Particle parts made since start (the nif's systems running under a built effect model); read by the checks.</summary>
    public static int ParticleParts;

    /// <summary>The name of the node that runs the particle systems under a built effect root.</summary>
    public const string ParticlesNode = "Particles";

    /// <summary>
    /// CNifEffect attaches the whole loaded nif under the effect root (nifeffectparam.cpp:779-780): its NiPSParticleSystems emit, update and draw as part of the
    /// effect's scene graph, whatever made the effect (a skill, an item's idle slot, the select pose). The model build above
    /// draws the meshes only (an emitter's source mesh among them, as the client draws it), so the emitting systems run here as
    /// a particle-only scene (<see cref="EffectScene.LoadParticlesOnly"/>, as the field's and the actors' models run theirs)
    /// under the root, in the root's frame (the built model's file frame turned Y up, which <see cref="Net.EffectInstance.FileSpace"/>
    /// identity gives). It waits <paramref name="delay"/> itself (the part's start delay, or 0 for a caller that builds the part
    /// once that has passed); <paramref name="offViewRadius"/> above 0 skips its simulation out of view
    /// (<see cref="Net.EffectInstance.OffViewRadius"/>). The root's owner frees it with the root. None when the nif has no
    /// emitting system.
    /// </summary>
    static void AddParticles(Node3D root, ModelBuilder builder, PackSet packs, string entry, Func<NifFile> nif, Ms2.Formats.World.EffectPart part,
        float delay, float offViewRadius)
    {
        var ps = NifCache.Model(packs, ParticlesKey(entry), NifCache.CacheClass.DependTime, null,
            () => new ParticleScene { Scene = EffectScene.LoadParticlesOnly(nif(), started: true) }).Scene;
        if (ps == null) return;
        var fx = new Net.EffectInstance(ps, builder, 1e7f, ++particleSeed, part.UseLighting, true, part.Duration <= 0)
        {
            Name = ParticlesNode, Delay = delay, OffViewRadius = offViewRadius, FileSpace = Transform3D.Identity, LoopPeriod = part.LoopPeriod,
        };
        root.AddChild(fx);
        ParticleParts++;
    }

    /// <summary>
    /// The effect nif as a model (a skinned mesh driven by the nif's own transform controllers), placed in its parent's
    /// file-space frame by the effect xml's transform (translate, Euler XYZ degrees, scale): the "Effect Root" local
    /// transform (CNifEffect::vfunc_3, nifeffectparam.cpp:705-713). The particle systems wait <paramref name="particleDelay"/>
    /// (a negative one starts them, and the model's controllers, that far into the nif) and, with <paramref name="offViewRadius"/> above 0, skip their simulation out of view (<see cref="AddParticles"/>).
    /// </summary>
    public static Node3D Build(ModelBuilder builder, PackSet packs, Ms2.Formats.World.EffectPart part, float particleDelay, float offViewRadius = 0)
    {
        // an effect nif's textures ship in the effect archive (as CombatLayer and FieldBuilder search it); appended, so a
        // name already found in an earlier archive resolves as before
        if (!builder.TextureArchives.Contains(EffectArchive)) builder.TextureArchives = builder.TextureArchives.Append(EffectArchive).ToArray();
        string entry = part.FilePath.Replace('\\', '/').ToLowerInvariant();
        // the nif is parsed once per entry (Parts); a miss of either cache below reads it, at most once per build
        NifFile nif = null;
        NifFile Nif() => nif ??= GlowWeights.Load(builder.Spec, packs, EffectArchive, entry);
        var model = NifCache.Model(packs, ModelKey(entry), NifCache.CacheClass.DependTime, null, () => Read(builder.Spec, entry, Nif()));
        // a builder of another nif spec reads its own (none in the game: every builder takes ModelBuilder.SharedSpec)
        if (model.Spec != builder.Spec) model = Read(builder.Spec, entry, Nif());
        var md = model.Md;
        // its texture names by the client's effect texture lookup (ModelBuilder.BuildEffect)
        var root = builder.BuildEffect(md, System.IO.Path.GetFileNameWithoutExtension(part.FilePath), entry, MeshesFor(model, builder));
        AddLodCull(root, model, part);
        if (!part.UseShadow) NoShadows(root);
        root.SetMeta(FieldShadows.EffectRootMeta, true);
        if (ClipOf(model, part.LoopPeriod, Nif) is { } clip)
        {
            var player = root.GetNode<AnimationPlayer>("Model/AnimationPlayer");
            player.GetAnimationLibrary("").AddAnimation("fx", clip);
            player.Play("fx");
            // a negative start delay starts the nif that far into its timeline, its controllers as its particles
            // (EffectPart.NifStart, EffectInstance.Delay; CNifEffect::vfunc_4 sets the phase, nifeffectparam.cpp:867-884)
            var (_, skip) = Ms2.Formats.World.EffectPart.NifStart(particleDelay);
            if (skip > 0) player.Seek(skip, true);
        }
        AddParticles(root, builder, packs, entry, Nif, part, particleDelay, offViewRadius);
        // degrees to radians, then FromEulerAnglesXYZ (nifeffectparam.cpp:708): Gamebryo's clockwise rotations
        var r = part.Rotation; var t = part.Translate;
        var xml = ModelBuilder.ToGodot(new Xform(new Vec3(t[0], t[1], t[2]), DummyWorld.EulerXyz(r[0], r[1], r[2]), part.Scale));
        // under a file-space parent (a character's Model node, a bone): the built root turns Z-up to Y-up again, so it
        // carries that turn undone
        root.Transform = xml * ZUp.AffineInverse();
        return root;
    }
}

/// <summary>
/// Gamebryo SeparateNode (guess/separatenode.cpp:56-70): a node whose world takes only the chosen parts of its parent's
/// world (translate, rotate, scale; the rest identity) and ignores its own local transform. CNifEffect::FUN_14154c580
/// (nifeffectparam.cpp:1158-1164) wraps an effect root in one when its update bits are not all set. Here it is a
/// top-level node that copies those parts of its parent's world every frame, in Gamebryo's frame (Godot world = ZUp *
/// Gamebryo world, so a uniform world scale passes through unchanged).
/// </summary>
public partial class SeparateNode3D : Node3D
{
    static readonly Transform3D YUp = EffectNif.ZUp.AffineInverse();
    readonly bool translate, rotate, scale, yUpParent;

    /// <summary>Goes once it holds no child (an effect part's holder ended): the client's SeparateNode is the part's root and
    /// goes with it.</summary>
    public bool FreeWhenEmpty;

    public SeparateNode3D(bool translate, bool rotate, bool scale, bool yUpParent = false)
    {
        this.translate = translate; this.rotate = rotate; this.scale = scale; this.yUpParent = yUpParent;
        Name = "SeparateNode";
        TopLevel = true;
        ProcessPriority = 1000;     // after the animations that move the parent
    }

    public SeparateNode3D() { }

    public override void _Ready() => Follow();

    public override void _Process(double delta)
    {
        if (FreeWhenEmpty && GetChildCount() == 0) { QueueFree(); return; }
        Follow();
    }

    void Follow()
    {
        if (GetParent() is not Node3D parent || !parent.IsInsideTree()) return;
        // A Y-up parent's Godot world is ZUp * gb * YUp, so gb = YUp * parent * ZUp; a Z-up parent's is ZUp * gb.
        var gb = yUpParent ? YUp * parent.GlobalTransform * EffectNif.ZUp : YUp * parent.GlobalTransform;
        var basis = Basis.Identity;
        if (rotate) basis = gb.Basis.Orthonormalized();
        if (scale) basis = basis.Scaled(Vector3.One * gb.Basis.Scale.X);
        var world = new Transform3D(basis, translate ? gb.Origin : Vector3.Zero);
        GlobalTransform = EffectNif.ZUp * world;
    }
}

/// <summary>
/// Hides the meshes of a plain-model effect nif that the effect step culls (<see cref="EffectNif.Build"/>). It listens for a
/// change of step only while in the tree and only when the part rechecks (duration 0); nothing runs per frame.
/// </summary>
public partial class EffectLodCull : Node
{
    readonly (int Lod, Node3D[] Nodes)[] meshes;
    readonly bool recheck;
    int applied;

    public EffectLodCull() { }

    public EffectLodCull((int Lod, Node3D[] Nodes)[] meshes, bool recheck) { this.meshes = meshes; this.recheck = recheck; }

    public override void _EnterTree()
    {
        if (!recheck) return;
        Ms2.Formats.World.EffectLod.StepChanged += Apply;
        Apply();
    }

    public override void _ExitTree() { if (recheck) Ms2.Formats.World.EffectLod.StepChanged -= Apply; }

    /// <summary>Culls what the step in force culls; a mesh already hidden stays hidden. No allocation.</summary>
    public void Apply()
    {
        int step = Ms2.Formats.World.EffectLod.Step;
        if (step == applied) return;
        applied = step;
        foreach (var (lod, nodes) in meshes)
            if (Ms2.Formats.World.EffectLod.Culls(lod, step))
                foreach (var n in nodes) if (GodotObject.IsInstanceValid(n)) n.Visible = false;
    }
}
