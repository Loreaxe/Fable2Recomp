#[compute]
#version 450

// Fable 3's screen shadow mask: one RGBA8 texel for each 2x2 pixels of the frame, from the frame's
// depth before the opaque colour pass. The title draws it in layers and its materials read
//   x  the sun's lit fraction on the opaque surface    (PSHADER_TRANSPARENCY_SHADOWMAP_POISSON)
//   y  the same on the nearest transparent surface, or x where there is none in front
//   z  the spots' lit fraction on the opaque surface   (PSHADER_TRANSPARENCY_SPOTLIGHT_SHADOWMAP_CHECK)
//   w  the same on the nearest transparent surface, 1 where there is none in front
// with g_IsTransparent choosing (x, z) or (y, w). The sun's draw (`sub_82289EC0`) writes all four,
// its z and w 1; every shadowing spot then draws over the whole target (`sub_82CBF328`), blue and
// alpha only, the smaller value kept.
//
// The host has no depth of the transparent surfaces, so y and w hold the title's values for a pixel
// without one.
//
//   sun near  (dist < c12.x + c12.z): 12 taps of the title's disk on cascade 0, radius 2.5 / map size
//   sun far   (c12.x < dist < c12.y + 10): 8 taps on cascade 1, three quarters of that radius
//   sun       lerp(lerp(near, far, saturate((dist - c12.x) / c12.z)), c12.w, saturate(0.1 (dist - c12.y)))
//   spot      1 outside its range or cone; inside, 8 taps on its map, half the radius
// A tap is lit when (1 - z) > map, strictly.

layout(local_size_x = 8, local_size_y = 8, local_size_z = 1) in;

const int MAX_SPOTS = 8;

struct Spot {
	mat4 shadow;       // guest world -> the spot's map, as rows
	vec4 position;     // L+288, range L+320
	vec4 direction;    // L+304 normalised, cosine of the cone L+420
	vec4 map;          // (layer, 0, 0, 0)
};

layout(set = 0, binding = 0) uniform sampler2D depth_tex;
layout(set = 0, binding = 1) uniform sampler2D cascade0;
layout(set = 0, binding = 2) uniform sampler2D cascade1;
layout(rgba8, set = 0, binding = 3) uniform restrict writeonly image2D mask_image;
layout(set = 0, binding = 4, std140) uniform Params {
	mat4 inv_projection;   // Godot camera projection, inverted (raw depth in, view out)
	mat4 view_to_guest;    // camera transform composed with Godot -> guest axes
	mat4 shadow0;          // guest world -> cascade 0, as rows
	mat4 shadow1;          // guest world -> cascade 1
	vec4 eye;              // guest eye
	vec4 ranges;           // PS c12
	vec4 sizes;            // (mask W, mask H, 1 / sun map size, 1 / spot map size)
	vec4 counts;           // (frame W, frame H, 1 with a sun caster, spots)
	Spot spots[MAX_SPOTS];
} params;
// The title's g_RandomRotTexture, one texel per mask texel (VSHADER_SCREENSPACE_SHADOWMAP_QUAD).
layout(set = 0, binding = 5) uniform sampler2D rotation_tex;
layout(set = 0, binding = 6) uniform sampler2DArray spot_maps;

// The disk's first eight are the ones the shorter loops take.
const vec2 DISK[12] = vec2[](
	vec2(-0.6959, 0.4571), vec2(-0.8401, -0.0736), vec2(-0.2033, 0.6207), vec2(-0.3262, -0.4058),
	vec2(0.5195, 0.7670), vec2(0.4734, -0.4800), vec2(0.1855, -0.8931), vec2(0.9623, -0.1950),
	vec2(-0.3219, -0.9326), vec2(0.8964, 0.4125), vec2(0.5074, 0.0644), vec2(-0.7916, -0.5977));

vec2 tap_offset(int k, vec2 rot, float radius) {
	vec2 p = DISK[k];
	return radius * vec2(p.x * rot.x + p.y * rot.y, p.y * rot.x - p.x * rot.y);
}

vec3 shadow_coords(mat4 rows, vec3 world) {
	vec4 p = vec4(world, 1.0);
	return vec3(dot(rows[0], p), dot(rows[1], p), dot(rows[2], p)) / dot(rows[3], p);
}

float sun_lit(vec3 world, vec2 rot) {
	float dist = length(world - params.eye.xyz);
	float radius = 2.5 * params.sizes.z;
	float near_lit = 0.0;
	if (dist < params.ranges.x + params.ranges.z) {
		vec3 s = shadow_coords(params.shadow0, world);
		for (int k = 0; k < 12; k++) {
			near_lit += 1.0 - s.z > textureLod(cascade0, s.xy + tap_offset(k, rot, radius), 0.0).r ? 1.0 / 12.0 : 0.0;
		}
	}
	float far_lit = 0.0;
	if (dist > params.ranges.x && dist < params.ranges.y + 10.0) {
		vec3 s = shadow_coords(params.shadow1, world);
		for (int k = 0; k < 8; k++) {
			far_lit += 1.0 - s.z > textureLod(cascade1, s.xy + tap_offset(k, rot, 0.75 * radius), 0.0).r ? 0.125 : 0.0;
		}
	}
	float lit = mix(near_lit, far_lit, clamp((dist - params.ranges.x) / max(params.ranges.z, 1e-4), 0.0, 1.0));
	return mix(lit, params.ranges.w, clamp(0.1 * (dist - params.ranges.y), 0.0, 1.0));
}

float spot_lit(Spot spot, vec3 world, vec2 rot) {
	vec3 from = world - spot.position.xyz;
	float dist = length(from);
	float facing = dist > spot.position.w ? 0.0 : dot(from / max(dist, 1e-6), spot.direction.xyz);
	if (facing < spot.direction.w) {
		return 1.0;
	}
	vec3 s = shadow_coords(spot.shadow, world);
	float lit = 0.0;
	for (int k = 0; k < 8; k++) {
		vec2 at = s.xy + tap_offset(k, rot, 0.5 * 2.5 * params.sizes.w);
		lit += 1.0 - s.z > textureLod(spot_maps, vec3(at, spot.map.x), 0.0).r ? 0.125 : 0.0;
	}
	return lit;
}

void main() {
	ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = ivec2(params.sizes.xy);
	if (pixel.x >= size.x || pixel.y >= size.y) {
		return;
	}
	// The depth is point sampled at the mask texel's centre, which is the corner of four of the
	// frame's: the far one of them.
	vec2 uv = (vec2(pixel) + 0.5) / vec2(size);
	ivec2 frame = ivec2(params.counts.xy);
	float depth = texelFetch(depth_tex, min(ivec2(uv * vec2(frame) + 1e-3), frame - 1), 0).r;
	vec4 view = params.inv_projection * vec4(uv * 2.0 - 1.0, depth, 1.0);
	view /= view.w;
	vec3 world = (params.view_to_guest * vec4(view.xyz, 1.0)).xyz;
	vec2 rot = texelFetch(rotation_tex, pixel & ivec2(31), 0).xy * 2.0 - 1.0;

	float sun = params.counts.z > 0.0 ? sun_lit(world, rot) : 1.0;
	float spots = 1.0;
	for (int k = 0; k < min(int(params.counts.w), MAX_SPOTS); k++) {
		spots = min(spots, spot_lit(params.spots[k], world, rot));
	}
	imageStore(mask_image, pixel, vec4(sun, sun, spots, 1.0));
}
