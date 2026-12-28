shader_type spatial;
// entity_fade_depth_mask for a body drawn by the classic renderer: placed by the title stages' arithmetic,
// and with their cull. The classic body draws front faces only, so a back face's depth would hide
// what is behind it under a surface that never gets a colour.
render_mode unshaded, blend_add, depth_draw_always, cull_back, shadows_disabled, fog_disabled;
stencil_mode write, compare_always, 128;

#include "res://src/Engine/entities/classic_kept_depth_vertex.gdshaderinc"

void fragment() {
	ALBEDO = vec3(0.0);
	ALPHA = 0.0;
}
