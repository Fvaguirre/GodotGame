using Godot;
using System.Collections.Generic;

// WispRoad.cs — the WISP ROAD finisher (DamageType.Fae). A lantern-wisp wanders forward from the caster, laying a
// glowing road behind it. Any warden who touches the road is FAERIE-LED: faster and harder to kill, for a moment
// after they step off it as well as while they are on it.
//
// It is the FAE support finisher, and equippable by any witch — which is most of the point. The Fae witch already
// owns Heartbloom (a static circle that shelters and curses) and Butterfly Dance (allies near her move x1.5); for
// the other eight this is their only access to either. The two are kept apart deliberately:
//
//   HEARTBLOOM IS A ROOM, THIS IS A ROAD. Heartbloom is a curse engine that happens to shelter; the road is a
//   mobility tool that happens to curse. So the buff numbers stay UNDER hers (0.20 shelter, x1.30 haste vs the
//   Dance's x1.50) and everything aimed at enemies lives on the two evolutions rather than the base cast.
//
// THE PATH IS SOLVED AT CAST TIME and broadcast, for the same reason FaeSkip's is (see its header): the wander is
// random, Blockers are rebuilt per-chunk around each machine's OWN player, and a re-simulated road would put an
// ally's ribbon somewhere it isn't. One solve, one polyline, every machine draws the identical road.
//
// THE BUFF IS EVALUATED PER-MACHINE, which inverts HolyGround's `Remote` rule on purpose. A ghost there is
// decoration and grants nothing, because its heal is a one-shot the caster can RPC. This buff is continuous, so
// RPCing it would be a packet per frame per ally; instead every machine tests ITS OWN local player against the
// shared polyline. Nobody can be buffed twice — there is exactly one copy of the road per machine, and both
// GrantHaste and GrantResistBonus take the MAX rather than stacking.
//
// ---- THE PICTURE (six layers, budgeted) --------------------------------------------------------------------
//   1. ROAD, base strip     — terrain-conforming quad strip on wisp_road.gdshader: body, two verges, light running
//                             away from the caster. Reveal + tail-first retraction are uniforms, not mesh rebuilds.
//   2. ROAD, core line      — a second, narrower, brighter strip at a different flow rate. Two strips at different
//                             speeds parallax against each other; one strip alone reads as a decal.
//   3. ROAD, rising motes   — a fixed ring of GpuParticles3D emitters spaced along the polyline, each aligned to its
//                             own stretch and each EMITTING ONLY while its stretch is live. Capped at MoteEmitters.
//   4. WISP, authored body  — fae_star billboards, never a glowing sphere (VISUAL_DIRECTION.md rules that out by
//                             name). A big slow halo star behind a small fast hub star, so the falloff is SHAPE.
//   5. WISP, escort         — three lagging wisp-stars on a bobbing orbit; they carry the sense of a thing that is
//                             leading you somewhere rather than a projectile passing through.
//   6. WISP, drip + trail   — motes falling from the wisp to the ground (the road is being MADE out of them) plus
//                             the streaming trail, plus one OmniLight so the road is lit as well as emissive.
public partial class WispRoad : Node3D
{
    // ---- path/tuning constants ----
    // (BALANCE) 11.5 -> 15. A warden walks at S.Speed 9 and the road's own haste puts them at ~11.7, so at 11.5 the
    // wisp was being caught the moment it left and read as something you were pushing rather than following. It now
    // stays ~3u/s ahead of the person it is leading, and S.ProjSpeed pulls it further ahead from there.
    public const float MoteSpeed = 15f;       // u/s, BEFORE ProjSpeed
    public const float BaseLength = 44f;      // u of road, BEFORE Long Road and SpellRange. Travel TIME is derived
                                              // (length / speed) so the two stats stay independent: range buys road,
                                              // projectile speed buys the pace it is drawn at.
    public const float BaseHalfW = 1.35f;     // half-width. Wide enough to run down without threading a needle.
    public const float BaseRoadDur = 7f;      // how long a stretch survives after the wisp has passed it
    public const float BaseLinger = 1.2f;     // Faerie-Led persists this long after stepping off — a corner, a jump
                                              // or a dodge must not drop the buff, or the road cannot be RUN.
    public const float WanderDeg = 20f;       // max deviation from the cast heading. BOUNDED: a free wander
                                              // eventually walks the road into the pack you are fleeing, and then
                                              // the finisher did nothing. It must still visibly stray.
    public const float WeaveScale = 11f;      // world units per unit of weave phase
    public const float SegLen = 1.8f;         // polyline resolution
    public const int   MinPts = 5;            // a road stubbed by a wall in your face still has to be a road

    public const float StandPeriod = 2f;      // (EVO Trooping Ground) seconds between rolls for a foe still on it
    public const float SweepTick = 0.25f;
    public const int   MaxRollTargets = 20;   // AoE fan-out budget cap (see CLAUDE.md / DEV_HANDOFF gotchas)
    public const float HeightPad = 3.5f;      // how far above the road still counts as ON it (an airborne Gale
                                              // witch 30u up is not walking the path)
    public const int   MoteEmitters = 8;      // fixed, NOT one per segment — a 44u road is ~25 segments and this is
                                              // additive particle fill on a game that is already fill-rate bound.
    public const float SproutSpacing = 4.2f;  // u of road per flower/mushroom
    public const int   MaxSprouts = 10;       // …capped, because each is real geometry with real materials
    public const float EndTaperU = 3.0f;      // u at each end over which the strip narrows and fades out

    // ---- per-cast config, set by Player.FinWispRoad ----
    public Vector3[] Pts;
    public float HalfW = BaseHalfW;
    public float MoteLife = BaseLength / MoteSpeed;   // seconds of travel — DERIVED by the caster from length/speed
    public float RoadDur = BaseRoadDur;
    public float Linger = BaseLinger;
    public float Haste = 1.30f;         // move-speed multiplier granted to wardens on the road
    public float Resist = 0.20f;        // additive damage resistance granted with it
    public float Dmg = 6f;              // flat Fae damage on the wisp's touch — this is the half that rides her
                                        // damage stats; the tithe below is the half that does not
    public float Tithe = 0.05f;         // fraction of MAX HP taken from whatever the wisp touches
    public float BossTithe = 0.015f;    // …capped for bosses/minibosses, the way Heartbloom caps its own tick
    public float MoteWild = 0.20f;      // chance the wisp's touch leaves a random fae effect (Wild Hunt -> 1.0)
    public float MoteReachMul = 1f;     // (EVO Wild Hunt, stacks 2+) how far to either side the wisp's touch carries
    public float RoadWild = 0f;         // (EVO Trooping Ground) per-roll chance for foes standing on the road
    public Player Caster;
    public long OwnerPeer = 0;
    public bool Remote = false;         // ally copy: draws the road and buffs its OWN local player, owns no damage

    private float[] _cum;               // cumulative distance at each point
    private float _total = 0f;
    private Vector3 _bCenter;           // bounding sphere, so the per-enemy road test can bail in one compare
    private float _bRadius = 0f;
    private float _life = 0f, _sweepT = 0f, _spark = 0f;
    private float _head = 0f, _tail = 0f;
    private Node3D _wisp, _escort;
    private OmniLight3D _light;
    private ShaderMaterial _roadMat, _coreMat;
    // a flower/toadstool waiting on the wisp (0), open (1), or sinking as the tail takes it (2)
    private struct Sprout { public Node3D Node; public float F; public int State; }
    private readonly List<Sprout> _sprouts = new();
    private readonly List<GpuParticles3D> _emitters = new();
    private readonly List<Vector2> _emitSpan = new();        // each emitter's (from,to) fraction along the road
    private readonly HashSet<Enemy> _touched = new();        // the wisp connects with each foe once
    private readonly Dictionary<Enemy, float> _nextRoll = new();
    private readonly List<Enemy> _stale = new();

    private static Color Col => DamageTypes.Col(DamageType.Fae);
    private static Shader _roadShader, _starShader, _stemShader, _wingShader, _orbShader;
    private static Shader RoadShader() => _roadShader ??= GD.Load<Shader>("res://shaders/wisp_road.gdshader");
    private static Shader StarShader() => _starShader ??= GD.Load<Shader>("res://shaders/fae_star.gdshader");
    private static Shader StemShader() => _stemShader ??= GD.Load<Shader>("res://shaders/fae_stem.gdshader");
    private static Shader WingShader() => _wingShader ??= GD.Load<Shader>("res://shaders/fae_wing.gdshader");
    private static Shader OrbShader() => _orbShader ??= GD.Load<Shader>("res://shaders/fae_orb.gdshader");

    // (HARNESS) last owned cast's observable state — static because the road frees itself once it has retracted.
    public static int DbgTouched, DbgWild, DbgRoadRolls;
    public static float DbgLength;
    public static void DbgReset() { DbgTouched = DbgWild = DbgRoadRolls = 0; DbgLength = 0f; }

    // ================= path solving =================

    // Wanders a road forward from `origin`. The weave is TWO sines at incommensurate rates rather than one: a single
    // sine reads as a machined S-curve, and a random walk reads as a drunk. Two gives a path that never repeats but
    // always drifts back toward where you aimed.
    public static void SolvePath(Vector3 origin, Vector3 heading, float length, List<Vector3> pts)
    {
        pts.Clear();
        Vector3 h = new Vector3(heading.X, 0f, heading.Z);
        h = h.LengthSquared() > 1e-4f ? h.Normalized() : Vector3.Forward;
        float baseAng = Mathf.Atan2(h.X, h.Z);
        float phase = GD.Randf() * Mathf.Tau;
        float rate = 0.85f + GD.Randf() * 0.7f;
        float wander = Mathf.DegToRad(WanderDeg);

        float lastY = origin.Y;
        Vector3 cur = new Vector3(origin.X, 0f, origin.Z);
        pts.Add(Ground(cur, ref lastY));
        float travelled = 0f;
        while (travelled < length)
        {
            float step = Mathf.Min(SegLen, length - travelled);
            float s = travelled / WeaveScale;
            float off = Mathf.Sin(s * rate + phase) * 0.66f + Mathf.Sin(s * rate * 0.47f + phase * 1.7f) * 0.34f;
            float ang = baseAng + off * wander;
            Vector3 nxt = cur + new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang)) * step;

            // A WALL ENDS THE ROAD, it does not bend it. FaeSkip deflects because a bouncing faelight that stops dead
            // at a fence reads as broken; a path that simply stops at a wall reads as a path that stops at a wall.
            // Reusing its trace keeps both abilities agreeing on what counts as a wall (tall enough, thick enough).
            float probeY = lastY;
            Vector3 probe = Ground(nxt, ref probeY);
            if (pts.Count >= MinPts && FaeSkip.Obstructed(new Vector3(nxt.X, probe.Y + FaeSkip.TraceY, nxt.Z), out _)) break;

            cur = nxt; travelled += step;
            pts.Add(Ground(cur, ref lastY));
        }
    }

    private static Vector3 Ground(Vector3 p, ref float lastY)
    {
        float y = Game.I != null ? Game.I.SurfaceHeight(p, lastY + 6f) : lastY;
        lastY = y;
        return new Vector3(p.X, y, p.Z);
    }

    // ================= build =================

    public override void _Ready()
    {
        if (Pts == null || Pts.Length < 2) { QueueFree(); return; }
        Measure();
        if (_total < 1f) { QueueFree(); return; }
        GlobalPosition = Pts[0];

        var col = Col;
        BuildRoad(col);
        BuildRoadMotes(col);
        BuildSprouts(col);
        BuildWisp(col);

        if (!Remote) { DbgReset(); DbgLength = _total; }
        Sync();
        Game.I?.Sfx?.Cast(DamageType.Fae);
    }

    private void Measure()
    {
        _cum = new float[Pts.Length];
        _cum[0] = 0f;
        var sum = Vector3.Zero;
        for (int i = 1; i < Pts.Length; i++)
        {
            var a = Pts[i - 1]; var b = Pts[i];
            _cum[i] = _cum[i - 1] + new Vector2(b.X - a.X, b.Z - a.Z).Length();
        }
        _total = _cum[Pts.Length - 1];
        for (int i = 0; i < Pts.Length; i++) sum += Pts[i];
        _bCenter = sum / Pts.Length;
        for (int i = 0; i < Pts.Length; i++)
        {
            float d = new Vector2(Pts[i].X - _bCenter.X, Pts[i].Z - _bCenter.Z).Length();
            if (d > _bRadius) _bRadius = d;
        }
        _bRadius += HalfW;
    }

    // LAYERS 1 + 2 — the base strip and the brighter core line. Two strips, not one: they run their flow at
    // different rates, so the light on the road slides against itself and reads as depth. A single strip reads as
    // a decal that someone animated.
    private void BuildRoad(Color col)
    {
        // Both softening widths are fixed WORLD distances converted to a fraction of this road's length, so a long
        // road and a short one taper over the same number of metres rather than the same percentage.
        float capF = Mathf.Clamp(EndTaperU / _total, 0.02f, 0.30f);
        float softF = Mathf.Clamp(2.5f / _total, 0.015f, 0.25f);

        _roadMat = new ShaderMaterial { Shader = RoadShader() };
        _roadMat.SetShaderParameter("tint", col);
        _roadMat.SetShaderParameter("edge_tint", col.Lerp(Colors.White, 0.75f));
        _roadMat.SetShaderParameter("gain", 1.10f);
        _roadMat.SetShaderParameter("flow", 0.50f);
        _roadMat.SetShaderParameter("cap", capF);
        _roadMat.SetShaderParameter("soft", softF);
        _roadMat.SetShaderParameter("fade", 1f);
        _roadMat.SetShaderParameter("quality", 1f);
        _roadMat.RenderPriority = 6;   // additive — must sort over the transparent pond water
        AddChild(new MeshInstance3D
        {
            Mesh = BuildRibbon(1f, 0.10f),
            MaterialOverride = _roadMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        _coreMat = new ShaderMaterial { Shader = RoadShader() };
        _coreMat.SetShaderParameter("tint", col.Lerp(Colors.White, 0.45f));
        _coreMat.SetShaderParameter("edge_tint", col.Lerp(Colors.White, 0.88f));
        _coreMat.SetShaderParameter("gain", 0.85f);
        _coreMat.SetShaderParameter("flow", 1.35f);   // the inner line runs faster than the road it sits on
        _coreMat.SetShaderParameter("cap", capF * 1.6f);   // the core line stops SHORT of the road's own ends, so the
        _coreMat.SetShaderParameter("soft", softF);        // taper reads as two nested points rather than one bar
        _coreMat.SetShaderParameter("fade", 1f);
        _coreMat.SetShaderParameter("quality", 1f);
        _coreMat.RenderPriority = 7;
        AddChild(new MeshInstance3D
        {
            Mesh = BuildRibbon(0.40f, 0.14f),
            MaterialOverride = _coreMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }

    // A quad strip that follows the polyline. Both EDGE vertices sample the surface, not just the centre line —
    // sampling once per point and offsetting sideways in the flat plane would leave the ribbon hanging in the air on
    // one side of any slope it crosses at an angle, which is the same class of bug as laying a flat quad on a hill.
    // The mesh is built ONCE; the reveal and the retraction are shader uniforms (see wisp_road.gdshader).
    private ArrayMesh BuildRibbon(float widthMul, float lift)
    {
        int n = Pts.Length;
        var verts = new Vector3[n * 2];
        var uvs = new Vector2[n * 2];
        var idx = new List<int>((n - 1) * 6);
        Vector3 org = Pts[0];
        // Drawn wider than the road reads so the shader can feather the edge INSIDE the geometry and never end on a
        // hard straight line.
        float w = HalfW * 1.45f * widthMul;

        for (int i = 0; i < n; i++)
        {
            Vector3 t = i == 0 ? Pts[1] - Pts[0]
                      : i == n - 1 ? Pts[n - 1] - Pts[n - 2]
                      : Pts[i + 1] - Pts[i - 1];
            var flat = new Vector2(t.X, t.Z);
            if (flat.LengthSquared() < 1e-6f) flat = Vector2.Up;
            flat = flat.Normalized();
            var nrm = new Vector3(-flat.Y, 0f, flat.X);   // left of travel, in the ground plane

            float u = _total > 0.01f ? _cum[i] / _total : 0f;
            // NARROW THE STRIP at both ends. The shader fades them too, but alpha alone still leaves a full-width
            // rectangle underneath — the geometry has to come to a point or the road reads as a cut length of tape.
            float endU = Mathf.Min(_cum[i], _total - _cum[i]) / Mathf.Max(0.01f, EndTaperU);
            float taper = 0.28f + 0.72f * Mathf.Sqrt(Mathf.Clamp(endU, 0f, 1f));
            for (int side = 0; side < 2; side++)
            {
                Vector3 wp = Pts[i] + nrm * (side == 0 ? -w * taper : w * taper);
                float y = Game.I != null ? Game.I.SurfaceHeight(wp, Pts[i].Y + 6f) : Pts[i].Y;
                verts[i * 2 + side] = new Vector3(wp.X - org.X, (y + lift) - org.Y, wp.Z - org.Z);
                uvs[i * 2 + side] = new Vector2(u, side);
            }
        }
        for (int i = 0; i < n - 1; i++)
        {
            int a = i * 2, b = i * 2 + 1, c = (i + 1) * 2, d = (i + 1) * 2 + 1;
            idx.Add(a); idx.Add(c); idx.Add(b);
            idx.Add(b); idx.Add(c); idx.Add(d);
        }

        var arr = new Godot.Collections.Array();
        arr.Resize((int)Mesh.ArrayType.Max);
        arr[(int)Mesh.ArrayType.Vertex] = verts;
        arr[(int)Mesh.ArrayType.TexUV] = uvs;
        arr[(int)Mesh.ArrayType.Index] = idx.ToArray();
        var m = new ArrayMesh();
        m.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
        return m;
    }

    // LAYER 3 — motes drifting up off the road. A FIXED number of box emitters, each rotated to lie along its own
    // stretch of the polyline, each gated on whether that stretch is currently live. Emitting the whole road at once
    // would have particles rising off ground the wisp has not reached yet and off ground the tail already reclaimed.
    private void BuildRoadMotes(Color col)
    {
        int n = Mathf.Min(MoteEmitters, Mathf.Max(1, Pts.Length - 1));
        float span = 1f / n;
        for (int i = 0; i < n; i++)
        {
            float f0 = i * span, f1 = (i + 1) * span;
            Vector3 a = Along(f0), b = Along(f1);
            Vector3 mid = (a + b) * 0.5f;
            Vector3 d = b - a; d.Y = 0f;
            float len = Mathf.Max(0.5f, d.Length());

            var p = Fx.Trail(col, 0.13f, 9, 1.9f, 0.34f);
            p.LocalCoords = false;
            if (p.ProcessMaterial is ParticleProcessMaterial pm)
            {
                pm.EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box;
                pm.EmissionBoxExtents = new Vector3(HalfW * 0.9f, 0.05f, len * 0.5f);
                pm.Spread = 16f;
                pm.InitialVelocityMin = 0.12f;
                pm.InitialVelocityMax = 0.55f;
            }
            p.Emitting = false;
            AddChild(p);
            p.GlobalPosition = mid + new Vector3(0f, 0.12f, 0f);
            if (d.LengthSquared() > 1e-4f) p.Rotation = new Vector3(0f, Mathf.Atan2(d.X, d.Z), 0f);
            _emitters.Add(p);
            _emitSpan.Add(new Vector2(f0, f1));
        }
    }

    // LAYER 3b — WHAT GROWS. Flowers and toadstools of fae light open along the verges as the wisp passes and sink
    // again as the tail reclaims them, so the road is something the wisp GREW rather than something it painted.
    //
    // They are built out of the Fae kit's existing authored shaders — fae_stem for the stalks (it already runs energy
    // up a stem), fae_wing for the petals (real oriented geometry, it does not billboard), fae_star for the hearts
    // and the gill-glow (that one does). MATERIALS ARE SHARED across every sprout, the way FaeGuardian shares its
    // orb materials: ten sprouts is ~45 mesh instances and one material set, not forty-five.
    private void BuildSprouts(Color col)
    {
        int n = Mathf.Clamp(Mathf.RoundToInt(_total / SproutSpacing), 3, MaxSprouts);

        var stemMat = new ShaderMaterial { Shader = StemShader() };
        stemMat.SetShaderParameter("tint", col);
        stemMat.SetShaderParameter("core_tint", col.Lerp(Colors.White, 0.7f));
        stemMat.SetShaderParameter("gain", 0.95f);
        stemMat.SetShaderParameter("flow", 1.1f);
        stemMat.SetShaderParameter("bands", 4f);
        stemMat.SetShaderParameter("rim_pow", 2.2f);
        stemMat.SetShaderParameter("quality", 1f);
        stemMat.RenderPriority = 6;

        var petalMat = new ShaderMaterial { Shader = WingShader() };
        petalMat.SetShaderParameter("tint", col);
        petalMat.SetShaderParameter("edge_tint", col.Lerp(Colors.White, 0.8f));
        petalMat.SetShaderParameter("gain", 1.05f);
        petalMat.SetShaderParameter("irid", 0.7f);
        petalMat.SetShaderParameter("veins", 0.55f);
        petalMat.SetShaderParameter("taper", 0.4f);
        petalMat.SetShaderParameter("shimmer", 1f);
        petalMat.SetShaderParameter("quality", 1f);
        petalMat.RenderPriority = 6;

        var capMat = new ShaderMaterial { Shader = OrbShader() };
        capMat.SetShaderParameter("tint", col);
        capMat.SetShaderParameter("core_tint", col.Lerp(Colors.White, 0.55f));
        capMat.SetShaderParameter("churn", 0.22f);   // a toadstool cap should breathe, not boil
        capMat.SetShaderParameter("gain", 1.0f);
        capMat.SetShaderParameter("sparkle", 0.5f);
        capMat.SetShaderParameter("quality", 1f);
        capMat.RenderPriority = 6;

        var heartMat = new ShaderMaterial { Shader = StarShader() };
        heartMat.SetShaderParameter("tint", col);
        heartMat.SetShaderParameter("core_tint", col.Lerp(Colors.White, 0.85f));
        heartMat.SetShaderParameter("points", 6f);
        heartMat.SetShaderParameter("spin", 0.8f);
        heartMat.SetShaderParameter("gain", 1.2f);
        heartMat.SetShaderParameter("irid", 0.6f);
        heartMat.SetShaderParameter("sparkle", 1f);
        heartMat.SetShaderParameter("quality", 1f);
        heartMat.RenderPriority = 7;

        for (int i = 0; i < n; i++)
        {
            float f = (i + 0.5f) / n;
            Vector3 at = Along(f);
            // ON THE VERGE, not in the middle of the road: they line the path, so they never sit under the feet of
            // the person running it and never fight the core line for the centre of the ribbon.
            Vector3 t = Along(Mathf.Min(1f, f + 0.02f)) - Along(Mathf.Max(0f, f - 0.02f));
            var flat = new Vector2(t.X, t.Z);
            if (flat.LengthSquared() < 1e-6f) flat = Vector2.Up;
            flat = flat.Normalized();
            var nrm = new Vector3(-flat.Y, 0f, flat.X);
            float off = HalfW * (0.75f + GD.Randf() * 0.55f) * (i % 2 == 0 ? 1f : -1f);
            Vector3 wp = at + nrm * off;
            float y = Game.I != null ? Game.I.SurfaceHeight(wp, at.Y + 6f) : at.Y;

            var node = new Node3D { Scale = Vector3.Zero };   // closed until the wisp reaches it
            AddChild(node);
            node.GlobalPosition = new Vector3(wp.X, y, wp.Z);
            node.Rotation = new Vector3(0f, GD.Randf() * Mathf.Tau, 0f);
            if (GD.Randf() < 0.55f) BuildFlower(node, stemMat, petalMat, heartMat);
            else BuildToadstool(node, stemMat, capMat, heartMat);
            _sprouts.Add(new Sprout { Node = node, F = f, State = 0 });
        }
    }

    private static void BuildFlower(Node3D root, Material stem, Material petal, Material heart)
    {
        float h = 0.5f + GD.Randf() * 0.45f;
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.035f, BottomRadius = 0.065f, Height = h, RadialSegments = 6, Rings = 1 },
            MaterialOverride = stem,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new Vector3(0f, h * 0.5f, 0f),
        });
        int petals = 4 + (GD.Randf() < 0.4f ? 1 : 0);
        for (int i = 0; i < petals; i++)
        {
            var arm = new Node3D { Position = new Vector3(0f, h, 0f), RotationDegrees = new Vector3(0f, i * (360f / petals), 0f) };
            var mi = new MeshInstance3D
            {
                Mesh = Vis.Quad(new Vector2(0.30f, 0.44f)),
                MaterialOverride = petal,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3(0f, 0.02f, 0.21f),
                RotationDegrees = new Vector3(-58f, 0f, 0f),   // open outward and up, root at the stem's crown
            };
            arm.AddChild(mi);
            root.AddChild(arm);
        }
        root.AddChild(new MeshInstance3D
        {
            Mesh = Vis.Quad(new Vector2(0.24f, 0.24f)),
            MaterialOverride = heart,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new Vector3(0f, h + 0.05f, 0f),
        });
    }

    private static void BuildToadstool(Node3D root, Material stem, Material cap, Material heart)
    {
        float h = 0.28f + GD.Randf() * 0.3f;
        float r = 0.2f + GD.Randf() * 0.16f;
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.055f, BottomRadius = 0.08f, Height = h, RadialSegments = 7, Rings = 1 },
            MaterialOverride = stem,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new Vector3(0f, h * 0.5f, 0f),
        });
        root.AddChild(new MeshInstance3D
        {
            // A real dome, not a squashed ball: IsHemisphere gives the cap an underside the gill-glow can sit in.
            Mesh = new SphereMesh { Radius = r, Height = r * 2f, IsHemisphere = true, RadialSegments = 14, Rings = 6 },
            MaterialOverride = cap,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new Vector3(0f, h, 0f),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = Vis.Quad(new Vector2(r * 1.5f, r * 1.5f)),
            MaterialOverride = heart,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new Vector3(0f, h * 0.85f, 0f),   // the light pooling under the cap
        });
    }

    // LAYERS 4-6 — the wisp itself. Authored star billboards, an escort, a drip and a light. No glowing sphere:
    // VISUAL_DIRECTION.md rules that out by name, and a sphere has no orientation, so a drifting one and a still one
    // look identical.
    private void BuildWisp(Color col)
    {
        _wisp = new Node3D();
        AddChild(_wisp);

        // The HALO — big, slow, dim, many-pointed. This is the falloff, and it is made of SHAPE rather than a
        // nested emissive shell faking one (the mistake FaeSkip's header records).
        var halo = new ShaderMaterial { Shader = StarShader() };
        halo.SetShaderParameter("tint", col);
        halo.SetShaderParameter("core_tint", col.Lerp(Colors.White, 0.35f));
        halo.SetShaderParameter("points", 9f);
        halo.SetShaderParameter("spin", -0.35f);
        halo.SetShaderParameter("gain", 0.55f);
        halo.SetShaderParameter("irid", 0.5f);
        halo.SetShaderParameter("sparkle", 0f);
        halo.SetShaderParameter("quality", 1f);
        halo.RenderPriority = 5;
        _wisp.AddChild(new MeshInstance3D
        {
            Mesh = Vis.Quad(new Vector2(2.6f, 2.6f)),
            MaterialOverride = halo,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        // The LANTERN — small, hot, fast. Counter-spinning against the halo so the pair never reads as one sprite.
        var hub = new ShaderMaterial { Shader = StarShader() };
        hub.SetShaderParameter("tint", col);
        hub.SetShaderParameter("core_tint", col.Lerp(Colors.White, 0.85f));
        hub.SetShaderParameter("points", 5f);
        hub.SetShaderParameter("spin", 1.1f);
        hub.SetShaderParameter("gain", 1.55f);
        hub.SetShaderParameter("irid", 0.65f);
        hub.SetShaderParameter("sparkle", 1f);
        hub.SetShaderParameter("quality", 1f);
        hub.RenderPriority = 7;
        _wisp.AddChild(new MeshInstance3D
        {
            Mesh = Vis.Quad(new Vector2(1.15f, 1.15f)),
            MaterialOverride = hub,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        // The ESCORT — three smaller wisps lagging on a bobbing orbit. A will-o'-the-wisp is never alone, and the
        // orbit is what sells "leading you" instead of "flying past you".
        _escort = new Node3D();
        AddChild(_escort);
        var esc = new ShaderMaterial { Shader = StarShader() };
        esc.SetShaderParameter("tint", col);
        esc.SetShaderParameter("core_tint", col.Lerp(Colors.White, 0.7f));
        esc.SetShaderParameter("points", 4f);
        esc.SetShaderParameter("spin", -1.9f);
        esc.SetShaderParameter("gain", 0.95f);
        esc.SetShaderParameter("irid", 0.75f);
        esc.SetShaderParameter("sparkle", 1f);
        esc.SetShaderParameter("quality", 1f);
        esc.RenderPriority = 6;
        for (int i = 0; i < 3; i++)
        {
            float a = i / 3f * Mathf.Tau;
            _escort.AddChild(new MeshInstance3D
            {
                Mesh = Vis.Quad(new Vector2(0.45f, 0.45f)),
                MaterialOverride = esc,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3(Mathf.Cos(a) * 1.05f, 0f, Mathf.Sin(a) * 1.05f),
            });
        }

        // The DRIP — motes falling out of the wisp onto the ground. The road is visibly being MADE of them, which is
        // the causal beat the ability needs: light falls, road appears.
        var drip = Fx.Trail(col, 0.17f, 16, 0.75f, -4.2f);   // negative rise = they fall
        if (drip.ProcessMaterial is ParticleProcessMaterial dm)
        {
            dm.Spread = 34f;
            dm.InitialVelocityMin = 0.1f;
            dm.InitialVelocityMax = 0.9f;
        }
        _wisp.AddChild(drip);
        _wisp.AddChild(Fx.Trail(col, 0.30f, 24, 0.6f, 0.55f));
        _light = new OmniLight3D { LightColor = col, LightEnergy = 1.9f, OmniRange = 9f };
        _wisp.AddChild(_light);
        VfxPlay.Attach("fx_wisproad", _wisp, col, HalfW * 2f);
    }

    // ================= runtime =================

    public override void _Process(double delta)
    {
        var g = Game.I;
        if (g == null || !g.SimActive) return;
        float dt = (float)delta;
        _life += dt;

        _head = Mathf.Clamp(_life / Mathf.Max(0.1f, MoteLife), 0f, 1f);
        // The tail is simply the head delayed by RoadDur — the wisp lays at a constant rate, so every stretch is
        // reclaimed exactly RoadDur after it was laid, and the road retracts at the speed it was drawn.
        _tail = Mathf.Clamp((_life - RoadDur) / Mathf.Max(0.1f, MoteLife), 0f, 1f);
        if (_tail >= 1f) { QueueFree(); return; }
        Sync();

        if (_head < 1f)
        {
            Vector3 at = Along(_head);
            var lift = new Vector3(0f, 0.95f + Mathf.Sin(_life * 4.2f) * 0.18f, 0f);
            _wisp.GlobalPosition = at + lift;
            // The escort lags a beat behind and rides a little lower, so the pair reads as a leader and a tail
            // rather than one rigid constellation.
            _escort.GlobalPosition = Along(Mathf.Max(0f, _head - 0.035f)) + lift * 0.82f;
            _escort.Rotation = new Vector3(0f, _life * 1.5f, 0f);
            _escort.Scale = Vector3.One * (0.9f + Mathf.Sin(_life * 3.1f) * 0.12f);
            if (_light != null) _light.LightEnergy = 1.8f + Mathf.Sin(_life * 6f) * 0.35f;
            _spark -= dt;
            // Fx.Sparks rents from a SHARED pool — throttled for the same reason FaeSkip throttles its own, so a
            // road in flight cannot starve every impact effect in the scene.
            if (_spark <= 0f) { _spark = 0.14f; Fx.Sparks(_wisp.GlobalPosition, Col, 0.13f, 4, 2.6f); }
            if (!Remote) MoteTouch(at);
        }
        else SpendWisp();

        TickEmitters();
        TickSprouts();

        // ---- the buff. Runs on EVERY machine, real or ghost: this one is about the local player. ----
        BuffLocals();

        if (Remote) return;

        // ---- (EVO Trooping Ground) the road itself curses whoever lingers on it ----
        if (RoadWild > 0f)
        {
            _sweepT -= dt;
            if (_sweepT <= 0f) { _sweepT = SweepTick; SweepRoad(); }
        }
    }

    // The wisp reaches the far end and is gone — it led you somewhere and left, which is the whole folk image. It is
    // NOT freed outright on the frame it arrives: that would cut two trails and a drip mid-stream and read as a pop.
    // Emission stops, the stars collapse, and the node goes a beat later once the last motes have drifted out.
    private void SpendWisp()
    {
        if (_wisp == null || !GodotObject.IsInstanceValid(_wisp)) return;
        Vector3 at = _wisp.GlobalPosition;
        foreach (var c in _wisp.GetChildren()) if (c is GpuParticles3D gp) gp.Emitting = false;
        if (_light != null && GodotObject.IsInstanceValid(_light)) _light.LightEnergy = 0f;

        var w = _wisp; var e = _escort;
        _wisp = null; _escort = null; _light = null;
        var tw = w.CreateTween();
        tw.TweenProperty(w, "scale", Vector3.Zero, 0.45f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.In);
        tw.TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(w)) w.QueueFree(); }));
        if (e != null && GodotObject.IsInstanceValid(e))
        {
            var et = e.CreateTween();
            et.TweenProperty(e, "scale", Vector3.Zero, 0.3f);
            et.TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(e)) e.QueueFree(); }));
        }
        Fx.Sparks(at, Col, 0.22f, 10, 4.2f);
        Fx.Sparks(at, Col.Lerp(Colors.White, 0.6f), 0.13f, 6, 6f);
    }

    private void Sync()
    {
        _roadMat?.SetShaderParameter("head", _head);
        _roadMat?.SetShaderParameter("tail", _tail);
        _coreMat?.SetShaderParameter("head", _head);
        _coreMat?.SetShaderParameter("tail", _tail);
    }

    // Each emitter runs only while its own stretch of road is live. Toggling `Emitting` (rather than freeing) keeps
    // the already-airborne motes drifting out naturally as the tail passes under them.
    private void TickEmitters()
    {
        for (int i = 0; i < _emitters.Count; i++)
        {
            var p = _emitters[i];
            if (p == null || !GodotObject.IsInstanceValid(p)) continue;
            var s = _emitSpan[i];
            bool live = _head > s.X && _tail < s.Y;
            if (p.Emitting != live) p.Emitting = live;
        }
    }

    // Each sprout opens when the wisp reaches it and closes when the tail takes it back. Tweened rather than driven
    // per frame: there are ten of them, they each animate once in each direction, and a Back ease is what gives the
    // opening its pop. They are NOT freed on close — the road may still be freed first, and the tween owns them.
    private void TickSprouts()
    {
        for (int i = 0; i < _sprouts.Count; i++)
        {
            var s = _sprouts[i];
            if (s.Node == null || !GodotObject.IsInstanceValid(s.Node)) continue;
            if (s.State == 0 && _head >= s.F)
            {
                s.State = 1; _sprouts[i] = s;
                var tw = s.Node.CreateTween();
                tw.TweenProperty(s.Node, "scale", Vector3.One, 0.34f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
                Fx.Sparks(s.Node.GlobalPosition + new Vector3(0f, 0.2f, 0f), Col, 0.10f, 4, 2f);
            }
            else if (s.State == 1 && _tail >= s.F)
            {
                s.State = 2; _sprouts[i] = s;
                var tw = s.Node.CreateTween();
                tw.TweenProperty(s.Node, "scale", Vector3.Zero, 0.45f).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.In);
            }
        }
    }

    // ================= effects =================

    // Faerie-Led. Granted for `Linger` seconds and re-granted every frame you are on the road, so stepping off
    // fades it out instead of cutting it — which is what lets a corner, a jump or a dodge keep the buff.
    private void BuffLocals()
    {
        var g = Game.I;
        var p = g?.Player;
        if (p != null && GodotObject.IsInstanceValid(p) && !p.Downed && OnRoad(p.GlobalPosition, 0.6f))
        {
            p.GrantHaste(Haste, Linger);
            p.GrantResistBonus(Resist, Linger);
        }
        if (Remote || Caster == null || !GodotObject.IsInstanceValid(Caster)) return;
        // Minions travel with their witch, so they ride the road too — same reason the Dance hastes them.
        foreach (var t in Caster.Ents.ToArray())
        {
            if (t == null || !GodotObject.IsInstanceValid(t)) continue;
            if (OnRoad(t.GlobalPosition, 0.5f)) t.GrantHaste(Haste, Linger);
        }
    }

    // The wisp's own touch: a tithe of max health, plus a roll on the wild table. Each foe once.
    private void MoteTouch(Vector3 at)
    {
        var g = Game.I;
        if (g == null || Caster == null || !GodotObject.IsInstanceValid(Caster)) return;
        // HalfW ARRIVES ALREADY SCALED by SpellArea (Player.FinWispRoad does it once, because the mesh and OnRoad
        // both need the real width). Re-applying it here is the double-apply the stat-scaling convention warns about.
        float reach = HalfW * MoteReachMul;
        // SNAPSHOT. HurtCredit below can KILL, and a kill removes the foe from Game.Enemies inside this loop —
        // "Collection was modified; enumeration operation may not execute", thrown out of _Process, which takes the
        // whole node down mid-cast. The Ents loop above already guards itself the same way.
        foreach (var e in g.Enemies.ToArray())
        {
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e) || _touched.Contains(e)) continue;
            float dx = e.GlobalPosition.X - at.X, dz = e.GlobalPosition.Z - at.Z;
            float rr = reach + e.Radius;
            if (dx * dx + dz * dz > rr * rr) continue;
            if (Mathf.Abs(e.GlobalPosition.Y - at.Y) > HeightPad + e.Radius) continue;
            _touched.Add(e);

            // %MAX HP, boss-capped the way Heartbloom caps its own tick. The point of a fraction is that it is nearly
            // nothing against fodder and real against elites: the road gets teeth without trivialising the horde.
            // TWO HALVES on purpose. The flat part rides Atk/combo like every other ability, so damage cards are not
            // dead on this finisher; the tithe is a fraction of max health, which is nearly nothing on fodder and
            // real on elites. Boss-capped the way Heartbloom caps its own tick, so neither half deletes a phase.
            float dmg = Dmg + e.MaxHp * (e.IsBoss ? BossTithe : Tithe);
            Game.HurtCredit(e, dmg, DamageType.Fae, Caster, true);
            DbgTouched++;
            // OnHitDirect runs even on a KILL — it is what carries combo, weave and the kill itself back to the
            // caster (every other Fae source calls it unconditionally). Only the curse is gated on the foe surviving,
            // since there is nothing left to curse.
            Caster.OnHitDirect(e, e.Dead, dmg, DamageType.Fae);
            // The enemy-heal roll is IN. It is the downside that makes Wild Magic a gamble rather than a free buff,
            // so no ability opts out of it — only the Wyrd legendary, which the player pays for.
            if (!e.Dead && GD.Randf() < MoteWild) { Caster.ApplyWildMagic(e, noHeal: Caster.Wyrd); DbgWild++; }
            // the authored fae impact (mark + burst), not a bare spark pop
            g.FaeImpact(e.GlobalPosition + new Vector3(0f, e.Radius * 0.7f, 0f), Vector3.Up, 0.8f, false);
        }
    }

    // (EVO Trooping Ground) Every foe that touches the road rolls IMMEDIATELY, then again every StandPeriod it stays
    // on. Entry matters more than dwell: the road is a ~3u ribbon and foes CROSS it chasing you, so a pure interval
    // timer would let most of them touch it and never roll at all, and the evolution would read as broken.
    // An entry is never dropped when a foe steps off, so a foe skirting the edge cannot flicker in and out for free
    // rolls — re-entering only rolls once its period has actually elapsed.
    private void SweepRoad()
    {
        var g = Game.I;
        if (g == null || Caster == null || !GodotObject.IsInstanceValid(Caster)) return;
        _stale.Clear();
        foreach (var kv in _nextRoll) if (kv.Key == null || kv.Key.Dead || !GodotObject.IsInstanceValid(kv.Key)) _stale.Add(kv.Key);
        for (int i = 0; i < _stale.Count; i++) _nextRoll.Remove(_stale[i]);
        _stale.Clear();

        int rolled = 0;
        // Snapshot for the same reason as MoteTouch: ApplyWildMagic can kill, and a kill mutates Game.Enemies.
        foreach (var e in g.Enemies.ToArray())
        {
            if (rolled >= MaxRollTargets) break;   // fan-out budget
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            if (!OnRoad(e.GlobalPosition, e.Radius)) continue;
            if (_nextRoll.TryGetValue(e, out float next) && _life < next) continue;
            _nextRoll[e] = _life + StandPeriod;
            rolled++;
            if (GD.Randf() >= RoadWild) continue;
            Caster.ApplyWildMagic(e, noHeal: Caster.Wyrd);
            DbgRoadRolls++;
            g.FaeImpact(e.GlobalPosition + new Vector3(0f, e.Radius * 0.6f, 0f), Vector3.Up, 0.55f, false);
        }
    }

    // ================= geometry =================

    public Vector3 Along(float f)
    {
        if (Pts == null || Pts.Length == 0) return GlobalPosition;
        if (Pts.Length == 1 || _total < 0.01f) return Pts[0];
        float d = Mathf.Clamp(f, 0f, 1f) * _total;
        for (int i = 1; i < Pts.Length; i++)
        {
            if (d > _cum[i]) continue;
            float seg = _cum[i] - _cum[i - 1];
            float u = seg > 0.001f ? (d - _cum[i - 1]) / seg : 0f;
            return Pts[i - 1].Lerp(Pts[i], u);
        }
        return Pts[Pts.Length - 1];
    }

    // Is `p` on the REVEALED, not-yet-reclaimed stretch of road? Bails on the bounding sphere first — this runs
    // per enemy per sweep, and the polyline walk is the expensive half.
    public bool OnRoad(Vector3 p, float pad)
    {
        if (Pts == null || Pts.Length < 2) return false;
        float bx = p.X - _bCenter.X, bz = p.Z - _bCenter.Z;
        float br = _bRadius + pad;
        if (bx * bx + bz * bz > br * br) return false;

        float lim = HalfW + pad;
        for (int i = 1; i < Pts.Length; i++)
        {
            float f0 = _cum[i - 1] / _total, f1 = _cum[i] / _total;
            if (f1 < _tail || f0 > _head) continue;   // this stretch is either gone or not laid yet
            var a = Pts[i - 1]; var b = Pts[i];
            float ax = b.X - a.X, az = b.Z - a.Z;
            float len2 = ax * ax + az * az;
            float u = len2 > 1e-6f ? Mathf.Clamp(((p.X - a.X) * ax + (p.Z - a.Z) * az) / len2, 0f, 1f) : 0f;
            float cx = a.X + ax * u, cz = a.Z + az * u;
            float dx = p.X - cx, dz = p.Z - cz;
            if (dx * dx + dz * dz > lim * lim) continue;
            if (Mathf.Abs(p.Y - Mathf.Lerp(a.Y, b.Y, u)) > HeightPad + pad) continue;
            return true;
        }
        return false;
    }
}
