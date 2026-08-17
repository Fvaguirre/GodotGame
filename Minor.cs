using Godot;

// "Minor abilities": tiny passive spell-combos that auto-fire every N combo hits.
// They cost nothing, take no traditional slot, and stack infinitely (any witch can collect them).
// Minor.cs — 'minor' run boons (small stacking buffs awarded outside the main card flow). MinorType lists them; TickMinors applies.
public enum MinorType
{
    MoonMote, LunarFlare,       // Lunar
    ArcaneDart, ManaSpark,      // Arcane
    ThornSnap, Sporeling,       // Nature
    FrostNip, IcePrick,         // Frost
    HexWisp, RotTick,           // Curse
    Glimmer, RadiantMote,       // Holy
    Cinder, Ashflare,           // Ember
    Bloodlet, Clot,             // Blood
    Gust, Zephyr                // Wind (NEW)
}

public static class MinorMeta
{
    public static string Name(MinorType t) => t switch {
        MinorType.MoonMote => "Moon Mote", MinorType.LunarFlare => "Lunar Flare",
        MinorType.ArcaneDart => "Arcane Dart", MinorType.ManaSpark => "Mana Spark",
        MinorType.ThornSnap => "Thorn Snap", MinorType.Sporeling => "Sporeling",
        MinorType.FrostNip => "Frost Nip", MinorType.IcePrick => "Ice Prick",
        MinorType.HexWisp => "Hex Wisp", MinorType.RotTick => "Rot Tick",
        MinorType.Glimmer => "Glimmer", MinorType.RadiantMote => "Radiant Mote",
        MinorType.Cinder => "Cinder", MinorType.Ashflare => "Ashflare",
        MinorType.Bloodlet => "Bloodlet", MinorType.Clot => "Clot",
        MinorType.Gust => "Gust", MinorType.Zephyr => "Zephyr",
        _ => "?" };

    public static DamageType DType(MinorType t) => t switch {
        MinorType.MoonMote or MinorType.LunarFlare => DamageType.Lunar,
        MinorType.ArcaneDart or MinorType.ManaSpark => DamageType.Arcane,
        MinorType.ThornSnap or MinorType.Sporeling => DamageType.Nature,
        MinorType.FrostNip or MinorType.IcePrick => DamageType.Frost,
        MinorType.HexWisp or MinorType.RotTick => DamageType.Curse,
        MinorType.Glimmer or MinorType.RadiantMote => DamageType.Holy,
        MinorType.Cinder or MinorType.Ashflare => DamageType.Ember,
        MinorType.Bloodlet or MinorType.Clot => DamageType.Blood,
        MinorType.Gust or MinorType.Zephyr => DamageType.Wind,
        _ => DamageType.Arcane };

    // base combos-per-proc (stacks shorten this)
    public static int Every(MinorType t) => 12;

    // THE RARITY OF A CANTRIP IS FIXED, and it is a POWER BUDGET rather than a frequency dial. Each one is balanced
    // to its tier, so a Rare cantrip is designed to be better than an Uncommon — the card never rolls at some other
    // rarity with the same effect (which is what it used to do: `MinorCard` was registered across all five tiers and
    // threw the rarity away, so a Legendary Moon Mote and a Common Moon Mote were the identical pickup).
    //
    // WHAT EARNS A TIER — apply this to anything added later:
    //   Common    one small thing, no rider (a single-target bolt, or a tight nova)
    //   Uncommon  the same shape but meaningfully bigger, OR damage plus a light rider
    //   Rare      a real effect: hard CC, repeatable sustain, or resource generation
    //   Epic      two effects at once, or one that scales off a stat/mechanic — a build enabler
    //   Legendary reserved for the witch-locked route cantrips (Player.RouteCharge)
    //
    // TIER BY THE FLOOR, NOT THE CEILING: price a cantrip by what it does for a witch who CANNOT scale it. Hex Wisp
    // reads Epic on a Forsaken (DoomPower is hers alone — nothing outside her tree writes it) and merely good on the
    // other nine, so it sits at Rare. Clot is the same shape: it banks blood for Crimson and quietly mends for
    // everybody else.
    public static Rarity Tier(MinorType t) => t switch {
        // ---- Common: plain, one target or one small burst ----
        MinorType.MoonMote or MinorType.RadiantMote or MinorType.Cinder => Rarity.Common,
        MinorType.IcePrick or MinorType.Sporeling or MinorType.Zephyr   => Rarity.Common,
        // ---- Uncommon: a harder hit, an area, or a light rider ----
        MinorType.ArcaneDart or MinorType.Gust or MinorType.FrostNip    => Rarity.Uncommon,
        MinorType.LunarFlare or MinorType.ManaSpark
            or MinorType.Ashflare or MinorType.RotTick                  => Rarity.Uncommon,
        // ---- Rare: hard CC, sustain, or resource generation ----
        MinorType.ThornSnap or MinorType.Bloodlet
            or MinorType.Glimmer or MinorType.Clot or MinorType.HexWisp => Rarity.Rare,
        _ => Rarity.Common };

    public static Color Col(MinorType t) => DamageTypes.Col(DType(t));

    public static string Desc(MinorType t) => t switch {
        MinorType.MoonMote => "every so often, loose a small moon mote at a foe",
        MinorType.LunarFlare => "periodic faint lunar burst around you",
        MinorType.ArcaneDart => "periodic small arcane dart at a foe",
        MinorType.ManaSpark => "periodic tiny arcane burst around you",
        MinorType.ThornSnap => "periodically snare the nearest foe briefly",
        MinorType.Sporeling => "periodic small nature burst around you",
        MinorType.FrostNip => "periodically chill the nearest foe",
        MinorType.IcePrick => "periodic tiny frost burst around you",
        MinorType.HexWisp => "periodically hex the nearest foe",
        MinorType.RotTick => "periodic tiny curse burst around you",
        MinorType.Glimmer => "periodically mend a sliver of your health",
        MinorType.RadiantMote => "periodic small holy mote at a foe",
        MinorType.Cinder => "periodic small ember at a foe",
        MinorType.Ashflare => "periodic tiny ember burst around you",
        MinorType.Bloodlet => "periodic small blood bolt that leeches a little",
        MinorType.Clot => "periodic tiny blood burst; banks a little blood",
        MinorType.Gust => "periodic small wind dart that nudges a foe back",
        MinorType.Zephyr => "periodic tiny wind burst around you",
        _ => "a minor passive spell" };
}

// an owned minor: tracks its own combo charge; more stacks fire sooner and a touch harder
public class MinorSlot
{
    public MinorType Type;
    public int Stacks = 1;
    public int Charge = 0;
    public int Every => Mathf.Max(5, MinorMeta.Every(Type) - (Stacks - 1));
}
