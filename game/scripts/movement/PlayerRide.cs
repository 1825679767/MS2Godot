using System.Xml.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;
using Ms2.Formats.Text;
using Ms2.Formats.World;

namespace Ms2Godot;

/// <summary>
/// A mount (the client's Ridee, a PCBase actor of its own): the riding row, the Npc pack model named by its kfm, and the
/// action table (pcactiondata group 0 with the "override Ridee" group 1001 on top).
/// </summary>
public sealed partial class Mount
{
    public const string NpcArchive = "Resource/Model/Npc";
    public RideData Data;
    public Node3D Visual;
    public AnimationPlayer Anim;
    public Skeleton3D Skeleton;
    public int SeatBone = -1;
    /// <summary>The rideBone names one of the ridee's effect dummies rather than a model node (<see cref="SeatWorld"/>).</summary>
    public bool SeatDummy;
    /// <summary>Ridee m_nIdleFx: the row's loopEffect kept at the mount while it is in (ridee.cpp:527-534, :402-406).</summary>
    public readonly Ms2.Ui.RideeLoopEffect LoopFx = new();

    /// <summary>The ridee's hide reasons (its PCBase m_unk_c08, a bitset): reason 1, the field's HideMyPC, from the property's
    /// apply (fieldpropertycli.cpp:146-155) or from the rider getting on while it has it (PCBase::vfunc_120,
    /// pcbase.cpp:3334-3335); reason 3, its own buff list's alpha 0 (FUN_140972770, additionalcli_2.cpp:1019-1041).</summary>
    int hideReasons;

    /// <summary>The hide reason the ridee's own buff list sets (AddHideReason(3)).</summary>
    public const int BuffHideReason = 3;

    /// <summary>Any hide reason is set: the ridee's body and its shadow are hidden.</summary>
    public bool Hidden => hideReasons != 0;

    /// <summary>PCBase::AddHideReason(1) / RemoveHideReason(1) on the ridee (<see cref="SetHideReason"/>).</summary>
    public void SetHidden(bool on) => SetHideReason(1, on);

    /// <summary>PCBase::AddHideReason / RemoveHideReason on the ridee (pcbase.cpp:1154-1186): nothing when the bit already is
    /// so, else ApplyHideReasons (:1188-1203): its body hidden and its simple shadow off while any reason is set, or both back.</summary>
    public void SetHideReason(int reason, bool on)
    {
        int bit = 1 << reason, next = on ? hideReasons | bit : hideReasons & ~bit;
        if (next == hideReasons) return;
        hideReasons = next;
        SetShown(next == 0);
        if (Visual != null) FieldShadows.SetShadowVisible(Visual, next == 0);
    }

    /// <summary>GameObject::FUN_14123c660 of the ridee, negated: the last of its own and its rider's vfunc_23.</summary>
    public bool Shown { get; private set; } = true;

    /// <summary>GameObject::vfunc_23(!shown) on the ridee, from its own reasons or passed on by its rider (PCBase::vfunc_23,
    /// pcbase.cpp:1052-1057); the last call holds. The shadow under the visual goes with it.</summary>
    public void SetShown(bool shown)
    {
        Shown = shown;
        if (Visual != null) Visual.Visible = shown;
    }

    /// <summary>The ridee's SetScaleAC: the row's scale it is built at (ridee.cpp:434).</summary>
    public float BaseScale = 1f;
    /// <summary>GetScale / GetScaleAC: the ratio its own buff list's scale multiplier eases (PCBase::vfunc_52).</summary>
    public float BuffRatio { get; private set; } = 1f;
    /// <summary>GameObject::GetScale (m_fScaleA4) of the ridee: what its body is drawn at and its collision box is posed at.</summary>
    public float BodyScale => BaseScale * BuffRatio;

    /// <summary>PCBase::vfunc_52 (pcbase.cpp:1061-1081) on the ridee: its scale ratio eases toward its own buff list's
    /// multiplier (<see cref="BuffScale"/>) and the body is SetScale(ratio * ScaleAC).</summary>
    public void SetBuffScale(float multiplier, float dt)
    {
        if (BuffRatio == multiplier) return;
        BuffRatio = Ms2.Ui.Skills.BuffScale.Ease(BuffRatio, multiplier, dt);
        if (Visual != null && GodotObject.IsInstanceValid(Visual))
            Visual.Scale = Vector3.One * BodyScale;
    }
    Node3D model;
    public string Current = "";
    Dictionary<string, string> actions = NoActions;
    static readonly Dictionary<string, string> NoActions = new();
    static PackSet actionsPacks;
    static Dictionary<string, string> actionsCache;

    /// <summary>pcactiondata.xml groups 0 and 1001 (the same for every mount), parsed once per pack set.</summary>
    static Dictionary<string, string> Actions(PackSet packs)
    {
        if (actionsCache != null && ReferenceEquals(actionsPacks, packs)) return actionsCache;
        var a = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var x = PackXml.Parse(packs.Read("Xml", "table/pcactiondata.xml"));
        foreach (var gid in new[] { "0", "1001" })
            foreach (var v in x.Root?.Elements("group").FirstOrDefault(g => (string)g.Attribute("groupID") == gid)?.Elements("v") ?? Enumerable.Empty<XElement>())
                a[(string)v.Attribute("type")] = ((string)v.Attribute("names") ?? "").Split(',')[0].Trim();
        actionsPacks = packs;
        return actionsCache = a;
    }
    KfmFile kfm;
    string folder, kfmEntry, archive = NpcArchive;
    /// <summary>The mount's kfm entry in its archive (null for a bare mount with no model).</summary>
    public string KfmEntry => kfmEntry;

    /// <summary>
    /// The archives a model asset is looked up in by its file name, in this order. The client's asset locator resolves the
    /// urn by name over the whole Resource tree (its index is not read); the mounts' kfms are in Npc but for one in Map
    /// (99920104, the royal city cat wheel), and the object mounts' nifs are in Map, Npc or Effect. The order is the
    /// port's: a name in two archives takes Npc's.
    /// </summary>
    public static readonly string[] ModelArchives = { NpcArchive, "Resource/Model/Map", "Resource/Model/Item", "Resource/Model/Effect" };

    /// <summary>The (archive, entry) of a model file by its lower-case file name, or (null, null).</summary>
    public static (string Archive, string Entry) FindModel(PackSet packs, string fileName)
    {
        foreach (var a in ModelArchives)
            if (packs.FindByFileName(a, fileName) is { } e) return (a, e);
        return (null, null);
    }

    /// <summary>The nif a mount's KFM names, from the KFM's folder (<see cref="KfmFile.Resolve"/>); ".nif" added when it has none.</summary>
    static string KfmNif(string kfmEntry, KfmFile kfm)
    {
        string nif = KfmFile.Resolve(kfmEntry, kfm.Nif);
        return nif.EndsWith(".nif") ? nif : nif + ".nif";
    }

    static string NifFileName(string nif)
    {
        nif = Path.GetFileName(nif.Replace('\\', '/')).ToLowerInvariant();
        return nif.EndsWith(".nif") ? nif : nif + ".nif";
    }
    PackSet packs;
    ModelBuilder mb;
    ModelData md;
    Model shared;

    /// <summary>
    /// What every mount of one model shares and nothing writes after it is made: its kfm, its parsed nif, its built meshes and
    /// the clips of the sequences played so far. Kept in the process's model cache (<see cref="NifCache"/>, class 5: gone once
    /// unused for the lifetime, or since the field before), so a second rider, or one who comes back, reads no file.
    /// </summary>
    internal sealed class Model
    {
        public NifSpec Spec;
        public KfmFile Kfm;
        public ModelData Md;
        public readonly BuilderMeshes Meshes = new();
        /// <summary>The clips by "kfm entry/key", as <see cref="KeyCache"/>.</summary>
        public readonly Dictionary<string, Animation> Clips = new(StringComparer.Ordinal);
        /// <summary>The sequences a worker sampled (<see cref="ReadOff"/>) that no mount has played yet, by the same key.</summary>
        public readonly Dictionary<string, ModelBuilder.ClipSamples> Sampled = new(StringComparer.Ordinal);
    }

    /// <summary>Mount models read (a miss of the cache); read by the checks.</summary>
    public static int ModelsRead;

    /// <summary>The model's shared parts, read on a miss: by its kfm, or by its nif for a mount with none. A builder that keeps its
    /// own models (a dialog's) reads through its own cache.</summary>
    static Model ModelOf(PackSet packs, ModelBuilder mb, string archive, string kfmEntry, string nifEntry)
    {
        Model Read()
        {
            ModelsRead++;
            var kfm = kfmEntry == null ? null : KfmFile.Load(packs, archive, kfmEntry);
            return new Model { Spec = mb.Spec, Kfm = kfm, Md = mb.LoadModel(archive, kfm == null ? nifEntry : KfmNif(kfmEntry, kfm)) };
        }
        if (mb.Keeps) return Read();
        var m = NifCache.Model(packs, ModelKey(archive, kfmEntry, nifEntry), NifCache.CacheClass.DependTime, null, Read);
        return m.Spec == mb.Spec ? m : Read();
    }

    /// <summary>The built model of <paramref name="s"/> for a mount: its nodes its own, its meshes the shared ones.</summary>
    static Node3D BuildVisual(ModelBuilder mb, Model s) => mb.Keeps ? mb.Build(s.Md, "Mount") : mb.Build(s.Md, "Mount", s.Meshes.For(mb));

    /// <summary>The loaded NIF model data, for resolving the mount's UGC look mesh (CUgcManager::FUN_141887810).</summary>
    public ModelData ModelData => md;

    /// <summary>
    /// CUgcManager::FUN_141887810 (@0x141887810, ugcmanager_4.cpp:2244-2274) and ApplyTextureToRidee (@0x141887160,
    /// :2179-2205): sets the downloaded UGC texture as decal map 0 on the mount's cubeTextureName mesh
    /// (FindMeshByName -&gt; FUN_1414232f0, <see cref="World.CubeLookDraw"/>). Keeps the base template texture when the
    /// mesh name is empty, the texture is missing, or the model lacks that mesh.
    /// </summary>
    public bool ApplyUgcLook(string uccMesh, Texture2D tex)
    {
        if (Visual == null || !GodotObject.IsInstanceValid(Visual) || md == null || string.IsNullOrEmpty(uccMesh) || tex == null) return false;
        var target = World.CubeLookDraw.TargetIn(Visual, md, uccMesh);
        return target != null && World.CubeLookDraw.Apply(target, tex);
    }

    /// <summary>
    /// Ridee::FUN_1417043a0 (ridee.cpp:411-445): the row's model for a rider of <paramref name="gender"/>
    /// (CRideeData::GetKfmName: kfm2 for gender 0 when the row has one; a rider that is not a PC passes 1). A row with a kfm
    /// is the asset "urn:gamebryo-animation:" + kfm, the kfm's own nif (the row's nif is not read then); one without is
    /// "urn:gamebryo-scenegraph:" + nif as an "MS2PropCollide" (the object mounts: no kfm, no sequences). The asset is found
    /// by name (<see cref="FindModel"/>); neither name gives no ridee (the client returns 0).
    /// </summary>
    public static Mount Load(PackSet packs, ModelBuilder mb, int rideId, int gender = 1)
    {
        var d = RideData.Load(packs, rideId);
        var m = new Mount { Data = d, packs = packs, mb = mb };
        var (nifArchive, kfmEntry, nifEntry) = FilesOf(packs, d, gender);
        if (kfmEntry != null)
        {
            (m.archive, m.kfmEntry) = (nifArchive, kfmEntry);
            m.folder = kfmEntry[..kfmEntry.LastIndexOf('/')];
        }
        mb.TextureArchives = Searching(mb.TextureArchives, nifArchive);
        if (!mb.Keeps) modelKeys.GetOrCreateValue(packs)[(rideId, gender)] = ModelKey(nifArchive, kfmEntry, nifEntry);
        m.shared = ModelOf(packs, mb, nifArchive, m.kfmEntry, nifEntry);
        m.kfm = m.shared.Kfm;
        m.md = m.shared.Md;
        if (m.kfm != null) nifEntry = KfmNif(m.kfmEntry, m.kfm);
        m.Visual = BuildVisual(mb, m.shared);
        m.BaseScale = d.Scale;
        m.Visual.Scale = Vector3.One * d.Scale;
        m.Anim = m.Visual.GetNode<AnimationPlayer>("Model/AnimationPlayer");
        FreeControllers.PlayOn(m.Visual, packs, mb.Spec, nifArchive, m.folder, nifEntry, m.kfm, m.md);   // the ugc jaguar's objects on their paths
        m.Skeleton = m.Visual.GetNode<Skeleton3D>($"Model/{ModelBuilder.SkeletonName}");
        m.SeatBone = string.IsNullOrEmpty(d.RideBone) ? -1 : ModelBuilder.FindBone(m.Skeleton, d.RideBone);
        m.model = m.Visual.GetNodeOrNull<Node3D>("Model");
        m.SeatDummy = m.SeatBone < 0 && !string.IsNullOrEmpty(d.RideBone) && EffectDummyTable.Find(d.EffectDummies, d.RideBone) != null;

        m.actions = Actions(packs);
        return m;
    }

    /// <summary>The row's model files: its kfm for the gender, or its nif when it names no kfm (the other is null).</summary>
    static (string Archive, string KfmEntry, string NifEntry) FilesOf(PackSet packs, RideData d, int gender)
    {
        string kfmName = d.KfmFor(gender);
        if (!string.IsNullOrEmpty(kfmName))
        {
            var (archive, entry) = FindModel(packs, kfmName.ToLowerInvariant() + ".kfm");
            return entry != null ? (archive, entry, null) : throw new FileNotFoundException($"riding {d.Id}: kfm {kfmName} not in the model packs");
        }
        if (!string.IsNullOrEmpty(d.Nif))
        {
            var (archive, entry) = FindModel(packs, NifFileName(d.Nif));
            return entry != null ? (archive, null, entry) : throw new FileNotFoundException($"riding {d.Id}: nif {d.Nif} not in the model packs");
        }
        throw new InvalidDataException($"riding {d.Id}: no kfm and no nif");
    }

    /// <summary>The texture archives with a model's own pack searched first, when they lack it.</summary>
    static string[] Searching(string[] archives, string archive) => archives.Contains(archive) ? archives : archives.Prepend(archive).ToArray();

    /// <summary>
    /// A kfm model with no riding row (<see cref="Data"/> null), as the pet preview's npc model: the kfm found in the model
    /// packs (npc first), its nif beside it, built at <paramref name="scale"/>, with its sequences for <see cref="PlaySequence"/>.
    /// Only the sequence calls work on it; the seat and effect calls need a riding row.
    /// </summary>
    public static Mount LoadKfm(PackSet packs, ModelBuilder mb, string kfmName, float scale)
    {
        if (string.IsNullOrEmpty(kfmName)) throw new InvalidDataException("no kfm");
        var m = new Mount { packs = packs, mb = mb };
        (m.archive, m.kfmEntry) = FindModel(packs, kfmName.ToLowerInvariant() + ".kfm");
        if (m.kfmEntry == null) throw new FileNotFoundException($"kfm {kfmName} not in the model packs");
        m.folder = m.kfmEntry[..m.kfmEntry.LastIndexOf('/')];
        mb.TextureArchives = Searching(mb.TextureArchives, m.archive);
        m.shared = ModelOf(packs, mb, m.archive, m.kfmEntry, null);
        m.kfm = m.shared.Kfm;
        m.md = m.shared.Md;
        string nifEntry = KfmNif(m.kfmEntry, m.kfm);
        m.Visual = BuildVisual(mb, m.shared);
        m.BaseScale = scale;
        m.Visual.Scale = Vector3.One * scale;
        m.Anim = m.Visual.GetNode<AnimationPlayer>("Model/AnimationPlayer");   // perf-ok: once per model load
        FreeControllers.PlayOn(m.Visual, packs, mb.Spec, m.archive, m.folder, nifEntry, m.kfm, m.md);
        m.Skeleton = m.Visual.GetNode<Skeleton3D>($"Model/{ModelBuilder.SkeletonName}");
        m.model = m.Visual.GetNodeOrNull<Node3D>("Model");   // perf-ok: once per model load
        m.actions = Actions(packs);
        return m;
    }

    readonly Dictionary<string, StringName> animNames = new(StringComparer.Ordinal);
    StringName AnimName(string key) => animNames.TryGetValue(key, out var sn) ? sn : animNames[key] = key;

    /// <summary>Plays the sequence of an action type (IDLE, WALK, RUN, WATER_SWIM, JUMP_UP, ...) when the mount's kfm has
    /// it, at <paramref name="speed"/>, by its kf's cycle type as every clip runs (<see cref="ClipCache"/>).</summary>
    public bool Play(string type, bool restart = false, float speed = 1f)
    {
        var key = Key(type);
        if (key == null) return false;
        bool same = key == Current;
        if (same && !restart) return false;
        Anim.Play(AnimName(key), 0.15, speed);
        Anim.SpeedScale = 1f;
        if (restart && same) Anim.Seek(0, true);
        Current = key;
        return true;
    }

    /// <summary>
    /// PCBase::PlayAnimation(name, speed, restart, false) on the ridee, as Ridee::vfunc_123 plays its idleXMotion /
    /// runXMotion and StateTriggerFollowNpc::vfunc_3 the npc's sequence (stateemotionidle.cpp:551-559): the kfm sequence
    /// of that name by its kf's own cycle type (<see cref="ClipCache"/>), not started again while it is the one playing
    /// unless <paramref name="restart"/> is set. False when the mount's kfm has no sequence of the name (nothing plays,
    /// as GetSequenceData finds none).
    /// </summary>
    public bool PlaySequence(string seq, bool restart = false, float speed = 1f)
    {
        var key = SequenceKey(seq);
        if (key == null) return false;
        bool same = key == Current;
        if (same && !restart) return true;
        Anim.Play(AnimName(key), 0.15, speed);
        Anim.SpeedScale = 1f;
        if (restart && same) Anim.Seek(0, true);
        Current = key;
        return true;
    }

    readonly Dictionary<string, string> typeKeys = new(StringComparer.Ordinal), seqKeys = new(StringComparer.Ordinal);

    /// <summary>The animation key of an action type's sequence, loaded on first use; null when the action table or the kfm
    /// lacks it. Remembered per type, so a repeat call allocates nothing.</summary>
    public string Key(string type)
    {
        if (type == null) return null;
        if (typeKeys.TryGetValue(type, out var k)) return k;
        k = actions.TryGetValue(type, out var seq) ? SequenceKey(seq) : null;
        typeKeys[type] = k;
        return k;
    }

    /// <summary>The animation key of a kfm sequence by name, loaded on first use; null when the kfm or the pack lacks it (or a
    /// bare mount has no model).</summary>
    public string SequenceKey(string seq)
    {
        if (string.IsNullOrEmpty(seq) || Anim == null || kfm == null) return null;
        if (seqKeys.TryGetValue(seq, out var k)) return k;
        k = LoadSequence(seq);
        seqKeys[seq] = k;
        if (k != null && KeyCache.TryGetValue(kfmEntry + "/" + k, out var keys)) textKeys[k] = keys;
        return k;
    }

    /// <summary>
    /// The text keys of a loaded sequence (by its animation key): the kf's own NiTextKeyExtraData keys, then those of the
    /// kfm's companion xml, unsorted (NiTextKeyExtraData::LoadBinary, NiTextKeyExtraData.cpp:69-72). The xml is
    /// &lt;kf dir&gt;&lt;studio name&gt;.xml, read by the client's installed reader FUN_1414a90c0 (ms2animationservice.cpp:349-405):
    /// the &lt;ms2&gt; root's first element named as the kf. Null for none. The ridee's PCBase::TextKeyEvent
    /// (pcbase.cpp:997-1008) plays their step keys, each checked every frame, so the order does not matter there.
    /// </summary>
    public List<(double time, string text)> TextKeys(string key) => key != null && textKeys.TryGetValue(key, out var l) ? l : null;

    /// <summary>The keys of a loaded sequence in time order (stable), for a cast on the mount (the ridee's StateSkill): its
    /// readers take the keys as the pc body's, which are kept in time order (ActionAnims.AddSequenceKeys). Made once per key.</summary>
    public List<(double time, string text)> CastKeys(string key)
    {
        if (key == null) return null;
        if (castKeys.TryGetValue(key, out var l)) return l;
        l = TextKeys(key) is { Count: > 1 } k ? k.OrderBy(x => x.time).ToList() : TextKeys(key);
        castKeys[key] = l;
        return l;
    }
    readonly Dictionary<string, List<(double time, string text)>> castKeys = new(StringComparer.Ordinal);

    /// <summary>GameObject m_unk_108 of the ridee: the height off the ground of the playing sequence <paramref name="key"/>
    /// (vfunc_43 from AnimationManager's play, animationmanager.cpp:267-269), 0 with none. Read once per sequence.</summary>
    public float SequenceLift(string key)
    {
        if (!ReferenceEquals(key, liftKey)) { liftKey = key; lift = Ms2.Ui.Skills.SkillHit.HeightFromGround(TextKeys(key)); }
        return lift;
    }
    string liftKey;
    float lift;

    /// <summary>The time of the first key named <paramref name="text"/> (case-insensitive) of a loaded sequence, -1 for none
    /// (StateSkill's FUN_141b6fe90 on the ridee's sequence, as <see cref="ActionAnims.TextKey"/> for the pc body).</summary>
    public float TextKeyTime(string key, string text)
    {
        if (CastKeys(key) is not { } keys) return -1;
        foreach (var (t, s) in keys)
            if (string.Equals(s, text, StringComparison.OrdinalIgnoreCase)) return (float)t;
        return -1;
    }

    /// <summary>A loaded sequence's length in seconds, 0 for none.</summary>
    public double Length(string key) =>
        key != null && Anim.GetAnimationLibrary("").GetAnimation(key) is { } a ? a.Length : 0;

    /// <summary>The ridee's own StateSkill m_strSequence (ridee.cpp:370, stateskill.cpp:2241, :2249), not the rider's.</summary>
    public readonly Ms2.Formats.World.CastSequenceMemory LastCastSequence = new();

    /// <summary>
    /// StateSkill::FUN_1417f0940 (stateskill.cpp:2206-2251) on the ridee: PlayAnimation of the cast's sequence at the
    /// state's speed on the mount's own model (a cast while riding runs the mount's StateSkill, PCBase::vfunc_59,
    /// pcbase.cpp:1107-1110), from its start when it is the one playing (the forced re-entry). <paramref name="key"/> is a
    /// loaded key (<see cref="SequenceKey"/>). <paramref name="forced"/>: the state's bNoBlend
    /// (<see cref="Ms2.Formats.World.SkillMotion.StartsForced"/>), a start with no blend from the mount's last sequence.
    /// </summary>
    public void PlayCast(string key, float speed, bool forced = false)
    {
        bool again = key == Current;
        Anim.Play(key, forced ? 0 : 0.15, speed);
        if (again) Anim.Seek(0, true);
        Anim.SpeedScale = 1f;
        Current = key;
    }
    readonly Dictionary<string, List<(double time, string text)>> textKeys = new(StringComparer.Ordinal);
    /// <summary>The text keys by "kfm entry/key", kept for every mount of the kfm: the keys are the kf's and the kfm's
    /// companion xml's, so two kfms in one folder that name a sequence alike do not share them.</summary>
    static readonly Dictionary<string, List<(double time, string text)>> KeyCache = new(StringComparer.Ordinal);
    static readonly Dictionary<string, Dictionary<string, List<(double, string)>>> XmlKeyCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The companion xml's keys by kf name: under the &lt;ms2&gt; root, the first element of each name, matched
    /// case-sensitively as TinyXML's FirstChildElement does in FUN_1414a90c0 (ms2animationservice.cpp:349-405), the
    /// reader the client installs (NiTextKeyExtraData::MS2SetTextKeyReader); keys without text skipped
    /// (<see cref="KfCompanionKeys.Parse"/>).</summary>
    Dictionary<string, List<(double, string)>> XmlKeys()
    {
        string x = KfCompanionKeys.XmlEntry(kfmEntry);
        if (XmlKeyCache.TryGetValue(x, out var map)) return map;
        return XmlKeyCache[x] = ReadXmlKeys(packs, archive, x);
    }

    static Dictionary<string, List<(double, string)>> ReadXmlKeys(PackSet packs, string archive, string x) =>
        packs.Exists(archive, x) ? KfCompanionKeys.Parse(PackXml.Parse(packs.Read(archive, x))) : new(StringComparer.Ordinal);

    string LoadSequence(string seq)
    {
        string key = seq.ToLowerInvariant();
        var lib = Anim.GetAnimationLibrary("");
        if (lib.HasAnimation(key)) return key;
        string clipKey = kfmEntry + "/" + key;
        if (shared.Clips.TryGetValue(clipKey, out var made)) { lib.AddAnimation(key, made); return key; }
        if (shared.Sampled.Remove(clipKey, out var sampled)) made = ClipCache.Build(sampled, md);
        else
        {
            if (ReadSequence(packs, mb.Spec, archive, kfmEntry, kfm, md, seq, XmlKeys()) is not { } s) return null;
            if (s.Keys.Count > 0) KeyCache[clipKey] = s.Keys;
            made = ClipCache.Build(s.Kf, md);
        }
        lib.AddAnimation(key, shared.Clips[clipKey] = made);
        return key;
    }

    /// <summary>A kfm sequence's kf on the model and its text keys (the kf's, then the companion xml's); null when the kfm or
    /// the pack lacks it. Any thread.</summary>
    static (KfAnimation Kf, List<(double time, string text)> Keys)? ReadSequence(PackSet packs, NifSpec spec, string archive, string kfmEntry,
        KfmFile kfm, ModelData md, string seq, Dictionary<string, List<(double, string)>> xmlKeys)
    {
        var s = kfm.ByName(seq);
        if (s == null) return null;
        string kfName = Path.GetFileName(s.KfPath.Replace('\\', '/'));
        string entry = $"{kfmEntry[..kfmEntry.LastIndexOf('/')]}/{kfName.ToLowerInvariant()}";
        if (!packs.Exists(archive, entry)) return null;
        var kf = KfAnimation.Read(spec, packs.Read(archive, entry), s.Name).On(md, kfm.Root);
        var keys = new List<(double time, string text)>(kf.TextKeys);
        // the kf's keys, then the xml's, unsorted (NiTextKeyExtraData.cpp:69-72); the xml element is named like the kf file
        if (xmlKeys.TryGetValue(Path.GetFileNameWithoutExtension(kfName), out var extra)) keys.AddRange(extra);
        return (kf, keys);
    }

    /// <summary>
    /// RideeInterpolator: the rider's transform (Godot space) on the seat bone. In the client's Z-up space the rotation is
    /// the bone's world rotation without its scale times EulerToMatrix(rideRotation), and the position is the bone's
    /// plus col0 * t.x - col1 * t.y + col2 * t.z of that rotation.
    /// </summary>
    public Transform3D Seat()
    {
        ClientSeat(SeatWorld(), Data.RideTranslation, Data.RideRotation, out var pos, out var r);
        return new Transform3D(ToGodot * r * ToClient, ToGodot * pos);
    }

    /// <summary>The world point of one of the ridee's effect dummies (<see cref="RideData.EffectDummies"/>), as its node named so
    /// in the client (Ridee through PCBase::FUN_141675150); null when the row has no such dummy.</summary>
    public Vector3? EffectPoint(string name) => World.DummyAnchor.Point(Data.EffectDummies, name, model, md.RootName);

    /// <summary>
    /// m_spSeat, pRoot-&gt;GetObjectByName(rideBone) (ridee.cpp:500): a node of the model, else one of the effect dummies
    /// vfunc_12 has just attached (<see cref="RideData.EffectDummies"/>; 33 KMS rows seat the rider on Eff_Head or Eff_UI,
    /// which no nif has). With neither, the client makes no RideeInterpolator; the port keeps the rider on the mount's root.
    /// </summary>
    public Transform3D SeatWorld()
    {
        if (SeatBone >= 0) return BoneWorld(SeatBone);
        if (SeatDummy && model != null
            && DummyWorld.Find(Data.EffectDummies, Data.RideBone, World.DummyAnchor.ClientWorld(model), md.RootName, BoneClientWorld) is { } w)
            return World.DummyAnchor.GodotWorld(w);
        return Visual.GlobalTransform;
    }

    /// <summary>A dummy's parent that is a node of the model: the bone's world transform in the client's axes.</summary>
    Xform? BoneClientWorld(string name)
    {
        int b = ModelBuilder.FindBone(Skeleton, name);
        return b < 0 ? null : World.DummyAnchor.ClientWorld(Skeleton.GlobalTransform * Skeleton.GetBoneGlobalPose(b));
    }

    static readonly Basis ToGodot = new(Vector3.Right, -Mathf.Pi / 2), ToClient = ToGodot.Inverse();   // MS2 (Z-up) <-> Godot

    /// <summary>
    /// The seat on a node's Godot world transform <paramref name="w"/> in the client's Z-up axes: the rotation and
    /// position <see cref="Seat"/> converts, also Ridee::FUN_1417083a0 (ridee.cpp:1254) for a passenger seat, with the
    /// passenger's translation and rotation.
    /// </summary>
    public static void ClientSeat(in Transform3D w, float[] t, float[] rr, out Vector3 pos, out Basis r)
    {
        var rs = (ToClient * w.Basis).Orthonormalized();
        var e = new Basis(Vector3.Right, Mathf.DegToRad(rr[0])) * new Basis(new Vector3(0, 1, 0), Mathf.DegToRad(rr[1]))
                * new Basis(new Vector3(0, 0, 1), Mathf.DegToRad(rr[2]));
        r = rs * e;
        pos = ToClient * w.Origin + r.Column0 * t[0] - r.Column1 * t[1] + r.Column2 * t[2];
    }

    /// <summary>The Godot world transform of a skeleton bone, the model's root for -1.</summary>
    public Transform3D BoneWorld(int bone) =>
        bone >= 0 ? Skeleton.GlobalTransform * Skeleton.GetBoneGlobalPose(bone) : Visual.GlobalTransform;

    readonly Dictionary<string, int> bones = new(StringComparer.Ordinal);
    (int Bone, string Name)[] rideBones;

    /// <summary>Ridee::vfunc_119's passenger rideBone nodes (ridee.cpp:638): the seats by passengerid up to the first one
    /// without a rideBone, each with its skeleton bone (those the skeleton lacks left out). Found once per mount, so the
    /// per-frame hold poll does not enumerate the seat map.</summary>
    public (int Bone, string Name)[] RideBones()
    {
        if (rideBones != null) return rideBones;
        var found = new List<(int, string)>();
        if (Data != null && Skeleton != null)
            foreach (var seat in Data.Seats.Values)
            {
                if (string.IsNullOrEmpty(seat.RideBone)) break;
                int b = Bone(seat.RideBone);
                if (b >= 0) found.Add((b, seat.RideBone));
            }
        return rideBones = found.ToArray();
    }

    /// <summary>The skeleton bone of a node name (-1 when absent), remembered per name. Ridee::vfunc_119 (ridee.cpp:638) adds
    /// the passenger seats' rideBone nodes to the rider's node map, where PCBase::FUN_1416757c0 finds them.</summary>
    public int Bone(string name)
    {
        if (string.IsNullOrEmpty(name)) return -1;
        if (!bones.TryGetValue(name, out int b)) bones[name] = b = ModelBuilder.FindBone(Skeleton, name);
        return b;
    }
}

/// <summary>
/// Riding: the rider sits in StateRide (0x21) on the mount's seat while the mount runs the movement states with the
/// riding row's speeds (walkSpeed, runSpeed, swimSpeed, row * 100 in units/s). The jump height stays the rider's.
/// The mount (Ridee) is a PCBase with its own controller of the PC's size: Ridee::FUN_1417043a0 (@0x1417043a0) sets the
/// model size to (25, 105) and PCBase::vfunc_10 creates the capsule from it, with collision group 2 and groups 0x399
/// (Ridee::vfunc_10 @0x141704750), the same as PC::vfunc_10's. So the body keeps the player's capsule and controller.
/// The row's &lt;collision&gt; box is not the mount's movement shape: with physic set it is a kinematic box other actors meet.
/// </summary>
public partial class Player
{
    public Mount Mount { get; private set; }
    /// <summary>The mount's GetCurStateId and its sub (FUN_14166cc80): the one body runs the mount's states, so the own
    /// state ids, as a passenger's StateHold reads them; StateSkill (0x10) while the own cast plays, which riding runs on the
    /// mount (PCBase::vfunc_59, pcbase.cpp:1107-1110). The mount's manager holds only the ids Ridee registers
    /// (ridee.cpp:365-374, <see cref="Ms2.Net.Replay.RideeState"/>): a body state outside them reports the last one it held.</summary>
    public (int State, int Sub) RideeStateIds
    {
        get
        {
            (int, int) ids = skillSequence != null ? (ClientStateId, SkillSubState) : (StateId(State), SubOf(State));
            if (Ms2.Net.Replay.RideeState.Takes(ids.Item1)) rideeHeld = ids;
            return rideeHeld;
        }
    }
    (int, int) rideeHeld = (1, 1);

    /// <summary>
    /// PCBase::vfunc_59 (pcbase.cpp:1107-1110) of a riding pc hands <paramref name="state"/> to the ridee, whose ChangeState
    /// returns on an id Ridee does not register (ridee.cpp:365-374, statemanager.cpp:295): the mount, the one body here,
    /// stays in its state and the rider in StateRide. Every route that gives the own pc a state asks this first.
    /// </summary>
    public bool RideeRefuses(int state) => Mount != null && !Ms2.Net.Replay.RideeState.Takes(state);
    AnimatableBody3D rideBox;

    // MyPC's own controller while the mount's runs: the game tick makes the mount's records instead (scenestategame.cpp:1362-1368,
    // Ridee::FUN_141706650 or MyPC::FUN_141524a80), so the rider's controller makes none until the ride off
    bool footFallMarked;

    /// <summary>A new Ridee starts with an empty StateRideeController (ridee.cpp:1296) and m_nDE0 = 0, m_bDF8 = false (ridee.cpp:361, 384).
    /// MyPC::vfunc_120 clears the rider's own records right after PC::vfunc_120 (ClearRecords, mypc.cpp:3298, state.cpp:403-407):
    /// its unsent ones never go out, and after the ride off its controller starts with no current record.</summary>
    void MountSyncBegin()
    {
        DropSyncRecords();
        footFallMarked = fallMarked;
        fallMarked = false; ridePushed = false;
    }

    /// <summary>The mount goes with its controller: its unsent records are dropped (~StateRideeController only runs the base
    /// dtor, ridee.h:25), and the rider's own controller is back, empty since the ride on.</summary>
    void MountSyncEnd()
    {
        DropSyncRecords();
        fallMarked = footFallMarked;
    }

    /// <summary>ClearRecords (state.cpp:403-407): no current record and none queued; the records go back to the pool.</summary>
    void DropSyncRecords()
    {
        foreach (var q in queued)
        {
            q.InQueue = false;
            if (q != current) freeRecords.Push(q);
        }
        if (current != null) freeRecords.Push(current);
        current = null; queued.Clear();
    }

    /// <summary>RideOnAction: get on the mount (its visual takes the facing; the rider goes onto the seat).</summary>
    public void RideOn(Mount m)
    {
        if (Mount != null) RideOff();
        // the pc's StateRide (0x21) replaces these states: exit the state so StateCrawl::vfunc_5 restores run speed before
        // RideSpeed() and ladder/rope/climb exit hooks run (state.cpp:1650-1656), without wiping fallMarked (saved next in
        // MountSyncBegin) or carry/hitBreakable (inherited by Ridee::vfunc_10, ridee.cpp:462-476).
        if (State is MoveState.Ladder or MoveState.Rope or MoveState.Climb or MoveState.Dash or MoveState.Crawl)
            Enter(MoveState.Idle);
        ClearStairSmooth();   // the rider's root leaves the smoothing before the mount's takes it
        Mount = m;
        MountSyncBegin();
        HeldStateEntered?.Invoke(Ms2.Ui.HeldItemState.Ride);   // StateRide::vfunc_4 (statemanager.cpp:1095): PC::SendRequestCube
        AddChild(m.Visual);
        m.Visual.Rotation = new Vector3(0, Mathf.DegToRad(yawDeg), 0);
        // Ridee::vfunc_49 (ridee.cpp:848-858): the mount's own CObjectShadow, of the myPC row for the own pc's ridee, the
        // row's shadow scale, lifted 1; it goes with the mount's visual. StateRide::vfunc_4 turns the rider's off
        // (statemanager.cpp:1095).
        FieldShadows.Character(m.Visual, m.Visual, Ms2.Formats.Options.GraphicOptionTable.MyPC, m.Data.ShadowScale, 1f, this);
        FieldShadows.SetShadowVisible(this, false);
        // Ridee::vfunc_10: the mount is placed at the rider's position raised by 25 (a rider on a breakable's marker goes to
        // the breakable's top + 10 first), and takes the rider's hit-report entity, which the one body already has
        GlobalPosition += Vector3.Up * 25f;
        if (m.Data.Physic) MakeRideBox(m.Data);
        ResetRunX();
        baseSpeed = RideSpeed();
        Enter(MoveState.Idle);
        // the rider leaves StateIdle for StateRide (statemanager.cpp:1088-1097), also from a standing idle: no bore or pose
        // sub of the last StateIdle is left on the mount
        IdleEntered();
        CheckRideOffOnWater();   // Ridee::vfunc_10's StateIdle, entered on water
        FaceEmotion?.ToRest(false, FaceMs);   // StateRide::vfunc_4: FUN_14166f8f0(0, 0), not forced (statemanager.cpp:1097)
        if (m.Data.HideRider) SetHideReason(HideReasonRide, true);   // PCBase::vfunc_120 (pcbase.cpp:3331-3333)
        if (HasHideReason(HideReasonField)) m.SetHidden(true);       // :3334-3335: a hidden rider's ridee is hidden too
        // Ridee::vfunc_12 (ridee.cpp:527-534): the row's loopEffect at the ridee, kept as m_nIdleFx
        object fx = RideEffectScope?.Invoke();
        m.LoopFx.Start(m.Data.LoopEffect, fx, path => KeepRideEffect?.Invoke(path, m.Visual) ?? 0, StopRideEffect);
    }

    public void RideOff()
    {
        if (Mount == null) return;
        ClearSkillInputMove();       // a rider's moveType 2 / 3 cast leaves no second move for the body on foot
        // PCBase::vfunc_121 reads m_spB10->FUN_141671a30() first (pcbase.cpp:3395): m_spB10 is the mount, a Ridee with
        // no mount of its own, so it is its controller's IsOnGround (pcbase.cpp:2532-2540): the last move touched down,
        // and no jump or lift (gameobjectcontrollerphysxhelpers.cpp:487-490). Our mount moves the rider's one body.
        bool mountOnGround = Grounded && !jumping;
        if (Mount.Data.HideRider) SetHideReason(HideReasonRide, false);   // PCBase::vfunc_121 (pcbase.cpp:3402-3404)
        FieldShadows.SetShadowVisible(this, true);                       // StateRide::vfunc_5 (statemanager.cpp:1103)
        var rideFx = RideEffectScope?.Invoke();
        idleRunFx.Stop(rideFx, StopRideEffect);       // ~Ridee (ridee.cpp:392-400)
        moveRunFx.Stop(rideFx, StopRideEffect);
        Mount.LoopFx.Stop(rideFx, StopRideEffect);   // ~Ridee (ridee.cpp:402-406)
        MountEffectKeys.Clear();     // the ridee's ~PCBase: FUN_141679e90, its kept ani_eff_ effects (pcbase.cpp:831)
        mountKeyAnim = null;         // the next mount's sequence is a new activation
        RemoveChild(Mount.Visual);
        Mount.Visual.QueueFree();
        Mount = null;
        ResetRunX();
        MountSyncEnd();
        ReleaseRideBox();
        // the body keeps its scale (a buff's, PC::vfunc_52), which the seat never changed
        Visual.Transform = new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(yawDeg)).Scaled(Visual.Scale), Vector3.Zero);
        ClearStairSmooth();
        baseSpeed = MoveConfig.RunSpeed;
        // PCBase::vfunc_121 clears the jump, the controller velocity and the fall timer before the state change
        // (pcbase.cpp:3408)
        StopJump();
        if (mountOnGround)
        {
            // vfunc_59(1) (pcbase.cpp:3409-3410): the rider leaves StateRide for StateIdle, whose vfunc_4 rests the face
            // (stateidle.cpp:190), also when the mount stood idle already
            bool mountIdle = State == MoveState.Idle;
            Enter(MoveState.Idle);
            // a mount that stood idle already: Enter runs no StateIdle::vfunc_4, so its sub, timers and rest face here
            // (stateidle.cpp:166-190); the first bore after the ride needs a full wait
            if (mountIdle) { IdleEntered(); RestFace(); }
        }
        else
        {
            // ClearCollisionFlags, then StateFall with StateFallData(the mount's m_posC10) (pcbase.cpp:3409-3415): the
            // fall keeps the start the mount already had (StateFall::vfunc_4 -> FUN_141676060, statefall.cpp:98-106,
            // pcbase.cpp:3644-3650), which is our one fallStartY
            nxHit = 0;
            Enter(MoveState.Fall);
        }
    }

    /// <summary>
    /// Ridee::MakeNxBoxController (@0x141707e60), only for &lt;collision physic="true"&gt;: a kinematic actor with one box shape
    /// of half extents (width, depth, height) * 0.01 * 0.5 m, i.e. half the row's size in game units, in shape group 0.
    /// </summary>
    void MakeRideBox(RideData d)
    {
        rideBox = new AnimatableBody3D { Name = "RideBox", TopLevel = true, SyncToPhysics = false };
        // NxBoxShapeDesc dimensions (x width, y depth, z height), Z-up: width along x, height up, depth along the facing
        rideBox.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(d.Width, d.Height, d.Depth) } });
        AddChild(rideBox);
        PoseRideBox();
        nx.IgnoreBody = rideBox.GetRid();
    }

    /// <summary>Ridee::FUN_1417082c0 (@0x1417082c0): the box actor is released.</summary>
    void ReleaseRideBox()
    {
        if (rideBox == null) return;
        nx.IgnoreBody = default;
        RemoveChild(rideBox);
        rideBox.QueueFree();
        rideBox = null;
    }

    /// <summary>Ridee::vfunc_53 (@0x1417079f0) each frame: the box at the mount's position, its centre half its height plus
    /// 0.2 m up, turned by the mount's Z rotation.</summary>
    void PoseRideBox()
    {
        if (rideBox == null || Mount == null) return;
        rideBox.GlobalTransform = new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(yawDeg)),
            GlobalPosition + Vector3.Up * (Mount.Data.Height / 2 + 20f));
    }

    /// <summary>StateWalk / StateSwim::vfunc_3's speed (statewalk.cpp:164-199, stateswim.cpp:141-166):
    /// <see cref="RunXRideSpeed"/> for the RunX subs 0x17 / 0x85; on water (sub 0x84) the row's run speed for a mount
    /// that runs on water (FUN_1417fb370, <see cref="WaterRunner"/>), else its swim speed; on land the row's walk speed
    /// in walk mode (sub 0x19) and <see cref="RunRideSpeed"/> otherwise (sub 0x18).</summary>
    float RideSpeed() => Mount == null ? MoveConfig.RunSpeed
        : (OnWater ? SwimRunX : walkRunX) ? RunXRideSpeed() * 100f
        : OnWater ? (WaterRunner ? Mount.Data.RunSpeed : Mount.Data.SwimSpeed) * 100f
        : WalkMode ? Mount.Data.WalkSpeed * 100f
        : RunRideSpeed() * 100f;

    /// <summary>Ridee::GetRunSpeed @0x1417071d0 (ridee.cpp:1028-1037): the row's run speed times 1 + the rider's
    /// GetAbilityRate(0xae), with FUN_1411f0e30's rounding.</summary>
    float RunRideSpeed() => ScaleRideSpeed(Mount.Data.RunSpeed, RideAbilityRate?.Invoke(RunXSameSpeedAbility) ?? 0f);

    static float ScaleRideSpeed(float speed, float rate) => (float)((double)speed * (double)(1.0f + rate) + 0.000001);

    /// <summary>Ridee::GetRideSpeed @0x1417070a0 (ridee.cpp:1014-1025): the row's runXSpeed times 1 + the rider's
    /// CEquipment::GetAbilityRate, of special ability 0xae when runSpeed is nearly runXSpeed (IsNearlyEqual, 1e-6), else
    /// of 0xa5 (FUN_1411f0e30: in double, plus 1e-6). The own rider is always a PC; without
    /// <see cref="RideAbilityRate"/> the rate is 0.</summary>
    float RunXRideSpeed()
    {
        var d = Mount.Data;
        int type = MathF.Abs(d.RunSpeed - d.RunXSpeed) < 1e-6f ? RunXSameSpeedAbility : RunXSpeedAbility;
        return ScaleRideSpeed(d.RunXSpeed, RideAbilityRate?.Invoke(type) ?? 0f);
    }

    /// <summary>The special abilities GetRideSpeed reads: 0xae when the row's runSpeed equals runXSpeed (and GetRunSpeed's),
    /// else 0xa5.</summary>
    public const int RunXSameSpeedAbility = 0xae, RunXSpeedAbility = 0xa5;

    /// <summary>The own CEquipment::GetAbilityRate of a special ability type (the total over 1000).</summary>
    public Func<int, float> RideAbilityRate;

    /// <summary>The ridee's m_unk_b80 (FUN_141676b70 / FUN_141676b50): the RunX sprint flag Ridee::UpdateRunEffects keeps.</summary>
    public bool RunX { get; private set; }

    /// <summary>The attack key (0x49401) held, its level before Unk_PCMove's gate (FUN_141683ef0), which each reader asks for its
    /// own owner: the ridee's for RunX (<see cref="Ms2.Ui.InputBlock.RideeKeysBlocked"/>), the pc's for StateSwimDash; null
    /// reads the offline key X.</summary>
    public Func<bool> AttackKeyDown;
    /// <summary>The rider's current stat 10 (EP, FUN_141670a00(10)); null reads 0.</summary>
    public Func<long> CurrentEp;
    /// <summary>The field's useEPSkill (CFieldData m_nA4); null reads the default 1.</summary>
    public Func<bool> FieldUsesEp;
    /// <summary>CEffectService::InsertEffect of a ride effect at the mount, for its own life.</summary>
    public Action<string> PlayRideEffect;
    /// <summary>CEffectService::FUN_1411a49c0 of the row's loopEffect with the mount as the actor (Ridee::vfunc_12): the kept
    /// effect's handle, 0 when it did not spawn; null keeps none.</summary>
    public Func<string, Node3D, int> KeepRideEffect;
    /// <summary>FUN_1411a6060 of a kept ride effect (~Ridee).</summary>
    public Action<int> StopRideEffect;
    /// <summary>GetGroupEffects of a kept ride effect: whether it still has a live part (<see cref="Ms2.Ui.RideeRunEffect"/>).</summary>
    public Func<int, bool> RideEffectLive;
    /// <summary>The effect layer the kept ride effects belong to (<see cref="Ms2.Ui.RideeLoopEffect"/>); null keeps none.</summary>
    public Func<object> RideEffectScope;
    /// <summary>The RunX sprint without the EP: notice 0x48 (FUN_141275260(0x48, 1, 0)) and the sound
    /// "system_notice_error_ep" (s_strNoticeEp, ridee.cpp:347), at most every 5 s.</summary>
    public event Action RunXNoEp;

    bool walkRunX, landRunX;
    float mountAnimSpeed = 1f, riderMountSpeed = 1f;
    bool mountWalkMode;
    double runXEpAt = double.NegativeInfinity, runXNoticeAt = double.NegativeInfinity;
    readonly Ms2.Ui.RideeRunEffect idleRunFx = new(), moveRunFx = new();   // m_nRunFx, m_nRunFx2
    Func<string, int> spawnRunFx;                                          // made once: asked each frame of a sprint

    /// <summary>MyPC::SendRequestRideMode1(RideOffActionTakeLR(1)) (stateidle.cpp:251, statewalk.cpp:299, statejump.cpp:234/:388,
    /// statefall.cpp:209): wired by LiveSession to send RequestRide mode 1; null offline (dismounts directly).</summary>
    public Func<byte, int, bool> RequestRideOffTakeLR;
    /// <summary>MyPC::SendRequestRideMode1(RideOffActionAutoClimb(1)) (statejump.cpp:260, statefall.cpp:183): wired by
    /// LiveSession to send RequestRide mode 1; null offline (dismounts directly).</summary>
    public Func<bool> RequestRideOffAutoClimb;
    /// <summary>MyPC::SendRequestRideMode1(RideOffAction(1)) of <see cref="RideOffOnWater"/>: wired by LiveSession; null offline
    /// (dismounts directly). False when the mount may not be sent off (a battle mount: the refusal is shown): not asked again
    /// before the mount enters the water state anew.</summary>
    public Func<bool> RequestRideOffWater;
    /// <summary>The mount entered StateIdle on water or StateSwim, or lost what kept it on the water: the ride off is tested
    /// on the next step (not inside the state change, as the offline ride off changes the state again). It stays due until the
    /// mount is off, left the water or may stay: the client asks once per state entry, and a request that is held back behind
    /// another one or gets no answer would leave the mount standing on the water.</summary>
    bool waterRideOffDue;

    /// <summary>The own pc's mount on water after its water buff went (FUN_140974130, additionalcli_2.cpp:1326-1330).</summary>
    public void CheckRideOffOnWater() { if (Mount != null && OnWater) waterRideOffDue = true; }

    /// <summary>PCBase::FUN_141677f40 (@0x141677f40, pcbase.cpp:4037-4056): a mount that neither swims (enableSwim) nor runs on
    /// water (<see cref="WaterRunner"/>) sends its rider off, with the argument that brings the ride item back on land.</summary>
    void RideOffOnWater()
    {
        if (Mount == null || !OnWater && State != MoveState.Swim || Mount.Data.EnableSwim || WaterRunner) { waterRideOffDue = false; return; }
        if (RequestRideOffWater != null) waterRideOffDue = RequestRideOffWater();
        else RideOff();
    }

    // from every try, a refused one too: a held key at a ladder would show a battle mount's refusal on each frame
    const double RideOffClimbCooldownSeconds = 0.5;
    double rideOffClimbTriedAt = double.NegativeInfinity;
    bool RideOffClimbCooling => gameTime - rideOffClimbTriedAt < RideOffClimbCooldownSeconds;

    /// <summary>PC::FUN_141659af0: finds a ladder or rope at <paramref name="side"/> and returns its RideOff type constant
    /// (0xbadf0a13 ladder, 0xc13e30c8 rope), or 0 when none is in reach or in cube mode.</summary>
    int FindLadderOrRopeType(int side)
    {
        if (Craft.InCubeMode || Climbs == null) return 0;
        if (Climbs.Find(GlobalPosition, side) != null) return Ms2.Ui.RideOff.LadderType;
        if (side != 2 && Climbs.FindRope(GlobalPosition, side) != null) return Ms2.Ui.RideOff.RopeType;
        return 0;
    }

    /// <summary>
    /// Mounted grab of a ladder or rope: sends RequestRide mode 1 with RideOffActionTakeLR(1, side, type) online and
    /// enters StateIdle when <paramref name="enterIdleOnSend"/> is set (statewalk.cpp:301-302, statejump.cpp:394-395,
    /// statefall.cpp:212-213); offline (no session callback), dismounts and enters the ladder/rope immediately.
    /// </summary>
    bool TryRideOffForClimb(int side, int type, bool enterIdleOnSend)
    {
        if (Mount == null || Craft.InCubeMode || type == 0) return false;
        if (RideOffClimbCooling) return false;
        if (RequestRideOffTakeLR != null)
        {
            rideOffClimbTriedAt = gameTime;
            bool sent = RequestRideOffTakeLR((byte)side, type);
            if (sent && enterIdleOnSend) Enter(MoveState.Idle);
            return sent;
        }
        RideOff();
        return TryTakeLadderOrRope(side, type);
    }

    /// <summary>A new Ridee: m_unk_b80 0, no RunX effect groups, m_nD40 / m_nD44 0.</summary>
    void ResetRunX()
    {
        RunX = walkRunX = landRunX = false;
        waterRideOffDue = false;
        mountAnimSpeed = riderMountSpeed = 1f;
        mountWalkMode = false;
        rideOffClimbTriedAt = double.NegativeInfinity;
        runXEpAt = runXNoticeAt = double.NegativeInfinity;
    }

    /// <summary>StateSwim's RunX sub 0x85: the flag and <see cref="WaterRunner"/> (FUN_1417fb370).</summary>
    bool SwimRunX => RunX && WaterRunner;

    /// <summary>Ridee::FUN_1417075e0 @0x1417075e0 (ridee.cpp:1091-1103): a riding type 1 or 2, or the rider's enabled buff
    /// of eventBuffType 3 (<see cref="RiderEventBuff"/>, which a global survival field does not count).</summary>
    bool WaterRunner => Mount != null && (Mount.Data.Type is 1 or 2 || RiderEventBuff?.Invoke(SwimEventBuffType) == true);

    /// <summary>The eventBuffType FUN_1417075e0 asks the rider's buffs for.</summary>
    const int SwimEventBuffType = 3;

    /// <summary>The own AdditionalCliList::HasEnabledWithEventBuffType; null reads false.</summary>
    public Func<int, bool> RiderEventBuff;

    /// <summary>
    /// Ridee::UpdateRunEffects (@0x141705b60, ridee.cpp:717-799), each frame before the state's vfunc_8 (Ridee::FUN_141705ac0).
    /// Without the attack key the flag clears. Standing (<paramref name="moving"/> false, FUN_1416749c0) it sets, with
    /// pressXEffectIdle once as it does and pressXEffectIdleNonstop kept playing (respawned once the last one ends).
    /// Moving on a field with useEPSkill it needs the EP (<see cref="RunXEpOk"/>), else clears with the notice; moving with
    /// the EP, or on a free row (runXConsumeEp 0), it sets with pressXEffectRun and pressXEffectRunNonstop the same way;
    /// moving on a field without useEPSkill with a row that costs EP leaves the flag as it was.
    /// </summary>
    void UpdateRunEffects(bool moving)
    {
        // the ridee's own Unk_PCMove (m_unk_6d8) reads the key (ridee.cpp:719), so its gate is the ridee's, not the rider's
        if (!(AttackKeyDown?.Invoke() ?? (MoveInput.IsAppActive && Input.IsPhysicalKeyPressed(Key.X))) || Ms2.Ui.InputBlock.RideeKeysBlocked) { RunX = false; return; }
        var d = Mount.Data;
        if (!moving)
        {
            if (!RunX) PlayRunEffect(d.PressXEffectIdle);
            RunX = true;
            KeepRunEffect(idleRunFx, d.PressXEffectIdleNonstop);
            return;
        }
        bool needEp = FieldUsesEp?.Invoke() ?? true, free = d.RunXConsumeEp == 0;
        if (needEp && !RunXEpOk())
        {
            RunX = false;
            if (gameTime - runXNoticeAt > 5.0) { runXNoticeAt = gameTime; RunXNoEp?.Invoke(); }
        }
        else if (needEp || free)
        {
            if (!RunX) PlayRunEffect(d.PressXEffectRun);
            RunX = true;
            KeepRunEffect(moveRunFx, d.PressXEffectRunNonstop);
        }
    }

    /// <summary>Ridee::FUN_1417060d0 (ridee.cpp:802): a free row, or within 1 s of the last check that found the EP, or the
    /// rider's EP at least runXConsumeEp (which restarts that second).</summary>
    bool RunXEpOk()
    {
        int cost = Mount.Data.RunXConsumeEp;
        if (cost == 0 || gameTime - runXEpAt <= 1.0) return true;
        if ((CurrentEp?.Invoke() ?? 0) < cost) return false;
        runXEpAt = gameTime;
        return true;
    }

    void PlayRunEffect(string xml)
    {
        if (!string.IsNullOrEmpty(xml)) PlayRideEffect?.Invoke(xml);
    }

    /// <summary>m_nRunFx / m_nRunFx2: a new effect group once the last one has no live effect.</summary>
    void KeepRunEffect(Ms2.Ui.RideeRunEffect fx, string xml)
    {
        if (string.IsNullOrEmpty(xml)) return;
        spawnRunFx ??= path => Mount?.Visual is { } visual ? KeepRideEffect?.Invoke(path, visual) ?? 0 : 0;
        fx.Keep(xml, RideEffectScope?.Invoke(), gameTime, RideEffectLive, spawnRunFx, StopRideEffect);
    }

    /// <summary>The mount's sub ids with the RunX flag (FUN_141676b70): StateIdle 0xc while it is set (back to 1 once it
    /// clears), StateWalk 0x17 from the frame it is set to the walk's end, StateJump 0x27 the same, StateLand 0x87 when set
    /// at the landing, StateSwim 0x85 (<see cref="SwimRunX"/>).</summary>
    void UpdateRunXSubs()
    {
        if (!RunX) return;
        if (State == MoveState.Walk) walkRunX = true;
        else if (State == MoveState.Jump) jumpSub = 0x27;
    }

    /// <summary>The mount's sequence by its state and sub (Ridee::vfunc_123: 0x1e idleXMotion, 0x1f runXMotion, the rest
    /// pcactiondata's), and the rider's, StateRide::vfunc_9 by the ridee's state, sub and RunX flag (<see cref="StateRideAnim.For"/>).
    /// While the own cast plays, the mount is in StateSkill and plays the cast's sequence (<see cref="PlaySkillSequence"/>),
    /// so its state sequences wait, and the rider's is StateRide's for a ridee state outside that list (rideAniPC, or the SP
    /// idle with the RunX flag).</summary>
    void RideAnimation()
    {
        var m = Mount;
        if (!SkillSequencePlaying()) MountStateAnimation(m);
        var (rs, rsub) = RideeStateIds;
        var key = Anims?.Sequence(Ms2.Net.Replay.StateRideAnim.For(rs, rsub, m.Data.Rider, RunX));
        // StateRide::vfunc_9 (@0x1417e0780, statemanager.cpp:1118-1155): plays the rider's run sequence at the ridee's AnimSpeed
        float riderSpeed = State is MoveState.Walk or MoveState.Swim ? mountAnimSpeed : 1f;
        if (key != null && (key != CurrentAnim || riderSpeed != riderMountSpeed))
        {
            PlaySequence(key, riderSpeed, false);
            riderMountSpeed = riderSpeed;
        }
    }

    void MountStateAnimation(Mount m)
    {
        switch (State)
        {
            case MoveState.Walk:
            {
                // StateWalk::vfunc_9 (@0x141800580, statewalk.cpp:337-372) on a Ridee (class 0x6200045):
                // vfunc_10(vfunc_95, Ridee::GetRunSpeed, m_unk_180.m_y, 1, 0) via Ridee::vfunc_115 -> PC::vfunc_115
                float scaleRate = Ms2.Net.Replay.RemotePcStates.ScaleRate(BuffScaleA8, 1f);
                float rate = Ms2.Net.Replay.OwnMoveSpeed.MountWalkGait(
                    RatedSpeed(baseSpeed), RunRideSpeed() * 100f, m.Data.WalkSpeed * 100f,
                    scaleRate, WalkMode, walkRunX, out bool isRun);
                bool rateChanged = MoveSpeed.RideeRate != walkSpeedRate || scaleRate != walkScaleRate
                    || WalkMode != mountWalkMode || rate != mountAnimSpeed;
                bool played = walkRunX
                    ? m.PlaySequence(m.Data.RunXMotion, restart: rateChanged, speed: rate)
                    : m.Play(isRun ? "RUN" : "WALK", restart: rateChanged, speed: rate);
                if (played)
                {
                    walkSpeedRate = MoveSpeed.RideeRate;
                    walkScaleRate = scaleRate;
                    mountWalkMode = WalkMode;
                }
                mountAnimSpeed = rate;
                break;
            }
            case MoveState.Swim:
            {
                // StateSwim::vfunc_9 (@0x1417fac90, stateswim.cpp:228-260): water-runners use row runSpeed and RUN/runXMotion;
                // swimming mounts use swimSpeed and WATER_SWIM (0x31), without restarting the playing clip on speed changes
                float scaleRate = Ms2.Net.Replay.RemotePcStates.ScaleRate(BuffScaleA8, 1f);
                float rate = Ms2.Net.Replay.OwnMoveSpeed.MountSwimGait(
                    RatedSpeed(baseSpeed), m.Data.RunSpeed * 100f, m.Data.SwimSpeed * 100f,
                    m.Data.WalkSpeed * 100f, scaleRate, WaterRunner);
                bool played = SwimRunX
                    ? m.PlaySequence(m.Data.RunXMotion, restart: false, speed: rate)
                    : m.Play(WaterRunner ? "RUN" : "WATER_SWIM", restart: false, speed: rate);
                if (played) mountAnimSpeed = rate;
                break;
            }
            case MoveState.Jump:
                mountAnimSpeed = 1f;
                bool up = JumpCurveTime < jumpApex;
                if (jumpSub == 0x27) m.Play(up ? "STUNT_JUMP_UP" : "STUNT_JUMP_DOWN");
                else m.Play(up ? "JUMP_UP" : "JUMP_DOWN");
                break;
            case MoveState.Fall:
                mountAnimSpeed = 1f;
                m.Play("JUMP_DOWN");
                break;
            case MoveState.Land:
                mountAnimSpeed = 1f;
                if (stateTime < 0.05f) m.Play(landRunX ? "STUNT_JUMP_LAND" : "JUMP_LAND", restart: true);
                break;
            case MoveState.Idle:
                mountAnimSpeed = 1f;
                if (RunX) m.PlaySequence(m.Data.IdleXMotion); else m.Play("IDLE");
                break;
        }
    }

    /// <summary>RideeInterpolator each frame, after the mount's pose: the rider on the seat.</summary>
    /// <summary>The rider sits on the mount's seat after the frame's step (the end of Player._Process).</summary>
    void SeatOnMount()
    {
        if (Mount == null) return;
        // RideeInterpolator::Update sets the rider's translation and rotation only (rideeinterpolator.cpp:94-95): its scale (a
        // buff's, PC::vfunc_52) stays
        Visual.GlobalTransform = Mount.Seat().ScaledLocal(Visual.Scale);
    }
}
