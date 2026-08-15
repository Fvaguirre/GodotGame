shader_type spatial;

// FAE STAR — the AUTHORED body of a fae wisp and of her primary faelight, replacing the glowing UV-sphere both used
// to be. VISUAL_DIRECTION.md rules this out explicitly ("like every effect is a glowing sphere", "particle systems
// used without authored shapes"), and a sphere is also just a bad read: it has no orientation, so a spinning one and
// a still one look identical.
//
// The silhouette is a soft N-pointed star with a hot core and a few longer spikes, drawn on a camera-facing quad, so
// it keeps a real shape from every angle without needing authored geometry per instance.
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, blend_add;

uniform vec3  tint : source_color = vec3(1.00, 0.74, 0.90);
uniform vec3  core_tint : source_color = vec3(1.00, 0.95, 0.99);
uniform float points = 5.0;      // star points
uniform float spin = 0.6;        // radians/sec the star turns on its own
uniform float gain = 1.0;
uniform float irid = 0.45;
uniform float sparkle = 1.0;
uniform float quality = 1.0;

vec3 spectrum(float h)
{
    return 0.5 + 0.5 * cos(6.28318 * (h + vec3(0.0, 0.33, 0.67)));
}

void vertex()
{
    // Camera-facing billboard that KEEPS the node's scale — the stock billboard flag throws scale away, and these are
    // sized per-instance (a wisp body is tiny, the primary's hub is not).
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
    MODELVIEW_MATRIX = MODELVIEW_MATRIX * mat4(
        vec4(length(MODEL_MATRIX[0].xyz), 0.0, 0.0, 0.0),
        vec4(0.0, length(MODEL_MATRIX[1].xyz), 0.0, 0.0),
        vec4(0.0, 0.0, length(MODEL_MATRIX[2].xyz), 0.0),
        vec4(0.0, 0.0, 0.0, 1.0));
}

void fragment()
{
    vec2 p = (UV - 0.5) * 2.0;
    float r = length(p);
    if (r > 1.0) discard;

    float ang = atan(p.y, p.x) + TIME * spin;

    // STAR BODY. The radius the star reaches at this angle: a cosine lobe raised to a power gives points with concave
    // valleys between them, which is what separates a star from a flower.
    float lobe = abs(cos(ang * points * 0.5));
    float reach = mix(0.30, 0.92, pow(lobe, 1.6));
    float body = smoothstep(reach, reach * 0.35, r);

    // four LONG spikes on the cardinal axes — the classic sparkle cross, and the thing that makes it read as light
    // rather than as a solid object
    float cross_ = 0.0;
    if (quality > 0.5)
    {
        float sx = smoothstep(0.055, 0.0, abs(p.y)) * smoothstep(1.0, 0.15, abs(p.x));
        float sy = smoothstep(0.055, 0.0, abs(p.x)) * smoothstep(1.0, 0.15, abs(p.y));
        cross_ = (sx + sy) * 0.85 * sparkle;
    }

    // hot core
    float core = smoothstep(0.34, 0.0, r);

    // iridescent fringe out at the points, so the pink is never a flat wash
    vec3 iri = spectrum(ang * 0.16 + r * 0.5) * irid * smoothstep(0.15, 0.85, r);

    float a = clamp(body * 0.85 + cross_ + core * 1.25, 0.0, 3.0);
    vec3 col = tint * (body * 0.9 + cross_ * 0.6) + core_tint * (core * 1.15 + cross_ * 0.5) + iri * body;

    // unshaded => ALBEDO is the output colour; EMISSION is ignored here (see fae_wing for the bug this caused once)
    ALBEDO = col * a * gain;
    ALPHA = 1.0;
}
