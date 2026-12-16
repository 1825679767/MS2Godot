// The field backdrop picture (backdrop.gdshader) with the day and night cycle's stars (FieldBackdrop.Stars), used only on a
// field the cycle runs on, from its first night. Small soft points on a fixed grid in the picture's texels, so they stay with
// the picture as it slides; only over the picture's light upper part (its sky, not its hills and towers), scaled by the
// night; and the moon disc (FieldBackdrop.Moon). Added before the gamma encode, as the picture's own colour.
shader_type canvas_item;

global uniform float ms2_hdr_2d;
uniform float stars = 0.0;
// the moon disc (FieldBackdrop.Moon): its centre in picture UV, its radius in picture texels, its strength (0: none); drawn
// from the game's own moon texture, turned pale, behind the picture's painted scenery (the same sky mask as the stars)
uniform vec4 moon = vec4(0.0);
uniform sampler2D moon_tex : filter_linear_mipmap, repeat_disable;
const vec3 MOON_TONE = vec3(0.93, 0.96, 1.0);
const float MOON_PALE = 0.8;
const float MOON_LIFT = 1.9;
const float HALO = 0.18;
// grid cell in picture texels, share of the cells holding a star, the point's radius range in cells
const float CELL = 26.0;
const float DENSITY = 0.22;
const vec2 RADIUS = vec2(0.035, 0.085);

float hash(vec2 p) {
	p = fract(p * vec2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return fract(p.x * p.y);
}

void fragment() {
	vec3 g = COLOR.rgb;
	// Under HDR 2D (UseHdr2D), COLOR.rgb enters linear and BGMode.Canvas copies the canvas without sRGB decode:
	// encode to sRGB first so stars/moon add in the same gamma space as SDR, then write gamma directly.
	if (ms2_hdr_2d > 0.5) {
		vec3 c = max(g, vec3(0.0));
		g = mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c));
	}
	if (stars > 0.0 || moon.w > 0.0) {
		vec3 pic = texture(TEXTURE, UV).rgb;
		if (ms2_hdr_2d > 0.5) {
			vec3 pc = max(pic, vec3(0.0));
			pic = mix(pc * 12.92, 1.055 * pow(pc, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), pc));
		}
		float luma = dot(pic, vec3(0.299, 0.587, 0.114));
		float sky = smoothstep(0.35, 0.65, luma) * (1.0 - smoothstep(0.45, 0.75, UV.y));
		vec2 p = UV / TEXTURE_PIXEL_SIZE / CELL;
		vec2 id = floor(p);
		float h = hash(id);
		if (h < DENSITY && sky > 0.0) {
			vec2 c = vec2(hash(id + 1.7), hash(id + 9.3)) * 0.7 + 0.15;
			float r = mix(RADIUS.x, RADIUS.y, hash(id + 4.1));
			float s = smoothstep(r, 0.0, length(fract(p) - c)) * mix(0.45, 1.0, hash(id + 6.9));
			g += vec3(0.85, 0.9, 1.0) * (s * stars * sky);
		}
		if (moon.w > 0.0) {
			vec2 d = (UV - moon.xy) / TEXTURE_PIXEL_SIZE / moon.z;
			float r = length(d);
			float behind = smoothstep(0.45, 0.7, luma);
			if (r < 1.0) {
				vec4 m = texture(moon_tex, d * 0.5 + 0.5);
				vec3 mrgb = m.rgb;
				if (ms2_hdr_2d > 0.5) {
					vec3 mc = max(mrgb, vec3(0.0));
					mrgb = mix(mc * 12.92, 1.055 * pow(mc, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), mc));
				}
				float l = dot(mrgb, vec3(0.299, 0.587, 0.114));
				vec3 c = mix(mrgb, l * MOON_TONE, MOON_PALE) * MOON_LIFT;
				g = mix(g, c, m.a * moon.w * behind);
			}
			g += MOON_TONE * (HALO * moon.w * behind * (1.0 - smoothstep(0.9, 2.6, r)));
		}
	}
	if (ms2_hdr_2d > 0.5) COLOR.rgb = g;
	else COLOR.rgb = mix(g * 12.92, 1.055 * pow(g, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), g));
}
