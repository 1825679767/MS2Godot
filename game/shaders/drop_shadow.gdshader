// The simple ground shadows of a field's dropped items in one draw (DropShadows): blob_shadow.gdshader with the strength of
// each square in its instance's custom data.
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled;

uniform sampler2D shadow_tex : filter_linear, repeat_disable;
varying flat float strength;

void vertex() {
	strength = INSTANCE_CUSTOM.x;
}

void fragment() {
	ALBEDO = vec3(0.0);
	ALPHA = texture(shadow_tex, UV).a * strength;
}
