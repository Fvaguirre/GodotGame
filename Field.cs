using Godot;

// Field.cs — a lingering ground AoE that ticks while units stand in it (FieldType: Heal, Hex, Moon).
// The owner simulates the real effect; its radius scales by the caster's S.SpellArea (set owner-side
// in _Ready; ghost copies use the broadcast radius so allies see the right size). Copy this file as
// the template for any new "drop a zone that does X over time" effect. See DEV_GUIDE.md §6.4.
public enum FieldType { Heal, Hex, Moon }

// A persistent ground circle that ticks an effect for a duration, then fades and frees.
public partial class GroundField : Node3D
{
    public FieldType Type = FieldType.Hex;
    public float Radius = 6f;
    public float Dur = 5f;
    public float Power = 1f;     // heal/sec or dmg/sec
    public float EnemyDmg = 0f;  // dmg/sec to enemies (used by Heal field too)
    public Player Src;
    public bool FromCombo = false;
    public int Cap = 0;          // 0 = uncapped; combo fields set this by rarity
    public Color? TintColor = null;   // override the type color (e.g. lunar light)
    public bool Beam = false;         // force the moonbeam shaft
    public DamageType DType = DamageType.Curse;
    public bool GrantsBlood = false;   // Crimson Pool: banks Blood Stacks for whoever stands in it
    public float BloodBankMul = 1f;    // (OVERHAUL) Crimson Pool Deep Well: scales the blood-bank / heal rate
    public float SlowMul = 0f;         // >0 = slow enemies inside
    public float Pull = 0f;            // (OVERHAUL) >0 = drag foes toward the field centre (Moonwell Lunar Tide)
    public bool Follow = false;        // (OVERHAUL) true = the field trails the caster (Divine Mending Grove Wellspring)
    public float DeathBurst = 0f;      // (OVERHAUL) >0 = foes dying inside erupt for this much (Consecrated Ground Sanctified)
    public float Creep = 0f;           // (OVERHAUL) >0 = the field crawls toward the nearest foe (Creeping Blight Miasma)
    public float RotDps = 0f;          // >0 = apply spreading rot-bleed to enemies inside (Blood Rot)
    public bool RotPersist = false;    // (Blood Rot mod) the rot DoT it applies never times out — bleeds until death
    public float PoisonAdd = 0f;       // >0 = stack additive Nature poison on foes standing inside (Creeping Blight)
    public float BurnAdd = 0f, BurnPer = 0f, BurnBomb = 0f;   // (NEW) >0 = stack Ember burn on foes inside (Meteor Descent inferno)
    public int BurnOwner = 0;          // (NEW) caster peer for the burn's lifesteal attribution
    private float _burnTick = 0f;
    public bool Remote = false;        // client visual copy
    public bool HealAllies = false;    // also heal nearby ally avatars over the network (rez beam)
    // (DIVINE — BULWARK SAINT) a sanctuary: while a warden stands inside, she gains flat damage reduction, and it
    // lingers 2s after she steps out. The field only STAMPS the timer; the tail and the resist live on the Player,
    // which is what lets the reduction follow her out of the circle.
    public bool Sanctuary = false;
    public bool Cleanse = false;       // (LUNAR LIGHT) purge negative statuses off any player standing inside (each machine, its own player)
    public bool SpeedBoost = false;    // (WIND RUSH) a wind area — any player standing inside gets ×3 move speed (each machine, its own player)
    // (FAESKIP) >0 = mana/sec granted to any warden standing inside, on each machine for its own player. This is the
    // FIRST time-based mana regen in the game — the economy is otherwise "S.ManaGain per hit" — so it is deliberately
    // small (0.2 = exactly one normal hit's worth per second) and it does NOT STACK: three overlapping FaeSkip fields
    // grant the strongest one, not the sum, or standing in the overlap would be worth 3x a whole build's mana income.
    public float AllyMana = 0f;
    private bool _announced = false;
    private float _bloodTick = 0f;
    private float _poiTick = 0f;
    private float _t = 0f;
    private Decal _decal;              // (NEW) projected ground visual — conforms to terrain, never clips
    private Color _baseCol;

    private Color Tint => TintColor ?? (Type switch {
        FieldType.Heal => DamageTypes.Col(DamageType.Holy),
        FieldType.Moon => DamageTypes.Col(DamageType.Lunar),
        _ => DamageTypes.Col(DamageType.Curse) });

    public override void _Ready()
    {
        if (!Remote) Radius *= Game.I?.Player?.S.SpellArea ?? 1f;   // owner scales; ghosts already receive the scaled radius
        if (!Remote) Dur *= Game.I?.Player?.S.SpellDur ?? 1f;      // …and the same for how long it lingers
        var col = Tint;
        _baseCol = col;
        // (NEW) a decal projected straight down onto the terrain — conforms to hills, so it can't clip like the old flat disc.
        _decal = new Decal
        {
            TextureAlbedo = Game.FieldTex(),
            TextureEmission = Game.FieldTex(),
            EmissionEnergy = 1.6f,
            Modulate = new Color(col.R, col.G, col.B, 0.9f),
            Size = new Vector3(Radius * 2f, Mathf.Max(8f, Radius * 1.5f), Radius * 2f)   // Y = projection depth (covers hilly ground)
        };
        AddChild(_decal);
        // AIM IT DOWN — the decal box is CENTRED on its node, so a depth chosen to reach hilly ground also
        // reaches that far UP and paints every body standing in the field. See RitualCircle.DecalLift.
        _decal.Position = new Vector3(0f, -(_decal.Size.Y * 0.5f - RitualCircle.DecalLift), 0f);

        if (Type == FieldType.Moon || Beam)
        {
            // an actual shaft of moonlight beaming straight down into the circle
            var shaft = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = Radius * 0.55f, BottomRadius = Radius * 0.95f, Height = 16f } };
            // The shaft is atmosphere, not a light source: it must read as a volume you can SEE THROUGH. Was
            // emission 0.9 / alpha 0.12, which stacked into a solid coloured cylinder over everything standing in it.
            var sm = Game.Emissive(col, 0.45f);
            sm.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
            var scol = sm.AlbedoColor; scol.A = 0.06f; sm.AlbedoColor = scol;
            sm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
            shaft.MaterialOverride = sm;
            shaft.Position = new Vector3(0, 8f, 0);
            AddChild(shaft);

            var down = new SpotLight3D
            {
                SpotRange = 18f, SpotAngle = 32f, LightColor = col, LightEnergy = 1.0f,   // was 3.0 — THIS is what bathed everything inside in the colour
                Position = new Vector3(0, 15f, 0), RotationDegrees = new Vector3(-90, 0, 0)
            };
            AddChild(down);
            AddChild(new OmniLight3D { OmniRange = Radius * 2.5f, LightColor = col, LightEnergy = 0.45f, Position = new Vector3(0, 1.5f, 0) });   // was 1.2 — a tint on the ground, not a floodlight
        }

        // (NEW) the authored per-ELEMENT field look. Every lingering field in the game is a GroundField with one of
        // three shapes recoloured by TintColor, which is why they all read as the same puddle; this is the one hook
        // that lets Ember/Nature/Blood/... each have their own body. ATTACHED, not fired: fields persist, and some of
        // them move (Follow for Wellspring, Creep for Miasma), so a one-shot would be left behind. Parented to this
        // node, so QueueFree at the end of Dur takes the VFX with it — no explicit teardown needed.
        VfxPlay.Attach($"field_{DType}", this, col, Radius);
    }

    public override void _Process(double delta)
    {
        if (Game.I == null || !Game.I.SimActive) return;
        float dt = (float)delta;
        _t += dt;

        // (LUNAR LIGHT / WIND RUSH) these run on EVERY machine for ITS OWN local player (before the Remote-visual return)
        if (Cleanse || SpeedBoost || AllyMana > 0f)
        {
            var lp = Game.I.Player;
            if (lp != null && !lp.Downed && Flat(lp.GlobalPosition) < Radius)
            {
                if (Cleanse) lp.CleanseNegative();
                if (SpeedBoost) lp.WindZoneT = 0.25f;   // refreshed while inside → ×3 speed; decays fast once you leave
                // (FAESKIP) NOT AddMana here: overlapping fields would each pay out. Bid the rate into a per-frame
                // high-water mark on the player and let HIM grant it once, so the overlap of all three is still 0.2/s.
                if (AllyMana > 0f) lp.BidFieldMana(AllyMana);
            }
        }

        // (MP) EVERYTHING BELOW THIS LINE IS OWNER-ONLY, and the credit calls further down rely on it: they credit
        // Game.I.Player (the LOCAL witch) rather than Src, which is only correct because a ghost never gets here.
        // If ghost fields are ever given damage, allies will start charging each other's finishers.
        if (Remote)   // client copy: just the visual + lifetime
        {
            float rfade = Mathf.Clamp(Dur - _t, 0, 1);
            if (_decal != null) { _decal.Modulate = new Color(_baseCol.R, _baseCol.G, _baseCol.B, 0.9f * rfade); _decal.EmissionEnergy = 0.5f + 1.6f * rfade; }
            if (_t >= Dur) QueueFree();
            return;
        }

        if (!_announced)   // tell allies to render a visual copy of this field (position is set by now)
        {
            _announced = true;
            GlobalPosition = new Vector3(GlobalPosition.X, Game.I.SurfaceHeight(GlobalPosition, 1e9f) + 0.05f, GlobalPosition.Z);   // sit on the (now hilly) terrain instead of clipping through it (NEW)
            Game.I.NetMgr?.BroadcastField((int)Type, GlobalPosition, Radius, Dur, Beam, Tint, (int)DType, AllyMana, Cleanse);
        }

        if (Follow && Src != null && GodotObject.IsInstanceValid(Src))   // (OVERHAUL) Wellspring: the grove trails the caster
        {
            var fp = Src.GlobalPosition;
            GlobalPosition = new Vector3(fp.X, Game.I.SurfaceHeight(fp, GlobalPosition.Y) + 0.05f, fp.Z);
        }
        if (Creep > 0f)   // (OVERHAUL) Miasma: the blight crawls toward the nearest foe
        {
            Enemy near = null; float nd = 1e9f;
            foreach (var e in Game.I.Enemies)
                if (e != null && !e.Dead && GodotObject.IsInstanceValid(e)) { float dd = Flat(e.GlobalPosition); if (dd < nd) { nd = dd; near = e; } }
            if (near != null && nd > 1f)
            {
                var to = near.GlobalPosition - GlobalPosition; to.Y = 0f;
                if (to.LengthSquared() > 0.01f) { var np = GlobalPosition + to.Normalized() * Mathf.Min(Creep * dt, nd); GlobalPosition = new Vector3(np.X, Game.I.SurfaceHeight(np, GlobalPosition.Y) + 0.05f, np.Z); }
            }
        }

        if (Type == FieldType.Heal)
        {
            var p = Game.I.Player;
            // (BULWARK SAINT) stamp the sanctuary on whoever is standing in it. Cheap, and it must run every frame
            // rather than on entry so the timer keeps refreshing while she holds the ground.
            if (Sanctuary && p != null && Flat(p.GlobalPosition) < Radius) p.TouchSanctuary();
            // A HEAL IS CONTACT. A support witch parked on a mending field is playing the game as hard as anyone
            // shooting, so it charges finishers on the same persistent budget the damaging branch uses — but only on
            // a tick that actually mended someone, never for a field sitting on untouched ground.
            bool mended = false;
            if (p != null && Flat(p.GlobalPosition) < Radius)
            { if (p.Hp < p.S.MaxHp) mended = true; p.Heal(Power * dt); }
            if (Src != null && GodotObject.IsInstanceValid(Src) && Src.VerdantWitch)   // friendly heal mends the witch's ents
                foreach (var t in Src.Ents)
                    if (t != null && GodotObject.IsInstanceValid(t) && Flat(t.GlobalPosition) < Radius) { t.Heal(Power * dt); mended = true; }
            if (HealAllies && Game.I.NetMgr != null && Game.I.NetMgr.HealAlliesNear(GlobalPosition, Radius, Power * dt)) mended = true;
            if (mended) Game.I.Player?.ChargePersistent();
            if (EnemyDmg > 0f)
            {
                foreach (var e in Game.I.Enemies.ToArray())
                {
                    if (e == null || e.Dead) continue;
                    if (Flat(e.GlobalPosition) < Radius) { Game.HurtCredit(e, EnemyDmg * dt, DType, Src, FromCombo); if (FromCombo) { Game.I.Player?.ComboFromDot(); Game.I.Player?.ChargePersistent(); } if (DeathBurst > 0f && e.Dead) { var bp = e.GlobalPosition; Game.I.DamageWorld(bp, Radius * 0.5f, DeathBurst); foreach (var o in Game.I.Enemies.ToArray()) if (o != null && !o.Dead && new Vector2(o.GlobalPosition.X - bp.X, o.GlobalPosition.Z - bp.Z).Length() < Radius * 0.5f) o.Hurt(DeathBurst, DType, FromCombo); Game.I.VfxRing(bp, _baseCol, Radius * 0.5f, 0.35f); } }
                }
                Game.I.DamageWorld(GlobalPosition, Radius, EnemyDmg * dt);   // (NEW) fields break props too
            }
        }
        else
        {
            foreach (var e in Game.I.Enemies.ToArray())
            {
                if (e == null || e.Dead) continue;
                if (Flat(e.GlobalPosition) < Radius) { Game.HurtCredit(e, Power * dt, DType, Src, FromCombo); if (FromCombo) { Game.I.Player?.ComboFromDot(); Game.I.Player?.ChargePersistent(); } if (SlowMul > 0f) e.Slow(0.6f, SlowMul); if (Pull > 0f) e.PullToward(GlobalPosition, Pull * dt); if (RotDps > 0f) e.Bleed(RotDps, 2.5f, true, 0, 1f, RotPersist); }
            }
            Game.I.DamageWorld(GlobalPosition, Radius, Power * dt);   // (NEW) damaging fields break props too
        }

        if (GrantsBlood)
        {
            _bloodTick += dt;
            if (_bloodTick >= 0.8f)
            {
                _bloodTick = 0f;
                var pl = Game.I.Player;
                if (pl != null && Flat(pl.GlobalPosition) < Radius) pl.BloodReward(1f * BloodBankMul);   // local player: Crimson banks a stack, others mend
                Game.I.NetMgr?.BloodAlliesNear(GlobalPosition, Radius, 1f * BloodBankMul);                // (NEW) allies inside get it too — each translated to THEIR witch on their end
            }
        }

        if (PoisonAdd > 0f)   // Creeping Blight: keep stacking additive poison the longer they stand in it
        {
            _poiTick += dt;
            if (_poiTick >= 0.4f)
            {
                _poiTick = 0f;
                foreach (var e in Game.I.Enemies.ToArray())
                    if (e != null && !e.Dead && Flat(e.GlobalPosition) < Radius) { e.Poison(PoisonAdd, 2.5f); if (SlowMul > 0f) e.Slow(0.5f, SlowMul); }
            }
        }

        if (BurnAdd > 0f)   // (NEW) Ember inferno: keep stacking burn on anything standing in it
        {
            _burnTick += dt;
            if (_burnTick >= 0.6f)
            {
                _burnTick = 0f;
                foreach (var e in Game.I.Enemies.ToArray())
                    if (e != null && !e.Dead && Flat(e.GlobalPosition) < Radius) e.AddBurn(BurnAdd, BurnPer, BurnBomb, 0f, BurnOwner);
            }
        }

        float fade = Mathf.Clamp(Dur - _t, 0, 1);
        if (_decal != null) { _decal.Modulate = new Color(_baseCol.R, _baseCol.G, _baseCol.B, 0.9f * fade); _decal.EmissionEnergy = 0.5f + 1.6f * fade; }
        if (_t >= Dur) QueueFree();
    }

    private float Flat(Vector3 v) => new Vector2(v.X - GlobalPosition.X, v.Z - GlobalPosition.Z).Length();
}
