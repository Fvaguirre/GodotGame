shader_type spatial;

// WISP ROAD — the glowing ribbon a Wisp Road mote lays behind it (WispRoad.cs).
//
// Drawn on a TERRAIN-CONFORMING quad strip, not a flat plane and not a Decal:
//   • a flat plane gets sliced by every rise it crosses (the exact bug fae_mist's header records),
//   • a Decal projects a STATIC texture and cannot have light running along it, and a winding road would
//     need one box per segment.
// So the strip samples the surface at every vertex (including its two edges, so it hugs a slope across its
// width as well as along its length) and this shader does the motion.
//
// UV.x is the fraction ALONG the road, UV.y is across it (0..1). That parameterisation is what makes the
// reveal and the retraction free: `head` is where the mote has reached and `tail` is how far the road has
// already been reclaimed, so both ends are a comparison against UV.x instead of a mesh rebuild per frame.
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, blend_add;

uniform vec3  tint : source_color = vec3(1.00, 0.74, 0.90);
uniform vec3  edge_tint : source_color = vec3(1.00, 0.93, 0.99);
uniform float gain = 1.0;
uniform float head = 0.0;      // revealed as far as this — the mote's position along the ribbon
uniform float tail = 0.0;      // reclaimed up to this — the road fades TAIL-FIRST, so it visibly retracts
uniform float fade = 1.0;      // whole-road dim for the final beat
uniform float flow = 0.55;     // speed the light runs along the road, away from the caster
// Both of these are set from C# as a FRACTION OF THE ROAD'S LENGTH standing in for a fixed world distance, so a
// long road and a short one taper over the same number of metres instead of the same percentage.
uniform float cap = 0.06;      // how far each END of the road tapers out — without this the strip begins and ends
                               // on a hard bar across its full width, which is the edge that read as cut-off
uniform float soft = 0.04;     // how softly the MOVING edges (the head at the wisp, the retreating tail) fall off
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
    float along = UV.x;
    if (along > head || along < tail) discard;   // nothing laid yet ahead of the wisp, nothing left behind the tail

    float across = UV.y * 2.0 - 1.0;
    float a = abs(across);

    // The road surface. Feathered well inside the mesh edge so it never ends on a hard straight line — the strip
    // is deliberately built wider than the road reads.
    float body = smoothstep(1.0, 0.25, a);
    // TWO VERGES. This is what makes it read as a path you follow rather than a smear of light on the floor;
    // without them the ribbon has no edge to run along and looks like spilled fog.
    float verge = smoothstep(0.17, 0.0, abs(a - 0.72));

    // Light running AWAY from the caster, so the road tells you which way it goes even standing still.
    float t = TIME * flow;
    float n = vnoise(vec2(along * 26.0 - t * 6.0, across * 2.2));
    if (quality > 0.5) n = n * 0.65 + vnoise(vec2(along * 55.0 - t * 11.0, across * 3.7)) * 0.35;
    float run = smoothstep(0.52, 1.0, n) * body;

    // THE FOUR EDGES, all soft. `lead` and `dying` are the MOVING ones (the wisp, and the tail chasing it); `ends`
    // is the geometry's own two ends. The strip is ALSO narrowed at those ends in the mesh (WispRoad.BuildRibbon),
    // so the road finishes as a taper rather than as a bar drawn straight across it.
    float lead = smoothstep(head, head - soft, along);
    float dying = smoothstep(tail, tail + soft, along);
    float ends = smoothstep(0.0, cap, along) * smoothstep(1.0, 1.0 - cap, along);
    float live = lead * dying * ends * fade;

    float fresh = smoothstep(0.11, 0.0, head - along) * lead;   // the ground still igniting where the wisp just passed

    float amt = (body * 0.42 + run * 0.55 + verge * 0.75 + fresh * 0.85) * live;
    vec3 col = tint * (body * 0.42 + run * 0.55) + edge_tint * (verge * 0.75 + fresh * 0.85);
    // unshaded => ALBEDO is the output colour; EMISSION is ignored (see fae_wing for the bug this caused once)
    ALBEDO = col * gain * live;
    ALPHA = 1.0;
    if (amt <= 0.004) discard;
}
