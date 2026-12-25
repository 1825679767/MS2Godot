using System.Buffers.Binary;
using Ms2.Formats.Nif;

namespace Ms2.Formats.Model;

public sealed class ModelBone
{
    public string Name;
    public string FileName;               // the node's name in the file (Name is made unique per model, see NifFile.NodeName)
    /// <summary>
    /// The name this bone has on a Godot skeleton and in an animation track path: <see cref="Name"/> when the engine takes it,
    /// else a form it takes (see <see cref="SkeletonNames.Assign"/>). A node's name in the file is any string, or none
    /// (NiObjectNET name; GetObjectByName only compares names, NiNode.cpp:732-750), so a model has nodes called ""
    /// or "EYA:0"; Skeleton3D.AddBone refuses an empty name and one with ':' or '/', and the bones after it shift down by one.
    /// Every lookup by the file's name (a KF channel, a controller target, <see cref="ModelData.BoneIndex"/>) keeps using
    /// <see cref="Name"/>.
    /// </summary>
    public string SkeletonName { get => skeletonName ?? Name; set => skeletonName = value; }
    string skeletonName;
    public int Parent = -1;               // index into Bones, -1 = child of the scene root
    public Xform Rest;                    // local rest transform (= skin bind pose on shipped humanoids)
    public Xform World;                   // rest transform relative to the scene root
    public int Block = -1;                // the node's block in the file
}

/// <summary>The skeleton names of a model's bones (<see cref="ModelBone.SkeletonName"/>).</summary>
public static class SkeletonNames
{
    /// <summary>Whether Skeleton3D.AddBone takes <paramref name="name"/>: not empty, no ':' or '/'.</summary>
    public static bool Accepted(string name) => !string.IsNullOrEmpty(name) && name.AsSpan().IndexOfAny(':', '/') < 0;

    /// <summary>The skeleton name <see cref="Assign"/> starts from for a file name the skeleton refuses (':' and '/' become '_'; it
    /// adds "#" + the block when another bone already has that name, so a lookup by the file's name never goes through this);
    /// a name the skeleton takes, and an empty one, stay as they are.</summary>
    public static string Safe(string name) => Accepted(name) || string.IsNullOrEmpty(name) ? name : name.Replace(':', '_').Replace('/', '_');

    /// <summary>
    /// Gives every bone whose <see cref="ModelBone.Name"/> the skeleton refuses another name, bone order kept: ':' and '/' become
    /// '_', an empty name becomes "blk" + the node's block, and a name another bone already has gets "#" + the block
    /// (the form <see cref="Nif.NifFile.NodeName"/> uses for repeated names). A name the skeleton takes is left as it is.
    /// </summary>
    public static void Assign(List<ModelBone> bones)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in bones) if (Accepted(b.Name)) used.Add(b.Name);
        foreach (var b in bones)
        {
            if (Accepted(b.Name)) continue;
            string n = string.IsNullOrEmpty(b.Name) ? "blk" + b.Block : Safe(b.Name);
            while (!used.Add(n)) n += "#" + b.Block;
            b.SkeletonName = n;
        }
    }
}

/// <summary>Which faces a mesh's draw culls (<see cref="ModelMesh.Cull"/>).</summary>
public enum FaceCull { Back, Front, None }

/// <summary>A cull mode under a mirrored world transform.</summary>
public static class FaceCulls
{
    /// <summary>
    /// The side Godot must cull for a mesh drawn with <paramref name="cull"/> under a world transform with a negative
    /// determinant: D3D9 culls by the screen-space winding with the render state's cull mode whatever the world matrix
    /// (NiDX9RenderState::ApplyStencil, NiDX9RenderState.cpp:615, the left-handed column only from SetLeftRightSwap,
    /// which the client never calls), so a mirrored mesh shows its other side; Godot flips the culled side for a mirrored
    /// instance, so back and front swap here. Unmirrored, or no culling: unchanged.
    /// </summary>
    public static FaceCull UnderWorld(this FaceCull cull, bool mirrored) =>
        !mirrored ? cull : cull switch { FaceCull.Back => FaceCull.Front, FaceCull.Front => FaceCull.Back, _ => FaceCull.None };
}

/// <summary>The blend a mesh draws with (ModelMesh.Blend).</summary>
public enum BlendForm { Opaque, Mix, Add, AddUnweighted }

/// <summary>The blend form of NiAlphaProperty flags (ModelMesh.Blend; the effects' particle systems, ParticleSystemDef.Blend):
/// blending off (or no property) Opaque; dest ONE with source ONE AddUnweighted (dst + src), with any other source Add
/// (dst + src * a); any other dest Mix (NiDX9RenderState::ApplyAlpha, NiDX9RenderState.cpp:450-464).</summary>
public static class BlendForms
{
    public static BlendForm Of(int alphaFlags) => alphaFlags < 0 || (alphaFlags & 1) == 0 ? BlendForm.Opaque
        : ((alphaFlags >> 5) & 15) == 0 ? (((alphaFlags >> 1) & 15) == 0 ? BlendForm.AddUnweighted : BlendForm.Add)
        : BlendForm.Mix;
}

public sealed partial class ModelMesh
{
    public int Block = -1;                // the NiMesh block this came from
    public string Name;                   // unique in the model (NifFile.NodeName): the target of a controller or kf channel
    public string FileName;               // the mesh's name in the file (body cuts, replace and self-node lookups)
    /// <summary>A line list (NiPrimitiveType::PRIMITIVE_LINES): <see cref="Indices"/> holds two per line. Such a mesh is in
    /// <see cref="ModelData.Lines"/>, never in <see cref="ModelData.Meshes"/>, whose users all read triangles.</summary>
    public bool Lines;
    public bool Skinned;
    public Dictionary<int, Xform> SkinBinds;  // skinned only: bone index -> scene root -> bone at this skin's bind
    /// <summary>Skinned meshes: the bones its vertices are weighted to and its joints renumbered into them (<see cref="SkinJointMap"/>),
    /// made on first use from <see cref="Joints"/> and <see cref="Weights"/> (set once at load); null without them.</summary>
    public SkinJointMap SkinJoints => skinJoints ??= Geometry is { } g ? SkinJointMap.Of(g) : SkinJointMap.Of(Joints, Weights);
    SkinJointMap skinJoints;
    public int ParentBone = -1;           // rigid meshes: the NiNode they hang from (-1 = scene root)
    /// <summary>The block of the node the mesh hangs from in the file, skinned or not (a node's children, GetObjectByName then
    /// child 0); -1 when it is not under one.</summary>
    public int NodeParent = -1;
    public float[] Bound;                 // the NiMesh "Bounding Sphere" (its model bound): centre xyz, radius; null if absent
    public Xform Local = Xform.Identity;  // rigid meshes: transform relative to ParentBone
    /// <summary>Skinned meshes: the mesh node's transform relative to the scene root, which places <see cref="Bound"/> (the
    /// model bound is in the mesh's own space; its world bound is the mesh's world transform times it, NiBound::Update).</summary>
    public Xform BoundToRoot = Xform.Identity;
    /// <summary>Skinned meshes: the mesh node's own local transform (relative to its parent in the file), which it keeps when
    /// the client hangs it elsewhere (a kfm item's self mesh, CKfmModel::vfunc_12, kfmmodel.cpp:533-537).</summary>
    public Xform SkinMeshLocal = Xform.Identity;
    /// <summary>Skinned meshes: the skin's "Skeleton Transform" (m_kRootBoneParentToSkinTransform), the root bone's parent
    /// (the scene root) to skin space. Hardware skinning draws a vertex at the mesh's world times it times the bone's pose
    /// relative to the scene root (NiSkinningMeshModifier.cpp:891-908, GetWorldToSkinTransform in the .inl:58-64).</summary>
    public Xform SkinTransform = Xform.Identity;
    /// <summary>Skinned meshes whose NiSkinningMeshModifier has RECOMPUTE_BOUNDS (flag 0x2): each skin bone's index and its
    /// "Bone Bounds" entry (centre xyz, radius) in the skin's bone order, else null. The client then rebuilds the model bound
    /// every update from the bones' world transforms (NiSkinningMeshModifier.cpp:913-916, UpdateModelBounds :1036-1056).</summary>
    public List<(int Bone, float[] Bound)> BoneBounds;
    /// <summary>With <see cref="BoneBounds"/>: the mesh node relative to the scene root, times the skin's Skeleton Transform
    /// (m_kRootBoneParentToSkinTransform), times the scene root's own transform. UpdateModelBounds maps the merged bone bound
    /// by GetWorldToSkinTransform = SkeletonTransform * RootBoneParentWorld^-1 (NiSkinningMeshModifier.inl:58-65) and the mesh
    /// world transform then places it, so in skeleton (scene root) space the world bound is this times the merged bound.</summary>
    public Xform BoneBoundsToRoot = Xform.Identity;
    /// <summary>Skinned meshes: the frame PerformPick tests the mesh's triangles in, relative to the scene root. The pick reads
    /// the POSITION stream as stored, unskinned, at the mesh's world transform (FindIntersectionsMeshPosition,
    /// NiCollisionTraversals.cpp:2248-2330); the held <see cref="Positions"/> were moved to the scene root by the skin's
    /// first bone bind, so this is the mesh node relative to the scene root times the inverse of that move.</summary>
    public Xform PickToRoot = Xform.Identity;
    /// <summary>The mesh's POSITION stream (index 0) is one PerformPick can read: an F_FLOAT32_3 component in a stream with
    /// CPU_READ access (bit 0x01). FindIntersectionsMeshPosition (NiCollisionTraversals.cpp:2248-2330) locks it with LOCK_READ
    /// and that format; without it the mesh gives no triangle hit. Restore data: no skinned mesh has one (their POSITION_BP
    /// streams are GPU only, a software skin's POSITION is access 0x18), rigid meshes have 0x13 or 0x15 (readable) or 0x12.</summary>
    public bool PositionReadable;
    /// <summary>With <see cref="BoneBounds"/>: each entry's bone by its name in the file (FileName, else Name), the key an
    /// item's skin binds to the body's bone of that name by (FUN_141421f30, itemugcmesh.cpp:271-290).</summary>
    public string[] BoneBoundNames;
    public bool AlphaTest;                // has an NiAlphaProperty
    public float[] Ambient, Diffuse, Emissive;   // NiMaterialProperty colours (rgb), or null without a material
    public float[] Specular;              // NiMaterialProperty specular colour (rgb), or null
    public float Glossiness;              // NiMaterialProperty glossiness (the specular power)
    /// <summary>The alpha the material draws with: the NiMaterialProperty's (1 without a material), or the value an active
    /// CLAMP NiAlphaController holds on it (ModelData.ReadAlphaHold; <see cref="AlphaHeld"/>).</summary>
    public float MaterialAlpha = 1f;
    /// <summary>A CLAMP NiAlphaController holds <see cref="MaterialAlpha"/>; <see cref="NifAlpha"/> is the stored one.</summary>
    public bool AlphaHeld;
    /// <summary>The held controller's alpha at time 0, where a trigger record's stop leaves it (<see cref="AlphaAtStart"/>).</summary>
    public float AlphaHoldStart;
    /// <summary>The material alpha with the mesh's controllers at time 0 and stopped (a looping one is the shader's).</summary>
    public float AlphaAtStart => AlphaHeld ? AlphaHoldStart : MaterialAlpha;
    /// <summary>The mesh's own controllers change what it draws: a running one (<see cref="AnimatesMaterial"/>) or a held one.</summary>
    public bool HasOwnControllers => AnimatesMaterial || AlphaHeld || UvHolds.Count > 0;
    /// <summary>The NiMaterialProperty's stored alpha (1 without a material).</summary>
    public float NifAlpha = 1f;
    /// <summary>Draws with the stored alpha, not a held one (an effect runs its alpha controllers from its own start).</summary>
    public ModelMesh UseNifAlpha() { if (AlphaHeld) (MaterialAlpha, AlphaHeld) = (NifAlpha, false); return this; }
    /// <summary>The NiMesh's NiAVObject flags as streamed (NiAVObject::LoadBinary, NiAVObject.cpp:613).</summary>
    public int Flags;
    public AlphaAnim AlphaAnim;           // an NiAlphaController on that material, which animates its alpha, or null
    /// <summary>The material has an NiAlphaController of any kind (a kf sequence may drive it, with no interpolator of its own):
    /// the client's SetNodeAlpha leaves such a material alone (HasAlphaControllerProperty, alphaanimation.cpp:412-421).</summary>
    public bool HasAlphaController;
    /// <summary>The mesh or a node above it carries a "NoShadow" UserPropBuffer tag (NifModel.TaggedNoShadow): the client's
    /// caster walks skip that subtree, so the mesh never casts.</summary>
    public bool NoShadow;
    /// <summary>The client gives the mesh's subtree a fog-off NiFogProperty (NifModel.FogOff), so it draws without the depth
    /// fog; the height fog is its own switch and stays.</summary>
    public bool NoFog;
    /// <summary>The mesh or a node above it carries a "shimmer" UserPropBuffer tag (NifModel.TaggedShimmer): the client never
    /// draws it in the scene; it only writes the screen offset the heat shimmer pass bends the scene by.</summary>
    public bool Shimmer;
    /// <summary>The mesh or a node above it carries a "noOutline" UserPropBuffer tag (<see cref="ModelData.TaggedNoOutline"/>):
    /// SetHighlight (util.cpp:1383-1385), SetEntityHighlight's walk (util.cpp:1407-1409) and CollectOutlineTargets
    /// (ms2outlinepreprocessor.cpp:237-240) skip that subtree, so the outline pass never draws it.</summary>
    public bool NoOutline;
    /// <summary>How the mesh glows at night under the day and night cycle (World.NightGlow); set as a field model loads.</summary>
    public World.NightGlowForm NightGlow;
    /// <summary>A <see cref="World.NightGlowForm.Bright"/> mesh's top brightness on its base texture (World.NightGlow.Top),
    /// which its glow's mask is relative to (World.NightGlow.Param); 0 when not read.</summary>
    public float NightGlowTop;
    public bool SpecularOn;              // an NiSpecularProperty with its enable flag set
    public int AlphaFlags = -1;           // NiAlphaProperty flags, -1 without one
    public int AlphaThreshold;            // NiAlphaProperty test threshold (0..255)
    public int VertexColorFlags = -1;     // NiVertexColorProperty flags, -1 without one (inherited from the scene root)
    /// <summary>NiZBufferProperty flags of the nearest one on the mesh or its ancestors (Gamebryo's property inheritance:
    /// a child's property replaces its parent's), else the default property's 15: test on, write on, TEST_LESSEQUAL
    /// (NiZBufferProperty.inl:17-23). Bit 0 = test, bit 1 = write, bits 2-5 = test function (NiZBufferProperty.h:79-82).</summary>
    public int ZFlags = 15;
    public bool ZTest => (ZFlags & 1) != 0;
    public bool ZWrite => (ZFlags & 2) != 0;
    /// <summary>NiStencilProperty draw mode of the nearest one (bits 10-11, NiStencilProperty.h:121-122): 0 DRAW_CCW_OR_BOTH
    /// (the default property's, NiStencilProperty.inl:27), 1 DRAW_CCW, 2 DRAW_CW, 3 DRAW_BOTH (no culling).</summary>
    public int DrawMode;
    /// <summary>The faces the renderer culls for <see cref="DrawMode"/>, as NiDX9RenderState maps the draw mode with left-handed
    /// culling off (NiDX9RenderState::ApplyStencil, NiDX9RenderState.cpp:592, mapping :380-389): DRAW_BOTH none, DRAW_CW the front faces, DRAW_CCW and DRAW_CCW_OR_BOTH the
    /// back faces (front = the winding the model builders emit).</summary>
    public FaceCull Cull => DrawMode switch { 3 => FaceCull.None, 2 => FaceCull.Front, _ => FaceCull.Back };
    /// <summary>Under an NiSortAdjustNode whose mode is SORTING_OFF: the renderer draws the mesh unsorted, in scene order, after
    /// the opaque buckets and before the depth-sorted alpha list. The outermost sort-adjust ancestor decides, as its OnVisible
    /// marks its whole subtree's visible objects after the inner ones did (NiSortAdjustNode.cpp:36-57).</summary>
    public bool NoSort;
    /// <summary>Rigid meshes: the bone of the nearest NiBillboardNode above the mesh, or -1. Its FaceMode is BillboardMode
    /// (NiBillboardNode.h:34-41: 0 ALWAYS_FACE_CAMERA, 1 ROTATE_ABOUT_UP, 2 RIGID_FACE_CAMERA, 3 ALWAYS_FACE_CENTER,
    /// 4 RIGID_FACE_CENTER), and InBillboard takes the mesh's space to that node's.</summary>
    public int Billboard = -1;
    public int BillboardMode;
    public Xform InBillboard = Xform.Identity;
    /// <summary>A controller the field shader runs from the scene time: the alpha, a flipbook on the base or dark map, a uv
    /// controller on a map it draws (base, dark, glow, decal0), or a keyed morph.</summary>
    public bool AnimatesMaterial => AlphaAnim != null || FlipSlot is "base" or "dark" || UvAnims.Any(s => s.Slot is "base" or "dark" or "glow" or "decal0") || Morph != null;
    public bool AlphaBlendOn => AlphaFlags >= 0 && (AlphaFlags & 1) != 0;
    public bool AlphaTestOn => AlphaFlags >= 0 && (AlphaFlags & 0x200) != 0;
    /// <summary>NiAlphaProperty test function, flag bits 10-12 (TEST_FUNC_MASK 0x1c00, NiAlphaProperty.h:116-118): 0 ALWAYS,
    /// 1 LESS, 2 EQUAL, 3 LESSEQUAL, 4 GREATER, 5 NOTEQUAL, 6 GREATEREQUAL, 7 NEVER (NiAlphaProperty.h:49-56).</summary>
    public int AlphaTestFunc => AlphaFlags >= 0 ? (AlphaFlags >> 10) & 7 : 0;
    /// <summary>The pixel shader runs the alpha test: the property has the test flag and a function other than TEST_ALWAYS
    /// (NiStandardMaterialDescriptor.cpp:665-672 sets ALPHATEST only then). A mesh without the flag is never tested, whatever
    /// its threshold: the renderer hands it reference 0 and no clip side (D3D11ShaderConstantMap.cpp:3647,3692).</summary>
    public bool AlphaTests => AlphaTestOn && AlphaTestFunc != 0;
    /// <summary>The alpha test reference the D3D11 renderer hands the pixel shader: the property's threshold / 255 while it
    /// tests, else 0 (SCM_DEF_ALPHA_TEST_REF, D3D11ShaderConstantMap.cpp:3690-3700).</summary>
    public float AlphaTestRef => AlphaTestOn ? AlphaThreshold / 255f : 0f;
    /// <summary>When the pixel shader clips, as SCM_DEF_ALPHA_TEST_FUNC fills it (D3D11ShaderConstantMap.cpp:3630-3687):
    /// x clip above the reference, y below it, z equal to it. Without the property's test flag every side stays 0 (:3647).</summary>
    public (bool Above, bool Below, bool Equal) AlphaTestClip => !AlphaTestOn ? (false, false, false) : AlphaTestFunc switch
    {
        1 => (true, false, true),     // TEST_LESS
        2 => (true, true, false),     // TEST_EQUAL
        3 => (true, false, false),    // TEST_LESSEQUAL
        4 => (false, true, true),     // TEST_GREATER
        5 => (false, false, true),    // TEST_NOTEQUAL
        6 => (false, true, false),    // TEST_GREATEREQUAL
        7 => (true, true, true),      // TEST_NEVER
        _ => (false, false, false),   // TEST_ALWAYS
    };
    /// <summary>The pixel survives the test with <see cref="AlphaTestClip"/> against <paramref name="reference"/>.</summary>
    public bool AlphaTestKeeps(float alpha, float reference)
    {
        var (above, below, equal) = AlphaTestClip;
        return !(above && alpha > reference || below && alpha < reference || equal && alpha == reference);
    }
    /// <summary>The NiVertexColorProperty lighting mode is LIGHTING_E (flags bit 3 clear); without the property it is LIGHTING_E_A_D.</summary>
    public bool LightingE => VertexColorFlags >= 0 && (VertexColorFlags & 8) == 0;

    /// <summary>Which colour terms the mesh's vertex colours replace (NiStandardMaterial::HandleInitialSpecAmbDiffEmissiveColor,
    /// NiStandardMaterial.cpp:4377-4450). The source is the NiVertexColorProperty flags bits 4-5. EMISSIVE (1): the vertex colour is
    /// the emissive, in either lighting mode. AMB_DIFF (2): the vertex colour is the ambient and the diffuse, only with lighting
    /// E_A_D. The MS2 source 3 ("MS2: v2525"): the vertex colour is the ambient alone, also only with E_A_D. The opacity is split
    /// from the diffuse colour, or from the emissive under LIGHTING_E (:4436-4450), so it is the vertex alpha when the vertex
    /// colour is that term: AMB_DIFF with E_A_D, EMISSIVE with E. A mesh without a vertex colour stream keeps the material's
    /// terms. Effect meshes (EffectMesh.VertexColors) and character meshes (ModelBuilder.CharacterMaterial) take it from here.
    /// STILL-OPEN: the field meshes still use <see cref="VertexColorsAmbDiff"/>, which does not require E_A_D.</summary>
    public VertexColorUse VertexColors
    {
        get
        {
            if (!HasColors || VertexColorFlags < 0) return default;
            int src = (VertexColorFlags >> 4) & 3;
            bool ead = !LightingE;
            return src switch
            {
                1 => new VertexColorUse(true, false, false, !ead),
                2 when ead => new VertexColorUse(false, true, true, true),
                3 when ead => new VertexColorUse(false, false, true, false),
                _ => default,
            };
        }
    }

    /// <summary>NiAlphaProperty source blend factor, flag bits 1-4 (ONE 0, ZERO 1, SRCCOLOR 2, INVSRCCOLOR 3, DESTCOLOR 4,
    /// INVDESTCOLOR 5, SRCALPHA 6, INVSRCALPHA 7, NiAlphaProperty.h:31-45; SRC_BLEND_MASK 0x1e, :112-113).</summary>
    public int BlendSrc => AlphaFlags >= 0 ? (AlphaFlags >> 1) & 15 : 6;
    /// <summary>NiAlphaProperty destination blend factor, flag bits 5-8 (DEST_BLEND_MASK 0x1e0, :114-115); the same factor values.</summary>
    public int BlendDst => AlphaFlags >= 0 ? (AlphaFlags >> 5) & 15 : 7;

    /// <summary>How the mesh's colour meets the target, from the NiAlphaProperty blend bit and factors, which the renderer hands
    /// the D3D blend state as they are (NiDX9RenderState::ApplyAlpha, NiDX9RenderState.cpp:450-464): none (opaque),
    /// SRCALPHA / INVSRCALPHA (Mix: src * a + dst * (1 - a)), any source over ONE weighted by the source alpha (Add:
    /// dst + src * a), and ONE / ONE (AddUnweighted: dst + src, the opacity does not scale it). Every blended character and
    /// map mesh is one of these (probe over the Npc, Item and Map NIFs).</summary>
    public BlendForm Blend => BlendForms.Of(AlphaFlags);

    /// <summary>The opacity the pixel shader tests and blends: the material alpha (the animated one when an NiAlphaController
    /// drives it), or the vertex alpha where the vertex colour stands in for the term the opacity is split from
    /// (<see cref="VertexColors"/>), times the base map's alpha (HandleBaseMap, NiStandardMaterial.cpp:4503-4525).</summary>
    public static float Opacity(float baseAlpha, float materialAlpha, float vertexAlpha, bool vertexOpacity)
        => baseAlpha * (vertexOpacity ? vertexAlpha : materialAlpha);

    /// <summary>Vertex colours replace the material's ambient and diffuse (NiVertexColorProperty source AMB_DIFF).</summary>
    public bool VertexColorsAmbDiff => HasColors && VertexColorFlags >= 0 && ((VertexColorFlags >> 4) & 3) == 2;
    public Dictionary<string, string> Textures = new();   // base, normal, gloss, glow, dark, detail, decal0, shaderN
    public Dictionary<string, TexMap> Maps = new();       // the same keys: each map's uv set, clamp and filter modes and static transform
    /// <summary>A normal or parallax map with a tangent frame (the descriptor's NORMAL_NBT, NiStandardMaterialDescriptor.cpp:695-728):
    /// the client lights the mesh per pixel even without a shadow map (NiStandardMaterial.cpp:657-659, NORMALMAPCOUNT /
    /// PARALLAXMAPCOUNT turn PERVERTEXFORLIGHTS off); other field meshes light per vertex.</summary>
    public bool PixelLit => HasTangents && (Textures.ContainsKey("normal") || Textures.ContainsKey("parallax"));
    public string FlipSlot;               // texture slot an NiFlipController cycles (base, dark, ...), or null
    public string[] FlipFrames;           // its source file names, played evenly over FlipPeriod seconds, looping
    public float FlipPeriod;
    /// <summary>The NiFlipControllers on the mesh's NiTexturingProperty by the map each sets (its affected map: 0 base, 1 dark,
    /// 2 detail, 3 gloss, 4 glow, ..., NiFlipController.cpp:163-197), those the nif marks manager controlled (flag 0x20, as
    /// the exporter leaves a controller a kf sequence drives; the pose handler sets it too): their sources, in order, are what a kf
    /// sequence's flip evaluator indexes (<see cref="KfAnimation.TextureFlip"/>). A sequence binds an evaluator to the
    /// controller of that type whose GetCtlrID, the affected map as a number (NiFlipController.cpp:230-236), is the
    /// evaluator's Controller ID (NiMultiTargetPoseHandler::AddInterpControllerInfos, NiMultiTargetPoseHandler.cpp:1079-1131),
    /// and makes it manager controlled, so its own Update does nothing (:133-136). Null when there is none.</summary>
    public Dictionary<int, string[]> FlipMaps;
    public List<UvAnim> UvAnims = new();  // NiTextureTransformControllers: translate, rotate or scale of one map
    /// <summary>The active CLAMP NiTextureTransformControllers. Not APP_INIT, so a field model's app time is past their stop
    /// when the field is entered, and each holds its last key: a constant on the map's transform (ModelBuilder).</summary>
    public List<UvAnim> UvHolds = new();
    /// <summary>An NiTextureTransformController on the texturing property drives the glow slot (any flags): a chaoslight
    /// part puts no layer on such a mesh when it has a glow map (ChaosLightEffect::AddLayers).</summary>
    public bool GlowMapDriven;
    /// <summary>A manager-controlled NiTextureTransformController (flag 0x20) sits on the mesh's NiTexturingProperty,
    /// driven by KF sequence evaluators (<see cref="KfAnimation.TextureTransforms"/>; NiTextureTransformController::Update,
    /// NiTextureTransformController.cpp:110).</summary>
    public bool HasSeqUv;
    /// <summary>The maps (bit = index in the texturing property's slot order: base, dark, detail, gloss, glow, bump,
    /// normal, parallax, decal0) an NiTextureTransformController sits on, any flags: a KF sequence can move each of them,
    /// past 0..1 too, whatever the mesh's own uv. A sequence drives only a controller already on the property, found by
    /// type and id (NiMultiTargetPoseHandler::FillInfo, NiMultiTargetPoseHandler.cpp:1169-1198), so a map with none stays
    /// where its uv puts it.</summary>
    public int SeqUvSlots;
    /// <summary>Whether a texture transform controller a KF sequence can drive sits on the map in this slot
    /// (<see cref="SeqUvSlots"/>).</summary>
    public bool SeqUvMoves(string slot) => Array.IndexOf(TextureSlotNames, slot) is var i && i >= 0 && (SeqUvSlots & (1 << i)) != 0;
    /// <summary>The texturing property's map slots in file order (NiTexturingProperty base .. decal0).</summary>
    public static readonly string[] TextureSlotNames = { "base", "dark", "detail", "gloss", "glow", "bump", "normal", "parallax", "decal0" };

    /// <summary>The static transform the field shaders draw a map with (ModelBuilder.SetUvTransforms), or null for none:
    /// the map's own NiTextureTransform, or the controller default one (NiTextureTransformController.cpp:146-151,
    /// TexTransform.ControllerDefault) when a controller moves or holds a map that has no transform (moved: a running
    /// UvAnim on it), with each UvHold's last key set on it. A hold needs the map itself (Maps has the slot): on a slot the
    /// mesh has no map in it is dropped, as nothing samples that slot.</summary>
    /// <param name="atStart">the holds at time 0 (a stopped trigger mesh) instead of past their stop</param>
    public TexTransform DrawnTransform(string slot, bool moved, bool atStart = false)
    {
        Maps.TryGetValue(slot, out var tm);
        bool held = tm != null && UvHolds.Exists(h => h.Slot == slot);
        var t = tm?.Transform ?? (moved || held ? TexTransform.ControllerDefault() : null);
        if (t == null || !held) return t;
        t = t.Clone();
        foreach (var h in UvHolds)
            if (h.Slot == slot) t.Set(h.Operation, atStart ? h.ClampedAt(0f) : h.Values[^1]);
        return t;
    }
    public MorphAnim Morph;               // a keyed relative POSITION morph (Positions = its target 0), or null
    /// <summary>A keyed morph whatever its target and key counts: <see cref="Morph"/> when the field shader takes it, else
    /// one whose <see cref="MorphAnim.Base"/> holds target 0 (Positions then have the fixed weights baked). The effect
    /// runtime weighs the targets on the CPU, so it takes every one of these.</summary>
    public MorphAnim AnyMorph;
    /// <summary>A morph with fixed weights alone (Positions have them baked) on a mesh named "Editable Mesh"
    /// (<see cref="CapPlacementMath.MorphMeshName"/>), its target 0 in <see cref="MorphAnim.Base"/>: a cap without capAttach
    /// sets every target weight to CCapExtraData m_f58 (<see cref="CapPlacementMath.MorphedPositions"/>), or null.</summary>
    public MorphAnim CapMorph;
    /// <summary>A morph with fixed weights alone (Positions have them baked) on a mesh named "HR:0", "HR0:0" or "HR1:1"
    /// (<see cref="HairMorphMath.PartOf"/>), its target 0 in <see cref="MorphAnim.Base"/>: a hair model sets every target weight to
    /// the hair's part scale (<see cref="HairMorphMath.PartScale"/>, CNifModel::vfunc_10, nifmodel.cpp:202-204), or null.</summary>
    public MorphAnim HairMorph;
    /// <summary>A copy of this mesh drawing <paramref name="positions"/> (its other arrays shared, no <see cref="CapMorph"/>
    /// or <see cref="HairMorph"/>).</summary>
    public ModelMesh WithPositions(float[] positions)
    {
        var c = (ModelMesh)MemberwiseClone();
        c.Positions = positions;
        c.CapMorph = null;
        c.HairMorph = null;
        return c;
    }
    public string Material;               // active Gamebryo material name (MS2CharacterSkinMaterial, ...), or null
    /// <summary>The client swaps this mesh to MS2AlphaBoostMaterial when the model of a Mesh or Actor entity loads
    /// (<see cref="ModelData.AlphaBoost"/>; FUN_141567000 @0x141567000, unit_141567000.cpp:112-124): field statics and
    /// character-path models alike.</summary>
    public bool AlphaBoost;
    /// <summary>The material the mesh draws with: MS2AlphaBoostMaterial where <see cref="AlphaBoost"/>
    /// swapped it, else <see cref="Material"/> (null: the renderer's default NiStandardMaterial).</summary>
    public string ActiveMaterial => AlphaBoost ? "MS2AlphaBoostMaterial" : Material;
    public Dictionary<string, float> ExtraFloats = new();      // NiFloatExtraData by name (FresnelBoost, ColorBoost, ...)
    public Dictionary<string, float[]> ExtraColors = new();    // NiColorExtraData by name, rgba (OverrideColor0..2, ...)
    public Dictionary<string, int> ExtraInts = new();          // NiIntegerExtraData by name (ColorOverrideMapIndex, ...)
    public string EnvMap;                 // sphere-mapped environment map (NiTextureEffect) on the mesh, or null
    public float[] EnvU, EnvV;            // its sphere-map axes in the mesh's own space (see ModelData.Load), unit xyz

    public ModelMesh Clone() => (ModelMesh)MemberwiseClone();
}

/// <summary>
/// An active, looping NiTextureTransformController: its value replaces one component of the slot's map transform,
/// Operation 0 translate U, 1 translate V, 2 rotate, 3 scale U, 4 scale V (TexTransform.Set).
/// </summary>
public sealed class UvAnim : FloatAnim
{
    public string Slot;
    public int Operation;
}

/// <summary>
/// An NiTextureTransform: the uv transform of one texture map, uv' = M (u, v, 1). The three methods build M as
/// NiTextureTransform::UpdateMatrix does (NiTextureTransform.cpp:110-250); the shader constant takes M as it is
/// (NiD3DShaderConstantMap::SetupTextureTransformMatrix). An NiTextureTransformController replaces one of the components
/// (NiTextureTransformController::UpdateValue, NiTextureTransformController.cpp:132-184).
/// </summary>
public sealed class TexTransform
{
    public const int MayaDeprecated = 0, Max = 1, Maya = 2;   // NiTextureTransform::TransformMethod (NiTextureTransform.h:24)
    public float TU, TV, SU = 1, SV = 1, Rotate, CU = 0.5f, CV = 0.5f;
    public int Method = Maya;

    public TexTransform Clone() => (TexTransform)MemberwiseClone();

    public void CopyFrom(TexTransform o)
    {
        TU = o.TU; TV = o.TV; SU = o.SU; SV = o.SV; Rotate = o.Rotate; CU = o.CU; CV = o.CV; Method = o.Method;
    }

    /// <summary>The transform a controller makes on a map that has none: translate 0, rotate 0, scale 1, centre 0.5,
    /// MAYA_TRANSFORM (NiTextureTransformController.cpp:146-151).</summary>
    public static TexTransform ControllerDefault() => new();

    /// <summary>Operation 0 translate U, 1 translate V, 2 rotate, 3 scale U, 4 scale V (TransformMember,
    /// NiTextureTransformController.h:34-38): the value replaces that component.</summary>
    public void Set(int operation, float v)
    {
        switch (operation) { case 0: TU = v; break; case 1: TV = v; break; case 2: Rotate = v; break; case 3: SU = v; break; case 4: SV = v; break; }
    }

    /// <summary>The two rows of M: u' = r[0] u + r[1] v + r[2], v' = r[3] u + r[4] v + r[5].</summary>
    public float[] Rows() { var r = new float[6]; Rows(r); return r; }

    /// <summary>The two rows of M into caller-owned storage of at least 6 floats (no allocation: the per-frame uv path).</summary>
    public void Rows(Span<float> r)
    {
        double c = Math.Cos(Rotate), s = Math.Sin(Rotate);
        double sx = SU, sy = SV, tx = TU, ty = TV, cx = CU, cy = CV;
        switch (Method)
        {
            case Max:
                r[0] = (float)(sx * c); r[1] = (float)(sx * s); r[2] = (float)(cx + sx * (c * (-cx - tx) + s * (-cy + ty)));
                r[3] = (float)(-sy * s); r[4] = (float)(sy * c); r[5] = (float)(cy + sy * (-s * (-cx - tx) + c * (-cy + ty)));
                break;
            case Maya:
                r[0] = (float)(c * sx); r[1] = (float)(-s * sy); r[2] = (float)((tx - cx) * c + (-ty - cy + 1) * s + cx);
                r[3] = (float)(-s * sx); r[4] = (float)(-c * sy); r[5] = (float)((-tx + cx) * s + (-ty - cy + 1) * c + cy);
                break;
            default:
                r[0] = (float)(c * sx); r[1] = (float)(-s * sy); r[2] = (float)((tx - cx) * c + (ty - cy) * -s + cx);
                r[3] = (float)(s * sx); r[4] = (float)(c * sy); r[5] = (float)((tx - cx) * s + (ty - cy) * c + cy);
                break;
        }
    }
}

/// <summary>One NiTexturingProperty map: the texture file, the uv set it reads (TEXCOORD_MASK), its clamp mode
/// (CLAMPMODE: 0 clamp S clamp T, 1 clamp S wrap T, 2 wrap S clamp T, 3 wrap both; NiTexturingProperty.h:140-147) and
/// its texture transform, or null. ShaderIndex is a shader map's place in the shader map array (-1 for the fixed maps).</summary>
public sealed class TexMap
{
    public string File;
    public int UvSet;
    public int Clamp = 3;
    /// <summary>The map's filter mode (NiTexturingProperty::FilterMode, its flags' bits 8-11; FILTER_BILERP when the map
    /// sets none, NiTexturingProperty::Map::Map, NiTexturingProperty.cpp:903-911): the renderer samples the map through
    /// it (NiDX9FragmentShader::SetupTextures, NiDX9FragmentShader.cpp:487; ms_akD3DFilterMapping, NiDX9Renderer.cpp:2197-2217):
    /// 0 NEAREST (point, no mip levels), 1 BILERP (linear, no mip levels), 2 TRILERP (linear between the mip levels).</summary>
    public int Filter = FilterBilerp;
    /// <summary>The <see cref="Filter"/> modes the data takes (NiTexturingProperty::FilterMode: FILTER_NEAREST, FILTER_BILERP,
    /// FILTER_TRILERP).</summary>
    public const int FilterNearest = 0, FilterBilerp = 1, FilterTrilerp = 2;
    public TexTransform Transform;
    public int ShaderIndex = -1;
    public bool ClampS => Clamp is 0 or 1;
    public bool ClampT => Clamp is 0 or 2;
}

/// <summary>
/// A looping NiAlphaController on the NiMaterialProperty: its NiFloatInterpolator keys, linear (KeyType 1) or Bezier
/// (KeyType 2, NiBezFloatKey with InTan / OutTan in file order). NiTimeController::ComputeScaledTime maps the time as
/// freq * t + phase, looped over Start..Stop; NiFloatKey::GenInterp holds the end values outside the keys.
/// </summary>
public sealed class AlphaAnim : FloatAnim
{
    /// <summary>The most keys the alpha_anim uniform arrays hold (ms2_alpha_anim.gdshaderinc); a controller with more goes to
    /// the shaders as its <see cref="Curve"/>.</summary>
    public const int ShaderKeys = 8;

    /// <summary>The samples in a <see cref="Curve"/>: closer than the keys of the most keyed controllers (201 linear keys 33 ms
    /// apart over 6.7 s: 6.5 ms) and of the traffic signal's green lens (blinks 33 ms apart over 12 s: 11.7 ms).</summary>
    public const int CurveSamples = 1024;

    /// <summary>The keyed value (<see cref="FloatAnim.KeyAt"/>) at <see cref="CurveSamples"/> even steps from the first key's time
    /// to the last's, both ends included: the shaders' alpha curve texture for a controller past <see cref="ShaderKeys"/>.</summary>
    public float[] Curve()
    {
        var r = new float[CurveSamples];
        float t0 = Times[0], t1 = Times[^1];
        for (int i = 0; i < r.Length; i++) r[i] = KeyAt(t0 + (t1 - t0) * i / (r.Length - 1));
        return r;
    }
}

/// <summary>
/// A relative POSITION morph (NiMorphMeshModifier) under a running NiMorphWeightsController (see ModelData.ReadMorph):
/// targets 1.. are offsets from target 0 (the mesh's Positions), each weighted by its NiFloatInterpolator's keys or by
/// a fixed weight. The controller's time maps as freq * t + phase, looped over Start..Stop or, for Clamp, held in it
/// (NiTimeController::ComputeScaledTime).
/// </summary>
public sealed class MorphAnim
{
    public float Start, Stop, Frequency = 1f, Phase;
    public bool Clamp;
    public float[][] Deltas;     // per target 1..: xyz offset per vertex, the mesh's own space
    public float[] Base;         // target 0 when the mesh's Positions are not it (ModelMesh.AnyMorph of a baked morph), else null
    public float[] Static;       // per target 1..: its weight where Weights has no keys
    public FloatAnim[] Weights;  // per target 1..: its keys (KeyType, Times, Values, tangents; time fields unused), or null
}

/// <summary>A looping float controller's time mapping and NiFloatData keys (see <see cref="AlphaAnim"/>).</summary>
public class FloatAnim
{
    public float Start, Stop, Frequency = 1f, Phase;
    public int KeyType;
    public float[] Times, Values, InTans, OutTans;

    /// <summary>The value at scene time <paramref name="time"/> (seconds), as the shader's alpha_anim() gives it
    /// (ms2_alpha_anim.gdshaderinc): the time looped into Start..Stop as freq * t + phase (an empty span holds Start), then
    /// <see cref="KeyAt"/>.</summary>
    public float At(float time)
    {
        float span = Stop - Start;
        return KeyAt(span == 0f ? Start : Start + Mod(Frequency * time + Phase - Start, span));
    }

    /// <summary>A CLAMP controller's value at its own time <paramref name="time"/>: freq * t + phase held inside Start..Stop
    /// (NiTimeController::ComputeScaledTime, NiTimeController.cpp:110-142), then <see cref="KeyAt"/>.</summary>
    public float ClampedAt(float time) => KeyAt(MathF.Min(MathF.Max(Frequency * time + Phase, Start), Stop));

    /// <summary>The keys' value at controller time <paramref name="t"/>: the end values outside the keys, else the segment's
    /// lerp (KeyType 1) or Bezier (KeyType 2: NiInterpScalar::Bezier, NiInterpScalar.cpp:26-36, with the first key's OutTan
    /// and the next key's InTan).</summary>
    public float KeyAt(float t)
    {
        int n = Times?.Length ?? 0;
        if (n == 0 || Values == null) return 0f;
        if (t <= Times[0]) return Values[0];
        for (int i = 0; i + 1 < n; i++)
        {
            float t0 = Times[i], t1 = Times[i + 1];
            if (t > t1) continue;
            float u = (t - t0) / MathF.Max(t1 - t0, 1e-6f);
            float p = Values[i], q = Values[i + 1];
            if (KeyType != 2) return p * (1f - u) + q * u;
            float dp = OutTans != null && i < OutTans.Length ? OutTans[i] : 0f;
            float dq = InTans != null && i + 1 < InTans.Length ? InTans[i + 1] : 0f;
            float a = 3f * (q - p) - (dq + 2f * dp), b = dp + dq - 2f * (q - p);
            return p + (dp + (a + b * u) * u) * u;
        }
        return Values[n - 1];
    }

    // GLSL mod: x - y * floor(x / y)
    static float Mod(float x, float y) => x - y * MathF.Floor(x / y);
}

/// <summary>
/// The MS2 conventions over a NIF scene graph: skeleton (every NiNode below the root), skinned / rigid NiMesh
/// geometry and material texture names. MS2 is Z-up; values are kept in file units and axes.
/// </summary>
public sealed class ModelData
{
    public string RootName;
    public Xform RootLocal;
    public List<ModelBone> Bones = new();
    /// <summary>The bones the nif holds a moving NiTransformController for (keyed or on a path; one with no keys is a constant
    /// pose), a NiBillboardNode's among them (11820091's two planes, clamped, so they stand at their last key; the dark cage's one
    /// has no mesh on it). Not in it: a controller of a tree the scene root does not hold (a NiPhysX prop's own mesh), which nothing draws.</summary>
    public List<string> Controlled = new();
    /// <summary>What hangs in the scene tree without being a bone (meshes, particle systems, lights), by its name in the model:
    /// the bone it hangs from, -1 for the scene root.</summary>
    public Dictionary<string, int> Hung = new(StringComparer.Ordinal);
    public List<ModelMesh> Meshes = new();
    /// <summary>The line list meshes (<see cref="ModelMesh.Lines"/>): NiMesh blocks of PRIMITIVE_LINES, which the client draws
    /// as D3DPT_LINELIST (NiDX9Renderer::GetDX9PrimitiveFromNiMeshPrimitiveType, NiDX9Renderer.cpp:4876-4905). Read as the triangle
    /// meshes are (streams, material, node, transform), kept out of <see cref="Meshes"/>.</summary>
    public List<ModelMesh> Lines = new();
    /// <summary>What the load read on an assumption the file broke, one line per mesh and case: another vertex stream whose
    /// submesh regions are not the position stream's (only the position stream's are read), or two submeshes whose vertex
    /// regions overlap under different bone palettes (the later submesh's palette is kept). Empty on every KMS2, KMS2_DEV
    /// and GMS2 model.</summary>
    public List<string> Warnings = new();

    /// <summary>
    /// Where an attached asset's self node goes when the body lacks the target node: the body's rigid mesh named
    /// <paramref name="target"/> gives the bone it hangs on and kXf, its local transform (FUN_141202280 @0x141202280,
    /// equipmodel.cpp:993). A replace asset always hangs on Bip01 Head (CKfmModel::vfunc_13 @0x14143e900, kfmmodel.cpp:548-585)
    /// with SetLocalTransform(kXf * local); a non-replace asset hangs on that mesh's own bone (vfunc_12 @0x14143e670,
    /// kfmmodel.cpp:518-544). Without such a mesh: Bip01 Head, no offset (Local null). The mesh is found by the exact name only;
    /// the client's "<part><suffix>" suffix loop (FUN_141202280) is not ported (STILL-OPEN). Bone is the bone's name on the
    /// body's skeleton (<see cref="ModelBone.SkeletonName"/>), what a bone attachment takes.
    /// </summary>
    public (string Bone, Xform? Local) FindBodyAttach(string target, bool replace)
    {
        var m = Meshes.FirstOrDefault(x => x.FileName == target && x.ParentBone >= 0);
        if (m == null) return ("Bip01 Head", null);
        return (replace ? "Bip01 Head" : Bones[m.ParentBone].SkeletonName, m.Local);
    }

    public int BoneIndex(string name) => Bones.FindIndex(b => b.Name == name);

    /// <summary>Whether a kfm with model root <paramref name="root"/> drives less than this whole model: the root is not the scene
    /// root (<see cref="KfAnimation.On"/>). A root the model does not have drives nothing.</summary>
    public bool SequenceRootLimits(string root) => !string.IsNullOrEmpty(root) && root != RootName;

    /// <summary>The node a kfm names as its model root: the first bone of that name, depth first as <see cref="Bones"/> keeps
    /// them (NiNode::GetObjectByName); -1 when the model has none.</summary>
    public int SequenceRootBone(string root) => Bones.FindIndex(b => b.FileName == root);

    /// <summary>Whether bone <paramref name="bone"/> is the node a kfm names as its model root or lies under it.</summary>
    public bool UnderSequenceRoot(int bone, string root) => Under(bone, SequenceRootBone(root));

    bool Under(int bone, int top)
    {
        for (int b = bone; b >= 0 && top >= 0; b = Bones[b].Parent) if (b == top) return true;
        return false;
    }

    /// <summary>Whether what an evaluator names <paramref name="node"/> lies outside the root <paramref name="top"/>
    /// (<see cref="SequenceRootBone"/>): a bone, or what hangs from one (<see cref="Hung"/>). A name the model does not have is
    /// bound to nothing either way and counts as outside only of a root it does not have.</summary>
    public bool OutsideSequenceRoot(string node, int top) =>
        top < 0 || ((BoneIndex(node) is >= 0 and var b || Hung.TryGetValue(node, out b)) && !Under(b, top));

    /// <summary>
    /// Which meshes an attached nif asset draws: the client attaches only the objects FUN_141422110 (@0x141422110,
    /// itemugcmesh.cpp:293-318) collects for the self node <paramref name="prefix"/> (CNifModel::vfunc_12 and the replace path
    /// vfunc_13, nifmodel.cpp:232-290); the asset's own root is in no scene (vfunc_14 = m_unk_f0, cached or cloned only by
    /// CNifLoadingService::Load, nifeffectparam.cpp:2376-2420), so a mesh that is not collected and has no collected ancestor
    /// is never drawn. Collected: GetObjectByName(prefix), the first object of that exact name; then a walk from the root
    /// (Unk_NodeQueue, alphaanimation.cpp:344-388, the root included) that stops at every name starting with the prefix,
    /// collecting it unless the name is the prefix itself. A root starting with the prefix, or an empty prefix, collects the
    /// root: everything draws, and null is returned. Otherwise one flag per <see cref="Meshes"/> entry. The exact-name pick
    /// takes the first node in the depth-first order <see cref="Bones"/> keeps, then the first mesh; GetObjectByName visits a
    /// node's mesh children in the file's child order among its nodes, which differs only with two objects of that name.
    /// </summary>
    public bool[] SelfCollected(string prefix)
    {
        if (string.IsNullOrEmpty(prefix) || (RootName ?? "").StartsWith(prefix, StringComparison.Ordinal)) return null;
        int pickBone = Bones.FindIndex(b => b.FileName == prefix);
        int pickMesh = pickBone < 0 ? Meshes.FindIndex(m => m.FileName == prefix) : -1;
        var boneOfBlock = new Dictionary<int, int>(Bones.Count);
        for (int i = 0; i < Bones.Count; i++) boneOfBlock[Bones[i].Block] = i;
        // per bone: 1 = collected (or under a collected node), 0 = walked into, not collected, -1 = not reached by the walk
        var state = new sbyte[Bones.Count];
        for (int i = 0; i < Bones.Count; i++)   // Bones is depth-first: a parent comes before its children
        {
            int p = Bones[i].Parent;
            sbyte up = p < 0 ? (sbyte)0 : state[p];
            state[i] = i == pickBone ? (sbyte)1 : up != 0 ? up : Stop(Bones[i].FileName);
        }
        var drawn = new bool[Meshes.Count];
        for (int k = 0; k < Meshes.Count; k++)
        {
            var m = Meshes[k];
            sbyte up = boneOfBlock.TryGetValue(m.NodeParent, out int b) ? state[b] : (sbyte)0;
            drawn[k] = k == pickMesh || up == 1 || (up == 0 && Stop(m.FileName) == 1);
        }
        return drawn;

        // a walked object: its name starting with the prefix collects it (1) or, equal to it, stops the walk uncollected (-1)
        sbyte Stop(string name) => !(name ?? "").StartsWith(prefix, StringComparison.Ordinal) ? (sbyte)0 : name == prefix ? (sbyte)-1 : (sbyte)1;
    }

    /// <summary>
    /// FUN_141422f30 (@0x141422f30, itemugcmesh.cpp:455), the test behind CNifModel::vfunc_15 (@0x1415664f0, nifmodel.cpp:293) and
    /// CKfmModel::vfunc_15 (@0x14143ed00, kfmmodel.cpp:598), run over a parsed file's scene graph: true when some object, a node or
    /// a mesh, has no MS2CharacterSkinMaterial among ALL of its materials and its own NiTexturingProperty (GetProperty(8)) has an
    /// NiSourceTexture in shader map 0 (the first entry of the shader map array). It runs on demand over the file
    /// (<see cref="ModelTextureCache"/>); a loaded <see cref="ModelData"/> keeps neither the file nor the answer.
    /// </summary>
    public static bool HasShaderTexture(NifFile nif) => nif.Roots.Count > 0 && ScanShaderTexture(nif, nif.Roots[0]);

    /// <summary>FUN_141422f30's walk (Unk_NodeQueue breadth first from the root) over the file's blocks.</summary>
    internal static bool ScanShaderTexture(NifFile nif, int root)
    {
        var B = nif.Blocks;
        var queue = new Queue<int>(); queue.Enqueue(root);
        var seen = new HashSet<int>();
        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            if (!seen.Add(i)) continue;
            var b = B[i];
            if (b.Has("Children")) foreach (var k in b.Ints("Children")) if (k >= 0) queue.Enqueue((int)k);
            bool skin = false;
            if (b.TryGetValue("Material Data", out var mdv) && mdv is NifStruct md && md.IntOr("Num Materials", 0) > 0
                && md.TryGetValue("Material Name", out var names))
            {
                foreach (var n in names switch { long[] l => l.Select(x => (object)x), object[] o => o, _ => Enumerable.Empty<object>() })
                {
                    string name = n switch
                    {
                        long l => nif.Str(l),
                        NifStruct st when st.TryGetValue("Index", out var ix) && ix is long li => nif.Str(li),
                        _ => null,
                    };
                    if (name == "MS2CharacterSkinMaterial") skin = true;
                }
            }
            if (skin) continue;
            foreach (var p in b.Has("Properties") ? b.Ints("Properties") : Array.Empty<long>())
            {
                if (p < 0 || B[(int)p].Type != "NiTexturingProperty") continue;
                var tex = B[(int)p];
                if (tex.TryGetValue("Shader Textures", out var stv) && stv is object[] sts && sts.Length > 0
                    && sts[0] is NifStruct st0 && st0.IntOr("Has Map", 0) != 0 && st0.Struct("Map").Int("Source") >= 0)
                    return true;
                break;   // GetProperty(8): the first texturing property
            }
        }
        return false;
    }

    /// <summary>
    /// A skinned mesh drawn at the file's node pose, as Gamebryo's skinning draws an unanimated skin
    /// (NiSkinningMeshModifier: vertex = sum w_j BoneWorld_j * SkinBind_j * p), in scene root space; a copy with the
    /// positions, normals and tangent frame moved. A bone outside the mesh's skin binds through World^-1 (identity at
    /// scale 0), as <c>ModelBuilder.SkinOf</c> binds it.
    /// </summary>
    public ModelMesh Posed(ModelMesh m)
    {
        var o = m.Clone();
        var mats = new Dictionary<int, Xform>();
        Xform Mat(int j)
        {
            if (mats.TryGetValue(j, out var x)) return x;
            var w = Bones[j].World;
            x = m.SkinBinds != null && m.SkinBinds.TryGetValue(j, out var b) ? w.Compose(b) : w.S == 0 ? w : Xform.Identity;
            return mats[j] = x;
        }
        int n = m.Positions.Length / 3;
        float[] Move(float[] a, bool point)
        {
            if (a == null) return null;
            var r = new float[a.Length];
            for (int v = 0; v < n; v++)
            {
                double x = 0, y = 0, z = 0;
                for (int k = 0; k < 4; k++)
                {
                    float wt = m.Weights[v * 4 + k];
                    if (wt == 0) continue;
                    var t = Mat(m.Joints[v * 4 + k]);
                    var q = point ? t.Apply(new Vec3(a[v * 3], a[v * 3 + 1], a[v * 3 + 2]))
                                  : (t with { T = new Vec3(0, 0, 0) }).Apply(new Vec3(a[v * 3], a[v * 3 + 1], a[v * 3 + 2]));
                    x += wt * q.X; y += wt * q.Y; z += wt * q.Z;
                }
                if (!point)
                {
                    double l = Math.Sqrt(x * x + y * y + z * z);
                    if (l > 0) { x /= l; y /= l; z /= l; }
                }
                r[v * 3] = (float)x; r[v * 3 + 1] = (float)y; r[v * 3 + 2] = (float)z;
            }
            return r;
        }
        o.Positions = Move(m.Positions, true);
        o.Normals = Move(m.Normals, false);
        o.Tangents = Move(m.Tangents, false);
        o.Binormals = Move(m.Binormals, false);
        return o;
    }

    /// <summary>An NiMesh's stored "Bounding Sphere" (NiBound: Center, Radius), the model bound Gamebryo keeps for it.</summary>
    internal static float[] BoundOf(NifStruct b)
    {
        if (!b.TryGetValue("Bounding Sphere", out var v) || v is not NifStruct bs || !bs.TryGetValue("Center", out var cv) || cv is not NifStruct c) return null;
        var bound = new[] { c.Float("x"), c.Float("y"), c.Float("z"), bs.Float("Radius") };
        return Array.TrueForAll(bound, float.IsFinite) ? bound : null;   // a NaN sphere says nothing about the mesh
    }

    /// <summary>
    /// Takes the triangles (or lines) with a vertex that is not finite out of a mesh: they draw nothing in the client, but
    /// the mesh's box would be NaN, and one transparent draw with a NaN distance breaks the renderer's sort. The Magic Claw
    /// cast effect's sphere is such a mesh, all its vertices NaN. False when nothing is left to draw.
    /// </summary>
    internal static bool DropInvalidVertices(ModelMesh mesh)
    {
        var p = mesh.Positions;
        bool[] bad = null;
        for (int i = 0; i < p.Length; i++)
            if (!float.IsFinite(p[i])) (bad ??= new bool[p.Length / 3])[i / 3] = true;
        if (bad == null) return true;
        for (int v = 0; v < bad.Length; v++)
            if (bad[v]) p[v * 3] = p[v * 3 + 1] = p[v * 3 + 2] = 0;
        return DropFacesOf(mesh, bad);
    }

    /// <summary>Takes the triangles (or lines) with a vertex marked in <paramref name="bad"/> out of the mesh; false when none is left.</summary>
    internal static bool DropFacesOf(ModelMesh mesh, bool[] bad)
    {
        mesh.Own();
        int n = mesh.Lines ? 2 : 3, kept = 0;
        var ix = mesh.Indices;
        var keep = new List<int>(ix.Length);
        int good = -1;
        for (int i = 0; i + n <= ix.Length; i += n)
        {
            bool drop = false;
            for (int k = 0; k < n; k++) drop |= bad[ix[i + k]];
            if (drop) continue;
            for (int k = 0; k < n; k++) keep.Add(ix[i + k]);
            good = ix[i];
            kept++;
        }
        if (kept * n != ix.Length) mesh.Indices = keep.ToArray();
        // the vertices no face uses any more go to one that is used, out of the mesh's box
        if (good >= 0)
            for (int v = 0; v < bad.Length; v++)
                if (bad[v]) Array.Copy(mesh.Positions, good * 3, mesh.Positions, v * 3, 3);
        return kept > 0;
    }

    static Xform XformOf(NifStruct b)
    {
        var t = b.Struct("Translation");
        var r = b.Struct("Rotation");
        // the 9 floats in file order are the matrix row-major for column vectors (nif.xml names them m11 m21 ...)
        var R = r.Values.Select(v => (double)(float)v).ToArray();
        return new Xform(new Vec3(t.Float("x"), t.Float("y"), t.Float("z")), R, b.Float("Scale"));
    }

    static int Code(uint f) => (int)(f & 0xff);

    /// <summary>Byte size of one element of a component format code (n = (f >> 16) &amp; 0xff elements).</summary>
    static int ElemSize(int code) => code switch
    {
        >= 0x01 and <= 0x08 => 1, >= 0x0D and <= 0x10 => 1,
        >= 0x11 and <= 0x18 => 2, >= 0x1D and <= 0x20 => 2,
        >= 0x21 and <= 0x28 => 4,
        >= 0x31 and <= 0x34 => 2, >= 0x35 and <= 0x38 => 4,
        _ => throw new NotSupportedException($"component format 0x{code:x}"),
    };

    static double ReadElem(ReadOnlySpan<byte> d, int o, int code) => code switch
    {
        >= 0x01 and <= 0x04 => (sbyte)d[o],
        (>= 0x05 and <= 0x08) or (>= 0x0D and <= 0x10) => d[o],
        >= 0x11 and <= 0x14 => BinaryPrimitives.ReadInt16LittleEndian(d[o..]),
        (>= 0x15 and <= 0x18) or (>= 0x1D and <= 0x20) => BinaryPrimitives.ReadUInt16LittleEndian(d[o..]),
        >= 0x21 and <= 0x24 => BinaryPrimitives.ReadInt32LittleEndian(d[o..]),
        >= 0x25 and <= 0x28 => BinaryPrimitives.ReadUInt32LittleEndian(d[o..]),
        >= 0x31 and <= 0x34 => (double)BinaryPrimitives.ReadHalfLittleEndian(d[o..]),
        >= 0x35 and <= 0x38 => BinaryPrimitives.ReadSingleLittleEndian(d[o..]),
        _ => throw new NotSupportedException($"component format 0x{code:x}"),
    };

    /// <summary>Decodes a NiMesh's data streams: semantic (with index suffix when &gt; 0) -> (values, width).</summary>
    public static Dictionary<string, (double[] v, int n)> MeshStreams(NifFile nif, int mi)
    {
        var B = nif.Blocks;
        var o = new Dictionary<string, (double[], int)>();
        foreach (var r in B[mi].Structs("Datastreams"))
        {
            var ds = B[(int)r.Int("Stream")];
            var data = ds.Struct("Data").ByteSpan("Data");
            var fmts = ds.Ints("Component Formats").Select(x => (uint)x).ToArray();
            var sems = r.Structs("Component Semantics");
            int rec = 0;
            var comps = new List<(string key, int code, int n, int off)>();
            for (int k = 0; k < fmts.Length; k++)
            {
                int code = Code(fmts[k]), n = (int)((fmts[k] >> 16) & 0xff), size = (int)((fmts[k] >> 8) & 0xff);
                if (ElemSize(code) * n != size && ElemSize(code) != size) throw new InvalidDataException($"format 0x{fmts[k]:x}");
                var nm = nif.StrField(sems[k], "Name");
                long idx = sems[k].Int("Index");
                comps.Add((idx == 0 ? nm : nm + idx, code, n, rec));
                rec += ElemSize(code) * n;
            }
            int count = rec == 0 ? 0 : data.Length / rec;
            foreach (var c in comps)
            {
                var a = new double[count * c.n];
                int es = ElemSize(c.code);
                for (int i = 0; i < count; i++)
                    for (int j = 0; j < c.n; j++)
                        a[i * c.n + j] = ReadElem(data, i * rec + c.off + j * es, c.code);
                o[c.key] = (a, c.n);
            }
        }
        return o;
    }

    /// <summary>
    /// True when NiMesh <paramref name="mi"/>'s POSITION stream (index 0) has the F_FLOAT32_3 format (0x00030437) and CPU_READ
    /// access (bit 0x01 of the stream type's access), as the pick's NiDataStreamElementLock asks
    /// (FindIntersectionsMeshPosition, NiCollisionTraversals.cpp:2248-2330).
    /// </summary>
    public static bool PositionReadable(NifFile nif, int mi)
    {
        if (nif.BlockTypes.Count != nif.Blocks.Count) return false;
        foreach (var r in nif.Blocks[mi].Structs("Datastreams"))
        {
            int si = (int)r.Int("Stream");
            if ((uint)si >= (uint)nif.Blocks.Count) continue;
            var sems = r.Structs("Component Semantics");
            var fmts = nif.Blocks[si].Ints("Component Formats");
            for (int k = 0; k < sems.Length && k < fmts.Length; k++)
            {
                if (nif.StrField(sems[k], "Name") != "POSITION" || sems[k].IntOr("Index", 0) != 0) continue;
                if ((uint)fmts[k] != 0x00030437u) return false;
                var parts = nif.BlockTypes[si].Split('\x01');
                return parts.Length >= 3 && int.TryParse(parts[2], out int access) && (access & 1) != 0;
            }
        }
        return false;
    }

    /// <summary>
    /// Each of the NiMesh's <paramref name="submeshes"/> regions (first element, count) in its stream holding
    /// <paramref name="semantic"/> (index 0): NiDataStreamRef::GetRegionForSubmesh, the stream ref's "Submesh To Region Map"
    /// picking one of the stream's "Regions". Null when the stream is missing, has no map or no regions, or a region is missing
    /// or outside the stream's <paramref name="total"/> elements: the stream is then taken whole.
    /// </summary>
    public static (int Start, int Count)[] SubmeshRegions(NifFile nif, int mesh, string semantic, int submeshes, int total)
    {
        if (submeshes < 1) return null;
        foreach (var r in nif.Blocks[mesh].Structs("Datastreams"))
        {
            bool has = false;
            foreach (var cs in r.Structs("Component Semantics"))
                if (cs.IntOr("Index", 0) == 0 && nif.StrField(cs, "Name") == semantic) { has = true; break; }
            if (!has) continue;
            var map = r.Ints("Submesh To Region Map");
            var regions = nif.Blocks[(int)r.Int("Stream")].Structs("Regions");
            if (map.Length < submeshes || regions.Length == 0) return null;
            var o = new (int, int)[submeshes];
            for (int sm = 0; sm < submeshes; sm++)
            {
                if (map[sm] < 0 || map[sm] >= regions.Length) return null;
                long start = regions[(int)map[sm]].Int("Start Index"), count = regions[(int)map[sm]].Int("Num Indices");
                if (start < 0 || count < 0 || start + count > total) return null;
                o[sm] = ((int)start, (int)count);
            }
            return o;
        }
        return null;
    }

    /// <summary>The first per-vertex stream of the mesh (one element per vertex, <paramref name="vertexCount"/> in all; so not
    /// INDEX, BONE_PALETTE or MORPHWEIGHTS) whose submesh regions are not <paramref name="vertexRegions"/>, by its first
    /// semantic, or null when they all match.</summary>
    static string OtherVertexRegions(NifFile nif, int mesh, (int Start, int Count)[] vertexRegions, int vertexCount)
    {
        foreach (var r in nif.Blocks[mesh].Structs("Datastreams"))
        {
            var names = r.Structs("Component Semantics").Select(cs => nif.StrField(cs, "Name")).ToArray();
            if (names.Contains("INDEX") || names.Contains("BONE_PALETTE")) continue;
            var stream = nif.Blocks[(int)r.Int("Stream")];
            long record = stream.Ints("Component Formats").Sum(f => (long)ElemSize(Code((uint)f)) * ((f >> 16) & 0xff));   // as MeshStreams
            if (record <= 0 || stream.Struct("Data").ByteSpan("Data").Length / record != vertexCount) continue;
            var map = r.Ints("Submesh To Region Map");
            var regions = stream.Structs("Regions");
            for (int sm = 0; sm < vertexRegions.Length; sm++)
            {
                string name = names.Length > 0 ? names[0] : "?";
                if (sm >= map.Length || map[sm] < 0 || map[sm] >= regions.Length) return name;
                var g = regions[(int)map[sm]];
                if (g.Int("Start Index") != vertexRegions[sm].Start || g.Int("Num Indices") != vertexRegions[sm].Count) return name;
            }
        }
        return null;
    }

    /// <summary>
    /// The triangle list the client draws: submesh by submesh, the INDEX region's values counted from the submesh's first vertex.
    /// NiD3DShader::RenderMeshes draws each submesh with DrawIndexedPrimitive(BaseVertexIndex 0, StartIndex = the index region's
    /// start) after PreRenderSubmesh set every vertex stream at its region's start (SetStreamSource offset = region start *
    /// stride, NiD3DShader.cpp:245-289, 526-566), so an index is relative to that region. Without regions the stream is taken
    /// whole, as before; a strip without vertex regions that match its index regions still takes each index region as its own
    /// strip, counted from vertex 0, so no triangle bridges two submeshes.
    /// With <paramref name="strips"/> (Primitive Type 1, PRIMITIVE_TRISTRIPS) each submesh's region is one strip, drawn as
    /// D3DPT_TRIANGLESTRIP (NiDX9Renderer::GetDX9PrimitiveFromNiMeshPrimitiveType, NiDX9Renderer.cpp:4857) with
    /// count - 2 triangles (NiMesh::GetPrimitiveCountFromElementCount, NiMesh.cpp:312). It is unrolled as the engine's
    /// NiMeshAlgorithms::ForEachIndexedTriStrip walks it (NiMeshAlgorithms.inl:533-575): triangle t is (s[t], s[t+1], s[t+2]),
    /// the first two swapped on odd t to keep the winding. A triangle with a repeated vertex has no area and D3D draws nothing
    /// for it, so it is left out.
    /// </summary>
    public static int[] SubmeshIndices(double[] index, (int Start, int Count)[] indexRegions, (int Start, int Count)[] vertexRegions, bool strips = false)
    {
        if (indexRegions == null || vertexRegions == null || indexRegions.Length != vertexRegions.Length)
        {
            if (!strips) return index.Select(x => (int)x).ToArray();
            indexRegions ??= new[] { (0, index.Length) };
            vertexRegions = new (int, int)[indexRegions.Length];
        }
        if (!strips)
        {
            var o = new int[indexRegions.Sum(r => r.Count)];
            int at = 0;
            for (int sm = 0; sm < indexRegions.Length; sm++)
                for (int q = indexRegions[sm].Start; q < indexRegions[sm].Start + indexRegions[sm].Count; q++)
                    o[at++] = (int)index[q] + vertexRegions[sm].Start;
            return o;
        }
        var t = new List<int>(indexRegions.Sum(r => Math.Max(0, r.Count - 2)) * 3);
        for (int sm = 0; sm < indexRegions.Length; sm++)
        {
            int s0 = indexRegions[sm].Start, vs = vertexRegions[sm].Start;
            for (int q = 0; q + 2 < indexRegions[sm].Count; q++)
            {
                int odd = q & 1;
                int a = (int)index[s0 + q + odd] + vs, b = (int)index[s0 + q + 1 - odd] + vs, c = (int)index[s0 + q + 2] + vs;
                if (a == b || b == c || a == c) continue;
                t.Add(a); t.Add(b); t.Add(c);
            }
        }
        return t.ToArray();
    }

    internal static Dictionary<string, string> TexturesOf(NifFile nif, int mi)
    {
        var B = nif.Blocks;
        var o = new Dictionary<string, string>();
        foreach (var p in B[mi].Ints("Properties"))
        {
            if (p < 0 || B[(int)p].Type != "NiTexturingProperty") continue;
            var b = B[(int)p];
            foreach (var (key, slot) in new[] { ("base", "Base Texture"), ("gloss", "Gloss Texture"), ("normal", "Normal Texture"),
                                                ("glow", "Glow Texture"), ("dark", "Dark Texture"), ("detail", "Detail Texture"),
                                                ("decal0", "Decal 0 Texture") })
            {
                if (b.IntOr("Has " + slot, 0) == 0 || !b.Has(slot)) continue;
                long src = b.Struct(slot).Int("Source");
                if (src >= 0) o[key] = nif.StrField(B[(int)src], "File Name");
            }
            if (b.TryGetValue("Shader Textures", out var stv) && stv is object[] sts)
                foreach (NifStruct st in sts)
                {
                    if (st.IntOr("Has Map", 0) == 0) continue;
                    long src = st.Struct("Map").Int("Source");
                    if (src >= 0) o["shader" + st.Int("Map ID")] = nif.StrField(B[(int)src], "File Name");
                }
        }
        return o;
    }

    /// <summary>The maps of the mesh's NiTexturingProperty, keyed as TexturesOf: file, uv set, clamp mode, filter mode, static transform.</summary>
    internal static Dictionary<string, TexMap> MapsOf(NifFile nif, int mi)
    {
        var B = nif.Blocks;
        var o = new Dictionary<string, TexMap>();
        TexMap Map(NifStruct d)
        {
            long src = d.Int("Source"), flags = d.IntOr("Flags", 0x3100);
            var m = new TexMap { File = src >= 0 ? nif.StrField(B[(int)src], "File Name") : null, UvSet = (int)(flags & 0xFF), Clamp = (int)((flags >> 12) & 3), Filter = (int)((flags >> 8) & 0xF) };
            if (d.IntOr("Has Texture Transform", 0) != 0)
            {
                var tr = d.Struct("Translation"); var sc = d.Struct("Scale"); var ce = d.Struct("Center");
                m.Transform = new TexTransform
                {
                    TU = tr.Float("u"), TV = tr.Float("v"), SU = sc.Float("u"), SV = sc.Float("v"), Rotate = d.Float("Rotation"),
                    Method = (int)d.IntOr("Transform Method", TexTransform.Maya), CU = ce.Float("u"), CV = ce.Float("v"),
                };
            }
            return m;
        }
        foreach (var p in B[mi].Ints("Properties"))
        {
            if (p < 0 || B[(int)p].Type != "NiTexturingProperty") continue;
            var b = B[(int)p];
            for (int k = 0; k < MapSlots.Length; k++)
            {
                var (key, field) = MapSlots[k];
                if (key == null || b.IntOr("Has " + field, 0) == 0 || !b.Has(field)) continue;
                o[key] = Map(b.Struct(field));
            }
            if (b.TryGetValue("Shader Textures", out var stv) && stv is object[] sts)
                for (int k = 0; k < sts.Length; k++)
                {
                    var st = (NifStruct)sts[k];
                    if (st.IntOr("Has Map", 0) == 0) continue;
                    var m = Map(st.Struct("Map")); m.ShaderIndex = k;
                    o["shader" + st.Int("Map ID")] = m;
                }
        }
        return o;
    }

    /// <summary>The fixed maps in NiTexturingProperty::MapEnum order (NiTexturingProperty.h:332): key and nif.xml field.</summary>
    static readonly (string key, string field)[] MapSlots =
    {
        ("base", "Base Texture"), ("dark", "Dark Texture"), ("detail", "Detail Texture"), ("gloss", "Gloss Texture"),
        ("glow", "Glow Texture"), ("bump", "Bump Map Texture"), ("normal", "Normal Texture"), ("parallax", "Parallax Texture"),
        ("decal0", "Decal 0 Texture"),
    };

    /// <summary>NiNode and the node subclasses that only change how children are drawn (sorting, billboarding, switching).</summary>
    internal static bool IsNode(string type) => type is "NiNode" or "NiSortAdjustNode" or "NiBillboardNode" or "NiSwitchNode" or "NiLODNode";

    static readonly string[] SlotNames = ModelMesh.TextureSlotNames;

    /// <summary>
    /// The flipbook (NiFlipController) and uv (NiTextureTransformController) controllers on the mesh's NiTexturingProperty.
    /// Only running (TimeCtl.Runs), looping controllers; time keys of the flipbook are taken as evenly spaced. A running CLAMP uv
    /// controller goes to UvHolds.
    /// </summary>
    static void ReadTextureControllers(NifFile nif, NifStruct mb, ModelMesh mesh, bool started)
    {
        var B = nif.Blocks;
        foreach (var p in mb.Ints("Properties"))
        {
            if (p < 0 || B[(int)p].Type != "NiTexturingProperty") continue;
            for (long c = B[(int)p].IntOr("Controller", -1), guard = 0; c >= 0 && guard < 16; guard++)
            {
                var cb = B[(int)c];
                c = cb.IntOr("Next Controller", -1);
                // ChaosLightEffect::AddLayers: any NiTextureTransformController on the glow map, active or not
                if (cb.Type == "NiTextureTransformController" && cb.IntOr("Shader Map", 0) == 0 && cb.IntOr("Texture Slot", -1) == 4)
                    mesh.GlowMapDriven = true;
                // a manager-controlled flipbook (flag 0x20, as the exporter leaves the controllers a kf sequence drives):
                // NiFlipController::Update (NiFlipController.cpp:143-148) returns immediately when manager-controlled, so it
                // never free-runs on its own clock (do not fall through to FlipSlot/FlipFrames/FlipPeriod)
                if (cb.Type == "NiFlipController" && (cb.IntOr("Flags", 0) & 0x20) != 0)
                {
                    // an empty source stays in its place (null), as the controller's texture array keeps it
                    var sources = cb.Ints("Sources").Select(x => x >= 0 ? nif.StrField(B[(int)x], "File Name") : null).ToArray();
                    if (sources.Length > 0) (mesh.FlipMaps ??= new())[(int)cb.IntOr("Texture Slot", -1)] = sources;
                    continue;
                }
                // any NiTextureTransformController on the property can be targeted by a KF sequence (NiMultiTargetPoseHandler::FillInfo);
                // a manager-controlled one (flag 0x20) returns immediately in NiTextureTransformController::Update (:110) so it never free-runs
                if (cb.Type == "NiTextureTransformController")
                {
                    mesh.HasSeqUv = true;
                    int seqSlot = (int)cb.IntOr("Texture Slot", -1);
                    if (cb.IntOr("Shader Map", 0) == 0 && seqSlot >= 0 && seqSlot < SlotNames.Length) mesh.SeqUvSlots |= 1 << seqSlot;
                    if ((cb.IntOr("Flags", 0) & 0x20) != 0) continue;
                }
                long flags = cb.IntOr("Flags", 0);
                int cycle = (int)((flags >> 1) & 3);
                if (!TimeCtl.Runs(cb, started) || cycle is not (0 or 2)) continue;   // does not run, or REVERSE
                if (cycle == 2 && cb.Type != "NiTextureTransformController") continue;
                int slot = (int)cb.IntOr("Texture Slot", 0);
                string slotName = slot < SlotNames.Length ? SlotNames[slot] : null;
                float start = cb.Float("Start Time"), stop = cb.Float("Stop Time");
                if (slotName == null || stop <= start) continue;
                if (cb.Type == "NiFlipController")
                {
                    var frames = cb.Ints("Sources").Where(x => x >= 0).Select(x => nif.StrField(B[(int)x], "File Name")).ToArray();
                    if (frames.Length < 2) continue;
                    mesh.FlipSlot = slotName;
                    mesh.FlipFrames = frames;
                    mesh.FlipPeriod = stop - start;
                }
                else if (cb.Type == "NiTextureTransformController")
                {
                    long op = cb.IntOr("Operation", -1);
                    // Texture Slot of a Shader Map controller indexes the shader maps, not base/dark/glow/decal
                    if (cb.IntOr("Shader Map", 0) != 0) continue;
                    if (op is < 0 or > 4 || ReadFloatAnim<UvAnim>(nif, cb, started, clamp: cycle == 2) is not { } ua) continue;
                    ua.Slot = slotName;
                    ua.Operation = (int)op;
                    (cycle == 2 ? mesh.UvHolds : mesh.UvAnims).Add(ua);
                }
            }
        }
    }

    /// <summary>Whether the property's controller chain holds an NiAlphaController (HasAlphaControllerProperty, alphaanimation.cpp:412).</summary>
    static bool AnyAlphaController(NifFile nif, NifStruct prop)
    {
        var B = nif.Blocks;
        for (long c = prop.IntOr("Controller", -1), guard = 0; c >= 0 && guard < 16; guard++)
        {
            var cb = B[(int)c];
            if (cb.Type == "NiAlphaController") return true;
            c = cb.IntOr("Next Controller", -1);
        }
        return false;
    }

    /// <summary>
    /// The NiAlphaController on an NiMaterialProperty: only a running (TimeCtl.Runs), looping one with an
    /// NiFloatInterpolator over linear or Bezier keys; anything else leaves the static alpha.
    /// </summary>
    static AlphaAnim ReadAlphaController(NifFile nif, NifStruct prop, bool started)
    {
        var B = nif.Blocks;
        for (long c = prop.IntOr("Controller", -1), guard = 0; c >= 0 && guard < 16; guard++)
        {
            var cb = B[(int)c];
            c = cb.IntOr("Next Controller", -1);
            if (cb.Type == "NiAlphaController" && ReadFloatAnim<AlphaAnim>(nif, cb, started) is { } aa) return aa;
        }
        return null;
    }

    /// <summary>
    /// The alpha an active CLAMP NiAlphaController on an NiMaterialProperty holds, or null for none. Not APP_INIT (flags
    /// bit 0) and not manager-controlled (0x20), so it runs on the app time, which is past its stop when a field is entered: NiTimeController::ComputeScaledTime
    /// clamps the time to Stop and NiAlphaController::Update sets the material's alpha to the keys' value there, the last key's
    /// (the footprints, bg/common/eff_light_footprint.nif: nif alpha 0, held at the last key). Same rule as
    /// <see cref="ModelMesh.UvHolds"/>.
    /// </summary>
    static (float Held, float Start)? ReadAlphaHold(NifFile nif, NifStruct prop, bool started)
    {
        var B = nif.Blocks;
        for (long c = prop.IntOr("Controller", -1), guard = 0; c >= 0 && guard < 16; guard++)
        {
            var cb = B[(int)c];
            c = cb.IntOr("Next Controller", -1);
            // nor a manager-controlled one (flag 0x20): NiAlphaController::Update (NiAlphaController.cpp:42-47) returns at
            // once for it, so the material keeps its stored alpha
            long f = cb.IntOr("Flags", 0);
            if (cb.Type != "NiAlphaController" || (f & 1) != 0 || (f & 0x20) != 0) continue;
            if (ReadFloatAnim<AlphaAnim>(nif, cb, started, clamp: true) is { } aa) return (aa.KeyAt(aa.Stop), aa.ClampedAt(0f));
        }
        return null;
    }

    /// <summary>
    /// A running (TimeCtl.Runs), looping float controller with an NiFloatInterpolator over linear or Bezier
    /// keys, or null.
    /// </summary>
    static T ReadFloatAnim<T>(NifFile nif, NifStruct cb, bool started, bool clamp = false) where T : FloatAnim, new()
    {
        var B = nif.Blocks;
        long flags = cb.IntOr("Flags", 0);
        if (!TimeCtl.Runs(cb, started) || ((flags >> 1) & 3) != (clamp ? 2 : 0)) return null;   // does not run, or not a loop (a clamp when asked)
        float start = cb.Float("Start Time"), stop = cb.Float("Stop Time");
        long ip = cb.IntOr("Interpolator", -1);
        if (stop <= start || ip < 0 || B[(int)ip].Type != "NiFloatInterpolator") return null;
        long di = B[(int)ip].IntOr("Data", -1);
        if (di < 0) return null;
        var data = B[(int)di].Struct("Data");
        var keys = data.Structs("Keys");
        int type = (int)data.IntOr("Interpolation", 0);
        if (keys.Length == 0 || type is not (1 or 2)) return null;
        return new T
        {
            Start = start, Stop = stop, Frequency = cb.Float("Frequency"), Phase = cb.Float("Phase"), KeyType = type,
            Times = keys.Select(k => k.Float("Time")).ToArray(),
            Values = keys.Select(k => k.Float("Value")).ToArray(),
            InTans = type == 2 ? keys.Select(k => k.Float("Forward")).ToArray() : null,
            OutTans = type == 2 ? keys.Select(k => k.Float("Backward")).ToArray() : null,
        };
    }

    /// <summary>
    /// An NiMorphMeshModifier with relative targets (FLAG_RELATIVETARGETS) on POSITION alone, as every morph in the field
    /// data, and the NiMorphWeightsController on the mesh. The modifier rewrites POSITION as target 0 (MORPH_POSITION)
    /// plus each weighted target (NiMorphingKernel.cpp:30-40, weights under 0.001 skipped) on its first update, so the
    /// stored POSITION is not what is drawn: Positions becomes target 0. A controller that does not run (TimeCtl.Runs:
    /// inactive in a nif that is not started, or MANAGERCONTROLLED; a cycle other than LOOP or CLAMP) leaves the stored MORPHWEIGHTS, as does a target whose
    /// NiFloatInterpolator does not update (no data and the invalid value -FLT_MAX; NiMorphWeightsController::Update
    /// keeps the weight when Update fails); a target with no data and a valid value takes that value. Morph is set when
    /// a target has linear or Bezier keys; otherwise the fixed weights are baked into Positions.
    /// More than 4 targets or 32 keys a target (none in the field data; some effect meshes, EffectMorphSweepTests) do not
    /// fit the field shader: Positions get the fixed weights baked, and AnyMorph keeps the morph with target 0 in Base.
    /// STILL-OPEN: absolute targets, morphed normals (FLAG_UPDATENORMALS), skinned morphs, TCB or other key types: none
    /// in the field or effect data (EffectMorphSweepTests); they keep the stored POSITION.
    /// </summary>
    static void ReadMorph(NifFile nif, NifStruct mb, Dictionary<string, (double[] v, int n)> s, bool skinned, ModelMesh mesh, bool started)
    {
        var B = nif.Blocks;
        NifStruct mod = null;
        foreach (var m in mb.Ints("Modifiers"))
            if (m >= 0 && B[(int)m].Type == "NiMorphMeshModifier") { mod = B[(int)m]; break; }
        if (mod == null || skinned) return;
        long flags = mod.IntOr("Flags", 0);
        int nt = (int)mod.IntOr("Num Targets", 0);
        var el = mod.Structs("Elements");
        if ((flags & 1) == 0 || (flags & 2) != 0 || nt < 2 || el.Length != 1) return;
        var sem = el[0].Struct("Semantic");
        if (nif.StrField(sem, "Name") != "POSITION" || sem.Int("Index") != 0) return;
        int nv = mesh.Positions.Length / 3;
        var targets = new double[nt][];
        for (int t = 0; t < nt; t++)
        {
            if (!s.TryGetValue(t == 0 ? "MORPH_POSITION" : "MORPH_POSITION" + t, out var ts) || ts.n != 3 || ts.v.Length != nv * 3) return;
            targets[t] = ts.v;
        }
        if (!s.TryGetValue("MORPHWEIGHTS", out var ws) || ws.v.Length < nt) return;
        var anim = new MorphAnim { Deltas = new float[nt - 1][], Static = new float[nt - 1], Weights = new FloatAnim[nt - 1] };
        for (int t = 1; t < nt; t++) anim.Static[t - 1] = (float)ws.v[t];
        for (long c = mb.IntOr("Controller", -1), guard = 0; c >= 0 && guard < 16; guard++)
        {
            var cb = B[(int)c];
            c = cb.IntOr("Next Controller", -1);
            if (cb.Type != "NiMorphWeightsController") continue;
            long cf = cb.IntOr("Flags", 0);
            int cycle = (int)((cf >> 1) & 3);
            float start = cb.Float("Start Time"), stop = cb.Float("Stop Time");
            // running (TimeCtl.Runs), LOOP or CLAMP
            if (!TimeCtl.Runs(cb, started) || cycle is not (0 or 2) || stop < start) break;
            (anim.Start, anim.Stop, anim.Frequency, anim.Phase, anim.Clamp) = (start, stop, cb.Float("Frequency"), cb.Float("Phase"), cycle == 2);
            var ips = cb.Ints("Interpolators");
            for (int t = 1; t < nt && t < ips.Length; t++)
            {
                if (ips[t] < 0 || B[(int)ips[t]].Type != "NiFloatInterpolator") continue;
                var ib = B[(int)ips[t]];
                if (FloatKeys(nif, ib) is { } k) anim.Weights[t - 1] = k;
                else if (ib.IntOr("Data", -1) < 0 && ib.Float("Value") != -float.MaxValue) anim.Static[t - 1] = ib.Float("Value");
            }
            break;
        }
        bool keyed = anim.Weights.Any(w => w != null);
        bool gpu = keyed && nt <= 4 && anim.Weights.All(w => w == null || w.Times.Length <= 32);
        var pos = new float[nv * 3];
        for (int q = 0; q < pos.Length; q++)
        {
            double v = targets[0][q];
            if (!gpu)
                for (int t = 1; t < nt; t++)
                    if (Math.Abs(anim.Static[t - 1]) >= 0.001f) v += anim.Static[t - 1] * targets[t][q];
            pos[q] = (float)v;
        }
        mesh.Positions = pos;
        // CEquipment::FUN_1411e5c10 (equipment.cpp:2829-2834) rewrites the weights of a cap's "Editable Mesh" (CapMorph), and
        // CNifModel::vfunc_10 (nifmodel.cpp:202-204) those of a hair's "HR:0", "HR0:0" and "HR1:1" (HairMorph)
        bool cap = !keyed && mesh.FileName == CapPlacementMath.MorphMeshName;
        bool hair = !keyed && HairMorphMath.PartOf(mesh.FileName) >= 0;
        if (!keyed && !cap && !hair) return;
        for (int t = 1; t < nt; t++) anim.Deltas[t - 1] = targets[t].Select(x => (float)x).ToArray();
        if (cap || hair)
        {
            anim.Base = targets[0].Select(x => (float)x).ToArray();
            if (cap) mesh.CapMorph = anim; else mesh.HairMorph = anim;
            return;
        }
        if (!gpu) anim.Base = targets[0].Select(x => (float)x).ToArray();
        else mesh.Morph = anim;
        mesh.AnyMorph = anim;
    }

    /// <summary>An NiFloatInterpolator's linear (1) or Bezier (2) keys as in ReadFloatAnim, or null.</summary>
    static FloatAnim FloatKeys(NifFile nif, NifStruct ip)
    {
        long di = ip.IntOr("Data", -1);
        if (di < 0) return null;
        var data = nif.Blocks[(int)di].Struct("Data");
        var keys = data.Structs("Keys");
        int type = (int)data.IntOr("Interpolation", 0);
        if (keys.Length == 0 || type is not (1 or 2)) return null;
        return new FloatAnim
        {
            KeyType = type,
            Times = keys.Select(k => k.Float("Time")).ToArray(),
            Values = keys.Select(k => k.Float("Value")).ToArray(),
            InTans = type == 2 ? keys.Select(k => k.Float("Forward")).ToArray() : null,
            OutTans = type == 2 ? keys.Select(k => k.Float("Backward")).ToArray() : null,
        };
    }

    /// <summary>The active material name of a render object block (its "Material Data"), or null when it names none. An
    /// active index past the names (0xFFFFFFFF is NO_MATERIAL) is no material: GetActiveMaterial returns null
    /// (NiRenderObject.inl:90-95) and the renderer draws the block with its default material
    /// (NiDX9Renderer::GetShaderAndVertexDecl_NoErrorShader, NiDX9Renderer.cpp:5004-5006).</summary>
    internal static string MaterialName(NifFile nif, NifStruct b)
    {
        if (!(b.TryGetValue("Material Data", out var mdv) && mdv is NifStruct md && md.IntOr("Num Materials", 0) > 0)) return null;
        long active = md.IntOr("Active Material", -1);
        var names = md.TryGetValue("Material Name", out var nv) ? nv : null;
        object pick = names switch
        {
            long[] l when active >= 0 && active < l.Length => l[active],
            object[] o when active >= 0 && active < o.Length => o[active],
            _ => null,
        };
        return pick switch
        {
            long l => nif.Str(l),
            NifStruct st when st.TryGetValue("Index", out var ix) && ix is long li => nif.Str(li),
            _ => null,
        };
    }

    /// <summary>The material names MS2MaterialLibrary::CreateMaterial builds as an MS2StandardMaterial
    /// (ms2materiallibrary.cpp:486-500). A render object gets its material by the name it stores
    /// (NiRenderObject::LoadBinary, NiRenderObject.cpp:385-418, through ApplyMaterial and NiMaterialLibrary::CreateMaterial,
    /// :77-86).</summary>
    public static readonly string[] StandardMaterialNames =
    {
        "MS2StandardMaterial", "MS2CharacterMaterial", "MS2CharacterSkinMaterial", "MS2CharacterHairMaterial",
        "MS2AlphaBoostMaterial", "MS2ChaosMaterial", "MS2ChaosSkinMaterial", "MS2ChaosHairMaterial",
    };

    /// <summary>The name is one the client builds as an MS2StandardMaterial (<see cref="StandardMaterialNames"/>).</summary>
    public static bool IsStandardMaterial(string name) => name != null && Array.IndexOf(StandardMaterialNames, name) >= 0;

    /// <summary>The material type MS2StandardMaterial::Init (@0x142754010, ms2standardmaterial.cpp:1816-1851) gives a name it
    /// builds: 0 for MS2StandardMaterial and MS2AlphaBoostMaterial, 1-3 for the character and chaos materials (GetMaterialType
    /// @0x14274ee10, :465-476); the character light (m_bCharacterLighting, :1850) is types 1-3. -1: a name not built as an
    /// MS2StandardMaterial (<see cref="StandardMaterialNames"/>).</summary>
    public static int StandardMaterialType(string name) => name switch
    {
        "MS2StandardMaterial" or "MS2AlphaBoostMaterial" => 0,
        "MS2CharacterMaterial" or "MS2ChaosMaterial" => 1,
        "MS2CharacterSkinMaterial" or "MS2ChaosSkinMaterial" => 2,
        "MS2CharacterHairMaterial" or "MS2ChaosHairMaterial" => 3,
        _ => -1,
    };

    /// <summary>A material of type 0 (<see cref="StandardMaterialType"/>): HandleMS2Light (ms2standardmaterial.cpp:858-1048)
    /// lights it with the "MS2Light" node and the lights' own directions, as the field's meshes, not with the character
    /// light, whatever model the mesh hangs under.</summary>
    public static bool IsStandardLightMaterial(string name) => StandardMaterialType(name) == 0;

    /// <summary>The character light: types 1-3 (<see cref="LightForm"/>).</summary>
    public const int CharacterLightForm = 0;
    /// <summary>The "MS2Light" node of type 0 (<see cref="LightForm"/>).</summary>
    public const int MS2LightForm = 1;
    /// <summary>NiStandardMaterial's own light fragment (<see cref="LightForm"/>).</summary>
    public const int NiStandardLightForm = 2;

    /// <summary>How a character-path mesh is lit by the material it draws with (<see cref="ModelMesh.ActiveMaterial"/>):
    /// types 1-3 by the character light, type 0 and MS2GlassMaterial by MS2Light (<see cref="IsStandardLightMaterial"/>;
    /// MS2GlassMaterial::MS2GlassMaterial @0x1427742c0, ms2glassmaterial.cpp:21-24 passes kTypeName "MS2StandardMaterial"
    /// into MS2StandardMaterial::MS2StandardMaterial @0x14274d6c0, ms2standardmaterial.cpp:40-46 -> Init, which sets
    /// m_eMaterialType = 0 and m_bCharacterLighting = false), and a mesh that names no material by the renderer's default
    /// material, an NiStandardMaterial (NiRenderer::NiRenderer, NiRenderer.cpp:49-54: m_spInitialDefaultMaterial;
    /// NiRenderObject::LoadBinary, NiRenderObject.cpp:389-412, applies only the names the file stores). STILL-OPEN: a name
    /// no library builds (not one of <see cref="StandardMaterialNames"/> or MS2GlassMaterial) keeps the character light here.</summary>
    public static int LightForm(string material) =>
        material == null ? NiStandardLightForm
        : IsStandardLightMaterial(material) || material == "MS2GlassMaterial" ? MS2LightForm
        : CharacterLightForm;

    /// <summary>The z-buffer and stencil state of the render object (a mesh or a particle system) at block
    /// <paramref name="block"/>: the nearest NiZBufferProperty and NiStencilProperty up the scene graph
    /// (NiNode::UpdateProperties pushes each node's properties over its parent's; <see cref="ModelMesh.ZFlags"/>,
    /// <see cref="ModelMesh.DrawMode"/>), and whether an NiSortAdjustNode above it turns sorting off
    /// (<see cref="ModelMesh.NoSort"/>). <paramref name="parent"/> maps a block to the node whose Children hold it.
    /// A master particle of an NiPSMeshParticleSystem is held by no node (ModelData.MasterParticleBlocks): its clones are drawn
    /// with the system's property state, each clone's UpdatePropertiesDownward taking the system's m_spPropertyState
    /// (NiPSMeshParticleSystem::InitializeParticle, NiPSMeshParticleSystem.cpp:270; UpdatePropertiesDownward, :441-446), so
    /// the walk goes on from the master's root to the system and up the system's parents. The clones are also added to the
    /// visible set inside the system's OnVisible (NiPSMeshParticleSystem.cpp:459-463), so an NiSortAdjustNode above the
    /// system marks them unsorted as well (NiSortAdjustNode::OnVisible, NiSortAdjustNode.cpp:36-56). The landing dust's cylinders
    /// (eff_jump_default.nif Cylinder01, a master with no z-buffer property of its own) take the 13 (test, no write) of the
    /// node above the system: the client draws them with ZWRITEENABLE FALSE. The walk stopped at the master's root and
    /// kept the default 15, so the dust wrote depth and the glass floor drawn after it was cut away. The same property state
    /// gives a master's clones the nearest NiAlphaProperty and NiVertexColorProperty on that walk when the master has none of
    /// its own (<see cref="ModelMesh.AlphaFlags"/>, <see cref="ModelMesh.VertexColorFlags"/>; e.g. tomb_hourglass_a01's idle
    /// effect master, blended by the system's 4333); for a mesh that is no master these stay its own.</summary>
    public static void ReadDrawState(NifFile nif, IReadOnlyDictionary<int, int> parent, int block, ModelMesh mesh)
    {
        var B = nif.Blocks;
        bool zSet = false, stSet = false, viaSystem = false;
        int al = -1, vc = -1;
        for (int n = block, guard = 0; n >= 0 && guard < 256; guard++)
        {
            int z = -1, st = -1;
            if (B[n].Type == "NiSortAdjustNode") mesh.NoSort = B[n].IntOr("Sorting Mode", 0) == 1;   // SORTING_OFF
            if (B[n].TryGetValue("Properties", out var pv) && pv is long[] props)
            {
                foreach (var p in props)
                {
                    if (p < 0) continue;
                    var type = B[(int)p].Type;
                    if (type == "NiZBufferProperty") z = (int)p;
                    else if (type == "NiStencilProperty") st = (int)p;
                    else if (type == "NiAlphaProperty" && al < 0) al = (int)p;
                    else if (type == "NiVertexColorProperty" && vc < 0) vc = (int)p;
                }
                if (z >= 0 && !zSet) { mesh.ZFlags = (int)B[z].Int("Flags"); zSet = true; }
                if (st >= 0 && !stSet) { mesh.DrawMode = ((int)B[st].Int("Flags") >> 10) & 3; stSet = true; }
            }
            if (parent.TryGetValue(n, out int up)) n = up;
            else { n = MasterSystem(nif, n); viaSystem |= n >= 0; }
        }
        // a master's clones take the alpha and vertex colour state from the same property state as the z-buffer; a mesh
        // that is no master keeps only its own (its ancestors' are not read here)
        if (viaSystem && mesh.AlphaFlags < 0 && al >= 0)
        {
            mesh.AlphaTest = true;
            mesh.AlphaFlags = (int)B[al].Int("Flags");
            mesh.AlphaThreshold = (int)B[al].IntOr("Threshold", 0);
        }
        if (viaSystem && mesh.VertexColorFlags < 0 && vc >= 0) mesh.VertexColorFlags = (int)B[vc].Int("Flags");
    }

    /// <summary>The NiPSMeshParticleSystem whose "Master Particles" holds block <paramref name="master"/>, or -1 (also for
    /// the scene root, which no system holds).</summary>
    static int MasterSystem(NifFile nif, int master)
    {
        if (nif.Roots.Contains(master)) return -1;
        var B = nif.Blocks;
        for (int i = 0; i < B.Count; i++)
            if (B[i].Type == "NiPSMeshParticleSystem" && B[i].Has("Master Particles"))
                foreach (var m in B[i].Ints("Master Particles"))
                    if (m == master) return i;
        return -1;
    }

    /// <summary>The client gives the render object (a mesh or a particle system) at block <paramref name="block"/>
    /// MS2AlphaBoostMaterial when it loads, whatever material it names: its own NiMaterialProperty has an alpha above 1, or
    /// that property's first controller is an NiAlphaController whose key-based interpolator has a float key above 1.
    /// The controller's flags, times and key type don't matter (PrepareLoadedNif's render setup walk, @0x141567b60,
    /// unit_141567000.cpp:349-362, calls @0x141569280, :853-865, which calls ApplyAndSetActiveMaterial; HasAlphaKeyAboveOne,
    /// @0x141569170, :828-849).</summary>
    public static bool AlphaBoost(NifFile nif, int block)
    {
        var B = nif.Blocks;
        foreach (var p in B[block].Ints("Properties"))
        {
            if (p < 0 || B[(int)p].Type != "NiMaterialProperty") continue;
            var prop = B[(int)p];
            if (prop.Float("Alpha") > 1f) return true;
            long c = prop.IntOr("Controller", -1);
            if (c < 0 || B[(int)c].Type != "NiAlphaController") return false;
            long ip = B[(int)c].IntOr("Interpolator", -1);
            if (ip < 0 || B[(int)ip].Type != "NiFloatInterpolator") return false;
            long di = B[(int)ip].IntOr("Data", -1);
            if (di < 0) return false;
            foreach (var k in B[(int)di].Struct("Data").Structs("Keys"))
                if (k.Float("Value") > 1f) return true;
            return false;
        }
        return false;
    }

    /// <summary>The active material name and the float / colour extra data that carry its shader attributes.</summary>
    static void ReadMaterial(NifFile nif, NifStruct b, ModelMesh mesh)
    {
        mesh.Material = MaterialName(nif, b);
        foreach (var e in b.Ints("Extra Data List"))
        {
            if (e < 0) continue;
            var x = nif.Blocks[(int)e];
            var name = nif.Name((int)e);
            if (name == null) continue;
            if (x.Type == "NiFloatExtraData") mesh.ExtraFloats[name] = x.Float("Float Data");
            else if (x.Type == "NiIntegerExtraData") mesh.ExtraInts[name] = (int)x.Int("Integer Data");
            else if (x.Type == "NiColorExtraData")
            {
                var c = x.Struct("Data");
                mesh.ExtraColors[name] = new[] { c.Float("r"), c.Float("g"), c.Float("b"), c.Float("a") };
            }
        }
        ReadGlowWeight(nif, mesh);
    }

    /// <summary>The "GlowModifier" the loading service set on the block from the nif's glow weight file (GlowWeights,
    /// NifFile.GlowModifiers), over the file's own (FUN_141047ac0 overwrites an extra data it finds).</summary>
    public static void ReadGlowWeight(NifFile nif, ModelMesh mesh)
    {
        if (nif.GlowModifiers != null && nif.GlowModifiers.TryGetValue(mesh.Block, out var w)) mesh.ExtraFloats[GlowWeights.Key] = w;
    }

    /// <summary>
    /// The block's UserPropBuffer string (NiStringExtraData named "UserPropBuffer", DAT_143ae51b8, named
    /// in worldfadeoutrenderstep.cpp:274) contains "NoShadow", case ignored. SetShadowCaster and
    /// FUN_141567540 (unit_141567000.cpp:186-262) walk the model breadth first and skip such a node without entering it, so
    /// no render object under it gets the caster mark (the flag 0x20 or the caster extra data). Casting is opt-in: the
    /// shadow visitor only draws marked objects (MS2_IS_SHADOW_CASTER, ms2shadowclickgenerator.cpp:103-108), and a loaded
    /// NIF has none, so the subtree casts nothing. The walk also skips nodes with NiAVObject flag 0x400 (IS_PARTICLE_SYSTEM,
    /// NiAVObject.h:267, set by the NiPSParticleSystem constructors); ModelData loads only NiMesh, so none of those is drawn.
    /// </summary>
    public static bool TaggedNoShadow(NifFile nif, int block) =>
        UserProp(nif, block) is { } v && v.Contains("NoShadow", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The block's UserPropBuffer string (NiStringExtraData "UserPropBuffer", DAT_143ae51b8) contains "shimmer", case ignored.
    /// PrepareLoadedNif runs FUN_1415681c0 (unit_141567000.cpp:426-445) on every loaded NIF: its walk stops at such a node
    /// and SetShimmerFlag (:448-467) marks every render object under it (MS2 flag bit 1, or the "_SFN" extra data), which
    /// IsShimmer (:640-647) reads. The main render list skips a marked object (MS2RenderListProcessor::PreRenderProcessList,
    /// ms2renderlistprocessor.cpp:198 and :693), so it draws only in the shimmer click (MS2ShimmerSortProcessor).
    /// </summary>
    public static bool TaggedShimmer(NifFile nif, int block) =>
        UserProp(nif, block) is { } v && v.Contains("shimmer", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The block's UserPropBuffer string (NiStringExtraData "UserPropBuffer", DAT_143ae51b8, worldfadeoutrenderstep.cpp:274)
    /// contains "noOutline" (DAT_143ae50e8, :248), case ignored. SetHighlight (@0x141b71d10, util.cpp:1383-1385),
    /// FUN_141b71f20 (@0x141b71f20, :1407-1409, called by SetEntityHighlight) and CollectOutlineTargets (@0x1414d39a0,
    /// ms2outlinepreprocessor.cpp:237-240) skip such a node without entering its children, so nothing in its subtree is
    /// outlined (e.g. the Sparkling Disco Ball's aura_01 and aura_02 nodes, GitHub issue #174).
    /// </summary>
    public static bool TaggedNoOutline(NifFile nif, int block) =>
        UserProp(nif, block) is { } v && v.Contains("noOutline", StringComparison.OrdinalIgnoreCase);

    /// <summary>The block's "Eff_LOD=n" tag (CNifEffect::FUN_14154cf20, nifeffectparam.cpp:1243-1246; <see cref="World.EffectLod.Parse"/>),
    /// 0 for none.</summary>
    public static int EffLod(NifFile nif, int block) => World.EffectLod.Parse(UserProp(nif, block));

    /// <summary>
    /// Per mesh of <paramref name="md"/> (read from <paramref name="nif"/>): the highest "Eff_LOD=n" tag on the mesh or any node
    /// above it, 0 for none. CNifEffect::FUN_14154cf20 (nifeffectparam.cpp:1231-1257) culls every object tagged above the effect
    /// step and a culled node hides its subtree, so a mesh is out at a step below this value (<see cref="World.EffectLod.Culls"/>).
    /// For a nif read as a plain model (EffectNif.Build), where the walk is not otherwise made.
    /// </summary>
    public static int[] MeshEffLod(NifFile nif, ModelData md)
    {
        var B = nif.Blocks;
        var parent = new Dictionary<int, int>();
        for (int i = 0; i < B.Count; i++)
            if (B[i].TryGetValue("Children", out var c) && c is long[] kids)
                foreach (var k in kids) if (k >= 0) parent[(int)k] = i;
        var lod = new int[md.Meshes.Count];
        for (int m = 0; m < lod.Length; m++)
            for (int at = md.Meshes[m].Block; ; )
            {
                lod[m] = Math.Max(lod[m], EffLod(nif, at));
                if (!parent.TryGetValue(at, out at)) break;
            }
        return lod;
    }

    /// <summary>The block's UserPropBuffer string, or null. NiObjectNET::GetExtraData returns the first entry of the name.</summary>
    static string UserProp(NifFile nif, int block)
    {
        foreach (var e in nif.Blocks[block].Ints("Extra Data List"))
        {
            if (e < 0) continue;
            var x = nif.Blocks[(int)e];
            if (x.Type != "NiStringExtraData" || nif.Name((int)e) != "UserPropBuffer") continue;
            return nif.StrField(x, "String Data");
        }
        return null;
    }

    /// <summary>
    /// The client's render setup of a loaded model (FUN_141567b60 @0x141567b60, unit_141567000.cpp:346-390, run first by
    /// PrepareLoadedNif @0x1415672e0 :172-181) walks it and gives a fog-off NiFogProperty to every object that has a
    /// UserPropBuffer containing "nofog" (case ignored), has NiAVObject flag 0x400 (FUN_14098dfc0, alphaanimation.cpp:391-395),
    /// or has its own NiAlphaProperty blending with destination ONE (FUN_1415671f0 @0x1415671f0, :147-156: flags bit 0 and
    /// dest bits 5-8 = 0). FUN_141569620 (:900-915) drops the fog properties of that subtree and attaches the new one at its
    /// root, so the object and everything under it draw with FOG_NONE (NiStandardMaterialDescriptor.cpp:625-650), FOGENABLED 0
    /// (NiStandardMaterial.cpp:1077), no depth fog. A mesh is fog-off when it or a node above it matches. The height fog is
    /// switched by gbHeightFogEnable and the mesh's own blend (NiStandardMaterial.cpp:687-697), not by this.
    /// Flag 0x400 is IS_PARTICLE_SYSTEM (NiAVObject.h:267): NiPSParticleSystem::LoadBinary sets it after reading the stored
    /// flags (NiPSParticleSystem.cpp:1282, exe 0x141e9afd0), so every NiPSParticleSystem and NiPSMeshParticleSystem (its
    /// subclass) is fog-off, whatever its file flags hold (<see cref="ParticleSystemFlag"/>).
    /// </summary>
    public static bool FogOff(NifFile nif, int block)
    {
        var b = nif.Blocks[block];
        if (UserProp(nif, block) is { } v && v.Contains("nofog", StringComparison.OrdinalIgnoreCase)) return true;
        if (ParticleSystemFlag(nif, block)) return true;
        if (!b.TryGetValue("Properties", out var pv) || pv is not long[] props) return false;
        foreach (var p in props)
        {
            if (p < 0 || nif.Blocks[(int)p].Type != "NiAlphaProperty") continue;
            int f = (int)nif.Blocks[(int)p].Int("Flags");
            return (f & 1) != 0 && ((f >> 5) & 15) == 0;
        }
        return false;
    }

    /// <summary>
    /// The loaded object's NiAVObject flag 0x400 (IS_PARTICLE_SYSTEM, NiAVObject.h:267; tested by FUN_14098dfc0,
    /// alphaanimation.cpp:391-395): the flags the file stores, or a particle system's, which its constructors and
    /// NiPSParticleSystem::LoadBinary set (NiPSParticleSystem.cpp:137, 194, 1282).
    /// </summary>
    public static bool ParticleSystemFlag(NifFile nif, int block)
    {
        var b = nif.Blocks[block];
        return b.Type is "NiPSParticleSystem" or "NiPSMeshParticleSystem" || (b.IntOr("Flags", 0) & 0x400) != 0;
    }

    /// <summary>
    /// A mesh's <see cref="ModelMesh.NoShadow"/>, <see cref="ModelMesh.NoFog"/>, <see cref="ModelMesh.Shimmer"/> and
    /// <see cref="ModelMesh.NoOutline"/>: the block or any node above it up to <paramref name="root"/> (<paramref name="parent"/>:
    /// child block to its NiNode) carries the matching tag or fog-off rule. Every one of those client walks acts on the matching
    /// node's whole subtree.
    /// </summary>
    internal static (bool NoShadow, bool NoFog, bool Shimmer, bool NoOutline) SubtreeTags(NifFile nif, IReadOnlyDictionary<int, int> parent, int root, int block)
    {
        bool noShadow = false, noFog = false, shimmer = false, noOutline = false;
        for (int at = block; ; )
        {
            if (!noShadow && TaggedNoShadow(nif, at)) noShadow = true;
            if (!noFog && FogOff(nif, at)) noFog = true;
            if (!shimmer && TaggedShimmer(nif, at)) shimmer = true;
            if (!noOutline && TaggedNoOutline(nif, at)) noOutline = true;
            if (noShadow && noFog && shimmer && noOutline || at == root || !parent.TryGetValue(at, out at)) break;
        }
        return (noShadow, noFog, shimmer, noOutline);
    }

    static bool IsIdentity(Xform x)
    {
        if (Math.Abs(x.T.X) + Math.Abs(x.T.Y) + Math.Abs(x.T.Z) > 1e-3 || Math.Abs(x.S - 1) > 1e-4) return false;
        var id = Xform.Identity.R;
        for (int i = 0; i < 9; i++) if (Math.Abs(x.R[i] - id[i]) > 1e-4) return false;
        return true;
    }

    static void ToRootSpace(ModelMesh m, Xform x)
    {
        var o = x.Apply(new Vec3(0, 0, 0));
        for (int i = 0; i + 2 < m.Positions.Length; i += 3)
        {
            var p = x.Apply(new Vec3(m.Positions[i], m.Positions[i + 1], m.Positions[i + 2]));
            m.Positions[i] = (float)p.X; m.Positions[i + 1] = (float)p.Y; m.Positions[i + 2] = (float)p.Z;
        }
        foreach (var d in new[] { m.Normals, m.Tangents, m.Binormals })
        {
            if (d == null) continue;
            for (int i = 0; i + 2 < d.Length; i += 3)
            {
                var n = x.Apply(new Vec3(d[i], d[i + 1], d[i + 2])) - o;
                double l = Math.Sqrt(n.X * n.X + n.Y * n.Y + n.Z * n.Z);
                if (l == 0) l = 1;
                d[i] = (float)(n.X / l); d[i + 1] = (float)(n.Y / l); d[i + 2] = (float)(n.Z / l);
            }
        }
    }

    /// <summary>xyz vectors normalised to unit length (zero vectors kept), or null.</summary>
    static float[] Unit(double[] v, int nv)
    {
        if (v == null || v.Length < nv * 3) return null;
        var o = new float[nv * 3];
        for (int k = 0; k < nv; k++)
        {
            double x = v[k * 3], y = v[k * 3 + 1], z = v[k * 3 + 2];
            double l = Math.Sqrt(x * x + y * y + z * z);
            if (l == 0) l = 1;
            o[k * 3] = (float)(x / l); o[k * 3 + 1] = (float)(y / l); o[k * 3 + 2] = (float)(z / l);
        }
        return o;
    }

    /// <summary>
    /// The environment map Gamebryo gives a mesh: NiNode::PushLocalEffects adds each node's effect list to the state the
    /// node passes down (scene root first), and NiDynamicEffectState::AddEffect keeps one environment map, the last one
    /// added, so the nearest node with an ENVIRONMENT_MAP (texture type 2) NiTextureEffect decides. The standard material
    /// then uses it only with its switch on (NiStandardMaterialDescriptor::SetEnvMapDescriptor). Only the SPHERE_MAP
    /// coordinate generation (2, TEXEFFECT_SPHERICAL) is read: there NiTextureEffect::UpdateProjection makes the world
    /// projection rows 0.5 * Rot column 2 and -0.5 * Rot column 1 (Rot the effect's world rotation) with translation
    /// (0.5, 0.5, 0), so u = 0.5 * dot(EnvU, R) + 0.5 and v = -0.5 * dot(EnvV, R) + 0.5 for the world reflection vector R.
    /// EnvU and EnvV are those two columns in the mesh's own space (scene root space for a skinned mesh).
    /// </summary>
    static void ReadEnvMap(NifFile nif, Dictionary<int, int> parent, int root, int mi, ModelData md, Dictionary<int, int> boneOf, ModelMesh mesh)
    {
        var B = nif.Blocks;
        int fx = -1;
        for (int n = parent.TryGetValue(mi, out var p0) ? p0 : root; fx < 0; n = parent[n])
        {
            foreach (var e in B[n].Ints("Effects"))
                if (e >= 0 && B[(int)e].Type == "NiTextureEffect" && B[(int)e].IntOr("Texture Type", -1) == 2) fx = (int)e;
            if (n == root || !parent.ContainsKey(n)) break;
        }
        if (fx < 0) return;
        var ef = B[fx];
        if (ef.IntOr("Switch State", 1) == 0 || ef.IntOr("Coordinate Generation Type", -1) != 2) return;
        long src = ef.IntOr("Source Texture", -1);
        if (src < 0) return;
        // the effect's transform in scene root space (bone World excludes the root's own transform, as the meshes do)
        int ep = parent.TryGetValue(fx, out var p1) ? p1 : root;
        var fxWorld = (boneOf.TryGetValue(ep, out var eb) ? md.Bones[eb].World : Xform.Identity).Compose(XformOf(ef));
        var meshWorld = mesh.Skinned ? Xform.Identity
                      : (mesh.ParentBone >= 0 ? md.Bones[mesh.ParentBone].World : Xform.Identity).Compose(mesh.Local);
        var rel = meshWorld.Inverse().Compose(fxWorld) with { T = new Vec3(0, 0, 0) };
        float[] Axis(Vec3 a)
        {
            var v = rel.Apply(a);
            double l = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
            if (l == 0) l = 1;
            return new[] { (float)(v.X / l), (float)(v.Y / l), (float)(v.Z / l) };
        }
        mesh.EnvMap = nif.StrField(B[(int)src], "File Name");
        mesh.EnvU = Axis(new Vec3(0, 0, 1));
        mesh.EnvV = Axis(new Vec3(0, 1, 0));
    }

    /// <summary>
    /// A model nif's bones and meshes. A mesh flagged APP_CULLED in the file is left out, and so is a mesh under a node
    /// flagged so: NiAVObject::Cull (NiAVObject.cpp:419-423) hands an object to the culling process only when it is not
    /// app-culled, and NiNode::OnVisible (NiNode.cpp:642-653) reaches its children only through Cull, so nothing under a
    /// culled node is drawn; the character mesh merger skips the same subtrees (FUN_141049d50 and FUN_14104d450,
    /// charactermeshmerger.cpp:979, :1846: a culled object is passed over and its children are not queued).
    /// <paramref name="keepCulledSubtrees"/> keeps the meshes under a culled node, for a reader that carries the node flags
    /// itself (EffectScene: its visibility controllers can show such a node). An effect nif read through this path instead
    /// (EffectNif.Build, the CombatLayer, reactor, drop, ride and field NPC model loaders) loses them, since KfAnimation
    /// plays no visibility.
    /// The meshes of NiPSMeshParticleSystem master particles (MasterParticleBlocks) are left out too, since they are drawn
    /// only as the particles' clones; <paramref name="keepMasterParticles"/> keeps them, for EffectScene, which marks them
    /// EffectMesh.Master and draws them only as clones.
    /// <paramref name="onlyBlock"/> reads that one NiMesh block and no other, culled or a master or not, for a reader that takes
    /// a mesh's properties without drawing it (EffectScene.WalkedMesh, the swoosh).
    /// <paramref name="started"/>: the nif plays as an effect, which starts its inactive controllers too
    /// (<see cref="TimeCtl.Runs"/>); a map object, an npc and an item keep the file's.
    /// STILL-OPEN: a KF sequence's visibility track (KfAnimation reads none) that shows such a node in a model.
    /// </summary>
    public static ModelData Load(NifFile nif, bool keepCulledSubtrees = false, bool keepMasterParticles = false, int onlyBlock = -1, bool started = false)
    {
        var B = nif.Blocks;
        var md = new ModelData();
        var parent = new Dictionary<int, int>();
        for (int i = 0; i < B.Count; i++)
            if (B[i].TryGetValue("Children", out var c) && c is long[] kids)
                foreach (var k in kids) if (k >= 0) parent[(int)k] = i;

        int root = nif.Roots[0];
        md.RootName = nif.Name(root);
        md.RootLocal = XformOf(B[root]).Collapsed();
        var boneOf = new Dictionary<int, int>();     // block -> bone index

        void Add(int i, int parentBone, Xform parentWorld)
        {
            foreach (var k in B[i].Ints("Children"))
            {
                if (k < 0) continue;
                if (!IsNode(B[(int)k].Type))
                {
                    if (nif.NodeName((int)k) is { Length: > 0 } hung) md.Hung.TryAdd(hung, parentBone);
                    continue;
                }
                var local = XformOf(B[(int)k]).Collapsed();
                var world = parentWorld.Compose(local);
                var bone = new ModelBone { Name = nif.NodeName((int)k) ?? $"blk{k}", FileName = nif.Name((int)k), Parent = parentBone, Rest = local, World = world, Block = (int)k };
                md.Bones.Add(bone);
                boneOf[(int)k] = md.Bones.Count - 1;
                Add((int)k, md.Bones.Count - 1, world);
            }
        }
        Add(root, -1, Xform.Identity);
        SkeletonNames.Assign(md.Bones);
        for (int i = 0; i < B.Count; i++)
            if (B[i].Type == "NiTransformController" && B[i].IntOr("Target", -1) is >= 0 and var at && boneOf.ContainsKey((int)at) && B[i].IntOr("Interpolator", -1) is >= 0 and var ip
                && (B[(int)ip].Type == "NiPathInterpolator" || (B[(int)ip].Type == "NiTransformInterpolator" && B[(int)ip].IntOr("Data", -1) >= 0))
                && nif.NodeName((int)at) is { Length: > 0 } moving)
                md.Controlled.Add(moving);

        using var native = nif.Raw != null ? MeshReader?.Open(nif.Raw) : null;
        var masters = keepMasterParticles || onlyBlock >= 0 ? new HashSet<int>() : MasterParticleBlocks(nif);
        for (int i = onlyBlock >= 0 ? onlyBlock : 0; i < (onlyBlock >= 0 ? Math.Min(onlyBlock + 1, B.Count) : B.Count); i++)
        {
            var b = B[i];
            if (b.Type != "NiMesh") continue;
            if (onlyBlock < 0)
            {
                if ((b.IntOr("Flags", 0) & 1) != 0) continue;           // APP_CULLED helper geometry
                if (masters.Contains(i)) continue;                       // drawn only as mesh particles (MasterParticleBlocks)
                if (!keepCulledSubtrees && UnderCulledNode(B, parent, i)) continue;
            }
            // NiPrimitiveType (NiPrimitiveType.h): 0 triangles, 1 triangle strips, 2 lines, 3 line strips, 4 quads, 5 points.
            // Lines are drawn as a line list (ModelData.Lines); the other three are in no NIF of either data set
            // (NifPrimitiveCensusTests), so one is still refused: the model does not load and the warning names it
            long primitive = b.Int("Primitive Type");
            bool lines = primitive == 2;
            if (primitive != 0 && primitive != 1 && !lines) throw new NotSupportedException($"primitive type {primitive} (only triangle lists, strips and lines)");
            int si = -1;
            bool morphs = false;
            foreach (var m in b.Ints("Modifiers"))
            {
                if (m < 0) continue;
                if (si < 0 && B[(int)m].Type == "NiSkinningMeshModifier") si = (int)m;
                morphs |= B[(int)m].Type == "NiMorphMeshModifier";
            }
            // a morph's targets are read here only
            MeshGeometry geometry = null;
            Xform? skinToRoot = null;
            bool noFace = false, sharedVertices = false;
            HashSet<string> semantics = null;
            if (native != null && !morphs)
            {
                semantics = Semantics(nif, i);
                bool bound = si >= 0 && semantics.Contains("BLENDINDICES");
                int[] joints = null;
                if (bound)
                {
                    joints = Array.ConvertAll(B[si].Ints("Bones"), x => boneOf.TryGetValue((int)x, out int at) ? at : -1);
                    if (SkinToRoot(md, boneOf, B[si]) is var to && !IsIdentity(to)) skinToRoot = to;
                }
                geometry = native.Read(i, bound, joints, skinToRoot, out noFace, out sharedVertices);
            }
            var s = geometry == null ? MeshStreams(nif, i) : null;
            bool Has(string key) => s?.ContainsKey(key) ?? semantics.Contains(key);
            bool skinned = si >= 0 && Has("BLENDINDICES");
            (double[] v, int n) Pick(params string[] keys)
            {
                foreach (var k in keys) if (s.TryGetValue(k, out var x)) return x;
                return (null, 0);
            }
            string positionKey = skinned ? (Has("POSITION_BP") ? "POSITION_BP" : "POSITION") : (Has("POSITION") ? "POSITION" : "POSITION_BP");
            var pos = geometry == null ? Pick(positionKey) : default;
            var nrm = geometry != null ? default : skinned ? Pick("NORMAL_BP", "NORMAL") : Pick("NORMAL", "NORMAL_BP");
            int nv = geometry?.Vertices ?? pos.v.Length / 3;
            var mesh = new ModelMesh
            {
                Name = nif.NodeName(i), FileName = nif.Name(i), Block = i, Skinned = skinned,
                NodeParent = parent.TryGetValue(i, out var np) ? np : -1,
                Textures = TexturesOf(nif, i),
                Maps = MapsOf(nif, i),
                Bound = BoundOf(B[i]),
                PositionReadable = PositionReadable(nif, i),
            };
            (mesh.NoShadow, mesh.NoFog, mesh.Shimmer, mesh.NoOutline) = SubtreeTags(nif, parent, root, i);
            if (geometry != null) mesh.Geometry = geometry;
            else
            {
                mesh.Positions = pos.v.Select(x => (float)x).ToArray();
                mesh.Normals = Unit(nrm.v, nv);
                mesh.Tangents = Unit((skinned ? Pick("TANGENT_BP", "TANGENT") : Pick("TANGENT", "TANGENT_BP")).v, nv);
                mesh.Binormals = Unit((skinned ? Pick("BINORMAL_BP", "BINORMAL") : Pick("BINORMAL", "BINORMAL_BP")).v, nv);
                if (s.TryGetValue("TEXCOORD", out var uv)) mesh.Uvs = uv.v.Select(x => (float)x).ToArray();
                if (s.TryGetValue("TEXCOORD1", out var uv1)) mesh.Uvs1 = uv1.v.Select(x => (float)x).ToArray();
                if (s.TryGetValue("TEXCOORD2", out var uv2)) mesh.Uvs2 = uv2.v.Select(x => (float)x).ToArray();
                if (s.TryGetValue("TEXCOORD3", out var uv3)) mesh.Uvs3 = uv3.v.Select(x => (float)x).ToArray();
                if (s.TryGetValue("COLOR", out var col) && col.n >= 3)
                {
                    // byte colours come as 0..255; float colours as 0..1
                    double k = col.v.Length > 0 && col.v.Max() > 1.0 ? 1.0 / 255 : 1.0;
                    mesh.Colors = new float[nv * 4];
                    for (int c = 0; c < nv; c++)
                        for (int j = 0; j < 4; j++)
                            mesh.Colors[c * 4 + j] = j < col.n ? (float)(col.v[c * col.n + j] * k) : 1f;
                }
            }
            mesh.Flags = (int)b.IntOr("Flags", 0);
            ReadMaterial(nif, b, mesh);
            mesh.AlphaBoost = AlphaBoost(nif, i);
            ReadTextureControllers(nif, b, mesh, started);
            if (geometry == null) ReadMorph(nif, b, s, skinned, mesh, started);
            // the submeshes (skin partitions): each draws its own INDEX region over its own vertex region
            int submeshes = (int)b.IntOr("Num Submeshes", 1);
            var vertexRegions = SubmeshRegions(nif, i, positionKey, submeshes, nv);
            if (vertexRegions != null && OtherVertexRegions(nif, i, vertexRegions, nv) is { } other)
                md.Warnings.Add($"{mesh.Name}: stream {other} has other submesh regions than {positionKey}");
            if (geometry == null) mesh.Indices = SubmeshIndices(s["INDEX"].v, SubmeshRegions(nif, i, "INDEX", submeshes, s["INDEX"].v.Length), vertexRegions, primitive == 1);
            foreach (var p in b.Ints("Properties"))
            {
                if (p < 0) continue;
                var prop = B[(int)p];
                if (prop.Type == "NiAlphaProperty")
                {
                    mesh.AlphaTest = true;
                    mesh.AlphaFlags = (int)prop.Int("Flags");
                    mesh.AlphaThreshold = (int)prop.IntOr("Threshold", 0);
                }
                if (prop.Type == "NiVertexColorProperty") mesh.VertexColorFlags = (int)prop.Int("Flags");
                if (prop.Type == "NiMaterialProperty")
                {
                    float[] Rgb(string k) { var c = prop.Struct(k); return new[] { c.Float("r"), c.Float("g"), c.Float("b") }; }
                    mesh.Ambient = Rgb("Ambient Color");
                    mesh.Diffuse = Rgb("Diffuse Color");
                    mesh.Emissive = Rgb("Emissive Color");
                    mesh.Specular = Rgb("Specular Color");
                    mesh.Glossiness = prop.Float("Glossiness");
                    mesh.MaterialAlpha = mesh.NifAlpha = prop.Float("Alpha");
                    mesh.AlphaAnim = ReadAlphaController(nif, prop, started);
                    if (mesh.AlphaAnim == null && ReadAlphaHold(nif, prop, started) is { } held) (mesh.MaterialAlpha, mesh.AlphaHoldStart, mesh.AlphaHeld) = (held.Held, held.Start, true);
                    mesh.HasAlphaController = AnyAlphaController(nif, prop);
                }
                if (prop.Type == "NiSpecularProperty") mesh.SpecularOn = (prop.IntOr("Flags", 0) & 1) != 0;
            }

            ReadDrawState(nif, parent, i, mesh);

            if (skinned)
            {
                var sk = B[si];
                if (sk.Int("Skeleton Root") != root) throw new NotSupportedException("skeleton root is not the scene root");
                var skBones = sk.Ints("Bones");
                // Vertices are in the skin's bind space; a bone's world transform times its bone transform maps that space
                // to the scene root. The body's skins use the scene root itself; item skins (clothes) are often offset.
                var bts = sk.Structs("Bone Transforms");
                int mpar = parent.TryGetValue(i, out var mp) ? mp : root;
                var meshToRoot = (boneOf.TryGetValue(mpar, out var mpb) ? md.Bones[mpb].World : Xform.Identity).Compose(XformOf(b));
                mesh.BoundToRoot = meshToRoot;
                mesh.PickToRoot = meshToRoot;
                mesh.SkinMeshLocal = XformOf(b);
                mesh.SkinTransform = XformOf(sk.Struct("Skeleton Transform"));
                if ((sk.IntOr("Flags", 0) & 2) != 0)
                {
                    var bb = sk.Structs("Bone Bounds");
                    mesh.BoneBounds = new List<(int, float[])>();
                    for (int p = 0; p < skBones.Length && p < bb.Length; p++)
                    {
                        var c = bb[p].Struct("Center");
                        if (boneOf.TryGetValue((int)skBones[p], out int bbp))
                            mesh.BoneBounds.Add((bbp, new[] { c.Float("x"), c.Float("y"), c.Float("z"), bb[p].Float("Radius") }));
                    }
                    mesh.BoneBoundNames = mesh.BoneBounds.Select(e => md.Bones[e.Bone].FileName ?? md.Bones[e.Bone].Name).ToArray();
                    mesh.BoneBoundsToRoot = meshToRoot.Compose(XformOf(sk.Struct("Skeleton Transform"))).Compose(md.RootLocal);
                }
                if (bts.Length > 0 && boneOf.TryGetValue((int)skBones[0], out int b0))
                {
                    var toRoot = SkinToRoot(md, boneOf, sk);
                    if (!IsIdentity(toRoot)) { if (geometry == null) ToRootSpace(mesh, toRoot); mesh.PickToRoot = meshToRoot.Compose(toRoot.Inverse()); }
                    // each skin bone's bind (scene root -> bone) from its bone transform, the mesh now being in root space
                    var rootToSkin = toRoot.Inverse();
                    mesh.SkinBinds = new Dictionary<int, Xform>();
                    for (int p = 0; p < skBones.Length && p < bts.Length; p++)
                        if (boneOf.TryGetValue((int)skBones[p], out int bp)) mesh.SkinBinds.TryAdd(bp, XformOf(bts[p]).Compose(rootToSkin));
                }
                if (geometry != null)
                {
                    if (sharedVertices) md.Warnings.Add($"{mesh.Name}: submeshes share vertices under different bone palettes");
                    goto skinRead;
                }
                var pal = s.TryGetValue("BONE_PALETTE", out var pp) ? pp.v.Select(x => (int)x).ToArray()
                                                                     : Enumerable.Range(0, skBones.Length).ToArray();
                var bones = pal.Select(p => boneOf[(int)skBones[p]]).ToArray();
                // a vertex's blend indices count from its submesh's BONE_PALETTE region (NiD3DShaderConstantMap.cpp:1627-1636
                // loads the bone matrices of kRCC.m_uiSubmesh's region); a vertex outside every submesh keeps the whole palette
                var palStart = new int[nv];
                var palCount = new int[nv];
                Array.Fill(palCount, bones.Length);
                if (SubmeshRegions(nif, i, "BONE_PALETTE", submeshes, bones.Length) is { } palRegions && vertexRegions != null)
                {
                    var owner = new int[nv];
                    Array.Fill(owner, -1);
                    bool overlap = false;
                    for (int sm = 0; sm < submeshes; sm++)
                        for (int v = vertexRegions[sm].Start; v < vertexRegions[sm].Start + vertexRegions[sm].Count; v++)
                        {
                            if (owner[v] >= 0 && palRegions[owner[v]] != palRegions[sm]) overlap = true;
                            owner[v] = sm;
                            (palStart[v], palCount[v]) = palRegions[sm];
                        }
                    if (overlap) md.Warnings.Add($"{mesh.Name}: submeshes share vertices under different bone palettes");
                }
                var bi = s["BLENDINDICES"]; var bw = s["BLENDWEIGHT"];
                mesh.Joints = new int[nv * 4];
                mesh.Weights = new float[nv * 4];
                for (int k = 0; k < nv; k++)
                {
                    var w = new double[4];
                    double sum3 = 0;
                    for (int j = 0; j < bw.n && j < 4; j++) { w[j] = bw.v[k * bw.n + j]; sum3 += w[j]; }
                    if (bw.n == 3) w[3] = Math.Clamp(1.0 - sum3, 0, 1);
                    var J = new int[4];
                    for (int j = 0; j < 4; j++)
                    {
                        int ix = j < bi.n ? (int)bi.v[k * bi.n + j] : 0;
                        if (ix >= palCount[k]) { w[j] = 0; ix = 0; }
                        if (w[j] < 1e-6) w[j] = 0;
                        J[j] = w[j] == 0 ? 0 : bones[palStart[k] + ix];
                    }
                    double sum = w.Sum();
                    if (sum <= 0) { w[0] = 1; sum = 1; }
                    for (int j = 0; j < 4; j++) { mesh.Joints[k * 4 + j] = J[j]; mesh.Weights[k * 4 + j] = (float)(w[j] / sum); }
                }
                skinRead:;
            }
            else
            {
                int par = parent.TryGetValue(i, out var pi) ? pi : root;
                mesh.ParentBone = boneOf.TryGetValue(par, out var pb) ? pb : -1;
                mesh.Local = XformOf(b);
                // the nearest NiBillboardNode above the mesh, and the mesh's transform below it
                for (int n = par, guard = 0; n >= 0 && n != root && guard < 256; n = parent.TryGetValue(n, out int up) ? up : -1, guard++)
                {
                    if (B[n].Type != "NiBillboardNode" || !boneOf.TryGetValue(n, out int bb)) continue;
                    mesh.Billboard = bb;
                    mesh.BillboardMode = (int)(B[n].IntOr("Billboard Mode", 1) & 7);   // FACE_MODE_MASK (NiBillboardNode.h:81)
                    var meshWorld = (mesh.ParentBone >= 0 ? md.Bones[mesh.ParentBone].World : Xform.Identity).Compose(mesh.Local);
                    mesh.InBillboard = md.Bones[bb].World.Inverse().Compose(meshWorld);
                    break;
                }
            }
            ReadEnvMap(nif, parent, root, i, md, boneOf, mesh);
            mesh.Lines = lines;
            if (geometry != null ? noFace : !DropInvalidVertices(mesh)) continue;
            (lines ? md.Lines : md.Meshes).Add(mesh);
        }
        return md;
    }

    /// <summary>What reads the meshes' vertex, skin and index arrays in place of this class, or null (none). Set once at the start,
    /// before a model is read. It gives the same values; a mesh it refuses, and one with a morph, is read here.</summary>
    public static IMeshReader MeshReader;

    /// <summary>The names of an NiMesh's data stream components, as <see cref="MeshStreams"/> keys them.</summary>
    static HashSet<string> Semantics(NifFile nif, int mi)
    {
        var o = new HashSet<string>();
        foreach (var r in nif.Blocks[mi].Structs("Datastreams"))
            foreach (var c in r.Structs("Component Semantics"))
                o.Add(c.Int("Index") is var at && at == 0 ? nif.StrField(c, "Name") : nif.StrField(c, "Name") + at);
        return o;
    }

    /// <summary>What takes a skin's vertices to the scene root: its first bone's world transform times its bone transform.</summary>
    static Xform SkinToRoot(ModelData md, Dictionary<int, int> boneOf, NifStruct sk)
    {
        var bts = sk.Structs("Bone Transforms");
        var bones = sk.Ints("Bones");
        if (bts.Length == 0 || bones.Length == 0 || !boneOf.TryGetValue((int)bones[0], out int b0)) return Xform.Identity;
        var toRoot = md.Bones[b0].World.Compose(XformOf(bts[0]));
        // a bone hidden by a zero scale in the file's pose (an effect creature before it flies in) has no
        // usable bind there: the skin's Skeleton Transform places the skin in the scene root instead (identity in
        // the select-pose effect nifs, so its direction is not checked)
        return toRoot.S == 0 ? XformOf(sk.Struct("Skeleton Transform")) : toRoot;
    }

    /// <summary>The blocks of the file's NiPSMeshParticleSystem master particles: each master and everything under it. The
    /// masters are not in the scene graph (no node holds one as a child, in both data sets); the system only clones them,
    /// one clone per particle under its particle container (NiPSMeshParticleSystem::InitializeParticle,
    /// NiPSMeshParticleSystem.cpp:229-300), so their meshes are drawn only as the particles (EffectInstance.DrawClones)
    /// and never where they stand in the file.</summary>
    public static HashSet<int> MasterParticleBlocks(NifFile nif)
    {
        var B = nif.Blocks;
        var set = new HashSet<int>();
        void Walk(int b)
        {
            if (b < 0 || b >= B.Count || !set.Add(b)) return;
            if (B[b].Has("Children")) foreach (var k in B[b].Ints("Children")) Walk((int)k);
        }
        for (int i = 0; i < B.Count; i++)
            if (B[i].Type == "NiPSMeshParticleSystem" && B[i].Has("Master Particles"))
                foreach (var m in B[i].Ints("Master Particles")) Walk((int)m);
        return set;
    }

    /// <summary>Whether a node above block <paramref name="i"/> is flagged APP_CULLED (NiAVObject flag 0x1) in the file.</summary>
    static bool UnderCulledNode(List<NifStruct> B, Dictionary<int, int> parent, int i)
    {
        for (int a = i; parent.TryGetValue(a, out var p); a = p)
            if ((B[p].IntOr("Flags", 0) & 1) != 0) return true;
        return false;
    }
}
