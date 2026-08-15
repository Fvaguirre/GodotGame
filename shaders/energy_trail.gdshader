shader_type spatial;
// ENERGY TRAIL — the filament web running from the Unweaving Stone's face out to each projected sigil.
//
// This replaces a solid emissive BOX per slot. A box is a rod: one silhouette, one value, no motion, and at any
// real length it reads as a plank rather than as a thread of light. The reference art the feature is built to has
// several fine, wandering strands per sigil with little beads of light crawling along them, so that is what this
// draws — per pixel, on one flat ribbon, with no extra geometry.
//
// UV convention (a plain QuadMesh laid along the run):
//   UV.x — 0 at the STONE, 1 at the SIGIL.  UV.y — across the ribbon's width.
//
// Same unshaded/ALBEDO trap as sigil_projection.gdshader: under `unshaded` Godot outputs ALBEDO and ignores
// EMISSION, so writing colour to EMISSION renders black and additive black is invisible — with a clean compile.
render_mode blend_add, unshaded, cull_disabled, depth_draw_never, shadows_disabled;

uniform vec3 col : source_color = vec3(1.0, 0.8, 0.4);
uniform float energy = 1.0;
uniform float seed = 0.0;
uniform float dissolve = 0.0;        // the unweave: strands let go from the STONE end first and retract to the sigil
uniform int strands = 4;
uniform float wander = 0.22;         // how far a strand strays across the ribbon
// TENSION, 0 = hanging loose, 1 = dead taut. The shrine feeds this from how much of the carry the weaver has spent.
// Straightening the ribbon's GEOMETRY is not enough to make a thread look taut: this shader draws four independently
// wandering filaments, so at zero sag the strands still wave and the bundle reads as loose wisps. Under tension the
// strands have to gather into one line and stop moving — that is what a thread being pulled tight actually looks
// like, and without it the whole carry beat reads as her towing a piece of string that never cares.
uniform float taut = 0.0;
uniform float bead_rate = 0.55;      // beads of light per second travelling the run

float hash11(float n) { return fract(sin(n * 127.1) * 43758.5453); }

void fragment() {
	vec2 uv = UV;
	float t = TIME + seed * 6.283;

	float acc = 0.0;
	float bead = 0.0;
	for (int k = 0; k < 4; k++) {
		if (k >= strands) break;
		float fk = float(k);
		float ph = hash11(seed * 7.0 + fk * 3.3) * 6.283;
		// Two summed sines of unrelated period: one clean sine reads as a drawn wave, two read as a strand that
		// happens to be hanging there. Amplitude is pinched to zero at BOTH ends so every strand actually meets
		// the stone and the sigil instead of floating off the ribbon's edge.
		float pinch = sin(uv.x * 3.14159);
		// Tension gathers the strands toward the centreline AND slows their travel: a taut line does not ripple.
		float wnd = wander * mix(1.0, 0.10, taut);
		float tt = t * mix(1.0, 0.18, taut);
		float y = 0.5 + wnd * pinch * (0.62 * sin(uv.x * 5.1 + ph + tt * 0.5)
		                             + 0.38 * sin(uv.x * 9.7 - ph * 1.7 + tt * 0.31));
		float d = abs(uv.y - y);

		// a hair-thin core inside a soft bloom — the bloom is what makes it light rather than wire
		// Weighted DOWN hard. Three strands each contributing a full-strength core plus bloom summed to ~3.0 before
		// energy even applied, so every filament saturated to flat white and the damage colour — the whole reason the
		// trail is tinted at all — was lost. A filament should read as a thread of that element's light, not a laser.
		// MUCH tighter. At 0.005-0.013 with a bloom falling off over ~1/62 of the ribbon, each strand was a broad soft
		// wisp — smoke, not thread. A filament has to have a hard bright centre and almost no skirt; the delicacy comes
		// from being THIN and numerous, not from being soft.
		acc += (1.0 - smoothstep(0.0022, 0.0055, d)) * 0.55;
		acc += exp(-d * 150.0) * 0.10;

		// BEADS crawling toward the sigil. The whole "energy is flowing INTO the projection" read lives here.
		float travel = fract(uv.x - t * bead_rate + fk * 0.37);
		float b = exp(-pow(travel - 0.5, 2.0) * 620.0);
		bead += b * exp(-d * 140.0);
	}

	// ENDS: fade into the rock face so the strand does not terminate in a visible cut edge, and stay bright at the
	// sigil end where it should look anchored.
	float ends = smoothstep(0.0, 0.16, uv.x) * (1.0 - smoothstep(0.93, 1.0, uv.x) * 0.35);

	// The unweave lets go at the STONE end and the slack retracts toward the sigil, which is what makes the
	// ability look released rather than switched off.
	float cut = smoothstep(dissolve * 1.15 - 0.06, dissolve * 1.15, uv.x);

	// A line under tension is BRIGHTER and its beads run harder — the energy in it has nowhere to go but along it.
	float amt = (acc + bead * 0.85 * mix(1.0, 1.8, taut)) * ends * cut * energy * mix(1.0, 1.35, taut);
	if (amt < 0.004) discard;

	// CLAMPED TO 1. This is the whole reason the filaments read white instead of their element. ALBEDO = col * amt
	// under additive blending, so the ratio between channels only survives while every channel stays under 1.0 —
	// ember is (1.0, 0.808, 0.42), so at amt > 2.4 even its BLUE reaches 1.0 and the strand saturates to pure white.
	// The damage colours are already normalised with a max channel of 1.0, so capping amt at 1.0 preserves the hue
	// exactly and simply costs brightness, which a delicate filament can afford. Only the travelling bead is allowed
	// to push past it and whiten, because a hot bead crawling up a coloured thread is the read we want.
	// 0.42, not 1.0. Clamping each ribbon at 1.0 keeps a SINGLE strand's hue perfect, but the ribbons all converge on
	// the rock and OVERLAP in screen space — and additive blending sums them, so three or four ember strands crossing
	// still reach 1.0 in every channel and go white right where they gather. The cap has to leave headroom for the
	// pile-up, not just for one layer.
	amt = min(amt, 0.42);

	// Only the travelling BEAD is allowed near white, and only at its centre — pushing the strand itself toward
	// white is what made an ember trail read as a plain glowing wire.
	vec3 c = mix(col, min(col + vec3(0.35), vec3(1.0)), clamp(bead * 0.7, 0.0, 1.0));
	ALBEDO = c * amt;
	ALPHA = 1.0;
}
