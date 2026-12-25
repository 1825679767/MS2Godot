using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Options;
using Ms2.Formats.World;

namespace Ms2Godot.Net;

/// <summary>
/// A swoosh part (CSwooshEffect, swoosheffectparam.cpp): a strip between two named nodes of the effect's target, laid again at
/// each sample (<see cref="SwooshTrail"/>). Its vertices are world points (the mesh hangs from a SeparateNode(0, 0, 0) that takes
/// none of the target's transform, swoosheffectparam.cpp:341), so the node here is top level at the identity.
/// - Made only on an actor (the target's scene node must be a NiNode, :293-295) and only at effect step 2 or 3
///   (<see cref="EffectStripParam.SwooshShape"/>).
/// - At its start (vfunc_4 @0x14181ed70, :484-517, at once for startDelay 0) the two nodes are looked up by name under the
///   actor (GetObjectByName): its skeleton's bones and named nodes, then the effect nifs hanging from it. A node not found
///   stops the trail (m_b2e false) with the client's log line.
/// - The material: texturePath's texture with vertex colour white as emissive, fog off, both sides, no z write, blended by
///   alphaMode (:426-476); with a nifPath, the first mesh of that nif lends its base texture, its blend and, through its own vertex colour
///   and material properties, its material emissive as the texture's colour (:362-418, <see cref="EmissiveOf"/>).
/// - The texture-path form's DECAL apply mode (SetApplyMode(1), :420) is drawn as modulate, as the client's: the standard
///   material's descriptor takes every apply mode but replace as APPLY_MODULATE (NiStandardMaterialDescriptor.cpp:921-930), so
///   with the white emissive vertex colour (SOURCE_EMISSIVE, LIGHTING_E, :425-427) the colour is the texture's.
/// - The nif's texturing and material controllers loop from their begin key (:379-386) and the mesh's own move over
///   (:408-409): of the data's walked meshes, none has a flip, alpha or own controller (EffectStripSweepTests).
/// - A walked mesh with a detail or glow map (most mount trails) or a texture transform controller (the soulbird ball trail,
///   the ballet ground tail) draws through the multi-map form (<see cref="MultiMap"/>): the strip takes the nif's texturing property, maps,
///   modes and transforms included (:371-390), and draws through the NiStandardMaterial the CMesh applies (mesh.cpp:27), so
///   the detail map doubles the base colour and the glow map adds its whole colour. Every texturing controller runs as a
///   loop (SetCycleType(LOOP), :380-381) on the game time, as the actor's update drives it.
/// </summary>
public sealed partial class SwooshEffect : MeshInstance3D
{
    static readonly StringName NodeName = "Swoosh";
    readonly SwooshTrail trail;
    readonly EffectStripParam param;
    readonly Node3D actor;
    readonly IReadOnlyList<Node3D> within;
    readonly ImmediateMesh mesh = new();
    Material material;
    readonly Texture2D matTex;
    readonly int matAlphaMode;
    readonly float matAlpha;
    readonly bool matDanger;
    readonly Vector3 matTint;
    EffectOpacityGroup opacityGroup;
    /// <summary>The opacity group currently bound to this swoosh's shared material.</summary>
    public EffectOpacityGroup Group => opacityGroup;
    /// <summary>Rebinds this swoosh to the shared cached material for <paramref name="group"/> (0 material duplication).</summary>
    public void SetOpacityGroup(EffectOpacityGroup group)
    {
        if (opacityGroup == group) return;
        opacityGroup = group;
        if (multi is { Shared: false }) multi.Mat.SetShaderParameter(OpacityGroup, (int)group);   // its own material: the parameter
        else if (multi != null) material = (multi = MultiMap.Of(multi.Mesh, multi.Builder, matTex, matAlphaMode, matAlpha, matDanger, group)).Mat;
        else material = MaterialFor(matTex, matAlphaMode, matAlpha, matTint, matDanger, group);
    }
    /// <summary>The multi-map form's material and uv controllers, null for a swoosh on a single-map material.</summary>
    MultiMap multi;
    internal MultiMap Multi => multi;
    float delay, life;
    bool started, tracking;
    // a trail node: a bone (skeleton, index), a named node, or an effect instance's node (instance, index)
    struct TrailNode
    {
        public Skeleton3D Sk; public int Bone;
        public Node3D Node;
        public EffectInstance Fx; public int FxNode;
        public readonly bool Found => Sk != null || Node != null || Fx != null;
    }
    TrailNode trail1, trail2;
    public static int Made, NodesMissing, Laid;
    /// <summary>Both trail nodes were found when the swoosh started (for the checks).</summary>
    public bool Tracking => tracking;
    static readonly bool FxTrace = TestHooks.Env(Hook.LIVE_FX_TRACE) == "1";

    SwooshEffect(EffectStripParam param, SwooshTrail trail, Node3D actor, IReadOnlyList<Node3D> within, Material material,
        Texture2D matTex, int matAlphaMode, float matAlpha, Vector3 matTint, bool matDanger, EffectOpacityGroup opacityGroup, float delay, float life, MultiMap multi)
    {
        this.param = param; this.trail = trail; this.actor = actor; this.within = within; this.material = material; this.multi = multi;
        this.matTex = matTex; this.matAlphaMode = matAlphaMode; this.matAlpha = matAlpha; this.matTint = matTint; this.matDanger = matDanger; this.opacityGroup = opacityGroup;
        this.delay = delay; this.life = life;
        Name = NodeName;
        TopLevel = true;
        Mesh = mesh;
        CastShadow = ShadowCastingSetting.Off;
        ExtraCullMargin = 16384;   // the strip moves every sample; its box is not kept
    }

    /// <summary>The swoosh of <paramref name="part"/> on <paramref name="actor"/>, null when the client makes none: no actor, a
    /// step that makes no swoosh, a nif with no mesh. <paramref name="ownerKind"/> is the effect's kind (m_unk_18, the
    /// target's m_nKind). A loop part lives until the actor goes. <paramref name="within"/>: the nodes whose subtrees hold
    /// the target's node when it is not the actor's whole graph (an item's slot 0 idle effect binds the item's attach node,
    /// FUN_141203570, equipmodel.cpp:1241), searched in order in place of the actor.</summary>
    public static SwooshEffect Make(IReadOnlyList<EffectPart> parts, EffectPart part, Node3D actor, int ownerKind, ModelBuilder mb, System.Func<string, EffectScene> scene,
        IReadOnlyList<Node3D> within = null, bool danger = false, EffectOpacityGroup opacityGroup = EffectOpacityGroup.Full)
    {
        var p = part.Strip;
        // CreateEffectParam: no loop and no duration makes no param (CEffectParam::vfunc_2, effectservice.cpp:667-685)
        if (p == null || actor == null || !GodotObject.IsInstanceValid(actor) || !EffectRandom.ParamMade(parts, part)) return null;
        if (!p.SwooshShape(EffectStep, TrailMode, ownerKind, (float)Engine.GetFramesPerSecond(), out int segments, out int curve, out float interval)) return null;
        Material mat;
        Texture2D matTex;
        int matAlphaMode;
        float matAlpha;
        Vector3 matTint = Vector3.One;
        MultiMap multi = null;
        if (p.NifPath.Length > 0)
        {
            // the first NiMesh the client's node walk meets (Unk_SceneWalker, swoosheffectparam.cpp:353-366, EffectScene.WalkedMesh);
            // none: no swoosh
            var sc = scene(p.NifPath);
            if (sc?.WalkedMesh is not { } m) return null;
            string tex = m.Textures.TryGetValue("base", out var b) ? b : null;
            matTex = tex != null ? mb.Texture(tex) : null;
            matAlphaMode = m.Blend switch
            {
                BlendForm.Mix => EffectStripParam.AlphaStandard,
                BlendForm.AddUnweighted => EffectStripParam.AlphaAdd,
                BlendForm.Opaque => -1,
                _ => EffectStripParam.AlphaSwoosh,
            };
            matAlpha = m.MaterialAlpha;
            matTint = EmissiveOf(m);
            multi = MultiMap.Of(m, mb, matTex, matAlphaMode, matAlpha, danger, opacityGroup);
            mat = multi?.Mat ?? MaterialFor(matTex, matAlphaMode, matAlpha, matTint, danger, opacityGroup);
        }
        else
        {
            matTex = mb.TextureEntry(CombatLayer.EffectArchive, EffectStripParam.TextureEntry(p.TexturePath));
            matAlphaMode = p.AlphaMode;
            matAlpha = 1f;
            mat = MaterialFor(matTex, matAlphaMode, matAlpha, danger, opacityGroup);
        }
        float life = part.Loop ? float.MaxValue : part.Duration;
        Made++;
        return ScriptKeep.Hold(new SwooshEffect(p, new SwooshTrail(segments, curve, interval), actor, within, mat,
            matTex, matAlphaMode, matAlpha, matTint, danger, opacityGroup, part.StartDelay, life, multi));
    }

    /// <summary>The graphic option's effect step (CEffectService m_unk_188, FUN_1411a8880 clamps it to 1..3; 3 from the service's
    /// constructor).</summary>
    public static int EffectStep => EffectLod.Step;
    /// <summary>The service's m_unk_128 (1 from its constructor): the frame rate lowers the step of kind 3 and 5 owners.</summary>
    public static bool TrailMode = true;

    // the materials of a texture, held as long as the texture is: the model builder's texture cache can drop a texture (a
    // strong key here would keep every swoosh texture ever drawn)
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Texture2D, Dictionary<(int, float, bool, int, Vector3), Material>> byTexture = new();
    static readonly Dictionary<(int, float, bool, int, Vector3), Material> untextured = new();
    static Shader add, mix, addMulti, mixMulti;

    /// <summary>The strip material of a texture (null: untextured) blended by <paramref name="alphaMode"/>, shared per texture,
    /// mode, alpha, enemy-danger flag and opacity group (at most 1 shared material per group, never per player or slider step);
    /// the lightning and beam parts take the same ones (<see cref="LightningEffect"/>, <see cref="BeamEffect"/>).</summary>
    internal static Material MaterialFor(Texture2D tex, int alphaMode, float alpha, bool danger = false, EffectOpacityGroup opacityGroup = EffectOpacityGroup.Full)
        => MaterialFor(tex, alphaMode, alpha, Vector3.One, danger, opacityGroup);

    /// <summary>As <see cref="MaterialFor(Texture2D, int, float, bool, EffectOpacityGroup)"/>, with the texture's colour times
    /// <paramref name="tint"/> (a nif swoosh's material emissive, <see cref="EmissiveOf"/>); shared per tint too.</summary>
    internal static Material MaterialFor(Texture2D tex, int alphaMode, float alpha, Vector3 tint, bool danger = false, EffectOpacityGroup opacityGroup = EffectOpacityGroup.Full)
    {
        var set = tex == null ? untextured : byTexture.GetValue(tex, static _ => new());
        int og = (int)opacityGroup;
        if (set.TryGetValue((alphaMode, alpha, danger, og, tint), out var m)) return m;
        // alphaMode 0: src alpha / one; 1: src alpha / inverse src alpha; 2: one / one (src alpha with an alpha of 1);
        // -1 (a nif mesh with no blending): drawn as 1
        bool isMix = alphaMode == EffectStripParam.AlphaStandard || alphaMode == -1;
        var sm = new ShaderMaterial { Shader = isMix ? mix ??= ShaderFor(false) : add ??= ShaderFor(true) };
        sm.SetShaderParameter(Tex, tex);
        sm.SetShaderParameter(HasTex, tex != null);
        sm.SetShaderParameter(Opacity, alpha);
        sm.SetShaderParameter(Unweighted, alphaMode == EffectStripParam.AlphaAdd);
        if (danger) sm.SetShaderParameter(CbDanger, true);
        if (og != 0) sm.SetShaderParameter(OpacityGroup, og);
        if (tint != Vector3.One) sm.SetShaderParameter(EmissiveTint, tint);
        return set[(alphaMode, alpha, danger, og, tint)] = sm;
    }

    /// <summary>The colour a nif swoosh's walked mesh lends the texture: its material emissive. The strip keeps the mesh's own
    /// vertex colour property (every swoosh nif's is SOURCE_IGNORE, SwooshColorSweepTests) and material (vfunc_3,
    /// swoosheffectparam.cpp:371-390), and hangs under an EffectNode(false, false) (effectservice.cpp:916), a
    /// LightUnaffectedNode that passes no light down (lightunaffectednode.cpp:75), so of NiStandardMaterial's emissive +
    /// ambient * ambient light + diffuse * lights (NiStandardMaterial.cpp:3290-3345, :3440) only the emissive is left
    /// (the ambient constant is 0 with no ambient light, NiD3DShaderConstantMap.cpp:2334-2360). No material: white.
    /// The client's draw confirms it: a nif trail's vertex shader writes the colour as <c>mov o1, c12</c>, where c12 is
    /// g_MaterialEmissive and holds the nif material's emissive and alpha. The pixel shader writes base * detail * colour * 2,
    /// with alpha = base alpha * material alpha.</summary>
    internal static Vector3 EmissiveOf(ModelMesh m) => m.Emissive is { } e ? new Vector3(e[0], e[1], e[2]) : Vector3.One;

    static readonly StringName Tex = "tex", HasTex = "has_tex", Opacity = "opacity", Unweighted = "unweighted", CbDanger = "cb_danger", OpacityGroup = "fx_opacity_group", EmissiveTint = "emissive_tint";

    // Textures are taken raw (no source_color): the colour buffer holds gamma values (field_lit.gdshader). The texturing
    // property's filter mode 0 (nearest) and clamp mode 0 (clamp both), :427-429.
    static Shader ShaderFor(bool additive) => new() { Code = CodeFor(additive) };

    /// <summary>Every form of this class's shader, for the compile check.</summary>
    internal static System.Collections.Generic.IEnumerable<(string Name, string Code)> ShaderForms()
    {
        yield return ("SwooshEffect.mix", CodeFor(false));
        yield return ("SwooshEffect.add", CodeFor(true));
        yield return ("SwooshEffect.mix.multi", CodeFor(false, true));
        yield return ("SwooshEffect.add.multi", CodeFor(true, true));
    }

    // The single-map form samples tex at UV as it is. The multi-map form (MultiMap) samples each map as the nif's texturing
    // property sets it: its transform's rows, clamp and filter modes (EffectInstance.MapDecl); every uv set of the strip
    // holds the same (k / (n - 1), 0 or 1) (UpdateTrail, :571-617), so each map reads UV. Its colour is NiStandardMaterial's:
    // the base map, times twice the detail map's colour (the default material takes the detail colour alone,
    // NiStandardMaterial::HandleDetailMap, NiStandardMaterial.cpp:4765-4774), then the glow map's colour added whole
    // (HandleGlowMap, :4816-4824). Both forms take emissive_tint, the walked mesh's material emissive as the base map's colour
    // (a swoosh: EmissiveOf; a ribbon: the emissive over black vertex colours); the texture-path swoosh, the lightning and the
    // beam keep 1. A ribbon also sets detail_alpha (MS2StandardMaterial::HandleDetailMap @0x14274f8a0 keeps the detail map's
    // alpha and multiplies it into the opacity, ms2standardmaterial.cpp:681-692); a swoosh leaves it at the default.
    static string CodeFor(bool additive, bool multiMap = false) =>
        "shader_type spatial;\nrender_mode unshaded, cull_disabled, depth_draw_never, fog_disabled, " + (additive ? "blend_add" : "blend_mix") + @";
global uniform int ms2_cb_mode;
uniform bool cb_danger = false;
global uniform vec4 ms2_fx_opacity;
uniform int fx_opacity_group = 0;
float ms2_fx_owner_alpha() {
    if (fx_opacity_group == 1) return ms2_fx_opacity.x;
    if (fx_opacity_group == 2) return ms2_fx_opacity.y;
    if (fx_opacity_group == 3) return ms2_fx_opacity.z;
    if (fx_opacity_group == 4) return ms2_fx_opacity.w;
    return 1.0;
}
" + (multiMap ? MultiDecl : "uniform sampler2D tex : repeat_disable, filter_nearest;\nuniform vec3 emissive_tint = vec3(1.0);\n") + @"uniform bool has_tex = true;
uniform float opacity = 1.0;
uniform bool unweighted = false;
vec3 ms2_cb_remap(vec3 c, int mode) {
    if (mode == 1) return vec3(c.r + 0.05 * c.g + 0.10 * c.b, 0.80 * c.r + 0.70 * c.g + 0.16 * c.b, 0.04 * c.r + 0.95 * c.g + c.b);
    if (mode == 2) return vec3(c.r + 0.08 * c.g + 0.34 * c.b, 0.62 * c.r + 0.76 * c.g + 0.20 * c.b, 0.04 * c.r + 0.98 * c.g + c.b);
    if (mode == 3) return vec3(0.88 * c.r + 0.04 * c.g + 0.86 * c.b, 0.04 * c.r + 0.86 * c.g + 0.34 * c.b, 0.06 * c.r + 0.68 * c.g + 0.72 * c.b);
    float lum = dot(c, vec3(0.299, 0.587, 0.114));
    return max(mix(vec3(lum), c, 1.65), vec3(0.0)) * 1.35;
}
void fragment() {
    float fx_oa = ms2_fx_owner_alpha();
    if (fx_oa <= 0.001) discard;
" + (multiMap ? MultiColour : "    vec4 c = has_tex ? texture(tex, UV) : vec4(1.0);\n    vec3 col = c.rgb * emissive_tint;\n") + @"    if (cb_danger && ms2_cb_mode != 0) col = ms2_cb_remap(col, ms2_cb_mode);
" + (additive
        ? "    ALBEDO = col * fx_oa;\n    ALPHA = unweighted ? 1.0 : c.a * opacity;\n}"
        : "    ALBEDO = col;\n    ALPHA = (unweighted ? 1.0 : c.a * opacity) * fx_oa;\n}");

    const string MultiDecl = @"uniform sampler2D tex : repeat_enable, filter_linear_mipmap;
uniform sampler2D detail_tex : repeat_enable, filter_linear_mipmap;
uniform sampler2D glow_tex : repeat_enable, filter_linear_mipmap;
uniform bool has_detail = false;
uniform bool has_glow = false;
uniform vec3 base_r0 = vec3(1.0, 0.0, 0.0);
uniform vec3 base_r1 = vec3(0.0, 1.0, 0.0);
uniform vec3 detail_r0 = vec3(1.0, 0.0, 0.0);
uniform vec3 detail_r1 = vec3(0.0, 1.0, 0.0);
uniform vec3 glow_r0 = vec3(1.0, 0.0, 0.0);
uniform vec3 glow_r1 = vec3(0.0, 1.0, 0.0);
uniform int base_clamp = 0;
uniform int detail_clamp = 0;
uniform int glow_clamp = 0;
uniform int base_filter = 1;
uniform int detail_filter = 1;
uniform int glow_filter = 1;
uniform vec3 emissive_tint = vec3(1.0);
uniform bool detail_alpha = false;
" + EffectInstance.MapDecl + "\n";
    const string MultiColour = @"    vec4 c = has_tex ? map_tex(tex, map_uv(UV, base_r0, base_r1), base_clamp, base_filter) : vec4(1.0);
    c.rgb *= emissive_tint;
    if (has_detail)
    {
        vec4 dt = map_tex(detail_tex, map_uv(UV, detail_r0, detail_r1), detail_clamp, detail_filter);
        c.rgb *= dt.rgb * 2.0;
        if (detail_alpha) c.a *= dt.a;
    }
    vec3 col = c.rgb;
    if (has_glow) col += map_tex(glow_tex, map_uv(UV, glow_r0, glow_r1), glow_clamp, glow_filter).rgb;
";

    /// <summary>
    /// The multi-map form of a nif swoosh: its own material over the walked mesh's base, detail and glow maps, and the texture
    /// transform controllers of its texturing property, every one looped (SetCycleType(0), swoosheffectparam.cpp:380-381; an
    /// active CLAMP one, ModelMesh.UvHolds, loops too) on the game time from its begin key (Update(GetBeginKeyTime()), :382).
    /// A controller's value replaces one component of its map's transform (NiTextureTransformController::UpdateValue,
    /// NiTextureTransformController.cpp:132-184; TexTransform.Set). Made only for such a mesh; the others keep the single-map
    /// material. A form no controller moves is shared per walked mesh, enemy-danger flag and opacity group (as MaterialFor);
    /// a moved one is the swoosh's own.
    /// </summary>
    internal sealed class MultiMap
    {
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ModelMesh, Dictionary<(bool, int, bool), MultiMap>> shared = new();
        public readonly ModelMesh Mesh;
        public readonly ModelBuilder Builder;
        /// <summary>No controller moves a map: the form is shared.</summary>
        public bool Shared => anims.Length == 0;
        static readonly string[] Slots = { "base", "detail", "glow" };
        static readonly StringName[] R0 = { "base_r0", "detail_r0", "glow_r0" }, R1 = { "base_r1", "detail_r1", "glow_r1" };
        static readonly StringName[] Clamp = { "base_clamp", "detail_clamp", "glow_clamp" }, Filter = { "base_filter", "detail_filter", "glow_filter" };
        static readonly StringName HasDetail = "has_detail", HasGlow = "has_glow", DetailTex = "detail_tex", GlowTex = "glow_tex", DetailAlpha = "detail_alpha";
        /// <summary>The emissive tint the form was made with (the walked mesh's emissive, 1, 1, 1 with none), for the checks.</summary>
        public Vector3 Tint { get; private set; } = Vector3.One;
        public readonly ShaderMaterial Mat;
        readonly UvAnim[] anims;
        readonly int[] animMap;                                   // each controller's map: 0 base, 1 detail, 2 glow
        readonly TexTransform[] rest = new TexTransform[3], work = new TexTransform[3];   // a moved map's own transform, and this frame's
        readonly bool[] moved = new bool[3];
        readonly float[] rows = new float[6];
        /// <summary>The rows last set per map (r0, r1 at 2 * map, 2 * map + 1), for the checks.</summary>
        public readonly Vector3[] Last = new Vector3[6];
        /// <summary>A controller moves the map (0 base, 1 detail, 2 glow), for the checks.</summary>
        public bool Moves(int map) => moved[map];
        /// <summary>The longest controller period, (stop - start) / frequency, for the checks.</summary>
        public float Period { get; private set; }

        MultiMap(ModelMesh mesh, ModelBuilder builder, ShaderMaterial mat, UvAnim[] anims, int[] animMap)
        {
            Mesh = mesh; Builder = builder; Mat = mat; this.anims = anims; this.animMap = animMap;
        }

        /// <summary>The form for walked mesh <paramref name="m"/>, null when it has no detail or glow map and no texture
        /// transform controller on a map the strip draws.</summary>
        public static MultiMap Of(ModelMesh m, ModelBuilder mb, Texture2D baseTex, int alphaMode, float alpha, bool danger, EffectOpacityGroup group, bool ribbon = false)
        {
            var list = new List<UvAnim>();
            var mapOf = new List<int>();
            foreach (var src in new[] { m.UvAnims, m.UvHolds })
                foreach (var ua in src)
                {
                    int k = System.Array.IndexOf(Slots, ua.Slot);
                    if (k < 0 || !m.Maps.ContainsKey(ua.Slot)) continue;   // a map the strip does not draw
                    list.Add(ua); mapOf.Add(k);
                }
            m.Textures.TryGetValue("detail", out var d);
            m.Textures.TryGetValue("glow", out var g);
            if (d == null && g == null && list.Count == 0) return null;
            Dictionary<(bool, int, bool), MultiMap> set = null;
            if (list.Count == 0)
            {
                set = shared.GetValue(m, static _ => new());
                if (set.TryGetValue((danger, (int)group, ribbon), out var have)) return have;
            }
            Texture2D detail = d != null ? mb.Texture(d) : null, glow = g != null ? mb.Texture(g) : null;
            bool isMix = alphaMode == EffectStripParam.AlphaStandard || alphaMode == -1;
            var sm = new ShaderMaterial { Shader = isMix ? mixMulti ??= new Shader { Code = CodeFor(false, true) } : addMulti ??= new Shader { Code = CodeFor(true, true) } };
            sm.SetShaderParameter(Tex, baseTex);
            sm.SetShaderParameter(HasTex, baseTex != null);
            sm.SetShaderParameter(Opacity, alpha);
            sm.SetShaderParameter(Unweighted, alphaMode == EffectStripParam.AlphaAdd);
            if (danger) sm.SetShaderParameter(CbDanger, true);
            if (group != EffectOpacityGroup.Full) sm.SetShaderParameter(OpacityGroup, (int)group);
            if (detail != null) { sm.SetShaderParameter(HasDetail, true); sm.SetShaderParameter(DetailTex, detail); }
            if (glow != null) { sm.SetShaderParameter(HasGlow, true); sm.SetShaderParameter(GlowTex, glow); }
            var mm = new MultiMap(m, mb, sm, list.ToArray(), mapOf.ToArray());
            // the walked mesh's emissive tints the base map of a swoosh (EmissiveOf) and a ribbon alike
            if (m.Emissive is { } e) sm.SetShaderParameter(EmissiveTint, mm.Tint = new Vector3(e[0], e[1], e[2]));
            if (ribbon) sm.SetShaderParameter(DetailAlpha, true);
            if (set != null) set[(danger, (int)group, ribbon)] = mm;
            foreach (var ua in list)
                if (ua.Frequency > 0) mm.Period = System.Math.Max(mm.Period, (ua.Stop - ua.Start) / ua.Frequency);
            for (int k = 0; k < 3; k++)
            {
                if (!m.Maps.TryGetValue(Slots[k], out var map)) { mm.SetRows(k, null, true); continue; }
                sm.SetShaderParameter(Clamp[k], (map.ClampS ? 1 : 0) | (map.ClampT ? 2 : 0));
                sm.SetShaderParameter(Filter[k], map.Filter);
                mm.moved[k] = mapOf.Contains(k);
                // a controller on a map with no transform starts from the controller default (NiTextureTransformController.cpp:146-151)
                mm.rest[k] = map.Transform ?? (mm.moved[k] ? TexTransform.ControllerDefault() : null);
                mm.work[k] = new TexTransform();
                mm.SetRows(k, mm.rest[k], true);
            }
            return mm;
        }

        /// <summary>The controllers at game time <paramref name="now"/> (seconds) on the moved maps' rows; a row is set only when
        /// it changes. No allocation.</summary>
        public void Animate(double now)
        {
            if (anims.Length == 0) return;
            for (int k = 0; k < 3; k++) if (moved[k]) work[k].CopyFrom(rest[k]);
            for (int i = 0; i < anims.Length; i++) work[animMap[i]].Set(anims[i].Operation, anims[i].At((float)now));
            for (int k = 0; k < 3; k++) if (moved[k]) SetRows(k, work[k], false);
        }

        void SetRows(int k, TexTransform tt, bool force)
        {
            Vector3 a = new(1, 0, 0), b = new(0, 1, 0);
            if (tt != null) { tt.Rows(rows); a = new(rows[0], rows[1], rows[2]); b = new(rows[3], rows[4], rows[5]); }
            if (force || a != Last[2 * k]) Mat.SetShaderParameter(R0[k], Last[2 * k] = a);
            if (force || b != Last[2 * k + 1]) Mat.SetShaderParameter(R1[k], Last[2 * k + 1] = b);
        }
    }

    public override void _Process(double delta)
    {
        if (!IsInstanceValid(actor)) { QueueFree(); return; }
        if (!started)
        {
            delay -= (float)delta;
            if (delay > 0) return;
            started = true;
            Start();
        }
        life -= (float)delta;
        if (life <= 0) { QueueFree(); return; }
        if (!tracking || !Visible) return;   // an app-culled root lays nothing (vfunc_9 @0x14181ecd0)
        // UpdateTrail (:552-556) against the game time, m_dLastSample 0 from the constructor (:270): the first update samples
        double now = Time.GetTicksUsec() * 1e-6;
        multi?.Animate(now);   // the strip's texturing controllers, updated with the actor (:386, :408-409)
        if (!trail.Due(now)) return;
        // a trail node gone with its skeleton, node or effect (the actor's model rebuilt, the effect ended): the trail stops
        // two nodes on one skeleton (a weapon's two trail bones) take its pose and world transform once
        Skeleton3D sk = null; Transform3D skWorld = default;
        if (!Point(trail1, ref sk, ref skWorld, out var a) || !Point(trail2, ref sk, ref skWorld, out var b)) { QueueFree(); return; }
        if (trail.Sample(now, N(a), N(b))) Lay();
    }

    /// <summary>vfunc_4: the two trail nodes by name under the actor (or the scope's nodes); one not found stops the trail. One walk over the actor
    /// takes its skeletons' bones and its effect instances' nodes; a named node is the engine's own search.</summary>
    void Start()
    {
        string n1 = param.Node1, n2 = param.Node2;
        TrailNode b1 = default, b2 = default;
        if (within == null) Walk(actor, n1, n2, ref b1, ref b2);
        else for (int i = 0; i < within.Count; i++) if (IsInstanceValid(within[i])) Walk(within[i], n1, n2, ref b1, ref b2);
        trail1 = Pick(b1, n1);
        trail2 = Pick(b2, n2);
        if (!trail1.Found && FxTrace) GD.Print($"CSwooshEffect can't find TrailNode1 [{n1}]");
        if (!trail2.Found && FxTrace) GD.Print($"CSwooshEffect can't find TrailNode2 [{n2}]");
        tracking = trail1.Found && trail2.Found;
        if (FxTrace) GD.Print($"fx: swoosh {n1}/{n2} on {actor.Name}: {(tracking ? "tracking" : "nodes missing")} at {Time.GetTicksMsec()}");
        if (!tracking) NodesMissing++;
    }

    /// <summary>A bone first, then a node of that name, then an effect instance's node.</summary>
    TrailNode Pick(TrailNode walked, string name)
    {
        if (walked.Sk != null) return new TrailNode { Sk = walked.Sk, Bone = walked.Bone };
        if (!string.IsNullOrEmpty(name))
        {
            if (within == null) { if (actor.FindChild(name, true, false) is Node3D n) return new TrailNode { Node = n }; }
            else for (int i = 0; i < within.Count; i++)
                if (IsInstanceValid(within[i]) && (within[i].Name == name ? within[i] : within[i].FindChild(name, true, false)) is Node3D n) return new TrailNode { Node = n };
        }
        return walked.Fx != null ? new TrailNode { Fx = walked.Fx, FxNode = walked.FxNode } : default;
    }

    /// <summary>The first skeleton bone and the first effect instance node of each name under <paramref name="n"/>, by child
    /// index (no child arrays).</summary>
    static void Walk(Node n, string name1, string name2, ref TrailNode t1, ref TrailNode t2)
    {
        if (n is Skeleton3D sk)
        {
            if (t1.Sk == null && !string.IsNullOrEmpty(name1) && ModelBuilder.FindBone(sk, name1) is int a and >= 0) { t1.Sk = sk; t1.Bone = a; }
            if (t2.Sk == null && !string.IsNullOrEmpty(name2) && ModelBuilder.FindBone(sk, name2) is int b and >= 0) { t2.Sk = sk; t2.Bone = b; }
        }
        else if (n is EffectInstance e)
        {
            if (t1.Fx == null && !string.IsNullOrEmpty(name1) && e.NodeNamed(name1) is int a and >= 0) { t1.Fx = e; t1.FxNode = a; }
            if (t2.Fx == null && !string.IsNullOrEmpty(name2) && e.NodeNamed(name2) is int b and >= 0) { t2.Fx = e; t2.FxNode = b; }
        }
        int count = n.GetChildCount();
        for (int i = 0; i < count; i++) Walk(n.GetChild(i), name1, name2, ref t1, ref t2);
    }

    /// <summary>The node's world point this frame; false when what holds it was freed. <paramref name="sk"/> and
    /// <paramref name="skWorld"/> carry the last skeleton read and its world transform, so a second node on it reads neither again.</summary>
    static bool Point(in TrailNode t, ref Skeleton3D sk, ref Transform3D skWorld, out Vector3 at)
    {
        at = default;
        if (t.Sk != null)
        {
            if (!IsInstanceValid(t.Sk)) return false;
            if (!ReferenceEquals(t.Sk, sk))
            {
                sk = t.Sk;
                BakedPlayer.Pose(sk);   // the skeleton of a body drawn without one is posed only when read
                skWorld = sk.GlobalTransform;
            }
            at = skWorld * t.Sk.GetBoneGlobalPose(t.Bone).Origin;
            return true;
        }
        if (t.Node != null)
        {
            if (!IsInstanceValid(t.Node)) return false;
            at = t.Node.GlobalPosition;
            return true;
        }
        if (t.Fx == null || !IsInstanceValid(t.Fx)) return false;
        at = t.Fx.NodePoint(t.FxNode);
        return true;
    }

    /// <summary>The strip's triangles (i, i + n, i + 1) and (i + 1, i + n, i + 1 + n) over the two rows, uv (k / (n - 1), 0 or 1)
    /// (UpdateTrail, :571-617). The ImmediateMesh is built again at each sample, as the client rewrites its strip's vertex
    /// rows; a mesh kept at the largest size with its arrays updated in place would save the rebuild.</summary>
    void Lay()
    {
        mesh.ClearSurfaces();
        int n = trail.Count;
        if (n < 2) return;
        mesh.SurfaceBegin(Godot.Mesh.PrimitiveType.Triangles, material);
        float last = n - 1;
        for (int i = 0; i < n - 1; i++)
        {
            Vector3 a0 = G(trail.CurveA[i]), a1 = G(trail.CurveA[i + 1]), b0 = G(trail.CurveB[i]), b1 = G(trail.CurveB[i + 1]);
            float u0 = i / last, u1 = (i + 1) / last;
            mesh.SurfaceSetUV(new Vector2(u0, 0)); mesh.SurfaceAddVertex(a0);
            mesh.SurfaceSetUV(new Vector2(u0, 1)); mesh.SurfaceAddVertex(b0);
            mesh.SurfaceSetUV(new Vector2(u1, 0)); mesh.SurfaceAddVertex(a1);
            mesh.SurfaceSetUV(new Vector2(u1, 0)); mesh.SurfaceAddVertex(a1);
            mesh.SurfaceSetUV(new Vector2(u0, 1)); mesh.SurfaceAddVertex(b0);
            mesh.SurfaceSetUV(new Vector2(u1, 1)); mesh.SurfaceAddVertex(b1);
        }
        mesh.SurfaceEnd();
        Laid++;
    }

    static System.Numerics.Vector3 N(Vector3 v) => new(v.X, v.Y, v.Z);
    static Vector3 G(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
}
