// The client's outline mask pass (MS2ForceColorMaterial, ms2forcecolormaterial.cpp:20-41, @0x142776f60;
// MS2OutlinePreProcessor::PreRenderProcessList, ms2outlinepreprocessor.cpp:128-136): MS2ForceColorMaterial
// inherits MS2StandardMaterial (keeping the standard vertex pipeline: skinning, morphs, billboards, UV transforms,
// plus opacity and base-map alpha testing) and overrides HandleMS2FinalPixelOutputs only to run HandleAlphaTest
// and output ForceForcedColor (green for colour index 1, black for the local player's silhouette).
// Used by FieldInteractDraws per surface when a surface tests alpha, morphs, billboards or uses baked skinning;
// plain opaque static surfaces share flat unshaded StandardMaterial3D instances.
shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, fog_disabled;

uniform vec3 force_color = vec3(0.0, 1.0, 0.0);
uniform sampler2D base_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_tex = false;
uniform bool base_uv2 = false;
uniform bool alpha_test = false;
uniform float alpha_ref = 0.5;
// clip above / below / equal to alpha_ref, as field_lit (SCM_DEF_ALPHA_TEST_FUNC)
uniform vec3 alpha_clip = vec3(0.0, 1.0, 0.0);
#include "res://shaders/field_uv.gdshaderinc"
#ifdef BAKED_SKIN
#include "res://shaders/ms2_bake_skin.gdshaderinc"
#endif
#include "res://shaders/field_billboard.gdshaderinc"
#include "res://shaders/field_morph.gdshaderinc"
uniform float mat_alpha = 1.0;
#define ALPHA_ANIM_TIME anim_time()
#include "res://shaders/ms2_alpha_anim.gdshaderinc"
// where the vertex alpha comes from: 0 none, 1 CUSTOM0 (field meshes), 2 COLOR (character meshes); vc_opacity: it is the opacity
uniform int vc_source = 0;
uniform bool vc_opacity = false;

varying vec2 base_uv;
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
		VERTEX = (bb_matrix(MODEL_MATRIX, MAIN_CAM_INV_VIEW_MATRIX) * vec4(VERTEX, 1.0)).xyz;
	}
	base_uv = map_uv(0, base_uv2 ? UV2 : UV);
	valpha = vc_source == 1 ? CUSTOM0.a : vc_source == 2 ? COLOR.a : 1.0;
}

void fragment() {
	float a = (!has_tex ? 1.0 : map_sample(base_tex, 0, base_uv).a)
		* (vc_opacity && vc_source != 0 ? valpha : (alpha_anim_count > 0 ? alpha_anim() : mat_alpha));
	if (alpha_test && (alpha_clip.x > 0.5 && a > alpha_ref || alpha_clip.y > 0.5 && a < alpha_ref || alpha_clip.z > 0.5 && a == alpha_ref)) {
		discard;
	}
	ALBEDO = force_color;
}
