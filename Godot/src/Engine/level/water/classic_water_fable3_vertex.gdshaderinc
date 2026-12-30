// The water patch's vertex stage for Fable 3's classic renderer, standing in for the title's
// VERTEX_SHADER_WATER. That stage hands its pixel stage the position it multiplies by
// g_WorldViewProjection as the world position, which holds for the title's patches (their vertices
// are in world space) and not for ours, whose node sits under the level's mirrored root. The outputs
// are the title's: TEXCOORD0 = the mask coordinate, TEXCOORD1 = the guest-world position,
// TEXCOORD2 = the clip position its depth is read from.
#include "res://src/Engine/material/xenos_common.gdshaderinc"
#ifndef XR_V_TEXCOORD0
#define XR_V_TEXCOORD0
varying vec4 v_texcoord0;
#endif
#ifndef XR_V_TEXCOORD1
#define XR_V_TEXCOORD1
varying vec4 v_texcoord1;
#endif
#ifndef XR_V_TEXCOORD2
#define XR_V_TEXCOORD2
varying vec4 v_texcoord2;
#endif

void vertex()
{
	vec4 world = MODEL_MATRIX * vec4(VERTEX, 1.0);
	vec4 clip = XR_D3D_CLIP * PROJECTION_MATRIX * VIEW_MATRIX * world;
	// g_CameraPixelOffset.
	clip.xy += clip.w * xr_const(xr_vs_constants, 28).xy;
	v_texcoord0 = vec4(UV, 0.0, 0.0);
	v_texcoord1 = vec4((XR_GODOT_TO_GUEST_WORLD * world).xyz, 0.0);
	v_texcoord2 = clip;
	POSITION = XR_D3D_CLIP * XR_POSITION_OUT(clip);
}
