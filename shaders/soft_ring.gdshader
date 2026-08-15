shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled;

// soft_ring.gdshader — a glowing band on the ground, drawn as a MASK on a flat terrain-conforming disc.
//
// WHY NOT A TORUS: both the Ring of Fire's base and the Haunt's rim were TorusMesh, which is a 3D donut TUBE. It has
// real thickness and a hard lit silhouette, so however you colour it it reads as a plastic pool ring lying on the
// grass. A band has no business being geometry at all — it is a gradient. This paints one onto Game.ConformDisc,
// which already follows the terrain, so the ring drapes over bumps instead of hovering or sinking into them.
//
// The radius WOBBLES with angle from the same noise that lights it, because a mathematically perfect circle is the
// other half of why the torus looked fake — nothing in this world is drawn with a compass.

uniform vec3 tint : source_color = vec3(1.0, 0.45, 0.12);
uniform sampler2D noise_tex : repeat_enable, filter_linear;
uniform float inner = 0.80;    // band edges, as a fraction of the disc radius
uniform float outer = 1.00;
uniform float soft = 0.16;     // falloff width — this is what stops it having an edge
uniform float wobble = 0.055;  // how much the band's radius breathes around the circle
uniform float spin = 0.05;
uniform float gain = 1.0;
uniform float fade = 1.0;

varying vec2 uvw;

void vertex() { uvw = UV; }

void fragment() {
    vec2 p = uvw * 2.0 - 1.0;          // ConformDisc maps UV across the bounding square, so this is -1..1 with r=1 at the rim
    float r = length(p);
    float ang = atan(p.y, p.x) / 6.2831853 + 0.5;
    float n = texture(noise_tex, vec2(ang * 3.0 + TIME * spin, r * 1.6 - TIME * spin * 0.6)).r;

    float w = (n - 0.5) * wobble;
    float lo = inner + w, hi = outer + w;
    float band = smoothstep(lo - soft, lo + soft * 0.35, r) * (1.0 - smoothstep(hi - soft * 0.35, hi + soft, r));
    band *= 0.45 + 0.9 * n;            // the band itself burns unevenly around its length

    ALBEDO = tint * (0.55 + 0.9 * n) * gain;
    ALPHA = clamp(band * fade, 0.0, 1.0);
}
