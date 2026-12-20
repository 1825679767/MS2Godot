using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;

namespace Ms2Godot.Ui;

/// <summary>An effect xml's nif part as a model (CNifEffect).</summary>
public static class EffectNif
{
    public const string EffectArchive = "Resource/Model/Effect";

    /// <summary>The turn from Gamebryo's Z-up file space to Godot's Y-up that a built model's root carries.</summary>
    public static readonly Transform3D ZUp = new(new Basis(Vector3.Right, -Mathf.Pi / 2), Vector3.Zero);

    /// <summary>
    /// CNifEffect::FUN_14154cf20 (nifeffectparam.cpp:1231-1257, called at :798) on a nif made as a plain model: every mesh with an "Eff_LOD=n" tag
    /// above the effect step (or under a node with one) is hidden, once here and again on a change of step for a part of duration
    /// 0 (:856-859; the nif's own controller time of any kind counts as a duration, EffectScene.ControllerTime, the value
    /// EffectInstance's recheck reads as scene.Duration). Nothing un-hides:
    /// the walk only sets the cull flag. No per-frame work. lodSkipLevel is the caller's (a part above the step is not made).
    /// </summary>
    static void AddLodCull(Node3D root, NifFile nif, ModelData md, Ms2.Formats.World.EffectPart part)
    {
        var tags = ModelData.MeshEffLod(nif, md);
        if (!tags.Any(t => t > 0)) return;
        var model = root.GetNode<Node3D>("Model");
        var list = new List<(int Lod, Node3D[] Nodes)>();
        for (int i = 0; i < tags.Length; i++)
        {
            if (tags[i] <= 0) continue;
            var mi = model.GetNodeOrNull<Node3D>(ModelBuilder.MeshNodePath(md, md.Meshes[i]));
            if (mi == null) continue;
            // the glow pass twin is a sibling; the shadow caster twin is a child, hidden with it
            var twin = mi.GetParent().GetNodeOrNull<Node3D>(mi.Name + ModelBuilder.GlowSuffix);
            list.Add((tags[i], twin == null ? new[] { mi } : new[] { mi, twin }));
        }
        if (list.Count == 0) return;
        var cull = new EffectLodCull(list.ToArray(), part.Duration <= 0 && EffectScene.ControllerTime(nif) <= 1e-6) { Name = "EffectLodCull" };
        root.AddChild(cull);
        cull.Apply();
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
    static void AddParticles(Node3D root, ModelBuilder builder, PackSet packs, string entry, NifFile nif, Ms2.Formats.World.EffectPart part,
        float delay, float offViewRadius)
    {
        var ps = NifCache.Model(packs, ParticlesKey(entry), NifCache.CacheClass.DependTime, null,
            () => new ParticleScene { Scene = EffectScene.LoadParticlesOnly(nif) }).Scene;
        if (ps == null) return;
        var fx = new Net.EffectInstance(ps, builder, 1e7f, ++particleSeed, part.UseLighting, true, part.Duration <= 0)
        {
            Name = ParticlesNode, Delay = delay, OffViewRadius = offViewRadius, FileSpace = Transform3D.Identity,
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
        var nif = GlowWeights.Load(builder.Spec, packs, EffectArchive, entry);
        var md = ModelBuilder.Read(nif, EffectArchive + "/" + entry);
        // its texture names by the client's effect texture lookup (ModelBuilder.BuildEffect)
        var root = builder.BuildEffect(md, System.IO.Path.GetFileNameWithoutExtension(part.FilePath), entry);
        var kf = KfAnimation.FromControllers(nif);
        AddLodCull(root, nif, md, part);
        if (kf != null)
        {
            var player = root.GetNode<AnimationPlayer>("Model/AnimationPlayer");
            var a = ClipCache.Build(kf, md);
            player.GetAnimationLibrary("").AddAnimation("fx", a);
            player.Play("fx");
            // a negative start delay starts the nif that far into its timeline, its controllers as its particles
            // (EffectPart.NifStart, EffectInstance.Delay; CNifEffect::vfunc_4 sets the phase, nifeffectparam.cpp:867-884)
            var (_, skip) = Ms2.Formats.World.EffectPart.NifStart(particleDelay);
            if (skip > 0) player.Seek(skip, true);
        }
        AddParticles(root, builder, packs, entry, nif, part, particleDelay, offViewRadius);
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
