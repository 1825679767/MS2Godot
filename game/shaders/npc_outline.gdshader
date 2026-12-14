// The client's mesh outline (MS2RenderListProcessor::RenderOutlines @0x1414dce40, ms2renderlistprocessor.cpp:381-429): a mesh with
// a float extra data "outline width" above 0 is drawn first with OutlineMaterial and the stencil draw mode CW (the back faces),
// then again with its own material. OutlineMaterial's vertex part is the ExtractOutline fragment (ms2materialnodelibrary.cpp:629-715):
// the projected position pushed along the projected normal's xy by OutlineWidth * 2 in clip space (so the line shrinks with the
// distance), its pixel part writes the OutlineColor, fogged. The trigger effect nif's outline sets width 3 and colour
// (1, 0.95, 0.5058) on every render object (PCBase::FUN_141678ad0, pcbase.cpp:4303-4311).
// Here: the mesh again, front faces culled, unshaded, the colour written as the gamma value as field_lit.gdshader.
shader_type spatial;
render_mode unshaded, cull_front, shadows_disabled;

uniform float outline_width = 3.0;
uniform vec3 outline_colour = vec3(1.0, 0.95, 0.5058);

void vertex() {
	vec4 view = MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
	vec3 view_normal = mat3(MODELVIEW_MATRIX) * NORMAL;
	vec4 proj = PROJECTION_MATRIX * view;
	vec2 proj_normal = (mat3(PROJECTION_MATRIX) * view_normal).xy;
	float len = length(proj_normal);
	if (len > 0.00001) proj.xy += outline_width * (proj_normal / len) * 2.0;
	POSITION = proj;
}

void fragment() {
	ALBEDO = outline_colour;
}
