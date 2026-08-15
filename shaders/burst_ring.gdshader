shader_type spatial;
// BURST RING — the shockwave and the core flash of the Unweaving, drawn per pixel on two flat quads sitting in the
// sigil's own plane (the stone always turns to face whoever it rose for, so that plane already faces the player and
// no billboarding is needed).
//
// Why this exists at all: the mark used to "burst" by scaling its own art up inside its quad, which is not an
// explosion — it is a sticker being enlarged, and past ~1.4x you could read the quad's rectangular edge. A burst
// needs something the source art cannot provide: a hard front travelling OUTWARD past the shape that made it.
//
// One shader, two jobs, because they are the same maths and always fire together:
//   ring_amt drives the expanding front (used by the big quad)
//   flash    drives the soft core pop  (used by a smaller quad on top)
//
// render_mode notes are the same trap as every other additive shader here: under `unshaded` Godot outputs ALBEDO and
// IGNORES EMISSION, so writing colour to EMISSION renders black — and additive black is invisible, with a clean
// compile and no SHADER ERROR anywhere.
render_mode blend_add, unshaded, cull_disabled, depth_draw_never, shadows_disabled;

uniform vec3 col : source_color = vec3(1.0);
uniform float ring = 0.0;        // radius of the front, in quad radii (1.0 = the quad's edge)
uniform float ring_amt = 0.0;    // brightness of the front; falls off over the wave's life
uniform float ring_w = 0.06;     // half-thickness of the front, also in quad radii
uniform float flash = 0.0;       // the core pop — one bright breath at the instant of the unmaking
uniform float seed = 0.0;

void fragment() {
	vec2 c = UV - 0.5;
	float d = length(c) * 2.0;                    // 0 at centre, 1 at the quad's edge
	float a = 0.0;

	if (ring_amt > 0.001) {
		// AN IRREGULAR FRONT. A mathematically perfect circle reads as a UI element — a HUD ping, not energy coming
		// apart. Two low-order angular harmonics are enough to make it read as a physical wave without turning it
		// into a splat; the seed keeps consecutive unweaves from producing the identical shape.
		float ang = atan(c.y, c.x);
		// THE WOBBLE IS SCALED TO THE LINE'S OWN WIDTH, not to the radius. At a fixed +/-0.087 of the radius it was
		// roughly three times the thickness of the front it was displacing, so the ring stopped being a circle at
		// all and read as a hand-drawn lasso. Tied to `w` it can only ever be a slight out-of-round.
		float w = max(ring_w, 0.004);
		float wob = (0.55 * sin(ang * 5.0 + seed * 6.283) + 0.32 * sin(ang * 9.0 - seed * 3.71)) * w;
		float r = ring + wob;

		float front = exp(-pow((d - r) / w, 2.0));
		// A HOT LIP just OUTSIDE the front. Real shock fronts are asymmetric: sharp on the leading side, smeared on
		// the trailing side. Without this the ring is a symmetric blur and reads as a soft halo rather than an edge.
		float lip = exp(-pow((d - r - w * 0.45) / (w * 0.40), 2.0));
		// The wake behind it — a faint fill that decays inward, so the ring drags a little light with it instead of
		// leaving a clean hole where the sigil used to be. At 0.14 it filled the whole disc and the ring came out as
		// a solid cloud with an outline; this has to stay barely there.
		float wake = smoothstep(r, r - 0.22, d) * (1.0 - step(r, d)) * 0.05;

		a += (front * 0.72 + lip * 0.42 + wake) * ring_amt;
	}

	if (flash > 0.001) a += exp(-d * d * 11.0) * flash;

	if (a < 0.004) discard;
	// BUDGETED FOR BLOOM. The grove renders with Glow.Rich, so anything much above 1.0 additive is smeared by the
	// post chain into a soft white ball several times its own size — which is exactly what happened: a 1.7 cap put a
	// cartoon poof cloud over the stone and the ring inside it read as an outline drawn around a blob. Everything
	// here now lives under 1.0 and lets the glow do the widening, which is what it is for.
	// Only the very hottest part is allowed near white; the body of the wave must keep the damage type's hue, which
	// is the whole reason the ability's element is legible at the moment it is destroyed.
	vec3 cc = mix(col, min(col + vec3(0.45), vec3(1.0)), clamp((a - 0.82) * 2.4, 0.0, 1.0));
	ALBEDO = cc * min(a, 1.0);
	ALPHA = 1.0;
}
