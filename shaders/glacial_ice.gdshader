shader_type spatial;
// GLACIAL ICE — every solid ice form in the game: the Frost Wall barrier, Glacial Vise's clapping slabs, Glacial
// Sunder's spears, the Frost Elemental's body. Built against Mei's freeze wall as reference.
//
// SPACES. Read this before touching anything below, because getting it wrong silently kills the material and leaves
// no obvious cause. In a Godot 4 spatial fragment():
//     VERTEX / NORMAL / VIEW are VIEW space.        MODEL_MATRIX * VERTEX is WORLD space.
// An earlier build computed fresnel as dot(world_normal, VIEW) — mixing the two — which collapses to a fixed
// world-directional wash that does not respond to the camera AT ALL. Every view-dependent cue (fresnel, the
// environment reflection, both specular lobes) was therefore dead, and the ice rendered as flat moulded plastic no
// matter how the colour ramps were tuned. Six art passes chased that with palette changes and none of them could
// have worked. Everything here now works in WORLD space, converted once, at the top of fragment().
//
// WHAT MAKES IT READ AS ICE, in the order the eye picks it up:
//   1. REFLECTIONS OF SOMETHING ELSE. "Wet" is not a high F0 — a dielectric is only ~8% reflective. It is bright,
//      high-contrast, DIFFERENTLY COLOURED things appearing in the surface. An environment term whose stops are
//      derived from the ice's own colour is arithmetically a flat brightness offset, not a reflection.
//   2. ABSORPTION, not refraction. Colour depth is Beer-Lambert through real thickness, baked per-vertex by
//      IceWall.RoundBlock. Refraction is a distortion effect and matters far less — it is also impossible here,
//      since shaders/CLAUDE.md forbids a screen texture.
//   3. TWO SPECULAR LOBES. One tight, one broad. A lone tight lobe is a point glint that aliases away on a low-poly
//      block; the reference's highlights are LONG SMEARS, which is what the broad lobe supplies.
//   4. INTERNAL STRUCTURE AT 30-100cm. Higher frequencies are sub-pixel at gameplay distance and integrate to a flat
//      constant — over-correcting away from a visible noise lattice erases the detail completely.
// depth_prepass_alpha: ALPHA is written unconditionally (the shatter needs it), which otherwise parks this in the
// TRANSPARENT pipeline for its whole life — per-object sorting across ~40 mutually overlapping blocks, no depth
// prepass, excluded from SSAO/SSIL and degraded shadow casting, all to support a 0.42s dissolve.
render_mode blend_mix, depth_draw_opaque, depth_prepass_alpha, cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec3 ice_col : source_color = vec3(0.42, 0.86, 0.98);
uniform vec3 deep_col : source_color = vec3(0.05, 0.34, 0.52);   // thick cores
uniform vec3 rime_col : source_color = vec3(0.91, 0.97, 1.00);   // frosted crust at the foot
uniform vec3 sky_col : source_color = vec3(1.00, 0.97, 0.90);    // what the ice REFLECTS — warm white, NOT the ice
uniform vec3 gnd_col : source_color = vec3(0.22, 0.16, 0.10);    // …and the sepia ground below it
uniform float wall_h = 6.0;          // the WALL's height (not the block's) — for the rime gradient
uniform float wall_base_y = 0.0;     // …and its base in world Y. Both supplied by the caller; see IceWall.Mat.
uniform float rime = 0.22;
uniform float fracture = 1.0;
uniform float melt = 0.0;            // 0 whole, 1 gone: the shatter dissolve
uniform int quality = 2;             // 0 low / 1 med / 2 high — gates the extra noise octaves
uniform float seed = 0.0;
// Meshes that are NOT RoundBlock (the Sunder spears, the Frost Elemental, the vault icicle) carry no ARRAY_COLOR, so
// COLOR.r defaults to 1.0 — maximum absorption — and they rendered markedly darker than any wall block, breaking the
// "one substance" goal the shared material exists for. A caller with no baked thickness sets this instead.
uniform float thick_override = -1.0;
// BAKED ALBEDO from an authored pillar (assets/models/props/ice/ice_pillar_*.png). When bound, this REPLACES the
// procedural colour chain — and that is the entire reason the authored meshes exist. Nine procedural passes could
// not produce what a baked map gives for free: real anisotropic, planar internal fracture. Value noise is isotropic
// and can only ever make mottle. The lighting response below (fresnel, the environment term, both specular lobes) is
// kept and applied ON TOP, because that half was working and is what makes it read as WET rather than as a painted
// rock. albedo_mix = 0 falls back to fully procedural for the shard/spear callers that have no map.
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_disable;
uniform float albedo_mix = 0.0;

varying vec3 world_pos;
varying vec3 world_norm;
// Per-vertex ICE THICKNESS from IceWall.RoundBlock, normalised 0..1 — ARRAY_COLOR is 8-bit unorm, so anything above
// 1.0 is silently clipped at upload. The generator divides by its own max and sigma below compensates.
varying float thick_v;

float h31(vec3 p) { return fract(sin(dot(p, vec3(127.1, 311.7, 74.7))) * 43758.5453); }
float vnoise3(vec3 p) {
	vec3 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float n000 = h31(i), n100 = h31(i + vec3(1, 0, 0));
	float n010 = h31(i + vec3(0, 1, 0)), n110 = h31(i + vec3(1, 1, 0));
	float n001 = h31(i + vec3(0, 0, 1)), n101 = h31(i + vec3(1, 0, 1));
	float n011 = h31(i + vec3(0, 1, 1)), n111 = h31(i + vec3(1, 1, 1));
	return mix(mix(mix(n000, n100, f.x), mix(n010, n110, f.x), f.y),
	           mix(mix(n001, n101, f.x), mix(n011, n111, f.x), f.y), f.z);
}

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_norm = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	thick_v = thick_override >= 0.0 ? thick_override : COLOR.r;
}

void fragment() {
	vec3 p = world_pos + vec3(seed * 13.7);

	// ---- fields ---------------------------------------------------------------------------------------------
	// FRACTURE PLANES. abs() around the noise gives sharp CREASES rather than blobs — a crease is a cleavage plane
	// seen edge-on. These MUST reach the surface: an earlier build computed this field and used it ONLY inside the
	// melt branch, paying two 8-tap noise evaluations per pixel during play and discarding the result, which is
	// exactly why the ice had no interior.
	float f1 = abs(vnoise3(p * 2.6) - 0.5) * 2.0;
	float fr = f1;
	if (quality > 0) fr = mix(f1, f1 * 0.62 + abs(vnoise3(p * 6.2 + 11.0) - 0.5) * 2.0 * 0.38, 0.9);
	// VERTICAL STREAKS — squashing Y before sampling stretches the noise into fibres running down the block.
	float stri = vnoise3(vec3(p.x * 5.0, p.y * 0.95, p.z * 5.0));
	if (quality > 1) stri = stri * 0.7 + vnoise3(vec3(p.x * 10.6, p.y * 2.2, p.z * 10.6)) * 0.3;
	// 1.8, was 0.55. At 0.55 one noise cell was 180cm — WIDER than a block — so every field integrated to a
	// per-block constant and the close-up read as a blank cyan field with no interior at all.
	float veil = vnoise3(p * 1.8 + 5.0);

	// ---- world-space view basis, built ONCE (see SPACES, top of file) ----------------------------------------
	// The normal is perturbed FIRST so the reflection and both lobes see the broken-up normal. Computing them from
	// the smooth normal and perturbing afterwards — an earlier build did exactly that — denies the two terms that
	// most need per-pixel break-up the only thing that would give it to them.
	vec3 wn = normalize(world_norm);
	if (quality > 0) {
		float e = 0.055;
		vec3 q = p * 2.0;
		vec3 g = vec3(vnoise3(q + vec3(e, 0, 0)) - vnoise3(q - vec3(e, 0, 0)),
		              vnoise3(q + vec3(0, e, 0)) - vnoise3(q - vec3(0, e, 0)),
		              vnoise3(q + vec3(0, 0, e)) - vnoise3(q - vec3(0, 0, e)));
		// /(2e) makes this an actual GRADIENT — without it the strength silently scales with the epsilon, so anyone
		// tuning e changes the normal deflection without knowing. At the old weight this was ~3 degrees, an order of
		// magnitude short of the "per-pixel break-up" the reflection and both lobes need.
		g /= (2.0 * e);
		wn = normalize(wn + g * 0.16 * fracture);
	}
	vec3 wv = normalize((INV_VIEW_MATRIX * vec4(VIEW, 0.0)).xyz);
	float fres = pow(1.0 - clamp(dot(wn, wv), 0.0, 1.0), 2.2);

	// ---- the rime crust, measured from the WALL's foot --------------------------------------------------------
	// Against the WALL's base, not each block's origin. Measured per-block, hn sat in 0.4..0.7 for every block on
	// the wall, so the crust was arithmetically zero everywhere and the wall met the ground with no transition —
	// the grounding cue never rendered at all.
	float hn = clamp((world_pos.y - wall_base_y) / max(wall_h, 0.001), 0.0, 1.0);
	float crust = 1.0 - smoothstep(0.0, max(rime, 0.001), hn);
	crust = clamp(crust + (veil - 0.5) * 0.30, 0.0, 1.0);

	// ---- colour ------------------------------------------------------------------------------------------------
	// BEER-LAMBERT through the baked thickness: red absorbs hardest, so thick cores go deep saturated teal while
	// thin edges and small blocks stay pale cyan.
	vec3 sigma = vec3(1.35, 0.42, 0.20) * 2.2;
	vec3 c = ice_col * exp(-thick_v * sigma * 0.55);
	// The creases go DARK and DEEP — "structure seen through the surface", and the reason the fracture field exists.
	c = mix(c, deep_col, pow(1.0 - fr, 3.0) * 0.45);
	// The flat pulls stay WEAK: at a ~0.5 mean these drag every pixel toward one colour by their full weight, which
	// undoes the per-block differentiation Beer-Lambert just bought.
	c = mix(c, deep_col, veil * 0.07);
	c = mix(c, deep_col, stri * 0.05);   // halved: at a ~0.5 mean these were flat per-block darkening
	// NO WHITE IN ALBEDO. White belongs in the specular; painted here it coats every rounded edge and reads as soap.
	c = mix(c, mix(ice_col, rime_col, 0.5), crust * 0.35);
	// The baked map carries the interior; ice_col still tints it so all ice in the game stays one substance and the
	// element's colour language holds.
	if (albedo_mix > 0.001) {
		vec3 baked = texture(albedo_tex, UV).rgb;
		c = mix(c, baked * mix(vec3(1.0), ice_col * 1.25, 0.55), albedo_mix);
	}
	ALBEDO = c;

	ALPHA = (melt > 0.001) ? clamp(smoothstep(melt - 0.12, melt + 0.02, (1.0 - hn) * 0.55 + fr * 0.45), 0.0, 1.0) : 1.0;

	ROUGHNESS = mix(mix(0.12, 0.30, stri) + (1.0 - fr) * 0.06, 0.40, crust);   // 0.02 was a mirror on a flat plateau: one blown facet
	METALLIC = 0.0;
	SPECULAR = 0.9;
	NORMAL = normalize((VIEW_MATRIX * vec4(wn, 0.0)).xyz);   // hand the perturbed normal back in VIEW space

	// ---- fake environment + two specular lobes ------------------------------------------------------------------
	// A three-stop gradient on the WORLD reflection vector. The stops are deliberately NOT derived from ice_col: a
	// reflection whose content matches the surface it sits on is a flat brightness offset. The reference's bright
	// smears are a warm-white cathedral appearing in cyan ice, and that hue CONTRAST is the effect.
	vec3 refl = reflect(-wv, wn);
	vec3 env = refl.y > 0.0 ? mix(ice_col * 0.9, sky_col, pow(clamp(refl.y, 0.0, 1.0), 0.55))
	                        : mix(ice_col * 0.9, gnd_col, pow(clamp(-refl.y, 0.0, 1.0), 0.75));
	// TWO LOBES. Tight for the hard glint, broad for the long smear. A lone 900-exponent lobe is ~3 degrees wide: on
	// a low-poly block it lands between vertices and aliases to nothing.
	vec3 key = normalize(vec3(0.35, 0.78, 0.52));
	float nh = clamp(dot(wn, normalize(key + wv)), 0.0, 1.0);
	float spec = pow(nh, 110.0) + pow(nh, 18.0) * 0.35;
	// 0.7, was 2.4. EMISSION ignores shadow, AO and the real sun, so a broad lobe over a near-constant plateau
	// normal lit the WHOLE facet at once — identical white rounded rectangles stamped on every block, rather than
	// highlights that travel across the form.
	EMISSION = (env * (0.10 + fres * 0.55) + vec3(spec) * 0.7) * (1.0 - melt);
}
