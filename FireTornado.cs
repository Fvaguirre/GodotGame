using Godot;

// FireTornado.cs — the Ember witch's CATACLYSM route. Every 75 combo a firenado tears out in front of her, hunts
// the densest part of the crowd, burns everything it touches and throws them.
//
// THE BODY IS THE PACK'S `VFX_Tornado_hell_fire` scene, instanced directly. That asset is already in the project
// (bound to the `fx_firewall` slot in data/vfx_choices.json), and it is the fire tornado the design asked for. It is
// NOT routed through VfxPlay because VfxPlay slots are authored compositions chosen in the VFX lab and stored in
// generated JSON — inventing a slot would mean hand-editing 7000 lines of generated data. If the scene is ever moved
// the funnel falls back to `Cyclone.TornadoMat`, the shared tornado shader the wind cyclone and boss vortex use, so
// this can never render as nothing.
//
// IT HUNTS. A tornado that walks in a straight line is a dodge; one that steers toward the biggest knot of enemies
// is a threat you have to break up. Retargeting is a coarse O(n) density scan on a slow cadence, not per frame.
public partial class FireTornado : Node3D
{
    public Player Src;
    public float Life = 5f;         // seconds (already scaled by the caster's SpellDur)
    public float Radius = 4.5f;     // ...and by SpellArea
    public float Dps = 10f;         // direct damage per second inside the funnel
    public float BurnPer = 1f, BurnBomb = 10f;
    public int Flung = 0;           // (HARNESS) monotonic count of foes it has thrown

    private const float Speed = 7f;
    private const float Retarget = 0.6f;
    private float _retargetT = 0f, _tickT = 0f, _spin = 0f;
    private Vector3 _goal;
    private Node3D _funnel;
    private readonly System.Collections.Generic.HashSet<ulong> _flung = new();

    public override void _Ready()
    {
        _goal = GlobalPosition;
        var col = DamageTypes.Col(DamageType.Ember);
        var packed = GD.Load<PackedScene>("res://assets/vfx/scenes/tornado/VFX_Tornado_hell_fire.tscn");
        if (packed != null)
        {
            var inst = packed.Instantiate<Node3D>();
            if (inst != null)
            {
                _funnel = inst;
                AddChild(_funnel);
                // The composition is authored at roughly a 3u funnel; scale it to whatever her area cards bought.
                float k = Mathf.Clamp(Radius / 3f, 0.3f, 4f);
                _funnel.Scale = new Vector3(k, k, k);
            }
        }
        if (_funnel == null)
        {
            // Fallback: the shared tornado shader, tinted to fire. Two counter-whipping layers, same as Cyclone.
            _funnel = new Node3D();
            AddChild(_funnel);
            var outer = new MeshInstance3D { Mesh = Vis.Cylinder(Radius * 1.05f, Radius * 0.30f, 9f), MaterialOverride = Cyclone.TornadoMat(col, 2.4f) };
            outer.Position = new Vector3(0, 4.5f, 0);
            _funnel.AddChild(outer);
            var inner = new MeshInstance3D { Mesh = Vis.Cylinder(Radius * 0.62f, Radius * 0.16f, 8.4f), MaterialOverride = Cyclone.TornadoMat(col.Lerp(new Color(1f, 0.85f, 0.35f), 0.5f), 3.6f) };
            inner.Position = new Vector3(0, 4.2f, 0);
            _funnel.AddChild(inner);
        }
        if (Game.DynLightRoom)
        {
            Game.DynLightAdd(); _lit = true;
            AddChild(new OmniLight3D { OmniRange = Radius * 3f, LightColor = col, LightEnergy = 2.6f, Position = new Vector3(0, 2.5f, 0) });
        }
        Game.I?.Sfx?.Thunder();
    }
    private bool _lit = false;
    public override void _ExitTree() { if (_lit) { Game.DynLightRemove(); _lit = false; } }

    public override void _Process(double delta)
    {
        var g = Game.I;
        if (g == null || !g.SimActive) return;
        float dt = (float)delta;
        Life -= dt;
        if (Life <= 0f) { Dissipate(); return; }

        _spin += dt * 5f;
        if (_funnel != null && GodotObject.IsInstanceValid(_funnel)) _funnel.Rotation = new Vector3(0, _spin, 0);

        _retargetT -= dt;
        if (_retargetT <= 0f) { _retargetT = Retarget; _goal = DensestPoint(); }

        Vector3 to = _goal - GlobalPosition; to.Y = 0f;
        float d = to.Length();
        if (d > 0.4f) GlobalPosition += (to / d) * Speed * dt;
        float gy = g.SurfaceHeight(GlobalPosition, GlobalPosition.Y);
        GlobalPosition = new Vector3(GlobalPosition.X, gy, GlobalPosition.Z);

        _tickT -= dt;
        if (_tickT <= 0f) { _tickT = 0.25f; Grind(0.25f); }
    }

    // The centre of the biggest knot of enemies within a generous search. A plain "nearest foe" would let one straggler
    // drag it away from the fight, which is the opposite of what a crowd-clearing tornado is for.
    private Vector3 DensestPoint()
    {
        var g = Game.I;
        var foes = g.Enemies.ToArray();
        Vector3 best = GlobalPosition; int bestN = 0;
        float scan = 45f, clump = 9f;
        foreach (var a in foes)
        {
            if (a == null || a.Dead || !GodotObject.IsInstanceValid(a)) continue;
            if (a.GlobalPosition.DistanceTo(GlobalPosition) > scan) continue;
            int n = 0; Vector3 sum = Vector3.Zero;
            foreach (var b in foes)
            {
                if (b == null || b.Dead || !GodotObject.IsInstanceValid(b)) continue;
                if (b.GlobalPosition.DistanceTo(a.GlobalPosition) > clump) continue;
                n++; sum += b.GlobalPosition;
            }
            if (n > bestN) { bestN = n; best = sum / Mathf.Max(1, n); }
        }
        return bestN > 0 ? best : GlobalPosition;
    }

    private void Grind(float span)
    {
        var g = Game.I;
        var col = DamageTypes.Col(DamageType.Ember);
        foreach (var e in g.Enemies.ToArray())
        {
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            var flat = new Vector2(e.GlobalPosition.X - GlobalPosition.X, e.GlobalPosition.Z - GlobalPosition.Z);
            if (flat.Length() > Radius + e.Radius) continue;
            if (Src != null && GodotObject.IsInstanceValid(Src)) Game.HurtCredit(e, Dps * span, DamageType.Ember, Src, true);
            else e.Hurt(Dps * span, DamageType.Ember, true);
            e.AddBurn(1f, BurnPer, BurnBomb, 0f, g.LocalPeer != 0 ? (int)g.LocalPeer : 0);   // "constant burn to all in its area"
            // THROWN, once each. Re-flinging every tick would pin a foe in the air permanently and make the funnel a
            // stunlock rather than a hazard; one throw per foe per tornado keeps it a shove.
            if (_flung.Add(e.GetInstanceId()))
            {
                var away = new Vector3(flat.X, 0f, flat.Y);
                away = away.LengthSquared() > 0.01f ? away.Normalized() : Vector3.Forward;
                e.Fling(away * 6f + Vector3.Up * 12f);
                Flung++;
            }
        }
        g.DamageWorld(GlobalPosition, Radius, Dps * span);
        if (GD.Randf() < 0.5f) g.SpawnEmberBurst(GlobalPosition + Vector3.Up * (1f + GD.Randf() * 3f), Radius * 0.5f);
    }

    private void Dissipate()
    {
        Game.I?.VfxRing(GlobalPosition, DamageTypes.Col(DamageType.Ember), Radius, 0.5f);
        Game.I?.SpawnEmberBurst(GlobalPosition + Vector3.Up * 1.5f, Radius);
        QueueFree();
    }
}
