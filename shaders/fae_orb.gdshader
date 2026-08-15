shader_type spatial;
// FAE ORB — the FaeSkip faelight itself. Replaces a StandardMaterial3D built from Game.ToonEmissive, which was the
// last non-shader piece of this ability and the direct cause of a bug that took three passes to pin down: emission on a
// StandardMaterial3D is scaled by EmissionEnergyMultiplier, so a LIGHT colour pushed bright enough to read as a glowing
// orb clipped every channel and tonemapped to flat white. That welded the colour to the energy — you could have the
// pink or the brightness, not both. A shader writes colour directly and has no such ceiling, so `tint` can be the true
// element pink at any `gain`.
//
// Depth comes from ADDITIVE + cull_disabled: both faces of the sphere accumulate, so the limb (where a view ray passes
// through more of the volume) brightens on its own. That is why this needs one mesh where the old version needed two
// nested spheres to fake the same falloff.
//
// Perf per shaders/CLAUDE.md: no screen texture, fixed 3-octave fbm, second octave + sparkle gated on `quality`.
// The MATERIAL sets render_priority so it sorts over the transparent pond water.
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, blend_add;

uniform vec3  tint : source_color = vec3(1.00, 0.74, 0.90);   // the element's own light pink — safe here
uniform vec3  core_tint : source_color = vec3(1.00, 0.93, 0.98);
uniform float churn = 0.55;     // how fast the fae surface boils
uniform float gain = 1.0;       // overall brightness; push freely, it does not clip the hue
uniform float sparkle = 1.0;
uniform float quality = 1.0;

varying vec3 lpos;
varying vec3 wnorm;

float h3(vec3 p){ p = fract(p * 0.3183 + 0.1); p *= 17.0; return fract(p.x * p.y * p.z * (p.x + p.y + p.z)); }
float n3(vec3 p){ vec3 i = floor(p); vec3 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(mix(h3(i), h3(i+vec3(1,0,0)), f.x), mix(h3(i+vec3(0,1,0)), h3(i+vec3(1,1,0)), f.x), f.y),
	           mix(mix(h3(i+vec3(0,0,1)), h3(i+vec3(1,0,1)), f.x), mix(h3(i+vec3(0,1,1)), h3(i+vec3(1,1,1)), f.x), f.y), f.z); }
float fbm(vec3 p){ float a = 0.0; float m = 0.5; for (int i = 0; i < 3; i++){ a += m * n3(p); p *= 2.2; m *= 0.5; } return a; }

void vertex(){
	lpos = VERTEX;
	wnorm = NORMAL;
}

void fragment(){
	// sample on the SPHERE's surface direction, not raw local position, so the churn reads as a skin of energy
	// rolling over the ball rather than a 3D cloud the ball happens to be cutting through
	vec3 p = normalize(lpos) * 1.7;
	float f  = fbm(p + vec3(0.0, TIME * churn * 0.5, TIME * churn * 0.31));
	float f2 = fbm(p * 2.4 - vec3(TIME * churn * 0.42, 0.0, 0.0)) * quality;
	float swirl = f * 0.66 + f2 * 0.34;

	// shapes the limb brightening that cull_disabled already gives for free
	float fres = pow(1.0 - abs(dot(normalize(wnorm), normalize(VIEW))), 1.6);

	// sparse twinkling points — "it sparkles", without a particle system riding along
	float g = h3(floor(p * 7.0));
	float sp = smoothstep(0.90, 1.0, g) * (0.5 + 0.5 * sin(TIME * 9.0 + g * 30.0)) * sparkle * quality;

	// Only the hottest churn and the limb approach white. The BODY stays the element pink at all times, which is the
	// whole reason this shader exists.
	vec3 col = mix(tint, core_tint, smoothstep(0.58, 1.0, swirl) * 0.45);
	col = mix(col, core_tint, fres * 0.30);

	float a = clamp((0.26 + 0.52 * swirl) * 0.6 + fres * 0.45 + sp * 0.8, 0.0, 1.0);

	ALBEDO = col * gain;
	ALPHA = a;
}
