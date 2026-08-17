using Godot;

// Singularity.cs — the Arcane witch's SINGULARITY route. A MARKED foe that dies collapses: for a beat, everything
// nearby is dragged toward the point where it stood, and then the whole thing implodes.
//
// PULL FIRST, DAMAGE LAST, and that order is the entire mechanic. Detonating on death would just be another nova;
// spending a moment hauling the pack into one spot before the burst is what turns a kill into a set-up for the next
// one. The drag is applied as direct position movement rather than a Fling because a fling is ballistic and would
// throw foes past the centre — this has to gather them.
//
// Every number arrives pre-scaled by the caster's cards (Player.FormSingularity): SpellArea for the reach, SpellDur
// for how long it hauls, and her arcane damage for the burst.
public partial class Singularity : Node3D
{
    public Player Src;
    public float Radius = 9f;
    public float Dur = 1.1f;
    public float Burst = 40f;

    private float _t = 0f;
    private bool _spent = false;
    private Node3D _core;
    // every swirl layer with its own axis and rate — the crossing is the effect, so they cannot share one spin
    private readonly System.Collections.Generic.List<(Node3D node, Vector3 axis, float rate)> _swirls = new();
    private const float PullSpeed = 16f;

    public override void _Ready()
    {
        var col = DamageTypes.Col(DamageType.Arcane);
        _core = new Node3D();
        AddChild(_core);
        // A dark centre with a bright accretion ring around it — the black-hole read, and it keeps the middle from
        // blowing out to white the way a plain emissive ball would.
        // SIZED TO ITS REACH, and the DARK part has to dominate. A first build used a 0.55 hole inside three rings at
        // emission 2.2 and rendered as a featureless white ball: the additive rings overlapped the small core and
        // bloomed straight over it, so the one thing that makes a black hole legible — a dark centre — was gone.
        // The hole now scales with the pull radius and the rings are dim enough to read as a rim rather than a flare.
        float hr = Mathf.Clamp(Radius * 0.11f, 0.5f, 1.6f);
        var hole = new MeshInstance3D { Mesh = Vis.Sphere(hr, hr * 2f) };
        hole.MaterialOverride = new StandardMaterial3D {
            AlbedoColor = new Color(0.02f, 0.01f, 0.05f),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        _core.AddChild(hole);
        // THE ACCRETION, rebuilt. This used to be three emissive TORI at fixed angles, and it read as exactly what it
        // was: a few plastic hoops around a ball. A collapsing mass has no hoops — it has matter smeared into a disc
        // and wisps being drawn down into it, and both of those are shading, not geometry.
        //
        // Same layered pack-swirl recipe as Cortège's orb and Spellblade's blade (docs/ai/architecture/vfx-pack-remap.md):
        // coincident copies panning at different speeds and scales so they shear, heavily scissored so what survives
        // is torn streaks rather than a shell.
        //
        // SIX SWIRLS ON DIFFERENT AXES. Two layers turning about the same axis still read as one spinning object; what
        // sells a collapse is layers crossing each OTHER, so each of these is tilted onto its own plane and given its
        // own rate and direction. Values range from near-BLACK (shadow torn through the mass) to WHITE (hot threads
        // being stretched into the hole) — a stack of one violet has no depth no matter how many copies it has.
        //
        // Safe to use black and white here: blend_mix layers occlude rather than sum, so neither end of the range
        // blows the effect out the way it would on an additive one.
        void Swirl(float radius, Vector3 squash, Vector3 tilt, Vector3 spinAxis, float spin,
                   GradientTexture1D ramp, float intensity, Vector2 speed, Vector2 scale, float solid, float thresh, int prio)
        {
            var pivot = new Node3D { Rotation = tilt };
            _core.AddChild(pivot);
            pivot.AddChild(new MeshInstance3D {
                Mesh = Vis.Sphere(radius, radius * 2f),
                Scale = squash,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = Vis.PackSwirl(ramp, intensity, speed, scale, solid, thresh, prio) });
            _swirls.Add((pivot, spinAxis.Normalized(), spin));
        }

        var flat = new Vector3(1f, 0.10f, 1f);      // an accretion disc
        var puffy = new Vector3(1f, 0.80f, 1f);     // loose infalling matter

        // 1. SOOT SHELL — near-black, slow, mostly eaten. Carves dark holes so the middle is not a uniform glow.
        Swirl(hr * 2.4f, puffy, Vector3.Zero, new Vector3(0.2f, 1f, 0.1f), -2.2f,
              Vis.SwirlRamp((0.10f, new Color(0.01f, 0.00f, 0.02f)), (0.60f, new Color(0.12f, 0.03f, 0.28f))),
              1.0f, new Vector2(0.7f, -0.3f), new Vector2(1.3f, 1.7f), 0.06f, 0.52f, 1);

        // 2. MAIN DISC — the fast one, flat on the horizontal: matter circling the drain.
        Swirl(hr * 3.4f, flat, Vector3.Zero, Vector3.Up, 16f,
              Vis.SwirlRamp((0.12f, new Color(0.05f, 0.01f, 0.16f)), (0.55f, col), (0.92f, new Color(0.86f, 0.64f, 1.00f))),
              1.8f, new Vector2(-2.4f, 0.22f), new Vector2(3.0f, 1.2f), 0.16f, 0.38f, 2);

        // 3+4. CROSSED DISCS — tilted hard off the horizontal and counter-rotating, so the swirls visibly cut ACROSS
        //      the main disc instead of stacking on it. This is the pair that makes it read as three-dimensional.
        Swirl(hr * 2.9f, flat, new Vector3(Mathf.DegToRad(62f), 0f, Mathf.DegToRad(18f)), Vector3.Up, -11f,
              Vis.SwirlRamp((0.10f, new Color(0.03f, 0.00f, 0.12f)), (0.58f, new Color(0.44f, 0.16f, 0.86f)), (0.95f, new Color(0.92f, 0.78f, 1.00f))),
              1.5f, new Vector2(1.9f, -0.4f), new Vector2(2.6f, 1.4f), 0.10f, 0.44f, 3);
        Swirl(hr * 2.6f, flat, new Vector3(Mathf.DegToRad(-48f), 0f, Mathf.DegToRad(-34f)), Vector3.Up, 13f,
              Vis.SwirlRamp((0.10f, new Color(0.02f, 0.00f, 0.09f)), (0.62f, new Color(0.36f, 0.12f, 0.78f))),
              1.4f, new Vector2(-1.6f, 0.5f), new Vector2(2.2f, 1.6f), 0.09f, 0.46f, 3);

        // 5. SHROUD — slow, puffy, tilted the other way: the loose cloud still falling inward.
        Swirl(hr * 2.0f, puffy, new Vector3(Mathf.DegToRad(24f), 0f, Mathf.DegToRad(-52f)), new Vector3(0.4f, 1f, -0.3f), -4.5f,
              Vis.SwirlRamp((0.14f, new Color(0.06f, 0.01f, 0.20f)), (0.74f, new Color(0.60f, 0.30f, 1.00f))),
              1.2f, new Vector2(0.9f, -0.9f), new Vector2(1.6f, 2.0f), 0.07f, 0.48f, 4);

        // 6. THREADS — almost entirely scissored WHITE: a handful of hot filaments being stretched into the hole.
        Swirl(hr * 3.0f, new Vector3(1f, 0.35f, 1f), new Vector3(Mathf.DegToRad(78f), 0f, 0f), Vector3.Up, -24f,
              Vis.SwirlRamp((0.60f, new Color(0.78f, 0.62f, 1.00f)), (0.99f, Colors.White)),
              1.3f, new Vector2(-3.2f, 0.8f), new Vector2(4.0f, 2.2f), 0.00f, 0.74f, 5);
        if (Game.DynLightRoom)
        {
            Game.DynLightAdd(); _lit = true;
            AddChild(new OmniLight3D { OmniRange = Radius * 1.5f, LightColor = col, LightEnergy = 1.4f });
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
        _t += dt;
        // it winds tighter and spins faster as it collapses
        float k = Mathf.Clamp(_t / Mathf.Max(0.01f, Dur), 0f, 1f);
        _core.Rotation = new Vector3(_core.Rotation.X + dt * 3f, _core.Rotation.Y + dt * 5f, 0f);
        // every layer accelerates as it winds tighter, each about its OWN axis — the shear between them is what
        // sells a collapse rather than a spinning prop.
        float wind = 0.55f + 1.6f * k;
        foreach (var (node, axis, rate) in _swirls)
            if (GodotObject.IsInstanceValid(node)) node.RotateObjectLocal(axis, dt * rate * wind);
        _core.Scale = Vector3.One * (1f + 0.5f * Mathf.Sin(k * Mathf.Pi));

        foreach (var e in g.Enemies.ToArray())
        {
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            Vector3 to = GlobalPosition - e.GlobalPosition; to.Y = 0f;
            float d = to.Length();
            if (d > Radius + e.Radius || d < 0.35f) continue;
            // hauled in, faster the closer the collapse gets to going off
            e.GlobalPosition += (to / d) * PullSpeed * (0.45f + 0.55f * k) * dt;
        }
        if (_t >= Dur) Implode();
    }

    private void Implode()
    {
        if (_spent) return; _spent = true;
        var g = Game.I;
        if (g == null) { QueueFree(); return; }
        var col = DamageTypes.Col(DamageType.Arcane);
        foreach (var e in g.Enemies.ToArray())
        {
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            if (e.GlobalPosition.DistanceTo(GlobalPosition) > Radius + e.Radius) continue;
            bool crit = Src != null && GodotObject.IsInstanceValid(Src) && Src.RollCritPublic();
            float dmg = crit && Src != null ? Burst * Src.CritMultPublic() : Burst;
            if (Src != null && GodotObject.IsInstanceValid(Src)) Game.HurtCredit(e, dmg, DamageType.Arcane, Src, true, crit);
            else e.Hurt(dmg, DamageType.Arcane, true, crit);
            e.HitFrom(GlobalPosition);
        }
        g.DamageWorld(GlobalPosition, Radius, Burst);
        g.VfxRing(GlobalPosition, col, Radius, 0.5f);
        g.SpawnGroundSigil(GlobalPosition, Radius * 0.8f, col);
        g.NetMgr?.BroadcastVfx(6, GlobalPosition, Vector3.Zero, Radius, 0f, col);
        g.Sfx?.Impact(DamageType.Arcane);
        var v = new Vfx(); g.AddChild(v); v.GlobalPosition = GlobalPosition;
        v.Init(Vis.Sphere(Radius * 0.6f, Radius * 1.2f), col, 0.45f, 7f);
        QueueFree();
    }
}
