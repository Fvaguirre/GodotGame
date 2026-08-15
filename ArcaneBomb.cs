using Godot;

// ArcaneBomb.cs — a live arcane charge dropped by a slain foe. Walking over it sets it off: everything ordinary inside
// the blast is deleted outright, specials take a flat slice of their MAX health, and bosses take a smaller one. The
// percentages are deliberate — a flat % is the only way one pickup stays meaningful at tier 40 as well as tier 4.
// Host spawns + drives the pickup; the detonation itself is Game.DetonateArcaneBomb (host-authoritative).
public partial class ArcaneBomb : Node3D
{
    public int NetId = 0;
    public bool Remote = false;
    public const float Radius = 2.4f;        // walk within this → set it off
    public const float BlastRadius = 35f;    // …and this is what it clears
    public const float SpecialMaxHpFrac = 0.25f;   // specials (taker/phalanx/sorceress/marksman)
    public const float BossMaxHpFrac = 0.10f;      // minibosses + the world boss

    private float _t;
    private Node3D _spin;

    public override void _Ready()
    {
        var arc = new Color(0.62f, 0.34f, 0.98f);
        var hot = new Color(0.88f, 0.78f, 1f);
        _spin = new Node3D { Position = new Vector3(0, 1.0f, 0) };
        AddChild(_spin);

        // an unstable core in a caged rune-shell — reads as ordnance, not as loot
        var core = new MeshInstance3D
        {
            Mesh = Vis.Sphere(0.34f, 0.68f, 14, 10),
            MaterialOverride = Game.ArcaneEnergyMat(),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _spin.AddChild(core);
        var shell = Game.ToonEmissive(arc, 2.4f, 0f);
        for (int i = 0; i < 3; i++)   // three rune bands on different axes
        {
            var band = new MeshInstance3D
            {
                Mesh = Vis.Torus(0.44f, 0.50f, 24, 8),
                MaterialOverride = shell,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            band.RotationDegrees = i == 0 ? new Vector3(90, 0, 0) : i == 1 ? new Vector3(0, 0, 90) : Vector3.Zero;
            _spin.AddChild(band);
        }
        var spike = Game.Emissive(hot, 3.2f);
        for (int i = 0; i < 6; i++)   // jagged shards orbiting the core
        {
            var sp = new MeshInstance3D
            {
                Mesh = Vis.Cylinder(0f, 0.07f, 0.42f, 4),
                MaterialOverride = spike,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            float a = i / 6f * Mathf.Tau;
            sp.Position = new Vector3(Mathf.Cos(a) * 0.6f, Mathf.Sin(a * 2f) * 0.18f, Mathf.Sin(a) * 0.6f);
            sp.RotationDegrees = new Vector3(GD.Randf() * 360f, GD.Randf() * 360f, GD.Randf() * 360f);
            _spin.AddChild(sp);
        }

        AddChild(new OmniLight3D { LightColor = arc, LightEnergy = 2.4f, OmniRange = 8f, Position = new Vector3(0, 1.0f, 0) });
        Game.AddBeacon(this, arc);
        VfxPlay.Attach("fx_arcane_bomb", this, new Color(0.62f, 0.34f, 0.98f));   // (LAB) authored layers ride the bomb
    }

    public override void _Process(double delta)
    {
        if (Game.I == null || !Game.I.WorldRunning) return;
        float dt = (float)delta;
        _t += dt;
        if (_spin == null) return;
        _spin.RotationDegrees += new Vector3(dt * 40f, dt * 70f, dt * 25f);
        _spin.Position = new Vector3(0, 1.0f + Mathf.Sin(_t * 2.2f) * 0.12f, 0);
        // an accelerating pulse — it reads as something about to go off
        float p = 1f + 0.14f * Mathf.Sin(_t * 7f);
        _spin.Scale = Vector3.One * p;
    }
}
