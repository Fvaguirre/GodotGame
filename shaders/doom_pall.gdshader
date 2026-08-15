shader_type spatial;
// DOOM PALL — the Forsaken's charged-release cloud (DoomCloud.cs). A ground-hugging shroud of curse that you fight
// INSIDE, so it is authored to read from within as well as from across the field. Same family as arcane_cloud.gdshader
// (fixed-octave fbm churn on a squashed dome) but inverted in intent: that one is a canopy overhead lit by plasma
// veins; this one is a low, heavy, DARK mass that eats light, with sickly violet rot creeping through it.
//
// Perf discipline per shaders/CLAUDE.md: no screen texture, fixed 4-octave fbm, one dome per cloud, alpha-blended with
// no depth write. cull_disabled so standing inside it still renders the far wall.
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled;

uniform vec3  pall_dark  : source_color = vec3(0.10, 0.03, 0.16);   // the heavy mass — nearly black, faintly violet
uniform vec3  pall_rot   : source_color = vec3(0.62, 0.24, 0.86);   // curse glow creeping through the churn
uniform vec3  pall_sick  : source_color = vec3(0.42, 0.85, 0.45);   // a sickly green undertone, so it reads as ROT not just magic
uniform float churn = 0.42;
uniform float density = 0.55;
uniform float fade = 1.0;          // driven down over the cloud's last second so it dissolves instead of blinking out
uniform float rise = 0.35;         // how much the mass lifts/curls as it churns

varying vec3 lpos;
varying vec3 wnorm;
varying float vheight;

float h3(vec3 p){ p = fract(p * 0.3183 + 0.1); p *= 17.0; return fract(p.x * p.y * p.z * (p.x + p.y + p.z)); }
float n3(vec3 p){ vec3 i = floor(p); vec3 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(mix(h3(i), h3(i+vec3(1,0,0)), f.x), mix(h3(i+vec3(0,1,0)), h3(i+vec3(1,1,0)), f.x), f.y),
	           mix(mix(h3(i+vec3(0,0,1)), h3(i+vec3(1,0,1)), f.x), mix(h3(i+vec3(0,1,1)), h3(i+vec3(1,1,1)), f.x), f.y), f.z); }
float fbm(vec3 p){ float a = 0.0; float m = 0.5; for (int i = 0; i < 4; i++){ a += m * n3(p); p *= 2.0; m *= 0.5; } return a; }

void vertex(){
	lpos = VERTEX;
	wnorm = NORMAL;
	vheight = clamp(VERTEX.y / max(0.001, 1.0), 0.0, 1.0);   // dome is unit-height in local space; Player scales it
}

void fragment(){
	vec3 p = lpos * 0.55;
	// two counter-drifting layers so the mass boils rather than sliding as one sheet
	float f  = fbm(p + vec3(TIME * churn * 0.35, TIME * rise, -TIME * churn * 0.22));
	float f2 = fbm(p * 2.7 + vec3(-TIME * 0.24, TIME * 0.5, TIME * 0.18));
	float dense = f * 0.62 + f2 * 0.38;

	// rot creeps where the churn peaks; the sickly green sits UNDER the violet so it only shows in the thick parts
	float rot  = smoothstep(0.62, 0.95, dense);
	float sick = smoothstep(0.62, 0.95, dense) * 0.55;
	vec3 col = mix(pall_dark, pall_rot, rot * 0.65);
	col = mix(col, pall_sick, sick * 0.45);

	// thins toward the crown so it reads as a low pall rather than a solid bubble, and dissolves at grazing angles so
	// the dome silhouette never shows as a hard edge
	float top  = 1.0 - smoothstep(0.10, 0.85, vheight);
	float fres = pow(1.0 - abs(dot(normalize(wnorm), normalize(VIEW))), 1.25);
	float a = density * (0.18 + 0.82 * dense) * (0.22 + 0.78 * fres) * top;

	// NEAR-CAMERA DISSOLVE. Without it the shell plasters the lens the moment you stand in your own cloud, and every
	// character inside it flattens into a magenta silhouette — the same failure the Haunt wisps had. A pall you fight
	// INSIDE has to stay readable, so it thins hard within a few metres of the eye.
	float camd = length((INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz - CAMERA_POSITION_WORLD);
	float near = smoothstep(0.5, 6.0, camd);

	ALBEDO = col;
	// emission kept LOW on purpose: this is a heavy rot, not a neon sign. Only the densest churn glows at all, and the
	// dark mass has to stay dark or the whole thing reads as bubblegum.
	EMISSION = pall_rot * pow(rot, 3.2) * 0.28 + pall_sick * pow(sick, 2.6) * 0.18;
	ALPHA = clamp(a * fade * near, 0.0, 0.46);
}
