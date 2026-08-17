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
        var mat = Game.ToonEmissive(col, 2.0f, 0f);
        // Point along -Z so the whole node can simply LookAt its target and be aimed correctly.
        var blade = new MeshInstance3D { Mesh = Vis.Box(new Vector3(0.16f, 0.5f, 2.3f)), MaterialOverride = mat };
        blade.Position = new Vector3(0, 0, -0.35f);
        _blade.AddChild(blade);
        var tip = new MeshInstance3D { Mesh = Vis.Cylinder(0f, 0.28f, 1.1f), MaterialOverride = mat };
        tip.Position = new Vector3(0, 0, -2.05f);
        tip.RotationDegrees = new Vector3(-90f, 0, 0);   // cone nose forward
        _blade.AddChild(tip);
        var guard = new MeshInstance3D { Mesh = Vis.Box(new Vector3(1.15f, 0.16f, 0.22f)), MaterialOverride = mat };
        guard.Position = new Vector3(0, 0, 0.75f);
        _blade.AddChild(guard);
        var grip = new MeshInstance3D { Mesh = Vis.Cylinder(0.11f, 0.11f, 0.7f), MaterialOverride = mat };
        grip.Position = new Vector3(0, 0, 1.15f);
        grip.RotationDegrees = new Vector3(90f, 0, 0);
        _blade.AddChild(grip);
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

        Vector3 aim = _tgt.GlobalPosition + Vector3.Up * Mathf.Max(0.5f, _tgt.Radius * 0.5f);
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
