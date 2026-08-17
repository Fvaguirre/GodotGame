using Godot;
using System.Collections.Generic;

// FrozenShot.cs — an enemy projectile caught mid-air and encased in ice by the Frost witch's ABSOLUTE ZERO route.
//
// WHY IT IS ITS OWN NODE. The obvious implementation is a `Frozen` flag on EnemyBolt: stop the velocity, keep the
// node, swap the material. That fails on the two things the route actually needs. An EnemyBolt is host-authoritative
// and still counted as live enemy fire — a frozen one keeps registering in EnemyBolt.All, so the HUD keeps drawing an
// incoming-threat arrow at a shot that is no longer a threat, and the next intercept happily spends a charge freezing
// the same bolt again. Lifting it out into its own class kills the bolt outright and leaves behind an object with the
// only three behaviours that matter: it hangs, it can be shattered by frost, and it bursts.
//
// SHATTERED BY *ANY* FROST DAMAGE, which is the part that makes it a mechanic rather than a timer. FrostTouch is the
// one entry point; every frost source in her kit calls it (spear impact, beam tick, a rime armor burst, another
// shatter's splash) so she can pop it however she happens to be fighting, including by accident — which is the
// intended feel. Fed by her SpellArea (burst radius), SpellDur (how long it hangs) and Base() (burst damage) so the
// route keeps scaling with the cards she buys, per the route rules.
public partial class FrozenShot : Node3D
{
    // Live shots, so a frost source can find them without walking the whole scene tree.
    internal static readonly List<FrozenShot> All = new();

    public Player Src;
    public float Life = 10f;          // how long the ice holds before it melts harmlessly
    public float Burst = 40f;         // damage dealt in the area when it shatters
    public float Radius = 8f;         // ...and the radius that damage + the freeze covers
    public float FreezeStacks = 3f;   // freeze seeded into everything caught
    private bool _spent = false;
    private float _bob = 0f;
    private MeshInstance3D _ice;

    public override void _Ready()
    {
        All.Add(this);
        // A CHUNK OF ICE, not a glowing orb: it has to read as "inert, waiting to be broken" rather than as another
        // live projectile flying at her. Faceted and dim, with the trapped shot still glowing faintly inside.
        // COLOUR AND BRIGHTNESS ARE LOAD-BEARING HERE. The first build used DamageTypes.Col(Frost) — a very pale
        // blue — at emission 0.9 with a 2.2-energy core inside it, and on a Frost witch (who trails ambient snow)
        // the result was a small white blob indistinguishable from a snowflake. Same trap as every other pale
        // element emissive: it clips to flat white and the shape is gone. So: a SATURATED ice blue, emission low
        // enough to keep its facets, and a body big enough to read as a held object rather than a particle.
        var col = new Color(0.16f, 0.52f, 0.95f);
        _ice = new MeshInstance3D { Mesh = Vis.Sphere(0.95f, 1.9f, 8, 5) };
        var m = Game.ToonEmissive(col, 0.45f, 0f);
        if (m is StandardMaterial3D sm)
        {
            sm.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
            sm.AlbedoColor = new Color(col.R, col.G, col.B, 0.80f);
        }
        _ice.MaterialOverride = m;
        AddChild(_ice);
        // jagged shards frozen out of the surface — the silhouette is what says "encased", not the glow
        var shardMat = Game.ToonEmissive(new Color(0.30f, 0.68f, 1f), 0.7f, 0f);
        for (int i = 0; i < 7; i++)
        {
            float u = (i + 0.5f) / 7f, theta = u * Mathf.Tau * 3f, yy = 1f - 2f * u;
            float ring = Mathf.Sqrt(Mathf.Max(0f, 1f - yy * yy));
            var dir = new Vector3(Mathf.Cos(theta) * ring, yy, Mathf.Sin(theta) * ring);
            var shard = new MeshInstance3D { Mesh = Vis.Cylinder(0f, 0.16f, 0.7f), MaterialOverride = shardMat };
            shard.Position = dir * 0.72f;
            var axis = Vector3.Up.Cross(dir);
            shard.Basis = axis.LengthSquared() > 1e-5f ? new Basis(axis.Normalized(), Mathf.Acos(Mathf.Clamp(Vector3.Up.Dot(dir), -1f, 1f))) : Basis.Identity;
            _ice.AddChild(shard);
        }
        // the trapped shot, still lit inside the block — dim, or it blows the ice out from within
        var core = new MeshInstance3D { Mesh = Vis.Sphere(0.24f, 0.48f), MaterialOverride = Game.ToonEmissive(new Color(1f, 0.42f, 0.18f), 1.1f, 0f) };
        AddChild(core);
        if (Game.DynLightRoom)
        {
            Game.DynLightAdd(); _lit = true;
            AddChild(new OmniLight3D { OmniRange = 5.5f, LightColor = col, LightEnergy = 1.6f });
        }
        Game.I?.Sfx?.IceShatter(GlobalPosition, false);
    }
    private bool _lit = false;
    public override void _ExitTree()
    {
        All.Remove(this);
        if (_lit) { Game.DynLightRemove(); _lit = false; }
    }

    public override void _Process(double delta)
    {
        if (Game.I == null || !Game.I.SimActive) return;   // hold still while paused, like every other world object
        float dt = (float)delta;
        Life -= dt;
        _bob += dt;
        // it hangs, drifting very slightly, and spins — enough motion to read as suspended rather than as scenery
        if (_ice != null) _ice.Rotation = new Vector3(_bob * 0.4f, _bob * 0.7f, 0f);
        Position = new Vector3(Position.X, Position.Y + Mathf.Sin(_bob * 1.6f) * 0.0035f, Position.Z);
        // The last second is a visible warning that it is about to be wasted: the block pulses.
        if (_ice != null && Life < 1f) _ice.Scale = Vector3.One * (1f + Mathf.Sin(_bob * 22f) * 0.12f);
        if (Life <= 0f) Melt();
    }

    // Frost damage landed near a frozen shot — break it. Radius is the source's own reach; a spear's impact radius,
    // a beam's hit width. Returns true if anything actually shattered (the caller may want the feedback).
    public static bool FrostTouch(Vector3 at, float radius)
    {
        bool any = false;
        for (int i = All.Count - 1; i >= 0; i--)
        {
            var f = All[i];
            if (f == null || !GodotObject.IsInstanceValid(f) || f._spent) continue;
            if (f.GlobalPosition.DistanceTo(at) > radius + 1.2f) continue;
            f.Shatter(); any = true;
        }
        return any;
    }

    // THE PAYOFF: the ice goes off and everything in the area freezes solid.
    public void Shatter()
    {
        if (_spent) return; _spent = true;
        var g = Game.I;
        if (g == null) { QueueFree(); return; }
        var col = DamageTypes.Col(DamageType.Frost);
        float thresh = Src != null ? Src.FreezeThreshMul : 1f;
        float dur = Src != null ? Src.FrostDurBonus : 0f;
        foreach (var e in g.Enemies.ToArray())
        {
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            if (e.GlobalPosition.DistanceTo(GlobalPosition) > Radius + e.Radius) continue;
            if (Src != null) Game.HurtCredit(e, Burst, DamageType.Frost, Src, true);
            else e.Hurt(Burst, DamageType.Frost, true);
            // Seed PAST the threshold, not up to it: "instantly freezes all foes in its area" is the promise, and a
            // buildup that merely approaches the threshold would leave the tankiest foe in the pack walking.
            e.AddFreeze(e.FreezeThreshold * 1.05f + FreezeStacks, thresh, dur, true);
            e.HitFrom(GlobalPosition);
        }
        g.DamageWorld(GlobalPosition, Radius, Burst);
        g.SpawnFrostShatter(GlobalPosition, Radius * 0.5f);
        g.VfxRing(GlobalPosition, col, Radius, 0.45f);
        g.Sfx?.IceShatter(GlobalPosition);
        g.NetMgr?.BroadcastVfx(6, GlobalPosition, Vector3.Zero, Radius, 0f, col);
        QueueFree();
    }

    // Ran out of time: the ice just crumbles. No damage, no freeze — an intercept you never cashed is a wasted charge,
    // which is the whole reason the block pulses in its last second.
    private void Melt()
    {
        if (_spent) return; _spent = true;
        Game.I?.SpawnFrostShatter(GlobalPosition, 0.8f);
        QueueFree();
    }
}
