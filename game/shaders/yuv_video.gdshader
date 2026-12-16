// A decoded movie frame: luma in TEXTURE, the half-size chroma planes in tex_cb / tex_cr (same UV, as the planes cover
// the same padded picture). BT.601 studio range to RGB.
shader_type canvas_item;

global uniform float ms2_hdr_2d;
uniform sampler2D tex_cb : filter_linear;
uniform sampler2D tex_cr : filter_linear;

void fragment() {
	float y = texture(TEXTURE, UV).r;
	float cb = texture(tex_cb, UV).r - 0.5;
	float cr = texture(tex_cr, UV).r - 0.5;
	float l = 1.164383 * (y - 0.062745);
	vec3 rgb = vec3(l + 1.596027 * cr, l - 0.391762 * cb - 0.812968 * cr, l + 2.017232 * cb);
	if (ms2_hdr_2d > 0.5) {
		vec3 s = clamp(rgb, 0.0, 1.0);
		rgb = mix(s / 12.92, pow((s + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), s));
	}
	COLOR = vec4(rgb, COLOR.a);
}
