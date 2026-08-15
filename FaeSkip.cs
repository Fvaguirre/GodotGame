using Godot;
using System.Collections.Generic;

// FaeSkip.cs — the FAE finisher. A sparkling faelight skips across the ground in a series of low arcs, passing
// THROUGH every foe it touches (damaging + tagging each once per hop) and leaving a fae field at each bounce that
// badly slows enemies, burns them slowly, and feeds standing allies mana. On the final bounce every tagged foe is
// dragged to the landing point, and after a short window a pillar of faelight erupts out of the field.
//
// THE PATH IS SOLVED AT CAST TIME, not stepped per frame. Three reasons, in order of how much trouble they'd cause:
//   1. MULTIPLAYER. The caster owns the damage but every ally renders a ghost, and Blockers are rebuilt per-chunk
//      around each machine's OWN player — a distant ally may not have the geometry loaded at all. A re-simulated path
//      would diverge and the ghost's nova would erupt somewhere the real one didn't. Solving once and broadcasting the
//      polyline makes every machine fly an identical arc.
//   2. A bad path can be REJECTED before anything spawns (see the degenerate guard in SolvePath).
//   3. The next bouncing ability calls SolvePath instead of re-deriving the deflection rules.
//
// WALLS STEER, THEY DO NOT MIRROR. Only near-vertical geometry deflects; the turn is clamped so the faelight can never
// carom back into the caster; terrain NEVER deflects (landing on it is the entire point of the ability). The colliders
// in data/colliders.json are approximations of the art, so the failure mode of a bad one has to be mild — with these
// rules it degrades into "it flew straight", never into pinball.
public partial class FaeSkip : Node3D
{
    // ---- path/tuning constants (all cheap to retune; hop length is the one that changes how the ability reads) ----
    public const float HopLen = 13f;          // per hop. Fields are 5u RADIUS, so 13 leaves a ~3u gap between their
                                              // edges — distinct pools rather than one smeared corridor.
    // (BALANCE) 3 -> 2. At 3 it laid a 39u corridor of slow+mana off one cast, which made Merry Dance (its own +1
    // bounce evo) read as a rounding error and left nothing for the perk tree to sell. Two bounces is the floor of
    // the fantasy — it still SKIPS — and every source of "+1 bounce" now visibly changes the shape of the cast.
    public const int   BaseHops = 2;
    public const float HopTime = 0.42f;       // seconds per hop
    public const float ArcH = 2.4f;           // apex above the ground mid-hop. Deliberately LOW: the trace collides
                                              // with anything taller than WallMinY, so a high arc would visibly sail
                                              // over walls it then bounced off.
    public const float DragWindow = 0.6f;     // gather time between the last bounce and the nova
    public const float MaxTurnDeg = 100f;     // total heading change allowed within one hop
    public const int   MaxDeflects = 2;       // per hop — stops a corner turning into a pinball table
    public const float TraceStep = 0.5f;
    public const float TraceY = 1.2f;         // height the horizontal trace runs at
    public const float WallMinY = 1.8f;       // shorter than this is a step/low pad, not a wall (EnemyBolt's threshold)
    public const float MinDeflectRadius = 1.5f;   // thin trunks are passed THROUGH. The grove is dense with tree
                                                  // blockers; deflecting off every sapling made the path unreadable,
                                                  // which is the exact thing the steering rules exist to prevent.
    public const int   NovaMaxTargets = 24;   // AoE fan-out budget cap (see DEV_HANDOFF gotchas)

    // ---- per-cast config, set by Player.FinFaeSkip ----
    public Vector3[] Pts;        // solved polyline; [0] is the muzzle
    public bool[] Bounce;        // parallel to Pts: true = a bounce (drops a field), false = a mid-air deflection
    public float PassDmg = 20f, NovaDmg = 40f;
    // AllyMana is per SECOND, against a 2-mana bar (3 on the Fae witch) — 0.2 refilled a default bar in 10s from a
    // single finisher cast, before her primary, her ring or Heartbloom paid anything. Halved to 0.10.
    public float FieldDmg = 1f, FieldRadius = 5f, FieldDur = 6f, FieldSlow = 0.30f, AllyMana = 0.10f;
    public int Changeling = 0;  // Evo B stacks: the non-final fields also erupt when they expire
    public Player Src;
    public int OwnerPeer = 0;
    public bool Remote = false;  // ally ghost: flies the identical path, owns no damage and drops no fields

    private readonly List<Vector3[]> _hops = new();
    private readonly List<Enemy> _tagged = new();      // struck by the faelight → dragged in at the end
    private readonly List<Enemy> _hitThisHop = new();  // reset per hop, so three passes = three hits
    // (Evo B Changeling) each earlier field erupts again WHEN IT EXPIRES, which is many seconds after the faelight
    // itself is spent — so the node outlives the flight purely to fire these.
    private struct LateNova { public Vector3 At; public float T; public float R; }
    private readonly List<LateNova> _late = new();
    private int _hop = 0;
    private float _u = 0f, _dragT = 0f, _life = 0f, _spark = 0f;
    private int _phase = 0;      // 0 = flying, 1 = dragging, 2 = lingering (waiting on Changeling)
    private float _dragSpeed = 24f;
    private float _lastR = 0f;   // the FINAL field's post-SpellArea radius — the nova sizes off the real field, not the unscaled constant
    private Vector3 _end;
    private Node3D _ball;
    private OmniLight3D _light;

    private static Color Col => DamageTypes.Col(DamageType.Fae);
    // Shaders are loaded once and shared — each instance builds its own ShaderMaterial (it animates its own uniforms)
    // but they all point at the same compiled Shader resource.
    private static Shader _colShader, _brShader, _orbShader;
    private static Shader ColumnShader() => _colShader ??= GD.Load<Shader>("res://shaders/fae_column.gdshader");
    private static Shader BurstShader() => _brShader ??= GD.Load<Shader>("res://shaders/fae_burst.gdshader");
    private static Shader OrbShader() => _orbShader ??= GD.Load<Shader>("res://shaders/fae_orb.gdshader");

    // (HARNESS) last owned cast's observable state. STATIC because the faelight frees itself the moment it's spent —
    // by the time a scenario wants to assert on the nova, the node is gone.
    public static int DbgBounces, DbgTagged, DbgNovas, DbgDeflects;
    public static Vector3 DbgNovaAt;
    public static Vector3[] DbgPath = System.Array.Empty<Vector3>();
    public static bool[] DbgBounceFlags = System.Array.Empty<bool>();
    public static void DbgReset() { DbgBounces = DbgTagged = DbgNovas = DbgDeflects = 0; DbgNovaAt = Vector3.Zero; }

    // ================= path solving =================

    // Solves the whole skip up front. `pts[0]` is the muzzle; every later entry is either a mid-hop DEFLECTION
    // (bounce=false, the arc bends there) or a BOUNCE (bounce=true, a field drops there).
    public static void SolvePath(Vector3 origin, Vector3 heading, float hopLen, int hops, List<Vector3> pts, List<bool> bounce)
    {
        pts.Clear(); bounce.Clear();
        Vector3 h = new Vector3(heading.X, 0f, heading.Z);
        h = h.LengthSquared() > 1e-4f ? h.Normalized() : Vector3.Forward;
        Vector3 cur = new Vector3(origin.X, 0f, origin.Z);
        float lastY = origin.Y;
        pts.Add(Ground(cur, ref lastY)); bounce.Add(false);

        for (int hop = 0; hop < hops; hop++)
        {
            float remain = hopLen, turned = 0f;
            int deflects = 0;
            while (remain > 0.01f)
            {
                float moved = 0f; bool hit = false; Vector2 n = Vector2.Zero;
                while (moved < remain)
                {
                    float stp = Mathf.Min(TraceStep, remain - moved);
                    Vector3 nxt = cur + h * stp;
                    float probeY = lastY;
                    Vector3 probe = Ground(nxt, ref probeY);
                    if (Obstructed(new Vector3(nxt.X, probe.Y + TraceY, nxt.Z), out n)) { hit = true; break; }
                    cur = nxt; moved += stp;
                }
                remain -= moved;
                // No wall, or we've already bent as far as one hop is allowed to — finish this hop straight.
                if (!hit || deflects >= MaxDeflects || turned >= MaxTurnDeg - 0.01f) { cur += h * remain; break; }
                pts.Add(Ground(cur, ref lastY)); bounce.Add(false);
                h = ClampTurn(h, n, ref turned);
                deflects++;
            }
            cur = ClampToWorld(cur);
            pts.Add(Ground(cur, ref lastY)); bounce.Add(true);
        }

        // Degenerate guard: if the geometry folded the path back on itself, throw it away and use clean straight hops.
        // Cheap insurance — with the turn clamp this should be unreachable, which is exactly when a guard earns its keep.
        Vector3 last = pts[pts.Count - 1];
        if (new Vector2(last.X - origin.X, last.Z - origin.Z).Length() < hopLen * 0.75f)
        {
            pts.Clear(); bounce.Clear();
            lastY = origin.Y;
            pts.Add(Ground(new Vector3(origin.X, 0f, origin.Z), ref lastY)); bounce.Add(false);
            for (int i = 1; i <= hops; i++)
            {
                Vector3 p = ClampToWorld(new Vector3(origin.X, 0f, origin.Z) + h * hopLen * i);
                pts.Add(Ground(p, ref lastY)); bounce.Add(true);
            }
        }
    }

    private static Vector3 Ground(Vector3 p, ref float lastY)
    {
        var g = Game.I;
        float y = g != null ? g.SurfaceHeight(new Vector3(p.X, lastY, p.Z), lastY) : 0f;
        lastY = y;
        return new Vector3(p.X, y, p.Z);
    }

    private static Vector3 ClampToWorld(Vector3 p)
    {
        var flat = new Vector2(p.X, p.Z);
        float lim = World.WorldRadius - 3f;
        if (flat.Length() <= lim) return p;
        flat = flat.Normalized() * lim;
        return new Vector3(flat.X, p.Y, flat.Y);
    }

    // Reflect off the surface, then CLAMP how far the heading is allowed to swing. A true mirror off a wall you are
    // standing against sends the faelight straight back through your own face, which reads as broken every single time.
    private static Vector3 ClampTurn(Vector3 h, Vector2 n2, ref float turned)
    {
        var n = new Vector3(n2.X, 0f, n2.Y);
        if (n.LengthSquared() < 1e-6f) return h;
        n = n.Normalized();
        Vector3 r = h - 2f * h.Dot(n) * n;
        if (r.LengthSquared() < 1e-6f) return h;
        r = r.Normalized();
        float ang = Mathf.RadToDeg(h.SignedAngleTo(r, Vector3.Up));
        float allow = Mathf.Max(0f, MaxTurnDeg - turned);
        float use = Mathf.Clamp(ang, -allow, allow);
        turned += Mathf.Abs(use);
        return h.Rotated(Vector3.Up, Mathf.DegToRad(use)).Normalized();
    }

    // Is this point inside something VERTICAL? Terrain is never consulted — it's the floor, not a wall, and its
    // heightfield gradient is far too noisy to make a believable reflection normal out of.
    // PUBLIC because the world here is analytic (Blocker/Deck lists), not a physics scene — there is no raycast to
    // fall back on, so anything that needs "did I just hit a wall, and which way does it face" has to come through
    // this. FaeBoomerang uses it to find the surface its impact rosette should be stamped on.
    public static bool Obstructed(Vector3 p, out Vector2 n)
    {
        n = Vector2.Zero;
        var g = Game.I; if (g == null) return false;

        var flat = new Vector2(p.X, p.Z);
        if (flat.Length() > World.WorldRadius - 3f)   // the cliff ring — always steer back inward
        { n = flat.LengthSquared() > 1e-6f ? -flat.Normalized() : Vector2.Right; return true; }

        if (HitBlockers(g.Blockers, p, ref n, MinDeflectRadius, WallMinY)) return true;
        if (HitBlockers(g.PersistentBlockers, p, ref n, MinDeflectRadius, WallMinY)) return true;
        if (HitBlockers(g.WallBlockers, p, ref n, MinDeflectRadius, WallMinY)) return true;
        for (int i = 0; i < g.Decks.Count; i++) if (HitDeck(g.Decks[i], p, ref n, WallMinY)) return true;
        return false;
    }

    // CONTACT, not deflection. Obstructed above answers "should the faelight BOUNCE here", and to keep a hop readable
    // it deliberately ignores anything thinner than MinDeflectRadius or shorter than WallMinY — every tree trunk in
    // the grove falls through both gates. That is wrong for "did I just TOUCH something": a primary that sails through
    // a tree leaving no mark reads as broken. Same geometry walk, thresholds dropped to zero; the "are we over its
    // top" and "do we pass under this deck" tests stay, because those are real geometry, not tuning.
    public static bool Touching(Vector3 p, out Vector2 n)
    {
        n = Vector2.Zero;
        var g = Game.I; if (g == null) return false;
        var flat = new Vector2(p.X, p.Z);
        if (flat.Length() > World.WorldRadius - 3f)
        { n = flat.LengthSquared() > 1e-6f ? -flat.Normalized() : Vector2.Right; return true; }
        if (HitBlockers(g.Blockers, p, ref n, 0f, 0f)) return true;
        if (HitBlockers(g.PersistentBlockers, p, ref n, 0f, 0f)) return true;
        if (HitBlockers(g.WallBlockers, p, ref n, 0f, 0f)) return true;
        for (int i = 0; i < g.Decks.Count; i++) if (HitDeck(g.Decks[i], p, ref n, 0f)) return true;
        return false;
    }

    private static bool HitBlockers(List<Blocker> list, Vector3 p, ref Vector2 n, float minRadius, float minTop)
    {
        for (int i = 0; i < list.Count; i++)
        {
            var b = list[i];
            if (b.Radius < minRadius) continue;            // sapling — pass through it (deflection only)
            if (b.Top > 0.01f && (b.Top < minTop || p.Y > b.Top)) continue;   // too short to bounce off, or we're over the top
            var off = new Vector2(p.X - b.Pos.X, p.Z - b.Pos.Z);
            if (off.Length() >= b.Radius) continue;
            n = off.LengthSquared() > 1e-6f ? off.Normalized() : Vector2.Right;
            return true;
        }
        return false;
    }

    private static bool HitDeck(Deck d, Vector3 p, ref Vector2 n, float minTop)
    {
        if (d.TopY < minTop || p.Y >= d.TopY) return false;     // too low to bounce off, or we're above its top
        if (d.Boxed && p.Y < d.BotY) return false;              // authored finite box — we pass underneath it
        float dx = p.X - d.Center.X, dz = p.Z - d.Center.Z;
        if (d.Cyl)
        {
            var off = new Vector2(dx, dz);
            if (off.Length() >= d.Half.X) return false;
            n = off.LengthSquared() > 1e-6f ? off.Normalized() : Vector2.Right;
            return true;
        }
        // Yawed box: rotate the offset into the box's own frame, then take the face of LEAST penetration as the
        // normal and rotate it back out. (The older EnemyBolt.HitsDeck ignores Yaw entirely — it only needs a
        // yes/no, but a reflection needs to know which face was struck.)
        float cy = Mathf.Cos(d.Yaw), sy = Mathf.Sin(d.Yaw);
        float lx = dx * cy + dz * sy, lz = -dx * sy + dz * cy;
        if (Mathf.Abs(lx) >= d.Half.X || Mathf.Abs(lz) >= d.Half.Y) return false;
        float penX = d.Half.X - Mathf.Abs(lx), penZ = d.Half.Y - Mathf.Abs(lz);
        Vector2 ln = penX < penZ ? new Vector2(Mathf.Sign(lx), 0f) : new Vector2(0f, Mathf.Sign(lz));
        n = new Vector2(ln.X * cy - ln.Y * sy, ln.X * sy + ln.Y * cy);
        return true;
    }

    // ================= runtime =================

    public override void _Ready()
    {
        if (Pts == null || Pts.Length < 2 || Bounce == null || Bounce.Length != Pts.Length) { QueueFree(); return; }
        BuildHops();
        if (_hops.Count == 0) { QueueFree(); return; }
        if (!Remote)
        {
            DbgReset();
            DbgPath = Pts; DbgBounceFlags = Bounce;
            for (int i = 0; i < Bounce.Length; i++) if (!Bounce[i] && i > 0) DbgDeflects++;
        }
        _end = _hops[_hops.Count - 1][_hops[_hops.Count - 1].Length - 1];

        var col = Col;
        _ball = new Node3D();
        AddChild(_ball);
        // a dense white-hot core inside a larger pink shell — the shell alone bloomed to a flat blob
        // ONE sphere on fae_orb.gdshader. The old version was two nested spheres on StandardMaterial3D emissives
        // faking a falloff the shader gets for free from additive + cull_disabled — and whose energy multiplier is
        // what kept turning the faelight white. `tint` is the true element pink now, at whatever brightness looks right.
        var orbMat = new ShaderMaterial { Shader = OrbShader() };
        orbMat.SetShaderParameter("tint", col);
        orbMat.SetShaderParameter("core_tint", col.Lerp(Colors.White, 0.72f));
        orbMat.SetShaderParameter("churn", 0.55f);
        orbMat.SetShaderParameter("gain", 1.35f);
        orbMat.SetShaderParameter("sparkle", 1f);
        orbMat.SetShaderParameter("quality", 1f);
        orbMat.RenderPriority = 6;   // additive — must sort over the transparent pond water
        _ball.AddChild(new MeshInstance3D
        {
            Mesh = Vis.Sphere(1.75f, 3.5f, 20, 16),
            MaterialOverride = orbMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        AddChild(Fx.Trail(col, 0.42f, 30, 0.7f, 0.9f));
        _light = new OmniLight3D { LightColor = col, LightEnergy = 2.2f, OmniRange = 11f };
        AddChild(_light);
        GlobalPosition = _hops[0][0] + new Vector3(0, 0.6f, 0);
        // Authored layers RIDE the faelight for its whole flight (they parent to this node), which is the hook to hang
        // trails, motes or a second orb on. Size is the field radius so a wide build scales the attached stack too.
        VfxPlay.Attach("fx_faeskip", this, col, FieldRadius);
        Game.I?.Sfx?.Cast(DamageType.Fae);
    }

    private void BuildHops()
    {
        var cur = new List<Vector3> { Pts[0] };
        for (int i = 1; i < Pts.Length; i++)
        {
            cur.Add(Pts[i]);
            if (Bounce[i]) { _hops.Add(cur.ToArray()); cur = new List<Vector3> { Pts[i] }; }
        }
    }

    public override void _Process(double delta)
    {
        var g = Game.I; if (g == null || !g.SimActive) return;
        float dt = (float)delta;
        _life += dt;

        if (_phase == 0)
        {
            _u += dt / HopTime;
            while (_u >= 1f)
            {
                _u -= 1f;
                Land(_hop);
                _hop++;
                _hitThisHop.Clear();
                if (_hop >= _hops.Count) { BeginDrag(); return; }
            }
            var poly = _hops[_hop];
            Vector3 pos = Along(poly, _u);
            pos.Y += ArcH * 4f * _u * (1f - _u) + 0.6f;
            GlobalPosition = pos;
            _ball.RotationDegrees = new Vector3(_ball.RotationDegrees.X + dt * 190f, _ball.RotationDegrees.Y + dt * 260f, 0f);
            if (_light != null) _light.LightEnergy = 2.3f + Mathf.Sin(_u * 9f) * 0.5f;
            _spark -= dt;
            // The sparkle. Fx.Sparks rents from a SHARED pool, so this stays at ~8/sec rather than every frame —
            // the continuous streak is the attached Fx.Trail's job, and hogging the pool would silently starve
            // every impact/hit effect in the scene while the faelight is in the air.
            if (_spark <= 0f) { _spark = 0.12f; Fx.Sparks(GlobalPosition, Col, 0.16f, 5, 3.4f); }
            if (!Remote) PassThrough();
            return;
        }

        if (_phase == 1)
        {
            _dragT -= dt;
            if (!Remote) DragTagged(dt);
            if (_dragT <= 0f) { if (!Remote) Nova(_end, NovaDmg, Mathf.Max(FieldRadius, _lastR) * 1.3f); _phase = 2; }
            return;
        }

        // phase 2 — the faelight itself is spent; the node survives only to fire Changeling's delayed mini-novas.
        for (int i = _late.Count - 1; i >= 0; i--)
        {
            if (_life < _late[i].T) continue;
            Nova(_late[i].At, NovaDmg * (0.30f + 0.10f * Changeling), _late[i].R);
            _late.RemoveAt(i);
        }
        if (_late.Count == 0) QueueFree();
    }

    // position along a hop's polyline at fraction u (by arc length, so a bent hop doesn't speed up at the kink)
    private static Vector3 Along(Vector3[] poly, float u)
    {
        if (poly.Length == 1) return poly[0];
        float total = 0f;
        for (int i = 1; i < poly.Length; i++) total += poly[i].DistanceTo(poly[i - 1]);
        if (total < 1e-4f) return poly[0];
        float want = Mathf.Clamp(u, 0f, 1f) * total, acc = 0f;
        for (int i = 1; i < poly.Length; i++)
        {
            float seg = poly[i].DistanceTo(poly[i - 1]);
            if (acc + seg >= want || i == poly.Length - 1)
                return poly[i - 1].Lerp(poly[i], seg < 1e-4f ? 0f : Mathf.Clamp((want - acc) / seg, 0f, 1f));
            acc += seg;
        }
        return poly[poly.Length - 1];
    }

    // The faelight goes THROUGH foes rather than stopping on them — one hit per foe per hop, so lining a lane up so it
    // passes the same pack three times is the skill expression of the ability.
    private void PassThrough()
    {
        var g = Game.I;
        foreach (var e in g.Enemies.ToArray())
        {
            // NOT filtered on e.Remote: on a client every enemy is a proxy, so skipping them would make a client's
            // whole cast deal nothing. HurtCredit routes the hit to the host — same as GroundField and Fireball do.
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            if (_hitThisHop.Contains(e)) continue;
            if (!e.HitBy(GlobalPosition, 1.8f)) continue;   // matches the orb's visible shell, so what you see is what hits
            _hitThisHop.Add(e);
            if (!_tagged.Contains(e)) { _tagged.Add(e); DbgTagged++; }
            Game.HurtCredit(e, PassDmg, DamageType.Fae, Src, true);
            if (Src != null && GodotObject.IsInstanceValid(Src)) Src.OnHitDirect(e, e.Dead, PassDmg, DamageType.Fae);
            Fx.Sparks(e.GlobalPosition + new Vector3(0, e.Radius * 0.7f, 0), Col, 0.22f, 10, 5f);
            g.Sfx?.Impact(DamageType.Fae);
        }
    }

    // A bounce: the faelight kisses the ground, drops its field, and skips on.
    private void Land(int hop)
    {
        var g = Game.I;
        var poly = _hops[hop];
        Vector3 at = poly[poly.Length - 1];
        SpawnBounceVfx(at, FieldRadius);
        if (Remote) return;   // the ghost shows the kiss; the real field arrives via BroadcastField

        var f = new GroundField
        {
            Type = FieldType.Hex,
            DType = DamageType.Fae,
            TintColor = Col,
            Radius = FieldRadius,
            Dur = FieldDur,
            Power = FieldDmg,        // light damage per tick
            SlowMul = FieldSlow,     // severe: foes crawl at 30% speed
            AllyMana = AllyMana,     // and it pays WARDENS standing in it (see GroundField.AllyMana)
            FromCombo = true,
            Src = Src,
        };
        g.AddChild(f);
        f.GlobalPosition = new Vector3(at.X, at.Y + 0.05f, at.Z);
        _lastR = f.Radius;
        DbgBounces++;
        // f.Radius/f.Dur have ALREADY been scaled by the caster's SpellArea/SpellDur — GroundField._Ready does that
        // owner-side, and AddChild ran it just above. Re-applying SpellArea here would hand allies a ghost twice the
        // size of the real field.
        g.FallingMotes(at, f.Radius, Col, 10, 6f);
        // Changeling: this field erupts again as it dies. The LAST field is excluded — it already gets the real nova.
        if (Changeling > 0 && hop < _hops.Count - 1) _late.Add(new LateNova { At = at, T = _life + f.Dur, R = f.Radius });
    }

    private void BeginDrag()
    {
        _phase = 1;
        _dragT = DragWindow;
        GlobalPosition = _end + new Vector3(0, 0.5f, 0);
        if (_ball != null) _ball.Visible = false;
        // Scale the reel-in to the FARTHEST tagged foe so everyone actually arrives before the nova resolves. A fixed
        // speed would strand whoever was struck on the first bounce (up to 2 hops back) outside the blast they were
        // supposedly dragged into — the pull would then be pure decoration.
        float far = 0f;
        for (int i = 0; i < _tagged.Count; i++)
        {
            var e = _tagged[i];
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            far = Mathf.Max(far, e.GlobalPosition.DistanceTo(_end));
        }
        _dragSpeed = Mathf.Max(20f, far / Mathf.Max(0.1f, DragWindow * 0.85f));
        Game.I?.VfxRing(_end, Col, FieldRadius * 1.6f, DragWindow);
        Game.I?.Sfx?.Cast(DamageType.Fae);
    }

    // Reel the tagged foes in. Routed through Net so a CLIENT's cast works too: PullToward no-ops on a proxy (the host
    // owns enemy positions), so calling it directly would make the signature moment of this ability silently do
    // nothing for everyone except the host. Net.FaeSkipPull applies locally when we're authoritative anyway.
    private void DragTagged(float dt)
    {
        _pullIds.Clear();
        for (int i = 0; i < _tagged.Count; i++)
        {
            var e = _tagged[i];
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            if (e.IsBoss || e.IsMiniboss) continue;   // specials DO get reeled in; the big authored fights never do
            _pullIds.Add(e.NetId);
        }
        if (_pullIds.Count == 0) return;
        var g = Game.I;
        if (g.NetMgr != null) g.NetMgr.FaeSkipPull(_pullIds.ToArray(), _end, _dragSpeed * dt, Src);
        else for (int i = 0; i < _tagged.Count; i++)   // no net manager at all (pure offline) — pull directly
        {
            var e = _tagged[i];
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e) || e.IsBoss || e.IsMiniboss) continue;
            e.PullToward(_end, _dragSpeed * dt);
        }
    }
    private readonly List<int> _pullIds = new();

    // The pillar. Fan-out is hard-capped per the AoE budget rule — an uncapped cascade is what froze MP once already.
    private void Nova(Vector3 at, float dmg, float radius)
    {
        var g = Game.I; if (g == null) return;
        DbgNovas++; DbgNovaAt = at;
        int hits = 0;
        foreach (var e in g.Enemies.ToArray())
        {
            if (hits >= NovaMaxTargets) break;
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;   // proxies included — see PassThrough
            if (new Vector2(e.GlobalPosition.X - at.X, e.GlobalPosition.Z - at.Z).Length() > radius + e.Radius) continue;
            hits++;
            Game.HurtCredit(e, dmg, DamageType.Fae, Src, true);
            if (Src != null && GodotObject.IsInstanceValid(Src)) Src.OnHitDirect(e, e.Dead, dmg, DamageType.Fae);
        }
        g.DamageWorld(at, radius, dmg);
        g.NetMgr?.BroadcastVfx(74, at, Vector3.Up, radius, 0f, Col);
        SpawnNovaVfx(at, radius);
    }

    // The KISS where the faelight meets the ground and leaves a field. Static + public so the VFX lab can preview the
    // exact thing the game plays (slot `fx_faeskip_bounce`) rather than an approximation of it.
    public static void SpawnBounceVfx(Vector3 at, float radius)
    {
        var g = Game.I; if (g == null) return;
        g.VfxRing(at, Col, radius * 0.9f, 0.35f);
        Fx.Sparks(at + new Vector3(0, 0.4f, 0), Col, 0.24f, 16, 6.5f);
        g.Sfx?.Impact(DamageType.Fae);
        VfxPlay.Add("fx_faeskip_bounce", at, Col, radius);   // authored layers stack on top
    }

    // The visual half of the nova, so the ally ghost can play it without owning any damage (VFX kind 74).
    public static void SpawnNovaVfx(Vector3 at, float radius)
    {
        var g = Game.I; if (g == null) return;
        var col = Col;
        VfxPlay.Add("fx_faeskip_nova", at, col, radius);   // authored layers stack on top of the shader pillar
        g.VfxRing(at, col, radius * 1.5f, 0.55f);
        Fx.Sparks(at + new Vector3(0, 1f, 0), col, 0.3f, 34, 12f);
        g.FallingMotes(at, radius, col, 20, 14f);
        var pillar = new Node3D();
        g.AddChild(pillar);
        pillar.GlobalPosition = at;

        // THE COLUMN — 70u tall on purpose. fae_column.gdshader decays its alpha with height, so it never resolves
        // into a top edge; it just becomes sky. Caps off, or the disc at the top is exactly the hard rim we're avoiding.
        const float ColH = 70f;
        var colMat = new ShaderMaterial { Shader = ColumnShader() };
        colMat.SetShaderParameter("tint", col);
        colMat.SetShaderParameter("half_h", ColH * 0.5f);
        colMat.SetShaderParameter("fade", 1f);
        colMat.SetShaderParameter("quality", 1f);
        colMat.RenderPriority = 6;   // additive VFX must sort OVER the transparent pond water (shaders/CLAUDE.md)
        pillar.AddChild(new MeshInstance3D
        {
            // Flare kept modest (1.35, not 1.9): over 70u a wide taper reads as a searchlight cone with two hard
            // fresnel-lit edges rather than a column of energy.
            Mesh = new CylinderMesh { TopRadius = radius * 1.35f, BottomRadius = radius * 0.55f, Height = ColH, RadialSegments = 22, CapTop = false, CapBottom = false },
            MaterialOverride = colMat,
            Position = new Vector3(0, ColH * 0.5f, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        // THE FLASH — a camera-facing quad running fae_burst.gdshader (core + shockwave + spokes + star spikes).
        var brMat = new ShaderMaterial { Shader = BurstShader() };
        brMat.SetShaderParameter("tint", col);
        brMat.SetShaderParameter("prog", 0f);
        brMat.SetShaderParameter("irid", 0.6f);
        brMat.SetShaderParameter("quality", 1f);
        brMat.RenderPriority = 7;
        float bs = radius * 4.6f;
        pillar.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(bs, bs) },
            MaterialOverride = brMat,
            Position = new Vector3(0, radius * 0.85f, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        var tw = pillar.CreateTween();
        tw.TweenProperty(brMat, "shader_parameter/prog", 1f, 0.75f);          // the blast flies out…
        tw.Parallel().TweenProperty(colMat, "shader_parameter/fade", 0f, 1.15f);   // …the shaft lingers a beat, then dies
        tw.Parallel().TweenProperty(pillar, "scale", new Vector3(1.18f, 1f, 1.18f), 1.15f).SetEase(Tween.EaseType.Out);
        tw.TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(pillar)) pillar.QueueFree(); }));
        g.Sfx?.Thunder();
        g.Sfx?.Impact(DamageType.Fae);
    }
}
