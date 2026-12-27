shader_type spatial;
// A FADED ENTITY KEEPS ITS DEPTH. The title draws a partial alpha as a constant blend
// (`sub_822251D8`: BLENDFACTOR / INVBLENDFACTOR) without touching ZWriteEnable, and its depth
// passes skip the alpha, so only the entity's nearest surface blends over what is behind it.
// Godot moves a faded instance (GeometryInstance3D.Transparency) out of the depth pre-pass, so every
// layer of the body blended — skin through the coat, the far leg through the near one. This
// overlay puts the depth back. It is drawn in the transparent pass after the cutouts
// (Engine_MdlMaterial.KeptDepthRenderPriority): their colour is drawn there too, and depth written
// before it would leave black holes in every cutout behind the faded body.
render_mode unshaded, blend_add, depth_draw_always, cull_disabled, shadows_disabled, fog_disabled;

void fragment() {
	ALBEDO = vec3(0.0);
	ALPHA = 0.0;
}
