shader_type spatial;

// FAE WING — a single translucent petal/wing, used by the Fae witch's orbiting guardians (four per wisp) and by her
// primary faelight (four radial petals). A flat quad on an emissive material read as a lit rectangle no matter what
// colour it was; the shape has to live in the shader or the silhouette is a rectangle.
//
// blend_add + cull_disabled is the same reasoning as fae_orb: overlapping wings brighten where they cross (which is
// what a translucent insect wing actually does) and the back face is free, so one quad reads as a wing from any side.
// depth_draw_never keeps a crossing pair from cutting holes in each other.
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, blend_add;

uniform vec3  tint : source_color = vec3(1.00, 0.74, 0.90);
uniform vec3  edge_tint : source_color = vec3(1.00, 0.93, 0.99);   // the hot leading edge
uniform float gain = 1.0;        // overall brightness; additive, so this never clips the hue toward white
uniform float irid = 0.5;        // rainbow fringing across the membrane
uniform float veins = 0.6;       // how strongly the ribs read
uniform float taper = 0.35;      // how much the wing fades out toward its tip
uniform float shimmer = 1.0;     // travelling glints along the membrane
uniform float quality = 1.0;

// cheap hue wheel — a full HSV conversion is wasted on a fringe this subtle
vec3 spectrum(float h)
{
    return 0.5 + 0.5 * cos(6.28318 * (h + vec3(0.0, 0.33, 0.67)));
}

void fragment()
{
    // UV.y runs root(0) -> tip(1); UV.x is across the membrane
    float t = clamp(UV.y, 0.0, 1.0);
    float x = UV.x - 0.5;

    // PETAL SILHOUETTE. Half-width peaks mid-wing and closes at both root and tip, so the quad's corners are never
    // visible. pow() on t biases the widest point outward, which is what makes it read as a wing and not a leaf.
    float halfW = 0.52 * sin(3.14159 * pow(t, 0.62));
    float d = abs(x) / max(halfW, 0.0001);
    float body = smoothstep(1.02, 0.45, d);
    if (body <= 0.001) discard;   // outside the petal — never shade it

    // membrane falls off toward the tip so the wisp's mass stays at its core
    float fade = mix(1.0, taper, t);

    // RIBS radiating from the root. They curve with the silhouette (scaled by halfW) instead of running straight,
    // otherwise they slide off the shape near the tip.
    float rib = 0.0;
    if (quality > 0.5)
    {
        float r = (x / max(halfW, 0.0001)) * 2.6 + t * 1.4;
        rib = smoothstep(0.42, 0.0, abs(fract(r) - 0.5)) * veins * (1.0 - t * 0.55);
    }

    // hot rim along the leading edge + the outline, which is what sells "lit from within"
    float rim = smoothstep(0.55, 1.02, d) * 1.35;

    // travelling glint so a still wing still looks alive
    float glint = 0.0;
    if (quality > 0.5)
        glint = pow(max(0.0, sin(t * 7.0 - TIME * 2.4 + x * 3.0)), 12.0) * 0.55 * shimmer;

    // iridescence keyed off position across the membrane AND view angle, so it shifts as she orbits
    float fres = pow(1.0 - abs(dot(normalize(NORMAL), normalize(VIEW))), 2.0);
    vec3 iri = spectrum(t * 0.55 + d * 0.25 + fres * 0.35) * irid * (0.35 + 0.65 * fres);

    vec3 col = tint * (0.55 + rib) + edge_tint * (rim + glint) + iri;
    float a = (body * fade) * (0.34 + rib * 0.5 + rim * 0.55 + glint);

    // UNSHADED WRITES ALBEDO, NOT EMISSION. Under render_mode unshaded the fragment's colour IS albedo — EMISSION is
    // simply dropped. This shader originally set ALBEDO to black and put everything in EMISSION, so with blend_add it
    // rendered pure black, and black added to the frame is INVISIBLE. The wings were never on screen; the guardians
    // looked like plain spheres because that is literally all that was drawing. Match fae_orb: write ALBEDO.
    ALBEDO = col * a * gain * 1.6;
    ALPHA = 1.0;   // additive: brightness carries the shape, alpha would double-darken it
}
