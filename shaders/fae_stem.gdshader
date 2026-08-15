shader_type spatial;

// FAE STEM — the stalk of the Heartbloom. It is not a plant: it is a channel of fae energy the flower is drawn up
// through, so it glows from the inside, its edges are the brightest part, and light runs UP it toward the bloom.
//
// The first version used a painterly wood/leaf material and read exactly like what it was — a green-brown pole.
// Energy needs three things a lit material cannot give it: a hot fresnel rim so the tube has no solid surface, flowing
// bands so it reads as moving through, and additive blending so it never darkens what is behind it.
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, blend_add;

uniform vec3  tint : source_color = vec3(1.00, 0.74, 0.90);
uniform vec3  core_tint : source_color = vec3(1.00, 0.93, 0.99);
uniform float gain = 1.0;
uniform float flow = 1.4;      // how fast the energy runs up the stem
uniform float bands = 7.0;     // how many pulses are visible along it
uniform float rim_pow = 2.2;   // tightness of the edge glow
uniform float quality = 1.0;

void fragment()
{
    // EDGE-LIT: facing away from the viewer is where a translucent tube piles up depth, so the silhouette is hottest.
    float fres = pow(1.0 - abs(dot(normalize(NORMAL), normalize(VIEW))), rim_pow);

    // energy running UP toward the bloom (UV.y is along the stem)
    float run = 0.0;
    if (quality > 0.5)
    {
        float w = fract(UV.y * bands - TIME * flow);
        run = pow(1.0 - abs(w * 2.0 - 1.0), 3.0);
    }

    // a soft inner glow so the middle of the tube is not hollow
    float body = 0.30 + 0.25 * sin(UV.y * 3.0 + TIME * 0.8);

    vec3 col = tint * (body + fres * 0.9) + core_tint * (run * 0.65 + fres * 0.45);
    // unshaded => ALBEDO is the output colour; EMISSION is ignored (see fae_wing for the bug this caused once)
    ALBEDO = col * gain;
    ALPHA = 1.0;
}
