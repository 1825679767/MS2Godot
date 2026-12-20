// Character lighting after the client's MS2 character materials (MS2CharacterMaterial, MS2CharacterSkinMaterial,
// MS2CharacterHairMaterial), worked out from what the client's material code does:
//
// - Dye: where the NIF has a colour-control map (_C texture, shader map 0), the base colour is blended towards a mix
//   of three override colours: colour 0 where the control's red is high, colour 2 where it is low, plus colour 1 by
//   the green channel. The control's alpha is the blend weight. Skin parts get the player's skin colours as colours 0
//   and 2; items get their dye colours as 0, 1 and 2.
// - Diffuse: the sun term uses a squared half-lambert falloff instead of N.L, plus a rim term (a Fresnel-shaped edge
//   glow scaled by how much the normal faces away from the rim direction). The sun's own ambient colour fills
//   the part the sun leaves out.
// - Skin adds a reddish scatter band around the light's terminator (the "lambSkin" term).
// - Characters take the sun direction from the camera, not from the field's light (SetSunDirection, in fragment()):
//   the camera's flat direction and the camera direction both turned 30 degrees down about an axis that is not
//   unitised, so the light is not unit length and its down part shrinks as the camera looks down.
// - Normal map: a tangent-space normal (texture * 2 - 1) through the mesh's own tangent, binormal and normal.
// - Specular, for meshes with an enabled specular property: Blinn-Phong with the material glossiness as the power,
//   times the light's specular colour, the material specular colour and the gloss map. The cut-off tests the
//   half-lambert term, so it never drops to zero on the dark side. Hair averages that with an anisotropic term: its
//   tangent map gives a direction T in the surface plane and the highlight follows 1 - (T.H)^2.
// - Final: (emissive + scene ambient * material ambient + diffuse * material diffuse) * colour boost, not clamped,
//   times the dyed texture, plus the glow map (MS2StandardMaterial meshes, times GlowModifier), plus the specular; gamma
//   space, written as the gamma value, as field_lit.gdshader.
//
// light_form (ModelData.LightForm of the mesh's active material) picks one of three light forms:
// - 0, the character light above: material types 1-3 (MS2StandardMaterial::Init, ms2standardmaterial.cpp:1816-1851,
//   m_bCharacterLighting :1850).
// - 1, MS2Light: material type 0 (MS2StandardMaterial, MS2AlphaBoostMaterial, and MS2GlassMaterial, whose ctor at
//   @0x1427742c0, ms2glassmaterial.cpp:21-24 passes kTypeName "MS2StandardMaterial" to MS2StandardMaterial::Init, giving
//   m_eMaterialType = 0 and m_bCharacterLighting = false). HandleMS2Light (@0x1427503e0, ms2standardmaterial.cpp:858-1048)
//   gives it the "MS2Light" node (ms2materialnodelibrary.cpp:20, 316-328: N.L, the light's ambient into the diffuse by
//   1 - N.L) with the light's own world direction, not gakCharacterLightDirection; binds no view vector (the node's
//   default (0, 0, 0), so the half vector is the light vector), and no rim (FresnelBoost / FresnelExponent only for
//   types 1-3). The colour boost (HandleColorBoost, :652-662) and the dye (HandleCustomMaps, :667-676) are types 1-3
//   only too. MS2GlassMaterial adds the spherical environment map's gloss-modulated reflection to the specular and runs
//   CalculateDiffuseOnlyAlpha (@0x14275c3e0, ms2materialnodelibrary.cpp:1457-1524; HandleMS2FinalPixelOutputs @0x142774510,
//   ms2glassmaterial.cpp:48-82) to raise the opacity by the specular average before the alpha test.
// - 2, NiStandardMaterial: a mesh naming no material draws with the renderer's default, an NiStandardMaterial
//   (NiRenderer.cpp:49-54; NiGeometryConverter.cpp:599-606 and D3D11Renderer.cpp:4738-4740 apply it to a mesh with
//   none). Its light fragment (NiStandardMaterialNodeLibrary.cpp:2135-2504) adds per light LightDiffuse * max(0, N.L) *
//   Attenuate to the diffuse and LightAmbient * Attenuate to the ambient accumulator (:2476-2477), and the specular with
//   the view vector, H = normalize(L + V), cut where N.L <= 0 (:2480-2504). ComputeShadingCoefficients (:2824-2832):
//   emissive + material ambient * ambient accumulator (the ambient lights' too) + material diffuse * diffuse
//   accumulator, the specular as material specular * specular accumulator, not saturated. No dye, colour boost or rim.
//   The glow map is added unscaled (NiStandardMaterial::HandleGlowMap, NiStandardMaterial.cpp:4816-4824).
// No form is clamped: the MS2 and Gamebryo composites saturate nothing (as field_lit), the character PS neither, only the
// 8-bit write (captures/02000110_450_1650_4350_char).
// Under an own light pair (own_lights) forms 1 and 2 take that pair's direction (own_sun_dir) and no field light.
// alpha_boost: MS2AlphaBoostMaterial (ModelMesh.AlphaBoost, the swap @0x141569280, unit_141567000.cpp:853-865) multiplies
// the fogged colour by an opacity above 1 (its final node, ms2materialnodelibrary.cpp:839-846, after the fog,
// ms2standardmaterial.cpp:774-790), as the effect shader's.
// STILL-OPEN: NiStandardMaterial lights per vertex unless the mesh has a normal or parallax map or a shadow map
// (NiStandardMaterial.cpp:648-666); form 2 lights per pixel.
// The skin decal (a worn makeup item, EquipApplier.ApplySkinDecal) is the decal branch of HandleColorOverride
// (@0x14274d9c0, ms2standardmaterial.cpp:113-158) after the dye: decal_tex (custom map 01, clamped) sampled at the mesh UV
// moved by decal_transform (TexCoordTransform2D, ms2materialnodelibrary.cpp:4133-4192: x, y, angle in radians, scale),
// on a tinted item recoloured by its own channels (custom map 02, the same file; DecalColorOverride, :4036-4132, where its
// alpha is above 0), then laid over by its alpha (AlphaBlendColors, :370). The chaos hair material (type 3) skips it.
shader_type spatial;
#include "res://shaders/ms2_lights.gdshaderinc"
#include "res://shaders/ms2_fog.gdshaderinc"
#include "res://shaders/field_billboard.gdshaderinc"
#ifdef BAKED_SKIN
#include "res://shaders/ms2_bake_skin.gdshaderinc"
#endif
// The render mode below is the opaque one. ModelBuilder.CharacterShader replaces that line with the mesh's own: its blend
// (ModelMesh.Blend: blend_mix, blend_add, or blend_premul_alpha with ALPHA 0 for ONE / ONE), its z write and z test
// (NiZBufferProperty, NiDX9RenderState::ApplyZBuffer, NiDX9RenderState.cpp:626-647) and its culling (NiStencilProperty draw
// mode, ModelMesh.Cull), and defines BLEND (blended) and ONE (ONE / ONE) above it.
// The traced form (RT) is not unshaded: the path tracer lights its albedo (the camera-term split in fragment())
#ifndef RT
render_mode unshaded;
#endif
render_mode cull_back;

global uniform vec3 ms2_ambient;       // scene ambient light colour * dimmer
global uniform vec3 ms2_sun_color;     // directional light diffuse colour * dimmer
global uniform vec3 ms2_sun_ambient;   // directional light ambient colour * dimmer
global uniform vec3 ms2_sun_specular;  // directional light specular colour * dimmer
global uniform vec3 ms2_sun_dir;       // world direction the light travels (the standard form's light, as field_lit)
global uniform vec3 ms2_hfog_color;    // height fog colour (gamma space), as field_lit
global uniform vec3 ms2_hfog;          // height fog: upper height, lower height, density (0 = none)
global uniform vec3 ms2_env_tone;      // day/night cycle tone for untinted env reflections (1 with the option off), as field_lit

// Godot gives every instance whose materials declare an instance uniform a block of the global shader-parameter buffer
// (about 4096 blocks), set or not, and past the end applies none of its values. So only the INSTANCE_PARAMS form declares
// them (ModelBuilder.InstanceForm: a mesh while something sets one); the default form reads the same defaults as constants.
#ifdef INSTANCE_PARAMS
// An instance lit by its own light pair instead of the field's lights (the game menu portrait: UIPortrait::vfunc_14
// attaches a directional and an ambient light to the copy it renders). With own_lights 0, the default, nothing changes.
// own_sun_dir is the world direction that pair's directional light travels (forms 1 and 2; form 0 takes the camera's).
instance uniform float own_lights = 0.0;
instance uniform vec3 own_sun_dir = vec3(0.0, -1.0, 0.0);
instance uniform float node_alpha = 1.0;   // SetNodeAlpha's factor on the material alpha (NodeFade)
instance uniform vec3 own_ambient = vec3(0.0);
instance uniform vec3 own_sun_color = vec3(0.0);
instance uniform vec3 own_sun_ambient = vec3(0.0);
instance uniform vec3 own_sun_specular = vec3(0.0);
// A chaoslight effect's top layer on this mesh (ChaosLightEffectLayer: the ChaosLightColor, ChaosFresnelBoost,
// ChaosFresnelExponent and ChaosDimmer extra data of the chaos material). With chaos_on 0, the default, nothing changes.
instance uniform float chaos_on = 0.0;
instance uniform vec3 chaos_color = vec3(0.0);
instance uniform float chaos_boost = 0.0;
instance uniform float chaos_exponent = 1.0;
instance uniform float chaos_dimmer = 1.0;
// The material alpha a playing kf sequence's NiAlphaController evaluator gives (KfAnimation.MaterialAlpha, an animation
// track of ModelBuilder.BuildAnimation), written over the stored alpha as NiAlphaController::Update does with
// NiMaterialProperty::SetAlpha; it stays after the sequence ends, as the property keeps the last value. Below 0, the
// default, no sequence has set it and the stored alpha draws.
instance uniform float seq_alpha = -1.0;
// The texture a playing kf sequence's NiFlipController evaluator picks on the base and the glow map (KfAnimation.TextureFlip,
// animation tracks of ModelBuilder.BuildAnimation): the layer of flip_base_tex / flip_glow_tex, the controller's sources in
// order, set as NiFlipController::UpdateValue sets the map's texture; it stays after the sequence ends. Below 0, the
// default, no sequence has set it and the nif's stored map draws.
// Only in the INSTANCE_PARAMS form and not in the BAKED_SKIN one: its bake_a/b/t take the last of the 16 instance uniforms a
// shader may declare (MAX_INSTANCE_UNIFORM_INDICES), and no baked npc mesh has a flip a sequence drives (KfTextureFlipSweepTests);
// keeping flip_base_tex / flip_glow_tex / flip_maps inside this guard also avoids extra sampler bindings on default and BAKED_SKIN forms.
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
const float own_lights = 0.0;
const vec3 own_sun_dir = vec3(0.0, -1.0, 0.0);
const float node_alpha = 1.0;
const vec3 own_ambient = vec3(0.0);
const vec3 own_sun_color = vec3(0.0);
const vec3 own_sun_ambient = vec3(0.0);
const vec3 own_sun_specular = vec3(0.0);
const float chaos_on = 0.0;
const vec3 chaos_color = vec3(0.0);
const float chaos_boost = 0.0;
const float chaos_exponent = 1.0;
const float chaos_dimmer = 1.0;
const float seq_alpha = -1.0;
const float seq_flip_base = -1.0;
const float seq_flip_glow = -1.0;
#endif

uniform sampler2D base_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D ctrl_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_tex = false;
uniform bool has_ctrl = false;
uniform vec3 color0 = vec3(1.0, 0.0, 0.0);
uniform vec3 color1 = vec3(0.0, 1.0, 0.0);
uniform vec3 color2 = vec3(0.0, 0.0, 1.0);
uniform sampler2D decal_tex : filter_linear_mipmap, repeat_disable;
uniform bool has_decal = false;
uniform vec4 decal_transform = vec4(0.0, 0.0, 0.0, 1.0);   // x, y, angle, scale (DecalMapTransform)
uniform bool decal_tint = false;
uniform vec3 decal_color0 = vec3(0.0);
uniform vec3 decal_color1 = vec3(0.0);
uniform vec3 decal_color2 = vec3(0.0);
uniform vec3 mat_ambient = vec3(1.0);
uniform vec3 mat_diffuse = vec3(1.0);
uniform vec3 emissive = vec3(0.0);
uniform float color_boost = 1.0;
uniform float fresnel_boost = 5.0;
uniform float fresnel_exponent = 4.0;
uniform bool skin = false;
uniform vec3 sss_color = vec3(1.0, 0.2, 0.2);   // client defaults (rim light settings)
uniform float sss_power = 1.0;
uniform float light_pitch_deg = 30.0;
uniform int light_form = 0;   // 0 character light, 1 MS2Light, 2 NiStandardMaterial (header)
uniform bool alpha_boost = false;   // MS2AlphaBoostMaterial (header)
// the client's fog-off subtrees (ModelMesh.NoFog: a "nofog" tag, flag 0x400 or an additive alpha property; FUN_141567b60
// @0x141567b60): no depth fog. The height fog keeps its own switch.
uniform bool no_fog = false;
// NiStandardMaterial::GenerateDescriptor's HEIGHTFOG (NiStandardMaterial.cpp:687-697): off when the mesh's own alpha
// property has dest blend ONE, blending on or not (ModelBuilder sets it; the effects' height_fog is the same rule)
uniform bool height_fog = true;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D gloss_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D hair_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_normal = false;
uniform bool has_gloss = false;
uniform bool has_hair = false;
uniform bool specular_on = false;
uniform vec3 mat_specular = vec3(0.0);
uniform float spec_power = 1.0;
uniform sampler2D glow_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_glow = false;
uniform float glow_scale = 1.0;
uniform sampler2D env_tex : filter_linear_mipmap, repeat_disable;
uniform bool has_env = false;
uniform vec3 env_u = vec3(1.0, 0.0, 0.0);
uniform vec3 env_v = vec3(0.0, 1.0, 0.0);
uniform bool glass = false;   // MS2GlassMaterial (ms2glassmaterial.cpp:48-82, CalculateDiffuseOnlyAlpha)
uniform bool alpha_test = false;
uniform float mat_alpha = 1.0;   // the NiMaterialProperty alpha (1 without a material)
// The MAP_UV form (ModelBuilder.CharacterForm: a mesh with a detail map, or a texture transform or running uv controller on
// its base, glow or detail map): the base and glow maps drawn through their NiTextureTransform and uv controllers (field_uv,
// as the field shaders draw them), and the detail map NiStandardMaterial::HandlePreLightTextureApplication applies after the
// base map (see fragment()). The controllers run on the scene time (frozen_time stays -1: an actor is dynamic), and the
// alpha controller with them, as before.
#ifdef MAP_UV
#include "res://shaders/field_uv.gdshaderinc"
#define ALPHA_ANIM_TIME anim_time()
uniform sampler2D detail_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_detail = false;
uniform bool detail_opacity = false;
uniform bool detail_uv2 = false;
varying vec2 base_uv;
varying vec2 glow_uv;
varying vec2 detail_uv;
#define BASE_UV base_uv
#define GLOW_UV glow_uv
#else
#define BASE_UV UV
#define GLOW_UV UV
// a form without MAP_UV draws no map transform, clamped map whose uv leaves 0..1, nor map with a NEAREST or BILERP filter
// mode (ModelBuilder.MapUv)
vec4 map_sample(sampler2D s, int m, vec2 uv) {
	return texture(s, uv);
}
vec4 flip_sample(sampler2DArray s, int m, vec3 uv) {
	return texture(s, uv);
}
vec4 filter_sample(sampler2D s, int m, vec2 uv) {
	return texture(s, uv);
}
#endif
#include "res://shaders/ms2_alpha_anim.gdshaderinc"
// the terms the vertex colour (COLOR) stands in for (ModelMesh.VertexColors), and LIGHTING_E (ModelMesh.LightingE)
uniform bool vc_emissive = false;
uniform bool vc_diffuse = false;
uniform bool vc_ambient = false;
uniform bool vc_opacity = false;
uniform bool lighting_e = false;
uniform float alpha_ref = 0.5;
// clip above / below / equal to alpha_ref (SCM_DEF_ALPHA_TEST_FUNC, D3D11ShaderConstantMap.cpp:3630-3687)
uniform vec3 alpha_clip = vec3(0.0, 1.0, 0.0);
#ifdef SEQ_UV
// Per-instance 2x3 texture transform rows driven by a playing KF sequence's NiTextureTransformController evaluators
// (ModelBuilder.SeqUvForm, ActorSeqEffects): bit 0 base, bit 1 glow, bit 2 normal, bit 3 gloss, bit 4 detail.
// Evaluated in fragment() so this form adds zero varying slots and zero instance uniforms, and composes cleanly
// with MAP_UV (falling back to BASE_UV / GLOW_UV / detail_uv when a map's bit is 0).
uniform vec3 seq_base_r0 = vec3(1.0, 0.0, 0.0);
uniform vec3 seq_base_r1 = vec3(0.0, 1.0, 0.0);
uniform vec3 seq_glow_r0 = vec3(1.0, 0.0, 0.0);
uniform vec3 seq_glow_r1 = vec3(0.0, 1.0, 0.0);
uniform vec3 seq_normal_r0 = vec3(1.0, 0.0, 0.0);
uniform vec3 seq_normal_r1 = vec3(0.0, 1.0, 0.0);
uniform vec3 seq_gloss_r0 = vec3(1.0, 0.0, 0.0);
uniform vec3 seq_gloss_r1 = vec3(0.0, 1.0, 0.0);
uniform vec3 seq_detail_r0 = vec3(1.0, 0.0, 0.0);
uniform vec3 seq_detail_r1 = vec3(0.0, 1.0, 0.0);
uniform int seq_uv_mask = 0;
vec2 seq_uv(vec2 uv, vec3 r0, vec3 r1) { return vec2(dot(r0, vec3(uv, 1.0)), dot(r1, vec3(uv, 1.0))); }
#endif

varying vec3 world_normal;
varying vec3 world_pos;
varying vec3 world_tangent;
varying vec3 world_binormal;

void vertex() {
#ifdef BAKED_SKIN
	// a baked model (AnimBake): the pose comes from its texture, not from a skeleton
	vec3 sv = VERTEX, sn = NORMAL, st = TANGENT, sb = BINORMAL;
	bake_skin(sv, sn, st, sb, BONE_INDICES, BONE_WEIGHTS);
	VERTEX = sv; NORMAL = sn; TANGENT = st; BINORMAL = sb;
#endif
	// a mesh under an NiBillboardNode (a drop's icon and orb planes) turns to the camera before it is placed
	if (bb_mode >= 0) {
		mat4 f = bb_matrix(MODEL_MATRIX, MAIN_CAM_INV_VIEW_MATRIX);
		VERTEX = (f * vec4(VERTEX, 1.0)).xyz;
		NORMAL = normalize(mat3(f) * NORMAL);
		TANGENT = normalize(mat3(f) * TANGENT);
		BINORMAL = normalize(mat3(f) * BINORMAL);
	}
	world_normal = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
	world_tangent = (MODEL_MATRIX * vec4(TANGENT, 0.0)).xyz;
	world_binormal = (MODEL_MATRIX * vec4(BINORMAL, 0.0)).xyz;
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	fog_share = no_fog ? 0.0 : ms2_fog_share(VIEW_MATRIX, world_pos, CAMERA_VISIBLE_LAYERS);
#ifdef MAP_UV
	// map indices as field_uv's: 0 base, 2 glow, 4 detail (the detail map on its own uv set, NifModel TexMap.UvSet)
	base_uv = map_uv(0, UV);
	glow_uv = map_uv(2, UV);
	detail_uv = map_uv(4, detail_uv2 ? UV2 : UV);
#endif
}

// One light's specular intensity: Blinn-Phong with the material glossiness as the power, cut where the light's half-lambert
// term is 0; hair averages it with the anisotropic term of its tangent ht (1 - (T.H)^2).
float spec_term(vec3 l, vec3 n, vec3 v, vec3 ht, float hl) {
	vec3 h = normalize(l + v);
	float s = pow(max(1e-5, dot(n, h)), spec_power);
	if (has_hair) {
		float th = dot(ht, h);
		s = 0.5 * (s + pow(max(1e-5, 1.0 - th * th), spec_power));
	}
	return hl <= 0.0 ? 0.0 : s;
}

// MS2Light's specular with no view vector: the half vector is the light vector, so N.H is N.L; cut where N.L <= 0.
float std_spec(float ndl) {
	return ndl > 0.0 ? pow(max(1e-5, ndl), spec_power) : 0.0;
}

// NiStandardMaterial's specular: H = normalize(L + V), cut where N.L <= 0 (NiStandardMaterialNodeLibrary.cpp:2480-2504).
float ni_spec(vec3 l, vec3 n, vec3 v) {
	return dot(n, l) > 0.0 ? pow(max(1e-5, dot(n, normalize(l + v))), spec_power) : 0.0;
}


// One field light (rows r0-r5) through the character light's fragment, as the sun's (MS2CharacterLight,
// ms2materialnodelibrary.cpp:1336-1440): see the loop's comment in fragment().
void ms2_char_light(vec3 p, vec3 n, vec3 v, vec3 ht, float rim, vec4 r0, vec4 r1, vec4 r2, vec4 r3, vec4 r4, vec4 r5,
		inout vec3 diffuse, inout vec3 spec_light) {
	vec3 pl;
	float att = ms2_light_at(p, r0, r1, r2, r3, r4, r5, pl);
	float hl = pow(0.5 * dot(pl, n) + 0.5, 2.0);
	float li = hl + rim;
	diffuse += r1.rgb * (li * att) + r2.rgb * (1.0 - li);
	if (skin) {
		float pndl = dot(pl, n);
		diffuse += r1.rgb * sss_color * (max(0.0, smoothstep(-sss_power, 1.0, pndl) - smoothstep(0.0, 1.0, pndl)) * att);
	}
	if (specular_on) {
		spec_light += r3.rgb * (spec_term(pl, n, v, ht, hl) * att);
	}
}

// One field light (rows r0-r5) through MS2Light or NiStandardMaterial (nis), as the sun's.
void ms2_std_light(vec3 p, vec3 n, vec3 v, bool nis, vec4 r0, vec4 r1, vec4 r2, vec4 r3, vec4 r4, vec4 r5,
		inout vec3 diffuse, inout vec3 ambient, inout vec3 spec_light) {
	vec3 pl;
	float att = ms2_light_at(p, r0, r1, r2, r3, r4, r5, pl);
	float pndl = dot(pl, n);
	float pi0 = max(pndl, 0.0);
	diffuse += r1.rgb * (pi0 * att);
	if (nis) {
		ambient += r2.rgb * att;
	} else {
		diffuse += r2.rgb * (1.0 - pi0);
	}
	if (specular_on) {
		spec_light += r3.rgb * ((nis ? ni_spec(pl, n, v) : std_spec(pndl)) * att);
	}
}

// The field's lights, each as ms2_char_light, up to ms2_light_count (ms2_lights.gdshaderinc: one call per light).
void ms2_char_lights(vec3 p, vec3 n, vec3 v, vec3 ht, float rim, inout vec3 diffuse, inout vec3 spec_light) {
	int count = int(ms2_light_count);
	if (count < 1) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l0_0, ms2_l0_1, ms2_l0_2, ms2_l0_3, ms2_l0_4, ms2_l0_5, diffuse, spec_light);
	if (count < 2) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l1_0, ms2_l1_1, ms2_l1_2, ms2_l1_3, ms2_l1_4, ms2_l1_5, diffuse, spec_light);
	if (count < 3) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l2_0, ms2_l2_1, ms2_l2_2, ms2_l2_3, ms2_l2_4, ms2_l2_5, diffuse, spec_light);
	if (count < 4) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l3_0, ms2_l3_1, ms2_l3_2, ms2_l3_3, ms2_l3_4, ms2_l3_5, diffuse, spec_light);
	if (count < 5) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l4_0, ms2_l4_1, ms2_l4_2, ms2_l4_3, ms2_l4_4, ms2_l4_5, diffuse, spec_light);
	if (count < 6) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l5_0, ms2_l5_1, ms2_l5_2, ms2_l5_3, ms2_l5_4, ms2_l5_5, diffuse, spec_light);
	if (count < 7) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l6_0, ms2_l6_1, ms2_l6_2, ms2_l6_3, ms2_l6_4, ms2_l6_5, diffuse, spec_light);
	if (count < 8) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l7_0, ms2_l7_1, ms2_l7_2, ms2_l7_3, ms2_l7_4, ms2_l7_5, diffuse, spec_light);
	if (count < 9) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l8_0, ms2_l8_1, ms2_l8_2, ms2_l8_3, ms2_l8_4, ms2_l8_5, diffuse, spec_light);
	if (count < 10) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l9_0, ms2_l9_1, ms2_l9_2, ms2_l9_3, ms2_l9_4, ms2_l9_5, diffuse, spec_light);
	if (count < 11) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l10_0, ms2_l10_1, ms2_l10_2, ms2_l10_3, ms2_l10_4, ms2_l10_5, diffuse, spec_light);
	if (count < 12) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l11_0, ms2_l11_1, ms2_l11_2, ms2_l11_3, ms2_l11_4, ms2_l11_5, diffuse, spec_light);
	if (count < 13) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l12_0, ms2_l12_1, ms2_l12_2, ms2_l12_3, ms2_l12_4, ms2_l12_5, diffuse, spec_light);
	if (count < 14) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l13_0, ms2_l13_1, ms2_l13_2, ms2_l13_3, ms2_l13_4, ms2_l13_5, diffuse, spec_light);
	if (count < 15) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l14_0, ms2_l14_1, ms2_l14_2, ms2_l14_3, ms2_l14_4, ms2_l14_5, diffuse, spec_light);
	if (count < 16) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l15_0, ms2_l15_1, ms2_l15_2, ms2_l15_3, ms2_l15_4, ms2_l15_5, diffuse, spec_light);
	if (count < 17) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l16_0, ms2_l16_1, ms2_l16_2, ms2_l16_3, ms2_l16_4, ms2_l16_5, diffuse, spec_light);
	if (count < 18) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l17_0, ms2_l17_1, ms2_l17_2, ms2_l17_3, ms2_l17_4, ms2_l17_5, diffuse, spec_light);
	if (count < 19) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l18_0, ms2_l18_1, ms2_l18_2, ms2_l18_3, ms2_l18_4, ms2_l18_5, diffuse, spec_light);
	if (count < 20) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l19_0, ms2_l19_1, ms2_l19_2, ms2_l19_3, ms2_l19_4, ms2_l19_5, diffuse, spec_light);
	if (count < 21) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l20_0, ms2_l20_1, ms2_l20_2, ms2_l20_3, ms2_l20_4, ms2_l20_5, diffuse, spec_light);
	if (count < 22) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l21_0, ms2_l21_1, ms2_l21_2, ms2_l21_3, ms2_l21_4, ms2_l21_5, diffuse, spec_light);
	if (count < 23) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l22_0, ms2_l22_1, ms2_l22_2, ms2_l22_3, ms2_l22_4, ms2_l22_5, diffuse, spec_light);
	if (count < 24) { return; }
	ms2_char_light(p, n, v, ht, rim, ms2_l23_0, ms2_l23_1, ms2_l23_2, ms2_l23_3, ms2_l23_4, ms2_l23_5, diffuse, spec_light);
}

// The field's lights, each as ms2_std_light, up to ms2_light_count.
void ms2_std_lights(vec3 p, vec3 n, vec3 v, bool nis, inout vec3 diffuse, inout vec3 ambient, inout vec3 spec_light) {
	int count = int(ms2_light_count);
	if (count < 1) { return; }
	ms2_std_light(p, n, v, nis, ms2_l0_0, ms2_l0_1, ms2_l0_2, ms2_l0_3, ms2_l0_4, ms2_l0_5, diffuse, ambient, spec_light);
	if (count < 2) { return; }
	ms2_std_light(p, n, v, nis, ms2_l1_0, ms2_l1_1, ms2_l1_2, ms2_l1_3, ms2_l1_4, ms2_l1_5, diffuse, ambient, spec_light);
	if (count < 3) { return; }
	ms2_std_light(p, n, v, nis, ms2_l2_0, ms2_l2_1, ms2_l2_2, ms2_l2_3, ms2_l2_4, ms2_l2_5, diffuse, ambient, spec_light);
	if (count < 4) { return; }
	ms2_std_light(p, n, v, nis, ms2_l3_0, ms2_l3_1, ms2_l3_2, ms2_l3_3, ms2_l3_4, ms2_l3_5, diffuse, ambient, spec_light);
	if (count < 5) { return; }
	ms2_std_light(p, n, v, nis, ms2_l4_0, ms2_l4_1, ms2_l4_2, ms2_l4_3, ms2_l4_4, ms2_l4_5, diffuse, ambient, spec_light);
	if (count < 6) { return; }
	ms2_std_light(p, n, v, nis, ms2_l5_0, ms2_l5_1, ms2_l5_2, ms2_l5_3, ms2_l5_4, ms2_l5_5, diffuse, ambient, spec_light);
	if (count < 7) { return; }
	ms2_std_light(p, n, v, nis, ms2_l6_0, ms2_l6_1, ms2_l6_2, ms2_l6_3, ms2_l6_4, ms2_l6_5, diffuse, ambient, spec_light);
	if (count < 8) { return; }
	ms2_std_light(p, n, v, nis, ms2_l7_0, ms2_l7_1, ms2_l7_2, ms2_l7_3, ms2_l7_4, ms2_l7_5, diffuse, ambient, spec_light);
	if (count < 9) { return; }
	ms2_std_light(p, n, v, nis, ms2_l8_0, ms2_l8_1, ms2_l8_2, ms2_l8_3, ms2_l8_4, ms2_l8_5, diffuse, ambient, spec_light);
	if (count < 10) { return; }
	ms2_std_light(p, n, v, nis, ms2_l9_0, ms2_l9_1, ms2_l9_2, ms2_l9_3, ms2_l9_4, ms2_l9_5, diffuse, ambient, spec_light);
	if (count < 11) { return; }
	ms2_std_light(p, n, v, nis, ms2_l10_0, ms2_l10_1, ms2_l10_2, ms2_l10_3, ms2_l10_4, ms2_l10_5, diffuse, ambient, spec_light);
	if (count < 12) { return; }
	ms2_std_light(p, n, v, nis, ms2_l11_0, ms2_l11_1, ms2_l11_2, ms2_l11_3, ms2_l11_4, ms2_l11_5, diffuse, ambient, spec_light);
	if (count < 13) { return; }
	ms2_std_light(p, n, v, nis, ms2_l12_0, ms2_l12_1, ms2_l12_2, ms2_l12_3, ms2_l12_4, ms2_l12_5, diffuse, ambient, spec_light);
	if (count < 14) { return; }
	ms2_std_light(p, n, v, nis, ms2_l13_0, ms2_l13_1, ms2_l13_2, ms2_l13_3, ms2_l13_4, ms2_l13_5, diffuse, ambient, spec_light);
	if (count < 15) { return; }
	ms2_std_light(p, n, v, nis, ms2_l14_0, ms2_l14_1, ms2_l14_2, ms2_l14_3, ms2_l14_4, ms2_l14_5, diffuse, ambient, spec_light);
	if (count < 16) { return; }
	ms2_std_light(p, n, v, nis, ms2_l15_0, ms2_l15_1, ms2_l15_2, ms2_l15_3, ms2_l15_4, ms2_l15_5, diffuse, ambient, spec_light);
	if (count < 17) { return; }
	ms2_std_light(p, n, v, nis, ms2_l16_0, ms2_l16_1, ms2_l16_2, ms2_l16_3, ms2_l16_4, ms2_l16_5, diffuse, ambient, spec_light);
	if (count < 18) { return; }
	ms2_std_light(p, n, v, nis, ms2_l17_0, ms2_l17_1, ms2_l17_2, ms2_l17_3, ms2_l17_4, ms2_l17_5, diffuse, ambient, spec_light);
	if (count < 19) { return; }
	ms2_std_light(p, n, v, nis, ms2_l18_0, ms2_l18_1, ms2_l18_2, ms2_l18_3, ms2_l18_4, ms2_l18_5, diffuse, ambient, spec_light);
	if (count < 20) { return; }
	ms2_std_light(p, n, v, nis, ms2_l19_0, ms2_l19_1, ms2_l19_2, ms2_l19_3, ms2_l19_4, ms2_l19_5, diffuse, ambient, spec_light);
	if (count < 21) { return; }
	ms2_std_light(p, n, v, nis, ms2_l20_0, ms2_l20_1, ms2_l20_2, ms2_l20_3, ms2_l20_4, ms2_l20_5, diffuse, ambient, spec_light);
	if (count < 22) { return; }
	ms2_std_light(p, n, v, nis, ms2_l21_0, ms2_l21_1, ms2_l21_2, ms2_l21_3, ms2_l21_4, ms2_l21_5, diffuse, ambient, spec_light);
	if (count < 23) { return; }
	ms2_std_light(p, n, v, nis, ms2_l22_0, ms2_l22_1, ms2_l22_2, ms2_l22_3, ms2_l22_4, ms2_l22_5, diffuse, ambient, spec_light);
	if (count < 24) { return; }
	ms2_std_light(p, n, v, nis, ms2_l23_0, ms2_l23_1, ms2_l23_2, ms2_l23_3, ms2_l23_4, ms2_l23_5, diffuse, ambient, spec_light);
}

#ifdef RT
// The path tracer's inputs are linear: the colours here are the client's gamma values (sRGB decode)
vec3 ms2_rt_lin(vec3 c) {
	c = max(c, vec3(0.0));
	return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
}
#endif

void fragment() {
#ifdef SEQ_UV
	vec2 b_uv = (seq_uv_mask & 1) != 0 ? seq_uv(UV, seq_base_r0, seq_base_r1) : BASE_UV;
	vec2 g_uv = (seq_uv_mask & 2) != 0 ? seq_uv(UV, seq_glow_r0, seq_glow_r1) : GLOW_UV;
	vec2 n_uv = (seq_uv_mask & 4) != 0 ? seq_uv(UV, seq_normal_r0, seq_normal_r1) : UV;
	vec2 gl_uv = (seq_uv_mask & 8) != 0 ? seq_uv(UV, seq_gloss_r0, seq_gloss_r1) : UV;
#else
	vec2 b_uv = BASE_UV;
	vec2 g_uv = GLOW_UV;
	vec2 n_uv = UV;
	vec2 gl_uv = UV;
#endif
#ifdef HAS_SEQ_FLIP
	vec4 t = !has_tex ? vec4(1.0) : seq_flip_base >= 0.0 && (flip_maps & 1) != 0 ? flip_sample(flip_base_tex, 0, vec3(b_uv, seq_flip_base)) : map_sample(base_tex, 0, b_uv);
#else
	vec4 t = !has_tex ? vec4(1.0) : map_sample(base_tex, 0, b_uv);
#endif
#ifdef MAP_UV
	// NiStandardMaterial::HandlePreLightTextureApplication (NiStandardMaterial.cpp:5469-5560) applies the detail map after the
	// base map: the colour times twice the detail colour (HandleDetailMap, :4765-4774); an MS2StandardMaterial of any type also
	// multiplies the opacity by the detail alpha (MS2StandardMaterial::HandleDetailMap, ms2standardmaterial.cpp:681-694, the
	// opacity at :342-343), as field_lit's. A detail map without a base map works on white.
	if (has_detail) {
#ifdef SEQ_UV
		vec2 d_uv = (seq_uv_mask & 16) != 0 ? seq_uv(detail_uv2 ? UV2 : UV, seq_detail_r0, seq_detail_r1) : detail_uv;
#else
		vec2 d_uv = detail_uv;
#endif
		vec4 dt = map_sample(detail_tex, 4, d_uv);
		t.rgb *= dt.rgb * 2.0;
		if (detail_opacity) {
			t.a *= dt.a;
		}
	}
#endif
	// The opacity (ModelMesh.Opacity): the material alpha, or the NiAlphaController's value in its place, or the vertex alpha
	// where the vertex colour is the term the opacity is split from (NiStandardMaterial.cpp:4436-4450), times the base map's
	// alpha (HandleBaseMap, :4503-4525). The alpha test runs on it (HandleAlphaTest after HandleMS2FinalPixelOutputs,
	// ms2standardmaterial.cpp:786), as field_lit's.
	// SetNodeAlpha (NodeFade) scales the material alpha of the meshes without an alpha controller (alphaanimation.cpp:478-545).
	// A sequence's alpha (seq_alpha) goes through the same controller, so it takes the place of both.
	float a = t.a * (vc_opacity ? COLOR.a : (seq_alpha >= 0.0 ? seq_alpha : alpha_anim_count > 0 ? alpha_anim() : mat_alpha * node_alpha));
	if (!glass && alpha_test && (alpha_clip.x > 0.5 && a > alpha_ref || alpha_clip.y > 0.5 && a < alpha_ref || alpha_clip.z > 0.5 && a == alpha_ref)) {
		discard;
	}
	if (has_ctrl && light_form == 0) {
		vec4 c = filter_sample(ctrl_tex, 7, UV);
		vec3 dye = color0 * c.r + color1 * c.g + color2 * (1.0 - c.r);
		t.rgb = mix(t.rgb, dye, c.a);
	}
	if (has_decal && decal_transform.w != 0.0) {
		vec2 d = UV - 0.5 - decal_transform.xy;
		d.x *= 2.0;
		float ds = sin(-decal_transform.z);
		float dc = cos(-decal_transform.z);
		vec2 duv = vec2(dc * d.x - ds * d.y, ds * d.x + dc * d.y) / decal_transform.w + 0.5;
		vec4 dt = texture(decal_tex, duv);
		vec3 drgb = dt.rgb;
		if (decal_tint && dt.a > 0.0) {
			drgb = decal_color0 * dt.r + decal_color1 * dt.g + decal_color2 * (1.0 - dt.r);
		}
		t.rgb = mix(t.rgb, drgb, dt.a);
	}

	vec3 n = normalize(world_normal);
	vec3 tg = normalize(world_tangent);
	vec3 bn = normalize(world_binormal);
	if (has_normal) {
		vec3 m = filter_sample(normal_tex, 5, n_uv).rgb * 2.0 - 1.0;
		n = normalize(tg * m.x + bn * m.y + n * m.z);
	}
	vec3 cam_pos = INV_VIEW_MATRIX[3].xyz;
#ifdef RT
	// traced: the view vector is the ray's (VIEW, view space), so a reflection or bounce hit sees the character as from
	// where the ray came; at a camera ray it is the raster one
	vec3 v = normalize(mat3(INV_VIEW_MATRIX) * VIEW);
#else
	vec3 v = normalize(cam_pos - world_pos);
#endif

	// gakCharacterLightDirection and gakRimLightDirection from the camera direction (SetSunDirection @0x14107b050,
	// unit_14107ac30_tcreatecharinfo.cpp:262-281): the flat direction and the camera direction, both turned down by
	// s_fPitch about up x dir, an axis of length h that is not unitised, so neither result is unit length. In closed
	// form, with h the camera direction's horizontal length and dz its up part: light = cos * flat - sin * h * up, rim =
	// cos * dir + sin * (h * dz * flat - h * h * up). s_fYaw is 0 (only the rim light dialog sets it). Y up here.
	// The client unitises kFlat with efd::Point3::UnitizeVector (Point3_Win32.inl:255-259), a table worth 7 bits, so its
	// light is up to 1/128 longer or shorter than this exact normalize (0.1-0.2% in the captures: under 1 LSB here); the
	// rim takes no unitise and matches exactly. A camera looking straight down (h = 0): UnitizeVector turns the zero kFlat
	// into zero, so the client's light is 0 (a flat half-lambert of 0.25), where the bias below picks +x. No camera mode
	// reaches |h| < 1e-5.
	vec3 up = vec3(0.0, 1.0, 0.0);
	vec3 fwd = -INV_VIEW_MATRIX[2].xyz;
#ifdef RT
	// the camera-locked light and rim follow the ray at a hit that is not the camera's (v is not the camera's)
	if (dot(normalize(world_pos - cam_pos), v) > -0.99999) {
		fwd = -v;
	}
#endif
	float h = length(fwd.xz);
	vec3 flat_dir = normalize(vec3(fwd.x, 0.0, fwd.z) + vec3(1e-5, 0.0, 0.0));
	float tilt = radians(light_pitch_deg);
	vec3 light_dir = flat_dir * cos(tilt) - up * (sin(tilt) * h);
	vec3 rim_dir = fwd * cos(tilt) + (flat_dir * (h * fwd.y) - up * (h * h)) * sin(tilt);
	bool own = own_lights > 0.5;
	bool chr = light_form == 0;
	bool nis = light_form == 2;
	vec3 sun_color = own ? own_sun_color : ms2_sun_color;
	vec3 sun_ambient = own ? own_sun_ambient : ms2_sun_ambient;
	vec3 sun_specular = own ? own_sun_specular : ms2_sun_specular;
	// the ambient accumulator: the ambient lights' colour (NiStandardMaterial adds its lights' ambient here too)
	vec3 ambient = own ? own_ambient : ms2_ambient;
	vec3 diffuse;
	vec3 spec_light = vec3(0.0);
#ifdef RT
	float chr_i = 0.0;   // the character light's intensity (the share of the sun's ambient it leaves)
#endif
	if (chr) {
		vec3 l = -light_dir;
		float half_lambert = pow(0.5 * dot(l, n) + 0.5, 2.0);
		float fresnel = fresnel_boost * pow(1.0 - abs(dot(n, v)), fresnel_exponent);
		float rim = max(0.0, -dot(rim_dir, n)) * fresnel;
		float intensity = half_lambert + rim;
		diffuse = sun_color * intensity + sun_ambient * (1.0 - intensity);
#ifdef RT
		chr_i = intensity;
#endif
		if (skin) {
			float ndl = dot(l, n);
			float band = max(0.0, smoothstep(-sss_power, 1.0, ndl) - smoothstep(0.0, 1.0, ndl));
			diffuse += sun_color * sss_color * band;
		}
		vec3 ht = vec3(0.0);
		if (specular_on && has_hair) {
			vec2 d = filter_sample(hair_tex, 8, UV).rg * 2.0 - 1.0;
			ht = normalize(tg * d.x + bn * d.y);
		}
		if (specular_on) {
			spec_light = sun_specular * spec_term(l, n, v, ht, half_lambert);
		}
		// The field's point and spot lights (ms2_lights.gdshaderinc), each through the same light fragment as the sun with its
		// own vector and Attenuate (MS2CharacterLight, ms2materialnodelibrary.cpp:1336-1440): the half-lambert term plus the rim
		// (the rim does not depend on the light) times LightDiffuse * Attenuate, LightAmbient * (1 - that intensity)
		// unattenuated, the skin's LambSkin band (:3385-3446) on the raw N.L times Attenuate, and the specular times
		// Attenuate. A character gets every light of the field (FieldLightSet: OnRenderedEntityAdded attaches them all,
		// LightService.cpp:1926-1932).
#ifndef RT
		if (!own) {
			ms2_char_lights(world_pos, n, v, ht, rim, diffuse, spec_light);
		}
#endif
	} else {
		// MS2Light and NiStandardMaterial: the light's own world direction, intensity max(0, N.L)
		vec3 l = -(own ? own_sun_dir : ms2_sun_dir);
		float ndl = dot(l, n);
		float i0 = max(ndl, 0.0);
		if (nis) {
			diffuse = sun_color * i0;
			ambient += sun_ambient;
		} else {
			diffuse = sun_color * i0 + sun_ambient * (1.0 - i0);
		}
		if (specular_on) {
			spec_light = sun_specular * (nis ? ni_spec(l, n, v) : std_spec(ndl));
		}
		// the field's point and spot lights in one pass: MS2Light's ambient by 1 - N.L unattenuated (as field_lit's
		// ms2_point_lights), NiStandardMaterial's ambient times Attenuate into the ambient accumulator
#ifndef RT
		if (!own) {
			ms2_std_lights(world_pos, n, v, nis, diffuse, ambient, spec_light);
		}
#endif
	}
	// the own character's night light (ms2_lights.gdshaderinc); traced, Field.Pt's light copy stands for it, as for the
	// field's point lights. Portrait and UI copies (own) skip it; the player's model in the field takes it.
#ifndef RT
	if (!own) {
		diffuse += ms2_own_light_at(world_pos, n);
	}
#endif

	// Sample Gloss once and reuse for both light specular and env reflection (NiStandardMaterial::HandleGlossMap,
	// NiStandardMaterial.cpp:5602-5611; NiStandardMaterialDescriptor::SetGlossMapDescriptor, :789-794).
	vec3 gloss = has_gloss && (specular_on || has_env) ? clamp(filter_sample(gloss_tex, 6, gl_uv).rgb, 0.0, 1.0) : vec3(1.0);
	vec3 spec = specular_on ? spec_light * mat_specular * gloss : vec3(0.0);
	// Spherical environment map reflection (MS2StandardMaterial::HandleMS2PostLightTextureApplication @0x142752f80,
	// ms2standardmaterial.cpp:1502-1540, through NiStandardMaterial::HandleEnvMap): world reflection projected onto
	// the NiTextureEffect's U/V axes (clamped), multiplied by the gloss map whenever present (even with specular_on
	// false), and tinted by the first directional light's specular only when lighting ran in the pixel shader
	// (character types 1-3 force per-pixel lighting; type 0 / MS2GlassMaterial light per pixel only with a normal map;
	// NiStandardMaterial does not tint).
	vec3 env_spec = vec3(0.0);
	bool env_tinted = chr || (!nis && has_normal);
	if (has_env) {
		vec3 eu = normalize((MODEL_MATRIX * vec4(env_u, 0.0)).xyz);
		vec3 ev = normalize((MODEL_MATRIX * vec4(env_v, 0.0)).xyz);
		vec3 r = normalize(reflect(-v, n));
		vec2 euv = vec2(0.5 * dot(eu, r) + 0.5, -0.5 * dot(ev, r) + 0.5);
		env_spec = clamp(texture(env_tex, euv).rgb, 0.0, 1.0) * gloss;
		if (env_tinted) {
			env_spec *= sun_specular;
		}
		spec += env_spec;
	}
	// MS2GlassMaterial::HandleMS2FinalPixelOutputs (@0x142774510, ms2glassmaterial.cpp:48-82) runs
	// CalculateDiffuseOnlyAlpha (@0x14275c3e0, ms2materialnodelibrary.cpp:1457-1524) on the opacity before the alpha
	// test: OpacityOut = saturate(OpacityIn + (spec.r + spec.g + spec.b) / 3).
	if (glass) {
		a = clamp(a + (spec.r + spec.g + spec.b) / 3.0, 0.0, 1.0);
		if (alpha_test && (alpha_clip.x > 0.5 && a > alpha_ref || alpha_clip.y > 0.5 && a < alpha_ref || alpha_clip.z > 0.5 && a == alpha_ref)) {
			discard;
		}
	}
	// Day/night cycle tone on untinted env reflections (after glass opacity, matching field_lit.gdshader:446-448, 574-581).
	// Portrait/UI copies (own) skip the field cycle tone.
	if (has_env && !env_tinted && !own) {
		spec += env_spec * (ms2_env_tone - vec3(1.0));
	}

	// the vertex colour replaces the terms it stands in for; LIGHTING_E keeps the emissive alone (NiStandardMaterial.cpp:3719-3723)
	vec3 emi = vc_emissive ? COLOR.rgb : emissive;
	vec3 amb_m = vc_ambient ? COLOR.rgb : mat_ambient;
	vec3 dif_m = vc_diffuse ? COLOR.rgb : mat_diffuse;
#ifdef RT
	// Path traced (the camera-term split): the field's traced lights (sky, sun, map lights, bounces; Field.Pt.cs) light the
	// diffuse albedo. A character's light is camera-locked (the half-lambert key and rim), so it stays analytic: the
	// emission is the raster composite in linear light less the share the traced sky stands for (the scene ambient and the
	// sun's ambient), so where the sky is open the sum is the raster colour and where it is blocked (under a roof, in a
	// corner) the character darkens; no shadow rays for the key. The standard and Gamebryo forms light from the world sun,
	// so the tracer gives all of theirs. The glow, specular and chaos rim are emission too. No fog (PtEncode).
	float boost = chr ? color_boost : 1.0;
	vec3 alb = lighting_e ? vec3(0.0) : dif_m * boost * t.rgb;
	vec3 extra = spec;
	if (has_glow && !(chaos_on > 0.5)) {
		extra += map_sample(glow_tex, 2, g_uv).rgb * glow_scale;
	}
	vec3 full = (chr && !lighting_e ? emi + ambient * amb_m + diffuse * dif_m : emi) * boost * t.rgb;
	vec3 sky = chr && !lighting_e ? (ambient * amb_m + sun_ambient * (1.0 - chr_i) * dif_m) * boost * t.rgb : vec3(0.0);
	if (chaos_on > 0.5) {
		float cf = chaos_boost * pow(1.0 - abs(dot(n, v)), chaos_exponent);
		full = full * chaos_dimmer + chaos_color * (max(0.0, -dot(rim_dir, n)) * cf);
		sky *= chaos_dimmer;
		extra *= chaos_dimmer;
		alb *= chaos_dimmer;
	}
	vec3 e = max(ms2_rt_lin(full) - ms2_rt_lin(sky), vec3(0.0)) + ms2_rt_lin(extra);
	ALBEDO = clamp(ms2_rt_lin(alb), 0.0, 1.0);
	EMISSION = e;
	ROUGHNESS = specular_on ? 0.6 : 1.0;
	METALLIC = 0.0;
	SPECULAR = 0.0;
	a = min(a, 1.0);
#else
	vec3 lit = lighting_e ? emi : emi + ambient * amb_m + diffuse * dif_m;
	// ColorBoost scales the whole composite, emissive and ambient too, before the albedo and with nothing saturated
	// (captures/02000110_450_1650_4350_char, PS 0x42a9d9d0: mad r0, c18.x, col * albedo, spec)
	if (chr) {
		lit *= color_boost;
	}
	vec3 c = lit * t.rgb;
	bool chaos = chaos_on > 0.5;
	// a chaos material applies no glow map (GLOWMAPCOUNT && !m_bChaos)
	if (has_glow && !chaos) {
#ifdef HAS_SEQ_FLIP
		c += (seq_flip_glow >= 0.0 && (flip_maps & 2) != 0 ? flip_sample(flip_glow_tex, 2, vec3(g_uv, seq_flip_glow)).rgb : map_sample(glow_tex, 2, g_uv).rgb) * glow_scale;
#else
		c += map_sample(glow_tex, 2, g_uv).rgb * glow_scale;
#endif
	}
	c += spec;
	// HandleChaosRim: after the lit composite, before the fog, the colour dimmed and the chaos colour added along the rim
	if (chaos) {
		float cf = chaos_boost * pow(1.0 - abs(dot(n, v)), chaos_exponent);
		c = c * chaos_dimmer + chaos_color * (max(0.0, -dot(rim_dir, n)) * cf);
	}
	// Fog after the composite of diffuse and specular, before the alpha (MS2StandardMaterial::HandleMS2FinalPixelOutputs,
	// ms2standardmaterial.cpp:774-776): first the height fog, as field_lit's (MS2StandardMaterial::GenerateDescriptor,
	// ms2standardmaterial.cpp:242, calls NiStandardMaterial's first, so HEIGHTFOG is off on a dest-ONE mesh: height_fog),
	// then the depth fog (ms2_fog.gdshaderinc). Both only through a field camera (FOG_LAYER); the UI views draw neither.
	if ((CAMERA_VISIBLE_LAYERS & FOG_LAYER) != 0u && height_fog) {
		float hf = ms2_hfog_share(world_pos.y, ms2_hfog);
		c = mix(c, ms2_hfog_color, hf);
	}
	// MS2AlphaBoostMaterial multiplies the fogged colour by an opacity above 1 (header), the depth fog's colour with it.
	// The client's scene target is A8R8G8B8 (PostProcessingService::CreateRenderTargetSurface @0x1416a3cd0,
	// postprocessingservice.cpp:1518-1528), so every output is saturated after the fog and before the blend and the bloom:
	// a boosted opacity of 1.5 blends as 1 and replaces what is under it (captures/02000299_-450_0_1800_f299, the dome
	// glass's AlphaBoost pass), and a lit colour over 1 (ColorBoost, the rim) blends as 1. Godot's float target saturates
	// neither, so the depth fog is applied here and the sum clamped.
	float k = alpha_boost && a > 1.0 ? a : 1.0;
	ALBEDO = clamp(mix(c, ms2_fog_color, fog_share) * k, 0.0, 1.0);   // gamma values, as field_lit.gdshader
	FOG = vec4(0.0);
	a = min(a, 1.0);
#endif
#ifdef BLEND
#ifdef ONE
	// ONE / ONE adds the colour unweighted: blend_premul_alpha is src + dst * (1 - ALPHA)
	ALPHA = 0.0;
#else
	ALPHA = a;
#endif
#endif
}
