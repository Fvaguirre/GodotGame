using Godot;
using System.Collections.Generic;

// ============================================================================
// Vis — Phase 0 foundation for the painterly visual overhaul.
// See VISUAL_DIRECTION.md (render identity: full painterly, outlines dropped).
//
// Central factory for the painterly master material (shaders/painterly.gdshader)
// plus a global quality tier. This SUPERSEDES the flat Game.Toon()/ToonEmissive()
// path as surfaces migrate onto it in Phase 1+. Purely additive — nothing here
// touches gameplay, logic, or networking.
//
// Materials are cached by quantized params so scattered repeats share one
// material (fixing the old per-instance StandardMaterial3D allocation); per-tree
// / per-prop / per-enemy variety comes from Vary() writing an INSTANCE uniform,
// so the cache stays small while every instance still looks a little different.
// ============================================================================
public static class Vis
{
	public enum Quality { Low, Medium, High }
	public static Quality Q = Quality.High;
	public static int QInt => (int)Q;

	// ================= SHARED PRIMITIVE MESHES =================
	// Same reasoning as the material cache above, applied to geometry. A primitive mesh is a RESOURCE: allocating one
	// builds vertex buffers and registers a RID, and the effect code was doing that per blast, per bolt, per spark —
	// a Living Bomb cascade allocated 15 fresh SphereMeshes per detonation, which measured at 143ms/frame with the GPU
	// idling at 8ms. Identical primitives can simply be shared; the transform lives on the MeshInstance3D, not the mesh.
	//
	// ⚠ These are SHARED, so the returned mesh MUST NOT be mutated — writing .Radius on one would resize it everywhere
	// it is in use. That is why the return type is the base `Mesh`: the compiler will not let you set a primitive's
	// properties without a deliberate cast. Size a shared mesh via the instance's Scale, or allocate your own.
	private static readonly Dictionary<long, Mesh> _meshes = new();
	private static long MK(int kind, params float[] p)
	{
		long h = kind;
		foreach (var v in p) h = h * 92821L + Mathf.RoundToInt(v * 1000f);
		return h;
	}
	// BOUNDED. Most call sites size a primitive from a variable — a spell radius, a stat multiplier, a GD.Randf() jitter
	// — so the key space is continuous, not a handful of constants. Caching those unconditionally would grow a mesh
	// resource per distinct size forever, which is a slow leak that eventually costs more than it saves. Past the cap we
	// simply stop caching and hand back a fresh mesh: exact geometry either way, memory bounded, and the sizes that
	// actually repeat (which are the ones worth caching) claim their slots early because they show up first and often.
	private const int MeshCacheCap = 512;
	private static Mesh Get(long k, System.Func<Mesh> make)
	{
		if (_meshes.TryGetValue(k, out var m)) return m;
		m = make();
		if (_meshes.Count < MeshCacheCap) _meshes[k] = m;
		return m;
	}

	// The optional params mirror GODOT'S OWN DEFAULTS (sphere 64x32, cylinder 64, torus 64x32), so replacing a
	// `new SphereMesh { Radius = r, Height = h }` with `Vis.Sphere(r, h)` produces byte-identical geometry. Tessellation
	// is a look decision and does not get changed by a caching pass — pass it explicitly if you actually want it lower.
	public static Mesh Sphere(float radius, float height = -1f, int radial = 64, int rings = 32)
	{
		float h = height > 0f ? height : radius * 2f;
		return Get(MK(1, radius, h, radial, rings), () => new SphereMesh { Radius = radius, Height = h, RadialSegments = radial, Rings = rings });
	}

	public static Mesh Torus(float inner, float outer, int rings = 64, int ringSegments = 32)
		=> Get(MK(2, inner, outer, rings, ringSegments), () => new TorusMesh { InnerRadius = inner, OuterRadius = outer, Rings = rings, RingSegments = ringSegments });

	public static Mesh Box(Vector3 size)
		=> Get(MK(3, size.X, size.Y, size.Z), () => new BoxMesh { Size = size });

	public static Mesh Cylinder(float top, float bottom, float height, int radial = 64)
		=> Get(MK(4, top, bottom, height, radial), () => new CylinderMesh { TopRadius = top, BottomRadius = bottom, Height = height, RadialSegments = radial });

	public static Mesh Quad(Vector2 size)
		=> Get(MK(5, size.X, size.Y), () => new QuadMesh { Size = size });

	// ===== THE PACK-SWIRL RECIPE =====
	// The tornado pack's master material is a plain UV-space effect — noise panned across UV, colour looked up from a
	// 1D ramp BY that noise, alpha = noise*substract + add, then an alpha scissor. Nothing about it is cone-shaped, so
	// it maps onto any mesh with sane UVs: Cortège's orb wears it on spheres, and Spellblade's sword wears it on a box
	// and a cone. Full procedure and traps: docs/ai/architecture/vfx-pack-remap.md.
	public const string PackSwirlShader = "res://assets/vfx/shaders/tornado/s_master_fire2_treshold_ds.tres";
	public const string PackSwirlNoise = "res://assets/vfx/textures/noise/T_VFX_WindNoise1.png";

	// FLAT, deliberately. Both mask uniforms are sampled by UV and the pack's own maps fade to black at the edges to
	// shape a funnel — on other geometry that drives alpha to zero and the scissor discards the whole mesh, which
	// renders perfectly invisible with no shader error and a passing scenario. Constants remove UV from the question.
	private static readonly System.Collections.Generic.Dictionary<int, ImageTexture> _flats = new();
	public static ImageTexture FlatTex(float v)
	{
		int key = Mathf.RoundToInt(v * 1000f);
		if (_flats.TryGetValue(key, out var cached)) return cached;
		var img = Image.CreateEmpty(2, 2, false, Image.Format.Rgb8);
		img.Fill(new Color(v, v, v));
		var t = ImageTexture.CreateFromImage(img);
		_flats[key] = t;
		return t;
	}

	// A DENSITY ramp — indexed by the noise value, not laid across the mesh. The shoulder between stops is what gives
	// a hot filament inside a darker body; a two-colour mix has no shoulder and always reads flat.
	public static GradientTexture1D SwirlRamp(params (float at, Color col)[] stops)
	{
		var g = new Gradient();
		g.SetOffset(0, stops[0].at); g.SetColor(0, stops[0].col);
		if (stops.Length > 1) { g.SetOffset(1, stops[1].at); g.SetColor(1, stops[1].col); }
		else g.RemovePoint(1);
		for (int i = 2; i < stops.Length; i++) g.AddPoint(stops[i].at, stops[i].col);
		return new GradientTexture1D { Gradient = g, Width = 128 };
	}

	// `solid` is the alpha floor the surface keeps regardless of noise. Near 1 = an opaque skin that churns (a weapon);
	// low = a wispy mass the scissor eats into (a cloud). `thresh` is the scissor; raise it to fray, drop it to fill.
	public static ShaderMaterial PackSwirl(GradientTexture1D ramp, float intensity, Vector2 speed, Vector2 scale,
										   float solid, float thresh, int prio = 0)
	{
		var m = new ShaderMaterial { Shader = GD.Load<Shader>(PackSwirlShader) };
		if (m.Shader == null) GD.PushError("[Vis.PackSwirl] pack shader failed to load — the surface will be invisible");
		m.SetShaderParameter("Base_noise2", GD.Load<Texture2D>(PackSwirlNoise));
		m.SetShaderParameter("Gradient_Color_1D2", ramp);
		m.SetShaderParameter("Color_Intensity2", intensity);
		m.SetShaderParameter("Speed_XY2", speed);
		m.SetShaderParameter("Scale_XY2", scale);
		m.SetShaderParameter("Texture_substract", FlatTex(1.0f));
		m.SetShaderParameter("Texture_add", FlatTex(solid));
		m.SetShaderParameter("AlphaTreshold", thresh);
		m.RenderPriority = prio;
		return m;
	}

	private static Shader _painterly;
	private static Shader PainterlyShader => _painterly ??= GD.Load<Shader>("res://shaders/painterly.gdshader");

	// ---- GLOW STYLE: the A/B switch for every emissive in the game -------------------------------------------
	// Game.ToonEmissive / Game.Emissive dress ~195 call sites across 45 files. `Legacy` is the look that shipped;
	// `Rich` counter-saturates the emission colour so a light tint stays its own colour when pushed bright instead
	// of tonemapping to white. The whole difference lives in Game.GlowEmission — see the comment there.
	//
	// The shipped path is KEPT LIVE, not commented out: 195 sites cannot be maintained as two parallel copies, and
	// the dead one would silently rot the first time anything else changed. Flip with the `glow` dev command.
	//
	// This deliberately stays a COLOUR tweak rather than a material swap. The first attempt returned a ShaderMaterial
	// and broke ~40 call sites outright, because they post-mutate the result (.Transparency, .AlbedoColor, .CullMode,
	// .ShadingMode) and so depend on getting a StandardMaterial3D back. That is a real contract, not an accident.
	//
	// CAVEAT: materials are built once, at spawn. Flipping mid-run only affects things created AFTER the flip —
	// transient VFX update within a second, but enemies, props and the witch keep the material they were born with.
	// Flip, then restart the run to judge it properly.
	public enum GlowStyle { Legacy, Rich }
	public static GlowStyle Glow = GlowStyle.Rich;

	private static readonly Dictionary<long, ShaderMaterial> _cache = new();
	private static readonly List<ShaderMaterial> _all = new();   // for live quality re-push

	// A painterly opaque surface. `emission*`/`fresnel*` default off so the common
	// case is a rich matte surface with world-space macro + roughness variation.
	public static ShaderMaterial Painterly(
		Color albedo, float rough = 0.9f, float roughVar = 0.15f,
		float macroValue = 0.12f, float macroHue = 0.04f, float macroScale = 0.06f,
		Color? emission = null, float emissionEnergy = 0f, float emissionThreshold = 0.5f,
		float fresnel = 0f, Color? fresnelCol = null,
		float detailScale = 3.0f, float detailValue = 0.09f, Vector3? detailAniso = null)
	{
		Color em = emission ?? new Color(0, 0, 0);
		Vector3 aniso = detailAniso ?? Vector3.One;
		long key = Key(albedo, rough, roughVar, macroValue, macroHue, macroScale,
			em, emissionEnergy, emissionThreshold, fresnel) * 31 + Q6(detailScale) * 7 + Q6(detailValue) * 3 + Q6(aniso.Y);
		if (_cache.TryGetValue(key, out var cached)) return cached;

		var m = new ShaderMaterial { Shader = PainterlyShader };
		m.SetShaderParameter("base_albedo", albedo);
		m.SetShaderParameter("rough", rough);
		m.SetShaderParameter("rough_var", roughVar);
		m.SetShaderParameter("macro_value", macroValue);
		m.SetShaderParameter("macro_hue", macroHue);
		m.SetShaderParameter("macro_scale", macroScale);
		m.SetShaderParameter("detail_scale", detailScale);
		m.SetShaderParameter("detail_value", detailValue);
		m.SetShaderParameter("detail_aniso", aniso);
		m.SetShaderParameter("quality", QInt);
		if (emissionEnergy > 0f)
		{
			m.SetShaderParameter("emission_color", em);
			m.SetShaderParameter("emission_energy", emissionEnergy);
			m.SetShaderParameter("emission_threshold", emissionThreshold);
		}
		if (fresnel > 0f)
		{
			m.SetShaderParameter("fresnel_amt", fresnel);
			m.SetShaderParameter("fresnel_color", fresnelCol ?? new Color(0.6f, 0.7f, 1f));
		}
		_cache[key] = m;
		_all.Add(m);
		return m;
	}

	// ---- typed material presets (Phase 2 differentiation) --------------------------------------------------
	// Distinct painterly treatments so wood reads as wood, stone as stone, etc. — instead of one generic surface.
	// WOOD: warm, matte, LONG VERTICAL grain streaks (detail stretched on Y) + planky value drift.
	public static ShaderMaterial Wood(Color c) =>
		Painterly(c, rough: 0.9f, roughVar: 0.12f, macroValue: 0.14f, macroHue: 0.03f, macroScale: 0.5f,
			detailScale: 5.0f, detailValue: 0.12f, detailAniso: new Vector3(1.0f, 0.18f, 1.0f));
	// STONE: cool-neutral, very matte, fine isotropic grain, gentle mottle.
	public static ShaderMaterial Stone(Color c) =>
		Painterly(c, rough: 0.95f, roughVar: 0.08f, macroValue: 0.11f, macroHue: 0.02f, macroScale: 0.12f,
			detailScale: 3.2f, detailValue: 0.08f);
	// THATCH / straw roof: warm, very rough, fibrous streaks raked along the slope (Y-stretched), stronger mottle.
	public static ShaderMaterial Thatch(Color c) =>
		Painterly(c, rough: 1.0f, roughVar: 0.06f, macroValue: 0.16f, macroHue: 0.04f, macroScale: 0.35f,
			detailScale: 7.0f, detailValue: 0.15f, detailAniso: new Vector3(1.0f, 0.3f, 1.0f));

	// Per-instance hue/value/emission jitter for scattered repeats (foliage, props,
	// enemies). Call AFTER assigning a Painterly material. `hue`/`value` are small
	// (~0.02–0.06); emissionMul adds a fraction of extra glow to that instance.
	public static void Vary(GeometryInstance3D gi, float hue, float value, float emissionMul = 0f)
	{
		gi.SetInstanceShaderParameter("inst_var", new Vector4(value + hue, value, value - hue, emissionMul));
	}

	// Deterministic small jitter from an integer seed (so a given instance is stable).
	public static void VarySeeded(GeometryInstance3D gi, int seed, float hueAmt = 0.03f, float valAmt = 0.06f)
	{
		float h = (Frac(seed * 0.1031f) - 0.5f) * 2f * hueAmt;
		float v = (Frac(seed * 0.0973f + 0.37f) - 0.5f) * 2f * valAmt;
		Vary(gi, h, v);
	}

	// Same jitter, packed as a signed-offset Color for MultiMesh.SetInstanceCustomData (INSTANCE_CUSTOM in the shader).
	// Values are small and signed; a MultiMesh WITHOUT custom data reads 0 → neutral, so this is safe to always set.
	public static Color VaryColorSeeded(int seed, float hueAmt = 0.03f, float valAmt = 0.06f)
	{
		float h = (Frac(seed * 0.1031f) - 0.5f) * 2f * hueAmt;
		float v = (Frac(seed * 0.0973f + 0.37f) - 0.5f) * 2f * valAmt;
		return new Color(v + h, v, v - h, 0f);
	}

	// Live global quality change — re-push the `quality` uniform to every cached mat.
	public static void SetQuality(Quality q)
	{
		Q = q;
		foreach (var m in _all) m.SetShaderParameter("quality", QInt);
	}

	private static float Frac(float x) => x - Mathf.Floor(x);

	private static long Key(Color a, float rough, float roughVar, float mv, float mh, float ms,
		Color em, float ee, float et, float fr)
	{
		unchecked
		{
			long h = 17;
			h = h * 31 + Q6(a.R); h = h * 31 + Q6(a.G); h = h * 31 + Q6(a.B);
			h = h * 31 + Q6(rough); h = h * 31 + Q6(roughVar);
			h = h * 31 + Q6(mv); h = h * 31 + Q6(mh); h = h * 31 + Q6(ms);
			h = h * 31 + Q6(em.R); h = h * 31 + Q6(em.G); h = h * 31 + Q6(em.B);
			h = h * 31 + Q6(ee); h = h * 31 + Q6(et); h = h * 31 + Q6(fr);
			return h;
		}
	}
	private static long Q6(float v) => (long)Mathf.RoundToInt(v * 64f);
}
