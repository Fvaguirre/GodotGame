# Cantrip rarities, cross-witch element gates, and the FaeWitch swap bug

Branch `stone-of-unweaving`. **Committed** (see §5). Build `0 Warning(s) 0 Error(s)`.
Companions: `hidden-routes-verdant-gale-frost.md`, `hidden-routes-forsaken-ember-arcane.md`.

## 1. Objective & intended behavior

Give the 18 cantrips (minors) real rarities, make their power ladder with those rarities, put them somewhere worth
finding, and start opening one-witch stats to any witch who has actually invested in that element through gear.

## 2. Current status

**CANTRIP RARITIES — done.** Each cantrip now has ONE fixed tier (`MinorMeta.Tier`) and is balanced to it:
**6 Common · 7 Uncommon · 5 Rare · 0 Epic**. Coefficients ladder with the tier — bolts `0.40 / 0.55 / 0.75`, novas
`0.30 / 0.45 / 0.60`. Epic is deliberately empty as headroom for cantrips added later; Legendary stays reserved for
the seven witch route cantrips.

**THE POOL — restructured.** Was two defs that each drew a RANDOM cantrip out of 18 at build time; now 18 discrete
defs (`UpgradePool.MinorDefs`). That is what made per-cantrip rarity possible, and it also fixed a bug where one
pick screen could offer the same cantrip twice.

**THE GOLD EFFIGY IS THE CANTRIP SHRINE.** Fortune (kind 2) had a theme of exactly two cards — `Keen Eye`,
`Black Cat` — so its pick-3 could only ever show those two at different rarities. Every cantrip joined the theme;
measured ~90 of 120 offers across 40 rolls are now cantrips.

**CROSS-WITCH ELEMENT GATES — started.** `Player.OwnsElement(DamageType)` tests her own element plus every equipped
finisher / modifier / cantrip (all three already expose `DType`). Three cards gate on it: **Deepening Dread**
(+Doom power, any Curse ability), **Wyrdtangle** (+Wild Magic chance) and **Ill Fortune** (+Wild Magic damage, any
Fae ability). Wild Magic's chance roll used to hard-return unless `FaeWitch`; it now keys on `WieldsFae`.

**BUG FIXED — `ChangeWitch` never cleared `FaeWitch`.** It reset the other eight flags but not that one, and
`WitchIndex` reads `FaeWitch ? 9 : ...` FIRST — so once a run had ever been the Fae witch she stayed witch 9 through
every later swap AND through a restart. Perk tree, affinity-card gating, HUD readouts and every `WitchIndex`-keyed
branch all kept answering "Fae". The same omission was in the run-restart path; both fixed.

## 3. Constraints & decisions (the "why")

**A cantrip's rarity is a POWER BUDGET, not a frequency dial.** One fixed tier each, balanced to it. What earns a
tier: Common = one small thing, no rider · Uncommon = bigger, or a light rider · Rare = a real effect (hard CC,
sustain, resource generation) · Epic = two effects, or one scaling off a stat · Legendary = route cantrips only.

**TIER BY THE FLOOR, NOT THE CEILING.** Price a cantrip by what it does for a witch who CANNOT scale it. Hex Wisp
reads Epic on a Forsaken and merely good on the other nine, so it sits at Rare. Clot is the same shape (banks blood
for Crimson, mends for everyone else).

**Element gates are ownership, not equipped-this-instant** — a gate that flickers would let a card appear and vanish
between rerolls of one pick screen. The stats behind them are self-gating anyway: Wild Magic chance does nothing
when nothing Fae is dealing damage, so swapping the source out makes the stat DORMANT, not wasted.

**Only gate stats with a REAL cross-witch consumer.** Doom Power qualifies (Hex Wisp + five Curse mods); Wild Magic
qualifies (`FaeSkip`/`FairyRing`/`WispRoad`). Ember burn, Frost shatter, poison and gust power were checked and
REJECTED — their stats are only consumed by their own witch's code, so a card would be a dead pick wearing an
unlock.

**"+X% element damage" cards deliberately still do NOT roll cross-witch.** `ElementBonus` is a single scalar and
`ElementDmgMul(t)` only applies it when `t == WitchDamage`, so a cross-witch "+Fae damage" card would silently buff
her own element instead — the card would lie. Fixing that needs the per-element array in §8.

## 4. Files & major symbols

- `Minor.cs` — `MinorMeta.Tier(MinorType)` + the tier-budget rules
- `Upgrade.cs` — `MinorDefs()`, `MinorCard` (now labelled `CANTRIP`), `ThemeChance` seeding, the three gated
  element cards (`Deepening Dread`, `Wyrdtangle`, `Ill Fortune`)
- `Player.cs` — `OwnsElement(DamageType)`, `WieldsFae`, retuned `FireMinor` coefficients, the Wild Magic clock gate
- `Game.cs` — `ChangeWitch` + the run-restart reset now clear `FaeWitch`
- `dev/ai/AiTestRunner.cs` — `CardPoolAudit` gained a cantrip-tier section, a gold-effigy stocking check and a
  cross-witch gate check; its duplicate-title detector now strips `s` too

## 5. Tests / validation performed

- `dotnet build -v quiet -nologo` → **0/0** after every change.
- `card_pool_audit` → passed. `CANTRIP tiers: 6 Common · 7 Uncommon · 5 Rare · 0 Epic · 0 Legendary (of 18 found)`,
  each at exactly one rarity. `GOLD effigy: ~90 of 120 offers across 40 rolls were cantrips`. Cross-witch on a bare
  Lunar witch: `fae owned False->True (wields False->True), cards 0->6 | curse owned False->True, cards 0->3`.
- `perk_audit` → passed, **0 dead** across 360 nodes + 30 routes.
- `fae_routes` → passed after the `FaeWitch` fix (the fix touches every witch-swap path).
- **Nothing is playtested.**

## 6. Current failures / uncertainties

1. **The gold effigy is now ~75-85% cantrips.** Proportional to its card count (18 vs 2), but it may read as having
   swallowed the Fortune theme. One-line ratio change if so.
2. **Epic is empty by design** — correct today, but it means no cantrip currently occupies the tier.
3. **The retuned coefficients are unplayed.** The Rare band (bolt 0.75 / nova 0.60) is the most likely to be too hot.
4. **`card_pool_audit`'s duplicate-title check now strips every `s`.** Deliberate (cards pluralise off their own
   number, which produced three false collisions), but it means two cards differing ONLY in an `s` would collide
   silently.
5. **The `FaeWitch` fix is unplayed in the swap flows it actually affects** (shop witch-swap, run restart). The
   audit exercises `ChangeWitch` directly.

## 7. Briefly-rejected approaches

Letting a cantrip roll at several rarities with identical effect (what it did before — rarity meant nothing).
Granting bonus stacks for rolling a cantrip above its base tier (dropped once tiers became fixed). Gating Ember /
Frost / poison / gust stats cross-witch (no non-native consumer — dead picks). Making element-damage cards
cross-witch without the per-element array (the bonus would land on the wrong element).

## 8. Next 3 concrete actions

1. **Per-element damage array** — the agreed next change: `Player.ElemBonus[]` replacing the `ElementBonus` scalar;
   `ElementDmgMul(t)` reads that type's slot; ladder cards write their own slot (behaviour unchanged); those cards
   then offered to anyone who `OwnsElement(t)`, native always qualifying; **Witchfire drops +6% → ~+3.5%** so the
   generic pick stops being strictly better than committing. `CasterProfile` must carry the array — that is a
   multiplayer WIRE-FORMAT change and the only part that can break quietly.
2. Play the cantrip tiers and the three route batches; first knobs are the Rare coefficients and the gold-effigy ratio.
3. Consider whether Epic should be filled by the cantrips being added, or stay headroom.
