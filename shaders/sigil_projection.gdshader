shader_type spatial;
// SIGIL PROJECTION — the Unweaving Stone throws one of these into the air per equipped ability, one per slot,
// showing that ability's damage type. Authored art (assets/ui/sigils/<damagetype>.png) supplies the emblem, the
// ring and the ornament; this shader supplies the LIFE. A static texture on a quad is a sticker — what makes it
// read as a projection is that it breathes, that light sweeps through it, that it never quite holds still, and
// that it comes apart along its own forms when the ability is unwoven.
//
// The art is glow-on-transparent and already carries its element's colour, so `tint` is applied with a light hand:
// pushing a finished orange flame further toward its own hue just clips it. Alpha came from luminance at import.
//
// render_mode notes, all load-bearing:
//   blend_add        — this is emitted light. Alpha-blending would darken the rock behind it.
//   unshaded         — it is the light source, not a lit surface. NOTE: under `unshaded` Godot outputs ALBEDO and
//                      IGNORES EMISSION entirely. Writing the colour to EMISSION here renders pure black, and
//                      additive black is invisible — with a clean compile and no SHADER ERROR anywhere. That cost
//                      a full debugging cycle once; do not "fix" ALBEDO back to EMISSION.
//   depth_draw_never — additive geometry that writes depth punches a hole in everything drawn after it.
//   cull_disabled    — the stone turns to face whoever it rose for, but they can walk around it.
render_mode blend_add, unshaded, cull_disabled, depth_draw_never, shadows_disabled;

// repeat_disable is LOAD-BEARING. `fit` below deliberately samples OUTSIDE 0..1 to leave a margin around the art,
// and Godot's default sampler repeat would tile the emblem into that margin — four extra sigils, cropped, in the
// corners of every projection.
uniform sampler2D sigil_tex : source_color, filter_linear_mipmap, repeat_disable;
uniform vec3 tint : source_color = vec3(1.0);
// THE MARGIN. The art is drawn at 1/fit of the quad, and the quad is grown by the same factor in C# so the emblem
// keeps its on-screen size. Everything that reaches OUTSIDE the emblem — the halo (which samples a 1.16x copy), the
// burst's expansion, the shake — now has room to do it inside the quad. Without this the halo was already clipped at
// spawn and the burst's growth hit the quad's rectangular edge, which is the "you can see the invisible quad"
// artefact: a hard straight cut across expanding light, the one thing that cannot be read as an explosion.
uniform float fit = 1.45;
uniform float energy = 1.0;          // master brightness. The ceremony rides this to 0 as the slot empties.
uniform float seed = 0.0;            // per-slot phase so a row of eight never pulses in unison
uniform float dissolve = 0.0;        // 0 = whole, 1 = fully unwoven
uniform float shake = 0.0;           // 0..1 — the mark rattling in its frame as she closes on it
uniform float burst = 0.0;           // 0..1 — the unmaking: it flies apart into its own light
uniform float halo = 0.55;           // strength of the soft bloom sampled from a scaled-up copy of the art
uniform float sweep_amt = 0.55;      // brightness of the light band travelling through the emblem

float hash21(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float vnoise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash21(i), hash21(i + vec2(1, 0)), f.x),
	           mix(hash21(i + vec2(0, 1)), hash21(i + vec2(1, 1)), f.x), f.y);
}

void fragment() {
	vec2 quv = UV;                                        // QUAD space — 0..1 across the mesh, margin included
	float t = TIME + seed * 6.283;

	// SHAKE. Two fast, unrelated frequencies on each axis so it reads as a rattle rather than a wobble — a single
	// sine looks like the sigil is swaying on a string, which is the opposite of "something is gripping this".
	if (shake > 0.001) {
		quv += vec2(sin(t * 47.0) * 0.6 + sin(t * 31.0) * 0.4,
		            cos(t * 53.0) * 0.6 + cos(t * 37.0) * 0.4) * shake * 0.022;
	}

	// BURST — WIND-UP, THEN GO. The rejected version only ever grew, from the first frame, at a constant rate: a
	// sticker being enlarged. An explosion needs the opposite beat first, so the mark now COMPRESSES for a tenth of
	// a second (and brightens as it compresses, see the flare below) before it lets go. The growth after that is
	// capped: the sigil's own art is not the explosion — the ring, the shards and the snapped thread are — and the
	// art is faded out well before it could reach the margin. It hands the beat over instead of trying to carry it.
	float bo = burst;
	float scl = 1.0;
	if (bo > 0.001) {
		float inhale = smoothstep(0.0, 0.09, bo) * (1.0 - smoothstep(0.09, 0.16, bo));
		scl = (1.0 - 0.17 * inhale) * (1.0 + 0.46 * smoothstep(0.10, 0.62, bo));
	}
	// ART space. fit pushes the sampled window OUTSIDE the quad (leaving the margin); scl shrinks it back in as the
	// mark blows up. Sampling outside 0..1 is safe and INTENDED here — see repeat_disable on the uniform.
	vec2 uv = 0.5 + (quv - 0.5) * (fit / scl);
	// The art is gone before its outer edge could ever reach the margin, let alone the quad's rectangle.
	// FASTER. At (0.14, 0.58) the emblem was still crisply legible in the middle of its own explosion, which reads as
	// debris passing IN FRONT of an intact sigil rather than as debris that used to BE it.
	float art_fade = 1.0 - smoothstep(0.10, 0.42, bo);

	vec4 s = texture(sigil_tex, uv);
	float a = s.a;

	// HALO: the same art sampled from a slightly larger copy, added underneath at low weight. One extra texture
	// fetch buys an outward bloom that follows the emblem's real shape — which no radial gradient can fake, and
	// which is what stops the quad's contents reading as a decal pasted flat on the air.
	vec2 huv = (uv - 0.5) * 0.86 + 0.5;
	float ha = texture(sigil_tex, huv).a;

	// BREATHE — slow, shallow. A projection that is perfectly steady reads as a texture; one that pumps hard reads
	// as a warning light. This stays under 10%.
	float breathe = 0.94 + 0.06 * sin(t * 1.35);

	// SWEEP — a band of extra brightness travelling up through the emblem, catching the ring and the ornaments as
	// it passes. This is the single strongest "this is being actively projected" cue in the whole effect.
	float sweep = exp(-pow(fract(uv.y * 0.9 - t * 0.16) - 0.5, 2.0) * 26.0);

	// two flickers at unrelated rates, deliberately never dipping far enough to read as a fault
	float flick = 0.93 + 0.05 * sin(t * 17.0 + seed * 31.0) + 0.03 * sin(t * 5.1 + seed);

	// DISSOLVE — noise-thresholded and biased so it eats from the BOTTOM UP, with the edge of the burn running
	// hot. The sigil comes apart in its own forms instead of fading uniformly; a uniform fade reads as a bug,
	// an unravelling reads as intent, and intent is the entire point of this feature.
	float n = vnoise(uv * 7.0 + vec2(seed * 13.0, -t * 0.35));
	float thr = dissolve * 1.25 - (1.0 - uv.y) * 0.25;
	float burn = smoothstep(thr - 0.10, thr, n);      // 1 = still present
	float edge = (1.0 - burn) * smoothstep(thr - 0.16, thr - 0.02, n);
	a *= burn;
	ha *= burn;

	// Radial streaking during the burst: sample again a little further along the outward ray and add it, which
	// smears every stroke into a thread pointing away from the centre. Two taps is enough to read as motion.
	if (bo > 0.001) {
		vec2 c2 = uv - 0.5;
		float st1 = texture(sigil_tex, 0.5 + c2 * (1.0 - 0.14 * bo)).a;
		float st2 = texture(sigil_tex, 0.5 + c2 * (1.0 - 0.28 * bo)).a;
		a = max(a, max(st1, st2) * (1.0 - bo * 0.35));
		ha = max(ha, st1 * 0.8);
	}

	float amt = (a * breathe * (1.0 + sweep * sweep_amt) + ha * halo * 0.55) * flick * energy;
	// THE BLOOM BUDGET — the one additive shader in this feature that never had it, and the reason the LUNAR mark
	// rendered as a white disc twice the size of its neighbours with the crescent drowning inside it.
	// Every other element has at least one LOW channel (ember 0.21 blue, nature 0.00 blue), so its output stays under
	// the scene's glow threshold and only the hottest strokes bloom. Lunar's art is silver and its table colour is
	// 0.11-saturated, so every channel is high at once: the whole emblem clears the threshold together and the post
	// chain returns one ball of light. Capping here — before the burst's flare, which is ALLOWED to blow out because
	// that is a deliberate moment — keeps the strokes brighter than the wash they sit in, which is the only thing
	// that lets an emblem read as an emblem. Same rule as energy_trail's cap and the burst's; see burst_ring.
	amt = min(amt, 1.0);
	// THE FLARE peaks at the pop — the end of the wind-up, not the start of the burst — so the brightest frame of the
	// whole mark is the frame it comes apart on. Then art_fade takes it to nothing while the ring and the shards are
	// still travelling, which is what makes the debris read as having come OUT of it.
	// 2.0, not 3.4 — the scene's glow multiplies whatever comes out of here, and at 3.4 the flare alone bloomed into
	// a white ball big enough to hide the shock front it was supposed to be launching.
	if (bo > 0.001) amt *= (1.0 + 2.0 * exp(-pow((bo - 0.13) / 0.085, 2.0))) * art_fade;
	// A CIRCULAR CUT-OFF, always on. The last line of defence against the quad: whatever the halo, the shake and the
	// burst do between them, the projection fades out along a circle inside the mesh and can never show a straight
	// edge or a corner. Costs one length() and removes an entire class of artefact.
	amt *= 1.0 - smoothstep(0.44, 0.50, length(quv - 0.5));
	if (amt < 0.004) discard;                          // additive: cheaper to drop than to blend nothing

	// The art owns its colour; tint only leans it a little toward the damage table so the sigil, the card and the
	// trail all agree. The burn edge goes near-white because a dissolving edge is hotter than what it is eating.
	// HOW MUCH THE TINT IS ALLOWED TO SAY depends on whether the ART has an opinion. The ember mark is painted orange
	// and the nature one green — they carry their element already, and leaning on them just clips a finished colour.
	// The LUNAR mark is painted in silver: 0.07 saturated, no hue of its own at all, so a light-handed tint leaves it
	// white and the whole emblem blooms into a disc. Weighting the mix by the art's own saturation covers both without
	// a per-element exception: art that has a hue keeps it, art that has none takes the damage table's.
	float amax = max(s.r, max(s.g, s.b));
	float amin = min(s.r, min(s.g, s.b));
	float asat = amax > 0.0001 ? (amax - amin) / amax : 0.0;
	vec3 c = mix(s.rgb, s.rgb * tint, mix(0.90, 0.35, clamp(asat / 0.35, 0.0, 1.0)));
	c = mix(c, min(c + vec3(0.7), vec3(1.0)), edge * 0.85);

	ALBEDO = c * amt;
	ALPHA = 1.0;                                       // blend_add already scales by alpha; folding amt in twice squares the falloff
}
