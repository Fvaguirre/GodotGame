using Godot;
using System.Collections.Generic;

// FaeBoomerang.cs — the Fae witch's primary. A faelight flies out along her aim, flips at the end of its reach, and
// comes back to HER LIVE POSITION, piercing and damaging everything on both legs.
//
// The hit set RESETS ON THE FLIP, which is the whole point: a foe caught on the way out is hit again on the way back,
// so lining a lane up through a pack is worth double. It does NOT reset per-frame, or a foe walking alongside the
// faelight would be shredded by a single leg.
//
// The return leg tracks her CURRENT position rather than the cast origin (owner's call). She is the fastest witch in
// the coven, so the way back is usually a long angled sweep across ground the way out never touched — the movement
// and the damage are the same decision.
public partial class FaeBoomerang : Node3D
{
    public const float Radius = 0.9f;      // hit radius
    public const float SpeedOut = 34f;
    public const float SpeedBack = 40f;    // snappier coming home than going out
    public const float CatchDist = 1.2f;   // close enough to her to be caught
    public const float MaxLife = 6f;       // hard backstop: she died / teleported / it lost her

    // ---- per-cast config, set by Player.FireFaeBoomerang ----
    public Player Caster;
    public Vector3 Dir = Vector3.Forward;  // horizontal-ish aim, normalized
    public float Range = 18f;
    public float Dmg = 5f;
    public bool Remote = false;            // ally ghost: flies the path, owns no damage

    private readonly List<Enemy> _hit = new();   // cleared on the flip
    private int _phase = 0;                      // 0 = outbound, 1 = returning
    private float _life, _spin, _travelled;
    private Vector3 _origin;
    private Node3D _ball;

    private Node3D _motes;
    private ShaderMaterial _petalMat;

    private static Shader _starShader, _wingShader;
    private static Shader StarShader() => _starShader ??= GD.Load<Shader>("res://shaders/fae_star.gdshader");
    private static Shader WingShader() => _wingShader ??= GD.Load<Shader>("res://shaders/fae_wing.gdshader");

    public override void _Ready()
    {
        var col = DamageTypes.Col(DamageType.Fae);
        _origin = GlobalPosition;
        _ball = new Node3D();
        AddChild(_ball);

        // THE HUB — an AUTHORED star billboard, not a glowing sphere (VISUAL_DIRECTION.md). It rides OUTSIDE _ball so
        // the pinwheel can spin without the billboard fighting it.
        var mat = new ShaderMaterial { Shader = StarShader() };
        mat.SetShaderParameter("tint", col);
        mat.SetShaderParameter("core_tint", col.Lerp(Colors.White, 0.8f));
        mat.SetShaderParameter("points", 6f);
        mat.SetShaderParameter("spin", 1.6f);
        mat.SetShaderParameter("gain", 1.5f);
        mat.SetShaderParameter("irid", 0.6f);
        mat.SetShaderParameter("sparkle", 1f);
        mat.SetShaderParameter("quality", 1f);
        mat.RenderPriority = 6;
        AddChild(new MeshInstance3D
        {
            Mesh = Vis.Quad(new Vector2(1.5f, 1.5f)),
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        // FOUR PETALS in a pinwheel around the travel axis. Spinning geometry is what makes a thrown object read as
        // thrown — the old version had no rotation cue at all, so it just slid through the air.
        _petalMat = new ShaderMaterial { Shader = WingShader() };
        _petalMat.SetShaderParameter("tint", col);
        _petalMat.SetShaderParameter("edge_tint", col.Lerp(Colors.White, 0.7f));
        _petalMat.SetShaderParameter("gain", 1.15f);
        _petalMat.SetShaderParameter("irid", 0.75f);
        _petalMat.SetShaderParameter("veins", 0.5f);
        _petalMat.SetShaderParameter("taper", 0.55f);
        _petalMat.SetShaderParameter("shimmer", 1f);
        _petalMat.SetShaderParameter("quality", 1f);
        _petalMat.RenderPriority = 6;
        for (int i = 0; i < 4; i++)
        {
            var arm = new Node3D { RotationDegrees = new Vector3(0, 0, i * 90f) };
            var mi = new MeshInstance3D
            {
                Mesh = Vis.Quad(new Vector2(0.42f, 0.8f)),
                MaterialOverride = _petalMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            mi.Position = new Vector3(0, 0.4f, 0);       // root at the hub, tip outward
            arm.AddChild(mi);
            _ball.AddChild(arm);
        }

        // three smaller stars chasing the hub — they give the eye something to track through the flip. Stars, not
        // sphere motes: three glowing balls orbiting a fourth is exactly the look the art direction forbids.
        _motes = new Node3D();
        AddChild(_motes);
        var moteMat = new ShaderMaterial { Shader = StarShader() };
        moteMat.SetShaderParameter("tint", col);
        moteMat.SetShaderParameter("core_tint", col.Lerp(Colors.White, 0.7f));
        moteMat.SetShaderParameter("points", 4f);
        moteMat.SetShaderParameter("spin", -2.2f);
        moteMat.SetShaderParameter("gain", 1.1f);
        moteMat.SetShaderParameter("irid", 0.7f);
        moteMat.SetShaderParameter("sparkle", 1f);
        moteMat.SetShaderParameter("quality", 1f);
        moteMat.RenderPriority = 6;
        for (int i = 0; i < 3; i++)
        {
            var m = new MeshInstance3D
            {
                Mesh = Vis.Quad(new Vector2(0.5f, 0.5f)),
                MaterialOverride = moteMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            float a = i / 3f * Mathf.Tau;
            m.Position = new Vector3(Mathf.Cos(a) * 0.62f, 0, Mathf.Sin(a) * 0.62f);
            _motes.AddChild(m);
        }

        AddChild(Fx.Trail(col, 0.34f, 26, 0.6f, 0.5f));
        AddChild(new OmniLight3D { LightColor = col, LightEnergy = 1.8f, OmniRange = 8f });
        VfxPlay.Attach("fx_fae_boomerang", this, col, 2.5f);
    }

    public override void _Process(double delta)
    {
        var g = Game.I;
        if (g == null || !g.SimActive) return;
        float dt = (float)delta;
        _life += dt;
        _spin += dt * 13f;
        // the pinwheel spins about its own travel axis, so face the petals along the flight and roll them around it
        if (_ball != null)
        {
            Vector3 fwd = _phase == 0 ? Dir : (Caster != null && GodotObject.IsInstanceValid(Caster)
                ? (Caster.GlobalPosition + new Vector3(0, 1.1f, 0) - GlobalPosition).Normalized() : Dir);
            // the petals sit in the hub's local XY plane, so aligning local Z with the flight makes the travel
            // direction the spin axis — a pinwheel boring through the air rather than a disc sliding sideways
            if (fwd.LengthSquared() > 0.001f)
            {
                _ball.Basis = Basis.LookingAt(fwd, Vector3.Up);
                _ball.RotateObjectLocal(Vector3.Back, _spin);
            }
        }
        if (_motes != null) _motes.Rotation = new Vector3(0, -_spin * 0.7f, 0);
        if (_life > MaxLife) { Free(); return; }

        if (_phase == 0)
        {
            float step = SpeedOut * dt;
            GlobalPosition += Dir * step;
            _travelled += step;
            if (_travelled >= Range) Flip();
        }
        else
        {
            if (Caster == null || !GodotObject.IsInstanceValid(Caster)) { Free(); return; }
            Vector3 home = Caster.GlobalPosition + new Vector3(0, 1.1f, 0);
            Vector3 to = home - GlobalPosition;
            if (to.Length() <= CatchDist) { Catch(); return; }
            GlobalPosition += to.Normalized() * SpeedBack * dt;
        }

        Sweep();
        SweepSurfaces();
        SweepWorld(dt);
    }

    // BREAKABLES + WATER. Every other witch's primary is a Bolt, and Bolt already does this (Bolt.cs:367) — she is the
    // one witch outside FiresBolts, so her left click sailed through pumpkins and over ponds without touching either.
    // Throttled rather than per-frame: DamageWorld walks the whole Smashables list, and at 34 u/s a 0.06s tick still
    // samples every ~2u of flight, which is finer than the props are wide.
    private float _worldT;
    private void SweepWorld(float dt)
    {
        if (Remote) return;
        var g = Game.I; if (g == null) return;
        _worldT -= dt;
        if (_worldT > 0f) return;
        _worldT = 0.06f;
        g.DamageWorld(GlobalPosition, Radius, Dmg);
        g.GlowFlowersNear(GlobalPosition, Radius + 1.5f);
        g.WaterTouch(GlobalPosition, 0.35f);   // self-gates: only ripples when actually over water and low enough
    }

    // The flip: a small flare so the reversal is legible, and the hit set clears so the return leg scores fresh.
    private void Flip()
    {
        _phase = 1;
        _hit.Clear();
        _markedWall = false;   // the way back scores fresh on geometry too, not just on foes
        if (!Remote)
        {
            Fx.Sparks(GlobalPosition, DamageTypes.Col(DamageType.Fae), 0.3f, 10, 5f);
            Game.I?.Sfx?.Cast(DamageType.Fae);
        }
    }

    private void Catch()
    {
        if (!Remote) Fx.Sparks(GlobalPosition, DamageTypes.Col(DamageType.Fae), 0.22f, 6, 4f);
        Free();
    }

    private void Sweep()
    {
        if (Remote) return;
        var g = Game.I;
        foreach (var e in g.Enemies.ToArray())
        {
            // NOT filtered on e.Remote — see FaeGuardian; HurtCredit routes a client's hit to the host.
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            if (_hit.Contains(e)) continue;
            if (!e.HitBy(GlobalPosition, Radius)) continue;
            _hit.Add(e);
            Game.HurtCredit(e, Dmg, DamageType.Fae, Caster, true);
            // OnHitDirect_NORMAL_, not OnHitDirect. This is her PRIMARY: OnHitDirect registers as a CHARGED hit, which
            // pays no S.ManaGain — so her left-click returned zero mana while every other witch's primary funds their
            // next charge. Same reason the Gale punch uses this overload.
            if (Caster != null && GodotObject.IsInstanceValid(Caster)) { Caster.OnHitDirectNormal(e, e.Dead, Dmg, DamageType.Fae); Caster.WildMagic(e); }
            // The impact lands on the FOE'S NEAR FACE, normal pointing back down the faelight's travel, so the rosette
            // faces the way the hit came from. The mark itself cannot ride the foe (a Decal is world-space and would
            // smear as it walks), so it stamps the ground under the impact — the trace stays where the fight happened.
            Vector3 hitAt = e.GlobalPosition + new Vector3(0, e.Radius * 0.6f, 0);
            Vector3 back = -Travel();
            g.FaeImpact(hitAt, back, 1f);
            g.Sfx?.Impact(DamageType.Fae);
        }
    }

    // Current heading — outbound is the cast aim, inbound is whatever line it is riding home on.
    private Vector3 Travel()
    {
        if (_phase == 0) return Dir;
        if (Caster == null || !GodotObject.IsInstanceValid(Caster)) return Dir;
        Vector3 to = Caster.GlobalPosition + new Vector3(0, 1.1f, 0) - GlobalPosition;
        return to.LengthSquared() > 1e-6f ? to.Normalized() : Dir;
    }

    // SURFACES. The world here is analytic blockers, not a physics scene, so this probes the point it is about to
    // occupy rather than raycasting. Flight is deliberately NOT altered — the faelight still pierces on through, and
    // making it carom would be a gameplay change nobody asked for. One mark per surface per leg (_markedWall), or
    // sliding along a wall stamps a rosette every frame.
    private bool _markedWall;
    private void SweepSurfaces()
    {
        if (Remote) return;
        var g = Game.I; if (g == null) return;

        // ground first: on a rising slope the faelight ploughs into the hill rather than into any blocker
        float gy = g.SurfaceHeight(GlobalPosition, GlobalPosition.Y);
        if (GlobalPosition.Y <= gy + Radius * 0.5f)
        {
            // Over a pond, "ground" is the BED. Scorching a rosette onto the bottom of a pond reads as a bug; the
            // ripple from SweepWorld is the correct interaction with water, so let that be the whole of it.
            if (gy < World.WaterLevel) return;
            if (!_markedWall) { _markedWall = true; g.FaeImpact(new Vector3(GlobalPosition.X, gy + 0.02f, GlobalPosition.Z), Vector3.Up, 0.9f); }
            return;
        }
        // Touching, NOT Obstructed: the latter is the bounce test and skips anything thinner than a wall, so the
        // faelight sailed through every tree in the grove without leaving a mark.
        if (FaeSkip.Touching(GlobalPosition, out Vector2 n2))
        {
            if (_markedWall) return;
            _markedWall = true;
            var nrm = new Vector3(n2.X, 0f, n2.Y);
            g.FaeImpact(GlobalPosition, nrm.LengthSquared() > 1e-6f ? nrm.Normalized() : -Travel(), 0.9f);
            return;
        }
        _markedWall = false;   // clear of geometry again — the next surface may be marked
    }
}
