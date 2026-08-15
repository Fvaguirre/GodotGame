shader_type spatial;
// FAE COLUMN — the shaft of faelight a FaeSkip nova throws up out of its field. The whole point of this shader is
// the TOP: the column runs far higher than the camera will ever frame and its alpha decays with height, so it dissolves
// into the skybox instead of ending on a hard rim. A plain CylinderMesh cut off at a fixed height reads as a pink pipe
// standing in the world, which is exactly what it looked like before.
//
// Same family as doom_pall.gdshader — fixed-octave value-noise fbm, fresnel-softened silhouette, no screen texture —
// but streaming UPWARD and additive rather than a heavy absorbing mass. Second fbm octave gated on `quality`.
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, blend_add;

uniform vec3  tint : source_color = vec3(1.0, 0.74, 0.90);
uniform float half_h = 30.0;   // half the mesh's height in local space — drives the vertical fade
uniform float fade = 1.0;      // driven to 0 as the nova dies
uniform float rise = 1.7;      // how fast the energy streams up the shaft
uniform float quality = 1.0;

varying vec3 lpos;
varying vec3 wnorm;
varying float vh;              // 0 at the base, 1 at the very top

float h3(vec3 p){ p = fract(p * 0.3183 + 0.1); p *= 17.0; return fract(p.x * p.y * p.z * (p.x + p.y + p.z)); }
float n3(vec3 p){ vec3 i = floor(p); vec3 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(mix(h3(i), h3(i+vec3(1,0,0)), f.x), mix(h3(i+vec3(0,1,0)), h3(i+vec3(1,1,0)), f.x), f.y),
	           mix(mix(h3(i+vec3(0,0,1)), h3(i+vec3(1,0,1)), f.x), mix(h3(i+vec3(0,1,1)), h3(i+vec3(1,1,1)), f.x), f.y), f.z); }
float fbm(vec3 p){ float a = 0.0; float m = 0.5; for (int i = 0; i < 3; i++){ a += m * n3(p); p *= 2.1; m *= 0.5; } return a; }

void vertex(){
	lpos = VERTEX;
	wnorm = NORMAL;
	vh = clamp((VERTEX.y + half_h) / max(0.001, 2.0 * half_h), 0.0, 1.0);
}

void fragment(){
	// energy streaming up the shaft; the vertical scale is stretched so it reads as long filaments, not blobs
	vec3 p = vec3(lpos.x * 0.20, lpos.y * 0.045 - TIME * rise, lpos.z * 0.20);
	float f = fbm(p);
	float f2 = fbm(p * 2.3 + vec3(0.0, -TIME * 0.7, 0.0)) * quality;
	float flow = 0.42 + 0.72 * (f * 0.66 + f2 * 0.34);

	// THE POINT: a long tail-off with height, so the top never resolves into an edge — it just becomes sky
	float sky = pow(1.0 - vh, 2.4);
	float base = smoothstep(0.0, 0.05, vh);                 // and soften where it meets the ground
	float fres = pow(1.0 - abs(dot(normalize(wnorm), normalize(VIEW))), 1.1);

	vec3 col = mix(tint, vec3(1.0), 0.26 * flow);
	float a = flow * sky * base * (0.30 + 0.70 * fres) * fade;

	ALBEDO = col * a;
	EMISSION = col * a * 1.6;
	ALPHA = clamp(a, 0.0, 0.55);
}
