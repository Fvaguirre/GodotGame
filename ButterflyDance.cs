using Godot;
using System.Collections.Generic;

// ButterflyDance.cs — the Fae witch's first ultimate. A wide fae ring settles on the ground, butterflies drift through
// it, and she dissolves into a streak of pink light that zigzags the ring laying crossed and uncrossed slashes.
//
// EVERY SLASH IS A REAL DAMAGE INSTANCE along its line, and her streaking body damages on contact. That was a
// deliberate choice over the cheaper build (a field that ticks on a timer while the slashes are decoration): the
// slashes are the ability's whole read, so they have to be the thing that hurts. It also means her Wild Magic passive
// rolls per slash, which is where the ult's chaos comes from.
//
// The camera goes FIXED OVERHEAD for the duration and WASD slides the RING, not her — she is not steering a body any
// more, she is steering the dance floor. An over-the-shoulder camera was rejected because the far edge of a 14u ring
// leaves frame exactly when you need to see what you are cutting.
public partial class ButterflyDance : Node3D
{
    public const float BaseRadius = 14f;
    public const float BaseDur = 10f;
    public const float SlashesPerSec = 5f;
    public const float SlashLen = 8f;
    public const float SlashHalfW = 0.7f;
    public const float StreakSpeed = 28f;      // how fast she rips between waypoints
    public const float DriveSpeed = 3f;        // WASD slide of the whole ring
    public const float ContactIcd = 0.4f;      // per-foe cooldown on her streaking body
    public const float CamHeight = 30f;
    public const float AllyHaste = 1.5f;      // allied wardens + minions move x1.5 while she dances
    public const int   MaxSlashTargets = 16;   // AoE fan-out budget cap (see DEV_HANDOFF gotchas)

    public Player Caster;
    public float Radius = BaseRadius;
    public float Dur = BaseDur;
    public float SlashDmg = 20f, ContactDmg = 14f;
    public bool Remote = false;                // ally ghost: the ring and butterflies, no damage and no camera
    private float _ghostT = 1.2f;              // ghost only: freed if the owner stops refreshing it (they died / it ended)
    public void SetGhost(Vector3 at, float radius)
    {
        GlobalPosition = at;
        _ghostT = 1.2f;
        if (!Mathf.IsEqualApprox(radius, Radius) && radius > 0.5f) Radius = radius;
    }

    private float _t, _life, _slashT, _flutter;
    private Vector3 _wp;                       // current zigzag waypoint
    private bool _placed;                      // first frame? _Ready ran before our position was set — see _Process
    private readonly Dictionary<ulong, float> _contactCd = new();
    private readonly List<Node3D> _slashes = new();
    private Node3D _ring, _streak;
    private ShaderMaterial _slashMat, _mistMat;
    private MeshInstance3D _mistMesh;     // LIVE layer over the decal — churn, edge shimmer, slash wave
    private float _remeshT, _remeshAt;    // the ring slides with WASD, so the conforming mesh is rebuilt as it moves
    private Vector3 _remeshFrom;
    private float _pulseT = -1f;   // 0..1 wave rolling out from a slash landing
    private readonly List<Node3D> _flies = new();

    private static Shader _wingShader, _starShader, _mistShader;
    private static Shader MistShader() => _mistShader ??= GD.Load<Shader>("res://shaders/fae_mist.gdshader");
    private static Shader WingShader() => _wingShader ??= GD.Load<Shader>("res://shaders/fae_wing.gdshader");
    private static Shader StarShader() => _starShader ??= GD.Load<Shader>("res://shaders/fae_star.gdshader");

    public float Frac => Dur > 0f ? Mathf.Clamp(1f - _life / Dur, 0f, 1f) : 0f;

    public override void _Ready()
    {
        var col = DamageTypes.Col(DamageType.Fae);
        _ring = new Node3D();
        AddChild(_ring);

        // THE DANCE FLOOR — ONE layer: a terrain-CONFORMING disc running the live mist shader. It hugs hills (so it
        // cannot be sliced by a rock the way a flat quad was) and it animates (which a Decal cannot, since a decal
        // projects a static texture). A decal was tried underneath and removed: its emission is not masked by the
        // texture alpha, so it lit its whole projection box as a bright square around the ring.
        _mistMat = new ShaderMaterial { Shader = MistShader() };
        _mistMat.SetShaderParameter("tint", col);
        _mistMat.SetShaderParameter("rim_tint", col.Lerp(Colors.White, 0.6f));
        _mistMat.SetShaderParameter("gain", 1.0f);
        _mistMat.SetShaderParameter("density", 0.26f);   // light: the SLASHES stay the readable thing inside the ring
        _mistMat.SetShaderParameter("drift", 0.09f);
        _mistMat.SetShaderParameter("rim", 1.5f);   // this layer now draws the boundary itself
        _mistMat.SetShaderParameter("pulse", -1f);
        _mistMat.SetShaderParameter("pulse_amp", 0.7f);
        _mistMat.SetShaderParameter("quality", 1f);
        _mistMat.RenderPriority = 5;
        _mistMesh = new MeshInstance3D { MaterialOverride = _mistMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_mistMesh);

        _slashMat = new ShaderMaterial { Shader = WingShader() };
        _slashMat.SetShaderParameter("tint", col);
        _slashMat.SetShaderParameter("edge_tint", col.Lerp(Colors.White, 0.75f));
        _slashMat.SetShaderParameter("gain", 1.6f);
        _slashMat.SetShaderParameter("irid", 0.8f);
        _slashMat.SetShaderParameter("veins", 0.25f);
        _slashMat.SetShaderParameter("taper", 0.9f);
        _slashMat.SetShaderParameter("shimmer", 1f);
        _slashMat.SetShaderParameter("quality", 1f);
        _slashMat.RenderPriority = 6;

        // BUTTERFLIES. Authored wing shapes on the fae wing shader, not sprite motes — the ring is the ult's signature
        // and a cloud of glowing dots is the exact look the art direction forbids.
        var flyMat = new ShaderMaterial { Shader = WingShader() };
        flyMat.SetShaderParameter("tint", col);
        flyMat.SetShaderParameter("edge_tint", col.Lerp(Colors.White, 0.55f));
        flyMat.SetShaderParameter("gain", 1.1f);
        flyMat.SetShaderParameter("irid", 0.85f);
        flyMat.SetShaderParameter("veins", 0.7f);
        flyMat.SetShaderParameter("taper", 0.35f);
        flyMat.SetShaderParameter("shimmer", 1f);
        flyMat.SetShaderParameter("quality", 1f);
        flyMat.RenderPriority = 6;
        int n = 22;
        for (int i = 0; i < n; i++)
        {
            var b = new Node3D();
            float a = GD.Randf() * Mathf.Tau, rr = Mathf.Sqrt(GD.Randf()) * Radius * 0.92f;
            b.Position = new Vector3(Mathf.Cos(a) * rr, 0.8f + GD.Randf() * 3.2f, Mathf.Sin(a) * rr);
            for (int w = 0; w < 2; w++)   // two wings per butterfly, mirrored
            {
                var pivot = new Node3D();
                var mi = new MeshInstance3D
                {
                    Mesh = Vis.Quad(new Vector2(0.32f, 0.44f)),
                    MaterialOverride = flyMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                mi.Position = new Vector3(0, 0.22f, 0);
                mi.RotationDegrees = new Vector3(0, 0, w == 0 ? -90f : 90f);
                pivot.AddChild(mi);
                b.AddChild(pivot);
            }
            _ring.AddChild(b);
            _flies.Add(b);
        }

        // The streak is HER BODY, so a ghost must not build one: on an ally's screen the caster is already drawn by
        // their RemoteAvatar, and this node is positioned from Caster.GlobalPosition — which a ghost does not have, so
        // it would sit at the WORLD ORIGIN as a bright star with a light on it.
        if (!Remote)
        {
        // HER, AS A STREAK OF LIGHT. Begin() hides her body (FP model AND the tp3 floating avatar), so without this
        // the ult hid the witch and drew nothing in her place — the camera lifted, slashes appeared out of empty air,
        // and the thing you were supposedly controlling was invisible.
        _streak = new Node3D();
        Game.I.AddChild(_streak);
        var sMat = new ShaderMaterial { Shader = StarShader() };
        sMat.SetShaderParameter("tint", col);
        sMat.SetShaderParameter("core_tint", col.Lerp(Colors.White, 0.85f));
        sMat.SetShaderParameter("points", 6f);
        sMat.SetShaderParameter("spin", 2.4f);
        sMat.SetShaderParameter("gain", 1.9f);
        sMat.SetShaderParameter("irid", 0.7f);
        sMat.SetShaderParameter("sparkle", 1f);
        sMat.SetShaderParameter("quality", 1f);
        sMat.RenderPriority = 6;
        _streak.AddChild(new MeshInstance3D
        {
            Mesh = Vis.Quad(new Vector2(2.2f, 2.2f)),
            MaterialOverride = sMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        // long-lived trail: at 28 u/s this is what actually draws the zigzag as a path rather than a moving dot
        _streak.AddChild(Fx.Trail(col, 0.5f, 34, 0.75f, 0.3f));
        _streak.AddChild(new OmniLight3D { LightColor = col, LightEnergy = 2.6f, OmniRange = 10f });
        }

        // NOTE: do NOT pick the first waypoint here. Player does AddChild() and THEN sets GlobalPosition, so _Ready
        // runs while this node is still at the WORLD ORIGIN — a waypoint chosen now sits at (0,0,0) and she streaks
        // straight out of the ring toward the middle of the map. Deferred to the first _Process instead.
        if (!Remote) Game.I?.Sfx?.UltCast(GlobalPosition);
    }

    private Vector3 PickWaypoint()
    {
        float a = GD.Randf() * Mathf.Tau, rr = Mathf.Sqrt(GD.Randf()) * Radius * 0.88f;
        var p = GlobalPosition + new Vector3(Mathf.Cos(a) * rr, 0, Mathf.Sin(a) * rr);
        return new Vector3(p.X, Game.I != null ? Game.I.SurfaceHeight(p, p.Y + 4f) : p.Y, p.Z);
    }

    public override void _Process(double delta)
    {
        var g = Game.I;
        if (g == null || !g.SimActive) return;
        float dt = (float)delta;
        _t += dt; _life += dt; _flutter += dt * 13f;

        AnimateFlies(dt);
        AgeSlashes(dt);
        if (!Remote) GrantDanceHaste();
        // the conforming mesh is rebuilt as the ring slides — throttled, since it is ~500 verts
        _remeshT -= dt;
        if (_mistMesh != null && (_remeshT <= 0f || !_placed))
        {
            if (_remeshFrom.DistanceTo(GlobalPosition) > 0.35f || _mistMesh.Mesh == null)
            {
                _mistMesh.Mesh = Game.I.ConformDisc(GlobalPosition, Radius);
                _remeshFrom = GlobalPosition;
            }
            _remeshT = 0.15f;
        }
        if (_pulseT >= 0f)
        {
            _pulseT += dt * 1.7f;
            if (_pulseT >= 1f) _pulseT = -1f;
        }
        if (_mistMat != null) _mistMat.SetShaderParameter("pulse", _pulseT >= 0f ? _pulseT : -1f);

        // GHOSTS run the ring, the butterflies and the ALLY HASTE — they just own no damage, no camera and no body.
        // The haste has to live here rather than on the caster's machine: an ally's speed is simulated locally, so the
        // only way it can reach them is for their own copy of the ult to grant it.
        if (Remote)
        {
            _ghostT -= dt;
            if (_ghostT <= 0f) { QueueFree(); return; }
            GrantDanceHaste();
            return;
        }
        if (_life >= Dur) { End(); return; }
        // BAIL OUT ON ANYTHING THAT INTERRUPTS HER. The camera is TopLevel for the duration, so an exit path that
        // never runs End() leaves the view detached above an empty ring — a softlock, not a glitch. Downed is the
        // realistic case: she is immune to damage here, but a co-op revive state or a scripted teleport still ends it.
        if (Caster == null || !GodotObject.IsInstanceValid(Caster) || Caster.Downed) { End(); return; }

        DriveRing(dt);
        if (!_placed) { _placed = true; _wp = PickWaypoint(); }   // first frame: our real position is finally set
        Streak(dt);

        _slashT -= dt;
        if (_slashT <= 0f) { _slashT = 1f / Mathf.Max(0.5f, SlashesPerSec); Slash(); }
    }

    // THE DANCE HASTES THE COVEN. Not area-gated (unlike Heartbloom's shelter): the ring is a place SHE is working,
    // and tying an ally's speed to standing inside it would drag the team into the blender she is running.
    // Re-granted every frame with a short duration, so it simply lapses when the ult ends — nothing to unwind.
    private void GrantDanceHaste()
    {
        var g = Game.I; if (g == null) return;
        // each machine buffs ITS OWN warden + minions, which is the same pattern GroundField uses for wind zones
        var lp = g.Player;
        if (lp != null && GodotObject.IsInstanceValid(lp) && !lp.Downed) lp.GrantHaste(AllyHaste, 0.35f);
        if (Caster != null && GodotObject.IsInstanceValid(Caster) && Caster != lp) Caster.GrantHaste(AllyHaste, 0.35f);
        var owner = lp ?? Caster;
        if (owner != null && GodotObject.IsInstanceValid(owner))
            foreach (var t in owner.Ents.ToArray())
                if (t != null && GodotObject.IsInstanceValid(t)) t.GrantHaste(AllyHaste, 0.35f);
    }

    // WASD slides the whole ring. Read in WORLD axes off the camera's flat forward rather than off her body, because
    // she has no meaningful facing while she is a streak — steering by her body would spin the floor under the player.
    private void DriveRing(float dt)
    {
        Vector2 iv = Input.GetVector("move_left", "move_right", "move_forward", "move_back");
        if (iv.LengthSquared() < 0.0001f) return;
        var mv = new Vector3(iv.X, 0, iv.Y).Normalized() * DriveSpeed * dt;
        var np = GlobalPosition + mv;
        GlobalPosition = new Vector3(np.X, Game.I.SurfaceHeight(np, np.Y + 4f), np.Z);
    }

    // She rips between waypoints inside the ring. Her Player node is dragged along, so contact damage, the camera
    // target and anything else that reads her position all stay honest.
    private void Streak(float dt)
    {
        Vector3 here = Caster.GlobalPosition;
        Vector3 to = _wp - here; to.Y = 0f;
        if (to.Length() < 1.4f) { _wp = PickWaypoint(); to = _wp - here; to.Y = 0f; }
        if (to.LengthSquared() > 0.0001f)
        {
            Vector3 step = to.Normalized() * StreakSpeed * dt;
            Vector3 np = here + step;
            // set the position DIRECTLY — Player.Move() early-outs for the whole ult, so nothing is applying gravity
            // to fight us. TeleportReset would work too, but it also resets jumps/fall-grace every single frame.
            Caster.GlobalPosition = new Vector3(np.X, Game.I.SurfaceHeight(np, np.Y + 4f) + 0.6f, np.Z);
        }
        if (_streak != null && GodotObject.IsInstanceValid(_streak))
        {
            _streak.GlobalPosition = Caster.GlobalPosition + new Vector3(0, 1.1f, 0);
        }
        // HARD CONTAINMENT. The waypoints are all inside the ring, but she is being teleported at 28 u/s and the ring
        // is sliding under her at the same time — so clamp rather than trust. Leaving the circle mid-ult is the one
        // thing that cannot be allowed to happen: the camera is locked to the ring and she would vanish off-frame.
        {
            Vector3 off = Caster.GlobalPosition - GlobalPosition; off.Y = 0f;
            float lim = Radius * 0.94f;
            if (off.Length() > lim)
            {
                Vector3 cl = GlobalPosition + off.Normalized() * lim;
                Caster.GlobalPosition = new Vector3(cl.X, Game.I.SurfaceHeight(cl, Caster.GlobalPosition.Y + 4f) + 0.6f, cl.Z);
                _wp = PickWaypoint();   // and turn her back inward instead of grinding the edge
            }
        }

        // contact damage from the streak itself
        foreach (var e in Game.I.Enemies.ToArray())
        {
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            if (_contactCd.TryGetValue(e.GetInstanceId(), out float u) && _t < u) continue;
            if (!e.HitBy(Caster.GlobalPosition, 1.6f)) continue;
            _contactCd[e.GetInstanceId()] = _t + ContactIcd;
            Hit(e, ContactDmg);
        }
    }

    // One slash: a line laid across the ring. Crossed and uncrossed both come free from picking two independent
    // points — a fixed sweep pattern read as a machine, and this is meant to look like dancing.
    private void Slash()
    {
        var col = DamageTypes.Col(DamageType.Fae);
        Vector3 a = Caster.GlobalPosition;
        float ang = GD.Randf() * Mathf.Tau;
        Vector3 dir = new Vector3(Mathf.Cos(ang), 0, Mathf.Sin(ang));
        float len = SlashLen * (0.7f + GD.Randf() * 0.6f);
        Vector3 b = a + dir * len;

        // keep the cut inside the ring, or she carves the countryside
        Vector3 mid = (a + b) * 0.5f; Vector3 fromC = mid - GlobalPosition; fromC.Y = 0f;
        if (fromC.Length() > Radius) { b = a - dir * len; }

        SpawnSlashVfx(a, b, col);
        // ONE WAVE AT A TIME. She lands ~5 slashes a second; re-arming on each one meant the ring never got past the
        // middle before restarting, which read as a strobe rather than a wave.
        if (_pulseT < 0f) _pulseT = 0f;

        // damage everything within SlashHalfW of the segment, budget-capped
        int hits = 0;
        foreach (var e in Game.I.Enemies.ToArray())
        {
            if (hits >= MaxSlashTargets) break;
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            if (DistToSeg(e.GlobalPosition, a, b) > SlashHalfW + e.Radius) continue;
            hits++;
            Hit(e, SlashDmg);
        }
        Game.I.Sfx?.Impact(DamageType.Fae);
    }

    private void Hit(Enemy e, float dmg)
    {
        // EVERY slash of the Dance is a CRITICAL hit. The damage has to be multiplied HERE — Enemy.Hurt's `crit` flag
        // only drives the popup, the hit feedback and what ReportHit tells the other machines; it never scales the
        // number. Player.CritMult() is the shared curve (it carries the diminishing returns past +150%), so the ult
        // benefits from crit-damage stats without a second, divergent formula living in here.
        bool crit = Caster != null && GodotObject.IsInstanceValid(Caster);
        if (crit) dmg *= Caster.CritMult();
        Game.HurtCredit(e, dmg, DamageType.Fae, Caster, true, crit);
        if (Caster != null && GodotObject.IsInstanceValid(Caster))
        {
            Caster.OnHitDirect(e, e.Dead, dmg, DamageType.Fae);
            Caster.WildMagic(e);   // every slash is a Fae instance — her passive rolls on all of it
            Caster.Heal(dmg);      // the Dance feeds her: every point she deals during it comes back as health
        }
    }

    private static float DistToSeg(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a; ab.Y = 0f;
        Vector3 ap = p - a; ap.Y = 0f;
        float len2 = ab.LengthSquared();
        if (len2 < 0.0001f) return ap.Length();
        float t = Mathf.Clamp(ap.Dot(ab) / len2, 0f, 1f);
        return (ap - ab * t).Length();
    }

    private void SpawnSlashVfx(Vector3 a, Vector3 b, Color col)
    {
        Vector3 mid = (a + b) * 0.5f;
        float len = (b - a).Length();
        var n = new Node3D();
        Game.I.AddChild(n);
        n.GlobalPosition = mid + new Vector3(0, 0.9f, 0);
        var mi = new MeshInstance3D
        {
            Mesh = Vis.Quad(new Vector2(0.9f, len)),
            MaterialOverride = _slashMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        n.AddChild(mi);
        Vector3 d = (b - a); d.Y = 0f;
        if (d.LengthSquared() > 0.0001f) n.Rotation = new Vector3(Mathf.Pi * 0.5f, Mathf.Atan2(d.X, d.Z), 0);
        n.RotateObjectLocal(Vector3.Back, GD.Randf() * 0.5f - 0.25f);   // a little tilt so crossed pairs read as two cuts
        _slashes.Add(n);
        Fx.Sparks(b, col, 0.24f, 6, 5f);
    }

    private void AgeSlashes(float dt)
    {
        for (int i = _slashes.Count - 1; i >= 0; i--)
        {
            var s = _slashes[i];
            if (s == null || !GodotObject.IsInstanceValid(s)) { _slashes.RemoveAt(i); continue; }
            s.Scale = new Vector3(Mathf.Max(0.01f, s.Scale.X - dt * 2.6f), s.Scale.Y, 1f);
            if (s.Scale.X <= 0.02f) { _slashes.RemoveAt(i); s.QueueFree(); }
        }
    }

    private void AnimateFlies(float dt)
    {
        for (int i = 0; i < _flies.Count; i++)
        {
            var b = _flies[i];
            if (b == null || !GodotObject.IsInstanceValid(b)) continue;
            float ph = _flutter + i * 0.9f;
            float beat = Mathf.Sin(ph) * 55f;
            if (b.GetChildCount() >= 2)
            {
                (b.GetChild(0) as Node3D).RotationDegrees = new Vector3(beat, 0, 0);
                (b.GetChild(1) as Node3D).RotationDegrees = new Vector3(-beat, 0, 0);
            }
            b.Position += new Vector3(Mathf.Cos(ph * 0.3f + i) * dt * 0.6f, Mathf.Sin(ph * 0.5f + i) * dt * 0.5f, Mathf.Sin(ph * 0.27f + i) * dt * 0.6f);
            b.Rotation = new Vector3(0, ph * 0.25f, 0);
        }
    }

    private void End()
    {
        if (Caster != null && GodotObject.IsInstanceValid(Caster)) Caster.EndButterflyDance();
        for (int i = 0; i < _slashes.Count; i++) if (_slashes[i] != null && GodotObject.IsInstanceValid(_slashes[i])) _slashes[i].QueueFree();
        _slashes.Clear();
        if (_streak != null && GodotObject.IsInstanceValid(_streak)) _streak.QueueFree();
        _streak = null;
        QueueFree();
    }
}
