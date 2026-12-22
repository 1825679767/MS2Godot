// A line list mesh (D3DPT_LINELIST, ModelBuilder.BuildLineMesh) lit as the client's NiStandardMaterial lights a mesh with
// no normals: NORMAL_NONE drops every directional, point and spot light and lights per vertex
// (NiStandardMaterial.cpp:664-675), so under LIGHTING_E_A_D the colour is the emissive plus the ambient times the scene
// ambient (NiStandardMaterial.cpp:3442-3486, 6540-6600; ComputeShadingCoefficients,
// NiStandardMaterialNodeLibrary.cpp:2687-2696); the diffuse term has no light left. Under LIGHTING_E the ambient is
// passed as 0. Gamma space like field_lit (the output converts once), with the client's depth fog (ms2_fog.gdshaderinc,
// HandleApplyFog for every blend mode): writing FOG replaces Godot's.
#include "res://shaders/ms2_fog.gdshaderinc"
#ifdef MS2_FOG_SHARE_PACKED
varying float fog_share;   // the include declares it otherwise
#endif

global uniform vec3 ms2_ambient;     // ambient light colour * dimmer (field_lit)
uniform vec3 mat_emissive = vec3(0.0);
uniform vec3 mat_ambient = vec3(0.0);
uniform float mat_alpha = 1.0;
const uint WINDOW_LAYER = 4194304u;  // 1 << 22, AvatarView.WindowLayer: a window lights its model with its own ambient light

void vertex() {
	fog_share = ms2_fog_share(VIEW_MATRIX, (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz, CAMERA_VISIBLE_LAYERS);
}

void fragment() {
	ALBEDO = clamp(mat_emissive + mat_ambient * ((CAMERA_VISIBLE_LAYERS & WINDOW_LAYER) != 0u ? vec3(0.9) : ms2_ambient), 0.0, 1.0);
#ifdef BLEND
	ALPHA = mat_alpha;
#endif
	FOG = vec4(ms2_fog_color, fog_share);
}
