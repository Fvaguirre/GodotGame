using Godot;

// DoomOrb.cs — CORTÈGE (was Curtain Call), reworked. A dense mass of hex energy that drifts forward, passes through everything,
// and seeds Doom into whatever it drifts past. Modelled on Moira's damage orb: a hard bright core inside a swirling
// translucent shell, slow enough to watch and to walk beside.
//
// THE ORB IS A BUDGET, NOT A HIT. It carries a fixed pool of Doom (`Budget`) and spends it over its flight at a rate
// set by how CLOSE each foe is — 5/sec at point blank down to 1.5/sec at the outer edge. So the same cast is worth
// very different amounts depending on how well it is aimed, and it can run dry early in a dense pack. That is the
// whole design: this is her heaviest Doom application and it has to be steered, not just fired.
//
// AND IT STALLS ON CONTACT. Piercing a foe drops it straight to half speed, and it stays there while anything is
// within `SlowReach`; only once the nearest foe is beyond that does it wind back up to full. Without this a single
// target got about a second of contact and the cast was worthless outside a crowd — the stall is what makes a
// one-target shot land a real bank, and what makes a pack turn the orb into a slow grinder.
public partial class DoomOrb : Node3D
{
    // Live orbs, so a scenario can find one without walking the scene tree (same idiom as FrozenShot.All).
    internal static readonly System.Collections.Generic.List<DoomOrb> All = new();

    public Player Src;
    // VISUAL-ONLY COPY on every peer that did not cast it. Mechanics stay on the caster's machine (Enemy.Hurt
    // and AddDoom both route a client's application to the host); this exists so an ally does not watch foes
    // rot from a source they cannot see. A Remote copy applies NOTHING.
    public bool Remote = false;
    public Vector3 Dir = Vector3.Forward;
    public float Budget = 45f;        // total Doom it may seed (Base()-relative — see FinCortege)
    public float Life = 7f;           // seconds (scaled by SpellDur)
    public float AreaMul = 1f;        // SpellArea — scales every band and the orb's own body
    public bool LastRites = false;    // (EVO) detonate banks it touches instead of feeding them

    public float Spent = 0f;          // (HARNESS) how much of the budget actually went out
    public int Seeded = 0;            // (HARNESS) distinct foes it has fed

    private const float BaseSpeed = 7.5f;     // slow on purpose: you should be able to walk beside it
    private const float SlowFloor = 0.5f;     // never below half speed…
    private const float SlowPerFoe = 0.15f;   // …and each foe inside SlowReach takes it 15% of the way there
    private const float SlowReach = 5f;       // what counts as "crowding" it
    private const float SeedReach = 6f;       // …and how far the tendrils actually reach (one band further out)
    private const float Recover = 0.55f;      // speed regained per second once nothing is near
    private const float Tick = 0.25f;

    private const float BounceSlow = 0.5f;      // a ricochet costs it half its speed…
    private const float BounceSlowDur = 5f;     // …for this long, so a bounce is a real commitment of its lifetime
    private float _bounceSlowT = 0f, _bounceCd = 0f, _budget0 = 1f;
    private const float SpentFloor = 0.30f;   // how small a fully-drained orb gets before it fades
    public int Bounces = 0;                     // (HARNESS)

    private float _speedMul = 1f, _tickT = 0f, _spin = 0f;
    private Node3D _shell, _core, _inner;
    private ShaderMaterial _hazeMat, _bodyMat, _coreMat;
    private readonly System.Collections.Generic.HashSet<ulong> _fed = new();
    // LIVE tendrils, one per foe currently being seeded — not one-shot flashes. An earlier build reused
    // Game.CurseTether for these, which is a snap-and-fade built for a Doom bank changing hands and ends with a
    // VfxRing; at one every 0.22s that read as a constant fog of dust puffs around the orb rather than as a link.
    // A tendril has to PERSIST while the foe is being fed, because its whole job is to explain where the Doom is going.
    private readonly System.Collections.Generic.Dictionary<ulong, MeshInstance3D> _tendrils = new();
    private const int MaxTendrils = 5;
    private static Material _tendrilMat;

    // Doom per second by distance to the orb's centre. The bands are the design's own table; 4-5u was missing from it
    // and is filled here so the falloff has no hole in the middle.
    private static float RateAt(float d)
    {
        if (d <= 1f) return 5.0f;
        if (d <= 2f) return 4.0f;
        if (d <= 3f) return 3.0f;
        if (d <= 4f) return 2.5f;
        if (d <= 5f) return 2.0f;
        if (d <= 6f) return 1.5f;
        return 0f;
    }

    public override void _Ready()
    {
        All.Add(this);
        _budget0 = Mathf.Max(0.01f, Budget);   // remembered so the body can shrink in step with what it has given away
        // THE PACK'S OWN TORNADO SHADER, REMAPPED TO SPHERES.
        //
        // Two hand-written attempts at this (an emissive-primitive orb, then a bespoke doom_orb.gdshader) both failed
        // the same way, and the pack's source says why. `s_master_fire2_treshold_ds` is a VisualShader whose whole
        // fragment stage is:
        //
        //     n      = texture(Base_noise2, UV * Scale_XY2 + Speed_XY2 * TIME).r;
        //     ALBEDO = texture(Gradient_Color_1D2, vec2(n)).rgb * Color_Intensity2;
        //     ALPHA  = clamp(n * Texture_substract(UV).r + Texture_add(UV).r, 0, 1);
        //     ALPHA_SCISSOR_THRESHOLD = AlphaTreshold;
        //
        // — with `render_mode blend_mix, depth_draw_opaque, unshaded`. Nothing in it is cone-shaped: it is PURE UV
        // SPACE, so on a sphere (whose UVs are lat/long) "around the funnel" becomes "around the equator" and "up the
        // funnel" becomes pole-to-pole. The tornado's churn maps onto a ball unchanged.
        //
        // And the two things my versions got wrong are both structural to it:
        //   • ALPHA SCISSOR + DEPTH WRITE, not blending. That is what makes it an opaque mass punched full of holes —
        //     you see the inner layers THROUGH the gaps in the outer one — instead of a translucent haze. My additive
        //     build could never be "unsee-through", and additive cannot draw a dark fringe at all: the pack's outer
        //     sheet is a near-BLACK gradient, which is only possible under blend_mix.
        //   • AlphaTreshold IS the fade. The pack's own "End" animation just drives it to 1.0 to dissolve the effect
        //     away, which maps exactly onto the orb spending its pool — see _Process.
        float r = 1.35f * AreaMul;
        var lit = new Color(0.86f, 0.42f, 1.0f);
        var shader = GD.Load<Shader>("res://assets/vfx/shaders/tornado/s_master_fire2_treshold_ds.tres");
        var noise = GD.Load<Texture2D>("res://assets/vfx/textures/noise/T_VFX_WindNoise1.png");
        // A ShaderMaterial whose Shader is null renders NOTHING and logs NOTHING — no SHADER ERROR, and the scenario
        // still reports a pass. That is indistinguishable from "the effect is tuned wrong", so it gets said out loud.
        if (shader == null) GD.PushError("[DoomOrb] tornado shader failed to load — the orb will be invisible");
        if (noise == null) GD.PushError("[DoomOrb] wind noise failed to load — alpha will be zero");
        // `solid` is the Texture_add baseline — how much alpha the layer keeps regardless of the noise. It is what
        // makes the orb an opaque MASS rather than a scissor-thinned haze, and leaving it at black is exactly what
        // rendered the previous build invisible.
        ShaderMaterial Layer(GradientTexture1D grad, float intensity, Vector2 speed, Vector2 scale,
                             float solid, float thresh, int prio)
        {
            var m = new ShaderMaterial { Shader = shader };
            m.SetShaderParameter("Base_noise2", noise);
            m.SetShaderParameter("Gradient_Color_1D2", grad);
            m.SetShaderParameter("Color_Intensity2", intensity);
            m.SetShaderParameter("Speed_XY2", speed);
            m.SetShaderParameter("Scale_XY2", scale);
            m.SetShaderParameter("Texture_substract", Flat(1.0f));   // pass the noise through at full strength…
            m.SetShaderParameter("Texture_add", Flat(solid));        // …over a baseline that keeps the body solid
            m.SetShaderParameter("AlphaTreshold", thresh);
            m.RenderPriority = prio;   // over the pond, and ascending so the layers resolve outside-in
            return m;
        }

        // Sphere UVs pinch at the poles, so a single sphere shows two obvious swirl knots. Each layer is therefore
        // rolled onto a DIFFERENT axis — the pinches never coincide, and no one knot survives the other two layers.
        MeshInstance3D Ball(float rad, ShaderMaterial mat, Vector3 rot) => new MeshInstance3D {
            Mesh = Vis.Sphere(rad, rad * 2f), MaterialOverride = mat, Rotation = rot,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };

        _shell = new Node3D(); AddChild(_shell);
        _inner = new Node3D(); AddChild(_inner);
        _core  = new Node3D(); AddChild(_core);

        // OUTER SHELL — deliberately the THINNEST baseline of the three: alpha here has to fall near the threshold so
        // the scissor actually bites and the rim frays into holes. A high baseline made it a perfect circle that read
        // like a marble rather than a mass. The pack's external sheet is a flat BLACK gradient, which is what gives the tornado its smoky
        // dark edge. Straight black would be an opaque black ball here, so this is a near-black violet that lifts to a
        // dim violet at the noise peaks. Coarse and slow; it is mostly holes, and the holes are the silhouette.
        _hazeMat = Layer(Ramp((0.15f, new Color(0.05f, 0.01f, 0.11f)), (0.62f, new Color(0.28f, 0.07f, 0.48f))),
                         1.0f, new Vector2(-0.45f, 0.90f), new Vector2(1.7f, 1.3f), 0.28f, 0.34f, 3);
        _shell.AddChild(Ball(r * 1.16f, _hazeMat, Vector3.Zero));

        // MID BODY — the pack's cursed-violet inner gradient verbatim (dark violet at the low end through to hot pink
        // at the top). This is the layer you actually watch churn.
        _bodyMat = Layer(Ramp((0.14f, new Color(0.07f, 0.043f, 0.18f)), (0.40f, new Color(0.98f, 0.284f, 0.84f))),
                         1.0f, new Vector2(-0.55f, 1.30f), new Vector2(2.1f, 1.0f), 0.46f, 0.30f, 4);
        _inner.AddChild(Ball(r * 0.97f, _bodyMat, new Vector3(Mathf.Pi * 0.5f, 0f, 0f)));

        // CORE — the pack's second inner sheet: a CONSTANT violet-blue at Color_Intensity 2.0. Being over 1 it is HDR
        // and blooms on its own; because this is blend_mix nothing sums with it, which is what stops the middle
        // clipping to white the way the additive build did.
        _coreMat = Layer(Ramp((0.27f, new Color(0.36f, 0.20f, 1.0f))), 2.0f,
                         new Vector2(-1.00f, 1.50f), new Vector2(2.6f, 1.7f), 0.72f, 0.24f, 5);
        _core.AddChild(Ball(r * 0.60f, _coreMat, new Vector3(0f, 0f, Mathf.Pi * 0.5f)));

        if (Game.DynLightRoom)
        {
            Game.DynLightAdd(); _lit = true;
            // Tight and dim. A 9u/2.4-energy light on a slow orb that drifts within a couple of metres of the camera
            // repainted the whole scene violet — the orb should light its surroundings, not the frame.
            AddChild(new OmniLight3D { OmniRange = 5.5f * AreaMul, LightColor = lit, LightEnergy = 1.3f });
        }
        Game.I?.Sfx?.Cast(DamageType.Curse);
    }
    private bool _lit = false;
    public override void _ExitTree()
    {
        All.Remove(this);
        // Tendrils are parented to the WORLD (both ends move independently), so they do not die with the orb —
        // freeing them here is what stops a killed orb leaving lances hanging in the air.
        foreach (var kv in _tendrils) if (GodotObject.IsInstanceValid(kv.Value)) kv.Value.QueueFree();
        _tendrils.Clear();
        if (_lit) { Game.DynLightRemove(); _lit = false; }
    }
    public float SpeedMulNow => _speedMul;   // (HARNESS) the stall is the mechanic; it has to be observable

    public override void _Process(double delta)
    {
        var g = Game.I;
        if (g == null || !g.SimActive) return;
        float dt = (float)delta;
        Life -= dt;
        _spin += dt;
        if (_shell != null) _shell.Rotation = new Vector3(_spin * 0.9f, _spin * 1.7f, _spin * 0.5f);
        if (_inner != null) _inner.Rotation = new Vector3(-_spin * 1.9f, _spin * 2.6f, 0f);   // counter-tumble: the churn
        // IT VISIBLY EMPTIES. The body shrinks in proportion to how much of the pool it has given away, so how much
        // is left in the orb is readable across the field without a number — and a nearly-spent orb stops looking
        // like a threat, which is exactly what it is.
        float fill = Mathf.Clamp(Budget / _budget0, 0f, 1f);
        float bodyScale = Mathf.Lerp(SpentFloor, 1f, fill);
        if (_shell != null) _shell.Scale = Vector3.One * bodyScale;
        if (_inner != null) _inner.Scale = Vector3.One * bodyScale;
        if (_core != null) _core.Scale = Vector3.One * (bodyScale * (1f + 0.08f * Mathf.Sin(_spin * 9f)));
        // …and it DISSOLVES with it. AlphaTreshold is the pack's own fade-out — its "End" animation does nothing but
        // drive this to 1.0, at which point the scissor eats the whole sheet. Driving it from `fill` means a spent orb
        // goes ragged and full of holes rather than just small, so "almost empty" reads at a glance. The outer shell
        // is pushed hardest because it is the silhouette; the core holds on longest so there is something left to see.
        // These lerp back to the SAME base thresholds the layers were built with (0.30 / 0.28 / 0.24) — a full orb
        // must look exactly as authored, so `fill == 1` has to be the identity here.
        _hazeMat?.SetShaderParameter("AlphaTreshold", Mathf.Lerp(0.95f, 0.34f, fill));
        _bodyMat?.SetShaderParameter("AlphaTreshold", Mathf.Lerp(0.90f, 0.30f, fill));
        _coreMat?.SetShaderParameter("AlphaTreshold", Mathf.Lerp(0.85f, 0.24f, fill));
        // the core also cools as the pool drains, so the bloom fades with the threat
        _coreMat?.SetShaderParameter("Color_Intensity2", Mathf.Lerp(0.7f, 2.0f, fill));
        if (Life <= 0f || Budget <= 0.01f) { Fade(); return; }

        // ---- speed: crowding stalls it, empty ground lets it wind back up ----
        float nearest = float.MaxValue; int crowd = 0; bool touching = false;
        foreach (var e in g.Enemies.ToArray())
        {
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            float d = e.GlobalPosition.DistanceTo(GlobalPosition);
            if (d < nearest) nearest = d;
            if (d <= SlowReach * AreaMul + e.Radius) crowd++;
            if (d <= e.Radius + 0.6f * AreaMul) touching = true;   // actually piercing it
        }
        if (touching) _speedMul = SlowFloor;   // contact stalls it IMMEDIATELY — no ramp, that is the point
        else if (crowd > 0) _speedMul = Mathf.Min(_speedMul, Mathf.Max(SlowFloor, 1f - SlowPerFoe * crowd));
        else if (nearest > SeedReach * AreaMul) _speedMul = Mathf.Min(1f, _speedMul + Recover * dt);

        // (BOUNCE) a wall, tree or pillar turns it around instead of eating it. In open ground the orb is easy to
        // walk away from; ricocheting off cover is what makes it worth firing INTO a fight rather than across one.
        // Enemies are explicitly not collidable — it pierces those, which is the whole point of the seeding bands.
        if (_bounceCd > 0f) _bounceCd -= dt;
        if (_bounceSlowT > 0f) { _bounceSlowT -= dt; _speedMul = Mathf.Min(_speedMul, BounceSlow); }
        if (_bounceCd <= 0f && TryBounce()) { _bounceSlowT = BounceSlowDur; _speedMul = BounceSlow; _bounceCd = 0.25f; }

        GlobalPosition += Dir * BaseSpeed * _speedMul * dt;

        // ---- seeding ----
        _tickT -= dt;
        if (_tickT <= 0f) { _tickT = Tick; Seed(Tick); }

        UpdateTendrils(dt);
    }

    // One live tendril per foe inside the seeding reach: a thin lance of hex energy from the orb to that foe, kept
    // aimed and stretched every frame, pulsing so it reads as flowing rather than as a static stick. Bounded to
    // MaxTendrils so a dense pack cannot spawn a bush of them.
    private void UpdateTendrils(float dt)
    {
        var g = Game.I;
        _tendrilMat ??= BuildTendrilMat();
        var keep = new System.Collections.Generic.HashSet<ulong>();
        int n = 0;
        foreach (var e in g.Enemies.ToArray())
        {
            if (n >= MaxTendrils) break;
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            Vector3 to = e.GlobalPosition + Vector3.Up * e.Radius * 0.5f;
            float d = to.DistanceTo(GlobalPosition);
            if (d > SeedReach * AreaMul || d < 0.05f) continue;
            n++;
            ulong id = e.GetInstanceId();
            keep.Add(id);
            if (!_tendrils.TryGetValue(id, out var t) || !GodotObject.IsInstanceValid(t))
            {
                t = new MeshInstance3D { Mesh = Vis.Box(new Vector3(0.13f, 0.13f, 1f)), MaterialOverride = _tendrilMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                g.AddChild(t);
                _tendrils[id] = t;
            }
            // Stretch the unit-length box across the gap and aim it. Rebuilt from world positions each frame because
            // BOTH ends move — the orb drifts and the foe walks.
            var mid = (GlobalPosition + to) * 0.5f;
            t.GlobalPosition = mid;
            var dir = (to - GlobalPosition).Normalized();
            if (Mathf.Abs(dir.Dot(Vector3.Up)) < 0.98f) t.Basis = Basis.LookingAt(dir, Vector3.Up);
            float pulse = 0.8f + 0.35f * Mathf.Sin(_spin * 11f + id % 7);
            t.Scale = new Vector3(pulse, pulse, d);
        }
        // drop the ones that left reach
        if (_tendrils.Count > 0)
        {
            var gone = new System.Collections.Generic.List<ulong>();
            foreach (var kv in _tendrils) if (!keep.Contains(kv.Key)) gone.Add(kv.Key);
            foreach (var id in gone)
            {
                if (_tendrils.TryGetValue(id, out var t) && GodotObject.IsInstanceValid(t)) t.QueueFree();
                _tendrils.Remove(id);
            }
        }
    }

    // Reflect off world cover. Everything is tested in the XZ plane — the orb flies level, and all three collider
    // lists are 2D footprints anyway (Blockers and WallBlockers are circles, Decks are axis-aligned boxes).
    // Returns true on the frame it turned, so the caller can apply the ricochet slow.
    private bool TryBounce()
    {
        var g = Game.I;
        if (g == null) return false;
        float rad = 1.1f * AreaMul;                       // the orb's own footprint
        Vector2 p = new Vector2(GlobalPosition.X, GlobalPosition.Z);
        Vector2 n = Vector2.Zero;

        for (int i = 0; i < g.Blockers.Count && n == Vector2.Zero; i++)
        {
            var b = g.Blockers[i];
            var off = p - new Vector2(b.Pos.X, b.Pos.Z);
            float min = b.Radius + rad;
            if (off.LengthSquared() < min * min && off.LengthSquared() > 1e-5f) n = off.Normalized();
        }
        for (int i = 0; i < g.WallBlockers.Count && n == Vector2.Zero; i++)
        {
            var b = g.WallBlockers[i];
            var off = p - new Vector2(b.Pos.X, b.Pos.Z);
            float min = b.Radius + rad;
            if (off.LengthSquared() < min * min && off.LengthSquared() > 1e-5f) n = off.Normalized();
        }
        for (int i = 0; i < g.Decks.Count && n == Vector2.Zero; i++)
        {
            var d = g.Decks[i];
            if (d.TopY < 1.2f || GlobalPosition.Y > d.TopY - 0.4f) continue;   // it flies OVER low platforms
            float ex = d.Half.X + rad, ez = d.Half.Y + rad;
            float dx = p.X - d.Center.X, dz = p.Y - d.Center.Y;
            if (Mathf.Abs(dx) >= ex || Mathf.Abs(dz) >= ez) continue;
            // leave by the SHALLOWEST face, which is the one it actually came through
            n = (ex - Mathf.Abs(dx) < ez - Mathf.Abs(dz)) ? new Vector2(Mathf.Sign(dx), 0f) : new Vector2(0f, Mathf.Sign(dz));
        }
        if (n == Vector2.Zero) return false;

        var d2 = new Vector2(Dir.X, Dir.Z);
        if (d2.LengthSquared() < 1e-5f) return false;
        var r2 = d2 - 2f * d2.Dot(n) * n;                 // mirror the heading about the surface normal
        if (r2.LengthSquared() < 1e-5f) r2 = -d2;
        r2 = r2.Normalized();
        Dir = new Vector3(r2.X, 0f, r2.Y);
        GlobalPosition += new Vector3(n.X, 0f, n.Y) * 0.5f;   // nudge clear so it cannot re-trigger on the same surface
        Bounces++;
        g.VfxRing(GlobalPosition, DamageTypes.Col(DamageType.Curse), 1.8f * AreaMul, 0.25f);
        g.Sfx?.Impact(DamageType.Curse);
        return true;
    }

    // The pack indexes `Gradient_Color_1D2` by the raw noise value, so these are DENSITY ramps, not gradients across
    // the mesh: the low end paints the thin wisps, the high end the dense filaments. That indirection is what gives a
    // bright core running through a dark-edged mass, and it is why a two-colour mix() always read flat.
    private static GradientTexture1D Ramp(params (float at, Color col)[] stops) => Vis.SwirlRamp(stops);

    // ALPHA = clamp(noise * Texture_substract + Texture_add, 0, 1), then the scissor cuts everything below
    // AlphaTreshold. Both maps are UV-space, and on a sphere V is latitude — so both of these fade pole-to-pole,
    // which is what hides the UV pinch at the poles and keeps the silhouette from being a hard-edged ball.
    //
    // THE MISTAKE THIS FIXES: the first pass set only `substract` and left `add` at black, so alpha was purely
    // noise * mask and the scissor had nothing to hold on to — the entire orb was discarded and it rendered
    // invisible. The pack never does that; its inner sheets feed `Texture_add` a real baseline so the body stays
    // SOLID, and the churn you see is the colour ramp being indexed by the noise, not alpha flickering. The scissor
    // is the trim on the fringe, not the effect itself.
    //
    // FLAT, NOT UV-MAPPED — and that is the fix for the invisible orb.
    //
    // These started as GradientTexture2D masks fading pole-to-pole down V, copying how the pack shapes its funnel.
    // Both went to BLACK at V=0, so the moment UV did not read as expected, alpha collapsed to exactly zero and the
    // scissor discarded every single fragment: a fully valid material, no shader error, `status: passed`, and nothing
    // on screen. Three runs were spent blaming the backdrop for it.
    //
    // A sphere does not need the mask anyway. The pack uses UV maps to SHAPE a cone — to kill its extremities so the
    // funnel does not end in a hard cap. A ball has no extremities to kill; its silhouette comes from the noise and
    // the scissor. So these are constant colours, sampled identically at every UV, and the effect no longer depends
    // on the mesh's UV layout at all.
    private static ImageTexture Flat(float v) => Vis.FlatTex(v);   // shared — see Vis.PackSwirl

    // The tendril runs on the SAME pack shader as the orb, so the two read as one effect rather than a bar bolted to
    // a ball. Speed is heavily biased along V (the stretched axis), which makes the noise stream toward the victim;
    // the mask fades both ends so neither the orb end nor the foe end terminates in a hard cap.
    private static Material BuildTendrilMat()
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/vfx/shaders/tornado/s_master_fire2_treshold_ds.tres") };
        m.SetShaderParameter("Base_noise2", GD.Load<Texture2D>("res://assets/vfx/textures/noise/T_VFX_WindNoise1.png"));
        m.SetShaderParameter("Gradient_Color_1D2",
            Ramp((0.16f, new Color(0.10f, 0.02f, 0.24f)), (0.52f, new Color(0.92f, 0.30f, 1.0f))));
        m.SetShaderParameter("Color_Intensity2", 1.6f);
        m.SetShaderParameter("Speed_XY2", new Vector2(0.15f, -2.2f));   // streams from the foe back toward the orb
        m.SetShaderParameter("Scale_XY2", new Vector2(1.0f, 2.6f));
        m.SetShaderParameter("Texture_substract", Flat(1.0f));
        m.SetShaderParameter("Texture_add", Flat(0.55f));   // a tendril with no baseline scissors away exactly like the orb did
        m.SetShaderParameter("AlphaTreshold", 0.30f);
        m.RenderPriority = 6;
        return m;
    }

    private void Seed(float span)
    {
        if (Remote) return;   // visual copy: it drifts and churns, but it never touches a foe
        var g = Game.I;
        foreach (var e in g.Enemies.ToArray())
        {
            if (Budget <= 0.01f) return;
            // NOT filtered on Remote. Every enemy on a client is a Remote proxy, so skipping them made the whole
            // finisher do nothing in co-op — no Doom, no detonation, no combo. AddDoom already routes a client's
            // application to the host, which is exactly what the herald aura relies on.
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            float d = e.GlobalPosition.DistanceTo(GlobalPosition) / Mathf.Max(0.01f, AreaMul);
            float rate = RateAt(d);
            if (rate <= 0f) continue;
            // (EVO Last Rites) it sets banks OFF instead of feeding them — the orb becomes a roaming detonator.
            // It still PAYS for it out of the pool. Skipping the charge gave a Last Rites orb an unbounded budget:
            // it never shrank, never hit its empty-fade, and machine-gunned detonations for its whole lifetime —
            // far worse now that per-bit fuses re-doom a beamed foe within a frame of every pop.
            float amt = Mathf.Min(rate * span, Budget);
            e.AddDoom(amt, Src != null && Game.I != null ? Game.I.LocalPeer : 0);
            Budget -= amt; Spent += amt;
            // (EVO Last Rites) SEED FIRST, THEN SET IT OFF — the order matters and the previous one was a nerf.
            //
            // It used to detonate INSTEAD of seeding, and still charge the pool for the privilege. But Doom already
            // goes off on its own when a bit's fuse expires (Enemy._doomBits → DetonateBits), so a bank is never
            // wasted by waiting. That made every diverted tick pure overhead: it paid full price and bought ZERO
            // extra Doom, so roughly half the pool went on triggering rather than damage. On a single target the
            // legendary was a straight DPS LOSS, only breaking even in a crowd where the extra pops meant extra
            // splash — which breaks the rule that a legendary may only ever ENHANCE its ability.
            //
            // Seeding first means every unit of the pool still becomes damage, and Last Rites' value is what it
            // always should have been: the bank goes off NOW, with its splash, instead of five seconds from now.
            if (LastRites && e.Doomed) e.DetonateDoom(1f, true);
            if (_fed.Add(e.GetInstanceId())) Seeded++;
            Src?.ComboFromSource();
        }
    }

    private void Fade()
    {
        var g = Game.I;
        // ONE ring on expiry, and no ground sigil. The sigil was a second full-radius flourish on top of the ring at
        // the same instant, which is where a chunk of the "too much smoke" came from.
        g?.VfxRing(GlobalPosition, DamageTypes.Col(DamageType.Curse), 3f * AreaMul, 0.4f);
        foreach (var kv in _tendrils) if (GodotObject.IsInstanceValid(kv.Value)) kv.Value.QueueFree();
        _tendrils.Clear();
        QueueFree();
    }
}
