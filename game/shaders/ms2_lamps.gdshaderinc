// The raster's lamp lights (Ms2.Formats.World.LampGrid, set by FieldLights.SetLamps): the field's lamps and glowing
// objects as the path tracer's physical lights, each the sphere of its lit parts falling off by the inverse square outside
// it, to the engine's omni range window (1 - (d / range)^4)^2, shut in where the lamp's own model stands around its head
// (LampGrid.Sight). A cell of the grid over the field's ground names the twenty-four lamps that light it most, so each pixel takes
// the lamps nearest to it, at most twenty-four, however many the field has. The light of lamps a cell leaves out stands at a
// lattice of points a quarter cell apart in layers a floor apart (LampGrid.Packed, Layers), which the pixel takes between the
// nearest eight: the light on a surface facing up (or down), +x or -x and +z or -z there, the three the normal points to, by
// the normal's x, y and z, a side face less by the normal's y times the tangent of how steeply its lamps lie under (or over)
// the point (LampGrid.Faces, Tilts, RestFacing), the up face less the side faces a surface facing up turns from, and a lamp the cell names fades to that toward an edge or corner a
// cell beside it leaves the lamp out at (LampGrid.Share): two cells give their shared edge the same light.
// ms2_lamp_table: one texel column a lamp, row 0 its place (y-up) and reach, row 1 the brightness it gives a white surface
// facing it one field unit away (linear rgb, at full night) and its lit parts' radius, row 2 the share of it leaving its own
// model toward a direction d as x + yzw.d (its canopy), row 3 the same of what its floor plate and post leave going down
// (LampGrid.PlateCut; the two clamped and multiplied). ms2_lamp_grid: twelve texels a cell side by side (LampGrid.Texels), the first six's
// bytes lamp indices plus one (0: none), brightest first, the next six's each slot's edges and corners it lights exactly
// (LampGrid.Masks). ms2_lamp_rest: the lattice's points' light on a surface facing up (rgb, RGB9E5), a texel a point, x and
// z four a cell from the grid's corner, a layer a height step (LampGrid.Wx, Wz, Ny), which the sampler's own filter takes
// between (one sample); ms2_lamp_pos_x, _neg_x, _pos_z, _neg_z and ms2_lamp_down: the same on surfaces facing +x, -x, +z,
// -z and down; ms2_lamp_tilt_under and _over: the side faces' lamps' angles under and over the points, +x, -x, +z, -z in r,
// g, b, a (unorm, 1 straight down or up).
// ms2_lamp_ends: where the up (r) and down (g) faces' light ends between a point's layer and the next (LampGrid.Ends, unorm,
// taken at the lower layer).
// ms2_lamp_cells: the grid's corner (x, z) and 1 / cell size. ms2_lamp_rise: the lowest layer's height and 1 / the height
// between layers (LampGrid.Y0, Rise).
// ms2_lamp_dim: the night share (times the HDR light scale) to the power 2.2, as the tracer's lamps take it; 0 by day and
// without lamps, which skips every lamp; the raster's lamps take it times MS2_LAMP_GAIN.
global uniform sampler2D ms2_lamp_table : filter_nearest;
global uniform sampler2D ms2_lamp_grid : filter_nearest;
global uniform sampler3D ms2_lamp_rest : filter_linear;
global uniform sampler3D ms2_lamp_pos_x : filter_linear;
global uniform sampler3D ms2_lamp_neg_x : filter_linear;
global uniform sampler3D ms2_lamp_pos_z : filter_linear;
global uniform sampler3D ms2_lamp_neg_z : filter_linear;
global uniform sampler3D ms2_lamp_down : filter_linear;
global uniform sampler3D ms2_lamp_tilt_under : filter_linear;
global uniform sampler3D ms2_lamp_tilt_over : filter_linear;
global uniform sampler3D ms2_lamp_ends : filter_linear;
global uniform vec3 ms2_lamp_cells;
global uniform vec2 ms2_lamp_rise;
global uniform float ms2_lamp_dim;
// The raster's lamps at 2.5 times the tracer's physical light: the raster draws no bounce, and at the tracer's own strength
// the lit ring round a street lamp's floor plate shadow reads as almost no light. At 2.5, 0.42% of a lit street's pixels
// clip (0.22% at 1). The lamp shadows take the same gain (field_lit.gdshader lamp_alb), so a shadow takes off all the lamp
// light it stands in.
const float MS2_LAMP_GAIN = 2.5;

// The share of a side face a surface takes (LampGrid.SideShare).
float ms2_lamp_side(float side, float y, float tilt) {
	return max(side - y * min(tan(min(tilt, 0.996) * 1.5707964), 64.0), 0.0);
}

// The share of a lamp's light its own model leaves toward the point to / d away (to: the lamp less the point), its canopy
// (v, table row 2) times its floor (f, row 3) (LampGrid.At).
float ms2_lamp_seen(vec4 v, vec4 f, vec3 to, float d) {
	return clamp(v.x - dot(v.yzw, to) / d, 0.0, 1.0) * clamp(f.x - dot(f.yzw, to) / d, 0.0, 1.0);
}

// One lamp's light at p for unit normal n (LampGrid.At).
vec3 ms2_lamp_at(vec4 a, vec4 b, vec4 v, vec4 f, vec3 p, vec3 n) {
	vec3 to = a.xyz - p;
	float d2 = dot(to, to), r2 = a.w * a.w;
	if (d2 >= r2) { return vec3(0.0); }
	float x = d2 / r2, w = 1.0 - x * x;
	float d = max(sqrt(d2), 1e-6);
	float ndl = max(dot(to, n), 0.0) / d;
	float seen = ms2_lamp_seen(v, f, to, d);
	return b.rgb * (seen * w * w * ndl / max(d2, b.w * b.w));
}

// One of a cell's five by five points (k, j): 1 inside its edges, else its mask m's bit for that edge or corner.
float ms2_lamp_node(uint m, int k, int j) {
	int bit = 8;
	if (k == 0) { bit = j == 0 ? 4 : (j == 4 ? 6 : 0); }
	else if (k == 4) { bit = j == 0 ? 5 : (j == 4 ? 7 : 1); }
	else if (j == 0) { bit = 2; }
	else if (j == 4) { bit = 3; }
	return float(((m | 256u) >> uint(bit)) & 1u);
}

// The share of a slot's exact light at f (0..4 across the cell) for its mask m (LampGrid.Share).
float ms2_lamp_share(uint m, vec2 f) {
	if (m == 255u) { return 1.0; }
	ivec2 i = min(ivec2(f), ivec2(3));
	vec2 u = f - vec2(i);
	return mix(mix(ms2_lamp_node(m, i.x, i.y), ms2_lamp_node(m, i.x + 1, i.y), u.x),
		mix(ms2_lamp_node(m, i.x, i.y + 1), ms2_lamp_node(m, i.x + 1, i.y + 1), u.x), u.y);
}

// The lamps' light at p for unit normal n (linear, the white surface's), the lamps of p's grid cell and those it leaves out
// (LampGrid.Shown).
vec3 ms2_lamps(vec3 p, vec3 n) {
	vec3 sum = vec3(0.0);
	if (ms2_lamp_dim <= 0.0) { return sum; }
	vec2 g = (p.xz - ms2_lamp_cells.xy) * ms2_lamp_cells.z;
	ivec2 c = ivec2(floor(g));
	ivec2 size = textureSize(ms2_lamp_grid, 0);
	if (any(lessThan(c, ivec2(0))) || c.x * 12 >= size.x || c.y >= size.y) { return sum; }
	ivec2 t = ivec2(c.x * 12, c.y);
	vec2 f = (g - vec2(c)) * 4.0;
	vec4 ids = texelFetch(ms2_lamp_grid, t, 0) * 255.0;
	vec4 masks = texelFetch(ms2_lamp_grid, t + ivec2(6, 0), 0) * 255.0;
	for (int k = 0; k < 24; k++) {
		if (k > 0 && (k & 3) == 0) {
			ids = texelFetch(ms2_lamp_grid, t + ivec2(k >> 2, 0), 0) * 255.0;
			masks = texelFetch(ms2_lamp_grid, t + ivec2(6 + (k >> 2), 0), 0) * 255.0;
		}
		int id = int(ids[k & 3] + 0.5) - 1;
		if (id < 0) { break; }
		float s = ms2_lamp_share(uint(masks[k & 3] + 0.5), f);
		if (s > 0.0) {
			sum += s * ms2_lamp_at(texelFetch(ms2_lamp_table, ivec2(id, 0), 0), texelFetch(ms2_lamp_table, ivec2(id, 1), 0),
				texelFetch(ms2_lamp_table, ivec2(id, 2), 0), texelFetch(ms2_lamp_table, ivec2(id, 3), 0), p, n);
		}
	}
	// the lattice (LampGrid.RestFacing): a texel centre a point, four a cell, a layer a floor, past its edges its edge's;
	// the up or down face between two layers taken where its light ends there (LampGrid.Ends, Lattice)
	vec3 lsize = vec3(textureSize(ms2_lamp_rest, 0));
	vec3 rest_at = vec3(g * 4.0, (p.y - ms2_lamp_rise.x) * ms2_lamp_rise.y);
	vec3 uvw = (rest_at + 0.5) / lsize;
	float layer = clamp(floor(rest_at.z), 0.0, max(lsize.z - 2.0, 0.0));
	float u = clamp(rest_at.z - layer, 0.0, 1.0);
	vec2 ends = max(textureLod(ms2_lamp_ends, vec3(uvw.xy, (layer + 0.5) / lsize.z), 0.0).rg, vec2(1.0 / 255.0));
	float uy = n.y >= 0.0 ? min(u / ends.r, 1.0) : 1.0 - min((1.0 - u) / ends.g, 1.0);
	vec3 uvw_y = vec3(uvw.xy, (layer + uy + 0.5) / lsize.z);
	vec3 face_y = n.y >= 0.0 ? textureLod(ms2_lamp_rest, uvw_y, 0.0).rgb : textureLod(ms2_lamp_down, uvw_y, 0.0).rgb;
	vec3 face_x = n.x >= 0.0 ? textureLod(ms2_lamp_pos_x, uvw, 0.0).rgb : textureLod(ms2_lamp_neg_x, uvw, 0.0).rgb;
	vec3 face_z = n.z >= 0.0 ? textureLod(ms2_lamp_pos_z, uvw, 0.0).rgb : textureLod(ms2_lamp_neg_z, uvw, 0.0).rgb;
	vec4 tilt = n.y >= 0.0 ? textureLod(ms2_lamp_tilt_under, uvw, 0.0) : textureLod(ms2_lamp_tilt_over, uvw, 0.0);
	float wx = ms2_lamp_side(abs(n.x), abs(n.y), n.x >= 0.0 ? tilt.r : tilt.g);
	float wz = ms2_lamp_side(abs(n.z), abs(n.y), n.z >= 0.0 ? tilt.b : tilt.a);
	// a surface facing up: the up face less the side faces it turns away from, by the normal's part on that side the
	// side face would not take against its lamps' angle over the point
	vec3 lit_y = abs(n.y) * face_y;
	if (n.y >= 0.0) {
		vec3 away_x = n.x >= 0.0 ? textureLod(ms2_lamp_neg_x, uvw, 0.0).rgb : textureLod(ms2_lamp_pos_x, uvw, 0.0).rgb;
		vec3 away_z = n.z >= 0.0 ? textureLod(ms2_lamp_neg_z, uvw, 0.0).rgb : textureLod(ms2_lamp_pos_z, uvw, 0.0).rgb;
		vec4 over = textureLod(ms2_lamp_tilt_over, uvw, 0.0);
		float kx = abs(n.x) - ms2_lamp_side(abs(n.x), n.y, n.x >= 0.0 ? over.g : over.r);
		float kz = abs(n.z) - ms2_lamp_side(abs(n.z), n.y, n.z >= 0.0 ? over.a : over.b);
		lit_y = max(lit_y - kx * away_x - kz * away_z, vec3(0.0));
	}
	return (sum + lit_y + wx * face_x + wz * face_z) * (ms2_lamp_dim * MS2_LAMP_GAIN);
}

// The share of lamp id's exact light p takes from p's grid cell (ms2_lamp_share; 0 when the cell does not name it), as
// ms2_lamps takes it: the lamp shadows (game/scripts/LampShadows.cs, field_lit.gdshader light()) take their shadow off that
// share of the lamp's light only.
float ms2_lamp_taken(vec3 p, int id) {
	vec2 g = (p.xz - ms2_lamp_cells.xy) * ms2_lamp_cells.z;
	ivec2 c = ivec2(floor(g));
	ivec2 size = textureSize(ms2_lamp_grid, 0);
	if (any(lessThan(c, ivec2(0))) || c.x * 12 >= size.x || c.y >= size.y) { return 0.0; }
	ivec2 t = ivec2(c.x * 12, c.y);
	for (int k = 0; k < 6; k++) {
		vec4 ids = texelFetch(ms2_lamp_grid, t + ivec2(k, 0), 0) * 255.0;
		for (int j = 0; j < 4; j++) {
			int at = int(ids[j] + 0.5) - 1;
			if (at == id) {
				float m = texelFetch(ms2_lamp_grid, t + ivec2(6 + k, 0), 0)[j] * 255.0;
				return ms2_lamp_share(uint(m + 0.5), (g - vec2(c)) * 4.0);
			}
			if (at < 0) { return 0.0; }
		}
	}
	return 0.0;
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
