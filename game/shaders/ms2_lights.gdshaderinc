// The field's point and spot lights, as the client's light fragments evaluate each one per pixel: MS2Light for the
// standard materials (ms2materialnodelibrary.cpp:23-358); for the character materials MS2CharacterLight (:1084-1440), MS2CharacterSkinLight (:2084)
// with LambSkin (:3244-3446) and MS2CharacterHairLight (:2853), in ms2_char_light.gdshaderinc. With the engine's constants (NiD3DShaderConstantManager, NiD3DShaderConstantMap.cpp:3187-3530):
//   LightDiffuse / LightAmbient / LightSpecular = the light's colour * dimmer
//   LightAttenuation = (constant, linear, quadratic); "Range is not implemented": the range only picks the receivers
//   LightSpotAttenuation = (cos inner, cos outer, exponent), the angles being half angles in degrees (NiSpotLight.inl:23-48)
//   Attenuate = 1 / max(1, C + L d + Q d^2); a spot multiplies saturate((cos a - cos outer) / (cos inner - cos outer))
//   raised to the exponent (0 where that is 0), a = the angle between the light's direction and the pixel.
// No shadow map from these lights (FieldLights), so the fragments' Shadow input keeps its default 1.0
// (ms2materialnodelibrary.cpp:88-93).
// Light data comes from FieldLights as global vec4 uniforms, ms2_l<light>_<row>, six rows per light:
//   0 position.xyz (Godot space), flags (1 spot, 2 the ambient colour is not black, 4 a night lamp, 8 one of the field's own)   1 diffuse * dimmer, constant
//   2 ambient * dimmer, linear                              3 specular * dimmer, quadratic
//   4 direction.xyz, cos outer                              5 cos inner, exponent
// Godot has no array global uniforms, so each row is its own and the loops over the lights are written out per light
// (ms2_point_lights here, ms2_char_lights in ms2_char_light.gdshaderinc, ms2_std_lights in character_lit), each stopping at ms2_light_count.
global uniform float ms2_light_count;
global uniform vec4 ms2_l0_0;
global uniform vec4 ms2_l0_1;
global uniform vec4 ms2_l0_2;
global uniform vec4 ms2_l0_3;
global uniform vec4 ms2_l0_4;
global uniform vec4 ms2_l0_5;
global uniform vec4 ms2_l1_0;
global uniform vec4 ms2_l1_1;
global uniform vec4 ms2_l1_2;
global uniform vec4 ms2_l1_3;
global uniform vec4 ms2_l1_4;
global uniform vec4 ms2_l1_5;
global uniform vec4 ms2_l2_0;
global uniform vec4 ms2_l2_1;
global uniform vec4 ms2_l2_2;
global uniform vec4 ms2_l2_3;
global uniform vec4 ms2_l2_4;
global uniform vec4 ms2_l2_5;
global uniform vec4 ms2_l3_0;
global uniform vec4 ms2_l3_1;
global uniform vec4 ms2_l3_2;
global uniform vec4 ms2_l3_3;
global uniform vec4 ms2_l3_4;
global uniform vec4 ms2_l3_5;
global uniform vec4 ms2_l4_0;
global uniform vec4 ms2_l4_1;
global uniform vec4 ms2_l4_2;
global uniform vec4 ms2_l4_3;
global uniform vec4 ms2_l4_4;
global uniform vec4 ms2_l4_5;
global uniform vec4 ms2_l5_0;
global uniform vec4 ms2_l5_1;
global uniform vec4 ms2_l5_2;
global uniform vec4 ms2_l5_3;
global uniform vec4 ms2_l5_4;
global uniform vec4 ms2_l5_5;
global uniform vec4 ms2_l6_0;
global uniform vec4 ms2_l6_1;
global uniform vec4 ms2_l6_2;
global uniform vec4 ms2_l6_3;
global uniform vec4 ms2_l6_4;
global uniform vec4 ms2_l6_5;
global uniform vec4 ms2_l7_0;
global uniform vec4 ms2_l7_1;
global uniform vec4 ms2_l7_2;
global uniform vec4 ms2_l7_3;
global uniform vec4 ms2_l7_4;
global uniform vec4 ms2_l7_5;
global uniform vec4 ms2_l8_0;
global uniform vec4 ms2_l8_1;
global uniform vec4 ms2_l8_2;
global uniform vec4 ms2_l8_3;
global uniform vec4 ms2_l8_4;
global uniform vec4 ms2_l8_5;
global uniform vec4 ms2_l9_0;
global uniform vec4 ms2_l9_1;
global uniform vec4 ms2_l9_2;
global uniform vec4 ms2_l9_3;
global uniform vec4 ms2_l9_4;
global uniform vec4 ms2_l9_5;
global uniform vec4 ms2_l10_0;
global uniform vec4 ms2_l10_1;
global uniform vec4 ms2_l10_2;
global uniform vec4 ms2_l10_3;
global uniform vec4 ms2_l10_4;
global uniform vec4 ms2_l10_5;
global uniform vec4 ms2_l11_0;
global uniform vec4 ms2_l11_1;
global uniform vec4 ms2_l11_2;
global uniform vec4 ms2_l11_3;
global uniform vec4 ms2_l11_4;
global uniform vec4 ms2_l11_5;
global uniform vec4 ms2_l12_0;
global uniform vec4 ms2_l12_1;
global uniform vec4 ms2_l12_2;
global uniform vec4 ms2_l12_3;
global uniform vec4 ms2_l12_4;
global uniform vec4 ms2_l12_5;
global uniform vec4 ms2_l13_0;
global uniform vec4 ms2_l13_1;
global uniform vec4 ms2_l13_2;
global uniform vec4 ms2_l13_3;
global uniform vec4 ms2_l13_4;
global uniform vec4 ms2_l13_5;
global uniform vec4 ms2_l14_0;
global uniform vec4 ms2_l14_1;
global uniform vec4 ms2_l14_2;
global uniform vec4 ms2_l14_3;
global uniform vec4 ms2_l14_4;
global uniform vec4 ms2_l14_5;
global uniform vec4 ms2_l15_0;
global uniform vec4 ms2_l15_1;
global uniform vec4 ms2_l15_2;
global uniform vec4 ms2_l15_3;
global uniform vec4 ms2_l15_4;
global uniform vec4 ms2_l15_5;
global uniform vec4 ms2_l16_0;
global uniform vec4 ms2_l16_1;
global uniform vec4 ms2_l16_2;
global uniform vec4 ms2_l16_3;
global uniform vec4 ms2_l16_4;
global uniform vec4 ms2_l16_5;
global uniform vec4 ms2_l17_0;
global uniform vec4 ms2_l17_1;
global uniform vec4 ms2_l17_2;
global uniform vec4 ms2_l17_3;
global uniform vec4 ms2_l17_4;
global uniform vec4 ms2_l17_5;
global uniform vec4 ms2_l18_0;
global uniform vec4 ms2_l18_1;
global uniform vec4 ms2_l18_2;
global uniform vec4 ms2_l18_3;
global uniform vec4 ms2_l18_4;
global uniform vec4 ms2_l18_5;
global uniform vec4 ms2_l19_0;
global uniform vec4 ms2_l19_1;
global uniform vec4 ms2_l19_2;
global uniform vec4 ms2_l19_3;
global uniform vec4 ms2_l19_4;
global uniform vec4 ms2_l19_5;
global uniform vec4 ms2_l20_0;
global uniform vec4 ms2_l20_1;
global uniform vec4 ms2_l20_2;
global uniform vec4 ms2_l20_3;
global uniform vec4 ms2_l20_4;
global uniform vec4 ms2_l20_5;
global uniform vec4 ms2_l21_0;
global uniform vec4 ms2_l21_1;
global uniform vec4 ms2_l21_2;
global uniform vec4 ms2_l21_3;
global uniform vec4 ms2_l21_4;
global uniform vec4 ms2_l21_5;
global uniform vec4 ms2_l22_0;
global uniform vec4 ms2_l22_1;
global uniform vec4 ms2_l22_2;
global uniform vec4 ms2_l22_3;
global uniform vec4 ms2_l22_4;
global uniform vec4 ms2_l22_5;
global uniform vec4 ms2_l23_0;
global uniform vec4 ms2_l23_1;
global uniform vec4 ms2_l23_2;
global uniform vec4 ms2_l23_3;
global uniform vec4 ms2_l23_4;
global uniform vec4 ms2_l23_5;

// The own character's night light (our addition, not the client's: Field.DayNight, FieldLights.SetOwnLight): its world
// place (xyz) and reach (w; 0 = off), and its colour times the dimmer. A diffuse-only pool, N.L times (1 - d^2/reach^2)^2,
// nothing past the reach; with w 0 nothing at all. Field surfaces and every character in the field take it, the player's
// own model too (its head and shoulders sit just under the light); portrait and UI copies of a character (own_lights)
// do not. Raster only: under path tracing Field.Pt's traced light copy stands for it.
global uniform vec4 ms2_own_light;
global uniform vec3 ms2_own_light_color;

vec3 ms2_own_light_at(vec3 p, vec3 n) {
	if (ms2_own_light.w <= 0.0) { return vec3(0.0); }
	vec3 to = ms2_own_light.xyz - p;
	float d2 = dot(to, to), r2 = ms2_own_light.w * ms2_own_light.w;
	if (d2 >= r2) { return vec3(0.0); }
	float f = 1.0 - d2 / r2;
	return ms2_own_light_color * (f * f * max(dot(to, n), 0.0) * inversesqrt(max(d2, 1e-6)));
}

// The Attenuate of a light (rows r0-r5) at distance d along the unit vector l towards it.
float ms2_light_atten(vec4 r0, vec4 r1, vec4 r2, vec4 r3, vec4 r4, vec4 r5, vec3 l, float d) {
	float att = 1.0 / max(1.0, r1.w + r2.w * d + r3.w * d * d);
	if ((int(r0.w) & 1) != 0) {
		float ca = dot(-l, r4.xyz);
		float diff = r5.x - r4.w;
		// HLSL's saturate of x / 0 is 1 for x > 0 and 0 below
		float t = diff != 0.0 ? clamp((ca - r4.w) / diff, 0.0, 1.0) : (ca > r4.w ? 1.0 : 0.0);
		att *= t <= 0.0 ? 0.0 : pow(t, r5.y);
	}
	return att;
}

// A light (rows r0-r5) at world position p: the unit vector towards the light (l) and its Attenuate.
float ms2_light_at(vec3 p, vec4 r0, vec4 r1, vec4 r2, vec4 r3, vec4 r4, vec4 r5, out vec3 l) {
	vec3 to = r0.xyz - p;
	float d = length(to);
	l = to / max(d, 1e-6);
	return ms2_light_atten(r0, r1, r2, r3, r4, r5, l, d);
}

// One light's share of a field mesh's diffuse accumulator (MS2Light): LightDiffuse * max(0, N.L) * Attenuate
// + LightAmbient * (1 - max(0, N.L)). The ambient part is not attenuated.
vec3 ms2_point_light(vec3 p, vec3 n, vec4 r0, vec4 r1, vec4 r2, vec4 r3, vec4 r4, vec4 r5) {
	vec3 to = r0.xyz - p;
	float d = length(to);
	vec3 l = to / max(d, 1e-6);
	float ndl = max(dot(l, n), 0.0);
	bool amb = (int(r0.w) & 2) != 0;
	if (ndl <= 0.0 && !amb) {
		return vec3(0.0);   // adds nothing: N.L is 0 and the ambient colour black
	}
	vec3 sum = r1.rgb * (ndl * ms2_light_atten(r0, r1, r2, r3, r4, r5, l, d));
	if (amb) {
		sum += r2.rgb * (1.0 - ndl);
	}
	return sum;
}

// The lights' share of a field mesh's diffuse accumulator: every light not in the mask off.
vec3 ms2_point_lights(vec3 p, vec3 n, int off) {
	vec3 sum = vec3(0.0);
	int count = int(ms2_light_count);
	if (count < 1) { return sum; }
	if ((off & 1) == 0) { sum += ms2_point_light(p, n, ms2_l0_0, ms2_l0_1, ms2_l0_2, ms2_l0_3, ms2_l0_4, ms2_l0_5); }
	if (count < 2) { return sum; }
	if ((off & 2) == 0) { sum += ms2_point_light(p, n, ms2_l1_0, ms2_l1_1, ms2_l1_2, ms2_l1_3, ms2_l1_4, ms2_l1_5); }
	if (count < 3) { return sum; }
	if ((off & 4) == 0) { sum += ms2_point_light(p, n, ms2_l2_0, ms2_l2_1, ms2_l2_2, ms2_l2_3, ms2_l2_4, ms2_l2_5); }
	if (count < 4) { return sum; }
	if ((off & 8) == 0) { sum += ms2_point_light(p, n, ms2_l3_0, ms2_l3_1, ms2_l3_2, ms2_l3_3, ms2_l3_4, ms2_l3_5); }
	if (count < 5) { return sum; }
	if ((off & 16) == 0) { sum += ms2_point_light(p, n, ms2_l4_0, ms2_l4_1, ms2_l4_2, ms2_l4_3, ms2_l4_4, ms2_l4_5); }
	if (count < 6) { return sum; }
	if ((off & 32) == 0) { sum += ms2_point_light(p, n, ms2_l5_0, ms2_l5_1, ms2_l5_2, ms2_l5_3, ms2_l5_4, ms2_l5_5); }
	if (count < 7) { return sum; }
	if ((off & 64) == 0) { sum += ms2_point_light(p, n, ms2_l6_0, ms2_l6_1, ms2_l6_2, ms2_l6_3, ms2_l6_4, ms2_l6_5); }
	if (count < 8) { return sum; }
	if ((off & 128) == 0) { sum += ms2_point_light(p, n, ms2_l7_0, ms2_l7_1, ms2_l7_2, ms2_l7_3, ms2_l7_4, ms2_l7_5); }
	if (count < 9) { return sum; }
	if ((off & 256) == 0) { sum += ms2_point_light(p, n, ms2_l8_0, ms2_l8_1, ms2_l8_2, ms2_l8_3, ms2_l8_4, ms2_l8_5); }
	if (count < 10) { return sum; }
	if ((off & 512) == 0) { sum += ms2_point_light(p, n, ms2_l9_0, ms2_l9_1, ms2_l9_2, ms2_l9_3, ms2_l9_4, ms2_l9_5); }
	if (count < 11) { return sum; }
	if ((off & 1024) == 0) { sum += ms2_point_light(p, n, ms2_l10_0, ms2_l10_1, ms2_l10_2, ms2_l10_3, ms2_l10_4, ms2_l10_5); }
	if (count < 12) { return sum; }
	if ((off & 2048) == 0) { sum += ms2_point_light(p, n, ms2_l11_0, ms2_l11_1, ms2_l11_2, ms2_l11_3, ms2_l11_4, ms2_l11_5); }
	if (count < 13) { return sum; }
	if ((off & 4096) == 0) { sum += ms2_point_light(p, n, ms2_l12_0, ms2_l12_1, ms2_l12_2, ms2_l12_3, ms2_l12_4, ms2_l12_5); }
	if (count < 14) { return sum; }
	if ((off & 8192) == 0) { sum += ms2_point_light(p, n, ms2_l13_0, ms2_l13_1, ms2_l13_2, ms2_l13_3, ms2_l13_4, ms2_l13_5); }
	if (count < 15) { return sum; }
	if ((off & 16384) == 0) { sum += ms2_point_light(p, n, ms2_l14_0, ms2_l14_1, ms2_l14_2, ms2_l14_3, ms2_l14_4, ms2_l14_5); }
	if (count < 16) { return sum; }
	if ((off & 32768) == 0) { sum += ms2_point_light(p, n, ms2_l15_0, ms2_l15_1, ms2_l15_2, ms2_l15_3, ms2_l15_4, ms2_l15_5); }
	if (count < 17) { return sum; }
	if ((off & 65536) == 0) { sum += ms2_point_light(p, n, ms2_l16_0, ms2_l16_1, ms2_l16_2, ms2_l16_3, ms2_l16_4, ms2_l16_5); }
	if (count < 18) { return sum; }
	if ((off & 131072) == 0) { sum += ms2_point_light(p, n, ms2_l17_0, ms2_l17_1, ms2_l17_2, ms2_l17_3, ms2_l17_4, ms2_l17_5); }
	if (count < 19) { return sum; }
	if ((off & 262144) == 0) { sum += ms2_point_light(p, n, ms2_l18_0, ms2_l18_1, ms2_l18_2, ms2_l18_3, ms2_l18_4, ms2_l18_5); }
	if (count < 20) { return sum; }
	if ((off & 524288) == 0) { sum += ms2_point_light(p, n, ms2_l19_0, ms2_l19_1, ms2_l19_2, ms2_l19_3, ms2_l19_4, ms2_l19_5); }
	if (count < 21) { return sum; }
	if ((off & 1048576) == 0) { sum += ms2_point_light(p, n, ms2_l20_0, ms2_l20_1, ms2_l20_2, ms2_l20_3, ms2_l20_4, ms2_l20_5); }
	if (count < 22) { return sum; }
	if ((off & 2097152) == 0) { sum += ms2_point_light(p, n, ms2_l21_0, ms2_l21_1, ms2_l21_2, ms2_l21_3, ms2_l21_4, ms2_l21_5); }
	if (count < 23) { return sum; }
	if ((off & 4194304) == 0) { sum += ms2_point_light(p, n, ms2_l22_0, ms2_l22_1, ms2_l22_2, ms2_l22_3, ms2_l22_4, ms2_l22_5); }
	if (count < 24) { return sum; }
	if ((off & 8388608) == 0) { sum += ms2_point_light(p, n, ms2_l23_0, ms2_l23_1, ms2_l23_2, ms2_l23_3, ms2_l23_4, ms2_l23_5); }
	return sum;
}
