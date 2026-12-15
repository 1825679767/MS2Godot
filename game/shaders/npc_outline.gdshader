// The client's mesh outline (MS2RenderListProcessor::RenderOutlines @0x1414dce40, ms2renderlistprocessor.cpp:381-429): a mesh with
// a float extra data "outline width" above 0 is drawn first with OutlineMaterial and the stencil draw mode CW (the back faces),
// then again with its own material. OutlineMaterial's vertex part is the ExtractOutline fragment (ms2materialnodelibrary.cpp:629-715):
// the projected position pushed along the projected normal's xy by OutlineWidth * 2 in clip space (so the line shrinks with the
// distance), its pixel part writes the OutlineColor after the same HandleApplyFog and
// HandleAlphaTest every MS2 material runs (outlinematerial.cpp HandleMS2FinalPixelOutputs). It is an MS2StandardMaterial, so
// its vertex part still runs MS2StandardMaterial::HandleFinalVertexOutputs (ms2standardmaterial.cpp:804, the height fog
// when the descriptor has HEIGHTFOG) and HandleApplyFog lerps the height fog, then the depth fog. The trigger effect nif's outline sets width 3 and colour
// (1, 0.95, 0.5058) on every render object (PCBase::FUN_141678ad0, pcbase.cpp:4303-4311).
// Here: the mesh again, front faces culled, unshaded, the colour written as the gamma value as field_lit.gdshader, the height
// fog as character_lit's (off with height_fog, a surface whose material has HEIGHTFOG off), the depth fog of
// ms2_fog.gdshaderinc, and each surface's own base map alpha tested with its alpha_test / alpha_ref / alpha_clip (copied by
// NpcLayer.AddOutline from that surface's material).
// STILL-OPEN: the base map's UV transform is not followed.
shader_type spatial;
#include "res://shaders/ms2_fog.gdshaderinc"
#ifdef MS2_FOG_SHARE_PACKED
varying float fog_share;   // the include declares it otherwise
#endif
render_mode unshaded, cull_front, shadows_disabled, fog_disabled;

uniform float outline_width = 3.0;
uniform vec3 outline_colour = vec3(1.0, 0.95, 0.5058);
uniform sampler2D base_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_tex = false;
uniform bool alpha_test = false;
uniform float alpha_ref = 0.5;
// clip above / below / equal to alpha_ref, as field_lit.gdshader
uniform vec3 alpha_clip = vec3(0.0, 1.0, 0.0);
uniform float mat_alpha = 1.0;
// the height fog (mapxblock heightfog), as character_lit
global uniform vec3 ms2_hfog_color;
global uniform vec3 ms2_hfog;
uniform bool height_fog = true;
varying vec3 world_pos;

void vertex() {
	vec4 view = MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
	vec3 view_normal = mat3(MODELVIEW_MATRIX) * NORMAL;
	vec4 proj = PROJECTION_MATRIX * view;
	vec2 proj_normal = (mat3(PROJECTION_MATRIX) * view_normal).xy;
	float len = length(proj_normal);
	if (len > 0.00001) proj.xy += outline_width * (proj_normal / len) * 2.0;
	POSITION = proj;
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	fog_share = ms2_fog_share(VIEW_MATRIX, world_pos, CAMERA_VISIBLE_LAYERS);
}

void fragment() {
	float a = (has_tex ? texture(base_tex, UV).a : 1.0) * mat_alpha;
	if (alpha_test && (alpha_clip.x > 0.5 && a > alpha_ref || alpha_clip.y > 0.5 && a < alpha_ref || alpha_clip.z > 0.5 && a == alpha_ref)) {
		discard;
	}
	vec3 c = outline_colour;
	if ((CAMERA_VISIBLE_LAYERS & FOG_LAYER) != 0u && height_fog) {
		float hf = ms2_hfog.z * (1.0 - clamp((world_pos.y - ms2_hfog.y) / (ms2_hfog.x - ms2_hfog.y), 0.0, 1.0));
		c = mix(c, ms2_hfog_color, hf);
	}
	ALBEDO = mix(c, ms2_fog_color, fog_share);
}
