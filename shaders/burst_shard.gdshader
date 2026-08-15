shader_type spatial;
// BURST SHARD — every flying piece of the unmaking: the shards thrown off the sigil, the fragments of the snapped
// thread, and the embers that linger after both. All of them are ONE MultiMesh per kind, so a burst that reads as
// forty pieces of debris costs two draw calls and two nodes rather than forty of each.
//
// Per-instance state arrives through INSTANCE_CUSTOM, packed by Respec.cs:
//   r = age, 0 at birth -> 1 at death      g = per-piece seed       b = intensity (0 parks a dead instance)
// C# owns the motion (position, velocity, drag, tumble) because it also owns where the thread WAS at the instant it
// broke; the shader owns the shape and the dying, which is the part that has to be per-pixel to look like light.
//
// Same trap as the rest of the additive shaders in this folder: `unshaded` outputs ALBEDO and IGNORES EMISSION.
render_mode blend_add, unshaded, cull_disabled, depth_draw_never, shadows_disabled;

uniform vec3 col : source_color = vec3(1.0);
uniform int kind = 0;            // 0 = streak (a comet lying along local +X), 1 = mote (a soft drifting ember)
uniform float energy = 1.0;

varying vec4 icd;

void vertex() { icd = INSTANCE_CUSTOM; }

void fragment() {
	float age = icd.r;
	float sd = icd.g;
	float inten = icd.b;
	float life = 1.0 - age;
	if (life <= 0.001 || inten <= 0.001) discard;

	float a;
	if (kind == 1) {
		// EMBER. A round soft dot that flickers on its own clock and dies on a squared curve, so the tail of the
		// burst thins out gradually instead of all of it switching off together.
		float d = length(UV - 0.5) * 2.0;
		float flick = 0.62 + 0.38 * sin(TIME * (14.0 + sd * 26.0) + sd * 37.0);
		a = exp(-d * d * 7.0) * flick * life * life;
	} else {
		// STREAK. UV.x runs 0 at the TAIL to 1 at the HEAD (QuadMesh maps UV.x along local X, and C# points local +X
		// along the direction of travel). The silhouette is a teardrop — pinched to nothing at the tail, widest and
		// brightest just behind the head — which is what separates a comet from a drawn line.
		float x = UV.x;
		float y = abs(UV.y - 0.5) * 2.0;
		float w = smoothstep(0.0, 0.28, x) * mix(0.07, 0.40, x);
		float core = exp(-pow(y / max(w, 0.02), 2.0));
		float head = exp(-pow((x - 0.94) / 0.18, 2.0));
		a = core * (0.30 + 0.80 * x) + core * head * 0.75;
		a *= life;
	}

	a *= inten * energy;
	if (a < 0.004) discard;
	// Same bloom budget as burst_ring: under 1.0, and white reserved for the hottest sliver of the head. At
	// (a - 0.5) * 1.4 every shard was fully whitened along its whole length and 26 of them read as a dandelion clock
	// rather than as pieces of a burning sigil.
	vec3 cc = mix(col, min(col + vec3(0.40), vec3(1.0)), clamp((a - 0.80) * 2.6, 0.0, 1.0));
	ALBEDO = cc * min(a, 1.0);
	ALPHA = 1.0;
}
