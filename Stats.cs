// All tunable player stats. Defaults mirror the web build.
// Stats.cs — the full per-run stat block. One instance lives at Player.S.
// THIS IS THE FIRST STOP FOR BALANCE. Defaults here are the "base witch"; Game.ConfigureWitch and
// level-up cards (Upgrade.cs) modify from these. Grouped: damage/cast, vitals/defense, mana, crit,
// spell scaling, shield, combo, dash, ability slots, mark. See DEV_GUIDE.md §7 for what each tunes.
// THE STAT CEILINGS, IN ONE PLACE. They used to be bare literals repeated across Upgrade.cs and PerkTree.cs, and the
// copies disagreed — every one of them is a `Mathf.Min` ASSIGNMENT, so a source with a lower copy of the ceiling did
// not decline to raise the stat, it actively PULLED IT BACK DOWN. Four live regressions came out of that:
//   crit  — the tree capped at 1.00, Keen Eye at 0.60, so a tree-built 0.80 crit dropped to 0.60 on a "+1% crit" card
//   speed — tree 18.0 vs Quicksilver 16.5
//   resist— tree 0.80 vs Warded Skin 0.75
//   range — Far Sight 2.50 vs the affinity ladder's 2.40
// Each read "taking an upgrade makes you worse", and none of them were visible in play. One constant per stat now, so
// a disagreement is impossible rather than merely unlikely.
// A SOFT ceiling: full value up to Knee, then diminishing returns that approach Limit without ever reaching it.
//
// Hard walls are wrong for a run that is meant to go as long and get as broken as you can hold together. Past the old
// cap every further card was a placebo that still printed a number, and the game kept offering them — the further you
// got, the larger the share of each pick-3 that did nothing. Under a curve an upgrade is never dead, only worth less,
// so investment always answers and the pool never has to lie.
//
// Knee is set to the OLD hard cap in every case, so nothing before it changes: identical numbers for the whole early
// and mid game, and the difference only appears past the point where the game previously stopped responding. Limit is
// set where a system genuinely breaks (bolts tunnelling, fields swallowing the arena, the damage floor), not where
// balance gets uncomfortable — that is what the curve is for.
public readonly struct StatCurve
{
    public readonly float Knee, Limit;
    public StatCurve(float knee, float limit) { Knee = knee; Limit = limit; }

    // Exponential approach: each unit spent past the knee closes the same FRACTION of the distance still left to
    // Limit, so a full Knee-to-Limit span's worth of increments buys ~63% of the gap, the next buys 63% of what
    // remains, and so on.
    public float Add(float cur, float amount)
    {
        if (amount <= 0f) return cur;
        if (cur + amount <= Knee) return cur + amount;      // wholly below the knee — untouched
        float over = amount - Godot.Mathf.Max(0f, Knee - cur);
        float c = Godot.Mathf.Max(cur, Knee);
        float span = Godot.Mathf.Max(0.0001f, Limit - Knee);
        return c + Godot.Mathf.Max(0f, Limit - c) * (1f - Godot.Mathf.Exp(-over / span));
    }

    // Has this stat decayed far enough that an increment is no longer worth a card slot? The pool hides a card once
    // its real gain has fallen under a tenth of what it advertises — "never dead" must mean useful, not merely nonzero.
    public bool Spent(float cur, float amount) => amount > 0f && (Add(cur, amount) - cur) < amount * 0.10f;
}

public static class StatCap
{
    //                                          knee (the old hard cap)   limit (where a system actually breaks)
    public static readonly StatCurve Speed       = new StatCurve(18f,     26f);   // past ~26 she outruns chunk streaming
    public static readonly StatCurve CritChance  = new StatCurve(0.60f,   0.95f); // Player.RollCrit's roll-time cap is the limit
    public static readonly StatCurve DmgResist   = new StatCurve(0.80f,   0.90f); // the damage formula floors incoming at 10%
    public static readonly StatCurve SpellRange  = new StatCurve(2.5f,    4f);
    public static readonly StatCurve SpellArea   = new StatCurve(2.5f,    4f);    // past 4x a field swallows the fight
    public static readonly StatCurve SpellDur    = new StatCurve(2.5f,    4f);
    public static readonly StatCurve ProjSpeed   = new StatCurve(2.4f,    3.5f);  // fast bolts step per frame — tunnelling
    public static readonly StatCurve ChargeSpeed = new StatCurve(2.5f,    4f);
    public static readonly StatCurve MaxCharge   = new StatCurve(6f,      9f);
    public static readonly StatCurve ManaMax     = new StatCurve(5f,      8f);
    public static readonly StatCurve DashDist    = new StatCurve(16f,     24f);
    public const int Interventions = 4;   // a COUNT, not a curve — cheating death half a time means nothing
}

// The same treatment for the WITCH-SPECIFIC signatures. These were the ones that actually broke the fantasy: a run is
// meant to end with a broken build, and a witch whose OWN mechanic stops responding has nothing left to invest in.
// Knees are the old hard caps again, so nothing before them moves.
public static class WitchCap
{
    // Crimson. Was `public const int MaxBloodStacks = 12` — a compile-time constant with no card, no perk and no
    // legendary able to touch it. The only witch signature in the game that literally could not grow.
    public static readonly StatCurve BloodStacks  = new StatCurve(12f,   30f);
    // Fae. The ONLY silent ceiling found: the grant was uncapped and the READ clamped, so every node and card past
    // 0.45 bonus did nothing with no signal anywhere. A probability still needs a real ceiling — chaos every hit is
    // not a build — so this one approaches 0.85 rather than 1.
    public static readonly StatCurve WildMagic    = new StatCurve(0.60f, 0.85f);
    public static readonly StatCurve WildPower    = new StatCurve(3f,    5f);
    public static readonly StatCurve GustPower    = new StatCurve(2.5f,  4.5f);    // Gale
    public static readonly StatCurve UltCharge    = new StatCurve(2.5f,  4f);      // Lunar
    public static readonly StatCurve CrescentSize = new StatCurve(2.9f,  4.5f);    // Lunar
    public static readonly StatCurve DoomSplash   = new StatCurve(0.6f,  0.85f);   // Forsaken
    // Verdant. GroveBonusEnts is RAW grants; MaxEnts curves it. Limit 16 → 20 ents at the asymptote.
    public static readonly StatCurve Ents         = new StatCurve(8f,    16f);
}

public class Stats
{
    public float Atk = 1.0f;
    // 0.38, was 0.28. At 0.28 the primary fired 3.6x a second and read as a machine gun — which is what made the
    // finishers and the charged shot feel like interruptions to the real attack rather than the payoff for it. Every
    // warden keys off this one number; the per-witch character comes from the multipliers at each cast site
    // (Ember x0.6 channel, Fae x1.5 throw, Arcane x1.7 volley recovery), and those all move with it.
    //
    // CADENCE ONLY — per-shot damage is deliberately NOT compensated yet, so the raw change can be felt before it is
    // balanced. Be aware of what that means while playing it:
    //   · projectiles, Arcane missiles and Ember's cone deal FIXED damage per hit, so their DPS drops ~26% with this;
    //   · Frost and Forsaken beams multiply their damage BY the tick interval, so their DPS is unchanged;
    //   · and enemies already carry +50% HP at half the count from the density pass, so per-foe time-to-kill roughly
    //     doubles until the damage side lands.
    public float FireCd = 0.38f;
    public float Speed = 9.0f;
    // 0.95, was 1.4 — this is a FILL RATE, so it is 1/x seconds to full: 0.71s becomes ~1.05s. Under a second the
    // right-click never read as "charging", it read as a slightly delayed second attack. NOTE the upgrade ceiling
    // (StatCap.ChargeSpeed limit 4.0) is unchanged, so a built kit still reaches full in 0.25s — if the charge feels
    // too quick LATE as well, the cap is the number to move, not this one.
    public float ChargeSpeed = 0.95f;
    public float MaxCharge = 3.0f;
    public int   Pierce = 0;
    public float MaxHp = 100f;
    public float Lifesteal = 0f;
    public float DmgResist = 0f;       // fraction of incoming damage ignored (0..~0.8)
    public float JumpMul = 1f;         // jump-height multiplier
    public float PickupRange = 8.0f;   // (TUNE) XP-orb collection radius — generous base for every witch (was 1.8); Lodestone cards + magnets extend it further

    public float ComboPow = 0.03f;
    public int   ComboCap = 8;
    public float ComboWindow = 1.4f;
    public int   SplitEvery = 0;       // Crescendo: every Nth combo cast splits

    public float DashDist = 7f;
    public float DashCd = 2.6f;
    public int   DashCharges = 1;

    public float ManaMax = 2f;   // (META) base 2 → 3 permanently via the gold meta-tree, → 5 in-run via Deep Reserve
    public float ManaGain = 0.2f;

    // crit (direct hits only — not DoTs, not AoE), spell sizing, and luck
    public float CritChance = 0.05f;   // chance a direct hit crits
    public float CritDamage = 0.5f;    // extra damage on crit (×(1+this))
    public float SpellRange = 1.0f;    // bolt/beam/projectile range multiplier
    public float SpellArea = 1.0f;     // AoE size multiplier (fields, blood lash/tide, blast ults)
    public float SpellDur = 1.0f;      // DURATION multiplier — ground fields last longer and ult timers drain slower
    public float ProjSpeed = 1.0f;     // projectile travel-speed multiplier (all non-hitscan bolts)
    public float Luck = 0f;            // biases upgrade-card rarity upward

    // shields
    public float ShieldPct = 0.20f;    // shield capacity as fraction of max HP
    public float ShieldDelay = 4.0f;   // seconds after a hit before regen
    public float ShieldRegen = 0.8f;   // shield/sec once regenerating

    // resonance (lunar damage meter)

    // finishers / modifiers
    public int   FinSlots = 2;   // (META) base 2 → 3 permanently via the gold meta-tree, → 5 in-run via Coven Bond
    public int   ModSlots = 1;   // (META) base 1 → 2 permanently via the gold meta-tree, → 3 in-run via Coven's Reach

    // hex mark
    public int   MarkJumps = 1;
    public float MarkAmp = 1.3f;
}
