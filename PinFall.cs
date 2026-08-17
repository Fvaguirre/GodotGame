using Godot;

// PinFall.cs — PINCUSHION, the Forsaken's charged-release rain of voodoo pins. Replaces Turncoat.
//
// Giant push pins wink into existence in the sky, spaced radially around the point she struck, then come down at an
// ANGLE — not straight drops — and jab everything standing in the circle.
//
// THE CROWD IS THE MECHANIC. Every foe a pin pierces raises `_pierced`, and the Doom each subsequent jab banks scales
// off that count. One foe in the circle is a poor cast; a packed circle escalates with every landing, so the payoff
// curve is about where you place it, not about how long you hold it.
//
// EACH PIN ROLLS ITS OWN CRIT. Rolling once for the volley makes a 12-pin cast read as one enormous number or one
// enormous disappointment; rolling per pin means a good cast is visibly speckled with crits as it lands.
//
// Host-authoritative, like every other Doom producer: the pins are simulated wherever they were cast and `AddDoom`
// already routes a client's application to the host.
public partial class PinFall : Node3D
{
    internal static readonly System.Collections.Generic.List<PinFall> All = new();   // (HARNESS)

    public Player Src;
    // VISUAL-ONLY COPY on every peer that did not cast it. Mechanics stay on the caster's machine (Enemy.Hurt
    // and AddDoom both route a client's application to the host); this exists so an ally does not watch foes
    // rot from a source they cannot see. A Remote copy applies NOTHING.
    public bool Remote = false;
    public float Radius = 7f;         // the circle they jab
    public float DoomEach = 6f;       // Doom banked per foe per pin, BEFORE the pierce ramp
    public float HitDmg = 4f;         // the jab itself
    public int Pins = 8;
    public float Ramp = 0.14f;        // +14% Doom per foe already pierced
    public float CritMul = 1.8f;
    public bool Snarl = false;        // (EVO) a pierced foe is pinned in place for a moment
    public float SnarlDur = 0f;
    public bool Reckoning = false;    // (EVO) the last pin sets off everything the volley banked

    public int Pierced => _pierced;   // (HARNESS) the ramp is the mechanic, so it has to be observable
    public int Landed => _landed;
    public int Crits => _crits;

    private int _pierced = 0, _landed = 0, _crits = 0;
    private float _t = 0f;
    private const float Stagger = 0.075f;   // between successive pins — a volley, not a single slam
    private const float Fall = 0.42f;       // how long one pin takes to come down
    private const float Height = 22f;       // where they wink in
    private const float Lean = 0.42f;       // how far off vertical they travel (tan of the entry angle)

    private struct Pin { public Node3D Node; public Vector3 From, To; public float T0; public bool Done; }
    private readonly System.Collections.Generic.List<Pin> _pins = new();
    private static Material _shaftMat, _headMat, _headOuterMat;

    public override void _Ready()
    {
        All.Add(this);
        var col = DamageTypes.Col(DamageType.Curse);
        // Built once and shared: a volley is up to ~14 pins and each is two meshes, so per-pin materials would churn
        // a couple of dozen resources on every charged release.
        _shaftMat ??= new StandardMaterial3D {
            AlbedoColor = new Color(0.86f, 0.88f, 0.95f), Metallic = 0.8f, Roughness = 0.25f };   // steel, against the violet head
        // THE HEADS ARE LAYERED, not bare emissive balls. A single unshaded sphere has no light response and no
        // internal variation, so however saturated it is it reads as a plastic bead stuck on a rod — the same flat
        // failure the sword and the orb both had. Two layers is enough here (these are small and there are up to
        // fourteen of them): a LIGHTER core that glows from inside, and a DARKER shell scissored into wisps that
        // crawl over it. The value gap between the two is what gives a 0.3u ball any depth at all.
        _headMat ??= Vis.PackSwirl(   // inner: lighter, near-solid
            Vis.SwirlRamp((0.12f, new Color(0.42f, 0.16f, 0.70f)),
                          (0.60f, new Color(0.86f, 0.52f, 1.00f)),
                          (0.94f, new Color(1.00f, 0.94f, 1.00f))),
            1.7f, new Vector2(0.35f, -0.9f), new Vector2(2.2f, 2.8f),
            solid: 0.82f, thresh: 0.10f, prio: 3);
        _headOuterMat ??= Vis.PackSwirl(   // outer: darker, mostly eaten away
            Vis.SwirlRamp((0.10f, new Color(0.03f, 0.00f, 0.07f)),
                          (0.70f, new Color(0.26f, 0.07f, 0.44f))),
            1.0f, new Vector2(-0.5f, 0.6f), new Vector2(1.4f, 1.8f),
            solid: 0.06f, thresh: 0.44f, prio: 2);

        int n = Mathf.Max(1, Pins);
        for (int i = 0; i < n; i++)
        {
            // RADIAL, not random: the ring of entry points is what makes it read as a deliberate cage of pins closing
            // on the spot rather than as scattered debris. The golden angle keeps successive pins far apart, so the
            // stagger reads as the circle filling in rather than as one arc sweeping round.
            float ang = i * 2.39996f;
            float rr = Radius * Mathf.Sqrt((i + 0.5f) / n);     // even AREA coverage, so the middle is not starved
            var ground = GlobalPosition + new Vector3(Mathf.Cos(ang) * rr, 0f, Mathf.Sin(ang) * rr);
            // …and they come in ANGLED, all leaning the same way, so the volley has a direction instead of looking
            // like a lift of vertical rods.
            var from = ground + new Vector3(Lean * Height * 0.6f, Height, Lean * Height * 0.35f);

            var node = new Node3D();
            AddChild(node);
            // ORIENT ONCE, at build time. LookAtFromPosition works in GLOBAL space (both arguments are world points —
            // the trap that silently teleported other VFX to the origin), so it is called AFTER AddChild and given
            // world coordinates. It leaves the node's -Z pointing down the flight line.
            var dir = (ground - from).Normalized();
            node.LookAtFromPosition(from, from + dir, Vector3.Up);

            // The pin's parts hang off a holder rotated so the mesh's +Y runs along the node's -Z, i.e. point-first
            // down the flight line. RotateX(-90°) is what maps +Y onto -Z.
            var holder = new Node3D();
            node.AddChild(holder);
            holder.RotateX(-Mathf.Pi * 0.5f);
            holder.AddChild(new MeshInstance3D {
                Mesh = Vis.Cylinder(0.13f, 0.13f, 5.6f), MaterialOverride = _shaftMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            // THE PUSH-PIN HEAD, at the trailing end — HALF the previous size, so it caps the shaft instead of
            // swallowing it. Seated at the shaft's end rather than floating past it.
            const float HeadR = 0.31f;
            var headAt = new Vector3(0f, -(2.8f + HeadR * 0.55f), 0f);
            holder.AddChild(new MeshInstance3D {   // darker shell, scissored — drawn first so the core shows through
                Mesh = Vis.Sphere(HeadR * 1.26f, HeadR * 2.52f), MaterialOverride = _headOuterMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Position = headAt });
            holder.AddChild(new MeshInstance3D {   // lighter core
                Mesh = Vis.Sphere(HeadR, HeadR * 2f), MaterialOverride = _headMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Position = headAt });
            _pins.Add(new Pin { Node = node, From = from, To = ground, T0 = i * Stagger, Done = false });
        }
        Game.I?.Sfx?.Cast(DamageType.Curse);
    }

    public override void _ExitTree() { All.Remove(this); }

    public override void _Process(double delta)
    {
        var g = Game.I;
        if (g == null || !g.SimActive) return;
        _t += (float)delta;
        bool allDone = true;
        for (int i = 0; i < _pins.Count; i++)
        {
            var p = _pins[i];
            if (p.Done) continue;
            allDone = false;
            float local = _t - p.T0;
            if (local < 0f) { if (p.Node != null) p.Node.Visible = false; continue; }
            if (p.Node != null) p.Node.Visible = true;
            float k = Mathf.Clamp(local / Fall, 0f, 1f);
            // ease IN: they accelerate into the ground, so the jab has weight
            float e = k * k;
            if (p.Node != null) p.Node.GlobalPosition = p.From.Lerp(p.To, e);
            if (k >= 1f)
            {
                Jab(p.To);
                p.Done = true;
                // IT STAYS IN THE GROUND. A pin that vanishes the instant it lands leaves no evidence the volley
                // happened — the circle just flickers. Leaving them standing at the ANGLE they came in on turns the
                // aftermath into a readable pincushion of steel, which is the whole name of the ability.
                Plant(p);
                _landed++;
            }
            _pins[i] = p;
        }
        if (allDone)
        {
            // Leg Reckoning: the volley has finished loading the circle — now set the whole thing off at once.
            if (Reckoning && !Remote)
                foreach (var e in g.Enemies.ToArray())
                    if (e != null && !e.Dead && !e.Remote && GodotObject.IsInstanceValid(e)
                        && e.Doomed && Flat(e) <= Radius + e.Radius) e.DetonateDoom(1f, true);
            QueueFree();
        }
    }

    // Re-parent the spent pin to the WORLD, keeping its exact world transform, and let it stand there before sinking
    // away. It cannot stay a child of PinFall: this node frees itself the moment the last pin lands, which would take
    // the whole pincushion with it.
    private void Plant(Pin p)
    {
        var g = Game.I;
        if (p.Node == null || !GodotObject.IsInstanceValid(p.Node) || g == null) { p.Node?.QueueFree(); return; }
        var xf = p.Node.GlobalTransform;
        p.Node.GetParent()?.RemoveChild(p.Node);
        g.AddChild(p.Node);
        p.Node.GlobalTransform = xf;
        // drive it a little further in, so it reads as buried rather than balanced on the surface
        p.Node.GlobalPosition = xf.Origin + (xf.Basis * new Vector3(0f, 0f, -1f)).Normalized() * 0.7f;
        var node = p.Node;
        var tw = g.CreateTween();
        tw.TweenInterval(PinLinger);
        tw.TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(node)) node.QueueFree(); }));
    }
    private const float PinLinger = 6f;   // long enough to read as aftermath, short enough not to litter the grove

    private float Flat(Enemy e)
    {
        var d = e.GlobalPosition - GlobalPosition; d.Y = 0f;
        return d.Length();
    }

    // One pin landing: it pierces everything close to where it came down, and each foe it finds makes the NEXT jab
    // hit harder. Deliberately a tight radius — the pin is the thing that hits, not the volley as a whole.
    private void Jab(Vector3 at)
    {
        var g = Game.I;
        if (g == null) return;
        // A remote copy still rings and sparks where each pin lands — that IS the point of replicating it — but it
        // applies no damage and no Doom.
        if (Remote)
        {
            g.VfxRing(at, DamageTypes.Col(DamageType.Curse), 1.0f, 0.20f);
            g.Sfx?.Impact(DamageType.Curse);
            return;
        }
        bool crit = Src != null && Src.RollCritPublic();     // PER PIN, not per volley
        if (crit) _crits++;
        float mul = (1f + Ramp * _pierced) * (crit ? CritMul : 1f);
        long owner = g.LocalPeer;
        int hitThisPin = 0;
        const float Bite = 2.2f;      // how wide one pin's jab reaches
        const int PerPinCap = 6;      // budget cap: a pin in a packed horde cannot fan out without bound
        foreach (var e in g.Enemies.ToArray())
        {
            if (hitThisPin >= PerPinCap) break;
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            var d = e.GlobalPosition - at; d.Y = 0f;
            if (d.Length() > Bite + e.Radius) continue;
            e.Hurt(HitDmg * mul, DamageType.Curse, true, crit);
            e.AddDoom(DoomEach * mul, owner);
            if (Snarl && SnarlDur > 0f) e.Root(SnarlDur);
            hitThisPin++;
            _pierced++;
        }
        g.VfxRing(at, DamageTypes.Col(DamageType.Curse), crit ? 1.5f : 1.0f, crit ? 0.28f : 0.20f);
        g.Sfx?.Impact(DamageType.Curse);
    }
}
