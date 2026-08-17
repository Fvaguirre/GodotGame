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
        var ringMat = Game.ToonEmissive(col, 0.85f, 0f);
        for (int i = 0; i < 3; i++)
        {
            float rr = hr * (1.35f + i * 0.30f);
            var ring = new MeshInstance3D { Mesh = Vis.Torus(rr, rr * 1.16f), MaterialOverride = ringMat };
            ring.RotationDegrees = new Vector3(70f + i * 34f, i * 42f, i * 26f);
            _core.AddChild(ring);
        }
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
