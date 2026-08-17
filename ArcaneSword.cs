using Godot;

// ArcaneSword.cs — the Arcane witch's SPELLBLADE route. Every 25 combo a blade of raw arcane force assembles above
// her, hangs for a beat, then hurls itself point-first at the nearest foe: damage on impact, and the victim is left
// MARKED so the rest of her kit (chain, torrent, Singularity) can key off it.
//
// TWO PHASES ON PURPOSE. It could simply appear and hit, but a weapon that materialises over your head and *aims*
// before it goes is legible from across a fight, and the wind-up is what turns a number into an event. The hover is
// short enough not to feel like a delay (a fifth of a second) and the flight is fast.
//
// It is not a Bolt: a Bolt is a travelling projectile with pierce/style/poison semantics and a spawn broadcast, and
// this needs an orientation that tracks its target mid-flight plus a two-stage life. Reusing Bolt would have meant
// bolting a state machine onto the shared projectile every witch fires.
public partial class ArcaneSword : Node3D
{
    public Player Src;
    public float Dmg = 30f;
    public float MarkDur = 3f;
    public float Radius = 2.2f;      // splash around the point of impact (SpellArea already applied)

    private Enemy _tgt;
    private float _hover = 0.22f;
    private float _life = 4f;
    private bool _spent = false;
    private Node3D _blade;
    private const float Speed = 62f;

    public override void _Ready()
    {
        var col = DamageTypes.Col(DamageType.Arcane);
        _blade = new Node3D();
        AddChild(_blade);
        // A LIVING SURFACE, not a flat emissive. The blade used to be one toon-emissive colour on every face, which
        // read as a dark violet shard against the grove's warm ground — legible in a screenshot only if you already
        // knew where it was. It now wears the tornado pack's swirl material (see Vis.PackSwirl), so raw arcane force
        // visibly CHURNS along the steel while it hangs and while it flies.
        //
        // SOLID, unlike the orb that shares this recipe. `solid` sits near 1 and the scissor threshold near 0, so the
        // alpha never drops and the silhouette stays a crisp sword — this is a weapon, and a frayed weapon is a smudge.
        // The churn is carried entirely by the COLOUR ramp being indexed by the noise.
        //
        // Panning runs mostly along V (the blade's long axis on a BoxMesh side face), so the energy flows toward the
        // point rather than swirling in place, which reinforces the direction it is about to be thrown.
        // THREE LAYERS, exactly as Cortège's orb wears it — a single sheet of this material is FLAT, and that flatness
        // is the whole reason the first shadered pass still looked like a plastic shard. The pack's technique is not
        // the shader, it is the STACK: coincident copies of the same geometry panning at different speeds, scales and
        // directions, so they shear past one another and the surface reads as depth instead of as a texture.
        //
        // Each layer is the same four meshes, inflated mostly across the blade (X/Y) rather than along it (Z) — an
        // evenly-scaled copy would grow a longer sword instead of a thicker sheath of energy.
        void BuildLayer(Material mat, Vector3 inflate)
        {
            var layer = new Node3D { Scale = inflate };
            _blade.AddChild(layer);
            // Point along -Z so the whole node can simply LookAt its target and be aimed correctly.
            var blade = new MeshInstance3D { Mesh = Vis.Box(new Vector3(0.16f, 0.5f, 2.3f)), MaterialOverride = mat,
                                             Position = new Vector3(0, 0, -0.35f),
                                             CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            layer.AddChild(blade);
            var tip = new MeshInstance3D { Mesh = Vis.Cylinder(0f, 0.28f, 1.1f), MaterialOverride = mat,
                                           Position = new Vector3(0, 0, -2.05f),
                                           RotationDegrees = new Vector3(-90f, 0, 0),   // cone nose forward
                                           CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            layer.AddChild(tip);
            var guard = new MeshInstance3D { Mesh = Vis.Box(new Vector3(1.15f, 0.16f, 0.22f)), MaterialOverride = mat,
                                             Position = new Vector3(0, 0, 0.75f),
                                             CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            layer.AddChild(guard);
            var grip = new MeshInstance3D { Mesh = Vis.Cylinder(0.11f, 0.11f, 0.7f), MaterialOverride = mat,
                                            Position = new Vector3(0, 0, 1.15f),
                                            RotationDegrees = new Vector3(90f, 0, 0),
                                            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            layer.AddChild(grip);
        }

        // VALUE RANGE IS THE POINT. The previous stack was three shades of the same violet, so however many layers it
        // had it still read as one flat colour. Real depth needs the full range — layers that go to BLACK to carve
        // shadow into the mass, and sparse layers that go to WHITE for hot filaments.
        //
        // White is SAFE here in a way it is not on Cortège's orb: these layers are `blend_mix`, so they occlude one
        // another instead of summing, and a white stop stays a white highlight instead of clipping the whole effect
        // to a bare bulb. That trap is specific to `blend_add`.
        //
        // Four swirl layers, each panning a DIFFERENT way — down the blade, up it, across it, and slowly around —
        // so no two ever move together.

        // 1. SOOT — near-black, coarse, heavily eaten. This is what gives the sword dark holes rather than a uniform
        //    glow, and it is the layer that was missing entirely.
        BuildLayer(Vis.PackSwirl(
            Vis.SwirlRamp((0.06f, new Color(0.01f, 0.00f, 0.03f)),
                          (0.48f, new Color(0.10f, 0.03f, 0.24f)),
                          (0.95f, new Color(0.30f, 0.14f, 0.55f))),
            1.0f, new Vector2(-0.05f, 0.34f), new Vector2(0.8f, 1.1f),
            solid: 0.04f, thresh: 0.58f, prio: 1), new Vector3(1.30f, 1.30f, 1.06f));

        // 2. AURA — deep violet body, panning UP the blade against the soot.
        BuildLayer(Vis.PackSwirl(
            Vis.SwirlRamp((0.08f, new Color(0.03f, 0.00f, 0.10f)),
                          (0.45f, new Color(0.32f, 0.10f, 0.72f)),
                          (0.88f, new Color(0.66f, 0.34f, 1.00f))),
            1.35f, new Vector2(0.08f, 0.78f), new Vector2(1.2f, 1.6f),
            solid: 0.05f, thresh: 0.52f, prio: 2), new Vector3(1.19f, 1.19f, 1.04f));

        // 3. SHEATH — the arcane colour proper, running DOWN toward the point, with a pale shoulder.
        BuildLayer(Vis.PackSwirl(
            Vis.SwirlRamp((0.07f, new Color(0.02f, 0.00f, 0.08f)),
                          (0.40f, col),
                          (0.78f, new Color(0.80f, 0.58f, 1.00f)),
                          (0.96f, new Color(0.97f, 0.94f, 1.00f))),
            1.5f, new Vector2(0.16f, -1.05f), new Vector2(1.5f, 2.1f),
            solid: 0.10f, thresh: 0.42f, prio: 3), new Vector3(1.10f, 1.10f, 1.02f));

        // 4. FILAMENTS — mostly WHITE and almost entirely scissored away, so only a few hot threads survive. Sparse on
        //    purpose: this is the sparkle on the energy, and at any real coverage it would wash the blade out.
        BuildLayer(Vis.PackSwirl(
            Vis.SwirlRamp((0.55f, new Color(0.70f, 0.55f, 1.00f)),
                          (0.99f, new Color(1.00f, 1.00f, 1.00f))),
            1.1f, new Vector2(-0.55f, -2.10f), new Vector2(2.8f, 4.2f),
            solid: 0.00f, thresh: 0.62f, prio: 4), new Vector3(1.05f, 1.05f, 1.01f));

        // CORE — a LIT material, and this is the fix that made the blade read as a weapon at all.
        //
        // The pack swirl is `unshaded` by design: it is meant for energy, where having no light response is correct.
        // Putting it on the core too meant every face of the sword rendered identically no matter which way it faced,
        // so a solid object lost all form and read as a flat violet cutout — worse than the plain emissive it replaced,
        // however much detail was crawling over it. A sword needs light and dark faces to have volume.
        //
        // So the shader goes on the OUTSIDE only, which is what was asked for: the two swirl layers above are the
        // energy sheathing the weapon, and this is the weapon — metallic, lit, with enough emission to glow as arcane
        // without washing out the shading that gives it its edges.
        var coreMat = new StandardMaterial3D {
            AlbedoColor = new Color(0.34f, 0.16f, 0.72f),
            Metallic = 0.85f, MetallicSpecular = 0.85f, Roughness = 0.22f,
            EmissionEnabled = true, Emission = col, EmissionEnergyMultiplier = 0.9f,
            RimEnabled = true, Rim = 0.9f, RimTint = 0.5f,   // a bright lip along the silhouette, so it separates from any backdrop
        };
        BuildLayer(coreMat, Vector3.One);   // drawn LAST (prio 5 by nesting order) so the swirls sheath it, never hide it
        if (Game.DynLightRoom)
        {
            Game.DynLightAdd(); _lit = true;
            AddChild(new OmniLight3D { OmniRange = 6f, LightColor = col, LightEnergy = 2.2f });
        }
        Game.I?.Sfx?.Cast(DamageType.Arcane);
    }
    private bool _lit = false;
    public override void _ExitTree() { if (_lit) { Game.DynLightRemove(); _lit = false; } }

    public override void _Process(double delta)
    {
        var g = Game.I;
        if (g == null || !g.SimActive) return;
        float dt = (float)delta;
        _life -= dt;
        if (_life <= 0f) { QueueFree(); return; }

        if (_tgt == null || !GodotObject.IsInstanceValid(_tgt) || _tgt.Dead) _tgt = Nearest();
        if (_tgt == null) { Spin(dt); return; }

        // AIM AT THE FOE'S MIDDLE. An Enemy's GlobalPosition is its FEET — the rest of the codebase reaches its body
        // with Up * Radius * 1.15 and clears its head at Up * Radius * 2.2. The old Radius * 0.5 therefore pointed the
        // blade at about knee height, and since the sword assembles ABOVE her it came down on a shallow diagonal into
        // the ground rather than driving into the target. Radius * 1.1 is the vertical centre of the body.
        Vector3 aim = _tgt.GlobalPosition + Vector3.Up * Mathf.Max(0.6f, _tgt.Radius * 1.1f);
        Vector3 to = aim - GlobalPosition;
        if (to.LengthSquared() > 0.0004f) LookAt(aim, Vector3.Up);   // GLOBAL-space aim; the node's -Z is the point

        if (_hover > 0f)
        {
            // wind-up: hangs, quivering, already aimed — this is the tell that something is about to be thrown
            _hover -= dt;
            _blade.Position = new Vector3(0, Mathf.Sin(_life * 34f) * 0.05f, 0);
            return;
        }
        float d = to.Length();
        GlobalPosition += to / Mathf.Max(d, 0.001f) * Speed * dt;
        if (d <= 1.2f + _tgt.Radius) Strike(_tgt);
    }

    private void Spin(float dt) { RotateY(dt * 2.2f); }

    private Enemy Nearest()
    {
        Enemy best = null; float bd = 70f * 70f;
        foreach (var e in Game.I.Enemies.ToArray())
        {
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            float d = e.GlobalPosition.DistanceSquaredTo(GlobalPosition);
            if (d < bd) { bd = d; best = e; }
        }
        return best;
    }

    private void Strike(Enemy e)
    {
        if (_spent) return; _spent = true;
        var g = Game.I;
        var col = DamageTypes.Col(DamageType.Arcane);
        bool crit = Src != null && GodotObject.IsInstanceValid(Src) && Src.RollCritPublic();
        float dmg = crit && Src != null ? Dmg * Src.CritMultPublic() : Dmg;
        if (Src != null && GodotObject.IsInstanceValid(Src)) Game.HurtCredit(e, dmg, DamageType.Arcane, Src, true, crit);
        else e.Hurt(dmg, DamageType.Arcane, true, crit);
        e.HitFrom(GlobalPosition);
        // THE MARK is the point of the route as much as the damage: it hands the rest of her kit a target.
        e.SetArcaneMark(true, g != null ? g.LocalPeer : 0);
        e.Mark(MarkDur, 1f, 0);
        // a small splash so a packed group feels the impact too
        foreach (var o in g.Enemies.ToArray())
        {
            if (o == null || o == e || o.Dead || !GodotObject.IsInstanceValid(o)) continue;
            if (o.GlobalPosition.DistanceTo(e.GlobalPosition) > Radius + o.Radius) continue;
            if (Src != null && GodotObject.IsInstanceValid(Src)) Game.HurtCredit(o, dmg * 0.35f, DamageType.Arcane, Src, true);
            else o.Hurt(dmg * 0.35f, DamageType.Arcane, true);
        }
        g.VfxRing(e.GlobalPosition, col, Radius, 0.35f);
        g.SpawnGroundSigil(e.GlobalPosition, Radius, col);
        g.NetMgr?.BroadcastVfx(6, e.GlobalPosition, Vector3.Zero, Radius, 0f, col);
        g.Sfx?.Impact(DamageType.Arcane);
        QueueFree();
    }
}
