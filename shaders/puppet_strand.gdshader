shader_type spatial;
// PUPPET STRAND — the marionette strings above a turned foe's head (Enemy.UpdateStatusVisual). Same additive-ribbon
// family as ghastly_hair.gdshader, but a string rather than a mane: a taut vertical filament with a bright travelling
// pulse running UP it (the curse feeding back to whoever is holding it), a soft feathered edge so it never shows as a
// hard-edged quad, and a faded root so it emerges from nothing instead of ending in a visible cap.
//
// Per-strand `phase` is an instance uniform so a rig of three strands never pulses in lockstep.
render_mode blend_add, cull_disabled, shadows_disabled, depth_draw_never, unshaded;

uniform vec3  strand_col : source_color = vec3(0.66, 1.0, 0.72);
uniform float intensity = 0.55;   // additive + bloom clips to WHITE above ~1; the colour coding is the point
uniform float pulse_speed = 1.6;
uniform float sway = 0.06;          // gentle lateral drift so the strings aren't rigid
uniform float root_fade = 0.22;     // fraction of the length that fades in at the top
instance uniform float phase = 0.0;

varying float v_len;      // 0 at the top (where the puppeteer is) → 1 at the foe's head
varying float v_across;   // -1..1 across the ribbon

void vertex(){
	v_len = clamp(UV.y, 0.0, 1.0);
	v_across = UV.x * 2.0 - 1.0;
	// a slack, slowly drifting string: most movement near the middle, pinned at both ends
	float slack = sin(v_len * 3.14159) * sway;
	VERTEX.x += sin(TIME * 1.1 + phase + v_len * 2.2) * slack;
	VERTEX.z += cos(TIME * 0.9 + phase * 1.7 + v_len * 1.8) * slack;
}

void fragment(){
	// soft feathered cross-section — a filament core that falls off smoothly, never a visible quad edge
	float core = 1.0 - smoothstep(0.0, 1.0, abs(v_across));
	core = pow(core, 2.2);

	// a bright bead travelling up the string, and a faint standing shimmer so it lives even between pulses
	float travel = fract(v_len - TIME * pulse_speed + phase);
	float bead = pow(1.0 - travel, 12.0);
	float shimmer = 0.55 + 0.45 * sin(TIME * 5.0 + phase + v_len * 9.0);

	float rootA = smoothstep(0.0, root_fade, v_len);        // emerges from nothing at the puppeteer's end
	float tipA  = 1.0 - smoothstep(0.88, 1.0, v_len) * 0.5; // eases into the head rather than stopping dead

	vec3 col = strand_col * (0.55 + 0.30 * shimmer) + strand_col * bead * 0.9;
	float a = core * rootA * tipA * (0.55 + 0.45 * shimmer) + core * bead * 0.9;

	ALBEDO = col;
	EMISSION = col * intensity;
	ALPHA = clamp(a, 0.0, 0.75);
}
