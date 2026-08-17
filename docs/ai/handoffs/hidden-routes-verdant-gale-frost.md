# Hidden routes as mechanics — Verdant, Gale, Frost (and the cantrip-charging fix)

Branch `stone-of-unweaving`, last commit `2c45af4` (which carried Lunar/Divine/Crimson). **Everything below is
UNCOMMITTED.** Build `0 Warning(s) 0 Error(s)`.
Companions: `crimson-blood-economy.md` (route-communication rules), `lunar-routes-and-ice-wall.md`.

## 1. Objective & intended behavior

Continue rewriting each witch's three HIDDEN perk routes from stat bundles into MECHANICS. Six of these nine were
near-duplicates of a VISIBLE ★ keystone in the same tree — Skydancer was `+2 dash / +2.5 dist / +25% jump` while
Windwalker ★ two rows above it was `+2 dash / +3 dist / +20% jump` — so the hardest content in the tree paid out a
node you can see from the start. Verdant, Gale and Frost are done; **Forsaken, Ember, Arcane, Fae + the generics
remain.**

## 2. Current status

**All nine built, asserted by scenario, UNPLAYED.**
- *Grovekeeper* — every ent rises plated with **1-3 thorn charges, rolled once at spawn**; each eats a hit outright
  and bursts (nature damage + root + poison, scaled by ent-damage and area cards). Never refreshed: spent is spent.
- *Ancient Warden* — the nearest living ent within `25u × SpellRange` eats **30%** of every incoming blow, taken as
  real damage. With no ent in reach the blow passes through UNCHANGED, so the route is never a downgrade.
- *Worldtree* — ent melee applies her **full** `PoisonDps` (was half), and **one ent in three spawns as a NEEDLER**
  that holds ~12u and snipes her poison needles via `Player.EntNeedle`.
- *Duelist* — **every hit she lands while `Airborne` crits**, via `RollCrit` itself so it covers her whole kit.
- *Skydancer* — her dash **cuts everything it passes through** (once per foe per dash); a kill refunds a charge.
- *Storm Sovereign* — a **full** slam Flings the pack skyward and restores her jump pool, so slam → follow → air-slam
  is a loop. Only when the slam actually connected.
- *Frozen Sniper* — the spear gains **+2.5% damage per metre flown, capped at +100%**, measured on the Bolt.
- *Frost Fortress* — every shatter she causes **plates her in RIME**; a rime plate breaking freezes and damages
  whatever was pressing her.
- *Absolute Zero* — every **40 combo gain** banks an INTERCEPT. The next shot aimed at her **inside 10u** freezes in
  mid-air as a `FrozenShot`; **any** frost damage shatters it into an area freeze. Scales with Damage/Area/Duration.

**RIME IS A THIRD ARMOR KIND** (`Player.ArmorKind.Blood|Thorn|Rime`), and it joined `GrantRandomArmor`'s roll — so
ward drops and the chest ward-fill can hand it to **any** witch, not only the one hidden route that introduced it.

**CANTRIP CHARGING — FIXED for all four combo-gated routes** (see §3). This changed Lunar/Divine/Crimson too.

## 3. Constraints & decisions (the "why")

**Combo-gated routes charge like MINORS, not off the live counter.** `MinorSlot.Charge += gain` and only zeroes when
it FIRES; a broken chain never resets it. The routes originally keyed on `Combo / N` crossing a multiple, which
silently demanded N hits in ONE UNBROKEN chain, because `Combo` resets to **0** the moment the window lapses
(`Player.cs` Tick). These routes are drawn in the minor row *as cantrips*, so they must charge as cantrips. All four
now go through `Player.RouteCharge` (accumulate → fire → subtract; `while`, not `if`, so a big gain cannot swallow a
payload). A payload with no valid target refunds to `every - 1`, NOT to a full bar, or the drain loop spins forever.
Absolute Zero's banked CHARGE is never wiped by a lapsed chain — only progress toward the next one.

**A ranged minion must not path through its target.** `FormationGoal` puts each ent on a fixed golden-angle slot on a
disc around the foe; for a shooter that slot can sit diametrically opposite, and the straight walk to it goes THROUGH
the foe. Measured: a needler placed 16u out arrived at 4.5u, inside melee range, while its goal radius read a
perfectly correct 13.4u. `Thornling.FiringGoal` keeps its CURRENT bearing and corrects only the radius.

**Route tells, all gated on the route being on** (per the rules in `crimson-blood-economy.md` §3): thorn barbs
bristling on each plated ent's crown; a green tether snapping to whichever ent ate the blow; a "Needler" nameplate
plus a back-quiver of thorns; an `ALOFT` chip that is a STATE not a countdown; an `INTERCEPT` chip reporting the
banked count; rime armor pips in pale blue; the spear visibly swelling as it flies.

**Never tint an additive VFX with a pale element colour.** `FrozenShot` first used `DamageTypes.Col(Frost)` at
emission 0.9 with a 2.2-energy core and rendered as a small white blob **indistinguishable from the Frost witch's own
ambient snow**. Now a saturated `(0.16, 0.52, 0.95)`, emission 0.45, bigger, with shards for silhouette.

**Judge world-space tells in FIRST PERSON.** Both scenarios originally called `ToggleThirdPersonPlay`, which parks a
large translucent witch between the lens and the thing under test; two reframings could not get the thorn barbs into
a countable state past her.

**Assert GRANTS, not pool levels.** `ArmorCount` is a terrible proxy for "did this grant a charge" — anything hitting
her pops one. The brim assertion failed on a *working* brim for exactly this reason; `Player.ArmorGrants` is
monotonic. Same lesson as `BrimCount`.

## 4. Files & major symbols

- `Player.cs` — `Grovekeeper`/`AncientWarden`/`Worldtree`/`Duelist`/`Skydancer`/`StormSovereign`/`FrozenSniper`/
  `FrostFortress`/`AbsoluteZero`; `RouteCharge`, `EntShare`, `WardenTetherVfx`, `EntNeedle`, `SkydancerCut`,
  `UpdateZeroIntercept`, `GrantRimeArmor`, `ArmorKind`, `ArmorGrants`, `ZeroCharges`/`ZeroEvery`/`ZeroReach`,
  `SniperPerMetre`/`SniperMaxBonus`, `WardenShare`/`WardenReach`
- `FrozenShot.cs` (UNTRACKED) — `All`, `FrostTouch`, `Shatter`, `Melt`
- `Thornling.cs` — `ThornArmor`, `Needler`, `FiringGoal`, `ThornBurst`, `UpdatePips`, `NeedleRange`/`NeedleStandoff`
- `Bolt.cs` — `Flown`, `DmgPerMetre`/`DmgFlownCap`/`FlownMul`; frost bolts call `FrozenShot.FrostTouch` in flight
- `Enemy.cs` — `ShatterFreeze` grants rime · `Hud.cs` — armor pips switch on `ArmorKind`
- `PerkTree.cs` — `VerdantRoutes`/`GaleRoutes`/`FrostRoutes` · `dev/ai/AiTestRunner.cs` — `verdant_routes`,
  `gale_routes`, `frost_routes`

## 5. Tests / validation performed

- `dotnet build -v quiet -nologo` → **0/0** after every change.
- `verdant_routes` → passed. 6/6 ents plated in 1-3 (spread 1..3); a plated ent takes a hit at **no HP loss**,
  spends exactly one charge, and the burst hurts a foe (46.7→34.5). Warden: 100 dmg → she takes 70.0 / ent 30.0, and
  **100.0 with no ent in reach**. Worldtree: 3 needlers of 9; needler holds 12.4u and still kills + poisons.
- `gale_routes` → passed. Duelist grounded **0/200** crits at 0% crit chance, airborne **200/200**, chip 0.00 → 1.00.
  Skydancer cut **3/3** in one dash. Storm Sovereign lifted the pack's mean Y 0.78 → 2.01, she ends airborne.
- `frost_routes` → passed. Sniper 6u → 14.9 dmg vs 34u → 24.7. Fortress: rime 0→1 on shatter; the plate breaking
  froze the attacker solid (`frozen=True`, threshold 1.54). Absolute Zero: 40 gain → 1 charge, chip agrees; a 34u
  shot spends **nothing**; a 7u shot freezes (charges 1→0, bolts 0); frost touch shattered it and froze **3/3**.
- Regression after the charging change: `lunar_routes`, `divine_routes`, `blood_dump` → all passed.
- `perk_audit` → **PASSES, 0 dead** across 360 nodes + 30 routes, all node-sets unique, no description clipping.
  The 5 "dead Forsaken perks" reported here for several sessions (`Farhex`, `Anathema`, `Sympathy`, `Grim Chorus`,
  `Deep Hex`) were **never dead** — the audit's observed-stat enumeration simply had no entry for `DoomPower`,
  `DoomSpreadRadius` or `DoomSplashBonus`, so a node whose only effect was one of them looked inert. `DoomPower` is
  read by her beam, cloud, minors, mods, finishers and ult; the other two reach the enemy via `CasterProfile`. The
  three fields (plus `DoomFocus`/`DoomRate`) are now enumerated and the audit is clean.
- Inspected by eye: the plated-ent row, the thorn burst, the warden tether, the needler at its firing line, both
  ALOFT chip states, the skydancer cut, the storm launch, rime pips, and the frozen shot before/after its re-tint.

## 6. Current failures / uncertainties

1. **Nothing here is playtested.** Duelist (guaranteed crit while airborne) is the most likely to need a nerf; the
   lever is to make it +crit-chance, or first-hit-per-foe, rather than unconditional.
2. **Ancient Warden can farm the grove to death** — 30% of every blow is real ent damage and ents do not regenerate.
   Pairs deliberately with Grovekeeper; alone it may just delete the grove.
3. **MP is untested throughout.** `Thornling.ThornArmor`/`Needler` are NOT in `MinionSnapshot`, so an ally sees an
   unplated plain ent. `FrozenShot` is local-only. Rime is not distinguished in `ArmorPacked` (the ally roster shows
   only a total, so nothing renders wrong today).
4. **Absolute Zero vs a bolt storm** — one intercept per frame, one per charge; a caster pack will simply spend her
   bank. Intended, unproven.
5. **`FrozenShot` melts silently after `10s × SpellDur`.** The block pulses for its last second, but a wasted charge
   may still feel bad.
6. The needler's damage rides `MinionDamage()` while her own primary volley is a burst of several needles — a
   needler may end up out-damaging a melee ent per second. Not measured.

## 7. Briefly-rejected approaches

A `Frozen` flag on `EnemyBolt` (it stays in `EnemyBolt.All`, so the HUD keeps drawing a threat arrow at a dead shot
and the next intercept re-freezes the same bolt). Reusing `FormationGoal` for needlers (paths through the target).
Driving Duelist's airborne assertion through the jump input (the press never took; it also tests two things at
once). Keeping the combo routes on the live `Combo` counter (demands an unbroken chain no cantrip requires).
Asserting the brim via `ArmorCount` (a brute pops the charge before the read).

## 8. Next 3 concrete actions

1. Play all nine. Tune Duelist first, then Ancient Warden's 30% against ent attrition.
2. Do the remaining routes — Forsaken, Ember, Arcane, Fae + the generics — applying the same rules.
3. Commit. The tree is large and uncommitted on top of `2c45af4`, and the user is actively playing it.
