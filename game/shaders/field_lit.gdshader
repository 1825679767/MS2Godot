// Field mesh lighting in the way the client's MS2StandardMaterial does it on D3D9: per-pixel
// emissive + material ambient * ambient + material diffuse * (sun * N.L + sun ambient * (1 - N.L)), times the base
// texture (with the decal and dark maps), all in gamma space: textures are sampled raw, not as sRGB. The client's scene
// target is A8R8G8B8 whatever the HDR setting (PostProcessingService::CreateRenderTargetSurface @0x1416a3cd0,
// postprocessingservice.cpp:1518-1528), which saturates every output before the blend and the bloom pass (Ms2Bloom).
// STILL-OPEN: only the alpha_boost form saturates here so far; the other forms leave values over 1 to the bloom pass.
// The output is the gamma value itself. The client blends in gamma space: D3D9 keeps D3DRS_SRGBWRITEENABLE and
// D3DSAMP_SRGBTEXTURE at their initial 0 (NiDX9RenderState.cpp:132, :209), nothing in the client or engine sets them,
// so its target holds the values the shaders write and every blend mixes those. The field's colour buffer holds gamma
// values the same way; Ms2Bloom's final pass converts it to linear once, for Godot's linear -> sRGB output (GammaOut
// does that for views without the bloom).
// The material colour (ambient = diffuse) is the entity's MaterialColor, passed as the MultiMesh
// instance colour (COLOR); an instance colour with alpha 0 (no MaterialColor) keeps the NIF's own
// ambient and diffuse. Vertex colours come in CUSTOM0 and replace both when the NIF's
// NiVertexColorProperty says so. A glow map adds its colour on top. ModelBuilder compiles this three
// times: opaque, with BLEND (NiAlphaProperty src alpha / inverse src alpha) and with BLEND and ADD
// (src alpha / one); both blended forms skip the depth write. alpha_boost (MS2AlphaBoostMaterial) scales and saturates
// the final colour and opacity in every form but FADE. A fourth form, SHELL (with BLEND), is the depth-only
// first pass of a fluid cube: colour unchanged (alpha 0 = blend ZERO / ONE), depth written (ModelBuilder.MakeFluidShell).
// A fifth, OWN_LIGHTS, is each of the first three lit by a window's own light pair (ModelBuilder.OwnLightsMaterial).
// The field's point and spot lights are added to the
// diffuse term (ms2_lights.gdshaderinc), but for those the instance's ms2_light_off masks out (FieldLightSet.Unlit). The lit forms take the sun's shadow from Godot's DirectionalLight3D (Field.cs)
// and nothing else: light() scales the sun's share of the colour above by the shadow, so the sun is counted once. The
// blended forms (BLEND, ADD, FADE) take it the same way: the client's receiver list (ms2shadowclickgenerator.cpp:914-975)
// and material descriptor do not filter on alpha.
// Per-vertex or per-pixel (NiStandardMaterial::GenerateDescriptor, NiStandardMaterial.cpp:648-666): the lights are
// evaluated per pixel (PERVERTEXFORLIGHTS 0) only when a light has a shadow map for the mesh (SHADOWMAPFORLIGHT), when
// the material forces per-pixel lighting (MS2StandardMaterial::Init does that for the character types 1-3 alone,
// ms2standardmaterial.cpp:1850-1851; the CHARACTER form below), or when the mesh has a normal or parallax map with tangents
// (NORMALMAPCOUNT / PARALLAXMAPCOUNT, set only with NORMAL_NBT, NiStandardMaterialDescriptor.cpp:695-728). Otherwise the
// vertex shader lights the vertices and the pixel shader multiplies the interpolated colour by the textures. So a mesh lights
// per pixel here only when the sun casts a shadow map (ms2_sun_shadow) that it receives (ms2_receive), or with pixel_lit;
// else per vertex, with the per-vertex env uv and no sun specular (see fragment()). A capture of 02000016 at shadow
// level 0 shows that form on every field draw: vs_3_0 with o1 = c9 * (c13 N.L att + c12 (1 - N.L) + c17 N.L_sun +
// c16 (1 - N.L_sun)) + c10 * c11 + c8 per vertex (material diffuse, point light, sun, material ambient * ambient,
// emissive) and the pixel shader's base * o1.
// Texture animation from the NIF's controllers: a flipbook (NiFlipController) on the base or dark slot plays its frames
// evenly over flip_period, looping; a uv translation (NiTextureTransformController, translate U or V) moves linearly
// between its first and last key over the controller's start..stop range, looping.
// A sphere-mapped environment map (NiTextureEffect on the mesh's node or an ancestor) adds to the specular, and
// MS2GlassMaterial turns that specular into opacity too (see fragment()).
// CHARACTER: a placed model whose material is of type 1-3 (MeshDye.TakesCharacterLight; ModelBuilder.CharacterDefine). The
// client picks the light fragment by the material alone (MS2StandardMaterial::HandleMS2Light, ms2standardmaterial.cpp:852-875),
// so it takes MS2CharacterLight as an npc does: the sun's colours from the camera's side with the rim, the material's
// specular, its normal map and the skin and hair terms, always per pixel (ms2_char_light.gdshaderinc).
shader_type spatial;
#include "res://shaders/ms2_lights.gdshaderinc"
#include "res://shaders/ms2_lamps.gdshaderinc"
// the depth fog's share rides in world_pos's spare component (world_pos_fog below), so the include declares no varying
#define MS2_FOG_SHARE_PACKED
#include "res://shaders/ms2_fog.gdshaderinc"
// Culling from the mesh's NiStencilProperty draw mode (ModelMesh.DrawMode, ModelBuilder.FieldShader), as NiDX9RenderState
// maps it (NiDX9RenderState::ApplyStencil, NiDX9RenderState.cpp:592, mapping :380-389, left-handed off): DRAW_BOTH = no culling, DRAW_CW = the front faces, DRAW_CCW and
// DRAW_CCW_OR_BOTH (the default) = the back faces. The client's standard pixel shaders read no VFACE, so a back face lights
// with the front face's normal, as world_normal does here.
#if defined(CULL_NONE)
#define MS2_CULL cull_disabled
#elif defined(CULL_FRONT)
#define MS2_CULL cull_front
#else
#define MS2_CULL cull_back
#endif
#if defined(SHIMMER)
// a shimmer mesh (ModelMesh.Shimmer): never drawn as colour; ShimmerPass draws it into the shimmer target, blended over
// (0.5, 0.5, 0) with no depth written, as the client's MS2ShimmerMaterial (ms2_shimmer.gdshaderinc)
render_mode unshaded, blend_mix, depth_draw_never, fog_disabled, MS2_CULL;
#include "res://shaders/ms2_shimmer.gdshaderinc"
// the path tracer draws a mesh's first material pass only, so under RT the fluid shell is the lit blended pass itself
#elif defined(SHELL) && !defined(RT)
render_mode unshaded, blend_mix, depth_draw_always, MS2_CULL;
// a mesh shown alone in a window (ModelBuilder.OwnLightsMaterial): lit by the window's own two lights, which have no shadow, so
// no light() and no Godot light: the colour below is the output
#elif defined(OWN_LIGHTS)
#if defined(ADD)
render_mode unshaded, blend_add, depth_draw_never, MS2_CULL;
#elif defined(BLEND)
render_mode unshaded, blend_mix, depth_draw_never, MS2_CULL;
#else
render_mode unshaded, MS2_CULL;
#endif
#else
#ifdef FADE
// a prop faded out by BGTransparencyMgr (world/FieldFade): TransparencyMaterial::FUN_141860140 turns blending on (the
// mesh's own NiAlphaProperty cloned, or a default one) and the z-buffer write on
#ifdef ADD
render_mode ambient_light_disabled, specular_disabled, blend_add, depth_draw_always, MS2_CULL;
#else
render_mode ambient_light_disabled, specular_disabled, blend_mix, depth_draw_always, MS2_CULL;
#endif
#else
#ifdef ADD
render_mode ambient_light_disabled, specular_disabled, blend_add, depth_draw_never, MS2_CULL;
#else
#ifdef BLEND
render_mode ambient_light_disabled, specular_disabled, blend_mix, depth_draw_never, MS2_CULL;
#else
render_mode ambient_light_disabled, specular_disabled, MS2_CULL;
// the opaque form: in the depth prepass, so it takes the ray traced ambient occlusion
#define OPAQUE
#endif
#endif
#endif
// every form but SHELL takes the sun's shadow through light()
#define LIT
// light()'s lamp-shadow term and the fragment-to-light varyings it reads (lamp_c0, lamp_add, lamp_alb): the LAMP_SHADOW forms only
#if !defined(ADD) && !defined(RT) && defined(LAMP_SHADOW)
#define LAMP_TERM
#endif
#endif
// the forms that light: per vertex or per pixel (per_vertex() below)
#if defined(LIT) || (defined(OWN_LIGHTS) && !defined(SHIMMER) && !defined(SHELL))
#define LIGHTS
#endif
// the character light's form; a shadow caster draws no colour and keeps the plain one
#if defined(CHARACTER) && defined(LIGHTS) && !defined(CASTER)
#define CHAR_LIGHT
#endif

global uniform vec3 ms2_ambient;     // ambient light colour * dimmer
global uniform vec3 ms2_sun_color;   // directional light colour * dimmer
global uniform vec3 ms2_sun_ambient; // directional light ambient colour * dimmer
global uniform vec3 ms2_hfog_color; // height fog colour (gamma space)
global uniform vec3 ms2_hfog;       // height fog: upper height, lower height, density at and below the lower height (0 = none)
global uniform vec3 ms2_sun_dir;     // world direction the light travels
global uniform vec3 ms2_sun_specular; // directional light specular colour * dimmer

#ifdef OWN_LIGHTS
// UIModelView::vfunc_14 (uimodelview.cpp:292-316) @0x140e67f80: a model view attaches its own white directional light
// (ambient 0, diffuse and specular 1) and its own white ambient light to the model, both times the view's dimmer, and
// nothing of the field's: no field sun, ambient, point light, lamp, height fog, sky or occlusion term here
uniform vec3 own_sun_dir = vec3(0.0, -1.0, 0.0);   // world direction the light travels
uniform float own_dimmer = 0.9;
#endif

uniform sampler2D base_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D dark_tex : filter_linear_mipmap_anisotropic, repeat_enable;
#ifdef DYE
// the dye of a character material on a field mesh (MeshDye.DyeMap): the control map's weights and the mesh's OverrideColor0..2
uniform sampler2D ctrl_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec3 color0 = vec3(1.0, 0.0, 0.0);
uniform vec3 color1 = vec3(0.0, 1.0, 0.0);
uniform vec3 color2 = vec3(0.0, 0.0, 1.0);
#endif
uniform bool has_tex = false;
uniform bool has_dark = false;
uniform sampler2D decal_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_decal = false;      // decal slot 0: laid over the base by its alpha (banner emblems)
// the detail map: its colour twice over multiplies the base colour, and under an MS2StandardMaterial its alpha the
// opacity (detail_opacity; see fragment())
uniform sampler2D detail_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_detail = false;
uniform bool detail_opacity = false;
uniform bool detail_uv2 = false;
uniform bool dark_uv2 = false;
uniform bool has_vcolor = false;     // CUSTOM0 holds rgba vertex colours
uniform bool vcolor_amb_diff = false;
uniform bool alpha_test = false;
uniform float alpha_ref = 0.5;
// clip above / below / equal to alpha_ref (SCM_DEF_ALPHA_TEST_FUNC, D3D11ShaderConstantMap.cpp:3630-3687)
uniform vec3 alpha_clip = vec3(0.0, 1.0, 0.0);
// NiMaterialProperty alpha (1 without a material): the opacity unless AMB_DIFF vertex colours give it (see fragment())
uniform float mat_alpha = 1.0;
uniform float fade_alpha = 1.0;     // FADE: the NiMaterialProperty alpha TransparencyStandardMaterial sets (vfunc_4)
// FADE: the mesh has its own NiVertexColorProperty, which TransparencyMaterial::FUN_141860140 swaps for a new one that
// TransparencyStandardMaterial::vfunc_2 sets to source mode 3, lighting E_A_D. The engine's descriptor takes mode 3 as
// AMBDIFFEMISSIVE 3 (0x141de4a60, only with vertex colours), and its colour setup (0x141d8e600) then takes the ambient from
// the vertex colours and the diffuse and emissive from the material; the opacity is split from the diffuse, so it is the
// material alpha, not the vertex alpha.
uniform bool fade_vc_swap = false;
uniform vec3 emissive = vec3(0.0);
// sphere-mapped environment map: the effect texture (Texture Clamping 0 = clamp both), its projection axes in the mesh's
// own space (NifModel ReadEnvMap) and the gloss map that scales it
uniform sampler2D env_tex : filter_linear_mipmap, repeat_disable;
uniform bool has_env = false;
uniform vec3 env_u = vec3(0.0, 0.0, 1.0);
uniform vec3 env_v = vec3(0.0, 1.0, 0.0);
uniform sampler2D gloss_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_gloss = false;
uniform bool glass = false;          // MS2GlassMaterial
// MS2AlphaBoostMaterial (ModelMesh.AlphaBoost): PrepareLoadedNif swaps every render object of a Mesh or Actor entity
// whose NiMaterialProperty alpha (or an alpha key) is above 1 to it (FUN_141567000 @0x141567000, unit_141567000.cpp:112-124;
// the swap @0x141569280, :853-865). It is an MS2StandardMaterial whose final node is "AlphaBoost" in place of
// CompositeFinalRGBAColor (MS2StandardMaterial::HandleMS2FinalPixelOutputs, ms2standardmaterial.cpp:774-790; the fragment
// @0x142759d70, ms2materialnodelibrary.cpp:839-846): the fogged colour times the opacity where it is above 1. The scene
// target is A8R8G8B8 (PostProcessingService::CreateRenderTargetSurface @0x1416a3cd0, postprocessingservice.cpp:1518-1528),
// so that output is saturated before the blend: an opacity of 1.5 blends as 1 (captures/02000299_-450_0_1800_f299).
uniform bool alpha_boost = false;
// the client's fog-off subtrees (ModelMesh.NoFog: a "nofog" tag, flag 0x400 or an additive alpha property; FUN_141567b60
// @0x141567b60): no depth fog. The height fog keeps its own switch.
uniform bool no_fog = false;
// a normal or parallax map with tangents (NORMAL_NBT): the client lights the mesh per pixel whatever the shadow (see the top)
uniform bool pixel_lit = false;
// 1 when the field's sun casts a shadow map (Field.cs: the DirectionalLight3D's shadow), else 0: no light has a shadow
// map, so no field mesh lights per pixel unless pixel_lit
global uniform float ms2_sun_shadow;
// 1 while the ray traced sun shadow runs (RtSunShadow.cs): the sun's visibility per screen pixel from the static world is
// ms2_sun_vis (0 blocked, 1 lit, traced from the depth prepass); the shadow map then draws only the moving casters
global uniform float ms2_sun_rt;
global uniform sampler2D ms2_sun_vis : filter_nearest;
// 1 while the ray traced ambient occlusion runs (RtAo.cs): ms2_ao holds per screen pixel the share of the ambient light
// that reaches the surface there (1 open, toward 0 in corners, under props and characters), traced from the depth prepass
global uniform float ms2_ao_rt;
global uniform sampler2D ms2_ao : filter_nearest;
// the night's sky visibility (SkySight.cs, Ms2.Formats SkyVisibility): per probe of the field's grid (origin xyz, spacing w;
// scale: one over the grid's size) the open share of the sky and three times its mean open direction, which the night
// ambient takes at the night share ms2_sky_night (0 by day, before the bake is in and under the path tracer)
global uniform float ms2_sky_night;
global uniform sampler3D ms2_sky_vis : filter_linear, repeat_disable;
global uniform vec4 ms2_sky_origin;
global uniform vec3 ms2_sky_scale;
uniform vec3 mat_ambient = vec3(0.7058824);
uniform vec3 mat_diffuse = vec3(0.7058824);
uniform sampler2D glow_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_glow = false;
// a lamp part's night glow (World.NightGlow, our day and night option): x strength, y and z the brightness mask's low and
// high end (y < 0: the whole surface); ms2_night_glow is the cycle's night share, 0 with the option off
uniform vec4 night_glow = vec4(0.0);
global uniform float ms2_night_glow;
// a lamp's lit part whose light the path tracer carries as a traced light (FieldBuilder.TracedParts): its emission is seen
// directly and in mirrors, but not on a path's diffuse bounces where the traced light already brings that energy and the
// art's would count it twice. 1: a glowing object's, whose light shines day and night; 2: a lamp head's, whose light takes
// the night share, so the bounces keep the rest (by day all of it)
uniform int rt_lamp_part = 0;
// the day and night cycle's tone for the environment map's highlight where no light scales it (a per-vertex lit copy, an
// unlit form): the cycle's sky multiplier, one with the option off
global uniform vec3 ms2_env_tone;
// the traced form binds no array textures (bindless 2D only, engine fork bug 5: one blacks out the traced frame): it draws the slot's own texture
#ifndef RT
uniform sampler2DArray flip_tex : filter_linear_mipmap_anisotropic, repeat_enable;
#endif
uniform int flip_slot = -1;          // 0 base, 1 dark
uniform int flip_count = 1;
uniform float flip_period = 1.0;
#include "res://shaders/field_uv.gdshaderinc"
#include "res://shaders/field_billboard.gdshaderinc"
#include "res://shaders/field_morph.gdshaderinc"
#define ALPHA_ANIM_TIME anim_time()
#include "res://shaders/ms2_alpha_anim.gdshaderinc"
#ifdef CHAR_LIGHT
#include "res://shaders/ms2_char_light.gdshaderinc"
#endif

// Godot counts each varying as one of the device's slots whatever its size (ShaderLanguage: 32 on desktop Vulkan, of which
// the forward renderers take 15 for their own; fragment-to-light varyings count too), so the vec2 and float ones are
// packed in pairs into vec4s and named by the macros below. Each component interpolates as it did alone.
varying vec3 world_normal;
varying vec4 uv_base_dark;    // each drawn map's uv through its texture transform (field_uv map_uv)
varying vec4 uv_glow_decal;
varying vec4 uv_detail_env;
varying vec4 world_pos_fog;   // the world position and the depth fog's share (ms2_fog.gdshaderinc fog_share)
#define base_uv uv_base_dark.xy
#define dark_uv uv_base_dark.zw
#define glow_uv uv_glow_decal.xy
#define decal_uv uv_glow_decal.zw
#define detail_uv uv_detail_env.xy
#define env_uv uv_detail_env.zw
#define world_pos world_pos_fog.xyz
#define fog_share world_pos_fog.w
varying vec4 vcolor;
varying vec3 env_u_world;
varying vec3 env_v_world;
// Declared first and outside every #ifdef: instance uniforms of one name must have the same index in every shader form
// (a fluid mesh draws SHELL with a BLEND colour pass as next_pass), so ms2_light_off is index 0 in all of them.
// The field lights that do not reach this copy, one bit per light in FieldLights order (FieldLightSet.Unlit: the client's
// per-receiver relight, range and MaxPointLights / MaxSpotLights); 0, the default, takes every light.
// The CASTER form (ModelBuilder.FieldCaster: the field's shadow-only cells) declares no instance uniform: Godot gives every
// instance whose materials declare one a block of the instance uniform buffer (buffer_size / 16 blocks in all), and the
// shadow cells never set either, so the constants are the values they drew with.
// The OWN_LIGHTS form takes no field light and no shadow, so it declares neither.
#if defined(CASTER) || defined(OWN_LIGHTS)
const float ms2_light_off = 0.0;
#else
instance uniform float ms2_light_off = 0.0;
#endif
#ifdef LIT
varying vec3 sun_share;  // the sun's part of the output colour (gamma), which the shadow scales in light()
// 0 for copies the client takes out of the shadow's receiver list (ShadowReceivers: IsReceivingShadow off, or a
// UseShellRender instancing batch below shadow level 4): the sun's share is then not scaled by the shadow
#ifdef CASTER
const float ms2_receive = 1.0;
#else
instance uniform float ms2_receive = 1.0;
#endif
#endif
#ifdef LIGHTS
#ifdef CHAR_LIGHT
// the normal and hair maps' frame, in the place of the per-vertex form's two colours, which this form never has
varying vec3 world_tangent;
varying vec3 world_binormal;
#else
// the per-vertex form: the lit colour and the same in the sun's full shadow, from the vertex shader
varying vec3 vert_lit;
varying vec3 vert_lit0;
#endif
#ifdef LAMP_TERM
// the lamp shadows (game/scripts/LampShadows.cs, light() below): the colour without the sun before the lamps (linear), the
// lamps' light added to it, the albedo they light (linear, times their dimmer) and the share of the colour the fog leaves
// (lamp_c0.a: one varying, as Godot counts each varying as one of its 32 slots whatever its size)
varying vec4 lamp_c0;
varying vec3 lamp_add;
varying vec3 lamp_alb;
#endif

// The lights are evaluated per vertex (PERVERTEXFORLIGHTS 1, see the top).
bool per_vertex() {
#if defined(CHAR_LIGHT)
	return false;   // types 1-3 force per-pixel lighting
#elif defined(OWN_LIGHTS)
	return !pixel_lit;   // no light of a model view has a shadow map
#else
	return !pixel_lit && (ms2_sun_shadow < 0.5 || ms2_receive < 0.5);
#endif
}
#endif

// The ambient and diffuse colour (NiStandardMaterial::HandleInitialSpecAmbDiffEmissiveColor): the vertex colours for
// AMB_DIFF, else the instance colour (alpha above 0.5: the entity's MaterialColor), else the material's.
void amb_dif(vec4 inst, vec4 vc, out vec3 amb, out vec3 dif) {
	amb = vcolor_amb_diff ? vc.rgb : inst.a > 0.5 ? inst.rgb : mat_ambient;
	dif = vcolor_amb_diff ? vc.rgb : inst.a > 0.5 ? inst.rgb : mat_diffuse;
#ifdef FADE
	if (fade_vc_swap) {
		amb = has_vcolor ? vc.rgb : inst.a > 0.5 ? inst.rgb : mat_ambient;
		dif = inst.a > 0.5 ? inst.rgb : mat_diffuse;
	}
#endif
}

// MS2Light's sum for normal n at p (see fragment()): lit, and unsun / lit0 without the sun's direct share.
void ms2_light(vec3 p, vec3 n, vec3 amb, vec3 dif, out vec3 lit, out vec3 lit0) {
#ifdef OWN_LIGHTS
	lit0 = emissive + own_dimmer * amb;
	lit = lit0 + dif * (own_dimmer * max(dot(n, -own_sun_dir), 0.0));
#else
	float ndl = max(dot(n, -ms2_sun_dir), 0.0);
	vec3 unsun = emissive + ms2_ambient * amb + dif * (ms2_point_lights(p, n, int(ms2_light_off)) + ms2_own_light_at(p, n));
	lit = unsun + dif * (ms2_sun_color * ndl + ms2_sun_ambient * (1.0 - ndl));
	lit0 = unsun + dif * ms2_sun_ambient;
#endif
}

#ifdef CHAR_LIGHT
// MS2CharacterLight's sum at p for the mapped normal n: lit and lit0 as ms2_light gives them, the lights' specular
// (before the material's) with and without the sun's, and the sun's intensity (half-lambert plus rim). fwd is the camera's
// forward axis, v the direction to the camera. The field's lights take their own mask, the sun's shadow scales its diffuse,
// skin and specular shares.
void ms2_character(vec3 p, vec3 n, vec3 v, vec3 ht, vec3 fwd, vec3 amb, vec3 dif,
		out vec3 lit, out vec3 lit0, out vec3 spec_lit, out vec3 spec_lit0, out float intensity) {
	vec3 light_dir, rim_dir;
	ms2_char_dirs(fwd, light_dir, rim_dir);
	float rim, band, sun_spec;
	ms2_char_sun(n, v, ht, light_dir, rim_dir, intensity, rim, band, sun_spec);
#ifdef OWN_LIGHTS
	spec_lit0 = vec3(0.0);
	lit0 = emissive + own_dimmer * amb;
	lit = lit0 + dif * (own_dimmer * (vec3(intensity) + sss_color * band));
	spec_lit = vec3(own_dimmer * sun_spec);
#else
	vec3 field = ms2_own_light_at(p, n);
	spec_lit0 = vec3(0.0);
	ms2_char_lights(p, n, v, ht, rim, int(ms2_light_off), field, spec_lit0);
	vec3 unsun = emissive + ms2_ambient * amb + dif * field;
	lit = unsun + dif * (ms2_sun_color * (vec3(intensity) + sss_color * band) + ms2_sun_ambient * (1.0 - intensity));
	lit0 = unsun + dif * ms2_sun_ambient;
	spec_lit = spec_lit0 + ms2_sun_specular * sun_spec;
#endif
}
#endif

// The SPHERICAL texture effect uv (NiStandardMaterial::HandleTextureEffectUVSetGen): the world reflection
// R = normalize(reflect(-(CameraPos - WorldPos), normalize(WorldNrm))) (CalculateViewVector, WorldReflect) projected by
// the effect's world projection matrix (ProjectTextureCoordinates with SCM_OBJ_WORLDPROJECTIONTRANSFORM, made by
// NiTextureEffect::UpdateProjection for SPHERE_MAP): u = 0.5 R.U + 0.5, v = -0.5 R.V + 0.5.
vec2 env_sphere_uv(vec3 wpos, vec3 wnrm, vec3 cam, vec3 u_axis, vec3 v_axis) {
	vec3 r = normalize(reflect(-(cam - wpos), normalize(wnrm)));
	return vec2(0.5 * dot(u_axis, r) + 0.5, -0.5 * dot(v_axis, r) + 0.5);
}

void vertex() {
	// the morph modifier moves the mesh's own vertices; the billboard then turns the node above it
	if (morph_count > 0) {
		VERTEX = morph_vertex(VERTEX, CUSTOM1.xyz, CUSTOM2.xyz, CUSTOM3.xyz);
	}
	// the main camera's frame, also in the shadow pass: the client's shadow click draws the caster geometry without
	// RotateToCamera (ms2shadowclickgenerator.cpp:222/239), so a billboard's shadow is its face toward the eye
	if (bb_mode >= 0) {
		mat4 f = bb_matrix(MODEL_MATRIX, MAIN_CAM_INV_VIEW_MATRIX);
		VERTEX = (f * vec4(VERTEX, 1.0)).xyz;
		NORMAL = normalize(mat3(f) * NORMAL);
#ifdef CHAR_LIGHT
		TANGENT = normalize(mat3(f) * TANGENT);
		BINORMAL = normalize(mat3(f) * BINORMAL);
#endif
	}
	// the packed varyings are written whole: Godot reads a swizzle write as a use, and a varying may not be used in
	// vertex() before it is assigned
	uv_base_dark = vec4(map_uv(0, UV), map_uv(1, dark_uv2 ? UV2 : UV));
	uv_glow_decal = vec4(map_uv(2, UV), map_uv(3, UV));
	vec2 detail = map_uv(4, detail_uv2 ? UV2 : UV);
	world_normal = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
	vec3 wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vcolor = has_vcolor ? CUSTOM0 : vec4(1.0);
	world_pos_fog = vec4(wpos, no_fog ? 0.0 : ms2_fog_share(VIEW_MATRIX, wpos, CAMERA_VISIBLE_LAYERS));
	env_u_world = normalize((MODEL_MATRIX * vec4(env_u, 0.0)).xyz);
	env_v_world = normalize((MODEL_MATRIX * vec4(env_v, 0.0)).xyz);
	// per-vertex lighting (PERVERTEXFORLIGHTS) makes the sphere-map uv in the vertex shader too (NiStandardMaterial,
	// ENVMAPTYPE on the vertex descriptor without a normal map)
	uv_detail_env = vec4(detail, env_sphere_uv(wpos, world_normal, INV_VIEW_MATRIX[3].xyz, env_u_world, env_v_world));
#ifdef SHIMMER
	shimmer_far = ms2_shimmer_far(MODEL_MATRIX[3].xyz);
#endif
#if defined(CHAR_LIGHT)
	world_tangent = (MODEL_MATRIX * vec4(TANGENT, 0.0)).xyz;
	world_binormal = (MODEL_MATRIX * vec4(BINORMAL, 0.0)).xyz;
#elif defined(LIGHTS)
	vert_lit = vec3(0.0);
	vert_lit0 = vec3(0.0);
	if (per_vertex()) {
		vec3 amb, dif;
		amb_dif(COLOR, vcolor, amb, dif);
		ms2_light(world_pos, normalize(world_normal), amb, dif, vert_lit, vert_lit0);
	}
#endif
}

#ifdef RT
// The path tracer's inputs are linear: the colours here are the client's gamma values (sRGB decode)
vec3 ms2_rt_lin(vec3 c) {
	c = max(c, vec3(0.0));
	return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
}
#endif

vec4 sample_slot(sampler2D tex, int slot, vec2 uv) {
#ifndef RT
	if (flip_slot == slot) {
		float frame = floor(mod(anim_time(), flip_period) / flip_period * float(flip_count));
		return flip_sample(flip_tex, slot, vec3(uv, min(frame, float(flip_count - 1))));
	}
#endif
	return map_sample(tex, slot, uv);
}

void fragment() {
	vec4 t = has_tex ? sample_slot(base_tex, 0, base_uv) : vec4(1.0);
	// NiStandardMaterial::HandlePreLightTextureApplication (NiStandardMaterial.cpp:5469-5560) applies the detail map after
	// the base map and before the decal maps: the colour times twice the detail colour (HandleDetailMap, :4765-4774); an
	// MS2StandardMaterial also multiplies the opacity by the detail alpha (MS2StandardMaterial::HandleDetailMap,
	// ms2standardmaterial.cpp:681-694, the opacity at :342-343). A detail map without a base map works on white.
	if (has_detail) {
		vec4 dt = map_sample(detail_tex, 4, detail_uv);
		t.rgb *= dt.rgb * 2.0;
		if (detail_opacity) {
			t.a *= dt.a;
		}
	}
	if (has_decal) {
		vec4 d = map_sample(decal_tex, 3, decal_uv);
		t.rgb = mix(t.rgb, d.rgb, d.a);
	}
#ifdef DYE
	// MS2StandardMaterial::HandleColorOverride (ms2standardmaterial.cpp:85-110), as character_lit's
	vec4 ctrl = filter_sample(ctrl_tex, 7, UV);
	t.rgb = mix(t.rgb, color0 * ctrl.r + color1 * ctrl.g + color2 * (1.0 - ctrl.r), ctrl.a);
#endif
	if (has_dark) {
		t.rgb *= sample_slot(dark_tex, 1, dark_uv).rgb;
	}
	// NiStandardMaterial::HandleInitialSpecAmbDiffEmissiveColor (NiStandardMaterial.cpp:4360-4456): the opacity is split from the diffuse colour, which
	// is the vertex colour only for source AMB_DIFF with lighting E_A_D; otherwise it is the material diffuse, whose alpha is
	// the NiMaterialProperty alpha (a mesh without its own NiVertexColorProperty has the default, SOURCE_IGNORE + E_A_D,
	// NiVertexColorProperty.inl:17-22). The base map's alpha multiplies it (HandleBaseMap, :4503-4525). FADE: the fade
	// material's alpha replaces the material alpha, and its swapped property (source mode 3) takes the diffuse from the
	// material too (:4398, "MS2: v2525").
	bool vc_opacity = vcolor_amb_diff;
	float m_alpha = alpha_anim_count > 0 ? alpha_anim() : mat_alpha;
#ifdef FADE
	if (fade_vc_swap) {
		vc_opacity = false;
	}
	m_alpha = fade_alpha;    // the faded material alpha; alpha_ref is the test reference scaled the same way
#endif
	float a = t.a * (vc_opacity ? vcolor.a : m_alpha);
	// The environment map's specular (MS2StandardMaterial::HandleMS2PostLightTextureApplication,
	// ms2standardmaterial.cpp:1489-1560, through NiStandardMaterial::HandleEnvMap): the env rgb sampled saturated
	// (TextureRGBSample) times the glossiness, the gloss map's rgb (HandleGlossMap; no gloss map: the env alone), times the
	// first directional light's specular * dimmer (SCM_OBJ_SPECULAR, HandleMS2Light) when the pixel shader lights; added
	// to the specular accumulator. Per-pixel lighting (a copy that receives the sun's shadow) has that light; per-vertex
	// lighting (a blended copy that receives none) leaves it out. The plain form draws no light
	// specular (NiSpecularProperty) to add it to; the CHARACTER form adds its own (spec_lit).
	vec3 spec = vec3(0.0);
#ifdef CHAR_LIGHT
	// the normal map's normal lights the character light and turns the reflection; the occlusion, sky and lamp terms
	// below keep the mesh's own
	vec3 char_n = normalize(world_normal);
	vec3 char_tg = normalize(world_tangent), char_bn = normalize(world_binormal);
	vec3 char_ht = ms2_char_hair(char_tg, char_bn, UV);
	if (has_normal) {
		char_n = ms2_char_normal(char_tg, char_bn, char_n, UV);
	}
	vec3 char_fwd = -INV_VIEW_MATRIX[2].xyz;
#ifdef RT
	vec3 char_v = normalize(mat3(INV_VIEW_MATRIX) * VIEW);
	// a hit seen from elsewhere than the camera (a mirror, a bounce) is lit for the ray that sees it, as character_lit does
	if (dot(normalize(world_pos - INV_VIEW_MATRIX[3].xyz), char_v) > -0.99999) {
		char_fwd = -char_v;
	}
#else
	vec3 char_v = normalize(INV_VIEW_MATRIX[3].xyz - world_pos);
#endif
	vec3 char_gloss = has_gloss && (specular_on || has_env) ? clamp(filter_sample(gloss_tex, 6, UV).rgb, 0.0, 1.0) : vec3(1.0);
#endif
	if (has_env) {
#ifdef CHAR_LIGHT
		vec3 env_n = char_n;
#else
		vec3 env_n = world_normal;
#endif
		vec2 euv = env_sphere_uv(world_pos, env_n, INV_VIEW_MATRIX[3].xyz, normalize(env_u_world), normalize(env_v_world));
#ifdef LIGHTS
		if (per_vertex()) {
			euv = env_uv;   // per-vertex lighting: the uv from the vertex shader
		}
#else
		euv = env_uv;
#endif
		spec = clamp(texture(env_tex, euv).rgb, 0.0, 1.0);
#ifdef CHAR_LIGHT
		spec *= char_gloss;
#else
		if (has_gloss) {
			spec *= clamp(filter_sample(gloss_tex, 6, UV).rgb, 0.0, 1.0);
		}
#endif
#ifdef LIGHTS
		if (!per_vertex()) {
#ifdef OWN_LIGHTS
			spec *= own_dimmer;
#else
			spec *= ms2_sun_specular;
#endif
		}
#endif
	}
	// MS2GlassMaterial::HandleMS2FinalPixelOutputs (ms2glassmaterial.cpp, 0x142774510): the opacity (the faded one too) is
	// saturate(opacity + (spec.r + spec.g + spec.b) / 3) (CalculateDiffuseOnlyAlpha), tested after that
	if (glass) {
		a = clamp(a + (spec.r + spec.g + spec.b) / 3.0, 0.0, 1.0);
	}
	if (alpha_test && (alpha_clip.x > 0.5 && a > alpha_ref || alpha_clip.y > 0.5 && a < alpha_ref || alpha_clip.z > 0.5 && a == alpha_ref)) {
		discard;
	}
	vec3 amb, dif;
	amb_dif(COLOR, vcolor, amb, dif);
#ifdef SHIMMER
	// MS2ShimmerMaterial writes the diffuse colour times the base map, unlit and without fog (the capture's haze pixel
	// shader: rgb = v0 * Base, alpha = v0.a * Base.a)
	if (shimmer_far > 0.5 || ms2_shimmer_hidden(VERTEX, INV_VIEW_MATRIX)) {
		discard;
	}
	ALBEDO = clamp(dif * t.rgb, 0.0, 1.0);
	ALPHA = clamp(a, 0.0, 1.0);
#else
	// The plain form is MS2StandardMaterial type 0, whose light node is "MS2Light" (types 1-3: ms2_character), not Gamebryo's "Light"
	// (MS2StandardMaterial::HandleMS2Light, ms2standardmaterial.cpp:852-875). MS2Light (ms2materialnodelibrary.cpp:316-328)
	// puts the light's ambient into the diffuse accumulator, not the ambient one:
	// DiffuseAccumOut += LightDiffuse * LightIntensity * Attenuate; DiffuseAccumOut += LightAmbient * (1 - LightIntensity * Shadow)
	// with LightIntensity = max(0, N.L) and Attenuate = Shadow for a directional light. Lit: sun * N.L + sun ambient * (1 - N.L);
	// fully in shadow: sun ambient alone.
	// lit0: the same colour fully in the sun's shadow (Shadow = 0)
#ifdef CHAR_LIGHT
	// ColorBoost (HandleColorBoost, types 1-3 alone, ms2standardmaterial.cpp:652-662) scales the lit composite and the glow map
	// added to it (:1541-1556), not the specular
	t.rgb *= color_boost;
#if !(defined(LIT) && defined(RT) && !defined(ADD))
	vec3 lit, lit0, spec_lit, spec_lit0;
	float char_i;
	ms2_character(world_pos, char_n, char_v, char_ht, char_fwd, amb, dif, lit, lit0, spec_lit, spec_lit0, char_i);
	spec_lit *= mat_specular * char_gloss;
	spec_lit0 *= mat_specular * char_gloss;
#endif
#endif
#if defined(LIT) && defined(RT) && !defined(ADD) && defined(CHAR_LIGHT)
	// character_lit's split for the path tracer: the light follows the camera, so it stays analytic in the emission (the
	// traced sun leaves the mesh out, Field.KeyLitLayer), less the ambient share the traced sky stands for; the field's
	// point lights and lamps are traced
	{
		vec3 ld, rd;
		ms2_char_dirs(char_fwd, ld, rd);
		float ki, krim, kband, kspec;
		ms2_char_sun(char_n, char_v, char_ht, ld, rd, ki, krim, kband, kspec);
		vec3 sky_part = (ms2_ambient * amb + ms2_sun_ambient * (1.0 - ki) * dif) * t.rgb;
		vec3 full = emissive * t.rgb + sky_part + ms2_sun_color * (vec3(ki) + sss_color * kband) * dif * t.rgb;
		vec3 extra = spec + ms2_sun_specular * kspec * mat_specular * char_gloss;
		if (has_glow) {
			extra += map_sample(glow_tex, 2, glow_uv).rgb * color_boost;
		}
		if (night_glow.x > 0.0 && ms2_night_glow > 0.0) {
			float nm = night_glow.y < 0.0 ? 1.0 : smoothstep(night_glow.y, night_glow.z, max(max(t.r, t.g), t.b));
			extra += t.rgb * (night_glow.x * ms2_night_glow * nm);
		}
		EMISSION = max(ms2_rt_lin(full) - ms2_rt_lin(sky_part), vec3(0.0)) + ms2_rt_lin(extra);
	}
	EMISSION_INDIRECT = rt_lamp_part == 2 ? clamp(1.0 - ms2_night_glow, 0.0, 1.0) : (rt_lamp_part == 1 ? 0.0 : 1.0);
	ALBEDO = clamp(ms2_rt_lin(dif * t.rgb), 0.0, 1.0);
	ROUGHNESS = specular_on ? 0.6 : 1.0;
	METALLIC = 0.0;
	SPECULAR = 0.0;
#ifdef BLEND
	ALPHA = a;
#endif
#elif defined(LIT) && defined(RT) && !defined(ADD)
	// Path traced: the albedo is lit by the field's traced lights (sun, map point and spot lights, the ambient as the
	// sky, Field.Pt.cs); the material's own emissive, glow map and environment specular are emission. Linear outputs;
	// the client fog is applied on the traced image (PtEncode), the hit shaders write no FOG.
	// One albedo for every traced light, while the client lights its ambient with the ambient colour and the sun with the
	// diffuse: their mix weighted by the field's ambient and sun (the diffuse when the two are the same)
	vec3 w = ms2_ambient + ms2_sun_color;
	vec3 m = mix(dif, (ms2_ambient * amb + ms2_sun_color * dif) / max(w, vec3(1e-4)), step(vec3(1e-4), w));
	vec3 alb = clamp(ms2_rt_lin(m * t.rgb), 0.0, 1.0);
	// the day and night cycle's terms as in the raster form below: the lamp part's night glow and the env highlight's
	// tone (per-vertex lit copies only; the per-pixel ones took the sun's specular, which carries the cycle's tint)
	if (per_vertex()) {
		spec *= ms2_env_tone;
	}
	vec3 e = emissive * t.rgb + spec;
	if (has_glow) {
		e += map_sample(glow_tex, 2, glow_uv).rgb;
	}
	if (night_glow.x > 0.0 && ms2_night_glow > 0.0) {
		float nm = night_glow.y < 0.0 ? 1.0 : smoothstep(night_glow.y, night_glow.z, max(max(t.r, t.g), t.b));
		e += t.rgb * (night_glow.x * ms2_night_glow * nm);
	}
	// The client adds the glow, emissive and specular to the lit colour in gamma space (c above), so the traced sum of
	// linear(lit) and linear(e) would draw a glowing pixel darker than the client's. The pixel's self-lit share
	// f = max(e) / max(lit + e) of the client's colour is drawn as the client draws it: that share of the albedo becomes
	// the analytic lit colour as emission, and the emission adds the linear step from the lit colour to the client's sum,
	// linear(lit + e) - linear(lit). A pixel without glow (f = 0) is all traced, a fully glowing one (f = 1) all the
	// client's. Pixels with nothing to add skip the light loop.
	EMISSION = vec3(0.0);
	if (any(greaterThan(e, vec3(0.0)))) {
		vec3 lit, lit0;
		ms2_light(world_pos, normalize(world_normal), amb, dif, lit, lit0);
		vec3 b = max(lit - emissive, vec3(0.0)) * t.rgb;
		vec3 s = b + e;
		float f = clamp(max(e.r, max(e.g, e.b)) / max(max(s.r, max(s.g, s.b)), 1e-4), 0.0, 1.0);
		EMISSION = ms2_rt_lin(s) - (1.0 - f) * ms2_rt_lin(b);
		alb *= 1.0 - f;
	}
	EMISSION_INDIRECT = rt_lamp_part == 2 ? clamp(1.0 - ms2_night_glow, 0.0, 1.0) : (rt_lamp_part == 1 ? 0.0 : 1.0);
	ALBEDO = alb;
	ROUGHNESS = 1.0;
	METALLIC = 0.0;
	SPECULAR = 0.0;
#ifdef BLEND
	ALPHA = a;
#endif
#else
#ifndef CHAR_LIGHT
	vec3 lit, lit0;
#ifdef LIGHTS
	if (per_vertex()) {
		lit = vert_lit;
		lit0 = vert_lit0;
	} else
#endif
	ms2_light(world_pos, normalize(world_normal), amb, dif, lit, lit0);
#endif
	vec3 c = lit * t.rgb;
	vec3 c0 = lit0 * t.rgb;
	float sky_keep = 1.0;   // the share the traced occlusion left of the ambient (the night's sky visibility takes it)
#ifdef OPAQUE
#ifndef CASTER
	// the ray traced ambient occlusion (the opaque form only, the one in the depth it traces from): the ambient terms lose
	// their occluded share, the world ambient and the sun's ambient (all of it in the sun's shadow, its 1 - N.L part in
	// the sun); the sun's direct term, the point lights, emission, glow and specular keep theirs. Per-vertex lit copies (no
	// sun shadow received) take none: their ambient share is folded into vert_lit and a per-pixel split would not match it
	bool ao_here = ms2_ao_rt > 0.5;
#ifdef LIT
	ao_here = ao_here && !per_vertex();
#endif
	if (ao_here) {
		ivec2 ao_p = ivec2(FRAGCOORD.xy);
		if (all(lessThan(ao_p, textureSize(ms2_ao, 0)))) {
			float occ = 1.0 - texelFetch(ms2_ao, ao_p, 0).r;
			sky_keep = 1.0 - occ;
#ifdef CHAR_LIGHT
			float ao_ndl = min(char_i, 1.0);   // the sun's share here is the character light's intensity
#else
			float ao_ndl = max(dot(normalize(world_normal), -ms2_sun_dir), 0.0);
#endif
			vec3 amb0 = ms2_ambient * amb + dif * ms2_sun_ambient;
			c -= occ * (amb0 - dif * ms2_sun_ambient * ao_ndl) * t.rgb;
			c0 -= occ * amb0 * t.rgb;
		}
	}
#endif
#endif
#if !defined(CASTER) && !defined(ADD) && !defined(OWN_LIGHTS)
	// the night's sky visibility (our addition; the client has no night): the night ambient reaches a surface only from the
	// share of the sky it sees (SkyVisibility.Facing: the probe's open share plus 2/3 of its open direction along the
	// normal), as the path tracer's sky does, so a street between houses or under a canopy loses what its sky does not give.
	// The same ambient terms as the traced occlusion above, after its own share (sky_keep). The share the sky does not give
	// is taken in linear light, as the tracer's sky light adds: of the linear step the ambient adds to the rest of the
	// client's gamma colour, lin(c) - lin(c - ambient) (SkyVisibility.Seen); taken off the gamma colour itself it would
	// keep a surface seeing 60% of the sky at 0.6^2.4 of its ambient light. By day ms2_sky_night is 0 and nothing changes
	if (ms2_sky_night > 0.0) {
		vec3 sky_n = normalize(world_normal);
		vec3 sky_p = (world_pos + sky_n * ms2_sky_origin.w - ms2_sky_origin.xyz) * ms2_sky_scale;
		vec4 sky_v = texture(ms2_sky_vis, sky_p.xzy);   // the texture's depth is the field's height (SkySight: a slice a height)
		float sky_open = clamp(sky_v.x + (2.0 / 3.0) * dot(sky_v.yzw, sky_n), 0.0, 1.0);
		float sky_lose = ms2_sky_night * (1.0 - sky_open);
#ifdef CHAR_LIGHT
		float sky_ndl = min(char_i, 1.0);
#else
		float sky_ndl = max(dot(sky_n, -ms2_sun_dir), 0.0);
#endif
		vec3 sky_amb = ms2_ambient * amb + dif * ms2_sun_ambient;
		vec3 sky_l = ms2_lamp_lin(c), sky_r = ms2_lamp_lin(c - sky_keep * (sky_amb - dif * ms2_sun_ambient * sky_ndl) * t.rgb);
		c = ms2_lamp_gamma(sky_l - sky_lose * (sky_l - sky_r));
		vec3 sky_l0 = ms2_lamp_lin(c0), sky_r0 = ms2_lamp_lin(c0 - sky_keep * sky_amb * t.rgb);
		c0 = ms2_lamp_gamma(sky_l0 - sky_lose * (sky_l0 - sky_r0));
	}
#endif
#if defined(LIT) && !defined(ADD)
	// the lamps (ms2_lamps.gdshaderinc, at night only): their light on the albedo the traced form takes (above), added in
	// linear light to the client's colour as the tracer adds its lamps, the same in and out of the sun's shadow
#ifdef LAMP_TERM
	lamp_add = vec3(0.0);
	lamp_c0 = vec4(0.0, 0.0, 0.0, 1.0);
#endif
	if (ms2_lamp_dim > 0.0) {
		vec3 lamp = ms2_lamps(world_pos, normalize(world_normal));
		if (any(greaterThan(lamp, vec3(0.0)))) {
			vec3 lw = ms2_ambient + ms2_sun_color;
			vec3 lm = mix(dif, (ms2_ambient * amb + ms2_sun_color * dif) / max(lw, vec3(1e-4)), step(vec3(1e-4), lw));
			vec3 lamp_a = clamp(ms2_lamp_lin(lm * t.rgb), 0.0, 1.0);
			vec3 lamp_lit = lamp_a * lamp;
#ifdef LAMP_TERM
			lamp_c0.rgb = ms2_lamp_lin(c0);
			lamp_add = lamp_lit;
			lamp_alb = lamp_a * (ms2_lamp_dim * MS2_LAMP_GAIN);
#endif
			c = ms2_lamp_gamma(ms2_lamp_lin(c) + lamp_lit);
			c0 = ms2_lamp_gamma(ms2_lamp_lin(c0) + lamp_lit);
		}
	}
#endif
	if (has_glow) {
		vec3 g = map_sample(glow_tex, 2, glow_uv).rgb;
#ifdef CHAR_LIGHT
		g *= color_boost;
#endif
		c += g;
		c0 += g;
	}
#ifndef OWN_LIGHTS
	if (night_glow.x > 0.0 && ms2_night_glow > 0.0) {
		float nm = night_glow.y < 0.0 ? 1.0 : smoothstep(night_glow.y, night_glow.z, max(max(t.r, t.g), t.b));
		vec3 ng = t.rgb * (night_glow.x * ms2_night_glow * nm);
		c += ng;
		c0 += ng;
	}
	// the final colour is diffuse + specular (CompositeFinalRGBColor), before the fog; the shadow does not scale it.
	// The highlight the sun's specular left as it was (above) takes the cycle's tone (ms2_env_tone), after the glass opacity
#ifdef LIT
	if (per_vertex()) {
		spec *= ms2_env_tone;
	}
#else
	spec *= ms2_env_tone;
#endif
#endif
	c += spec;
	c0 += spec;
#ifdef CHAR_LIGHT
	c += spec_lit;
	c0 += spec_lit0;
#endif
	// Height fog (mapxblock heightfog), the engine's CalculateHeightFog fragment (NiStandardMaterialNodeLibrary, MS2 patch):
	// HeightFogOut = 1 above UpperZ, Weight * (z - LowerZ) / (UpperZ - LowerZ) + 1 - Weight between, 1 - Weight below LowerZ;
	// ApplyFog then lerps from the fog colour to the colour by it. Weight = percentage / 100 (ApplyEffect::SetFogEffect,
	// applyeffect.cpp:625-665). So the fog share is Weight * (1 - (z - LowerZ) / (UpperZ - LowerZ)), linear in height.
	// Not on additive meshes (dest blend ONE): the engine's descriptor sets HEIGHTFOG only for those that are not
	// (NiStandardMaterial.cpp:687-697). The depth fog (ms2_fog.gdshaderinc) follows, for every blend mode; a fog-off mesh
	// (no_fog) has a zero share.
#ifdef OWN_LIGHTS
	float hf = 0.0;
#else
	float hf = ms2_hfog_share(world_pos.y, ms2_hfog);
#endif
#ifndef ADD
	c = mix(c, ms2_hfog_color, hf);
	c0 = mix(c0, ms2_hfog_color, hf);
#ifdef LAMP_TERM
	lamp_c0.a = 1.0 - hf;
#endif
#endif
	vec4 fog_out = vec4(ms2_fog_color, fog_share);
#ifndef FADE
	// a faded mesh draws a TransparencyStandardMaterial in its place (FieldFade), which has no boost
	if (alpha_boost) {
		// the depth fog here, then the boost and the target's saturation (Godot's float target saturates nothing).
		// STILL-OPEN: the client saturates lerp(c0, c, shadow) * k once, after the lighting (ms2materialnodelibrary.cpp:839-846);
		// the lit forms saturate c and c0 each, because Godot splits them into EMISSION and DIFFUSE_LIGHT and allows no clamp
		// after light(). So a boosted lit pixel between full sun and full shadow can draw darker than the client's.
		float k = a > 1.0 ? a : 1.0;
		c = clamp(mix(c, ms2_fog_color, fog_share) * k, 0.0, 1.0);
		c0 = clamp(mix(c0, ms2_fog_color, fog_share) * k, 0.0, 1.0);
#ifdef LAMP_TERM
		lamp_c0.a *= (1.0 - fog_share) * k;
#endif
		a = min(a, 1.0);
		fog_out = vec4(0.0);
	}
#endif
#if defined(LIT) && defined(RT)
	// additive forms traced: the analytic colour as linear emission
	ALBEDO = vec3(0.0);
	EMISSION = ms2_rt_lin(c);
	EMISSION_INDIRECT = rt_lamp_part == 2 ? clamp(1.0 - ms2_night_glow, 0.0, 1.0) : (rt_lamp_part == 1 ? 0.0 : 1.0);
#elif defined(LIT)
	// lit forms: everything but the sun is emission; the sun's share comes back in light(), times its shadow. Out of the
	// shadow the sum is c, the formula above; in full shadow it is c0, the sun ambient alone (MS2Light above). In between
	// Godot's shadow factor interpolates the two, as the client's Shadow term does.
	EMISSION = c0;
	sun_share = c - c0;
	ALBEDO = vec3(1.0);
	ROUGHNESS = 1.0;
#else
	ALBEDO = c;
#endif
#ifdef BLEND
	ALPHA = a;
#endif
#ifndef RT
	FOG = fog_out;
#endif
#if defined(SHELL) && !defined(RT)
	ALPHA = 0.0;
#endif
#endif
#endif
}

#ifdef LIT
// Only the sun's shadow is read here: the shader's own sun term (sun_share) is scaled by it. Field.cs makes no other
// Godot light that reaches field meshes (FieldLights draws the point and spot lights in ms2_lights.gdshaderinc).
void light() {
	if (LIGHT_IS_DIRECTIONAL) {
		// The traced visibility is the opaque surface's (the static world); the map then holds only the moving casters
		// (characters, props, actors), so the opaque forms take the darker of the two. Blended draws keep the map's term.
#if defined(FADE)
		float att = ATTENUATION;
#elif defined(ADD)
		float att = ATTENUATION;
#elif defined(BLEND)
		float att = ATTENUATION;
#else
		float att = ATTENUATION;
		// past the traced texture's edge (the frame a view grows, before the bigger one is bound) the map's term alone
		ivec2 vp = ivec2(FRAGCOORD.xy);
		if (ms2_sun_rt > 0.5 && all(lessThan(vp, textureSize(ms2_sun_vis, 0)))) att = min(texelFetch(ms2_sun_vis, vp, 0).r, att);
#endif
		DIFFUSE_LIGHT += sun_share * mix(1.0, att, ms2_receive);
	}
#ifdef LAMP_TERM
	// A lamp shadow (game/scripts/LampShadows.cs): an omni light at a grid lamp with its shadow map, its colour coding the
	// lamp (r / (r + g) = (id + 0.5) / 256) and the slot's fade (b / (r + g)); its attenuation, the engine's omni window
	// (1 - (d / range)^4)^2 at no decay times the shadow, takes the place of that lamp's window in the light fragment() added
	// (ms2_lamp_at), by the fade and by the share of the lamp's exact light the pixel's cell takes (ms2_lamp_taken: toward an
	// edge the next cell leaves the lamp out at, the light fades to the cells' shared left-out light, unshadowed both sides);
	// the lamp's own-model share stays (the map leaves the lamp's own model out, whose shut-in the share already holds). The engine's own light from it is not used. Only in the LAMP_SHADOW forms, which
	// ModelBuilder.LampShadowForm picks while the lamps light: the term costs by day just by being here, with no omni shown.
	else if (any(greaterThan(lamp_add, vec3(0.0)))) {
		vec3 lc = LIGHT_COLOR;
		float rg = lc.r + lc.g;
		int id = rg > 0.0 ? int(lc.r / rg * 256.0) : -1;
		float taken = id >= 0 ? ms2_lamp_taken(world_pos, id) : 0.0;
		if (taken > 0.0) {
			vec4 la = texelFetch(ms2_lamp_table, ivec2(id, 0), 0), lb = texelFetch(ms2_lamp_table, ivec2(id, 1), 0),
				lv = texelFetch(ms2_lamp_table, ivec2(id, 2), 0), lf = texelFetch(ms2_lamp_table, ivec2(id, 3), 0);
			vec3 to = la.xyz - world_pos;
			float d2 = dot(to, to), r2 = la.w * la.w;
			if (d2 < r2) {
				float x = d2 / r2, w = 1.0 - x * x;
				float d = max(sqrt(d2), 1e-6);
				float ndl = max(dot(to, normalize(world_normal)), 0.0) / d;
				float seen = ms2_lamp_seen(lv, lf, to, d);
				vec3 lost = lamp_alb * lb.rgb * (ndl / max(d2, lb.w * lb.w) * seen * max(w * w - ATTENUATION, 0.0) * (lc.b / rg) * taken);
				vec3 had = lamp_c0.rgb + lamp_add;
				DIFFUSE_LIGHT += (ms2_lamp_gamma(lamp_c0.rgb + max(lamp_add - lost, vec3(0.0))) - ms2_lamp_gamma(had)) * lamp_c0.a;
			}
		}
	}
#endif
}
#endif
