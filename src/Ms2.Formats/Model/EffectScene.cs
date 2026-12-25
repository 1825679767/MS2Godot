using System.Numerics;
using Ms2.Formats.Nif;

namespace Ms2.Formats.Model;

/// <summary>Gamebryo's NiTimeController timing: frequency, phase, the start/stop window and the cycle type (flags bits 1-2: 0 loop, 1 reverse, 2 clamp).</summary>
public sealed class TimeCtl
{
    public double Freq = 1, Phase, Start, Stop;
    public int Cycle;
    public bool Active = true;
    /// <summary>APP_INIT (flags bit 0): the controller's time starts at its first update, not at the app time.</summary>
    public bool AppInit;

    public static TimeCtl Of(NifStruct c)
    {
        long flags = c.IntOr("Flags", 0);
        return new TimeCtl { Freq = c.Float("Frequency"), Phase = c.Float("Phase"), Start = c.Float("Start Time"), Stop = c.Float("Stop Time"), Cycle = (int)((flags >> 1) & 3), Active = (flags & 8) != 0, AppInit = (flags & 1) != 0 };
    }

    /// <summary>NiTimeController's MANAGERCONTROLLED_MASK flag.</summary>
    public const int ManagerControlled = 0x20;

    /// <summary>
    /// Whether a nif's controller updates on its own clock. This is the one place of the rule:
    /// - A manager-controlled one never does, started or not: every controller's Update returns on GetManagerControlled()
    ///   (NiAlphaController.cpp:44, NiSingleInterpController.cpp:86, NiTransformController.cpp:94, NiVisController.cpp:44, ...);
    ///   a sequence sets its value (UpdateValue).
    /// - <paramref name="started"/>, a nif played as an effect: every other one does, whatever its ACTIVE flag (0x8) in the file.
    ///   CNifEffect::vfunc_4 @0x14154acf0 (nifeffectparam.cpp:865-885) walks the graph under the effect's root (FUN_141851f90,
    ///   unit_141851ba0.cpp:111, to FUN_141852690, unit_141851fd0.cpp:259-300: each object's controllers, each property's, the
    ///   children's and the dynamic effects') and gives each one SetAnimType(APP_INIT), Start(now) and SetPhase(elapsed since the
    ///   effect's start) (FUN_141852970, unit_141851fd0.cpp:333-338). Start sets it active (NiTimeController.cpp:70-90). It
    ///   stops when the effect is detached, or at its own end when it clamps.
    ///   The same walk starts four other graphs: a trigger mesh's at each of its records (triggeractioncli.cpp:680-686), a pet's
    ///   drop (dropitem.cpp:301-327, every one set to LOOP), a prop at the end of its RandomStartDelay (<see cref="World.RandomStart"/>)
    ///   and the shared root of a switched instancing, which holds its copies' nodes without their meshes
    ///   (MeshInstancing::RefreshRootAndSource, meshinstancing.cpp:120-131).
    /// - Not started, a nif the client loads and attaches as it is (CNifLoadingService::Load and CloneCached, nifeffectparam.cpp:2281,
    ///   2376-2425, start nothing): only one the file has active; DontDoUpdate (NiTimeController.inl:152-168) skips the others.
    ///   These are the map's other objects, npcs, items' own models, cube guides, the sky, the quest beam, portals, the instrument,
    ///   the fishing chair and a couple emotion's path (statecoupleemotion.cpp:253-319).
    /// </summary>
    public static bool Runs(NifStruct c, bool started)
    {
        long flags = c.IntOr("Flags", 0);
        return (flags & ManagerControlled) == 0 && (started || (flags & 8) != 0);
    }

    /// <summary>The block is a time controller that runs in an effect and nowhere else.</summary>
    public static bool StartedOnly(NifStruct c) => c.ContainsKey("Next Controller") && Runs(c, true) && !Runs(c, false);

    /// <summary>The animation time a controller reads at effect time t.</summary>
    public double Local(double t)
    {
        double x = Freq * t + Phase, span = Stop - Start;
        if (span <= 1e-9) return Start;
        switch (Cycle)
        {
            case 0: { double m = (x - Start) % span; if (m < 0) m += span; return Start + m; }
            // REVERSE counts its legs from time 0, not from the start key as LOOP does (ComputeScaledTime, NiTimeController.cpp:192-220)
            case 1: { double m = x % (2 * span); if (m < 0) m += 2 * span; return Start + (m < span ? m : 2 * span - m); }
            default: return Math.Clamp(x, Start, Stop);
        }
    }
}

public sealed class EffectNode
{
    public int Block, Parent = -1;
    public string Name;
    public Xform Local = Xform.Identity;
    public bool Billboard;
    public int BillboardMode = -1;               // an NiBillboardNode's face mode (BillboardFace.ModeOf), -1 for other nodes
    public bool Culled;                          // NiAVObject APP_CULLED flag
    /// <summary>The node's "Eff_LOD=n" user property (CNifEffect::FUN_14154cf20), 0 for none: the node is culled once the effect's
    /// step is below n (<see cref="World.EffectLod.Culls"/>). Read once when the scene is loaded.</summary>
    public int Lod;
    /// <summary>An NiVisController on the node: at each update the node is culled where the track is false
    /// (SetAppCulled(!bValue), NiVisController::Update, NiVisController.cpp:42-61); a culled node hides its subtree.</summary>
    public BoolTrack Vis; public TimeCtl VisCtl;
    public KfChannel Anim; public TimeCtl AnimCtl;
}

/// <summary>
/// An NiBoolInterpolator's value (NiBoolInterpolator::Update, NiBoolInterpolator.cpp:185-218): the keys of its NiBoolData,
/// or without keys the pose value. The keys are step keys (NiStepBoolKey::Interpolate, NiStepBoolKey.cpp:40-49): between
/// two keys the earlier one's value, the later one's from its time on (NiBoolKey::GenInterp, NiBoolKey.cpp:43-88, searches
/// the first key at or after the time); before the first key the first one's value, after the last the last one's.
/// </summary>
public sealed class BoolTrack
{
    public double[] Times = Array.Empty<double>(); public bool[] Values = Array.Empty<bool>();
    public bool Pose;
    /// <summary>The keys' interpolation type (NiAnimationKey::KeyType; 5 STEPKEY), 0 without keys.</summary>
    public int KeyType;

    public bool At(double t)
    {
        int n = Times.Length;
        if (n == 0) return Pose;
        if (n == 1) return Values[0];
        for (int j = 1; j < n; j++)
            if (t <= Times[j]) return t < Times[j] ? Values[j - 1] : Values[j];
        return Values[n - 1];
    }

    /// <summary>The track of NiBoolInterpolator block <paramref name="interp"/>, null when it gives no value: no keys and the
    /// INVALID_BOOL pose (2, NiInterpolator.cpp:26), for which Update returns false and the controller sets nothing.</summary>
    public static BoolTrack Of(NifFile n, long interp)
    {
        if (interp < 0 || interp >= n.Blocks.Count) return null;
        var e = n.Blocks[(int)interp];
        if (e.Type != "NiBoolInterpolator") return null;
        static long Num(object o) => o switch { bool b => b ? 1 : 0, null => 2, _ => Convert.ToInt64(o) };
        long pose = e.TryGetValue("Value", out var pv) ? Num(pv) : 2;
        var tr = new BoolTrack { Pose = pose == 1 };
        long di = e.IntOr("Data", -1);
        if (di >= 0 && n.Blocks[(int)di].TryGetValue("Data", out var g) && g is NifStruct grp && grp.IntOr("Num Keys", 0) > 0)
        {
            var keys = grp.Structs("Keys").ToList();
            tr.Times = keys.Select(k => (double)k.Float("Time")).ToArray();
            tr.Values = keys.Select(k => Num(k["Value"]) != 0).ToArray();
            tr.KeyType = (int)grp.IntOr("Interpolation", 0);
            return tr;
        }
        return pose == 2 ? null : tr;
    }
}

/// <summary>An NiTextureTransformController on a mesh's texturing property: the value replaces one component (operation 0
/// translate U, 1 translate V, 2 rotate, 3 scale U, 4 scale V) of the transform of one map, Slot (a ModelMesh.Maps key):
/// the fixed map at "Texture Slot", or with "Shader Map" set the shader map at that index of the shader map array
/// (NiTextureTransformController::SetInternalMap, NiTextureTransformController.inl:37-62).</summary>
public sealed class UvOp { public int Operation; public string Slot; public Func<double, double> Curve; public TimeCtl Ctl; }
/// <summary>An NiFlipController on a mesh's texturing property: its frame (the curve's value plus 0.01, cut to an index and
/// held at the last source) replaces the texture of one map, Slot (a ModelMesh.Maps key): the fixed map at "Texture Slot",
/// or the shader map at "Texture Slot" minus 1024 (SHADER_MAP_OFFSET) in the shader map array. A property without that map
/// is left as it is (NiFlipController::UpdateValue, NiFlipController.cpp:167-210; SetAffectedMap :59-88).</summary>
public sealed class FlipAnim
{
    public string Slot; public string[] Sources; public Func<double, double> Curve; public TimeCtl Ctl;

    /// <summary>The source index the flipbook shows at effect time t: the curve's value cut to an index and held at the
    /// first and last source (NiFlipController::UpdateValue, NiFlipController.cpp:167-210); -1 when the controller does not
    /// update (TimeCtl.Runs: a nif not played as an effect, NiFlipController::Update returns on DontDoUpdate,
    /// NiFlipController.cpp:148-150), so its map keeps the static texture. started: a clone of a master particle runs
    /// every controller, in any nif (NiTimeController::StartAnimations sets it active, NiPSMeshParticleSystem.cpp:268).</summary>
    public int Frame(double t, bool started)
    {
        if (!Ctl.Active && !started) return -1;
        double lt = Ctl.Local(t);
        int idx = Curve != null ? (int)Math.Floor(Curve(lt) + 0.001)
                                : (int)Math.Floor((lt - Ctl.Start) / Math.Max(Ctl.Stop - Ctl.Start, 1e-6) * Sources.Length);
        return Math.Clamp(idx, 0, Math.Max(Sources.Length - 1, 0));
    }
}

/// <summary>An animated NiMaterialProperty colour (NiMaterialColorController): Target 0 ambient, 1 diffuse, 2 specular, 3 emissive (self illumination).</summary>
public sealed class ColorAnim { public int Target; public Func<double, double[]> Curve; public TimeCtl Ctl; }

/// <summary>The colour terms a mesh's vertex colours stand in for (EffectMesh.VertexColors); Opacity: the vertex alpha replaces the material alpha.</summary>
public readonly record struct VertexColorUse(bool Emissive, bool Diffuse, bool Ambient, bool Opacity)
{
    public bool Any => Emissive || Diffuse || Ambient || Opacity;
}

/// <summary>
/// A mesh's NiMorphMeshModifier under its NiMorphWeightsController (ModelData.ReadMorph reads the targets): target 0 plus
/// each offset target weighted at the controller's time, the weights under 0.001 left out (NiMorphingKernel.cpp:30-40). A
/// target whose interpolator has keys follows them (NiMorphWeightsController::Update, the same curve as the effect's other
/// float controllers); the others keep their fixed weight (MorphAnim.Static).
/// </summary>
public sealed class EffectMorph
{
    public MorphAnim Anim;                 // the targets (Deltas, Base) and the fixed weights
    public Func<double, double>[] Weights; // per offset target: its keyed curve, or null for the fixed weight
    public TimeCtl Ctl;

    /// <summary>The offset targets' weights at effect time t into <paramref name="w"/> (its length at most the targets').</summary>
    public void WeightsAt(double t, Span<float> w)
    {
        double lt = Ctl.Local(t);
        for (int i = 0; i < w.Length; i++)
        {
            float v = Weights[i] != null ? (float)Weights[i](lt) : Anim.Static[i];
            w[i] = Math.Abs(v) < 0.001f || !float.IsFinite(v) ? 0f : v;
        }
    }
}

public sealed class EffectMesh
{
    public List<ColorAnim> Colors = new();
    public ModelMesh Mesh; public int Node;
    public Func<double, double> Alpha; public TimeCtl AlphaCtl;
    public List<UvOp> Uv = new();
    /// <summary>The flipbook controllers, one per map (EffectScene keeps the last in a property's controller chain for a map,
    /// as each update of the later one overwrites the earlier one's texture).</summary>
    public List<FlipAnim> Flips = new();
    public EffectMorph Morph;

    /// <summary>The effect shaders draw the map key of this block, given its texture loads (EffectInstance.FlipParam routes
    /// a flipbook by its own switch on the loaded maps; the effect scene check holds the two to the same flipbooks): the base map (the "base" key, or the first shader map when there is no "base"); of a standard block's
    /// the glow, detail, dark and decal0 maps; of an _HO technique's the detail, the normal map (not the dissolve form), the
    /// gloss map (the dissolve form) and the glow map (the glow form). The bump, parallax and other maps are not drawn.</summary>
    public bool DrawsMap(string slot)
    {
        if (slot == "base" || slot.StartsWith("shader", StringComparison.Ordinal) && !Mesh.Maps.ContainsKey("base") && Mesh.Maps[slot].ShaderIndex == 0) return true;
        if (Ho != null) return slot == "detail" || slot == "normal" && !Ho.Dissolve || slot == "gloss" && Ho.Dissolve || slot == "glow" && Ho.Glow;
        return slot is "glow" or "detail" or "dark" or "decal0";
    }

    /// <summary>The mesh is in a mesh-particle system's master particle (ParticleSystemDef.MasterMeshes): drawn only as the
    /// particles' clones.</summary>
    public bool Master;
    /// <summary>A skinned mesh's frame below its node: the skin's Skeleton Transform (ModelMesh.SkinTransform), else null.
    /// Hardware skinning draws a vertex at the mesh's world times the Skeleton Transform times the inverse of the skeleton
    /// root's world times the bone's world times its bone transform (NiSkinningMeshModifier.cpp:891-908; GetWorldToSkinTransform,
    /// NiSkinningMeshModifier.inl:58-64; the bone matrix kWorldToSkin * kBoneWorld * kSkinToBone,
    /// NiCalculateBoneMatricesKernel.cpp:49). The skeleton root is the scene root, whose world is also the start of the bone's
    /// world, so that middle part is the bone's pose below the scene root (the scene root's own transform cancels), and
    /// ModelData already moved the held positions by that pose (the first skin bone's bind, ModelBone.World excluding the scene
    /// root's transform), so the mesh is drawn at its node's world times this frame. A
    /// skin whose Skeleton Transform undoes its mesh node's offset (the lava field's piston grabbers: node at -37.6,-37.6,
    /// Skeleton Transform +37.6,+37.6) is then centred on its effect's point; drawn at the node's world alone it took the
    /// node's offset a second time. Each vertex follows its own bones (<see cref="SkinNodes"/>): at the file's pose every bone
    /// gives that held place.</summary>
    public Xform? SkinFrame;

    /// <summary>A skinned mesh's bones as this scene's nodes, in the order of its skin's binds (ModelMesh.SkinJoints.Used, the
    /// bind indices ModelBuilder.BuildMesh writes per vertex), and each bone's bind: scene root -> bone at the skin's bone
    /// transform (ModelMesh.SkinBinds), else the inverse of the bone's world in the file (ModelBuilder.BindOf). The client takes
    /// each bone's world transform as it is at that update (the modifier keeps pointers to the bones' world transforms,
    /// NiSkinningMeshModifier.cpp:781-785, and builds the bone matrices at each new update time, :862-912; kWorldToSkin *
    /// kBoneWorld * kSkinToBone, NiCalculateBoneMatricesKernel.cpp:43-50), so a vertex is drawn at the mesh's world times
    /// <see cref="SkinFrame"/> times the skeleton root's world inverse (<see cref="SkinRoot"/>) times its bone's world now
    /// times this bind, blended by its weights: an animated bone carries its vertices (the air taxi's body and rotors are
    /// skinned to keyframed nodes). Null for an unskinned mesh or a skin without joints.</summary>
    public int[] SkinNodes; public Xform[] SkinBinds;
    /// <summary>The skin's skeleton root (the scene root, ModelData.Load) as this scene's node, -1 without <see cref="SkinNodes"/>.</summary>
    public int SkinRoot = -1;
    /// <summary>A skin bone's pose in the file puts its vertices elsewhere than the held place (the held positions take the
    /// skin's first bone's pose, ModelData): the client still draws each vertex on its own bone (NiSkinningMeshModifier.cpp:
    /// 891-908), so such a skin is drawn on its bones though none of them moves (the pet traps' cages, the wedding car's
    /// streamers, the broken opera's drumsticks).</summary>
    public bool SkinPosed;
    /// <summary>A skin with RECOMPUTE_BOUNDS (ModelMesh.BoneBounds): each bone bound's bone as this scene's node, in the skin's
    /// bone order, and its sphere (centre xyz, radius; 4 floats per bone) in that bone's space. The client rebuilds the mesh's
    /// model bound every update from the bones' world transforms (NiSkinningMeshModifier::UpdateModelBounds,
    /// NiSkinningMeshModifier.cpp:1036-1056): each bone's sphere at its bone's world, merged in this order (NiBound::Merge),
    /// then mapped by SkeletonTransform * RootBoneParentWorld^-1 (NiSkinningMeshModifier.inl:58-65), so the world bound is
    /// the mesh's world times <see cref="SkinFrame"/> times <see cref="SkinRoot"/>'s world inverse times the merged sphere.
    /// Null without RECOMPUTE_BOUNDS or when a bone is not one of this scene's nodes.</summary>
    public int[] BoundNodes; public float[] BoundSpheres;

    /// <summary>The material alpha at effect time t: an NiAlphaController's value replaces the NiMaterialProperty alpha (its
    /// m_fAlpha, the controller's target), else the static alpha read from the file (1 without a material: NiMaterialProperty's
    /// default). The client's opacity is this times the base map's alpha (NiStandardMaterial HandleColorAccumulation and
    /// CompositeFinalRGBAColor; ms2standardmaterial.cpp:758-791).
    /// A controller that does not run (TimeCtl.Runs; NiAlphaController::Update returns on DontDoUpdate, NiAlphaController.cpp:42-56)
    /// leaves the material its static alpha; a nif played as an effect runs them all.
    /// started: a clone of a master particle starts its controllers in any nif (NiPSMeshParticleSystem.cpp:268).</summary>
    public double Opacity(double t, bool started) => Alpha != null && (started || AlphaCtl.Active) ? Alpha(AlphaCtl.Local(t)) : Mesh.MaterialAlpha;

    /// <summary>The NiVertexColorProperty lighting mode is LIGHTING_E (ModelMesh.LightingE).</summary>
    public bool LightingE => Mesh.LightingE;

    /// <summary>Which colour terms the mesh's vertex colours replace (ModelMesh.VertexColors).</summary>
    public VertexColorUse VertexColors => Mesh.VertexColors;

    /// <summary>The client swapped the block's material for MS2AlphaBoostMaterial when the effect loaded
    /// (ModelData.AlphaBoost: a material alpha or an alpha key above 1), whatever material it names.</summary>
    public bool AlphaBoost;

    /// <summary>The material the client draws the block with: MS2AlphaBoostMaterial under <see cref="AlphaBoost"/>, else the
    /// name the block stores (ModelMesh.Material), or null for none.</summary>
    public string ActiveMaterial => AlphaBoost ? "MS2AlphaBoostMaterial" : Mesh?.Material;

    /// <summary>The glow map's weight in the colour: MS2StandardMaterial adds the glow map times the block's "GlowModifier"
    /// float when it has one (the descriptor bit, ms2standardmaterial.cpp:252-257 and :455-456; HandleMS2PostLightTextureApplication
    /// :1542-1555 picks HandleGlowModifier :1352-1365 with no material-type test), which the nif's glow weight file sets
    /// (GlowWeights). That covers every name MS2MaterialLibrary::CreateMaterial builds as an MS2StandardMaterial
    /// (ms2materiallibrary.cpp:486-500) but the three chaos ones, which skip the glow map (m_bChaos, Init :1816-1851), and the
    /// subclasses that keep its post-light stage (UsesGlowModifier). MS2ShimmerMaterial, which draws every shimmer mesh,
    /// overrides only the pre-light stage (ms2shimmermaterial.cpp @0x142773d60). Any other material (none, SoftParticlesMaterial,
    /// the HO techniques) adds the whole map (NiStandardMaterial::HandleGlowMap, NiStandardMaterial.cpp:4816-4824).</summary>
    public float GlowScale => Mesh != null && (UsesGlowModifier(ActiveMaterial) || Mesh.Shimmer)
        ? Mesh.ExtraFloats.GetValueOrDefault(GlowWeights.Key, 1f) : 1f;

    /// <summary>The material names whose shader scales the glow map by "GlowModifier" (GlowScale): the MS2StandardMaterial
    /// names of ms2materiallibrary.cpp:486-500 without the chaos ones, and the subclasses that keep
    /// HandleMS2PostLightTextureApplication: MS2GlassMaterial (ms2glassmaterial.cpp:22), MS2UIMaterial (ms2uimaterial.cpp:18),
    /// MS2DecorationMaterial (ms2decorationmaterial.cpp:27) and MS2OuterGlowCharacterMaterial (its own shade tree calls the
    /// same stage, ms2outerglowcharactermaterial.cpp:139).</summary>
    public static bool UsesGlowModifier(string material) => material is "MS2StandardMaterial" or "MS2AlphaBoostMaterial"
        or "MS2CharacterMaterial" or "MS2CharacterSkinMaterial" or "MS2CharacterHairMaterial"
        or "MS2GlassMaterial" or "MS2UIMaterial" or "MS2DecorationMaterial" or "MS2OuterGlowCharacterMaterial";

    /// <summary>The block draws through one of the two shipped effect files' techniques (HoTechnique), not a standard
    /// material: it names one and is not swapped for MS2AlphaBoostMaterial. A shimmer block (ModelMesh.Shimmer) never does:
    /// the scene list skips it (ms2renderlistprocessor.cpp:198, :693) and the shimmer pass swaps its material for
    /// MS2ShimmerMaterial (MS2ShimmerSortProcessor, ApplyAndSetActiveMaterial, unit_14150c5e0.cpp:121-125, :165-169).</summary>
    public HoTechnique Ho => AlphaBoost || Mesh?.Shimmer == true ? null : HoTechnique.Of(Mesh?.Material);

    /// <summary>Under an _HO technique (<see cref="Ho"/>), the texture the pass reads for a map it samples that the block
    /// lacks (slot to file, null when none): the client sets no texture for it (NiD3DXEffectParameter::SetParameter returns
    /// ENTRYNOTFOUND without SetTexture, NiD3DXEffectParameter.cpp:862-881), and every technique of an effect file shares the
    /// file's one ID3DXEffect (NiD3DXEffectTechnique.cpp:66, GetRenderableEffect), so the pass reads the texture the last
    /// block drawn through that file set for the map. The map's texture transform is the identity (the block has none:
    /// NiD3DXEffectParameter.cpp:1755-1812). Taken here as the effect's own other drawn _HO blocks of the same file: when they
    /// carry that map with exactly one texture, it is lent (EffectScene.LendMissingMaps); else none, and the pass reads
    /// (0, 0, 0, 1), a NULL texture's value. With several, the client's pick depends on the draw order and is not known; in
    /// the data every Mask block that lacks its detail map has one candidate (lent) or none (HoMaterialTests census).
    /// STILL-OPEN: in the client the map also depends on the frame's draw order and on the other effects on screen.</summary>
    public Dictionary<string, string> Lent;

    /// <summary>The detail map's alpha multiplies the opacity: the active material is one the client builds as an
    /// MS2StandardMaterial (ModelData.IsStandardMaterial; NiRenderObject::LoadBinary builds the named material,
    /// NiRenderObject.cpp:385-399, :77-86), whose HandleDetailMap samples the detail alpha into m_pkDetailOpacity
    /// (ms2standardmaterial.cpp:681-694) and multiplies the opacity by it (:342-343). A block that names none is given the
    /// renderer's default material, an NiStandardMaterial (NiRenderObject.cpp:420-424; NiRenderer.cpp:49-54, nothing in the
    /// client calls SetDefaultMaterial), which takes the detail colour only (NiStandardMaterial::HandleDetailMap,
    /// NiStandardMaterial.cpp:4765-4774), as does SoftParticlesMaterial. The EffectUVDistortion*_HO and EffectDissolve*_HO
    /// names draw through their effect file's technique (<see cref="Ho"/>), which reads the detail map's red channel as a
    /// mask and not through this.
    /// MS2GlassMaterial and MS2ShimmerMaterial are MS2StandardMaterials too and keep that stage.</summary>
    public bool DetailOpacity => StandardLit;

    /// <summary>The client draws the block with an MS2StandardMaterial or one of its classes that keep its light and detail
    /// stages: the names of ModelData.IsStandardMaterial, MS2GlassMaterial (ms2glassmaterial.cpp:22) and, whatever the block
    /// names, MS2ShimmerMaterial for a shimmer block (see <see cref="Ho"/>).</summary>
    bool StandardLit => Mesh?.Shimmer == true || GlassMaterial || ModelData.IsStandardMaterial(ActiveMaterial);

    /// <summary>MS2GlassMaterial: its highlights raise the opacity (CalculateDiffuseOnlyAlpha, ms2materialnodelibrary.cpp:1457-1524).</summary>
    public bool GlassMaterial => Mesh?.Shimmer != true && ActiveMaterial == "MS2GlassMaterial";

    /// <summary>MS2CharacterHairMaterial, whose specular takes the hair's tangent map (custom map 1).</summary>
    public bool HairMaterial => CharacterMaterial && ActiveMaterial == "MS2CharacterHairMaterial";

    /// <summary>SoftParticlesMaterial: the block fades in front of the scene (ms2materiallibrary.cpp:297-307, softparticlesmaterial.cpp).</summary>
    public bool SoftParticles => Mesh?.Shimmer != true && ActiveMaterial == "SoftParticlesMaterial";

    /// <summary>The block has a specular: an enabled NiSpecularProperty (NiStandardMaterial.cpp:612-635), a colour that is or
    /// becomes other than black (a controller of target 2), and normals, without which no light is a directional or a point one.</summary>
    public bool SpecularLit => Ho == null && Mesh is { SpecularOn: true, Normals: not null }
        && (Mesh.Specular != null && (Mesh.Specular[0] != 0 || Mesh.Specular[1] != 0 || Mesh.Specular[2] != 0) || HasColor(2));

    /// <summary>The block has a sphere environment map to add (NiTextureEffect; it needs the normals).</summary>
    public bool EnvLit => Ho == null && Mesh is { EnvMap: not null, Normals: not null };

    /// <summary>The lights run per pixel: a character material always (MS2StandardMaterial types 1-3), any other with a normal
    /// or parallax map and tangents (NiStandardMaterial.cpp:640-675; ModelMesh.PixelLit).</summary>
    public bool PixelLit => Ho == null && (CharacterMaterial || Mesh is { PixelLit: true });

    /// <summary>The block draws with the lit surface form of the effect mesh shader (EffectInstance, FX_SURFACE): it has
    /// something the plain form leaves out. Never under a technique of <see cref="Ho"/>.</summary>
    public bool Surface => Ho == null && Mesh != null && (PixelLit || SpecularLit || EnvLit || GlassMaterial);

    bool HasColor(int target)
    {
        foreach (var c in Colors) if (c.Target == target) return true;
        return false;
    }

    /// <summary>The material's specular colour at effect time t, into <paramref name="spec"/> (as <see cref="Shade"/>'s colours). No allocation.</summary>
    public void SpecularAt(double t, bool started, double[] spec)
    {
        double[] s = null;
        foreach (var a in Colors)
            if (a.Target == 2 && (started || a.Ctl is not { Active: false })) s = a.Curve(a.Ctl != null ? a.Ctl.Local(t) : t);
        for (int i = 0; i < 3; i++) spec[i] = s != null ? s[i] : Mesh.Specular != null ? Mesh.Specular[i] : 0;
    }

    /// <summary>The block draws its glow mask into the glow target: it has a glow map and does not blend, or blends SRCALPHA /
    /// INVSRCALPHA (NiAlphaProperty 6 / 7), the client's glow-click rule for a mesh (FUN_1414cffc0,
    /// ms2materialswapprocessor.cpp:158-170; FUN_141567260, unit_141567000.cpp:158-168), as the field's (ModelBuilder.GlowMaterial).
    /// STILL-OPEN: a block drawn through an _HO technique (<see cref="Ho"/>) is left out here.</summary>
    public bool GlowMask => Ho == null && Mesh != null && Mesh.Textures.ContainsKey("glow")
        && (Mesh.AlphaFlags < 0 || (Mesh.AlphaFlags & 1) == 0 || (((Mesh.AlphaFlags >> 1) & 15) == 6 && ((Mesh.AlphaFlags >> 5) & 15) == 7));

    /// <summary>The material's emissive and specular colours at effect time t (NiMaterialColorController keys applied,
    /// Target 3 emissive, 2 specular; else the NiMaterialProperty's): the MATERIALEMISSIVE and MATERIALSPECULAR constants
    /// a technique of <see cref="Ho"/> reads (NiD3DShaderConstantMap.cpp:2165-2201). Their alpha is the material alpha,
    /// <see cref="Opacity"/>.</summary>
    public void HoColors(double t, bool started, double[] emi, double[] spec)
    {
        double[] e = null, s = null;
        foreach (var a in Colors)
        {
            if (a.Target != 2 && a.Target != 3) continue;
            if (!started && a.Ctl is { Active: false }) continue;   // it does not run (TimeCtl.Runs): Update returns before it sets a colour (NiMaterialColorController.cpp:71-85)
            var v = a.Curve(a.Ctl != null ? a.Ctl.Local(t) : t);
            if (a.Target == 3) e = v; else s = v;
        }
        var m = Mesh;
        for (int i = 0; i < 3; i++)
        {
            emi[i] = e != null ? e[i] : m.Emissive != null ? m.Emissive[i] : 0;
            spec[i] = s != null ? s[i] : m.Specular != null ? m.Specular[i] : 0;
        }
    }

    /// <summary>The material's colour terms at effect time t, NiMaterialColorController keys applied (Target 0 ambient, 1
    /// diffuse, 3 emissive): emi the emissive, dif the diffuse and amb the ambient colour.
    /// The client's diffuse coefficient is emissive + matAmbient * ambientAccum + matDiffuse * diffuseAccum
    /// (ComputeShadingCoefficients; NiStandardMaterial::HandleColorAccumulation, NiStandardMaterial.cpp:3677-3740), and the
    /// base map's colour is multiplied by it. The accumulators are the lights' (<see cref="LightForm"/>), which the shader
    /// adds per vertex, as the client's vertex lighting does, or per pixel (<see cref="PixelLit"/>).
    /// A mesh without any colour gets nothing from emissive and diffuse: an additive mesh lit only by its ambient colour
    /// (portal_b's Box01: ambient blue, diffuse and emissive black) draws that colour, not white.
    /// Without an NiMaterialProperty: diffuse white, emissive and ambient black.
    /// LightingE drops the light's ambient and diffuse terms (NiStandardMaterial.cpp:3719-3723), so the coefficient is the emissive
    /// colour alone: dif = amb = 0. The opacity then comes from the emissive constant's alpha (:4437-4444), which
    /// is the material alpha like the diffuse constant's (D3D11ShaderConstantMap.cpp:3216-3229, 3264-3276), so Opacity holds.
    /// The coefficient is not saturated: ComputeShadingCoefficients clamps only with m_bSaturateShading, which is false by
    /// default and never set (SetSaturateShading has no callers), so it may exceed 1.
    /// The terms the vertex colours replace (VertexColors) are left out here; the shader adds the vertex colour in
    /// their place (EffectInstance's mesh shader).</summary>
    public void Shade(double t, bool started, double[] emi, double[] dif, double[] amb)
    {
        double[] di = null, em = null, am = null;
        foreach (var a in Colors)
        {
            if (!started && a.Ctl is { Active: false }) continue;   // it does not run (TimeCtl.Runs): the static colour stays (NiMaterialColorController.cpp:71-85)
            var v = a.Curve(a.Ctl != null ? a.Ctl.Local(t) : t);
            if (a.Target == 0) am = v; else if (a.Target == 1) di = v; else if (a.Target == 3) em = v;
        }
        var m = Mesh;
        var vc = VertexColors;
        for (int i = 0; i < 3; i++)
        {
            double d = di != null ? di[i] : m.Diffuse != null ? m.Diffuse[i] : 1, e = em != null ? em[i] : m.Emissive != null ? m.Emissive[i] : 0;
            if (vc.Emissive) e = 0;
            if (vc.Diffuse) d = 0;
            emi[i] = e;
            if (LightingE) { dif[i] = 0; amb[i] = 0; continue; }
            dif[i] = d;
            amb[i] = vc.Ambient ? 0 : am != null ? am[i] : m.Ambient != null ? m.Ambient[i] : 0;
        }
    }

    /// <summary>How the field's lights shade the block: 0 not at all (LightingE: the emissive alone), 1 through Gamebryo's
    /// "Light" fragment, 2 through MS2's "MS2Light", 3 (<see cref="CharacterLight"/>) through "MS2CharacterLight".
    /// The lights reach an effect: CEffectService attaches every light entity (FlatModel 0x2c4767f5: the field's ambient
    /// and directional lights) to each effect root it keeps (AttachEntityLight, effectservice.cpp:1780-1810), and a skill
    /// effect's EffectNode passes them down with useLighting, true by default (LightUnaffectedNode::UpdateEffectsDownward,
    /// lightunaffectednode.cpp:75; nifeffectparam.cpp:353). The ambient light is the ambient accumulator's start
    /// (SCM_DEF_AMBIENTLIGHT, ms2standardmaterial.cpp:1675-1685). For the directional light, with N.L = max(0, N . -dir):
    /// 1, the renderer's default NiStandardMaterial (a block that names no material, or a non-MS2 one; ModelData.IsStandardMaterial):
    /// diffuseAccum += sun * N.L and ambientAccum += its ambient colour (the Light fragment, StandardMaterialNodeLibraryFragments.xml);
    /// 2, an MS2StandardMaterial of type 0 (MS2StandardMaterial and MS2AlphaBoostMaterial, MS2StandardMaterial::Init,
    /// ms2standardmaterial.cpp:1816-1850; HandleMS2Light :852-875): diffuseAccum += sun * N.L + its ambient colour * (1 - N.L),
    /// the ambient accumulator untouched (MS2Light, ms2materialnodelibrary.cpp:316-328).
    /// 3, the character types 1-3 (<see cref="CharacterMaterial"/>): MS2CharacterLight's half-Lambert and rim from the camera's
    /// light direction (ms2materialnodelibrary.cpp:1084-1440), i = half-Lambert + rim in place of N.L in form 2's sum.
    /// The field's point and spot lights come through the same fragments, each times its attenuation (the effect shader's LightDecl).
    /// A shimmer block draws with MS2ShimmerMaterial whatever it names, and that material and MS2GlassMaterial hand
    /// MS2StandardMaterial::Init a name of type 0 (ms2shimmermaterial.cpp:28, ms2glassmaterial.cpp): form 2, no character light.
    /// LIGHTING_E keeps the lights for a block with a specular, which that mode does not drop: its diffuse and ambient are 0
    /// in <see cref="Shade"/>.
    /// Without normals the directional lights are dropped (NiStandardMaterial.cpp:668-673) and the ambient light alone stays.</summary>
    public int LightForm => LightingE && !SpecularLit ? 0 : CharacterMaterial ? CharacterLight : StandardLit ? 2 : 1;

    /// <summary>The light form of the character materials (<see cref="LightForm"/>).</summary>
    public const int CharacterLight = 3;

    /// <summary>The block draws with a character material (MS2CharacterMaterial, its Skin and Hair forms and the Chaos names,
    /// <see cref="ModelData.StandardMaterialType"/> 1-3): the character light and ColorBoost (ms2standardmaterial.cpp:652-660). Not a shimmer block, drawn with MS2ShimmerMaterial.</summary>
    public bool CharacterMaterial => Mesh?.Shimmer != true && ModelData.StandardMaterialType(ActiveMaterial) > 0;

    /// <summary>The light form a block of an effect part draws with: <paramref name="form"/> (<see cref="LightForm"/>) when the
    /// part's root passes the field lights down, 0 when its &lt;attachInfo useLighting&gt; is false (EffectPart.UseLighting):
    /// the EffectNode stops the lights (lightunaffectednode.cpp), and with no light in the effect state both accumulators stay
    /// 0 (NiD3DShaderConstantMap.cpp:2334-2360), so the block draws its emissive alone as LightingE does.</summary>
    public static int PartLightForm(int form, bool useLighting) => useLighting ? form : 0;

    /// <summary>The ambient and diffuse accumulators of light form <paramref name="form"/> (<see cref="LightForm"/>) for one
    /// channel: the field's ambient light, the directional light's colour and ambient colour, and ndl = max(0, N . -dir), or for
    /// form 3 the character light's intensity (<see cref="CharacterIntensity"/>) in its place, which can go above 1.
    /// The effect shader's light_vert is this, per vertex.</summary>
    public static (double Amb, double Dif) Light(int form, bool normals, double ndl, double ambient, double sun, double sunAmbient)
    {
        if (form == 0) return (0, 0);
        if (!normals) return (ambient, 0);
        ndl = Math.Max(ndl, 0);
        return form == 1 ? (ambient + sunAmbient, sun * ndl) : (ambient, sun * ndl + sunAmbient * (1 - ndl));
    }

    /// <summary>MS2CharacterLight's intensity: the half-Lambert of the raw N.L with the rim added (character_lit, light_char).</summary>
    public static double CharacterIntensity(double ndl, double rim) => (0.5 * ndl + 0.5) * (0.5 * ndl + 0.5) + rim;
}

/// <summary>
/// A technique of the two effect files the client ships for the _HO material names (Resource/Shaders.m2d:
/// fx/effectuvdistortionmask_ho.fxo and fx/effectdissolve_ho.fxo). ShaderService creates the NiD3DXEffectShaderLibrary
/// over that folder (ShaderService.cpp:356-380; NiD3DXEffectShaderLibrary.cpp:405-417), each technique is a shader named
/// after it (NiD3DXEffectParser.cpp:504-505), and NiSingleShaderMaterialLibrary gives a block naming one that shader. Each
/// is one ps_2_0 / vs_1_1 pass with UsesNiRenderState 1 (the block's alpha, z-buffer and stencil properties apply) and
/// UsesNiLightState 0 (no lighting). Read from the compiled passes:
/// <list type="bullet">
/// <item>Mask (EffectUVDistortionMask*): every map reads texcoord 0 through its own texture transform (TEXTRANSFORM base,
/// detail, normal, glow). n = Normal.r; the base and glow maps are read at their uv + n * MATERIALPOWER (the glossiness);
/// b = pow(Base, 1.8) in all four channels; rgb = b.rgb * c0.rgb (+ Glow.rgb * c1.rgb * 10 for the Glow techniques);
/// a = saturate(Detail.r * b.a * c0.a * 5). c0 is MATERIALEMISSIVE (emissive rgb, material alpha), times the vertex colour
/// for the Particle techniques; c1 is MATERIALSPECULAR, times the vertex colour for ParticleGlowLife. The base map clamps
/// except in the Wrap techniques; the detail, normal and glow maps wrap.</item>
/// <item>Dissolve (EffectDissolve*): x = 2 * c0.a + Detail.r - 1; rgb = Base.rgb * c0.rgb + Gloss(1 - 2x, 0).rgb;
/// a = x * Base.a, not saturated. c0 is MATERIALEMISSIVE, times the vertex colour for DissolveParticle. The base and
/// detail maps take their texture transforms, the gloss map none; the base and gloss maps clamp, the detail map wraps.</item>
/// </list>
/// </summary>
public sealed class HoTechnique
{
    public readonly string Name;
    public readonly bool Dissolve;     // EffectDissolve*, else EffectUVDistortionMask*
    public readonly bool Glow;         // the glow map term (Mask only)
    public readonly bool Wrap;         // the base map wraps (Mask only)
    public readonly bool VertexColor;  // c0 is times the vertex colour (the Particle techniques)
    public readonly bool GlowVertexColor;  // c1 is times the vertex colour (ParticleGlowLife)

    /// <summary>The maps (ModelMesh.Textures slots) the pass samples: base, detail and gloss for Dissolve; base, detail and
    /// normal, and glow for the Glow techniques, for Mask.</summary>
    public readonly string[] Maps;

    HoTechnique(string name, bool dissolve, bool glow, bool wrap, bool vc, bool glowVc)
    {
        Name = name; Dissolve = dissolve; Glow = glow; Wrap = wrap; VertexColor = vc; GlowVertexColor = glowVc;
        Maps = dissolve ? new[] { "base", "detail", "gloss" } : glow ? new[] { "base", "detail", "normal", "glow" } : new[] { "base", "detail", "normal" };
    }

    /// <summary>The nine techniques, in the files' order.</summary>
    public static readonly HoTechnique[] All =
    {
        new("EffectUVDistortionMask_HO", false, false, false, false, false),
        new("EffectUVDistortionMaskGlow_HO", false, true, false, false, false),
        new("EffectUVDistortionMaskParticle_HO", false, false, false, true, false),
        new("EffectUVDistortionMaskParticleGlow_HO", false, true, false, true, false),
        new("EffectUVDistortionMaskParticleGlowLife_HO", false, true, false, true, true),
        new("EffectUVDistortionMaskWrap_HO", false, false, true, false, false),
        new("EffectUVDistortionMaskGlowWrap_HO", false, true, true, false, false),
        new("EffectDissolve_HO", true, false, false, false, false),
        new("EffectDissolveParticle_HO", true, false, false, true, false),
    };

    /// <summary>The technique of that name, or null (every shipped block spells it as the technique does).</summary>
    public static HoTechnique Of(string name)
    {
        if (name == null) return null;
        foreach (var h in All) if (h.Name == name) return h;
        return null;
    }
}

public enum EmitterKind { Mesh, Box, Sphere, Cylinder, Other }

/// <summary>NiPSMeshEmitter::MeshEmissionType (NiPSMeshEmitter.h:58-75).</summary>
public enum MeshEmitFrom { Vertices, FaceCenter, EdgeCenter, FaceSurface, EdgeSurface }

/// <summary>NiPSMeshEmitter::InitialVelocityType (NiPSMeshEmitter.h:80-98).</summary>
public enum MeshVelocity { Normals, Random, Direction }

/// <summary>An animated float: the curve read at the controller's time.</summary>
public sealed class EmitterAnim
{
    public Func<double, double> Curve; public TimeCtl Ctl;
    public double At(double t) => Curve(Ctl.Local(t));
}

/// <summary>The emitter values an NiPSEmitterFloatCtlr can drive, in <see cref="EmitterDef.Anims"/>'s order.</summary>
public enum EmitterField { Speed, SpeedVar, SpeedFlipRatio, Declination, DeclinationVar, PlanarAngle, PlanarAngleVar, Size, SizeVar, Lifespan, LifespanVar, RotAngle, RotAngleVar, RotSpeed, RotSpeedVar }

/// <summary>An emitter's values at one time (<see cref="EmitterDef.At"/>).</summary>
public struct EmitterValues
{
    public double Speed, SpeedVar, SpeedFlipRatio, Declination, DeclinationVar, PlanarAngle, PlanarAngleVar, Size, SizeVar, Lifespan, LifespanVar;
    public double RotAngle, RotAngleVar, RotSpeed, RotSpeedVar;
}

public sealed class EmitterDef
{
    public EmitterKind Kind; public string Name; public int Node = -1;
    public double Speed, SpeedVar, SpeedFlipRatio, Declination, DeclinationVar, PlanarAngle, PlanarAngleVar, Size, SizeVar, Lifespan, LifespanVar;
    public double RotAngle, RotAngleVar, RotSpeed, RotSpeedVar; public Vec3 RotAxis; public bool RandomRotSpeedSign, RandomRotAxis;
    public double Width, Height, Depth, Radius;
    /// <summary>Mesh emitter: its usable mesh refs in file order (null when it has none). The client picks one of its refs at
    /// random per particle (NiUnitRandom() * count, NiPSMeshEmitter.cpp:103-125); a null pick is <see cref="MeshNullShare"/>.</summary>
    public MeshSource[] MeshSources;
    public MeshEmitFrom MeshEmission;            // NiPSMeshEmitter "Mesh Emission Type"
    public MeshVelocity MeshVelocityType;        // NiPSMeshEmitter "Initial Velocity Type"
    /// <summary>Mesh emitter: the share of its mesh refs that are null. The client picks one ref at random per particle
    /// and a null pick (or no refs at all) creates no particle (NiPSMeshEmitter.cpp:103-125, ComputeInitialPositionAndVelocity
    /// false, NiPSEmitter.cpp:165-183 continue); 1 means the emitter emits nothing.</summary>
    public double MeshNullShare;
    public Func<double, double> Rate; public TimeCtl RateCtl;           // births per second (NiPSEmitParticlesCtlr)
    public Func<double, double> On; public TimeCtl OnCtl;               // emitter active
    /// <summary>True when the NIF's <c>NiPSEmitParticlesCtlr</c> carries <c>MANAGERCONTROLLED_MASK</c> (0x20):
    /// <c>NiPSEmitParticlesCtlr::Update</c> (NiPSEmitParticlesCtlr.cpp:86) returns immediately so it only emits when an active
    /// KF sequence feeds its evaluators through <c>UpdateValue</c> (:95-137). An inactive one of a nif that is not started
    /// (<see cref="TimeCtl.Runs"/>) returns there too.</summary>
    public bool ManagerControlled;
    /// <summary>The emitter-active track's keys when it has any (null otherwise): the births are then counted over each
    /// step's span of scaled time by walking these keys (<see cref="Births"/>), so an emitter that is on only between two
    /// keys a step apart (a burst: on at 0, off at 1e-5, at a rate of 200000) still emits.</summary>
    public BoolTrack OnKeys;

    /// <summary>The particles born between scaled times <paramref name="last"/> and <paramref name="cur"/> of the emitter
    /// controller (OnCtl, which RateCtl shares), as NiPSEmitParticlesCtlr::UpdateParticleSystem walks its emitter-active keys
    /// (NiPSEmitParticlesCtlr.cpp:374-559, the keyed path, not manager controlled; also UpdateParticleSystemEval :830-1095
    /// for sequence evaluators): for each on/off key pair in the span it counts with EmitParticles (:1098-1143) at the birth
    /// rate at the pair's middle, or at <paramref name="cur"/> when the pair goes past it. A step whose scaled time goes back
    /// (a looped controller) walks to the last key and on from the first. Allocates nothing.</summary>
    public int Births(double last, double cur) => Births(OnKeys, Rate, last, cur);

    /// <summary>Keyed <c>EmitterActive</c> birth count over [<paramref name="last"/>, <paramref name="cur"/>]
    /// (<c>NiPSEmitParticlesCtlr::UpdateParticleSystem</c> :374-625, <c>UpdateParticleSystemEval</c> :830-1095). Allocates nothing.</summary>
    public static int Births(BoolTrack k, Func<double, double> rate, double last, double cur)
    {
        if (k == null || rate == null) return 0;
        var times = k.Times; var vals = k.Values; int n = times.Length;
        if (n == 0) return 0;
        float fScaled = (float)cur, fLast = (float)last;
        bool lastActive = k.At(fLast);                       // m_bLastActive, GenInterp at the last update's time
        int total = 0;
        // the client loops until the span is covered; the bound only guards a key array it never makes
        for (int guard = 0; guard < 4 * n + 4; guard++)
        {
            bool looped = fLast > fScaled;
            int s;
            if (lastActive)
            {
                // the start key: the one after the last off key at or before the last time
                for (s = n; s > 0; s--) if (times[s - 1] <= fLast && !vals[s - 1]) break;
            }
            else
            {
                for (s = 0; s < n; s++) if (times[s] > fLast && (looped || times[s] <= fScaled) && vals[s]) break;
                if (s == n)
                {
                    if (!looped) return total;
                    for (s = 0; s < n; s++) if (times[s] < fScaled && vals[s]) break;
                    if (s == n) return total;
                }
            }
            int e;
            for (e = s; e < n; e++) if (!vals[e]) break;
            if (e == n) e--;
            float start = (float)times[s], stop = (float)times[e];
            float curT, lastT, emitStop; double rateAt;
            if (looped)
            {
                if (stop > fLast) { curT = (float)times[n - 1]; lastT = fLast; emitStop = stop; }
                else { curT = fScaled; lastT = (float)times[0]; emitStop = stop < fScaled ? stop : fScaled; }
                rateAt = start + (emitStop - start) * 0.5f;
            }
            else if (stop < fScaled) { curT = stop; lastT = fLast; emitStop = stop; rateAt = start + (stop - start) * 0.5f; }
            else { curT = fScaled; lastT = fLast; emitStop = stop; rateAt = fScaled; }
            total += EmitCount((float)rate(rateAt), curT, lastT, start, emitStop);
            if (stop < fScaled) { fLast = curT; lastActive = k.At(fLast); }
            else return total;
        }
        return total;
    }

    /// <summary>Posed-active <c>EmitterActive</c> birth count over [<paramref name="last"/>, <paramref name="cur"/>]
    /// (<c>NiPSEmitParticlesCtlr::UpdateParticleSystemEval</c>, NiPSEmitParticlesCtlr.cpp:705-813): when
    /// <c>EmitterActive</c> is posed <c>true</c>, emits from a posed or keyed <c>BirthRate</c> (handling sequence loop when
    /// <paramref name="last"/> &gt; <paramref name="cur"/>). Allocates nothing.</summary>
    public static int PosedBirths(Func<double, double> rate, bool ratePosed, double rateBegin, double rateEnd, double last, double cur)
    {
        if (rate == null) return 0;
        float fLast = (float)last, fScaled = (float)cur;
        if (ratePosed)
        {
            if (fLast > fScaled) fLast = 0f;
            return EmitCount((float)rate(0), fScaled, fLast, 0f, fScaled);
        }
        float begin = (float)rateBegin, end = (float)rateEnd;
        int total = 0;
        if (fLast > fScaled)
        {
            total += EmitCount((float)rate(fLast + (end - fLast) * 0.5f), end, fLast, begin, end);
            fLast = begin;
        }
        total += EmitCount((float)rate(fLast + (fScaled - fLast) * 0.5f), fScaled, fLast, begin, fScaled);
        return total;
    }

    /// <summary>NiPSEmitParticlesCtlr::EmitParticles (NiPSEmitParticlesCtlr.cpp:1098-1143): the births of an on span from
    /// <paramref name="emitStart"/> to <paramref name="emitStop"/> between the last and current times, in float as the client counts.</summary>
    public static int EmitCount(float birthRate, float curTime, float lastTime, float emitStart, float emitStop)
    {
        if (!(birthRate > 0f && emitStart < emitStop && curTime > emitStart && lastTime < emitStop)) return 0;
        float curDelta = curTime <= emitStop ? curTime - emitStart : emitStop - emitStart;
        float lastDelta = lastTime >= emitStart ? lastTime - emitStart : 0f;
        uint now = (uint)(float)(birthRate * curDelta), before = (uint)(float)(birthRate * lastDelta);
        return (int)(now - before);
    }
    /// <summary>The emitter's float controllers by <see cref="EmitterField"/>, or null when it has none. Each NiPSEmitterFloatCtlr
    /// stores its interpolator's value at its scaled time into one emitter value through a plain setter (SetTargetFloatValue,
    /// e.g. NiPSEmitterSpeedCtlr.cpp:40 SetSpeed, NiPSEmitter.inl:33), so the emitter emits with the animated value.
    /// The Radius controllers drive the particle size (NiPSEmitterRadiusCtlr.cpp:40 SetSize, RadiusVar SetSizeVar), not a volume radius.</summary>
    public EmitterAnim[] Anims;

    /// <summary>The values at effect time t: the stored ones, each with a controller replaced by its value. Allocates nothing.</summary>
    public EmitterValues At(double t)
    {
        var v = new EmitterValues
        {
            Speed = Speed, SpeedVar = SpeedVar, SpeedFlipRatio = SpeedFlipRatio, Declination = Declination, DeclinationVar = DeclinationVar,
            PlanarAngle = PlanarAngle, PlanarAngleVar = PlanarAngleVar, Size = Size, SizeVar = SizeVar, Lifespan = Lifespan, LifespanVar = LifespanVar,
            RotAngle = RotAngle, RotAngleVar = RotAngleVar, RotSpeed = RotSpeed, RotSpeedVar = RotSpeedVar,
        };
        var a = Anims;
        if (a == null) return v;
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] == null) continue;
            double x = a[i].At(t);
            switch ((EmitterField)i)
            {
                case EmitterField.Speed: v.Speed = x; break;
                case EmitterField.SpeedVar: v.SpeedVar = x; break;
                case EmitterField.SpeedFlipRatio: v.SpeedFlipRatio = x; break;
                case EmitterField.Declination: v.Declination = x; break;
                case EmitterField.DeclinationVar: v.DeclinationVar = x; break;
                case EmitterField.PlanarAngle: v.PlanarAngle = x; break;
                case EmitterField.PlanarAngleVar: v.PlanarAngleVar = x; break;
                case EmitterField.Size: v.Size = x; break;
                case EmitterField.SizeVar: v.SizeVar = x; break;
                case EmitterField.Lifespan: v.Lifespan = x; break;
                case EmitterField.LifespanVar: v.LifespanVar = x; break;
                case EmitterField.RotAngle: v.RotAngle = x; break;
                case EmitterField.RotAngleVar: v.RotAngleVar = x; break;
                case EmitterField.RotSpeed: v.RotSpeed = x; break;
                default: v.RotSpeedVar = x; break;
            }
        }
        return v;
    }

    /// <summary>A triangle list of <paramref name="count"/> indices from <paramref name="start"/> of the INDEX stream, or null
    /// when the range is outside the stream, is not whole triangles or holds an index at or past
    /// <paramref name="vertexCount"/>; a null list makes the emitter emit from vertices.</summary>
    public static int[] Triangles(double[] index, int start, int count, int vertexCount)
    {
        if (start < 0 || count < 3 || count % 3 != 0 || start > index.Length - count) return null;
        var t = new int[count];
        for (int i = 0; i < count; i++)
        {
            double x = index[start + i];
            if (!(x >= 0 && x < vertexCount)) return null;
            t[i] = (int)x;
        }
        return t;
    }

    /// <summary>The triangles a mesh emitter picks from on a strip mesh (Primitive Type 1): <paramref name="count"/> indices
    /// from <paramref name="start"/> are one strip of count - 2 triangles. NiPSMeshEmitter::ComputeIndices (NiPSMeshEmitter.cpp:
    /// 713-760) reads triangle t as kIndicesIter[t][0..2], through the index iterator NiDataStreamPrimitiveLock::BeginIndexed16/32
    /// makes. For a strip that iterator steps 1 index, takes 3, and reverses odd windings (CreateIndexedIteratorHelper,
    /// NiDataStreamPrimitiveLock.inl:35-39); the random-access operator[] marks triangle t odd by t &amp; 1 and the primitive's
    /// operator[] then returns its first two swapped (NiTPrimitiveRandomAccessIterator.h:79-93, 269-285). So triangle t is
    /// (s[t], s[t+1], s[t+2]) on even t and (s[t+1], s[t], s[t+2]) on odd t; the degenerate ones stay, since the pick counts
    /// them and then steps past them
    /// (<see cref="MeshSource.Pick"/>). Null as <see cref="Triangles"/>: a range outside the stream, under 3 indices, or an index
    /// at or past <paramref name="vertexCount"/>.</summary>
    public static int[] StripTriangles(double[] index, int start, int count, int vertexCount)
    {
        if (start < 0 || count < 3 || start > index.Length - count) return null;
        var t = new int[(count - 2) * 3];
        for (int i = 0; i < count; i++)
        {
            double x = index[start + i];
            if (!(x >= 0 && x < vertexCount)) return null;
        }
        for (int q = 0; q < count - 2; q++)
        {
            int odd = q & 1;
            t[q * 3] = (int)index[start + q + odd];
            t[q * 3 + 1] = (int)index[start + q + 1 - odd];
            t[q * 3 + 2] = (int)index[start + q + 2];
        }
        return t;
    }

    /// <summary>The emitter-space direction for a declination and planar angle (variances already applied):
    /// NiPSEmitter::ComputeDirection (NiPSEmitter.inl:267-311). Declination 0 is +Z. A pre-RPI system (NiPSParticleSystem
    /// "Pre RPI") uses (sin dec cos plan, sin dec sin plan, cos dec); otherwise the RPI method (cos dec sin plan, -sin dec,
    /// cos dec cos plan).</summary>
    public static Vec3 Direction(double dec, double plan, bool preRpi)
    {
        if (dec == 0) return new Vec3(0, 0, 1);
        double sd = Math.Sin(dec), cd = Math.Cos(dec), sp = Math.Sin(plan), cp = Math.Cos(plan);
        return preRpi ? new Vec3(sd * cp, sd * sp, cd) : new Vec3(cd * sp, -sd, cd * cp);
    }
}

/// <summary>One submesh of a mesh emitter's mesh: its vertices, normals and triangles, counted from the submesh's own
/// first vertex, and for a skinned mesh each vertex's four bone weights and bones.</summary>
public sealed class MeshPart
{
    public float[] Positions;                    // xyz per vertex (a skinned mesh's bind pose, POSITION_BP)
    public float[] Normals;                      // xyz per vertex (NORMAL_BP when skinned), or null
    public int[] Triangles;                      // triangle list indices, or null: the part emits from vertices
    /// <summary>Skinned: 4 weights per vertex: the stream's first three and the fourth as 1 - w0 - w1 - w2, unclamped, for
    /// a stream of three or of four (NiSkinningMeshModifier::DeformVertexTemp, NiSkinningMeshModifier.cpp:1399-1403).</summary>
    public float[] Weights;
    /// <summary>Skinned: 4 bones per vertex, each an index into <see cref="MeshSource.BoneNodes"/>: the blend index read
    /// through the submesh's BONE_PALETTE region when the mesh has one.</summary>
    public int[] Bones;
}

/// <summary>
/// One mesh ref of a NiPSMeshEmitter.
/// - Unskinned: one part, submesh 0 of each stream (NiDataStreamElementLock with GetRegionForSubmesh(0);
///   ComputeIndices(kIndicesLock, 0, ...), NiPSMeshEmitter.cpp:281/356). Its points are in the mesh's own space.
/// - Skinned (the mesh has an NiSkinningMeshModifier): one part per submesh, one picked at random per particle
///   (EmitFromSkinnedVertex / Face / Edge, NiPSMeshEmitter.cpp:446-605). Each vertex the pick uses is deformed by its bones
///   (DeformVertex: sum of w_b * WorldToSkin * BoneWorld_b * SkinToBone_b applied to the bind position; the normal by the
///   same blend without translation, made unit), with WorldToSkin = SkeletonTransform * World(skeleton root)^-1
///   (NiSkinningMeshModifier.inl:58-65). The deformed points are again in the mesh's own space.
/// The caller then maps mesh space into the system (TransformIntoCoordinateSpace: PSysWorld^-1 * MeshWorld,
/// NiPSMeshEmitter.cpp:770-823).
/// </summary>
public sealed class MeshSource
{
    public int Node = -1;                        // the mesh's node
    public MeshPart[] Parts;
    public int[] BoneNodes;                      // skinned: the skin's "Bones" as scene nodes; null when unskinned
    public Xform[] BoneBinds;                    // skinned: each bone's "Bone Transforms" entry (skin to bone)
    public Xform SkinFrame = Xform.Identity;     // skinned: the skin's "Skeleton Transform" (root bone parent to skin)
    public int SkinRoot = -1;                    // skinned: the skin's "Skeleton Root" node
    public bool Skinned => BoneNodes != null;

    /// <summary>Skinned: each bone's <see cref="BoneBinds"/> entry (skin to bone) and <see cref="SkinFrame"/> as row-vector
    /// matrices (<see cref="Matrix"/>), made once by the reader so the per-frame bone matrices do not rebuild them.</summary>
    public Matrix4x4[] SkinToBone;
    public Matrix4x4 SkinFrameMatrix = Matrix4x4.Identity;

    /// <summary>The bone matrices one deform reads (<see cref="Deform"/>): bone <c>b</c>'s
    /// <see cref="BoneMatrix"/> this frame.</summary>
    public interface IBoneMatrices { Matrix4x4 Bone(int b); }

    /// <summary><paramref name="x"/> as a System.Numerics row-vector matrix: <c>Vector3.Transform(p, Matrix(x)) == x.Apply(p)</c>.</summary>
    public static Matrix4x4 Matrix(Xform x)
    {
        var r = x.R; double s = x.S;
        return new Matrix4x4((float)(r[0] * s), (float)(r[3] * s), (float)(r[6] * s), 0,
                             (float)(r[1] * s), (float)(r[4] * s), (float)(r[7] * s), 0,
                             (float)(r[2] * s), (float)(r[5] * s), (float)(r[8] * s), 0,
                             (float)x.T.X, (float)x.T.Y, (float)x.T.Z, 1);
    }

    /// <summary>WorldToSkin from the skeleton root's world this frame: Skeleton Transform * World(skeleton root)^-1
    /// (NiSkinningMeshModifier::GetWorldToSkinTransform, NiSkinningMeshModifier.inl:58-65).</summary>
    public Matrix4x4 WorldToSkin(in Matrix4x4 rootWorld)
    {
        Matrix4x4.Invert(rootWorld, out var inv);
        return inv * SkinFrameMatrix;
    }

    /// <summary>Bone <paramref name="b"/>'s matrix from its world this frame: WorldToSkin * BoneWorld * SkinToBone
    /// (NiCalculateBoneMatricesKernel.cpp:43-50; row-vector order, so the skin-to-bone step is applied first).</summary>
    public Matrix4x4 BoneMatrix(int b, in Matrix4x4 boneWorld, in Matrix4x4 worldToSkin) => SkinToBone[b] * boneWorld * worldToSkin;

    /// <summary>
    /// NiSkinningMeshModifier::DeformVertex (NiSkinningMeshModifier.cpp:1422-1434) on vertex <paramref name="k"/> of a skinned
    /// part: the weighted sum of its four bones' matrices (<see cref="BoneMatrix"/>, read through <paramref name="bones"/>)
    /// applied to the bind position, and to the bind normal without translation, made unit. The point is in the mesh's own
    /// space. Allocates nothing.
    /// </summary>
    public static void Deform<T>(MeshPart part, int k, ref T bones, out Vector3 pos, out Vector3 normal) where T : struct, IBoneMatrices
    {
        var p = part.Positions; var nm = part.Normals;
        var m = default(Matrix4x4);
        for (int j = 0; j < 4; j++)
        {
            float w = part.Weights[k * 4 + j];
            if (w == 0) continue;
            m += bones.Bone(part.Bones[k * 4 + j]) * w;
        }
        pos = Vector3.Transform(new Vector3(p[k * 3], p[k * 3 + 1], p[k * 3 + 2]), m);
        normal = nm != null && nm.Length == p.Length ? Vector3.TransformNormal(new Vector3(nm[k * 3], nm[k * 3 + 1], nm[k * 3 + 2]), m) : Vector3.Zero;
        float l = normal.LengthSquared();
        if (l > 0) normal /= MathF.Sqrt(l);
    }

    /// <summary>
    /// The vertices and weights of one emission point: the point is <paramref name="la"/> v[a] + <paramref name="lb"/> v[b]
    /// + <paramref name="lc"/> v[c] in the returned part (b and c are -1 when unused), the client's picks
    /// (NiPSMeshEmitter.cpp:187-605):
    /// - the part: one at random when there are several (a skinned mesh's submeshes);
    /// - vertices: a random vertex;
    /// - faces: a random non-degenerate triangle (ComputeIndices, NiPSMeshEmitter.cpp:706-760, at most 6 steps past
    ///   degenerate ones); face centre is the centroid, face surface the point v0 + sqrt(r1) (r2 (v2 - v0) - (v1 - v0)) + (v1 - v0);
    /// - edges: one of the triangle's three edges (NiRand() % 3); edge centre is the midpoint, edge surface v0 + (v1 - v0) r.
    /// A part without indices emits from vertices. Draws from <paramref name="rng"/> only; allocates nothing.
    /// </summary>
    public MeshPart Pick(MeshEmitFrom from, Random rng, out int a, out int b, out int c, out double la, out double lb, out double lc)
    {
        var parts = Parts;
        var part = parts.Length == 1 ? parts[0] : parts[Math.Min((int)(rng.NextDouble() * parts.Length), parts.Length - 1)];
        var ix = part.Triangles;
        b = c = -1; lb = lc = 0;
        if (ix == null || ix.Length < 3) from = MeshEmitFrom.Vertices;
        if (from == MeshEmitFrom.Vertices)
        {
            int nv = part.Positions.Length / 3;
            a = Math.Min((int)(rng.NextDouble() * nv), nv - 1);
            la = 1;
            return part;
        }
        int nt = ix.Length / 3, tri = Math.Min((int)(rng.NextDouble() * nt), nt - 1);
        for (int scan = 0; scan < 6; scan++)
        {
            if (ix[tri * 3] != ix[tri * 3 + 1] && ix[tri * 3] != ix[tri * 3 + 2] && ix[tri * 3 + 1] != ix[tri * 3 + 2]) break;
            if (++tri >= nt) tri = 0;
        }
        a = ix[tri * 3]; b = ix[tri * 3 + 1]; c = ix[tri * 3 + 2];
        switch (from)
        {
            case MeshEmitFrom.FaceCenter: la = lb = lc = 1.0 / 3; break;
            case MeshEmitFrom.FaceSurface:
            {
                double sq = Math.Sqrt(rng.NextDouble()), r2 = rng.NextDouble();
                lb = 1 - sq; lc = sq * r2; la = sq - lc;
                break;
            }
            default:
                switch (rng.Next(3))
                {
                    case 1: a = b; b = c; break;
                    case 2: b = c; break;
                }
                c = -1;
                if (from == MeshEmitFrom.EdgeCenter) la = lb = 0.5;
                else { lb = rng.NextDouble(); la = 1 - lb; }
                break;
        }
        return part;
    }

    /// <summary>An unskinned mesh's start point and, for <see cref="MeshVelocity.Normals"/>, its direction, both in the
    /// mesh's own space (EmitFromVertex / EmitFromFace / EmitFromEdge, NiPSMeshEmitter.cpp:187-440): the point of
    /// <see cref="Pick"/>, and the picked vertex's normal or the unit mean of the picked triangle's or edge's normals through
    /// <see cref="NormalDirection"/>. Returns false when the velocity type is not normals or the part has no normals (the client
    /// then uses the emitter direction, NiPSMeshEmitter.cpp:230-238). On a skinned mesh it gives the bind pose. Allocates nothing.</summary>
    public bool Sample(MeshEmitFrom from, MeshVelocity velocity, Random rng, double declinationVar, double planarAngleVar, out Vec3 pos, out Vec3 dir)
    {
        var part = Pick(from, rng, out int a, out int b, out int c, out double la, out double lb, out double lc);
        var p = part.Positions;
        pos = At(p, a) * la;
        if (b >= 0) pos += At(p, b) * lb;
        if (c >= 0) pos += At(p, c) * lc;
        dir = default;
        var nm = part.Normals;
        if (velocity != MeshVelocity.Normals || nm == null || nm.Length != p.Length) return false;
        var n = At(nm, a);
        if (b >= 0) n += At(nm, b);
        if (c >= 0) n += At(nm, c);
        if (b >= 0) n = Unit(n);
        dir = NormalDirection(n, declinationVar, planarAngleVar, rng);
        return true;
    }

    /// <summary>Element <paramref name="k"/> of an xyz array.</summary>
    public static Vec3 At(float[] xyz, int k) => new(xyz[k * 3], xyz[k * 3 + 1], xyz[k * 3 + 2]);

    /// <summary>NiPSMeshEmitter::ComputeDirection (NiPSMeshEmitter.inl:100-108) on a mesh normal: x += declination var * s1,
    /// z += planar angle var * s2 (s in [-1, 1]), then made unit.</summary>
    public static Vec3 NormalDirection(Vec3 n, double declinationVar, double planarAngleVar, Random rng) =>
        Unit(new Vec3(n.X + declinationVar * (2 * rng.NextDouble() - 1), n.Y, n.Z + planarAngleVar * (2 * rng.NextDouble() - 1)));

    public static Vec3 Unit(Vec3 v)
    {
        double l = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        return l > 0 ? v * (1 / l) : v;
    }
}

public enum ForceKind { Bomb, Gravity, Drag, Other }

public sealed class ForceDef
{
    public ForceKind Kind; public string Name, Type; public bool Active = true;
    public Vec3 Axis; public double Strength, Decay, DeltaV, Percentage; public int ForceType;
    /// <summary>NiPSGravityForce's random push per particle: nif.xml Turbulence, and Turbulence Scale (1 by default).</summary>
    public double Turbulence, TurbulenceScale = 1;
    /// <summary>NiPSBombForce: DecayType 0 none, 1 linear, 2 exponential; SymmType 0 spherical, 1 cylindrical, 2 planar
    /// (NiPSForceDefinitions.h:93-133). Node is the force's object: the "Gravity Object", the "Bomb Object" or the
    /// "Drag Object". A force without one does nothing: its Update returns false and the forces step leaves it out of the
    /// kernel's data (NiPSGravityForce.cpp:65-79, NiPSBombForce.cpp:63-66, NiPSDragForce.cpp:61-64,
    /// NiPSSimulatorForcesStep.cpp:186-226). A drag with Percentage &lt;= 0 is left out the same way.</summary>
    public int DecayType, SymmType, Node = -1;
    /// <summary>NiPSDragForce range: full drag inside Range, fading linearly to none at RangeFalloff.</summary>
    public double Range = float.MaxValue, RangeFalloff = float.MaxValue;
    public Func<double, double> On; public TimeCtl OnCtl;
    /// <summary>True when the NIF's <c>NiPSForceActiveCtlr</c> carries <c>MANAGERCONTROLLED_MASK</c> (0x20):
    /// <c>NiPSForceBoolCtlr::Update</c> (NiPSForceBoolCtlr.cpp:90) returns immediately so it only changes when a KF sequence
    /// drives <c>UpdateValue</c> (:112-120). The same for one that does not run (<see cref="TimeCtl.Runs"/>).</summary>
    public bool ManagerControlled;
    /// <summary>A gravity force's NiPSGravityStrengthCtlr, or null: it stores its value as the strength (SetTargetFloatValue,
    /// NiPSGravityStrengthCtlr.cpp:72, NiPSGravityForce::SetStrength).</summary>
    public EmitterAnim StrengthAnim;
    public double StrengthAt(double t) => StrengthAnim != null ? StrengthAnim.At(t) : Strength;
}

/// <summary>A particle collider (NiPSPlanarCollider / NiPSSphericalCollider, read by NiPSCollider::LoadBinary and the two
/// LoadBinary overrides). The colliders step hands the kernel only the active ones (NiPSSimulatorCollidersStep::Update,
/// NiPSSimulatorCollidersStep.cpp:231-262). Node is the "Collider Object", -1 without one: a plane without one stays
/// through the system's origin with its own axes and size, a sphere at the system's origin with its own radius
/// (NiPSPlanarCollider::Update, NiPSPlanarCollider.cpp:72-128; NiPSSphericalCollider.cpp:41-44, :80-92).</summary>
public sealed class ColliderDef
{
    public bool Sphere, Active = true, SpawnOnCollide, DieOnCollide;
    public double Bounce = 1, Width = 1, Height = 1, Radius = 1;
    public Vec3 XAxis = new(1, 0, 0), YAxis = new(0, 1, 0);
    public int Node = -1, Spawner = -1; public string Type;
    /// <summary>The "Collider Object" block as the file has it, -1 without one; Node is its scene node, -1 when it is not one.</summary>
    public int ObjectBlock = -1;
}

public sealed class ParticleSystemDef
{
    public int Node; public string Name;
    public List<EmitterDef> Emitters = new();
    public List<ForceDef> Forces = new();
    public (double t, double v)[] SizeKeys = Array.Empty<(double, double)>();
    public (double t, byte r, byte g, byte b, byte a)[] ColorKeys = Array.Empty<(double, byte, byte, byte, byte)>();
    public double GrowTime, ShrinkTime; public int GrowGeneration, ShrinkGeneration;
    public bool Aligned;                         // NiPSAlignedQuadGenerator (AlignedQuad) vs NiPSFacingQuadGenerator
    public double ScaleAmountU, ScaleLimitU, ScaleRestU, ScaleAmountV, ScaleLimitV, ScaleRestV, CenterU, CenterV;
    /// <summary>The system's quad alignment (AlignedQuad): "Normal Method" / "Up Method" (AlignMethod, ALIGN_CAMERA when
    /// absent) and their directions, read by NiPSParticleSystem::LoadBinary; HasRotations: "Has Rotations", the system
    /// keeps rotation angles (without them the kernels take no rotation).</summary>
    public int NormalMethod = AlignedQuad.Camera, UpMethod = AlignedQuad.Camera; public Vec3 NormalDirection, UpDirection;
    public bool HasRotations = true;
    /// <summary>"Has Rotation Axes": the system keeps a rotation axis per particle (the emitter's, or a random one:
    /// NiPSEmitter.cpp:248-260), which the mesh-align kernel turns the particle about (MeshAlign).</summary>
    public bool HasRotationAxes;
    /// <summary>The aligned quads' texture animation (AlignedQuad.TexAnim): the generator's flipbook fields, used only when the
    /// system has "Has Animated Textures" (NiPSAlignedQuadGenerator.cpp:325-337); without it every quad shows the whole texture.</summary>
    public bool AnimatedTextures, UVScrolling, PingPong;
    public int FramesAcross = 1, FramesDown = 1, NumFrames, InitialFrame; public double InitialFrameVar, NumFramesVar, InitialTime, FinalTime = 1;
    public string Texture;                       // base texture file (or the first shader map)
    public int AlphaFlags = -1;                  // NiAlphaProperty flags of the system
    public bool Additive => AlphaFlags >= 0 && ((AlphaFlags >> 5) & 15) == 0 && (AlphaFlags & 1) != 0;
    /// <summary>How the quads meet the target (<see cref="BlendForms.Of"/>): ONE / ONE (AddUnweighted) adds their colour
    /// whatever its opacity.</summary>
    public BlendForm Blend => BlendForms.Of(AlphaFlags);
    public int MaxParticles = 100; public bool WorldSpace;
    /// <summary>The system's NiPSBoundUpdater (its "Generator" field): whether it has one, its "Update Skip" (-1 = auto,
    /// NiPSBoundUpdater::AUTO_SKIP_UPDATE), and the system's stored model bound ("Bounding Sphere": centre xyz, radius; null
    /// if absent). With the updater the client rebuilds the model bound from the live particles at each simulation
    /// (NiPSBoundUpdater::UpdateBound, NiPSBoundUpdater.cpp:39-165; ParticleBound); without it the stored bound stays.</summary>
    public bool HasBoundUpdater; public short BoundSkip; public float[] Bound;
    /// <summary>The "Max Num Particles" as the file has it (the auto skip reads it, NiPSBoundUpdater.cpp:62-65).</summary>
    public long MaxParticlesInFile = 100;
    public bool PreRpi = true;                   // "Pre RPI": the emitters' direction method (EmitterDef.Direction)
    /// <summary>An NiPSResetOnLoopCtlr on the system: its time always loops (it sets the LOOP cycle at each update), and when
    /// it wraps the system is reset, every particle gone (NiPSResetOnLoopCtlr::Update, NiPSResetOnLoopCtlr.cpp;
    /// NiPSParticleSystem::ResetParticleSystem, NiPSParticleSystem.cpp:217-234; a mesh system's clones go back to their
    /// pools, NiPSMeshParticleSystem.cpp:174-201). Null without one, or when it does not run (TimeCtl.Runs).</summary>
    public TimeCtl ResetCtl;
    public int Colliders, Spawners;
    /// <summary>The colliders of the system's NiPSSimulatorCollidersStep, in its order (ParticleColliders).</summary>
    public List<ColliderDef> ColliderList = new();
    /// <summary>The system's material and colour terms, read as an effect mesh's: the material name, maps, NiAlphaProperty,
    /// NiMaterialProperty and NiVertexColorProperty, and the NiMaterialColorControllers on that material (Material.Colors).
    /// The client draws the particle quads through the material the block names, as a mesh's: an _HO technique
    /// (EffectMesh.Ho, with the key colour as its vertex colour), MS2AlphaBoostMaterial under EffectMesh.AlphaBoost, or else
    /// a standard material, the same path as any mesh: the facing quad generator gives them a normal (camRight x camUp,
    /// NiPSFacingQuadGenerator.cpp:340-364) and, when the system has colours, a COLOR index 0 stream (:191-207), so the key
    /// colour stands in for the terms the vertex colour mode names (EffectMesh.VertexColors) and the material gives the rest
    /// (EffectMesh.Shade). Material.Mesh.Colors is an empty array when the system has colours ("Has Colors",
    /// NiPSParticleSystem::LoadBinary, NiPSParticleSystem.cpp:1227-1228), null without.</summary>
    public EffectMesh Material;
    /// <summary>The detail map's alpha multiplies the opacity: the system's active material is a standard one, as a mesh's
    /// (EffectMesh.DetailOpacity on Material: the boost swap counts, an _HO technique reads the detail as a mask).</summary>
    public bool DetailOpacity => Material?.DetailOpacity == true;
    /// <summary>An NiPSMeshParticleSystem: each particle draws a clone of one of its master particles (MeshAlign), the
    /// system itself nothing (NiPSMeshParticleSystem::RenderImmediate, NiPSMeshParticleSystem.cpp:482).</summary>
    public bool MeshParticles;
    /// <summary>The master particles ("Master Particles"), one per generation: each one's subtree as node indices with the
    /// root first and every node after its parent, and the effect meshes in it (EffectScene.Meshes indices). An empty array
    /// for a null master.</summary>
    public int[][] MasterNodes = Array.Empty<int[]>(), MasterMeshes = Array.Empty<int[]>();
    /// <summary>NiPSSimulatorMeshAlignStep's "Num Rotation Keys" (NiPSSimulatorMeshAlignStep::LoadBinary, :732-745), -1 when the
    /// system has no such step. MeshAlign keeps the keyed rotation at the identity (0 keys in both data sets).</summary>
    public int MeshAlignKeys = -1;
}

/// <summary>
/// An effect NIF as a scene: its node tree with node transform controllers, the static meshes with alpha, uv-scroll and flipbook controllers,
/// and the particle systems with their emitters, forces, simulator steps and generator. Read through nif.xml; the time controllers keep Gamebryo's
/// frequency / phase / start / stop / cycle semantics.
/// </summary>
public sealed class EffectScene
{
    public List<EffectNode> Nodes = new();
    public List<EffectMesh> Meshes = new();
    /// <summary>The line list meshes (ModelMesh.Lines, ModelData.Lines) with their node: drawn as D3DPT_LINELIST of their index
    /// pairs (NiDX9Renderer::GetDX9PrimitiveFromNiMeshPrimitiveType, NiDX9Renderer.cpp:4876-4905). The fields place them
    /// only as portal models (the spotlight and sound trigger proxies), which play as field effects (their entities are
    /// EffectMeshes) and are drawn while the portal is shown.</summary>
    public List<(ModelMesh Mesh, int Node)> Lines = new();
    /// <summary>The "Texture Slot" of each flip controller left out because a mesh's texturing property has no map there
    /// (one entry per mesh; FlipSlot); kept so the slot census lists them.</summary>
    public List<long> UnmappedFlipSlots = new();
    public List<ParticleSystemDef> Systems = new();
    public Dictionary<int, int> NodeOfBlock = new();
    public HashSet<string> Unsupported = new();          // controller / block types met but not read
    public double Duration;                              // longest controller window

    /// <summary>The <see cref="Duration"/> a nif's scene would have, read without building it: the latest "Stop Time" of every
    /// controller chained from a block (any kind, as <see cref="Load"/> reads them). A plain-model effect nif (EffectNif) reads
    /// it where an EffectInstance reads Duration: the part's time when its own duration is 0.</summary>
    public static double ControllerTime(NifFile n)
    {
        var B = n.Blocks;
        double t = 0;
        for (int i = 0; i < B.Count; i++)
        {
            if (!B[i].TryGetValue("Controller", out var cv) || cv is not long first || first < 0) continue;
            long ci = first; int guard = 0;
            while (ci >= 0 && guard++ < 64)
            {
                var c = B[(int)ci];
                t = Math.Max(t, c.Float("Stop Time"));
                ci = c.IntOr("Next Controller", -1);
            }
        }
        return t;
    }
    /// <summary>The first NiMesh a walk from the root meets, null for none; it may be a culled one, which Meshes leaves out
    /// (an emitter's shape: the ride effect eff_item_ride_50600337_r_ringer_sprun), so it is read on its own then. The walk is
    /// the client's node stack (Unk_NodeQueue::Next @0x14098e0d0, alphaanimation.cpp:375-388: it pops the tail and queues a
    /// node's children at the tail, so a node's last child is met first), and the test is an exact NiMesh, so a particle
    /// system (an NiMesh kind) is passed over; the masters of a mesh-particle system hang under no node, so it never meets
    /// them. The swoosh takes this mesh's properties (swoosheffectparam.cpp:353-366) from a nif it only loads: it sets its
    /// texture controllers looping and updates them (:367-392) and starts none, so an inactive one stays still here
    /// (<see cref="TimeCtl.Runs"/>) also when the scene plays as an effect.</summary>
    public ModelMesh WalkedMesh;
    /// <summary>A node has an "Eff_LOD=n" tag (<see cref="EffectNode.Lod"/>), read once at load.</summary>
    public bool AnyLod;

    static Xform XformOf(NifStruct b)
    {
        var t = b.Struct("Translation");
        var r = b.Struct("Rotation");
        var R = r.Values.Select(v => (double)(float)v).ToArray();
        return new Xform(new Vec3(t.Float("x"), t.Float("y"), t.Float("z")), R, b.Float("Scale"));
    }

    // ---- curves ----

    sealed class K { public double T, V, Fwd, Bwd; }

    static Func<double, double> Curve(NifFile n, long interp)
    {
        if (interp < 0) return null;
        var B = n.Blocks; var e = B[(int)interp];
        double constant = e.TryGetValue("Value", out var v) ? (v is float f ? f : v is long l ? l : 0) : 0;
        if (e.TryGetValue("Value", out var vv) && vv is NifStruct) return null;   // a transform / color interpolator
        long di = e.IntOr("Data", -1);
        if (di < 0) return _ => constant;
        var data = B[(int)di];
        if (!data.TryGetValue("Data", out var g) || g is not NifStruct grp || grp.IntOr("Num Keys", 0) == 0) return _ => constant;
        long it = grp.Int("Interpolation");
        var keys = new List<K>();
        foreach (var k in grp.Structs("Keys"))
        {
            double val = k["Value"] is float fv ? fv : Convert.ToDouble(k["Value"]);
            var key = new K { T = k.Float("Time"), V = val };
            if (it == 2) { key.Fwd = k["Forward"] is float a ? a : 0; key.Bwd = k["Backward"] is float b ? b : 0; }
            keys.Add(key);
        }
        return t =>
        {
            if (t <= keys[0].T) return keys[0].V;
            if (t >= keys[^1].T) return keys[^1].V;
            for (int i = 0; i + 1 < keys.Count; i++)
            {
                var a = keys[i]; var b = keys[i + 1];
                if (t < a.T || t > b.T) continue;
                if (it == 5) return a.V;                                          // constant: hold the previous key
                double span = b.T - a.T, u = (t - a.T) / (span == 0 ? 1 : span);
                if (it == 2)
                {
                    double h00 = 2 * u * u * u - 3 * u * u + 1, h10 = u * u * u - 2 * u * u + u, h01 = -2 * u * u * u + 3 * u * u, h11 = u * u * u - u * u;
                    return h00 * a.V + h10 * a.Bwd + h01 * b.V + h11 * b.Fwd;
                }
                return a.V * (1 - u) + b.V * u;
            }
            return keys[^1].V;
        };
    }

    /// <summary>An rgb curve from an NiPoint3Interpolator (NiPosData) or NiColorInterpolator (NiColorData); null without keys or a pose.
    /// The returned array belongs to the curve and is overwritten by its next call: read it before calling again.</summary>
    static Func<double, double[]> ColorCurve(NifFile n, long interp)
    {
        if (interp < 0) return null;
        var B = n.Blocks; var e = B[(int)interp];
        double[] Rgb(object o) => o is NifStruct s ? new[] { (double)s.Float(s.ContainsKey("x") ? "x" : "r"), s.Float(s.ContainsKey("y") ? "y" : "g"), s.Float(s.ContainsKey("z") ? "z" : "b") } : null;
        var pose = e.TryGetValue("Value", out var pv) ? Rgb(pv) : null;
        if (pose != null && (double.IsNaN(pose[0]) || pose[0] < -1e20)) pose = null;       // the invalid-pose marker
        long di = e.IntOr("Data", -1);
        if (di < 0 || !B[(int)di].TryGetValue("Data", out var g) || g is not NifStruct grp || grp.IntOr("Num Keys", 0) == 0)
            return pose == null ? null : _ => pose;
        long it = grp.Int("Interpolation");
        var keys = new List<(double t, double[] v, double[] f, double[] b)>();
        foreach (var k in grp.Structs("Keys"))
            keys.Add((k.Float("Time"), Rgb(k["Value"]), it == 2 ? Rgb(k["Forward"]) : null, it == 2 ? Rgb(k["Backward"]) : null));
        var r = new double[3];          // the interpolated value, reused by the next call (the caller reads it at once)
        return t =>
        {
            if (t <= keys[0].t) return keys[0].v;
            if (t >= keys[^1].t) return keys[^1].v;
            for (int i = 0; i + 1 < keys.Count; i++)
            {
                var a = keys[i]; var b = keys[i + 1];
                if (t < a.t || t > b.t) continue;
                if (it == 5) return a.v;
                double span = b.t - a.t, u = (t - a.t) / (span == 0 ? 1 : span);
                for (int c = 0; c < 3; c++)
                    r[c] = it == 2 ? (2 * u * u * u - 3 * u * u + 1) * a.v[c] + (u * u * u - 2 * u * u + u) * a.b[c] + (-2 * u * u * u + 3 * u * u) * b.v[c] + (u * u * u - u * u) * b.f[c]
                                   : a.v[c] * (1 - u) + b.v[c] * u;        // TBC keys fall back to linear
                return r;
            }
            return keys[^1].v;
        };
    }

    static Vec3 V3(NifStruct s) => new(s.Float("x"), s.Float("y"), s.Float("z"));

    /// <summary>A mesh emitter's mesh ref <paramref name="mb"/> as a <see cref="MeshSource"/>, or null when it has nothing to
    /// emit from. The client takes the skinned path when the mesh has an NiSkinningMeshModifier
    /// (NiPSMeshEmitter.cpp:131-170): its bind-pose streams per submesh, with the skin's bones; otherwise submesh 0 of the
    /// plain streams.</summary>
    MeshSource ReadMeshSource(NifFile n, int mb)
    {
        var B = n.Blocks;
        var mm = ModelData.MeshStreams(n, mb);
        long primitive = B[mb].IntOr("Primitive Type", 0);
        mm.TryGetValue("INDEX", out var idx);
        bool listed = idx.v != null && idx.n == 1 && (primitive == 0 || primitive == 1);
        int[] Tris(int start, int count, int vertexCount) =>
            !listed ? null : primitive == 0 ? EmitterDef.Triangles(idx.v, start, count, vertexCount) : EmitterDef.StripTriangles(idx.v, start, count, vertexCount);
        float[] Slice(double[] v, int start, int count) => v.Skip(start * 3).Take(count * 3).Select(x => (float)x).ToArray();
        var src = new MeshSource { Node = NodeOfBlock.GetValueOrDefault(mb, -1) };
        int si = -1;
        foreach (var m in B[mb].Ints("Modifiers"))
            if (m >= 0 && m < B.Count && B[(int)m].Type == "NiSkinningMeshModifier") { si = (int)m; break; }
        if (si < 0)
        {
            if (!mm.TryGetValue("POSITION", out var pos) || pos.n != 3) return null;
            var (ps, pc) = Submesh0(n, mb, "POSITION", pos.v.Length / 3);
            if (pc <= 0) return null;
            var part = new MeshPart { Positions = Slice(pos.v, ps, pc) };
            if (mm.TryGetValue("NORMAL", out var nrm) && nrm.n == 3)
            {
                var (ns, nc) = Submesh0(n, mb, "NORMAL", nrm.v.Length / 3);
                if (nc == pc) part.Normals = Slice(nrm.v, ns, nc);
            }
            if (listed)
            {
                var (xs, xc) = Submesh0(n, mb, "INDEX", idx.v.Length);
                part.Triangles = Tris(xs, xc, pc);
            }
            src.Parts = new[] { part };
            return src;
        }
        // skinned: the skin's bones, their bone transforms, and its skeleton transform and root
        var sk = B[si];
        var skBones = sk.Ints("Bones");
        var bts = sk.Structs("Bone Transforms");
        if (skBones.Length == 0 || bts.Length < skBones.Length) return null;
        src.BoneNodes = new int[skBones.Length];
        src.BoneBinds = new Xform[skBones.Length];
        for (int k = 0; k < skBones.Length; k++)
        {
            if (!NodeOfBlock.TryGetValue((int)skBones[k], out src.BoneNodes[k])) return null;
            src.BoneBinds[k] = XformOf(bts[k]);
        }
        src.SkinFrame = XformOf(sk.Struct("Skeleton Transform"));
        long root = sk.IntOr("Skeleton Root", -1);
        src.SkinRoot = root >= 0 && NodeOfBlock.TryGetValue((int)root, out int rn) ? rn : -1;
        src.SkinToBone = new Matrix4x4[skBones.Length];
        for (int k = 0; k < skBones.Length; k++) src.SkinToBone[k] = MeshSource.Matrix(src.BoneBinds[k]);
        src.SkinFrameMatrix = MeshSource.Matrix(src.SkinFrame);
        if (!mm.TryGetValue("POSITION_BP", out var bp) || bp.n != 3) return null;
        if (!mm.TryGetValue("BLENDWEIGHT", out var bw) || bw.n < 1 || !mm.TryGetValue("BLENDINDICES", out var bi) || bi.n < 1) return null;
        mm.TryGetValue("NORMAL_BP", out var bn);
        mm.TryGetValue("BONE_PALETTE", out var pal);
        int nv = bp.v.Length / 3, palTotal = pal.v?.Length ?? 0;
        int submeshes = Math.Max(1, (int)B[mb].IntOr("Num Submeshes", 1));
        // each stream's region of submesh s (NiDataStreamRef::GetRegionForSubmesh); a stream without regions is one part
        var vr = ModelData.SubmeshRegions(n, mb, "POSITION_BP", submeshes, nv);
        if (vr == null) submeshes = 1;
        (int Start, int Count)[] Regions(string semantic, int total) => submeshes == 1 && vr == null ? null : ModelData.SubmeshRegions(n, mb, semantic, submeshes, total);
        var nr = bn.v != null && bn.n == 3 ? Regions("NORMAL_BP", bn.v.Length / 3) : null;
        var wr = Regions("BLENDWEIGHT", bw.v.Length / bw.n);
        var ir = Regions("BLENDINDICES", bi.v.Length / bi.n);
        var pr = pal.v != null ? Regions("BONE_PALETTE", palTotal) : null;
        var xr = listed ? Regions("INDEX", idx.v.Length) : null;
        static (int, int) Of((int Start, int Count)[] r, int s, int total) => r == null ? (0, total) : r[s];
        var parts = new List<MeshPart>();
        for (int s = 0; s < submeshes; s++)
        {
            var (ps, pc) = Of(vr, s, nv);
            var (ws, wc) = Of(wr, s, bw.v.Length / bw.n);
            var (js, jc) = Of(ir, s, bi.v.Length / bi.n);
            if (pc <= 0 || wc != pc || jc != pc) continue;
            var (pls, plc) = pal.v != null ? Of(pr, s, palTotal) : (0, skBones.Length);
            var part = new MeshPart { Positions = Slice(bp.v, ps, pc), Weights = new float[pc * 4], Bones = new int[pc * 4] };
            if (bn.v != null && bn.n == 3)
            {
                var (ns, nc) = Of(nr, s, bn.v.Length / 3);
                if (nc == pc) part.Normals = Slice(bn.v, ns, nc);
            }
            // the weights read: three of a stream of three or four, the fourth always 1 - w0 - w1 - w2 (DeformVertexTemp,
            // NiSkinningMeshModifier.cpp:1399-1403, both stream widths)
            int nw = Math.Min(bw.n, 3);
            for (int v = 0; v < pc; v++)
            {
                double sum = 0;
                for (int j = 0; j < 4; j++)
                {
                    double w;
                    if (j < nw) sum += w = bw.v[(ws + v) * bw.n + j];
                    else w = j == nw ? 1 - sum : 0;          // the implicit last weight
                    int ix = j < bi.n ? (int)bi.v[(js + v) * bi.n + j] : 0;
                    int bone = ix < 0 || ix >= plc ? -1 : pal.v != null ? (int)pal.v[pls + ix] : ix;
                    if (bone < 0 || bone >= skBones.Length) { w = 0; bone = 0; }
                    part.Weights[v * 4 + j] = (float)w;
                    part.Bones[v * 4 + j] = bone;
                }
            }
            if (listed)
            {
                var (xs, xc) = Of(xr, s, idx.v.Length);
                part.Triangles = Tris(xs, xc, pc);
            }
            parts.Add(part);
        }
        if (parts.Count == 0) return null;
        src.Parts = parts.ToArray();
        return src;
    }


    /// <summary>The first element and element count of submesh 0 in the NiMesh's stream holding
    /// <paramref name="semantic"/> (index 0): the stream ref's "Submesh To Region Map"[0] picks one of the stream's
    /// "Regions" (NiDataStreamRef::GetRegionForSubmesh). (0, 0) when the region is missing or outside the stream's
    /// <paramref name="total"/> elements. STILL-OPEN: a stream with no submesh map or no regions is taken whole.</summary>
    internal static (int start, int count) Submesh0(NifFile n, int mesh, string semantic, int total)
    {
        foreach (var r in n.Blocks[mesh].Structs("Datastreams"))
        {
            bool has = false;
            foreach (var cs in r.Structs("Component Semantics"))
                if (cs.IntOr("Index", 0) == 0 && n.StrField(cs, "Name") == semantic) { has = true; break; }
            if (!has) continue;
            var map = r.Ints("Submesh To Region Map");
            var regions = n.Blocks[(int)r.Int("Stream")].Structs("Regions");
            if (map.Length == 0 || regions.Length == 0) return (0, total);
            if (map[0] < 0 || map[0] >= regions.Length) return (0, 0);
            long start = regions[(int)map[0]].Int("Start Index"), count = regions[(int)map[0]].Int("Num Indices");
            return start >= 0 && count >= 0 && start + count <= total ? ((int)start, (int)count) : (0, 0);
        }
        return (0, 0);
    }

    /// <summary>EffectMesh.Lent for every drawn _HO block (the meshes, and the systems with an emitter): each map its
    /// technique samples that it lacks, when the effect's other drawn _HO blocks of the same file carry it with one texture.</summary>
    void LendMissingMaps()
    {
        var drawn = new List<EffectMesh>();
        foreach (var m in Meshes) if (m.Ho != null) drawn.Add(m);
        foreach (var s in Systems) if (s.Emitters.Count > 0 && s.Material?.Ho != null) drawn.Add(s.Material);
        foreach (var em in drawn)
            foreach (var slot in em.Ho.Maps)
            {
                if (em.Mesh.Textures.ContainsKey(slot)) continue;
                string only = null; bool several = false;
                foreach (var o in drawn)
                    if (o != em && o.Ho.Dissolve == em.Ho.Dissolve && o.Mesh.Textures.TryGetValue(slot, out var f))
                    {
                        if (only == null) only = f;
                        else if (!string.Equals(only, f, StringComparison.OrdinalIgnoreCase)) several = true;
                    }
                if (only != null && !several) (em.Lent ??= new())[slot] = only;
            }
    }

    /// <summary>A skinned mesh's <see cref="EffectMesh.SkinNodes"/>, <see cref="EffectMesh.SkinBinds"/> and
    /// <see cref="EffectMesh.SkinRoot"/>; left null when a bone is not one of this scene's nodes.</summary>
    static void SkinBones(EffectScene sc, ModelData model, EffectMesh em, int rootBlock)
    {
        var m = em.Mesh;
        if (m.SkinJoints is not { } map || !sc.NodeOfBlock.TryGetValue(rootBlock, out int root)) return;
        var nodes = new int[map.Used.Length];
        var binds = new Xform[map.Used.Length];
        for (int k = 0; k < nodes.Length; k++)
        {
            int b = map.Used[k];
            if (b < 0 || b >= model.Bones.Count || !sc.NodeOfBlock.TryGetValue(model.Bones[b].Block, out nodes[k])) return;
            var w = model.Bones[b].World;
            binds[k] = m.SkinBinds != null && m.SkinBinds.TryGetValue(b, out var bind) ? bind : w.S == 0 ? Xform.Identity : w.Inverse();
        }
        em.SkinNodes = nodes; em.SkinBinds = binds; em.SkinRoot = root;
        if (m.BoneBounds is { Count: > 0 } bb)
        {
            var bn = new int[bb.Count]; var sp = new float[bb.Count * 4];
            bool all = true;
            for (int k = 0; k < bb.Count && all; k++)
            {
                int b = bb[k].Bone;
                all = b >= 0 && b < model.Bones.Count && sc.NodeOfBlock.TryGetValue(model.Bones[b].Block, out bn[k]);
                Array.Copy(bb[k].Bound, 0, sp, k * 4, 4);
            }
            if (all) { em.BoundNodes = bn; em.BoundSpheres = sp; }
        }
        // a bone whose pose in the file puts its vertices away from the held place (the held positions take the first bone's
        // pose for every vertex); a zero-scale bone keeps the held place (its bind stands in, as in ModelData)
        var rootInv = FileWorld(sc, root).Inverse();
        for (int k = 0; k < nodes.Length && !em.SkinPosed; k++)
        {
            var w = FileWorld(sc, nodes[k]);
            if (w.S == 0) continue;
            var x = rootInv.Compose(w).Compose(binds[k]);
            var p = new Vec3(100, -50, 30);
            var d = x.Apply(p) - p;
            em.SkinPosed = Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z) > 0.05;
        }
    }

    /// <summary>
    /// The nodes with a transform part that is not finite, in the file (<see cref="Xform.Collapsed"/>) or in the keys. A stored
    /// part the node's controller drives is replaced each frame, so only the scale the file gives has to come back. A part
    /// that has no finite value at any time of the effect (no controller drives it, or its keys are NaN too: the snoring
    /// sleep, the pink bean guitar) makes the node NaN in the client throughout: here the node is collapsed, and the
    /// triangles of a skinned mesh with a vertex on it (or on a node under it) go, as the client draws none of them but the
    /// mesh's others.
    /// </summary>
    void DropInvalidNodes(ModelData model, List<NifStruct> blocks)
    {
        HashSet<int> gone = null;
        for (int i = 0; i < Nodes.Count; i++)
        {
            var nd = Nodes[i];
            var file = XformOf(blocks[nd.Block]);
            var a = nd.Anim;
            if (a == null && file.IsFinite) continue;
            Func<double, Vec3> t = a?.T; Func<double, Quat> r = a?.R; Func<double, double> s = a?.S;
            if (t != null && !EverFinite(nd, u => { var v = t(u); return v.X + v.Y + v.Z; })) t = null;
            if (r != null && !EverFinite(nd, u => { var q = r(u); return q.W + q.X + q.Y + q.Z; })) r = null;
            if (s != null && !EverFinite(nd, s)) s = null;
            if ((a?.T == null ? file.FiniteMove : t != null) && (a?.R == null ? file.FiniteTurn : r != null) && (a?.S == null ? double.IsFinite(file.S) : s != null))
            {
                if (double.IsFinite(file.S)) nd.Local = nd.Local with { S = file.S };
                continue;
            }
            if (a != null) nd.Anim = t == null && r == null ? null : new KfChannel { T = t, R = r, KeyBytes = a.KeyBytes };
            nd.Local = nd.Local with { S = 0 };
            (gone ??= new()).Add(i);
        }
        if (gone == null) return;
        bool Gone(int i) { for (; i >= 0; i = Nodes[i].Parent) if (gone.Contains(i)) return true; return false; }
        for (int e = Meshes.Count - 1; e >= 0; e--)
        {
            var m = Meshes[e].Mesh;
            if (!m.Skinned || m.Joints == null) continue;
            var bone = new bool[model.Bones.Count];
            for (int b = 0; b < bone.Length; b++) bone[b] = NodeOfBlock.TryGetValue(model.Bones[b].Block, out int nd) && Gone(nd);
            var bad = new bool[m.Positions.Length / 3];
            for (int k = 0; k < m.Joints.Length; k++)
                if (m.Weights[k] > 0 && bone[m.Joints[k]]) bad[k / 4] = true;
            if (Array.IndexOf(bad, true) >= 0 && !ModelData.DropFacesOf(m, bad)) Meshes.RemoveAt(e);
        }
    }

    /// <summary>Whether a node's curve has a finite value at some time of the effect (1/30 s steps; nearly every curve has at the first).</summary>
    bool EverFinite(EffectNode nd, Func<double, double> curve)
    {
        for (int k = 0; k <= Math.Max(Duration, 0.1) * 30; k++)
            if (double.IsFinite(curve(nd.AnimCtl?.Local(k / 30.0) ?? k / 30.0))) return true;
        return false;
    }

    /// <summary>Node i's world in the file's pose (its parents' file locals), relative to the effect's point.</summary>
    static Xform FileWorld(EffectScene sc, int i) => i < 0 ? Xform.Identity : FileWorld(sc, sc.Nodes[i].Parent).Compose(sc.Nodes[i].Local);

    /// <summary>
    /// A model NIF's particle systems as an effect scene with no meshes but the mesh-particle masters (the model's own draw
    /// draws the rest; the masters only as each particle's clone, <see cref="ModelData.MasterParticleBlocks"/>). Every node of
    /// the model's graph stays in <see cref="Nodes"/> so particle systems, emitters and forces resolve their transforms (and
    /// KFM actors can bind mapped nodes to their animated skeleton). A system with no emitter, or under a node culled in the
    /// file, is left out. Null when no emitting particle system remains.
    /// <paramref name="started"/> as in <see cref="Load"/>: true for an effect's nif hung on an item, false for a map object's or
    /// an npc's own model.
    /// </summary>
    public static EffectScene LoadParticlesOnly(NifFile nif, bool started)
    {
        if (!nif.Blocks.Any(b => b.Type is "NiPSParticleSystem" or "NiPSMeshParticleSystem")) return null;
        var sc = Load(nif, started);
        // the master meshes stay, renumbered in each system's MasterMeshes
        var at = new int[sc.Meshes.Count];
        int kept = 0;
        for (int i = 0; i < sc.Meshes.Count; i++) { at[i] = sc.Meshes[i].Master ? kept : -1; if (sc.Meshes[i].Master) sc.Meshes[kept++] = sc.Meshes[i]; }
        sc.Meshes.RemoveRange(kept, sc.Meshes.Count - kept);
        sc.Lines.Clear();
        foreach (var d in sc.Systems)
            for (int g = 0; g < d.MasterMeshes.Length; g++)
                for (int j = 0; j < d.MasterMeshes[g].Length; j++) d.MasterMeshes[g][j] = at[d.MasterMeshes[g][j]];
        bool Culled(int i) => i >= 0 && (sc.Nodes[i].Culled || Culled(sc.Nodes[i].Parent));
        sc.Systems.RemoveAll(d => d.Emitters.Count == 0 || Culled(d.Node));
        return sc.Systems.Count > 0 ? sc : null;
    }

    /// <summary>
    /// An effect nif's meshes, systems and controllers. <paramref name="started"/>: the nif plays as an effect (CNifEffect), which
    /// starts every controller; false for a nif the client attaches as it is, whose inactive controllers stay still
    /// (<see cref="TimeCtl.Runs"/>).
    /// </summary>
    public static EffectScene Load(NifFile n, bool started = true)
    {
        var B = n.Blocks;
        var sc = new EffectScene();
        var parent = new Dictionary<int, int>();
        for (int i = 0; i < B.Count; i++)
            if (B[i].TryGetValue("Children", out var c) && c is long[] kids)
                foreach (var k in kids) if (k >= 0) parent[(int)k] = i;

        // NiSortAdjustNode is an NiNode (NiSortAdjustNode.h:20): its own transform and transform controller move its children,
        // as any node's do; it only changes how the renderer sorts them (NifModel's NoSort).
        bool IsNode(string t) => t is "NiNode" or "NiSortAdjustNode" or "NiBillboardNode" or "NiMesh" or "NiPSParticleSystem" or "NiPSMeshParticleSystem";
        for (int i = 0; i < B.Count; i++)
        {
            if (!IsNode(B[i].Type)) continue;
            sc.NodeOfBlock[i] = sc.Nodes.Count;
            sc.Nodes.Add(new EffectNode
            {
                Block = i, Name = n.Name(i), Local = XformOf(B[i]).Collapsed(), Billboard = B[i].Type == "NiBillboardNode",
                BillboardMode = B[i].Type == "NiBillboardNode" ? BillboardFace.ModeOf(B[i].IntOr("Billboard Mode", BillboardFace.RotateAboutUp)) : -1,
                Culled = (B[i].IntOr("Flags", 0) & 1) != 0,
                Lod = ModelData.EffLod(n, i),
            });
        }
        foreach (var nd in sc.Nodes) nd.Parent = parent.TryGetValue(nd.Block, out var p) && sc.NodeOfBlock.TryGetValue(p, out var pn) ? pn : -1;

        var model = ModelData.Load(n, keepCulledSubtrees: true, keepMasterParticles: true, started: started);   // the nodes carry their own culling (EffectNode.Culled); ReadMasters marks the masters
        var meshOf = new Dictionary<int, EffectMesh>();
        foreach (var m in model.Meshes)
        {
            if (m.Block < 0 || !sc.NodeOfBlock.TryGetValue(m.Block, out int node)) continue;
            m.UseNifAlpha();   // an effect runs its CLAMP alpha controllers from its start (EffectMesh.Opacity), not held at the field's app time
            var em = new EffectMesh { Mesh = m, Node = node, AlphaBoost = ModelData.AlphaBoost(n, m.Block),
                                      SkinFrame = m.Skinned ? m.SkinTransform : null };
            if (m.Skinned) SkinBones(sc, model, em, n.Roots.Count > 0 ? n.Roots[0] : -1);
            sc.Meshes.Add(em); meshOf[m.Block] = em;
        }
        foreach (var m in model.Lines)
            if (m.Block >= 0 && sc.NodeOfBlock.TryGetValue(m.Block, out int node)) sc.Lines.Add((m, node));
        if (n.Roots.Count > 0)
        {
            var stack = new List<long> { n.Roots[0] };
            var seen = new HashSet<long>();
            while (stack.Count > 0)
            {
                long b = stack[^1]; stack.RemoveAt(stack.Count - 1);
                if (b < 0 || b >= B.Count || !seen.Add(b)) continue;
                if (B[(int)b].Type == "NiMesh")
                {
                    // read again, not started, where a controller of the nif runs only as an effect's
                    bool drawn = meshOf.TryGetValue((int)b, out var wm) && !(started && B.Any(TimeCtl.StartedOnly));
                    sc.WalkedMesh = drawn ? wm.Mesh : ModelData.Load(n, onlyBlock: (int)b).Meshes.FirstOrDefault()?.UseNifAlpha();
                    break;
                }
                // only an NiNode kind has Children (NiDynamicCast(NiNode) in Next)
                if (B[(int)b].TryGetValue("Children", out var wc) && wc is long[] wk) foreach (var k in wk) if (k >= 0) stack.Add(k);
            }
        }
        var systems = new Dictionary<int, ParticleSystemDef>();
        foreach (var (blk, node) in sc.NodeOfBlock)
            if (B[blk].Type is "NiPSParticleSystem" or "NiPSMeshParticleSystem") systems[blk] = sc.ReadSystem(n, blk, node, parent);

        // mesh blocks that reference a property block (texturing) so texture controllers can find their meshes, and the
        // particle systems' materials (ParticleSystemDef.Material), so a colour controller on a system's material reaches it
        IEnumerable<EffectMesh> MeshesWithProperty(int prop) => sc.Meshes.Concat(systems.Values.Select(s => s.Material))
            .Where(m => B[m.Mesh.Block].Ints("Properties").Contains(prop));

        // controllers
        for (int i = 0; i < B.Count; i++)
        {
            if (!B[i].TryGetValue("Controller", out var cv) || cv is not long first || first < 0) continue;
            long ci = first; int guard = 0;
            while (ci >= 0 && guard++ < 64)
            {
                var c = B[(int)ci];
                sc.ReadController(n, c, i, meshOf, systems, MeshesWithProperty, started);
                ci = c.IntOr("Next Controller", -1);
            }
        }
        sc.DropInvalidNodes(model, B);
        foreach (var s in systems.Values) sc.Systems.Add(s);
        foreach (var (blk, s) in systems) if (B[blk].Type == "NiPSMeshParticleSystem") sc.ReadMasters(n, blk, s, meshOf);
        // the Eff_LOD walk (CNifEffect::FUN_14154cf20, nifeffectparam.cpp:1231-1257) goes down the scene graph from the root;
        // a master particle hangs under no node, so it never meets a master's tag and the clones always draw
        foreach (var s in sc.Systems) foreach (var g in s.MasterNodes) foreach (var nd in g) sc.Nodes[nd].Lod = 0;
        sc.AnyLod = sc.Nodes.Exists(nd => nd.Lod > 0);
        sc.LendMissingMaps();
        foreach (var t in B.Select(b => b.Type).Distinct())
            if (t.StartsWith("NiPS", StringComparison.Ordinal) && !KnownPs.Contains(t) && !EmitterFloatCtlrs.ContainsKey(t)) sc.Unsupported.Add(t);
        return sc;
    }

    /// <summary>NiTimeController's MANAGERCONTROLLED_MASK flag.</summary>
    public const int ManagerControlled = TimeCtl.ManagerControlled;

    static readonly HashSet<string> KnownPs = new()
    {
        "NiPSParticleSystem", "NiPSSimulator", "NiPSSimulatorGeneralStep", "NiPSSimulatorForcesStep", "NiPSSimulatorCollidersStep", "NiPSSimulatorFinalStep",
        "NiPSSimulatorMeshAlignStep", "NiPSMeshEmitter", "NiPSBoxEmitter", "NiPSSphereEmitter", "NiPSCylinderEmitter", "NiPSAlignedQuadGenerator",
        "NiPSFacingQuadGenerator", "NiPSBoundUpdater", "NiPSBombForce", "NiPSGravityForce", "NiPSDragForce", "NiPSEmitParticlesCtlr", "NiPSForceActiveCtlr",
        "NiPSGravityStrengthCtlr", "NiPSPlanarCollider", "NiPSSphericalCollider", "NiPSResetOnLoopCtlr",
    };

    /// <summary>The NiPSEmitterFloatCtlr types and the emitter value each sets (each one's SetTargetFloatValue, line 40 of its .cpp).</summary>
    public static readonly Dictionary<string, EmitterField> EmitterFloatCtlrs = new()
    {
        ["NiPSEmitterSpeedCtlr"] = EmitterField.Speed, ["NiPSEmitterSpeedVarCtlr"] = EmitterField.SpeedVar, ["NiPSEmitterSpeedFlipRatioCtlr"] = EmitterField.SpeedFlipRatio,
        ["NiPSEmitterDeclinationCtlr"] = EmitterField.Declination, ["NiPSEmitterDeclinationVarCtlr"] = EmitterField.DeclinationVar,
        ["NiPSEmitterPlanarAngleCtlr"] = EmitterField.PlanarAngle, ["NiPSEmitterPlanarAngleVarCtlr"] = EmitterField.PlanarAngleVar,
        ["NiPSEmitterRadiusCtlr"] = EmitterField.Size, ["NiPSEmitterRadiusVarCtlr"] = EmitterField.SizeVar,
        ["NiPSEmitterLifeSpanCtlr"] = EmitterField.Lifespan, ["NiPSEmitterLifeSpanVarCtlr"] = EmitterField.LifespanVar,
        ["NiPSEmitterRotAngleCtlr"] = EmitterField.RotAngle, ["NiPSEmitterRotAngleVarCtlr"] = EmitterField.RotAngleVar,
        ["NiPSEmitterRotSpeedCtlr"] = EmitterField.RotSpeed, ["NiPSEmitterRotSpeedVarCtlr"] = EmitterField.RotSpeedVar,
    };

    /// <summary>A float interpolator's curve, or null when it gives no value: no curve, or no keys and the INVALID_FLOAT pose
    /// (-FLT_MAX, NiInterpolator.cpp:27), for which NiFloatInterpolator::Update returns false and the controller sets nothing
    /// (NiFloatInterpolator.cpp:185-209).</summary>
    static Func<double, double> ValueCurve(NifFile n, long interp)
    {
        var f = Curve(n, interp);
        if (f == null) return null;
        var e = n.Blocks[(int)interp];
        long di = e.IntOr("Data", -1);
        bool keys = di >= 0 && n.Blocks[(int)di].TryGetValue("Data", out var g) && g is NifStruct grp && grp.IntOr("Num Keys", 0) > 0;
        if (!keys && !(e.TryGetValue("Value", out var v) && v is float pose && pose > -float.MaxValue)) return null;
        return f;
    }

    // NiTexturingProperty::MapEnum (NiTexturingProperty.h:332) as ModelMesh.Maps keys
    static readonly string[] MapKeys = { "base", "dark", "detail", "gloss", "glow", "bump", "normal", "parallax", "decal0" };

    /// <summary>NiFlipController's SHADER_MAP_OFFSET (NiFlipController.cpp:25): an affected map at or past it is a shader map.</summary>
    public const int ShaderMapOffset = 1024;

    /// <summary>The ModelMesh.Maps key of the map an NiFlipController's "Texture Slot" names on the mesh's texturing property,
    /// or null when the property has no map there (NiFlipController::UpdateValue, NiFlipController.cpp:181-204: a fixed map
    /// below the map array's size, else the shader map at slot - SHADER_MAP_OFFSET; a missing map is skipped).</summary>
    public static string FlipSlot(ModelMesh mesh, long slot)
    {
        string key = slot >= ShaderMapOffset ? mesh.Maps.FirstOrDefault(kv => kv.Value.ShaderIndex == slot - ShaderMapOffset).Key
                   : slot >= 0 && slot < MapKeys.Length ? MapKeys[slot] : null;
        return key != null && mesh.Maps.ContainsKey(key) ? key : null;
    }

    void ReadController(NifFile n, NifStruct c, int ownerBlock, Dictionary<int, EffectMesh> meshOf, Dictionary<int, ParticleSystemDef> systems, Func<int, IEnumerable<EffectMesh>> meshesWithProperty, bool started)
    {
        var B = n.Blocks;
        long target = c.IntOr("Target", ownerBlock), interp = c.IntOr("Interpolator", -1);
        var ctl = TimeCtl.Of(c);
        ctl.Active = TimeCtl.Runs(c, started);
        if (started) ctl.Phase = 0;   // SetPhase(elapsed) replaces the file's phase; the elapsed time is in the effect's own time
        Duration = Math.Max(Duration, ctl.Stop);
        switch (c.Type)
        {
            case "NiTransformController":
                if (NodeOfBlock.TryGetValue((int)target, out int node) && interp >= 0 && ctl.Active)
                {
                    var ch = KfAnimation.ChannelOf(n, B[(int)interp]);
                    if (ch != null) { Nodes[node].Anim = ch; Nodes[node].AnimCtl = ctl; }
                }
                break;
            case "NiAlphaController":
            {
                // The client finds alpha controllers on the material property as well as on the object
                // (HasAlphaControllerProperty walks the property's controllers): a property's controller fades every mesh using it.
                var f = Curve(n, interp);
                if (meshOf.TryGetValue((int)target, out var am)) { am.Alpha = f; am.AlphaCtl = ctl; }
                else foreach (var m in meshesWithProperty((int)target)) { m.Alpha = f; m.AlphaCtl = ctl; }
                break;
            }
            case "NiMaterialColorController":
                if (ColorCurve(n, interp) is { } cc)
                    foreach (var m in meshesWithProperty((int)target)) m.Colors.Add(new ColorAnim { Target = (int)c.IntOr("Target Color", 1), Curve = cc, Ctl = ctl });
                break;
            case "NiTextureTransformController":
            {
                int slot = (int)c.IntOr("Texture Slot", 0);
                bool shaderMap = c.IntOr("Shader Map", 0) != 0;
                foreach (var m in meshesWithProperty((int)target))
                {
                    string key = shaderMap ? m.Mesh.Maps.FirstOrDefault(kv => kv.Value.ShaderIndex == slot).Key : (slot < MapKeys.Length ? MapKeys[slot] : null);
                    if (key != null && Curve(n, interp) is { } f) m.Uv.Add(new UvOp { Operation = (int)c.IntOr("Operation", 0), Slot = key, Curve = f, Ctl = ctl });
                }
                break;
            }
            case "NiMorphWeightsController":
                // ReadMorph read the first running controller of the mesh (ModelMesh.AnyMorph); a mesh without one keeps
                // its stored or baked positions
                if (meshOf.TryGetValue((int)target, out var mm) && mm.Morph == null && mm.Mesh.AnyMorph is { } ma && ctl.Active)
                {
                    var ips = c.Ints("Interpolators");
                    var w = new Func<double, double>[ma.Deltas.Length];
                    for (int t = 0; t < w.Length; t++)
                        if (ma.Weights[t] != null && t + 1 < ips.Length) w[t] = Curve(n, ips[t + 1]);
                    mm.Morph = new EffectMorph { Anim = ma, Weights = w, Ctl = ctl };
                }
                break;
            case "NiFlipController":
            {
                var src = c.Ints("Sources").Select(s => s >= 0 ? n.StrField(B[(int)s], "File Name") : null).ToArray();
                long slot = c.IntOr("Texture Slot", 0);
                foreach (var m in meshesWithProperty((int)target))
                {
                    string key = FlipSlot(m.Mesh, slot);
                    if (key == null) { UnmappedFlipSlots.Add(slot); continue; }   // the property has no map there: UpdateValue sets nothing
                    m.Flips.RemoveAll(f => f.Slot == key);
                    m.Flips.Add(new FlipAnim { Slot = key, Sources = src, Curve = Curve(n, interp), Ctl = ctl });
                }
                break;
            }
            case "NiVisController":
                // one that does not run leaves the node as it is (a bool interpolator is not AlwaysUpdate)
                if (NodeOfBlock.TryGetValue((int)target, out int vn) && ctl.Active && BoolTrack.Of(n, interp) is { } vis)
                { Nodes[vn].Vis = vis; Nodes[vn].VisCtl = ctl; }
                break;
            case "NiPSResetOnLoopCtlr":
                if (systems.TryGetValue((int)target, out var rs) && ctl.Active) { ctl.Cycle = 0; rs.ResetCtl = ctl; }
                break;
            case "NiPSEmitParticlesCtlr":
                if (systems.TryGetValue((int)target, out var ps))
                {
                    // the controller binds the first emitter with its name (GetEmitterByName, NiPSParticleSystem.cpp:285-299,
                    // through NiPSEmitterCtlr::PostLinkObject, NiPSEmitterCtlr.cpp:119-125) and with none it does nothing
                    // (NiPSEmitParticlesCtlr::Update, NiPSEmitParticlesCtlr.cpp:81)
                    string en = n.Str(c.IntOr("Emitter Name", -1));
                    if (ps.Emitters.Find(x => x.Name == en) is { } emitted)
                    {
                        // NiPSEmitParticlesCtlr::Update (NiPSEmitParticlesCtlr.cpp:86) returns before it emits when it does not run
                        bool mgr = !ctl.Active;
                        emitted.ManagerControlled = mgr;
                        if (!mgr)
                        {
                            emitted.Rate = Curve(n, interp); emitted.RateCtl = ctl;
                            emitted.On = Curve(n, c.IntOr("Emitter Active Interpolator", -1)); emitted.OnCtl = ctl;
                            if (BoolTrack.Of(n, c.IntOr("Emitter Active Interpolator", -1)) is { Times.Length: > 0 } onKeys) emitted.OnKeys = onKeys;
                        }
                    }
                }
                break;
            case "NiPSForceActiveCtlr":
                if (systems.TryGetValue((int)target, out var ps2))
                {
                    // the first force with the name (NiPSForceCtlr::GetForcePointerFromName, NiPSForceCtlr.cpp:100-118;
                    // GetForceByName, NiPSSimulatorForcesStep.inl:29-43)
                    string fn = n.Str(c.IntOr("Force Name", -1));
                    if (ps2.Forces.Find(x => x.Name == fn) is { } toggled)
                    {
                        bool mgr = !ctl.Active;
                        toggled.ManagerControlled = mgr;
                        if (!mgr) { toggled.On = Curve(n, interp); toggled.OnCtl = ctl; }
                    }
                }
                break;
            case "NiPSGravityStrengthCtlr":
                // NiPSForceCtlr finds its force by name (GetForceByName); without a running controller the force keeps its
                // stored strength
                if (systems.TryGetValue((int)target, out var ps3) && ctl.Active && ValueCurve(n, interp) is { } gs)
                {
                    // the first force with the name, taken only when it is a gravity force
                    // (NiPSGravityStrengthCtlr::InterpTargetIsCorrectType, NiPSGravityStrengthCtlr.cpp:59-62)
                    string fn = n.Str(c.IntOr("Force Name", -1));
                    if (ps3.Forces.Find(x => x.Name == fn) is { Kind: ForceKind.Gravity } gravity) gravity.StrengthAnim = new EmitterAnim { Curve = gs, Ctl = ctl };
                }
                break;
            default:
                if (EmitterFloatCtlrs.TryGetValue(c.Type, out var field))
                {
                    // NiPSEmitterCtlr binds the first emitter with its name (NiPSEmitterCtlr.cpp:119-125, GetEmitterByName,
                    // NiPSParticleSystem.cpp:285-299); one that does not run leaves the stored value (NiPSEmitterFloatCtlr::Update,
                    // NiPSEmitterFloatCtlr.cpp:87-109)
                    if (systems.TryGetValue((int)target, out var ps4) && ctl.Active && ValueCurve(n, interp) is { } ef)
                    {
                        string en = n.Str(c.IntOr("Emitter Name", -1));
                        if (ps4.Emitters.Find(x => x.Name == en) is { } animated)
                        {
                            animated.Anims ??= new EmitterAnim[Enum.GetValues<EmitterField>().Length];
                            animated.Anims[(int)field] = new EmitterAnim { Curve = ef, Ctl = ctl };
                        }
                    }
                    break;
                }
                if (c.Type.StartsWith("Ni", StringComparison.Ordinal)) Unsupported.Add(c.Type);
                break;
        }
    }

    /// <summary>A mesh-particle system's master particles (ParticleSystemDef.MasterNodes / MasterMeshes). The masters are not
    /// in the scene graph (both data sets), so their meshes are not drawn where they are (EffectMesh.Master); each particle
    /// draws a clone (NiPSMeshParticleSystem::InitializeParticle, NiPSMeshParticleSystem.cpp:230-300). A clone takes the
    /// system's property state under its own (UpdatePropertiesDownward, :270), and the system is fog-off
    /// (NifModel.ParticleSystemFlag), so the master meshes draw without the depth fog (EffectFogOffTests).</summary>
    void ReadMasters(NifFile n, int blk, ParticleSystemDef d, IReadOnlyDictionary<int, EffectMesh> meshOf)
    {
        var B = n.Blocks;
        d.MeshParticles = true;
        var masters = B[blk].Ints("Master Particles").ToArray();
        d.MasterNodes = new int[masters.Length][]; d.MasterMeshes = new int[masters.Length][];
        for (int g = 0; g < masters.Length; g++)
        {
            var nodes = new List<int>(); var meshes = new List<int>();
            var seen = new HashSet<int>();
            void Walk(int b)
            {
                if (!seen.Add(b) || !NodeOfBlock.TryGetValue(b, out int nd)) return;
                nodes.Add(nd);
                if (meshOf.TryGetValue(b, out var em)) { meshes.Add(Meshes.IndexOf(em)); em.Master = true; em.Mesh.NoFog = true; }
                if (B[b].Has("Children"))   // a mesh (an NiAVObject leaf) has none
                    foreach (var k in B[b].Ints("Children")) if (k >= 0) Walk((int)k);
            }
            if (masters[g] >= 0) Walk((int)masters[g]);
            d.MasterNodes[g] = nodes.ToArray(); d.MasterMeshes[g] = meshes.ToArray();
        }
    }

    ParticleSystemDef ReadSystem(NifFile n, int blk, int node, IReadOnlyDictionary<int, int> parent)
    {
        var B = n.Blocks; var b = B[blk];
        var d = new ParticleSystemDef { Node = node, Name = n.Name(blk), MaxParticles = (int)Math.Clamp(b.IntOr("Max Num Particles", 100), 1, 2000), WorldSpace = b.IntOr("World Space", 0) != 0, PreRpi = b.IntOr("Pre RPI", 1) != 0, Spawners = (int)b.IntOr("Num Spawners", 0) };
        d.MaxParticlesInFile = b.IntOr("Max Num Particles", 100);
        // the bound updater (NiPSParticleSystem::LoadBinary reads it as the system's "Generator") and the stored model bound
        if (b.IntOr("Generator", -1) is long bu && bu >= 0 && bu < B.Count && B[(int)bu].Type == "NiPSBoundUpdater")
        {
            d.HasBoundUpdater = true;
            d.BoundSkip = unchecked((short)B[(int)bu].IntOr("Update Skip", 0));
        }
        d.Bound = ModelData.BoundOf(b);
        d.HasRotations = b.IntOr("Has Rotations", 1) != 0;
        d.HasRotationAxes = b.IntOr("Has Rotation Axes", 0) != 0;
        d.AnimatedTextures = b.IntOr("Has Animated Textures", 0) != 0;
        d.NormalMethod = (int)b.IntOr("Normal Method", AlignedQuad.Camera); d.UpMethod = (int)b.IntOr("Up Method", AlignedQuad.Camera);
        if (b.Has("Normal Direction")) d.NormalDirection = V3(b.Struct("Normal Direction"));
        if (b.Has("Up Direction")) d.UpDirection = V3(b.Struct("Up Direction"));
        // The quads are drawn through the material the system block names, as a mesh's (ModelData.MaterialName; most name
        // MS2StandardMaterial, see ParticleSystemDef.DetailOpacity), or the renderer's default NiStandardMaterial when it
        // names none (NiRenderer::ApplyDefaultMaterial, NiRenderer.cpp:343-345), or MS2AlphaBoostMaterial in its place
        // (AlphaBoost), or an _HO technique (EffectMesh.Ho, which reads the maps as HoTechnique gives). The standard ones'
        // HandlePreLightTextureApplication applies the base map and then the detail map at twice its colour
        // (NiStandardMaterial::HandleBaseMap / HandleDetailMap, NiStandardMaterial.cpp:4500-4527, 4765-4774, called at
        // :5517-5541), each through its own texture transform (GetTextureTransformMappingFromEnum, :364-430): so the system keeps its maps as a mesh does (ModelMesh.Maps).
        var mat = new ModelMesh { Block = blk, Name = d.Name, Colors = b.IntOr("Has Colors", 0) != 0 ? Array.Empty<float>() : null,
                                  Textures = ModelData.TexturesOf(n, blk), Maps = ModelData.MapsOf(n, blk), Material = ModelData.MaterialName(n, b) };
        // the fog-off subtrees as a mesh's (ModelMesh.NoFog): PrepareLoadedNif runs FUN_141567b60 on every loaded nif, effects
        // too (CNifLoadingService::CreateCachedNif, nifeffectparam.cpp:2338), and its walk tests a particle system as any object;
        // LoadBinary has set its flag 0x400 (NiPSParticleSystem.cpp:1282), so the walk always finds it fog-off
        (_, mat.NoFog, mat.Shimmer, mat.NoOutline) = ModelData.SubtreeTags(n, parent, n.Roots[0], blk);
        // a particle system is a leaf of SetWeights, so the glow weight file reaches it as a mesh (GlowWeights)
        ModelData.ReadGlowWeight(n, mat);
        d.Material = new EffectMesh { Mesh = mat, Node = node, AlphaBoost = ModelData.AlphaBoost(n, blk) };
        // The quads' culled side comes down the scene graph as a mesh's does (ModelData.ReadDrawState): the client draws a
        // system through the same NiDX9RenderState::ApplyStencil as a mesh, and with no NiStencilProperty on it or above it
        // (no effect system has one) the default DRAW_CCW_OR_BOTH culls the back faces, the side away from the
        // quad's normal (AlignedQuad.Quad, x cross y = the normal; a facing quad's normal points at the camera). So a
        // fixed-normal quad seen from behind is not drawn: the healing pillar's six LOCAL_FIXED quads (eff_com_recovery
        // PArray01) go through D3DCULL_CW with their back to the camera and change no pixel in the client's frame.
        ModelData.ReadDrawState(n, parent, blk, mat);

        foreach (var pi in b.Ints("Properties"))
        {
            if (pi < 0) continue;
            var p = B[(int)pi];
            if (p.Type == "NiAlphaProperty") { d.AlphaFlags = mat.AlphaFlags = (int)p.Int("Flags"); mat.AlphaThreshold = (int)p.IntOr("Threshold", 0); }
            else if (p.Type == "NiVertexColorProperty") mat.VertexColorFlags = (int)p.Int("Flags");
            else if (p.Type == "NiMaterialProperty")
            {
                float[] Rgb(string k) { var c = p.Struct(k); return new[] { c.Float("r"), c.Float("g"), c.Float("b") }; }
                mat.Ambient = Rgb("Ambient Color"); mat.Diffuse = Rgb("Diffuse Color"); mat.Emissive = Rgb("Emissive Color");
                mat.Specular = Rgb("Specular Color"); mat.Glossiness = p.Float("Glossiness");
                mat.MaterialAlpha = p.Float("Alpha");
            }
            else if (p.Type == "NiTexturingProperty")
            {
                if (p.IntOr("Has Base Texture", 0) != 0 && p.Has("Base Texture") && p.Struct("Base Texture").Int("Source") is long s0 && s0 >= 0) d.Texture = n.StrField(B[(int)s0], "File Name");
                else if (p.TryGetValue("Shader Textures", out var stv) && stv is object[] sts)
                    foreach (NifStruct st in sts)
                        if (st.IntOr("Has Map", 0) != 0 && st.Struct("Map").Int("Source") is long s1 && s1 >= 0 && d.Texture == null) d.Texture = n.StrField(B[(int)s1], "File Name");
            }
        }

        long sim = b.IntOr("Simulator", -1);
        if (sim >= 0)
            foreach (var si in B[(int)sim].Ints("Simulation Steps"))
            {
                var st = B[(int)si];
                switch (st.Type)
                {
                    case "NiPSSimulatorGeneralStep":
                        d.GrowTime = st.Float("Grow Time"); d.ShrinkTime = st.Float("Shrink Time"); d.GrowGeneration = (int)st.Int("Grow Generation"); d.ShrinkGeneration = (int)st.Int("Shrink Generation");
                        // the key structs list the value before the time in the file, so nif.xml's Time / Value fields come out swapped:
                        // float keys: Time holds the value and Value the time; byte-color keys: the 4 color bytes sit in the bits of "Time" and the time in the bits of "Value"
                        d.SizeKeys = st.Structs("Size Keys").Select(k => ((double)Convert.ToSingle(k["Value"]), (double)k.Float("Time"))).ToArray();
                        d.ColorKeys = st.Structs("Color Keys").Select(k =>
                        {
                            var col = k.Struct("Value");
                            float t = BitConverter.ToSingle(new[] { (byte)col.Int("r"), (byte)col.Int("g"), (byte)col.Int("b"), (byte)col.Int("a") }, 0);
                            var cb = BitConverter.GetBytes(k.Float("Time"));
                            return ((double)t, cb[0], cb[1], cb[2], cb[3]);
                        }).ToArray();
                        break;
                    case "NiPSSimulatorForcesStep":
                        foreach (var fi in st.Ints("Forces"))
                        {
                            var f = B[(int)fi];
                            var fd = new ForceDef { Name = n.Name((int)fi), Type = f.Type, Active = f.IntOr("Active", 1) != 0 };
                            switch (f.Type)
                            {
                                case "NiPSGravityForce": fd.Kind = ForceKind.Gravity; fd.Axis = V3(f.Struct("Gravity Axis")); fd.Strength = f.Float("Strength"); fd.ForceType = (int)f.Int("Force Type"); fd.Decay = f.Float("Decay");
                                    fd.Turbulence = f.Float("Turbulence"); fd.TurbulenceScale = f.Float("Turbulence Scale");
                                    long gob = f.IntOr("Gravity Object", -1);
                                    if (gob >= 0 && NodeOfBlock.TryGetValue((int)gob, out int gn)) fd.Node = gn;
                                    break;
                                case "NiPSDragForce":
                                    fd.Kind = ForceKind.Drag; fd.Axis = V3(f.Struct("Drag Axis")); fd.Percentage = f.Float("Percentage");
                                    fd.Range = f.Float("Range"); fd.RangeFalloff = f.Float("Range Falloff");
                                    long dob = f.IntOr("Drag Object", -1);
                                    if (dob >= 0 && NodeOfBlock.TryGetValue((int)dob, out int dn)) fd.Node = dn;
                                    break;
                                case "NiPSBombForce":
                                    fd.Kind = ForceKind.Bomb; fd.Axis = V3(f.Struct("Bomb Axis")); fd.DeltaV = f.Float("Delta V"); fd.Decay = f.Float("Decay");
                                    fd.DecayType = (int)f.IntOr("Decay Type", 0); fd.SymmType = (int)f.IntOr("Symmetry Type", 0);
                                    long bo = f.IntOr("Bomb Object", -1);
                                    if (bo >= 0 && NodeOfBlock.TryGetValue((int)bo, out int bn)) fd.Node = bn;
                                    break;
                                default: fd.Kind = ForceKind.Other; Unsupported.Add(f.Type); break;
                            }
                            d.Forces.Add(fd);
                        }
                        break;
                    case "NiPSSimulatorMeshAlignStep":
                        d.MeshAlignKeys = (int)st.IntOr("Num Rotation Keys", 0);
                        break;
                    case "NiPSSimulatorCollidersStep":
                        d.Colliders += (int)st.IntOr("Num Colliders", 0);
                        foreach (var ci in st.Ints("Colliders"))
                        {
                            if (ci < 0 || ci >= B.Count) continue;
                            var c = B[(int)ci];
                            if (c.Type != "NiPSPlanarCollider" && c.Type != "NiPSSphericalCollider") { Unsupported.Add(c.Type); continue; }
                            var cd = new ColliderDef
                            {
                                Type = c.Type, Sphere = c.Type == "NiPSSphericalCollider", Active = c.IntOr("Active", 1) != 0,
                                Bounce = c.Float("Bounce"), SpawnOnCollide = c.IntOr("Spawn on Collide", 0) != 0,
                                DieOnCollide = c.IntOr("Die on Collide", 0) != 0, Spawner = (int)c.IntOr("Spawner", -1),
                            };
                            if (cd.Sphere) cd.Radius = c.Float("Radius");
                            else { cd.Width = c.Float("Width"); cd.Height = c.Float("Height"); cd.XAxis = V3(c.Struct("X Axis")); cd.YAxis = V3(c.Struct("Y Axis")); }
                            long co = c.IntOr("Collider Object", -1);
                            cd.ObjectBlock = co >= 0 && co < B.Count ? (int)co : -1;
                            if (co >= 0 && NodeOfBlock.TryGetValue((int)co, out int cn)) cd.Node = cn;
                            // The collider takes its object's world transform whatever NiAVObject it is
                            // (NiPSPlanarCollider.cpp:93-109); one that is not a scene node here would sit at the system's
                            // origin instead, so it is listed as not read (0 in the data, EveryColliderIsRead).
                            else if (cd.ObjectBlock >= 0) Unsupported.Add($"{c.Type} object {B[cd.ObjectBlock].Type}");
                            d.ColliderList.Add(cd);
                        }
                        break;
                }
            }

        // The quad generator is one of the mesh's modifiers (NiMesh "Modifiers", beside the NiPSSimulator); the system's own
        // "Generator" is its NiPSBoundUpdater (NiPSParticleSystem::LoadBinary).
        foreach (var gi in b.Ints("Modifiers"))
        {
            if (gi < 0 || B[(int)gi].Type != "NiPSAlignedQuadGenerator") continue;
            var g = B[(int)gi];
            d.Aligned = true;
            double F(string k, double def) => g.TryGetValue(k, out var v) && v is float f ? f : def;
            d.ScaleAmountU = F("Scale Amount U", 0); d.ScaleLimitU = F("Scale Limit U", 10000); d.ScaleRestU = F("Scale Rest U", 1);
            d.ScaleAmountV = F("Scale Amount V", 0); d.ScaleLimitV = F("Scale Limit V", 10000); d.ScaleRestV = F("Scale Rest V", 1);
            d.CenterU = F("Center U", 0); d.CenterV = F("Center V", 0);
            d.UVScrolling = g.IntOr("UV Scrolling", 0) != 0; d.PingPong = g.IntOr("Ping Pong", 0) != 0;
            d.FramesAcross = (int)g.IntOr("Num Frames Across", 1); d.FramesDown = (int)g.IntOr("Num Frames Down", 1);
            d.NumFrames = (int)g.IntOr("Num Frames", 0); d.InitialFrame = (int)g.IntOr("Initial Frame", 0);
            d.InitialFrameVar = F("Initial Frame Variation", 0); d.NumFramesVar = F("Num Frames Variation", 0);
            d.InitialTime = F("Initial Time", 0); d.FinalTime = F("Final Time", 1);
            break;
        }

        foreach (var ei in b.Ints("Emitters"))
        {
            if (ei < 0) continue;
            var e = B[(int)ei];
            var ed = new EmitterDef
            {
                Name = n.Name((int)ei), Speed = e.Float("Speed"), SpeedVar = e.Float("Speed Var"), SpeedFlipRatio = e.Float("Speed Flip Ratio"),
                Declination = e.Float("Declination"), DeclinationVar = e.Float("Declination Var"), PlanarAngle = e.Float("Planar Angle"), PlanarAngleVar = e.Float("Planar Angle Var"),
                Size = e.Float("Size"), SizeVar = e.Float("Size Var"), Lifespan = e.Float("Lifespan"), LifespanVar = e.Float("Lifespan Var"),
                RotAngle = e.Float("Rotation Angle"), RotAngleVar = e.Float("Rotation Angle Var"), RotSpeed = e.Float("Rotation Speed"), RotSpeedVar = e.Float("Rotation Speed Var"),
                RotAxis = V3(e.Struct("Rotation Axis")), RandomRotSpeedSign = e.IntOr("Random Rot Speed Sign", 0) != 0, RandomRotAxis = e.IntOr("Random Rot Axis", 0) != 0,
            };
            long eo = e.IntOr("Emitter Object", -1);
            if (eo >= 0 && NodeOfBlock.TryGetValue((int)eo, out int en)) ed.Node = en;
            switch (e.Type)
            {
                case "NiPSBoxEmitter": ed.Kind = EmitterKind.Box; ed.Width = e.Float("Emitter Width"); ed.Height = e.Float("Emitter Height"); ed.Depth = e.Float("Emitter Depth"); break;
                case "NiPSSphereEmitter": ed.Kind = EmitterKind.Sphere; ed.Radius = e.Float("Emitter Radius"); break;
                case "NiPSCylinderEmitter": ed.Kind = EmitterKind.Cylinder; ed.Radius = e.Float("Emitter Radius"); ed.Height = e.Float("Emitter Height"); break;
                case "NiPSMeshEmitter":
                {
                    ed.Kind = EmitterKind.Mesh;
                    var refs = e.Ints("Mesh Emitters");
                    int nulls = refs.Count(r => r < 0 || r >= n.Blocks.Count);
                    ed.MeshNullShare = refs.Length == 0 ? 1 : (double)nulls / refs.Length;
                    List<MeshSource> sources = null;
                    foreach (var mb in refs)
                        if (mb >= 0 && mb < n.Blocks.Count && ReadMeshSource(n, (int)mb) is { } src) (sources ??= new()).Add(src);
                    ed.MeshSources = sources?.ToArray();
                    ed.MeshEmission = (MeshEmitFrom)e.IntOr("Mesh Emission Type", 0);
                    ed.MeshVelocityType = (MeshVelocity)e.IntOr("Initial Velocity Type", 0);
                    break;
                }
                default: ed.Kind = EmitterKind.Other; Unsupported.Add(e.Type); break;
            }
            d.Emitters.Add(ed);
        }
        return d;
    }
}
