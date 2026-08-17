using Godot;

// Modifier.cs — ModType enum + ModMeta metadata for CHARGED-CAST MODIFIERS (riders that fire on your
// charged release: chill/root/blast/ground/etc.). Granted by a ModCard (Upgrade.cs), equipped via
// Player.EquipModifier, and applied in Player.ApplyChargedMods (switch on m.Type, reading magnitude
// from the equipped Modifier). To add one: extend this enum + ModMeta, handle it in ApplyChargedMods,
// add a ModCard Def in UpgradePool. Witch-agnostic, like finishers. See DEV_GUIDE.md §6.3.
public enum ModType { FrostWall, Bramble, Sunder, HexMark, Moonbeam, Consecrate, Smite, Hemorrhage, CrimsonPool, SanguineSpikes, Implosion, Whirlwind, Meteor, Eruption, FrostNova, Spore, Cursefield, Moonfall, ArcaneVortex, ArcStorm, Turncoat, Fray, Effigy, Pincushion, DustDevil }   // FrostWall replaced the old Frost Veil (redundant with FrostNova); ArcaneVortex/ArcStorm = Arcane; Effigy/Pincushion/DustDevil = the Doom kit. APPEND ONLY. RETIRED: Turncoat and Fray — replaced by Pincushion and DustDevil respectively; both keep their enum slot and their ApplyChargedMods case for save compat, but have no card Def and no upgrade-path row, so no roll path can grant either (same status as FinType.HexField).

public static class ModMeta
{
    public static string Name(ModType t) => t switch {
        ModType.FrostWall => "Frost Wall",
        ModType.Bramble => "Bramble Root",
        ModType.Sunder => "Sunder Burst",
        ModType.HexMark => "Hex Mark",
        ModType.Moonbeam => "Moonwell Beam",
        ModType.Consecrate => "Consecrated Ground",
        ModType.Smite => "Smite",
        ModType.Hemorrhage => "Hemorrhage",
        ModType.CrimsonPool => "Crimson Pool",
        ModType.SanguineSpikes => "Sanguine Spikes",
        ModType.Implosion => "Implosion",
        ModType.Whirlwind => "Whirlwind",
        ModType.Meteor => "Meteor Strike",
        ModType.Eruption => "Eruption",
        ModType.FrostNova => "Frost Nova",
        ModType.Spore => "Spore Cloud",
        ModType.Cursefield => "Cursefield",
        ModType.Moonfall => "Moonfall",
        ModType.ArcaneVortex => "Arcane Vortex",
        ModType.ArcStorm => "Arc Storm",
        ModType.Turncoat => "Turncoat",       // RETIRED — unobtainable, replaced by Pincushion
        ModType.Pincushion => "Pincushion",
        ModType.DustDevil => "Dust Devil",
        ModType.Fray => "Fray",
        ModType.Effigy => "Effigy",
        _ => "?" };

    // hover-tooltip description for the swap / grimoire screens
    public static string Desc(ModType t) => t switch {
        // (FIX) was written for the old rarity-driven system ("longer at higher rarity", "1 → 4") — abilities are always
        // Common-framed now and every one of those numbers comes from the Permafrost path in the upgrade tree.
        ModType.FrostWall => "A full charge raises a wall of frost that blocks enemies. It shatters after a few seconds, damaging nearby foes. Permafrost lengthens it and lets you keep more walls live at once (1 → 5); casting past your limit shatters your oldest wall early.",
        ModType.Bramble => "Charged casts entangle, briefly rooting foes they hit.",
        ModType.Sunder => "Charged casts erupt on impact for bonus Ember splash damage.",
        ModType.HexMark => "Charged casts mark foes; the mark amplifies damage and leaps to nearby enemies.",
        ModType.Moonbeam => "A full charge leaves a burning shaft of moonlight on the ground.",
        ModType.Consecrate => "A full charge consecrates the ground, searing foes who stand on it.",
        ModType.Smite => "Charged casts call down a holy smite on the struck foe.",
        ModType.Hemorrhage => "Charged casts inflict bleeding that ticks for damage over time.",
        ModType.CrimsonPool => "A full charge leaves a blood pool that slows foes and banks stacks for you.",
        ModType.SanguineSpikes => "Charged casts loose blood spikes; kills bank a stack (Crimson) or mend others.",
        ModType.Implosion => "A full charge damages the area, then yanks the survivors inward.",
        ModType.Whirlwind => "A full charge spawns a stationary tornado: it grinds foes, and any player can launch off it like a jump pad.",
        ModType.Meteor => "A full charge calls down a meteor where it lands — a heavy Ember blast that stacks burn.",
        ModType.Eruption => "A full charge erupts the ground: molten rock heaves up and a flame ring blasts outward, knocking foes back (higher rarities fling the small ones skyward).",
        ModType.FrostNova => "A full charge bursts a nova of frost — damage, a chunk of freeze stacks, and a slow to everything around the impact.",
        ModType.Spore => "A full charge releases a spore cloud that poisons foes in it and keeps ticking Nature damage for a few seconds.",
        ModType.Cursefield => "A full charge opens a cursed field: it marks foes inside (amplifying damage) and slows them while it lingers.",
        ModType.Moonfall => "A full charge calls down a shaft of moonlight — a Lunar nova that can crit and briefly slows what it hits.",
        ModType.ArcaneVortex => "A full charge tears open a swirling arcane vortex (~5u, grows with rarity & area) that slows and grinds every foe inside it, wreathed in raw arcane lightning.",
        ModType.ArcStorm => "A full charge looses a bolt of arcane chain-lightning at a random foe in sight — it forks to nearby enemies (2 jumps → 6 at legendary).",
        ModType.Pincushion => "A full charge calls giant voodoo pins into the sky around the spot you hit. They come down at an angle and jab everything in the circle, banking Doom — and every foe a pin pierces makes the pins that follow bank MORE. Each pin rolls its own crit.",
        ModType.DustDevil => $"A full charge kicks up a stationary violet dust devil where it lands. Everything caught in the circle banks Doom while it stands, and anything that strays into its eye is flung skyward.",
        ModType.Turncoat => "A full charge turns the foe you hit: it attacks the nearest enemy once with its own attack — a brute runs over and swings, an archer puts its shot into a friend. Dooms both.",
        ModType.Fray => "A full charge snaps the threads outward: half of the struck foe's Doom is COPIED onto everything nearby. It sets nothing off — it loads a crowd.",
        ModType.Effigy => "A full charge nails your doll to the foe you hit. For a while, a share of all damage you deal to anything ELSE is banked as Doom on it. One effigy at a time.",
        _ => "" };

    public static string Tag(ModType t) => t switch {
        ModType.FrostWall => "FW", ModType.Bramble => "BR", ModType.Sunder => "SB",
        ModType.HexMark => "HX", ModType.Moonbeam => "MW",
        ModType.Consecrate => "CG", ModType.Smite => "SM",
        ModType.Hemorrhage => "HM", ModType.CrimsonPool => "CP", ModType.SanguineSpikes => "SS",
        ModType.Implosion => "IP", ModType.Whirlwind => "WW",   // (FIX) both were missing — the HUD mod strip drew them as "?"
        ModType.Meteor => "MT", ModType.Eruption => "ER",
        ModType.FrostNova => "FN", ModType.Spore => "SP", ModType.Cursefield => "CF", ModType.Moonfall => "MF",
        ModType.ArcaneVortex => "AV", ModType.ArcStorm => "AS",
        ModType.Turncoat => "TC", ModType.Fray => "FY", ModType.Effigy => "EF",
        ModType.Pincushion => "PC", ModType.DustDevil => "DD",
        _ => "?" };

    public static DamageType DType(ModType t) => t switch {
        ModType.FrostWall => DamageType.Frost,
        ModType.Bramble => DamageType.Nature,
        ModType.Sunder => DamageType.Ember,
        ModType.HexMark => DamageType.Curse,
        ModType.Moonbeam => DamageType.Lunar,
        ModType.Consecrate => DamageType.Holy,
        ModType.Smite => DamageType.Holy,
        ModType.Hemorrhage => DamageType.Blood,
        ModType.CrimsonPool => DamageType.Blood,
        ModType.SanguineSpikes => DamageType.Blood,
        ModType.Implosion => DamageType.Wind,
        ModType.Whirlwind => DamageType.Wind,
        ModType.Meteor => DamageType.Ember,
        ModType.Eruption => DamageType.Ember,
        ModType.FrostNova => DamageType.Frost,
        ModType.Spore => DamageType.Nature,
        ModType.Cursefield => DamageType.Curse,
        ModType.Moonfall => DamageType.Lunar,
        ModType.ArcaneVortex => DamageType.Arcane,
        ModType.ArcStorm => DamageType.Arcane,
        ModType.Turncoat => DamageType.Curse,
        ModType.Pincushion => DamageType.Curse,
        ModType.DustDevil => DamageType.Curse,
        ModType.Fray => DamageType.Curse,
        ModType.Effigy => DamageType.Curse,
        _ => DamageType.Arcane };

    public static Color Col(ModType t) => DamageTypes.Col(DType(t));
}

public class Modifier
{
    public ModType Type;
    public float Mag;
    public Rarity Rarity;
    public int[] Stat = new int[3];   // (OVERHAUL) per-ability upgrade tree: 3 stat paths, each stacks 0-4
    public int[] Evo = new int[2];    // 2 evolutions, each stacks 0-4 (unlock → amplify)
    // (MASTERY) once all five paths are maxed the ability stops being offered — Mastery is what keeps it growing after
    // that. It rides on top of the three STAT paths, so it automatically scales whatever THIS ability's stats govern
    // (damage / radius / duration / Doom / fling / count …) with no per-ability table to author or keep in sync.
    // Deliberately NOT applied to the evolutions: those are unlock-then-amplify gates, and pushing one past its cap
    // could re-trigger a spawn rather than strengthen it.
    public int Mastery = 0;
    public int SVal(int i) => (i >= 0 && i < 3 ? Stat[i] : 0) + Mastery;
}
