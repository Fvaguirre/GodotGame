shader_type spatial;
// FAE BURST — the flash at the heart of a FaeSkip nova (FaeSkip.SpawnNovaVfx). Authored after the Smash blast-zone
// pop: a hard white core that collapses, a shockwave ring flying outward, irregular radiating spokes, and four big star
// spikes that make the shape read in a single frame. Iridescent at the fringe, pink at the heart — the rainbow rides on
// the element colour rather than replacing it, so it still says FAE and not "generic explosion".
//
// This replaces a plain emissive cylinder, which read as a flat pink slab standing in the world (see Field.cs's moonbeam
// note — same trap). Perf per shaders/CLAUDE.md: no screen texture, no noise lookups at all (pure analytic), one quad
// per burst, second spoke harmonic gated on `quality`. Additive + depth_draw_never; the MATERIAL raises render_priority
// so it sorts over the transparent pond water.
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, blend_add;

uniform vec3  tint : source_color = vec3(1.0, 0.74, 0.90);
uniform float prog = 0.0;      // 0 -> 1 across the burst's life, driven from C#
uniform float irid = 0.55;     // how much rainbow fringing rides on the pink
uniform float quality = 1.0;

void vertex(){
	// Camera-facing billboard that KEEPS the node's scale — the stock billboard flag throws scale away, and the burst
	// is sized per-nova off the blast radius.
	MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
	MODELVIEW_MATRIX = MODELVIEW_MATRIX * mat4(
		vec4(length(MODEL_MATRIX[0].xyz), 0.0, 0.0, 0.0),
		vec4(0.0, length(MODEL_MATRIX[1].xyz), 0.0, 0.0),
		vec4(0.0, 0.0, length(MODEL_MATRIX[2].xyz), 0.0),
		vec4(0.0, 0.0, 0.0, 1.0));
}

void fragment(){
	vec2 uv = UV * 2.0 - 1.0;
	float r = length(uv);
	float ang = atan(uv.y, uv.x);

	// spokes: two incommensurate frequencies so they read as an irregular starburst, not as a cog
	float s = 0.55 + 0.30 * sin(ang * 13.0) + 0.15 * sin(ang * 27.0 + 1.7) * quality;
	float rays = pow(max(s, 0.0), 2.4);

	// the four long spikes — this is the silhouette the Smash pop is remembered for
	float spike = pow(max(0.0, 1.0 - abs(sin(ang * 2.0))), 6.0);

	// shockwave ring flying outward, and the core collapsing behind it
	float rr = mix(0.06, 1.05, prog);
	float ring = smoothstep(0.16, 0.0, abs(r - rr));
	float core = smoothstep(mix(0.42, 0.02, prog), 0.0, r);

	float body = rays * smoothstep(rr + 0.06, 0.0, r) + spike * 0.9 * smoothstep(1.0, 0.0, r);
	float amt = core * 1.4 + ring * 1.15 + body * 0.85;

	// hue rotates with angle and radius: white-hot at the centre, pink through the body, rainbow only at the fringe
	vec3 rainbow = 0.5 + 0.5 * cos(6.2831853 * (vec3(0.0, 0.33, 0.67) + ang * 0.159 + r * 0.7 - prog * 0.4));
	vec3 col = mix(tint, rainbow, irid * smoothstep(0.05, 0.9, r));
	col = mix(col, vec3(1.0), core * 0.6);

	float life = 1.0 - smoothstep(0.55, 1.0, prog);
	float edge = smoothstep(1.05, 0.72, r);   // dissolve before the quad's own corner ever shows
	float a = clamp(amt * life * edge, 0.0, 1.0);

	ALBEDO = col * a;
	EMISSION = col * a * 2.0;
	ALPHA = a;
}
