using Godot;

// FaeBriar.cs — the Fae witch's THORNRUNNER route. Her dash drags a trail of pink fae-energy briars behind her;
// anything that walks into one is pricked and slowed while it stands there.
//
// A BESPOKE ENTITY RATHER THAN A GroundField, for one reason: a briar is laid every ~2u along a dash, so a single
// dash lays several and a fight lays dozens. GroundField carries a full type/element/heal/burn/bomb payload and its
// own tint plumbing; this needs a radius, a tick and a slow. Keeping it small is what makes the trail affordable.
//
// Every number arrives pre-scaled by her cards (Player.DropBriar): SpellArea for the radius, SpellDur for how long
// the trail persists, and Base() for the prick.
public partial class FaeBriar : Node3D
{
    public Player Src;
    public float Radius = 2f;
    public float Life = 5f;
    public float Dps = 5f;
    public float SlowMul = 0.55f;   // multiplier applied to a caught foe's speed (lower = slower)

    private float _tickT = 0f, _age = 0f;
    private float _life0 = 1f;
    private Node3D _thorns;

    public override void _Ready()
    {
        _life0 = Mathf.Max(0.01f, Life);
        var col = DamageTypes.Col(DamageType.Fae);
        _thorns = new Node3D();
        AddChild(_thorns);
        // A low tangle of bright pink barbs — read from above at a glance, but short enough not to hide the foes
        // standing in it. Count is fixed rather than scaled by radius: this is laid many times per fight.
        var mat = Game.ToonEmissive(col, 1.5f, 0f);
        int n = 7;
        for (int i = 0; i < n; i++)
        {
            float a = (i + 0.5f) / n * Mathf.Tau + GD.Randf() * 0.4f;
            float rr = Radius * (0.25f + GD.Randf() * 0.6f);
            var barb = new MeshInstance3D { Mesh = Vis.Cylinder(0f, 0.09f, 0.55f + GD.Randf() * 0.45f), MaterialOverride = mat };
            barb.Position = new Vector3(Mathf.Cos(a) * rr, 0.25f, Mathf.Sin(a) * rr);
            barb.RotationDegrees = new Vector3((GD.Randf() - 0.5f) * 46f, GD.Randf() * 360f, (GD.Randf() - 0.5f) * 46f);
            _thorns.AddChild(barb);
        }
        if (Game.DynLightRoom)
        {
            Game.DynLightAdd(); _lit = true;
            AddChild(new OmniLight3D { OmniRange = Radius * 2f, LightColor = col, LightEnergy = 0.9f, Position = new Vector3(0, 0.5f, 0) });
        }
    }
    private bool _lit = false;
    public override void _ExitTree() { if (_lit) { Game.DynLightRemove(); _lit = false; } }

    public override void _Process(double delta)
    {
        var g = Game.I;
        if (g == null || !g.SimActive) return;
        float dt = (float)delta;
        Life -= dt; _age += dt;
        if (Life <= 0f) { QueueFree(); return; }

        // grows in fast, then withers over the last second so its expiry is visible rather than a pop-out
        float grow = Mathf.Min(1f, _age * 5f);
        float wither = Mathf.Clamp(Life / 1f, 0f, 1f);
        if (_thorns != null) _thorns.Scale = Vector3.One * Mathf.Max(0.05f, grow * (0.35f + 0.65f * wither));

        _tickT -= dt;
        if (_tickT > 0f) return;
        const float span = 0.3f;
        _tickT = span;
        foreach (var e in g.Enemies.ToArray())
        {
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            var flat = new Vector2(e.GlobalPosition.X - GlobalPosition.X, e.GlobalPosition.Z - GlobalPosition.Z);
            if (flat.Length() > Radius + e.Radius) continue;
            if (Src != null && GodotObject.IsInstanceValid(Src))
            {
                Game.HurtCredit(e, Dps * span, DamageType.Fae, Src, true);
                Src.WildMagic(e);   // it is Fae damage: her passive rolls off it like everything else she does
            }
            else e.Hurt(Dps * span, DamageType.Fae, true);
            // Re-applied every tick rather than once on entry, so it lasts exactly as long as they stand in it.
            e.Slow(span * 1.6f, SlowMul);
        }
    }
}
