// The client's character light: MS2CharacterLight (ms2materialnodelibrary.cpp:1336-1440), the light fragment of every mesh
// whose material is of type 1-3 (MS2CharacterMaterial, MS2CharacterSkinMaterial, MS2CharacterHairMaterial and their Chaos
// names, MS2StandardMaterial::Init, ms2standardmaterial.cpp:1816-1852). HandleMS2Light picks it by the material alone
// (:852-875), whatever holds the mesh, so character_lit (npcs, players, items) and field_lit's CHARACTER form (models placed
// in the field) both include this file. The including shader declares world lights (ms2_lights.gdshaderinc) and
// filter_sample(sampler, map, uv) before it.
uniform float color_boost = 1.0;
uniform float fresnel_boost = 5.0;
uniform float fresnel_exponent = 4.0;
uniform bool skin = false;
uniform vec3 sss_color = vec3(1.0, 0.2, 0.2);   // client defaults (rim light settings)
uniform float sss_power = 1.0;
uniform float light_pitch_deg = 30.0;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D hair_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_normal = false;
uniform bool has_hair = false;
uniform bool specular_on = false;
uniform vec3 mat_specular = vec3(0.0);
uniform float spec_power = 1.0;

// The normal map's normal (map 5) in the frame tg, bn, n.
vec3 ms2_char_normal(vec3 tg, vec3 bn, vec3 n, vec2 uv) {
	vec3 m = filter_sample(normal_tex, 5, uv).rgb * 2.0 - 1.0;
	return normalize(tg * m.x + bn * m.y + n * m.z);
}

// The hair's tangent from its tangent map (custom map 1); zero without one.
vec3 ms2_char_hair(vec3 tg, vec3 bn, vec2 uv) {
	if (!(specular_on && has_hair)) {
		return vec3(0.0);
	}
	vec2 d = filter_sample(hair_tex, 8, uv).rg * 2.0 - 1.0;
	return normalize(tg * d.x + bn * d.y);
}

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
void ms2_char_dirs(vec3 fwd, out vec3 light_dir, out vec3 rim_dir) {
	vec3 up = vec3(0.0, 1.0, 0.0);
	float h = length(fwd.xz);
	vec3 flat_dir = normalize(vec3(fwd.x, 0.0, fwd.z) + vec3(1e-5, 0.0, 0.0));
	float tilt = radians(light_pitch_deg);
	light_dir = flat_dir * cos(tilt) - up * (sin(tilt) * h);
	rim_dir = fwd * cos(tilt) + (flat_dir * (h * fwd.y) - up * (h * h)) * sin(tilt);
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

// The skin's LambSkin band (ms2materialnodelibrary.cpp:3385-3446) on the raw N.L.
float ms2_char_band(float ndl) {
	return max(0.0, smoothstep(-sss_power, 1.0, ndl) - smoothstep(0.0, 1.0, ndl));
}

// The sun through the character light: its intensity (the half-lambert term plus the rim), the rim, which every other light
// takes too, the skin band and the specular term. The light adds LightDiffuse * intensity * Shadow +
// LightAmbient * (1 - intensity * Shadow), the band and the specular times Shadow.
void ms2_char_sun(vec3 n, vec3 v, vec3 ht, vec3 light_dir, vec3 rim_dir, out float intensity, out float rim, out float band, out float spec) {
	vec3 l = -light_dir;
	float half_lambert = pow(0.5 * dot(l, n) + 0.5, 2.0);
	float fresnel = fresnel_boost * pow(1.0 - abs(dot(n, v)), fresnel_exponent);
	rim = max(0.0, -dot(rim_dir, n)) * fresnel;
	intensity = half_lambert + rim;
	band = skin ? ms2_char_band(dot(l, n)) : 0.0;
	spec = specular_on ? spec_term(l, n, v, ht, half_lambert) : 0.0;
}

// One field light (rows r0-r5) through the same fragment with its own vector and Attenuate: LightDiffuse and the specular
// times Attenuate, LightAmbient * (1 - intensity) unattenuated.
void ms2_char_light(vec3 p, vec3 n, vec3 v, vec3 ht, float rim, vec4 r0, vec4 r1, vec4 r2, vec4 r3, vec4 r4, vec4 r5,
		inout vec3 diffuse, inout vec3 spec_light) {
	vec3 pl;
	float att = ms2_light_at(p, r0, r1, r2, r3, r4, r5, pl);
	float hl = pow(0.5 * dot(pl, n) + 0.5, 2.0);
	float li = hl + rim;
	diffuse += r1.rgb * (li * att) + r2.rgb * (1.0 - li);
	if (skin) {
		diffuse += r1.rgb * sss_color * (ms2_char_band(dot(pl, n)) * att);
	}
	if (specular_on) {
		spec_light += r3.rgb * (spec_term(pl, n, v, ht, hl) * att);
	}
}

// The field's lights, each as ms2_char_light, up to ms2_light_count (ms2_lights.gdshaderinc: one call per light), without
// those whose bit is set in off (ms2_light_off: the lights that do not reach a placed copy; 0 for a character, which gets all).
void ms2_char_lights(vec3 p, vec3 n, vec3 v, vec3 ht, float rim, int off, inout vec3 diffuse, inout vec3 spec_light) {
	int count = int(ms2_light_count);
	if (count < 1) { return; }
	if ((off & 1) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l0_0, ms2_l0_1, ms2_l0_2, ms2_l0_3, ms2_l0_4, ms2_l0_5, diffuse, spec_light); }
	if (count < 2) { return; }
	if ((off & 2) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l1_0, ms2_l1_1, ms2_l1_2, ms2_l1_3, ms2_l1_4, ms2_l1_5, diffuse, spec_light); }
	if (count < 3) { return; }
	if ((off & 4) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l2_0, ms2_l2_1, ms2_l2_2, ms2_l2_3, ms2_l2_4, ms2_l2_5, diffuse, spec_light); }
	if (count < 4) { return; }
	if ((off & 8) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l3_0, ms2_l3_1, ms2_l3_2, ms2_l3_3, ms2_l3_4, ms2_l3_5, diffuse, spec_light); }
	if (count < 5) { return; }
	if ((off & 16) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l4_0, ms2_l4_1, ms2_l4_2, ms2_l4_3, ms2_l4_4, ms2_l4_5, diffuse, spec_light); }
	if (count < 6) { return; }
	if ((off & 32) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l5_0, ms2_l5_1, ms2_l5_2, ms2_l5_3, ms2_l5_4, ms2_l5_5, diffuse, spec_light); }
	if (count < 7) { return; }
	if ((off & 64) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l6_0, ms2_l6_1, ms2_l6_2, ms2_l6_3, ms2_l6_4, ms2_l6_5, diffuse, spec_light); }
	if (count < 8) { return; }
	if ((off & 128) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l7_0, ms2_l7_1, ms2_l7_2, ms2_l7_3, ms2_l7_4, ms2_l7_5, diffuse, spec_light); }
	if (count < 9) { return; }
	if ((off & 256) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l8_0, ms2_l8_1, ms2_l8_2, ms2_l8_3, ms2_l8_4, ms2_l8_5, diffuse, spec_light); }
	if (count < 10) { return; }
	if ((off & 512) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l9_0, ms2_l9_1, ms2_l9_2, ms2_l9_3, ms2_l9_4, ms2_l9_5, diffuse, spec_light); }
	if (count < 11) { return; }
	if ((off & 1024) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l10_0, ms2_l10_1, ms2_l10_2, ms2_l10_3, ms2_l10_4, ms2_l10_5, diffuse, spec_light); }
	if (count < 12) { return; }
	if ((off & 2048) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l11_0, ms2_l11_1, ms2_l11_2, ms2_l11_3, ms2_l11_4, ms2_l11_5, diffuse, spec_light); }
	if (count < 13) { return; }
	if ((off & 4096) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l12_0, ms2_l12_1, ms2_l12_2, ms2_l12_3, ms2_l12_4, ms2_l12_5, diffuse, spec_light); }
	if (count < 14) { return; }
	if ((off & 8192) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l13_0, ms2_l13_1, ms2_l13_2, ms2_l13_3, ms2_l13_4, ms2_l13_5, diffuse, spec_light); }
	if (count < 15) { return; }
	if ((off & 16384) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l14_0, ms2_l14_1, ms2_l14_2, ms2_l14_3, ms2_l14_4, ms2_l14_5, diffuse, spec_light); }
	if (count < 16) { return; }
	if ((off & 32768) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l15_0, ms2_l15_1, ms2_l15_2, ms2_l15_3, ms2_l15_4, ms2_l15_5, diffuse, spec_light); }
	if (count < 17) { return; }
	if ((off & 65536) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l16_0, ms2_l16_1, ms2_l16_2, ms2_l16_3, ms2_l16_4, ms2_l16_5, diffuse, spec_light); }
	if (count < 18) { return; }
	if ((off & 131072) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l17_0, ms2_l17_1, ms2_l17_2, ms2_l17_3, ms2_l17_4, ms2_l17_5, diffuse, spec_light); }
	if (count < 19) { return; }
	if ((off & 262144) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l18_0, ms2_l18_1, ms2_l18_2, ms2_l18_3, ms2_l18_4, ms2_l18_5, diffuse, spec_light); }
	if (count < 20) { return; }
	if ((off & 524288) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l19_0, ms2_l19_1, ms2_l19_2, ms2_l19_3, ms2_l19_4, ms2_l19_5, diffuse, spec_light); }
	if (count < 21) { return; }
	if ((off & 1048576) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l20_0, ms2_l20_1, ms2_l20_2, ms2_l20_3, ms2_l20_4, ms2_l20_5, diffuse, spec_light); }
	if (count < 22) { return; }
	if ((off & 2097152) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l21_0, ms2_l21_1, ms2_l21_2, ms2_l21_3, ms2_l21_4, ms2_l21_5, diffuse, spec_light); }
	if (count < 23) { return; }
	if ((off & 4194304) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l22_0, ms2_l22_1, ms2_l22_2, ms2_l22_3, ms2_l22_4, ms2_l22_5, diffuse, spec_light); }
	if (count < 24) { return; }
	if ((off & 8388608) == 0) { ms2_char_light(p, n, v, ht, rim, ms2_l23_0, ms2_l23_1, ms2_l23_2, ms2_l23_3, ms2_l23_4, ms2_l23_5, diffuse, spec_light); }
}
