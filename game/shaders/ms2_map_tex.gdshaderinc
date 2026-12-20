// A texture map's sample through its NiTexturingProperty clamp and filter modes (NifModel TexMap.Clamp / Filter): the client
// sets both on the map's texture stage (MS2FragmentShader::PrepareTextureStage, ms2fragmentshader.cpp:462, :681-682;
// NiDX9FragmentShader::SetupTextures, NiDX9FragmentShader.cpp:487; ms_akD3DFilterMapping, NiDX9Renderer.cpp:2197-2217).
// cl: bit 0 clamps S, bit 1 clamps T (CLAMP addressing). fl: NEAREST (0) point and BILERP (1) linear read the top level
// only, TRILERP (2) blends the two mip levels the footprint falls between, and 3 is TRILERP on an anisotropic sampler (the
// model shaders' maps). A clamped axis holds the coordinate half a texel of the level read inside the edge, which is what
// CLAMP addressing reads; a wrapped trilinear map takes the sampler as it is. The effect meshes (EffectInstance.MapDecl)
// and the model shaders (character_lit, field_lit, field_glow, outline_mask) share it.
vec2 map_hold(vec2 o, int cl, ivec2 size) {
	vec2 h = 0.5 / vec2(max(size, ivec2(1)));
	if ((cl & 1) != 0) {
		o.x = clamp(o.x, h.x, 1.0 - h.x);
	}
	if ((cl & 2) != 0) {
		o.y = clamp(o.y, h.y, 1.0 - h.y);
	}
	return o;
}

// the two mip levels around level l, each read at the coordinate held inside that level's edge
vec4 map_lod2(sampler2D s, vec2 o, int cl, float l) {
	float l0 = floor(l);
	vec4 c = textureLod(s, map_hold(o, cl, textureSize(s, int(l0))), l0);
	return l > l0 ? mix(c, textureLod(s, map_hold(o, cl, textureSize(s, int(l0) + 1)), l0 + 1.0), l - l0) : c;
}

// A clamped map on an anisotropic sampler. Where no tap of the footprint reaches a clamped edge (half the pixel's uv extent
// plus a texel of the coarser level read, inside it), the wrapped sampler reads what the clamped one would: the sample
// with the pixel's own derivatives, anisotropic as it is. Nearer the edge or past it, the footprint's taps are read along
// its long axis, each held inside the edge on the sampler's own level (textureQueryLod: the level the anisotropic read
// takes). Their count is the one the sampler takes: the anisotropic read lowers the level by log2 of its taps from the
// level of the footprint's long axis, so 2^(long axis level - queried level), rounded, at most the footprint's length over
// its width and 16 (one with anisotropy off, or where the footprint is round). A single held read there would draw the
// long footprint with one sharp tap (aliasing in the distance at a grazing angle).
bool map_inside(vec2 o, int cl, vec2 dx, vec2 dy, vec2 n, float l) {
	vec2 band = 0.5 * max(abs(dx), abs(dy)) + exp2(ceil(l)) / n;
	return ((cl & 1) == 0 || (o.x >= band.x && o.x <= 1.0 - band.x)) && ((cl & 2) == 0 || (o.y >= band.y && o.y <= 1.0 - band.y));
}

// the footprint's taps (map_aniso) and its long axis in uv
int map_taps(vec2 dx, vec2 dy, vec2 n, vec2 q, out vec2 major) {
	float lx = length(dx * n), ly = length(dy * n);
	major = lx >= ly ? dx : dy;
	float taps = min(exp2(log2(max(max(lx, ly), 1e-6)) - q.y), max(lx, ly) / max(min(lx, ly), 1e-6));
	return clamp(int(round(taps)), 1, 16);
}

vec4 map_aniso(sampler2D s, vec2 o, int cl) {
	vec2 dx = dFdx(o), dy = dFdy(o);
	vec2 n = vec2(max(textureSize(s, 0), ivec2(1)));
	vec2 q = textureQueryLod(s, o);
	if (map_inside(o, cl, dx, dy, n, q.x)) {
		return textureGrad(s, o, dx, dy);
	}
	vec2 major;
	int k = map_taps(dx, dy, n, q, major);
	vec4 acc = vec4(0.0);
	for (int i = 0; i < k; i++) {
		acc += map_lod2(s, o + major * ((float(i) + 0.5) / float(k) - 0.5), cl, q.x);
	}
	return acc / float(k);
}

vec4 map_tex(sampler2D s, vec2 o, int cl, int fl) {
	if (fl == 0) {
		vec2 n = vec2(max(textureSize(s, 0), ivec2(1)));
		return textureLod(s, (floor(map_hold(o, cl, textureSize(s, 0)) * n) + 0.5) / n, 0.0);
	}
	if (fl == 1) {
		return textureLod(s, map_hold(o, cl, textureSize(s, 0)), 0.0);
	}
	if (cl == 0) {
		return texture(s, o);
	}
#ifdef RT
	// the traced stages have no textureQueryLod (engine fork bug 6: a compile error): the top level, held
	return textureLod(s, map_hold(o, cl, textureSize(s, 0)), 0.0);
#else
	return fl == 3 ? map_aniso(s, o, cl) : map_lod2(s, o, cl, textureQueryLod(s, o).x);
#endif
}

// The same read on a layer of a texture array (the flipbooks' frames, field_lit flip_tex, character_lit and field_glow
// flip_base_tex / flip_glow_tex, all anisotropic; fl as map_tex, 2 taken as 3): NiFlipController::UpdateValue
// (NiFlipController.cpp:167-210) only swaps the map's texture, so the frame draws through the map's own clamp and filter
// modes as the stored texture does.
vec4 map_lod2_layer(sampler2DArray s, vec3 o, int cl, float l) {
	float l0 = floor(l);
	vec4 c = textureLod(s, vec3(map_hold(o.xy, cl, textureSize(s, int(l0)).xy), o.z), l0);
	return l > l0 ? mix(c, textureLod(s, vec3(map_hold(o.xy, cl, textureSize(s, int(l0) + 1).xy), o.z), l0 + 1.0), l - l0) : c;
}

vec4 map_tex_layer(sampler2DArray s, vec3 o, int cl, int fl) {
	if (fl == 0) {
		vec2 n = vec2(max(textureSize(s, 0).xy, ivec2(1)));
		return textureLod(s, vec3((floor(map_hold(o.xy, cl, textureSize(s, 0).xy) * n) + 0.5) / n, o.z), 0.0);
	}
	if (fl == 1) {
		return textureLod(s, vec3(map_hold(o.xy, cl, textureSize(s, 0).xy), o.z), 0.0);
	}
	if (cl == 0) {
		return texture(s, o);
	}
#ifdef RT
	return textureLod(s, vec3(map_hold(o.xy, cl, textureSize(s, 0).xy), o.z), 0.0);
#else
	vec2 dx = dFdx(o.xy), dy = dFdy(o.xy);
	vec2 n = vec2(max(textureSize(s, 0).xy, ivec2(1)));
	vec2 q = textureQueryLod(s, o.xy);
	if (map_inside(o.xy, cl, dx, dy, n, q.x)) {
		return textureGrad(s, o, dx, dy);
	}
	vec2 major;
	int k = map_taps(dx, dy, n, q, major);
	vec4 acc = vec4(0.0);
	for (int i = 0; i < k; i++) {
		acc += map_lod2_layer(s, vec3(o.xy + major * ((float(i) + 0.5) / float(k) - 0.5), o.z), cl, q.x);
	}
	return acc / float(k);
#endif
}
