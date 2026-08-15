# Grove density, warded armor & combat feel

Branch `stone-of-unweaving`, last commit `6f0f641`. **Everything below is UNCOMMITTED.** Build `0 Warning(s) 0 Error(s)`.

## 1. Objective & intended behavior

Owner's brief: the field was too crowded to read and combat was dull because of it — "too much goes on screen at
once". Halve the horde, make each body matter more, and buy the lost difficulty back as THREAT VARIETY rather than
mass. Alongside it: slow the base attack cadence so a cast is an act rather than a stream, and clean up VFX that
fire too often to mean anything.

Density is **boss-paced, not clock-paced**: count sawtooths (resets every boss cycle, climbs a staircase), while
strength is monotonic and never resets. Rushing the boss cashes a cycle out before the horde thickens; taking your
time buys a fatter field in exchange for more loot and levels.

## 2. Current status

**Shipped in the working tree, none of it playtested beyond the owner's live runs:**

- **Density.** `Game.HordeScale 0.5` on the director's credit RATE. Cap is a per-cycle staircase:
  `(BaseHorde 10 + DensityStage*DensityStep 6 + BossKills*BossHordeStep 5*players) * HordePartyMul` where
  `HordePartyMul = 1 + 0.5*(players-1)`. Perf ceiling 48 (64 haunted).
- **Compensation.** `SoulsPerKill 2` (was a hard `Souls++`), `XpGainMul 0.41 -> 0.82`, KillCount/KillType objectives
  scaled by HordeScale. Heat and magnets need NOTHING (see §3).
- **Enemy HP** `HordeHpMul 1.5`, **ramped in** over waves 1-9 (see §3).
- **Warded Armor** — new per-instance enemy mitigation, 1..4 (+1 ceiling per boss, hard cap 10), `r²`-weighted so 1
  is the common roll. Negates a WHOLE instance. MP-synced. HUD pips + turned-away number + pulsing bar frame + audio.
- **Cadence** `FireCd 0.28 -> 0.38`, `ChargeSpeed 1.4 -> 0.95` (0.71s -> 1.05s to full). **Damage NOT yet compensated.**
- **Level gain** `g 0.0075 -> 0.0085`.
- **VFX** ritual/field decals aimed downward (5 files); the per-swing green ring on ent melee removed.
- **Crash fixes** 2x `WispRoad`, `DetonateArcaneBomb` (collection modified during enumeration).
- **Audio** shield/ward break vocabulary (§3).

## 3. Constraints & decisions (the "why")

**Halve the credit RATE, never the per-mob costs.** Costs run 1..8 against a 45-credit bank and the spend loop gates
on `mb.Cost <= _credits`; doubling costs makes the expensive end affordable half as often and biases every stream
toward trash. Halving income leaves the roster mix identical.

**Only souls and XP needed compensating.** Verified, not assumed: `NudgeHeat()` is driven by PLAYER HP on a 12s
cadence, not kills. `SpawnMagnet` is gated by a lobby-wide 150s cooldown, so drops are time-paced. Gold is
task-driven. Kill-count objectives ARE body-denominated and would otherwise have doubled in duration.

**A flat enemy buff is worth the same PERCENTAGE everywhere, but the player's damage is not.** `HordeHpMul` applied
flat made a wave-1 brute 97 HP (121 with an affix) against a warden with zero upgrades — reported from a live run as
"overly strong" right after a restart. It now lerps 1.0 -> 1.5 over waves 1-9. **Apply this rule to any future enemy
buff.**

**Density must not read off `DiffStage()`/`_tier`** — those are monotonic and never reset, so density hung off them
could not restart per cycle. `_cycleTime` is its own clock, zeroed on every boss kill, advanced with the SAME scaling
as `_diffTime` so the two bands are measured with the same ruler. `TierAtMinutes()`/`StageOfTier()` are shared by
both so the ramp formula cannot exist in two drifting copies.

**Density speaks the HUD's nine band names.** `DensityStage` is literally "the band this cycle would show if the run
began when the boss died". An earlier build stepped every 90s on a private counter and plateaued at 6 minutes while
the HUD still read CALM — a second, invisible progression disagreeing with the visible one.

**"Warded" was reassigned.** It previously meant the Phalanx's dome (`WardGuarded`/`_wardHp`/`BreakWard`), where
warded = takes NO damage until the bearer breaks — nearly the opposite of the new mechanic. Player-facing text is now
**Shielded Phalanx**; `warded` survives only as a legacy dev-console alias. **Internal identifiers still say `Ward`**
and need a careful pass (see §6).

**`StatusMask` has zero free bits** (`Enemy.cs`: stacks 22-27, tether 28-30, arcane-marked 31). Warded armor rides
**bits 25-28 of `PackDoom()`**, the existing overflow channel, so the foe snapshot gains no 14th array. `PackDoom`'s
early-out had to learn about wards or clients see no pips.

**A drawn barrier must be a hittable barrier.** Every hit test used bare `Radius` while the shield bubble draws at
`Radius*1.5` and the phalanx dome at `Radius*3.4`. `Enemy.HitRadius` is the single answer to "how big is this foe to
a projectile", applied inside `HitBy` so all 7 call sites inherit it.

**A Decal's box is CENTRED on its node**, so a depth chosen to cover hilly ground also projects that far UP and
stains every body standing in the field. Keep the depth, offset it down: `RitualCircle.DecalLift = 0.55f`.

**Audio: one sound, one meaning.** `Clink` = a ward turned that hit, more remain. `ArmorBreak` (metallic) = last ward
gone. `ShieldBreak` (crystalline) = a POOL shield is down — the warden's own, the shielded affix bubble, the phalanx
dome, or an ALLY's (`ShieldBreakAt`, spatial, because a non-positional ally break is indistinguishable from your own).

**Beams are DPS-normalised and everything else is not.** Frost and Forsaken multiply damage BY the tick interval, so
`FireCd` changes cost them nothing; projectiles, Arcane missiles and Ember's cone are fixed-per-hit and lose DPS
one-for-one. Any cadence change is therefore NOT a uniform balance change.

## 4. Files & major symbols

- `Game.cs` — `HordeScale`, `HordeHpMul`, `BaseHorde`, `DensityStep`, `DensityStages`, `BossHordeStep`,
  `HordePartyMul`, `DensityStage`, `_cycleTime`, `TierAtMinutes`, `StageOfTier`, `SoulsPerKill`, `XpGainMul`,
  `WardChanceBase/Max`, `RunStreamDirector`, `DetonateArcaneBomb` (snapshot fix)
- `Enemy.cs` — `RollWardArmor`, `WardArmor`, `WardArmorMax`, `WardArmorCol`, `WardArmorDeflect(bool)`, `HitRadius`,
  `ShieldBubbleUp`, `HitBy`, `PackDoom`/`SetRemoteDoom` (bits 25-28), `Configure` (`hpRamp`)
- `Hud.cs` — ward pip row + ward-blue bar frame in `DrawEnemyBars`
- `Stats.cs` — `FireCd`, `ChargeSpeed` · `Player.cs` — `ApplyLevelGain` (`g`)
- `Sfx.cs` — `ShieldBreakAt` · `RemoteAvatar.cs` — `SetVitals` ally shield-break edge detection
- `RitualCircle.cs` — `DecalLift`; also `Field.cs`, `ArrowVolley.cs`, `HauntBolt.cs`, `DoomCloud.cs`
- `Thornling.cs` — per-swing `VfxRing` removed · `WispRoad.cs` — two `.ToArray()` snapshots
- `Weaver.cs` — `Diagnostics` + `Warn()`; `dev/ai/AiTestRunner.cs` sets it

## 5. Tests / validation performed

- `dotnet build -v quiet -nologo` after every change → **0/0** throughout.
- **No scenario covers any of this.** `respec_max`/`respec_flow`/`respec_live` exercise the Unweaving Stone only.
- Owner playtesting produced three findings, all addressed: over-strong wave-1 brutes (HP ramp), the ritual-circle
  colour blanket (decal aim), the ent green-puff spam (ring removed).
- `Weaver.cs` shows a ~3000-line diff that is **pure line-ending noise** — `git diff -w` reduces it to 14/6, and
  `core.autocrlf=true` normalises it on commit. Do not "fix" it.

## 6. Current failures / uncertainties

1. **Cadence is half-done by design.** `FireCd 0.38` with NO damage compensation: projectiles/Arcane/Ember lose ~26%
   DPS, beams lose none, and enemies already carry +50% HP at half count — so per-foe TTK is roughly double this
   morning's for seven of nine wardens. The compensation targets are `Base()`, Arcane missile damage, and Ember's
   `0.26f` per-tick coefficient. Beams need nothing.
2. **The 48/64 perf ceiling is a guess** — the only number here not derived from the owner's design. It binds in
   co-op at the late bands (4P around RESTLESS). Raise only against a measured frame time; the grove is fill-rate
   bound at 4K.
3. **Phalanx internals still say `Ward`** while the new mechanic also says `Ward*`. A blind rename would corrupt the
   new members — needs a careful, targeted pass.
4. **None of the MP path has been executed.** Warded-armor sync, the ally shield-break cue, and the per-peer respec
   stone are all reasoned from code. `Net.cs` kind 84 client path remains untested.
5. **Two decals not yet aimed down** — `HolyGround.cs` / `EmberTrail.cs` (24-unit boxes) resize per frame, so the
   offset must be recomputed alongside.
6. **`respec_stone` still fails** — the ceremony can hang and strand a refund. See `stone-of-unweaving.md` §6.1.

## 7. Briefly-rejected approaches

Doubling HP to hold total EHP constant (bullet-sponges are the canonical cause of "dull"); doubling per-mob credit
costs; a 1..10 ward range (punishes the big-cast fantasy — DoTs strip it, slow casters pay a cast per pip); wards
breaking only above a damage threshold (owner chose plink-able); clamping density to 3 bands; a private 90s density
counter; `ShieldBreak` for warded armor (two mechanics must not share a break cue).

## 8. Next 3 concrete actions

1. Owner plays the cadence change, then compensate projectile/Arcane/Ember damage (~+35%) — §6.1.
2. Commit this branch. It is a very large uncommitted tree and the owner is actively playing it.
3. Add scenario cover for warded armor (pips, negation, break audio) — nothing tests it today.
