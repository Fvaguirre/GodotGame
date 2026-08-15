using Godot;
using System.Collections.Generic;

// FaeGuardian.cs — one spirit orb of the Fae witch's charged right-click. Guardians ORBIT her in rows of 6 and damage
// foes they PHYSICALLY TOUCH; they do not vanish on hit.
//
// WHY EACH ORB OWNS ITS OWN COLLISION (and there is no shared per-foe cooldown across the ring):
// the obvious cheap build is one aura around the witch that ticks everything inside it. It was rejected on purpose —
// the fantasy is dancing through the horde with individual orbs connecting, so the space an orb visibly occupies has to
// be the space that hits. A foe only touches the orbs whose arc actually sweeps it, never all 20 at once, so DPS falls
// out of orbit speed x row count x HER MOVEMENT.
//
// PERFORMANCE: a full ring used to cost 8-11 fps. It was NOT the node count — it was three things multiplied by 20:
//   1. g.Enemies.ToArray() PER ORB PER FRAME — 20 fresh copies of the whole enemy list, 60x a second, all garbage.
//      Orbs now read Player.FaeNear, one shared list of foes near the ring, rebuilt once per frame.
//   2. 40 unique ShaderMaterials (one body + one wing set per orb) re-uploading uniforms every frame. The orbs are
//      visually identical, so they now share ONE static body material and ONE static wing material.
//   3. Up to 6 OmniLights riding her. One light covers the ring — they overlapped almost entirely anyway.
// The visuals are otherwise untouched: same star body, same four flapping wings, same particle trail.
public partial class FaeGuardian : Node3D
{
    // ---- layout: WIDENING rows, the innermost filled first ----
    // Rows used to hold a flat 6 each, which is fine at 20 and falls apart above it: a fixed count per row means every
    // extra orb costs a whole new ring, so the court grows OUTWARD instead of growing DENSER. At 100 that would have
    // been 17 rings reaching ~19u — a kill zone the size of a courtyard, and since DPS is orbit speed x row count x
    // her movement, the power would have scaled with swept AREA rather than with the number of guardians.
    //
    // Each row now holds RowGrow more than the one inside it, and RowStep is tuned so the ARC SPACING between
    // neighbours stays constant at every radius (~2.7u on every single row, 0 through 7). That is what makes the
    // court read as one uniform cloud at any size instead of a dense core with sparse outer rings.
    //   row:      0     1     2     3     4     5     6     7
    //   holds:    6     8    10    12    14    16    18    20
    //   total:    6    14    24    36    50    66    84   104
    //   radius: 2.60  3.45  4.30  5.15  6.00  6.85  7.70  8.55
    public const int Row0Count = 6;         // orbs in the innermost row
    public const int RowGrow = 2;           // …and how many more each row further out holds
    public const int GameMax = 100;         // hard ceiling the cards + tree ladder up to. Full devotion, full court.
    public const float Row0R = 2.6f;        // innermost orbit radius
    public const float RowStep = 0.85f;     // each further row sits this much wider (see the spacing note above)
    public const int TrailRows = 2;         // (PERF) only the inner rows carry a particle trail — see _Ready
    public const float RevTime = 2.2f;      // seconds per revolution
    public const float OrbY = 1.15f;        // orbit height off her feet
    public const float HitPad = 0.6f;       // collision radius — deliberately wider than the visual so a touch that
                                            // LOOKS like a touch actually registers
    public const float ReHit = 0.5f;        // per-foe, per-guardian cooldown ~= one sweep past a standing target

    // ---- the layout tables, built once per run ----
    // _rowStart[r] is the first slot index of row r (with a sentinel past the end); _rowOrder[r] is that row's FILL
    // ORDER. Guardians vanish in place (no reflow), so a partial row must not bunch its members side by side — the
    // old hand-written { 0,3,1,4,2,5 } did that for a row of six, and rows are now six different sizes.
    private static int[] _rowStart;
    private static int[][] _rowOrder;

    public static int RowCount(int row) => Row0Count + RowGrow * Mathf.Max(0, row);

    private static void EnsureLayout()
    {
        if (_rowStart != null) return;
        var starts = new System.Collections.Generic.List<int>();
        int total = 0, row = 0;
        while (total < GameMax) { starts.Add(total); total += RowCount(row); row++; }
        starts.Add(total);                       // sentinel: one past the last row's start
        _rowStart = starts.ToArray();
        _rowOrder = new int[_rowStart.Length - 1][];
        for (int r = 0; r < _rowOrder.Length; r++) _rowOrder[r] = SpreadOrder(RowCount(r));
    }

    // Fill order for a ring of n slots: always split the LARGEST remaining gap. That sends 2 to opposite poles, 3 to
    // a triangle, 4 to a square, and so on for any n — and for n = 6 it reproduces the old hand-written table exactly.
    private static int[] SpreadOrder(int n)
    {
        var order = new int[n];
        var used = new bool[n];
        order[0] = 0; used[0] = true;
        int placed = 1;
        while (placed < n)
        {
            int bestStart = -1, bestLen = -1;
            for (int i = 0; i < n; i++)
            {
                if (used[i] || !used[(i - 1 + n) % n]) continue;   // i must BEGIN a run of free slots
                int len = 0;
                while (len < n && !used[(i + len) % n]) len++;
                if (len > bestLen) { bestLen = len; bestStart = i; }
            }
            if (bestStart < 0) break;
            int mid = (bestStart + (bestLen - 1) / 2) % n;
            order[placed++] = mid; used[mid] = true;
        }
        return order;
    }

    public static float RowRadius(int row) => Row0R + RowStep * row;

    public static int RowStart(int row)
    {
        EnsureLayout();
        return _rowStart[Mathf.Clamp(row, 0, _rowStart.Length - 1)];
    }

    public static int SlotRow(int slot)
    {
        EnsureLayout();
        for (int r = _rowStart.Length - 2; r >= 0; r--) if (slot >= _rowStart[r]) return r;
        return 0;
    }

    public static float SlotAngle(int slot)
    {
        EnsureLayout();
        int r = SlotRow(slot);
        int n = RowCount(r);
        int j = slot - _rowStart[r];
        j = ((j % n) + n) % n;
        return _rowOrder[r][j] / (float)n * Mathf.Tau;
    }

    // how many rows a court of `count` orbs occupies — replaces every `CeilToInt(count / (float)PerRow)` call site,
    // which silently over-counted the moment rows stopped being a fixed size
    public static int RowsFor(int count)
    {
        EnsureLayout();
        int c = Mathf.Clamp(count, 1, GameMax);
        for (int r = 0; r < _rowStart.Length - 1; r++) if (c <= _rowStart[r + 1]) return r + 1;
        return _rowStart.Length - 1;
    }
    public static float RowDir(int row) => (row % 2 == 0) ? 1f : -1f;   // counter-rotate so stacked rows read apart

    // ---- per-guardian config, set by Player.CastFaeGuardians ----
    public Player Caster;
    public FaeBatch Batch;      // shared with its litter — carries the one mod delivery between them
    public int Slot;            // 0..GameMax-1; held for this guardian's whole life
    public float Dmg = 8f;
    public bool Remote = false; // ghost: rides the orbit, owns no damage and runs no collision test
    public Node3D OrbitCenter;  // orbit this instead of the caster (Glamour's illusions carry their own rings)

    // ---- (FAIRY RING) the finisher's summoned circle. Any witch can equip it, so none of this may touch the Fae
    //      witch's own bookkeeping: these orbs are owned by a FairyRing node, hold no slot in Player._faeSlots, and
    //      count toward neither MaxFaeGuardians nor its batches. ----
    public int RowOverride = -1;      // sits on its own orbit row so it can never overlap her innate rows
    // FairyRing spaces its OWN circle: its Count has nothing to do with how many slots the row it borrows can hold,
    // so deriving the angle from the slot index (which now depends on that row's capacity) would bunch it.
    public float AngleOverride = -1f;
    public bool OneShot = false;      // connects ONCE, then winks out
    public float WildChance = 0f;     // per-hit chance to apply a random fae effect
    public float RadiusMul = 1f;      // the finisher's own radius upgrades — separate from the caster's Spell Area
    public float PadMul = 1f;         // hit radius only: six orbs on a wide circle leave wide gaps, so the pad compensates
    // A fairy ring builds its OWN near-list: Player.FaeNear is only rebuilt for the Fae witch, so an Ember witch's
    // orbs would read an empty list and sail straight through the horde.
    public List<Enemy> NearOverride;
    public FairyRing Ring;            // set on fairy-ring orbs so a spent one can tell its circle (Unending Revel)
    public float ArmDelay = 0f;       // a reborn orb holds fire briefly — without it, a replacement can re-hit the
                                      // foe that just killed its predecessor on the very next frame, forever
    private bool _spent;

    private int Row => RowOverride >= 0 ? RowOverride : SlotRow(Slot);

    // (STAT SCALING) Spell Area scales the WHOLE ring proportionally: the orbit radius, the orb, and its hit radius.
    // Radius alone was wrong — 6 orbs spread around a wider circle leaves BIGGER GAPS, so +area made each row cover
    // proportionally LESS of its own ring. Scaling the orbs with it keeps the ring exactly as solid as it was, which
    // is what an area stat is expected to mean. Read from one accessor so nothing double-applies it.
    private float Area => Caster != null && GodotObject.IsInstanceValid(Caster) && Caster.S != null ? Caster.S.SpellArea : 1f;

    private readonly Dictionary<ulong, float> _hitCd = new();
    private float _t, _phase, _fade = 1f, _flap;
    private float _worldT;   // staggered throttle for breakable/water probing — see the note in _Process
    private Node3D _body;              // everything that banks/flaps hangs off this, so Place() only moves the node
    private MeshInstance3D _mesh;      // the star body
    private readonly Node3D[] _wings = new Node3D[4];
    private OmniLight3D _light;

    private static Shader _starShader, _wingShader;
    private static Shader StarShader() => _starShader ??= GD.Load<Shader>("res://shaders/fae_star.gdshader");
    private static Shader WingShader() => _wingShader ??= GD.Load<Shader>("res://shaders/fae_wing.gdshader");

    // SHARED materials. Every orb looks the same, so one instance each serves the whole ring — this removes 40
    // material instances and the per-frame uniform uploads that came with them. The wink-out is carried by SCALE
    // (see _Process), which is per-node and therefore still per-orb.
    private static ShaderMaterial _sharedBody, _sharedWing;
    private static ShaderMaterial BodyMat()
    {
        if (_sharedBody != null) return _sharedBody;
        var col = DamageTypes.Col(DamageType.Fae);
        var m = new ShaderMaterial { Shader = StarShader() };
        m.SetShaderParameter("tint", col);
        m.SetShaderParameter("core_tint", col.Lerp(Colors.White, 0.82f));
        m.SetShaderParameter("points", 5f);
        m.SetShaderParameter("spin", 0.9f);
        m.SetShaderParameter("gain", 1.35f);
        m.SetShaderParameter("irid", 0.5f);
        m.SetShaderParameter("sparkle", 1f);
        m.SetShaderParameter("quality", 1f);
        m.RenderPriority = 6;   // additive — must sort over the transparent pond water
        return _sharedBody = m;
    }
    private static ShaderMaterial WingMat()
    {
        if (_sharedWing != null) return _sharedWing;
        var col = DamageTypes.Col(DamageType.Fae);
        var m = new ShaderMaterial { Shader = WingShader() };
        m.SetShaderParameter("tint", col);
        m.SetShaderParameter("edge_tint", col.Lerp(Colors.White, 0.62f));
        m.SetShaderParameter("gain", 1.0f);
        m.SetShaderParameter("irid", 0.6f);
        m.SetShaderParameter("veins", 0.65f);
        m.SetShaderParameter("taper", 0.3f);
        m.SetShaderParameter("shimmer", 1f);
        m.SetShaderParameter("quality", 1f);
        m.RenderPriority = 6;
        return _sharedWing = m;
    }

    public override void _Ready()
    {
        var col = DamageTypes.Col(DamageType.Fae);
        _phase = AngleOverride >= 0f ? AngleOverride : SlotAngle(Slot);
        _flap = Slot * 0.7f;   // desynced per slot — a ring flapping in unison reads as one machine, not a swarm

        _body = new Node3D();
        AddChild(_body);

        // THE BODY — an authored star on a billboard, not a UV-sphere (VISUAL_DIRECTION.md).
        _mesh = new MeshInstance3D
        {
            Mesh = Vis.Quad(new Vector2(0.62f, 0.62f)),
            MaterialOverride = BodyMat(),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _body.AddChild(_mesh);

        // FOUR WINGS — a mirrored fore/hind pair, like a dragonfly.
        for (int i = 0; i < 4; i++)
        {
            bool right = (i % 2) == 0;
            bool fore = i < 2;
            var pivot = new Node3D();                              // pivot at the SHOULDER so the wing sweeps, not slides
            pivot.Position = new Vector3(0, 0.02f, fore ? 0.05f : -0.06f);
            var mi = new MeshInstance3D
            {
                Mesh = Vis.Quad(new Vector2(fore ? 0.46f : 0.36f, fore ? 0.62f : 0.5f)),
                MaterialOverride = WingMat(),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            // the quad is built centred; push it out along its own length so the ROOT sits at the pivot
            mi.Position = new Vector3(0, (fore ? 0.62f : 0.5f) * 0.5f, 0);
            mi.RotationDegrees = new Vector3(0, 0, right ? -90f : 90f);   // lay the petal out sideways from the body
            pivot.AddChild(mi);
            _wings[i] = pivot;
            _body.AddChild(pivot);
        }

        // The ribbon that makes the ORBIT draw an arc — this is what stops the ring reading as beads on a wire.
        // INNER ROWS ONLY. A trail is a whole GpuParticles3D (its own draw + its own per-frame process), and at the
        // 100 cap that would be a hundred live particle systems riding the witch forever. The inner rows are the ones
        // nearest the eye and the ones whose arcs actually read; the outer rows are dense enough to carry themselves.
        // (RowOverride >= 0 means a FairyRing orb: that circle is at most twelve orbs and lives seconds, and the arc
        // IS the effect, so it always keeps its trail even though it borrows an outer row's radius.)
        if (RowOverride >= 0 || Row < TrailRows) AddChild(Fx.Trail(col, 0.13f, 8, 0.3f, 0.15f));

        // ONE light for the ring, carried by slot 0 only. Six overlapping OmniLights at radius 4.5 were paying six
        // times over for a glow that is mostly additive emission anyway.
        if (Slot == 0 && !Remote)
        {
            _light = new OmniLight3D { LightColor = col, LightEnergy = 1.3f, OmniRange = 7f };
            AddChild(_light);
        }
        // (LAB) authored layers ride ONE orb each. Attached rather than fired at a point, so a stack follows the
        // whole orbit — this is the hook for hanging extra motes or a longer trail on the guardians.
        VfxPlay.Attach("fx_fae_guardian", this, col, 1.2f * Area);
        Place(0f);
    }

    // Orbit position is a pure function of (slot, elapsed time, her position).
    private void Place(float dt)
    {
        Node3D host = OrbitCenter != null && GodotObject.IsInstanceValid(OrbitCenter) ? OrbitCenter : Caster;
        if (host == null || !GodotObject.IsInstanceValid(host)) return;
        int row = Row;
        _phase += RowDir(row) * (Mathf.Tau / RevTime) * dt;
        float r = RowRadius(row) * Area * RadiusMul;
        var c = host.GlobalPosition;
        // rows bob out of phase with each other so a 3-row stack never looks like a flat disc
        float bob = Mathf.Sin(_t * 2.2f + row * 1.7f) * 0.18f;
        GlobalPosition = new Vector3(c.X + Mathf.Cos(_phase) * r, c.Y + OrbY + bob, c.Z + Mathf.Sin(_phase) * r);
    }

    // Wings beat, and the whole wisp banks into its turn. Without the bank the wings orbit edge-on to the camera half
    // the time and vanish.
    private void Animate(float dt)
    {
        if (_body == null) return;
        _flap += dt * 17f;
        float beat = Mathf.Sin(_flap);
        for (int i = 0; i < 4; i++)
        {
            if (_wings[i] == null) continue;
            bool right = (i % 2) == 0;
            bool fore = i < 2;
            float amp = fore ? 46f : 34f;
            float ph = fore ? beat : Mathf.Sin(_flap - 0.7f);   // hind pair trails the fore pair
            float a = ph * amp;
            _wings[i].RotationDegrees = new Vector3(right ? a : -a, 0, right ? -14f : 14f);
        }
        int row = Row;
        _body.Rotation = new Vector3(0, -_phase + (RowDir(row) > 0f ? 0f : Mathf.Pi), 0);
        _body.RotationDegrees += new Vector3(Mathf.Sin(_t * 1.8f + Slot) * 8f, 0f, RowDir(row) * 22f);
    }

    public override void _Process(double delta)
    {
        var g = Game.I;
        if (g == null || !g.SimActive) return;
        float dt = (float)delta;
        _t += dt;

        bool hasCentre = (OrbitCenter != null && GodotObject.IsInstanceValid(OrbitCenter))
                      || (Caster != null && GodotObject.IsInstanceValid(Caster));
        if (!hasCentre || Batch == null) { Free(); return; }
        Place(dt);
        Animate(dt);

        // the batch owns the lifetime — every orb of one cast dies together, and older casts die before newer ones
        float left = Batch.Left;
        if (left <= 0f) { Free(); return; }
        _fade = Mathf.Clamp(left / 0.45f, 0f, 1f);   // brief wink-out so they don't pop
        float pulse = 0.85f + 0.15f * Mathf.Sin(_t * 6f + Slot);
        float area = Area;
        if (_mesh != null) _mesh.Scale = Vector3.One * pulse * _fade;
        // Area scales the wisp itself (body AND wings ride _body), the furl still rides on top of it
        if (_body != null) _body.Scale = Vector3.One * Mathf.Lerp(0.55f, 1f, _fade) * area;

        if (Remote) return;   // ghost: rides the orbit, deals nothing

        // BREAKABLES + WATER, same gap as her primary had: the guardians are not Bolts, so a pumpkin could sit inside
        // her orbit untouched while the ring shredded everything alive around it.
        // Throttled HARD and staggered by slot. This is the exact shape that cost 8-11 fps once already: twenty orbs
        // each walking a world list every frame is the per-orb-per-frame trap, not the node count. At 0.2s with the
        // slot offset, at most a couple of orbs test on any given frame, and an orb sweeps its own width in far less.
        _worldT -= dt;
        if (_worldT <= 0f)
        {
            _worldT = 0.2f + Slot * 0.011f;   // spread the ring's ticks across the window instead of bunching them
            var gg = Game.I;
            if (gg != null)
            {
                gg.DamageWorld(GlobalPosition, HitPad * area, Dmg);
                gg.WaterTouch(GlobalPosition, 0.22f);   // she wades, the ring skims the surface and rings it
            }
        }

        // THE SHARED NEAR LIST. Player rebuilds this once per frame; reading it instead of copying the whole enemy
        // array per orb is the single biggest win here, and it is completely invisible.
        if (_spent || _t < ArmDelay) return;
        var near = NearOverride ?? (Caster != null && GodotObject.IsInstanceValid(Caster) ? Caster.FaeNear : null);
        if (near == null || near.Count == 0) return;

        for (int k = 0; k < near.Count; k++)
        {
            var e = near[k];
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            ulong id = e.GetInstanceId();
            if (_hitCd.TryGetValue(id, out float until) && _t < until) continue;
            if (!e.HitBy(GlobalPosition, HitPad * area * PadMul)) continue;   // grows with the orb — the visual stays honest
            _hitCd[id] = _t + ReHit;

            Game.HurtCredit(e, Dmg, DamageType.Fae, Caster, true);
            if (GodotObject.IsInstanceValid(Caster))
            {
                // PERSISTENT, not an emission: the court orbits on its own and connects for as long as it lives, so
                // its finisher charge goes through the shared once-a-second budget. Twelve orbs in a horde would
                // otherwise touch something nearly every frame and arm every finisher she owns on a loop.
                Caster.OnHitPersistent(e, e.Dead, Dmg, DamageType.Fae); Caster.WildMagic(e);
                // (LEGENDARY) Endless Revel — contact feeds the litter's own clock back up toward where it started.
                if (Caster.EndlessRevel && Batch.RevelCd <= 0f)
                {
                    Batch.RevelCd = FaeBatch.RevelTick;
                    Batch.Left = Mathf.Min(Batch.Max, Batch.Left + FaeBatch.RevelGain);
                }
            }
            // The same rosette + flash her primary leaves, struck from the orb's own position so the mark faces out of
            // the ring. Smaller, and net:false — twenty orbs re-hitting twice a second is a wire flood, and these are
            // pure decoration; Game.FaeMarkCap keeps the decal count bounded on top of that.
            Game.I?.FaeImpact(GlobalPosition, (GlobalPosition - e.GlobalPosition).Normalized(), 0.62f, false);

            // (MOD DELIVERY) a FULL-charge cast arms its batch: the first orb of that litter to connect dumps her whole
            // charged-right-click payload on the spot it hit. Consumed by the batch, so the litter delivers it once.
            if (Batch.ModPending && GodotObject.IsInstanceValid(Caster))
            {
                Batch.ModPending = false;
                Caster.ApplyChargedMods(e.GlobalPosition);
            }

            // (FAIRY RING) its own roll, on top of whatever the caster's passive did. The heal outcome is IN — a
            // burst of six orbs is exactly where a wild gamble should be able to go wrong. Suppressing it here made
            // the ring a strictly-good buff dispenser, which is not what Wild Magic is for.
            if (WildChance > 0f && GD.Randf() < WildChance && GodotObject.IsInstanceValid(Caster))
                Caster.ApplyWildMagic(e, Caster.Wyrd);   // gambles unless Wyrd was taken

            if (OneShot)
            {
                // spent: a last flare where it connected, then gone. Breaks the sweep too — one orb, one foe.
                _spent = true;
                Game.I?.FaeImpact(GlobalPosition, (GlobalPosition - e.GlobalPosition).Normalized(), 0.9f, false);
                if (Ring != null && GodotObject.IsInstanceValid(Ring)) Ring.OrbSpent(Slot, RowOverride);
                QueueFree();
                return;
            }
        }
    }
}

// One right-click cast's litter of guardians. Lifetime lives HERE, not on the orb: the owner asked for per-batch
// expiry ("older fae guardians vanishing earlier than newer casted ones"), so every orb of a cast shares one clock.
public class FaeBatch
{
    public float Left;          // seconds remaining for this whole litter
    public float Max;           // the duration it STARTED with — Endless Revel refills toward this and never past it
    public bool ModPending;     // full-charge cast: one undelivered charged-mod payload
    public int Count;           // orbs spawned (HUD / debug)

    // (LEGENDARY: Endless Revel) the refill is throttled ON THE BATCH, never on the orb. A full ring re-hitting a pack
    // lands on the order of a hundred touches a second (20 orbs x each foe once per ReHit), so a per-orb grant — even a
    // tiny one — would hand the litter minutes of life the moment she stepped into a crowd. One grant per tick per
    // litter, whoever happens to land it, bounds the gain no matter how dense the fight gets.
    public const float RevelTick = 0.25f;
    public const float RevelGain = 0.4f;   // ≤ +1.6s/s against a 1s/s drain: sustained contact holds the ring open, disengaging still kills it
    public float RevelCd;
}
