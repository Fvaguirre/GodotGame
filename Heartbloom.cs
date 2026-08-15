using Godot;
using System.Collections.Generic;

// Heartbloom.cs — the Fae witch's third ultimate. A great fae flower unfurls just in front of her; as its petals open
// it breathes shimmering pink mist down into a wide circle. Allies inside regain mana; enemies inside are burned for
// a share of their max HP every second and are GUARANTEED a Wild Magic curse on each tick.
//
// ANCHORED WHERE CAST, not following her — it is a place the team fights around and falls back into, and a speedster
// dragging the safe zone away from her own party is exactly the failure the anchored version avoids.
//
// TWO CAPS THAT MATTER:
//  • %MAX-HP IS CAPPED ON BOSSES. 5%/s for 13s is 65% of a boss's bar for standing still. Bosses and minibosses take
//    BossFrac instead, the same precedent Arcane Storm set.
//  • THE GUARANTEED PROC EXCLUDES THE HEAL ROLL and is budget-capped per tick. A support ult that mends the boss it
//    is meant to be killing, once a second, is a trap rather than a downside.
public partial class Heartbloom : Node3D
{
    public const float BaseDur = 13f;
    public const float BaseRadius = 12f;
    public const float BaseMana = 0.75f;      // per second, to every ally inside (and her)
    public const float TierMana = 1.5f;
    public const float HpFrac = 0.05f;        // 5% max HP per tick to normal foes
    public const float BossFrac = 0.015f;     // 1.5% to bosses/minibosses
    public const float ResistBonus = 0.20f;   // ADDITIVE on top of whatever resist the warden already has
    public const float Tick = 1f;
    public const int   MaxTickTargets = 8;    // AoE fan-out budget cap (see DEV_HANDOFF gotchas)
    // THE SEQUENCE IS THE POINT: rise as a closed bud, THEN open downward, THEN breathe the mist out. Running them
    // together (the old build) meant the mist was already down before anything had visibly opened, so nothing read as
    // cause and effect.
    public const float GrowTime = 1.7f;       // bud rises to full height
    public const float BloomTime = 1.5f;      // petals unfurl DOWNWARD
    public const float MistFill = 2.2f;       // mist pours out and fills the circle
    public const float StemH = 7.0f;          // tall enough to command a 12u field
    public const float HeadScale = 2.3f;
    public const int   StemSegs = 9;          // segments the stalk is chained from, so it can CURVE and sway

    public Player Caster;
    public float Dur = BaseDur;
    public float Radius = BaseRadius;
    public float ManaPerSec = BaseMana;
    public bool Remote = false;

    private float _life, _tickT, _sway;
    private Node3D _flower, _head, _stem;
    private readonly List<Node3D> _segs = new();   // chained stalk segments (each parents the next → a real curve)
    private ShaderMaterial _stemMat;
    private readonly List<Node3D> _petals = new();
    private readonly List<Node3D> _leaves = new();
    private ShaderMaterial _petalMat, _coreMat, _mistMat;
    private MeshInstance3D _mistMesh;
    private GpuParticles3D _fall;
    private float _pulseT = -1f;   // 0..Tick while a damage wave is rolling; <0 = none

    private static Shader _wingShader, _starShader, _stemShader, _mistShader;
    private static Shader MistShader() => _mistShader ??= GD.Load<Shader>("res://shaders/fae_mist.gdshader");
    private static Shader StemShader() => _stemShader ??= GD.Load<Shader>("res://shaders/fae_stem.gdshader");
    private static Shader WingShader() => _wingShader ??= GD.Load<Shader>("res://shaders/fae_wing.gdshader");
    private static Shader StarShader() => _starShader ??= GD.Load<Shader>("res://shaders/fae_star.gdshader");

    public float Frac => Dur > 0f ? Mathf.Clamp(1f - _life / Dur, 0f, 1f) : 0f;

    public override void _Ready()
    {
        var col = DamageTypes.Col(DamageType.Fae);
        Game.I?.SpawnGroundSigil(GlobalPosition, Radius, col, net: false);

        // THE GROUND LAYER — one terrain-conforming disc running the live mist shader: churn, boundary and the damage
        // wave. Decals were tried underneath and removed; their emission lit the whole projection box as a bright
        // square. Heartbloom is anchored, so this mesh is built ONCE.
        _mistMat = new ShaderMaterial { Shader = MistShader() };
        _mistMat.SetShaderParameter("tint", col);
        _mistMat.SetShaderParameter("rim_tint", col.Lerp(Colors.White, 0.55f));
        _mistMat.SetShaderParameter("gain", 1.0f);
        _mistMat.SetShaderParameter("density", 0f);
        _mistMat.SetShaderParameter("drift", 0.06f);
        _mistMat.SetShaderParameter("rim", 0f);
        _mistMat.SetShaderParameter("pulse", -1f);
        _mistMat.SetShaderParameter("pulse_amp", 1f);
        _mistMat.SetShaderParameter("quality", 1f);
        _mistMat.RenderPriority = 5;
        _mistMesh = new MeshInstance3D { MaterialOverride = _mistMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_mistMesh);

        _flower = new Node3D();
        AddChild(_flower);
        _flower.Position = new Vector3(0, 0.05f, 0);

        // THE STALK — a CHAIN of segments, each parented to the one below, so a few degrees of lean per link adds up
        // to a real curve and the whole thing sways as one. A single straight cylinder is what made it read as a pole.
        _stemMat = new ShaderMaterial { Shader = StemShader() };
        _stemMat.SetShaderParameter("tint", col);
        _stemMat.SetShaderParameter("core_tint", col.Lerp(Colors.White, 0.72f));
        _stemMat.SetShaderParameter("gain", 1.25f);
        _stemMat.SetShaderParameter("flow", 1.4f);
        _stemMat.SetShaderParameter("bands", 7f);
        _stemMat.SetShaderParameter("rim_pow", 2.2f);
        _stemMat.SetShaderParameter("quality", 1f);
        _stemMat.RenderPriority = 6;

        _stem = new Node3D();
        _flower.AddChild(_stem);
        float segLen = StemH / StemSegs;
        Node3D parent = _stem;
        for (int i = 0; i < StemSegs; i++)
        {
            float k = i / (float)(StemSegs - 1);
            var seg = new Node3D { Position = i == 0 ? Vector3.Zero : new Vector3(0, segLen, 0) };
            // lean grows toward the top → a gentle S rather than a uniform arc
            seg.RotationDegrees = new Vector3(Mathf.Sin(k * 3.1f) * 5.5f, 0, Mathf.Cos(k * 2.2f) * 4.0f);
            var mesh = new MeshInstance3D
            {
                Mesh = Vis.Cylinder(Mathf.Lerp(0.20f, 0.07f, (i + 1) / (float)StemSegs),   // tapers toward the bloom
                                    Mathf.Lerp(0.20f, 0.07f, i / (float)StemSegs), segLen, 8),
                MaterialOverride = _stemMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            mesh.Position = new Vector3(0, segLen * 0.5f, 0);
            seg.AddChild(mesh);
            parent.AddChild(seg);
            parent = seg;
            _segs.Add(seg);
        }

        // FRONDS on the WING shader, not the stem material. The old "leaves" wore a painterly material on a bare quad,
        // which has no silhouette of its own — so they rendered as literal rectangles stuck to the pole.
        var frondMat = new ShaderMaterial { Shader = WingShader() };
        frondMat.SetShaderParameter("tint", col);
        frondMat.SetShaderParameter("edge_tint", col.Lerp(Colors.White, 0.5f));
        frondMat.SetShaderParameter("gain", 0.95f);
        frondMat.SetShaderParameter("irid", 0.55f);
        frondMat.SetShaderParameter("veins", 0.9f);
        frondMat.SetShaderParameter("taper", 0.25f);
        frondMat.SetShaderParameter("shimmer", 1f);
        frondMat.SetShaderParameter("quality", 1f);
        frondMat.RenderPriority = 6;
        for (int i = 0; i < 4; i++)
        {
            int at = 1 + i * 2;
            if (at >= _segs.Count) break;
            var arm = new Node3D { RotationDegrees = new Vector3(0, i * 95f + 25f, 0) };
            var lf = new MeshInstance3D
            {
                Mesh = Vis.Quad(new Vector2(0.55f, 1.5f)),
                MaterialOverride = frondMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            lf.Position = new Vector3(0, 0.75f, 0);
            lf.RotationDegrees = new Vector3(0, 0, 58f);   // sweep out and DOWN, the way a drooping frond hangs
            arm.AddChild(lf);
            _segs[at].AddChild(arm);
            _leaves.Add(arm);
        }

        // THE HEAD rides the LAST segment, so the curve and sway carry it without any position maths
        _head = new Node3D { Position = new Vector3(0, segLen, 0), Scale = Vector3.One * HeadScale };
        _segs[_segs.Count - 1].AddChild(_head);

        // EIGHT PETALS on the authored wing shader, unfurling outward. They start closed (folded up along the stem)
        // and rotate down as the bloom opens — the unfurl IS the cast animation, so it has to be geometry, not a fade.
        _petalMat = new ShaderMaterial { Shader = WingShader() };
        _petalMat.SetShaderParameter("tint", col);
        _petalMat.SetShaderParameter("edge_tint", col.Lerp(Colors.White, 0.6f));
        _petalMat.SetShaderParameter("gain", 1.2f);
        _petalMat.SetShaderParameter("irid", 0.7f);
        _petalMat.SetShaderParameter("veins", 0.8f);
        _petalMat.SetShaderParameter("taper", 0.4f);
        _petalMat.SetShaderParameter("shimmer", 1f);
        _petalMat.SetShaderParameter("quality", 1f);
        _petalMat.RenderPriority = 6;
        // two whorls: an outer ring of 8 and an inner ring of 5 that opens later — one flat ring of petals was the
        // "basic" read; real blooms are layered
        for (int w = 0; w < 2; w++)
        {
            int n2 = w == 0 ? 8 : 5;
            for (int i = 0; i < n2; i++)
            {
                var arm = new Node3D { RotationDegrees = new Vector3(0, i * (360f / n2) + (w == 0 ? 0f : 22f), 0) };
                var pivot = new Node3D();
                float len = w == 0 ? 2.6f : 1.7f;
                var mi = new MeshInstance3D
                {
                    Mesh = Vis.Quad(new Vector2(w == 0 ? 1.5f : 1.0f, len)),
                    MaterialOverride = _petalMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                mi.Position = new Vector3(0, len * 0.5f, 0);
                pivot.AddChild(mi);
                pivot.Position = new Vector3(0, 0.15f, 0);
                arm.AddChild(pivot);
                _head.AddChild(arm);
                _petals.Add(pivot);
            }
        }

        // the heart of the flower — an authored star, not a glowing ball
        _coreMat = new ShaderMaterial { Shader = StarShader() };
        _coreMat.SetShaderParameter("tint", col);
        _coreMat.SetShaderParameter("core_tint", col.Lerp(Colors.White, 0.85f));
        _coreMat.SetShaderParameter("points", 8f);
        _coreMat.SetShaderParameter("spin", 0.35f);
        _coreMat.SetShaderParameter("gain", 1.5f);
        _coreMat.SetShaderParameter("irid", 0.55f);
        _coreMat.SetShaderParameter("sparkle", 1f);
        _coreMat.SetShaderParameter("quality", 1f);
        _coreMat.RenderPriority = 6;
        var core = new MeshInstance3D
        {
            Mesh = Vis.Quad(new Vector2(1.9f, 1.9f)),
            MaterialOverride = _coreMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        core.Position = new Vector3(0, 0.35f, 0);
        _head.AddChild(core);

        _head.AddChild(new OmniLight3D { LightColor = col, LightEnergy = 2.6f, OmniRange = Radius * 0.9f });

        // motes falling FROM the head down into the mist — the visual link between the flower and its ground layer
        // motes pour FROM the open bloom down into the mist. Emitting is switched OFF until the flower has actually
        // opened (see _Process) — mist arriving before anything unfurled is what broke the cause-and-effect read.
        _fall = Fx.Trail(col, 0.5f, 54, 3.0f, -0.85f);
        _fall.Emitting = false;
        _head.AddChild(_fall);

        if (!Remote) Game.I?.Sfx?.UltCast(GlobalPosition);
    }

    public override void _Process(double delta)
    {
        var g = Game.I;
        if (g == null || !g.SimActive) return;
        float dt = (float)delta;
        _life += dt; _sway += dt;

        // ---- THE THREE PHASES ------------------------------------------------------------------------------------
        // grow (closed bud rises) -> bloom (petals unfurl DOWNWARD) -> mist (pours out and fills the circle).
        float grow  = Mathf.Clamp(_life / GrowTime, 0f, 1f);
        float bloom = Mathf.Clamp((_life - GrowTime) / BloomTime, 0f, 1f);
        float mist  = Mathf.Clamp((_life - GrowTime - BloomTime) / MistFill, 0f, 1f);
        float growE  = 1f - Mathf.Pow(1f - grow, 3f);
        float bloomE = 1f - Mathf.Pow(1f - bloom, 3f);

        // the stalk rises: each segment scales up in turn so it visibly grows from the ground rather than popping in
        if (_stem != null)
        {
            _stem.Scale = new Vector3(1f, Mathf.Lerp(0.08f, 1f, growE), 1f);
            for (int i = 0; i < _segs.Count; i++)
            {
                float k = i / (float)Mathf.Max(1, _segs.Count - 1);
                // sway travels UP the chain with a lag, so the top whips a little behind the base
                float ph = _sway * 1.15f - k * 1.1f;
                float amp = 1.4f + k * 2.2f;
                _segs[i].RotationDegrees = new Vector3(
                    Mathf.Sin(k * 3.1f) * 5.5f + Mathf.Sin(ph) * amp * 0.35f, 0f,
                    Mathf.Cos(k * 2.2f) * 4.0f + Mathf.Cos(ph * 0.9f) * amp * 0.35f);
            }
        }

        // PETALS OPEN DOWNWARD, and only once the bud has finished rising. -95 is furled up along the stalk; the outer
        // whorl swings past horizontal to +128 so it hangs, and the inner whorl trails behind it and stops shallower.
        for (int i = 0; i < _petals.Count; i++)
        {
            bool inner = i >= 8;
            float e2 = inner ? Mathf.Clamp((bloomE - 0.3f) / 0.7f, 0f, 1f) : bloomE;
            float droop = Mathf.Sin(_sway * 1.3f + i * 0.6f) * 4f * e2;
            _petals[i].RotationDegrees = new Vector3(Mathf.Lerp(-95f, inner ? 96f : 128f, e2) + droop, 0, 0);
        }
        if (_head != null) _head.Scale = Vector3.One * HeadScale * Mathf.Lerp(0.22f, 1f, growE);
        for (int i = 0; i < _leaves.Count; i++)
            _leaves[i].RotationDegrees = new Vector3(0, i * 95f + 25f + Mathf.Sin(_sway * 1.1f + i) * 6f, 0);

        // the mist only starts AFTER the bloom is open, then fills the circle
        if (_fall != null) _fall.Emitting = bloom >= 0.75f;
        if (_mistMesh != null && _mistMesh.Mesh == null) _mistMesh.Mesh = Game.I.ConformDisc(GlobalPosition, Radius);
        if (_mistMat != null)
        {
            _mistMat.SetShaderParameter("density", 0.62f * mist);
            _mistMat.SetShaderParameter("rim", Mathf.Max(bloomE * 0.5f, mist));
            _mistMat.SetShaderParameter("pulse", _pulseT >= 0f ? Mathf.Clamp(_pulseT / Mathf.Max(0.05f, Tick * 0.85f), 0f, 1f) : -1f);
        }
        if (_pulseT >= 0f) { _pulseT += dt; if (_pulseT / Mathf.Max(0.05f, Tick * 0.85f) >= 1f) _pulseT = -1f; }

        if (_life >= Dur) { End(); return; }

        // A GHOST STILL SHELTERS. Mana and the +resist are granted to whoever is standing here on THIS machine, so an
        // ally only ever receives them from their own copy — the caster cannot hand a buff to a remote simulation.
        // Damage stays owner-only below, so nothing is double-applied.
        GrantMana(dt);
        if (Remote) return;
        _tickT -= dt;
        if (_tickT <= 0f) { _tickT = Tick; _pulseT = 0f; DoTick(); }   // the wave starts WITH the damage, not near it
    }

    // Allies bid through the same non-stacking path FaeSkip's fields use, so standing in a Heartbloom AND a fae ring
    // pays the higher of the two rather than both. The SHELTER (+resist) is granted here too — it is area-gated, so it
    // has to be re-granted every frame you are inside and simply lapses a beat after you step out.
    private void GrantMana(float dt)
    {
        var g = Game.I;
        if (!Remote && Caster != null && GodotObject.IsInstanceValid(Caster) && Flat(Caster.GlobalPosition) <= Radius)
            { Caster.BidFieldMana(ManaPerSec); Caster.GrantResistBonus(ResistBonus, 0.3f); }   // the caster shelters too
        var lp = g.Player;
        if (lp != null && lp != Caster && GodotObject.IsInstanceValid(lp) && Flat(lp.GlobalPosition) <= Radius)
            { lp.BidFieldMana(ManaPerSec); lp.GrantResistBonus(ResistBonus, 0.3f); }
    }

    private void DoTick()
    {
        var g = Game.I;
        var col = DamageTypes.Col(DamageType.Fae);
        int hits = 0;
        foreach (var e in g.Enemies.ToArray())
        {
            if (hits >= MaxTickTargets) break;
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            if (Flat(e.GlobalPosition) > Radius + e.Radius) continue;
            hits++;
            float frac = e.IsBoss ? BossFrac : HpFrac;   // IsBoss covers minibosses too
            float dmg = e.MaxHp * frac;
            Game.HurtCredit(e, dmg, DamageType.Fae, Caster, true);
            if (Caster != null && GodotObject.IsInstanceValid(Caster))
            {
                // PERSISTENT: one placed flower ticking on up to MaxTickTargets foes was 8 finisher charges a second.
                // It now pays once per second like every other placed source, and only when it actually hits.
                Caster.OnHitPersistent(e, e.Dead, dmg, DamageType.Fae);
                // GUARANTEED Wild Magic — bypasses the roll and the per-foe cooldown. The heal outcome is included.
                if (!e.Dead) Caster.ApplyWildMagic(e, noHeal: Caster.Wyrd);   // the heal roll rides along unless Wyrd was taken
            }
            Fx.Sparks(e.GlobalPosition + new Vector3(0, e.Radius * 0.8f, 0), col, 0.24f, 6, 4f);
        }
        g.Sfx?.Impact(DamageType.Fae);
    }

    private float Flat(Vector3 p)
    {
        return new Vector2(p.X - GlobalPosition.X, p.Z - GlobalPosition.Z).Length();
    }

    private void End()
    {
        if (Caster != null && GodotObject.IsInstanceValid(Caster)) Caster.EndHeartbloom();
        Fx.Sparks(GlobalPosition + new Vector3(0, 2f, 0), DamageTypes.Col(DamageType.Fae), 0.5f, 20, 6f);
        QueueFree();
    }
}
