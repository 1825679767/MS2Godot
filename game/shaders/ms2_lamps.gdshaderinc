// The raster's lamp lights (Ms2.Formats.World.LampGrid, set by FieldLights.SetLamps): the field's lamps and glowing
// objects as the path tracer's physical lights, each the sphere of its lit parts falling off by the inverse square outside
// it, to the engine's omni range window (1 - (d / range)^4)^2, shut in where the lamp's own model stands around its head
// (LampGrid.Sight). A cell of the grid over the field's ground names the twelve lamps that light it most, so each pixel takes
// the lamps nearest to it, at most twelve, however many the field has; a cell whose twelve slots are all taken also holds
// the ground light of the lamps it leaves out at five by five points over it (LampGrid.Rest), which the pixel takes between
// the nearest four on what faces up.
// ms2_lamp_table: one texel column a lamp, row 0 its place (y-up) and reach, row 1 the brightness it gives a white surface
// facing it one field unit away (linear rgb, at full night) and its lit parts' radius, row 2 the share of it leaving its own
// model toward a direction d as x + yzw.d. ms2_lamp_grid: three texels a cell side by side, their bytes lamp indices plus one
// (0: none), brightest first. ms2_lamp_rest: a block of five by five texels a cell, the rgb of its points evenly from
// corner to corner, edges included, which the sampler's own filter takes between (one sample). ms2_lamp_cells: the grid's corner (x, z) and 1 / cell size.
// ms2_lamp_dim: the night share (times the HDR light scale) to the power 2.2, as the tracer's lamps take it; 0 by day and
// without lamps, which skips every lamp.
global uniform sampler2D ms2_lamp_table : filter_nearest;
global uniform sampler2D ms2_lamp_grid : filter_nearest;
global uniform sampler2D ms2_lamp_rest : filter_linear;
global uniform vec3 ms2_lamp_cells;
global uniform float ms2_lamp_dim;

// One lamp's light at p for unit normal n (LampGrid.At).
vec3 ms2_lamp_at(vec4 a, vec4 b, vec4 v, vec3 p, vec3 n) {
	vec3 to = a.xyz - p;
	float d2 = dot(to, to), r2 = a.w * a.w;
	if (d2 >= r2) { return vec3(0.0); }
	float x = d2 / r2, w = 1.0 - x * x;
	float d = max(sqrt(d2), 1e-6);
	float ndl = max(dot(to, n), 0.0) / d;
	float seen = clamp(v.x - dot(v.yzw, to) / d, 0.0, 1.0);
	return b.rgb * (seen * w * w * ndl / max(d2, b.w * b.w));
}

// The lamps' light at p for unit normal n (linear, the white surface's), the lamps of p's grid cell and those it leaves out.
vec3 ms2_lamps(vec3 p, vec3 n) {
	vec3 sum = vec3(0.0);
	if (ms2_lamp_dim <= 0.0) { return sum; }
	vec2 g = (p.xz - ms2_lamp_cells.xy) * ms2_lamp_cells.z;
	ivec2 c = ivec2(floor(g));
	ivec2 size = textureSize(ms2_lamp_grid, 0);
	if (any(lessThan(c, ivec2(0))) || c.x * 3 >= size.x || c.y >= size.y) { return sum; }
	ivec2 t = ivec2(c.x * 3, c.y);
	vec4 ids = texelFetch(ms2_lamp_grid, t, 0) * 255.0;
	for (int k = 0; k < 12; k++) {
		if (k > 0 && (k & 3) == 0) { ids = texelFetch(ms2_lamp_grid, t + ivec2(k >> 2, 0), 0) * 255.0; }
		int id = int(ids[k & 3] + 0.5) - 1;
		if (id < 0) { return sum * ms2_lamp_dim; }
		sum += ms2_lamp_at(texelFetch(ms2_lamp_table, ivec2(id, 0), 0), texelFetch(ms2_lamp_table, ivec2(id, 1), 0),
			texelFetch(ms2_lamp_table, ivec2(id, 2), 0), p, n);
	}
	// the cell's block (LampGrid.RestNodes a side, the grid texture's three texels a cell wide): from its first texel's
	// centre to its last's across the cell
	vec2 rest_size = vec2(float(size.x / 3 * 5), float(size.y * 5));
	vec3 rest = textureLod(ms2_lamp_rest, (vec2(c) * 5.0 + 0.5 + (g - vec2(c)) * 4.0) / rest_size, 0.0).rgb;
	return (sum + rest * clamp(n.y, 0.0, 1.0)) * ms2_lamp_dim;
}

// Whether lamp id lights p from p's grid cell (one of its twelve), as ms2_lamps takes it: the lamp shadows
// (game/scripts/LampShadows.cs, field_lit.gdshader light()) take their shadow off only a lamp the pixel took.
bool ms2_lamp_listed(vec3 p, int id) {
	vec2 g = (p.xz - ms2_lamp_cells.xy) * ms2_lamp_cells.z;
	ivec2 c = ivec2(floor(g));
	ivec2 size = textureSize(ms2_lamp_grid, 0);
	if (any(lessThan(c, ivec2(0))) || c.x * 3 >= size.x || c.y >= size.y) { return false; }
	ivec2 t = ivec2(c.x * 3, c.y);
	for (int k = 0; k < 3; k++) {
		vec4 ids = texelFetch(ms2_lamp_grid, t + ivec2(k, 0), 0) * 255.0;
		for (int j = 0; j < 4; j++) {
			int at = int(ids[j] + 0.5) - 1;
			if (at == id) { return true; }
			if (at < 0) { return false; }
		}
	}
	return false;
}

// The sRGB decode and encode the tracer's forms and PtEncode use: the lamps add in linear light to the client's gamma colour.
vec3 ms2_lamp_lin(vec3 c) {
	c = max(c, vec3(0.0));
	return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
}
vec3 ms2_lamp_gamma(vec3 c) {
	c = max(c, vec3(0.0));
	return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c));
}
