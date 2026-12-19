// A texture map's sample through its NiTexturingProperty clamp and filter modes (NifModel TexMap.Clamp / Filter): the client
// sets both on the map's texture stage (MS2FragmentShader::PrepareTextureStage, ms2fragmentshader.cpp:462, :681-682;
// NiDX9FragmentShader::SetupTextures, NiDX9FragmentShader.cpp:487; ms_akD3DFilterMapping, NiDX9Renderer.cpp:2197-2217).
// cl: bit 0 clamps S, bit 1 clamps T (CLAMP addressing). fl: NEAREST (0) point and BILERP (1) linear read the top level
// only, TRILERP (2) blends the two mip levels the footprint falls between. A clamped axis holds the coordinate half a texel
// of the level read inside the edge, which is what CLAMP addressing reads; a wrapped trilinear map takes the sampler as it
// is. The effect meshes (EffectInstance.MapDecl) and the model shaders (character_lit, field_lit, field_glow) share it.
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
	float l = textureQueryLod(s, o).x, l0 = floor(l);
	vec4 c = textureLod(s, map_hold(o, cl, textureSize(s, int(l0))), l0);
	return l > l0 ? mix(c, textureLod(s, map_hold(o, cl, textureSize(s, int(l0) + 1)), l0 + 1.0), l - l0) : c;
#endif
}
