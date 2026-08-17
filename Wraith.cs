using Godot;

// Wraith.cs — the Forsaken witch's SOUL EATER route. Killing a Doomed foe with her curse beam raises its ghost:
// the SAME body that just died, rendered translucent and steeped in the Curse colour, which floats to the nearest
// living enemy and bursts.
//
// WHY IT IS NOT A PUPPET. Her existing `Enemy.Puppet` turns a live foe against its allies — it needs a body that is
// still standing, still has HP, and still runs enemy AI. A wraith is raised from a CORPSE, has no health, cannot be
// hurt, and does exactly one thing before it is gone. Routing it through puppetry would mean resurrecting the enemy
// first and then suppressing almost everything about it; this is a few dozen lines instead.
//
// ITS DAMAGE IS ITS HOST'S. The burst deals `WraithHpFrac` of the MAX HEALTH of the foe it was raised from, so
// killing something big raises something dangerous and farming shades does not. That is the whole reason the route
// reads as "eat the soul" rather than "spawn a bomb", and it is why the number is captured at raise time — the
// corpse is gone by the time the burst lands.
public partial class Wraith : Node3D
{
    public Player Src;
    public float Burst = 20f;          // damage dealt to everything caught (a share of the host's max HP)
    public float Radius = 5f;          // ...over this radius (already scaled by the caster's SpellArea)
    public CreatureKind Kind = CreatureKind.Goblin;
    public float BodyRadius = 0.8f;

    private Creature _body;
    private Node3D _rig;
    private float _life = 9f;          // it does not haunt forever; nothing to hit = it fades
    private float _bob = 0f;
    private bool _spent = false;
    private Enemy _tgt;
    private float _retarget = 0f;
    private const float Speed = 9.5f;  // faster than the pack it is chasing, or it never lands
    private const float Touch = 1.4f;  // how close it must get before it goes off

    public override void _Ready()
    {
        var col = DamageTypes.Col(DamageType.Curse);
        _rig = new Node3D();
        AddChild(_rig);
        // THE SAME SILHOUETTE, DE-SOLIDIFIED. Building the real Creature (rather than a generic ghost blob) is what
        // sells "that thing I just killed is still coming" — you recognise the body. All three material slots are
        // the same translucent curse tint, so the shape reads while the identity of its colours does not.
        // Emission kept LOW. At 1.5 with backfaces drawn, a wraith flying past the camera filled the entire screen
        // with flat magenta — its own interior, lit from inside. It has to read as a ghost passing by, not as a
        // screen wipe.
        var ghost = new StandardMaterial3D {
            AlbedoColor = new Color(col.R, col.G, col.B, 0.38f),
            EmissionEnabled = true, Emission = col, EmissionEnergyMultiplier = 0.65f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Back,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.PerPixel,
        };
        _body = new Creature();
        _rig.AddChild(_body);
        _body.Build(Kind, BodyRadius, ghost, ghost, ghost);
        _body.Position = new Vector3(0f, BodyRadius, 0f);   // Creature grounds feet at -Radius (the enemy convention)
        if (Game.DynLightRoom)
        {
            Game.DynLightAdd(); _lit = true;
            AddChild(new OmniLight3D { OmniRange = 4.5f, LightColor = col, LightEnergy = 1.4f, Position = new Vector3(0, 1f, 0) });
        }
        Game.I?.Sfx?.Cast(DamageType.Curse);
    }
    private bool _lit = false;
    public override void _ExitTree() { if (_lit) { Game.DynLightRemove(); _lit = false; } }

    public override void _Process(double delta)
    {
        var g = Game.I;
        if (g == null || !g.SimActive) return;
        float dt = (float)delta;
        _life -= dt; _bob += dt;
        if (_life <= 0f) { Fade(); return; }

        _retarget -= dt;
        if (_retarget <= 0f || _tgt == null || !GodotObject.IsInstanceValid(_tgt) || _tgt.Dead)
        { _retarget = 0.3f; _tgt = Nearest(); }
        if (_tgt == null) { Drift(dt); return; }

        // FLOATS, not walks: it ignores the ground entirely and homes in 3D, riding at chest height on its target.
        Vector3 goal = _tgt.GlobalPosition + Vector3.Up * Mathf.Max(0.6f, _tgt.Radius * 0.6f);
        Vector3 to = goal - GlobalPosition;
        float d = to.Length();
        if (d > 0.01f) GlobalPosition += (to / d) * Speed * dt;
        GlobalPosition += Vector3.Up * Mathf.Sin(_bob * 3.2f) * 0.006f;
        Face(to);
        if (_body != null) _body.Animate(dt, 1f);
        if (d <= Touch + _tgt.Radius) Detonate();
    }

    private void Drift(float dt)
    {
        GlobalPosition += Vector3.Up * Mathf.Sin(_bob * 3.2f) * 0.008f;
        if (_body != null) _body.Animate(dt, 0.2f);
    }

    private void Face(Vector3 dir)
    {
        dir.Y = 0f;
        if (dir.LengthSquared() < 0.0004f) return;
        float yaw = Mathf.Atan2(dir.X, dir.Z);
        _rig.Rotation = new Vector3(0, Mathf.LerpAngle(_rig.Rotation.Y, yaw, 0.2f), 0);
    }

    private Enemy Nearest()
    {
        Enemy best = null; float bd = 60f * 60f;
        foreach (var e in Game.I.Enemies.ToArray())
        {
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            float d = e.GlobalPosition.DistanceSquaredTo(GlobalPosition);
            if (d < bd) { bd = d; best = e; }
        }
        return best;
    }

    public void Detonate()
    {
        if (_spent) return; _spent = true;
        var g = Game.I;
        if (g == null) { QueueFree(); return; }
        var col = DamageTypes.Col(DamageType.Curse);
        foreach (var e in g.Enemies.ToArray())
        {
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            if (e.GlobalPosition.DistanceTo(GlobalPosition) > Radius + e.Radius) continue;
            if (Src != null && GodotObject.IsInstanceValid(Src)) Game.HurtCredit(e, Burst, DamageType.Curse, Src, true);
            else e.Hurt(Burst, DamageType.Curse, true);
            e.HitFrom(GlobalPosition);
        }
        g.DamageWorld(GlobalPosition, Radius, Burst);
        g.VfxRing(GlobalPosition, col, Radius, 0.45f);
        g.SpawnGroundSigil(new Vector3(GlobalPosition.X, GlobalPosition.Y, GlobalPosition.Z), Radius * 0.8f, col);
        g.NetMgr?.BroadcastVfx(6, GlobalPosition, Vector3.Zero, Radius, 0f, col);
        g.Sfx?.Impact(DamageType.Curse);
        var v = new Vfx(); g.AddChild(v); v.GlobalPosition = GlobalPosition;
        v.Init(Vis.Sphere(Radius * 0.5f, Radius), col, 0.4f, 6f);
        QueueFree();
    }

    // Nothing left to haunt — it dissipates without paying out. No damage, so a wraith with no target is simply lost.
    private void Fade()
    {
        if (_spent) return; _spent = true;
        Game.I?.VfxRing(GlobalPosition, DamageTypes.Col(DamageType.Curse), 1.4f, 0.35f);
        QueueFree();
    }
}
