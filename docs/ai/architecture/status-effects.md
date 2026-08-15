# STATUS EFFECTS — full inventory & normalization audit

Every effect a **warden** puts on an **enemy** or on an **ally** (other wardens + own minions).
Read this before adding a new status, or before changing how an existing one merges.

There is **no status system.** Each effect is an ad-hoc field pair on `Enemy`/`Player` with its own
merge rule, its own MP contract, its own immunity guard, and its own tell. Everything below follows
from that. The inventory is the audit.

---

## 1. Enemy-facing inventory

| Status | State | Applied by | Merge (dur / strength) | MP contract | Boss/CC guard | Client tell |
|---|---|---|---|---|---|---|
| Slow | `SlowT`,`SlowMul`,`_slowStrongT` | `Slow()` ×20 | max / **best-of** (lowest mul), strength on its own clock | routes `kind 1` | none | mask bit 2 + body tint |
| Root | `RootT` | `Root()` ×19 | max / — | routes `kind 2` | none | mask bit 4 + ground torus |
| Mark (vuln) | `MarkT`,`MarkAmp`,`MarkJumps` | `Mark()` ×17 | max / **last-writer-wins** | routes `kind 3` | none | mask bit 8 + mark ring |
| Bleed | `_bleedT`,`_bleedDps`,`_bleedBurstMul`,`_bleedRot`,`_bleedPersist` | `Bleed()` ×7 | max / best-of (max dps) | routes `kind 0` | none | bits 1, 32 (rot) |
| Poison | `_poiT`,`_poiDps` | `Poison()` ×13 | max / **additive**, capped 60 dps | routes `kind 4` | none | bit 29 |
| Burn | `_burnStacks`,`_burnPerStack`,`_burnT`,`_bombFlat` | `AddBurn()` ×23 | `max(3.5+durBonus)` / additive stacks, best-of per-stack | routes `kind 6` | none | own snapshot array |
| Living Bomb | `_livingBombStacks` | threshold crossing in `AddBurn` | additive | derived | none | bits 11–14 |
| Freeze stacks | `FreezeStacks`,`_freezeThreshMul`,`_freezeDurBonus` | `AddFreeze()` ×17 | 2s idle timeout / additive, best-of profile | routes `kind 5` | HP-scaled threshold | bits 15–20 |
| Frozen (hard stun) | `FrozenT` | `Freeze()` at threshold | `5f + durBonus`, **not** best-of | host-only | HP-scaled threshold | bit 10 + ice block |
| Stunned | `StunT` | `Stun()` — `HauntBolt`, wild magic | max / — | routes `kind 14` | at the **call site** | bit 28 |
| Curse stacks | `CurseStacks`,`CurseT` | `AddCurse()` ×3 live | `max(2,stacks)`s / additive | `ReportCurse` | none | bits 21–27 |
| ~~Curse tether~~ | `CurseGroup`, `_curseShareFrac` | **DEAD — no live producer** | — | — | — | ~~28–30~~ reclaimed |
| Curse profile | `_curseBonusType/Mul` | same | **last-writer-wins** | rides `ReportCurse` | — | — |
| Doom | `DoomBank`,`DoomT`,`_doomGen` | `AddDoom()` ×19 | fuse refresh / additive bank | routes `kind 10` | floor = boss phase gate | own packed int |
| Puppet | `PuppetT`,`PuppetTgt` | `Puppet()` ×6 | max / — | routes `kind 11` | `IsBoss` in method | `PackDoom` bit 23 |
| Rout | `RoutT`,`_routDir` | `Flee()` ×2 | max / — | routes `kind 12` | `IsBoss` in method | bit 30 |
| Arcane mark | `_markOwners` (set) | `SetArcaneMark()` ×4 | per-owner set | routes `kind 8` | none | bit 31 |
| Conduit | `ConduitT` | `MarkConduit()` ×5 | max | routes `kind 9` | none | folded into bit 31 |
| Knockback | `_knock` | `Knockback()` ×24 | overwrite | **none — local mutate** | warded archer, emerging | positional |
| Fling | `_throwVel` | `Fling()` ×10 | overwrite | **none — silently dropped** | `Flingable`, warded, emerging, boss→knockback | positional |
| Enemy heal | `Hp` | `Heal()` (wild magic roll 12) | — | **none — local mutate** | `!IsBoss` at call site | HP bar |

## 2. Ally-facing inventory

| Buff | State | Applied by | Merge | MP contract | Minions? | HUD chip |
|---|---|---|---|---|---|---|
| Blessed (heal amp) | `Player.BlessedT` | `HolyGround`, `HolyPulse`, cheat-deaths | max | `RpcId ReceiveBlessAlly` + `NetVitals` | **yes** (`BlessOwnMinions`) | **yes** |
| Haste | `HasteT`,`_hasteMul` | `WispRoad`, `ButterflyDance`, potion | max dur / **max mul** | **local-only by design** (each machine tests its own player) | **yes** (`Thornling.GrantHaste`) | **no** |
| Resist bonus | `ResistBonusT`,`_resistBonus` | `WispRoad`, `Heartbloom` | max / max | local-only | **no** — minions have no resist field | **no** |
| Wind zone (×3 spd) | `WindZoneT` | `Field.SpeedBoost` | refresh-to-0.25 | local-only | no | **no** |
| Ember Fervor | `EmberFervorT` | Ember kit | max | `_fervorNetT` | no | **yes** |
| Holy empower | `HolyEmpowerT/Amt` | Consecrated Ground | max | none | no | **no** |
| Infinite mana | `InfManaT` | azure draught | max | none | — | **no** |
| Burn lifesteal | `BurnLifestealT` | Wildfire Rush | max | none | — | **no** |
| Full immunity | `FullyImmune` (derived) | Barkskin / Divinity / Specter / Dance / menu | derived OR | `NetVitals` bits | Barkskin gates ent detonation | bespoke |
| Ally heal | `Hp` | `HolyGround`, `Bolt` | — | `RpcId ReceiveHealAlly` | **yes** | — |
| Cleanse | clears 6 fields | Lunar Light | — | none | no | — |

---

## 2b. Reachability — CHECK THIS BEFORE CALLING ANY EFFECT "LIVE"

A `FinType`/`ModType` existing, having a name, a description and a working implementation proves
**nothing**. The gate is `AbilityUpg.IsFin(t) => Fins.ContainsKey(t)` (`Upgrade.cs:129`) — every roll
path checks it, and unconverted abilities keep their enum entry and their `ExecuteFinisher` case
purely for save/state compat. `FinType.Fullmod`'s comment (`Finisher.cs:20`) says so explicitly.

**Unobtainable finishers (7 of 39):** `Wave` (Hex Pulse), `Fullmod` (Witching Hour), `Crescendo`,
`HexField` (Witch's Hollow), `SoulReap`, `HexChains`, `DoomSigil`.
**Unobtainable mods (2 of 23):** `HexMark`, `Cursefield`.

Consequences for this document:
- **The curse TETHER is dead.** `FinHexChains` (`Player.cs:6174`) is the only caller passing a nonzero
  group; the other two `AddCurse` sites pass `0`. So `CurseGroup`, the shared-damage cascade
  (`Enemy.cs:4660-4675`), its `_shareBudget` perf guard, `DrawCurseTethers`, `TotalTethered`,
  `GroupSize`, `RefreshGroup` and **mask bits 28-30** are all dead weight — and those three bits are
  the obvious home for the Stunned tell, given the mask is otherwise full.
- **Mark is alive; the GLOBAL `Stats.MarkAmp` is not.** The per-enemy `MarkT`/`MarkAmp` status has 8+
  live producers and is consumed at `Enemy.cs:4612` (`dmg * MarkAmp`). `S.MarkAmp` (`Stats.cs:135`) is
  written only by the dead `ModType.HexMark` (`Player.cs:5003`). Two different things, same name.

## 3. Findings

### F1 — `Mark` is last-writer-wins on strength (`Enemy.cs:4747`)
`MarkT = Max(...)` but `MarkAmp = amp; MarkJumps = jumps;` unconditionally. A weak 1.25× Condemn mark
landing on a foe already carrying a strong Hex mark **overwrites the amp downward** and keeps the longer
timer. This is exactly the bug `Slow()` was fixed for (`Enemy.cs:4731-4744` documents that fix) — the fix
was never carried to its neighbour. **Severity: high** — it silently reduces damage on the highest-value target.

### F2 — Curse profile is last-writer-wins (`Enemy.cs:4759`)
`_curseBonusType/_curseBonusMul/_curseShareFrac` are assigned raw on every `AddCurse`. Two Forsaken
wardens (or one warden mid-swap) means the last tick's profile governs the whole accumulated stack.
Same class as F1. **Severity: medium** (needs two curse sources).

### F3 — Three MP contracts for enemy mutation
Nearly everything routes through `ReportStatus`, but:
- `Shock()` (`:930`) — **no `Remote` check**: a client mutates its own proxy; the host never hears. Silent desync.
- `Knockback()` (`:326`) — same, and it moves a proxy the snapshot will yank back → visible jitter.
- `Fling()` (`:785`) — `if (Remote || Dead) return;` — a client's fling **does nothing at all**.
- `Heal()` (`:4729`) — no check; reachable from a client via wild-magic roll 12.

`ShatterInstant` (`:4937`) carries the comment explaining exactly why this class of bug matters. Four
call sites never got the treatment. **Severity: high for `Shock`/`Heal`** (state desync), medium for the
displacement pair (self-correcting, but wrong-feeling).

### F4 — `SpellDur` does not touch a single debuff duration
Grepped every call site of `Slow/Root/Mark/Bleed/Poison/Shock/Flee/Puppet` and every precomputed
`rootDur`/`slowDur`/`mdur`/`hDur`: **zero** multiply by `S.SpellDur`. Debuff durations scale only with
per-ability upgrade stacks (`s0`/`s2`). Only Frost and Ember have a duration channel at all
(`FrostDurBonus`, `AddBurn(durBonus)`), and those are witch-specific, not the global stat.

Meanwhile the card reads **"+X% spell duration"** (`Upgrade.cs:703`) and `Stats.cs:118` narrows it to
"ground fields last longer and ult timers drain slower." A player stacking Lingering Weave reasonably
expects longer roots. **This is a desc/code mismatch, not just an inconsistency** — same class as the
ability-state audit fixed previously. Decide: widen the effect, or narrow the card copy.

### F5 — the control ladder — **FIXED**
Now four named, distinct states in order of severity, documented at the declaration and at the action gate:

| Keyword | Field | Moves? | Acts? |
|---|---|---|---|
| Slowed | `SlowT`/`SlowMul` | slower | yes |
| Rooted | `RootT` | no | **yes — still attacks and casts** |
| Stunned | `StunT` (was `ShockT`) | no | no |
| Frozen | `FrozenT` | no | no, + ice block, shatterable |

`Enemy.cs:2186` is the action gate (Frozen + Stunned only — Rooted is deliberately absent, with a
comment saying so); `:2092` is the movement gate (all three). Wild-magic roll 4 was
`Slow(1.4f, 0.05f)` *labelled* "stunned" and let the foe keep shooting — it is a real `Stun` now.
**Still open:** `Freeze()` sets `RootT = Max(RootT, FrozenT)` (`:4929`), so a frozen foe falls into the
Root branch of the tint chain and renders **nature-green with a root ground-ring under its ice**.

### F6 — Immunity guards live in three different places
- inside the method: `Flee` (`:1045`), `Puppet` (`:4832`), `Fling` (`:788-789`), `Knockback` (`:328-329`)
- at the call site: `HauntBolt.cs:143` (`!e.IsBoss` before `Shock`), `Player.cs:9096` (before `Heal`)
- nowhere: `Root`, `Slow`, `Mark`, `Bleed`, `Poison`, `AddFreeze`

A boss can be permanently rooted or slowed to 0.05× and there is no single place to see that or change it.
The warded-archer guard is duplicated verbatim in two methods and absent from the other eighteen.

### F7 — No CC diminishing returns anywhere
Grepped: nothing. Every CC is best-of/max on duration with no falloff for repeat application. Given the
run now scales to 100 Fae guardians and 20 ents (each an independent status source), permanent lockdown
is reachable by stacking sources rather than by any single tuned number. The project already has the
tool for this — `StatCurve` (`Stats.cs:15`) — and already applies it to crit, ceilings, and curse
detonation. It has never been pointed at CC duration.

### F8 — mask exhaustion — **FIXED**
All 32 bits were spoken for, so Stunned, Poisoned and Routed had no client mirror at all — invisible to
every player but the host. (Poison *appeared* to show, but only because it re-applies `Slow()` every
frame and lights bit 2; that was a coincidence, not a design.) The dead tether's bits 28-30 were carrying
a constant 0 across the wire, so all three now have a real bit and `Synced = true` in the registry.
A second status int (following `PackDoom`'s precedent at `:981`) remains the move if more are needed.

Locally the tint chain (`:4379-4402`) is a priority `else if` — a rooted-and-slowed-and-marked foe shows
one colour. Threat > rot > wind-up > root > slow, then curse and puppet override. Reasonable, but
undocumented and unextendable without editing the chain.

### F9 — Ally buffs have no shared surface
Three different delivery models coexist: RPC'd one-shot (`Bless`, `HealAlly`), per-machine local test
against shared geometry (`WispRoad`, `Heartbloom`, `Field` wind zones), and snapshot-mirrored
(`EmberFervor`, `FullyImmune` bits). The local-test model is correct and well-reasoned
(`WispRoad.cs:20-24` explains why: a continuous buff would be a packet per frame per ally) — but it is
reasoning re-derived per feature, not a rule.

Consequences: **haste reaches minions, resist does not** (`Thornling` has `GrantHaste` but no resist
field), and **8 of 11 ally buffs have no HUD chip** — `DrawBuffs` (`Hud.cs:1366`) shows Blessed, Venom,
Ember Fervor and nothing else, despite its own comment saying "more buffs can join."

### F10 — Slow strengths are unstructured
In use: 0.05, 0.45 (field default), 0.5, 0.5, 0.55, 0.6, 0.65, 0.75 (poison), plus frost's computed ramp.
No tiers, no names, nothing to compare a new ability against. Best-of merging means the single strongest
number in the game silently sets the ceiling for every overlapping source.

---

## 4. Proposed normalization

Ordered by value-per-risk. 1–3 are bug fixes; 4–6 are the actual normalization.

1. **Best-of every strength field.** `MarkAmp`/`MarkJumps` (F1) and the curse profile (F2) merge the way
   `Slow` already does. Small, contained, fixes a live damage loss.
2. **One MP contract.** `Shock`, `Knockback`, `Heal` route like their neighbours; `Fling` routes instead
   of dropping (F3). Four `ReportStatus` kinds, no new machinery.
3. **Resolve the `SpellDur` mismatch** (F4) — a decision, not a refactor. Recommend narrowing the card
   copy rather than widening the effect: CC duration scaling plus F7's missing DR is the dangerous combination.
4. **A single application façade** — `Enemy.Apply(StatusKind, …)` owning, in one place: MP routing,
   the declared merge policy per status, the immunity table (F6), and duration scaling. The ~180 call
   sites (~200 across the repo) keep their current signatures as thin wrappers; nothing moves at once.
5. **A declared hard-CC concept** (F5) — `HardCcT` that `Frozen`/`Shock`/a real `Stun` all feed, so
   "is this foe locked down?" is one question. Wild-magic roll 4 becomes a real stun instead of a
   0.05× slow wearing the label.
6. **CC duration through `StatCurve`** (F7) and a **second status int** for the three tell-less
   statuses (F8), following `PackDoom`'s precedent.

Deliberately **not** proposed: a generic timed-status container. Burn stacks, curse groups, the Doom
bank and the arcane owner-set are genuinely different shapes, and flattening them would cost more than
the duplication does.
