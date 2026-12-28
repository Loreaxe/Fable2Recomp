// The kept depth's vertex stage for a body the translated title stages draw. The body's colour is
// tested against this depth, so both must reach the same bits. This is the translated stage's own
// arithmetic, step for step: the combined matrix, then one dot a row over the lanes in the order
// z, x, y, w (`oPos.x = dot(xr_row(xr_wvp, 0).zxyw, r1.zxyw)`), then the clip flip. Godot's default
// transform (the vertex to view space, then to clip) rounds differently, by an amount that turns on
// where the camera and the body stand: calculated over 400 views, a third lost nothing and a fifth
// had the body behind its own depth in most of its triangles, which is a body that gets holes as it moves.
#include "res://src/Engine/material/xenos_helpers.gdshaderinc"

void vertex() {
	mat4 xr_wvp = XR_D3D_CLIP * PROJECTION_MATRIX * MODELVIEW_MATRIX * XR_FILE_TO_MODEL;
	vec4 xr_pos = vec4(xr_file_pos(VERTEX), 1.0);
	vec4 oPos = vec4(0.0);
	oPos.x = dot(xr_row(xr_wvp, 0).zxyw, xr_pos.zxyw);
	oPos.y = dot(xr_row(xr_wvp, 1).zxyw, xr_pos.zxyw);
	oPos.z = dot(xr_row(xr_wvp, 2).zxyw, xr_pos.zxyw);
	oPos.w = dot(xr_row(xr_wvp, 3).zxyw, xr_pos.zxyw);
	POSITION = XR_D3D_CLIP * oPos;
}
