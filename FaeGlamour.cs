using Godot;
using System.Collections.Generic;

// FaeGlamour.cs — the Fae witch's second ultimate. Fairy-dust puffs bloom around her and illusions of the witch step
// out of them, running the ring at random and flinging a Legendary Fae Skip at the densest knot of enemies in range.
//
// THE CONCURRENCY CAP IS THE WHOLE DESIGN CONSTRAINT. A Legendary Fae Skip carries both evolutions — Merry Dance
// (a 4th bounce) and Changeling (every earlier field erupts again as it expires) — so ONE cast is four fields. Six
// illusions firing every 2s for 13s is ~35 casts, i.e. ~120 live GroundFields, which is straight through the AoE
// fan-out budget that froze multiplayer once before. The owner's number: at most TWO Fae Skips in flight at a time
// (= 8 fields being laid). An illusion whose turn comes up while two are airborne simply waits — the stagger IS the
// cap, so it needs no separate throttle.
public partial class FaeGlamour : Node3D
{
    public const float BaseDur = 13f;
    public const int   BaseCount = 2;
    public const int   MaxCount = 6;
    public const float BaseCadence = 2.5f;
    public const float FastCadence = 2.0f;
    public const float RingRadius = 20f;
    public const int   MaxConcurrentSkips = 2;   // owner's cap — see the header
    public const float SeekRange = 34f;
    public const float ClusterR = 7f;            // radius the "densest knot" is scored over

    public Player Caster;
    public float Dur = BaseDur;
    public int Count = BaseCount;
    public float Cadence = BaseCadence;
    public float SkipDmg = 30f;
    public bool Remote = false;

    private float _life;
    private readonly List<Illusion> _illusions = new();
    private int _live;   // Fae Skips currently in flight, decremented by their own expiry timer

    public float Frac => Dur > 0f ? Mathf.Clamp(1f - _life / Dur, 0f, 1f) : 0f;

    public const int IllusionOrbs = 4;   // VISUAL-ONLY guardians per illusion — see the note in Spawn()

    private class Illusion
    {
        public Node3D Node;
        public FloatingAvatar Model;
        public float Fire;        // seconds until this one wants to cast
        public Vector3 Target;    // where it is running to
        public float Repick;
        public readonly List<FaeGuardian> Orbs = new();
    }

    public override void _Ready()
    {
        var col = DamageTypes.Col(DamageType.Fae);
        for (int i = 0; i < Count; i++)
        {
            var n = new Node3D();
            AddChild(n);
            float a = i / (float)Count * Mathf.Tau;
            n.Position = new Vector3(Mathf.Cos(a) * 3f, 0, Mathf.Sin(a) * 3f);

            // HER ACTUAL THIRD-PERSON SELF. Player.UseFloatingAvatar is true, so the body you see in tp3 is the
            // disembodied dress/hat/hands avatar — NOT the old procedural WitchModel puppet, which for witch 9 has no
            // authored mesh at all and falls back to primitives. An illusion of her has to be built the same way she
            // is, or it reads as a different character. Same scale and facing as Player's tp3 spawn.
            var m = new FloatingAvatar();
            n.AddChild(m);
            m.Build(9);
            m.Scale = Vector3.One * 2.15f;
            m.Rotation = new Vector3(0f, Mathf.Pi, 0f);   // front is +Z; turn it so the avatar faces its travel
            m.MakeIllusion(col);   // translucent, self-lit, shadowless — fae light in her shape, not a second witch
            var il = new Illusion
            {
                Node = n, Model = m,
                // STAGGERED from the first frame: an even fraction of the cadence apart, so they never volley
                Fire = Cadence * (i / (float)Mathf.Max(1, Count)),
                Target = n.GlobalPosition, Repick = 0f,
            };

            // EACH ILLUSION CARRIES HER RING — but VISUAL-ONLY (Remote), and that distinction is the whole point.
            // A guardian's real cost is its per-frame collision sweep; Remote orbs skip it entirely and cost only
            // their transform, so the illusions read unmistakably as her without adding any collision work.
            var ghostBatch = new FaeBatch { Left = Dur + 1f };
            for (int k = 0; k < IllusionOrbs; k++)
            {
                var o = new FaeGuardian { Caster = Caster, Batch = ghostBatch, Slot = k, Remote = true, OrbitCenter = n };
                Game.I.AddChild(o);
                il.Orbs.Add(o);
            }

            _illusions.Add(il);
            Fx.Sparks(n.GlobalPosition + new Vector3(0, 1.2f, 0), col, 0.4f, 16, 6f);
        }
        if (!Remote) Game.I?.Sfx?.UltCast(GlobalPosition);
    }

    public override void _Process(double delta)
    {
        var g = Game.I;
        if (g == null || !g.SimActive) return;
        float dt = (float)delta;
        _life += dt;

        // the ring rides her, so the illusions follow her around the fight
        if (Caster != null && GodotObject.IsInstanceValid(Caster)) GlobalPosition = Caster.GlobalPosition;

        for (int i = 0; i < _illusions.Count; i++)
        {
            var il = _illusions[i];
            if (il.Node == null || !GodotObject.IsInstanceValid(il.Node)) continue;

            // wander inside the ring
            il.Repick -= dt;
            if (il.Repick <= 0f || il.Node.GlobalPosition.DistanceTo(il.Target) < 1.5f)
            {
                il.Repick = 1.2f + GD.Randf() * 1.6f;
                float a = GD.Randf() * Mathf.Tau, rr = Mathf.Sqrt(GD.Randf()) * RingRadius * 0.5f;
                il.Target = GlobalPosition + new Vector3(Mathf.Cos(a) * rr, 0, Mathf.Sin(a) * rr);
            }
            Vector3 to = il.Target - il.Node.GlobalPosition; to.Y = 0f;
            if (to.LengthSquared() > 0.01f)
            {
                Vector3 step = to.Normalized() * 7f * dt;
                Vector3 np = il.Node.GlobalPosition + step;
                il.Node.GlobalPosition = new Vector3(np.X, g.SurfaceHeight(np, np.Y + 4f), np.Z);
                il.Node.Rotation = new Vector3(0, Mathf.Atan2(to.X, to.Z), 0);
            }
            il.Model?.Animate(dt, to.LengthSquared() > 0.01f ? 1f : 0f);

            if (Remote) continue;
            il.Fire -= dt;
            if (il.Fire <= 0f)
            {
                // THE CAP. Not a throttle bolted on afterwards — the illusion just holds its cast and retries shortly,
                // so the ult self-limits without ever looking like it stopped working.
                if (_live >= MaxConcurrentSkips) { il.Fire = 0.25f; continue; }
                if (CastSkip(il)) il.Fire = Cadence;
                else il.Fire = 0.4f;   // nothing in range — check again soon rather than burning the cadence
            }
        }

        if (_life >= Dur) End();
    }

    // Aim at the largest cluster: score every candidate by how many foes sit within ClusterR of it. This is what makes
    // the illusions feel like they are playing the fight rather than shooting the nearest thing.
    private bool CastSkip(Illusion il)
    {
        var g = Game.I;
        Enemy best = null; int bestN = 0;
        var foes = g.Enemies.ToArray();
        foreach (var e in foes)
        {
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            if (e.GlobalPosition.DistanceTo(il.Node.GlobalPosition) > SeekRange) continue;
            int n = 0;
            foreach (var o in foes)
            {
                if (o == null || o.Dead || !GodotObject.IsInstanceValid(o)) continue;
                if (o.GlobalPosition.DistanceTo(e.GlobalPosition) <= ClusterR) n++;
            }
            if (n > bestN) { bestN = n; best = e; }
        }
        if (best == null) return false;

        Vector3 from = il.Node.GlobalPosition + new Vector3(0, 1.2f, 0);
        Vector3 dir = best.GlobalPosition - from; dir.Y = 0f;
        if (dir.LengthSquared() < 0.01f) return false;
        dir = dir.Normalized();
        il.Node.Rotation = new Vector3(0, Mathf.Atan2(dir.X, dir.Z), 0);
        il.Model?.SetCast(1f, 0f);   // the avatar throws its cast pose as it looses the Fae Skip

        var pts = new List<Vector3>(); var bnc = new List<bool>();
        // Merry Dance is baked in: BaseHops + 1. These are Legendary casts by definition, not copies of her build.
        FaeSkip.SolvePath(from, dir, FaeSkip.HopLen, FaeSkip.BaseHops + 1, pts, bnc);
        var sk = new FaeSkip
        {
            Pts = pts.ToArray(), Bounce = bnc.ToArray(),
            PassDmg = SkipDmg * 0.6f, NovaDmg = SkipDmg,
            FieldRadius = 5f, FieldDur = 6f, FieldSlow = 0.30f, AllyMana = 0.10f,
            Changeling = 1,            // the earlier fields erupt as they expire
            Src = Caster, OwnerPeer = (int)(Game.I?.LocalPeer ?? 0L),
        };
        Game.I.AddChild(sk);

        _live++;
        // release the slot when the flight is over. The FIELDS outlive this — they are bounded by the cap on how many
        // casts can ever be in the air at once, not by tracking each field.
        var timer = GetTree().CreateTimer(1.6f);
        timer.Timeout += () => { _live = Mathf.Max(0, _live - 1); };

        Fx.Sparks(from, DamageTypes.Col(DamageType.Fae), 0.3f, 8, 5f);
        return true;
    }

    private void End()
    {
        if (Caster != null && GodotObject.IsInstanceValid(Caster)) Caster.EndGlamour();
        foreach (var il in _illusions)
        {
            if (il.Node != null && GodotObject.IsInstanceValid(il.Node))
                Fx.Sparks(il.Node.GlobalPosition + new Vector3(0, 1.2f, 0), DamageTypes.Col(DamageType.Fae), 0.35f, 12, 5f);
            // the ghost orbs are parented to the WORLD (so they orbit smoothly), not to the illusion — freeing this
            // node would leave them spinning around a corpse forever
            foreach (var o in il.Orbs) if (o != null && GodotObject.IsInstanceValid(o)) o.QueueFree();
            il.Orbs.Clear();
        }
        QueueFree();
    }
}
