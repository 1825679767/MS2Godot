using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;

namespace Ms2Godot;

/// <summary>
/// Builds Godot nodes from MS2 model data at run time: Skeleton3D, skinned MeshInstance3D, AnimationPlayer.
/// Units stay 1:1 with the files (the female body is about 100 tall); the returned root rotates Z-up to Y-up.
/// </summary>
public sealed class ModelBuilder
{
    public const string ModelArchive = "Resource/Model/Character";
    public const string TextureArchive = "Resource/Model/Textures";
    public const string SkeletonName = "Skeleton";

    /// <summary>The meta <see cref="AddBones"/> puts on a skeleton with a renamed bone: the file's name -> the bone's index, for
    /// each bone whose name Skeleton3D.AddBone refused (<see cref="ModelBone.SkeletonName"/>).</summary>
    public static readonly StringName FileNamesMeta = "bone_file_names";

    /// <summary>Adds <paramref name="md"/>'s bones to <paramref name="sk"/> in the model's order, each under its skeleton name, so
    /// bone i is model bone i; a bone whose file name the skeleton refused is kept in <see cref="FileNamesMeta"/> for
    /// <see cref="FindBone"/>.</summary>
    public static void AddBones(Skeleton3D sk, ModelData md)
    {
        Godot.Collections.Dictionary renamed = null;
        for (int i = 0; i < md.Bones.Count; i++)
        {
            var b = md.Bones[i];
            sk.AddBone(b.SkeletonName);
            if (!SkeletonNames.Accepted(b.Name) && !string.IsNullOrEmpty(b.Name)) (renamed ??= new())[b.Name] = i;
        }
        if (renamed != null) sk.SetMeta(FileNamesMeta, renamed);
    }

    /// <summary>The index of the bone a node of the file named <paramref name="name"/> has on <paramref name="sk"/>, -1 for none, as
    /// the client's GetObjectByName compares the file's names (NiNode.cpp:732-750): a name Skeleton3D.AddBone refuses (an effect
    /// anchor "EYA:0") is looked up in the skeleton's <see cref="FileNamesMeta"/>, not by its skeleton name, which another
    /// bone's file name can also be. Every lookup that takes a node name from the game's data goes through here.</summary>
    public static int FindBone(Skeleton3D sk, string name)
    {
        if (SkeletonNames.Accepted(name)) return sk.FindBone(name);
        if (string.IsNullOrEmpty(name) || !sk.HasMeta(FileNamesMeta)) return -1;
        return sk.GetMeta(FileNamesMeta).AsGodotDictionary().TryGetValue(name, out var b) ? b.AsInt32() : -1;
    }

    /// <summary>The meta <see cref="Build"/> puts on each mesh node: the index of its ModelMesh in ModelData.Meshes (a node's
    /// name is not unique and Godot rewrites some characters in it).</summary>
    public static readonly StringName MeshIndexMeta = "mesh_index";

    /// <summary>The meta on a built mesh whose material is a character one: its MS2StandardMaterial type 1-3
    /// (<see cref="ModelData.StandardMaterialType"/>, m_540 that FUN_140ef4dd0 reads), which the construction guide's
    /// click pick passes over (<see cref="World.FieldCubes.PickCubes"/>). No meta: another type.</summary>
    public static readonly StringName MaterialTypeMeta = "ms2_material_type";

    /// <summary>The meta on a built mesh whose NIF subtree carries a "noOutline" UserPropBuffer tag
    /// (<see cref="ModelMesh.NoOutline"/>; SetHighlight util.cpp:1383-1385, FUN_141b71f20 :1407-1409,
    /// CollectOutlineTargets ms2outlinepreprocessor.cpp:237-240) or NiAVObject flag 0x400 (IS_PARTICLE_SYSTEM,
    /// FUN_14098dfc0 skipped by MS2OutlinePreProcessor::PreRenderProcessList ms2outlinepreprocessor.cpp:116-117).
    /// The outline pass skips it.</summary>
    public static readonly StringName NoOutlineMeta = "ms2_no_outline";

    /// <summary>Whether <paramref name="mesh"/> came from a "noOutline"-tagged or particle-flagged NIF subtree.</summary>
    public static bool IsNoOutline(Mesh mesh) => mesh != null && mesh.HasMeta(NoOutlineMeta);

    /// <summary>Node meta set on effect roots built as plain models (<see cref="BuildEffect"/>, equivalent to the client's
    /// EffectNode::ms_RTTI): skipped with their whole subtree by CollectOutlineTargets (@0x1414d39a0,
    /// ms2outlinepreprocessor.cpp:242-243).</summary>
    public static readonly StringName EffectNodeMeta = "ms2_effect_node";

    /// <summary>Whether <paramref name="node"/> is a plain-model effect root (<see cref="EffectNodeMeta"/>).</summary>
    public static bool IsEffectNode(Node node) => node != null && node.HasMeta(EffectNodeMeta);

    internal static void TagMaterialType(ArrayMesh mesh, ModelMesh m)
    {
        int type = ModelData.StandardMaterialType(m.Material);
        if (type is >= 1 and <= 3) mesh.SetMeta(MaterialTypeMeta, type);
        if (m.NoOutline || (m.Flags & 0x400) != 0) mesh.SetMeta(NoOutlineMeta, true);
    }

    readonly NifSpec spec;
    public NifSpec Spec => spec;
    readonly PackSet packs;
    readonly Dictionary<string, Texture2D> textures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Archives searched (in order) for a texture file name.</summary>
    public string[] TextureArchives = { TextureArchive };

    public ModelBuilder(NifSpec spec, PackSet packs) { this.spec = spec; this.packs = packs; NativeMeshes.Start(); }

    /// <summary>The day and night cycle runs on the field this builder builds: only then do lamp materials take their night
    /// glow parameter (<see cref="ModelMesh.NightGlow"/>).</summary>
    public bool DayNight;

    static readonly Dictionary<string, NifSpec> specs = new(StringComparer.Ordinal);

    /// <summary>
    /// The one parsed spec of a nif.xml for the process (main thread). Every model build (the field, the HUD portrait, a
    /// dialog's avatar) reads the same file, and its field and expression lists are filled on first use, so a new
    /// NifSpec per build parsed the file again and refilled them.
    /// </summary>
    public static NifSpec SharedSpec(string path) => specs.TryGetValue(path, out var s) ? s : specs[path] = new NifSpec(path);

    /// <summary>The value tracks of <see cref="BuildAnimation(KfAnimation, ModelData, double, bool)"/> that are not bones: the material
    /// alpha a kf drives on each mesh of that name and the texture flip index, sampled at the clip's <paramref name="nfr"/> frames.</summary>
    static void AddMaterialTracks(Animation anim, KfAnimation kf, ModelData md, int nfr)
    {
        foreach (var (node, alpha) in kf.MaterialAlpha)
            foreach (var m in md.Meshes)
            {
                if (m.Name != node) continue;
                // kept at 0 or above: below 0 is the shader's "no sequence alpha"
                float a0 = Math.Max(0f, (float)alpha(0));
                bool constant = true;
                for (int f = 1; f < nfr && constant; f++) constant = Math.Max(0f, (float)alpha(kf.Duration * f / (nfr - 1))) == a0;
                // the mesh and, when it has one, its glow pass twin: the glow pass reads the same NiMaterialProperty
                // (MS2GlowMaterial), so a sequence that hides the mesh hides its glow
                var path = MeshNodePath(md, m);
                foreach (var target in HasGlowTwin(m) ? new[] { path, path + GlowSuffix } : new[] { path })
                {
                    int tr = anim.AddTrack(Animation.TrackType.Value);
                    anim.TrackSetPath(tr, new NodePath($"{target}:{SeqAlphaProperty}"));
                    anim.ValueTrackSetUpdateMode(tr, Animation.UpdateMode.Continuous);
                    anim.TrackInsertKey(tr, 0, a0);
                    if (constant) continue;
                    for (int f = 1; f < nfr; f++)
                    {
                        double t = kf.Duration * f / (nfr - 1);
                        anim.TrackInsertKey(tr, t, Math.Max(0f, (float)alpha(t)));
                    }
                }
            }
        // the texture index each flip evaluator picks (KfAnimation.TextureFlip), keyed where it changes, on each mesh of that
        // name whose map the bound controller sets (SeqFlipFrames) and its glow twin, which reads the base and the glow map
        foreach (var ((node, map), index) in kf.TextureFlip)
        {
            string prop = map == 0 ? SeqFlipBaseProperty : map == 4 ? SeqFlipGlowProperty : null;
            if (prop == null) continue;
            foreach (var m in md.Meshes)
            {
                if (m.Name != node || SeqFlipFrames(m, map) is not { } frames) continue;
                var path = MeshNodePath(md, m);
                foreach (var target in HasGlowTwin(m) ? new[] { path, path + GlowSuffix } : new[] { path })
                {
                    int tr = anim.AddTrack(Animation.TrackType.Value);
                    anim.TrackSetPath(tr, new NodePath($"{target}:{prop}"));
                    anim.ValueTrackSetUpdateMode(tr, Animation.UpdateMode.Discrete);
                    int last = FlipIndex(index(0), frames.Length);
                    anim.TrackInsertKey(tr, 0, (float)last);
                    int steps = (int)Math.Ceiling(kf.Duration / FlipStep);
                    for (int s = 1; s <= steps; s++)
                    {
                        double t = Math.Min(kf.Duration, s * FlipStep);
                        int i = FlipIndex(index(t), frames.Length);
                        if (i == last) continue;
                        anim.TrackInsertKey(tr, t, (float)i);
                        last = i;
                    }
                }
            }
        }
    }

    /// <summary>
    /// A kf's bone tracks sampled for <see cref="BuildAnimation(ClipSamples, ModelData)"/>: what <see cref="BuildAnimation(KfAnimation, ModelData, double, bool)"/>
    /// keys, each track's values packed as the engine stores a whole 3D track (per key the time, the transition 1, then
    /// x y z, or x y z w for a rotation). Makes no engine object, so a worker samples it; the main thread then makes the clip
    /// with one call per track instead of one per key.
    /// </summary>
    public sealed class ClipSamples
    {
        public KfAnimation Kf;
        public readonly List<(string Path, Animation.TrackType Type, float[] Keys)> Tracks = new();

        /// <summary>The bytes the samples keep: the packed keys and the kf's estimate (<see cref="KfAnimation.EstimatedBytes"/>).</summary>
        public long Bytes;
    }

    /// <summary>The bone tracks of <paramref name="kf"/> on <paramref name="md"/> (<see cref="ClipSamples"/>), each channel sampled
    /// as <see cref="BuildAnimation(KfAnimation, ModelData, double, bool)"/> samples it. No engine call: safe on a worker.</summary>
    public static ClipSamples SampleBones(KfAnimation kf, ModelData md, double fps = 30.0)
    {
        var s = new ClipSamples { Kf = kf };
        int nfr = FrameCount(kf, fps);
        var bad = new bool[nfr];
        // one set of frame arrays for the clip: Pack copies a channel's values out before the next channel overwrites them
        var into = new ChannelKeys(new Vector3[nfr], new Quaternion[nfr], new Vector3[nfr]);
        foreach (var (node, ch) in kf.Channels)
        {
            int bone = md.BoneIndex(node);
            if (bone < 0) continue;
            string path = $"{SkeletonName}:{md.Bones[bone].SkeletonName}";
            var k = SampleChannel(kf, md, ch, bone, nfr, bad, into);
            if (k.Position is { } pv) Pack(s, path, Animation.TrackType.Position3D, kf, nfr, Same(pv) ? 1 : nfr, 3, (f, o, i) => { var v = pv[f]; o[i] = v.X; o[i + 1] = v.Y; o[i + 2] = v.Z; });
            if (k.Rotation is { } rv) Pack(s, path, Animation.TrackType.Rotation3D, kf, nfr, Same(rv) ? 1 : nfr, 4, (f, o, i) => { var q = rv[f]; o[i] = q.X; o[i + 1] = q.Y; o[i + 2] = q.Z; o[i + 3] = q.W; });
            if (k.Scale is { } sv) Pack(s, path, Animation.TrackType.Scale3D, kf, nfr, Same(sv) ? 1 : nfr, 3, (f, o, i) => { var v = sv[f]; o[i] = v.X; o[i + 1] = v.Y; o[i + 2] = v.Z; });
        }
        s.Bytes += kf.EstimatedBytes();
        return s;
    }

    static void Pack(ClipSamples s, string path, Animation.TrackType type, KfAnimation kf, int nfr, int keys, int width, Action<int, float[], int> value)
    {
        int stride = 2 + width;
        var packed = new float[keys * stride];
        for (int f = 0; f < keys; f++)
        {
            int at = f * stride;
            packed[at] = (float)(kf.Duration * f / (nfr - 1));
            packed[at + 1] = 1f;   // the transition a key inserted by time gets
            value(f, packed, at + 2);
        }
        s.Tracks.Add((path, type, packed));
        s.Bytes += packed.Length * sizeof(float);
    }

    static string[] trackKeys = Array.Empty<string>();

    /// <summary>The clip of <see cref="SampleBones"/>' tracks and <paramref name="samples"/>' kf's material tracks: the same clip
    /// <see cref="BuildAnimation(KfAnimation, ModelData, double, bool)"/> makes (its key times kept as the engine's single
    /// precision track data), each bone track set whole. Main thread.</summary>
    public static Animation BuildAnimation(ClipSamples samples, ModelData md, double fps = 30.0)
    {
        var kf = samples.Kf;
        var anim = NewClip(kf);
        // the engine copies the path, the property name and the packed keys: each wrapper is let go here, not left to the
        // finalizer, and a bone's tracks (consecutive) share one path
        string last = null;
        NodePath np = null;
        foreach (var (path, type, keys) in samples.Tracks)
        {
            int tr = anim.AddTrack(type);
            if (path != last) { np?.Dispose(); np = new NodePath(path); last = path; }
            anim.TrackSetPath(tr, np);
            if (tr >= trackKeys.Length)
            {
                int n = trackKeys.Length;
                Array.Resize(ref trackKeys, Math.Max(tr + 1, n * 2));
                for (int i = n; i < trackKeys.Length; i++) trackKeys[i] = $"tracks/{i}/keys";
            }
            using var name = new StringName(trackKeys[tr]);
            using var v = Variant.CreateFrom(keys);
            anim.Set(name, v);
        }
        np?.Dispose();
        AddMaterialTracks(anim, kf, md, FrameCount(kf, fps));
        return anim;
    }

    // bake-form: begin
    public static Transform3D ToGodot(Xform x)
    {
        var r = x.R;
        float s = (float)x.S;
        var basis = new Basis(new Vector3((float)r[0], (float)r[3], (float)r[6]),
                              new Vector3((float)r[1], (float)r[4], (float)r[7]),
                              new Vector3((float)r[2], (float)r[5], (float)r[8])).Scaled(new Vector3(s, s, s));
        return new Transform3D(basis, new Vector3((float)x.T.X, (float)x.T.Y, (float)x.T.Z));
    }

    static Quaternion ToGodot(Quat q) => new Quaternion((float)q.X, (float)q.Y, (float)q.Z, (float)q.W).Normalized();
    // bake-form: end

    public ModelData LoadModel(string entry) => LoadModel(ModelArchive, entry);

    public ModelData LoadModel(string archive, string entry) =>
        keep == null ? ReadModel(archive, entry)
                     : keep.Get(keep.Models, (archive + "/" + entry).ToLowerInvariant(), () => ReadModel(archive, entry));

    /// <summary>One read of a model nif; a kept builder reads each once, so its load warnings show once. A nif with a D6
    /// joint has its NiPhysX chain read from the same parse (<see cref="ChainOf"/>).</summary>
    ModelData ReadModel(string archive, string entry)
    {
        var warnings = new List<string>();
        var md = ReadModelOff(archive, entry, warnings);
        foreach (var w in warnings) GD.PushWarning(w);
        return md;
    }

    /// <summary><see cref="ReadModel"/>'s read with no engine call, for a worker: its load warnings go to
    /// <paramref name="warnings"/> for the main thread to push (<see cref="Adopt"/> makes the model the builder's).</summary>
    internal ModelData ReadModelOff(string archive, string entry, List<string> warnings)
    {
        var nif = GlowWeights.Load(spec, packs, archive, entry);
        var md = ModelData.Load(nif);
        foreach (var w in md.Warnings) warnings.Add($"model {archive}/{entry}: {w}");
        for (int i = 0; i < nif.Blocks.Count; i++)
        {
            if (nif.Blocks[i].Type != "NiPhysXD6JointDesc") continue;
            try { if (PhysXChain.Read(nif, md) is { } chain) chains.AddOrUpdate(md, chain); }
            catch (System.Exception ex) { warnings.Add($"model {archive}/{entry} physx: {ex.Message}"); }
            break;
        }
        // the collision volumes of the hats and the pony tails (EquipApplier.HidePony), read from the same parse
        if (string.Equals(archive, Net.EquipApplier.ItemArchive, System.StringComparison.OrdinalIgnoreCase) && NifCollision.HasData(nif))
        {
            try { collisions.AddOrUpdate(md, NifCollision.Read(nif)); }
            catch (System.Exception ex) { warnings.Add($"model {archive}/{entry} collision: {ex.Message}"); }
        }
        // the nif's own transform controllers (a worn item's spinning propeller, turning ring: EquipApplier), read from the same parse
        for (int i = 0; i < nif.Blocks.Count; i++)
        {
            if (nif.Blocks[i].Type != "NiTransformController") continue;
            try { if (KfAnimation.FromControllers(nif, loopWhenAnyLoops: true) is { } c) controllers.AddOrUpdate(md, c); }
            catch (System.Exception ex) { warnings.Add($"model {archive}/{entry} controllers: {ex.Message}"); }
            break;
        }
        return md;
    }

    /// <summary>A model a worker read (<see cref="ReadModelOff"/>) taken as <see cref="LoadModel(string, string)"/>'s answer
    /// for the entry (main thread): a kept builder keeps it, or the one it has already.</summary>
    internal ModelData Adopt(string archive, string entry, ModelData md) =>
        keep == null ? md : keep.Get(keep.Models, (archive + "/" + entry).ToLowerInvariant(), () => md);

    /// <summary>The texture names a model's meshes draw with: their maps, environment map and flip frames, and the sources a
    /// sequence's flip evaluator can put on the base or the glow map (<see cref="SeqFlipFrames"/>). A worker's lookup list
    /// for the textures it decodes ahead (no engine call).</summary>
    internal static void TextureNames(ModelData md, HashSet<string> names)
    {
        void Name(string n) { if (!string.IsNullOrEmpty(n)) names.Add(n); }
        foreach (var m in md.Meshes)
        {
            foreach (var t in m.Textures.Values) Name(t);
            foreach (var t in m.Maps.Values) Name(t.File);
            Name(m.EnvMap);
            if (m.FlipFrames != null) foreach (var t in m.FlipFrames) Name(t);
            if (m.FlipMaps != null)
            {
                if (SeqFlipFrames(m, 0) is { } baseFlip) foreach (var t in baseFlip) Name(t);
                if (SeqFlipFrames(m, 4) is { } glowFlip) foreach (var t in glowFlip) Name(t);
            }
        }
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ModelData, PhysXChain> chains = new();
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ModelData, KfAnimation> controllers = new();
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ModelData, NifCollision> collisions = new();

    /// <summary>The collision volumes of an item model this builder read, null when its nif has none.</summary>
    public static NifCollision CollisionOf(ModelData md) => md != null && collisions.TryGetValue(md, out var c) ? c : null;

    /// <summary>The transform controllers of a model this builder read (<see cref="KfAnimation.FromControllers"/>, a looping
    /// clip when any controller loops), null when its nif has none that moves a node.</summary>
    public static KfAnimation ControllersOf(ModelData md) => md != null && controllers.TryGetValue(md, out var c) ? c : null;

    /// <summary>The NiPhysX chain (<see cref="PhysXChain"/>) of a model this builder read, null when its nif has no D6 joint
    /// (every jointed item chain is a kfm model's nif; the census in PhysXChainTests).</summary>
    public static PhysXChain ChainOf(ModelData md) => md != null && chains.TryGetValue(md, out var chain) ? chain : null;

    /// <summary>A model read from a loaded nif, its load warnings pushed under <paramref name="name"/>; every model read in
    /// the game goes through here so none is silent. <paramref name="started"/>: the nif plays as an effect
    /// (<see cref="TimeCtl.Runs"/>).</summary>
    public static ModelData Read(NifFile nif, string name, bool started = false)
    {
        var md = ModelData.Load(nif, started: started);
        foreach (var w in md.Warnings) GD.PushWarning($"model {name}: {w}");
        return md;
    }

    /// <summary>Whether <see cref="ModelArchive"/> holds the kf <paramref name="entry"/> (<see cref="LoadKf"/> reads it), without reading it.</summary>
    public bool HasKf(string entry) => packs.Exists(ModelArchive, entry);

    public KfAnimation LoadKf(string entry, string sequenceName = null) => KfAnimation.Read(spec, packs.Read(ModelArchive, entry), sequenceName);

    /// <summary>A KF sequence sampled on a model (<see cref="BuildAnimation"/>); a kept builder hands out the one it built for the same model.</summary>
    public Animation KfAnimationFor(string entry, ModelData md) =>
        keep == null ? BuildAnimation(LoadKf(entry), md)
                     : keep.Get(keep.Animations, (entry, md), () => BuildAnimation(LoadKf(entry), md));

    /// <summary>
    /// <see cref="Build"/> with the meshes of <paramref name="meshes"/>: a model mesh built before takes the mesh it built
    /// then, a new one is built and added. The caller keeps the table with its parsed model (NpcLayer's model per row), so a
    /// repeat body of the model builds no mesh. Its skeleton, skin, twins and node state are its own. A mesh's own materials
    /// are then shared by every body of the model: a body that changes a material value takes its own copy first (a surface
    /// override: NpcLayer.GatherBoostMaterials, EquipApplier's dyes, NodeFade) or sets an instance value.
    /// </summary>
    /// <summary>
    /// <see cref="Build"/> for an effect nif read from <paramref name="nifEntry"/> in the effect archive: its texture names
    /// resolve as the client resolves them. CFileSystem::FindTexturePath (filesystem.cpp:708-747) tries the nif's own folder
    /// with the lower-cased name first, then the table of its kind: a nif under the effect folder takes table 0, which
    /// FUN_14039ee50 (filesystem.cpp:1351-1378) fills with the files under the effect folder's textures/ only
    /// (MS2SearchTexturePath::GetNextSearchPath, ms2searchtexturepath.cpp:37-48, asks it with the nif's folder,
    /// nifeffectparam.cpp:1525-1540). An item's archive or the model textures can hold another file of the same name (the
    /// floria fairy mantle's 11850083_c_mtfloriafairy_s.dds: DXT5 with alpha in the effect textures, DXT1 without in
    /// item_mantle), so the builder's archive order alone could take the wrong one. A name in neither falls back to that order.
    /// </summary>
    public Node3D BuildEffect(ModelData md, string name, string nifEntry, Dictionary<ModelMesh, ArrayMesh> meshes = null)
    {
        var was = effectNifDir;
        effectNifDir = EffectDir(nifEntry);
        try
        {
            var root = meshes == null ? Build(md, name) : Build(md, name, meshes);
            root.SetMeta(EffectNodeMeta, true);
            return root;
        }
        finally { effectNifDir = was; }
    }

    /// <summary>The folder of an effect nif entry, lower case with its slash ("" for none).</summary>
    internal static string EffectDir(string nifEntry)
    {
        string n = nifEntry.Replace('\\', '/').ToLowerInvariant();
        return n[..(n.LastIndexOf('/') + 1)];
    }

    /// <summary>The effect archive folder of the effect nif <see cref="BuildEffect"/> builds (null outside it). Main thread
    /// only: the main-thread loads (<see cref="Texture"/>, <see cref="FrameImage"/>, <see cref="FlipArray"/>) hand it to the
    /// lookup; a worker's lookup (<see cref="FindQuiet"/>) never reads it, so a field texture a worker resolves while the
    /// main thread builds an effect is not taken from that effect's folder.</summary>
    string effectNifDir;
    const string EffectArchive = "Resource/Model/Effect", EffectTextureFolder = "textures/";

    /// <summary>A texture cache key: an effect nif's names resolve by its folder (<see cref="BuildEffect"/>), so they are
    /// kept apart from the builder's own.</summary>
    static string TextureCacheKey(string fileName, string effectDir) => effectDir == null ? fileName : "fx:" + effectDir + "|" + fileName;

    /// <summary>The effect archive entry an effect nif's texture name resolves to (FindTexturePath: its own folder, then the
    /// effect textures table; the .dds of the same name after each, as <see cref="FindTexture"/>); null when neither has it.
    /// <paramref name="effectDir"/> is the nif's folder (<see cref="effectNifDir"/>), passed in by the caller.</summary>
    string EffectTextureEntry(string fileName, string effectDir)
    {
        string n = fileName.Trim().Replace('\\', '/');
        // a name that starts with '.' drops up to its first '/' (filesystem.cpp:712-715)
        if (n.StartsWith('.') && n.IndexOf('/') is var s and >= 0) n = n[(s + 1)..];
        n = n.ToLowerInvariant();
        string dds = n.EndsWith(".dds", StringComparison.Ordinal) ? null : System.IO.Path.ChangeExtension(n, ".dds");
        // the table is keyed by file name (filesystem.cpp:1360-1361), so a name with a folder in it finds nothing there
        string file = n[(n.LastIndexOf('/') + 1)..];
        if (packs.Exists(EffectArchive, effectDir + n)) return effectDir + n;
        if (dds != null && packs.Exists(EffectArchive, effectDir + dds)) return effectDir + dds;
        if (file != n) return null;
        var table = EffectTextureTable();
        return table.TryGetValue(n, out var e) ? e : dds != null && table.TryGetValue(dds, out e) ? e : null;
    }

    static readonly PackCache<Dictionary<string, string>> effectTextures = new();

    /// <summary>The effect textures table (texturePaths[0]): every file under the effect folder's textures/, at any depth,
    /// by its file name, the first one listed winning. CFileSystem::FUN_14039ee50 (filesystem.cpp:1351-1378) walks each
    /// archive's texture paths and inserts (file name, path) for each one under effectDirectory + "textures/" (std::map
    /// insert, so a later path of the same name is dropped): the seagull fishing rod's 19000069_fishingrod069_s.dds is
    /// textures/bg/'s, not the model textures' bg_map file of that name. Made once per pack set.</summary>
    Dictionary<string, string> EffectTextureTable() => effectTextures.GetValue(packs, static p =>
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in p.List(EffectArchive))
            if (e.StartsWith(EffectTextureFolder, StringComparison.OrdinalIgnoreCase)) map.TryAdd(e[(e.LastIndexOf('/') + 1)..], e);
        return map;
    });

    public Node3D Build(ModelData md, string name, Dictionary<ModelMesh, ArrayMesh> meshes, Dictionary<ModelMesh, Material> glowMats = null)
    {
        var was = buildMeshes;
        var wasGlow = buildGlowMats;
        buildMeshes = meshes;
        buildGlowMats = glowMats;
        try { return Build(md, name); }
        finally { buildMeshes = was; buildGlowMats = wasGlow; }
    }

    /// <summary>The builder keeps its models, meshes and materials itself (<see cref="Ui"/>).</summary>
    public bool Keeps => keep != null;

    /// <summary>The mesh table of the <see cref="Build"/> running (null: none).</summary>
    Dictionary<ModelMesh, ArrayMesh> buildMeshes;
    /// <summary>The glow twin material table of the <see cref="Build"/> running (null: none).</summary>
    Dictionary<ModelMesh, Material> buildGlowMats;

    /// <summary>The mesh of a model mesh (<see cref="BuildMesh"/> with its defaults); a kept builder, or the mesh table of the
    /// build running, hands out the one it built before.</summary>
    public ArrayMesh SharedMesh(ModelMesh m)
    {
        if (buildMeshes == null) return KeptMesh(m);
        if (!buildMeshes.TryGetValue(m, out var own)) buildMeshes[m] = own = KeptMesh(m);
        else if (keep != null)
        {
            // a hit in a shared table still counts as a use for a kept builder, so its Trim keeps what the mesh was built from
            keep.Used.Add(m);
            if (keep.MeshUses.TryGetValue(m, out var uses)) keep.Used.UnionWith(uses);
        }
        return own;
    }

    /// <summary>A mesh of one face with no size, with the material, the marks and the kinds of arrays of <see cref="SharedMesh"/>'s
    /// (<see cref="AnimBake.StandIns"/>).</summary>
    internal ArrayMesh StandInMesh(ModelMesh m)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new Vector3[3];
        arrays[(int)Mesh.ArrayType.TexUV] = new Vector2[3];
        if (DetailOnUv2(m)) arrays[(int)Mesh.ArrayType.TexUV2] = new Vector2[3];
        var mesh = new ArrayMesh();
        using (arrays) mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        SpawnCost.Enter(SpawnCost.Part.Material);
        mesh.SurfaceSetMaterial(0, BuildMaterial(m, false));
        SpawnCost.Leave();
        TagMaterialType(mesh, m);
        return mesh;
    }

    ArrayMesh KeptMesh(ModelMesh m)
    {
        if (keep == null) return OwnMesh(m);
        keep.Used.Add(m);
        if (keep.Meshes.TryGetValue(m, out var am)) { keep.Used.UnionWith(keep.MeshUses[m]); return am; }
        keep.Recording = new List<object>();
        try { am = OwnMesh(m); }
        finally { keep.MeshUses[m] = keep.Recording; keep.Recording = null; }
        return keep.Meshes[m] = am;
    }

    /// <summary>A model mesh's own mesh: <see cref="BuildMesh"/> with its defaults, or a shimmer mesh's
    /// <see cref="ShimmerMesh"/>.</summary>
    ArrayMesh OwnMesh(ModelMesh m)
    {
        SpawnCost.Enter(SpawnCost.Part.Mesh);
        var mesh = m.Shimmer ? ShimmerMesh(m) : BuildMesh(m, uv2: DetailOnUv2(m));
        SpawnCost.Leave();
        return mesh;
    }

    /// <summary>
    /// A shimmer mesh in its field_lit SHIMMER form (<see cref="FieldShader"/>), as field entities draw it: the vertex
    /// colours in CUSTOM0 and a COLOR of alpha 0, so the shader takes the material's own diffuse (no instance colour).
    /// Drawn only on <see cref="Field.ShimmerLayer"/>, where it writes the scene's offset (ShimmerPass).
    /// </summary>
    public ArrayMesh ShimmerMesh(ModelMesh m)
    {
        // BuildMesh's field form (instanceColor) made from the model's own arrays: reading a built mesh's surface back
        // would wait on the render thread
        var arrays = MeshArrays(m, out ulong format, skin: m.Skinned, instanceColor: true);
        arrays[(int)Mesh.ArrayType.Color] = new Color[m.Positions.Length / 3];
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, (Mesh.ArrayFormat)format);
        mesh.SurfaceSetMaterial(0, BuildMaterial(m, true));
        TagMaterialType(mesh, m);
        if (m.Billboard >= 0) mesh.CustomAabb = BillboardAabb(m);
        else if (m.Morph != null) mesh.CustomAabb = MorphAabb(m);
        return mesh;
    }

    /// <summary>
    /// What a kept builder holds: the parsed models, their sampled animations and built meshes, and (with
    /// <see cref="textures"/>) the textures. <see cref="Trim"/> drops what the last look did not use, so it holds one look.
    /// </summary>
    sealed class Kept
    {
        public readonly Dictionary<string, ModelData> Models = new();     // lower-case archive/entry
        public readonly Dictionary<(string, ModelData), Animation> Animations = new();
        public readonly Dictionary<ModelMesh, ArrayMesh> Meshes = new();
        public readonly Dictionary<ModelMesh, List<object>> MeshUses = new();   // the textures and flipbooks a kept mesh's material holds
        public readonly HashSet<object> Used = new();
        public List<object> Recording;

        public void Use(object key) { Used.Add(key); Recording?.Add(key); }

        public V Get<K, V>(Dictionary<K, V> d, K key, Func<V> make)
        {
            Used.Add(key);
            if (!d.TryGetValue(key, out var v)) d[key] = v = make();
            return v;
        }

        public void Trim<K, V>(Dictionary<K, V> d)
        {
            foreach (var k in d.Keys.Where(k => !Used.Contains(k)).ToList()) d.Remove(k);
        }
    }
    Kept keep;

    static ModelBuilder ui;

    /// <summary>
    /// The builder of the UI's character views (the HUD portrait, a dialog's avatar), kept while they show the same look:
    /// each of them built the player again from the pack, parsing the body, its animations and every item model and
    /// loading every texture once per open. It holds the last look only (<see cref="Trim"/>) and is dropped on logout
    /// and character choice (<see cref="DropUi"/>). Main thread. Each look build starts with a new builder's texture
    /// archive order (the EquipApplier of the last look put the Item archive first), so the body's textures are looked up
    /// as a new builder looks them up.
    /// </summary>
    public static ModelBuilder Ui(PackSet packs, string nifXml)
    {
        var spec = SharedSpec(nifXml);
        if (ui == null || ui.packs != packs || ui.spec != spec) ui = new ModelBuilder(spec, packs) { keep = new Kept() };
        ui.TextureArchives = new[] { TextureArchive };
        return ui;
    }

    /// <summary>Drops the UI builder's kept look: on leaving the game (logout, character select), on choosing a character
    /// and on a session reset. A dropped game connection does not drop it: the look stays kept (one look, see
    /// <see cref="Trim"/>) until one of those, and the next look build trims it to the new look anyway.</summary>
    public static void DropUi() => ui = null;

    /// <summary>The keys of what a kept builder holds (models by archive/entry, animations by entry), for checks.</summary>
    public IEnumerable<string> KeptKeys() => keep == null ? Enumerable.Empty<string>()
        : keep.Models.Keys.Concat(keep.Animations.Keys.Select(k => k.Item1)).Concat(textures.Keys);

    /// <summary>A kept builder drops the models, animations, meshes and textures the build since the last Trim did not use.</summary>
    public void Trim()
    {
        if (keep == null) return;
        keep.Trim(keep.Models); keep.Trim(keep.Animations); keep.Trim(keep.Meshes); keep.Trim(keep.MeshUses);
        foreach (var k in flipArrays.Keys.Where(k => !keep.Used.Contains("flip:" + k)).ToList()) flipArrays.Remove(k);
        foreach (var k in textures.Keys.Where(k => !keep.Used.Contains("tex:" + k.ToLowerInvariant())).ToList()) textures.Remove(k);
        keep.Used.Clear();
    }

    /// <summary>Parents and rests of a model's bones on its skeleton, then the poses reset to them.</summary>
    public static void SetRests(Skeleton3D skel, ModelData md)
    {
        for (int i = 0; i < md.Bones.Count; i++)
        {
            skel.SetBoneParent(i, md.Bones[i].Parent);
            // a zero-scale rest has no rotation to read back (the pose is kept as a quaternion), so the rest carries
            // scale 1 and the pose the zero scale
            var rest = md.Bones[i].Rest;
            skel.SetBoneRest(i, ToGodot(rest.S == 0 ? rest with { S = 1 } : rest));
        }
        skel.ResetBonePoses();
        for (int i = 0; i < md.Bones.Count; i++)
            if (md.Bones[i].Rest.S == 0) skel.SetBonePoseScale(i, Vector3.Zero);
    }

    /// <summary>
    /// The skin of a skinned mesh: each bone binds through that mesh's skin bone transform (NiSkinningMeshModifier), not
    /// through the file's node pose. The two agree on the player's body (within 4e-5), but many NPC, effect and map
    /// models store another pose (an effect creature rests or hides there), and meshes of one model may bind one bone
    /// differently, so each skinned mesh has its own skin; bones outside the mesh's skin keep World^-1.
    /// The skin holds a bind only for the bones the mesh's vertices are weighted to (<see cref="ModelMesh.SkinJoints"/>, in
    /// that order; <see cref="BuildMesh"/> writes the joints renumbered to match), so the skeleton computes no bind matrix
    /// for a bone that moves none of its vertices. The vertices move exactly as with a bind for every bone.
    /// </summary>
    public static Skin SkinOf(ModelData md, ModelMesh m)
    {
        var skin = new Skin();
        int n = SkinBindCount(md, m);
        for (int k = 0; k < n; k++)
        {
            int i = SkinBindBone(md, m, k);
            skin.AddBind(i, BindOf(md, m, i));
        }
        return skin;
    }

    // bake-form: begin
    /// <summary>The number of binds <see cref="SkinOf"/> gives a skinned mesh: its weighted bones, or every bone without a joint map.</summary>
    public static int SkinBindCount(ModelData md, ModelMesh m) => JointMap(m)?.Used.Length ?? md.Bones.Count;

    /// <summary>The model bone of a skinned mesh's bind <paramref name="k"/> (see <see cref="SkinBindCount"/>).</summary>
    public static int SkinBindBone(ModelData md, ModelMesh m, int k) => JointMap(m)?.Used[k] ?? k;

    /// <summary>A skinned mesh's joint map (<see cref="ModelMesh.SkinJoints"/>): its skin's bones and the vertex joints into them.</summary>
    public static SkinJointMap JointMap(ModelMesh m) => m.SkinJoints;

    /// <summary>Bone <paramref name="i"/>'s bind pose in a skinned mesh's skin: the mesh's skin bone transform, else the bone's World^-1.</summary>
    public static Transform3D BindOf(ModelData md, ModelMesh m, int i) =>
        m.SkinBinds != null && m.SkinBinds.TryGetValue(i, out var bind) ? ToGodot(bind)
            : md.Bones[i].World.S == 0 ? Transform3D.Identity : ToGodot(md.Bones[i].World).AffineInverse();
    // bake-form: end

    /// <summary>Root (Y-up) -> Model (file Z-up, scene root transform) -> Skeleton + meshes; AnimationPlayer under Model.</summary>
    public Node3D Build(ModelData md, string name)
    {
        var root = new Node3D { Name = name };
        var model = new Node3D { Name = "Model", Transform = new Transform3D(new Basis(Vector3.Right, -Mathf.Pi / 2), Vector3.Zero) * ToGodot(md.RootLocal) };
        root.AddChild(model);

        var skel = new Skeleton3D { Name = SkeletonName };
        model.AddChild(skel);
        SpawnCost.Enter(SpawnCost.Part.Skeleton);
        AddBones(skel, md);
        SetRests(skel, md);
        SpawnCost.Leave();

        for (int mesh = 0; mesh < md.Meshes.Count; mesh++)
        {
            var m = md.Meshes[mesh];
            var mi = new MeshInstance3D { Name = MeshNodeName(m), Mesh = SharedMesh(m) };
            mi.SetMeta(MeshIndexMeta, mesh);
            // a "NoShadow"-tagged subtree never gets the caster mark (ModelMesh.NoShadow)
            if (m.NoShadow) mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            SpawnCost.Enter(SpawnCost.Part.Skin);
            var skin = m.Skinned ? SkinOf(md, m) : null;
            SpawnCost.Leave();
            if (m.Skinned)
            {
                skel.AddChild(mi);
                mi.Skin = skin;
                mi.Skeleton = "..";
            }
            else if (m.ParentBone >= 0)
            {
                var att = new BoneAttachment3D { Name = mi.Name + "_attach", BoneName = md.Bones[m.ParentBone].SkeletonName };
                skel.AddChild(att);
                mi.Transform = ToGodot(m.Local);
                att.AddChild(mi);
            }
            else
            {
                mi.Transform = ToGodot(m.Local);
                skel.AddChild(mi);
            }
            if (m.Shimmer)
            {
                // a shimmer mesh is never drawn as colour (ms2renderlistprocessor.cpp:198, :693): its field_lit SHIMMER
                // form (ShimmerMesh) draws only on the shimmer layer, where ShimmerPass bends the scene behind it, as for
                // field entities and effects; its glow map still joins the glow pass (HasGlowTwin)
                mi.Layers = Field.ShimmerLayer;
                mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                ShimmerPass.Watch(mi, mi.GetAabb());
                AddGlowTwin(mi, m, skin);
                continue;
            }
            // the traced sun leaves out a character's own light (its camera-locked key, in character_lit's traced emission)
            if (PathTracer.Active && LightForm(m) == 0) mi.Layers |= Field.KeyLitLayer;
            Attached(mi, m, skel, b => b, this, AddGlowTwin(mi, m, skin));
        }

        var player = new AnimationPlayer { Name = "AnimationPlayer" };
        model.AddChild(player);
        player.RootNode = "..";
        player.AddAnimationLibrary("", new AnimationLibrary());
        return root;
    }

    /// <param name="skin">false: drop bone data (static placement of a skinned prop, drawn in its bind pose)</param>
    /// <param name="instanceColor">field mesh: the MultiMesh instance colour is the material colour (field_lit shader)</param>
    /// <param name="uv2">the second uv set as UV2 without instanceColor (effect meshes: a map may read uv set 1)</param>
    /// <param name="vertexColor">the vertex colours as COLOR without instanceColor (effect meshes whose material takes them)</param>
    /// <param name="effectMorph">An effect mesh's keyed morph (ModelMesh.AnyMorph, at most <see cref="EffectMorphTargets"/>
    /// offset targets): its target 0 as the vertices, the offsets in CUSTOM0-3 (EffectInstance's morph shader), and a bound
    /// that holds every weight the keys reach.</param>
    /// <param name="fieldColor">with instanceColor: this colour as every vertex's COLOR (<see cref="WithFieldColor"/>), for a
    /// field mesh drawn as no MultiMesh instance</param>
    public ArrayMesh BuildMesh(ModelMesh m, bool skin = true, bool instanceColor = false, bool uv2 = false, bool vertexColor = false, MorphAnim effectMorph = null, Color? fieldColor = null)
    {
        // the character form of a mesh the engine read itself is made there, with no array of it here
        var mesh = m.Geometry != null && !instanceColor && !vertexColor && effectMorph == null
            ? NativeMeshes.Take(m, skin, uv2) : null;
        if (mesh == null)
        {
            var arrays = MeshArrays(m, out ulong format, skin, instanceColor, uv2, vertexColor, effectMorph, fieldColor);
            mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, (Mesh.ArrayFormat)format);
        }
        SpawnCost.Enter(SpawnCost.Part.Material);
        mesh.SurfaceSetMaterial(0, BuildMaterial(m, instanceColor));
        SpawnCost.Leave();
        TagMaterialType(mesh, m);
        bool ownUv2 = !uv2 || DetailOnUv2(m);
        if (instanceColor && m.Billboard >= 0) mesh.CustomAabb = BillboardAabb(m);
        else if (m.Billboard >= 0 && !m.Skinned && effectMorph == null && ownUv2 && !vertexColor) mesh.CustomAabb = BillboardAabb(m);   // a drop's icon and orb planes: turned about their billboard node
        else if (instanceColor && m.Morph != null) mesh.CustomAabb = MorphAabb(m);
        else if (effectMorph != null) mesh.CustomAabb = MorphAabb(effectMorph.Base ?? m.Positions, effectMorph);
        if (skin && !instanceColor && ownUv2 && !vertexColor && effectMorph == null) Sources.AddOrUpdate(mesh, m);
        if (instanceColor && effectMorph == null) FaceSources.AddOrUpdate(mesh, m);   // field meshes: their model stays in the field's cache
        return mesh;
    }

    /// <summary>A line list mesh (<see cref="ModelMesh.Lines"/>) as the client draws it: D3DPT_LINELIST of its index pairs
    /// (NiDX9Renderer::GetDX9PrimitiveFromNiMeshPrimitiveType, NiDX9Renderer.cpp:4876-4905), one pixel wide. Such a mesh has
    /// positions only (no normals or uvs), so the client lights it with no lights but the ambient: the emissive plus, under
    /// LIGHTING_E_A_D, the material ambient times the scene ambient (line_lit.gdshaderinc, NiStandardMaterial.cpp:664-675,
    /// 3442-3486). Main thread.</summary>
    public static ArrayMesh BuildLineMesh(ModelMesh m)
    {
        int nv = m.Positions.Length / 3;
        var pos = new Vector3[nv];
        for (int i = 0; i < nv; i++) pos[i] = new Vector3(m.Positions[i * 3], m.Positions[i * 3 + 1], m.Positions[i * 3 + 2]);
        using var arrays = new Godot.Collections.Array();   // AddSurfaceFromArrays copies it
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = pos;
        arrays[(int)Mesh.ArrayType.Index] = m.Indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, arrays);
        mesh.SurfaceSetMaterial(0, LineMaterial(m));
        return mesh;
    }

    /// <summary>The material of a line list mesh (<see cref="BuildLineMesh"/>): line_lit, blended when the mesh's alpha
    /// blend is on and its material alpha is below 1. The ambient is 0 under LIGHTING_E (<see cref="ModelMesh.LightingE"/>:
    /// the vertex colour property's lighting bit, NiVertexColorProperty::GetLightingMode), the material's under
    /// LIGHTING_E_A_D (the default without the property).</summary>
    public static ShaderMaterial LineMaterial(ModelMesh m)
    {
        var e = m.Emissive ?? Zero3;
        var amb = !m.LightingE && m.Ambient != null ? m.Ambient : Zero3;
        float a = m.AlphaBlendOn ? m.MaterialAlpha : 1f;
        var mat = new ShaderMaterial { Shader = a < 1f ? (lineBlendShader ??= GD.Load<Shader>("res://shaders/line_lit_blend.gdshader")) : (lineShader ??= GD.Load<Shader>("res://shaders/line_lit.gdshader")) };
        mat.SetShaderParameter(LineEmissiveParam, new Vector3(e[0], e[1], e[2]));
        mat.SetShaderParameter(LineAmbientParam, new Vector3(amb[0], amb[1], amb[2]));
        mat.SetShaderParameter(LineAlphaParam, a);
        return mat;
    }

    static Shader lineShader, lineBlendShader;
    static readonly float[] Zero3 = new float[3];
    public static readonly StringName LineEmissiveParam = "mat_emissive", LineAmbientParam = "mat_ambient", LineAlphaParam = "mat_alpha";

    /// <summary>The model mesh each mesh <see cref="BuildMesh"/> made with its defaults came from (as long as the mesh
    /// lives): a mesh's arrays from the model, not read back from the renderer.</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ArrayMesh, ModelMesh> Sources = new();

    /// <summary>The model mesh <paramref name="mesh"/> was built from by <see cref="BuildMesh"/>'s defaults (its arrays are
    /// <see cref="MeshArrays"/>' of it), false when it was not.</summary>
    public static bool SourceOf(ArrayMesh mesh, out ModelMesh m) => Sources.TryGetValue(mesh, out m);

    /// <summary>The model mesh whose positions and indices each field mesh's vertex and index arrays are (<see cref="MeshArrays"/>' of
    /// it with the instance colour and no effect morph), as long as the mesh lives: <see cref="Faces"/> makes its triangles from them.</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Mesh, ModelMesh> FaceSources = new();

    /// <summary>Marks <paramref name="mesh"/> as made of <paramref name="m"/>'s positions and <see cref="MeshArrays"/>' indices
    /// (a copy of a <see cref="BuildMesh"/> mesh with other attributes, FieldProps' field meshes).</summary>
    public static void SetFaceSource(Mesh mesh, ModelMesh m) => FaceSources.AddOrUpdate(mesh, m);

    /// <summary>The meshes <see cref="Faces"/> read back from the renderer, since the start (no model mesh known).</summary>
    public static int FacesReadBack;

    /// <summary>
    /// <see cref="Mesh.GetFaces"/> of <paramref name="mesh"/> without reading its surface back: a mesh made of a model mesh
    /// (<see cref="BuildMesh"/>, <see cref="SetFaceSource"/>) gives the triangles of that mesh's arrays as Mesh::get_faces
    /// gives them (<see cref="FacesOf"/>). GetFaces asks the renderer for the arrays, which waits on the render thread
    /// (40-70 ms on a large field mesh during a walk); a mesh of no known model mesh still takes it.
    /// </summary>
    public static Vector3[] Faces(Mesh mesh)
    {
        if (mesh == null) return [];
        if (FaceSources.TryGetValue(mesh, out var m) && FacesOf(m) is { } f) return f;
        FacesReadBack++;
        return mesh.GetFaces();
    }

    /// <summary>
    /// Mesh::generate_triangle_mesh then TriangleMesh::get_faces on the one triangle surface <see cref="MeshArrays"/> makes of
    /// <paramref name="m"/>: the vertex of each index, in the swapped order the surface holds, each snapped to 0.0001 as
    /// TriangleMesh::create keys its vertices (Vector3::snappedf, Math::snapped in double). An index count that is zero or no
    /// multiple of 3 gives no faces (the surface is skipped), an index out of the vertices none either (the build fails).
    /// Null when the model mesh has no index array (the surface is then not indexed).
    /// </summary>
    public static Vector3[] FacesOf(ModelMesh m)
    {
        var p = m.Positions;
        var idx = m.Indices;
        if (p == null || idx == null || idx.Length == 0) return null;
        if (idx.Length % 3 != 0) return [];
        int nv = p.Length / 3;
        var f = new Vector3[idx.Length];
        for (int i = 0; i < idx.Length; i += 3)
        {
            int a = idx[i], b = idx[i + 2], c = idx[i + 1];   // MeshArrays swaps the last two of each triangle
            if ((uint)a >= (uint)nv || (uint)b >= (uint)nv || (uint)c >= (uint)nv) return [];
            f[i] = SnapFace(p, a);
            f[i + 1] = SnapFace(p, b);
            f[i + 2] = SnapFace(p, c);
        }
        return f;
    }

    static Vector3 SnapFace(float[] p, int v) => new(SnapFace(p[v * 3]), SnapFace(p[v * 3 + 1]), SnapFace(p[v * 3 + 2]));

    /// <summary>Math::snapped(double, double) with TriangleMesh::create's step, a real_t 0.0001.</summary>
    static float SnapFace(float x)
    {
        const double step = 0.0001f;
        return (float)(Math.Floor(x / step + 0.5) * step);
    }

    /// <summary>The material <see cref="BuildMesh"/> gives a character mesh (main thread: it loads textures).</summary>
    public Material CharacterMaterial(ModelMesh m) => BuildMaterial(m, false);

    /// <summary><see cref="BuildMesh"/>'s surface arrays and custom formats, with no engine object (a worker thread may make
    /// them).</summary>
    public static Godot.Collections.Array MeshArrays(ModelMesh m, out ulong format, bool skin = true, bool instanceColor = false, bool uv2 = false, bool vertexColor = false, MorphAnim effectMorph = null, Color? fieldColor = null)
    {
        var positions = effectMorph?.Base ?? m.Positions;
        int nv = positions.Length / 3;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        var pos = new Vector3[nv];
        for (int i = 0; i < nv; i++) pos[i] = new Vector3(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]);
        arrays[(int)Mesh.ArrayType.Vertex] = pos;
        if (m.Normals != null)
        {
            var n = new Vector3[nv];
            for (int i = 0; i < nv; i++) n[i] = new Vector3(m.Normals[i * 3], m.Normals[i * 3 + 1], m.Normals[i * 3 + 2]);
            arrays[(int)Mesh.ArrayType.Normal] = n;
        }
        if (!instanceColor || m.TakesCharacterLight())
        {
            // character_lit and field_lit's CHARACTER form read TANGENT/BINORMAL, so every surface they draw needs a tangent array (Godot warns otherwise).
            // Godot keeps the tangent and a handedness sign; it rebuilds the binormal as cross(normal, tangent) * sign.
            // Meshes without the NIF's tangent frame get a placeholder frame; their normal map and hair term stay off
            // (SetCharacterLight gates both on m.HasTangents).
            var t = new float[nv * 4];
            for (int i = 0; i < nv; i++)
            {
                Vector3 tt;
                float w = 1f;
                if (m.Tangents != null)
                {
                    tt = new Vector3(m.Tangents[i * 3], m.Tangents[i * 3 + 1], m.Tangents[i * 3 + 2]);
                    if (m.Normals != null && m.Binormals != null)
                    {
                        var nn = new Vector3(m.Normals[i * 3], m.Normals[i * 3 + 1], m.Normals[i * 3 + 2]);
                        var bb = new Vector3(m.Binormals[i * 3], m.Binormals[i * 3 + 1], m.Binormals[i * 3 + 2]);
                        w = nn.Cross(tt).Dot(bb) < 0 ? -1f : 1f;
                    }
                }
                else
                {
                    var nn = m.Normals != null ? new Vector3(m.Normals[i * 3], m.Normals[i * 3 + 1], m.Normals[i * 3 + 2]) : Vector3.Up;
                    tt = nn.Cross(Mathf.Abs(nn.Y) < 0.9f ? Vector3.Up : Vector3.Right).Normalized();
                }
                t[i * 4] = tt.X; t[i * 4 + 1] = tt.Y; t[i * 4 + 2] = tt.Z; t[i * 4 + 3] = w;
            }
            arrays[(int)Mesh.ArrayType.Tangent] = t;
        }
        if (m.Uvs != null)
        {
            var uv = new Vector2[nv];
            for (int i = 0; i < nv; i++) uv[i] = new Vector2(m.Uvs[i * 2], m.Uvs[i * 2 + 1]);
            arrays[(int)Mesh.ArrayType.TexUV] = uv;
        }
        if (m.Skinned && skin)
        {
            arrays[(int)Mesh.ArrayType.Bones] = JointMap(m)?.Compact ?? m.Joints;   // the indices of SkinOf's binds
            arrays[(int)Mesh.ArrayType.Weights] = m.Weights;
        }
        format = 0;
        if ((instanceColor || uv2) && m.Uvs1 != null)
        {
            var u2 = new Vector2[nv];
            for (int i = 0; i < nv; i++) u2[i] = new Vector2(m.Uvs1[i * 2], m.Uvs1[i * 2 + 1]);
            arrays[(int)Mesh.ArrayType.TexUV2] = u2;
        }
        // character meshes carry COLOR where their vertex colours stand in for a colour term or the opacity (CharacterMaterial)
        if ((vertexColor || m.VertexColors.Any) && !instanceColor && m.Colors != null)
        {
            var c = new Color[nv];
            for (int i = 0; i < nv; i++) c[i] = new Color(m.Colors[i * 4], m.Colors[i * 4 + 1], m.Colors[i * 4 + 2], m.Colors[i * 4 + 3]);
            arrays[(int)Mesh.ArrayType.Color] = c;
        }
        if (instanceColor)
        {
            // field meshes: second uv set as UV2, vertex colours as CUSTOM0 so that COLOR stays the instance colour
            // and a keyed morph's targets 1-3 as offsets in CUSTOM1-3 (field_morph)
            if (m.Colors != null) arrays[(int)Mesh.ArrayType.Custom0] = m.Colors;
            if (m.Morph != null)
                for (int t = 0; t < m.Morph.Deltas.Length; t++) arrays[(int)Mesh.ArrayType.Custom1 + t] = m.Morph.Deltas[t];
            else if (GlowHighUvs(m) is { } gu) arrays[(int)Mesh.ArrayType.Custom1] = gu;
            format |= FieldCustomFormat(m);
            if (fieldColor is { } fc)
            {
                var c = new Color[nv];
                Array.Fill(c, fc);
                arrays[(int)Mesh.ArrayType.Color] = c;
            }
        }
        else if (effectMorph != null)
            for (int t = 0; t < effectMorph.Deltas.Length && t < EffectMorphTargets; t++)
            {
                arrays[(int)Mesh.ArrayType.Custom0 + t] = effectMorph.Deltas[t];
                format |= (ulong)Mesh.ArrayCustomFormat.RgbFloat << CustomShift[t];
            }
        // file triangles are counter-clockwise (as in the glTF export); Godot's front faces are clockwise
        var idx = (int[])m.Indices.Clone();
        for (int i = 0; i + 2 < idx.Length; i += 3) (idx[i + 1], idx[i + 2]) = (idx[i + 2], idx[i + 1]);
        arrays[(int)Mesh.ArrayType.Index] = idx;
        return arrays;
    }

    /// <summary>The offset targets an effect mesh's morph can carry: one per custom array (CUSTOM0-3).</summary>
    public const int EffectMorphTargets = 4;

    static readonly int[] CustomShift =
    {
        (int)Mesh.ArrayFormat.FormatCustom0Shift, (int)Mesh.ArrayFormat.FormatCustom1Shift,
        (int)Mesh.ArrayFormat.FormatCustom2Shift, (int)Mesh.ArrayFormat.FormatCustom3Shift,
    };

    /// <summary>The custom array formats of a field mesh: rgba vertex colours in CUSTOM0, morph offsets (xyz) in CUSTOM1-3,
    /// or else the glow map's uv set past the second (<see cref="GlowHighUvs"/>, uv) in CUSTOM1.</summary>
    public static ulong FieldCustomFormat(ModelMesh m)
    {
        ulong format = 0;
        if (m.Colors != null) format |= (ulong)Mesh.ArrayCustomFormat.RgbaFloat << CustomShift[0];
        if (m.Morph != null)
            for (int t = 0; t < m.Morph.Deltas.Length; t++) format |= (ulong)Mesh.ArrayCustomFormat.RgbFloat << CustomShift[t + 1];
        else if (GlowHighUvs(m) != null) format |= (ulong)Mesh.ArrayCustomFormat.RgFloat << CustomShift[1];
        return format;
    }

    /// <summary>A copy of the field mesh <paramref name="src"/> (<paramref name="m"/>'s, built by <see cref="BuildMesh"/> with
    /// the instance colour and <paramref name="skin"/>) with <paramref name="col"/> as every vertex's COLOR, for a draw that is
    /// no MultiMesh instance: field_lit reads the material colour from COLOR (alpha 0: the NIF's own ambient and diffuse), and
    /// Godot reads a mesh without a COLOR array as white, which would replace them. Keeps the material, bounds, face source
    /// and material type tags. The arrays are made again from the model (<see cref="MeshArrays"/>): reading src's surface
    /// back would wait on the render thread.</summary>
    public static ArrayMesh WithFieldColor(ArrayMesh src, ModelMesh m, Color col, bool skin)
    {
        var arrays = MeshArrays(m, out ulong format, skin, instanceColor: true, fieldColor: col);
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, (Mesh.ArrayFormat)format);
        mesh.SurfaceSetMaterial(0, src.SurfaceGetMaterial(0));
        mesh.CustomAabb = src.CustomAabb;   // a billboard's or morph's swept bounds (BuildMesh)
        SetFaceSource(mesh, m);             // its vertices and indices are src's
        TagMaterialType(mesh, m);           // MaterialTypeMeta and NoOutlineMeta
        return mesh;
    }

    /// <summary>The uv set a field mesh's glow map reads when that is the third or fourth (TEXCOORD2, TEXCOORD3: the lapenta
    /// lamps' glow maps), which the field mesh carries in CUSTOM1 for field_glow (glow_uv_custom): the map reads the
    /// texture index of its NiTexturingProperty map as its input uv set
    /// (NiStandardMaterialDescriptor::SetTextureMapUVsDescriptor, NiStandardMaterialDescriptor.cpp:1003-1026). Null for a
    /// glow map on the first two sets, or a mesh whose CUSTOM1 holds a morph target (none in the data has both).</summary>
    internal static float[] GlowHighUvs(ModelMesh m) =>
        m.Morph == null && m.Maps.TryGetValue("glow", out var map) ? map.UvSet switch { 2 => m.Uvs2, 3 => m.Uvs3, _ => null } : null;

    /// <summary>A morph target's weight range: its key values, each Bezier segment's extremes between them, or its fixed
    /// weight.</summary>
    internal static (float lo, float hi) MorphRange(MorphAnim a, int t)
    {
        if (a.Weights[t] is not { } k) return (a.Static[t], a.Static[t]);
        float lo = k.Values.Min(), hi = k.Values.Max();
        if (k.KeyType == 2 && k.InTans != null && k.OutTans != null)
            for (int j = 0; j + 1 < k.Values.Length; j++)
            {
                var (sl, sh) = BezierSegmentRange(k.Values[j], k.Values[j + 1], k.OutTans[j], k.InTans[j + 1]);
                lo = Mathf.Min(lo, sl); hi = Mathf.Max(hi, sh);
            }
        return (lo, hi);
    }

    /// <summary>The range of one Bezier key segment as field_uv's key_segment draws it (NiInterpScalar::Bezier,
    /// NiInterpScalar.cpp:26-36): f(u) = p + (dp + (A + B u) u) u on 0..1, from its ends and the roots of f'(u) =
    /// dp + 2 A u + 3 B u^2 inside the segment.</summary>
    static (float lo, float hi) BezierSegmentRange(float p, float q, float dp, float dq)
    {
        float A = 3f * (q - p) - (dq + 2f * dp), B = dp + dq - 2f * (q - p);
        float lo = Mathf.Min(p, q), hi = Mathf.Max(p, q);
        void At(float u)
        {
            if (!(u > 0f && u < 1f)) return;
            float f = p + (dp + (A + B * u) * u) * u;
            lo = Mathf.Min(lo, f); hi = Mathf.Max(hi, f);
        }
        if (Mathf.Abs(B) < 1e-9f) { if (Mathf.Abs(A) > 1e-9f) At(-dp / (2f * A)); }
        else
        {
            float disc = A * A - 3f * B * dp;
            if (disc >= 0f) { float sq = Mathf.Sqrt(disc); At((-A + sq) / (3f * B)); At((-A - sq) / (3f * B)); }
        }
        return (lo, hi);
    }

    /// <summary>A morphing mesh's bounds in its own space: each vertex moved by every target over its weight range.</summary>
    static Aabb MorphAabb(ModelMesh m) => MorphAabb(m.Positions, m.Morph);

    /// <summary>The same for target 0 at <paramref name="positions"/> and the morph <paramref name="a"/>.</summary>
    internal static Aabb MorphAabb(float[] positions, MorphAnim a)
    {
        var w = MorphRanges(a);
        var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var hi = -lo;
        for (int i = 0; i + 2 < positions.Length; i += 3)
        {
            var (vl, vh) = MorphBox(positions, a, w, i);
            if (!float.IsFinite(vl.X + vl.Y + vl.Z + vh.X + vh.Y + vh.Z)) continue;   // a NaN target vertex draws nothing
            lo = lo.Min(vl);
            hi = hi.Max(vh);
        }
        return lo.X > hi.X ? new Aabb() : new Aabb(lo, hi - lo);
    }

    static (float lo, float hi)[] MorphRanges(MorphAnim a)
    {
        var w = new (float lo, float hi)[a.Deltas.Length];
        for (int t = 0; t < w.Length; t++) w[t] = MorphRange(a, t);
        return w;
    }

    /// <summary>The box one vertex (at Positions[i]) moves in: its rest position plus every target's offset over that
    /// target's weight range w.</summary>
    static (Vector3 lo, Vector3 hi) MorphBox(ModelMesh m, (float lo, float hi)[] w, int i) => MorphBox(m.Positions, m.Morph, w, i);

    static (Vector3 lo, Vector3 hi) MorphBox(float[] positions, MorphAnim a, (float lo, float hi)[] w, int i)
    {
        Vector3 vl = new(positions[i], positions[i + 1], positions[i + 2]), vh = vl;
        for (int t = 0; t < w.Length; t++)
        {
            var d = new Vector3(a.Deltas[t][i], a.Deltas[t][i + 1], a.Deltas[t][i + 2]);
            Vector3 p = d * w[t].lo, q = d * w[t].hi;
            vl += p.Min(q);
            vh += p.Max(q);
        }
        return (vl, vh);
    }

    /// <summary>A keyed morph (ModelMesh.Morph) for field_morph: the controller time, the fixed weights and each target's keys.</summary>
    static void SetMorph(ShaderMaterial sm, ModelMesh m)
    {
        if (m.Morph is not { } a) return;
        var keys = Vector3I.Zero;
        var kv = new Vector4[96];
        var fixedW = Vector3.Zero;
        for (int t = 0; t < a.Deltas.Length; t++)
        {
            fixedW[t] = a.Static[t];
            if (a.Weights[t] is not { } k) continue;
            keys[t] = k.Times.Length * 4 + k.KeyType;
            for (int j = 0; j < k.Times.Length; j++)
                kv[32 * t + j] = new Vector4(k.Times[j], k.Values[j], k.InTans?[j] ?? 0f, k.OutTans?[j] ?? 0f);
        }
        sm.SetShaderParameter(ShaderParam.MorphCount, a.Deltas.Length);
        sm.SetShaderParameter(ShaderParam.MorphTime, new Vector4(a.Start, a.Stop, a.Frequency, a.Phase));
        sm.SetShaderParameter(ShaderParam.MorphClamp, a.Clamp);
        sm.SetShaderParameter(ShaderParam.MorphStatic, fixedW);
        sm.SetShaderParameter(ShaderParam.MorphKeys, keys);
        sm.SetShaderParameter(ShaderParam.MorphKey, kv);
    }

    /// <summary>A billboard mesh's bounds in its own space: the sphere it sweeps as it turns about its billboard node's
    /// origin (field_billboard), so a turned billboard is not culled by its rest bounds.</summary>
    internal static Aabb BillboardAabb(ModelMesh m)
    {
        var x = ToGodot(m.InBillboard);
        float r = 0;
        if (m.Morph != null)
        {
            // a morphed billboard turns its morphed vertices (field_lit morphs, then turns): the radius takes every corner
            // of each vertex's morph box, which holds the vertex at any target weights
            var w = MorphRanges(m.Morph);
            for (int i = 0; i + 2 < m.Positions.Length; i += 3)
            {
                var (vl, vh) = MorphBox(m, w, i);
                if (!float.IsFinite(vl.X + vl.Y + vl.Z + vh.X + vh.Y + vh.Z)) continue;
                for (int k = 0; k < 8; k++)
                    r = Mathf.Max(r, (x * new Vector3((k & 1) != 0 ? vh.X : vl.X, (k & 2) != 0 ? vh.Y : vl.Y, (k & 4) != 0 ? vh.Z : vl.Z)).Length());
            }
        }
        else
            for (int i = 0; i + 2 < m.Positions.Length; i += 3)
                r = Mathf.Max(r, (x * new Vector3(m.Positions[i], m.Positions[i + 1], m.Positions[i + 2])).Length());
        var inv = x.AffineInverse();
        var c = inv.Origin;
        float e = r * inv.Basis.Scale.X;
        return new Aabb(c - new Vector3(e, e, e), new Vector3(2 * e, 2 * e, 2 * e));
    }

    /// <summary>The glow material of each worn item mesh (<see cref="AddGlowTwin"/>, a child twin), one for every wearer and
    /// put-on: read only, a writer puts its own copy on the twin (Net.ChaosLayers, NodeFade). It goes with the mesh, as
    /// <see cref="casterMaterials"/>.</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Mesh, ShaderMaterial> wornGlowMaterials = new();

    /// <summary>
    /// A mesh with a glow map also joins the glow pass: a twin on the glow layer sharing its mesh, parent and skin; null when
    /// the glow pass leaves the mesh out. With <paramref name="child"/> the twin is a child of the mesh at identity, so it moves,
    /// hides and frees with it (a worn item's mesh, which the wearer's look moves, hides and swaps one by one; as
    /// Net.ChaosGlowSource's twin). <see cref="GlowTwinOf"/> finds either.
    /// </summary>
    public MeshInstance3D AddGlowTwin(MeshInstance3D mi, ModelMesh m, Skin skin, float frozenAt = -1f, bool child = false)
    {
        if (!GlowPass.Wanted) return null;
        Material gm;
        Material Made()
        {
            bool uv2 = mi.Mesh is ArrayMesh am && (am.SurfaceGetFormat(0) & Mesh.ArrayFormat.FormatTexUV2) != 0;
            bool field = !(mi.Mesh?.SurfaceGetMaterial(0) is ShaderMaterial cm && IsCharacterShader(cm.Shader));
            return GlowMaterial(m, uv2, frozenAt, field);
        }
        if (frozenAt >= 0f) gm = Made();
        else if (child && mi.Mesh is { } drawn && HasGlowTwin(m))
        {
            if (!wornGlowMaterials.TryGetValue(drawn, out var worn) && Made() is ShaderMaterial made) wornGlowMaterials.Add(drawn, worn = made);
            gm = worn;
        }
        else if (buildGlowMats == null) gm = Made();
        else if (!buildGlowMats.TryGetValue(m, out gm)) buildGlowMats[m] = gm = Made();
        if (gm == null) return null;
        var g = new MeshInstance3D { Name = mi.Name + GlowSuffix, Mesh = mi.Mesh, Layers = GlowPass.Bit, MaterialOverride = gm,
            Transform = child ? Transform3D.Identity : mi.Transform, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        if (child) mi.AddChild(g);
        else mi.GetParent().AddChild(g);
        if (skin != null) { g.Skin = skin; g.Skeleton = child ? "../.." : ".."; }
        return g;
    }

    /// <summary>The name suffix of a mesh's glow pass twin, a sibling of the mesh (a worn item's: a child, AddGlowTwin).</summary>
    internal const string GlowSuffix = "_glow";
    /// <summary>The name suffix of a blended mesh's shadow caster twin, a child of the mesh (<see cref="Attached"/>).</summary>
    internal const string ShadowSuffix = "_shadow";

    /// <summary>The glow pass twin <see cref="AddGlowTwin"/> made for <paramref name="mi"/>, its sibling or its child; null
    /// when it has none. Only a node of the glow layer is one: a file may name a colour mesh as the twin. Its name and path wrappers are disposed here (a caller may run per layer change).</summary>
    public static MeshInstance3D GlowTwinOf(MeshInstance3D mi)
    {
        using var name = mi.Name;
        using var path = new NodePath(name + GlowSuffix);
        return Twin(mi.GetParent()) ?? Twin(mi);
        MeshInstance3D Twin(Node at) => at?.GetNodeOrNull<MeshInstance3D>(path) is { } t && t.Layers == GlowPass.Bit ? t : null;
    }

    /// <summary>Draws <paramref name="mi"/> with <paramref name="mesh"/> (a morph's drawn copy), and its twins with it: the glow
    /// pass twin (<see cref="GlowTwinOf"/>) and the shadow caster child (<see cref="Attached"/>) share the mesh.</summary>
    public static void SetDrawnMesh(MeshInstance3D mi, Mesh mesh)
    {
        mi.Mesh = mesh;
        if (GlowTwinOf(mi) is { } glow) glow.Mesh = mesh;
        using var name = mi.Name;
        using var path = new NodePath(name + ShadowSuffix);
        if (mi.GetNodeOrNull<MeshInstance3D>(path) is { } caster) caster.Mesh = mesh;
    }

    static string glowCode;
    static readonly Dictionary<string, Shader> glowShaders = new();
    static readonly Dictionary<Shader, string> glowDefines = new();

    /// <summary>The glow shader with the mesh's cull define (CullDefine): the glow pass culls as the colour pass does; and the
    /// BLEND form (with ZWRITE for the z write bit) for a blended mesh.</summary>
    static Shader GlowVariant(string cull, bool blend, bool zwrite, bool instance, bool night = false) =>
        GlowVariantOf((cull != null ? $"#define {cull}\n" : "") + (blend ? "#define BLEND\n" : "") + (blend && zwrite ? "#define ZWRITE\n" : "")
            + (instance ? InstanceParamsDefine : "") + (night ? "#define NIGHT_GLOW\n" : ""));

    static Shader GlowVariantOf(string defines)
    {
        if (glowShaders.TryGetValue(defines, out var sh)) return sh;
        // one shader a define set, whatever order its forms were added in (the SEQ_UV form of a fade form is the fade form of
        // the SEQ_UV form), so a form the load warmed is the one a later use reaches
        var lines = defines.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Array.Sort(lines, StringComparer.Ordinal);
        var canon = lines.Length == 0 ? "" : string.Join('\n', lines) + "\n";
        if (canon != defines && glowShaders.TryGetValue(canon, out sh)) { glowShaders[defines] = sh; return sh; }
        defines = canon;
        glowCode ??= GD.Load<Shader>("res://shaders/field_glow.gdshader").Code;
        int nl = glowCode.IndexOf('\n', glowCode.IndexOf("shader_type")) + 1;
        glowShaders[defines] = sh = new Shader { Code = defines.Length == 0 ? glowCode : glowCode.Insert(nl, defines) };
        glowDefines[sh] = defines;
        return sh;
    }

    // the maps field_uv transforms, in its map order
    static readonly string[] UvMaps = { "base", "dark", "glow", "decal0", "detail" };
    // field_uv's UV_CTL_MAX: the uv controller slots one material takes
    const int UvCtlMax = 12;
    // field_uv's continuation flag in uv_ctl_keys: the slot carries on the controller of the slot before it
    internal const int UvCtlContinuation = 32;

    /// <summary>The field_uv slots a uv controller of <paramref name="keys"/> keys takes: 4 keys a slot, each slot after
    /// the first starting on the last key of the one before.</summary>
    internal static int UvCtlSlots(int keys) => keys <= 4 ? 1 : (keys + 1) / 3;

    /// <summary>A mesh under an NiBillboardNode (ModelMesh.Billboard): its face mode and its transform below that node, for
    /// field_billboard, which turns it to the camera in the vertex shader.</summary>
    internal static void SetBillboard(ShaderMaterial sm, ModelMesh m)
    {
        if (m.Billboard < 0) return;
        var x = ToGodot(m.InBillboard);
        sm.SetShaderParameter(ShaderParam.BbMode, m.BillboardMode);
        sm.SetShaderParameter(ShaderParam.BbX, new Projection(x));
        sm.SetShaderParameter(ShaderParam.BbXInv, new Projection(x.AffineInverse()));
    }

    /// <summary>
    /// The texture transforms of the maps the field shaders draw (field_uv): each map's static NiTextureTransform, and its
    /// running uv controllers over it. A map a controller moves but that has no transform gets the controller's default
    /// one (NiTextureTransformController.cpp:146-151, TexTransform.ControllerDefault). A CLAMP controller (ModelMesh.UvHolds)
    /// holds its last key in the static transform: the field's app time is past its stop (ModelMesh.DrawnTransform).
    /// A controller of more than 4 keys (the bank, comic shelf and picture decal models: 5-7 Bezier keys) takes
    /// UvCtlSlots consecutive shader slots of up to 4 keys, each continuation starting at the key the slot before ends on
    /// (field_uv: a continuation replaces the value once its first key is past), so the whole key curve runs as
    /// NiFloatKey::GenInterp evaluates it (NiFloatKey.cpp:60-90). The shader takes UvCtlMax slots (12, the most one
    /// texturing property has in the KR data); a controller that no longer fits keeps the static value.
    /// </summary>
    static void SetUvTransforms(ShaderMaterial sm, ModelMesh m, bool atStart = false)
    {
        var tt = new Vector4[2 * UvMaps.Length];
        var method = new int[UvMaps.Length];
        int[] target = new int[UvCtlMax], keys = new int[UvCtlMax];
        Vector4[] time = new Vector4[UvCtlMax], kt = new Vector4[UvCtlMax], kv = new Vector4[UvCtlMax],
            kin = new Vector4[UvCtlMax], kout = new Vector4[UvCtlMax];
        int n = 0;
        bool any = false;
        for (int map = 0; map < UvMaps.Length; map++)
        {
            m.Maps.TryGetValue(UvMaps[map], out var tm);
            bool moved = false;
            foreach (var ua in m.UvAnims)
            {
                int slots = UvCtlSlots(ua.Times.Length);
                if (ua.Slot != UvMaps[map] || n + slots > UvCtlMax) continue;
                moved = true;
                for (int s = 0; s < slots; s++, n++)
                {
                    int first = 3 * s, count = Math.Min(4, ua.Times.Length - first);
                    target[n] = map * 8 + ua.Operation;
                    keys[n] = count * 4 + ua.KeyType + (s > 0 ? UvCtlContinuation : 0);
                    time[n] = new Vector4(ua.Start, ua.Stop, ua.Frequency, ua.Phase);
                    for (int k = 0; k < count; k++)
                    {
                        kt[n][k] = ua.Times[first + k];
                        kv[n][k] = ua.Values[first + k];
                        if (ua.InTans != null) { kin[n][k] = ua.InTans[first + k]; kout[n][k] = ua.OutTans[first + k]; }
                    }
                }
            }
            var t = m.DrawnTransform(UvMaps[map], moved, atStart);
            if (t == null) continue;
            any = true;
            method[map] = t.Method + 1;
            tt[2 * map] = new Vector4(t.TU, t.TV, t.SU, t.SV);
            tt[2 * map + 1] = new Vector4(t.Rotate, t.CU, t.CV, 0f);
        }
        int clamp = UvClamp(m);
        if (clamp != 0) sm.SetShaderParameter(ShaderParam.UvClamp, clamp);
        int filter = UvFilter(m);
        if (filter != 0) sm.SetShaderParameter(ShaderParam.UvFilter, filter);
        if (!any) return;
        sm.SetShaderParameter(ShaderParam.UvTt, tt);
        sm.SetShaderParameter(ShaderParam.UvTtMethod, method);
        if (n == 0) return;
        sm.SetShaderParameter(ShaderParam.UvCtlCount, n);
        sm.SetShaderParameter(ShaderParam.UvCtlTarget, target);
        sm.SetShaderParameter(ShaderParam.UvCtlKeys, keys);
        sm.SetShaderParameter(ShaderParam.UvCtlTime, time);
        sm.SetShaderParameter(ShaderParam.UvCtlT, kt);
        sm.SetShaderParameter(ShaderParam.UvCtlV, kv);
        sm.SetShaderParameter(ShaderParam.UvCtlIn, kin);
        sm.SetShaderParameter(ShaderParam.UvCtlOut, kout);
    }

    static bool GlowBlendKept(ModelMesh m) => !m.AlphaBlendOn || (((m.AlphaFlags >> 1) & 15) == 6 && ((m.AlphaFlags >> 5) & 15) == 7);   // NiAlphaProperty SRCALPHA 6, INVSRCALPHA 7

    /// <summary>Whether <see cref="Build"/> gives mesh <paramref name="m"/> a glow twin (AddGlowTwin) in a field with the glow pass:
    /// a glow map or a night glow (<see cref="NightGlowTwin"/>), a blend the glow click keeps; a shimmer mesh too, whose colour
    /// draws only on the shimmer layer: the glow click walks the visible array through NiShaderSortProcessor (SetUseMS2List(0),
    /// CreateGlowClick @0x1416a92e0, postprocessingservice.cpp:2834; ms2materialswapprocessor.cpp:79-90), and only
    /// MS2RenderListProcessor leaves shimmer objects out (ms2renderlistprocessor.cpp:198, :693). The animation tracks
    /// that name the twin rest on it.</summary>
    internal static bool HasGlowTwin(ModelMesh m) => GlowPass.Wanted && (m.Textures.ContainsKey("glow") || NightGlowTwin(m)) && GlowBlendKept(m);

    /// <summary>A lamp part the day and night cycle lights (ModelMesh.NightGlow, set only where the cycle runs) with no glow
    /// map of its own: its glow twin draws field_lit's night glow on its base texture (field_glow NIGHT_GLOW), so the glass
    /// the lamp's light comes from blooms at night as a glow-mapped part does. Our own: the client has no night. Never a
    /// shimmer mesh: its colour draws only on the shimmer layer, and it joins the glow pass only through a glow map of its own
    /// (<see cref="HasGlowTwin"/>).</summary>
    static bool NightGlowTwin(ModelMesh m) => m.NightGlow != Ms2.Formats.World.NightGlowForm.None && !m.Textures.ContainsKey("glow") && !m.Shimmer;

    /// <summary>The glow pass material of a mesh with a glow map or a night glow (<see cref="NightGlowTwin"/>; shaders/field_glow), or null.
    /// Null as well for a mesh the client's glow click leaves out (FUN_1414cffc0, ms2materialswapprocessor.cpp:158-170): one
    /// that blends other than SRCALPHA / INVSRCALPHA (FUN_141567260, unit_141567000.cpp:158-168). Particle systems, the
    /// predicate's other case, are not NiMesh and never reach here. A static entity's (frozenAt >= 0) holds its uv
    /// controllers at that time, as its field material does (<see cref="Freeze"/>).
    /// A field mesh's glow map on its third or fourth uv set reads that set from CUSTOM1 (<see cref="GlowHighUvs"/>).</summary>
    /// <param name="uv2">the mesh carries its second uv set as UV2</param>
    /// <param name="field">a field mesh (vertex colours in CUSTOM0, field_lit's opacity rule) rather than a character mesh (COLOR)</param>
    /// <param name="chaos">the material under a chaos light layer, whose glow map is white (field_glow's chaos_glow): made for
    /// a mesh without a glow map of its own too</param>
    public Material GlowMaterial(ModelMesh m, bool uv2, float frozenAt = -1f, bool field = true, bool chaos = false)
    {
        Texture2D glow = m.Textures.TryGetValue("glow", out var glowName) ? Texture(glowName) : null;
        bool night = glow == null && !chaos && NightGlowTwin(m);
        if (glow == null && !chaos && !night) return null;
        if (!GlowBlendKept(m)) return null;
        // the twin of a mesh a sequence's alpha can drive takes the instance form, where its seq_alpha track lands (InstanceForm)
        // and so does the twin of one whose base or glow map a sequence's flip evaluator can set (HasSeqFlip)
        bool seqDriven = (m.HasAlphaController || HasSeqFlip(m)) && !chaos;
        var sm = new ShaderMaterial { Shader = GlowVariant(CullDefine(m), m.AlphaBlendOn, m.ZWrite, seqDriven, night) };
        if (night) sm.SetShaderParameter(ShaderParam.NightGlow, NightGlowParam(m));
        if (seqDriven) InstanceMaterialMade(sm.Shader, false);
        bool OnUv2(string key) => uv2 && m.Maps.TryGetValue(key, out var map) && map.UvSet == 1;
        var tex = m.Textures.TryGetValue("base", out var baseName) ? Texture(baseName) : null;
        sm.SetShaderParameter(ShaderParam.HasTex, tex != null);
        if (tex != null) sm.SetShaderParameter(ShaderParam.BaseTex, tex);
        sm.SetShaderParameter(ShaderParam.BaseUv2, OnUv2("base"));
        if (glow != null) sm.SetShaderParameter(ShaderParam.GlowTex, glow);
        if (chaos) sm.SetShaderParameter(ShaderParam.ChaosGlow, true);
        else SetSeqFlips(sm, m);
        sm.SetShaderParameter(ShaderParam.GlowUv2, OnUv2("glow"));
        if (field && GlowHighUvs(m) != null) sm.SetShaderParameter(ShaderParam.GlowUvCustom, true);
        // with a detail map the glow is Detail.a * Glow.a (MS2GlowMaterial::HandleGlowColor @0x1427761b0)
        var detail = m.Textures.TryGetValue("detail", out var detailName) ? Texture(detailName) : null;
        sm.SetShaderParameter(ShaderParam.HasDetail, detail != null);
        if (detail != null) sm.SetShaderParameter(ShaderParam.DetailTex, detail);
        sm.SetShaderParameter(ShaderParam.DetailUv2, OnUv2("detail"));
        // the glow pass ends in the same alpha test as the colour pass (MS2GlowMaterial -> HandleMS2FinalPixelOutputs ->
        // HandleAlphaTest with the property's function and reference, ms2standardmaterial.cpp:786)
        // and tests (and blends) the colour pass's opacity: field_lit's for a field mesh (STILL-OPEN there: VertexColorsAmbDiff),
        // character_lit's (ModelMesh.VertexColors) for a character mesh
        sm.SetShaderParameter(ShaderParam.MatAlpha, m.MaterialAlpha);
        SetAlphaAnim(sm, m);
        sm.SetShaderParameter(ShaderParam.VcSource, !m.HasColors ? 0 : field ? 1 : m.VertexColors.Any ? 2 : 0);
        sm.SetShaderParameter(ShaderParam.VcOpacity, field ? m.VertexColorsAmbDiff : m.VertexColors.Opacity);
        sm.SetShaderParameter(ShaderParam.AlphaTest, m.AlphaTests);
        sm.SetShaderParameter(ShaderParam.AlphaRef, m.AlphaTestRef);
        SetAlphaClip(sm, m);
        SetUvTransforms(sm, m);
        SetBillboard(sm, m);
        SetMorph(sm, m);
        if (frozenAt >= 0 && m.AnimatesMaterial) sm.SetShaderParameter(ShaderParam.FrozenTime, frozenAt);
        return sm;
    }

    static string fieldCode;
    static readonly Dictionary<string, Shader> fieldShaders = new();
    static readonly Dictionary<Shader, string> fieldCull = new();

    /// <summary>The field shader compiled with <paramref name="forms"/> (BLEND, ADD, SHELL, FADE defines) and a cull define,
    /// in the lamp-shadow form while <see cref="LampShadowForm"/> holds.</summary>
    static Shader FieldVariant(string forms, string cull)
    {
        var key = forms + "|" + cull;
        if (!fieldShaders.TryGetValue(key, out var sh))
        {
            fieldShaders[key] = sh = NewFieldShader(forms, cull, false);
            // the casters' form and the own-lights form run no light(), so they have no lamp-shadow twin
            if (!forms.Contains("CASTER") && !forms.Contains("OWN_LIGHTS"))
            {
                var lamp = NewFieldShader(forms, cull, true);
                lampTwin[sh] = lamp;
                lampTwin[lamp] = sh;
            }
        }
        return lampShadowForm && lampTwin.TryGetValue(sh, out var twin) ? twin : sh;
    }

    static Shader NewFieldShader(string forms, string cull, bool lampShadow)
    {
        fieldCode ??= GD.Load<Shader>("res://shaders/field_lit.gdshader").Code;
        int nl = fieldCode.IndexOf('\n', fieldCode.IndexOf("shader_type")) + 1;
        var defines = forms + (cull != null ? $"#define {cull}\n" : "") + (lampShadow ? "#define LAMP_SHADOW\n" : "");
        var sh = new Shader { Code = defines.Length == 0 ? fieldCode : fieldCode.Insert(nl, defines) };
        fieldCull[sh] = cull;
        fieldForms[sh] = forms;
        if (lampShadow) lampForms.Add(sh);
        return sh;
    }

    static bool lampShadowForm;
    /// <summary>Each field form and its lamp-shadow form, both ways.</summary>
    static readonly Dictionary<Shader, Shader> lampTwin = new();
    static readonly HashSet<Shader> lampForms = new();
    /// <summary>The materials made in a field form (<see cref="TrackFieldMaterial"/>), which <see cref="LampShadowForm"/>
    /// moves between the two forms. Weak references, not instance ids: the last reference of a material can go on the
    /// finalizer or the render thread, the engine still finds its id while it is being destroyed there, and
    /// IsInstanceIdValid / InstanceFromId make a C# object for what they find, which ends the process on a half destroyed
    /// one. A material that an engine object holds keeps its C# object alive, so its weak reference holds as long.</summary>
    static readonly List<WeakReference<ShaderMaterial>> fieldMaterials = new();
    static int fieldMaterialsLive;

    /// <summary>
    /// Whether the field materials draw in the forms that hold light()'s lamp-shadow term (LAMP_SHADOW: <see cref="LampShadows"/>
    /// sets it from the first frame the lamps light to the last, at night off the path tracer, and clears it when it leaves
    /// the field). The term draws nothing without a lamp omni, yet only its being in the shader cost ~0.2 ms a frame at
    /// 1920x1080 by day (Kerning, Tria and Ellinia on a 3060, the least frames of an in-run toggle against the shader without
    /// it), so day and dungeons draw with the forms that leave it out. Both forms of each are compiled once and kept, and
    /// <see cref="StepLampShadowForm"/> moves the field materials to the set form a few a frame: setting the shared shaders'
    /// code instead recompiled them (~180 ms frames at each change), and moving all ~300 Kerning materials in one frame held
    /// it ~25 ms. The change comes as the lamps start to light or have gone out, so a material still in the other form for
    /// those frames draws the same. Materials made later take the set form from <see cref="FieldVariant"/>.
    /// </summary>
    internal static bool LampShadowForm
    {
        get => lampShadowForm;
        set
        {
            if (lampShadowForm == value) return;
            lampShadowForm = value;
            formCursor = 0;
            formDone = false;
        }
    }

    static int formCursor;
    static bool formDone = true;

    /// <summary>Moves up to <paramref name="budget"/> field materials to the form <see cref="LampShadowForm"/> sets (each
    /// frame while it changes); at the end of a pass drops the materials that are gone. Nothing once all are moved.</summary>
    internal static void StepLampShadowForm(int budget)
    {
        if (formDone) return;
        while (formCursor < fieldMaterials.Count && budget > 0)
        {
            if (FieldMaterialAlive(fieldMaterials[formCursor++], out var sm) && sm.Shader is { } sh
                && lampForms.Contains(sh) != lampShadowForm && lampTwin.TryGetValue(sh, out var twin))
            {
                sm.Shader = twin;
                budget--;
            }
        }
        if (formCursor < fieldMaterials.Count) return;
        fieldMaterials.RemoveAll(static w => !FieldMaterialAlive(w, out _));
        fieldMaterialsLive = fieldMaterials.Count;
        formDone = true;
    }

    /// <summary>Keeps <paramref name="sm"/> for <see cref="LampShadowForm"/> when it draws in a field form with a lamp-shadow
    /// twin (each field material as it is made, and the copies of one: <see cref="MaterialCopy.Of"/>). The dead ones are
    /// dropped at the end of each change, and here when the list has doubled since.</summary>
    internal static void TrackFieldMaterial(ShaderMaterial sm)
    {
        if (sm.Shader == null || !lampTwin.ContainsKey(sm.Shader)) return;
        fieldMaterials.Add(new WeakReference<ShaderMaterial>(sm));
        // not while a change is under way (StepLampShadowForm's place in the list)
        if (fieldMaterials.Count < 2 * fieldMaterialsLive + 1024 || !formDone) return;
        fieldMaterials.RemoveAll(static w => !FieldMaterialAlive(w, out _));
        fieldMaterialsLive = fieldMaterials.Count;
    }

    /// <summary>The material of a <see cref="fieldMaterials"/> entry; false once it is collected or disposed.</summary>
    static bool FieldMaterialAlive(WeakReference<ShaderMaterial> entry, out ShaderMaterial sm) =>
        entry.TryGetTarget(out sm) && GodotObject.IsInstanceValid(sm);

    static readonly Dictionary<Shader, string> fieldForms = new();

    /// <summary>
    /// Whether a mesh material draws the height fog: NiStandardMaterial::GenerateDescriptor sets HEIGHTFOG only when the mesh's
    /// own alpha property does not have dest blend ONE (NiStandardMaterial.cpp:687-697), which is field_lit's ADD form and
    /// character_lit's height_fog off. True for any other material.
    /// </summary>
    internal static bool HeightFogged(Material m)
    {
        if (m is not ShaderMaterial sm) return true;
        if (sm.Shader != null && fieldForms.TryGetValue(sm.Shader, out var forms)) return !forms.Contains("#define ADD\n");
        using var v = sm.GetShaderParameter(ShaderParam.HeightFog);
        return v.VariantType != Variant.Type.Bool || v.AsBool();
    }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Material, ShaderMaterial> fieldCasters = new();

    /// <summary>
    /// The material a shadow-only copy of a field mesh draws with (FieldBuilder's shadow caster cells): the mesh's own field
    /// material, parameters and all, in the CASTER form of its shader, which declares no instance uniform. That form has
    /// ms2_light_off and ms2_receive as constants at their defaults, and the shadow cells never set either (MaskLights and
    /// ReceiveParam set the drawn cells only), so the shadow is the same (ms2_receive also scales the glass alpha); without
    /// them the copy holds no block of Godot's instance uniform buffer (one per instance whose materials declare any,
    /// InstanceUniformCensus.BufferBlocks in all). One per drawn material, shared by all its cells. Null when the mesh's
    /// material is not a field form with no next pass.
    /// </summary>
    public static ShaderMaterial FieldCaster(Mesh mesh)
    {
        if (mesh.GetSurfaceCount() != 1 || mesh.SurfaceGetMaterial(0) is not ShaderMaterial sm || sm.NextPass != null
            || sm.Shader == null || !fieldForms.TryGetValue(sm.Shader, out var forms)) return null;
        if (!fieldCasters.TryGetValue(sm, out var caster))
        {
            caster = MaterialCopy.Of(sm);
            caster.Shader = FieldVariant(forms + "#define CASTER\n", fieldCull[sm.Shader]);
            fieldCasters.Add(sm, caster);
        }
        return caster;
    }

    const string OwnLightsDefine = "#define OWN_LIGHTS\n";

    /// <summary>The own-lights forms the preset furnishings draw in (none of their meshes draws only its back faces or is a
    /// fluid; tests/PreviewFurnitureLightCheck walks them all), the ones <see cref="WarmInstanceForms"/> compiles ahead.</summary>
    static readonly (string Forms, string Cull)[] OwnLightsForms =
    {
        ("", null), ("", "CULL_NONE"), ("#define BLEND\n", null), ("#define BLEND\n", "CULL_NONE"),
        ("#define BLEND\n#define ADD\n", null), ("#define BLEND\n#define ADD\n", "CULL_NONE"),
    };

    /// <summary>The code of the own-lights forms, for the shader check.</summary>
    internal static IEnumerable<(string Name, string Code)> OwnLightsShaderForms()
    {
        foreach (var (forms, cull) in OwnLightsForms)
            yield return ($"field own lights {forms.Replace("#define ", "").Replace('\n', ' ')}{cull}", FieldVariant(forms + OwnLightsDefine, cull).Code);
    }

    /// <summary>Whether <paramref name="m"/> draws in a field form with a colour of its own (not the shimmer offset, a shadow
    /// caster or one in the own-lights form already).</summary>
    static bool TakesOwnLights(Material m, out string forms)
    {
        forms = null;
        return m is ShaderMaterial { Shader: { } sh } && fieldForms.TryGetValue(sh, out forms)
            && !forms.Contains("SHIMMER") && !forms.Contains("CASTER") && !forms.Contains("OWN_LIGHTS");
    }

    /// <summary>
    /// The field meshes of a model shown in a window (a preset furnishing, World.FieldCubes.PresetGuideModel) lit by the
    /// window's own pair of lights, as <see cref="Ui.PortraitView.OwnLights"/> does for the character meshes: each draw gets
    /// copies of its field materials in the OWN_LIGHTS form of their shader. The other field forms leave the sun's share to the
    /// field's DirectionalLight3D, which a window's own world has none of, and take the field's ambient, lights, fog and
    /// occlusion. The mesh and its material are shared with the placed cubes, so the copies go on the node.
    /// </summary>
    internal static void UseOwnLights(GeometryInstance3D g, Vector3 sunDir, float dimmer)
    {
        if (g.MaterialOverride is { } o)
        {
            if (TakesOwnLights(o, out _)) g.MaterialOverride = OwnLightsMaterial((ShaderMaterial)o, sunDir, dimmer);
            return;
        }
        if (g is MultiMeshInstance3D { Multimesh.Mesh: { } mesh } && mesh.GetSurfaceCount() == 1 && TakesOwnLights(mesh.SurfaceGetMaterial(0), out _))
            g.MaterialOverride = OwnLightsMaterial((ShaderMaterial)mesh.SurfaceGetMaterial(0), sunDir, dimmer);
        else if (g is MeshInstance3D { Mesh: { } own } mi)
            for (int i = 0; i < own.GetSurfaceCount(); i++)
                if ((mi.GetSurfaceOverrideMaterial(i) ?? own.SurfaceGetMaterial(i)) is ShaderMaterial sm && TakesOwnLights(sm, out _))
                    mi.SetSurfaceOverrideMaterial(i, OwnLightsMaterial(sm, sunDir, dimmer));
    }

    static ShaderMaterial OwnLightsMaterial(ShaderMaterial sm, Vector3 sunDir, float dimmer)
    {
        var c = MaterialCopy.Of(sm);
        // a fluid's depth pass (SHELL) draws no colour: its form stays, its next pass is the one that is lit
        if (TakesOwnLights(sm, out var forms) && !forms.Contains("SHELL"))
        {
            c.Shader = FieldVariant(forms + OwnLightsDefine, fieldCull[sm.Shader]);
            InstanceMaterialMade(c.Shader, true);
            c.SetShaderParameter(ShaderParam.OwnSunDir, sunDir);
            c.SetShaderParameter(ShaderParam.OwnDimmer, dimmer);
        }
        if (sm.NextPass is ShaderMaterial next && TakesOwnLights(next, out _)) c.NextPass = OwnLightsMaterial(next, sunDir, dimmer);
        return c;
    }

    /// <summary>The cull define for a mesh's NiStencilProperty draw mode (ModelMesh.DrawMode), as NiDX9RenderState maps it
    /// (NiDX9RenderState::ApplyStencil, NiDX9RenderState.cpp:592, mapping :380-389, left-handed off): DRAW_BOTH (3) none, DRAW_CW (2) the front faces, DRAW_CCW and
    /// DRAW_CCW_OR_BOTH the back faces (field_lit's default). The same mapping as the effect meshes (EffectInstance.RenderModes).</summary>
    internal static string CullDefine(ModelMesh m) => m.Cull switch { FaceCull.None => "CULL_NONE", FaceCull.Front => "CULL_FRONT", _ => null };

    /// <summary>A lamp part's night glow (field_lit night_glow, World.NightGlow): it shows only while the day and night cycle
    /// raises ms2_night_glow, so it costs nothing at zero.</summary>
    static Vector4 NightGlowParam(ModelMesh m)
    {
        var (k, lo, hi) = Ms2.Formats.World.NightGlow.Param(m.NightGlow, m.NightGlowTop);
        return new Vector4(k, lo, hi, 0f);
    }

    // the character light (MeshDye.TakesCharacterLight) and the dye step (MeshDye.DyeMap, under those materials alone) are forms
    // of their own: a few placed models have one, the rest pay nothing for it
    static string CharacterDefines(ModelMesh m) => !m.TakesCharacterLight() ? "" : m.DyeMap() != null ? "#define CHARACTER\n#define DYE\n" : "#define CHARACTER\n";

    /// <summary>The code of the forms a placed character material takes, dyed or not, for the shader check (the lamp shadow and culling lines meet no dye line).</summary>
    internal static IEnumerable<(string Name, string Code)> CharacterFieldForms()
    {
        foreach (var forms in new[] { "", "#define BLEND\n", "#define BLEND\n#define ADD\n", "#define BLEND\n#define FADE\n", "#define BLEND\n#define ADD\n#define FADE\n" })
            foreach (var kind in new[] { "#define CHARACTER\n", "#define CHARACTER\n#define DYE\n" })
                foreach (var use in new[] { "", "#define CASTER\n", OwnLightsDefine })
                    yield return ($"field {(forms + kind + use).Replace("#define ", "").Replace('\n', ' ')}", FieldVariant(forms + kind + use, null).Code);
    }

    /// <summary>The field shader for a NiAlphaProperty: opaque, blended, or additive (destination factor ONE), with the mesh's culling.
    /// An unblended alpha property with dest ONE draws opaque here, height fog included, where the client's bAdditive reads
    /// the dest alone (NiStandardMaterial.cpp:692); no Map or Item mesh has one, so no variant.</summary>
    static Shader FieldShader(ModelMesh m)
    {
        var cull = CullDefine(m);
        // a shimmer mesh draws the heat shimmer's offset instead of its colour (field_lit SHIMMER, ms2_shimmer.gdshaderinc)
        if (m.Shimmer) return FieldVariant("#define SHIMMER\n", cull);
        var kind = CharacterDefines(m);
        if (!m.AlphaBlendOn) return FieldVariant(kind, cull);
        return FieldVariant((((m.AlphaFlags >> 5) & 15) == 0 ? "#define BLEND\n#define ADD\n" : "#define BLEND\n") + kind, cull);
    }

    /// <summary>
    /// The time a field's static entities are added at: the scene time (<see cref="FrameRateClock.ShaderTime"/>), as the
    /// client's update-once list updates them at the game clock's time of the add (SceneGraphService::UpdateDynamicEntities
    /// with performUpdateOnce, SceneGraphService.cpp:241-262, MS2SceneGraphService @0x1414f12f0). <see cref="Freeze"/> holds
    /// their material controllers there.
    /// </summary>
    public static float FreezeTimeNow() => FrameRateClock.ShaderTime;

    /// <summary>
    /// A static entity's field mesh: every field material on it (and its next passes) holds its controllers at
    /// <paramref name="t"/> (field_lit frozen_time). The mesh's materials must be its own, not shared with a dynamic entity.
    /// </summary>
    public static void Freeze(Mesh mesh, float t)
    {
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
            for (var m = mesh.SurfaceGetMaterial(s) as ShaderMaterial; m != null; m = m.NextPass as ShaderMaterial)
                m.SetShaderParameter(ShaderParam.FrozenTime, t);
    }

    /// <summary>
    /// The controllers of a trigger mesh's own material stopped at time 0, or running on the scene time again
    /// (world/TriggerMeshAnimation): NiTimeController::StopAnimations after SetPhase(0) and one update (nifanimationcontroller.cpp:175-190),
    /// so a clamped controller stands at its first value. The material (and its next passes) must be the stopped mesh's own.
    /// </summary>
    public static void SetStopped(ShaderMaterial sm, ModelMesh m, bool stopped)
    {
        for (; sm != null; sm = sm.NextPass as ShaderMaterial)
        {
            sm.SetShaderParameter(ShaderParam.FrozenTime, stopped ? 0f : -1f);
            if (m.AlphaHeld) sm.SetShaderParameter(ShaderParam.MatAlpha, stopped ? m.AlphaAtStart : m.MaterialAlpha);
            if (m.UvHolds.Count > 0) SetUvTransforms(sm, m, stopped);
        }
    }

    /// <summary>A copy of <paramref name="src"/> and its next passes with <see cref="SetStopped"/> on it.</summary>
    public static ShaderMaterial StoppedCopy(ShaderMaterial src, ModelMesh m)
    {
        var copy = MaterialCopy.Of(src);
        for (var c = copy; c.NextPass is ShaderMaterial next; c = (ShaderMaterial)c.NextPass) c.NextPass = MaterialCopy.Of(next);
        SetStopped(copy, m, true);
        return copy;
    }

    /// <summary>
    /// A blended fluid cube mesh as the client's alpha shell. FUN_1413fa4c0 turns on the z-buffer write of a fluid cube and
    /// marks it into shell group 1 (AlphaShellComposite::MarkScene); Ms2RenderListProcessor hands those meshes to the
    /// group's AlphaShellComposite, whose vfunc_0 draws every shell first with the blend set to ZERO / ONE (depth only,
    /// z test LESSEQUAL) and then again with its own blend. Only the nearest fluid surface of each pixel gets colour.
    /// Here the first pass is the SHELL form of the field shader and the mesh's own blended material is its next pass.
    /// Every fluid is kind A: MeshInstancing::Init stamps DAT_143ae51d0 when FUN_1413fa390 (IsHighPrioAlphaObject or CubeType
    /// "Fluid") holds, and AlphaShellComposite::Update then adds FUN_141b71c50 (far distance x 10000) to the composite's key.
    /// CompareAlpha draws the largest key first, so the whole fluid composite draws before every unbiased transparent
    /// object. Godot sorts on render priority before depth, so the shell pass gets priority -2 and the colour pass -1:
    /// every fluid depth pass, then every fluid colour, then every other transparent (priority 0). Not modelled: the
    /// planar depth (Godot sorts by radial distance) and a kind-A own composite that the client sorts among the fluid.
    /// </summary>
    public static void MakeFluidShell(ArrayMesh mesh)
    {
        if (ShellMaterial(mesh) is not { } shell) return;
        var colour = (ShaderMaterial)mesh.SurfaceGetMaterial(0);
        shell.RenderPriority = -2;
        colour.RenderPriority = -1;
        shell.NextPass = colour;
        mesh.SurfaceSetMaterial(0, shell);
    }

    /// <summary>The alpha test as the D3D11 renderer runs it: the reference is the property's threshold / 255, zero included
    /// (SCM_DEF_ALPHA_TEST_REF, D3D11ShaderConstantMap.cpp:3690-3700), and the test function picks which side of it is clipped
    /// (SCM_DEF_ALPHA_TEST_FUNC, :3630-3687). The taxi booth's glass tests GREATER 0 (flags 0x12ED), so every pixel with any
    /// opacity stays; the old 0.5 fallback for a zero threshold cut its faces away to the centre of the sphere-map glare.</summary>
    static void SetAlphaClip(ShaderMaterial sm, ModelMesh m)
    {
        var (above, below, equal) = m.AlphaTestClip;
        sm.SetShaderParameter(ShaderParam.AlphaClip, new Vector3(above ? 1 : 0, below ? 1 : 0, equal ? 1 : 0));
    }

    /// <summary>
    /// The faded form of a field mesh's colour material (TransparencyMaterial::FUN_141860140): blending on with the mesh's
    /// own NiAlphaProperty blend (an additive one stays additive; a mesh without one gets a default property, source alpha /
    /// inverse source alpha) and the depth write on. The caller sets its alpha with <see cref="SetFade"/>.
    /// </summary>
    public static ShaderMaterial FadeMaterial(ShaderMaterial colour, ModelMesh m)
    {
        var fade = MaterialCopy.Of(colour);
        var (add, cull) = FadeForm(m);
        fade.Shader = FieldVariant((add ? "#define BLEND\n#define ADD\n#define FADE\n" : "#define BLEND\n#define FADE\n") + CharacterDefines(m), cull);
        fade.SetShaderParameter(ShaderParam.AlphaTest, m.AlphaTests);
        // the mesh's own NiVertexColorProperty is swapped for one with source mode 3 (TransparencyMaterial::FUN_141860140,
        // TransparencyStandardMaterial::vfunc_2); an inherited one is left as it is
        fade.SetShaderParameter(ShaderParam.FadeVcSwap, m.VertexColorFlags >= 0);
        return fade;
    }

    /// <summary>What a mesh's fade passes (<see cref="FadeMaterial"/>, <see cref="FadeShell"/>) take their shaders from: the
    /// additive blend (destination factor ONE) or not, and the mesh's culling.</summary>
    internal static (bool Add, string Cull) FadeForm(ModelMesh m) => (m.AlphaBlendOn && ((m.AlphaFlags >> 5) & 15) == 0, CullDefine(m));

    /// <summary>
    /// The first pass of a faded mesh: BGTransparencyMgr::Apply marks the faded entity's scene into an alpha shell group of
    /// its own (AlphaShellComposite::MarkScene(pRoot, false), bgtransparencymgr.cpp:509: each call takes the next mark,
    /// alphacomponent.cpp:277-297), so as a fluid shell (<see cref="MakeFluidShell"/>) it draws depth only first (blend
    /// ZERO / ONE, z write, LESSEQUAL) and then again with <paramref name="fade"/>'s own blend: only the nearest faded surface
    /// of each pixel gets colour. The client's capture of the 02000110 tree shows the same two passes while it fades
    /// (captures/02000110_450_1650_4350_treefade). The depth pass is the SHELL form with FADE, so it takes the
    /// faded alpha test as the colour pass does; <see cref="SetFade"/> on the colour pass with <c>shell</c> sets both.
    /// </summary>
    public static ShaderMaterial FadeShell(ShaderMaterial fade, ModelMesh m)
    {
        var shell = MaterialCopy.Of(fade);
        shell.Shader = FieldVariant("#define BLEND\n#define FADE\n#define SHELL\n", CullDefine(m));
        shell.NextPass = fade;
        fadeShells.AddOrUpdate(shell, null);
        return shell;
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Material, object> fadeShells = new();

    /// <summary>The material is a <see cref="FadeShell"/> its camera fade still holds (not let go by
    /// <see cref="ReleaseFadeShell"/>): another fade that replaced it may put it back only while it is held.</summary>
    public static bool IsFadeShell(Material m) => m != null && fadeShells.TryGetValue(m, out _);

    /// <summary>The camera fade lets go of its shell (world/FieldFade's Part.Free).</summary>
    public static void ReleaseFadeShell(Material m) { if (m != null) fadeShells.Remove(m); }

    /// <summary>The faded alpha of <see cref="SetFade(ShaderMaterial, ModelMesh, float, ref int)"/> on the colour pass and
    /// on its depth pass (<see cref="FadeShell"/>).</summary>
    public static void SetFade(ShaderMaterial fade, ShaderMaterial shell, ModelMesh m, float alpha, ref int testRef)
    {
        SetFade(fade, m, alpha, ref testRef);
        shell.SetShaderParameter(ShaderParam.FadeAlpha, m.MaterialAlpha * alpha);
        if (m.AlphaTestOn) shell.SetShaderParameter(ShaderParam.AlphaRef, testRef / 255f);
    }

    /// <summary>
    /// TransparencyStandardMaterial::vfunc_4 (0x141860bf0): the material alpha becomes the mesh's own NiMaterialProperty
    /// alpha (1 without one) times the fade, and when the NiAlphaProperty tests alpha (flag 0x200) its reference becomes
    /// (int)(fade * reference) &amp; 0xff. The reference is read back from the live NiAlphaProperty, the clone that
    /// TransparencyMaterial::FUN_141860140 attached and ReleaseMaterials drops, so it compounds on every call while the
    /// clone lives (the material alpha is taken from the saved m_spMaterial and does not). <paramref name="testRef"/> is
    /// that live reference: start it at the mesh's own reference when the fade material is made.
    /// </summary>
    public static void SetFade(ShaderMaterial fade, ModelMesh m, float alpha, ref int testRef)
    {
        fade.SetShaderParameter(ShaderParam.FadeAlpha, m.MaterialAlpha * alpha);
        if (!m.AlphaTestOn) return;
        testRef = (int)(alpha * testRef) & 0xff;
        fade.SetShaderParameter(ShaderParam.AlphaRef, testRef / 255f);
    }

    /// <summary>The depth-only SHELL form of a blended field mesh's material (colour unchanged, depth written), or null.</summary>
    public static ShaderMaterial ShellMaterial(ArrayMesh mesh)
    {
        if (mesh.GetSurfaceCount() == 0 || mesh.SurfaceGetMaterial(0) is not ShaderMaterial colour) return null;
        var shell = MaterialCopy.Of(colour);
        // the depth pass culls as its colour pass does
        shell.Shader = FieldVariant("#define BLEND\n#define SHELL\n", colour.Shader != null && fieldCull.TryGetValue(colour.Shader, out var cull) ? cull : null);
        return shell;
    }

    Material BuildMaterial(ModelMesh m, bool instanceColor)
    {
        Texture2D tex = m.Textures.TryGetValue("base", out var baseName) ? Texture(baseName) : null;
        if (instanceColor)
        {
            // field meshes: Gamebryo-style gamma-space lighting (shaders/field_lit.gdshader)
            var sm = new ShaderMaterial { Shader = FieldShader(m) };
            TrackFieldMaterial(sm);
            sm.SetShaderParameter(ShaderParam.HasTex, tex != null);
            if (tex != null) sm.SetShaderParameter(ShaderParam.BaseTex, tex);
            if (m.DyeMap() is { } dye)
            {
                sm.SetShaderParameter(ShaderParam.CtrlTex, Texture(dye));
                SetDyeColors(sm, m);
            }
            var dark = m.Textures.TryGetValue("dark", out var darkName) ? Texture(darkName) : null;
            sm.SetShaderParameter(ShaderParam.HasDark, dark != null);
            if (dark != null) sm.SetShaderParameter(ShaderParam.DarkTex, dark);
            sm.SetShaderParameter(ShaderParam.DarkUv2, m.HasUvs1);
            var decal = m.Textures.TryGetValue("decal0", out var decalName) ? Texture(decalName) : null;
            sm.SetShaderParameter(ShaderParam.HasDecal, decal != null);
            if (decal != null) sm.SetShaderParameter(ShaderParam.DecalTex, decal);
            // the detail map (field_lit has_detail), whose alpha is the opacity's under an MS2StandardMaterial
            // (ModelData.IsStandardMaterial, as an effect mesh's EffectMesh.DetailOpacity)
            var detail = m.Textures.TryGetValue("detail", out var detailName) ? Texture(detailName) : null;
            sm.SetShaderParameter(ShaderParam.HasDetail, detail != null);
            if (detail != null)
            {
                sm.SetShaderParameter(ShaderParam.DetailTex, detail);
                sm.SetShaderParameter(ShaderParam.DetailOpacity, ModelData.IsStandardMaterial(m.ActiveMaterial));
                sm.SetShaderParameter(ShaderParam.DetailUv2, m.HasUvs1 && m.Maps.TryGetValue("detail", out var dm) && dm.UvSet == 1);
            }
            sm.SetShaderParameter(ShaderParam.HasVcolor, m.HasColors);
            sm.SetShaderParameter(ShaderParam.VcolorAmbDiff, m.VertexColorsAmbDiff);
            sm.SetShaderParameter(ShaderParam.MatAlpha, m.MaterialAlpha);
            SetAlphaAnim(sm, m);
            // only the property's test flag tests (NiStandardMaterialDescriptor.cpp:665-672); without it the mesh is drawn whole
            sm.SetShaderParameter(ShaderParam.AlphaTest, m.AlphaTests);
            sm.SetShaderParameter(ShaderParam.AlphaRef, m.AlphaTestRef);
            SetAlphaClip(sm, m);
            if (m.Emissive != null) sm.SetShaderParameter(ShaderParam.Emissive, new Vector3(m.Emissive[0], m.Emissive[1], m.Emissive[2]));
            if (DayNight && m.NightGlow != Ms2.Formats.World.NightGlowForm.None) sm.SetShaderParameter(ShaderParam.NightGlow, NightGlowParam(m));
            if (m.Ambient != null) sm.SetShaderParameter(ShaderParam.MatAmbient, new Vector3(m.Ambient[0], m.Ambient[1], m.Ambient[2]));
            if (m.Diffuse != null) sm.SetShaderParameter(ShaderParam.MatDiffuse, new Vector3(m.Diffuse[0], m.Diffuse[1], m.Diffuse[2]));
            var glow = m.Textures.TryGetValue("glow", out var glowName) ? Texture(glowName) : null;
            sm.SetShaderParameter(ShaderParam.HasGlow, glow != null);
            if (glow != null) sm.SetShaderParameter(ShaderParam.GlowTex, glow);
            // a sphere-mapped environment map adds env * gloss to the specular (HandleMS2PostLightTextureApplication,
            // ms2standardmaterial.cpp); MS2GlassMaterial also adds the specular's average to the opacity
            var env = m.EnvMap != null ? Texture(m.EnvMap) : null;
            sm.SetShaderParameter(ShaderParam.HasEnv, env != null);
            if (env != null)
            {
                sm.SetShaderParameter(ShaderParam.EnvTex, env);
                sm.SetShaderParameter(ShaderParam.EnvU, new Vector3(m.EnvU[0], m.EnvU[1], m.EnvU[2]));
                sm.SetShaderParameter(ShaderParam.EnvV, new Vector3(m.EnvV[0], m.EnvV[1], m.EnvV[2]));
                var gloss = m.Textures.TryGetValue("gloss", out var gn) ? Texture(gn) : null;
                sm.SetShaderParameter(ShaderParam.HasGloss, gloss != null);
                if (gloss != null) sm.SetShaderParameter(ShaderParam.GlossTex, gloss);
            }
            // a character material is lit as an npc's (field_lit's CHARACTER form)
            if (m.TakesCharacterLight()) SetCharacterLight(sm, m);
            // the material the mesh draws with (ModelMesh.ActiveMaterial): a mesh swapped to MS2AlphaBoostMaterial is no
            // glass, and its final node boosts and saturates (field_lit alpha_boost)
            sm.SetShaderParameter(ShaderParam.Glass, m.ActiveMaterial == "MS2GlassMaterial");
            sm.SetShaderParameter(ShaderParam.AlphaBoost, m.AlphaBoost);
            sm.SetShaderParameter(ShaderParam.NoFog, m.NoFog);
            // field_lit.gdshader per_vertex: lit per pixel even without a shadow map (ModelMesh.PixelLit)
            sm.SetShaderParameter(ShaderParam.PixelLit, m.PixelLit);
            int flipSlot = m.FlipSlot == "base" ? 0 : m.FlipSlot == "dark" ? 1 : -1;
            var flip = flipSlot >= 0 ? FlipArray(m.FlipFrames) : null;
            if (flip != null)
            {
                sm.SetShaderParameter(ShaderParam.FlipTex, flip);
                sm.SetShaderParameter(ShaderParam.FlipSlot, flipSlot);
                sm.SetShaderParameter(ShaderParam.FlipCount, m.FlipFrames.Length);
                sm.SetShaderParameter(ShaderParam.FlipPeriod, m.FlipPeriod);
            }
            SetUvTransforms(sm, m);
            SetBillboard(sm, m);
            SetMorph(sm, m);
            return sm;
        }
        return CharacterMaterial(m, tex);
    }

    /// <summary>A mesh's NiAlphaController (ModelMesh.AlphaAnim) as the ms2_alpha_anim uniforms: up to AlphaAnim.ShaderKeys keys
    /// in the arrays, more as the baked curve (<see cref="AlphaCurve"/>) over the first and last key's times.</summary>
    static void SetAlphaAnim(ShaderMaterial sm, ModelMesh m)
    {
        if (m.AlphaAnim is not { } aa || aa.Times is not { Length: > 0 } || aa.Values?.Length != aa.Times.Length) return;
        static float[] Pad(float[] v) { var r = new float[AlphaAnim.ShaderKeys]; if (v != null) System.Array.Copy(v, r, Math.Min(v.Length, r.Length)); return r; }
        sm.SetShaderParameter(ShaderParam.AlphaAnimCount, aa.Times.Length);
        sm.SetShaderParameter(ShaderParam.AlphaAnimType, aa.KeyType);
        sm.SetShaderParameter(ShaderParam.AlphaAnimTime, new Vector4(aa.Start, aa.Stop, aa.Frequency, aa.Phase));
        if (aa.Times.Length > AlphaAnim.ShaderKeys)
        {
            sm.SetShaderParameter(ShaderParam.AlphaAnimT, Pad(new[] { aa.Times[0], aa.Times[^1] }));
            sm.SetShaderParameter(ShaderParam.AlphaAnimCurve, AlphaCurve(aa));
            return;
        }
        sm.SetShaderParameter(ShaderParam.AlphaAnimT, Pad(aa.Times));
        sm.SetShaderParameter(ShaderParam.AlphaAnimV, Pad(aa.Values));
        sm.SetShaderParameter(ShaderParam.AlphaAnimIn, Pad(aa.InTans));
        sm.SetShaderParameter(ShaderParam.AlphaAnimOut, Pad(aa.OutTans));
    }

    static readonly Dictionary<string, ImageTexture> alphaCurves = new(StringComparer.Ordinal);

    /// <summary>A controller's <see cref="AlphaAnim.Curve"/> as a one-row half float texture, one per distinct curve (a model's
    /// parts and its copies share theirs). Half floats, as the shader filters it linearly, which every GPU does for a half
    /// float format but not for every full float one; an alpha in 0..1 keeps about three decimals.</summary>
    static ImageTexture AlphaCurve(AlphaAnim aa)
    {
        var curve = aa.Curve();
        var half = new Half[curve.Length];
        for (int i = 0; i < curve.Length; i++) half[i] = (Half)curve[i];
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(half.AsSpan()).ToArray();
        string key = Convert.ToBase64String(bytes);
        lock (alphaCurves)
        {
            if (alphaCurves.TryGetValue(key, out var tex)) return tex;
            using var img = Image.CreateFromData(curve.Length, 1, false, Image.Format.Rh, bytes);
            tex = ImageTexture.CreateFromImage(img);
            alphaCurves[key] = tex;
            return tex;
        }
    }

    static Shader characterShader;
    static string characterCode;
    static readonly Dictionary<string, Shader> characterShaders = new();

    /// <summary>The render modes and defines of a character mesh's shader form. Blended meshes (ModelMesh.Blend) blend as the
    /// D3D state the NiAlphaProperty factors give (NiDX9RenderState::ApplyAlpha, NiDX9RenderState.cpp:450-464): SRCALPHA /
    /// INVSRCALPHA blend_mix, a source over ONE blend_add, ONE / ONE blend_premul_alpha with ALPHA 0 (dst + src, unweighted).
    /// The z write and z test are the mesh's NiZBufferProperty (NiDX9RenderState::ApplyZBuffer, NiDX9RenderState.cpp:626-647; the render list
    /// processor only re-sorts, it does not change them), as the effect meshes' (EffectInstance.RenderModes); a tested cut-out
    /// with the write bit writes depth in the blended pass as it did when it drew opaque. Every form culls by the mesh's
    /// NiStencilProperty draw mode (ModelMesh.Cull, NiDX9RenderState::ApplyStencil, NiDX9RenderState.cpp:592, mapping :380-389).</summary>
    internal static (string Modes, string Defines) CharacterForm(ModelMesh m) => CharacterForm(m, m.Blend);

    static (string Modes, string Defines) CharacterForm(ModelMesh m, BlendForm blend)
    {
        string uv = MapUv(m) ? MapUvDefine : "";
        if (blend == BlendForm.Opaque)
            return (CullMode(m), uv);
        return (BlendModes(blend, Net.EffectInstance.RenderModes(m)), BlendDefines(blend) + uv);
    }

    /// <summary>The define of character_lit's MAP_UV form: the base and glow maps through their texture transforms, and the
    /// detail map (<see cref="MapUv"/>).</summary>
    internal const string MapUvDefine = "#define MAP_UV\n";

    /// <summary>
    /// Whether a character-path mesh draws its detail map as an NiStandardMaterial / MS2StandardMaterial diffuse multiplier
    /// (NiStandardMaterial::HandlePreLightTextureApplication, NiStandardMaterial.cpp:5469-5560;
    /// MS2StandardMaterial::HandleDetailMap, ms2standardmaterial.cpp:681-694): excludes _HO technique shaders
    /// (EffectUVDistortionMask*_HO) whose detail slot holds a UV-distortion or mask texture instead of a 2x diffuse tint.
    /// </summary>
    internal static bool HasStandardDetail(ModelMesh m) =>
        m.Textures.ContainsKey("detail") && (ModelData.IsStandardMaterial(m.ActiveMaterial) || m.ActiveMaterial is null or "MS2GlassMaterial");

    /// <summary>
    /// field_uv's uv_clamp: per drawn map (UvMaps order) its clamp mode, bit 2 map for S and 2 map + 1 for T
    /// (TexMap.ClampS / ClampT), where the clamp can change what is drawn: the map has a transform to draw
    /// (<see cref="ModelMesh.DrawnTransform"/>; a KF sequence's controller on it counts, <see cref="ModelMesh.SeqUvMoves"/>), or the mesh's own uv on the map's uv set leaves 0..1 on that axis.
    /// The client sets every map's clamp mode on its texture stage (MS2FragmentShader::PrepareTextureStage,
    /// ms2fragmentshader.cpp:462, :681-682); a clamped map whose uv stays inside 0..1 keeps the plain sample (it differs
    /// by the half texel at the edge alone), so its sampler keeps the anisotropic filter.
    /// </summary>
    internal static int UvClamp(ModelMesh m)
    {
        int bits = 0;
        for (int map = 0; map < UvMaps.Length; map++)
        {
            if (!m.Maps.TryGetValue(UvMaps[map], out var tm) || !(tm.ClampS || tm.ClampT)) continue;
            int cl = (tm.ClampS ? 1 : 0) | (tm.ClampT ? 2 : 0);
            // a running uv controller, or a texture transform controller a KF sequence drives at play time (SEQ_UV), moves it
            bool moved = m.SeqUvMoves(UvMaps[map]);
            foreach (var ua in m.UvAnims) moved |= ua.Slot == UvMaps[map];
            if (m.DrawnTransform(UvMaps[map], moved) == null) cl &= UvLeaves(tm.UvSet == 1 && m.Uvs1 != null ? m.Uvs1 : m.Uvs);
            bits |= cl << (2 * map);
        }
        return bits;
    }

    // the maps field_uv's uv_filter takes, in its map order: UvMaps', then the normal and the gloss map; 7 and 8 are
    // character_lit's custom maps (CtrlMap, HairMap)
    static readonly string[] FilterMaps = { "base", "dark", "glow", "decal0", "detail", "normal", "gloss" };

    /// <summary>The colour override map character_lit reads (ctrl_tex): custom map ColorOverrideMapIndex (default 0), drawn
    /// by the meshes of light form 0 alone.</summary>
    internal static string CtrlMap(ModelMesh m) =>
        LightForm(m) == 0 ? "shader" + (m.ExtraInts.TryGetValue("ColorOverrideMapIndex", out var ci) ? ci : 0) : null;

    /// <summary>The hair tangent map character_lit reads (hair_tex): custom map 1 of a mesh drawn with
    /// MS2CharacterHairMaterial that has tangents.</summary>
    internal static string HairMap(ModelMesh m) =>
        m.ActiveMaterial == "MS2CharacterHairMaterial" && m.HasTangents ? "shader1" : null;

    /// <summary>
    /// field_uv's uv_filter: per map (<see cref="FilterMaps"/> order) its filter mode (TexMap.Filter), 2 bits a map: 1 NEAREST,
    /// 2 BILERP, 0 TRILERP (the sampler's own anisotropic trilinear filter, as before). The client sets every map's filter
    /// mode on its texture stage (MS2FragmentShader::PrepareTextureStage @0x140D88750, ms2fragmentshader.cpp:463, :682;
    /// NiD3DTextureStage::SetFilterMode, NiD3DTextureStage.cpp:200-209, by ms_akD3DFilterMapping, NiDX9Renderer.cpp:2197-2262):
    /// NEAREST draws POINT with no mip filter, BILERP LINEAR with no mip filter, so both read the top level alone (the bow,
    /// knuckle and throwing star enchant glows draw their sparks NEAREST, crisp texels at any size). TRILERP is LINEAR with
    /// a LINEAR mip filter; the client's draws take it at anisotropy 1 (the stored captures' sampler rows), the model
    /// shaders keep their anisotropic sampler for it. A texture without mip levels drops the mip filter in the client
    /// (NiD3DTextureStage::ModifyFilterMode, :224-255); ours keeps the levels the file has, so it reads the top level the same.
    /// No model map of either data set takes another mode (ModelMapFilterTests). Maps 7 and 8 are character_lit's custom
    /// maps, the colour override map (<see cref="CtrlMap"/>) and the hair tangent map (<see cref="HairMap"/>): the client
    /// takes a shader map's filter mode as every other map's (GetShaderMap, ms2fragmentshader.cpp:455, then :463, :682).
    /// </summary>
    internal static int UvFilter(ModelMesh m)
    {
        int bits = 0;
        for (int map = 0; map < FilterMaps.Length + 2; map++)
        {
            string key = map < FilterMaps.Length ? FilterMaps[map] : map == FilterMaps.Length ? CtrlMap(m) : HairMap(m);
            if (key != null && m.Maps.TryGetValue(key, out var tm) && tm.Filter is TexMap.FilterNearest or TexMap.FilterBilerp)
                bits |= (tm.Filter + 1) << (2 * map);
        }
        return bits;
    }

    // uv_filter's maps character_lit's plain form samples: base, glow, normal, gloss, the colour override and hair maps
    // (a standard detail map takes MAP_UV)
    const int CharacterFilterBits = 0x3 | 0x3 << 4 | 0x3 << 10 | 0x3 << 12 | 0x3 << 14 | 0x3 << 16;

    // the axes a uv array leaves 0..1 on: bit 0 u, bit 1 v
    static int UvLeaves(float[] uv)
    {
        int r = 0;
        if (uv == null) return r;
        for (int i = 0; i + 1 < uv.Length && r != 3; i += 2)
        {
            if (uv[i] < 0f || uv[i] > 1f) r |= 1;
            if (uv[i + 1] < 0f || uv[i + 1] > 1f) r |= 2;
        }
        return r;
    }

    // uv_clamp's base and glow bits: character_lit's plain form samples those two maps (a standard detail map takes MAP_UV)
    const int CharacterClampBits = 0x3 | 0x3 << 4;

    /// <summary>
    /// Whether a character-path mesh draws in character_lit's MAP_UV form: it has a standard detail map
    /// (<see cref="HasStandardDetail"/>), or its base, glow or standard detail map has a transform to draw
    /// (<see cref="ModelMesh.DrawnTransform"/>: its own, or a running uv controller's), or its base or glow map is clamped
    /// where its uv leaves 0..1 (<see cref="UvClamp"/>), or its base, glow, normal, gloss, colour override or hair map has a
    /// NEAREST or BILERP filter mode (<see cref="UvFilter"/>). Other meshes keep the plain form, which reads the mesh uv as it is with
    /// wrapped maps through the samplers' own filter.
    /// </summary>
    internal static bool MapUv(ModelMesh m)
    {
        bool detail = HasStandardDetail(m);
        if (detail) return true;
        foreach (var slot in CharacterUvMaps)
        {
            if (slot == "detail" && !detail) continue;
            if (m.DrawnTransform(slot, m.UvAnims.Exists(u => u.Slot == slot)) != null) return true;
        }
        return (UvClamp(m) & CharacterClampBits) != 0 || (UvFilter(m) & CharacterFilterBits) != 0;
    }

    static readonly string[] CharacterUvMaps = { "base", "glow", "detail" };

    /// <summary>Whether the mesh's standard detail map reads the second uv set (its map's UvSet 1), which its mesh then carries.</summary>
    internal static bool DetailOnUv2(ModelMesh m) =>
        m.HasUvs1 && HasStandardDetail(m) && m.Maps.TryGetValue("detail", out var dm) && dm.UvSet == 1;

    static string BlendModes(BlendForm blend, string state) =>
        $"{blend switch { BlendForm.Mix => "blend_mix", BlendForm.Add => "blend_add", _ => "blend_premul_alpha" }}, {state}";

    static string BlendDefines(BlendForm blend) => blend == BlendForm.AddUnweighted ? "#define BLEND\n#define ONE\n" : "#define BLEND\n";

    /// <summary>Every form <see cref="CharacterForm"/> can return: the opaque one per cull, and each blend over every
    /// render mode state (<see cref="Net.EffectInstance.RenderModeStates"/>) with the blend's defines. The shader compile
    /// check builds each of them (<see cref="CharacterCode"/>).</summary>
    internal static IEnumerable<(string Modes, string Defines)> CharacterForms()
    {
        foreach (var c in Net.EffectInstance.Culls) yield return (c, "");
        foreach (var blend in new[] { BlendForm.Mix, BlendForm.Add, BlendForm.AddUnweighted })
            foreach (var state in Net.EffectInstance.RenderModeStates())
                yield return (BlendModes(blend, state), BlendDefines(blend));
    }

    /// <summary>The character shader in the mesh's form (CharacterForm): its render mode line and defines.</summary>
    static Shader CharacterShader(ModelMesh m)
    {
        var (modes, defines) = CharacterForm(m);
        return CharacterShaderOf(modes, defines);
    }

    static Shader CharacterShaderOf((string Modes, string Defines) form) => CharacterShaderOf(form.Modes, form.Defines);

    static Shader CharacterShaderOf(string modes, string defines)
    {
        characterShader ??= GD.Load<Shader>("res://shaders/character_lit.gdshader");
        if (modes == "cull_back" && defines.Length == 0) return characterShader;
        var key = defines + modes;
        if (characterShaders.TryGetValue(key, out var sh)) return sh;
        characterCode ??= characterShader.Code;
        characterForms[sh = new Shader { Code = CharacterCode(characterCode, modes, defines) }] = (modes, defines);
        return characterShaders[key] = sh;
    }

    /// <summary>The character shader's <paramref name="source"/> in a form: its render mode line replaced by
    /// <paramref name="modes"/> and <paramref name="defines"/> put after its shader_type line (unshaded is its own line in
    /// the shader, left out of the traced form, character_lit.gdshader).</summary>
    internal static string CharacterCode(string source, string modes, string defines)
    {
        const string opaque = "render_mode cull_back;";
        if (!source.Contains(opaque)) throw new InvalidOperationException("the character shader lost its render_mode line");
        int nl = source.IndexOf('\n', source.IndexOf("shader_type")) + 1;
        return source.Replace(opaque, $"render_mode {modes};").Insert(nl, defines);
    }

    static readonly Dictionary<Shader, (string Modes, string Defines)> characterForms = new();

    /// <summary>The define of the shaders' INSTANCE_PARAMS form, the only one that declares their instance uniforms.</summary>
    internal const string InstanceParamsDefine = "#define INSTANCE_PARAMS\n";

    /// <summary>
    /// The INSTANCE_PARAMS form of a character or glow shader form (the same form otherwise), or <paramref name="s"/> itself
    /// when it is that form already or not one of those shaders. Godot gives every instance whose materials declare an
    /// instance uniform one block of 16 vec4s of the global shader-parameter buffer (InstanceUniformCensus.BufferBlocks in
    /// all) whether a value is set or not, and past the end prints "Too many instances using shader instance variables" and
    /// applies none of the instance's values. Most meshes never set one, so their shaders' default form declares none and
    /// reads the defaults as constants; this form is for the meshes that do: a mesh a kf sequence's alpha can drive
    /// (HasAlphaController) and its glow twin from the build, a fading mesh through NodeFade's override, a chaos light
    /// layer's mesh and a portrait copy through <see cref="UseInstanceParams"/>.
    /// </summary>
    internal static Shader InstanceForm(Shader s)
    {
        if (s == null) return null;
        if (s == characterShader) return CharacterShaderOf("cull_back", InstanceParamsDefine);
        if (characterForms.TryGetValue(s, out var f))
            return f.Defines.Contains(InstanceParamsDefine, StringComparison.Ordinal) ? s : CharacterShaderOf(f.Modes, f.Defines + InstanceParamsDefine);
        if (glowDefines.TryGetValue(s, out var g))
            return g.Contains(InstanceParamsDefine, StringComparison.Ordinal) ? s : GlowVariantOf(g + InstanceParamsDefine);
        return s;
    }

    /// <summary>The form a fading mesh's glow twin draws in (NodeFade): the BLEND form of its glow shader (SetNodeAlpha turns
    /// the NiAlphaProperty's blending on, alphaanimation.cpp:524-541, and the glow swap keeps that property), with ZWRITE when
    /// the mesh writes depth, in the INSTANCE_PARAMS form (node_alpha); null for a shader that is no glow form. The form is
    /// made from the shader the twin draws when the fade starts, so it keeps that shader's other defines: a baked body's
    /// BAKED_SKIN (AnimBake, RemoteBakes), a KF texture transform's SEQ_UV (ActorSeqEffects).</summary>
    internal static Shader GlowFadeForm(Shader glow, bool zwrite)
    {
        if (glow == null) return null;
        if (glowFadeForms.TryGetValue((glow, zwrite), out var made)) return made;
        if (!glowDefines.TryGetValue(glow, out var g)) return null;
        if (!g.Contains("#define BLEND\n", StringComparison.Ordinal)) g = "#define BLEND\n" + (zwrite ? "#define ZWRITE\n" : "") + g;
        if (!g.Contains(InstanceParamsDefine, StringComparison.Ordinal)) g += InstanceParamsDefine;
        return glowFadeForms[(glow, zwrite)] = GlowVariantOf(g);
    }

    // a fade's start asks for the form of the twin's shader: one lookup, no define strings made then
    static readonly Dictionary<(Shader, bool), Shader> glowFadeForms = new();

    /// <summary>The define of the shaders' SEQ_UV form (ActorSeqEffects): per-instance KF texture transform rows in fragment().</summary>
    internal const string SeqUvDefine = "#define SEQ_UV\n";

    /// <summary>The SEQ_UV form of a character or glow shader form (preserving all other defines, including INSTANCE_PARAMS
    /// and BAKED_SKIN), or null when <paramref name="s"/> is not one of those shaders.</summary>
    internal static Shader SeqUvForm(Shader s)
    {
        if (s == null) return null;
        if (s == characterShader) return CharacterShaderOf("cull_back", SeqUvDefine);
        if (characterForms.TryGetValue(s, out var f))
            return f.Defines.Contains(SeqUvDefine, StringComparison.Ordinal) ? s : CharacterShaderOf(f.Modes, f.Defines + SeqUvDefine);
        if (glowDefines.TryGetValue(s, out var g))
            return g.Contains(SeqUvDefine, StringComparison.Ordinal) ? s : GlowVariantOf(g + SeqUvDefine);
        return null;
    }

    /// <summary>Whether <paramref name="s"/> is a character or glow shader in its SEQ_UV form.</summary>
    internal static bool HasSeqUv(Shader s) => s != null
        && (characterForms.TryGetValue(s, out var f) && f.Defines.Contains(SeqUvDefine, StringComparison.Ordinal)
            || glowDefines.TryGetValue(s, out var g) && g.Contains(SeqUvDefine, StringComparison.Ordinal));

    /// <summary>The define of the shaders' BAKED_SKIN form (AnimBake): the vertex is posed from a baked pose texture.</summary>
    internal const string BakedSkinDefine = "#define BAKED_SKIN\n";

    /// <summary>The BAKED_SKIN form of a character or glow shader form (also its INSTANCE_PARAMS form: the clip state is per
    /// instance); null when <paramref name="s"/> is not one of those shaders.</summary>
    internal static Shader BakedForm(Shader s)
    {
        if (s == null) return null;
        string Add(string d) => (d.Contains(InstanceParamsDefine, StringComparison.Ordinal) ? d : d + InstanceParamsDefine)
            + (d.Contains(BakedSkinDefine, StringComparison.Ordinal) ? "" : BakedSkinDefine);
        if (s == characterShader) return CharacterShaderOf("cull_back", Add(""));
        if (characterForms.TryGetValue(s, out var f)) { var d = Add(f.Defines); return d == f.Defines ? s : CharacterShaderOf(f.Modes, d); }
        if (glowDefines.TryGetValue(s, out var g)) { var d = Add(g); return d == g ? s : GlowVariantOf(d); }
        return null;
    }

    /// <summary>Whether <paramref name="s"/> is a character or glow shader in its BAKED_SKIN form.</summary>
    internal static bool IsBakedForm(Shader s) => s != null
        && (characterForms.TryGetValue(s, out var f) && f.Defines.Contains(BakedSkinDefine, StringComparison.Ordinal)
            || glowDefines.TryGetValue(s, out var g) && g.Contains(BakedSkinDefine, StringComparison.Ordinal));

    /// <summary>Whether <paramref name="s"/> is a character or glow shader in its INSTANCE_PARAMS form.</summary>
    internal static bool HasInstanceParams(Shader s) => s != null
        && (characterForms.TryGetValue(s, out var f) && f.Defines.Contains(InstanceParamsDefine, StringComparison.Ordinal)
            || glowDefines.TryGetValue(s, out var g) && g.Contains(InstanceParamsDefine, StringComparison.Ordinal));

    /// <summary>
    /// Puts every character or glow draw of <paramref name="g"/> in the INSTANCE_PARAMS form (<see cref="InstanceForm"/>)
    /// before its instance uniforms are set: a material override is replaced by a copy in that form, a surface's material
    /// by a copy of its own in a surface override (the node's own: its mesh and materials are shared). The surfaces under
    /// an override take the form too: NodeFade's restore drops its override, and a value set while it was on (a chaos
    /// layer going on mid-fade) must still be declared by what draws after. A draw already in that form is left as it is,
    /// so a second call does nothing.
    /// </summary>
    internal static void UseInstanceParams(GeometryInstance3D g)
    {
        UseInstanceParamsCalls++;
        // a copy replaces a material a colour boost may hold (and carries its value at the copy): the boost gathers again
        if (g.MaterialOverride is ShaderMaterial o && InstanceCopy(o) is { } oc) { g.MaterialOverride = oc; BoostMaterials.Swapped(g); }
        if (g is not MeshInstance3D mi || mi.Mesh == null) return;
        int n = mi.Mesh.GetSurfaceCount();
        for (int i = 0; i < n; i++)
            if ((mi.GetSurfaceOverrideMaterial(i) ?? mi.Mesh.SurfaceGetMaterial(i)) is ShaderMaterial sm && InstanceCopy(sm) is { } c)
            {
                mi.SetSurfaceOverrideMaterial(i, c);
                BoostMaterials.Swapped(mi);
            }
    }

    /// <summary>The <see cref="UseInstanceParams"/> calls made (for the checks: NodeFade makes one when a fade starts).</summary>
    internal static int UseInstanceParamsCalls { get; private set; }

    /// <summary>A copy of <paramref name="m"/> in the INSTANCE_PARAMS form (<see cref="InstanceForm"/>); null when it is in
    /// that form already or not a character or glow material.</summary>
    internal static ShaderMaterial InstanceCopy(ShaderMaterial m)
    {
        var form = m == null ? null : InstanceForm(m.Shader);
        if (form == m?.Shader) return null;
        var c = MaterialCopy.Of(m);
        c.Shader = form;
        InstanceMaterialMade(form, true);
        return c;
    }

    // the base forms of the character meshes built (Attached: each mesh's own form and its fade form), the ones whose
    // INSTANCE_PARAMS form is still to be warmed, the instance forms that have a material, and the warm's materials
    static readonly HashSet<Shader> instanceWanted = new();
    static readonly List<Shader> instancePending = new();
    static readonly HashSet<Shader> instanceMade = new();
    static readonly List<ShaderMaterial> instanceWarm = new();

    /// <summary>Marks the INSTANCE_PARAMS form of <paramref name="form"/> (a mesh's own form or its fade form) to be warmed by
    /// the next <see cref="WarmInstanceForms"/>.</summary>
    static void WantInstanceForm(Shader form)
    {
        if (form != null && instanceWanted.Add(form)) instancePending.Add(form);
    }

    /// <summary>
    /// Makes one material in the INSTANCE_PARAMS form of every form marked since the last call (<see cref="WantInstanceForm"/>)
    /// whose instance form has none yet, and keeps it. Godot compiles a shader when the first material takes it (about 13 ms
    /// a form, every launch: its disk shader cache does not remove it; a Shader with no material costs nothing), so an
    /// instance form first given a material at its use (a fade, a chaos layer, a portrait copy) compiled in that frame. The
    /// field load calls this in its last frame and in the loading screen's settle frames, so the forms its builds made are
    /// compiled behind the loading screen. Forms are kept for the process (as the shaders are): a form is warmed once.
    /// Returns the materials made.
    /// </summary>
    internal static int WarmInstanceForms()
    {
        int made = 0;
        for (int i = 0; i < instancePending.Count; i++)
        {
            var form = InstanceForm(instancePending[i]);
            if (form == null || !instanceMade.Add(form)) continue;
            instanceWarm.Add(new ShaderMaterial { Shader = form });
            made++;
        }
        instancePending.Clear();
        // the BAKED_SKIN forms of the npc bodies built on the baked route or waiting for their bake (also instance forms)
        for (int i = 0; i < bakedPending.Count; i++)
        {
            if (!instanceMade.Add(bakedPending[i])) continue;
            instanceWarm.Add(new ShaderMaterial { Shader = bakedPending[i] });
            // and its uniform names, which a copy of a baked material asks (the face layer's, FaceTexture.Show): the first
            // ask waits on the renderer, 36 ms in the first other player's move onto the bake with no warm
            MaterialCopy.UniformNames(bakedPending[i]);
            made++;
        }
        bakedPending.Clear();
        for (int i = 0; i < seqUvPending.Count; i++)
        {
            if (!instanceMade.Add(seqUvPending[i])) continue;
            instanceWarm.Add(new ShaderMaterial { Shader = seqUvPending[i] });
            MaterialCopy.UniformNames(seqUvPending[i]);
            made++;
        }
        seqUvPending.Clear();
        // the blended forms of the fading meshes' glow twins (Attached, NodeFade)
        for (int i = 0; i < glowFadePending.Count; i++)
        {
            if (!instanceMade.Add(glowFadePending[i])) continue;
            instanceWarm.Add(new ShaderMaterial { Shader = glowFadePending[i] });
            MaterialCopy.UniformNames(glowFadePending[i]);
            made++;
        }
        glowFadePending.Clear();
        // the own-lights forms a furnishing's preview can take (UseOwnLights): a window opens on any field, so they do not
        // wait for a mesh that marks them
        foreach (var (forms, cull) in OwnLightsForms)
        {
            var form = FieldVariant(forms + OwnLightsDefine, cull);
            if (!instanceMade.Add(form)) continue;
            instanceWarm.Add(new ShaderMaterial { Shader = form });
            made++;
        }
        return made;
    }

    static readonly List<Shader> bakedPending = new();
    static readonly List<Shader> glowFadePending = new();

    /// <summary>Marks the fade form of a glow twin (<see cref="GlowFadeForm"/>, NodeFade) to be warmed by the next
    /// <see cref="WarmInstanceForms"/>.</summary>
    internal static void WantGlowFadeForm(Shader form)
    {
        if (form != null && !instanceMade.Contains(form) && !glowFadePending.Contains(form)) glowFadePending.Add(form);
    }
    static readonly List<Shader> seqUvPending = new();

    /// <summary>Marks the SEQ_UV form of <paramref name="form"/> to be warmed by the next <see cref="WarmInstanceForms"/>.</summary>
    internal static void WantSeqUvForm(Shader form)
    {
        var su = SeqUvForm(form);
        if (su != null && !instanceMade.Contains(su) && !seqUvPending.Contains(su)) seqUvPending.Add(su);
    }

    /// <summary>Marks the BAKED_SKIN form of <paramref name="form"/> (<see cref="BakedForm"/>: a mesh of a body that takes or
    /// will take the baked route) to be warmed by the next <see cref="WarmInstanceForms"/>, so the bake's materials
    /// (<see cref="AnimBake.BakedCopy"/>) do not compile it in the frame the body moves over.</summary>
    internal static void WantBakedForm(Shader form)
    {
        var baked = BakedForm(form);
        if (baked != null && !instanceMade.Contains(baked) && !bakedPending.Contains(baked)) bakedPending.Add(baked);
    }

    /// <summary>The instance forms first given a material at their use rather than by <see cref="WarmInstanceForms"/> or the
    /// build: each compiled in the frame of that use.</summary>
    internal static int ColdInstanceForms { get; private set; }

    /// <summary>Notes a material made in an instance form: at its use (<paramref name="atUse"/>), or by the build.</summary>
    internal static void InstanceMaterialMade(Shader form, bool atUse)
    {
        if (form == null || !instanceMade.Add(form) || !atUse) return;
        ColdInstanceForms++;
        if (FrameProbe.Enabled) GD.Print($"instance form compiled at use: {FormName(form)}");
    }

    static string FormName(Shader s) =>
        characterForms.TryGetValue(s, out var f) ? $"character {f.Modes} {f.Defines.Replace('\n', ' ')}"
        : glowDefines.TryGetValue(s, out var g) ? $"glow {g.Replace('\n', ' ')}"
        : fieldForms.TryGetValue(s, out var fl) ? $"field {fl.Replace('\n', ' ')}{fieldCull[s]}" : "?";

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Mesh, ShaderMaterial> casterMaterials = new();

    /// <summary>
    /// What every built character mesh gets once it hangs under its skeleton (Build, EquipApplier.Attach): the shadow caster
    /// of a blended mesh, and the client's alpha sort key (CharacterAlphaSort).
    /// Every blended mesh casts its shadow as the opaque tested form: SetShadowCaster @0x141567330 (unit_141567000.cpp, from
    /// the character and equipment builds) marks every render object under the root with no blend check, skipping only the
    /// "NoShadow" tagged subtrees and the helper objects, and the shadow write draws opaque, cut only by the alpha test
    /// (NiDirectionalShadowWriteMaterial.cpp:405-409: alpha override on, blend off) into a depth-as-colour target
    /// (NiShadowTechnique.cpp:66-71), so the colour pass's z-write bit does not matter. Godot casts no shadow from a
    /// transparent material, so the blended mesh stops casting and a shadow-only twin of the same mesh, skin and culling,
    /// drawn with the opaque form and the same opacity test, casts in its place. A child of the mesh, so it hides, moves and
    /// frees with it.
    /// A blended mesh that <see cref="ShadowCullingKeeps"/> drops casts nothing: no twin, and the mesh itself stops casting.
    /// </summary>
    /// <param name="skelBone">the skeleton's bone index for a bone index of the mesh's model</param>
    /// <param name="builder">makes a chaos light layer's glow pass twin (none: the mesh gets none)</param>
    /// <param name="glow">the mesh's glow pass twin (<see cref="AddGlowTwin"/>), null when it has none</param>
    public static void Attached(MeshInstance3D mi, ModelMesh m, Skeleton3D skel, System.Func<int, int> skelBone, ModelBuilder builder = null, MeshInstance3D glow = null)
    {
        if (m.Blend != BlendForm.Opaque && !ShadowCullingKeeps(m)) mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        else if (m.Blend != BlendForm.Opaque && mi.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off
            && mi.Mesh is { } mesh && mesh.SurfaceGetMaterial(0) is ShaderMaterial sm && IsCharacterShader(sm.Shader))
        {
            if (!casterMaterials.TryGetValue(mesh, out var caster))
            {
                caster = MaterialCopy.Of(sm);
                caster.Shader = CharacterShaderOf(CullMode(m), "");
                // the shadow write tests the base map's alpha only (NiDirectionalShadowWriteMaterial.cpp:192-229, with ALPHATEST
                // and BASEMAPCOUNT 1, :109-110, :437-438): no material alpha, alpha controller, vertex alpha or glass env alpha in its opacity
                caster.SetShaderParameter(ShaderParam.MatAlpha, 1f);
                caster.SetShaderParameter(ShaderParam.AlphaAnimCount, 0);
                caster.SetShaderParameter(ShaderParam.VcOpacity, false);
                caster.SetShaderParameter(ShaderParam.Glass, false);
                caster.SetShaderParameter(ShaderParam.HasEnv, false);
                casterMaterials.Add(mesh, caster);
            }
            mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            var t = new MeshInstance3D { Name = mi.Name + ShadowSuffix, Mesh = mesh, MaterialOverride = caster, CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly };
            mi.AddChild(t);
            if (mi.Skin != null) { t.Skin = mi.Skin; t.Skeleton = "../.."; }
        }
        // a fade, a chaos layer or a portrait copy (PortraitView.OwnLights) puts the mesh in its form's instance form: warmed
        // with the load (WarmInstanceForms), not compiled in the frame of that first use
        if (mi.Mesh?.SurfaceGetMaterial(0) is ShaderMaterial drawn && IsCharacterShader(drawn.Shader))
        {
            WantInstanceForm(drawn.Shader);
            if (m.HasSeqUv)
            {
                WantSeqUvForm(drawn.Shader);
                if (glow?.MaterialOverride is ShaderMaterial gm)
                    WantSeqUvForm(gm.Shader);
            }
        }
        // SetNodeAlpha (NodeFade) turns blending on with the mesh's own NiAlphaProperty factors (SRCALPHA / INVSRCALPHA without
        // one, alphaanimation.cpp:478-545) and skips a material with an NiAlphaController of any kind (HasAlphaControllerProperty
        // :412, used at :497: a controller a kf sequence drives too) and a node flagged 0x400 (IS_PARTICLE_SYSTEM, FUN_14098dfc0 :392-395)
        if (m.AlphaAnim == null && !m.HasAlphaController && (m.Flags & 0x400) == 0 && mi.Mesh?.SurfaceGetMaterial(0) is ShaderMaterial own && IsCharacterShader(own.Shader))
        {
            var fade = m.Blend != BlendForm.Opaque ? own.Shader
                : CharacterShaderOf(CharacterForm(m, m.BlendDst == 0 ? (m.BlendSrc == 0 ? BlendForm.AddUnweighted : BlendForm.Add) : BlendForm.Mix));
            // the swapped form is the instance form (node_alpha, InstanceForm); a blended mesh takes it when its fade starts
            mi.SetMeta(NodeFade.Meta, InstanceForm(fade));
            WantInstanceForm(fade);
            if (fade != own.Shader) mi.SetMeta(NodeFade.Swap, true);
            // no NiMaterialProperty of its own: it draws with the root's added one (EnsureAlphaProperties :426-441)
            if (m.Diffuse == null) mi.SetMeta(NodeFade.Inherit, true);
            // its glow twin: the glow pass reads the same NiMaterialProperty (MS2GlowMaterial, ms2glowmaterial.cpp:30-108),
            // so it fades with the mesh in its blended form
            if (glow?.MaterialOverride is ShaderMaterial gm
                && GlowFadeForm(gm.Shader, m.ZWrite) is { } glowFade)
            {
                NodeFade.LinkGlow(mi, glow, m.ZWrite);
                WantGlowFadeForm(glowFade);
                // a KF texture transform's SEQ_UV form (ActorSeqEffects) fades in the SEQ_UV fade form
                if (m.HasSeqUv) WantGlowFadeForm(GlowFadeForm(SeqUvForm(gm.Shader), m.ZWrite));
            }
        }
        // a mesh the walk skips still stops casting with the faded tree: the shadow culling skips the blended root with
        // everything under it (ShadowCullingProcess::Process @0x141753590, unit_141753550.cpp:92-99)
        else if (mi.Mesh?.SurfaceGetMaterial(0) is ShaderMaterial skipped && IsCharacterShader(skipped.Shader))
            mi.SetMeta(NodeFade.Skipped, true);
        // ChaosLightEffect::AddLayers puts its layers on the character materials; a mesh without a glow pass twin gets one
        // when a layer first goes on (ChaosLayers: the layer's glow map puts the mesh in the glow pass)
        if (Net.ChaosLightEffect.TakesLayer(m) && mi.Mesh?.SurfaceGetMaterial(0) is ShaderMaterial chaos && IsCharacterShader(chaos.Shader))
        {
            mi.SetMeta(Net.ChaosLayers.Meta, true);
            if (builder != null && GlowPass.Wanted && glow == null)
            {
                mi.SetMeta(Net.ChaosLayers.GlowSource, new Net.ChaosGlowSource(builder, m));
                // the twin it makes fades with the mesh (NodeFade.LinkGlow): the fade form of its chaos glow material's shader
                if (mi.HasMeta(NodeFade.Meta)) WantGlowFadeForm(GlowFadeForm(GlowVariant(CullDefine(m), m.AlphaBlendOn, m.ZWrite, false), m.ZWrite));
            }
        }
        CharacterAlphaSort.Register(mi, m, skel, skelBone);
    }

    /// <summary>
    /// Whether the shadow map's culling pass lets a blended mesh through. MS2::OnInit installs ShadowCullingProcess as the
    /// shadow render culling process (ms2.cpp:1146). Its Process (@0x141753590, unit_141753550.cpp:86-139) skips an object
    /// whose own NiAlphaProperty blends unless FUN_141753a00 (@0x141753a00, :150-157) holds: the object has an
    /// NiMaterialProperty of its own whose alpha IsNearlyEqual 1 (@0x14028d470, commonutil.cpp:669: closer than 1e-6).
    /// A model's effect quads (blended, material alpha 0.2 or 2.3) thus cast nothing. Geometry the client turns transparent
    /// at runtime (TransparencyMaterial, transparencymaterial.cpp:63-71: the 0x10 flag or the HasMS2MapProperties extra
    /// data) still passes; NIF data carries neither mark.
    /// STILL-OPEN: the ancestor test (:91-99) run while CameraMgr's m_27c (camera.cpp:1274) is set: a mesh under a node
    /// with a blending NiAlphaProperty and no material alpha of 1 is skipped too. The client reads the material's current
    /// alpha at cull time; this takes the NIF's, once, at build, so a material alpha an NiAlphaController or SetNodeAlpha
    /// moves to or from 1 does not change whether the mesh casts.
    /// </summary>
    internal static bool ShadowCullingKeeps(ModelMesh m) =>
        !m.AlphaBlendOn || (m.Diffuse != null && MathF.Abs(m.MaterialAlpha - 1f) < 1e-6f);

    static string CullMode(ModelMesh m) => Net.EffectInstance.CullMode(m.Cull);

    /// <summary>Whether <paramref name="s"/> is the character shader or one of its blended forms.</summary>
    internal static bool IsCharacterShader(Shader s) => s != null && (s == characterShader || characterShaders.ContainsValue(s));

    // the material's OverrideColor0..2 (the shaders' defaults are the attributes' own: red, green, blue)
    static void SetDyeColors(ShaderMaterial sm, ModelMesh m)
    {
        for (int i = 0; i < 3; i++)
            if (m.ExtraColors.TryGetValue("OverrideColor" + i, out var c))
                sm.SetShaderParameter(ShaderParam.Color[i], new Vector3(c[0], c[1], c[2]));
    }

    /// <summary>
    /// Character meshes: shaders/character_lit.gdshader with the NIF's material colours and the shader attributes the
    /// exporter stores as extra data (OverrideColor0..2, FresnelBoost, FresnelExponent, ColorBoost). The dye control map
    /// is the texture slot named by ColorOverrideMapIndex (shader map 0 by default).
    /// </summary>
    ShaderMaterial CharacterMaterial(ModelMesh m, Texture2D tex)
    {
        // a mesh a kf sequence's alpha can drive (its material holds an NiAlphaController: the sequence binds to that controller,
        // as KfMaterialAlphaSweepTests) takes the instance form, where BuildAnimation's seq_alpha track lands (InstanceForm)
        // So does one whose base or glow map a sequence's flip evaluator can set (HasSeqFlip), for the seq_flip tracks.
        bool seqDriven = m.HasAlphaController || HasSeqFlip(m);
        var sm = new ShaderMaterial { Shader = seqDriven ? InstanceForm(CharacterShader(m)) : CharacterShader(m) };
        if (seqDriven) InstanceMaterialMade(sm.Shader, false);
        SetSeqFlips(sm, m);
        // the opacity's terms (ModelMesh.Opacity): the material alpha, its NiAlphaController, the vertex colour's share
        sm.SetShaderParameter(ShaderParam.MatAlpha, m.MaterialAlpha);
        SetAlphaAnim(sm, m);
        var vc = m.VertexColors;
        sm.SetShaderParameter(ShaderParam.VcEmissive, vc.Emissive);
        sm.SetShaderParameter(ShaderParam.VcDiffuse, vc.Diffuse);
        sm.SetShaderParameter(ShaderParam.VcAmbient, vc.Ambient);
        sm.SetShaderParameter(ShaderParam.VcOpacity, vc.Opacity);
        sm.SetShaderParameter(ShaderParam.LightingE, m.LightingE);
        sm.SetShaderParameter(ShaderParam.HasTex, tex != null);
        if (tex != null) sm.SetShaderParameter(ShaderParam.BaseTex, tex);
        int ctrlIndex = m.ExtraInts.TryGetValue("ColorOverrideMapIndex", out var ci) ? ci : 0;
        var ctrl = m.Textures.TryGetValue("shader" + ctrlIndex, out var ctrlName) ? Texture(ctrlName) : null;
        sm.SetShaderParameter(ShaderParam.HasCtrl, ctrl != null);
        if (ctrl != null) sm.SetShaderParameter(ShaderParam.CtrlTex, ctrl);
        SetDyeColors(sm, m);
        Vector3 V(float[] a, float d) => a == null ? new Vector3(d, d, d) : new Vector3(a[0], a[1], a[2]);
        sm.SetShaderParameter(ShaderParam.MatAmbient, V(m.Ambient, 1f));
        sm.SetShaderParameter(ShaderParam.MatDiffuse, V(m.Diffuse, 1f));
        sm.SetShaderParameter(ShaderParam.Emissive, V(m.Emissive, 0f));
        SetCharacterLight(sm, m);
        // the material the mesh draws with: MS2AlphaBoostMaterial where the client swaps it (ModelMesh.ActiveMaterial)
        var active = m.ActiveMaterial;
        sm.SetShaderParameter(ShaderParam.LightForm, LightForm(m));
        sm.SetShaderParameter(ShaderParam.AlphaBoost, m.AlphaBoost);
        sm.SetShaderParameter(ShaderParam.Glass, active == "MS2GlassMaterial");
        var env = m.EnvMap != null ? Texture(m.EnvMap) : null;
        sm.SetShaderParameter(ShaderParam.HasEnv, env != null);
        if (env != null)
        {
            sm.SetShaderParameter(ShaderParam.EnvTex, env);
            sm.SetShaderParameter(ShaderParam.EnvU, new Vector3(m.EnvU[0], m.EnvU[1], m.EnvU[2]));
            sm.SetShaderParameter(ShaderParam.EnvV, new Vector3(m.EnvV[0], m.EnvV[1], m.EnvV[2]));
        }
        sm.SetShaderParameter(ShaderParam.NoFog, m.NoFog);
        // the engine's bAdditive: the mesh's own NiAlphaProperty with dest blend ONE, blending on or not
        // (NiStandardMaterial.cpp:690-692; NifModel reads only the mesh's own properties into AlphaFlags)
        if (m.AlphaFlags >= 0 && m.BlendDst == 0) sm.SetShaderParameter(ShaderParam.HeightFog, false);
        // MS2StandardMaterial (its alpha-boost name and MS2GlassMaterial) adds the glow map's colour after lighting
        // (HandleMS2PostLightTextureApplication, ms2standardmaterial.cpp:1542-1555; NiStandardMaterial::HandleGlowMap:
        // TEXTURE_RGB_APPLY_ADD of the glow rgb), scaled by the GlowModifier attribute when the mesh has one (:252-257,
        // HandleGlowModifier :1353-1363). The renderer's default NiStandardMaterial (no material name) adds it unscaled
        // (NiStandardMaterial.cpp:4816-4824).
        bool standardGlow = active is "MS2StandardMaterial" or "MS2AlphaBoostMaterial" or "MS2GlassMaterial";
        var glow = (standardGlow || active == null) && m.Textures.TryGetValue("glow", out var gwn) ? Texture(gwn) : null;
        sm.SetShaderParameter(ShaderParam.HasGlow, glow != null);
        if (glow != null)
        {
            sm.SetShaderParameter(ShaderParam.GlowTex, glow);
            sm.SetShaderParameter(ShaderParam.GlowScale, standardGlow ? m.ExtraFloats.GetValueOrDefault("GlowModifier", 1f) : 1f);
        }
        sm.SetShaderParameter(ShaderParam.AlphaTest, m.AlphaTests);
        sm.SetShaderParameter(ShaderParam.AlphaRef, m.AlphaTestRef);
        SetAlphaClip(sm, m);
        SetBillboard(sm, m);
        if (MapUv(m))
        {
            // the MAP_UV form (CharacterForm): the maps' transforms and controllers, and the standard detail map, as field_lit takes them
            SetUvTransforms(sm, m);
            var detail = HasStandardDetail(m) && m.Textures.TryGetValue("detail", out var detailName) ? Texture(detailName) : null;
            sm.SetShaderParameter(ShaderParam.HasDetail, detail != null);
            if (detail != null)
            {
                sm.SetShaderParameter(ShaderParam.DetailTex, detail);
                // every MS2StandardMaterial type (including MS2GlassMaterial) takes the detail alpha into the opacity
                // (MS2StandardMaterial::HandleDetailMap, ms2standardmaterial.cpp:681-694); the renderer's NiStandardMaterial
                // (no material name) only the colour
                sm.SetShaderParameter(ShaderParam.DetailOpacity, ModelData.IsStandardMaterial(m.ActiveMaterial) || m.ActiveMaterial == "MS2GlassMaterial");
                sm.SetShaderParameter(ShaderParam.DetailUv2, DetailOnUv2(m));
            }
        }
        return sm;
    }

    /// <summary>
    /// What the client's character light (MS2CharacterLight and its skin and hair forms) reads of a mesh's material, for both
    /// shaders that draw it (ms2_char_light.gdshaderinc): character_lit for npcs and players, field_lit's CHARACTER form for
    /// models placed in a field.
    /// </summary>
    void SetCharacterLight(ShaderMaterial sm, ModelMesh m)
    {
        sm.SetShaderParameter(ShaderParam.FresnelBoost, m.ExtraFloats.GetValueOrDefault("FresnelBoost", 5f));
        sm.SetShaderParameter(ShaderParam.FresnelExponent, m.ExtraFloats.GetValueOrDefault("FresnelExponent", 4f));
        sm.SetShaderParameter(ShaderParam.ColorBoost, m.ExtraFloats.GetValueOrDefault("ColorBoost", 1f));
        // the material the mesh draws with: MS2AlphaBoostMaterial where the client swaps it (ModelMesh.ActiveMaterial)
        sm.SetShaderParameter(ShaderParam.Skin, m.ActiveMaterial == "MS2CharacterSkinMaterial");
        // normal map and specular (on with an enabled NiSpecularProperty; the gloss map scales it; hair adds the
        // anisotropic term from its tangent map, custom map 1)
        var normal = m.HasTangents && m.Textures.TryGetValue("normal", out var nn) ? Texture(nn) : null;
        sm.SetShaderParameter(ShaderParam.HasNormal, normal != null);
        if (normal != null) sm.SetShaderParameter(ShaderParam.NormalTex, normal);
        sm.SetShaderParameter(ShaderParam.SpecularOn, m.SpecularOn && m.Specular != null);
        sm.SetShaderParameter(ShaderParam.MatSpecular, m.Specular is { } spec ? new Vector3(spec[0], spec[1], spec[2]) : Vector3.Zero);
        sm.SetShaderParameter(ShaderParam.SpecPower, m.Glossiness > 0 ? m.Glossiness : 1f);
        var gloss = m.Textures.TryGetValue("gloss", out var gn) ? Texture(gn) : null;
        sm.SetShaderParameter(ShaderParam.HasGloss, gloss != null);
        if (gloss != null) sm.SetShaderParameter(ShaderParam.GlossTex, gloss);
        var hair = HairMap(m) is { } hk && m.Textures.TryGetValue(hk, out var hn) ? Texture(hn) : null;
        sm.SetShaderParameter(ShaderParam.HasHair, hair != null);
        if (hair != null) sm.SetShaderParameter(ShaderParam.HairTex, hair);
    }

    /// <summary>
    /// character_lit's light_form for a character-path mesh (<see cref="ModelData.LightForm"/>) by the material it draws
    /// with (<see cref="ModelMesh.ActiveMaterial"/>). A render object takes its material by the name it stores
    /// (<see cref="ModelData.StandardMaterialNames"/>), and PrepareLoadedNif swaps the ones with an opacity above 1 to
    /// MS2AlphaBoostMaterial (<see cref="ModelData.AlphaBoost"/>): type 0 meshes (most of the map actors, and the npc and
    /// item meshes that name it) are lit as the field's meshes are, meshes with no material name by NiStandardMaterial,
    /// types 1-3 by the character light.
    /// STILL-OPEN: the _HO technique names (EffectUVDistortionMask*_HO on 49 actor meshes) and the other material classes
    /// outside MS2StandardMaterial / MS2GlassMaterial keep the character form.
    /// </summary>
    public static int LightForm(ModelMesh m) => ModelData.LightForm(m.ActiveMaterial);

    readonly Dictionary<string, Texture2DArray> flipArrays = new();

    /// <summary>The sources a kf sequence's flip evaluator can put on mesh <paramref name="m"/>'s map <paramref name="map"/>
    /// (<see cref="KfAnimation.TextureFlip"/>): those of the nif's NiFlipController on that map (ModelMesh.FlipMaps), for the
    /// maps the character and glow shaders draw, base (0) and glow (4), when the mesh has that map (UpdateValue sets nothing
    /// on a map the property lacks, NiFlipController.cpp:172-176) and every source names a file; null otherwise.</summary>
    internal static string[] SeqFlipFrames(ModelMesh m, int map)
    {
        string slot = map switch { 0 => "base", 4 => "glow", _ => null };
        return slot != null && m.FlipMaps != null && m.FlipMaps.TryGetValue(map, out var f) && m.Textures.ContainsKey(slot)
            && Array.TrueForAll(f, x => !string.IsNullOrEmpty(x)) ? f : null;
    }

    /// <summary>Whether a kf sequence can set mesh <paramref name="m"/>'s base or glow map (<see cref="SeqFlipFrames"/>): its
    /// material takes the instance form, where <see cref="BuildAnimation"/>'s seq_flip tracks land.</summary>
    internal static bool HasSeqFlip(ModelMesh m) => m.FlipMaps != null && (SeqFlipFrames(m, 0) != null || SeqFlipFrames(m, 4) != null);

    /// <summary>The flip sources of the maps a sequence can set on <paramref name="m"/> as texture arrays (flip_base_tex,
    /// flip_glow_tex) and which of them were made (flip_maps: 1 base, 2 glow): a track's index on a map without its array
    /// leaves the stored map drawn.</summary>
    void SetSeqFlips(ShaderMaterial sm, ModelMesh m)
    {
        if (m.FlipMaps == null) return;
        int made = 0;
        if (SeqFlipFrames(m, 0) is { } b && FlipArray(b) is { } ba) { sm.SetShaderParameter(ShaderParam.FlipBaseTex, ba); made |= 1; }
        if (SeqFlipFrames(m, 4) is { } g && FlipArray(g) is { } ga) { sm.SetShaderParameter(ShaderParam.FlipGlowTex, ga); made |= 2; }
        if (made != 0) sm.SetShaderParameter(ShaderParam.FlipMaps, made);
    }

    /// <summary>A flipbook's frames as one texture array, or null when a frame is missing or the sizes differ.</summary>
    Texture2DArray FlipArray(string[] frames)
    {
        string dir = effectNifDir;
        string key = (dir == null ? "" : "fx:" + dir + "|") + string.Join("|", frames);
        keep?.Use("flip:" + key);
        if (flipArrays.TryGetValue(key, out var arr)) return arr;
        // the decoded frames are let go once the array is made (CreateFromImages copies their pixels to the texture), not left
        // to the finalizer: a 32-frame water flipbook is 32 full frames of pixels
        var list = new List<Image>(frames.Length);
        arr = null;
        try
        {
            bool whole = true;
            foreach (var f in frames)
            {
                var img = FrameImage(f, dir);
                if (img == null) { whole = false; break; }
                list.Add(img);
                if (img.GetSize() != list[0].GetSize() || img.GetFormat() != list[0].GetFormat() || img.HasMipmaps() != list[0].HasMipmaps())
                {
                    whole = false;
                    break;
                }
            }
            if (whole && list.Count > 0)
            {
                // the untyped array is the disposable one (Array<T> wraps it); each Variant let go once added
                using var raw = new Godot.Collections.Array();
                foreach (var img in list)
                {
                    using var v = Variant.From(img);
                    raw.Add(v);
                }
                arr = new Texture2DArray();
                if (arr.CreateFromImages(new Godot.Collections.Array<Image>(raw)) != Error.Ok) arr = null;
            }
        }
        finally
        {
            foreach (var img in list) img.Dispose();
        }
        flipArrays[key] = arr;
        return arr;
    }

    public Texture2D Texture(string fileName)
    {
        string dir = effectNifDir;
        string key = TextureCacheKey(fileName, dir);
        keep?.Use("tex:" + key.ToLowerInvariant());
        if (textures.TryGetValue(key, out var t)) return t;
        var (archive, entry) = FindTexture(fileName, true, dir);
        // the process's texture cache (NifCache, the client's CNifLoadingService): a texture a field, an effect or
        // a character view loaded before is not read and decoded again; class 5 (DependTime) as the field's
        // palette textures and the item and effect texture loads take it
        var tex = entry == null ? null : Dds(archive, entry);
        textures[key] = tex;
        return tex;
    }

    /// <summary>
    /// A flipbook frame's pixels, decoded from its archive entry (null when missing or unreadable). Not the frame texture's
    /// GetImage: that reads the texture back from the GPU through the rendering server, a wait on the render thread (with a
    /// separate render thread, until it has drawn the frame before) and a readback per frame, on an effect's first play.
    /// </summary>
    Image FrameImage(string fileName, string effectDir)
    {
        var (archive, entry) = FindTexture(fileName, true, effectDir);
        if (entry == null) return null;
        // pixels a worker decoded for the frame (Stage) go to the array as they are
        if (staged.Remove(TextureKey(archive, entry), out var img)) return img;
        Decodes++;
        return Decode(archive, entry);
    }

    /// <summary>The archive entry of a NIF's texture name in <see cref="TextureArchives"/> (null archive and entry when none
    /// has it; a warning then when <paramref name="warn"/>). An effect nif's name (<paramref name="effectDir"/> its folder, see
    /// <see cref="BuildEffect"/>) is looked up as the client looks it up first. Reads no builder state, so any thread may call it.</summary>
    internal (string Archive, string Entry) FindTexture(string fileName, bool warn = false, string effectDir = null)
    {
        if (warn) Interlocked.Increment(ref TextureLookups);
        if (effectDir != null && EffectTextureEntry(fileName, effectDir) is { } fx) return (EffectArchive, fx);
        var (archive, entry) = FindTexture(packs, TextureArchives, fileName);
        if (entry == null && warn)
        {
            Interlocked.Increment(ref TextureMisses);
            GD.PushWarning($"texture {fileName} not found in {string.Join(", ", TextureArchives)}");
        }
        return (archive, entry);
    }

    /// <summary>The texture names a model of this builder looked up (<see cref="FindTexture(string, bool, string)"/> with a
    /// warning) and those it found in no archive: a check of a list of models reads them before and after.</summary>
    internal int TextureLookups, TextureMisses;

    /// <summary>The archive entry of a NIF's texture name in the first of <paramref name="archives"/> that has it (null archive
    /// and entry when none has it); no engine call.</summary>
    internal static (string Archive, string Entry) FindTexture(PackSet packs, string[] archives, string fileName)
    {
        string entry = null, archive = null;
        foreach (var a in archives)
            if ((entry = packs.FindByFileName(a, fileName)) != null) { archive = a; break; }
        // Packed raster assets are .dds only; a NIF embeds the source name (.psd/.tga), looked up here under the same base name as
        // .dds. Observed in the data, not cited: no client code that maps a NIF texture name to .dds was found (the Gamebryo
        // NiSourceTexture and file-system sources are not in the decomp; textureutil.cpp GetImageConverter disables the NIF
        // image reader); the only extension swap found is Scaleform's UI image loader (sfr_gfx_02e.cpp).
        if (entry == null && !fileName.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
        {
            var dds = System.IO.Path.ChangeExtension(fileName, ".dds");
            foreach (var a in archives)
                if ((entry = packs.FindByFileName(a, dds)) != null) { archive = a; break; }
        }
        return (archive, entry);
    }

    /// <summary>A texture by its entry in an archive, folder and all (an emotion's texture animation names its frames by
    /// path, CTextureAnimationData::GetBaseTexturePath); null when the archive lacks it.</summary>
    public Texture2D TextureEntry(string archive, string entry)
    {
        if (string.IsNullOrEmpty(entry) || !packs.Exists(archive, entry)) return null;
        keep?.Use("tex:" + entry);
        return Dds(archive, entry);
    }

    /// <summary>The entry decoded by its content: a .dds, or a PNG (the restore data's Effect archive keeps 7 .png textures,
    /// fxt_fire_4x2_blue.png among them, with no .dds of the same name; observed in the data, the engine's texture reader is
    /// not in the decomp).</summary>
    Texture2D Dds(string archive, string entry)
    {
        string key = TextureKey(archive, entry);
        return NifCache.Texture(packs, key, NifCache.CacheClass.DependTime, () =>
        {
            // the decoded pixels let go once the texture has them (the texture keeps no reference to its image); pixels a
            // worker decoded for it (Stage) are taken in place of a read and decode here
            if (!staged.Remove(key, out var img)) { img = Decode(archive, entry); Decodes++; DecodedKeys?.Add(key); }
            SpawnCost.Enter(SpawnCost.Part.Texture);
            Texture2D made = img == null ? null : TextureOf(img);
            SpawnCost.Leave();
            return made;
        });
    }

    /// <summary>The <see cref="NifCache"/> key of a texture entry.</summary>
    internal static string TextureKey(string archive, string entry) => (archive + "/" + entry).ToLowerInvariant();

    /// <summary>The texture files this builder read and decoded on the main thread (a texture or flipbook frame with no staged pixels).</summary>
    internal int Decodes;
    /// <summary>When set (tests), the keys of those main-thread decodes.</summary>
    internal List<string> DecodedKeys;

    /// <summary>Texture pixels a worker decoded (<see cref="DecodeOffThread"/>) by their <see cref="TextureKey"/>, waiting for
    /// the main thread's first <see cref="Texture"/> of them: that makes only the texture from them.</summary>
    readonly Dictionary<string, Image> staged = new();
    /// <summary>How many staged pixels wait for their texture (tests).</summary>
    internal int StagedCount => staged.Count;

    /// <summary>Hands pixels a worker decoded to the next load of their texture (main thread).</summary>
    internal void Stage(string key, Image img)
    {
        if (staged.Remove(key, out var old)) old.Dispose();
        staged[key] = img;
    }

    /// <summary>Takes back the staged pixels of <paramref name="key"/> no load took (null when one took them).</summary>
    internal Image Unstage(string key) => staged.Remove(key, out var img) ? img : null;

    /// <summary>Lets go of the staged pixels no load took (their texture was in the cache already).</summary>
    internal void DropStaged()
    {
        foreach (var img in staged.Values) img.Dispose();
        staged.Clear();
    }

    /// <summary>Lets go of the staged pixels of <paramref name="keys"/> no load took (the others stay for their own owner); the
    /// count let go.</summary>
    internal int DropStaged(IEnumerable<string> keys)
    {
        int n = 0;
        foreach (var k in keys) if (staged.Remove(k, out var img)) { img.Dispose(); n++; }
        return n;
    }

    /// <summary>Texture entries a worker reads and decodes for <see cref="TextureEntryLoaded"/>, by their
    /// <see cref="TextureKey"/> (main thread).</summary>
    readonly Dictionary<string, System.Threading.Tasks.Task<Image>> preloads = new();
    /// <summary>How many texture entries <see cref="TextureEntryLoaded"/> handed to a worker (tests).</summary>
    internal int Preloads;

    /// <summary>
    /// Whether a texture entry's texture is loaded (Unk_TextureFrame::AreTexturesLoaded, textureanimationdata.cpp:239-250):
    /// in the texture cache, or its worker's pixels done, made into the texture here (main thread). One that is not starts
    /// its read and decode on a worker (PreloadTextures, :477-482), so an actor that waits for its frames does not read them
    /// on the main thread when it shows them. An entry the archive lacks, or one the worker failed on (the main thread's
    /// <see cref="TextureEntry"/> reads it then, and warns), counts as loaded.
    /// </summary>
    internal bool TextureEntryLoaded(string archive, string entry, string key)
    {
        if (NifCache.HasTexture(packs, key) || staged.ContainsKey(key)) return true;
        if (preloads.TryGetValue(key, out var task))
        {
            if (!task.IsCompleted) return false;
            preloads.Remove(key);
            if (task.IsCompletedSuccessfully && task.Result is { } img) Stage(key, img);
            TextureEntry(archive, entry);
            return true;
        }
        if (string.IsNullOrEmpty(entry) || !packs.Exists(archive, entry)) return true;
        if (preloads.Count >= PreloadSweepAt) SweepPreloads();
        preloads[key] = System.Threading.Tasks.Task.Run(() => DecodeOffThread(archive, entry, true));
        Preloads++;
        return false;
    }

    /// <summary>The preloads kept before the done ones nobody asked for again are let go (<see cref="SweepPreloads"/>; tests
    /// lower it).</summary>
    internal int PreloadSweepAt = 64;
    /// <summary>The preloads held: (all, done) (tests).</summary>
    internal (int Held, int Done) PreloadsHeld
    {
        get { int d = 0; foreach (var t in preloads.Values) if (t.IsCompleted) d++; return (preloads.Count, d); }
    }
    readonly List<string> sweptKeys = new();

    /// <summary>Lets go of the done preloads: an actor waiting for its frames asks again within its wait and takes them, so a
    /// done one still here belongs to an actor that left (or stopped its emotion) before then; its pixels would stay held.
    /// One that is asked for again after this starts its worker again.</summary>
    void SweepPreloads()
    {
        foreach (var (k, t) in preloads) if (t.IsCompleted) sweptKeys.Add(k);
        foreach (var k in sweptKeys)
        {
            if (preloads.Remove(k, out var t) && t.IsCompletedSuccessfully) t.Result?.Dispose();
        }
        sweptKeys.Clear();
    }

    /// <summary>
    /// The field left: its actors' preloads are let go, so none waits for the next sweep (<see cref="PreloadSweepAt"/>) holding
    /// its pixels: a done one's now, one still decoding as its worker ends (under <see cref="EngineCalls.Gate"/> as the worker
    /// made them, unless the quit closed it: the engine frees them then). Once per field leave, no frame cost; an actor of the
    /// next field asks again and starts its worker again.
    /// </summary>
    internal void DropPreloads()
    {
        foreach (var t in preloads.Values)
        {
            if (!t.IsCompleted)
                t.ContinueWith(static t =>
                {
                    lock (EngineCalls.Gate)
                    {
                        if (EngineCalls.Closed || !t.IsCompletedSuccessfully || t.Result is not { } img) return;
                        img.Dispose();
                        System.Threading.Interlocked.Increment(ref PreloadsLetGo);
                    }
                }, System.Threading.Tasks.TaskContinuationOptions.ExecuteSynchronously);
            else if (t.IsCompletedSuccessfully && t.Result is { } img) { img.Dispose(); System.Threading.Interlocked.Increment(ref PreloadsLetGo); }
        }
        preloads.Clear();
    }

    /// <summary>Preload pixels let go by <see cref="DropPreloads"/>, at once or as their worker ended (tests).</summary>
    internal static int PreloadsLetGo;

    /// <summary>The archive entry of a NIF's texture name, for a worker: <see cref="Texture"/>'s lookup without its warning
    /// (the main thread's load of the name warns); PackSet's lookups take its lock.</summary>
    internal (string Archive, string Entry) FindQuiet(string fileName) => FindTexture(fileName, false, null);

    /// <summary>A NIF texture name's pixels decoded on a worker (<see cref="FindQuiet"/> then <see cref="DecodeOffThread"/>);
    /// null when the packs do not hold it.</summary>
    internal Image DecodeQuiet(string fileName) =>
        FindQuiet(fileName) is { Entry: not null } at ? DecodeOffThread(at.Archive, at.Entry) : null;

    /// <summary>A texture entry's pixels decoded on a worker, as <see cref="Dds"/> decodes them: the read off the gate, the
    /// Image built under <see cref="EngineCalls.Gate"/> while the quit has not closed it (null then, or when it fails).
    /// <paramref name="texture"/>: the pixels are drawn as a texture of their own (not a flipbook's frame); with
    /// <see cref="NativeMeshes.On"/> the worker then makes that texture too and <see cref="Dds"/> finds it made.</summary>
    internal Image DecodeOffThread(string archive, string entry, bool texture = false)
    {
        var bytes = packs.ReadRented(archive, entry, out int length, out bool rented);
        try
        {
            if (!NativeMeshes.On) { lock (EngineCalls.Gate) return EngineCalls.Closed ? null : Decode(bytes.AsSpan(0, length), entry); }
            if (!EngineCalls.Enter()) return null;
            try
            {
                var img = Decode(bytes.AsSpan(0, length), entry);
                if (img != null && texture) uploaded.AddOrUpdate(img, ImageTexture.CreateFromImage(img));
                return img;
            }
            finally { EngineCalls.Leave(); }
        }
        finally { if (rented) PackSet.Return(bytes); }
    }

    /// <summary>The textures workers made of the pixels they decoded (<see cref="DecodeOffThread"/>), for as long as the pixels wait.</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Image, ImageTexture> uploaded = new();

    /// <summary>The texture of decoded pixels, which are let go: the one a worker made of them already, or a new one.</summary>
    static ImageTexture TextureOf(Image img)
    {
        using (img)
            return uploaded.TryGetValue(img, out var made) && uploaded.Remove(img) ? made : ImageTexture.CreateFromImage(img);
    }

    Image Decode(string archive, string entry)
    {
        var bytes = packs.ReadRented(archive, entry, out int length, out bool rented);
        try { return Decode(bytes.AsSpan(0, length), entry); }
        finally { if (rented) PackSet.Return(bytes); }
    }

    /// <summary>The texture file's pixels; the bytes are a read buffer the caller drops after (the DDS header fix is made in it).</summary>
    static Image Decode(Span<byte> bytes, string entry)
    {
        var img = new Image();
        // a header Godot's reader refuses yet the client's takes (an unflagged linear size: textures/effect/none002.dds)
        // goes over with that field cleared (PackedBytes.LoadTexture)
        // an image that loads empty comes back as FileCorrupt (PackedBytes.LoadTexture): null here, so no empty image reaches
        // ImageTexture.CreateFromImage
        var err = PackedBytes.LoadTexture(img, bytes);
        if (err == Error.Ok) return img;
        bool first;
        lock (warnedTextures) first = warnedTextures.Add(entry);
        if (first) EngineCalls.Warn($"texture {entry}: {err}");
        img.Dispose();
        return null;
    }

    /// <summary>The texture entries that failed to decode, each warned once (a model's preload and its build both decode).</summary>
    static readonly HashSet<string> warnedTextures = new(StringComparer.Ordinal);

    /// <summary>The node name <see cref="Build"/> gives mesh <paramref name="m"/>'s MeshInstance3D: its nif name with each
    /// character a node name cannot hold (. : @ / " %, the exporter's "Editable Poly@#3") made '_', as the engine's own
    /// node naming does, so that <see cref="MeshNodePath"/> names the node.</summary>
    public static string MeshNodeName(ModelMesh m)
    {
        string n = m.Name;
        if (n.AsSpan().IndexOfAny(".:@/\"%") < 0) return n;
        var c = n.ToCharArray();
        for (int i = 0; i < c.Length; i++) if (".:@/\"%".IndexOf(c[i]) >= 0) c[i] = '_';
        return new string(c);
    }

    /// <summary>The path from the model node to the MeshInstance3D <see cref="Build"/> makes for mesh <paramref name="m"/>.</summary>
    public static string MeshNodePath(ModelData md, ModelMesh m)
    {
        string name = MeshNodeName(m);
        return !m.Skinned && m.ParentBone >= 0 ? $"{SkeletonName}/{name}_attach/{name}" : $"{SkeletonName}/{name}";
    }

    /// <summary>The value track property of the material alpha a sequence drives (character_lit's seq_alpha).</summary>
    public const string SeqAlphaProperty = "instance_shader_parameters/seq_alpha";
    /// <summary>The value track properties of the texture index a sequence's flip evaluator picks on the base and the glow map
    /// (character_lit's and field_glow's seq_flip_base, seq_flip_glow).</summary>
    public const string SeqFlipBaseProperty = "instance_shader_parameters/seq_flip_base", SeqFlipGlowProperty = "instance_shader_parameters/seq_flip_glow";

    /// <summary>NiFlipController::UpdateValue's index (NiFlipController.cpp:156-165): the value plus 0.01 as an unsigned int,
    /// the last source past the end.</summary>
    public static int FlipIndex(double value, int count)
    {
        uint i = unchecked((uint)(int)((float)value + 0.01f));
        return i >= (uint)count ? count - 1 : (int)i;
    }

    /// <summary>The steps <see cref="BuildAnimation"/> reads a flip evaluator at to find where its index changes: 1/600 s, so
    /// a key lands within 2 ms of the evaluator's own (the flip keys are steps, 0.05 s apart on the firepots).</summary>
    const double FlipStep = 1.0 / 600.0;

    /// <summary>An empty clip of kf <paramref name="kf"/>'s length that runs by its cycle type (<see cref="ClipCache.LoopMode"/>):
    /// the one place a clip's loop mode is written; every clip built from a kf (a body's sequence, a worn item's own
    /// controllers) starts here and its mode is never written again.</summary>
    public static Animation NewClip(KfAnimation kf) => new() { Length = (float)kf.Duration, LoopMode = ClipCache.LoopMode(kf.Cycle) };

    /// <summary>Samples a KF sequence into a Godot animation on the model's skeleton bones, and the material
    /// alpha it drives (<see cref="KfAnimation.MaterialAlpha"/>) as a value track on each mesh of that name.
    /// <paramref name="bones"/> false: the alpha tracks only, no bone is sampled (a baked body: the bake draws the pose).
    /// The clip runs by the kf's cycle type (<see cref="ClipCache.LoopMode"/>), set here and never written again.</summary>
    public static Animation BuildAnimation(KfAnimation kf, ModelData md, double fps = 30.0, bool bones = true)
    {
        var anim = NewClip(kf);
        int nfr = FrameCount(kf, fps);
        var bad = new bool[nfr];
        // one set of sample arrays for the clip, each channel's keys inserted before the next channel overwrites them
        var into = bones ? new ChannelKeys(new Vector3[nfr], new Quaternion[nfr], new Vector3[nfr]) : default;
        if (bones)
            foreach (var (node, ch) in kf.Channels)
            {
                int bone = md.BoneIndex(node);
                if (bone < 0) continue;
                // the engine copies the path into each track: the wrapper is let go here, not left to the finalizer
                // (one per bone of every clip built, 63 for a pc body's sequence)
                using var path = new NodePath($"{SkeletonName}:{md.Bones[bone].SkeletonName}");
                var k = SampleChannel(kf, md, ch, bone, nfr, bad, into);
                if (k.Position is { } pv)
                {
                    int keys = Same(pv) ? 1 : nfr;
                    int tr = anim.AddTrack(Animation.TrackType.Position3D);
                    anim.TrackSetPath(tr, path);
                    for (int f = 0; f < keys; f++) anim.PositionTrackInsertKey(tr, kf.Duration * f / (nfr - 1), pv[f]);
                }
                if (k.Rotation is { } rv)
                {
                    int keys = Same(rv) ? 1 : nfr;
                    int tr = anim.AddTrack(Animation.TrackType.Rotation3D);
                    anim.TrackSetPath(tr, path);
                    for (int f = 0; f < keys; f++) anim.RotationTrackInsertKey(tr, kf.Duration * f / (nfr - 1), rv[f]);
                }
                if (k.Scale is { } sv)
                {
                    int keys = Same(sv) ? 1 : nfr;
                    int tr = anim.AddTrack(Animation.TrackType.Scale3D);
                    anim.TrackSetPath(tr, path);
                    for (int f = 0; f < keys; f++) anim.ScaleTrackInsertKey(tr, kf.Duration * f / (nfr - 1), sv[f]);
                }
            }
        AddMaterialTracks(anim, kf, md, nfr);
        return anim;
    }

    // bake-form: begin
    /// <summary>The frames <see cref="BuildAnimation"/> samples a sequence at: every 1/fps over its duration, both ends included.</summary>
    public static int FrameCount(KfAnimation kf, double fps = 30.0) => Math.Max(2, (int)Math.Round(kf.Duration * fps) + 1);

    /// <summary>A channel's values at the <see cref="FrameCount"/> frames; null for a part the channel has no track for.</summary>
    public readonly record struct ChannelKeys(Vector3[] Position, Quaternion[] Rotation, Vector3[] Scale);

    /// <summary>
    /// One channel's values at each frame, as <see cref="BuildAnimation"/> keys them (AnimBake reads the same).
    /// A frame where the channel's translation, rotation or scale is not finite: some kf keys are NaN (the scale of
    /// npc 02010040's Bottle_Point01 in its talk, of 21803600's Point04 in its idle, the whole of the seesaw's
    /// Apple_Point01). The client's node then has a NaN world transform and what hangs from it, rigid or skinned, has
    /// NaN vertices, drawn as nothing. A NaN pose here would reach the renderer as a NaN skeleton or attachment box and
    /// a NaN transparent sort depth (Godot's "bad comparison function"); the frame instead takes the node's rest
    /// translation and rotation and a zero scale, which draws the same nothing with finite numbers.
    /// </summary>
    /// <param name="bad">scratch, <paramref name="nfr"/> long</param>
    /// <param name="into">arrays <paramref name="nfr"/> long the values are written to instead of new ones (the result then
    /// holds them, valid until the next call with them); default: new arrays</param>
    public static ChannelKeys SampleChannel(KfAnimation kf, ModelData md, KfChannel ch, int bone, int nfr, bool[] bad, ChannelKeys into = default)
    {
        bool anyBad = false;
        for (int f = 0; f < nfr; f++)
        {
            double t = kf.Duration * f / (nfr - 1);
            bool ok = ch.S == null || double.IsFinite(ch.S(t));
            if (ok && ch.T != null) { var v = ch.T(t); ok = double.IsFinite(v.X + v.Y + v.Z); }
            if (ok && ch.R != null) { var q = ch.R(t); ok = double.IsFinite(q.X + q.Y + q.Z + q.W); }
            bad[f] = !ok; anyBad |= !ok;
        }
        var rest = anyBad ? ToGodot(md.Bones[bone].Rest) : Transform3D.Identity;
        Vector3[] pos = null, scale = null;
        Quaternion[] rot = null;
        if (ch.T != null)
        {
            pos = into.Position ?? new Vector3[nfr];
            for (int f = 0; f < nfr; f++)
            {
                var v = ch.T(kf.Duration * f / (nfr - 1));
                pos[f] = bad[f] ? rest.Origin : new Vector3((float)v.X, (float)v.Y, (float)v.Z);
            }
        }
        if (ch.R != null)
        {
            rot = into.Rotation ?? new Quaternion[nfr];
            for (int f = 0; f < nfr; f++)
            {
                var q = bad[f] ? rest.Basis.Orthonormalized().GetRotationQuaternion() : ToGodot(ch.R(kf.Duration * f / (nfr - 1)));
                if (f > 0 && rot[f - 1].Dot(q) < 0) q = -q;
                rot[f] = q;
            }
        }
        if (ch.S != null || anyBad)
        {
            float restS = (float)md.Bones[bone].Rest.S;
            scale = into.Scale ?? new Vector3[nfr];
            for (int f = 0; f < nfr; f++)
            {
                float sc = bad[f] ? 0f : ch.S != null ? (float)ch.S(kf.Duration * f / (nfr - 1)) : restS;
                scale[f] = new Vector3(sc, sc, sc);
            }
        }
        return new ChannelKeys(pos, rot, scale);
    }
    // bake-form: end

    /// <summary>Every frame's sample bit-equal to the first: the track then holds one key, which the mixer samples as that
    /// value at every time, so the pose is the same and the per-frame key search over a whole clip of copies is gone.</summary>
    static bool Same<T>(T[] vals) where T : struct, IEquatable<T>
    {
        for (int f = 1; f < vals.Length; f++) if (!vals[f].Equals(vals[0])) return false;
        return true;
    }
}
