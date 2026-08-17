using Godot;

// DustDevil.cs — the Forsaken's charged-release cursed whirl. Replaces Fray.
//
// A stationary violet dust devil where her charged cast lands: it banks Doom into everything in an 8u circle and
// FLINGS whatever wanders into its eye. It does not travel and it does not chase — it is an area you have to make
// foes walk through, which is the opposite decision to Cortège's steered orb.
//
// SQUAT, NOT A FUNNEL. A dust devil, not a tornado: roughly as wide as it is tall, so it reads as ground-level
// weather you can see over rather than a pillar that eats the screen in a first-person fight.
//
// THIS ONE INSTANCES THE PACK SCENE, and that is the right call here — unlike Cortège's orb, where the authored
// ground-anchored funnel shape actively fought the effect and had to be rebuilt (see
// docs/ai/architecture/vfx-pack-remap.md). Here the pack's shape IS the shape: a violet vortex standing on the
// ground. Reuse beats reconstruction whenever the authored form already matches.
public partial class DustDevil : Node3D
{
    internal static readonly System.Collections.Generic.List<DustDevil> All = new();   // (HARNESS)

    public Player Src;
    // VISUAL-ONLY COPY on every peer that did not cast it. Mechanics stay on the caster's machine (Enemy.Hurt
    // and AddDoom both route a client's application to the host); this exists so an ally does not watch foes
    // rot from a source they cannot see. A Remote copy applies NOTHING.
    public bool Remote = false;
    public float Radius = 8f;        // the doom circle (base 8u, before SpellArea)
    public float Dur = 6f;
    public float DoomRate = 4f;      // Doom per second to each foe in the circle
    public float EyeFrac = 0.32f;    // …and the inner fraction that actually flings
    public float FlingUp = 13f;
    public bool Rooting = false;     // (EVO) the outer band drags at what it touches
    public bool Reap = false;        // (EVO) on collapse it sets off every bank inside

    public float Banked => _banked;  // (HARNESS)
    public int Flung => _flung;

    private float _t = 0f, _tick = 0f, _banked = 0f;
    private int _flung = 0;
    private Node3D _fx;
    private const float Tick = 0.25f;
    private const int Cap = 24;      // budget cap per tick — an uncapped area fan-out is what froze MP before

    public override void _Ready()
    {
        All.Add(this);
        // THE VISUAL HAS TO BE THE SIZE OF THE MECHANIC. The first pass assumed the authored funnel already filled an
        // 8u footprint and scaled it 1:1 — it does not. Its body is roughly AuthoredR across, so the whirl rendered at
        // about a quarter of the circle it was actually dooming, and the effect lied about its own reach.
        const float AuthoredR = 1.8f;                 // measured from the pack asset: the funnel's own body radius
        float s = Radius / AuthoredR;

        var scene = GD.Load<PackedScene>("res://assets/vfx/scenes/tornado/VFX_Tornado_cursed_violet.tscn");
        if (scene == null) GD.PushError("[DustDevil] cursed-violet tornado scene failed to load — the whirl will be invisible");
        _fx = scene?.Instantiate<Node3D>();
        if (_fx != null)
        {
            AddChild(_fx);
            // SQUASHED HARD. The authored asset is a tall storm funnel; a dust devil is low and broad — wider than it
            // is tall. Y at a fifth of XZ is what turns one into the other, and it keeps the whirl from becoming a
            // pillar that blocks her own view of the fight she just kicked it into.
            _fx.Scale = new Vector3(s, s * 0.20f, s);
        }

        // …and a ground ring on the actual radius, because even a correctly-sized whirl has soft edges and the player
        // needs to know exactly where the Doom stops. Same language as every other ground AoE in the game.
        var ringCol = DamageTypes.Col(DamageType.Curse);
        AddChild(new MeshInstance3D {
            Mesh = Vis.Torus(Radius * 0.965f, Radius),
            Position = new Vector3(0f, 0.06f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D {
                AlbedoColor = new Color(ringCol.R, ringCol.G, ringCol.B, 0.55f),
                EmissionEnabled = true, Emission = ringCol, EmissionEnergyMultiplier = 1.6f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            } });
        if (Game.DynLightRoom)
        {
            Game.DynLightAdd(); _lit = true;
            AddChild(new OmniLight3D { OmniRange = Radius * 0.9f, LightColor = DamageTypes.Col(DamageType.Curse), LightEnergy = 1.1f, Position = Vector3.Up * 1.2f });
        }
        Game.I?.Sfx?.Cast(DamageType.Curse);
    }
    private bool _lit = false;

    public override void _ExitTree()
    {
        All.Remove(this);
        if (_lit) { Game.DynLightRemove(); _lit = false; }
    }

    public override void _Process(double delta)
    {
        var g = Game.I;
        if (g == null || !g.SimActive) return;
        float dt = (float)delta;
        _t += dt;
        if (_t >= Dur) { Collapse(); return; }

        if (Remote) return;   // visual copy: it stands and spins, but banks nothing
        _tick += dt;
        if (_tick < Tick) return;
        float span = _tick; _tick = 0f;

        float eye = Radius * EyeFrac;
        long owner = g.LocalPeer;
        int n = 0;
        foreach (var e in g.Enemies.ToArray())
        {
            if (n >= Cap) break;
            // NOT filtered on Remote — on a client every foe is a proxy, and AddDoom already routes the application
            // to the host. Skipping them is what makes a Doom producer silently do nothing in co-op.
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            var d = e.GlobalPosition - GlobalPosition; d.Y = 0f;
            float dist = d.Length();
            if (dist > Radius + e.Radius) continue;
            n++;

            float amt = DoomRate * span;
            e.AddDoom(amt, owner);
            _banked += amt;

            if (dist <= eye && e.Flingable && !e.Remote)
            {
                // THE EYE THROWS. Only the inner core, and only foes that can be flung at all — a boss standing in the
                // middle must not jitter. Outward-and-up so they are spat clear rather than parked in the column.
                var outw = dist > 0.01f ? d / dist : Vector3.Forward;
                e.Fling(outw * 4.5f + Vector3.Up * FlingUp);
                _flung++;
            }
            else if (Rooting && dist > eye) e.Root(Tick * 1.4f);   // (EVO) the outer band drags
        }
    }

    private void Collapse()
    {
        var g = Game.I;
        if (Reap && !Remote && g != null)
        {
            int n = 0;
            foreach (var e in g.Enemies.ToArray())
            {
                if (n >= Cap) break;
                if (e == null || e.Dead || e.Remote || !GodotObject.IsInstanceValid(e) || !e.Doomed) continue;
                var d = e.GlobalPosition - GlobalPosition; d.Y = 0f;
                if (d.Length() > Radius + e.Radius) continue;
                e.DetonateDoom(1f, true);
                n++;
            }
        }
        g?.VfxRing(GlobalPosition, DamageTypes.Col(DamageType.Curse), Radius, 0.4f);
        QueueFree();
    }
}
