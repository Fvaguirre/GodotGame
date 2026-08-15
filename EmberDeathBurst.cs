using Godot;

// EmberDeathBurst.cs — a Living Bomb's death eruption. When an Ember-marked foe dies with Z Living Bomb stacks, it detonates
// Z times, ~0.2s apart, at the spot it died — each blast damaging nearby foes for a slice of the dead foe's MAX hp (chains
// through the horde). Host/solo owns the damage; each blast broadcasts its ember-burst VFX/SFX so allies see the whole string.
public partial class EmberDeathBurst : Node3D
{
    private int _left;
    private float _radius, _perBlast, _t = 0f;
    // (KILL CREDIT) the peer whose burn branded this Living Bomb. The burst is spawned host-side out of Enemy.Die, so
    // it has no local caster to point at — crediting Game.I.Player here would hand a client's bomb to the host.
    private long _owner = 0L;

    public void Init(Vector3 pos, int stacks, float radius, float perBlast, long owner = 0L)
    {
        _owner = owner;
        VfxPlay.Add("fx_ember_death", pos, DamageTypes.Col(DamageType.Ember), radius);   // a Living Bomb going off
        GlobalPosition = pos; _left = stacks; _radius = radius; _perBlast = perBlast;
        Detonate();   // first blast fires immediately at the origin
    }

    public override void _Process(double delta)
    {
        if (Game.I == null || !Game.I.SimActive) return;
        _t -= (float)delta;
        if (_left > 0) { if (_t <= 0f) Detonate(); }
        else if (_t <= -0.4f) QueueFree();
    }

    // One blast. EVERY blast still fires and still deals its full damage — the stacking is the mechanic. What changed is
    // the cost of getting there: the target sweep no longer allocates a fresh copy of the enemy list per blast (a
    // whole-pack cascade is hundreds of blasts, so that was hundreds of array copies plus the GC behind them), and the
    // ground ring only draws on the first blast, since blasts 2..Z redraw it at the identical spot and radius.
    private static readonly System.Collections.Generic.List<Enemy> _hits = new();   // reused scratch — allocation-free after the first blast
    private bool _rangDown = false;

    private void Detonate()
    {
        _left--; _t = 0.2f;   // next blast in ~0.2s
        Vector3 pos = GlobalPosition;
        // Collect first, THEN damage: Hurt can kill, and a kill can mutate Enemies mid-sweep. This is what the old
        // ToArray() was buying — same safety, no allocation.
        _hits.Clear();
        var list = Game.I.Enemies;
        for (int i = 0; i < list.Count; i++)
        {
            var o = list[i];
            if (o == null || o.Dead || !GodotObject.IsInstanceValid(o)) continue;
            float dx = o.GlobalPosition.X - pos.X, dz = o.GlobalPosition.Z - pos.Z;
            float rr = _radius + o.Radius;
            if (dx * dx + dz * dz < rr * rr) _hits.Add(o);   // squared compare — no sqrt per foe per blast
        }
        for (int i = 0; i < _hits.Count; i++)
        {
            var o = _hits[i];
            if (o != null && !o.Dead && GodotObject.IsInstanceValid(o)) Game.HurtCredit(o, _perBlast, DamageType.Ember, _owner, true);
        }
        Game.I.DamageWorld(pos, _radius, _perBlast);
        Game.I.SpawnEmberBurst(pos + Vector3.Up * 0.4f, _radius * (0.85f + 0.1f * _left));   // broadcasts kind 21 → allies see each blast
        if (!_rangDown) { _rangDown = true; Game.I.VfxRing(pos, DamageTypes.Col(DamageType.Ember), _radius * 1.2f, 0.4f); }
        Game.I.Sfx?.ModEmber(pos);   // networked ember boom — every blast still cracks, so the stack count stays audible
    }
}
