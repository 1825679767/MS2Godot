// The client's glow pass (MS2GlowMaterial, ms2glowmaterial.cpp): glow-mapped objects are drawn into their own target with
// rgb = the glow map's alpha (a grey intensity), times the detail map's alpha when the object has a detail map
// (HandleGlowColor @0x1427761b0). Its opacity is the colour pass's (MS2GlowMaterial::GeneratePixelShadeTree,
// ms2glowmaterial.cpp:30-108: HandlePixelMaterialInitialValues gives the material alpha, or the vertex alpha where the vertex
// colour is the term the opacity is split from; HandleBaseMap multiplies the base alpha in; HandleMS2FinalPixelOutputs then
// HandleAlphaTest test it), and it blends with that opacity when the mesh blends (BLEND: the swap keeps the NiAlphaProperty). Each map reads its own uv set
// (FindUVSetIndexForTextureEnum). The bloom's bright pass adds that target.
// MS2GlowMaterial_ps_3_0_DX9.cache: @0x8c (glow only) rgb = lerp(gkHeightFogColor, Glow.a, height fog factor);
// @0x327 (detail) rgb = lerp(gkHeightFogColor, Detail.a * Glow.a, height fog factor). The depth fog is off (GenerateShaderDescArray
// @0x142776070 clears FOGENABLED); the height fog stays.
// Here: unshaded, drawn by the glow camera only (layer 20) into GlowPass's linear HDR target, which keeps the value as written.
// The glow click swaps the material only (MS2MaterialSwapProcessor, postprocessingservice.cpp:2830-2836), so the mesh's
// NiStencilProperty draw mode culls as in the colour pass: ModelBuilder.GlowMaterial adds field_lit's cull define.
shader_type spatial;
#if defined(CULL_NONE)
#define MS2_CULL cull_disabled
#elif defined(CULL_FRONT)
#define MS2_CULL cull_front
#else
#define MS2_CULL cull_back
#endif
#ifdef BLEND
#ifdef ZWRITE
render_mode unshaded, MS2_CULL, blend_mix, depth_draw_always;
#else
render_mode unshaded, MS2_CULL, blend_mix, depth_draw_never;
#endif
#else
render_mode unshaded, MS2_CULL;
#endif

global uniform vec3 ms2_hfog_color; // height fog colour (gamma space), as field_lit
global uniform vec3 ms2_hfog;       // upper height, lower height, density at and below the lower height (0 = none)

uniform sampler2D base_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D glow_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D detail_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_tex = false;
uniform bool has_detail = false;
// a chaos light layer is on: its glow map is the layer manager's 1x1 white texture (ChaosLightEffectLayer::vfunc_19,
// chaoslighttransitiondata.cpp:289-303; the pixel, :313-320), so the glow is 1, times the detail alpha
uniform bool chaos_glow = false;
// the map reads the mesh's second uv set (TexMap.UvSet 1)
uniform bool base_uv2 = false;
uniform bool glow_uv2 = false;
// the glow map reads the mesh's third or fourth uv set, which a field mesh carries in CUSTOM1 (ModelBuilder.GlowHighUvs)
uniform bool glow_uv_custom = false;
uniform bool detail_uv2 = false;
uniform bool alpha_test = false;
uniform float alpha_ref = 0.5;
// clip above / below / equal to alpha_ref, as field_lit (SCM_DEF_ALPHA_TEST_FUNC, D3D11ShaderConstantMap.cpp:3630-3687)
uniform vec3 alpha_clip = vec3(0.0, 1.0, 0.0);
#ifdef NIGHT_GLOW
// a lamp part the day and night cycle lights at night (our own option; the client has no night): field_lit's night_glow
// (strength, the brightness mask's low and high end, low below zero: the whole surface) on the base texture stands in for a
// glow map, so the glass the lamp's light comes from blooms as a glow-mapped part does; 0 by day (ms2_night_glow)
uniform vec4 night_glow = vec4(0.0);
global uniform float ms2_night_glow;
#endif
#include "res://shaders/field_uv.gdshaderinc"
#ifdef BAKED_SKIN
#include "res://shaders/ms2_bake_skin.gdshaderinc"
#endif
#include "res://shaders/field_billboard.gdshaderinc"
#include "res://shaders/field_morph.gdshaderinc"
uniform float mat_alpha = 1.0;   // the NiMaterialProperty alpha (1 without a material)
// the alpha a kf sequence drives on the mesh's material (character_lit's seq_alpha, set on the glow twin by the same
// animation track): the glow pass reads the same NiMaterialProperty, so it follows the mesh; -1 = no sequence alpha
// only in the INSTANCE_PARAMS form (the twin of a mesh with an NiAlphaController, as character_lit's): an instance uniform
// takes a block of Godot's global shader-parameter buffer for every instance that declares it
// and the texture a sequence's flip evaluator picks on the base and the glow map (character_lit's seq_flip_base and
// seq_flip_glow, the same tracks), a layer of flip_base_tex / flip_glow_tex; -1 = the stored map
#ifdef INSTANCE_PARAMS
instance uniform float seq_alpha = -1.0;
// SetNodeAlpha's factor on the material alpha, as character_lit's (NodeFade: the glow pass reads the faded NiMaterialProperty)
instance uniform float node_alpha = 1.0;
// the traced form binds no array textures (bindless 2D only, engine fork bug 5: one blacks out the traced frame): it keeps the stored maps
#if !defined(BAKED_SKIN) && !defined(RT)
#define HAS_SEQ_FLIP
instance uniform float seq_flip_base = -1.0;
instance uniform float seq_flip_glow = -1.0;
uniform sampler2DArray flip_base_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray flip_glow_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform int flip_maps = 0;   // the flip arrays set: 1 base, 2 glow (ModelBuilder.SetSeqFlips)
#endif
#else
const float seq_alpha = -1.0;
const float node_alpha = 1.0;
const float seq_flip_base = -1.0;
const float seq_flip_glow = -1.0;
#endif
#define ALPHA_ANIM_TIME anim_time()
#include "res://shaders/ms2_alpha_anim.gdshaderinc"
// where the vertex alpha comes from: 0 none, 1 CUSTOM0 (field meshes), 2 COLOR (character meshes); vc_opacity: it is the opacity
uniform int vc_source = 0;
uniform bool vc_opacity = false;
#ifdef SEQ_UV
// Per-instance 2x3 texture transform rows driven by a playing KF sequence's NiTextureTransformController evaluators
// (ModelBuilder.SeqUvForm, ActorSeqEffects): bit 0 base, bit 1 glow, bit 2 detail. Overrides map_uv on raw UV/UV2 so
// static field_uv transforms are not applied twice. Zero extra varying slots and zero instance uniforms.
uniform vec3 seq_base_r0 = vec3(1.0, 0.0, 0.0);
uniform vec3 seq_base_r1 = vec3(0.0, 1.0, 0.0);
uniform vec3 seq_glow_r0 = vec3(1.0, 0.0, 0.0);
uniform vec3 seq_glow_r1 = vec3(0.0, 1.0, 0.0);
uniform vec3 seq_detail_r0 = vec3(1.0, 0.0, 0.0);
uniform vec3 seq_detail_r1 = vec3(0.0, 1.0, 0.0);
uniform int seq_uv_mask = 0;
vec2 seq_uv(vec2 uv, vec3 r0, vec3 r1) { return vec2(dot(r0, vec3(uv, 1.0)), dot(r1, vec3(uv, 1.0))); }
#endif

varying vec2 base_uv;
varying vec2 glow_uv;
varying vec3 world_pos;
varying float valpha;

void vertex() {
#ifdef BAKED_SKIN
	vec3 sv = VERTEX, sn = NORMAL, st = TANGENT, sb = BINORMAL;
	bake_skin(sv, sn, st, sb, BONE_INDICES, BONE_WEIGHTS);
	VERTEX = sv;
#endif
	if (morph_count > 0) {
		VERTEX = morph_vertex(VERTEX, CUSTOM1.xyz, CUSTOM2.xyz, CUSTOM3.xyz);
	}
	if (bb_mode >= 0) {
		VERTEX = (bb_matrix(MODEL_MATRIX, INV_VIEW_MATRIX) * vec4(VERTEX, 1.0)).xyz;
	}
	base_uv = map_uv(0, base_uv2 ? UV2 : UV);
	vec2 g_in = glow_uv_custom ? CUSTOM1.xy : glow_uv2 ? UV2 : UV;
	glow_uv = map_uv(2, g_in);
#ifdef SEQ_UV
	// CUSTOM1 is a vertex-stage input: the sequence transform (affine, so exact per vertex) is applied here
	if ((seq_uv_mask & 2) != 0) glow_uv = seq_uv(g_in, seq_glow_r0, seq_glow_r1);
#endif
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	valpha = vc_source == 1 ? CUSTOM0.a : vc_source == 2 ? COLOR.a : 1.0;
}

void fragment() {
#ifdef SEQ_UV
	vec2 b_uv = (seq_uv_mask & 1) != 0 ? seq_uv(base_uv2 ? UV2 : UV, seq_base_r0, seq_base_r1) : base_uv;
	vec2 g_uv = glow_uv;   // the sequence transform is applied in vertex()
	vec2 d_uv = (seq_uv_mask & 4) != 0 ? seq_uv(detail_uv2 ? UV2 : UV, seq_detail_r0, seq_detail_r1) : (detail_uv2 ? UV2 : UV);
#else
	vec2 b_uv = base_uv;
	vec2 g_uv = glow_uv;
	vec2 d_uv = detail_uv2 ? UV2 : UV;
#endif
#ifdef HAS_SEQ_FLIP
	float a = (!has_tex ? 1.0 : seq_flip_base >= 0.0 && (flip_maps & 1) != 0 ? flip_sample(flip_base_tex, 0, vec3(b_uv, seq_flip_base)).a : map_sample(base_tex, 0, b_uv).a)
		* (vc_opacity && vc_source != 0 ? valpha : (seq_alpha >= 0.0 ? seq_alpha : alpha_anim_count > 0 ? alpha_anim() : mat_alpha * node_alpha));
#else
	float a = (!has_tex ? 1.0 : map_sample(base_tex, 0, b_uv).a)
		* (vc_opacity && vc_source != 0 ? valpha : (seq_alpha >= 0.0 ? seq_alpha : alpha_anim_count > 0 ? alpha_anim() : mat_alpha * node_alpha));
#endif
	if (alpha_test && (alpha_clip.x > 0.5 && a > alpha_ref || alpha_clip.y > 0.5 && a < alpha_ref || alpha_clip.z > 0.5 && a == alpha_ref)) {
		discard;
	}
#if defined(NIGHT_GLOW)
	vec3 t = has_tex ? map_sample(base_tex, 0, b_uv).rgb : vec3(1.0);
	float g = clamp((night_glow.y < 0.0 ? 1.0 : smoothstep(night_glow.y, night_glow.z, max(max(t.r, t.g), t.b)))
		* night_glow.x * ms2_night_glow, 0.0, 1.0);
#elif defined(HAS_SEQ_FLIP)
	float g = chaos_glow ? 1.0 : seq_flip_glow >= 0.0 && (flip_maps & 2) != 0 ? flip_sample(flip_glow_tex, 2, vec3(g_uv, seq_flip_glow)).a : map_sample(glow_tex, 2, g_uv).a;
#else
	float g = chaos_glow ? 1.0 : map_sample(glow_tex, 2, g_uv).a;
#endif
	if (has_detail) {
		g *= map_sample(detail_tex, 4, d_uv).a;
	}
	// the height fog share as in field_lit (CalculateHeightFog: z > upper => 0, else z > lower linear, else density)
	float hf = ms2_hfog.z;
	if (world_pos.y > ms2_hfog.x) {
		hf = 0.0;
	} else if (world_pos.y > ms2_hfog.y) {
		hf = ms2_hfog.z * (1.0 - (world_pos.y - ms2_hfog.y) / (ms2_hfog.x - ms2_hfog.y));
	}
	ALBEDO = mix(vec3(g), ms2_hfog_color, hf);
#ifdef BLEND
	ALPHA = a;
#endif
}
