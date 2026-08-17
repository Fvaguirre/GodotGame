using Godot;

// HarvestMoon.cs — HARVEST MOON, the Lunar witch's reaping crescent. Replaces the retired Crescendo in her kit.
//
// A single flat crescent drifts forward, SLOWLY, cutting through everything in its path. At the end of its reach it
// stops and begins to orbit that spot, scything anything that wanders in. Two seconds of that and it is gone.
//
// THE RETRIGGER IS THE ABILITY. From the moment it leaves her hand the finisher key stops being "cast" and becomes
// "go" — press it and she BLINKS to the crescent, which drops straight into its orbiting phase around her. So the
// flight time is a decision, not a wait: let it travel and it is a slow zoning tool at range, or cut the flight short
// and it is a gap-closer that lands her inside her own scythe. Where she wants to be fighting in two seconds' time is
// the whole question.
//
// ONE AT A TIME, deliberately. She cannot have two out, and rebuilding the combo while one is alive does not let her
// fire another — the key is bound to the retrigger until this one dies. That is what stops the answer being "spam it".
public partial class HarvestMoon : Node3D
{
    internal static readonly System.Collections.Generic.List<HarvestMoon> All = new();

    // The live scythe belonging to `p`, or null. This is what makes the finisher key a retrigger.
    public static HarvestMoon Live(Player p)
    {
        for (int i = 0; i < All.Count; i++)
        {
            var h = All[i];
            if (h != null && GodotObject.IsInstanceValid(h) && !h.Remote && h.Src == p && !h._done) return h;
        }
        return null;
    }

    public Player Src;
    public bool Remote = false;      // visual-only copy on peers that did not cast it

    public Vector3 Dir = Vector3.Forward;
    public float Dmg = 30f;          // per cut
    public float MaxDist = 10f;      // how far it drifts before it settles (SpellRange applied by the caster)
    // RADIUS of the settled sphere (base 6u — a 12u ball). It is not a ground field: it has vertical extent and its
    // hit test is a true 3D distance, so a flier or a foe on a ledge inside the ball is cut too.
    // `Rad` exists so the visual code reads as radius throughout; it is deliberately the same number.
    public float Area = 6f;
    private float Rad => Area;
    public float Linger = 2f;        // …and for how long (SpellDur applied by the caster)
    public float SlowMul = 0.55f;    // what it does to everything it cuts
    public float SlowDur = 2.5f;
    public bool ReaperPull = false;  // (EVO) the orbit drags what it cuts toward the centre
    public bool TwoMoons = false;    // (EVO) when the orbit ends it flies back to her, cutting again

    public bool Orbiting => _phase != Phase.Flight;   // (HARNESS)
    public int Cuts => _cuts;
    public bool Retriggered => _retriggered;

    private enum Phase { Flight, Orbit, Return }
    private Phase _phase = Phase.Flight;
    private float _travelled = 0f, _orbitT = 0f, _spin = 0f, _cutTick = 0f;
    private bool _done = false, _retriggered = false;
    private int _cuts = 0;
    private Vector3 _centre;
    private Node3D _blade, _lines;
    private float _ghostT = 0f;
    private readonly System.Collections.Generic.List<(MeshInstance3D node, StandardMaterial3D mat, float t)> _ghosts = new();
    private const float Speed = 7f;        // SLOW on purpose — you are meant to be able to outrun your own scythe
    private const float ReturnSpeed = 16f;
    // ~7 revolutions a second. Past roughly one revolution per two frames the wagon-wheel effect takes over and MORE
    // rotation reads as LESS, so this is about the ceiling at which the rate itself still helps. Everything above this
    // speed has to be sold by the smear, the speed lines and the ghost trail — not by spinning harder.
    private const float SpinRate = 46f;
    private const float CutTick = 0.35f;   // how often the orbiting blade re-cuts what is standing in it
    // Everything it has already cut THIS phase. Cleared when it settles, so a foe carried from the flight into the
    // orbit still takes the orbit's cuts — otherwise walking in front of it made you immune to the whole ability.
    private readonly System.Collections.Generic.HashSet<ulong> _cut = new();

    public override void _Ready()
    {
        All.Add(this);
        _centre = GlobalPosition;
        BuildBlade();
        if (!Remote) Game.I?.Sfx?.Cast(DamageType.Lunar);
    }

    public override void _ExitTree()
    {
        All.Remove(this);
        // ghosts live in the world, not under this node, so they have to be reaped explicitly
        foreach (var (node, _, _) in _ghosts) if (GodotObject.IsInstanceValid(node)) node.QueueFree();
        _ghosts.Clear();
    }

    // A FLAT, LAYERED CRESCENT. The kit's existing crescents are a chain of plain emissive spheres, which is why they
    // read as beads on a wire. This is built the way Cortège's orb and Spellblade's blade are: the same arc drawn
    // three times at different scales, each wearing the tornado pack's swirl material panning its own way, with a
    // value range from near-BLACK through moonlight to WHITE. See docs/ai/architecture/vfx-pack-remap.md.
    private void BuildBlade()
    {
        _blade = new Node3D();
        AddChild(_blade);
        var col = DamageTypes.Col(DamageType.Lunar);

        // `slab` is REAL geometric thickness now. Scaling a zero-thickness sheet on Y did nothing, which is why the
        // blade looked like a decal; a slim slab gives it an edge and a little 3D-ness without making it a wedge.
        void Arc(Material mat, float radius, float width, float slab, float sweep, int seg)
        {
            _blade.AddChild(new MeshInstance3D {
                Mesh = Ribbon(radius, width, sweep, seg, 0.65f, slab),
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }

        // LUNAR WHITE DOMINANT, BLACK FOR CONTRAST.
        //
        // The previous pass built the blade out of saturated indigo to solve a real problem — a near-white element
        // colour has no contrast against a bright world and washes out. But indigo IS a colour, and a blade made of it
        // reads as arcane, not lunar. Black is the better answer: it gives the same contrast and silhouette without
        // adding a competing hue, so the moonlight stays the only colour on the thing.
        //
        // So the stack is: a black shape, black churn eating gaps into it, and LUNAR WHITE over the top as the body.
        var moon = DamageTypes.Col(DamageType.Lunar);        // (0.91, 0.89, 1.00) — the damage colour itself
        var stone = new Color(0.55f, 0.56f, 0.68f);          // moonstone: the mid tone that keeps white from flattening

        // 1. SILHOUETTE — near-black and NEUTRAL (not blue). Opaque, so the crescent has a shape in any lighting.
        Arc(Vis.PackSwirl(
                Vis.SwirlRamp((0.10f, new Color(0.010f, 0.010f, 0.014f)), (0.80f, new Color(0.09f, 0.09f, 0.11f))),
                1.0f, new Vector2(-0.35f, 0.5f), new Vector2(1.1f, 1.5f), solid: 0.95f, thresh: 0.06f, prio: 1),
            3.25f, 0.80f, 0.26f, 2.5f, 34);

        // 2. MOONLIGHT BODY — the dominant read. Moonstone climbing to the Lunar colour and on to white.
        Arc(Vis.PackSwirl(
                Vis.SwirlRamp((0.10f, stone), (0.58f, moon), (0.96f, Colors.White)),
                1.6f, new Vector2(0.45f, -1.1f), new Vector2(1.8f, 2.4f), solid: 0.86f, thresh: 0.14f, prio: 2),
            3.18f, 0.70f, 0.19f, 2.5f, 34);

        // 3. BLACK CHURN — the layer that makes it move. Black over the moonlight, heavily scissored, so dark gaps
        //    crawl across the white face instead of the white being a flat sheet.
        Arc(Vis.PackSwirl(
                Vis.SwirlRamp((0.10f, new Color(0.005f, 0.005f, 0.010f)), (0.70f, new Color(0.16f, 0.16f, 0.20f))),
                1.0f, new Vector2(-0.62f, 1.35f), new Vector2(2.4f, 3.0f), solid: 0.00f, thresh: 0.46f, prio: 3),
            3.16f, 0.66f, 0.17f, 2.5f, 34);

        // 4. EDGE — a hot white line along the cutting edge.
        Arc(Vis.PackSwirl(
                Vis.SwirlRamp((0.55f, moon), (0.99f, Colors.White)),
                1.7f, new Vector2(-0.9f, -2.4f), new Vector2(3.2f, 4.0f), solid: 0.00f, thresh: 0.56f, prio: 4),
            3.12f, 0.34f, 0.11f, 2.4f, 34);

        // ---- (2) THE CIRCULAR SMEAR ARC — the motion blur ----
        // 3D has no CanvasItem blend mode, so the equivalent of your Add/Premultiply choice is a StandardMaterial3D
        // with BlendMode = Add, unshaded and depth-write off. Additive is right HERE (unlike the orb, where stacking
        // additive layers clipped to white) because there are only two of these and they are faint: they are meant to
        // read as light, not as a surface. Full rings, sized just proud of the blade, so they trace the disc it carves.
        Material SmearMat(float alpha)
        {
            var m = new StandardMaterial3D {
                AlbedoColor = new Color(0.80f, 0.82f, 0.95f, alpha),
                EmissionEnabled = true, Emission = new Color(0.72f, 0.74f, 0.92f), EmissionEnergyMultiplier = 1.7f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                DisableReceiveShadows = true,
            };
            m.RenderPriority = 5;
            return m;
        }
        _blade.AddChild(new MeshInstance3D {   // just wider than the core, so it haloes the tip's path
            Mesh = Ribbon(3.44f, 0.14f, Mathf.Tau, 64, taperPow: 0f, thick: 0.03f),
            MaterialOverride = SmearMat(0.16f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        _blade.AddChild(new MeshInstance3D {
            Mesh = Ribbon(2.95f, 0.20f, Mathf.Tau, 64, taperPow: 0f, thick: 0.02f),
            MaterialOverride = SmearMat(0.10f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });

        // ---- (3) SPINNING & JITTERING SPEED LINES ----
        // Their own node, turning at a rate that is deliberately NOT a multiple of the blade's — if it were, the lines
        // would lock to the blade and the whole thing would look like one rigid object again. The swirl noise is
        // stretched hard around the circumference (Scale_XY ~20x1) so the churn becomes fine TANGENTIAL streaks, which
        // is the closest 3D gets to your tapered-line PNG. _Process adds the per-frame jitter.
        _lines = new Node3D();
        _blade.AddChild(_lines);
        void Lines(float radius, float width, float pan, float scaleU, float thr, int prio)
        {
            _lines.AddChild(new MeshInstance3D {
                Mesh = Ribbon(radius, width, Mathf.Tau, 72, taperPow: 0f, thick: 0.02f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = Vis.PackSwirl(
                    Vis.SwirlRamp((0.30f, new Color(0.58f, 0.60f, 0.74f)), (0.99f, Colors.White)),
                    2.1f, new Vector2(pan, 0.04f), new Vector2(scaleU, 1.0f),
                    solid: 0.05f, thresh: thr, prio: prio) });
        }
        Lines(3.70f, 0.16f, -14f, 30f, 0.54f, 6);   // outermost, fastest streaks
        Lines(2.72f, 0.22f, -9f, 22f, 0.58f, 6);

        if (Game.DynLightRoom)
        {
            Game.DynLightAdd(); _lit = true;
            AddChild(new OmniLight3D { OmniRange = 7f, LightColor = col, LightEnergy = 1.5f });
        }
    }
    private bool _lit = false;

    // A GENERATED RIBBON, not a chain of spheres. Every crescent in the kit was built by threading overlapped balls
    // along an arc, which is exactly why they read as beads on a wire — at any size the scalloping shows, and no
    // amount of densifying removes it because the silhouette really is a row of circles.
    //
    // This builds the blade as one continuous triangle strip: an outer edge on the arc, an inner edge pulled toward
    // the centre by a width that tapers to ZERO at both horns, so the crescent comes to a real point at each tip.
    //
    // UVs MATTER MORE THAN THE GEOMETRY HERE. The pack-swirl material is pure UV-space, so laying V along the arc and
    // U across the width makes the churn flow ALONG the blade and band across its thickness — the shader gets a
    // coordinate frame that means something, which a sphere chain could never give it.
    private static readonly System.Collections.Generic.Dictionary<int, ArrayMesh> _ribbons = new();
    private static ArrayMesh Ribbon(float radius, float width, float sweep, int seg, float taperPow = 0.65f, float thick = 0f)
    {
        int key = Mathf.RoundToInt(radius * 100f) * 7919 + Mathf.RoundToInt(width * 100f) * 131
                + Mathf.RoundToInt(sweep * 100f) * 17 + seg * 31 + Mathf.RoundToInt(taperPow * 100f)
                + Mathf.RoundToInt(thick * 1000f) * 3;
        if (_ribbons.TryGetValue(key, out var cached)) return cached;

        // A SLAB, NOT A SHEET. The first ribbon was a single triangle strip — a surface with literally zero thickness,
        // which is why the blade read as "incredibly thin" no matter what Scale.Y was set to (scaling a flat sheet on
        // its own normal does nothing). With `thick` > 0 this emits a top face, a bottom face and both side walls, so
        // the crescent is a real solid with an edge you can catch the light on.
        var verts = new System.Collections.Generic.List<Vector3>();
        var uvs = new System.Collections.Generic.List<Vector2>();
        var norms = new System.Collections.Generic.List<Vector3>();
        var idx = new System.Collections.Generic.List<int>();
        float centreZ = radius * 0.72f;
        float hz = thick * 0.5f;

        void Strip(System.Func<int, Vector3> outer, System.Func<int, Vector3> inner, Vector3 n, bool flip)
        {
            int b0 = verts.Count;
            for (int i = 0; i < seg; i++)
            {
                float t = i / (float)(seg - 1);
                verts.Add(outer(i)); uvs.Add(new Vector2(0f, t)); norms.Add(n);
                verts.Add(inner(i)); uvs.Add(new Vector2(1f, t)); norms.Add(n);
            }
            for (int i = 0; i < seg - 1; i++)
            {
                int q = b0 + i * 2;
                if (flip) { idx.Add(q); idx.Add(q + 2); idx.Add(q + 1); idx.Add(q + 1); idx.Add(q + 2); idx.Add(q + 3); }
                else      { idx.Add(q); idx.Add(q + 1); idx.Add(q + 2); idx.Add(q + 1); idx.Add(q + 3); idx.Add(q + 2); }
            }
        }

        Vector3 Dir(int i)
        {
            float t = i / (float)(seg - 1);
            float ang = (t - 0.5f) * sweep;
            return new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang));
        }
        float W(int i)
        {
            float t = i / (float)(seg - 1);
            // taperPow 0 = a FULL RING of constant width (the smear/speed-line layers); otherwise a tapered crescent.
            return taperPow <= 0.001f ? width : width * Mathf.Pow(Mathf.Sin(t * Mathf.Pi), taperPow);
        }
        Vector3 Out(int i, float y) => Dir(i) * radius - new Vector3(0f, -y, centreZ);
        Vector3 In(int i, float y) => Dir(i) * (radius - W(i)) - new Vector3(0f, -y, centreZ);

        if (thick <= 0.0001f) { Strip(i => Out(i, 0f), i => In(i, 0f), Vector3.Up, false); }
        else
        {
            Strip(i => Out(i, hz), i => In(i, hz), Vector3.Up, false);       // top
            Strip(i => Out(i, -hz), i => In(i, -hz), Vector3.Down, true);    // bottom
            Strip(i => Out(i, hz), i => Out(i, -hz), Vector3.Up, true);      // outer wall — the cutting edge
            Strip(i => In(i, hz), i => In(i, -hz), Vector3.Up, false);       // inner wall
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = norms.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        var m = new ArrayMesh();
        m.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        _ribbons[key] = m;   // shared: the storm builds several blades from the same handful of shapes
        return m;
    }

    // THE SETTLED STATE IS A STORM, not one blade going round in circles. A single crescent orbiting a point reads as
    // a spinning prop and only ever threatens one arc of the circle at a time; the design calls for churning energy
    // filling the area and cutting in EVERY direction, which is what this builds: a nest of ribbons on different
    // planes turning at different rates and directions, over two counter-rotating discs of churn.
    private Node3D _storm;
    private readonly System.Collections.Generic.List<(Node3D node, Vector3 axis, float rate)> _churn = new();
    private void BuildStorm()
    {
        if (_storm != null) return;
        _storm = new Node3D();
        AddChild(_storm);
        // A BALL OF CHURN, not a pancake. The zone is a sphere of `Area` DIAMETER, so the effect has to occupy a
        // volume: shells that wrap it, and blades on planes tilted every which way so it cuts in all directions
        // including above and below her. Raised so the sphere sits ON the ground rather than half-buried.
        _storm.Position = new Vector3(0f, Rad * 0.55f, 0f);
        var col = DamageTypes.Col(DamageType.Lunar);
        var stone2 = new Color(0.55f, 0.56f, 0.68f);

        // Same palette as the blade: a black shell for contrast, moonlight shells over it, black churn on top. No
        // indigo — it was reading as arcane on the ball for exactly the same reason it did on the blade.
        void Shell(float rad, Vector3 axis, float rate, GradientTexture1D ramp, float inten, Vector2 sp, Vector2 sc, float solid, float thr, int prio)
        {
            var pivot = new Node3D();
            _storm.AddChild(pivot);
            pivot.AddChild(new MeshInstance3D {
                Mesh = Vis.Sphere(rad, rad * 2f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = Vis.PackSwirl(ramp, inten, sp, sc, solid, thr, prio) });
            _churn.Add((pivot, axis.Normalized(), rate));
        }
        // black outer shell — the ball's dark edge
        Shell(Rad * 0.98f, new Vector3(0.2f, 1f, 0.1f), -1.7f,
              Vis.SwirlRamp((0.10f, new Color(0.008f, 0.008f, 0.012f)), (0.78f, new Color(0.10f, 0.10f, 0.13f))),
              1.0f, new Vector2(0.7f, -0.3f), new Vector2(1.4f, 1.8f), 0.10f, 0.48f, 1);
        // MOONLIGHT — the dominant body of the sphere
        Shell(Rad * 0.80f, new Vector3(1f, 0.3f, -0.4f), 2.6f,
              Vis.SwirlRamp((0.12f, stone2), (0.60f, col), (0.96f, Colors.White)),
              1.6f, new Vector2(-1.9f, 0.4f), new Vector2(2.2f, 1.6f), 0.30f, 0.30f, 2);
        Shell(Rad * 0.58f, new Vector3(0.6f, 1f, 0.2f), 3.1f,
              Vis.SwirlRamp((0.14f, stone2), (0.62f, col), (0.98f, Colors.White)),
              1.5f, new Vector2(-1.3f, 0.7f), new Vector2(1.9f, 1.5f), 0.22f, 0.34f, 3);
        // black churn ON TOP — dark gaps tumbling through the moonlight
        Shell(Rad * 0.70f, new Vector3(-0.3f, 1f, 0.6f), -3.8f,
              Vis.SwirlRamp((0.10f, new Color(0.004f, 0.004f, 0.008f)), (0.72f, new Color(0.15f, 0.15f, 0.19f))),
              1.0f, new Vector2(2.6f, -0.8f), new Vector2(3.4f, 2.2f), 0.00f, 0.44f, 4);

        // BLADES on tilted planes — this is what makes it cut in every direction rather than sweep one band. They are
        // carried at an offset so they scythe the shell of the ball, and every plane is different so no two ever align.
        var bodyMat = Vis.PackSwirl(
            Vis.SwirlRamp((0.10f, stone2), (0.58f, col), (0.96f, Colors.White)),
            1.7f, new Vector2(0.4f, -1.2f), new Vector2(1.8f, 2.4f), solid: 0.80f, thresh: 0.16f, prio: 5);
        var edgeMat = Vis.PackSwirl(
            Vis.SwirlRamp((0.55f, new Color(0.82f, 0.88f, 1.00f)), (0.99f, Colors.White)),
            1.5f, new Vector2(-1.0f, -2.6f), new Vector2(3.2f, 4.0f), solid: 0.00f, thresh: 0.58f, prio: 6);
        float bladeR = Rad * 0.42f;
        (float tiltX, float tiltZ, float ringMul, float rate, float scale)[] blades = {
            ( 0.00f,  0.00f, 0.62f,  3.2f, 1.00f),
            ( 1.05f,  0.30f, 0.58f, -2.6f, 0.88f),
            (-0.72f, -0.55f, 0.64f,  3.9f, 0.80f),
            ( 1.48f, -0.25f, 0.55f, -3.3f, 0.92f),
            (-1.25f,  0.75f, 0.60f,  2.3f, 0.74f),
            ( 0.55f,  1.35f, 0.57f, -4.1f, 0.68f),
        };
        foreach (var (tx, tz, ringMul, rate, sc) in blades)
        {
            var pivot = new Node3D { Rotation = new Vector3(tx, 0f, tz) };
            _storm.AddChild(pivot);
            float rad = bladeR * sc;
            var carrier = new Node3D { Position = new Vector3(Rad * ringMul, 0f, 0f) };
            pivot.AddChild(carrier);
            carrier.AddChild(new MeshInstance3D { Mesh = Ribbon(rad, rad * 0.34f, 2.5f, 26, 0.65f, rad * 0.10f),
                                                  MaterialOverride = bodyMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            carrier.AddChild(new MeshInstance3D { Mesh = Ribbon(rad * 0.96f, rad * 0.24f, 2.4f, 26, 0.65f, rad * 0.07f),
                                                  MaterialOverride = edgeMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            _churn.Add((pivot, Vector3.Up, rate));
        }
    }

    // GHOSTING / AFTERIMAGE. Not particles: GPUParticles3D cannot readily emit a mesh that matches a live transform
    // each frame, which is what an afterimage IS. A ring buffer of cheap snapshots does it exactly — every `GhostEvery`
    // seconds the blade's current world transform is copied onto a single-mesh stand-in that fades its own alpha to
    // zero and frees itself. Capped, so a long flight cannot accumulate them.
    private const float GhostEvery = 0.045f;   // ~22 a second — dense enough to read as a continuous smear
    private const float GhostLife = 0.28f;
    private const int GhostCap = 14;
    private static ArrayMesh _ghostMesh;
    private void TickGhosts(float dt)
    {
        for (int i = _ghosts.Count - 1; i >= 0; i--)
        {
            var (node, mat, t) = _ghosts[i];
            float nt = t + dt;
            if (nt >= GhostLife || !GodotObject.IsInstanceValid(node)) { if (GodotObject.IsInstanceValid(node)) node.QueueFree(); _ghosts.RemoveAt(i); continue; }
            float k = 1f - nt / GhostLife;
            mat.AlbedoColor = new Color(0.78f, 0.80f, 0.94f, 0.30f * k * k);   // squared: it drops away fast, no smudge
            node.Scale = Vector3.One * (0.82f + 0.18f * k);
            _ghosts[i] = (node, mat, nt);
        }
        if (_phase == Phase.Orbit || _blade == null || !_blade.Visible) return;   // only the TRAVELLING blade ghosts
        _ghostT += dt;
        if (_ghostT < GhostEvery || _ghosts.Count >= GhostCap) return;
        _ghostT = 0f;
        _ghostMesh ??= Ribbon(3.18f, 0.70f, 2.5f, 26, 0.65f, 0.14f);
        var gm = new StandardMaterial3D {
            AlbedoColor = new Color(0.78f, 0.80f, 0.94f, 0.30f),
            EmissionEnabled = true, Emission = new Color(0.70f, 0.72f, 0.90f), EmissionEnergyMultiplier = 1.4f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            DisableReceiveShadows = true,
        };
        gm.RenderPriority = 4;
        var ghost = new MeshInstance3D { Mesh = _ghostMesh, MaterialOverride = gm,
                                         CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        // Parented to the WORLD with the blade's current transform: an afterimage must stay where it was made, not
        // follow the thing that cast it.
        Game.I?.AddChild(ghost);
        ghost.GlobalTransform = _blade.GlobalTransform;
        _ghosts.Add((ghost, gm, 0f));
    }

    // THE RETRIGGER. She blinks to the blade and it settles here and now instead of at the end of its reach.
    public void Retrigger()
    {
        if (_done || _phase != Phase.Flight) return;
        _retriggered = true;
        var g = Game.I;
        if (Src != null && GodotObject.IsInstanceValid(Src))
        {
            // Land her ON it, not inside the ground: the blade rides at chest height, she stands under it.
            var to = new Vector3(GlobalPosition.X, Src.GlobalPosition.Y, GlobalPosition.Z);
            Src.GlobalPosition = to;
            Src.CamKickExternal(0.5f);
            g?.VfxRing(to, DamageTypes.Col(DamageType.Lunar), 3f, 0.35f);
        }
        Settle();
        g?.Sfx?.Impact(DamageType.Lunar);
        if (!Remote) g?.NetMgr?.BroadcastVfx(89, GlobalPosition, Dir, Area, Linger, DamageTypes.Col(DamageType.Lunar));
    }

    private void Settle()
    {
        _phase = Phase.Orbit;
        _centre = GlobalPosition;
        GlobalPosition = _centre;   // it stops travelling; from here the CHURN moves, not the node
        _orbitT = 0f;
        _cut.Clear();   // the storm is a NEW set of cuts — a foe it pierced on the way in is not immune to it
        if (_blade != null) _blade.Visible = false;   // the single crescent becomes the storm
        BuildStorm();
    }

    public override void _Process(double delta)
    {
        var g = Game.I;
        if (g == null || !g.SimActive) return;
        float dt = (float)delta;
        _spin += dt;

        // ---- (3) JITTER: the hand-drawn anime read ----
        // Rotating fast is smooth; ENERGY is not. Every frame the speed-line ring takes a small random rotation kick
        // and a slight scale pulse, so the lines vibrate instead of gliding. Applied per-frame and never accumulated,
        // which is what keeps it a shimmer rather than a drift.
        if (_lines != null && GodotObject.IsInstanceValid(_lines))
        {
            _lines.RotateObjectLocal(Vector3.Up, dt * SpinRate * 0.63f);          // NOT a multiple of the blade's rate
            float jitter = (GD.Randf() - 0.5f) * 0.14f;                            // ±4 degrees
            _lines.Rotation = new Vector3(_lines.Rotation.X, _lines.Rotation.Y + jitter, _lines.Rotation.Z);
            float pulse = 1f + (GD.Randf() - 0.5f) * 0.10f;
            _lines.Scale = new Vector3(pulse, 1f, pulse);
        }
        // ---- (4) GHOST TRAIL: faded copies of the spinning blade, left behind as it travels ----
        TickGhosts(dt);

        switch (_phase)
        {
            case Phase.Flight:
            {
                float step = Speed * dt;
                GlobalPosition += Dir * step;
                _travelled += step;
                _blade.RotateObjectLocal(Vector3.Up, dt * SpinRate);   // a thrown shuriken: fast, about its own flat
                if (!Remote) CutAlong(GlobalPosition, 2.6f, once: true);
                if (_travelled >= MaxDist) Settle();
                break;
            }
            case Phase.Orbit:
            {
                _orbitT += dt;
                // THE ZONE CHURNS. The node stays put and every layer inside it turns on its own axis at its own rate,
                // so blades cross the circle from every direction at once instead of one arc sweeping round.
                GlobalPosition = _centre;
                float wind = 1f + 0.8f * Mathf.Clamp(_orbitT / Mathf.Max(0.01f, Linger), 0f, 1f);   // it winds up as it dies
                foreach (var (node, axis, rate) in _churn)
                    if (GodotObject.IsInstanceValid(node)) node.RotateObjectLocal(axis, dt * rate * wind);
                if (!Remote)
                {
                    _cutTick += dt;
                    if (_cutTick >= CutTick)
                    {
                        _cutTick = 0f;
                        _cut.Clear();                 // everything inside is cuttable again on each sweep
                        CutAlong(_centre, Rad, once: false);
                    }
                }
                if (_orbitT >= Linger)
                {
                    if (TwoMoons && !Remote)
                    {   // (EVO) the storm collapses back into one blade and comes home, cutting all the way
                        _phase = Phase.Return; _cut.Clear();
                        if (_storm != null) { _storm.QueueFree(); _storm = null; _churn.Clear(); }
                        if (_blade != null) _blade.Visible = true;
                    }
                    else Finish();
                }
                break;
            }
            case Phase.Return:
            {
                var home = Src != null && GodotObject.IsInstanceValid(Src) ? Src.GlobalPosition + Vector3.Up * 1.1f : _centre;
                var to = home - GlobalPosition;
                float d = to.Length();
                if (d < 1.2f) { Finish(); break; }
                GlobalPosition += to / Mathf.Max(d, 0.001f) * ReturnSpeed * dt;
                _blade.RotateObjectLocal(Vector3.Up, dt * SpinRate * 1.5f);
                CutAlong(GlobalPosition, 2.6f, once: true);
                break;
            }
        }
    }

    // One sweep of the blade. `once` is the piercing flight, where each foe may only be cut a single time; the orbit
    // clears the set every tick instead, so standing in it keeps costing.
    private void CutAlong(Vector3 at, float reach, bool once)
    {
        var g = Game.I;
        if (g == null) return;
        int n = 0;
        const int Cap = 20;   // budget-capped fan-out, per DEV_HANDOFF — an uncapped sweep is what froze MP before
        foreach (var e in g.Enemies.ToArray())
        {
            if (n >= Cap) break;
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            // SPHERICAL while it is settled — the zone is a ball, so height counts. The flight keeps a flat sweep,
            // because a crescent skimming along at waist height should not cut something stood on a roof above it.
            var d = e.GlobalPosition - at;
            if (once) d.Y = 0f;
            if (d.Length() > reach + e.Radius) continue;
            if (!_cut.Add(e.GetInstanceId())) continue;
            n++; _cuts++;
            bool crit = Src != null && GodotObject.IsInstanceValid(Src) && Src.RollCritPublic();
            float dmg = crit && Src != null ? Dmg * Src.CritMultPublic() : Dmg;
            if (Src != null && GodotObject.IsInstanceValid(Src)) Game.HurtCredit(e, dmg, DamageType.Lunar, Src, true, crit);
            else e.Hurt(dmg, DamageType.Lunar, true, crit);
            e.Slow(SlowDur, SlowMul);
            e.HitFrom(at);
            // (EVO Reaper's Pull) the orbit hauls what it cuts toward the middle, so the circle gathers its own victims
            if (ReaperPull && _phase == Phase.Orbit && !e.Remote)
            {
                var pull = _centre - e.GlobalPosition; pull.Y = 0f;
                float pd = pull.Length();
                if (pd > 0.6f) e.GlobalPosition += pull / pd * Mathf.Min(1.6f, pd * 0.35f);
            }
        }
    }

    private void Finish()
    {
        if (_done) return;
        _done = true;
        var g = Game.I;
        g?.VfxRing(GlobalPosition, DamageTypes.Col(DamageType.Lunar), Rad, 0.4f);
        if (_lit) { Game.DynLightRemove(); _lit = false; }
        QueueFree();
    }
}
