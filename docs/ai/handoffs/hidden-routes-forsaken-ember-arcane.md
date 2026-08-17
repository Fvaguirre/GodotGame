# Hidden routes as mechanics — Forsaken, Ember, Arcane, Fae (the last four witches)

Branch `stone-of-unweaving`, last commit `2c45af4`. **Everything below is UNCOMMITTED.** Build `0 Warning(s) 0 Error(s)`.
Companions: `hidden-routes-verdant-gale-frost.md`, `crimson-blood-economy.md` (the route-communication rules).

## 1. Objective & intended behavior

Final batch of the hidden-route rewrite: stat bundles → mechanics. Eight of these twelve were again near-duplicates
of a visible ★ keystone in the same tree (Soul Eater ≈ Soul Glutton ★, Doom Herald ≈ Coven's Grip ★, Firestarter ≈
Conflagration ★, Skyfire ≈ Falling Sky ★, Phase Walker ≈ Blinkmaster ★, Fatespinner ≈ Wyrdmother ★, Thornrunner ≈
Windrunner ★ + Thornward ★, and **Ringmistress was a byte-for-byte copy of Court Eternal ★** — identical effects at
identical magnitudes, the worst case in the tree).

**ALL TEN WITCHES ARE NOW DONE.** Only the generic fallback routes remain, and those are unreachable while every
witch has a themed tree.

## 2. Current status

**All nine built, asserted by scenario, UNPLAYED.** Designs are the user's own spec.
- *Hexer* — a foe that dies still carrying Doom hands the remaining bank to the nearest **un-doomed** foe; the hex
  walks the pack. Bounded by the existing `DoomMaxGen`.
- *Soul Eater* — a Doomed foe of hers dying raises a **`Wraith`**: the same body it died in, translucent and
  curse-lit, which floats to the nearest enemy and bursts for **20% of that host's MAX HP** (`WraithHpFrac`) in 5u ×
  SpellArea.
- *Doom Herald* — a passive **8u × SpellArea** ring around her that banks Doom into anything standing in it.
- *Firestarter* — burning foes set light to neighbours (4.5u × SpellArea), budget-capped.
- *Skyfire* — her charged meteor is followed by 3-6 staggered smaller strikes scattered across the same ring.
- *Cataclysm* — every **75 combo** a **`FireTornado`** spawns 8u in front of her, hunts the densest knot of enemies
  for 5s × SpellDur, burns continuously and **flings each foe once**.
- *Spellblade* — every **25 combo** an **`ArcaneSword`** forms overhead, aims, hurls itself point-first, damages and
  **marks** its victim.
- *Phase Walker* — dashing starts a **phasewalk**: 5s × SpellDur of total immunity + a light mend, cancelled the
  instant SHE attacks (her own DoTs/fields do not cancel it).
- *Singularity* — an **arcane-marked** foe dying collapses into a `Singularity` that drags the pack in for
  1.1s × SpellDur, then implodes.
- *Ringmistress* — when a revel's timer runs out its guardians **loose themselves outward**, each flying straight
  along its own orbit radius for **28u × SpellRange**, piercing everything in that lane.
- *Fatespinner* — every **60 combo** her Wild Magic overflows into a **whole random finisher at a random level**,
  0-4, luck-weighted and steeply top-heavy-rare (level drives stat stacks, rarity and power together; only level 4
  unlocks an evolution).
- *Thornrunner* — her dash reaches **50% further** and drags a trail of pink fae **briars** that prick and slow.

**PERK AUDIT IS CLEAN — and the "5 dead Forsaken perks" were never real.** `Farhex`, `Anathema`, `Sympathy`,
`Grim Chorus` and `Deep Hex` audited as dead for several sessions because the harness's observed-stat enumeration had
no entry for `DoomPower`, `DoomSpreadRadius` or `DoomSplashBonus`. All three are live (`DoomPower` feeds her beam,
cloud, minors, mods, finishers and ult; the other two reach the enemy via `CasterProfile`). Added them — **0 dead
across 360 nodes + 30 routes.**

## 3. Constraints & decisions (the "why")

**Death-triggered routes must not read live state that death has already cleared.** Soul Eater originally fired when
her BEAM landed the killing blow on a Doomed foe — measured, that almost never happens, because her beam's direct
tick is deliberately tiny and the **Doom bank is what kills**. Moving it to the death path then failed again, because
the detonation zeroes `DoomBank` *before* the fatal damage, so `Doomed` is false by the time `Die()` runs. Hence
`Enemy.WasDoomed`, set on application and never cleared. Same shape as the Hexer/Singularity hooks.

**Phase Walker's immunity rides `FullyImmune`**, the flag every incoming-status entry point already consults (damage,
`Stun`, `SnareMe`, grabs, pulls). Re-implementing "immune" locally would have meant re-finding all of those and
missing one. Its CANCEL is hooked on her **attack input**, in one place, rather than inside each of the dozens of
fire paths — the rule is "attacking in any way", and hooking the intent covers primary/charged/finisher/ult at once
while deliberately ignoring damage she merely happens to be dealing.

**The fire tornado is the pack's own `VFX_Tornado_hell_fire.tscn`, instanced directly**, not a VfxPlay slot: slots
are authored compositions chosen in the lab and stored in ~7000 lines of generated JSON, so inventing one would mean
hand-editing generated data. `Cyclone.TornadoMat` is the fallback if the scene ever moves.

**A permanent aura has a much lower brightness budget than an effect.** Doom Herald's ring first drew as a thick
neon-magenta band that dominated the frame — unacceptable for something on screen the entire run. Now deep violet, a
thin rim (`inner 0.91`), `gain 0.42`. Same lesson the blood aura learned when it was called "kinda ugly".

**Backface-culled, dim emissives on anything that flies past the camera.** The wraith at emission 1.5 with
`CullMode.Disabled` filled the whole screen with flat magenta as it passed the lens — its own interior, lit from
inside.

## 4. Files & major symbols

- `Player.cs` — `Hexer`/`SoulEater`/`DoomHerald`/`Firestarter`/`Skyfire`/`Cataclysm`/`Spellblade`/`PhaseWalker`/
  `Singularity`; `RaiseWraith`, `UpdateHeraldAura`, `UpdateHeraldRing`, `UpdateFireSpread`, `FireCataclysmTornado`,
  `FireArcaneSword`, `FormSingularity`, `BeginPhase`/`EndPhase`/`UpdatePhaseWalk`/`AttackPressed`,
  `WraithHpFrac`/`HeraldAura`/`TornadoEvery`/`SwordEvery`/`PhaseDur`
- `Player.cs` (Fae) — `Ringmistress`/`Fatespinner`/`Thornrunner`; `LooseGuardian`, `SpinFate`, `RollFateLevel`,
  `DebugRollFateLevel`, `DropBriar`, `DashReach`, `RingLoose`/`FateEvery`, `DebugDash`
- `Wraith.cs`, `FireTornado.cs`, `ArcaneSword.cs`, `Singularity.cs`, `FaeBriar.cs` (all UNTRACKED)
- `Enemy.cs` — `BodyKind`, `WasDoomed`, the Soul Eater / Hexer / Singularity death hooks
- `Game.cs` — `CurseTether` (the Hexer tell) · `PerkTree.cs` — `ForsakenRoutes`/`EmberRoutes`/`ArcaneRoutes`
- `dev/ai/AiTestRunner.cs` — `forsaken_routes`, `ember_routes`, `arcane_routes`; Doom fields added to the audit snapshot

## 5. Tests / validation performed

- `dotnet build -v quiet -nologo` → **0/0** after every change.
- `forsaken_routes` → passed. Hexer: heir `doomed False → True` inheriting the full 40.0 bank. Soul Eater: wraiths
  `0 → 1`, and its burst took a bystander `64.5 → 56.1`. Doom Herald: inside 8u `doomed=True`, at 40u `doomed=False`.
- `ember_routes` → passed. Firestarter: neighbour `False → True`, 30u away stays `False`. Skyfire: ring damage
  `122.6 → 139.3` with the rain on. Cataclysm: chip 0.79, no early fire, `called 0 → 1`, crowd `114.8 → 0.0`,
  `burning 5/5` mid-storm.
- `arcane_routes` → passed. Spellblade: `thrown 0 → 1` at 25, foe `64.5 → 33.9`, `marked False → True`. Phase Walker:
  `phasing=True t=4.93/5.00 immune=True`; damage and stun both bounce (`hp 105.0 → 105.0`, `stun 0.00 → 0.00`); a
  primary press cancels it. Singularity: `formed 0 → 1`, mean distance `6.1 → 0.9u`, pack `248.5 → 126.9`.
- `fae_routes` → passed. Ringmistress: a 12-guardian revel expires and looses `0 → 12`, ring hp `387.0 → 295.8`.
  Fatespinner: chip 0.67, no early fire, `spun 0 → 1` at 60; level table over 300 rolls `L0=132 L1=80 L2=46 L3=27
  L4=15`, i.e. properly top-heavy-rare. Thornrunner: `DashReach=1.50x`, travelled 11.4u on a 7.0 base dash, laid 5
  briars, and a foe pinned in the trail went `59.8 → 44.4`.
- `perk_audit` → **passed, 0 dead**, 30 routes completable, no description clipping.
- Inspected by eye: the firenado (pack asset renders, foes visibly flung, burn stacks ticking), the wraith, the
  herald ring before/after the re-tune, and the singularity's collapse.

## 6. Current failures / uncertainties

1. **Nothing here is playtested.**
2. **`Enemy.WasDoomed` is never cleared**, so ANY foe she ever doomed leaves a wraith when it dies — with Doom Herald
   also running, that is potentially a wraith per kill. Correct per the spec, likely too many in practice; the
   obvious knob is a short window after the last Doom application rather than "ever".
3. **The singularity core still reads as a bright ball** rather than a black hole. Toned down once (dark core scaled
   to the pull radius, rings dimmed 2.2 → 0.85) and it is better, but the dark centre still loses to bloom.
4. **Phase Walker's cancel only tests keyboard/gamepad ACTIONS.** Anything that fires an attack without her pressing
   an attack input (a scripted cast, an auto-firing minor) will not cancel it.
5. **MP untested throughout** — `Wraith`, `FireTornado`, `ArcaneSword` and `Singularity` are all local-only entities,
   and the three death hooks read `Game.I.Player`, so on a client they consult the LOCAL witch.
6. **Cataclysm at 75 combo is the rarest route payload in the game** (vs 25/30/40/50 elsewhere). Deliberate — it is
   the strongest — but unverified as reachable in normal play.

7. **Fatespinner casts abilities she does not own**, via a synthetic `FinisherSlot` handed to `Execute` — so it
   inherits whatever those finishers do, including their fields. At one spin per 60 Combo that is fine; it only
   looked alarming because the harness was rolling 300 real spins to sample the level table (now fixed with
   `DebugRollFateLevel`, which rolls without casting). Worth a second look in play regardless.
8. **Ringmistress fires on ANY revel end, including an eviction.** Tapping to refresh a full ring at cap evicts the
   oldest batch — which now looses it. Probably a feature (you can fire the volley deliberately), but it means the
   ring's timer is no longer free to reset.

## 7. Briefly-rejected approaches

Routing the wraith through `Enemy.Puppet` (needs a live body with HP and enemy AI; a wraith is raised from a corpse).
Triggering Soul Eater on the beam's killing blow (her beam almost never lands it). Gating a death effect on `Doomed`
(the detonation clears the bank first). Adding a `fx_fire_tornado` VfxPlay slot (means hand-editing generated JSON).
Two new `Game` helpers for the singularity's pull (made it an entity instead, like `Wraith`/`FrozenShot`).

## 8. Next 3 concrete actions

1. **Play all twelve.** First knobs: `WasDoomed`'s breadth (§6.2), Cataclysm's 75-combo gate, and whether
   Ringmistress firing on eviction (§6.8) is wanted.
2. Nothing left to build — all 10 witches' hidden routes are mechanics. The remaining balance work is playtest-driven.
3. Commit. **Three** batches of route work are now uncommitted on top of `2c45af4`.
