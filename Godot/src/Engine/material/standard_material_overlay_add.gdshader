shader_type spatial;
// Fable 3's additive overlay clusters (Engine_OverlayClusters). Its surfaces repeat the skin's triangles,
// so it draws in the blended pass, over a body already down, and writes no depth.
render_mode blend_add, depth_draw_never, cull_back;

#define FABLE_TRANSLUCENT
#define FABLE_SPEC_NO_GLASS
#define FABLE_OVERLAY_CLUSTER

#include "res://src/Engine/material/standard_material_body.gdshaderinc"
