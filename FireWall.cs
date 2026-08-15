using Godot;

// FireWall.cs — the Ring of Fire finisher. A ring of LIVE FLAMES: emissive flame tongues continuously spawn all around the
// perimeter, licking upward, flickering, and fading (not a smooth cylinder). It burns foes standing in the ring band
// (owner-authoritative); the incoming-projectile eating is host-side via Game.FireRings. Allies render a Remote visual copy
// (VFX kind 72) — the flames are spawned locally on every machine, so the ring looks alive for everyone.
public partial class FireWall : Node3D
{
    public Vector3 Center;
    public float Radius = 5f, Dur = 4f, Dps = 5f, BurnPer = 4f, BurnBomb = 30f;
    public int OwnerPeer = 0;
    public bool Remote = false;

    private float _t = 0f, _dmgTick = 0f, _flameT = 0f;
    private MeshInstance3D _base;
    private ShaderMaterial _baseMat;
    private readonly System.Collections.Generic.List<ShaderMaterial> _wallMats = new();   // per-sheet: each owns `fade`
    private Color _col;

    // THE SHEETS. Depth in a fire wall comes from several surfaces sliding past each other, not from one clever
    // texture — a lone shell reads as exactly what it is, a noise map painted on a cylinder. Each entry is
    // (radius factor, height factor, scroll direction, density, noise scale, spin), and the DIRECTIONS alternate so
    // adjacent sheets visibly cross rather than travelling together. Four sheets at ~2 layers of overdraw apiece is
    // still an order of magnitude under the ~66 live cones + tornado scene this replaced.
    private static readonly (float r, float h, float dense, float su, float sv, float spd)[] Sheets =
    {
        // THE ROOT. Short, dense, barely eroded, slow — the solid bright base every real fire has. Without it the wall
        // was all tongues and no body, which is what made it read as scattered ribbons floating over the ground.
        (1.00f, 0.34f, 1.00f, 1.7f, 0.60f, 0.30f),
        (0.96f, 1.00f, 0.90f, 2.2f, 1.05f, 0.42f),   // the body of the wall
        (1.04f, 1.22f, 0.55f, 3.1f, 1.55f, 0.60f),   // taller, sparser, faster — the licks, and it breaks the silhouette
    };

    // THE GRADIENT, authored as stops rather than computed. This is the pack's actual technique: its fire shaders
    // sample a noise texture and use the value to look up a 1D ramp, which is why theirs reads as fire. A smoothstep
    // chain between three colours cannot make this shape — the black foot, the narrow ember band and the sudden
    // white peak are all non-linear.
    private static GradientTexture1D _ramp;
    private static GradientTexture1D Ramp()
    {
        if (_ramp != null) return _ramp;
        // A Gradient ships WITH two points (black at 0, white at 1) and refuses to drop below two, so these are
        // overwritten in place rather than removed and re-added — which would have errored on the second RemovePoint.
        var g = new Gradient();
        g.SetOffset(0, 0.00f); g.SetColor(0, new Color(0.02f, 0.01f, 0.01f));   // soot
        g.SetOffset(1, 1.00f); g.SetColor(1, new Color(1.00f, 0.99f, 0.94f));   // white-hot cores
        g.AddPoint(0.22f, new Color(0.35f, 0.05f, 0.02f));           // the dull red under the flame
        g.AddPoint(0.46f, new Color(0.95f, 0.28f, 0.05f));           // ember
        g.AddPoint(0.70f, new Color(1.00f, 0.62f, 0.16f));           // the body of the fire
        g.AddPoint(0.88f, new Color(1.00f, 0.88f, 0.50f));
        _ramp = new GradientTexture1D { Gradient = g, Width = 128 };
        return _ramp;
    }

    public override void _Ready()
    {
        VfxPlay.Attach("fx_firewall", this, DamageTypes.Col(DamageType.Ember), Radius);   // attached: the wall lives as long as the ring does
        _col = DamageTypes.Col(DamageType.Ember);
        // a low, glowing molten ring at the base to ground the fire (a flat emissive torus)
        // the molten band at the foot of the wall — a MASK on a conforming disc, not a donut. The mesh is built on the
        // first frame, not here: this node is positioned by its spawner AFTER AddChild, so GlobalPosition is still the
        // world origin during _Ready and the disc would sample terrain height in the wrong place entirely.
        _baseMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/soft_ring.gdshader") };
        _baseMat.SetShaderParameter("tint", new Color(1f, 0.42f, 0.10f));
        _baseMat.SetShaderParameter("noise_tex", GD.Load<Texture2D>("res://assets/vfx/textures/noise/T_CloudNoise_Tiled.png"));
        _baseMat.SetShaderParameter("inner", 0.86f);
        _baseMat.SetShaderParameter("outer", 1.0f);
        _baseMat.SetShaderParameter("soft", 0.13f);
        _baseMat.SetShaderParameter("wobble", 0.05f);
        _baseMat.SetShaderParameter("gain", 1.5f);
        _base = new MeshInstance3D { MaterialOverride = _baseMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_base);

        // THE WALL — capless cylinder shells running fire_ring.gdshader, the construction Cyclone already uses for its
        // funnel. Rings = 20 is load-bearing, NOT detail: the shader displaces the silhouette in the vertex stage, and
        // an unsubdivided cylinder has no vertices between its two rims to displace, so it would stay a perfect tube.
        var shader = GD.Load<Shader>("res://shaders/fire_ring.gdshader");
        var fireTex = GD.Load<Texture2D>("res://assets/vfx/textures/noise/T_FirePanningCyl45.png");
        var distortTex = GD.Load<Texture2D>("res://assets/vfx/textures/noise/T_CloudNoise_Tiled.png");   // TILED — a non-tiling
        var erodeTex = GD.Load<Texture2D>("res://assets/vfx/textures/noise/T_MarbleNoise_tiled.png");    // mask would seam
        float baseH = Mathf.Max(5.5f, Radius * 1.2f);   // a ring you can see over is a decorative circle, not a wall
        for (int i = 0; i < Sheets.Length; i++)
        {
            var s = Sheets[i];
            float h = baseH * s.h;
            var m = new ShaderMaterial { Shader = shader };
            m.SetShaderParameter("fire_tex", fireTex);     // authored FOR cylinder panning — it tiles around UV.x seamlessly
            m.SetShaderParameter("ramp", Ramp());
            m.SetShaderParameter("distort_tex", distortTex);
            m.SetShaderParameter("erode_tex", erodeTex);
            m.SetShaderParameter("distort", 0.045f + 0.03f * i);
            m.SetShaderParameter("erode", i == 0 ? 0.10f : 0.30f + 0.18f * i);   // outer sheets are eaten harder, so they tatter first
            m.SetShaderParameter("fres_power", 2.2f);
            m.SetShaderParameter("fres_push", 0.34f);
            m.SetShaderParameter("tint", _col);            // the element colour IS the fire — no baked hue to fight
            m.SetShaderParameter("scale_a", new Vector2(s.su, s.sv));
            m.SetShaderParameter("speed_a", new Vector2(0.05f + i * 0.02f, s.spd));
            m.SetShaderParameter("scale_b", new Vector2(s.su * 1.55f, s.sv * 1.7f));
            m.SetShaderParameter("speed_b", new Vector2(-0.09f - i * 0.03f, s.spd * 1.6f));
            // sheet 0 is the root: a much lower cutoff and almost no erosion, so it stays a solid band of fire
            m.SetShaderParameter("cut", i == 0 ? 0.13f : 0.26f + 0.05f * i);
            m.SetShaderParameter("cut_top", i == 0 ? 0.52f : 0.78f);
            m.SetShaderParameter("top_fade", i == 0 ? 0.85f : 0.62f);
            m.SetShaderParameter("dense", s.dense);
            m.SetShaderParameter("gain", 1.0f);
            m.SetShaderParameter("fade", 1.0f);
            m.SetShaderParameter("disp", 0.26f + 0.16f * i);
            m.SetShaderParameter("tear", 0.5f + 0.15f * i);
            m.SetShaderParameter("half_h", h * 0.5f);
            m.SetShaderParameter("seed", i * 37.13f);      // without this the sheets animate in lockstep and read as ONE surface
            m.RenderPriority = i;                          // near-coplanar sheets need a fixed sort order
            _wallMats.Add(m);

            var mi = new MeshInstance3D
            {
                Mesh = new CylinderMesh
                {
                    TopRadius = Radius * s.r, BottomRadius = Radius * s.r, Height = h,
                    // 64 segments, not 44: the previous wall's facets were visible as flat vertical panels, because a
                    // coarse tube plus a low-frequency mask gives the eye whole quads of near-constant value to latch on to.
                    RadialSegments = 64, Rings = 24, CapTop = false, CapBottom = false,
                },
                MaterialOverride = m,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            mi.Position = new Vector3(0, h * 0.5f, 0);
            mi.RotationDegrees = new Vector3(0, i * 47f, 0);   // put each sheet's texture seam somewhere different
            AddChild(mi);
        }
        AddChild(new OmniLight3D { OmniRange = Radius * 1.8f, LightColor = _col, LightEnergy = 2.6f, Position = new Vector3(0, 2.2f, 0) });

        // PARTICLE LAYERS. The pack's fire scenes are never one thing: a shaded body, then rising detail, then debris,
        // then a base. Same idea here, all RING-emitted so they hug the wall instead of filling the disc, and all with
        // upward gravity, which is what the pack uses to make embers climb. Three emitters total — the tornado scene
        // that cost ~30fps had five, plus its funnels.
        AddChild(RingParticles(
            "res://assets/vfx/textures/noise/T_VFX_spark44.jpg",
            amount: 46, life: 1.5f, size: 0.16f, rise: 5.5f, vel: 1.4f, height: 0.5f,
            col: new Color(1f, 0.72f, 0.28f), additive: true, spread: 22f));      // embers climbing off the flame
        AddChild(RingParticles(
            "res://assets/vfx/textures/impact/T_Spark2.PNG",
            amount: 18, life: 0.8f, size: 0.1f, rise: 2.0f, vel: 5.5f, height: 0.3f,
            col: new Color(1f, 0.93f, 0.7f), additive: true, spread: 55f));       // fast bright sparks spitting off it
        AddChild(RingParticles(
            "res://assets/vfx/textures/tornado/T_VFX_RoundSmoke72.png",
            amount: 14, life: 2.6f, size: 1.5f, rise: 2.4f, vel: 0.5f, height: 1.2f,
            col: new Color(0.16f, 0.11f, 0.10f, 0.5f), additive: false, spread: 14f));   // soot lifting off the top
    }

    // shared painterly flame-tongue material — a cone with hot base (-Y) → wispy tip (flame.gdshader). One instance for
    // every tongue on every wall (no per-flame allocation like the old Game.Emissive path).
    private static ShaderMaterial _tongueMat;
    private static ShaderMaterial TongueMat()
    {
        if (_tongueMat != null) return _tongueMat;
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/flame.gdshader") };
        m.SetShaderParameter("hot_color", new Color(1f, 0.9f, 0.5f));
        m.SetShaderParameter("mid_color", new Color(1f, 0.5f, 0.14f));
        m.SetShaderParameter("cool_color", new Color(0.7f, 0.12f, 0.03f));
        m.SetShaderParameter("flame_axis", new Vector3(0f, -1f, 0f));   // hot at the base, wispy licking tip up top
        m.SetShaderParameter("half_len", 1.0f);                          // cone Height = 2.0 → half-length 1.0
        _tongueMat = m; return m;
    }

    // One emitter hugging the ring. EmissionShapeEnum.Ring is the whole point — a sphere or box emitter would fill the
    // disc, and the fire only exists at the perimeter. Additive for anything glowing, alpha-blended for smoke, because
    // additive smoke would BRIGHTEN what it is supposed to be obscuring.
    private GpuParticles3D RingParticles(string texPath, int amount, float life, float size, float rise,
                                         float vel, float height, Color col, bool additive, float spread)
    {
        var tex = GD.Load<Texture2D>(texPath);
        var quadMat = new StandardMaterial3D
        {
            AlbedoTexture = tex,
            AlbedoColor = col,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = additive ? BaseMaterial3D.BlendModeEnum.Add : BaseMaterial3D.BlendModeEnum.Mix,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            VertexColorUseAsAlbedo = true,      // lets the process material's colour ramp actually reach the quad
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            DisableReceiveShadows = true,
        };
        var pm = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Ring,
            EmissionRingAxis = Vector3.Up,
            EmissionRingRadius = Radius,
            EmissionRingInnerRadius = Mathf.Max(0f, Radius - 0.55f),
            EmissionRingHeight = height,
            Direction = Vector3.Up,
            Spread = spread,
            InitialVelocityMin = vel * 0.35f,
            InitialVelocityMax = vel,
            Gravity = new Vector3(0f, rise, 0f),   // upward "gravity" is how the pack lifts its embers
            ScaleMin = size * 0.45f,
            ScaleMax = size,
            Color = col,
        };
        return new GpuParticles3D
        {
            Amount = amount,
            Lifetime = life,
            Explosiveness = 0f,
            LocalCoords = false,
            DrawPass1 = new QuadMesh { Size = new Vector2(1f, 1f), Material = quadMat },
            ProcessMaterial = pm,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Emitting = true,
            Position = new Vector3(0, 0.15f, 0),
        };
    }

    // ONE shared cone for every tongue on every ring. This used to be `new CylinderMesh {…}` inside SpawnFlame, which
    // meant a fresh primitive mesh RESOURCE per flame — and a primitive mesh builds its vertex/index buffers and
    // uploads them to the RenderingServer on creation. At a 0.05s cadence and 6 tongues a burst that is ~120 mesh
    // builds and uploads PER SECOND, per live ring, for 120 geometrically identical cones. Every tongue is the same
    // shape; only the node's Scale differs, so one resource serves them all.
    private static CylinderMesh _tongueMesh;
    private static CylinderMesh TongueMesh()
        => _tongueMesh ??= new CylinderMesh { TopRadius = 0f, BottomRadius = 0.5f, Height = 2.0f, RadialSegments = 6 };

    // one rising flame tongue at angle a on the ring — an authored CONE flame silhouette, not a round puff
    private void SpawnFlame(float a)
    {
        float rr = Radius + (GD.Randf() - 0.5f) * 1.0f;
        float s = 0.35f + GD.Randf() * 0.5f;
        var m = new MeshInstance3D
        {
            Mesh = TongueMesh(),   // unit cone (point up); node scale sizes it — SHARED, never per-flame
            MaterialOverride = TongueMat(),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Scale = Vector3.One * s
        };
        AddChild(m);
        var start = new Vector3(Mathf.Cos(a) * rr, 0.1f + s, Mathf.Sin(a) * rr);   // cone base near the ground
        m.Position = start;
        float h = 2.5f + GD.Randf() * 6.0f;   // licks up toward the ~8u wall height
        var end = start + new Vector3((GD.Randf() - 0.5f) * 0.6f, h, (GD.Randf() - 0.5f) * 0.6f);
        var tw = m.CreateTween(); tw.SetParallel(true);
        tw.TweenProperty(m, "position", end, 0.55f).SetEase(Tween.EaseType.Out);
        tw.TweenProperty(m, "scale", Vector3.One * (s * 0.18f), 0.55f);   // taper as it rises (flame tip)
        tw.TweenProperty(m, "transparency", 1f, 0.55f);                    // additive flame fades out (node transparency)
        tw.Chain().TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(m)) m.QueueFree(); }));
    }

    public override void _Process(double delta)
    {
        var g = Game.I; if (g == null || !g.SimActive) return;
        float dt = (float)delta; _t += dt;
        float fade = Mathf.Clamp(Dur - _t, 0f, 1f);
        // built on the first frame, once this node is actually where it belongs (see _Ready)
        if (_base != null && _base.Mesh == null && Game.I != null)
            _base.Mesh = Game.I.ConformDisc(GlobalPosition, Radius * 1.06f, 56, 8);
        _baseMat?.SetShaderParameter("fade", 0.4f + 0.6f * fade);
        for (int i = 0; i < _wallMats.Count; i++) _wallMats[i].SetShaderParameter("fade", fade);   // the sheets die with the ring

        // (REMOVED) the spawned flame tongues. They were CylinderMesh cones at RadialSegments = 6 — six-sided pyramids
        // — on an additive material, and up close they read as exactly that: flat pale triangles standing around the
        // ring. Six of them every 0.05s at a 0.55s life also meant ~66 live additive surfaces stacked on one spot,
        // which together with the imported tornado is what cost ~30fps. The textured sheets are the fire now.

        if (!Remote)
        {
            _dmgTick += dt;
            if (_dmgTick >= 0.4f)
            {
                _dmgTick = 0f;
                foreach (var e in g.Enemies.ToArray())
                {
                    if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
                    float d = new Vector2(e.GlobalPosition.X - Center.X, e.GlobalPosition.Z - Center.Z).Length();
                    if (d > Radius - 1.5f && d < Radius + 1.5f)   // the burning ring band
                    {
                        Game.HurtCredit(e, Dps * 0.4f, DamageType.Ember, Game.I.Player);
                        e.AddBurn(0.5f, BurnPer, BurnBomb, 0f, OwnerPeer);
                    }
                }
            }
        }
        if (_t >= Dur) QueueFree();
    }
}
