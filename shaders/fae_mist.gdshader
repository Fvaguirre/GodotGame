shader_type spatial;

// FAE MIST — the LIVE layer of a Fae ground field: churning mist, an animated boundary, and the damage wave.
//
// This sits ON TOP of a Decal, it does not replace it. The decal paints the terrain (it projects downward, so it can
// never clip through a hill); this shader adds the motion the decal physically cannot have, because a decal projects
// a static texture. Two layers, each doing the half it is good at.
//
// It is drawn on a TERRAIN-CONFORMING mesh (see Game.ConformDisc) rather than a flat quad — a flat quad is what was
// getting sliced by rocks in the first place. UVs are mapped across the disc's bounding square, so the maths below is
// the same as it would be on a quad.
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, blend_add;

uniform vec3  tint : source_color = vec3(1.00, 0.74, 0.90);
uniform vec3  rim_tint : source_color = vec3(1.00, 0.90, 0.97);
uniform float gain = 1.0;
uniform float density = 0.55;    // how thick the churning mist reads
uniform float drift = 0.06;      // scroll speed of the fog
uniform float rim = 1.0;         // boundary shimmer (the decal draws the solid ring; this animates over it)
uniform float pulse = -1.0;      // 0..1 = wave radius; negative = no wave this frame
uniform float pulse_amp = 1.0;
uniform float quality = 1.0;

float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

float vnoise(vec2 p)
{
    vec2 i = floor(p), f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = hash(i), b = hash(i + vec2(1.0, 0.0)), c = hash(i + vec2(0.0, 1.0)), d = hash(i + vec2(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

void fragment()
{
    vec2 p = (UV - 0.5) * 2.0;
    float r = length(p);
    if (r > 1.0) discard;

    // TWO LAYERS scrolling in opposite directions — one layer alone reads as a sliding texture, two read as fog that
    // is churning in place, which is what "settled" needs to look like.
    float t = TIME * drift;
    vec2 q = p * 3.2;
    float n = vnoise(q + vec2(t, t * 0.6)) * 0.6;
    if (quality > 0.5) n += vnoise(q * 2.3 - vec2(t * 0.8, t * 1.3)) * 0.4;

    // thicker toward the middle, feathering out well before the rim so the fog never ends on a hard circle
    float body = smoothstep(1.0, 0.35, r);
    float fog = n * body * density;

    // THE BOUNDARY, solid ring + travelling shimmer. This is drawn HERE and nowhere else: a Decal layered underneath
    // glowed over its whole projection box (emission is not cut by the texture alpha), which showed up as a bright
    // SQUARE around the field. One layer, on a disc mesh that has no corners to begin with.
    float ring = smoothstep(0.035, 0.0, abs(r - 0.955)) * rim;
    ring += smoothstep(0.012, 0.0, abs(r - 0.90)) * rim * 0.35;
    float shim = smoothstep(0.030, 0.0, abs(r - 0.955));
    shim *= (0.55 + 0.45 * sin(atan(p.y, p.x) * 6.0 + TIME * 1.6)) * rim * 0.6;

    // THE DAMAGE WAVE. Rolls outward once per tick; brightest at its front, fading as it reaches the rim.
    float wave = 0.0;
    if (pulse >= 0.0)
    {
        float w = smoothstep(0.10, 0.0, abs(r - pulse));
        wave = w * (1.0 - pulse * 0.65) * pulse_amp;
    }

    vec3 col = tint * (fog + wave * 0.8) + rim_tint * (ring + shim + wave * 0.55);
    float a = clamp(fog + ring + shim + wave, 0.0, 2.0);
    // unshaded => ALBEDO is the output colour; EMISSION is ignored (see fae_wing for the bug this caused once)
    ALBEDO = col * gain;
    ALPHA = 1.0;
    if (a <= 0.003) discard;
}
