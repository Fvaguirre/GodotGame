shader_type spatial;
render_mode cull_disabled, unshaded, depth_draw_never, shadows_disabled;

// fire_ring.gdshader — one sheet of the Ring of Fire's wall, built the way the asset pack builds its fire.
//
// WHAT THE FIRST VERSION GOT WRONG (it shipped and looked like a low-poly cream tent):
//   • blend_add, four sheets deep, plus a fresnel term that ADDED white. On a cylinder seen from inside,
//     1 - |dot(N, view)| is near 1 across almost the whole surface, so every pixel got the white lift and the stack
//     saturated the frame. Additive layers multiply brightness; they do not average it.
//   • Procedural fbm for the colour. The pack does NOT do this. Its fire shaders sample a noise texture and use the
//     result to look up a 1D GRADIENT — the black → deep red → ember → white ramp is authored as stops, not computed,
//     which is exactly why theirs reads as fire and a smoothstep chain does not.
//   • Cylinder facets showed through because nothing broke them up at high frequency.
//
// So: MIX blending (blacks can actually be black, and the screen cannot white out), two panning samples of the pack's
// own T_FirePanningCyl45 — a fire texture authored for cylinder panning, which is why it tiles around UV.x without a
// visible seam — and a gradient LUT for the colour.

uniform sampler2D fire_tex : repeat_enable, filter_linear_mipmap;   // panning fire mask
uniform sampler2D ramp : repeat_disable, filter_linear;             // soot → ember → white, authored as stops
uniform sampler2D distort_tex : repeat_enable, filter_linear;       // drags the fire UVs around — the pack's Enable_Distortion
uniform sampler2D erode_tex : repeat_enable, filter_linear;         // dissolve mask — the pack's s_Disolver_Treshold
uniform vec3 tint : source_color = vec3(1.0, 0.62, 0.24);           // the element colour, multiplied over the ramp
// Optional SECOND colour graded in by height. Fire leaves tint_mix at 0 and never notices; the Haunt's funnel uses it
// to run underlit green at the throat and cursed purple up top from a single sheet.
uniform vec3 tint2 : source_color = vec3(1.0, 1.0, 1.0);
uniform float tint_mix = 0.0;
// The pack drives its rim through a fresnel GRADIENT lookup, not a white add. Pushing the ramp position at grazing
// angles makes the silhouette run hotter in the fire's own palette; adding white made the whole cylinder go cream,
// because on a tube seen from inside the fresnel term is near 1 nearly everywhere.
uniform float fres_power = 2.2;
uniform float fres_push = 0.34;
uniform float distort = 0.055;   // how far the UVs are dragged
uniform float erode = 0.35;      // how hard the dissolve eats the edges
uniform vec2 scale_a = vec2(2.0, 1.0);
uniform vec2 speed_a = vec2(0.06, 0.45);
uniform vec2 scale_b = vec2(3.3, 1.7);
uniform vec2 speed_b = vec2(-0.10, 0.72);
uniform float cut = 0.30;      // where the sheet stops existing — raises with height for licking tongues
uniform float cut_top = 0.80;
uniform float top_fade = 0.55; // where the wall stops entirely
// Where the upper fade BEGINS, as a fraction of top_fade. At 0.45 the sheet holds full strength most of the way up
// and then drops over the last stretch — right for fire tongues. Lower values start the fade far earlier and give a
// long gradient instead, which is what wind needs: a sheet that is still solid when the geometry ends draws a hard
// horizontal line across the sky at the mesh's top rim.
uniform float fade_from = 0.45;
uniform float dense = 1.0;     // per-sheet opacity
uniform float gain = 1.0;
uniform float fade = 1.0;      // whole-wall fade as the ring expires
uniform float disp = 0.30;     // radial vertex displacement, so the silhouette is not a perfect tube
uniform float tear = 0.55;     // how ragged the crown is
uniform float half_h = 3.0;
uniform float seed = 0.0;

float h(vec2 p) { return fract(sin(dot(p, vec2(41.3, 289.1))) * 43758.5453); }
float vn(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(h(i), h(i + vec2(1, 0)), f.x), mix(h(i + vec2(0, 1)), h(i + vec2(1, 1)), f.x), f.y);
}

varying vec2 uvw;
varying float vtear;
varying vec3 vn3;
varying vec3 vv;

void vertex() {
    uvw = UV;
    float t = TIME;
    // wobble in and out, weighted by height so the foot stays welded to the real damage radius
    float nr = vn(vec2(UV.x * 6.0 + seed, t * 0.5 + seed));
    VERTEX += NORMAL * (nr - 0.5) * 2.0 * disp * UV.y;
    // tear the crown so the rim is never a clean circle
    float nt = vn(vec2(UV.x * 3.4 + seed * 1.7, t * 0.3 + 11.0));
    vtear = nt;
    VERTEX.y += (nt - 0.5) * tear * UV.y * half_h;
    vn3 = NORMAL;
    vv = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    float t = TIME;
    // DISTORTION FIRST. A slow second noise drags the fire's own UVs around before it is ever sampled, which is what
    // stops panning fire reading as a texture on a conveyor belt — the flame shape itself churns instead of sliding.
    vec2 dv = texture(distort_tex, uvw * vec2(1.7, 0.9) + vec2(t * 0.03, -t * 0.11)).rg - 0.5;
    vec2 duv = dv * distort * (0.35 + uvw.y);   // stronger up top, where fire is loosest

    // two panning samples at different scales and OPPOSING horizontal drift — one sheet of scrolling fire reads as a
    // conveyor belt; two crossing each other read as turbulence.
    float a = texture(fire_tex, uvw * scale_a + duv + vec2(t * speed_a.x, -t * speed_a.y)).r;
    float b = texture(fire_tex, uvw * scale_b + duv * 1.6 + vec2(t * speed_b.x, -t * speed_b.y)).r;
    float d = a * b * 2.2;

    // DISSOLVE. A third, slower mask eats holes in the sheet so the fire is full of gaps that open and close, rather
    // than one continuous curtain with a soft edge.
    // …but it must SPARE THE FOOT. Eroding evenly is what left the wall as scattered floating ribbons with no body:
    // real fire is a solid bright root that only breaks into tongues as it rises, so the mask's authority ramps in
    // with height instead of applying flat.
    float er = texture(erode_tex, uvw * vec2(2.4, 1.2) + vec2(-t * 0.05, -t * 0.28)).r;
    d *= mix(1.0, smoothstep(0.18, 0.62, er), erode * (0.15 + 0.85 * uvw.y));

    // vertical shape: solid at the foot, tattered and gone up top. The torn crown pulls this with it, so a lifted
    // spike still burns while a dropped notch has already gone out.
    // CLAMPED at 0.93. The tear can push `top` past 1.0, and when it does the fade never completes inside the mesh —
    // the sheet is still at full strength when the geometry runs out, which is exactly what cuts a straight edge.
    float top = min(top_fade + 0.30 * vtear, 0.93);
    float prof = smoothstep(0.0, 0.06, uvw.y) * (1.0 - smoothstep(top * fade_from, top, uvw.y));
    float m = clamp(d * prof, 0.0, 1.0);

    // the cutoff climbs with height, so a sheet at the base narrows into separate tongues near the crown
    float c = mix(cut, cut_top, uvw.y);
    float al = smoothstep(c, c + 0.18, d) * prof;

    // COLOUR FROM THE RAMP, not from arithmetic. Low values are soot, the middle is ember, the peaks go white-hot.
    // The fresnel PUSHES THE RAMP POSITION instead of adding light, so grazing angles run hotter within the fire's
    // own palette and the silhouette stays ember rather than washing to white.
    float fres = pow(1.0 - abs(dot(normalize(vn3), normalize(vv - CAMERA_POSITION_WORLD))), fres_power);
    float rampPos = clamp(m * 1.35 + fres * fres_push * m, 0.0, 1.0);
    vec3 tcol = mix(tint, tint2, clamp(uvw.y * tint_mix, 0.0, 1.0));
    vec3 col = texture(ramp, vec2(rampPos, 0.5)).rgb * tcol;

    ALBEDO = col * gain;
    ALPHA = clamp(al * fade * dense, 0.0, 1.0);
}
